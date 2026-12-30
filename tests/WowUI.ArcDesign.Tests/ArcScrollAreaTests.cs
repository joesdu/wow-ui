using WowUI.ArcDesign;
using WowUI.Controls;
using WowUI.Core;
using WowUI.Desktop;
using WowUI.Layout;
using WowUI.Reactive;
using WowUI.Style;
using Xunit;

namespace WowUI.Tests;

[CollectionDefinition(nameof(ArcDesignAllocationTestGroup), DisableParallelization = true)]
public sealed class ArcDesignAllocationTestGroup;

/// <summary>
/// Regression tests for GitHub Issue #11:
/// 1. Hide scrollbar track &amp; thumb by default when an axis has no overflow (<see cref="ArcScrollbarVisibility.Auto"/>).
/// 2. Automatically synchronize scrollbar visibility, thumb geometry, and clamped offsets on layout changes
///    (adding/removing/filtering items, expanding/collapsing, container resize) without requiring wheel events.
/// 3. Interactive pointer-captured vertical &amp; horizontal thumb dragging (reaches exact 0 and exact MaxScroll),
///    track click jumping, and leak-free drag cancellation on PointerUp / PointerCancel / LostPointerCapture / overflow loss / unmount.
/// 4. Zero-allocation scroll-bounds notification hot path when bounds are unchanged.
/// </summary>
[Collection(nameof(ArcDesignAllocationTestGroup))]
public sealed class ArcScrollAreaTests
{
    private static (NodeArena Arena, NodeId Root, NodeId Host, FlexLayoutEngine Layout, ArcScrollArea Scroll) CreateScrollHarness(
        float hostWidth,
        float hostHeight,
        ArcScrollOrientation orientation = ArcScrollOrientation.Vertical,
        bool showScrollbar = true,
        ArcScrollbarVisibility visibility = ArcScrollbarVisibility.Auto,
        float maxHeightPx = 0f,
        float maxWidthPx = 0f,
        Action<float, float>? onScroll = null)
    {
        var arena = new NodeArena();
        var root = arena.CreateNode(ElementTag.Root, "Root");
        var host = arena.CreateNode(ElementTag.Div, "ScrollHost");
        StyleResolver.SetInlineStyle(arena, host, new StyleDeclaration
        {
            Width = hostWidth,
            Height = hostHeight
        });
        arena.AppendChild(root, host);

        var scroll = new ArcScrollArea
        {
            Orientation = orientation,
            ShowScrollbar = showScrollbar,
            ScrollbarVisibility = visibility,
            MaxHeightPx = maxHeightPx,
            MaxWidthPx = maxWidthPx,
            OnScroll = onScroll
        };
        scroll.Mount(arena, host);

        // Stretch ArcScrollArea root to fill the fixed host container when explicit MaxHeight/MaxWidth are not used.
        StyleResolver.SetInlineStyle(arena, scroll.RootNode, new StyleDeclaration
        {
            Width = hostWidth,
            Height = hostHeight
        });
        StyleResolver.ResolveTree(arena, root);

        var layout = new FlexLayoutEngine();
        return (arena, root, host, layout, scroll);
    }

    private static List<NodeId> PopulateRows(NodeArena arena, NodeId contentNode, int count, float rowHeight = 28f, float rowWidth = 300f)
    {
        var rows = new List<NodeId>(count);
        for (var i = 0; i < count; i++)
        {
            var row = arena.CreateNode(ElementTag.Div, $"Row_{i}");
            StyleResolver.SetInlineStyle(arena, row, new StyleDeclaration
            {
                Width = rowWidth,
                Height = rowHeight
            });
            arena.AppendChild(contentNode, row);
            rows.Add(row);
        }
        return rows;
    }

    private static void TrimRows(NodeArena arena, List<NodeId> rows, int targetCount)
    {
        while (rows.Count > targetCount)
        {
            var last = rows[^1];
            rows.RemoveAt(rows.Count - 1);
            arena.DestroySubtree(last);
        }
    }

    [Fact]
    public void AutoVisibility_NoOverflow_HidesTracksAndExcludesFromHitTest()
    {
        var (arena, root, _, layout, scroll) = CreateScrollHarness(hostWidth: 400f, hostHeight: 300f);
        _ = PopulateRows(arena, scroll.ContentNode, count: 3, rowHeight: 28f, rowWidth: 380f);
        StyleResolver.ResolveTree(arena, root);
        layout.ComputeLayout(arena, root, 400f, 300f);

        var bounds = scroll.Controller!.Bounds;
        Assert.Equal(300f, bounds.ViewportHeight, 1);
        Assert.Equal(0f, bounds.MaxScrollY, 3);
        Assert.False(scroll.IsVerticalScrollbarVisible);
        Assert.False(scroll.IsHorizontalScrollbarVisible);

        var extTable = LayoutStyleTable.For(arena);
        Assert.True(extTable.IsDisplayNone(scroll.VerticalTrackNode));
        Assert.True(extTable.IsDisplayNone(scroll.HorizontalTrackNode));
        Assert.Equal(0f, arena.GetBoxModel(scroll.VerticalTrackNode).BorderBox.Width);
        Assert.Equal(0f, arena.GetBoxModel(scroll.VerticalTrackNode).BorderBox.Height);
        Assert.True((arena.GetBoundaries(scroll.VerticalTrackNode) & NodeBoundaryFlags.IgnoreHitTest) != 0);
        Assert.True((arena.GetBoundaries(scroll.VerticalThumbNode) & NodeBoundaryFlags.IgnoreHitTest) != 0);

        // Hit-testing along the right edge where the vertical scrollbar would sit must NOT hit the hidden track or thumb.
        var hit = LayoutStacking.HitTest(arena, root, 395f, 40f);
        Assert.NotEqual(scroll.VerticalTrackNode, hit);
        Assert.NotEqual(scroll.VerticalThumbNode, hit);

        scroll.Unmount(arena);
    }

    [Fact]
    public void AutoVisibility_GrowTo24Items_ShowsProportionalThumbWithoutWheel_AndFilterBackTo3HidesAndClamps()
    {
        var scrollCallbacks = new List<(float X, float Y)>();
        var (arena, root, _, layout, scroll) = CreateScrollHarness(
            hostWidth: 400f,
            hostHeight: 300f,
            onScroll: (x, y) => scrollCallbacks.Add((x, y)));

        var boundsChangedEvents = 0;
        scroll.Controller!.BoundsChanged += _ => boundsChangedEvents++;

        // Phase 1: 3 items x 28px = 84px inside 300px viewport -> hidden.
        var rows = PopulateRows(arena, scroll.ContentNode, count: 3, rowHeight: 28f, rowWidth: 380f);
        StyleResolver.ResolveTree(arena, root);
        layout.ComputeLayout(arena, root, 400f, 300f);

        Assert.False(scroll.IsVerticalScrollbarVisible);
        Assert.Equal(0f, scroll.Controller.Bounds.MaxScrollY, 3);
        Assert.True(boundsChangedEvents >= 1);

        // Phase 2: Grow to 24 items x 28px = 672px -> MaxScrollY = 372, scrollbar shows automatically on layout (no wheel!).
        var beforeGrowEvents = boundsChangedEvents;
        rows.AddRange(PopulateRows(arena, scroll.ContentNode, count: 21, rowHeight: 28f, rowWidth: 380f));
        StyleResolver.ResolveTree(arena, root);
        layout.ComputeLayout(arena, root, 400f, 300f);

        Assert.True(boundsChangedEvents > beforeGrowEvents);
        var grownBounds = scroll.Controller.Bounds;
        Assert.Equal(300f, grownBounds.ViewportHeight, 1);
        Assert.Equal(672f, grownBounds.ScrollContentHeight, 1);
        Assert.Equal(372f, grownBounds.MaxScrollY, 1);
        Assert.True(scroll.IsVerticalScrollbarVisible);
        Assert.False(scroll.IsHorizontalScrollbarVisible);

        var extTable = LayoutStyleTable.For(arena);
        Assert.False(extTable.IsDisplayNone(scroll.VerticalTrackNode));
        Assert.True((arena.GetBoundaries(scroll.VerticalTrackNode) & NodeBoundaryFlags.IgnoreHitTest) == 0);
        Assert.True((arena.GetBoundaries(scroll.VerticalThumbNode) & NodeBoundaryFlags.IgnoreHitTest) == 0);

        var trackBox = arena.GetBoxModel(scroll.VerticalTrackNode).BorderBox;
        var thumbBox = arena.GetBoxModel(scroll.VerticalThumbNode).BorderBox;
        Assert.Equal(296f, trackBox.Height, 1);
        Assert.Equal(6f, trackBox.Width, 1);
        var expectedThumbHeight = 296f * (300f / 672f);
        Assert.InRange(thumbBox.Height, expectedThumbHeight - 0.5f, expectedThumbHeight + 0.5f);
        Assert.InRange(scroll.VerticalThumbHeightPx, expectedThumbHeight - 0.5f, expectedThumbHeight + 0.5f);

        // Thumb is hit-testable at its visual center.
        var thumbCenterX = thumbBox.X + (thumbBox.Width * 0.5f);
        var thumbCenterY = thumbBox.Y + (thumbBox.Height * 0.5f);
        Assert.Equal(scroll.VerticalThumbNode, LayoutStacking.HitTest(arena, root, thumbCenterX, thumbCenterY));

        // Phase 3: Scroll down, then filter list back from 24 items to 3 items and run layout (no wheel!).
        Assert.True(scroll.ScrollTo(0f, 240f));
        Assert.Equal(240f, scroll.CurrentScrollY, 1);
        scrollCallbacks.Clear();

        TrimRows(arena, rows, targetCount: 3);
        layout.ComputeLayout(arena, root, 400f, 300f);

        Assert.Equal(0f, scroll.Controller.Bounds.MaxScrollY, 3);
        Assert.Equal(0f, scroll.CurrentScrollY, 3);
        Assert.False(scroll.IsVerticalScrollbarVisible);
        Assert.True(extTable.IsDisplayNone(scroll.VerticalTrackNode));
        Assert.Equal(0f, arena.GetBoxModel(scroll.VerticalTrackNode).BorderBox.Height);
        Assert.True((arena.GetBoundaries(scroll.VerticalThumbNode) & NodeBoundaryFlags.IgnoreHitTest) != 0);
        Assert.Contains(scrollCallbacks, cb => MathF.Abs(cb.Y) < 0.001f);

        scroll.Unmount(arena);
    }

    [Fact]
    public void VerticalThumbDrag_AcquiresCapture_DragsToExactMaxScrollY_AndReleasesOnPointerUp()
    {
        var scrollEvents = new List<float>();
        var (arena, root, _, layout, scroll) = CreateScrollHarness(
            hostWidth: 400f,
            hostHeight: 300f,
            onScroll: (_, y) => scrollEvents.Add(y));

        _ = PopulateRows(arena, scroll.ContentNode, count: 24, rowHeight: 28f, rowWidth: 380f);
        StyleResolver.ResolveTree(arena, root);
        layout.ComputeLayout(arena, root, 400f, 300f);

        var maxScrollY = scroll.Controller!.Bounds.MaxScrollY;
        Assert.Equal(372f, maxScrollY, 1);

        var thumbRect = OverlayPositioner.ComputeNodeViewportRect(arena, scroll.VerticalThumbNode);
        var startX = thumbRect.X + (thumbRect.Width * 0.5f);
        var startY = thumbRect.Y + (thumbRect.Height * 0.5f);
        Assert.Equal(scroll.VerticalThumbNode, LayoutStacking.HitTest(arena, root, startX, startY));

        // PointerDown acquires capture and activates dragging visual state.
        var down = new RoutedEvent(EventKind.PointerDown, scroll.VerticalThumbNode)
        {
            PointerId = 1,
            PointerButton = 0,
            PointerX = startX,
            PointerY = startY
        };
        arena.DispatchEvent(down);

        Assert.True(down.IsDefaultPrevented);
        Assert.True(down.IsPropagationStopped);
        Assert.True(scroll.IsDraggingScrollbar);
        Assert.True(arena.HasPointerCapture(scroll.VerticalThumbNode, 1));
        Assert.True((arena.GetState(scroll.VerticalThumbNode) & ElementStateFlags.Dragging) != 0);
        Assert.Equal("true", StyleResolver.GetDataAttribute(arena, scroll.VerticalThumbNode, "data-dragging"));

        // Incremental PointerMove downward moves smoothly and keeps thumb TranslateY synchronized.
        var trackRect = OverlayPositioner.ComputeNodeViewportRect(arena, scroll.VerticalTrackNode);
        var travel = trackRect.Height - thumbRect.Height;
        Assert.True(travel > 100f);

        arena.DispatchEvent(new RoutedEvent(EventKind.PointerMove, root)
        {
            PointerId = 1,
            PointerX = startX - 80f, // Pointer moved horizontally outside track: capture must still route!
            PointerY = startY + (travel * 0.5f)
        });
        Assert.InRange(scroll.CurrentScrollY, (maxScrollY * 0.5f) - 0.5f, (maxScrollY * 0.5f) + 0.5f);
        Assert.InRange(scroll.VerticalThumbOffsetPx, (travel * 0.5f) - 0.5f, (travel * 0.5f) + 0.5f);
        Assert.InRange(arena.GetVisualStyle(scroll.VerticalThumbNode).TranslateY, (travel * 0.5f) - 0.5f, (travel * 0.5f) + 0.5f);

        // Dragging past bottom reaches exact MaxScrollY (触底).
        arena.DispatchEvent(new RoutedEvent(EventKind.PointerMove, root)
        {
            PointerId = 1,
            PointerX = startX,
            PointerY = startY + travel + 150f
        });
        Assert.Equal(maxScrollY, scroll.CurrentScrollY, 3);
        Assert.Equal(travel, scroll.VerticalThumbOffsetPx, 2);

        // Dragging back past top reaches exact 0 (触顶).
        arena.DispatchEvent(new RoutedEvent(EventKind.PointerMove, root)
        {
            PointerId = 1,
            PointerX = startX,
            PointerY = startY - 200f
        });
        Assert.Equal(0f, scroll.CurrentScrollY, 3);
        Assert.Equal(0f, scroll.VerticalThumbOffsetPx, 3);

        // Drag back to 100% and release with PointerUp.
        arena.DispatchEvent(new RoutedEvent(EventKind.PointerMove, root)
        {
            PointerId = 1,
            PointerX = startX,
            PointerY = startY + travel
        });
        Assert.Equal(maxScrollY, scroll.CurrentScrollY, 3);

        arena.DispatchEvent(new RoutedEvent(EventKind.PointerUp, root)
        {
            PointerId = 1,
            PointerX = startX,
            PointerY = startY + travel
        });

        Assert.False(scroll.IsDraggingScrollbar);
        Assert.Equal(NodeId.None, arena.GetPointerCapture(1));
        Assert.True((arena.GetState(scroll.VerticalThumbNode) & ElementStateFlags.Dragging) == 0);
        Assert.Equal("false", StyleResolver.GetDataAttribute(arena, scroll.VerticalThumbNode, "data-dragging"));
        Assert.True(scrollEvents.Count >= 3);

        // Further PointerMove after PointerUp must NOT move scroll offset.
        arena.DispatchEvent(new RoutedEvent(EventKind.PointerMove, scroll.VerticalThumbNode)
        {
            PointerId = 1,
            PointerX = startX,
            PointerY = startY
        });
        Assert.Equal(maxScrollY, scroll.CurrentScrollY, 3);

        scroll.Unmount(arena);
    }

    [Fact]
    public void ThumbDrag_PointerCancel_LostCapture_AndOverflowLossMidDrag_CancelCleanly()
    {
        var (arena, root, _, layout, scroll) = CreateScrollHarness(hostWidth: 400f, hostHeight: 300f);
        var rows = PopulateRows(arena, scroll.ContentNode, count: 24, rowHeight: 28f, rowWidth: 380f);
        StyleResolver.ResolveTree(arena, root);
        layout.ComputeLayout(arena, root, 400f, 300f);

        var thumbRect = OverlayPositioner.ComputeNodeViewportRect(arena, scroll.VerticalThumbNode);
        var cx = thumbRect.X + (thumbRect.Width * 0.5f);
        var cy = thumbRect.Y + (thumbRect.Height * 0.5f);

        // Case 1: PointerCancel terminates drag & releases capture.
        arena.DispatchEvent(new RoutedEvent(EventKind.PointerDown, scroll.VerticalThumbNode) { PointerId = 2, PointerX = cx, PointerY = cy });
        Assert.True(scroll.IsDraggingScrollbar);
        Assert.True(arena.HasPointerCapture(scroll.VerticalThumbNode, 2));

        arena.DispatchEvent(new RoutedEvent(EventKind.PointerCancel, root) { PointerId = 2, PointerX = cx, PointerY = cy + 40f });
        Assert.False(scroll.IsDraggingScrollbar);
        Assert.Equal(NodeId.None, arena.GetPointerCapture(2));
        Assert.True((arena.GetState(scroll.VerticalThumbNode) & ElementStateFlags.Dragging) == 0);

        var offsetAfterCancel = scroll.CurrentScrollY;
        arena.DispatchEvent(new RoutedEvent(EventKind.PointerMove, scroll.VerticalThumbNode) { PointerId = 2, PointerX = cx, PointerY = cy + 120f });
        Assert.Equal(offsetAfterCancel, scroll.CurrentScrollY, 3);

        // Case 2: External capture theft / LostPointerCapture terminates drag cleanly.
        var thief = arena.CreateNode(ElementTag.Div, "CaptureThief");
        arena.AppendChild(root, thief);

        arena.DispatchEvent(new RoutedEvent(EventKind.PointerDown, scroll.VerticalThumbNode) { PointerId = 3, PointerX = cx, PointerY = cy });
        Assert.True(scroll.IsDraggingScrollbar);
        Assert.True(arena.HasPointerCapture(scroll.VerticalThumbNode, 3));

        arena.SetPointerCapture(thief, 3);
        Assert.False(scroll.IsDraggingScrollbar);
        Assert.True((arena.GetState(scroll.VerticalThumbNode) & ElementStateFlags.Dragging) == 0);
        arena.ReleasePointerCapture(thief, 3);

        arena.DispatchEvent(new RoutedEvent(EventKind.PointerMove, scroll.VerticalThumbNode) { PointerId = 3, PointerX = cx, PointerY = cy + 150f });
        Assert.Equal(offsetAfterCancel, scroll.CurrentScrollY, 3);

        // Case 3: Overflow disappears mid-drag (items filtered down to 3) -> drag cancels, capture releases, offset clamps to 0.
        arena.DispatchEvent(new RoutedEvent(EventKind.PointerDown, scroll.VerticalThumbNode) { PointerId = 4, PointerX = cx, PointerY = cy });
        arena.DispatchEvent(new RoutedEvent(EventKind.PointerMove, root) { PointerId = 4, PointerX = cx, PointerY = cy + 60f });
        Assert.True(scroll.IsDraggingScrollbar);
        Assert.True(scroll.CurrentScrollY > 0f);

        TrimRows(arena, rows, targetCount: 3);
        layout.ComputeLayout(arena, root, 400f, 300f);

        Assert.False(scroll.IsDraggingScrollbar);
        Assert.Equal(NodeId.None, arena.GetPointerCapture(4));
        Assert.False(scroll.IsVerticalScrollbarVisible);
        Assert.Equal(0f, scroll.CurrentScrollY, 3);

        scroll.Unmount(arena);
    }

    [Fact]
    public void ContainerResize_TogglesOverflowAndUpdatesThumbSizeAutomatically()
    {
        var (arena, root, host, layout, scroll) = CreateScrollHarness(hostWidth: 400f, hostHeight: 800f);
        _ = PopulateRows(arena, scroll.ContentNode, count: 24, rowHeight: 28f, rowWidth: 380f);
        StyleResolver.ResolveTree(arena, root);

        // 800px height > 672px content -> no overflow, hidden.
        layout.ComputeLayout(arena, root, 400f, 800f);
        Assert.False(scroll.IsVerticalScrollbarVisible);
        Assert.Equal(0f, scroll.Controller!.Bounds.MaxScrollY, 3);

        // Shrink container to 300px -> overflows (MaxScrollY = 372), proportional thumb appears.
        StyleResolver.SetInlineStyle(arena, host, new StyleDeclaration { Width = 400f, Height = 300f });
        StyleResolver.SetInlineStyle(arena, scroll.RootNode, new StyleDeclaration { Width = 400f, Height = 300f });
        layout.ComputeLayout(arena, root, 400f, 300f);

        Assert.True(scroll.IsVerticalScrollbarVisible);
        Assert.Equal(372f, scroll.Controller.Bounds.MaxScrollY, 1);
        var thumbAt300 = scroll.VerticalThumbHeightPx;
        Assert.InRange(thumbAt300, (296f * (300f / 672f)) - 0.5f, (296f * (300f / 672f)) + 0.5f);

        // Shrink further to 150px -> MaxScrollY grows to 522, thumb shrinks proportionally.
        StyleResolver.SetInlineStyle(arena, host, new StyleDeclaration { Width = 400f, Height = 150f });
        StyleResolver.SetInlineStyle(arena, scroll.RootNode, new StyleDeclaration { Width = 400f, Height = 150f });
        layout.ComputeLayout(arena, root, 400f, 150f);

        Assert.True(scroll.IsVerticalScrollbarVisible);
        Assert.Equal(522f, scroll.Controller.Bounds.MaxScrollY, 1);
        Assert.True(scroll.VerticalThumbHeightPx < thumbAt300);
        var expectedAt150 = 146f * (150f / 672f);
        Assert.InRange(scroll.VerticalThumbHeightPx, expectedAt150 - 0.5f, expectedAt150 + 0.5f);

        // Scroll down and then expand container back to 720px -> clamps to 0 and hides scrollbar.
        Assert.True(scroll.ScrollTo(0f, 300f));
        StyleResolver.SetInlineStyle(arena, host, new StyleDeclaration { Width = 400f, Height = 720f });
        StyleResolver.SetInlineStyle(arena, scroll.RootNode, new StyleDeclaration { Width = 400f, Height = 720f });
        layout.ComputeLayout(arena, root, 400f, 720f);

        Assert.False(scroll.IsVerticalScrollbarVisible);
        Assert.Equal(0f, scroll.Controller.Bounds.MaxScrollY, 3);
        Assert.Equal(0f, scroll.CurrentScrollY, 3);

        scroll.Unmount(arena);
    }

    [Fact]
    public void HorizontalOrientation_AutoHides_ExpandsFullWidth_AndDragsToExactMaxScrollX()
    {
        var (arena, root, _, layout, scroll) = CreateScrollHarness(
            hostWidth: 300f,
            hostHeight: 120f,
            orientation: ArcScrollOrientation.Horizontal);

        var block = arena.CreateNode(ElementTag.Div, "WideBlock");
        StyleResolver.SetInlineStyle(arena, block, new StyleDeclaration { Width = 120f, Height = 60f });
        arena.AppendChild(scroll.ContentNode, block);
        StyleResolver.ResolveTree(arena, root);

        // No horizontal overflow -> hidden.
        layout.ComputeLayout(arena, root, 300f, 120f);
        Assert.False(scroll.IsHorizontalScrollbarVisible);
        Assert.False(scroll.IsVerticalScrollbarVisible);
        Assert.Equal(0f, scroll.Controller!.Bounds.MaxScrollX, 3);

        // Grow width to 900px -> MaxScrollX = 600, horizontal scrollbar shows and spans full width (300 - 4 = 296px).
        StyleResolver.SetInlineStyle(arena, block, new StyleDeclaration { Width = 900f, Height = 60f });
        layout.ComputeLayout(arena, root, 300f, 120f);

        Assert.True(scroll.IsHorizontalScrollbarVisible);
        Assert.False(scroll.IsVerticalScrollbarVisible);
        Assert.Equal(600f, scroll.Controller.Bounds.MaxScrollX, 1);

        var trackHBox = arena.GetBoxModel(scroll.HorizontalTrackNode).BorderBox;
        var thumbHBox = arena.GetBoxModel(scroll.HorizontalThumbNode).BorderBox;
        Assert.Equal(296f, trackHBox.Width, 1);
        Assert.Equal(6f, trackHBox.Height, 1);

        var thumbRect = OverlayPositioner.ComputeNodeViewportRect(arena, scroll.HorizontalThumbNode);
        var startX = thumbRect.X + (thumbRect.Width * 0.5f);
        var startY = thumbRect.Y + (thumbRect.Height * 0.5f);
        Assert.Equal(scroll.HorizontalThumbNode, LayoutStacking.HitTest(arena, root, startX, startY));

        var travel = trackHBox.Width - thumbHBox.Width;
        arena.DispatchEvent(new RoutedEvent(EventKind.PointerDown, scroll.HorizontalThumbNode) { PointerId = 5, PointerX = startX, PointerY = startY });
        Assert.True(arena.HasPointerCapture(scroll.HorizontalThumbNode, 5));

        // Drag past right edge -> exact MaxScrollX (触右).
        arena.DispatchEvent(new RoutedEvent(EventKind.PointerMove, root) { PointerId = 5, PointerX = startX + travel + 100f, PointerY = startY + 40f });
        Assert.Equal(600f, scroll.CurrentScrollX, 3);
        Assert.Equal(travel, scroll.HorizontalThumbOffsetPx, 2);

        // Drag past left edge -> exact 0.
        arena.DispatchEvent(new RoutedEvent(EventKind.PointerMove, root) { PointerId = 5, PointerX = startX - 100f, PointerY = startY });
        Assert.Equal(0f, scroll.CurrentScrollX, 3);

        // Drag to exact end and release.
        arena.DispatchEvent(new RoutedEvent(EventKind.PointerMove, root) { PointerId = 5, PointerX = startX + travel, PointerY = startY });
        arena.DispatchEvent(new RoutedEvent(EventKind.PointerUp, root) { PointerId = 5, PointerX = startX + travel, PointerY = startY });
        Assert.Equal(600f, scroll.CurrentScrollX, 3);
        Assert.Equal(NodeId.None, arena.GetPointerCapture(5));

        scroll.Unmount(arena);
    }

    [Fact]
    public void BothOrientation_AvoidsCornerOverlap_AndDragsBothAxesToExactMax()
    {
        var (arena, root, _, layout, scroll) = CreateScrollHarness(
            hostWidth: 300f,
            hostHeight: 240f,
            orientation: ArcScrollOrientation.Both);

        var canvas = arena.CreateNode(ElementTag.Div, "Canvas");
        StyleResolver.SetInlineStyle(arena, canvas, new StyleDeclaration { Width = 100f, Height = 80f });
        arena.AppendChild(scroll.ContentNode, canvas);
        StyleResolver.ResolveTree(arena, root);

        // Neither axis overflows -> both hidden.
        layout.ComputeLayout(arena, root, 300f, 240f);
        Assert.False(scroll.IsVerticalScrollbarVisible);
        Assert.False(scroll.IsHorizontalScrollbarVisible);

        // Only vertical overflows -> vertical uses full height (236px), horizontal remains hidden.
        StyleResolver.SetInlineStyle(arena, canvas, new StyleDeclaration { Width = 100f, Height = 600f });
        layout.ComputeLayout(arena, root, 300f, 240f);
        Assert.True(scroll.IsVerticalScrollbarVisible);
        Assert.False(scroll.IsHorizontalScrollbarVisible);
        Assert.Equal(236f, arena.GetBoxModel(scroll.VerticalTrackNode).BorderBox.Height, 1);

        // Both axes overflow -> corner gutter reserved so vertical & horizontal tracks do NOT overlap.
        StyleResolver.SetInlineStyle(arena, canvas, new StyleDeclaration { Width = 900f, Height = 600f });
        layout.ComputeLayout(arena, root, 300f, 240f);
        Assert.True(scroll.IsVerticalScrollbarVisible);
        Assert.True(scroll.IsHorizontalScrollbarVisible);

        var trackV = arena.GetBoxModel(scroll.VerticalTrackNode).BorderBox;
        var trackH = arena.GetBoxModel(scroll.HorizontalTrackNode).BorderBox;
        Assert.Equal(228f, trackV.Height, 1); // 240 - 2 (top) - 10 (corner gutter)
        Assert.Equal(288f, trackH.Width, 1);  // 300 - 2 (left) - 10 (corner gutter)
        Assert.True(trackV.Bottom <= trackH.Y + 0.01f, $"Vertical track bottom ({trackV.Bottom}) overlaps horizontal track top ({trackH.Y}).");
        Assert.True(trackH.Right <= trackV.X + 0.01f, $"Horizontal track right ({trackH.Right}) overlaps vertical track left ({trackV.X}).");

        // Drag vertical thumb to exact MaxScrollY (360).
        var vThumb = OverlayPositioner.ComputeNodeViewportRect(arena, scroll.VerticalThumbNode);
        var vx = vThumb.X + (vThumb.Width * 0.5f);
        var vy = vThumb.Y + (vThumb.Height * 0.5f);
        arena.DispatchEvent(new RoutedEvent(EventKind.PointerDown, scroll.VerticalThumbNode) { PointerId = 6, PointerX = vx, PointerY = vy });
        arena.DispatchEvent(new RoutedEvent(EventKind.PointerMove, root) { PointerId = 6, PointerX = vx, PointerY = vy + 400f });
        arena.DispatchEvent(new RoutedEvent(EventKind.PointerUp, root) { PointerId = 6, PointerX = vx, PointerY = vy + 400f });
        Assert.Equal(360f, scroll.CurrentScrollY, 3);
        Assert.Equal(0f, scroll.CurrentScrollX, 3);

        // Drag horizontal thumb to exact MaxScrollX (600) while preserving CurrentScrollY.
        var hThumb = OverlayPositioner.ComputeNodeViewportRect(arena, scroll.HorizontalThumbNode);
        var hx = hThumb.X + (hThumb.Width * 0.5f);
        var hy = hThumb.Y + (hThumb.Height * 0.5f);
        arena.DispatchEvent(new RoutedEvent(EventKind.PointerDown, scroll.HorizontalThumbNode) { PointerId = 7, PointerX = hx, PointerY = hy });
        arena.DispatchEvent(new RoutedEvent(EventKind.PointerMove, root) { PointerId = 7, PointerX = hx + 500f, PointerY = hy });
        arena.DispatchEvent(new RoutedEvent(EventKind.PointerUp, root) { PointerId = 7, PointerX = hx + 500f, PointerY = hy });
        Assert.Equal(600f, scroll.CurrentScrollX, 3);
        Assert.Equal(360f, scroll.CurrentScrollY, 3);

        scroll.Unmount(arena);
    }

    [Fact]
    public void TrackClickOutsideThumb_JumpsCleanlyAndSupportsImmediateDrag()
    {
        var (arena, root, _, layout, scroll) = CreateScrollHarness(hostWidth: 400f, hostHeight: 300f);
        _ = PopulateRows(arena, scroll.ContentNode, count: 30, rowHeight: 30f, rowWidth: 380f); // 900px -> MaxScrollY = 600
        StyleResolver.ResolveTree(arena, root);
        layout.ComputeLayout(arena, root, 400f, 300f);

        var trackRect = OverlayPositioner.ComputeNodeViewportRect(arena, scroll.VerticalTrackNode);
        var clickX = trackRect.X + (trackRect.Width * 0.5f);
        var clickMidY = trackRect.Y + (trackRect.Height * 0.5f);

        // Clicking the track midpoint outside the top-aligned thumb jumps straight to ~50% scroll.
        Assert.Equal(scroll.VerticalTrackNode, LayoutStacking.HitTest(arena, root, clickX, clickMidY));
        arena.DispatchEvent(new RoutedEvent(EventKind.PointerDown, scroll.VerticalTrackNode)
        {
            PointerId = 8,
            PointerX = clickX,
            PointerY = clickMidY
        });

        Assert.InRange(scroll.CurrentScrollY, 299f, 301f);
        Assert.True(scroll.IsDraggingScrollbar);
        Assert.True(arena.HasPointerCapture(scroll.VerticalTrackNode, 8));

        // Continuing to drag downward from the clicked track position reaches exact MaxScrollY (600).
        arena.DispatchEvent(new RoutedEvent(EventKind.PointerMove, root)
        {
            PointerId = 8,
            PointerX = clickX,
            PointerY = trackRect.Bottom + 50f
        });
        Assert.Equal(600f, scroll.CurrentScrollY, 3);

        arena.DispatchEvent(new RoutedEvent(EventKind.PointerUp, root)
        {
            PointerId = 8,
            PointerX = clickX,
            PointerY = trackRect.Bottom + 50f
        });
        Assert.False(scroll.IsDraggingScrollbar);
        Assert.Equal(NodeId.None, arena.GetPointerCapture(8));

        // Clicking near the top of the track jumps cleanly back to 0.
        var clickTopY = trackRect.Y + 4f;
        Assert.Equal(scroll.VerticalTrackNode, LayoutStacking.HitTest(arena, root, clickX, clickTopY));
        arena.DispatchEvent(new RoutedEvent(EventKind.PointerDown, scroll.VerticalTrackNode)
        {
            PointerId = 9,
            PointerX = clickX,
            PointerY = clickTopY
        });
        arena.DispatchEvent(new RoutedEvent(EventKind.PointerUp, root)
        {
            PointerId = 9,
            PointerX = clickX,
            PointerY = clickTopY
        });
        Assert.Equal(0f, scroll.CurrentScrollY, 3);

        scroll.Unmount(arena);
    }

    [Fact]
    public void ShowScrollbarFalse_AndVisibilityPolicies_AreRespected()
    {
        // 1. ShowScrollbar = false hides scrollbars even when overflowing AND even if ScrollbarVisibility = Always.
        {
            var (arena, root, _, layout, scroll) = CreateScrollHarness(
                hostWidth: 400f,
                hostHeight: 300f,
                showScrollbar: false,
                visibility: ArcScrollbarVisibility.Always);
            _ = PopulateRows(arena, scroll.ContentNode, count: 24, rowHeight: 28f, rowWidth: 380f);
            StyleResolver.ResolveTree(arena, root);
            layout.ComputeLayout(arena, root, 400f, 300f);

            Assert.Equal(372f, scroll.Controller!.Bounds.MaxScrollY, 1);
            Assert.False(scroll.IsVerticalScrollbarVisible);
            Assert.True(LayoutStyleTable.For(arena).IsDisplayNone(scroll.VerticalTrackNode));
            Assert.True((arena.GetBoundaries(scroll.VerticalThumbNode) & NodeBoundaryFlags.IgnoreHitTest) != 0);
            scroll.Unmount(arena);
        }

        // 2. ScrollbarVisibility = Never hides scrollbars even when ShowScrollbar = true and overflowing.
        {
            var (arena, root, _, layout, scroll) = CreateScrollHarness(
                hostWidth: 400f,
                hostHeight: 300f,
                showScrollbar: true,
                visibility: ArcScrollbarVisibility.Never);
            _ = PopulateRows(arena, scroll.ContentNode, count: 24, rowHeight: 28f, rowWidth: 380f);
            StyleResolver.ResolveTree(arena, root);
            layout.ComputeLayout(arena, root, 400f, 300f);

            Assert.False(scroll.IsVerticalScrollbarVisible);
            Assert.True(LayoutStyleTable.For(arena).IsDisplayNone(scroll.VerticalTrackNode));
            scroll.Unmount(arena);
        }

        // 3. ScrollbarVisibility = Always preserves visible track & thumb even with zero overflow.
        {
            var (arena, root, _, layout, scroll) = CreateScrollHarness(
                hostWidth: 400f,
                hostHeight: 300f,
                showScrollbar: true,
                visibility: ArcScrollbarVisibility.Always);
            _ = PopulateRows(arena, scroll.ContentNode, count: 3, rowHeight: 28f, rowWidth: 380f);
            StyleResolver.ResolveTree(arena, root);
            layout.ComputeLayout(arena, root, 400f, 300f);

            Assert.Equal(0f, scroll.Controller!.Bounds.MaxScrollY, 3);
            Assert.True(scroll.IsVerticalScrollbarVisible);
            Assert.False(LayoutStyleTable.For(arena).IsDisplayNone(scroll.VerticalTrackNode));
            Assert.Equal(296f, arena.GetBoxModel(scroll.VerticalTrackNode).BorderBox.Height, 1);
            Assert.Equal(296f, arena.GetBoxModel(scroll.VerticalThumbNode).BorderBox.Height, 1);
            scroll.Unmount(arena);
        }
    }

    [Fact]
    public void DesktopHeadlessSession_FullIssue11Repro_AutoToggleAndThumbDrag()
    {
        var builder = WowUIDesktopApplication.CreateSlimBuilder(["--headless"]);
        builder.Window.Width = 640;
        builder.Window.Height = 480;
        builder.UseArcDesign(o => o.Theme = ArcThemeConfig.LightDefault);

        using var app = builder.Build();
        var exitCode = app.Run(session =>
        {
            var arena = session.Arena;
            var root = session.Context.Root;
            var window = Assert.IsType<HeadlessDesktopWindow>(session.Window);

            var scroll = new ArcScrollArea
            {
                MaxHeightPx = 300f,
                ShowScrollbar = true
            };
            scroll.Mount(arena, root);
            StyleResolver.SetInlineStyle(arena, scroll.RootNode, new StyleDeclaration
            {
                Width = 400f,
                Height = 300f
            });

            // Start with 3 items x 28px = 84px -> scrollbar hidden.
            var rows = PopulateRows(arena, scroll.ContentNode, count: 3, rowHeight: 28f, rowWidth: 380f);
            session.Context.InvalidateTheme();
            _ = session.RenderFrame(16.0);

            Assert.False(scroll.IsVerticalScrollbarVisible);
            Assert.Equal(0f, scroll.Controller!.Bounds.MaxScrollY, 3);

            // Expand to 24 items x 28px = 672px -> single RenderFrame shows scrollbar automatically (no wheel!).
            rows.AddRange(PopulateRows(arena, scroll.ContentNode, count: 21, rowHeight: 28f, rowWidth: 380f));
            _ = session.RenderFrame(16.0);

            Assert.True(scroll.IsVerticalScrollbarVisible);
            Assert.Equal(372f, scroll.Controller.Bounds.MaxScrollY, 1);

            // Real desktop pointer drag on the vertical thumb down past the bottom -> reaches exact MaxScrollY (372).
            var thumbRect = OverlayPositioner.ComputeNodeViewportRect(arena, scroll.VerticalThumbNode);
            var startX = thumbRect.X + (thumbRect.Width * 0.5f);
            var startY = thumbRect.Y + (thumbRect.Height * 0.5f);

            window.SimulatePointerMove(startX, startY);
            window.SimulatePointerDown(startX, startY);
            Assert.True(scroll.IsDraggingScrollbar);
            Assert.True(arena.HasPointerCapture(scroll.VerticalThumbNode, 0));

            window.SimulatePointerMove(startX - 40f, startY + 260f);
            Assert.Equal(372f, scroll.CurrentScrollY, 3);

            window.SimulatePointerUp(startX - 40f, startY + 260f);
            Assert.False(scroll.IsDraggingScrollbar);
            Assert.Equal(NodeId.None, arena.GetPointerCapture(0));

            _ = session.RenderFrame(16.0);
            Assert.Equal(372f, scroll.CurrentScrollY, 3);

            // Filter back to 3 items -> RenderFrame clamps scroll to 0 and hides scrollbar again.
            TrimRows(arena, rows, targetCount: 3);
            _ = session.RenderFrame(16.0);

            Assert.Equal(0f, scroll.CurrentScrollY, 3);
            Assert.False(scroll.IsVerticalScrollbarVisible);
            Assert.True(LayoutStyleTable.For(arena).IsDisplayNone(scroll.VerticalTrackNode));

            scroll.Unmount(arena);
            _ = session.RenderFrame(16.0);
            return 0;
        });

        Assert.Equal(0, exitCode);
    }

    [Fact]
    public void ScrollBoundsHook_ZeroAllocationsAndZeroNotifications_WhenBoundsUnchanged()
    {
        var (arena, root, _, layout, scroll) = CreateScrollHarness(hostWidth: 400f, hostHeight: 300f);
        _ = PopulateRows(arena, scroll.ContentNode, count: 24, rowHeight: 28f, rowWidth: 380f);
        StyleResolver.ResolveTree(arena, root);

        var notifications = 0;
        scroll.Controller!.BoundsChanged += _ => notifications++;

        // Warm up layout caches, initial bounds notification, and current-thread incremental dirty-subtree ArrayPool TLS slot.
        layout.ComputeLayout(arena, root, 400f, 300f);
        arena.MarkDirty(scroll.ViewportNode, DirtyFlags.Layout);
        layout.ComputeLayout(arena, root, 400f, 300f);
        Assert.Equal(1, notifications);

        // Force UpdateNodeScrollBounds to re-run repeatedly with identical bounds and verify zero notifications & zero heap allocations.
        long allocDelta = 0;
        for (var attempt = 0; attempt < 3; attempt++)
        {
            var allocBefore = GC.GetAllocatedBytesForCurrentThread();
            for (var i = 0; i < 64; i++)
            {
                arena.MarkDirty(scroll.ViewportNode, DirtyFlags.Layout);
                layout.ComputeLayout(arena, root, 400f, 300f);
            }
            allocDelta = GC.GetAllocatedBytesForCurrentThread() - allocBefore;
            if (allocDelta == 0L)
            {
                break;
            }
        }

        Assert.Equal(1, notifications);
        Assert.Equal(0L, allocDelta);

        scroll.Unmount(arena);
    }

    [Fact]
    public void CollapsiblePanelToggle_AndMaxHeightOnlyLayout_UpdateScrollbarAutomatically()
    {
        var arena = new NodeArena();
        var root = arena.CreateNode(ElementTag.Root, "Root");
        var scroll = new ArcScrollArea { MaxHeightPx = 300f };
        scroll.Mount(arena, root);

        var header = arena.CreateNode(ElementTag.Div, "Header");
        StyleResolver.SetInlineStyle(arena, header, new StyleDeclaration { Width = 360f, Height = 60f });
        arena.AppendChild(scroll.ContentNode, header);

        var collapsiblePanel = arena.CreateNode(ElementTag.Div, "CollapsiblePanel");
        StyleResolver.SetInlineStyle(arena, collapsiblePanel, new StyleDeclaration { Width = 360f, Height = 540f });
        LayoutStyleTable.Edit(arena, collapsiblePanel).Display = LayoutDisplayMode.None;
        arena.AppendChild(scroll.ContentNode, collapsiblePanel);

        StyleResolver.ResolveTree(arena, root);
        var layout = new FlexLayoutEngine();

        // Collapsed: only 60px header -> fits under MaxHeightPx = 300 -> hidden.
        layout.ComputeLayout(arena, root, 400f, 600f);
        Assert.False(scroll.IsVerticalScrollbarVisible);
        Assert.Equal(0f, scroll.Controller!.Bounds.MaxScrollY, 3);

        // Expand panel: 60 + 540 = 600px clamped by MaxHeightPx = 300 -> MaxScrollY = 300, track aligns to 300px root.
        LayoutStyleTable.Edit(arena, collapsiblePanel).Display = LayoutDisplayMode.Flex;
        layout.ComputeLayout(arena, root, 400f, 600f);
        Assert.True(scroll.IsVerticalScrollbarVisible);
        Assert.Equal(300f, scroll.Controller.Bounds.ViewportHeight, 1);
        Assert.Equal(300f, scroll.Controller.Bounds.MaxScrollY, 1);
        Assert.Equal(296f, arena.GetBoxModel(scroll.VerticalTrackNode).BorderBox.Height, 1);

        // Scroll partway and collapse panel again -> clamps back to 0 and hides scrollbar without any wheel event.
        Assert.True(scroll.ScrollTo(0f, 180f));
        LayoutStyleTable.Edit(arena, collapsiblePanel).Display = LayoutDisplayMode.None;
        layout.ComputeLayout(arena, root, 400f, 600f);
        Assert.Equal(0f, scroll.CurrentScrollY, 3);
        Assert.Equal(0f, scroll.Controller.Bounds.MaxScrollY, 3);
        Assert.False(scroll.IsVerticalScrollbarVisible);

        scroll.Unmount(arena);
    }

    [Fact]
    public void DynamicShowScrollbarToggle_AndUnmountMidDrag_ReleaseCaptureCleanly()
    {
        var (arena, root, _, layout, scroll) = CreateScrollHarness(hostWidth: 400f, hostHeight: 300f);
        _ = PopulateRows(arena, scroll.ContentNode, count: 24, rowHeight: 28f, rowWidth: 380f);
        StyleResolver.ResolveTree(arena, root);
        layout.ComputeLayout(arena, root, 400f, 300f);

        Assert.True(scroll.IsVerticalScrollbarVisible);

        var thumbRect = OverlayPositioner.ComputeNodeViewportRect(arena, scroll.VerticalThumbNode);
        var cx = thumbRect.X + (thumbRect.Width * 0.5f);
        var cy = thumbRect.Y + (thumbRect.Height * 0.5f);

        // Start drag, then dynamically disable ShowScrollbar -> drag cancels, capture releases, track hides.
        arena.DispatchEvent(new RoutedEvent(EventKind.PointerDown, scroll.VerticalThumbNode) { PointerId = 10, PointerX = cx, PointerY = cy });
        Assert.True(scroll.IsDraggingScrollbar);
        Assert.True(arena.HasPointerCapture(scroll.VerticalThumbNode, 10));

        scroll.ShowScrollbar = false;
        ReactiveScheduler.Current.FlushFrame();
        layout.ComputeLayout(arena, root, 400f, 300f);

        Assert.False(scroll.IsDraggingScrollbar);
        Assert.Equal(NodeId.None, arena.GetPointerCapture(10));
        Assert.False(scroll.IsVerticalScrollbarVisible);
        Assert.True(LayoutStyleTable.For(arena).IsDisplayNone(scroll.VerticalTrackNode));

        // Re-enable ShowScrollbar -> scrollbar becomes visible and draggable again; unmount mid-drag releases capture.
        scroll.ShowScrollbar = true;
        ReactiveScheduler.Current.FlushFrame();
        layout.ComputeLayout(arena, root, 400f, 300f);
        Assert.True(scroll.IsVerticalScrollbarVisible);

        thumbRect = OverlayPositioner.ComputeNodeViewportRect(arena, scroll.VerticalThumbNode);
        cx = thumbRect.X + (thumbRect.Width * 0.5f);
        cy = thumbRect.Y + (thumbRect.Height * 0.5f);
        arena.DispatchEvent(new RoutedEvent(EventKind.PointerDown, scroll.VerticalThumbNode) { PointerId = 11, PointerX = cx, PointerY = cy });
        Assert.True(arena.HasPointerCapture(scroll.VerticalThumbNode, 11));

        scroll.Unmount(arena);
        Assert.False(scroll.IsDraggingScrollbar);
        Assert.Equal(NodeId.None, arena.GetPointerCapture(11));
    }
}
