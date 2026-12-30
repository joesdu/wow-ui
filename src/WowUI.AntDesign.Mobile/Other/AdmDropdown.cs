using WowUI.Controls;
using WowUI.Core;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.AntDesign.Mobile;

/// <summary>
/// Filter menu section descriptor consumed by <see cref="AdmDropdown"/>.
/// </summary>
public sealed class AdmDropdownItem : AdmComponentBase
{
    /// <summary>Scoped style key for <see cref="AdmDropdownItem"/>.</summary>
    public static readonly ComponentStyleKey ComponentKey = ComponentStyleKey.Register("WowUI.AntDesign.Mobile.AdmDropdownItem");

    /// <summary>Creates an empty <see cref="AdmDropdownItem"/>.</summary>
    public AdmDropdownItem()
    {
    }

    /// <summary>Creates a configured <see cref="AdmDropdownItem"/>.</summary>
    public AdmDropdownItem(string key, string title, Func<UiNode?>? contentFactory = null, bool disabled = false)
    {
        Key = key ?? string.Empty;
        Title = title ?? string.Empty;
        ContentFactory = contentFactory;
        Disabled = disabled;
    }

    /// <inheritdoc />
    public override ComponentStyleKey StyleKey => ComponentKey;

    /// <summary>Unique identifier of this dropdown menu item.</summary>
    public string Key { get; set; } = string.Empty;

    /// <summary>Header trigger label.</summary>
    public string Title { get; set; } = string.Empty;

    /// <summary>Disables opening this dropdown panel.</summary>
    public bool Disabled { get; set; }

    /// <summary>Optional declarative panel content factory.</summary>
    public Func<UiNode?>? ContentFactory { get; set; }

    /// <inheritdoc />
    protected override void BuildAdmStyles(StyleSheetBuilder css, in AdmThemeToken token)
    {
        css.Rule(".adm-dropdown-item")
           .FlexColumn()
           .Padding(12f)
           .Background(token.ColorBackground);
    }

    /// <inheritdoc />
    protected override UiNode Render()
    {
        var root = Ui.Div("adm-dropdown-item", b =>
        {
            if (ContentFactory is not null) b.Add(ContentFactory());
            b.Slot();
        });

        return ConfigureRoot(root, defaultRole: SemanticsRole.Group, defaultNameGetter: () => Title);
    }
}

/// <summary>
/// Ant Design Mobile v5 Dropdown filter bar with collapsible drop-down panels and imperative <see cref="Close"/>.
/// </summary>
public sealed class AdmDropdown : AdmComponentBase
{
    /// <summary>Scoped style key for <see cref="AdmDropdown"/>.</summary>
    public static readonly ComponentStyleKey ComponentKey = ComponentStyleKey.Register("WowUI.AntDesign.Mobile.AdmDropdown");

    private static readonly AdmDropdownItem[] EmptyItems = [];

    private string? _activeKey;
    private Signal<string?>? _activeKeySig;

    private IReadOnlyList<AdmDropdownItem> _items = EmptyItems;
    private Signal<IReadOnlyList<AdmDropdownItem>>? _itemsSig;

    /// <inheritdoc />
    public override ComponentStyleKey StyleKey => ComponentKey;

    /// <summary>Key of the currently open <see cref="AdmDropdownItem"/>, or <see langword="null"/> when closed.</summary>
    public string? ActiveKey
    {
        get => _activeKeySig is not null ? _activeKeySig.Value : _activeKey;
        set
        {
            if (_activeKeySig is not null) _activeKeySig.Value = value;
            _activeKey = value;
        }
    }

    /// <summary>Dropdown filter tabs.</summary>
    public IReadOnlyList<AdmDropdownItem> Items
    {
        get => _itemsSig is not null ? _itemsSig.Value : _items;
        set
        {
            var next = value ?? EmptyItems;
            if (_itemsSig is not null) _itemsSig.Value = next;
            _items = next;
        }
    }

    /// <summary>Raised whenever <see cref="ActiveKey"/> changes (receives <see langword="null"/> when closed).</summary>
    public Action<string?>? OnChange { get; set; }

    /// <summary>Opens the panel for <paramref name="key"/> or closes it if already active.</summary>
    public void Toggle(string key)
    {
        var list = Items;
        for (var i = 0; i < list.Count; i++)
        {
            if (string.Equals(list[i].Key, key, StringComparison.Ordinal) && list[i].Disabled)
            {
                return;
            }
        }

        var next = string.Equals(ActiveKey, key, StringComparison.Ordinal) ? null : key;
        ActiveKey = next;
        OnChange?.Invoke(next);
    }

    /// <summary>Closes any currently expanded dropdown panel.</summary>
    public void Close()
    {
        if (ActiveKey is null) return;
        ActiveKey = null;
        OnChange?.Invoke(null);
    }

    /// <inheritdoc />
    protected override void BuildAdmStyles(StyleSheetBuilder css, in AdmThemeToken token)
    {
        css.Rule(".adm-dropdown")
           .FlexColumn()
           .Width(CssLength.Percent(100f))
           .Background(token.ColorBackground);

        css.Rule(".adm-dropdown-nav")
           .FlexRow()
           .AlignCenter()
           .Width(CssLength.Percent(100f))
           .Height(token.TouchTargetMin)
           .BorderWidth(token.HairlineWidth)
           .BorderColor(token.ColorBorder);

        css.Rule(".adm-dropdown-nav-item")
           .FlexRow()
           .JustifyCenter()
           .AlignCenter()
           .FlexGrow(1f)
           .Gap(4f)
           .Height(token.TouchTargetMin)
           .Background(new ColorRgba(0, 0, 0, 0))
           .BorderWidth(0f)
           .Color(token.ColorText)
           .FontSize(token.FontSizeMD);

        css.Rule(".adm-dropdown-nav-item-active")
           .Color(token.ColorPrimary)
           .FontWeight(500);

        css.Rule(".adm-dropdown-nav-item-disabled")
           .Opacity(0.4f);

        css.Rule(".adm-dropdown-popup")
           .FlexColumn()
           .Width(CssLength.Percent(100f))
           .Padding(12f)
           .Background(token.ColorBackground)
           .BorderWidth(token.HairlineWidth)
           .BorderColor(token.ColorBorder);
    }

    /// <inheritdoc />
    protected override UiNode Render()
    {
        var scheduler = ReactiveScheduler.Current;
        _activeKeySig = new Signal<string?>(_activeKey, scheduler);
        _itemsSig = new Signal<IReadOnlyList<AdmDropdownItem>>(_items, scheduler);

        var root = Ui.Div("adm-dropdown", b =>
        {
            b.Div("adm-dropdown-nav", nav =>
            {
                nav.ForReactive(
                    () => Items,
                    it => it.Key,
                    itemSig => Ui.Button()
                        .Class("adm-dropdown-nav-item")
                        .ClassWhen("adm-dropdown-nav-item-active", () => string.Equals(ActiveKey, itemSig.Value.Key, StringComparison.Ordinal))
                        .ClassWhen("adm-dropdown-nav-item-disabled", () => itemSig.Value.Disabled)
                        .StateWhen(ElementStateFlags.Disabled, () => itemSig.Value.Disabled)
                        .OnClick(() => Toggle(itemSig.Value.Key))
                        .Children(btn =>
                        {
                            btn.Text(() => itemSig.Value.Title);
                            btn.Component(() => new AdmIcon { Size = 12f })
                               .Bind(ic => ic.Name = string.Equals(ActiveKey, itemSig.Value.Key, StringComparison.Ordinal)
                                   ? AdmIconName.UpOutline
                                   : AdmIconName.DownOutline);
                        }));
            });

            b.If(
                () => ActiveKey is not null,
                () => Ui.Div("adm-dropdown-popup", popup =>
                {
                    popup.Dynamic(() =>
                    {
                        var key = ActiveKey;
                        var list = Items;
                        for (var i = 0; i < list.Count; i++)
                        {
                            if (string.Equals(list[i].Key, key, StringComparison.Ordinal))
                            {
                                var item = list[i];
                                if (item.ContentFactory is not null)
                                {
                                    return item.ContentFactory() ?? Ui.Empty;
                                }
                                if (item.DefaultSlot is { } slot)
                                {
                                    return Ui.Component(() => new DropdownSlotHost(slot));
                                }
                                return Ui.Empty;
                            }
                        }
                        return Ui.Empty;
                    });
                }));
        });

        return ConfigureRoot(root, defaultRole: SemanticsRole.Group, defaultNameGetter: () => "Dropdown");
    }

    /// <inheritdoc />
    protected override void OnUnmounting()
    {
        base.OnUnmounting();
        _activeKeySig = null;
        _itemsSig = null;
    }

    private sealed class DropdownSlotHost(WowSlot slot) : WowComponent
    {
        protected override NodeId Build(ref ComponentMountContext ctx, ref DisposableBag disposables)
        {
            var host = ctx.CreateElement(ElementTag.Div, "adm-dropdown-slot");
            var childCtx = ctx.ForChildContainer();
            slot(ref childCtx, host, NodeId.None, ref disposables);
            return host;
        }
    }
}
