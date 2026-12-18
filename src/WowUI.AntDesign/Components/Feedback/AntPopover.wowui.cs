using WowUI.Controls;
using WowUI.Core;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.AntDesign;

/// <summary>Interaction mode that opens and closes <see cref="AntPopover"/>.</summary>
public enum AntPopoverTrigger : byte
{
    /// <summary>Toggles on pointer click; dismisses on click-outside or Escape.</summary>
    Click = 0,
    /// <summary>Opens on pointer enter and closes on pointer leave (with controllable delay).</summary>
    Hover = 1
}

/// <summary>
/// Ant Design v5 CSS-in-C# style generator for <see cref="AntPopover"/>.
/// </summary>
public static class PopoverStyles
{
    /// <summary>Registered component style scope key for <see cref="AntPopover"/>.</summary>
    public static readonly ComponentStyleKey StyleKey = ComponentStyleKey.Register("AntPopover");

    public static readonly ushort ClassTrigger = CssAtomRegistry.Intern("ant-popover-trigger");
    public static readonly ushort ClassInner = CssAtomRegistry.Intern("ant-popover-inner");
    public static readonly ushort ClassTitle = CssAtomRegistry.Intern("ant-popover-title");
    public static readonly ushort ClassDivider = CssAtomRegistry.Intern("ant-popover-divider");
    public static readonly ushort ClassContent = CssAtomRegistry.Intern("ant-popover-inner-content");

    /// <summary>Generates a scoped Ant Design v5 stylesheet for <see cref="AntPopover"/>.</summary>
    public static ResolvedStyleSheet Generate(in PopoverToken token)
    {
        var t = token;
        var css = new StyleSheetBuilder(StyleKey.ScopeId);

        css.Rule(ClassTrigger)
            .FlexRow()
            .AlignCenter();

        css.Rule(ClassInner)
            .FlexColumn()
            .Background(t.Bg)
            .Color(t.TextColor)
            .Padding(t.InnerPadding)
            .BorderRadius(t.BorderRadiusLG)
            .BoxShadow(t.Shadow)
            .Border(t.Alias.LineWidth, t.Alias.ColorBorderSecondary)
            .FontSize(t.Alias.FontSize)
            .LineHeight(t.Alias.LineHeight);

        css.Rule(ClassTitle)
            .Color(t.TitleColor)
            .FontSize(t.Alias.FontSize)
            .FontWeight(t.Alias.FontWeightStrong)
            .Margin(new CssEdgeInsets(CssLength.Zero, CssLength.Zero, CssLength.Px(t.Alias.MarginXS), CssLength.Zero));

        css.Rule(ClassDivider)
            .Height(t.Alias.LineWidth)
            .Background(t.Alias.ColorSplit)
            .Margin(new CssEdgeInsets(CssLength.Zero, CssLength.Zero, CssLength.Px(t.Alias.MarginXS), CssLength.Zero));

        css.Rule(ClassContent)
            .FlexColumn()
            .Color(t.TextColor)
            .FontSize(t.Alias.FontSize)
            .LineHeight(t.Alias.LineHeight);

        return css.Build();
    }
}

/// <summary>
/// Ant Design v5 Popover supporting <see cref="AntPopoverTrigger.Click"/> and <see cref="AntPopoverTrigger.Hover"/> triggers,
/// <see cref="TitleSlot"/> and <see cref="ContentSlot"/> slots, 12-placement <see cref="OverlayPositioner"/> positioning
/// via <see cref="PortalOverlayManager"/>, and click-outside / Escape dismissal.
/// </summary>
public sealed partial class AntPopover : IAntdThemedComponent
{
    private AntPopoverTrigger _trigger = AntPopoverTrigger.Click;
    private string? _title;
    private string? _contentText;
    private OverlayPlacement _placement = OverlayPlacement.Top;
    private LayoutRect _viewportRect = new(0f, 0f, 960f, 540f);
    private float _popupWidth = 240f;
    private float _popupHeight = 110f;
    private TimeSpan _hoverEnterDelay = TimeSpan.FromMilliseconds(100);
    private TimeSpan _hoverLeaveDelay = TimeSpan.FromMilliseconds(100);
    private bool _open;

    private Signal<string?>? _titleSignal;
    private Signal<string?>? _contentTextSignal;
    private Signal<bool>? _openSignal;

    private NodeArena? _mountedArena;
    private ReactiveScheduler? _mountedScheduler;
    private OverlayEntry? _activeOverlay;
    private ITimer? _pendingTimer;
    private bool _hasPendingTransition;
    private bool _pendingTargetOpen;
    private long _pendingStartTimestamp;
    private TimeSpan _pendingDelay;
    private bool _closingInternally;
    private bool _isTriggerHovered;
    private bool _isPopupHovered;

    /// <summary>Most recently applied scoped stylesheet.</summary>
    public ResolvedStyleSheet? ActiveStyleSheet { get; private set; }

    /// <summary>Overlay manager hosting the floating popover card.</summary>
    public PortalOverlayManager? OverlayManager { get; set; }

    /// <summary>Controllable clock used for hover trigger delays.</summary>
    public TimeProvider TimeProvider { get; set; } = TimeProvider.System;

    /// <summary>Currently open <see cref="OverlayEntry"/>, or <see langword="null"/> when closed.</summary>
    public OverlayEntry? ActiveOverlay => _activeOverlay;

    /// <summary>Most recent <see cref="OverlayPlacementResult"/> computed by <see cref="OverlayPositioner"/>.</summary>
    public OverlayPlacementResult? LastPlacementResult => _activeOverlay?.PlacementResult;

    /// <summary>Mounted popover card root node while open, or <see cref="NodeId.None"/>.</summary>
    public NodeId PopoverCardNode { get; private set; } = NodeId.None;

    /// <summary>Mounted popover title node while open, or <see cref="NodeId.None"/>.</summary>
    public NodeId TitleNode { get; private set; } = NodeId.None;

    /// <summary>Mounted popover content container node while open, or <see cref="NodeId.None"/>.</summary>
    public NodeId ContentNode { get; private set; } = NodeId.None;

    /// <summary>Interaction mode (<see cref="AntPopoverTrigger.Click"/> or <see cref="AntPopoverTrigger.Hover"/>).</summary>
    public AntPopoverTrigger Trigger
    {
        get => _trigger;
        set => _trigger = value;
    }

    /// <summary>Plain text popover title (used when <see cref="TitleSlot"/> is not set).</summary>
    public string? Title
    {
        get => _titleSignal is not null ? _titleSignal.Value : _title;
        set
        {
            _title = value;
            if (_titleSignal is not null)
            {
                _titleSignal.Value = value;
            }
        }
    }

    /// <summary>Plain text popover body (used when <see cref="ContentSlot"/> is not set).</summary>
    public string? ContentText
    {
        get => _contentTextSignal is not null ? _contentTextSignal.Value : _contentText;
        set
        {
            _contentText = value;
            if (_contentTextSignal is not null)
            {
                _contentTextSignal.Value = value;
            }
        }
    }

    /// <summary>Optional custom title slot (synchronized with named slot <c>"title"</c>).</summary>
    public WowSlot? TitleSlot
    {
        get => GetSlot("title");
        set => SetSlot("title", value);
    }

    /// <summary>Optional custom body content slot (synchronized with named slot <c>"content"</c>).</summary>
    public WowSlot? ContentSlot
    {
        get => GetSlot("content");
        set => SetSlot("content", value);
    }

    /// <summary>Preferred anchor placement (all 12 AntD placements with auto-flip and auto-shift).</summary>
    public OverlayPlacement Placement
    {
        get => _placement;
        set
        {
            _placement = value;
            RepositionIfOpen();
        }
    }

    /// <summary>Viewport rectangle used by <see cref="OverlayPositioner"/>.</summary>
    public LayoutRect ViewportRect
    {
        get => _viewportRect;
        set
        {
            _viewportRect = value;
            RepositionIfOpen();
        }
    }

    /// <summary>Popover card width in logical pixels (default <c>240</c>).</summary>
    public float PopupWidth
    {
        get => _popupWidth;
        set => _popupWidth = float.IsFinite(value) && value > 0f ? value : 240f;
    }

    /// <summary>Popover card height in logical pixels (default <c>110</c>).</summary>
    public float PopupHeight
    {
        get => _popupHeight;
        set => _popupHeight = float.IsFinite(value) && value > 0f ? value : 110f;
    }

    /// <summary>Delay before opening in <see cref="AntPopoverTrigger.Hover"/> mode (default 100 ms).</summary>
    public TimeSpan MouseEnterDelay
    {
        get => _hoverEnterDelay;
        set => _hoverEnterDelay = value < TimeSpan.Zero ? TimeSpan.Zero : value;
    }

    /// <summary>Delay before closing in <see cref="AntPopoverTrigger.Hover"/> mode (default 100 ms).</summary>
    public TimeSpan MouseLeaveDelay
    {
        get => _hoverLeaveDelay;
        set => _hoverLeaveDelay = value < TimeSpan.Zero ? TimeSpan.Zero : value;
    }

    /// <summary>Whether the popover card is currently open.</summary>
    public bool Open
    {
        get => _openSignal is not null ? _openSignal.Value : _open;
        set => SetOpenCore(value, notify: false);
    }

    /// <summary>Callback raised whenever open state changes due to interaction or dismissal.</summary>
    public Action<bool>? OnOpenChange { get; set; }

    /// <summary>Evaluates pending hover open/close delays against <see cref="TimeProvider"/>.</summary>
    public bool ProcessPendingTimers()
    {
        if (!_hasPendingTransition)
        {
            return false;
        }

        if (TimeProvider.GetElapsedTime(_pendingStartTimestamp) >= _pendingDelay)
        {
            var target = _pendingTargetOpen;
            CancelPendingTimer();
            SetOpenCore(target, notify: true);
            return true;
        }

        return false;
    }

    /// <summary>Recomputes anchor placement if the popover is currently open.</summary>
    public void RepositionIfOpen()
    {
        if (OverlayManager is { } manager && _activeOverlay is { IsOpen: true } overlay && !RootNode.IsNone)
        {
            manager.RepositionToAnchor(overlay, _viewportRect, placement: _placement, popupWidth: _popupWidth, popupHeight: _popupHeight, offset: 8f, viewportPadding: 8f, autoFlip: true, autoShift: true);
        }
    }

    /// <inheritdoc />
    public void ApplyTheme(NodeArena arena, in ResolvedTheme theme, StyleSheetCache cache)
        => ApplyTheme(arena, in theme, cache, default);

    /// <inheritdoc />
    public void ApplyTheme(NodeArena arena, ConfigProvider config)
    {
        ArgumentNullException.ThrowIfNull(config);
        var theme = config.Theme.Value;
        ApplyTheme(arena, in theme, config.StyleCache, default);
    }

    /// <summary>Resolves and applies the <see cref="PopoverToken"/> stylesheet to this popover and any active portal.</summary>
    public void ApplyTheme(
        NodeArena arena,
        in ResolvedTheme theme,
        StyleSheetCache cache,
        in PopoverTokenPatch patch)
    {
        ArgumentNullException.ThrowIfNull(arena);
        ArgumentNullException.ThrowIfNull(cache);

        var token = PopoverToken.FromAlias(theme.Alias, in patch);
        var handle = cache.GetOrCreate(in theme, StyleKey, in token, patch.GetHash(), PopoverStyles.Generate);
        if (cache.TryGetSheet(handle, out var sheet) && sheet is not null)
        {
            ActiveStyleSheet = sheet;
            StyleResolver.RegisterScopedStyleSheet(arena, sheet);
            if (!RootNode.IsNone && arena.IsAlive(RootNode))
            {
                StyleResolver.ResolveTree(arena, RootNode);
            }
            if (_activeOverlay is { IsOpen: true } overlay && arena.IsAlive(overlay.ContentNode))
            {
                StyleResolver.ResolveTree(arena, overlay.ContentNode);
            }
        }
    }

    partial void OnBuilt(ref ComponentMountContext ctx, NodeId rootNode, ref DisposableBag disposables)
    {
        var trigger = rootNode;
        var arena = ctx.Arena;
        var scheduler = ReactiveScheduler.Current;
        var scopeId = StyleKey.ScopeId;

        _mountedArena = arena;
        _mountedScheduler = scheduler;
        _titleSignal = new Signal<string?>(_title, scheduler);
        _contentTextSignal = new Signal<string?>(_contentText, scheduler);
        _openSignal = new Signal<bool>(_open, scheduler);

        if (HasSlot())
        {
            var anchor = new AnchorSlot(arena, trigger);
            anchor.Mount((ref ComponentMountContext sctx, NodeId sparent, NodeId sbefore, ref DisposableBag sdisp) =>
            {
                MountSlot(ref sctx, sparent, ref sdisp, sbefore);
            });
            disposables.Add(anchor);
        }

        arena.AddEventListener(trigger, EventKind.Click, _ =>
        {
            if (_trigger == AntPopoverTrigger.Click)
            {
                SetOpenCore(!(_openSignal?.Peek() ?? _open), notify: true);
            }
        });

        arena.AddEventListener(trigger, EventKind.PointerEnter, _ =>
        {
            if (_trigger == AntPopoverTrigger.Hover)
            {
                _isTriggerHovered = true;
                ScheduleHoverTransition(true);
            }
        });

        arena.AddEventListener(trigger, EventKind.PointerLeave, _ =>
        {
            if (_trigger == AntPopoverTrigger.Hover)
            {
                _isTriggerHovered = false;
                if (!_isPopupHovered)
                {
                    ScheduleHoverTransition(false);
                }
            }
        });

        disposables.Add(new ReactiveEffect(() =>
        {
            var shouldOpen = _openSignal.Value;
            if (shouldOpen)
            {
                EnsurePortalOpen();
            }
            else
            {
                ClosePortalProgrammatically();
            }
        }, scheduler));

        disposables.Add(new ActionDisposable(() =>
        {
            CancelPendingTimer();
            ClosePortalProgrammatically();
        }));
    }

    /// <inheritdoc />
    protected override void OnUnmounting()
    {
        CancelPendingTimer();
        ClosePortalProgrammatically();
        _mountedArena = null;
        _mountedScheduler = null;
        _titleSignal = null;
        _contentTextSignal = null;
        _openSignal = null;
    }

    private void ScheduleHoverTransition(bool targetOpen)
    {
        CancelPendingTimer();
        var delay = targetOpen ? _hoverEnterDelay : _hoverLeaveDelay;
        if (delay <= TimeSpan.Zero)
        {
            SetOpenCore(targetOpen, notify: true);
            return;
        }

        _hasPendingTransition = true;
        _pendingTargetOpen = targetOpen;
        _pendingStartTimestamp = TimeProvider.GetTimestamp();
        _pendingDelay = delay;

        var scheduler = _mountedScheduler ?? ReactiveScheduler.Current;
        _pendingTimer = TimeProvider.CreateTimer(
            static state =>
            {
                var (popover, nextOpen, targetScheduler) = ((AntPopover, bool, ReactiveScheduler))state!;
                if (targetScheduler.CheckAccess())
                {
                    popover.CompletePendingTransition(nextOpen);
                }
                else
                {
                    targetScheduler.PostToFrame(() => popover.CompletePendingTransition(nextOpen));
                }
            },
            (this, targetOpen, scheduler),
            delay,
            Timeout.InfiniteTimeSpan);
    }

    private void CompletePendingTransition(bool expectedTarget)
    {
        if (!_hasPendingTransition || _pendingTargetOpen != expectedTarget)
        {
            return;
        }
        CancelPendingTimer();
        SetOpenCore(expectedTarget, notify: true);
    }

    private void CancelPendingTimer()
    {
        _hasPendingTransition = false;
        _pendingTimer?.Dispose();
        _pendingTimer = null;
    }

    private void SetOpenCore(bool nextOpen, bool notify)
    {
        var prev = _openSignal?.Peek() ?? _open;
        _open = nextOpen;
        if (_openSignal is not null)
        {
            _openSignal.Value = nextOpen;
        }
        if (notify && prev != nextOpen)
        {
            OnOpenChange?.Invoke(nextOpen);
        }
    }

    private void EnsurePortalOpen()
    {
        if (_activeOverlay is { IsOpen: true })
        {
            return;
        }

        if (OverlayManager is not { } manager || RootNode.IsNone)
        {
            return;
        }

        var arena = _mountedArena ?? manager.Arena;
        var scheduler = _mountedScheduler ?? ReactiveScheduler.Current;
        var scopeId = StyleKey.ScopeId;

        _activeOverlay = manager.OpenAnchored(
            kind: OverlayKind.Popover,
            anchorNode: RootNode,
            viewportRect: _viewportRect,
            popupWidth: _popupWidth,
            popupHeight: _popupHeight,
            placement: _placement,
            offset: 8f,
            viewportPadding: 8f,
            autoFlip: true,
            autoShift: true,
            dismissOnClickOutside: true,
            dismissOnEscape: true,
            restoreFocusOnClose: true,
            renderContent: (ref ComponentMountContext pctx, NodeId portalRoot, NodeId insertBefore, ref DisposableBag pdisp) =>
            {
                var card = pctx.CreateElement(ElementTag.Div, "AntPopoverInner");
                StyleResolver.SetNodeScope(arena, card, scopeId);
                arena.ToggleClass(card, PopoverStyles.ClassInner, true);
                pctx.AttachChild(portalRoot, card, insertBefore);
                PopoverCardNode = card;
                SemanticsTree.SetSemantics(
                    arena,
                    card,
                    role: SemanticsRole.Dialog,
                    name: !string.IsNullOrEmpty(Title) ? Title : "Popover");

                void OnCardEnter(RoutedEvent _)
                {
                    if (_trigger != AntPopoverTrigger.Hover) return;
                    _isPopupHovered = true;
                    CancelPendingTimer();
                }
                void OnCardLeave(RoutedEvent _)
                {
                    if (_trigger != AntPopoverTrigger.Hover) return;
                    _isPopupHovered = false;
                    if (!_isTriggerHovered)
                    {
                        ScheduleHoverTransition(false);
                    }
                }
                arena.AddEventListener(card, EventKind.PointerEnter, OnCardEnter);
                arena.AddEventListener(card, EventKind.PointerLeave, OnCardLeave);
                pdisp.Add(new ActionDisposable(() =>
                {
                    _isPopupHovered = false;
                    if (arena.IsAlive(card))
                    {
                        arena.RemoveEventListener(card, EventKind.PointerEnter, OnCardEnter);
                        arena.RemoveEventListener(card, EventKind.PointerLeave, OnCardLeave);
                    }
                }));

                var hasTitle = HasSlot("title") || !string.IsNullOrEmpty(_titleSignal!.Peek());
                if (hasTitle)
                {
                    if (HasSlot("title"))
                    {
                        var titleWrap = pctx.CreateElement(ElementTag.Div, "AntPopoverTitle");
                        StyleResolver.SetNodeScope(arena, titleWrap, scopeId);
                        arena.ToggleClass(titleWrap, PopoverStyles.ClassTitle, true);
                        pctx.AttachChild(card, titleWrap);
                        TitleNode = titleWrap;

                        var tAnchor = new AnchorSlot(arena, titleWrap);
                        tAnchor.Mount((ref ComponentMountContext sctx, NodeId sparent, NodeId sbefore, ref DisposableBag sdisp) =>
                        {
                            MountSlot("title", ref sctx, sparent, ref sdisp, sbefore);
                        });
                        pdisp.Add(tAnchor);
                    }
                    else
                    {
                        var titleNode = pctx.CreateElement(ElementTag.Text, "AntPopoverTitle");
                        StyleResolver.SetNodeScope(arena, titleNode, scopeId);
                        arena.ToggleClass(titleNode, PopoverStyles.ClassTitle, true);
                        pctx.AttachChild(card, titleNode);
                        TitleNode = titleNode;

                        pdisp.Add(new ReactiveEffect(() =>
                        {
                            if (arena.IsAlive(titleNode))
                            {
                                arena.SetText(titleNode, _titleSignal!.Value ?? string.Empty);
                            }
                        }, scheduler));
                    }

                    var divider = pctx.CreateElement(ElementTag.Div, "AntPopoverDivider");
                    StyleResolver.SetNodeScope(arena, divider, scopeId);
                    arena.ToggleClass(divider, PopoverStyles.ClassDivider, true);
                    pctx.AttachChild(card, divider);
                }

                var content = pctx.CreateElement(ElementTag.Div, "AntPopoverContent");
                StyleResolver.SetNodeScope(arena, content, scopeId);
                arena.ToggleClass(content, PopoverStyles.ClassContent, true);
                pctx.AttachChild(card, content);
                ContentNode = content;

                if (HasSlot("content"))
                {
                    var cAnchor = new AnchorSlot(arena, content);
                    cAnchor.Mount((ref ComponentMountContext sctx, NodeId sparent, NodeId sbefore, ref DisposableBag sdisp) =>
                    {
                        MountSlot("content", ref sctx, sparent, ref sdisp, sbefore);
                    });
                    pdisp.Add(cAnchor);
                }
                else
                {
                    var bodyText = pctx.CreateElement(ElementTag.Text, "AntPopoverContentText");
                    StyleResolver.SetNodeScope(arena, bodyText, scopeId);
                    pctx.AttachChild(content, bodyText);

                    pdisp.Add(new ReactiveEffect(() =>
                    {
                        if (arena.IsAlive(bodyText))
                        {
                            arena.SetText(bodyText, _contentTextSignal!.Value ?? string.Empty);
                        }
                    }, scheduler));
                }

                pdisp.Add(new ActionDisposable(ClearCardHandles));
            },
            onClosed: (entry, reason) =>
            {
                if (ReferenceEquals(_activeOverlay, entry))
                {
                    _activeOverlay = null;
                    ClearCardHandles();
                }
                if (!_closingInternally && reason != OverlayDismissReason.Programmatic && reason != OverlayDismissReason.OverlayLayerDisposed)
                {
                    SetOpenCore(false, notify: true);
                }
            });

        if (_activeOverlay is { IsOpen: true } opened && arena.IsAlive(opened.ContentNode))
        {
            StyleResolver.ResolveTree(arena, opened.ContentNode);
        }
    }

    private void ClosePortalProgrammatically()
    {
        if (_activeOverlay is { IsOpen: true } overlay)
        {
            _closingInternally = true;
            try
            {
                overlay.Close(OverlayDismissReason.Programmatic);
            }
            finally
            {
                _closingInternally = false;
            }
        }
        _activeOverlay = null;
        ClearCardHandles();
    }

    private void ClearCardHandles()
    {
        PopoverCardNode = NodeId.None;
        TitleNode = NodeId.None;
        ContentNode = NodeId.None;
    }
}
