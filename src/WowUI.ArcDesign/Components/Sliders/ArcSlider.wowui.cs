using System.Globalization;
using WowUI.Controls;
using WowUI.Core;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.ArcDesign;

/// <summary>
/// Single or dual-handle range slider (<c>ArcSlider.wowui</c> + <c>ArcSlider.wowui.cs</c>)
/// featuring track fill, optional step ticks, value readout, pointer-captured drag with handle crossing,
/// and Left/Right/Up/Down/Home/End keyboard control.
/// </summary>
public partial class ArcSlider
{
    internal readonly record struct SliderTickEntry(int Index, float OffsetX, bool IsActive);

    private readonly ArcScopedState<int> _activeThumb = new(-1);
    private NodeId _sliderNode = NodeId.None;
    private NodeId _railNode = NodeId.None;
    private int _capturedPointerId = -1;

    /// <summary>Optional range callback invoked whenever <see cref="IsRange"/> endpoints change.</summary>
    public Action<double, double>? OnRangeChange { get; set; }

    /// <summary>When true, renders step tick indicators along the slider rail.</summary>
    public bool ShowTicks { get; set; }

    /// <summary>Track length in logical pixels (default 240px).</summary>
    public float TrackLengthPx { get; set; } = 240f;

    /// <summary>Index of the currently dragged thumb (<c>0</c> = start, <c>1</c> = end/single, <c>-1</c> = idle).</summary>
    public int ActiveThumb => _activeThumb.Value;

    /// <summary>Effective lower bound.</summary>
    public double EffectiveMin => Math.Min(Min, Max);

    /// <summary>Effective upper bound.</summary>
    public double EffectiveMax => Math.Max(Min, Max);

    private double Span => Math.Max(0.000001, EffectiveMax - EffectiveMin);

    /// <summary>Clamped and step-snapped primary value.</summary>
    public double CurrentValue => SnapAndClamp(Value);

    /// <summary>Clamped and step-snapped upper range endpoint (guaranteed &gt;= <see cref="CurrentValue"/> when <see cref="IsRange"/>).</summary>
    public double CurrentRangeEnd => IsRange ? Math.Max(CurrentValue, SnapAndClamp(RangeEnd)) : CurrentValue;

    private float RailWidth => MathF.Max(48f, TrackLengthPx);

    private double StartRatio => IsRange ? Math.Clamp((CurrentValue - EffectiveMin) / Span, 0.0, 1.0) : 0.0;

    private double EndRatio => IsRange
        ? Math.Clamp((CurrentRangeEnd - EffectiveMin) / Span, 0.0, 1.0)
        : Math.Clamp((CurrentValue - EffectiveMin) / Span, 0.0, 1.0);

    private float FillOffsetX => (float)(StartRatio * RailWidth);
    private float FillWidth => (float)Math.Max(0.0, (EndRatio - StartRatio) * RailWidth);
    private float StartThumbX => (float)(StartRatio * RailWidth);
    private float EndThumbX => (float)(EndRatio * RailWidth);

    private string FormattedValue => IsRange
        ? string.Format(CultureInfo.InvariantCulture, "{0:0.##} – {1:0.##}", CurrentValue, CurrentRangeEnd)
        : string.Format(CultureInfo.InvariantCulture, "{0:0.##}", CurrentValue);

    internal IReadOnlyList<SliderTickEntry> TickEntries
    {
        get
        {
            if (!ShowTicks || Step <= 0.0) return Array.Empty<SliderTickEntry>();
            var count = (int)Math.Floor(Span / Step);
            if (count <= 0 || count > 24) return Array.Empty<SliderTickEntry>();
            var list = new SliderTickEntry[count + 1];
            var lo = IsRange ? CurrentValue : EffectiveMin;
            var hi = IsRange ? CurrentRangeEnd : CurrentValue;
            for (var i = 0; i <= count; i++)
            {
                var v = Math.Min(EffectiveMax, EffectiveMin + i * Step);
                var ratio = Math.Clamp((v - EffectiveMin) / Span, 0.0, 1.0);
                list[i] = new SliderTickEntry(i, (float)(ratio * RailWidth), v >= lo - 1e-6 && v <= hi + 1e-6);
            }
            return list;
        }
    }

    /// <summary>Sets the single value (clamped and snapped to <see cref="Step"/>).</summary>
    public void SetValue(double value)
    {
        if (Disabled) return;
        var snapped = SnapAndClamp(value);
        if (Math.Abs(snapped - Value) < 1e-6) return;
        Value = snapped;
        OnChange?.Invoke(snapped);
    }

    /// <summary>Sets ordered range endpoints <c>(start, end)</c>.</summary>
    public void SetRange(double start, double end)
    {
        if (Disabled) return;
        var a = SnapAndClamp(start);
        var b = SnapAndClamp(end);
        if (a > b) (a, b) = (b, a);
        Value = a;
        RangeEnd = b;
        OnChange?.Invoke(a);
        OnRangeChange?.Invoke(a, b);
    }

    /// <summary>Updates the active handle from a normalized <c>[0, 1]</c> track position.</summary>
    public void SetNormalized(double ratio, int thumbIndex = -1)
    {
        if (Disabled) return;
        var clamped = Math.Clamp(ratio, 0.0, 1.0);
        var raw = EffectiveMin + clamped * Span;
        if (!IsRange)
        {
            SetValue(raw);
            return;
        }

        var s = CurrentValue;
        var e = CurrentRangeEnd;
        var chosen = thumbIndex >= 0 ? thumbIndex : (Math.Abs(raw - s) <= Math.Abs(raw - e) ? 0 : 1);
        var snapped = SnapAndClamp(raw);

        if (chosen == 0)
        {
            if (_activeThumb.Peek() == 0 && snapped > e) _activeThumb.Value = 1;
            SetRange(snapped, e);
        }
        else
        {
            if (_activeThumb.Peek() == 1 && snapped < s) _activeThumb.Value = 0;
            SetRange(s, snapped);
        }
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

    private double RatioFromPointer(RoutedEvent evt)
    {
        if (MountedArena is not { } arena) return 0.0;
        var target = !_railNode.IsNone && arena.IsAlive(_railNode)
            ? _railNode
            : (!_sliderNode.IsNone && arena.IsAlive(_sliderNode) ? _sliderNode : NodeId.None);
        if (target.IsNone) return 0.0;

        var box = OverlayPositioner.ComputeNodeViewportRect(arena, target);
        var width = box.Width > 1f ? box.Width : RailWidth;
        return Math.Clamp((evt.PointerX - box.X) / width, 0.0, 1.0);
    }

    private void HandlePointerDown(RoutedEvent evt)
    {
        if (Disabled) return;
        var ratio = RatioFromPointer(evt);
        int chosen;
        if (IsRange)
        {
            var raw = EffectiveMin + ratio * Span;
            chosen = Math.Abs(raw - CurrentValue) <= Math.Abs(raw - CurrentRangeEnd) ? 0 : 1;
        }
        else
        {
            chosen = 1;
        }

        _activeThumb.Value = chosen;
        if (MountedArena is { } arena && !_sliderNode.IsNone && arena.IsAlive(_sliderNode))
        {
            _capturedPointerId = evt.PointerId;
            arena.SetPointerCapture(_sliderNode, evt.PointerId);
        }
        SetNormalized(ratio, chosen);
    }

    private void HandlePointerMove(RoutedEvent evt)
    {
        if (Disabled || _activeThumb.Peek() < 0) return;
        SetNormalized(RatioFromPointer(evt), _activeThumb.Peek());
    }

    private void HandlePointerUp()
    {
        if (_capturedPointerId >= 0 && MountedArena is { } arena && !_sliderNode.IsNone && arena.IsAlive(_sliderNode))
        {
            arena.ReleasePointerCapture(_sliderNode, _capturedPointerId);
            _capturedPointerId = -1;
        }
        _activeThumb.Value = -1;
    }

    private void HandleKeyDown(RoutedEvent evt)
    {
        if (Disabled) return;
        var delta = Step > 0.0 ? Step : Span * 0.01;
        var key = (VirtualKey)evt.KeyCode;
        switch (key)
        {
            case VirtualKey.Right:
            case VirtualKey.Up:
                if (IsRange) SetRange(CurrentValue, CurrentRangeEnd + delta);
                else SetValue(CurrentValue + delta);
                evt.PreventDefault();
                break;
            case VirtualKey.Left:
            case VirtualKey.Down:
                if (IsRange) SetRange(CurrentValue, CurrentRangeEnd - delta);
                else SetValue(CurrentValue - delta);
                evt.PreventDefault();
                break;
            case VirtualKey.PageUp:
                if (IsRange) SetRange(CurrentValue, CurrentRangeEnd + delta * 10.0);
                else SetValue(CurrentValue + delta * 10.0);
                evt.PreventDefault();
                break;
            case VirtualKey.PageDown:
                if (IsRange) SetRange(CurrentValue, CurrentRangeEnd - delta * 10.0);
                else SetValue(CurrentValue - delta * 10.0);
                evt.PreventDefault();
                break;
            case VirtualKey.Home:
                if (IsRange) SetRange(EffectiveMin, CurrentRangeEnd);
                else SetValue(EffectiveMin);
                evt.PreventDefault();
                break;
            case VirtualKey.End:
                if (IsRange) SetRange(CurrentValue, EffectiveMax);
                else SetValue(EffectiveMax);
                evt.PreventDefault();
                break;
        }
    }

    partial void OnBuilding(ref ComponentMountContext ctx, ref DisposableBag disposables)
    {
        AttachArena(ctx.Arena);
        _activeThumb.Attach(ref disposables);
    }

    partial void OnBuilt(ref ComponentMountContext ctx, NodeId rootNode, ref DisposableBag disposables)
    {
        var arena = ctx.Arena;
        if (!_sliderNode.IsNone && arena.IsAlive(_sliderNode))
        {
            var slider = _sliderNode;
            void OnLostCapture(RoutedEvent _)
            {
                _activeThumb.Value = -1;
                _capturedPointerId = -1;
            }
            arena.AddEventListener(slider, EventKind.LostPointerCapture, OnLostCapture);
            disposables.Add(new ActionDisposable(() =>
            {
                if (arena.IsAlive(slider)) arena.RemoveEventListener(slider, EventKind.LostPointerCapture, OnLostCapture);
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
                name: "Slider",
                value: FormattedValue,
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
