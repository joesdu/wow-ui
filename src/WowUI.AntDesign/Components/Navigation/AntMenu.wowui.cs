using WowUI.Core;
using WowUI.Style;

namespace WowUI.AntDesign;

/// <summary>Layout mode of <see cref="AntMenu"/>.</summary>
public enum AntMenuMode : byte
{
    Vertical = 0,
    Horizontal = 1,
    Inline = 2
}

/// <summary>Structural kind of an <see cref="AntMenuItem"/>.</summary>
public enum AntMenuItemKind : byte
{
    Item = 0,
    SubMenu = 1,
    Group = 2,
    Divider = 3
}

/// <summary>Menu item descriptor supporting leaf items, nested sub-menus, groups, and dividers.</summary>
public sealed record AntMenuItem(
    string Key,
    string Label = "",
    AntIconName Icon = AntIconName.None,
    bool Disabled = false,
    bool Danger = false,
    AntMenuItemKind Kind = AntMenuItemKind.Item,
    IReadOnlyList<AntMenuItem>? Children = null)
{
    public static AntMenuItem Divider(string key) => new(key, Kind: AntMenuItemKind.Divider);
    public static AntMenuItem Group(string key, string label, IReadOnlyList<AntMenuItem> children)
        => new(key, label, Kind: AntMenuItemKind.Group, Children: children);
    public static AntMenuItem SubMenu(string key, string label, IReadOnlyList<AntMenuItem> children, AntIconName icon = AntIconName.None, bool disabled = false)
        => new(key, label, icon, disabled, Kind: AntMenuItemKind.SubMenu, Children: children);
}

/// <summary>Payload passed to <see cref="AntMenu.OnClick"/> and <see cref="AntDropdown.OnMenuClick"/>.</summary>
public readonly record struct AntMenuClickInfo(string Key, IReadOnlyList<string> KeyPath, AntMenuItem Item);

/// <summary>
/// Ant Design v5 Menu (<c>AntMenu.wowui</c> + <c>AntMenu.wowui.cs</c>) supporting Horizontal, Vertical,
/// and Inline modes, nested SubMenus, Groups, Dividers, Light/Dark themes, single/multiple selection,
/// InlineCollapsed, and keyboard navigation.
/// </summary>
public partial class AntMenu
{
    internal sealed record FlatMenuRow(
        string Key,
        AntMenuItem Item,
        int Depth,
        bool IsSelected,
        bool IsOpen,
        IReadOnlyList<string> KeyPath,
        EdgeInsets Padding);

    private readonly ScopedState<IReadOnlyList<AntMenuItem>> _items = new(Array.Empty<AntMenuItem>());
    private readonly ScopedState<string[]> _selectedKeys = new(Array.Empty<string>());
    private readonly ScopedState<string[]> _openKeys = new(Array.Empty<string>());

    /// <summary>Menu tree items.</summary>
    public IReadOnlyList<AntMenuItem> Items
    {
        get => _items.Value;
        set => _items.Value = value ?? Array.Empty<AntMenuItem>();
    }

    /// <summary>Currently selected item keys.</summary>
    public IReadOnlyList<string> SelectedKeys
    {
        get => _selectedKeys.Value;
        set => _selectedKeys.Value = value is null ? Array.Empty<string>() : [.. value];
    }

    /// <summary>Currently expanded SubMenu keys.</summary>
    public IReadOnlyList<string> OpenKeys
    {
        get => _openKeys.Value;
        set => _openKeys.Value = value is null ? Array.Empty<string>() : [.. value];
    }

    internal IReadOnlyList<FlatMenuRow> VisibleRows
    {
        get
        {
            var src = _items.Value;
            var sel = _selectedKeys.Value;
            var open = _openKeys.Value;
            var rows = new List<FlatMenuRow>(src.Count);
            Flatten(src, depth: 0, pathPrefix: Array.Empty<string>(), sel, open, rows);
            return rows;
        }
    }

    /// <summary>Selects <paramref name="key"/> programmatically.</summary>
    public void SelectKey(string key)
    {
        if (!Selectable) return;
        var current = _selectedKeys.Peek();
        string[] next;
        if (Multiple)
        {
            var list = new List<string>(current);
            if (!list.Remove(key)) list.Add(key);
            next = list.ToArray();
        }
        else
        {
            next = [key];
        }
        _selectedKeys.Value = next;
        OnSelect?.Invoke(next);
    }

    /// <summary>Expands or collapses the SubMenu identified by <paramref name="subMenuKey"/>.</summary>
    public void ToggleSubMenu(string subMenuKey)
    {
        var current = _openKeys.Peek();
        var list = new List<string>(current);
        if (!list.Remove(subMenuKey))
        {
            list.Add(subMenuKey);
        }
        var next = list.ToArray();
        _openKeys.Value = next;
        OnOpenChange?.Invoke(next);
    }

    partial void OnBuilding(ref ComponentMountContext ctx, ref DisposableBag disposables)
    {
        AttachArena(ctx.Arena);
        _items.Attach(ref disposables);
        _selectedKeys.Attach(ref disposables);
        _openKeys.Attach(ref disposables);
    }

    partial void OnBuilt(ref ComponentMountContext ctx, NodeId rootNode, ref DisposableBag disposables)
    {
        ApplyRootSemantics(ctx.Arena, rootNode, role: SemanticsRole.List, name: "Menu");
        BindConfigThemeIfPresent(ctx.Arena, rootNode, ref disposables);
    }

    protected override void RegisterOwnStyleSheet(NodeArena arena, in ResolvedTheme theme, StyleSheetCache cache, ConfigProvider? config)
    {
        var token = MenuToken.FromAlias(theme.Alias);
        ActiveStyleSheet = RegisterGeneratedStyleSheet(arena, in theme, in token, cache, 0u);
    }

    private void HandleItemClick(AntMenuItem item, IReadOnlyList<string> keyPath)
    {
        if (item.Disabled) return;
        SelectKey(item.Key);
        OnClick?.Invoke(new AntMenuClickInfo(item.Key, keyPath, item));
    }

    private void HandleKeyDown(RoutedEvent evt)
    {
        var key = (VirtualKey)evt.KeyCode;
        var selectable = new List<FlatMenuRow>();
        var rows = VisibleRows;
        for (var i = 0; i < rows.Count; i++)
        {
            if (rows[i].Item.Kind == AntMenuItemKind.Item && !rows[i].Item.Disabled)
            {
                selectable.Add(rows[i]);
            }
        }
        if (selectable.Count == 0) return;

        var selected = _selectedKeys.Peek();
        var activeKey = _keyboardFocusKey ?? (selected.Length > 0 ? selected[0] : null);
        var currentIdx = -1;
        if (!string.IsNullOrEmpty(activeKey))
        {
            for (var i = 0; i < selectable.Count; i++)
            {
                if (string.Equals(selectable[i].Item.Key, activeKey, StringComparison.Ordinal))
                {
                    currentIdx = i;
                    break;
                }
            }
        }

        var nextKey = Mode == AntMenuMode.Horizontal ? VirtualKey.Right : VirtualKey.Down;
        var prevKey = Mode == AntMenuMode.Horizontal ? VirtualKey.Left : VirtualKey.Up;
        if (key == nextKey)
        {
            var nextIdx = currentIdx < 0 ? 0 : (currentIdx + 1) % selectable.Count;
            var next = selectable[nextIdx];
            _keyboardFocusKey = next.Item.Key;
            if (Selectable) SelectKey(next.Item.Key);
            evt.PreventDefault();
        }
        else if (key == prevKey)
        {
            var prevIdx = currentIdx <= 0 ? selectable.Count - 1 : currentIdx - 1;
            var prev = selectable[prevIdx];
            _keyboardFocusKey = prev.Item.Key;
            if (Selectable) SelectKey(prev.Item.Key);
            evt.PreventDefault();
        }
        else if (key is VirtualKey.Enter or VirtualKey.Space)
        {
            var targetIdx = currentIdx >= 0 ? currentIdx : 0;
            var target = selectable[targetIdx];
            _keyboardFocusKey = target.Item.Key;
            if (Selectable) SelectKey(target.Item.Key);
            OnClick?.Invoke(new AntMenuClickInfo(target.Item.Key, target.KeyPath, target.Item));
            evt.PreventDefault();
        }
    }

    private string? _keyboardFocusKey;

    private void Flatten(
        IReadOnlyList<AntMenuItem> items,
        int depth,
        string[] pathPrefix,
        string[] selectedKeys,
        string[] openKeys,
        List<FlatMenuRow> dest)
    {
        var indent = InlineCollapsed ? 12f : 16f + depth * InlineIndent;
        for (var i = 0; i < items.Count; i++)
        {
            var item = items[i];
            var path = new string[pathPrefix.Length + 1];
            Array.Copy(pathPrefix, path, pathPrefix.Length);
            path[pathPrefix.Length] = item.Key;

            var isSel = Array.IndexOf(selectedKeys, item.Key) >= 0;
            var isOpen = Array.IndexOf(openKeys, item.Key) >= 0;
            var pad = Mode == AntMenuMode.Horizontal
                ? new EdgeInsets(0f, 16f, 0f, 16f)
                : new EdgeInsets(0f, 16f, 0f, indent);

            dest.Add(new FlatMenuRow(item.Key, item, depth, isSel, isOpen, path, pad));

            if (item.Children is { Count: > 0 })
            {
                if (item.Kind == AntMenuItemKind.Group)
                {
                    Flatten(item.Children, depth, pathPrefix, selectedKeys, openKeys, dest);
                }
                else if (item.Kind == AntMenuItemKind.SubMenu && isOpen && !InlineCollapsed)
                {
                    Flatten(item.Children, depth + 1, path, selectedKeys, openKeys, dest);
                }
            }
        }
    }
}
