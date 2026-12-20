using WowUI.Controls;
using WowUI.Core;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.ArcDesign;

/// <summary>
/// Arc Design rich hover-triggered preview card (<c>ArcHoverCard.wowui</c> + <c>ArcHoverCard.wowui.cs</c>)
/// with independent open/close <see cref="TimeProvider"/> delays, pointer bridge hover continuity,
/// and customizable <c>slot="card"</c> content.
/// </summary>
public partial class ArcHoverCard
{
    private static readonly ushort ClsSurface = CssAtomRegistry.Intern("arc-hover-card-surface");
    private static readonly ushort ClsHead = CssAtomRegistry.Intern("arc-hover-card-head");
    private static readonly ushort ClsTitle = CssAtomRegistry.Intern("arc-hover-card-title");
    private static readonly ushort ClsSubtitle = CssAtomRegistry.Intern("arc-hover-card-subtitle");
    private static readonly ushort ClsDesc = CssAtomRegistry.Intern("arc-hover-card-desc");

    private readonly ArcScopedState<bool> _uncontrolledOpen = new(false);
    private NodeId _triggerNode = NodeId.None;
    private PortalOverlayManager? _overlayManager;
    private PortalOverlayManager? _activeOverlays;
    private NodeId _ownedPortalRoot = NodeId.None;
    private OverlayEntry? _openEntry;
    private ReactiveScheduler? _mountedScheduler;
    private ITimer? _delayTimer;
    private bool _hasPending;
    private bool _pendingTarget;
    private long _pendingStartTimestamp;
    private TimeSpan _pendingDelay;
    private bool _isTriggerHovered;
    private bool _isCardHovered;
    private bool _closingInternally;

    /// <summary>Controllable clock used for <see cref="OpenDelayMs"/> and <see cref="CloseDelayMs"/>.</summary>
    public TimeProvider TimeProvider { get; set; } = TimeProvider.System;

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

    /// <summary>Optional explicit viewport bounds used for anchor placement.</summary>
    public LayoutRect ViewportRect { get; set; }

    /// <summary>Hover card width in logical pixels (default <c>280</c>).</summary>
    public float CardWidth { get; set; } = 280f;

    /// <summary>Hover card height in logical pixels (default <c>132</c>).</summary>
    public float CardHeight { get; set; } = 132f;

    /// <summary>Optional custom card slot synchronized with <c>slot="card"</c>.</summary>
    public WowSlot? CardSlot
    {
        get => GetSlot("card");
        set => SetSlot("card", value);
    }

    /// <summary>Effective visibility state.</summary>
    public bool IsOpen => Open ?? _uncontrolledOpen.Value;

    /// <summary>Active portal entry while open, or <see langword="null"/>.</summary>
    public OverlayEntry? ActiveOverlay => _openEntry;

    /// <summary>Mounted hover-card surface node while open, or <see cref="NodeId.None"/>.</summary>
    public NodeId CardNode { get; private set; } = NodeId.None;

    /// <summary>Programmatically opens or closes the hover card.</summary>
    public void SetOpen(bool open)
    {
        CancelTimer();
        var prev = IsOpen;
        if (!Open.HasValue) _uncontrolledOpen.Value = open;
        SyncOverlay();
        if (prev != open) OnOpenChange?.Invoke(open);
    }

    /// <summary>Evaluates pending open/close delay timers against <see cref="TimeProvider"/>.</summary>
    public bool ProcessPendingTimers()
    {
        if (!_hasPending) return false;
        if (TimeProvider.GetElapsedTime(_pendingStartTimestamp) >= _pendingDelay)
        {
            var target = _pendingTarget;
            CancelTimer();
            if (!target && (_isTriggerHovered || _isCardHovered)) return false;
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
            _ownedPortalRoot = arena.CreateNode(ElementTag.Portal, "arc-hover-card-portal");
            arena.AppendChild(rootNode, _ownedPortalRoot);
            _activeOverlays = new PortalOverlayManager(arena, _ownedPortalRoot);
        }

        var scheduler = _mountedScheduler;
        disposables.Add(new ReactiveEffect(() =>
        {
            _ = IsOpen;
            if (arena.IsAlive(rootNode)) SyncOverlay();
        }, scheduler));

        disposables.Add(new ActionDisposable(() =>
        {
            CancelTimer();
            _isTriggerHovered = false;
            _isCardHovered = false;
            CloseOverlayCore();
            if (!_ownedPortalRoot.IsNone)
            {
                _activeOverlays?.Dispose();
            }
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

        if (!CardNode.IsNone && arena.IsAlive(CardNode))
        {
            ApplyExtendedLayoutTree(arena, CardNode, in token);
            StyleResolver.ResolveTree(arena, CardNode);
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
        var token = ArcOverlayToken.FromGlobal(in global);
        var scopeId = StyleKey.ScopeId;
        var w = float.IsFinite(CardWidth) && CardWidth > 0f ? CardWidth : 280f;
        var h = float.IsFinite(CardHeight) && CardHeight > 0f ? CardHeight : 132f;

        _openEntry = _activeOverlays.OpenAnchored(
            kind: OverlayKind.Popover,
            anchorNode: _triggerNode,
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
            restoreFocusOnClose: false,
            renderContent: (ref ComponentMountContext c, NodeId host, NodeId before, ref DisposableBag d) =>
            {
                var card = c.CreateElement(ElementTag.Div, "arc-hover-card-surface");
                StyleResolver.SetNodeScope(arena, card, scopeId);
                arena.ToggleClass(card, ClsSurface, true);
                c.AttachChild(host, card, before);
                CardNode = card;

                SemanticsTree.SetSemantics(
                    arena,
                    card,
                    role: AriaRole ?? SemanticsRole.Group,
                    name: AriaLabel ?? (!string.IsNullOrEmpty(Title) ? Title : "Preview card"),
                    helpText: AriaHelpText ?? Description);

                void OnCardEnter(RoutedEvent _)
                {
                    _isCardHovered = true;
                    CancelTimer();
                }

                void OnCardLeave(RoutedEvent _)
                {
                    _isCardHovered = false;
                    if (!_isTriggerHovered) Schedule(false);
                }

                arena.AddEventListener(card, EventKind.PointerEnter, OnCardEnter);
                arena.AddEventListener(card, EventKind.PointerLeave, OnCardLeave);
                d.Add(new ActionDisposable(() =>
                {
                    _isCardHovered = false;
                    if (arena.IsAlive(card))
                    {
                        arena.RemoveEventListener(card, EventKind.PointerEnter, OnCardEnter);
                        arena.RemoveEventListener(card, EventKind.PointerLeave, OnCardLeave);
                    }
                    CardNode = NodeId.None;
                }));

                if (HasSlot("card"))
                {
                    var cardCtx = c.ForChildContainer();
                    MountSlot("card", ref cardCtx, card, ref d);
                }
                else
                {
                    if (!string.IsNullOrEmpty(Title) || !string.IsNullOrEmpty(Subtitle))
                    {
                        var head = c.CreateElement(ElementTag.Div, "arc-hover-card-head");
                        StyleResolver.SetNodeScope(arena, head, scopeId);
                        arena.ToggleClass(head, ClsHead, true);
                        arena.AppendChild(card, head);

                        if (!string.IsNullOrEmpty(Title))
                        {
                            var titleNode = c.CreateText(head, Title, "arc-hover-card-title");
                            StyleResolver.SetNodeScope(arena, titleNode, scopeId);
                            arena.ToggleClass(titleNode, ClsTitle, true);
                        }

                        if (!string.IsNullOrEmpty(Subtitle))
                        {
                            var subNode = c.CreateText(head, Subtitle, "arc-hover-card-subtitle");
                            StyleResolver.SetNodeScope(arena, subNode, scopeId);
                            arena.ToggleClass(subNode, ClsSubtitle, true);
                        }
                    }

                    if (!string.IsNullOrEmpty(Description))
                    {
                        var descNode = c.CreateText(card, Description, "arc-hover-card-desc");
                        StyleResolver.SetNodeScope(arena, descNode, scopeId);
                        arena.ToggleClass(descNode, ClsDesc, true);
                    }
                }

                ApplyExtendedLayoutTree(arena, card, in token);
                StyleResolver.ResolveTree(arena, card);
            },
            onClosed: (entry, reason) =>
            {
                if (ReferenceEquals(_openEntry, entry))
                {
                    _openEntry = null;
                    CardNode = NodeId.None;
                }
                _isCardHovered = false;
                CancelTimer();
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
        CardNode = NodeId.None;
    }

    private void HandleTriggerEnter()
    {
        _isTriggerHovered = true;
        Schedule(true);
    }

    private void HandleTriggerLeave()
    {
        _isTriggerHovered = false;
        if (!_isCardHovered) Schedule(false);
    }

    private void Schedule(bool targetOpen)
    {
        CancelTimer();
        var delayMs = targetOpen ? Math.Max(0, OpenDelayMs) : Math.Max(0, CloseDelayMs);
        if (delayMs == 0)
        {
            SetOpen(targetOpen);
            return;
        }

        var delay = TimeSpan.FromMilliseconds(delayMs);
        _hasPending = true;
        _pendingTarget = targetOpen;
        _pendingStartTimestamp = TimeProvider.GetTimestamp();
        _pendingDelay = delay;

        var scheduler = _mountedScheduler ?? ReactiveScheduler.Current;
        _delayTimer = TimeProvider.CreateTimer(
            static state =>
            {
                var (self, next, sched) = ((ArcHoverCard, bool, ReactiveScheduler))state!;
                if (sched.CheckAccess()) self.CompletePending(next);
                else sched.PostToFrame(() => self.CompletePending(next));
            },
            (this, targetOpen, scheduler),
            delay,
            Timeout.InfiniteTimeSpan);
    }

    private void CompletePending(bool expectedTarget)
    {
        if (!_hasPending || _pendingTarget != expectedTarget) return;
        CancelTimer();
        if (!expectedTarget && (_isTriggerHovered || _isCardHovered)) return;
        SetOpen(expectedTarget);
    }

    private void CancelTimer()
    {
        _hasPending = false;
        _delayTimer?.Dispose();
        _delayTimer = null;
    }
}
