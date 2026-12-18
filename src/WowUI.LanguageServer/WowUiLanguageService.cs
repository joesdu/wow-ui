using System.Text;
using WowUI.Compiler.Core;

namespace WowUI.LanguageServer;

/// <summary>
/// Shared LSP v2 intelligence engine powering BOTH VS Code (<c>tooling/vscode-wowui</c>) and Visual Studio (<c>tooling/vs-wowui</c>).
/// Supports incremental UTF-16 synchronization (<c>textDocumentSync: 2</c>), compiler-metadata-driven Design Token &amp; CSS
/// completions, workspace &amp; file symbol indexing, Go-to-Definition, Document Symbols, rich Hover docs, and
/// deterministic virtual C# projection (<c>wowui/projectedDocument</c>) with 100% Native AOT zero-reflection safety.
/// </summary>
public sealed class WowUiLanguageService
{
    private sealed class OpenDocumentState
    {
        public string Uri { get; }
        public IncrementalTextBuffer Buffer { get; }
        public WowUiDocument Ast { get; set; }
        public IndexedWowDocument Indexed { get; set; }
        public WowUiProjectedDocument? CachedProjection { get; set; }

        public OpenDocumentState(string uri, IncrementalTextBuffer buffer, WowUiDocument ast, IndexedWowDocument indexed)
        {
            Uri = uri;
            Buffer = buffer;
            Ast = ast;
            Indexed = indexed;
        }
    }

    private readonly Dictionary<string, OpenDocumentState> _documents = new(StringComparer.Ordinal);
    private readonly WorkspaceSymbolIndex _workspace = new();

    private static readonly LspCompletionItem[] TopLevelDirectiveCompletions =
    [
        new("@namespace", LspCompletionItemKind.Keyword, "Declare C# namespace for this .wowui component", "@namespace "),
        new("@using", LspCompletionItemKind.Keyword, "Import a C# namespace", "@using "),
        new("@import", LspCompletionItemKind.Keyword, "Import a component namespace or alias (@import Button = MyApp.AppButton)", "@import "),
        new("@param", LspCompletionItemKind.Keyword, "Declare a strongly-typed reactive component parameter", "@param "),
        new("@inherits", LspCompletionItemKind.Keyword, "Declare a custom component base class (@inherits AntComponentBase)", "@inherits "),
        new("@typeparam", LspCompletionItemKind.Keyword, "Declare a generic type parameter (@typeparam TItem where TItem : notnull)", "@typeparam "),
        new("@stylekey", LspCompletionItemKind.Keyword, "Override the generated ComponentStyleKey name", "@stylekey "),
        new("@codebehind", LspCompletionItemKind.Keyword, "Emit OnBuilding/OnBuilt partial hooks for .wowui.cs code-behind", "@codebehind")
    ];

    private static readonly LspCompletionItem[] TemplateDirectiveCompletions =
    [
        new("@if", LspCompletionItemKind.Keyword, "Conditional rendering slot", "@if (condition) {\n  \n}"),
        new("@else", LspCompletionItemKind.Keyword, "Fallback conditional branch", "@else {\n  \n}"),
        new("@for", LspCompletionItemKind.Keyword, "Keyed list rendering slot", "@for (var item in items; key: item.Id) {\n  \n}"),
        new("@switch", LspCompletionItemKind.Keyword, "Multi-branch switch rendering slot", "@switch (expr) {\n  @case value:\n    \n  @default:\n    \n}"),
        new("@case", LspCompletionItemKind.Keyword, "Switch case arm", "@case value:\n  "),
        new("@default", LspCompletionItemKind.Keyword, "Switch default arm", "@default:\n  ")
    ];

    private static readonly LspCompletionItem[] CssPseudoClassCompletions =
    [
        new("hover", LspCompletionItemKind.Enum, "Pointer hover state (:hover)"),
        new("active", LspCompletionItemKind.Enum, "Pointer pressed/active state (:active)"),
        new("focus", LspCompletionItemKind.Enum, "Focused state (:focus)"),
        new("focus-visible", LspCompletionItemKind.Enum, "Keyboard focus ring state (:focus-visible)"),
        new("disabled", LspCompletionItemKind.Enum, "Disabled control state (:disabled)"),
        new("checked", LspCompletionItemKind.Enum, "Checked state (:checked)"),
        new("loading", LspCompletionItemKind.Enum, "Async command loading state (:loading)"),
        new("selected", LspCompletionItemKind.Enum, "Selected item state (:selected)")
    ];

    private static readonly LspCompletionItem[] TemplateTagCompletions =
    [
        new("div", LspCompletionItemKind.Property, "Flex/Grid container element"),
        new("span", LspCompletionItemKind.Property, "Inline container element"),
        new("text", LspCompletionItemKind.Property, "Native NImpeller Paragraph text node"),
        new("button", LspCompletionItemKind.Property, "Interactive button element"),
        new("input", LspCompletionItemKind.Property, "Native IME-aware text input"),
        new("img", LspCompletionItemKind.Property, "GPU texture image element"),
        new("path", LspCompletionItemKind.Property, "Native GPU SVG vector path element"),
        new("scroll-view", LspCompletionItemKind.Property, "RepaintBoundary scroll container"),
        new("virtual-list", LspCompletionItemKind.Property, "O(visible) virtualized list for 100k+ items"),
        new("portal", LspCompletionItemKind.Property, "Overlay/Modal portal host"),
        new("slot", LspCompletionItemKind.Property, "Default or named child content projection outlet", "<slot />")
    ];

    private static readonly LspCompletionItem[] TemplateAttributeCompletions =
    [
        new("class", LspCompletionItemKind.Field, "Static CSS class list", "class=\"\""),
        new("bind:value", LspCompletionItemKind.Field, "Two-way AOT compiled MVVM/Signal binding", "bind:value={}"),
        new("class:", LspCompletionItemKind.Field, "Fine-grained reactive class toggle"),
        new("style:", LspCompletionItemKind.Field, "Layer-2 zero-cache-invalidation inline style binding"),
        new("ref", LspCompletionItemKind.Field, "Assign mounted NodeId or child component instance to a field", "ref={_field}"),
        new("command", LspCompletionItemKind.Field, "Bind an MVVM ICommand (CanExecute -> :disabled, Click -> Execute)", "command={Vm.Command}"),
        new("commandParameter", LspCompletionItemKind.Field, "Parameter passed to bound MVVM ICommand", "commandParameter={}"),
        new("slot=\"\"", LspCompletionItemKind.Field, "Project element into a parent component's named <slot>", "slot=\"header\""),
        new("onClick", LspCompletionItemKind.Event, "Click event handler (Action or Action<RoutedEvent>)"),
        new("onDoubleClick", LspCompletionItemKind.Event, "Double-click event handler"),
        new("onPointerDown", LspCompletionItemKind.Event, "Pointer-down event handler"),
        new("onPointerUp", LspCompletionItemKind.Event, "Pointer-up event handler"),
        new("onPointerEnter", LspCompletionItemKind.Event, "Pointer-enter event handler"),
        new("onPointerLeave", LspCompletionItemKind.Event, "Pointer-leave event handler"),
        new("onPointerMove", LspCompletionItemKind.Event, "Pointer-move event handler"),
        new("onKeyDown", LspCompletionItemKind.Event, "Key-down event handler"),
        new("onKeyUp", LspCompletionItemKind.Event, "Key-up event handler"),
        new("onFocus", LspCompletionItemKind.Event, "Focus event handler"),
        new("onBlur", LspCompletionItemKind.Event, "Blur event handler")
    ];

    private static readonly LspCompletionItem[] LessFunctionCompletions =
    [
        new("lighten", LspCompletionItemKind.Function, "LESS color function: lighten(color, pct) — compile-time folded or FastColor.Lighten", "lighten(, 10%)"),
        new("darken", LspCompletionItemKind.Function, "LESS color function: darken(color, pct) — compile-time folded or FastColor.Darken", "darken(, 10%)"),
        new("fade", LspCompletionItemKind.Function, "LESS color function: fade(color, pct) — compile-time folded or ColorRgba.WithAlpha", "fade(, 50%)"),
        new("mix", LspCompletionItemKind.Function, "LESS color function: mix(a, b, weight) — compile-time folded or FastColor.Mix", "mix(, , 50%)")
    ];

    private static readonly LspCompletionItem[] LessSelectorCompletions =
    [
        new("&:hover", LspCompletionItemKind.Keyword, "LESS nested hover pseudo-class selector", "&:hover {\n  \n}"),
        new("&:active", LspCompletionItemKind.Keyword, "LESS nested active pseudo-class selector", "&:active {\n  \n}"),
        new("&:focus-visible", LspCompletionItemKind.Keyword, "LESS nested focus-visible pseudo-class selector", "&:focus-visible {\n  \n}"),
        new("&:disabled", LspCompletionItemKind.Keyword, "LESS nested disabled pseudo-class selector", "&:disabled {\n  \n}"),
        new("lang=\"less\"", LspCompletionItemKind.Property, "Enable compile-time LESS preprocessing in <style>", "lang=\"less\"")
    ];

    private static readonly LspCompletionItem[] ScriptBuiltInCompletions =
    [
        new("Signal", LspCompletionItemKind.Class, "WowUI.Reactive.Signal<T> fine-grained reactive state cell"),
        new("Computed", LspCompletionItemKind.Class, "WowUI.Reactive.Computed<T> memoized push-pull derived signal"),
        new("ReactiveEffect", LspCompletionItemKind.Class, "WowUI.Reactive.ReactiveEffect auto-tracked reactive side effect"),
        new("NodeId", LspCompletionItemKind.Class, "WowUI.Core.NodeId generational handle to a retained arena node"),
        new("RoutedEvent", LspCompletionItemKind.Class, "WowUI.Core.RoutedEvent capture/target/bubble UI event"),
        new("ColorRgba", LspCompletionItemKind.Class, "WowUI.Style.ColorRgba zero-boxing RGBA color"),
        new("OnMounted", LspCompletionItemKind.Method, "protected override void OnMounted() lifecycle hook"),
        new("OnUnmounting", LspCompletionItemKind.Method, "protected override void OnUnmounting() lifecycle hook"),
        new("OnParametersUpdated", LspCompletionItemKind.Method, "public override void OnParametersUpdated() parameter change hook")
    ];

    private static readonly LspCompletionItem[] CssPropertyCompletions = BuildCssPropertyCompletions();
    private static readonly LspCompletionItem[] StyleTokenTypeCompletions = BuildStyleTokenTypeCompletions();

    private static LspCompletionItem[] BuildCssPropertyCompletions()
    {
        var props = CssPropertyCatalog.AllSupportedPropertyNames;
        var items = new LspCompletionItem[props.Count];
        for (var i = 0; i < props.Count; i++)
        {
            var meta = CssValueCatalog.GetOrFallback(props[i]);
            items[i] = new LspCompletionItem(
                props[i],
                LspCompletionItemKind.Property,
                $"{meta.Description} ({meta.ValueSyntax})",
                $"{props[i]}: ");
        }
        return items;
    }

    private static LspCompletionItem[] BuildStyleTokenTypeCompletions()
    {
        var all = DesignTokenCatalog.AllTokenTypes;
        var items = new LspCompletionItem[all.Count];
        for (var i = 0; i < all.Count; i++)
        {
            var t = all[i];
            items[i] = new LspCompletionItem(
                t.TypeName,
                LspCompletionItemKind.Class,
                $"{t.Tier} Token ({t.FullTypeName}, {t.Members.Count} members) — {t.Summary}");
        }
        return items;
    }

    /// <summary>Scans a workspace root directory or <c>file://</c> URI to index all <c>.wowui</c> components.</summary>
    public void InitializeWorkspace(string? rootUriOrPath)
        => _workspace.ScanWorkspace(rootUriOrPath);

    /// <summary>Opens or replaces a document in memory and returns its parsed diagnostics.</summary>
    public IReadOnlyList<LspDiagnostic> OpenDocument(string uri, string text, int version = 0)
    {
        var buffer = new IncrementalTextBuffer(text, version);
        return ParseAndStore(uri, buffer);
    }

    /// <summary>Replaces the entire document text (full sync) and returns updated diagnostics.</summary>
    public IReadOnlyList<LspDiagnostic> UpdateDocument(string uri, string text)
    {
        if (_documents.TryGetValue(uri, out var existing))
        {
            existing.Buffer.SetText(text);
            return ReparseExisting(existing);
        }
        return OpenDocument(uri, text, version: 1);
    }

    /// <summary>Applies LSP v2 incremental or full <c>contentChanges</c> sequentially and returns updated diagnostics.</summary>
    public IReadOnlyList<LspDiagnostic> ApplyIncrementalChanges(
        string uri,
        IReadOnlyList<LspTextDocumentContentChangeEvent> changes,
        int? version = null)
    {
        ArgumentNullException.ThrowIfNull(changes);
        if (!_documents.TryGetValue(uri, out var state))
        {
            var initial = changes.Count > 0 ? changes[^1].Text : string.Empty;
            return OpenDocument(uri, initial, version ?? 1);
        }

        state.Buffer.ApplyChanges(changes, version);
        return ReparseExisting(state);
    }

    /// <summary>Closes an open editor document while preserving workspace disk indexing when applicable.</summary>
    public void CloseDocument(string uri)
    {
        _documents.Remove(uri);
        _workspace.RemoveDocument(uri);
    }

    /// <summary>Returns the current synchronized UTF-16 text of an open document, or <see langword="null"/> if not open.</summary>
    public string? GetDocumentText(string uri)
        => _documents.TryGetValue(uri, out var state) ? state.Buffer.Text : null;

    /// <summary>Returns the cached deterministic virtual C# projection with bidirectional UTF-16 source mappings.</summary>
    public WowUiProjectedDocument? GetProjectedDocument(string uri)
    {
        if (!_documents.TryGetValue(uri, out var state))
        {
            return null;
        }

        state.CachedProjection ??= WowUiCSharpProjection.Project(uri, state.Buffer, state.Ast);
        return state.CachedProjection;
    }

    /// <summary>
    /// Computes LSP 3.16+ relative-encoded semantic tokens (<c>textDocument/semanticTokens/full</c>)
    /// covering top-level directives, C# <c>&lt;script&gt;</c>, <c>&lt;template&gt;</c> tags/expressions,
    /// and <c>&lt;style&gt;</c> CSS/LESS rules and Design Tokens.
    /// </summary>
    public LspSemanticTokensResult GetSemanticTokens(string uri)
    {
        if (!_documents.TryGetValue(uri, out var state))
        {
            return new LspSemanticTokensResult([]);
        }

        return WowUiSemanticTokensProvider.Compute(state.Buffer, state.Indexed);
    }

    /// <summary>Returns context-aware completion items at <paramref name="position"/>.</summary>
    public IReadOnlyList<LspCompletionItem> GetCompletions(string uri, LspPosition position)
    {
        ArgumentNullException.ThrowIfNull(position);
        if (!_documents.TryGetValue(uri, out var state))
        {
            return BuildTokenCompletionItems("AliasToken", null, afterDot: false, insideBraces: true);
        }

        var buffer = state.Buffer;
        var indexed = state.Indexed;
        var ast = state.Ast;
        var offset = buffer.GetOffset(position);
        var lineText = buffer.GetLineText(position.Line);
        var col = Math.Clamp(position.Character, 0, lineText.Length);
        var prefix = lineText.Substring(0, col);

        // 1. Inside <style ...> opening tag header attributes (e.g. token="|")
        if (TryGetStyleHeaderCompletion(lineText, col, out var headerCompletions))
        {
            return headerCompletions;
        }

        // 2. Inside <style> body
        if (IsInsideStyleSection(buffer.Text, ast, offset))
        {
            return GetStyleCompletions(state, offset, prefix);
        }

        // 3. Explicit token. completion anywhere (e.g. partial file before </style>)
        if (TryParseTokenChainBeforeCursor(prefix, out var tokenParentPath, out var afterTokenDot, out var inTokenBraces))
        {
            return BuildTokenCompletionItems(indexed.StyleTokenType, tokenParentPath, afterTokenDot, inTokenBraces);
        }

        // 4. Inside <script> body (enclosing nested class, inherited members, dot completion, locals, keywords)
        if (IsInsideScriptSection(buffer.Text, ast, offset))
        {
            return CSharpCompletionEngine.GetScriptCompletions(_workspace, indexed, buffer.Text, offset, prefix, ScriptBuiltInCompletions);
        }

        // 5. Inside <template> body (check template C# expressions BEFORE '@' directive so `@if (Vm.|)` completes C#!)
        if (IsInsideTemplateSection(buffer.Text, ast, offset))
        {
            return GetTemplateCompletions(state, offset, prefix);
        }

        // 6. Top-level directive completion (@namespace, @using, @import, @param)
        if (IsTypingDirectiveName(prefix))
        {
            return TopLevelDirectiveCompletions;
        }

        // Fallback: top-level directives + template completions
        return BuildTemplateBodyCompletions(state, includeAttributes: true, afterOpenAngleBracket: IsAfterOpenAngleBracket(prefix));
    }

    /// <summary>Resolves Go-to-Definition for workspace components, component props, <c>@param</c>, <c>&lt;script&gt;</c> symbols, LESS variables, and LESS mixins.</summary>
    public LspLocation? GetDefinition(string uri, LspPosition position)
    {
        ArgumentNullException.ThrowIfNull(position);
        if (!_documents.TryGetValue(uri, out var state))
        {
            return null;
        }

        var buffer = state.Buffer;
        var indexed = state.Indexed;
        var ast = state.Ast;
        var offset = buffer.GetOffset(position);
        var lineText = buffer.GetLineText(position.Line);
        var col = Math.Clamp(position.Character, 0, lineText.Length);

        // 1. @import directive target or alias -> jump to component .wowui file
        for (var i = 0; i < ast.Imports.Count; i++)
        {
            var imp = ast.Imports[i];
            if (!imp.Span.IsEmpty && offset >= imp.Span.StartOffset && offset <= imp.Span.EndOffset)
            {
                var lookupName = imp.IsAlias && !string.IsNullOrEmpty(imp.Alias) ? imp.Alias! : imp.Target;
                var target = _workspace.ResolveComponent(indexed, lookupName) ?? _workspace.ResolveComponent(indexed, imp.Target);
                if (target is not null)
                {
                    return new LspLocation(target.Uri, target.ComponentRange);
                }
            }
        }

        // 2. Inside <style> -> LESS @variable or .mixin() definition
        if (IsInsideStyleSection(buffer.Text, ast, offset))
        {
            if (TryExtractLessVariableAt(lineText, col, out var lessVarName, out _, out _))
            {
                var varDef = ResolveLessVariable(indexed, lessVarName, offset);
                if (varDef is not null)
                {
                    return new LspLocation(uri, varDef.NameRange);
                }
            }

            if (TryExtractLessMixinAt(lineText, col, out var mixinName, out _, out _))
            {
                var mixinDef = ResolveLessMixin(indexed, mixinName, offset);
                if (mixinDef is not null)
                {
                    return new LspLocation(uri, mixinDef.NameRange);
                }
            }

            return null;
        }

        // 3. Inside <template> -> custom component tag, component prop, @for variable, @param, or <script> symbol
        if (IsInsideTemplateSection(buffer.Text, ast, offset))
        {
            // Check PascalCase component tag under cursor (<TagName or </TagName)
            if (TryExtractTagNameAt(lineText, col, out var tagName, out _, out _) &&
                WowTemplateElement.IsPascalCaseComponentTag(tagName))
            {
                var target = _workspace.ResolveComponent(indexed, tagName);
                if (target is not null)
                {
                    return new LspLocation(target.Uri, target.ComponentRange);
                }
            }

            // Check attribute name on a PascalCase component tag -> jump to target component's @param
            if (!IsInsideBracesOnLine(lineText, col) &&
                TryFindEnclosingOpenTag(buffer.Text, ast.TemplateSpan.StartOffset, offset, out var enclosingTag) &&
                WowTemplateElement.IsPascalCaseComponentTag(enclosingTag) &&
                TryExtractIdentifierAt(lineText, col, out var attrName, out _, out _))
            {
                var target = _workspace.ResolveComponent(indexed, enclosingTag);
                if (target is not null)
                {
                    for (var i = 0; i < target.Params.Count; i++)
                    {
                        if (string.Equals(target.Params[i].Name, attrName, StringComparison.Ordinal))
                        {
                            return new LspLocation(target.Uri, target.Params[i].NameRange);
                        }
                    }
                }
            }

            // Check C# identifier (inside {expr}, @if, @for, @switch, etc.)
            if (TryExtractIdentifierAt(lineText, col, out var ident, out _, out _))
            {
                var localDef = ResolveLocalCSharpDefinition(state, ident, offset);
                if (localDef is not null)
                {
                    return localDef;
                }
            }

            return null;
        }

        // 4. Inside <script> -> @param, <script> member, or workspace component type
        if (IsInsideScriptSection(buffer.Text, ast, offset))
        {
            if (TryExtractIdentifierAt(lineText, col, out var ident, out _, out _))
            {
                var localDef = ResolveLocalCSharpDefinition(state, ident, offset);
                if (localDef is not null)
                {
                    return localDef;
                }

                if (WowTemplateElement.IsPascalCaseComponentTag(ident))
                {
                    var target = _workspace.ResolveComponent(indexed, ident);
                    if (target is not null)
                    {
                        return new LspLocation(target.Uri, target.ComponentRange);
                    }
                }
            }
        }

        return null;
    }

    /// <summary>Builds the hierarchical document outline tree for <c>textDocument/documentSymbol</c>.</summary>
    public IReadOnlyList<LspDocumentSymbol> GetDocumentSymbols(string uri)
    {
        if (!_documents.TryGetValue(uri, out var state))
        {
            return [];
        }

        var buffer = state.Buffer;
        var ast = state.Ast;
        var indexed = state.Indexed;
        var symbols = new List<LspDocumentSymbol>(12);

        // @namespace
        if (!ast.NamespaceSpan.IsEmpty)
        {
            var nsRange = buffer.GetRange(ast.NamespaceSpan.StartOffset, ast.NamespaceSpan.Length);
            symbols.Add(new LspDocumentSymbol(
                ast.Namespace,
                "@namespace",
                LspSymbolKind.Namespace,
                nsRange,
                nsRange));
        }

        // @import
        for (var i = 0; i < ast.Imports.Count; i++)
        {
            var imp = ast.Imports[i];
            if (imp.Span.IsEmpty) continue;
            var full = buffer.GetRange(imp.Span.StartOffset, imp.Span.Length);
            var sel = !imp.TargetSpan.IsEmpty
                ? ClampSelectionRange(full, buffer.GetRange(imp.TargetSpan.StartOffset, imp.TargetSpan.Length))
                : full;
            var name = imp.IsAlias ? $"{imp.Alias} = {imp.Target}" : imp.Target;
            symbols.Add(new LspDocumentSymbol(name, "@import", LspSymbolKind.Module, full, sel));
        }

        // @param
        for (var i = 0; i < indexed.Params.Count; i++)
        {
            var p = indexed.Params[i];
            var detail = string.IsNullOrEmpty(p.DefaultExpression)
                ? p.TypeName
                : $"{p.TypeName} = {p.DefaultExpression}";
            symbols.Add(new LspDocumentSymbol(
                p.Name,
                detail,
                LspSymbolKind.Property,
                p.Range,
                ClampSelectionRange(p.Range, p.NameRange)));
        }

        // <script>
        if (!ast.ScriptSpan.IsEmpty)
        {
            var scriptRange = buffer.GetRange(ast.ScriptSpan.StartOffset, ast.ScriptSpan.Length);
            var scriptChildren = new List<LspDocumentSymbol>(indexed.ScriptMembers.Count);
            for (var i = 0; i < indexed.ScriptMembers.Count; i++)
            {
                var m = indexed.ScriptMembers[i];
                var kind = m.Kind switch
                {
                    ScriptMemberKind.Method => LspSymbolKind.Method,
                    ScriptMemberKind.Property => LspSymbolKind.Property,
                    ScriptMemberKind.Type => LspSymbolKind.Struct,
                    _ => LspSymbolKind.Field
                };
                var childRange = ClampSelectionRange(scriptRange, m.Range);
                var childSel = ClampSelectionRange(childRange, m.NameRange);
                scriptChildren.Add(new LspDocumentSymbol(m.Name, m.TypeName, kind, childRange, childSel));
            }
            symbols.Add(new LspDocumentSymbol(
                "<script>",
                $"{scriptChildren.Count} members",
                LspSymbolKind.Module,
                scriptRange,
                FirstLineRange(scriptRange),
                scriptChildren.Count > 0 ? scriptChildren : null));
        }

        // <template>
        if (!ast.TemplateSpan.IsEmpty)
        {
            var tmplRange = buffer.GetRange(ast.TemplateSpan.StartOffset, ast.TemplateSpan.Length);
            var tmplChildren = BuildTemplateSymbols(buffer, ast.TemplateRootNodes, tmplRange);
            symbols.Add(new LspDocumentSymbol(
                "<template>",
                ast.TemplateRoot is not null ? $"<{ast.TemplateRoot.Tag}>" : null,
                LspSymbolKind.Module,
                tmplRange,
                FirstLineRange(tmplRange),
                tmplChildren.Count > 0 ? tmplChildren : null));
        }

        // <style>
        if (!ast.StyleSpan.IsEmpty)
        {
            var styleRange = buffer.GetRange(ast.StyleSpan.StartOffset, ast.StyleSpan.Length);
            var styleChildren = new List<LspDocumentSymbol>(indexed.LessVariables.Count + indexed.LessMixins.Count + ast.CssRules.Count);

            for (var i = 0; i < indexed.LessVariables.Count; i++)
            {
                var v = indexed.LessVariables[i];
                var r = ClampSelectionRange(styleRange, v.Range);
                styleChildren.Add(new LspDocumentSymbol(
                    v.Name,
                    v.RawValue,
                    LspSymbolKind.Variable,
                    r,
                    ClampSelectionRange(r, v.NameRange)));
            }

            for (var i = 0; i < indexed.LessMixins.Count; i++)
            {
                var mx = indexed.LessMixins[i];
                var r = ClampSelectionRange(styleRange, mx.Range);
                styleChildren.Add(new LspDocumentSymbol(
                    $"{mx.Name}({mx.ParametersRaw})",
                    "LESS mixin",
                    LspSymbolKind.Function,
                    r,
                    ClampSelectionRange(r, mx.NameRange)));
            }

            for (var i = 0; i < ast.CssRules.Count; i++)
            {
                var rule = ast.CssRules[i];
                var r = !rule.SelectorSpan.IsEmpty
                    ? ClampSelectionRange(styleRange, buffer.GetRange(rule.SelectorSpan.StartOffset, rule.SelectorSpan.Length))
                    : FirstLineRange(styleRange);
                styleChildren.Add(new LspDocumentSymbol(
                    rule.Selector,
                    $"{rule.Declarations.Count} declarations",
                    LspSymbolKind.Class,
                    r,
                    r));
            }

            symbols.Add(new LspDocumentSymbol(
                "<style>",
                $"{indexed.StyleLang} · token={indexed.StyleTokenType}",
                LspSymbolKind.Module,
                styleRange,
                FirstLineRange(styleRange),
                styleChildren.Count > 0 ? styleChildren : null));
        }

        return symbols;
    }

    /// <summary>Returns rich Markdown hover documentation for the symbol under <paramref name="position"/>.</summary>
    public LspHover? GetHover(string uri, LspPosition position)
    {
        ArgumentNullException.ThrowIfNull(position);
        if (!_documents.TryGetValue(uri, out var state))
        {
            return null;
        }

        var buffer = state.Buffer;
        var indexed = state.Indexed;
        var ast = state.Ast;
        var offset = buffer.GetOffset(position);
        var lineText = buffer.GetLineText(position.Line);
        var col = Math.Clamp(position.Character, 0, lineText.Length);

        // 1. Design Token path hover (e.g. token.ColorPrimary, token.Alias.ColorPrimary, token.PrimaryColor)
        if (TryExtractTokenPathAt(lineText, col, out var tokenPath, out var tStart, out var tEnd))
        {
            var hoverRange = new LspRange(new LspPosition(position.Line, tStart), new LspPosition(position.Line, tEnd));
            if (DesignTokenCatalog.TryResolveMemberPath(indexed.StyleTokenType, tokenPath, out var member, out var ownerType) &&
                member is not null && ownerType is not null)
            {
                var md = $"**WowUI Design Token** `token.{tokenPath}`\n\n" +
                         $"- **Type**: `{member.TypeName}` ({member.ValueKind})\n" +
                         $"- **Tier**: `{member.Tier}` (`{ownerType.FullTypeName}`)\n" +
                         $"- **Description**: {member.Description}\n\n" +
                         "Resolved dynamically per `<ConfigProvider>` scope with zero CSS string parsing overhead.";
                return new LspHover(md, hoverRange);
            }
        }

        // 2. <style token="X"> token type name hover
        if (TryExtractQuotedAttributeValueAt(lineText, col, "token", out var tokenTypeVal, out var tvStart, out var tvEnd) &&
            DesignTokenCatalog.TryGetTokenType(tokenTypeVal, out var tokenTypeMeta) && tokenTypeMeta is not null)
        {
            var hoverRange = new LspRange(new LspPosition(position.Line, tvStart), new LspPosition(position.Line, tvEnd));
            var md = $"**WowUI Design Token Struct** `{tokenTypeMeta.FullTypeName}`\n\n" +
                     $"- **Tier**: `{tokenTypeMeta.Tier}`\n" +
                     $"- **Members**: {tokenTypeMeta.Members.Count}\n" +
                     $"- **Summary**: {tokenTypeMeta.Summary}";
            return new LspHover(md, hoverRange);
        }

        // 3. Inside <style> -> LESS @var, LESS .mixin, LESS function, CSS property
        if (IsInsideStyleSection(buffer.Text, ast, offset))
        {
            if (TryExtractLessVariableAt(lineText, col, out var lessVar, out var lvStart, out var lvEnd))
            {
                var def = ResolveLessVariable(indexed, lessVar, offset);
                if (def is not null)
                {
                    var hr = new LspRange(new LspPosition(position.Line, lvStart), new LspPosition(position.Line, lvEnd));
                    return new LspHover($"**WowUI LESS Variable** `{def.Name}`\n\n```less\n{def.Name}: {def.RawValue};\n```", hr);
                }
            }

            if (TryExtractLessMixinAt(lineText, col, out var lessMixin, out var lmStart, out var lmEnd))
            {
                var def = ResolveLessMixin(indexed, lessMixin, offset);
                if (def is not null)
                {
                    var hr = new LspRange(new LspPosition(position.Line, lmStart), new LspPosition(position.Line, lmEnd));
                    return new LspHover($"**WowUI LESS Mixin** `{def.Name}({def.ParametersRaw})`\n\nCompile-time expanded into zero-allocation `StyleSheetBuilder` rules.", hr);
                }
            }

            if (TryExtractCssWordAt(lineText, col, out var cssWord, out var cwStart, out var cwEnd))
            {
                var hr = new LspRange(new LspPosition(position.Line, cwStart), new LspPosition(position.Line, cwEnd));

                for (var i = 0; i < LessFunctionCompletions.Length; i++)
                {
                    if (string.Equals(LessFunctionCompletions[i].Label, cssWord, StringComparison.OrdinalIgnoreCase))
                    {
                        return new LspHover($"**WowUI Compile-Time LESS** `{LessFunctionCompletions[i].Label}`\n\n{LessFunctionCompletions[i].Detail}", hr);
                    }
                }

                if (CssValueCatalog.TryGet(cssWord, out var cssMeta) && cssMeta is not null)
                {
                    var kwText = cssMeta.KeywordValues.Count > 0
                        ? $"\n- **Keywords**: `{string.Join("`, `", cssMeta.KeywordValues)}`"
                        : string.Empty;
                    var md = $"**WowUI CSS Property** `{cssMeta.Name}`\n\n" +
                             $"{cssMeta.Description}\n\n" +
                             $"- **Syntax**: `{cssMeta.ValueSyntax}`{kwText}";
                    return new LspHover(md, hr);
                }
            }
        }

        // 4. Directives (@namespace, @using, @import, @param, @if, @for, @switch, ...)
        if (TryExtractDirectiveAt(lineText, col, out var dirName, out var dStart, out var dEnd))
        {
            foreach (var dirItem in TopLevelDirectiveCompletions.Concat(TemplateDirectiveCompletions))
            {
                if (string.Equals(dirItem.Label, dirName, StringComparison.Ordinal))
                {
                    var hr = new LspRange(new LspPosition(position.Line, dStart), new LspPosition(position.Line, dEnd));
                    return new LspHover($"**WowUI Directive** `{dirName}`\n\n{dirItem.Detail}", hr);
                }
            }
        }

        // 5. Custom PascalCase component tag or component prop hover
        if (IsInsideTemplateSection(buffer.Text, ast, offset))
        {
            if (TryExtractTagNameAt(lineText, col, out var tagName, out var tagStart, out var tagEnd) &&
                WowTemplateElement.IsPascalCaseComponentTag(tagName))
            {
                var target = _workspace.ResolveComponent(indexed, tagName);
                if (target is not null)
                {
                    var hr = new LspRange(new LspPosition(position.Line, tagStart), new LspPosition(position.Line, tagEnd));
                    return new LspHover(FormatComponentHover(target), hr);
                }
            }

            if (!IsInsideBracesOnLine(lineText, col) &&
                TryFindEnclosingOpenTag(buffer.Text, ast.TemplateSpan.StartOffset, offset, out var enclosingTag) &&
                WowTemplateElement.IsPascalCaseComponentTag(enclosingTag) &&
                TryExtractIdentifierAt(lineText, col, out var attrName, out var aStart, out var aEnd))
            {
                var target = _workspace.ResolveComponent(indexed, enclosingTag);
                if (target is not null)
                {
                    for (var i = 0; i < target.Params.Count; i++)
                    {
                        var p = target.Params[i];
                        if (string.Equals(p.Name, attrName, StringComparison.Ordinal))
                        {
                            var hr = new LspRange(new LspPosition(position.Line, aStart), new LspPosition(position.Line, aEnd));
                            var defStr = string.IsNullOrEmpty(p.DefaultExpression) ? string.Empty : $" = {p.DefaultExpression}";
                            return new LspHover($"**Component Parameter** `{target.ComponentName}.{p.Name}`\n\n```csharp\n@param {p.TypeName} {p.Name}{defStr}\n```", hr);
                        }
                    }
                }
            }
        }

        // 6. Local C# symbols (@param, <script> members, @for loop vars) or workspace component types
        if (TryExtractIdentifierAt(lineText, col, out var ident, out var idStart, out var idEnd))
        {
            var hr = new LspRange(new LspPosition(position.Line, idStart), new LspPosition(position.Line, idEnd));

            for (var i = 0; i < indexed.LoopVariables.Count; i++)
            {
                var lv = indexed.LoopVariables[i];
                if (offset >= lv.ScopeStartOffset && offset <= lv.ScopeEndOffset &&
                    string.Equals(lv.Name, ident, StringComparison.Ordinal))
                {
                    var desc = lv.IsIndex
                        ? $"**Loop Index Variable** `int {lv.Name}`"
                        : $"**Loop Item Variable** `{lv.Name}` from `{lv.SourceExpression}`";
                    return new LspHover(desc, hr);
                }
            }

            for (var i = 0; i < indexed.Params.Count; i++)
            {
                var p = indexed.Params[i];
                if (string.Equals(p.Name, ident, StringComparison.Ordinal))
                {
                    var defStr = string.IsNullOrEmpty(p.DefaultExpression) ? string.Empty : $" = {p.DefaultExpression}";
                    return new LspHover($"**Component `@param`** `{p.Name}`\n\n```csharp\npublic {p.TypeName} {p.Name}{defStr};\n```\n\nBacked by a mount-scoped reactive `Signal<{p.TypeName}>`.", hr);
                }
            }

            var matchedMember = CSharpCompletionEngine.ResolveMemberInEnclosingScope(indexed, ident, offset);
            if (matchedMember is not null)
            {
                var ownerTag = string.IsNullOrEmpty(matchedMember.OwnerTypeName)
                    ? "`<script>`"
                    : $"`{matchedMember.OwnerTypeName}`";
                return new LspHover($"**WowUI {ownerTag} {matchedMember.Kind}** `{matchedMember.Name}`\n\n```csharp\n{matchedMember.Signature}\n```", hr);
            }

            if (WowTemplateElement.IsPascalCaseComponentTag(ident))
            {
                var target = _workspace.ResolveComponent(indexed, ident);
                if (target is not null)
                {
                    return new LspHover(FormatComponentHover(target), hr);
                }
            }
        }

        return null;
    }

    // =========================================================================
    // Internal parsing & indexing pipeline
    // =========================================================================

    private List<LspDiagnostic> ParseAndStore(string uri, IncrementalTextBuffer buffer)
    {
        var filePath = WorkspaceSymbolIndex.TryToLocalPath(uri) ?? uri;
        var ast = WowUiParser.Parse(filePath, buffer.Text);
        var indexed = _workspace.IndexDocument(uri, buffer, ast);
        _documents[uri] = new OpenDocumentState(uri, buffer, ast, indexed);
        return ConvertDiagnostics(ast);
    }

    private List<LspDiagnostic> ReparseExisting(OpenDocumentState state)
    {
        var filePath = WorkspaceSymbolIndex.TryToLocalPath(state.Uri) ?? state.Uri;
        var ast = WowUiParser.Parse(filePath, state.Buffer.Text);
        state.Ast = ast;
        state.Indexed = _workspace.IndexDocument(state.Uri, state.Buffer, ast);
        state.CachedProjection = null;
        return ConvertDiagnostics(ast);
    }

    private static List<LspDiagnostic> ConvertDiagnostics(WowUiDocument ast)
    {
        var list = new List<LspDiagnostic>(ast.Diagnostics.Count);
        for (var i = 0; i < ast.Diagnostics.Count; i++)
        {
            var d = ast.Diagnostics[i];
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
                sev,
                d.Code,
                "wowui",
                d.Message));
        }
        return list;
    }

    // =========================================================================
    // Context-aware completion builders
    // =========================================================================

    private static bool TryGetStyleHeaderCompletion(string lineText, int col, out IReadOnlyList<LspCompletionItem> items)
    {
        items = [];
        var openIdx = lineText.IndexOf("<style", StringComparison.OrdinalIgnoreCase);
        if (openIdx < 0 || col <= openIdx) return false;
        var closeBracket = lineText.IndexOf('>', openIdx);
        if (closeBracket >= 0 && col > closeBracket) return false;

        var before = lineText.Substring(openIdx, col - openIdx);
        if (IsInsideAttributeQuotes(before, "token"))
        {
            items = StyleTokenTypeCompletions;
            return true;
        }
        if (IsInsideAttributeQuotes(before, "lang"))
        {
            items =
            [
                new LspCompletionItem("less", LspCompletionItemKind.Value, "Compile-time LESS preprocessor (variables, nesting, mixins, color functions)"),
                new LspCompletionItem("css", LspCompletionItemKind.Value, "Standard WowUI Token-CSS")
            ];
            return true;
        }

        items =
        [
            new LspCompletionItem("scoped", LspCompletionItemKind.Property, "Isolate CSS rules to this component's ComponentStyleKey scope"),
            new LspCompletionItem("lang=\"less\"", LspCompletionItemKind.Property, "Enable compile-time LESS preprocessor", "lang=\"less\""),
            new LspCompletionItem("token=\"AliasToken\"", LspCompletionItemKind.Property, "Bind style block to a specific Design Token struct", "token=\"AliasToken\"")
        ];
        return true;
    }

    private static List<LspCompletionItem> GetStyleCompletions(OpenDocumentState state, int offset, string prefix)
    {
        var indexed = state.Indexed;
        var isLess = string.Equals(indexed.StyleLang, "less", StringComparison.OrdinalIgnoreCase);

        // 1. Inside {token. ...} or token. ...
        if (TryParseTokenChainBeforeCursor(prefix, out var tokenParentPath, out var afterDot, out var insideBraces))
        {
            return BuildTokenCompletionItems(indexed.StyleTokenType, tokenParentPath, afterDot, insideBraces);
        }

        // 2. LESS @variable reference
        if (isLess && IsCompletingLessVariable(prefix))
        {
            var varItems = new List<LspCompletionItem>(indexed.LessVariables.Count);
            var seen = new HashSet<string>(StringComparer.Ordinal);
            for (var i = 0; i < indexed.LessVariables.Count; i++)
            {
                var v = indexed.LessVariables[i];
                if (offset >= v.ScopeStartOffset && offset <= v.ScopeEndOffset && seen.Add(v.Name))
                {
                    varItems.Add(new LspCompletionItem(v.Name, LspCompletionItemKind.Variable, $"LESS variable = {v.RawValue}"));
                }
            }
            if (varItems.Count > 0) return varItems;
        }

        // 2b. CSS pseudo-class selector context (e.g. `.btn:|`, `&:h|`)
        if (IsCompletingCssPseudoClass(prefix))
        {
            return [.. CssPseudoClassCompletions];
        }

        // 3. CSS property value context ("prop-name: ...")
        if (TryExtractCssPropertyBeforeColon(prefix, out var propName))
        {
            var valueItems = new List<LspCompletionItem>(64);
            if (CssValueCatalog.TryGet(propName, out var meta) && meta is not null)
            {
                for (var i = 0; i < meta.KeywordValues.Count; i++)
                {
                    valueItems.Add(new LspCompletionItem(
                        meta.KeywordValues[i],
                        LspCompletionItemKind.Enum,
                        $"{meta.Name} keyword value",
                        SortText: "0_" + meta.KeywordValues[i]));
                }
            }

            if (isLess)
            {
                valueItems.AddRange(LessFunctionCompletions);
                AddInScopeLessVariables(indexed, offset, valueItems);
            }

            AppendScopedTokenCompletions(indexed.StyleTokenType, valueItems, afterDot: false, insideBraces: false);
            return valueItems;
        }

        // 4. CSS property name / selector / mixin context
        var list = new List<LspCompletionItem>(CssPropertyCompletions.Length + 64);
        if (isLess)
        {
            AddInScopeLessMixins(indexed, offset, list);
            AddInScopeLessVariables(indexed, offset, list);
            list.AddRange(LessFunctionCompletions);
            list.AddRange(LessSelectorCompletions);
        }
        list.AddRange(CssPropertyCompletions);
        AppendScopedTokenCompletions(indexed.StyleTokenType, list, afterDot: false, insideBraces: false);
        return list;
    }

    private static List<LspCompletionItem> BuildTokenCompletionItems(
        string rootTokenType,
        string? parentPath,
        bool afterDot,
        bool insideBraces)
    {
        var list = new List<LspCompletionItem>(180);
        var members = DesignTokenCatalog.GetMembersAtPath(rootTokenType, parentPath, out var targetType);
        var pathPrefix = string.IsNullOrEmpty(parentPath) ? "token." : $"token.{parentPath}.";

        for (var i = 0; i < members.Count; i++)
        {
            var m = members[i];
            var label = pathPrefix + m.Name;
            var kind = m.ValueKind switch
            {
                DesignTokenValueKind.Color => LspCompletionItemKind.Color,
                DesignTokenValueKind.Composite => LspCompletionItemKind.Property,
                _ => LspCompletionItemKind.Value
            };
            var insertText = afterDot
                ? m.Name
                : (insideBraces ? label : "{" + label + "}");
            var filterText = afterDot ? m.Name : label;
            var owner = targetType?.TypeName ?? m.OwnerTypeName;
            list.Add(new LspCompletionItem(
                label,
                kind,
                $"{owner}.{m.Name} ({m.TypeName}) — {m.Description}",
                InsertText: insertText,
                FilterText: filterText,
                SortText: "1_" + m.Name));
        }

        return list;
    }

    private static void AppendScopedTokenCompletions(
        string rootTokenType,
        List<LspCompletionItem> target,
        bool afterDot,
        bool insideBraces)
    {
        var direct = BuildTokenCompletionItems(rootTokenType, parentPath: null, afterDot, insideBraces);
        target.AddRange(direct);

        // If the <style token="ButtonToken"> is a ComponentToken, also surface AliasToken shortcuts (token.Alias.*)
        if (DesignTokenCatalog.TryGetTokenType(rootTokenType, out var meta) &&
            meta is not null &&
            meta.Tier == DesignTokenTier.Component &&
            !string.IsNullOrEmpty(meta.ParentPropertyName))
        {
            var aliasMembers = BuildTokenCompletionItems(rootTokenType, meta.ParentPropertyName, afterDot, insideBraces);
            target.AddRange(aliasMembers);
        }
    }

    private List<LspCompletionItem> GetTemplateCompletions(OpenDocumentState state, int offset, string prefix)
    {
        var indexed = state.Indexed;

        // 1. Inside { ... } or control flow condition (@if (...), @for (...), @switch (...))
        if (IsInsideTemplateExpression(prefix))
        {
            return CSharpCompletionEngine.GetTemplateExpressionCompletions(_workspace, indexed, offset, prefix);
        }

        // 1b. Typing a template control-flow directive name (`@if`, `@for`, `@switch`, ...)
        if (IsTypingDirectiveName(prefix))
        {
            return [.. TemplateDirectiveCompletions];
        }

        // 2. Inside an open tag's attribute area: <TagName |
        if (TryFindEnclosingOpenTag(state.Buffer.Text, state.Ast.TemplateSpan.StartOffset, offset, out var tagName) &&
            IsInAttributePosition(prefix, tagName))
        {
            var attrItems = new List<LspCompletionItem>(TemplateAttributeCompletions.Length + 16);
            if (WowTemplateElement.IsPascalCaseComponentTag(tagName))
            {
                var target = _workspace.ResolveComponent(indexed, tagName);
                if (target is not null)
                {
                    for (var i = 0; i < target.Params.Count; i++)
                    {
                        var p = target.Params[i];
                        var defStr = string.IsNullOrEmpty(p.DefaultExpression) ? string.Empty : $" = {p.DefaultExpression}";
                        var insert = string.Equals(p.TypeName, "bool", StringComparison.Ordinal)
                            ? p.Name
                            : $"{p.Name}=";
                        attrItems.Add(new LspCompletionItem(
                            p.Name,
                            LspCompletionItemKind.Property,
                            $"{target.ComponentName} @param {p.TypeName} {p.Name}{defStr}",
                            InsertText: insert,
                            SortText: "0_" + p.Name));
                    }
                }
            }
            else if (string.Equals(tagName, "slot", StringComparison.Ordinal))
            {
                attrItems.Add(new LspCompletionItem("name", LspCompletionItemKind.Property, "Named slot identifier", "name=\"\""));
            }

            attrItems.AddRange(TemplateAttributeCompletions);
            return attrItems;
        }

        // 3. Tag / template body context (avoid double '<<Tag' when cursor already follows '<')
        var afterAngle = IsAfterOpenAngleBracket(prefix);
        return BuildTemplateBodyCompletions(state, includeAttributes: !afterAngle, afterOpenAngleBracket: afterAngle);
    }

    private List<LspCompletionItem> BuildTemplateBodyCompletions(
        OpenDocumentState state,
        bool includeAttributes,
        bool afterOpenAngleBracket = false)
    {
        var indexed = state.Indexed;
        var ast = state.Ast;
        var items = new List<LspCompletionItem>(64);
        var seenTags = new HashSet<string>(StringComparer.Ordinal);

        // @import aliases declared in this file
        for (var i = 0; i < ast.Imports.Count; i++)
        {
            var imp = ast.Imports[i];
            if (imp.IsAlias && !string.IsNullOrEmpty(imp.Alias) && seenTags.Add(imp.Alias!))
            {
                var target = _workspace.ResolveComponent(indexed, imp.Alias!);
                var detail = target is not null
                    ? $"Imported WowUI component ({imp.Target}) — {FormatParamSummary(target)}"
                    : $"Imported WowUI component ({imp.Target})";
                var insert = afterOpenAngleBracket ? imp.Alias! : $"<{imp.Alias} />";
                items.Add(new LspCompletionItem(imp.Alias!, LspCompletionItemKind.Class, detail, insert, SortText: "0_" + imp.Alias));
            }
        }

        // All workspace PascalCase custom components
        foreach (var comp in _workspace.AllDocuments)
        {
            if (string.IsNullOrEmpty(comp.ComponentName) || !WowTemplateElement.IsPascalCaseComponentTag(comp.ComponentName))
            {
                continue;
            }
            if (!seenTags.Add(comp.ComponentName)) continue;

            var insert = afterOpenAngleBracket ? comp.ComponentName : $"<{comp.ComponentName} />";
            items.Add(new LspCompletionItem(
                comp.ComponentName,
                LspCompletionItemKind.Class,
                $"WowUI component ({comp.FullName}) — {FormatParamSummary(comp)}",
                insert,
                SortText: "1_" + comp.ComponentName));
        }

        items.AddRange(TemplateTagCompletions);
        if (includeAttributes)
        {
            items.AddRange(TemplateAttributeCompletions);
        }

        return items;
    }

    private static void AddInScopeLessVariables(IndexedWowDocument indexed, int offset, List<LspCompletionItem> target)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        for (var i = 0; i < indexed.LessVariables.Count; i++)
        {
            var v = indexed.LessVariables[i];
            if (offset >= v.ScopeStartOffset && offset <= v.ScopeEndOffset && seen.Add(v.Name))
            {
                target.Add(new LspCompletionItem(v.Name, LspCompletionItemKind.Variable, $"LESS variable = {v.RawValue}", SortText: "0_" + v.Name));
            }
        }
    }

    private static void AddInScopeLessMixins(IndexedWowDocument indexed, int offset, List<LspCompletionItem> target)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        for (var i = 0; i < indexed.LessMixins.Count; i++)
        {
            var m = indexed.LessMixins[i];
            if (offset >= m.ScopeStartOffset && offset <= m.ScopeEndOffset && seen.Add(m.Name))
            {
                var insert = string.IsNullOrEmpty(m.ParametersRaw) ? $"{m.Name}();" : $"{m.Name}(";
                target.Add(new LspCompletionItem(
                    m.Name,
                    LspCompletionItemKind.Function,
                    $"LESS mixin {m.Name}({m.ParametersRaw})",
                    InsertText: insert,
                    SortText: "0_" + m.Name));
            }
        }
    }

    // =========================================================================
    // Definition & DocumentSymbol helpers
    // =========================================================================

    private static LspLocation? ResolveLocalCSharpDefinition(OpenDocumentState state, string ident, int offset)
    {
        var indexed = state.Indexed;
        for (var i = indexed.LoopVariables.Count - 1; i >= 0; i--)
        {
            var lv = indexed.LoopVariables[i];
            if (offset >= lv.ScopeStartOffset && offset <= lv.ScopeEndOffset &&
                string.Equals(lv.Name, ident, StringComparison.Ordinal))
            {
                return new LspLocation(state.Uri, lv.NameRange);
            }
        }

        for (var i = 0; i < indexed.Params.Count; i++)
        {
            if (string.Equals(indexed.Params[i].Name, ident, StringComparison.Ordinal))
            {
                return new LspLocation(state.Uri, indexed.Params[i].NameRange);
            }
        }

        var matched = CSharpCompletionEngine.ResolveMemberInEnclosingScope(indexed, ident, offset);
        if (matched is not null)
        {
            return new LspLocation(state.Uri, matched.NameRange);
        }

        return null;
    }

    private static IndexedLessVariable? ResolveLessVariable(IndexedWowDocument indexed, string name, int offset)
    {
        IndexedLessVariable? best = null;
        var bestScopeSize = int.MaxValue;
        for (var i = 0; i < indexed.LessVariables.Count; i++)
        {
            var v = indexed.LessVariables[i];
            if (!string.Equals(v.Name, name, StringComparison.Ordinal)) continue;
            if (offset >= v.ScopeStartOffset && offset <= v.ScopeEndOffset)
            {
                var scopeSize = v.ScopeEndOffset - v.ScopeStartOffset;
                if (scopeSize <= bestScopeSize)
                {
                    bestScopeSize = scopeSize;
                    best = v;
                }
            }
            else if (best is null)
            {
                best = v;
            }
        }
        return best;
    }

    private static IndexedLessMixin? ResolveLessMixin(IndexedWowDocument indexed, string name, int offset)
    {
        IndexedLessMixin? best = null;
        var bestScopeSize = int.MaxValue;
        for (var i = 0; i < indexed.LessMixins.Count; i++)
        {
            var m = indexed.LessMixins[i];
            if (!string.Equals(m.Name, name, StringComparison.Ordinal)) continue;
            if (offset >= m.ScopeStartOffset && offset <= m.ScopeEndOffset)
            {
                var scopeSize = m.ScopeEndOffset - m.ScopeStartOffset;
                if (scopeSize <= bestScopeSize)
                {
                    bestScopeSize = scopeSize;
                    best = m;
                }
            }
            else if (best is null)
            {
                best = m;
            }
        }
        return best;
    }

    private static List<LspDocumentSymbol> BuildTemplateSymbols(
        IncrementalTextBuffer buffer,
        List<WowTemplateNode> nodes,
        LspRange parentRange)
    {
        var result = new List<LspDocumentSymbol>();
        for (var i = 0; i < nodes.Count; i++)
        {
            switch (nodes[i])
            {
                case WowTemplateElement elem:
                {
                    var full = ClampSelectionRange(parentRange, buffer.GetRange(elem.Span.StartOffset, elem.Span.Length));
                    var sel = !elem.TagSpan.IsEmpty
                        ? ClampSelectionRange(full, buffer.GetRange(elem.TagSpan.StartOffset, elem.TagSpan.Length))
                        : FirstLineRange(full);
                    var children = BuildTemplateSymbols(buffer, elem.ChildNodes, full);
                    elem.Attributes.TryGetValue("class", out var cls);
                    var label = string.IsNullOrEmpty(cls) ? $"<{elem.Tag}>" : $"<{elem.Tag}.{cls.Split(' ')[0]}>";
                    var kind = elem.IsCustomComponent ? LspSymbolKind.Class : LspSymbolKind.Field;
                    result.Add(new LspDocumentSymbol(label, elem.IsCustomComponent ? "component" : null, kind, full, sel, children.Count > 0 ? children : null));
                    break;
                }
                case WowSlotNode slot:
                {
                    var full = ClampSelectionRange(parentRange, buffer.GetRange(slot.Span.StartOffset, slot.Span.Length));
                    var sel = ClampSelectionRange(full, buffer.GetRange(slot.TagSpan.StartOffset, slot.TagSpan.Length));
                    var name = string.IsNullOrEmpty(slot.Name) ? "<slot>" : $"<slot name=\"{slot.Name}\">";
                    result.Add(new LspDocumentSymbol(name, "slot", LspSymbolKind.Property, full, sel));
                    break;
                }
                case WowIfNode ifNode:
                {
                    var full = ClampSelectionRange(parentRange, buffer.GetRange(ifNode.Span.StartOffset, ifNode.Span.Length));
                    var children = new List<LspDocumentSymbol>();
                    for (var b = 0; b < ifNode.Branches.Count; b++)
                    {
                        children.AddRange(BuildTemplateSymbols(buffer, ifNode.Branches[b].Body, full));
                    }
                    var cond = ifNode.Branches.Count > 0 ? ifNode.Branches[0].Condition : null;
                    result.Add(new LspDocumentSymbol("@if", cond, LspSymbolKind.Constant, full, FirstLineRange(full), children.Count > 0 ? children : null));
                    break;
                }
                case WowForNode forNode:
                {
                    var full = ClampSelectionRange(parentRange, buffer.GetRange(forNode.Span.StartOffset, forNode.Span.Length));
                    var children = BuildTemplateSymbols(buffer, forNode.Body, full);
                    result.Add(new LspDocumentSymbol($"@for ({forNode.ItemVariable})", $"in {forNode.SourceExpression}", LspSymbolKind.Constant, full, FirstLineRange(full), children.Count > 0 ? children : null));
                    break;
                }
                case WowSwitchNode switchNode:
                {
                    var full = ClampSelectionRange(parentRange, buffer.GetRange(switchNode.Span.StartOffset, switchNode.Span.Length));
                    var children = new List<LspDocumentSymbol>();
                    for (var c = 0; c < switchNode.Cases.Count; c++)
                    {
                        children.AddRange(BuildTemplateSymbols(buffer, switchNode.Cases[c].Body, full));
                    }
                    result.Add(new LspDocumentSymbol("@switch", switchNode.Expression, LspSymbolKind.Constant, full, FirstLineRange(full), children.Count > 0 ? children : null));
                    break;
                }
            }
        }
        return result;
    }

    private static LspRange FirstLineRange(LspRange range)
        => new(range.Start, range.Start);

    private static LspRange ClampSelectionRange(LspRange outer, LspRange inner)
    {
        var start = ComparePos(inner.Start, outer.Start) < 0 ? outer.Start
            : (ComparePos(inner.Start, outer.End) > 0 ? outer.End : inner.Start);
        var end = ComparePos(inner.End, start) < 0 ? start
            : (ComparePos(inner.End, outer.End) > 0 ? outer.End : inner.End);
        return new LspRange(start, end);
    }

    private static int ComparePos(LspPosition a, LspPosition b)
        => a.Line != b.Line ? a.Line.CompareTo(b.Line) : a.Character.CompareTo(b.Character);

    private static string FormatComponentHover(IndexedWowDocument target)
    {
        var sb = new StringBuilder(256);
        sb.Append("**WowUI Component** `").Append(target.FullName).Append("`\n\n");
        sb.Append("- **File**: `").Append(Path.GetFileName(target.FilePath)).Append("`\n");
        if (target.Params.Count > 0)
        {
            sb.Append("- **Parameters**:\n");
            for (var i = 0; i < target.Params.Count; i++)
            {
                var p = target.Params[i];
                sb.Append("  - `").Append(p.TypeName).Append(' ').Append(p.Name);
                if (!string.IsNullOrEmpty(p.DefaultExpression))
                {
                    sb.Append(" = ").Append(p.DefaultExpression);
                }
                sb.Append("`\n");
            }
        }
        if (target.Slots.Count > 0)
        {
            var slotLabels = new List<string>(target.Slots.Count);
            for (var i = 0; i < target.Slots.Count; i++)
            {
                slotLabels.Add(string.IsNullOrEmpty(target.Slots[i].Name) ? "default" : target.Slots[i].Name!);
            }
            sb.Append("- **Slots**: `").Append(string.Join("`, `", slotLabels)).Append("`\n");
        }
        return sb.ToString().TrimEnd();
    }

    private static string FormatParamSummary(IndexedWowDocument comp)
    {
        if (comp.Params.Count == 0) return "no @param props";
        var parts = new string[Math.Min(comp.Params.Count, 4)];
        for (var i = 0; i < parts.Length; i++)
        {
            parts[i] = $"{comp.Params[i].Name}: {comp.Params[i].TypeName}";
        }
        var suffix = comp.Params.Count > 4 ? ", ..." : string.Empty;
        return $"props({string.Join(", ", parts)}{suffix})";
    }

    // =========================================================================
    // Text/cursor context analysis helpers (zero regex allocations on hot paths)
    // =========================================================================

    private static bool IsInsideStyleSection(string source, WowUiDocument ast, int offset)
    {
        if (!ast.StyleSpan.IsEmpty)
        {
            return offset >= ast.StyleSpan.StartOffset && offset <= ast.StyleSpan.EndOffset;
        }
        return IsInsideRawTag(source, "<style", "</style>", offset);
    }

    private static bool IsInsideScriptSection(string source, WowUiDocument ast, int offset)
    {
        if (!ast.ScriptSpan.IsEmpty)
        {
            return offset >= ast.ScriptSpan.StartOffset && offset <= ast.ScriptSpan.EndOffset;
        }
        return IsInsideRawTag(source, "<script", "</script>", offset);
    }

    private static bool IsInsideTemplateSection(string source, WowUiDocument ast, int offset)
    {
        if (!ast.TemplateSpan.IsEmpty)
        {
            return offset >= ast.TemplateSpan.StartOffset && offset <= ast.TemplateSpan.EndOffset;
        }
        return IsInsideRawTag(source, "<template", "</template>", offset);
    }

    private static bool IsInsideRawTag(string source, string openTag, string closeTag, int offset)
    {
        var tagIdx = source.IndexOf(openTag, StringComparison.OrdinalIgnoreCase);
        if (tagIdx < 0) return false;
        var gt = source.IndexOf('>', tagIdx);
        if (gt < 0 || offset <= gt) return false;
        var closeIdx = source.IndexOf(closeTag, gt + 1, StringComparison.OrdinalIgnoreCase);
        return closeIdx < 0 || offset <= closeIdx;
    }

    private static bool IsTypingDirectiveName(string prefix)
    {
        var trimmed = prefix.TrimStart();
        if (trimmed.Length == 0 || trimmed[0] != '@') return false;
        for (var i = 1; i < trimmed.Length; i++)
        {
            if (!WorkspaceSymbolIndex.IsIdentPart(trimmed[i])) return false;
        }
        return true;
    }

    private static bool IsAfterOpenAngleBracket(string prefix)
    {
        var lt = prefix.LastIndexOf('<');
        if (lt < 0) return false;
        for (var i = lt + 1; i < prefix.Length; i++)
        {
            var c = prefix[i];
            if (!(WorkspaceSymbolIndex.IsIdentPart(c) || c == '-' || c == '.')) return false;
        }
        return true;
    }

    private static bool IsCompletingCssPseudoClass(string prefix)
    {
        var pos = prefix.Length;
        while (pos > 0 && (WorkspaceSymbolIndex.IsIdentPart(prefix[pos - 1]) || prefix[pos - 1] == '-'))
        {
            pos--;
        }
        if (pos <= 0 || prefix[pos - 1] != ':') return false;

        var beforeColon = pos - 2;
        if (beforeColon >= 0 && prefix[beforeColon] == ':') beforeColon--; // support ::before
        if (beforeColon < 0) return false;
        var ch = prefix[beforeColon];
        if (ch == '&' || ch == ']') return true;
        if (!(WorkspaceSymbolIndex.IsIdentPart(ch) || ch == '-')) return false;

        // Walk back to start of the token before ':' to distinguish `.cls:` / `#id:` / `button:` from CSS properties like `display:`.
        var tokStart = beforeColon;
        while (tokStart > 0 && (WorkspaceSymbolIndex.IsIdentPart(prefix[tokStart - 1]) || prefix[tokStart - 1] == '-' || prefix[tokStart - 1] == '.' || prefix[tokStart - 1] == '#'))
        {
            tokStart--;
        }
        var token = prefix.Substring(tokStart, beforeColon - tokStart + 1);
        if (token.StartsWith('.') || token.StartsWith('#')) return true;

        // Plain identifier before ':': treat as CSS property value if it's a known CSS property, otherwise pseudo-class (e.g. `button:hover`).
        return !CssPropertyCatalog.AllSupportedPropertyNames.Contains(token, StringComparer.OrdinalIgnoreCase);
    }

    private static bool IsInsideAttributeQuotes(string tagHeaderBeforeCursor, string attrName)
    {
        var idx = tagHeaderBeforeCursor.IndexOf(attrName, StringComparison.OrdinalIgnoreCase);
        if (idx < 0) return false;
        var pos = idx + attrName.Length;
        while (pos < tagHeaderBeforeCursor.Length && char.IsWhiteSpace(tagHeaderBeforeCursor[pos])) pos++;
        if (pos >= tagHeaderBeforeCursor.Length || tagHeaderBeforeCursor[pos] != '=') return false;
        pos++;
        while (pos < tagHeaderBeforeCursor.Length && char.IsWhiteSpace(tagHeaderBeforeCursor[pos])) pos++;
        if (pos >= tagHeaderBeforeCursor.Length) return false;
        var quote = tagHeaderBeforeCursor[pos];
        if (quote != '"' && quote != '\'') return false;
        // True if no closing quote appears before cursor
        return tagHeaderBeforeCursor.IndexOf(quote, pos + 1) < 0;
    }

    private static bool TryParseTokenChainBeforeCursor(
        string prefix,
        out string? parentPath,
        out bool afterDot,
        out bool insideBraces)
    {
        parentPath = null;
        afterDot = false;
        insideBraces = false;

        // Scan backwards over identifier characters and dots
        var end = prefix.Length;
        var start = end;
        while (start > 0 && (WorkspaceSymbolIndex.IsIdentPart(prefix[start - 1]) || prefix[start - 1] == '.'))
        {
            start--;
        }

        if (start == end) return false;
        var chain = prefix.Substring(start, end - start);
        if (start > 0 && WorkspaceSymbolIndex.IsIdentPart(prefix[start - 1]))
        {
            return false;
        }

        if (!chain.StartsWith("token.", StringComparison.Ordinal))
        {
            return false;
        }

        afterDot = true;
        insideBraces = IsInsideUnclosedBrace(prefix, start);

        var afterToken = chain.Substring("token.".Length);
        var lastDot = afterToken.LastIndexOf('.');
        if (lastDot >= 0)
        {
            parentPath = afterToken.Substring(0, lastDot);
        }
        return true;
    }

    private static bool IsInsideUnclosedBrace(string prefix, int stopExclusive)
    {
        var depth = 0;
        for (var i = 0; i < stopExclusive && i < prefix.Length; i++)
        {
            if (prefix[i] == '{') depth++;
            else if (prefix[i] == '}' && depth > 0) depth--;
        }
        return depth > 0;
    }

    private static bool IsCompletingLessVariable(string prefix)
    {
        var i = prefix.Length - 1;
        while (i >= 0 && WorkspaceSymbolIndex.IsLessIdentPart(prefix[i])) i--;
        if (i >= 0 && prefix[i] == '@') return true;
        if (i >= 1 && prefix[i] == '{' && prefix[i - 1] == '@') return true;
        return false;
    }

    private static bool TryExtractCssPropertyBeforeColon(string prefix, out string propName)
    {
        propName = string.Empty;
        // Find the last ':' after the last '{' or ';'
        var segmentStart = Math.Max(prefix.LastIndexOf('{'), prefix.LastIndexOf(';'));
        var segment = segmentStart >= 0 ? prefix.Substring(segmentStart + 1) : prefix;
        var colon = segment.IndexOf(':');
        if (colon < 0) return false;

        var candidate = segment.Substring(0, colon).Trim();
        if (candidate.Length == 0 || candidate[0] == '@' || candidate[0] == '&' || candidate[0] == '.')
        {
            return false;
        }

        for (var i = 0; i < candidate.Length; i++)
        {
            var c = candidate[i];
            if (!((c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z') || c == '-'))
            {
                return false;
            }
        }

        propName = candidate.ToLowerInvariant();
        return true;
    }

    private static bool IsInsideTemplateExpression(string prefix)
    {
        // Inside unclosed { ... }
        if (IsInsideUnclosedBrace(prefix, prefix.Length)) return true;

        // Inside @if (...) / @for (...) / @switch (...)
        var trimmed = prefix.TrimStart();
        if (trimmed.StartsWith("@if", StringComparison.Ordinal) ||
            trimmed.StartsWith("@else if", StringComparison.Ordinal) ||
            trimmed.StartsWith("@for", StringComparison.Ordinal) ||
            trimmed.StartsWith("@switch", StringComparison.Ordinal))
        {
            var openParens = 0;
            for (var i = 0; i < trimmed.Length; i++)
            {
                if (trimmed[i] == '(') openParens++;
                else if (trimmed[i] == ')' && openParens > 0) openParens--;
            }
            if (openParens > 0) return true;
        }

        return false;
    }

    private static bool IsInAttributePosition(string prefix, string tagName)
    {
        var lastLt = prefix.LastIndexOf('<');
        if (lastLt < 0) return true; // Multiline opening tag
        var afterLt = prefix.Substring(lastLt + 1);
        if (afterLt.Contains('>')) return false;
        if (afterLt.StartsWith('/')) return false;
        return afterLt.Length > tagName.Length && char.IsWhiteSpace(afterLt[tagName.Length]);
    }

    private static bool TryFindEnclosingOpenTag(string source, int templateStart, int offset, out string tagName)
    {
        tagName = string.Empty;
        var pos = Math.Min(offset - 1, source.Length - 1);
        var braceDepth = 0;
        while (pos >= templateStart)
        {
            var c = source[pos];
            if (c == '}') braceDepth++;
            else if (c == '{' && braceDepth > 0) braceDepth--;
            else if (braceDepth == 0)
            {
                if (c == '>') return false;
                if (c == '<')
                {
                    var nameStart = pos + 1;
                    if (nameStart >= source.Length || source[nameStart] == '/' || source[nameStart] == '!')
                    {
                        return false;
                    }
                    var nameEnd = nameStart;
                    while (nameEnd < source.Length && (WorkspaceSymbolIndex.IsIdentPart(source[nameEnd]) || source[nameEnd] == '-' || source[nameEnd] == '.'))
                    {
                        nameEnd++;
                    }
                    if (nameEnd > nameStart)
                    {
                        tagName = source.Substring(nameStart, nameEnd - nameStart);
                        return true;
                    }
                    return false;
                }
            }
            pos--;
        }
        return false;
    }

    private static bool IsInsideBracesOnLine(string lineText, int col)
        => IsInsideUnclosedBrace(lineText, col);

    private static bool TryExtractTagNameAt(string lineText, int col, out string tagName, out int start, out int end)
    {
        tagName = string.Empty;
        start = end = 0;
        if (lineText.Length == 0) return false;

        var probe = Math.Min(col, lineText.Length - 1);
        if (probe > 0 && !IsTagChar(lineText[probe]) && IsTagChar(lineText[probe - 1]))
        {
            probe--;
        }
        if (!IsTagChar(lineText[probe])) return false;

        start = probe;
        while (start > 0 && IsTagChar(lineText[start - 1])) start--;
        end = probe + 1;
        while (end < lineText.Length && IsTagChar(lineText[end])) end++;

        // Must be immediately preceded by '<' or '</'
        var isOpen = start >= 1 && lineText[start - 1] == '<';
        var isClose = start >= 2 && lineText[start - 1] == '/' && lineText[start - 2] == '<';
        if (!isOpen && !isClose) return false;

        tagName = lineText.Substring(start, end - start);
        return tagName.Length > 0;
    }

    private static bool IsTagChar(char c)
        => char.IsLetterOrDigit(c) || c == '_' || c == '-' || c == '.';

    private static bool TryExtractIdentifierAt(string lineText, int col, out string ident, out int start, out int end)
    {
        ident = string.Empty;
        start = end = 0;
        if (lineText.Length == 0) return false;

        var probe = Math.Min(col, lineText.Length - 1);
        if (probe > 0 && !WorkspaceSymbolIndex.IsIdentPart(lineText[probe]) && WorkspaceSymbolIndex.IsIdentPart(lineText[probe - 1]))
        {
            probe--;
        }
        if (!WorkspaceSymbolIndex.IsIdentPart(lineText[probe])) return false;

        start = probe;
        while (start > 0 && WorkspaceSymbolIndex.IsIdentPart(lineText[start - 1])) start--;
        end = probe + 1;
        while (end < lineText.Length && WorkspaceSymbolIndex.IsIdentPart(lineText[end])) end++;

        if (!WorkspaceSymbolIndex.IsIdentStart(lineText[start])) return false;
        ident = lineText.Substring(start, end - start);
        return ident.Length > 0;
    }

    private static bool TryExtractCssWordAt(string lineText, int col, out string word, out int start, out int end)
    {
        word = string.Empty;
        start = end = 0;
        if (lineText.Length == 0) return false;

        var probe = Math.Min(col, lineText.Length - 1);
        if (probe > 0 && !WorkspaceSymbolIndex.IsLessIdentPart(lineText[probe]) && WorkspaceSymbolIndex.IsLessIdentPart(lineText[probe - 1]))
        {
            probe--;
        }
        if (!WorkspaceSymbolIndex.IsLessIdentPart(lineText[probe])) return false;

        start = probe;
        while (start > 0 && WorkspaceSymbolIndex.IsLessIdentPart(lineText[start - 1])) start--;
        end = probe + 1;
        while (end < lineText.Length && WorkspaceSymbolIndex.IsLessIdentPart(lineText[end])) end++;

        word = lineText.Substring(start, end - start);
        return word.Length > 0;
    }

    private static bool TryExtractTokenPathAt(string lineText, int col, out string memberPath, out int start, out int end)
    {
        memberPath = string.Empty;
        start = end = 0;
        if (lineText.Length == 0) return false;

        var probe = Math.Min(col, lineText.Length - 1);
        if (probe > 0 && !(WorkspaceSymbolIndex.IsIdentPart(lineText[probe]) || lineText[probe] == '.') &&
            (WorkspaceSymbolIndex.IsIdentPart(lineText[probe - 1]) || lineText[probe - 1] == '.'))
        {
            probe--;
        }
        if (!(WorkspaceSymbolIndex.IsIdentPart(lineText[probe]) || lineText[probe] == '.')) return false;

        start = probe;
        while (start > 0 && (WorkspaceSymbolIndex.IsIdentPart(lineText[start - 1]) || lineText[start - 1] == '.')) start--;
        end = probe + 1;
        while (end < lineText.Length && (WorkspaceSymbolIndex.IsIdentPart(lineText[end]) || lineText[end] == '.')) end++;

        var full = lineText.Substring(start, end - start).TrimEnd('.');
        if (!full.StartsWith("token.", StringComparison.Ordinal)) return false;

        memberPath = full.Substring("token.".Length);
        return memberPath.Length > 0;
    }

    private static bool TryExtractLessVariableAt(string lineText, int col, out string varName, out int start, out int end)
    {
        varName = string.Empty;
        start = end = 0;
        if (lineText.Length == 0) return false;

        var probe = Math.Min(col, lineText.Length - 1);
        if (probe > 0 && !WorkspaceSymbolIndex.IsLessIdentPart(lineText[probe]) && lineText[probe] != '@' &&
            WorkspaceSymbolIndex.IsLessIdentPart(lineText[probe - 1]))
        {
            probe--;
        }

        if (lineText[probe] == '@')
        {
            start = probe;
            var nameStart = probe + 1;
            if (nameStart < lineText.Length && lineText[nameStart] == '{') nameStart++;
            end = nameStart;
            while (end < lineText.Length && WorkspaceSymbolIndex.IsLessIdentPart(lineText[end])) end++;
            if (end > nameStart)
            {
                varName = string.Concat("@", lineText.AsSpan(nameStart, end - nameStart));
                return true;
            }
            return false;
        }

        if (!WorkspaceSymbolIndex.IsLessIdentPart(lineText[probe])) return false;

        var s = probe;
        while (s > 0 && WorkspaceSymbolIndex.IsLessIdentPart(lineText[s - 1])) s--;
        var e = probe + 1;
        while (e < lineText.Length && WorkspaceSymbolIndex.IsLessIdentPart(lineText[e])) e++;

        if (s >= 1 && lineText[s - 1] == '@')
        {
            start = s - 1;
            end = e;
            varName = lineText.Substring(start, end - start);
            return true;
        }
        if (s >= 2 && lineText[s - 1] == '{' && lineText[s - 2] == '@')
        {
            start = s - 2;
            end = e < lineText.Length && lineText[e] == '}' ? e + 1 : e;
            varName = string.Concat("@", lineText.AsSpan(s, e - s));
            return true;
        }

        return false;
    }

    private static bool TryExtractLessMixinAt(string lineText, int col, out string mixinName, out int start, out int end)
    {
        mixinName = string.Empty;
        start = end = 0;
        if (lineText.Length == 0) return false;

        var probe = Math.Min(col, lineText.Length - 1);
        if (probe > 0 && !WorkspaceSymbolIndex.IsLessIdentPart(lineText[probe]) && lineText[probe] != '.' &&
            WorkspaceSymbolIndex.IsLessIdentPart(lineText[probe - 1]))
        {
            probe--;
        }

        int s, e;
        if (lineText[probe] == '.')
        {
            s = probe;
            e = probe + 1;
            while (e < lineText.Length && WorkspaceSymbolIndex.IsLessIdentPart(lineText[e])) e++;
        }
        else if (WorkspaceSymbolIndex.IsLessIdentPart(lineText[probe]))
        {
            s = probe;
            while (s > 0 && WorkspaceSymbolIndex.IsLessIdentPart(lineText[s - 1])) s--;
            if (s == 0 || lineText[s - 1] != '.') return false;
            s--;
            e = probe + 1;
            while (e < lineText.Length && WorkspaceSymbolIndex.IsLessIdentPart(lineText[e])) e++;
        }
        else
        {
            return false;
        }

        if (e - s <= 1) return false;
        start = s;
        end = e;
        mixinName = lineText.Substring(start, end - start);
        return true;
    }

    private static bool TryExtractDirectiveAt(string lineText, int col, out string dirName, out int start, out int end)
    {
        dirName = string.Empty;
        start = end = 0;
        if (lineText.Length == 0) return false;

        var probe = Math.Min(col, lineText.Length - 1);
        if (probe > 0 && !char.IsLetter(lineText[probe]) && lineText[probe] != '@' && char.IsLetter(lineText[probe - 1]))
        {
            probe--;
        }

        if (lineText[probe] == '@')
        {
            start = probe;
            end = probe + 1;
            while (end < lineText.Length && char.IsLetter(lineText[end])) end++;
            if (end > start + 1)
            {
                dirName = lineText.Substring(start, end - start);
                return true;
            }
            return false;
        }

        if (!char.IsLetter(lineText[probe])) return false;
        var s = probe;
        while (s > 0 && char.IsLetter(lineText[s - 1])) s--;
        if (s == 0 || lineText[s - 1] != '@') return false;
        var e = probe + 1;
        while (e < lineText.Length && char.IsLetter(lineText[e])) e++;
        start = s - 1;
        end = e;
        dirName = lineText.Substring(start, end - start);
        return true;
    }

    private static bool TryExtractQuotedAttributeValueAt(
        string lineText,
        int col,
        string attrName,
        out string value,
        out int start,
        out int end)
    {
        value = string.Empty;
        start = end = 0;
        var idx = lineText.IndexOf(attrName, StringComparison.OrdinalIgnoreCase);
        if (idx < 0) return false;
        var pos = idx + attrName.Length;
        while (pos < lineText.Length && char.IsWhiteSpace(lineText[pos])) pos++;
        if (pos >= lineText.Length || lineText[pos] != '=') return false;
        pos++;
        while (pos < lineText.Length && char.IsWhiteSpace(lineText[pos])) pos++;
        if (pos >= lineText.Length) return false;
        var q = lineText[pos];
        if (q != '"' && q != '\'') return false;
        var valStart = pos + 1;
        var valEnd = lineText.IndexOf(q, valStart);
        if (valEnd < 0) return false;
        if (col < valStart || col > valEnd) return false;
        start = valStart;
        end = valEnd;
        value = lineText.Substring(valStart, valEnd - valStart);
        return true;
    }
}
