using System.Buffers;
using System.Text;
using WowUI.Controls;
using WowUI.Core;
using WowUI.Reactive;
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

    private static readonly ushort ClassItem = CssAtomRegistry.Intern("ant-menu-item");
    private static readonly ushort ClassSubMenuTitle = CssAtomRegistry.Intern("ant-menu-submenu-title");

    private readonly ScopedState<IReadOnlyList<AntMenuItem>> _items = new([]);
    private readonly ScopedState<string[]> _selectedKeys = new([]);
    private readonly ScopedState<string[]> _openKeys = new([]);
    private PortalOverlayManager? _ownedSubMenuOverlays;
    private NodeId _ownedPortalNode = NodeId.None;
    private PortalOverlayManager? _activeSubMenuOverlayManager;
    private OverlayEntry? _activeSubMenuOverlay;
    private string? _activePopupSubMenuKey;
    private AntMenu? _popupSubMenu;
    private bool _suppressPopupCloseSync;
    private bool _syncedPopupMode;
    private string[]? _stashedInlineOpenKeys;

    /// <summary>Optional external <see cref="PortalOverlayManager"/> for popup SubMenus in Horizontal/Vertical/InlineCollapsed modes.</summary>
    public PortalOverlayManager? OverlayManager { get; set; }

    /// <summary>Optional viewport rectangle for popup SubMenu positioning.</summary>
    public LayoutRect ViewportRect { get; set; }

    /// <summary>Set by the parent menu on its popup SubMenu so the Left key can hand control back to the parent.</summary>
    private Action? CloseRequested { get; set; }

    private bool UsesPopupSubMenu => Mode != AntMenuMode.Inline || InlineCollapsed;

    /// <summary>Menu tree items.</summary>
    public IReadOnlyList<AntMenuItem> Items
    {
        get => _items.Value;
        set => _items.Value = value ?? [];
    }

    /// <summary>Currently selected item keys.</summary>
    public IReadOnlyList<string> SelectedKeys
    {
        get => _selectedKeys.Value;
        set => _selectedKeys.Value = value is null ? [] : [.. value];
    }

    /// <summary>
    /// Currently expanded SubMenu keys. In Inline mode each key expands in place; in Horizontal, Vertical and InlineCollapsed modes
    /// the last key that names a SubMenu of this menu opens as a popup, and the remaining keys apply to SubMenus nested inside it.
    /// </summary>
    public IReadOnlyList<string> OpenKeys
    {
        get => _openKeys.Value;
        set => _openKeys.Value = value is null ? [] : [.. value];
    }

    internal IReadOnlyList<FlatMenuRow> VisibleRows
    {
        get
        {
            var src = _items.Value;
            var sel = _selectedKeys.Value;
            var open = _openKeys.Value;
            var rows = new List<FlatMenuRow>(src.Count);
            Flatten(src, depth: 0, pathPrefix: [], sel, open, rows);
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
        var found = FindItem(_items.Peek(), subMenuKey);
        if (found is { Disabled: true })
        {
            return;
        }

        var current = _openKeys.Peek();
        if (UsesPopupSubMenu && found is not null && IsSubMenuRow(subMenuKey))
        {
            // Only one popup chain can be open at a time, so opening a SubMenu here replaces its siblings.
            SetOpenKeys(Array.IndexOf(current, subMenuKey) >= 0 ? [] : [subMenuKey]);
            return;
        }

        var list = new List<string>(current);
        if (!list.Remove(subMenuKey))
        {
            list.Add(subMenuKey);
        }
        SetOpenKeys(list.ToArray());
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
        var arena = ctx.Arena;
        disposables.Add(new ActionDisposable(() =>
        {
            CloseSubMenuPopup();
            _ownedSubMenuOverlays?.Dispose();
            _ownedSubMenuOverlays = null;
            _ownedPortalNode = NodeId.None;
        }));

        var scheduler = ReactiveScheduler.Current;
        _syncedPopupMode = ReactiveScheduler.RunUntracked(() => UsesPopupSubMenu);
        _stashedInlineOpenKeys = null;
        var popupSyncReady = false;
        disposables.Add(new ReactiveEffect(() =>
        {
            _ = _items.Value;
            _ = _openKeys.Value;
            _ = UsesPopupSubMenu;
            if (popupSyncReady)
            {
                _ = ReactiveScheduler.RunUntracked(() =>
                {
                    SyncSubMenuPopup();
                    return 0;
                });
            }
        }, scheduler));
        popupSyncReady = true;
        if (_syncedPopupMode && _openKeys.Peek().Length > 0)
        {
            // The root is not attached to its parent yet, so an initially open SubMenu has to wait for the next frame.
            scheduler.PostToFrame(SyncSubMenuPopup);
        }

        ApplyRootSemantics(arena, rootNode, role: SemanticsRole.List, name: "Menu");
        BindConfigThemeIfPresent(arena, rootNode, ref disposables);
    }

    protected override void RegisterOwnStyleSheet(NodeArena arena, in ResolvedTheme theme, StyleSheetCache cache, ConfigProvider? config)
    {
        var token = MenuToken.FromAlias(theme.Alias);
        ActiveStyleSheet = RegisterGeneratedStyleSheet(arena, in theme, in token, cache, 0u);
        if (_popupSubMenu is not null && !_popupSubMenu.RootNode.IsNone && arena.IsAlive(_popupSubMenu.RootNode))
        {
            _popupSubMenu.ApplyTheme(arena, in theme, cache);
        }
    }

    private AntIconName ResolveSubMenuArrow(bool isOpen, int depth)
    {
        if (Mode == AntMenuMode.Vertical || (Mode == AntMenuMode.Horizontal && depth > 0))
        {
            return AntIconName.Right;
        }
        return isOpen ? AntIconName.Up : AntIconName.Down;
    }

    private static string GetMonogram(string? label)
    {
        if (string.IsNullOrWhiteSpace(label)) return "•";
        var trimmed = label.AsSpan().TrimStart();
        if (trimmed.IsEmpty) return "•";
        if (Rune.DecodeFromUtf16(trimmed, out _, out var charsConsumed) == OperationStatus.Done && charsConsumed > 0)
        {
            return trimmed[..charsConsumed].ToString();
        }
        return trimmed[..1].ToString();
    }

    private static AntMenuItem? FindItem(IReadOnlyList<AntMenuItem> items, string key)
    {
        for (var i = 0; i < items.Count; i++)
        {
            var item = items[i];
            if (string.Equals(item.Key, key, StringComparison.Ordinal)) return item;
            if (item.Children is { Count: > 0 } && FindItem(item.Children, key) is { } nested) return nested;
        }
        return null;
    }

    private void HandleSubMenuClick(RoutedEvent evt, AntMenuItem item, IReadOnlyList<string> keyPath)
    {
        if (item.Disabled) return;
        if (!UsesPopupSubMenu)
        {
            ToggleSubMenu(item.Key);
            return;
        }

        if (_activeSubMenuOverlay is not null && string.Equals(_activePopupSubMenuKey, item.Key, StringComparison.Ordinal))
        {
            CloseSubMenuPopup();
            ClearOpenKeys();
            return;
        }

        if (!OpenSubMenuPopup(item, keyPath, evt.CurrentTarget))
        {
            ToggleSubMenu(item.Key);
        }
    }

    /// <summary>Reconciles the open popup with <see cref="OpenKeys"/>, <see cref="Items"/> and the current mode.</summary>
    private void SyncSubMenuPopup()
    {
        if (!IsMountedAlive || MountedArena is not { } arena)
        {
            return;
        }

        var popupMode = UsesPopupSubMenu;
        if (popupMode != _syncedPopupMode)
        {
            _syncedPopupMode = popupMode;
            if (popupMode)
            {
                // Collapsing an inline menu must not turn every expanded group into a popup; keep them for when it expands again.
                _stashedInlineOpenKeys = _openKeys.Peek();
                ClearOpenKeys();
            }
            else
            {
                CloseSubMenuPopup();
                var stashed = _stashedInlineOpenKeys;
                _stashedInlineOpenKeys = null;
                if (stashed is { Length: > 0 } && _openKeys.Peek().Length == 0)
                {
                    SetOpenKeys(stashed);
                }
            }
        }

        if (!popupMode)
        {
            return;
        }

        var openKeys = _openKeys.Peek();
        var rows = VisibleRows;
        FlatMenuRow? desired = null;
        for (var k = openKeys.Length - 1; k >= 0 && desired is null; k--)
        {
            for (var i = 0; i < rows.Count; i++)
            {
                if (HasPopup(rows[i].Item) && string.Equals(rows[i].Key, openKeys[k], StringComparison.Ordinal))
                {
                    desired = rows[i];
                    break;
                }
            }
        }

        if (desired is null)
        {
            CloseSubMenuPopup();
            return;
        }

        if (_activeSubMenuOverlay is not null
            && _popupSubMenu is { } popup
            && string.Equals(_activePopupSubMenuKey, desired.Key, StringComparison.Ordinal))
        {
            if (!ReferenceEquals(popup._items.Peek(), desired.Item.Children))
            {
                popup.Items = desired.Item.Children!;
            }
            var nested = NestedOpenKeys(openKeys, desired.Key);
            if (!popup._openKeys.Peek().AsSpan().SequenceEqual(nested))
            {
                popup.OpenKeys = nested;
            }
            return;
        }

        _ = OpenSubMenuPopup(desired.Item, desired.KeyPath, FindRowNode(arena, rows, desired.Key));
    }

    private static bool HasPopup(AntMenuItem item)
        => item is { Kind: AntMenuItemKind.SubMenu, Disabled: false, Children.Count: > 0 };

    private IReadOnlyList<FlatMenuRow> PeekRows() => ReactiveScheduler.RunUntracked(() => VisibleRows);

    private bool IsSubMenuRow(string key)
    {
        var rows = PeekRows();
        for (var i = 0; i < rows.Count; i++)
        {
            if (rows[i].Item.Kind == AntMenuItemKind.SubMenu && string.Equals(rows[i].Key, key, StringComparison.Ordinal))
            {
                return true;
            }
        }
        return false;
    }

    private static string[] NestedOpenKeys(string[] openKeys, string subMenuKey)
    {
        var nested = new List<string>(openKeys.Length);
        for (var i = 0; i < openKeys.Length; i++)
        {
            if (!string.Equals(openKeys[i], subMenuKey, StringComparison.Ordinal))
            {
                nested.Add(openKeys[i]);
            }
        }
        return nested.ToArray();
    }

    private void SetOpenKeys(string[] next)
    {
        _openKeys.Value = next;
        OnOpenChange?.Invoke(next);
    }

    private void ClearOpenKeys()
    {
        if (_openKeys.Peek().Length > 0)
        {
            SetOpenKeys([]);
        }
    }

    /// <summary>Mirrors SubMenus opened inside the popup into this menu's <see cref="OpenKeys"/>.</summary>
    private void ApplyNestedOpenKeys(string subMenuKey, IReadOnlyList<string> nestedKeys)
    {
        if (!string.Equals(_activePopupSubMenuKey, subMenuKey, StringComparison.Ordinal))
        {
            return;
        }

        var next = new string[nestedKeys.Count + 1];
        next[0] = subMenuKey;
        for (var i = 0; i < nestedKeys.Count; i++)
        {
            next[i + 1] = nestedKeys[i];
        }
        SetOpenKeys(next);
    }

    /// <summary>Opens <paramref name="item"/>'s children as a popup; returns <see langword="false"/> when there is nothing to show or nowhere to show it.</summary>
    private bool OpenSubMenuPopup(AntMenuItem item, IReadOnlyList<string> keyPath, NodeId anchorNode)
    {
        CloseSubMenuPopup();
        if (item.Children is not { Count: > 0 } children || MountedArena is not { } arena)
        {
            return false;
        }

        var overlays = ResolveSubMenuOverlayManager(arena);
        if (overlays is null)
        {
            return false;
        }

        if (Array.IndexOf(_openKeys.Peek(), item.Key) < 0)
        {
            SetOpenKeys([item.Key]);
        }

        var nestedOpenKeys = NestedOpenKeys(_openKeys.Peek(), item.Key);
        var anchor = !anchorNode.IsNone && arena.IsAlive(anchorNode) ? anchorNode : RootNode;
        var placement = Mode == AntMenuMode.Horizontal && keyPath.Count <= 1
            ? OverlayPlacement.BottomLeft
            : OverlayPlacement.RightTop;
        var estimatedHeight = MathF.Max(48f, (children.Count * 40f) + 12f);
        var viewport = ResolveViewportRect(ViewportRect);
        var subKey = item.Key;
        var parentPath = keyPath;

        _activePopupSubMenuKey = subKey;
        _activeSubMenuOverlayManager = overlays;
        _activeSubMenuOverlay = overlays.OpenAnchored(
            kind: OverlayKind.Dropdown,
            anchorNode: anchor,
            viewportRect: viewport,
            popupWidth: 180f,
            popupHeight: estimatedHeight,
            placement: placement,
            offset: 4f,
            autoFlip: true,
            autoShift: true,
            dismissOnClickOutside: true,
            dismissOnEscape: true,
            renderContent: (ref ComponentMountContext c, NodeId host, NodeId before, ref DisposableBag d) =>
            {
                var subMenu = new AntMenu
                {
                    Mode = AntMenuMode.Vertical,
                    Theme = Theme,
                    Items = children,
                    Selectable = Selectable,
                    Multiple = Multiple,
                    SelectedKeys = _selectedKeys.Peek(),
                    OpenKeys = nestedOpenKeys,
                    OverlayManager = overlays,
                    ViewportRect = viewport,
                    OnOpenChange = nested => ApplyNestedOpenKeys(subKey, nested),
                    CloseRequested = () =>
                    {
                        CloseSubMenuPopup();
                        ClearOpenKeys();
                    },
                    OnClick = info =>
                    {
                        var fullPath = new string[parentPath.Count + info.KeyPath.Count];
                        for (var p = 0; p < parentPath.Count; p++) fullPath[p] = parentPath[p];
                        for (var k = 0; k < info.KeyPath.Count; k++) fullPath[parentPath.Count + k] = info.KeyPath[k];
                        SelectKey(info.Key);
                        OnClick?.Invoke(new AntMenuClickInfo(info.Key, fullPath, info.Item));
                        CloseSubMenuPopup();
                        ClearOpenKeys();
                    }
                };
                _popupSubMenu = subMenu;
                var popupNode = subMenu.Mount(arena, host, before);
                d.Add(new ActionDisposable(() =>
                {
                    subMenu.Unmount(arena);
                    subMenu.Dispose();
                }));
                var theme = CurrentTheme;
                var cache = ResolveStyleCache();
                subMenu.ApplyTheme(arena, in theme, cache);
                StyleResolver.ResolveTree(arena, popupNode);
            },
            onClosed: (_, reason) =>
            {
                _activeSubMenuOverlay = null;
                _activeSubMenuOverlayManager = null;
                _activePopupSubMenuKey = null;
                _popupSubMenu = null;
                if (!_suppressPopupCloseSync && reason != OverlayDismissReason.OverlayLayerDisposed)
                {
                    ClearOpenKeys();
                }
            });
        return true;
    }

    private PortalOverlayManager? ResolveSubMenuOverlayManager(NodeArena arena)
    {
        if (OverlayManager is not null) return OverlayManager;
        if (PortalOverlayManager.TryGetForArena(arena) is { } ambient) return ambient;
        if (_ownedSubMenuOverlays is not null) return _ownedSubMenuOverlays;
        if (RootNode.IsNone || !arena.IsAlive(RootNode)) return null;
        var portalNode = arena.CreateNode(ElementTag.Portal, "ant-menu-portal");
        arena.AppendChild(RootNode, portalNode);
        _ownedPortalNode = portalNode;
        _ownedSubMenuOverlays = new PortalOverlayManager(arena, portalNode);
        return _ownedSubMenuOverlays;
    }

    private void CloseSubMenuPopup()
    {
        if (_activeSubMenuOverlay is not null)
        {
            var entry = _activeSubMenuOverlay;
            // The manager that opened the popup, not a fresh lookup: MountedArena is already cleared when the menu unmounts.
            var overlays = _activeSubMenuOverlayManager;
            _activeSubMenuOverlay = null;
            _activeSubMenuOverlayManager = null;
            _activePopupSubMenuKey = null;
            _popupSubMenu = null;
            if (overlays is not null)
            {
                _suppressPopupCloseSync = true;
                try
                {
                    overlays.Close(entry, OverlayDismissReason.Programmatic);
                }
                finally
                {
                    _suppressPopupCloseSync = false;
                }
            }
        }
    }

    private void HandleItemClick(AntMenuItem item, IReadOnlyList<string> keyPath)
    {
        if (item.Disabled) return;
        SelectKey(item.Key);
        OnClick?.Invoke(new AntMenuClickInfo(item.Key, keyPath, item));
    }

    /// <summary>Collects the interactive row nodes in document order; they line up with the Item/SubMenu entries of <see cref="VisibleRows"/>.</summary>
    private void CollectRowNodes(NodeArena arena, NodeId parent, List<NodeId> dest)
    {
        var child = arena.GetTopology(parent).FirstChild;
        while (!child.IsNone && arena.IsAlive(child))
        {
            if (arena.HasClassAtom(child, ClassItem) || arena.HasClassAtom(child, ClassSubMenuTitle))
            {
                dest.Add(child);
            }
            else if (child != _ownedPortalNode)
            {
                CollectRowNodes(arena, child, dest);
            }
            child = arena.GetTopology(child).NextSibling;
        }
    }

    private NodeId FindRowNode(NodeArena arena, IReadOnlyList<FlatMenuRow> rows, string key)
    {
        var nodes = new List<NodeId>(rows.Count);
        CollectRowNodes(arena, RootNode, nodes);
        var nodeIndex = 0;
        for (var i = 0; i < rows.Count && nodeIndex < nodes.Count; i++)
        {
            if (rows[i].Item.Kind is not (AntMenuItemKind.Item or AntMenuItemKind.SubMenu))
            {
                continue;
            }
            if (string.Equals(rows[i].Key, key, StringComparison.Ordinal))
            {
                return nodes[nodeIndex];
            }
            nodeIndex++;
        }
        return NodeId.None;
    }

    private FlatMenuRow? FindRowContaining(NodeArena arena, IReadOnlyList<FlatMenuRow> rows, NodeId target)
    {
        var nodes = new List<NodeId>(rows.Count);
        CollectRowNodes(arena, RootNode, nodes);
        var cur = target;
        while (!cur.IsNone && arena.IsAlive(cur) && cur != RootNode)
        {
            var nodeIndex = nodes.IndexOf(cur);
            if (nodeIndex >= 0)
            {
                for (var i = 0; i < rows.Count; i++)
                {
                    if (rows[i].Item.Kind is (AntMenuItemKind.Item or AntMenuItemKind.SubMenu) && nodeIndex-- == 0)
                    {
                        return rows[i];
                    }
                }
                return null;
            }
            cur = arena.GetTopology(cur).Parent;
        }
        return null;
    }

    private void FocusRow(NodeArena arena, IReadOnlyList<FlatMenuRow> rows, string key)
    {
        var node = FindRowNode(arena, rows, key);
        var focusManager = OverlayManager?.FocusManager ?? PortalOverlayManager.TryGetForArena(arena)?.FocusManager;
        if (!node.IsNone && focusManager is not null)
        {
            _ = focusManager.Focus(node, FocusOrigin.Keyboard);
        }
    }

    private void FocusFirstRow()
    {
        if (MountedArena is not { } arena)
        {
            return;
        }

        var rows = PeekRows();
        for (var i = 0; i < rows.Count; i++)
        {
            if (IsKeyboardReachable(rows[i].Item, includeSubMenus: true))
            {
                _keyboardFocusKey = rows[i].Key;
                FocusRow(arena, rows, rows[i].Key);
                return;
            }
        }
    }

    private static bool IsKeyboardReachable(AntMenuItem item, bool includeSubMenus)
        => !item.Disabled && (item.Kind == AntMenuItemKind.Item || (includeSubMenus && HasPopup(item)));

    private void OpenSubMenuFromKeyboard(NodeArena arena, IReadOnlyList<FlatMenuRow> rows, FlatMenuRow row)
    {
        _keyboardFocusKey = row.Key;
        if (_activeSubMenuOverlay is null || !string.Equals(_activePopupSubMenuKey, row.Key, StringComparison.Ordinal))
        {
            // Focus the title first so closing the popup returns focus to it.
            FocusRow(arena, rows, row.Key);
            if (!OpenSubMenuPopup(row.Item, row.KeyPath, FindRowNode(arena, rows, row.Key)))
            {
                ToggleSubMenu(row.Key);
                return;
            }
        }
        _popupSubMenu?.FocusFirstRow();
    }

    private void HandleKeyDown(RoutedEvent evt)
    {
        // A popup hosted in our own portal is a DOM descendant, so keys it already handled still bubble up to this root.
        if (evt.IsDefaultPrevented || MountedArena is not { } arena || IsInsideOwnedPortal(arena, evt.Target))
        {
            return;
        }

        var key = (VirtualKey)evt.KeyCode;
        if (key == VirtualKey.Left && Mode != AntMenuMode.Horizontal && CloseRequested is { } closeRequested)
        {
            evt.PreventDefault();
            closeRequested();
            return;
        }

        var popupMode = UsesPopupSubMenu;
        var selectable = new List<FlatMenuRow>();
        var rows = VisibleRows;
        for (var i = 0; i < rows.Count; i++)
        {
            if (IsKeyboardReachable(rows[i].Item, includeSubMenus: popupMode))
            {
                selectable.Add(rows[i]);
            }
        }
        if (selectable.Count == 0) return;

        var selected = _selectedKeys.Peek();
        var activeKey = _keyboardFocusKey ?? (selected.Length > 0 ? selected[0] : null);
        var currentIdx = IndexOfRow(selectable, activeKey);
        if (popupMode && FindRowContaining(arena, rows, evt.Target) is { } focusedRow
            && (HasPopup(focusedRow.Item) || (currentIdx >= 0 && HasPopup(selectable[currentIdx].Item))))
        {
            // SubMenu titles take real focus, so for them the focused row wins over the remembered one.
            var focusedIdx = IndexOfRow(selectable, focusedRow.Key);
            currentIdx = focusedIdx >= 0 ? focusedIdx : currentIdx;
        }

        var nextKey = Mode == AntMenuMode.Horizontal ? VirtualKey.Right : VirtualKey.Down;
        var prevKey = Mode == AntMenuMode.Horizontal ? VirtualKey.Left : VirtualKey.Up;
        var openKey = Mode == AntMenuMode.Horizontal ? VirtualKey.Down : VirtualKey.Right;
        if (key == nextKey)
        {
            MoveTo(currentIdx < 0 ? 0 : (currentIdx + 1) % selectable.Count);
            evt.PreventDefault();
        }
        else if (key == prevKey)
        {
            MoveTo(currentIdx <= 0 ? selectable.Count - 1 : currentIdx - 1);
            evt.PreventDefault();
        }
        else if (key == openKey && currentIdx >= 0 && HasPopup(selectable[currentIdx].Item))
        {
            evt.PreventDefault();
            OpenSubMenuFromKeyboard(arena, rows, selectable[currentIdx]);
        }
        else if (key is VirtualKey.Enter or VirtualKey.Space)
        {
            var targetIdx = currentIdx >= 0 ? currentIdx : 0;
            var target = selectable[targetIdx];
            if (HasPopup(target.Item))
            {
                evt.PreventDefault();
                OpenSubMenuFromKeyboard(arena, rows, target);
                return;
            }
            _keyboardFocusKey = target.Item.Key;
            if (Selectable) SelectKey(target.Item.Key);
            OnClick?.Invoke(new AntMenuClickInfo(target.Item.Key, target.KeyPath, target.Item));
            evt.PreventDefault();
        }

        void MoveTo(int index)
        {
            var row = selectable[index];
            _keyboardFocusKey = row.Key;
            var touchesSubMenu = HasPopup(row.Item) || (currentIdx >= 0 && HasPopup(selectable[currentIdx].Item));
            if (Selectable && row.Item.Kind == AntMenuItemKind.Item) SelectKey(row.Key);
            if (touchesSubMenu) FocusRow(arena, rows, row.Key);
        }
    }

    private static int IndexOfRow(List<FlatMenuRow> rows, string? key)
    {
        if (string.IsNullOrEmpty(key)) return -1;
        for (var i = 0; i < rows.Count; i++)
        {
            if (string.Equals(rows[i].Key, key, StringComparison.Ordinal)) return i;
        }
        return -1;
    }

    private bool IsInsideOwnedPortal(NodeArena arena, NodeId node)
    {
        if (_ownedPortalNode.IsNone) return false;
        var cur = node;
        while (!cur.IsNone && arena.IsAlive(cur) && cur != RootNode)
        {
            if (cur == _ownedPortalNode) return true;
            cur = arena.GetTopology(cur).Parent;
        }
        return false;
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
        var indent = InlineCollapsed ? 12f : 16f + (depth * InlineIndent);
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
                else if (item.Kind == AntMenuItemKind.SubMenu && isOpen && !UsesPopupSubMenu)
                {
                    Flatten(item.Children, depth + 1, path, selectedKeys, openKeys, dest);
                }
            }
        }
    }
}
