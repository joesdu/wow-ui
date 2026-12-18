using System.Globalization;
using WowUI.Controls;
using WowUI.Core;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.ArcDesign;

/// <summary>
/// Dual-thumb range slider with a magnified active lens window (<c>ArcLensRange.wowui</c> + <c>ArcLensRange.wowui.cs</c>).
/// Supports dragging either edge handle independently OR dragging the interior lens window to pan the range while preserving its span.
/// </summary>
public partial class ArcLensRange
{
    private readonly ArcScopedState<int> _dragMode = new(-1); // -1 idle, 0 start, 1 end, 2 pan window
    private NodeId _rootNode = NodeId.None;
    private NodeId _trackNode = NodeId.None;
    private int _capturedPointerId = -1;
    private double _panAnchorValue;
    private double _panInitialStart;
    private double _panInitialEnd;

    /// <summary>Track width in logical pixels (default 260px).</summary>
    public float TrackLengthPx { get; set; } = 260f;

    /// <summary>Current drag mode (<c>0</c> = start thumb, <c>1</c> = end thumb, <c>2</c> = panning lens window, <c>-1</c> = idle).</summary>
    public int DragMode => _dragMode.Value;

    private double EffectiveMin => Math.Min(Min, Max);
    private double EffectiveMax => Math.Max(Min, Max);
    private double Span => Math.Max(0.000001, EffectiveMax - EffectiveMin);
    private float RailWidth => MathF.Max(80f, TrackLengthPx);

    /// <summary>Normalized lower range endpoint.</summary>
    public double CurrentStart => Math.Min(SnapAndClamp(Start), SnapAndClamp(End));

    /// <summary>Normalized upper range endpoint.</summary>
    public double CurrentEnd => Math.Max(SnapAndClamp(Start), SnapAndClamp(End));

    private double StartRatio => Math.Clamp((CurrentStart - EffectiveMin) / Span, 0.0, 1.0);
    private double EndRatio => Math.Clamp((CurrentEnd - EffectiveMin) / Span, 0.0, 1.0);
    private float StartThumbX => (float)(StartRatio * RailWidth);
    private float EndThumbX => (float)(EndRatio * RailWidth);
    private float WindowOffsetX => StartThumbX;
    private float WindowWidth => MathF.Max(16f, EndThumbX - StartThumbX);

    private string RangeLabel => string.Format(CultureInfo.InvariantCulture, "{0:0.##} – {1:0.##}", CurrentStart, CurrentEnd);
    private string SpanLabel => string.Format(CultureInfo.InvariantCulture, "Δ {0:0.##}", CurrentEnd - CurrentStart);

    /// <summary>Updates both range endpoints (ordered, snapped, and clamped).</summary>
    public void SetRange(double start, double end)
    {
        if (Disabled) return;
        var a = SnapAndClamp(start);
        var b = SnapAndClamp(end);
        if (a > b) (a, b) = (b, a);
        Start = a;
        End = b;
        OnRangeChange?.Invoke(a, b);
    }

    /// <summary>Pans the active lens window by <paramref name="delta"/> while preserving its span.</summary>
    public void PanWindow(double delta)
    {
        if (Disabled) return;
        var s = CurrentStart;
        var e = CurrentEnd;
        var width = e - s;
        var nextStart = Math.Clamp(s + delta, EffectiveMin, EffectiveMax - width);
        SetRange(nextStart, nextStart + width);
    }

    private double SnapAndClamp(double raw)
    {
        var lo = EffectiveMin;
        var hi = EffectiveMax;
        var clamped = Math.Clamp(raw, lo, hi);
        if (Step > 0.0)
        {
            clamped = lo + Math.Round((clamped - lo) / Step) * Step;
            clamped = Math.Clamp(clamped, lo, hi);
        }
        return clamped;
    }

    private double ValueFromPointer(RoutedEvent evt)
    {
        if (MountedArena is not { } arena) return EffectiveMin;
        var target = !_trackNode.IsNone && arena.IsAlive(_trackNode) ? _trackNode : _rootNode;
        if (target.IsNone || !arena.IsAlive(target)) return EffectiveMin;
        var box = OverlayPositioner.ComputeNodeViewportRect(arena, target);
        var w = box.Width > 1f ? box.Width : RailWidth;
        var ratio = Math.Clamp((evt.PointerX - box.X) / w, 0.0, 1.0);
        return EffectiveMin + ratio * Span;
    }

    private void HandlePointerDown(RoutedEvent evt)
    {
        if (Disabled) return;
        var raw = ValueFromPointer(evt);
        var s = CurrentStart;
        var e = CurrentEnd;
        var edgeTolerance = Span * 0.05;

        if (raw > s + edgeTolerance && raw < e - edgeTolerance)
        {
            _dragMode.Value = 2;
            _panAnchorValue = raw;
            _panInitialStart = s;
            _panInitialEnd = e;
        }
        else if (Math.Abs(raw - s) <= Math.Abs(raw - e))
        {
            _dragMode.Value = 0;
            SetRange(raw, e);
        }
        else
        {
            _dragMode.Value = 1;
            SetRange(s, raw);
        }

        if (MountedArena is { } arena && !_rootNode.IsNone && arena.IsAlive(_rootNode))
        {
            _capturedPointerId = evt.PointerId;
            arena.SetPointerCapture(_rootNode, evt.PointerId);
        }
    }

    private void HandlePointerMove(RoutedEvent evt)
    {
        var mode = _dragMode.Peek();
        if (Disabled || mode < 0) return;
        var raw = ValueFromPointer(evt);
        if (mode == 2)
        {
            var delta = raw - _panAnchorValue;
            var width = _panInitialEnd - _panInitialStart;
            var nextStart = Math.Clamp(_panInitialStart + delta, EffectiveMin, EffectiveMax - width);
            SetRange(nextStart, nextStart + width);
        }
        else if (mode == 0)
        {
            var snapped = SnapAndClamp(raw);
            if (snapped > CurrentEnd) _dragMode.Value = 1;
            SetRange(snapped, CurrentEnd);
        }
        else
        {
            var snapped = SnapAndClamp(raw);
            if (snapped < CurrentStart) _dragMode.Value = 0;
            SetRange(CurrentStart, snapped);
        }
    }

    private void HandlePointerUp()
    {
        if (_capturedPointerId >= 0 && MountedArena is { } arena && !_rootNode.IsNone && arena.IsAlive(_rootNode))
        {
            arena.ReleasePointerCapture(_rootNode, _capturedPointerId);
            _capturedPointerId = -1;
        }
        _dragMode.Value = -1;
    }

    private void HandleKeyDown(RoutedEvent evt)
    {
        if (Disabled) return;
        var delta = Step > 0.0 ? Step : Span * 0.02;
        var key = (VirtualKey)evt.KeyCode;
        switch (key)
        {
            case VirtualKey.Right:
                PanWindow(delta);
                evt.PreventDefault();
                break;
            case VirtualKey.Left:
                PanWindow(-delta);
                evt.PreventDefault();
                break;
            case VirtualKey.Up:
                SetRange(CurrentStart, CurrentEnd + delta);
                evt.PreventDefault();
                break;
            case VirtualKey.Down:
                SetRange(CurrentStart, Math.Max(CurrentStart, CurrentEnd - delta));
                evt.PreventDefault();
                break;
            case VirtualKey.Home:
                SetRange(EffectiveMin, CurrentEnd);
                evt.PreventDefault();
                break;
            case VirtualKey.End:
                SetRange(CurrentStart, EffectiveMax);
                evt.PreventDefault();
                break;
        }
    }

    partial void OnBuilding(ref ComponentMountContext ctx, ref DisposableBag disposables)
    {
        AttachArena(ctx.Arena);
        _dragMode.Attach(ref disposables);
    }

    partial void OnBuilt(ref ComponentMountContext ctx, NodeId rootNode, ref DisposableBag disposables)
    {
        var arena = ctx.Arena;
        if (!_rootNode.IsNone && arena.IsAlive(_rootNode))
        {
            var node = _rootNode;
            void OnLostCapture(RoutedEvent _)
            {
                _dragMode.Value = -1;
                _capturedPointerId = -1;
            }
            arena.AddEventListener(node, EventKind.LostPointerCapture, OnLostCapture);
            disposables.Add(new ActionDisposable(() =>
            {
                if (arena.IsAlive(node)) arena.RemoveEventListener(node, EventKind.LostPointerCapture, OnLostCapture);
            }));
        }

        var scheduler = ReactiveScheduler.Current;
        disposables.Add(new ReactiveEffect(() =>
        {
            if (!arena.IsAlive(rootNode)) return;
            ApplyRootSemantics(
                arena,
                rootNode,
                role: SemanticsRole.Group,
                name: "LensRange",
                value: RangeLabel,
                isEnabled: !Disabled,
                isFocusable: !Disabled);
        }, scheduler));

        BindConfigThemeIfPresent(arena, rootNode, ref disposables);
    }

    protected override void RegisterOwnStyleSheet(
        NodeArena arena,
        in ResolvedTheme theme,
        StyleSheetCache cache,
        ArcConfigProvider? config)
    {
        var globalToken = ResolveArcToken(in theme, config, out var patchHash);
        var token = ArcSliderToken.FromGlobal(in globalToken);
        ActiveStyleSheet = RegisterGeneratedStyleSheet(arena, in theme, in token, cache, patchHash);
    }
}
