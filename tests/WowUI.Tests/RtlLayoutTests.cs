using WowUI.AntDesign;
using WowUI.AntDesign.Mobile;
using WowUI.AntDesign.X;
using WowUI.ArcDesign;
using WowUI.Compiler.Core;
using WowUI.Controls;
using WowUI.Core;
using WowUI.HotReload;
using WowUI.LanguageServer;
using WowUI.Layout;
using WowUI.Reactive;
using WowUI.Rendering.Abstractions;
using WowUI.Style;
using Xunit;

namespace WowUI.Tests;

/// <summary>
/// M27-02 Part 2 test suite covering CSS <c>direction: rtl | ltr</c> inheritance &amp; runtime toggling,
/// Flexbox &amp; CSS Grid RTL layout geometry, positioned inset resolution, leaf text alignment,
/// <c>.wowui</c> compiler &amp; LSP support, HotReload evaluation, and provider RTL cascading.
/// </summary>
public sealed class RtlLayoutTests
{
    private sealed class RecordingRenderBackend : IRenderBackend
    {
        public List<DisplayListCommand> LastCommands { get; } = new();
        public string BackendName => "RtlTestRecordingBackend";
        public RenderExecutionMode ExecutionMode => RenderExecutionMode.SingleThreaded;
        public ITextMeasurer TextMeasurer => EstimatedTextMeasurer.Instance;

        public void SubmitFrame(DisplayList displayList, float viewportWidth, float viewportHeight, float scaleFactor)
        {
            LastCommands.Clear();
            for (var i = 0; i < displayList.Commands.Count; i++)
            {
                LastCommands.Add(displayList.Commands[i]);
            }
        }

        public GpuCacheStats GetCacheStats() => new(BackendName, 1, 0, 0, 0);
        public void Dispose() { }
    }

    private sealed class InlineRtlTestComponent(Signal<float> width) : DeclarativeComponent
    {
        protected override UiNode Render()
            => Ui.Div()
                .Style(s => s.Rtl())
                .StyleWhen(s => s.Width(width.Value))
                .Child(Ui.Text("RTL"));
    }

    private static NodeId CreateBox(
        NodeArena arena,
        NodeId parent,
        string name,
        float? width = null,
        float? height = null,
        EdgeInsets? margin = null,
        EdgeInsets? padding = null,
        bool isFlexRow = false)
    {
        var node = arena.CreateNode(ElementTag.Div, name);
        ref var spec = ref arena.GetLayoutSpec(node);
        spec.IsFlexRow = isFlexRow;
        spec.HasExplicitWidth = width.HasValue;
        spec.Width = width ?? 0f;
        spec.HasExplicitHeight = height.HasValue;
        spec.Height = height ?? 0f;
        spec.Margin = margin ?? EdgeInsets.Zero;
        spec.Padding = padding ?? EdgeInsets.Zero;
        if (!parent.IsNone)
        {
            arena.AppendChild(parent, node);
        }
        return node;
    }

    private static void AssertRect(LayoutRect actual, float x, float y, float w, float h)
    {
        Assert.Equal(x, actual.X, precision: 2);
        Assert.Equal(y, actual.Y, precision: 2);
        Assert.Equal(w, actual.Width, precision: 2);
        Assert.Equal(h, actual.Height, precision: 2);
    }

    // =========================================================================
    // 1. Style Inheritance, Overrides & Runtime Toggling (RTL <-> LTR)
    // =========================================================================

    [Fact]
    public void StyleDirection_InheritsAcrossSubtree_HonorsOverrides_AndTogglesBackToLtr()
    {
        var arena = new NodeArena();
        var root = arena.CreateNode(ElementTag.Root, "Root");
        var container = arena.CreateNode(ElementTag.Div, "Container");
        var mid = arena.CreateNode(ElementTag.Div, "Mid");
        var leaf = arena.CreateNode(ElementTag.Text, "Leaf");
        var overrideLtr = arena.CreateNode(ElementTag.Div, "OverrideLtr");
        var overrideChild = arena.CreateNode(ElementTag.Text, "OverrideChild");

        arena.AppendChild(root, container);
        arena.AppendChild(container, mid);
        arena.AppendChild(mid, leaf);
        arena.AppendChild(container, overrideLtr);
        arena.AppendChild(overrideLtr, overrideChild);

        var clsHost = CssAtomRegistry.Intern("m27-dir-host");
        var clsForceLtr = CssAtomRegistry.Intern("m27-force-ltr");
        arena.ToggleClass(container, clsHost, true);
        arena.ToggleClass(overrideLtr, clsForceLtr, true);
        StyleResolver.SetDataAttribute(arena, container, "data-dir", "rtl");

        var css = new StyleSheetBuilder(scopeId: 0);
        css.Rule(".m27-dir-host[data-dir=\"rtl\"]").DirectionRtl();
        css.Rule(".m27-dir-host[data-dir=\"ltr\"]").DirectionLtr();
        css.Rule(clsForceLtr).DirectionLtr();
        StyleResolver.AddGlobalStyleSheet(arena, css.Build());

        StyleResolver.ResolveTree(arena, root);

        Assert.Equal(LayoutDirection.Ltr, arena.GetLayoutSpec(root).Direction);
        Assert.Equal(LayoutDirection.Rtl, arena.GetLayoutSpec(container).Direction);
        Assert.Equal(LayoutDirection.Rtl, arena.GetLayoutSpec(mid).Direction);
        Assert.Equal(LayoutDirection.Rtl, arena.GetLayoutSpec(leaf).Direction);
        Assert.Equal(LayoutDirection.Rtl, StyleResolver.GetComputedStyle(arena, leaf).Direction);

        // Explicit child override stops RTL inheritance and propagates LTR to its descendants.
        Assert.Equal(LayoutDirection.Ltr, arena.GetLayoutSpec(overrideLtr).Direction);
        Assert.Equal(LayoutDirection.Ltr, arena.GetLayoutSpec(overrideChild).Direction);

        // Clear dirty flags so we can verify runtime toggling dirties Layout | Paint on descendants.
        arena.ClearDirty(container, DirtyFlags.All);
        arena.ClearDirty(mid, DirtyFlags.All);
        arena.ClearDirty(leaf, DirtyFlags.All);

        // Toggle data-dir back to ltr and incrementally resolve.
        StyleResolver.SetDataAttribute(arena, container, "data-dir", "ltr");
        var stats = StyleResolver.ResolveDirtyTree(arena, root);

        Assert.True((stats.Impact & StyleChangeImpact.LayoutAffecting) != 0);
        Assert.True((stats.Impact & StyleChangeImpact.PaintOnly) != 0);
        Assert.Equal(LayoutDirection.Ltr, arena.GetLayoutSpec(container).Direction);
        Assert.Equal(LayoutDirection.Ltr, arena.GetLayoutSpec(mid).Direction);
        Assert.Equal(LayoutDirection.Ltr, arena.GetLayoutSpec(leaf).Direction);
        Assert.True((arena.GetDirty(leaf) & DirtyFlags.Layout) != 0);
        Assert.True((arena.GetDirty(leaf) & DirtyFlags.Paint) != 0);

        // Inline override propagates RTL, child inline override forces LTR, and clearing child override reveals RTL.
        var inlineImpact = StyleResolver.SetInlineStyle(arena, container, new StyleDeclaration { Direction = LayoutDirection.Rtl });
        Assert.True((inlineImpact & (StyleChangeImpact.LayoutAffecting | StyleChangeImpact.PaintOnly))
            == (StyleChangeImpact.LayoutAffecting | StyleChangeImpact.PaintOnly));
        Assert.Equal(LayoutDirection.Rtl, arena.GetLayoutSpec(mid).Direction);
        Assert.Equal(LayoutDirection.Rtl, arena.GetLayoutSpec(leaf).Direction);

        StyleResolver.SetInlineStyle(arena, mid, new StyleDeclaration { Direction = LayoutDirection.Ltr });
        Assert.Equal(LayoutDirection.Ltr, arena.GetLayoutSpec(mid).Direction);
        Assert.Equal(LayoutDirection.Ltr, arena.GetLayoutSpec(leaf).Direction);

        StyleResolver.ClearInlineStyle(arena, mid);
        Assert.Equal(LayoutDirection.Rtl, arena.GetLayoutSpec(mid).Direction);
        Assert.Equal(LayoutDirection.Rtl, arena.GetLayoutSpec(leaf).Direction);
    }

    [Fact]
    public void InlineStyleBuilder_DirectionHelpersAndDeclarativeReactiveClone_PreserveDirection()
    {
        var decl = new StyleDeclaration();
        var builder = new InlineStyleBuilder(decl);
        builder.Rtl();
        Assert.True(decl.Direction.HasValue);
        Assert.Equal(LayoutDirection.Rtl, decl.Direction.Value);

        builder.Ltr();
        Assert.Equal(LayoutDirection.Ltr, decl.Direction.Value);

        builder.Direction(LayoutDirection.Rtl);
        Assert.Equal(LayoutDirection.Rtl, decl.Direction.Value);

        // Verify reactive StyleWhen clones static Direction via CloneStyleDeclaration.
        var scheduler = new ReactiveScheduler();
        using var scope = scheduler.EnterScope();
        var arena = new NodeArena();
        var root = arena.CreateNode(ElementTag.Root, "Root");
        var widthSignal = new Signal<float>(120f, scheduler);

        using var host = new InlineRtlTestComponent(widthSignal);
        host.Mount(arena, root);

        Assert.Equal(LayoutDirection.Rtl, arena.GetLayoutSpec(host.RootNode).Direction);
        Assert.Equal(120f, arena.GetLayoutSpec(host.RootNode).Width);

        widthSignal.Value = 240f;
        scheduler.FlushFrame();

        Assert.Equal(LayoutDirection.Rtl, arena.GetLayoutSpec(host.RootNode).Direction);
        Assert.Equal(240f, arena.GetLayoutSpec(host.RootNode).Width);
    }

    // =========================================================================
    // 2. Flexbox RTL Layout
    // =========================================================================

    [Fact]
    public void FlexRow_Rtl_ReversesMainAxisWithGapAndMargins_AndRowReverseCancelsRtl()
    {
        var arena = new NodeArena();
        var engine = new FlexLayoutEngine();
        var root = arena.CreateNode(ElementTag.Root, "Root");
        ref var rootSpec = ref arena.GetLayoutSpec(root);
        rootSpec.IsFlexRow = true;
        rootSpec.Gap = 10f;
        rootSpec.Direction = LayoutDirection.Rtl;

        var a = CreateBox(arena, root, "A", width: 80f, height: 40f, margin: new EdgeInsets(0f, 10f, 0f, 20f));
        var b = CreateBox(arena, root, "B", width: 60f, height: 40f);

        engine.ComputeLayout(arena, root, 300f, 100f);

        // RTL row: A starts at right edge with margin-right=10 -> x = 300 - (10 + 80) = 210.
        // Cursor advances by 10 + 80 + 20 (margin-left) + 10 (gap) = 120 -> B x = 300 - (120 + 60) = 120.
        AssertRect(arena.GetBoxModel(a).BorderBox, 210f, 0f, 80f, 40f);
        AssertRect(arena.GetBoxModel(b).BorderBox, 120f, 0f, 60f, 40f);

        // flex-direction: row-reverse + direction: rtl cancels reversal -> LTR flow.
        ref var rootExt = ref LayoutStyleTable.Edit(arena, root);
        rootExt.HasFlexDirection = true;
        rootExt.FlexDirection = FlexDirection.RowReverse;
        arena.MarkDirty(root, DirtyFlags.Layout);

        engine.ComputeLayout(arena, root, 300f, 100f);
        AssertRect(arena.GetBoxModel(a).BorderBox, 20f, 0f, 80f, 40f);
        AssertRect(arena.GetBoxModel(b).BorderBox, 120f, 0f, 60f, 40f);

        // Toggle back to flex-direction: row + direction: ltr -> standard LTR flow.
        LayoutStyleTable.Edit(arena, root).FlexDirection = FlexDirection.Row;
        arena.GetLayoutSpec(root).Direction = LayoutDirection.Ltr;
        arena.MarkDirty(root, DirtyFlags.Layout);

        engine.ComputeLayout(arena, root, 300f, 100f);
        AssertRect(arena.GetBoxModel(a).BorderBox, 20f, 0f, 80f, 40f);
        AssertRect(arena.GetBoxModel(b).BorderBox, 120f, 0f, 60f, 40f);
    }

    [Fact]
    public void FlexRow_Rtl_JustifyContentAndMainAxisAutoMargins()
    {
        var arena = new NodeArena();
        var engine = new FlexLayoutEngine();
        var root = arena.CreateNode(ElementTag.Root, "Root");
        ref var rootSpec = ref arena.GetLayoutSpec(root);
        rootSpec.IsFlexRow = true;
        rootSpec.Direction = LayoutDirection.Rtl;

        var a = CreateBox(arena, root, "A", width: 80f, height: 30f);
        var b = CreateBox(arena, root, "B", width: 60f, height: 30f);

        // Start: packed to right edge.
        LayoutStyleTable.Edit(arena, root).HasJustifyContent = true;
        LayoutStyleTable.Edit(arena, root).JustifyContent = JustifyContent.Start;
        engine.ComputeLayout(arena, root, 300f, 60f);
        AssertRect(arena.GetBoxModel(a).BorderBox, 220f, 0f, 80f, 30f);
        AssertRect(arena.GetBoxModel(b).BorderBox, 160f, 0f, 60f, 30f);

        // End: packed to left edge (inline-end in RTL).
        LayoutStyleTable.Edit(arena, root).JustifyContent = JustifyContent.End;
        arena.MarkDirty(root, DirtyFlags.Layout);
        engine.ComputeLayout(arena, root, 300f, 60f);
        AssertRect(arena.GetBoxModel(a).BorderBox, 60f, 0f, 80f, 30f);
        AssertRect(arena.GetBoxModel(b).BorderBox, 0f, 0f, 60f, 30f);

        // Center: centered horizontally with A still on right of B.
        LayoutStyleTable.Edit(arena, root).JustifyContent = JustifyContent.Center;
        arena.MarkDirty(root, DirtyFlags.Layout);
        engine.ComputeLayout(arena, root, 300f, 60f);
        AssertRect(arena.GetBoxModel(a).BorderBox, 140f, 0f, 80f, 30f);
        AssertRect(arena.GetBoxModel(b).BorderBox, 80f, 0f, 60f, 30f);

        // SpaceBetween: A pinned to right edge (220), B pinned to left edge (0).
        LayoutStyleTable.Edit(arena, root).JustifyContent = JustifyContent.SpaceBetween;
        arena.MarkDirty(root, DirtyFlags.Layout);
        engine.ComputeLayout(arena, root, 300f, 60f);
        AssertRect(arena.GetBoxModel(a).BorderBox, 220f, 0f, 80f, 30f);
        AssertRect(arena.GetBoxModel(b).BorderBox, 0f, 0f, 60f, 30f);

        // Auto margin: margin-left: auto on A pushes B to left edge while A stays on right.
        LayoutStyleTable.Edit(arena, root).JustifyContent = JustifyContent.Start;
        LayoutStyleTable.Edit(arena, a).AutoMargins = AutoMarginEdges.Left;
        arena.MarkDirty(root, DirtyFlags.Layout);
        engine.ComputeLayout(arena, root, 300f, 60f);
        AssertRect(arena.GetBoxModel(a).BorderBox, 220f, 0f, 80f, 30f);
        AssertRect(arena.GetBoxModel(b).BorderBox, 0f, 0f, 60f, 30f);

        // Auto margin: margin-right: auto on A pushes both A and B to left edge.
        LayoutStyleTable.Edit(arena, a).AutoMargins = AutoMarginEdges.Right;
        arena.MarkDirty(root, DirtyFlags.Layout);
        engine.ComputeLayout(arena, root, 300f, 60f);
        AssertRect(arena.GetBoxModel(a).BorderBox, 60f, 0f, 80f, 30f);
        AssertRect(arena.GetBoxModel(b).BorderBox, 0f, 0f, 60f, 30f);
    }

    [Fact]
    public void FlexRow_Rtl_WrapFlowsRightToLeftPerLine()
    {
        var arena = new NodeArena();
        var engine = new FlexLayoutEngine();
        var root = arena.CreateNode(ElementTag.Root, "Root");
        ref var rootSpec = ref arena.GetLayoutSpec(root);
        rootSpec.IsFlexRow = true;
        rootSpec.Direction = LayoutDirection.Rtl;

        ref var rootExt = ref LayoutStyleTable.Edit(arena, root);
        rootExt.FlexWrap = FlexWrap.Wrap;
        rootExt.AlignContent = AlignContent.Start;
        rootExt.HasColumnGap = true;
        rootExt.ColumnGap = 10f;
        rootExt.HasRowGap = true;
        rootExt.RowGap = 20f;

        var a = CreateBox(arena, root, "A", width: 90f, height: 40f);
        var b = CreateBox(arena, root, "B", width: 90f, height: 40f);
        var c = CreateBox(arena, root, "C", width: 90f, height: 40f);

        engine.ComputeLayout(arena, root, 200f, 120f);

        // Line 0: A on right (110), B to its left (10). Line 1: C starts at right (110), y = 60.
        AssertRect(arena.GetBoxModel(a).BorderBox, 110f, 0f, 90f, 40f);
        AssertRect(arena.GetBoxModel(b).BorderBox, 10f, 0f, 90f, 40f);
        AssertRect(arena.GetBoxModel(c).BorderBox, 110f, 60f, 90f, 40f);
    }

    [Fact]
    public void FlexColumn_Rtl_AlignItemsCrossWrapAndAutoMarginOverflow()
    {
        var arena = new NodeArena();
        var engine = new FlexLayoutEngine();
        var root = arena.CreateNode(ElementTag.Root, "Root");
        ref var rootSpec = ref arena.GetLayoutSpec(root);
        rootSpec.IsFlexRow = false;
        rootSpec.Direction = LayoutDirection.Rtl;

        var startItem = CreateBox(arena, root, "Start", width: 60f, height: 40f);
        LayoutStyleTable.Edit(arena, startItem).AlignSelf = AlignSelf.Start;

        var endItem = CreateBox(arena, root, "End", width: 60f, height: 40f);
        LayoutStyleTable.Edit(arena, endItem).AlignSelf = AlignSelf.End;

        var centerItem = CreateBox(arena, root, "Center", width: 60f, height: 40f);
        LayoutStyleTable.Edit(arena, centerItem).AlignSelf = AlignSelf.Center;

        var overflowItem = CreateBox(arena, root, "Overflow", width: 240f, height: 40f);
        LayoutStyleTable.Edit(arena, overflowItem).AutoMargins = AutoMarginEdges.Horizontal;

        engine.ComputeLayout(arena, root, 200f, 200f);

        // In RTL column: cross-start = right edge (x = 140), cross-end = left edge (x = 0), center = 70.
        AssertRect(arena.GetBoxModel(startItem).BorderBox, 140f, 0f, 60f, 40f);
        AssertRect(arena.GetBoxModel(endItem).BorderBox, 0f, 40f, 60f, 40f);
        AssertRect(arena.GetBoxModel(centerItem).BorderBox, 70f, 80f, 60f, 40f);
        // Overflowing horizontal auto margins in RTL column pin right edge to 200 and overflow left (x = -40).
        AssertRect(arena.GetBoxModel(overflowItem).BorderBox, -40f, 120f, 240f, 40f);

        // Wrapped column lines in RTL flow right-to-left; wrap-reverse in RTL flips back to left-to-right.
        var wrapArena = new NodeArena();
        var wrapRoot = wrapArena.CreateNode(ElementTag.Root, "WrapRoot");
        wrapArena.GetLayoutSpec(wrapRoot).Direction = LayoutDirection.Rtl;
        ref var wrapExt = ref LayoutStyleTable.Edit(wrapArena, wrapRoot);
        wrapExt.FlexWrap = FlexWrap.Wrap;
        wrapExt.AlignContent = AlignContent.Start;
        wrapExt.HasColumnGap = true;
        wrapExt.ColumnGap = 10f;

        var colA = CreateBox(wrapArena, wrapRoot, "ColA", width: 60f, height: 60f);
        var colB = CreateBox(wrapArena, wrapRoot, "ColB", width: 60f, height: 60f);

        engine.ComputeLayout(wrapArena, wrapRoot, 200f, 100f);
        AssertRect(wrapArena.GetBoxModel(colA).BorderBox, 140f, 0f, 60f, 60f);
        AssertRect(wrapArena.GetBoxModel(colB).BorderBox, 70f, 0f, 60f, 60f);

        LayoutStyleTable.Edit(wrapArena, wrapRoot).FlexWrap = FlexWrap.WrapReverse;
        wrapArena.MarkDirty(wrapRoot, DirtyFlags.Layout);
        engine.ComputeLayout(wrapArena, wrapRoot, 200f, 100f);
        AssertRect(wrapArena.GetBoxModel(colA).BorderBox, 0f, 0f, 60f, 60f);
        AssertRect(wrapArena.GetBoxModel(colB).BorderBox, 70f, 0f, 60f, 60f);
    }

    [Fact]
    public void Flex_Rtl_RelativeAndAbsoluteOverconstrainedInsetsAndStaticPosition()
    {
        var arena = new NodeArena();
        var engine = new FlexLayoutEngine();
        var root = arena.CreateNode(ElementTag.Root, "Root");
        ref var rootSpec = ref arena.GetLayoutSpec(root);
        rootSpec.IsFlexRow = true;
        rootSpec.Direction = LayoutDirection.Rtl;
        LayoutStyleTable.Edit(arena, root).Position = PositionType.Relative;

        // Relative child with both left & right: RTL honors right (-25) instead of left (+15).
        var relChild = CreateBox(arena, root, "Rel", width: 80f, height: 40f);
        ref var relExt = ref LayoutStyleTable.Edit(arena, relChild);
        relExt.Position = PositionType.Relative;
        relExt.InsetLeft = LayoutLength.Px(15f);
        relExt.InsetRight = LayoutLength.Px(25f);

        // Absolute child with over-constrained left + right + explicit width: RTL honors right (300 - 20 - 100 = 180).
        var absOver = CreateBox(arena, root, "AbsOver", width: 100f, height: 40f);
        ref var absOverExt = ref LayoutStyleTable.Edit(arena, absOver);
        absOverExt.Position = PositionType.Absolute;
        absOverExt.InsetLeft = LayoutLength.Px(10f);
        absOverExt.InsetRight = LayoutLength.Px(20f);
        absOverExt.InsetTop = LayoutLength.Px(60f);

        // Absolute child with auto horizontal insets: static position starts at right edge in RTL row (300 - 60 = 240).
        var absStatic = CreateBox(arena, root, "AbsStatic", width: 60f, height: 40f);
        ref var absStaticExt = ref LayoutStyleTable.Edit(arena, absStatic);
        absStaticExt.Position = PositionType.Absolute;
        absStaticExt.InsetTop = LayoutLength.Px(120f);

        engine.ComputeLayout(arena, root, 300f, 200f);

        AssertRect(arena.GetBoxModel(relChild).BorderBox, 195f, 0f, 80f, 40f);
        AssertRect(arena.GetBoxModel(absOver).BorderBox, 180f, 60f, 100f, 40f);
        AssertRect(arena.GetBoxModel(absStatic).BorderBox, 240f, 120f, 60f, 40f);

        // Switch container to LTR -> relative honors left (+15), over-constrained absolute honors left (10), static starts at 0.
        arena.GetLayoutSpec(root).Direction = LayoutDirection.Ltr;
        arena.MarkDirty(root, DirtyFlags.Layout);

        engine.ComputeLayout(arena, root, 300f, 200f);

        AssertRect(arena.GetBoxModel(relChild).BorderBox, 15f, 0f, 80f, 40f);
        AssertRect(arena.GetBoxModel(absOver).BorderBox, 10f, 60f, 100f, 40f);
        AssertRect(arena.GetBoxModel(absStatic).BorderBox, 0f, 120f, 60f, 40f);

        // Also check static position inside an RTL column container (cross-start = right edge).
        arena.GetLayoutSpec(root).IsFlexRow = false;
        arena.GetLayoutSpec(root).Direction = LayoutDirection.Rtl;
        LayoutStyleTable.Edit(arena, root).HasAlignItems = true;
        LayoutStyleTable.Edit(arena, root).AlignItems = AlignItems.Start;
        arena.MarkDirty(root, DirtyFlags.Layout);

        engine.ComputeLayout(arena, root, 300f, 200f);
        AssertRect(arena.GetBoxModel(absStatic).BorderBox, 240f, 120f, 60f, 40f);
    }

    // =========================================================================
    // 3. CSS Grid RTL Layout
    // =========================================================================

    [Fact]
    public void Grid_Rtl_MirrorsColumnsSpanningItemsJustifyItemsAndJustifyContent()
    {
        var arena = new NodeArena();
        var engine = new FlexLayoutEngine();
        var root = arena.CreateNode(ElementTag.Root, "GridRoot");
        arena.GetLayoutSpec(root).Direction = LayoutDirection.Rtl;

        ref var gridExt = ref LayoutStyleTable.Edit(arena, root);
        gridExt.SetGridTemplateColumns("100px 80px 60px");
        gridExt.SetGridTemplateRows("50px 50px");
        gridExt.HasColumnGap = true;
        gridExt.ColumnGap = 10f;
        gridExt.HasRowGap = true;
        gridExt.RowGap = 10f;
        gridExt.JustifyItems = AlignItems.Stretch;

        // Row 0: Col 1 = [200, 300], Col 2 = [110, 190], Col 3 = [40, 100].
        var c0 = CreateBox(arena, root, "C0");
        LayoutStyleTable.Edit(arena, c0).SetGridColumn("1");
        LayoutStyleTable.Edit(arena, c0).SetGridRow("1");

        // JustifySelf.Start inside RTL cell [110, 190] aligns to RIGHT edge -> x = 150.
        var c1 = CreateBox(arena, root, "C1", width: 40f);
        ref var c1Ext = ref LayoutStyleTable.Edit(arena, c1);
        c1Ext.SetGridColumn("2");
        c1Ext.SetGridRow("1");
        c1Ext.JustifySelf = AlignSelf.Start;

        // JustifySelf.End inside RTL cell [40, 100] aligns to LEFT edge -> x = 40.
        var c2 = CreateBox(arena, root, "C2", width: 20f);
        ref var c2Ext = ref LayoutStyleTable.Edit(arena, c2);
        c2Ext.SetGridColumn("3");
        c2Ext.SetGridRow("1");
        c2Ext.JustifySelf = AlignSelf.End;

        // Row 1: Spanning columns 1..2 ([110, 300], width 190).
        var span12 = CreateBox(arena, root, "Span12");
        ref var spanExt = ref LayoutStyleTable.Edit(arena, span12);
        spanExt.SetGridColumn("1 / span 2");
        spanExt.SetGridRow("2");

        engine.ComputeLayout(arena, root, 300f, 200f);

        AssertRect(arena.GetBoxModel(c0).BorderBox, 200f, 0f, 100f, 50f);
        AssertRect(arena.GetBoxModel(c1).BorderBox, 150f, 0f, 40f, 50f);
        AssertRect(arena.GetBoxModel(c2).BorderBox, 40f, 0f, 20f, 50f);
        AssertRect(arena.GetBoxModel(span12).BorderBox, 110f, 60f, 190f, 50f);

        // justify-content: end packs tracks to LEFT edge in RTL: Col 0 [160,260], Col 1 [70,150], Col 2 [0,60].
        ref var gridExtEnd = ref LayoutStyleTable.Edit(arena, root);
        gridExtEnd.HasJustifyContent = true;
        gridExtEnd.JustifyContent = JustifyContent.End;
        arena.MarkDirty(root, DirtyFlags.Layout);

        engine.ComputeLayout(arena, root, 300f, 200f);

        AssertRect(arena.GetBoxModel(c0).BorderBox, 160f, 0f, 100f, 50f);
        AssertRect(arena.GetBoxModel(c1).BorderBox, 110f, 0f, 40f, 50f);
        AssertRect(arena.GetBoxModel(c2).BorderBox, 0f, 0f, 20f, 50f);
        AssertRect(arena.GetBoxModel(span12).BorderBox, 70f, 60f, 190f, 50f);

        // justify-content: space-between pins Col 0 to right (200) and Col 2 to left (0), gap becomes 30.
        LayoutStyleTable.Edit(arena, root).JustifyContent = JustifyContent.SpaceBetween;
        arena.MarkDirty(root, DirtyFlags.Layout);

        engine.ComputeLayout(arena, root, 300f, 200f);

        AssertRect(arena.GetBoxModel(c0).BorderBox, 200f, 0f, 100f, 50f);
        AssertRect(arena.GetBoxModel(c2).BorderBox, 0f, 0f, 20f, 50f);
        AssertRect(arena.GetBoxModel(span12).BorderBox, 90f, 60f, 210f, 50f);

        // Container-level justify-items: start aligns fixed-width child to right edge of its RTL cell.
        ref var gridExtStart = ref LayoutStyleTable.Edit(arena, root);
        gridExtStart.JustifyContent = JustifyContent.Start;
        gridExtStart.JustifyItems = AlignItems.Start;
        ref var c0Spec = ref arena.GetLayoutSpec(c0);
        c0Spec.HasExplicitWidth = true;
        c0Spec.Width = 30f;
        arena.MarkDirty(root, DirtyFlags.Layout);

        engine.ComputeLayout(arena, root, 300f, 200f);
        AssertRect(arena.GetBoxModel(c0).BorderBox, 270f, 0f, 30f, 50f);
    }

    [Fact]
    public void Grid_Rtl_AbsoluteGridAreaAndRelativeOverconstrainedInsets()
    {
        var arena = new NodeArena();
        var engine = new FlexLayoutEngine();
        var root = arena.CreateNode(ElementTag.Root, "GridRoot");
        ref var rootSpec = ref arena.GetLayoutSpec(root);
        rootSpec.Direction = LayoutDirection.Rtl;
        rootSpec.Padding = EdgeInsets.All(10f);

        ref var gridExt = ref LayoutStyleTable.Edit(arena, root);
        gridExt.Position = PositionType.Relative;
        gridExt.SetGridTemplateColumns("100px 80px 60px");
        gridExt.SetGridTemplateRows("80px 80px");
        gridExt.HasColumnGap = true;
        gridExt.ColumnGap = 10f;

        // Content width = 280 at contentX = 10:
        // Col 0 = [190, 290], Col 1 = [100, 180], Col 2 = [30, 90].
        // Relative child in Col 0 with left=10, right=20 -> RTL uses -20 -> x = 190 - 20 = 170.
        var relItem = CreateBox(arena, root, "RelItem");
        ref var relExt = ref LayoutStyleTable.Edit(arena, relItem);
        relExt.SetGridColumn("1");
        relExt.SetGridRow("1");
        relExt.Position = PositionType.Relative;
        relExt.InsetLeft = LayoutLength.Px(10f);
        relExt.InsetRight = LayoutLength.Px(20f);

        // Absolute child spanning Col 1..2 with inset: 0 -> area [100, 290], y=[10, 90].
        var absSpan = CreateBox(arena, root, "AbsSpan");
        ref var absSpanExt = ref LayoutStyleTable.Edit(arena, absSpan);
        absSpanExt.Position = PositionType.Absolute;
        absSpanExt.SetGridColumn("1 / span 2");
        absSpanExt.SetGridRow("1");
        absSpanExt.SetInset(LayoutLength.Px(0f));

        // Absolute child in Col 1, Row 2 with explicit width=40 and over-constrained left=5, right=15:
        // Grid area = [190, 290] -> RTL honors right=15 -> x = 290 - 15 - 40 = 235, y = 10 + 80 + 10 = 100.
        var absOver = CreateBox(arena, root, "AbsOver", width: 40f, height: 30f);
        ref var absOverExt = ref LayoutStyleTable.Edit(arena, absOver);
        absOverExt.Position = PositionType.Absolute;
        absOverExt.SetGridColumn("1");
        absOverExt.SetGridRow("2");
        absOverExt.InsetLeft = LayoutLength.Px(5f);
        absOverExt.InsetRight = LayoutLength.Px(15f);
        absOverExt.InsetTop = LayoutLength.Px(10f);

        // Absolute child with grid-column: auto / 2 -> in RTL spans from line 2 (180) to padding-right (300).
        var absAutoEnd = CreateBox(arena, root, "AbsAutoEnd");
        ref var absAutoExt = ref LayoutStyleTable.Edit(arena, absAutoEnd);
        absAutoExt.Position = PositionType.Absolute;
        absAutoExt.SetGridColumn("auto / 2");
        absAutoExt.SetGridRow("1");
        absAutoExt.SetInset(LayoutLength.Px(0f));

        engine.ComputeLayout(arena, root, 300f, 200f);

        AssertRect(arena.GetBoxModel(relItem).BorderBox, 170f, 10f, 100f, 80f);
        AssertRect(arena.GetBoxModel(absSpan).BorderBox, 100f, 10f, 190f, 80f);
        AssertRect(arena.GetBoxModel(absOver).BorderBox, 235f, 100f, 40f, 30f);
        AssertRect(arena.GetBoxModel(absAutoEnd).BorderBox, 180f, 10f, 120f, 80f);
    }

    // =========================================================================
    // 4. Leaf Text Alignment in RenderFramePipeline
    // =========================================================================

    [Fact]
    public void RenderFramePipeline_RtlLeafText_AlignsRightForStartAndLeftForEnd()
    {
        var arena = new NodeArena();
        var scheduler = new ReactiveScheduler();
        var layout = new FlexLayoutEngine();
        using var backend = new RecordingRenderBackend();
        var pipeline = new RenderFramePipeline(arena, scheduler, layout, backend);

        var root = arena.CreateNode(ElementTag.Root, "Root");
        arena.GetLayoutSpec(root).Direction = LayoutDirection.Rtl;

        var startText = arena.CreateNode(ElementTag.Text, "StartText");
        arena.SetText(startText, "StartLabel");
        arena.GetLayoutSpec(startText) = new NodeLayoutSpec
        {
            HasExplicitWidth = true,
            Width = 200f,
            HasExplicitHeight = true,
            Height = 30f,
            Direction = LayoutDirection.Rtl
        };
        arena.AppendChild(root, startText);

        var endText = arena.CreateNode(ElementTag.Text, "EndText");
        arena.SetText(endText, "EndLabel");
        arena.GetLayoutSpec(endText) = new NodeLayoutSpec
        {
            HasExplicitWidth = true,
            Width = 200f,
            HasExplicitHeight = true,
            Height = 30f,
            AlignItems = 3, // End -> Left in RTL
            Direction = LayoutDirection.Rtl
        };
        arena.AppendChild(root, endText);

        var rowBtnStart = arena.CreateNode(ElementTag.Button, "RowBtnStart");
        arena.SetText(rowBtnStart, "RowStart");
        arena.GetLayoutSpec(rowBtnStart) = new NodeLayoutSpec
        {
            IsFlexRow = true,
            HasExplicitWidth = true,
            Width = 200f,
            HasExplicitHeight = true,
            Height = 30f,
            JustifyContent = 0, // Start -> Right in RTL
            AlignItems = 2,     // Center vertically
            Direction = LayoutDirection.Rtl
        };
        arena.AppendChild(root, rowBtnStart);

        var rowBtnEnd = arena.CreateNode(ElementTag.Button, "RowBtnEnd");
        arena.SetText(rowBtnEnd, "RowEnd");
        arena.GetLayoutSpec(rowBtnEnd) = new NodeLayoutSpec
        {
            IsFlexRow = true,
            HasExplicitWidth = true,
            Width = 200f,
            HasExplicitHeight = true,
            Height = 30f,
            JustifyContent = 2, // End -> Left in RTL
            Direction = LayoutDirection.Rtl
        };
        arena.AppendChild(root, rowBtnEnd);

        pipeline.TickFrame(root, 300f, 200f);

        DisplayListCommand FindText(string label)
            => Assert.Single(backend.LastCommands, c => c.Kind == DisplayListCommandKind.DrawText && c.Text == label);

        var startCmd = FindText("StartLabel");
        Assert.NotNull(startCmd.TextStyle);
        Assert.Equal(TextAlignment.Right, startCmd.TextStyle!.Alignment);

        var endCmd = FindText("EndLabel");
        Assert.Equal(TextAlignment.Left, endCmd.TextStyle?.Alignment ?? TextAlignment.Left);

        var rowStartCmd = FindText("RowStart");
        Assert.NotNull(rowStartCmd.TextStyle);
        Assert.Equal(TextAlignment.Right, rowStartCmd.TextStyle!.Alignment);
        Assert.Equal(TextBaselineAlignment.Middle, rowStartCmd.TextStyle.BaselineAlignment);

        var rowEndCmd = FindText("RowEnd");
        Assert.Equal(TextAlignment.Left, rowEndCmd.TextStyle?.Alignment ?? TextAlignment.Left);

        // Switching startText back to LTR restores default Left alignment.
        arena.GetLayoutSpec(startText).Direction = LayoutDirection.Ltr;
        arena.MarkDirty(startText, DirtyFlags.Layout | DirtyFlags.Paint);
        pipeline.TickFrame(root, 300f, 200f);

        var startLtrCmd = FindText("StartLabel");
        Assert.Equal(TextAlignment.Left, startLtrCmd.TextStyle?.Alignment ?? TextAlignment.Left);
    }

    // =========================================================================
    // 5. Compiler (.wowui) & Language Server Support
    // =========================================================================

    [Fact]
    public void CompilerAndLanguageServer_SupportDirectionPropertyAndStyleDirectionBinding()
    {
        Assert.True(CssPropertyCatalog.IsSupportedProperty("direction"));
        Assert.Contains("direction", CssPropertyCatalog.AllSupportedPropertyNames);

        Assert.True(CssPropertyCatalog.TryMapDirection("rtl", out var rtlExpr));
        Assert.Equal("global::WowUI.Core.LayoutDirection.Rtl", rtlExpr);
        Assert.True(CssPropertyCatalog.TryMapDirection("LTR", out var ltrExpr));
        Assert.Equal("global::WowUI.Core.LayoutDirection.Ltr", ltrExpr);
        Assert.False(CssPropertyCatalog.TryMapDirection("sideways", out _));

        const string validSource = """
            @namespace Demo.Rtl
            @using WowUI.Core

            <script>
            public LayoutDirection DynamicDir { get; set; } = LayoutDirection.Rtl;
            public string? StringDir { get; set; } = "rtl";
            </script>

            <template>
              <div class="rtl-box" style:direction={DynamicDir}>
                <div class="ltr-box" style:direction={StringDir} />
                <div style:direction="rtl" />
              </div>
            </template>

            <style scoped>
            .rtl-box {
              direction: rtl;
            }
            .ltr-box {
              direction: ltr;
            }
            .expr-box {
              direction: {DynamicDir};
            }
            </style>
            """;

        var doc = WowUiParser.Parse("RtlSample.wowui", validSource);
        Assert.Empty(doc.Diagnostics);

        var emitted = WowUiCodeEmitter.EmitComponentCode(doc);
        Assert.Contains(".DirectionRtl()", emitted, StringComparison.Ordinal);
        Assert.Contains(".DirectionLtr()", emitted, StringComparison.Ordinal);
        Assert.Contains(".Direction(", emitted, StringComparison.Ordinal);
        Assert.Contains("DynamicDir", emitted, StringComparison.Ordinal);
        Assert.Contains("private static void __SetStyleDirection(StyleDeclaration d, global::WowUI.Core.LayoutDirection dir)", emitted, StringComparison.Ordinal);
        Assert.Contains("private static void __SetStyleDirection(StyleDeclaration d, string? dir)", emitted, StringComparison.Ordinal);
        Assert.Contains("__SetStyleDirection(__st", emitted, StringComparison.Ordinal);
        Assert.Contains("global::WowUI.Core.LayoutDirection.Rtl", emitted, StringComparison.Ordinal);

        // Invalid static direction value triggers WOW011 warning.
        const string invalidSource = """
            @namespace Demo.Rtl
            <template><div class="bad" /></template>
            <style scoped>
            .bad {
              direction: sideways;
            }
            </style>
            """;

        var badDoc = WowUiParser.Parse("BadDir.wowui", invalidSource);
        Assert.Contains(badDoc.Diagnostics, d => d.Code == "WOW011" && d.Message.Contains("direction", StringComparison.OrdinalIgnoreCase));

        // LSP completions expose "direction" property and "ltr" / "rtl" keyword values.
        var lsp = new WowUiLanguageService();
        const string lspSrc = """
            @namespace Demo.LspRtl
            <template><div class="box" /></template>
            <style scoped>
            .box {
              direction: ;
              
            }
            </style>
            """;
        const string uri = "file:///LspRtl.wowui";
        lsp.OpenDocument(uri, lspSrc, version: 1);

        var valueItems = lsp.GetCompletions(uri, new LspPosition(4, 13));
        Assert.Contains(valueItems, c => c.Label == "ltr");
        Assert.Contains(valueItems, c => c.Label == "rtl");

        var propItems = lsp.GetCompletions(uri, new LspPosition(5, 2));
        Assert.Contains(propItems, c => c.Label == "direction");
    }

    // =========================================================================
    // 6. HotReload Style Evaluator
    // =========================================================================

    [Fact]
    public void HotReloadStyleEvaluator_EvaluatesDirectionRtlAndLtr_AndReportsInvalidValue()
    {
        var theme = new ConfigProvider().Theme.Value;
        var scopeId = CssAtomRegistry.Intern("scope:HotReloadRtlTest");

        const string rtlSrc = """
            @namespace Demo.HotReloadRtl
            <template><div class="wrap"><text>Hi</text></div></template>
            <style scoped>
            .wrap {
              direction: rtl;
            }
            </style>
            """;

        var rtlEval = HotReloadStyleEvaluator.EvaluateStyle("HotReloadRtl.wowui", rtlSrc, scopeId, in theme);
        Assert.True(rtlEval.Succeeded);
        Assert.Empty(rtlEval.Diagnostics);
        Assert.NotNull(rtlEval.StyleSheet);

        var arena = new NodeArena();
        var wrap = arena.CreateNode(ElementTag.Div, "Wrap");
        var child = arena.CreateNode(ElementTag.Text, "Child");
        arena.AppendChild(wrap, child);
        arena.ToggleClass(wrap, CssAtomRegistry.Intern("wrap"), true);
        StyleResolver.SetSubtreeScope(arena, wrap, scopeId);

        HotReloadStyleApplier.ApplySubtree(arena, wrap, rtlEval.StyleSheet!);
        Assert.Equal(LayoutDirection.Rtl, arena.GetLayoutSpec(wrap).Direction);
        Assert.Equal(LayoutDirection.Rtl, arena.GetLayoutSpec(child).Direction);

        // Hot-swap to direction: ltr reverts both parent and inherited child.
        const string ltrSrc = """
            @namespace Demo.HotReloadRtl
            <template><div class="wrap"><text>Hi</text></div></template>
            <style scoped>
            .wrap {
              direction: ltr;
            }
            </style>
            """;

        var ltrEval = HotReloadStyleEvaluator.EvaluateStyle("HotReloadRtl.wowui", ltrSrc, scopeId, in theme);
        Assert.True(ltrEval.Succeeded);
        Assert.Empty(ltrEval.Diagnostics);

        HotReloadStyleApplier.ApplySubtree(arena, wrap, ltrEval.StyleSheet!);
        Assert.Equal(LayoutDirection.Ltr, arena.GetLayoutSpec(wrap).Direction);
        Assert.Equal(LayoutDirection.Ltr, arena.GetLayoutSpec(child).Direction);

        // Invalid direction value records diagnostics.
        const string badSrc = """
            @namespace Demo.HotReloadRtl
            <template><div class="wrap" /></template>
            <style scoped>
            .wrap {
              direction: vertical;
            }
            </style>
            """;

        var badEval = HotReloadStyleEvaluator.EvaluateStyle("HotReloadRtl.wowui", badSrc, scopeId, in theme);
        Assert.Contains(badEval.Diagnostics, d => d.Code == "WOWHR03" || d.Code == "WOW011");
    }

    // =========================================================================
    // 7. Design-System Providers RTL Direction Inheritance
    // =========================================================================

    [Fact]
    public void AntConfigProvider_CascadesRtlDirectionToDescendants_AndTogglesBackToLtr()
    {
        var scheduler = new ReactiveScheduler();
        using var scope = scheduler.EnterScope();
        var arena = new NodeArena();
        var root = arena.CreateNode(ElementTag.Root, "Root");

        NodeId childDiv = NodeId.None;
        NodeId childText = NodeId.None;

        using var provider = new AntConfigProvider
        {
            Direction = AntDirection.Rtl,
            DefaultSlot = (ref ComponentMountContext ctx, NodeId parent, NodeId before, ref DisposableBag d) =>
            {
                childDiv = ctx.CreateElement(ElementTag.Div, "SlottedDiv");
                ctx.AttachChild(parent, childDiv, before);
                childText = ctx.CreateElement(ElementTag.Text, "SlottedText");
                ctx.Arena.SetText(childText, "مرحبا");
                ctx.AttachChild(childDiv, childText, NodeId.None);
            }
        };

        provider.Mount(arena, root);

        Assert.Equal("rtl", StyleResolver.GetDataAttribute(arena, provider.RootNode, "data-dir"));
        Assert.Equal(LayoutDirection.Rtl, arena.GetLayoutSpec(provider.RootNode).Direction);
        Assert.Equal(LayoutDirection.Rtl, arena.GetLayoutSpec(childDiv).Direction);
        Assert.Equal(LayoutDirection.Rtl, arena.GetLayoutSpec(childText).Direction);

        // Toggle Direction back to Ltr at runtime.
        provider.Direction = AntDirection.Ltr;
        scheduler.FlushFrame();
        StyleResolver.ResolveDirtyTree(arena, root);

        Assert.Equal("ltr", StyleResolver.GetDataAttribute(arena, provider.RootNode, "data-dir"));
        Assert.Equal(LayoutDirection.Ltr, arena.GetLayoutSpec(provider.RootNode).Direction);
        Assert.Equal(LayoutDirection.Ltr, arena.GetLayoutSpec(childDiv).Direction);
        Assert.Equal(LayoutDirection.Ltr, arena.GetLayoutSpec(childText).Direction);
    }

    [Fact]
    public void ArcThemeProvider_CascadesRtlDirectionToDescendants_AndTogglesBackToLtr()
    {
        var scheduler = new ReactiveScheduler();
        using var scope = scheduler.EnterScope();
        var arena = new NodeArena();
        var root = arena.CreateNode(ElementTag.Root, "Root");

        NodeId childDiv = NodeId.None;
        NodeId childText = NodeId.None;

        using var provider = new ArcThemeProvider
        {
            Direction = ArcDirection.Rtl,
            DefaultSlot = (ref ComponentMountContext ctx, NodeId parent, NodeId before, ref DisposableBag d) =>
            {
                childDiv = ctx.CreateElement(ElementTag.Div, "ArcSlottedDiv");
                ctx.AttachChild(parent, childDiv, before);
                childText = ctx.CreateElement(ElementTag.Text, "ArcSlottedText");
                ctx.Arena.SetText(childText, "שלום");
                ctx.AttachChild(childDiv, childText, NodeId.None);
            }
        };

        provider.Mount(arena, root);

        Assert.Equal("rtl", StyleResolver.GetDataAttribute(arena, provider.RootNode, "data-dir"));
        Assert.Equal(LayoutDirection.Rtl, arena.GetLayoutSpec(provider.RootNode).Direction);
        Assert.Equal(LayoutDirection.Rtl, arena.GetLayoutSpec(childDiv).Direction);
        Assert.Equal(LayoutDirection.Rtl, arena.GetLayoutSpec(childText).Direction);

        provider.Direction = ArcDirection.Ltr;
        scheduler.FlushFrame();
        StyleResolver.ResolveDirtyTree(arena, root);

        Assert.Equal("ltr", StyleResolver.GetDataAttribute(arena, provider.RootNode, "data-dir"));
        Assert.Equal(LayoutDirection.Ltr, arena.GetLayoutSpec(provider.RootNode).Direction);
        Assert.Equal(LayoutDirection.Ltr, arena.GetLayoutSpec(childDiv).Direction);
        Assert.Equal(LayoutDirection.Ltr, arena.GetLayoutSpec(childText).Direction);
    }

    [Fact]
    public void XProviderAndAdmConfigProvider_CascadeRtlDirectionToDescendants()
    {
        var scheduler = new ReactiveScheduler();
        using var scope = scheduler.EnterScope();

        // XProvider
        var xArena = new NodeArena();
        var xRoot = xArena.CreateNode(ElementTag.Root, "XRoot");
        NodeId xChild = NodeId.None;
        using var xProvider = new XProvider
        {
            Direction = AntDirection.Rtl,
            DefaultSlot = (ref ComponentMountContext ctx, NodeId parent, NodeId before, ref DisposableBag d) =>
            {
                xChild = ctx.CreateElement(ElementTag.Div, "XChild");
                ctx.AttachChild(parent, xChild, before);
            }
        };
        xProvider.Mount(xArena, xRoot);

        Assert.Equal("rtl", StyleResolver.GetDataAttribute(xArena, xProvider.RootNode, "data-dir"));
        Assert.Equal(LayoutDirection.Rtl, xArena.GetLayoutSpec(xProvider.RootNode).Direction);
        Assert.Equal(LayoutDirection.Rtl, xArena.GetLayoutSpec(xChild).Direction);

        xProvider.Direction = AntDirection.Ltr;
        scheduler.FlushFrame();
        StyleResolver.ResolveDirtyTree(xArena, xRoot);
        Assert.Equal(LayoutDirection.Ltr, xArena.GetLayoutSpec(xChild).Direction);

        // AdmConfigProvider
        var admArena = new NodeArena();
        var admRoot = admArena.CreateNode(ElementTag.Root, "AdmRoot");
        NodeId admChild = NodeId.None;
        using var admProvider = new AdmConfigProvider
        {
            Direction = LayoutDirection.Rtl,
            DefaultSlot = (ref ComponentMountContext ctx, NodeId parent, NodeId before, ref DisposableBag d) =>
            {
                admChild = ctx.CreateElement(ElementTag.Div, "AdmChild");
                ctx.AttachChild(parent, admChild, before);
            }
        };
        admProvider.Mount(admArena, admRoot);

        Assert.Equal("rtl", StyleResolver.GetDataAttribute(admArena, admProvider.RootNode, "data-dir"));
        Assert.Equal(LayoutDirection.Rtl, admArena.GetLayoutSpec(admProvider.RootNode).Direction);
        Assert.Equal(LayoutDirection.Rtl, admArena.GetLayoutSpec(admChild).Direction);

        admProvider.Direction = LayoutDirection.Ltr;
        scheduler.FlushFrame();
        StyleResolver.ResolveDirtyTree(admArena, admRoot);
        Assert.Equal(LayoutDirection.Ltr, admArena.GetLayoutSpec(admChild).Direction);
    }
}
