using WowUI.Controls;
using WowUI.Core;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.ArcDesign;

/// <summary>
/// Arc Design trigger-anchored dropdown menu (<c>ArcDropdownMenu.wowui</c> + <c>ArcDropdownMenu.wowui.cs</c>)
/// supporting default button or custom <c>&lt;slot /&gt;</c> trigger, 12-placement <see cref="OverlayPositioner"/>,
/// keyboard arrow/Enter/Escape navigation, icons, shortcuts, separators, and danger actions.
/// </summary>
public partial class ArcDropdownMenu
{
    private static readonly ushort ClsPanel = CssAtomRegistry.Intern("arc-dropdown-panel");
    private static readonly ushort ClsItem = CssAtomRegistry.Intern("arc-dropdown-item");
    private static readonly ushort ClsItemDanger = CssAtomRegistry.Intern("arc-dropdown-item-danger");
    private static readonly ushort ClsItemHighlight = CssAtomRegistry.Intern("arc-dropdown-item-highlight");
    private static readonly ushort ClsIcon = CssAtomRegistry.Intern("arc-dropdown-icon");
    private static readonly ushort ClsLabel = CssAtomRegistry.Intern("arc-dropdown-label");
    private static readonly ushort ClsShortcut = CssAtomRegistry.Intern("arc-dropdown-shortcut");
    private static readonly ushort ClsSeparator = CssAtomRegistry.Intern("arc-dropdown-sep");

    private readonly ArcScopedState<bool> _uncontrolledOpen = new(false);
    private readonly List<(int Index, NodeId Node)> _rowNodes = [with(8)];
    private PortalOverlayManager? _activeOverlays;
    private PortalOverlayManager? _ownedOverlays;
    private NodeId _ownedPortalRoot = NodeId.None;
    private bool _closingInternally;

    /// <summary>Disables opening the dropdown menu when <see langword="true"/>.</summary>
    public bool Disabled { get; set; }

    /// <summary>Optional external <see cref="PortalOverlayManager"/>; falls back to an owned portal host.</summary>
    public PortalOverlayManager? OverlayManager
    {
        get;
        set
        {
            if (ReferenceEquals(field, value)) return;
            field = value;
            if (MountedArena is { } arena && value is not null && !ReferenceEquals(_activeOverlays, value))
            {
                CloseOverlayCore();
                _ownedOverlays?.Dispose();
                _ownedOverlays = null;
                _activeOverlays = value;
                if (!_ownedPortalRoot.IsNone && arena.IsAlive(_ownedPortalRoot))
                {
                    arena.DestroySubtree(_ownedPortalRoot);
                    _ownedPortalRoot = NodeId.None;
                }
            }
        }
    }

    /// <summary>Optional explicit viewport bounds used for anchor flip/shift calculations.</summary>
    public LayoutRect ViewportRect { get; set; }

    /// <summary>
    /// Controls leading icon-column reservation across dropdown rows: <see langword="null"/> (default) automatically
    /// aligns labels whenever any item has a leading icon, swatch, checkmark, or custom slot while keeping pure text
    /// menus compact; <see langword="true"/> always reserves the column; <see langword="false"/> disables reservation.
    /// </summary>
    public bool? ReserveIconColumn { get; set; }

    /// <summary>Active floating dropdown panel node while open, or <see cref="NodeId.None"/>.</summary>
    public NodeId PanelNode { get; private set; } = NodeId.None;

    /// <summary>Effective dropdown visibility state.</summary>
    public bool IsOpen => Open ?? _uncontrolledOpen.Value;

    /// <summary>Active portal entry while open, or <see langword="null"/>.</summary>
    public OverlayEntry? ActiveOverlay { get; private set; }

    /// <summary>Trigger anchor node.</summary>
    public NodeId TriggerNode { get; private set; } = NodeId.None;

    /// <summary>Currently highlighted item index, or <c>-1</c>.</summary>
    public int HighlightedIndex { get; private set; } = -1;

    /// <summary>Programmatically opens or closes the dropdown menu.</summary>
    public void SetOpen(bool open)
    {
        if (Disabled && open) return;
        var prev = IsOpen;
        if (!Open.HasValue) _uncontrolledOpen.Value = open;
        SyncOverlay();
        if (prev != open) OnOpenChange?.Invoke(open);
    }

    /// <summary>Toggles dropdown visibility.</summary>
    public void Toggle() => SetOpen(!IsOpen);

    /// <summary>Selects <paramref name="item"/>, invokes callbacks, and closes the dropdown.</summary>
    public void SelectItem(ArcMenuItem item)
    {
        ArgumentNullException.ThrowIfNull(item);
        if (item.Disabled || item.IsSeparator) return;
        item.OnSelect?.Invoke();
        OnItemSelect?.Invoke(item);
        SetOpen(false);
    }

    partial void OnBuilding(ref ComponentMountContext ctx, ref DisposableBag disposables)
    {
        AttachArena(ctx.Arena);
        _uncontrolledOpen.Attach(ref disposables);
    }

    partial void OnBuilt(ref ComponentMountContext ctx, NodeId rootNode, ref DisposableBag disposables)
    {
        var arena = ctx.Arena;
        if (OverlayManager is not null)
        {
            _activeOverlays = OverlayManager;
        }
        else if (PortalOverlayManager.TryGetForArena(arena) is { } ambientOverlays)
        {
            _activeOverlays = ambientOverlays;
        }
        else
        {
            _ownedPortalRoot = arena.CreateNode(ElementTag.Portal, "arc-dropdown-portal");
            arena.AppendChild(rootNode, _ownedPortalRoot);
            _ownedOverlays = new PortalOverlayManager(arena, _ownedPortalRoot);
            _activeOverlays = _ownedOverlays;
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
            _ownedOverlays?.Dispose();
            _ownedOverlays = null;
            _activeOverlays = null;
            _ownedPortalRoot = NodeId.None;
        }));

        ApplyRootSemantics(arena, rootNode, role: SemanticsRole.Button, name: TriggerLabel, isEnabled: !Disabled, isFocusable: !Disabled);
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

        if (!PanelNode.IsNone && arena.IsAlive(PanelNode))
        {
            ApplyExtendedLayoutTree(arena, PanelNode, in token);
            StyleResolver.ResolveTree(arena, PanelNode);
        }
    }

    private void SyncOverlay()
    {
        if (IsOpen && !Disabled) OpenOverlayCore();
        else CloseOverlayCore();
    }

    private void OpenOverlayCore()
    {
        if (ActiveOverlay is { IsOpen: true } || MountedArena is not { } arena || _activeOverlays is null || TriggerNode.IsNone)
        {
            return;
        }

        var theme = CurrentTheme;
        var global = ResolveArcToken(in theme, ResolveActiveConfigProvider(), out _);
        var token = ArcMenuToken.FromGlobal(in global);
        var cache = ResolveStyleCache();
        var scopeId = StyleKey.ScopeId;
        var items = Items;
        var estimatedHeight = ArcMenuNavigationHelper.EstimateMenuHeight(items, token.ItemHeight);
        HighlightedIndex = ArcMenuNavigationHelper.FindEdgeEnabledIndex(items, fromStart: true);

        ActiveOverlay = _activeOverlays.OpenAnchored(
            kind: OverlayKind.Dropdown,
            anchorNode: TriggerNode,
            viewportRect: ResolveViewportRect(ViewportRect),
            popupWidth: 204f,
            popupHeight: estimatedHeight,
            placement: Placement,
            offset: 4f,
            viewportPadding: 8f,
            autoFlip: true,
            autoShift: true,
            dismissOnClickOutside: true,
            dismissOnEscape: true,
            restoreFocusOnClose: true,
            renderContent: (ref ComponentMountContext c, NodeId host, NodeId before, ref DisposableBag d) =>
            {
                var panel = c.CreateElement(ElementTag.Div, "arc-dropdown-panel");
                StyleResolver.SetNodeScope(arena, panel, scopeId);
                arena.ToggleClass(panel, ClsPanel, true);
                c.AttachChild(host, panel, before);
                PanelNode = panel;

                SemanticsTree.SetSemantics(arena, panel, role: SemanticsRole.List, name: TriggerLabel);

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
                    SelectItem,
                    HandleMenuKeyDown,
                    reserveLeadingColumn: ReserveIconColumn);

                ArcMenuNavigationHelper.SyncHighlightClass(arena, _rowNodes, ClsItemHighlight, HighlightedIndex);
                ApplyExtendedLayoutTree(arena, panel, in token);
                StyleResolver.ResolveTree(arena, panel);

                d.Add(new ActionDisposable(() =>
                {
                    PanelNode = NodeId.None;
                    _rowNodes.Clear();
                }));
            },
            onClosed: (entry, reason) =>
            {
                if (ReferenceEquals(ActiveOverlay, entry))
                {
                    ActiveOverlay = null;
                    PanelNode = NodeId.None;
                    _rowNodes.Clear();
                    HighlightedIndex = -1;
                }
                if (!_closingInternally && reason != OverlayDismissReason.Programmatic && reason != OverlayDismissReason.OverlayLayerDisposed)
                {
                    var wasOpen = IsOpen;
                    if (!Open.HasValue) _uncontrolledOpen.Value = false;
                    if (wasOpen) OnOpenChange?.Invoke(false);
                }
            });
    }

    private void CloseOverlayCore()
    {
        if (ActiveOverlay is { IsOpen: true } entry && _activeOverlays is not null)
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
        ActiveOverlay = null;
        PanelNode = NodeId.None;
        _rowNodes.Clear();
        HighlightedIndex = -1;
    }

    private void HandleTriggerClick()
    {
        if (Disabled) return;
        Toggle();
    }

    private void HandleTriggerKeyDown(RoutedEvent evt)
    {
        if (Disabled) return;
        if (IsOpen)
        {
            HandleMenuKeyDown(evt);
            return;
        }
        var key = (VirtualKey)evt.KeyCode;
        if (key is VirtualKey.Enter or VirtualKey.Space or VirtualKey.Down)
        {
            SetOpen(true);
            evt.PreventDefault();
            evt.StopPropagation();
        }
    }

    private void SetHighlighted(int index)
    {
        HighlightedIndex = index;
        if (MountedArena is { } arena)
        {
            ArcMenuNavigationHelper.SyncHighlightClass(arena, _rowNodes, ClsItemHighlight, HighlightedIndex);
        }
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
                    SelectItem(items[HighlightedIndex]);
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
