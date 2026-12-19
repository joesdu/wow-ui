using WowUI.Controls;
using WowUI.Core;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.AntDesign.Mobile;

/// <summary>
/// Vertical category item descriptor for <see cref="AdmSideBar"/>.
/// </summary>
public sealed class AdmSideBarItem : AdmComponentBase
{
    /// <summary>Scoped style key for <see cref="AdmSideBarItem"/>.</summary>
    public static readonly ComponentStyleKey ComponentKey = ComponentStyleKey.Register("WowUI.AntDesign.Mobile.AdmSideBarItem");

    private bool _disabled;
    private Signal<bool>? _disabledSig;
    private bool _active;
    private Signal<bool>? _activeSig;

    /// <summary>Creates an empty <see cref="AdmSideBarItem"/>.</summary>
    public AdmSideBarItem()
    {
    }

    /// <summary>Creates a configured <see cref="AdmSideBarItem"/>.</summary>
    public AdmSideBarItem(string key, string title, string? badge = null, bool disabled = false)
    {
        Key = key ?? string.Empty;
        Title = title ?? string.Empty;
        Badge = badge;
        Disabled = disabled;
    }

    /// <inheritdoc />
    public override ComponentStyleKey StyleKey => ComponentKey;

    /// <summary>Unique identifier of this sidebar item.</summary>
    public string Key { get; set; } = string.Empty;

    /// <summary>Display label.</summary>
    public string Title { get; set; } = string.Empty;

    /// <summary>Optional badge label.</summary>
    public string? Badge { get; set; }

    /// <summary>When true, disables selection.</summary>
    public bool Disabled
    {
        get => _disabledSig is not null ? _disabledSig.Value : _disabled;
        set
        {
            if (_disabledSig is not null) _disabledSig.Value = value;
            _disabled = value;
        }
    }

    /// <summary>Whether this standalone sidebar item is active.</summary>
    public bool Active
    {
        get => _activeSig is not null ? _activeSig.Value : _active;
        set
        {
            if (_activeSig is not null) _activeSig.Value = value;
            _active = value;
        }
    }

    /// <summary>Optional click callback.</summary>
    public Action<string>? OnSelect { get; set; }

    /// <inheritdoc />
    protected override void BuildAdmStyles(StyleSheetBuilder css, in AdmThemeToken token)
    {
        css.Rule(".adm-sidebar-standalone-item")
           .FlexRow()
           .AlignCenter()
           .Height(48f)
           .Padding(0f, 12f)
           .Background(token.ColorBox)
           .Color(token.ColorText);
        css.Rule(".adm-sidebar-standalone-item-active")
           .Background(token.ColorBackground)
           .Color(token.ColorPrimary);
    }

    /// <inheritdoc />
    protected override UiNode Render()
    {
        var scheduler = ReactiveScheduler.Current;
        _disabledSig = new Signal<bool>(_disabled, scheduler);
        _activeSig = new Signal<bool>(_active, scheduler);

        var root = Ui.Button(Title)
            .Class("adm-sidebar-standalone-item")
            .ClassWhen("adm-sidebar-standalone-item-active", () => Active)
            .StateWhen(ElementStateFlags.Disabled, () => Disabled)
            .OnClick(() =>
            {
                if (!Disabled) OnSelect?.Invoke(Key);
            });

        return ConfigureRoot(
            root,
            defaultRole: SemanticsRole.TabItem,
            defaultNameGetter: () => Title,
            checkedGetter: () => Active,
            enabledGetter: () => !Disabled);
    }

    /// <inheritdoc />
    protected override void OnUnmounting()
    {
        base.OnUnmounting();
        _disabledSig = null;
        _activeSig = null;
    }
}

/// <summary>
/// Ant Design Mobile v5 SideBar vertical category navigation rail with active left indicator accent and badge support.
/// </summary>
public sealed class AdmSideBar : AdmComponentBase
{
    /// <summary>Scoped style key for <see cref="AdmSideBar"/>.</summary>
    public static readonly ComponentStyleKey ComponentKey = ComponentStyleKey.Register("WowUI.AntDesign.Mobile.AdmSideBar");

    private static readonly AdmSideBarItem[] EmptyItems = [];

    private string _activeKey = string.Empty;
    private Signal<string>? _activeKeySig;

    private IReadOnlyList<AdmSideBarItem> _items = EmptyItems;
    private Signal<IReadOnlyList<AdmSideBarItem>>? _itemsSig;

    private float _width = 118f;
    private Signal<float>? _widthSig;

    /// <inheritdoc />
    public override ComponentStyleKey StyleKey => ComponentKey;

    /// <summary>Key of the currently active sidebar category.</summary>
    public string ActiveKey
    {
        get => _activeKeySig is not null ? _activeKeySig.Value : _activeKey;
        set
        {
            var next = value ?? string.Empty;
            if (_activeKeySig is not null) _activeKeySig.Value = next;
            _activeKey = next;
        }
    }

    /// <summary>Vertical navigation items.</summary>
    public IReadOnlyList<AdmSideBarItem> Items
    {
        get => _itemsSig is not null ? _itemsSig.Value : _items;
        set
        {
            var next = value ?? EmptyItems;
            if (_itemsSig is not null) _itemsSig.Value = next;
            _items = next;
        }
    }

    /// <summary>Rail width in logical pixels (default <c>104</c>).</summary>
    public float Width
    {
        get => _widthSig is not null ? _widthSig.Value : _width;
        set
        {
            var safe = float.IsFinite(value) && value > 0f ? value : 118f;
            if (_widthSig is not null) _widthSig.Value = safe;
            _width = safe;
        }
    }

    /// <summary>Raised when the active sidebar key changes.</summary>
    public Action<string>? OnChange { get; set; }

    /// <summary>Selects a non-disabled item by <paramref name="key"/>.</summary>
    public void SelectItem(string key)
    {
        var list = Items;
        for (var i = 0; i < list.Count; i++)
        {
            if (string.Equals(list[i].Key, key, StringComparison.Ordinal) && list[i].Disabled)
            {
                return;
            }
        }

        if (string.Equals(ActiveKey, key, StringComparison.Ordinal))
        {
            return;
        }

        ActiveKey = key;
        OnChange?.Invoke(key);
    }

    /// <inheritdoc />
    protected override void BuildAdmStyles(StyleSheetBuilder css, in AdmThemeToken token)
    {
        css.Rule(".adm-side-bar")
           .FlexColumn()
           .Background(token.ColorBox);

        css.Rule(".adm-side-bar-item")
           .FlexRow()
           .AlignCenter()
           .Gap(4f)
           .Height(48f)
           .Padding(0f, 8f)
           .Background(token.ColorBox)
           .BorderWidth(0f)
           .Color(token.ColorText)
           .FontSize(token.FontSizeMD);

        css.Rule(".adm-side-bar-item-active")
           .Background(token.ColorBackground)
           .Color(token.ColorPrimary)
           .FontWeight(600);

        css.Rule(".adm-side-bar-item-disabled")
           .Opacity(0.4f);

        css.Rule(".adm-side-bar-bar")
           .Width(3f)
           .Height(20f)
           .BorderRadius(2f)
           .Background(token.ColorPrimary);

        css.Rule(".adm-side-bar-bar-hidden")
           .Width(3f)
           .Height(20f)
           .Background(new ColorRgba(0, 0, 0, 0));

        css.Rule(".adm-side-bar-badge")
           .Padding(0f, 5f)
           .Height(16f)
           .BorderRadius(8f)
           .Background(token.ColorDanger)
           .Color(token.ColorWhite)
           .FontSize(token.FontSizeXS);
    }

    /// <inheritdoc />
    protected override UiNode Render()
    {
        var scheduler = ReactiveScheduler.Current;
        var initialKey = !string.IsNullOrEmpty(_activeKey)
            ? _activeKey
            : (_items.Count > 0 ? _items[0].Key : string.Empty);
        _activeKey = initialKey;
        _activeKeySig = new Signal<string>(initialKey, scheduler);
        _itemsSig = new Signal<IReadOnlyList<AdmSideBarItem>>(_items, scheduler);
        _widthSig = new Signal<float>(_width, scheduler);

        var root = Ui.Div("adm-side-bar", b =>
        {
            b.ForReactive(
                () => Items,
                item => item.Key,
                itemSig => Ui.Button()
                    .Class("adm-side-bar-item")
                    .ClassWhen("adm-side-bar-item-active", () => string.Equals(ActiveKey, itemSig.Value.Key, StringComparison.Ordinal))
                    .ClassWhen("adm-side-bar-item-disabled", () => itemSig.Value.Disabled)
                    .StateWhen(ElementStateFlags.Disabled, () => itemSig.Value.Disabled)
                    .StateWhen(ElementStateFlags.Selected, () => string.Equals(ActiveKey, itemSig.Value.Key, StringComparison.Ordinal))
                    .OnClick(() => SelectItem(itemSig.Value.Key))
                    .Children(inner =>
                    {
                        inner.Div()
                             .ClassWhen("adm-side-bar-bar", () => string.Equals(ActiveKey, itemSig.Value.Key, StringComparison.Ordinal))
                             .ClassWhen("adm-side-bar-bar-hidden", () => !string.Equals(ActiveKey, itemSig.Value.Key, StringComparison.Ordinal));
                        inner.Text(() => itemSig.Value.Title);
                        inner.If(
                            () => !string.IsNullOrEmpty(itemSig.Value.Badge),
                            () => Ui.Text(() => itemSig.Value.Badge).Class("adm-side-bar-badge"));
                    }));
            b.Slot();
        })
        .StyleWhen(s => s.Width(Width));

        return ConfigureRoot(root, defaultRole: SemanticsRole.Tab, defaultNameGetter: () => "SideBar");
    }

    /// <inheritdoc />
    protected override void OnRootMounted(NodeArena arena, NodeId rootNode, ref DisposableBag disposables)
    {
        disposables.Add(new ReactiveEffect(() =>
        {
            var items = Items;
            var activeKey = ActiveKey;
            if (rootNode.IsNone || !arena.IsAlive(rootNode) || items.Count == 0)
            {
                return;
            }

            var idx = 0;
            var child = arena.GetTopology(rootNode).FirstChild;
            while (!child.IsNone)
            {
                if (arena.IsAlive(child) && arena.GetTag(child) == ElementTag.Button)
                {
                    if (idx < items.Count)
                    {
                        var item = items[idx];
                        var isActive = string.Equals(activeKey, item.Key, StringComparison.Ordinal);
                        SemanticsTree.SetSemantics(
                            arena,
                            child,
                            role: SemanticsRole.TabItem,
                            name: item.Title,
                            isEnabled: !item.Disabled,
                            isFocusable: !item.Disabled,
                            isChecked: isActive);
                    }
                    idx++;
                }
                child = arena.GetTopology(child).NextSibling;
            }
        }, ReactiveScheduler.Current));
    }

    /// <inheritdoc />
    protected override void OnUnmounting()
    {
        base.OnUnmounting();
        _activeKeySig = null;
        _itemsSig = null;
        _widthSig = null;
    }
}
