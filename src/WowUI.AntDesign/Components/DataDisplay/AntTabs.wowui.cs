using WowUI.Controls;
using WowUI.Core;
using WowUI.Layout;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.AntDesign;

/// <summary>Visual presentation style of <see cref="AntTabs"/>.</summary>
public enum AntTabType : byte
{
    /// <summary>Standard underline tabs with an active ink indicator bar.</summary>
    Line = 0,
    /// <summary>Bordered card-like tab headers.</summary>
    Card = 1
}

/// <summary>Descriptor for a single tab header and pane inside <see cref="AntTabs"/>.</summary>
public sealed class AntTabItem
{
    /// <summary>Unique identifier selecting this tab.</summary>
    public required string Key { get; init; }

    /// <summary>Display label rendered in the tab header.</summary>
    public required string Label { get; init; }

    /// <summary>Whether this tab cannot be selected by pointer or keyboard.</summary>
    public bool Disabled { get; init; }

    /// <summary>Optional custom slot delegate rendered inside the tab pane.</summary>
    public WowSlot? Content { get; init; }

    /// <summary>Convenience plain text rendered inside the tab pane when <see cref="Content"/> is not supplied.</summary>
    public string? ContentText { get; init; }
}

/// <summary>
/// Ant Design v5 CSS-in-C# style generator for <see cref="AntTabs"/>.
/// </summary>
public static class TabsStyles
{
    /// <summary>Registered component style scope key for <see cref="AntTabs"/>.</summary>
    public static readonly ComponentStyleKey StyleKey = ComponentStyleKey.Register("AntTabs");

    public static readonly ushort ClassTabs = CssAtomRegistry.Intern("ant-tabs");
    public static readonly ushort ClassLine = CssAtomRegistry.Intern("ant-tabs-line");
    public static readonly ushort ClassCard = CssAtomRegistry.Intern("ant-tabs-card");
    public static readonly ushort ClassNav = CssAtomRegistry.Intern("ant-tabs-nav");
    public static readonly ushort ClassNavList = CssAtomRegistry.Intern("ant-tabs-nav-list");
    public static readonly ushort ClassNavDivider = CssAtomRegistry.Intern("ant-tabs-nav-divider");
    public static readonly ushort ClassTab = CssAtomRegistry.Intern("ant-tabs-tab");
    public static readonly ushort ClassTabActive = CssAtomRegistry.Intern("ant-tabs-tab-active");
    public static readonly ushort ClassTabDisabled = CssAtomRegistry.Intern("ant-tabs-tab-disabled");
    public static readonly ushort ClassTabBtn = CssAtomRegistry.Intern("ant-tabs-tab-btn");
    public static readonly ushort ClassInkBar = CssAtomRegistry.Intern("ant-tabs-ink-bar");
    public static readonly ushort ClassInkBarActive = CssAtomRegistry.Intern("ant-tabs-ink-bar-active");
    public static readonly ushort ClassContentHolder = CssAtomRegistry.Intern("ant-tabs-content-holder");
    public static readonly ushort ClassTabPane = CssAtomRegistry.Intern("ant-tabs-tabpane");
    public static readonly ushort ClassTabPaneActive = CssAtomRegistry.Intern("ant-tabs-tabpane-active");
    public static readonly ushort ClassTabPaneHidden = CssAtomRegistry.Intern("ant-tabs-tabpane-hidden");

    private static readonly StyleSelector SelCardNavList = StyleSelector.Parse(".ant-tabs-card .ant-tabs-nav-list");
    private static readonly StyleSelector SelCardTab = StyleSelector.Parse(".ant-tabs-card .ant-tabs-tab");
    private static readonly StyleSelector SelCardTabActive = StyleSelector.Parse(".ant-tabs-card .ant-tabs-tab-active");
    private static readonly StyleSelector SelCardTabBtn = StyleSelector.Parse(".ant-tabs-card .ant-tabs-tab-btn");
    private static readonly StyleSelector SelCardInkBar = StyleSelector.Parse(".ant-tabs-card .ant-tabs-ink-bar");
    private static readonly StyleSelector SelActiveTabBtn = StyleSelector.Parse(".ant-tabs-tab-active .ant-tabs-tab-btn");
    private static readonly StyleSelector SelDisabledTabBtn = StyleSelector.Parse(".ant-tabs-tab-disabled .ant-tabs-tab-btn");

    /// <summary>Generates a scoped Ant Design v5 stylesheet for <see cref="AntTabs"/>.</summary>
    public static ResolvedStyleSheet Generate(in TabsToken token)
    {
        var t = token;
        var css = new StyleSheetBuilder(StyleKey.ScopeId);

        css.Rule(ClassTabs)
            .FlexColumn()
            .Color(t.Alias.ColorText)
            .FontSize(t.Alias.FontSize)
            .LineHeight(t.Alias.LineHeight);

        css.Rule(ClassNav)
            .FlexColumn()
            .Margin(new CssEdgeInsets(CssLength.Zero, CssLength.Zero, CssLength.Px(t.HorizontalMarginBottom), CssLength.Zero));

        css.Rule(ClassNavList)
            .FlexRow()
            .AlignCenter()
            .Gap(t.HorizontalItemGutter);

        css.Rule(SelCardNavList)
            .Gap(t.CardGutter);

        css.Rule(ClassNavDivider)
            .Height(t.Alias.LineWidth)
            .Background(t.Alias.ColorBorderSecondary);

        css.Rule(ClassTab)
            .FlexColumn()
            .Color(t.ItemColor)
            .FontSize(t.TitleFontSize);

        css.Rule(ClassTabBtn)
            .FlexRow()
            .JustifyCenter()
            .AlignCenter()
            .Padding(t.HorizontalItemPaddingVertical, 0f)
            .Background(ColorRgba.FromPacked(0))
            .Color(t.ItemColor)
            .FontSize(t.TitleFontSize)
            .When(ElementStateFlags.Hover, r => r.Color(t.ItemHoverColor))
            .When(ElementStateFlags.Active, r => r.Color(t.ItemActiveColor))
            .When(ElementStateFlags.Disabled, r => r.Color(t.Alias.ColorTextDisabled));

        css.Rule(SelActiveTabBtn)
            .Color(t.ItemSelectedColor)
            .FontWeight(t.Alias.FontWeightStrong);

        css.Rule(SelDisabledTabBtn)
            .Color(t.Alias.ColorTextDisabled);

        css.Rule(ClassInkBar)
            .Height(t.InkBarThickness)
            .Background(ColorRgba.FromPacked(0));

        css.Rule(ClassInkBar, ClassInkBarActive)
            .Background(t.InkBarColor);

        css.Rule(SelCardTab)
            .Background(t.CardBg)
            .Border(t.Alias.LineWidth, t.Alias.ColorBorderSecondary)
            .BorderRadius(t.Alias.BorderRadiusLG)
            .Height(t.CardHeight)
            .JustifyCenter();

        css.Rule(SelCardTabBtn)
            .Padding(t.CardPaddingVertical, t.CardPaddingHorizontal);

        css.Rule(SelCardTabActive)
            .Background(t.Alias.ColorBgContainer)
            .BorderColor(t.Alias.ColorBorderSecondary)
            .Color(t.ItemSelectedColor);

        css.Rule(SelCardInkBar)
            .Height(0f)
            .Background(ColorRgba.FromPacked(0));

        css.Rule(ClassContentHolder)
            .FlexColumn();

        css.Rule(ClassTabPane)
            .FlexColumn();

        css.Rule(ClassTabPane, ClassTabPaneHidden)
            .Width(0f)
            .Height(0f)
            .Padding(0f)
            .Margin(0f)
            .BorderWidth(0f)
            .Opacity(0f);

        return css.Build();
    }
}

/// <summary>
/// Ant Design v5 Tabs supporting <see cref="AntTabType.Line"/> and <see cref="AntTabType.Card"/> styles,
/// active ink indicator bar, keyboard Left/Right/Home/End navigation, and lazy destroy vs. keep-alive pane lifecycle
/// via <see cref="DestroyInactiveTabPane"/>.
/// </summary>
/// <summary>Position of tab bar inside <see cref="AntTabs"/>.</summary>
public enum AntTabPosition : byte
{
    Top = 0,
    Bottom = 1,
    Left = 2,
    Right = 3
}

public sealed partial class AntTabs : IAntdThemedComponent
{
    private sealed class KeepAlivePaneEntry(NodeId paneNode) : IDisposable
    {
        public NodeId PaneNode { get; } = paneNode;
        public DisposableBag Disposables;

        public void Dispose() => Disposables.Dispose();
    }

    private AntTabType _tabType = AntTabType.Line;
    private string? _activeKey;
    private IReadOnlyList<AntTabItem> _items = [];
    private bool _destroyInactiveTabPane;

    private Signal<AntTabType>? _tabTypeSignal;
    private Signal<string?>? _activeKeySignal;
    private Signal<IReadOnlyList<AntTabItem>>? _itemsSignal;
    private Signal<bool>? _destroyInactiveSignal;

    private readonly Dictionary<string, NodeId> _headerNodes = [with(StringComparer.Ordinal)];
    private readonly Dictionary<string, NodeId> _inkBarNodes = [with(StringComparer.Ordinal)];
    private readonly Dictionary<string, NodeId> _paneNodes = [with(StringComparer.Ordinal)];
    private readonly Dictionary<string, Signal<AntTabItem>> _tabItemSignals = [with(StringComparer.Ordinal)];

    private NodeArena? _mountedArena;
    private NodeId _navListNode = NodeId.None;
    private ReactiveEffect? _ambientThemeEffect;

    /// <summary>Position of the tab bar (<c>Top</c>, <c>Bottom</c>, <c>Left</c>, <c>Right</c>).</summary>
    public AntTabPosition TabPosition
    {
        get;
        set
        {
            if (field == value) return;
            field = value;
            SyncTabLayout();
        }
    } = AntTabPosition.Top;

    /// <summary>Centers tab headers horizontally when <see langword="true"/>.</summary>
    public bool Centered
    {
        get;
        set
        {
            if (field == value) return;
            field = value;
            SyncTabLayout();
        }
    }

    /// <summary>Most recently applied scoped stylesheet.</summary>
    public ResolvedStyleSheet? ActiveStyleSheet { get; private set; }

    /// <summary>Tab header navigation container node.</summary>
    public NodeId NavNode { get; private set; } = NodeId.None;

    /// <summary>Tab pane content holder node.</summary>
    public NodeId ContentHolderNode { get; private set; } = NodeId.None;

    /// <summary>Currently active tab pane node, or <see cref="NodeId.None"/> if no tab is active.</summary>
    public NodeId ActivePaneNode
    {
        get
        {
            var key = ResolveEffectiveActiveKey(_itemsSignal?.Peek() ?? _items, _activeKeySignal?.Peek() ?? _activeKey);
            return key is not null && _paneNodes.TryGetValue(key, out var node) ? node : NodeId.None;
        }
    }

    /// <summary>Visual style variant (<see cref="AntTabType.Line"/> or <see cref="AntTabType.Card"/>).</summary>
    public AntTabType TabType
    {
        get => _tabTypeSignal is not null ? _tabTypeSignal.Value : _tabType;
        set
        {
            _tabType = value;
            if (_tabTypeSignal is not null)
            {
                _tabTypeSignal.Value = value;
            }
        }
    }

    /// <summary>Currently active tab key. Defaults to the first non-disabled tab when null or unmatched.</summary>
    public string? ActiveKey
    {
        get => _activeKeySignal is not null ? _activeKeySignal.Value : _activeKey;
        set
        {
            _activeKey = value;
            if (_activeKeySignal is not null)
            {
                _activeKeySignal.Value = value;
            }
        }
    }

    /// <summary>Ordered tab item definitions.</summary>
    public IReadOnlyList<AntTabItem> Items
    {
        get => _itemsSignal is not null ? _itemsSignal.Value : _items;
        set
        {
            ArgumentNullException.ThrowIfNull(value);
            _items = value;
            if (_itemsSignal is not null)
            {
                _itemsSignal.Value = value;
            }
        }
    }

    /// <summary>
    /// When <see langword="true"/>, inactive tab panes are destroyed immediately on switch (lazy unmount/remount).
    /// When <see langword="false"/> (default), visited tab panes remain mounted and hidden in keep-alive mode.
    /// </summary>
    public bool DestroyInactiveTabPane
    {
        get => _destroyInactiveSignal is not null ? _destroyInactiveSignal.Value : _destroyInactiveTabPane;
        set
        {
            _destroyInactiveTabPane = value;
            if (_destroyInactiveSignal is not null)
            {
                _destroyInactiveSignal.Value = value;
            }
        }
    }

    /// <summary>Optional <see cref="FocusManager"/> updated when switching tabs via keyboard arrows.</summary>
    public FocusManager? FocusManager { get; set; }

    /// <summary>Callback invoked when the active tab changes via user click or keyboard navigation.</summary>
    public Action<string>? OnChange { get; set; }

    /// <summary>Returns the tab header button <see cref="NodeId"/> for <paramref name="key"/>, or <see cref="NodeId.None"/>.</summary>
    public NodeId GetTabHeaderNode(string key)
        => key is not null && _headerNodes.TryGetValue(key, out var node) ? node : NodeId.None;

    /// <summary>Returns the active-indicator ink bar <see cref="NodeId"/> for <paramref name="key"/>, or <see cref="NodeId.None"/>.</summary>
    public NodeId GetInkBarNode(string key)
        => key is not null && _inkBarNodes.TryGetValue(key, out var node) ? node : NodeId.None;

    /// <summary>Returns the currently mounted tab pane <see cref="NodeId"/> for <paramref name="key"/>, or <see cref="NodeId.None"/> if unmounted.</summary>
    public NodeId GetTabPaneNode(string key)
        => key is not null && _paneNodes.TryGetValue(key, out var node) ? node : NodeId.None;

    /// <summary>Number of tab panes currently alive in the <see cref="NodeArena"/>.</summary>
    public int MountedPaneCount => _paneNodes.Count;

    /// <inheritdoc />
    public void ApplyTheme(NodeArena arena, in ResolvedTheme theme, StyleSheetCache cache)
        => ApplyTheme(arena, in theme, cache, default);

    /// <inheritdoc />
    public void ApplyTheme(NodeArena arena, ConfigProvider config)
    {
        ArgumentNullException.ThrowIfNull(config);
        var theme = AntComponentBase.PeekConfigTheme(config);
        ApplyTheme(arena, in theme, config.StyleCache, default);
    }

    /// <summary>Resolves and applies the <see cref="TabsToken"/> stylesheet to this tabs subtree.</summary>
    public void ApplyTheme(
        NodeArena arena,
        in ResolvedTheme theme,
        StyleSheetCache cache,
        in TabsTokenPatch patch)
    {
        ArgumentNullException.ThrowIfNull(arena);
        ArgumentNullException.ThrowIfNull(cache);

        var token = TabsToken.FromAlias(theme.Alias, in patch);
        var handle = cache.GetOrCreate(in theme, StyleKey, in token, patch.GetHash(), TabsStyles.Generate);
        if (cache.TryGetSheet(handle, out var sheet) && sheet is not null)
        {
            ActiveStyleSheet = sheet;
            StyleResolver.RegisterScopedStyleSheet(arena, sheet);
            if (!RootNode.IsNone && arena.IsAlive(RootNode))
            {
                StyleResolver.ResolveTree(arena, RootNode);
            }
        }
    }

    partial void OnBuilt(ref ComponentMountContext ctx, NodeId rootNode, ref DisposableBag disposables)
    {
        var root = rootNode;
        var arena = ctx.Arena;
        var scheduler = ReactiveScheduler.Current;
        var scopeId = StyleKey.ScopeId;
        _mountedArena = arena;

        _headerNodes.Clear();
        _inkBarNodes.Clear();
        _paneNodes.Clear();
        _tabItemSignals.Clear();

        var initialEffective = ResolveEffectiveActiveKey(_items, _activeKey);
        if (_activeKey is null && initialEffective is not null)
        {
            _activeKey = initialEffective;
        }

        _tabTypeSignal = new Signal<AntTabType>(_tabType, scheduler);
        _activeKeySignal = new Signal<string?>(_activeKey, scheduler);
        _itemsSignal = new Signal<IReadOnlyList<AntTabItem>>(_items, scheduler);
        _destroyInactiveSignal = new Signal<bool>(_destroyInactiveTabPane, scheduler);

        disposables.Add(new ReactiveEffect(() =>
        {
            if (!arena.IsAlive(root))
            {
                return;
            }
            var type = _tabTypeSignal.Value;
            arena.ToggleClass(root, TabsStyles.ClassLine, type == AntTabType.Line);
            arena.ToggleClass(root, TabsStyles.ClassCard, type == AntTabType.Card);
        }, scheduler));

        var nav = ctx.CreateElement(ElementTag.Div, "AntTabsNav");
        StyleResolver.SetNodeScope(arena, nav, scopeId);
        arena.ToggleClass(nav, TabsStyles.ClassNav, true);
        ctx.AttachChild(root, nav);
        NavNode = nav;

        var navList = ctx.CreateElement(ElementTag.Div, "AntTabsNavList");
        StyleResolver.SetNodeScope(arena, navList, scopeId);
        arena.ToggleClass(navList, TabsStyles.ClassNavList, true);
        ctx.AttachChild(nav, navList);
        _navListNode = navList;
        SemanticsTree.SetSemantics(arena, navList, role: SemanticsRole.Tab, name: "Tabs");

        var divider = ctx.CreateElement(ElementTag.Div, "AntTabsNavDivider");
        StyleResolver.SetNodeScope(arena, divider, scopeId);
        arena.ToggleClass(divider, TabsStyles.ClassNavDivider, true);
        ctx.AttachChild(nav, divider);

        var contentHolder = ctx.CreateElement(ElementTag.Div, "AntTabsContent");
        StyleResolver.SetNodeScope(arena, contentHolder, scopeId);
        arena.ToggleClass(contentHolder, TabsStyles.ClassContentHolder, true);
        ctx.AttachChild(root, contentHolder);
        ContentHolderNode = contentHolder;

        // Keyed tab headers
        _ = ReactiveSlotBindings.BindKeyedList<AntTabItem, string>(
            arena,
            navList,
            ref disposables,
            itemsGetter: () => _itemsSignal.Value,
            keySelector: static item => item.Key,
            mountItem: (item, _, ref ictx, parent, insertBefore, ref idisp) =>
            {
                var tabKey = item.Key;
                var itemSignal = ResolveTabItemSignal(item, scheduler);
                itemSignal.Value = item;

                var tab = ictx.CreateElement(ElementTag.Div, $"AntTab:{tabKey}");
                StyleResolver.SetNodeScope(arena, tab, scopeId);
                arena.ToggleClass(tab, TabsStyles.ClassTab, true);
                ictx.AttachChild(parent, tab, insertBefore);

                var btn = ictx.CreateElement(ElementTag.Button, $"AntTabBtn:{tabKey}");
                StyleResolver.SetNodeScope(arena, btn, scopeId);
                arena.ToggleClass(btn, TabsStyles.ClassTabBtn, true);
                ictx.AttachChild(tab, btn);
                _headerNodes[tabKey] = btn;

                var inkBar = ictx.CreateElement(ElementTag.Div, $"AntTabInkBar:{tabKey}");
                StyleResolver.SetNodeScope(arena, inkBar, scopeId);
                arena.ToggleClass(inkBar, TabsStyles.ClassInkBar, true);
                ictx.AttachChild(tab, inkBar);
                _inkBarNodes[tabKey] = inkBar;

                idisp.Add(new ReactiveEffect(() =>
                {
                    if (!arena.IsAlive(tab) || !arena.IsAlive(btn) || !arena.IsAlive(inkBar))
                    {
                        return;
                    }

                    var currentItem = itemSignal.Value;
                    var effectiveKey = ResolveEffectiveActiveKey(_itemsSignal.Value, _activeKeySignal.Value);
                    var isActive = string.Equals(effectiveKey, currentItem.Key, StringComparison.Ordinal);

                    arena.SetText(btn, currentItem.Label);
                    arena.SetStateFlag(btn, ElementStateFlags.Disabled, currentItem.Disabled);
                    arena.SetStateFlag(btn, ElementStateFlags.Selected, isActive);
                    arena.SetTabIndex(btn, currentItem.Disabled ? null : 0);

                    arena.ToggleClass(tab, TabsStyles.ClassTabActive, isActive);
                    arena.ToggleClass(tab, TabsStyles.ClassTabDisabled, currentItem.Disabled);
                    arena.ToggleClass(inkBar, TabsStyles.ClassInkBarActive, isActive);
                    SemanticsTree.SetSemantics(
                        arena,
                        btn,
                        role: SemanticsRole.TabItem,
                        name: currentItem.Label,
                        isEnabled: !currentItem.Disabled,
                        isFocusable: !currentItem.Disabled,
                        isChecked: isActive);
                }, scheduler));

                arena.AddEventListener(btn, EventKind.Click, _ =>
                {
                    var currentItem = itemSignal.Peek();
                    if (!currentItem.Disabled)
                    {
                        SelectTab(currentItem.Key, focusHeader: false);
                    }
                });

                arena.AddEventListener(btn, EventKind.KeyDown, e =>
                {
                    HandleHeaderKeyDown(e, tabKey);
                });

                idisp.Add(new ActionDisposable(() =>
                {
                    if (_headerNodes.TryGetValue(tabKey, out var existingBtn) && existingBtn == btn)
                    {
                        _headerNodes.Remove(tabKey);
                    }
                    if (_inkBarNodes.TryGetValue(tabKey, out var existingInk) && existingInk == inkBar)
                    {
                        _inkBarNodes.Remove(tabKey);
                    }
                    _tabItemSignals.Remove(tabKey);
                }));
            },
            updateItem: (updatedItem, _, _) =>
            {
                if (_tabItemSignals.TryGetValue(updatedItem.Key, out var sig))
                {
                    sig.Value = updatedItem;
                }
            },
            keyComparer: StringComparer.Ordinal,
            scheduler: scheduler);

        // Pane lifecycle: branch 0 = DestroyInactiveTabPane (lazy destroy), branch 1 = Keep-alive (preserve mounted panes).
        _ = ReactiveSlotBindings.BindConditional(
            arena,
            contentHolder,
            ref disposables,
            branchSelector: () => _destroyInactiveSignal.Value ? 0 : 1,
            branchFactory: mode => mode == 0
                ? (ref ComponentMountContext pctx, NodeId holder, NodeId insertBefore, ref DisposableBag pdisp) =>
                {
                    var activeIndexSignal = new Computed<int>(() =>
                    {
                        var list = _itemsSignal.Value;
                        var eff = ResolveEffectiveActiveKey(list, _activeKeySignal.Value);
                        if (eff is null)
                        {
                            return ConditionalSlot.NoBranch;
                        }
                        for (var i = 0; i < list.Count; i++)
                        {
                            if (string.Equals(list[i].Key, eff, StringComparison.Ordinal))
                            {
                                return i;
                            }
                        }
                        return ConditionalSlot.NoBranch;
                    }, scheduler);
                    pdisp.Add(activeIndexSignal);

                    _ = ReactiveSlotBindings.BindConditional(
                        arena,
                        holder,
                        ref pdisp,
                        branchSelector: () => activeIndexSignal.Value,
                        branchFactory: idx => (ref ComponentMountContext bctx, NodeId bparent, NodeId bbefore, ref DisposableBag bdisp) =>
                        {
                            var list = _itemsSignal.Peek();
                            if ((uint)idx >= (uint)list.Count)
                            {
                                return;
                            }

                            var item = list[idx];
                            var itemSignal = ResolveTabItemSignal(item, scheduler);
                            var pane = MountTabPaneCore(arena, scopeId, itemSignal, scheduler, ref bctx, bparent, bbefore, ref bdisp);
                            arena.ToggleClass(pane, TabsStyles.ClassTabPaneActive, true);
                            _paneNodes[item.Key] = pane;

                            bdisp.Add(new ActionDisposable(() =>
                            {
                                if (_paneNodes.TryGetValue(item.Key, out var current) && current == pane)
                                {
                                    _paneNodes.Remove(item.Key);
                                }
                            }));
                        },
                        trailingAnchor: SlotAnchor.BeforeNode(insertBefore),
                        scheduler: scheduler);
                }
                : (ref ComponentMountContext pctx, NodeId holder, NodeId insertBefore, ref DisposableBag pdisp) =>
                {
                    var mountedPanes = new Dictionary<string, KeepAlivePaneEntry>(StringComparer.Ordinal);
                    List<string>? keysToRemove = null;

                    pdisp.Add(new ActionDisposable(() =>
                    {
                        foreach (var kv in mountedPanes)
                        {
                            try
                            {
                                kv.Value.Dispose();
                            }
                            finally
                            {
                                if (arena.IsAlive(kv.Value.PaneNode))
                                {
                                    arena.DestroySubtree(kv.Value.PaneNode);
                                }
                                if (_paneNodes.TryGetValue(kv.Key, out var cur) && cur == kv.Value.PaneNode)
                                {
                                    _paneNodes.Remove(kv.Key);
                                }
                            }
                        }
                        mountedPanes.Clear();
                    }));

                    pdisp.Add(new ReactiveEffect(() =>
                    {
                        if (!arena.IsAlive(holder))
                        {
                            return;
                        }

                        var list = _itemsSignal.Value;
                        var effectiveKey = ResolveEffectiveActiveKey(list, _activeKeySignal.Value);

                        // Remove panes for deleted items.
                        keysToRemove?.Clear();
                        foreach (var key in mountedPanes.Keys)
                        {
                            var stillExists = false;
                            for (var i = 0; i < list.Count; i++)
                            {
                                if (string.Equals(list[i].Key, key, StringComparison.Ordinal))
                                {
                                    stillExists = true;
                                    break;
                                }
                            }

                            if (!stillExists)
                            {
                                keysToRemove ??= new List<string>(2);
                                keysToRemove.Add(key);
                            }
                        }

                        if (keysToRemove is not null)
                        {
                            for (var i = 0; i < keysToRemove.Count; i++)
                            {
                                var deadKey = keysToRemove[i];
                                if (mountedPanes.Remove(deadKey, out var entry))
                                {
                                    try
                                    {
                                        entry.Dispose();
                                    }
                                    finally
                                    {
                                        if (arena.IsAlive(entry.PaneNode))
                                        {
                                            arena.DestroySubtree(entry.PaneNode);
                                        }
                                        if (_paneNodes.TryGetValue(deadKey, out var cur) && cur == entry.PaneNode)
                                        {
                                            _paneNodes.Remove(deadKey);
                                        }
                                    }
                                }
                            }
                        }

                        // Lazily mount the active pane on first visit and keep it alive thereafter.
                        if (effectiveKey is not null && !mountedPanes.ContainsKey(effectiveKey))
                        {
                            AntTabItem? activeItem = null;
                            for (var i = 0; i < list.Count; i++)
                            {
                                if (string.Equals(list[i].Key, effectiveKey, StringComparison.Ordinal))
                                {
                                    activeItem = list[i];
                                    break;
                                }
                            }

                            if (activeItem is not null)
                            {
                                using var scope = scheduler.EnterScope();
                                var itemSignal = ResolveTabItemSignal(activeItem, scheduler);
                                var mountCtx = new ComponentMountContext(arena);
                                var paneBag = default(DisposableBag);
                                NodeId pane;
                                var succeeded = false;
                                try
                                {
                                    pane = MountTabPaneCore(arena, scopeId, itemSignal, scheduler, ref mountCtx, holder, insertBefore, ref paneBag);
                                    succeeded = true;
                                }
                                finally
                                {
                                    if (!succeeded)
                                    {
                                        paneBag.Dispose();
                                    }
                                }

                                var entry = new KeepAlivePaneEntry(pane) { Disposables = paneBag };
                                mountedPanes[effectiveKey] = entry;
                                _paneNodes[effectiveKey] = pane;
                            }
                        }

                        // Update visibility classes on all mounted keep-alive panes.
                        foreach (var kv in mountedPanes)
                        {
                            var paneNode = kv.Value.PaneNode;
                            if (!arena.IsAlive(paneNode))
                            {
                                continue;
                            }

                            var isActive = string.Equals(kv.Key, effectiveKey, StringComparison.Ordinal);
                            arena.ToggleClass(paneNode, TabsStyles.ClassTabPaneActive, isActive);
                            arena.ToggleClass(paneNode, TabsStyles.ClassTabPaneHidden, !isActive);

                            ref var paneExt = ref LayoutStyleTable.Edit(arena, paneNode);
                            paneExt.Display = isActive ? LayoutDisplayMode.Flex : LayoutDisplayMode.None;
                            paneExt.SetOverflow(isActive ? OverflowMode.Visible : OverflowMode.Hidden);
                        }
                    }, scheduler));
                },
            scheduler: scheduler);

        SyncTabLayout(root);
    }

    private void SyncTabLayout(NodeId explicitRoot = default)
    {
        if (_mountedArena is not { } arena) return;
        var root = !explicitRoot.IsNone ? explicitRoot : RootNode;
        if (root.IsNone || !arena.IsAlive(root)) return;

        var isSide = TabPosition is AntTabPosition.Left or AntTabPosition.Right;
        ref var rootExt = ref LayoutStyleTable.Edit(arena, root);
        rootExt.HasFlexDirection = true;
        rootExt.FlexDirection = TabPosition switch
        {
            AntTabPosition.Bottom => FlexDirection.ColumnReverse,
            AntTabPosition.Left => FlexDirection.Row,
            AntTabPosition.Right => FlexDirection.RowReverse,
            _ => FlexDirection.Column
        };

        if (!_navListNode.IsNone && arena.IsAlive(_navListNode))
        {
            ref var listExt = ref LayoutStyleTable.Edit(arena, _navListNode);
            listExt.HasFlexDirection = true;
            listExt.FlexDirection = isSide ? FlexDirection.Column : FlexDirection.Row;
            listExt.HasJustifyContent = true;
            listExt.JustifyContent = Centered ? JustifyContent.Center : JustifyContent.Start;
            listExt.HasAlignItems = true;
            listExt.AlignItems = isSide ? AlignItems.Stretch : AlignItems.Center;
        }

        if (!ContentHolderNode.IsNone && arena.IsAlive(ContentHolderNode))
        {
            LayoutStyleTable.Edit(arena, ContentHolderNode).MinWidth = LayoutLength.Px(0f);
        }
    }

    /// <inheritdoc />
    protected override void OnMounted()
    {
        base.OnMounted();
        if (_mountedArena is { } arena && !RootNode.IsNone && arena.IsAlive(RootNode))
        {
            SyncTabLayout(RootNode);
            _ambientThemeEffect?.Dispose();
            if (AntConfigContext.TryGetForNode(arena, RootNode)?.Provider is { } cfg)
            {
                var targetScheduler = ReactiveScheduler.Current;
                var themeScheduler = (cfg.Theme as Signal<ResolvedTheme>)?.Scheduler ?? targetScheduler;
                if (!themeScheduler.CheckAccess())
                {
                    var snapshot = AntComponentBase.PeekConfigTheme(cfg);
                    ApplyTheme(arena, in snapshot, cfg.StyleCache, default);
                }
                else
                {
                    if (!ReferenceEquals(themeScheduler, targetScheduler) && ActiveStyleSheet is null)
                    {
                        var snapshot = AntComponentBase.PeekConfigTheme(cfg);
                        ApplyTheme(arena, in snapshot, cfg.StyleCache, default);
                    }
                    _ambientThemeEffect = new ReactiveEffect(() =>
                    {
                        var nextTheme = cfg.Theme.Value;
                        if (ReferenceEquals(themeScheduler, targetScheduler))
                        {
                            if (arena.IsAlive(RootNode))
                            {
                                _ = ReactiveScheduler.RunUntracked(() => { ApplyTheme(arena, in nextTheme, cfg.StyleCache, default); return 0; });
                            }
                        }
                        else
                        {
                            targetScheduler.PostToFrame(() =>
                            {
                                using var scope = targetScheduler.EnterScope();
                                if (arena.IsAlive(RootNode))
                                {
                                    _ = ReactiveScheduler.RunUntracked(() => { ApplyTheme(arena, in nextTheme, cfg.StyleCache, default); return 0; });
                                }
                            });
                        }
                    }, themeScheduler);
                }
            }
            else if (ActiveStyleSheet is null)
            {
                if (ThemeAmbient.TryGet(arena, out var ambTheme, out var ambCache) && ambCache is not null)
                {
                    ApplyTheme(arena, in ambTheme, ambCache, default);
                }
                else
                {
                    var fallbackTheme = ThemeEngine.Resolve();
                    ApplyTheme(arena, in fallbackTheme, new StyleSheetCache(), default);
                }
            }
        }
    }

    /// <inheritdoc />
    protected override void OnUnmounting()
    {
        _ambientThemeEffect?.Dispose();
        _ambientThemeEffect = null;
        _mountedArena = null;
        _navListNode = NodeId.None;
        NavNode = NodeId.None;
        ContentHolderNode = NodeId.None;
        _headerNodes.Clear();
        _inkBarNodes.Clear();
        _paneNodes.Clear();
        _tabItemSignals.Clear();
        _tabTypeSignal = null;
        _activeKeySignal = null;
        _itemsSignal = null;
        _destroyInactiveSignal = null;
        base.OnUnmounting();
    }

    private Signal<AntTabItem> ResolveTabItemSignal(AntTabItem item, ReactiveScheduler scheduler)
    {
        if (!_tabItemSignals.TryGetValue(item.Key, out var sig))
        {
            sig = new Signal<AntTabItem>(item, scheduler);
            _tabItemSignals[item.Key] = sig;
        }
        return sig;
    }

    private static NodeId MountTabPaneCore(
        NodeArena arena,
        ushort scopeId,
        Signal<AntTabItem> itemSignal,
        ReactiveScheduler scheduler,
        ref ComponentMountContext ctx,
        NodeId parent,
        NodeId insertBefore,
        ref DisposableBag disposables)
    {
        var initialItem = itemSignal.Peek();
        var pane = ctx.CreateElement(ElementTag.Div, $"AntTabPane:{initialItem.Key}");
        StyleResolver.SetNodeScope(arena, pane, scopeId);
        arena.ToggleClass(pane, TabsStyles.ClassTabPane, true);
        ctx.AttachChild(parent, pane, insertBefore);

        var anchor = new AnchorSlot(arena, pane);
        disposables.Add(anchor);

        WowSlot? mountedContent = null;
        var textNode = NodeId.None;

        disposables.Add(new ReactiveEffect(() =>
        {
            if (!arena.IsAlive(pane))
            {
                return;
            }

            var currentItem = itemSignal.Value;
            if (currentItem.Content is not null)
            {
                if (!textNode.IsNone)
                {
                    if (arena.IsAlive(textNode))
                    {
                        arena.DestroySubtree(textNode);
                    }
                    textNode = NodeId.None;
                }

                if (!ReferenceEquals(mountedContent, currentItem.Content))
                {
                    mountedContent = currentItem.Content;
                    _ = ReactiveScheduler.RunUntracked(() =>
                    {
                        anchor.Mount(currentItem.Content);
                        return 0;
                    });
                }
            }
            else
            {
                if (mountedContent is not null)
                {
                    mountedContent = null;
                    anchor.Clear();
                }

                var nextText = currentItem.ContentText;
                if (!string.IsNullOrEmpty(nextText))
                {
                    if (textNode.IsNone || !arena.IsAlive(textNode))
                    {
                        textNode = arena.CreateNode(ElementTag.Text, $"AntTabPaneText:{currentItem.Key}");
                        StyleResolver.SetNodeScope(arena, textNode, scopeId);
                        arena.AppendChild(pane, textNode);
                        StyleResolver.ResolveNode(arena, textNode);
                    }
                    arena.SetText(textNode, nextText);
                }
                else if (!textNode.IsNone)
                {
                    if (arena.IsAlive(textNode))
                    {
                        arena.DestroySubtree(textNode);
                    }
                    textNode = NodeId.None;
                }
            }
        }, scheduler));

        return pane;
    }

    private void HandleHeaderKeyDown(RoutedEvent e, string currentKey)
    {
        var list = _itemsSignal?.Peek() ?? _items;
        if (list.Count == 0)
        {
            return;
        }

        var key = (VirtualKey)e.KeyCode;
        switch (key)
        {
            case VirtualKey.Right:
            case VirtualKey.Down:
                StepTab(list, currentKey, delta: +1);
                e.PreventDefault();
                e.StopPropagation();
                break;

            case VirtualKey.Left:
            case VirtualKey.Up:
                StepTab(list, currentKey, delta: -1);
                e.PreventDefault();
                e.StopPropagation();
                break;

            case VirtualKey.Home:
                SelectEdgeTab(list, fromStart: true);
                e.PreventDefault();
                e.StopPropagation();
                break;

            case VirtualKey.End:
                SelectEdgeTab(list, fromStart: false);
                e.PreventDefault();
                e.StopPropagation();
                break;

            case VirtualKey.Enter:
            case VirtualKey.Space:
                for (var i = 0; i < list.Count; i++)
                {
                    if (string.Equals(list[i].Key, currentKey, StringComparison.Ordinal) && !list[i].Disabled)
                    {
                        SelectTab(currentKey, focusHeader: true);
                        e.PreventDefault();
                        e.StopPropagation();
                        break;
                    }
                }
                break;
        }
    }

    private void StepTab(IReadOnlyList<AntTabItem> list, string currentKey, int delta)
    {
        var startIdx = -1;
        for (var i = 0; i < list.Count; i++)
        {
            if (string.Equals(list[i].Key, currentKey, StringComparison.Ordinal))
            {
                startIdx = i;
                break;
            }
        }

        if (startIdx < 0)
        {
            return;
        }

        for (var step = 1; step <= list.Count; step++)
        {
            var nextIdx = (startIdx + (delta * step)) % list.Count;
            if (nextIdx < 0)
            {
                nextIdx += list.Count;
            }
            if (!list[nextIdx].Disabled)
            {
                SelectTab(list[nextIdx].Key, focusHeader: true);
                return;
            }
        }
    }

    private void SelectEdgeTab(IReadOnlyList<AntTabItem> list, bool fromStart)
    {
        if (fromStart)
        {
            for (var i = 0; i < list.Count; i++)
            {
                if (!list[i].Disabled)
                {
                    SelectTab(list[i].Key, focusHeader: true);
                    return;
                }
            }
        }
        else
        {
            for (var i = list.Count - 1; i >= 0; i--)
            {
                if (!list[i].Disabled)
                {
                    SelectTab(list[i].Key, focusHeader: true);
                    return;
                }
            }
        }
    }

    private void SelectTab(string nextKey, bool focusHeader)
    {
        var prev = _activeKeySignal?.Peek() ?? _activeKey;
        if (!string.Equals(prev, nextKey, StringComparison.Ordinal))
        {
            ActiveKey = nextKey;
            OnChange?.Invoke(nextKey);
        }

        var fm = FocusManager ?? (_mountedArena is { } arena ? PortalOverlayManager.TryGetForArena(arena)?.FocusManager : null);
        if (focusHeader && fm is not null && _headerNodes.TryGetValue(nextKey, out var btnNode))
        {
            fm.Focus(btnNode, FocusOrigin.Keyboard);
        }
    }

    private static string? ResolveEffectiveActiveKey(IReadOnlyList<AntTabItem> items, string? requestedKey)
    {
        if (items.Count == 0)
        {
            return null;
        }

        if (!string.IsNullOrEmpty(requestedKey))
        {
            for (var i = 0; i < items.Count; i++)
            {
                if (string.Equals(items[i].Key, requestedKey, StringComparison.Ordinal))
                {
                    return requestedKey;
                }
            }
        }

        for (var i = 0; i < items.Count; i++)
        {
            if (!items[i].Disabled)
            {
                return items[i].Key;
            }
        }

        return items[0].Key;
    }
}
