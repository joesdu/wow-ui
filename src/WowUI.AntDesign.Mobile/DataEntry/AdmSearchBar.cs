using WowUI.Controls;
using WowUI.Core;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.AntDesign.Mobile;

/// <summary>
/// Ant Design Mobile v5 SearchBar combining a rounded search box, magnifying glass icon, clear button,
/// and optional cancel action button.
/// </summary>
public sealed class AdmSearchBar : AdmComponentBase
{
    /// <summary>Scoped style key for <see cref="AdmSearchBar"/>.</summary>
    public static readonly ComponentStyleKey ComponentKey = ComponentStyleKey.Register("WowUI.AntDesign.Mobile.AdmSearchBar");

    private string _value = string.Empty;
    private Signal<string>? _valueSig;

    private string? _placeholder;
    private Signal<string?>? _placeholderSig;

    private bool _showCancelButton;
    private Signal<bool>? _showCancelButtonSig;

    private string? _cancelText;
    private Signal<string?>? _cancelTextSig;

    private bool _clearable = true;
    private Signal<bool>? _clearableSig;

    private int? _maxLength;

    /// <inheritdoc />
    public override ComponentStyleKey StyleKey => ComponentKey;

    /// <summary>Current search query string.</summary>
    public string Value
    {
        get => _valueSig is not null ? _valueSig.Value : _value;
        set
        {
            var next = value ?? string.Empty;
            if (_maxLength is int max && next.Length > max)
            {
                next = next[..max];
            }
            if (_valueSig is not null) _valueSig.Value = next;
            _value = next;
        }
    }

    /// <summary>Placeholder hint (defaults to localized search placeholder).</summary>
    public string? Placeholder
    {
        get => _placeholderSig is not null ? _placeholderSig.Value : _placeholder;
        set
        {
            if (_placeholderSig is not null) _placeholderSig.Value = value;
            _placeholder = value;
        }
    }

    /// <summary>Controls visibility of the trailing Cancel button.</summary>
    public bool ShowCancelButton
    {
        get => _showCancelButtonSig is not null ? _showCancelButtonSig.Value : _showCancelButton;
        set
        {
            if (_showCancelButtonSig is not null) _showCancelButtonSig.Value = value;
            _showCancelButton = value;
        }
    }

    /// <summary>Optional custom Cancel label (defaults to locale Cancel).</summary>
    public string? CancelText
    {
        get => _cancelTextSig is not null ? _cancelTextSig.Value : _cancelText;
        set
        {
            if (_cancelTextSig is not null) _cancelTextSig.Value = value;
            _cancelText = value;
        }
    }

    /// <summary>When true, displays a clear icon whenever <see cref="Value"/> is non-empty.</summary>
    public bool Clearable
    {
        get => _clearableSig is not null ? _clearableSig.Value : _clearable;
        set
        {
            if (_clearableSig is not null) _clearableSig.Value = value;
            _clearable = value;
        }
    }

    /// <summary>Optional maximum query length.</summary>
    public int? MaxLength { get => _maxLength; set => _maxLength = value; }

    /// <summary>Raised when the user submits the search query.</summary>
    public Action<string>? OnSearch { get; set; }

    /// <summary>Raised when the cancel button is tapped.</summary>
    public Action? OnCancel { get; set; }

    /// <summary>Raised whenever <see cref="Value"/> changes.</summary>
    public Action<string>? OnChange { get; set; }

    /// <summary>Raised when the query is cleared.</summary>
    public Action? OnClear { get; set; }

    /// <summary>Updates the query text and invokes <see cref="OnChange"/>.</summary>
    public void SetQuery(string query)
    {
        var next = query ?? string.Empty;
        if (string.Equals(Value, next, StringComparison.Ordinal)) return;
        Value = next;
        OnChange?.Invoke(Value);
    }

    /// <summary>Submits the current query to <see cref="OnSearch"/>.</summary>
    public void Search() => OnSearch?.Invoke(Value);

    /// <summary>Clears the query and raises <see cref="OnClear"/> and <see cref="OnChange"/>.</summary>
    public void Clear()
    {
        Value = string.Empty;
        OnChange?.Invoke(string.Empty);
        OnClear?.Invoke();
    }

    /// <summary>Clears the query and raises <see cref="OnCancel"/>.</summary>
    public void Cancel()
    {
        Value = string.Empty;
        OnChange?.Invoke(string.Empty);
        OnCancel?.Invoke();
    }

    /// <inheritdoc />
    protected override void BuildAdmStyles(StyleSheetBuilder css, in AdmThemeToken token)
    {
        css.Rule(".adm-search-bar")
           .FlexRow()
           .AlignCenter()
           .Width(CssLength.Percent(100f))
           .Gap(8f);

        css.Rule(".adm-search-bar-box")
           .FlexRow()
           .AlignCenter()
           .FlexGrow(1f)
           .Height(34f)
           .Padding(0f, 10f)
           .Gap(6f)
           .BorderRadius(token.RadiusS)
           .Background(token.ColorFillContent)
           .Color(token.ColorWeak);

        css.Rule(".adm-search-bar-cancel")
           .Background(new ColorRgba(0, 0, 0, 0))
           .BorderWidth(0f)
           .Padding(4f, 6f)
           .Color(token.ColorTextSecondary)
           .FontSize(token.FontSizeBase);
    }

    /// <inheritdoc />
    protected override UiNode Render()
    {
        var scheduler = ReactiveScheduler.Current;
        _valueSig = new Signal<string>(_value, scheduler);
        _placeholderSig = new Signal<string?>(_placeholder, scheduler);
        _showCancelButtonSig = new Signal<bool>(_showCancelButton, scheduler);
        _cancelTextSig = new Signal<string?>(_cancelText, scheduler);
        _clearableSig = new Signal<bool>(_clearable, scheduler);

        var root = Ui.Div("adm-search-bar", b =>
        {
            b.Div("adm-search-bar-box", box =>
            {
                box.Component(() => new AdmIcon { Name = AdmIconName.SearchOutline, Size = 16f });
                box.Component(() => new AdmInput())
                   .Bind(inp =>
                   {
                       inp.Value = Value;
                       inp.Placeholder = Placeholder ?? ResolvedConfig.Strings.SearchPlaceholder;
                       inp.Clearable = Clearable;
                       inp.MaxLength = MaxLength;
                       inp.OnChange = SetQuery;
                       inp.OnClear = () => OnClear?.Invoke();
                       inp.OnEnterPress = Search;
                   });
            });

            b.If(
                () => ShowCancelButton,
                () => Ui.Button(() => CancelText ?? ResolvedConfig.Strings.Cancel)
                    .Class("adm-search-bar-cancel")
                    .OnClick(Cancel));
        });

        return ConfigureRoot(root, defaultRole: SemanticsRole.Group, defaultNameGetter: () => Placeholder ?? ResolvedConfig.Strings.SearchPlaceholder);
    }

    /// <inheritdoc />
    protected override void OnUnmounting()
    {
        base.OnUnmounting();
        _valueSig = null;
        _placeholderSig = null;
        _showCancelButtonSig = null;
        _cancelTextSig = null;
        _clearableSig = null;
    }
}
