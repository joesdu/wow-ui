using WowUI.Controls;
using WowUI.Core;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.ArcDesign;

/// <summary>
/// Arc Design profile trigger and account dropdown menu (<c>ArcUserMenu.wowui</c> + <c>ArcUserMenu.wowui.cs</c>)
/// displaying user initials avatar, name, email, status text, custom account menu items, and a sign-out action.
/// </summary>
public partial class ArcUserMenu
{
    private static readonly ushort ClsPanel = CssAtomRegistry.Intern("arc-user-menu-panel");
    private static readonly ushort ClsHeader = CssAtomRegistry.Intern("arc-user-menu-header");
    private static readonly ushort ClsHeaderInfo = CssAtomRegistry.Intern("arc-user-menu-header-info");
    private static readonly ushort ClsAvatar = CssAtomRegistry.Intern("arc-user-menu-avatar");
    private static readonly ushort ClsInitials = CssAtomRegistry.Intern("arc-user-menu-initials");
    private static readonly ushort ClsName = CssAtomRegistry.Intern("arc-user-menu-name");
    private static readonly ushort ClsEmail = CssAtomRegistry.Intern("arc-user-menu-email");
    private static readonly ushort ClsStatus = CssAtomRegistry.Intern("arc-user-menu-status");
    private static readonly ushort ClsItem = CssAtomRegistry.Intern("arc-user-menu-item");
    private static readonly ushort ClsItemDanger = CssAtomRegistry.Intern("arc-user-menu-item-danger");
    private static readonly ushort ClsItemHighlight = CssAtomRegistry.Intern("arc-user-menu-item-highlight");
    private static readonly ushort ClsIcon = CssAtomRegistry.Intern("arc-user-menu-icon");
    private static readonly ushort ClsLabel = CssAtomRegistry.Intern("arc-user-menu-label");
    private static readonly ushort ClsShortcut = CssAtomRegistry.Intern("arc-user-menu-shortcut");
    private static readonly ushort ClsSeparator = CssAtomRegistry.Intern("arc-user-menu-sep");

    private readonly ArcScopedState<bool> _uncontrolledOpen = new(false);
    private readonly List<(int Index, NodeId Node)> _rowNodes = new(8);
    private NodeId _triggerNode = NodeId.None;
    private PortalOverlayManager? _overlayManager;
    private PortalOverlayManager? _activeOverlays;
    private NodeId _ownedPortalRoot = NodeId.None;
    private OverlayEntry? _openEntry;
    private NodeId _panelNode = NodeId.None;
    private bool _closingInternally;

    /// <summary>Optional external <see cref="PortalOverlayManager"/>; falls back to an owned portal host.</summary>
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

    /// <summary>Preferred anchor placement for the account dropdown (default <see cref="OverlayPlacement.BottomRight"/>).</summary>
    public OverlayPlacement Placement { get; set; } = OverlayPlacement.BottomRight;

    /// <summary>Optional explicit viewport bounds used for anchor flip/shift calculations.</summary>
    public LayoutRect ViewportRect { get; set; }

    /// <summary>
    /// Controls leading icon-column reservation across account menu rows: <see langword="null"/> (default) automatically
    /// aligns labels whenever any item (or the sign-out row) displays a leading visual while keeping pure text menus
    /// compact; <see langword="true"/> always reserves the column; <see langword="false"/> disables reservation.
    /// </summary>
    public bool? ReserveIconColumn { get; set; }

    /// <summary>Active floating user menu panel node while open, or <see cref="NodeId.None"/>.</summary>
    public NodeId PanelNode => _panelNode;

    /// <summary>Optional callback invoked when dropdown visibility changes.</summary>
    public Action<bool>? OnOpenChange { get; set; }

    /// <summary>Label for the sign-out menu action (default <c>"Sign out"</c>).</summary>
    public string SignOutLabel { get; set; } = "Sign out";

    /// <summary>Effective dropdown visibility state.</summary>
    public bool IsOpen => Open ?? _uncontrolledOpen.Value;

    /// <summary>Active portal overlay entry while open, or <see langword="null"/>.</summary>
    public OverlayEntry? ActiveOverlay => _openEntry;

    /// <summary>Currently highlighted item index, or <c>-1</c>.</summary>
    public int HighlightedIndex { get; private set; } = -1;

    /// <summary>Resolved 1-2 character avatar initials derived from <see cref="AvatarInitials"/> or <see cref="UserName"/>.</summary>
    public string ResolvedInitials
    {
        get
        {
            if (!string.IsNullOrWhiteSpace(AvatarInitials))
            {
                var raw = AvatarInitials.Trim();
                return raw.Length <= 2 ? raw.ToUpperInvariant() : raw[..2].ToUpperInvariant();
            }
            if (string.IsNullOrWhiteSpace(UserName)) return "U";

            var parts = UserName.Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length == 1)
            {
                return parts[0].Length >= 2
                    ? parts[0][..2].ToUpperInvariant()
                    : parts[0].ToUpperInvariant();
            }
            return string.Concat(char.ToUpperInvariant(parts[0][0]), char.ToUpperInvariant(parts[^1][0]));
        }
    }

    /// <summary>Opens or closes the account menu dropdown.</summary>
    public void SetOpen(bool open)
    {
        var prev = IsOpen;
        if (!Open.HasValue) _uncontrolledOpen.Value = open;
        SyncOverlay();
        if (prev != open) OnOpenChange?.Invoke(open);
    }

    /// <summary>Toggles account dropdown visibility.</summary>
    public void Toggle() => SetOpen(!IsOpen);

    /// <summary>Triggers <see cref="OnSignOut"/> and closes the menu.</summary>
    public void SignOut()
    {
        SetOpen(false);
        OnSignOut?.Invoke();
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
            _ownedPortalRoot = arena.CreateNode(ElementTag.Portal, "arc-user-menu-portal");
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
            if (!_ownedPortalRoot.IsNone)
            {
                _activeOverlays?.Dispose();
            }
            _activeOverlays = null;
            _ownedPortalRoot = NodeId.None;
        }));

        ApplyRootSemantics(arena, rootNode, role: SemanticsRole.Button, name: !string.IsNullOrEmpty(UserName) ? UserName : "Account menu", isFocusable: true);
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
            StyleResolver.ResolveTree(arena, _panelNode);
        }
    }

    private void SyncOverlay()
    {
        if (IsOpen) OpenOverlayCore();
        else CloseOverlayCore();
    }

    private void OpenOverlayCore()
    {
        if (_openEntry is { IsOpen: true } || MountedArena is not { } arena || _activeOverlays is null || _triggerNode.IsNone)
        {
            return;
        }

        var theme = CurrentTheme;
        var global = ResolveArcToken(in theme, ResolveActiveConfigProvider(), out _);
        var token = ArcMenuToken.FromGlobal(in global);
        var cache = ResolveStyleCache();
        var scopeId = StyleKey.ScopeId;
        var items = Items;
        var showSignOut = OnSignOut is not null;
        var extraH = 56f + (showSignOut ? token.ItemHeight + 12f : 0f);
        var estimatedHeight = ArcMenuNavigationHelper.EstimateMenuHeight(items, token.ItemHeight, extraH);
        HighlightedIndex = ArcMenuNavigationHelper.FindEdgeEnabledIndex(items, fromStart: true);

        _openEntry = _activeOverlays.OpenAnchored(
            kind: OverlayKind.Dropdown,
            anchorNode: _triggerNode,
            viewportRect: ResolveViewportRect(ViewportRect),
            popupWidth: 244f,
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
                var panel = c.CreateElement(ElementTag.Div, "arc-user-menu-panel");
                StyleResolver.SetNodeScope(arena, panel, scopeId);
                arena.ToggleClass(panel, ClsPanel, true);
                c.AttachChild(host, panel, before);
                _panelNode = panel;

                SemanticsTree.SetSemantics(arena, panel, role: SemanticsRole.List, name: !string.IsNullOrEmpty(UserName) ? UserName : "Account");

                var header = c.CreateElement(ElementTag.Div, "arc-user-menu-header");
                StyleResolver.SetNodeScope(arena, header, scopeId);
                arena.ToggleClass(header, ClsHeader, true);
                arena.AppendChild(panel, header);

                var avatar = c.CreateElement(ElementTag.Div, "arc-user-menu-avatar");
                StyleResolver.SetNodeScope(arena, avatar, scopeId);
                arena.ToggleClass(avatar, ClsAvatar, true);
                arena.AppendChild(header, avatar);

                var initNode = c.CreateText(avatar, ResolvedInitials, "arc-user-menu-initials");
                StyleResolver.SetNodeScope(arena, initNode, scopeId);
                arena.ToggleClass(initNode, ClsInitials, true);

                var info = c.CreateElement(ElementTag.Div, "arc-user-menu-header-info");
                StyleResolver.SetNodeScope(arena, info, scopeId);
                arena.ToggleClass(info, ClsHeaderInfo, true);
                arena.AppendChild(header, info);

                if (!string.IsNullOrEmpty(UserName))
                {
                    var nameNode = c.CreateText(info, UserName, "arc-user-menu-name");
                    StyleResolver.SetNodeScope(arena, nameNode, scopeId);
                    arena.ToggleClass(nameNode, ClsName, true);
                }

                if (!string.IsNullOrEmpty(UserEmail))
                {
                    var emailNode = c.CreateText(info, UserEmail, "arc-user-menu-email");
                    StyleResolver.SetNodeScope(arena, emailNode, scopeId);
                    arena.ToggleClass(emailNode, ClsEmail, true);
                }

                if (!string.IsNullOrEmpty(StatusText))
                {
                    var statusNode = c.CreateText(info, StatusText, "arc-user-menu-status");
                    StyleResolver.SetNodeScope(arena, statusNode, scopeId);
                    arena.ToggleClass(statusNode, ClsStatus, true);
                }

                if (items is { Count: > 0 })
                {
                    var sep = c.CreateElement(ElementTag.Div, "arc-user-menu-sep-top");
                    StyleResolver.SetNodeScope(arena, sep, scopeId);
                    arena.ToggleClass(sep, ClsSeparator, true);
                    arena.AppendChild(panel, sep);

                    var reserveLeading = ReserveIconColumn ?? (showSignOut || ArcMenuNavigationHelper.HasAnyLeadingVisual(items));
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
                        reserveLeadingColumn: reserveLeading);

                    ArcMenuNavigationHelper.SyncHighlightClass(arena, _rowNodes, ClsItemHighlight, HighlightedIndex);
                }

                if (showSignOut)
                {
                    var sep = c.CreateElement(ElementTag.Div, "arc-user-menu-sep-bottom");
                    StyleResolver.SetNodeScope(arena, sep, scopeId);
                    arena.ToggleClass(sep, ClsSeparator, true);
                    arena.AppendChild(panel, sep);

                    var signOutBtn = c.CreateElement(ElementTag.Button, "arc-user-menu-signout");
                    StyleResolver.SetNodeScope(arena, signOutBtn, scopeId);
                    arena.ToggleClass(signOutBtn, ClsItem, true);
                    arena.ToggleClass(signOutBtn, ClsItemDanger, true);
                    arena.SetTabIndex(signOutBtn, 0);
                    arena.AppendChild(panel, signOutBtn);

                    var iconWrap = c.CreateElement(ElementTag.Div, "arc-user-menu-signout-icon");
                    StyleResolver.SetNodeScope(arena, iconWrap, scopeId);
                    arena.ToggleClass(iconWrap, ClsIcon, true);
                    arena.AppendChild(signOutBtn, iconWrap);

                    var icon = new ArcIcon { Name = ArcIconName.LogOut, Size = 15f };
                    c.MountChild(icon, iconWrap, ref d);
                    icon.ApplyTheme(arena, in theme, cache);

                    var label = c.CreateText(signOutBtn, SignOutLabel, "arc-user-menu-signout-label");
                    StyleResolver.SetNodeScope(arena, label, scopeId);
                    arena.ToggleClass(label, ClsLabel, true);

                    void OnSignOutClick(RoutedEvent evt)
                    {
                        evt.StopPropagation();
                        SignOut();
                    }

                    void OnSignOutKeyDown(RoutedEvent evt)
                    {
                        var key = (VirtualKey)evt.KeyCode;
                        if (key is VirtualKey.Enter or VirtualKey.Space)
                        {
                            evt.PreventDefault();
                            evt.StopPropagation();
                            SignOut();
                            return;
                        }
                        HandleMenuKeyDown(evt);
                    }

                    arena.AddEventListener(signOutBtn, EventKind.Click, OnSignOutClick);
                    arena.AddEventListener(signOutBtn, EventKind.KeyDown, OnSignOutKeyDown);
                    d.Add(new ActionDisposable(() =>
                    {
                        if (arena.IsAlive(signOutBtn))
                        {
                            arena.RemoveEventListener(signOutBtn, EventKind.Click, OnSignOutClick);
                            arena.RemoveEventListener(signOutBtn, EventKind.KeyDown, OnSignOutKeyDown);
                        }
                    }));
                }

                ApplyExtendedLayoutTree(arena, panel, in token);
                StyleResolver.ResolveTree(arena, panel);

                d.Add(new ActionDisposable(() =>
                {
                    _panelNode = NodeId.None;
                    _rowNodes.Clear();
                }));
            },
            onClosed: (entry, reason) =>
            {
                if (ReferenceEquals(_openEntry, entry))
                {
                    _openEntry = null;
                    _panelNode = NodeId.None;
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
        _rowNodes.Clear();
        HighlightedIndex = -1;
    }

    private void SelectItem(ArcMenuItem item)
    {
        if (item.Disabled || item.IsSeparator) return;
        item.OnSelect?.Invoke();
        OnItemSelect?.Invoke(item);
        SetOpen(false);
    }

    private void SetHighlighted(int index)
    {
        HighlightedIndex = index;
        if (MountedArena is { } arena)
        {
            ArcMenuNavigationHelper.SyncHighlightClass(arena, _rowNodes, ClsItemHighlight, HighlightedIndex);
        }
    }

    private void HandleTriggerKeyDown(RoutedEvent evt)
    {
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
