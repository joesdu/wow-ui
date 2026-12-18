using WowUI.Core;
using WowUI.Style;

namespace WowUI.AntDesign;

/// <summary>Single trail item rendered by <see cref="AntBreadcrumb"/>.</summary>
public sealed record AntBreadcrumbItem(
    string Title,
    string? Href = null,
    AntIconName Icon = AntIconName.None,
    IReadOnlyList<AntMenuItem>? MenuItems = null,
    Action? OnClick = null)
{
    public bool HasDropdown => MenuItems is { Count: > 0 };
}

/// <summary>Ant Design v5 Breadcrumb (<c>AntBreadcrumb.wowui</c> + <c>AntBreadcrumb.wowui.cs</c>).</summary>
public partial class AntBreadcrumb
{
    internal sealed record IndexedBreadcrumb(string Key, int Index, bool IsLast, AntBreadcrumbItem Item);

    private readonly ScopedState<IReadOnlyList<AntBreadcrumbItem>> _items = new(Array.Empty<AntBreadcrumbItem>());
    private WowUI.Controls.PortalOverlayManager? _overlayManager;
    private WowUI.Controls.PortalOverlayManager? _activeOverlays;
    private NodeId _ownedPortalRoot = NodeId.None;
    private WowUI.Controls.OverlayEntry? _menuEntry;

    /// <summary>Optional external overlay manager used when clicking breadcrumb items that define <see cref="AntBreadcrumbItem.MenuItems"/>.</summary>
    public WowUI.Controls.PortalOverlayManager? OverlayManager
    {
        get => _overlayManager;
        set
        {
            _overlayManager = value;
            if (value is not null) _activeOverlays = value;
        }
    }

    /// <summary>Optional callback invoked when an item inside a breadcrumb dropdown menu is clicked.</summary>
    public Action<AntMenuClickInfo>? OnMenuClick { get; set; }

    /// <summary>True while a breadcrumb item's dropdown menu is open.</summary>
    public bool IsMenuOpen => _menuEntry is not null;

    /// <summary>Ordered breadcrumb trail items.</summary>
    public IReadOnlyList<AntBreadcrumbItem> Items
    {
        get => _items.Value;
        set => _items.Value = value ?? Array.Empty<AntBreadcrumbItem>();
    }

    internal IReadOnlyList<IndexedBreadcrumb> IndexedItems
    {
        get
        {
            var src = _items.Value;
            var res = new IndexedBreadcrumb[src.Count];
            for (var i = 0; i < src.Count; i++)
            {
                res[i] = new IndexedBreadcrumb($"{i}:{src[i].Title}", i, i == src.Count - 1, src[i]);
            }
            return res;
        }
    }

    public void CloseMenu()
    {
        if (_menuEntry is not null && _activeOverlays is not null)
        {
            var e = _menuEntry;
            _menuEntry = null;
            _activeOverlays.Close(e, WowUI.Controls.OverlayDismissReason.Programmatic);
        }
    }

    partial void OnBuilding(ref ComponentMountContext ctx, ref DisposableBag disposables)
    {
        AttachArena(ctx.Arena);
        _items.Attach(ref disposables);
    }

    partial void OnBuilt(ref ComponentMountContext ctx, NodeId rootNode, ref DisposableBag disposables)
    {
        var arena = ctx.Arena;
        if (_overlayManager is not null)
        {
            _activeOverlays = _overlayManager;
        }
        else
        {
            _ownedPortalRoot = arena.CreateNode(ElementTag.Portal, "ant-breadcrumb-portal");
            arena.AppendChild(rootNode, _ownedPortalRoot);
            _activeOverlays = new WowUI.Controls.PortalOverlayManager(arena, _ownedPortalRoot);
        }
        disposables.Add(new ActionDisposable(() =>
        {
            CloseMenu();
            _activeOverlays = null;
            _ownedPortalRoot = NodeId.None;
        }));
        ApplyRootSemantics(arena, rootNode, role: SemanticsRole.Group, name: "Breadcrumb");
        BindConfigThemeIfPresent(arena, rootNode, ref disposables);
    }

    protected override void RegisterOwnStyleSheet(NodeArena arena, in ResolvedTheme theme, StyleSheetCache cache, ConfigProvider? config)
    {
        var token = BreadcrumbToken.FromAlias(theme.Alias);
        ActiveStyleSheet = RegisterGeneratedStyleSheet(arena, in theme, in token, cache, 0u);
    }

    private void HandleClick(AntBreadcrumbItem item)
    {
        item.OnClick?.Invoke();
        OnItemClick?.Invoke(item);
        if (item.HasDropdown && item.MenuItems is { Count: > 0 } menuItems && MountedArena is { } arena && _activeOverlays is not null && !RootNode.IsNone)
        {
            CloseMenu();
            var theme = CurrentTheme;
            var cache = ResolveStyleCache();
            _menuEntry = _activeOverlays.OpenAnchored(
                kind: WowUI.Controls.OverlayKind.Dropdown,
                anchorNode: RootNode,
                viewportRect: ResolveViewportRect(default),
                popupWidth: 180f,
                popupHeight: MathF.Max(48f, menuItems.Count * 38f + 8f),
                placement: WowUI.Controls.OverlayPlacement.BottomLeft,
                offset: 4f,
                renderContent: (ref ComponentMountContext c, NodeId host, NodeId before, ref DisposableBag d) =>
                {
                    var menu = new AntMenu
                    {
                        Mode = AntMenuMode.Vertical,
                        Items = menuItems,
                        Selectable = false,
                        OnClick = info =>
                        {
                            OnMenuClick?.Invoke(info);
                            CloseMenu();
                        }
                    };
                    c.MountChild(menu, host, ref d, before);
                    menu.ApplyTheme(arena, in theme, cache);
                },
                onClosed: (_, _) => _menuEntry = null);
        }
    }
}
