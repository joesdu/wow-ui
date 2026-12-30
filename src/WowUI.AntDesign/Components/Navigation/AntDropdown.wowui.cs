using WowUI.Controls;
using WowUI.Core;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.AntDesign;

/// <summary>Trigger interaction mode for <see cref="AntDropdown"/>.</summary>
public enum AntDropdownTrigger : byte
{
    Hover = 0,
    Click = 1,
    ContextMenu = 2
}

/// <summary>
/// Ant Design v5 Dropdown (<c>AntDropdown.wowui</c> + <c>AntDropdown.wowui.cs</c>)
/// anchoring an <see cref="AntMenu"/> popup via <see cref="PortalOverlayManager"/> + <see cref="OverlayPositioner"/>
/// with Hover/Click/ContextMenu triggers, 12 placements, AutoFlip/AutoShift, and Esc/outside-click dismissal.
/// </summary>
public partial class AntDropdown
{
    private readonly ScopedState<bool> _uncontrolledOpen = new(false);
    private PortalOverlayManager? _activeOverlays;
    private NodeId _ownedPortalRoot = NodeId.None;
    private AntMenu? _popupMenu;
    private ReactiveScheduler? _mountedScheduler;
    private ITimer? _hoverCloseTimer;
    private bool _isTriggerHovered;
    private bool _isPopupHovered;
    private bool _suppressClosedNotify;

    /// <summary>Controllable clock used for hover-leave grace delay.</summary>
    public TimeProvider TimeProvider { get; set; } = TimeProvider.System;

    /// <summary>Hover-leave grace delay in milliseconds allowing pointer travel from trigger to menu.</summary>
    public int MouseLeaveDelayMs { get; set; } = 120;

    /// <summary>Menu items rendered inside the dropdown overlay.</summary>
    public IReadOnlyList<AntMenuItem> MenuItems
    {
        get;
        set
        {
            field = value ?? [];
            if (_popupMenu is not null)
            {
                _popupMenu.Items = field;
            }
        }
    } = [];

    /// <summary>Optional external <see cref="PortalOverlayManager"/>; creates an isolated fallback host when omitted.</summary>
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

    /// <summary>Effective dropdown visibility state.</summary>
    public bool IsOpen => Open ?? _uncontrolledOpen.Value;

    /// <summary>Active portal overlay entry while open, or <see langword="null"/> when closed.</summary>
    public OverlayEntry? ActiveOverlay { get; private set; }

    /// <summary>Trigger wrapper node.</summary>
    public NodeId TriggerNode { get; private set; } = NodeId.None;

    /// <summary>Opens or closes the dropdown programmatically.</summary>
    public void SetOpen(bool open)
    {
        if (Disabled && open) return;
        CancelHoverCloseTimer();
        var prev = IsOpen;
        if (!Open.HasValue)
        {
            _uncontrolledOpen.Value = open;
        }
        SyncOverlay();
        if (prev != open)
        {
            OnOpenChange?.Invoke(open);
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
            _ownedPortalRoot = arena.CreateNode(ElementTag.Portal, "ant-dropdown-portal");
            arena.AppendChild(rootNode, _ownedPortalRoot);
            var ownedOverlays = new PortalOverlayManager(arena, _ownedPortalRoot);
            _activeOverlays = ownedOverlays;
            disposables.Add(ownedOverlays);
        }

        var scheduler = ReactiveScheduler.Current;
        _mountedScheduler = scheduler;
        disposables.Add(new ReactiveEffect(() =>
        {
            _ = IsOpen;
            if (arena.IsAlive(rootNode))
            {
                SyncOverlay();
            }
        }, scheduler));

        disposables.Add(new ActionDisposable(() =>
        {
            CancelHoverCloseTimer();
            _isTriggerHovered = false;
            _isPopupHovered = false;
            CloseOverlayCore();
            _activeOverlays = null;
            _ownedPortalRoot = NodeId.None;
            _mountedScheduler = null;
        }));

        BindConfigThemeIfPresent(arena, rootNode, ref disposables);
    }

    protected override void RegisterOwnStyleSheet(NodeArena arena, in ResolvedTheme theme, StyleSheetCache cache, ConfigProvider? config)
    {
        var token = DropdownToken.FromAlias(theme.Alias);
        ActiveStyleSheet = RegisterGeneratedStyleSheet(arena, in theme, in token, cache, 0u);
        if (_popupMenu is not null && !_popupMenu.RootNode.IsNone && arena.IsAlive(_popupMenu.RootNode))
        {
            _popupMenu.ApplyTheme(arena, in theme, cache);
        }
    }

    private void SyncOverlay()
    {
        if (IsOpen && !Disabled)
        {
            OpenOverlayCore();
        }
        else
        {
            CloseOverlayCore();
        }
    }

    private void OpenOverlayCore()
    {
        if (ActiveOverlay is not null || MountedArena is not { } arena || _activeOverlays is null || TriggerNode.IsNone)
        {
            return;
        }

        var dropdownClass = CssAtomRegistry.Intern("ant-dropdown");
        var estimatedHeight = MathF.Max(48f, (MenuItems.Count * 40f) + 12f);
        var viewport = ResolveViewportRect(ViewportRect);

        ActiveOverlay = _activeOverlays.OpenAnchored(
            kind: OverlayKind.Dropdown,
            anchorNode: TriggerNode,
            viewportRect: viewport,
            popupWidth: 180f,
            popupHeight: estimatedHeight,
            placement: Placement,
            offset: 4f,
            autoFlip: true,
            autoShift: true,
            dismissOnClickOutside: true,
            dismissOnEscape: true,
            renderContent: (ref ComponentMountContext c, NodeId host, NodeId before, ref DisposableBag d) =>
            {
                var box = c.CreateElement(ElementTag.Div, "ant-dropdown");
                StyleResolver.SetNodeScope(arena, box, StyleKey.ScopeId);
                arena.ToggleClass(box, dropdownClass, true);
                c.AttachChild(host, box, before);

                void OnPopupEnter(RoutedEvent _)
                {
                    _isPopupHovered = true;
                    CancelHoverCloseTimer();
                }
                void OnPopupLeave(RoutedEvent _)
                {
                    _isPopupHovered = false;
                    if (Trigger == AntDropdownTrigger.Hover && !_isTriggerHovered)
                    {
                        ScheduleHoverClose();
                    }
                }
                arena.AddEventListener(box, EventKind.PointerEnter, OnPopupEnter);
                arena.AddEventListener(box, EventKind.PointerLeave, OnPopupLeave);
                d.Add(new ActionDisposable(() =>
                {
                    _isPopupHovered = false;
                    if (arena.IsAlive(box))
                    {
                        arena.RemoveEventListener(box, EventKind.PointerEnter, OnPopupEnter);
                        arena.RemoveEventListener(box, EventKind.PointerLeave, OnPopupLeave);
                    }
                }));

                var menu = new AntMenu
                {
                    Mode = AntMenuMode.Vertical,
                    Items = MenuItems,
                    Selectable = false,
                    OnClick = info =>
                    {
                        OnMenuClick?.Invoke(info);
                        SetOpen(false);
                    }
                };
                _popupMenu = menu;
                c.MountChild(menu, box, ref d);
                var theme = CurrentTheme;
                var cache = ResolveStyleCache();
                menu.ApplyTheme(arena, in theme, cache);
                StyleResolver.ResolveTree(arena, box);
            },
            onClosed: (_, reason) =>
            {
                ActiveOverlay = null;
                _popupMenu = null;
                _isPopupHovered = false;
                CancelHoverCloseTimer();
                var wasOpen = IsOpen;
                if (!Open.HasValue)
                {
                    _uncontrolledOpen.Value = false;
                }
                if (!_suppressClosedNotify && reason != OverlayDismissReason.OverlayLayerDisposed && wasOpen)
                {
                    OnOpenChange?.Invoke(false);
                }
            });
    }

    private void CloseOverlayCore()
    {
        if (ActiveOverlay is not null && _activeOverlays is not null)
        {
            var entry = ActiveOverlay;
            ActiveOverlay = null;
            _popupMenu = null;
            _suppressClosedNotify = true;
            try
            {
                _activeOverlays.Close(entry, OverlayDismissReason.Programmatic);
            }
            finally
            {
                _suppressClosedNotify = false;
            }
        }
    }

    private void HandleTriggerClick()
    {
        if (Disabled || Trigger != AntDropdownTrigger.Click) return;
        SetOpen(!IsOpen);
    }

    private void HandleTriggerPointerDown(RoutedEvent evt)
    {
        if (Disabled || Trigger != AntDropdownTrigger.ContextMenu) return;
        // Right mouse button (2) opens context menu
        if (evt.PointerButton == 2)
        {
            evt.PreventDefault();
            evt.StopPropagation();
            SetOpen(true);
        }
    }

    private void HandlePointerEnter()
    {
        if (Disabled || Trigger != AntDropdownTrigger.Hover) return;
        _isTriggerHovered = true;
        CancelHoverCloseTimer();
        SetOpen(true);
    }

    private void HandlePointerLeave()
    {
        if (Trigger != AntDropdownTrigger.Hover) return;
        _isTriggerHovered = false;
        if (_isPopupHovered) return;
        ScheduleHoverClose();
    }

    private void ScheduleHoverClose()
    {
        CancelHoverCloseTimer();
        if (MouseLeaveDelayMs <= 0)
        {
            if (!_isTriggerHovered && !_isPopupHovered) SetOpen(false);
            return;
        }

        _hoverCloseTimer = TimeProvider.CreateTimer(
            static state =>
            {
                var self = (AntDropdown)state!;
                if (self._mountedScheduler is { } sched)
                {
                    sched.PostToFrame(() =>
                    {
                        if (!self._isTriggerHovered && !self._isPopupHovered)
                        {
                            self.SetOpen(false);
                        }
                    });
                }
                else if (!self._isTriggerHovered && !self._isPopupHovered)
                {
                    self.SetOpen(false);
                }
            },
            this,
            TimeSpan.FromMilliseconds(MouseLeaveDelayMs),
            Timeout.InfiniteTimeSpan);
    }

    private void CancelHoverCloseTimer()
    {
        _hoverCloseTimer?.Dispose();
        _hoverCloseTimer = null;
    }
}
