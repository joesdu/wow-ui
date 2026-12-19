using WowUI.Controls;
using WowUI.Core;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.AntDesign.Mobile;

/// <summary>
/// Ant Design Mobile v5 CapsuleTabs component rendering pill-shaped capsule tab headers with reactive selection.
/// </summary>
public sealed class AdmCapsuleTabs : AdmComponentBase
{
    /// <summary>Scoped style key for <see cref="AdmCapsuleTabs"/>.</summary>
    public static readonly ComponentStyleKey ComponentKey = ComponentStyleKey.Register("WowUI.AntDesign.Mobile.AdmCapsuleTabs");

    private static readonly AdmTabPane[] EmptyPanes = [];

    private string _activeKey = string.Empty;
    private Signal<string>? _activeKeySig;

    private IReadOnlyList<AdmTabPane> _items = EmptyPanes;
    private Signal<IReadOnlyList<AdmTabPane>>? _itemsSig;
    private readonly NodeRef _headerRef = new();

    /// <inheritdoc />
    public override ComponentStyleKey StyleKey => ComponentKey;

    /// <summary>Key of the active capsule tab.</summary>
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

    /// <summary>Tab items displayed as capsule pills.</summary>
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

    /// <summary>Raised when the active capsule tab changes.</summary>
    public Action<string>? OnChange { get; set; }

    /// <summary>Selects a non-disabled tab by <paramref name="key"/>.</summary>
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
        css.Rule(".adm-capsule-tabs")
           .FlexColumn()
           .Width(CssLength.Percent(100f))
           .Background(token.ColorBackground);

        css.Rule(".adm-capsule-tabs-header")
           .FlexRow()
           .AlignCenter()
           .Gap(8f)
           .Padding(8f, 12f);

        css.Rule(".adm-capsule-tab")
           .FlexRow()
           .JustifyCenter()
           .AlignCenter()
           .Height(34f)
           .Padding(0f, 16f)
           .BorderRadius(token.RadiusPill)
           .Background(token.ColorFillContent)
           .BorderWidth(0f)
           .Color(token.ColorText)
           .FontSize(token.FontSizeMD);

        css.Rule(".adm-capsule-tab-active")
           .Background(token.ColorPrimary)
           .Color(token.ColorWhite)
           .FontWeight(500);

        css.Rule(".adm-capsule-tab-disabled")
           .Opacity(0.4f);

        css.Rule(".adm-capsule-tabs-content")
           .FlexColumn()
           .Padding(12f);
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

        var root = Ui.Div("adm-capsule-tabs", b =>
        {
            b.Div("adm-capsule-tabs-header", header =>
            {
                header.ForReactive(
                    () => Items,
                    pane => pane.Key,
                    paneSig => Ui.Button(() => paneSig.Value.Title)
                        .Class("adm-capsule-tab")
                        .ClassWhen("adm-capsule-tab-active", () => string.Equals(ActiveKey, paneSig.Value.Key, StringComparison.Ordinal))
                        .ClassWhen("adm-capsule-tab-disabled", () => paneSig.Value.Disabled)
                        .StateWhen(ElementStateFlags.Disabled, () => paneSig.Value.Disabled)
                        .StateWhen(ElementStateFlags.Selected, () => string.Equals(ActiveKey, paneSig.Value.Key, StringComparison.Ordinal))
                        .OnClick(() => SelectTab(paneSig.Value.Key)));
            }).Ref(_headerRef);

            b.Div("adm-capsule-tabs-content", content =>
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

        return ConfigureRoot(root, defaultRole: SemanticsRole.Tab, defaultNameGetter: () => "CapsuleTabs");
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
    }
}
