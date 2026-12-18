using System.Globalization;
using WowUI.Core;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.ArcDesign;

/// <summary>
/// Full Office-style Ribbon (<c>ArcRibbon.wowui</c> + <c>ArcRibbon.wowui.cs</c>) combining a top
/// <see cref="ArcQuickAccessToolBar"/> + <c>quick-access</c> named slot, keyboard-navigable tab strip,
/// collapsible command body with auto-clustered Large/Small command groups, Compact density mode, and default slot.
/// </summary>
public partial class ArcRibbon
{
    internal sealed record IndexedRibbonTab(int Index, bool IsActive, ArcRibbonTabModel Tab);

    internal sealed record RibbonCommandColumn(
        string ColumnKey,
        bool IsLarge,
        ArcRibbonCommandItem PrimaryItem,
        ArcRibbonCommandItem[] Items);

    internal sealed record IndexedRibbonGroup(
        int Index,
        ArcRibbonGroupModel Group,
        RibbonCommandColumn[] Columns);

    private readonly ArcScopedState<string?> _uncontrolledTabKey = new(null);
    private NodeId _tabListNode = NodeId.None;

    /// <summary>Resolved active tab key (controlled <see cref="ActiveTabKey"/>, internal state, or first tab).</summary>
    public string? EffectiveActiveTabKey => ResolveActiveTabKey(Tabs, ActiveTabKey ?? _uncontrolledTabKey.Value);

    /// <summary>Currently active <see cref="ArcRibbonTabModel"/>, or <see langword="null"/> when no tabs exist.</summary>
    public ArcRibbonTabModel? ActiveTabModel
    {
        get
        {
            var tabs = Tabs;
            var key = EffectiveActiveTabKey;
            if (tabs is null || string.IsNullOrEmpty(key)) return null;
            for (var i = 0; i < tabs.Count; i++)
            {
                if (string.Equals(tabs[i].Key, key, StringComparison.Ordinal))
                {
                    return tabs[i];
                }
            }
            return null;
        }
    }

    private bool HasQuickAccess => (QuickAccessItems is { Count: > 0 }) || HasSlot("quick-access");

    internal IndexedRibbonTab[] IndexedTabs
    {
        get
        {
            var tabs = Tabs;
            if (tabs is null || tabs.Count == 0) return Array.Empty<IndexedRibbonTab>();
            var active = EffectiveActiveTabKey;
            var arr = new IndexedRibbonTab[tabs.Count];
            for (var i = 0; i < tabs.Count; i++)
            {
                var t = tabs[i];
                arr[i] = new IndexedRibbonTab(i, string.Equals(t.Key, active, StringComparison.Ordinal), t);
            }
            return arr;
        }
    }

    internal IndexedRibbonGroup[] ActiveGroups
    {
        get
        {
            var activeTab = ActiveTabModel;
            if (activeTab?.Groups is not { Count: > 0 } groups) return Array.Empty<IndexedRibbonGroup>();
            var maxSmallPerCol = Compact ? 2 : 3;
            var result = new IndexedRibbonGroup[groups.Count];
            for (var i = 0; i < groups.Count; i++)
            {
                var g = groups[i];
                result[i] = new IndexedRibbonGroup(i, g, BuildColumns(g.Key, g.Items, maxSmallPerCol));
            }
            return result;
        }
    }

    /// <summary>Selects the tab identified by <paramref name="tabKey"/>, expands the ribbon if collapsed, and invokes <see cref="OnTabChange"/>.</summary>
    public void SelectTab(string tabKey)
    {
        var tabs = Tabs;
        if (tabs is null || string.IsNullOrEmpty(tabKey) || !ContainsTab(tabs, tabKey)) return;

        var prev = EffectiveActiveTabKey;
        if (ActiveTabKey is null)
        {
            _uncontrolledTabKey.Value = tabKey;
        }
        else
        {
            ActiveTabKey = tabKey;
        }

        if (Collapsed)
        {
            Collapsed = false;
        }

        if (!string.Equals(prev, tabKey, StringComparison.Ordinal))
        {
            OnTabChange?.Invoke(tabKey);
        }
    }

    /// <summary>Toggles <see cref="Collapsed"/> to minimize or expand the ribbon command body.</summary>
    public void ToggleCollapsed() => Collapsed = !Collapsed;

    /// <summary>Dispatches <paramref name="item"/> to <see cref="OnCommand"/> unless disabled.</summary>
    public void InvokeCommand(ArcRibbonCommandItem item)
    {
        ArgumentNullException.ThrowIfNull(item);
        if (item.Disabled) return;
        OnCommand?.Invoke(item);
    }

    partial void OnBuilding(ref ComponentMountContext ctx, ref DisposableBag disposables)
    {
        AttachArena(ctx.Arena);
        _uncontrolledTabKey.Attach(ref disposables);
    }

    partial void OnBuilt(ref ComponentMountContext ctx, NodeId rootNode, ref DisposableBag disposables)
    {
        var arena = ctx.Arena;
        var scheduler = ReactiveScheduler.Current;

        if (!_tabListNode.IsNone && arena.IsAlive(_tabListNode))
        {
            SemanticsTree.SetSemantics(arena, _tabListNode, role: SemanticsRole.Tab, name: "Ribbon tabs");
        }

        disposables.Add(new ReactiveEffect(() =>
        {
            _ = Tabs;
            _ = ActiveTabKey;
            _ = _uncontrolledTabKey.Value;
            _ = Collapsed;
            _ = Compact;
            SyncSemantics(arena, rootNode);
        }, scheduler));

        BindConfigThemeIfPresent(arena, rootNode, ref disposables);
    }

    protected override void RegisterOwnStyleSheet(
        NodeArena arena,
        in ResolvedTheme theme,
        StyleSheetCache cache,
        ArcConfigProvider? config)
    {
        var token = ArcRibbonToken.FromTheme(in theme, config, out var patchHash);
        ActiveStyleSheet = RegisterGeneratedStyleSheet(arena, in theme, in token, cache, patchHash);
    }

    protected override void SyncSemantics(NodeArena arena, NodeId rootNode)
    {
        var value = Collapsed ? "collapsed" : EffectiveActiveTabKey;
        ApplyRootSemantics(arena, rootNode, role: SemanticsRole.Group, name: "Office ribbon", value: value);
    }

    private void HandleTabKeyDown(RoutedEvent evt)
    {
        var tabs = Tabs;
        if (tabs is null || tabs.Count == 0) return;

        var activeKey = EffectiveActiveTabKey;
        var currentIdx = 0;
        for (var i = 0; i < tabs.Count; i++)
        {
            if (string.Equals(tabs[i].Key, activeKey, StringComparison.Ordinal))
            {
                currentIdx = i;
                break;
            }
        }

        switch ((VirtualKey)evt.KeyCode)
        {
            case VirtualKey.Right:
                SelectTab(tabs[(currentIdx + 1) % tabs.Count].Key);
                evt.PreventDefault();
                evt.StopPropagation();
                break;
            case VirtualKey.Left:
                SelectTab(tabs[(currentIdx - 1 + tabs.Count) % tabs.Count].Key);
                evt.PreventDefault();
                evt.StopPropagation();
                break;
            case VirtualKey.Home:
                SelectTab(tabs[0].Key);
                evt.PreventDefault();
                evt.StopPropagation();
                break;
            case VirtualKey.End:
                SelectTab(tabs[tabs.Count - 1].Key);
                evt.PreventDefault();
                evt.StopPropagation();
                break;
        }
    }

    private static RibbonCommandColumn[] BuildColumns(
        string groupKey,
        IReadOnlyList<ArcRibbonCommandItem>? items,
        int maxSmallPerColumn)
    {
        if (items is null || items.Count == 0) return Array.Empty<RibbonCommandColumn>();

        var cols = new List<RibbonCommandColumn>(items.Count);
        var smallBuffer = new List<ArcRibbonCommandItem>(maxSmallPerColumn);
        var colIndex = 0;

        void FlushSmallBuffer()
        {
            if (smallBuffer.Count == 0) return;
            var arr = smallBuffer.ToArray();
            var colKey = string.Format(CultureInfo.InvariantCulture, "{0}-s-{1}", groupKey, colIndex++);
            cols.Add(new RibbonCommandColumn(colKey, IsLarge: false, arr[0], arr));
            smallBuffer.Clear();
        }

        for (var i = 0; i < items.Count; i++)
        {
            var item = items[i];
            if (item.Size == ArcRibbonButtonSize.Large)
            {
                FlushSmallBuffer();
                var colKey = string.Format(CultureInfo.InvariantCulture, "{0}-l-{1}-{2}", groupKey, colIndex++, item.Key);
                cols.Add(new RibbonCommandColumn(colKey, IsLarge: true, item, [item]));
            }
            else
            {
                smallBuffer.Add(item);
                if (smallBuffer.Count >= maxSmallPerColumn)
                {
                    FlushSmallBuffer();
                }
            }
        }

        FlushSmallBuffer();
        return cols.ToArray();
    }

    private static bool ContainsTab(IReadOnlyList<ArcRibbonTabModel> tabs, string key)
    {
        for (var i = 0; i < tabs.Count; i++)
        {
            if (string.Equals(tabs[i].Key, key, StringComparison.Ordinal)) return true;
        }
        return false;
    }

    private static string? ResolveActiveTabKey(IReadOnlyList<ArcRibbonTabModel>? tabs, string? candidate)
    {
        if (tabs is null || tabs.Count == 0) return null;
        if (!string.IsNullOrEmpty(candidate) && ContainsTab(tabs, candidate))
        {
            return candidate;
        }
        return tabs[0].Key;
    }
}
