using WowUI.Core;
using WowUI.Style;

namespace WowUI.ArcDesign;

/// <summary>
/// Declarative item model shared across Arc Design menu components
/// (<see cref="ArcContextMenu"/>, <see cref="ArcDropdownMenu"/>, <see cref="ArcRadialMenu"/>, and <see cref="ArcUserMenu"/>).
/// </summary>
public sealed record ArcMenuItem(
    string Key,
    string Label,
    ArcIconName Icon = ArcIconName.None,
    string? Shortcut = null,
    bool Disabled = false,
    bool Danger = false,
    bool IsSeparator = false,
    Action? OnSelect = null)
{
    /// <summary>Creates a visual horizontal divider entry inside a menu list.</summary>
    public static ArcMenuItem Separator(string key = "separator") => new(key, string.Empty, IsSeparator: true);
}

internal static class ArcMenuNavigationHelper
{
    public static int FindNextEnabledIndex(IReadOnlyList<ArcMenuItem>? items, int currentIndex, int delta)
    {
        if (items is null || items.Count == 0) return -1;
        var count = items.Count;
        var start = currentIndex < 0
            ? (delta >= 0 ? 0 : count - 1)
            : ((currentIndex + delta) % count + count) % count;

        for (var step = 0; step < count; step++)
        {
            var idx = ((start + step * (delta >= 0 ? 1 : -1)) % count + count) % count;
            if (!items[idx].IsSeparator && !items[idx].Disabled)
            {
                return idx;
            }
        }
        return -1;
    }

    public static int FindEdgeEnabledIndex(IReadOnlyList<ArcMenuItem>? items, bool fromStart)
    {
        if (items is null || items.Count == 0) return -1;
        if (fromStart)
        {
            for (var i = 0; i < items.Count; i++)
            {
                if (!items[i].IsSeparator && !items[i].Disabled) return i;
            }
        }
        else
        {
            for (var i = items.Count - 1; i >= 0; i--)
            {
                if (!items[i].IsSeparator && !items[i].Disabled) return i;
            }
        }
        return -1;
    }

    public static float EstimateMenuHeight(IReadOnlyList<ArcMenuItem>? items, float itemHeight, float extraHeaderHeight = 0f)
    {
        if (items is null || items.Count == 0) return MathF.Max(48f, extraHeaderHeight + 16f);
        var height = 12f + extraHeaderHeight;
        for (var i = 0; i < items.Count; i++)
        {
            height += items[i].IsSeparator ? 9f : itemHeight;
        }
        return MathF.Max(48f, height);
    }

    public static void PopulateMenuRows(
        NodeArena arena,
        ref ComponentMountContext c,
        NodeId container,
        ref DisposableBag d,
        ushort scopeId,
        IReadOnlyList<ArcMenuItem>? items,
        in ResolvedTheme theme,
        StyleSheetCache cache,
        ushort clsItem,
        ushort clsItemDanger,
        ushort clsIcon,
        ushort clsLabel,
        ushort clsShortcut,
        ushort clsSeparator,
        List<(int Index, NodeId Node)> rowNodes,
        Action<int> onHighlight,
        Action<ArcMenuItem> onSelect,
        Action<RoutedEvent> onKeyDown)
    {
        rowNodes.Clear();
        if (items is null || items.Count == 0) return;

        for (var i = 0; i < items.Count; i++)
        {
            var item = items[i];
            if (item.IsSeparator)
            {
                var sep = c.CreateElement(ElementTag.Div, $"arc-menu-sep-{i}");
                StyleResolver.SetNodeScope(arena, sep, scopeId);
                arena.ToggleClass(sep, clsSeparator, true);
                arena.AppendChild(container, sep);
                continue;
            }

            var itemIndex = i;
            var btn = c.CreateElement(ElementTag.Button, $"arc-menu-item-{item.Key}");
            StyleResolver.SetNodeScope(arena, btn, scopeId);
            arena.ToggleClass(btn, clsItem, true);
            if (item.Danger) arena.ToggleClass(btn, clsItemDanger, true);
            arena.SetStateFlag(btn, ElementStateFlags.Disabled, item.Disabled);
            arena.SetTabIndex(btn, item.Disabled ? null : 0);
            arena.AppendChild(container, btn);
            rowNodes.Add((itemIndex, btn));

            SemanticsTree.SetSemantics(
                arena,
                btn,
                role: SemanticsRole.ListItem,
                name: item.Label,
                helpText: item.Shortcut,
                isEnabled: !item.Disabled,
                isFocusable: !item.Disabled);

            if (item.Icon != ArcIconName.None)
            {
                var iconWrap = c.CreateElement(ElementTag.Div, "arc-menu-icon");
                StyleResolver.SetNodeScope(arena, iconWrap, scopeId);
                arena.ToggleClass(iconWrap, clsIcon, true);
                arena.AppendChild(btn, iconWrap);

                var icon = new ArcIcon { Name = item.Icon, Size = 15f };
                c.MountChild(icon, iconWrap, ref d);
                icon.ApplyTheme(arena, in theme, cache);
            }

            var labelNode = c.CreateText(btn, item.Label, "arc-menu-label");
            StyleResolver.SetNodeScope(arena, labelNode, scopeId);
            arena.ToggleClass(labelNode, clsLabel, true);

            if (!string.IsNullOrEmpty(item.Shortcut))
            {
                var shortcutNode = c.CreateText(btn, item.Shortcut, "arc-menu-shortcut");
                StyleResolver.SetNodeScope(arena, shortcutNode, scopeId);
                arena.ToggleClass(shortcutNode, clsShortcut, true);
            }

            void OnClick(RoutedEvent evt)
            {
                if (item.Disabled) return;
                evt.StopPropagation();
                onSelect(item);
            }

            void OnEnter(RoutedEvent _)
            {
                if (item.Disabled) return;
                onHighlight(itemIndex);
            }

            arena.AddEventListener(btn, EventKind.Click, OnClick);
            arena.AddEventListener(btn, EventKind.PointerEnter, OnEnter);
            arena.AddEventListener(btn, EventKind.KeyDown, onKeyDown);
            d.Add(new ActionDisposable(() =>
            {
                if (arena.IsAlive(btn))
                {
                    arena.RemoveEventListener(btn, EventKind.Click, OnClick);
                    arena.RemoveEventListener(btn, EventKind.PointerEnter, OnEnter);
                    arena.RemoveEventListener(btn, EventKind.KeyDown, onKeyDown);
                }
            }));
        }
    }

    public static void SyncHighlightClass(
        NodeArena arena,
        List<(int Index, NodeId Node)> rowNodes,
        ushort clsHighlight,
        int highlightedIndex)
    {
        for (var i = 0; i < rowNodes.Count; i++)
        {
            var (idx, node) = rowNodes[i];
            if (arena.IsAlive(node))
            {
                arena.ToggleClass(node, clsHighlight, idx == highlightedIndex);
            }
        }
    }
}
