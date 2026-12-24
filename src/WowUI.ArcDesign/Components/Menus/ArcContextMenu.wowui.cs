using WowUI.Controls;
using WowUI.Core;
using WowUI.Layout;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.ArcDesign;

/// <summary>
/// Arc Design right-click and programmatic context menu (<c>ArcContextMenu.wowui</c> + <c>ArcContextMenu.wowui.cs</c>)
/// mounted via <see cref="PortalOverlayManager"/> at pointer or explicit <c>(AnchorX, AnchorY)</c> coordinates
/// with cascading submenus, leading icons/color swatches/custom slots, checked indicators, viewport clamping,
/// scrollable low-window support, and full keyboard navigation.
/// </summary>
public partial class ArcContextMenu
{
    private sealed class MenuLevelState
    {
        public required int Depth { get; init; }
        public required IReadOnlyList<ArcMenuItem> Items { get; init; }
        public required NodeId HostNode { get; init; }
        public required NodeId PanelNode { get; init; }
        public int ParentItemIndex { get; init; } = -1;
        public int HighlightedIndex { get; set; } = -1;
        public int OpenChildIndex { get; set; } = -1;
        public float PanelMaxHeight { get; set; }
        public List<(int Index, NodeId Node)> RowNodes { get; } = new(8);
        public DisposableBag Disposables;
    }

    private static readonly ushort ClsPanel = CssAtomRegistry.Intern("arc-context-menu-panel");
    private static readonly ushort ClsItem = CssAtomRegistry.Intern("arc-context-menu-item");
    private static readonly ushort ClsItemDanger = CssAtomRegistry.Intern("arc-context-menu-item-danger");
    private static readonly ushort ClsItemHighlight = CssAtomRegistry.Intern("arc-context-menu-item-highlight");
    private static readonly ushort ClsItemOpen = CssAtomRegistry.Intern("arc-context-menu-item-open");
    private static readonly ushort ClsIcon = CssAtomRegistry.Intern("arc-context-menu-icon");
    private static readonly ushort ClsSwatch = CssAtomRegistry.Intern("arc-context-menu-swatch");
    private static readonly ushort ClsLabel = CssAtomRegistry.Intern("arc-context-menu-label");
    private static readonly ushort ClsShortcut = CssAtomRegistry.Intern("arc-context-menu-shortcut");
    private static readonly ushort ClsCheck = CssAtomRegistry.Intern("arc-context-menu-check");
    private static readonly ushort ClsChevron = CssAtomRegistry.Intern("arc-context-menu-chevron");
    private static readonly ushort ClsSeparator = CssAtomRegistry.Intern("arc-context-menu-sep");

    private const float DefaultMenuWidth = 208f;
    private const float DefaultAnchorOffset = 2f;
    private const float SubmenuOffset = 2f;
    private const float DefaultViewportPadding = 8f;

    private readonly ArcScopedState<bool> _uncontrolledOpen = new(false);
    private readonly List<MenuLevelState> _levels = new(4);
    private NodeId _regionNode = NodeId.None;
    private PortalOverlayManager? _overlayManager;
    private PortalOverlayManager? _activeOverlays;
    private NodeId _ownedPortalRoot = NodeId.None;
    private OverlayEntry? _openEntry;
    private float _pointerAnchorX;
    private float _pointerAnchorY;
    private bool _hasPointerAnchor;
    private bool _closingInternally;

    /// <summary>Optional external <see cref="PortalOverlayManager"/>; creates an isolated fallback host when unset.</summary>
    public PortalOverlayManager? OverlayManager
    {
        get => _overlayManager;
        set
        {
            if (ReferenceEquals(_overlayManager, value)) return;
            _overlayManager = value;
            if (MountedArena is { } arena && value is not null && !ReferenceEquals(_activeOverlays, value))
            {
                CloseOverlayCore();
                _activeOverlays = value;
                if (!_ownedPortalRoot.IsNone && arena.IsAlive(_ownedPortalRoot))
                {
                    arena.DestroySubtree(_ownedPortalRoot);
                    _ownedPortalRoot = NodeId.None;
                }
            }
        }
    }

    /// <summary>Optional explicit viewport bounds used for coordinate clamping.</summary>
    public LayoutRect ViewportRect { get; set; }

    /// <summary>
    /// Controls leading icon-column reservation across menu rows: <see langword="null"/> (default) automatically
    /// aligns labels whenever any item in a menu level has a leading icon, swatch, checkmark, or custom slot while
    /// keeping pure text menus compact; <see langword="true"/> always reserves the column; <see langword="false"/> disables reservation.
    /// </summary>
    public bool? ReserveIconColumn { get; set; }

    /// <summary>Context menu trigger region node.</summary>
    public NodeId RegionNode => _regionNode;

    /// <summary>Active root floating menu panel node while open, or <see cref="NodeId.None"/>.</summary>
    public NodeId PanelNode => _levels.Count > 0 ? _levels[0].PanelNode : NodeId.None;

    /// <summary>Effective visibility state.</summary>
    public bool IsOpen => Open ?? _uncontrolledOpen.Value;

    /// <summary>Active portal entry while open, or <see langword="null"/>.</summary>
    public OverlayEntry? ActiveOverlay => _openEntry;

    /// <summary>Number of currently open cascading submenu levels beyond the root menu.</summary>
    public int OpenSubmenuDepth => _levels.Count > 1 ? _levels.Count - 1 : 0;

    /// <summary>Currently keyboard/pointer highlighted item index in the active (deepest) menu level, or <c>-1</c>.</summary>
    public int HighlightedIndex => _levels.Count > 0 ? _levels[^1].HighlightedIndex : -1;

    /// <summary>Returns the panel node for menu level <paramref name="depth"/> (0 = root), or <see cref="NodeId.None"/>.</summary>
    public NodeId GetPanelNode(int depth)
        => (uint)depth < (uint)_levels.Count ? _levels[depth].PanelNode : NodeId.None;

    /// <summary>Returns the highlighted item index for menu level <paramref name="depth"/> (0 = root), or <c>-1</c>.</summary>
    public int GetHighlightedIndex(int depth)
        => (uint)depth < (uint)_levels.Count ? _levels[depth].HighlightedIndex : -1;

    /// <summary>Opens the context menu at explicit viewport coordinates <c>(x, y)</c>.</summary>
    public void OpenAt(float x, float y)
    {
        // Close any existing overlay before storing the new pointer coordinates so CloseOverlayCore
        // does not wipe the incoming anchor.
        CloseOverlayCore();
        _pointerAnchorX = float.IsFinite(x) ? x : 0f;
        _pointerAnchorY = float.IsFinite(y) ? y : 0f;
        _hasPointerAnchor = true;
        SetOpen(true);
    }

    /// <summary>Closes the context menu and any open cascading submenus.</summary>
    public void Close() => SetOpen(false);

    /// <summary>Programmatically opens or closes the context menu.</summary>
    public void SetOpen(bool open)
    {
        var prev = IsOpen;
        if (!Open.HasValue)
        {
            _uncontrolledOpen.Value = open;
            SyncOverlay();
            if (prev != open) OnOpenChange?.Invoke(open);
            return;
        }

        if (!open)
        {
            _hasPointerAnchor = false;
        }

        if (prev != open) OnOpenChange?.Invoke(open);

        if (IsOpen)
        {
            OpenOverlayCore();
        }
        else if (_openEntry is not null)
        {
            CloseOverlayCore();
        }
    }

    partial void OnBuilding(ref ComponentMountContext ctx, ref DisposableBag disposables)
    {
        AttachArena(ctx.Arena);
        _uncontrolledOpen.Attach(ref disposables);
    }

    partial void OnBuilt(ref ComponentMountContext ctx, NodeId rootNode, ref DisposableBag disposables)
    {
        var arena = ctx.Arena;
        if (_overlayManager is not null)
        {
            _activeOverlays = _overlayManager;
        }
        else if (PortalOverlayManager.TryGetForArena(arena) is { } ambientOverlays)
        {
            _activeOverlays = ambientOverlays;
        }
        else
        {
            _ownedPortalRoot = arena.CreateNode(ElementTag.Portal, "arc-context-menu-portal");
            arena.AppendChild(rootNode, _ownedPortalRoot);
            _activeOverlays = new PortalOverlayManager(arena, _ownedPortalRoot);
        }

        var scheduler = ReactiveScheduler.Current;
        disposables.Add(new ReactiveEffect(() =>
        {
            _ = IsOpen;
            if (arena.IsAlive(rootNode)) SyncOverlay();
        }, scheduler));

        disposables.Add(new ActionDisposable(() =>
        {
            CloseOverlayCore();
            _activeOverlays = null;
            _ownedPortalRoot = NodeId.None;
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
        var token = ArcMenuToken.FromGlobal(in global);
        ActiveStyleSheet = RegisterGeneratedStyleSheet(arena, in theme, in token, cache, patchHash);

        for (var i = 0; i < _levels.Count; i++)
        {
            var level = _levels[i];
            if (!level.PanelNode.IsNone && arena.IsAlive(level.PanelNode))
            {
                ApplyExtendedLayoutTree(arena, level.PanelNode, in token);
                if (level.PanelMaxHeight > 0f)
                {
                    LayoutStyleTable.Edit(arena, level.PanelNode).MaxHeight = LayoutLength.Px(level.PanelMaxHeight);
                }
                StyleResolver.ResolveTree(arena, level.PanelNode);
            }
        }
    }

    private void HandlePointerDown(RoutedEvent evt)
    {
        if (evt.PointerButton != 2) return;
        evt.PreventDefault();
        evt.StopPropagation();
        OpenAt(evt.PointerX, evt.PointerY);
    }

    private void SyncOverlay()
    {
        if (IsOpen) OpenOverlayCore();
        else CloseOverlayCore();
    }

    private void OpenOverlayCore()
    {
        if (_openEntry is { IsOpen: true } || MountedArena is not { } arena || _activeOverlays is null)
        {
            return;
        }

        var theme = CurrentTheme;
        var global = ResolveArcToken(in theme, ResolveActiveConfigProvider(), out _);
        var token = ArcMenuToken.FromGlobal(in global);
        var cache = ResolveStyleCache();
        var scopeId = StyleKey.ScopeId;
        var items = Items ?? Array.Empty<ArcMenuItem>();

        var x = _hasPointerAnchor ? _pointerAnchorX : AnchorX;
        var y = _hasPointerAnchor ? _pointerAnchorY : AnchorY;
        if (!float.IsFinite(x)) x = 0f;
        if (!float.IsFinite(y)) y = 0f;

        var viewport = ResolveViewportRect(ViewportRect);
        var safePadY = MathF.Min(DefaultViewportPadding, MathF.Max(0f, viewport.Height * 0.5f));
        var minY = viewport.Y + safePadY;
        var maxY = viewport.Bottom - safePadY;
        var maxViewportMenuHeight = MathF.Max(0f, maxY - minY);

        var estimatedHeight = ArcMenuNavigationHelper.EstimateMenuHeight(items, in token);
        var menuHeight = maxViewportMenuHeight > 0f
            ? MathF.Min(estimatedHeight, maxViewportMenuHeight)
            : estimatedHeight;
        var request = new OverlayPlacementRequest(
            AnchorRect: new LayoutRect(x, y, 1f, 1f),
            PopupWidth: DefaultMenuWidth,
            PopupHeight: menuHeight,
            ViewportRect: viewport,
            Placement: OverlayPlacement.BottomLeft,
            Offset: DefaultAnchorOffset,
            ViewportPadding: DefaultViewportPadding,
            AutoFlip: true,
            AutoShift: true);

        var initialHighlight = ArcMenuNavigationHelper.FindEdgeEnabledIndex(items, fromStart: true);

        var options = new OverlayOptions
        {
            Kind = OverlayKind.Dropdown,
            DebugName = "ArcContextMenuPortal",
            ShowBackdrop = false,
            DismissOnClickOutside = true,
            DismissOnEscape = true,
            RestoreFocusOnClose = true,
            AutoFocusFirstTabbable = true,
            AnchorPlacement = request,
            OnClosed = (entry, reason) =>
            {
                if (ReferenceEquals(_openEntry, entry))
                {
                    DisposeAndClearLevels(destroySubmenuHosts: false);
                    _openEntry = null;
                    _hasPointerAnchor = false;
                }
                if (!_closingInternally && reason != OverlayDismissReason.Programmatic && reason != OverlayDismissReason.OverlayLayerDisposed)
                {
                    var wasOpen = IsOpen;
                    if (!Open.HasValue) _uncontrolledOpen.Value = false;
                    if (wasOpen) OnOpenChange?.Invoke(false);
                }
            }
        };

        _openEntry = _activeOverlays.Open(options, (ref ComponentMountContext c, NodeId host, NodeId before, ref DisposableBag d) =>
        {
            var panel = c.CreateElement(ElementTag.Div, "arc-context-menu-panel");
            StyleResolver.SetNodeScope(arena, panel, scopeId);
            arena.ToggleClass(panel, ClsPanel, true);
            c.AttachChild(host, panel, before);

            var rootLevel = new MenuLevelState
            {
                Depth = 0,
                Items = items,
                HostNode = host,
                PanelNode = panel,
                HighlightedIndex = initialHighlight
            };
            _levels.Clear();
            _levels.Add(rootLevel);

            SemanticsTree.SetSemantics(arena, panel, role: AriaRole ?? SemanticsRole.List, name: AriaLabel ?? "Context menu");

            ArcMenuNavigationHelper.PopulateMenuRows(
                arena,
                ref c,
                panel,
                ref d,
                scopeId,
                items,
                in theme,
                cache,
                ClsItem,
                ClsItemDanger,
                ClsIcon,
                ClsLabel,
                ClsShortcut,
                ClsSeparator,
                rootLevel.RowNodes,
                idx => HandleRowHovered(0, idx),
                SelectMenuItem,
                evt => HandleMenuKeyDown(0, evt),
                clsSwatch: ClsSwatch,
                clsTrailingCheck: ClsCheck,
                clsChevron: ClsChevron,
                onSubmenuTriggerClick: (idx, rowNode) => HandleSubmenuTriggerClick(0, idx, rowNode),
                reserveLeadingColumn: ReserveIconColumn);

            ArcMenuNavigationHelper.SyncHighlightClass(arena, rootLevel.RowNodes, ClsItemHighlight, rootLevel.HighlightedIndex);
            ApplyExtendedLayoutTree(arena, panel, in token);
            StyleResolver.ResolveTree(arena, panel);

            d.Add(new ActionDisposable(() =>
            {
                DisposeAndClearLevels(destroySubmenuHosts: false);
            }));
        });

        if (_openEntry is { } openEntry && openEntry.PlacementResult is { } placement)
        {
            // Clear RepaintBoundary on ContentNode so cascading position:fixed submenu panels hosted under
            // ContentNode are never clipped by the root panel's cached layer bounds.
            arena.SetBoundaries(openEntry.ContentNode, arena.GetBoundaries(openEntry.ContentNode) & ~NodeBoundaryFlags.RepaintBoundary);

            var rect = placement.PopupRect;
            var finalY = rect.Y;
            if (maxViewportMenuHeight > 0f)
            {
                var maxTop = MathF.Max(minY, maxY - rect.Height);
                if (finalY < minY - 0.001f || finalY + rect.Height > maxY + 0.001f)
                {
                    finalY = Math.Clamp(finalY, minY, maxTop);
                    rect = rect with { Y = finalY };
                    _activeOverlays.SetOverlayRect(openEntry, rect);
                }
            }

            var panelMaxHeight = maxViewportMenuHeight > 0f
                ? MathF.Max(MathF.Min(48f, maxViewportMenuHeight), maxY - finalY)
                : 0f;

            // Let ContentNode size to the panel's true laid-out height up to the viewport ceiling so
            // rows never draw outside the panel background and long lists scroll cleanly in low windows.
            ref var contentExt = ref LayoutStyleTable.Edit(arena, openEntry.ContentNode);
            contentExt.Height = LayoutLength.Auto;
            if (panelMaxHeight > 0f)
            {
                contentExt.MaxHeight = LayoutLength.Px(panelMaxHeight);
            }

            if (_levels.Count > 0)
            {
                var rootLevel = _levels[0];
                rootLevel.PanelMaxHeight = panelMaxHeight;
                if (!rootLevel.PanelNode.IsNone && arena.IsAlive(rootLevel.PanelNode) && panelMaxHeight > 0f)
                {
                    LayoutStyleTable.Edit(arena, rootLevel.PanelNode).MaxHeight = LayoutLength.Px(panelMaxHeight);
                }
            }
        }
    }

    private void OpenSubmenu(int parentDepth, int parentItemIndex, NodeId anchorRowNode, bool focusFirstChild)
    {
        if (MountedArena is not { } arena
            || _openEntry is not { IsOpen: true } openEntry
            || !arena.IsAlive(openEntry.ContentNode)
            || (uint)parentDepth >= (uint)_levels.Count)
        {
            return;
        }

        var parentLevel = _levels[parentDepth];
        if ((uint)parentItemIndex >= (uint)parentLevel.Items.Count)
        {
            return;
        }

        var parentItem = parentLevel.Items[parentItemIndex];
        if (parentItem.Disabled || !parentItem.HasChildren)
        {
            return;
        }

        var nextDepth = parentDepth + 1;
        if (parentLevel.OpenChildIndex == parentItemIndex && _levels.Count > nextDepth)
        {
            CloseSubmenusFrom(nextDepth + 1);
            if (focusFirstChild)
            {
                var existing = _levels[nextDepth];
                var firstIdx = existing.HighlightedIndex >= 0
                    ? existing.HighlightedIndex
                    : ArcMenuNavigationHelper.FindEdgeEnabledIndex(existing.Items, fromStart: true);
                SetLevelHighlight(existing, firstIdx, scrollIntoView: true, moveFocus: true);
            }
            return;
        }

        CloseSubmenusFrom(nextDepth);

        var theme = CurrentTheme;
        var global = ResolveArcToken(in theme, ResolveActiveConfigProvider(), out _);
        var token = ArcMenuToken.FromGlobal(in global);
        var cache = ResolveStyleCache();
        var scopeId = StyleKey.ScopeId;
        var childItems = parentItem.Children!;

        var viewport = ResolveViewportRect(ViewportRect);
        var safePadX = MathF.Min(DefaultViewportPadding, MathF.Max(0f, viewport.Width * 0.5f));
        var safePadY = MathF.Min(DefaultViewportPadding, MathF.Max(0f, viewport.Height * 0.5f));
        var minX = viewport.X + safePadX;
        var maxX = viewport.Right - safePadX;
        var minY = viewport.Y + safePadY;
        var maxY = viewport.Bottom - safePadY;
        var maxViewportMenuHeight = MathF.Max(0f, maxY - minY);

        var estimatedHeight = ArcMenuNavigationHelper.EstimateMenuHeight(childItems, in token);
        var popupHeight = maxViewportMenuHeight > 0f
            ? MathF.Min(estimatedHeight, maxViewportMenuHeight)
            : estimatedHeight;
        var anchorRect = ResolveSubmenuAnchorRect(arena, parentLevel, anchorRowNode);

        var subRequest = new OverlayPlacementRequest(
            AnchorRect: anchorRect,
            PopupWidth: DefaultMenuWidth,
            PopupHeight: popupHeight,
            ViewportRect: viewport,
            Placement: OverlayPlacement.RightTop,
            Offset: SubmenuOffset,
            ViewportPadding: DefaultViewportPadding,
            AutoFlip: true,
            AutoShift: true);
        var subResult = OverlayPositioner.Compute(subRequest);

        var finalX = maxX > minX
            ? Math.Clamp(subResult.PopupRect.X, minX, MathF.Max(minX, maxX - DefaultMenuWidth))
            : subResult.PopupRect.X;
        var finalY = maxViewportMenuHeight > 0f
            ? Math.Clamp(subResult.PopupRect.Y, minY, MathF.Max(minY, maxY - popupHeight))
            : subResult.PopupRect.Y;
        var panelMaxHeight = maxViewportMenuHeight > 0f
            ? MathF.Max(MathF.Min(48f, maxViewportMenuHeight), maxY - finalY)
            : 0f;

        var subHost = arena.CreateNode(ElementTag.Div, $"arc-context-submenu-host-{nextDepth}");
        arena.AppendChild(openEntry.ContentNode, subHost);
        ref var hostExt = ref LayoutStyleTable.Edit(arena, subHost);
        hostExt.Position = PositionType.Fixed;
        hostExt.InsetLeft = LayoutLength.Px(finalX);
        hostExt.InsetTop = LayoutLength.Px(finalY);
        hostExt.InsetRight = LayoutLength.Auto;
        hostExt.InsetBottom = LayoutLength.Auto;
        hostExt.AutoMargins = AutoMarginEdges.None;
        hostExt.Width = LayoutLength.Px(DefaultMenuWidth);
        hostExt.Height = LayoutLength.Auto;
        if (panelMaxHeight > 0f)
        {
            hostExt.MaxHeight = LayoutLength.Px(panelMaxHeight);
        }
        hostExt.SetZIndex(openEntry.ZIndex + nextDepth);

        var mountCtx = new ComponentMountContext(arena);
        var subPanel = mountCtx.CreateElement(ElementTag.Div, $"arc-context-submenu-panel-{nextDepth}");
        StyleResolver.SetNodeScope(arena, subPanel, scopeId);
        arena.ToggleClass(subPanel, ClsPanel, true);
        arena.AppendChild(subHost, subPanel);

        SemanticsTree.SetSemantics(arena, subPanel, role: SemanticsRole.List, name: parentItem.Label);

        var subLevel = new MenuLevelState
        {
            Depth = nextDepth,
            Items = childItems,
            HostNode = subHost,
            PanelNode = subPanel,
            ParentItemIndex = parentItemIndex,
            HighlightedIndex = focusFirstChild
                ? ArcMenuNavigationHelper.FindEdgeEnabledIndex(childItems, fromStart: true)
                : -1,
            PanelMaxHeight = panelMaxHeight
        };

        var capturedDepth = nextDepth;
        ArcMenuNavigationHelper.PopulateMenuRows(
            arena,
            ref mountCtx,
            subPanel,
            ref subLevel.Disposables,
            scopeId,
            childItems,
            in theme,
            cache,
            ClsItem,
            ClsItemDanger,
            ClsIcon,
            ClsLabel,
            ClsShortcut,
            ClsSeparator,
            subLevel.RowNodes,
            idx => HandleRowHovered(capturedDepth, idx),
            SelectMenuItem,
            evt => HandleMenuKeyDown(capturedDepth, evt),
            clsSwatch: ClsSwatch,
            clsTrailingCheck: ClsCheck,
            clsChevron: ClsChevron,
            onSubmenuTriggerClick: (idx, rowNode) => HandleSubmenuTriggerClick(capturedDepth, idx, rowNode),
            reserveLeadingColumn: ReserveIconColumn);

        ArcMenuNavigationHelper.SyncHighlightClass(arena, subLevel.RowNodes, ClsItemHighlight, subLevel.HighlightedIndex);
        ApplyExtendedLayoutTree(arena, subPanel, in token);
        if (panelMaxHeight > 0f)
        {
            LayoutStyleTable.Edit(arena, subPanel).MaxHeight = LayoutLength.Px(panelMaxHeight);
        }
        StyleResolver.ResolveTree(arena, subPanel);

        parentLevel.OpenChildIndex = parentItemIndex;
        ArcMenuNavigationHelper.SyncHighlightClass(arena, parentLevel.RowNodes, ClsItemOpen, parentLevel.OpenChildIndex);
        _levels.Add(subLevel);

        if (focusFirstChild && subLevel.HighlightedIndex >= 0)
        {
            FocusRow(arena, FindRowNode(subLevel, subLevel.HighlightedIndex));
        }

        arena.MarkDirty(openEntry.ContentNode, DirtyFlags.Layout | DirtyFlags.Paint);
    }

    private void CloseSubmenusFrom(int fromDepth)
    {
        var arena = MountedArena;
        var minDepth = Math.Max(1, fromDepth);
        var removedAny = false;
        for (var i = _levels.Count - 1; i >= minDepth; i--)
        {
            var level = _levels[i];
            level.Disposables.Dispose();
            if (arena is not null && !level.HostNode.IsNone && arena.IsAlive(level.HostNode))
            {
                arena.DestroySubtree(level.HostNode);
            }
            _levels.RemoveAt(i);
            removedAny = true;
        }

        var parentIdx = minDepth - 1;
        if (parentIdx >= 0 && parentIdx < _levels.Count)
        {
            var parentLevel = _levels[parentIdx];
            if (parentLevel.OpenChildIndex != -1)
            {
                parentLevel.OpenChildIndex = -1;
                if (arena is not null)
                {
                    ArcMenuNavigationHelper.SyncHighlightClass(arena, parentLevel.RowNodes, ClsItemOpen, -1);
                }
            }
        }

        if (removedAny && arena is not null && _openEntry is { IsOpen: true } entry && arena.IsAlive(entry.ContentNode))
        {
            arena.MarkDirty(entry.ContentNode, DirtyFlags.Layout | DirtyFlags.Paint);
        }
    }

    private void DisposeAndClearLevels(bool destroySubmenuHosts)
    {
        var arena = MountedArena;
        for (var i = _levels.Count - 1; i >= 0; i--)
        {
            var level = _levels[i];
            if (level.Depth > 0)
            {
                level.Disposables.Dispose();
                if (destroySubmenuHosts && arena is not null && !level.HostNode.IsNone && arena.IsAlive(level.HostNode))
                {
                    arena.DestroySubtree(level.HostNode);
                }
            }
            level.RowNodes.Clear();
        }
        _levels.Clear();
    }

    private void CloseOverlayCore()
    {
        if (_openEntry is { IsOpen: true } entry && _activeOverlays is not null)
        {
            _closingInternally = true;
            try
            {
                _activeOverlays.Close(entry, OverlayDismissReason.Programmatic);
            }
            finally
            {
                _closingInternally = false;
            }
        }
        DisposeAndClearLevels(destroySubmenuHosts: true);
        _openEntry = null;
        _hasPointerAnchor = false;
    }

    private void HandleRowHovered(int depth, int itemIndex)
    {
        if (MountedArena is not { } arena || (uint)depth >= (uint)_levels.Count)
        {
            return;
        }

        var level = _levels[depth];
        if ((uint)itemIndex >= (uint)level.Items.Count)
        {
            return;
        }

        SetLevelHighlight(level, itemIndex, scrollIntoView: false, moveFocus: true);

        var item = level.Items[itemIndex];
        if (item.HasChildren && !item.Disabled)
        {
            OpenSubmenu(depth, itemIndex, FindRowNode(level, itemIndex), focusFirstChild: false);
        }
        else
        {
            CloseSubmenusFrom(depth + 1);
        }
    }

    private void HandleSubmenuTriggerClick(int depth, int itemIndex, NodeId rowNode)
    {
        if ((uint)depth >= (uint)_levels.Count)
        {
            return;
        }

        var level = _levels[depth];
        SetLevelHighlight(level, itemIndex, scrollIntoView: false, moveFocus: true);
        OpenSubmenu(depth, itemIndex, rowNode, focusFirstChild: false);
    }

    private void SetLevelHighlight(MenuLevelState level, int index, bool scrollIntoView, bool moveFocus)
    {
        level.HighlightedIndex = index;
        if (MountedArena is not { } arena)
        {
            return;
        }

        ArcMenuNavigationHelper.SyncHighlightClass(arena, level.RowNodes, ClsItemHighlight, index);
        if (scrollIntoView)
        {
            ArcMenuNavigationHelper.ScrollRowIntoView(arena, level.PanelNode, level.RowNodes, index);
        }
        if (moveFocus && index >= 0)
        {
            FocusRow(arena, FindRowNode(level, index));
        }
    }

    private void FocusRow(NodeArena arena, NodeId rowNode)
    {
        if (_activeOverlays?.FocusManager is { } focus && !rowNode.IsNone && arena.IsAlive(rowNode) && arena.IsFocusable(rowNode))
        {
            _ = focus.Focus(rowNode);
        }
    }

    private void SelectMenuItem(ArcMenuItem item)
    {
        if (item.Disabled || item.IsSeparator || item.HasChildren) return;
        item.OnSelect?.Invoke();
        OnItemSelect?.Invoke(item);
        SetOpen(false);
    }

    private void HandleMenuKeyDown(int depth, RoutedEvent evt)
    {
        if ((uint)depth >= (uint)_levels.Count)
        {
            return;
        }

        var level = _levels[depth];
        var items = level.Items;
        var key = (VirtualKey)evt.KeyCode;
        switch (key)
        {
            case VirtualKey.Down:
            {
                var next = ArcMenuNavigationHelper.FindNextEnabledIndex(items, level.HighlightedIndex, +1);
                if (level.OpenChildIndex >= 0 && level.OpenChildIndex != next)
                {
                    CloseSubmenusFrom(depth + 1);
                }
                SetLevelHighlight(level, next, scrollIntoView: true, moveFocus: true);
                evt.PreventDefault();
                evt.StopPropagation();
                break;
            }
            case VirtualKey.Up:
            {
                var next = ArcMenuNavigationHelper.FindNextEnabledIndex(items, level.HighlightedIndex, -1);
                if (level.OpenChildIndex >= 0 && level.OpenChildIndex != next)
                {
                    CloseSubmenusFrom(depth + 1);
                }
                SetLevelHighlight(level, next, scrollIntoView: true, moveFocus: true);
                evt.PreventDefault();
                evt.StopPropagation();
                break;
            }
            case VirtualKey.Home:
            {
                var next = ArcMenuNavigationHelper.FindEdgeEnabledIndex(items, fromStart: true);
                if (level.OpenChildIndex >= 0 && level.OpenChildIndex != next)
                {
                    CloseSubmenusFrom(depth + 1);
                }
                SetLevelHighlight(level, next, scrollIntoView: true, moveFocus: true);
                evt.PreventDefault();
                evt.StopPropagation();
                break;
            }
            case VirtualKey.End:
            {
                var next = ArcMenuNavigationHelper.FindEdgeEnabledIndex(items, fromStart: false);
                if (level.OpenChildIndex >= 0 && level.OpenChildIndex != next)
                {
                    CloseSubmenusFrom(depth + 1);
                }
                SetLevelHighlight(level, next, scrollIntoView: true, moveFocus: true);
                evt.PreventDefault();
                evt.StopPropagation();
                break;
            }
            case VirtualKey.Right:
                if ((uint)level.HighlightedIndex < (uint)items.Count)
                {
                    var current = items[level.HighlightedIndex];
                    if (!current.Disabled && current.HasChildren)
                    {
                        OpenSubmenu(depth, level.HighlightedIndex, FindRowNode(level, level.HighlightedIndex), focusFirstChild: true);
                        evt.PreventDefault();
                        evt.StopPropagation();
                    }
                }
                break;
            case VirtualKey.Left:
                if (depth > 0)
                {
                    var parentLevel = _levels[depth - 1];
                    var parentItemIndex = level.ParentItemIndex;
                    CloseSubmenusFrom(depth);
                    if (parentItemIndex >= 0)
                    {
                        SetLevelHighlight(parentLevel, parentItemIndex, scrollIntoView: true, moveFocus: true);
                    }
                    evt.PreventDefault();
                    evt.StopPropagation();
                }
                break;
            case VirtualKey.Enter:
            case VirtualKey.Space:
                if ((uint)level.HighlightedIndex < (uint)items.Count)
                {
                    var current = items[level.HighlightedIndex];
                    if (!current.Disabled && current.HasChildren)
                    {
                        OpenSubmenu(depth, level.HighlightedIndex, FindRowNode(level, level.HighlightedIndex), focusFirstChild: true);
                    }
                    else
                    {
                        SelectMenuItem(current);
                    }
                    evt.PreventDefault();
                    evt.StopPropagation();
                }
                break;
            case VirtualKey.Escape:
                SetOpen(false);
                evt.PreventDefault();
                evt.StopPropagation();
                break;
        }
    }

    private static NodeId FindRowNode(MenuLevelState level, int itemIndex)
    {
        for (var i = 0; i < level.RowNodes.Count; i++)
        {
            if (level.RowNodes[i].Index == itemIndex)
            {
                return level.RowNodes[i].Node;
            }
        }
        return NodeId.None;
    }

    private LayoutRect ResolveSubmenuAnchorRect(NodeArena arena, MenuLevelState parentLevel, NodeId anchorRowNode)
    {
        if (!anchorRowNode.IsNone && arena.IsAlive(anchorRowNode))
        {
            var rowRect = OverlayPositioner.ComputeNodeViewportRect(arena, anchorRowNode);
            if (rowRect.Width > 0f || rowRect.Height > 0f)
            {
                var panelRect = OverlayPositioner.ComputeNodeViewportRect(arena, parentLevel.PanelNode);
                if (panelRect.Width > 0f)
                {
                    return new LayoutRect(panelRect.X, rowRect.Y, panelRect.Width, rowRect.Height);
                }
                return rowRect;
            }
        }

        if (!parentLevel.PanelNode.IsNone && arena.IsAlive(parentLevel.PanelNode))
        {
            var panelRect = OverlayPositioner.ComputeNodeViewportRect(arena, parentLevel.PanelNode);
            if (panelRect.Width > 0f || panelRect.Height > 0f)
            {
                return new LayoutRect(panelRect.X, panelRect.Y, panelRect.Width, 36f);
            }
        }

        if (_openEntry?.AssignedRect is { } assigned)
        {
            return new LayoutRect(assigned.X, assigned.Y, assigned.Width, 36f);
        }

        return new LayoutRect(0f, 0f, DefaultMenuWidth, 36f);
    }
}
