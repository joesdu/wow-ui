using WowUI.Controls;
using WowUI.Core;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.AntDesign.Mobile;

/// <summary>Option descriptor for <see cref="AdmCheckboxGroup"/>.</summary>
public readonly record struct AdmCheckboxOption(string Value, string Label, bool Disabled = false);

/// <summary>
/// Ant Design Mobile v5 Checkbox control with circular touch-friendly check indicator, indeterminate state,
/// block layout mode, and <see cref="SemanticsRole.CheckBox"/> accessibility.
/// </summary>
public sealed class AdmCheckbox : AdmComponentBase
{
    /// <summary>Scoped style key for <see cref="AdmCheckbox"/>.</summary>
    public static readonly ComponentStyleKey ComponentKey = ComponentStyleKey.Register("WowUI.AntDesign.Mobile.AdmCheckbox");

    private bool _checked;
    private Signal<bool>? _checkedSig;

    private bool _indeterminate;
    private Signal<bool>? _indeterminateSig;

    private bool _disabled;
    private Signal<bool>? _disabledSig;

    private bool _block;
    private Signal<bool>? _blockSig;

    private string? _label;
    private Signal<string?>? _labelSig;

    /// <inheritdoc />
    public override ComponentStyleKey StyleKey => ComponentKey;

    /// <summary>Current checked state.</summary>
    public bool Checked
    {
        get => _checkedSig is not null ? _checkedSig.Value : _checked;
        set
        {
            if (_checkedSig is not null) _checkedSig.Value = value;
            _checked = value;
        }
    }

    /// <summary>Visual indeterminate state (displays a minus bar inside the checkbox circle).</summary>
    public bool Indeterminate
    {
        get => _indeterminateSig is not null ? _indeterminateSig.Value : _indeterminate;
        set
        {
            if (_indeterminateSig is not null) _indeterminateSig.Value = value;
            _indeterminate = value;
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

    /// <summary>Optional label text next to the check circle.</summary>
    public string? Label
    {
        get => _labelSig is not null ? _labelSig.Value : _label;
        set
        {
            if (_labelSig is not null) _labelSig.Value = value;
            _label = value;
        }
    }

    /// <summary>Optional option value associated with this checkbox.</summary>
    public string Value { get; set; } = string.Empty;

    /// <summary>Raised when <see cref="Checked"/> toggles.</summary>
    public Action<bool>? OnChange { get; set; }

    /// <summary>Toggles <see cref="Checked"/> when enabled and raises <see cref="OnChange"/>.</summary>
    public void Toggle()
    {
        if (Disabled) return;
        var next = !Checked;
        Indeterminate = false;
        Checked = next;
        OnChange?.Invoke(next);
    }

    /// <inheritdoc />
    protected override void BuildAdmStyles(StyleSheetBuilder css, in AdmThemeToken token)
    {
        css.Rule(".adm-checkbox")
           .FlexRow()
           .AlignCenter()
           .Gap(8f)
           .Padding(6f, 0f)
           .Background(new ColorRgba(0, 0, 0, 0))
           .BorderWidth(0f)
           .Color(token.ColorText)
           .FontSize(token.FontSizeBase);

        css.Rule(".adm-checkbox-block")
           .Width(CssLength.Percent(100f));

        css.Rule(".adm-checkbox-disabled")
           .Opacity(0.4f);

        css.Rule(".adm-checkbox-icon")
           .FlexRow()
           .JustifyCenter()
           .AlignCenter()
           .Width(22f)
           .Height(22f)
           .BorderRadius(11f)
           .Border(1f, token.ColorLight)
           .Background(token.ColorBackground)
           .Color(token.ColorWhite);

        css.Rule(".adm-checkbox-icon-checked")
           .Background(token.ColorPrimary)
           .BorderColor(token.ColorPrimary);

        css.Rule(".adm-checkbox-label")
           .FontSize(token.FontSizeBase)
           .Color(token.ColorText);
    }

    /// <inheritdoc />
    protected override UiNode Render()
    {
        var scheduler = ReactiveScheduler.Current;
        _checkedSig = new Signal<bool>(_checked, scheduler);
        _indeterminateSig = new Signal<bool>(_indeterminate, scheduler);
        _disabledSig = new Signal<bool>(_disabled, scheduler);
        _blockSig = new Signal<bool>(_block, scheduler);
        _labelSig = new Signal<string?>(_label, scheduler);

        var root = Ui.Button()
            .Class("adm-checkbox")
            .ClassWhen("adm-checkbox-block", () => Block)
            .ClassWhen("adm-checkbox-disabled", () => Disabled)
            .StateWhen(ElementStateFlags.Disabled, () => Disabled)
            .StateWhen(ElementStateFlags.Checked, () => Checked)
            .OnClick(Toggle)
            .Children(b =>
            {
                b.Div("adm-checkbox-icon")
                 .ClassWhen("adm-checkbox-icon-checked", () => Checked || Indeterminate)
                 .Children(icon =>
                 {
                     icon.If(
                         () => Indeterminate,
                         () => Ui.Component(() => new AdmIcon { Name = AdmIconName.MinusOutline, Size = 14f, Color = ColorRgba.FromHex("#FFFFFF") }),
                         () => Ui.If(
                             () => Checked,
                             () => Ui.Component(() => new AdmIcon { Name = AdmIconName.CheckOutline, Size = 14f, Color = ColorRgba.FromHex("#FFFFFF") })));
                 });

                b.If(() => !string.IsNullOrEmpty(Label), () => Ui.Text(() => Label).Class("adm-checkbox-label"));
                b.Slot();
            });

        return ConfigureRoot(
            root,
            defaultRole: SemanticsRole.CheckBox,
            defaultNameGetter: () => Label ?? Value,
            checkedGetter: () => Checked,
            enabledGetter: () => !Disabled);
    }

    /// <inheritdoc />
    protected override void OnUnmounting()
    {
        base.OnUnmounting();
        _checkedSig = null;
        _indeterminateSig = null;
        _disabledSig = null;
        _blockSig = null;
        _labelSig = null;
    }
}

/// <summary>
/// Ant Design Mobile v5 CheckboxGroup managing a multi-select set of <see cref="AdmCheckboxOption"/> values.
/// </summary>
public sealed class AdmCheckboxGroup : AdmComponentBase
{
    /// <summary>Scoped style key for <see cref="AdmCheckboxGroup"/>.</summary>
    public static readonly ComponentStyleKey ComponentKey = ComponentStyleKey.Register("WowUI.AntDesign.Mobile.AdmCheckboxGroup");

    private static readonly AdmCheckboxOption[] EmptyOptions = [];

    private IReadOnlyList<AdmCheckboxOption> _options = EmptyOptions;
    private Signal<IReadOnlyList<AdmCheckboxOption>>? _optionsSig;

    private IReadOnlyList<string> _value = Array.Empty<string>();
    private Signal<IReadOnlyList<string>>? _valueSig;

    private bool _disabled;
    private Signal<bool>? _disabledSig;

    /// <inheritdoc />
    public override ComponentStyleKey StyleKey => ComponentKey;

    /// <summary>Available checkbox options.</summary>
    public IReadOnlyList<AdmCheckboxOption> Options
    {
        get => _optionsSig is not null ? _optionsSig.Value : _options;
        set
        {
            var next = value ?? EmptyOptions;
            if (_optionsSig is not null) _optionsSig.Value = next;
            _options = next;
        }
    }

    /// <summary>Currently checked option values.</summary>
    public IReadOnlyList<string> Value
    {
        get => _valueSig is not null ? _valueSig.Value : _value;
        set
        {
            var next = value ?? Array.Empty<string>();
            if (_valueSig is not null) _valueSig.Value = next;
            _value = next;
        }
    }

    /// <summary>Disables all checkboxes in the group.</summary>
    public bool Disabled
    {
        get => _disabledSig is not null ? _disabledSig.Value : _disabled;
        set
        {
            if (_disabledSig is not null) _disabledSig.Value = value;
            _disabled = value;
        }
    }

    /// <summary>Raised whenever the selected values change.</summary>
    public Action<IReadOnlyList<string>>? OnChange { get; set; }

    /// <summary>Returns true when <paramref name="val"/> is currently checked.</summary>
    public bool IsChecked(string val)
    {
        var current = Value;
        for (var i = 0; i < current.Count; i++)
        {
            if (string.Equals(current[i], val, StringComparison.Ordinal)) return true;
        }
        return false;
    }

    /// <summary>Toggles <paramref name="val"/> within <see cref="Value"/>.</summary>
    public void Toggle(string val)
    {
        if (Disabled) return;

        var current = Value;
        var exists = IsChecked(val);
        var next = new List<string>(current.Count + 1);
        for (var i = 0; i < current.Count; i++)
        {
            if (!string.Equals(current[i], val, StringComparison.Ordinal))
            {
                next.Add(current[i]);
            }
        }
        if (!exists) next.Add(val);

        Value = next;
        OnChange?.Invoke(next);
    }

    /// <inheritdoc />
    protected override void BuildAdmStyles(StyleSheetBuilder css, in AdmThemeToken token)
    {
        css.Rule(".adm-checkbox-group")
           .FlexColumn()
           .Gap(6f);
    }

    /// <inheritdoc />
    protected override UiNode Render()
    {
        var scheduler = ReactiveScheduler.Current;
        _optionsSig = new Signal<IReadOnlyList<AdmCheckboxOption>>(_options, scheduler);
        _valueSig = new Signal<IReadOnlyList<string>>(_value, scheduler);
        _disabledSig = new Signal<bool>(_disabled, scheduler);

        var root = Ui.Div("adm-checkbox-group", b =>
        {
            b.ForReactive(
                () => Options,
                opt => opt.Value,
                optSig => Ui.Component(() => new AdmCheckbox { Block = true })
                    .Bind(cb =>
                    {
                        var o = optSig.Value;
                        cb.Label = o.Label;
                        cb.Value = o.Value;
                        cb.Disabled = Disabled || o.Disabled;
                        cb.Checked = IsChecked(o.Value);
                        cb.OnChange = _ => Toggle(o.Value);
                    }));
            b.Slot();
        });

        return ConfigureRoot(root, defaultRole: SemanticsRole.Group, defaultNameGetter: () => "CheckboxGroup");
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
