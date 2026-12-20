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

/// <summary>
/// Smooth scroll container (<c>ArcScrollArea.wowui</c> + <c>ArcScrollArea.wowui.cs</c>)
/// backed by <see cref="ScrollViewController"/> with configurable scroll axes, max viewport bounds,
/// programmatic scroll offsets, and visual scrollbar indicators.
/// </summary>
public partial class ArcScrollArea
{
    private readonly ArcScopedState<float> _thumbVHeight = new(36f);
    private readonly ArcScopedState<float> _thumbVOffset = new(0f);
    private readonly ArcScopedState<float> _thumbHWidth = new(36f);
    private readonly ArcScopedState<float> _thumbHOffset = new(0f);

    private NodeId _viewportNode = NodeId.None;
    private NodeId _contentNode = NodeId.None;
    private NodeId _trackVNode = NodeId.None;
    private NodeId _thumbVNode = NodeId.None;
    private NodeId _trackHNode = NodeId.None;
    private NodeId _thumbHNode = NodeId.None;
    private ScrollViewController? _controller;
    private float _lastSyncedOffsetX;
    private float _lastSyncedOffsetY;

    /// <summary>Underlying <see cref="ScrollViewController"/> driving inertial scroll physics.</summary>
    public ScrollViewController? Controller => _controller;

    /// <summary>Inner scroll viewport node.</summary>
    public NodeId ViewportNode => _viewportNode;

    /// <summary>Scrollable content host node.</summary>
    public NodeId ContentNode => _contentNode;

    /// <summary>Current clamped horizontal scroll offset.</summary>
    public float CurrentScrollX => _controller?.ScrollOffsetX ?? 0f;

    /// <summary>Current clamped vertical scroll offset.</summary>
    public float CurrentScrollY => _controller?.ScrollOffsetY ?? 0f;

    internal float VerticalThumbHeightPx => _thumbVHeight.Value;
    internal float VerticalThumbOffsetPx => _thumbVOffset.Value;
    internal float HorizontalThumbWidthPx => _thumbHWidth.Value;
    internal float HorizontalThumbOffsetPx => _thumbHOffset.Value;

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
        _thumbVHeight.Attach(ref disposables);
        _thumbVOffset.Attach(ref disposables);
        _thumbHWidth.Attach(ref disposables);
        _thumbHOffset.Attach(ref disposables);
    }

    partial void OnBuilt(ref ComponentMountContext ctx, NodeId rootNode, ref DisposableBag disposables)
    {
        var arena = ctx.Arena;
        var scheduler = ReactiveScheduler.Current;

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
                UpdateScrollbarThumbs(controller);
                OnScroll?.Invoke(x, y);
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
            disposables.Add(new ActionDisposable(() =>
            {
                if (arena.IsAlive(viewportNode))
                {
                    arena.RemoveEventListener(viewportNode, EventKind.Scroll, HandleWheelScroll);
                }
                controller.Scrolled -= HandleScrolled;
                _controller = null;
                controller.Dispose();
            }));

            // Sync Orientation, MaxHeightPx, MaxWidthPx
            disposables.Add(new ReactiveEffect(() =>
            {
                _ = Orientation;
                _ = MaxHeightPx;
                _ = MaxWidthPx;
                _ = ShowScrollbar;
                ApplyViewportConstraints(arena);
                MarkDecorativeTracksNonHitTestable(arena);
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
            UpdateScrollbarThumbs(controller);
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
        MarkDecorativeTracksNonHitTestable(arena);
    }

    private void ApplyViewportConstraints(NodeArena arena)
    {
        if (_viewportNode.IsNone || !arena.IsAlive(_viewportNode)) return;
        var (ox, oy) = ResolveOverflowModes(Orientation);
        _controller?.SetOverflow(ox, oy);

        ref var ext = ref LayoutStyleTable.Edit(arena, _viewportNode);
        ext.OverflowX = ox;
        ext.OverflowY = oy;
        ext.MaxHeight = float.IsFinite(MaxHeightPx) && MaxHeightPx > 0f
            ? LayoutLength.Px(MaxHeightPx)
            : LayoutLength.Auto;
        ext.MaxWidth = float.IsFinite(MaxWidthPx) && MaxWidthPx > 0f
            ? LayoutLength.Px(MaxWidthPx)
            : LayoutLength.Auto;
        arena.MarkDirty(_viewportNode, DirtyFlags.Layout);
        if (_controller is { } ctrl)
        {
            UpdateScrollbarThumbs(ctrl);
        }
    }

    private void MarkDecorativeTracksNonHitTestable(NodeArena arena)
    {
        MarkIgnoreHitTest(arena, _trackVNode);
        MarkIgnoreHitTest(arena, _thumbVNode);
        MarkIgnoreHitTest(arena, _trackHNode);
        MarkIgnoreHitTest(arena, _thumbHNode);
    }

    private static void MarkIgnoreHitTest(NodeArena arena, NodeId node)
    {
        if (!node.IsNone && arena.IsAlive(node))
        {
            arena.SetBoundaries(node, arena.GetBoundaries(node) | NodeBoundaryFlags.IgnoreHitTest);
        }
    }

    private void UpdateScrollbarThumbs(ScrollViewController controller)
    {
        var bounds = controller.Bounds;
        var trackV = MathF.Max(24f, bounds.ViewportHeight > 0f ? bounds.ViewportHeight - 4f : (MaxHeightPx > 0f ? MaxHeightPx - 4f : 120f));
        var contentH = MathF.Max(bounds.ViewportHeight, bounds.ScrollContentHeight);
        if (bounds.MaxScrollY > 0f && contentH > 0f)
        {
            var ratioV = Math.Clamp(bounds.ViewportHeight / contentH, 0.1f, 1f);
            var thumbH = MathF.Max(24f, trackV * ratioV);
            var travel = MathF.Max(0f, trackV - thumbH);
            _thumbVHeight.Value = thumbH;
            _thumbVOffset.Value = travel * Math.Clamp(bounds.ScrollOffsetY / bounds.MaxScrollY, 0f, 1f);
        }
        else
        {
            _thumbVHeight.Value = MathF.Min(48f, trackV);
            _thumbVOffset.Value = 0f;
        }

        var trackH = MathF.Max(24f, bounds.ViewportWidth > 0f ? bounds.ViewportWidth - 12f : (MaxWidthPx > 0f ? MaxWidthPx - 12f : 120f));
        var contentW = MathF.Max(bounds.ViewportWidth, bounds.ScrollContentWidth);
        if (bounds.MaxScrollX > 0f && contentW > 0f)
        {
            var ratioH = Math.Clamp(bounds.ViewportWidth / contentW, 0.1f, 1f);
            var thumbW = MathF.Max(24f, trackH * ratioH);
            var travelH = MathF.Max(0f, trackH - thumbW);
            _thumbHWidth.Value = thumbW;
            _thumbHOffset.Value = travelH * Math.Clamp(bounds.ScrollOffsetX / bounds.MaxScrollX, 0f, 1f);
        }
        else
        {
            _thumbHWidth.Value = MathF.Min(48f, trackH);
            _thumbHOffset.Value = 0f;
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
