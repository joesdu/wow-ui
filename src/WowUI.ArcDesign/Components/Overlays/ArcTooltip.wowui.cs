using WowUI.Controls;
using WowUI.Core;
using WowUI.Layout;
using WowUI.Platform.Abstractions;
using WowUI.Reactive;
using WowUI.Rendering.Abstractions;
using WowUI.Style;

namespace WowUI.ArcDesign;

/// <summary>
/// Arc Design lightweight anchored hover/focus tooltip (<c>ArcTooltip.wowui</c> + <c>ArcTooltip.wowui.cs</c>)
/// with crisp <c>RadiusSM</c> (4px) corners, controllable <see cref="TimeProvider"/> delay,
/// and 12-placement <see cref="OverlayPositioner"/> positioning.
/// </summary>
public partial class ArcTooltip
{
    private static readonly ushort ClsBubble = CssAtomRegistry.Intern("arc-tooltip-bubble");
    private static readonly ushort ClsText = CssAtomRegistry.Intern("arc-tooltip-text");

    private readonly ArcScopedState<bool> _uncontrolledVisible = new(false);
    private NodeId _triggerNode = NodeId.None;
    private PortalOverlayManager? _activeOverlays;
    private PortalOverlayManager? _ownedOverlays;
    private NodeId _ownedPortalRoot = NodeId.None;
    private NodeId _textNode = NodeId.None;
    private ReactiveScheduler? _mountedScheduler;
    private ITimer? _delayTimer;
    private bool _hasPending;
    private bool _pendingTarget;
    private long _pendingStartTimestamp;
    private TimeSpan _pendingDelay;
    private bool _closingInternally;
    private bool _suppressFocusUntilBlur;

    /// <summary>Controllable clock used for open delay scheduling (defaults to <see cref="TimeProvider.System"/>).</summary>
    public TimeProvider TimeProvider { get; set; } = TimeProvider.System;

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

    /// <summary>Optional explicit viewport bounds used for flip/shift positioning.</summary>
    public LayoutRect ViewportRect { get; set; }

    /// <summary>Optional callback invoked when tooltip visibility changes.</summary>
    public Action<bool>? OnVisibleChange { get; set; }

    /// <summary>Effective tooltip visibility (controlled <see cref="Visible"/> or uncontrolled state).</summary>
    public bool IsVisible => Visible ?? _uncontrolledVisible.Value;

    /// <summary>Active portal entry while visible, or <see langword="null"/>.</summary>
    public OverlayEntry? ActiveOverlay { get; private set; }

    /// <summary>Tooltip bubble node while visible, or <see cref="NodeId.None"/>.</summary>
    public NodeId TooltipNode { get; private set; } = NodeId.None;

    /// <summary>Shows the tooltip immediately.</summary>
    public void Show() => SetVisibleCore(true, notify: true);

    /// <summary>Hides the tooltip immediately.</summary>
    public void Hide()
    {
        CancelDelayTimer();
        SetVisibleCore(false, notify: true);
    }

    /// <summary>Evaluates pending delay timer against <see cref="TimeProvider"/>.</summary>
    public bool ProcessPendingTimers()
    {
        if (!_hasPending) return false;
        if (TimeProvider.GetElapsedTime(_pendingStartTimestamp) >= _pendingDelay)
        {
            var target = _pendingTarget;
            CancelDelayTimer();
            SetVisibleCore(target, notify: true);
            return true;
        }
        return false;
    }

    /// <summary>Recomputes anchor placement while the tooltip is open.</summary>
    public void RepositionIfOpen()
    {
        if (_activeOverlays is not null && ActiveOverlay is { IsOpen: true } entry && !_triggerNode.IsNone)
        {
            var theme = CurrentTheme;
            var global = ResolveArcToken(in theme, ResolveActiveConfigProvider(), out _);
            var token = ArcOverlayToken.FromGlobal(in global);
            MeasureTooltipSize(in token, out var w, out var h, out var maxBubbleW, out _);
            if (MountedArena is { } arena && !TooltipNode.IsNone && arena.IsAlive(TooltipNode))
            {
                LayoutStyleTable.Edit(arena, TooltipNode).MaxWidth = LayoutLength.Px(maxBubbleW);
            }
            _ = _activeOverlays.RepositionToAnchor(
                entry,
                ResolveViewportRect(ViewportRect),
                placement: Placement,
                popupWidth: w,
                popupHeight: h,
                offset: 6f);
        }
    }

    partial void OnBuilding(ref ComponentMountContext ctx, ref DisposableBag disposables)
    {
        AttachArena(ctx.Arena);
        _uncontrolledVisible.Attach(ref disposables);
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
            _ownedPortalRoot = arena.CreateNode(ElementTag.Portal, "arc-tooltip-portal");
            arena.AppendChild(rootNode, _ownedPortalRoot);
            _ownedOverlays = new PortalOverlayManager(arena, _ownedPortalRoot);
            _activeOverlays = _ownedOverlays;
        }

        void OnFocus(RoutedEvent _)
        {
            if (!_suppressFocusUntilBlur)
            {
                ScheduleTransition(true);
            }
        }
        void OnBlur(RoutedEvent _)
        {
            _suppressFocusUntilBlur = false;
            Hide();
        }
        void OnPointerDown(RoutedEvent _)
        {
            _suppressFocusUntilBlur = true;
            Hide();
        }

        if (!_triggerNode.IsNone && arena.IsAlive(_triggerNode))
        {
            arena.AddEventListener(_triggerNode, EventKind.Focus, OnFocus, useCapture: true);
            arena.AddEventListener(_triggerNode, EventKind.Focus, OnFocus, useCapture: false);
            arena.AddEventListener(_triggerNode, EventKind.Blur, OnBlur, useCapture: true);
            arena.AddEventListener(_triggerNode, EventKind.Blur, OnBlur, useCapture: false);
            arena.AddEventListener(_triggerNode, EventKind.PointerDown, OnPointerDown, useCapture: true);
            arena.AddEventListener(_triggerNode, EventKind.PointerDown, OnPointerDown, useCapture: false);
        }

        var scheduler = _mountedScheduler;
        disposables.Add(new ReactiveEffect(() =>
        {
            _ = IsVisible;
            _ = Text;
            if (arena.IsAlive(rootNode)) SyncOverlay();
        }, scheduler));

        disposables.Add(new ActionDisposable(() =>
        {
            CancelDelayTimer();
            _suppressFocusUntilBlur = false;
            if (!_triggerNode.IsNone && arena.IsAlive(_triggerNode))
            {
                arena.RemoveEventListener(_triggerNode, EventKind.Focus, OnFocus, useCapture: true);
                arena.RemoveEventListener(_triggerNode, EventKind.Focus, OnFocus, useCapture: false);
                arena.RemoveEventListener(_triggerNode, EventKind.Blur, OnBlur, useCapture: true);
                arena.RemoveEventListener(_triggerNode, EventKind.Blur, OnBlur, useCapture: false);
                arena.RemoveEventListener(_triggerNode, EventKind.PointerDown, OnPointerDown, useCapture: true);
                arena.RemoveEventListener(_triggerNode, EventKind.PointerDown, OnPointerDown, useCapture: false);
            }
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

        if (!TooltipNode.IsNone && arena.IsAlive(TooltipNode))
        {
            ApplyExtendedLayoutTree(arena, TooltipNode, in token);
            StyleResolver.ResolveTree(arena, TooltipNode);
            RepositionIfOpen();
        }
    }

    private void SyncOverlay()
    {
        if (IsVisible && !string.IsNullOrEmpty(Text)) OpenOverlayCore();
        else CloseOverlayCore();
    }

    private void OpenOverlayCore()
    {
        if (ActiveOverlay is { IsOpen: true } || MountedArena is not { } arena || _activeOverlays is null || _triggerNode.IsNone)
        {
            return;
        }

        var theme = CurrentTheme;
        var global = ResolveArcToken(in theme, ResolveActiveConfigProvider(), out _);
        var token = ArcOverlayToken.FromGlobal(in global);
        var scopeId = StyleKey.ScopeId;
        var scheduler = _mountedScheduler ?? ReactiveScheduler.Current;
        MeasureTooltipSize(in token, out var w, out var h, out var maxBubbleW, out var inheritedFontFamily);

        ActiveOverlay = _activeOverlays.OpenAnchored(
            kind: OverlayKind.Tooltip,
            anchorNode: _triggerNode,
            viewportRect: ResolveViewportRect(ViewportRect),
            popupWidth: w,
            popupHeight: h,
            placement: Placement,
            offset: 6f,
            viewportPadding: 8f,
            autoFlip: true,
            autoShift: true,
            dismissOnClickOutside: false,
            dismissOnEscape: true,
            restoreFocusOnClose: false,
            renderContent: (ref ComponentMountContext c, NodeId host, NodeId before, ref DisposableBag d) =>
            {
                arena.SetBoundaries(host, arena.GetBoundaries(host) | NodeBoundaryFlags.IgnoreHitTest);
                var bubble = c.CreateElement(ElementTag.Div, "arc-tooltip-bubble");
                arena.SetBoundaries(bubble, arena.GetBoundaries(bubble) | NodeBoundaryFlags.IgnoreHitTest);
                StyleResolver.SetNodeScope(arena, bubble, scopeId);
                arena.ToggleClass(bubble, ClsBubble, true);
                c.AttachChild(host, bubble, before);
                TooltipNode = bubble;

                SemanticsTree.SetSemantics(arena, bubble, role: AriaRole ?? SemanticsRole.Text, name: AriaLabel ?? Text);

                var textNode = c.CreateText(bubble, Text, "arc-tooltip-text");
                _textNode = textNode;
                StyleResolver.SetNodeScope(arena, textNode, scopeId);
                arena.ToggleClass(textNode, ClsText, true);
                if (!string.IsNullOrWhiteSpace(inheritedFontFamily))
                {
                    StyleResolver.SetInlineStyle(arena, textNode, new StyleDeclaration { FontFamily = inheritedFontFamily });
                }

                var lastText = Text;
                var lastMaxWidth = MaxWidth;
                d.Add(new ReactiveEffect(() =>
                {
                    var currentText = Text;
                    var currentMaxWidth = MaxWidth;
                    if (arena.IsAlive(textNode)) arena.SetText(textNode, currentText);
                    if (arena.IsAlive(bubble))
                    {
                        SemanticsTree.SetSemantics(arena, bubble, role: AriaRole ?? SemanticsRole.Text, name: AriaLabel ?? currentText);
                    }
                    if (!string.Equals(lastText, currentText, StringComparison.Ordinal) || lastMaxWidth != currentMaxWidth)
                    {
                        lastText = currentText;
                        lastMaxWidth = currentMaxWidth;
                        RepositionIfOpen();
                    }
                }, scheduler));
                d.Add(new ActionDisposable(() =>
                {
                    TooltipNode = NodeId.None;
                    _textNode = NodeId.None;
                }));

                ApplyExtendedLayoutTree(arena, bubble, in token);
                LayoutStyleTable.Edit(arena, bubble).MaxWidth = LayoutLength.Px(maxBubbleW);
                StyleResolver.ResolveTree(arena, bubble);
            },
            onClosed: (entry, reason) =>
            {
                if (ReferenceEquals(ActiveOverlay, entry))
                {
                    ActiveOverlay = null;
                    TooltipNode = NodeId.None;
                    _textNode = NodeId.None;
                }
                if (!_closingInternally && reason != OverlayDismissReason.Programmatic && reason != OverlayDismissReason.OverlayLayerDisposed)
                {
                    SetVisibleCore(false, notify: true);
                }
            });

        // If an OverlayOpened listener (such as host popup typography styling) modified inline/scoped styles
        // on the tooltip subtree after initial mount, resolve and reposition immediately before the first frame.
        if (ActiveOverlay is { IsOpen: true }
            && !TooltipNode.IsNone
            && arena.IsAlive(TooltipNode)
            && ((!_textNode.IsNone && arena.IsAlive(_textNode) && (arena.GetDirty(_textNode) & DirtyFlags.Style) != 0)
                || (arena.GetDirty(TooltipNode) & (DirtyFlags.Style | DirtyFlags.SubtreeDirty)) != 0))
        {
            StyleResolver.ResolveTree(arena, TooltipNode);
            RepositionIfOpen();
        }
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
        TooltipNode = NodeId.None;
        _textNode = NodeId.None;
    }

    private void HandleEnter() => ScheduleTransition(true);
    private void HandleLeave()
    {
        _suppressFocusUntilBlur = false;
        Hide();
    }

    private void ScheduleTransition(bool targetVisible)
    {
        CancelDelayTimer();
        var delayMs = targetVisible ? Math.Max(0, DelayMs) : 0;
        if (delayMs == 0)
        {
            SetVisibleCore(targetVisible, notify: true);
            return;
        }

        var delay = TimeSpan.FromMilliseconds(delayMs);
        _hasPending = true;
        _pendingTarget = targetVisible;
        _pendingStartTimestamp = TimeProvider.GetTimestamp();
        _pendingDelay = delay;

        var scheduler = _mountedScheduler ?? ReactiveScheduler.Current;
        _delayTimer = TimeProvider.CreateTimer(
            static state =>
            {
                var (self, next, sched) = ((ArcTooltip, bool, ReactiveScheduler))state!;
                if (sched.CheckAccess()) self.CompletePending(next);
                else sched.PostToFrame(() => self.CompletePending(next));
            },
            (this, targetVisible, scheduler),
            delay,
            Timeout.InfiniteTimeSpan);
    }

    private void CompletePending(bool expectedTarget)
    {
        if (!_hasPending || _pendingTarget != expectedTarget) return;
        CancelDelayTimer();
        SetVisibleCore(expectedTarget, notify: true);
    }

    private void CancelDelayTimer()
    {
        _hasPending = false;
        _delayTimer?.Dispose();
        _delayTimer = null;
    }

    private void SetVisibleCore(bool nextVisible, bool notify)
    {
        var prev = IsVisible;
        if (!Visible.HasValue)
        {
            _uncontrolledVisible.Value = nextVisible;
        }
        SyncOverlay();
        if (notify && prev != nextVisible)
        {
            OnVisibleChange?.Invoke(nextVisible);
        }
    }

    private void MeasureTooltipSize(
        in ArcOverlayToken token,
        out float width,
        out float height,
        out float maxBubbleWidth,
        out string? inheritedFontFamily)
    {
        var text = Text ?? string.Empty;
        var padX = token.Global.Space2;
        var padY = token.Global.Space1;
        var border = token.BorderWidth;
        var chromeW = (padX * 2f) + (border * 2f);
        var chromeH = (padY * 2f) + (border * 2f);

        var configuredMax = MaxWidth > 0f && float.IsFinite(MaxWidth) ? MaxWidth : 360f;
        var viewport = ResolveViewportRect(ViewportRect);
        var viewportCap = viewport.Width > 32f ? viewport.Width - 16f : configuredMax;
        maxBubbleWidth = MathF.Max(chromeW + 16f, MathF.Min(configuredMax, viewportCap));
        // Reserve the same +2px subpixel/shaping headroom inside the wrap limit so lines at MaxWidth do not spill.
        var maxTextW = MathF.Max(16f, maxBubbleWidth - chromeW - 2f);

        ITextMeasurer measurer = EstimatedTextMeasurer.Instance;
        inheritedFontFamily = null;
        if (MountedArena is { } arena)
        {
            measurer = NodeImageBinding.TryGetPipeline(arena)?.TextMeasurer
                ?? InputServicesAmbient.TryGetTextMeasurer(arena)
                ?? EstimatedTextMeasurer.Instance;
            if (!_triggerNode.IsNone && arena.IsAlive(_triggerNode))
            {
                inheritedFontFamily = StyleResolver.GetComputedStyle(arena, _triggerNode).FontFamily;
            }
            if (string.IsNullOrWhiteSpace(inheritedFontFamily) && !RootNode.IsNone && arena.IsAlive(RootNode))
            {
                inheritedFontFamily = StyleResolver.GetComputedStyle(arena, RootNode).FontFamily;
            }
        }

        var fontSize = token.SmallFontSize > 0f ? token.SmallFontSize : 12f;
        var lineHeight = token.Global.LeadingBody > 0f ? token.Global.LeadingBody : 1.4f;
        var weight = token.Global.WeightMedium > 0 ? token.Global.WeightMedium : 500;
        if (MountedArena is { } liveArena && !_textNode.IsNone && liveArena.IsAlive(_textNode))
        {
            if ((liveArena.GetDirty(_textNode) & DirtyFlags.Style) != 0 && !TooltipNode.IsNone && liveArena.IsAlive(TooltipNode))
            {
                StyleResolver.ResolveTree(liveArena, TooltipNode);
            }
            var textStyle = StyleResolver.GetComputedStyle(liveArena, _textNode);
            if (textStyle.FontSize > 0f) fontSize = textStyle.FontSize;
            if (textStyle.FontWeight > 0) weight = textStyle.FontWeight;
            if (textStyle.LineHeight > 0f)
            {
                lineHeight = textStyle.LineHeight > 4f && fontSize > 0f
                    ? textStyle.LineHeight / fontSize
                    : textStyle.LineHeight;
            }
            if (!string.IsNullOrWhiteSpace(textStyle.FontFamily))
            {
                inheritedFontFamily = textStyle.FontFamily;
            }
        }

        var req = new TextMeasureRequest(
            text,
            fontSize,
            MaxWidth: maxTextW,
            FontWeight: weight,
            LineHeight: lineHeight,
            FontFamily: inheritedFontFamily);
        var measured = measurer.Measure(in req);

        // Add a small +2px shaping/subpixel margin so single-line content never spuriously wraps onto 2 lines.
        width = Math.Clamp(MathF.Ceiling(measured.Width + chromeW + 2f), chromeW + 4f, maxBubbleWidth);
        height = MathF.Max(20f, MathF.Ceiling(measured.Height + chromeH + 2f));
    }
}
