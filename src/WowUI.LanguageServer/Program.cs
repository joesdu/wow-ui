using System.Globalization;
using System.Text;
using System.Text.Json;

namespace WowUI.LanguageServer;

/// <summary>
/// Native AOT JSON-RPC 2.0 stdio transport host for <see cref="WowUiLanguageService"/>.
/// Shared by VS Code (<c>tooling/vscode-wowui</c>) and Visual Studio (<c>tooling/vs-wowui</c>).
/// </summary>
public static class Program
{
    private const int MaxMessageBytes = 64 * 1024 * 1024;
    private const int MaxHeaderBytes = 64 * 1024;

    private static readonly LspInitializeResult InitializeCapabilities = new(
        new LspServerCapabilities(
            TextDocumentSync: 2, // Incremental
            HoverProvider: true,
            DefinitionProvider: true,
            ReferencesProvider: true,
            DocumentSymbolProvider: true,
            CodeActionProvider: true,
            DocumentFormattingProvider: true,
            DocumentRangeFormattingProvider: true,
            DocumentOnTypeFormattingProvider: new LspDocumentOnTypeFormattingOptions(";", ["}", "\n"]),
            DocumentHighlightProvider: true,
            FoldingRangeProvider: true,
            RenameProvider: new LspRenameOptions(PrepareProvider: true),
            CompletionProvider: new LspCompletionOptions([".", "<", "@", ":", "{", " ", "\"", "/", "="]),
            SignatureHelpProvider: new LspSignatureHelpOptions(["(", ","]),
            SemanticTokensProvider: new LspSemanticTokensOptions(
                new LspSemanticTokensLegend(WowUiSemanticTokensProvider.TokenTypesArray, WowUiSemanticTokensProvider.TokenModifiersArray),
                Full: true)),
        new LspServerInfo("wowui-lsp", "0.4.0"));

    /// <summary>Entry point running the stdio JSON-RPC 2.0 LSP server.</summary>
    public static async Task<int> Main(string[] args)
    {
        using var stdin = Console.OpenStandardInput();
        using var stdout = Console.OpenStandardOutput();
        return await RunAsync(stdin, stdout);
    }

    /// <summary>
    /// Runs the LSP JSON-RPC 2.0 loop over arbitrary <paramref name="input"/> and <paramref name="output"/> streams
    /// (enabling deterministic in-process stdio protocol tests alongside standalone executable runs).
    /// </summary>
    public static async Task<int> RunAsync(Stream input, Stream output, WowUiLanguageService? service = null)
    {
        ArgumentNullException.ThrowIfNull(input);
        ArgumentNullException.ThrowIfNull(output);

        service ??= new WowUiLanguageService();
        var reader = new FramedStreamReader(input);
        var shutdownRequested = false;

        while (true)
        {
            var payload = await reader.ReadMessageAsync();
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
                var errMsg = JsonSerializer.Serialize($"Parse error: {ex.Message}", LspJsonContext.Default.String);
                await WriteErrorAsync(output, "null", -32700, errMsg);
                continue;
            }

            using (doc)
            {
                var root = doc.RootElement;
                if (root.ValueKind != JsonValueKind.Object)
                {
                    var errMsg = JsonSerializer.Serialize("Invalid Request: expected JSON object.", LspJsonContext.Default.String);
                    await WriteErrorAsync(output, "null", -32600, errMsg);
                    continue;
                }

                var method = root.TryGetProperty("method", out var m) && m.ValueKind == JsonValueKind.String
                    ? m.GetString()
                    : null;
                var hasId = root.TryGetProperty("id", out var idEl) &&
                            (idEl.ValueKind == JsonValueKind.Number || idEl.ValueKind == JsonValueKind.String);

                try
                {
                    if (method == "initialize" && hasId)
                    {
                        if (root.TryGetProperty("params", out var initParams) && initParams.ValueKind == JsonValueKind.Object)
                        {
                            InitializeWorkspaceFromParams(service, initParams);
                        }
                        var resultJson = JsonSerializer.Serialize(InitializeCapabilities, LspJsonContext.Default.LspInitializeResult);
                        await WriteResponseAsync(output, idEl.GetRawText(), resultJson);
                    }
                    else if (method == "initialized")
                    {
                        // Client acknowledgment notification; no response required.
                    }
                    else if (method == "shutdown" && hasId)
                    {
                        shutdownRequested = true;
                        await WriteResponseAsync(output, idEl.GetRawText(), "null");
                    }
                    else if (method == "exit")
                    {
                        return shutdownRequested ? 0 : 1;
                    }
                    else if (method == "textDocument/didOpen")
                    {
                        var td = root.GetProperty("params").GetProperty("textDocument");
                        var uri = td.GetProperty("uri").GetString() ?? string.Empty;
                        var text = td.GetProperty("text").GetString() ?? string.Empty;
                        var version = td.TryGetProperty("version", out var vEl) && vEl.ValueKind == JsonValueKind.Number
                            ? vEl.GetInt32()
                            : 0;
                        var diags = service.OpenDocument(uri, text, version);
                        await PublishDocumentNotificationsAsync(output, service, uri, version, diags);
                    }
                    else if (method == "textDocument/didChange")
                    {
                        var p = root.GetProperty("params");
                        var td = p.GetProperty("textDocument");
                        var uri = td.GetProperty("uri").GetString() ?? string.Empty;
                        int? version = td.TryGetProperty("version", out var vEl) && vEl.ValueKind == JsonValueKind.Number
                            ? vEl.GetInt32()
                            : null;
                        var changesEl = p.GetProperty("contentChanges");
                        var count = changesEl.GetArrayLength();
                        if (count > 0)
                        {
                            var changes = new List<LspTextDocumentContentChangeEvent>(count);
                            for (var i = 0; i < count; i++)
                            {
                                var ch = changesEl[i];
                                var text = ch.GetProperty("text").GetString() ?? string.Empty;
                                LspRange? range = null;
                                if (ch.TryGetProperty("range", out var rEl) && rEl.ValueKind == JsonValueKind.Object)
                                {
                                    range = ReadRange(rEl);
                                }
                                changes.Add(new LspTextDocumentContentChangeEvent(range, text));
                            }

                            var diags = service.ApplyIncrementalChanges(uri, changes, version);
                            await PublishDocumentNotificationsAsync(output, service, uri, version, diags);
                        }
                    }
                    else if (method == "textDocument/didClose")
                    {
                        var uri = root.GetProperty("params").GetProperty("textDocument").GetProperty("uri").GetString() ?? string.Empty;
                        service.CloseDocument(uri);
                        var isCs = IsCSharpUri(uri);
                        var isStyle = IsStyleUri(uri);
                        var isSvg = IsSvgUri(uri);
                        if (!isCs)
                        {
                            await PublishDiagnosticsAsync(output, uri, version: null, []);
                        }
                        if (!isCs && !isStyle && !isSvg)
                        {
                            var projectedUri = uri.EndsWith(".g.cs", StringComparison.OrdinalIgnoreCase) ? uri : uri + ".g.cs";
                            await PublishProjectedDocumentChangedAsync(
                                output,
                                new ProjectedDocumentResult(uri, projectedUri, Version: 0, Code: null, Mappings: []));
                        }
                        var affected = service.RefreshAffectedOpenDocuments(uri);
                        await PublishUpdatesAsync(output, affected);
                    }
                    else if (method == "textDocument/didSave")
                    {
                        var p = root.GetProperty("params");
                        var uri = p.GetProperty("textDocument").GetProperty("uri").GetString() ?? string.Empty;
                        if (p.TryGetProperty("text", out var tEl) && tEl.ValueKind == JsonValueKind.String)
                        {
                            var diags = service.UpdateDocument(uri, tEl.GetString() ?? string.Empty);
                            await PublishDocumentNotificationsAsync(output, service, uri, version: null, diags);
                        }
                        else if (!string.IsNullOrEmpty(uri))
                        {
                            var updates = service.HandleWatchedFilesChanged([new LspFileEvent(uri, 2)]);
                            await PublishUpdatesAsync(output, updates);
                        }
                    }
                    else if (method == "workspace/didChangeWatchedFiles")
                    {
                        var p = root.GetProperty("params");
                        if (p.TryGetProperty("changes", out var changesEl) && changesEl.ValueKind == JsonValueKind.Array)
                        {
                            var len = changesEl.GetArrayLength();
                            var events = new List<LspFileEvent>(len);
                            for (var i = 0; i < len; i++)
                            {
                                var item = changesEl[i];
                                if (item.ValueKind != JsonValueKind.Object) continue;
                                var evUri = item.TryGetProperty("uri", out var uEl) && uEl.ValueKind == JsonValueKind.String
                                    ? uEl.GetString() ?? string.Empty
                                    : string.Empty;
                                var evType = item.TryGetProperty("type", out var tEl) && tEl.ValueKind == JsonValueKind.Number
                                    ? tEl.GetInt32()
                                    : 2;
                                if (!string.IsNullOrEmpty(evUri))
                                {
                                    events.Add(new LspFileEvent(evUri, evType));
                                }
                            }

                            var updates = service.HandleWatchedFilesChanged(events);
                            await PublishUpdatesAsync(output, updates);
                        }
                    }
                    else if (method == "textDocument/completion" && hasId)
                    {
                        var p = root.GetProperty("params");
                        var uri = p.GetProperty("textDocument").GetProperty("uri").GetString() ?? string.Empty;
                        var pos = ReadPosition(p.GetProperty("position"));
                        var items = service.GetCompletions(uri, pos);
                        var json = JsonSerializer.Serialize(items, LspJsonContext.Default.IReadOnlyListLspCompletionItem);
                        await WriteResponseAsync(output, idEl.GetRawText(), json);
                    }
                    else if (method == "textDocument/hover" && hasId)
                    {
                        var p = root.GetProperty("params");
                        var uri = p.GetProperty("textDocument").GetProperty("uri").GetString() ?? string.Empty;
                        var pos = ReadPosition(p.GetProperty("position"));
                        var hover = service.GetHover(uri, pos);
                        var json = hover is null
                            ? "null"
                            : JsonSerializer.Serialize(
                                new LspHoverWire(new LspMarkupContent("markdown", hover.Contents), hover.Range),
                                LspJsonContext.Default.LspHoverWire);
                        await WriteResponseAsync(output, idEl.GetRawText(), json);
                    }
                    else if (method == "textDocument/definition" && hasId)
                    {
                        var p = root.GetProperty("params");
                        var uri = p.GetProperty("textDocument").GetProperty("uri").GetString() ?? string.Empty;
                        var pos = ReadPosition(p.GetProperty("position"));
                        var location = service.GetDefinition(uri, pos);
                        var json = location is null
                            ? "null"
                            : JsonSerializer.Serialize(location, LspJsonContext.Default.LspLocation);
                        await WriteResponseAsync(output, idEl.GetRawText(), json);
                    }
                    else if (method == "textDocument/references" && hasId)
                    {
                        var p = root.GetProperty("params");
                        var uri = p.GetProperty("textDocument").GetProperty("uri").GetString() ?? string.Empty;
                        var pos = ReadPosition(p.GetProperty("position"));
                        var includeDecl = true;
                        if (p.TryGetProperty("context", out var ctxEl) &&
                            ctxEl.ValueKind == JsonValueKind.Object &&
                            ctxEl.TryGetProperty("includeDeclaration", out var incEl) &&
                            (incEl.ValueKind == JsonValueKind.True || incEl.ValueKind == JsonValueKind.False))
                        {
                            includeDecl = incEl.GetBoolean();
                        }
                        var locations = service.GetReferences(uri, pos, includeDecl);
                        var json = JsonSerializer.Serialize(locations, LspJsonContext.Default.IReadOnlyListLspLocation);
                        await WriteResponseAsync(output, idEl.GetRawText(), json);
                    }
                    else if (method == "textDocument/documentSymbol" && hasId)
                    {
                        var p = root.GetProperty("params");
                        var uri = p.GetProperty("textDocument").GetProperty("uri").GetString() ?? string.Empty;
                        var symbols = service.GetDocumentSymbols(uri);
                        var json = JsonSerializer.Serialize(symbols, LspJsonContext.Default.IReadOnlyListLspDocumentSymbol);
                        await WriteResponseAsync(output, idEl.GetRawText(), json);
                    }
                    else if (method == "textDocument/semanticTokens/full" && hasId)
                    {
                        var p = root.GetProperty("params");
                        var uri = p.GetProperty("textDocument").GetProperty("uri").GetString() ?? string.Empty;
                        var semantic = service.GetSemanticTokens(uri);
                        var json = JsonSerializer.Serialize(semantic, LspJsonContext.Default.LspSemanticTokensResult);
                        await WriteResponseAsync(output, idEl.GetRawText(), json);
                    }
                    else if (method == "textDocument/codeAction" && hasId)
                    {
                        var p = root.GetProperty("params");
                        var uri = p.GetProperty("textDocument").GetProperty("uri").GetString() ?? string.Empty;
                        var range = ReadRange(p.GetProperty("range"));
                        var actions = service.GetCodeActions(uri, range);
                        var json = JsonSerializer.Serialize(actions, LspJsonContext.Default.IReadOnlyListLspCodeAction);
                        await WriteResponseAsync(output, idEl.GetRawText(), json);
                    }
                    else if (method == "textDocument/signatureHelp" && hasId)
                    {
                        var p = root.GetProperty("params");
                        var uri = p.GetProperty("textDocument").GetProperty("uri").GetString() ?? string.Empty;
                        var pos = ReadPosition(p.GetProperty("position"));
                        var sigHelp = service.GetSignatureHelp(uri, pos);
                        var json = sigHelp is null
                            ? "null"
                            : JsonSerializer.Serialize(sigHelp, LspJsonContext.Default.LspSignatureHelp);
                        await WriteResponseAsync(output, idEl.GetRawText(), json);
                    }
                    else if (method == "textDocument/formatting" && hasId)
                    {
                        var p = root.GetProperty("params");
                        var uri = p.GetProperty("textDocument").GetProperty("uri").GetString() ?? string.Empty;
                        var opts = ReadFormattingOptions(p);
                        var edits = service.FormatDocument(uri, opts);
                        var json = JsonSerializer.Serialize(edits, LspJsonContext.Default.IReadOnlyListLspTextEdit);
                        await WriteResponseAsync(output, idEl.GetRawText(), json);
                    }
                    else if (method == "textDocument/rangeFormatting" && hasId)
                    {
                        var p = root.GetProperty("params");
                        var uri = p.GetProperty("textDocument").GetProperty("uri").GetString() ?? string.Empty;
                        var range = ReadRange(p.GetProperty("range"));
                        var opts = ReadFormattingOptions(p);
                        var edits = service.FormatRange(uri, range, opts);
                        var json = JsonSerializer.Serialize(edits, LspJsonContext.Default.IReadOnlyListLspTextEdit);
                        await WriteResponseAsync(output, idEl.GetRawText(), json);
                    }
                    else if (method == "textDocument/onTypeFormatting" && hasId)
                    {
                        var p = root.GetProperty("params");
                        var uri = p.GetProperty("textDocument").GetProperty("uri").GetString() ?? string.Empty;
                        var pos = ReadPosition(p.GetProperty("position"));
                        var ch = p.TryGetProperty("ch", out var chEl) && chEl.ValueKind == JsonValueKind.String
                            ? chEl.GetString() ?? string.Empty
                            : string.Empty;
                        var opts = ReadFormattingOptions(p);
                        var edits = service.FormatOnType(uri, pos, ch, opts);
                        var json = JsonSerializer.Serialize(edits, LspJsonContext.Default.IReadOnlyListLspTextEdit);
                        await WriteResponseAsync(output, idEl.GetRawText(), json);
                    }
                    else if (method == "textDocument/documentHighlight" && hasId)
                    {
                        var p = root.GetProperty("params");
                        var uri = p.GetProperty("textDocument").GetProperty("uri").GetString() ?? string.Empty;
                        var pos = ReadPosition(p.GetProperty("position"));
                        var highlights = service.GetDocumentHighlights(uri, pos);
                        var json = JsonSerializer.Serialize(highlights, LspJsonContext.Default.IReadOnlyListLspDocumentHighlight);
                        await WriteResponseAsync(output, idEl.GetRawText(), json);
                    }
                    else if (method == "textDocument/foldingRange" && hasId)
                    {
                        var p = root.GetProperty("params");
                        var uri = p.GetProperty("textDocument").GetProperty("uri").GetString() ?? string.Empty;
                        var folds = service.GetFoldingRanges(uri);
                        var json = JsonSerializer.Serialize(folds, LspJsonContext.Default.IReadOnlyListLspFoldingRange);
                        await WriteResponseAsync(output, idEl.GetRawText(), json);
                    }
                    else if (method == "textDocument/prepareRename" && hasId)
                    {
                        var p = root.GetProperty("params");
                        var uri = p.GetProperty("textDocument").GetProperty("uri").GetString() ?? string.Empty;
                        var pos = ReadPosition(p.GetProperty("position"));
                        var prep = service.PrepareRename(uri, pos);
                        var json = prep is null
                            ? "null"
                            : JsonSerializer.Serialize(prep, LspJsonContext.Default.LspPrepareRenameResult);
                        await WriteResponseAsync(output, idEl.GetRawText(), json);
                    }
                    else if (method == "textDocument/rename" && hasId)
                    {
                        var p = root.GetProperty("params");
                        var uri = p.GetProperty("textDocument").GetProperty("uri").GetString() ?? string.Empty;
                        var pos = ReadPosition(p.GetProperty("position"));
                        var newName = p.GetProperty("newName").GetString() ?? string.Empty;
                        var edit = service.Rename(uri, pos, newName);
                        var json = edit is null
                            ? "null"
                            : JsonSerializer.Serialize(edit, LspJsonContext.Default.LspWorkspaceEdit);
                        await WriteResponseAsync(output, idEl.GetRawText(), json);
                    }
                    else if (method == "wowui/projectedDocument" && hasId)
                    {
                        var p = root.GetProperty("params");
                        var uri = p.GetProperty("textDocument").GetProperty("uri").GetString() ?? string.Empty;
                        var projected = service.GetProjectedDocument(uri);
                        var json = projected is null
                            ? "null"
                            : JsonSerializer.Serialize(projected.ToResult(), LspJsonContext.Default.ProjectedDocumentResult);
                        await WriteResponseAsync(output, idEl.GetRawText(), json);
                    }
                    else if (method == "wowui/mapPosition" && hasId)
                    {
                        var p = root.GetProperty("params");
                        string uri;
                        if (p.TryGetProperty("uri", out var directUri) && directUri.ValueKind == JsonValueKind.String)
                        {
                            uri = directUri.GetString() ?? string.Empty;
                        }
                        else
                        {
                            uri = p.GetProperty("textDocument").GetProperty("uri").GetString() ?? string.Empty;
                        }
                        var pos = ReadPosition(p.GetProperty("position"));
                        var direction = p.TryGetProperty("direction", out var dirEl) && dirEl.ValueKind == JsonValueKind.String
                            ? dirEl.GetString() ?? "toProjected"
                            : "toProjected";
                        var mapped = service.MapPosition(uri, pos, direction);
                        var json = mapped is null
                            ? "null"
                            : JsonSerializer.Serialize(mapped, LspJsonContext.Default.LspPositionMapResult);
                        await WriteResponseAsync(output, idEl.GetRawText(), json);
                    }
                    else if (hasId)
                    {
                        var errMsg = JsonSerializer.Serialize($"Method not found: {method}", LspJsonContext.Default.String);
                        await WriteErrorAsync(output, idEl.GetRawText(), -32601, errMsg);
                    }
                }
                catch (Exception ex) when (ex is KeyNotFoundException or InvalidOperationException or FormatException or ArgumentException)
                {
                    if (hasId)
                    {
                        var errMsg = JsonSerializer.Serialize($"Invalid params: {ex.Message}", LspJsonContext.Default.String);
                        await WriteErrorAsync(output, idEl.GetRawText(), -32602, errMsg);
                    }
                }
                catch (Exception ex)
                {
                    if (hasId)
                    {
                        var errMsg = JsonSerializer.Serialize($"Internal error: {ex.Message}", LspJsonContext.Default.String);
                        await WriteErrorAsync(output, idEl.GetRawText(), -32603, errMsg);
                    }
                }
            }
        }

        return 0;
    }

    private static async Task PublishDocumentNotificationsAsync(
        Stream stdout,
        WowUiLanguageService service,
        string uri,
        int? version,
        IReadOnlyList<LspDiagnostic> diagnostics)
    {
        var isCs = IsCSharpUri(uri);
        var isStyle = IsStyleUri(uri);
        var isSvg = IsSvgUri(uri);

        if (!isCs && !isStyle && !isSvg)
        {
            await PublishDiagnosticsAsync(stdout, uri, version, diagnostics);
            var projected = service.GetProjectedDocument(uri);
            if (projected is not null)
            {
                await PublishProjectedDocumentChangedAsync(stdout, projected.ToResult());
            }
        }
        else if (isStyle && service.IsManagedExternalStyleUri(uri))
        {
            await PublishDiagnosticsAsync(stdout, uri, version, diagnostics);
        }
        else if (isSvg)
        {
            await PublishDiagnosticsAsync(stdout, uri, version, diagnostics);
        }

        var affected = service.RefreshAffectedOpenDocuments(uri);
        await PublishUpdatesAsync(stdout, affected);
    }

    private static async Task PublishUpdatesAsync(Stream stdout, IReadOnlyList<LspDocumentUpdate> updates)
    {
        for (var i = 0; i < updates.Count; i++)
        {
            var u = updates[i];
            if (u.Diagnostics is not null)
            {
                await PublishDiagnosticsAsync(stdout, u.Uri, u.Version, u.Diagnostics);
            }
            if (u.ProjectedDocument is not null)
            {
                await PublishProjectedDocumentChangedAsync(stdout, u.ProjectedDocument);
            }
        }
    }

    private static bool IsCSharpUri(string uri)
    {
        var path = WorkspaceSymbolIndex.TryToLocalPath(uri) ?? uri;
        return WorkspaceSymbolIndex.IsCSharpPath(path);
    }

    private static bool IsStyleUri(string uri)
    {
        var path = WorkspaceSymbolIndex.TryToLocalPath(uri) ?? uri;
        return WorkspaceSymbolIndex.IsStylePath(path);
    }

    private static bool IsSvgUri(string uri)
    {
        var path = WorkspaceSymbolIndex.TryToLocalPath(uri) ?? uri;
        return WorkspaceSymbolIndex.IsSvgPath(path);
    }

    private static void InitializeWorkspaceFromParams(WowUiLanguageService service, JsonElement initParams)
    {
        var scannedRoots = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        void ScanUnique(string? uriOrPath)
        {
            var local = WorkspaceSymbolIndex.TryToLocalPath(uriOrPath);
            if (string.IsNullOrEmpty(local)) return;
            var normalized = local.Replace('\\', '/').TrimEnd('/');
            if (scannedRoots.Add(normalized))
            {
                service.InitializeWorkspace(uriOrPath);
            }
        }

        if (initParams.TryGetProperty("workspaceFolders", out var folders) &&
            folders.ValueKind == JsonValueKind.Array &&
            folders.GetArrayLength() > 0)
        {
            for (var i = 0; i < folders.GetArrayLength(); i++)
            {
                if (folders[i].ValueKind == JsonValueKind.Object &&
                    folders[i].TryGetProperty("uri", out var fUri) &&
                    fUri.ValueKind == JsonValueKind.String)
                {
                    ScanUnique(fUri.GetString());
                }
            }
            return;
        }

        if (initParams.TryGetProperty("rootUri", out var rootUri) && rootUri.ValueKind == JsonValueKind.String)
        {
            ScanUnique(rootUri.GetString());
        }
        else if (initParams.TryGetProperty("rootPath", out var rootPath) && rootPath.ValueKind == JsonValueKind.String)
        {
            ScanUnique(rootPath.GetString());
        }
    }

    private static LspPosition ReadPosition(JsonElement posEl)
        => new(posEl.GetProperty("line").GetInt32(), posEl.GetProperty("character").GetInt32());

    private static LspRange ReadRange(JsonElement rangeEl)
        => new(ReadPosition(rangeEl.GetProperty("start")), ReadPosition(rangeEl.GetProperty("end")));

    private static LspFormattingOptions ReadFormattingOptions(JsonElement paramsEl)
    {
        var tabSize = 4;
        var insertSpaces = true;
        if (paramsEl.TryGetProperty("options", out var optEl) && optEl.ValueKind == JsonValueKind.Object)
        {
            if (optEl.TryGetProperty("tabSize", out var tsEl) && tsEl.ValueKind == JsonValueKind.Number)
            {
                tabSize = tsEl.GetInt32();
            }
            if (optEl.TryGetProperty("insertSpaces", out var isEl) && (isEl.ValueKind == JsonValueKind.True || isEl.ValueKind == JsonValueKind.False))
            {
                insertSpaces = isEl.GetBoolean();
            }
        }
        return new LspFormattingOptions(tabSize, insertSpaces);
    }

    private static async Task PublishDiagnosticsAsync(
        Stream stdout,
        string uri,
        int? version,
        IReadOnlyList<LspDiagnostic> diagnostics)
    {
        var payload = new LspPublishDiagnosticsParams(uri, version, diagnostics);
        var paramsJson = JsonSerializer.Serialize(payload, LspJsonContext.Default.LspPublishDiagnosticsParams);
        var msg = $"{{\"jsonrpc\":\"2.0\",\"method\":\"textDocument/publishDiagnostics\",\"params\":{paramsJson}}}";
        await WriteMessageAsync(stdout, msg);
    }

    private static async Task PublishProjectedDocumentChangedAsync(
        Stream stdout,
        ProjectedDocumentResult projected)
    {
        var paramsJson = JsonSerializer.Serialize(projected, LspJsonContext.Default.ProjectedDocumentResult);
        var msg = $"{{\"jsonrpc\":\"2.0\",\"method\":\"wowui/projectedDocumentChanged\",\"params\":{paramsJson}}}";
        await WriteMessageAsync(stdout, msg);
    }

    private static async Task WriteResponseAsync(Stream stdout, string rawId, string resultJson)
    {
        var msg = $"{{\"jsonrpc\":\"2.0\",\"id\":{rawId},\"result\":{resultJson}}}";
        await WriteMessageAsync(stdout, msg);
    }

    private static async Task WriteErrorAsync(Stream stdout, string rawId, int code, string encodedMessageJson)
    {
        var msg = $"{{\"jsonrpc\":\"2.0\",\"id\":{rawId},\"error\":{{\"code\":{code},\"message\":{encodedMessageJson}}}}}";
        await WriteMessageAsync(stdout, msg);
    }

    private static async Task WriteMessageAsync(Stream stdout, string json)
    {
        var body = Encoding.UTF8.GetBytes(json);
        var header = Encoding.ASCII.GetBytes($"Content-Length: {body.Length}\r\n\r\n");
        await stdout.WriteAsync(header);
        await stdout.WriteAsync(body);
        await stdout.FlushAsync();
    }

    private sealed class FramedStreamReader
    {
        private readonly Stream _stream;
        private readonly byte[] _buf = new byte[8192];
        private readonly List<byte> _headerBuf = new(128);
        private int _pos;
        private int _len;

        public FramedStreamReader(Stream stream) => _stream = stream;

        private async ValueTask<int> ReadByteBufferedAsync()
        {
            if (_pos >= _len)
            {
                _len = await _stream.ReadAsync(_buf);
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
                    var n = await _stream.ReadAsync(destination.AsMemory(offset, remaining));
                    if (n == 0) return false;
                    offset += n;
                    remaining -= n;
                }
                else
                {
                    _len = await _stream.ReadAsync(_buf);
                    _pos = 0;
                    if (_len == 0) return false;
                }
            }
            return true;
        }

        public async Task<string?> ReadMessageAsync()
        {
            _headerBuf.Clear();
            while (true)
            {
                var b = await ReadByteBufferedAsync();
                if (b < 0) return null;
                _headerBuf.Add((byte)b);
                var len = _headerBuf.Count;
                if (len > MaxHeaderBytes) return null;
                if (len >= 4 &&
                    _headerBuf[len - 4] == '\r' &&
                    _headerBuf[len - 3] == '\n' &&
                    _headerBuf[len - 2] == '\r' &&
                    _headerBuf[len - 1] == '\n')
                {
                    break;
                }
            }

            var headerStart = 0;
            // Strip optional UTF-8 BOM (EF BB BF) emitted by some .NET Framework / PowerShell pipe hosts.
            while (headerStart + 3 <= _headerBuf.Count &&
                   _headerBuf[headerStart] == 0xEF &&
                   _headerBuf[headerStart + 1] == 0xBB &&
                   _headerBuf[headerStart + 2] == 0xBF)
            {
                headerStart += 3;
            }

            var headerBytes = _headerBuf.ToArray();
            var headerText = Encoding.ASCII.GetString(headerBytes, headerStart, headerBytes.Length - headerStart);
            var contentLength = 0;
            foreach (var rawLine in headerText.Split("\r\n", StringSplitOptions.RemoveEmptyEntries))
            {
                var line = rawLine.Trim();
                if (line.StartsWith("Content-Length:", StringComparison.OrdinalIgnoreCase))
                {
                    if (int.TryParse(
                        line.AsSpan("Content-Length:".Length).Trim(),
                        NumberStyles.Integer,
                        CultureInfo.InvariantCulture,
                        out var parsedLength))
                    {
                        contentLength = parsedLength;
                    }
                }
            }

            if (contentLength <= 0 || contentLength > MaxMessageBytes) return null;
            var body = new byte[contentLength];
            if (!await ReadExactAsync(body)) return null;
            return Encoding.UTF8.GetString(body);
        }
    }
}
