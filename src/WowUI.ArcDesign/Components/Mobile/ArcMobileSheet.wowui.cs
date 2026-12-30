using WowUI.Controls;
using WowUI.Core;
using WowUI.Layout;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.ArcDesign;

/// <summary>
/// Touch-first modal bottom sheet (<c>ArcMobileSheet.wowui</c> + <c>ArcMobileSheet.wowui.cs</c>)
/// featuring a centered drag-handle pill with swipe-down-to-dismiss gesture, 44px touch header/close target,
/// iOS rubber-band scrollable content slot, backdrop scrim, and <see cref="PortalOverlayManager"/> integration.
/// </summary>
public partial class ArcMobileSheet
{
    private const float DragDismissThresholdPx = 56f;

    private static readonly ushort ClsSurface = CssAtomRegistry.Intern("arc-mobile-sheet-surface");
    private static readonly ushort ClsHandleBar = CssAtomRegistry.Intern("arc-mobile-sheet-handle-bar");
    private static readonly ushort ClsHandlePill = CssAtomRegistry.Intern("arc-mobile-sheet-handle-pill");
    private static readonly ushort ClsHeader = CssAtomRegistry.Intern("arc-mobile-sheet-header");
    private static readonly ushort ClsTitle = CssAtomRegistry.Intern("arc-mobile-sheet-title");
    private static readonly ushort ClsClose = CssAtomRegistry.Intern("arc-mobile-sheet-close");
    private static readonly ushort ClsDivider = CssAtomRegistry.Intern("arc-mobile-sheet-divider");
    private static readonly ushort ClsBody = CssAtomRegistry.Intern("arc-mobile-sheet-body");
    private PortalOverlayManager? _activeOverlays;
    private NodeId _ownedPortalRoot = NodeId.None;
    private ColorRgba _scrimBg = ArcNeutralColors.Light.Scrim;
    private bool _closingInternally;
    private bool _dragging;
    private float _dragStartY;
    private float _dragOffsetY;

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

    /// <summary>Optional callback raised whenever open state changes.</summary>
    public Action<bool>? OnOpenChange { get; set; }

    /// <summary>Active portal overlay entry while open, or <see langword="null"/>.</summary>
    public OverlayEntry? ActiveOverlay { get; private set; }

    /// <summary>Mounted bottom-sheet surface node while open, or <see cref="NodeId.None"/>.</summary>
    public NodeId SheetNode { get; private set; } = NodeId.None;

    /// <summary>Drag-handle bar node while open and <see cref="ShowHandle"/> is true, or <see cref="NodeId.None"/>.</summary>
    public NodeId HandleNode { get; private set; } = NodeId.None;

    /// <summary>Scrollable body node while open, or <see cref="NodeId.None"/>.</summary>
    public NodeId BodyNode { get; private set; } = NodeId.None;

    /// <summary>Programmatically opens or closes the mobile bottom sheet.</summary>
    public void SetOpen(bool open)
    {
        var prev = Open;
        Open = open;
        if (prev != open)
        {
            OnOpenChange?.Invoke(open);
        }
    }

    /// <summary>Dismisses the mobile bottom sheet and raises <see cref="OnClose"/>.</summary>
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
            _ownedPortalRoot = arena.CreateNode(ElementTag.Portal, "arc-mobile-sheet-portal");
            arena.AppendChild(rootNode, _ownedPortalRoot);
            _activeOverlays = new PortalOverlayManager(arena, _ownedPortalRoot);
        }

        var scheduler = ReactiveScheduler.Current;
        disposables.Add(new ReactiveEffect(() =>
        {
            var isOpen = Open;
            if (!arena.IsAlive(rootNode)) return;
            if (isOpen) OpenOverlayCore();
            else CloseOverlayCore();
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
            if (!SheetNode.IsNone && arena.IsAlive(SheetNode))
            {
                ApplyExtendedLayoutTree(arena, SheetNode, in token);
                ref var sheetExt = ref LayoutStyleTable.Edit(arena, SheetNode);
                sheetExt.Width = LayoutLength.Percent(100f);
                sheetExt.Height = LayoutLength.Percent(100f);
                StyleResolver.ResolveTree(arena, SheetNode);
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
        var targetH = float.IsFinite(HeightPx) && HeightPx > 0f ? HeightPx : 360f;

        var options = new OverlayOptions
        {
            Kind = OverlayKind.Drawer,
            DebugName = "ArcMobileSheetPortal",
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
            hostExt.InsetLeft = LayoutLength.Px(0f);
            hostExt.InsetRight = LayoutLength.Px(0f);
            hostExt.InsetBottom = LayoutLength.Px(0f);
            hostExt.Height = LayoutLength.Px(targetH);

            var sheet = c.CreateElement(ElementTag.Div, "arc-mobile-sheet-surface");
            StyleResolver.SetNodeScope(arena, sheet, scopeId);
            arena.ToggleClass(sheet, ClsSurface, true);
            c.AttachChild(host, sheet, before);
            SheetNode = sheet;

            SemanticsTree.SetSemantics(
                arena,
                sheet,
                role: AriaRole ?? SemanticsRole.Dialog,
                name: AriaLabel ?? (!string.IsNullOrEmpty(Title) ? Title : "Mobile bottom sheet"),
                helpText: AriaHelpText);

            if (ShowHandle)
            {
                var handleBar = c.CreateElement(ElementTag.Div, "arc-mobile-sheet-handle-bar");
                StyleResolver.SetNodeScope(arena, handleBar, scopeId);
                arena.ToggleClass(handleBar, ClsHandleBar, true);
                arena.AppendChild(sheet, handleBar);
                HandleNode = handleBar;

                var pill = c.CreateElement(ElementTag.Div, "arc-mobile-sheet-handle-pill");
                StyleResolver.SetNodeScope(arena, pill, scopeId);
                arena.ToggleClass(pill, ClsHandlePill, true);
                arena.AppendChild(handleBar, pill);

                var capturedPointerId = -1;

                void ReleaseHandleCapture()
                {
                    var pointerId = capturedPointerId;
                    capturedPointerId = -1;
                    if (pointerId >= 0 && arena.IsAlive(handleBar))
                    {
                        arena.ReleasePointerCapture(handleBar, pointerId);
                    }
                }

                void OnHandleDown(RoutedEvent evt)
                {
                    if (!Dismissible) return;
                    _dragging = true;
                    _dragStartY = evt.PointerY;
                    _dragOffsetY = 0f;
                    capturedPointerId = evt.PointerId;
                    arena.SetPointerCapture(handleBar, evt.PointerId);
                    evt.StopPropagation();
                }

                void OnHandleMove(RoutedEvent evt)
                {
                    if (!_dragging || !Dismissible) return;
                    _dragOffsetY = MathF.Max(0f, evt.PointerY - _dragStartY);
                    StyleResolver.SetInlineTransform(arena, sheet, 0f, _dragOffsetY, 1f);
                }

                void OnHandleUp(RoutedEvent _)
                {
                    if (!_dragging) return;
                    // Read the distance first: releasing capture synchronously raises LostPointerCapture, whose cancel path resets it.
                    var dragged = _dragOffsetY;
                    _dragging = false;
                    _dragOffsetY = 0f;
                    ReleaseHandleCapture();
                    if (Dismissible && dragged >= DragDismissThresholdPx)
                    {
                        Close();
                    }
                    else if (arena.IsAlive(sheet))
                    {
                        StyleResolver.SetInlineTransform(arena, sheet, 0f, 0f, 1f);
                    }
                }

                void OnHandleCancel(RoutedEvent _)
                {
                    if (!_dragging) return;
                    _dragging = false;
                    _dragOffsetY = 0f;
                    ReleaseHandleCapture();
                    if (arena.IsAlive(sheet))
                    {
                        StyleResolver.SetInlineTransform(arena, sheet, 0f, 0f, 1f);
                    }
                }

                arena.AddEventListener(handleBar, EventKind.PointerDown, OnHandleDown);
                arena.AddEventListener(handleBar, EventKind.PointerMove, OnHandleMove);
                arena.AddEventListener(handleBar, EventKind.PointerUp, OnHandleUp);
                arena.AddEventListener(handleBar, EventKind.PointerCancel, OnHandleCancel);
                arena.AddEventListener(handleBar, EventKind.LostPointerCapture, OnHandleCancel);
                d.Add(new ActionDisposable(() =>
                {
                    ReleaseHandleCapture();
                    _dragging = false;
                    _dragOffsetY = 0f;
                    if (arena.IsAlive(handleBar))
                    {
                        arena.RemoveEventListener(handleBar, EventKind.PointerDown, OnHandleDown);
                        arena.RemoveEventListener(handleBar, EventKind.PointerMove, OnHandleMove);
                        arena.RemoveEventListener(handleBar, EventKind.PointerUp, OnHandleUp);
                        arena.RemoveEventListener(handleBar, EventKind.PointerCancel, OnHandleCancel);
                        arena.RemoveEventListener(handleBar, EventKind.LostPointerCapture, OnHandleCancel);
                    }
                }));
            }

            if (!string.IsNullOrEmpty(Title) || Dismissible)
            {
                var header = c.CreateElement(ElementTag.Div, "arc-mobile-sheet-header");
                StyleResolver.SetNodeScope(arena, header, scopeId);
                arena.ToggleClass(header, ClsHeader, true);
                arena.AppendChild(sheet, header);

                var titleNode = c.CreateText(header, Title, "arc-mobile-sheet-title");
                StyleResolver.SetNodeScope(arena, titleNode, scopeId);
                arena.ToggleClass(titleNode, ClsTitle, true);

                if (Dismissible)
                {
                    var closeBtn = c.CreateElement(ElementTag.Button, "arc-mobile-sheet-close");
                    StyleResolver.SetNodeScope(arena, closeBtn, scopeId);
                    arena.ToggleClass(closeBtn, ClsClose, true);
                    arena.SetTabIndex(closeBtn, 0);
                    arena.AppendChild(header, closeBtn);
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

                var divider = c.CreateElement(ElementTag.Div, "arc-mobile-sheet-divider");
                StyleResolver.SetNodeScope(arena, divider, scopeId);
                arena.ToggleClass(divider, ClsDivider, true);
                arena.AppendChild(sheet, divider);
            }

            var body = c.CreateElement(ElementTag.ScrollView, "arc-mobile-sheet-body");
            StyleResolver.SetNodeScope(arena, body, scopeId);
            arena.ToggleClass(body, ClsBody, true);
            arena.AppendChild(sheet, body);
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

            ApplyExtendedLayoutTree(arena, sheet, in token);
            ref var sheetExt = ref LayoutStyleTable.Edit(arena, sheet);
            sheetExt.Width = LayoutLength.Percent(100f);
            sheetExt.Height = LayoutLength.Percent(100f);
            StyleResolver.ResolveTree(arena, sheet);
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
        _dragOffsetY = 0f;
        SheetNode = NodeId.None;
        HandleNode = NodeId.None;
        BodyNode = NodeId.None;
    }
}
