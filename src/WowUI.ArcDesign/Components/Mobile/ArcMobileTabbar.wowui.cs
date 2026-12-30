using System.Globalization;
using WowUI.Core;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.ArcDesign;

/// <summary>Single tab item displayed in <see cref="ArcMobileTabbar"/>.</summary>
public sealed record ArcMobileTabItem(
    string Key,
    string Label,
    ArcIconName Icon = ArcIconName.None,
    int BadgeCount = 0,
    bool BadgeDot = false,
    bool Disabled = false);

/// <summary>
/// Mobile bottom tab bar (<c>ArcMobileTabbar.wowui</c> + <c>ArcMobileTabbar.wowui.cs</c>)
/// with icon, label, numeric/dot badge, bottom safe-area inset support, controlled/uncontrolled
/// selection, and Left/Right/Home/End keyboard navigation.
/// </summary>
public partial class ArcMobileTabbar
{
    internal sealed record IndexedMobileTab(int Index, bool IsActive, ArcMobileTabItem Item, string BadgeText);

    private readonly ArcScopedState<string?> _uncontrolledKey = new(null);
    private NodeId _tabListNode = NodeId.None;

    /// <summary>Optional <see cref="FocusManager"/> updated when stepping tabs via keyboard.</summary>
    public FocusManager? FocusManager { get; set; }

    /// <summary>Resolved active tab key (controlled <see cref="ActiveKey"/>, internal state, or first enabled tab).</summary>
    public string? EffectiveActiveKey => ResolveEffectiveKey(Items, ActiveKey ?? _uncontrolledKey.Value);

    internal IndexedMobileTab[] IndexedItems
    {
        get
        {
            var src = Items;
            if (src is null || src.Count == 0)
            {
                return [];
            }

            var active = EffectiveActiveKey;
            var arr = new IndexedMobileTab[src.Count];
            for (var i = 0; i < src.Count; i++)
            {
                var item = src[i];
                var badge = FormatBadge(item.BadgeCount);
                arr[i] = new IndexedMobileTab(
                    i,
                    string.Equals(item.Key, active, StringComparison.Ordinal),
                    item,
                    badge);
            }
            return arr;
        }
    }

    /// <summary>Selects the enabled tab matching <paramref name="key"/> and invokes <see cref="OnChange"/>.</summary>
    public void SelectTab(string key)
    {
        var items = Items;
        if (items is null || string.IsNullOrEmpty(key)) return;

        ArcMobileTabItem? target = null;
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

        disposables.Add(new ReactiveEffect(() =>
        {
            _ = Items;
            _ = ActiveKey;
            _ = _uncontrolledKey.Value;
            _ = SafeAreaBottom;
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
        var global = ResolveArcToken(in theme, config, out var patchHash);
        var token = ArcMobileToken.FromGlobal(in global);
        ActiveStyleSheet = RegisterGeneratedStyleSheet(arena, in theme, in token, cache, patchHash);
    }

    protected override void SyncSemantics(NodeArena arena, NodeId rootNode)
    {
        ApplyRootSemantics(
            arena,
            rootNode,
            role: SemanticsRole.Tab,
            name: "Mobile tab bar",
            value: EffectiveActiveKey,
            isEnabled: true);
    }

    private void HandleKeyDown(RoutedEvent evt)
    {
        var items = Items;
        if (items is null || items.Count == 0) return;

        var key = (VirtualKey)evt.KeyCode;
        switch (key)
        {
            case VirtualKey.Right:
                StepTab(items, +1);
                evt.PreventDefault();
                evt.StopPropagation();
                break;
            case VirtualKey.Left:
                StepTab(items, -1);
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

    private void StepTab(IReadOnlyList<ArcMobileTabItem> items, int delta)
    {
        var currentKey = EffectiveActiveKey;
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

    private void SelectEdgeTab(IReadOnlyList<ArcMobileTabItem> items, bool fromStart)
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

    private static string FormatBadge(int badgeCount)
    {
        if (badgeCount <= 0) return string.Empty;
        return badgeCount > 99 ? "99+" : badgeCount.ToString(CultureInfo.InvariantCulture);
    }

    private static string? ResolveEffectiveKey(IReadOnlyList<ArcMobileTabItem>? items, string? candidate)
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
