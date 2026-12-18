using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using WowUI.Compiler.Core;
using WowUI.Core;
using WowUI.HotReload;
using WowUI.Layout;
using WowUI.Style;

namespace WowUI.PreviewHost;

/// <summary>
/// Zero-build Static AST preview renderer (Scheme A fallback and instant first-paint engine).
/// Parses <c>.wowui</c> templates, inline/external <c>&lt;style lang="less"&gt;</c>, local <c>@import</c> components,
/// <c>&lt;slot&gt;</c> projections, and <c>&lt;path&gt;</c> vector icons into a real <see cref="NodeArena"/>,
/// applying real <see cref="StyleResolver"/> and <see cref="FlexLayoutEngine"/> rules and registering exact
/// 1-based source spans in <see cref="PreviewSourceMapper"/>.
/// </summary>
internal static partial class StaticAstPreviewRenderer
{
    private const int MaxComponentExpansionDepth = 8;

    [GeneratedRegex(@"(?:public|private|protected|internal)?\s*(?:readonly\s+)?Signal<[^>]+>\s+([A-Za-z_][A-Za-z0-9_]*)\s*(?:\{\s*get;\s*\}\s*=\s*|=>\s*|=\s*)new(?:\s*<[^>]+>)?\s*\(\s*(""(?:[^""\\]|\\.)*""|[^)\r\n;]+)\s*\)", RegexOptions.CultureInvariant)]
    private static partial Regex SignalInitRegex();

    [GeneratedRegex(@"(?:public|private|protected|internal)\s+(?:string|int|float|double|bool|decimal)\s+([A-Za-z_][A-Za-z0-9_]*)\s*(?:\{\s*get;\s*(?:private\s+)?set;\s*\}\s*=\s*|=>\s*|=\s*)([^;\r\n]+);", RegexOptions.CultureInvariant)]
    private static partial Regex MemberInitRegex();

    public sealed record StaticRenderResult(
        NodeId RootNode,
        WowUiDocument Document,
        IReadOnlyList<PreviewDiagnostic> Diagnostics,
        int NodeCount);

    private sealed class ExpansionContext
    {
        public required NodeArena Arena { get; init; }
        public required ResolvedTheme Theme { get; init; }
        public required OverlayExternalFileResolver Resolver { get; init; }
        public required PreviewSourceMapper SourceMapper { get; init; }
        public required List<PreviewDiagnostic> Diagnostics { get; init; }
        public ushort NextScopeId = 40000;
        public int NodeCount;
    }

    public static StaticRenderResult Render(
        NodeArena arena,
        NodeId hostRoot,
        string filePath,
        string source,
        in ResolvedTheme theme,
        OverlayExternalFileResolver resolver,
        PreviewSourceMapper sourceMapper)
    {
        var doc = WowUiParser.Parse(filePath, source, resolver);
        var diagnostics = new List<PreviewDiagnostic>(doc.Diagnostics.Count);
        for (var i = 0; i < doc.Diagnostics.Count; i++)
        {
            var d = doc.Diagnostics[i];
            diagnostics.Add(new PreviewDiagnostic(
                d.Code,
                d.Message,
                d.Severity switch
                {
                    WowDiagnosticSeverity.Error => "error",
                    WowDiagnosticSeverity.Warning => "warning",
                    _ => "info"
                },
                string.IsNullOrEmpty(d.FilePath) ? filePath : d.FilePath,
                Math.Max(1, d.Line),
                Math.Max(1, d.Column)));
        }

        var ctx = new ExpansionContext
        {
            Arena = arena,
            Theme = theme,
            Resolver = resolver,
            SourceMapper = sourceMapper,
            Diagnostics = diagnostics
        };

        var rootNode = MountDocument(
            ctx,
            hostRoot,
            doc,
            propOverrides: null,
            projectedDefaultSlot: null,
            projectedNamedSlots: null,
            ancestry: new HashSet<string>(StringComparer.OrdinalIgnoreCase),
            depth: 0);

        if (!rootNode.IsNone && arena.IsAlive(rootNode))
        {
            StyleResolver.ResolveTree(arena, hostRoot);
        }

        return new StaticRenderResult(rootNode, doc, diagnostics, ctx.NodeCount);
    }

    private static NodeId MountDocument(
        ExpansionContext ctx,
        NodeId parent,
        WowUiDocument doc,
        Dictionary<string, string>? propOverrides,
        IReadOnlyList<WowTemplateNode>? projectedDefaultSlot,
        Dictionary<string, List<WowTemplateNode>>? projectedNamedSlots,
        HashSet<string> ancestry,
        int depth)
    {
        var scopeId = ctx.NextScopeId++;
        var theme = ctx.Theme;
        var eval = HotReloadStyleEvaluator.EvaluateDocument(doc, scopeId, in theme);
        if (eval.Succeeded && eval.StyleSheet is not null)
        {
            if (eval.StyleSheet.IsScoped)
            {
                StyleResolver.RegisterScopedStyleSheet(ctx.Arena, eval.StyleSheet);
            }
            else
            {
                StyleResolver.AddGlobalStyleSheet(ctx.Arena, eval.StyleSheet);
            }
        }
        else if (eval.Diagnostics.Count > 0 && depth == 0)
        {
            for (var i = 0; i < eval.Diagnostics.Count; i++)
            {
                var d = eval.Diagnostics[i];
                ctx.Diagnostics.Add(new PreviewDiagnostic(
                    d.Code,
                    d.Message,
                    "warning",
                    d.FilePath ?? doc.FilePath,
                    Math.Max(1, d.Line),
                    Math.Max(1, d.Column)));
            }
        }

        var values = ExtractDefaultValues(doc, propOverrides);
        var importedComponents = BuildComponentImportMap(doc, ctx.Resolver);
        var importedSvgs = BuildSvgImportMap(doc, ctx.Resolver);

        if (doc.TemplateRoot is not null)
        {
            return MaterializeElement(
                ctx,
                parent,
                doc,
                doc.TemplateRoot,
                scopeId,
                values,
                importedComponents,
                importedSvgs,
                projectedDefaultSlot,
                projectedNamedSlots,
                ancestry,
                depth);
        }

        if (doc.TemplateRootNodes.Count > 0)
        {
            var wrapper = CreateTrackedNode(
                ctx,
                parent,
                ElementTag.Div,
                scopeId,
                doc.FilePath,
                doc.TemplateSpan,
                $"<{doc.ComponentName}>");
            ref var spec = ref ctx.Arena.GetLayoutSpec(wrapper);
            spec.IsFlexRow = false;
            spec.FlexGrow = 1f;
            for (var i = 0; i < doc.TemplateRootNodes.Count; i++)
            {
                MaterializeTemplateNode(
                    ctx,
                    wrapper,
                    doc,
                    doc.TemplateRootNodes[i],
                    scopeId,
                    values,
                    importedComponents,
                    importedSvgs,
                    projectedDefaultSlot,
                    projectedNamedSlots,
                    ancestry,
                    depth);
            }
            return wrapper;
        }

        // Empty or severely broken template: render a clean design-time diagnostic placeholder
        var placeholder = CreateTrackedNode(
            ctx,
            parent,
            ElementTag.Div,
            scopeId,
            doc.FilePath,
            doc.ComponentNameSpan,
            $"<{doc.ComponentName}>");
        ApplyPlaceholderCardStyle(ctx.Arena, placeholder, in theme, isRoot: true);
        var label = CreateTrackedNode(
            ctx,
            placeholder,
            ElementTag.Text,
            scopeId,
            doc.FilePath,
            doc.ComponentNameSpan,
            "<text>");
        ctx.Arena.SetText(label, $"<{doc.ComponentName} /> (no template root parsed)");
        ref var labelVis = ref ctx.Arena.GetVisualStyle(label);
        labelVis.TextColorRgba = theme.Alias.ColorTextSecondary.Packed;
        labelVis.FontSize = 14f;
        return placeholder;
    }

    private static void MaterializeTemplateNode(
        ExpansionContext ctx,
        NodeId parent,
        WowUiDocument doc,
        WowTemplateNode node,
        ushort scopeId,
        Dictionary<string, string> values,
        Dictionary<string, string> importedComponents,
        Dictionary<string, string> importedSvgs,
        IReadOnlyList<WowTemplateNode>? projectedDefaultSlot,
        Dictionary<string, List<WowTemplateNode>>? projectedNamedSlots,
        HashSet<string> ancestry,
        int depth)
    {
        switch (node)
        {
            case WowTemplateElement el:
                MaterializeElement(
                    ctx,
                    parent,
                    doc,
                    el,
                    scopeId,
                    values,
                    importedComponents,
                    importedSvgs,
                    projectedDefaultSlot,
                    projectedNamedSlots,
                    ancestry,
                    depth);
                break;

            case WowTemplateTextNode textNode:
                if (!string.IsNullOrWhiteSpace(textNode.Text))
                {
                    var t = CreateTrackedNode(ctx, parent, ElementTag.Text, scopeId, doc.FilePath, textNode.Span, "<text>");
                    ctx.Arena.SetText(t, textNode.Text);
                }
                break;

            case WowTemplateInterpolationNode interp:
                {
                    var t = CreateTrackedNode(ctx, parent, ElementTag.Text, scopeId, doc.FilePath, interp.Span, $"{{{interp.Expression}}}");
                    ctx.Arena.SetText(t, EvaluateExpressionPreview(interp.Expression, values));
                }
                break;

            case WowIfNode ifNode:
                if (ifNode.Branches.Count > 0)
                {
                    // Prefer a branch whose simple identifier/negation evaluates true, else first branch
                    var branch = SelectPreviewBranch(ifNode, values);
                    for (var i = 0; i < branch.Body.Count; i++)
                    {
                        MaterializeTemplateNode(
                            ctx,
                            parent,
                            doc,
                            branch.Body[i],
                            scopeId,
                            values,
                            importedComponents,
                            importedSvgs,
                            projectedDefaultSlot,
                            projectedNamedSlots,
                            ancestry,
                            depth);
                    }
                }
                break;

            case WowForNode forNode:
                // Render 2 representative sample items in static fallback mode
                for (var sampleIdx = 1; sampleIdx <= 2; sampleIdx++)
                {
                    var itemValues = new Dictionary<string, string>(values, StringComparer.Ordinal)
                    {
                        [forNode.ItemVariable] = $"{forNode.ItemVariable} #{sampleIdx}"
                    };
                    if (!string.IsNullOrEmpty(forNode.IndexVariable))
                    {
                        itemValues[forNode.IndexVariable] = (sampleIdx - 1).ToString(CultureInfo.InvariantCulture);
                    }
                    for (var i = 0; i < forNode.Body.Count; i++)
                    {
                        MaterializeTemplateNode(
                            ctx,
                            parent,
                            doc,
                            forNode.Body[i],
                            scopeId,
                            itemValues,
                            importedComponents,
                            importedSvgs,
                            projectedDefaultSlot,
                            projectedNamedSlots,
                            ancestry,
                            depth);
                    }
                }
                break;

            case WowSwitchNode switchNode:
                if (switchNode.Cases.Count > 0)
                {
                    var chosen = switchNode.Cases[0];
                    for (var i = 0; i < chosen.Body.Count; i++)
                    {
                        MaterializeTemplateNode(
                            ctx,
                            parent,
                            doc,
                            chosen.Body[i],
                            scopeId,
                            values,
                            importedComponents,
                            importedSvgs,
                            projectedDefaultSlot,
                            projectedNamedSlots,
                            ancestry,
                            depth);
                    }
                }
                break;

            case WowSlotNode slotNode:
                MaterializeSlotOutlet(
                    ctx,
                    parent,
                    doc,
                    slotNode,
                    scopeId,
                    values,
                    importedComponents,
                    importedSvgs,
                    projectedDefaultSlot,
                    projectedNamedSlots,
                    ancestry,
                    depth);
                break;
        }
    }

    private static void MaterializeSlotOutlet(
        ExpansionContext ctx,
        NodeId parent,
        WowUiDocument doc,
        WowSlotNode slotNode,
        ushort scopeId,
        Dictionary<string, string> values,
        Dictionary<string, string> importedComponents,
        Dictionary<string, string> importedSvgs,
        IReadOnlyList<WowTemplateNode>? projectedDefaultSlot,
        Dictionary<string, List<WowTemplateNode>>? projectedNamedSlots,
        HashSet<string> ancestry,
        int depth)
    {
        IReadOnlyList<WowTemplateNode>? projected = null;
        if (!string.IsNullOrWhiteSpace(slotNode.Name))
        {
            if (projectedNamedSlots is not null && projectedNamedSlots.TryGetValue(slotNode.Name!, out var list))
            {
                projected = list;
            }
        }
        else if (projectedDefaultSlot is { Count: > 0 })
        {
            projected = projectedDefaultSlot;
        }

        var nodes = projected ?? slotNode.FallbackChildren;
        for (var i = 0; i < nodes.Count; i++)
        {
            MaterializeTemplateNode(
                ctx,
                parent,
                doc,
                nodes[i],
                scopeId,
                values,
                importedComponents,
                importedSvgs,
                projectedDefaultSlot: null,
                projectedNamedSlots: null,
                ancestry,
                depth);
        }
    }

    private static NodeId MaterializeElement(
        ExpansionContext ctx,
        NodeId parent,
        WowUiDocument doc,
        WowTemplateElement el,
        ushort scopeId,
        Dictionary<string, string> values,
        Dictionary<string, string> importedComponents,
        Dictionary<string, string> importedSvgs,
        IReadOnlyList<WowTemplateNode>? projectedDefaultSlot,
        Dictionary<string, List<WowTemplateNode>>? projectedNamedSlots,
        HashSet<string> ancestry,
        int depth)
    {
        // <template slot="..."> wrapper used for named slot projection
        if (string.Equals(el.Tag, "template", StringComparison.OrdinalIgnoreCase))
        {
            var last = NodeId.None;
            for (var i = 0; i < el.ChildNodes.Count; i++)
            {
                MaterializeTemplateNode(
                    ctx,
                    parent,
                    doc,
                    el.ChildNodes[i],
                    scopeId,
                    values,
                    importedComponents,
                    importedSvgs,
                    projectedDefaultSlot,
                    projectedNamedSlots,
                    ancestry,
                    depth);
            }
            return last;
        }

        // Custom PascalCase component or imported SVG icon
        if (el.IsCustomComponent)
        {
            if (importedSvgs.TryGetValue(el.Tag, out var svgPath))
            {
                return MaterializeImportedSvg(ctx, parent, doc, el, svgPath, scopeId);
            }

            if (depth < MaxComponentExpansionDepth &&
                TryResolveLocalComponentFile(doc, el.Tag, importedComponents, ctx.Resolver, out var childPath) &&
                !ancestry.Contains(childPath) &&
                ctx.Resolver.TryGetFileText(childPath, out var childSource))
            {
                var childDoc = WowUiParser.Parse(childPath, childSource, ctx.Resolver);
                var childProps = ExtractPassedProps(el, values);
                ExtractSlotProjections(el, out var defaultSlotNodes, out var namedSlotNodes);

                ancestry.Add(childPath);
                try
                {
                    return MountDocument(
                        ctx,
                        parent,
                        childDoc,
                        childProps,
                        defaultSlotNodes,
                        namedSlotNodes,
                        ancestry,
                        depth + 1);
                }
                finally
                {
                    ancestry.Remove(childPath);
                }
            }

            // External library component (e.g. AntButton, AntCard, ArcButton) in static fallback mode:
            // render a semantic placeholder box with its title/label and projected children so layout stays clear.
            return MaterializeExternalComponentPlaceholder(
                ctx,
                parent,
                doc,
                el,
                scopeId,
                values,
                importedComponents,
                importedSvgs,
                ancestry,
                depth);
        }

        var tag = MapIntrinsicTag(el.Tag);
        var span = !el.TagSpan.IsEmpty ? el.TagSpan : el.Span;
        var summary = PreviewSourceMapper.BuildElementSummary(
            el.Tag,
            el.Attributes.TryGetValue("class", out var clsVal) ? clsVal : null);
        var node = CreateTrackedNode(ctx, parent, tag, scopeId, doc.FilePath, span, summary);

        ApplyElementAttributes(ctx, node, el, values);

        // Determine if element has inline direct text or child nodes
        if (el.ChildNodes.Count == 0 && !string.IsNullOrEmpty(el.TextContent))
        {
            ctx.Arena.SetText(node, ResolveInlineText(el.TextContent, values));
        }
        else if (IsPureTextContent(el))
        {
            ctx.Arena.SetText(node, ComposePureText(el.ChildNodes, values));
        }
        else
        {
            for (var i = 0; i < el.ChildNodes.Count; i++)
            {
                MaterializeTemplateNode(
                    ctx,
                    node,
                    doc,
                    el.ChildNodes[i],
                    scopeId,
                    values,
                    importedComponents,
                    importedSvgs,
                    projectedDefaultSlot,
                    projectedNamedSlots,
                    ancestry,
                    depth);
            }
        }

        // Apply sensible intrinsic defaults for <button> / <input> when unstyled
        var theme = ctx.Theme;
        ApplyIntrinsicDefaults(ctx.Arena, node, tag, in theme);
        return node;
    }

    private static NodeId MaterializeImportedSvg(
        ExpansionContext ctx,
        NodeId parent,
        WowUiDocument doc,
        WowTemplateElement el,
        string svgPath,
        ushort scopeId)
    {
        var span = !el.TagSpan.IsEmpty ? el.TagSpan : el.Span;
        var node = CreateTrackedNode(ctx, parent, ElementTag.Path, scopeId, doc.FilePath, span, $"<{el.Tag} />");
        var size = 20f;
        if (el.Attributes.TryGetValue("Size", out var szStr) && float.TryParse(szStr.Trim().TrimEnd('p', 'x', 'f'), NumberStyles.Float, CultureInfo.InvariantCulture, out var parsedSz) && parsedSz > 0f)
        {
            size = parsedSz;
        }
        ref var spec = ref ctx.Arena.GetLayoutSpec(node);
        spec.Width = size;
        spec.Height = size;

        if (ctx.Resolver.TryGetFileText(svgPath, out var svgText))
        {
            var parsed = SvgAssetParser.Parse(svgPath, svgText);
            if (parsed.Layers.Count > 0)
            {
                var layers = new VectorPathLayer[parsed.Layers.Count];
                for (var i = 0; i < parsed.Layers.Count; i++)
                {
                    var p = parsed.Layers[i];
                    var vp = SvgPathParser.Parse(p.PathData);
                    layers[i] = VectorPathLayer.FilledIcon(
                        vp,
                        Math.Max(1f, parsed.ViewBoxWidth > 0f ? parsed.ViewBoxWidth : 24f));
                }
                VectorPathTable.For(ctx.Arena).Set(ctx.Arena, node, new NodeVectorPathSpec(layers));
            }
        }

        ref var vis = ref ctx.Arena.GetVisualStyle(node);
        vis.TextColorRgba = ctx.Theme.Alias.ColorPrimary.Packed;
        return node;
    }

    private static NodeId MaterializeExternalComponentPlaceholder(
        ExpansionContext ctx,
        NodeId parent,
        WowUiDocument doc,
        WowTemplateElement el,
        ushort scopeId,
        Dictionary<string, string> values,
        Dictionary<string, string> importedComponents,
        Dictionary<string, string> importedSvgs,
        HashSet<string> ancestry,
        int depth)
    {
        var span = !el.TagSpan.IsEmpty ? el.TagSpan : el.Span;
        var node = CreateTrackedNode(ctx, parent, ElementTag.Div, scopeId, doc.FilePath, span, $"<{el.Tag}>");
        var theme = ctx.Theme;
        ApplyPlaceholderCardStyle(ctx.Arena, node, in theme, isRoot: false);

        var caption = BuildExternalComponentCaption(el, values);
        var header = CreateTrackedNode(ctx, node, ElementTag.Text, scopeId, doc.FilePath, span, $"<{el.Tag}>");
        ctx.Arena.SetText(header, caption);
        ref var headerVis = ref ctx.Arena.GetVisualStyle(header);
        headerVis.FontSize = 12f;
        headerVis.TextColorRgba = theme.Alias.ColorPrimary.Packed;

        if (el.ChildNodes.Count > 0)
        {
            for (var i = 0; i < el.ChildNodes.Count; i++)
            {
                MaterializeTemplateNode(
                    ctx,
                    node,
                    doc,
                    el.ChildNodes[i],
                    scopeId,
                    values,
                    importedComponents,
                    importedSvgs,
                    projectedDefaultSlot: null,
                    projectedNamedSlots: null,
                    ancestry,
                    depth + 1);
            }
        }

        return node;
    }

    private static void ApplyElementAttributes(
        ExpansionContext ctx,
        NodeId node,
        WowTemplateElement el,
        Dictionary<string, string> values)
    {
        if (el.Attributes.TryGetValue("class", out var cls) && !string.IsNullOrWhiteSpace(cls))
        {
            var tokens = cls.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            for (var i = 0; i < tokens.Length; i++)
            {
                ctx.Arena.ToggleClass(node, CssAtomRegistry.Intern(tokens[i]), true);
            }
        }

        for (var i = 0; i < el.AttributeNodes.Count; i++)
        {
            var attr = el.AttributeNodes[i];
            if (attr.Name.StartsWith("data-", StringComparison.OrdinalIgnoreCase))
            {
                StyleResolver.SetDataAttribute(ctx.Arena, node, attr.Name, attr.Value);
            }
            else if (attr.Kind == WowAttributeKind.StyleBinding && !string.IsNullOrEmpty(attr.BindingTarget))
            {
                var theme = ctx.Theme;
                ApplyInlineStyleHint(ctx.Arena, node, attr.BindingTarget!, attr.Value, in theme);
            }
        }

        if (ctx.Arena.GetTag(node) == ElementTag.Path &&
            el.Attributes.TryGetValue("d", out var pathData) &&
            !string.IsNullOrWhiteSpace(pathData))
        {
            var vp = SvgPathParser.Parse(pathData);
            if (vp.VerbCount > 0)
            {
                var vb = 1024f;
                if (el.Attributes.TryGetValue("viewBoxSize", out var vbStr) &&
                    float.TryParse(vbStr, NumberStyles.Float, CultureInfo.InvariantCulture, out var parsedVb) &&
                    parsedVb > 0f)
                {
                    vb = parsedVb;
                }
                VectorPathTable.For(ctx.Arena).SetLayer(ctx.Arena, node, VectorPathLayer.FilledIcon(vp, vb));
            }
        }

        if (ctx.Arena.GetTag(node) == ElementTag.Input &&
            string.IsNullOrEmpty(ctx.Arena.GetText(node)) &&
            el.Attributes.TryGetValue("placeholder", out var placeholder) &&
            !string.IsNullOrEmpty(placeholder))
        {
            ctx.Arena.SetText(node, ResolveInlineText(placeholder, values));
        }
    }

    private static void ApplyInlineStyleHint(
        NodeArena arena,
        NodeId node,
        string propertyName,
        string rawValue,
        in ResolvedTheme theme)
    {
        var alias = theme.Alias;
        var prop = propertyName.Trim().ToLowerInvariant();
        if (prop is "background" or "background-color" or "backgroundcolor")
        {
            if (HotReloadStyleEvaluator.TryEvaluateColor(rawValue, in alias, out var bg))
            {
                StyleResolver.SetInlineStyle(arena, node, new StyleDeclaration { Background = bg });
            }
        }
        else if (prop is "color")
        {
            if (HotReloadStyleEvaluator.TryEvaluateColor(rawValue, in alias, out var fg))
            {
                StyleResolver.SetInlineStyle(arena, node, new StyleDeclaration { Color = fg });
            }
        }
        else if (prop is "width" or "height")
        {
            if (HotReloadStyleEvaluator.TryEvaluateFloat(rawValue, in alias, out var px))
            {
                var decl = prop == "width" ? new StyleDeclaration { Width = px } : new StyleDeclaration { Height = px };
                StyleResolver.SetInlineStyle(arena, node, decl);
            }
        }
    }

    private static void ApplyIntrinsicDefaults(NodeArena arena, NodeId node, ElementTag tag, in ResolvedTheme theme)
    {
        if (tag == ElementTag.Input)
        {
            ref var spec = ref arena.GetLayoutSpec(node);
            if (float.IsNaN(spec.Height) || spec.Height <= 0f)
            {
                spec.Height = 32f;
            }
        }
        else if (tag == ElementTag.Button)
        {
            ref var vis = ref arena.GetVisualStyle(node);
            if (vis.FontSize <= 0f)
            {
                vis.FontSize = theme.Alias.FontSize;
            }
        }
    }

    private static void ApplyPlaceholderCardStyle(NodeArena arena, NodeId node, in ResolvedTheme theme, bool isRoot)
    {
        ref var spec = ref arena.GetLayoutSpec(node);
        spec.IsFlexRow = false;
        spec.Gap = 6f;
        spec.Padding = isRoot ? new EdgeInsets(16f, 16f, 16f, 16f) : new EdgeInsets(8f, 10f, 8f, 10f);
        spec.Border = EdgeInsets.All(1f);
        if (isRoot) spec.FlexGrow = 1f;

        ref var vis = ref arena.GetVisualStyle(node);
        vis.BackgroundRgba = theme.Alias.ColorBgContainer.Packed;
        vis.BorderColorRgba = theme.Alias.ColorBorder.Packed;
        vis.BorderRadius = theme.Alias.BorderRadius;
    }

    private static NodeId CreateTrackedNode(
        ExpansionContext ctx,
        NodeId parent,
        ElementTag tag,
        ushort scopeId,
        string filePath,
        WowSourceSpan span,
        string summary)
    {
        var node = ctx.Arena.CreateNode(tag, summary);
        if (!parent.IsNone)
        {
            ctx.Arena.AppendChild(parent, node);
        }
        StyleResolver.SetNodeScope(ctx.Arena, node, scopeId);
        ctx.SourceMapper.RegisterDirectNode(node, filePath, span, summary);
        ctx.NodeCount++;
        return node;
    }

    private static ElementTag MapIntrinsicTag(string tag)
    {
        return tag.ToLowerInvariant() switch
        {
            "span" or "label" => ElementTag.Span,
            "text" or "p" or "h1" or "h2" or "h3" or "h4" => ElementTag.Text,
            "button" => ElementTag.Button,
            "input" or "textarea" => ElementTag.Input,
            "img" or "image" => ElementTag.Image,
            "scroll-view" or "scrollview" => ElementTag.ScrollView,
            "virtual-list" or "virtuallist" => ElementTag.VirtualList,
            "path" => ElementTag.Path,
            _ => ElementTag.Div
        };
    }

    private static Dictionary<string, string> ExtractDefaultValues(
        WowUiDocument doc,
        Dictionary<string, string>? propOverrides)
    {
        var values = new Dictionary<string, string>(StringComparer.Ordinal);
        for (var i = 0; i < doc.Params.Count; i++)
        {
            var p = doc.Params[i];
            if (!string.IsNullOrWhiteSpace(p.DefaultExpression))
            {
                values[p.PropertyName] = CleanLiteral(p.DefaultExpression!);
            }
        }

        if (!string.IsNullOrWhiteSpace(doc.ScriptCode))
        {
            foreach (Match m in SignalInitRegex().Matches(doc.ScriptCode))
            {
                var name = m.Groups[1].Value;
                var val = CleanLiteral(m.Groups[2].Value);
                if (!values.ContainsKey(name))
                {
                    values[name] = val;
                }
            }

            foreach (Match m in MemberInitRegex().Matches(doc.ScriptCode))
            {
                var name = m.Groups[1].Value;
                var val = CleanLiteral(m.Groups[2].Value);
                if (!values.ContainsKey(name))
                {
                    values[name] = val;
                }
            }
        }

        if (propOverrides is not null)
        {
            foreach (var kv in propOverrides)
            {
                values[kv.Key] = kv.Value;
            }
        }

        return values;
    }

    private static string CleanLiteral(string raw)
    {
        var trimmed = raw.Trim();
        if (trimmed.Length >= 2 && trimmed[0] == '"' && trimmed[^1] == '"')
        {
            return trimmed[1..^1].Replace("\\\"", "\"", StringComparison.Ordinal);
        }
        return trimmed;
    }

    private static string EvaluateExpressionPreview(string expr, Dictionary<string, string> values)
    {
        var trimmed = expr.Trim();
        if (trimmed.EndsWith(".Value", StringComparison.Ordinal))
        {
            var rootName = trimmed[..^6].Trim();
            if (values.TryGetValue(rootName, out var signalVal))
            {
                return signalVal;
            }
        }

        if (values.TryGetValue(trimmed, out var directVal))
        {
            return directVal;
        }

        var dot = trimmed.IndexOf('.');
        if (dot > 0)
        {
            var head = trimmed[..dot];
            if (values.TryGetValue(head, out var headVal))
            {
                return $"{headVal} ({trimmed[(dot + 1)..]})";
            }
        }

        return $"{{{trimmed}}}";
    }

    private static string ResolveInlineText(string text, Dictionary<string, string> values)
    {
        var trimmed = text.Trim();
        if (trimmed.Length >= 2 && trimmed[0] == '{' && trimmed[^1] == '}')
        {
            return EvaluateExpressionPreview(trimmed[1..^1], values);
        }
        return text;
    }

    private static bool IsPureTextContent(WowTemplateElement el)
    {
        if (el.ChildNodes.Count == 0) return false;
        for (var i = 0; i < el.ChildNodes.Count; i++)
        {
            var kind = el.ChildNodes[i].Kind;
            if (kind != WowTemplateNodeKind.Text && kind != WowTemplateNodeKind.Interpolation)
            {
                return false;
            }
        }
        return true;
    }

    private static string ComposePureText(List<WowTemplateNode> nodes, Dictionary<string, string> values)
    {
        var sb = new StringBuilder();
        for (var i = 0; i < nodes.Count; i++)
        {
            if (nodes[i] is WowTemplateTextNode t)
            {
                sb.Append(t.Text);
            }
            else if (nodes[i] is WowTemplateInterpolationNode interp)
            {
                sb.Append(EvaluateExpressionPreview(interp.Expression, values));
            }
        }
        return sb.ToString();
    }

    private static WowIfBranch SelectPreviewBranch(WowIfNode ifNode, Dictionary<string, string> values)
    {
        for (var i = 0; i < ifNode.Branches.Count; i++)
        {
            var br = ifNode.Branches[i];
            if (br.IsElse) return br;
            var cond = (br.Condition ?? string.Empty).Trim();
            var negated = cond.StartsWith('!');
            var key = negated ? cond[1..].Trim() : cond;
            if (key.EndsWith(".Value", StringComparison.Ordinal))
            {
                key = key[..^6].Trim();
            }
            if (values.TryGetValue(key, out var val))
            {
                var truthy = !string.Equals(val, "false", StringComparison.OrdinalIgnoreCase)
                    && !string.Equals(val, "0", StringComparison.Ordinal)
                    && !string.Equals(val, "null", StringComparison.OrdinalIgnoreCase)
                    && !string.IsNullOrEmpty(val);
                if (negated ? !truthy : truthy)
                {
                    return br;
                }
            }
        }
        return ifNode.Branches[0];
    }

    private static Dictionary<string, string> BuildComponentImportMap(
        WowUiDocument doc,
        OverlayExternalFileResolver resolver)
    {
        var map = new Dictionary<string, string>(StringComparer.Ordinal);
        for (var i = 0; i < doc.Imports.Count; i++)
        {
            var imp = doc.Imports[i];
            if (imp.Kind != WowImportKind.ComponentFile) continue;
            var res = resolver.ResolvePath(doc.FilePath, imp.Target);
            if (res.Status != WowPathResolutionStatus.Ok || string.IsNullOrEmpty(res.NormalizedPath)) continue;

            var alias = !string.IsNullOrWhiteSpace(imp.Alias)
                ? imp.Alias!
                : Path.GetFileNameWithoutExtension(res.NormalizedPath);
            if (!string.IsNullOrEmpty(alias))
            {
                map[alias] = res.NormalizedPath;
            }
        }
        return map;
    }

    private static Dictionary<string, string> BuildSvgImportMap(
        WowUiDocument doc,
        OverlayExternalFileResolver resolver)
    {
        var map = new Dictionary<string, string>(StringComparer.Ordinal);
        for (var i = 0; i < doc.Imports.Count; i++)
        {
            var imp = doc.Imports[i];
            if (imp.Kind != WowImportKind.SvgFile) continue;
            var res = resolver.ResolvePath(doc.FilePath, imp.Target);
            if (res.Status != WowPathResolutionStatus.Ok || string.IsNullOrEmpty(res.NormalizedPath)) continue;

            var alias = !string.IsNullOrWhiteSpace(imp.Alias)
                ? imp.Alias!
                : Path.GetFileNameWithoutExtension(res.NormalizedPath);
            if (!string.IsNullOrEmpty(alias))
            {
                map[alias] = res.NormalizedPath;
            }
        }
        return map;
    }

    private static bool TryResolveLocalComponentFile(
        WowUiDocument doc,
        string tag,
        Dictionary<string, string> importedComponents,
        OverlayExternalFileResolver resolver,
        out string resolvedPath)
    {
        if (importedComponents.TryGetValue(tag, out resolvedPath!))
        {
            return true;
        }

        // Also check sibling <SimpleName>.wowui in the same directory
        var simple = tag.Contains('.') ? tag[(tag.LastIndexOf('.') + 1)..] : tag;
        var res = resolver.ResolvePath(doc.FilePath, $"./{simple}.wowui");
        if (res.Status == WowPathResolutionStatus.Ok && !string.IsNullOrEmpty(res.NormalizedPath))
        {
            resolvedPath = res.NormalizedPath;
            return true;
        }

        resolvedPath = string.Empty;
        return false;
    }

    private static Dictionary<string, string> ExtractPassedProps(
        WowTemplateElement el,
        Dictionary<string, string> parentValues)
    {
        var result = new Dictionary<string, string>(StringComparer.Ordinal);
        for (var i = 0; i < el.AttributeNodes.Count; i++)
        {
            var attr = el.AttributeNodes[i];
            if (attr.Kind is WowAttributeKind.Event or WowAttributeKind.Ref or WowAttributeKind.SlotTarget)
            {
                continue;
            }

            if (attr.IsBooleanShorthand)
            {
                result[attr.Name] = "true";
            }
            else if (attr.IsExpression)
            {
                result[attr.Name] = EvaluateExpressionPreview(attr.Value, parentValues);
            }
            else
            {
                result[attr.Name] = attr.Value;
            }
        }
        return result;
    }

    private static void ExtractSlotProjections(
        WowTemplateElement el,
        out List<WowTemplateNode> defaultSlot,
        out Dictionary<string, List<WowTemplateNode>> namedSlots)
    {
        defaultSlot = new List<WowTemplateNode>();
        namedSlots = new Dictionary<string, List<WowTemplateNode>>(StringComparer.Ordinal);

        for (var i = 0; i < el.ChildNodes.Count; i++)
        {
            var child = el.ChildNodes[i];
            if (child is WowTemplateElement childEl &&
                childEl.Attributes.TryGetValue("slot", out var slotName) &&
                !string.IsNullOrWhiteSpace(slotName))
            {
                if (!namedSlots.TryGetValue(slotName, out var list))
                {
                    list = new List<WowTemplateNode>();
                    namedSlots[slotName] = list;
                }

                if (string.Equals(childEl.Tag, "template", StringComparison.OrdinalIgnoreCase))
                {
                    list.AddRange(childEl.ChildNodes);
                }
                else
                {
                    list.Add(childEl);
                }
            }
            else
            {
                defaultSlot.Add(child);
            }
        }
    }

    private static string BuildExternalComponentCaption(WowTemplateElement el, Dictionary<string, string> values)
    {
        string? primary = null;
        string[] candidateProps = ["Text", "Title", "Label", "Placeholder", "Header", "Content", "Name"];
        for (var i = 0; i < candidateProps.Length; i++)
        {
            if (el.Attributes.TryGetValue(candidateProps[i], out var v) && !string.IsNullOrWhiteSpace(v))
            {
                primary = ResolveInlineText(v, values);
                break;
            }
        }

        if (string.IsNullOrWhiteSpace(primary) && !string.IsNullOrWhiteSpace(el.TextContent))
        {
            primary = ResolveInlineText(el.TextContent, values);
        }

        return string.IsNullOrWhiteSpace(primary)
            ? $"<{el.Tag} />"
            : $"<{el.Tag}> {primary}";
    }
}
