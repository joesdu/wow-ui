using System.Collections.ObjectModel;
using WowUI.Controls;
using WowUI.Core;
using WowUI.Layout;
using WowUI.Reactive;
using Xunit;

namespace WowUI.Tests;

/// <summary>
/// M7-01 deterministic test suite verifying inertial <see cref="ScrollViewController"/> /
/// <see cref="ScrollViewComponent"/>, layout-wired <see cref="VirtualListHost{TItem, TKey}"/>
/// (fixed 100,000-item and variable-height Fenwick tree), 12-placement <see cref="OverlayPositioner"/>,
/// and <see cref="PortalOverlayManager"/> multi-layer stack, dismissal, focus restore, and cleanup.
/// All animation/physics steps use deterministic controllable frame steps with zero wall-clock sleeps.
/// </summary>
public sealed class ControlsPrimitivesTests
{
    // -------------------------------------------------------------------------
    // 1. ScrollViewController & ScrollViewComponent (controllable-clock physics)
    // -------------------------------------------------------------------------

    [Fact]
    public void ScrollView_DesktopSmoothWheel_DeceleratesExponentiallyAndConvergesAccurately()
    {
        var (arena, root, scroller, content) = CreateVerticalScrollTree(viewportHeight: 200f, contentHeight: 1000f);
        using var controller = new ScrollViewController(arena, scroller, ScrollPhysicsProfile.DesktopSmooth);
        var layout = new FlexLayoutEngine();
        layout.ComputeLayout(arena, root, 400f, 400f);
        var scrolledCallbacks = 0;
        controller.Scrolled += (_, _) => scrolledCallbacks++;

        Assert.False(controller.IsAnimating);
        Assert.True(controller.HandleWheel(0f, 120f));
        Assert.True(controller.IsAnimating);

        // Non-finite / non-positive deltaMs must be safely ignored.
        Assert.True(controller.Advance(0.0));
        Assert.True(controller.Advance(-16.0));
        Assert.True(controller.Advance(double.NaN));
        Assert.True(controller.Advance(double.PositiveInfinity));
        Assert.Equal(0f, controller.ScrollOffsetY);

        // Step deterministically at 60Hz (16ms): verify strictly monotonic deceleration.
        var prevOffset = 0f;
        var prevStep = float.PositiveInfinity;
        var steps = 0;
        while (controller.Advance(16.0))
        {
            var current = controller.ScrollOffsetY;
            var stepDelta = current - prevOffset;
            Assert.True(stepDelta > 0f, $"Expected positive forward step at frame {steps}, got {stepDelta}.");
            Assert.True(stepDelta <= prevStep + 0.001f, $"Expected exponential deceleration: {stepDelta} <= {prevStep}.");
            prevStep = stepDelta;
            prevOffset = current;
            steps++;
            Assert.True(steps < 200, "DesktopSmooth wheel animation failed to settle within 200 frames.");
        }

        Assert.False(controller.IsAnimating);
        Assert.Equal(120f, controller.ScrollOffsetY, 0.25f);
        Assert.Equal(0f, controller.OverscrollY);
        Assert.True(scrolledCallbacks > 1);

        // Verify bubbling EventKind.Scroll dispatched from a child triggers wheel inertia.
        var scrollEvent = new RoutedEvent(EventKind.Scroll, content) { DeltaY = 80f };
        arena.DispatchEvent(scrollEvent);
        Assert.True(scrollEvent.IsPropagationStopped);
        Assert.True(controller.IsAnimating);

        var frames = 0;
        while (controller.Advance(16.0))
        {
            frames++;
            Assert.True(frames < 200);
        }

        Assert.Equal(200f, controller.ScrollOffsetY, 0.25f);

        // Layout must NOT have been dirtied by pure scrolling.
        Assert.Equal(0, layout.ComputeLayout(arena, root, 400f, 400f).NodesLaidOut);
    }

    [Fact]
    public void ScrollView_IosRubberBand_DragOverscrollAndFlingSpringBounceBack()
    {
        var (arena, root, scroller, content) = CreateVerticalScrollTree(viewportHeight: 200f, contentHeight: 1000f);
        using var controller = new ScrollViewController(
            arena,
            scroller,
            ScrollPhysicsProfile.IosRubberBand,
            overscrollVisualNode: content);
        var layout = new FlexLayoutEngine();
        layout.ComputeLayout(arena, root, 400f, 400f);

        // 1. Pull downward past top boundary (natural drag: pointer moves down -> scroll offset tries to go negative).
        controller.BeginDrag(100f, 100f, timestampMs: 0.0);
        Assert.True(controller.IsDragging);
        Assert.True(controller.UpdateDrag(100f, 260f, timestampMs: 16.0)); // +160px downward drag -> raw overscroll -160px

        Assert.Equal(0f, controller.ScrollOffsetY);
        Assert.True(controller.OverscrollY < -10f, $"Expected negative top overscroll, got {controller.OverscrollY}.");
        Assert.True(MathF.Abs(controller.OverscrollY) < 160f, $"Rubber-band should damp 160px drag, got {controller.OverscrollY}.");
        Assert.Equal(-controller.OverscrollY, arena.GetVisualStyle(content).TranslateY, 0.01f);

        // Release drag after resting (>100ms pause so release velocity is 0) -> critically-damped spring returns monotonically to 0.
        Assert.True(controller.EndDrag(timestampMs: 200.0));
        Assert.False(controller.IsDragging);
        Assert.True(controller.IsAnimating);

        var prevAbs = MathF.Abs(controller.OverscrollY);
        var bounceFrames = 0;
        while (controller.Advance(16.0))
        {
            Assert.Equal(0f, controller.ScrollOffsetY);
            Assert.True(controller.OverscrollY <= 0.001f, $"Critically damped spring should not overshoot past 0, got {controller.OverscrollY}.");
            var curAbs = MathF.Abs(controller.OverscrollY);
            Assert.True(curAbs <= prevAbs + 0.001f);
            prevAbs = curAbs;
            bounceFrames++;
            Assert.True(bounceFrames < 200);
        }

        Assert.Equal(0f, controller.OverscrollY);
        Assert.Equal(0f, arena.GetVisualStyle(content).TranslateY);

        // 2. High-speed downward fling hitting bottom boundary (MaxScrollY = 800): overshoots > 0 then springs back to 0.
        Assert.True(controller.ScrollTo(0f, 760f));
        controller.BeginDrag(100f, 300f, timestampMs: 0.0);
        Assert.True(controller.EndDragWithVelocity(0f, 2400f));

        var peakOverscroll = 0f;
        var flingFrames = 0;
        while (controller.Advance(16.0))
        {
            if (controller.OverscrollY > peakOverscroll)
            {
                peakOverscroll = controller.OverscrollY;
            }
            flingFrames++;
            Assert.True(flingFrames < 300);
        }

        Assert.True(peakOverscroll > 1f, $"Expected positive bottom bounce overscroll, got peak={peakOverscroll}.");
        Assert.Equal(800f, controller.ScrollOffsetY, 0.01f);
        Assert.Equal(0f, controller.OverscrollY);
        Assert.Equal(0f, controller.VelocityY);
    }

    [Fact]
    public void ScrollView_AndroidClamped_FlingDecaysAndHardClampsAtBoundaries()
    {
        var (arena, root, scroller, _) = CreateVerticalScrollTree(viewportHeight: 200f, contentHeight: 1200f);
        using var controller = new ScrollViewController(arena, scroller, ScrollPhysicsProfile.AndroidClamped);
        var layout = new FlexLayoutEngine();
        layout.ComputeLayout(arena, root, 400f, 400f);

        // Simulate rapid upward drag (3 frames of 40px each over 48ms -> ~2500 px/s scroll velocity).
        controller.BeginDrag(100f, 300f, timestampMs: 0.0);
        Assert.True(controller.UpdateDrag(100f, 260f, timestampMs: 16.0));
        Assert.True(controller.UpdateDrag(100f, 220f, timestampMs: 32.0));
        Assert.True(controller.UpdateDrag(100f, 180f, timestampMs: 48.0));
        Assert.Equal(120f, controller.ScrollOffsetY, 0.01f);

        Assert.True(controller.EndDrag(timestampMs: 48.0));
        Assert.True(controller.VelocityY > 1500f);

        var frames = 0;
        while (controller.Advance(16.0))
        {
            Assert.Equal(0f, controller.OverscrollY);
            Assert.InRange(controller.ScrollOffsetY, 0f, 1000f);
            frames++;
            Assert.True(frames < 300);
        }

        // 120 + ~2500 / 3.2 = ~901 px (coasts smoothly inside [120, 1000]).
        Assert.True(controller.ScrollOffsetY is > 700f and <= 1000f);
        Assert.Equal(0f, controller.VelocityY);

        // Strong fling past MaxScrollY hard-clamps immediately with 0 overscroll.
        controller.BeginDrag(100f, 300f, timestampMs: 0.0);
        Assert.True(controller.EndDragWithVelocity(0f, 5000f));
        frames = 0;
        while (controller.Advance(16.0))
        {
            Assert.Equal(0f, controller.OverscrollY);
            frames++;
            Assert.True(frames < 100);
        }

        Assert.Equal(1000f, controller.ScrollOffsetY, 0.01f);
        Assert.Equal(0f, controller.OverscrollY);
        Assert.Equal(0f, controller.VelocityY);
    }

    [Fact]
    public void ScrollView_ScrollbarMetrics_ScrollIntoView_AndComponentLifecycle()
    {
        var arena = new NodeArena();
        var root = arena.CreateNode(ElementTag.Root, "Root");
        var layout = new FlexLayoutEngine();

        var itemNodes = new NodeId[10];
        var component = new ScrollViewComponent
        {
            Width = 300f,
            Height = 200f,
            PhysicsProfile = ScrollPhysicsProfile.DesktopSmooth,
            DefaultSlot = (ref ComponentMountContext ctx, NodeId parent, NodeId insertBefore, ref DisposableBag _) =>
            {
                for (var i = 0; i < 10; i++)
                {
                    var row = ctx.CreateElement(ElementTag.Div, $"Item{i}");
                    ref var spec = ref ctx.Arena.GetLayoutSpec(row);
                    spec.HasExplicitHeight = true;
                    spec.Height = 100f;
                    // Intentionally leave FlexShrink = 1f to prove ScrollViewComponent's ContentNode prevents compression.
                    ctx.AttachChild(parent, row, insertBefore);
                    itemNodes[i] = row;
                }
            }
        };

        var baselineCount = arena.ActiveCount;
        component.Mount(arena, root);
        layout.ComputeLayout(arena, root, 400f, 400f);

        var controller = component.Controller!;
        Assert.NotNull(controller);
        Assert.Equal(1000f, controller.Bounds.ScrollContentHeight, 0.01f);
        Assert.Equal(800f, controller.Bounds.MaxScrollY, 0.01f);

        // Verify scrollbar thumb geometry: viewport=200, content=1000 -> thumb=40, travel=160, ratio=800/160=5.0.
        var metrics0 = controller.ComputeScrollbarMetrics(minThumbLength: 24f);
        Assert.False(metrics0.Horizontal.IsVisible);
        Assert.True(metrics0.Vertical.IsVisible);
        Assert.Equal(200f, metrics0.Vertical.TrackLength, 0.01f);
        Assert.Equal(40f, metrics0.Vertical.ThumbLength, 0.01f);
        Assert.Equal(0f, metrics0.Vertical.ThumbOffset, 0.01f);
        Assert.Equal(5f, metrics0.Vertical.DragToScrollRatio, 0.01f);
        Assert.Equal(0f, metrics0.Vertical.NormalizedPosition, 0.001f);

        // Dragging thumb by +80px scrolls content by 80 * 5 = +400px (exact midpoint).
        Assert.True(controller.ScrollByThumbDrag(0f, 80f, minThumbLength: 24f));
        Assert.Equal(400f, controller.ScrollOffsetY, 0.01f);
        var metricsMid = controller.ComputeScrollbarMetrics(minThumbLength: 24f);
        Assert.Equal(80f, metricsMid.Vertical.ThumbOffset, 0.01f);
        Assert.Equal(0.5f, metricsMid.Vertical.NormalizedPosition, 0.001f);

        // Extreme content enforces minThumbLength clamp (24px).
        var tinyThumb = ScrollViewController.ComputeAxisScrollbarMetrics(
            isScrollable: true,
            viewportSize: 200f,
            contentSize: 100_000f,
            scrollOffset: 49_900f,
            trackLength: 200f,
            minThumbLength: 24f);
        Assert.True(tinyThumb.IsVisible);
        Assert.Equal(24f, tinyThumb.ThumbLength, 0.01f);
        Assert.Equal(88f, tinyThumb.ThumbOffset, 0.01f);
        Assert.Equal(99_800f / 176f, tinyThumb.DragToScrollRatio, 0.05f);

        // ScrollIntoView: Nearest (item 4 at Y=400..500 is already visible inside [400..600] -> no-op).
        Assert.False(controller.ScrollIntoView(itemNodes[4], ScrollAlignment.Nearest));
        Assert.Equal(400f, controller.ScrollOffsetY, 0.01f);

        // ScrollIntoView: Nearest on item 8 (Y=800..900) scrolls to bottom-aligned 700.
        Assert.True(controller.ScrollIntoView(itemNodes[8], ScrollAlignment.Nearest));
        Assert.Equal(700f, controller.ScrollOffsetY, 0.01f);

        // ScrollIntoView: Start on item 2 (Y=200..300) scrolls to 200.
        Assert.True(controller.ScrollIntoView(new LayoutRect(0f, 200f, 300f, 100f), ScrollAlignment.Start));
        Assert.Equal(200f, controller.ScrollOffsetY, 0.01f);

        // ScrollIntoView: Center on item 5 (Y=500..600) in 200px viewport -> 500 + (100-200)/2 = 450.
        Assert.True(controller.ScrollIntoView(itemNodes[5], ScrollAlignment.Center));
        Assert.Equal(450f, controller.ScrollOffsetY, 0.01f);

        // ScrollTo(..., animated: true) converges smoothly via Advance.
        Assert.True(controller.ScrollTo(0f, 100f, animated: true));
        Assert.True(controller.IsAnimating);
        var animSteps = 0;
        while (controller.Advance(16.0))
        {
            animSteps++;
            Assert.True(animSteps < 200);
        }
        Assert.Equal(100f, controller.ScrollOffsetY, 0.2f);

        // Unmount cleans up controller and all nodes with zero leaks.
        component.Unmount(arena);
        component.Dispose();
        Assert.Null(component.Controller);
        Assert.Equal(baselineCount, arena.ActiveCount);
    }

    [Fact]
    public void ScrollView_ScrollIntoView_SubtractsNestedScrollContainerOffsets_MatchingHitTestAcrossAllAlignments()
    {
        var arena = new NodeArena();
        var layout = new FlexLayoutEngine();
        var root = arena.CreateNode(ElementTag.Root, "Root");
        ref var rootSpec = ref arena.GetLayoutSpec(root);
        rootSpec.Width = 300f;
        rootSpec.Height = 200f;
        rootSpec.HasExplicitWidth = true;
        rootSpec.HasExplicitHeight = true;

        // Outer scroll container A: 300x200 viewport
        var outerNode = arena.CreateNode(ElementTag.ScrollView, "OuterScrollA");
        ref var outerSpec = ref arena.GetLayoutSpec(outerNode);
        outerSpec.Width = 300f;
        outerSpec.Height = 200f;
        outerSpec.HasExplicitWidth = true;
        outerSpec.HasExplicitHeight = true;
        arena.AppendChild(root, outerNode);
        using var outerCtrl = new ScrollViewController(arena, outerNode, overflowX: OverflowMode.Scroll, overflowY: OverflowMode.Scroll);

        // Top spacer in A (250px tall) so inner scroll container B sits at Y = 250..400 in A's content
        var topFiller = arena.CreateNode(ElementTag.Div, "TopFiller");
        ref var topSpec = ref arena.GetLayoutSpec(topFiller);
        topSpec.Height = 250f;
        topSpec.HasExplicitHeight = true;
        topSpec.FlexShrink = 0f;
        arena.AppendChild(outerNode, topFiller);

        // Inner scroll container B: 300x150 viewport at Y = 250..400 in A
        var innerNode = arena.CreateNode(ElementTag.ScrollView, "InnerScrollB");
        ref var innerSpec = ref arena.GetLayoutSpec(innerNode);
        innerSpec.Width = 300f;
        innerSpec.Height = 150f;
        innerSpec.HasExplicitWidth = true;
        innerSpec.HasExplicitHeight = true;
        innerSpec.FlexShrink = 0f;
        arena.AppendChild(outerNode, innerNode);
        using var innerCtrl = new ScrollViewController(arena, innerNode, overflowX: OverflowMode.Scroll, overflowY: OverflowMode.Scroll);

        // Bottom filler in A (500px tall) so A has plenty of scrollable range (total height = 900px, MaxScrollY = 700px)
        var bottomFiller = arena.CreateNode(ElementTag.Div, "BottomFiller");
        ref var botSpec = ref arena.GetLayoutSpec(bottomFiller);
        botSpec.Height = 500f;
        botSpec.HasExplicitHeight = true;
        botSpec.FlexShrink = 0f;
        arena.AppendChild(outerNode, bottomFiller);

        // Inside B: 230px lead spacer + 40px target C + 300px tail spacer (C is at 230..270 in B, so unscrolled layout Y = 480..520)
        var innerLead = arena.CreateNode(ElementTag.Div, "InnerLead");
        ref var leadSpec = ref arena.GetLayoutSpec(innerLead);
        leadSpec.Height = 230f;
        leadSpec.HasExplicitHeight = true;
        leadSpec.FlexShrink = 0f;
        arena.AppendChild(innerNode, innerLead);

        var targetC = arena.CreateNode(ElementTag.Button, "TargetC");
        ref var cSpec = ref arena.GetLayoutSpec(targetC);
        cSpec.Width = 260f;
        cSpec.Height = 40f;
        cSpec.HasExplicitWidth = true;
        cSpec.HasExplicitHeight = true;
        cSpec.FlexShrink = 0f;
        arena.AppendChild(innerNode, targetC);

        var innerTail = arena.CreateNode(ElementTag.Div, "InnerTail");
        ref var tailSpec = ref arena.GetLayoutSpec(innerTail);
        tailSpec.Height = 300f;
        tailSpec.HasExplicitHeight = true;
        tailSpec.FlexShrink = 0f;
        arena.AppendChild(innerNode, innerTail);

        _ = layout.ComputeLayout(arena, root, 300f, 200f);

        // Scroll inner container B down by 200px: C (layout Y=480..520) is now visibly at Y = 280..320 in A's content space!
        Assert.True(innerCtrl.ScrollTo(0f, 200f));

        // 1. Start: A must scroll to 280 (NOT 480!), placing C at Y = 0..40 in viewport where HitTest(100, 10) hits C
        Assert.True(outerCtrl.ScrollIntoView(targetC, ScrollAlignment.Start));
        Assert.Equal(280f, outerCtrl.ScrollOffsetY, 0.01f);
        Assert.Equal(targetC, layout.HitTest(arena, root, 100f, 10f));

        // 2. Nearest: C is already visible at Y = 0..40 inside A's [0..200] viewport -> must return false (no-op)
        Assert.False(outerCtrl.ScrollIntoView(targetC, ScrollAlignment.Nearest));
        Assert.Equal(280f, outerCtrl.ScrollOffsetY, 0.01f);

        // 3. Center: 280 + (40 - 200) * 0.5 = 200 -> C sits at Y = 80..120 in viewport; HitTest(100, 100) hits C
        Assert.True(outerCtrl.ScrollIntoView(targetC, ScrollAlignment.Center));
        Assert.Equal(200f, outerCtrl.ScrollOffsetY, 0.01f);
        Assert.Equal(targetC, layout.HitTest(arena, root, 100f, 100f));

        // 4. End: 280 + 40 - 200 = 120 -> C sits at Y = 160..200 in viewport; HitTest(100, 180) hits C
        Assert.True(outerCtrl.ScrollIntoView(targetC, ScrollAlignment.End));
        Assert.Equal(120f, outerCtrl.ScrollOffsetY, 0.01f);
        Assert.Equal(targetC, layout.HitTest(arena, root, 100f, 180f));
    }

    // -------------------------------------------------------------------------
    // 2. VirtualListHost<TItem, TKey> (100,000 items, ObservableCollection, Variable Heights)
    // -------------------------------------------------------------------------

    [Fact]
    public void VirtualListHost_100000Items_MaintainsConstantArenaNodesExactLayoutYAndZeroLeaks()
    {
        var scheduler = new ReactiveScheduler();
        using var scope = scheduler.EnterScope();

        var arena = new NodeArena();
        var layout = new FlexLayoutEngine();
        var root = arena.CreateNode(ElementTag.Root, "Root");

        var scroller = arena.CreateNode(ElementTag.ScrollView, "VirtualScroller");
        arena.GetLayoutSpec(scroller) = new NodeLayoutSpec
        {
            HasExplicitWidth = true,
            HasExplicitHeight = true,
            Width = 320f,
            Height = 400f
        };
        arena.AppendChild(root, scroller);

        var baselineNodes = arena.ActiveCount; // 2 (Root + Scroller)
        var themeEpoch = new Signal<int>(1, scheduler);

        // 100,000 items * 40px = 4,000,000px total height!
        const int totalItems = 100_000;
        const float itemHeight = 40f;
        var items = new ListRow[totalItems];
        for (var i = 0; i < totalItems; i++)
        {
            items[i] = new ListRow(i, $"Item #{i}");
        }

        var host = new VirtualListHost<ListRow, int>(
            arena,
            scroller,
            keySelector: static r => r.Id,
            mountItem: (ListRow item, int globalIndex, ref ComponentMountContext ctx, NodeId parent, NodeId insertBefore, ref DisposableBag disposables) =>
            {
                var row = ctx.CreateElement(ElementTag.Div, $"Row-{globalIndex}");
                ref var spec = ref ctx.Arena.GetLayoutSpec(row);
                spec.HasExplicitHeight = true;
                spec.Height = itemHeight;
                ctx.AttachChild(parent, row, insertBefore);

                var label = ctx.CreateText(row, item.Title);
                var effect = new ReactiveEffect(() =>
                {
                    var epoch = themeEpoch.Value;
                    arena.SetText(label, $"{item.Title} [v{epoch}]");
                }, scheduler);
                disposables.Add(effect);
            },
            options: new VirtualListOptions
            {
                FixedItemHeight = itemHeight,
                Overscan = 3
            },
            scheduler: scheduler);

        host.SetItems(items);
        layout.ComputeLayout(arena, root, 400f, 600f);

        // Initial mount: viewport=400 / item=40 = 10 visible + overscan -> 17 items mounted (34 row+label nodes + 5 structural = 39).
        Assert.Equal(totalItems, host.ItemCount);
        Assert.Equal(4_000_000f, host.TotalContentHeight, 0.1f);
        Assert.Equal(4_000_000f, layout.GetScrollBounds(arena, scroller).ScrollContentHeight, 0.1f);
        Assert.Equal(3_999_600f, layout.GetScrollBounds(arena, scroller).MaxScrollY, 0.1f);
        Assert.InRange(host.MountedItemCount, 12, 22);
        var initialActiveCount = arena.ActiveCount;
        Assert.InRange(initialActiveCount, 20, 50);
        Assert.Equal(host.MountedItemCount, themeEpoch.SubscriberCount);

        Assert.True(host.TryGetMountedItemNode(0, out var row0));
        Assert.True(host.TryGetMountedItemNode(5, out var row5));
        Assert.Equal(0f, arena.GetBoxModel(row0).BorderBox.Y, 0.01f);
        Assert.Equal(200f, arena.GetBoxModel(row5).BorderBox.Y, 0.01f);
        Assert.False(host.TryGetMountedItemNode(50_000, out _));

        // Jump to middle item #50,000 -> exact Y = 2,000,000px, constant node count, 0 leaked effects!
        Assert.True(host.ScrollToIndex(50_000, ScrollAlignment.Start));
        layout.ComputeLayout(arena, root, 400f, 600f);

        Assert.InRange(host.MountedItemCount, 12, 22);
        Assert.Equal(initialActiveCount, arena.ActiveCount);
        Assert.Equal(host.MountedItemCount, themeEpoch.SubscriberCount);
        Assert.False(host.TryGetMountedItemNode(0, out _));
        Assert.True(host.TryGetMountedItemNode(50_000, out var row50k));
        Assert.Equal(2_000_000f, arena.GetBoxModel(row50k).BorderBox.Y, 0.1f);
        Assert.Equal(40f, arena.GetBoxModel(row50k).BorderBox.Height, 0.01f);

        // Verify reactive effect inside mounted middle window is live and updates text.
        themeEpoch.Value = 2;
        scheduler.FlushFrame();
        var row50kLabel = arena.GetTopology(row50k).FirstChild;
        Assert.Equal("Item #50000 [v2]", arena.GetText(row50kLabel));

        // Jump to bottom item #99,999 -> exact Y = 3,999,960px, bottom = 4,000,000px, BottomSpacer = 0!
        Assert.True(host.ScrollToIndex(99_999, ScrollAlignment.End));
        layout.ComputeLayout(arena, root, 400f, 600f);

        Assert.InRange(host.MountedItemCount, 10, 22);
        Assert.True(arena.ActiveCount <= initialActiveCount);
        Assert.Equal(host.MountedItemCount, themeEpoch.SubscriberCount);
        Assert.Equal(0f, host.CurrentRange.BottomSpacerHeight, 0.01f);
        Assert.True(host.TryGetMountedItemNode(99_999, out var rowLast));
        Assert.Equal(3_999_960f, arena.GetBoxModel(rowLast).BorderBox.Y, 0.1f);
        Assert.Equal(4_000_000f, arena.GetBoxModel(rowLast).BorderBox.Bottom, 0.1f);

        // Unmount / Dispose must release EVERY ReactiveEffect and destroy spacers + mounted items!
        host.Dispose();
        Assert.Equal(0, themeEpoch.SubscriberCount);
        Assert.Equal(baselineNodes, arena.ActiveCount);
    }

    [Fact]
    public void VirtualListHost_ObservableCollection_InsertRemoveReplaceAddAndReset()
    {
        var scheduler = new ReactiveScheduler();
        using var scope = scheduler.EnterScope();

        var arena = new NodeArena();
        var layout = new FlexLayoutEngine();
        var root = arena.CreateNode(ElementTag.Root, "Root");
        var scroller = arena.CreateNode(ElementTag.ScrollView, "ObsScroller");
        arena.GetLayoutSpec(scroller) = new NodeLayoutSpec
        {
            HasExplicitWidth = true,
            HasExplicitHeight = true,
            Width = 300f,
            Height = 150f
        };
        arena.AppendChild(root, scroller);

        var collection = new ObservableCollection<ListRow>();
        for (var i = 0; i < 200; i++)
        {
            collection.Add(new ListRow(i, $"Row {i}"));
        }

        var tick = new Signal<int>(0, scheduler);
        var updatedEvents = new List<(int Id, int Index, string Title)>();

        using var host = new VirtualListHost<ListRow, int>(
            arena,
            scroller,
            keySelector: static r => r.Id,
            mountItem: (ListRow item, int index, ref ComponentMountContext ctx, NodeId parent, NodeId insertBefore, ref DisposableBag disposables) =>
            {
                var row = ctx.CreateElement(ElementTag.Div, $"Row-{item.Id}");
                ref var spec = ref ctx.Arena.GetLayoutSpec(row);
                spec.HasExplicitHeight = true;
                spec.Height = 30f;
                ctx.Arena.SetText(row, $"{index}:{item.Title}");
                ctx.AttachChild(parent, row, insertBefore);

                disposables.Add(new ReactiveEffect(() => _ = tick.Value, scheduler));
            },
            options: new VirtualListOptions { FixedItemHeight = 30f, Overscan = 2 },
            updateItem: (item, index, nodes) =>
            {
                updatedEvents.Add((item.Id, index, item.Title));
                if (nodes.Length > 0 && arena.IsAlive(nodes[0]))
                {
                    arena.SetText(nodes[0], $"{index}:{item.Title}");
                }
            },
            scheduler: scheduler);

        host.SetItems(collection);
        layout.ComputeLayout(arena, root, 400f, 400f);

        Assert.Equal(200, host.ItemCount);
        Assert.Equal(host.MountedItemCount, tick.SubscriberCount);
        Assert.True(host.TryGetMountedItemNode(0, out var origRow0));
        Assert.Equal("0:Row 0", arena.GetText(origRow0));

        // 1. Insert at index 0 -> shifts existing row 0 to global index 1 and updates text/layout Y.
        updatedEvents.Clear();
        collection.Insert(0, new ListRow(999, "InsertedTop"));
        layout.ComputeLayout(arena, root, 400f, 400f);

        Assert.Equal(201, host.ItemCount);
        Assert.True(host.TryGetMountedItemNode(0, out var insertedNode));
        Assert.True(host.TryGetMountedItemNode(1, out var shiftedRow0));
        Assert.Equal(origRow0, shiftedRow0); // Surviving keyed node reused!
        Assert.Equal("0:InsertedTop", arena.GetText(insertedNode));
        Assert.Equal("1:Row 0", arena.GetText(shiftedRow0));
        Assert.Equal(0f, arena.GetBoxModel(insertedNode).BorderBox.Y, 0.01f);
        Assert.Equal(30f, arena.GetBoxModel(shiftedRow0).BorderBox.Y, 0.01f);
        Assert.Equal(host.MountedItemCount, tick.SubscriberCount);

        // 2. Replace item at index 1 with same key -> in-place update without remounting node.
        var mountsBeforeReplace = host.TotalMountCount;
        collection[1] = new ListRow(0, "Row 0 Edited");
        Assert.Equal(mountsBeforeReplace, host.TotalMountCount);
        Assert.Equal("1:Row 0 Edited", arena.GetText(shiftedRow0));

        // 3. Append far outside visible window -> BottomSpacer grows, 0 new mounts!
        var mountsBeforeAppend = host.TotalMountCount;
        var bottomSpacerBefore = host.CurrentRange.BottomSpacerHeight;
        collection.Add(new ListRow(1000, "FarBottom"));
        Assert.Equal(mountsBeforeAppend, host.TotalMountCount);
        Assert.Equal(bottomSpacerBefore + 30f, host.CurrentRange.BottomSpacerHeight, 0.01f);

        // 4. Remove inserted item at index 0 -> original node returns to index 0, removed effect disposed!
        collection.RemoveAt(0);
        layout.ComputeLayout(arena, root, 400f, 400f);
        Assert.False(arena.IsAlive(insertedNode));
        Assert.True(host.TryGetMountedItemNode(0, out var restoredRow0));
        Assert.Equal(origRow0, restoredRow0);
        Assert.Equal(0f, arena.GetBoxModel(restoredRow0).BorderBox.Y, 0.01f);
        Assert.Equal(host.MountedItemCount, tick.SubscriberCount);

        // 5. Scroll to bottom, then Clear() (Reset) -> scroll clamps to 0, all items & effects unmounted cleanly.
        Assert.True(host.ScrollToIndex(collection.Count - 1, ScrollAlignment.End));
        layout.ComputeLayout(arena, root, 400f, 400f);
        Assert.True(host.ScrollController.ScrollOffsetY > 0f);

        collection.Clear();
        layout.ComputeLayout(arena, root, 400f, 400f);
        Assert.Equal(0, host.ItemCount);
        Assert.Equal(0, host.MountedItemCount);
        Assert.Equal(0, tick.SubscriberCount);
        Assert.Equal(0f, host.ScrollController.ScrollOffsetY);
    }

    [Fact]
    public void VirtualListHost_VariableItemHeights_ExactFenwickOffsetsLayoutAndDynamicUpdate()
    {
        var scheduler = new ReactiveScheduler();
        using var scope = scheduler.EnterScope();

        var arena = new NodeArena();
        var layout = new FlexLayoutEngine();
        var root = arena.CreateNode(ElementTag.Root, "Root");
        var scroller = arena.CreateNode(ElementTag.ScrollView, "VarScroller");
        arena.GetLayoutSpec(scroller) = new NodeLayoutSpec
        {
            HasExplicitWidth = true,
            HasExplicitHeight = true,
            Width = 300f,
            Height = 300f
        };
        arena.AppendChild(root, scroller);

        const int count = 5_000;
        var heights = new float[count];
        var items = new ListRow[count];
        for (var i = 0; i < count; i++)
        {
            // Repeating cycle [24, 40, 56, 72, 88] -> sum per 5 items = 280 -> total = 280,000px.
            heights[i] = 24f + ((i % 5) * 16f);
            items[i] = new ListRow(i, $"Var #{i}");
        }

        using var host = new VirtualListHost<ListRow, int>(
            arena,
            scroller,
            keySelector: static r => r.Id,
            mountItem: (ListRow item, int index, ref ComponentMountContext ctx, NodeId parent, NodeId insertBefore, ref DisposableBag _) =>
            {
                var row = ctx.CreateElement(ElementTag.Div, $"VarRow-{index}");
                ref var spec = ref ctx.Arena.GetLayoutSpec(row);
                spec.HasExplicitHeight = true;
                spec.Height = heights[index];
                ctx.AttachChild(parent, row, insertBefore);
            },
            options: new VirtualListOptions
            {
                ItemHeightProvider = i => heights[i],
                Overscan = 2
            },
            scheduler: scheduler);

        host.SetItems(items);
        layout.ComputeLayout(arena, root, 400f, 500f);

        Assert.True(host.UsesVariableHeights);
        Assert.Equal(280_000f, host.TotalContentHeight, 0.1f);
        Assert.Equal(140_000f, host.GetItemOffset(2_500), 0.1f);

        // Jump to index 2,500 -> verify exact Fenwick offset and FlexLayoutEngine Y coordinate.
        Assert.True(host.ScrollToIndex(2_500, ScrollAlignment.Start));
        layout.ComputeLayout(arena, root, 400f, 500f);

        Assert.InRange(host.MountedItemCount, 6, 16);
        Assert.True(host.TryGetMountedItemNode(2_500, out var row2500));
        Assert.True(host.TryGetMountedItemNode(2_501, out var row2501));
        Assert.Equal(140_000f, arena.GetBoxModel(row2500).BorderBox.Y, 0.1f);
        Assert.Equal(140_024f, arena.GetBoxModel(row2501).BorderBox.Y, 0.1f);

        // Dynamically grow row 2,500 by +100px (24 -> 124) and notify O(log N) Fenwick update.
        heights[2_500] = 124f;
        arena.GetLayoutSpec(row2500).Height = 124f;
        arena.MarkDirty(row2500, DirtyFlags.Layout);
        host.NotifyItemHeightChanged(2_500);
        layout.ComputeLayout(arena, root, 400f, 500f);

        Assert.Equal(280_100f, host.TotalContentHeight, 0.1f);
        Assert.Equal(140_124f, host.GetItemOffset(2_501), 0.1f);
        Assert.Equal(140_124f, arena.GetBoxModel(row2501).BorderBox.Y, 0.1f);
    }

    // -------------------------------------------------------------------------
    // 3. OverlayPositioner (all 12 placements, AutoFlip, AutoShift, Arrow alignment)
    // -------------------------------------------------------------------------

    [Theory]
    [InlineData(OverlayPlacement.TopLeft, 400f, 214f, 50f, 80f)]
    [InlineData(OverlayPlacement.Top, 370f, 214f, 80f, 80f)]
    [InlineData(OverlayPlacement.TopRight, 340f, 214f, 110f, 80f)]
    [InlineData(OverlayPlacement.BottomLeft, 400f, 346f, 50f, 0f)]
    [InlineData(OverlayPlacement.Bottom, 370f, 346f, 80f, 0f)]
    [InlineData(OverlayPlacement.BottomRight, 340f, 346f, 110f, 0f)]
    [InlineData(OverlayPlacement.LeftTop, 234f, 300f, 160f, 20f)]
    [InlineData(OverlayPlacement.Left, 234f, 280f, 160f, 40f)]
    [InlineData(OverlayPlacement.LeftBottom, 234f, 260f, 160f, 60f)]
    [InlineData(OverlayPlacement.RightTop, 506f, 300f, 0f, 20f)]
    [InlineData(OverlayPlacement.Right, 506f, 280f, 0f, 40f)]
    [InlineData(OverlayPlacement.RightBottom, 506f, 260f, 0f, 60f)]
    public void OverlayPositioner_All12Placements_ComputeExactRectAndArrowAlignment(
        OverlayPlacement placement,
        float expectedX,
        float expectedY,
        float expectedArrowX,
        float expectedArrowY)
    {
        // Anchor: (400, 300, 100, 40) -> center (450, 320), Popup: 160x80, Offset: 6, Viewport: 1000x800
        var request = new OverlayPlacementRequest(
            AnchorRect: new LayoutRect(400f, 300f, 100f, 40f),
            PopupWidth: 160f,
            PopupHeight: 80f,
            ViewportRect: new LayoutRect(0f, 0f, 1000f, 800f),
            Placement: placement,
            Offset: 6f,
            ViewportPadding: 8f,
            AutoFlip: true,
            AutoShift: true,
            ArrowSize: 8f,
            ArrowPadding: 8f);

        var result = OverlayPositioner.Compute(request);

        Assert.Equal(placement, result.ResolvedPlacement);
        Assert.False(result.WasFlipped);
        Assert.False(result.WasShifted);
        Assert.Equal(new LayoutRect(expectedX, expectedY, 160f, 80f), result.PopupRect);
        Assert.Equal(expectedArrowX, result.ArrowOffsetX, 0.01f);
        Assert.Equal(expectedArrowY, result.ArrowOffsetY, 0.01f);
        var expectedCrossArrow = OverlayPositioner.IsVerticalSide(placement) ? expectedArrowX : expectedArrowY;
        Assert.Equal(expectedCrossArrow, result.ArrowOffset, 0.01f);
    }

    [Fact]
    public void OverlayPositioner_AutoFlip_FlipsOnAllFourEdgesAndRespectsOptOut()
    {
        var viewport = new LayoutRect(0f, 0f, 800f, 600f);

        // 1. Bottom edge overflow -> Bottom flips to Top
        var bottomEdge = OverlayPositioner.Compute(new OverlayPlacementRequest(
            AnchorRect: new LayoutRect(350f, 540f, 100f, 40f),
            PopupWidth: 160f,
            PopupHeight: 100f,
            ViewportRect: viewport,
            Placement: OverlayPlacement.Bottom,
            Offset: 8f,
            ViewportPadding: 8f));
        Assert.Equal(OverlayPlacement.Top, bottomEdge.ResolvedPlacement);
        Assert.True(bottomEdge.WasFlipped);
        Assert.Equal(432f, bottomEdge.PopupRect.Y, 0.01f); // 540 - 8 - 100

        // 2. Top edge overflow -> TopRight flips to BottomRight
        var topEdge = OverlayPositioner.Compute(new OverlayPlacementRequest(
            AnchorRect: new LayoutRect(350f, 20f, 100f, 40f),
            PopupWidth: 160f,
            PopupHeight: 100f,
            ViewportRect: viewport,
            Placement: OverlayPlacement.TopRight,
            Offset: 8f,
            ViewportPadding: 8f));
        Assert.Equal(OverlayPlacement.BottomRight, topEdge.ResolvedPlacement);
        Assert.True(topEdge.WasFlipped);
        Assert.Equal(68f, topEdge.PopupRect.Y, 0.01f); // 20 + 40 + 8

        // 3. Right edge overflow -> Right flips to Left
        var rightEdge = OverlayPositioner.Compute(new OverlayPlacementRequest(
            AnchorRect: new LayoutRect(700f, 250f, 80f, 40f),
            PopupWidth: 140f,
            PopupHeight: 60f,
            ViewportRect: viewport,
            Placement: OverlayPlacement.Right,
            Offset: 6f,
            ViewportPadding: 8f));
        Assert.Equal(OverlayPlacement.Left, rightEdge.ResolvedPlacement);
        Assert.True(rightEdge.WasFlipped);
        Assert.Equal(554f, rightEdge.PopupRect.X, 0.01f); // 700 - 6 - 140

        // 4. Left edge overflow -> LeftBottom flips to RightBottom
        var leftEdge = OverlayPositioner.Compute(new OverlayPlacementRequest(
            AnchorRect: new LayoutRect(20f, 250f, 80f, 40f),
            PopupWidth: 140f,
            PopupHeight: 60f,
            ViewportRect: viewport,
            Placement: OverlayPlacement.LeftBottom,
            Offset: 6f,
            ViewportPadding: 8f));
        Assert.Equal(OverlayPlacement.RightBottom, leftEdge.ResolvedPlacement);
        Assert.True(leftEdge.WasFlipped);
        Assert.Equal(106f, leftEdge.PopupRect.X, 0.01f); // 20 + 80 + 6

        // 5. AutoFlip = false preserves requested placement even when overflowing.
        var noFlip = OverlayPositioner.Compute(new OverlayPlacementRequest(
            AnchorRect: new LayoutRect(350f, 540f, 100f, 40f),
            PopupWidth: 160f,
            PopupHeight: 100f,
            ViewportRect: viewport,
            Placement: OverlayPlacement.Bottom,
            Offset: 8f,
            ViewportPadding: 8f,
            AutoFlip: false));
        Assert.Equal(OverlayPlacement.Bottom, noFlip.ResolvedPlacement);
        Assert.False(noFlip.WasFlipped);
        Assert.Equal(588f, noFlip.PopupRect.Y, 0.01f);
    }

    [Fact]
    public void OverlayPositioner_AutoShift_ClampsCrossAxisAndKeepsArrowAligned()
    {
        var viewport = new LayoutRect(0f, 0f, 400f, 300f);

        // Anchor near right corner (340..380): Bottom popup width 160 would extend to 440 -> shifts left to 400-8-160 = 232.
        var shiftedRight = OverlayPositioner.Compute(new OverlayPlacementRequest(
            AnchorRect: new LayoutRect(340f, 40f, 40f, 30f),
            PopupWidth: 160f,
            PopupHeight: 60f,
            ViewportRect: viewport,
            Placement: OverlayPlacement.Bottom,
            Offset: 4f,
            ViewportPadding: 8f,
            AutoFlip: true,
            AutoShift: true,
            ArrowSize: 8f,
            ArrowPadding: 8f));

        Assert.Equal(OverlayPlacement.Bottom, shiftedRight.ResolvedPlacement);
        Assert.True(shiftedRight.WasShifted);
        Assert.Equal(232f, shiftedRight.PopupRect.X, 0.01f);
        // Anchor center X = 360 -> relative to popup X=232 -> arrowX = 128 (within [12, 148]!).
        Assert.Equal(128f, shiftedRight.ArrowOffsetX, 0.01f);
        Assert.Equal(128f, shiftedRight.ArrowOffset, 0.01f);

        // Anchor pushed right up against extreme right corner (388..396 -> center 392): arrow clamps to max = 160 - (8 + 4) = 148.
        var extremeCorner = OverlayPositioner.Compute(new OverlayPlacementRequest(
            AnchorRect: new LayoutRect(388f, 40f, 8f, 30f),
            PopupWidth: 160f,
            PopupHeight: 60f,
            ViewportRect: viewport,
            Placement: OverlayPlacement.Bottom,
            Offset: 4f,
            ViewportPadding: 8f,
            ArrowSize: 8f,
            ArrowPadding: 8f));
        Assert.Equal(148f, extremeCorner.ArrowOffsetX, 0.01f);

        // Vertical cross-axis shift on Right placement near bottom edge.
        var shiftedBottom = OverlayPositioner.Compute(new OverlayPlacementRequest(
            AnchorRect: new LayoutRect(40f, 250f, 60f, 30f),
            PopupWidth: 120f,
            PopupHeight: 120f,
            ViewportRect: viewport,
            Placement: OverlayPlacement.Right,
            Offset: 4f,
            ViewportPadding: 8f,
            ArrowSize: 8f,
            ArrowPadding: 8f));
        Assert.Equal(OverlayPlacement.Right, shiftedBottom.ResolvedPlacement);
        Assert.True(shiftedBottom.WasShifted);
        Assert.Equal(172f, shiftedBottom.PopupRect.Y, 0.01f); // 300 - 8 - 120
        // Anchor center Y = 265 -> relative to popup Y=172 -> arrowY = 93 (within [12, 108]).
        Assert.Equal(93f, shiftedBottom.ArrowOffsetY, 0.01f);
        Assert.Equal(93f, shiftedBottom.ArrowOffset, 0.01f);
    }

    // -------------------------------------------------------------------------
    // 4. PortalOverlayManager (Z-order stack, click-outside, Esc, focus restore, cleanup)
    // -------------------------------------------------------------------------

    [Fact]
    public void PortalOverlayManager_MultiLayerZOrderStack_FixedPositioningAndPaintOrder()
    {
        var arena = new NodeArena();
        var layout = new FlexLayoutEngine();
        var root = arena.CreateNode(ElementTag.Root, "Root");
        var pageCard = arena.CreateNode(ElementTag.Div, "PageCard");
        arena.GetLayoutSpec(pageCard) = new NodeLayoutSpec { HasExplicitWidth = true, HasExplicitHeight = true, Width = 800f, Height = 600f };
        arena.AppendChild(root, pageCard);

        using var manager = PortalOverlayManager.Create(arena, root, baseZIndex: 1000, zIndexStep: 10);

        Assert.True((arena.GetBoundaries(manager.OverlayLayerRoot) & NodeBoundaryFlags.RepaintBoundary) != 0);
        Assert.Equal(PositionType.Fixed, LayoutStyleTable.GetStyle(arena, manager.OverlayLayerRoot).Position);

        var modal = manager.Open(new OverlayOptions
        {
            Kind = OverlayKind.Modal,
            ShowBackdrop = true,
            CenterInViewport = true,
            Width = 400f,
            Height = 240f
        });

        var dropdown = manager.Open(new OverlayOptions
        {
            Kind = OverlayKind.Dropdown,
            InitialRect = new LayoutRect(220f, 260f, 180f, 120f)
        });

        var tooltip = manager.Open(new OverlayOptions
        {
            Kind = OverlayKind.Tooltip,
            InitialRect = new LayoutRect(240f, 220f, 120f, 32f)
        });

        Assert.Equal(3, manager.Count);
        Assert.Same(tooltip, manager.Topmost);
        Assert.True(modal.BackdropZIndex < modal.ZIndex);
        Assert.True(modal.ZIndex < dropdown.ZIndex);
        Assert.True(dropdown.ZIndex < tooltip.ZIndex);
        Assert.True((arena.GetBoundaries(modal.ContentNode) & NodeBoundaryFlags.RepaintBoundary) != 0);
        Assert.Equal(PositionType.Fixed, LayoutStyleTable.GetStyle(arena, modal.ContentNode).Position);
        Assert.Equal(OverlayOptions.DefaultBackdropColor.Packed, arena.GetVisualStyle(modal.BackdropNode).BackgroundRgba);

        layout.ComputeLayout(arena, root, 800f, 600f);

        // Verify centered modal coordinates: (800-400)/2 = 200, (600-240)/2 = 180.
        Assert.Equal(new LayoutRect(200f, 180f, 400f, 240f), arena.GetBoxModel(modal.ContentNode).BorderBox);
        Assert.Equal(new LayoutRect(0f, 0f, 800f, 600f), arena.GetBoxModel(modal.BackdropNode).BorderBox);

        // Verify CSS paint order: PageCard < ModalBackdrop < Modal < Dropdown < Tooltip.
        var paintOrder = new List<NodeId>();
        LayoutStacking.CollectPaintOrder(arena, root, paintOrder);
        var idxPage = paintOrder.IndexOf(pageCard);
        var idxBackdrop = paintOrder.IndexOf(modal.BackdropNode);
        var idxModal = paintOrder.IndexOf(modal.ContentNode);
        var idxDropdown = paintOrder.IndexOf(dropdown.ContentNode);
        var idxTooltip = paintOrder.IndexOf(tooltip.ContentNode);

        Assert.True(idxPage >= 0 && idxPage < idxBackdrop);
        Assert.True(idxBackdrop < idxModal);
        Assert.True(idxModal < idxDropdown);
        Assert.True(idxDropdown < idxTooltip);

        // BringToFront promotes Modal above Tooltip.
        Assert.True(manager.BringToFront(modal));
        Assert.Same(modal, manager.Topmost);
        Assert.True(modal.ZIndex > tooltip.ZIndex);
    }

    [Fact]
    public void PortalOverlayManager_ClickOutsideAndEscape_DismissTopmostOnlyWithoutLeakingClicks()
    {
        var arena = new NodeArena();
        var layout = new FlexLayoutEngine();
        var root = arena.CreateNode(ElementTag.Root, "Root");
        using var manager = PortalOverlayManager.Create(arena, root);

        var closedReasons = new List<(OverlayKind Kind, OverlayDismissReason Reason)>();

        var modal = manager.Open(new OverlayOptions
        {
            Kind = OverlayKind.Modal,
            ShowBackdrop = true,
            CenterInViewport = true,
            Width = 400f,
            Height = 200f,
            DismissOnClickOutside = true,
            DismissOnEscape = true,
            OnClosed = (e, r) => closedReasons.Add((e.Kind, r))
        });

        var popover = manager.Open(new OverlayOptions
        {
            Kind = OverlayKind.Popover,
            InitialRect = new LayoutRect(250f, 250f, 120f, 80f),
            DismissOnClickOutside = true,
            DismissOnEscape = true,
            OnClosed = (e, r) => closedReasons.Add((e.Kind, r))
        });

        layout.ComputeLayout(arena, root, 800f, 600f);

        // 1. Click INSIDE topmost Popover (300, 280) -> ContentHit (NOT swallowed so host dispatches to popover controls), neither dismissed.
        Assert.Equal(OverlayPointerOutcome.ContentHit, manager.ProcessPointerDown(300f, 280f, out var hitEntry));
        Assert.Same(popover, hitEntry);
        Assert.False(manager.HandlePointerDown(300f, 280f));
        Assert.Equal(2, manager.Count);
        Assert.True(popover.IsOpen);
        Assert.True(modal.IsOpen);

        // 2. Click OUTSIDE Popover (50, 50) -> Dismissed & swallowed (no click leak!), ONLY Popover dismissed.
        Assert.True(manager.HandlePointerDown(50f, 50f));
        Assert.Equal(1, manager.Count);
        Assert.False(popover.IsOpen);
        Assert.True(modal.IsOpen);
        Assert.Single(closedReasons);
        Assert.Equal((OverlayKind.Popover, OverlayDismissReason.ClickOutside), closedReasons[0]);

        // 3. Re-open Dropdown above Modal; Esc dismisses ONLY Dropdown (topmost).
        var dropdown = manager.Open(new OverlayOptions
        {
            Kind = OverlayKind.Dropdown,
            InitialRect = new LayoutRect(250f, 250f, 120f, 80f),
            DismissOnEscape = true,
            OnClosed = (e, r) => closedReasons.Add((e.Kind, r))
        });
        Assert.Equal(2, manager.Count);

        // Non-Escape key does not dismiss.
        Assert.False(manager.HandleKeyDown(VirtualKey.Enter));
        Assert.Equal(2, manager.Count);

        // First Escape dismisses ONLY Dropdown.
        Assert.True(manager.HandleKeyDown(VirtualKey.Escape));
        Assert.False(dropdown.IsOpen);
        Assert.True(modal.IsOpen);
        Assert.Equal((OverlayKind.Dropdown, OverlayDismissReason.EscapeKey), closedReasons[1]);

        // Second Escape dismisses Modal.
        Assert.True(manager.HandleKeyDown(VirtualKey.Escape));
        Assert.False(modal.IsOpen);
        Assert.Equal(0, manager.Count);
        Assert.Equal((OverlayKind.Modal, OverlayDismissReason.EscapeKey), closedReasons[2]);

        // 4. Blocking non-dismissible Modal (MaskClosable=false, Keyboard=false): blocks clicks & Esc without leaking!
        var lockedModal = manager.Open(new OverlayOptions
        {
            Kind = OverlayKind.Modal,
            ShowBackdrop = true,
            CenterInViewport = true,
            Width = 300f,
            Height = 160f,
            DismissOnClickOutside = false,
            DismissOnEscape = false
        });
        layout.ComputeLayout(arena, root, 800f, 600f);

        Assert.Equal(OverlayPointerOutcome.Blocked, manager.ProcessPointerDown(10f, 10f, out var blockedEntry));
        Assert.Same(lockedModal, blockedEntry);
        Assert.True(manager.HandlePointerDown(10f, 10f)); // Blocked by backdrop, never leaks to page!
        Assert.True(lockedModal.IsOpen);
        Assert.False(manager.HandleKeyDown(VirtualKey.Escape));
        Assert.True(lockedModal.IsOpen);
        Assert.True(lockedModal.Close());

        // 5. Non-blocking Toast: clicks outside pass through (returns false).
        var toast = manager.Open(new OverlayOptions
        {
            Kind = OverlayKind.Toast,
            InitialRect = new LayoutRect(600f, 20f, 180f, 48f),
            ShowBackdrop = false,
            DismissOnClickOutside = false,
            DismissOnEscape = false,
            BlockUnderlyingPointerEvents = false
        });
        layout.ComputeLayout(arena, root, 800f, 600f);

        Assert.Equal(OverlayPointerOutcome.PassThrough, manager.ProcessPointerDown(100f, 100f));
        Assert.False(manager.HandlePointerDown(100f, 100f)); // Passes through to underlying page!
        Assert.Equal(OverlayPointerOutcome.ContentHit, manager.ProcessPointerDown(650f, 40f, out var toastHit));
        Assert.Same(toast, toastHit);
        Assert.False(manager.HandlePointerDown(650f, 40f));  // ContentHit lets host dispatch click to toast controls.
        Assert.True(toast.IsOpen);
    }

    [Fact]
    public void PortalOverlayManager_ContentHit_AllowsHostLoopToDispatchClickIntoOverlayButton()
    {
        var arena = new NodeArena();
        var layout = new FlexLayoutEngine();
        var root = arena.CreateNode(ElementTag.Root, "Root");

        var pageButton = arena.CreateNode(ElementTag.Button, "PageButton");
        arena.GetLayoutSpec(pageButton) = new NodeLayoutSpec { HasExplicitWidth = true, HasExplicitHeight = true, Width = 800f, Height = 600f };
        arena.AppendChild(root, pageButton);
        var pageClicks = 0;
        arena.BindEvent(pageButton, EventKind.Click, () => pageClicks++);

        using var manager = PortalOverlayManager.Create(arena, root);
        var modalButton = NodeId.None;
        var modalClicks = 0;

        var modal = manager.Open(new OverlayOptions
        {
            Kind = OverlayKind.Modal,
            ShowBackdrop = true,
            CenterInViewport = true,
            Width = 300f,
            Height = 200f,
            DismissOnClickOutside = true
        }, (ref ComponentMountContext ctx, NodeId parent, NodeId insertBefore, ref DisposableBag _) =>
        {
            modalButton = ctx.CreateElement(ElementTag.Button, "ModalConfirm");
            ctx.Arena.GetLayoutSpec(modalButton) = new NodeLayoutSpec { HasExplicitWidth = true, HasExplicitHeight = true, Width = 120f, Height = 40f };
            ctx.AttachChild(parent, modalButton, insertBefore);
            ctx.Arena.BindEvent(modalButton, EventKind.Click, () => modalClicks++);
        });

        layout.ComputeLayout(arena, root, 800f, 600f);

        // Simulate a host input loop: if HandlePointerDown returns false, hit-test & dispatch Click.
        void HostClick(float x, float y)
        {
            if (manager.HandlePointerDown(x, y))
            {
                return;
            }
            var hit = layout.HitTest(arena, root, x, y);
            if (!hit.IsNone)
            {
                arena.DispatchEvent(hit, EventKind.Click);
            }
        }

        // Modal sits at (250, 200, 300, 200), ModalConfirm button sits at (250, 200, 120, 40).
        HostClick(280f, 220f);
        Assert.Equal(1, modalClicks);
        Assert.Equal(0, pageClicks);
        Assert.True(modal.IsOpen);

        // Clicking outside on backdrop (50, 50) dismisses modal AND swallows click (pageButton NOT clicked!).
        HostClick(50f, 50f);
        Assert.False(modal.IsOpen);
        Assert.Equal(1, modalClicks);
        Assert.Equal(0, pageClicks);

        // Now that modal is closed, clicking (50, 50) passes through to pageButton.
        HostClick(50f, 50f);
        Assert.Equal(1, pageClicks);
    }

    [Fact]
    public void PortalOverlayManager_ForeignManagerClose_DoesNotCorruptOrLeakEntry()
    {
        var arena = new NodeArena();
        var root = arena.CreateNode(ElementTag.Root, "Root");
        using var managerA = PortalOverlayManager.Create(arena, root, debugName: "LayerA");
        using var managerB = PortalOverlayManager.Create(arena, root, debugName: "LayerB");

        var entryA = managerA.Open(new OverlayOptions
        {
            Kind = OverlayKind.Popover,
            InitialRect = new LayoutRect(10f, 10f, 100f, 60f)
        });

        // Foreign manager must reject Close/BringToFront/Reposition without mutating entryA.
        Assert.False(managerB.Close(entryA));
        Assert.False(managerB.BringToFront(entryA));
        Assert.Null(managerB.RepositionToAnchor(entryA, new LayoutRect(0f, 0f, 800f, 600f)));
        Assert.Throws<ArgumentException>(() => managerB.SetOverlayRect(entryA, new LayoutRect(0f, 0f, 50f, 50f)));

        Assert.True(entryA.IsOpen);
        Assert.True(arena.IsAlive(entryA.ContentNode));
        Assert.Equal(1, managerA.Count);

        // Owning manager still closes entryA cleanly.
        Assert.True(managerA.Close(entryA));
        Assert.False(entryA.IsOpen);
        Assert.False(arena.IsAlive(entryA.ContentNode));
        Assert.Equal(0, managerA.Count);
    }

    [Fact]
    public void PortalOverlayManager_CloseAllAndDispose_ContinuesFullTeardownWhenCallbacksThrow()
    {
        var scheduler = new ReactiveScheduler();
        using var scope = scheduler.EnterScope();

        var arena = new NodeArena();
        var root = arena.CreateNode(ElementTag.Root, "Root");
        var manager = PortalOverlayManager.Create(arena, root);
        var baselineNodes = arena.ActiveCount;
        var sharedSignal = new Signal<int>(0, scheduler);

        var entry1 = manager.Open(new OverlayOptions
        {
            Kind = OverlayKind.Modal,
            ShowBackdrop = true
        }, (ref ComponentMountContext ctx, NodeId parent, NodeId insertBefore, ref DisposableBag disposables) =>
        {
            var child = ctx.CreateElement(ElementTag.Div, "E1");
            ctx.AttachChild(parent, child, insertBefore);
            disposables.Add(new ReactiveEffect(() => _ = sharedSignal.Value, scheduler));
        });

        var entry2 = manager.Open(new OverlayOptions
        {
            Kind = OverlayKind.Popover,
            OnDismissing = (_, _) => throw new InvalidOperationException("entry2 OnDismissing failure")
        }, (ref ComponentMountContext ctx, NodeId parent, NodeId insertBefore, ref DisposableBag disposables) =>
        {
            var child = ctx.CreateElement(ElementTag.Div, "E2");
            ctx.AttachChild(parent, child, insertBefore);
            disposables.Add(new ReactiveEffect(() => _ = sharedSignal.Value, scheduler));
        });

        var entry3 = manager.Open(new OverlayOptions
        {
            Kind = OverlayKind.Tooltip,
            OnClosed = (_, _) => throw new InvalidOperationException("entry3 OnClosed failure")
        }, (ref ComponentMountContext ctx, NodeId parent, NodeId insertBefore, ref DisposableBag disposables) =>
        {
            var child = ctx.CreateElement(ElementTag.Div, "E3");
            ctx.AttachChild(parent, child, insertBefore);
            disposables.Add(new ReactiveEffect(() => _ = sharedSignal.Value, scheduler));
        });

        Assert.Equal(3, manager.Count);
        Assert.Equal(3, sharedSignal.SubscriberCount);

        var agg = Assert.Throws<AggregateException>(() => manager.Dispose());
        Assert.Equal(2, agg.InnerExceptions.Count);

        // Every single overlay, node, and reactive effect must be completely torn down despite callback throws!
        Assert.Equal(0, manager.Count);
        Assert.False(entry1.IsOpen);
        Assert.False(entry2.IsOpen);
        Assert.False(entry3.IsOpen);
        Assert.Equal(0, sharedSignal.SubscriberCount);
        Assert.Equal(baselineNodes, arena.ActiveCount);
    }

    [Fact]
    public void ScrollView_Advance_ExtremeLargeFiniteDeltaMs_NeverProducesNaNOrInfinity()
    {
        var (arena, root, scroller, content) = CreateVerticalScrollTree(viewportHeight: 200f, contentHeight: 1000f);
        using var controller = new ScrollViewController(
            arena,
            scroller,
            ScrollPhysicsProfile.IosRubberBand,
            overscrollVisualNode: content);
        var layout = new FlexLayoutEngine();
        layout.ComputeLayout(arena, root, 400f, 400f);

        // 1. Overscroll bounce with double.MaxValue deltaMs must settle cleanly to 0 (never NaN).
        controller.BeginDrag(100f, 100f, timestampMs: 0.0);
        Assert.True(controller.UpdateDrag(100f, 260f, timestampMs: 16.0));
        Assert.True(controller.EndDrag(timestampMs: 200.0));
        Assert.False(controller.Advance(double.MaxValue));
        Assert.True(float.IsFinite(controller.ScrollOffsetY));
        Assert.True(float.IsFinite(controller.OverscrollY));
        Assert.True(float.IsFinite(controller.VelocityY));
        Assert.Equal(0f, controller.ScrollOffsetY);
        Assert.Equal(0f, controller.OverscrollY);

        // 2. Animated ScrollTo with 1e300 deltaMs must snap cleanly to target (never NaN).
        Assert.True(controller.ScrollTo(0f, 350f, animated: true));
        Assert.False(controller.Advance(1e300));
        Assert.True(float.IsFinite(controller.ScrollOffsetY));
        Assert.True(float.IsFinite(controller.VelocityY));
        Assert.Equal(350f, controller.ScrollOffsetY, 0.01f);

        // 3. Inertial wheel coasting with double.MaxValue deltaMs must converge cleanly to target (never NaN).
        Assert.True(controller.HandleWheel(0f, 150f));
        Assert.False(controller.Advance(double.MaxValue));
        Assert.True(float.IsFinite(controller.ScrollOffsetY));
        Assert.True(float.IsFinite(controller.VelocityY));
        Assert.Equal(500f, controller.ScrollOffsetY, 0.25f);
    }

    [Fact]
    public void PortalOverlayManager_FocusSaveRestore_ScrollRepositionAndDisposeCleanup()
    {
        var scheduler = new ReactiveScheduler();
        using var scope = scheduler.EnterScope();

        var arena = new NodeArena();
        var layout = new FlexLayoutEngine();
        var focus = new FocusManager(arena);

        var root = arena.CreateNode(ElementTag.Root, "Root");
        var scroller = arena.CreateNode(ElementTag.ScrollView, "PageScroller");
        arena.GetLayoutSpec(scroller) = new NodeLayoutSpec
        {
            HasExplicitWidth = true,
            HasExplicitHeight = true,
            Width = 600f,
            Height = 400f
        };
        arena.AppendChild(root, scroller);

        var content = arena.CreateNode(ElementTag.Div, "PageContent");
        arena.GetLayoutSpec(content) = new NodeLayoutSpec
        {
            HasExplicitWidth = true,
            HasExplicitHeight = true,
            Width = 600f,
            Height = 1000f,
            FlexShrink = 0f,
            Padding = new EdgeInsets(200f, 0f, 0f, 100f)
        };
        arena.AppendChild(scroller, content);

        var triggerButton = arena.CreateNode(ElementTag.Button, "TriggerButton");
        arena.GetLayoutSpec(triggerButton) = new NodeLayoutSpec
        {
            HasExplicitWidth = true,
            HasExplicitHeight = true,
            Width = 120f,
            Height = 36f,
            FlexShrink = 0f
        };
        arena.AppendChild(content, triggerButton);

        using var scrollController = new ScrollViewController(arena, scroller);
        var manager = PortalOverlayManager.Create(arena, root, focus);
        var baselineNodes = arena.ActiveCount;

        layout.ComputeLayout(arena, root, 800f, 600f);

        // Focus trigger button before opening nested modals.
        Assert.True(focus.Focus(triggerButton, FocusOrigin.Keyboard));
        Assert.Equal(triggerButton, focus.FocusedNode);

        var sharedSignal = new Signal<int>(0, scheduler);
        var modal1Button = NodeId.None;
        var modal1 = manager.Open(new OverlayOptions
        {
            Kind = OverlayKind.Modal,
            ShowBackdrop = true,
            CenterInViewport = true,
            Width = 360f,
            Height = 200f,
            AutoFocusFirstTabbable = true,
            RestoreFocusOnClose = true
        }, (ref ComponentMountContext ctx, NodeId parent, NodeId insertBefore, ref DisposableBag disposables) =>
        {
            modal1Button = ctx.CreateElement(ElementTag.Button, "Modal1Ok");
            ctx.AttachChild(parent, modal1Button, insertBefore);
            disposables.Add(new ReactiveEffect(() => _ = sharedSignal.Value, scheduler));
        });

        Assert.Equal(modal1Button, focus.FocusedNode);
        Assert.Equal(1, sharedSignal.SubscriberCount);

        var modal2Button = NodeId.None;
        var modal2 = manager.Open(new OverlayOptions
        {
            Kind = OverlayKind.Modal,
            ShowBackdrop = true,
            CenterInViewport = true,
            Width = 280f,
            Height = 150f,
            AutoFocusFirstTabbable = true,
            RestoreFocusOnClose = true
        }, (ref ComponentMountContext ctx, NodeId parent, NodeId insertBefore, ref DisposableBag disposables) =>
        {
            modal2Button = ctx.CreateElement(ElementTag.Button, "Modal2Confirm");
            ctx.AttachChild(parent, modal2Button, insertBefore);
            disposables.Add(new ReactiveEffect(() => _ = sharedSignal.Value, scheduler));
        });

        Assert.Equal(modal2Button, focus.FocusedNode);
        Assert.Equal(2, sharedSignal.SubscriberCount);

        // Close Modal 2 -> focus restores to Modal 1's button.
        Assert.True(manager.Close(modal2));
        Assert.Equal(modal1Button, focus.FocusedNode);
        Assert.Equal(1, sharedSignal.SubscriberCount);

        // Close Modal 1 -> focus restores to original TriggerButton!
        Assert.True(manager.Close(modal1));
        Assert.Equal(triggerButton, focus.FocusedNode);
        Assert.Equal(0, sharedSignal.SubscriberCount);
        Assert.Equal(baselineNodes, arena.ActiveCount);

        // Out-of-order close: Modal A -> Modal B, close Modal A first -> focus stays on Modal B, then closing Modal B restores TriggerButton!
        var modalABtn = NodeId.None;
        var modalA = manager.Open(new OverlayOptions
        {
            Kind = OverlayKind.Modal,
            AutoFocusFirstTabbable = true,
            RestoreFocusOnClose = true
        }, (ref ComponentMountContext ctx, NodeId parent, NodeId insertBefore, ref DisposableBag _) =>
        {
            modalABtn = ctx.CreateElement(ElementTag.Button, "ModalABtn");
            ctx.AttachChild(parent, modalABtn, insertBefore);
        });
        Assert.Equal(modalABtn, focus.FocusedNode);

        var modalBBtn = NodeId.None;
        var modalB = manager.Open(new OverlayOptions
        {
            Kind = OverlayKind.Modal,
            AutoFocusFirstTabbable = true,
            RestoreFocusOnClose = true
        }, (ref ComponentMountContext ctx, NodeId parent, NodeId insertBefore, ref DisposableBag _) =>
        {
            modalBBtn = ctx.CreateElement(ElementTag.Button, "ModalBBtn");
            ctx.AttachChild(parent, modalBBtn, insertBefore);
        });
        Assert.Equal(modalBBtn, focus.FocusedNode);

        Assert.True(manager.Close(modalA));
        Assert.Equal(modalBBtn, focus.FocusedNode);
        Assert.True(manager.Close(modalB));
        Assert.Equal(triggerButton, focus.FocusedNode);

        // Anchor repositioning inside a scrolled ScrollView!
        var viewport = new LayoutRect(0f, 0f, 800f, 600f);
        var dropdown = manager.OpenAnchored(
            OverlayKind.Dropdown,
            triggerButton,
            viewport,
            popupWidth: 160f,
            popupHeight: 100f,
            placement: OverlayPlacement.BottomLeft,
            offset: 4f,
            renderContent: (ref ComponentMountContext ctx, NodeId parent, NodeId insertBefore, ref DisposableBag disposables) =>
            {
                var item = ctx.CreateElement(ElementTag.Div, "Option0");
                ctx.AttachChild(parent, item, insertBefore);
                disposables.Add(new ReactiveEffect(() => _ = sharedSignal.Value, scheduler));
            });

        // Trigger is at (100, 200, 120, 36) -> BottomLeft popup sits at (100, 240).
        Assert.NotNull(dropdown.PlacementResult);
        Assert.Equal(100f, dropdown.PlacementResult!.Value.PopupRect.X, 0.01f);
        Assert.Equal(240f, dropdown.PlacementResult!.Value.PopupRect.Y, 0.01f);

        // Scroll ScrollView down by 120px -> trigger visual viewport Y shifts from 200 -> 80 -> RepositionAll shifts popup Y from 240 -> 120!
        Assert.True(scrollController.ScrollTo(0f, 120f));
        Assert.Equal(1, manager.RepositionAll(viewport));
        Assert.Equal(120f, dropdown.PlacementResult!.Value.PopupRect.Y, 0.01f);

        // Dispose cleans up open overlays, effects, and nodes cleanly.
        manager.Dispose();
        Assert.Equal(0, manager.Count);
        Assert.Equal(0, sharedSignal.SubscriberCount);
        Assert.Equal(baselineNodes, arena.ActiveCount);
    }

    private static (NodeArena Arena, NodeId Root, NodeId Scroller, NodeId Content) CreateVerticalScrollTree(
        float viewportHeight,
        float contentHeight)
    {
        var arena = new NodeArena();
        var root = arena.CreateNode(ElementTag.Root, "Root");
        var scroller = arena.CreateNode(ElementTag.ScrollView, "Scroller");
        arena.GetLayoutSpec(scroller) = new NodeLayoutSpec
        {
            HasExplicitWidth = true,
            HasExplicitHeight = true,
            Width = 300f,
            Height = viewportHeight
        };
        arena.AppendChild(root, scroller);

        var content = arena.CreateNode(ElementTag.Div, "Content");
        arena.GetLayoutSpec(content) = new NodeLayoutSpec
        {
            HasExplicitWidth = true,
            HasExplicitHeight = true,
            Width = 300f,
            Height = contentHeight,
            FlexShrink = 0f
        };
        arena.AppendChild(scroller, content);

        return (arena, root, scroller, content);
    }

    private readonly record struct ListRow(int Id, string Title);
}

/// <summary>
/// Non-parallel steady-state zero-allocation regression checks for M7-01 hot paths:
/// <see cref="ScrollViewController.Advance"/> inertial stepping and <see cref="OverlayPositioner.Compute"/>.
/// </summary>
[Collection(nameof(AllocationTestGroup))]
public sealed class ControlsPrimitivesZeroAllocTests(ITestOutputHelper output)
{
    private const int Warmup = 128;
    private const int Iterations = 200;

    [Fact]
    public void ScrollViewAdvance_AndOverlayPositionerCompute_AllocateZeroBytesInSteadyState()
    {
        var arena = new NodeArena();
        var layout = new FlexLayoutEngine();
        var root = arena.CreateNode(ElementTag.Root, "Root");
        var scroller = arena.CreateNode(ElementTag.ScrollView, "Scroller");
        arena.GetLayoutSpec(scroller) = new NodeLayoutSpec
        {
            HasExplicitWidth = true,
            HasExplicitHeight = true,
            Width = 300f,
            Height = 200f
        };
        arena.AppendChild(root, scroller);

        var content = arena.CreateNode(ElementTag.Div, "Content");
        arena.GetLayoutSpec(content) = new NodeLayoutSpec
        {
            HasExplicitWidth = true,
            HasExplicitHeight = true,
            Width = 300f,
            Height = 100_000f,
            FlexShrink = 0f
        };
        arena.AppendChild(scroller, content);

        using var controller = new ScrollViewController(arena, scroller, ScrollPhysicsProfile.AndroidClamped);
        layout.ComputeLayout(arena, root, 400f, 400f);
        var request = new OverlayPlacementRequest(
            AnchorRect: new LayoutRect(700f, 520f, 80f, 36f),
            PopupWidth: 160f,
            PopupHeight: 90f,
            ViewportRect: new LayoutRect(0f, 0f, 800f, 600f),
            Placement: OverlayPlacement.Bottom,
            Offset: 6f,
            ViewportPadding: 8f,
            ArrowSize: 8f,
            ArrowPadding: 8f);

        // Warmup JIT and caches.
        for (var i = 0; i < Warmup; i++)
        {
            controller.HandleWheel(0f, 20f);
            _ = controller.Advance(16.0);
            _ = OverlayPositioner.Compute(request);
        }

        var activeFrames = 0;
        var checksum = 0f;
        var sample = SteadyAllocationMeasure.Sample(() =>
        {
            activeFrames = 0;
            checksum = 0f;
            for (var i = 0; i < Iterations; i++)
            {
                controller.HandleWheel(0f, 15f);
                if (controller.Advance(16.0))
                {
                    activeFrames++;
                }
                var placement = OverlayPositioner.Compute(request);
                checksum += placement.PopupRect.X + placement.ArrowOffset;
            }
        });

        output.WriteLine(FormattableString.Invariant(
            $"ControlsPrimitives steady hot-path: iterations={Iterations}, activeFrames={activeFrames}, bytes={sample.Bytes}, GC=({sample.Gen0}/{sample.Gen1}/{sample.Gen2}), checksum={checksum:F1}"));

        Assert.Equal(Iterations, activeFrames);
        Assert.Equal(0L, sample.Bytes);
        Assert.Equal(0, sample.Gen0);
        Assert.Equal(0, sample.Gen1);
        Assert.Equal(0, sample.Gen2);
    }

    [Fact]
    public void VirtualListHost_ScrollWindow_ReusesUntrackedReconciliationState()
    {
        var scheduler = new ReactiveScheduler();
        using var scope = scheduler.EnterScope();

        var arena = new NodeArena(initialCapacity: 256);
        var layout = new FlexLayoutEngine();
        var root = arena.CreateNode(ElementTag.Root, "Root");
        var scroller = arena.CreateNode(ElementTag.ScrollView, "Scroller");
        arena.GetLayoutSpec(scroller) = new NodeLayoutSpec
        {
            HasExplicitWidth = true,
            HasExplicitHeight = true,
            Width = 400f,
            Height = 600f
        };
        arena.AppendChild(root, scroller);

        const int totalItems = 100_000;
        const float itemHeight = 40f;
        var items = new ScrollItem[totalItems];
        for (var i = 0; i < items.Length; i++)
        {
            items[i] = new ScrollItem(i, $"Row #{i}");
        }

        using var host = new VirtualListHost<ScrollItem, int>(
            arena,
            scroller,
            keySelector: static item => item.Id,
            mountItem: static (ScrollItem item, int _, ref ComponentMountContext ctx, NodeId parent, NodeId insertBefore, ref DisposableBag _) =>
            {
                var row = ctx.CreateElement(ElementTag.Div);
                ref var spec = ref ctx.Arena.GetLayoutSpec(row);
                spec.HasExplicitHeight = true;
                spec.Height = itemHeight;
                ctx.AttachChild(parent, row, insertBefore);
                ctx.CreateText(row, item.Title);
            },
            options: new VirtualListOptions
            {
                FixedItemHeight = itemHeight,
                Overscan = 3
            },
            scheduler: scheduler);

        host.SetItems(items);
        layout.ComputeLayout(arena, root, 400f, 600f);
        host.SyncWithLayout();

        const int warmup = 64;
        const int iterations = 64;
        for (var i = 0; i < warmup; i++)
        {
            Assert.True(host.ScrollController.ScrollBy(0f, 120f));
            _ = layout.ComputeLayout(arena, root, 400f, 600f);
            host.SyncWithLayout();
        }

        var before = GC.GetAllocatedBytesForCurrentThread();
        for (var i = 0; i < iterations; i++)
        {
            Assert.True(host.ScrollController.ScrollBy(0f, 120f));
            _ = layout.ComputeLayout(arena, root, 400f, 600f);
            host.SyncWithLayout();
        }
        var allocated = GC.GetAllocatedBytesForCurrentThread() - before;

        output.WriteLine(FormattableString.Invariant(
            $"VirtualListHost steady scroll: iterations={iterations}, bytes={allocated}, bytesPerStep={(double)allocated / iterations:F1}, startIndex={host.CurrentRange.StartIndex}, mounted={host.MountedItemCount}"));

        Assert.True(host.CurrentRange.StartIndex > 0);
        Assert.InRange(host.MountedItemCount, 6, 32);
        // Keep this below the pre-optimization ~2 KB/step benchmark while allowing the reconciler's item churn.
        Assert.True(
            allocated <= iterations * 1_800L,
            $"Expected the steady scroll window to stay below 1,800 B/step after warmup, got {allocated / (double)iterations:F1} B/step ({allocated} B total).");
    }

    [Fact]
    public void VirtualListHost_AnimatedScrollToIndex_AfterEmptyOrSmallListGrowthBeforeLayout_AnimatesToTargetItem()
    {
        var scheduler = new ReactiveScheduler();
        using var scope = scheduler.EnterScope();
        var arena = new NodeArena();
        var layout = new FlexLayoutEngine();
        var root = arena.CreateNode(ElementTag.Root, "Root");
        ref var rootSpec = ref arena.GetLayoutSpec(root);
        rootSpec.Width = 400f;
        rootSpec.Height = 200f;
        rootSpec.HasExplicitWidth = true;
        rootSpec.HasExplicitHeight = true;

        var scrollNode = arena.CreateNode(ElementTag.ScrollView, "VirtualScroll");
        ref var scrollSpec = ref arena.GetLayoutSpec(scrollNode);
        scrollSpec.Width = 400f;
        scrollSpec.Height = 200f;
        scrollSpec.HasExplicitWidth = true;
        scrollSpec.HasExplicitHeight = true;
        arena.AppendChild(root, scrollNode);

        using var host = new VirtualListHost<ScrollItem, int>(
            arena,
            scrollNode,
            static item => item.Id,
            mountItem: static (item, _, ref ctx, parent, insertBefore, ref _) =>
            {
                var row = ctx.CreateElement(ElementTag.Div, $"Row-{item.Id}");
                ref var spec = ref ctx.Arena.GetLayoutSpec(row);
                spec.Height = 40f;
                spec.HasExplicitHeight = true;
                spec.FlexShrink = 0f;
                ctx.AttachChild(parent, row, insertBefore);
                ctx.CreateText(row, item.Title);
            },
            options: new VirtualListOptions { FixedItemHeight = 40f, Overscan = 2 },
            scheduler: scheduler);

        // 1. Mount empty list and run first layout pass so HasComputedBounds == true and MaxScrollY == 0
        host.SetItems([]);
        _ = layout.ComputeLayout(arena, root, 400f, 200f);
        Assert.True(host.ScrollController.Bounds.MaxScrollY <= 0.001f);

        // 2. Grow to 1,000 items (40,000px total, MaxScrollY will become 39,800px) and immediately call animated ScrollToIndex(999) BEFORE next layout
        var largeItems = new ScrollItem[1000];
        for (var i = 0; i < largeItems.Length; i++)
        {
            largeItems[i] = new ScrollItem(i, $"Item {i}");
        }
        host.SetItems(largeItems);
        Assert.True(host.ScrollToIndex(999, ScrollAlignment.Start, animated: true));
        Assert.True(host.ScrollController.IsAnimating);

        // Even if Advance runs once before layout updates bounds, the deferred animated target is preserved
        Assert.True(host.ScrollController.Advance(16.0));
        Assert.True(host.ScrollController.IsAnimating);

        // 3. Simulate frame ticks (layout + physics Advance) until animation settles
        var sawIntermediateMotion = false;
        for (var frame = 0; frame < 180; frame++)
        {
            _ = layout.ComputeLayout(arena, root, 400f, 200f);
            var active = host.ScrollController.Advance(16.0);
            if (host.ScrollController.ScrollOffsetY > 100f && host.ScrollController.ScrollOffsetY < 39_000f)
            {
                sawIntermediateMotion = true;
            }
            if (!active)
            {
                break;
            }
        }

        _ = layout.ComputeLayout(arena, root, 400f, 200f);
        Assert.True(sawIntermediateMotion, "Expected smooth intermediate animated scroll positions rather than instant jump or stuck at 0.");
        Assert.False(host.ScrollController.IsAnimating);
        Assert.Equal(39_800f, host.ScrollController.ScrollOffsetY, precision: 0);
        Assert.True(host.TryGetMountedItemNode(999, out var lastItemNode));
        Assert.True(arena.IsAlive(lastItemNode));
    }

    private readonly record struct ScrollItem(int Id, string Title);
}
