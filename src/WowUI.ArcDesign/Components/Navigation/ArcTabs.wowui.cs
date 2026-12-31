using WowUI.Core;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.ArcDesign;

/// <summary>Visual presentation style of <see cref="ArcTabs"/>.</summary>
public enum ArcTabsVariant : byte
{
    Line = 0,
    Pill = 1,
    Card = 2
}

/// <summary>Axis orientation of <see cref="ArcTabs"/>.</summary>
public enum ArcTabsOrientation : byte
{
    Horizontal = 0,
    Vertical = 1
}

/// <summary>Single tab item shared by <see cref="ArcTabs"/> and <see cref="ArcFluidTabControl"/>.</summary>
public sealed record ArcTabItem(
    string Key,
    string Label,
    ArcIconName Icon = ArcIconName.None,
    string? Badge = null,
    bool Disabled = false,
    string? ContentText = null,
    WowSlot? Content = null);

/// <summary>
/// Arc Design horizontal/vertical tab bar (<c>ArcTabs.wowui</c> + <c>ArcTabs.wowui.cs</c>)
/// supporting Line, Pill, and Card variants, Small/Medium/Large sizes, custom slot panes,
/// and accessible Left/Right/Up/Down/Home/End keyboard navigation.
/// </summary>
public partial class ArcTabs
{
    internal sealed record IndexedTab(int Index, bool IsActive, ArcTabItem Item);

    private readonly ArcScopedState<string?> _uncontrolledKey = new(null);
    private NodeId _tabListNode = NodeId.None;
    private NodeId _paneHostNode = NodeId.None;
    private AnchorSlot? _activeContentSlot;

    /// <summary>Optional <see cref="FocusManager"/> updated when stepping tabs with keyboard arrows.</summary>
    public FocusManager? FocusManager { get; set; }

    /// <summary>Resolved active tab key (controlled <see cref="ActiveKey"/>, internal state, or first enabled tab).</summary>
    public string? EffectiveActiveKey => ResolveEffectiveKey(Items, ActiveKey ?? _uncontrolledKey.Value);

    /// <summary>Currently active <see cref="ArcTabItem"/>, or <see langword="null"/> when no items exist.</summary>
    public ArcTabItem? ActiveItem
    {
        get
        {
            var items = Items;
            var key = EffectiveActiveKey;
            if (items is null || key is null) return null;
            for (var i = 0; i < items.Count; i++)
            {
                if (string.Equals(items[i].Key, key, StringComparison.Ordinal))
                {
                    return items[i];
                }
            }
            return null;
        }
    }

    private float IconSizePx => Size switch
    {
        ArcControlSize.Small => 13f,
        ArcControlSize.Large => 17f,
        _ => 15f
    };

    internal IReadOnlyList<IndexedTab> IndexedItems
    {
        get
        {
            var src = Items;
            if (src is null || src.Count == 0) return [];
            var active = EffectiveActiveKey;
            var arr = new IndexedTab[src.Count];
            for (var i = 0; i < src.Count; i++)
            {
                var item = src[i];
                arr[i] = new IndexedTab(i, string.Equals(item.Key, active, StringComparison.Ordinal), item);
            }
            return arr;
        }
    }

    /// <summary>Selects the enabled tab identified by <paramref name="key"/> and invokes <see cref="OnChange"/>.</summary>
    public void SelectTab(string key)
    {
        var items = Items;
        if (items is null || string.IsNullOrEmpty(key)) return;

        ArcTabItem? target = null;
        for (var i = 0; i < items.Count; i++)
        {
            if (string.Equals(items[i].Key, key, StringComparison.Ordinal))
            {
                target = items[i];
                break;
            }
        }
        if (target is null || target.Disabled) return;

        var prev = EffectiveActiveKey;
        if (ActiveKey is null)
        {
            _uncontrolledKey.Value = key;
        }
        else
        {
            ActiveKey = key;
        }

        if (!string.Equals(prev, key, StringComparison.Ordinal))
        {
            OnChange?.Invoke(key);
        }
    }

    partial void OnBuilding(ref ComponentMountContext ctx, ref DisposableBag disposables)
    {
        AttachArena(ctx.Arena);
        _uncontrolledKey.Attach(ref disposables);
    }

    partial void OnBuilt(ref ComponentMountContext ctx, NodeId rootNode, ref DisposableBag disposables)
    {
        var arena = ctx.Arena;
        var scheduler = ReactiveScheduler.Current;

        if (!_tabListNode.IsNone && arena.IsAlive(_tabListNode))
        {
            SemanticsTree.SetSemantics(arena, _tabListNode, role: SemanticsRole.Tab, name: "Tabs");
        }

        WowSlot? mountedSlot = null;
        disposables.Add(new ReactiveEffect(() =>
        {
            var items = Items;
            var activeKey = EffectiveActiveKey;
            var current = ActiveItem;
            if (!arena.IsAlive(rootNode)) return;

            ApplyRootSemantics(arena, rootNode, role: SemanticsRole.Group, name: "Tabs", value: current?.Key);
            SyncTabItemSemantics(arena, items, activeKey);

            var nextSlot = current?.Content;
            if (ReferenceEquals(mountedSlot, nextSlot))
            {
                return;
            }

            _activeContentSlot?.Dispose();
            _activeContentSlot = null;
            mountedSlot = nextSlot;

            if (nextSlot is { } slot && !_paneHostNode.IsNone && arena.IsAlive(_paneHostNode))
            {
                _ = ReactiveScheduler.RunUntracked(() =>
                {
                    var anchor = new AnchorSlot(arena, _paneHostNode);
                    anchor.Mount(slot);
                    _activeContentSlot = anchor;
                    StyleResolver.ResolveTree(arena, _paneHostNode);
                    return (byte)0;
                });
            }
        }, scheduler));

        disposables.Add(new ActionDisposable(() =>
        {
            mountedSlot = null;
            _activeContentSlot?.Dispose();
            _activeContentSlot = null;
        }));

        BindConfigThemeIfPresent(arena, rootNode, ref disposables);
    }

    protected override void RegisterOwnStyleSheet(
        NodeArena arena,
        in ResolvedTheme theme,
        StyleSheetCache cache,
        ArcConfigProvider? config)
    {
        var global = ResolveArcToken(in theme, config, out var patchHash);
        var token = ArcNavigationToken.FromGlobal(in global);
        ActiveStyleSheet = RegisterGeneratedStyleSheet(arena, in theme, in token, cache, patchHash);
    }

    /// <inheritdoc />
    protected override void SyncSemantics(NodeArena arena, NodeId rootNode)
    {
        if (rootNode.IsNone || !arena.IsAlive(rootNode)) return;
        ApplyRootSemantics(arena, rootNode, role: SemanticsRole.Group, name: "Tabs", value: ActiveItem?.Key);
        SyncTabItemSemantics(arena, Items, EffectiveActiveKey);
    }

    private void SyncTabItemSemantics(NodeArena arena, IReadOnlyList<ArcTabItem>? items, string? activeKey)
    {
        if (_tabListNode.IsNone || !arena.IsAlive(_tabListNode)) return;

        var idx = 0;
        var child = arena.GetTopology(_tabListNode).FirstChild;
        while (!child.IsNone)
        {
            if (arena.IsAlive(child) && arena.GetTag(child) == ElementTag.Button)
            {
                if (items is not null && idx < items.Count)
                {
                    var item = items[idx];
                    var isActive = string.Equals(item.Key, activeKey, StringComparison.Ordinal);
                    SemanticsTree.SetSemantics(
                        arena,
                        child,
                        role: SemanticsRole.TabItem,
                        name: item.Label,
                        isEnabled: !item.Disabled,
                        isFocusable: !item.Disabled,
                        isChecked: isActive);
                }
                idx++;
            }
            child = arena.GetTopology(child).NextSibling;
        }
    }

    private void HandleListKeyDown(RoutedEvent evt)
    {
        var items = Items;
        if (items is null || items.Count == 0) return;

        var key = (VirtualKey)evt.KeyCode;
        var currentKey = EffectiveActiveKey;
        switch (key)
        {
            case VirtualKey.Right:
            case VirtualKey.Down:
                StepTab(items, currentKey, +1);
                evt.PreventDefault();
                evt.StopPropagation();
                break;
            case VirtualKey.Left:
            case VirtualKey.Up:
                StepTab(items, currentKey, -1);
                evt.PreventDefault();
                evt.StopPropagation();
                break;
            case VirtualKey.Home:
                SelectEdgeTab(items, fromStart: true);
                evt.PreventDefault();
                evt.StopPropagation();
                break;
            case VirtualKey.End:
                SelectEdgeTab(items, fromStart: false);
                evt.PreventDefault();
                evt.StopPropagation();
                break;
        }
    }

    private void StepTab(IReadOnlyList<ArcTabItem> items, string? currentKey, int delta)
    {
        var curIdx = -1;
        if (currentKey is not null)
        {
            for (var i = 0; i < items.Count; i++)
            {
                if (string.Equals(items[i].Key, currentKey, StringComparison.Ordinal))
                {
                    curIdx = i;
                    break;
                }
            }
        }

        var count = items.Count;
        var start = curIdx < 0 ? (delta >= 0 ? 0 : count - 1) : (((curIdx + delta) % count) + count) % count;
        for (var step = 0; step < count; step++)
        {
            var idx = (((start + (step * (delta >= 0 ? 1 : -1))) % count) + count) % count;
            if (!items[idx].Disabled)
            {
                SelectTab(items[idx].Key);
                FocusTabIndex(idx);
                return;
            }
        }
    }

    private void SelectEdgeTab(IReadOnlyList<ArcTabItem> items, bool fromStart)
    {
        if (fromStart)
        {
            for (var i = 0; i < items.Count; i++)
            {
                if (!items[i].Disabled)
                {
                    SelectTab(items[i].Key);
                    FocusTabIndex(i);
                    return;
                }
            }
        }
        else
        {
            for (var i = items.Count - 1; i >= 0; i--)
            {
                if (!items[i].Disabled)
                {
                    SelectTab(items[i].Key);
                    FocusTabIndex(i);
                    return;
                }
            }
        }
    }

    private void FocusTabIndex(int targetIndex)
    {
        if (MountedArena is not { } arena || _tabListNode.IsNone || !arena.IsAlive(_tabListNode))
        {
            return;
        }
        var fm = FocusManager ?? WowUI.Controls.PortalOverlayManager.TryGetForArena(arena)?.FocusManager;
        if (fm is null)
        {
            return;
        }

        var idx = 0;
        var child = arena.GetTopology(_tabListNode).FirstChild;
        while (!child.IsNone)
        {
            if (idx == targetIndex && arena.IsAlive(child) && arena.IsFocusable(child))
            {
                _ = fm.Focus(child);
                return;
            }
            idx++;
            child = arena.GetTopology(child).NextSibling;
        }
    }

    private static string? ResolveEffectiveKey(IReadOnlyList<ArcTabItem>? items, string? candidate)
    {
        if (items is null || items.Count == 0) return null;
        if (!string.IsNullOrEmpty(candidate))
        {
            for (var i = 0; i < items.Count; i++)
            {
                if (string.Equals(items[i].Key, candidate, StringComparison.Ordinal) && !items[i].Disabled)
                {
                    return items[i].Key;
                }
            }
        }
        for (var i = 0; i < items.Count; i++)
        {
            if (!items[i].Disabled) return items[i].Key;
        }
        return items[0].Key;
    }
}
