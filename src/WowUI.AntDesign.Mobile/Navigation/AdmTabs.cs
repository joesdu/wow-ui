using WowUI.Controls;
using WowUI.Core;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.AntDesign.Mobile;

/// <summary>
/// Tab panel descriptor used by <see cref="AdmTabs"/>, <see cref="AdmCapsuleTabs"/>, and <see cref="AdmJumboTabs"/>.
/// </summary>
public sealed class AdmTabPane : AdmComponentBase
{
    /// <summary>Scoped style key for <see cref="AdmTabPane"/>.</summary>
    public static readonly ComponentStyleKey ComponentKey = ComponentStyleKey.Register("WowUI.AntDesign.Mobile.AdmTabPane");

    /// <summary>Creates an empty <see cref="AdmTabPane"/>.</summary>
    public AdmTabPane()
    {
    }

    /// <summary>Creates a configured <see cref="AdmTabPane"/> with optional description and declarative content factory.</summary>
    public AdmTabPane(
        string key,
        string title,
        string? description = null,
        bool disabled = false,
        Func<UiNode?>? contentFactory = null)
    {
        Key = key ?? string.Empty;
        Title = title ?? string.Empty;
        Description = description;
        Disabled = disabled;
        ContentFactory = contentFactory;
    }

    /// <inheritdoc />
    public override ComponentStyleKey StyleKey => ComponentKey;

    /// <summary>Unique identifier of this tab pane.</summary>
    public string Key { get; set; } = string.Empty;

    /// <summary>Display label rendered in the tab header.</summary>
    public string Title { get; set; } = string.Empty;

    /// <summary>Optional subtitle/description pill (consumed by <see cref="AdmJumboTabs"/>).</summary>
    public string? Description { get; set; }

    /// <summary>When true, disables switching to this tab.</summary>
    public bool Disabled { get; set; }

    /// <summary>Optional declarative content factory rendered when this pane is active.</summary>
    public Func<UiNode?>? ContentFactory { get; set; }

    /// <inheritdoc />
    protected override void BuildAdmStyles(StyleSheetBuilder css, in AdmThemeToken token)
    {
        css.Rule(".adm-tab-pane")
           .FlexColumn()
           .Padding(12f)
           .Color(token.ColorText);
    }

    /// <inheritdoc />
    protected override UiNode Render()
    {
        var root = Ui.Div("adm-tab-pane", b =>
        {
            if (ContentFactory is not null)
            {
                b.Add(ContentFactory());
            }
            b.Slot();
        });

        return ConfigureRoot(root, defaultRole: SemanticsRole.Group, defaultNameGetter: () => Title);
    }
}

/// <summary>
/// Ant Design Mobile v5 Tabs component with underline active indicator bar, reactive item list, and content area.
/// </summary>
public sealed class AdmTabs : AdmComponentBase
{
    /// <summary>Scoped style key for <see cref="AdmTabs"/>.</summary>
    public static readonly ComponentStyleKey ComponentKey = ComponentStyleKey.Register("WowUI.AntDesign.Mobile.AdmTabs");

    private static readonly AdmTabPane[] EmptyPanes = [];

    private string _activeKey = string.Empty;
    private Signal<string>? _activeKeySig;

    private IReadOnlyList<AdmTabPane> _items = EmptyPanes;
    private Signal<IReadOnlyList<AdmTabPane>>? _itemsSig;

    private bool _stretch = true;
    private Signal<bool>? _stretchSig;
    private readonly NodeRef _headerRef = new();

    /// <inheritdoc />
    public override ComponentStyleKey StyleKey => ComponentKey;

    /// <summary>Key of the currently active <see cref="AdmTabPane"/>.</summary>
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

    /// <summary>Collection of <see cref="AdmTabPane"/> definitions rendered as tab headers and content.</summary>
    public IReadOnlyList<AdmTabPane> Items
    {
        get => _itemsSig is not null ? _itemsSig.Value : _items;
        set
        {
            var next = value ?? EmptyPanes;
            if (_itemsSig is not null) _itemsSig.Value = next;
            _items = next;
        }
    }

    /// <summary>When true, tab header buttons stretch evenly across available width.</summary>
    public bool Stretch
    {
        get => _stretchSig is not null ? _stretchSig.Value : _stretch;
        set
        {
            if (_stretchSig is not null) _stretchSig.Value = value;
            _stretch = value;
        }
    }

    /// <summary>Callback raised when the active tab key changes.</summary>
    public Action<string>? OnChange { get; set; }

    /// <summary>Selects a non-disabled tab by <paramref name="key"/> and invokes <see cref="OnChange"/>.</summary>
    public void SelectTab(string key)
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
        css.Rule(".adm-tabs")
           .FlexColumn()
           .Width(CssLength.Percent(100f))
           .Background(token.ColorBackground);

        css.Rule(".adm-tabs-header")
           .FlexRow()
           .AlignCenter()
           .Width(CssLength.Percent(100f))
           .BorderWidth(token.HairlineWidth)
           .BorderColor(token.ColorBorder);

        css.Rule(".adm-tabs-tab")
           .FlexColumn()
           .JustifyCenter()
           .AlignCenter()
           .Height(token.TouchTargetMin)
           .Padding(0f, 12f)
           .Background(new ColorRgba(0, 0, 0, 0))
           .BorderWidth(0f)
           .Color(token.ColorText);

        css.Rule(".adm-tabs-tab-stretch")
           .FlexGrow(1f);

        css.Rule(".adm-tabs-tab-active")
           .Color(token.ColorPrimary)
           .FontWeight(600);

        css.Rule(".adm-tabs-tab-disabled")
           .Opacity(0.4f);

        css.Rule(".adm-tabs-indicator")
           .Height(2f)
           .Width(28f)
           .BorderRadius(1f)
           .Background(token.ColorPrimary)
           .Margin(4f, 0f);

        css.Rule(".adm-tabs-indicator-hidden")
           .Height(2f)
           .Width(28f)
           .Background(new ColorRgba(0, 0, 0, 0))
           .Margin(4f, 0f);

        css.Rule(".adm-tabs-content")
           .FlexColumn()
           .Padding(12f)
           .Color(token.ColorText);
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
        _itemsSig = new Signal<IReadOnlyList<AdmTabPane>>(_items, scheduler);
        _stretchSig = new Signal<bool>(_stretch, scheduler);

        var root = Ui.Div("adm-tabs", b =>
        {
            b.Div("adm-tabs-header", header =>
            {
                header.ForReactive(
                    () => Items,
                    pane => pane.Key,
                    paneSig =>
                    {
                        var btn = Ui.Button()
                            .Class("adm-tabs-tab")
                            .ClassWhen("adm-tabs-tab-stretch", () => Stretch)
                            .ClassWhen("adm-tabs-tab-active", () => string.Equals(ActiveKey, paneSig.Value.Key, StringComparison.Ordinal))
                            .ClassWhen("adm-tabs-tab-disabled", () => paneSig.Value.Disabled)
                            .StateWhen(ElementStateFlags.Disabled, () => paneSig.Value.Disabled)
                            .StateWhen(ElementStateFlags.Selected, () => string.Equals(ActiveKey, paneSig.Value.Key, StringComparison.Ordinal))
                            .OnClick(() => SelectTab(paneSig.Value.Key))
                            .Children(inner =>
                            {
                                inner.Text(() => paneSig.Value.Title);
                                inner.Div()
                                     .ClassWhen("adm-tabs-indicator", () => string.Equals(ActiveKey, paneSig.Value.Key, StringComparison.Ordinal))
                                     .ClassWhen("adm-tabs-indicator-hidden", () => !string.Equals(ActiveKey, paneSig.Value.Key, StringComparison.Ordinal));
                            });
                        return btn;
                    });
            }).Ref(_headerRef);

            b.Div("adm-tabs-content", content =>
            {
                content.Dynamic(() =>
                {
                    var key = ActiveKey;
                    var list = Items;
                    for (var i = 0; i < list.Count; i++)
                    {
                        if (string.Equals(list[i].Key, key, StringComparison.Ordinal))
                        {
                            return list[i].ContentFactory?.Invoke() ?? Ui.Empty;
                        }
                    }
                    return Ui.Empty;
                });
                content.Slot();
            });
        });

        return ConfigureRoot(root, defaultRole: SemanticsRole.Tab, defaultNameGetter: () => "Tabs");
    }

    /// <inheritdoc />
    protected override void OnRootMounted(NodeArena arena, NodeId rootNode, ref DisposableBag disposables)
    {
        disposables.Add(new ReactiveEffect(() =>
        {
            var items = Items;
            var activeKey = ActiveKey;
            var header = _headerRef.Current;
            if (header.IsNone || !arena.IsAlive(header))
            {
                return;
            }

            var idx = 0;
            var child = arena.GetTopology(header).FirstChild;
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
                            helpText: item.Description,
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
        _stretchSig = null;
    }
}
