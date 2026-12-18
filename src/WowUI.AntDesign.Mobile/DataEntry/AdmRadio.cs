using WowUI.Controls;
using WowUI.Core;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.AntDesign.Mobile;

/// <summary>Option descriptor for <see cref="AdmRadioGroup"/>.</summary>
public readonly record struct AdmRadioOption(string Value, string Label, bool Disabled = false);

/// <summary>
/// Ant Design Mobile v5 Radio button control with <see cref="SemanticsRole.RadioButton"/> accessibility.
/// </summary>
public sealed class AdmRadio : AdmComponentBase
{
    /// <summary>Scoped style key for <see cref="AdmRadio"/>.</summary>
    public static readonly ComponentStyleKey ComponentKey = ComponentStyleKey.Register("WowUI.AntDesign.Mobile.AdmRadio");

    private bool _checked;
    private Signal<bool>? _checkedSig;

    private bool _disabled;
    private Signal<bool>? _disabledSig;

    private bool _block;
    private Signal<bool>? _blockSig;

    private string? _label;
    private Signal<string?>? _labelSig;

    /// <inheritdoc />
    public override ComponentStyleKey StyleKey => ComponentKey;

    /// <summary>Whether this radio button is selected.</summary>
    public bool Checked
    {
        get => _checkedSig is not null ? _checkedSig.Value : _checked;
        set
        {
            if (_checkedSig is not null) _checkedSig.Value = value;
            _checked = value;
        }
    }

    /// <summary>Disables interaction.</summary>
    public bool Disabled
    {
        get => _disabledSig is not null ? _disabledSig.Value : _disabled;
        set
        {
            if (_disabledSig is not null) _disabledSig.Value = value;
            _disabled = value;
        }
    }

    /// <summary>When true, expands to full width.</summary>
    public bool Block
    {
        get => _blockSig is not null ? _blockSig.Value : _block;
        set
        {
            if (_blockSig is not null) _blockSig.Value = value;
            _block = value;
        }
    }

    /// <summary>Optional label displayed beside the radio indicator.</summary>
    public string? Label
    {
        get => _labelSig is not null ? _labelSig.Value : _label;
        set
        {
            if (_labelSig is not null) _labelSig.Value = value;
            _label = value;
        }
    }

    /// <summary>Option value represented by this radio.</summary>
    public string Value { get; set; } = string.Empty;

    /// <summary>Raised when selected.</summary>
    public Action<bool>? OnChange { get; set; }

    /// <summary>Marks this radio as checked when enabled.</summary>
    public void Select()
    {
        if (Disabled || Checked) return;
        Checked = true;
        OnChange?.Invoke(true);
    }

    /// <inheritdoc />
    protected override void BuildAdmStyles(StyleSheetBuilder css, in AdmThemeToken token)
    {
        css.Rule(".adm-radio")
           .FlexRow()
           .AlignCenter()
           .Gap(8f)
           .Padding(6f, 0f)
           .Background(new ColorRgba(0, 0, 0, 0))
           .BorderWidth(0f)
           .Color(token.ColorText)
           .FontSize(token.FontSizeBase);

        css.Rule(".adm-radio-block")
           .Width(CssLength.Percent(100f));

        css.Rule(".adm-radio-disabled")
           .Opacity(0.4f);

        css.Rule(".adm-radio-icon")
           .FlexRow()
           .JustifyCenter()
           .AlignCenter()
           .Width(22f)
           .Height(22f)
           .BorderRadius(11f)
           .Border(1f, token.ColorLight)
           .Background(token.ColorBackground);

        css.Rule(".adm-radio-icon-checked")
           .Background(token.ColorPrimary)
           .BorderColor(token.ColorPrimary);

        css.Rule(".adm-radio-label")
           .FontSize(token.FontSizeBase)
           .Color(token.ColorText);
    }

    /// <inheritdoc />
    protected override UiNode Render()
    {
        var scheduler = ReactiveScheduler.Current;
        _checkedSig = new Signal<bool>(_checked, scheduler);
        _disabledSig = new Signal<bool>(_disabled, scheduler);
        _blockSig = new Signal<bool>(_block, scheduler);
        _labelSig = new Signal<string?>(_label, scheduler);

        var root = Ui.Button()
            .Class("adm-radio")
            .ClassWhen("adm-radio-block", () => Block)
            .ClassWhen("adm-radio-disabled", () => Disabled)
            .StateWhen(ElementStateFlags.Disabled, () => Disabled)
            .StateWhen(ElementStateFlags.Checked, () => Checked)
            .OnClick(Select)
            .Children(b =>
            {
                b.Div("adm-radio-icon")
                 .ClassWhen("adm-radio-icon-checked", () => Checked)
                 .Children(icon =>
                 {
                     icon.If(
                         () => Checked,
                         () => Ui.Component(() => new AdmIcon { Name = AdmIconName.CheckOutline, Size = 14f, Color = ColorRgba.FromHex("#FFFFFF") }));
                 });
                b.If(() => !string.IsNullOrEmpty(Label), () => Ui.Text(() => Label).Class("adm-radio-label"));
                b.Slot();
            });

        return ConfigureRoot(
            root,
            defaultRole: SemanticsRole.RadioButton,
            defaultNameGetter: () => Label ?? Value,
            checkedGetter: () => Checked,
            enabledGetter: () => !Disabled);
    }

    /// <inheritdoc />
    protected override void OnUnmounting()
    {
        base.OnUnmounting();
        _checkedSig = null;
        _disabledSig = null;
        _blockSig = null;
        _labelSig = null;
    }
}

/// <summary>
/// Ant Design Mobile v5 RadioGroup managing single-selection across <see cref="AdmRadioOption"/> choices.
/// </summary>
public sealed class AdmRadioGroup : AdmComponentBase
{
    /// <summary>Scoped style key for <see cref="AdmRadioGroup"/>.</summary>
    public static readonly ComponentStyleKey ComponentKey = ComponentStyleKey.Register("WowUI.AntDesign.Mobile.AdmRadioGroup");

    private static readonly AdmRadioOption[] EmptyOptions = [];

    private IReadOnlyList<AdmRadioOption> _options = EmptyOptions;
    private Signal<IReadOnlyList<AdmRadioOption>>? _optionsSig;

    private string _value = string.Empty;
    private Signal<string>? _valueSig;

    private bool _disabled;
    private Signal<bool>? _disabledSig;

    /// <inheritdoc />
    public override ComponentStyleKey StyleKey => ComponentKey;

    /// <summary>Selectable radio options.</summary>
    public IReadOnlyList<AdmRadioOption> Options
    {
        get => _optionsSig is not null ? _optionsSig.Value : _options;
        set
        {
            var next = value ?? EmptyOptions;
            if (_optionsSig is not null) _optionsSig.Value = next;
            _options = next;
        }
    }

    /// <summary>Currently selected radio value.</summary>
    public string Value
    {
        get => _valueSig is not null ? _valueSig.Value : _value;
        set
        {
            var next = value ?? string.Empty;
            if (_valueSig is not null) _valueSig.Value = next;
            _value = next;
        }
    }

    /// <summary>Disables all radio buttons in the group.</summary>
    public bool Disabled
    {
        get => _disabledSig is not null ? _disabledSig.Value : _disabled;
        set
        {
            if (_disabledSig is not null) _disabledSig.Value = value;
            _disabled = value;
        }
    }

    /// <summary>Raised when <see cref="Value"/> changes.</summary>
    public Action<string>? OnChange { get; set; }

    /// <summary>Selects <paramref name="val"/> if enabled and raises <see cref="OnChange"/>.</summary>
    public void Select(string val)
    {
        if (Disabled || string.Equals(Value, val, StringComparison.Ordinal)) return;

        var opts = Options;
        for (var i = 0; i < opts.Count; i++)
        {
            if (string.Equals(opts[i].Value, val, StringComparison.Ordinal) && opts[i].Disabled)
            {
                return;
            }
        }

        Value = val;
        OnChange?.Invoke(val);
    }

    /// <inheritdoc />
    protected override void BuildAdmStyles(StyleSheetBuilder css, in AdmThemeToken token)
    {
        css.Rule(".adm-radio-group")
           .FlexColumn()
           .Gap(6f);
    }

    /// <inheritdoc />
    protected override UiNode Render()
    {
        var scheduler = ReactiveScheduler.Current;
        _optionsSig = new Signal<IReadOnlyList<AdmRadioOption>>(_options, scheduler);
        _valueSig = new Signal<string>(_value, scheduler);
        _disabledSig = new Signal<bool>(_disabled, scheduler);

        var root = Ui.Div("adm-radio-group", b =>
        {
            b.ForReactive(
                () => Options,
                opt => opt.Value,
                optSig => Ui.Component(() => new AdmRadio { Block = true })
                    .Bind(r =>
                    {
                        var o = optSig.Value;
                        r.Label = o.Label;
                        r.Value = o.Value;
                        r.Disabled = Disabled || o.Disabled;
                        r.Checked = string.Equals(Value, o.Value, StringComparison.Ordinal);
                        r.OnChange = _ => Select(o.Value);
                    }));
            b.Slot();
        });

        return ConfigureRoot(root, defaultRole: SemanticsRole.Group, defaultNameGetter: () => "RadioGroup", valueGetter: () => Value);
    }

    /// <inheritdoc />
    protected override void OnUnmounting()
    {
        base.OnUnmounting();
        _optionsSig = null;
        _valueSig = null;
        _disabledSig = null;
    }
}
