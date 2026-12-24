using WowUI.Controls;
using WowUI.Core;
using WowUI.Layout;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.ArcDesign;

/// <summary>
/// Arc Design right-click and programmatic context menu (<c>ArcContextMenu.wowui</c> + <c>ArcContextMenu.wowui.cs</c>)
/// mounted via <see cref="PortalOverlayManager"/> at pointer or explicit <c>(AnchorX, AnchorY)</c> coordinates
/// with viewport clamping, icons, shortcuts, separators, danger items, and full keyboard navigation.
/// </summary>
public partial class ArcContextMenu
{
    private static readonly ushort ClsPanel = CssAtomRegistry.Intern("arc-context-menu-panel");
    private static readonly ushort ClsItem = CssAtomRegistry.Intern("arc-context-menu-item");
    private static readonly ushort ClsItemDanger = CssAtomRegistry.Intern("arc-context-menu-item-danger");
    private static readonly ushort ClsItemHighlight = CssAtomRegistry.Intern("arc-context-menu-item-highlight");
    private static readonly ushort ClsIcon = CssAtomRegistry.Intern("arc-context-menu-icon");
    private static readonly ushort ClsLabel = CssAtomRegistry.Intern("arc-context-menu-label");
    private static readonly ushort ClsShortcut = CssAtomRegistry.Intern("arc-context-menu-shortcut");
    private static readonly ushort ClsSeparator = CssAtomRegistry.Intern("arc-context-menu-sep");

    private const float DefaultMenuWidth = 208f;
    private const float DefaultAnchorOffset = 2f;
    private const float DefaultViewportPadding = 8f;

    private readonly ArcScopedState<bool> _uncontrolledOpen = new(false);
    private readonly List<(int Index, NodeId Node)> _rowNodes = new(8);
    private NodeId _regionNode = NodeId.None;
    private PortalOverlayManager? _overlayManager;
    private PortalOverlayManager? _activeOverlays;
    private NodeId _ownedPortalRoot = NodeId.None;
    private OverlayEntry? _openEntry;
    private NodeId _panelNode = NodeId.None;
    private float _panelMaxHeight;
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

    /// <summary>Context menu trigger region node.</summary>
    public NodeId RegionNode => _regionNode;

    /// <summary>Active floating menu panel node while open, or <see cref="NodeId.None"/>.</summary>
    public NodeId PanelNode => _panelNode;

    /// <summary>Effective visibility state.</summary>
    public bool IsOpen => Open ?? _uncontrolledOpen.Value;

    /// <summary>Active portal entry while open, or <see langword="null"/>.</summary>
    public OverlayEntry? ActiveOverlay => _openEntry;

    /// <summary>Currently keyboard/pointer highlighted item index, or <c>-1</c>.</summary>
    public int HighlightedIndex { get; private set; } = -1;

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

    /// <summary>Closes the context menu.</summary>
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

        if (!_panelNode.IsNone && arena.IsAlive(_panelNode))
        {
            ApplyExtendedLayoutTree(arena, _panelNode, in token);
            if (_panelMaxHeight > 0f)
            {
                LayoutStyleTable.Edit(arena, _panelNode).MaxHeight = LayoutLength.Px(_panelMaxHeight);
            }
            StyleResolver.ResolveTree(arena, _panelNode);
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
        var items = Items;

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

        HighlightedIndex = ArcMenuNavigationHelper.FindEdgeEnabledIndex(items, fromStart: true);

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
                    _openEntry = null;
                    _panelNode = NodeId.None;
                    _panelMaxHeight = 0f;
                    _rowNodes.Clear();
                    HighlightedIndex = -1;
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
            _panelNode = panel;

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
                _rowNodes,
                SetHighlighted,
                SelectMenuItem,
                HandleMenuKeyDown);

            ArcMenuNavigationHelper.SyncHighlightClass(arena, _rowNodes, ClsItemHighlight, HighlightedIndex);
            ApplyExtendedLayoutTree(arena, panel, in token);
            StyleResolver.ResolveTree(arena, panel);

            d.Add(new ActionDisposable(() =>
            {
                _panelNode = NodeId.None;
                _panelMaxHeight = 0f;
                _rowNodes.Clear();
            }));
        });

        if (_openEntry is { } openEntry && openEntry.PlacementResult is { } placement)
        {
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
            _panelMaxHeight = panelMaxHeight;

            // Let ContentNode size to the panel's true laid-out height up to the viewport ceiling so
            // rows never draw outside the panel background and long lists scroll cleanly in low windows.
            ref var contentExt = ref LayoutStyleTable.Edit(arena, openEntry.ContentNode);
            contentExt.Height = LayoutLength.Auto;
            if (panelMaxHeight > 0f)
            {
                contentExt.MaxHeight = LayoutLength.Px(panelMaxHeight);
            }

            if (!_panelNode.IsNone && arena.IsAlive(_panelNode) && panelMaxHeight > 0f)
            {
                LayoutStyleTable.Edit(arena, _panelNode).MaxHeight = LayoutLength.Px(panelMaxHeight);
            }
        }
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
        _openEntry = null;
        _panelNode = NodeId.None;
        _panelMaxHeight = 0f;
        _rowNodes.Clear();
        HighlightedIndex = -1;
        _hasPointerAnchor = false;
    }

    private void SetHighlighted(int index)
    {
        HighlightedIndex = index;
        if (MountedArena is { } arena)
        {
            ArcMenuNavigationHelper.SyncHighlightClass(arena, _rowNodes, ClsItemHighlight, HighlightedIndex);
            ArcMenuNavigationHelper.ScrollRowIntoView(arena, _panelNode, _rowNodes, HighlightedIndex);
        }
    }

    private void SelectMenuItem(ArcMenuItem item)
    {
        if (item.Disabled || item.IsSeparator) return;
        item.OnSelect?.Invoke();
        OnItemSelect?.Invoke(item);
        SetOpen(false);
    }

    private void HandleMenuKeyDown(RoutedEvent evt)
    {
        var items = Items;
        var key = (VirtualKey)evt.KeyCode;
        switch (key)
        {
            case VirtualKey.Down:
                SetHighlighted(ArcMenuNavigationHelper.FindNextEnabledIndex(items, HighlightedIndex, +1));
                evt.PreventDefault();
                evt.StopPropagation();
                break;
            case VirtualKey.Up:
                SetHighlighted(ArcMenuNavigationHelper.FindNextEnabledIndex(items, HighlightedIndex, -1));
                evt.PreventDefault();
                evt.StopPropagation();
                break;
            case VirtualKey.Home:
                SetHighlighted(ArcMenuNavigationHelper.FindEdgeEnabledIndex(items, fromStart: true));
                evt.PreventDefault();
                evt.StopPropagation();
                break;
            case VirtualKey.End:
                SetHighlighted(ArcMenuNavigationHelper.FindEdgeEnabledIndex(items, fromStart: false));
                evt.PreventDefault();
                evt.StopPropagation();
                break;
            case VirtualKey.Enter:
            case VirtualKey.Space:
                if (items is not null && (uint)HighlightedIndex < (uint)items.Count)
                {
                    SelectMenuItem(items[HighlightedIndex]);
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
}
