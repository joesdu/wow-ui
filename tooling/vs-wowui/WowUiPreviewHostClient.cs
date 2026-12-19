using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Media.Imaging;

namespace WowUI.VisualStudio
{
    [DataContract]
    public sealed class WowUiPreviewOptions
    {
        [DataMember(Name = "theme")]
        public string Theme { get; set; } = "light";

        [DataMember(Name = "primaryColor", EmitDefaultValue = false)]
        public string? PrimaryColor { get; set; }

        [DataMember(Name = "width")]
        public int Width { get; set; } = 960;

        [DataMember(Name = "height")]
        public int Height { get; set; } = 640;

        [DataMember(Name = "scale")]
        public float Scale { get; set; } = 1f;

        [DataMember(Name = "scenarioId", EmitDefaultValue = false)]
        public string? ScenarioId { get; set; }

        [DataMember(Name = "inspectEnabled")]
        public bool InspectEnabled { get; set; }

        [DataMember(Name = "mode")]
        public string Mode { get; set; } = "auto";
    }

    [DataContract]
    public sealed class WowUiPreviewScenario
    {
        [DataMember(Name = "id")]
        public string Id { get; set; } = "default";

        [DataMember(Name = "name")]
        public string Name { get; set; } = "Default";

        [DataMember(Name = "kind")]
        public string Kind { get; set; } = "default";

        [DataMember(Name = "width")]
        public int Width { get; set; }

        [DataMember(Name = "height")]
        public int Height { get; set; }

        [DataMember(Name = "theme")]
        public string? Theme { get; set; }

        [DataMember(Name = "primaryColor")]
        public string? PrimaryColor { get; set; }
    }

    [DataContract]
    public sealed class WowUiPreviewDiagnostic
    {
        [DataMember(Name = "code")]
        public string Code { get; set; } = string.Empty;

        [DataMember(Name = "message")]
        public string Message { get; set; } = string.Empty;

        [DataMember(Name = "severity")]
        public string Severity { get; set; } = "info";

        [DataMember(Name = "filePath")]
        public string? FilePath { get; set; }

        [DataMember(Name = "line")]
        public int Line { get; set; } = 1;

        [DataMember(Name = "column")]
        public int Column { get; set; } = 1;
    }

    [DataContract]
    public sealed class WowUiPreviewBox
    {
        [DataMember(Name = "nodeId")]
        public uint NodeId { get; set; }

        [DataMember(Name = "tag")]
        public string Tag { get; set; } = string.Empty;

        [DataMember(Name = "classes")]
        public string Classes { get; set; } = string.Empty;

        [DataMember(Name = "text")]
        public string? Text { get; set; }

        [DataMember(Name = "x")]
        public float X { get; set; }

        [DataMember(Name = "y")]
        public float Y { get; set; }

        [DataMember(Name = "width")]
        public float Width { get; set; }

        [DataMember(Name = "height")]
        public float Height { get; set; }
    }

    [DataContract]
    public sealed class WowUiPreviewSourceLocation
    {
        [DataMember(Name = "filePath")]
        public string FilePath { get; set; } = string.Empty;

        [DataMember(Name = "line")]
        public int Line { get; set; } = 1;

        [DataMember(Name = "column")]
        public int Column { get; set; } = 1;

        [DataMember(Name = "endLine")]
        public int EndLine { get; set; } = 1;

        [DataMember(Name = "endColumn")]
        public int EndColumn { get; set; } = 1;

        [DataMember(Name = "elementSummary")]
        public string ElementSummary { get; set; } = string.Empty;

        [DataMember(Name = "box")]
        public WowUiPreviewBox? Box { get; set; }
    }

    [DataContract]
    public sealed class WowUiPreviewInitializeResult
    {
        [DataMember(Name = "name")]
        public string Name { get; set; } = string.Empty;

        [DataMember(Name = "version")]
        public string Version { get; set; } = string.Empty;

        [DataMember(Name = "renderer")]
        public string Renderer { get; set; } = string.Empty;

        [DataMember(Name = "supportsLiveMode")]
        public bool SupportsLiveMode { get; set; }

        [DataMember(Name = "supportsStaticFallback")]
        public bool SupportsStaticFallback { get; set; }

        [DataMember(Name = "supportsHotPatch")]
        public bool SupportsHotPatch { get; set; }

        [DataMember(Name = "supportsInspect")]
        public bool SupportsInspect { get; set; }
    }

    [DataContract]
    public sealed class WowUiPreviewInspectResult
    {
        [DataMember(Name = "hit")]
        public bool Hit { get; set; }

        [DataMember(Name = "box")]
        public WowUiPreviewBox? Box { get; set; }

        [DataMember(Name = "source")]
        public WowUiPreviewSourceLocation? Source { get; set; }
    }

    [DataContract]
    public sealed class WowUiPreviewFrame
    {
        [DataMember(Name = "sessionId")]
        public string SessionId { get; set; } = string.Empty;

        [DataMember(Name = "filePath")]
        public string FilePath { get; set; } = string.Empty;

        [DataMember(Name = "frameSequence")]
        public long FrameSequence { get; set; }

        [DataMember(Name = "mode")]
        public string Mode { get; set; } = "static-ast";

        [DataMember(Name = "statusMessage")]
        public string StatusMessage { get; set; } = string.Empty;

        [DataMember(Name = "pngBase64")]
        public string PngBase64 { get; set; } = string.Empty;

        [DataMember(Name = "logicalWidth")]
        public int LogicalWidth { get; set; }

        [DataMember(Name = "logicalHeight")]
        public int LogicalHeight { get; set; }

        [DataMember(Name = "physicalWidth")]
        public int PhysicalWidth { get; set; }

        [DataMember(Name = "physicalHeight")]
        public int PhysicalHeight { get; set; }

        [DataMember(Name = "scale")]
        public float Scale { get; set; } = 1f;

        [DataMember(Name = "renderMs")]
        public double RenderMs { get; set; }

        [DataMember(Name = "nodeCount")]
        public int NodeCount { get; set; }

        [DataMember(Name = "componentName")]
        public string ComponentName { get; set; } = string.Empty;

        [DataMember(Name = "cursor")]
        public string Cursor { get; set; } = "default";

        [DataMember(Name = "theme")]
        public string Theme { get; set; } = "light";

        [DataMember(Name = "primaryColor")]
        public string? PrimaryColor { get; set; }

        [DataMember(Name = "scenarios")]
        public WowUiPreviewScenario[]? Scenarios { get; set; }

        [DataMember(Name = "activeScenarioId")]
        public string ActiveScenarioId { get; set; } = "default";

        [DataMember(Name = "diagnostics")]
        public WowUiPreviewDiagnostic[]? Diagnostics { get; set; }

        [DataMember(Name = "inspectHighlight")]
        public WowUiPreviewSourceLocation? InspectHighlight { get; set; }

        /// <summary>
        /// Frozen WPF bitmap decoded on the background transport thread so the Visual Studio UI thread
        /// assigns <c>Image.Source</c> in O(1) without Base64 or PNG decompression stalls.
        /// </summary>
        [IgnoreDataMember]
        public BitmapSource? DecodedBitmap { get; internal set; }
    }

    [DataContract]
    public sealed class WowUiPreviewStatus
    {
        [DataMember(Name = "sessionId")]
        public string SessionId { get; set; } = string.Empty;

        [DataMember(Name = "filePath")]
        public string FilePath { get; set; } = string.Empty;

        [DataMember(Name = "state")]
        public string State { get; set; } = string.Empty;

        [DataMember(Name = "message")]
        public string Message { get; set; } = string.Empty;
    }

    [DataContract]
    internal sealed class WowUiPreviewRevealNotification
    {
        [DataMember(Name = "sessionId")]
        public string SessionId { get; set; } = string.Empty;

        [DataMember(Name = "location")]
        public WowUiPreviewSourceLocation? Location { get; set; }
    }

    /// <summary>
    /// Zero-dependency .NET Framework 4.7.2 JSON-RPC 2.0 stdio client for <c>wowui-preview-host --stdio</c>.
    /// Uses BCL <see cref="DataContractJsonSerializer"/> so it executes reliably in both Visual Studio 2022/2026
    /// and standalone .NET Framework verification harnesses without shipping extra runtime assemblies.
    /// </summary>
    public sealed class WowUiPreviewHostClient : IDisposable
    {
        private static readonly ConcurrentDictionary<Type, DataContractJsonSerializer> SerializerCache =
            new ConcurrentDictionary<Type, DataContractJsonSerializer>();

        private readonly object _sync = new object();
        private readonly SemaphoreSlim _writeLock = new SemaphoreSlim(1, 1);
        private readonly ConcurrentDictionary<int, TaskCompletionSource<string?>> _pending = new ConcurrentDictionary<int, TaskCompletionSource<string?>>();
        private Process? _process;
        private Stream? _stdin;
        private Stream? _stdout;
        private CancellationTokenSource? _readerCts;
        private int _nextId;
        private bool _disposed;

        public event EventHandler<WowUiPreviewFrame>? FrameReceived;
        public event EventHandler<WowUiPreviewStatus>? StatusChanged;
        public event EventHandler<WowUiPreviewSourceLocation>? SourceRevealed;

        public bool IsRunning
        {
            get
            {
                lock (_sync)
                {
                    return _process != null && !_process.HasExited;
                }
            }
        }

        /// <summary>
        /// Resolves the command and arguments required to launch <c>wowui-preview-host --stdio</c>.
        /// Searches environment override, VSIX bundled preview directory, and workspace build outputs.
        /// </summary>
        public static Tuple<string, string> ResolveLaunchSpec(string? documentFilePath = null, string? explicitHostPath = null)
        {
            var candidateOverride = !string.IsNullOrWhiteSpace(explicitHostPath)
                ? explicitHostPath!.Trim()
                : Environment.GetEnvironmentVariable("WOWUI_PREVIEW_HOST_PATH");

            if (!string.IsNullOrWhiteSpace(candidateOverride))
            {
                return BuildLaunchTuple(candidateOverride!);
            }

            var asmDir = Path.GetDirectoryName(typeof(WowUiPreviewHostClient).Assembly.Location) ?? string.Empty;
            var bundledCandidates = new[]
            {
                Path.Combine(asmDir, "preview", "wowui-preview-host.exe"),
                Path.Combine(asmDir, "preview", "wowui-preview-host.dll")
            };
            foreach (var c in bundledCandidates)
            {
                if (File.Exists(c))
                {
                    return BuildLaunchTuple(c);
                }
            }

            // Ascend from documentFilePath (or current working directory) to locate workspace PreviewHost outputs
            var searchStart = !string.IsNullOrWhiteSpace(documentFilePath)
                ? Path.GetDirectoryName(Path.GetFullPath(documentFilePath))
                : Environment.CurrentDirectory;

            var dir = searchStart;
            while (!string.IsNullOrEmpty(dir))
            {
                var relCandidates = new[]
                {
                    Path.Combine(dir, "artifacts", "preview-host", "wowui-preview-host.exe"),
                    Path.Combine(dir, "artifacts", "preview-host", "wowui-preview-host.dll"),
                    Path.Combine(dir, "tooling", "WowUI.PreviewHost", "bin", "Release", "net11.0", "wowui-preview-host.exe"),
                    Path.Combine(dir, "tooling", "WowUI.PreviewHost", "bin", "Release", "net11.0", "wowui-preview-host.dll"),
                    Path.Combine(dir, "tooling", "WowUI.PreviewHost", "bin", "Debug", "net11.0", "wowui-preview-host.exe"),
                    Path.Combine(dir, "tooling", "WowUI.PreviewHost", "bin", "Debug", "net11.0", "wowui-preview-host.dll")
                };
                foreach (var c in relCandidates)
                {
                    if (File.Exists(c))
                    {
                        return BuildLaunchTuple(c);
                    }
                }

                var proj = Path.Combine(dir, "tooling", "WowUI.PreviewHost", "WowUI.PreviewHost.csproj");
                if (File.Exists(proj))
                {
                    return Tuple.Create("dotnet", $"run --project \"{proj}\" -- --stdio");
                }

                dir = Path.GetDirectoryName(dir);
            }

            return Tuple.Create("wowui-preview-host.exe", "--stdio");
        }

        private static Tuple<string, string> BuildLaunchTuple(string path)
        {
            return path.EndsWith(".dll", StringComparison.OrdinalIgnoreCase)
                ? Tuple.Create("dotnet", $"\"{path}\" --stdio")
                : Tuple.Create(path, "--stdio");
        }

        public async Task<WowUiPreviewInitializeResult?> StartAsync(
            string? documentFilePath = null,
            string? explicitHostPath = null,
            CancellationToken ct = default)
        {
            lock (_sync)
            {
                if (_disposed) throw new ObjectDisposedException(nameof(WowUiPreviewHostClient));
                if (_process == null || _process.HasExited)
                {
                    var spec = ResolveLaunchSpec(documentFilePath, explicitHostPath);
                    var psi = new ProcessStartInfo(spec.Item1, spec.Item2)
                    {
                        RedirectStandardInput = true,
                        RedirectStandardOutput = true,
                        RedirectStandardError = true,
                        UseShellExecute = false,
                        CreateNoWindow = true
                    };
                    if (!string.IsNullOrWhiteSpace(documentFilePath))
                    {
                        var wd = Path.GetDirectoryName(Path.GetFullPath(documentFilePath));
                        if (!string.IsNullOrEmpty(wd) && Directory.Exists(wd))
                        {
                            psi.WorkingDirectory = wd;
                        }
                    }

                    var proc = Process.Start(psi);
                    if (proc == null) return null;

                    _process = proc;
                    _stdin = proc.StandardInput.BaseStream;
                    _stdout = proc.StandardOutput.BaseStream;
                    _readerCts = new CancellationTokenSource();

                    // Continuously drain stderr so the child process can never block on pipe backpressure.
                    proc.ErrorDataReceived += (_, _) => { };
                    proc.BeginErrorReadLine();

                    var stdoutRef = _stdout;
                    var readerToken = _readerCts.Token;
                    _ = Task.Run(() => ReadLoopAsync(stdoutRef, readerToken), readerToken);
                }
            }

            var raw = await SendRequestRawAsync("preview/initialize", "{}", ct).ConfigureAwait(false);
            return raw != null ? DeserializeJson<WowUiPreviewInitializeResult>(raw) : null;
        }

        public async Task<WowUiPreviewFrame?> OpenAsync(
            string sessionId,
            string filePath,
            string? source,
            string? workspaceRoot,
            WowUiPreviewOptions options,
            CancellationToken ct = default)
        {
            var payload = new OpenRequestDto
            {
                SessionId = sessionId,
                FilePath = filePath,
                Source = source,
                WorkspaceRoot = workspaceRoot,
                Options = options
            };
            var raw = await SendRequestRawAsync("preview/open", SerializeJson(payload), ct).ConfigureAwait(false);
            return DecodeFrameOnBackground(raw);
        }

        public async Task<WowUiPreviewFrame?> UpdateDocumentAsync(
            string sessionId,
            string filePath,
            string source,
            bool triggerRebuild,
            CancellationToken ct = default)
        {
            var payload = new UpdateDocumentDto
            {
                SessionId = sessionId,
                FilePath = filePath,
                Source = source,
                TriggerRebuild = triggerRebuild
            };
            var raw = await SendRequestRawAsync("preview/updateDocument", SerializeJson(payload), ct).ConfigureAwait(false);
            return DecodeFrameOnBackground(raw);
        }

        public async Task<WowUiPreviewFrame?> SetOptionsAsync(
            string sessionId,
            WowUiPreviewOptions options,
            CancellationToken ct = default)
        {
            var payload = new SetOptionsDto { SessionId = sessionId, Options = options };
            var raw = await SendRequestRawAsync("preview/setOptions", SerializeJson(payload), ct).ConfigureAwait(false);
            return DecodeFrameOnBackground(raw);
        }

        public Task SendPointerEventAsync(
            string sessionId,
            string kind,
            float x,
            float y,
            float deltaX = 0f,
            float deltaY = 0f,
            int button = 0,
            CancellationToken ct = default)
        {
            var payload = new PointerEventDto
            {
                SessionId = sessionId,
                Kind = kind,
                X = x,
                Y = y,
                DeltaX = deltaX,
                DeltaY = deltaY,
                Button = button
            };
            return SendRequestRawAsync("preview/pointerEvent", SerializeJson(payload), ct);
        }

        public Task SendKeyEventAsync(
            string sessionId,
            string kind,
            string? key,
            string? text,
            bool ctrl,
            bool shift,
            bool alt,
            bool meta,
            CancellationToken ct = default)
        {
            var payload = new KeyEventDto
            {
                SessionId = sessionId,
                Kind = kind,
                Key = key,
                Text = text,
                Ctrl = ctrl,
                Shift = shift,
                Alt = alt,
                Meta = meta
            };
            return SendRequestRawAsync("preview/keyEvent", SerializeJson(payload), ct);
        }

        public async Task<WowUiPreviewInspectResult?> InspectAtAsync(
            string sessionId,
            float x,
            float y,
            bool reveal,
            CancellationToken ct = default)
        {
            var payload = new InspectAtDto { SessionId = sessionId, X = x, Y = y, Reveal = reveal };
            var raw = await SendRequestRawAsync("preview/inspectAt", SerializeJson(payload), ct).ConfigureAwait(false);
            return raw != null ? DeserializeJson<WowUiPreviewInspectResult>(raw) : null;
        }

        public async Task<WowUiPreviewFrame?> RebuildAsync(string sessionId, CancellationToken ct = default)
        {
            var payload = new RebuildDto { SessionId = sessionId, ForceRebuild = true };
            var raw = await SendRequestRawAsync("preview/rebuild", SerializeJson(payload), ct).ConfigureAwait(false);
            return DecodeFrameOnBackground(raw);
        }

        public Task CloseSessionAsync(string sessionId, CancellationToken ct = default)
        {
            var payload = new CloseDto { SessionId = sessionId };
            return SendRequestRawAsync("preview/close", SerializeJson(payload), ct);
        }

        public async Task ShutdownAsync()
        {
            try
            {
                using (var cts = new CancellationTokenSource(800))
                {
                    await SendRequestRawAsync("shutdown", "null", cts.Token).ConfigureAwait(false);
                }
                await WriteFramedAsync("{\"jsonrpc\":\"2.0\",\"method\":\"exit\",\"params\":null}", CancellationToken.None).ConfigureAwait(false);
            }
            catch
            {
                // Best-effort shutdown.
            }
            finally
            {
                StopProcess();
            }
        }

        private async Task<string?> SendRequestRawAsync(string method, string paramsJson, CancellationToken ct)
        {
            var id = Interlocked.Increment(ref _nextId);
            var tcs = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
            _pending[id] = tcs;

            using (ct.Register(() =>
            {
                if (_pending.TryRemove(id, out var waiter))
                {
                    waiter.TrySetCanceled();
                }
            }))
            {
                var json = $"{{\"jsonrpc\":\"2.0\",\"id\":{id},\"method\":\"{method}\",\"params\":{paramsJson}}}";
                var wrote = await WriteFramedAsync(json, ct).ConfigureAwait(false);
                if (!wrote)
                {
                    _pending.TryRemove(id, out _);
                    return null;
                }

                return await tcs.Task.ConfigureAwait(false);
            }
        }

        private async Task<bool> WriteFramedAsync(string json, CancellationToken ct)
        {
            Stream? stdin;
            lock (_sync)
            {
                stdin = _stdin;
            }
            if (stdin == null) return false;

            var body = Encoding.UTF8.GetBytes(json);
            var header = Encoding.ASCII.GetBytes($"Content-Length: {body.Length}\r\n\r\n");

            await _writeLock.WaitAsync(ct).ConfigureAwait(false);
            try
            {
                await stdin.WriteAsync(header, 0, header.Length, ct).ConfigureAwait(false);
                await stdin.WriteAsync(body, 0, body.Length, ct).ConfigureAwait(false);
                await stdin.FlushAsync(ct).ConfigureAwait(false);
                return true;
            }
            catch
            {
                return false;
            }
            finally
            {
                _writeLock.Release();
            }
        }

        private async Task ReadLoopAsync(Stream stdout, CancellationToken ct)
        {
            var reader = new BufferedFramedReader(stdout);
            try
            {
                while (!ct.IsCancellationRequested)
                {
                    var message = await reader.ReadFramedMessageAsync(ct).ConfigureAwait(false);
                    if (message == null) break;
                    DispatchIncomingMessage(message);
                }
            }
            catch
            {
                // Stream closed on exit.
            }
            finally
            {
                foreach (var kv in _pending)
                {
                    if (_pending.TryRemove(kv.Key, out var tcs))
                    {
                        tcs.TrySetResult(null);
                    }
                }
            }
        }

        private void DispatchIncomingMessage(string json)
        {
            if (TryExtractIntProperty(json, "\"id\"", out var id))
            {
                if (_pending.TryRemove(id, out var waiter))
                {
                    var resultJson = ExtractRawJsonProperty(json, "\"result\"");
                    waiter.TrySetResult(resultJson);
                }
                return;
            }

            var method = ExtractStringProperty(json, "\"method\"");
            if (string.IsNullOrEmpty(method)) return;
            var paramsJson = ExtractRawJsonProperty(json, "\"params\"");
            if (string.IsNullOrEmpty(paramsJson)) return;

            if (string.Equals(method, "preview/frame", StringComparison.Ordinal))
            {
                var frame = DecodeFrameOnBackground(paramsJson);
                if (frame != null) FrameReceived?.Invoke(this, frame);
            }
            else if (string.Equals(method, "preview/status", StringComparison.Ordinal))
            {
                var status = DeserializeJson<WowUiPreviewStatus>(paramsJson!);
                if (status != null) StatusChanged?.Invoke(this, status);
            }
            else if (string.Equals(method, "preview/revealSource", StringComparison.Ordinal))
            {
                var reveal = DeserializeJson<WowUiPreviewRevealNotification>(paramsJson!);
                if (reveal?.Location != null) SourceRevealed?.Invoke(this, reveal.Location);
            }
        }

        private static WowUiPreviewFrame? DecodeFrameOnBackground(string? json)
        {
            if (string.IsNullOrEmpty(json)) return null;
            var frame = DeserializeJson<WowUiPreviewFrame>(json!);
            if (frame != null && !string.IsNullOrEmpty(frame.PngBase64))
            {
                try
                {
                    var bytes = Convert.FromBase64String(frame.PngBase64);
                    using (var ms = new MemoryStream(bytes, writable: false))
                    {
                        var bmp = new BitmapImage();
                        bmp.BeginInit();
                        bmp.CacheOption = BitmapCacheOption.OnLoad;
                        bmp.CreateOptions = BitmapCreateOptions.IgnoreColorProfile;
                        bmp.StreamSource = ms;
                        bmp.EndInit();
                        bmp.Freeze();
                        frame.DecodedBitmap = bmp;
                    }
                }
                catch
                {
                    // Non-WPF or transient decode failure: UI thread fallback remains available.
                }
            }
            return frame;
        }

        private sealed class BufferedFramedReader
        {
            private readonly Stream _stream;
            private readonly byte[] _buf = new byte[8192];
            private readonly List<byte> _headerBytes = new List<byte>(128);
            private int _pos;
            private int _len;

            public BufferedFramedReader(Stream stream) => _stream = stream;

            private async Task<int> ReadByteAsync(CancellationToken ct)
            {
                if (_pos >= _len)
                {
                    _len = await _stream.ReadAsync(_buf, 0, _buf.Length, ct).ConfigureAwait(false);
                    _pos = 0;
                    if (_len == 0) return -1;
                }
                return _buf[_pos++];
            }

            private async Task<bool> ReadExactAsync(byte[] destination, CancellationToken ct)
            {
                var offset = 0;
                var remaining = destination.Length;
                while (remaining > 0)
                {
                    var buffered = _len - _pos;
                    if (buffered > 0)
                    {
                        var take = Math.Min(buffered, remaining);
                        Buffer.BlockCopy(_buf, _pos, destination, offset, take);
                        _pos += take;
                        offset += take;
                        remaining -= take;
                        continue;
                    }

                    if (remaining >= _buf.Length)
                    {
                        var n = await _stream.ReadAsync(destination, offset, remaining, ct).ConfigureAwait(false);
                        if (n == 0) return false;
                        offset += n;
                        remaining -= n;
                    }
                    else
                    {
                        _len = await _stream.ReadAsync(_buf, 0, _buf.Length, ct).ConfigureAwait(false);
                        _pos = 0;
                        if (_len == 0) return false;
                    }
                }
                return true;
            }

            public async Task<string?> ReadFramedMessageAsync(CancellationToken ct)
            {
                _headerBytes.Clear();
                var state = 0;

                while (true)
                {
                    var bInt = await ReadByteAsync(ct).ConfigureAwait(false);
                    if (bInt < 0) return null;
                    var b = (byte)bInt;
                    _headerBytes.Add(b);
                    if (_headerBytes.Count > 65536) return null;

                    if (state == 0 && b == '\r') state = 1;
                    else if (state == 1 && b == '\n') state = 2;
                    else if (state == 2 && b == '\r') state = 3;
                    else if (state == 3 && b == '\n') break;
                    else state = b == '\r' ? 1 : 0;
                }

                var rawHeader = _headerBytes.ToArray();
                var headerStart = 0;
                while (headerStart + 3 <= rawHeader.Length &&
                       rawHeader[headerStart] == 0xEF &&
                       rawHeader[headerStart + 1] == 0xBB &&
                       rawHeader[headerStart + 2] == 0xBF)
                {
                    headerStart += 3;
                }

                var headerText = Encoding.ASCII.GetString(rawHeader, headerStart, rawHeader.Length - headerStart);
                var contentLength = -1;
                var lines = headerText.Split(new[] { "\r\n" }, StringSplitOptions.RemoveEmptyEntries);
                for (var i = 0; i < lines.Length; i++)
                {
                    var line = lines[i].Trim();
                    const string prefix = "Content-Length:";
                    if (line.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                    {
                        if (int.TryParse(line.Substring(prefix.Length).Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var len))
                        {
                            contentLength = len;
                        }
                    }
                }

                if (contentLength < 0 || contentLength > 64 * 1024 * 1024) return null;

                var body = new byte[contentLength];
                if (!await ReadExactAsync(body, ct).ConfigureAwait(false)) return null;
                return Encoding.UTF8.GetString(body);
            }
        }

        private static DataContractJsonSerializer GetSerializer(Type type)
            => SerializerCache.GetOrAdd(type, static t => new DataContractJsonSerializer(t));

        private static string SerializeJson<T>(T value)
        {
            var serializer = GetSerializer(typeof(T));
            using (var ms = new MemoryStream())
            {
                serializer.WriteObject(ms, value);
                return Encoding.UTF8.GetString(ms.ToArray());
            }
        }

        private static T? DeserializeJson<T>(string json) where T : class
        {
            if (string.IsNullOrWhiteSpace(json) || string.Equals(json.Trim(), "null", StringComparison.Ordinal))
            {
                return null;
            }

            try
            {
                var serializer = GetSerializer(typeof(T));
                var bytes = Encoding.UTF8.GetBytes(json);
                using (var ms = new MemoryStream(bytes, writable: false))
                {
                    return serializer.ReadObject(ms) as T;
                }
            }
            catch
            {
                return null;
            }
        }

        private static int FindTopLevelPropertyValueStart(string json, string quotedKey)
        {
            var depth = 0;
            var inString = false;
            var escaped = false;
            for (var i = 0; i < json.Length; i++)
            {
                var ch = json[i];
                if (inString)
                {
                    if (escaped) { escaped = false; continue; }
                    if (ch == '\\') { escaped = true; continue; }
                    if (ch == '"') inString = false;
                    continue;
                }

                if (ch == '"')
                {
                    if (depth == 1 &&
                        i + quotedKey.Length <= json.Length &&
                        string.CompareOrdinal(json, i, quotedKey, 0, quotedKey.Length) == 0)
                    {
                        var colon = i + quotedKey.Length;
                        while (colon < json.Length && char.IsWhiteSpace(json[colon])) colon++;
                        if (colon < json.Length && json[colon] == ':')
                        {
                            var valStart = colon + 1;
                            while (valStart < json.Length && char.IsWhiteSpace(json[valStart])) valStart++;
                            return valStart;
                        }
                    }
                    inString = true;
                }
                else if (ch == '{' || ch == '[') depth++;
                else if (ch == '}' || ch == ']') depth--;
            }

            return -1;
        }

        private static bool TryExtractIntProperty(string json, string quotedKey, out int value)
        {
            value = 0;
            var start = FindTopLevelPropertyValueStart(json, quotedKey);
            if (start < 0 || start >= json.Length) return false;
            var end = start;
            if (json[end] == '-') end++;
            while (end < json.Length && char.IsDigit(json[end])) end++;
            if (end == start) return false;
            return int.TryParse(json.Substring(start, end - start), NumberStyles.Integer, CultureInfo.InvariantCulture, out value);
        }

        private static string? ExtractStringProperty(string json, string quotedKey)
        {
            var start = FindTopLevelPropertyValueStart(json, quotedKey);
            if (start < 0 || start >= json.Length || json[start] != '"') return null;
            var sb = new StringBuilder();
            var escaped = false;
            for (var i = start + 1; i < json.Length; i++)
            {
                var ch = json[i];
                if (escaped)
                {
                    sb.Append(ch);
                    escaped = false;
                    continue;
                }
                if (ch == '\\') { escaped = true; continue; }
                if (ch == '"') return sb.ToString();
                sb.Append(ch);
            }
            return null;
        }

        private static string? ExtractRawJsonProperty(string json, string quotedKey)
        {
            var start = FindTopLevelPropertyValueStart(json, quotedKey);
            if (start < 0 || start >= json.Length) return null;

            var first = json[start];
            if (first == '{' || first == '[')
            {
                var depth = 0;
                var inStr = false;
                var esc = false;
                for (var i = start; i < json.Length; i++)
                {
                    var ch = json[i];
                    if (inStr)
                    {
                        if (esc) { esc = false; continue; }
                        if (ch == '\\') { esc = true; continue; }
                        if (ch == '"') inStr = false;
                        continue;
                    }
                    if (ch == '"') inStr = true;
                    else if (ch == '{' || ch == '[') depth++;
                    else if (ch == '}' || ch == ']')
                    {
                        depth--;
                        if (depth == 0)
                        {
                            return json.Substring(start, i - start + 1);
                        }
                    }
                }
                return null;
            }

            if (first == '"')
            {
                var esc = false;
                for (var i = start + 1; i < json.Length; i++)
                {
                    var ch = json[i];
                    if (esc) { esc = false; continue; }
                    if (ch == '\\') { esc = true; continue; }
                    if (ch == '"') return json.Substring(start, i - start + 1);
                }
                return null;
            }

            var end = start;
            while (end < json.Length && json[end] != ',' && json[end] != '}' && json[end] != ']') end++;
            return json.Substring(start, end - start).Trim();
        }

        private void StopProcess()
        {
            Process? proc;
            CancellationTokenSource? cts;
            lock (_sync)
            {
                proc = _process;
                cts = _readerCts;
                _process = null;
                _stdin = null;
                _stdout = null;
                _readerCts = null;
            }

            if (cts != null)
            {
                try { cts.Cancel(); } catch { }
                cts.Dispose();
            }

            if (proc != null)
            {
                try
                {
                    if (!proc.HasExited)
                    {
                        try { proc.StandardInput.Close(); } catch { }
                        if (!proc.WaitForExit(1000))
                        {
                            proc.Kill();
                        }
                    }
                }
                catch { }
                finally
                {
                    proc.Dispose();
                }
            }
        }

        public void Dispose()
        {
            lock (_sync)
            {
                if (_disposed) return;
                _disposed = true;
            }
            StopProcess();
            _writeLock.Dispose();
        }

        [DataContract]
        private sealed class OpenRequestDto
        {
            [DataMember(Name = "sessionId")] public string SessionId { get; set; } = string.Empty;
            [DataMember(Name = "filePath")] public string FilePath { get; set; } = string.Empty;
            [DataMember(Name = "source", EmitDefaultValue = false)] public string? Source { get; set; }
            [DataMember(Name = "workspaceRoot", EmitDefaultValue = false)] public string? WorkspaceRoot { get; set; }
            [DataMember(Name = "options")] public WowUiPreviewOptions? Options { get; set; }
        }

        [DataContract]
        private sealed class UpdateDocumentDto
        {
            [DataMember(Name = "sessionId")] public string SessionId { get; set; } = string.Empty;
            [DataMember(Name = "filePath")] public string FilePath { get; set; } = string.Empty;
            [DataMember(Name = "source")] public string Source { get; set; } = string.Empty;
            [DataMember(Name = "triggerRebuild")] public bool TriggerRebuild { get; set; }
        }

        [DataContract]
        private sealed class SetOptionsDto
        {
            [DataMember(Name = "sessionId")] public string SessionId { get; set; } = string.Empty;
            [DataMember(Name = "options")] public WowUiPreviewOptions? Options { get; set; }
        }

        [DataContract]
        private sealed class PointerEventDto
        {
            [DataMember(Name = "sessionId")] public string SessionId { get; set; } = string.Empty;
            [DataMember(Name = "kind")] public string Kind { get; set; } = string.Empty;
            [DataMember(Name = "x")] public float X { get; set; }
            [DataMember(Name = "y")] public float Y { get; set; }
            [DataMember(Name = "deltaX")] public float DeltaX { get; set; }
            [DataMember(Name = "deltaY")] public float DeltaY { get; set; }
            [DataMember(Name = "button")] public int Button { get; set; }
        }

        [DataContract]
        private sealed class KeyEventDto
        {
            [DataMember(Name = "sessionId")] public string SessionId { get; set; } = string.Empty;
            [DataMember(Name = "kind")] public string Kind { get; set; } = string.Empty;
            [DataMember(Name = "key", EmitDefaultValue = false)] public string? Key { get; set; }
            [DataMember(Name = "text", EmitDefaultValue = false)] public string? Text { get; set; }
            [DataMember(Name = "ctrl")] public bool Ctrl { get; set; }
            [DataMember(Name = "shift")] public bool Shift { get; set; }
            [DataMember(Name = "alt")] public bool Alt { get; set; }
            [DataMember(Name = "meta")] public bool Meta { get; set; }
        }

        [DataContract]
        private sealed class InspectAtDto
        {
            [DataMember(Name = "sessionId")] public string SessionId { get; set; } = string.Empty;
            [DataMember(Name = "x")] public float X { get; set; }
            [DataMember(Name = "y")] public float Y { get; set; }
            [DataMember(Name = "reveal")] public bool Reveal { get; set; }
        }

        [DataContract]
        private sealed class RebuildDto
        {
            [DataMember(Name = "sessionId")] public string SessionId { get; set; } = string.Empty;
            [DataMember(Name = "forceRebuild")] public bool ForceRebuild { get; set; } = true;
        }

        [DataContract]
        private sealed class CloseDto
        {
            [DataMember(Name = "sessionId")] public string SessionId { get; set; } = string.Empty;
        }
    }
}
