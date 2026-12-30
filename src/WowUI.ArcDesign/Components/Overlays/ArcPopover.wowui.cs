using WowUI.Controls;
using WowUI.Core;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.ArcDesign;

/// <summary>Trigger mode controlling how <see cref="ArcPopover"/> opens and closes.</summary>
public enum ArcPopoverTrigger : byte
{
    Click = 0,
    Hover = 1
}

/// <summary>
/// Arc Design anchored floating popover (<c>ArcPopover.wowui</c> + <c>ArcPopover.wowui.cs</c>)
/// supporting 12 <see cref="OverlayPlacement"/> positions with automatic viewport flip/shift,
/// Click and Hover triggers, Esc/outside-click dismissal, and <c>slot="content"</c>.
/// </summary>
public partial class ArcPopover
{
    private static readonly ushort ClsCard = CssAtomRegistry.Intern("arc-popover-card");
    private static readonly ushort ClsTitle = CssAtomRegistry.Intern("arc-popover-title");
    private static readonly ushort ClsDivider = CssAtomRegistry.Intern("arc-popover-divider");
    private static readonly ushort ClsContent = CssAtomRegistry.Intern("arc-popover-content");

    private readonly ArcScopedState<bool> _uncontrolledOpen = new(false);
    private PortalOverlayManager? _activeOverlays;
    private PortalOverlayManager? _ownedOverlays;
    private NodeId _ownedPortalRoot = NodeId.None;
    private ReactiveScheduler? _mountedScheduler;
    private ITimer? _hoverTimer;
    private bool _hasPendingTransition;
    private bool _pendingTargetOpen;
    private long _pendingStartTimestamp;
    private TimeSpan _pendingDelay;
    private bool _isTriggerHovered;
    private bool _isPopupHovered;
    private bool _closingInternally;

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

    /// <summary>Preferred popover width in logical pixels (default <c>260</c>).</summary>
    public float PopupWidth { get; set; } = 260f;

    /// <summary>Preferred popover height in logical pixels (default <c>120</c>).</summary>
    public float PopupHeight { get; set; } = 120f;

    /// <summary>Controllable clock used for Hover trigger enter/leave grace delays.</summary>
    public TimeProvider TimeProvider { get; set; } = TimeProvider.System;

    /// <summary>Hover grace delay in milliseconds (default <c>100</c>).</summary>
    public int HoverDelayMs { get; set; } = 100;

    /// <summary>Optional custom content slot synchronized with <c>slot="content"</c>.</summary>
    public WowSlot? ContentSlot
    {
        get => GetSlot("content");
        set => SetSlot("content", value);
    }

    /// <summary>Effective visibility state (controlled <see cref="Open"/> or internal uncontrolled state).</summary>
    public bool IsOpen => Open ?? _uncontrolledOpen.Value;

    /// <summary>Trigger wrapper node anchored by <see cref="OverlayPositioner"/>.</summary>
    public NodeId TriggerNode { get; private set; } = NodeId.None;

    /// <summary>Active portal overlay entry while open, or <see langword="null"/>.</summary>
    public OverlayEntry? ActiveOverlay { get; private set; }

    /// <summary>Mounted popover card node while open, or <see cref="NodeId.None"/>.</summary>
    public NodeId PopoverNode { get; private set; } = NodeId.None;

    /// <summary>Sets the popover open state and invokes <see cref="OnOpenChange"/> on transitions.</summary>
    public void SetOpen(bool open)
    {
        CancelHoverTimer();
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

    /// <summary>Toggles the popover visibility.</summary>
    public void Toggle() => SetOpen(!IsOpen);

    /// <summary>Recomputes anchor placement while open.</summary>
    public void RepositionIfOpen()
    {
        if (_activeOverlays is not null && ActiveOverlay is { IsOpen: true } entry && !TriggerNode.IsNone)
        {
            _ = _activeOverlays.RepositionToAnchor(
                entry,
                ResolveViewportRect(ViewportRect),
                placement: Placement,
                popupWidth: PopupWidth > 0f ? PopupWidth : 260f,
                popupHeight: PopupHeight > 0f ? PopupHeight : 120f,
                offset: 6f);
        }
    }

    /// <summary>Evaluates pending hover open/close delays against <see cref="TimeProvider"/>.</summary>
    public bool ProcessPendingTimers()
    {
        if (!_hasPendingTransition) return false;
        if (TimeProvider.GetElapsedTime(_pendingStartTimestamp) >= _pendingDelay)
        {
            var target = _pendingTargetOpen;
            CancelHoverTimer();
            SetOpen(target);
            return true;
        }
        return false;
    }

    partial void OnBuilding(ref ComponentMountContext ctx, ref DisposableBag disposables)
    {
        AttachArena(ctx.Arena);
        _uncontrolledOpen.Attach(ref disposables);
    }

    partial void OnBuilt(ref ComponentMountContext ctx, NodeId rootNode, ref DisposableBag disposables)
    {
        var arena = ctx.Arena;
        _mountedScheduler = ReactiveScheduler.Current;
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
            _ownedPortalRoot = arena.CreateNode(ElementTag.Portal, "arc-popover-portal");
            arena.AppendChild(rootNode, _ownedPortalRoot);
            _ownedOverlays = new PortalOverlayManager(arena, _ownedPortalRoot);
            _activeOverlays = _ownedOverlays;
        }

        var scheduler = _mountedScheduler;
        disposables.Add(new ReactiveEffect(() =>
        {
            _ = IsOpen;
            if (arena.IsAlive(rootNode)) SyncOverlay();
        }, scheduler));

        disposables.Add(new ActionDisposable(() =>
        {
            CancelHoverTimer();
            _isTriggerHovered = false;
            _isPopupHovered = false;
            CloseOverlayCore();
            _ownedOverlays?.Dispose();
            _ownedOverlays = null;
            _activeOverlays = null;
            _ownedPortalRoot = NodeId.None;
            _mountedScheduler = null;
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
        var token = ArcOverlayToken.FromGlobal(in global);
        ActiveStyleSheet = RegisterGeneratedStyleSheet(arena, in theme, in token, cache, patchHash);

        if (!PopoverNode.IsNone && arena.IsAlive(PopoverNode))
        {
            ApplyExtendedLayoutTree(arena, PopoverNode, in token);
            StyleResolver.ResolveTree(arena, PopoverNode);
        }
    }

    private void SyncOverlay()
    {
        if (IsOpen) OpenOverlayCore();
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
        var token = ArcOverlayToken.FromGlobal(in global);
        var scopeId = StyleKey.ScopeId;
        var w = float.IsFinite(PopupWidth) && PopupWidth > 0f ? PopupWidth : 260f;
        var h = float.IsFinite(PopupHeight) && PopupHeight > 0f ? PopupHeight : 120f;

        ActiveOverlay = _activeOverlays.OpenAnchored(
            kind: OverlayKind.Popover,
            anchorNode: TriggerNode,
            viewportRect: ResolveViewportRect(ViewportRect),
            popupWidth: w,
            popupHeight: h,
            placement: Placement,
            offset: 6f,
            viewportPadding: 8f,
            autoFlip: true,
            autoShift: true,
            dismissOnClickOutside: true,
            dismissOnEscape: true,
            restoreFocusOnClose: true,
            renderContent: (ref ComponentMountContext c, NodeId host, NodeId before, ref DisposableBag d) =>
            {
                var card = c.CreateElement(ElementTag.Div, "arc-popover-card");
                StyleResolver.SetNodeScope(arena, card, scopeId);
                arena.ToggleClass(card, ClsCard, true);
                c.AttachChild(host, card, before);
                PopoverNode = card;

                SemanticsTree.SetSemantics(
                    arena,
                    card,
                    role: AriaRole ?? SemanticsRole.Dialog,
                    name: AriaLabel ?? (!string.IsNullOrEmpty(Title) ? Title : "Popover"),
                    helpText: AriaHelpText ?? Content);

                void OnCardEnter(RoutedEvent _)
                {
                    if (Trigger != ArcPopoverTrigger.Hover) return;
                    _isPopupHovered = true;
                    CancelHoverTimer();
                }

                void OnCardLeave(RoutedEvent _)
                {
                    if (Trigger != ArcPopoverTrigger.Hover) return;
                    _isPopupHovered = false;
                    if (!_isTriggerHovered) ScheduleHover(false);
                }

                arena.AddEventListener(card, EventKind.PointerEnter, OnCardEnter);
                arena.AddEventListener(card, EventKind.PointerLeave, OnCardLeave);
                d.Add(new ActionDisposable(() =>
                {
                    _isPopupHovered = false;
                    if (arena.IsAlive(card))
                    {
                        arena.RemoveEventListener(card, EventKind.PointerEnter, OnCardEnter);
                        arena.RemoveEventListener(card, EventKind.PointerLeave, OnCardLeave);
                    }
                    PopoverNode = NodeId.None;
                }));

                if (!string.IsNullOrEmpty(Title))
                {
                    var titleNode = c.CreateText(card, Title, "arc-popover-title");
                    StyleResolver.SetNodeScope(arena, titleNode, scopeId);
                    arena.ToggleClass(titleNode, ClsTitle, true);

                    var divider = c.CreateElement(ElementTag.Div, "arc-popover-divider");
                    StyleResolver.SetNodeScope(arena, divider, scopeId);
                    arena.ToggleClass(divider, ClsDivider, true);
                    arena.AppendChild(card, divider);
                }

                var contentNode = c.CreateElement(ElementTag.Div, "arc-popover-content");
                StyleResolver.SetNodeScope(arena, contentNode, scopeId);
                arena.ToggleClass(contentNode, ClsContent, true);
                arena.AppendChild(card, contentNode);

                if (HasSlot("content"))
                {
                    var contentCtx = c.ForChildContainer();
                    MountSlot("content", ref contentCtx, contentNode, ref d);
                }
                else if (!string.IsNullOrEmpty(Content))
                {
                    var textNode = c.CreateText(contentNode, Content, "arc-popover-text");
                    StyleResolver.SetNodeScope(arena, textNode, scopeId);
                }

                ApplyExtendedLayoutTree(arena, card, in token);
                StyleResolver.ResolveTree(arena, card);
            },
            onClosed: (entry, reason) =>
            {
                if (ReferenceEquals(ActiveOverlay, entry))
                {
                    ActiveOverlay = null;
                    PopoverNode = NodeId.None;
                }
                _isPopupHovered = false;
                CancelHoverTimer();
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
        PopoverNode = NodeId.None;
    }

    private void HandleTriggerClick()
    {
        if (Trigger != ArcPopoverTrigger.Click) return;
        Toggle();
    }

    private void HandleTriggerEnter()
    {
        if (Trigger != ArcPopoverTrigger.Hover) return;
        _isTriggerHovered = true;
        ScheduleHover(true);
    }

    private void HandleTriggerLeave()
    {
        if (Trigger != ArcPopoverTrigger.Hover) return;
        _isTriggerHovered = false;
        if (!_isPopupHovered) ScheduleHover(false);
    }

    private void ScheduleHover(bool targetOpen)
    {
        CancelHoverTimer();
        var delayMs = Math.Max(0, HoverDelayMs);
        if (delayMs == 0)
        {
            SetOpen(targetOpen);
            return;
        }

        var delay = TimeSpan.FromMilliseconds(delayMs);
        _hasPendingTransition = true;
        _pendingTargetOpen = targetOpen;
        _pendingStartTimestamp = TimeProvider.GetTimestamp();
        _pendingDelay = delay;

        var scheduler = _mountedScheduler ?? ReactiveScheduler.Current;
        _hoverTimer = TimeProvider.CreateTimer(
            static state =>
            {
                var (self, nextOpen, sched) = ((ArcPopover, bool, ReactiveScheduler))state!;
                if (sched.CheckAccess())
                {
                    self.CompleteHover(nextOpen);
                }
                else
                {
                    sched.PostToFrame(() => self.CompleteHover(nextOpen));
                }
            },
            (this, targetOpen, scheduler),
            delay,
            Timeout.InfiniteTimeSpan);
    }

    private void CompleteHover(bool expectedTarget)
    {
        if (!_hasPendingTransition || _pendingTargetOpen != expectedTarget) return;
        CancelHoverTimer();
        if (!expectedTarget && (_isTriggerHovered || _isPopupHovered)) return;
        SetOpen(expectedTarget);
    }

    private void CancelHoverTimer()
    {
        _hasPendingTransition = false;
        _hoverTimer?.Dispose();
        _hoverTimer = null;
    }
}
