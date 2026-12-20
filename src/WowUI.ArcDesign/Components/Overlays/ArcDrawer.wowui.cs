using WowUI.Controls;
using WowUI.Core;
using WowUI.Layout;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.ArcDesign;

/// <summary>Viewport edge from which <see cref="ArcDrawer"/> slides in.</summary>
public enum ArcDrawerPlacement : byte
{
    Left = 0,
    Right = 1,
    Top = 2,
    Bottom = 3
}

/// <summary>
/// Arc Design edge slide-out drawer (<c>ArcDrawer.wowui</c> + <c>ArcDrawer.wowui.cs</c>) mounted via
/// <see cref="PortalOverlayManager"/> on any of the four viewport edges with backdrop scrim, scrollable body,
/// Escape/mask close, and default + footer slots.
/// </summary>
public partial class ArcDrawer
{
    private static readonly ushort ClsPanel = CssAtomRegistry.Intern("arc-drawer-panel");
    private static readonly ushort ClsHeader = CssAtomRegistry.Intern("arc-drawer-header");
    private static readonly ushort ClsTitle = CssAtomRegistry.Intern("arc-drawer-title");
    private static readonly ushort ClsClose = CssAtomRegistry.Intern("arc-drawer-close");
    private static readonly ushort ClsDivider = CssAtomRegistry.Intern("arc-drawer-divider");
    private static readonly ushort ClsBody = CssAtomRegistry.Intern("arc-drawer-body");
    private static readonly ushort ClsFooter = CssAtomRegistry.Intern("arc-drawer-footer");

    private PortalOverlayManager? _overlayManager;
    private PortalOverlayManager? _activeOverlays;
    private NodeId _ownedPortalRoot = NodeId.None;
    private OverlayEntry? _openEntry;
    private ColorRgba _scrimBg = ArcNeutralColors.Light.Scrim;
    private bool _closingInternally;

    /// <summary>Optional external <see cref="PortalOverlayManager"/>; creates an isolated fallback host when unset.</summary>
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

    /// <summary>Optional explicit viewport bounds; auto-resolved from arena root when unset.</summary>
    public LayoutRect ViewportRect { get; set; }

    /// <summary>Whether pressing Escape closes this drawer (default <see langword="true"/>).</summary>
    public bool Keyboard { get; set; } = true;

    /// <summary>Optional callback raised whenever open state changes.</summary>
    public Action<bool>? OnOpenChange { get; set; }

    /// <summary>Optional custom footer slot synchronized with <c>slot="footer"</c>.</summary>
    public WowSlot? FooterSlot
    {
        get => GetSlot("footer");
        set => SetSlot("footer", value);
    }

    /// <summary>Active portal overlay entry while open, or <see langword="null"/>.</summary>
    public OverlayEntry? ActiveOverlay => _openEntry;

    /// <summary>Mounted drawer surface node while open, or <see cref="NodeId.None"/>.</summary>
    public NodeId DrawerNode { get; private set; } = NodeId.None;

    /// <summary>Scrollable drawer body node while open, or <see cref="NodeId.None"/>.</summary>
    public NodeId BodyNode { get; private set; } = NodeId.None;

    /// <summary>Drawer close button node while open, or <see cref="NodeId.None"/>.</summary>
    public NodeId CloseButtonNode { get; private set; } = NodeId.None;

    /// <summary>Programmatically opens or closes the drawer.</summary>
    public void SetOpen(bool open)
    {
        var prev = Open;
        Open = open;
        if (prev != open)
        {
            OnOpenChange?.Invoke(open);
        }
    }

    /// <summary>Closes the drawer and invokes <see cref="OnClose"/>.</summary>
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
            _ownedPortalRoot = arena.CreateNode(ElementTag.Portal, "arc-drawer-portal");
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
        var token = ArcOverlayToken.FromGlobal(in global);
        _scrimBg = token.ScrimBg;
        ActiveStyleSheet = RegisterGeneratedStyleSheet(arena, in theme, in token, cache, patchHash);

        if (_openEntry is { IsOpen: true } entry)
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
        if (_openEntry is { IsOpen: true } || MountedArena is not { } arena || _activeOverlays is null)
        {
            return;
        }

        var theme = CurrentTheme;
        var global = ResolveArcToken(in theme, ResolveActiveConfigProvider(), out _);
        var token = ArcOverlayToken.FromGlobal(in global);
        _scrimBg = token.ScrimBg;
        var cache = ResolveStyleCache();
        var scopeId = StyleKey.ScopeId;
        var locale = AmbientLocale;
        var extent = float.IsFinite(SizePx) && SizePx > 0f ? SizePx : 380f;

        var options = new OverlayOptions
        {
            Kind = OverlayKind.Drawer,
            DebugName = "ArcDrawerPortal",
            ShowBackdrop = true,
            BackdropColor = _scrimBg,
            DismissOnClickOutside = MaskClosable,
            DismissOnEscape = Keyboard,
            BlockUnderlyingPointerEvents = true,
            RestoreFocusOnClose = true,
            AutoFocusFirstTabbable = true,
            OnClosed = (entry, reason) =>
            {
                if (ReferenceEquals(_openEntry, entry))
                {
                    _openEntry = null;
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

        _openEntry = _activeOverlays.Open(options, (ref ComponentMountContext c, NodeId host, NodeId before, ref DisposableBag d) =>
        {
            ref var hostExt = ref LayoutStyleTable.Edit(arena, host);
            hostExt.Position = PositionType.Fixed;
            switch (Placement)
            {
                case ArcDrawerPlacement.Left:
                    hostExt.InsetLeft = LayoutLength.Px(0f);
                    hostExt.InsetTop = LayoutLength.Px(0f);
                    hostExt.InsetBottom = LayoutLength.Px(0f);
                    hostExt.Width = LayoutLength.Px(extent);
                    break;
                case ArcDrawerPlacement.Top:
                    hostExt.InsetLeft = LayoutLength.Px(0f);
                    hostExt.InsetRight = LayoutLength.Px(0f);
                    hostExt.InsetTop = LayoutLength.Px(0f);
                    hostExt.Height = LayoutLength.Px(extent);
                    break;
                case ArcDrawerPlacement.Bottom:
                    hostExt.InsetLeft = LayoutLength.Px(0f);
                    hostExt.InsetRight = LayoutLength.Px(0f);
                    hostExt.InsetBottom = LayoutLength.Px(0f);
                    hostExt.Height = LayoutLength.Px(extent);
                    break;
                default:
                    hostExt.InsetRight = LayoutLength.Px(0f);
                    hostExt.InsetTop = LayoutLength.Px(0f);
                    hostExt.InsetBottom = LayoutLength.Px(0f);
                    hostExt.Width = LayoutLength.Px(extent);
                    break;
            }

            var panel = c.CreateElement(ElementTag.Div, "arc-drawer-panel");
            StyleResolver.SetNodeScope(arena, panel, scopeId);
            arena.ToggleClass(panel, ClsPanel, true);
            c.AttachChild(host, panel, before);
            DrawerNode = panel;

            SemanticsTree.SetSemantics(
                arena,
                panel,
                role: AriaRole ?? SemanticsRole.Dialog,
                name: AriaLabel ?? (!string.IsNullOrEmpty(Title) ? Title : "Drawer"),
                helpText: AriaHelpText);

            if (!string.IsNullOrEmpty(Title) || Closable)
            {
                var header = c.CreateElement(ElementTag.Div, "arc-drawer-header");
                StyleResolver.SetNodeScope(arena, header, scopeId);
                arena.ToggleClass(header, ClsHeader, true);
                arena.AppendChild(panel, header);

                var titleNode = c.CreateText(header, Title, "arc-drawer-title");
                StyleResolver.SetNodeScope(arena, titleNode, scopeId);
                arena.ToggleClass(titleNode, ClsTitle, true);

                if (Closable)
                {
                    var closeBtn = c.CreateElement(ElementTag.Button, "arc-drawer-close");
                    StyleResolver.SetNodeScope(arena, closeBtn, scopeId);
                    arena.ToggleClass(closeBtn, ClsClose, true);
                    arena.SetTabIndex(closeBtn, 0);
                    arena.AppendChild(header, closeBtn);
                    CloseButtonNode = closeBtn;
                    SemanticsTree.SetSemantics(arena, closeBtn, role: SemanticsRole.Button, name: locale.CloseText, isFocusable: true);

                    var closeIcon = new ArcIcon { Name = ArcIconName.X, Size = 15f };
                    c.MountChild(closeIcon, closeBtn, ref d);
                    closeIcon.ApplyTheme(arena, in theme, cache);

                    void HandleCloseClick(RoutedEvent _) => Close();
                    arena.AddEventListener(closeBtn, EventKind.Click, HandleCloseClick);
                    d.Add(new ActionDisposable(() =>
                    {
                        if (arena.IsAlive(closeBtn)) arena.RemoveEventListener(closeBtn, EventKind.Click, HandleCloseClick);
                    }));
                }

                var divider = c.CreateElement(ElementTag.Div, "arc-drawer-divider");
                StyleResolver.SetNodeScope(arena, divider, scopeId);
                arena.ToggleClass(divider, ClsDivider, true);
                arena.AppendChild(panel, divider);
            }

            var body = c.CreateElement(ElementTag.ScrollView, "arc-drawer-body");
            StyleResolver.SetNodeScope(arena, body, scopeId);
            arena.ToggleClass(body, ClsBody, true);
            arena.AppendChild(panel, body);
            BodyNode = body;

            var scroller = new ScrollViewController(arena, body, ScrollPhysicsProfile.DesktopSmooth, OverflowMode.Hidden, OverflowMode.Scroll, attachWheelListener: false);
            d.Add(scroller);
            void OnBodyWheel(RoutedEvent evt)
            {
                if (evt.DeltaY == 0f) return;
                scroller.ScrollTo(0f, scroller.ScrollOffsetY + evt.DeltaY, animated: false);
                evt.StopPropagation();
            }
            arena.AddEventListener(body, EventKind.Scroll, OnBodyWheel);
            d.Add(new ActionDisposable(() =>
            {
                if (arena.IsAlive(body)) arena.RemoveEventListener(body, EventKind.Scroll, OnBodyWheel);
            }));

            if (HasSlot())
            {
                var bodyCtx = c.ForChildContainer();
                MountSlot(ref bodyCtx, body, ref d);
            }

            if (HasSlot("footer"))
            {
                var footerDivider = c.CreateElement(ElementTag.Div, "arc-drawer-divider");
                StyleResolver.SetNodeScope(arena, footerDivider, scopeId);
                arena.ToggleClass(footerDivider, ClsDivider, true);
                arena.AppendChild(panel, footerDivider);

                var footer = c.CreateElement(ElementTag.Div, "arc-drawer-footer");
                StyleResolver.SetNodeScope(arena, footer, scopeId);
                arena.ToggleClass(footer, ClsFooter, true);
                arena.AppendChild(panel, footer);

                var footerCtx = c.ForChildContainer();
                MountSlot("footer", ref footerCtx, footer, ref d);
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
        ClearHandles();
    }

    private void ClearHandles()
    {
        DrawerNode = NodeId.None;
        BodyNode = NodeId.None;
        CloseButtonNode = NodeId.None;
    }
}
