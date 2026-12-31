using System.Runtime.CompilerServices;
using WowUI.Core;
using WowUI.Layout;

namespace WowUI.Controls;

/// <summary>
/// Platform-configurable inertial scrolling physics preset for <see cref="ScrollViewController"/>.
/// </summary>
public enum ScrollPhysicsProfile : byte
{
    /// <summary>Desktop smooth scrolling: snappy exponential wheel/fling deceleration strictly clamped to bounds.</summary>
    DesktopSmooth = 0,

    /// <summary>iOS-style scrolling: low-friction momentum with rubber-band overscroll and critically-damped spring bounce-back.</summary>
    IosRubberBand = 1,

    /// <summary>Android-style scrolling: long-coast viscous friction decay strictly clamped at viewport boundaries.</summary>
    AndroidClamped = 2
}

/// <summary>
/// Alignment mode used by <see cref="ScrollViewController.ScrollIntoView(LayoutRect, ScrollAlignment, float, bool)"/>
/// and <see cref="VirtualListHost{TItem, TKey}.ScrollToIndex(int, ScrollAlignment, bool)"/>.
/// </summary>
public enum ScrollAlignment : byte
{
    /// <summary>Minimal scroll required so the target enters the viewport (no-op if already fully visible).</summary>
    Nearest = 0,

    /// <summary>Aligns the target's start edge (top/left) with the viewport start edge.</summary>
    Start = 1,

    /// <summary>Centers the target inside the viewport.</summary>
    Center = 2,

    /// <summary>Aligns the target's end edge (bottom/right) with the viewport end edge.</summary>
    End = 3
}

/// <summary>
/// Tuning parameters governing inertial scroll decay, fling clamping, and rubber-band bounce physics.
/// </summary>
public readonly record struct ScrollPhysicsOptions(
    ScrollPhysicsProfile Profile,
    float FrictionDecayRate,
    float WheelMultiplier,
    bool AllowsOverscroll,
    float RubberBandCoefficient,
    float BounceSpringOmega,
    float StopVelocityThreshold,
    float OverscrollStopEpsilon,
    float MinFlingVelocity,
    float MaxFlingVelocity,
    float SmoothScrollOmega)
{
    /// <summary>Default desktop smooth scrolling preset (exponential deceleration, no overscroll).</summary>
    public static ScrollPhysicsOptions DesktopSmooth => new(
        Profile: ScrollPhysicsProfile.DesktopSmooth,
        FrictionDecayRate: 10.0f,
        WheelMultiplier: 1.0f,
        AllowsOverscroll: false,
        RubberBandCoefficient: 0.55f,
        BounceSpringOmega: 14.0f,
        StopVelocityThreshold: 1.0f,
        OverscrollStopEpsilon: 0.25f,
        MinFlingVelocity: 40.0f,
        MaxFlingVelocity: 6000.0f,
        SmoothScrollOmega: 16.0f);

    /// <summary>Default iOS rubber-band preset (low-friction coasting + elastic overscroll spring bounce-back).</summary>
    public static ScrollPhysicsOptions IosRubberBand => new(
        Profile: ScrollPhysicsProfile.IosRubberBand,
        FrictionDecayRate: 2.5f,
        WheelMultiplier: 1.0f,
        AllowsOverscroll: true,
        RubberBandCoefficient: 0.55f,
        BounceSpringOmega: 14.0f,
        StopVelocityThreshold: 1.0f,
        OverscrollStopEpsilon: 0.25f,
        MinFlingVelocity: 35.0f,
        MaxFlingVelocity: 6000.0f,
        SmoothScrollOmega: 16.0f);

    /// <summary>Default Android clamped friction preset (longer friction coasting, hard stop at edges).</summary>
    public static ScrollPhysicsOptions AndroidClamped => new(
        Profile: ScrollPhysicsProfile.AndroidClamped,
        FrictionDecayRate: 3.2f,
        WheelMultiplier: 1.0f,
        AllowsOverscroll: false,
        RubberBandCoefficient: 0.55f,
        BounceSpringOmega: 14.0f,
        StopVelocityThreshold: 2.0f,
        OverscrollStopEpsilon: 0.25f,
        MinFlingVelocity: 50.0f,
        MaxFlingVelocity: 6000.0f,
        SmoothScrollOmega: 16.0f);

    /// <summary>Returns the canonical <see cref="ScrollPhysicsOptions"/> preset for <paramref name="profile"/>.</summary>
    public static ScrollPhysicsOptions ForProfile(ScrollPhysicsProfile profile) => profile switch
    {
        ScrollPhysicsProfile.IosRubberBand => IosRubberBand,
        ScrollPhysicsProfile.AndroidClamped => AndroidClamped,
        _ => DesktopSmooth
    };
}

/// <summary>
/// Computed scrollbar track and thumb geometry along a single axis.
/// </summary>
public readonly record struct ScrollbarAxisMetrics(
    bool IsVisible,
    float TrackLength,
    float ThumbOffset,
    float ThumbLength,
    float DragToScrollRatio,
    float NormalizedPosition);

/// <summary>
/// Computed horizontal and vertical scrollbar track/thumb geometry for a scroll container.
/// </summary>
public readonly record struct ScrollbarMetrics(
    ScrollbarAxisMetrics Horizontal,
    ScrollbarAxisMetrics Vertical);

/// <summary>
/// Stateful inertial scrolling controller wired directly to <see cref="LayoutStyleTable"/> overflow and scroll offsets.
/// Supports desktop smooth wheel deceleration, iOS rubber-band overscroll bounce, Android clamped friction decay,
/// pointer drag/fling gesture tracking, controllable-clock stepping (<see cref="Advance"/>), scrollbar thumb geometry,
/// and <see cref="ScrollIntoView(LayoutRect, ScrollAlignment, float, bool)"/>.
/// </summary>
public sealed class ScrollViewController : IDisposable
{
    private const float OffsetEpsilon = 0.0001f;
    private const double MaxStepDeltaMs = 10_000.0;
    private const double VelocityWindowMs = 100.0;
    private const int SampleBufferCapacity = 8;
    private static readonly ConditionalWeakTable<NodeArena, Dictionary<NodeId, ScrollViewController>> ControllersByNode = [];

    /// <summary>Returns the active <see cref="ScrollViewController"/> attached directly to <paramref name="scrollNode"/>, if any.</summary>
    public static ScrollViewController? TryGetForNode(NodeArena arena, NodeId scrollNode)
    {
        ArgumentNullException.ThrowIfNull(arena);
        if (scrollNode.IsNone || !arena.IsAlive(scrollNode))
        {
            return null;
        }
        return ControllersByNode.TryGetValue(arena, out var map) && map.TryGetValue(scrollNode, out var ctrl)
            ? ctrl
            : null;
    }

    /// <summary>Walks up the ancestor chain of <paramref name="node"/> and returns the nearest enclosing <see cref="ScrollViewController"/>, if any.</summary>
    public static ScrollViewController? FindNearestForNode(NodeArena arena, NodeId node)
    {
        ArgumentNullException.ThrowIfNull(arena);
        if (node.IsNone || !arena.IsAlive(node) || !ControllersByNode.TryGetValue(arena, out var map) || map.Count == 0)
        {
            return null;
        }

        var cur = arena.GetTopology(node).Parent;
        while (!cur.IsNone && arena.IsAlive(cur))
        {
            if (map.TryGetValue(cur, out var ctrl))
            {
                return ctrl;
            }
            cur = arena.GetTopology(cur).Parent;
        }
        return null;
    }

    /// <summary>Walks up the ancestor chain of <paramref name="node"/> and returns the nearest vertically scrollable ancestor node, or <see cref="NodeId.None"/>.</summary>
    public static NodeId FindNearestScrollableNode(NodeArena arena, NodeId node)
    {
        ArgumentNullException.ThrowIfNull(arena);
        if (node.IsNone || !arena.IsAlive(node))
        {
            return NodeId.None;
        }

        ControllersByNode.TryGetValue(arena, out var map);
        var cur = arena.GetTopology(node).Parent;
        while (!cur.IsNone && arena.IsAlive(cur))
        {
            if (map is not null && map.ContainsKey(cur))
            {
                return cur;
            }
            var ext = LayoutStyleTable.GetStyle(arena, cur);
            if (ext.OverflowY == OverflowMode.Scroll)
            {
                return cur;
            }
            cur = arena.GetTopology(cur).Parent;
        }
        return NodeId.None;
    }

    private readonly NodeId _overscrollVisualNode;
    private readonly Action<RoutedEvent>? _wheelListener;
    private readonly ScrollBoundsChangedCallback _boundsListener;

    private ScrollPhysicsOptions _physics;
    private float _velocityX;
    private float _velocityY;
    private float _overscrollX;
    private float _overscrollY;
    private float _rawDragOverscrollX;
    private float _rawDragOverscrollY;

    private bool _hasTargetX;
    private bool _hasTargetY;
    private bool _deferBoundsClampY;
    private float _targetX;
    private float _targetY;
    private float _lastPointerX;
    private float _lastPointerY;
    private double _lastDragTimestampMs;
    private VelocitySampleBuffer _velocitySamples;
    private int _sampleCount;
    private int _sampleHead;
    private bool _disposed;

    /// <summary>
    /// Creates a new <see cref="ScrollViewController"/> attached to <paramref name="scrollNode"/> and configures its
    /// CSS overflow modes on <see cref="LayoutStyleTable"/>.
    /// </summary>
    public ScrollViewController(
        NodeArena arena,
        NodeId scrollNode,
        ScrollPhysicsProfile profile = ScrollPhysicsProfile.DesktopSmooth,
        OverflowMode overflowX = OverflowMode.Hidden,
        OverflowMode overflowY = OverflowMode.Scroll,
        bool attachWheelListener = true,
        NodeId overscrollVisualNode = default)
        : this(arena, scrollNode, ScrollPhysicsOptions.ForProfile(profile), overflowX, overflowY, attachWheelListener, overscrollVisualNode)
    {
    }

    /// <summary>
    /// Creates a new <see cref="ScrollViewController"/> with explicit <see cref="ScrollPhysicsOptions"/>.
    /// </summary>
    public ScrollViewController(
        NodeArena arena,
        NodeId scrollNode,
        in ScrollPhysicsOptions physics,
        OverflowMode overflowX = OverflowMode.Hidden,
        OverflowMode overflowY = OverflowMode.Scroll,
        bool attachWheelListener = true,
        NodeId overscrollVisualNode = default)
    {
        ArgumentNullException.ThrowIfNull(arena);
        _ = arena.GetDirty(scrollNode);

        Arena = arena;
        ScrollNode = scrollNode;
        _overscrollVisualNode = overscrollVisualNode;
        _physics = physics;

        var existingExt = LayoutStyleTable.GetStyle(arena, scrollNode);
        if (existingExt.OverflowX != overflowX || existingExt.OverflowY != overflowY)
        {
            LayoutStyleTable.Edit(arena, scrollNode).SetOverflow(overflowX, overflowY);
        }

        if (attachWheelListener)
        {
            _wheelListener = OnRoutedScrollEvent;
            arena.AddEventListener(scrollNode, EventKind.Scroll, _wheelListener);
        }

        _boundsListener = OnScrollBoundsChanged;
        LayoutStyleTable.AddScrollBoundsListener(arena, scrollNode, _boundsListener);
        ControllersByNode.GetValue(arena, static _ => [])[scrollNode] = this;
    }

    /// <summary>Arena owning <see cref="ScrollNode"/>.</summary>
    public NodeArena Arena { get; }

    /// <summary>Scroll container node whose overflow and scroll offsets are controlled.</summary>
    public NodeId ScrollNode { get; }

    /// <summary>Active physics tuning parameters.</summary>
    public ScrollPhysicsOptions Physics
    {
        get => _physics;
        set
        {
            _physics = value;
            if (!_physics.AllowsOverscroll && (_overscrollX != 0f || _overscrollY != 0f))
            {
                _overscrollX = 0f;
                _overscrollY = 0f;
                ApplyOverscrollVisualOffset();
            }
        }
    }

    /// <summary>Active platform physics profile preset.</summary>
    public ScrollPhysicsProfile Profile
    {
        get => _physics.Profile;
        set => Physics = ScrollPhysicsOptions.ForProfile(value);
    }

    /// <summary>Current clamped horizontal scroll offset stored in <see cref="LayoutStyleTable"/>.</summary>
    public float ScrollOffsetX => Arena.IsAlive(ScrollNode) ? LayoutStyleTable.GetScrollState(Arena, ScrollNode).ScrollOffsetX : 0f;

    /// <summary>Current clamped vertical scroll offset stored in <see cref="LayoutStyleTable"/>.</summary>
    public float ScrollOffsetY => Arena.IsAlive(ScrollNode) ? LayoutStyleTable.GetScrollState(Arena, ScrollNode).ScrollOffsetY : 0f;

    /// <summary>Current horizontal rubber-band overscroll excursion (negative past left, positive past right; 0 when clamped).</summary>
    public float OverscrollX => _overscrollX;

    /// <summary>Current vertical rubber-band overscroll excursion (negative past top, positive past bottom; 0 when clamped).</summary>
    public float OverscrollY => _overscrollY;

    /// <summary>Combined horizontal offset (<see cref="ScrollOffsetX"/> + <see cref="OverscrollX"/>).</summary>
    public float VisualOffsetX => ScrollOffsetX + _overscrollX;

    /// <summary>Combined vertical offset (<see cref="ScrollOffsetY"/> + <see cref="OverscrollY"/>).</summary>
    public float VisualOffsetY => ScrollOffsetY + _overscrollY;

    /// <summary>Current horizontal scroll velocity in logical pixels per second.</summary>
    public float VelocityX => _velocityX;

    /// <summary>Current vertical scroll velocity in logical pixels per second.</summary>
    public float VelocityY => _velocityY;

    /// <summary>True while a pointer drag gesture is in progress.</summary>
    public bool IsDragging { get; private set; }

    /// <summary>True when inertial velocity, overscroll spring bounce-back, or animated <see cref="ScrollTo"/> is still active.</summary>
    public bool IsAnimating => !IsDragging && (
        _velocityX != 0f
        || _velocityY != 0f
        || _overscrollX != 0f
        || _overscrollY != 0f
        || _hasTargetX
        || _hasTargetY);

    /// <summary>Returns the current layout-computed <see cref="ScrollBounds"/> snapshot for <see cref="ScrollNode"/>.</summary>
    public ScrollBounds Bounds => Arena.IsAlive(ScrollNode) ? LayoutStyleTable.GetScrollBounds(Arena, ScrollNode) : default;

    /// <summary>Raised whenever the clamped scroll offset or overscroll changes, reporting <c>(scrollOffsetX, scrollOffsetY)</c>.</summary>
    public event Action<float, float>? Scrolled;

    /// <summary>
    /// Raised whenever layout updates <see cref="ScrollNode"/>'s viewport dimensions, scrollable content extent,
    /// max scroll bounds, or clamps the active scroll offset.
    /// </summary>
    public event Action<ScrollBounds>? BoundsChanged;

    /// <summary>Updates the CSS overflow modes on <see cref="ScrollNode"/>.</summary>
    public void SetOverflow(OverflowMode overflowX, OverflowMode overflowY)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        LayoutStyleTable.Edit(Arena, ScrollNode).SetOverflow(overflowX, overflowY);
        if (overflowX != OverflowMode.Scroll)
        {
            _velocityX = 0f;
            _overscrollX = 0f;
            _hasTargetX = false;
        }
        if (overflowY != OverflowMode.Scroll)
        {
            _velocityY = 0f;
            _overscrollY = 0f;
            _hasTargetY = false;
        }
        ApplyOverscrollVisualOffset();
    }

    /// <summary>
    /// Enqueues an inertial scroll impulse from mouse wheel or trackpad deltas (in logical pixels;
    /// positive values scroll right/down). Call <see cref="Advance"/> on subsequent frames to integrate motion.
    /// </summary>
    /// <returns><see langword="true"/> if an impulse was accepted on at least one scrollable axis.</returns>
    public bool HandleWheel(float deltaX, float deltaY)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (!Arena.IsAlive(ScrollNode))
        {
            return false;
        }

        var dx = float.IsFinite(deltaX) ? deltaX * _physics.WheelMultiplier : 0f;
        var dy = float.IsFinite(deltaY) ? deltaY * _physics.WheelMultiplier : 0f;
        if (dx == 0f && dy == 0f)
        {
            return false;
        }

        var ext = LayoutStyleTable.GetStyle(Arena, ScrollNode);
        var state = LayoutStyleTable.GetScrollState(Arena, ScrollNode);
        var decay = MathF.Max(0.1f, _physics.FrictionDecayRate);
        var accepted = false;

        if (dx != 0f && ext.IsScrollableX)
        {
            var canMoveX = _physics.AllowsOverscroll
                || !state.HasComputedBounds
                || (dx > 0f && state.ScrollOffsetX < state.MaxScrollX - OffsetEpsilon)
                || (dx < 0f && state.ScrollOffsetX > OffsetEpsilon);

            if (canMoveX)
            {
                _hasTargetX = false;
                _velocityX += dx * decay;
                accepted = true;
            }
        }

        if (dy != 0f && ext.IsScrollableY)
        {
            var canMoveY = _physics.AllowsOverscroll
                || !state.HasComputedBounds
                || (dy > 0f && state.ScrollOffsetY < state.MaxScrollY - OffsetEpsilon)
                || (dy < 0f && state.ScrollOffsetY > OffsetEpsilon);

            if (canMoveY)
            {
                _hasTargetY = false;
                _deferBoundsClampY = false;
                _velocityY += dy * decay;
                accepted = true;
            }
        }

        return accepted;
    }

    /// <summary>
    /// Begins a pointer/touch drag gesture at logical coordinates (<paramref name="pointerX"/>, <paramref name="pointerY"/>).
    /// Halts any in-flight inertial animation and resets fling velocity tracking.
    /// </summary>
    public void BeginDrag(float pointerX, float pointerY, double timestampMs = 0.0)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (!Arena.IsAlive(ScrollNode))
        {
            return;
        }

        IsDragging = true;
        _velocityX = 0f;
        _velocityY = 0f;
        _hasTargetX = false;
        _hasTargetY = false;
        _deferBoundsClampY = false;

        _lastPointerX = float.IsFinite(pointerX) ? pointerX : 0f;
        _lastPointerY = float.IsFinite(pointerY) ? pointerY : 0f;
        _lastDragTimestampMs = double.IsFinite(timestampMs) ? timestampMs : 0.0;
        _sampleCount = 0;
        _sampleHead = 0;

        var state = LayoutStyleTable.GetScrollState(Arena, ScrollNode);
        _rawDragOverscrollX = InvertRubberBand(_overscrollX, state.ViewportWidth, _physics.RubberBandCoefficient);
        _rawDragOverscrollY = InvertRubberBand(_overscrollY, state.ViewportHeight, _physics.RubberBandCoefficient);
    }

    /// <summary>
    /// Updates an active drag gesture with the new logical pointer coordinates.
    /// Dragging the pointer upward/leftward scrolls content downward/rightward (natural scroll direction).
    /// </summary>
    /// <returns><see langword="true"/> if scroll offset or overscroll changed.</returns>
    public bool UpdateDrag(float pointerX, float pointerY, double timestampMs = 0.0)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (!IsDragging || !Arena.IsAlive(ScrollNode))
        {
            return false;
        }

        var px = float.IsFinite(pointerX) ? pointerX : _lastPointerX;
        var py = float.IsFinite(pointerY) ? pointerY : _lastPointerY;
        var ts = double.IsFinite(timestampMs) ? timestampMs : _lastDragTimestampMs;

        // Natural drag direction: moving pointer up (py < lastPy) increases scrollOffsetY.
        var scrollDx = _lastPointerX - px;
        var scrollDy = _lastPointerY - py;
        _lastPointerX = px;
        _lastPointerY = py;

        var dtMs = ts - _lastDragTimestampMs;
        if (dtMs < 0.0)
        {
            dtMs = 0.0;
        }
        _lastDragTimestampMs = ts;

        RecordVelocitySample(ts, dtMs, scrollDx, scrollDy);

        var ext = LayoutStyleTable.GetStyle(Arena, ScrollNode);
        var state = LayoutStyleTable.GetScrollState(Arena, ScrollNode);

        var nextX = state.ScrollOffsetX;
        var nextY = state.ScrollOffsetY;
        var prevOverscrollX = _overscrollX;
        var prevOverscrollY = _overscrollY;

        if (ext.IsScrollableX && scrollDx != 0f)
        {
            ApplyDragAxis(
                scrollDx,
                state.HasComputedBounds,
                state.MaxScrollX,
                state.ViewportWidth,
                ref nextX,
                ref _overscrollX,
                ref _rawDragOverscrollX);
        }

        if (ext.IsScrollableY && scrollDy != 0f)
        {
            ApplyDragAxis(
                scrollDy,
                state.HasComputedBounds,
                state.MaxScrollY,
                state.ViewportHeight,
                ref nextY,
                ref _overscrollY,
                ref _rawDragOverscrollY);
        }

        var offsetChanged = LayoutStyleTable.SetScrollOffset(Arena, ScrollNode, nextX, nextY);
        var overscrollChanged = MathF.Abs(_overscrollX - prevOverscrollX) > OffsetEpsilon
            || MathF.Abs(_overscrollY - prevOverscrollY) > OffsetEpsilon;

        if (overscrollChanged)
        {
            ApplyOverscrollVisualOffset();
            Arena.MarkDirty(ScrollNode, DirtyFlags.Paint);
        }

        if (offsetChanged || overscrollChanged)
        {
            var finalState = LayoutStyleTable.GetScrollState(Arena, ScrollNode);
            Scrolled?.Invoke(finalState.ScrollOffsetX, finalState.ScrollOffsetY);
            return true;
        }

        return false;
    }

    /// <summary>
    /// Ends an active drag gesture, launching inertial fling momentum computed from recent drag velocity samples
    /// (and/or initiating spring bounce-back when overscrolled under <see cref="ScrollPhysicsProfile.IosRubberBand"/>).
    /// </summary>
    /// <returns><see langword="true"/> if inertial momentum or bounce-back animation is active.</returns>
    public bool EndDrag(double timestampMs = 0.0)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (!IsDragging)
        {
            return IsAnimating;
        }

        var ts = double.IsFinite(timestampMs) && timestampMs >= _lastDragTimestampMs
            ? timestampMs
            : _lastDragTimestampMs;

        ComputeFlingVelocity(ts, out var vx, out var vy);
        return EndDragWithVelocity(vx, vy);
    }

    /// <summary>
    /// Ends an active drag gesture with an explicit initial scroll velocity in logical pixels per second
    /// (positive scrolls right/down). Useful for deterministic fling tests and custom gesture recognizers.
    /// </summary>
    /// <returns><see langword="true"/> if inertial momentum or bounce-back animation is active.</returns>
    public bool EndDragWithVelocity(float velocityX, float velocityY)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        IsDragging = false;
        _sampleCount = 0;
        _sampleHead = 0;

        if (!Arena.IsAlive(ScrollNode))
        {
            _velocityX = 0f;
            _velocityY = 0f;
            _overscrollX = 0f;
            _overscrollY = 0f;
            return false;
        }

        var ext = LayoutStyleTable.GetStyle(Arena, ScrollNode);
        var state = LayoutStyleTable.GetScrollState(Arena, ScrollNode);
        var vx = ext.IsScrollableX && float.IsFinite(velocityX) ? velocityX : 0f;
        var vy = ext.IsScrollableY && float.IsFinite(velocityY) ? velocityY : 0f;

        if (MathF.Abs(vx) < _physics.MinFlingVelocity)
        {
            vx = 0f;
        }
        else
        {
            vx = Math.Clamp(vx, -_physics.MaxFlingVelocity, _physics.MaxFlingVelocity);
        }

        if (MathF.Abs(vy) < _physics.MinFlingVelocity)
        {
            vy = 0f;
        }
        else
        {
            vy = Math.Clamp(vy, -_physics.MaxFlingVelocity, _physics.MaxFlingVelocity);
        }

        if (!_physics.AllowsOverscroll && state.HasComputedBounds)
        {
            if (state.MaxScrollX <= OffsetEpsilon
                || (vx < 0f && state.ScrollOffsetX <= OffsetEpsilon)
                || (vx > 0f && state.ScrollOffsetX >= state.MaxScrollX - OffsetEpsilon))
            {
                vx = 0f;
            }

            if (state.MaxScrollY <= OffsetEpsilon
                || (vy < 0f && state.ScrollOffsetY <= OffsetEpsilon)
                || (vy > 0f && state.ScrollOffsetY >= state.MaxScrollY - OffsetEpsilon))
            {
                vy = 0f;
            }
        }

        // When released while already overscrolled, damp outward velocity so spring bounce-back feels natural.
        if (_overscrollX != 0f && MathF.Sign(vx) == MathF.Sign(_overscrollX))
        {
            vx *= 0.25f;
        }
        if (_overscrollY != 0f && MathF.Sign(vy) == MathF.Sign(_overscrollY))
        {
            vy *= 0.25f;
        }

        _velocityX = vx;
        _velocityY = vy;
        return IsAnimating;
    }

    /// <summary>Cancels an active drag gesture without launching fling velocity (overscroll still bounces back).</summary>
    public void CancelDrag()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        IsDragging = false;
        _sampleCount = 0;
        _sampleHead = 0;
        _velocityX = 0f;
        _velocityY = 0f;
    }

    /// <summary>Immediately stops all active scroll velocity, target animation, and rubber-band overscroll.</summary>
    public void StopAnimation()
    {
        _velocityX = 0f;
        _velocityY = 0f;
        _hasTargetX = false;
        _hasTargetY = false;
        _deferBoundsClampY = false;
        if (_overscrollX != 0f || _overscrollY != 0f)
        {
            _overscrollX = 0f;
            _overscrollY = 0f;
            ApplyOverscrollVisualOffset();
        }
    }

    /// <summary>
    /// Advances inertial momentum, smooth target scrolling, and overscroll spring bounce-back by <paramref name="deltaMs"/>
    /// using exact framerate-independent closed-form physics (zero heap allocations).
    /// </summary>
    /// <returns><see langword="true"/> while animation remains active and needs further frame steps; <see langword="false"/> at rest.</returns>
    public bool Advance(double deltaMs)
    {
        if (_disposed || !Arena.IsAlive(ScrollNode))
        {
            StopAnimation();
            return false;
        }

        if (!double.IsFinite(deltaMs) || deltaMs <= 0.0 || !IsAnimating)
        {
            return IsAnimating;
        }

        // Clamp extremely large finite frame steps (e.g. double.MaxValue) before converting to float
        // so closed-form spring/decay terms cannot overflow to Infinity * 0 = NaN.
        var dt = (float)(Math.Min(deltaMs, MaxStepDeltaMs) * 0.001);
        var ext = LayoutStyleTable.GetStyle(Arena, ScrollNode);
        var state = LayoutStyleTable.GetScrollState(Arena, ScrollNode);

        var nextX = state.ScrollOffsetX;
        var nextY = state.ScrollOffsetY;
        var prevOverscrollX = _overscrollX;
        var prevOverscrollY = _overscrollY;

        var activeX = StepAxis(
            dt,
            ext.IsScrollableX,
            state.HasComputedBounds,
            state.MaxScrollX,
            state.ViewportWidth,
            ref nextX,
            ref _overscrollX,
            ref _velocityX,
            ref _hasTargetX,
            ref _targetX);

        var preserveDeferredY = _deferBoundsClampY && _hasTargetY && state.HasComputedBounds && state.MaxScrollY < _targetY;
        var deferredTargetY = _targetY;

        var activeY = StepAxis(
            dt,
            ext.IsScrollableY,
            state.HasComputedBounds,
            state.MaxScrollY,
            state.ViewportHeight,
            ref nextY,
            ref _overscrollY,
            ref _velocityY,
            ref _hasTargetY,
            ref _targetY);

        if (preserveDeferredY)
        {
            _hasTargetY = true;
            _targetY = deferredTargetY;
            activeY = true;
        }

        var offsetChanged = LayoutStyleTable.SetScrollOffset(Arena, ScrollNode, nextX, nextY);
        var overscrollChanged = MathF.Abs(_overscrollX - prevOverscrollX) > OffsetEpsilon
            || MathF.Abs(_overscrollY - prevOverscrollY) > OffsetEpsilon;

        if (overscrollChanged)
        {
            ApplyOverscrollVisualOffset();
            Arena.MarkDirty(ScrollNode, DirtyFlags.Paint);
        }

        if (offsetChanged || overscrollChanged)
        {
            var updated = LayoutStyleTable.GetScrollState(Arena, ScrollNode);
            Scrolled?.Invoke(updated.ScrollOffsetX, updated.ScrollOffsetY);
        }

        return activeX || activeY;
    }

    /// <summary>
    /// Scrolls directly to (<paramref name="offsetX"/>, <paramref name="offsetY"/>), clamped to valid scroll bounds.
    /// When <paramref name="animated"/> is <see langword="true"/>, smoothly animates via subsequent <see cref="Advance"/> calls.
    /// </summary>
    /// <returns><see langword="true"/> if the offset changed immediately or an animated scroll was started.</returns>
    public bool ScrollTo(float offsetX, float offsetY, bool animated = false)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (!Arena.IsAlive(ScrollNode))
        {
            return false;
        }

        _deferBoundsClampY = false;
        var ext = LayoutStyleTable.GetStyle(Arena, ScrollNode);
        var state = LayoutStyleTable.GetScrollState(Arena, ScrollNode);

        var targetX = ClampTarget(offsetX, ext.IsScrollableX, state.HasComputedBounds, state.MaxScrollX);
        var targetY = ClampTarget(offsetY, ext.IsScrollableY, state.HasComputedBounds, state.MaxScrollY);

        if (!animated)
        {
            _velocityX = 0f;
            _velocityY = 0f;
            _hasTargetX = false;
            _hasTargetY = false;
            var hadOverscroll = _overscrollX != 0f || _overscrollY != 0f;
            _overscrollX = 0f;
            _overscrollY = 0f;
            if (hadOverscroll)
            {
                ApplyOverscrollVisualOffset();
            }

            var changed = LayoutStyleTable.SetScrollOffset(Arena, ScrollNode, targetX, targetY);
            if (changed || hadOverscroll)
            {
                if (hadOverscroll && !changed)
                {
                    Arena.MarkDirty(ScrollNode, DirtyFlags.Paint);
                }
                var updated = LayoutStyleTable.GetScrollState(Arena, ScrollNode);
                Scrolled?.Invoke(updated.ScrollOffsetX, updated.ScrollOffsetY);
                return true;
            }
            return false;
        }

        _overscrollX = 0f;
        _overscrollY = 0f;
        ApplyOverscrollVisualOffset();

        var needX = ext.IsScrollableX && MathF.Abs(targetX - state.ScrollOffsetX) > OffsetEpsilon;
        var needY = ext.IsScrollableY && MathF.Abs(targetY - state.ScrollOffsetY) > OffsetEpsilon;
        _hasTargetX = needX;
        _targetX = targetX;
        if (!needX)
        {
            _velocityX = 0f;
        }

        _hasTargetY = needY;
        _targetY = targetY;
        if (!needY)
        {
            _velocityY = 0f;
        }

        return needX || needY;
    }

    internal bool SchedulePendingAnimatedTargetY(float targetY)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (!Arena.IsAlive(ScrollNode))
        {
            return false;
        }

        var ext = LayoutStyleTable.GetStyle(Arena, ScrollNode);
        if (!ext.IsScrollableY)
        {
            return false;
        }

        var safeTargetY = float.IsFinite(targetY) ? MathF.Max(0f, targetY) : 0f;
        var state = LayoutStyleTable.GetScrollState(Arena, ScrollNode);
        if (MathF.Abs(safeTargetY - state.ScrollOffsetY) <= OffsetEpsilon)
        {
            return false;
        }

        _overscrollY = 0f;
        ApplyOverscrollVisualOffset();
        _hasTargetY = true;
        _targetY = safeTargetY;
        _deferBoundsClampY = true;
        return true;
    }

    /// <summary>
    /// Adjusts the clamped scroll offset immediately by (<paramref name="deltaX"/>, <paramref name="deltaY"/>)
    /// using <see cref="LayoutStyleTable.ScrollBy"/>.
    /// </summary>
    /// <returns><see langword="true"/> if the clamped scroll offset changed.</returns>
    public bool ScrollBy(float deltaX, float deltaY)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (!Arena.IsAlive(ScrollNode))
        {
            return false;
        }

        _velocityX = 0f;
        _velocityY = 0f;
        _hasTargetX = false;
        _hasTargetY = false;
        _deferBoundsClampY = false;
        if (_overscrollX != 0f || _overscrollY != 0f)
        {
            _overscrollX = 0f;
            _overscrollY = 0f;
            ApplyOverscrollVisualOffset();
        }

        var changed = LayoutStyleTable.ScrollBy(Arena, ScrollNode, deltaX, deltaY);
        if (changed)
        {
            var updated = LayoutStyleTable.GetScrollState(Arena, ScrollNode);
            Scrolled?.Invoke(updated.ScrollOffsetX, updated.ScrollOffsetY);
        }
        return changed;
    }

    /// <summary>
    /// Scrolls so that <paramref name="contentRect"/> (expressed in scroll-content coordinates relative to the
    /// container's padding-box origin <c>(0, 0)</c>) becomes visible according to <paramref name="alignment"/>.
    /// </summary>
    /// <returns><see langword="true"/> if scrolling occurred or an animated scroll began.</returns>
    public bool ScrollIntoView(
        LayoutRect contentRect,
        ScrollAlignment alignment = ScrollAlignment.Nearest,
        float margin = 0f,
        bool animated = false)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (!Arena.IsAlive(ScrollNode))
        {
            return false;
        }

        var ext = LayoutStyleTable.GetStyle(Arena, ScrollNode);
        var state = LayoutStyleTable.GetScrollState(Arena, ScrollNode);
        var safeMargin = float.IsFinite(margin) && margin > 0f ? margin : 0f;

        var desiredX = ext.IsScrollableX
            ? ComputeAlignedOffset(contentRect.X, contentRect.Width, state.ScrollOffsetX, state.ViewportWidth, state.HasComputedBounds, state.MaxScrollX, alignment, safeMargin)
            : state.ScrollOffsetX;

        var desiredY = ext.IsScrollableY
            ? ComputeAlignedOffset(contentRect.Y, contentRect.Height, state.ScrollOffsetY, state.ViewportHeight, state.HasComputedBounds, state.MaxScrollY, alignment, safeMargin)
            : state.ScrollOffsetY;

        return ScrollTo(desiredX, desiredY, animated);
    }

    /// <summary>
    /// Scrolls so that <paramref name="descendantNode"/>'s computed layout <see cref="NodeBoxModel.BorderBox"/>
    /// (adjusted for any intermediate nested scroll container offsets and visual translations) becomes visible
    /// inside this scroll container.
    /// </summary>
    public bool ScrollIntoView(
        NodeId descendantNode,
        ScrollAlignment alignment = ScrollAlignment.Nearest,
        float margin = 0f,
        bool animated = false)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (!Arena.IsAlive(ScrollNode) || !Arena.IsAlive(descendantNode) || descendantNode == ScrollNode)
        {
            return false;
        }

        LayoutStyleTable.TryGetTable(Arena, out var extTable);
        if (extTable is not null
            && extTable.TryGetOverflowAndScroll(descendantNode, out _, out _, out _, out _, out var selfPos)
            && selfPos == PositionType.Fixed)
        {
            return false;
        }

        ref var targetBox = ref Arena.GetBoxModel(descendantNode);
        ref var targetVis = ref Arena.GetVisualStyle(descendantNode);
        var x = targetBox.BorderBox.X + (descendantNode == _overscrollVisualNode ? targetVis.TranslateX + _overscrollX : targetVis.TranslateX);
        var y = targetBox.BorderBox.Y + (descendantNode == _overscrollVisualNode ? targetVis.TranslateY + _overscrollY : targetVis.TranslateY);

        var foundContainer = false;
        var parent = Arena.GetTopology(descendantNode).Parent;
        while (!parent.IsNone && Arena.IsAlive(parent))
        {
            if (parent == ScrollNode)
            {
                foundContainer = true;
                break;
            }

            ref var parentVis = ref Arena.GetVisualStyle(parent);
            x += parent == _overscrollVisualNode ? parentVis.TranslateX + _overscrollX : parentVis.TranslateX;
            y += parent == _overscrollVisualNode ? parentVis.TranslateY + _overscrollY : parentVis.TranslateY;

            if (extTable is not null
                && extTable.TryGetOverflowAndScroll(parent, out _, out _, out var ancScrollX, out var ancScrollY, out var ancPos))
            {
                x -= ancScrollX;
                y -= ancScrollY;
                if (ancPos == PositionType.Fixed)
                {
                    return false;
                }
            }

            parent = Arena.GetTopology(parent).Parent;
        }

        if (!foundContainer)
        {
            return false;
        }

        ref var containerBox = ref Arena.GetBoxModel(ScrollNode);
        var padOriginX = containerBox.BorderBox.X + containerBox.Border.Left;
        var padOriginY = containerBox.BorderBox.Y + containerBox.Border.Top;

        var contentRect = new LayoutRect(
            x - padOriginX,
            y - padOriginY,
            targetBox.BorderBox.Width,
            targetBox.BorderBox.Height);

        return ScrollIntoView(contentRect, alignment, margin, animated);
    }

    /// <summary>
    /// Computes horizontal and vertical scrollbar visibility, thumb offset, thumb length, and drag-to-scroll ratio
    /// using the scroll container's computed viewport dimensions as track lengths.
    /// </summary>
    public ScrollbarMetrics ComputeScrollbarMetrics(float minThumbLength = 24f)
    {
        if (!Arena.IsAlive(ScrollNode))
        {
            return default;
        }

        var state = LayoutStyleTable.GetScrollState(Arena, ScrollNode);
        return ComputeScrollbarMetrics(state.ViewportWidth, state.ViewportHeight, minThumbLength);
    }

    /// <summary>
    /// Computes horizontal and vertical scrollbar visibility, thumb offset, thumb length, and drag-to-scroll ratio
    /// for custom track lengths (e.g. inset tracks or corner gutter exclusions).
    /// </summary>
    public ScrollbarMetrics ComputeScrollbarMetrics(
        float horizontalTrackLength,
        float verticalTrackLength,
        float minThumbLength = 24f)
    {
        if (!Arena.IsAlive(ScrollNode))
        {
            return default;
        }

        var ext = LayoutStyleTable.GetStyle(Arena, ScrollNode);
        var state = LayoutStyleTable.GetScrollState(Arena, ScrollNode);

        var horizontal = ComputeAxisScrollbarMetrics(
            ext.IsScrollableX,
            state.ViewportWidth,
            state.ScrollContentWidth,
            state.ScrollOffsetX,
            horizontalTrackLength,
            minThumbLength);

        var vertical = ComputeAxisScrollbarMetrics(
            ext.IsScrollableY,
            state.ViewportHeight,
            state.ScrollContentHeight,
            state.ScrollOffsetY,
            verticalTrackLength,
            minThumbLength);

        return new ScrollbarMetrics(horizontal, vertical);
    }

    /// <summary>
    /// Converts a scrollbar thumb drag delta (in track pixels) into a proportional content scroll using
    /// <see cref="ScrollbarAxisMetrics.DragToScrollRatio"/>.
    /// </summary>
    public bool ScrollByThumbDrag(float thumbDeltaX, float thumbDeltaY, float minThumbLength = 24f)
    {
        var metrics = ComputeScrollbarMetrics(minThumbLength);
        var dx = metrics.Horizontal.IsVisible ? thumbDeltaX * metrics.Horizontal.DragToScrollRatio : 0f;
        var dy = metrics.Vertical.IsVisible ? thumbDeltaY * metrics.Vertical.DragToScrollRatio : 0f;
        return ScrollBy(dx, dy);
    }

    /// <summary>
    /// Computes scrollbar geometry for a single axis without requiring a live <see cref="NodeArena"/> lookup.
    /// </summary>
    public static ScrollbarAxisMetrics ComputeAxisScrollbarMetrics(
        bool isScrollable,
        float viewportSize,
        float contentSize,
        float scrollOffset,
        float trackLength,
        float minThumbLength = 24f)
    {
        var safeTrack = float.IsFinite(trackLength) ? MathF.Max(0f, trackLength) : 0f;
        var safeViewport = float.IsFinite(viewportSize) ? MathF.Max(0f, viewportSize) : 0f;
        var safeContent = float.IsFinite(contentSize) ? MathF.Max(safeViewport, contentSize) : safeViewport;
        var maxScroll = MathF.Max(0f, safeContent - safeViewport);

        if (!isScrollable || safeViewport <= 0f || maxScroll <= OffsetEpsilon || safeTrack <= 0f)
        {
            return new ScrollbarAxisMetrics(
                IsVisible: false,
                TrackLength: safeTrack,
                ThumbOffset: 0f,
                ThumbLength: safeTrack,
                DragToScrollRatio: 0f,
                NormalizedPosition: 0f);
        }

        var safeMinThumb = float.IsFinite(minThumbLength) ? MathF.Max(0f, minThumbLength) : 0f;
        var effectiveMinThumb = MathF.Min(safeMinThumb, safeTrack);
        var proportionalThumb = safeTrack * (safeViewport / safeContent);
        var thumbLength = Math.Clamp(proportionalThumb, effectiveMinThumb, safeTrack);
        var thumbTravel = MathF.Max(0f, safeTrack - thumbLength);
        var clampedScroll = float.IsFinite(scrollOffset) ? Math.Clamp(scrollOffset, 0f, maxScroll) : 0f;
        var normalized = clampedScroll / maxScroll;
        var thumbOffset = normalized * thumbTravel;
        var dragToScrollRatio = thumbTravel > OffsetEpsilon ? maxScroll / thumbTravel : 0f;

        return new ScrollbarAxisMetrics(
            IsVisible: true,
            TrackLength: safeTrack,
            ThumbOffset: thumbOffset,
            ThumbLength: thumbLength,
            DragToScrollRatio: dragToScrollRatio,
            NormalizedPosition: normalized);
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }
        _disposed = true;
        StopAnimation();

        LayoutStyleTable.RemoveScrollBoundsListener(Arena, ScrollNode, _boundsListener);
        if (ControllersByNode.TryGetValue(Arena, out var map) &&
            map.TryGetValue(ScrollNode, out var registered) &&
            ReferenceEquals(registered, this))
        {
            map.Remove(ScrollNode);
        }

        if (_wheelListener is not null && Arena.IsAlive(ScrollNode))
        {
            Arena.RemoveEventListener(ScrollNode, EventKind.Scroll, _wheelListener);
        }
    }

    private void OnScrollBoundsChanged(ScrollBounds bounds, bool scrollOffsetClamped)
    {
        if (_disposed)
        {
            return;
        }

        _deferBoundsClampY = false;
        var overscrollCleared = false;
        if (bounds.MaxScrollX <= OffsetEpsilon)
        {
            _velocityX = 0f;
            _hasTargetX = false;
            _rawDragOverscrollX = 0f;
            if (_overscrollX != 0f)
            {
                _overscrollX = 0f;
                overscrollCleared = true;
            }
        }
        else if (_hasTargetX)
        {
            _targetX = Math.Clamp(_targetX, 0f, bounds.MaxScrollX);
        }

        if (bounds.MaxScrollY <= OffsetEpsilon)
        {
            _velocityY = 0f;
            _hasTargetY = false;
            _rawDragOverscrollY = 0f;
            if (_overscrollY != 0f)
            {
                _overscrollY = 0f;
                overscrollCleared = true;
            }
        }
        else if (_hasTargetY)
        {
            _targetY = Math.Clamp(_targetY, 0f, bounds.MaxScrollY);
        }

        if (overscrollCleared)
        {
            ApplyOverscrollVisualOffset();
        }

        BoundsChanged?.Invoke(bounds);

        if (scrollOffsetClamped)
        {
            Scrolled?.Invoke(bounds.ScrollOffsetX, bounds.ScrollOffsetY);
        }
    }

    private void OnRoutedScrollEvent(RoutedEvent evt)
    {
        if (_disposed || evt.IsDefaultPrevented)
        {
            return;
        }

        if (HandleWheel(evt.DeltaX, evt.DeltaY))
        {
            evt.PreventDefault();
            evt.StopPropagation();
        }
    }

    private void ApplyDragAxis(
        float scrollDelta,
        bool hasBounds,
        float maxScroll,
        float viewportSize,
        ref float clampedOffset,
        ref float overscroll,
        ref float rawOverscroll)
    {
        if (_physics.AllowsOverscroll)
        {
            if (overscroll < 0f)
            {
                rawOverscroll += scrollDelta;
                if (rawOverscroll < 0f)
                {
                    clampedOffset = 0f;
                    overscroll = ApplyRubberBand(rawOverscroll, viewportSize, _physics.RubberBandCoefficient);
                    return;
                }

                // Re-entered valid region from top/left overscroll.
                scrollDelta = rawOverscroll;
                rawOverscroll = 0f;
                overscroll = 0f;
                clampedOffset = 0f;
            }
            else if (overscroll > 0f)
            {
                rawOverscroll += scrollDelta;
                if (rawOverscroll > 0f)
                {
                    clampedOffset = hasBounds ? maxScroll : clampedOffset;
                    overscroll = ApplyRubberBand(rawOverscroll, viewportSize, _physics.RubberBandCoefficient);
                    return;
                }

                // Re-entered valid region from bottom/right overscroll.
                scrollDelta = rawOverscroll;
                rawOverscroll = 0f;
                overscroll = 0f;
                clampedOffset = hasBounds ? maxScroll : clampedOffset;
            }
        }

        var candidate = clampedOffset + scrollDelta;
        var upperBound = hasBounds ? maxScroll : float.PositiveInfinity;

        if (candidate < 0f)
        {
            clampedOffset = 0f;
            if (_physics.AllowsOverscroll)
            {
                rawOverscroll = candidate;
                overscroll = ApplyRubberBand(rawOverscroll, viewportSize, _physics.RubberBandCoefficient);
            }
            else
            {
                rawOverscroll = 0f;
                overscroll = 0f;
            }
        }
        else if (candidate > upperBound)
        {
            clampedOffset = upperBound;
            if (_physics.AllowsOverscroll)
            {
                rawOverscroll = candidate - upperBound;
                overscroll = ApplyRubberBand(rawOverscroll, viewportSize, _physics.RubberBandCoefficient);
            }
            else
            {
                rawOverscroll = 0f;
                overscroll = 0f;
            }
        }
        else
        {
            clampedOffset = candidate;
            rawOverscroll = 0f;
            overscroll = 0f;
        }
    }

    private bool StepAxis(
        float dt,
        bool isScrollable,
        bool hasBounds,
        float maxScroll,
        float viewportSize,
        ref float clampedOffset,
        ref float overscroll,
        ref float velocity,
        ref bool hasTarget,
        ref float targetOffset)
    {
        if (!isScrollable)
        {
            clampedOffset = 0f;
            overscroll = 0f;
            velocity = 0f;
            hasTarget = false;
            return false;
        }

        // Mode 1: Animated ScrollTo target using an unconditionally stable critically-damped spring.
        if (hasTarget)
        {
            var clampedTarget = ClampTarget(targetOffset, isScrollable: true, hasBounds, maxScroll);
            targetOffset = clampedTarget;

            var omega = MathF.Max(1f, _physics.SmoothScrollOmega);
            var x0 = clampedOffset - clampedTarget;
            var exp = MathF.Exp(-omega * dt);
            var b = velocity + (omega * x0);
            var x1 = (x0 + (b * dt)) * exp;
            var v1 = (velocity - (omega * b * dt)) * exp;
            if (!float.IsFinite(x1))
            {
                x1 = 0f;
            }
            if (!float.IsFinite(v1))
            {
                v1 = 0f;
            }

            clampedOffset = ClampTarget(clampedTarget + x1, isScrollable: true, hasBounds, maxScroll);
            velocity = v1;
            overscroll = 0f;

            if (MathF.Abs(clampedOffset - clampedTarget) <= 0.1f && MathF.Abs(velocity) <= _physics.StopVelocityThreshold)
            {
                clampedOffset = clampedTarget;
                velocity = 0f;
                hasTarget = false;
                return false;
            }

            return true;
        }

        // Mode 2: iOS rubber-band overscroll bounce-back (analytical critically-damped spring to 0).
        if (_physics.AllowsOverscroll && overscroll != 0f)
        {
            var omega = MathF.Max(1f, _physics.BounceSpringOmega);
            var x0 = overscroll;
            var v0 = velocity;
            var exp = MathF.Exp(-omega * dt);
            var b = v0 + (omega * x0);
            var x1 = (x0 + (b * dt)) * exp;
            var v1 = (v0 - (omega * b * dt)) * exp;
            if (!float.IsFinite(x1))
            {
                x1 = 0f;
            }
            if (!float.IsFinite(v1))
            {
                v1 = 0f;
            }

            // If inward velocity pushed across 0 back into the scrollport, transition smoothly to free coasting.
            if (x0 < 0f && x1 > 0f)
            {
                overscroll = 0f;
                clampedOffset = ClampTarget(clampedOffset + x1, isScrollable: true, hasBounds, maxScroll);
                velocity = v1;
            }
            else if (x0 > 0f && x1 < 0f)
            {
                overscroll = 0f;
                clampedOffset = ClampTarget(clampedOffset + x1, isScrollable: true, hasBounds, maxScroll);
                velocity = v1;
            }
            else
            {
                overscroll = x1;
                velocity = v1;
            }

            if (MathF.Abs(overscroll) <= _physics.OverscrollStopEpsilon && MathF.Abs(velocity) <= _physics.StopVelocityThreshold)
            {
                overscroll = 0f;
                velocity = 0f;
                return false;
            }

            return overscroll != 0f || velocity != 0f;
        }

        // Mode 3: Free inertial coasting with analytical exponential velocity decay.
        if (velocity != 0f)
        {
            var decayRate = MathF.Max(0.1f, _physics.FrictionDecayRate);
            var exp = MathF.Exp(-decayRate * dt);
            var displacement = velocity * (1f - exp) / decayRate;
            var nextVelocity = velocity * exp;

            if (MathF.Abs(nextVelocity) <= _physics.StopVelocityThreshold)
            {
                // Fold sub-threshold analytical tail into the final step so wheel deltas converge accurately.
                displacement += nextVelocity / decayRate;
                nextVelocity = 0f;
            }

            var candidate = clampedOffset + displacement;
            var upperBound = hasBounds ? maxScroll : float.PositiveInfinity;

            if (candidate < 0f)
            {
                clampedOffset = 0f;
                if (_physics.AllowsOverscroll)
                {
                    overscroll = ApplyRubberBand(candidate, viewportSize, _physics.RubberBandCoefficient);
                    velocity = nextVelocity * 0.5f;
                }
                else
                {
                    overscroll = 0f;
                    velocity = 0f;
                }
            }
            else if (candidate > upperBound)
            {
                clampedOffset = upperBound;
                if (_physics.AllowsOverscroll)
                {
                    overscroll = ApplyRubberBand(candidate - upperBound, viewportSize, _physics.RubberBandCoefficient);
                    velocity = nextVelocity * 0.5f;
                }
                else
                {
                    overscroll = 0f;
                    velocity = 0f;
                }
            }
            else
            {
                clampedOffset = candidate;
                overscroll = 0f;
                velocity = nextVelocity;
            }

            return velocity != 0f || overscroll != 0f;
        }

        return false;
    }

    private void RecordVelocitySample(double timestampMs, double dtMs, float scrollDx, float scrollDy)
    {
        _velocitySamples[_sampleHead] = new VelocitySample(timestampMs, dtMs, scrollDx, scrollDy);
        _sampleHead = (_sampleHead + 1) % SampleBufferCapacity;
        if (_sampleCount < SampleBufferCapacity)
        {
            _sampleCount++;
        }
    }

    private void ComputeFlingVelocity(double releaseTimestampMs, out float velocityX, out float velocityY)
    {
        velocityX = 0f;
        velocityY = 0f;
        if (_sampleCount == 0)
        {
            return;
        }

        var sumDx = 0f;
        var sumDy = 0f;
        var sumDtMs = 0.0;
        var windowStart = releaseTimestampMs - VelocityWindowMs;

        for (var i = 0; i < _sampleCount; i++)
        {
            var idx = (_sampleHead - 1 - i + SampleBufferCapacity) % SampleBufferCapacity;
            var sample = _velocitySamples[idx];
            if (sample.TimestampMs < windowStart)
            {
                break;
            }
            if (sample.DeltaMs > 0.0)
            {
                sumDx += sample.ScrollDx;
                sumDy += sample.ScrollDy;
                sumDtMs += sample.DeltaMs;
            }
        }

        if (sumDtMs > 0.5)
        {
            var scale = (float)(1000.0 / sumDtMs);
            velocityX = sumDx * scale;
            velocityY = sumDy * scale;
        }
    }

    private void ApplyOverscrollVisualOffset()
    {
        if (_overscrollVisualNode.IsNone || !Arena.IsAlive(_overscrollVisualNode))
        {
            return;
        }

        ref var visual = ref Arena.GetVisualStyle(_overscrollVisualNode);
        var tx = -_overscrollX;
        var ty = -_overscrollY;
        if (MathF.Abs(visual.TranslateX - tx) > OffsetEpsilon || MathF.Abs(visual.TranslateY - ty) > OffsetEpsilon)
        {
            visual.TranslateX = tx;
            visual.TranslateY = ty;
            Arena.MarkDirty(_overscrollVisualNode, DirtyFlags.Compositor);
        }
    }

    private static float ClampTarget(float offset, bool isScrollable, bool hasBounds, float maxScroll)
    {
        if (!isScrollable || !float.IsFinite(offset))
        {
            return 0f;
        }

        return hasBounds
            ? Math.Clamp(offset, 0f, maxScroll)
            : MathF.Max(0f, offset);
    }

    private static float ComputeAlignedOffset(
        float targetStart,
        float targetSize,
        float currentScroll,
        float viewportSize,
        bool hasBounds,
        float maxScroll,
        ScrollAlignment alignment,
        float margin)
    {
        var safeSize = MathF.Max(0f, targetSize);
        var paddedStart = targetStart - margin;
        var paddedEnd = targetStart + safeSize + margin;

        float desired;
        switch (alignment)
        {
            case ScrollAlignment.Start:
                desired = paddedStart;
                break;
            case ScrollAlignment.Center:
                desired = targetStart + ((safeSize - viewportSize) * 0.5f);
                break;
            case ScrollAlignment.End:
                desired = paddedEnd - viewportSize;
                break;
            default: // Nearest
                if (paddedStart >= currentScroll && paddedEnd <= currentScroll + viewportSize)
                {
                    desired = currentScroll;
                }
                else if (paddedStart < currentScroll)
                {
                    desired = paddedStart;
                }
                else
                {
                    desired = paddedEnd - viewportSize;
                }
                break;
        }

        return ClampTarget(desired, isScrollable: true, hasBounds, maxScroll);
    }

    private static float ApplyRubberBand(float rawDistance, float viewportExtent, float coefficient)
    {
        if (rawDistance == 0f)
        {
            return 0f;
        }

        var c = MathF.Max(0.05f, coefficient);
        var dim = MathF.Max(viewportExtent, 200f);
        var abs = MathF.Abs(rawDistance);
        var damped = (abs * c * dim) / (dim + (c * abs));
        return MathF.CopySign(damped, rawDistance);
    }

    private static float InvertRubberBand(float displayedOverscroll, float viewportExtent, float coefficient)
    {
        if (displayedOverscroll == 0f)
        {
            return 0f;
        }

        var c = MathF.Max(0.05f, coefficient);
        var dim = MathF.Max(viewportExtent, 200f);
        var abs = MathF.Min(MathF.Abs(displayedOverscroll), dim * 0.95f);
        var raw = (abs * dim) / (c * MathF.Max(1f, dim - abs));
        return MathF.CopySign(raw, displayedOverscroll);
    }

    private readonly record struct VelocitySample(double TimestampMs, double DeltaMs, float ScrollDx, float ScrollDy);

    [InlineArray(SampleBufferCapacity)]
    private struct VelocitySampleBuffer
    {
        private VelocitySample _element0;
    }
}

/// <summary>
/// Declarative <see cref="WowComponent"/> wrapping a scrollable <see cref="ElementTag.ScrollView"/> root,
/// a non-shrinking inner <see cref="ContentNode"/> hosting <see cref="WowComponent.DefaultSlot"/>,
/// and an automatically disposed <see cref="ScrollViewController"/>.
/// </summary>
public sealed class ScrollViewComponent : WowComponent
{

    /// <summary>Horizontal CSS overflow mode (default <see cref="OverflowMode.Hidden"/>).</summary>
    public OverflowMode OverflowX { get; set; } = OverflowMode.Hidden;

    /// <summary>Vertical CSS overflow mode (default <see cref="OverflowMode.Scroll"/>).</summary>
    public OverflowMode OverflowY { get; set; } = OverflowMode.Scroll;

    /// <summary>Platform scrolling physics preset (used when <see cref="PhysicsOptions"/> is null).</summary>
    public ScrollPhysicsProfile PhysicsProfile { get; set; } = ScrollPhysicsProfile.DesktopSmooth;

    /// <summary>Optional custom physics tuning overriding <see cref="PhysicsProfile"/>.</summary>
    public ScrollPhysicsOptions? PhysicsOptions { get; set; }

    /// <summary>When true, arranges <see cref="ContentNode"/> children horizontally (<c>flex-direction: row</c>).</summary>
    public bool IsHorizontalContent { get; set; }

    /// <summary>Optional explicit width in logical pixels (applied when <c>&gt; 0</c>).</summary>
    public float Width { get; set; }

    /// <summary>Optional explicit height in logical pixels (applied when <c>&gt; 0</c>).</summary>
    public float Height { get; set; }

    /// <summary>Debug name assigned to the root <see cref="ElementTag.ScrollView"/> node.</summary>
    public string DebugName { get; set; } = "ScrollView";

    /// <summary>Non-shrinking inner container node into which <see cref="WowComponent.DefaultSlot"/> mounts.</summary>
    public NodeId ContentNode { get; private set; } = NodeId.None;

    /// <summary>Active <see cref="ScrollViewController"/> bound to <see cref="WowComponent.RootNode"/> while mounted.</summary>
    public ScrollViewController? Controller { get; private set; }

    /// <summary>Raised whenever the scroll offset or overscroll changes.</summary>
    public event Action<float, float>? Scrolled;

    /// <inheritdoc />
    protected override NodeId Build(ref ComponentMountContext ctx, ref DisposableBag disposables)
    {
        var root = ctx.CreateElement(ElementTag.ScrollView, DebugName);
        ref var rootSpec = ref ctx.Arena.GetLayoutSpec(root);
        rootSpec.IsFlexRow = false;
        if (Width > 0f)
        {
            rootSpec.HasExplicitWidth = true;
            rootSpec.Width = Width;
        }
        if (Height > 0f)
        {
            rootSpec.HasExplicitHeight = true;
            rootSpec.Height = Height;
        }

        var content = ctx.CreateElement(ElementTag.Div, $"{DebugName}Content");
        ref var contentSpec = ref ctx.Arena.GetLayoutSpec(content);
        contentSpec.IsFlexRow = IsHorizontalContent;
        contentSpec.FlexShrink = 0f;
        ctx.AttachChild(root, content);
        ContentNode = content;

        var childCtx = ctx.ForChildContainer();
        MountSlot(ref childCtx, content, ref disposables);

        var physics = PhysicsOptions ?? ScrollPhysicsOptions.ForProfile(PhysicsProfile);
        var controller = new ScrollViewController(
            ctx.Arena,
            root,
            in physics,
            OverflowX,
            OverflowY,
            attachWheelListener: true,
            overscrollVisualNode: content);

        controller.Scrolled += OnControllerScrolled;
        Controller = controller;

        disposables.Add(new ActionDisposable(() =>
        {
            controller.Scrolled -= OnControllerScrolled;
            controller.Dispose();
            if (ReferenceEquals(Controller, controller))
            {
                Controller = null;
            }
            ContentNode = NodeId.None;
        }));

        return root;
    }

    private void OnControllerScrolled(float x, float y) => Scrolled?.Invoke(x, y);
}
