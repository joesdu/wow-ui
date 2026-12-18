using System.Globalization;
using WowUI.Controls;
using WowUI.Core;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.AntDesign.Mobile;

/// <summary>
/// Ant Design Mobile v5 multi-line TextArea backed by multiline <see cref="TextEditModel"/>,
/// configurable visible row count, <see cref="MaxLength"/> truncation, and character counter.
/// </summary>
public sealed class AdmTextArea : AdmComponentBase
{
    /// <summary>Scoped style key for <see cref="AdmTextArea"/>.</summary>
    public static readonly ComponentStyleKey ComponentKey = ComponentStyleKey.Register("WowUI.AntDesign.Mobile.AdmTextArea");

    private readonly TextEditModel _editModel = new(isMultiline: true);

    private string _value = string.Empty;
    private Signal<string>? _valueSig;

    private string? _placeholder;
    private Signal<string?>? _placeholderSig;

    private int _rows = 2;
    private Signal<int>? _rowsSig;

    private int? _maxLength;
    private Signal<int?>? _maxLengthSig;

    private bool _showCount;
    private Signal<bool>? _showCountSig;

    private bool _readOnly;
    private Signal<bool>? _readOnlySig;

    private bool _disabled;
    private Signal<bool>? _disabledSig;

    /// <inheritdoc />
    public override ComponentStyleKey StyleKey => ComponentKey;

    /// <summary>Underlying multiline <see cref="TextEditModel"/>.</summary>
    public TextEditModel EditModel => _editModel;

    /// <summary>Current multiline text value.</summary>
    public string Value
    {
        get => _valueSig is not null ? _valueSig.Value : _value;
        set
        {
            _editModel.MaxLength = MaxLength;
            _editModel.SetText(value ?? string.Empty);
            var normalized = _editModel.Text;
            if (_valueSig is not null) _valueSig.Value = normalized;
            _value = normalized;
        }
    }

    /// <summary>Placeholder hint displayed when empty.</summary>
    public string? Placeholder
    {
        get => _placeholderSig is not null ? _placeholderSig.Value : _placeholder;
        set
        {
            if (_placeholderSig is not null) _placeholderSig.Value = value;
            _placeholder = value;
        }
    }

    /// <summary>Visible row height multiplier (default <c>2</c>).</summary>
    public int Rows
    {
        get => _rowsSig is not null ? _rowsSig.Value : _rows;
        set
        {
            var clamped = Math.Max(1, value);
            if (_rowsSig is not null) _rowsSig.Value = clamped;
            _rows = clamped;
        }
    }

    /// <summary>Optional maximum UTF-16 length enforced on grapheme boundaries.</summary>
    public int? MaxLength
    {
        get => _maxLengthSig is not null ? _maxLengthSig.Value : _maxLength;
        set
        {
            if (_maxLengthSig is not null) _maxLengthSig.Value = value;
            _maxLength = value;
            _editModel.MaxLength = value;
        }
    }

    /// <summary>Displays a character counter beneath the input when true.</summary>
    public bool ShowCount
    {
        get => _showCountSig is not null ? _showCountSig.Value : _showCount;
        set
        {
            if (_showCountSig is not null) _showCountSig.Value = value;
            _showCount = value;
        }
    }

    /// <summary>Prevents interactive editing.</summary>
    public bool ReadOnly
    {
        get => _readOnlySig is not null ? _readOnlySig.Value : _readOnly;
        set
        {
            if (_readOnlySig is not null) _readOnlySig.Value = value;
            _readOnly = value;
            _editModel.IsReadOnly = value || Disabled;
        }
    }

    /// <summary>Disables interaction and dims content.</summary>
    public bool Disabled
    {
        get => _disabledSig is not null ? _disabledSig.Value : _disabled;
        set
        {
            if (_disabledSig is not null) _disabledSig.Value = value;
            _disabled = value;
            _editModel.IsReadOnly = value || ReadOnly;
        }
    }

    /// <summary>Raised whenever text changes interactively.</summary>
    public Action<string>? OnChange { get; set; }

    /// <summary>Formatted character counter label (e.g. <c>"12/100"</c> or <c>"12"</c>).</summary>
    public string CountText => MaxLength is int max
        ? string.Create(CultureInfo.InvariantCulture, $"{Value.Length}/{max}")
        : Value.Length.ToString(CultureInfo.InvariantCulture);

    /// <summary>Interactively updates text, respecting <see cref="ReadOnly"/>, <see cref="Disabled"/>, and <see cref="MaxLength"/>.</summary>
    public void SetText(string text)
    {
        if (Disabled || ReadOnly) return;
        var prev = Value;
        Value = text;
        if (!string.Equals(prev, Value, StringComparison.Ordinal))
        {
            OnChange?.Invoke(Value);
        }
    }

    /// <inheritdoc />
    protected override void BuildAdmStyles(StyleSheetBuilder css, in AdmThemeToken token)
    {
        css.Rule(".adm-text-area")
           .FlexColumn()
           .Width(CssLength.Percent(100f))
           .Gap(4f);

        css.Rule(".adm-text-area-disabled")
           .Opacity(0.4f);

        css.Rule(".adm-text-area-element")
           .Width(CssLength.Percent(100f))
           .Background(new ColorRgba(0, 0, 0, 0))
           .BorderWidth(0f)
           .Color(token.ColorText)
           .FontSize(token.FontSizeLG)
           .LineHeight(1.5f);

        css.Rule(".adm-text-area-placeholder")
           .Color(token.ColorLight)
           .FontSize(token.FontSizeLG);

        css.Rule(".adm-text-area-count")
           .FlexRow()
           .JustifyContent(2)
           .Color(token.ColorWeak)
           .FontSize(token.FontSizeMD);
    }

    /// <inheritdoc />
    protected override UiNode Render()
    {
        var scheduler = ReactiveScheduler.Current;
        _editModel.MaxLength = _maxLength;
        _editModel.IsReadOnly = _readOnly || _disabled;
        _editModel.SetText(_value);

        _valueSig = new Signal<string>(_editModel.Text, scheduler);
        _placeholderSig = new Signal<string?>(_placeholder, scheduler);
        _rowsSig = new Signal<int>(Math.Max(1, _rows), scheduler);
        _maxLengthSig = new Signal<int?>(_maxLength, scheduler);
        _showCountSig = new Signal<bool>(_showCount, scheduler);
        _readOnlySig = new Signal<bool>(_readOnly, scheduler);
        _disabledSig = new Signal<bool>(_disabled, scheduler);

        var root = Ui.Div("adm-text-area")
            .ClassWhen("adm-text-area-disabled", () => Disabled)
            .StateWhen(ElementStateFlags.Disabled, () => Disabled)
            .Children(b =>
            {
                b.Input(() => Value, SetText)
                 .Class("adm-text-area-element")
                 .StateWhen(ElementStateFlags.Disabled, () => Disabled)
                 .StyleWhen(s => s.Height(Math.Max(1, Rows) * 26f));

                b.If(
                    () => string.IsNullOrEmpty(Value) && !string.IsNullOrEmpty(Placeholder),
                    () => Ui.Text(() => Placeholder).Class("adm-text-area-placeholder"));

                b.If(
                    () => ShowCount,
                    () => Ui.Div("adm-text-area-count", c => c.Text(() => CountText)));
            });

        return ConfigureRoot(
            root,
            defaultRole: SemanticsRole.TextBox,
            defaultNameGetter: () => Placeholder ?? "TextArea",
            valueGetter: () => Value,
            enabledGetter: () => !Disabled);
    }

    /// <inheritdoc />
    protected override void OnUnmounting()
    {
        base.OnUnmounting();
        _valueSig = null;
        _placeholderSig = null;
        _rowsSig = null;
        _maxLengthSig = null;
        _showCountSig = null;
        _readOnlySig = null;
        _disabledSig = null;
    }
}
