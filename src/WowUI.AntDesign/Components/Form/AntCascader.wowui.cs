using WowUI.Controls;
using WowUI.Core;
using WowUI.Layout;
using WowUI.Style;

namespace WowUI.AntDesign;

/// <summary>Trigger interaction expanding child columns in <see cref="AntCascader"/>.</summary>
public enum AntCascaderExpandTrigger : byte
{
    Click = 0,
    Hover = 1
}

/// <summary>Hierarchical option node for <see cref="AntCascader"/>.</summary>
public sealed record AntCascaderOption(
    string Value,
    string Label,
    IReadOnlyList<AntCascaderOption>? Children = null,
    bool Disabled = false);

/// <summary>
/// Ant Design v5 Cascader (<c>AntCascader.wowui</c> + <c>AntCascader.wowui.cs</c>)
/// rendering multi-level cascading menus in <see cref="PortalOverlayManager"/> with Click/Hover expansion,
/// <see cref="ChangeOnSelect"/>, full-path search flattening, and customizable <see cref="DisplayRender"/>.
/// </summary>
public partial class AntCascader : IAntFormStatusTarget
{
    private readonly ScopedState<string[]> _selectedPath = new([]);
    private readonly ScopedState<List<string[]>> _multiplePaths = new([]);
    private readonly List<string> _activeExpandPath = [];
    private string _searchQuery = string.Empty;
    private NodeId _triggerNode = NodeId.None;
    private PortalOverlayManager? _activeOverlays;
    private NodeId _ownedPortalRoot = NodeId.None;
    private OverlayEntry? _openEntry;

    /// <summary>Validation status highlight (<c>Default</c>, <c>Warning</c>, or <c>Error</c>).</summary>
    public AntFormStatus Status { get; set; } = AntFormStatus.Default;

    /// <summary>All selected paths when <see cref="Multiple"/> is <see langword="true"/>.</summary>
    public IReadOnlyList<string[]> SelectedPaths => _multiplePaths.Value;

    /// <summary>Root cascader option tree.</summary>
    public IReadOnlyList<AntCascaderOption> Options { get; set; } = [];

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

    /// <summary>Current selected value path (from root to selected leaf/node).</summary>
    public IReadOnlyList<string> SelectedPath
    {
        get => _selectedPath.Value;
        set => _selectedPath.Value = value is null ? [] : [.. value];
    }

    /// <summary>True while the cascading popup is open.</summary>
    public bool IsDropdownOpen => _openEntry is not null;

    private bool HasSelection => _selectedPath.Value.Length > 0;

    /// <summary>Formatted display text for the active selected path (defaults to <c>"Label 1 / Label 2"</c>).</summary>
    public string DisplayText
    {
        get
        {
            var path = _selectedPath.Value;
            if (path.Length == 0) return Placeholder ?? AntConfigContext.GetLocale(MountedArena).SelectPlaceholder;
            var labels = ResolveLabels(path);
            return DisplayRender is not null ? DisplayRender(labels) : string.Join(" / ", labels);
        }
    }

    /// <summary>Selects a full value path programmatically and notifies <see cref="OnChange"/>.</summary>
    public void SelectPath(IReadOnlyList<string> path)
    {
        if (Disabled) return;
        var next = path is null ? Array.Empty<string>() : [.. path];
        _selectedPath.Value = next;
        _activeExpandPath.Clear();
        _activeExpandPath.AddRange(next);
        OnChange?.Invoke(next);
    }

    /// <summary>Searches all flattened root-to-leaf paths matching <paramref name="query"/>.</summary>
    public IReadOnlyList<(string[] Values, string DisplayLabel)> SearchPaths(string query)
    {
        var results = new List<(string[], string)>();
        CollectPaths(Options, [], [], query ?? string.Empty, results);
        return results;
    }

    public void Clear()
    {
        SelectPath([]);
        CloseDropdown();
    }

    public void OpenDropdown()
    {
        if (Disabled) return;
        if (_activeExpandPath.Count == 0 && _selectedPath.Peek().Length > 0)
        {
            _activeExpandPath.AddRange(_selectedPath.Peek());
        }
        RebuildDropdown();
    }

    public void CloseDropdown()
    {
        if (_openEntry is not null && _activeOverlays is not null)
        {
            var e = _openEntry;
            _openEntry = null;
            _activeOverlays.Close(e, OverlayDismissReason.Programmatic);
        }
    }

    public void ToggleDropdown()
    {
        if (IsDropdownOpen) CloseDropdown();
        else OpenDropdown();
    }

    private void RebuildDropdown()
    {
        CloseDropdown();
        if (MountedArena is not { } arena || _activeOverlays is null || _triggerNode.IsNone || Options.Count == 0) return;

        var columns = BuildActiveColumns();
        var clsMenus = CssAtomRegistry.Intern("ant-cascader-menus");
        var clsMenu = CssAtomRegistry.Intern("ant-cascader-menu");
        var clsItem = CssAtomRegistry.Intern("ant-cascader-menu-item");
        var clsActive = CssAtomRegistry.Intern("ant-cascader-menu-item-active");

        var cascaderToken = CascaderToken.FromAlias(CurrentTheme.Alias);
        var maxItems = 1;
        for (var i = 0; i < columns.Count; i++)
        {
            if (columns[i].Count > maxItems) maxItems = columns[i].Count;
        }
        var popupHeight = MathF.Min(cascaderToken.DropdownHeight, (maxItems * 36f) + 16f);

        _openEntry = _activeOverlays.OpenAnchored(
            kind: OverlayKind.Dropdown,
            anchorNode: _triggerNode,
            viewportRect: ResolveViewportRect(ViewportRect),
            popupWidth: MathF.Max(140f, (columns.Count * 132f) + 16f),
            popupHeight: popupHeight,
            placement: OverlayPlacement.BottomLeft,
            offset: 4f,
            renderContent: (ref ComponentMountContext c, NodeId host, NodeId before, ref DisposableBag d) =>
            {
                var menus = c.CreateElement(ElementTag.Div, "ant-cascader-menus");
                StyleResolver.SetNodeScope(arena, menus, StyleKey.ScopeId);
                arena.ToggleClass(menus, clsMenus, true);
                c.AttachChild(host, menus, before);

                if (ShowSearch)
                {
                    var searchInput = new AntInput(_searchQuery)
                    {
                        Placeholder = "Search...",
                        Size = AntControlSize.Small,
                        AllowClear = true
                    };
                    searchInput.ValueChanged += next =>
                    {
                        _searchQuery = next;
                        RebuildDropdown();
                    };
                    var theme = CurrentTheme;
                    var cache = ResolveStyleCache();
                    c.MountChild(searchInput, menus, ref d);
                    searchInput.ApplyTheme(arena, in theme, cache);
                }

                if (ShowSearch && !string.IsNullOrWhiteSpace(_searchQuery))
                {
                    var matches = SearchPaths(_searchQuery);
                    var col = c.CreateElement(ElementTag.ScrollView, "ant-cascader-menu");
                    StyleResolver.SetNodeScope(arena, col, StyleKey.ScopeId);
                    arena.ToggleClass(col, clsMenu, true);
                    ref var searchColExt = ref LayoutStyleTable.Edit(arena, col);
                    searchColExt.MinWidth = LayoutLength.Px(cascaderToken.MenuWidth);
                    searchColExt.MaxHeight = LayoutLength.Px(cascaderToken.DropdownHeight);
                    arena.AppendChild(menus, col);
                    var scroller = new ScrollViewController(arena, col, ScrollPhysicsProfile.DesktopSmooth, OverflowMode.Hidden, OverflowMode.Scroll, attachWheelListener: false);
                    d.Add(scroller);
                    void OnSearchWheel(RoutedEvent evt)
                    {
                        if (evt.DeltaY == 0f) return;
                        scroller.ScrollTo(0f, scroller.ScrollOffsetY + evt.DeltaY, animated: false);
                        evt.StopPropagation();
                    }
                    arena.AddEventListener(col, EventKind.Scroll, OnSearchWheel);
                    d.Add(new ActionDisposable(() => { if (arena.IsAlive(col)) arena.RemoveEventListener(col, EventKind.Scroll, OnSearchWheel); }));

                    for (var i = 0; i < matches.Count; i++)
                    {
                        var match = matches[i];
                        var btn = c.CreateElement(ElementTag.Button, "ant-cascader-menu-item");
                        StyleResolver.SetNodeScope(arena, btn, StyleKey.ScopeId);
                        arena.ToggleClass(btn, clsItem, true);
                        arena.AppendChild(col, btn);
                        _ = c.CreateText(btn, match.DisplayLabel, "ant-cascader-item-label");
                        void OnPickMatch(RoutedEvent _)
                        {
                            CommitPathSelection(match.Values);
                            if (!Multiple) CloseDropdown();
                            else RebuildDropdown();
                        }
                        arena.AddEventListener(btn, EventKind.Click, OnPickMatch);
                        d.Add(new ActionDisposable(() => { if (arena.IsAlive(btn)) arena.RemoveEventListener(btn, EventKind.Click, OnPickMatch); }));
                    }
                }
                else
                {
                    for (var colIdx = 0; colIdx < columns.Count; colIdx++)
                    {
                        var depth = colIdx;
                        var colOptions = columns[colIdx];
                        var col = c.CreateElement(ElementTag.ScrollView, "ant-cascader-menu");
                        StyleResolver.SetNodeScope(arena, col, StyleKey.ScopeId);
                        arena.ToggleClass(col, clsMenu, true);
                        ref var colExt = ref LayoutStyleTable.Edit(arena, col);
                        colExt.MinWidth = LayoutLength.Px(cascaderToken.MenuWidth);
                        colExt.MaxHeight = LayoutLength.Px(cascaderToken.DropdownHeight);
                        arena.AppendChild(menus, col);
                        var scroller = new ScrollViewController(arena, col, ScrollPhysicsProfile.DesktopSmooth, OverflowMode.Hidden, OverflowMode.Scroll, attachWheelListener: false);
                        d.Add(scroller);
                        void OnColWheel(RoutedEvent evt)
                        {
                            if (evt.DeltaY == 0f) return;
                            scroller.ScrollTo(0f, scroller.ScrollOffsetY + evt.DeltaY, animated: false);
                            evt.StopPropagation();
                        }
                        arena.AddEventListener(col, EventKind.Scroll, OnColWheel);
                        d.Add(new ActionDisposable(() => { if (arena.IsAlive(col)) arena.RemoveEventListener(col, EventKind.Scroll, OnColWheel); }));

                        for (var i = 0; i < colOptions.Count; i++)
                        {
                            var opt = colOptions[i];
                            var isAct = depth < _activeExpandPath.Count && string.Equals(_activeExpandPath[depth], opt.Value, StringComparison.Ordinal);
                            var btn = c.CreateElement(ElementTag.Button, "ant-cascader-menu-item");
                            StyleResolver.SetNodeScope(arena, btn, StyleKey.ScopeId);
                            arena.ToggleClass(btn, clsItem, true);
                            arena.ToggleClass(btn, clsActive, isAct);
                            arena.SetStateFlag(btn, ElementStateFlags.Disabled, opt.Disabled);
                            arena.AppendChild(col, btn);
                            _ = c.CreateText(btn, opt.Label, "ant-cascader-item-label");

                            if (opt.Children is { Count: > 0 })
                            {
                                c.MountChild(new AntIcon { Name = AntIconName.Right, Size = 11f }, btn, ref d);
                            }

                            void OnClick(RoutedEvent _) => ActivateOption(depth, opt, fromHover: false);
                            arena.AddEventListener(btn, EventKind.Click, OnClick);
                            d.Add(new ActionDisposable(() => { if (arena.IsAlive(btn)) arena.RemoveEventListener(btn, EventKind.Click, OnClick); }));

                            if (ExpandTrigger == AntCascaderExpandTrigger.Hover && opt.Children is { Count: > 0 })
                            {
                                void OnHover(RoutedEvent _) => ActivateOption(depth, opt, fromHover: true);
                                arena.AddEventListener(btn, EventKind.PointerEnter, OnHover);
                                d.Add(new ActionDisposable(() => { if (arena.IsAlive(btn)) arena.RemoveEventListener(btn, EventKind.PointerEnter, OnHover); }));
                            }
                        }
                    }
                }
                StyleResolver.ResolveTree(arena, menus);
            },
            onClosed: (_, _) => { _openEntry = null; _searchQuery = string.Empty; });
    }

    private void CommitPathSelection(string[] committed)
    {
        if (Multiple)
        {
            var nextList = new List<string[]>(_multiplePaths.Peek());
            var existingIdx = -1;
            for (var i = 0; i < nextList.Count; i++)
            {
                if (nextList[i].AsSpan().SequenceEqual(committed))
                {
                    existingIdx = i;
                    break;
                }
            }
            if (existingIdx >= 0) nextList.RemoveAt(existingIdx);
            else nextList.Add(committed);
            _multiplePaths.Value = nextList;
            _selectedPath.Value = nextList.Count > 0 ? nextList[^1] : [];
        }
        else
        {
            _selectedPath.Value = committed;
        }
        OnChange?.Invoke(_selectedPath.Peek());
    }

    private void ActivateOption(int depth, AntCascaderOption opt, bool fromHover)
    {
        if (opt.Disabled) return;
        while (_activeExpandPath.Count > depth) _activeExpandPath.RemoveAt(_activeExpandPath.Count - 1);
        _activeExpandPath.Add(opt.Value);

        var hasChildren = opt.Children is { Count: > 0 };
        if (!hasChildren || (!fromHover && ChangeOnSelect))
        {
            var committed = _activeExpandPath.ToArray();
            CommitPathSelection(committed);
            if (!hasChildren && !Multiple)
            {
                CloseDropdown();
                return;
            }
        }
        RebuildDropdown();
    }

    private List<IReadOnlyList<AntCascaderOption>> BuildActiveColumns()
    {
        var cols = new List<IReadOnlyList<AntCascaderOption>> { Options };
        var current = Options;
        for (var depth = 0; depth < _activeExpandPath.Count; depth++)
        {
            var val = _activeExpandPath[depth];
            AntCascaderOption? matched = null;
            for (var i = 0; i < current.Count; i++)
            {
                if (string.Equals(current[i].Value, val, StringComparison.Ordinal)) { matched = current[i]; break; }
            }
            if (matched?.Children is { Count: > 0 } children)
            {
                cols.Add(children);
                current = children;
            }
            else
            {
                break;
            }
        }
        return cols;
    }

    private string[] ResolveLabels(string[] path)
    {
        var labels = new string[path.Length];
        var current = Options;
        for (var i = 0; i < path.Length; i++)
        {
            var val = path[i];
            AntCascaderOption? matched = null;
            for (var k = 0; k < current.Count; k++)
            {
                if (string.Equals(current[k].Value, val, StringComparison.Ordinal)) { matched = current[k]; break; }
            }
            labels[i] = matched?.Label ?? val;
            current = matched?.Children ?? [];
        }
        return labels;
    }

    private static void CollectPaths(
        IReadOnlyList<AntCascaderOption> options,
        List<string> vals,
        List<string> labels,
        string query,
        List<(string[], string)> dest)
    {
        for (var i = 0; i < options.Count; i++)
        {
            var opt = options[i];
            if (opt.Disabled) continue;
            vals.Add(opt.Value);
            labels.Add(opt.Label);
            if (opt.Children is { Count: > 0 })
            {
                CollectPaths(opt.Children, vals, labels, query, dest);
            }
            else
            {
                var display = string.Join(" / ", labels);
                if (string.IsNullOrEmpty(query) || display.Contains(query, StringComparison.OrdinalIgnoreCase))
                {
                    dest.Add((vals.ToArray(), display));
                }
            }
            vals.RemoveAt(vals.Count - 1);
            labels.RemoveAt(labels.Count - 1);
        }
    }

    private void HandleClearClick(RoutedEvent evt)
    {
        evt.StopPropagation();
        Clear();
    }

    partial void OnBuilding(ref ComponentMountContext ctx, ref DisposableBag disposables)
    {
        AttachArena(ctx.Arena);
        _selectedPath.Attach(ref disposables);
        _multiplePaths.Attach(ref disposables);
    }

    partial void OnBuilt(ref ComponentMountContext ctx, NodeId rootNode, ref DisposableBag disposables)
    {
        var arena = ctx.Arena;
        if (OverlayManager is not null) _activeOverlays = OverlayManager;
        else if (PortalOverlayManager.TryGetForArena(arena) is { } ambientOverlays) _activeOverlays = ambientOverlays;
        else
        {
            _ownedPortalRoot = arena.CreateNode(ElementTag.Portal, "ant-cascader-portal");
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
        ApplyRootSemantics(arena, rootNode, role: SemanticsRole.Button, name: !string.IsNullOrEmpty(Placeholder) ? Placeholder : "Cascader", isEnabled: !Disabled, isFocusable: !Disabled);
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
