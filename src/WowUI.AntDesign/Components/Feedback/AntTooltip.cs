using WowUI.Controls;
using WowUI.Core;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.AntDesign;

/// <summary>
/// Ant Design v5 CSS-in-C# style generator for <see cref="AntTooltip"/>.
/// </summary>
public static class TooltipStyles
{
    /// <summary>Registered component style scope key for <see cref="AntTooltip"/>.</summary>
    public static readonly ComponentStyleKey StyleKey = ComponentStyleKey.Register("AntTooltip");

    public static readonly ushort ClassTrigger = CssAtomRegistry.Intern("ant-tooltip-trigger");
    public static readonly ushort ClassInner = CssAtomRegistry.Intern("ant-tooltip-inner");
    public static readonly ushort ClassText = CssAtomRegistry.Intern("ant-tooltip-text");

    /// <summary>Generates a scoped Ant Design v5 stylesheet for <see cref="AntTooltip"/>.</summary>
    public static ResolvedStyleSheet Generate(in TooltipToken token)
    {
        var t = token;
        var css = new StyleSheetBuilder(StyleKey.ScopeId);

        css.Rule(ClassTrigger)
            .FlexRow()
            .AlignCenter();

        css.Rule(ClassInner)
            .FlexRow()
            .AlignCenter()
            .Background(t.Bg)
            .Color(t.TextColor)
            .Padding(t.PaddingVertical, t.PaddingHorizontal)
            .BorderRadius(t.BorderRadius)
            .BoxShadow(t.Shadow)
            .FontSize(t.Alias.FontSize)
            .LineHeight(t.Alias.LineHeight);

        css.Rule(ClassText)
            .Color(t.TextColor)
            .FontSize(t.Alias.FontSize)
            .LineHeight(t.Alias.LineHeight);

        return css.Build();
    }
}

/// <summary>
/// Ant Design v5 floating Tooltip wrapping a target child (<see cref="WowComponent.DefaultSlot"/>),
/// opening on <see cref="EventKind.PointerEnter"/> or <see cref="EventKind.Focus"/> via <see cref="OverlayPositioner"/>
/// (12 placements + auto-flip) and <see cref="PortalOverlayManager"/> with controllable <see cref="TimeProvider"/> delays.
/// </summary>
public sealed class AntTooltip : WowComponent, IAntdThemedComponent
{
    private string? _title;
    private OverlayPlacement _placement = OverlayPlacement.Top;
    private TimeSpan _mouseEnterDelay = TimeSpan.FromMilliseconds(100);
    private TimeSpan _mouseLeaveDelay = TimeSpan.FromMilliseconds(100);
    private LayoutRect _viewportRect = new(0f, 0f, 960f, 540f);
    private float _popupWidth;
    private float _popupHeight;
    private float _offset = 8f;
    private float _maxWidth = 250f;
    private ColorRgba? _color;
    private bool _open;

    private Signal<string?>? _titleSignal;
    private Signal<bool>? _openSignal;
    private Signal<ColorRgba?>? _colorSignal;

    private NodeArena? _mountedArena;
    private ReactiveScheduler? _mountedScheduler;
    private OverlayEntry? _activeOverlay;
    private ITimer? _pendingTimer;
    private bool _hasPendingTransition;
    private bool _pendingTargetOpen;
    private long _pendingStartTimestamp;
    private TimeSpan _pendingDelay;
    private bool _closingInternally;

    /// <summary>Component style scope key (<see cref="TooltipStyles.StyleKey"/>).</summary>
    public ComponentStyleKey StyleKey => TooltipStyles.StyleKey;

    /// <summary>Most recently applied scoped stylesheet.</summary>
    public ResolvedStyleSheet? ActiveStyleSheet { get; private set; }

    /// <summary>Overlay manager hosting the floating tooltip portal.</summary>
    public PortalOverlayManager? OverlayManager { get; set; }

    /// <summary>Controllable clock used for <see cref="MouseEnterDelay"/> and <see cref="MouseLeaveDelay"/>.</summary>
    public TimeProvider TimeProvider { get; set; } = TimeProvider.System;

    /// <summary>Currently open <see cref="OverlayEntry"/>, or <see langword="null"/> when hidden.</summary>
    public OverlayEntry? ActiveOverlay => _activeOverlay;

    /// <summary>Most recent <see cref="OverlayPlacementResult"/> computed by <see cref="OverlayPositioner"/>.</summary>
    public OverlayPlacementResult? LastPlacementResult => _activeOverlay?.PlacementResult;

    /// <summary>Inner tooltip bubble node inside the portal while open, or <see cref="NodeId.None"/>.</summary>
    public NodeId TooltipNode { get; private set; } = NodeId.None;

    /// <summary>Tooltip text displayed inside the floating bubble.</summary>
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

    /// <summary>Preferred anchor placement (all 12 AntD placements with automatic flip/shift).</summary>
    public OverlayPlacement Placement
    {
        get => _placement;
        set
        {
            _placement = value;
            RepositionIfOpen();
        }
    }

    /// <summary>Delay before showing the tooltip on pointer enter or focus (default 100 ms).</summary>
    public TimeSpan MouseEnterDelay
    {
        get => _mouseEnterDelay;
        set => _mouseEnterDelay = value < TimeSpan.Zero ? TimeSpan.Zero : value;
    }

    /// <summary>Delay before hiding the tooltip on pointer leave or blur (default 100 ms).</summary>
    public TimeSpan MouseLeaveDelay
    {
        get => _mouseLeaveDelay;
        set => _mouseLeaveDelay = value < TimeSpan.Zero ? TimeSpan.Zero : value;
    }

    /// <summary>Viewport rectangle used by <see cref="OverlayPositioner"/> for auto-flip and auto-shift.</summary>
    public LayoutRect ViewportRect
    {
        get => _viewportRect;
        set
        {
            _viewportRect = value;
            RepositionIfOpen();
        }
    }

    /// <summary>Optional explicit tooltip width in logical pixels (0 = estimated from text length).</summary>
    public float PopupWidth
    {
        get => _popupWidth;
        set => _popupWidth = float.IsFinite(value) && value >= 0f ? value : 0f;
    }

    /// <summary>Optional explicit tooltip height in logical pixels (0 = default 34px).</summary>
    public float PopupHeight
    {
        get => _popupHeight;
        set => _popupHeight = float.IsFinite(value) && value >= 0f ? value : 0f;
    }

    /// <summary>Optional custom background color overriding <see cref="TooltipToken.Bg"/>.</summary>
    public ColorRgba? Color
    {
        get => _colorSignal is not null ? _colorSignal.Value : _color;
        set
        {
            _color = value;
            if (_colorSignal is not null)
            {
                _colorSignal.Value = value;
            }
        }
    }

    /// <summary>Whether the tooltip is currently open.</summary>
    public bool Open
    {
        get => _openSignal is not null ? _openSignal.Value : _open;
        set => SetOpenCore(value, notify: false);
    }

    /// <summary>Callback invoked when the open state transitions due to user interaction or delay expiry.</summary>
    public Action<bool>? OnOpenChange { get; set; }

    /// <summary>
    /// Evaluates any pending open/close delay against <see cref="TimeProvider"/> (useful with timestamp-only test clocks).
    /// </summary>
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

    /// <summary>Recomputes anchor placement if the tooltip is currently open.</summary>
    public void RepositionIfOpen()
    {
        if (OverlayManager is { } manager && _activeOverlay is { IsOpen: true } overlay && !RootNode.IsNone)
        {
            ComputeEffectiveSize(out var w, out var h);
            manager.RepositionToAnchor(overlay, _viewportRect, placement: _placement, popupWidth: w, popupHeight: h, offset: _offset, viewportPadding: 8f, autoFlip: true, autoShift: true);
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

    /// <summary>Resolves and applies the <see cref="TooltipToken"/> stylesheet to this tooltip and any open portal.</summary>
    public void ApplyTheme(
        NodeArena arena,
        in ResolvedTheme theme,
        StyleSheetCache cache,
        in TooltipTokenPatch patch)
    {
        ArgumentNullException.ThrowIfNull(arena);
        ArgumentNullException.ThrowIfNull(cache);

        var token = TooltipToken.FromAlias(theme.Alias, in patch);
        _offset = token.ArrowOffset;
        _maxWidth = token.MaxWidth;

        var handle = cache.GetOrCreate(in theme, StyleKey, in token, patch.GetHash(), TooltipStyles.Generate);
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

    /// <inheritdoc />
    protected override NodeId Build(ref ComponentMountContext ctx, ref DisposableBag disposables)
    {
        var arena = ctx.Arena;
        var scheduler = ReactiveScheduler.Current;
        var scopeId = StyleKey.ScopeId;

        _mountedArena = arena;
        _mountedScheduler = scheduler;
        _titleSignal = new Signal<string?>(_title, scheduler);
        _openSignal = new Signal<bool>(_open, scheduler);
        _colorSignal = new Signal<ColorRgba?>(_color, scheduler);

        var trigger = ctx.CreateElement(ElementTag.Span, "AntTooltipTrigger");
        StyleResolver.SetNodeScope(arena, trigger, scopeId);
        arena.ToggleClass(trigger, TooltipStyles.ClassTrigger, true);

        if (HasSlot())
        {
            var anchor = new AnchorSlot(arena, trigger);
            anchor.Mount((ref ComponentMountContext sctx, NodeId sparent, NodeId sbefore, ref DisposableBag sdisp) =>
            {
                MountSlot(ref sctx, sparent, ref sdisp, sbefore);
            });
            disposables.Add(anchor);
        }

        // Listen on both capture and target so hovering/focusing nested children activates the tooltip.
        arena.AddEventListener(trigger, EventKind.PointerEnter, _ => ScheduleOpenTransition(true));
        arena.AddEventListener(trigger, EventKind.PointerLeave, _ => ScheduleOpenTransition(false));
        arena.AddEventListener(trigger, EventKind.Focus, _ => ScheduleOpenTransition(true), useCapture: true);
        arena.AddEventListener(trigger, EventKind.Focus, _ => ScheduleOpenTransition(true), useCapture: false);
        arena.AddEventListener(trigger, EventKind.Blur, _ => ScheduleOpenTransition(false), useCapture: true);
        arena.AddEventListener(trigger, EventKind.Blur, _ => ScheduleOpenTransition(false), useCapture: false);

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

        return trigger;
    }

    /// <inheritdoc />
    protected override void OnUnmounting()
    {
        CancelPendingTimer();
        ClosePortalProgrammatically();
        _mountedArena = null;
        _mountedScheduler = null;
        _titleSignal = null;
        _openSignal = null;
        _colorSignal = null;
    }

    private void ScheduleOpenTransition(bool targetOpen)
    {
        CancelPendingTimer();
        var delay = targetOpen ? _mouseEnterDelay : _mouseLeaveDelay;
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
                var (tooltip, nextOpen, targetScheduler) = ((AntTooltip, bool, ReactiveScheduler))state!;
                if (targetScheduler.CheckAccess())
                {
                    tooltip.CompletePendingTransition(nextOpen);
                }
                else
                {
                    targetScheduler.PostToFrame(() => tooltip.CompletePendingTransition(nextOpen));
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
        ComputeEffectiveSize(out var w, out var h);

        _activeOverlay = manager.OpenAnchored(
            kind: OverlayKind.Tooltip,
            anchorNode: RootNode,
            viewportRect: _viewportRect,
            popupWidth: w,
            popupHeight: h,
            placement: _placement,
            offset: _offset,
            viewportPadding: 8f,
            autoFlip: true,
            autoShift: true,
            dismissOnClickOutside: false,
            dismissOnEscape: true,
            restoreFocusOnClose: false,
            renderContent: (ref ComponentMountContext pctx, NodeId portalRoot, NodeId insertBefore, ref DisposableBag pdisp) =>
            {
                var inner = pctx.CreateElement(ElementTag.Div, "AntTooltipInner");
                StyleResolver.SetNodeScope(arena, inner, scopeId);
                arena.ToggleClass(inner, TooltipStyles.ClassInner, true);
                pctx.AttachChild(portalRoot, inner, insertBefore);
                TooltipNode = inner;

                var textNode = pctx.CreateElement(ElementTag.Text, "AntTooltipText");
                StyleResolver.SetNodeScope(arena, textNode, scopeId);
                arena.ToggleClass(textNode, TooltipStyles.ClassText, true);
                pctx.AttachChild(inner, textNode);

                pdisp.Add(new ReactiveEffect(() =>
                {
                    if (arena.IsAlive(textNode))
                    {
                        arena.SetText(textNode, _titleSignal!.Value ?? string.Empty);
                    }
                }, scheduler));

                pdisp.Add(new ReactiveEffect(() =>
                {
                    if (!arena.IsAlive(inner))
                    {
                        return;
                    }
                    var custom = _colorSignal!.Value;
                    if (custom.HasValue)
                    {
                        StyleResolver.SetInlineStyle(arena, inner, new StyleDeclaration { Background = custom.Value });
                    }
                    else
                    {
                        StyleResolver.ClearInlineStyle(arena, inner);
                    }
                }, scheduler));

                pdisp.Add(new ActionDisposable(() => TooltipNode = NodeId.None));
            },
            onClosed: (entry, reason) =>
            {
                if (ReferenceEquals(_activeOverlay, entry))
                {
                    _activeOverlay = null;
                    TooltipNode = NodeId.None;
                }
                if (!_closingInternally && reason != OverlayDismissReason.Programmatic && reason != OverlayDismissReason.OverlayLayerDisposed)
                {
                    SetOpenCore(false, notify: true);
                }
            });

        if (ActiveStyleSheet is not null && _activeOverlay is { IsOpen: true } opened && arena.IsAlive(opened.ContentNode))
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
        TooltipNode = NodeId.None;
    }

    private void ComputeEffectiveSize(out float width, out float height)
    {
        if (_popupWidth > 0f)
        {
            width = _popupWidth;
        }
        else
        {
            var textLen = (_titleSignal?.Peek() ?? _title)?.Length ?? 0;
            width = Math.Clamp(textLen * 8f + 20f, 64f, _maxWidth);
        }

        height = _popupHeight > 0f ? _popupHeight : 34f;
    }
}
