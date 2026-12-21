using WowUI.Core;
using WowUI.Layout;
using WowUI.Reactive;
using WowUI.Rendering.Abstractions;
using WowUI.Rendering.Impeller;
using WowUI.Rendering.Web;
using WowUI.Style;
using Xunit;

namespace WowUI.Tests;

public sealed class RenderShadowGradientTests
{
    private sealed class CapturingBackend : IRenderBackend
    {
        public DisplayList LastDisplayList { get; } = new();
        public string BackendName => "CapturingEffectsBackend";
        public RenderExecutionMode ExecutionMode => RenderExecutionMode.SingleThreaded;

        public void SubmitFrame(DisplayList displayList, float viewportWidth, float viewportHeight, float scaleFactor)
            => LastDisplayList.CopyFrom(displayList);

        public GpuCacheStats GetCacheStats() => new(BackendName, 1, 0, 0, 0);
        public void Dispose() { }
    }

    [Fact]
    public void CssGradientParser_LinearGradient_ParsesAnglesDirectionsMultiStopsAndAutoDistribution()
    {
        // 1. Angle + multi-stop with explicit percentages and rgba()
        var lg1 = LinearGradientBrush.Parse("linear-gradient(135deg, #1677FF 0%, rgba(114, 46, 209, 0.5) 50%, #EB2F96 100%)");
        Assert.True(lg1.UseAngle);
        Assert.Equal(135f, lg1.AngleDegrees, precision: 3);
        Assert.Equal(GradientTileMode.Clamp, lg1.TileMode);
        Assert.Equal(3, lg1.Stops.Count);
        Assert.Equal(0f, lg1.Stops[0].Offset, precision: 4);
        Assert.Equal(ColorRgba.FromHex("#1677FF").Packed, lg1.Stops[0].ColorRgba);
        Assert.Equal(0.5f, lg1.Stops[1].Offset, precision: 4);
        Assert.Equal(new ColorRgba(114, 46, 209, 128).Packed, lg1.Stops[1].ColorRgba);
        Assert.Equal(1f, lg1.Stops[2].Offset, precision: 4);
        Assert.Equal(ColorRgba.FromHex("#EB2F96").Packed, lg1.Stops[2].ColorRgba);

        // 2. Direction keywords (cardinal -> angle, diagonal -> corner-to-corner points)
        var toRight = LinearGradientBrush.Parse("linear-gradient(to right, #FF0000, #00FF00, #0000FF)");
        Assert.True(toRight.UseAngle);
        Assert.Equal(90f, toRight.AngleDegrees, precision: 3);
        Assert.Equal(3, toRight.Stops.Count);
        Assert.Equal(0f, toRight.Stops[0].Offset, precision: 4);
        Assert.Equal(0.5f, toRight.Stops[1].Offset, precision: 4);
        Assert.Equal(1f, toRight.Stops[2].Offset, precision: 4);

        var toBottomRight = LinearGradientBrush.Parse("linear-gradient(to bottom right, #FFFFFF 10%, #000000)");
        Assert.False(toBottomRight.UseAngle);
        Assert.Equal(0f, toBottomRight.StartX);
        Assert.Equal(0f, toBottomRight.StartY);
        Assert.Equal(1f, toBottomRight.EndX);
        Assert.Equal(1f, toBottomRight.EndY);
        Assert.Equal(0.1f, toBottomRight.Stops[0].Offset, precision: 4);
        Assert.Equal(1f, toBottomRight.Stops[1].Offset, precision: 4);

        // 3. Repeating linear gradient + turn unit + double-position stop + missing interior stops
        var rep = LinearGradientBrush.Parse("repeating-linear-gradient(0.25turn, red 0% 20%, yellow, lime, blue 80%)");
        Assert.Equal(GradientTileMode.Repeat, rep.TileMode);
        Assert.Equal(90f, rep.AngleDegrees, precision: 3);
        Assert.Equal(5, rep.Stops.Count);
        Assert.Equal(0f, rep.Stops[0].Offset, precision: 4);
        Assert.Equal(0.2f, rep.Stops[1].Offset, precision: 4);
        Assert.Equal(0.4f, rep.Stops[2].Offset, precision: 4);
        Assert.Equal(0.6f, rep.Stops[3].Offset, precision: 4);
        Assert.Equal(0.8f, rep.Stops[4].Offset, precision: 4);

        // 4. Default direction omitted -> 180deg (to bottom)
        var def = LinearGradientBrush.Parse("linear-gradient(#111111, #EEEEEE)");
        Assert.True(def.UseAngle);
        Assert.Equal(180f, def.AngleDegrees, precision: 3);

        // 5. Box-aspect resolution for CSS angles (W3C Images L3 §3.2.1)
        lg1.ResolvePoints(new LayoutRect(10f, 20f, 200f, 100f), out var sx, out var sy, out var ex, out var ey);
        Assert.True(ex > sx && ey > sy);
        Assert.Equal(110f, (sx + ex) * 0.5f, precision: 2);
        Assert.Equal(70f, (sy + ey) * 0.5f, precision: 2);
    }

    [Fact]
    public void CssGradientParser_RadialGradient_ParsesCenterExtentStopsAndRejectsMalformedInputs()
    {
        var rg = RadialGradientBrush.Parse("radial-gradient(circle at 30% 40%, #FFFFFF 0%, #1677FF 60%, #001D66 100%)");
        Assert.Equal(0.30f, rg.CenterX, precision: 4);
        Assert.Equal(0.40f, rg.CenterY, precision: 4);
        Assert.True(rg.RadiusRatio > 0.7f);
        Assert.Equal(GradientTileMode.Clamp, rg.TileMode);
        Assert.Equal(3, rg.Stops.Count);
        Assert.Equal(0.60f, rg.Stops[1].Offset, precision: 4);

        var rgKeywords = RadialGradientBrush.Parse("repeating-radial-gradient(closest-side at top right, #FAAD14, #722ED1)");
        Assert.Equal(GradientTileMode.Repeat, rgKeywords.TileMode);
        Assert.Equal(1f, rgKeywords.CenterX, precision: 4);
        Assert.Equal(0f, rgKeywords.CenterY, precision: 4);

        var rgExplicitPct = RadialGradientBrush.Parse("radial-gradient(circle 65% at center, #FFF, #000)");
        Assert.Equal(0.5f, rgExplicitPct.CenterX, precision: 4);
        Assert.Equal(0.5f, rgExplicitPct.CenterY, precision: 4);
        Assert.Equal(0.65f, rgExplicitPct.RadiusRatio, precision: 4);

        // Unified parser dispatches both linear & radial
        Assert.IsType<LinearGradientBrush>(GradientBrush.Parse("linear-gradient(45deg, #000, #fff)"));
        Assert.IsType<RadialGradientBrush>(GradientBrush.Parse("radial-gradient(#000, #fff)"));

        // Malformed expressions cleanly return false without throwing
        Assert.False(CssGradientParser.TryParse("linear-gradient(#fff)", out _)); // only 1 stop
        Assert.False(CssGradientParser.TryParse("linear-gradient(to diagonal, #fff, #000)", out _));
        Assert.False(CssGradientParser.TryParse("linear-gradient(45deg, #fff, #000) extra", out _));
        Assert.False(CssGradientParser.TryParse("radial-gradient(at invalid, #fff, #000)", out _));
        Assert.False(CssGradientParser.TryParse("conic-gradient(#fff, #000)", out _));
    }

    [Fact]
    public void BoxShadowEffect_ConvertsAntdBoxShadowTokenAndParsesMultiLayerCss()
    {
        var lightTheme = ThemeEngine.Resolve(new ThemeConfig { Algorithms = [ThemeAlgorithm.Default] });
        var effects = BoxShadowEffect.FromToken(lightTheme.Alias.BoxShadow);

        Assert.Equal(3, effects.Length);
        Assert.Equal(0f, effects[0].OffsetX);
        Assert.Equal(6f, effects[0].OffsetY);
        Assert.Equal(16f, effects[0].BlurRadius);
        Assert.Equal(0f, effects[0].SpreadRadius);
        Assert.False(effects[0].Inset);
        Assert.Equal(lightTheme.Alias.BoxShadow.Layer1.Color.Packed, effects[0].ColorRgba);

        Assert.Equal(-4f, effects[1].SpreadRadius);
        Assert.Equal(8f, effects[2].SpreadRadius);

        // Round-trip ToLayer -> FromLayer
        var roundTrip = BoxShadowEffect.FromLayer(effects[1].ToLayer());
        Assert.Equal(effects[1], roundTrip);

        // Zero-alloc stack copy matches FromToken
        Span<BoxShadowEffect> stackBuf = stackalloc BoxShadowEffect[3];
        var copied = BoxShadowEffect.CopyFromToken(lightTheme.Alias.BoxShadow, stackBuf);
        Assert.Equal(3, copied);
        Assert.Equal(effects[0], stackBuf[0]);
        Assert.Equal(effects[1], stackBuf[1]);
        Assert.Equal(effects[2], stackBuf[2]);

        // CSS parser supports outer + inset + color before/after + none + rejects negative blur
        var parsed = BoxShadowEffect.ParseCss("0 6px 16px -4px rgba(22, 119, 255, 0.5), inset #FF4D4F 2px 4px 8px 1px");
        Assert.Equal(2, parsed.Length);
        Assert.False(parsed[0].Inset);
        Assert.Equal(6f, parsed[0].OffsetY);
        Assert.Equal(16f, parsed[0].BlurRadius);
        Assert.Equal(-4f, parsed[0].SpreadRadius);
        Assert.Equal(new ColorRgba(22, 119, 255, 128).Packed, parsed[0].ColorRgba);

        Assert.True(parsed[1].Inset);
        Assert.Equal(2f, parsed[1].OffsetX);
        Assert.Equal(4f, parsed[1].OffsetY);
        Assert.Equal(8f, parsed[1].BlurRadius);
        Assert.Equal(1f, parsed[1].SpreadRadius);
        Assert.Equal(ColorRgba.FromHex("#FF4D4F").Packed, parsed[1].ColorRgba);

        Assert.True(BoxShadowEffect.TryParseCss("none", out var noneShadows));
        Assert.Empty(noneShadows);
        Assert.False(BoxShadowEffect.TryParseCss("0 4px -2px #000", out _)); // negative blur invalid
        Assert.False(BoxShadowEffect.TryParseCss("4px #000", out _)); // fewer than 2 lengths

        // Spread corner radius keeps sharp corners sharp and expands rounded corners smoothly
        Assert.Equal(0f, BoxShadowEffect.ComputeSpreadCornerRadius(0f, 10f));
        Assert.Equal(14f, BoxShadowEffect.ComputeSpreadCornerRadius(10f, 4f));
        Assert.Equal(6f, BoxShadowEffect.ComputeSpreadCornerRadius(10f, -4f));
        Assert.Equal(0f, BoxShadowEffect.ComputeSpreadCornerRadius(4f, -10f));
    }

    [Fact]
    public void DisplayList_AndGradientBrush_MaintainImmutableSnapshotIsolation()
    {
        var mutableStops = new List<GradientStop>
        {
            new(0f, 0xFF1677FFu),
            new(1f, 0xFF722ED1u)
        };
        var lg = LinearGradientBrush.FromAngle(135f, mutableStops);
        var rg = new RadialGradientBrush(0.5f, 0.5f, 0.6f, mutableStops);

        // Mutating caller stop list after construction must NOT mutate the frozen brush
        mutableStops[0] = new GradientStop(0f, 0xFFFF0000u);
        mutableStops.Clear();

        Assert.Equal(2, lg.Stops.Count);
        Assert.Equal(0xFF1677FFu, lg.Stops[0].ColorRgba);
        Assert.Equal(2, rg.Stops.Count);
        Assert.Equal(0xFF1677FFu, rg.Stops[0].ColorRgba);

        // DisplayList.CopyFrom isolates shadow & gradient commands from source mutations
        var src = new DisplayList { ClearColorRgba = 0xFF141414u };
        src.DrawBoxShadow(new LayoutRect(10, 20, 120, 80), 12f, new BoxShadowEffect(0f, 6f, 16f, 0f, 0x80000000u));
        src.DrawLinearGradientRRect(new LayoutRect(10, 20, 120, 80), 12f, lg);
        src.DrawRadialGradientRRect(new LayoutRect(150, 20, 100, 100), 50f, rg);

        var snapshot = new DisplayList();
        snapshot.CopyFrom(src);
        src.Clear();

        Assert.Equal(3, snapshot.CommandCount);
        Assert.Equal(DisplayListCommandKind.DrawBoxShadow, snapshot.Commands[0].Kind);
        Assert.Equal(16f, snapshot.Commands[0].BoxShadow.BlurRadius);
        Assert.Equal(DisplayListCommandKind.DrawLinearGradientRRect, snapshot.Commands[1].Kind);
        Assert.Equal(lg, snapshot.Commands[1].Gradient);
        Assert.Equal(DisplayListCommandKind.DrawRadialGradientRRect, snapshot.Commands[2].Kind);
        Assert.Equal(rg, snapshot.Commands[2].Gradient);
    }

    [Fact]
    public void RenderFramePipeline_RecordsOuterBackgroundGradientInsetOrder_SupportsStyleBoxShadow_AndPrunesDeadNodes()
    {
        var arena = new NodeArena();
        var scheduler = new ReactiveScheduler();
        var layout = new FlexLayoutEngine();
        using var backend = new CapturingBackend();
        var pipeline = new RenderFramePipeline(arena, scheduler, layout, backend);

        var root = arena.CreateNode(ElementTag.Root, "Root");
        arena.GetLayoutSpec(root) = new NodeLayoutSpec { Padding = EdgeInsets.All(10f), Gap = 10f };

        // Card 1: Explicit outer + inset shadows + solid bg + linear gradient + border
        var card1 = arena.CreateNode(ElementTag.Div, "ExplicitEffectsCard");
        var card1Class = CssAtomRegistry.Intern("explicit-effects-card");
        arena.ToggleClass(card1, card1Class, true);
        arena.AppendChild(root, card1);

        var mutableShadowList = new List<BoxShadowEffect>
        {
            new(0f, 4f, 12f, 0f, 0x60000000u, Inset: false),
            new(0f, 8f, 24f, 4f, 0x401677FFu, Inset: false),
            new(0f, 2f, 8f, 0f, 0x80000000u, Inset: true)
        };
        pipeline.SetNodeBoxShadows(card1, mutableShadowList);
        // Mutating caller list must not affect stored shadows
        mutableShadowList.Clear();

        var grad = LinearGradientBrush.Parse("linear-gradient(135deg, #1677FF, #722ED1)");
        pipeline.SetNodeBackgroundGradient(card1, grad);

        // Card 2: Styled via WowUI.Style StyleSheetBuilder.Rule().BoxShadow(token.BoxShadow)
        var card2 = arena.CreateNode(ElementTag.Div, "StyledShadowCard");
        var cardClass = CssAtomRegistry.Intern("antd-elevated-card");
        arena.ToggleClass(card2, cardClass, true);
        arena.AppendChild(root, card2);

        var theme = ThemeEngine.Resolve(new ThemeConfig { Algorithms = [ThemeAlgorithm.Default] });
        var sheetBuilder = new StyleSheetBuilder(scopeId: 0);
        sheetBuilder.Rule(card1Class)
            .Width(200f)
            .Height(80f)
            .Border(2f, ColorRgba.FromHex("#303030"))
            .Background(ColorRgba.FromHex("#FFFFFF"))
            .BorderRadius(12f);
        sheetBuilder.Rule(cardClass)
            .Width(180f)
            .Height(60f)
            .Background(ColorRgba.FromHex("#FFFFFF"))
            .BorderRadius(8f)
            .BoxShadow(theme.Alias.BoxShadow);
        StyleResolver.AddGlobalStyleSheet(arena, sheetBuilder.Build());
        StyleResolver.ResolveTree(arena, root);

        Assert.False(pipeline.TickFrame(root, 600f, 400f).Skipped);
        var cmds = backend.LastDisplayList.Commands;

        // Verify Card 1 CSS paint order: OuterShadow(layer1) -> OuterShadow(layer0) -> DrawRRect -> DrawLinearGradientRRect -> InsetShadow -> DrawBorderRRect
        var outer1Idx = -1;
        var outer0Idx = -1;
        var bgIdx = -1;
        var gradIdx = -1;
        var insetIdx = -1;
        var borderIdx = -1;

        for (var i = 0; i < cmds.Count; i++)
        {
            var c = cmds[i];
            if (c.Kind == DisplayListCommandKind.DrawBoxShadow && !c.BoxShadow.Inset && c.BoxShadow.BlurRadius == 24f && outer1Idx < 0) outer1Idx = i;
            if (c.Kind == DisplayListCommandKind.DrawBoxShadow && !c.BoxShadow.Inset && c.BoxShadow.BlurRadius == 12f && outer0Idx < 0) outer0Idx = i;
            if (c.Kind == DisplayListCommandKind.DrawRRect && c.Rect.Width == 200f && bgIdx < 0) bgIdx = i;
            if (c.Kind == DisplayListCommandKind.DrawLinearGradientRRect && gradIdx < 0) gradIdx = i;
            if (c.Kind == DisplayListCommandKind.DrawBoxShadow && c.BoxShadow.Inset && insetIdx < 0) insetIdx = i;
            if (c.Kind == DisplayListCommandKind.DrawBorderRRect && borderIdx < 0) borderIdx = i;
        }

        Assert.True(outer1Idx >= 0 && outer0Idx > outer1Idx); // CSS back-to-front: layer 1 drawn before layer 0
        Assert.True(bgIdx > outer0Idx);
        Assert.True(gradIdx > bgIdx);
        Assert.True(insetIdx > gradIdx);
        Assert.True(borderIdx > insetIdx);

        // Verify inset shadow rect is clipped to padding-box (inset by 2px border) with inner radius 10
        Assert.Equal(196f, cmds[insetIdx].Rect.Width);
        Assert.Equal(76f, cmds[insetIdx].Rect.Height);
        Assert.Equal(10f, cmds[insetIdx].Radius);

        // Verify Card 2 emitted all 3 AntD BoxShadow layers from ComputedStyle
        var card2Shadows = cmds.Where(c => c.Kind == DisplayListCommandKind.DrawBoxShadow && c.Rect.Width == 180f).ToList();
        Assert.Equal(3, card2Shadows.Count);

        // Verify dead-node cleanup prunes explicit shadows and gradients
        arena.DestroySubtree(card1);
        Assert.False(pipeline.TickFrame(root, 600f, 400f).Skipped);
        Assert.Null(pipeline.GetNodeBoxShadows(card1));
        Assert.Null(pipeline.GetNodeBackgroundGradient(card1));
    }

    [Fact]
    public void WebGpuRenderBackend_RoundTripsShadowAndGradientCommandsAndRejectsCorruptPayloads()
    {
        var dl = new DisplayList { ClearColorRgba = 0xFF141414u };
        var outerShadow = new BoxShadowEffect(2f, 8f, 18f, -2f, 0x881677FFu, Inset: false);
        var insetShadow = new BoxShadowEffect(-1f, 4f, 10f, 3f, 0x99000000u, Inset: true);
        var linearAngle = LinearGradientBrush.Parse("linear-gradient(135deg, #1677FF 0%, #722ED1 50%, #EB2F96 100%)");
        var linearPoints = LinearGradientBrush.FromPoints(0f, 0f, 1f, 1f, [new GradientStop(0f, 0xFF13C2C2u), new GradientStop(1f, 0xFF0958D9u)], GradientTileMode.Mirror);
        var radial = RadialGradientBrush.Parse("radial-gradient(circle at 30% 35%, #FFFFFF 0%, #69B1FF 40%, #002C8C 100%)");

        dl.DrawBoxShadow(new LayoutRect(10, 20, 200, 120), 12f, in outerShadow);
        dl.DrawLinearGradientRRect(new LayoutRect(10, 20, 200, 120), 12f, linearAngle);
        dl.DrawBoxShadow(new LayoutRect(10, 20, 200, 120), 12f, in insetShadow);
        dl.DrawLinearGradientRRect(new LayoutRect(220, 20, 180, 120), 8f, linearPoints);
        dl.DrawRadialGradientRRect(new LayoutRect(420, 20, 140, 140), 70f, radial);

        using var webBackend = new WebGpuRenderBackend();
        var encodedLen = webBackend.EncodeDisplayList(dl, 960f, 540f, 1.25f, expandLayers: false);
        Assert.Equal(encodedLen, webBackend.LastEncodedFrame.Length);

        var decoded = WebGpuRenderBackend.DecodeDisplayList(webBackend.LastEncodedFrame);
        Assert.Equal(WebGpuRenderBackend.ProtocolVersion, decoded.ProtocolVersion);
        Assert.Equal(dl.CommandCount, decoded.Commands.Length);

        for (var i = 0; i < dl.CommandCount; i++)
        {
            Assert.Equal(dl.Commands[i], decoded.Commands[i]);
        }

        // Verify headless ImpellerRenderBackend also accepts and tracks frames with shadow + gradient commands
        using var headlessImpeller = new ImpellerRenderBackend(ImpellerGraphicsApi.Vulkan, RenderExecutionMode.DualThreadPipelined);
        headlessImpeller.SubmitFrame(dl, 960f, 540f, 1.25f);
        headlessImpeller.Flush();
        Assert.Equal(1, headlessImpeller.CompletedFrames);

        // Corrupt payload validation: invalid BoxShadow inset byte, invalid GradientTileMode, stop count < 2
        var singleShadowDl = new DisplayList();
        singleShadowDl.DrawBoxShadow(new LayoutRect(0, 0, 50, 50), 4f, in outerShadow);
        webBackend.SubmitFrame(singleShadowDl, 100f, 100f, 1f);
        var badInset = webBackend.LastEncodedFrame.ToArray();
        badInset[^1] = 2; // inset must be 0 or 1
        Assert.Throws<InvalidDataException>(() => WebGpuRenderBackend.DecodeDisplayList(badInset));

        var singleGradDl = new DisplayList();
        singleGradDl.DrawRadialGradientRRect(new LayoutRect(0, 0, 50, 50), 4f, radial);
        webBackend.SubmitFrame(singleGradDl, 100f, 100f, 1f);
        var badTileMode = webBackend.LastEncodedFrame.ToArray();
        // Header(24) + Kind(1) + Rect(16) + Radius(4) + CX/CY/R(12) = offset 57 is TileMode byte
        badTileMode[57] = 9;
        Assert.Throws<InvalidDataException>(() => WebGpuRenderBackend.DecodeDisplayList(badTileMode));

        // Truncated gradient stream
        Assert.Throws<InvalidDataException>(() => WebGpuRenderBackend.DecodeDisplayList(badTileMode.AsSpan(0, 62)));
    }

    [Fact]
    public void LinearGradientBrush_ResolvePoints_CardinalAnglesProduceExactAxisAlignedEndpoints()
    {
        // Regression for Issue #5: trig drift from cos(90deg)/sin(180deg)/cos(270deg) previously produced
        // non-zero sub-pixel dy/dx (~4e-6..1e-5) on boxes such as (566,13.5,45,24) and (12,92,183,34),
        // triggering Impeller's FastLinearGradient horizontal_axis mismatch (0 pixels rendered).
        LayoutRect[] testRects =
        [
            new(566f, 13.5f, 45f, 24f),
            new(12f, 92f, 183f, 34f),
            new(20f, 5f, 500f, 10f),
            new(5f, 20f, 10f, 500f),
            new(0f, 0f, 183f, 34f)
        ];

        string[] horizontalRightCss =
        [
            "linear-gradient(90deg, #21D499 0%, #17BA84 100%)",
            "linear-gradient(to right, #21D499 0%, #17BA84 100%)",
            "linear-gradient(0.25turn, #21D499 0%, #17BA84 100%)",
            "linear-gradient(-270deg, #21D499 0%, #17BA84 100%)"
        ];

        foreach (var css in horizontalRightCss)
        {
            var g = LinearGradientBrush.Parse(css);
            Assert.Equal(0f, g.StartX);
            Assert.Equal(0.5f, g.StartY);
            Assert.Equal(1f, g.EndX);
            Assert.Equal(0.5f, g.EndY);
            foreach (var rect in testRects)
            {
                g.ResolvePoints(rect, out var sx, out var sy, out var ex, out var ey);
                Assert.Equal(rect.X, sx);
                Assert.Equal(rect.X + rect.Width, ex);
                Assert.Equal(sy, ey);
                Assert.Equal(rect.Y + rect.Height * 0.5f, sy);
            }
        }

        string[] horizontalLeftCss =
        [
            "linear-gradient(270deg, #21D499 0%, #17BA84 100%)",
            "linear-gradient(to left, #21D499 0%, #17BA84 100%)",
            "linear-gradient(-90deg, #21D499 0%, #17BA84 100%)"
        ];
        foreach (var css in horizontalLeftCss)
        {
            var g = LinearGradientBrush.Parse(css);
            Assert.Equal(1f, g.StartX);
            Assert.Equal(0.5f, g.StartY);
            Assert.Equal(0f, g.EndX);
            Assert.Equal(0.5f, g.EndY);
            foreach (var rect in testRects)
            {
                g.ResolvePoints(rect, out var sx, out var sy, out var ex, out var ey);
                Assert.Equal(rect.X + rect.Width, sx);
                Assert.Equal(rect.X, ex);
                Assert.Equal(sy, ey);
            }
        }

        var gUp = LinearGradientBrush.Parse("linear-gradient(0deg, #21D499, #17BA84)");
        var gUp360 = LinearGradientBrush.Parse("linear-gradient(360deg, #21D499, #17BA84)");
        var gDown = LinearGradientBrush.Parse("linear-gradient(180deg, #21D499, #17BA84)");
        foreach (var rect in testRects)
        {
            gUp.ResolvePoints(rect, out var ux0, out var uy0, out var ux1, out var uy1);
            Assert.Equal(ux0, ux1);
            Assert.Equal(rect.Y + rect.Height, uy0);
            Assert.Equal(rect.Y, uy1);

            gUp360.ResolvePoints(rect, out var u3x0, out var u3y0, out var u3x1, out var u3y1);
            Assert.Equal(u3x0, u3x1);
            Assert.Equal(uy0, u3y0);
            Assert.Equal(uy1, u3y1);

            gDown.ResolvePoints(rect, out var dx0, out var dy0, out var dx1, out var dy1);
            Assert.Equal(dx0, dx1);
            Assert.Equal(rect.Y, dy0);
            Assert.Equal(rect.Y + rect.Height, dy1);
        }
    }

    [Fact]
    public void ImpellerRenderBackend_NormalizeLinearGradientEndpoints_SnapsNearCardinalAxesAndGuardsDegenerate()
    {
        // Near-horizontal drift within Impeller's kEhCloseEnough (1e-3f) must snap to exact sy == ey
        float[] nearHorizDrifts = [3.8147e-6f, -3.8147e-6f, 5e-5f, 9.9e-4f, -1e-3f, 1.5e-3f];
        foreach (var dy in nearHorizDrifts)
        {
            float sx = 20f, sy = 40f, ex = 220f, ey = 40f + dy;
            ImpellerRenderBackend.NormalizeLinearGradientEndpointsForImpeller(ref sx, ref sy, ref ex, ref ey);
            Assert.Equal(20f, sx);
            Assert.Equal(220f, ex);
            Assert.Equal(sy, ey);
        }

        // Near-90deg CSS angle (e.g., 1.5708rad / 89.9999deg / 90.0001deg) also snaps to exact sy == ey
        foreach (var css in new[]
        {
            "linear-gradient(89.9999deg, #21D499, #17BA84)",
            "linear-gradient(90.0001deg, #21D499, #17BA84)",
            "linear-gradient(1.5708rad, #21D499, #17BA84)"
        })
        {
            var g = LinearGradientBrush.Parse(css);
            g.ResolvePoints(new LayoutRect(12f, 92f, 183f, 34f), out var sx, out var sy, out var ex, out var ey);
            ImpellerRenderBackend.NormalizeLinearGradientEndpointsForImpeller(ref sx, ref sy, ref ex, ref ey);
            Assert.Equal(sy, ey);
            Assert.True(ex > sx);
        }

        // Near-vertical drift snaps to exact sx == ex
        foreach (var dx in new[] { 5e-5f, -5e-5f, 1e-3f, -1.5e-3f })
        {
            float sx = 40f, sy = 20f, ex = 40f + dx, ey = 220f;
            ImpellerRenderBackend.NormalizeLinearGradientEndpointsForImpeller(ref sx, ref sy, ref ex, ref ey);
            Assert.Equal(sx, ex);
            Assert.Equal(20f, sy);
            Assert.Equal(220f, ey);
        }

        // Genuinely diagonal gradients beyond epsilon remain untouched
        {
            float sx = 20f, sy = 40f, ex = 220f, ey = 40.01f;
            ImpellerRenderBackend.NormalizeLinearGradientEndpointsForImpeller(ref sx, ref sy, ref ex, ref ey);
            Assert.Equal(20f, sx);
            Assert.Equal(40f, sy);
            Assert.Equal(220f, ex);
            Assert.Equal(40.01f, ey);
        }

        // Degenerate zero-length endpoints become non-degenerate exact-vertical endpoints
        {
            float sx = 50f, sy = 60f, ex = 50.0001f, ey = 60.0001f;
            ImpellerRenderBackend.NormalizeLinearGradientEndpointsForImpeller(ref sx, ref sy, ref ex, ref ey);
            Assert.Equal(sx, ex);
            Assert.True(MathF.Abs(ey - sy) > 1e-3f);
        }
    }
}

[Collection(nameof(AllocationTestGroup))]
public sealed class RenderShadowGradientZeroAllocTests(ITestOutputHelper output)
{
    private sealed class CountingBackend : IRenderBackend
    {
        public int Commands { get; private set; }
        public string BackendName => nameof(CountingBackend);
        public RenderExecutionMode ExecutionMode => RenderExecutionMode.SingleThreaded;
        public void SubmitFrame(DisplayList displayList, float viewportWidth, float viewportHeight, float scaleFactor)
            => Commands += displayList.CommandCount;
        public GpuCacheStats GetCacheStats() => new(BackendName, 0, 0, 0, 0);
        public void Dispose() { }
    }

    [Fact]
    public void TickFrame_WithBoxShadowsAndLinearRadialGradients_SteadyStateAllocatesZeroBytes()
    {
        var arena = new NodeArena();
        var root = arena.CreateNode(ElementTag.Root, "Root");
        var cardLinear = arena.CreateNode(ElementTag.Div, "LinearCard");
        var cardRadial = arena.CreateNode(ElementTag.Div, "RadialCard");
        var cardStyled = arena.CreateNode(ElementTag.Div, "StyledShadowCard");
        arena.AppendChild(root, cardLinear);
        arena.AppendChild(root, cardRadial);
        arena.AppendChild(root, cardStyled);

        arena.GetLayoutSpec(root) = new NodeLayoutSpec { Padding = EdgeInsets.All(16f), Gap = 12f };
        arena.GetLayoutSpec(cardLinear) = new NodeLayoutSpec { HasExplicitWidth = true, Width = 240f, HasExplicitHeight = true, Height = 80f };
        arena.GetVisualStyle(cardLinear).BorderRadius = 12f;
        arena.GetLayoutSpec(cardRadial) = new NodeLayoutSpec { HasExplicitWidth = true, Width = 120f, HasExplicitHeight = true, Height = 120f };
        arena.GetVisualStyle(cardRadial).BorderRadius = 60f;

        var styledClass = CssAtomRegistry.Intern("zero-alloc-shadow-card");
        arena.ToggleClass(cardStyled, styledClass, true);
        var theme = ThemeEngine.Resolve(new ThemeConfig { Algorithms = [ThemeAlgorithm.Default] });
        var sheet = new StyleSheetBuilder(0);
        sheet.Rule(styledClass)
            .Width(200f)
            .Height(70f)
            .Background(ColorRgba.FromHex("#FFFFFF"))
            .BorderRadius(8f)
            .BoxShadow(theme.Alias.BoxShadow);
        StyleResolver.AddGlobalStyleSheet(arena, sheet.Build());
        StyleResolver.ResolveTree(arena, root);

        using var backend = new CountingBackend();
        var pipeline = new RenderFramePipeline(arena, new ReactiveScheduler(), new FlexLayoutEngine(), backend);
        pipeline.SetNodeBoxShadows(cardLinear,
        [
            new BoxShadowEffect(0f, 8f, 20f, 0f, 0x601677FFu, Inset: false),
            new BoxShadowEffect(0f, 2f, 6f, 0f, 0x50000000u, Inset: true)
        ]);
        pipeline.SetNodeBackgroundGradient(cardLinear, LinearGradientBrush.Parse("linear-gradient(135deg, #1677FF, #722ED1, #EB2F96)"));
        pipeline.SetNodeBackgroundGradient(cardRadial, RadialGradientBrush.Parse("radial-gradient(circle at 30% 30%, #FFFFFF, #1677FF, #002C8C)"));

        var first = pipeline.TickFrame(root, 800f, 600f);
        Assert.False(first.Skipped);
        Assert.True(first.DrawCommands >= 8);

        for (var i = 0; i < 64; i++)
        {
            pipeline.RequestFrame();
            _ = pipeline.TickFrame(root, 800f, 600f);
        }

        var g0Before = GC.CollectionCount(0);
        var g1Before = GC.CollectionCount(1);
        var g2Before = GC.CollectionCount(2);
        var bytesBefore = GC.GetAllocatedBytesForCurrentThread();
        long peakFrameBytes = 0;
        const int frames = 200;
        for (var i = 0; i < frames; i++)
        {
            pipeline.RequestFrame();
            var m = pipeline.TickFrame(root, 800f, 600f);
            peakFrameBytes = Math.Max(peakFrameBytes, m.ManagedAllocatedBytesDelta);
        }
        var totalBytes = GC.GetAllocatedBytesForCurrentThread() - bytesBefore;
        var g0 = GC.CollectionCount(0) - g0Before;
        var g1 = GC.CollectionCount(1) - g1Before;
        var g2 = GC.CollectionCount(2) - g2Before;

        output.WriteLine($"Effects steady repaint ({frames} frames): total={totalBytes} B, peak={peakFrameBytes} B/frame, GC=({g0}/{g1}/{g2})");
        Assert.Equal(0L, totalBytes);
        Assert.Equal(0L, peakFrameBytes);
        Assert.Equal(0, g0);
        Assert.Equal(0, g1);
        Assert.Equal(0, g2);
    }
}
