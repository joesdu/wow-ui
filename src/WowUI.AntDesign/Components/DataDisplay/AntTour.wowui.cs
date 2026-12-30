using WowUI.Controls;
using WowUI.Core;
using WowUI.Layout;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.AntDesign;

/// <summary>Single guided step definition for <see cref="AntTour"/>.</summary>
public sealed record AntTourStep(
    string Title,
    string Description = "",
    NodeId TargetNode = default,
    OverlayPlacement Placement = OverlayPlacement.Bottom,
    string? PrevButtonText = null,
    string? NextButtonText = null);

/// <summary>
/// Ant Design v5 Tour (<c>AntTour.wowui</c> + <c>AntTour.wowui.cs</c>) guided onboarding overlay
/// featuring a native GPU <see cref="VectorFillRule.EvenOdd"/> spotlight cutout mask around each step's
/// <see cref="AntTourStep.TargetNode"/> and an anchored step card with Prev/Next/Finish navigation.
/// </summary>
public partial class AntTour
{
    private readonly ScopedState<int> _uncontrolledCurrent = new(0);
    private PortalOverlayManager? _activeOverlays;
    private NodeId _ownedPortalRoot = NodeId.None;
    private OverlayEntry? _maskEntry;
    private OverlayEntry? _cardEntry;
    private int _renderedStepIndex = -1;

    /// <summary>Ordered tour steps.</summary>
    public IReadOnlyList<AntTourStep> Steps { get; set; } = [];

    /// <summary>Optional external <see cref="PortalOverlayManager"/>.</summary>
    public PortalOverlayManager? OverlayManager
    {
        get;
        set
        {
            if (ReferenceEquals(field, value)) return;
            field = value;
            if (MountedArena is { } arena && value is not null && !ReferenceEquals(_activeOverlays, value))
            {
                CloseOverlaysCore();
                _activeOverlays = value;
                if (!_ownedPortalRoot.IsNone && arena.IsAlive(_ownedPortalRoot))
                {
                    arena.DestroySubtree(_ownedPortalRoot);
                    _ownedPortalRoot = NodeId.None;
                }
            }
        }
    }

    /// <summary>Viewport bounds used for the fullscreen spotlight mask (auto-detected from live root bounds when unset).</summary>
    public LayoutRect ViewportRect { get; set; }

    /// <summary>Active zero-based step index.</summary>
    public int ActiveCurrent => Steps.Count == 0 ? 0 : Math.Clamp(Current ?? _uncontrolledCurrent.Value, 0, Steps.Count - 1);

    /// <summary>Mounted spotlight cutout <see cref="ElementTag.Path"/> node while open with <see cref="Mask"/>.</summary>
    public NodeId SpotlightPathNode { get; private set; } = NodeId.None;

    /// <summary>True while the tour overlay is mounted and visible.</summary>
    public bool IsActive => _cardEntry is not null;

    /// <summary>Advances to the next step, or finishes and closes on the last step.</summary>
    public void Next()
    {
        if (Steps.Count == 0) return;
        var cur = ActiveCurrent;
        if (cur >= Steps.Count - 1)
        {
            OnFinish?.Invoke();
            CloseTour();
            if (!Current.HasValue) _uncontrolledCurrent.Value = 0;
            return;
        }
        GoToStep(cur + 1);
    }

    /// <summary>Returns to the previous step.</summary>
    public void Prev()
    {
        if (ActiveCurrent <= 0) return;
        GoToStep(ActiveCurrent - 1);
    }

    /// <summary>Jumps directly to step <paramref name="index"/>.</summary>
    public void GoToStep(int index)
    {
        if (Steps.Count == 0) return;
        var next = Math.Clamp(index, 0, Steps.Count - 1);
        if (!Current.HasValue) _uncontrolledCurrent.Value = next;
        OnChange?.Invoke(next);
        if (Open) RebuildOverlays();
    }

    /// <summary>Closes the tour and raises <see cref="OnClose"/>.</summary>
    public void CloseTour()
    {
        Open = false;
        CloseOverlaysCore();
        OnClose?.Invoke();
    }

    partial void OnBuilding(ref ComponentMountContext ctx, ref DisposableBag disposables)
    {
        AttachArena(ctx.Arena);
        _uncontrolledCurrent.Attach(ref disposables);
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
            _ownedPortalRoot = arena.CreateNode(ElementTag.Portal, "ant-tour-portal");
            arena.AppendChild(rootNode, _ownedPortalRoot);
            var ownedOverlays = new PortalOverlayManager(arena, _ownedPortalRoot);
            _activeOverlays = ownedOverlays;
            disposables.Add(ownedOverlays);
        }

        var scheduler = ReactiveScheduler.Current;
        disposables.Add(new ReactiveEffect(() =>
        {
            var isOpen = Open;
            var cur = ActiveCurrent;
            if (!arena.IsAlive(rootNode)) return;
            if (isOpen && Steps.Count > 0)
            {
                if (_cardEntry is not { IsOpen: true } || _renderedStepIndex != cur)
                {
                    RebuildOverlays();
                }
            }
            else CloseOverlaysCore();
        }, scheduler));

        disposables.Add(new ActionDisposable(() =>
        {
            CloseOverlaysCore();
            _activeOverlays = null;
            _ownedPortalRoot = NodeId.None;
        }));

        BindConfigThemeIfPresent(arena, rootNode, ref disposables);
    }

    protected override void RegisterOwnStyleSheet(NodeArena arena, in ResolvedTheme theme, StyleSheetCache cache, ConfigProvider? config)
    {
        var token = TourToken.FromAlias(theme.Alias);
        ActiveStyleSheet = RegisterGeneratedStyleSheet(arena, in theme, in token, cache, 0u);
    }

    private void RebuildOverlays()
    {
        CloseOverlaysCore();
        if (MountedArena is not { } arena || _activeOverlays is null || Steps.Count == 0) return;

        var stepIdx = ActiveCurrent;
        _renderedStepIndex = stepIdx;
        var step = Steps[stepIdx];
        var vp = ResolveViewportRect(ViewportRect);
        var locale = AntConfigContext.GetLocale(arena);
        var hasTarget = !step.TargetNode.IsNone && arena.IsAlive(step.TargetNode);
        var targetRect = hasTarget
            ? OverlayPositioner.ComputeNodeViewportRect(arena, step.TargetNode)
            : new LayoutRect((vp.Width * 0.5f) - 100f, (vp.Height * 0.5f) - 40f, 200f, 80f);

        if (Mask)
        {
            var maskColor = CurrentTheme.Alias.ColorBgMask.Packed;
            var cutoutPath = BuildSpotlightCutoutPath(vp, targetRect, hasTarget ? 6f : 0f, hasTarget);
            var layer = new VectorPathLayer(
                cutoutPath,
                ViewBoxWidth: vp.Width,
                ViewBoxHeight: vp.Height,
                FillRgba: maskColor,
                UseCurrentColorForFill: false,
                FillRule: VectorFillRule.EvenOdd);

            _maskEntry = _activeOverlays.Open(new OverlayOptions
            {
                Kind = OverlayKind.Modal,
                ShowBackdrop = false,
                DismissOnClickOutside = false,
                DismissOnEscape = true,
                BlockUnderlyingPointerEvents = true,
                InitialRect = vp,
                Width = vp.Width,
                Height = vp.Height,
                OnClosed = (_, reason) =>
                {
                    _maskEntry = null;
                    SpotlightPathNode = NodeId.None;
                    if (reason is not OverlayDismissReason.Programmatic and not OverlayDismissReason.OverlayLayerDisposed) CloseTour();
                }
            }, (ref ComponentMountContext c, NodeId host, NodeId before, ref DisposableBag d) =>
            {
                var pNode = c.CreateElement(ElementTag.Path, "ant-tour-spotlight");
                ref var pl = ref arena.GetLayoutSpec(pNode);
                pl.Width = vp.Width;
                pl.Height = vp.Height;
                pl.HasExplicitWidth = true;
                pl.HasExplicitHeight = true;
                c.AttachChild(host, pNode, before);
                VectorPathTable.For(arena).SetLayer(arena, pNode, in layer);
                SpotlightPathNode = pNode;
            });
        }

        var clsCard = CssAtomRegistry.Intern("ant-tour-card");
        var clsHeader = CssAtomRegistry.Intern("ant-tour-header");
        var clsTitle = CssAtomRegistry.Intern("ant-tour-title");
        var clsDesc = CssAtomRegistry.Intern("ant-tour-description");
        var clsFooter = CssAtomRegistry.Intern("ant-tour-footer");
        var clsInd = CssAtomRegistry.Intern("ant-tour-indicators");
        var clsDot = CssAtomRegistry.Intern("ant-tour-dot");
        var clsDotAct = CssAtomRegistry.Intern("ant-tour-dot-active");
        var clsActions = CssAtomRegistry.Intern("ant-tour-actions");

        WowSlot renderCard = (ref ComponentMountContext c, NodeId host, NodeId before, ref DisposableBag d) =>
        {
            var card = c.CreateElement(ElementTag.Div, "ant-tour-card");
            SemanticsTree.SetSemantics(
                arena,
                card,
                role: AriaRole ?? SemanticsRole.Dialog,
                name: AriaLabel ?? (!string.IsNullOrEmpty(step.Title) ? step.Title : "Tour"),
                helpText: AriaHelpText ?? step.Description);
            StyleResolver.SetNodeScope(arena, card, StyleKey.ScopeId);
            arena.ToggleClass(card, clsCard, true);
            c.AttachChild(host, card, before);

            var header = c.CreateElement(ElementTag.Div, "ant-tour-header");
            StyleResolver.SetNodeScope(arena, header, StyleKey.ScopeId);
            arena.ToggleClass(header, clsHeader, true);
            ref var headerExt = ref LayoutStyleTable.Edit(arena, header);
            headerExt.HasJustifyContent = true;
            headerExt.JustifyContent = JustifyContent.SpaceBetween;
            headerExt.HasAlignItems = true;
            headerExt.AlignItems = AlignItems.Center;
            arena.AppendChild(card, header);

            var titleNode = c.CreateText(header, step.Title, "ant-tour-title");
            StyleResolver.SetNodeScope(arena, titleNode, StyleKey.ScopeId);
            arena.ToggleClass(titleNode, clsTitle, true);

            var closeBtn = new AntButton { Type = AntButtonType.Text, Size = AntButtonSize.Small, Text = "×", OnClick = CloseTour };
            c.MountChild(closeBtn, header, ref d);

            if (!string.IsNullOrEmpty(step.Description))
            {
                var desc = c.CreateText(card, step.Description, "ant-tour-description");
                StyleResolver.SetNodeScope(arena, desc, StyleKey.ScopeId);
                arena.ToggleClass(desc, clsDesc, true);
            }

            var footer = c.CreateElement(ElementTag.Div, "ant-tour-footer");
            StyleResolver.SetNodeScope(arena, footer, StyleKey.ScopeId);
            arena.ToggleClass(footer, clsFooter, true);
            ref var footerExt = ref LayoutStyleTable.Edit(arena, footer);
            footerExt.HasJustifyContent = true;
            footerExt.JustifyContent = JustifyContent.SpaceBetween;
            footerExt.HasAlignItems = true;
            footerExt.AlignItems = AlignItems.Center;
            arena.AppendChild(card, footer);

            if (Indicators)
            {
                var ind = c.CreateElement(ElementTag.Div, "ant-tour-indicators");
                StyleResolver.SetNodeScope(arena, ind, StyleKey.ScopeId);
                arena.ToggleClass(ind, clsInd, true);
                arena.AppendChild(footer, ind);
                for (var i = 0; i < Steps.Count; i++)
                {
                    var dot = c.CreateElement(ElementTag.Span, "ant-tour-dot");
                    StyleResolver.SetNodeScope(arena, dot, StyleKey.ScopeId);
                    arena.ToggleClass(dot, clsDot, true);
                    arena.ToggleClass(dot, clsDotAct, i == stepIdx);
                    arena.AppendChild(ind, dot);
                }
            }

            var actions = c.CreateElement(ElementTag.Div, "ant-tour-actions");
            StyleResolver.SetNodeScope(arena, actions, StyleKey.ScopeId);
            arena.ToggleClass(actions, clsActions, true);
            arena.AppendChild(footer, actions);

            var theme = CurrentTheme;
            var cache = ResolveStyleCache();
            closeBtn.ApplyTheme(arena, in theme, cache);

            if (stepIdx > 0)
            {
                var prevBtn = new AntButton { Text = step.PrevButtonText ?? locale.TourPrev, Size = AntButtonSize.Small, OnClick = Prev };
                c.MountChild(prevBtn, actions, ref d);
                prevBtn.ApplyTheme(arena, in theme, cache);
            }

            var isLast = stepIdx >= Steps.Count - 1;
            var nextBtn = new AntButton
            {
                Text = step.NextButtonText ?? (isLast ? locale.TourFinish : locale.TourNext),
                Type = AntButtonType.Primary,
                Size = AntButtonSize.Small,
                OnClick = Next
            };
            c.MountChild(nextBtn, actions, ref d);
            nextBtn.ApplyTheme(arena, in theme, cache);
            StyleResolver.ResolveTree(arena, card);
        };

        if (hasTarget)
        {
            _cardEntry = _activeOverlays.OpenAnchored(
                kind: OverlayKind.Popover,
                anchorNode: step.TargetNode,
                viewportRect: vp,
                popupWidth: 360f,
                popupHeight: 150f,
                placement: step.Placement,
                offset: 12f,
                dismissOnClickOutside: false,
                dismissOnEscape: true,
                renderContent: renderCard,
                onClosed: (_, reason) =>
                {
                    _cardEntry = null;
                    if (reason is not OverlayDismissReason.Programmatic and not OverlayDismissReason.OverlayLayerDisposed) CloseTour();
                });
        }
        else
        {
            _cardEntry = _activeOverlays.Open(new OverlayOptions
            {
                Kind = OverlayKind.Modal,
                ShowBackdrop = false,
                DismissOnClickOutside = false,
                DismissOnEscape = true,
                CenterInViewport = true,
                Width = 360f,
                Height = 150f,
                OnClosed = (_, reason) =>
                {
                    _cardEntry = null;
                    if (reason is not OverlayDismissReason.Programmatic and not OverlayDismissReason.OverlayLayerDisposed) CloseTour();
                }
            }, renderCard);
        }
    }

    private void CloseOverlaysCore()
    {
        _renderedStepIndex = -1;
        if (_cardEntry is not null && _activeOverlays is not null)
        {
            var c = _cardEntry;
            _cardEntry = null;
            _activeOverlays.Close(c, OverlayDismissReason.Programmatic);
        }
        if (_maskEntry is not null && _activeOverlays is not null)
        {
            var m = _maskEntry;
            _maskEntry = null;
            SpotlightPathNode = NodeId.None;
            _activeOverlays.Close(m, OverlayDismissReason.Programmatic);
        }
    }

    private static VectorPath BuildSpotlightCutoutPath(LayoutRect vp, LayoutRect hole, float pad, bool includeHole)
    {
        var b = new VectorPathBuilder(12);
        // Outer viewport rectangle
        b.MoveTo(0f, 0f).LineTo(vp.Width, 0f).LineTo(vp.Width, vp.Height).LineTo(0f, vp.Height).Close();

        if (includeHole && hole.Width > 0f && hole.Height > 0f)
        {
            var x0 = MathF.Max(0f, hole.X - pad);
            var y0 = MathF.Max(0f, hole.Y - pad);
            var x1 = MathF.Min(vp.Width, hole.Right + pad);
            var y1 = MathF.Min(vp.Height, hole.Bottom + pad);
            b.MoveTo(x0, y0).LineTo(x1, y0).LineTo(x1, y1).LineTo(x0, y1).Close();
        }
        return b.Build();
    }
}
