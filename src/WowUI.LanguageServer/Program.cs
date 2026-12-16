using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using WowUI.Compiler.Core;

namespace WowUI.LanguageServer;

public sealed record LspPosition(int Line, int Character);
public sealed record LspRange(LspPosition Start, LspPosition End);
public sealed record LspDiagnostic(LspRange Range, int Severity, string Code, string Source, string Message);
public sealed record LspCompletionItem(string Label, int Kind, string Detail, string? InsertText = null);
public sealed record LspHover(string Contents);

/// <summary>
/// Shared LSP intelligence engine powering BOTH VS Code (tooling/vscode-wowui) and Visual Studio (tooling/vs-wowui).
/// 100% Native AOT compatible using System.Text.Json source generation.
/// </summary>
public sealed class WowUiLanguageService
{
    private readonly Dictionary<string, string> _documents = new(StringComparer.Ordinal);

    private static readonly LspCompletionItem[] DirectiveCompletions =
    [
        new("@namespace", 14, "Declare C# namespace for this .wowui component", "@namespace "),
        new("@using", 14, "Import a C# namespace", "@using "),
        new("@import", 14, "Import a component namespace or alias (@import Button = MyApp.AppButton)", "@import "),
        new("@param", 14, "Declare a strongly-typed component parameter", "@param "),
        new("@if", 14, "Conditional rendering slot", "@if (condition) {\n  \n}"),
        new("@else", 14, "Fallback conditional branch", "@else {\n  \n}"),
        new("@for", 14, "Keyed list rendering slot", "@for (var item in items; key: item.Id) {\n  \n}"),
        new("@switch", 14, "Multi-branch switch rendering slot", "@switch (expr) {\n  @case value:\n    \n  @default:\n    \n}"),
        new("@case", 14, "Switch case arm", "@case value:\n  "),
        new("@default", 14, "Switch default arm", "@default:\n  ")
    ];

    private static readonly LspCompletionItem[] TokenCompletions =
    [
        new("token.ColorPrimary", 16, "AntD SeedToken: Brand primary color"),
        new("token.ColorPrimaryHover", 16, "AntD MapToken: Primary hover color"),
        new("token.ColorPrimaryActive", 16, "AntD MapToken: Primary active color"),
        new("token.ColorBgContainer", 16, "AntD MapToken: Component container background"),
        new("token.ColorBgElevated", 16, "AntD MapToken: Elevated popup/card background"),
        new("token.ColorBgLayout", 16, "AntD MapToken: Page layout background"),
        new("token.ColorText", 16, "AntD MapToken: Primary text color"),
        new("token.ColorTextSecondary", 16, "AntD MapToken: Secondary text color"),
        new("token.ColorBorder", 16, "AntD MapToken: Default border color"),
        new("token.ColorBorderSecondary", 16, "AntD MapToken: Subtle divider/card border"),
        new("token.BorderRadius", 12, "AntD SeedToken: Base border radius (px)"),
        new("token.BorderRadiusLG", 12, "AntD MapToken: Large border radius (px)"),
        new("token.PaddingSM", 12, "AntD MapToken: Small padding (12px / compact 8px)"),
        new("token.PaddingMD", 12, "AntD MapToken: Medium padding (16px / compact 12px)"),
        new("token.MarginSM", 12, "AntD MapToken: Small margin (12px / compact 8px)"),
        new("token.ControlHeight", 12, "AntD SeedToken: Default control height (32px)"),
        new("token.FontSize", 12, "AntD SeedToken: Base font size (14px)"),
        new("token.FontSizeLG", 12, "AntD MapToken: Large font size (16px)"),
        new("token.MotionDurationFastMs", 12, "AntD MapToken: Fast motion duration (ms)"),
        new("token.MotionDurationMidMs", 12, "AntD MapToken: Medium motion duration (ms)")
    ];

    private static readonly LspCompletionItem[] TemplateCompletions =
    [
        new("div", 10, "Flex container element"),
        new("span", 10, "Inline container element"),
        new("text", 10, "Native NImpeller Paragraph text node"),
        new("button", 10, "Interactive button element"),
        new("input", 10, "Native IME-aware text input"),
        new("scroll-view", 10, "RepaintBoundary scroll container"),
        new("virtual-list", 10, "O(visible) virtualized list for 100k+ items"),
        new("portal", 10, "Overlay/Modal portal host"),
        new("slot", 10, "Default or named child content projection outlet", "<slot />"),
        new("bind:value", 5, "Two-way AOT compiled MVVM/Signal binding"),
        new("class:", 5, "Fine-grained reactive class toggle"),
        new("style:", 5, "Layer-2 zero-cache-invalidation inline style binding"),
        new("ref", 5, "Assign mounted NodeId or child component instance to a field", "ref={_field}"),
        new("command", 5, "Bind an MVVM ICommand (CanExecute -> :disabled, Click -> Execute)", "command={Vm.Command}"),
        new("slot=\"\"", 5, "Project element into a parent component's named <slot>", "slot=\"header\""),
        new("onClick", 23, "Click event handler (Action or Action<RoutedEvent>)"),
        new("onDoubleClick", 23, "Double-click event handler"),
        new("onPointerDown", 23, "Pointer-down event handler"),
        new("onPointerUp", 23, "Pointer-up event handler"),
        new("onPointerEnter", 23, "Pointer-enter event handler"),
        new("onPointerLeave", 23, "Pointer-leave event handler"),
        new("onKeyDown", 23, "Key-down event handler")
    ];

    private static readonly LspCompletionItem[] LessCompletions =
    [
        new("lighten", 3, "LESS color function: lighten(color, pct) — compile-time folded or FastColor.Lighten", "lighten($1, 10%)"),
        new("darken", 3, "LESS color function: darken(color, pct) — compile-time folded or FastColor.Darken", "darken($1, 10%)"),
        new("fade", 3, "LESS color function: fade(color, pct) — compile-time folded or ColorRgba.WithAlpha", "fade($1, 50%)"),
        new("mix", 3, "LESS color function: mix(a, b, weight) — compile-time folded or FastColor.Mix", "mix($1, $2, 50%)"),
        new("&:hover", 14, "LESS nested hover pseudo-class selector", "&:hover {\n  \n}"),
        new("&:active", 14, "LESS nested active pseudo-class selector", "&:active {\n  \n}"),
        new("&:focus-visible", 14, "LESS nested focus-visible pseudo-class selector", "&:focus-visible {\n  \n}"),
        new("lang=\"less\"", 10, "Enable compile-time LESS preprocessing in <style>", "lang=\"less\"")
    ];

    private static readonly LspCompletionItem[] CssPropertyCompletions = BuildCssPropertyCompletions();

    private static LspCompletionItem[] BuildCssPropertyCompletions()
    {
        var props = CssPropertyCatalog.AllSupportedPropertyNames;
        var items = new LspCompletionItem[props.Count];
        for (var i = 0; i < props.Count; i++)
        {
            items[i] = new LspCompletionItem(props[i], 10, "WowUI CSS/Layout property", $"{props[i]}: ");
        }
        return items;
    }

    public IReadOnlyList<LspDiagnostic> UpdateDocument(string uri, string text)
    {
        _documents[uri] = text;
        var doc = WowUiParser.Parse(uri, text);
        var list = new List<LspDiagnostic>(doc.Diagnostics.Count);
        foreach (var d in doc.Diagnostics)
        {
            var startLine = Math.Max(0, d.Line - 1);
            var startCol = Math.Max(0, d.Column - 1);
            var endLine = Math.Max(startLine, d.EndLine - 1);
            var endCol = endLine == startLine
                ? Math.Max(startCol + Math.Max(0, d.Length), d.EndColumn - 1)
                : Math.Max(0, d.EndColumn - 1);
            var sev = d.Severity switch
            {
                WowDiagnosticSeverity.Error => 1,
                WowDiagnosticSeverity.Warning => 2,
                _ => 3
            };
            list.Add(new LspDiagnostic(
                new LspRange(new LspPosition(startLine, startCol), new LspPosition(endLine, endCol)),
                sev, d.Code, "wowui", d.Message));
        }
        return list;
    }

    public void CloseDocument(string uri) => _documents.Remove(uri);

    public IReadOnlyList<LspCompletionItem> GetCompletions(string uri, LspPosition position)
    {
        if (!_documents.TryGetValue(uri, out var text))
            return TokenCompletions;

        var lines = text.Replace("\r\n", "\n").Split('\n');
        var lineText = position.Line >= 0 && position.Line < lines.Length ? lines[position.Line] : string.Empty;
        var prefix = lineText.Substring(0, Math.Min(position.Character, lineText.Length));

        if (prefix.Contains("token.", StringComparison.Ordinal) || prefix.Contains("{token", StringComparison.Ordinal))
            return TokenCompletions;

        var doc = WowUiParser.Parse(uri, text);
        var styleStart = text.IndexOf("<style", StringComparison.OrdinalIgnoreCase);
        var offset = ComputeOffset(lines, position);
        if (styleStart >= 0 && offset > styleStart)
        {
            if (string.Equals(doc.StyleLang, "less", StringComparison.Ordinal))
            {
                var combined = new List<LspCompletionItem>(LessCompletions.Length + CssPropertyCompletions.Length + TokenCompletions.Length);
                combined.AddRange(LessCompletions);
                combined.AddRange(CssPropertyCompletions);
                combined.AddRange(TokenCompletions);
                return combined;
            }
            var cssCombined = new List<LspCompletionItem>(CssPropertyCompletions.Length + TokenCompletions.Length);
            cssCombined.AddRange(CssPropertyCompletions);
            cssCombined.AddRange(TokenCompletions);
            return cssCombined;
        }

        if (prefix.TrimStart().StartsWith('@'))
            return DirectiveCompletions;

        if (doc.Imports.Count > 0)
        {
            var combined = new List<LspCompletionItem>(TemplateCompletions.Length + doc.Imports.Count);
            foreach (var imp in doc.Imports)
            {
                if (imp.IsAlias && !string.IsNullOrEmpty(imp.Alias))
                {
                    combined.Add(new LspCompletionItem(imp.Alias!, 7, $"Imported WowUI component ({imp.Target})", $"<{imp.Alias} />"));
                }
            }
            combined.AddRange(TemplateCompletions);
            return combined;
        }

        return TemplateCompletions;
    }

    public LspHover? GetHover(string uri, LspPosition position)
    {
        if (!_documents.TryGetValue(uri, out var text)) return null;
        var lines = text.Replace("\r\n", "\n").Split('\n');
        if (position.Line < 0 || position.Line >= lines.Length) return null;
        var line = lines[position.Line];

        foreach (var token in TokenCompletions)
        {
            if (line.Contains(token.Label, StringComparison.Ordinal))
            {
                return new LspHover($"**WowUI Design Token** `{token.Label}`\n\n{token.Detail}\n\nResolved dynamically per `<ConfigProvider>` scope with zero CSS string overhead.");
            }
        }
        foreach (var lessFn in LessCompletions)
        {
            if (line.Contains(lessFn.Label, StringComparison.Ordinal))
            {
                return new LspHover($"**WowUI Compile-Time LESS** `{lessFn.Label}`\n\n{lessFn.Detail}");
            }
        }
        foreach (var dir in DirectiveCompletions)
        {
            if (line.Contains(dir.Label, StringComparison.Ordinal))
            {
                return new LspHover($"**WowUI Directive** `{dir.Label}`\n\n{dir.Detail}");
            }
        }
        return null;
    }

    private static int ComputeOffset(string[] lines, LspPosition pos)
    {
        var offset = 0;
        for (var i = 0; i < Math.Min(pos.Line, lines.Length); i++)
            offset += lines[i].Length + 1;
        return offset + pos.Character;
    }
}

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase, DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull)]
[JsonSerializable(typeof(LspDiagnostic))]
[JsonSerializable(typeof(IReadOnlyList<LspDiagnostic>))]
[JsonSerializable(typeof(LspCompletionItem))]
[JsonSerializable(typeof(IReadOnlyList<LspCompletionItem>))]
[JsonSerializable(typeof(LspHover))]
[JsonSerializable(typeof(string))]
[JsonSerializable(typeof(JsonElement))]
internal sealed partial class LspJsonContext : JsonSerializerContext;

public static class Program
{
    public static async Task<int> Main(string[] args)
    {
        var service = new WowUiLanguageService();
        using var stdin = Console.OpenStandardInput();
        using var stdout = Console.OpenStandardOutput();

        while (true)
        {
            var payload = await ReadMessageAsync(stdin);
            if (payload is null) break;

            using var doc = JsonDocument.Parse(payload);
            var root = doc.RootElement;
            var method = root.TryGetProperty("method", out var m) ? m.GetString() : null;
            var hasId = root.TryGetProperty("id", out var idEl);

            if (method == "initialize" && hasId)
            {
                var resultJson = """{"capabilities":{"textDocumentSync":1,"hoverProvider":true,"completionProvider":{"triggerCharacters":[".","<","@",":","{"]}},"serverInfo":{"name":"wowui-lsp","version":"0.1.0"}}""";
                await WriteResponseAsync(stdout, idEl.GetRawText(), resultJson);
            }
            else if (method == "shutdown" && hasId)
            {
                await WriteResponseAsync(stdout, idEl.GetRawText(), "null");
            }
            else if (method == "exit")
            {
                break;
            }
            else if (method == "textDocument/didOpen")
            {
                var td = root.GetProperty("params").GetProperty("textDocument");
                var uri = td.GetProperty("uri").GetString() ?? "";
                var text = td.GetProperty("text").GetString() ?? "";
                await PublishDiagnosticsAsync(stdout, uri, service.UpdateDocument(uri, text));
            }
            else if (method == "textDocument/didChange")
            {
                var p = root.GetProperty("params");
                var uri = p.GetProperty("textDocument").GetProperty("uri").GetString() ?? "";
                var changes = p.GetProperty("contentChanges");
                if (changes.GetArrayLength() > 0)
                {
                    var text = changes[changes.GetArrayLength() - 1].GetProperty("text").GetString() ?? "";
                    await PublishDiagnosticsAsync(stdout, uri, service.UpdateDocument(uri, text));
                }
            }
            else if (method == "textDocument/didClose")
            {
                var uri = root.GetProperty("params").GetProperty("textDocument").GetProperty("uri").GetString() ?? "";
                service.CloseDocument(uri);
            }
            else if (method == "textDocument/completion" && hasId)
            {
                var p = root.GetProperty("params");
                var uri = p.GetProperty("textDocument").GetProperty("uri").GetString() ?? "";
                var posEl = p.GetProperty("position");
                var pos = new LspPosition(posEl.GetProperty("line").GetInt32(), posEl.GetProperty("character").GetInt32());
                var items = service.GetCompletions(uri, pos);
                var json = JsonSerializer.Serialize(items, LspJsonContext.Default.IReadOnlyListLspCompletionItem);
                await WriteResponseAsync(stdout, idEl.GetRawText(), json);
            }
            else if (method == "textDocument/hover" && hasId)
            {
                var p = root.GetProperty("params");
                var uri = p.GetProperty("textDocument").GetProperty("uri").GetString() ?? "";
                var posEl = p.GetProperty("position");
                var pos = new LspPosition(posEl.GetProperty("line").GetInt32(), posEl.GetProperty("character").GetInt32());
                var hover = service.GetHover(uri, pos);
                var json = hover is null
                    ? "null"
                    : $"{{\"contents\":{{\"kind\":\"markdown\",\"value\":{JsonSerializer.Serialize(hover.Contents, LspJsonContext.Default.String)}}}}}";
                await WriteResponseAsync(stdout, idEl.GetRawText(), json);
            }
        }

        return 0;
    }

    private static async Task PublishDiagnosticsAsync(Stream stdout, string uri, IReadOnlyList<LspDiagnostic> diagnostics)
    {
        var diagJson = JsonSerializer.Serialize(diagnostics, LspJsonContext.Default.IReadOnlyListLspDiagnostic);
        var msg = $"{{\"jsonrpc\":\"2.0\",\"method\":\"textDocument/publishDiagnostics\",\"params\":{{\"uri\":{JsonSerializer.Serialize(uri, LspJsonContext.Default.String)},\"diagnostics\":{diagJson}}}}}";
        await WriteMessageAsync(stdout, msg);
    }

    private static async Task WriteResponseAsync(Stream stdout, string rawId, string resultJson)
    {
        var msg = $"{{\"jsonrpc\":\"2.0\",\"id\":{rawId},\"result\":{resultJson}}}";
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

    private static async Task<string?> ReadMessageAsync(Stream stdin)
    {
        var headerBuf = new List<byte>(128);
        var one = new byte[1];
        while (true)
        {
            var read = await stdin.ReadAsync(one);
            if (read == 0) return null;
            headerBuf.Add(one[0]);
            var len = headerBuf.Count;
            if (len >= 4 && headerBuf[len - 4] == '\r' && headerBuf[len - 3] == '\n' && headerBuf[len - 2] == '\r' && headerBuf[len - 1] == '\n')
                break;
        }

        var headerText = Encoding.ASCII.GetString(headerBuf.ToArray());
        var contentLength = 0;
        foreach (var line in headerText.Split("\r\n", StringSplitOptions.RemoveEmptyEntries))
        {
            if (line.StartsWith("Content-Length:", StringComparison.OrdinalIgnoreCase))
            {
                if (int.TryParse(line.Substring("Content-Length:".Length).Trim(), out var parsedLength))
                {
                    contentLength = parsedLength;
                }
            }
        }

        if (contentLength <= 0) return null;
        var body = new byte[contentLength];
        var total = 0;
        while (total < contentLength)
        {
            var n = await stdin.ReadAsync(body.AsMemory(total, contentLength - total));
            if (n == 0) return null;
            total += n;
        }
        return Encoding.UTF8.GetString(body);
    }
}
