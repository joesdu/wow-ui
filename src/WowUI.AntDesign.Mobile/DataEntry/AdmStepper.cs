using System.Globalization;
using WowUI.Controls;
using WowUI.Core;
using WowUI.Platform.Abstractions;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.AntDesign.Mobile;

/// <summary>
/// Ant Design Mobile v5 Stepper numeric increment/decrement control with min/max clamping,
/// step precision, and configurable decimal <see cref="Digits"/> formatting.
/// </summary>
public sealed class AdmStepper : AdmComponentBase
{
    /// <summary>Scoped style key for <see cref="AdmStepper"/>.</summary>
    public static readonly ComponentStyleKey ComponentKey = ComponentStyleKey.Register("WowUI.AntDesign.Mobile.AdmStepper");

    private double _value;
    private Signal<double>? _valueSig;

    private double _min = double.NegativeInfinity;
    private Signal<double>? _minSig;

    private double _max = double.PositiveInfinity;
    private Signal<double>? _maxSig;

    private double _step = 1.0;
    private Signal<double>? _stepSig;

    private int? _digits;
    private Signal<int?>? _digitsSig;

    private bool _disabled;
    private Signal<bool>? _disabledSig;

    private bool _readOnly;
    private Signal<bool>? _readOnlySig;

    /// <inheritdoc />
    public override ComponentStyleKey StyleKey => ComponentKey;

    /// <summary>Current numeric value.</summary>
    public double Value
    {
        get => _valueSig is not null ? _valueSig.Value : _value;
        set
        {
            var clamped = ClampAndRound(value);
            if (_valueSig is not null) _valueSig.Value = clamped;
            _value = clamped;
        }
    }

    /// <summary>Inclusive lower bound (default unbounded).</summary>
    public double Min
    {
        get => _minSig is not null ? _minSig.Value : _min;
        set
        {
            if (_minSig is not null) _minSig.Value = value;
            _min = value;
            NormalizeCurrentValue();
        }
    }

    /// <summary>Inclusive upper bound (default unbounded).</summary>
    public double Max
    {
        get => _maxSig is not null ? _maxSig.Value : _max;
        set
        {
            if (_maxSig is not null) _maxSig.Value = value;
            _max = value;
            NormalizeCurrentValue();
        }
    }

    /// <summary>Increment/decrement step size (default <c>1</c>).</summary>
    public double Step
    {
        get => _stepSig is not null ? _stepSig.Value : _step;
        set
        {
            var safe = double.IsFinite(value) && value > 0.0 ? value : 1.0;
            if (_stepSig is not null) _stepSig.Value = safe;
            _step = safe;
        }
    }

    /// <summary>Optional fixed decimal digits for rounding and display formatting.</summary>
    public int? Digits
    {
        get => _digitsSig is not null ? _digitsSig.Value : _digits;
        set
        {
            var safe = value.HasValue ? Math.Clamp(value.Value, 0, 10) : (int?)null;
            if (_digitsSig is not null) _digitsSig.Value = safe;
            _digits = safe;
            NormalizeCurrentValue();
        }
    }

    /// <summary>Disables stepping buttons.</summary>
    public bool Disabled
    {
        get => _disabledSig is not null ? _disabledSig.Value : _disabled;
        set
        {
            if (_disabledSig is not null) _disabledSig.Value = value;
            _disabled = value;
        }
    }

    /// <summary>Prevents interactive edits while keeping normal contrast.</summary>
    public bool ReadOnly
    {
        get => _readOnlySig is not null ? _readOnlySig.Value : _readOnly;
        set
        {
            if (_readOnlySig is not null) _readOnlySig.Value = value;
            _readOnly = value;
        }
    }

    /// <summary>Raised when <see cref="Value"/> changes.</summary>
    public Action<double>? OnChange { get; set; }

    /// <summary>Formatted display string honoring <see cref="Digits"/>.</summary>
    public string FormattedValue => Digits is int d
        ? Value.ToString($"F{d}", CultureInfo.InvariantCulture)
        : Value.ToString("G", CultureInfo.InvariantCulture);

    /// <summary>True when decrementing is currently permitted.</summary>
    public bool CanDecrement
    {
        get
        {
            if (Disabled || ReadOnly) return false;
            ResolveEffectiveBounds(out var effMin, out _);
            return double.IsNegativeInfinity(effMin) || (Value - effMin > 1e-12);
        }
    }

    /// <summary>True when incrementing is currently permitted.</summary>
    public bool CanIncrement
    {
        get
        {
            if (Disabled || ReadOnly) return false;
            ResolveEffectiveBounds(out _, out var effMax);
            return double.IsPositiveInfinity(effMax) || (effMax - Value > 1e-12);
        }
    }

    /// <summary>Decreases <see cref="Value"/> by <see cref="Step"/> and fires <see cref="OnChange"/>.</summary>
    public void Decrement()
    {
        if (!CanDecrement) return;
        SetValue(StepWithDecimalPrecision(Value, -Step));
    }

    /// <summary>Increases <see cref="Value"/> by <see cref="Step"/> and fires <see cref="OnChange"/>.</summary>
    public void Increment()
    {
        if (!CanIncrement) return;
        SetValue(StepWithDecimalPrecision(Value, Step));
    }

    /// <summary>Updates <see cref="Value"/> with clamping/rounding and fires <see cref="OnChange"/> when modified.</summary>
    public void SetValue(double nextValue)
    {
        if (Disabled || ReadOnly) return;
        var next = ClampAndRound(nextValue);
        if (Math.Abs(next - Value) < 1e-12) return;
        Value = next;
        _ = MobileHapticsAmbient.Trigger(MountedArena, MobileHapticFeedbackKind.Selection);
        OnChange?.Invoke(next);
    }

    /// <inheritdoc />
    protected override void BuildAdmStyles(StyleSheetBuilder css, in AdmThemeToken token)
    {
        css.Rule(".adm-stepper")
           .FlexRow()
           .AlignCenter()
           .Gap(2f);

        css.Rule(".adm-stepper-btn")
           .FlexRow()
           .JustifyCenter()
           .AlignCenter()
           .Width(32f)
           .Height(32f)
           .BorderRadius(token.RadiusS)
           .Background(token.ColorFillContent)
           .BorderWidth(0f)
           .Color(token.ColorPrimary);

        css.Rule(".adm-stepper-btn-disabled")
           .Opacity(0.4f)
           .Color(token.ColorLight);

        css.Rule(".adm-stepper-value")
           .FlexRow()
           .JustifyCenter()
           .AlignCenter()
           .Width(48f)
           .Height(32f)
           .BorderRadius(token.RadiusS)
           .Background(token.ColorFillContent)
           .Color(token.ColorText)
           .FontSize(token.FontSizeMD);
    }

    /// <inheritdoc />
    protected override UiNode Render()
    {
        var scheduler = ReactiveScheduler.Current;
        _minSig = new Signal<double>(_min, scheduler);
        _maxSig = new Signal<double>(_max, scheduler);
        _stepSig = new Signal<double>(_step, scheduler);
        _digitsSig = new Signal<int?>(_digits, scheduler);
        _disabledSig = new Signal<bool>(_disabled, scheduler);
        _readOnlySig = new Signal<bool>(_readOnly, scheduler);
        _valueSig = new Signal<double>(ClampAndRound(_value), scheduler);

        var root = Ui.Div("adm-stepper", b =>
        {
            b.Button()
             .Class("adm-stepper-btn")
             .ClassWhen("adm-stepper-btn-disabled", () => !CanDecrement)
             .StateWhen(ElementStateFlags.Disabled, () => !CanDecrement)
             .OnClick(Decrement)
             .Child(Ui.Component(() => new AdmIcon { Name = AdmIconName.MinusOutline, Size = 14f }));

            b.Div("adm-stepper-value", val => val.Text(() => FormattedValue));

            b.Button()
             .Class("adm-stepper-btn")
             .ClassWhen("adm-stepper-btn-disabled", () => !CanIncrement)
             .StateWhen(ElementStateFlags.Disabled, () => !CanIncrement)
             .OnClick(Increment)
             .Child(Ui.Component(() => new AdmIcon { Name = AdmIconName.AddOutline, Size = 14f }));
        });

        return ConfigureRoot(
            root,
            defaultRole: SemanticsRole.Group,
            defaultNameGetter: () => "Stepper",
            valueGetter: () => FormattedValue,
            enabledGetter: () => !Disabled);
    }

    private void NormalizeCurrentValue()
    {
        var current = _valueSig is not null ? _valueSig.Peek() : _value;
        var normalized = ClampAndRound(current);
        if (_valueSig is not null) _valueSig.Value = normalized;
        _value = normalized;
    }

    private static double StepWithDecimalPrecision(double current, double delta)
    {
        if (Math.Abs(current) < 1e15 && Math.Abs(delta) < 1e15)
        {
            return (double)((decimal)current + (decimal)delta);
        }
        return current + delta;
    }

    private static double RoundDoubleBound(double bound, int digits, MidpointRounding mode)
    {
        if (!double.IsFinite(bound) || Math.Abs(bound) >= 1e15)
        {
            return bound;
        }

        var dec = (decimal)bound;
        var nearestGrid = Math.Round(dec, digits, MidpointRounding.AwayFromZero);
        if ((double)nearestGrid == bound)
        {
            return bound;
        }

        return (double)Math.Round(dec, digits, mode);
    }

    private void ResolveEffectiveBounds(out double effMin, out double effMax)
    {
        var rawMin = Min <= Max ? Min : Max;
        var rawMax = Min <= Max ? Max : Min;
        if (Digits is int d)
        {
            var gridMin = RoundDoubleBound(rawMin, d, MidpointRounding.ToPositiveInfinity);
            var gridMax = RoundDoubleBound(rawMax, d, MidpointRounding.ToNegativeInfinity);
            if (gridMin <= gridMax)
            {
                effMin = gridMin;
                effMax = gridMax;
                return;
            }
        }
        effMin = rawMin;
        effMax = rawMax;
    }

    private double ClampAndRound(double raw)
    {
        ResolveEffectiveBounds(out var effMin, out var effMax);
        if (!double.IsFinite(raw)) raw = double.IsFinite(effMin) ? effMin : 0.0;
        var clamped = Math.Clamp(raw, effMin, effMax);
        if (Digits is int d)
        {
            clamped = Math.Abs(clamped) < 1e28
                ? (double)Math.Round((decimal)clamped, d, MidpointRounding.AwayFromZero)
                : Math.Round(clamped, d, MidpointRounding.AwayFromZero);
            clamped = Math.Clamp(clamped, effMin, effMax);
        }
        return clamped;
    }

    /// <inheritdoc />
    protected override void OnUnmounting()
    {
        base.OnUnmounting();
        _valueSig = null;
        _minSig = null;
        _maxSig = null;
        _stepSig = null;
        _digitsSig = null;
        _disabledSig = null;
        _readOnlySig = null;
    }
}
