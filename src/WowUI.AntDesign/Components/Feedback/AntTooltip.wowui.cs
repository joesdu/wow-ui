using WowUI.Controls;
using WowUI.Core;
using WowUI.Layout;
using WowUI.Platform.Abstractions;
using WowUI.Reactive;
using WowUI.Rendering.Abstractions;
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
            .LineHeight(t.Alias.LineHeight)
            .WhiteSpace(CssWhiteSpace.PreWrap);

        return css.Build();
    }
}

/// <summary>
/// Ant Design v5 floating Tooltip wrapping a target child (<see cref="WowComponent.DefaultSlot"/>),
/// opening on <see cref="EventKind.PointerEnter"/> or <see cref="EventKind.Focus"/> via <see cref="OverlayPositioner"/>
/// (12 placements + auto-flip) and <see cref="PortalOverlayManager"/> with controllable <see cref="TimeProvider"/> delays.
/// </summary>
public sealed partial class AntTooltip : IAntdThemedComponent
{
    private string? _title;
    private float _offset = 8f;
    private float _maxWidth = 250f;
    private float _paddingHorizontal = 8f;
    private float _paddingVertical = 6f;
    private float _fontSize = 14f;
    private float _lineHeight = 22f / 14f;
    private bool _hasAppliedTheme;
    private ColorRgba? _color;
    private bool _open;

    private Signal<string?>? _titleSignal;
    private Signal<bool>? _openSignal;
    private Signal<ColorRgba?>? _colorSignal;

    private NodeArena? _mountedArena;
    private NodeId _triggerNode = NodeId.None;
    private ReactiveScheduler? _mountedScheduler;
    private ReactiveEffect? _ambientThemeEffect;
    private ITimer? _pendingTimer;
    private bool _hasPendingTransition;
    private bool _pendingTargetOpen;
    private long _pendingStartTimestamp;
    private TimeSpan _pendingDelay;
    private bool _closingInternally;

    /// <summary>Most recently applied scoped stylesheet.</summary>
    public ResolvedStyleSheet? ActiveStyleSheet { get; private set; }

    /// <summary>Overlay manager hosting the floating tooltip portal.</summary>
    public PortalOverlayManager? OverlayManager { get; set; }

    /// <summary>Controllable clock used for <see cref="MouseEnterDelay"/> and <see cref="MouseLeaveDelay"/>.</summary>
    public TimeProvider TimeProvider { get; set; } = TimeProvider.System;

    /// <summary>Currently open <see cref="OverlayEntry"/>, or <see langword="null"/> when hidden.</summary>
    public OverlayEntry? ActiveOverlay { get; private set; }

    /// <summary>Most recent <see cref="OverlayPlacementResult"/> computed by <see cref="OverlayPositioner"/>.</summary>
    public OverlayPlacementResult? LastPlacementResult => ActiveOverlay?.PlacementResult;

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
    public OverlayPlacement Placement { get; set
        {
            field = value;
            RepositionIfOpen();
        } } = OverlayPlacement.Top;

    /// <summary>Delay before showing the tooltip on pointer enter or focus (default 100 ms).</summary>
    public TimeSpan MouseEnterDelay { get; set => field = value < TimeSpan.Zero ? TimeSpan.Zero : value; } = TimeSpan.FromMilliseconds(100);

    /// <summary>Delay before hiding the tooltip on pointer leave or blur (default 100 ms).</summary>
    public TimeSpan MouseLeaveDelay { get; set => field = value < TimeSpan.Zero ? TimeSpan.Zero : value; } = TimeSpan.FromMilliseconds(100);

    /// <summary>Viewport rectangle used by <see cref="OverlayPositioner"/> for auto-flip and auto-shift (auto-detected from live root bounds when unset).</summary>
    public LayoutRect ViewportRect { get; set
        {
            field = value;
            RepositionIfOpen();
        } }

    private LayoutRect EffectiveViewportRect
        => AntComponentBase.ResolveArenaViewportRect(_mountedArena, !_triggerNode.IsNone ? _triggerNode : RootNode, ViewportRect, 960f, 540f);

    private PortalOverlayManager? EffectiveOverlayManager
        => OverlayManager ?? (_mountedArena is not null ? PortalOverlayManager.TryGetForArena(_mountedArena) : null);

    /// <summary>Optional explicit tooltip width in logical pixels (0 = measured from text).</summary>
    public float PopupWidth { get; set
        {
            field = float.IsFinite(value) && value >= 0f ? value : 0f;
            RepositionIfOpen();
        } }

    /// <summary>Optional explicit tooltip height in logical pixels (0 = measured from text).</summary>
    public float PopupHeight { get; set
        {
            field = float.IsFinite(value) && value >= 0f ? value : 0f;
            RepositionIfOpen();
        } }

    /// <summary>
    /// Optional explicit maximum tooltip width in logical pixels (when <see langword="null"/>, uses
    /// <see cref="TooltipToken.MaxWidth"/>, which defaults to 250px).
    /// </summary>
    public float? MaxWidth { get; set
        {
            field = value is { } v && float.IsFinite(v) && v > 0f ? v : null;
            RepositionIfOpen();
        } }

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
        var anchor = !_triggerNode.IsNone ? _triggerNode : RootNode;
        if (EffectiveOverlayManager is { } manager && ActiveOverlay is { IsOpen: true } overlay && !anchor.IsNone)
        {
            ComputeEffectiveSize(out var w, out var h, out var maxBubbleW, out _);
            if (_mountedArena is { } arena && !TooltipNode.IsNone && arena.IsAlive(TooltipNode))
            {
                ref var innerExt = ref LayoutStyleTable.Edit(arena, TooltipNode);
                innerExt.AlignSelf = AlignSelf.Auto;
                innerExt.FlexShrink = 0f;
                innerExt.MaxWidth = LayoutLength.Px(PopupWidth > 0f ? PopupWidth : maxBubbleW);
            }
            manager.RepositionToAnchor(overlay, EffectiveViewportRect, placement: Placement, popupWidth: w, popupHeight: h, offset: _offset, viewportPadding: 8f, autoFlip: true, autoShift: true);
        }
    }

    /// <inheritdoc />
    public void ApplyTheme(NodeArena arena, in ResolvedTheme theme, StyleSheetCache cache)
        => ApplyTheme(arena, in theme, cache, default);

    /// <inheritdoc />
    public void ApplyTheme(NodeArena arena, ConfigProvider config)
    {
        ArgumentNullException.ThrowIfNull(config);
        var theme = AntComponentBase.PeekConfigTheme(config);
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
        _paddingHorizontal = token.PaddingHorizontal;
        _paddingVertical = token.PaddingVertical;
        _fontSize = token.Alias.FontSize;
        _lineHeight = token.Alias.LineHeight;
        _hasAppliedTheme = true;

        var handle = cache.GetOrCreate(in theme, StyleKey, in token, patch.GetHash(), TooltipStyles.Generate);
        if (cache.TryGetSheet(handle, out var sheet) && sheet is not null)
        {
            ActiveStyleSheet = sheet;
            StyleResolver.RegisterScopedStyleSheet(arena, sheet);
            if (!RootNode.IsNone && arena.IsAlive(RootNode))
            {
                StyleResolver.ResolveTree(arena, RootNode);
            }
            if (ActiveOverlay is { IsOpen: true } overlay && arena.IsAlive(overlay.ContentNode))
            {
                StyleResolver.ResolveTree(arena, overlay.ContentNode);
                RepositionIfOpen();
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
        _triggerNode = trigger;
        _mountedScheduler = scheduler;
        _titleSignal = new Signal<string?>(_title, scheduler);
        _openSignal = new Signal<bool>(_open, scheduler);
        _colorSignal = new Signal<ColorRgba?>(_color, scheduler);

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
            var currentTitle = _titleSignal.Value;
            if (shouldOpen && !string.IsNullOrEmpty(currentTitle))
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
    protected override void OnMounted()
    {
        base.OnMounted();
        if (_mountedArena is { } arena && !RootNode.IsNone && arena.IsAlive(RootNode))
        {
            _ambientThemeEffect?.Dispose();
            if (AntConfigContext.TryGetForNode(arena, RootNode)?.Provider is { } cfg)
            {
                var targetScheduler = _mountedScheduler ?? ReactiveScheduler.Current;
                var themeScheduler = (cfg.Theme as Signal<ResolvedTheme>)?.Scheduler ?? targetScheduler;
                if (!themeScheduler.CheckAccess())
                {
                    var snapshot = AntComponentBase.PeekConfigTheme(cfg);
                    ApplyTheme(arena, in snapshot, cfg.StyleCache, default);
                }
                else
                {
                    if (!ReferenceEquals(themeScheduler, targetScheduler) && ActiveStyleSheet is null)
                    {
                        var snapshot = AntComponentBase.PeekConfigTheme(cfg);
                        ApplyTheme(arena, in snapshot, cfg.StyleCache, default);
                    }
                    _ambientThemeEffect = new ReactiveEffect(() =>
                    {
                        var nextTheme = cfg.Theme.Value;
                        if (ReferenceEquals(themeScheduler, targetScheduler))
                        {
                            if (arena.IsAlive(RootNode))
                            {
                                _ = ReactiveScheduler.RunUntracked(() => { ApplyTheme(arena, in nextTheme, cfg.StyleCache, default); return 0; });
                            }
                        }
                        else
                        {
                            targetScheduler.PostToFrame(() =>
                            {
                                using var scope = targetScheduler.EnterScope();
                                if (arena.IsAlive(RootNode))
                                {
                                    _ = ReactiveScheduler.RunUntracked(() => { ApplyTheme(arena, in nextTheme, cfg.StyleCache, default); return 0; });
                                }
                            });
                        }
                    }, themeScheduler);
                }
            }
            else if (ActiveStyleSheet is null)
            {
                if (ThemeAmbient.TryGet(arena, out var ambTheme, out var ambCache) && ambCache is not null)
                {
                    ApplyTheme(arena, in ambTheme, ambCache, default);
                }
                else
                {
                    var fallbackTheme = ThemeEngine.Resolve();
                    ApplyTheme(arena, in fallbackTheme, new StyleSheetCache(), default);
                }
            }
        }
    }

    /// <inheritdoc />
    protected override void OnUnmounting()
    {
        _ambientThemeEffect?.Dispose();
        _ambientThemeEffect = null;
        CancelPendingTimer();
        ClosePortalProgrammatically();
        _mountedArena = null;
        _triggerNode = NodeId.None;
        _mountedScheduler = null;
        _titleSignal = null;
        _openSignal = null;
        _colorSignal = null;
        base.OnUnmounting();
    }

    private void ScheduleOpenTransition(bool targetOpen)
    {
        CancelPendingTimer();
        var delay = targetOpen ? MouseEnterDelay : MouseLeaveDelay;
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
        if (ActiveOverlay is { IsOpen: true })
        {
            return;
        }

        if (string.IsNullOrEmpty(_titleSignal?.Peek() ?? _title))
        {
            return;
        }

        var anchor = !_triggerNode.IsNone ? _triggerNode : RootNode;
        if (EffectiveOverlayManager is not { } manager || anchor.IsNone)
        {
            return;
        }

        var arena = _mountedArena ?? manager.Arena;
        var scheduler = _mountedScheduler ?? ReactiveScheduler.Current;
        var scopeId = StyleKey.ScopeId;
        ComputeEffectiveSize(out var w, out var h, out var maxBubbleW, out var inheritedFontFamily);

        ActiveOverlay = manager.OpenAnchored(
            kind: OverlayKind.Tooltip,
            anchorNode: anchor,
            viewportRect: EffectiveViewportRect,
            popupWidth: w,
            popupHeight: h,
            placement: Placement,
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
                ref var innerExt = ref LayoutStyleTable.Edit(arena, inner);
                innerExt.AlignSelf = AlignSelf.Auto;
                innerExt.FlexShrink = 0f;
                innerExt.MaxWidth = LayoutLength.Px(PopupWidth > 0f ? PopupWidth : maxBubbleW);
                pctx.AttachChild(portalRoot, inner, insertBefore);
                TooltipNode = inner;
                SemanticsTree.SetSemantics(
                    arena,
                    inner,
                    role: SemanticsRole.Text,
                    name: Title);

                var textNode = pctx.CreateElement(ElementTag.Text, "AntTooltipText");
                StyleResolver.SetNodeScope(arena, textNode, scopeId);
                arena.ToggleClass(textNode, TooltipStyles.ClassText, true);
                if (!string.IsNullOrWhiteSpace(inheritedFontFamily))
                {
                    StyleResolver.SetInlineStyle(arena, textNode, new StyleDeclaration { FontFamily = inheritedFontFamily });
                }
                pctx.AttachChild(inner, textNode);

                var lastTitle = _titleSignal!.Peek() ?? string.Empty;
                pdisp.Add(new ReactiveEffect(() =>
                {
                    var currentTitle = _titleSignal!.Value ?? string.Empty;
                    if (arena.IsAlive(textNode))
                    {
                        arena.SetText(textNode, currentTitle);
                    }
                    if (arena.IsAlive(inner))
                    {
                        SemanticsTree.SetSemantics(arena, inner, role: SemanticsRole.Text, name: currentTitle);
                    }
                    if (!string.Equals(lastTitle, currentTitle, StringComparison.Ordinal))
                    {
                        lastTitle = currentTitle;
                        RepositionIfOpen();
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
                if (ReferenceEquals(ActiveOverlay, entry))
                {
                    ActiveOverlay = null;
                    TooltipNode = NodeId.None;
                }
                if (!_closingInternally && reason != OverlayDismissReason.Programmatic && reason != OverlayDismissReason.OverlayLayerDisposed)
                {
                    SetOpenCore(false, notify: true);
                }
            });

        if (ActiveOverlay is { IsOpen: true } opened && arena.IsAlive(opened.ContentNode))
        {
            StyleResolver.ResolveTree(arena, opened.ContentNode);
        }
    }

    private void ClosePortalProgrammatically()
    {
        if (ActiveOverlay is { IsOpen: true } overlay)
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
        ActiveOverlay = null;
        TooltipNode = NodeId.None;
    }

    private void ComputeEffectiveSize(
        out float width,
        out float height,
        out float maxBubbleWidth,
        out string? inheritedFontFamily)
    {
        var chromeW = _paddingHorizontal * 2f;
        var chromeH = _paddingVertical * 2f;
        var configuredMax = MaxWidth ?? (_maxWidth > 0f ? _maxWidth : 250f);
        var vp = EffectiveViewportRect;
        var viewportCap = vp.Width > 32f ? vp.Width - 16f : configuredMax;
        maxBubbleWidth = MathF.Max(chromeW + 16f, MathF.Min(configuredMax, viewportCap));

        ITextMeasurer measurer = EstimatedTextMeasurer.Instance;
        inheritedFontFamily = null;
        var fontSize = _fontSize > 0f ? _fontSize : 14f;
        var lineHeight = _lineHeight > 0f ? _lineHeight : ComputedStyle.DefaultLineHeight;
        if (_mountedArena is { } arena)
        {
            measurer = NodeImageBinding.TryGetPipeline(arena)?.TextMeasurer
                ?? InputServicesAmbient.TryGetTextMeasurer(arena)
                ?? EstimatedTextMeasurer.Instance;
            var anchor = !_triggerNode.IsNone ? _triggerNode : RootNode;
            if (!anchor.IsNone && arena.IsAlive(anchor))
            {
                var style = StyleResolver.GetComputedStyle(arena, anchor);
                inheritedFontFamily = style.FontFamily;
                if (!_hasAppliedTheme)
                {
                    if (style.FontSize > 0f) fontSize = style.FontSize;
                    if (style.LineHeight > 0f) lineHeight = style.LineHeight;
                }
            }
        }

        if (PopupWidth > 0f && PopupHeight > 0f)
        {
            width = PopupWidth;
            height = PopupHeight;
            return;
        }

        var text = _titleSignal?.Peek() ?? _title ?? string.Empty;
        var maxTextW = PopupWidth > 0f
            ? MathF.Max(16f, PopupWidth - chromeW)
            : MathF.Max(16f, maxBubbleWidth - chromeW - 2f);

        var req = new TextMeasureRequest(text, fontSize, MaxWidth: maxTextW, LineHeight: lineHeight, FontFamily: inheritedFontFamily);
        var measured = measurer.Measure(in req);

        // Add a small +2px shaping/subpixel margin so single-line content never spuriously wraps onto 2 lines.
        width = PopupWidth > 0f
            ? PopupWidth
            : Math.Clamp(MathF.Ceiling(measured.Width + chromeW + 2f), chromeW + 4f, maxBubbleWidth);
        height = PopupHeight > 0f
            ? PopupHeight
            : MathF.Max(20f, MathF.Ceiling(measured.Height + chromeH + 2f));
    }
}
