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
    private const int MaxConcurrentClients = 32;
    private const int MaxConcurrentRequests = 64;
    private const int EphemeralPortRetries = 8;
    private static readonly TimeSpan PerClientSendTimeout = TimeSpan.FromSeconds(2);

    /// <summary>
    /// Refcounted WebSocket session wrapper ensuring <see cref="Socket"/> and <see cref="_sendLock"/>
    /// are never disposed while a concurrent broadcast send is in flight.
    /// </summary>
    private sealed class WsClientSession(WebSocket socket) : IDisposable
    {
        private readonly SemaphoreSlim _sendLock = new(1, 1);
        private int _refCount = 1;
        private int _ownerDisposed;
        private int _closing;

        public WebSocket Socket { get; } = socket;

        public bool IsClosingOrClosed
            => Volatile.Read(ref _closing) != 0 || Socket.State != WebSocketState.Open;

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
                if (Volatile.Read(ref _closing) != 0 || Socket.State != WebSocketState.Open)
                {
                    return false;
                }

                using var sendCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                sendCts.CancelAfter(PerClientSendTimeout);

                await _sendLock.WaitAsync(sendCts.Token);
                try
                {
                    if (Volatile.Read(ref _closing) != 0 || Socket.State != WebSocketState.Open)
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

        public async Task CloseQuietlyAsync(WebSocketCloseStatus status = WebSocketCloseStatus.NormalClosure, string description = "Server closing")
        {
            Interlocked.Exchange(ref _closing, 1);
            if (!TryAddRef())
            {
                return;
            }
            try
            {
                using var closeCts = new CancellationTokenSource(TimeSpan.FromMilliseconds(500));
                await _sendLock.WaitAsync(closeCts.Token);
                try
                {
                    if (Socket.State is WebSocketState.Open or WebSocketState.CloseReceived)
                    {
                        await Socket.CloseOutputAsync(status, description, closeCts.Token);
                    }
                }
                finally
                {
                    _sendLock.Release();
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
    private int _activeRequestCount;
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

            if (Interlocked.Increment(ref _activeRequestCount) > MaxConcurrentRequests)
            {
                Interlocked.Decrement(ref _activeRequestCount);
                try
                {
                    ctx.Response.StatusCode = (int)HttpStatusCode.ServiceUnavailable;
                    ctx.Response.Close();
                }
                catch
                {
                    TryCloseResponse(ctx.Response);
                }
                continue;
            }

            _ = Task.Run(async () =>
            {
                try
                {
                    await HandleContextAsync(ctx, ct);
                }
                finally
                {
                    Interlocked.Decrement(ref _activeRequestCount);
                }
            }, CancellationToken.None);
        }
    }

    private bool IsAllowedLoopbackHost(string? hostHeader)
    {
        if (string.IsNullOrWhiteSpace(hostHeader))
        {
            return false;
        }

        if (!Uri.TryCreate($"http://{hostHeader.Trim()}", UriKind.Absolute, out var parsed))
        {
            return false;
        }

        return parsed.Port == Port && IsLoopbackHostName(parsed.Host);
    }

    private bool IsAllowedRequestOrigin(HttpListenerRequest request)
    {
        // Reject cross-site browser requests advertised via Fetch Metadata when present.
        var fetchSite = request.Headers["Sec-Fetch-Site"];
        if (!string.IsNullOrEmpty(fetchSite)
            && !fetchSite.Equals("same-origin", StringComparison.OrdinalIgnoreCase)
            && !fetchSite.Equals("none", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        var origin = request.Headers["Origin"];
        if (string.IsNullOrWhiteSpace(origin))
        {
            // Non-browser local CLI/test clients omit Origin.
            return true;
        }

        if (!Uri.TryCreate(origin.Trim(), UriKind.Absolute, out var originUri))
        {
            return false;
        }

        return originUri.Scheme.Equals("http", StringComparison.OrdinalIgnoreCase)
            && originUri.Port == Port
            && IsLoopbackHostName(originUri.Host);
    }

    private static bool IsLoopbackHostName(string host)
        => host.Equals("127.0.0.1", StringComparison.OrdinalIgnoreCase)
        || host.Equals("localhost", StringComparison.OrdinalIgnoreCase)
        || host.Equals("::1", StringComparison.OrdinalIgnoreCase)
        || host.Equals("[::1]", StringComparison.OrdinalIgnoreCase);

    private static bool IsJsonContentType(string? contentType)
    {
        if (string.IsNullOrWhiteSpace(contentType))
        {
            return false;
        }

        var span = contentType.AsSpan().Trim();
        var semi = span.IndexOf(';');
        var mediaType = (semi >= 0 ? span[..semi] : span).Trim();
        return mediaType.Equals("application/json", StringComparison.OrdinalIgnoreCase)
            || mediaType.EndsWith("+json", StringComparison.OrdinalIgnoreCase);
    }

    private async Task HandleContextAsync(HttpListenerContext ctx, CancellationToken ct)
    {
        try
        {
            if (!IsAllowedLoopbackHost(ctx.Request.Headers["Host"]) || !IsAllowedRequestOrigin(ctx.Request))
            {
                var forbidden = new DevToolsCommandResultDto(false, string.Empty, "Forbidden: cross-origin or invalid Host request rejected.");
                var forbiddenJson = JsonSerializer.Serialize(forbidden, DevToolsJsonContext.Default.DevToolsCommandResultDto);
                await WriteJsonResponseAsync(ctx.Response, HttpStatusCode.Forbidden, forbiddenJson, ct);
                ctx.Response.Close();
                return;
            }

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
                    if (!IsJsonContentType(ctx.Request.ContentType))
                    {
                        var mediaErr = new DevToolsCommandResultDto(false, string.Empty, "Unsupported Media Type: Content-Type must be application/json.");
                        var mediaJson = JsonSerializer.Serialize(mediaErr, DevToolsJsonContext.Default.DevToolsCommandResultDto);
                        await WriteJsonResponseAsync(ctx.Response, HttpStatusCode.UnsupportedMediaType, mediaJson, ct);
                    }
                    else
                    {
                        await HandleHttpCommandAsync(ctx, ct);
                    }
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
        if (_clients.Count >= MaxConcurrentClients)
        {
            var limitErr = new DevToolsCommandResultDto(false, string.Empty, "Maximum concurrent DevTools WebSocket clients reached.");
            var limitJson = JsonSerializer.Serialize(limitErr, DevToolsJsonContext.Default.DevToolsCommandResultDto);
            await WriteJsonResponseAsync(ctx.Response, HttpStatusCode.ServiceUnavailable, limitJson, ct);
            ctx.Response.Close();
            return;
        }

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
                        _clients.TryRemove(clientId, out _);
                        await session.CloseQuietlyAsync();
                        return;
                    }

                    if (messageStream.Length + receive.Count > MaxIncomingPayloadBytes)
                    {
                        oversized = true;
                        break;
                    }
                    else if (receive.Count > 0)
                    {
                        messageStream.Write(buffer, 0, receive.Count);
                    }
                }
                while (!receive.EndOfMessage);

                if (oversized)
                {
                    _clients.TryRemove(clientId, out _);
                    var err = new DevToolsCommandResultDto(false, string.Empty, "Incoming WebSocket command exceeds 256 KB limit.");
                    var errBytes = SerializeWsMessage(new DevToolsWsMessageDto("commandResult", Result: err));
                    _ = await session.TrySendUtf8Async(errBytes, ct);
                    await session.CloseQuietlyAsync(WebSocketCloseStatus.MessageTooBig, "Incoming WebSocket command exceeds 256 KB limit.");
                    return;
                }

                if (receive.MessageType != WebSocketMessageType.Text)
                {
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
                Interlocked.Exchange(ref _signalPending, 0);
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
                if (_clients.TryRemove(pair.Key, out var failedSession) && !failedSession.IsClosingOrClosed)
                {
                    failedSession.AbortQuietly();
                }
            }
        }
    }

    private static byte[] SerializeWsMessage(DevToolsWsMessageDto message)
        => JsonSerializer.SerializeToUtf8Bytes(message, DevToolsJsonContext.Default.DevToolsWsMessageDto);

    private static async Task WriteJsonResponseAsync(HttpListenerResponse response, HttpStatusCode status, string json, CancellationToken ct)
    {
        var bytes = Encoding.UTF8.GetBytes(json);
        response.StatusCode = (int)status;
        if ((int)status >= 400)
        {
            response.KeepAlive = false;
        }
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
    --bg: #14171d; --surface: #1b1f27; --surface-2: #222733; --surface-3: #101318;
    --border: #2e3545; --text: #e6ecf7; --muted: #8a96ab; --dim: #5c677d; --accent: #4096ff;
    --cyan: #36cfc9; --ok: #52c41a; --warn: #faad14; --err: #ff4d4f; --magenta: #ff6496;
  }
  * { box-sizing: border-box; }
  html, body { height: 100%; margin: 0; }
  body { display: flex; flex-direction: column; font-family: ui-monospace, SFMono-Regular, Consolas, "Segoe UI", monospace; background: var(--bg); color: var(--text); font-size: 12px; overflow: hidden; }
  .topbar { display: flex; align-items: center; justify-content: space-between; gap: 8px; padding: 0 10px; height: 38px; background: var(--surface); border-bottom: 1px solid var(--border); flex-shrink: 0; }
  .topbar-left, .topbar-right { display: flex; align-items: center; gap: 6px; min-width: 0; }
  .tabs { display: flex; align-items: stretch; height: 38px; gap: 2px; margin-left: 6px; }
  .tab { background: transparent; border: none; border-bottom: 2px solid transparent; border-radius: 0; color: var(--muted); padding: 0 12px; font-size: 12px; font-weight: 600; cursor: pointer; }
  .tab:hover { color: var(--text); background: rgba(255,255,255,0.03); }
  .tab.active { color: #91caff; border-bottom-color: var(--accent); background: rgba(64,150,255,0.08); }
  .subtabs { display: flex; gap: 4px; border-bottom: 1px solid var(--border); padding-bottom: 6px; margin-bottom: 2px; flex-shrink: 0; }
  .subtab { flex: 1; padding: 4px 8px; background: var(--surface-3); border: 1px solid var(--border); color: var(--muted); font-weight: 600; }
  .subtab.active { background: #153459; border-color: var(--accent); color: #91caff; }
  .subpane { display: none; flex-direction: column; gap: 8px; }
  .subpane.active { display: flex; }
  .pill { padding: 2px 8px; border-radius: 999px; font-size: 11px; font-weight: 600; background: #233046; color: #8cc4ff; border: 1px solid #355078; white-space: nowrap; }
  .pill.live { background: #142f1a; color: #73d13d; border-color: #2b6333; }
  .pill.err { background: #38191c; color: #ff7875; border-color: #692c32; }
  button { background: var(--surface-2); color: var(--text); border: 1px solid var(--border); border-radius: 4px; padding: 4px 8px; cursor: pointer; font-family: inherit; font-size: 11px; transition: border-color .12s, background .12s; }
  button:hover { border-color: var(--accent); color: #fff; }
  button:disabled { opacity: 0.42; cursor: not-allowed; }
  button.active { background: #153459; border-color: var(--accent); color: #91caff; }
  button.picker-on { background: #113e42; border-color: var(--cyan); color: #87e8de; }
  button.magenta-on { background: #4e1634; border-color: var(--magenta); color: #ffadd2; }
  button.danger { background: #381b22; border-color: #7d303c; color: #ffa39e; }
  button.danger:hover { background: #5a222d; border-color: var(--err); color: #fff; }
  button.mini { padding: 2px 6px; font-size: 10.5px; }
  input, select, textarea { background: var(--surface-3); color: var(--text); border: 1px solid var(--border); border-radius: 4px; padding: 4px 6px; font-family: inherit; font-size: 11px; }
  input:focus, select:focus, textarea:focus { outline: 1px solid var(--accent); border-color: var(--accent); }
  input[type="color"] { width: 26px; height: 22px; padding: 1px; cursor: pointer; }
  input[type="range"] { padding: 0; accent-color: var(--accent); }
  input[type="checkbox"] { width: 13px; height: 13px; margin: 0; accent-color: var(--accent); cursor: pointer; }
  .workspace { flex: 1; min-height: 0; overflow: hidden; display: flex; flex-direction: column; }
  .panel-view { display: none; flex: 1; min-height: 0; overflow: auto; padding: 8px; gap: 8px; }
  .panel-view.active { display: flex; }
  .elements-split { flex: 1; min-height: 0; display: flex; gap: 0; }
  .pane-left { width: 52%; min-width: 260px; display: flex; flex-direction: column; gap: 8px; min-height: 0; padding-right: 4px; }
  .pane-splitter { width: 6px; cursor: col-resize; background: transparent; border-radius: 3px; flex-shrink: 0; transition: background .12s; }
  .pane-splitter:hover, .pane-splitter.dragging { background: rgba(64,150,255,0.55); }
  .pane-right { flex: 1; min-width: 280px; display: flex; flex-direction: column; gap: 8px; min-height: 0; padding-left: 4px; overflow: auto; }
  .card { background: var(--surface); border: 1px solid var(--border); border-radius: 7px; padding: 9px; display: flex; flex-direction: column; gap: 7px; }
  .card-hd { display: flex; justify-content: space-between; align-items: center; gap: 8px; border-bottom: 1px solid var(--border); padding-bottom: 5px; font-weight: 600; color: #91caff; font-size: 12px; }
  .row { display: flex; align-items: center; gap: 6px; flex-wrap: wrap; }
  .tree-wrap { flex: 1; min-height: 180px; overflow: auto; background: var(--surface-3); border: 1px solid var(--border); border-radius: 5px; padding: 5px; outline: none; }
  .tree-row { padding: 3px 6px; border-radius: 4px; cursor: pointer; white-space: nowrap; display: flex; align-items: center; gap: 5px; user-select: none; }
  .tree-row:hover { background: #1e2634; }
  .tree-row.selected { background: #173a68; outline: 1px solid var(--accent); }
  .tree-row.match { background: rgba(250,173,20,0.16); }
  .tree-row.hidden-node { opacity: 0.48; }
  .twisty { display: inline-block; width: 12px; color: var(--muted); text-align: center; cursor: pointer; }
  .tag { color: #56b6c2; }
  .cls { color: #e5c07b; }
  .dbg { color: #c678dd; }
  .txt { color: #98c379; font-style: italic; cursor: text; padding: 0 3px; border-radius: 2px; }
  .txt:hover { background: rgba(152,195,121,0.14); }
  .attr-badge { color: #79c0ff; font-size: 10.5px; }
  .rb { background: #591939; color: #ff85c0; font-size: 10px; padding: 0 4px; border-radius: 3px; }
  .hid-pill { background: #332717; color: #faad14; font-size: 10px; padding: 0 4px; border-radius: 3px; }
  .mod-dot { color: var(--warn); font-weight: 700; }
  .breadcrumb { display: flex; align-items: center; gap: 4px; flex-wrap: wrap; font-size: 11px; color: var(--muted); padding: 4px 6px; background: var(--surface-3); border: 1px solid var(--border); border-radius: 4px; }
  .crumb-btn { background: transparent; border: none; color: #91caff; padding: 1px 4px; font-size: 11px; }
  .crumb-btn:hover { background: rgba(64,150,255,0.16); border-radius: 3px; }
  .box-diagram { display: flex; flex-direction: column; align-items: stretch; font-size: 10.5px; user-select: none; }
  .box-layer { border-radius: 4px; padding: 4px 6px; display: flex; flex-direction: column; gap: 3px; }
  .box-margin { background: rgba(246,178,107,0.16); border: 1px dashed #f6b26b; }
  .box-border { background: rgba(255,229,153,0.14); border: 1px solid #ffe599; }
  .box-padding { background: rgba(147,196,125,0.16); border: 1px dashed #93c47d; }
  .box-content { background: rgba(111,168,220,0.28); border: 1px solid var(--accent); padding: 8px 6px; border-radius: 3px; text-align: center; font-weight: 600; color: #e6f4ff; }
  .box-mid { display: flex; align-items: center; gap: 4px; }
  .box-mid > .box-layer, .box-mid > .box-content { flex: 1; }
  .box-top, .box-bot { text-align: center; position: relative; }
  .box-tag { position: absolute; left: 2px; top: 0; font-size: 9.5px; opacity: 0.72; }
  .box-side { min-width: 24px; text-align: center; }
  .box-edit { cursor: pointer; padding: 1px 4px; border-radius: 3px; display: inline-block; }
  .box-edit:hover { background: rgba(255,255,255,0.18); color: #fff; }
  .chip { display: inline-flex; align-items: center; gap: 4px; padding: 2px 6px; border-radius: 4px; background: #1e2838; border: 1px solid #354764; font-size: 11px; }
  .chip button { padding: 0 4px; border: none; background: transparent; color: #ff8585; }
  .rule-box { background: var(--surface-3); border: 1px solid var(--border); border-radius: 6px; padding: 7px 8px; display: flex; flex-direction: column; gap: 4px; }
  .rule-box.modified { border-color: #7d5b1e; }
  .rule-hd { display: flex; justify-content: space-between; align-items: center; gap: 6px; font-size: 11.5px; }
  .rule-sel { color: #e5c07b; font-weight: 600; }
  .rule-src { color: var(--muted); font-size: 10.5px; }
  .decl-row { display: flex; align-items: center; gap: 6px; padding: 2px 4px; border-radius: 3px; font-size: 11.5px; }
  .decl-row:hover { background: #1a2130; }
  .decl-row.disabled { opacity: 0.5; text-decoration: line-through; }
  .decl-row.overridden .prop-k, .decl-row.overridden .prop-v { text-decoration: line-through; opacity: 0.52; }
  .prop-k { color: #79c0ff; }
  .prop-v { color: #ffa657; cursor: text; padding: 0 3px; border-radius: 3px; }
  .prop-v:hover { background: rgba(255,166,87,0.16); }
  .inline-edit { padding: 1px 4px; font-size: 11px; min-width: 72px; }
  .slider-grid { display: grid; grid-template-columns: 78px 1fr 48px; align-items: center; gap: 5px; font-size: 11px; }
  .grid-2 { display: grid; grid-template-columns: 1fr 1fr; gap: 6px; }
  .grid-4 { display: grid; grid-template-columns: repeat(4, 1fr); gap: 8px; }
  .kpi { background: var(--surface-3); border: 1px solid var(--border); border-radius: 6px; padding: 8px 10px; display: flex; flex-direction: column; gap: 3px; }
  .kpi-lbl { font-size: 10px; color: var(--muted); }
  .kpi-val { font-size: 16px; font-weight: 700; color: var(--text); }
  .kv { display: flex; justify-content: space-between; align-items: center; background: var(--surface-3); border: 1px solid #262d39; border-radius: 4px; padding: 4px 7px; gap: 6px; }
  .swatch { width: 12px; height: 12px; border-radius: 3px; border: 1px solid #556178; display: inline-block; vertical-align: middle; flex-shrink: 0; }
  canvas { width: 100%; background: var(--surface-3); border: 1px solid var(--border); border-radius: 6px; display: block; }
  .minimap-canvas { height: 136px; cursor: crosshair; }
  .chart-canvas { height: 220px; }
  .legend { display: flex; flex-wrap: wrap; gap: 12px; font-size: 11px; color: var(--muted); }
  .legend span { display: inline-flex; align-items: center; gap: 4px; }
  .dot { width: 9px; height: 9px; border-radius: 2px; display: inline-block; }
  table { width: 100%; border-collapse: collapse; font-size: 11px; background: var(--surface-3); border: 1px solid var(--border); border-radius: 6px; overflow: hidden; }
  th, td { text-align: left; padding: 6px 8px; border-bottom: 1px solid #232a36; }
  th { color: #91caff; background: #181d26; }
  .delta-pos { color: #ff7875; font-weight: 600; }
  .delta-ok { color: #73d13d; font-weight: 600; }
  .statusbar { height: 24px; padding: 0 10px; background: var(--surface); border-top: 1px solid var(--border); display: flex; align-items: center; justify-content: space-between; font-size: 11px; color: var(--muted); flex-shrink: 0; }
  @media (max-width: 960px) { .elements-split { flex-direction: column; } .pane-left { width: 100% !important; padding-right: 0; } .pane-splitter { display: none; } .pane-right { padding-left: 0; } .grid-4 { grid-template-columns: 1fr 1fr; } }
</style>
</head>
<body>
<div class="topbar">
  <div class="topbar-left">
    <button id="btnPicker" title="Toggle Element Picker in native window (Ctrl+Shift+C)">Pick Element</button>
    <div class="tabs">
      <button class="tab active" data-tab="elements">Elements</button>
      <button class="tab" data-tab="performance">Performance</button>
      <button class="tab" data-tab="memory">Memory</button>
      <button class="tab" data-tab="tokens">Tokens</button>
    </div>
  </div>
  <div class="topbar-right">
    <button id="btnUndo" title="Undo last DevTools edit (Ctrl+Z)" disabled>↶ Undo</button>
    <button id="btnRedo" title="Redo DevTools edit (Ctrl+Y)" disabled>↷ Redo</button>
    <button id="btnBounds">Bounds</button>
    <button id="btnRepaint">Repaint</button>
    <button id="btnForceGcTop">Force GC</button>
    <span id="summaryStats" class="pill">FPS --</span>
    <span id="connPill" class="pill">Connecting WS...</span>
  </div>
</div>

<div class="workspace">
  <!-- TAB 1: CHROME F12 ELEMENTS, CASCADE STYLES & LIVE CONTENT EDITOR -->
  <div id="tab-elements" class="panel-view active">
    <div class="elements-split" id="elementsSplit">
      <div class="pane-left" id="paneLeft">
        <div class="card" style="flex:1; min-height:0;">
          <div class="card-hd">
            <span>Elements Tree (Double-click text to edit · H hide · Del delete)</span>
            <div class="row">
              <input id="treeFilter" type="text" placeholder="Filter tag / .class / #name / text..." style="width:170px;" />
              <button class="mini" id="btnExpandAll">Expand</button>
              <button class="mini" id="btnCollapseAll">Collapse</button>
              <button class="mini" id="btnClearSel">Clear</button>
            </div>
          </div>
          <div class="row">
            <button class="mini" id="btnQuickDiv" title="Append child &lt;div&gt;">+ Div</button>
            <button class="mini" id="btnQuickTxt" title="Append child &lt;text&gt;">+ Text</button>
            <button class="mini" id="btnQuickBtn" title="Append child &lt;button&gt;">+ Button</button>
            <button class="mini" id="btnQuickDup" title="Duplicate selected node">Duplicate</button>
            <button class="mini" id="btnQuickHide" title="Toggle display: none (H)">Hide (H)</button>
            <button class="mini" id="btnQuickUp" title="Move node before previous sibling">↑ Up</button>
            <button class="mini" id="btnQuickDown" title="Move node after next sibling">↓ Down</button>
            <button class="mini danger" id="btnQuickDel" title="Delete selected node (Del)">Delete</button>
          </div>
          <div id="breadcrumb" class="breadcrumb">No element selected</div>
          <div id="tree" class="tree-wrap" tabindex="0">Waiting for WebSocket snapshot...</div>
        </div>
        <div class="card">
          <div class="card-hd">
            <span>Interactive Viewport Minimap (Hover to Highlight, Click to Pick)</span>
            <span id="vpLabel" style="color:var(--muted); font-weight:400;">--</span>
          </div>
          <canvas id="viewportCanvas" class="minimap-canvas" width="520" height="136"></canvas>
        </div>
      </div>

      <div class="pane-splitter" id="paneSplitter" title="Drag to resize"></div>

      <div class="pane-right" id="paneRight">
        <div class="card" style="padding:7px 9px;">
          <div class="row" style="justify-content:space-between;">
            <span id="selectedLabel" style="font-weight:600; color:#91caff;">No node selected</span>
            <div class="row">
              <button class="mini" id="btnCopyCss" title="Copy modified CSS to clipboard">Copy CSS</button>
              <button class="mini danger" id="btnClearStyle">Clear Inline</button>
            </div>
          </div>
          <div class="subtabs">
            <button class="subtab active" data-subtab="styles">Styles</button>
            <button class="subtab" data-subtab="computed">Computed &amp; Box</button>
            <button class="subtab" data-subtab="content">Content &amp; DOM</button>
          </div>

          <!-- SUBTAB 1: STYLES (element.style + Matched CSS Rules Cascade + Visual Tweaks) -->
          <div id="sub-styles" class="subpane active">
            <div class="row">
              <span style="color:var(--muted);">:hov</span>
              <button class="mini hov-btn" data-state="hover">:hover</button>
              <button class="mini hov-btn" data-state="active">:active</button>
              <button class="mini hov-btn" data-state="focus">:focus</button>
              <button class="mini hov-btn" data-state="focus-visible">:focus-visible</button>
              <button class="mini hov-btn" data-state="disabled">:disabled</button>
              <button class="mini hov-btn" data-state="loading">:loading</button>
            </div>

            <div class="rule-box">
              <div class="rule-hd">
                <span class="rule-sel">Live Inline Style Editor (element.style)</span>
                <span class="rule-src">Click value to edit · ↑/↓ nudge</span>
              </div>
              <div id="inlineOverrides"><span style="color:var(--muted);">element.style { /* no overrides */ }</span></div>
              <div class="row" style="margin-top:4px;">
                <input id="styleProp" list="cssPropList" type="text" placeholder="property or paste CSS..." value="background" style="width:148px;" />
                <input id="styleVal" type="text" value="#722ED1" placeholder="#1677FF / 16px / grid / 0 4px 12px #0004" style="flex:1; min-width:110px;" />
                <button id="btnApplyStyle" class="active">Apply</button>
              </div>
            </div>

            <div class="card" style="padding:7px; background:var(--surface-3);">
              <div class="row">
                <label class="row">Bg <input id="pickBg" type="color" value="#1677ff" /></label>
                <label class="row">Text <input id="pickFg" type="color" value="#ffffff" /></label>
                <label class="row">Border <input id="pickBd" type="color" value="#4096ff" /></label>
                <select id="selDisplay" title="display">
                  <option value="flex">display: flex</option>
                  <option value="grid">display: grid</option>
                  <option value="none">display: none</option>
                </select>
                <select id="selFlexDir" title="flex-direction">
                  <option value="column">column</option>
                  <option value="row">row</option>
                  <option value="column-reverse">column-reverse</option>
                  <option value="row-reverse">row-reverse</option>
                </select>
                <select id="selFlexWrap" title="flex-wrap">
                  <option value="nowrap">nowrap</option>
                  <option value="wrap">wrap</option>
                  <option value="wrap-reverse">wrap-reverse</option>
                </select>
              </div>
              <div class="slider-grid">
                <span>opacity</span><input id="slOpacity" type="range" min="0" max="1" step="0.05" value="1" /><span id="valOpacity">1.00</span>
                <span>radius</span><input id="slRadius" type="range" min="0" max="32" step="1" value="6" /><span id="valRadius">6px</span>
                <span>fontSize</span><input id="slFont" type="range" min="8" max="44" step="1" value="14" /><span id="valFont">14px</span>
                <span>padding</span><input id="slPad" type="range" min="0" max="40" step="1" value="8" /><span id="valPad">8px</span>
                <span>gap</span><input id="slGap" type="range" min="0" max="32" step="1" value="8" /><span id="valGap">8px</span>
                <span>translateX</span><input id="slTx" type="range" min="-120" max="120" step="2" value="0" /><span id="valTx">0px</span>
                <span>translateY</span><input id="slTy" type="range" min="-120" max="120" step="2" value="0" /><span id="valTy">0px</span>
              </div>
            </div>

            <div class="card-hd" style="border:none; padding:2px 0 0 0;">
              <span>Matched Stylesheet Rules (Live Editable Cascade)</span>
              <span id="matchedRuleCount" style="color:var(--muted); font-weight:400;">0 rules</span>
            </div>
            <div id="matchedRulesBox" style="display:flex; flex-direction:column; gap:6px;"></div>
          </div>

          <!-- SUBTAB 2: COMPUTED STYLES & 4-LAYER INTERACTIVE BOX MODEL -->
          <div id="sub-computed" class="subpane">
            <div class="card" style="padding:8px; background:var(--surface-3);">
              <div class="card-hd">
                <span>4-Layer Box Model (Click any edge to edit)</span>
                <span id="boxCoords" style="color:var(--muted); font-weight:400;">--</span>
              </div>
              <div class="box-diagram">
                <div class="box-layer box-margin">
                  <div class="box-top"><span class="box-tag">margin</span><span class="box-edit" data-boxprop="margin-top" id="bmMT">0</span></div>
                  <div class="box-mid">
                    <span class="box-side box-edit" data-boxprop="margin-left" id="bmML">0</span>
                    <div class="box-layer box-border">
                      <div class="box-top"><span class="box-tag">border</span><span class="box-edit" data-boxprop="border-top-width" id="bmBT">0</span></div>
                      <div class="box-mid">
                        <span class="box-side box-edit" data-boxprop="border-left-width" id="bmBL">0</span>
                        <div class="box-layer box-padding">
                          <div class="box-top"><span class="box-tag">padding</span><span class="box-edit" data-boxprop="padding-top" id="bmPT">0</span></div>
                          <div class="box-mid">
                            <span class="box-side box-edit" data-boxprop="padding-left" id="bmPL">0</span>
                            <div class="box-content"><span class="box-edit" data-boxprop="width" id="bmCW">--</span> × <span class="box-edit" data-boxprop="height" id="bmCH">--</span></div>
                            <span class="box-side box-edit" data-boxprop="padding-right" id="bmPR">0</span>
                          </div>
                          <div class="box-bot"><span class="box-edit" data-boxprop="padding-bottom" id="bmPB">0</span></div>
                        </div>
                        <span class="box-side box-edit" data-boxprop="border-right-width" id="bmBR">0</span>
                      </div>
                      <div class="box-bot"><span class="box-edit" data-boxprop="border-bottom-width" id="bmBB">0</span></div>
                    </div>
                    <span class="box-side box-edit" data-boxprop="margin-right" id="bmMR">0</span>
                  </div>
                  <div class="box-bot"><span class="box-edit" data-boxprop="margin-bottom" id="bmMB">0</span></div>
                </div>
              </div>
            </div>

            <div class="card" style="padding:8px;">
              <div class="card-hd">
                <span>Computed Styles</span>
                <input id="computedFilter" type="text" placeholder="Filter computed..." style="width:140px;" />
              </div>
              <div id="computedSummary" class="grid-2"></div>
            </div>
          </div>

          <!-- SUBTAB 3: ELEMENT CONTENT, CLASSES, ATTRIBUTES & DOM BUILDER -->
          <div id="sub-content" class="subpane">
            <div class="card" style="padding:8px; background:var(--surface-3);">
              <div class="card-hd"><span>Text &amp; Identity</span></div>
              <div class="row">
                <span style="color:var(--muted); width:46px;">Text</span>
                <input id="nodeTextInput" type="text" placeholder="Edit element text..." style="flex:1;" />
                <button id="btnSetText" class="active">Set Text</button>
              </div>
              <div class="row">
                <span style="color:var(--muted); width:46px;">#Name</span>
                <input id="nodeNameInput" type="text" placeholder="Debug name..." style="flex:1;" />
                <button id="btnSetName">Rename</button>
              </div>
            </div>

            <div class="card" style="padding:8px; background:var(--surface-3);">
              <div class="card-hd"><span>CSS Classes (.cls)</span></div>
              <div id="classChips" class="row"></div>
              <div class="row">
                <input id="addClassInput" type="text" placeholder="+ add class name" style="flex:1;" />
                <button id="btnAddClass">Add Class</button>
              </div>
            </div>

            <div class="card" style="padding:8px; background:var(--surface-3);">
              <div class="card-hd"><span>Attributes [data-*]</span></div>
              <div id="attrChips" class="row"></div>
              <div class="row">
                <input id="attrNameInput" type="text" placeholder="data-key" style="width:120px;" />
                <input id="attrValInput" type="text" placeholder="value" style="flex:1;" />
                <button id="btnAddAttr">Set Attr</button>
              </div>
            </div>

            <div class="card" style="padding:8px; background:var(--surface-3);">
              <div class="card-hd"><span>Insert Live Element</span></div>
              <div class="row">
                <select id="insTag">
                  <option value="div">&lt;div&gt;</option>
                  <option value="text">&lt;text&gt;</option>
                  <option value="button">&lt;button&gt;</option>
                  <option value="span">&lt;span&gt;</option>
                  <option value="input">&lt;input&gt;</option>
                </select>
                <select id="insPos">
                  <option value="append">Append Inside</option>
                  <option value="before">Insert Before</option>
                  <option value="after">Insert After</option>
                </select>
                <input id="insText" type="text" placeholder="Initial text..." style="flex:1;" />
              </div>
              <div class="row">
                <input id="insClass" type="text" placeholder="class1 class2" style="width:130px;" />
                <input id="insCss" type="text" placeholder="Inline CSS (e.g. padding: 8px; background: #1677ff)" style="flex:1;" />
                <button id="btnInsertEl" class="active">Insert</button>
              </div>
            </div>
          </div>
        </div>
      </div>
    </div>
  </div>

  <!-- TAB 2: PERFORMANCE FLAMEGRAPH -->
  <div id="tab-performance" class="panel-view" style="flex-direction:column;">
    <div class="grid-4" id="perfKpis"></div>
    <div class="card" style="flex:1; min-height:0;">
      <div class="card-hd">
        <span>6-Stage Frame Timing Flamegraph (Hover bar for breakdown)</span>
        <span id="frameHeadline" style="color:var(--muted); font-weight:400;">0 frames</span>
      </div>
      <canvas id="flameCanvas" class="chart-canvas" width="960" height="220"></canvas>
      <div id="flameHoverInfo" style="font-size:11px; color:#91caff; min-height:16px;">Hover over any frame bar to inspect 6-stage timings.</div>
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
    </div>
  </div>

  <!-- TAB 3: MEMORY & HEAP SNAPSHOT DIFF -->
  <div id="tab-memory" class="panel-view" style="flex-direction:column;">
    <div class="grid-4" id="memKpis"></div>
    <div class="card">
      <div class="card-hd">
        <span>Memory, GC &amp; GPU Texture Trend</span>
        <div class="row">
          <span id="memHeadline" style="color:var(--muted); font-weight:400;">--</span>
          <button id="btnForceGc">Force GC</button>
          <button id="btnTakeSnap" class="active">Take Heap Snapshot</button>
          <button id="btnClearSnaps">Clear Snapshots</button>
        </div>
      </div>
      <canvas id="memCanvas" class="chart-canvas" width="960" height="210"></canvas>
      <div class="legend">
        <span><i class="dot" style="background:#4096ff"></i>Managed Heap KB</span>
        <span><i class="dot" style="background:#73d13d"></i>Arena Nodes</span>
        <span><i class="dot" style="background:#faad14"></i>GPU Tex KB</span>
      </div>
    </div>
    <div class="card">
      <div class="card-hd">
        <span>Heap Snapshots &amp; Leak Delta Comparison</span>
        <span style="color:var(--muted); font-weight:400;">Compare Δ Heap / Δ Nodes / Δ Effects / Δ GPU Tex</span>
      </div>
      <div id="memGrid" class="grid-2"></div>
      <table>
        <thead>
          <tr><th>#</th><th>Time</th><th>Managed Heap</th><th>Δ Heap</th><th>Working Set</th><th>Arena Nodes</th><th>Δ Nodes</th><th>Effects</th><th>GPU Tex</th><th>GC (0/1/2)</th></tr>
        </thead>
        <tbody id="snapTableBody">
          <tr><td colspan="10" style="color:var(--muted); text-align:center;">Click "Take Heap Snapshot" before and after UI interactions to inspect exact memory &amp; node deltas.</td></tr>
        </tbody>
      </table>
    </div>
  </div>

  <!-- TAB 4: DESIGN TOKENS & THEME EDITOR -->
  <div id="tab-tokens" class="panel-view" style="flex-direction:column;">
    <div class="card">
      <div class="card-hd">
        <span>Design Tokens &amp; Live Theme Editor</span>
        <span id="themeHash" style="color:var(--muted); font-weight:400;">Hash: --</span>
      </div>
      <div class="row">
        <button id="btnLight">Light</button>
        <button id="btnDark">Dark</button>
        <button id="btnCompact">Dark + Compact</button>
        <label class="row">Primary <input id="primaryPicker" type="color" value="#1677ff" /></label>
        <button class="brand-swatch" data-hex="#1677FF" style="background:#1677FF;width:22px;height:22px;"></button>
        <button class="brand-swatch" data-hex="#722ED1" style="background:#722ED1;width:22px;height:22px;"></button>
        <button class="brand-swatch" data-hex="#13C2C2" style="background:#13C2C2;width:22px;height:22px;"></button>
        <button class="brand-swatch" data-hex="#52C41A" style="background:#52C41A;width:22px;height:22px;"></button>
        <button class="brand-swatch" data-hex="#FA541C" style="background:#FA541C;width:22px;height:22px;"></button>
        <button class="brand-swatch" data-hex="#EB2F96" style="background:#EB2F96;width:22px;height:22px;"></button>
        <label class="row"><input id="motionToggle" type="checkbox" checked /> Motion</label>
        <button id="btnApplyTheme">Apply Tokens</button>
      </div>
      <div id="tokenGrid" class="grid-2"></div>
    </div>
  </div>
</div>

<datalist id="cssPropList">
  <option value="display"></option><option value="position"></option><option value="top"></option><option value="right"></option><option value="bottom"></option><option value="left"></option><option value="z-index"></option>
  <option value="width"></option><option value="height"></option><option value="min-width"></option><option value="max-width"></option><option value="min-height"></option><option value="max-height"></option>
  <option value="margin"></option><option value="margin-top"></option><option value="margin-right"></option><option value="margin-bottom"></option><option value="margin-left"></option>
  <option value="padding"></option><option value="padding-top"></option><option value="padding-right"></option><option value="padding-bottom"></option><option value="padding-left"></option>
  <option value="flex-direction"></option><option value="flex-wrap"></option><option value="justify-content"></option><option value="align-items"></option><option value="align-self"></option><option value="align-content"></option>
  <option value="flex-grow"></option><option value="flex-shrink"></option><option value="flex-basis"></option><option value="order"></option><option value="gap"></option><option value="row-gap"></option><option value="column-gap"></option>
  <option value="grid-template-columns"></option><option value="grid-template-rows"></option><option value="grid-column"></option><option value="grid-row"></option>
  <option value="overflow"></option><option value="overflow-x"></option><option value="overflow-y"></option>
  <option value="background"></option><option value="color"></option><option value="border"></option><option value="border-width"></option><option value="border-color"></option><option value="border-radius"></option>
  <option value="box-shadow"></option><option value="opacity"></option><option value="font-size"></option><option value="font-weight"></option><option value="line-height"></option><option value="font-family"></option><option value="direction"></option>
  <option value="translate-x"></option><option value="translate-y"></option><option value="scale"></option><option value="scale-x"></option><option value="scale-y"></option><option value="rotate"></option>
</datalist>

<div class="statusbar">
  <span id="cmdStatus">Ready — WebSocket Chrome F12 DevTools.</span>
  <span id="gpuStatus">Backend: --</span>
</div>

<script>
(() => {
  let ws = null;
  let lastSnapshot = null;
  let lastThemeHash = null;
  let selectedNodeId = 0;
  let nodeIndex = new Map();
  let parentIndex = new Map();
  let visibleTreeIds = [];
  let collapsedIds = new Set();
  let memSnapshots = [];
  let reqSeq = 1;
  let fallbackTimer = null;
  let lastSyncedNodeId = -1;
  let isInlineEditing = false;

  const $ = id => document.getElementById(id);
  const esc = s => String(s ?? '').replace(/[&<>"']/g, c => ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;', "'": '&#39;' }[c]));

  function nudgeCssNumber(str, dir, shift) {
    const m = /^(.*?)(-?\d+(?:\.\d+)?)(.*)$/.exec(String(str || ''));
    if (!m || m[1].endsWith('#')) return null;
    const rawNum = m[2];
    const hasDot = rawNum.includes('.');
    const step = hasDot ? (shift ? 0.5 : 0.05) : (shift ? 10 : 1);
    const next = parseFloat(rawNum) + dir * step;
    const fmt = hasDot ? String(Math.round(next * 100) / 100) : String(Math.round(next));
    return m[1] + fmt + m[3];
  }

  // Top tabs & Inspector subtabs
  document.querySelectorAll('.tab').forEach(btn => {
    btn.onclick = () => {
      document.querySelectorAll('.tab').forEach(b => b.classList.remove('active'));
      document.querySelectorAll('.panel-view').forEach(p => p.classList.remove('active'));
      btn.classList.add('active');
      $('tab-' + btn.dataset.tab).classList.add('active');
      if (lastSnapshot) {
        drawFlamegraph(lastSnapshot.recentFrames || []);
        drawMemoryTrend(lastSnapshot.memoryTrend || [], lastSnapshot.memory);
        drawMinimap(lastSnapshot);
      }
    };
  });

  document.querySelectorAll('.subtab').forEach(btn => {
    btn.onclick = () => {
      document.querySelectorAll('.subtab').forEach(b => b.classList.remove('active'));
      document.querySelectorAll('.subpane').forEach(p => p.classList.remove('active'));
      btn.classList.add('active');
      $('sub-' + btn.dataset.subtab).classList.add('active');
    };
  });

  // Draggable split pane
  (() => {
    const splitter = $('paneSplitter'), left = $('paneLeft'), split = $('elementsSplit');
    let dragging = false;
    splitter.onmousedown = e => { dragging = true; splitter.classList.add('dragging'); e.preventDefault(); };
    window.addEventListener('mousemove', e => {
      if (!dragging) return;
      const rect = split.getBoundingClientRect();
      const pct = Math.min(72, Math.max(28, ((e.clientX - rect.left) / Math.max(1, rect.width)) * 100));
      left.style.width = pct.toFixed(1) + '%';
    });
    window.addEventListener('mouseup', () => { if (dragging) { dragging = false; splitter.classList.remove('dragging'); } });
  })();

  function setConnState(text, cls) {
    const el = $('connPill');
    el.textContent = text;
    el.className = 'pill ' + (cls || '');
  }

  function sendCommand(payload, onResult) {
    payload.requestId = 'r' + (reqSeq++);
    if (onResult) pendingCallbacks.set(payload.requestId, onResult);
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
        handleCommandResult(res);
        return fetch('/api/snapshot').then(r => r.json()).then(renderSnapshot);
      })
      .catch(e => { $('cmdStatus').textContent = '[ERR] ' + e.message; });
  }

  const pendingCallbacks = new Map();
  function handleCommandResult(res) {
    if (!res) return;
    if (res.command !== 'hoverNode' && res.command !== 'hoverAt') {
      $('cmdStatus').textContent = (res.success ? '[OK] ' : '[ERR] ') + (res.message || res.command);
    }
    if (typeof res.selectedNodeId === 'number') selectedNodeId = res.selectedNodeId;
    if (res.requestId && pendingCallbacks.has(res.requestId)) {
      const cb = pendingCallbacks.get(res.requestId);
      pendingCallbacks.delete(res.requestId);
      cb(res);
    }
  }

  function connectWs() {
    const proto = location.protocol === 'https:' ? 'wss://' : 'ws://';
    ws = new WebSocket(proto + location.host + '/ws');
    ws.onopen = () => {
      setConnState('WS Live', 'live');
      if (fallbackTimer) { clearInterval(fallbackTimer); fallbackTimer = null; }
    };
    ws.onmessage = ev => {
      try {
        const msg = JSON.parse(ev.data);
        if (msg.result) handleCommandResult(msg.result);
        if (msg.snapshot) renderSnapshot(msg.snapshot);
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

  function indexNodes(node, parentId) {
    if (!node) return;
    nodeIndex.set(node.nodeId, node);
    parentIndex.set(node.nodeId, parentId);
    if (node.children) for (const c of node.children) indexNodes(c, node.nodeId);
  }

  function matchesFilter(node, q) {
    if (!q) return false;
    const s = (node.tag + ' ' + (node.classes || []).join(' ') + ' ' + (node.name || '') + ' ' + (node.text || '')).toLowerCase();
    return s.includes(q);
  }

  function subtreeMatches(node, q) {
    if (!q) return true;
    if (matchesFilter(node, q)) return true;
    return (node.children || []).some(c => subtreeMatches(c, q));
  }

  function startInlineTextEdit(spanEl, initialVal, onCommit, onNudge) {
    if (isInlineEditing) return;
    isInlineEditing = true;
    const inp = document.createElement('input');
    inp.type = 'text';
    inp.className = 'inline-edit';
    inp.value = initialVal;
    let done = false;
    const finish = (commit) => {
      if (done) return;
      done = true;
      isInlineEditing = false;
      const v = inp.value;
      if (commit && v !== initialVal) onCommit(v);
      else if (lastSnapshot) renderSnapshot(lastSnapshot);
    };
    inp.onkeydown = e => {
      e.stopPropagation();
      if (e.key === 'Enter') { finish(true); return; }
      if (e.key === 'Escape') { finish(false); return; }
      if (onNudge && (e.key === 'ArrowUp' || e.key === 'ArrowDown')) {
        const nudged = nudgeCssNumber(inp.value, e.key === 'ArrowUp' ? 1 : -1, e.shiftKey);
        if (nudged !== null) { e.preventDefault(); inp.value = nudged; onNudge(nudged); }
      }
    };
    inp.onblur = () => finish(true);
    spanEl.replaceWith(inp);
    inp.focus();
    inp.select();
  }

  function renderBreadcrumb() {
    const el = $('breadcrumb');
    el.textContent = '';
    if (!selectedNodeId || !nodeIndex.has(selectedNodeId)) {
      el.textContent = 'No element selected — click tree row, viewport minimap, or Pick Element.';
      return;
    }
    const chain = [];
    let cur = selectedNodeId;
    while (cur && nodeIndex.has(cur)) { chain.unshift(nodeIndex.get(cur)); cur = parentIndex.get(cur) || 0; }
    chain.forEach((n, idx) => {
      if (idx > 0) el.appendChild(document.createTextNode(' > '));
      const b = document.createElement('button');
      b.className = 'crumb-btn';
      b.textContent = n.tag + (n.classes && n.classes.length ? '.' + n.classes[0] : '');
      b.onclick = () => { selectedNodeId = n.nodeId; sendCommand({ command: 'selectNode', nodeId: n.nodeId }); };
      el.appendChild(b);
    });
  }

  function renderTree(root) {
    if (isInlineEditing) return;
    const container = $('tree');
    container.textContent = '';
    visibleTreeIds = [];
    if (!root) { container.textContent = '(empty tree)'; return; }
    const q = ($('treeFilter').value || '').trim().toLowerCase();
    const frag = document.createDocumentFragment();

    function walk(node, depth) {
      if (q && !subtreeMatches(node, q)) return;
      visibleTreeIds.push(node.nodeId);
      const hasKids = node.children && node.children.length > 0;
      const isCollapsed = hasKids && !q && collapsedIds.has(node.nodeId);

      const row = document.createElement('div');
      row.className = 'tree-row'
        + (node.nodeId === selectedNodeId ? ' selected' : '')
        + (q && matchesFilter(node, q) ? ' match' : '')
        + (node.isHidden ? ' hidden-node' : '');
      row.style.paddingLeft = (depth * 14 + 4) + 'px';
      row.onmouseenter = () => sendCommand({ command: 'hoverNode', nodeId: node.nodeId });
      row.onclick = () => {
        selectedNodeId = node.nodeId;
        sendCommand({ command: 'selectNode', nodeId: node.nodeId });
        renderSelectedNode();
        renderBreadcrumb();
      };

      const tw = document.createElement('span');
      tw.className = 'twisty';
      tw.textContent = hasKids ? (isCollapsed ? '▸' : '▾') : '';
      if (hasKids) {
        tw.onclick = ev => {
          ev.stopPropagation();
          if (collapsedIds.has(node.nodeId)) collapsedIds.delete(node.nodeId);
          else collapsedIds.add(node.nodeId);
          renderTree(root);
        };
      }
      row.appendChild(tw);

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
      if (node.name && node.name.toLowerCase() !== node.tag.toLowerCase()) {
        const dbg = document.createElement('span');
        dbg.className = 'dbg';
        dbg.textContent = '#' + node.name;
        row.appendChild(dbg);
      }
      if (node.attributes && node.attributes.length) {
        const ab = document.createElement('span');
        ab.className = 'attr-badge';
        ab.textContent = node.attributes.slice(0, 2).map(a => '[' + a.name + '="' + a.value + '"]').join(' ');
        row.appendChild(ab);
      }
      if (node.text !== null && node.text !== undefined && node.text !== '') {
        const txt = document.createElement('span');
        txt.className = 'txt';
        txt.title = 'Double-click to edit text inline';
        txt.textContent = '"' + node.text.slice(0, 28) + (node.text.length > 28 ? '...' : '') + '"';
        txt.ondblclick = ev => {
          ev.stopPropagation();
          startInlineTextEdit(txt, node.text || '', v => sendCommand({ command: 'setText', nodeId: node.nodeId, text: v }));
        };
        row.appendChild(txt);
      }
      if (node.isHidden) {
        const hp = document.createElement('span'); hp.className = 'hid-pill'; hp.textContent = 'hidden'; row.appendChild(hp);
      }
      if (node.boundaryFlags && node.boundaryFlags.includes('RepaintBoundary')) {
        const rb = document.createElement('span'); rb.className = 'rb'; rb.textContent = 'RB'; row.appendChild(rb);
      }
      if (node.inlineOverrides && node.inlineOverrides.length) {
        const md = document.createElement('span'); md.className = 'mod-dot'; md.textContent = '*'; md.title = 'Has inline overrides'; row.appendChild(md);
      }

      frag.appendChild(row);
      if (!isCollapsed && hasKids) for (const c of node.children) walk(c, depth + 1);
    }
    walk(root, 0);
    container.appendChild(frag);
    container.onmouseleave = () => sendCommand({ command: 'hoverNode', nodeId: 0 });
  }

  function drawMinimap(snap) {
    const canvas = $('viewportCanvas');
    if (!canvas || !snap || !snap.rootElement) return;
    const ctx = canvas.getContext('2d');
    const w = canvas.width, h = canvas.height;
    ctx.clearRect(0, 0, w, h);

    const vpW = Math.max(1, snap.viewportWidth || snap.rootElement.boxModel.borderBox.width || 960);
    const vpH = Math.max(1, snap.viewportHeight || snap.rootElement.boxModel.borderBox.height || 540);
    $('vpLabel').textContent = vpW.toFixed(0) + ' x ' + vpH.toFixed(0) + ' logical px';

    const scale = Math.min((w - 16) / vpW, (h - 16) / vpH);
    const ox = (w - vpW * scale) / 2, oy = (h - vpH * scale) / 2;
    canvas._map = { ox, oy, scale, vpW, vpH };

    ctx.fillStyle = snap.theme.colorBgLayout || '#141414';
    ctx.fillRect(ox, oy, vpW * scale, vpH * scale);
    ctx.strokeStyle = '#3a4559';
    ctx.strokeRect(ox, oy, vpW * scale, vpH * scale);

    function drawNode(n) {
      if (n.isHidden) return;
      const b = n.boxModel.borderBox;
      if (b.width > 0 && b.height > 0) {
        const x = ox + b.x * scale, y = oy + b.y * scale, bw = b.width * scale, bh = b.height * scale;
        ctx.fillStyle = n.nodeId === selectedNodeId
          ? 'rgba(64,150,255,0.42)'
          : (n.nodeId === snap.hoveredNodeId ? 'rgba(54,207,201,0.35)' : (n.computedStyle.backgroundHex && n.computedStyle.backgroundHex !== '#00000000' ? n.computedStyle.backgroundHex : 'rgba(255,255,255,0.03)'));
        ctx.fillRect(x, y, bw, bh);
        ctx.strokeStyle = n.nodeId === selectedNodeId ? '#4096ff' : (n.nodeId === snap.hoveredNodeId ? '#36cfc9' : 'rgba(145,202,255,0.28)');
        ctx.lineWidth = n.nodeId === selectedNodeId ? 1.8 : 0.8;
        ctx.strokeRect(x, y, bw, bh);
      }
      for (const c of (n.children || [])) drawNode(c);
    }
    drawNode(snap.rootElement);
  }

  function toHex6(hex) {
    if (!hex || hex[0] !== '#') return '#1677ff';
    return hex.length >= 7 ? hex.slice(0, 7).toLowerCase() : '#1677ff';
  }

  function isColorValue(v) {
    return /^#([0-9a-f]{3}|[0-9a-f]{4}|[0-9a-f]{6}|[0-9a-f]{8})$/i.test(String(v || '').trim()) || /^(rgb|hsl)a?\(/i.test(String(v || '').trim());
  }

  function renderMatchedRules(node) {
    const box = $('matchedRulesBox');
    box.textContent = '';
    const rules = node.matchedRules || [];
    $('matchedRuleCount').textContent = rules.length + ' rule(s)';
    if (!rules.length) {
      box.innerHTML = '<div style="color:var(--muted); padding:4px;">(No matched stylesheet rules)</div>';
      return;
    }

    // Highest specificity first (Chrome F12 order)
    for (let i = rules.length - 1; i >= 0; i--) {
      const r = rules[i];
      const overridden = new Set((r.overriddenProperties || []).map(x => x.toLowerCase()));
      const card = document.createElement('div');
      card.className = 'rule-box' + (r.isModified ? ' modified' : '');

      const hd = document.createElement('div');
      hd.className = 'rule-hd';
      const sel = document.createElement('span');
      sel.className = 'rule-sel';
      sel.textContent = r.selector + (r.isScoped ? ' [scoped]' : '') + (r.isModified ? ' *' : '') + ' {';
      hd.appendChild(sel);

      const rightHd = document.createElement('div');
      rightHd.className = 'row';
      if (r.sourceFile) {
        const src = document.createElement('span');
        src.className = 'rule-src';
        const base = r.sourceFile.split(/[\\/]/).pop();
        src.textContent = base + (r.sourceLine > 0 ? ':' + r.sourceLine : '');
        rightHd.appendChild(src);
      }
      if (r.isModified) {
        const rst = document.createElement('button');
        rst.className = 'mini danger';
        rst.textContent = 'Reset';
        rst.onclick = () => sendCommand({ command: 'resetRuleStyle', scopeId: r.scopeId, sheetIndex: r.sheetIndex, ruleIndex: r.ruleIndex });
        rightHd.appendChild(rst);
      }
      hd.appendChild(rightHd);
      card.appendChild(hd);

      for (const declStr of (r.declarations || [])) {
        const colon = declStr.indexOf(':');
        const dk = colon > 0 ? declStr.slice(0, colon).trim() : declStr;
        const dv = colon > 0 ? declStr.slice(colon + 1).trim() : '';
        const row = document.createElement('div');
        row.className = 'decl-row' + (overridden.has(dk.toLowerCase()) ? ' overridden' : '');

        const chk = document.createElement('input');
        chk.type = 'checkbox';
        chk.checked = true;
        chk.title = 'Uncheck to disable in stylesheet rule';
        chk.onchange = () => sendCommand({ command: 'toggleRuleProperty', scopeId: r.scopeId, sheetIndex: r.sheetIndex, ruleIndex: r.ruleIndex, property: dk, enabled: false });
        row.appendChild(chk);

        const pk = document.createElement('span'); pk.className = 'prop-k'; pk.textContent = dk + ':';
        row.appendChild(pk);

        if (isColorValue(dv)) {
          const sw = document.createElement('span'); sw.className = 'swatch'; sw.style.background = dv; row.appendChild(sw);
        }

        const pv = document.createElement('span'); pv.className = 'prop-v'; pv.textContent = dv; pv.title = 'Click to edit matched rule globally (↑/↓ nudge)';
        pv.onclick = () => startInlineTextEdit(pv, dv,
          next => sendCommand({ command: 'setRuleStyle', scopeId: r.scopeId, sheetIndex: r.sheetIndex, ruleIndex: r.ruleIndex, property: dk, value: next }),
          nudged => sendCommand({ command: 'setRuleStyle', scopeId: r.scopeId, sheetIndex: r.sheetIndex, ruleIndex: r.ruleIndex, property: dk, value: nudged }));
        row.appendChild(pv);
        row.appendChild(document.createTextNode(';'));
        card.appendChild(row);
      }

      for (const dd of (r.disabledDeclarations || [])) {
        const row = document.createElement('div');
        row.className = 'decl-row disabled';
        const chk = document.createElement('input');
        chk.type = 'checkbox';
        chk.checked = false;
        chk.title = 'Re-enable in stylesheet rule';
        chk.onchange = () => sendCommand({ command: 'toggleRuleProperty', scopeId: r.scopeId, sheetIndex: r.sheetIndex, ruleIndex: r.ruleIndex, property: dd.property, enabled: true });
        row.appendChild(chk);
        const span = document.createElement('span');
        span.innerHTML = '<span class="prop-k">' + esc(dd.property) + '</span>: <span class="prop-v">' + esc(dd.value) + '</span>;';
        row.appendChild(span);
        card.appendChild(row);
      }

      const addRow = document.createElement('div');
      addRow.className = 'row';
      addRow.style.marginTop = '2px';
      const pIn = document.createElement('input'); pIn.setAttribute('list', 'cssPropList'); pIn.placeholder = '+ rule prop'; pIn.style.width = '112px';
      const vIn = document.createElement('input'); vIn.placeholder = 'value'; vIn.style.flex = '1';
      const go = document.createElement('button'); go.className = 'mini'; go.textContent = '+';
      const submitRuleAdd = () => {
        if (pIn.value.trim() && vIn.value.trim()) {
          sendCommand({ command: 'setRuleStyle', scopeId: r.scopeId, sheetIndex: r.sheetIndex, ruleIndex: r.ruleIndex, property: pIn.value.trim(), value: vIn.value.trim() });
          pIn.value = ''; vIn.value = '';
        }
      };
      go.onclick = submitRuleAdd;
      vIn.onkeydown = e => { if (e.key === 'Enter') submitRuleAdd(); };
      addRow.appendChild(pIn); addRow.appendChild(vIn); addRow.appendChild(go);
      card.appendChild(addRow);

      box.appendChild(card);
    }
  }

  function renderSelectedNode() {
    if (isInlineEditing) return;
    const node = nodeIndex.get(selectedNodeId);
    if (!node) {
      $('selectedLabel').textContent = 'No node selected';
      $('computedSummary').textContent = '';
      $('classChips').textContent = '';
      $('attrChips').textContent = '';
      $('matchedRulesBox').textContent = '';
      $('matchedRuleCount').textContent = '0 rules';
      $('inlineOverrides').innerHTML = '<span style="color:var(--muted);">(select an element to edit inline styles)</span>';
      return;
    }

    $('selectedLabel').textContent = '<' + node.tag + '> #' + node.nodeId + (node.name ? ' (' + node.name + ')' : '') + (node.isHidden ? ' [hidden]' : '');
    $('btnQuickHide').textContent = node.isHidden ? 'Show (H)' : 'Hide (H)';
    $('btnQuickHide').classList.toggle('active', !!node.isHidden);

    const bm = node.boxModel;
    $('bmMT').textContent = bm.margin.top.toFixed(0); $('bmMR').textContent = bm.margin.right.toFixed(0);
    $('bmMB').textContent = bm.margin.bottom.toFixed(0); $('bmML').textContent = bm.margin.left.toFixed(0);
    $('bmBT').textContent = bm.border.top.toFixed(0); $('bmBR').textContent = bm.border.right.toFixed(0);
    $('bmBB').textContent = bm.border.bottom.toFixed(0); $('bmBL').textContent = bm.border.left.toFixed(0);
    $('bmPT').textContent = bm.padding.top.toFixed(0); $('bmPR').textContent = bm.padding.right.toFixed(0);
    $('bmPB').textContent = bm.padding.bottom.toFixed(0); $('bmPL').textContent = bm.padding.left.toFixed(0);
    $('bmCW').textContent = bm.contentBox.width.toFixed(1); $('bmCH').textContent = bm.contentBox.height.toFixed(1);
    $('boxCoords').textContent = 'BorderBox ' + bm.borderBox.width.toFixed(0) + '×' + bm.borderBox.height.toFixed(0) + ' @ (' + bm.borderBox.x.toFixed(0) + ',' + bm.borderBox.y.toFixed(0) + ')';

    // :hov buttons state
    const flags = (node.stateFlags || '').toLowerCase();
    document.querySelectorAll('.hov-btn').forEach(b => {
      const key = b.dataset.state.replace('-', '');
      b.classList.toggle('active', flags.includes(key));
    });

    // .cls chips
    const chips = $('classChips');
    chips.textContent = '';
    for (const c of (node.classes || [])) {
      const span = document.createElement('span'); span.className = 'chip'; span.textContent = '.' + c;
      const rm = document.createElement('button'); rm.textContent = '×';
      rm.onclick = () => sendCommand({ command: 'toggleClass', nodeId: node.nodeId, className: c, enabled: false });
      span.appendChild(rm); chips.appendChild(span);
    }

    // [data-*] chips
    const aChips = $('attrChips');
    aChips.textContent = '';
    for (const a of (node.attributes || [])) {
      const span = document.createElement('span'); span.className = 'chip'; span.textContent = '[' + a.name + '="' + a.value + '"]';
      const rm = document.createElement('button'); rm.textContent = '×';
      rm.onclick = () => sendCommand({ command: 'removeAttribute', nodeId: node.nodeId, attributeName: a.name });
      span.appendChild(rm); aChips.appendChild(span);
    }

    // Active & disabled inline overrides (element.style) with checkboxes & click-to-edit
    const ovBox = $('inlineOverrides');
    ovBox.textContent = '';
    const ovs = node.inlineOverrides || [];
    if (!ovs.length) {
      ovBox.innerHTML = '<span style="color:var(--muted);">element.style { /* no overrides */ }</span>';
    } else {
      for (const o of ovs) {
        const isEnabled = o.enabled !== false;
        const row = document.createElement('div');
        row.className = 'decl-row' + (isEnabled ? '' : ' disabled');

        const chk = document.createElement('input');
        chk.type = 'checkbox';
        chk.checked = isEnabled;
        chk.title = isEnabled ? 'Uncheck to disable temporarily' : 'Check to re-enable';
        chk.onchange = () => sendCommand({ command: 'toggleInlineProperty', nodeId: node.nodeId, property: o.property, enabled: chk.checked });
        row.appendChild(chk);

        const pk = document.createElement('span'); pk.className = 'prop-k'; pk.textContent = o.property + ':';
        row.appendChild(pk);

        if (isColorValue(o.value)) {
          const sw = document.createElement('span'); sw.className = 'swatch'; sw.style.background = o.value; row.appendChild(sw);
        }

        const pv = document.createElement('span'); pv.className = 'prop-v'; pv.style.flex = '1'; pv.textContent = o.value;
        pv.title = 'Click to edit (↑/↓ nudge numbers)';
        pv.onclick = () => startInlineTextEdit(pv, o.value,
          next => sendCommand({ command: 'setInlineStyle', nodeId: node.nodeId, property: o.property, value: next }),
          nudged => sendCommand({ command: 'setInlineStyle', nodeId: node.nodeId, property: o.property, value: nudged }));
        row.appendChild(pv);

        const rm = document.createElement('button'); rm.className = 'mini'; rm.textContent = '×'; rm.title = 'Remove ' + o.property;
        rm.onclick = () => sendCommand({ command: 'removeInlineProperty', nodeId: node.nodeId, property: o.property });
        row.appendChild(rm);
        ovBox.appendChild(row);
      }
    }

    renderMatchedRules(node);

    const cs = node.computedStyle;
    if (lastSyncedNodeId !== node.nodeId) {
      lastSyncedNodeId = node.nodeId;
      $('pickBg').value = toHex6(cs.backgroundHex);
      $('pickFg').value = toHex6(cs.textColorHex);
      $('pickBd').value = toHex6(cs.borderColorHex);
      $('selDisplay').value = cs.display || 'flex';
      $('selFlexDir').value = cs.flexDirection || 'column';
      $('selFlexWrap').value = cs.flexWrap || 'nowrap';
      $('nodeTextInput').value = node.text || '';
      $('nodeNameInput').value = node.name || '';
    }
    $('slOpacity').value = cs.opacity.toFixed(2); $('valOpacity').textContent = cs.opacity.toFixed(2);
    $('slRadius').value = Math.round(cs.borderRadius); $('valRadius').textContent = Math.round(cs.borderRadius) + 'px';
    $('slFont').value = Math.round(cs.fontSize); $('valFont').textContent = Math.round(cs.fontSize) + 'px';
    $('slPad').value = Math.round(bm.padding.top); $('valPad').textContent = Math.round(bm.padding.top) + 'px';
    $('slGap').value = Math.round(cs.gap || 0); $('valGap').textContent = Math.round(cs.gap || 0) + 'px';
    $('slTx').value = Math.round(cs.translateX); $('valTx').textContent = Math.round(cs.translateX) + 'px';
    $('slTy').value = Math.round(cs.translateY); $('valTy').textContent = Math.round(cs.translateY) + 'px';

    const cf = ($('computedFilter').value || '').trim().toLowerCase();
    const pairs = [
      ['display', cs.display || 'flex', false],
      ['position', cs.position || 'static', false],
      ['z-index', cs.zIndex !== null && cs.zIndex !== undefined ? String(cs.zIndex) : 'auto', false],
      ['flex-direction', cs.flexDirection || 'column', false],
      ['flex-wrap', cs.flexWrap || 'nowrap', false],
      ['justify-content', cs.justifyContent || 'flex-start', false],
      ['align-items', cs.alignItems || 'stretch', false],
      ['flex-grow / shrink', (cs.flexGrow || 0).toFixed(1) + ' / ' + (cs.flexShrink ?? 1).toFixed(1), false],
      ['gap', (cs.gap || 0).toFixed(1) + 'px', false],
      ['overflow', (cs.overflowX || 'visible') + ' / ' + (cs.overflowY || 'visible'), false],
      ['background', cs.backgroundHex, true],
      ['color', cs.textColorHex, true],
      ['border-color', cs.borderColorHex, true],
      ['border-width', (cs.borderWidth || 0).toFixed(1) + 'px', false],
      ['border-radius', cs.borderRadius.toFixed(1) + 'px', false],
      ['font-size', cs.fontSize.toFixed(1) + 'px', false],
      ['font-weight', String(cs.fontWeight || 400), false],
      ['line-height', (cs.lineHeight || 1.5).toFixed(2), false],
      ['font-family', cs.fontFamily || '(default)', false],
      ['opacity', cs.opacity.toFixed(2), false],
      ['translate', cs.translateX.toFixed(0) + 'px, ' + cs.translateY.toFixed(0) + 'px', false],
      ['scale / rotate', (cs.scaleX || 1).toFixed(2) + 'x / ' + (cs.rotationDeg || 0).toFixed(0) + 'deg', false],
      ['box-shadow', cs.boxShadow || 'none', false],
      ['state', node.stateFlags, false],
      ['boundaries', node.boundaryFlags, false]
    ];
    const grid = $('computedSummary');
    grid.textContent = '';
    for (const [k, v, isColor] of pairs) {
      if (cf && !k.includes(cf) && !String(v).toLowerCase().includes(cf)) continue;
      const div = document.createElement('div'); div.className = 'kv';
      const left = document.createElement('span'); left.style.color = '#8a96ab'; left.textContent = k;
      const right = document.createElement('span'); right.style.display = 'inline-flex'; right.style.alignItems = 'center'; right.style.gap = '4px';
      if (isColor) { const sw = document.createElement('span'); sw.className = 'swatch'; sw.style.background = v; right.appendChild(sw); }
      right.appendChild(document.createTextNode(v));
      div.appendChild(left); div.appendChild(right); grid.appendChild(div);
    }
  }

  function renderTokens(theme) {
    $('themeHash').textContent = 'Hash: 0x' + theme.themeHash.toString(16).toUpperCase() + ' [' + theme.algorithms.join(', ') + ']';
    $('btnLight').classList.toggle('active', !theme.isDark && !theme.isCompact);
    $('btnDark').classList.toggle('active', theme.isDark && !theme.isCompact);
    $('btnCompact').classList.toggle('active', theme.isCompact);
    if (theme.themeHash !== lastThemeHash) {
      lastThemeHash = theme.themeHash;
      if (theme.colorPrimary && theme.colorPrimary.length >= 7) $('primaryPicker').value = theme.colorPrimary.slice(0, 7).toLowerCase();
      $('motionToggle').checked = theme.motion !== false;
    }
    const items = [
      ['colorPrimary', theme.colorPrimary, true], ['colorBgContainer', theme.colorBgContainer, true],
      ['colorBgLayout', theme.colorBgLayout, true], ['colorText', theme.colorText, true], ['colorBorder', theme.colorBorder, true],
      ['borderRadius', theme.borderRadius + 'px', false], ['controlHeight', theme.controlHeight + 'px', false], ['paddingMD', theme.paddingMD + 'px', false]
    ];
    const grid = $('tokenGrid'); grid.textContent = '';
    for (const [k, v, isColor] of items) {
      const div = document.createElement('div'); div.className = 'kv';
      const l = document.createElement('span'); l.style.color = '#8a96ab'; l.textContent = k;
      const r = document.createElement('span'); r.style.display = 'inline-flex'; r.style.alignItems = 'center'; r.style.gap = '4px';
      if (isColor) { const sw = document.createElement('span'); sw.className = 'swatch'; sw.style.background = v; r.appendChild(sw); }
      r.appendChild(document.createTextNode(v)); div.appendChild(l); div.appendChild(r); grid.appendChild(div);
    }
  }

  function renderPerfKpis(snap) {
    const frames = snap.recentFrames || [];
    const times = frames.map(f => f.totalFrameMs).sort((a, b) => a - b);
    const p50 = times.length ? times[Math.floor(times.length * 0.5)] : 0;
    const p95 = times.length ? times[Math.min(times.length - 1, Math.floor(times.length * 0.95))] : 0;
    const latest = frames.length ? frames[frames.length - 1] : null;
    const kpis = [
      ['Average FPS', snap.averageFps.toFixed(1)],
      ['P50 / P95 Frame', p50.toFixed(2) + ' / ' + p95.toFixed(2) + ' ms'],
      ['RepaintBoundary Hit', (snap.memory.repaintBoundaryHitRate * 100).toFixed(1) + '% (' + snap.memory.repaintBoundaryCount + 'L)'],
      ['Last Alloc / Cmds', (latest ? latest.managedAllocatedBytesDelta : 0) + ' B / ' + (latest ? latest.drawCommands : 0)]
    ];
    const el = $('perfKpis'); el.textContent = '';
    for (const [lbl, val] of kpis) {
      const d = document.createElement('div'); d.className = 'kpi';
      d.innerHTML = '<div class="kpi-lbl">' + esc(lbl) + '</div><div class="kpi-val">' + esc(val) + '</div>';
      el.appendChild(d);
    }
  }

  function drawFlamegraph(frames) {
    const canvas = $('flameCanvas'), ctx = canvas.getContext('2d'), w = canvas.width, h = canvas.height;
    ctx.clearRect(0, 0, w, h);
    const slice = frames.slice(-60); canvas._frames = slice;
    if (!slice.length) { $('frameHeadline').textContent = '0 frames'; return; }
    const latest = slice[slice.length - 1];
    $('frameHeadline').textContent = '#' + latest.frameNumber + ' Total ' + latest.totalFrameMs.toFixed(2) + 'ms | Alloc ' + latest.managedAllocatedBytesDelta + ' B | Cmds ' + latest.drawCommands;
    let maxMs = 18;
    for (const f of slice) maxMs = Math.max(maxMs, f.totalFrameMs * 1.15);
    const padB = 20, padT = 12, plotH = h - padB - padT, slotW = (w - 20) / slice.length, barW = Math.max(4, slotW - 2);
    const stages = [['inputMs', '#597ef7'], ['reactiveFlushMs', '#b37feb'], ['styleMs', '#f759ab'], ['layoutMs', '#ffa940'], ['paintRecordMs', '#73d13d'], ['gpuSubmitMs', '#36cfc9']];
    slice.forEach((f, idx) => {
      const x = 10 + idx * slotW; let y = h - padB;
      for (const [key, color] of stages) {
        const segH = (Math.max(0, f[key] || 0) / maxMs) * plotH;
        if (segH > 0.2) { y -= segH; ctx.fillStyle = color; ctx.fillRect(x, y, barW, segH); }
      }
    });
    function drawBudget(ms, color, label) {
      const y = h - padB - (ms / maxMs) * plotH;
      if (y < padT || y > h - padB) return;
      ctx.save(); ctx.strokeStyle = color; ctx.setLineDash([5, 4]); ctx.beginPath(); ctx.moveTo(0, y); ctx.lineTo(w, y); ctx.stroke();
      ctx.fillStyle = color; ctx.font = '11px monospace'; ctx.fillText(label, 8, y - 4); ctx.restore();
    }
    drawBudget(8.33, '#52c41a', '8.33ms (120fps)');
    drawBudget(16.67, '#ff7875', '16.67ms (60fps)');
  }

  function renderMemKpis(mem) {
    const kpis = [
      ['Managed Heap', (mem.managedHeapBytes / 1024).toFixed(1) + ' KB'],
      ['Working Set / Load', ((mem.processWorkingSetBytes || 0) / (1024 * 1024)).toFixed(1) + ' MB (' + (mem.gcMemoryLoadPercent || 0) + '%)'],
      ['Arena Active / Cap', mem.arenaActiveNodes + ' / ' + mem.arenaCapacity],
      ['GPU Tex / GC (0/1/2)', (mem.gpuTextureMemoryBytes / 1024).toFixed(1) + ' KB | ' + mem.gen0Collections + '/' + mem.gen1Collections + '/' + mem.gen2Collections]
    ];
    const el = $('memKpis'); el.textContent = '';
    for (const [lbl, val] of kpis) {
      const d = document.createElement('div'); d.className = 'kpi';
      d.innerHTML = '<div class="kpi-lbl">' + esc(lbl) + '</div><div class="kpi-val">' + esc(val) + '</div>';
      el.appendChild(d);
    }
  }

  function drawMemoryTrend(samples, mem) {
    const canvas = $('memCanvas'), ctx = canvas.getContext('2d'), w = canvas.width, h = canvas.height;
    ctx.clearRect(0, 0, w, h);
    $('memHeadline').textContent = 'Heap ' + (mem.managedHeapBytes / 1024).toFixed(0) + ' KB | GC ' + mem.gen0Collections + '/' + mem.gen1Collections + '/' + mem.gen2Collections + ' | Tex ' + (mem.gpuTextureMemoryBytes / 1024).toFixed(1) + ' KB';
    ctx.strokeStyle = 'rgba(255,255,255,0.06)';
    for (let g = 1; g <= 3; g++) { const gy = (h / 4) * g; ctx.beginPath(); ctx.moveTo(0, gy); ctx.lineTo(w, gy); ctx.stroke(); }
    const list = samples && samples.length ? samples : [];
    if (list.length >= 2) {
      function plotSeries(values, color, fillRgba) {
        let min = Math.min(...values), max = Math.max(...values);
        if (max <= min) max = min + 1;
        ctx.strokeStyle = color; ctx.lineWidth = 2; ctx.beginPath();
        values.forEach((v, i) => {
          const x = 10 + (i / (values.length - 1)) * (w - 20);
          const y = h - 18 - ((v - min) / (max - min)) * (h - 36);
          if (i === 0) ctx.moveTo(x, y); else ctx.lineTo(x, y);
        });
        ctx.stroke();
        if (fillRgba) { ctx.lineTo(w - 10, h - 18); ctx.lineTo(10, h - 18); ctx.closePath(); ctx.fillStyle = fillRgba; ctx.fill(); }
      }
      plotSeries(list.map(s => s.managedHeapBytes / 1024), '#4096ff', 'rgba(64,150,255,0.10)');
      plotSeries(list.map(s => s.arenaActiveNodes), '#73d13d', null);
      plotSeries(list.map(s => s.gpuTextureMemoryBytes / 1024), '#faad14', null);
    }
    const stats = [
      ['Arena Nodes', mem.arenaActiveNodes + ' / ' + mem.arenaCapacity + ' (free ' + mem.arenaFreeSlots + ')'],
      ['Style Cache', mem.cachedStyleSheets + ' (' + mem.styleCacheHits + 'H/' + mem.styleCacheMisses + 'M)'],
      ['Reactive Effects', mem.activeReactiveEffects + ' (notifs ' + mem.totalReactiveNotifications + ')'],
      ['GPU Backend', mem.gpuBackendName],
      ['GPU Textures', mem.gpuCachedTextures + ' (' + (mem.gpuTextureMemoryBytes / 1024).toFixed(1) + ' KB / ' + ((mem.gpuTextureCacheMaxBytes || 0) / (1024 * 1024)).toFixed(0) + ' MB)'],
      ['Est GPU Mem', (mem.estimatedGpuMemoryBytes / 1024).toFixed(1) + ' KB (DLs ' + mem.gpuCachedDisplayLists + ', Para ' + mem.gpuCachedParagraphs + ')']
    ];
    const grid = $('memGrid'); grid.textContent = '';
    for (const [k, v] of stats) {
      const div = document.createElement('div'); div.className = 'kv';
      div.innerHTML = '<span style="color:#8a96ab">' + esc(k) + '</span><span>' + esc(v) + '</span>';
      grid.appendChild(div);
    }
  }

  function renderMemSnapshotTable() {
    const tb = $('snapTableBody'); tb.textContent = '';
    if (!memSnapshots.length) {
      tb.innerHTML = '<tr><td colspan="10" style="color:var(--muted); text-align:center;">Click "Take Heap Snapshot" before and after UI interactions to inspect exact memory &amp; node deltas.</td></tr>';
      return;
    }
    memSnapshots.forEach((s, i) => {
      const prev = i > 0 ? memSnapshots[i - 1] : null;
      const dHeap = prev ? (s.m.managedHeapBytes - prev.m.managedHeapBytes) / 1024 : 0;
      const dNodes = prev ? (s.m.arenaActiveNodes - prev.m.arenaActiveNodes) : 0;
      const tr = document.createElement('tr');
      tr.innerHTML =
        '<td>#' + (i + 1) + '</td><td>' + esc(s.time) + '</td>' +
        '<td>' + (s.m.managedHeapBytes / 1024).toFixed(1) + ' KB</td>' +
        '<td class="' + (dHeap > 8 ? 'delta-pos' : 'delta-ok') + '">' + (prev ? (dHeap >= 0 ? '+' : '') + dHeap.toFixed(1) + ' KB' : 'baseline') + '</td>' +
        '<td>' + ((s.m.processWorkingSetBytes || 0) / (1024 * 1024)).toFixed(1) + ' MB</td>' +
        '<td>' + s.m.arenaActiveNodes + '</td>' +
        '<td class="' + (dNodes > 0 ? 'delta-pos' : 'delta-ok') + '">' + (prev ? (dNodes >= 0 ? '+' : '') + dNodes : '0') + '</td>' +
        '<td>' + s.m.activeReactiveEffects + '</td>' +
        '<td>' + (s.m.gpuTextureMemoryBytes / 1024).toFixed(1) + ' KB</td>' +
        '<td>' + s.m.gen0Collections + '/' + s.m.gen1Collections + '/' + s.m.gen2Collections + '</td>';
      tb.appendChild(tr);
    });
  }

  function renderSnapshot(snap) {
    lastSnapshot = snap;
    if (typeof snap.selectedNodeId === 'number') selectedNodeId = snap.selectedNodeId;
    $('btnPicker').classList.toggle('picker-on', !!snap.pickerMode);
    $('btnBounds').classList.toggle('active', !!snap.showLayoutBounds);
    $('btnRepaint').classList.toggle('magenta-on', !!snap.showRepaintBoundaries);
    $('btnUndo').disabled = !snap.canUndo;
    $('btnUndo').title = snap.lastUndoLabel ? ('Undo: ' + snap.lastUndoLabel + ' (Ctrl+Z)') : 'Undo (Ctrl+Z)';
    $('btnRedo').disabled = !snap.canRedo;
    $('btnRedo').title = snap.lastRedoLabel ? ('Redo: ' + snap.lastRedoLabel + ' (Ctrl+Y)') : 'Redo (Ctrl+Y)';
    $('summaryStats').textContent = 'FPS ' + snap.averageFps.toFixed(1) + ' | Heap ' + (snap.memory.managedHeapBytes / 1024).toFixed(0) + 'KB | Nodes ' + snap.memory.arenaActiveNodes;
    $('gpuStatus').textContent = 'Backend: ' + snap.memory.gpuBackendName;

    nodeIndex = new Map(); parentIndex = new Map();
    indexNodes(snap.rootElement, 0);
    renderTree(snap.rootElement);
    renderBreadcrumb();
    renderSelectedNode();
    drawMinimap(snap);
    renderTokens(snap.theme);
    renderPerfKpis(snap);
    drawFlamegraph(snap.recentFrames || []);
    renderMemKpis(snap.memory);
    drawMemoryTrend(snap.memoryTrend || [], snap.memory);
  }

  // Toolbar & DOM Quick Actions
  $('btnPicker').onclick = () => sendCommand({ command: 'setPickerMode', pickerMode: !(lastSnapshot && lastSnapshot.pickerMode) });
  $('btnUndo').onclick = () => sendCommand({ command: 'undo' });
  $('btnRedo').onclick = () => sendCommand({ command: 'redo' });
  $('btnBounds').onclick = () => sendCommand({ command: 'setOverlayFlags', showLayoutBounds: !(lastSnapshot && lastSnapshot.showLayoutBounds) });
  $('btnRepaint').onclick = () => sendCommand({ command: 'setOverlayFlags', showRepaintBoundaries: !(lastSnapshot && lastSnapshot.showRepaintBoundaries) });
  $('btnClearSel').onclick = () => { selectedNodeId = 0; sendCommand({ command: 'setOverlayFlags', clearSelection: true }); };
  $('btnForceGcTop').onclick = () => sendCommand({ command: 'forceGc' });
  $('btnForceGc').onclick = () => sendCommand({ command: 'forceGc' });
  $('btnTakeSnap').onclick = () => { if (!lastSnapshot) return; memSnapshots.push({ time: new Date().toLocaleTimeString(), m: lastSnapshot.memory }); renderMemSnapshotTable(); };
  $('btnClearSnaps').onclick = () => { memSnapshots = []; renderMemSnapshotTable(); };

  const targetOrRoot = () => selectedNodeId || (lastSnapshot && lastSnapshot.rootElement ? lastSnapshot.rootElement.nodeId : 0);
  $('btnQuickDiv').onclick = () => { const id = targetOrRoot(); if (id) sendCommand({ command: 'insertElement', nodeId: id, tag: 'div', positionMode: 'append' }); };
  $('btnQuickTxt').onclick = () => { const id = targetOrRoot(); if (id) sendCommand({ command: 'insertElement', nodeId: id, tag: 'text', text: 'New Text', positionMode: 'append' }); };
  $('btnQuickBtn').onclick = () => { const id = targetOrRoot(); if (id) sendCommand({ command: 'insertElement', nodeId: id, tag: 'button', text: 'Button', positionMode: 'append' }); };
  $('btnQuickDup').onclick = () => { if (selectedNodeId) sendCommand({ command: 'duplicateNode', nodeId: selectedNodeId }); };
  $('btnQuickHide').onclick = () => { if (selectedNodeId) sendCommand({ command: 'toggleHidden', nodeId: selectedNodeId }); };
  $('btnQuickUp').onclick = () => { if (selectedNodeId) sendCommand({ command: 'moveNode', nodeId: selectedNodeId, positionMode: 'up' }); };
  $('btnQuickDown').onclick = () => { if (selectedNodeId) sendCommand({ command: 'moveNode', nodeId: selectedNodeId, positionMode: 'down' }); };
  $('btnQuickDel').onclick = () => { if (selectedNodeId) sendCommand({ command: 'deleteNode', nodeId: selectedNodeId }); };

  $('btnCopyCss').onclick = () => {
    if (!selectedNodeId) return;
    sendCommand({ command: 'exportCss', nodeId: selectedNodeId }, res => {
      if (res.success && res.exportedCss) {
        if (navigator.clipboard && navigator.clipboard.writeText) navigator.clipboard.writeText(res.exportedCss).catch(() => {});
        $('cmdStatus').textContent = '[OK] Copied CSS to clipboard (' + res.exportedCss.split('\n').length + ' lines).';
      }
    });
  };

  // Global keyboard shortcuts (Ctrl+Z / Ctrl+Y / Tree arrows / H / Delete)
  window.addEventListener('keydown', e => {
    const tag = (e.target && e.target.tagName || '').toLowerCase();
    const typing = tag === 'input' || tag === 'textarea' || tag === 'select';
    if ((e.ctrlKey || e.metaKey) && !typing) {
      if (e.key.toLowerCase() === 'z') { e.preventDefault(); sendCommand({ command: e.shiftKey ? 'redo' : 'undo' }); return; }
      if (e.key.toLowerCase() === 'y') { e.preventDefault(); sendCommand({ command: 'redo' }); return; }
    }
    if (typing || !selectedNodeId) return;
    if (e.key.toLowerCase() === 'h') { e.preventDefault(); sendCommand({ command: 'toggleHidden', nodeId: selectedNodeId }); }
    else if (e.key === 'Delete') { e.preventDefault(); sendCommand({ command: 'deleteNode', nodeId: selectedNodeId }); }
    else if (e.key === 'ArrowDown' || e.key === 'ArrowUp') {
      const idx = visibleTreeIds.indexOf(selectedNodeId);
      const nextIdx = e.key === 'ArrowDown' ? idx + 1 : idx - 1;
      if (idx >= 0 && nextIdx >= 0 && nextIdx < visibleTreeIds.length) {
        e.preventDefault();
        selectedNodeId = visibleTreeIds[nextIdx];
        sendCommand({ command: 'selectNode', nodeId: selectedNodeId });
      }
    } else if (e.key === 'ArrowLeft') {
      const n = nodeIndex.get(selectedNodeId);
      if (n && n.children && n.children.length && !collapsedIds.has(selectedNodeId)) { collapsedIds.add(selectedNodeId); renderTree(lastSnapshot.rootElement); }
      else if (parentIndex.get(selectedNodeId)) { selectedNodeId = parentIndex.get(selectedNodeId); sendCommand({ command: 'selectNode', nodeId: selectedNodeId }); }
    } else if (e.key === 'ArrowRight') {
      if (collapsedIds.delete(selectedNodeId) && lastSnapshot) renderTree(lastSnapshot.rootElement);
    }
  });

  $('treeFilter').oninput = () => { if (lastSnapshot) renderTree(lastSnapshot.rootElement); };
  $('computedFilter').oninput = () => renderSelectedNode();
  $('btnExpandAll').onclick = () => { collapsedIds.clear(); if (lastSnapshot) renderTree(lastSnapshot.rootElement); };
  $('btnCollapseAll').onclick = () => {
    collapsedIds.clear();
    nodeIndex.forEach(n => { if (n.children && n.children.length && n.nodeId !== (lastSnapshot && lastSnapshot.rootElement && lastSnapshot.rootElement.nodeId)) collapsedIds.add(n.nodeId); });
    if (lastSnapshot) renderTree(lastSnapshot.rootElement);
  };

  // Interactive Minimap
  const vpCanvas = $('viewportCanvas');
  function mapCanvasCoords(ev) {
    const m = vpCanvas._map; if (!m) return null;
    const rect = vpCanvas.getBoundingClientRect();
    const lx = ((ev.clientX - rect.left) * (vpCanvas.width / rect.width) - m.ox) / m.scale;
    const ly = ((ev.clientY - rect.top) * (vpCanvas.height / rect.height) - m.oy) / m.scale;
    return (lx < 0 || ly < 0 || lx > m.vpW || ly > m.vpH) ? null : { x: lx, y: ly };
  }
  let hoverThrottle = 0;
  vpCanvas.onmousemove = ev => { const now = performance.now(); if (now - hoverThrottle < 45) return; hoverThrottle = now; const pt = mapCanvasCoords(ev); if (pt) sendCommand({ command: 'hoverAt', x: pt.x, y: pt.y }); };
  vpCanvas.onmouseleave = () => sendCommand({ command: 'hoverNode', nodeId: 0 });
  vpCanvas.onclick = ev => { const pt = mapCanvasCoords(ev); if (pt) sendCommand({ command: 'pickAt', x: pt.x, y: pt.y }); };

  // Flamegraph hover
  $('flameCanvas').onmousemove = ev => {
    const frames = $('flameCanvas')._frames; if (!frames || !frames.length) return;
    const rect = $('flameCanvas').getBoundingClientRect();
    const idx = Math.floor((((ev.clientX - rect.left) * ($('flameCanvas').width / rect.width)) - 10) / (($('flameCanvas').width - 20) / frames.length));
    if (idx < 0 || idx >= frames.length) return;
    const f = frames[idx];
    $('flameHoverInfo').textContent = 'Frame #' + f.frameNumber + ': Total ' + f.totalFrameMs.toFixed(2) + 'ms | Input ' + f.inputMs.toFixed(2) + ' | Reactive ' + f.reactiveFlushMs.toFixed(2) + ' | Style ' + f.styleMs.toFixed(2) + ' | Layout ' + f.layoutMs.toFixed(2) + ' | Paint ' + f.paintRecordMs.toFixed(2) + ' | GPU ' + f.gpuSubmitMs.toFixed(2) + ' ms | Alloc ' + f.managedAllocatedBytesDelta + ' B';
  };

  // Interactive 4-Layer Box Model edge inline click-to-edit
  document.querySelectorAll('[data-boxprop]').forEach(el => {
    el.onclick = () => {
      if (!selectedNodeId) return;
      const prop = el.dataset.boxprop;
      startInlineTextEdit(el, (el.textContent || '0') + 'px',
        v => sendCommand({ command: 'setInlineStyle', nodeId: selectedNodeId, property: prop, value: v }),
        nudged => sendCommand({ command: 'setInlineStyle', nodeId: selectedNodeId, property: prop, value: nudged }));
    };
  });

  // :hov, .cls, [data-*], Text, Name, Insert Element & Live Style controls
  document.querySelectorAll('.hov-btn').forEach(b => { b.onclick = () => { if (selectedNodeId) sendCommand({ command: 'toggleState', nodeId: selectedNodeId, stateName: b.dataset.state }); }; });
  $('btnAddClass').onclick = () => { const c = $('addClassInput').value.trim(); if (selectedNodeId && c) { sendCommand({ command: 'toggleClass', nodeId: selectedNodeId, className: c, enabled: true }); $('addClassInput').value = ''; } };
  $('addClassInput').onkeydown = e => { if (e.key === 'Enter') $('btnAddClass').click(); };
  $('btnAddAttr').onclick = () => { const k = $('attrNameInput').value.trim(); if (selectedNodeId && k) { sendCommand({ command: 'setAttribute', nodeId: selectedNodeId, attributeName: k, attributeValue: $('attrValInput').value }); $('attrNameInput').value = ''; $('attrValInput').value = ''; } };
  $('attrValInput').onkeydown = e => { if (e.key === 'Enter') $('btnAddAttr').click(); };
  $('btnSetText').onclick = () => { if (selectedNodeId) sendCommand({ command: 'setText', nodeId: selectedNodeId, text: $('nodeTextInput').value }); };
  $('nodeTextInput').onkeydown = e => { if (e.key === 'Enter') $('btnSetText').click(); };
  $('btnSetName').onclick = () => { if (selectedNodeId) sendCommand({ command: 'setName', nodeId: selectedNodeId, name: $('nodeNameInput').value }); };
  $('nodeNameInput').onkeydown = e => { if (e.key === 'Enter') $('btnSetName').click(); };
  $('btnInsertEl').onclick = () => {
    const id = targetOrRoot(); if (!id) return;
    sendCommand({ command: 'insertElement', nodeId: id, tag: $('insTag').value, positionMode: $('insPos').value, text: $('insText').value || null, className: $('insClass').value.trim() || null, cssText: $('insCss').value.trim() || null });
    $('insText').value = ''; $('insCss').value = '';
  };

  function bindLiveStyle(elId, prop, fmt) {
    $(elId).oninput = e => { if (!selectedNodeId) return; sendCommand({ command: 'setInlineStyle', nodeId: selectedNodeId, property: prop, value: fmt ? fmt(e.target.value) : e.target.value }); };
  }
  bindLiveStyle('pickBg', 'background'); bindLiveStyle('pickFg', 'color'); bindLiveStyle('pickBd', 'borderColor');
  $('selDisplay').onchange = e => { if (selectedNodeId) sendCommand({ command: 'setInlineStyle', nodeId: selectedNodeId, property: 'display', value: e.target.value }); };
  $('selFlexDir').onchange = e => { if (selectedNodeId) sendCommand({ command: 'setInlineStyle', nodeId: selectedNodeId, property: 'flex-direction', value: e.target.value }); };
  $('selFlexWrap').onchange = e => { if (selectedNodeId) sendCommand({ command: 'setInlineStyle', nodeId: selectedNodeId, property: 'flex-wrap', value: e.target.value }); };
  bindLiveStyle('slOpacity', 'opacity', v => Number(v).toFixed(2));
  bindLiveStyle('slRadius', 'borderRadius', v => v + 'px');
  bindLiveStyle('slFont', 'fontSize', v => v + 'px');
  bindLiveStyle('slPad', 'padding', v => v + 'px');
  bindLiveStyle('slGap', 'gap', v => v + 'px');
  bindLiveStyle('slTx', 'translateX', v => v + 'px');
  bindLiveStyle('slTy', 'translateY', v => v + 'px');

  $('btnApplyStyle').onclick = () => {
    if (!selectedNodeId) { $('cmdStatus').textContent = '[ERR] Select a node first.'; return; }
    const p = $('styleProp').value.trim(), v = $('styleVal').value.trim();
    if (p.includes(':')) sendCommand({ command: 'applyCssText', nodeId: selectedNodeId, cssText: p });
    else sendCommand({ command: 'setInlineStyle', nodeId: selectedNodeId, property: p, value: v });
  };
  $('styleVal').onkeydown = e => {
    if (e.key === 'Enter') { $('btnApplyStyle').click(); return; }
    if ((e.key === 'ArrowUp' || e.key === 'ArrowDown') && selectedNodeId) {
      const nudged = nudgeCssNumber($('styleVal').value, e.key === 'ArrowUp' ? 1 : -1, e.shiftKey);
      if (nudged !== null) { e.preventDefault(); $('styleVal').value = nudged; sendCommand({ command: 'setInlineStyle', nodeId: selectedNodeId, property: $('styleProp').value.trim(), value: nudged }); }
    }
  };
  $('btnClearStyle').onclick = () => { if (!selectedNodeId) { $('cmdStatus').textContent = '[ERR] Select a node first.'; return; } sendCommand({ command: 'clearInlineStyle', nodeId: selectedNodeId }); };

  // Theme & Brand swatch controls
  $('btnLight').onclick = () => sendCommand({ command: 'updateTheme', preset: 'light', primaryHex: $('primaryPicker').value, motion: $('motionToggle').checked });
  $('btnDark').onclick = () => sendCommand({ command: 'updateTheme', preset: 'dark', primaryHex: $('primaryPicker').value, motion: $('motionToggle').checked });
  $('btnCompact').onclick = () => sendCommand({ command: 'updateTheme', preset: 'compact', primaryHex: $('primaryPicker').value, motion: $('motionToggle').checked });
  $('btnApplyTheme').onclick = () => sendCommand({ command: 'updateTheme', primaryHex: $('primaryPicker').value, motion: $('motionToggle').checked });
  document.querySelectorAll('.brand-swatch').forEach(b => { b.onclick = () => { $('primaryPicker').value = b.dataset.hex.toLowerCase(); sendCommand({ command: 'updateTheme', primaryHex: b.dataset.hex }); }; });

  connectWs();
})();
</script>
</body>
</html>
""";
}
