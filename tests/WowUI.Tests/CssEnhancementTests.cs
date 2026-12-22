using WowUI.Compiler.Core;
using WowUI.Core;
using WowUI.DevTools;
using WowUI.DevTools.Protocol;
using WowUI.HotReload;
using WowUI.LanguageServer;
using WowUI.Layout;
using WowUI.Reactive;
using WowUI.Rendering.Abstractions;
using WowUI.Rendering.Web;
using WowUI.Style;
using Xunit;

namespace WowUI.Tests;

public sealed class CssEnhancementTests
{
    [Fact]
    public void Css01_DisplayNone_AcceptedByCompilerAndFixesOverflowCacheAndBaseline()
    {
        const string source = """
            @namespace Demo.Css01
            <template>
              <div class="host">
                <div class="hidden-box"><text>Secret</text></div>
                <div class="visible-box"><text>Shown</text></div>
              </div>
            </template>
            <style scoped>
            .host { display: flex; flex-direction: row; width: 300px; height: 100px; }
            .hidden-box { display: none; width: 999px; height: 999px; }
            .visible-box { width: 80px; height: 40px; }
            </style>
            """;

        var doc = WowUiParser.Parse("DisplayNone.wowui", source);
        Assert.Empty(doc.Diagnostics);

        var generated = WowUiCodeEmitter.EmitComponentCode(doc);
        Assert.Contains("LayoutDisplayMode.None", generated, StringComparison.Ordinal);

        // Runtime verification: overflow bounds and RelayoutBoundary cache invalidation honor Display.None
        var arena = new NodeArena();
        var root = arena.CreateNode(ElementTag.Root, "Root");
        var scroller = arena.CreateNode(ElementTag.Div, "Scroller");
        var tallChild = arena.CreateNode(ElementTag.Div, "TallChild");
        var smallChild = arena.CreateNode(ElementTag.Div, "SmallChild");
        arena.AppendChild(root, scroller);
        arena.AppendChild(scroller, tallChild);
        arena.AppendChild(scroller, smallChild);

        ref var rootSpec = ref arena.GetLayoutSpec(root);
        rootSpec.HasExplicitWidth = true; rootSpec.Width = 200f;
        rootSpec.HasExplicitHeight = true; rootSpec.Height = 100f;

        ref var scrSpec = ref arena.GetLayoutSpec(scroller);
        scrSpec.HasExplicitWidth = true; scrSpec.Width = 200f;
        scrSpec.HasExplicitHeight = true; scrSpec.Height = 100f;
        arena.SetBoundaries(scroller, NodeBoundaryFlags.RelayoutBoundary);

        ref var tallSpec = ref arena.GetLayoutSpec(tallChild);
        tallSpec.HasExplicitWidth = true; tallSpec.Width = 100f;
        tallSpec.HasExplicitHeight = true; tallSpec.Height = 500f;
        arena.SetBoundaries(tallChild, NodeBoundaryFlags.RelayoutBoundary);

        ref var smallSpec = ref arena.GetLayoutSpec(smallChild);
        smallSpec.HasExplicitWidth = true; smallSpec.Width = 100f;
        smallSpec.HasExplicitHeight = true; smallSpec.Height = 40f;

        var extScroller = new ExtendedLayoutStyle();
        extScroller.SetOverflow(OverflowMode.Scroll);
        LayoutStyleTable.SetStyle(arena, scroller, in extScroller);

        var layout = new FlexLayoutEngine();
        layout.ComputeLayout(arena, root, 200f, 100f);
        Assert.True(LayoutStyleTable.GetScrollState(arena, scroller).MaxScrollY >= 400f);

        // Hide tallChild via display: none (even though it is a RelayoutBoundary) -> scroll bounds must shrink immediately
        var hiddenExt = new ExtendedLayoutStyle { Display = LayoutDisplayMode.None };
        LayoutStyleTable.SetStyle(arena, tallChild, in hiddenExt);
        arena.MarkDirty(tallChild, DirtyFlags.Layout);
        arena.MarkDirty(scroller, DirtyFlags.Layout);
        layout.ComputeLayout(arena, root, 200f, 100f);

        Assert.Equal(0f, arena.GetBoxModel(tallChild).BorderBox.Height);
        Assert.Equal(0f, LayoutStyleTable.GetScrollState(arena, scroller).MaxScrollY);
    }

    [Fact]
    public void Css01_PaddingAndMarginIndividualSides_CascadeAndAutoMarginWorkEndToEnd()
    {
        const string source = """
            @namespace Demo.Css01
            <template><div class="box"><div class="inner" /></div></template>
            <style scoped>
            .box {
              padding: 10px;
              padding-left: 24px;
              margin-top: 8px;
              margin-right: 12px;
            }
            .inner {
              margin-left: auto;
              margin-right: auto;
              width: 100px;
              height: 40px;
            }
            </style>
            """;

        var doc = WowUiParser.Parse("SpacingSides.wowui", source);
        Assert.Empty(doc.Diagnostics);

        var code = WowUiCodeEmitter.EmitComponentCode(doc);
        Assert.Contains(".Padding(10f).PaddingLeft(24f)", code, StringComparison.Ordinal);
        Assert.Contains(".MarginTop(8f).MarginRight(12f)", code, StringComparison.Ordinal);
        Assert.Contains("AutoMarginEdges.Left", code, StringComparison.Ordinal);
        Assert.Contains("AutoMarginEdges.Right", code, StringComparison.Ordinal);

        // Runtime cascade verification in StyleResolver: shorthand then longhand, and longhand overridden by later shorthand
        var arena = new NodeArena();
        var root = arena.CreateNode(ElementTag.Root, "Root");
        var n1 = arena.CreateNode(ElementTag.Div, "N1");
        var n2 = arena.CreateNode(ElementTag.Div, "N2");
        arena.AppendChild(root, n1);
        arena.AppendChild(root, n2);

        var cBase = CssAtomRegistry.Intern("base");
        var cOverride = CssAtomRegistry.Intern("override");
        var cReset = CssAtomRegistry.Intern("reset");
        arena.ToggleClass(n1, cBase, true);
        arena.ToggleClass(n1, cOverride, true);
        arena.ToggleClass(n2, cOverride, true);
        arena.ToggleClass(n2, cReset, true);

        var sb = new StyleSheetBuilder(0);
        sb.Rule(cBase).Padding(10f).Margin(4f);
        sb.Rule(cOverride).PaddingLeft(28f).MarginBottom(20f);
        sb.Rule(cReset).Padding(6f).Margin(2f);
        var sheet = sb.Build();

        StyleResolver.ApplyStyleTree(arena, root, sheet);

        var p1 = arena.GetLayoutSpec(n1).Padding;
        Assert.Equal(new EdgeInsets(10f, 10f, 10f, 28f), p1);
        var m1 = arena.GetLayoutSpec(n1).Margin;
        Assert.Equal(new EdgeInsets(4f, 4f, 20f, 4f), m1);

        // Later shorthand rule resets earlier per-side override
        Assert.Equal(EdgeInsets.All(6f), arena.GetLayoutSpec(n2).Padding);
        Assert.Equal(EdgeInsets.All(2f), arena.GetLayoutSpec(n2).Margin);
    }

    [Fact]
    public void Css01_FlexAndFlexFlowShorthands_ValidateEmitAndEvaluate()
    {
        const string source = """
            @namespace Demo.Css01
            <template><div class="wrap"><div class="a" /><div class="b" /><div class="c" /></div></template>
            <style scoped>
            .wrap { display: flex; flex-flow: row-reverse wrap; }
            .a { flex: 1; }
            .b { flex: none; }
            .c { flex: 2 0 120px; }
            </style>
            """;

        var doc = WowUiParser.Parse("FlexShorthand.wowui", source);
        Assert.Empty(doc.Diagnostics);

        var code = WowUiCodeEmitter.EmitComponentCode(doc);
        Assert.Contains("FlexDirection.RowReverse", code, StringComparison.Ordinal);
        Assert.Contains("FlexWrap.Wrap", code, StringComparison.Ordinal);
        Assert.Contains(".FlexGrow(1f)", code, StringComparison.Ordinal);
        Assert.Contains("ext.FlexBasis = global::WowUI.Layout.LayoutLength.Px(0f);", code, StringComparison.Ordinal);
        Assert.Contains("ext.FlexShrink = 0f;", code, StringComparison.Ordinal);
        Assert.Contains("ext.FlexBasis = global::WowUI.Layout.LayoutLength.Px(120f);", code, StringComparison.Ordinal);
    }

    [Fact]
    public void Css01_InvalidStaticValuesEmitWow011AndNeverSilentlyFallbackToZero()
    {
        const string source = """
            @namespace Demo.Css01
            <template><div class="bad" /><div class="good" /></template>
            <style scoped>
            .bad {
              width: 50xyz;
              color: not-a-real-color;
              opacity: banana;
              font-weight: heavy-metal;
              line-height: giant;
            }
            .good {
              color: rebeccapurple;
              background: coral;
              border: 2px dashed currentColor;
              line-height: normal;
            }
            </style>
            """;

        var doc = WowUiParser.Parse("InvalidValues.wowui", source);
        var wow011 = doc.Diagnostics.Where(d => d.Code == "WOW011").ToList();
        Assert.Equal(5, wow011.Count);
        Assert.Contains(wow011, d => d.Message.Contains("width", StringComparison.Ordinal));
        Assert.Contains(wow011, d => d.Message.Contains("color", StringComparison.Ordinal));
        Assert.Contains(wow011, d => d.Message.Contains("opacity", StringComparison.Ordinal));
        Assert.Contains(wow011, d => d.Message.Contains("font-weight", StringComparison.Ordinal));
        Assert.Contains(wow011, d => d.Message.Contains("line-height", StringComparison.Ordinal));

        var code = WowUiCodeEmitter.EmitComponentCode(doc);
        Assert.DoesNotContain(".Width(0f)", code, StringComparison.Ordinal);
        Assert.DoesNotContain("default(ColorRgba)", code, StringComparison.Ordinal);
        Assert.Contains("new ColorRgba(102, 51, 153, 255)", code, StringComparison.Ordinal); // rebeccapurple
        Assert.Contains("new ColorRgba(255, 127, 80, 255)", code, StringComparison.Ordinal); // coral
        Assert.Contains(".BorderColorCurrentColor()", code, StringComparison.Ordinal);
        Assert.Contains(".BorderStyle(global::WowUI.Style.CssBorderStyle.Dashed)", code, StringComparison.Ordinal);
        Assert.Contains(".LineHeight(0f)", code, StringComparison.Ordinal); // normal
    }

    [Fact]
    public void Css01_DashedDottedDoubleBordersAndCurrentColor_RenderDistinctPixelsInSkia()
    {
        static byte[] RenderBorderSample(CssBorderStyle style)
        {
            var arena = new NodeArena();
            var root = arena.CreateNode(ElementTag.Root, "Root");
            var box = arena.CreateNode(ElementTag.Div, "Box");
            arena.AppendChild(root, box);
            var cls = CssAtomRegistry.Intern("box");
            arena.ToggleClass(box, cls, true);

            var sb = new StyleSheetBuilder(0);
            sb.Rule(cls)
              .Width(100f).Height(60f).Margin(10f)
              .Color(ColorRgba.FromHex("#FF0000"))
              .Background(ColorRgba.FromHex("#FFFFFF"))
              .BorderWidth(3f).BorderColorCurrentColor().BorderStyle(style);
            StyleResolver.ApplyStyleTree(arena, root, sb.Build());

            // Verify currentColor resolved border color from inherited/explicit Color (#FF0000)
            Assert.Equal(ColorRgba.FromHex("#FF0000").Packed, arena.GetVisualStyle(box).BorderColorRgba);

            using var backend = new SkiaWasmRenderBackend();
            var scheduler = new ReactiveScheduler();
            var pipeline = new RenderFramePipeline(arena, scheduler, new FlexLayoutEngine(), backend);
            pipeline.ClearColorRgba = 0xFFFFFFFFu;
            pipeline.TickFrame(root, 120f, 80f, 1f);
            Assert.Equal(style != CssBorderStyle.Solid, StyleResolver.TryGetComputedBorderStyle(arena, box, out var actualStyle, out _));
            Assert.Equal(style, actualStyle);

            return backend.PixelBufferRgba.ToArray();
        }

        var solidPixels = RenderBorderSample(CssBorderStyle.Solid);
        var dashedPixels = RenderBorderSample(CssBorderStyle.Dashed);
        var dottedPixels = RenderBorderSample(CssBorderStyle.Dotted);
        var doublePixels = RenderBorderSample(CssBorderStyle.Double);

        static int CountRedPixels(byte[] rgba)
        {
            var count = 0;
            for (var i = 0; i < rgba.Length; i += 4)
            {
                if (rgba[i] > 200 && rgba[i + 1] < 80 && rgba[i + 2] < 80) count++;
            }
            return count;
        }

        var solidCount = CountRedPixels(solidPixels);
        var dashedCount = CountRedPixels(dashedPixels);
        var dottedCount = CountRedPixels(dottedPixels);
        var doubleCount = CountRedPixels(doublePixels);

        Assert.True(solidCount > 500, $"Solid border should draw continuous red stroke (got {solidCount})");
        Assert.True(dashedCount > 100 && dashedCount < solidCount, $"Dashed border should draw fewer red pixels than solid ({dashedCount} vs {solidCount})");
        Assert.True(dottedCount > 40 && dottedCount < dashedCount, $"Dotted border should draw fewer red pixels than dashed ({dottedCount} vs {dashedCount})");
        Assert.True(doubleCount > 200, $"Double border should draw visible twin red strokes (got {doubleCount})");
    }

    [Fact]
    public void Css01_HotReloadDevToolsAndLsp_UnifiedWithCssPropertyCatalog()
    {
        var theme = ThemeEngine.Resolve(new ThemeConfig());
        const string src = """
            @namespace Demo.Unified
            <template><div class="card"><text class="lbl">Hello</text></div></template>
            <style scoped token="AliasToken">
            .card {
              padding: 12px;
              padding-left: 24px;
              border-top: 2px dashed coral;
              background: linear-gradient(90deg, {token.ColorPrimary}, #722ED1);
              flex: 2;
            }
            .lbl {
              text-align: right;
              white-space: nowrap;
              text-overflow: ellipsis;
              line-height: 150%;
              font-weight: lighter;
            }
            </style>
            """;

        var scope = CssAtomRegistry.Intern("scope:Css01Unified");
        var eval = HotReloadStyleEvaluator.EvaluateStyle("Unified.wowui", src, scope, in theme);
        Assert.True(eval.Succeeded, string.Join("; ", eval.Diagnostics.Select(d => d.Message)));
        Assert.Empty(eval.Diagnostics);

        var arena = new NodeArena();
        var card = arena.CreateNode(ElementTag.Div, "Card");
        var lbl = arena.CreateNode(ElementTag.Text, "Lbl");
        arena.AppendChild(card, lbl);
        arena.ToggleClass(card, CssAtomRegistry.Intern("card"), true);
        arena.ToggleClass(lbl, CssAtomRegistry.Intern("lbl"), true);
        StyleResolver.SetSubtreeScope(arena, card, scope);
        HotReloadStyleApplier.ApplySubtree(arena, card, eval.StyleSheet!);

        Assert.Equal(new EdgeInsets(12f, 12f, 12f, 24f), arena.GetLayoutSpec(card).Padding);
        Assert.Equal(2f, arena.GetLayoutSpec(card).FlexGrow);
        Assert.Equal(2f, arena.GetLayoutSpec(card).Border.Top);
        Assert.True(StyleResolver.TryGetComputedBorderStyle(arena, card, out _, out var sideStyles));
        Assert.Equal(CssBorderStyle.Dashed, sideStyles.ResolveTop(CssBorderStyle.Solid));
        Assert.True(StyleResolver.TryGetComputedBackgroundGradient(arena, card, out var gradCss));
        Assert.Contains("linear-gradient(90deg,", gradCss, StringComparison.Ordinal);

        Assert.True(StyleResolver.TryGetComputedTextStyle(arena, lbl, out var ta, out var ws, out var tov));
        Assert.Equal(CssTextAlign.Right, ta);
        Assert.Equal(CssWhiteSpace.NoWrap, ws);
        Assert.Equal(CssTextOverflow.Ellipsis, tov);
        Assert.Equal(1.5f, StyleResolver.GetComputedStyle(arena, lbl).LineHeight);
        Assert.Equal(300, StyleResolver.GetComputedStyle(arena, lbl).FontWeight);

        // DevToolsAgent live CSS edit parity: per-side padding/border-style/tomato
        using var backend = new SkiaWasmRenderBackend();
        var scheduler = new ReactiveScheduler();
        var pipeline = new RenderFramePipeline(arena, scheduler, new FlexLayoutEngine(), backend);
        var styleCache = new StyleSheetCache();
        var agent = new DevToolsAgent(arena, pipeline, backend, scheduler, styleCache, () => theme);
        agent.AttachOverlay(card);
        var res = agent.ExecuteCommand(new DevToolsCommandDto(
            "applyCssText",
            NodeId: card.RawValue,
            CssText: "border: 2px dotted tomato; padding-left: 18px;"));
        Assert.True(res.Success, res.Message);
        StyleResolver.ResolveNode(arena, card);
        Assert.Equal(18f, arena.GetLayoutSpec(card).Padding.Left);
        Assert.True(StyleResolver.TryGetComputedBorderStyle(arena, card, out var dtStyle, out _));
        Assert.Equal(CssBorderStyle.Dotted, dtStyle);

        // LSP completions include :dragging / :drag-over and new CSS-01 properties
        var lsp = new WowUiLanguageService();
        lsp.UpdateDocument("file:///Css01Lsp.wowui", "<template><div class=\"a\" /></template>\n<style scoped>\n.a: { display: none; }\n</style>");
        var pseudoCompletions = lsp.GetCompletions("file:///Css01Lsp.wowui", new LspPosition(2, 3));
        Assert.Contains(pseudoCompletions, c => c.Label == "dragging");
        Assert.Contains(pseudoCompletions, c => c.Label == "drag-over");
    }

    [Fact]
    public void Css02_TransformOriginAndInverseTransformHitTest_WorkEndToEnd()
    {
        const string source = """
            @namespace Demo.Css02
            <template><button class="tilted">Tap</button></template>
            <style scoped>
            .tilted {
              width: 100px;
              height: 40px;
              transform-origin: top left;
              transform: translateY(-4px) scale(2, 1.5) rotate(90deg) skewX(10deg);
            }
            </style>
            """;

        var doc = WowUiParser.Parse("Transform.wowui", source);
        Assert.Empty(doc.Diagnostics);

        var code = WowUiCodeEmitter.EmitComponentCode(doc);
        Assert.Contains(".TransformOrigin(0f, 0f)", code, StringComparison.Ordinal);
        Assert.Contains(".Translate(0f, -4f).Scale(2f, 1.5f).Rotate(90f).Skew(10f, 0f)", code, StringComparison.Ordinal);

        // Runtime inverse-transform hit-test: 100x40 box at (50, 50) rotated 90deg around top-left (50, 50)
        // Maps local (50, 20) -> world (50 - 20, 50 + 50) = (30, 100), while untransformed (130, 70) is now outside!
        var arena = new NodeArena();
        var root = arena.CreateNode(ElementTag.Root, "Root");
        var btn = arena.CreateNode(ElementTag.Button, "Btn");
        arena.AppendChild(root, btn);
        var cls = CssAtomRegistry.Intern("rot");
        arena.ToggleClass(btn, cls, true);

        var sb = new StyleSheetBuilder(0);
        sb.Rule(cls).Width(100f).Height(40f).Margin(50f).TransformOrigin(0f, 0f).Transform("rotate(90deg)");
        StyleResolver.ApplyStyleTree(arena, root, sb.Build());

        var layout = new FlexLayoutEngine();
        layout.ComputeLayout(arena, root, 300f, 300f);

        Assert.Equal(btn, LayoutStacking.HitTest(arena, root, 30f, 100f));
        Assert.NotEqual(btn, LayoutStacking.HitTest(arena, root, 130f, 70f));
    }

    [Fact]
    public void Css02_KeyframesTransitionAndAnimationLonghands_ParseEmitAndDriveRuntime()
    {
        const string source = """
            @namespace Demo.Css02
            <template><div><div class="spinner" /><button class="btn">Hover</button></div></template>
            <style scoped lang="less">
            @peak: 0.4;
            @keyframes pulse {
              0%, 100% { opacity: 1; transform: scale(1); }
              50% { opacity: @peak; transform: scale(1.2); }
            }
            .spinner {
              width: 40px;
              height: 40px;
              animation: pulse 400ms linear infinite alternate forwards;
            }
            .spinner.paused {
              animation-play-state: paused;
            }
            .btn {
              width: 100px;
              height: 36px;
              opacity: 1;
              transition-property: opacity, transform;
              transition-duration: 200ms;
              transition-timing-function: ease-out;
            }
            .btn:hover {
              opacity: 0.5;
              transform: translateY(-4px);
            }
            </style>
            """;

        var doc = WowUiParser.Parse("Motion.wowui", source);
        Assert.Empty(doc.Diagnostics);
        var kfRule = Assert.Single(doc.Keyframes);
        Assert.Equal("pulse", kfRule.Name);
        Assert.Equal(3, kfRule.Stops.Count);

        var code = WowUiCodeEmitter.EmitComponentCode(doc);
        Assert.Contains("css.Keyframe(new global::WowUI.Style.KeyframeAnimation(\"pulse\"", code, StringComparison.Ordinal);
        Assert.Contains(".Animation(\"pulse 400ms linear infinite alternate forwards\")", code, StringComparison.Ordinal);
        Assert.Contains(".AnimationPlayState(global::WowUI.Style.AnimationPlayState.Paused)", code, StringComparison.Ordinal);
        Assert.Contains(".TransitionProperty((global::WowUI.Style.AnimatableProperty.Opacity | global::WowUI.Style.AnimatableProperty.Transform))", code, StringComparison.Ordinal);

        // Runtime verification via HotReloadStyleEvaluator: @keyframes auto-register when sheet is attached,
        // animation advances opacity & scale, animation-play-state: paused freezes progress, and transition longhands interpolate :hover!
        var theme = ThemeEngine.Resolve(new ThemeConfig());
        var scope = CssAtomRegistry.Intern("scope:Css02Motion");
        var eval = HotReloadStyleEvaluator.EvaluateStyle("Motion.wowui", source, scope, in theme);
        Assert.True(eval.Succeeded, string.Join("; ", eval.Diagnostics.Select(d => d.Message)));
        Assert.Single(eval.StyleSheet!.Keyframes);

        var arena = new NodeArena();
        var root = arena.CreateNode(ElementTag.Root, "Root");
        var spinner = arena.CreateNode(ElementTag.Div, "Spinner");
        var btn = arena.CreateNode(ElementTag.Button, "Btn");
        arena.AppendChild(root, spinner);
        arena.AppendChild(root, btn);
        arena.ToggleClass(spinner, CssAtomRegistry.Intern("spinner"), true);
        arena.ToggleClass(btn, CssAtomRegistry.Intern("btn"), true);
        StyleResolver.SetSubtreeScope(arena, root, scope);

        // Attach stylesheet BEFORE AnimationController to verify deferred auto-registration of sheet keyframes!
        StyleResolver.RegisterScopedStyleSheet(arena, eval.StyleSheet!);
        var controller = new AnimationController();
        StyleResolver.AttachAnimationController(arena, controller);
        Assert.True(controller.Registry.TryGet("pulse", out _));

        StyleResolver.ResolveTree(arena, root);
        Assert.True(controller.HasActiveKeyframeAnimation(spinner, "pulse"));

        // Advance 200ms (50% of 400ms linear) -> opacity ~= 0.4, scale ~= 1.2
        controller.Advance(arena, 200.0);
        Assert.InRange(arena.GetVisualStyle(spinner).Opacity, 0.38f, 0.42f);
        Assert.InRange(StyleResolver.GetCompositorTransform(arena, spinner).ScaleX, 1.18f, 1.22f);

        // Hover button -> triggers 200ms transition on opacity & translateY
        arena.SetStateFlag(btn, ElementStateFlags.Hover, true);
        StyleResolver.ResolveNode(arena, btn);
        Assert.True(controller.HasActiveTransition(btn, AnimatableProperty.Opacity));
        Assert.True(controller.HasActiveTransition(btn, AnimatableProperty.TranslateY));
        controller.Advance(arena, 100.0);
        Assert.InRange(arena.GetVisualStyle(btn).Opacity, 0.51f, 0.99f);
        Assert.InRange(arena.GetVisualStyle(btn).TranslateY, -3.99f, -0.01f);
        controller.Advance(arena, 150.0);
        Assert.Equal(0.5f, arena.GetVisualStyle(btn).Opacity, precision: 2);
        Assert.Equal(-4f, arena.GetVisualStyle(btn).TranslateY, precision: 2);

        // Pause spinner via .paused class -> advancing time must keep opacity frozen
        arena.ToggleClass(spinner, CssAtomRegistry.Intern("paused"), true);
        StyleResolver.ResolveNode(arena, spinner);
        var frozenOpacity = arena.GetVisualStyle(spinner).Opacity;
        controller.Advance(arena, 120.0);
        Assert.Equal(frozenOpacity, arena.GetVisualStyle(spinner).Opacity, precision: 3);
    }

    [Fact]
    public void Css03_BoxSizingAndAspectRatio_LayoutAccurately()
    {
        const string source = """
            @namespace Demo.Css03
            <template><div><div class="cb" /><div class="video" /></div></template>
            <style scoped>
            .cb { box-sizing: content-box; width: 100px; height: 50px; padding: 10px; border: 2px solid #000; }
            .video { width: 320px; aspect-ratio: 16 / 9; }
            </style>
            """;

        var doc = WowUiParser.Parse("BoxAndAspect.wowui", source);
        Assert.Empty(doc.Diagnostics);
        var code = WowUiCodeEmitter.EmitComponentCode(doc);
        Assert.Contains("LayoutBoxSizing.ContentBox", code, StringComparison.Ordinal);
        Assert.Contains("ext.AspectRatio =", code, StringComparison.Ordinal);

        // Runtime layout verification
        var arena = new NodeArena();
        var root = arena.CreateNode(ElementTag.Root, "Root");
        var cbNode = arena.CreateNode(ElementTag.Div, "ContentBox");
        var arNode = arena.CreateNode(ElementTag.Div, "AspectRatio");
        var arHeightDriven = arena.CreateNode(ElementTag.Div, "AspectHeightDriven");
        arena.AppendChild(root, cbNode);
        arena.AppendChild(root, arNode);
        arena.AppendChild(root, arHeightDriven);

        ref var cbSpec = ref arena.GetLayoutSpec(cbNode);
        cbSpec.HasExplicitWidth = true; cbSpec.Width = 100f;
        cbSpec.HasExplicitHeight = true; cbSpec.Height = 50f;
        cbSpec.Padding = EdgeInsets.All(10f);
        cbSpec.Border = EdgeInsets.All(2f);
        var cbExt = new ExtendedLayoutStyle { BoxSizing = LayoutBoxSizing.ContentBox };
        LayoutStyleTable.SetStyle(arena, cbNode, in cbExt);

        ref var arSpec = ref arena.GetLayoutSpec(arNode);
        arSpec.HasExplicitWidth = true; arSpec.Width = 320f;
        var arExt = new ExtendedLayoutStyle { AspectRatio = 16f / 9f };
        LayoutStyleTable.SetStyle(arena, arNode, in arExt);

        ref var arhSpec = ref arena.GetLayoutSpec(arHeightDriven);
        arhSpec.HasExplicitHeight = true; arhSpec.Height = 100f;
        var arhExt = new ExtendedLayoutStyle { AspectRatio = 2f };
        LayoutStyleTable.SetStyle(arena, arHeightDriven, in arhExt);

        var layout = new FlexLayoutEngine();
        layout.ComputeLayout(arena, root, 800f, 600f);

        // ContentBox: 100 + 20 + 4 = 124, 50 + 20 + 4 = 74
        Assert.Equal(124f, arena.GetBoxModel(cbNode).BorderBox.Width, precision: 2);
        Assert.Equal(74f, arena.GetBoxModel(cbNode).BorderBox.Height, precision: 2);

        // AspectRatio 16/9 from width 320 -> height 180
        Assert.Equal(320f, arena.GetBoxModel(arNode).BorderBox.Width, precision: 2);
        Assert.Equal(180f, arena.GetBoxModel(arNode).BorderBox.Height, precision: 2);

        // AspectRatio 2 from height 100 -> width 200
        Assert.Equal(200f, arena.GetBoxModel(arHeightDriven).BorderBox.Width, precision: 2);
        Assert.Equal(100f, arena.GetBoxModel(arHeightDriven).BorderBox.Height, precision: 2);
    }

    [Fact]
    public void Css03_ViewportUnitsClampMinMaxAndMediaBubbling_RespondToViewportAndTheme()
    {
        const string source = """
            @namespace Demo.Css03
            <template><div class="hero" /></template>
            <style scoped lang="less">
            @bp-md: 768px;
            .hero {
              width: clamp(200px, 50vw, 600px);
              height: min(40vh, 300px);
              padding: max(12px, 2vmin);
              background: #FFFFFF;

              @media (max-width: @bp-md) {
                background: #FFE58F;
              }
              @media (width >= 1024px) {
                background: #91CAFF;
              }
              @media (prefers-color-scheme: dark) {
                color: #F0F0F0;
              }
            }
            </style>
            """;

        var doc = WowUiParser.Parse("Responsive.wowui", source);
        Assert.Empty(doc.Diagnostics);
        Assert.Contains(doc.CssRules, r => r.Selector == ".hero" && r.MediaQuery == "(max-width: 768px)");
        Assert.Contains(doc.CssRules, r => r.Selector == ".hero" && r.MediaQuery == "(width >= 1024px)");
        Assert.Contains(doc.CssRules, r => r.Selector == ".hero" && r.MediaQuery == "(prefers-color-scheme: dark)");

        var code = WowUiCodeEmitter.EmitComponentCode(doc);
        Assert.Contains("CssLength.Parse(\"clamp(200px, 50vw, 600px)\")", code, StringComparison.Ordinal);
        Assert.Contains(".Media(\"(max-width: 768px)\")", code, StringComparison.Ordinal);

        // Runtime verification via HotReload + RenderFramePipeline automatic viewport sync!
        var theme = ThemeEngine.Resolve(new ThemeConfig());
        var scope = CssAtomRegistry.Intern("scope:Css03Responsive");
        var eval = HotReloadStyleEvaluator.EvaluateStyle("Responsive.wowui", source, scope, in theme);
        Assert.True(eval.Succeeded, string.Join("; ", eval.Diagnostics.Select(d => d.Message)));

        var arena = new NodeArena();
        var root = arena.CreateNode(ElementTag.Root, "Root");
        var hero = arena.CreateNode(ElementTag.Div, "Hero");
        arena.AppendChild(root, hero);
        arena.ToggleClass(hero, CssAtomRegistry.Intern("hero"), true);
        StyleResolver.SetSubtreeScope(arena, root, scope);
        StyleResolver.RegisterScopedStyleSheet(arena, eval.StyleSheet!);

        using var backend = new SkiaWasmRenderBackend();
        var scheduler = new ReactiveScheduler();
        var pipeline = new RenderFramePipeline(arena, scheduler, new FlexLayoutEngine(), backend);

        // 1. Mobile viewport 500x400: 50vw=250 (clamped [200,600]->250), min(40vh=160, 300)=160, max(12, 2vmin=8)=12, matches (max-width: 768px) -> #FFE58F
        pipeline.TickFrame(root, 500f, 400f, 1f);
        Assert.Equal(250f, arena.GetLayoutSpec(hero).Width, precision: 2);
        Assert.Equal(160f, arena.GetLayoutSpec(hero).Height, precision: 2);
        Assert.Equal(12f, arena.GetLayoutSpec(hero).Padding.Top, precision: 2);
        Assert.Equal(ColorRgba.FromHex("#FFE58F").Packed, arena.GetVisualStyle(hero).BackgroundRgba);

        // 2. Desktop viewport 1400x1000: 50vw=700 (clamped->600), min(40vh=400, 300)=300, max(12, 2vmin=20)=20, matches (width >= 1024px) -> #91CAFF
        pipeline.TickFrame(root, 1400f, 1000f, 1f);
        Assert.Equal(600f, arena.GetLayoutSpec(hero).Width, precision: 2);
        Assert.Equal(300f, arena.GetLayoutSpec(hero).Height, precision: 2);
        Assert.Equal(20f, arena.GetLayoutSpec(hero).Padding.Top, precision: 2);
        Assert.Equal(ColorRgba.FromHex("#91CAFF").Packed, arena.GetVisualStyle(hero).BackgroundRgba);

        // 3. Dark color scheme -> matches (prefers-color-scheme: dark) -> #F0F0F0
        StyleResolver.SetMediaEnvironment(arena, prefersDark: true);
        StyleResolver.ResolveDirtyTree(arena, root);
        Assert.Equal(ColorRgba.FromHex("#F0F0F0").Packed, arena.GetVisualStyle(hero).TextColorRgba);
    }

    [Fact]
    public void Css04_CustomPropertiesAndVarFallbackWithCycleDetection_InheritAndResolve()
    {
        const string source = """
            @namespace Demo.Css04
            <template>
              <div class="theme-root">
                <div class="card"><text class="title">Hello</text></div>
              </div>
            </template>
            <style scoped>
            .theme-root {
              --brand: #1677FF;
              --pad: 16px;
              --cyc-a: var(--cyc-b);
              --cyc-b: var(--cyc-a);
            }
            .card {
              background: var(--brand);
              padding: var(--pad);
              width: var(--missing, 240px);
              height: var(--cyc-a, 80px);
            }
            .title {
              color: var(--brand);
            }
            </style>
            """;

        var doc = WowUiParser.Parse("Vars.wowui", source);
        Assert.Empty(doc.Diagnostics);
        var code = WowUiCodeEmitter.EmitComponentCode(doc);
        Assert.Contains(".CustomProperty(\"--brand\", \"#1677FF\")", code, StringComparison.Ordinal);
        Assert.Contains(".VarProperty(\"background\", \"var(--brand)\")", code, StringComparison.Ordinal);

        var theme = ThemeEngine.Resolve(new ThemeConfig());
        var scope = CssAtomRegistry.Intern("scope:Css04Vars");
        var eval = HotReloadStyleEvaluator.EvaluateStyle("Vars.wowui", source, scope, in theme);
        Assert.True(eval.Succeeded, string.Join("; ", eval.Diagnostics.Select(d => d.Message)));

        var arena = new NodeArena();
        var root = arena.CreateNode(ElementTag.Root, "Root");
        var card = arena.CreateNode(ElementTag.Div, "Card");
        var title = arena.CreateNode(ElementTag.Text, "Title");
        arena.AppendChild(root, card);
        arena.AppendChild(card, title);
        arena.ToggleClass(root, CssAtomRegistry.Intern("theme-root"), true);
        arena.ToggleClass(card, CssAtomRegistry.Intern("card"), true);
        arena.ToggleClass(title, CssAtomRegistry.Intern("title"), true);
        StyleResolver.SetSubtreeScope(arena, root, scope);
        StyleResolver.RegisterScopedStyleSheet(arena, eval.StyleSheet!);
        StyleResolver.ResolveTree(arena, root);

        Assert.Equal(ColorRgba.FromHex("#1677FF").Packed, arena.GetVisualStyle(card).BackgroundRgba);
        Assert.Equal(EdgeInsets.All(16f), arena.GetLayoutSpec(card).Padding);
        Assert.Equal(240f, arena.GetLayoutSpec(card).Width);
        Assert.Equal(80f, arena.GetLayoutSpec(card).Height); // cyclic --cyc-a falls back safely to 80px!
        Assert.Equal(ColorRgba.FromHex("#1677FF").Packed, arena.GetVisualStyle(title).TextColorRgba); // inherited --brand!
    }

    [Fact]
    public void Css04_AdvancedGrid_AreasAutoFitAutoFillAndDensePacking_LayoutCorrectly()
    {
        const string source = """
            @namespace Demo.Css04
            <template><div class="grid"><div class="hdr" /><div class="side" /><div class="main" /></div></template>
            <style scoped>
            .grid {
              display: grid;
              grid-template-columns: repeat(auto-fit, minmax(150px, 1fr));
              grid-template-areas: "header header" "sidebar main";
              grid-auto-flow: row dense;
              place-items: center start;
            }
            .hdr { grid-area: header; }
            .side { grid-area: sidebar; }
            .main { grid-area: main; }
            </style>
            """;

        var doc = WowUiParser.Parse("AdvGrid.wowui", source);
        Assert.Empty(doc.Diagnostics);
        var code = WowUiCodeEmitter.EmitComponentCode(doc);
        Assert.Contains("GridTemplateTracks.Parse(\"repeat(auto-fit, minmax(150px, 1fr))\")", code, StringComparison.Ordinal);
        Assert.Contains("GridAutoFlow.RowDense", code, StringComparison.Ordinal);
        Assert.Contains("ext.GridAreaName = \"header\";", code, StringComparison.Ordinal);

        // 1. Named grid-template-areas layout verification
        var arena = new NodeArena();
        var root = arena.CreateNode(ElementTag.Root, "Root");
        var hdr = arena.CreateNode(ElementTag.Div, "Hdr");
        var side = arena.CreateNode(ElementTag.Div, "Side");
        var main = arena.CreateNode(ElementTag.Div, "Main");
        arena.AppendChild(root, hdr);
        arena.AppendChild(root, side);
        arena.AppendChild(root, main);

        var gridExt = new ExtendedLayoutStyle { Display = LayoutDisplayMode.Grid };
        gridExt.SetGridTemplateColumns("100px 300px");
        gridExt.SetGridTemplateRows("50px 150px");
        gridExt.SetGridTemplateAreas("\"header header\" \"sidebar main\"");
        LayoutStyleTable.SetStyle(arena, root, in gridExt);

        var hdrExt = new ExtendedLayoutStyle { GridAreaName = "header" };
        var sideExt = new ExtendedLayoutStyle { GridAreaName = "sidebar" };
        var mainExt = new ExtendedLayoutStyle { GridAreaName = "main" };
        LayoutStyleTable.SetStyle(arena, hdr, in hdrExt);
        LayoutStyleTable.SetStyle(arena, side, in sideExt);
        LayoutStyleTable.SetStyle(arena, main, in mainExt);

        var layout = new FlexLayoutEngine();
        layout.ComputeLayout(arena, root, 400f, 200f);

        Assert.Equal(new LayoutRect(0f, 0f, 400f, 50f), arena.GetBoxModel(hdr).BorderBox);
        Assert.Equal(new LayoutRect(0f, 50f, 100f, 150f), arena.GetBoxModel(side).BorderBox);
        Assert.Equal(new LayoutRect(100f, 50f, 300f, 150f), arena.GetBoxModel(main).BorderBox);

        // 2. repeat(auto-fit, minmax(150px, 1fr)) on 600px width with only 2 children -> collapses 2 empty tracks so each item gets 300px!
        var arena2 = new NodeArena();
        var root2 = arena2.CreateNode(ElementTag.Root, "Root2");
        var c1 = arena2.CreateNode(ElementTag.Div, "C1");
        var c2 = arena2.CreateNode(ElementTag.Div, "C2");
        arena2.AppendChild(root2, c1);
        arena2.AppendChild(root2, c2);
        var fitExt = new ExtendedLayoutStyle { Display = LayoutDisplayMode.Grid };
        fitExt.SetGridTemplateColumns("repeat(auto-fit, minmax(150px, 1fr))");
        LayoutStyleTable.SetStyle(arena2, root2, in fitExt);
        layout.ComputeLayout(arena2, root2, 600f, 100f);
        Assert.Equal(300f, arena2.GetBoxModel(c1).BorderBox.Width, precision: 1);
        Assert.Equal(300f, arena2.GetBoxModel(c2).BorderBox.Width, precision: 1);

        // 3. grid-auto-flow: row dense -> 1-col item back-fills hole left before 2-col wide item!
        var arena3 = new NodeArena();
        var root3 = arena3.CreateNode(ElementTag.Root, "Root3");
        var a1 = arena3.CreateNode(ElementTag.Div, "A1");
        var wide = arena3.CreateNode(ElementTag.Div, "Wide");
        var filler = arena3.CreateNode(ElementTag.Div, "Filler");
        arena3.AppendChild(root3, a1);
        arena3.AppendChild(root3, wide);
        arena3.AppendChild(root3, filler);
        var denseExt = new ExtendedLayoutStyle { Display = LayoutDisplayMode.Grid, GridAutoFlow = GridAutoFlow.RowDense };
        denseExt.SetGridTemplateColumns("100px 100px");
        denseExt.SetGridTemplateRows("40px 40px");
        LayoutStyleTable.SetStyle(arena3, root3, in denseExt);
        var wideExt = new ExtendedLayoutStyle();
        wideExt.SetGridColumn("span 2");
        LayoutStyleTable.SetStyle(arena3, wide, in wideExt);
        layout.ComputeLayout(arena3, root3, 200f, 80f);
        // A1 at (0,0), Wide wraps to row 1 (0,40), Filler packs densely into (100,0)!
        Assert.Equal(100f, arena3.GetBoxModel(filler).BorderBox.X, precision: 1);
        Assert.Equal(0f, arena3.GetBoxModel(filler).BorderBox.Y, precision: 1);
    }

    [Fact]
    public void Css04_TypographyVisibilityPointerEventsOutlineAndCornerRadii_WorkEndToEnd()
    {
        const string source = """
            @namespace Demo.Css04
            <template>
              <div class="box">
                <text class="styled-txt">hello world</text>
                <div class="ghost" />
                <div class="pass-through" />
              </div>
            </template>
            <style scoped>
            .box {
              border-radius: 12px 4px 12px 4px;
              outline: 2px dashed #1677FF;
              outline-offset: 4px;
              cursor: pointer;
              align-items: baseline;
            }
            .styled-txt {
              font-style: italic;
              text-decoration: underline line-through #FF4D4F;
              text-transform: uppercase;
              letter-spacing: 2px;
              text-shadow: 1px 2px 3px rgba(0, 0, 0, 0.5);
            }
            .ghost { visibility: hidden; width: 40px; height: 40px; background: #FF0000; }
            .pass-through { pointer-events: none; width: 40px; height: 40px; }
            </style>
            """;

        var doc = WowUiParser.Parse("Visuals.wowui", source);
        Assert.Empty(doc.Diagnostics);
        var code = WowUiCodeEmitter.EmitComponentCode(doc);
        Assert.Contains(".BorderRadius(12f, 4f, 12f, 4f)", code, StringComparison.Ordinal);
        Assert.Contains(".OutlineWidth(2f).OutlineStyle(global::WowUI.Style.CssBorderStyle.Dashed)", code, StringComparison.Ordinal);
        Assert.Contains(".Cursor(global::WowUI.Style.CssCursor.Pointer)", code, StringComparison.Ordinal);
        Assert.Contains(".FontStyle(global::WowUI.Style.CssFontStyle.Italic)", code, StringComparison.Ordinal);
        Assert.Contains(".TextTransform(global::WowUI.Style.CssTextTransform.Uppercase)", code, StringComparison.Ordinal);
        Assert.Contains(".Visibility(global::WowUI.Style.CssVisibility.Hidden)", code, StringComparison.Ordinal);
        Assert.Contains(".PointerEvents(global::WowUI.Style.CssPointerEvents.None)", code, StringComparison.Ordinal);

        // Runtime verification: pointer-events: none sets IgnoreHitTest; visibility: hidden preserves box but skips hit-test & paint!
        var theme = ThemeEngine.Resolve(new ThemeConfig());
        var scope = CssAtomRegistry.Intern("scope:Css04Visuals");
        var eval = HotReloadStyleEvaluator.EvaluateStyle("Visuals.wowui", source, scope, in theme);
        Assert.True(eval.Succeeded, string.Join("; ", eval.Diagnostics.Select(d => d.Message)));

        var arena = new NodeArena();
        var box = arena.CreateNode(ElementTag.Div, "Box");
        var ghost = arena.CreateNode(ElementTag.Div, "Ghost");
        var pass = arena.CreateNode(ElementTag.Div, "Pass");
        arena.AppendChild(box, ghost);
        arena.AppendChild(box, pass);
        arena.ToggleClass(box, CssAtomRegistry.Intern("box"), true);
        arena.ToggleClass(ghost, CssAtomRegistry.Intern("ghost"), true);
        arena.ToggleClass(pass, CssAtomRegistry.Intern("pass-through"), true);
        StyleResolver.SetSubtreeScope(arena, box, scope);
        StyleResolver.RegisterScopedStyleSheet(arena, eval.StyleSheet!);
        StyleResolver.ResolveTree(arena, box);

        Assert.Equal(CssCursor.Pointer, StyleResolver.GetComputedCursor(arena, box));
        Assert.True(StyleResolver.IsVisibilityHidden(arena, ghost));
        Assert.True((arena.GetBoundaries(pass) & NodeBoundaryFlags.IgnoreHitTest) != 0);
        Assert.True(StyleResolver.TryGetComputedOutline(arena, box, out var outline));
        Assert.Equal(2f, outline.Width);
        Assert.Equal(4f, outline.Offset);
        Assert.True(StyleResolver.TryGetComputedCornerRadii(arena, box, out var corners));
        Assert.Equal(12f, corners.TopLeft);
        Assert.Equal(4f, corners.TopRight);

        var layout = new FlexLayoutEngine();
        layout.ComputeLayout(arena, box, 200f, 200f);
        // Ghost occupies space (40x40), so pass starts at Y=40, yet hitting (10,10) skips hidden ghost and returns box!
        Assert.Equal(40f, arena.GetBoxModel(ghost).BorderBox.Height);
        Assert.Equal(40f, arena.GetBoxModel(pass).BorderBox.Y);
        Assert.Equal(box, LayoutStacking.HitTest(arena, box, 10f, 10f));
        Assert.Equal(box, LayoutStacking.HitTest(arena, box, 10f, 50f));
    }

    [Fact]
    public void Css05_IdSiblingStructuralFunctionalSelectorsAndImportant_WorkEndToEnd()
    {
        const string source = """
            @namespace Demo.Css05
            <template>
              <div id="hero" class="list">
                <div class="item first" />
                <div class="item second" />
                <div class="item third" />
                <div class="item fourth" />
              </div>
            </template>
            <style scoped>
            .list.list.list { background: #111111; }
            #hero { background: #222222; }
            .list:focus-within { border-color: #1677FF; }
            .item { color: #101010; }
            .item:first-child { color: #FF0000; }
            .item:last-child { color: #00FF00; }
            .item:nth-child(2n) { background: #EEEEEE; }
            .item:nth-last-child(2) { opacity: 0.75; }
            .item:not(.first):not(:last-child) { padding: 8px; }
            :where(#hero, .item) { width: 999px; }
            .item { width: 120px; }
            :is(#hero, .second) { height: 48px; }
            .first + .item { gap: 12px; }
            .first ~ .fourth { border-radius: 6px; }
            .override-low { color: #ABCDEF !important; opacity: 0.5; }
            #hero .override-low.extra { color: #123456; opacity: 0.9; }
            </style>
            """;

        var doc = WowUiParser.Parse("Selectors.wowui", source);
        Assert.Empty(doc.Diagnostics);

        var code = WowUiCodeEmitter.EmitComponentCode(doc);
        Assert.Contains("StyleResolver.SetElementId(", code, StringComparison.Ordinal);
        Assert.Contains("\"hero\"", code, StringComparison.Ordinal);
        Assert.Contains(".Important()", code, StringComparison.Ordinal);
        Assert.Contains("StyleSelector.Parse(\"#hero\")", code, StringComparison.Ordinal);
        Assert.Contains("StyleSelector.Parse(\".first + .item\")", code, StringComparison.Ordinal);
        Assert.Contains("StyleSelector.Parse(\".first ~ .fourth\")", code, StringComparison.Ordinal);

        // Runtime verification via HotReloadStyleEvaluator
        var theme = ThemeEngine.Resolve(new ThemeConfig());
        var scope = CssAtomRegistry.Intern("scope:Css05Selectors");
        var eval = HotReloadStyleEvaluator.EvaluateStyle("Selectors.wowui", source, scope, in theme);
        Assert.True(eval.Succeeded, string.Join("; ", eval.Diagnostics.Select(d => d.Message)));

        var arena = new NodeArena();
        var hero = arena.CreateNode(ElementTag.Div, "Hero");
        var i1 = arena.CreateNode(ElementTag.Div, "I1");
        var i2 = arena.CreateNode(ElementTag.Div, "I2");
        var i3 = arena.CreateNode(ElementTag.Div, "I3");
        var i4 = arena.CreateNode(ElementTag.Div, "I4");
        var imp = arena.CreateNode(ElementTag.Div, "Imp");
        arena.AppendChild(hero, i1);
        arena.AppendChild(hero, i2);
        arena.AppendChild(hero, i3);
        arena.AppendChild(hero, i4);
        arena.AppendChild(hero, imp);

        StyleResolver.SetElementId(arena, hero, "hero");
        arena.ToggleClass(hero, CssAtomRegistry.Intern("list"), true);
        arena.ToggleClass(i1, CssAtomRegistry.Intern("item"), true);
        arena.ToggleClass(i1, CssAtomRegistry.Intern("first"), true);
        arena.ToggleClass(i2, CssAtomRegistry.Intern("item"), true);
        arena.ToggleClass(i2, CssAtomRegistry.Intern("second"), true);
        arena.ToggleClass(i3, CssAtomRegistry.Intern("item"), true);
        arena.ToggleClass(i3, CssAtomRegistry.Intern("third"), true);
        arena.ToggleClass(i4, CssAtomRegistry.Intern("item"), true);
        arena.ToggleClass(i4, CssAtomRegistry.Intern("fourth"), true);
        arena.ToggleClass(imp, CssAtomRegistry.Intern("override-low"), true);
        arena.ToggleClass(imp, CssAtomRegistry.Intern("extra"), true);
        StyleResolver.SetSubtreeScope(arena, hero, scope);
        StyleResolver.RegisterScopedStyleSheet(arena, eval.StyleSheet!);

        // Set inline style color on `imp` — `!important` rule must STILL win over normal inline style!
        StyleResolver.SetInlineStyle(arena, imp, new StyleDeclaration { Color = ColorRgba.FromHex("#654321") });
        StyleResolver.ResolveTree(arena, hero);

        // #id specificity beats triple-class selector (.list.list.list)
        Assert.Equal(ColorRgba.FromHex("#222222").Packed, arena.GetVisualStyle(hero).BackgroundRgba);

        // :first-child / :nth-child(2n) / :nth-last-child(2) / :not() / :where() zero specificity / :is()
        Assert.Equal(ColorRgba.FromHex("#FF0000").Packed, arena.GetVisualStyle(i1).TextColorRgba);
        Assert.Equal(ColorRgba.FromHex("#EEEEEE").Packed, arena.GetVisualStyle(i2).BackgroundRgba);
        Assert.Equal(ColorRgba.FromHex("#EEEEEE").Packed, arena.GetVisualStyle(i4).BackgroundRgba);
        Assert.Equal(0.75f, arena.GetVisualStyle(i4).Opacity, precision: 2); // 4th of 5 children = nth-last-child(2)
        Assert.Equal(8f, arena.GetLayoutSpec(i2).Padding.Top);
        Assert.Equal(0f, arena.GetLayoutSpec(i1).Padding.Top); // excluded by :not(.first)

        // :where(#hero, .item) has specificity (0,0,0), so .item (0,1,0) wins with width: 120px!
        Assert.Equal(120f, arena.GetLayoutSpec(i1).Width);
        // :is(#hero, .second) matches both hero and i2 with height: 48px
        Assert.Equal(48f, arena.GetLayoutSpec(hero).Height);
        Assert.Equal(48f, arena.GetLayoutSpec(i2).Height);

        // Sibling combinators: .first + .item matches i2 only; .first ~ .fourth matches i4
        Assert.Equal(12f, arena.GetLayoutSpec(i2).Gap);
        Assert.Equal(0f, arena.GetLayoutSpec(i3).Gap);
        Assert.Equal(6f, arena.GetVisualStyle(i4).BorderRadius);

        // !important beats both #hero .override-low.extra AND normal inline style, while normal opacity follows specificity (0.9)
        Assert.Equal(ColorRgba.FromHex("#ABCDEF").Packed, arena.GetVisualStyle(imp).TextColorRgba);
        Assert.Equal(0.9f, arena.GetVisualStyle(imp).Opacity, precision: 2);

        // :focus-within responds dynamically when a descendant receives Focus via incremental ResolveDirtyTree
        arena.SetStateFlag(i2, ElementStateFlags.Focus, true);
        arena.MarkDirty(i2, DirtyFlags.Style);
        StyleResolver.ResolveDirtyTree(arena, hero);
        Assert.Equal(ColorRgba.FromHex("#1677FF").Packed, arena.GetVisualStyle(hero).BorderColorRgba);

        // :only-child, :empty, :enabled checks
        var soloHost = arena.CreateNode(ElementTag.Div, "SoloHost");
        var solo = arena.CreateNode(ElementTag.Button, "Solo");
        arena.AppendChild(soloHost, solo);
        Assert.True(StyleSelector.Parse("button:only-child:empty:enabled").Matches(arena, solo));
        arena.SetStateFlag(solo, ElementStateFlags.Disabled, true);
        Assert.False(StyleSelector.Parse("button:only-child:empty:enabled").Matches(arena, solo));
    }

    [Fact]
    public void Css06_LessGuardsPatternsVariadicDetachedNamespacesMapsMergingAndFunctions_CompileCleanly()
    {
        const string less = """
            @brand: #1677FF;
            @target-var: "brand";

            #colors() {
              primary: #1677FF;
              accent: #52C41A;
            }

            #bundle() {
              .pill(@pad: 8px) {
                padding: @pad;
                border-radius: 999px;
              }
            }

            @card-base: {
              padding: 16px;
              border-radius: 8px;
            };

            @palette-map: {
              ink: #262626;
            };

            .tone(@c) when (lightness(@c) >= 50%) {
              color: #000000;
            }
            .tone(@c) when (default()) {
              color: #FFFFFF;
            }

            .badge(primary, @c) { background: @c; }
            .badge(danger, @c) { background: #FF4D4F; }
            .badge(@_, @c) { font-weight: 600; }

            .shadow-args(@x, @y, @blur, @color) {
              box-shadow+: @arguments;
            }

            .variadic(@first, @rest...) {
              padding: @first;
              margin: @rest;
            }

            .important-mixin() {
              color: #ABCDEF;
              opacity: 0.9;
            }

            .card {
              @card-base();
              background: #colors[primary];
              color: @palette-map[ink];
              border-color: @@target-var;
              width: round(12.6px) + ceil(1.2px) + floor(2.9px);
              height: convert(2000ms, s);
              opacity: if(10 > 5, 0.85, 0.25);
              font-size: extract(12px 14px 16px, 2);
              gap: min(12px, 20px);
              min-height: min(40vh, 300px);
              box-shadow+: 0 1px 2px #000000;
              .shadow-args(0, 4px, 8px, #111111);
              transform+_: translateY(-2px);
              transform+_: scale(1.05);
            }

            .tag-pill {
              #bundle > .pill(12px);
              .badge(primary, #1677FF);
              .tone(#EEEEEE);
            }

            .dark-tone {
              .tone(#111111);
              .variadic(4px, 8px, 12px);
              .important-mixin() !important;
            }

            .color-lib {
              color: rgba(#1677FF, 0.5);
              background: contrast(#111111, #000000, #FFFFFF);
              border-color: spin(#FF0000, 120);
              border-top-color: greyscale(#FF0000);
              border-right-color: multiply(#FF0000, #808080);
              width: unit(red(#FF8000), px);
              height: percentage(0.25);
              gap: ~"10px";
              padding: e("6px 12px");
            }
            """;

        var diags = new List<WowDiagnostic>();
        var rules = LessCompiler.Compile(less, diags);
        Assert.Empty(diags);

        // Parametric namespaces & mixins must not emit standalone rules
        Assert.DoesNotContain(rules, r => r.Selector.Contains("bundle", StringComparison.Ordinal));
        Assert.DoesNotContain(rules, r => r.Selector.Contains("colors", StringComparison.Ordinal));

        var card = Assert.Single(rules, r => r.Selector == ".card");
        Assert.Contains(card.Declarations, d => d.Property == "padding" && d.RawValue == "16px");
        Assert.Contains(card.Declarations, d => d.Property == "border-radius" && d.RawValue == "8px");
        Assert.Contains(card.Declarations, d => d.Property == "background" && d.RawValue == "#1677FF");
        Assert.Contains(card.Declarations, d => d.Property == "color" && d.RawValue == "#262626");
        Assert.Contains(card.Declarations, d => d.Property == "border-color" && d.RawValue == "#1677FF");
        Assert.Contains(card.Declarations, d => d.Property == "width" && d.RawValue == "17px"); // 13 + 2 + 2
        Assert.Contains(card.Declarations, d => d.Property == "height" && d.RawValue == "2s");
        Assert.Contains(card.Declarations, d => d.Property == "opacity" && d.RawValue == "0.85");
        Assert.Contains(card.Declarations, d => d.Property == "font-size" && d.RawValue == "14px");
        Assert.Contains(card.Declarations, d => d.Property == "gap" && d.RawValue == "12px"); // same-unit folded
        Assert.Contains(card.Declarations, d => d.Property == "min-height" && d.RawValue == "min(40vh, 300px)"); // mixed-unit preserved!
        Assert.Contains(card.Declarations, d => d.Property == "box-shadow" && d.RawValue == "0 1px 2px #000000, 0 4px 8px #111111");
        Assert.Contains(card.Declarations, d => d.Property == "transform" && d.RawValue == "translateY(-2px) scale(1.05)");

        var pill = Assert.Single(rules, r => r.Selector == ".tag-pill");
        Assert.Contains(pill.Declarations, d => d.Property == "padding" && d.RawValue == "12px");
        Assert.Contains(pill.Declarations, d => d.Property == "border-radius" && d.RawValue == "999px");
        Assert.Contains(pill.Declarations, d => d.Property == "background" && d.RawValue == "#1677FF");
        Assert.Contains(pill.Declarations, d => d.Property == "font-weight" && d.RawValue == "600");
        Assert.Contains(pill.Declarations, d => d.Property == "color" && d.RawValue == "#000000");

        var dark = Assert.Single(rules, r => r.Selector == ".dark-tone");
        Assert.Contains(dark.Declarations, d => d.Property == "color" && d.RawValue == "#FFFFFF" && !d.IsImportant);
        Assert.Contains(dark.Declarations, d => d.Property == "padding" && d.RawValue == "4px");
        Assert.Contains(dark.Declarations, d => d.Property == "margin" && d.RawValue == "8px 12px");
        Assert.Contains(dark.Declarations, d => d.Property == "color" && d.RawValue == "#ABCDEF" && d.IsImportant);
        Assert.Contains(dark.Declarations, d => d.Property == "opacity" && d.RawValue == "0.9" && d.IsImportant);

        var col = Assert.Single(rules, r => r.Selector == ".color-lib");
        Assert.Contains(col.Declarations, d => d.Property == "color" && d.RawValue == "#1677FF80");
        Assert.Contains(col.Declarations, d => d.Property == "background" && d.RawValue == "#FFFFFF");
        Assert.Contains(col.Declarations, d => d.Property == "border-color" && d.RawValue == "#00FF00");
        Assert.Contains(col.Declarations, d => d.Property == "border-top-color" && d.RawValue == "#808080");
        Assert.Contains(col.Declarations, d => d.Property == "border-right-color" && d.RawValue == "#800000");
        Assert.Contains(col.Declarations, d => d.Property == "width" && d.RawValue == "255px");
        Assert.Contains(col.Declarations, d => d.Property == "height" && d.RawValue == "25%");
        Assert.Contains(col.Declarations, d => d.Property == "gap" && d.RawValue == "10px");
        Assert.Contains(col.Declarations, d => d.Property == "padding" && d.RawValue == "6px 12px");
    }

    [Fact]
    public void Css06_CrossFileLessImportReferenceAndSharedComponentScope_WorkEndToEnd()
    {
        var files = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["C:/proj/styles/tokens.less"] = """
                @brand: #1677FF;
                @pad: 14px;
                .unused-ref-rule { opacity: 0.1; }
                .elevation() { border-radius: 8px; }
                """,
            ["C:/proj/styles/theme.less"] = """
                @import (reference) "./tokens";
                .shared-box { padding: @pad; }
                """
        };
        var resolver = new DictionaryFileResolver("C:/proj", files);

        const string componentSource = """
            @namespace Demo.Css06
            @import "./styles/theme.less";
            <template><div class="local-card" /></template>
            <style scoped lang="less">
            .local-card {
              .elevation();
              background: @brand;
            }
            </style>
            """;

        var doc = WowUiParser.Parse("C:/proj/Card.wowui", componentSource, resolver);
        Assert.Empty(doc.Diagnostics);

        // (reference) suppressed .unused-ref-rule while sharing @brand, @pad, and .elevation() across files & inline <style>!
        Assert.DoesNotContain(doc.CssRules, r => r.Selector == ".unused-ref-rule");
        var sharedBox = Assert.Single(doc.CssRules, r => r.Selector == ".shared-box");
        Assert.Contains(sharedBox.Declarations, d => d.Property == "padding" && d.RawValue == "14px");

        var localCard = Assert.Single(doc.CssRules, r => r.Selector == ".local-card");
        Assert.Contains(localCard.Declarations, d => d.Property == "border-radius" && d.RawValue == "8px");
        Assert.Contains(localCard.Declarations, d => d.Property == "background" && d.RawValue == "#1677FF");
    }

    private sealed class DictionaryFileResolver(string projectRoot, Dictionary<string, string> files) : IWowUiExternalFileResolver
    {
        public string? ProjectRoot => projectRoot;

        public WowPathResolutionResult ResolvePath(string ownerFilePath, string relativeImportPath)
        {
            if (!WowUiPathResolver.TryCombineRelativePath(ownerFilePath, relativeImportPath, out var combined, out _))
            {
                return new WowPathResolutionResult(WowPathResolutionStatus.InvalidPath, string.Empty, errorMessage: "Invalid path");
            }
            if (!combined.StartsWith(projectRoot, StringComparison.OrdinalIgnoreCase))
            {
                return new WowPathResolutionResult(WowPathResolutionStatus.EscapesProjectRoot, combined, errorMessage: "Escapes project root");
            }
            if (files.ContainsKey(combined))
            {
                return new WowPathResolutionResult(WowPathResolutionStatus.Ok, combined, combined);
            }
            return new WowPathResolutionResult(WowPathResolutionStatus.NotFound, combined, errorMessage: $"File '{relativeImportPath}' not found.");
        }

        public bool TryGetFileText(string normalizedPath, out string content)
            => files.TryGetValue(normalizedPath, out content!);
    }
}
