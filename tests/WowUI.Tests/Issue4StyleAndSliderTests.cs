using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using WowUI.AntDesign;
using WowUI.Compiler.Core;
using WowUI.Controls;
using WowUI.Core;
using WowUI.Layout;
using WowUI.Reactive;
using WowUI.Rendering.Abstractions;
using WowUI.Style;
using Xunit;

namespace WowUI.Tests;

/// <summary>
/// Regression tests for Issue #4:
/// 1. Single-side borders (border-top/right/bottom/left) in CssPropertyCatalog, WowUiCodeEmitter, StyleResolver, and RenderFramePipeline;
/// 2. CSS text-overflow: ellipsis, white-space: nowrap, and text-align wired into layout and TextParagraphStyle;
/// 3. CSS background: linear-gradient(...) / radial-gradient(...) (static &amp; Design Token interpolated) wired into DisplayList;
/// 4. AntSlider adaptive parent container width mode (TrackLengthPx = null).
/// </summary>
public sealed class Issue4StyleAndSliderTests
{
    private sealed class CaptureBackend : IRenderBackend
    {
        public DisplayList LastList { get; } = new();
        public string BackendName => nameof(CaptureBackend);
        public RenderExecutionMode ExecutionMode => RenderExecutionMode.SingleThreaded;
        public void SubmitFrame(DisplayList displayList, float viewportWidth, float viewportHeight, float scaleFactor)
            => LastList.CopyFrom(displayList);
        public GpuCacheStats GetCacheStats() => new(BackendName, 0, 0, 0, 0);
        public void Dispose() { }
    }

    [Fact]
    public void SingleSideBorders_DrawExactSideRects_AndUniformBordersKeepDrawBorderRRectFastPath()
    {
        var scheduler = new ReactiveScheduler();
        using var scope = scheduler.EnterScope();
        var arena = new NodeArena();
        var root = arena.CreateNode(ElementTag.Root, "Root");
        var sidebar = arena.CreateNode(ElementTag.Div, "Sidebar");
        var header = arena.CreateNode(ElementTag.Div, "Header");
        var uniformCard = arena.CreateNode(ElementTag.Div, "UniformCard");
        arena.AppendChild(root, sidebar);
        arena.AppendChild(root, header);
        arena.AppendChild(root, uniformCard);

        arena.ToggleClass(sidebar, CssAtomRegistry.Intern("sidebar"), true);
        arena.ToggleClass(header, CssAtomRegistry.Intern("header"), true);
        arena.ToggleClass(uniformCard, CssAtomRegistry.Intern("uniform"), true);

        var splitColor = ColorRgba.FromHex("#E5E7EB");
        var topAccent = ColorRgba.FromHex("#1677FF");
        var bottomAccent = ColorRgba.FromHex("#52C41A");

        var css = new StyleSheetBuilder(0);
        css.Rule(".sidebar").Width(200f).Height(400f).BorderRight(1f, splitColor);
        css.Rule(".header").Width(400f).Height(60f).BorderTop(2f, topAccent).BorderBottom(3f, bottomAccent);
        css.Rule(".uniform").Width(120f).Height(80f).Border(1f, splitColor).BorderRadius(8f);
        var sheet = css.Build();

        StyleResolver.AddGlobalStyleSheet(arena, sheet);
        StyleResolver.ResolveTree(arena, root);

        var backend = new CaptureBackend();
        var pipeline = new RenderFramePipeline(arena, scheduler, new FlexLayoutEngine(), backend);
        pipeline.TickFrame(root, 800f, 600f);

        // Sidebar: only right 1px border (Top/Bottom/Left == 0), rendered as 1px wide DrawRect at right edge!
        var sbBox = arena.GetBoxModel(sidebar);
        Assert.Equal(new EdgeInsets(0f, 1f, 0f, 0f), sbBox.Border);
        Assert.Contains(backend.LastList.Commands, c =>
            c.Kind == DisplayListCommandKind.DrawRect
            && c.ColorRgba == splitColor.Packed
            && MathF.Abs(c.Rect.X - (sbBox.BorderBox.Right - 1f)) < 0.01f
            && MathF.Abs(c.Rect.Width - 1f) < 0.01f
            && MathF.Abs(c.Rect.Height - 400f) < 0.01f);

        // Header: independent top (2px blue) and bottom (3px green) borders with distinct per-side colors!
        var hdrBox = arena.GetBoxModel(header);
        Assert.Equal(new EdgeInsets(2f, 0f, 3f, 0f), hdrBox.Border);
        Assert.Contains(backend.LastList.Commands, c =>
            c.Kind == DisplayListCommandKind.DrawRect
            && c.ColorRgba == topAccent.Packed
            && MathF.Abs(c.Rect.Height - 2f) < 0.01f);
        Assert.Contains(backend.LastList.Commands, c =>
            c.Kind == DisplayListCommandKind.DrawRect
            && c.ColorRgba == bottomAccent.Packed
            && MathF.Abs(c.Rect.Height - 3f) < 0.01f);

        // Uniform 4-side border still uses DrawBorderRRect fast path!
        Assert.Contains(backend.LastList.Commands, c =>
            c.Kind == DisplayListCommandKind.DrawBorderRRect
            && c.ColorRgba == splitColor.Packed
            && MathF.Abs(c.Radius - 8f) < 0.01f
            && MathF.Abs(c.StrokeWidth - 1f) < 0.01f);
    }

    [Fact]
    public void CssTextOverflowWhiteSpaceAndTextAlign_FlowIntoLayoutAndTextParagraphStyle()
    {
        var scheduler = new ReactiveScheduler();
        using var scope = scheduler.EnterScope();
        var arena = new NodeArena();
        var root = arena.CreateNode(ElementTag.Root, "Root");
        var container = arena.CreateNode(ElementTag.Div, "Container");
        var title = arena.CreateNode(ElementTag.Text, "TrackTitle");
        var inheritedRight = arena.CreateNode(ElementTag.Text, "Duration");
        arena.AppendChild(root, container);
        arena.AppendChild(container, title);
        arena.AppendChild(container, inheritedRight);

        arena.SetText(title, "A very long song title that would definitely wrap across multiple lines without nowrap ellipsis");
        arena.SetText(inheritedRight, "04:28");

        arena.ToggleClass(container, CssAtomRegistry.Intern("row"), true);
        arena.ToggleClass(title, CssAtomRegistry.Intern("track-title"), true);

        var css = new StyleSheetBuilder(0);
        css.Rule(".row").Width(160f).TextAlignRight();
        css.Rule(".track-title").Width(120f).WhiteSpaceNoWrap().TextOverflowEllipsis().TextAlignCenter();
        var sheet = css.Build();

        StyleResolver.AddGlobalStyleSheet(arena, sheet);
        StyleResolver.ResolveTree(arena, root);

        var backend = new CaptureBackend();
        var layout = new FlexLayoutEngine();
        var pipeline = new RenderFramePipeline(arena, scheduler, layout, backend);
        pipeline.TickFrame(root, 400f, 300f);

        // Title stays single-line height (not multi-line wrapped!) and emits MaxLines=1, Ellipsis="…", Alignment=Center
        var titleBox = arena.GetBoxModel(title).BorderBox;
        var singleLineHeight = EstimatedTextMeasurer.Instance.Measure(new TextMeasureRequest("A", 14f)).Height;
        Assert.Equal(singleLineHeight, titleBox.Height, precision: 1);

        var titleCmd = Assert.Single(backend.LastList.Commands, c =>
            c.Kind == DisplayListCommandKind.DrawText && c.Text is not null && c.Text.StartsWith("A very long", StringComparison.Ordinal));
        Assert.NotNull(titleCmd.TextStyle);
        Assert.Equal(1u, titleCmd.TextStyle!.MaxLines);
        Assert.Equal("…", titleCmd.TextStyle.Ellipsis);
        Assert.Equal(TextAlignment.Center, titleCmd.TextStyle.Alignment);

        // Inherited text-align: right propagates from .row container to child <text>
        var durCmd = Assert.Single(backend.LastList.Commands, c =>
            c.Kind == DisplayListCommandKind.DrawText && c.Text == "04:28");
        Assert.NotNull(durCmd.TextStyle);
        Assert.Equal(TextAlignment.Right, durCmd.TextStyle!.Alignment);
    }

    [Fact]
    public void CssLinearAndRadialGradients_RenderIntoDisplayList_AndOverrideCleanlyWithSolidBackground()
    {
        var scheduler = new ReactiveScheduler();
        using var scope = scheduler.EnterScope();
        var arena = new NodeArena();
        var root = arena.CreateNode(ElementTag.Root, "Root");
        var linearBanner = arena.CreateNode(ElementTag.Div, "LinearBanner");
        var radialBadge = arena.CreateNode(ElementTag.Div, "RadialBadge");
        arena.AppendChild(root, linearBanner);
        arena.AppendChild(root, radialBadge);

        arena.ToggleClass(linearBanner, CssAtomRegistry.Intern("hero"), true);
        arena.ToggleClass(radialBadge, CssAtomRegistry.Intern("orb"), true);

        var css = new StyleSheetBuilder(0);
        css.Rule(".hero").Width(320f).Height(120f).BorderRadius(12f)
           .BackgroundGradient("linear-gradient(135deg, #1677FF, #722ED1)");
        css.Rule(".orb").Width(80f).Height(80f).BorderRadius(40f)
           .BackgroundGradient("radial-gradient(circle at center, #52C41A 0%, #13C2C2 100%)");
        var sheet = css.Build();

        StyleResolver.AddGlobalStyleSheet(arena, sheet);
        StyleResolver.ResolveTree(arena, root);

        var backend = new CaptureBackend();
        var pipeline = new RenderFramePipeline(arena, scheduler, new FlexLayoutEngine(), backend);
        pipeline.TickFrame(root, 640f, 480f);

        Assert.Contains(backend.LastList.Commands, c =>
            c.Kind == DisplayListCommandKind.DrawLinearGradientRRect && c.Gradient is LinearGradientBrush);
        Assert.Contains(backend.LastList.Commands, c =>
            c.Kind == DisplayListCommandKind.DrawRadialGradientRRect && c.Gradient is RadialGradientBrush);

        // Inline solid background clears the CSS gradient cleanly
        StyleResolver.SetInlineStyle(arena, linearBanner, new StyleDeclaration { Background = ColorRgba.FromHex("#111111") });
        StyleResolver.ResolveTree(arena, root);
        pipeline.RequestFrame();
        pipeline.TickFrame(root, 640f, 480f);

        Assert.DoesNotContain(backend.LastList.Commands, c => c.Kind == DisplayListCommandKind.DrawLinearGradientRRect);
    }

    [Fact]
    public void WowUiCompiler_ParsesValidatesAndCompilesSingleSideBordersTextOverflowAndTokenGradients()
    {
        const string source = """
            @namespace Probe.Issue4;

            @component PlayerRow {
              return (
                <div class="row">
                  <div class="banner" />
                  <text class="title">Long Track Title</text>
                </div>
              );
            }

            <style scoped lang="less" token="AliasToken">
            .row {
              flex-direction: row;
              border-right: 1px solid {token.ColorSplit};
              border-bottom: 2px solid #E5E7EB;
              text-align: left;
            }
            .banner {
              width: 240px;
              height: 80px;
              background: linear-gradient(135deg, {token.ColorPrimary}, {token.ColorPrimaryHover});
            }
            .title {
              white-space: nowrap;
              text-overflow: ellipsis;
              text-align: right;
            }
            </style>
            """;

        var doc = WowUiParser.Parse("PlayerRow.wowui", source);
        Assert.Empty(doc.Diagnostics);

        var emitted = WowUiCodeEmitter.EmitComponentCode(doc);
        Assert.Contains(".BorderRight(1f, token.ColorSplit)", emitted, StringComparison.Ordinal);
        Assert.Contains(".BorderBottom(2f, ColorRgba.FromHex(\"#E5E7EB\"))", emitted, StringComparison.Ordinal);
        Assert.Contains(".BackgroundGradient($\"linear-gradient(135deg, {(global::WowUI.Style.CssValueFormatter.FormatColor(token.ColorPrimary))}, {(global::WowUI.Style.CssValueFormatter.FormatColor(token.ColorPrimaryHover))})\")", emitted, StringComparison.Ordinal);
        Assert.Contains(".WhiteSpace(global::WowUI.Style.CssWhiteSpace.NoWrap)", emitted, StringComparison.Ordinal);
        Assert.Contains(".TextOverflow(global::WowUI.Style.CssTextOverflow.Ellipsis)", emitted, StringComparison.Ordinal);
        Assert.Contains(".TextAlign(global::WowUI.Style.CssTextAlign.Right)", emitted, StringComparison.Ordinal);

        // Compile emitted C# with Roslyn to guarantee 0 compile errors
        var refs = new[]
        {
            typeof(object).Assembly.Location,
            typeof(Console).Assembly.Location,
            typeof(System.Runtime.GCSettings).Assembly.Location,
            typeof(WowComponent).Assembly.Location,
            typeof(Signal<>).Assembly.Location,
            typeof(StyleResolver).Assembly.Location,
            Path.Combine(Path.GetDirectoryName(typeof(object).Assembly.Location)!, "System.Runtime.dll")
        }.Distinct().Select(p => MetadataReference.CreateFromFile(p)).ToArray();

        var compilation = CSharpCompilation.Create(
            "Issue4CssCompileProbe",
            [CSharpSyntaxTree.ParseText(emitted)],
            refs,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, nullableContextOptions: NullableContextOptions.Enable));

        var errors = compilation.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error).ToArray();
        Assert.Empty(errors);
    }

    [Fact]
    public void AntSlider_AdaptiveParentWidth_AdaptsToContainerAndResize_AndSupportsFullWidthDragging()
    {
        var scheduler = new ReactiveScheduler();
        using var scope = scheduler.EnterScope();
        var arena = new NodeArena();
        var root = arena.CreateNode(ElementTag.Root, "Root");
        var container = arena.CreateNode(ElementTag.Div, "PlayerBar");
        arena.AppendChild(root, container);
        StyleResolver.SetInlineStyle(arena, container, new StyleDeclaration { IsFlexRow = true, Width = 600f, Height = 40f });

        var changedValues = new List<float>();
        using var slider = new AntSlider
        {
            Min = 0f,
            Max = 100f,
            DefaultValue = 25f,
            TrackLengthPx = null,
            OnChange = v => changedValues.Add(v)
        };
        slider.Mount(arena, container);
        var theme = ThemeEngine.Resolve();
        slider.ApplyTheme(arena, in theme, new StyleSheetCache());

        Assert.True(slider.IsAdaptiveLength);

        var layout = new FlexLayoutEngine();
        StyleResolver.ResolveTree(arena, root);
        layout.ComputeLayout(arena, root, 800f, 200f);

        // Rail stretches to container width minus .ant-slider horizontal padding (6px * 2 = 12px => 588px)
        var railBox600 = arena.GetBoxModel(slider.RailNode).BorderBox;
        Assert.Equal(588f, railBox600.Width, precision: 1);
        Assert.Equal(588f, slider.EffectiveTrackLengthPx, precision: 1);

        // Filled track reflects 25% of 588px = 147px
        var trackNode = arena.GetTopology(slider.RailNode).FirstChild;
        var trackBox = arena.GetBoxModel(trackNode).BorderBox;
        Assert.Equal(588f * 0.25f, trackBox.Width, precision: 1);

        // Dragging at 75% of the actual 588px adaptive rail sets value to 75
        var railVp = OverlayPositioner.ComputeNodeViewportRect(arena, slider.RailNode);
        arena.DispatchEvent(new RoutedEvent(EventKind.PointerDown, slider.SliderNode) { PointerId = 1, PointerX = railVp.X + railVp.Width * 0.75f });
        arena.DispatchEvent(new RoutedEvent(EventKind.PointerUp, slider.SliderNode) { PointerId = 1 });
        scheduler.FlushFrame();
        Assert.Equal(75f, slider.CurrentValue, precision: 1);
        Assert.Contains(75f, changedValues);

        // Resize parent container from 600px -> 1000px -> rail & 75% track adapt automatically on first layout pass!
        StyleResolver.SetInlineStyle(arena, container, new StyleDeclaration { IsFlexRow = true, Width = 1000f, Height = 40f });
        StyleResolver.ResolveTree(arena, root);
        layout.ComputeLayout(arena, root, 1200f, 200f);

        var railBox1000 = arena.GetBoxModel(slider.RailNode).BorderBox;
        Assert.Equal(988f, railBox1000.Width, precision: 1);
        Assert.Equal(988f * 0.75f, arena.GetBoxModel(trackNode).BorderBox.Width, precision: 1);

        // Dragging at 50% of the resized 988px rail sets value to 50
        var resizedVp = OverlayPositioner.ComputeNodeViewportRect(arena, slider.RailNode);
        arena.DispatchEvent(new RoutedEvent(EventKind.PointerDown, slider.SliderNode) { PointerId = 1, PointerX = resizedVp.X + resizedVp.Width * 0.5f });
        arena.DispatchEvent(new RoutedEvent(EventKind.PointerUp, slider.SliderNode) { PointerId = 1 });
        Assert.Equal(50f, slider.CurrentValue, precision: 1);

        slider.Unmount(arena);
    }
}
