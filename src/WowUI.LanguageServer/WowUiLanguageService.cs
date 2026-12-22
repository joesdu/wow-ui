using System.Globalization;
using System.Text;
using WowUI.Compiler.Core;

namespace WowUI.LanguageServer;

/// <summary>
/// Shared LSP v2 intelligence engine powering BOTH VS Code (<c>tooling/vscode-wowui</c>) and Visual Studio (<c>tooling/vs-wowui</c>).
/// Supports incremental UTF-16 synchronization (<c>textDocumentSync: 2</c>) across <c>.wowui</c>, <c>.cs</c>, <c>.css</c>, and <c>.less</c>,
/// bidirectional <c>.wowui</c> ↔ C# component interop, C+D <c>@component</c> syntax, multi-source stylesheets,
/// reverse references, fault-tolerant virtual C# projection (<c>wowui/projectedDocument</c>), and bidirectional source mapping
/// (<c>wowui/mapPosition</c>) with 100% Native AOT zero-reflection safety.
/// </summary>
public sealed class WowUiLanguageService
{
    private enum DocumentKind
    {
        WowUi = 0,
        CSharp = 1,
        Style = 2,
        Svg = 3
    }

    private sealed class OpenDocumentState
    {
        public string Uri { get; }
        public IncrementalTextBuffer Buffer { get; }
        public WowUiDocument Ast { get; set; }
        public IndexedWowDocument Indexed { get; set; }
        public WowUiProjectedDocument? CachedProjection { get; set; }
        public bool LastEditChangedPublicSurface { get; set; } = true;
        public bool LastEditChangedStyleLinks { get; set; } = true;

        public OpenDocumentState(string uri, IncrementalTextBuffer buffer, WowUiDocument ast, IndexedWowDocument indexed)
        {
            Uri = uri;
            Buffer = buffer;
            Ast = ast;
            Indexed = indexed;
        }
    }

    private sealed class OpenOtherDocumentState
    {
        public string Uri { get; }
        public DocumentKind Kind { get; }
        public IncrementalTextBuffer Buffer { get; }

        public OpenOtherDocumentState(string uri, DocumentKind kind, IncrementalTextBuffer buffer)
        {
            Uri = uri;
            Kind = kind;
            Buffer = buffer;
        }
    }

    private readonly Dictionary<string, OpenDocumentState> _documents = new(StringComparer.Ordinal);
    private readonly Dictionary<string, OpenOtherDocumentState> _otherDocuments = new(StringComparer.Ordinal);
    private readonly WorkspaceSymbolIndex _workspace = new();

    private static readonly LspCompletionItem[] TopLevelDirectiveCompletions =
    [
        new("@component", LspCompletionItemKind.Keyword, "Declare a C+D single-file component (@component Name(Type Param) { ... return (<div />); })", "@component "),
        new("@namespace", LspCompletionItemKind.Keyword, "Declare C# namespace for this .wowui component", "@namespace "),
        new("@using", LspCompletionItemKind.Keyword, "Import a C# namespace or type alias (@using Alias = Ns.Type;)", "@using "),
        new("@import", LspCompletionItemKind.Keyword, "Import a project .wowui/.svg/.css/.less file or legacy component alias", "@import "),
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
        new("focus-within", LspCompletionItemKind.Enum, "Element or any descendant has focus (:focus-within)"),
        new("disabled", LspCompletionItemKind.Enum, "Disabled control state (:disabled)"),
        new("enabled", LspCompletionItemKind.Enum, "Enabled (non-disabled) control state (:enabled)"),
        new("checked", LspCompletionItemKind.Enum, "Checked state (:checked)"),
        new("loading", LspCompletionItemKind.Enum, "Async command loading state (:loading)"),
        new("selected", LspCompletionItemKind.Enum, "Selected item state (:selected)"),
        new("dragging", LspCompletionItemKind.Enum, "Active drag source state (:dragging)"),
        new("drag-over", LspCompletionItemKind.Enum, "Active drop target hover state (:drag-over)"),
        new("first-child", LspCompletionItemKind.Enum, "First child of its parent (:first-child)"),
        new("last-child", LspCompletionItemKind.Enum, "Last child of its parent (:last-child)"),
        new("only-child", LspCompletionItemKind.Enum, "Sole child of its parent (:only-child)"),
        new("empty", LspCompletionItemKind.Enum, "Element with no children or text (:empty)"),
        new("nth-child", LspCompletionItemKind.Function, "Matches siblings by An+B position (:nth-child(2n+1))", "nth-child(2n)"),
        new("nth-last-child", LspCompletionItemKind.Function, "Matches siblings counting from end (:nth-last-child(1))", "nth-last-child(1)"),
        new("not", LspCompletionItemKind.Function, "Negation functional pseudo-class (:not(.disabled))", "not()"),
        new("is", LspCompletionItemKind.Function, "Matches any selector in list with max specificity (:is(.a, .b))", "is()"),
        new("where", LspCompletionItemKind.Function, "Matches any selector in list with zero specificity (:where(.a, .b))", "where()")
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
        new("id", LspCompletionItemKind.Field, "Element identifier targeted by CSS #id selectors", "id=\"\""),
        new("class", LspCompletionItemKind.Field, "Static CSS class list", "class=\"\""),
        new("bind:value", LspCompletionItemKind.Field, "Two-way AOT compiled MVVM/Signal binding", "bind:value={}"),
        new("class:", LspCompletionItemKind.Field, "Fine-grained reactive class toggle"),
        new("style:", LspCompletionItemKind.Field, "Layer-2 zero-cache-invalidation inline style binding"),
        new("state:disabled", LspCompletionItemKind.Field, "Reactive ElementStateFlags.Disabled state binding", "state:disabled={}"),
        new("state:checked", LspCompletionItemKind.Field, "Reactive ElementStateFlags.Checked state binding", "state:checked={}"),
        new("state:selected", LspCompletionItemKind.Field, "Reactive ElementStateFlags.Selected state binding", "state:selected={}"),
        new("state:loading", LspCompletionItemKind.Field, "Reactive ElementStateFlags.Loading state binding", "state:loading={}"),
        new("state:hover", LspCompletionItemKind.Field, "Reactive ElementStateFlags.Hover state binding", "state:hover={}"),
        new("state:active", LspCompletionItemKind.Field, "Reactive ElementStateFlags.Active state binding", "state:active={}"),
        new("state:focus", LspCompletionItemKind.Field, "Reactive ElementStateFlags.Focus state binding", "state:focus={}"),
        new("state:focus-visible", LspCompletionItemKind.Field, "Reactive ElementStateFlags.FocusVisible state binding", "state:focus-visible={}"),
        new("ref", LspCompletionItemKind.Field, "Assign mounted NodeId or child component instance to a field", "ref={_field}"),
        new("command", LspCompletionItemKind.Field, "Bind an MVVM ICommand (CanExecute -> :disabled, Click -> Execute)", "command={Vm.Command}"),
        new("commandParameter", LspCompletionItemKind.Field, "Parameter passed to bound MVVM ICommand", "commandParameter={}"),
        new("slot=\"\"", LspCompletionItemKind.Field, "Project element into a parent component's named <slot>", "slot=\"header\""),
        new("onClick", LspCompletionItemKind.Event, "Click event handler (Action, Action<RoutedEvent>, Func<Task>, Func<ValueTask>)"),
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
        new("fadein", LspCompletionItemKind.Function, "LESS color function: increase alpha opacity by pct", "fadein(, 10%)"),
        new("fadeout", LspCompletionItemKind.Function, "LESS color function: decrease alpha opacity by pct", "fadeout(, 10%)"),
        new("mix", LspCompletionItemKind.Function, "LESS color function: mix(a, b, weight) — compile-time folded or FastColor.Mix", "mix(, , 50%)"),
        new("saturate", LspCompletionItemKind.Function, "LESS HSL color function: increase saturation by pct", "saturate(, 10%)"),
        new("desaturate", LspCompletionItemKind.Function, "LESS HSL color function: decrease saturation by pct", "desaturate(, 10%)"),
        new("spin", LspCompletionItemKind.Function, "LESS HSL color function: rotate hue angle in degrees", "spin(, 30)"),
        new("tint", LspCompletionItemKind.Function, "LESS color function: mix color with white", "tint(, 20%)"),
        new("shade", LspCompletionItemKind.Function, "LESS color function: mix color with black", "shade(, 20%)"),
        new("greyscale", LspCompletionItemKind.Function, "LESS color function: desaturate color to greyscale", "greyscale()"),
        new("contrast", LspCompletionItemKind.Function, "LESS color function: choose dark or light color by luma threshold", "contrast(, #000000, #FFFFFF)"),
        new("multiply", LspCompletionItemKind.Function, "LESS color blend function: multiply(c1, c2)", "multiply(, )"),
        new("screen", LspCompletionItemKind.Function, "LESS color blend function: screen(c1, c2)", "screen(, )"),
        new("overlay", LspCompletionItemKind.Function, "LESS color blend function: overlay(c1, c2)", "overlay(, )"),
        new("ceil", LspCompletionItemKind.Function, "LESS math function: round up to integer", "ceil()"),
        new("floor", LspCompletionItemKind.Function, "LESS math function: round down to integer", "floor()"),
        new("round", LspCompletionItemKind.Function, "LESS math function: round(value, places)", "round()"),
        new("percentage", LspCompletionItemKind.Function, "LESS math function: convert decimal ratio to percentage", "percentage()"),
        new("unit", LspCompletionItemKind.Function, "LESS math function: change or remove dimension unit", "unit(, px)"),
        new("convert", LspCompletionItemKind.Function, "LESS math function: convert between compatible units", "convert(, px)"),
        new("if", LspCompletionItemKind.Function, "LESS logical function: if(condition, trueVal, falseVal)", "if(, , )"),
        new("extract", LspCompletionItemKind.Function, "LESS list function: extract(list, 1-based index)", "extract(, 1)"),
        new("length", LspCompletionItemKind.Function, "LESS list function: count items in a LESS list", "length()"),
        new("replace", LspCompletionItemKind.Function, "LESS string function: replace(str, pattern, replacement)", "replace(, , )"),
        new("e", LspCompletionItemKind.Function, "LESS escaping function: emit unquoted string verbatim", "e(\"\")"),
        new("var", LspCompletionItemKind.Function, "CSS custom property lookup: var(--name, fallback)", "var(--)"),
        new("clamp", LspCompletionItemKind.Function, "CSS math function: clamp(min, preferred, max)", "clamp(, , )"),
        new("min", LspCompletionItemKind.Function, "CSS/LESS math function: minimum of values", "min(, )"),
        new("max", LspCompletionItemKind.Function, "CSS/LESS math function: maximum of values", "max(, )")
    ];

    private static readonly LspCompletionItem[] LessSelectorCompletions =
    [
        new("&:hover", LspCompletionItemKind.Keyword, "LESS nested hover pseudo-class selector", "&:hover {\n  \n}"),
        new("&:active", LspCompletionItemKind.Keyword, "LESS nested active pseudo-class selector", "&:active {\n  \n}"),
        new("&:focus-visible", LspCompletionItemKind.Keyword, "LESS nested focus-visible pseudo-class selector", "&:focus-visible {\n  \n}"),
        new("&:focus-within", LspCompletionItemKind.Keyword, "LESS nested focus-within pseudo-class selector", "&:focus-within {\n  \n}"),
        new("&:disabled", LspCompletionItemKind.Keyword, "LESS nested disabled pseudo-class selector", "&:disabled {\n  \n}"),
        new("@media", LspCompletionItemKind.Keyword, "CSS/LESS responsive media query rule", "@media (max-width: 768px) {\n  \n}"),
        new("@keyframes", LspCompletionItemKind.Keyword, "CSS keyframe animation definition", "@keyframes fadeIn {\n  from { opacity: 0; }\n  to { opacity: 1; }\n}"),
        new("@import (reference)", LspCompletionItemKind.Keyword, "LESS reference-only stylesheet import (imports variables/mixins without emitting rules)", "@import (reference) \"./tokens.less\";"),
        new("lang=\"less\"", LspCompletionItemKind.Property, "Enable compile-time LESS preprocessing in <style>", "lang=\"less\"")
    ];

    private static readonly LspCompletionItem[] ScriptBuiltInCompletions =
    [
        new("Signal", LspCompletionItemKind.Class, "WowUI.Reactive.Signal<T> fine-grained reactive state cell"),
        new("IReadOnlySignal", LspCompletionItemKind.Class, "WowUI.Reactive.IReadOnlySignal<T> read-only reactive signal contract"),
        new("Computed", LspCompletionItemKind.Class, "WowUI.Reactive.Computed<T> memoized push-pull derived signal"),
        new("ReactiveEffect", LspCompletionItemKind.Class, "WowUI.Reactive.ReactiveEffect auto-tracked reactive side effect"),
        new("NodeId", LspCompletionItemKind.Class, "WowUI.Core.NodeId generational handle to a retained arena node"),
        new("RoutedEvent", LspCompletionItemKind.Class, "WowUI.Core.RoutedEvent capture/target/bubble UI event"),
        new("ColorRgba", LspCompletionItemKind.Class, "WowUI.Style.ColorRgba zero-boxing RGBA color"),
        new("UnmountToken", LspCompletionItemKind.Property, "protected CancellationToken UnmountToken { get; } — canceled on component unmount"),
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

    /// <summary>Scans a workspace root directory or <c>file://</c> URI to index all <c>.wowui</c>, <c>.cs</c>, <c>.css</c>, <c>.less</c>, and <c>.svg</c> files.</summary>
    public void InitializeWorkspace(string? rootUriOrPath)
        => _workspace.ScanWorkspace(rootUriOrPath);

    /// <summary>Indexes public types, members, and <see cref="WowUI.Core.WowDeclaredSlotsAttribute"/> metadata from a compiled .NET PE assembly.</summary>
    public bool IndexMetadataAssembly(string dllPath)
        => _workspace.IndexMetadataAssembly(dllPath);

    /// <summary>Opens or replaces a <c>.wowui</c>, <c>.cs</c>, <c>.css</c>, <c>.less</c>, or <c>.svg</c> document in memory and returns its diagnostics.</summary>
    public IReadOnlyList<LspDiagnostic> OpenDocument(string uri, string text, int version = 0)
    {
        var kind = ClassifyUri(uri);
        if (kind == DocumentKind.WowUi)
        {
            _workspace.EnsureWorkspaceAndReferencesIndexedForFile(uri);
        }
        var buffer = new IncrementalTextBuffer(text ?? string.Empty, version);

        if (kind == DocumentKind.CSharp)
        {
            _otherDocuments[uri] = new OpenOtherDocumentState(uri, kind, buffer);
            if (!_workspace.IsTransientDocument(uri))
            {
                _workspace.IndexCSharpDocument(uri, buffer.Text, isOpenBuffer: true);
                InvalidateOpenWowProjections();
            }
            return [];
        }

        if (kind == DocumentKind.Style)
        {
            _otherDocuments[uri] = new OpenOtherDocumentState(uri, kind, buffer);
            if (!_workspace.IsTransientDocument(uri))
            {
                _workspace.IndexStyleDocument(uri, buffer.Text, isOpenBuffer: true);
                InvalidateOpenWowProjections();
            }
            return ComputeExternalStyleDiagnostics(uri, buffer.Text);
        }

        if (kind == DocumentKind.Svg)
        {
            _otherDocuments[uri] = new OpenOtherDocumentState(uri, kind, buffer);
            if (_workspace.IsTransientDocument(uri))
            {
                var svgPath = WorkspaceSymbolIndex.TryToLocalPath(uri) ?? uri;
                var transientSvg = SvgAssetParser.Parse(svgPath, buffer.Text);
                return ConvertSvgDiagnostics(transientSvg, buffer);
            }
            var indexedSvg = _workspace.IndexSvgDocument(uri, buffer.Text, isOpenBuffer: true);
            InvalidateOpenWowProjections();
            return ConvertSvgDiagnostics(indexedSvg.Document, buffer);
        }

        return ParseAndStore(uri, buffer);
    }

    /// <summary>Replaces the entire document text (full sync) and returns updated diagnostics.</summary>
    public IReadOnlyList<LspDiagnostic> UpdateDocument(string uri, string text)
    {
        var kind = ClassifyUri(uri);
        if (kind == DocumentKind.WowUi)
        {
            if (TryGetOpenWowDocument(uri, out var existing) && existing is not null)
            {
                existing.Buffer.SetText(text);
                return ReparseExisting(existing);
            }
            return OpenDocument(uri, text, version: 1);
        }

        if (TryGetOpenOtherDocument(uri, out var other) && other is not null)
        {
            other.Buffer.SetText(text);
            return ReindexOtherOpenDocument(other);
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
        var kind = ClassifyUri(uri);

        if (kind == DocumentKind.WowUi)
        {
            if (!TryGetOpenWowDocument(uri, out var state) || state is null)
            {
                var initial = changes.Count > 0 ? changes[^1].Text : string.Empty;
                return OpenDocument(uri, initial, version ?? 1);
            }

            state.Buffer.ApplyChanges(changes, version);
            return ReparseExisting(state);
        }

        if (!TryGetOpenOtherDocument(uri, out var other) || other is null)
        {
            var initial = changes.Count > 0 ? changes[^1].Text : string.Empty;
            return OpenDocument(uri, initial, version ?? 1);
        }

        other.Buffer.ApplyChanges(changes, version);
        return ReindexOtherOpenDocument(other);
    }

    /// <summary>Closes an open editor document while preserving workspace disk indexing when applicable.</summary>
    public void CloseDocument(string uri)
    {
        var kind = ClassifyUri(uri);
        if (kind == DocumentKind.CSharp)
        {
            RemoveOtherDocument(uri);
            _workspace.RemoveCSharpDocument(uri);
            InvalidateOpenWowProjections();
            return;
        }

        if (kind == DocumentKind.Style)
        {
            RemoveOtherDocument(uri);
            _workspace.RemoveStyleDocument(uri);
            InvalidateOpenWowProjections();
            return;
        }

        if (kind == DocumentKind.Svg)
        {
            RemoveOtherDocument(uri);
            _workspace.RemoveSvgDocument(uri);
            InvalidateOpenWowProjections();
            return;
        }

        RemoveWowDocument(uri);
        _workspace.RemoveDocument(uri);
    }

    /// <summary>
    /// Re-evaluates diagnostics and virtual C# projections for all open documents affected by an edit,
    /// open, close, or save of <paramref name="changedUri"/>.
    /// </summary>
    public IReadOnlyList<LspDocumentUpdate> RefreshAffectedOpenDocuments(string changedUri)
    {
        var changedKey = WorkspaceSymbolIndex.NormalizeKey(changedUri);
        var changedKind = ClassifyUri(changedUri);

        var skipOtherWowDocs = false;
        var skipExternalStyles = false;
        if (changedKind == DocumentKind.WowUi &&
            TryGetOpenWowDocument(changedUri, out var changedState) &&
            changedState is not null)
        {
            skipOtherWowDocs = !changedState.LastEditChangedPublicSurface;
            skipExternalStyles = !changedState.LastEditChangedStyleLinks;
            if (skipOtherWowDocs && skipExternalStyles)
            {
                return [];
            }
        }

        var updates = new List<LspDocumentUpdate>();

        // Re-parse open .wowui documents that may depend on changedUri
        if (!skipOtherWowDocs)
        {
            foreach (var state in _documents.Values)
            {
                if (string.Equals(WorkspaceSymbolIndex.NormalizeKey(state.Uri), changedKey, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                if (changedKind == DocumentKind.Style && !DocumentImportsStyle(state.Indexed, changedKey))
                {
                    continue;
                }

                if (changedKind == DocumentKind.Svg && !DocumentImportsSvg(state.Indexed, changedKey))
                {
                    continue;
                }

                var diags = ReparseExisting(state);
                var proj = GetProjectedDocument(state.Uri)?.ToResult();
                updates.Add(new LspDocumentUpdate(state.Uri, state.Buffer.Version, diags, proj));
            }
        }

        // If a .wowui file changed (e.g. StyleTokenType or @import), refresh diagnostics on open imported stylesheets
        if (changedKind == DocumentKind.WowUi && !skipExternalStyles)
        {
            foreach (var other in _otherDocuments.Values)
            {
                if (other.Kind != DocumentKind.Style) continue;
                var diags = ComputeExternalStyleDiagnostics(other.Uri, other.Buffer.Text);
                updates.Add(new LspDocumentUpdate(other.Uri, other.Buffer.Version, diags, ProjectedDocument: null));
            }
        }

        return updates;
    }

    /// <summary>
    /// Processes <c>workspace/didChangeWatchedFiles</c> create/change/delete events, updating the workspace symbol index
    /// (without overwriting open unsaved buffers) and returning refreshed diagnostics and projections for all affected open documents.
    /// </summary>
    public IReadOnlyList<LspDocumentUpdate> HandleWatchedFilesChanged(IReadOnlyList<LspFileEvent> changes)
    {
        ArgumentNullException.ThrowIfNull(changes);
        if (changes.Count == 0) return [];

        var anyChanged = false;
        for (var i = 0; i < changes.Count; i++)
        {
            if (_workspace.RefreshWatchedFileFromDisk(changes[i].Uri, changes[i].Type))
            {
                anyChanged = true;
            }
        }

        if (!anyChanged)
        {
            return [];
        }

        var updates = new List<LspDocumentUpdate>(_documents.Count);
        foreach (var state in _documents.Values)
        {
            var diags = ReparseExisting(state);
            var proj = GetProjectedDocument(state.Uri)?.ToResult();
            updates.Add(new LspDocumentUpdate(state.Uri, state.Buffer.Version, diags, proj));
        }

        foreach (var other in _otherDocuments.Values)
        {
            if (other.Kind != DocumentKind.Style) continue;
            var diags = ComputeExternalStyleDiagnostics(other.Uri, other.Buffer.Text);
            updates.Add(new LspDocumentUpdate(other.Uri, other.Buffer.Version, diags, ProjectedDocument: null));
        }

        return updates;
    }

    /// <summary>Returns the current synchronized UTF-16 text of an open document, or <see langword="null"/> if not open.</summary>
    public string? GetDocumentText(string uri)
    {
        if (TryGetOpenWowDocument(uri, out var wow) && wow is not null) return wow.Buffer.Text;
        if (TryGetOpenOtherDocument(uri, out var other) && other is not null) return other.Buffer.Text;
        return null;
    }

    /// <summary>Returns whether <paramref name="uri"/> is currently imported by any indexed <c>.wowui</c> component.</summary>
    internal bool IsManagedExternalStyleUri(string uri)
        => _workspace.GetImportingComponentsForStyle(uri).Count > 0;

    /// <summary>Returns the cached deterministic virtual C# projection with bidirectional UTF-16 source mappings.</summary>
    public WowUiProjectedDocument? GetProjectedDocument(string uri)
    {
        if (!TryGetOpenWowDocument(uri, out var state) || state is null)
        {
            return null;
        }

        if (state.CachedProjection is null)
        {
            var emitOptions = _workspace.BuildEmitOptions(state.Indexed);
            state.CachedProjection = WowUiCSharpProjection.Project(
                state.Uri,
                state.Buffer,
                state.Ast,
                emitOptions,
                LookupExternalStyleBuffer);
        }
        return state.CachedProjection;
    }

    /// <summary>
    /// Maps a UTF-16 <paramref name="position"/> bidirectionally between a <c>.wowui</c> (or imported stylesheet) file
    /// and its projected virtual <c>.g.cs</c> document for the custom <c>wowui/mapPosition</c> LSP request.
    /// </summary>
    public LspPositionMapResult? MapPosition(string uri, LspPosition position, string direction)
    {
        ArgumentNullException.ThrowIfNull(position);
        var toSource = string.Equals(direction, "toSource", StringComparison.OrdinalIgnoreCase);

        if (toSource)
        {
            // Find open .wowui whose ProjectedUri matches uri (or strip trailing .g.cs)
            WowUiProjectedDocument? targetProj = null;
            var normUri = WorkspaceSymbolIndex.NormalizeKey(uri);
            foreach (var state in _documents.Values)
            {
                var proj = GetProjectedDocument(state.Uri);
                if (proj is not null &&
                    string.Equals(WorkspaceSymbolIndex.NormalizeKey(proj.ProjectedUri), normUri, StringComparison.OrdinalIgnoreCase))
                {
                    targetProj = proj;
                    break;
                }
            }

            if (targetProj is null && uri.EndsWith(".g.cs", StringComparison.OrdinalIgnoreCase))
            {
                var baseUri = uri.Substring(0, uri.Length - ".g.cs".Length);
                targetProj = GetProjectedDocument(baseUri);
            }

            if (targetProj is not null &&
                targetProj.TryMapProjectedToSource(position, out var targetUri, out var srcPos, out var kind))
            {
                return new LspPositionMapResult(targetUri, srcPos, kind);
            }

            return null;
        }

        // direction == "toProjected"
        var directProj = GetProjectedDocument(uri);
        if (directProj is not null &&
            directProj.TryMapSourceToProjected(uri, position, out var projPos, out var directKind))
        {
            return new LspPositionMapResult(directProj.ProjectedUri, projPos, directKind);
        }

        // If uri is an external .css/.less stylesheet, map through an open importing .wowui document
        if (ClassifyUri(uri) == DocumentKind.Style)
        {
            var styleKey = WorkspaceSymbolIndex.NormalizeKey(uri);
            foreach (var state in _documents.Values)
            {
                if (!DocumentImportsStyle(state.Indexed, styleKey)) continue;
                var proj = GetProjectedDocument(state.Uri);
                if (proj is not null &&
                    proj.TryMapSourceToProjected(uri, position, out var extProjPos, out var extKind))
                {
                    return new LspPositionMapResult(proj.ProjectedUri, extProjPos, extKind);
                }
            }
        }

        return null;
    }

    /// <summary>
    /// Computes LSP 3.16+ relative-encoded semantic tokens (<c>textDocument/semanticTokens/full</c>)
    /// covering top-level directives, C+D <c>@component</c> headers, C# <c>&lt;script&gt;</c>/body,
    /// template tags/expressions, and <c>&lt;style&gt;</c> CSS/LESS rules and Design Tokens.
    /// </summary>
    public LspSemanticTokensResult GetSemanticTokens(string uri)
    {
        if (!TryGetOpenWowDocument(uri, out var state) || state is null)
        {
            return new LspSemanticTokensResult([]);
        }

        return WowUiSemanticTokensProvider.Compute(state.Buffer, state.Indexed, _workspace);
    }

    /// <summary>Returns context-aware completion items at <paramref name="position"/> for <c>.wowui</c>, <c>.cs</c>, <c>.css</c>, or <c>.less</c> documents.</summary>
    public IReadOnlyList<LspCompletionItem> GetCompletions(string uri, LspPosition position)
    {
        ArgumentNullException.ThrowIfNull(position);

        var kind = ClassifyUri(uri);
        if (kind == DocumentKind.CSharp)
        {
            return GetCSharpFileCompletions(uri, position);
        }
        if (kind == DocumentKind.Style)
        {
            return GetExternalStyleCompletions(uri, position);
        }
        if (kind == DocumentKind.Svg)
        {
            return [];
        }

        if (!TryGetOpenWowDocument(uri, out var state) || state is null)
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

        // 0. Relative path completion inside quoted `@import "./..."`
        if (TryGetImportPathCompletions(indexed, lineText, col, out var pathItems))
        {
            return pathItems;
        }

        // 0b. Top-level `@using ` namespace completion and `@inherits ` base-type completion
        if (TryGetUsingDirectiveCompletions(prefix, out var usingItems))
        {
            return usingItems;
        }
        if (TryGetInheritsDirectiveCompletions(indexed, prefix, out var inheritsItems))
        {
            return inheritsItems;
        }

        // 1. Inside <style ...> opening tag header attributes (e.g. token="|")
        if (TryGetStyleHeaderCompletion(lineText, col, out var headerCompletions))
        {
            return headerCompletions;
        }

        // 2. Inside <style> body
        if (IsInsideStyleSection(buffer.Text, ast, offset))
        {
            var isLess = string.Equals(indexed.StyleLang, "less", StringComparison.OrdinalIgnoreCase);
            return GetStyleCompletionsCore(isLess, indexed.StyleTokenType, indexed.LessVariables, indexed.LessMixins, offset, prefix);
        }

        // 3. Explicit token. completion (only outside C# <script> / @component body unless inside `{token.`)
        if (!IsInsideScriptSection(buffer.Text, ast, offset) &&
            TryParseTokenChainBeforeCursor(prefix, out var tokenParentPath, out var afterTokenDot, out var inTokenBraces))
        {
            return BuildTokenCompletionItems(indexed.StyleTokenType, tokenParentPath, afterTokenDot, inTokenBraces);
        }

        // 3b. Inside C+D `@component Name(...)` parameter header
        if (IsInsideComponentHeaderParams(buffer.Text, ast, offset))
        {
            return CSharpCompletionEngine.GetComponentHeaderTypeCompletions(_workspace, indexed);
        }

        // 4. Inside <script> body OR C+D @component C# member zone before `return (`
        if (IsInsideScriptSection(buffer.Text, ast, offset))
        {
            return CSharpCompletionEngine.GetScriptCompletions(_workspace, indexed, buffer.Text, offset, prefix, ScriptBuiltInCompletions);
        }

        // 5. Inside <template> body OR C+D `return (...)` (fault-tolerant even for unclosed tags!)
        if (IsInsideTemplateSection(buffer.Text, ast, offset))
        {
            return GetTemplateCompletions(state, offset, lineText, col, prefix);
        }

        // 6. Top-level directive completion (@component, @namespace, @using, @import, @param)
        if (IsTypingDirectiveName(prefix))
        {
            return TopLevelDirectiveCompletions;
        }

        return BuildTemplateBodyCompletions(state, includeAttributes: true, afterOpenAngleBracket: IsAfterOpenAngleBracket(prefix), prefix: prefix);
    }

    /// <summary>
    /// Returns LSP <c>textDocument/codeAction</c> Quick Fixes (e.g. <c>Add '@using WowUI.AntDesign;'</c> and
    /// <c>Add '@import ...'</c>) for unimported components or C# types overlapping <paramref name="range"/>.
    /// </summary>
    public IReadOnlyList<LspCodeAction> GetCodeActions(string uri, LspRange range)
    {
        ArgumentNullException.ThrowIfNull(range);
        if (ClassifyUri(uri) != DocumentKind.WowUi || !TryGetOpenWowDocument(uri, out var state) || state is null)
        {
            return [];
        }

        var indexed = state.Indexed;
        var buffer = state.Buffer;
        var ast = state.Ast;
        var actions = new List<LspCodeAction>(6);
        var seenTitles = new HashSet<string>(StringComparer.Ordinal);

        void AddUsingAction(string ns, bool preferred, LspDiagnostic? diag = null)
        {
            var edit = AutoImportHelper.CreateAddUsingEdit(indexed, ns);
            if (edit is null) return;
            var title = $"Add '@using {ns};'";
            if (!seenTitles.Add(title)) return;
            var changes = new Dictionary<string, IReadOnlyList<LspTextEdit>>(StringComparer.Ordinal)
            {
                [uri] = [edit]
            };
            actions.Add(new LspCodeAction(
                title,
                Kind: "quickfix",
                Edit: new LspWorkspaceEdit(changes),
                IsPreferred: preferred,
                Diagnostics: diag is not null ? [diag] : null));
        }

        void AddPathImportAction(ComponentContract comp)
        {
            if (comp.WowDocument is null || string.IsNullOrEmpty(comp.WowDocument.FilePath)) return;
            var edit = AutoImportHelper.CreateAddPathImportEdit(indexed, comp.Name, comp.WowDocument.FilePath);
            if (edit is null) return;
            var title = $"Add '{edit.NewText.Trim()}'";
            if (!seenTitles.Add(title)) return;
            var changes = new Dictionary<string, IReadOnlyList<LspTextEdit>>(StringComparer.Ordinal)
            {
                [uri] = [edit]
            };
            actions.Add(new LspCodeAction(
                title,
                Kind: "quickfix",
                Edit: new LspWorkspaceEdit(changes),
                IsPreferred: false));
        }

        // 1. Check unresolved PascalCase component tags overlapping range
        var unresolvedTags = new HashSet<string>(StringComparer.Ordinal);
        CollectOverlappingUnresolvedTags(ast.TemplateRootNodes, buffer, range, indexed, unresolvedTags);

        // Also check word directly at cursor (works even when the user is mid-typing an unclosed tag or C# type!)
        var cursorLineText = buffer.GetLineText(range.Start.Line);
        if (TryExtractTagNameAt(cursorLineText, range.Start.Character, out var tagAtCursor, out _, out _) &&
            WowTemplateElement.IsPascalCaseComponentTag(tagAtCursor))
        {
            var res = _workspace.ResolveComponentContract(indexed, tagAtCursor);
            if (res.Status == ComponentResolutionStatus.NotFound)
            {
                unresolvedTags.Add(tagAtCursor);
            }
        }

        foreach (var tag in unresolvedTags)
        {
            var candidates = _workspace.FindComponentsBySimpleName(tag);
            for (var i = 0; i < candidates.Count; i++)
            {
                var c = candidates[i];
                if (!string.IsNullOrWhiteSpace(c.Namespace))
                {
                    AddUsingAction(c.Namespace, preferred: candidates.Count == 1 && i == 0);
                }
                if (c.WowDocument is not null)
                {
                    AddPathImportAction(c);
                }
            }
        }

        // 2. Check C# type / enum identifier at cursor (for @component body, <script>, @param, or {expr})
        var identAtCursor = ExtractIdentifierAt(cursorLineText, range.Start.Character);
        if (!string.IsNullOrEmpty(identAtCursor) && char.IsUpper(identAtCursor[0]))
        {
            if (CSharpCompletionEngine.TryGetWellKnownNamespace(identAtCursor, out var wkNs))
            {
                AddUsingAction(wkNs, preferred: true);
            }

            var typeMatches = _workspace.FindTypesBySimpleName(identAtCursor);
            for (var i = 0; i < typeMatches.Count; i++)
            {
                var t = typeMatches[i];
                if (!string.IsNullOrWhiteSpace(t.Namespace))
                {
                    AddUsingAction(t.Namespace, preferred: typeMatches.Count == 1 && actions.Count == 0);
                }
            }
        }

        // 3. Extra quick fixes: generate missing event handler method & organize/sort @using directives
        WowUiDocumentFeatures.AppendExtraCodeActions(uri, buffer, indexed, _workspace, range, actions, seenTitles);

        return actions;
    }

    /// <summary>Returns LSP <c>textDocument/signatureHelp</c> parameter hints for method calls inside <c>.wowui</c> C# code and template expressions.</summary>
    public LspSignatureHelp? GetSignatureHelp(string uri, LspPosition position)
    {
        ArgumentNullException.ThrowIfNull(position);
        if (ClassifyUri(uri) != DocumentKind.WowUi || !TryGetOpenWowDocument(uri, out var state) || state is null)
        {
            return null;
        }

        var buffer = state.Buffer;
        var ast = state.Ast;
        var offset = buffer.GetOffset(position);
        var lineText = buffer.GetLineText(position.Line);
        var col = Math.Clamp(position.Character, 0, lineText.Length);
        var prefix = lineText.Substring(0, col);

        if (IsInsideScriptSection(buffer.Text, ast, offset) ||
            (IsInsideTemplateSection(buffer.Text, ast, offset) && IsInsideTemplateExpression(prefix)))
        {
            return CSharpCompletionEngine.GetSignatureHelp(_workspace, state.Indexed, buffer.Text, offset, prefix);
        }

        return null;
    }

    /// <summary>Formats an entire <c>.wowui</c> document (LSP <c>textDocument/formatting</c>).</summary>
    public IReadOnlyList<LspTextEdit> FormatDocument(string uri, LspFormattingOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        if (ClassifyUri(uri) != DocumentKind.WowUi || !TryGetOpenWowDocument(uri, out var state) || state is null)
        {
            return [];
        }

        return WowUiFormatter.FormatDocument(state.Buffer, state.Ast, options);
    }

    /// <summary>Formats a selected line range inside a <c>.wowui</c> document (LSP <c>textDocument/rangeFormatting</c>).</summary>
    public IReadOnlyList<LspTextEdit> FormatRange(string uri, LspRange range, LspFormattingOptions options)
    {
        ArgumentNullException.ThrowIfNull(range);
        ArgumentNullException.ThrowIfNull(options);
        if (ClassifyUri(uri) != DocumentKind.WowUi || !TryGetOpenWowDocument(uri, out var state) || state is null)
        {
            return [];
        }

        return WowUiFormatter.FormatRange(state.Buffer, state.Ast, range, options);
    }

    /// <summary>Formats on-type when the user types <c>;</c>, <c>}</c>, or <c>\n</c> in a <c>.wowui</c> document (LSP <c>textDocument/onTypeFormatting</c>).</summary>
    public IReadOnlyList<LspTextEdit> FormatOnType(string uri, LspPosition position, string ch, LspFormattingOptions options)
    {
        ArgumentNullException.ThrowIfNull(position);
        ArgumentNullException.ThrowIfNull(options);
        if (ClassifyUri(uri) != DocumentKind.WowUi || !TryGetOpenWowDocument(uri, out var state) || state is null)
        {
            return [];
        }

        return WowUiFormatter.FormatOnType(state.Buffer, state.Ast, position, ch ?? string.Empty, options);
    }

    /// <summary>Returns all occurrences of the symbol, CSS class, or LESS variable under cursor (LSP <c>textDocument/documentHighlight</c>).</summary>
    public IReadOnlyList<LspDocumentHighlight> GetDocumentHighlights(string uri, LspPosition position)
    {
        ArgumentNullException.ThrowIfNull(position);
        if (ClassifyUri(uri) != DocumentKind.WowUi || !TryGetOpenWowDocument(uri, out var state) || state is null)
        {
            return [];
        }

        return WowUiDocumentFeatures.GetDocumentHighlights(state.Buffer, state.Indexed, position);
    }

    /// <summary>Returns collapsible folding ranges for directives, C# blocks, templates, and styles (LSP <c>textDocument/foldingRange</c>).</summary>
    public IReadOnlyList<LspFoldingRange> GetFoldingRanges(string uri)
    {
        if (ClassifyUri(uri) != DocumentKind.WowUi || !TryGetOpenWowDocument(uri, out var state) || state is null)
        {
            return [];
        }

        return WowUiDocumentFeatures.GetFoldingRanges(state.Buffer, state.Ast);
    }

    /// <summary>Validates whether the token under cursor supports rename (LSP <c>textDocument/prepareRename</c>).</summary>
    public LspPrepareRenameResult? PrepareRename(string uri, LspPosition position)
    {
        ArgumentNullException.ThrowIfNull(position);
        if (ClassifyUri(uri) != DocumentKind.WowUi || !TryGetOpenWowDocument(uri, out var state) || state is null)
        {
            return null;
        }

        return WowUiDocumentFeatures.PrepareRename(state.Buffer, state.Indexed, position);
    }

    /// <summary>Renames a C# symbol, CSS class, or LESS variable across all sections of the <c>.wowui</c> document (LSP <c>textDocument/rename</c>).</summary>
    public LspWorkspaceEdit? Rename(string uri, LspPosition position, string newName)
    {
        ArgumentNullException.ThrowIfNull(position);
        if (ClassifyUri(uri) != DocumentKind.WowUi || !TryGetOpenWowDocument(uri, out var state) || state is null)
        {
            return null;
        }

        return WowUiDocumentFeatures.Rename(uri, state.Buffer, state.Indexed, position, newName);
    }

    private void CollectOverlappingUnresolvedTags(
        List<WowTemplateNode> nodes,
        IncrementalTextBuffer buffer,
        LspRange targetRange,
        IndexedWowDocument indexed,
        HashSet<string> unresolvedTags)
    {
        for (var i = 0; i < nodes.Count; i++)
        {
            var n = nodes[i];
            switch (n)
            {
                case WowTemplateElement el:
                    if (el.IsCustomComponent)
                    {
                        var tagRange = SpanToRange(buffer, !el.TagSpan.IsEmpty ? el.TagSpan : el.Span);
                        if (RangesOverlap(tagRange, targetRange))
                        {
                            var res = _workspace.ResolveComponentContract(indexed, el.Tag);
                            if (res.Status == ComponentResolutionStatus.NotFound)
                            {
                                unresolvedTags.Add(el.Tag);
                            }
                        }
                    }
                    if (el.ChildNodes.Count > 0)
                    {
                        CollectOverlappingUnresolvedTags(el.ChildNodes, buffer, targetRange, indexed, unresolvedTags);
                    }
                    break;
                case WowIfNode ifn:
                    for (var b = 0; b < ifn.Branches.Count; b++)
                        CollectOverlappingUnresolvedTags(ifn.Branches[b].Body, buffer, targetRange, indexed, unresolvedTags);
                    break;
                case WowForNode fn:
                    CollectOverlappingUnresolvedTags(fn.Body, buffer, targetRange, indexed, unresolvedTags);
                    break;
                case WowSwitchNode swn:
                    for (var c = 0; c < swn.Cases.Count; c++)
                        CollectOverlappingUnresolvedTags(swn.Cases[c].Body, buffer, targetRange, indexed, unresolvedTags);
                    break;
                case WowSlotNode sn:
                    CollectOverlappingUnresolvedTags(sn.FallbackChildren, buffer, targetRange, indexed, unresolvedTags);
                    break;
            }
        }
    }

    private static bool RangesOverlap(LspRange a, LspRange b)
    {
        if (a.End.Line < b.Start.Line || b.End.Line < a.Start.Line) return false;
        if (a.End.Line == b.Start.Line && a.End.Character < b.Start.Character) return false;
        if (b.End.Line == a.Start.Line && b.End.Character < a.Start.Character) return false;
        return true;
    }

    private static string ExtractIdentifierAt(string lineText, int col)
    {
        if (string.IsNullOrEmpty(lineText)) return string.Empty;
        var pos = Math.Clamp(col, 0, lineText.Length);
        if (pos == lineText.Length && pos > 0) pos--;
        if (!WorkspaceSymbolIndex.IsIdentPart(lineText[pos]) && pos > 0 && WorkspaceSymbolIndex.IsIdentPart(lineText[pos - 1]))
        {
            pos--;
        }
        if (!WorkspaceSymbolIndex.IsIdentPart(lineText[pos])) return string.Empty;
        var start = pos;
        while (start > 0 && WorkspaceSymbolIndex.IsIdentPart(lineText[start - 1])) start--;
        var end = pos + 1;
        while (end < lineText.Length && WorkspaceSymbolIndex.IsIdentPart(lineText[end])) end++;
        return lineText.Substring(start, end - start);
    }

    /// <summary>
    /// Resolves Go-to-Definition across <c>.wowui</c> components, pure C# components, component parameters/properties,
    /// <c>slot</c> outlets, quoted <c>@import</c> targets, <c>.wowui.cs</c> code-behind members, chained C# dot members,
    /// LESS variables/mixins, and C# <c>new Component { ... }</c> initializers.
    /// </summary>
    public LspLocation? GetDefinition(string uri, LspPosition position)
    {
        ArgumentNullException.ThrowIfNull(position);

        var kind = ClassifyUri(uri);
        if (kind == DocumentKind.CSharp)
        {
            return GetCSharpFileDefinition(uri, position);
        }
        if (kind == DocumentKind.Style)
        {
            return GetExternalStyleDefinition(uri, position);
        }
        if (kind == DocumentKind.Svg)
        {
            return null;
        }

        if (!TryGetOpenWowDocument(uri, out var state) || state is null)
        {
            return null;
        }

        var buffer = state.Buffer;
        var indexed = state.Indexed;
        var ast = state.Ast;
        var offset = buffer.GetOffset(position);
        var lineText = buffer.GetLineText(position.Line);
        var col = Math.Clamp(position.Character, 0, lineText.Length);

        // 1. @import directive target or alias -> jump to .wowui component or .css/.less file
        for (var i = 0; i < ast.Imports.Count; i++)
        {
            var imp = ast.Imports[i];
            if (imp.Span.IsEmpty || offset < imp.Span.StartOffset || offset > imp.Span.EndOffset) continue;

            if (imp.Kind == WowImportKind.ComponentFile)
            {
                var res = _workspace.ResolvePath(indexed.FilePath, imp.Target);
                if (res.IsSuccess && _workspace.TryGet(res.NormalizedPath, out var targetDoc) && targetDoc is not null)
                {
                    return new LspLocation(targetDoc.Uri, targetDoc.DeclarationNameRange);
                }
                return null;
            }

            if (imp.Kind == WowImportKind.SvgFile)
            {
                var res = _workspace.ResolvePath(indexed.FilePath, imp.Target);
                if (res.IsSuccess)
                {
                    var svgUri = _workspace.TryGetSvgDocument(res.NormalizedPath, out var svgDoc) && svgDoc is not null
                        ? svgDoc.Uri
                        : WorkspaceSymbolIndex.ToUri(res.ActualPath ?? res.NormalizedPath);
                    return new LspLocation(svgUri, new LspRange(new LspPosition(0, 0), new LspPosition(0, 0)));
                }
                return null;
            }

            if (imp.Kind == WowImportKind.StyleFile)
            {
                var res = _workspace.ResolvePath(indexed.FilePath, imp.Target);
                if (res.IsSuccess)
                {
                    var styleUri = _workspace.TryGetStyleFile(res.NormalizedPath, out var sf) && sf is not null
                        ? sf.Uri
                        : WorkspaceSymbolIndex.ToUri(res.ActualPath ?? res.NormalizedPath);
                    return new LspLocation(styleUri, new LspRange(new LspPosition(0, 0), new LspPosition(0, 0)));
                }
                return null;
            }

            var lookupName = imp.IsAlias && !string.IsNullOrEmpty(imp.Alias) ? imp.Alias! : imp.Target;
            var resolved = _workspace.ResolveComponentContract(indexed, lookupName);
            if (resolved.Status == ComponentResolutionStatus.Resolved && resolved.Contract is not null)
            {
                return new LspLocation(resolved.Contract.PrimaryUri, resolved.Contract.PrimaryRange);
            }
            var fallback = _workspace.ResolveComponentContract(indexed, imp.Target);
            if (fallback.Status == ComponentResolutionStatus.Resolved && fallback.Contract is not null)
            {
                return new LspLocation(fallback.Contract.PrimaryUri, fallback.Contract.PrimaryRange);
            }
        }

        // 1b. @using Alias = Namespace.Type;
        for (var i = 0; i < ast.UsingDirectives.Count; i++)
        {
            var ud = ast.UsingDirectives[i];
            if (!ud.IsAlias || ud.Span.IsEmpty || offset < ud.Span.StartOffset || offset > ud.Span.EndOffset) continue;

            var compRes = _workspace.ResolveComponentContract(indexed, ud.Alias!);
            if (compRes.Status == ComponentResolutionStatus.Resolved && compRes.Contract is not null)
            {
                return new LspLocation(compRes.Contract.PrimaryUri, compRes.Contract.DeclarationNameRange);
            }
            var csType = _workspace.ResolveCSharpType(indexed, ud.Alias!);
            if (csType is not null)
            {
                return new LspLocation(csType.Uri, csType.NameRange);
            }
        }

        // 2. Inside <style> -> LESS @variable or .mixin() definition
        if (IsInsideStyleSection(buffer.Text, ast, offset))
        {
            return ResolveStyleDefinitionInLists(uri, indexed.LessVariables, indexed.LessMixins, lineText, col, offset);
        }

        // 2b. Inside @component header parameter types -> jump to workspace C# type
        if (!ast.ComponentHeaderSpan.IsEmpty &&
            offset >= ast.ComponentHeaderSpan.StartOffset &&
            offset <= ast.ComponentHeaderSpan.EndOffset)
        {
            if (TryExtractIdentifierAt(lineText, col, out var hdrIdent, out _, out _))
            {
                var csType = _workspace.ResolveCSharpType(indexed, hdrIdent);
                if (csType is not null)
                {
                    return new LspLocation(csType.Uri, csType.NameRange);
                }
            }
        }

        // 3. Inside <template> or C+D `return (...)`
        if (IsInsideTemplateSection(buffer.Text, ast, offset))
        {
            // 3a. PascalCase component tag (<PageShell>, <SaveButton>, <ActionBtn>, ...)
            if (TryExtractTagNameAt(lineText, col, out var tagName, out _, out _) &&
                WowTemplateElement.IsPascalCaseComponentTag(tagName))
            {
                var resolved = _workspace.ResolveComponentContract(indexed, tagName);
                if (resolved.Status == ComponentResolutionStatus.Resolved && resolved.Contract is not null)
                {
                    return new LspLocation(resolved.Contract.PrimaryUri, resolved.Contract.PrimaryRange);
                }
            }

            // 3b. `slot="title"` attribute value -> jump to target component's `<slot name="title" />`
            if (TryExtractQuotedAttributeValueAt(lineText, col, "slot", out var slotName, out _, out _))
            {
                var parentComp = FindEnclosingParentCustomComponent(ast.TemplateRootNodes, offset);
                if (parentComp is not null)
                {
                    var parentRes = _workspace.ResolveComponentContract(indexed, parentComp.Tag);
                    if (parentRes.Status == ComponentResolutionStatus.Resolved && parentRes.Contract is not null)
                    {
                        for (var s = 0; s < parentRes.Contract.StaticSlots.Count; s++)
                        {
                            var sl = parentRes.Contract.StaticSlots[s];
                            if (string.Equals(sl.Name, slotName, StringComparison.Ordinal))
                            {
                                return new LspLocation(sl.SourceUri ?? parentRes.Contract.PrimaryUri, sl.Range);
                            }
                        }
                    }
                }
            }

            // 3c. Attribute name on a PascalCase component tag -> jump to target component's parameter / property
            if (!IsInsideBracesOnLine(lineText, col) &&
                !IsInsideQuotesOnLine(lineText, col) &&
                TryFindEnclosingOpenTag(buffer.Text, ast.TemplateSpan.StartOffset, offset, out var enclosingTag) &&
                WowTemplateElement.IsPascalCaseComponentTag(enclosingTag) &&
                TryExtractIdentifierAt(lineText, col, out var attrName, out _, out _))
            {
                var resolved = _workspace.ResolveComponentContract(indexed, enclosingTag);
                if (resolved.Status == ComponentResolutionStatus.Resolved && resolved.Contract is not null)
                {
                    var targetMember = FindContractParameterForAttribute(resolved.Contract, attrName);
                    if (targetMember is not null)
                    {
                        return new LspLocation(targetMember.SourceUri, targetMember.NameRange);
                    }
                }
            }

            // 3d. Chained dot member inside {expr} (e.g. T.MyPlugins, Copy.Value.Saving, Drafts.SaveAsync)
            if (CSharpCompletionEngine.TryResolveChainedMemberAtCursor(_workspace, indexed, buffer.Text, offset, lineText, col, out var chainedMem, out _) &&
                chainedMem is not null)
            {
                return new LspLocation(chainedMem.SourceUri ?? state.Uri, chainedMem.NameRange);
            }

            // 3e. C# identifier (loop var, @param, <script>, .wowui.cs code-behind, workspace type/component)
            if (TryExtractIdentifierAt(lineText, col, out var ident, out _, out _))
            {
                var localDef = ResolveLocalCSharpDefinition(state, ident, offset);
                if (localDef is not null) return localDef;

                var typeDef = ResolveWorkspaceTypeOrComponentDefinition(indexed, ident);
                if (typeDef is not null) return typeDef;
            }

            return null;
        }

        // 4. Inside <script> or C+D @component C# member body
        if (IsInsideScriptSection(buffer.Text, ast, offset))
        {
            if (CSharpCompletionEngine.TryResolveChainedMemberAtCursor(_workspace, indexed, buffer.Text, offset, lineText, col, out var chainedMem, out _) &&
                chainedMem is not null)
            {
                return new LspLocation(chainedMem.SourceUri ?? state.Uri, chainedMem.NameRange);
            }

            if (TryExtractIdentifierAt(lineText, col, out var ident, out _, out _))
            {
                var localDef = ResolveLocalCSharpDefinition(state, ident, offset);
                if (localDef is not null) return localDef;

                var typeDef = ResolveWorkspaceTypeOrComponentDefinition(indexed, ident);
                if (typeDef is not null) return typeDef;
            }
        }

        return null;
    }

    /// <summary>
    /// Finds all workspace references (<c>textDocument/references</c>) across <c>.wowui</c> and <c>.cs</c> files
    /// (preferring unsaved open buffers) for the component, parameter/property, code-behind member, slot, or stylesheet under <paramref name="position"/>.
    /// </summary>
    public IReadOnlyList<LspLocation> GetReferences(string uri, LspPosition position, bool includeDeclaration = true)
    {
        ArgumentNullException.ThrowIfNull(position);
        var results = new List<LspLocation>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        void AddLoc(string locUri, LspRange range)
        {
            var key = $"{WorkspaceSymbolIndex.NormalizeKey(locUri)}:{range.Start.Line}:{range.Start.Character}:{range.End.Line}:{range.End.Character}";
            if (seen.Add(key))
            {
                results.Add(new LspLocation(locUri, range));
            }
        }

        var kind = ClassifyUri(uri);

        // Style file -> return all @import references in .wowui files
        if (kind == DocumentKind.Style)
        {
            CollectStyleImportReferences(uri, AddLoc);
            return SortLocations(results);
        }

        // SVG file -> return all @import and template usages in .wowui files
        if (kind == DocumentKind.Svg)
        {
            if (_workspace.TryGetSvgDocument(uri, out var svgDoc) && svgDoc is not null)
            {
                CollectSvgAssetReferences(svgDoc, includeDeclaration, AddLoc);
            }
            return SortLocations(results);
        }

        // C# file -> detect component class, component property, object initializer prop, or .Slot("...")
        if (kind == DocumentKind.CSharp)
        {
            CollectReferencesFromCSharpCursor(uri, position, includeDeclaration, AddLoc);
            return SortLocations(results);
        }

        // .wowui file
        if (!TryGetOpenWowDocument(uri, out var state) || state is null)
        {
            return results;
        }

        var buffer = state.Buffer;
        var indexed = state.Indexed;
        var ast = state.Ast;
        var offset = buffer.GetOffset(position);
        var lineText = buffer.GetLineText(position.Line);
        var col = Math.Clamp(position.Character, 0, lineText.Length);

        // 1. Cursor on quoted @import (.css/.less/.wowui/.svg) -> find all workspace references
        for (var i = 0; i < ast.Imports.Count; i++)
        {
            var imp = ast.Imports[i];
            if (imp.Span.IsEmpty || offset < imp.Span.StartOffset || offset > imp.Span.EndOffset) continue;

            if (imp.Kind == WowImportKind.StyleFile)
            {
                var res = _workspace.ResolvePath(indexed.FilePath, imp.Target);
                if (res.IsSuccess)
                {
                    CollectStyleImportReferences(res.NormalizedPath, AddLoc);
                    return SortLocations(results);
                }
            }
            else if (imp.Kind == WowImportKind.ComponentFile)
            {
                var res = _workspace.ResolvePath(indexed.FilePath, imp.Target);
                if (res.IsSuccess && _workspace.TryGet(res.NormalizedPath, out var targetDoc) && targetDoc is not null)
                {
                    var contract = _workspace.GetContractForWowDocument(targetDoc);
                    if (contract is not null)
                    {
                        CollectComponentTypeReferences(contract, includeDeclaration, AddLoc);
                        return SortLocations(results);
                    }
                }
            }
            else if (imp.Kind == WowImportKind.SvgFile)
            {
                var res = _workspace.ResolvePath(indexed.FilePath, imp.Target);
                if (res.IsSuccess && _workspace.TryGetSvgDocument(res.NormalizedPath, out var svgDoc) && svgDoc is not null)
                {
                    CollectSvgAssetReferences(svgDoc, includeDeclaration, AddLoc);
                    return SortLocations(results);
                }
            }
        }

        // 2. Cursor on `@component Name` declaration
        if (!ast.ComponentNameSpan.IsEmpty && offset >= ast.ComponentNameSpan.StartOffset && offset <= ast.ComponentNameSpan.EndOffset)
        {
            var selfContract = _workspace.GetContractForWowDocument(indexed);
            if (selfContract is not null)
            {
                CollectComponentTypeReferences(selfContract, includeDeclaration, AddLoc);
                return SortLocations(results);
            }
        }

        // 3. Cursor on own `@param` or `@component(...)` parameter declaration
        for (var i = 0; i < indexed.Params.Count; i++)
        {
            var p = indexed.Params[i];
            if (IsPositionInsideRange(position, p.NameRange))
            {
                var selfContract = _workspace.GetContractForWowDocument(indexed);
                if (selfContract is not null)
                {
                    var member = FindContractParameterExact(selfContract, p.Name);
                    if (member is not null)
                    {
                        CollectComponentParameterReferences(selfContract, member, includeDeclaration, AddLoc);
                        return SortLocations(results);
                    }
                }
            }
        }

        // 4. Cursor on `<slot name="..."/>` or `slot="..."`
        if (IsInsideTemplateSection(buffer.Text, ast, offset))
        {
            if (TryExtractQuotedAttributeValueAt(lineText, col, "name", out var declaredSlotName, out _, out _) &&
                TryFindEnclosingOpenTag(buffer.Text, ast.TemplateSpan.StartOffset, offset, out var slotElemTag) &&
                string.Equals(slotElemTag, "slot", StringComparison.Ordinal))
            {
                var selfContract = _workspace.GetContractForWowDocument(indexed);
                if (selfContract is not null)
                {
                    CollectSlotReferences(selfContract, declaredSlotName, includeDeclaration, AddLoc);
                    return SortLocations(results);
                }
            }

            if (TryExtractQuotedAttributeValueAt(lineText, col, "slot", out var usedSlotName, out _, out _))
            {
                var parentComp = FindEnclosingParentCustomComponent(ast.TemplateRootNodes, offset);
                if (parentComp is not null)
                {
                    var parentRes = _workspace.ResolveComponentContract(indexed, parentComp.Tag);
                    if (parentRes.Status == ComponentResolutionStatus.Resolved && parentRes.Contract is not null)
                    {
                        CollectSlotReferences(parentRes.Contract, usedSlotName, includeDeclaration, AddLoc);
                        return SortLocations(results);
                    }
                }
            }

            // 5. Cursor on PascalCase component tag
            if (TryExtractTagNameAt(lineText, col, out var tagName, out _, out _) &&
                WowTemplateElement.IsPascalCaseComponentTag(tagName))
            {
                var res = _workspace.ResolveComponentContract(indexed, tagName);
                if (res.Status == ComponentResolutionStatus.Resolved && res.Contract is not null)
                {
                    CollectComponentTypeReferences(res.Contract, includeDeclaration, AddLoc);
                    return SortLocations(results);
                }
            }

            // 6. Cursor on attribute name of a custom component tag
            if (!IsInsideBracesOnLine(lineText, col) &&
                !IsInsideQuotesOnLine(lineText, col) &&
                TryFindEnclosingOpenTag(buffer.Text, ast.TemplateSpan.StartOffset, offset, out var enclosingTag) &&
                WowTemplateElement.IsPascalCaseComponentTag(enclosingTag) &&
                TryExtractIdentifierAt(lineText, col, out var attrName, out _, out _))
            {
                var res = _workspace.ResolveComponentContract(indexed, enclosingTag);
                if (res.Status == ComponentResolutionStatus.Resolved && res.Contract is not null)
                {
                    var paramMember = FindContractParameterForAttribute(res.Contract, attrName);
                    if (paramMember is not null)
                    {
                        CollectComponentParameterReferences(res.Contract, paramMember, includeDeclaration, AddLoc);
                        return SortLocations(results);
                    }
                }
            }
        }

        // 7. Cursor on identifier referring to own parameter or script / code-behind member
        if (TryExtractIdentifierAt(lineText, col, out var ident, out _, out _))
        {
            var selfContract = _workspace.GetContractForWowDocument(indexed);
            if (selfContract is not null)
            {
                var paramMember = FindContractParameterExact(selfContract, ident);
                if (paramMember is not null)
                {
                    CollectComponentParameterReferences(selfContract, paramMember, includeDeclaration, AddLoc);
                    return SortLocations(results);
                }

                var cbMember = CSharpCompletionEngine.ResolveMemberInEnclosingScope(_workspace, indexed, ident, offset);
                if (cbMember is not null)
                {
                    CollectCodeBehindMemberReferences(selfContract, cbMember, includeDeclaration, AddLoc);
                    return SortLocations(results);
                }
            }

            if (WowTemplateElement.IsPascalCaseComponentTag(ident))
            {
                var res = _workspace.ResolveComponentContract(indexed, ident);
                if (res.Status == ComponentResolutionStatus.Resolved && res.Contract is not null)
                {
                    CollectComponentTypeReferences(res.Contract, includeDeclaration, AddLoc);
                    return SortLocations(results);
                }
            }
        }

        return SortLocations(results);
    }

    /// <summary>Builds the hierarchical document outline tree for <c>textDocument/documentSymbol</c>.</summary>
    public IReadOnlyList<LspDocumentSymbol> GetDocumentSymbols(string uri)
    {
        if (!TryGetOpenWowDocument(uri, out var state) || state is null)
        {
            return [];
        }

        var buffer = state.Buffer;
        var ast = state.Ast;
        var indexed = state.Indexed;
        var symbols = new List<LspDocumentSymbol>(12);

        if (!ast.NamespaceSpan.IsEmpty)
        {
            var nsRange = buffer.GetRange(ast.NamespaceSpan.StartOffset, ast.NamespaceSpan.Length);
            symbols.Add(new LspDocumentSymbol(ast.Namespace, "@namespace", LspSymbolKind.Namespace, nsRange, nsRange));
        }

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

        if (ast.SyntaxKind == WowComponentSyntaxKind.ComponentDeclaration)
        {
            var compStart = !ast.ComponentHeaderSpan.IsEmpty ? ast.ComponentHeaderSpan.StartOffset : 0;
            var compEnd = !ast.ComponentBodySpan.IsEmpty
                ? ast.ComponentBodySpan.EndOffset
                : (!ast.ComponentHeaderSpan.IsEmpty ? ast.ComponentHeaderSpan.EndOffset : buffer.Length);
            var compRange = buffer.GetRange(compStart, Math.Max(0, compEnd - compStart));
            var compSel = !ast.ComponentNameSpan.IsEmpty
                ? ClampSelectionRange(compRange, buffer.GetRange(ast.ComponentNameSpan.StartOffset, ast.ComponentNameSpan.Length))
                : FirstLineRange(compRange);

            var compChildren = new List<LspDocumentSymbol>();
            for (var i = 0; i < indexed.Params.Count; i++)
            {
                var p = indexed.Params[i];
                var detail = string.IsNullOrEmpty(p.DefaultExpression) ? p.TypeName : $"{p.TypeName} = {p.DefaultExpression}";
                var r = ClampSelectionRange(compRange, p.Range);
                compChildren.Add(new LspDocumentSymbol(p.Name, detail, LspSymbolKind.Property, r, ClampSelectionRange(r, p.NameRange)));
            }

            for (var i = 0; i < indexed.ScriptMembers.Count; i++)
            {
                var m = indexed.ScriptMembers[i];
                var mKind = m.Kind switch
                {
                    ScriptMemberKind.Method => LspSymbolKind.Method,
                    ScriptMemberKind.Property => LspSymbolKind.Property,
                    ScriptMemberKind.Type => LspSymbolKind.Struct,
                    _ => LspSymbolKind.Field
                };
                var r = ClampSelectionRange(compRange, m.Range);
                compChildren.Add(new LspDocumentSymbol(m.Name, m.TypeName, mKind, r, ClampSelectionRange(r, m.NameRange)));
            }

            if (!ast.TemplateSpan.IsEmpty)
            {
                var tmplRange = ClampSelectionRange(compRange, buffer.GetRange(ast.TemplateSpan.StartOffset, ast.TemplateSpan.Length));
                var tmplChildren = BuildTemplateSymbols(buffer, ast.TemplateRootNodes, tmplRange);
                compChildren.Add(new LspDocumentSymbol(
                    "return",
                    ast.TemplateRoot is not null ? $"<{ast.TemplateRoot.Tag}>" : null,
                    LspSymbolKind.Module,
                    tmplRange,
                    FirstLineRange(tmplRange),
                    tmplChildren.Count > 0 ? tmplChildren : null));
            }

            symbols.Add(new LspDocumentSymbol(
                ast.ComponentName,
                "@component",
                LspSymbolKind.Class,
                compRange,
                compSel,
                compChildren.Count > 0 ? compChildren : null));
        }
        else
        {
            for (var i = 0; i < indexed.Params.Count; i++)
            {
                var p = indexed.Params[i];
                var detail = string.IsNullOrEmpty(p.DefaultExpression) ? p.TypeName : $"{p.TypeName} = {p.DefaultExpression}";
                symbols.Add(new LspDocumentSymbol(p.Name, detail, LspSymbolKind.Property, p.Range, ClampSelectionRange(p.Range, p.NameRange)));
            }

            if (!ast.ScriptSpan.IsEmpty)
            {
                var scriptRange = buffer.GetRange(ast.ScriptSpan.StartOffset, ast.ScriptSpan.Length);
                var scriptChildren = new List<LspDocumentSymbol>(indexed.ScriptMembers.Count);
                for (var i = 0; i < indexed.ScriptMembers.Count; i++)
                {
                    var m = indexed.ScriptMembers[i];
                    var mKind = m.Kind switch
                    {
                        ScriptMemberKind.Method => LspSymbolKind.Method,
                        ScriptMemberKind.Property => LspSymbolKind.Property,
                        ScriptMemberKind.Type => LspSymbolKind.Struct,
                        _ => LspSymbolKind.Field
                    };
                    var childRange = ClampSelectionRange(scriptRange, m.Range);
                    var childSel = ClampSelectionRange(childRange, m.NameRange);
                    scriptChildren.Add(new LspDocumentSymbol(m.Name, m.TypeName, mKind, childRange, childSel));
                }
                symbols.Add(new LspDocumentSymbol(
                    "<script>",
                    $"{scriptChildren.Count} members",
                    LspSymbolKind.Module,
                    scriptRange,
                    FirstLineRange(scriptRange),
                    scriptChildren.Count > 0 ? scriptChildren : null));
            }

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
        }

        if (!ast.StyleSpan.IsEmpty)
        {
            var styleRange = buffer.GetRange(ast.StyleSpan.StartOffset, ast.StyleSpan.Length);
            var styleChildren = new List<LspDocumentSymbol>(indexed.LessVariables.Count + indexed.LessMixins.Count + ast.CssRules.Count);

            for (var i = 0; i < indexed.LessVariables.Count; i++)
            {
                var v = indexed.LessVariables[i];
                var r = ClampSelectionRange(styleRange, v.Range);
                styleChildren.Add(new LspDocumentSymbol(v.Name, v.RawValue, LspSymbolKind.Variable, r, ClampSelectionRange(r, v.NameRange)));
            }

            for (var i = 0; i < indexed.LessMixins.Count; i++)
            {
                var mx = indexed.LessMixins[i];
                var r = ClampSelectionRange(styleRange, mx.Range);
                styleChildren.Add(new LspDocumentSymbol($"{mx.Name}({mx.ParametersRaw})", "LESS mixin", LspSymbolKind.Function, r, ClampSelectionRange(r, mx.NameRange)));
            }

            for (var i = 0; i < ast.CssRules.Count; i++)
            {
                var rule = ast.CssRules[i];
                if (!string.IsNullOrEmpty(rule.SourceFilePath) &&
                    !string.Equals(WorkspaceSymbolIndex.NormalizeKey(rule.SourceFilePath!), indexed.NormalizedPath, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }
                var r = !rule.SelectorSpan.IsEmpty
                    ? ClampSelectionRange(styleRange, buffer.GetRange(rule.SelectorSpan.StartOffset, rule.SelectorSpan.Length))
                    : FirstLineRange(styleRange);
                styleChildren.Add(new LspDocumentSymbol(rule.Selector, $"{rule.Declarations.Count} declarations", LspSymbolKind.Class, r, r));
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

    /// <summary>Returns rich Markdown hover documentation for the symbol under <paramref name="position"/> across <c>.wowui</c>, <c>.cs</c>, <c>.css</c>, and <c>.less</c>.</summary>
    public LspHover? GetHover(string uri, LspPosition position)
    {
        ArgumentNullException.ThrowIfNull(position);

        var kind = ClassifyUri(uri);
        if (kind == DocumentKind.CSharp)
        {
            return GetCSharpFileHover(uri, position);
        }
        if (kind == DocumentKind.Style)
        {
            return GetExternalStyleHover(uri, position);
        }
        if (kind == DocumentKind.Svg)
        {
            return null;
        }

        if (!TryGetOpenWowDocument(uri, out var state) || state is null)
        {
            return null;
        }

        var buffer = state.Buffer;
        var indexed = state.Indexed;
        var ast = state.Ast;
        var offset = buffer.GetOffset(position);
        var lineText = buffer.GetLineText(position.Line);
        var col = Math.Clamp(position.Character, 0, lineText.Length);

        // 0. Path @import hover
        for (var i = 0; i < ast.Imports.Count; i++)
        {
            var imp = ast.Imports[i];
            if (!imp.IsPathImport || imp.Span.IsEmpty || offset < imp.Span.StartOffset || offset > imp.Span.EndOffset) continue;
            var res = _workspace.ResolvePath(indexed.FilePath, imp.Target);
            var span = (!imp.AliasSpan.IsEmpty && offset >= imp.AliasSpan.StartOffset && offset <= imp.AliasSpan.EndOffset)
                ? imp.AliasSpan
                : (imp.TargetSpan.IsEmpty ? imp.Span : imp.TargetSpan);
            var hr = buffer.GetRange(span.StartOffset, span.Length);

            if (imp.Kind == WowImportKind.ComponentFile && res.IsSuccess &&
                _workspace.TryGet(res.NormalizedPath, out var targetDoc) && targetDoc is not null)
            {
                var contract = _workspace.GetContractForWowDocument(targetDoc);
                if (contract is not null)
                {
                    return new LspHover(FormatComponentHover(contract), hr);
                }
            }
            if (imp.Kind == WowImportKind.SvgFile && res.IsSuccess &&
                _workspace.TryGetSvgDocument(res.NormalizedPath, out var svgDoc) && svgDoc is not null)
            {
                var exposedName = imp.IsAlias && !string.IsNullOrEmpty(imp.Alias)
                    ? imp.Alias!
                    : svgDoc.DerivedExportName;
                var contract = WorkspaceSymbolIndex.BuildSvgComponentContract(svgDoc, exposedName);
                return new LspHover(FormatComponentHover(contract), hr);
            }
            if (imp.Kind == WowImportKind.StyleFile && res.IsSuccess)
            {
                return new LspHover($"**WowUI Stylesheet Import** `{imp.Target}`\n\n- **Language**: `{imp.StyleLang ?? "css"}`\n- **Token Scope**: `{indexed.StyleTokenType}`\n- **Resolved**: `{res.ActualPath ?? res.NormalizedPath}`", hr);
            }
        }

        // 1. Design Token path hover
        if (TryExtractTokenPathAt(lineText, col, out var tokenPath, out var tStart, out var tEnd))
        {
            var hover = TryFormatTokenHover(indexed.StyleTokenType, tokenPath, position.Line, tStart, tEnd);
            if (hover is not null) return hover;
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
            var styleHover = TryFormatStyleHover(indexed.LessVariables, indexed.LessMixins, lineText, position.Line, col, offset);
            if (styleHover is not null) return styleHover;
        }

        // 4. Directives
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

        // 5. Template: Custom component tag, slot, component prop, or chained dot member
        if (IsInsideTemplateSection(buffer.Text, ast, offset))
        {
            if (TryExtractTagNameAt(lineText, col, out var tagName, out var tagStart, out var tagEnd) &&
                WowTemplateElement.IsPascalCaseComponentTag(tagName))
            {
                var res = _workspace.ResolveComponentContract(indexed, tagName);
                if (res.Status == ComponentResolutionStatus.Resolved && res.Contract is not null)
                {
                    var hr = new LspRange(new LspPosition(position.Line, tagStart), new LspPosition(position.Line, tagEnd));
                    return new LspHover(FormatComponentHover(res.Contract), hr);
                }
            }

            if (TryExtractQuotedAttributeValueAt(lineText, col, "slot", out var slotName, out var slStart, out var slEnd))
            {
                var parentComp = FindEnclosingParentCustomComponent(ast.TemplateRootNodes, offset);
                if (parentComp is not null)
                {
                    var parentRes = _workspace.ResolveComponentContract(indexed, parentComp.Tag);
                    if (parentRes.Status == ComponentResolutionStatus.Resolved && parentRes.Contract is not null)
                    {
                        var hr = new LspRange(new LspPosition(position.Line, slStart), new LspPosition(position.Line, slEnd));
                        return new LspHover($"**Component Slot** `{parentRes.Contract.Name}` → `slot=\"{slotName}\"`", hr);
                    }
                }
            }

            if (!IsInsideBracesOnLine(lineText, col) &&
                !IsInsideQuotesOnLine(lineText, col) &&
                TryFindEnclosingOpenTag(buffer.Text, ast.TemplateSpan.StartOffset, offset, out var enclosingTag) &&
                WowTemplateElement.IsPascalCaseComponentTag(enclosingTag) &&
                TryExtractIdentifierAt(lineText, col, out var attrName, out var aStart, out var aEnd))
            {
                var res = _workspace.ResolveComponentContract(indexed, enclosingTag);
                if (res.Status == ComponentResolutionStatus.Resolved && res.Contract is not null)
                {
                    var p = FindContractParameterForAttribute(res.Contract, attrName);
                    if (p is not null)
                    {
                        var hr = new LspRange(new LspPosition(position.Line, aStart), new LspPosition(position.Line, aEnd));
                        var defStr = string.IsNullOrEmpty(p.DefaultExpression) ? string.Empty : $" = {p.DefaultExpression}";
                        var prefix = p.IsFromParam ? "@param " : "public ";
                        return new LspHover($"**Component Parameter** `{res.Contract.Name}.{p.Name}`\n\n```csharp\n{prefix}{p.TypeName} {p.Name}{defStr}\n```", hr);
                    }
                }
            }
        }

        // 5b. Chained dot member hover (T.MyPlugins, Copy.Value.Saving, Drafts.SaveAsync)
        if (CSharpCompletionEngine.TryResolveChainedMemberAtCursor(_workspace, indexed, buffer.Text, offset, lineText, col, out var chainedMem, out var chainedOwner) &&
            chainedMem is not null &&
            TryExtractIdentifierAt(lineText, col, out _, out var cmStart, out var cmEnd))
        {
            var hr = new LspRange(new LspPosition(position.Line, cmStart), new LspPosition(position.Line, cmEnd));
            var ownerLabel = string.IsNullOrEmpty(chainedOwner) ? "`C#`" : $"`{chainedOwner}`";
            return new LspHover($"**WowUI {ownerLabel} {chainedMem.Kind}** `{chainedMem.Name}`\n\n```csharp\n{chainedMem.Signature}\n```", hr);
        }

        // 6. Local C# symbols (@for, @param, <script>, .wowui.cs code-behind) or workspace component/C# types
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

            var matchedMember = CSharpCompletionEngine.ResolveMemberInEnclosingScope(_workspace, indexed, ident, offset);
            if (matchedMember is not null)
            {
                var ownerTag = string.IsNullOrEmpty(matchedMember.OwnerTypeName)
                    ? "`<script>`"
                    : $"`{matchedMember.OwnerTypeName}`";
                return new LspHover($"**WowUI {ownerTag} {matchedMember.Kind}** `{matchedMember.Name}`\n\n```csharp\n{matchedMember.Signature}\n```", hr);
            }

            if (WowTemplateElement.IsPascalCaseComponentTag(ident))
            {
                var res = _workspace.ResolveComponentContract(indexed, ident);
                if (res.Status == ComponentResolutionStatus.Resolved && res.Contract is not null)
                {
                    return new LspHover(FormatComponentHover(res.Contract), hr);
                }

                var csType = _workspace.ResolveCSharpType(indexed, ident);
                if (csType is not null)
                {
                    return new LspHover($"**C# {csType.Kind}** `{(string.IsNullOrEmpty(csType.Namespace) ? csType.Name : csType.Namespace + "." + csType.Name)}`\n\n```csharp\n{csType.Signature}\n```", hr);
                }
            }
        }

        return null;
    }

    // =========================================================================
    // Internal parsing, cross-file diagnostics & external style diagnostics
    // =========================================================================

    private List<LspDiagnostic> ParseAndStore(string uri, IncrementalTextBuffer buffer)
    {
        var filePath = WorkspaceSymbolIndex.TryToLocalPath(uri) ?? uri;
        var ast = WowUiParser.Parse(filePath, buffer.Text, _workspace);
        var indexed = _workspace.IndexDocument(uri, buffer, ast, isOpenBuffer: true);
        var state = new OpenDocumentState(uri, buffer, ast, indexed);
        _documents[uri] = state;
        return BuildFullWowDiagnostics(state);
    }

    private List<LspDiagnostic> ReparseExisting(OpenDocumentState state)
    {
        var prevAst = state.Ast;
        var prevIndexed = state.Indexed;
        var filePath = WorkspaceSymbolIndex.TryToLocalPath(state.Uri) ?? state.Uri;
        var ast = WowUiParser.Parse(filePath, state.Buffer.Text, _workspace);
        state.Ast = ast;
        state.Indexed = _workspace.IndexDocument(state.Uri, state.Buffer, ast, isOpenBuffer: true, out var publicSurfaceChanged);
        state.LastEditChangedPublicSurface = publicSurfaceChanged;
        state.LastEditChangedStyleLinks =
            !string.Equals(prevIndexed.StyleTokenType, state.Indexed.StyleTokenType, StringComparison.Ordinal) ||
            !HaveSameStyleLinks(prevAst, ast);
        state.CachedProjection = null;
        return BuildFullWowDiagnostics(state);
    }

    private static bool HaveSameStyleLinks(WowUiDocument prev, WowUiDocument next)
    {
        if (prev.StyleSources.Count != next.StyleSources.Count) return false;
        for (var i = 0; i < prev.StyleSources.Count; i++)
        {
            if (prev.StyleSources[i].Kind != next.StyleSources[i].Kind ||
                !string.Equals(prev.StyleSources[i].ImportPath, next.StyleSources[i].ImportPath, StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }
        }
        if (prev.Imports.Count != next.Imports.Count) return false;
        for (var i = 0; i < prev.Imports.Count; i++)
        {
            if (prev.Imports[i].Kind != next.Imports[i].Kind ||
                !string.Equals(prev.Imports[i].Target, next.Imports[i].Target, StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }
        }
        return true;
    }

    private List<LspDiagnostic> ReindexOtherOpenDocument(OpenOtherDocumentState other)
    {
        var isTransient = _workspace.IsTransientDocument(other.Uri);
        if (other.Kind == DocumentKind.CSharp)
        {
            if (!isTransient)
            {
                _workspace.IndexCSharpDocument(other.Uri, other.Buffer.Text, isOpenBuffer: true);
                InvalidateOpenWowProjections();
            }
            return [];
        }

        if (other.Kind == DocumentKind.Svg)
        {
            if (isTransient)
            {
                var svgPath = WorkspaceSymbolIndex.TryToLocalPath(other.Uri) ?? other.Uri;
                return ConvertSvgDiagnostics(SvgAssetParser.Parse(svgPath, other.Buffer.Text), other.Buffer);
            }
            var indexedSvg = _workspace.IndexSvgDocument(other.Uri, other.Buffer.Text, isOpenBuffer: true);
            InvalidateOpenWowProjections();
            return ConvertSvgDiagnostics(indexedSvg.Document, other.Buffer);
        }

        if (!isTransient)
        {
            _workspace.IndexStyleDocument(other.Uri, other.Buffer.Text, isOpenBuffer: true);
            InvalidateOpenWowProjections();
        }
        return ComputeExternalStyleDiagnostics(other.Uri, other.Buffer.Text);
    }

    private void InvalidateOpenWowProjections()
    {
        foreach (var state in _documents.Values)
        {
            state.CachedProjection = null;
        }
    }

    private List<LspDiagnostic> BuildFullWowDiagnostics(OpenDocumentState state)
    {
        var list = ConvertDiagnostics(state.Ast, state.Indexed.NormalizedPath);
        ValidateCrossFileSemantics(state, list);
        return list;
    }

    private void ValidateCrossFileSemantics(OpenDocumentState state, List<LspDiagnostic> diags)
    {
        var indexed = state.Indexed;
        var ast = state.Ast;
        var buffer = state.Buffer;

        // 1. WOW026: Duplicate component export in same namespace (skip for transient VCS diff snapshots)
        if (!_workspace.IsTransientDocument(state.Uri)
            && _workspace.HasDuplicateComponentExport(indexed, out var conflictingUri))
        {
            var span = !ast.ComponentNameSpan.IsEmpty ? ast.ComponentNameSpan : ast.NamespaceSpan;
            var range = !span.IsEmpty
                ? buffer.GetRange(span.StartOffset, span.Length)
                : new LspRange(new LspPosition(0, 0), new LspPosition(0, Math.Max(1, ast.ComponentName.Length)));
            diags.Add(new LspDiagnostic(
                range,
                Severity: 1,
                "WOW026",
                "wowui",
                $"Duplicate component export '{indexed.FullName}' conflicts with '{Path.GetFileName(conflictingUri ?? string.Empty)}'."));
        }

        // 1b. WOW031: Surface SVG asset parse diagnostics on resolved .svg @import directives
        for (var i = 0; i < ast.Imports.Count; i++)
        {
            var imp = ast.Imports[i];
            if (imp.Kind != WowImportKind.SvgFile) continue;

            var res = _workspace.ResolvePath(indexed.FilePath, imp.Target);
            if (!res.IsSuccess || !_workspace.TryGetSvgDocument(res.NormalizedPath, out var svgDoc) || svgDoc is null)
            {
                continue;
            }

            var svgDiags = svgDoc.Document.Diagnostics;
            if (svgDiags.Count == 0) continue;

            var impSpan = !imp.TargetSpan.IsEmpty ? imp.TargetSpan : imp.Span;
            var impRange = !impSpan.IsEmpty
                ? buffer.GetRange(impSpan.StartOffset, impSpan.Length)
                : new LspRange(new LspPosition(Math.Max(0, imp.Line - 1), 0), new LspPosition(Math.Max(0, imp.Line - 1), 1));

            for (var d = 0; d < svgDiags.Count; d++)
            {
                var sd = svgDiags[d];
                var sev = sd.Severity switch
                {
                    WowDiagnosticSeverity.Error => 1,
                    WowDiagnosticSeverity.Warning => 2,
                    _ => 3
                };
                diags.Add(new LspDiagnostic(
                    impRange,
                    sev,
                    sd.Code,
                    "wowui",
                    $"{sd.Message} ({imp.Target}:{sd.Line},{sd.Column})"));
            }
        }

        // 2. Walk template AST to validate custom components, parameters, delegates, and slots
        ValidateTemplateNodes(state, ast.TemplateRootNodes, diags);
    }

    private void ValidateTemplateNodes(
        OpenDocumentState state,
        List<WowTemplateNode> nodes,
        List<LspDiagnostic> diags)
    {
        for (var i = 0; i < nodes.Count; i++)
        {
            var node = nodes[i];
            switch (node)
            {
                case WowTemplateElement elem:
                    if (elem.IsCustomComponent)
                    {
                        ValidateCustomComponentElement(state, elem, diags);
                    }
                    ValidateTemplateNodes(state, elem.ChildNodes, diags);
                    break;
                case WowSlotNode slot:
                    ValidateTemplateNodes(state, slot.FallbackChildren, diags);
                    break;
                case WowIfNode ifNode:
                    for (var b = 0; b < ifNode.Branches.Count; b++)
                    {
                        ValidateTemplateNodes(state, ifNode.Branches[b].Body, diags);
                    }
                    break;
                case WowForNode forNode:
                    ValidateTemplateNodes(state, forNode.Body, diags);
                    break;
                case WowSwitchNode switchNode:
                    for (var c = 0; c < switchNode.Cases.Count; c++)
                    {
                        ValidateTemplateNodes(state, switchNode.Cases[c].Body, diags);
                    }
                    break;
            }
        }
    }

    private void ValidateCustomComponentElement(
        OpenDocumentState state,
        WowTemplateElement elem,
        List<LspDiagnostic> diags)
    {
        var buffer = state.Buffer;
        var indexed = state.Indexed;
        var resolution = _workspace.ResolveComponentContract(indexed, elem.Tag);

        if (resolution.Status == ComponentResolutionStatus.Ambiguous)
        {
            var names = resolution.AmbiguousCandidates is not null
                ? string.Join(", ", resolution.AmbiguousCandidates.Select(c => c.FullName))
                : elem.Tag;
            diags.Add(new LspDiagnostic(
                SpanToRange(buffer, elem.TagSpan),
                Severity: 1,
                "WOW027",
                "wowui",
                $"Ambiguous component tag '<{elem.Tag}>' matches multiple components ({names}). Use an explicit '@import Alias = ...' or '@using Alias = ...' alias."));
            return;
        }

        if (resolution.Status == ComponentResolutionStatus.PathImportFailed)
        {
            // Path import itself already received WOW021/WOW022/WOW023; do NOT silently fall back!
            return;
        }

        if (resolution.Status == ComponentResolutionStatus.NotFound)
        {
            // Only emit WOW029 when tag matches a known non-component C# type in the workspace (avoid false positives on external NuGet types)
            if (_workspace.IsKnownNonComponentCSharpType(indexed, elem.Tag))
            {
                diags.Add(new LspDiagnostic(
                    SpanToRange(buffer, elem.TagSpan),
                    Severity: 1,
                    "WOW029",
                    "wowui",
                    $"Type '{elem.Tag}' does not inherit from WowComponent and cannot be used as a template component."));
                return;
            }

            // Emit WOW032 quick-fixable warning when tag matches known unimported component(s) in workspace or referenced assemblies
            var unimported = _workspace.FindComponentsBySimpleName(elem.Tag);
            if (unimported.Count > 0)
            {
                var nsList = unimported
                    .Select(static c => c.Namespace)
                    .Where(static n => !string.IsNullOrWhiteSpace(n))
                    .Distinct(StringComparer.Ordinal)
                    .ToArray();
                if (nsList.Length == 1)
                {
                    diags.Add(new LspDiagnostic(
                        SpanToRange(buffer, elem.TagSpan),
                        Severity: 2,
                        "WOW032",
                        "wowui",
                        $"Component '<{elem.Tag}>' is in namespace '{nsList[0]}'. Add '@using {nsList[0]};' (Quick Fix: Ctrl+.)."));
                }
                else if (nsList.Length > 1)
                {
                    diags.Add(new LspDiagnostic(
                        SpanToRange(buffer, elem.TagSpan),
                        Severity: 2,
                        "WOW032",
                        "wowui",
                        $"Component '<{elem.Tag}>' is not imported (found in: {string.Join(", ", nsList)}). Add '@using ...;' (Quick Fix: Ctrl+.)."));
                }
            }
            return;
        }

        var contract = resolution.Contract!;

        // 1. Constructibility check
        if (!contract.HasParameterlessConstructor)
        {
            diags.Add(new LspDiagnostic(
                SpanToRange(buffer, elem.TagSpan),
                Severity: 1,
                "WOW029",
                "wowui",
                $"Component '{contract.FullName}' does not have an accessible parameterless constructor and cannot be instantiated in a template."));
        }

        // 2. Attribute / parameter / delegate validation
        for (var a = 0; a < elem.AttributeNodes.Count; a++)
        {
            var attr = elem.AttributeNodes[a];
            if (attr.Kind is WowAttributeKind.SlotTarget or WowAttributeKind.Ref ||
                attr.Name is "slot" or "ref")
            {
                continue;
            }

            var matchedParam = FindContractParameterExact(contract, attr.Name);
            if (matchedParam is null)
            {
                // Lowercase `onClick` -> `OnClick` compatibility only when target explicitly declares `OnClick`
                if (string.Equals(attr.Name, "onClick", StringComparison.Ordinal))
                {
                    matchedParam = FindContractParameterExact(contract, "OnClick");
                }
            }

            if (matchedParam is null)
            {
                var attrSpan = !attr.NameSpan.IsEmpty ? attr.NameSpan : attr.Span;
                var readOnlyMatch = FindReadOnlyProperty(contract, attr.Name);
                if (readOnlyMatch is not null)
                {
                    diags.Add(new LspDiagnostic(
                        SpanToRange(buffer, attrSpan),
                        Severity: 1,
                        "WOW029",
                        "wowui",
                        $"Property '{attr.Name}' on component '{contract.Name}' is read-only ({readOnlyMatch.TypeName}) and cannot be assigned as a template parameter."));
                    continue;
                }

                if (WorkspaceSymbolIndex.FrameworkInternalProperties.Contains(attr.Name))
                {
                    diags.Add(new LspDiagnostic(
                        SpanToRange(buffer, attrSpan),
                        Severity: 1,
                        "WOW029",
                        "wowui",
                        $"Framework-internal property '{attr.Name}' on component '{contract.Name}' cannot be assigned as a template parameter."));
                    continue;
                }

                var suggestion = SuggestClosestParameter(contract, attr.Name);
                var hint = suggestion is not null
                    ? $" Did you mean '{suggestion.Name}: {suggestion.TypeName}'?"
                    : string.Empty;
                diags.Add(new LspDiagnostic(
                    SpanToRange(buffer, attrSpan),
                    Severity: 1,
                    "WOW029",
                    "wowui",
                    $"Unknown parameter '{attr.Name}' on component '{contract.Name}'.{hint}"));
                continue;
            }

            // 3. Event delegate mismatch: synchronous Action/Action<RoutedEvent> cannot receive async Task/ValueTask delegate
            if (matchedParam.IsSyncActionDelegate && attr.IsExpression)
            {
                var exprOffset = !attr.ValueSpan.IsEmpty ? attr.ValueSpan.StartOffset : attr.Span.StartOffset;
                if (CSharpCompletionEngine.IsAsyncDelegateExpression(_workspace, indexed, attr.Value, exprOffset))
                {
                    var errSpan = !attr.ValueSpan.IsEmpty ? attr.ValueSpan : attr.Span;
                    diags.Add(new LspDiagnostic(
                        SpanToRange(buffer, errSpan),
                        Severity: 1,
                        "WOW029",
                        "wowui",
                        $"Cannot assign async Task/ValueTask delegate '{attr.Value.Trim()}' to synchronous '{matchedParam.TypeName}' event '{contract.Name}.{matchedParam.Name}' (no silent task drop or async void)."));
                }
            }
        }

        // 4. Named slot validation (WOW030) when target component exposes static slot metadata
        if (!contract.HasDynamicSlots && (contract.StaticSlots.Count > 0 || contract.HasDefaultSlot))
        {
            ValidateDirectNamedSlots(buffer, contract, elem.ChildNodes, diags);
        }
    }

    private static void ValidateDirectNamedSlots(
        IncrementalTextBuffer buffer,
        ComponentContract targetContract,
        List<WowTemplateNode> children,
        List<LspDiagnostic> diags)
    {
        for (var i = 0; i < children.Count; i++)
        {
            switch (children[i])
            {
                case WowTemplateElement childElem:
                    for (var a = 0; a < childElem.AttributeNodes.Count; a++)
                    {
                        var attr = childElem.AttributeNodes[a];
                        if (attr.Kind != WowAttributeKind.SlotTarget && !string.Equals(attr.Name, "slot", StringComparison.Ordinal))
                        {
                            continue;
                        }
                        var slotName = attr.Value.Trim();
                        if (string.IsNullOrEmpty(slotName)) continue;

                        var exists = false;
                        for (var s = 0; s < targetContract.StaticSlots.Count; s++)
                        {
                            if (string.Equals(targetContract.StaticSlots[s].Name, slotName, StringComparison.Ordinal))
                            {
                                exists = true;
                                break;
                            }
                        }

                        if (!exists)
                        {
                            var avail = targetContract.StaticSlots.Count > 0
                                ? string.Join(", ", targetContract.StaticSlots.Where(s => !string.IsNullOrEmpty(s.Name)).Select(s => $"'{s.Name}'"))
                                : "(default slot only)";
                            var span = !attr.ValueSpan.IsEmpty ? attr.ValueSpan : attr.Span;
                            diags.Add(new LspDiagnostic(
                                SpanToRange(buffer, span),
                                Severity: 1,
                                "WOW030",
                                "wowui",
                                $"Unknown slot '{slotName}' on component '{targetContract.Name}'. Declared slots: {avail}."));
                        }
                    }
                    break;
                case WowIfNode ifNode:
                    for (var b = 0; b < ifNode.Branches.Count; b++)
                    {
                        ValidateDirectNamedSlots(buffer, targetContract, ifNode.Branches[b].Body, diags);
                    }
                    break;
                case WowForNode forNode:
                    ValidateDirectNamedSlots(buffer, targetContract, forNode.Body, diags);
                    break;
                case WowSwitchNode switchNode:
                    for (var c = 0; c < switchNode.Cases.Count; c++)
                    {
                        ValidateDirectNamedSlots(buffer, targetContract, switchNode.Cases[c].Body, diags);
                    }
                    break;
            }
        }
    }

    private List<LspDiagnostic> ComputeExternalStyleDiagnostics(string styleUri, string styleText)
    {
        var importers = _workspace.GetImportingComponentsForStyle(styleUri);
        if (importers.Count == 0)
        {
            return [];
        }

        var rawDiags = new List<WowDiagnostic>();
        var rules = LessCompiler.Compile(styleText, rawDiags);
        WowUiParser.ValidateExternalCssSelectors(rules, rawDiags);
        CssPropertyCatalog.ValidateDeclarations(rules, rawDiags);

        var result = ConvertRawDiagnostics(rawDiags);

        // Validate {token.*} expressions against each unique importing component's StyleTokenType
        var checkedTokenTypes = new HashSet<string>(StringComparer.Ordinal);
        var buf = new IncrementalTextBuffer(styleText);
        for (var i = 0; i < importers.Count; i++)
        {
            var tokenType = importers[i].StyleTokenType;
            if (!checkedTokenTypes.Add(tokenType)) continue;
            if (!DesignTokenCatalog.TryGetTokenType(tokenType, out _)) continue;

            ValidateStyleTokenReferences(buf, styleText, tokenType, importers[i].ComponentName, result);
        }

        return result;
    }

    private static void ValidateStyleTokenReferences(
        IncrementalTextBuffer buffer,
        string styleText,
        string tokenType,
        string importerComponentName,
        List<LspDiagnostic> diags)
    {
        var pos = 0;
        var len = styleText.Length;
        while (pos < len)
        {
            var idx = styleText.IndexOf("{token.", pos, StringComparison.Ordinal);
            if (idx < 0) break;

            var memberStart = idx + "{token.".Length;
            var scan = memberStart;
            while (scan < len && (WorkspaceSymbolIndex.IsIdentPart(styleText[scan]) || styleText[scan] == '.'))
            {
                scan++;
            }

            // Skip method invocations like {token.ColorPrimary.WithAlpha(128)}
            var memberPath = styleText.Substring(memberStart, scan - memberStart).TrimEnd('.');
            if (scan < len && styleText[scan] == '(')
            {
                var lastDot = memberPath.LastIndexOf('.');
                memberPath = lastDot > 0 ? memberPath.Substring(0, lastDot) : string.Empty;
            }

            if (memberPath.Length > 0 &&
                !DesignTokenCatalog.TryResolveMemberPath(tokenType, memberPath, out _, out _))
            {
                diags.Add(new LspDiagnostic(
                    buffer.GetRange(idx + 1, Math.Max(1, scan - (idx + 1))),
                    Severity: 1,
                    "WOW010",
                    "wowui",
                    $"Token member 'token.{memberPath}' does not exist on '{tokenType}' (imported by '{importerComponentName}')."));
            }

            pos = Math.Max(scan, idx + 7);
        }
    }

    private static List<LspDiagnostic> ConvertSvgDiagnostics(SvgAssetDocument svgDoc, IncrementalTextBuffer buffer)
    {
        var srcDiags = svgDoc.Diagnostics;
        if (srcDiags.Count == 0)
        {
            return [];
        }

        var list = new List<LspDiagnostic>(srcDiags.Count);
        var maxLine = Math.Max(0, buffer.LineCount - 1);
        for (var i = 0; i < srcDiags.Count; i++)
        {
            var d = srcDiags[i];
            var line0 = Math.Clamp(d.Line - 1, 0, maxLine);
            var lineText = buffer.GetLineText(line0);
            var startCol = Math.Clamp(d.Column - 1, 0, lineText.Length);
            var endCol = startCol;
            while (endCol < lineText.Length && (char.IsLetterOrDigit(lineText[endCol]) || lineText[endCol] is '_' or '-' or ':'))
            {
                endCol++;
            }
            if (endCol == startCol && startCol < lineText.Length)
            {
                endCol = startCol + 1;
            }

            var sev = d.Severity switch
            {
                WowDiagnosticSeverity.Error => 1,
                WowDiagnosticSeverity.Warning => 2,
                _ => 3
            };
            list.Add(new LspDiagnostic(
                new LspRange(new LspPosition(line0, startCol), new LspPosition(line0, endCol)),
                sev,
                d.Code,
                "wowui",
                d.Message));
        }

        return list;
    }

    private static List<LspDiagnostic> ConvertDiagnostics(WowUiDocument ast, string docNormalizedPath)
    {
        var list = new List<LspDiagnostic>(ast.Diagnostics.Count);
        for (var i = 0; i < ast.Diagnostics.Count; i++)
        {
            var d = ast.Diagnostics[i];
            if (!string.IsNullOrEmpty(d.FilePath) &&
                !string.Equals(WorkspaceSymbolIndex.NormalizeKey(d.FilePath!), docNormalizedPath, StringComparison.OrdinalIgnoreCase))
            {
                // Diagnostic belongs to an external imported stylesheet; reported on that stylesheet URI.
                continue;
            }
            list.Add(ConvertSingleDiagnostic(d));
        }
        return list;
    }

    private static List<LspDiagnostic> ConvertRawDiagnostics(List<WowDiagnostic> raw)
    {
        var list = new List<LspDiagnostic>(raw.Count);
        for (var i = 0; i < raw.Count; i++)
        {
            list.Add(ConvertSingleDiagnostic(raw[i]));
        }
        return list;
    }

    private static LspDiagnostic ConvertSingleDiagnostic(WowDiagnostic d)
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
        return new LspDiagnostic(
            new LspRange(new LspPosition(startLine, startCol), new LspPosition(endLine, endCol)),
            sev,
            d.Code,
            "wowui",
            d.Message);
    }

    // =========================================================================
    // C# file (.cs) & external style (.css/.less) completions, hover, definition
    // =========================================================================

    private List<LspCompletionItem> GetCSharpFileCompletions(string uri, LspPosition position)
    {
        if (!TryGetCSharpBufferAndFile(uri, out var buffer, out var csFile) || buffer is null || csFile is null)
        {
            return [];
        }

        var offset = buffer.GetOffset(position);
        var lineText = buffer.GetLineText(position.Line);
        var col = Math.Clamp(position.Character, 0, lineText.Length);
        var prefix = lineText.Substring(0, col);
        return CSharpCompletionEngine.GetCSharpFileCompletions(_workspace, csFile, buffer.Text, offset, prefix);
    }

    private LspLocation? GetCSharpFileDefinition(string uri, LspPosition position)
    {
        if (!TryGetCSharpBufferAndFile(uri, out var buffer, out var csFile) || buffer is null || csFile is null)
        {
            return null;
        }

        var offset = buffer.GetOffset(position);
        var lineText = buffer.GetLineText(position.Line);
        var col = Math.Clamp(position.Character, 0, lineText.Length);

        // 1. Inside .Slot("title", ...) chained after Ui.Component(() => new EditorCard ...)
        if (CSharpCompletionEngine.TryFindSlotStringContextInCSharp(buffer.Text, offset, out var slotTargetType) &&
            TryExtractQuotedStringAt(lineText, col, out var slotName, out _, out _))
        {
            var slotContract = _workspace.ResolveComponentFromCSharpFile(csFile, slotTargetType);
            if (slotContract is not null)
            {
                for (var i = 0; i < slotContract.StaticSlots.Count; i++)
                {
                    var s = slotContract.StaticSlots[i];
                    if (string.Equals(s.Name, slotName, StringComparison.Ordinal))
                    {
                        return new LspLocation(s.SourceUri ?? slotContract.PrimaryUri, s.Range);
                    }
                }
            }
        }

        if (!TryExtractIdentifierAt(lineText, col, out var ident, out _, out _))
        {
            return null;
        }

        // 2. Inside `new EditorCard { Copy = ..., Saving = ..., OnSave = ... }` at LHS property name
        if (CSharpCompletionEngine.TryFindEnclosingObjectInitializer(buffer.Text, offset, out var initTypeName, out var atMemberName) &&
            atMemberName)
        {
            var contract = _workspace.ResolveComponentFromCSharpFile(csFile, initTypeName);
            if (contract is not null)
            {
                var param = FindContractParameterExact(contract, ident);
                if (param is not null)
                {
                    return new LspLocation(param.SourceUri, param.NameRange);
                }
            }
        }

        // 3. Component class name (e.g. `new EditorCard` -> EditorCard.wowui)
        var targetContract = _workspace.ResolveComponentFromCSharpFile(csFile, ident);
        if (targetContract is not null && targetContract.WowDocument is not null)
        {
            return new LspLocation(targetContract.PrimaryUri, targetContract.DeclarationNameRange);
        }

        return null;
    }

    private LspHover? GetCSharpFileHover(string uri, LspPosition position)
    {
        if (!TryGetCSharpBufferAndFile(uri, out var buffer, out var csFile) || buffer is null || csFile is null)
        {
            return null;
        }

        var offset = buffer.GetOffset(position);
        var lineText = buffer.GetLineText(position.Line);
        var col = Math.Clamp(position.Character, 0, lineText.Length);
        if (!TryExtractIdentifierAt(lineText, col, out var ident, out var idStart, out var idEnd))
        {
            return null;
        }

        var hr = new LspRange(new LspPosition(position.Line, idStart), new LspPosition(position.Line, idEnd));

        if (CSharpCompletionEngine.TryFindEnclosingObjectInitializer(buffer.Text, offset, out var initTypeName, out var atMemberName) &&
            atMemberName)
        {
            var contract = _workspace.ResolveComponentFromCSharpFile(csFile, initTypeName);
            if (contract is not null)
            {
                var param = FindContractParameterExact(contract, ident);
                if (param is not null)
                {
                    var defStr = string.IsNullOrEmpty(param.DefaultExpression) ? string.Empty : $" = {param.DefaultExpression}";
                    return new LspHover($"**WowUI Component Parameter** `{contract.Name}.{param.Name}`\n\n```csharp\npublic {param.TypeName} {param.Name}{defStr};\n```", hr);
                }
            }
        }

        var comp = _workspace.ResolveComponentFromCSharpFile(csFile, ident);
        if (comp is not null && comp.WowDocument is not null)
        {
            return new LspHover(FormatComponentHover(comp), hr);
        }

        return null;
    }

    private List<LspCompletionItem> GetExternalStyleCompletions(string uri, LspPosition position)
    {
        if (!TryGetStyleBufferAndFile(uri, out var buffer, out var styleFile) || buffer is null || styleFile is null)
        {
            return [];
        }

        var offset = buffer.GetOffset(position);
        var lineText = buffer.GetLineText(position.Line);
        var col = Math.Clamp(position.Character, 0, lineText.Length);
        var prefix = lineText.Substring(0, col);
        var tokenType = ResolveEffectiveTokenTypeForStyle(uri);
        var isLess = string.Equals(styleFile.Lang, "less", StringComparison.OrdinalIgnoreCase);

        return GetStyleCompletionsCore(isLess, tokenType, styleFile.LessVariables, styleFile.LessMixins, offset, prefix);
    }

    private LspLocation? GetExternalStyleDefinition(string uri, LspPosition position)
    {
        if (!TryGetStyleBufferAndFile(uri, out var buffer, out var styleFile) || buffer is null || styleFile is null)
        {
            return null;
        }

        var offset = buffer.GetOffset(position);
        var lineText = buffer.GetLineText(position.Line);
        var col = Math.Clamp(position.Character, 0, lineText.Length);
        return ResolveStyleDefinitionInLists(uri, styleFile.LessVariables, styleFile.LessMixins, lineText, col, offset);
    }

    private LspHover? GetExternalStyleHover(string uri, LspPosition position)
    {
        if (!TryGetStyleBufferAndFile(uri, out var buffer, out var styleFile) || buffer is null || styleFile is null)
        {
            return null;
        }

        var offset = buffer.GetOffset(position);
        var lineText = buffer.GetLineText(position.Line);
        var col = Math.Clamp(position.Character, 0, lineText.Length);
        var tokenType = ResolveEffectiveTokenTypeForStyle(uri);

        if (TryExtractTokenPathAt(lineText, col, out var tokenPath, out var tStart, out var tEnd))
        {
            var tokenHover = TryFormatTokenHover(tokenType, tokenPath, position.Line, tStart, tEnd);
            if (tokenHover is not null) return tokenHover;
        }

        return TryFormatStyleHover(styleFile.LessVariables, styleFile.LessMixins, lineText, position.Line, col, offset);
    }

    private string ResolveEffectiveTokenTypeForStyle(string styleUri)
    {
        var importers = _workspace.GetImportingComponentsForStyle(styleUri);
        for (var i = 0; i < importers.Count; i++)
        {
            if (importers[i].IsOpenBuffer) return importers[i].StyleTokenType;
        }
        return importers.Count > 0 ? importers[0].StyleTokenType : "AliasToken";
    }

    // =========================================================================
    // Reverse reference collectors
    // =========================================================================

    private void CollectReferencesFromCSharpCursor(
        string csUri,
        LspPosition position,
        bool includeDeclaration,
        Action<string, LspRange> addLoc)
    {
        if (!TryGetCSharpBufferAndFile(csUri, out var buffer, out var csFile) || buffer is null || csFile is null)
        {
            return;
        }

        var offset = buffer.GetOffset(position);
        var lineText = buffer.GetLineText(position.Line);
        var col = Math.Clamp(position.Character, 0, lineText.Length);

        // 1. Inside .Slot("title", ...)
        if (CSharpCompletionEngine.TryFindSlotStringContextInCSharp(buffer.Text, offset, out var slotCompType) &&
            TryExtractQuotedStringAt(lineText, col, out var slotName, out _, out _))
        {
            var slotContract = _workspace.ResolveComponentFromCSharpFile(csFile, slotCompType);
            if (slotContract is not null)
            {
                CollectSlotReferences(slotContract, slotName, includeDeclaration, addLoc);
                return;
            }
        }

        if (!TryExtractIdentifierAt(lineText, col, out var ident, out _, out _))
        {
            return;
        }

        // 2. Inside `new EditorCard { Copy = ... }` object initializer prop
        if (CSharpCompletionEngine.TryFindEnclosingObjectInitializer(buffer.Text, offset, out var initTypeName, out var atMemberName) &&
            atMemberName)
        {
            var initContract = _workspace.ResolveComponentFromCSharpFile(csFile, initTypeName);
            if (initContract is not null)
            {
                var param = FindContractParameterExact(initContract, ident);
                if (param is not null)
                {
                    CollectComponentParameterReferences(initContract, param, includeDeclaration, addLoc);
                    return;
                }
            }
        }

        // 3. Cursor on a class declaration or member declaration inside this .cs file (e.g. SaveButton, Busy, SaveTxtAsync)
        for (var i = 0; i < csFile.Types.Count; i++)
        {
            var t = csFile.Types[i];
            if (IsPositionInsideRange(position, t.NameRange))
            {
                var contract = FindContractByNamespaceAndName(t.Namespace, t.Name);
                if (contract is not null)
                {
                    CollectComponentTypeReferences(contract, includeDeclaration, addLoc);
                    return;
                }
            }

            if (offset >= t.BodyStartOffset && offset <= t.BodyEndOffset)
            {
                var enclosingContract = FindContractByNamespaceAndName(t.Namespace, t.Name);
                if (enclosingContract is not null)
                {
                    var param = FindContractParameterExact(enclosingContract, ident);
                    if (param is not null)
                    {
                        CollectComponentParameterReferences(enclosingContract, param, includeDeclaration, addLoc);
                        return;
                    }

                    for (var m = 0; m < t.Members.Count; m++)
                    {
                        if (string.Equals(t.Members[m].Name, ident, StringComparison.Ordinal))
                        {
                            CollectCodeBehindMemberReferences(enclosingContract, t.Members[m], includeDeclaration, addLoc);
                            return;
                        }
                    }
                }
            }
        }

        // 4. Cursor on a reference to a component type (e.g. `EditorCard` in OwnerPage.cs)
        var refContract = _workspace.ResolveComponentFromCSharpFile(csFile, ident);
        if (refContract is not null)
        {
            CollectComponentTypeReferences(refContract, includeDeclaration, addLoc);
        }
    }

    private void CollectComponentTypeReferences(ComponentContract contract, bool includeDeclaration, Action<string, LspRange> addLoc)
    {
        if (contract.SvgDocument is not null)
        {
            CollectSvgAssetReferences(contract.SvgDocument, includeDeclaration, addLoc);
            return;
        }

        if (includeDeclaration)
        {
            addLoc(contract.PrimaryUri, contract.DeclarationNameRange);
            for (var i = 0; i < contract.PartialCSharpTypes.Count; i++)
            {
                addLoc(contract.PartialCSharpTypes[i].Uri, contract.PartialCSharpTypes[i].NameRange);
            }
        }

        // Scan all .wowui documents (open buffers already live in _workspace.AllDocuments!)
        foreach (var doc in _workspace.AllDocuments)
        {
            var buf = GetBufferForIndexedWow(doc);
            // @import references
            for (var i = 0; i < doc.Ast.Imports.Count; i++)
            {
                var imp = doc.Ast.Imports[i];
                if (imp.Kind == WowImportKind.ComponentFile)
                {
                    var res = _workspace.ResolvePath(doc.FilePath, imp.Target);
                    if (res.IsSuccess && contract.WowDocument is not null &&
                        string.Equals(WorkspaceSymbolIndex.NormalizeKey(res.NormalizedPath), contract.WowDocument.NormalizedPath, StringComparison.OrdinalIgnoreCase))
                    {
                        var span = !imp.TargetSpan.IsEmpty ? imp.TargetSpan : imp.Span;
                        addLoc(doc.Uri, SpanToRange(buf, span));
                    }
                }
                else if (imp.Kind == WowImportKind.NamespaceOrType &&
                         string.Equals(imp.Target, contract.FullName, StringComparison.Ordinal))
                {
                    var span = !imp.TargetSpan.IsEmpty ? imp.TargetSpan : imp.Span;
                    addLoc(doc.Uri, SpanToRange(buf, span));
                }
            }

            // @using alias references
            for (var i = 0; i < doc.Ast.UsingDirectives.Count; i++)
            {
                var ud = doc.Ast.UsingDirectives[i];
                if (ud.IsAlias && string.Equals(ud.Target, contract.FullName, StringComparison.Ordinal))
                {
                    var span = !ud.TargetSpan.IsEmpty ? ud.TargetSpan : ud.Span;
                    addLoc(doc.Uri, SpanToRange(buf, span));
                }
            }

            // Template tag usages
            CollectTemplateTagReferences(doc, buf, doc.Ast.TemplateRootNodes, contract, addLoc);
        }

        // Scan all .cs files where contract is visible
        foreach (var csFile in _workspace.AllCSharpFiles)
        {
            var resolved = _workspace.ResolveComponentFromCSharpFile(csFile, contract.Name);
            if (resolved is null || !string.Equals(resolved.FullName, contract.FullName, StringComparison.Ordinal))
            {
                continue;
            }

            var buf = new IncrementalTextBuffer(csFile.SourceText);
            ScanCSharpIdentifierOccurrences(csFile.SourceText, 0, csFile.SourceText.Length, contract.Name, (s, len) =>
            {
                var r = buf.GetRange(s, len);
                if (!includeDeclaration && IsDeclarationRangeOfContract(contract, csFile.Uri, r))
                {
                    return;
                }
                addLoc(csFile.Uri, r);
            });
        }
    }

    private void CollectTemplateTagReferences(
        IndexedWowDocument doc,
        IncrementalTextBuffer buf,
        List<WowTemplateNode> nodes,
        ComponentContract targetContract,
        Action<string, LspRange> addLoc)
    {
        for (var i = 0; i < nodes.Count; i++)
        {
            switch (nodes[i])
            {
                case WowTemplateElement elem:
                    if (elem.IsCustomComponent)
                    {
                        var res = _workspace.ResolveComponentContract(doc, elem.Tag);
                        if (res.Status == ComponentResolutionStatus.Resolved &&
                            res.Contract is not null &&
                            string.Equals(res.Contract.FullName, targetContract.FullName, StringComparison.Ordinal))
                        {
                            if (!elem.TagSpan.IsEmpty) addLoc(doc.Uri, SpanToRange(buf, elem.TagSpan));
                            if (!elem.CloseTagSpan.IsEmpty) addLoc(doc.Uri, SpanToRange(buf, elem.CloseTagSpan));
                        }
                    }
                    CollectTemplateTagReferences(doc, buf, elem.ChildNodes, targetContract, addLoc);
                    break;
                case WowSlotNode slot:
                    CollectTemplateTagReferences(doc, buf, slot.FallbackChildren, targetContract, addLoc);
                    break;
                case WowIfNode ifNode:
                    for (var b = 0; b < ifNode.Branches.Count; b++)
                    {
                        CollectTemplateTagReferences(doc, buf, ifNode.Branches[b].Body, targetContract, addLoc);
                    }
                    break;
                case WowForNode forNode:
                    CollectTemplateTagReferences(doc, buf, forNode.Body, targetContract, addLoc);
                    break;
                case WowSwitchNode switchNode:
                    for (var c = 0; c < switchNode.Cases.Count; c++)
                    {
                        CollectTemplateTagReferences(doc, buf, switchNode.Cases[c].Body, targetContract, addLoc);
                    }
                    break;
            }
        }
    }

    private void CollectComponentParameterReferences(
        ComponentContract owner,
        ComponentContractMember param,
        bool includeDeclaration,
        Action<string, LspRange> addLoc)
    {
        if (includeDeclaration)
        {
            addLoc(param.SourceUri, param.NameRange);
        }

        // 1. Uses inside owner's own .wowui script & template expressions
        if (owner.WowDocument is not null)
        {
            var ownerDoc = owner.WowDocument;
            var ownerBuf = GetBufferForIndexedWow(ownerDoc);
            if (!ownerDoc.Ast.ScriptSpan.IsEmpty)
            {
                ScanCSharpIdentifierOccurrences(ownerBuf.Text, ownerDoc.Ast.ScriptSpan.StartOffset, ownerDoc.Ast.ScriptSpan.EndOffset, param.Name, (s, len) =>
                {
                    addLoc(ownerDoc.Uri, ownerBuf.GetRange(s, len));
                });
            }
            CollectTemplateExpressionIdentifierReferences(ownerDoc.Uri, ownerBuf, ownerDoc.Ast.TemplateRootNodes, param.Name, addLoc);
        }

        // 2. Attribute assignments across ALL .wowui documents
        foreach (var doc in _workspace.AllDocuments)
        {
            var buf = GetBufferForIndexedWow(doc);
            CollectTemplateAttributeReferences(doc, buf, doc.Ast.TemplateRootNodes, owner, param.Name, addLoc);
        }

        // 3. C# object initializers `new Owner { Param = ... }` and member uses inside partial/owning .cs files
        foreach (var csFile in _workspace.AllCSharpFiles)
        {
            var buf = new IncrementalTextBuffer(csFile.SourceText);
            var isOwnerFile = owner.AllSourceUris.Any(u =>
                string.Equals(WorkspaceSymbolIndex.NormalizeKey(u), csFile.NormalizedPath, StringComparison.OrdinalIgnoreCase));
            var visibleComp = _workspace.ResolveComponentFromCSharpFile(csFile, owner.Name);
            var canReference = isOwnerFile ||
                               (visibleComp is not null && string.Equals(visibleComp.FullName, owner.FullName, StringComparison.Ordinal));
            if (!canReference) continue;

            ScanCSharpIdentifierOccurrences(csFile.SourceText, 0, csFile.SourceText.Length, param.Name, (s, len) =>
            {
                var r = buf.GetRange(s, len);
                if (!includeDeclaration &&
                    string.Equals(WorkspaceSymbolIndex.NormalizeKey(csFile.Uri), WorkspaceSymbolIndex.NormalizeKey(param.SourceUri), StringComparison.OrdinalIgnoreCase) &&
                    r.Equals(param.NameRange))
                {
                    return;
                }

                if (isOwnerFile)
                {
                    addLoc(csFile.Uri, r);
                    return;
                }

                // External .cs file: match inside `new Owner { Param = ... }` or `.Param`
                if (CSharpCompletionEngine.TryFindEnclosingObjectInitializer(csFile.SourceText, s + 1, out var initType, out var atMember) &&
                    atMember)
                {
                    var initComp = _workspace.ResolveComponentFromCSharpFile(csFile, initType);
                    if (initComp is not null && string.Equals(initComp.FullName, owner.FullName, StringComparison.Ordinal))
                    {
                        addLoc(csFile.Uri, r);
                    }
                }
            });
        }
    }

    private void CollectTemplateAttributeReferences(
        IndexedWowDocument doc,
        IncrementalTextBuffer buf,
        List<WowTemplateNode> nodes,
        ComponentContract owner,
        string paramName,
        Action<string, LspRange> addLoc)
    {
        for (var i = 0; i < nodes.Count; i++)
        {
            switch (nodes[i])
            {
                case WowTemplateElement elem:
                    if (elem.IsCustomComponent)
                    {
                        var res = _workspace.ResolveComponentContract(doc, elem.Tag);
                        if (res.Status == ComponentResolutionStatus.Resolved &&
                            res.Contract is not null &&
                            string.Equals(res.Contract.FullName, owner.FullName, StringComparison.Ordinal))
                        {
                            for (var a = 0; a < elem.AttributeNodes.Count; a++)
                            {
                                var attr = elem.AttributeNodes[a];
                                var matches = string.Equals(attr.Name, paramName, StringComparison.Ordinal) ||
                                              (paramName == "OnClick" && string.Equals(attr.Name, "onClick", StringComparison.Ordinal));
                                if (matches)
                                {
                                    var span = !attr.NameSpan.IsEmpty ? attr.NameSpan : attr.Span;
                                    addLoc(doc.Uri, SpanToRange(buf, span));
                                }
                            }
                        }
                    }
                    CollectTemplateAttributeReferences(doc, buf, elem.ChildNodes, owner, paramName, addLoc);
                    break;
                case WowSlotNode slot:
                    CollectTemplateAttributeReferences(doc, buf, slot.FallbackChildren, owner, paramName, addLoc);
                    break;
                case WowIfNode ifNode:
                    for (var b = 0; b < ifNode.Branches.Count; b++)
                    {
                        CollectTemplateAttributeReferences(doc, buf, ifNode.Branches[b].Body, owner, paramName, addLoc);
                    }
                    break;
                case WowForNode forNode:
                    CollectTemplateAttributeReferences(doc, buf, forNode.Body, owner, paramName, addLoc);
                    break;
                case WowSwitchNode switchNode:
                    for (var c = 0; c < switchNode.Cases.Count; c++)
                    {
                        CollectTemplateAttributeReferences(doc, buf, switchNode.Cases[c].Body, owner, paramName, addLoc);
                    }
                    break;
            }
        }
    }

    private void CollectCodeBehindMemberReferences(
        ComponentContract owner,
        IndexedScriptMember member,
        bool includeDeclaration,
        Action<string, LspRange> addLoc)
    {
        var defUri = member.SourceUri ?? owner.PrimaryUri;
        if (includeDeclaration)
        {
            addLoc(defUri, member.NameRange);
        }

        if (owner.WowDocument is not null)
        {
            var doc = owner.WowDocument;
            var buf = GetBufferForIndexedWow(doc);
            if (!doc.Ast.ScriptSpan.IsEmpty)
            {
                ScanCSharpIdentifierOccurrences(buf.Text, doc.Ast.ScriptSpan.StartOffset, doc.Ast.ScriptSpan.EndOffset, member.Name, (s, len) =>
                {
                    var r = buf.GetRange(s, len);
                    if (!includeDeclaration && string.Equals(WorkspaceSymbolIndex.NormalizeKey(doc.Uri), WorkspaceSymbolIndex.NormalizeKey(defUri), StringComparison.OrdinalIgnoreCase) && r.Equals(member.NameRange))
                    {
                        return;
                    }
                    addLoc(doc.Uri, r);
                });
            }
            CollectTemplateExpressionIdentifierReferences(doc.Uri, buf, doc.Ast.TemplateRootNodes, member.Name, addLoc);
        }

        for (var i = 0; i < owner.PartialCSharpTypes.Count; i++)
        {
            var part = owner.PartialCSharpTypes[i];
            if (!_workspace.TryGetCSharpFile(part.Uri, out var csFile) || csFile is null) continue;
            var buf = new IncrementalTextBuffer(csFile.SourceText);
            var end = Math.Min(csFile.SourceText.Length, part.BodyEndOffset);
            var start = Math.Max(0, part.BodyStartOffset);
            ScanCSharpIdentifierOccurrences(csFile.SourceText, start, end, member.Name, (s, len) =>
            {
                var r = buf.GetRange(s, len);
                if (!includeDeclaration && string.Equals(WorkspaceSymbolIndex.NormalizeKey(csFile.Uri), WorkspaceSymbolIndex.NormalizeKey(defUri), StringComparison.OrdinalIgnoreCase) && r.Equals(member.NameRange))
                {
                    return;
                }
                addLoc(csFile.Uri, r);
            });
        }
    }

    private void CollectSlotReferences(
        ComponentContract owner,
        string slotName,
        bool includeDeclaration,
        Action<string, LspRange> addLoc)
    {
        if (includeDeclaration)
        {
            for (var i = 0; i < owner.StaticSlots.Count; i++)
            {
                if (string.Equals(owner.StaticSlots[i].Name, slotName, StringComparison.Ordinal))
                {
                    addLoc(owner.StaticSlots[i].SourceUri ?? owner.PrimaryUri, owner.StaticSlots[i].Range);
                }
            }
        }

        // Scan all .wowui documents for `slot="slotName"` children under `<Owner>`
        foreach (var doc in _workspace.AllDocuments)
        {
            var buf = GetBufferForIndexedWow(doc);
            CollectTemplateSlotUsageReferences(doc, buf, doc.Ast.TemplateRootNodes, owner, slotName, addLoc);
        }

        // Scan all .cs files for `.Slot("slotName", ...)` chained on `Ui.Component(() => new Owner ...)`
        var needle = $".Slot(\"{slotName}\"";
        foreach (var csFile in _workspace.AllCSharpFiles)
        {
            var src = csFile.SourceText;
            var pos = 0;
            IncrementalTextBuffer? buf = null;
            while (pos < src.Length)
            {
                var idx = src.IndexOf(needle, pos, StringComparison.Ordinal);
                if (idx < 0) break;
                var nameOffset = idx + ".Slot(\"".Length;
                if (CSharpCompletionEngine.TryFindSlotStringContextInCSharp(src, nameOffset + 1, out var targetType))
                {
                    var comp = _workspace.ResolveComponentFromCSharpFile(csFile, targetType);
                    if (comp is not null && string.Equals(comp.FullName, owner.FullName, StringComparison.Ordinal))
                    {
                        buf ??= new IncrementalTextBuffer(src);
                        addLoc(csFile.Uri, buf.GetRange(nameOffset, slotName.Length));
                    }
                }
                pos = nameOffset + slotName.Length;
            }
        }
    }

    private void CollectTemplateSlotUsageReferences(
        IndexedWowDocument doc,
        IncrementalTextBuffer buf,
        List<WowTemplateNode> nodes,
        ComponentContract owner,
        string slotName,
        Action<string, LspRange> addLoc)
    {
        for (var i = 0; i < nodes.Count; i++)
        {
            switch (nodes[i])
            {
                case WowTemplateElement elem:
                    if (elem.IsCustomComponent)
                    {
                        var res = _workspace.ResolveComponentContract(doc, elem.Tag);
                        if (res.Status == ComponentResolutionStatus.Resolved &&
                            res.Contract is not null &&
                            string.Equals(res.Contract.FullName, owner.FullName, StringComparison.Ordinal))
                        {
                            CollectDirectSlotAttrUsages(doc.Uri, buf, elem.ChildNodes, slotName, addLoc);
                        }
                    }
                    CollectTemplateSlotUsageReferences(doc, buf, elem.ChildNodes, owner, slotName, addLoc);
                    break;
                case WowSlotNode slot:
                    CollectTemplateSlotUsageReferences(doc, buf, slot.FallbackChildren, owner, slotName, addLoc);
                    break;
                case WowIfNode ifNode:
                    for (var b = 0; b < ifNode.Branches.Count; b++)
                    {
                        CollectTemplateSlotUsageReferences(doc, buf, ifNode.Branches[b].Body, owner, slotName, addLoc);
                    }
                    break;
                case WowForNode forNode:
                    CollectTemplateSlotUsageReferences(doc, buf, forNode.Body, owner, slotName, addLoc);
                    break;
                case WowSwitchNode switchNode:
                    for (var c = 0; c < switchNode.Cases.Count; c++)
                    {
                        CollectTemplateSlotUsageReferences(doc, buf, switchNode.Cases[c].Body, owner, slotName, addLoc);
                    }
                    break;
            }
        }
    }

    private static void CollectDirectSlotAttrUsages(
        string uri,
        IncrementalTextBuffer buf,
        List<WowTemplateNode> children,
        string slotName,
        Action<string, LspRange> addLoc)
    {
        for (var i = 0; i < children.Count; i++)
        {
            switch (children[i])
            {
                case WowTemplateElement child:
                    for (var a = 0; a < child.AttributeNodes.Count; a++)
                    {
                        var attr = child.AttributeNodes[a];
                        if ((attr.Kind == WowAttributeKind.SlotTarget || string.Equals(attr.Name, "slot", StringComparison.Ordinal)) &&
                            string.Equals(attr.Value.Trim(), slotName, StringComparison.Ordinal))
                        {
                            var span = !attr.ValueSpan.IsEmpty ? attr.ValueSpan : attr.Span;
                            addLoc(uri, SpanToRange(buf, span));
                        }
                    }
                    break;
                case WowIfNode ifNode:
                    for (var b = 0; b < ifNode.Branches.Count; b++) CollectDirectSlotAttrUsages(uri, buf, ifNode.Branches[b].Body, slotName, addLoc);
                    break;
                case WowForNode forNode:
                    CollectDirectSlotAttrUsages(uri, buf, forNode.Body, slotName, addLoc);
                    break;
                case WowSwitchNode switchNode:
                    for (var c = 0; c < switchNode.Cases.Count; c++) CollectDirectSlotAttrUsages(uri, buf, switchNode.Cases[c].Body, slotName, addLoc);
                    break;
            }
        }
    }

    private void CollectStyleImportReferences(string styleUriOrPath, Action<string, LspRange> addLoc)
    {
        var styleKey = WorkspaceSymbolIndex.NormalizeKey(styleUriOrPath);
        foreach (var doc in _workspace.AllDocuments)
        {
            IncrementalTextBuffer? buf = null;
            for (var i = 0; i < doc.Ast.Imports.Count; i++)
            {
                var imp = doc.Ast.Imports[i];
                if (imp.Kind != WowImportKind.StyleFile) continue;
                var res = _workspace.ResolvePath(doc.FilePath, imp.Target);
                if (res.IsSuccess && string.Equals(WorkspaceSymbolIndex.NormalizeKey(res.NormalizedPath), styleKey, StringComparison.OrdinalIgnoreCase))
                {
                    buf ??= GetBufferForIndexedWow(doc);
                    var span = !imp.TargetSpan.IsEmpty ? imp.TargetSpan : imp.Span;
                    addLoc(doc.Uri, SpanToRange(buf, span));
                }
            }
        }
    }

    private void CollectSvgAssetReferences(IndexedSvgDocument svgDoc, bool includeDeclaration, Action<string, LspRange> addLoc)
    {
        if (includeDeclaration)
        {
            addLoc(svgDoc.Uri, new LspRange(new LspPosition(0, 0), new LspPosition(0, 0)));
        }

        var svgKey = svgDoc.NormalizedPath;
        var svgContract = WorkspaceSymbolIndex.BuildSvgComponentContract(svgDoc, svgDoc.DerivedExportName);
        foreach (var doc in _workspace.AllDocuments)
        {
            IncrementalTextBuffer? buf = null;
            var importsThisSvg = false;
            for (var i = 0; i < doc.Ast.Imports.Count; i++)
            {
                var imp = doc.Ast.Imports[i];
                if (imp.Kind != WowImportKind.SvgFile) continue;
                var res = _workspace.ResolvePath(doc.FilePath, imp.Target);
                if (res.IsSuccess && string.Equals(WorkspaceSymbolIndex.NormalizeKey(res.NormalizedPath), svgKey, StringComparison.OrdinalIgnoreCase))
                {
                    importsThisSvg = true;
                    buf ??= GetBufferForIndexedWow(doc);
                    var span = !imp.TargetSpan.IsEmpty ? imp.TargetSpan : imp.Span;
                    addLoc(doc.Uri, SpanToRange(buf, span));
                }
            }

            if (importsThisSvg)
            {
                buf ??= GetBufferForIndexedWow(doc);
                CollectTemplateTagReferences(doc, buf, doc.Ast.TemplateRootNodes, svgContract, addLoc);
            }
        }
    }

    private static void CollectTemplateExpressionIdentifierReferences(
        string uri,
        IncrementalTextBuffer buf,
        List<WowTemplateNode> nodes,
        string ident,
        Action<string, LspRange> addLoc)
    {
        for (var i = 0; i < nodes.Count; i++)
        {
            switch (nodes[i])
            {
                case WowTemplateInterpolationNode interp:
                    if (!interp.ExpressionSpan.IsEmpty)
                    {
                        ScanCSharpIdentifierOccurrences(buf.Text, interp.ExpressionSpan.StartOffset, interp.ExpressionSpan.EndOffset, ident, (s, len) => addLoc(uri, buf.GetRange(s, len)));
                    }
                    break;
                case WowTemplateElement elem:
                    for (var a = 0; a < elem.AttributeNodes.Count; a++)
                    {
                        var attr = elem.AttributeNodes[a];
                        if (attr.IsExpression && !attr.ValueSpan.IsEmpty)
                        {
                            ScanCSharpIdentifierOccurrences(buf.Text, attr.ValueSpan.StartOffset, attr.ValueSpan.EndOffset, ident, (s, len) => addLoc(uri, buf.GetRange(s, len)));
                        }
                    }
                    CollectTemplateExpressionIdentifierReferences(uri, buf, elem.ChildNodes, ident, addLoc);
                    break;
                case WowSlotNode slot:
                    CollectTemplateExpressionIdentifierReferences(uri, buf, slot.FallbackChildren, ident, addLoc);
                    break;
                case WowIfNode ifNode:
                    for (var b = 0; b < ifNode.Branches.Count; b++)
                    {
                        var br = ifNode.Branches[b];
                        if (!br.ConditionSpan.IsEmpty)
                        {
                            ScanCSharpIdentifierOccurrences(buf.Text, br.ConditionSpan.StartOffset, br.ConditionSpan.EndOffset, ident, (s, len) => addLoc(uri, buf.GetRange(s, len)));
                        }
                        CollectTemplateExpressionIdentifierReferences(uri, buf, br.Body, ident, addLoc);
                    }
                    break;
                case WowForNode forNode:
                    if (!forNode.SourceSpan.IsEmpty)
                    {
                        ScanCSharpIdentifierOccurrences(buf.Text, forNode.SourceSpan.StartOffset, forNode.SourceSpan.EndOffset, ident, (s, len) => addLoc(uri, buf.GetRange(s, len)));
                    }
                    if (!forNode.KeySpan.IsEmpty)
                    {
                        ScanCSharpIdentifierOccurrences(buf.Text, forNode.KeySpan.StartOffset, forNode.KeySpan.EndOffset, ident, (s, len) => addLoc(uri, buf.GetRange(s, len)));
                    }
                    CollectTemplateExpressionIdentifierReferences(uri, buf, forNode.Body, ident, addLoc);
                    break;
                case WowSwitchNode switchNode:
                    if (!switchNode.ExpressionSpan.IsEmpty)
                    {
                        ScanCSharpIdentifierOccurrences(buf.Text, switchNode.ExpressionSpan.StartOffset, switchNode.ExpressionSpan.EndOffset, ident, (s, len) => addLoc(uri, buf.GetRange(s, len)));
                    }
                    for (var c = 0; c < switchNode.Cases.Count; c++)
                    {
                        CollectTemplateExpressionIdentifierReferences(uri, buf, switchNode.Cases[c].Body, ident, addLoc);
                    }
                    break;
            }
        }
    }

    private static void ScanCSharpIdentifierOccurrences(
        string src,
        int start,
        int end,
        string ident,
        Action<int, int> onMatch)
    {
        if (string.IsNullOrEmpty(ident) || start < 0) return;
        var pos = start;
        var limit = Math.Min(end, src.Length);
        while (pos < limit)
        {
            WorkspaceSymbolIndex.SkipCSharpTrivia(src, ref pos, limit);
            if (pos >= limit) break;
            if (WorkspaceSymbolIndex.TrySkipCSharpStringOrChar(src, ref pos, limit)) continue;
            if (WorkspaceSymbolIndex.IsIdentStart(src[pos]))
            {
                var wStart = pos;
                while (pos < limit && WorkspaceSymbolIndex.IsIdentPart(src[pos])) pos++;
                if (pos - wStart == ident.Length && src.AsSpan(wStart, ident.Length).SequenceEqual(ident.AsSpan()))
                {
                    onMatch(wStart, ident.Length);
                }
                continue;
            }
            pos++;
        }
    }

    // =========================================================================
    // Context-aware completion builders
    // =========================================================================

    private bool TryGetImportPathCompletions(
        IndexedWowDocument indexed,
        string lineText,
        int col,
        out List<LspCompletionItem> items)
    {
        items = [];
        var trimmed = lineText.TrimStart();
        if (!trimmed.StartsWith("@import", StringComparison.Ordinal)) return false;

        var prefix = lineText.Substring(0, col);
        var openQuote = prefix.LastIndexOf('"');
        if (openQuote < 0) return false;
        // Must have an odd number of quotes before cursor (inside string literal)
        var quoteCount = 0;
        for (var i = 0; i < prefix.Length; i++)
        {
            if (prefix[i] == '"') quoteCount++;
        }
        if (quoteCount % 2 == 0) return false;

        var importerNorm = WowUiPathResolver.NormalizePath(indexed.FilePath);
        var lastSlash = importerNorm.LastIndexOf('/');
        var importerDir = lastSlash >= 0 ? importerNorm.Substring(0, lastSlash) : string.Empty;

        var known = _workspace.GetKnownImportableFiles();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        for (var i = 0; i < known.Count; i++)
        {
            var candidateNorm = WowUiPathResolver.NormalizePath(known[i]);
            if (string.Equals(candidateNorm, importerNorm, StringComparison.OrdinalIgnoreCase)) continue;
            if (!seen.Add(candidateNorm)) continue;

            var rel = ComputeRelativeImportPath(importerDir, candidateNorm);
            if (string.IsNullOrEmpty(rel)) continue;

            var isStyle = WorkspaceSymbolIndex.IsStylePath(candidateNorm);
            var isSvg = WorkspaceSymbolIndex.IsSvgPath(candidateNorm);
            var detail = isSvg
                ? "WowUI SVG vector asset"
                : (isStyle ? "WowUI stylesheet file" : "WowUI component file");
            var sortPrefix = isSvg ? "2_" : (isStyle ? "1_" : "0_");
            items.Add(new LspCompletionItem(rel, LspCompletionItemKind.File, detail, InsertText: rel, SortText: sortPrefix + rel));
        }

        return true;
    }

    private static string ComputeRelativeImportPath(string fromDirNorm, string toFileNorm)
    {
        var fromParts = fromDirNorm.Split('/', StringSplitOptions.RemoveEmptyEntries);
        var toParts = toFileNorm.Split('/', StringSplitOptions.RemoveEmptyEntries);

        // If Windows drive letters differ, cannot express relative path
        if (fromParts.Length > 0 && toParts.Length > 0 &&
            fromParts[0].EndsWith(':') && toParts[0].EndsWith(':') &&
            !string.Equals(fromParts[0], toParts[0], StringComparison.OrdinalIgnoreCase))
        {
            return string.Empty;
        }

        var common = 0;
        var maxCommon = Math.Min(fromParts.Length, toParts.Length - 1);
        while (common < maxCommon && string.Equals(fromParts[common], toParts[common], StringComparison.OrdinalIgnoreCase))
        {
            common++;
        }

        var sb = new StringBuilder(64);
        var upCount = fromParts.Length - common;
        if (upCount == 0)
        {
            sb.Append("./");
        }
        else
        {
            for (var i = 0; i < upCount; i++) sb.Append("../");
        }

        for (var i = common; i < toParts.Length; i++)
        {
            if (i > common) sb.Append('/');
            sb.Append(toParts[i]);
        }

        return sb.ToString();
    }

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

    private static List<LspCompletionItem> GetStyleCompletionsCore(
        bool isLess,
        string styleTokenType,
        IReadOnlyList<IndexedLessVariable> lessVariables,
        IReadOnlyList<IndexedLessMixin> lessMixins,
        int offset,
        string prefix)
    {
        if (TryParseTokenChainBeforeCursor(prefix, out var tokenParentPath, out var afterDot, out var insideBraces))
        {
            return BuildTokenCompletionItems(styleTokenType, tokenParentPath, afterDot, insideBraces);
        }

        if (isLess && IsCompletingLessVariable(prefix))
        {
            var varItems = new List<LspCompletionItem>(lessVariables.Count);
            var seen = new HashSet<string>(StringComparer.Ordinal);
            for (var i = 0; i < lessVariables.Count; i++)
            {
                var v = lessVariables[i];
                if (offset >= v.ScopeStartOffset && offset <= v.ScopeEndOffset && seen.Add(v.Name))
                {
                    varItems.Add(new LspCompletionItem(v.Name, LspCompletionItemKind.Variable, $"LESS variable = {v.RawValue}"));
                }
            }
            if (varItems.Count > 0) return varItems;
        }

        if (IsCompletingCssPseudoClass(prefix))
        {
            return [.. CssPseudoClassCompletions];
        }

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
                AddInScopeLessVariables(lessVariables, offset, valueItems);
            }

            AppendScopedTokenCompletions(styleTokenType, valueItems, afterDot: false, insideBraces: false);
            return valueItems;
        }

        var list = new List<LspCompletionItem>(CssPropertyCompletions.Length + 64);
        if (isLess)
        {
            AddInScopeLessMixins(lessMixins, offset, list);
            AddInScopeLessVariables(lessVariables, offset, list);
            list.AddRange(LessFunctionCompletions);
            list.AddRange(LessSelectorCompletions);
        }
        list.AddRange(CssPropertyCompletions);
        AppendScopedTokenCompletions(styleTokenType, list, afterDot: false, insideBraces: false);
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

        if (DesignTokenCatalog.TryGetTokenType(rootTokenType, out var meta) &&
            meta is not null &&
            meta.Tier == DesignTokenTier.Component &&
            !string.IsNullOrEmpty(meta.ParentPropertyName))
        {
            var aliasMembers = BuildTokenCompletionItems(rootTokenType, meta.ParentPropertyName, afterDot, insideBraces);
            target.AddRange(aliasMembers);
        }
    }

    private bool TryGetUsingDirectiveCompletions(string prefix, out List<LspCompletionItem> items)
    {
        items = [];
        var trimmed = prefix.TrimStart();
        if (!trimmed.StartsWith("@using", StringComparison.Ordinal)) return false;
        if (trimmed.Length <= "@using".Length || !char.IsWhiteSpace(trimmed["@using".Length])) return false;

        var afterUsing = trimmed.Substring("@using".Length).TrimStart();
        if (afterUsing.Contains(';', StringComparison.Ordinal)) return false;

        // If typing `@using Alias = |`, skip namespace completion and let type completion handle if needed
        var eqIdx = afterUsing.IndexOf('=');
        var typedNs = eqIdx >= 0 ? afterUsing.Substring(eqIdx + 1).TrimStart() : afterUsing;
        if (typedNs.StartsWith("static ", StringComparison.Ordinal))
        {
            typedNs = typedNs.Substring("static ".Length).TrimStart();
        }

        var allNamespaces = _workspace.GetAllKnownNamespaces();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var lastDot = typedNs.LastIndexOf('.');
        var qualifier = lastDot >= 0 ? typedNs.Substring(0, lastDot + 1) : string.Empty;

        for (var i = 0; i < allNamespaces.Count; i++)
        {
            var ns = allNamespaces[i];
            if (qualifier.Length > 0)
            {
                if (!ns.StartsWith(qualifier, StringComparison.OrdinalIgnoreCase) || ns.Length <= qualifier.Length) continue;
                var remainder = ns.Substring(qualifier.Length);
                var nextDot = remainder.IndexOf('.');
                var segment = nextDot >= 0 ? remainder.Substring(0, nextDot) : remainder;
                if (seen.Add(segment))
                {
                    var isFull = nextDot < 0;
                    items.Add(new LspCompletionItem(
                        segment,
                        LspCompletionItemKind.Module,
                        isFull ? $"Namespace {ns}" : $"Namespace prefix {qualifier}{segment}",
                        InsertText: isFull ? segment + ";" : segment,
                        SortText: (isFull ? "0_" : "1_") + segment));
                }
            }
            else
            {
                if (seen.Add(ns))
                {
                    items.Add(new LspCompletionItem(
                        ns,
                        LspCompletionItemKind.Module,
                        $"Namespace {ns}",
                        InsertText: ns + ";",
                        SortText: (ns.StartsWith("WowUI.", StringComparison.Ordinal) ? "0_" : "1_") + ns));
                }
            }
        }

        return items.Count > 0;
    }

    private static bool TryGetInheritsDirectiveCompletions(IndexedWowDocument indexed, string prefix, out List<LspCompletionItem> items)
    {
        items = [];
        var trimmed = prefix.TrimStart();
        if (!trimmed.StartsWith("@inherits", StringComparison.Ordinal)) return false;
        if (trimmed.Length <= "@inherits".Length || !char.IsWhiteSpace(trimmed["@inherits".Length])) return false;
        if (trimmed.Contains(';', StringComparison.Ordinal)) return false;

        (string Name, string Ns, string Desc)[] bases =
        [
            ("WowComponent", "WowUI.Core", "Base class for compiled .wowui components"),
            ("DeclarativeComponent", "WowUI.Controls", "Pure C# declarative component base class"),
            ("AntComponentBase", "WowUI.AntDesign", "Ant Design component base with ConfigProvider theme cascading"),
            ("ArcComponentBase", "WowUI.ArcDesign", "Arc Design component base with ArcThemeProvider cascading"),
            ("AdmComponentBase", "WowUI.AntDesign.Mobile", "Ant Design Mobile component base"),
            ("XComponentBase", "WowUI.AntDesign.X", "Ant Design X AI component base")
        ];

        for (var i = 0; i < bases.Length; i++)
        {
            var b = bases[i];
            var edit = AutoImportHelper.CreateAddUsingEdit(indexed, b.Ns);
            items.Add(new LspCompletionItem(
                b.Name,
                LspCompletionItemKind.Class,
                edit is not null ? $"{b.Desc} (auto @using {b.Ns})" : $"{b.Desc} ({b.Ns})",
                InsertText: b.Name + ";",
                SortText: "0_" + b.Name,
                AdditionalTextEdits: edit is not null ? [edit] : null));
        }

        return true;
    }

    private List<LspCompletionItem> GetTemplateCompletions(OpenDocumentState state, int offset, string lineText, int col, string prefix)
    {
        var indexed = state.Indexed;
        var ast = state.Ast;
        var templateStart = !ast.TemplateSpan.IsEmpty
            ? ast.TemplateSpan.StartOffset
            : (TryFindReturnTemplateStart(state.Buffer.Text, ast, out var retStart) ? retStart : 0);

        // 1. Inside an open tag's attribute area: `<TagName |` (check BEFORE generic `{...}` so `<Comp Prop={|}` gets property-type-aware enum/event completions!)
        if (TryFindEnclosingOpenTag(state.Buffer.Text, templateStart, offset, out var tagName, out var tagStartOffset) &&
            IsInAttributePosition(prefix, tagName))
        {
            var tagHeaderBeforeCursor = offset > tagStartOffset && tagStartOffset >= 0
                ? state.Buffer.Text.Substring(tagStartOffset, offset - tagStartOffset)
                : prefix;

            // 1a. `class="|"` -> CSS classes declared in this component's <style> & imported stylesheets
            if (IsInsideAttributeQuotes(tagHeaderBeforeCursor, "class"))
            {
                var cssClasses = CollectDefinedCssClassCompletions(ast);
                if (cssClasses.Count > 0) return cssClasses;
            }

            // 1b. `slot="|"` value completions offering parent custom component's named slots!
            if (IsInsideAttributeQuotes(tagHeaderBeforeCursor, "slot"))
            {
                var parentComp = FindEnclosingParentCustomComponent(ast.TemplateRootNodes, offset);
                if (parentComp is not null)
                {
                    var parentRes = _workspace.ResolveComponentContract(indexed, parentComp.Tag);
                    if (parentRes.Status == ComponentResolutionStatus.Resolved && parentRes.Contract is not null)
                    {
                        var slotItems = new List<LspCompletionItem>(parentRes.Contract.StaticSlots.Count);
                        for (var s = 0; s < parentRes.Contract.StaticSlots.Count; s++)
                        {
                            var sl = parentRes.Contract.StaticSlots[s];
                            if (!string.IsNullOrEmpty(sl.Name))
                            {
                                slotItems.Add(new LspCompletionItem(
                                    sl.Name!,
                                    LspCompletionItemKind.Value,
                                    $"Named slot of {parentRes.Contract.Name}",
                                    SortText: "0_" + sl.Name));
                            }
                        }
                        if (slotItems.Count > 0) return slotItems;
                    }
                }
            }

            // 1c. `class:|` -> CSS class names from <style> / imported stylesheets; `style:|` -> CSS properties
            if (TryGetDirectiveAttributePrefixCompletions(ast, prefix, out var dirAttrItems))
            {
                return dirAttrItems;
            }

            // Resolve component contract (in-scope first, then unambiguous unimported fallback with auto-@using!)
            ComponentContract? resolvedContract = null;
            LspTextEdit? autoUsingForTag = null;
            if (WowTemplateElement.IsPascalCaseComponentTag(tagName))
            {
                var res = _workspace.ResolveComponentContract(indexed, tagName);
                if (res.Status == ComponentResolutionStatus.Resolved && res.Contract is not null)
                {
                    resolvedContract = res.Contract;
                }
                else
                {
                    var unimportedMatches = _workspace.FindComponentsBySimpleName(tagName);
                    if (unimportedMatches.Count > 0)
                    {
                        resolvedContract = unimportedMatches[0];
                        autoUsingForTag = AutoImportHelper.CreateAddUsingEdit(indexed, resolvedContract.Namespace);
                    }
                }
            }

            // 1d. Attribute VALUE completion: `Prop="|"`, `Prop=|`, or `Prop={|}`
            if (TryParseActiveAttributeValueContext(tagHeaderBeforeCursor, out var activeAttrName, out var valueKind))
            {
                var valItems = BuildAttributeValueCompletions(
                    indexed,
                    resolvedContract,
                    activeAttrName,
                    valueKind,
                    offset,
                    prefix,
                    autoUsingForTag);
                if (valItems.Count > 0) return valItems;
                if (valueKind == AttributeValueContextKind.InBraces)
                {
                    return CSharpCompletionEngine.GetTemplateExpressionCompletions(_workspace, indexed, offset, prefix);
                }
            }

            if (IsInsideTemplateExpression(prefix))
            {
                return CSharpCompletionEngine.GetTemplateExpressionCompletions(_workspace, indexed, offset, prefix);
            }

            // 1e. Attribute NAME completions on `<TagName |`
            var usedAttrs = ExtractExistingAttributeNames(tagHeaderBeforeCursor, tagName);
            var attrItems = new List<LspCompletionItem>(TemplateAttributeCompletions.Length + 24);
            if (resolvedContract is not null)
            {
                var autoEdits = autoUsingForTag is not null ? (IReadOnlyList<LspTextEdit>)[autoUsingForTag] : null;
                for (var i = 0; i < resolvedContract.Parameters.Count; i++)
                {
                    var p = resolvedContract.Parameters[i];
                    if (usedAttrs.Contains(p.Name)) continue;

                    var defStr = string.IsNullOrEmpty(p.DefaultExpression) ? string.Empty : $" = {p.DefaultExpression}";
                    var isBool = string.Equals(p.TypeName.TrimEnd('?'), "bool", StringComparison.Ordinal);
                    var insert = isBool ? p.Name : $"{p.Name}=";
                    var autoHint = autoUsingForTag is not null ? $" (auto @using {resolvedContract.Namespace})" : string.Empty;
                    var docMd = BuildParameterDocumentation(resolvedContract, p, indexed);

                    attrItems.Add(new LspCompletionItem(
                        p.Name,
                        p.IsEventDelegate ? LspCompletionItemKind.Event : LspCompletionItemKind.Property,
                        $"{resolvedContract.Name}.{p.Name}: {p.TypeName}{defStr}{autoHint}",
                        InsertText: insert,
                        Documentation: docMd,
                        SortText: (p.IsEventDelegate ? "1_" : "0_") + p.Name,
                        AdditionalTextEdits: autoEdits));
                }
            }
            else if (string.Equals(tagName, "slot", StringComparison.Ordinal))
            {
                attrItems.Add(new LspCompletionItem("name", LspCompletionItemKind.Property, "Named slot identifier", "name=\"\"", SortText: "0_name"));
            }

            for (var i = 0; i < TemplateAttributeCompletions.Length; i++)
            {
                var ta = TemplateAttributeCompletions[i];
                if (!usedAttrs.Contains(ta.Label))
                {
                    attrItems.Add(ta with { SortText = "2_" + ta.Label });
                }
            }
            return attrItems;
        }

        // 2. Inside { ... } or control flow condition (@if (...), @for (...), @switch (...))
        if (IsInsideTemplateExpression(prefix))
        {
            return CSharpCompletionEngine.GetTemplateExpressionCompletions(_workspace, indexed, offset, prefix);
        }

        // 2b. Typing a template control-flow directive name (`@if`, `@for`, `@switch`, ...)
        if (IsTypingDirectiveName(prefix))
        {
            return [.. TemplateDirectiveCompletions];
        }

        _ = lineText;
        _ = col;
        var afterAngle = IsAfterOpenAngleBracket(prefix);
        return BuildTemplateBodyCompletions(state, includeAttributes: !afterAngle, afterOpenAngleBracket: afterAngle, prefix: prefix);
    }

    private enum AttributeValueContextKind
    {
        None = 0,
        InQuotes = 1,
        InBraces = 2,
        AfterEquals = 3
    }

    private static bool TryParseActiveAttributeValueContext(
        string tagHeaderBeforeCursor,
        out string attrName,
        out AttributeValueContextKind kind)
    {
        attrName = string.Empty;
        kind = AttributeValueContextKind.None;
        if (string.IsNullOrEmpty(tagHeaderBeforeCursor)) return false;

        // Walk backward to see whether we are inside an unclosed `"..."`, `{...}`, or immediately after `Attr=`
        var inQuote = '\0';
        var quoteStart = -1;
        var braceDepth = 0;
        var openBraceStart = -1;

        for (var i = 0; i < tagHeaderBeforeCursor.Length; i++)
        {
            var c = tagHeaderBeforeCursor[i];
            if (inQuote != '\0')
            {
                if (c == '\\' && i + 1 < tagHeaderBeforeCursor.Length) { i++; continue; }
                if (c == inQuote) { inQuote = '\0'; quoteStart = -1; }
                continue;
            }

            if (c == '{')
            {
                if (braceDepth == 0) openBraceStart = i;
                braceDepth++;
            }
            else if (c == '}' && braceDepth > 0)
            {
                braceDepth--;
                if (braceDepth == 0) openBraceStart = -1;
            }
            else if (braceDepth == 0 && (c == '"' || c == '\''))
            {
                inQuote = c;
                quoteStart = i;
            }
        }

        int valueTokenStart;
        if (inQuote != '\0' && quoteStart > 0)
        {
            kind = AttributeValueContextKind.InQuotes;
            valueTokenStart = quoteStart;
        }
        else if (braceDepth > 0 && openBraceStart > 0)
        {
            kind = AttributeValueContextKind.InBraces;
            valueTokenStart = openBraceStart;
        }
        else
        {
            var trimmedEnd = tagHeaderBeforeCursor.TrimEnd();
            if (trimmedEnd.Length == 0 || trimmedEnd[^1] != '=') return false;
            kind = AttributeValueContextKind.AfterEquals;
            valueTokenStart = trimmedEnd.Length;
        }

        var eqPos = valueTokenStart - 1;
        while (eqPos >= 0 && char.IsWhiteSpace(tagHeaderBeforeCursor[eqPos])) eqPos--;
        if (kind != AttributeValueContextKind.AfterEquals)
        {
            if (eqPos < 0 || tagHeaderBeforeCursor[eqPos] != '=') return false;
            eqPos--;
        }
        else
        {
            eqPos--;
        }

        while (eqPos >= 0 && char.IsWhiteSpace(tagHeaderBeforeCursor[eqPos])) eqPos--;
        var nameEnd = eqPos + 1;
        var nameStart = nameEnd;
        while (nameStart > 0 && (WorkspaceSymbolIndex.IsIdentPart(tagHeaderBeforeCursor[nameStart - 1]) || tagHeaderBeforeCursor[nameStart - 1] is ':' or '-'))
        {
            nameStart--;
        }

        if (nameStart >= nameEnd) return false;
        attrName = tagHeaderBeforeCursor.Substring(nameStart, nameEnd - nameStart);
        return true;
    }

    private List<LspCompletionItem> BuildAttributeValueCompletions(
        IndexedWowDocument indexed,
        ComponentContract? contract,
        string attrName,
        AttributeValueContextKind valueKind,
        int offset,
        string linePrefix,
        LspTextEdit? autoUsingForTag)
    {
        var items = new List<LspCompletionItem>(24);
        var seen = new HashSet<string>(StringComparer.Ordinal);
        void AddUnique(LspCompletionItem item)
        {
            if (seen.Add(item.Label)) items.Add(item);
        }

        ComponentContractMember? param = null;
        if (contract is not null)
        {
            for (var i = 0; i < contract.Parameters.Count; i++)
            {
                if (string.Equals(contract.Parameters[i].Name, attrName, StringComparison.Ordinal))
                {
                    param = contract.Parameters[i];
                    break;
                }
            }
        }

        // 1. Enum parameter completions (e.g. AntButton Type="Primary" or Type={AntButtonType.Primary})
        if (param is not null)
        {
            var enumType = _workspace.ResolveEnumType(indexed, param.TypeName);
            if (enumType is not null && enumType.Members.Count > 0)
            {
                var enumEdit = AutoImportHelper.CreateAddUsingEdit(indexed, enumType.Namespace);
                var edits = CombineTextEdits(autoUsingForTag, valueKind == AttributeValueContextKind.InQuotes ? null : enumEdit);

                for (var i = 0; i < enumType.Members.Count; i++)
                {
                    var m = enumType.Members[i];
                    if (valueKind == AttributeValueContextKind.InQuotes)
                    {
                        AddUnique(new LspCompletionItem(
                            m.Name,
                            LspCompletionItemKind.EnumMember,
                            $"{enumType.Name}.{m.Name} ({enumType.Namespace})",
                            InsertText: m.Name,
                            SortText: "0_" + m.Name,
                            AdditionalTextEdits: autoUsingForTag is not null ? [autoUsingForTag] : null));
                    }
                    else
                    {
                        var exprText = $"{enumType.Name}.{m.Name}";
                        var insertText = valueKind == AttributeValueContextKind.AfterEquals ? $"{{{exprText}}}" : exprText;
                        AddUnique(new LspCompletionItem(
                            exprText,
                            LspCompletionItemKind.EnumMember,
                            $"{enumType.Namespace}.{enumType.Name}.{m.Name}",
                            InsertText: insertText,
                            SortText: "0_" + m.Name,
                            AdditionalTextEdits: edits));
                    }
                }

                if (valueKind != AttributeValueContextKind.InBraces)
                {
                    return items;
                }
            }

            // 2. Boolean parameter completions
            var cleanType = param.TypeName.TrimEnd('?');
            if (string.Equals(cleanType, "bool", StringComparison.Ordinal))
            {
                var trueIns = valueKind == AttributeValueContextKind.AfterEquals ? "{true}" : "true";
                var falseIns = valueKind == AttributeValueContextKind.AfterEquals ? "{false}" : "false";
                AddUnique(new LspCompletionItem("true", LspCompletionItemKind.Keyword, "boolean true", trueIns, SortText: "0_true"));
                AddUnique(new LspCompletionItem("false", LspCompletionItemKind.Keyword, "boolean false", falseIns, SortText: "0_false"));
            }

            // 3. Event delegate parameter completions (prioritize methods & delegate properties on current component)
            if (param.IsEventDelegate || attrName.StartsWith("on", StringComparison.OrdinalIgnoreCase))
            {
                AppendEventHandlerCompletions(indexed, valueKind, AddUnique);
            }
        }
        else if (attrName.StartsWith("on", StringComparison.OrdinalIgnoreCase))
        {
            AppendEventHandlerCompletions(indexed, valueKind, AddUnique);
        }

        // 4. Inside `{...}` always merge standard template C# expression completions (dot-chains, locals, signals, types)
        if (valueKind == AttributeValueContextKind.InBraces)
        {
            var exprItems = CSharpCompletionEngine.GetTemplateExpressionCompletions(_workspace, indexed, offset, linePrefix);
            for (var i = 0; i < exprItems.Count; i++)
            {
                AddUnique(exprItems[i]);
            }
        }

        return items;
    }

    private void AppendEventHandlerCompletions(
        IndexedWowDocument indexed,
        AttributeValueContextKind valueKind,
        Action<LspCompletionItem> emit)
    {
        void TryEmitMember(IndexedScriptMember m)
        {
            var isMethod = m.Kind == ScriptMemberKind.Method;
            WorkspaceSymbolIndex.ClassifyDelegateType(m.TypeName, out var isEvent, out _, out _);
            if (!isMethod && !isEvent) return;

            var insert = valueKind == AttributeValueContextKind.AfterEquals ? $"{{{m.Name}}}" : m.Name;
            emit(new LspCompletionItem(
                m.Name,
                isMethod ? LspCompletionItemKind.Method : LspCompletionItemKind.Event,
                m.Signature,
                InsertText: insert,
                SortText: "0_" + m.Name));
        }

        for (var i = 0; i < indexed.ScriptMembers.Count; i++) TryEmitMember(indexed.ScriptMembers[i]);
        var cb = _workspace.GetCodeBehindMembers(indexed);
        for (var i = 0; i < cb.Count; i++) TryEmitMember(cb[i]);
    }

    private static bool TryGetDirectiveAttributePrefixCompletions(
        WowUiDocument ast,
        string prefix,
        out List<LspCompletionItem> items)
    {
        items = [];
        var end = prefix.Length;
        var start = end;
        while (start > 0 && (WorkspaceSymbolIndex.IsIdentPart(prefix[start - 1]) || prefix[start - 1] is ':' or '-'))
        {
            start--;
        }
        if (start >= end) return false;
        var token = prefix.Substring(start, end - start);

        if (token.StartsWith("style:", StringComparison.Ordinal))
        {
            var props = CssPropertyCatalog.AllSupportedPropertyNames;
            for (var i = 0; i < props.Count; i++)
            {
                var p = props[i];
                var meta = CssValueCatalog.GetOrFallback(p);
                items.Add(new LspCompletionItem(
                    p,
                    LspCompletionItemKind.Property,
                    $"Inline style:{p} ({meta.ValueSyntax})",
                    InsertText: $"{p}={{}}",
                    SortText: "0_" + p));
            }
            return true;
        }

        if (token.StartsWith("class:", StringComparison.Ordinal))
        {
            items = CollectDefinedCssClassCompletions(ast, insertEqualsBraces: true);
            return items.Count > 0;
        }

        return false;
    }

    private static List<LspCompletionItem> CollectDefinedCssClassCompletions(WowUiDocument ast, bool insertEqualsBraces = false)
    {
        var items = new List<LspCompletionItem>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        for (var i = 0; i < ast.CssRules.Count; i++)
        {
            var sel = ast.CssRules[i].Selector;
            for (var p = 0; p < sel.Length; p++)
            {
                if (sel[p] != '.') continue;
                var start = p + 1;
                var end = start;
                while (end < sel.Length && (WorkspaceSymbolIndex.IsIdentPart(sel[end]) || sel[end] == '-')) end++;
                if (end > start)
                {
                    var cls = sel.Substring(start, end - start);
                    if (seen.Add(cls))
                    {
                        items.Add(new LspCompletionItem(
                            cls,
                            LspCompletionItemKind.Value,
                            $"CSS class '.{cls}' from component stylesheet",
                            InsertText: insertEqualsBraces ? $"{cls}={{}}" : cls,
                            SortText: "0_" + cls));
                    }
                }
                p = end;
            }
        }
        return items;
    }

    private static HashSet<string> ExtractExistingAttributeNames(string tagHeaderBeforeCursor, string tagName)
    {
        var used = new HashSet<string>(StringComparer.Ordinal);
        var idx = tagHeaderBeforeCursor.IndexOf(tagName, StringComparison.Ordinal);
        if (idx < 0) return used;
        var pos = idx + tagName.Length;
        var inQuote = '\0';
        var braceDepth = 0;

        while (pos < tagHeaderBeforeCursor.Length)
        {
            var c = tagHeaderBeforeCursor[pos];
            if (inQuote != '\0')
            {
                if (c == inQuote) inQuote = '\0';
                pos++;
                continue;
            }
            if (c == '{') { braceDepth++; pos++; continue; }
            if (c == '}' && braceDepth > 0) { braceDepth--; pos++; continue; }
            if (braceDepth > 0) { pos++; continue; }
            if (c == '"' || c == '\'') { inQuote = c; pos++; continue; }

            if (WorkspaceSymbolIndex.IsIdentStart(c))
            {
                var start = pos;
                while (pos < tagHeaderBeforeCursor.Length && (WorkspaceSymbolIndex.IsIdentPart(tagHeaderBeforeCursor[pos]) || tagHeaderBeforeCursor[pos] is ':' or '-'))
                {
                    pos++;
                }
                // Ignore the partial attribute currently being typed at the very end
                if (pos < tagHeaderBeforeCursor.Length)
                {
                    used.Add(tagHeaderBeforeCursor.Substring(start, pos - start));
                }
                continue;
            }
            pos++;
        }
        return used;
    }

    private string BuildParameterDocumentation(ComponentContract contract, ComponentContractMember p, IndexedWowDocument indexed)
    {
        var sb = new StringBuilder();
        sb.Append("**`").Append(contract.FullName).Append('.').Append(p.Name).Append("`**\n\n");
        sb.Append("- Type: `").Append(p.TypeName).Append("`\n");
        if (!string.IsNullOrEmpty(p.DefaultExpression))
        {
            sb.Append("- Default: `").Append(p.DefaultExpression).Append("`\n");
        }
        var enumType = _workspace.ResolveEnumType(indexed, p.TypeName);
        if (enumType is not null && enumType.Members.Count > 0)
        {
            sb.Append("- Enum values: ");
            var limit = Math.Min(enumType.Members.Count, 12);
            for (var i = 0; i < limit; i++)
            {
                if (i > 0) sb.Append(", ");
                sb.Append('`').Append(enumType.Members[i].Name).Append('`');
            }
            if (enumType.Members.Count > limit) sb.Append(", ...");
            sb.Append('\n');
        }
        return sb.ToString();
    }

    private static IReadOnlyList<LspTextEdit>? CombineTextEdits(LspTextEdit? first, LspTextEdit? second)
    {
        if (first is null && second is null) return null;
        if (first is null) return [second!];
        if (second is null) return [first];
        if (string.Equals(first.NewText, second.NewText, StringComparison.Ordinal)) return [first];
        return [first, second];
    }

    private List<LspCompletionItem> BuildTemplateBodyCompletions(
        OpenDocumentState state,
        bool includeAttributes,
        bool afterOpenAngleBracket = false,
        string? prefix = null)
    {
        var indexed = state.Indexed;
        var ast = state.Ast;
        var items = new List<LspCompletionItem>(96);
        var seenTags = new HashSet<string>(StringComparer.Ordinal);

        // 1. @import aliases (both path imports and legacy aliases)
        for (var i = 0; i < ast.Imports.Count; i++)
        {
            var imp = ast.Imports[i];
            if (imp.IsAlias && !string.IsNullOrEmpty(imp.Alias) && seenTags.Add(imp.Alias!))
            {
                var res = _workspace.ResolveComponentContract(indexed, imp.Alias!);
                string detail;
                if (res.Status == ComponentResolutionStatus.Resolved && res.Contract is not null)
                {
                    detail = res.Contract.SvgDocument is not null
                        ? $"Imported SVG component ({res.Contract.SvgDocument.Document.Layers.Count} layers) — {FormatParamSummary(res.Contract)}"
                        : $"Imported component ({res.Contract.FullName}) — {FormatParamSummary(res.Contract)}";
                }
                else
                {
                    detail = $"Imported component ({imp.Target})";
                }
                var insert = afterOpenAngleBracket ? imp.Alias! : $"<{imp.Alias} />";
                items.Add(new LspCompletionItem(imp.Alias!, LspCompletionItemKind.Class, detail, insert, SortText: "0_" + imp.Alias));
            }
        }

        // 2. @using aliases (`@using UiCard = Market.Components.WowCard;`)
        for (var i = 0; i < ast.UsingDirectives.Count; i++)
        {
            var ud = ast.UsingDirectives[i];
            if (ud.IsAlias && !string.IsNullOrEmpty(ud.Alias) && seenTags.Add(ud.Alias!))
            {
                var res = _workspace.ResolveComponentContract(indexed, ud.Alias!);
                if (res.Status == ComponentResolutionStatus.Resolved && res.Contract is not null)
                {
                    var insert = afterOpenAngleBracket ? ud.Alias! : $"<{ud.Alias} />";
                    items.Add(new LspCompletionItem(
                        ud.Alias!,
                        LspCompletionItemKind.Class,
                        $"Aliased component ({res.Contract.FullName}) — {FormatParamSummary(res.Contract)}",
                        insert,
                        SortText: "0_" + ud.Alias));
                }
            }
        }

        // 3. All currently visible .wowui AND pure C# / PE-metadata WowComponent contracts
        var visible = _workspace.GetVisibleComponentsForDocument(indexed);
        for (var i = 0; i < visible.Count; i++)
        {
            var comp = visible[i];
            if (string.IsNullOrEmpty(comp.Name) || !WowTemplateElement.IsPascalCaseComponentTag(comp.Name)) continue;
            if (!seenTags.Add(comp.Name)) continue;

            var kindLabel = comp.Kind switch
            {
                ComponentKind.PureCSharp => "C# component",
                ComponentKind.SvgAsset => "SVG vector component",
                _ => "WowUI component"
            };
            var insert = afterOpenAngleBracket ? comp.Name : $"<{comp.Name} />";
            items.Add(new LspCompletionItem(
                comp.Name,
                LspCompletionItemKind.Class,
                $"{kindLabel} ({comp.FullName}) — {FormatParamSummary(comp)}",
                insert,
                Documentation: BuildComponentCompletionDocs(comp, autoImportNs: null),
                SortText: "1_" + comp.Name));
        }

        // 3b. ALL unimported components across workspace & referenced assemblies with auto-@using AdditionalTextEdits!
        var unimported = _workspace.FindUnimportedComponentsForDocument(indexed);
        var seenUnimportedFull = new HashSet<string>(StringComparer.Ordinal);
        for (var i = 0; i < unimported.Count; i++)
        {
            var comp = unimported[i];
            if (string.IsNullOrEmpty(comp.Name) || !WowTemplateElement.IsPascalCaseComponentTag(comp.Name)) continue;
            if (!seenUnimportedFull.Add(comp.FullName)) continue;

            var edit = AutoImportHelper.CreateAddUsingEdit(indexed, comp.Namespace);
            var kindLabel = comp.Kind == ComponentKind.PureCSharp ? "C# component" : "WowUI component";
            var insert = afterOpenAngleBracket ? comp.Name : $"<{comp.Name} />";
            items.Add(new LspCompletionItem(
                comp.Name,
                LspCompletionItemKind.Class,
                $"{kindLabel} — auto @using {comp.Namespace} ({FormatParamSummary(comp)})",
                InsertText: insert,
                Documentation: BuildComponentCompletionDocs(comp, autoImportNs: comp.Namespace),
                SortText: "2_" + comp.Name + "_" + comp.Namespace,
                FilterText: comp.Name,
                AdditionalTextEdits: edit is not null ? [edit] : null));
        }

        _ = prefix;
        items.AddRange(TemplateTagCompletions);
        if (includeAttributes)
        {
            items.AddRange(TemplateAttributeCompletions);
        }

        return items;
    }

    private static string BuildComponentCompletionDocs(ComponentContract comp, string? autoImportNs)
    {
        var sb = new StringBuilder();
        sb.Append("**`").Append(comp.FullName).Append("`**\n\n");
        if (!string.IsNullOrWhiteSpace(autoImportNs))
        {
            sb.Append("Auto-imports `@using ").Append(autoImportNs).Append(";`\n\n");
        }
        if (comp.Parameters.Count > 0)
        {
            sb.Append("**Properties & Events**: ");
            var limit = Math.Min(comp.Parameters.Count, 12);
            for (var i = 0; i < limit; i++)
            {
                if (i > 0) sb.Append(", ");
                sb.Append('`').Append(comp.Parameters[i].Name).Append("` (").Append(comp.Parameters[i].TypeName).Append(')');
            }
            if (comp.Parameters.Count > limit) sb.Append(", ...");
            sb.Append('\n');
        }
        if (comp.StaticSlots.Count > 0)
        {
            sb.Append("\n**Named Slots**: ");
            for (var i = 0; i < comp.StaticSlots.Count; i++)
            {
                if (i > 0) sb.Append(", ");
                sb.Append('`').Append(comp.StaticSlots[i].Name).Append('`');
            }
        }
        return sb.ToString();
    }

    private static void AddInScopeLessVariables(IReadOnlyList<IndexedLessVariable> vars, int offset, List<LspCompletionItem> target)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        for (var i = 0; i < vars.Count; i++)
        {
            var v = vars[i];
            if (offset >= v.ScopeStartOffset && offset <= v.ScopeEndOffset && seen.Add(v.Name))
            {
                target.Add(new LspCompletionItem(v.Name, LspCompletionItemKind.Variable, $"LESS variable = {v.RawValue}", SortText: "0_" + v.Name));
            }
        }
    }

    private static void AddInScopeLessMixins(IReadOnlyList<IndexedLessMixin> mixins, int offset, List<LspCompletionItem> target)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        for (var i = 0; i < mixins.Count; i++)
        {
            var m = mixins[i];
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
    // Definition, Hover, Symbol & Contract helpers
    // =========================================================================

    private LspLocation? ResolveLocalCSharpDefinition(OpenDocumentState state, string ident, int offset)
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

        var matched = CSharpCompletionEngine.ResolveMemberInEnclosingScope(_workspace, indexed, ident, offset);
        if (matched is not null)
        {
            return new LspLocation(matched.SourceUri ?? state.Uri, matched.NameRange);
        }

        return null;
    }

    private LspLocation? ResolveWorkspaceTypeOrComponentDefinition(IndexedWowDocument indexed, string ident)
    {
        if (WowTemplateElement.IsPascalCaseComponentTag(ident))
        {
            var compRes = _workspace.ResolveComponentContract(indexed, ident);
            if (compRes.Status == ComponentResolutionStatus.Resolved &&
                compRes.Contract is not null &&
                !compRes.Contract.PrimaryUri.EndsWith(".dll", StringComparison.OrdinalIgnoreCase))
            {
                return new LspLocation(compRes.Contract.PrimaryUri, compRes.Contract.PrimaryRange);
            }
        }

        var csType = _workspace.ResolveCSharpType(indexed, ident);
        if (csType is not null && !csType.IsMetadata && !csType.Uri.EndsWith(".dll", StringComparison.OrdinalIgnoreCase))
        {
            return new LspLocation(csType.Uri, csType.NameRange);
        }

        return null;
    }

    private static LspLocation? ResolveStyleDefinitionInLists(
        string uri,
        IReadOnlyList<IndexedLessVariable> vars,
        IReadOnlyList<IndexedLessMixin> mixins,
        string lineText,
        int col,
        int offset)
    {
        if (TryExtractLessVariableAt(lineText, col, out var lessVarName, out _, out _))
        {
            var varDef = ResolveLessVariable(vars, lessVarName, offset);
            if (varDef is not null)
            {
                return new LspLocation(uri, varDef.NameRange);
            }
        }

        if (TryExtractLessMixinAt(lineText, col, out var mixinName, out _, out _))
        {
            var mixinDef = ResolveLessMixin(mixins, mixinName, offset);
            if (mixinDef is not null)
            {
                return new LspLocation(uri, mixinDef.NameRange);
            }
        }

        return null;
    }

    private static LspHover? TryFormatTokenHover(string styleTokenType, string tokenPath, int line, int tStart, int tEnd)
    {
        var hoverRange = new LspRange(new LspPosition(line, tStart), new LspPosition(line, tEnd));
        if (DesignTokenCatalog.TryResolveMemberPath(styleTokenType, tokenPath, out var member, out var ownerType) &&
            member is not null && ownerType is not null)
        {
            var md = $"**WowUI Design Token** `token.{tokenPath}`\n\n" +
                     $"- **Type**: `{member.TypeName}` ({member.ValueKind})\n" +
                     $"- **Tier**: `{member.Tier}` (`{ownerType.FullTypeName}`)\n" +
                     $"- **Description**: {member.Description}\n\n" +
                     "Resolved dynamically per `<ConfigProvider>` scope with zero CSS string parsing overhead.";
            return new LspHover(md, hoverRange);
        }
        return null;
    }

    private static LspHover? TryFormatStyleHover(
        IReadOnlyList<IndexedLessVariable> vars,
        IReadOnlyList<IndexedLessMixin> mixins,
        string lineText,
        int line,
        int col,
        int offset)
    {
        if (TryExtractLessVariableAt(lineText, col, out var lessVar, out var lvStart, out var lvEnd))
        {
            var def = ResolveLessVariable(vars, lessVar, offset);
            if (def is not null)
            {
                var hr = new LspRange(new LspPosition(line, lvStart), new LspPosition(line, lvEnd));
                return new LspHover($"**WowUI LESS Variable** `{def.Name}`\n\n```less\n{def.Name}: {def.RawValue};\n```", hr);
            }
        }

        if (TryExtractLessMixinAt(lineText, col, out var lessMixin, out var lmStart, out var lmEnd))
        {
            var def = ResolveLessMixin(mixins, lessMixin, offset);
            if (def is not null)
            {
                var hr = new LspRange(new LspPosition(line, lmStart), new LspPosition(line, lmEnd));
                return new LspHover($"**WowUI LESS Mixin** `{def.Name}({def.ParametersRaw})`\n\nCompile-time expanded into zero-allocation `StyleSheetBuilder` rules.", hr);
            }
        }

        if (TryExtractCssWordAt(lineText, col, out var cssWord, out var cwStart, out var cwEnd))
        {
            var hr = new LspRange(new LspPosition(line, cwStart), new LspPosition(line, cwEnd));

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

        return null;
    }

    private static IndexedLessVariable? ResolveLessVariable(IReadOnlyList<IndexedLessVariable> vars, string name, int offset)
    {
        IndexedLessVariable? best = null;
        var bestScopeSize = int.MaxValue;
        for (var i = 0; i < vars.Count; i++)
        {
            var v = vars[i];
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

    private static IndexedLessMixin? ResolveLessMixin(IReadOnlyList<IndexedLessMixin> mixins, string name, int offset)
    {
        IndexedLessMixin? best = null;
        var bestScopeSize = int.MaxValue;
        for (var i = 0; i < mixins.Count; i++)
        {
            var m = mixins[i];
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

    private static ComponentContractMember? FindContractParameterExact(ComponentContract contract, string name)
    {
        for (var i = 0; i < contract.Parameters.Count; i++)
        {
            if (string.Equals(contract.Parameters[i].Name, name, StringComparison.Ordinal))
            {
                return contract.Parameters[i];
            }
        }
        return null;
    }

    private static ComponentContractMember? FindContractParameterForAttribute(ComponentContract contract, string attrName)
    {
        var exact = FindContractParameterExact(contract, attrName);
        if (exact is not null) return exact;
        if (string.Equals(attrName, "onClick", StringComparison.Ordinal))
        {
            return FindContractParameterExact(contract, "OnClick");
        }
        return null;
    }

    private static ComponentContractMember? FindReadOnlyProperty(ComponentContract contract, string name)
    {
        for (var i = 0; i < contract.ReadOnlyProperties.Count; i++)
        {
            if (string.Equals(contract.ReadOnlyProperties[i].Name, name, StringComparison.Ordinal))
            {
                return contract.ReadOnlyProperties[i];
            }
        }
        return null;
    }

    private static ComponentContractMember? SuggestClosestParameter(ComponentContract contract, string wrongName)
    {
        ComponentContractMember? best = null;
        var bestScore = int.MaxValue;
        for (var i = 0; i < contract.Parameters.Count; i++)
        {
            var p = contract.Parameters[i];
            if (p.Name.Contains(wrongName, StringComparison.OrdinalIgnoreCase) ||
                wrongName.Contains(p.Name, StringComparison.OrdinalIgnoreCase))
            {
                var diff = Math.Abs(p.Name.Length - wrongName.Length);
                if (diff < bestScore)
                {
                    bestScore = diff;
                    best = p;
                }
                continue;
            }

            var dist = ComputeEditDistance(wrongName, p.Name);
            if (dist <= 3 && dist < bestScore)
            {
                bestScore = dist;
                best = p;
            }
        }
        return best;
    }

    private static int ComputeEditDistance(string a, string b)
    {
        var m = a.Length;
        var n = b.Length;
        if (m == 0) return n;
        if (n == 0) return m;
        if (Math.Abs(m - n) > 4) return 10;

        var prev = new int[n + 1];
        var curr = new int[n + 1];
        for (var j = 0; j <= n; j++) prev[j] = j;

        for (var i = 1; i <= m; i++)
        {
            curr[0] = i;
            var ca = char.ToLowerInvariant(a[i - 1]);
            for (var j = 1; j <= n; j++)
            {
                var cost = ca == char.ToLowerInvariant(b[j - 1]) ? 0 : 1;
                curr[j] = Math.Min(Math.Min(curr[j - 1] + 1, prev[j] + 1), prev[j - 1] + cost);
            }
            (prev, curr) = (curr, prev);
        }
        return prev[n];
    }

    private ComponentContract? FindContractByNamespaceAndName(string @namespace, string name)
    {
        var fullName = string.IsNullOrEmpty(@namespace) ? name : $"{@namespace}.{name}";
        var all = _workspace.GetAllComponentContracts();
        for (var i = 0; i < all.Count; i++)
        {
            if (string.Equals(all[i].FullName, fullName, StringComparison.Ordinal))
            {
                return all[i];
            }
        }
        return null;
    }

    private static WowTemplateElement? FindEnclosingParentCustomComponent(List<WowTemplateNode> nodes, int offset)
    {
        WowTemplateElement? best = null;
        FindEnclosingCustomComponentWalk(nodes, offset, currentParent: null, ref best);
        return best;
    }

    private static void FindEnclosingCustomComponentWalk(
        List<WowTemplateNode> nodes,
        int offset,
        WowTemplateElement? currentParent,
        ref WowTemplateElement? best)
    {
        for (var i = 0; i < nodes.Count; i++)
        {
            var node = nodes[i];
            if (!node.Span.IsEmpty && (offset < node.Span.StartOffset || offset > node.Span.EndOffset))
            {
                continue;
            }

            switch (node)
            {
                case WowTemplateElement elem:
                    // If offset is inside this element's opening tag attributes, its parent custom component is `currentParent`
                    var inOpenTag = !elem.TagSpan.IsEmpty &&
                                    offset >= elem.TagSpan.StartOffset &&
                                    (elem.ChildNodes.Count == 0 ||
                                     elem.ChildNodes[0].Span.IsEmpty ||
                                     offset < elem.ChildNodes[0].Span.StartOffset);
                    if (inOpenTag && currentParent is not null)
                    {
                        best = currentParent;
                    }

                    var nextParent = elem.IsCustomComponent ? elem : currentParent;
                    if (elem.IsCustomComponent && !inOpenTag)
                    {
                        best = elem;
                    }
                    FindEnclosingCustomComponentWalk(elem.ChildNodes, offset, nextParent, ref best);
                    break;
                case WowSlotNode slot:
                    FindEnclosingCustomComponentWalk(slot.FallbackChildren, offset, currentParent, ref best);
                    break;
                case WowIfNode ifNode:
                    for (var b = 0; b < ifNode.Branches.Count; b++)
                    {
                        FindEnclosingCustomComponentWalk(ifNode.Branches[b].Body, offset, currentParent, ref best);
                    }
                    break;
                case WowForNode forNode:
                    FindEnclosingCustomComponentWalk(forNode.Body, offset, currentParent, ref best);
                    break;
                case WowSwitchNode switchNode:
                    for (var c = 0; c < switchNode.Cases.Count; c++)
                    {
                        FindEnclosingCustomComponentWalk(switchNode.Cases[c].Body, offset, currentParent, ref best);
                    }
                    break;
            }
        }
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

    private static string FormatComponentHover(ComponentContract target)
    {
        var sb = new StringBuilder(256);
        if (target.SvgDocument is not null)
        {
            var svg = target.SvgDocument.Document;
            var fileName = Path.GetFileName(target.SvgDocument.FilePath);
            var vx = FormatSvgDimension(svg.ViewBoxX);
            var vy = FormatSvgDimension(svg.ViewBoxY);
            var vw = FormatSvgDimension(svg.ViewBoxWidth);
            var vh = FormatSvgDimension(svg.ViewBoxHeight);
            var layerCount = svg.Layers.Count;
            var layerLabel = layerCount == 1 ? "1 layer" : $"{layerCount} layers";

            sb.Append("**WowUI SVG Component** `").Append(target.Name).Append("` (`").Append(target.FullName).Append("`)\n\n");
            sb.Append("- **File**: `").Append(fileName).Append("`\n");
            sb.Append("- **viewBox**: `").Append(vx).Append(' ').Append(vy).Append(' ').Append(vw).Append(' ').Append(vh).Append("` (").Append(layerLabel).Append(")\n");
            if (svg.Diagnostics.Count > 0)
            {
                sb.Append("- **Diagnostics**: ").Append(svg.Diagnostics.Count).Append(" `WOW031` diagnostic(s)\n");
            }
            if (target.Parameters.Count > 0)
            {
                sb.Append("- **Parameters**:\n");
                for (var i = 0; i < target.Parameters.Count; i++)
                {
                    var p = target.Parameters[i];
                    sb.Append("  - `").Append(p.TypeName).Append(' ').Append(p.Name);
                    if (!string.IsNullOrEmpty(p.DefaultExpression))
                    {
                        sb.Append(" = ").Append(p.DefaultExpression);
                    }
                    sb.Append("`\n");
                }
            }
            return sb.ToString().TrimEnd();
        }

        var headerKind = target.Kind == ComponentKind.PureCSharp ? "WowUI C# Component" : "WowUI Component";
        sb.Append("**").Append(headerKind).Append("** `").Append(target.FullName).Append("`\n\n");
        var primaryFile = WorkspaceSymbolIndex.TryToLocalPath(target.PrimaryUri) ?? target.PrimaryUri;
        sb.Append("- **File**: `").Append(Path.GetFileName(primaryFile)).Append("`\n");
        if (target.Parameters.Count > 0)
        {
            sb.Append("- **Parameters**:\n");
            for (var i = 0; i < target.Parameters.Count; i++)
            {
                var p = target.Parameters[i];
                sb.Append("  - `").Append(p.TypeName).Append(' ').Append(p.Name);
                if (!string.IsNullOrEmpty(p.DefaultExpression))
                {
                    sb.Append(" = ").Append(p.DefaultExpression);
                }
                sb.Append("`\n");
            }
        }
        if (target.StaticSlots.Count > 0 || target.HasDefaultSlot)
        {
            var slotLabels = new List<string>(target.StaticSlots.Count + 1);
            if (target.HasDefaultSlot) slotLabels.Add("default");
            for (var i = 0; i < target.StaticSlots.Count; i++)
            {
                if (!string.IsNullOrEmpty(target.StaticSlots[i].Name))
                {
                    slotLabels.Add(target.StaticSlots[i].Name!);
                }
            }
            if (slotLabels.Count > 0)
            {
                sb.Append("- **Slots**: `").Append(string.Join("`, `", slotLabels)).Append("`\n");
            }
        }
        return sb.ToString().TrimEnd();
    }

    private static string FormatParamSummary(ComponentContract comp)
    {
        if (comp.Parameters.Count == 0) return "no params";
        var parts = new string[Math.Min(comp.Parameters.Count, 4)];
        for (var i = 0; i < parts.Length; i++)
        {
            parts[i] = $"{comp.Parameters[i].Name}: {comp.Parameters[i].TypeName}";
        }
        var suffix = comp.Parameters.Count > 4 ? ", ..." : string.Empty;
        return $"props({string.Join(", ", parts)}{suffix})";
    }

    // =========================================================================
    // Open buffer lookup & multi-file helpers
    // =========================================================================

    private static string FormatSvgDimension(float value)
    {
        if (float.IsNaN(value) || float.IsInfinity(value) || value == 0f)
        {
            return "0";
        }
        return value.ToString("0.####", CultureInfo.InvariantCulture);
    }

    private static DocumentKind ClassifyUri(string uri)
    {
        var path = WorkspaceSymbolIndex.TryToLocalPath(uri) ?? uri;
        if (WorkspaceSymbolIndex.IsCSharpPath(path)) return DocumentKind.CSharp;
        if (WorkspaceSymbolIndex.IsStylePath(path)) return DocumentKind.Style;
        if (WorkspaceSymbolIndex.IsSvgPath(path)) return DocumentKind.Svg;
        return DocumentKind.WowUi;
    }

    private bool TryGetOpenWowDocument(string uri, out OpenDocumentState? state)
    {
        if (_documents.TryGetValue(uri, out state)) return true;
        var norm = WorkspaceSymbolIndex.NormalizeKey(uri);
        foreach (var kv in _documents)
        {
            if (string.Equals(WorkspaceSymbolIndex.NormalizeKey(kv.Key), norm, StringComparison.OrdinalIgnoreCase))
            {
                state = kv.Value;
                return true;
            }
        }
        state = null;
        return false;
    }

    private bool TryGetOpenOtherDocument(string uri, out OpenOtherDocumentState? state)
    {
        if (_otherDocuments.TryGetValue(uri, out state)) return true;
        var norm = WorkspaceSymbolIndex.NormalizeKey(uri);
        foreach (var kv in _otherDocuments)
        {
            if (string.Equals(WorkspaceSymbolIndex.NormalizeKey(kv.Key), norm, StringComparison.OrdinalIgnoreCase))
            {
                state = kv.Value;
                return true;
            }
        }
        state = null;
        return false;
    }

    private void RemoveWowDocument(string uri)
    {
        if (_documents.Remove(uri)) return;
        var norm = WorkspaceSymbolIndex.NormalizeKey(uri);
        string? matchKey = null;
        foreach (var key in _documents.Keys)
        {
            if (string.Equals(WorkspaceSymbolIndex.NormalizeKey(key), norm, StringComparison.OrdinalIgnoreCase))
            {
                matchKey = key;
                break;
            }
        }
        if (matchKey is not null) _documents.Remove(matchKey);
    }

    private void RemoveOtherDocument(string uri)
    {
        if (_otherDocuments.Remove(uri)) return;
        var norm = WorkspaceSymbolIndex.NormalizeKey(uri);
        string? matchKey = null;
        foreach (var key in _otherDocuments.Keys)
        {
            if (string.Equals(WorkspaceSymbolIndex.NormalizeKey(key), norm, StringComparison.OrdinalIgnoreCase))
            {
                matchKey = key;
                break;
            }
        }
        if (matchKey is not null) _otherDocuments.Remove(matchKey);
    }

    private bool TryGetCSharpBufferAndFile(string uri, out IncrementalTextBuffer? buffer, out IndexedCSharpFile? csFile)
    {
        if (TryGetOpenOtherDocument(uri, out var other) && other is not null && other.Kind == DocumentKind.CSharp)
        {
            buffer = other.Buffer;
            if (!_workspace.TryGetCSharpFile(uri, out csFile) || csFile is null)
            {
                csFile = _workspace.IndexCSharpDocument(uri, buffer.Text, isOpenBuffer: true);
            }
            return true;
        }

        if (_workspace.TryGetCSharpFile(uri, out csFile) && csFile is not null)
        {
            buffer = new IncrementalTextBuffer(csFile.SourceText);
            return true;
        }

        buffer = null;
        csFile = null;
        return false;
    }

    private bool TryGetStyleBufferAndFile(string uri, out IncrementalTextBuffer? buffer, out IndexedStyleFile? styleFile)
    {
        if (TryGetOpenOtherDocument(uri, out var other) && other is not null && other.Kind == DocumentKind.Style)
        {
            buffer = other.Buffer;
            if (!_workspace.TryGetStyleFile(uri, out styleFile) || styleFile is null)
            {
                styleFile = _workspace.IndexStyleDocument(uri, buffer.Text, isOpenBuffer: true);
            }
            return true;
        }

        if (_workspace.TryGetStyleFile(uri, out styleFile) && styleFile is not null)
        {
            buffer = new IncrementalTextBuffer(styleFile.SourceText);
            return true;
        }

        buffer = null;
        styleFile = null;
        return false;
    }

    private IncrementalTextBuffer? LookupExternalStyleBuffer(string filePath)
    {
        if (_workspace.TryGetStyleFile(filePath, out var sf) && sf is not null)
        {
            return new IncrementalTextBuffer(sf.SourceText);
        }
        return null;
    }

    private IncrementalTextBuffer GetBufferForIndexedWow(IndexedWowDocument doc)
    {
        if (TryGetOpenWowDocument(doc.Uri, out var open) && open is not null)
        {
            return open.Buffer;
        }
        return new IncrementalTextBuffer(doc.SourceText);
    }

    private bool DocumentImportsStyle(IndexedWowDocument doc, string styleNormalizedKey)
    {
        for (var i = 0; i < doc.Ast.Imports.Count; i++)
        {
            var imp = doc.Ast.Imports[i];
            if (imp.Kind != WowImportKind.StyleFile) continue;
            var res = _workspace.ResolvePath(doc.FilePath, imp.Target);
            if (res.IsSuccess && string.Equals(WorkspaceSymbolIndex.NormalizeKey(res.NormalizedPath), styleNormalizedKey, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }
        return false;
    }

    private bool DocumentImportsSvg(IndexedWowDocument doc, string svgNormalizedKey)
    {
        for (var i = 0; i < doc.Ast.Imports.Count; i++)
        {
            var imp = doc.Ast.Imports[i];
            if (imp.Kind != WowImportKind.SvgFile) continue;
            var res = _workspace.ResolvePath(doc.FilePath, imp.Target);
            if (!string.IsNullOrEmpty(res.NormalizedPath) &&
                string.Equals(WorkspaceSymbolIndex.NormalizeKey(res.NormalizedPath), svgNormalizedKey, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }
        return false;
    }

    private static bool IsDeclarationRangeOfContract(ComponentContract contract, string uri, LspRange range)
    {
        var normUri = WorkspaceSymbolIndex.NormalizeKey(uri);
        if (string.Equals(WorkspaceSymbolIndex.NormalizeKey(contract.PrimaryUri), normUri, StringComparison.OrdinalIgnoreCase) &&
            range.Equals(contract.DeclarationNameRange))
        {
            return true;
        }

        for (var i = 0; i < contract.PartialCSharpTypes.Count; i++)
        {
            var p = contract.PartialCSharpTypes[i];
            if (string.Equals(WorkspaceSymbolIndex.NormalizeKey(p.Uri), normUri, StringComparison.OrdinalIgnoreCase) &&
                range.Equals(p.NameRange))
            {
                return true;
            }
        }

        return false;
    }

    private static List<LspLocation> SortLocations(List<LspLocation> list)
    {
        list.Sort(static (a, b) =>
        {
            var cmp = string.Compare(a.Uri, b.Uri, StringComparison.OrdinalIgnoreCase);
            if (cmp != 0) return cmp;
            cmp = a.Range.Start.Line.CompareTo(b.Range.Start.Line);
            return cmp != 0 ? cmp : a.Range.Start.Character.CompareTo(b.Range.Start.Character);
        });
        return list;
    }

    private static LspRange SpanToRange(IncrementalTextBuffer buffer, WowSourceSpan span)
        => buffer.GetRange(span.StartOffset, span.Length);

    private static LspRange FirstLineRange(LspRange range) => new(range.Start, range.Start);

    private static LspRange ClampSelectionRange(LspRange outer, LspRange inner)
    {
        var start = ComparePos(inner.Start, outer.Start) < 0 ? outer.Start
            : (ComparePos(inner.Start, outer.End) > 0 ? outer.End : inner.Start);
        var end = ComparePos(inner.End, start) < 0 ? start
            : (ComparePos(inner.End, outer.End) > 0 ? outer.End : inner.End);
        return new LspRange(start, end);
    }

    private static bool IsPositionInsideRange(LspPosition pos, LspRange range)
        => ComparePos(pos, range.Start) >= 0 && ComparePos(pos, range.End) <= 0;

    private static int ComparePos(LspPosition a, LspPosition b)
        => a.Line != b.Line ? a.Line.CompareTo(b.Line) : a.Character.CompareTo(b.Character);

    // =========================================================================
    // Text/cursor context analysis helpers (supports both Legacy & C+D syntax)
    // =========================================================================

    private static bool IsInsideStyleSection(string source, WowUiDocument ast, int offset)
    {
        if (!ast.StyleSpan.IsEmpty)
        {
            return offset >= ast.StyleSpan.StartOffset && offset <= ast.StyleSpan.EndOffset;
        }
        return IsInsideRawTag(source, "<style", "</style>", offset);
    }

    private static bool IsInsideComponentHeaderParams(string source, WowUiDocument ast, int offset)
    {
        if (ast.SyntaxKind != WowComponentSyntaxKind.ComponentDeclaration || ast.ComponentHeaderSpan.IsEmpty)
        {
            return false;
        }
        if (offset < ast.ComponentHeaderSpan.StartOffset || offset > ast.ComponentHeaderSpan.EndOffset)
        {
            return false;
        }
        var openParen = source.IndexOf('(', ast.ComponentHeaderSpan.StartOffset, Math.Min(ast.ComponentHeaderSpan.Length, source.Length - ast.ComponentHeaderSpan.StartOffset));
        if (openParen < 0 || offset <= openParen) return false;
        var closeParen = source.LastIndexOf(')', Math.Min(ast.ComponentHeaderSpan.EndOffset - 1, source.Length - 1));
        return closeParen < openParen || offset <= closeParen;
    }

    private static bool IsInsideScriptSection(string source, WowUiDocument ast, int offset)
    {
        if (ast.SyntaxKind == WowComponentSyntaxKind.ComponentDeclaration ||
            source.Contains("@component", StringComparison.Ordinal))
        {
            if (TryFindComponentBodyOpenBrace(source, ast, out var bodyOpenBrace) && offset > bodyOpenBrace)
            {
                if (TryFindReturnTemplateStart(source, ast, out var returnTemplateStart) && offset >= returnTemplateStart)
                {
                    return false;
                }

                var styleIdx = source.IndexOf("<style", bodyOpenBrace, StringComparison.OrdinalIgnoreCase);
                if (styleIdx >= 0 && offset >= styleIdx)
                {
                    return false;
                }

                if (!ast.ComponentBodySpan.IsEmpty && offset >= ast.ComponentBodySpan.EndOffset)
                {
                    return false;
                }

                return true;
            }
        }

        if (!ast.ScriptSpan.IsEmpty)
        {
            return offset >= ast.ScriptSpan.StartOffset && offset <= ast.ScriptSpan.EndOffset;
        }
        return IsInsideRawTag(source, "<script", "</script>", offset);
    }

    private static bool IsInsideTemplateSection(string source, WowUiDocument ast, int offset)
    {
        if (!ast.TemplateSpan.IsEmpty &&
            offset >= ast.TemplateSpan.StartOffset &&
            offset <= ast.TemplateSpan.EndOffset)
        {
            return true;
        }

        // Fault-tolerant C+D fallback: even when user is mid-typing an unclosed tag like `<AntButton ` inside top-level `return ( ... );`
        if (TryFindReturnTemplateStart(source, ast, out var returnTemplateStart) && offset >= returnTemplateStart)
        {
            var styleIdx = source.IndexOf("<style", returnTemplateStart, StringComparison.OrdinalIgnoreCase);
            if (styleIdx < 0 || offset < styleIdx)
            {
                if (!ast.ComponentBodySpan.IsEmpty && offset >= ast.ComponentBodySpan.EndOffset)
                {
                    return false;
                }
                return true;
            }
        }

        return IsInsideRawTag(source, "<template", "</template>", offset);
    }

    internal static bool TryFindComponentBodyOpenBrace(string source, WowUiDocument ast, out int openBraceOffset)
    {
        openBraceOffset = -1;
        if (!ast.ComponentBodySpan.IsEmpty && ast.ComponentBodySpan.StartOffset < source.Length)
        {
            openBraceOffset = ast.ComponentBodySpan.StartOffset;
            return true;
        }

        var compIdx = source.IndexOf("@component", StringComparison.Ordinal);
        if (compIdx < 0) return false;

        var styleIdx = source.IndexOf("<style", compIdx, StringComparison.OrdinalIgnoreCase);
        var limit = styleIdx >= 0 ? styleIdx : source.Length;
        var parenDepth = 0;
        var inString = false;
        for (var i = compIdx + "@component".Length; i < limit; i++)
        {
            var c = source[i];
            if (inString)
            {
                if (c == '\\' && i + 1 < limit) { i++; continue; }
                if (c == '"') inString = false;
                continue;
            }
            if (c == '"') { inString = true; continue; }
            if (c == '(') parenDepth++;
            else if (c == ')' && parenDepth > 0) parenDepth--;
            else if (c == '{' && parenDepth == 0)
            {
                openBraceOffset = i;
                return true;
            }
        }
        return false;
    }

    internal static bool TryFindReturnTemplateStart(string source, WowUiDocument ast, out int returnTemplateStart)
    {
        returnTemplateStart = -1;
        if (ast.SyntaxKind != WowComponentSyntaxKind.ComponentDeclaration &&
            source.IndexOf("@component", StringComparison.Ordinal) < 0)
        {
            return false;
        }

        if (!ast.ReturnSpan.IsEmpty)
        {
            returnTemplateStart = ast.ReturnSpan.StartOffset;
            return true;
        }

        if (!TryFindComponentBodyOpenBrace(source, ast, out var bodyOpen))
        {
            return false;
        }

        var styleIdx = source.IndexOf("<style", bodyOpen, StringComparison.OrdinalIgnoreCase);
        var searchEnd = styleIdx >= 0 ? styleIdx : source.Length;

        // Track brace depth from `@component ... {` (depth 1) so `return (...)` inside helper methods (depth >= 2)
        // is NEVER mistaken for the top-level component view `return (...)`!
        var braceDepth = 1;
        var pos = bodyOpen + 1;
        while (pos < searchEnd)
        {
            var c = source[pos];
            if (c == '/' && pos + 1 < searchEnd && source[pos + 1] == '/')
            {
                pos += 2;
                while (pos < searchEnd && source[pos] != '\n') pos++;
                continue;
            }
            if (c == '/' && pos + 1 < searchEnd && source[pos + 1] == '*')
            {
                pos += 2;
                while (pos + 1 < searchEnd && !(source[pos] == '*' && source[pos + 1] == '/')) pos++;
                pos = Math.Min(searchEnd, pos + 2);
                continue;
            }
            if (c == '@' && pos + 1 < searchEnd && source[pos + 1] == '"')
            {
                pos += 2;
                while (pos < searchEnd)
                {
                    if (source[pos] == '"')
                    {
                        if (pos + 1 < searchEnd && source[pos + 1] == '"') { pos += 2; continue; }
                        pos++;
                        break;
                    }
                    pos++;
                }
                continue;
            }
            if (c == '"' || c == '\'')
            {
                var q = c;
                pos++;
                while (pos < searchEnd)
                {
                    if (source[pos] == '\\' && pos + 1 < searchEnd) { pos += 2; continue; }
                    if (source[pos] == q) { pos++; break; }
                    pos++;
                }
                continue;
            }

            if (c == '{')
            {
                braceDepth++;
                pos++;
                continue;
            }
            if (c == '}')
            {
                braceDepth--;
                pos++;
                if (braceDepth <= 0) break;
                continue;
            }

            if (braceDepth == 1 &&
                c == 'r' &&
                pos + 6 <= searchEnd &&
                string.CompareOrdinal(source, pos, "return", 0, 6) == 0 &&
                (pos == 0 || !WorkspaceSymbolIndex.IsIdentPart(source[pos - 1])) &&
                (pos + 6 >= searchEnd || !WorkspaceSymbolIndex.IsIdentPart(source[pos + 6])))
            {
                var p = pos + 6;
                while (p < searchEnd && char.IsWhiteSpace(source[p])) p++;
                if (p < searchEnd && (source[p] == '(' || source[p] == '<'))
                {
                    returnTemplateStart = p;
                    return true;
                }
                pos += 6;
                continue;
            }

            pos++;
        }

        return false;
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
        if (beforeColon >= 0 && prefix[beforeColon] == ':') beforeColon--;
        if (beforeColon < 0) return false;
        var ch = prefix[beforeColon];
        if (ch == '&' || ch == ']') return true;
        if (!(WorkspaceSymbolIndex.IsIdentPart(ch) || ch == '-')) return false;

        var tokStart = beforeColon;
        while (tokStart > 0 && (WorkspaceSymbolIndex.IsIdentPart(prefix[tokStart - 1]) || prefix[tokStart - 1] == '-' || prefix[tokStart - 1] == '.' || prefix[tokStart - 1] == '#'))
        {
            tokStart--;
        }
        var token = prefix.Substring(tokStart, beforeColon - tokStart + 1);
        if (token.StartsWith('.') || token.StartsWith('#')) return true;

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

        var end = prefix.Length;
        var start = end;
        while (start > 0 && (WorkspaceSymbolIndex.IsIdentPart(prefix[start - 1]) || prefix[start - 1] == '.'))
        {
            start--;
        }

        if (start == end) return false;
        var chain = prefix.Substring(start, end - start);
        if (start > 0 && WorkspaceSymbolIndex.IsIdentPart(prefix[start - 1])) return false;
        if (!chain.StartsWith("token.", StringComparison.Ordinal)) return false;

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

    private static bool IsInsideQuotesOnLine(string lineText, int col)
    {
        var inQuote = '\0';
        var limit = Math.Min(col, lineText.Length);
        for (var i = 0; i < limit; i++)
        {
            var c = lineText[i];
            if (inQuote != '\0')
            {
                if (c == '\\' && i + 1 < limit) { i++; continue; }
                if (c == inQuote) inQuote = '\0';
            }
            else if (c == '"' || c == '\'')
            {
                inQuote = c;
            }
        }
        return inQuote != '\0';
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
        if (IsInsideUnclosedBrace(prefix, prefix.Length)) return true;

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
        if (lastLt < 0) return true;
        var afterLt = prefix.Substring(lastLt + 1);
        if (afterLt.Contains('>')) return false;
        if (afterLt.StartsWith('/')) return false;
        return afterLt.Length > tagName.Length && char.IsWhiteSpace(afterLt[tagName.Length]);
    }

    private static bool TryFindEnclosingOpenTag(string source, int templateStart, int offset, out string tagName)
        => TryFindEnclosingOpenTag(source, templateStart, offset, out tagName, out _);

    private static bool TryFindEnclosingOpenTag(string source, int templateStart, int offset, out string tagName, out int tagStartOffset)
    {
        tagName = string.Empty;
        tagStartOffset = -1;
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
                        tagStartOffset = pos;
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

    private static bool TryExtractQuotedStringAt(string lineText, int col, out string value, out int start, out int end)
    {
        value = string.Empty;
        start = end = 0;
        if (lineText.Length == 0) return false;
        var clamped = Math.Clamp(col, 0, lineText.Length);

        var open = lineText.LastIndexOf('"', Math.Max(0, clamped - 1));
        if (open < 0) return false;
        var close = lineText.IndexOf('"', open + 1);
        if (close < 0 || clamped > close) return false;

        start = open + 1;
        end = close;
        value = lineText.Substring(start, end - start);
        return true;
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
        var searchFrom = 0;
        while (searchFrom < lineText.Length)
        {
            var idx = lineText.IndexOf(attrName, searchFrom, StringComparison.OrdinalIgnoreCase);
            if (idx < 0) return false;
            searchFrom = idx + attrName.Length;

            // Ensure word boundary before attribute name
            if (idx > 0 && (WorkspaceSymbolIndex.IsIdentPart(lineText[idx - 1]) || lineText[idx - 1] == '-' || lineText[idx - 1] == ':'))
            {
                continue;
            }

            var pos = idx + attrName.Length;
            while (pos < lineText.Length && char.IsWhiteSpace(lineText[pos])) pos++;
            if (pos >= lineText.Length || lineText[pos] != '=') continue;
            pos++;
            while (pos < lineText.Length && char.IsWhiteSpace(lineText[pos])) pos++;
            if (pos >= lineText.Length) continue;
            var q = lineText[pos];
            if (q != '"' && q != '\'') continue;
            var valStart = pos + 1;
            var valEnd = lineText.IndexOf(q, valStart);
            if (valEnd < 0) continue;
            if (col < valStart || col > valEnd) continue;
            start = valStart;
            end = valEnd;
            value = lineText.Substring(valStart, valEnd - valStart);
            return true;
        }
        return false;
    }
}
