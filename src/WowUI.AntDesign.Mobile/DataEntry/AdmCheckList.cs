using WowUI.Controls;
using WowUI.Core;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.AntDesign.Mobile;

/// <summary>
/// Checkable row descriptor inside <see cref="AdmCheckList"/>.
/// </summary>
public sealed class AdmCheckListItem : AdmComponentBase
{
    /// <summary>Scoped style key for <see cref="AdmCheckListItem"/>.</summary>
    public static readonly ComponentStyleKey ComponentKey = ComponentStyleKey.Register("WowUI.AntDesign.Mobile.AdmCheckListItem");

    /// <summary>Creates an empty <see cref="AdmCheckListItem"/>.</summary>
    public AdmCheckListItem()
    {
    }

    /// <summary>Creates a configured <see cref="AdmCheckListItem"/>.</summary>
    public AdmCheckListItem(string value, string title, string? description = null, bool disabled = false, bool readOnly = false)
    {
        Value = value ?? string.Empty;
        Title = title ?? string.Empty;
        Description = description;
        Disabled = disabled;
        ReadOnly = readOnly;
    }

    /// <inheritdoc />
    public override ComponentStyleKey StyleKey => ComponentKey;

    /// <summary>Selection value key.</summary>
    public string Value { get; set; } = string.Empty;

    /// <summary>Primary row label.</summary>
    public string Title { get; set; } = string.Empty;

    /// <summary>Optional subtitle description.</summary>
    public string? Description { get; set; }

    /// <summary>Disables toggling this item.</summary>
    public bool Disabled { get; set; }

    /// <summary>Prevents interactive toggling while keeping normal visual styling.</summary>
    public bool ReadOnly { get; set; }

    /// <summary>Whether this standalone item is checked.</summary>
    public bool Checked { get; set; }

    /// <summary>Optional click callback.</summary>
    public Action<string>? OnToggle { get; set; }

    /// <inheritdoc />
    protected override void BuildAdmStyles(StyleSheetBuilder css, in AdmThemeToken token)
    {
        css.Rule(".adm-check-list-standalone")
           .FlexRow()
           .JustifyContent(3)
           .AlignCenter()
           .Height(48f)
           .Padding(0f, 12f)
           .Background(token.ColorBackground)
           .Color(token.ColorText);
    }

    /// <inheritdoc />
    protected override UiNode Render()
    {
        var root = Ui.Button()
            .Class("adm-check-list-standalone")
            .StateWhen(ElementStateFlags.Disabled, () => Disabled)
            .StateWhen(ElementStateFlags.Checked, () => Checked)
            .OnClick(() =>
            {
                if (!Disabled && !ReadOnly) OnToggle?.Invoke(Value);
            })
            .Children(b =>
            {
                b.Text(Title);
                if (Checked)
                {
                    b.Component(() => new AdmIcon { Name = AdmIconName.CheckOutline, Size = 18f });
                }
            });

        return ConfigureRoot(root, defaultRole: SemanticsRole.ListItem, defaultNameGetter: () => Title, checkedGetter: () => Checked);
    }
}

/// <summary>
/// Ant Design Mobile v5 CheckList supporting single-select and multi-select checkable list rows.
/// </summary>
public sealed class AdmCheckList : AdmComponentBase
{
    /// <summary>Scoped style key for <see cref="AdmCheckList"/>.</summary>
    public static readonly ComponentStyleKey ComponentKey = ComponentStyleKey.Register("WowUI.AntDesign.Mobile.AdmCheckList");

    private static readonly AdmCheckListItem[] EmptyItems = [];

    private bool _multiple;
    private Signal<bool>? _multipleSig;

    private IReadOnlyList<string> _value = Array.Empty<string>();
    private Signal<IReadOnlyList<string>>? _valueSig;

    private IReadOnlyList<AdmCheckListItem> _items = EmptyItems;
    private Signal<IReadOnlyList<AdmCheckListItem>>? _itemsSig;

    private bool _disabled;
    private Signal<bool>? _disabledSig;

    private bool _readOnly;
    private Signal<bool>? _readOnlySig;

    /// <inheritdoc />
    public override ComponentStyleKey StyleKey => ComponentKey;

    /// <summary>When true, allows selecting multiple rows simultaneously; when false, behaves as single-select.</summary>
    public bool Multiple
    {
        get => _multipleSig is not null ? _multipleSig.Value : _multiple;
        set
        {
            if (_multipleSig is not null) _multipleSig.Value = value;
            _multiple = value;
        }
    }

    /// <summary>List of selected item values.</summary>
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

    /// <summary>Rows displayed in the check list.</summary>
    public IReadOnlyList<AdmCheckListItem> Items
    {
        get => _itemsSig is not null ? _itemsSig.Value : _items;
        set
        {
            var next = value ?? EmptyItems;
            if (_itemsSig is not null) _itemsSig.Value = next;
            _items = next;
        }
    }

    /// <summary>Disables all rows.</summary>
    public bool Disabled
    {
        get => _disabledSig is not null ? _disabledSig.Value : _disabled;
        set
        {
            if (_disabledSig is not null) _disabledSig.Value = value;
            _disabled = value;
        }
    }

    /// <summary>Prevents interactive selection changes.</summary>
    public bool ReadOnly
    {
        get => _readOnlySig is not null ? _readOnlySig.Value : _readOnly;
        set
        {
            if (_readOnlySig is not null) _readOnlySig.Value = value;
            _readOnly = value;
        }
    }

    /// <summary>Raised whenever <see cref="Value"/> changes.</summary>
    public Action<IReadOnlyList<string>>? OnChange { get; set; }

    /// <summary>Returns true when <paramref name="val"/> is currently selected.</summary>
    public bool IsSelected(string val)
    {
        var list = Value;
        for (var i = 0; i < list.Count; i++)
        {
            if (string.Equals(list[i], val, StringComparison.Ordinal))
            {
                return true;
            }
        }
        return false;
    }

    /// <summary>Toggles selection for <paramref name="itemValue"/>.</summary>
    public void Toggle(string itemValue)
    {
        if (Disabled || ReadOnly) return;

        var items = Items;
        for (var i = 0; i < items.Count; i++)
        {
            if (string.Equals(items[i].Value, itemValue, StringComparison.Ordinal) && (items[i].Disabled || items[i].ReadOnly))
            {
                return;
            }
        }

        var selected = IsSelected(itemValue);
        List<string> next;
        if (Multiple)
        {
            var current = Value;
            next = new List<string>(current.Count + 1);
            for (var i = 0; i < current.Count; i++)
            {
                if (!string.Equals(current[i], itemValue, StringComparison.Ordinal))
                {
                    next.Add(current[i]);
                }
            }
            if (!selected) next.Add(itemValue);
        }
        else
        {
            next = selected ? [] : [itemValue];
        }

        Value = next;
        OnChange?.Invoke(next);
    }

    /// <inheritdoc />
    protected override void BuildAdmStyles(StyleSheetBuilder css, in AdmThemeToken token)
    {
        css.Rule(".adm-check-list")
           .FlexColumn()
           .Width(CssLength.Percent(100f))
           .Background(token.ColorBackground);

        css.Rule(".adm-check-list-item")
           .FlexRow()
           .JustifyContent(3)
           .AlignCenter()
           .Height(48f)
           .Padding(0f, 12f)
           .Background(token.ColorBackground)
           .BorderWidth(token.HairlineWidth)
           .BorderColor(token.ColorBorder)
           .Color(token.ColorText);

        css.Rule(".adm-check-list-item-disabled")
           .Opacity(0.4f);

        css.Rule(".adm-check-list-item-main")
           .FlexColumn()
           .FlexGrow(1f)
           .Gap(2f);

        css.Rule(".adm-check-list-item-title")
           .FontSize(token.FontSizeBase)
           .Color(token.ColorText);

        css.Rule(".adm-check-list-item-desc")
           .FontSize(token.FontSizeSM)
           .Color(token.ColorWeak);

        css.Rule(".adm-check-list-check")
           .Color(token.ColorPrimary);
    }

    /// <inheritdoc />
    protected override UiNode Render()
    {
        var scheduler = ReactiveScheduler.Current;
        _multipleSig = new Signal<bool>(_multiple, scheduler);
        _valueSig = new Signal<IReadOnlyList<string>>(_value, scheduler);
        _itemsSig = new Signal<IReadOnlyList<AdmCheckListItem>>(_items, scheduler);
        _disabledSig = new Signal<bool>(_disabled, scheduler);
        _readOnlySig = new Signal<bool>(_readOnly, scheduler);

        var root = Ui.Div("adm-check-list", b =>
        {
            b.ForReactive(
                () => Items,
                item => item.Value,
                itemSig => Ui.Button()
                    .Class("adm-check-list-item")
                    .ClassWhen("adm-check-list-item-disabled", () => Disabled || itemSig.Value.Disabled)
                    .StateWhen(ElementStateFlags.Disabled, () => Disabled || itemSig.Value.Disabled)
                    .StateWhen(ElementStateFlags.Checked, () => IsSelected(itemSig.Value.Value))
                    .OnClick(() => Toggle(itemSig.Value.Value))
                    .Children(row =>
                    {
                        row.Div("adm-check-list-item-main", main =>
                        {
                            main.Text(() => itemSig.Value.Title).Class("adm-check-list-item-title");
                            main.If(
                                () => !string.IsNullOrEmpty(itemSig.Value.Description),
                                () => Ui.Text(() => itemSig.Value.Description).Class("adm-check-list-item-desc"));
                        });

                        row.If(
                            () => IsSelected(itemSig.Value.Value),
                            () => Ui.Div("adm-check-list-check", chk =>
                                chk.Component(() => new AdmIcon { Name = AdmIconName.CheckOutline, Size = 18f })));
                    }));
            b.Slot();
        });

        return ConfigureRoot(root, defaultRole: SemanticsRole.List, defaultNameGetter: () => "CheckList");
    }

    /// <inheritdoc />
    protected override void OnUnmounting()
    {
        base.OnUnmounting();
        _multipleSig = null;
        _valueSig = null;
        _itemsSig = null;
        _disabledSig = null;
        _readOnlySig = null;
    }
}
