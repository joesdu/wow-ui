using System.Globalization;
using System.Text;
using WowUI.Compiler.Core;
using WowUI.Core;
using WowUI.HotReload;
using WowUI.Layout;
using WowUI.Style;

namespace WowUI.PreviewHost;

/// <summary>
/// Hybrid Static AST preview renderer (instant first-paint and real-time unsaved editing engine).
/// Parses <c>.wowui</c> templates, inline/external <c>&lt;style lang="less"&gt;</c> with custom component tokens,
/// all 36 extended Flexbox/Grid/Position/Overflow layout properties, dynamic <c>class:*</c>/<c>state:*</c>/<c>data-*</c>/<c>style:*</c>
/// bindings, C# control-flow expressions, local project-wide <c>.wowui</c> components, and hybrid real mounting
/// of compiled library components (<c>AntButton</c>, <c>ArcButton</c>, <c>AdmButton</c>, <c>AntCard</c>, etc.)
/// into a real <see cref="NodeArena"/> with exact 1-based source spans.
/// </summary>
internal static class StaticAstPreviewRenderer
{
    private const int MaxComponentExpansionDepth = 8;

    public sealed record StaticRenderResult(
        NodeId RootNode,
        WowUiDocument Document,
        IReadOnlyList<PreviewDiagnostic> Diagnostics,
        int NodeCount,
        IReadOnlyList<PreviewExtendedLayoutEvaluator.CompiledSheet> ExtendedLayoutSheets,
        IReadOnlyList<WowComponent> MountedHybridComponents);

    private sealed class ExpansionContext
    {
        public required NodeArena Arena { get; init; }
        public required NodeId HostRoot { get; init; }
        public required ResolvedTheme Theme { get; init; }
        public required OverlayExternalFileResolver Resolver { get; init; }
        public required PreviewSourceMapper SourceMapper { get; init; }
        public required List<PreviewDiagnostic> Diagnostics { get; init; }
        public required List<PreviewExtendedLayoutEvaluator.CompiledSheet> ExtendedLayoutSheets { get; init; }
        public required List<WowComponent> MountedHybridComponents { get; init; }
        public PreviewAssemblyLoader.LoadedPreviewBundle? Bundle { get; init; }
        public StyleSheetCache? StyleCache { get; init; }
        public Dictionary<string, string>? ProjectWowUiIndex;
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
        PreviewSourceMapper sourceMapper,
        PreviewAssemblyLoader.LoadedPreviewBundle? bundle = null,
        StyleSheetCache? styleCache = null)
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
            HostRoot = hostRoot,
            Theme = theme,
            Resolver = resolver,
            SourceMapper = sourceMapper,
            Diagnostics = diagnostics,
            ExtendedLayoutSheets = new List<PreviewExtendedLayoutEvaluator.CompiledSheet>(4),
            MountedHybridComponents = new List<WowComponent>(4),
            Bundle = bundle,
            StyleCache = styleCache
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

        // Apply themes to any hybrid real library components mounted inside this Static AST tree
        if (ctx.Bundle is not null && ctx.StyleCache is not null && ctx.MountedHybridComponents.Count > 0)
        {
            PreviewAssemblyLoader.ApplyThemesToMountedComponents(
                ctx.Bundle,
                arena,
                hostRoot,
                ctx.MountedHybridComponents,
                in theme,
                ctx.StyleCache);
        }

        if (!rootNode.IsNone && arena.IsAlive(rootNode))
        {
            StyleResolver.ResolveTree(arena, hostRoot);
            if (ctx.ExtendedLayoutSheets.Count > 0)
            {
                PreviewExtendedLayoutEvaluator.ApplyTree(arena, hostRoot, ctx.ExtendedLayoutSheets);
            }
        }

        return new StaticRenderResult(
            rootNode,
            doc,
            diagnostics,
            ctx.NodeCount,
            ctx.ExtendedLayoutSheets,
            ctx.MountedHybridComponents);
    }

    private static NodeId MountDocument(
        ExpansionContext ctx,
        NodeId parent,
        WowUiDocument doc,
        Dictionary<string, object?>? propOverrides,
        IReadOnlyList<WowTemplateNode>? projectedDefaultSlot,
        Dictionary<string, List<WowTemplateNode>>? projectedNamedSlots,
        HashSet<string> ancestry,
        int depth)
    {
        var scopeId = ctx.NextScopeId++;
        var theme = ctx.Theme;
        var tokenResolver = new PreviewTokenResolver(doc, in theme, ctx.Bundle, ctx.Resolver);
        var eval = HotReloadStyleEvaluator.EvaluateDocument(doc, scopeId, in theme, tokenResolver);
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

        var extSheet = PreviewExtendedLayoutEvaluator.Compile(doc, scopeId, in theme, tokenResolver);
        if (extSheet is not null)
        {
            ctx.ExtendedLayoutSheets.Add(extSheet);
        }

        var evalScope = PreviewExpressionEvaluator.BuildScope(doc, ctx.Resolver, propOverrides);
        var importedComponents = BuildComponentImportMap(doc, ctx.Resolver);
        var importedSvgs = BuildSvgImportMap(doc, ctx.Resolver);

        if (doc.TemplateRoot is not null)
        {
            var rootNode = MaterializeElement(
                ctx,
                parent,
                doc,
                doc.TemplateRoot,
                scopeId,
                evalScope,
                tokenResolver,
                importedComponents,
                importedSvgs,
                projectedDefaultSlot,
                projectedNamedSlots,
                ancestry,
                depth);

            // When designing a standalone button/control component whose template has empty default text
            // (e.g., AntButton `<button class="ant-btn" />`, ArcButton with `Text = ""` and empty `<slot />`),
            // inject a readable design-time sample label so the component renders visibly at natural size.
            if (depth == 0 && !rootNode.IsNone && ctx.Arena.IsAlive(rootNode))
            {
                EnsureStandaloneControlHasReadableContent(ctx, rootNode, doc, scopeId);
            }

            return rootNode;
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
            StyleResolver.SetInlineStyle(ctx.Arena, wrapper, new StyleDeclaration
            {
                IsFlexRow = false,
                FlexGrow = 1f
            });
            for (var i = 0; i < doc.TemplateRootNodes.Count; i++)
            {
                MaterializeTemplateNode(
                    ctx,
                    wrapper,
                    doc,
                    doc.TemplateRootNodes[i],
                    scopeId,
                    evalScope,
                    tokenResolver,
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
        StyleResolver.SetInlineStyle(ctx.Arena, label, new StyleDeclaration
        {
            Color = theme.Alias.ColorTextSecondary,
            FontSize = 14f
        });
        return placeholder;
    }

    private static void EnsureStandaloneControlHasReadableContent(
        ExpansionContext ctx,
        NodeId rootNode,
        WowUiDocument doc,
        ushort scopeId)
    {
        var tag = ctx.Arena.GetTag(rootNode);
        if (tag is not (ElementTag.Button or ElementTag.Span))
        {
            return;
        }

        if (HasVisibleContent(ctx.Arena, rootNode))
        {
            return;
        }

        var sample = doc.ComponentName.Contains("Button", StringComparison.OrdinalIgnoreCase) || tag == ElementTag.Button
            ? "Button"
            : doc.ComponentName;
        var labelNode = CreateTrackedNode(
            ctx,
            rootNode,
            ElementTag.Text,
            scopeId,
            doc.FilePath,
            doc.TemplateRoot?.TagSpan ?? doc.ComponentNameSpan,
            "<design-time label>");
        ctx.Arena.SetText(labelNode, sample);
    }

    private static bool HasVisibleContent(NodeArena arena, NodeId root)
    {
        if (!string.IsNullOrWhiteSpace(arena.GetText(root))) return true;
        var child = arena.GetTopology(root).FirstChild;
        while (!child.IsNone)
        {
            if (arena.IsAlive(child))
            {
                if (arena.GetTag(child) == ElementTag.Path || arena.GetTag(child) == ElementTag.Image)
                {
                    return true;
                }
                if (HasVisibleContent(arena, child))
                {
                    return true;
                }
            }
            child = arena.GetTopology(child).NextSibling;
        }
        return false;
    }

    private static void MaterializeTemplateNode(
        ExpansionContext ctx,
        NodeId parent,
        WowUiDocument doc,
        WowTemplateNode node,
        ushort scopeId,
        PreviewExpressionEvaluator.EvalScope evalScope,
        PreviewTokenResolver tokenResolver,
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
                    evalScope,
                    tokenResolver,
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
                    ctx.Arena.SetText(t, PreviewExpressionEvaluator.FormatForDisplay(interp.Expression, evalScope));
                }
                break;

            case WowIfNode ifNode:
                {
                    var branch = SelectPreviewBranch(ifNode, evalScope);
                    if (branch is not null)
                    {
                        for (var i = 0; i < branch.Body.Count; i++)
                        {
                            MaterializeTemplateNode(
                                ctx,
                                parent,
                                doc,
                                branch.Body[i],
                                scopeId,
                                evalScope,
                                tokenResolver,
                                importedComponents,
                                importedSvgs,
                                projectedDefaultSlot,
                                projectedNamedSlots,
                                ancestry,
                                depth);
                        }
                    }
                }
                break;

            case WowForNode forNode:
                // Render 2 representative sample items in static fallback mode
                for (var sampleIdx = 1; sampleIdx <= 2; sampleIdx++)
                {
                    var itemScope = new PreviewExpressionEvaluator.EvalScope(evalScope);
                    itemScope.Set(forNode.ItemVariable, $"{forNode.ItemVariable} #{sampleIdx}");
                    if (!string.IsNullOrEmpty(forNode.IndexVariable))
                    {
                        itemScope.Set(forNode.IndexVariable, sampleIdx - 1);
                    }
                    for (var i = 0; i < forNode.Body.Count; i++)
                    {
                        MaterializeTemplateNode(
                            ctx,
                            parent,
                            doc,
                            forNode.Body[i],
                            scopeId,
                            itemScope,
                            tokenResolver,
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
                {
                    var chosen = SelectSwitchCase(switchNode, evalScope);
                    if (chosen is not null)
                    {
                        for (var i = 0; i < chosen.Body.Count; i++)
                        {
                            MaterializeTemplateNode(
                                ctx,
                                parent,
                                doc,
                                chosen.Body[i],
                                scopeId,
                                evalScope,
                                tokenResolver,
                                importedComponents,
                                importedSvgs,
                                projectedDefaultSlot,
                                projectedNamedSlots,
                                ancestry,
                                depth);
                        }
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
                    evalScope,
                    tokenResolver,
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
        PreviewExpressionEvaluator.EvalScope evalScope,
        PreviewTokenResolver tokenResolver,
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
                evalScope,
                tokenResolver,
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
        PreviewExpressionEvaluator.EvalScope evalScope,
        PreviewTokenResolver tokenResolver,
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
                    evalScope,
                    tokenResolver,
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
                TryResolveLocalComponentFile(ctx, doc, el.Tag, importedComponents, out var childPath) &&
                !ancestry.Contains(childPath) &&
                ctx.Resolver.TryGetFileText(childPath, out var childSource))
            {
                var childDoc = WowUiParser.Parse(childPath, childSource, ctx.Resolver);
                var childProps = ExtractPassedProps(el, evalScope);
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

            // Hybrid Live Mounting: mount real compiled library/project components (e.g. AntButton, ArcButton,
            // AdmButton, AntCard, AntIcon) directly inside the Static AST arena when available in the loaded bundle!
            if (depth < MaxComponentExpansionDepth && ctx.Bundle is not null)
            {
                var hybridNode = TryMountHybridCompiledComponent(
                    ctx,
                    parent,
                    doc,
                    el,
                    scopeId,
                    evalScope,
                    tokenResolver,
                    importedComponents,
                    importedSvgs,
                    ancestry,
                    depth);
                if (!hybridNode.IsNone)
                {
                    return hybridNode;
                }
            }

            // Pure zero-build fallback when no compiled assembly exists: render a semantic visual approximation
            return MaterializeExternalComponentFallback(
                ctx,
                parent,
                doc,
                el,
                scopeId,
                evalScope,
                tokenResolver,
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

        ApplyElementAttributes(ctx, node, el, evalScope, tokenResolver);

        // Determine if element has inline direct text or child nodes
        if (el.ChildNodes.Count == 0 && !string.IsNullOrEmpty(el.TextContent))
        {
            ctx.Arena.SetText(node, ResolveInlineText(el.TextContent, evalScope));
        }
        else if (IsPureTextContent(el))
        {
            ctx.Arena.SetText(node, ComposePureText(el.ChildNodes, evalScope));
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
                    evalScope,
                    tokenResolver,
                    importedComponents,
                    importedSvgs,
                    projectedDefaultSlot,
                    projectedNamedSlots,
                    ancestry,
                    depth);
            }
        }

        var themeForDefaults = ctx.Theme;
        ApplyIntrinsicDefaults(ctx.Arena, node, tag, doc.CssRules.Count > 0, in themeForDefaults);
        return node;
    }

    private static NodeId TryMountHybridCompiledComponent(
        ExpansionContext ctx,
        NodeId parent,
        WowUiDocument doc,
        WowTemplateElement el,
        ushort scopeId,
        PreviewExpressionEvaluator.EvalScope evalScope,
        PreviewTokenResolver tokenResolver,
        Dictionary<string, string> importedComponents,
        Dictionary<string, string> importedSvgs,
        HashSet<string> ancestry,
        int depth)
    {
        var compType = PreviewAssemblyLoader.ResolveTypeByName(ctx.Bundle!, el.Tag, doc.Namespace, doc.Usings);
        if (compType is null || compType.IsAbstract || !typeof(WowComponent).IsAssignableFrom(compType))
        {
            return NodeId.None;
        }

        var instance = PreviewAssemblyLoader.TryConstructDesignTimeComponent(compType, out _);
        if (instance is null)
        {
            return NodeId.None;
        }

        try
        {
            var passedProps = ExtractPassedProps(el, evalScope);
            ExtractSlotProjections(el, out var defaultSlotNodes, out var namedSlotNodes);

            // Wire default & named slot projections from the template AST directly into the real component
            if (defaultSlotNodes.Count > 0)
            {
                var capturedNodes = defaultSlotNodes;
                var capturedScope = evalScope;
                instance.DefaultSlot = (ref ComponentMountContext slotCtx, NodeId slotParent, NodeId _, ref DisposableBag _) =>
                {
                    for (var i = 0; i < capturedNodes.Count; i++)
                    {
                        MaterializeTemplateNode(
                            ctx,
                            slotParent,
                            doc,
                            capturedNodes[i],
                            scopeId,
                            capturedScope,
                            tokenResolver,
                            importedComponents,
                            importedSvgs,
                            projectedDefaultSlot: null,
                            projectedNamedSlots: null,
                            ancestry,
                            depth + 1);
                    }
                };
            }

            if (namedSlotNodes.Count > 0)
            {
                foreach (var kv in namedSlotNodes)
                {
                    var capturedList = kv.Value;
                    var capturedScope = evalScope;
                    instance.SetSlot(kv.Key, (ref ComponentMountContext slotCtx, NodeId slotParent, NodeId _, ref DisposableBag _) =>
                    {
                        for (var i = 0; i < capturedList.Count; i++)
                        {
                            MaterializeTemplateNode(
                                ctx,
                                slotParent,
                                doc,
                                capturedList[i],
                                scopeId,
                                capturedScope,
                                tokenResolver,
                                importedComponents,
                                importedSvgs,
                                projectedDefaultSlot: null,
                                projectedNamedSlots: null,
                                ancestry,
                                depth + 1);
                        }
                    });
                }
            }

            PreviewAssemblyLoader.HydrateDesignTimeProperties(
                instance,
                applySampleContent: defaultSlotNodes.Count == 0 && !passedProps.ContainsKey("Text") && !passedProps.ContainsKey("Label"),
                propertyOverrides: passedProps);

            var mountedRoot = instance.Mount(ctx.Arena, parent);
            if (mountedRoot.IsNone || !ctx.Arena.IsAlive(mountedRoot))
            {
                try { instance.Dispose(); } catch { }
                return NodeId.None;
            }

            ctx.MountedHybridComponents.Add(instance);
            var span = !el.TagSpan.IsEmpty ? el.TagSpan : el.Span;
            ctx.SourceMapper.RegisterDirectNode(mountedRoot, doc.FilePath, span, $"<{el.Tag}>");
            ctx.NodeCount++;
            return mountedRoot;
        }
        catch
        {
            try { instance.Unmount(ctx.Arena); } catch { }
            try { instance.Dispose(); } catch { }
            return NodeId.None;
        }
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

        StyleResolver.SetInlineStyle(ctx.Arena, node, new StyleDeclaration
        {
            Width = size,
            Height = size,
            Color = ctx.Theme.Alias.ColorPrimary
        });
        return node;
    }

    private static NodeId MaterializeExternalComponentFallback(
        ExpansionContext ctx,
        NodeId parent,
        WowUiDocument doc,
        WowTemplateElement el,
        ushort scopeId,
        PreviewExpressionEvaluator.EvalScope evalScope,
        PreviewTokenResolver tokenResolver,
        Dictionary<string, string> importedComponents,
        Dictionary<string, string> importedSvgs,
        HashSet<string> ancestry,
        int depth)
    {
        var span = !el.TagSpan.IsEmpty ? el.TagSpan : el.Span;
        var theme = ctx.Theme;
        var props = ExtractPassedProps(el, evalScope);
        var tagLower = el.Tag.ToLowerInvariant();

        // Semantic button approximation when no compiled library DLL is available
        if (tagLower.Contains("button", StringComparison.Ordinal) || tagLower.EndsWith("btn", StringComparison.Ordinal))
        {
            var btnNode = CreateTrackedNode(ctx, parent, ElementTag.Button, scopeId, doc.FilePath, span, $"<{el.Tag}>");
            var variantStr = (props.TryGetValue("Type", out var tv) ? PreviewExpressionEvaluator.FormatValue(tv) : null)
                ?? (props.TryGetValue("Variant", out var vv) ? PreviewExpressionEvaluator.FormatValue(vv) : null)
                ?? string.Empty;
            var isPrimary = variantStr.Contains("Primary", StringComparison.OrdinalIgnoreCase);
            var isDanger = (props.TryGetValue("Danger", out var dv) && string.Equals(PreviewExpressionEvaluator.FormatValue(dv), "true", StringComparison.OrdinalIgnoreCase))
                || variantStr.Contains("Danger", StringComparison.OrdinalIgnoreCase);
            var isGhostOrText = variantStr.Contains("Text", StringComparison.OrdinalIgnoreCase)
                || variantStr.Contains("Ghost", StringComparison.OrdinalIgnoreCase)
                || variantStr.Contains("Link", StringComparison.OrdinalIgnoreCase);

            var bg = isDanger && isPrimary ? theme.Alias.ColorError
                : isPrimary ? theme.Alias.ColorPrimary
                : isGhostOrText ? new ColorRgba(0, 0, 0, 0)
                : theme.Alias.ColorBgContainer;
            var fg = (isPrimary || (isDanger && isPrimary)) ? theme.Alias.ColorWhite
                : isDanger ? theme.Alias.ColorError
                : variantStr.Contains("Link", StringComparison.OrdinalIgnoreCase) ? theme.Alias.ColorLink
                : theme.Alias.ColorText;
            var border = isGhostOrText ? new ColorRgba(0, 0, 0, 0)
                : isDanger ? theme.Alias.ColorError
                : isPrimary ? theme.Alias.ColorPrimary
                : theme.Alias.ColorBorder;

            StyleResolver.SetInlineStyle(ctx.Arena, btnNode, new StyleDeclaration
            {
                IsFlexRow = true,
                AlignItems = 2,
                JustifyContent = 1,
                Height = theme.Alias.ControlHeight,
                Padding = EdgeInsets.Symmetric(0f, 15f),
                Gap = 6f,
                Background = bg,
                Color = fg,
                Border = isGhostOrText ? EdgeInsets.Zero : EdgeInsets.All(1f),
                BorderColor = border,
                BorderRadius = theme.Alias.BorderRadius,
                FontSize = theme.Alias.FontSize
            });

            if (el.ChildNodes.Count > 0)
            {
                for (var i = 0; i < el.ChildNodes.Count; i++)
                {
                    MaterializeTemplateNode(ctx, btnNode, doc, el.ChildNodes[i], scopeId, evalScope, tokenResolver, importedComponents, importedSvgs, null, null, ancestry, depth + 1);
                }
            }
            else
            {
                var labelText = ExtractPrimaryText(el, props, evalScope) ?? el.Tag;
                var lbl = CreateTrackedNode(ctx, btnNode, ElementTag.Text, scopeId, doc.FilePath, span, $"<{el.Tag}>");
                ctx.Arena.SetText(lbl, labelText);
                StyleResolver.SetInlineStyle(ctx.Arena, lbl, new StyleDeclaration
                {
                    Color = fg,
                    FontSize = theme.Alias.FontSize
                });
            }
            return btnNode;
        }

        // Semantic icon approximation
        if (tagLower.Contains("icon"))
        {
            var iconNode = CreateTrackedNode(ctx, parent, ElementTag.Div, scopeId, doc.FilePath, span, $"<{el.Tag} />");
            var size = 16f;
            if (props.TryGetValue("Size", out var sv) && float.TryParse(PreviewExpressionEvaluator.FormatValue(sv), NumberStyles.Float, CultureInfo.InvariantCulture, out var parsed) && parsed > 0f)
            {
                size = parsed;
            }
            StyleResolver.SetInlineStyle(ctx.Arena, iconNode, new StyleDeclaration
            {
                Width = size,
                Height = size,
                BorderRadius = size * 0.25f,
                Background = theme.Alias.ColorPrimaryBg,
                Border = EdgeInsets.All(1f),
                BorderColor = theme.Alias.ColorPrimaryBorder
            });
            return iconNode;
        }

        // Generic styled card placeholder (using SetInlineStyle so StyleResolver preserves it)
        var node = CreateTrackedNode(ctx, parent, ElementTag.Div, scopeId, doc.FilePath, span, $"<{el.Tag}>");
        ApplyPlaceholderCardStyle(ctx.Arena, node, in theme, isRoot: false);

        var caption = BuildExternalComponentCaption(el, props, evalScope);
        var header = CreateTrackedNode(ctx, node, ElementTag.Text, scopeId, doc.FilePath, span, $"<{el.Tag}>");
        ctx.Arena.SetText(header, caption);
        StyleResolver.SetInlineStyle(ctx.Arena, header, new StyleDeclaration
        {
            FontSize = 12f,
            Color = theme.Alias.ColorPrimary
        });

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
                    evalScope,
                    tokenResolver,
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
        PreviewExpressionEvaluator.EvalScope evalScope,
        PreviewTokenResolver tokenResolver)
    {
        if (el.Attributes.TryGetValue("class", out var cls) && !string.IsNullOrWhiteSpace(cls))
        {
            var tokens = cls.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            for (var i = 0; i < tokens.Length; i++)
            {
                ctx.Arena.ToggleClass(node, CssAtomRegistry.Intern(tokens[i]), true);
            }
        }

        StyleDeclaration? mergedInlineStyle = null;
        var theme = ctx.Theme;

        for (var i = 0; i < el.AttributeNodes.Count; i++)
        {
            var attr = el.AttributeNodes[i];

            if (attr.Kind == WowAttributeKind.ClassBinding && !string.IsNullOrEmpty(attr.BindingTarget))
            {
                if (PreviewExpressionEvaluator.TryEvaluateBool(attr.Value, evalScope, out var active) && active)
                {
                    ctx.Arena.ToggleClass(node, CssAtomRegistry.Intern(attr.BindingTarget!), true);
                }
            }
            else if (attr.Kind == WowAttributeKind.StateBinding && !string.IsNullOrEmpty(attr.BindingTarget))
            {
                if (PreviewExpressionEvaluator.TryEvaluateBool(attr.Value, evalScope, out var active) && active)
                {
                    var flag = MapStateFlag(attr.BindingTarget!);
                    if (flag != ElementStateFlags.None)
                    {
                        ctx.Arena.SetStateFlag(node, flag, true);
                    }
                }
            }
            else if (string.Equals(attr.Name, "id", StringComparison.OrdinalIgnoreCase))
            {
                var idVal = attr.IsExpression
                    ? PreviewExpressionEvaluator.FormatForDisplay(attr.Value, evalScope)
                    : attr.Value;
                StyleResolver.SetElementId(ctx.Arena, node, idVal);
            }
            else if (attr.Name.StartsWith("data-", StringComparison.OrdinalIgnoreCase))
            {
                var dataVal = attr.IsExpression
                    ? PreviewExpressionEvaluator.FormatForDisplay(attr.Value, evalScope)
                    : attr.Value;
                StyleResolver.SetDataAttribute(ctx.Arena, node, attr.Name, dataVal);
            }
            else if (attr.Kind == WowAttributeKind.StyleBinding && !string.IsNullOrEmpty(attr.BindingTarget))
            {
                mergedInlineStyle ??= new StyleDeclaration();
                ApplyInlineStyleProperty(mergedInlineStyle, attr.BindingTarget!, attr.Value, attr.IsExpression, evalScope, in theme, tokenResolver);
            }
            else if (attr.Kind == WowAttributeKind.Bind &&
                     string.Equals(attr.BindingTarget, "value", StringComparison.OrdinalIgnoreCase) &&
                     ctx.Arena.GetTag(node) == ElementTag.Input)
            {
                var boundVal = PreviewExpressionEvaluator.Evaluate(attr.Value, evalScope);
                if (boundVal.IsKnown)
                {
                    var textVal = PreviewExpressionEvaluator.FormatValue(boundVal.Value);
                    if (!string.IsNullOrEmpty(textVal))
                    {
                        ctx.Arena.SetText(node, textVal);
                    }
                }
            }
            else if (string.Equals(attr.Name, "tabindex", StringComparison.OrdinalIgnoreCase))
            {
                var eval = attr.IsExpression
                    ? PreviewExpressionEvaluator.Evaluate(attr.Value, evalScope)
                    : PreviewExpressionEvaluator.EvalResult.Known(attr.Value);
                if (eval.IsKnown && int.TryParse(PreviewExpressionEvaluator.FormatValue(eval.Value), NumberStyles.Integer, CultureInfo.InvariantCulture, out var tabIdx))
                {
                    ctx.Arena.SetTabIndex(node, tabIdx);
                }
            }
        }

        if (mergedInlineStyle is not null)
        {
            StyleResolver.SetInlineStyle(ctx.Arena, node, mergedInlineStyle);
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
            ctx.Arena.SetText(node, ResolveInlineText(placeholder, evalScope));
        }
    }

    private static ElementStateFlags MapStateFlag(string stateName) => stateName.Trim().ToLowerInvariant() switch
    {
        "disabled" => ElementStateFlags.Disabled,
        "loading" => ElementStateFlags.Loading,
        "checked" => ElementStateFlags.Checked,
        "hover" => ElementStateFlags.Hover,
        "active" => ElementStateFlags.Active,
        "focus" => ElementStateFlags.Focus,
        "focus-visible" or "focusvisible" => ElementStateFlags.FocusVisible,
        _ => ElementStateFlags.None
    };

    private static void ApplyInlineStyleProperty(
        StyleDeclaration decl,
        string propertyName,
        string rawValue,
        bool isExpression,
        PreviewExpressionEvaluator.EvalScope evalScope,
        in ResolvedTheme theme,
        PreviewTokenResolver tokenResolver)
    {
        var effectiveValue = rawValue;
        if (isExpression)
        {
            var eval = PreviewExpressionEvaluator.Evaluate(rawValue, evalScope);
            if (eval.IsKnown)
            {
                effectiveValue = PreviewExpressionEvaluator.FormatValue(eval.Value);
            }
        }

        var alias = theme.Alias;
        var prop = propertyName.Trim().ToLowerInvariant();
        switch (prop)
        {
            case "background":
            case "background-color":
            case "backgroundcolor":
                if (HotReloadStyleEvaluator.TryEvaluateColor(effectiveValue, in alias, tokenResolver, out var bg))
                    decl.Background = bg;
                break;
            case "color":
                if (HotReloadStyleEvaluator.TryEvaluateColor(effectiveValue, in alias, tokenResolver, out var fg))
                    decl.Color = fg;
                break;
            case "border-color":
            case "bordercolor":
                if (HotReloadStyleEvaluator.TryEvaluateColor(effectiveValue, in alias, tokenResolver, out var bc))
                    decl.BorderColor = bc;
                break;
            case "width":
                if (HotReloadStyleEvaluator.TryEvaluateFloat(effectiveValue, in alias, tokenResolver, out var w))
                    decl.Width = w;
                break;
            case "height":
                if (HotReloadStyleEvaluator.TryEvaluateFloat(effectiveValue, in alias, tokenResolver, out var h))
                    decl.Height = h;
                break;
            case "padding":
                if (HotReloadStyleEvaluator.TryEvaluateFloat(effectiveValue, in alias, tokenResolver, out var p))
                    decl.Padding = EdgeInsets.All(p);
                break;
            case "margin":
                if (HotReloadStyleEvaluator.TryEvaluateFloat(effectiveValue, in alias, tokenResolver, out var m))
                    decl.Margin = EdgeInsets.All(m);
                break;
            case "gap":
                if (HotReloadStyleEvaluator.TryEvaluateFloat(effectiveValue, in alias, tokenResolver, out var g))
                    decl.Gap = g;
                break;
            case "border-radius":
            case "borderradius":
                if (HotReloadStyleEvaluator.TryEvaluateFloat(effectiveValue, in alias, tokenResolver, out var r))
                    decl.BorderRadius = r;
                break;
            case "border-width":
            case "borderwidth":
                if (HotReloadStyleEvaluator.TryEvaluateFloat(effectiveValue, in alias, tokenResolver, out var bw))
                    decl.Border = EdgeInsets.All(bw);
                break;
            case "font-size":
            case "fontsize":
                if (HotReloadStyleEvaluator.TryEvaluateFloat(effectiveValue, in alias, tokenResolver, out var fs))
                    decl.FontSize = fs;
                break;
            case "opacity":
                if (HotReloadStyleEvaluator.TryEvaluateFloat(effectiveValue, in alias, tokenResolver, out var op))
                    decl.Opacity = op;
                break;
            case "flex-grow":
            case "flexgrow":
                if (HotReloadStyleEvaluator.TryEvaluateFloat(effectiveValue, in alias, tokenResolver, out var grow))
                    decl.FlexGrow = grow;
                break;
            case "box-shadow":
            case "boxshadow":
                if (HotReloadStyleEvaluator.TryEvaluateBoxShadow(effectiveValue, in alias, tokenResolver, out var bs))
                    decl.BoxShadow = bs;
                break;
        }
    }

    private static void ApplyIntrinsicDefaults(
        NodeArena arena,
        NodeId node,
        ElementTag tag,
        bool documentHasStyles,
        in ResolvedTheme theme)
    {
        if (tag == ElementTag.Input && StyleResolver.GetInlineStyle(arena, node) is null && !documentHasStyles)
        {
            StyleResolver.SetInlineStyle(arena, node, new StyleDeclaration
            {
                Height = 32f,
                Padding = EdgeInsets.Symmetric(4f, 10f),
                Background = theme.Alias.ColorBgContainer,
                Border = EdgeInsets.All(1f),
                BorderColor = theme.Alias.ColorBorder,
                BorderRadius = theme.Alias.BorderRadius,
                Color = theme.Alias.ColorText
            });
        }
        else if (tag == ElementTag.Button && !documentHasStyles && StyleResolver.GetInlineStyle(arena, node) is null)
        {
            // Give completely unstyled <button> tags clean intrinsic button chrome while the user starts designing
            StyleResolver.SetInlineStyle(arena, node, new StyleDeclaration
            {
                IsFlexRow = true,
                AlignItems = 2,
                JustifyContent = 1,
                Height = theme.Alias.ControlHeight,
                Padding = EdgeInsets.Symmetric(0f, 15f),
                Background = theme.Alias.ColorBgContainer,
                Border = EdgeInsets.All(1f),
                BorderColor = theme.Alias.ColorBorder,
                BorderRadius = theme.Alias.BorderRadius,
                Color = theme.Alias.ColorText,
                FontSize = theme.Alias.FontSize
            });
        }
    }

    private static void ApplyPlaceholderCardStyle(NodeArena arena, NodeId node, in ResolvedTheme theme, bool isRoot)
    {
        StyleResolver.SetInlineStyle(arena, node, new StyleDeclaration
        {
            IsFlexRow = false,
            Gap = 6f,
            Padding = isRoot ? new EdgeInsets(16f, 16f, 16f, 16f) : new EdgeInsets(8f, 10f, 8f, 10f),
            Border = EdgeInsets.All(1f),
            FlexGrow = isRoot ? 1f : Optional<float>.None,
            Background = theme.Alias.ColorBgContainer,
            BorderColor = theme.Alias.ColorBorder,
            BorderRadius = theme.Alias.BorderRadius
        });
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

    private static string ResolveInlineText(string text, PreviewExpressionEvaluator.EvalScope evalScope)
    {
        var trimmed = text.Trim();
        if (trimmed.Length >= 2 && trimmed[0] == '{' && trimmed[^1] == '}')
        {
            return PreviewExpressionEvaluator.FormatForDisplay(trimmed[1..^1], evalScope);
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

    private static string ComposePureText(List<WowTemplateNode> nodes, PreviewExpressionEvaluator.EvalScope evalScope)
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
                sb.Append(PreviewExpressionEvaluator.FormatForDisplay(interp.Expression, evalScope));
            }
        }
        return sb.ToString();
    }

    private static WowIfBranch? SelectPreviewBranch(WowIfNode ifNode, PreviewExpressionEvaluator.EvalScope evalScope)
    {
        if (ifNode.Branches.Count == 0) return null;

        WowIfBranch? firstUnknownNonTransient = null;
        WowIfBranch? firstUnknownAny = null;
        WowIfBranch? elseBranch = null;
        var allNonElseDefinitivelyFalse = true;

        for (var i = 0; i < ifNode.Branches.Count; i++)
        {
            var br = ifNode.Branches[i];
            if (br.IsElse)
            {
                elseBranch = br;
                continue;
            }

            var cond = (br.Condition ?? string.Empty).Trim();
            if (PreviewExpressionEvaluator.TryEvaluateBool(cond, evalScope, out var result))
            {
                if (result)
                {
                    return br;
                }
                continue;
            }

            allNonElseDefinitivelyFalse = false;
            firstUnknownAny ??= br;
            if (firstUnknownNonTransient is null &&
                !cond.Contains("Loading", StringComparison.OrdinalIgnoreCase) &&
                !cond.Contains("Error", StringComparison.OrdinalIgnoreCase))
            {
                firstUnknownNonTransient = br;
            }
        }

        if (allNonElseDefinitivelyFalse)
        {
            // Every @if/@else if condition evaluated definitively false: render @else if present, else nothing.
            return elseBranch;
        }

        return firstUnknownNonTransient ?? elseBranch ?? firstUnknownAny;
    }

    private static WowSwitchCase? SelectSwitchCase(WowSwitchNode switchNode, PreviewExpressionEvaluator.EvalScope evalScope)
    {
        if (switchNode.Cases.Count == 0) return null;

        var target = PreviewExpressionEvaluator.Evaluate(switchNode.Expression, evalScope);
        WowSwitchCase? defaultCase = null;

        for (var i = 0; i < switchNode.Cases.Count; i++)
        {
            var c = switchNode.Cases[i];
            if (c.IsDefault)
            {
                defaultCase = c;
                continue;
            }

            if (target.IsKnown && !string.IsNullOrWhiteSpace(c.CaseExpression))
            {
                var caseVal = PreviewExpressionEvaluator.Evaluate(c.CaseExpression!, evalScope);
                if (caseVal.IsKnown &&
                    string.Equals(
                        PreviewExpressionEvaluator.FormatValue(target.Value),
                        PreviewExpressionEvaluator.FormatValue(caseVal.Value),
                        StringComparison.OrdinalIgnoreCase))
                {
                    return c;
                }
            }
        }

        return defaultCase ?? switchNode.Cases[0];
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
        ExpansionContext ctx,
        WowUiDocument doc,
        string tag,
        Dictionary<string, string> importedComponents,
        out string resolvedPath)
    {
        if (importedComponents.TryGetValue(tag, out resolvedPath!))
        {
            return true;
        }

        var simple = tag.Contains('.') ? tag[(tag.LastIndexOf('.') + 1)..] : tag;

        // 1. Sibling <SimpleName>.wowui in the same directory
        var res = ctx.Resolver.ResolvePath(doc.FilePath, $"./{simple}.wowui");
        if (res.Status == WowPathResolutionStatus.Ok && !string.IsNullOrEmpty(res.NormalizedPath))
        {
            resolvedPath = res.NormalizedPath;
            return true;
        }

        // 2. Project-wide .wowui component discovery (supports @using MyApp.Components + <MyButton /> without @import)
        if (ctx.ProjectWowUiIndex is null)
        {
            ctx.ProjectWowUiIndex = BuildProjectWowUiIndex(ctx.Resolver.ProjectRoot);
        }

        if (ctx.ProjectWowUiIndex.TryGetValue(simple, out var indexedPath))
        {
            resolvedPath = indexedPath;
            return true;
        }

        resolvedPath = string.Empty;
        return false;
    }

    private static Dictionary<string, string> BuildProjectWowUiIndex(string? projectRoot)
    {
        var map = new Dictionary<string, string>(StringComparer.Ordinal);
        if (string.IsNullOrWhiteSpace(projectRoot) || !Directory.Exists(projectRoot))
        {
            return map;
        }

        try
        {
            foreach (var file in Directory.GetFiles(projectRoot, "*.wowui", SearchOption.AllDirectories))
            {
                if (file.Contains("\\bin\\", StringComparison.OrdinalIgnoreCase) ||
                    file.Contains("\\obj\\", StringComparison.OrdinalIgnoreCase) ||
                    file.Contains("/bin/", StringComparison.OrdinalIgnoreCase) ||
                    file.Contains("/obj/", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                var stem = Path.GetFileNameWithoutExtension(file);
                if (!string.IsNullOrEmpty(stem) && !map.ContainsKey(stem))
                {
                    map[stem] = OverlayExternalFileResolver.NormalizeKey(file);
                }
            }
        }
        catch
        {
            // Ignore directory enumeration errors.
        }

        return map;
    }

    private static Dictionary<string, object?> ExtractPassedProps(
        WowTemplateElement el,
        PreviewExpressionEvaluator.EvalScope parentScope)
    {
        var result = new Dictionary<string, object?>(StringComparer.Ordinal);
        for (var i = 0; i < el.AttributeNodes.Count; i++)
        {
            var attr = el.AttributeNodes[i];
            if (attr.Kind is WowAttributeKind.Event or WowAttributeKind.Ref or WowAttributeKind.SlotTarget)
            {
                continue;
            }

            if (attr.IsBooleanShorthand)
            {
                result[attr.Name] = true;
            }
            else if (attr.IsExpression)
            {
                var eval = PreviewExpressionEvaluator.Evaluate(attr.Value, parentScope);
                result[attr.Name] = eval.IsKnown ? eval.Value : attr.Value;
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

    private static string? ExtractPrimaryText(
        WowTemplateElement el,
        Dictionary<string, object?> props,
        PreviewExpressionEvaluator.EvalScope evalScope)
    {
        string[] candidateProps = ["Text", "Title", "Label", "Placeholder", "Header", "Content", "Name"];
        for (var i = 0; i < candidateProps.Length; i++)
        {
            if (props.TryGetValue(candidateProps[i], out var v))
            {
                var s = PreviewExpressionEvaluator.FormatValue(v);
                if (!string.IsNullOrWhiteSpace(s)) return s;
            }
        }

        if (!string.IsNullOrWhiteSpace(el.TextContent))
        {
            return ResolveInlineText(el.TextContent, evalScope);
        }

        return null;
    }

    private static string BuildExternalComponentCaption(
        WowTemplateElement el,
        Dictionary<string, object?> props,
        PreviewExpressionEvaluator.EvalScope evalScope)
    {
        var primary = ExtractPrimaryText(el, props, evalScope);
        return string.IsNullOrWhiteSpace(primary)
            ? $"<{el.Tag} />"
            : $"<{el.Tag}> {primary}";
    }
}
