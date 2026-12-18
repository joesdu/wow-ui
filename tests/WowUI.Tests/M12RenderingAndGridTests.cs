using System.Numerics;
using WowUI.Core;
using WowUI.Layout;
using WowUI.Reactive;
using WowUI.Rendering.Abstractions;
using WowUI.Rendering.Impeller;
using WowUI.Style;
using Xunit;

namespace WowUI.Tests;

/// <summary>
/// Regression tests for M12-03 (P1 stacking order, deferred fixed sorting, SaveLayer transform bounds,
/// Impeller UTF-8 DidExceedMaxLines &amp; concurrency safety, CSS Grid L1 &amp; numeric sanitization).
/// </summary>
public sealed class M12RenderingAndGridTests
{
    private sealed class RecordingBackend : IRenderBackend
    {
        public string BackendName => nameof(RecordingBackend);
        public RenderExecutionMode ExecutionMode => RenderExecutionMode.SingleThreaded;
        public DisplayList LastList { get; } = new();

        public void SubmitFrame(DisplayList displayList, float viewportWidth, float viewportHeight, float scaleFactor)
            => LastList.CopyFrom(displayList);

        public GpuCacheStats GetCacheStats() => new(BackendName, 0, 0, 0, 0);
        public void Dispose() { }
    }

    [Fact]
    public void RenderFramePipeline_PromotesPositiveZFromNonStackingContext_AndSortsDeferredFixedBelowOverlays()
    {
        var arena = new NodeArena();
        var scheduler = new ReactiveScheduler();
        var layout = new FlexLayoutEngine();
        var backend = new RecordingBackend();
        var pipeline = new RenderFramePipeline(arena, scheduler, layout, backend);

        var root = arena.CreateNode(ElementTag.Root, "Root");

        // Non-stacking-context container A holds a positive z-index=999 popup.
        var containerA = arena.CreateNode(ElementTag.Div, "ContainerA");
        arena.GetLayoutSpec(containerA) = new NodeLayoutSpec { HasExplicitWidth = true, HasExplicitHeight = true, Width = 100f, Height = 50f };
        arena.GetVisualStyle(containerA).BackgroundRgba = 0xFF111111u;

        var popupInA = arena.CreateNode(ElementTag.Div, "Popup999");
        arena.GetLayoutSpec(popupInA) = new NodeLayoutSpec { HasExplicitWidth = true, HasExplicitHeight = true, Width = 80f, Height = 80f };
        arena.GetVisualStyle(popupInA).BackgroundRgba = 0xFF999999u;
        LayoutStyleTable.SetStyle(arena, popupInA, new ExtendedLayoutStyle
        {
            Position = PositionType.Absolute,
            HasZIndex = true,
            ZIndex = 999
        });
        arena.AppendChild(containerA, popupInA);

        // Subsequent sibling B (no z-index) must paint BEFORE Popup999.
        var containerB = arena.CreateNode(ElementTag.Div, "ContainerB");
        arena.GetLayoutSpec(containerB) = new NodeLayoutSpec { HasExplicitWidth = true, HasExplicitHeight = true, Width = 100f, Height = 50f };
        arena.GetVisualStyle(containerB).BackgroundRgba = 0xFF222222u;

        // Scrolled container inside a z=20 wrapper producing a deferred fixed node with z=5.
        var z20Wrapper = arena.CreateNode(ElementTag.Div, "Z20Wrapper");
        arena.GetLayoutSpec(z20Wrapper) = new NodeLayoutSpec { HasExplicitWidth = true, HasExplicitHeight = true, Width = 100f, Height = 50f };
        LayoutStyleTable.SetStyle(arena, z20Wrapper, new ExtendedLayoutStyle { HasZIndex = true, ZIndex = 20 });

        var scroller = arena.CreateNode(ElementTag.Div, "Scroller");
        arena.GetLayoutSpec(scroller) = new NodeLayoutSpec { HasExplicitWidth = true, HasExplicitHeight = true, Width = 100f, Height = 50f };
        LayoutStyleTable.SetStyle(arena, scroller, new ExtendedLayoutStyle { OverflowY = OverflowMode.Scroll });

        var fixedZ5 = arena.CreateNode(ElementTag.Div, "FixedZ5");
        arena.GetLayoutSpec(fixedZ5) = new NodeLayoutSpec { HasExplicitWidth = true, HasExplicitHeight = true, Width = 40f, Height = 40f };
        arena.GetVisualStyle(fixedZ5).BackgroundRgba = 0xFF555555u;
        LayoutStyleTable.SetStyle(arena, fixedZ5, new ExtendedLayoutStyle { Position = PositionType.Fixed, HasZIndex = true, ZIndex = 5 });
        arena.AppendChild(scroller, fixedZ5);
        arena.AppendChild(z20Wrapper, scroller);

        // Root overlay z=1000 must paint AFTER both Popup999 and FixedZ5!
        var overlay1000 = arena.CreateNode(ElementTag.Div, "Overlay1000");
        arena.GetLayoutSpec(overlay1000) = new NodeLayoutSpec { HasExplicitWidth = true, HasExplicitHeight = true, Width = 100f, Height = 100f };
        arena.GetVisualStyle(overlay1000).BackgroundRgba = 0xFFAAAAAAu;
        LayoutStyleTable.SetStyle(arena, overlay1000, new ExtendedLayoutStyle { Position = PositionType.Fixed, HasZIndex = true, ZIndex = 1000 });

        arena.AppendChild(root, containerA);
        arena.AppendChild(root, containerB);
        arena.AppendChild(root, z20Wrapper);
        arena.AppendChild(root, overlay1000);

        _ = pipeline.TickFrame(root, 400f, 300f);

        var drawColors = backend.LastList.Commands
            .Where(c => c.Kind is DisplayListCommandKind.DrawRect or DisplayListCommandKind.DrawRRect)
            .Select(c => c.ColorRgba)
            .ToList();

        var idxA = drawColors.IndexOf(0xFF111111u);
        var idxB = drawColors.IndexOf(0xFF222222u);
        var idxFixed5 = drawColors.IndexOf(0xFF555555u);
        var idxPopup999 = drawColors.IndexOf(0xFF999999u);
        var idxOverlay1000 = drawColors.IndexOf(0xFFAAAAAAu);

        Assert.True(idxA >= 0 && idxB > idxA, "ContainerB must paint after ContainerA.");
        Assert.True(idxPopup999 > idxB, "Popup999 promoted from non-stacking-context ContainerA must paint ABOVE ContainerB.");
        Assert.True(idxOverlay1000 > idxPopup999, "Overlay1000 must paint ABOVE Popup999.");
        Assert.True(idxOverlay1000 > idxFixed5, "Overlay1000 must paint ABOVE deferred FixedZ5 from z=20 subtree.");
    }

    [Fact]
    public void RenderFramePipeline_HitTestTextCaretStopsAtFixed_SaveLayerPropagatesMatrix_AndTextStyleMarksLayoutDirty()
    {
        var arena = new NodeArena();
        var scheduler = new ReactiveScheduler();
        var layout = new FlexLayoutEngine();
        var backend = new RecordingBackend();
        var pipeline = new RenderFramePipeline(arena, scheduler, layout, backend);

        var root = arena.CreateNode(ElementTag.Root, "Root");
        var scroller = arena.CreateNode(ElementTag.Div, "Scroller");
        arena.GetLayoutSpec(scroller) = new NodeLayoutSpec { HasExplicitWidth = true, HasExplicitHeight = true, Width = 300f, Height = 200f };
        LayoutStyleTable.SetStyle(arena, scroller, new ExtendedLayoutStyle { OverflowY = OverflowMode.Scroll });

        var fixedInput = arena.CreateNode(ElementTag.Input, "FixedInput");
        arena.SetText(fixedInput, "ABCDEF");
        arena.GetLayoutSpec(fixedInput) = new NodeLayoutSpec { HasExplicitWidth = true, HasExplicitHeight = true, Width = 120f, Height = 30f };
        LayoutStyleTable.SetStyle(arena, fixedInput, new ExtendedLayoutStyle
        {
            Position = PositionType.Fixed,
            InsetLeft = LayoutLength.Px(10f),
            InsetTop = LayoutLength.Px(20f)
        });
        arena.AppendChild(scroller, fixedInput);
        arena.AppendChild(root, scroller);

        _ = pipeline.TickFrame(root, 400f, 300f);
        LayoutStyleTable.SetScrollOffset(arena, scroller, 0f, 500f);

        // Clicking near the start vs end of the fixed input (at viewport Y=30, unaffected by scroller's 500px scroll).
        var startIdx = pipeline.HitTestTextCaret(fixedInput, viewportX: 11f, viewportY: 30f);
        var endIdx = pipeline.HitTestTextCaret(fixedInput, viewportX: 120f, viewportY: 30f);
        Assert.Equal(0, startIdx);
        Assert.Equal(6, endIdx);

        // SetNodeTextStyle must mark both Layout and Paint dirty.
        arena.ClearDirty(fixedInput, DirtyFlags.All);
        pipeline.SetNodeTextStyle(fixedInput, new TextParagraphStyle { MaxLines = 1, FontWeight = 700 });
        Assert.True((arena.GetDirty(fixedInput) & (DirtyFlags.Layout | DirtyFlags.Paint)) == (DirtyFlags.Layout | DirtyFlags.Paint));

        // SaveLayer bounds must propagate parent rotation/scale matrix to grandchildren.
        var translucent = arena.CreateNode(ElementTag.Div, "Translucent");
        arena.GetVisualStyle(translucent).Opacity = 0.5f;
        arena.GetLayoutSpec(translucent) = new NodeLayoutSpec { HasExplicitWidth = true, HasExplicitHeight = true, Width = 40f, Height = 40f };
        var scaledParent = arena.CreateNode(ElementTag.Div, "ScaledParent");
        arena.GetLayoutSpec(scaledParent) = new NodeLayoutSpec { HasExplicitWidth = true, HasExplicitHeight = true, Width = 40f, Height = 40f };
        var grandchild = arena.CreateNode(ElementTag.Div, "Grandchild");
        arena.GetLayoutSpec(grandchild) = new NodeLayoutSpec { HasExplicitWidth = true, HasExplicitHeight = true, Width = 100f, Height = 20f };
        arena.AppendChild(scaledParent, grandchild);
        arena.AppendChild(translucent, scaledParent);
        arena.AppendChild(root, translucent);
        pipeline.SetNodeTransform(scaledParent, Matrix3x2.CreateScale(3f, 3f), originXRatio: 0f, originYRatio: 0f);

        _ = pipeline.TickFrame(root, 400f, 300f);
        var saveCmd = Assert.Single(backend.LastList.Commands, c => c.Kind == DisplayListCommandKind.PushSaveLayer);
        Assert.True(saveCmd.Rect.Width >= 290f, $"Expected SaveLayer bounds to cover 3x scaled grandchild (~300px), got {saveCmd.Rect.Width}");
    }

    [Fact]
    public void GridLayout_DistributesMixedCappedAndAutoSpansEqually_AndResolvesAbsoluteAutoLineBounds()
    {
        var arena = new NodeArena();
        var engine = new FlexLayoutEngine();

        // 1. Spanning item across [minmax(auto, 300px), auto] distributes extra width equally (100px each, not 200+0).
        var grid = arena.CreateNode(ElementTag.Root, "GridSpan");
        ref var gridExt = ref LayoutStyleTable.Edit(arena, grid);
        gridExt.Display = LayoutDisplayMode.Grid;
        gridExt.SetGridTemplateColumns("minmax(auto, 300px) auto");
        gridExt.SetGridTemplateRows("auto auto");

        var spanItem = arena.CreateNode(ElementTag.Div, "Span200");
        arena.GetLayoutSpec(spanItem) = new NodeLayoutSpec { HasExplicitWidth = true, HasExplicitHeight = true, Width = 200f, Height = 30f };
        ref var spanExt = ref LayoutStyleTable.Edit(arena, spanItem);
        spanExt.SetGridColumn("1 / span 2");
        spanExt.SetGridRow("1 / span 1");

        var col0Probe = arena.CreateNode(ElementTag.Div, "Col0Probe");
        arena.GetLayoutSpec(col0Probe) = new NodeLayoutSpec { HasExplicitHeight = true, Height = 20f };
        var col1Probe = arena.CreateNode(ElementTag.Div, "Col1Probe");
        arena.GetLayoutSpec(col1Probe) = new NodeLayoutSpec { HasExplicitHeight = true, Height = 20f };

        arena.AppendChild(grid, spanItem);
        arena.AppendChild(grid, col0Probe);
        arena.AppendChild(grid, col1Probe);

        engine.ComputeLayout(arena, grid, 200f, 200f);
        Assert.Equal(100f, arena.GetBoxModel(col0Probe).BorderBox.Width, precision: 2);
        Assert.Equal(100f, arena.GetBoxModel(col1Probe).BorderBox.Width, precision: 2);

        // 2. Absolute grid item with grid-column: auto / 1 ends at grid line 1 (padding-left -> content-left, not line 2).
        var absGrid = arena.CreateNode(ElementTag.Root, "AbsGrid");
        arena.GetLayoutSpec(absGrid) = new NodeLayoutSpec
        {
            HasExplicitWidth = true,
            HasExplicitHeight = true,
            Width = 300f,
            Height = 100f,
            Padding = new EdgeInsets(0f, 20f, 0f, 20f)
        };
        ref var absGridExt = ref LayoutStyleTable.Edit(arena, absGrid);
        absGridExt.Display = LayoutDisplayMode.Grid;
        absGridExt.Position = PositionType.Relative;
        absGridExt.SetGridTemplateColumns("80px 80px");
        absGridExt.SetGridTemplateRows("100px");

        var absToLine1 = arena.CreateNode(ElementTag.Div, "AbsToLine1");
        ref var absExt = ref LayoutStyleTable.Edit(arena, absToLine1);
        absExt.Position = PositionType.Absolute;
        absExt.InsetLeft = LayoutLength.Px(0f);
        absExt.InsetRight = LayoutLength.Px(0f);
        absExt.InsetTop = LayoutLength.Px(0f);
        absExt.InsetBottom = LayoutLength.Px(0f);
        absExt.SetGridColumn("auto / 1");
        arena.AppendChild(absGrid, absToLine1);

        engine.ComputeLayout(arena, absGrid, 300f, 100f);
        var absBox = arena.GetBoxModel(absToLine1).BorderBox;
        Assert.Equal(0f, absBox.X, precision: 2);
        Assert.Equal(20f, absBox.Width, precision: 2); // padding-left (0) to line 1 (20), NOT line 2 (100)!
    }

    [Fact]
    public void NumericSanitization_RejectsNaNAndInfinityInLayoutGridAndVectorPaths()
    {
        Assert.False(LayoutLength.Px(float.NaN).TryResolve(100f, out _));
        Assert.False(LayoutLength.Px(float.PositiveInfinity).TryResolve(100f, out _));
        Assert.False(LayoutLength.Percent(float.NaN).TryResolve(100f, out _));
        Assert.Equal(0f, GridTrackSize.Px(float.NaN).Value);
        Assert.Equal(0f, GridTrackBreadth.Fr(float.PositiveInfinity).Value);

        // Negative viewport must not produce negative root sizes.
        var arena = new NodeArena();
        var root = arena.CreateNode(ElementTag.Root, "NegRoot");
        new FlexLayoutEngine().ComputeLayout(arena, root, -100f, float.NaN);
        Assert.Equal(0f, arena.GetBoxModel(root).BorderBox.Width);
        Assert.Equal(0f, arena.GetBoxModel(root).BorderBox.Height);

        // Non-finite SVG numbers & circle arc angles produce safe finite paths.
        var overflowSvg = SvgPathParser.Parse("M 0 0 L 1e999 0 Z");
        for (var i = 0; i < overflowSvg.Points.Length; i++)
        {
            Assert.True(float.IsFinite(overflowSvg.Points[i]));
        }

        var nanArc = VectorPath.CreateCircleArc(10f, 10f, 20f, float.NaN, float.NaN);
        Assert.Equal(0, nanArc.VerbCount);
    }

    [Fact]
    public void ImpellerRenderBackend_HeadlessSurfaceResizeSequence_MaintainsConsistentState()
    {
        using var backend = new ImpellerRenderBackend(executionMode: RenderExecutionMode.DualThreadPipelined);
        var dl = new DisplayList();
        dl.DrawRect(new LayoutRect(0f, 0f, 100f, 100f), 0xFF1677FFu);

        backend.OnSurfaceChanged(800, 600, 1.5f);
        backend.SubmitFrame(dl, 533f, 400f, 1.5f);
        backend.OnSurfaceChanged(0, 0, 1.5f); // minimize
        backend.OnSurfaceChanged(1024, 768, 2.0f); // restore
        backend.SubmitFrame(dl, 512f, 384f, 2.0f);
        backend.Flush();

        Assert.False(backend.IsSurfaceMinimized);
        Assert.Equal(1024, backend.SurfacePhysicalWidth);
        Assert.Equal(768, backend.SurfacePhysicalHeight);
    }
}
