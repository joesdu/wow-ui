using WowUI.Controls;
using WowUI.Core;
using WowUI.Layout;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.ArcDesign;

/// <summary>Scrollable axis configuration for <see cref="ArcScrollArea"/>.</summary>
public enum ArcScrollOrientation : byte
{
    Vertical = 0,
    Horizontal = 1,
    Both = 2
}

/// <summary>Scrollbar visibility policy for <see cref="ArcScrollArea"/>.</summary>
public enum ArcScrollbarVisibility : byte
{
    /// <summary>Show each axis's scrollbar only when content overflows that axis (default).</summary>
    Auto = 0,

    /// <summary>Always show enabled-axis scrollbars even when content fits without overflow.</summary>
    Always = 1,

    /// <summary>Never show scrollbars on any axis.</summary>
    Never = 2
}

/// <summary>
/// Smooth scroll container (<c>ArcScrollArea.wowui</c> + <c>ArcScrollArea.wowui.cs</c>)
/// backed by <see cref="ScrollViewController"/> with configurable scroll axes, max viewport bounds,
/// programmatic scroll offsets, automatic overflow-aware scrollbar visibility, and pointer-captured thumb dragging.
/// </summary>
public partial class ArcScrollArea
{
    private const float ScrollOverflowEpsilon = 0.0001f;
    private const float TrackEdgeInsetPx = 2f;
    private const float CornerGutterInsetPx = 10f;
    private const float MinThumbLengthPx = 24f;

    private static readonly ushort IsDraggingClassAtom = CssAtomRegistry.Intern("is-dragging");

    private enum DragAxis : byte
    {
        None = 0,
        Vertical = 1,
        Horizontal = 2
    }

    private readonly StyleDeclaration _thumbVInlineStyle = new();
    private readonly StyleDeclaration _thumbHInlineStyle = new();

    private NodeId _rootNode = NodeId.None;
    private NodeId _viewportNode = NodeId.None;
    private NodeId _contentNode = NodeId.None;
    private NodeId _trackVNode = NodeId.None;
    private NodeId _thumbVNode = NodeId.None;
    private NodeId _trackHNode = NodeId.None;
    private NodeId _thumbHNode = NodeId.None;
    private ScrollViewController? _controller;

    private float _lastSyncedOffsetX;
    private float _lastSyncedOffsetY;
    private bool _appliedRootMaxH;
    private bool _appliedRootMaxW;

    private bool _showVTrack;
    private bool _showHTrack;
    private bool _interactiveVTrack;
    private bool _interactiveHTrack;
    private float _appliedVBottomInset = TrackEdgeInsetPx;
    private float _appliedHRightInset = TrackEdgeInsetPx;
    private float _thumbVHeight;
    private float _thumbVOffset;
    private float _thumbHWidth;
    private float _thumbHOffset;
    private float _lastTrackVLength;
    private float _lastTrackHLength;
    private bool _hasAppliedThumbVStyle;
    private bool _hasAppliedThumbHStyle;

    private DragAxis _dragAxis;
    private NodeId _dragCaptureNode = NodeId.None;
    private int _dragPointerId = -1;
    private float _dragStartPointerCoord;
    private float _dragStartScrollOffset;

    /// <summary>Underlying <see cref="ScrollViewController"/> driving inertial scroll physics.</summary>
    public ScrollViewController? Controller => _controller;

    /// <summary>Inner scroll viewport node.</summary>
    public NodeId ViewportNode => _viewportNode;

    /// <summary>Scrollable content host node.</summary>
    public NodeId ContentNode => _contentNode;

    /// <summary>Vertical scrollbar track node.</summary>
    public NodeId VerticalTrackNode => _trackVNode;

    /// <summary>Vertical scrollbar thumb node.</summary>
    public NodeId VerticalThumbNode => _thumbVNode;

    /// <summary>Horizontal scrollbar track node.</summary>
    public NodeId HorizontalTrackNode => _trackHNode;

    /// <summary>Horizontal scrollbar thumb node.</summary>
    public NodeId HorizontalThumbNode => _thumbHNode;

    /// <summary>Current clamped horizontal scroll offset.</summary>
    public float CurrentScrollX => _controller?.ScrollOffsetX ?? 0f;

    /// <summary>Current clamped vertical scroll offset.</summary>
    public float CurrentScrollY => _controller?.ScrollOffsetY ?? 0f;

    /// <summary>True when the vertical scrollbar track and thumb are currently shown.</summary>
    public bool IsVerticalScrollbarVisible => _showVTrack;

    /// <summary>True when the horizontal scrollbar track and thumb are currently shown.</summary>
    public bool IsHorizontalScrollbarVisible => _showHTrack;

    /// <summary>True while a pointer-captured scrollbar thumb or track drag is active.</summary>
    public bool IsDraggingScrollbar => _dragAxis != DragAxis.None;

    /// <summary>Computed vertical scrollbar thumb length in logical pixels (0 when hidden).</summary>
    public float VerticalThumbHeightPx => _thumbVHeight;

    /// <summary>Computed vertical scrollbar thumb offset along the track in logical pixels.</summary>
    public float VerticalThumbOffsetPx => _thumbVOffset;

    /// <summary>Computed horizontal scrollbar thumb length in logical pixels (0 when hidden).</summary>
    public float HorizontalThumbWidthPx => _thumbHWidth;

    /// <summary>Computed horizontal scrollbar thumb offset along the track in logical pixels.</summary>
    public float HorizontalThumbOffsetPx => _thumbHOffset;

    /// <summary>Scrolls to logical coordinates (<paramref name="offsetX"/>, <paramref name="offsetY"/>).</summary>
    public bool ScrollTo(float offsetX, float offsetY, bool animated = false)
        => _controller?.ScrollTo(offsetX, offsetY, animated) ?? false;

    /// <summary>Scrolls immediately by (<paramref name="deltaX"/>, <paramref name="deltaY"/>).</summary>
    public bool ScrollBy(float deltaX, float deltaY)
        => _controller?.ScrollBy(deltaX, deltaY) ?? false;

    /// <summary>Advances inertial scroll physics by <paramref name="deltaMs"/> milliseconds.</summary>
    public bool Advance(double deltaMs)
        => _controller?.Advance(deltaMs) ?? false;

    partial void OnBuilding(ref ComponentMountContext ctx, ref DisposableBag disposables)
    {
        AttachArena(ctx.Arena);
        _lastSyncedOffsetX = ScrollOffsetX;
        _lastSyncedOffsetY = ScrollOffsetY;
        _appliedRootMaxH = false;
        _appliedRootMaxW = false;
        _showVTrack = false;
        _showHTrack = false;
        _interactiveVTrack = false;
        _interactiveHTrack = false;
        _appliedVBottomInset = TrackEdgeInsetPx;
        _appliedHRightInset = TrackEdgeInsetPx;
        _thumbVHeight = 0f;
        _thumbVOffset = 0f;
        _thumbHWidth = 0f;
        _thumbHOffset = 0f;
        _lastTrackVLength = 0f;
        _lastTrackHLength = 0f;
        _hasAppliedThumbVStyle = false;
        _hasAppliedThumbHStyle = false;
        _dragAxis = DragAxis.None;
        _dragCaptureNode = NodeId.None;
        _dragPointerId = -1;
    }

    partial void OnBuilt(ref ComponentMountContext ctx, NodeId rootNode, ref DisposableBag disposables)
    {
        var arena = ctx.Arena;
        var scheduler = ReactiveScheduler.Current;
        _rootNode = rootNode;

        if (!_viewportNode.IsNone && arena.IsAlive(_viewportNode))
        {
            var (overflowX, overflowY) = ResolveOverflowModes(Orientation);
            var controller = new ScrollViewController(
                arena,
                _viewportNode,
                profile: ScrollPhysicsProfile.DesktopSmooth,
                overflowX: overflowX,
                overflowY: overflowY,
                attachWheelListener: false,
                overscrollVisualNode: _contentNode);
            _controller = controller;

            void HandleScrolled(float x, float y)
            {
                if (arena.IsAlive(_viewportNode))
                {
                    UpdateScrollbars(arena, controller, forceSync: false);
                }
                OnScroll?.Invoke(x, y);
            }

            void HandleBoundsChanged(ScrollBounds _)
            {
                if (arena.IsAlive(_viewportNode))
                {
                    UpdateScrollbars(arena, controller, forceSync: false);
                }
            }

            void HandleWheelScroll(RoutedEvent evt)
            {
                if (!arena.IsAlive(_viewportNode)) return;
                var dx = Orientation == ArcScrollOrientation.Vertical ? 0f : evt.DeltaX;
                var dy = Orientation == ArcScrollOrientation.Horizontal ? 0f : evt.DeltaY;
                if (dx == 0f && dy == 0f) return;
                if (controller.ScrollBy(dx, dy))
                {
                    evt.PreventDefault();
                    evt.StopPropagation();
                }
            }

            var viewportNode = _viewportNode;
            arena.AddEventListener(viewportNode, EventKind.Scroll, HandleWheelScroll);
            controller.Scrolled += HandleScrolled;
            controller.BoundsChanged += HandleBoundsChanged;

            AttachScrollbarPointerListeners(arena, ref disposables);

            disposables.Add(new ActionDisposable(() =>
            {
                EndThumbDrag(arena, releaseCapture: true);
                if (arena.IsAlive(viewportNode))
                {
                    arena.RemoveEventListener(viewportNode, EventKind.Scroll, HandleWheelScroll);
                }
                controller.Scrolled -= HandleScrolled;
                controller.BoundsChanged -= HandleBoundsChanged;
                _controller = null;
                _rootNode = NodeId.None;
                controller.Dispose();
            }));

            // Sync Orientation, MaxHeightPx, MaxWidthPx, ShowScrollbar, ScrollbarVisibility
            disposables.Add(new ReactiveEffect(() =>
            {
                _ = Orientation;
                _ = MaxHeightPx;
                _ = MaxWidthPx;
                _ = ShowScrollbar;
                _ = ScrollbarVisibility;
                ApplyViewportConstraints(arena);
            }, scheduler));

            // Sync programmatic ScrollOffsetX / ScrollOffsetY
            disposables.Add(new ReactiveEffect(() =>
            {
                var targetX = float.IsFinite(ScrollOffsetX) ? MathF.Max(0f, ScrollOffsetX) : 0f;
                var targetY = float.IsFinite(ScrollOffsetY) ? MathF.Max(0f, ScrollOffsetY) : 0f;
                if (MathF.Abs(targetX - _lastSyncedOffsetX) > 0.001f || MathF.Abs(targetY - _lastSyncedOffsetY) > 0.001f)
                {
                    _lastSyncedOffsetX = targetX;
                    _lastSyncedOffsetY = targetY;
                    _ = controller.ScrollTo(targetX, targetY, animated: false);
                }
            }, scheduler));

            if (ScrollOffsetX > 0f || ScrollOffsetY > 0f)
            {
                _ = controller.ScrollTo(MathF.Max(0f, ScrollOffsetX), MathF.Max(0f, ScrollOffsetY), animated: false);
            }
            UpdateScrollbars(arena, controller, forceSync: true);
        }

        ApplyRootSemantics(arena, rootNode, role: SemanticsRole.Group, name: "Scroll Area");
        BindConfigThemeIfPresent(arena, rootNode, ref disposables);
    }

    protected override void RegisterOwnStyleSheet(
        NodeArena arena,
        in ResolvedTheme theme,
        StyleSheetCache cache,
        ArcConfigProvider? config)
    {
        var token = ResolveArcToken(in theme, config, out var patchHash);
        ActiveStyleSheet = RegisterGeneratedStyleSheet(arena, in theme, in token, cache, patchHash);
        ApplyViewportConstraints(arena);
    }

    protected override void OnUnmounting()
    {
        EndThumbDrag(MountedArena, releaseCapture: true);
        base.OnUnmounting();
    }

    private void AttachScrollbarPointerListeners(NodeArena arena, ref DisposableBag disposables)
    {
        AttachAxisPointerListeners(arena, _trackVNode, _thumbVNode, isVertical: true, ref disposables);
        AttachAxisPointerListeners(arena, _trackHNode, _thumbHNode, isVertical: false, ref disposables);
    }

    private void AttachAxisPointerListeners(
        NodeArena arena,
        NodeId trackNode,
        NodeId thumbNode,
        bool isVertical,
        ref DisposableBag disposables)
    {
        if (trackNode.IsNone || !arena.IsAlive(trackNode) || thumbNode.IsNone || !arena.IsAlive(thumbNode))
        {
            return;
        }

        void OnThumbPointerDown(RoutedEvent evt) => HandleThumbPointerDown(arena, isVertical, evt);
        void OnTrackPointerDown(RoutedEvent evt) => HandleTrackPointerDown(arena, isVertical, evt);
        void OnPointerMove(RoutedEvent evt) => HandleDragPointerMove(arena, evt);
        void OnPointerUp(RoutedEvent evt) => HandleDragPointerUp(arena, evt);
        void OnPointerCancel(RoutedEvent evt) => HandleDragPointerCancel(arena, evt);
        void OnLostCapture(RoutedEvent evt) => HandleDragLostCapture(arena, evt);
        static void SwallowClick(RoutedEvent evt) => evt.StopPropagation();

        arena.AddEventListener(thumbNode, EventKind.PointerDown, OnThumbPointerDown);
        arena.AddEventListener(thumbNode, EventKind.PointerMove, OnPointerMove);
        arena.AddEventListener(thumbNode, EventKind.PointerUp, OnPointerUp);
        arena.AddEventListener(thumbNode, EventKind.PointerCancel, OnPointerCancel);
        arena.AddEventListener(thumbNode, EventKind.LostPointerCapture, OnLostCapture);
        arena.AddEventListener(thumbNode, EventKind.Click, SwallowClick);

        arena.AddEventListener(trackNode, EventKind.PointerDown, OnTrackPointerDown);
        arena.AddEventListener(trackNode, EventKind.PointerMove, OnPointerMove);
        arena.AddEventListener(trackNode, EventKind.PointerUp, OnPointerUp);
        arena.AddEventListener(trackNode, EventKind.PointerCancel, OnPointerCancel);
        arena.AddEventListener(trackNode, EventKind.LostPointerCapture, OnLostCapture);
        arena.AddEventListener(trackNode, EventKind.Click, SwallowClick);

        disposables.Add(new ActionDisposable(() =>
        {
            if (arena.IsAlive(thumbNode))
            {
                arena.RemoveEventListener(thumbNode, EventKind.PointerDown, OnThumbPointerDown);
                arena.RemoveEventListener(thumbNode, EventKind.PointerMove, OnPointerMove);
                arena.RemoveEventListener(thumbNode, EventKind.PointerUp, OnPointerUp);
                arena.RemoveEventListener(thumbNode, EventKind.PointerCancel, OnPointerCancel);
                arena.RemoveEventListener(thumbNode, EventKind.LostPointerCapture, OnLostCapture);
                arena.RemoveEventListener(thumbNode, EventKind.Click, SwallowClick);
            }

            if (arena.IsAlive(trackNode))
            {
                arena.RemoveEventListener(trackNode, EventKind.PointerDown, OnTrackPointerDown);
                arena.RemoveEventListener(trackNode, EventKind.PointerMove, OnPointerMove);
                arena.RemoveEventListener(trackNode, EventKind.PointerUp, OnPointerUp);
                arena.RemoveEventListener(trackNode, EventKind.PointerCancel, OnPointerCancel);
                arena.RemoveEventListener(trackNode, EventKind.LostPointerCapture, OnLostCapture);
                arena.RemoveEventListener(trackNode, EventKind.Click, SwallowClick);
            }
        }));
    }

    private void HandleThumbPointerDown(NodeArena arena, bool isVertical, RoutedEvent evt)
    {
        if (evt.PointerButton != 0 || _controller is not { } controller)
        {
            return;
        }

        var bounds = controller.Bounds;
        var isVisible = isVertical ? _showVTrack : _showHTrack;
        var maxScroll = isVertical ? bounds.MaxScrollY : bounds.MaxScrollX;
        var thumbNode = isVertical ? _thumbVNode : _thumbHNode;
        if (!isVisible || maxScroll <= ScrollOverflowEpsilon || thumbNode.IsNone || !arena.IsAlive(thumbNode))
        {
            return;
        }

        if (_dragAxis != DragAxis.None)
        {
            EndThumbDrag(arena, releaseCapture: true);
        }

        controller.StopAnimation();
        _dragAxis = isVertical ? DragAxis.Vertical : DragAxis.Horizontal;
        _dragCaptureNode = thumbNode;
        _dragPointerId = evt.PointerId;
        _dragStartPointerCoord = isVertical ? evt.PointerY : evt.PointerX;
        _dragStartScrollOffset = isVertical ? controller.ScrollOffsetY : controller.ScrollOffsetX;

        SetThumbDraggingVisual(arena, thumbNode, isDragging: true);
        arena.SetPointerCapture(thumbNode, evt.PointerId);

        evt.PreventDefault();
        evt.StopPropagation();
    }

    private void HandleTrackPointerDown(NodeArena arena, bool isVertical, RoutedEvent evt)
    {
        if (evt.PointerButton != 0 || _controller is not { } controller)
        {
            return;
        }

        var thumbNode = isVertical ? _thumbVNode : _thumbHNode;
        if (evt.Target == thumbNode)
        {
            // Thumb already handled the press (guard against bubbling if StopPropagation wasn't honored).
            return;
        }

        var bounds = controller.Bounds;
        var isVisible = isVertical ? _showVTrack : _showHTrack;
        var maxScroll = isVertical ? bounds.MaxScrollY : bounds.MaxScrollX;
        var trackNode = isVertical ? _trackVNode : _trackHNode;
        if (!isVisible || maxScroll <= ScrollOverflowEpsilon || trackNode.IsNone || !arena.IsAlive(trackNode))
        {
            return;
        }

        if (_dragAxis != DragAxis.None)
        {
            EndThumbDrag(arena, releaseCapture: true);
        }

        var trackRect = OverlayPositioner.ComputeNodeViewportRect(arena, trackNode);
        var trackOrigin = isVertical ? trackRect.Y : trackRect.X;
        var trackLen = ResolveTrackLength(arena, trackNode, isVertical, in bounds);
        var viewportSize = isVertical ? bounds.ViewportHeight : bounds.ViewportWidth;
        var contentSize = isVertical ? bounds.ScrollContentHeight : bounds.ScrollContentWidth;
        var currentOffset = isVertical ? bounds.ScrollOffsetY : bounds.ScrollOffsetX;

        var metrics = ScrollViewController.ComputeAxisScrollbarMetrics(
            isScrollable: true,
            viewportSize: viewportSize,
            contentSize: contentSize,
            scrollOffset: currentOffset,
            trackLength: trackLen,
            minThumbLength: MinThumbLengthPx);

        var pointerCoord = isVertical ? evt.PointerY : evt.PointerX;
        var localCoord = pointerCoord - trackOrigin;
        var travel = MathF.Max(0f, metrics.TrackLength - metrics.ThumbLength);

        float targetOffset;
        if (travel > ScrollOverflowEpsilon)
        {
            var desiredThumbStart = Math.Clamp(localCoord - metrics.ThumbLength * 0.5f, 0f, travel);
            targetOffset = Math.Clamp((desiredThumbStart / travel) * maxScroll, 0f, maxScroll);
        }
        else
        {
            targetOffset = localCoord >= metrics.TrackLength * 0.5f ? maxScroll : 0f;
        }

        controller.StopAnimation();
        if (isVertical)
        {
            _ = controller.ScrollTo(controller.ScrollOffsetX, targetOffset, animated: false);
        }
        else
        {
            _ = controller.ScrollTo(targetOffset, controller.ScrollOffsetY, animated: false);
        }

        // Capture pointer on the track so the user can seamlessly continue dragging after clicking the track.
        _dragAxis = isVertical ? DragAxis.Vertical : DragAxis.Horizontal;
        _dragCaptureNode = trackNode;
        _dragPointerId = evt.PointerId;
        _dragStartPointerCoord = pointerCoord;
        _dragStartScrollOffset = isVertical ? controller.ScrollOffsetY : controller.ScrollOffsetX;

        SetThumbDraggingVisual(arena, thumbNode, isDragging: true);
        arena.SetPointerCapture(trackNode, evt.PointerId);

        evt.PreventDefault();
        evt.StopPropagation();
    }

    private void HandleDragPointerMove(NodeArena arena, RoutedEvent evt)
    {
        if (_dragAxis == DragAxis.None || evt.PointerId != _dragPointerId || _controller is not { } controller)
        {
            return;
        }

        var isVertical = _dragAxis == DragAxis.Vertical;
        var bounds = controller.Bounds;
        var isVisible = isVertical ? _showVTrack : _showHTrack;
        var maxScroll = isVertical ? bounds.MaxScrollY : bounds.MaxScrollX;
        if (!isVisible || maxScroll <= ScrollOverflowEpsilon)
        {
            EndThumbDrag(arena, releaseCapture: true);
            return;
        }

        var trackNode = isVertical ? _trackVNode : _trackHNode;
        var trackLen = ResolveTrackLength(arena, trackNode, isVertical, in bounds);
        var viewportSize = isVertical ? bounds.ViewportHeight : bounds.ViewportWidth;
        var contentSize = isVertical ? bounds.ScrollContentHeight : bounds.ScrollContentWidth;
        var currentOffset = isVertical ? bounds.ScrollOffsetY : bounds.ScrollOffsetX;

        var metrics = ScrollViewController.ComputeAxisScrollbarMetrics(
            isScrollable: true,
            viewportSize: viewportSize,
            contentSize: contentSize,
            scrollOffset: currentOffset,
            trackLength: trackLen,
            minThumbLength: MinThumbLengthPx);

        var pointerCoord = isVertical ? evt.PointerY : evt.PointerX;
        var pointerDelta = pointerCoord - _dragStartPointerCoord;
        var travel = MathF.Max(0f, metrics.TrackLength - metrics.ThumbLength);

        float nextOffset;
        if (travel > ScrollOverflowEpsilon)
        {
            var ratio = maxScroll / travel;
            nextOffset = Math.Clamp(_dragStartScrollOffset + pointerDelta * ratio, 0f, maxScroll);
        }
        else if (pointerDelta > 0f)
        {
            nextOffset = maxScroll;
        }
        else if (pointerDelta < 0f)
        {
            nextOffset = 0f;
        }
        else
        {
            nextOffset = _dragStartScrollOffset;
        }

        if (isVertical)
        {
            _ = controller.ScrollTo(controller.ScrollOffsetX, nextOffset, animated: false);
        }
        else
        {
            _ = controller.ScrollTo(nextOffset, controller.ScrollOffsetY, animated: false);
        }

        evt.PreventDefault();
        evt.StopPropagation();
    }

    private void HandleDragPointerUp(NodeArena arena, RoutedEvent evt)
    {
        if (_dragAxis == DragAxis.None || evt.PointerId != _dragPointerId)
        {
            return;
        }

        EndThumbDrag(arena, releaseCapture: true);
        evt.PreventDefault();
        evt.StopPropagation();
    }

    private void HandleDragPointerCancel(NodeArena arena, RoutedEvent evt)
    {
        if (_dragAxis == DragAxis.None || evt.PointerId != _dragPointerId)
        {
            return;
        }

        EndThumbDrag(arena, releaseCapture: true);
        evt.PreventDefault();
        evt.StopPropagation();
    }

    private void HandleDragLostCapture(NodeArena arena, RoutedEvent evt)
    {
        if (_dragAxis == DragAxis.None)
        {
            return;
        }

        if (_dragPointerId < 0 || evt.PointerId == _dragPointerId)
        {
            EndThumbDrag(arena, releaseCapture: false);
        }
    }

    private void EndThumbDrag(NodeArena? arena, bool releaseCapture)
    {
        var axis = _dragAxis;
        var captureNode = _dragCaptureNode;
        var pointerId = _dragPointerId;

        if (axis == DragAxis.None && captureNode.IsNone && pointerId < 0)
        {
            return;
        }

        // Clear state before ReleasePointerCapture so synchronous LostPointerCapture is a clean no-op.
        _dragAxis = DragAxis.None;
        _dragCaptureNode = NodeId.None;
        _dragPointerId = -1;

        if (arena is null)
        {
            return;
        }

        if (axis == DragAxis.Vertical)
        {
            SetThumbDraggingVisual(arena, _thumbVNode, isDragging: false);
        }
        else if (axis == DragAxis.Horizontal)
        {
            SetThumbDraggingVisual(arena, _thumbHNode, isDragging: false);
        }

        if (releaseCapture && pointerId >= 0 && !captureNode.IsNone && arena.IsAlive(captureNode))
        {
            arena.ReleasePointerCapture(captureNode, pointerId);
        }
    }

    private static void SetThumbDraggingVisual(NodeArena arena, NodeId thumbNode, bool isDragging)
    {
        if (thumbNode.IsNone || !arena.IsAlive(thumbNode))
        {
            return;
        }

        arena.ToggleClass(thumbNode, IsDraggingClassAtom, isDragging);
        arena.SetStateFlag(thumbNode, ElementStateFlags.Dragging, isDragging);
        StyleResolver.SetDataAttribute(arena, thumbNode, "data-dragging", isDragging ? "true" : "false");
        StyleResolver.ResolveNode(arena, thumbNode);
    }

    private float ResolveTrackLength(NodeArena arena, NodeId trackNode, bool isVertical, in ScrollBounds bounds)
    {
        if (!trackNode.IsNone && arena.IsAlive(trackNode))
        {
            var box = arena.GetBoxModel(trackNode).BorderBox;
            var measured = isVertical ? box.Height : box.Width;
            if (measured > 1f)
            {
                return measured;
            }
        }

        var cached = isVertical ? _lastTrackVLength : _lastTrackHLength;
        if (cached > 1f)
        {
            return cached;
        }

        var bothVisible = _showVTrack && _showHTrack;
        var endInset = bothVisible ? CornerGutterInsetPx : TrackEdgeInsetPx;
        var vp = isVertical ? bounds.ViewportHeight : bounds.ViewportWidth;
        return MathF.Max(0f, vp - TrackEdgeInsetPx - endInset);
    }

    private void ApplyViewportConstraints(NodeArena arena)
    {
        if (_viewportNode.IsNone || !arena.IsAlive(_viewportNode)) return;
        var (ox, oy) = ResolveOverflowModes(Orientation);
        _controller?.SetOverflow(ox, oy);

        var hasMaxH = float.IsFinite(MaxHeightPx) && MaxHeightPx > 0f;
        var hasMaxW = float.IsFinite(MaxWidthPx) && MaxWidthPx > 0f;

        ref var ext = ref LayoutStyleTable.Edit(arena, _viewportNode);
        ext.OverflowX = ox;
        ext.OverflowY = oy;
        ext.MaxHeight = hasMaxH ? LayoutLength.Px(MaxHeightPx) : LayoutLength.Auto;
        ext.MaxWidth = hasMaxW ? LayoutLength.Px(MaxWidthPx) : LayoutLength.Auto;

        if (!_rootNode.IsNone && arena.IsAlive(_rootNode))
        {
            if (hasMaxH || _appliedRootMaxH || hasMaxW || _appliedRootMaxW)
            {
                ref var rootExt = ref LayoutStyleTable.Edit(arena, _rootNode);
                if (hasMaxH)
                {
                    rootExt.MaxHeight = LayoutLength.Px(MaxHeightPx);
                    _appliedRootMaxH = true;
                }
                else if (_appliedRootMaxH)
                {
                    rootExt.MaxHeight = LayoutLength.Auto;
                    _appliedRootMaxH = false;
                }

                if (hasMaxW)
                {
                    rootExt.MaxWidth = LayoutLength.Px(MaxWidthPx);
                    _appliedRootMaxW = true;
                }
                else if (_appliedRootMaxW)
                {
                    rootExt.MaxWidth = LayoutLength.Auto;
                    _appliedRootMaxW = false;
                }
            }
        }

        arena.MarkDirty(_viewportNode, DirtyFlags.Layout);
        if (_controller is { } ctrl)
        {
            UpdateScrollbars(arena, ctrl, forceSync: true);
        }
    }

    private void UpdateScrollbars(NodeArena arena, ScrollViewController controller, bool forceSync)
    {
        var bounds = controller.Bounds;
        var allowAny = ShowScrollbar && ScrollbarVisibility != ArcScrollbarVisibility.Never;
        var allowV = allowAny && Orientation != ArcScrollOrientation.Horizontal;
        var allowH = allowAny && Orientation != ArcScrollOrientation.Vertical;

        var hasOverflowV = bounds.ViewportHeight > 0f && bounds.MaxScrollY > ScrollOverflowEpsilon;
        var hasOverflowH = bounds.ViewportWidth > 0f && bounds.MaxScrollX > ScrollOverflowEpsilon;

        var showV = allowV && (ScrollbarVisibility == ArcScrollbarVisibility.Always || hasOverflowV);
        var showH = allowH && (ScrollbarVisibility == ArcScrollbarVisibility.Always || hasOverflowH);

        // Cancel an active drag immediately if that axis is hidden or no longer overflows.
        if (_dragAxis == DragAxis.Vertical && (!showV || !hasOverflowV))
        {
            EndThumbDrag(arena, releaseCapture: true);
        }
        else if (_dragAxis == DragAxis.Horizontal && (!showH || !hasOverflowH))
        {
            EndThumbDrag(arena, releaseCapture: true);
        }

        var bothVisible = showV && showH;
        var trackVBottomInset = bothVisible ? CornerGutterInsetPx : TrackEdgeInsetPx;
        var trackHRightInset = bothVisible ? CornerGutterInsetPx : TrackEdgeInsetPx;

        var viewportH = bounds.ViewportHeight > 0f
            ? bounds.ViewportHeight
            : (float.IsFinite(MaxHeightPx) && MaxHeightPx > 0f ? MaxHeightPx : 0f);
        var viewportW = bounds.ViewportWidth > 0f
            ? bounds.ViewportWidth
            : (float.IsFinite(MaxWidthPx) && MaxWidthPx > 0f ? MaxWidthPx : 0f);

        var trackVLength = MathF.Max(0f, viewportH - TrackEdgeInsetPx - trackVBottomInset);
        var trackHLength = MathF.Max(0f, viewportW - TrackEdgeInsetPx - trackHRightInset);
        _lastTrackVLength = trackVLength;
        _lastTrackHLength = trackHLength;

        var metrics = controller.ComputeScrollbarMetrics(trackHLength, trackVLength, MinThumbLengthPx);

        ApplyAxisScrollbar(
            arena,
            isVertical: true,
            trackNode: _trackVNode,
            thumbNode: _thumbVNode,
            showTrack: showV,
            isInteractive: showV && hasOverflowV,
            endInsetPx: trackVBottomInset,
            trackLength: trackVLength,
            axisMetrics: metrics.Vertical,
            forceSync: forceSync,
            prevShow: ref _showVTrack,
            prevInteractive: ref _interactiveVTrack,
            prevEndInset: ref _appliedVBottomInset,
            prevThumbLength: ref _thumbVHeight,
            prevThumbOffset: ref _thumbVOffset,
            hasAppliedThumbStyle: ref _hasAppliedThumbVStyle,
            thumbInlineStyle: _thumbVInlineStyle);

        ApplyAxisScrollbar(
            arena,
            isVertical: false,
            trackNode: _trackHNode,
            thumbNode: _thumbHNode,
            showTrack: showH,
            isInteractive: showH && hasOverflowH,
            endInsetPx: trackHRightInset,
            trackLength: trackHLength,
            axisMetrics: metrics.Horizontal,
            forceSync: forceSync,
            prevShow: ref _showHTrack,
            prevInteractive: ref _interactiveHTrack,
            prevEndInset: ref _appliedHRightInset,
            prevThumbLength: ref _thumbHWidth,
            prevThumbOffset: ref _thumbHOffset,
            hasAppliedThumbStyle: ref _hasAppliedThumbHStyle,
            thumbInlineStyle: _thumbHInlineStyle);
    }

    private static void ApplyAxisScrollbar(
        NodeArena arena,
        bool isVertical,
        NodeId trackNode,
        NodeId thumbNode,
        bool showTrack,
        bool isInteractive,
        float endInsetPx,
        float trackLength,
        in ScrollbarAxisMetrics axisMetrics,
        bool forceSync,
        ref bool prevShow,
        ref bool prevInteractive,
        ref float prevEndInset,
        ref float prevThumbLength,
        ref float prevThumbOffset,
        ref bool hasAppliedThumbStyle,
        StyleDeclaration thumbInlineStyle)
    {
        var showChanged = forceSync || prevShow != showTrack;
        var insetChanged = forceSync || MathF.Abs(prevEndInset - endInsetPx) > ScrollOverflowEpsilon;
        var interactiveChanged = forceSync || prevInteractive != isInteractive;

        prevShow = showTrack;
        prevInteractive = isInteractive;
        prevEndInset = endInsetPx;

        if (!trackNode.IsNone && arena.IsAlive(trackNode) && (showChanged || (showTrack && insetChanged)))
        {
            ref var trackExt = ref LayoutStyleTable.Edit(arena, trackNode);
            trackExt.Display = showTrack ? LayoutDisplayMode.Flex : LayoutDisplayMode.None;
            if (isVertical)
            {
                trackExt.InsetBottom = LayoutLength.Px(endInsetPx);
            }
            else
            {
                trackExt.InsetRight = LayoutLength.Px(endInsetPx);
            }
        }

        if (interactiveChanged || showChanged)
        {
            var ignoreHitTest = !isInteractive;
            SetIgnoreHitTest(arena, trackNode, ignoreHitTest);
            SetIgnoreHitTest(arena, thumbNode, ignoreHitTest);
        }

        if (!showTrack)
        {
            prevThumbLength = 0f;
            prevThumbOffset = 0f;
            return;
        }

        float nextThumbLength;
        float nextThumbOffset;
        if (axisMetrics.IsVisible)
        {
            nextThumbLength = axisMetrics.ThumbLength;
            nextThumbOffset = axisMetrics.ThumbOffset;
        }
        else
        {
            // Explicit Always visibility without overflow: render full-track thumb at offset 0.
            nextThumbLength = trackLength > 0f ? trackLength : MinThumbLengthPx;
            nextThumbOffset = 0f;
        }

        var lengthChanged = !hasAppliedThumbStyle || MathF.Abs(nextThumbLength - prevThumbLength) > ScrollOverflowEpsilon;
        var offsetChanged = !hasAppliedThumbStyle || MathF.Abs(nextThumbOffset - prevThumbOffset) > ScrollOverflowEpsilon;

        prevThumbLength = nextThumbLength;
        prevThumbOffset = nextThumbOffset;

        if (!thumbNode.IsNone && arena.IsAlive(thumbNode) && (forceSync || lengthChanged || offsetChanged))
        {
            if (isVertical)
            {
                thumbInlineStyle.Height = nextThumbLength;
                thumbInlineStyle.TranslateY = nextThumbOffset;
            }
            else
            {
                thumbInlineStyle.Width = nextThumbLength;
                thumbInlineStyle.TranslateX = nextThumbOffset;
            }

            StyleResolver.SetInlineStyle(arena, thumbNode, thumbInlineStyle);
            hasAppliedThumbStyle = true;
        }
    }

    private static void SetIgnoreHitTest(NodeArena arena, NodeId node, bool ignore)
    {
        if (node.IsNone || !arena.IsAlive(node))
        {
            return;
        }

        var flags = arena.GetBoundaries(node);
        var next = ignore
            ? (flags | NodeBoundaryFlags.IgnoreHitTest)
            : (flags & ~NodeBoundaryFlags.IgnoreHitTest);
        if (next != flags)
        {
            arena.SetBoundaries(node, next);
        }
    }

    private static (OverflowMode X, OverflowMode Y) ResolveOverflowModes(ArcScrollOrientation orientation)
        => orientation switch
        {
            ArcScrollOrientation.Horizontal => (OverflowMode.Scroll, OverflowMode.Hidden),
            ArcScrollOrientation.Both => (OverflowMode.Scroll, OverflowMode.Scroll),
            _ => (OverflowMode.Hidden, OverflowMode.Scroll)
        };
}
