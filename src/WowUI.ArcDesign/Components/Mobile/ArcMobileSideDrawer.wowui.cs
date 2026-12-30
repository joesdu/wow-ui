using WowUI.Controls;
using WowUI.Core;
using WowUI.Layout;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.ArcDesign;

/// <summary>
/// Touch-first left/right slide-over mobile navigation drawer (<c>ArcMobileSideDrawer.wowui</c> + <c>ArcMobileSideDrawer.wowui.cs</c>)
/// with backdrop scrim, edge swipe-to-dismiss gesture, 44px touch close target, iOS rubber-band scrollable slot body,
/// and <see cref="PortalOverlayManager"/> integration.
/// </summary>
public partial class ArcMobileSideDrawer
{
    private const float SwipeDismissThresholdPx = 56f;

    private static readonly ushort ClsPanel = CssAtomRegistry.Intern("arc-mobile-drawer-panel");
    private static readonly ushort ClsHeader = CssAtomRegistry.Intern("arc-mobile-drawer-header");
    private static readonly ushort ClsTitle = CssAtomRegistry.Intern("arc-mobile-drawer-title");
    private static readonly ushort ClsClose = CssAtomRegistry.Intern("arc-mobile-drawer-close");
    private static readonly ushort ClsDivider = CssAtomRegistry.Intern("arc-mobile-drawer-divider");
    private static readonly ushort ClsBody = CssAtomRegistry.Intern("arc-mobile-drawer-body");
    private PortalOverlayManager? _activeOverlays;
    private NodeId _ownedPortalRoot = NodeId.None;
    private ColorRgba _scrimBg = ArcNeutralColors.Light.Scrim;
    private bool _closingInternally;
    private bool _dragging;
    private float _dragStartX;
    private float _dragOffsetX;

    /// <summary>Optional external <see cref="PortalOverlayManager"/>; creates an isolated fallback host when unset.</summary>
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

    /// <summary>Optional explicit viewport bounds; auto-resolved from arena root when unset.</summary>
    public LayoutRect ViewportRect { get; set; }

    /// <summary>Whether backdrop tap, Escape, and edge swipe dismiss this drawer (default <see langword="true"/>).</summary>
    public bool Dismissible { get; set; } = true;

    /// <summary>Optional callback raised whenever open state changes.</summary>
    public Action<bool>? OnOpenChange { get; set; }

    /// <summary>Active portal overlay entry while open, or <see langword="null"/>.</summary>
    public OverlayEntry? ActiveOverlay { get; private set; }

    /// <summary>Mounted drawer panel node while open, or <see cref="NodeId.None"/>.</summary>
    public NodeId DrawerNode { get; private set; } = NodeId.None;

    /// <summary>Scrollable drawer body node while open, or <see cref="NodeId.None"/>.</summary>
    public NodeId BodyNode { get; private set; } = NodeId.None;

    /// <summary>Drawer close button node while open, or <see cref="NodeId.None"/>.</summary>
    public NodeId CloseButtonNode { get; private set; } = NodeId.None;

    /// <summary>Programmatically opens or closes the mobile side drawer.</summary>
    public void SetOpen(bool open)
    {
        var prev = Open;
        Open = open;
        if (prev != open)
        {
            OnOpenChange?.Invoke(open);
        }
    }

    /// <summary>Closes the side drawer and invokes <see cref="OnClose"/>.</summary>
    public void Close()
    {
        CloseOverlayCore();
        var wasOpen = Open;
        Open = false;
        OnClose?.Invoke();
        if (wasOpen)
        {
            OnOpenChange?.Invoke(false);
        }
    }

    partial void OnBuilding(ref ComponentMountContext ctx, ref DisposableBag disposables)
    {
        AttachArena(ctx.Arena);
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
            _ownedPortalRoot = arena.CreateNode(ElementTag.Portal, "arc-mobile-drawer-portal");
            arena.AppendChild(rootNode, _ownedPortalRoot);
            _activeOverlays = new PortalOverlayManager(arena, _ownedPortalRoot);
        }

        var scheduler = ReactiveScheduler.Current;
        disposables.Add(new ReactiveEffect(() =>
        {
            var isOpen = Open;
            _ = FromRight;
            _ = WidthPx;
            if (!arena.IsAlive(rootNode)) return;
            CloseOverlayCore();
            if (isOpen) OpenOverlayCore();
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

        BindConfigThemeIfPresent(arena, rootNode, ref disposables);
    }

    protected override void RegisterOwnStyleSheet(
        NodeArena arena,
        in ResolvedTheme theme,
        StyleSheetCache cache,
        ArcConfigProvider? config)
    {
        var global = ResolveArcToken(in theme, config, out var patchHash);
        var token = ArcMobileToken.FromGlobal(in global);
        _scrimBg = token.Scrim;
        ActiveStyleSheet = RegisterGeneratedStyleSheet(arena, in theme, in token, cache, patchHash);

        if (ActiveOverlay is { IsOpen: true } entry)
        {
            if (!entry.BackdropNode.IsNone && arena.IsAlive(entry.BackdropNode))
            {
                arena.GetVisualStyle(entry.BackdropNode).BackgroundRgba = _scrimBg.Packed;
                arena.MarkDirty(entry.BackdropNode, DirtyFlags.Paint);
            }
            if (!DrawerNode.IsNone && arena.IsAlive(DrawerNode))
            {
                ApplyExtendedLayoutTree(arena, DrawerNode, in token);
                ref var panelExt = ref LayoutStyleTable.Edit(arena, DrawerNode);
                panelExt.Width = LayoutLength.Percent(100f);
                panelExt.Height = LayoutLength.Percent(100f);
                StyleResolver.ResolveTree(arena, DrawerNode);
            }
        }
    }

    private void OpenOverlayCore()
    {
        if (ActiveOverlay is { IsOpen: true } || MountedArena is not { } arena || _activeOverlays is null)
        {
            return;
        }

        var theme = CurrentTheme;
        var global = ResolveArcToken(in theme, ResolveActiveConfigProvider(), out _);
        var token = ArcMobileToken.FromGlobal(in global);
        _scrimBg = token.Scrim;
        var cache = ResolveStyleCache();
        var scopeId = StyleKey.ScopeId;
        var locale = AmbientLocale;
        var targetW = float.IsFinite(WidthPx) && WidthPx > 0f ? WidthPx : 300f;
        var isRight = FromRight;

        var options = new OverlayOptions
        {
            Kind = OverlayKind.Drawer,
            DebugName = "ArcMobileSideDrawerPortal",
            ShowBackdrop = true,
            BackdropColor = _scrimBg,
            DismissOnClickOutside = Dismissible,
            DismissOnEscape = Dismissible,
            BlockUnderlyingPointerEvents = true,
            RestoreFocusOnClose = true,
            AutoFocusFirstTabbable = true,
            OnClosed = (entry, reason) =>
            {
                if (ReferenceEquals(ActiveOverlay, entry))
                {
                    ActiveOverlay = null;
                    ClearHandles();
                }

                if (!_closingInternally && reason != OverlayDismissReason.Programmatic && reason != OverlayDismissReason.OverlayLayerDisposed)
                {
                    Open = false;
                    OnClose?.Invoke();
                    OnOpenChange?.Invoke(false);
                }
            }
        };

        ActiveOverlay = _activeOverlays.Open(options, (ref ComponentMountContext c, NodeId host, NodeId before, ref DisposableBag d) =>
        {
            ref var hostExt = ref LayoutStyleTable.Edit(arena, host);
            hostExt.Position = PositionType.Fixed;
            hostExt.InsetTop = LayoutLength.Px(0f);
            hostExt.InsetBottom = LayoutLength.Px(0f);
            if (isRight) hostExt.InsetRight = LayoutLength.Px(0f);
            else hostExt.InsetLeft = LayoutLength.Px(0f);
            hostExt.Width = LayoutLength.Px(targetW);

            var panel = c.CreateElement(ElementTag.Div, "arc-mobile-drawer-panel");
            StyleResolver.SetNodeScope(arena, panel, scopeId);
            arena.ToggleClass(panel, ClsPanel, true);
            c.AttachChild(host, panel, before);
            DrawerNode = panel;

            SemanticsTree.SetSemantics(
                arena,
                panel,
                role: AriaRole ?? SemanticsRole.Dialog,
                name: AriaLabel ?? (!string.IsNullOrEmpty(Title) ? Title : "Navigation drawer"),
                helpText: AriaHelpText);

            var capturedPointerId = -1;

            void ReleasePanelCapture()
            {
                var pointerId = capturedPointerId;
                capturedPointerId = -1;
                if (pointerId >= 0 && arena.IsAlive(panel))
                {
                    arena.ReleasePointerCapture(panel, pointerId);
                }
            }

            void OnPanelDown(RoutedEvent evt)
            {
                if (!Dismissible) return;
                var cur = evt.Target;
                while (!cur.IsNone && cur != panel && arena.IsAlive(cur))
                {
                    if (arena.GetTag(cur) is ElementTag.Button or ElementTag.Input)
                    {
                        return;
                    }
                    cur = arena.GetTopology(cur).Parent;
                }
                _dragging = true;
                _dragStartX = evt.PointerX;
                _dragOffsetX = 0f;
            }

            void OnPanelMove(RoutedEvent evt)
            {
                if (!_dragging || !Dismissible) return;
                var delta = evt.PointerX - _dragStartX;
                if (capturedPointerId < 0 && MathF.Abs(delta) >= 4f && arena.IsAlive(panel))
                {
                    capturedPointerId = evt.PointerId;
                    arena.SetPointerCapture(panel, evt.PointerId);
                }
                _dragOffsetX = isRight ? MathF.Max(0f, delta) : MathF.Min(0f, delta);
                StyleResolver.SetInlineTransform(arena, panel, _dragOffsetX, 0f, 1f);
            }

            void OnPanelUp(RoutedEvent _)
            {
                if (!_dragging) return;
                // Read the distance first: releasing capture synchronously raises LostPointerCapture, whose cancel path resets it.
                var dragged = MathF.Abs(_dragOffsetX);
                _dragging = false;
                _dragOffsetX = 0f;
                ReleasePanelCapture();
                if (Dismissible && dragged >= SwipeDismissThresholdPx)
                {
                    Close();
                }
                else if (arena.IsAlive(panel))
                {
                    StyleResolver.SetInlineTransform(arena, panel, 0f, 0f, 1f);
                }
            }

            void OnPanelCancel(RoutedEvent _)
            {
                if (!_dragging) return;
                _dragging = false;
                _dragOffsetX = 0f;
                ReleasePanelCapture();
                if (arena.IsAlive(panel))
                {
                    StyleResolver.SetInlineTransform(arena, panel, 0f, 0f, 1f);
                }
            }

            arena.AddEventListener(panel, EventKind.PointerDown, OnPanelDown);
            arena.AddEventListener(panel, EventKind.PointerMove, OnPanelMove);
            arena.AddEventListener(panel, EventKind.PointerUp, OnPanelUp);
            arena.AddEventListener(panel, EventKind.PointerCancel, OnPanelCancel);
            arena.AddEventListener(panel, EventKind.LostPointerCapture, OnPanelCancel);
            d.Add(new ActionDisposable(() =>
            {
                ReleasePanelCapture();
                _dragging = false;
                _dragOffsetX = 0f;
                if (arena.IsAlive(panel))
                {
                    arena.RemoveEventListener(panel, EventKind.PointerDown, OnPanelDown);
                    arena.RemoveEventListener(panel, EventKind.PointerMove, OnPanelMove);
                    arena.RemoveEventListener(panel, EventKind.PointerUp, OnPanelUp);
                    arena.RemoveEventListener(panel, EventKind.PointerCancel, OnPanelCancel);
                    arena.RemoveEventListener(panel, EventKind.LostPointerCapture, OnPanelCancel);
                }
            }));

            var header = c.CreateElement(ElementTag.Div, "arc-mobile-drawer-header");
            StyleResolver.SetNodeScope(arena, header, scopeId);
            arena.ToggleClass(header, ClsHeader, true);
            arena.AppendChild(panel, header);

            var titleNode = c.CreateText(header, Title, "arc-mobile-drawer-title");
            StyleResolver.SetNodeScope(arena, titleNode, scopeId);
            arena.ToggleClass(titleNode, ClsTitle, true);

            if (Dismissible)
            {
                var closeBtn = c.CreateElement(ElementTag.Button, "arc-mobile-drawer-close");
                StyleResolver.SetNodeScope(arena, closeBtn, scopeId);
                arena.ToggleClass(closeBtn, ClsClose, true);
                arena.SetTabIndex(closeBtn, 0);
                arena.AppendChild(header, closeBtn);
                CloseButtonNode = closeBtn;
                SemanticsTree.SetSemantics(arena, closeBtn, role: SemanticsRole.Button, name: locale.CloseText, isFocusable: true);

                var closeIcon = new ArcIcon { Name = ArcIconName.X, Size = 18f };
                c.MountChild(closeIcon, closeBtn, ref d);
                closeIcon.ApplyTheme(arena, in theme, cache);

                void HandleCloseClick(RoutedEvent _) => Close();
                arena.AddEventListener(closeBtn, EventKind.Click, HandleCloseClick);
                d.Add(new ActionDisposable(() =>
                {
                    if (arena.IsAlive(closeBtn)) arena.RemoveEventListener(closeBtn, EventKind.Click, HandleCloseClick);
                }));
            }

            var divider = c.CreateElement(ElementTag.Div, "arc-mobile-drawer-divider");
            StyleResolver.SetNodeScope(arena, divider, scopeId);
            arena.ToggleClass(divider, ClsDivider, true);
            arena.AppendChild(panel, divider);

            var body = c.CreateElement(ElementTag.ScrollView, "arc-mobile-drawer-body");
            StyleResolver.SetNodeScope(arena, body, scopeId);
            arena.ToggleClass(body, ClsBody, true);
            arena.AppendChild(panel, body);
            BodyNode = body;

            var scroller = new ScrollViewController(
                arena,
                body,
                ScrollPhysicsProfile.IosRubberBand,
                OverflowMode.Hidden,
                OverflowMode.Scroll,
                attachWheelListener: false);
            d.Add(scroller);

            void OnBodyScroll(RoutedEvent evt)
            {
                if (evt.DeltaY == 0f) return;
                scroller.ScrollTo(0f, scroller.ScrollOffsetY + evt.DeltaY, animated: false);
                evt.StopPropagation();
            }

            arena.AddEventListener(body, EventKind.Scroll, OnBodyScroll);
            d.Add(new ActionDisposable(() =>
            {
                if (arena.IsAlive(body)) arena.RemoveEventListener(body, EventKind.Scroll, OnBodyScroll);
            }));

            if (HasSlot())
            {
                var bodyCtx = c.ForChildContainer();
                MountSlot(ref bodyCtx, body, ref d);
            }

            ApplyExtendedLayoutTree(arena, panel, in token);
            ref var panelExt = ref LayoutStyleTable.Edit(arena, panel);
            panelExt.Width = LayoutLength.Percent(100f);
            panelExt.Height = LayoutLength.Percent(100f);
            StyleResolver.ResolveTree(arena, panel);
            d.Add(new ActionDisposable(ClearHandles));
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
        ClearHandles();
    }

    private void ClearHandles()
    {
        _dragging = false;
        _dragOffsetX = 0f;
        DrawerNode = NodeId.None;
        BodyNode = NodeId.None;
        CloseButtonNode = NodeId.None;
    }
}
