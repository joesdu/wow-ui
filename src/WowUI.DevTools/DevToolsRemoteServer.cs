using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using WowUI.Core;
using WowUI.DevTools.Protocol;

namespace WowUI.DevTools;

/// <summary>
/// Local HTTP + WebSocket (<c>/ws</c>) DevTools v2 bridge supporting live snapshot streaming,
/// interactive element picking, live style &amp; Design Token editing, frame flamegraphs, and memory trends.
/// Uses only .NET BCL primitives (100% Native AOT compatible, zero reflection, zero third-party packages).
/// </summary>
public sealed class DevToolsRemoteServer : IDisposable
{
    private const int MaxIncomingPayloadBytes = 256 * 1024;
    private const int EphemeralPortRetries = 8;
    private static readonly TimeSpan PerClientSendTimeout = TimeSpan.FromSeconds(2);

    /// <summary>
    /// Refcounted WebSocket session wrapper ensuring <see cref="Socket"/> and <see cref="_sendLock"/>
    /// are never disposed while a concurrent broadcast send is in flight.
    /// </summary>
    private sealed class WsClientSession : IDisposable
    {
        private readonly SemaphoreSlim _sendLock = new(1, 1);
        private int _refCount = 1;
        private int _ownerDisposed;

        public WsClientSession(WebSocket socket)
        {
            Socket = socket;
        }

        public WebSocket Socket { get; }

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _ownerDisposed, 1) == 0)
            {
                ReleaseRef();
            }
        }

        public bool TryAddRef()
        {
            while (true)
            {
                var current = Volatile.Read(ref _refCount);
                if (current <= 0)
                {
                    return false;
                }
                if (Interlocked.CompareExchange(ref _refCount, current + 1, current) == current)
                {
                    return true;
                }
            }
        }

        public void ReleaseRef()
        {
            if (Interlocked.Decrement(ref _refCount) == 0)
            {
                try
                {
                    Socket.Dispose();
                }
                catch
                {
                    // Ignore socket disposal errors during teardown.
                }
                _sendLock.Dispose();
            }
        }

        public void AbortQuietly()
        {
            if (!TryAddRef())
            {
                return;
            }
            try
            {
                Socket.Abort();
            }
            catch
            {
                // Ignore socket abort errors during shutdown.
            }
            finally
            {
                ReleaseRef();
            }
        }

        public async Task<bool> TrySendUtf8Async(ReadOnlyMemory<byte> utf8Payload, CancellationToken ct)
        {
            if (!TryAddRef())
            {
                return false;
            }

            try
            {
                if (Socket.State != WebSocketState.Open)
                {
                    return false;
                }

                using var sendCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                sendCts.CancelAfter(PerClientSendTimeout);

                await _sendLock.WaitAsync(sendCts.Token);
                try
                {
                    if (Socket.State != WebSocketState.Open)
                    {
                        return false;
                    }
                    await Socket.SendAsync(utf8Payload, WebSocketMessageType.Text, endOfMessage: true, sendCts.Token);
                    return true;
                }
                finally
                {
                    _sendLock.Release();
                }
            }
            catch
            {
                return false;
            }
            finally
            {
                ReleaseRef();
            }
        }

        public async Task CloseQuietlyAsync()
        {
            if (!TryAddRef())
            {
                return;
            }
            try
            {
                if (Socket.State is WebSocketState.Open or WebSocketState.CloseReceived)
                {
                    using var closeCts = new CancellationTokenSource(TimeSpan.FromMilliseconds(250));
                    await Socket.CloseOutputAsync(WebSocketCloseStatus.NormalClosure, "Server closing", closeCts.Token);
                }
            }
            catch
            {
                // Best-effort close on teardown.
            }
            finally
            {
                ReleaseRef();
            }
        }
    }

    private readonly DevToolsAgent _agent;
    private readonly Func<NodeId> _rootProvider;
    private readonly int _requestedPort;
    private readonly TimeProvider _clock;
    private readonly ConcurrentDictionary<long, WsClientSession> _clients = new();
    private readonly SemaphoreSlim _clientConnectedSignal = new(0, 1);

    private HttpListener? _listener;
    private CancellationTokenSource? _cts;
    private Task? _listenTask;
    private Task? _pushTask;
    private long _nextClientId;
    private int _signalPending;
    private bool _started;
    private bool _disposed;

    /// <summary>Bound TCP port on <c>127.0.0.1</c> (populated immediately if non-zero, or on <see cref="Start"/> when <c>port == 0</c>).</summary>
    public int Port { get; private set; }

    /// <summary>Base HTTP URL serving the remote inspector UI and REST endpoints.</summary>
    public string EndpointUrl { get; private set; }

    /// <summary>WebSocket endpoint URL (<c>ws://127.0.0.1:&lt;port&gt;/ws</c>) for live push and bidirectional commands.</summary>
    public string WebSocketUrl { get; private set; }

    /// <summary>Interval between automatic periodic WebSocket snapshot pushes while clients are connected.</summary>
    public TimeSpan PushInterval { get; set; } = TimeSpan.FromMilliseconds(500);

    /// <summary>Number of currently connected live WebSocket inspector clients.</summary>
    public int ConnectedClientCount => _clients.Count;

    /// <summary>
    /// Creates a DevTools remote server bound to <c>127.0.0.1</c>. Pass <paramref name="port"/> = <c>0</c>
    /// to allocate an ephemeral localhost port on <see cref="Start"/> (recommended for conflict-free tests).
    /// </summary>
    public DevToolsRemoteServer(
        DevToolsAgent agent,
        Func<NodeId> rootProvider,
        int port = 9229,
        TimeProvider? clock = null)
    {
        ArgumentNullException.ThrowIfNull(agent);
        ArgumentNullException.ThrowIfNull(rootProvider);
        ArgumentOutOfRangeException.ThrowIfNegative(port);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(port, 65535);

        _agent = agent;
        _rootProvider = rootProvider;
        _requestedPort = port;
        _clock = clock ?? TimeProvider.System;
        Port = port;
        EndpointUrl = $"http://127.0.0.1:{port}/";
        WebSocketUrl = $"ws://127.0.0.1:{port}/ws";
    }

    /// <summary>Starts listening for HTTP and WebSocket connections.</summary>
    public void Start()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_started)
        {
            return;
        }

        if (_requestedPort == 0)
        {
            StartOnEphemeralPort();
        }
        else
        {
            var listener = new HttpListener();
            listener.Prefixes.Add(EndpointUrl);
            try
            {
                listener.Start();
            }
            catch
            {
                listener.Close();
                throw;
            }
            _listener = listener;
        }

        _cts = new CancellationTokenSource();
        _started = true;
        var token = _cts.Token;
        _listenTask = Task.Run(() => ListenLoopAsync(token), CancellationToken.None);
        _pushTask = Task.Run(() => PushLoopAsync(token), CancellationToken.None);
    }

    /// <summary>Captures a fresh snapshot and broadcasts it immediately to all connected WebSocket clients.</summary>
    public async Task BroadcastSnapshotAsync(CancellationToken cancellationToken = default)
    {
        if (_disposed || _clients.IsEmpty)
        {
            return;
        }

        var snapshot = await _agent.CaptureFullSnapshotAsync(_rootProvider(), cancellationToken);
        await BroadcastSnapshotCoreAsync(snapshot, excludeClientId: -1, cancellationToken);
    }

    private void StartOnEphemeralPort()
    {
        Exception? lastError = null;
        for (var attempt = 0; attempt < EphemeralPortRetries; attempt++)
        {
            var candidatePort = ProbeEphemeralPort();
            var url = $"http://127.0.0.1:{candidatePort}/";
            var listener = new HttpListener();
            listener.Prefixes.Add(url);
            try
            {
                listener.Start();
                _listener = listener;
                Port = candidatePort;
                EndpointUrl = url;
                WebSocketUrl = $"ws://127.0.0.1:{candidatePort}/ws";
                return;
            }
            catch (HttpListenerException ex)
            {
                lastError = ex;
                listener.Close();
            }
        }

        throw new InvalidOperationException("Failed to bind DevToolsRemoteServer to an ephemeral localhost port.", lastError);
    }

    private static int ProbeEphemeralPort()
    {
        using var probe = new TcpListener(IPAddress.Loopback, 0);
        probe.Start();
        return ((IPEndPoint)probe.LocalEndpoint).Port;
    }

    private async Task ListenLoopAsync(CancellationToken ct)
    {
        var listener = _listener;
        if (listener is null)
        {
            return;
        }

        while (!ct.IsCancellationRequested && listener.IsListening)
        {
            HttpListenerContext ctx;
            try
            {
                ctx = await listener.GetContextAsync().WaitAsync(ct);
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch (ObjectDisposedException)
            {
                break;
            }
            catch (HttpListenerException)
            {
                if (ct.IsCancellationRequested || !listener.IsListening)
                {
                    break;
                }
                continue;
            }
            catch
            {
                continue;
            }

            _ = Task.Run(() => HandleContextAsync(ctx, ct), CancellationToken.None);
        }
    }

    private async Task HandleContextAsync(HttpListenerContext ctx, CancellationToken ct)
    {
        try
        {
            var path = ctx.Request.Url?.AbsolutePath ?? "/";

            if (path.Equals("/ws", StringComparison.OrdinalIgnoreCase))
            {
                if (ctx.Request.IsWebSocketRequest)
                {
                    await HandleWebSocketAsync(ctx, ct);
                    return;
                }

                ctx.Response.Headers["Upgrade"] = "websocket";
                var upgradeErr = new DevToolsCommandResultDto(false, string.Empty, "WebSocket upgrade required on /ws.");
                var upgradeJson = JsonSerializer.Serialize(upgradeErr, DevToolsJsonContext.Default.DevToolsCommandResultDto);
                await WriteJsonResponseAsync(ctx.Response, HttpStatusCode.UpgradeRequired, upgradeJson, ct);
                ctx.Response.Close();
                return;
            }

            if (path.Equals("/api/snapshot", StringComparison.OrdinalIgnoreCase))
            {
                var snap = await _agent.CaptureFullSnapshotAsync(_rootProvider(), ct);
                var json = JsonSerializer.Serialize(snap, DevToolsJsonContext.Default.DevToolsFullSnapshotDto);
                await WriteJsonResponseAsync(ctx.Response, HttpStatusCode.OK, json, ct);
            }
            else if (path.Equals("/api/command", StringComparison.OrdinalIgnoreCase))
            {
                if (ctx.Request.HttpMethod.Equals("POST", StringComparison.OrdinalIgnoreCase))
                {
                    await HandleHttpCommandAsync(ctx, ct);
                }
                else
                {
                    ctx.Response.Headers["Allow"] = "POST";
                    var methodErr = new DevToolsCommandResultDto(false, string.Empty, "Only POST is allowed on /api/command.");
                    var methodJson = JsonSerializer.Serialize(methodErr, DevToolsJsonContext.Default.DevToolsCommandResultDto);
                    await WriteJsonResponseAsync(ctx.Response, HttpStatusCode.MethodNotAllowed, methodJson, ct);
                }
            }
            else
            {
                var html = Encoding.UTF8.GetBytes(InspectorHtml);
                ctx.Response.StatusCode = (int)HttpStatusCode.OK;
                ctx.Response.ContentType = "text/html; charset=utf-8";
                ctx.Response.ContentLength64 = html.Length;
                await ctx.Response.OutputStream.WriteAsync(html, ct);
            }

            ctx.Response.Close();
        }
        catch (OperationCanceledException)
        {
            TryCloseResponse(ctx.Response);
        }
        catch
        {
            TryCloseResponse(ctx.Response);
        }
    }

    private async Task HandleHttpCommandAsync(HttpListenerContext ctx, CancellationToken ct)
    {
        DevToolsCommandDto? command;
        try
        {
            var bodyBytes = await ReadBoundedStreamAsync(ctx.Request.InputStream, MaxIncomingPayloadBytes, ct);
            command = JsonSerializer.Deserialize(bodyBytes, DevToolsJsonContext.Default.DevToolsCommandDto);
        }
        catch (InvalidOperationException ex)
        {
            var tooLarge = new DevToolsCommandResultDto(false, string.Empty, ex.Message);
            var errJson = JsonSerializer.Serialize(tooLarge, DevToolsJsonContext.Default.DevToolsCommandResultDto);
            await WriteJsonResponseAsync(ctx.Response, HttpStatusCode.RequestEntityTooLarge, errJson, ct);
            return;
        }
        catch (JsonException ex)
        {
            var invalid = new DevToolsCommandResultDto(false, string.Empty, $"Invalid JSON payload: {ex.Message}");
            var errJson = JsonSerializer.Serialize(invalid, DevToolsJsonContext.Default.DevToolsCommandResultDto);
            await WriteJsonResponseAsync(ctx.Response, HttpStatusCode.BadRequest, errJson, ct);
            return;
        }

        if (command is null || string.IsNullOrWhiteSpace(command.Command))
        {
            var missing = new DevToolsCommandResultDto(false, string.Empty, "Missing 'command' property.");
            var errJson = JsonSerializer.Serialize(missing, DevToolsJsonContext.Default.DevToolsCommandResultDto);
            await WriteJsonResponseAsync(ctx.Response, HttpStatusCode.BadRequest, errJson, ct);
            return;
        }

        var result = await _agent.ExecuteCommandAsync(command, _rootProvider(), ct);
        var json = JsonSerializer.Serialize(result, DevToolsJsonContext.Default.DevToolsCommandResultDto);
        await WriteJsonResponseAsync(ctx.Response, HttpStatusCode.OK, json, ct);

        if (result.Success && !_clients.IsEmpty)
        {
            var snap = await _agent.CaptureFullSnapshotAsync(_rootProvider(), ct);
            await BroadcastSnapshotCoreAsync(snap, excludeClientId: -1, ct);
        }
    }

    private async Task HandleWebSocketAsync(HttpListenerContext ctx, CancellationToken ct)
    {
        HttpListenerWebSocketContext wsCtx;
        try
        {
            wsCtx = await ctx.AcceptWebSocketAsync(subProtocol: null);
        }
        catch
        {
            ctx.Response.StatusCode = (int)HttpStatusCode.BadRequest;
            TryCloseResponse(ctx.Response);
            return;
        }

        var clientId = Interlocked.Increment(ref _nextClientId);
        var session = new WsClientSession(wsCtx.WebSocket);
        _clients[clientId] = session;
        SignalClientConnected();

        try
        {
            // Push initial snapshot immediately upon WebSocket connect.
            var initialSnapshot = await _agent.CaptureFullSnapshotAsync(_rootProvider(), ct);
            var initialBytes = SerializeWsMessage(new DevToolsWsMessageDto("snapshot", Snapshot: initialSnapshot));
            if (!await session.TrySendUtf8Async(initialBytes, ct))
            {
                return;
            }

            var buffer = new byte[4096];
            using var messageStream = new MemoryStream(4096);

            while (!ct.IsCancellationRequested && session.Socket.State == WebSocketState.Open)
            {
                messageStream.SetLength(0);
                WebSocketReceiveResult receive;
                var oversized = false;

                do
                {
                    receive = await session.Socket.ReceiveAsync(buffer, ct);
                    if (receive.MessageType == WebSocketMessageType.Close)
                    {
                        await session.CloseQuietlyAsync();
                        return;
                    }

                    if (messageStream.Length + receive.Count > MaxIncomingPayloadBytes)
                    {
                        oversized = true;
                    }
                    else if (receive.Count > 0)
                    {
                        messageStream.Write(buffer, 0, receive.Count);
                    }
                }
                while (!receive.EndOfMessage);

                if (receive.MessageType != WebSocketMessageType.Text)
                {
                    continue;
                }

                if (oversized)
                {
                    var err = new DevToolsCommandResultDto(false, string.Empty, "Incoming WebSocket command exceeds 256 KB limit.");
                    var errBytes = SerializeWsMessage(new DevToolsWsMessageDto("commandResult", Result: err));
                    await session.TrySendUtf8Async(errBytes, ct);
                    continue;
                }

                DevToolsCommandDto? command;
                try
                {
                    var payload = messageStream.GetBuffer().AsSpan(0, (int)messageStream.Length);
                    command = JsonSerializer.Deserialize(payload, DevToolsJsonContext.Default.DevToolsCommandDto);
                }
                catch (JsonException ex)
                {
                    var err = new DevToolsCommandResultDto(false, string.Empty, $"Malformed command JSON: {ex.Message}");
                    var errBytes = SerializeWsMessage(new DevToolsWsMessageDto("commandResult", Result: err));
                    await session.TrySendUtf8Async(errBytes, ct);
                    continue;
                }

                if (command is null || string.IsNullOrWhiteSpace(command.Command))
                {
                    var err = new DevToolsCommandResultDto(false, string.Empty, "Command payload missing 'command' field.");
                    var errBytes = SerializeWsMessage(new DevToolsWsMessageDto("commandResult", Result: err));
                    await session.TrySendUtf8Async(errBytes, ct);
                    continue;
                }

                var result = await _agent.ExecuteCommandAsync(command, _rootProvider(), ct);
                var updatedSnapshot = await _agent.CaptureFullSnapshotAsync(_rootProvider(), ct);
                var replyBytes = SerializeWsMessage(new DevToolsWsMessageDto(
                    Type: "commandResult",
                    Snapshot: updatedSnapshot,
                    Result: result));

                if (!await session.TrySendUtf8Async(replyBytes, ct))
                {
                    return;
                }

                if (result.Success && _clients.Count > 1)
                {
                    await BroadcastSnapshotCoreAsync(updatedSnapshot, excludeClientId: clientId, ct);
                }
            }
        }
        catch (OperationCanceledException)
        {
            // Normal server shutdown.
        }
        catch (ObjectDisposedException)
        {
            // Server shut down while session was closing.
        }
        catch (WebSocketException)
        {
            // Client disconnected abruptly.
        }
        finally
        {
            _clients.TryRemove(clientId, out _);
            session.Dispose();
        }
    }

    private void SignalClientConnected()
    {
        if (_disposed)
        {
            return;
        }

        if (Interlocked.Exchange(ref _signalPending, 1) == 0)
        {
            try
            {
                _clientConnectedSignal.Release();
            }
            catch (ObjectDisposedException)
            {
                // Server already disposed.
            }
            catch (SemaphoreFullException)
            {
                // Signal already pending.
            }
        }
    }

    private async Task PushLoopAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            if (_clients.IsEmpty)
            {
                try
                {
                    await _clientConnectedSignal.WaitAsync(ct);
                }
                catch (OperationCanceledException)
                {
                    break;
                }
                catch (ObjectDisposedException)
                {
                    break;
                }

                Interlocked.Exchange(ref _signalPending, 0);
                if (_clients.IsEmpty)
                {
                    continue;
                }
            }

            try
            {
                var interval = PushInterval < TimeSpan.FromMilliseconds(20)
                    ? TimeSpan.FromMilliseconds(20)
                    : PushInterval;
                await Task.Delay(interval, _clock, ct);
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch (ObjectDisposedException)
            {
                break;
            }

            if (_clients.IsEmpty)
            {
                continue;
            }

            try
            {
                var snapshot = await _agent.CaptureFullSnapshotAsync(_rootProvider(), ct);
                await BroadcastSnapshotCoreAsync(snapshot, excludeClientId: -1, ct);
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch (ObjectDisposedException)
            {
                break;
            }
            catch
            {
                // Ignore transient capture or socket failure and continue loop.
            }
        }
    }

    private async Task BroadcastSnapshotCoreAsync(DevToolsFullSnapshotDto snapshot, long excludeClientId, CancellationToken ct)
    {
        if (_clients.IsEmpty)
        {
            return;
        }

        var payload = SerializeWsMessage(new DevToolsWsMessageDto("snapshot", Snapshot: snapshot));
        foreach (var pair in _clients)
        {
            if (pair.Key == excludeClientId)
            {
                continue;
            }

            var sent = await pair.Value.TrySendUtf8Async(payload, ct);
            if (!sent)
            {
                _clients.TryRemove(pair.Key, out _);
            }
        }
    }

    private static byte[] SerializeWsMessage(DevToolsWsMessageDto message)
        => JsonSerializer.SerializeToUtf8Bytes(message, DevToolsJsonContext.Default.DevToolsWsMessageDto);

    private static async Task WriteJsonResponseAsync(HttpListenerResponse response, HttpStatusCode status, string json, CancellationToken ct)
    {
        var bytes = Encoding.UTF8.GetBytes(json);
        response.StatusCode = (int)status;
        response.ContentType = "application/json; charset=utf-8";
        response.ContentLength64 = bytes.Length;
        await response.OutputStream.WriteAsync(bytes, ct);
    }

    private static async Task<byte[]> ReadBoundedStreamAsync(Stream stream, int maxBytes, CancellationToken ct)
    {
        using var ms = new MemoryStream();
        var buf = new byte[4096];
        int read;
        while ((read = await stream.ReadAsync(buf, ct)) > 0)
        {
            if (ms.Length + read > maxBytes)
            {
                throw new InvalidOperationException($"Request body exceeds maximum size of {maxBytes} bytes.");
            }
            ms.Write(buf, 0, read);
        }
        return ms.ToArray();
    }

    private static void TryCloseResponse(HttpListenerResponse response)
    {
        try
        {
            response.Close();
        }
        catch
        {
            // Ignore errors closing already-aborted responses.
        }
    }

    /// <summary>Stops the HTTP/WebSocket listener and closes all connected clients.</summary>
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }
        _disposed = true;

        _cts?.Cancel();

        foreach (var pair in _clients)
        {
            if (_clients.TryRemove(pair.Key, out var session))
            {
                session.AbortQuietly();
            }
        }

        if (_listener is not null)
        {
            try
            {
                if (_listener.IsListening)
                {
                    _listener.Stop();
                }
                _listener.Close();
            }
            catch
            {
                // Ignore listener teardown errors.
            }
            _listener = null;
        }

        var bgTasks = new List<Task>(2);
        if (_listenTask is not null) bgTasks.Add(_listenTask);
        if (_pushTask is not null) bgTasks.Add(_pushTask);
        if (bgTasks.Count > 0)
        {
            try
            {
                Task.WhenAll(bgTasks).Wait(TimeSpan.FromMilliseconds(500));
            }
            catch
            {
                // Best-effort drain of background loops before disposing CTS.
            }
        }
        _listenTask = null;
        _pushTask = null;

        _clientConnectedSignal.Dispose();
        _cts?.Dispose();
        _cts = null;
    }

    private const string InspectorHtml = """
<!doctype html>
<html lang="zh-CN">
<head>
<meta charset="utf-8" />
<meta name="viewport" content="width=device-width,initial-scale=1" />
<title>WowUI F12 DevTools v2</title>
<style>
  :root {
    --bg: #111318; --panel: #191d24; --panel-2: #202630; --border: #2e3644;
    --text: #e6ebf5; --muted: #8b95a7; --accent: #4096ff; --ok: #52c41a; --warn: #faad14; --err: #ff4d4f;
  }
  * { box-sizing: border-box; }
  body { margin:0; font-family: ui-monospace, SFMono-Regular, Consolas, "Segoe UI", monospace; background:var(--bg); color:var(--text); font-size:12px; }
  header { padding:10px 14px; background:var(--panel); border-bottom:1px solid var(--border); display:flex; flex-wrap:wrap; align-items:center; justify-content:space-between; gap:10px; }
  .brand { display:flex; align-items:center; gap:10px; }
  .pill { padding:2px 8px; border-radius:999px; font-size:11px; font-weight:600; background:#253349; color:#7cc0ff; border:1px solid #355078; }
  .pill.live { background:#16301b; color:#73d13d; border-color:#2b6333; }
  .pill.err { background:#38191c; color:#ff7875; border-color:#692c32; }
  .toolbar { display:flex; flex-wrap:wrap; align-items:center; gap:6px; }
  button { background:var(--panel-2); color:var(--text); border:1px solid var(--border); border-radius:5px; padding:4px 9px; cursor:pointer; font-family:inherit; font-size:11px; }
  button:hover { border-color:var(--accent); color:#fff; }
  button.active { background:#153459; border-color:var(--accent); color:#91caff; }
  input, select { background:#12161c; color:var(--text); border:1px solid var(--border); border-radius:4px; padding:4px 6px; font-family:inherit; font-size:11px; }
  input[type="number"] { width:64px; }
  main { display:grid; grid-template-columns: 1.15fr 1fr; gap:10px; padding:10px; }
  section { background:var(--panel); border:1px solid var(--border); border-radius:8px; padding:10px; display:flex; flex-direction:column; gap:8px; min-height:260px; }
  h3 { margin:0; color:var(--accent); font-size:12px; display:flex; justify-content:space-between; align-items:center; border-bottom:1px solid var(--border); padding-bottom:6px; }
  .split { display:grid; grid-template-columns: 1.1fr 0.9fr; gap:10px; min-height:240px; }
  .tree { overflow:auto; max-height:300px; background:#13171d; border:1px solid var(--border); border-radius:6px; padding:6px; }
  .tree-row { padding:3px 6px; border-radius:4px; cursor:pointer; white-space:nowrap; overflow:hidden; text-overflow:ellipsis; display:flex; align-items:center; gap:5px; }
  .tree-row:hover { background:#222a36; }
  .tree-row.selected { background:#183a66; outline:1px solid var(--accent); }
  .tag { color:#56b6c2; }
  .cls { color:#e5c07b; }
  .dbg { color:#c678dd; }
  .txt { color:#98c379; font-style:italic; }
  .rb { background:#591939; color:#ff85c0; font-size:10px; padding:0 4px; border-radius:3px; }
  .box-margin { background:rgba(246,178,107,0.18); border:1px dashed #f6b26b; padding:8px; border-radius:4px; text-align:center; }
  .box-border { background:rgba(255,229,153,0.16); border:1px solid #ffe599; padding:8px; border-radius:3px; }
  .box-padding { background:rgba(147,196,125,0.18); border:1px dashed #93c47d; padding:8px; border-radius:3px; }
  .box-content { background:rgba(111,168,220,0.28); border:1px solid #4096ff; padding:8px 4px; border-radius:2px; font-weight:600; color:#e6f4ff; }
  .box-label { font-size:10px; color:var(--muted); margin-bottom:4px; }
  .grid-2 { display:grid; grid-template-columns: 1fr 1fr; gap:6px; }
  .kv { display:flex; justify-content:space-between; align-items:center; background:#14181f; border:1px solid #262d39; border-radius:4px; padding:4px 7px; gap:6px; }
  .swatch { width:14px; height:14px; border-radius:3px; border:1px solid #4b5568; display:inline-block; vertical-align:middle; margin-right:5px; }
  .status-line { font-size:11px; color:var(--muted); min-height:16px; }
  canvas { width:100%; height:170px; background:#12161c; border:1px solid var(--border); border-radius:6px; display:block; }
  .legend { display:flex; flex-wrap:wrap; gap:10px; font-size:11px; color:var(--muted); }
  .legend span { display:inline-flex; align-items:center; gap:4px; }
  .dot { width:9px; height:9px; border-radius:2px; display:inline-block; }
  @media (max-width: 980px) { main, .split { grid-template-columns: 1fr; } }
</style>
</head>
<body>
<header>
  <div class="brand">
    <strong>WowUI F12 DevTools v2</strong>
    <span id="connPill" class="pill">Connecting WS...</span>
    <span id="summaryStats" class="status-line">FPS: --</span>
  </div>
  <div class="toolbar">
    <button id="btnBounds">Layout Bounds</button>
    <button id="btnRepaint">Repaint Boundaries</button>
    <button id="btnClearSel">Clear Selection</button>
    <input id="pickX" type="number" value="60" title="Logical X" />
    <input id="pickY" type="number" value="132" title="Logical Y" />
    <button id="btnPick">Pick (X,Y)</button>
  </div>
</header>

<main>
  <section>
    <h3><span>Elements Tree &amp; 4-Layer Box Model</span><span id="selectedLabel" class="status-line">No node selected</span></h3>
    <div class="split">
      <div id="tree" class="tree">Waiting for snapshot...</div>
      <div>
        <div class="box-margin">
          <div class="box-label" id="bmMargin">margin: 0</div>
          <div class="box-border">
            <div class="box-label" id="bmBorder">border: 0</div>
            <div class="box-padding">
              <div class="box-label" id="bmPadding">padding: 0</div>
              <div class="box-content" id="bmContent">0 x 0</div>
            </div>
          </div>
        </div>
        <div style="margin-top:8px; display:flex; flex-direction:column; gap:6px;">
          <strong style="color:#91caff;">Live Inline Style Editor</strong>
          <div style="display:flex; gap:6px; flex-wrap:wrap;">
            <select id="styleProp">
              <option value="background">background</option>
              <option value="color">color</option>
              <option value="borderColor">borderColor</option>
              <option value="borderRadius">borderRadius</option>
              <option value="fontSize">fontSize</option>
              <option value="opacity">opacity</option>
              <option value="width">width</option>
              <option value="height">height</option>
              <option value="padding">padding</option>
              <option value="margin">margin</option>
              <option value="translateX">translateX</option>
              <option value="translateY">translateY</option>
            </select>
            <input id="styleVal" type="text" value="#722ED1" placeholder="#1677FF / 0.8 / 16px" style="flex:1; min-width:110px;" />
            <button id="btnApplyStyle">Apply</button>
            <button id="btnClearStyle">Clear</button>
          </div>
          <div id="computedSummary" class="grid-2"></div>
          <div id="cmdStatus" class="status-line">Ready.</div>
        </div>
      </div>
    </div>
  </section>

  <section>
    <h3><span>Design Tokens &amp; Live Theme Editor</span><span id="themeHash" class="status-line">Hash: --</span></h3>
    <div class="toolbar">
      <button id="btnLight">Light</button>
      <button id="btnDark">Dark</button>
      <button id="btnCompact">Dark + Compact</button>
      <label style="display:inline-flex;align-items:center;gap:4px;">Primary <input id="primaryPicker" type="color" value="#1677ff" /></label>
      <label style="display:inline-flex;align-items:center;gap:4px;"><input id="motionToggle" type="checkbox" checked /> Motion</label>
      <button id="btnApplyTheme">Apply Tokens</button>
    </div>
    <div id="tokenGrid" class="grid-2"></div>
  </section>

  <section>
    <h3><span>6-Stage Frame Timing Flamegraph</span><span id="frameHeadline" class="status-line">0 frames</span></h3>
    <canvas id="flameCanvas" width="560" height="170"></canvas>
    <div class="legend">
      <span><i class="dot" style="background:#597ef7"></i>Input</span>
      <span><i class="dot" style="background:#b37feb"></i>Reactive</span>
      <span><i class="dot" style="background:#f759ab"></i>Style</span>
      <span><i class="dot" style="background:#ffa940"></i>Layout</span>
      <span><i class="dot" style="background:#73d13d"></i>Paint</span>
      <span><i class="dot" style="background:#36cfc9"></i>GPU</span>
      <span style="color:#52c41a;">--- 8.33ms (120fps)</span>
      <span style="color:#ff7875;">--- 16.67ms (60fps)</span>
    </div>
  </section>

  <section>
    <h3><span>Memory, GC &amp; GPU Texture Trend</span><span id="memHeadline" class="status-line">--</span></h3>
    <canvas id="memCanvas" width="560" height="170"></canvas>
    <div class="legend">
      <span><i class="dot" style="background:#4096ff"></i>Heap KB</span>
      <span><i class="dot" style="background:#73d13d"></i>Arena Nodes</span>
      <span><i class="dot" style="background:#faad14"></i>GPU Tex KB</span>
    </div>
    <div id="memGrid" class="grid-2"></div>
  </section>
</main>

<script>
(() => {
  let ws = null;
  let lastSnapshot = null;
  let lastThemeHash = null;
  let selectedNodeId = 0;
  let nodeIndex = new Map();
  let reqSeq = 1;
  let fallbackTimer = null;

  const $ = id => document.getElementById(id);

  function setConnState(text, cls) {
    const el = $('connPill');
    el.textContent = text;
    el.className = 'pill ' + (cls || '');
  }

  function sendCommand(payload) {
    payload.requestId = 'r' + (reqSeq++);
    if (ws && ws.readyState === WebSocket.OPEN) {
      ws.send(JSON.stringify(payload));
      return;
    }
    fetch('/api/command', {
      method: 'POST',
      headers: { 'Content-Type': 'application/json' },
      body: JSON.stringify(payload)
    })
      .then(r => r.json())
      .then(res => {
        $('cmdStatus').textContent = (res.success ? '[OK] ' : '[ERR] ') + (res.message || res.command);
        return fetch('/api/snapshot').then(r => r.json()).then(renderSnapshot);
      })
      .catch(e => { $('cmdStatus').textContent = '[ERR] ' + e.message; });
  }

  function connectWs() {
    const proto = location.protocol === 'https:' ? 'wss://' : 'ws://';
    ws = new WebSocket(proto + location.host + '/ws');
    ws.onopen = () => {
      setConnState('WebSocket Live', 'live');
      if (fallbackTimer) { clearInterval(fallbackTimer); fallbackTimer = null; }
    };
    ws.onmessage = ev => {
      try {
        const msg = JSON.parse(ev.data);
        if (msg.result) {
          $('cmdStatus').textContent = (msg.result.success ? '[OK] ' : '[ERR] ') + (msg.result.message || msg.result.command);
          if (typeof msg.result.selectedNodeId === 'number') {
            selectedNodeId = msg.result.selectedNodeId;
          }
        }
        if (msg.snapshot) {
          renderSnapshot(msg.snapshot);
        }
      } catch (e) {
        $('cmdStatus').textContent = '[ERR] Parse failure: ' + e.message;
      }
    };
    ws.onclose = () => {
      setConnState('Reconnecting...', 'err');
      if (!fallbackTimer) {
        fallbackTimer = setInterval(() => fetch('/api/snapshot').then(r => r.json()).then(renderSnapshot).catch(() => {}), 1500);
      }
      setTimeout(connectWs, 1200);
    };
    ws.onerror = () => setConnState('WS Error', 'err');
  }

  function indexNodes(node) {
    if (!node) return;
    nodeIndex.set(node.nodeId, node);
    if (node.children) {
      for (const c of node.children) indexNodes(c);
    }
  }

  function renderTree(root) {
    const container = $('tree');
    container.textContent = '';
    if (!root) {
      container.textContent = '(empty tree)';
      return;
    }
    const frag = document.createDocumentFragment();
    function walk(node, depth) {
      const row = document.createElement('div');
      row.className = 'tree-row' + (node.nodeId === selectedNodeId ? ' selected' : '');
      row.style.paddingLeft = (depth * 14 + 6) + 'px';
      row.onclick = () => {
        selectedNodeId = node.nodeId;
        sendCommand({ command: 'selectNode', nodeId: node.nodeId });
        renderSelectedNode();
      };

      const tag = document.createElement('span');
      tag.className = 'tag';
      tag.textContent = '<' + node.tag + '>';
      row.appendChild(tag);

      if (node.classes && node.classes.length) {
        const cls = document.createElement('span');
        cls.className = 'cls';
        cls.textContent = '.' + node.classes.join('.');
        row.appendChild(cls);
      }
      if (node.name) {
        const dbg = document.createElement('span');
        dbg.className = 'dbg';
        dbg.textContent = '#' + node.name;
        row.appendChild(dbg);
      }
      if (node.text) {
        const txt = document.createElement('span');
        txt.className = 'txt';
        txt.textContent = '"' + node.text.slice(0, 28) + (node.text.length > 28 ? '...' : '') + '"';
        row.appendChild(txt);
      }
      if (node.boundaryFlags && node.boundaryFlags.includes('RepaintBoundary')) {
        const rb = document.createElement('span');
        rb.className = 'rb';
        rb.textContent = 'RB';
        row.appendChild(rb);
      }

      frag.appendChild(row);
      if (node.children) {
        for (const c of node.children) walk(c, depth + 1);
      }
    }
    walk(root, 0);
    container.appendChild(frag);
  }

  function fmtInsets(i) {
    return i.top.toFixed(0) + ' ' + i.right.toFixed(0) + ' ' + i.bottom.toFixed(0) + ' ' + i.left.toFixed(0);
  }

  function renderSelectedNode() {
    const node = nodeIndex.get(selectedNodeId);
    if (!node) {
      $('selectedLabel').textContent = 'No node selected';
      $('bmMargin').textContent = 'margin: --';
      $('bmBorder').textContent = 'border: --';
      $('bmPadding').textContent = 'padding: --';
      $('bmContent').textContent = '-- x --';
      $('computedSummary').textContent = '';
      return;
    }

    $('selectedLabel').textContent = '<' + node.tag + '> #' + node.nodeId + (node.name ? ' (' + node.name + ')' : '');
    const bm = node.boxModel;
    $('bmMargin').textContent = 'margin: ' + fmtInsets(bm.margin);
    $('bmBorder').textContent = 'border: ' + fmtInsets(bm.border) + ' (' + bm.borderBox.width.toFixed(0) + 'x' + bm.borderBox.height.toFixed(0) + ')';
    $('bmPadding').textContent = 'padding: ' + fmtInsets(bm.padding);
    $('bmContent').textContent = bm.contentBox.width.toFixed(1) + ' x ' + bm.contentBox.height.toFixed(1) + ' @ (' + bm.borderBox.x.toFixed(0) + ',' + bm.borderBox.y.toFixed(0) + ')';

    const cs = node.computedStyle;
    const pairs = [
      ['bg', cs.backgroundHex, true],
      ['color', cs.textColorHex, true],
      ['border', cs.borderColorHex, true],
      ['radius', cs.borderRadius.toFixed(1) + 'px', false],
      ['font', cs.fontSize.toFixed(1) + 'px', false],
      ['opacity', cs.opacity.toFixed(2), false],
      ['translate', cs.translateX.toFixed(0) + ', ' + cs.translateY.toFixed(0), false],
      ['state', node.stateFlags, false]
    ];
    const grid = $('computedSummary');
    grid.textContent = '';
    for (const [k, v, isColor] of pairs) {
      const div = document.createElement('div');
      div.className = 'kv';
      const left = document.createElement('span');
      left.style.color = '#8b95a7';
      left.textContent = k;
      const right = document.createElement('span');
      if (isColor) {
        const sw = document.createElement('span');
        sw.className = 'swatch';
        sw.style.background = v;
        right.appendChild(sw);
      }
      right.appendChild(document.createTextNode(v));
      div.appendChild(left);
      div.appendChild(right);
      grid.appendChild(div);
    }
  }

  function renderTokens(theme) {
    $('themeHash').textContent = 'Hash: 0x' + theme.themeHash.toString(16).toUpperCase() + ' [' + theme.algorithms.join(', ') + ']';
    $('btnLight').classList.toggle('active', !theme.isDark && !theme.isCompact);
    $('btnDark').classList.toggle('active', theme.isDark && !theme.isCompact);
    $('btnCompact').classList.toggle('active', theme.isCompact);
    if (theme.themeHash !== lastThemeHash) {
      lastThemeHash = theme.themeHash;
      if (theme.colorPrimary && theme.colorPrimary.length === 7) {
        $('primaryPicker').value = theme.colorPrimary.toLowerCase();
      }
      $('motionToggle').checked = theme.motion !== false;
    }

    const items = [
      ['colorPrimary', theme.colorPrimary, true],
      ['colorBgContainer', theme.colorBgContainer, true],
      ['colorBgLayout', theme.colorBgLayout, true],
      ['colorText', theme.colorText, true],
      ['colorBorder', theme.colorBorder, true],
      ['borderRadius', theme.borderRadius + 'px', false],
      ['controlHeight', theme.controlHeight + 'px', false],
      ['paddingMD', theme.paddingMD + 'px', false]
    ];
    const grid = $('tokenGrid');
    grid.textContent = '';
    for (const [k, v, isColor] of items) {
      const div = document.createElement('div');
      div.className = 'kv';
      const l = document.createElement('span');
      l.style.color = '#8b95a7';
      l.textContent = k;
      const r = document.createElement('span');
      if (isColor) {
        const sw = document.createElement('span');
        sw.className = 'swatch';
        sw.style.background = v;
        r.appendChild(sw);
      }
      r.appendChild(document.createTextNode(v));
      div.appendChild(l);
      div.appendChild(r);
      grid.appendChild(div);
    }
  }

  function drawFlamegraph(frames) {
    const canvas = $('flameCanvas');
    const ctx = canvas.getContext('2d');
    const w = canvas.width, h = canvas.height;
    ctx.clearRect(0, 0, w, h);

    const slice = frames.slice(-48);
    if (!slice.length) {
      $('frameHeadline').textContent = '0 frames';
      return;
    }

    const latest = slice[slice.length - 1];
    $('frameHeadline').textContent =
      '#' + latest.frameNumber + ' Total ' + latest.totalFrameMs.toFixed(2) + 'ms | Alloc ' + latest.managedAllocatedBytesDelta + ' B | Cmds ' + latest.drawCommands;

    let maxMs = 18;
    for (const f of slice) maxMs = Math.max(maxMs, f.totalFrameMs * 1.15);

    const padB = 18, padT = 10, plotH = h - padB - padT;
    const barW = Math.max(4, (w - 16) / slice.length - 2);
    const stages = [
      ['inputMs', '#597ef7'],
      ['reactiveFlushMs', '#b37feb'],
      ['styleMs', '#f759ab'],
      ['layoutMs', '#ffa940'],
      ['paintRecordMs', '#73d13d'],
      ['gpuSubmitMs', '#36cfc9']
    ];

    slice.forEach((f, idx) => {
      const x = 8 + idx * ((w - 16) / slice.length);
      let y = h - padB;
      for (const [key, color] of stages) {
        const val = Math.max(0, f[key] || 0);
        const segH = (val / maxMs) * plotH;
        if (segH > 0.2) {
          y -= segH;
          ctx.fillStyle = color;
          ctx.fillRect(x, y, barW, segH);
        }
      }
    });

    function drawBudget(ms, color, label) {
      const y = h - padB - (ms / maxMs) * plotH;
      if (y < padT || y > h - padB) return;
      ctx.save();
      ctx.strokeStyle = color;
      ctx.setLineDash([5, 4]);
      ctx.beginPath();
      ctx.moveTo(0, y);
      ctx.lineTo(w, y);
      ctx.stroke();
      ctx.fillStyle = color;
      ctx.font = '10px monospace';
      ctx.fillText(label, 6, y - 3);
      ctx.restore();
    }
    drawBudget(8.33, '#52c41a', '8.33ms');
    drawBudget(16.67, '#ff7875', '16.67ms');
  }

  function drawMemoryTrend(samples, mem) {
    const canvas = $('memCanvas');
    const ctx = canvas.getContext('2d');
    const w = canvas.width, h = canvas.height;
    ctx.clearRect(0, 0, w, h);

    $('memHeadline').textContent =
      'Heap ' + (mem.managedHeapBytes / 1024).toFixed(0) + ' KB | GC ' + mem.gen0Collections + '/' + mem.gen1Collections + '/' + mem.gen2Collections + ' | Tex ' + (mem.gpuTextureMemoryBytes / 1024).toFixed(1) + ' KB';

    const list = samples && samples.length ? samples : [];
    if (list.length >= 2) {
      function plotSeries(values, color) {
        let min = Math.min(...values), max = Math.max(...values);
        if (max <= min) { max = min + 1; }
        ctx.strokeStyle = color;
        ctx.lineWidth = 1.8;
        ctx.beginPath();
        values.forEach((v, i) => {
          const x = 8 + (i / (values.length - 1)) * (w - 16);
          const y = h - 14 - ((v - min) / (max - min)) * (h - 28);
          if (i === 0) ctx.moveTo(x, y); else ctx.lineTo(x, y);
        });
        ctx.stroke();
      }
      plotSeries(list.map(s => s.managedHeapBytes / 1024), '#4096ff');
      plotSeries(list.map(s => s.arenaActiveNodes), '#73d13d');
      plotSeries(list.map(s => s.gpuTextureMemoryBytes / 1024), '#faad14');
    }

    const stats = [
      ['Arena Nodes', mem.arenaActiveNodes + ' / ' + mem.arenaCapacity],
      ['Style Cache', mem.cachedStyleSheets + ' (' + mem.styleCacheHits + 'H/' + mem.styleCacheMisses + 'M)'],
      ['RepaintBoundary', mem.repaintBoundaryCount + ' (' + (mem.repaintBoundaryHitRate * 100).toFixed(1) + '%)'],
      ['GPU Backend', mem.gpuBackendName],
      ['GPU Textures', mem.gpuCachedTextures + ' (' + (mem.gpuTextureMemoryBytes / 1024).toFixed(1) + ' KB)'],
      ['Est GPU Mem', (mem.estimatedGpuMemoryBytes / 1024).toFixed(1) + ' KB']
    ];
    const grid = $('memGrid');
    grid.textContent = '';
    for (const [k, v] of stats) {
      const div = document.createElement('div');
      div.className = 'kv';
      const l = document.createElement('span');
      l.style.color = '#8b95a7';
      l.textContent = k;
      const r = document.createElement('span');
      r.textContent = v;
      div.appendChild(l);
      div.appendChild(r);
      grid.appendChild(div);
    }
  }

  function renderSnapshot(snap) {
    lastSnapshot = snap;
    if (typeof snap.selectedNodeId === 'number') {
      selectedNodeId = snap.selectedNodeId;
    }
    $('btnBounds').classList.toggle('active', !!snap.showLayoutBounds);
    $('btnRepaint').classList.toggle('active', !!snap.showRepaintBoundaries);
    $('summaryStats').textContent =
      'FPS ' + snap.averageFps.toFixed(1) +
      ' | Nodes ' + snap.memory.arenaActiveNodes +
      ' | RB ' + (snap.memory.repaintBoundaryHitRate * 100).toFixed(0) + '%' +
      ' | Tex ' + (snap.memory.gpuTextureMemoryBytes / 1024).toFixed(1) + 'KB';

    nodeIndex = new Map();
    indexNodes(snap.rootElement);
    renderTree(snap.rootElement);
    renderSelectedNode();
    renderTokens(snap.theme);
    drawFlamegraph(snap.recentFrames || []);
    drawMemoryTrend(snap.memoryTrend || [], snap.memory);
  }

  $('btnBounds').onclick = () => sendCommand({ command: 'setOverlayFlags', showLayoutBounds: !(lastSnapshot && lastSnapshot.showLayoutBounds) });
  $('btnRepaint').onclick = () => sendCommand({ command: 'setOverlayFlags', showRepaintBoundaries: !(lastSnapshot && lastSnapshot.showRepaintBoundaries) });
  $('btnClearSel').onclick = () => { selectedNodeId = 0; sendCommand({ command: 'setOverlayFlags', clearSelection: true }); };
  $('btnPick').onclick = () => sendCommand({ command: 'pickAt', x: parseFloat($('pickX').value) || 0, y: parseFloat($('pickY').value) || 0 });
  $('btnApplyStyle').onclick = () => {
    if (!selectedNodeId) { $('cmdStatus').textContent = '[ERR] Select a node first.'; return; }
    sendCommand({ command: 'setInlineStyle', nodeId: selectedNodeId, property: $('styleProp').value, value: $('styleVal').value });
  };
  $('btnClearStyle').onclick = () => {
    if (!selectedNodeId) { $('cmdStatus').textContent = '[ERR] Select a node first.'; return; }
    sendCommand({ command: 'clearInlineStyle', nodeId: selectedNodeId });
  };
  $('btnLight').onclick = () => sendCommand({ command: 'updateTheme', preset: 'light', primaryHex: $('primaryPicker').value, motion: $('motionToggle').checked });
  $('btnDark').onclick = () => sendCommand({ command: 'updateTheme', preset: 'dark', primaryHex: $('primaryPicker').value, motion: $('motionToggle').checked });
  $('btnCompact').onclick = () => sendCommand({ command: 'updateTheme', preset: 'compact', primaryHex: $('primaryPicker').value, motion: $('motionToggle').checked });
  $('btnApplyTheme').onclick = () => sendCommand({ command: 'updateTheme', primaryHex: $('primaryPicker').value, motion: $('motionToggle').checked });

  connectWs();
})();
</script>
</body>
</html>
""";
}
