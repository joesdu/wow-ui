using WowUI.Core;
using WowUI.Platform.Abstractions;

namespace WowUI.Platform.Mobile;

/// <summary>High-level gesture classification tracked by <see cref="TouchInputRouter"/>.</summary>
public enum TouchGestureState : byte
{
    Idle = 0,
    PendingTap = 1,
    Panning = 2,
    Pinching = 3
}

/// <summary>
/// Translates single- and multi-touch <see cref="TouchPoint"/> streams from Android (<c>MotionEvent</c>)
/// and iOS (<c>UITouch</c>) into WowUI <see cref="NodeArena"/> pointer/click/scroll routed events,
/// <see cref="MouseWheelEvent"/> / <see cref="TouchScrollImpulse"/> pan velocity impulses,
/// and two-finger <see cref="PinchGestureDelta"/> zoom gestures.
/// Uses preallocated pointer slots and a reusable <see cref="RoutedEvent"/> to stay zero-allocation on hot paths.
/// </summary>
public sealed class TouchInputRouter
{
    private const int MaxPointers = 16;

    private struct ActiveTouchSlot
    {
        public bool Occupied;
        public int PointerId;
        public float StartX;
        public float StartY;
        public float LastX;
        public float LastY;
        public float VelocityX;
        public float VelocityY;
        public double StartTimeMs;
        public double LastTimeMs;
        public NodeId DownTarget;
        public bool ExceededTapSlop;
    }

    private readonly NodeArena _arena;
    private readonly NodeId _root;
    private readonly TimeProvider _timeProvider;
    private readonly Func<float, float, NodeId>? _hitTester;
    private readonly ActiveTouchSlot[] _slots = new ActiveTouchSlot[MaxPointers];
    private readonly RoutedEvent _reusableEvent = new(EventKind.PointerDown, NodeId.None);

    private int _activeCount;
    private float _initialPinchDistance;
    private float _lastPinchDistance;
    private NodeId _lastTapTarget = NodeId.None;
    private double _lastTapTimeMs = double.NegativeInfinity;
    private float _lastTapX;
    private float _lastTapY;

    public TouchInputRouter(
        NodeArena arena,
        NodeId root,
        TimeProvider? timeProvider = null,
        Func<float, float, NodeId>? hitTester = null)
    {
        ArgumentNullException.ThrowIfNull(arena);
        _arena = arena;
        _root = root;
        _timeProvider = timeProvider ?? TimeProvider.System;
        _hitTester = hitTester;
    }

    /// <summary>Movement threshold (in logical pixels) before a touch transitions from tap to pan drag.</summary>
    public float TouchSlopLogicalPx { get; set; } = 8f;

    /// <summary>Maximum elapsed time (ms) between consecutive taps to emit <see cref="EventKind.DoubleClick"/>.</summary>
    public double DoubleTapMaxIntervalMs { get; set; } = 300.0;

    /// <summary>Maximum distance (logical px) between consecutive taps to emit <see cref="EventKind.DoubleClick"/>.</summary>
    public float DoubleTapMaxDistancePx { get; set; } = 24f;

    /// <summary>Minimum release speed (logical px/s) to emit a fling <see cref="TouchScrollImpulse"/>.</summary>
    public float MinFlingVelocityPxPerSec { get; set; } = 120f;

    /// <summary>Current number of live touch contacts being tracked.</summary>
    public int ActiveTouchCount => _activeCount;

    /// <summary>Current recognized gesture state.</summary>
    public TouchGestureState GestureState { get; private set; } = TouchGestureState.Idle;

    /// <summary>Total number of touch cancellations (individual or bulk via <see cref="CancelAllActiveTouches"/>).</summary>
    public int CancelledTouchCount { get; private set; }

    /// <summary>Raised whenever pan movement generates a normalized <see cref="MouseWheelEvent"/> scroll delta.</summary>
    public event Action<MouseWheelEvent>? ScrollWheelGenerated;

    /// <summary>Raised whenever pan movement or release fling generates a <see cref="TouchScrollImpulse"/>.</summary>
    public event Action<TouchScrollImpulse>? ScrollImpulseGenerated;

    /// <summary>Raised whenever two-finger pinch distance changes.</summary>
    public event Action<PinchGestureDelta>? PinchZoomChanged;

    /// <summary>Raised whenever an active touch or gesture is cancelled (e.g. OS cancel or <c>SurfaceDestroyed</c>).</summary>
    public event Action? GestureCancelled;

    /// <summary>Processes a batch of touch samples sharing the same frame timestamp.</summary>
    public void ProcessTouches(ReadOnlySpan<TouchPoint> touches, double? timestampMs = null)
    {
        var nowMs = timestampMs ?? GetNowMs();
        for (var i = 0; i < touches.Length; i++)
        {
            ProcessTouch(touches[i], nowMs);
        }
    }

    /// <summary>Processes a single <see cref="TouchPoint"/> sample.</summary>
    public void ProcessTouch(in TouchPoint touch, double? timestampMs = null)
    {
        var nowMs = timestampMs ?? GetNowMs();
        switch (touch.Phase)
        {
            case TouchPhase.Began:
                HandleBegan(in touch, nowMs);
                break;

            case TouchPhase.Moved:
                HandleMoved(in touch, nowMs);
                break;

            case TouchPhase.Stationary:
                HandleStationary(in touch, nowMs);
                break;

            case TouchPhase.Ended:
                HandleEnded(in touch, nowMs);
                break;

            case TouchPhase.Cancelled:
                HandleCancelled(in touch);
                break;
        }
    }

    /// <summary>
    /// Cancels all active touch contacts and resets gesture state. Invoked automatically on <c>SurfaceDestroyed</c>
    /// or app backgrounding so no stuck <see cref="ElementStateFlags.Active"/> flags or dangling gestures survive.
    /// </summary>
    public void CancelAllActiveTouches()
    {
        var hadAny = _activeCount > 0 || GestureState != TouchGestureState.Idle;
        for (var i = 0; i < _slots.Length; i++)
        {
            if (!_slots[i].Occupied)
            {
                continue;
            }

            var slot = _slots[i];
            _slots[i] = default;
            _activeCount = Math.Max(0, _activeCount - 1);
            CancelledTouchCount++;
            EmitPointerCancel(in slot, slot.LastX, slot.LastY);
        }

        _activeCount = 0;
        _initialPinchDistance = 0f;
        _lastPinchDistance = 0f;
        GestureState = TouchGestureState.Idle;

        if (hadAny)
        {
            GestureCancelled?.Invoke();
        }
    }

    private void HandleBegan(in TouchPoint touch, double nowMs)
    {
        var slotIdx = FindSlot(touch.PointerId);
        if (slotIdx < 0)
        {
            slotIdx = AllocateSlot();
            if (slotIdx < 0)
            {
                return;
            }
            _activeCount++;
        }

        var hit = HitTestOrRoot(touch.LogicalX, touch.LogicalY);
        _slots[slotIdx] = new ActiveTouchSlot
        {
            Occupied = true,
            PointerId = touch.PointerId,
            StartX = touch.LogicalX,
            StartY = touch.LogicalY,
            LastX = touch.LogicalX,
            LastY = touch.LogicalY,
            VelocityX = 0f,
            VelocityY = 0f,
            StartTimeMs = nowMs,
            LastTimeMs = nowMs,
            DownTarget = hit,
            ExceededTapSlop = false
        };

        if (!hit.IsNone && _arena.IsAlive(hit))
        {
            _arena.SetStateFlag(hit, ElementStateFlags.Active, true);
            DispatchPointerEvent(EventKind.PointerDown, hit, touch.PointerId, touch.LogicalX, touch.LogicalY, clickCount: 1);
        }

        if (_activeCount == 1)
        {
            GestureState = TouchGestureState.PendingTap;
            _initialPinchDistance = 0f;
            _lastPinchDistance = 0f;
        }
        else if (_activeCount == 2)
        {
            BeginPinchGesture();
        }
    }

    private void HandleMoved(in TouchPoint touch, double nowMs)
    {
        var slotIdx = FindSlot(touch.PointerId);
        if (slotIdx < 0)
        {
            // Defensive recovery if a Moved sample arrives without a prior Began.
            HandleBegan(touch with { Phase = TouchPhase.Began }, nowMs);
            return;
        }

        ref var slot = ref _slots[slotIdx];
        var dx = touch.LogicalX - slot.LastX;
        var dy = touch.LogicalY - slot.LastY;
        var dtSec = Math.Max(0.001, (nowMs - slot.LastTimeMs) / 1000.0);

        slot.VelocityX = (float)(dx / dtSec);
        slot.VelocityY = (float)(dy / dtSec);
        slot.LastX = touch.LogicalX;
        slot.LastY = touch.LogicalY;
        slot.LastTimeMs = nowMs;

        var totalDist = float.Hypot(touch.LogicalX - slot.StartX, touch.LogicalY - slot.StartY);
        if (!slot.ExceededTapSlop && totalDist >= TouchSlopLogicalPx)
        {
            slot.ExceededTapSlop = true;
            if (!slot.DownTarget.IsNone && _arena.IsAlive(slot.DownTarget))
            {
                _arena.SetStateFlag(slot.DownTarget, ElementStateFlags.Active, false);
            }
        }

        var capturedNode = _arena.GetPointerCapture(touch.PointerId);
        var hasPointerCapture = !capturedNode.IsNone && _arena.IsAlive(capturedNode);
        var target = ResolveTarget(touch.PointerId, touch.LogicalX, touch.LogicalY, slot.DownTarget);
        var suppressHoverMoveDuringPan = GestureState == TouchGestureState.Panning && !hasPointerCapture;
        if (!suppressHoverMoveDuringPan && !target.IsNone && _arena.IsAlive(target))
        {
            DispatchPointerEvent(EventKind.PointerMove, target, touch.PointerId, touch.LogicalX, touch.LogicalY);
        }

        if (_activeCount >= 2)
        {
            UpdatePinchGesture();
            return;
        }

        if (slot.ExceededTapSlop && (MathF.Abs(dx) > 0.0001f || MathF.Abs(dy) > 0.0001f))
        {
            GestureState = TouchGestureState.Panning;
            EmitPanScroll(target, touch.PointerId, touch.LogicalX, touch.LogicalY, dx, dy, slot.VelocityX, slot.VelocityY);
        }
    }

    private void HandleStationary(in TouchPoint touch, double nowMs)
    {
        var slotIdx = FindSlot(touch.PointerId);
        if (slotIdx >= 0)
        {
            _slots[slotIdx].LastTimeMs = nowMs;
        }
    }

    private void HandleEnded(in TouchPoint touch, double nowMs)
    {
        var slotIdx = FindSlot(touch.PointerId);
        if (slotIdx < 0)
        {
            return;
        }

        var slot = _slots[slotIdx];
        _slots[slotIdx] = default;
        _activeCount = Math.Max(0, _activeCount - 1);

        if (!slot.DownTarget.IsNone && _arena.IsAlive(slot.DownTarget))
        {
            _arena.SetStateFlag(slot.DownTarget, ElementStateFlags.Active, false);
        }

        var upHit = HitTestOrRoot(touch.LogicalX, touch.LogicalY);
        var upTarget = ResolveTarget(touch.PointerId, touch.LogicalX, touch.LogicalY, slot.DownTarget);
        if (!upTarget.IsNone && _arena.IsAlive(upTarget))
        {
            DispatchPointerEvent(EventKind.PointerUp, upTarget, touch.PointerId, touch.LogicalX, touch.LogicalY);
        }

        var wasPinching = GestureState == TouchGestureState.Pinching;
        var wasPanning = GestureState == TouchGestureState.Panning;

        if (!slot.ExceededTapSlop && !wasPinching && !wasPanning)
        {
            var clickTarget = !upHit.IsNone && _arena.IsAlive(upHit) ? upHit : slot.DownTarget;
            if (!clickTarget.IsNone && _arena.IsAlive(clickTarget))
            {
                var isDoubleTap = clickTarget == _lastTapTarget
                    && (nowMs - _lastTapTimeMs) <= DoubleTapMaxIntervalMs
                    && float.Hypot(touch.LogicalX - _lastTapX, touch.LogicalY - _lastTapY) <= DoubleTapMaxDistancePx;

                DispatchPointerEvent(EventKind.Click, clickTarget, touch.PointerId, touch.LogicalX, touch.LogicalY, clickCount: isDoubleTap ? 2 : 1);

                if (isDoubleTap)
                {
                    DispatchPointerEvent(EventKind.DoubleClick, clickTarget, touch.PointerId, touch.LogicalX, touch.LogicalY, clickCount: 2);
                    _lastTapTarget = NodeId.None;
                    _lastTapTimeMs = double.NegativeInfinity;
                }
                else
                {
                    _lastTapTarget = clickTarget;
                    _lastTapTimeMs = nowMs;
                    _lastTapX = touch.LogicalX;
                    _lastTapY = touch.LogicalY;
                }
            }
        }
        else if (wasPanning && _activeCount == 0)
        {
            var speed = float.Hypot(slot.VelocityX, slot.VelocityY);
            if (speed >= MinFlingVelocityPxPerSec)
            {
                ScrollImpulseGenerated?.Invoke(new TouchScrollImpulse(
                    touch.LogicalX,
                    touch.LogicalY,
                    DeltaX: 0f,
                    DeltaY: 0f,
                    VelocityX: slot.VelocityX,
                    VelocityY: slot.VelocityY,
                    IsFling: true));
            }
        }

        // Release any active pointer capture for this pointer ID on normal TouchPhase.Ended (W3C Pointer Events)
        // so subsequent touches reusing pointer ID 0 are never misrouted to a previously captured control.
        var captured = _arena.GetPointerCapture(touch.PointerId);
        if (!captured.IsNone && _arena.IsAlive(captured))
        {
            _ = _arena.ReleasePointerCapture(captured, touch.PointerId);
        }

        if (_activeCount == 0)
        {
            GestureState = TouchGestureState.Idle;
            _initialPinchDistance = 0f;
            _lastPinchDistance = 0f;
        }
        else if (_activeCount == 1 && wasPinching)
        {
            GestureState = TouchGestureState.Panning;
            _initialPinchDistance = 0f;
            _lastPinchDistance = 0f;
        }
    }

    private void HandleCancelled(in TouchPoint touch)
    {
        var slotIdx = FindSlot(touch.PointerId);
        if (slotIdx < 0)
        {
            return;
        }

        var slot = _slots[slotIdx];
        _slots[slotIdx] = default;
        _activeCount = Math.Max(0, _activeCount - 1);
        CancelledTouchCount++;

        EmitPointerCancel(in slot, touch.LogicalX, touch.LogicalY);

        if (_activeCount < 2 && GestureState == TouchGestureState.Pinching)
        {
            _initialPinchDistance = 0f;
            _lastPinchDistance = 0f;
        }

        if (_activeCount == 0)
        {
            GestureState = TouchGestureState.Idle;
        }

        GestureCancelled?.Invoke();
    }

    private void BeginPinchGesture()
    {
        if (!TryGetFirstTwoSlots(out var firstIdx, out var secondIdx))
        {
            return;
        }

        GestureState = TouchGestureState.Pinching;
        _slots[firstIdx].ExceededTapSlop = true;
        _slots[secondIdx].ExceededTapSlop = true;

        ClearActiveFlag(_slots[firstIdx].DownTarget);
        ClearActiveFlag(_slots[secondIdx].DownTarget);

        var dist = float.Hypot(
            _slots[secondIdx].LastX - _slots[firstIdx].LastX,
            _slots[secondIdx].LastY - _slots[firstIdx].LastY);
        _initialPinchDistance = MathF.Max(1f, dist);
        _lastPinchDistance = _initialPinchDistance;
    }

    private void UpdatePinchGesture()
    {
        if (!TryGetFirstTwoSlots(out var firstIdx, out var secondIdx))
        {
            return;
        }

        if (GestureState != TouchGestureState.Pinching)
        {
            BeginPinchGesture();
            return;
        }

        var x0 = _slots[firstIdx].LastX;
        var y0 = _slots[firstIdx].LastY;
        var x1 = _slots[secondIdx].LastX;
        var y1 = _slots[secondIdx].LastY;
        var dist = float.Hypot(x1 - x0, y1 - y0);
        if (dist <= 0.5f || _initialPinchDistance <= 0.5f || _lastPinchDistance <= 0.5f)
        {
            return;
        }

        if (MathF.Abs(dist - _lastPinchDistance) <= 0.01f)
        {
            return;
        }

        var scaleDelta = dist / _lastPinchDistance;
        var cumulativeScale = dist / _initialPinchDistance;
        _lastPinchDistance = dist;

        var centerX = (x0 + x1) * 0.5f;
        var centerY = (y0 + y1) * 0.5f;
        PinchZoomChanged?.Invoke(new PinchGestureDelta(centerX, centerY, scaleDelta, cumulativeScale, dist));
    }

    private void EmitPanScroll(
        NodeId target,
        int pointerId,
        float logicalX,
        float logicalY,
        float dx,
        float dy,
        float velocityX,
        float velocityY)
    {
        var isHorizontal = MathF.Abs(dx) > MathF.Abs(dy);
        var primaryDelta = isHorizontal ? dx : dy;
        var rawDelta = (short)Math.Clamp((int)MathF.Round(primaryDelta * 3f), short.MinValue, short.MaxValue);

        ScrollWheelGenerated?.Invoke(new MouseWheelEvent(
            LogicalX: logicalX,
            LogicalY: logicalY,
            DeltaX: dx,
            DeltaY: dy,
            RawDelta: rawDelta,
            IsHorizontal: isHorizontal));

        ScrollImpulseGenerated?.Invoke(new TouchScrollImpulse(
            LogicalX: logicalX,
            LogicalY: logicalY,
            DeltaX: dx,
            DeltaY: dy,
            VelocityX: velocityX,
            VelocityY: velocityY,
            IsFling: false));

        if (!target.IsNone && _arena.IsAlive(target))
        {
            _reusableEvent.Reset(EventKind.Scroll, target, bubbles: true, cancelable: true);
            _reusableEvent.PointerId = pointerId;
            _reusableEvent.PointerX = logicalX;
            _reusableEvent.PointerY = logicalY;
            _reusableEvent.DeltaX = dx;
            _reusableEvent.DeltaY = dy;
            _ = _arena.DispatchEvent(_reusableEvent);
        }
    }

    private void EmitPointerCancel(in ActiveTouchSlot slot, float x, float y)
    {
        ClearActiveFlag(slot.DownTarget);

        var captured = _arena.GetPointerCapture(slot.PointerId);
        var target = !captured.IsNone && _arena.IsAlive(captured)
            ? captured
            : (!slot.DownTarget.IsNone && _arena.IsAlive(slot.DownTarget) ? slot.DownTarget : _root);

        if (!target.IsNone && _arena.IsAlive(target))
        {
            DispatchPointerEvent(EventKind.PointerCancel, target, slot.PointerId, x, y);
        }

        if (!captured.IsNone && _arena.IsAlive(captured))
        {
            _ = _arena.ReleasePointerCapture(captured, slot.PointerId);
        }
    }

    private void DispatchPointerEvent(EventKind kind, NodeId target, int pointerId, float x, float y, int clickCount = 0)
    {
        _reusableEvent.Reset(kind, target, bubbles: true, cancelable: kind != EventKind.PointerCancel);
        _reusableEvent.PointerId = pointerId;
        _reusableEvent.PointerX = x;
        _reusableEvent.PointerY = y;
        _reusableEvent.ClickCount = clickCount;
        _ = _arena.DispatchEvent(_reusableEvent);
    }

    private NodeId ResolveTarget(int pointerId, float x, float y, NodeId fallback)
    {
        var hit = HitTestOrRoot(x, y);
        var resolved = _arena.ResolvePointerTarget(hit, pointerId);
        if (!resolved.IsNone && _arena.IsAlive(resolved))
        {
            return resolved;
        }

        return !fallback.IsNone && _arena.IsAlive(fallback) ? fallback : NodeId.None;
    }

    private NodeId HitTestOrRoot(float x, float y)
    {
        if (!_arena.IsAlive(_root))
        {
            return NodeId.None;
        }

        return _hitTester is not null ? _hitTester(x, y) : _arena.HitTest(_root, x, y);
    }

    private void ClearActiveFlag(NodeId node)
    {
        if (!node.IsNone && _arena.IsAlive(node))
        {
            _arena.SetStateFlag(node, ElementStateFlags.Active, false);
        }
    }

    private int FindSlot(int pointerId)
    {
        for (var i = 0; i < _slots.Length; i++)
        {
            if (_slots[i].Occupied && _slots[i].PointerId == pointerId)
            {
                return i;
            }
        }

        return -1;
    }

    private int AllocateSlot()
    {
        for (var i = 0; i < _slots.Length; i++)
        {
            if (!_slots[i].Occupied)
            {
                return i;
            }
        }

        return -1;
    }

    private bool TryGetFirstTwoSlots(out int first, out int second)
    {
        first = -1;
        second = -1;
        for (var i = 0; i < _slots.Length; i++)
        {
            if (!_slots[i].Occupied)
            {
                continue;
            }

            if (first < 0)
            {
                first = i;
            }
            else
            {
                second = i;
                return true;
            }
        }

        return false;
    }

    private double GetNowMs()
        => (double)_timeProvider.GetTimestamp() * 1000.0 / _timeProvider.TimestampFrequency;
}
