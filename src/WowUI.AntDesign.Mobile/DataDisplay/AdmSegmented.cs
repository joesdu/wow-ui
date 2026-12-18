using WowUI.Controls;
using WowUI.Core;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.AntDesign.Mobile;

/// <summary>Option descriptor for <see cref="AdmSegmented"/>.</summary>
public readonly record struct AdmSegmentedOption(string Value, string Label, bool Disabled = false);

/// <summary>
/// Ant Design Mobile v5 Segmented control for switching cleanly between mutually exclusive views or modes.
/// </summary>
public sealed class AdmSegmented : AdmComponentBase
{
    /// <summary>Scoped style key for <see cref="AdmSegmented"/>.</summary>
    public static readonly ComponentStyleKey ComponentKey = ComponentStyleKey.Register("WowUI.AntDesign.Mobile.AdmSegmented");

    private static readonly AdmSegmentedOption[] EmptyOptions = [];

    private IReadOnlyList<AdmSegmentedOption> _options = EmptyOptions;
    private Signal<IReadOnlyList<AdmSegmentedOption>>? _optionsSig;

    private string _value = string.Empty;
    private Signal<string>? _valueSig;

    private bool _block;
    private Signal<bool>? _blockSig;

    private bool _disabled;
    private Signal<bool>? _disabledSig;

    /// <inheritdoc />
    public override ComponentStyleKey StyleKey => ComponentKey;

    /// <summary>Ordered selectable segment options.</summary>
    public IReadOnlyList<AdmSegmentedOption> Options
    {
        get => _optionsSig is not null ? _optionsSig.Value : _options;
        set
        {
            var next = value ?? EmptyOptions;
            if (_optionsSig is not null) _optionsSig.Value = next;
            _options = next;
        }
    }

    /// <summary>Currently selected segment value.</summary>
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

    /// <summary>When true, expands to 100% container width with equal segment widths.</summary>
    public bool Block
    {
        get => _blockSig is not null ? _blockSig.Value : _block;
        set
        {
            if (_blockSig is not null) _blockSig.Value = value;
            _block = value;
        }
    }

    /// <summary>Disables all segments.</summary>
    public bool Disabled
    {
        get => _disabledSig is not null ? _disabledSig.Value : _disabled;
        set
        {
            if (_disabledSig is not null) _disabledSig.Value = value;
            _disabled = value;
        }
    }

    /// <summary>Raised when the selected segment value changes.</summary>
    public Action<string>? OnChange { get; set; }

    /// <summary>Selects a non-disabled segment by <paramref name="value"/>.</summary>
    public void Select(string value)
    {
        if (Disabled)
        {
            return;
        }

        var opts = Options;
        for (var i = 0; i < opts.Count; i++)
        {
            if (string.Equals(opts[i].Value, value, StringComparison.Ordinal) && opts[i].Disabled)
            {
                return;
            }
        }

        if (string.Equals(Value, value, StringComparison.Ordinal))
        {
            return;
        }

        Value = value;
        OnChange?.Invoke(value);
    }

    /// <inheritdoc />
    protected override void BuildAdmStyles(StyleSheetBuilder css, in AdmThemeToken token)
    {
        css.Rule(".adm-segmented")
           .FlexRow()
           .AlignCenter()
           .Padding(2f)
           .BorderRadius(token.RadiusS)
           .Background(token.ColorFillContent)
           .Gap(2f);

        css.Rule(".adm-segmented-block")
           .Width(CssLength.Percent(100f));

        css.Rule(".adm-segmented-item")
           .FlexRow()
           .JustifyCenter()
           .AlignCenter()
           .Height(30f)
           .Padding(0f, 12f)
           .BorderRadius(token.RadiusS)
           .Background(new ColorRgba(0, 0, 0, 0))
           .BorderWidth(0f)
           .Color(token.ColorTextSecondary)
           .FontSize(token.FontSizeMD);

        css.Rule(".adm-segmented-item-block")
           .FlexGrow(1f);

        css.Rule(".adm-segmented-item-selected")
           .Background(token.ColorBackground)
           .Color(token.ColorText)
           .FontWeight(500);

        css.Rule(".adm-segmented-item-disabled")
           .Opacity(0.4f);
    }

    /// <inheritdoc />
    protected override UiNode Render()
    {
        var scheduler = ReactiveScheduler.Current;
        var initial = !string.IsNullOrEmpty(_value)
            ? _value
            : (_options.Count > 0 ? _options[0].Value : string.Empty);
        _value = initial;
        _valueSig = new Signal<string>(initial, scheduler);
        _optionsSig = new Signal<IReadOnlyList<AdmSegmentedOption>>(_options, scheduler);
        _blockSig = new Signal<bool>(_block, scheduler);
        _disabledSig = new Signal<bool>(_disabled, scheduler);

        var root = Ui.Div("adm-segmented")
            .ClassWhen("adm-segmented-block", () => Block)
            .Children(b =>
            {
                b.ForReactive(
                    () => Options,
                    o => o.Value,
                    optSig => Ui.Button(() => optSig.Value.Label)
                        .Class("adm-segmented-item")
                        .ClassWhen("adm-segmented-item-block", () => Block)
                        .ClassWhen("adm-segmented-item-selected", () => string.Equals(Value, optSig.Value.Value, StringComparison.Ordinal))
                        .ClassWhen("adm-segmented-item-disabled", () => Disabled || optSig.Value.Disabled)
                        .StateWhen(ElementStateFlags.Disabled, () => Disabled || optSig.Value.Disabled)
                        .StateWhen(ElementStateFlags.Selected, () => string.Equals(Value, optSig.Value.Value, StringComparison.Ordinal))
                        .OnClick(() => Select(optSig.Value.Value)));
            });

        return ConfigureRoot(root, defaultRole: SemanticsRole.Tab, defaultNameGetter: () => "Segmented", valueGetter: () => Value);
    }

    /// <inheritdoc />
    protected override void OnUnmounting()
    {
        base.OnUnmounting();
        _optionsSig = null;
        _valueSig = null;
        _blockSig = null;
        _disabledSig = null;
    }
}
