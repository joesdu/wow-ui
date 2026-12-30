using WowUI.Controls;
using WowUI.Core;
using WowUI.Layout;
using WowUI.Style;

namespace WowUI.AntDesign;

/// <summary>
/// Ant Design v5 TreeSelect (<c>AntTreeSelect.wowui</c> + <c>AntTreeSelect.wowui.cs</c>)
/// hosting an <see cref="AntTree"/> inside an anchored <see cref="PortalOverlayManager"/> dropdown
/// supporting single/multiple selection, checkable cascade, and search filtering.
/// </summary>
public partial class AntTreeSelect : IAntFormStatusTarget
{
    private readonly ScopedState<string[]> _selectedKeys = new([]);
    private NodeId _triggerNode = NodeId.None;
    private PortalOverlayManager? _activeOverlays;
    private NodeId _ownedPortalRoot = NodeId.None;
    private OverlayEntry? _openEntry;

    /// <summary>Validation status highlight (<c>Default</c>, <c>Warning</c>, or <c>Error</c>).</summary>
    public AntFormStatus Status { get; set; } = AntFormStatus.Default;

    /// <summary>Tree data rendered inside the dropdown.</summary>
    public IReadOnlyList<AntTreeNode> TreeData { get; set; } = [];

    /// <summary>Optional external <see cref="PortalOverlayManager"/>.</summary>
    public PortalOverlayManager? OverlayManager
    {
        get;
        set
        {
            if (ReferenceEquals(field, value)) return;
            field = value;
            if (MountedArena is { } arena && value is not null && !ReferenceEquals(_activeOverlays, value))
            {
                CloseDropdown();
                _activeOverlays = value;
                if (!_ownedPortalRoot.IsNone && arena.IsAlive(_ownedPortalRoot))
                {
                    arena.DestroySubtree(_ownedPortalRoot);
                    _ownedPortalRoot = NodeId.None;
                }
            }
        }
    }

    /// <summary>Optional viewport rectangle for popup positioning (auto-detected from root arena bounds when unset).</summary>
    public LayoutRect ViewportRect { get; set; }

    /// <summary>Selected node keys.</summary>
    public IReadOnlyList<string> SelectedKeys
    {
        get => _selectedKeys.Value;
        set => _selectedKeys.Value = value is null ? [] : [.. value];
    }

    /// <summary>True while the tree dropdown is open.</summary>
    public bool IsDropdownOpen => _openEntry is not null;

    /// <summary>Inner mounted <see cref="AntTree"/> while open.</summary>
    public AntTree? PopupTree { get; private set; }

    private bool HasSelection => _selectedKeys.Value.Length > 0;

    public string DisplayText
    {
        get
        {
            var keys = _selectedKeys.Value;
            if (keys.Length == 0) return Placeholder ?? AntConfigContext.GetLocale(MountedArena).SelectPlaceholder;
            var titles = new string[keys.Length];
            for (var i = 0; i < keys.Length; i++)
            {
                titles[i] = FindTitle(TreeData, keys[i]) ?? keys[i];
            }
            return string.Join(", ", titles);
        }
    }

    public void SelectKeys(IReadOnlyList<string> keys)
    {
        if (Disabled) return;
        var next = keys is null ? Array.Empty<string>() : [.. keys];
        _selectedKeys.Value = next;
        OnChange?.Invoke(next);
    }

    public void Clear()
    {
        SelectKeys([]);
        CloseDropdown();
    }

    public void OpenDropdown()
    {
        if (Disabled || _openEntry is not null || MountedArena is not { } arena || _activeOverlays is null || _triggerNode.IsNone) return;

        var clsDrop = CssAtomRegistry.Intern("ant-tree-select-dropdown");
        var rowEstimate = Math.Max(2, CountTreeNodes(TreeData));
        var popupHeight = MathF.Min(240f, (rowEstimate * 30f) + 16f);
        var anchorRect = OverlayPositioner.ComputeNodeViewportRect(arena, _triggerNode);
        var popupWidth = MathF.Max(260f, anchorRect.Width);

        _openEntry = _activeOverlays.OpenAnchored(
            kind: OverlayKind.Dropdown,
            anchorNode: _triggerNode,
            viewportRect: ResolveViewportRect(ViewportRect),
            popupWidth: popupWidth,
            popupHeight: popupHeight,
            placement: OverlayPlacement.BottomLeft,
            offset: 4f,
            renderContent: (ref ComponentMountContext c, NodeId host, NodeId before, ref DisposableBag d) =>
            {
                var box = c.CreateElement(ElementTag.ScrollView, "ant-tree-select-dropdown");
                StyleResolver.SetNodeScope(arena, box, StyleKey.ScopeId);
                arena.ToggleClass(box, clsDrop, true);
                ref var boxExt = ref LayoutStyleTable.Edit(arena, box);
                boxExt.Width = LayoutLength.Px(popupWidth);
                boxExt.MaxHeight = LayoutLength.Px(240f);
                c.AttachChild(host, box, before);

                var scroller = new ScrollViewController(arena, box, ScrollPhysicsProfile.DesktopSmooth, OverflowMode.Hidden, OverflowMode.Scroll, attachWheelListener: false);
                d.Add(scroller);
                void OnTreeWheel(RoutedEvent evt)
                {
                    if (evt.DeltaY == 0f) return;
                    scroller.ScrollTo(0f, scroller.ScrollOffsetY + evt.DeltaY, animated: false);
                    evt.StopPropagation();
                }
                arena.AddEventListener(box, EventKind.Scroll, OnTreeWheel);
                d.Add(new ActionDisposable(() => { if (arena.IsAlive(box)) arena.RemoveEventListener(box, EventKind.Scroll, OnTreeWheel); }));

                var theme = CurrentTheme;
                var cache = ResolveStyleCache();

                AntInput? searchInput = null;
                if (ShowSearch)
                {
                    searchInput = new AntInput
                    {
                        Placeholder = "Search...",
                        Size = AntControlSize.Small,
                        AllowClear = true
                    };
                    c.MountChild(searchInput, box, ref d);
                    searchInput.ApplyTheme(arena, in theme, cache);
                }

                var tree = new AntTree
                {
                    TreeData = TreeData,
                    Checkable = TreeCheckable,
                    ToggleCheckOnNodeClick = TreeCheckable,
                    Multiple = Multiple || TreeCheckable,
                    DefaultExpandAll = TreeDefaultExpandAll,
                    SelectedKeys = _selectedKeys.Peek(),
                    CheckedKeys = TreeCheckable ? _selectedKeys.Peek() : [],
                    OnSelect = keys =>
                    {
                        if (!TreeCheckable)
                        {
                            SelectKeys(keys);
                            if (!Multiple) CloseDropdown();
                        }
                    },
                    OnCheck = (checkedKeys, _) =>
                    {
                        if (TreeCheckable) SelectKeys(checkedKeys);
                    }
                };
                if (searchInput is not null)
                {
                    searchInput.ValueChanged += query => tree.SearchValue = query;
                }
                PopupTree = tree;
                c.MountChild(tree, box, ref d);
                tree.ApplyTheme(arena, in theme, cache);
                StyleResolver.ResolveTree(arena, box);
            },
            onClosed: (_, _) => { _openEntry = null; PopupTree = null; });
    }

    public void CloseDropdown()
    {
        if (_openEntry is not null && _activeOverlays is not null)
        {
            var e = _openEntry;
            _openEntry = null;
            PopupTree = null;
            _activeOverlays.Close(e, OverlayDismissReason.Programmatic);
        }
    }

    public void ToggleDropdown()
    {
        if (IsDropdownOpen) CloseDropdown();
        else OpenDropdown();
    }

    private static int CountTreeNodes(IReadOnlyList<AntTreeNode> nodes)
    {
        var total = 0;
        for (var i = 0; i < nodes.Count; i++)
        {
            total++;
            if (nodes[i].Children is { Count: > 0 } children) total += CountTreeNodes(children);
        }
        return total;
    }

    private static string? FindTitle(IReadOnlyList<AntTreeNode> nodes, string key)
    {
        for (var i = 0; i < nodes.Count; i++)
        {
            if (string.Equals(nodes[i].Key, key, StringComparison.Ordinal)) return nodes[i].Title;
            if (nodes[i].Children is { Count: > 0 } children)
            {
                var found = FindTitle(children, key);
                if (found is not null) return found;
            }
        }
        return null;
    }

    private void HandleClearClick(RoutedEvent evt)
    {
        evt.StopPropagation();
        Clear();
    }

    partial void OnBuilding(ref ComponentMountContext ctx, ref DisposableBag disposables)
    {
        AttachArena(ctx.Arena);
        _selectedKeys.Attach(ref disposables);
    }

    partial void OnBuilt(ref ComponentMountContext ctx, NodeId rootNode, ref DisposableBag disposables)
    {
        var arena = ctx.Arena;
        if (OverlayManager is not null) _activeOverlays = OverlayManager;
        else if (PortalOverlayManager.TryGetForArena(arena) is { } ambientOverlays) _activeOverlays = ambientOverlays;
        else
        {
            _ownedPortalRoot = arena.CreateNode(ElementTag.Portal, "ant-treeselect-portal");
            arena.AppendChild(rootNode, _ownedPortalRoot);
            var ownedOverlays = new PortalOverlayManager(arena, _ownedPortalRoot);
            _activeOverlays = ownedOverlays;
            disposables.Add(ownedOverlays);
        }

        disposables.Add(new ActionDisposable(() =>
        {
            CloseDropdown();
            _activeOverlays = null;
            _ownedPortalRoot = NodeId.None;
        }));
        ApplyRootSemantics(arena, rootNode, role: SemanticsRole.Button, name: !string.IsNullOrEmpty(Placeholder) ? Placeholder : "Tree Select", isEnabled: !Disabled, isFocusable: !Disabled);
        BindConfigThemeIfPresent(arena, rootNode, ref disposables);
    }

    protected override void RegisterOwnStyleSheet(NodeArena arena, in ResolvedTheme theme, StyleSheetCache cache, ConfigProvider? config)
    {
        var token = CascaderToken.FromAlias(theme.Alias);
        ActiveStyleSheet = RegisterGeneratedStyleSheet(arena, in theme, in token, cache, 0u);
        if (_openEntry is { IsOpen: true } entry && arena.IsAlive(entry.ContentNode))
        {
            StyleResolver.ResolveTree(arena, entry.ContentNode);
        }
    }
}
