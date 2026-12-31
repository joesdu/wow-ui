using System.Globalization;
using WowUI.Controls;
using WowUI.Core;
using WowUI.Layout;
using WowUI.Platform.Abstractions;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.AntDesign.Mobile;

/// <summary>
/// Ant Design Mobile v5 Slider control supporting single-value and dual-thumb <see cref="Range"/> modes,
/// step snapping, optional tick marks, and touch-friendly drag/step updates.
/// </summary>
public sealed class AdmSlider : AdmComponentBase
{
    /// <summary>Scoped style key for <see cref="AdmSlider"/>.</summary>
    public static readonly ComponentStyleKey ComponentKey = ComponentStyleKey.Register("WowUI.AntDesign.Mobile.AdmSlider");

    private float _min;
    private Signal<float>? _minSig;

    private float _max = 100f;
    private Signal<float>? _maxSig;

    private float _step = 1f;
    private Signal<float>? _stepSig;

    private float _value;
    private Signal<float>? _valueSig;

    private bool _range;
    private Signal<bool>? _rangeSig;

    private (float Start, float End) _rangeValue = (0f, 50f);
    private Signal<(float Start, float End)>? _rangeValueSig;

    private bool _ticks;
    private Signal<bool>? _ticksSig;

    private bool _disabled;
    private Signal<bool>? _disabledSig;

    private readonly NodeRef _trackRef = new();
    private readonly NodeRef _fillRef = new();
    private readonly NodeRef _thumbStartRef = new();
    private readonly NodeRef _thumbEndRef = new();
    private bool _dragging;
    private bool _draggingStartThumb;
    private int _capturedPointerId = -1;

    /// <inheritdoc />
    public override ComponentStyleKey StyleKey => ComponentKey;

    /// <summary>Minimum slider value (default <c>0</c>).</summary>
    public float Min
    {
        get => _minSig is not null ? _minSig.Value : _min;
        set
        {
            if (_minSig is not null) _minSig.Value = value;
            _min = value;
            ReclampValues();
        }
    }

    /// <summary>Maximum slider value (default <c>100</c>).</summary>
    public float Max
    {
        get => _maxSig is not null ? _maxSig.Value : _max;
        set
        {
            if (_maxSig is not null) _maxSig.Value = value;
            _max = value;
            ReclampValues();
        }
    }

    /// <summary>Discrete step increment (default <c>1</c>).</summary>
    public float Step
    {
        get => _stepSig is not null ? _stepSig.Value : _step;
        set
        {
            var safe = float.IsFinite(value) && value > 0f ? value : 1f;
            if (_stepSig is not null) _stepSig.Value = safe;
            _step = safe;
            ReclampValues();
        }
    }

    /// <summary>Current single-thumb slider value.</summary>
    public float Value
    {
        get => _valueSig is not null ? _valueSig.Value : _value;
        set
        {
            var snapped = Snap(value);
            if (_valueSig is not null) _valueSig.Value = snapped;
            _value = snapped;
        }
    }

    /// <summary>Enables dual-thumb range selection mode.</summary>
    public bool Range
    {
        get => _rangeSig is not null ? _rangeSig.Value : _range;
        set
        {
            if (_rangeSig is not null) _rangeSig.Value = value;
            _range = value;
        }
    }

    /// <summary>Current dual-thumb range interval <c>(Start, End)</c>.</summary>
    public (float Start, float End) RangeValue
    {
        get => _rangeValueSig is not null ? _rangeValueSig.Value : _rangeValue;
        set
        {
            var a = Snap(value.Start);
            var b = Snap(value.End);
            var ordered = a <= b ? (a, b) : (b, a);
            if (_rangeValueSig is not null) _rangeValueSig.Value = ordered;
            _rangeValue = ordered;
        }
    }

    /// <summary>Displays visual step tick dots along the track when true.</summary>
    public bool Ticks
    {
        get => _ticksSig is not null ? _ticksSig.Value : _ticks;
        set
        {
            if (_ticksSig is not null) _ticksSig.Value = value;
            _ticks = value;
        }
    }

    /// <summary>Disables interactive dragging or stepping.</summary>
    public bool Disabled
    {
        get => _disabledSig is not null ? _disabledSig.Value : _disabled;
        set
        {
            if (_disabledSig is not null) _disabledSig.Value = value;
            _disabled = value;
        }
    }

    /// <summary>Raised when single-thumb <see cref="Value"/> changes interactively.</summary>
    public Action<float>? OnChange { get; set; }

    /// <summary>Raised when dual-thumb <see cref="RangeValue"/> changes interactively.</summary>
    public Action<(float Start, float End)>? OnRangeChange { get; set; }

    /// <summary>Interactively sets single-thumb value with snapping and raises <see cref="OnChange"/>.</summary>
    public void SetValue(float nextValue)
    {
        if (Disabled) return;
        var snapped = Snap(nextValue);
        if (MathF.Abs(Value - snapped) < 0.0001f) return;
        Value = snapped;
        _ = MobileHapticsAmbient.Trigger(MountedArena, MobileHapticFeedbackKind.Selection);
        OnChange?.Invoke(snapped);
    }

    /// <summary>Interactively sets range bounds with snapping and raises <see cref="OnRangeChange"/>.</summary>
    public void SetRangeValue(float start, float end)
    {
        if (Disabled) return;
        var a = Snap(start);
        var b = Snap(end);
        var ordered = a <= b ? (a, b) : (b, a);
        var prev = RangeValue;
        if (MathF.Abs(prev.Start - ordered.Item1) < 0.0001f && MathF.Abs(prev.End - ordered.Item2) < 0.0001f)
        {
            return;
        }

        RangeValue = ordered;
        _ = MobileHapticsAmbient.Trigger(MountedArena, MobileHapticFeedbackKind.Selection);
        OnRangeChange?.Invoke(ordered);
    }

    /// <summary>Advances single-thumb value by <paramref name="steps"/> increments.</summary>
    public void StepBy(int steps) => SetValue(Value + (steps * Step));

    /// <summary>Normalized fill start percentage in <c>[0, 100]</c>.</summary>
    public float FillStartPercent => Range ? NormalizePercent(RangeValue.Start) : 0f;

    /// <summary>Normalized fill width percentage in <c>[0, 100]</c>.</summary>
    public float FillWidthPercent => Range
        ? MathF.Max(0f, NormalizePercent(RangeValue.End) - NormalizePercent(RangeValue.Start))
        : NormalizePercent(Value);

    /// <inheritdoc />
    protected override void BuildAdmStyles(StyleSheetBuilder css, in AdmThemeToken token)
    {
        css.Rule(".adm-slider")
           .FlexColumn()
           .JustifyCenter()
           .Width(CssLength.Percent(100f))
           .Height(token.TouchTargetMin)
           .Padding(0f, 12f);

        css.Rule(".adm-slider-disabled")
           .Opacity(0.4f);

        css.Rule(".adm-slider-track")
           .FlexRow()
           .AlignCenter()
           .Width(CssLength.Percent(100f))
           .Height(4f)
           .BorderRadius(2f)
           .Background(token.ColorBorder);

        css.Rule(".adm-slider-fill")
           .Height(4f)
           .BorderRadius(2f)
           .Background(token.ColorPrimary);

        css.Rule(".adm-slider-thumb")
           .Width(24f)
           .Height(24f)
           .Margin(new CssEdgeInsets(CssLength.Zero, CssLength.Zero, CssLength.Zero, CssLength.Px(-12f)))
           .BorderRadius(12f)
           .Background(token.ColorBackground)
           .Border(2f, token.ColorPrimary);

        css.Rule(".adm-slider-ticks")
           .FlexRow()
           .JustifyContent(3)
           .AlignCenter()
           .Width(CssLength.Percent(100f))
           .Margin(6f, 0f);

        css.Rule(".adm-slider-tick")
           .Width(4f)
           .Height(4f)
           .BorderRadius(2f)
           .Background(token.ColorLight);
    }

    /// <inheritdoc />
    protected override UiNode Render()
    {
        var scheduler = ReactiveScheduler.Current;
        _minSig = new Signal<float>(_min, scheduler);
        _maxSig = new Signal<float>(_max, scheduler);
        _stepSig = new Signal<float>(_step, scheduler);
        _valueSig = new Signal<float>(Snap(_value), scheduler);
        _rangeSig = new Signal<bool>(_range, scheduler);
        _rangeValueSig = new Signal<(float, float)>((Snap(_rangeValue.Start), Snap(_rangeValue.End)), scheduler);
        _ticksSig = new Signal<bool>(_ticks, scheduler);
        _disabledSig = new Signal<bool>(_disabled, scheduler);

        var root = Ui.Div("adm-slider")
            .ClassWhen("adm-slider-disabled", () => Disabled)
            .StateWhen(ElementStateFlags.Disabled, () => Disabled)
            .On(EventKind.PointerDown, HandleTrackPointerDown)
            .On(EventKind.PointerMove, HandleTrackPointerMove)
            .On(EventKind.PointerUp, HandleTrackPointerUp)
            .On(EventKind.LostPointerCapture, HandleLostCapture)
            .Children(b =>
            {
                b.Div("adm-slider-track", track =>
                {
                    track.Div("adm-slider-fill")
                         .Ref(_fillRef)
                         .StyleWhen(s => s.Width(CssLength.Percent(FillWidthPercent)));
                    track.If(() => Range, () => Ui.Div("adm-slider-thumb").Ref(_thumbStartRef));
                    track.Div("adm-slider-thumb").Ref(_thumbEndRef);
                }).Ref(_trackRef);

                b.If(() => Ticks, () => Ui.Div("adm-slider-ticks", ticksRow =>
                {
                    ticksRow.Dynamic(inner =>
                    {
                        var lo = MathF.Min(Min, Max);
                        var hi = MathF.Max(Min, Max);
                        var span = hi - lo;
                        var rawTicks = span > 0f && Step > 0f ? MathF.Floor(span / Step) + 1f : 2f;
                        var count = float.IsFinite(rawTicks) ? (int)Math.Clamp(rawTicks, 2f, 21f) : 2;
                        inner.Repeat(count, _ => Ui.Div("adm-slider-tick"));
                    });
                }));
            });

        return ConfigureRoot(
            root,
            defaultRole: SemanticsRole.Group,
            defaultNameGetter: () => "Slider",
            valueGetter: () => Range
                ? string.Create(CultureInfo.InvariantCulture, $"{RangeValue.Start:0.##}-{RangeValue.End:0.##}")
                : Value.ToString("0.##", CultureInfo.InvariantCulture),
            enabledGetter: () => !Disabled);
    }

    /// <inheritdoc />
    protected override void OnRootMounted(NodeArena arena, NodeId rootNode, ref DisposableBag disposables)
    {
        var track = _trackRef.Current;
        if (!track.IsNone && arena.IsAlive(track))
        {
            LayoutStyleTable.Edit(arena, track).Position = PositionType.Relative;
        }

        disposables.Add(new ReactiveEffect(() =>
        {
            var startPct = FillStartPercent;
            var widthPct = FillWidthPercent;
            var endPct = Math.Clamp(startPct + widthPct, 0f, 100f);
            var isRange = Range;

            var fill = _fillRef.Current;
            if (!fill.IsNone && arena.IsAlive(fill))
            {
                ref var fExt = ref LayoutStyleTable.Edit(arena, fill);
                fExt.Position = PositionType.Absolute;
                fExt.InsetTop = LayoutLength.Px(0f);
                fExt.InsetLeft = LayoutLength.Percent(startPct);
                arena.MarkDirty(fill, DirtyFlags.Layout | DirtyFlags.Paint);
            }

            if (isRange)
            {
                var startThumb = _thumbStartRef.Current;
                if (!startThumb.IsNone && arena.IsAlive(startThumb))
                {
                    ref var sExt = ref LayoutStyleTable.Edit(arena, startThumb);
                    sExt.Position = PositionType.Absolute;
                    sExt.InsetTop = LayoutLength.Px(-10f);
                    sExt.InsetLeft = LayoutLength.Percent(startPct);
                    arena.GetLayoutSpec(startThumb).Margin = new EdgeInsets(0f, 0f, 0f, -12f);
                    arena.MarkDirty(startThumb, DirtyFlags.Layout | DirtyFlags.Paint);
                }
            }

            var endThumb = _thumbEndRef.Current;
            if (!endThumb.IsNone && arena.IsAlive(endThumb))
            {
                ref var eExt = ref LayoutStyleTable.Edit(arena, endThumb);
                eExt.Position = PositionType.Absolute;
                eExt.InsetTop = LayoutLength.Px(-10f);
                eExt.InsetLeft = LayoutLength.Percent(endPct);
                arena.GetLayoutSpec(endThumb).Margin = new EdgeInsets(0f, 0f, 0f, -12f);
                arena.MarkDirty(endThumb, DirtyFlags.Layout | DirtyFlags.Paint);
            }
        }, ReactiveScheduler.Current));
    }

    private void HandleTrackPointerDown(RoutedEvent evt)
    {
        if (Disabled) return;
        var arena = MountedArena;
        var track = _trackRef.Current;
        if (arena is null || track.IsNone || !arena.IsAlive(track)) return;

        var box = OverlayPositioner.ComputeNodeViewportRect(arena, track);
        if (box.Width <= 0f) box = arena.GetBoxModel(track).BorderBox;
        if (box.Width <= 0f) return;

        var ratio = Math.Clamp((evt.PointerX - box.X) / box.Width, 0f, 1f);
        var raw = Min + (ratio * (Max - Min));
        _dragging = true;
        if (!RootNode.IsNone && arena.IsAlive(RootNode))
        {
            _capturedPointerId = evt.PointerId;
            arena.SetPointerCapture(RootNode, evt.PointerId);
        }

        if (Range)
        {
            var cur = RangeValue;
            _draggingStartThumb = MathF.Abs(raw - cur.Start) <= MathF.Abs(raw - cur.End);
            if (_draggingStartThumb)
            {
                SetRangeValue(raw, cur.End);
            }
            else
            {
                SetRangeValue(cur.Start, raw);
            }
        }
        else
        {
            SetValue(raw);
        }
    }

    private void HandleTrackPointerMove(RoutedEvent evt)
    {
        if (!_dragging || Disabled) return;
        var arena = MountedArena;
        var track = _trackRef.Current;
        if (arena is null || track.IsNone || !arena.IsAlive(track)) return;

        var box = OverlayPositioner.ComputeNodeViewportRect(arena, track);
        if (box.Width <= 0f) box = arena.GetBoxModel(track).BorderBox;
        if (box.Width <= 0f) return;

        var ratio = Math.Clamp((evt.PointerX - box.X) / box.Width, 0f, 1f);
        var raw = Min + (ratio * (Max - Min));
        if (Range)
        {
            var cur = RangeValue;
            if (_draggingStartThumb)
            {
                SetRangeValue(raw, cur.End);
            }
            else
            {
                SetRangeValue(cur.Start, raw);
            }
        }
        else
        {
            SetValue(raw);
        }
    }

    private void HandleTrackPointerUp(RoutedEvent evt)
    {
        if (!_dragging) return;
        _dragging = false;
        if (_capturedPointerId >= 0 && MountedArena is { } arena && !RootNode.IsNone && arena.IsAlive(RootNode))
        {
            arena.ReleasePointerCapture(RootNode, _capturedPointerId);
        }
        _capturedPointerId = -1;
    }

    private void HandleLostCapture(RoutedEvent _)
    {
        _dragging = false;
        _capturedPointerId = -1;
    }

    private void ReclampValues()
    {
        var snappedVal = Snap(_value);
        _value = snappedVal;
        if (_valueSig is not null) _valueSig.Value = snappedVal;

        var a = Snap(_rangeValue.Start);
        var b = Snap(_rangeValue.End);
        var ordered = a <= b ? (a, b) : (b, a);
        _rangeValue = ordered;
        if (_rangeValueSig is not null) _rangeValueSig.Value = ordered;
    }

    private float Snap(float raw)
    {
        var a = _minSig is not null ? _minSig.Peek() : _min;
        var b = _maxSig is not null ? _maxSig.Peek() : _max;
        var min = MathF.Min(a, b);
        var max = MathF.Max(a, b);
        if (!float.IsFinite(raw)) return min;
        var clamped = Math.Clamp(raw, min, max);
        var step = _stepSig is not null ? _stepSig.Peek() : _step;
        if (step <= 0f) return clamped;
        var steps = MathF.Round((clamped - min) / step, MidpointRounding.AwayFromZero);
        return Math.Clamp(min + (steps * step), min, max);
    }

    private float NormalizePercent(float v)
    {
        var lo = MathF.Min(Min, Max);
        var hi = MathF.Max(Min, Max);
        var span = hi - lo;
        return span <= 0f ? 0f : Math.Clamp(((v - lo) / span) * 100f, 0f, 100f);
    }

    /// <inheritdoc />
    protected override void OnUnmounting()
    {
        base.OnUnmounting();
        _minSig = null;
        _maxSig = null;
        _stepSig = null;
        _valueSig = null;
        _rangeSig = null;
        _rangeValueSig = null;
        _ticksSig = null;
        _disabledSig = null;
    }
}
