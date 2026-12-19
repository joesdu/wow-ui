using System.Globalization;
using System.Text;
using System.Text.Json;

namespace WowUI.PreviewHost;

/// <summary>
/// JSON-RPC 2.0 <c>Content-Length</c> framed stdio transport server for <see cref="PreviewSessionManager"/>.
/// Shared by both the VS Code extension (<c>tooling/vscode-wowui</c>) and the Visual Studio VSIX
/// (<c>tooling/vs-wowui</c>) so both IDEs operate identically with zero local port conflicts.
/// </summary>
public static class PreviewStdioServer
{
    private const int MaxMessageBytes = 64 * 1024 * 1024;
    private const int MaxHeaderBytes = 64 * 1024;

    private static readonly PreviewInitializeResult InitResult = new(
        Name: "wowui-preview-host",
        Version: "0.3.0",
        Renderer: "SkiaCpuRaster + HotReload + StaticAST",
        SupportsLiveMode: true,
        SupportsStaticFallback: true,
        SupportsHotPatch: true,
        SupportsInspect: true);

    public static async Task<int> RunAsync(Stream input, Stream output, PreviewSessionManager? manager = null)
    {
        ArgumentNullException.ThrowIfNull(input);
        ArgumentNullException.ThrowIfNull(output);

        var ownsManager = manager is null;
        manager ??= new PreviewSessionManager();
        var reader = new FramedStreamReader(input);
        var writeLock = new SemaphoreSlim(1, 1);
        var shutdownRequested = false;

        async Task WriteRawFramedAsync(string json)
        {
            var body = Encoding.UTF8.GetBytes(json);
            var header = Encoding.ASCII.GetBytes($"Content-Length: {body.Length}\r\n\r\n");
            await writeLock.WaitAsync().ConfigureAwait(false);
            try
            {
                await output.WriteAsync(header).ConfigureAwait(false);
                await output.WriteAsync(body).ConfigureAwait(false);
                await output.FlushAsync().ConfigureAwait(false);
            }
            catch
            {
                // Output stream closed by IDE client.
            }
            finally
            {
                writeLock.Release();
            }
        }

        void SendNotification(string method, string paramsJson)
        {
            var payload = $"{{\"jsonrpc\":\"2.0\",\"method\":\"{method}\",\"params\":{paramsJson}}}";
            _ = WriteRawFramedAsync(payload);
        }

        Action<PreviewFrameNotification> onFrame = frame =>
            SendNotification("preview/frame", JsonSerializer.Serialize(frame, PreviewJsonContext.Default.PreviewFrameNotification));
        Action<PreviewStatusNotification> onStatus = status =>
            SendNotification("preview/status", JsonSerializer.Serialize(status, PreviewJsonContext.Default.PreviewStatusNotification));
        Action<PreviewRevealSourceNotification> onReveal = reveal =>
            SendNotification("preview/revealSource", JsonSerializer.Serialize(reveal, PreviewJsonContext.Default.PreviewRevealSourceNotification));

        manager.FrameProduced += onFrame;
        manager.StatusChanged += onStatus;
        manager.SourceRevealed += onReveal;

        try
        {
            while (true)
            {
                var payload = await reader.ReadMessageAsync().ConfigureAwait(false);
                if (payload is null)
                {
                    break;
                }

                JsonDocument doc;
                try
                {
                    doc = JsonDocument.Parse(payload);
                }
                catch (JsonException ex)
                {
                    var err = JsonSerializer.Serialize($"Parse error: {ex.Message}", PreviewJsonContext.Default.String);
                    await WriteRawFramedAsync($"{{\"jsonrpc\":\"2.0\",\"id\":null,\"error\":{{\"code\":-32700,\"message\":{err}}}}}").ConfigureAwait(false);
                    continue;
                }

                using (doc)
                {
                    var root = doc.RootElement;
                    if (root.ValueKind != JsonValueKind.Object) continue;

                    var method = root.TryGetProperty("method", out var m) && m.ValueKind == JsonValueKind.String
                        ? m.GetString()
                        : null;
                    var hasId = root.TryGetProperty("id", out var idEl) &&
                                (idEl.ValueKind == JsonValueKind.Number || idEl.ValueKind == JsonValueKind.String);
                    var rawId = hasId ? idEl.GetRawText() : "null";
                    var hasParams = root.TryGetProperty("params", out var paramsEl) && paramsEl.ValueKind == JsonValueKind.Object;

                    try
                    {
                        if (method == "preview/initialize" || method == "initialize")
                        {
                            if (hasId)
                            {
                                var res = JsonSerializer.Serialize(InitResult, PreviewJsonContext.Default.PreviewInitializeResult);
                                await WriteRawFramedAsync($"{{\"jsonrpc\":\"2.0\",\"id\":{rawId},\"result\":{res}}}").ConfigureAwait(false);
                            }
                        }
                        else if (method == "shutdown")
                        {
                            shutdownRequested = true;
                            if (hasId)
                            {
                                await WriteRawFramedAsync($"{{\"jsonrpc\":\"2.0\",\"id\":{rawId},\"result\":null}}").ConfigureAwait(false);
                            }
                        }
                        else if (method == "exit")
                        {
                            return shutdownRequested ? 0 : 1;
                        }
                        else if (method == "preview/open" && hasParams)
                        {
                            var p = JsonSerializer.Deserialize(paramsEl.GetRawText(), PreviewJsonContext.Default.PreviewOpenParams);
                            if (p is not null)
                            {
                                var frame = await manager.OpenAsync(p).ConfigureAwait(false);
                                if (hasId)
                                {
                                    var res = JsonSerializer.Serialize(frame, PreviewJsonContext.Default.PreviewFrameNotification);
                                    await WriteRawFramedAsync($"{{\"jsonrpc\":\"2.0\",\"id\":{rawId},\"result\":{res}}}").ConfigureAwait(false);
                                }
                            }
                        }
                        else if (method == "preview/updateDocument" && hasParams)
                        {
                            var p = JsonSerializer.Deserialize(paramsEl.GetRawText(), PreviewJsonContext.Default.PreviewUpdateDocumentParams);
                            if (p is not null)
                            {
                                var frame = await manager.UpdateDocumentAsync(p).ConfigureAwait(false);
                                if (hasId)
                                {
                                    var res = frame is null
                                        ? "null"
                                        : JsonSerializer.Serialize(frame, PreviewJsonContext.Default.PreviewFrameNotification);
                                    await WriteRawFramedAsync($"{{\"jsonrpc\":\"2.0\",\"id\":{rawId},\"result\":{res}}}").ConfigureAwait(false);
                                }
                            }
                        }
                        else if (method == "preview/setOptions" && hasParams)
                        {
                            var p = JsonSerializer.Deserialize(paramsEl.GetRawText(), PreviewJsonContext.Default.PreviewSetOptionsParams);
                            if (p is not null)
                            {
                                var frame = await manager.SetOptionsAsync(p).ConfigureAwait(false);
                                if (hasId)
                                {
                                    var res = frame is null
                                        ? "null"
                                        : JsonSerializer.Serialize(frame, PreviewJsonContext.Default.PreviewFrameNotification);
                                    await WriteRawFramedAsync($"{{\"jsonrpc\":\"2.0\",\"id\":{rawId},\"result\":{res}}}").ConfigureAwait(false);
                                }
                            }
                        }
                        else if (method == "preview/pointerEvent" && hasParams)
                        {
                            var p = JsonSerializer.Deserialize(paramsEl.GetRawText(), PreviewJsonContext.Default.PreviewPointerEventParams);
                            if (p is not null)
                            {
                                var frame = await manager.PointerEventAsync(p).ConfigureAwait(false);
                                if (hasId)
                                {
                                    var res = JsonSerializer.Serialize(new PreviewAckResult(frame is not null), PreviewJsonContext.Default.PreviewAckResult);
                                    await WriteRawFramedAsync($"{{\"jsonrpc\":\"2.0\",\"id\":{rawId},\"result\":{res}}}").ConfigureAwait(false);
                                }
                            }
                        }
                        else if (method == "preview/keyEvent" && hasParams)
                        {
                            var p = JsonSerializer.Deserialize(paramsEl.GetRawText(), PreviewJsonContext.Default.PreviewKeyEventParams);
                            if (p is not null)
                            {
                                var frame = await manager.KeyEventAsync(p).ConfigureAwait(false);
                                if (hasId)
                                {
                                    var res = JsonSerializer.Serialize(new PreviewAckResult(frame is not null), PreviewJsonContext.Default.PreviewAckResult);
                                    await WriteRawFramedAsync($"{{\"jsonrpc\":\"2.0\",\"id\":{rawId},\"result\":{res}}}").ConfigureAwait(false);
                                }
                            }
                        }
                        else if (method == "preview/inspectAt" && hasParams)
                        {
                            var p = JsonSerializer.Deserialize(paramsEl.GetRawText(), PreviewJsonContext.Default.PreviewInspectAtParams);
                            if (p is not null)
                            {
                                var inspect = await manager.InspectAtAsync(p).ConfigureAwait(false);
                                if (hasId)
                                {
                                    var res = JsonSerializer.Serialize(inspect, PreviewJsonContext.Default.PreviewInspectResult);
                                    await WriteRawFramedAsync($"{{\"jsonrpc\":\"2.0\",\"id\":{rawId},\"result\":{res}}}").ConfigureAwait(false);
                                }
                            }
                        }
                        else if (method == "preview/highlightSource" && hasParams)
                        {
                            var p = JsonSerializer.Deserialize(paramsEl.GetRawText(), PreviewJsonContext.Default.PreviewHighlightSourceParams);
                            if (p is not null)
                            {
                                var frame = await manager.HighlightSourceAsync(p).ConfigureAwait(false);
                                if (hasId)
                                {
                                    var res = JsonSerializer.Serialize(new PreviewAckResult(frame is not null), PreviewJsonContext.Default.PreviewAckResult);
                                    await WriteRawFramedAsync($"{{\"jsonrpc\":\"2.0\",\"id\":{rawId},\"result\":{res}}}").ConfigureAwait(false);
                                }
                            }
                        }
                        else if (method == "preview/rebuild" && hasParams)
                        {
                            var p = JsonSerializer.Deserialize(paramsEl.GetRawText(), PreviewJsonContext.Default.PreviewRebuildParams);
                            if (p is not null)
                            {
                                var frame = await manager.RebuildAsync(p).ConfigureAwait(false);
                                if (hasId)
                                {
                                    var res = frame is null
                                        ? "null"
                                        : JsonSerializer.Serialize(frame, PreviewJsonContext.Default.PreviewFrameNotification);
                                    await WriteRawFramedAsync($"{{\"jsonrpc\":\"2.0\",\"id\":{rawId},\"result\":{res}}}").ConfigureAwait(false);
                                }
                            }
                        }
                        else if (method == "preview/close" && hasParams)
                        {
                            var p = JsonSerializer.Deserialize(paramsEl.GetRawText(), PreviewJsonContext.Default.PreviewCloseParams);
                            if (p is not null)
                            {
                                var closed = await manager.CloseAsync(p.SessionId).ConfigureAwait(false);
                                if (hasId)
                                {
                                    var res = JsonSerializer.Serialize(new PreviewAckResult(closed), PreviewJsonContext.Default.PreviewAckResult);
                                    await WriteRawFramedAsync($"{{\"jsonrpc\":\"2.0\",\"id\":{rawId},\"result\":{res}}}").ConfigureAwait(false);
                                }
                            }
                        }
                        else if (hasId)
                        {
                            var err = JsonSerializer.Serialize($"Method not found: {method}", PreviewJsonContext.Default.String);
                            await WriteRawFramedAsync($"{{\"jsonrpc\":\"2.0\",\"id\":{rawId},\"error\":{{\"code\":-32601,\"message\":{err}}}}}").ConfigureAwait(false);
                        }
                    }
                    catch (Exception ex)
                    {
                        if (hasId)
                        {
                            var err = JsonSerializer.Serialize(ex.Message, PreviewJsonContext.Default.String);
                            await WriteRawFramedAsync($"{{\"jsonrpc\":\"2.0\",\"id\":{rawId},\"error\":{{\"code\":-32603,\"message\":{err}}}}}").ConfigureAwait(false);
                        }
                    }
                }
            }

            return shutdownRequested ? 0 : 0;
        }
        finally
        {
            manager.FrameProduced -= onFrame;
            manager.StatusChanged -= onStatus;
            manager.SourceRevealed -= onReveal;
            writeLock.Dispose();
            if (ownsManager)
            {
                manager.Dispose();
            }
        }
    }

    private sealed class FramedStreamReader
    {
        private readonly Stream _stream;
        private readonly byte[] _buf = new byte[8192];
        private readonly List<byte> _headerBytes = new(128);
        private int _pos;
        private int _len;

        public FramedStreamReader(Stream stream) => _stream = stream;

        private async ValueTask<int> ReadByteBufferedAsync()
        {
            if (_pos >= _len)
            {
                _len = await _stream.ReadAsync(_buf).ConfigureAwait(false);
                _pos = 0;
                if (_len == 0) return -1;
            }
            return _buf[_pos++];
        }

        private async ValueTask<bool> ReadExactAsync(byte[] destination)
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
                    var n = await _stream.ReadAsync(destination.AsMemory(offset, remaining)).ConfigureAwait(false);
                    if (n == 0) return false;
                    offset += n;
                    remaining -= n;
                }
                else
                {
                    _len = await _stream.ReadAsync(_buf).ConfigureAwait(false);
                    _pos = 0;
                    if (_len == 0) return false;
                }
            }
            return true;
        }

        public async Task<string?> ReadMessageAsync()
        {
            _headerBytes.Clear();
            var crlfState = 0;

            while (true)
            {
                var b = await ReadByteBufferedAsync().ConfigureAwait(false);
                if (b < 0) return null;
                _headerBytes.Add((byte)b);
                if (_headerBytes.Count > MaxHeaderBytes) return null;

                crlfState = (crlfState, (byte)b) switch
                {
                    (0, (byte)'\r') => 1,
                    (1, (byte)'\n') => 2,
                    (2, (byte)'\r') => 3,
                    (3, (byte)'\n') => 4,
                    (_, (byte)'\r') => 1,
                    _ => 0
                };

                if (crlfState == 4) break;
            }

            var rawHeader = _headerBytes.ToArray();
            var headerStart = 0;
            // Strip optional UTF-8 BOM (EF BB BF) emitted by .NET Framework / Visual Studio / PowerShell pipe hosts.
            while (headerStart + 3 <= rawHeader.Length &&
                   rawHeader[headerStart] == 0xEF &&
                   rawHeader[headerStart + 1] == 0xBB &&
                   rawHeader[headerStart + 2] == 0xBF)
            {
                headerStart += 3;
            }

            var headerText = Encoding.ASCII.GetString(rawHeader, headerStart, rawHeader.Length - headerStart);
            var contentLength = -1;
            var lines = headerText.Split(["\r\n"], StringSplitOptions.RemoveEmptyEntries);
            for (var i = 0; i < lines.Length; i++)
            {
                var line = lines[i].Trim();
                const string prefix = "Content-Length:";
                if (line.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                {
                    var raw = line[prefix.Length..].Trim();
                    if (int.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed))
                    {
                        contentLength = parsed;
                    }
                }
            }

            if (contentLength < 0 || contentLength > MaxMessageBytes) return null;

            var body = new byte[contentLength];
            if (!await ReadExactAsync(body).ConfigureAwait(false)) return null;
            return Encoding.UTF8.GetString(body);
        }
    }
}
