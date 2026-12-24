using WowUI.Core;
using WowUI.Layout;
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
    Action? OnSelect = null,
    IReadOnlyList<ArcMenuItem>? Children = null,
    ColorRgba? LeadingColor = null,
    WowSlot? LeadingContent = null,
    bool Checked = false)
{
    /// <summary>True when this non-separator entry hosts a cascading submenu.</summary>
    public bool HasChildren => !IsSeparator && Children is { Count: > 0 };

    /// <summary>Creates a visual horizontal divider entry inside a menu list.</summary>
    public static ArcMenuItem Separator(string key = "separator") => new(key, string.Empty, IsSeparator: true);

    /// <summary>Creates a cascading submenu parent entry hosting <paramref name="children"/>.</summary>
    public static ArcMenuItem Submenu(
        string key,
        string label,
        IReadOnlyList<ArcMenuItem> children,
        ArcIconName icon = ArcIconName.None,
        bool disabled = false,
        ColorRgba? leadingColor = null,
        WowSlot? leadingContent = null)
        => new(
            key,
            label,
            Icon: icon,
            Disabled: disabled,
            Children: children,
            LeadingColor: leadingColor,
            LeadingContent: leadingContent);
}

internal static class ArcMenuNavigationHelper
{
    public const float PanelGap = 2f;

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

    public static float EstimateMenuItemHeight(in ArcMenuToken token)
    {
        var leading = token.Global.LeadingBody > 0f ? token.Global.LeadingBody : 1.45f;
        var textLineHeight = MathF.Ceiling(token.FontSize * leading);
        return MathF.Max(token.ItemHeight, token.ItemPaddingY * 2f + textLineHeight);
    }

    public static float EstimateMenuHeight(IReadOnlyList<ArcMenuItem>? items, float itemHeight, float extraHeaderHeight = 0f)
    {
        if (items is null || items.Count == 0) return MathF.Max(48f, extraHeaderHeight + 16f);
        var height = 12f + extraHeaderHeight;
        for (var i = 0; i < items.Count; i++)
        {
            height += items[i].IsSeparator ? 9f : itemHeight;
        }
        if (items.Count > 1)
        {
            height += (items.Count - 1) * PanelGap;
        }
        return MathF.Max(48f, height);
    }

    public static float EstimateMenuHeight(
        IReadOnlyList<ArcMenuItem>? items,
        in ArcMenuToken token,
        float extraHeaderHeight = 0f,
        int extraChildCount = 0)
    {
        var chrome = token.Global.Space1 * 2f + token.BorderWidth * 2f;
        var itemCount = items?.Count ?? 0;
        if (itemCount == 0)
        {
            var extraGaps = extraChildCount > 1 ? (extraChildCount - 1) * PanelGap : 0f;
            return MathF.Max(48f, chrome + extraHeaderHeight + extraGaps);
        }

        var itemHeight = EstimateMenuItemHeight(in token);
        var separatorHeight = token.BorderWidth + token.Global.Space1 * 2f;
        var height = chrome + extraHeaderHeight;
        for (var i = 0; i < itemCount; i++)
        {
            height += items![i].IsSeparator ? separatorHeight : itemHeight;
        }

        var totalChildren = itemCount + extraChildCount;
        if (totalChildren > 1)
        {
            height += (totalChildren - 1) * PanelGap;
        }

        return MathF.Max(48f, height);
    }

    public static bool HasAnyLeadingVisual(IReadOnlyList<ArcMenuItem>? items)
    {
        if (items is null || items.Count == 0) return false;
        for (var i = 0; i < items.Count; i++)
        {
            var item = items[i];
            if (item.IsSeparator) continue;
            if (item.LeadingContent is not null
                || item.LeadingColor.HasValue
                || item.Icon != ArcIconName.None
                || item.Checked)
            {
                return true;
            }
        }
        return false;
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
        Action<RoutedEvent> onKeyDown,
        ushort clsSwatch = 0,
        ushort clsTrailingCheck = 0,
        ushort clsChevron = 0,
        Action<int, NodeId>? onSubmenuTriggerClick = null,
        bool? reserveLeadingColumn = null)
    {
        rowNodes.Clear();
        if (items is null || items.Count == 0) return;

        var shouldReserveLeading = reserveLeadingColumn ?? HasAnyLeadingVisual(items);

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
                isFocusable: !item.Disabled,
                isChecked: item.Checked ? true : null);

            var hasExplicitLeading = item.LeadingContent is not null
                || item.LeadingColor.HasValue
                || item.Icon != ArcIconName.None;
            var showLeadingCheck = !hasExplicitLeading && item.Checked;
            var showTrailingCheck = hasExplicitLeading && item.Checked;

            var hasLeadingVisual = hasExplicitLeading || showLeadingCheck;
            if (hasLeadingVisual || shouldReserveLeading)
            {
                var iconWrap = c.CreateElement(ElementTag.Div, hasLeadingVisual ? "arc-menu-icon" : "arc-menu-icon-spacer");
                StyleResolver.SetNodeScope(arena, iconWrap, scopeId);
                arena.ToggleClass(iconWrap, clsIcon, true);
                if (!hasLeadingVisual)
                {
                    arena.SetBoundaries(iconWrap, arena.GetBoundaries(iconWrap) | NodeBoundaryFlags.IgnoreHitTest);
                    SemanticsTree.SetSemantics(arena, iconWrap, isHidden: true);
                }
                arena.AppendChild(btn, iconWrap);

                if (item.LeadingContent is not null)
                {
                    item.LeadingContent(ref c, iconWrap, NodeId.None, ref d);
                }
                else if (item.LeadingColor is { } swatchColor)
                {
                    var swatch = c.CreateElement(ElementTag.Div, "arc-menu-swatch");
                    StyleResolver.SetNodeScope(arena, swatch, scopeId);
                    if (clsSwatch != 0)
                    {
                        arena.ToggleClass(swatch, clsSwatch, true);
                        StyleResolver.SetInlineStyle(arena, swatch, new StyleDeclaration { Background = swatchColor });
                    }
                    else
                    {
                        StyleResolver.SetInlineStyle(arena, swatch, new StyleDeclaration
                        {
                            Width = 10f,
                            Height = 10f,
                            BorderRadius = 3f,
                            Background = swatchColor
                        });
                    }
                    arena.AppendChild(iconWrap, swatch);
                }
                else if (item.Icon != ArcIconName.None)
                {
                    var icon = new ArcIcon { Name = item.Icon, Size = 15f };
                    c.MountChild(icon, iconWrap, ref d);
                    icon.ApplyTheme(arena, in theme, cache);
                }
                else if (showLeadingCheck)
                {
                    var check = new ArcIcon { Name = ArcIconName.Check, Size = 14f };
                    c.MountChild(check, iconWrap, ref d);
                    check.ApplyTheme(arena, in theme, cache);
                }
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

            if (showTrailingCheck)
            {
                var checkWrap = c.CreateElement(ElementTag.Div, "arc-menu-check");
                StyleResolver.SetNodeScope(arena, checkWrap, scopeId);
                if (clsTrailingCheck != 0) arena.ToggleClass(checkWrap, clsTrailingCheck, true);
                arena.AppendChild(btn, checkWrap);

                var check = new ArcIcon { Name = ArcIconName.Check, Size = 14f };
                c.MountChild(check, checkWrap, ref d);
                check.ApplyTheme(arena, in theme, cache);
            }

            if (item.HasChildren)
            {
                var chevronWrap = c.CreateElement(ElementTag.Div, "arc-menu-chevron");
                StyleResolver.SetNodeScope(arena, chevronWrap, scopeId);
                if (clsChevron != 0) arena.ToggleClass(chevronWrap, clsChevron, true);
                arena.AppendChild(btn, chevronWrap);

                var chevron = new ArcIcon { Name = ArcIconName.ChevronRight, Size = 14f };
                c.MountChild(chevron, chevronWrap, ref d);
                chevron.ApplyTheme(arena, in theme, cache);
            }

            void OnClick(RoutedEvent evt)
            {
                if (item.Disabled) return;
                evt.StopPropagation();
                if (item.HasChildren)
                {
                    onSubmenuTriggerClick?.Invoke(itemIndex, btn);
                    return;
                }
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

    public static void ScrollRowIntoView(
        NodeArena arena,
        NodeId panelNode,
        List<(int Index, NodeId Node)> rowNodes,
        int highlightedIndex)
    {
        if (highlightedIndex < 0 || panelNode.IsNone || !arena.IsAlive(panelNode))
        {
            return;
        }

        var bounds = LayoutStyleTable.GetScrollBounds(arena, panelNode);
        if (bounds.MaxScrollY <= 0f)
        {
            return;
        }

        var targetNode = NodeId.None;
        for (var i = 0; i < rowNodes.Count; i++)
        {
            if (rowNodes[i].Index == highlightedIndex)
            {
                targetNode = rowNodes[i].Node;
                break;
            }
        }
        if (targetNode.IsNone || !arena.IsAlive(targetNode))
        {
            return;
        }

        var panelBox = arena.GetBoxModel(panelNode);
        var rowBox = arena.GetBoxModel(targetNode).BorderBox;
        if (panelBox.BorderBox.Height <= 0f || rowBox.Height <= 0f)
        {
            return;
        }

        var padOriginY = panelBox.BorderBox.Y + panelBox.Border.Top;
        var visibleTop = padOriginY + bounds.ScrollOffsetY + panelBox.Padding.Top;
        var visibleBottom = padOriginY + bounds.ScrollOffsetY + bounds.ViewportHeight - panelBox.Padding.Bottom;

        if (rowBox.Y < visibleTop)
        {
            var nextScrollY = rowBox.Y - (padOriginY + panelBox.Padding.Top);
            _ = LayoutStyleTable.SetScrollOffset(arena, panelNode, bounds.ScrollOffsetX, nextScrollY);
        }
        else if (rowBox.Bottom > visibleBottom)
        {
            var nextScrollY = rowBox.Bottom - (padOriginY + bounds.ViewportHeight - panelBox.Padding.Bottom);
            _ = LayoutStyleTable.SetScrollOffset(arena, panelNode, bounds.ScrollOffsetX, nextScrollY);
        }
    }
}
