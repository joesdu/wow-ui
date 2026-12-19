using WowUI.Core;
using WowUI.Layout;
using WowUI.Reactive;
using WowUI.Rendering.Abstractions;
using WowUI.Style;
using Xunit;

namespace WowUI.Tests;

/// <summary>
/// M3-06 test suite verifying CSS <c>overflow: hidden | scroll</c>, per-node scroll state &amp; clamping,
/// scrollable overflow extent computation, padding-box clip rects &amp; inner border radius,
/// clip- &amp; scroll-aware hit-testing (nested scroll containers + <c>position: fixed</c> escape),
/// and <see cref="RenderFramePipeline"/> clip+scroll <see cref="DisplayList"/> recording.
/// </summary>
public sealed class LayoutOverflowTests
{
    [Fact]
    public void ClipRect_VisibleReturnsNull_HiddenAndScrollReturnPaddingBoxWithInnerBorderRadius()
    {
        var arena = new NodeArena();
        var engine = new FlexLayoutEngine();

        var root = arena.CreateNode(ElementTag.Root, "Root");

        var visibleBox = arena.CreateNode(ElementTag.Div, "Visible");
        arena.GetLayoutSpec(visibleBox) = new NodeLayoutSpec
        {
            HasExplicitWidth = true,
            HasExplicitHeight = true,
            Width = 100f,
            Height = 80f,
            Border = EdgeInsets.All(4f)
        };
        arena.AppendChild(root, visibleBox);

        var hiddenBox = arena.CreateNode(ElementTag.Div, "Hidden");
        arena.GetLayoutSpec(hiddenBox) = new NodeLayoutSpec
        {
            HasExplicitWidth = true,
            HasExplicitHeight = true,
            Width = 120f,
            Height = 90f,
            Border = new EdgeInsets(2f, 4f, 6f, 8f)
        };
        arena.GetVisualStyle(hiddenBox).BorderRadius = 12f;
        LayoutStyleTable.Edit(arena, hiddenBox).SetOverflow(OverflowMode.Hidden);
        arena.AppendChild(root, hiddenBox);

        var scrollBox = arena.CreateNode(ElementTag.Div, "Scroll");
        arena.GetLayoutSpec(scrollBox) = new NodeLayoutSpec
        {
            HasExplicitWidth = true,
            HasExplicitHeight = true,
            Width = 100f,
            Height = 60f,
            Border = EdgeInsets.All(10f)
        };
        arena.GetVisualStyle(scrollBox).BorderRadius = 6f; // smaller than border -> inner radius clamps to 0
        LayoutStyleTable.Edit(arena, scrollBox).SetOverflow(OverflowMode.Visible, OverflowMode.Scroll);
        arena.AppendChild(root, scrollBox);

        engine.ComputeLayout(arena, root, 400f, 400f);

        Assert.Null(engine.GetClipRect(arena, visibleBox));
        Assert.False(LayoutStyleTable.TryGetClipRect(arena, visibleBox, out _, out _));

        // Hidden box sits at Y=80, Border=(T=2,R=4,B=6,L=8) -> PaddingBox=(8, 82, 108, 82), innerRadius = 12 - 8 = 4
        Assert.True(engine.TryGetClipRect(arena, hiddenBox, out var hiddenClip, out var hiddenRadius));
        Assert.Equal(new LayoutRect(8f, 82f, 108f, 82f), hiddenClip);
        Assert.Equal(4f, hiddenRadius, 0.001f);
        Assert.Equal(hiddenClip, LayoutStyleTable.GetClipRect(arena, hiddenBox));

        // Scroll box sits at Y=170, Border=All(10) -> PaddingBox=(10, 180, 80, 40), innerRadius = 0
        Assert.True(LayoutStyleTable.TryGetClipRect(arena, scrollBox, out var scrollClip, out var scrollRadius));
        Assert.Equal(new LayoutRect(10f, 180f, 80f, 40f), scrollClip);
        Assert.Equal(0f, scrollRadius, 0.001f);
    }

    [Fact]
    public void ScrollBounds_IncludesMarginsPaddingPositionedDescendants_ExcludesFixedAndNestedClippers()
    {
        var arena = new NodeArena();
        var engine = new FlexLayoutEngine();

        var root = arena.CreateNode(ElementTag.Root, "Root");

        // Scroll container: BorderBox=(0,0,204,104), Border=All(2) -> PaddingBox=(2,2,200,100), Padding=(10,12,15,10)
        var scroller = arena.CreateNode(ElementTag.ScrollView, "Scroller");
        arena.GetLayoutSpec(scroller) = new NodeLayoutSpec
        {
            HasExplicitWidth = true,
            HasExplicitHeight = true,
            Width = 204f,
            Height = 104f,
            Border = EdgeInsets.All(2f),
            Padding = new EdgeInsets(10f, 12f, 15f, 10f)
        };
        ref var scrollerExt = ref LayoutStyleTable.Edit(arena, scroller);
        scrollerExt.Position = PositionType.Relative;
        scrollerExt.SetOverflow(OverflowMode.Scroll);
        arena.AppendChild(root, scroller);

        // Child 0: 180x50, MarginBottom=10 -> border Y=12..62, marginBottom->72
        var c0 = arena.CreateNode(ElementTag.Div, "C0");
        arena.GetLayoutSpec(c0) = new NodeLayoutSpec
        {
            HasExplicitWidth = true,
            HasExplicitHeight = true,
            Width = 180f,
            Height = 50f,
            Margin = new EdgeInsets(0f, 0f, 10f, 0f)
        };
        arena.AppendChild(scroller, c0);

        // Child 1: 240x60, MarginRight=20, MarginBottom=8 -> border X=12..252 (+20=272), Y=72..132 (+8=140)
        var c1 = arena.CreateNode(ElementTag.Div, "C1");
        arena.GetLayoutSpec(c1) = new NodeLayoutSpec
        {
            HasExplicitWidth = true,
            HasExplicitHeight = true,
            Width = 240f,
            Height = 60f,
            Margin = new EdgeInsets(0f, 20f, 8f, 0f)
        };
        arena.AppendChild(scroller, c1);

        // Child 2: position: relative shifted +90 down -> flow bottom=180, visual border Y=230..270 -> +15 padBottom = 285 -> contentH = 283
        var c2 = arena.CreateNode(ElementTag.Div, "C2Rel");
        arena.GetLayoutSpec(c2) = new NodeLayoutSpec
        {
            HasExplicitWidth = true,
            HasExplicitHeight = true,
            Width = 100f,
            Height = 40f
        };
        ref var c2Ext = ref LayoutStyleTable.Edit(arena, c2);
        c2Ext.Position = PositionType.Relative;
        c2Ext.InsetTop = LayoutLength.Px(90f);
        arena.AppendChild(scroller, c2);

        // Nested clipping child (height=30) with huge 900px grandchild -> MUST NOT inflate outer scroller!
        var nestedClipper = arena.CreateNode(ElementTag.Div, "NestedClipper");
        arena.GetLayoutSpec(nestedClipper) = new NodeLayoutSpec
        {
            HasExplicitWidth = true,
            HasExplicitHeight = true,
            Width = 100f,
            Height = 30f
        };
        LayoutStyleTable.Edit(arena, nestedClipper).SetOverflow(OverflowMode.Hidden);
        arena.AppendChild(scroller, nestedClipper);

        var hugeClippedGrandchild = arena.CreateNode(ElementTag.Div, "HugeClippedGrandchild");
        arena.GetLayoutSpec(hugeClippedGrandchild) = new NodeLayoutSpec
        {
            HasExplicitWidth = true,
            HasExplicitHeight = true,
            Width = 900f,
            Height = 900f
        };
        arena.AppendChild(nestedClipper, hugeClippedGrandchild);

        // position: fixed descendant at (700, 700) -> MUST NOT inflate scroller bounds!
        var fixedFab = arena.CreateNode(ElementTag.Div, "FixedFab");
        arena.GetLayoutSpec(fixedFab) = new NodeLayoutSpec
        {
            HasExplicitWidth = true,
            HasExplicitHeight = true,
            Width = 50f,
            Height = 50f
        };
        ref var fixedExt = ref LayoutStyleTable.Edit(arena, fixedFab);
        fixedExt.Position = PositionType.Fixed;
        fixedExt.InsetLeft = LayoutLength.Px(700f);
        fixedExt.InsetTop = LayoutLength.Px(700f);
        arena.AppendChild(scroller, fixedFab);

        engine.ComputeLayout(arena, root, 800f, 800f);

        var bounds = engine.GetScrollBounds(arena, scroller);
        // Viewport = 200 x 100
        Assert.Equal(200f, bounds.ViewportWidth, 0.01f);
        Assert.Equal(100f, bounds.ViewportHeight, 0.01f);

        // Horizontal: C1 right=252 + marginRight=20 = 272, + container padRight=12 => 284, minus padOriginX=2 => 282
        Assert.Equal(282f, bounds.ScrollContentWidth, 0.01f);
        Assert.Equal(82f, bounds.MaxScrollX, 0.01f);

        // Vertical: C2Rel shifted +90 reaches visual bottom 270 (past NestedClipper at 210), + padBottom=15 => 285, minus padOriginY=2 => 283
        Assert.Equal(283f, bounds.ScrollContentHeight, 0.01f);
        Assert.Equal(183f, bounds.MaxScrollY, 0.01f);
        Assert.True(bounds.CanScrollX);
        Assert.True(bounds.CanScrollY);

        // Add position: absolute child at top=260, height=40, marginBottom=10 inside scroller padding box (origin Y=2) -> bottomWithMargin = 2 + 260 + 40 + 10 = 312 -> contentH = 310
        var absFooter = arena.CreateNode(ElementTag.Div, "AbsFooter");
        arena.GetLayoutSpec(absFooter) = new NodeLayoutSpec
        {
            HasExplicitWidth = true,
            HasExplicitHeight = true,
            Width = 80f,
            Height = 40f,
            Margin = new EdgeInsets(0f, 0f, 10f, 0f)
        };
        ref var absExt = ref LayoutStyleTable.Edit(arena, absFooter);
        absExt.Position = PositionType.Absolute;
        absExt.InsetTop = LayoutLength.Px(260f);
        absExt.InsetLeft = LayoutLength.Px(10f);
        arena.AppendChild(scroller, absFooter);

        engine.ComputeLayout(arena, root, 800f, 800f);
        var boundsWithAbs = engine.GetScrollBounds(arena, scroller);
        Assert.Equal(310f, boundsWithAbs.ScrollContentHeight, 0.01f);
        Assert.Equal(210f, boundsWithAbs.MaxScrollY, 0.01f);

        // Add overflow: visible wrapper containing overflowing grandchild -> MUST expand scroller bounds!
        var visibleWrapper = arena.CreateNode(ElementTag.Div, "VisibleWrapper");
        arena.GetLayoutSpec(visibleWrapper) = new NodeLayoutSpec
        {
            HasExplicitWidth = true,
            HasExplicitHeight = true,
            Width = 60f,
            Height = 20f
        };
        arena.AppendChild(scroller, visibleWrapper);

        var overflowingGrandchild = arena.CreateNode(ElementTag.Div, "OverflowingGrandchild");
        arena.GetLayoutSpec(overflowingGrandchild) = new NodeLayoutSpec
        {
            HasExplicitWidth = true,
            HasExplicitHeight = true,
            Width = 350f,
            Height = 200f
        };
        arena.AppendChild(visibleWrapper, overflowingGrandchild);

        engine.ComputeLayout(arena, root, 800f, 800f);
        var boundsWithGrandchild = engine.GetScrollBounds(arena, scroller);
        // VisibleWrapper sits at X=12, Y=210 -> grandchild BorderBox=(12, 210, 350, 200) -> right=362 (-2=360), bottom=410 (-2=408)
        Assert.Equal(360f, boundsWithGrandchild.ScrollContentWidth, 0.01f);
        Assert.Equal(408f, boundsWithGrandchild.ScrollContentHeight, 0.01f);
        Assert.Equal(160f, boundsWithGrandchild.MaxScrollX, 0.01f);
        Assert.Equal(308f, boundsWithGrandchild.MaxScrollY, 0.01f);
    }

    [Fact]
    public void ScrollClamping_AndScrollBy_RespectAxisModesPreLayoutDynamicShrinkAndSlotReuse()
    {
        var arena = new NodeArena();
        var engine = new FlexLayoutEngine();

        var root = arena.CreateNode(ElementTag.Root, "Root");

        // Axis-specific: overflow-x: hidden, overflow-y: scroll
        var scroller = arena.CreateNode(ElementTag.ScrollView, "VScroller");
        arena.GetLayoutSpec(scroller) = new NodeLayoutSpec
        {
            HasExplicitWidth = true,
            HasExplicitHeight = true,
            Width = 200f,
            Height = 100f
        };
        LayoutStyleTable.Edit(arena, scroller).SetOverflow(OverflowMode.Hidden, OverflowMode.Scroll);
        arena.AppendChild(root, scroller);

        var tallChild = arena.CreateNode(ElementTag.Div, "TallChild");
        arena.GetLayoutSpec(tallChild) = new NodeLayoutSpec
        {
            HasExplicitWidth = true,
            HasExplicitHeight = true,
            Width = 400f,
            Height = 300f
        };
        arena.AppendChild(scroller, tallChild);

        // Pre-layout scroll offset: X ignored (overflow-x: hidden), Y stored and clamped on first layout
        Assert.True(engine.SetScrollOffset(arena, scroller, 99f, 500f));
        Assert.Equal(0f, LayoutStyleTable.GetScrollState(arena, scroller).ScrollOffsetX);
        Assert.Equal(500f, LayoutStyleTable.GetScrollState(arena, scroller).ScrollOffsetY);

        engine.ComputeLayout(arena, root, 400f, 400f);
        var bounds = engine.GetScrollBounds(arena, scroller);
        Assert.Equal(400f, bounds.ScrollContentWidth, 0.01f);
        Assert.Equal(300f, bounds.ScrollContentHeight, 0.01f);
        Assert.Equal(0f, bounds.MaxScrollX, 0.01f);     // hidden axis cannot scroll
        Assert.Equal(200f, bounds.MaxScrollY, 0.01f);   // 300 - 100
        Assert.Equal(0f, bounds.ScrollOffsetX, 0.01f);
        Assert.Equal(200f, bounds.ScrollOffsetY, 0.01f); // auto-clamped from 500 -> 200!

        // Scrolling further past bottom returns false
        Assert.False(engine.ScrollBy(arena, scroller, 0f, 50f));
        // Scrolling horizontally on hidden axis returns false
        Assert.False(engine.ScrollBy(arena, scroller, 30f, 0f));

        // Scrolling up by -80 moves 200 -> 120, returns true, and does NOT trigger relayout!
        Assert.True(engine.ScrollBy(arena, scroller, 0f, -80f));
        Assert.Equal(120f, LayoutStyleTable.GetScrollState(arena, scroller).ScrollOffsetY, 0.01f);
        Assert.Equal(DirtyFlags.Paint, arena.GetDirty(scroller) & (DirtyFlags.Layout | DirtyFlags.Paint));
        var passAfterScroll = engine.ComputeLayout(arena, root, 400f, 400f);
        Assert.Equal(0, passAfterScroll.NodesLaidOut);

        // Clamping negative, NaN, and +Infinity
        Assert.True(engine.SetScrollOffset(arena, scroller, -20f, -50f));
        Assert.Equal(0f, LayoutStyleTable.GetScrollState(arena, scroller).ScrollOffsetY);
        Assert.False(engine.ScrollBy(arena, scroller, 0f, -10f));
        Assert.True(engine.SetScrollOffset(arena, scroller, 0f, float.PositiveInfinity));
        Assert.Equal(200f, LayoutStyleTable.GetScrollState(arena, scroller).ScrollOffsetY, 0.01f);
        Assert.True(engine.SetScrollOffset(arena, scroller, 0f, float.NaN));
        Assert.Equal(0f, LayoutStyleTable.GetScrollState(arena, scroller).ScrollOffsetY);

        // Scroll to 180, then shrink content to 150 -> MaxScrollY drops to 50 -> offset auto-clamps to 50!
        Assert.True(engine.SetScrollOffset(arena, scroller, 0f, 180f));
        arena.GetLayoutSpec(tallChild).Height = 150f;
        arena.MarkDirty(tallChild, DirtyFlags.Layout);
        engine.ComputeLayout(arena, root, 400f, 400f);
        var shrunkBounds = engine.GetScrollBounds(arena, scroller);
        Assert.Equal(50f, shrunkBounds.MaxScrollY, 0.01f);
        Assert.Equal(50f, shrunkBounds.ScrollOffsetY, 0.01f);

        // Non-overflowing empty scroll container reports MaxScroll = 0
        var emptyScroller = arena.CreateNode(ElementTag.ScrollView, "Empty");
        arena.GetLayoutSpec(emptyScroller) = new NodeLayoutSpec { HasExplicitWidth = true, HasExplicitHeight = true, Width = 120f, Height = 80f };
        LayoutStyleTable.Edit(arena, emptyScroller).SetOverflow(OverflowMode.Scroll);
        arena.AppendChild(root, emptyScroller);
        engine.ComputeLayout(arena, root, 400f, 400f);
        var emptyBounds = engine.GetScrollBounds(arena, emptyScroller);
        Assert.Equal(120f, emptyBounds.ScrollContentWidth, 0.01f);
        Assert.Equal(80f, emptyBounds.ScrollContentHeight, 0.01f);
        Assert.Equal(0f, emptyBounds.MaxScrollX);
        Assert.Equal(0f, emptyBounds.MaxScrollY);
        Assert.False(engine.ScrollBy(arena, emptyScroller, 10f, 10f));

        // Slot reuse resets generation-validated scroll state cleanly
        var reusedSlotIndex = scroller.Index;
        arena.DestroySubtree(scroller);
        var replacement = arena.CreateNode(ElementTag.Div, "Replacement");
        Assert.Equal(reusedSlotIndex, replacement.Index);
        Assert.NotEqual(scroller.Generation, replacement.Generation);
        var replacementState = LayoutStyleTable.GetScrollState(arena, replacement);
        Assert.Equal(0f, replacementState.ScrollOffsetY);
        Assert.Equal(0f, replacementState.MaxScrollY);
        Assert.False(replacementState.HasComputedBounds);
    }

    [Fact]
    public void HitTest_ClippedChildrenOutsideHiddenOrScrollPaddingBoxAndRoundedCornersAreRejected()
    {
        var arena = new NodeArena();
        var engine = new FlexLayoutEngine();

        var root = arena.CreateNode(ElementTag.Root, "Root");

        // Clipped card at (20, 20, 120, 120), Border=All(10) -> PaddingBox=(30, 30, 100, 100), BorderRadius=30 -> innerRadius=20
        var card = arena.CreateNode(ElementTag.Div, "ClippedCard");
        arena.GetLayoutSpec(card) = new NodeLayoutSpec
        {
            HasExplicitWidth = true,
            HasExplicitHeight = true,
            Width = 120f,
            Height = 120f,
            Margin = new EdgeInsets(20f, 0f, 0f, 20f),
            Border = EdgeInsets.All(10f)
        };
        arena.GetVisualStyle(card).BorderRadius = 30f;
        ref var cardExt = ref LayoutStyleTable.Edit(arena, card);
        cardExt.Position = PositionType.Relative;
        cardExt.SetOverflow(OverflowMode.Hidden);
        arena.AppendChild(root, card);

        // Overflowing child covers (30..250, 30..250) — protrudes past right/bottom, into border, and into rounded corner
        var overflowingChild = arena.CreateNode(ElementTag.Div, "OverflowingChild");
        arena.GetLayoutSpec(overflowingChild) = new NodeLayoutSpec
        {
            HasExplicitWidth = true,
            HasExplicitHeight = true,
            Width = 220f,
            Height = 220f
        };
        arena.AppendChild(card, overflowingChild);

        // High z-index absolute badge protruding far outside the clipped card at (160, 40)
        var highZAbsBadge = arena.CreateNode(ElementTag.Div, "HighZAbsBadge");
        arena.GetLayoutSpec(highZAbsBadge) = new NodeLayoutSpec
        {
            HasExplicitWidth = true,
            HasExplicitHeight = true,
            Width = 60f,
            Height = 40f
        };
        ref var badgeExt = ref LayoutStyleTable.Edit(arena, highZAbsBadge);
        badgeExt.Position = PositionType.Absolute;
        badgeExt.InsetLeft = LayoutLength.Px(130f); // X = 30 + 130 = 160 (outside clip right=130)
        badgeExt.InsetTop = LayoutLength.Px(10f);   // Y = 30 + 10 = 40
        badgeExt.SetZIndex(999);
        arena.AppendChild(card, highZAbsBadge);

        // Sibling placed to the right via absolute positioning underneath where HighZAbsBadge protrudes
        var behindSibling = arena.CreateNode(ElementTag.Div, "BehindSibling");
        arena.GetLayoutSpec(behindSibling) = new NodeLayoutSpec
        {
            HasExplicitWidth = true,
            HasExplicitHeight = true,
            Width = 100f,
            Height = 100f
        };
        ref var behindExt = ref LayoutStyleTable.Edit(arena, behindSibling);
        behindExt.Position = PositionType.Absolute;
        behindExt.InsetLeft = LayoutLength.Px(150f);
        behindExt.InsetTop = LayoutLength.Px(20f);
        arena.AppendChild(root, behindSibling);

        engine.ComputeLayout(arena, root, 400f, 400f);

        // 1. Inside padding box center (80, 80) -> hits OverflowingChild
        Assert.Equal(overflowingChild, engine.HitTest(arena, root, 80f, 80f));

        // 2. Outside clip right at (180, 50) where BOTH OverflowingChild and HighZAbsBadge (z=999) protrude -> MUST reject both and hit BehindSibling!
        Assert.Equal(behindSibling, engine.HitTest(arena, root, 180f, 50f));

        // 3. Outside clip bottom at (80, 180) where OverflowingChild protrudes -> MUST reject and hit Root!
        Assert.Equal(root, engine.HitTest(arena, root, 80f, 180f));

        // 4. Inside card's border strip (25, 80) -> outside padding-box clip (X<30) -> child rejected, hits Card itself!
        Assert.Equal(card, engine.HitTest(arena, root, 25f, 80f));

        // 5. Inside top-left corner of padding box (31, 31) which is outside inner rounded corner (center (50,50), r=20, dist=26.87 > 20) -> child rejected, hits Card!
        Assert.Equal(card, engine.HitTest(arena, root, 31f, 31f));
        // Just inside the rounded corner arc at (38, 38) (dist to (50,50) = 16.97 <= 20) -> hits OverflowingChild!
        Assert.Equal(overflowingChild, engine.HitTest(arena, root, 38f, 38f));

        // 6. Upward-protruding relative child (InsetTop = -25) extending into Y=5..25 above card -> clipped! Hits Root!
        var topProtruder = arena.CreateNode(ElementTag.Div, "TopProtruder");
        arena.GetLayoutSpec(topProtruder) = new NodeLayoutSpec { HasExplicitWidth = true, HasExplicitHeight = true, Width = 60f, Height = 30f };
        ref var topExt = ref LayoutStyleTable.Edit(arena, topProtruder);
        topExt.Position = PositionType.Relative;
        topExt.InsetTop = LayoutLength.Px(-25f);
        arena.AppendChild(card, topProtruder);

        engine.ComputeLayout(arena, root, 400f, 400f);
        Assert.Equal(root, engine.HitTest(arena, root, 60f, 10f));
    }

    [Fact]
    public void FlexGrownScrollContainer_AndScrollableTextLeaf_ComputeAccurateBounds()
    {
        var arena = new NodeArena();
        var engine = new FlexLayoutEngine(DeterministicGridTextMeasurer.Instance);

        var root = arena.CreateNode(ElementTag.Root, "AppShell");

        var header = arena.CreateNode(ElementTag.Div, "Header");
        arena.GetLayoutSpec(header) = new NodeLayoutSpec { HasExplicitHeight = true, Height = 50f };
        arena.AppendChild(root, header);

        // Flex-grown scroll body gets 300 - 50 - 40 = 210px height automatically (FlexShrink = 1 allows shrinking below 380px content height)
        var body = arena.CreateNode(ElementTag.ScrollView, "ScrollBody");
        arena.GetLayoutSpec(body) = new NodeLayoutSpec { FlexGrow = 1f, FlexShrink = 1f, Padding = EdgeInsets.All(10f) };
        LayoutStyleTable.Edit(arena, body).SetOverflow(OverflowMode.Hidden, OverflowMode.Scroll);
        arena.AppendChild(root, body);

        for (var i = 0; i < 6; i++)
        {
            var row = arena.CreateNode(ElementTag.Div, $"Row{i}");
            arena.GetLayoutSpec(row) = new NodeLayoutSpec { HasExplicitHeight = true, Height = 60f };
            arena.AppendChild(body, row);
        }

        var footer = arena.CreateNode(ElementTag.Div, "Footer");
        arena.GetLayoutSpec(footer) = new NodeLayoutSpec { HasExplicitHeight = true, Height = 40f };
        arena.AppendChild(root, footer);

        engine.ComputeLayout(arena, root, 400f, 300f);

        Assert.Equal(new LayoutRect(0f, 50f, 400f, 210f), arena.GetBoxModel(body).BorderBox);
        var bodyBounds = engine.GetScrollBounds(arena, body);
        Assert.Equal(210f, bodyBounds.ViewportHeight, 0.01f);
        // 10 top pad + 6*60 + 10 bottom pad = 380 -> MaxScrollY = 170
        Assert.Equal(380f, bodyBounds.ScrollContentHeight, 0.01f);
        Assert.Equal(170f, bodyBounds.MaxScrollY, 0.01f);

        // Scrollable Text leaf node (width 100px, height 30px, 40 chars * 10px = 400px -> 4 wrapped lines * 21px = 84px)
        var textScroll = arena.CreateNode(ElementTag.Text, "ScrollText");
        arena.GetLayoutSpec(textScroll) = new NodeLayoutSpec { HasExplicitWidth = true, HasExplicitHeight = true, Width = 100f, Height = 30f };
        arena.SetText(textScroll, new string('A', 40));
        LayoutStyleTable.Edit(arena, textScroll).SetOverflow(OverflowMode.Hidden, OverflowMode.Scroll);
        arena.AppendChild(root, textScroll);

        engine.ComputeLayout(arena, root, 400f, 300f);
        var textBounds = engine.GetScrollBounds(arena, textScroll);
        Assert.Equal(84f, textBounds.ScrollContentHeight, 0.01f);
        Assert.Equal(54f, textBounds.MaxScrollY, 0.01f);
    }

    [Fact]
    public void HitTest_ScrolledContainerTranslatesCoordinatesAlongBothAxesAndRejectsScrolledOutChildren()
    {
        var arena = new NodeArena();
        var engine = new FlexLayoutEngine();

        var root = arena.CreateNode(ElementTag.Root, "Root");

        var scroller = arena.CreateNode(ElementTag.ScrollView, "Scroller");
        arena.GetLayoutSpec(scroller) = new NodeLayoutSpec
        {
            HasExplicitWidth = true,
            HasExplicitHeight = true,
            Width = 200f,
            Height = 100f,
            Margin = new EdgeInsets(20f, 0f, 0f, 30f) // BorderBox=(30, 20, 200, 100)
        };
        LayoutStyleTable.Edit(arena, scroller).SetOverflow(OverflowMode.Scroll);
        arena.AppendChild(root, scroller);

        // 6 vertical rows, each 50px tall, each containing two 150px wide columns (total content 300 x 300)
        var leftCells = new NodeId[6];
        var rightCells = new NodeId[6];
        for (var r = 0; r < 6; r++)
        {
            var row = arena.CreateNode(ElementTag.Div, $"Row{r}");
            arena.GetLayoutSpec(row) = new NodeLayoutSpec
            {
                IsFlexRow = true,
                HasExplicitWidth = true,
                HasExplicitHeight = true,
                Width = 300f,
                Height = 50f
            };
            arena.AppendChild(scroller, row);

            leftCells[r] = arena.CreateNode(ElementTag.Button, $"L{r}");
            arena.GetLayoutSpec(leftCells[r]) = new NodeLayoutSpec { HasExplicitWidth = true, HasExplicitHeight = true, Width = 150f, Height = 50f };
            arena.AppendChild(row, leftCells[r]);

            rightCells[r] = arena.CreateNode(ElementTag.Button, $"R{r}");
            arena.GetLayoutSpec(rightCells[r]) = new NodeLayoutSpec { HasExplicitWidth = true, HasExplicitHeight = true, Width = 150f, Height = 50f };
            arena.AppendChild(row, rightCells[r]);
        }

        engine.ComputeLayout(arena, root, 500f, 500f);
        var bounds = engine.GetScrollBounds(arena, scroller);
        Assert.Equal(100f, bounds.MaxScrollX, 0.01f); // 300 - 200
        Assert.Equal(200f, bounds.MaxScrollY, 0.01f); // 300 - 100

        // Screen probe (80, 45) -> inside scroller at local (50, 25) -> hits L0
        Assert.Equal(leftCells[0], engine.HitTest(arena, root, 80f, 45f));
        // Below scroller at (80, 145) -> Row2 is clipped -> hits Root
        Assert.Equal(root, engine.HitTest(arena, root, 80f, 145f));

        // Scroll down by 125px: local Y=25 becomes content Y=150 (Row 3: 150..200)!
        Assert.True(engine.SetScrollOffset(arena, scroller, 0f, 125f));
        Assert.Equal(leftCells[3], engine.HitTest(arena, root, 80f, 45f));
        // Row 0 scrolled above scroller (visual Y = 20 - 125 = -105) and Row 1 (visual Y = -55.. -5), Row 2 (visual Y = -5..45)
        // Above scroller top at (80, 10) where Row 2's top edge sits visually -> clipped! Must hit Root!
        Assert.Equal(root, engine.HitTest(arena, root, 80f, 10f));

        // Scroll right by 100px as well: local X=80 becomes content X=180 (rightCells: 150..300)!
        Assert.True(engine.ScrollBy(arena, scroller, 100f, 0f));
        Assert.Equal(rightCells[3], engine.HitTest(arena, root, 110f, 45f));
        // Probe at left edge (40, 45) -> local X=10 + scrollX=100 = 110 -> still leftCells[3]
        Assert.Equal(leftCells[3], engine.HitTest(arena, root, 40f, 45f));
    }

    [Fact]
    public void HitTest_NestedScrollContainersComposeOffsetsAndIntersectClipRects()
    {
        var arena = new NodeArena();
        var engine = new FlexLayoutEngine();

        var root = arena.CreateNode(ElementTag.Root, "Root");

        // OuterScroll: (20, 20, 300, 200), Padding=All(10)
        var outerScroll = arena.CreateNode(ElementTag.ScrollView, "OuterScroll");
        arena.GetLayoutSpec(outerScroll) = new NodeLayoutSpec
        {
            HasExplicitWidth = true,
            HasExplicitHeight = true,
            Width = 300f,
            Height = 200f,
            Margin = new EdgeInsets(20f, 0f, 0f, 20f),
            Padding = EdgeInsets.All(10f)
        };
        LayoutStyleTable.Edit(arena, outerScroll).SetOverflow(OverflowMode.Scroll);
        arena.AppendChild(root, outerScroll);

        // Top spacer inside OuterScroll: height 120 (Y = 30..150)
        var spacer = arena.CreateNode(ElementTag.Div, "Spacer");
        arena.GetLayoutSpec(spacer) = new NodeLayoutSpec { HasExplicitWidth = true, HasExplicitHeight = true, Width = 200f, Height = 120f };
        arena.AppendChild(outerScroll, spacer);

        // InnerScroll: layout BorderBox=(30, 150, 200, 120), Border=All(2), Padding=All(8) -> PaddingBox=(32, 152, 196, 116)
        var innerScroll = arena.CreateNode(ElementTag.ScrollView, "InnerScroll");
        arena.GetLayoutSpec(innerScroll) = new NodeLayoutSpec
        {
            HasExplicitWidth = true,
            HasExplicitHeight = true,
            Width = 200f,
            Height = 120f,
            Border = EdgeInsets.All(2f),
            Padding = EdgeInsets.All(8f)
        };
        LayoutStyleTable.Edit(arena, innerScroll).SetOverflow(OverflowMode.Scroll);
        arena.AppendChild(outerScroll, innerScroll);

        // Bottom spacer so OuterScroll has extra scrollable height
        var bottomSpacer = arena.CreateNode(ElementTag.Div, "BottomSpacer");
        arena.GetLayoutSpec(bottomSpacer) = new NodeLayoutSpec { HasExplicitWidth = true, HasExplicitHeight = true, Width = 200f, Height = 200f };
        arena.AppendChild(outerScroll, bottomSpacer);

        // Items inside InnerScroll: each 100x40 starting at content Y = 160
        // Item0: 160..200, Item1: 200..240, Item2: 240..280, Item3: 280..320, Item4: 320..360
        var items = new NodeId[5];
        for (var i = 0; i < 5; i++)
        {
            items[i] = arena.CreateNode(ElementTag.Button, $"InnerItem{i}");
            arena.GetLayoutSpec(items[i]) = new NodeLayoutSpec { HasExplicitWidth = true, HasExplicitHeight = true, Width = 100f, Height = 40f };
            arena.AppendChild(innerScroll, items[i]);
        }

        engine.ComputeLayout(arena, root, 500f, 500f);

        // Scroll OuterScroll by 100 -> InnerScroll visual BorderBox = (30, 50, 200, 120), visual clip = (32, 52, 196, 116)
        // Scroll InnerScroll by 60 -> total scroll for inner items = 160!
        Assert.True(engine.SetScrollOffset(arena, outerScroll, 0f, 100f));
        Assert.True(engine.SetScrollOffset(arena, innerScroll, 0f, 60f));

        // Screen (80, 90):
        //   OuterScroll clip (20..320, 20..220): PASS -> +100 => (80, 190)
        //   InnerScroll clip (32..228, 152..268): PASS -> +60 => (80, 250)
        //   InnerItem2 (40..140, 240..280): HIT!
        Assert.Equal(items[2], engine.HitTest(arena, root, 80f, 90f));

        var hitStack = new List<NodeId>();
        LayoutStacking.HitTestAll(arena, root, 80f, 90f, hitStack);
        Assert.Equal([items[2], innerScroll, outerScroll, root], hitStack);

        // Screen (80, 35): inside OuterScroll, ABOVE InnerScroll visual top (52).
        // InnerItem0 visual Y = 160 - 160 = 0..40 overlaps Y=35, but InnerScroll clips it -> hits Spacer (visual Y=-70..50)!
        Assert.Equal(spacer, engine.HitTest(arena, root, 80f, 35f));

        // Now scroll OuterScroll only by 10 -> InnerScroll visual BorderBox = (30, 140, 200, 120) -> bottom protrudes to Y=260 past OuterScroll bottom (220)!
        Assert.True(engine.SetScrollOffset(arena, outerScroll, 0f, 10f));
        // Screen (80, 235) is inside InnerScroll's visual rect (140..260), but OUTSIDE OuterScroll's clip (20..220) -> MUST hit Root!
        Assert.Equal(root, engine.HitTest(arena, root, 80f, 235f));
    }

    [Fact]
    public void HitTest_PositionFixedEscapesAncestorScrollAndClip_WhilePreservingOwnInnerScroll()
    {
        var arena = new NodeArena();
        var engine = new FlexLayoutEngine();

        var root = arena.CreateNode(ElementTag.Root, "Root");

        // Small scroll container at (0, 0, 150, 150)
        var outerScroll = arena.CreateNode(ElementTag.ScrollView, "OuterScroll");
        arena.GetLayoutSpec(outerScroll) = new NodeLayoutSpec
        {
            HasExplicitWidth = true,
            HasExplicitHeight = true,
            Width = 150f,
            Height = 150f
        };
        LayoutStyleTable.Edit(arena, outerScroll).SetOverflow(OverflowMode.Scroll);
        arena.AppendChild(root, outerScroll);

        var filler = arena.CreateNode(ElementTag.Div, "Filler");
        arena.GetLayoutSpec(filler) = new NodeLayoutSpec { HasExplicitWidth = true, HasExplicitHeight = true, Width = 150f, Height = 600f };
        arena.AppendChild(outerScroll, filler);

        // position: fixed modal nested inside OuterScroll, anchored to viewport (250, 200, 200, 160)
        var fixedModal = arena.CreateNode(ElementTag.Div, "FixedModal");
        arena.GetLayoutSpec(fixedModal) = new NodeLayoutSpec
        {
            HasExplicitWidth = true,
            HasExplicitHeight = true,
            Width = 200f,
            Height = 160f
        };
        ref var modalExt = ref LayoutStyleTable.Edit(arena, fixedModal);
        modalExt.Position = PositionType.Fixed;
        modalExt.InsetLeft = LayoutLength.Px(250f);
        modalExt.InsetTop = LayoutLength.Px(200f);
        arena.AppendChild(outerScroll, fixedModal);

        // Static button inside FixedModal at (250, 200, 200, 40) -> MUST also escape OuterScroll!
        var modalHeaderBtn = arena.CreateNode(ElementTag.Button, "ModalHeaderBtn");
        arena.GetLayoutSpec(modalHeaderBtn) = new NodeLayoutSpec { HasExplicitWidth = true, HasExplicitHeight = true, Width = 200f, Height = 40f };
        arena.AppendChild(fixedModal, modalHeaderBtn);

        // Inner scroll list inside FixedModal at (250, 240, 200, 120)
        var modalInnerScroll = arena.CreateNode(ElementTag.ScrollView, "ModalInnerScroll");
        arena.GetLayoutSpec(modalInnerScroll) = new NodeLayoutSpec { HasExplicitWidth = true, HasExplicitHeight = true, Width = 200f, Height = 120f };
        LayoutStyleTable.Edit(arena, modalInnerScroll).SetOverflow(OverflowMode.Scroll);
        arena.AppendChild(fixedModal, modalInnerScroll);

        var modalItem0 = arena.CreateNode(ElementTag.Button, "ModalItem0");
        arena.GetLayoutSpec(modalItem0) = new NodeLayoutSpec { HasExplicitWidth = true, HasExplicitHeight = true, Width = 200f, Height = 80f };
        arena.AppendChild(modalInnerScroll, modalItem0);

        var modalItem1 = arena.CreateNode(ElementTag.Button, "ModalItem1");
        arena.GetLayoutSpec(modalItem1) = new NodeLayoutSpec { HasExplicitWidth = true, HasExplicitHeight = true, Width = 200f, Height = 80f };
        arena.AppendChild(modalInnerScroll, modalItem1);

        var modalItem2 = arena.CreateNode(ElementTag.Button, "ModalItem2");
        arena.GetLayoutSpec(modalItem2) = new NodeLayoutSpec { HasExplicitWidth = true, HasExplicitHeight = true, Width = 200f, Height = 80f };
        arena.AppendChild(modalInnerScroll, modalItem2);

        engine.ComputeLayout(arena, root, 600f, 500f);

        // Scroll OuterScroll heavily (300px) — FixedModal & its subtree must stay fixed at viewport coords!
        Assert.True(engine.SetScrollOffset(arena, outerScroll, 0f, 300f));

        Assert.Equal(modalHeaderBtn, engine.HitTest(arena, root, 300f, 220f));
        Assert.Equal(modalItem0, engine.HitTest(arena, root, 300f, 260f));
        // Below FixedModal bottom (Y=360) where ModalItem2 protrudes -> clipped by ModalInnerScroll -> hits Root!
        Assert.Equal(root, engine.HitTest(arena, root, 300f, 390f));

        // Scroll ModalInnerScroll by 100px -> screen (300, 260) becomes content Y = 240 + 20 + 100 = 360 -> hits ModalItem1 (320..400)!
        Assert.True(engine.SetScrollOffset(arena, modalInnerScroll, 0f, 100f));
        Assert.Equal(modalItem1, engine.HitTest(arena, root, 300f, 260f));
        // ModalItem0 scrolled up into ModalHeaderBtn region (Y=220) is clipped by ModalInnerScroll -> still hits ModalHeaderBtn!
        Assert.Equal(modalHeaderBtn, engine.HitTest(arena, root, 300f, 220f));
    }

    [Fact]
    public void RelayoutBoundary_InsideScrollContainer_UpdatesOuterScrollBoundsOnCutoff()
    {
        var arena = new NodeArena();
        var engine = new FlexLayoutEngine();

        var root = arena.CreateNode(ElementTag.Root, "Root");

        var scroller = arena.CreateNode(ElementTag.ScrollView, "Scroller");
        arena.GetLayoutSpec(scroller) = new NodeLayoutSpec { HasExplicitWidth = true, HasExplicitHeight = true, Width = 200f, Height = 100f };
        LayoutStyleTable.Edit(arena, scroller).SetOverflow(OverflowMode.Scroll);
        arena.AppendChild(root, scroller);

        // Fixed-size RelayoutBoundary with overflow: visible whose inner child overflows it
        var boundary = arena.CreateNode(ElementTag.Div, "Boundary");
        arena.SetBoundaries(boundary, NodeBoundaryFlags.RelayoutBoundary);
        arena.GetLayoutSpec(boundary) = new NodeLayoutSpec { HasExplicitWidth = true, HasExplicitHeight = true, Width = 200f, Height = 80f };
        arena.AppendChild(scroller, boundary);

        var inner = arena.CreateNode(ElementTag.Div, "Inner");
        arena.GetLayoutSpec(inner) = new NodeLayoutSpec { HasExplicitWidth = true, HasExplicitHeight = true, Width = 200f, Height = 120f };
        arena.AppendChild(boundary, inner);

        engine.ComputeLayout(arena, root, 400f, 400f);
        Assert.Equal(20f, engine.GetScrollBounds(arena, scroller).MaxScrollY, 0.01f);

        // Grow inner inside the RelayoutBoundary: cutoff succeeds (scroller not relaid out), yet scroller's MaxScrollY updates to 160!
        arena.GetLayoutSpec(inner).Height = 260f;
        arena.MarkDirty(inner, DirtyFlags.Layout);
        var inc = engine.ComputeLayout(arena, root, 400f, 400f);
        Assert.Equal(2, inc.NodesLaidOut); // only Boundary + Inner
        Assert.Equal(1, engine.LastPassCacheStats.RelayoutBoundaryCutoffs);
        Assert.Equal(160f, engine.GetScrollBounds(arena, scroller).MaxScrollY, 0.01f);
    }

    [Fact]
    public void RenderFramePipeline_OverflowClipScrollDeferredFixedAndRepaintBoundary_RecordExpectedDisplayList()
    {
        var arena = new NodeArena();
        var scheduler = new ReactiveScheduler();
        var layout = new FlexLayoutEngine();
        using var backend = new CapturingBackend();
        var pipeline = new RenderFramePipeline(arena, scheduler, layout, backend);

        var root = arena.CreateNode(ElementTag.Root, "Root");

        // 1. overflow: hidden rounded card (Border=2, BorderRadius=10 -> PushClipRRect with innerRadius=8)
        var hiddenCard = arena.CreateNode(ElementTag.Div, "HiddenCard");
        arena.GetLayoutSpec(hiddenCard) = new NodeLayoutSpec
        {
            HasExplicitWidth = true,
            HasExplicitHeight = true,
            Width = 104f,
            Height = 64f,
            Border = EdgeInsets.All(2f)
        };
        ref var hiddenVisual = ref arena.GetVisualStyle(hiddenCard);
        hiddenVisual.BackgroundRgba = ColorRgba.FromHex("#222222").Packed;
        hiddenVisual.BorderColorRgba = ColorRgba.FromHex("#555555").Packed;
        hiddenVisual.BorderRadius = 10f;
        LayoutStyleTable.Edit(arena, hiddenCard).SetOverflow(OverflowMode.Hidden);
        arena.AppendChild(root, hiddenCard);

        var hiddenChild = arena.CreateNode(ElementTag.Div, "HiddenChild");
        arena.GetLayoutSpec(hiddenChild) = new NodeLayoutSpec { HasExplicitWidth = true, HasExplicitHeight = true, Width = 200f, Height = 200f };
        arena.GetVisualStyle(hiddenChild).BackgroundRgba = ColorRgba.FromHex("#FF4D4F").Packed;
        arena.AppendChild(hiddenCard, hiddenChild);

        // 2. overflow: scroll container with child RepaintBoundary + position: fixed overlay inside
        var scroller = arena.CreateNode(ElementTag.ScrollView, "Scroller");
        arena.GetLayoutSpec(scroller) = new NodeLayoutSpec
        {
            HasExplicitWidth = true,
            HasExplicitHeight = true,
            Width = 200f,
            Height = 100f
        };
        arena.GetVisualStyle(scroller).BackgroundRgba = ColorRgba.FromHex("#141414").Packed;
        LayoutStyleTable.Edit(arena, scroller).SetOverflow(OverflowMode.Scroll);
        arena.AppendChild(root, scroller);

        var cachedContent = arena.CreateNode(ElementTag.Div, "CachedScrollContent");
        arena.SetBoundaries(cachedContent, NodeBoundaryFlags.RepaintBoundary);
        arena.GetLayoutSpec(cachedContent) = new NodeLayoutSpec { HasExplicitWidth = true, HasExplicitHeight = true, Width = 260f, Height = 300f };
        arena.GetVisualStyle(cachedContent).BackgroundRgba = ColorRgba.FromHex("#1677FF").Packed;
        arena.AppendChild(scroller, cachedContent);

        // position: fixed badge nested INSIDE a cached RepaintBoundary child under Scroller!
        var nestedFixedBadge = arena.CreateNode(ElementTag.Div, "NestedFixedBadge");
        arena.GetLayoutSpec(nestedFixedBadge) = new NodeLayoutSpec { HasExplicitWidth = true, HasExplicitHeight = true, Width = 60f, Height = 24f };
        arena.GetVisualStyle(nestedFixedBadge).BackgroundRgba = ColorRgba.FromHex("#FAAD14").Packed;
        ref var nestedFixedExt = ref LayoutStyleTable.Edit(arena, nestedFixedBadge);
        nestedFixedExt.Position = PositionType.Fixed;
        nestedFixedExt.InsetLeft = LayoutLength.Px(260f);
        nestedFixedExt.InsetTop = LayoutLength.Px(12f);
        arena.AppendChild(cachedContent, nestedFixedBadge);

        var fixedToast = arena.CreateNode(ElementTag.Div, "FixedToast");
        arena.GetLayoutSpec(fixedToast) = new NodeLayoutSpec { HasExplicitWidth = true, HasExplicitHeight = true, Width = 90f, Height = 30f };
        arena.GetVisualStyle(fixedToast).BackgroundRgba = ColorRgba.FromHex("#52C41A").Packed;
        ref var toastExt = ref LayoutStyleTable.Edit(arena, fixedToast);
        toastExt.Position = PositionType.Fixed;
        toastExt.InsetRight = LayoutLength.Px(10f);
        toastExt.InsetBottom = LayoutLength.Px(10f);
        arena.AppendChild(scroller, fixedToast);

        // Initial frame (scroll = 0,0)
        var frame1 = pipeline.TickFrame(root, 400f, 300f);
        Assert.False(frame1.Skipped);
        Assert.Equal(1, pipeline.GetBoundaryRecordCount(cachedContent));

        // Verify HiddenCard emitted PushClipRRect with padding box (2, 2, 100, 60) and inner radius 8
        var cmds1 = backend.LastCommands;
        var hiddenClipIdx = cmds1.FindIndex(c => c.Kind == DisplayListCommandKind.PushClipRRect);
        Assert.True(hiddenClipIdx >= 0);
        Assert.Equal(new LayoutRect(2f, 2f, 100f, 60f), cmds1[hiddenClipIdx].Rect);
        Assert.Equal(8f, cmds1[hiddenClipIdx].Radius, 0.001f);

        // Scroll scroller to (15, 45) -> must emit PushClipRect + PushTransform(-15, -45), defer FixedToast AFTER PopClip,
        // lay out 0 nodes, and get a 100% RepaintBoundary cache HIT on CachedScrollContent!
        Assert.True(layout.SetScrollOffset(arena, scroller, 15f, 45f));
        var frame2 = pipeline.TickFrame(root, 400f, 300f);
        Assert.False(frame2.Skipped);
        Assert.Equal(0, frame2.NodesLaidOut);
        Assert.Equal(1, pipeline.GetBoundaryRecordCount(cachedContent));
        Assert.Equal(1, pipeline.RepaintBoundaryCacheHits);

        var cmds2 = backend.LastCommands;
        var scrollClipIdx = cmds2.FindIndex(c => c.Kind == DisplayListCommandKind.PushClipRect && c.Rect == new LayoutRect(0f, 64f, 200f, 100f));
        Assert.True(scrollClipIdx >= 0);
        Assert.Equal(DisplayListCommandKind.PushTransform, cmds2[scrollClipIdx + 1].Kind);
        Assert.Equal(-15f, cmds2[scrollClipIdx + 1].Rect.X, 0.001f);
        Assert.Equal(-45f, cmds2[scrollClipIdx + 1].Rect.Y, 0.001f);

        var drawLayerIdx = cmds2.FindIndex(scrollClipIdx, c => c.Kind == DisplayListCommandKind.DrawLayer && c.LayerId == cachedContent.RawValue);
        var popTransformIdx = cmds2.FindIndex(scrollClipIdx, c => c.Kind == DisplayListCommandKind.PopTransform);
        var popClipIdx = cmds2.FindIndex(popTransformIdx, c => c.Kind == DisplayListCommandKind.PopClip);
        var nestedFixedDrawIdx = cmds2.FindIndex(c => c.Kind == DisplayListCommandKind.DrawRect && c.ColorRgba == ColorRgba.FromHex("#FAAD14").Packed);
        var fixedDrawIdx = cmds2.FindIndex(c => c.Kind == DisplayListCommandKind.DrawRect && c.ColorRgba == ColorRgba.FromHex("#52C41A").Packed);

        Assert.True(scrollClipIdx < drawLayerIdx && drawLayerIdx < popTransformIdx && popTransformIdx < popClipIdx);
        // BOTH NestedFixedBadge (from cached RepaintBoundary child on cache HIT!) and FixedToast MUST draw AFTER Scroller's PopClip at viewport coords!
        Assert.True(nestedFixedDrawIdx > popClipIdx);
        Assert.Equal(new LayoutRect(260f, 12f, 60f, 24f), cmds2[nestedFixedDrawIdx].Rect);
        Assert.True(fixedDrawIdx > popClipIdx);
        Assert.Equal(new LayoutRect(300f, 260f, 90f, 30f), cmds2[fixedDrawIdx].Rect);
        // Verify NestedFixedBadge was NOT baked into CachedScrollContent's cached layer DisplayList
        Assert.True(backend.LastLayers.TryGetValue(cachedContent.RawValue, out var cachedContentLayerCmds));
        Assert.DoesNotContain(cachedContentLayerCmds, c => c.ColorRgba == ColorRgba.FromHex("#FAAD14").Packed);

        // 10 more scroll steps keep CachedScrollContent at 100% cache hit (record count still 1, 0 nodes laid out)
        for (var i = 0; i < 10; i++)
        {
            Assert.True(layout.ScrollBy(arena, scroller, 2f, 5f));
            var step = pipeline.TickFrame(root, 400f, 300f);
            Assert.False(step.Skipped);
            Assert.Equal(0, step.NodesLaidOut);
        }
        Assert.Equal(1, pipeline.GetBoundaryRecordCount(cachedContent));
        Assert.Equal(11, pipeline.RepaintBoundaryCacheHits);

        // Promote Scroller itself to a RepaintBoundary -> scrolling updates its cached layer cleanly,
        // while BOTH FixedToast (direct child of Scroller) and NestedFixedBadge (inside CachedScrollContent)
        // STILL escape Scroller's clip/layer and render at exact viewport coordinates!
        arena.SetBoundaries(scroller, NodeBoundaryFlags.RepaintBoundary);
        arena.MarkDirty(scroller, DirtyFlags.Paint);
        Assert.False(pipeline.TickFrame(root, 400f, 300f).Skipped);
        Assert.Equal(1, pipeline.GetBoundaryRecordCount(scroller));

        Assert.True(layout.ScrollBy(arena, scroller, 0f, 10f));
        Assert.False(pipeline.TickFrame(root, 400f, 300f).Skipped);
        Assert.Equal(2, pipeline.GetBoundaryRecordCount(scroller));
        Assert.Equal(1, pipeline.GetBoundaryRecordCount(cachedContent)); // inner RepaintBoundary STILL cached!

        var cmdsRbScroll = backend.LastCommands;
        var scrollerLayerIdx = cmdsRbScroll.FindIndex(c => c.Kind == DisplayListCommandKind.DrawLayer && c.LayerId == scroller.RawValue);
        var rbFixedToastIdx = cmdsRbScroll.FindIndex(c => c.Kind == DisplayListCommandKind.DrawRect && c.ColorRgba == ColorRgba.FromHex("#52C41A").Packed);
        var rbNestedFixedIdx = cmdsRbScroll.FindIndex(c => c.Kind == DisplayListCommandKind.DrawRect && c.ColorRgba == ColorRgba.FromHex("#FAAD14").Packed);
        Assert.True(scrollerLayerIdx >= 0);
        Assert.True(rbFixedToastIdx > scrollerLayerIdx);
        Assert.Equal(new LayoutRect(300f, 260f, 90f, 30f), cmdsRbScroll[rbFixedToastIdx].Rect);
        Assert.True(rbNestedFixedIdx > scrollerLayerIdx);
        Assert.Equal(new LayoutRect(260f, 12f, 60f, 24f), cmdsRbScroll[rbNestedFixedIdx].Rect);

        // Verify neither fixed node was baked inside Scroller's cached RepaintBoundary layer!
        Assert.True(backend.LastLayers.TryGetValue(scroller.RawValue, out var scrollerLayerCmds));
        Assert.DoesNotContain(scrollerLayerCmds, c => c.ColorRgba == ColorRgba.FromHex("#52C41A").Packed);
        Assert.DoesNotContain(scrollerLayerCmds, c => c.ColorRgba == ColorRgba.FromHex("#FAAD14").Packed);
        // Verify Scroller's cached layer still emits its own PushClipRect + PushTransform(-scrollX, -scrollY)
        var layerTransformIdx = scrollerLayerCmds.FindIndex(c => c.Kind == DisplayListCommandKind.PushTransform);
        Assert.True(layerTransformIdx > 0);
        Assert.Equal(-35f, scrollerLayerCmds[layerTransformIdx].Rect.X, 0.001f);
        Assert.Equal(-105f, scrollerLayerCmds[layerTransformIdx].Rect.Y, 0.001f);

        // Next clean frame with explicit repaint request hits Scroller's RepaintBoundary cache AND STILL emits both fixed overlays!
        pipeline.RequestFrame();
        Assert.False(pipeline.TickFrame(root, 400f, 300f).Skipped);
        Assert.Equal(2, pipeline.GetBoundaryRecordCount(scroller));
        var cmdsRbHit = backend.LastCommands;
        Assert.Contains(cmdsRbHit, c => c.Kind == DisplayListCommandKind.DrawRect && c.ColorRgba == ColorRgba.FromHex("#52C41A").Packed && c.Rect == new LayoutRect(300f, 260f, 90f, 30f));
        Assert.Contains(cmdsRbHit, c => c.Kind == DisplayListCommandKind.DrawRect && c.ColorRgba == ColorRgba.FromHex("#FAAD14").Packed && c.Rect == new LayoutRect(260f, 12f, 60f, 24f));
    }

    private sealed class CapturingBackend : IRenderBackend
    {
        public List<DisplayListCommand> LastCommands { get; } = new();
        public Dictionary<uint, List<DisplayListCommand>> LastLayers { get; } = new();
        public string BackendName => nameof(CapturingBackend);
        public RenderExecutionMode ExecutionMode => RenderExecutionMode.SingleThreaded;

        public void SubmitFrame(DisplayList displayList, float viewportWidth, float viewportHeight, float scaleFactor)
        {
            LastCommands.Clear();
            LastLayers.Clear();
            CaptureRecursive(displayList, displayList, LastCommands);
        }

        private void CaptureRecursive(DisplayList rootList, DisplayList source, List<DisplayListCommand> destination)
        {
            for (var i = 0; i < source.CommandCount; i++)
            {
                var cmd = source.Commands[i];
                destination.Add(cmd);
                if (cmd.Kind == DisplayListCommandKind.DrawLayer
                    && rootList.TryGetLayer(cmd.LayerId, out var layer)
                    && layer is not null
                    && !LastLayers.ContainsKey(cmd.LayerId))
                {
                    var layerList = new List<DisplayListCommand>(layer.CommandCount);
                    LastLayers[cmd.LayerId] = layerList;
                    CaptureRecursive(rootList, layer, layerList);
                }
            }
        }

        public GpuCacheStats GetCacheStats() => new(BackendName, 0, 0, 0, 0);
        public void Dispose() { }
    }
}

/// <summary>Zero-allocation steady-state verification for M3-06 scroll frames and nested scroll hit-testing.</summary>
[Collection(nameof(AllocationTestGroup))]
public sealed class LayoutOverflowZeroAllocTests
{
    [Fact]
    public void ScrollByTickFrame_AndNestedScrollHitTest_AllocateZeroBytesInSteadyState()
    {
        var arena = new NodeArena();
        var scheduler = new ReactiveScheduler();
        var layout = new FlexLayoutEngine();
        using var backend = new ZeroAllocCountingBackend();
        var pipeline = new RenderFramePipeline(arena, scheduler, layout, backend);

        var root = arena.CreateNode(ElementTag.Root, "Root");
        var scroller = arena.CreateNode(ElementTag.ScrollView, "Scroller");
        arena.GetLayoutSpec(scroller) = new NodeLayoutSpec { HasExplicitWidth = true, HasExplicitHeight = true, Width = 300f, Height = 150f };
        LayoutStyleTable.Edit(arena, scroller).SetOverflow(OverflowMode.Scroll);
        arena.AppendChild(root, scroller);

        var content = arena.CreateNode(ElementTag.Div, "Content");
        arena.SetBoundaries(content, NodeBoundaryFlags.RepaintBoundary);
        arena.GetLayoutSpec(content) = new NodeLayoutSpec { HasExplicitWidth = true, HasExplicitHeight = true, Width = 300f, Height = 1200f };
        arena.GetVisualStyle(content).BackgroundRgba = ColorRgba.FromHex("#1677FF").Packed;
        arena.AppendChild(scroller, content);

        var targetBtn = arena.CreateNode(ElementTag.Button, "Btn");
        arena.GetLayoutSpec(targetBtn) = new NodeLayoutSpec { HasExplicitWidth = true, HasExplicitHeight = true, Width = 120f, Height = 40f };
        arena.AppendChild(content, targetBtn);

        var fixedOverlay = arena.CreateNode(ElementTag.Div, "FixedOverlay");
        arena.GetLayoutSpec(fixedOverlay) = new NodeLayoutSpec { HasExplicitWidth = true, HasExplicitHeight = true, Width = 60f, Height = 20f };
        arena.GetVisualStyle(fixedOverlay).BackgroundRgba = ColorRgba.FromHex("#52C41A").Packed;
        ref var fixedExt = ref LayoutStyleTable.Edit(arena, fixedOverlay);
        fixedExt.Position = PositionType.Fixed;
        fixedExt.InsetRight = LayoutLength.Px(8f);
        fixedExt.InsetBottom = LayoutLength.Px(8f);
        arena.AppendChild(content, fixedOverlay);

        Assert.False(pipeline.TickFrame(root, 400f, 300f).Skipped);

        // Warmup JIT & pooled buffers
        for (var i = 0; i < 64; i++)
        {
            layout.SetScrollOffset(arena, scroller, 0f, (i % 20) * 10f);
            pipeline.TickFrame(root, 400f, 300f);
            _ = layout.HitTest(arena, root, 50f, 20f);
        }

        var gen0Before = GC.CollectionCount(0);
        var gen1Before = GC.CollectionCount(1);
        var gen2Before = GC.CollectionCount(2);
        var bytesBefore = GC.GetAllocatedBytesForCurrentThread();

        long peakFrameBytes = 0;
        var laidOutTotal = 0;
        for (var i = 0; i < 100; i++)
        {
            layout.SetScrollOffset(arena, scroller, 0f, (i % 50) * 5f);
            var metrics = pipeline.TickFrame(root, 400f, 300f);
            laidOutTotal += metrics.NodesLaidOut;
            peakFrameBytes = Math.Max(peakFrameBytes, metrics.ManagedAllocatedBytesDelta);
            _ = layout.HitTest(arena, root, 50f, 20f);
        }

        var bytesDelta = GC.GetAllocatedBytesForCurrentThread() - bytesBefore;
        Assert.Equal(0L, bytesDelta);
        Assert.Equal(0L, peakFrameBytes);
        Assert.Equal(0, laidOutTotal);
        Assert.Equal(gen0Before, GC.CollectionCount(0));
        Assert.Equal(gen1Before, GC.CollectionCount(1));
        Assert.Equal(gen2Before, GC.CollectionCount(2));
        Assert.Equal(1, pipeline.GetBoundaryRecordCount(content));
    }

    [Fact]
    public void ScrollContainer_PreservesNaturalChildHeight_WhenDefaultFlexShrinkIsOne()
    {
        var arena = new NodeArena();
        var engine = new FlexLayoutEngine();
        var root = arena.CreateNode(ElementTag.Root, "Root");
        var scroller = arena.CreateNode(ElementTag.ScrollView, "Scroller");
        arena.GetLayoutSpec(scroller) = new NodeLayoutSpec { FlexGrow = 1f, FlexShrink = 1f };
        LayoutStyleTable.Edit(arena, scroller).SetOverflow(OverflowMode.Hidden, OverflowMode.Scroll);
        arena.AppendChild(root, scroller);

        // CreateNode initializes FlexShrink = 1f with HasFlexShrink = false (matching CSS default).
        var body = arena.CreateNode(ElementTag.Div, "Body");
        arena.AppendChild(scroller, body);
        for (var i = 0; i < 10; i++)
        {
            var row = arena.CreateNode(ElementTag.Div, $"Row{i}");
            ref var rs = ref arena.GetLayoutSpec(row);
            rs.HasExplicitHeight = true;
            rs.Height = 60f;
            arena.AppendChild(body, row);
        }

        engine.ComputeLayout(arena, root, 400f, 300f);

        Assert.Equal(300f, arena.GetBoxModel(scroller).BorderBox.Height, 0.1f);
        Assert.Equal(600f, arena.GetBoxModel(body).BorderBox.Height, 0.1f);
        var bounds = engine.GetScrollBounds(arena, scroller);
        Assert.Equal(600f, bounds.ScrollContentHeight, 0.1f);
        Assert.Equal(300f, bounds.MaxScrollY, 0.1f);
    }

    private sealed class ZeroAllocCountingBackend : IRenderBackend
    {
        public string BackendName => nameof(ZeroAllocCountingBackend);
        public RenderExecutionMode ExecutionMode => RenderExecutionMode.SingleThreaded;
        public void SubmitFrame(DisplayList displayList, float viewportWidth, float viewportHeight, float scaleFactor) { }
        public GpuCacheStats GetCacheStats() => new(BackendName, 0, 0, 0, 0);
        public void Dispose() { }
    }
}
