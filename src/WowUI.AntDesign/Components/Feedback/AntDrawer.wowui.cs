using WowUI.Controls;
using WowUI.Core;
using WowUI.Layout;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.AntDesign;

/// <summary>Edge from which <see cref="AntDrawer"/> slides into the viewport.</summary>
public enum AntDrawerPlacement : byte
{
    Right = 0,
    Left = 1,
    Top = 2,
    Bottom = 3
}

/// <summary>Width/height preset for <see cref="AntDrawer"/>.</summary>
public enum AntDrawerSize : byte
{
    Default = 0, // 378px
    Large = 1    // 736px
}

/// <summary>
/// Ant Design v5 Drawer (<c>AntDrawer.wowui</c> + <c>AntDrawer.wowui.cs</c>)
/// sliding panel anchored to any of the 4 viewport edges via <see cref="PortalOverlayManager"/>
/// with backdrop dimming, Esc/mask close, focus restoration, and Header/Extra/Body/Footer slots.
/// </summary>
public partial class AntDrawer
{
    private PortalOverlayManager? _activeOverlays;
    private bool _ownsOverlayManager;
    private NodeId _ownedPortalRoot = NodeId.None;

    /// <summary>Optional external <see cref="PortalOverlayManager"/>; falls back to ambient or self-managed portal host.</summary>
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
                if (_ownsOverlayManager)
                {
                    _activeOverlays?.Dispose();
                    _ownsOverlayManager = false;
                }
                _activeOverlays = value;
                if (!_ownedPortalRoot.IsNone && arena.IsAlive(_ownedPortalRoot))
                {
                    arena.DestroySubtree(_ownedPortalRoot);
                    _ownedPortalRoot = NodeId.None;
                }
            }
        }
    }

    /// <summary>Viewport bounds used to compute the edge-anchored drawer rect (auto-detected from live root bounds when unset).</summary>
    public LayoutRect ViewportRect { get; set; }

    /// <summary>Active portal entry while open, or <see langword="null"/> when closed.</summary>
    public OverlayEntry? ActiveOverlay { get; private set; }

    /// <summary>Effective drawer pixel extent along its slide axis.</summary>
    public float EffectiveExtent
    {
        get
        {
            var defaultPx = Size == AntDrawerSize.Large ? 736f : 378f;
            return Placement is AntDrawerPlacement.Left or AntDrawerPlacement.Right
                ? (Width ?? defaultPx)
                : (Height ?? defaultPx);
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
            _ownsOverlayManager = false;
        }
        else if (PortalOverlayManager.TryGetForArena(arena) is { } ambientOverlays)
        {
            _activeOverlays = ambientOverlays;
            _ownsOverlayManager = false;
        }
        else
        {
            _ownedPortalRoot = arena.CreateNode(ElementTag.Portal, "ant-drawer-portal");
            arena.AppendChild(rootNode, _ownedPortalRoot);
            _activeOverlays = new PortalOverlayManager(arena, _ownedPortalRoot);
            _ownsOverlayManager = true;
        }

        var scheduler = ReactiveScheduler.Current;
        disposables.Add(new ReactiveEffect(() =>
        {
            var isOpen = Open;
            var mask = Mask;
            var maskClosable = MaskClosable;
            var keyboard = Keyboard;
            _ = Placement;
            _ = Size;
            _ = Width;
            _ = Height;
            if (!arena.IsAlive(rootNode)) return;
            if (isOpen)
            {
                OpenOverlayCore();
                if (ActiveOverlay is { IsOpen: true } entry)
                {
                    entry.DismissOnClickOutside = mask && maskClosable;
                    entry.DismissOnEscape = keyboard;
                    var rect = ComputeDrawerRect();
                    _activeOverlays?.SetOverlayRect(entry, rect);
                }
            }
            else
            {
                CloseOverlayCore();
            }
        }, scheduler));

        disposables.Add(new ActionDisposable(() =>
        {
            CloseOverlayCore();
            if (_ownsOverlayManager)
            {
                _activeOverlays?.Dispose();
                _ownsOverlayManager = false;
            }
            _activeOverlays = null;
            _ownedPortalRoot = NodeId.None;
        }));

        BindConfigThemeIfPresent(arena, rootNode, ref disposables);
    }

    protected override void RegisterOwnStyleSheet(NodeArena arena, in ResolvedTheme theme, StyleSheetCache cache, ConfigProvider? config)
    {
        var token = DrawerToken.FromAlias(theme.Alias);
        ActiveStyleSheet = RegisterGeneratedStyleSheet(arena, in theme, in token, cache, 0u);
        if (ActiveOverlay is { IsOpen: true } overlay && arena.IsAlive(overlay.ContentNode))
        {
            StyleResolver.ResolveTree(arena, overlay.ContentNode);
        }
    }

    private LayoutRect ComputeDrawerRect()
    {
        var vp = ResolveViewportRect(ViewportRect);
        var extent = EffectiveExtent;
        return Placement switch
        {
            AntDrawerPlacement.Left => new LayoutRect(vp.X, vp.Y, MathF.Min(extent, vp.Width), vp.Height),
            AntDrawerPlacement.Top => new LayoutRect(vp.X, vp.Y, vp.Width, MathF.Min(extent, vp.Height)),
            AntDrawerPlacement.Bottom => new LayoutRect(vp.X, vp.Y + MathF.Max(0f, vp.Height - extent), vp.Width, MathF.Min(extent, vp.Height)),
            _ => new LayoutRect(vp.X + MathF.Max(0f, vp.Width - extent), vp.Y, MathF.Min(extent, vp.Width), vp.Height)
        };
    }

    private void OpenOverlayCore()
    {
        if (ActiveOverlay is not null || MountedArena is not { } arena || _activeOverlays is null) return;

        var rect = ComputeDrawerRect();
        var clsContent = CssAtomRegistry.Intern("ant-drawer-content");
        var clsHeader = CssAtomRegistry.Intern("ant-drawer-header");
        var clsHeaderLeft = CssAtomRegistry.Intern("ant-drawer-header-left");
        var clsTitle = CssAtomRegistry.Intern("ant-drawer-title");
        var clsClose = CssAtomRegistry.Intern("ant-drawer-close");
        var clsBody = CssAtomRegistry.Intern("ant-drawer-body");
        var clsFooter = CssAtomRegistry.Intern("ant-drawer-footer");

        var options = new OverlayOptions
        {
            Kind = OverlayKind.Drawer,
            DebugName = "ant-drawer",
            ShowBackdrop = Mask,
            DismissOnClickOutside = Mask && MaskClosable,
            DismissOnEscape = Keyboard,
            BlockUnderlyingPointerEvents = Mask,
            RestoreFocusOnClose = true,
            InitialRect = rect,
            Width = rect.Width,
            Height = rect.Height,
            OnClosed = (_, reason) =>
            {
                ActiveOverlay = null;
                if (reason is not OverlayDismissReason.Programmatic and not OverlayDismissReason.OverlayLayerDisposed)
                {
                    Open = false;
                    OnClose?.Invoke();
                }
            }
        };

        ActiveOverlay = _activeOverlays.Open(options, (ref ComponentMountContext c, NodeId host, NodeId before, ref DisposableBag d) =>
        {
            var panel = c.CreateElement(ElementTag.Div, "ant-drawer-content");
            StyleResolver.SetNodeScope(arena, panel, StyleKey.ScopeId);
            arena.ToggleClass(panel, clsContent, true);
            ref var panelExt = ref LayoutStyleTable.Edit(arena, panel);
            panelExt.Width = LayoutLength.Px(rect.Width);
            panelExt.Height = LayoutLength.Px(rect.Height);
            c.AttachChild(host, panel, before);
            SemanticsTree.SetSemantics(
                arena,
                panel,
                role: AriaRole ?? SemanticsRole.Dialog,
                name: AriaLabel ?? (!string.IsNullOrEmpty(Title) ? Title : "Drawer"),
                helpText: AriaHelpText);

            if (Closable || !string.IsNullOrEmpty(Title) || HasSlot("extra"))
            {
                var header = c.CreateElement(ElementTag.Div, "ant-drawer-header");
                StyleResolver.SetNodeScope(arena, header, StyleKey.ScopeId);
                arena.ToggleClass(header, clsHeader, true);
                arena.AppendChild(panel, header);

                var left = c.CreateElement(ElementTag.Div, "ant-drawer-header-left");
                StyleResolver.SetNodeScope(arena, left, StyleKey.ScopeId);
                arena.ToggleClass(left, clsHeaderLeft, true);
                arena.AppendChild(header, left);

                if (Closable)
                {
                    var closeBtn = c.CreateElement(ElementTag.Button, "ant-drawer-close");
                    StyleResolver.SetNodeScope(arena, closeBtn, StyleKey.ScopeId);
                    arena.ToggleClass(closeBtn, clsClose, true);
                    arena.SetTabIndex(closeBtn, 0);
                    arena.AppendChild(left, closeBtn);
                    c.MountChild(new AntIcon { Name = AntIconName.Close, Size = 14f }, closeBtn, ref d);
                    void HandleCloseClick(RoutedEvent _)
                    {
                        Open = false;
                        OnClose?.Invoke();
                    }
                    arena.AddEventListener(closeBtn, EventKind.Click, HandleCloseClick);
                    d.Add(new ActionDisposable(() => { if (arena.IsAlive(closeBtn)) arena.RemoveEventListener(closeBtn, EventKind.Click, HandleCloseClick); }));
                }

                if (!string.IsNullOrEmpty(Title))
                {
                    var titleNode = c.CreateText(left, Title!, "ant-drawer-title");
                    StyleResolver.SetNodeScope(arena, titleNode, StyleKey.ScopeId);
                    arena.ToggleClass(titleNode, clsTitle, true);
                }

                if (HasSlot("extra"))
                {
                    var extraCtx = c.ForChildContainer();
                    MountSlot("extra", ref extraCtx, header, ref d);
                }
            }

            var body = c.CreateElement(ElementTag.ScrollView, "ant-drawer-body");
            StyleResolver.SetNodeScope(arena, body, StyleKey.ScopeId);
            arena.ToggleClass(body, clsBody, true);
            arena.AppendChild(panel, body);
            var bodyScroller = new ScrollViewController(arena, body, ScrollPhysicsProfile.DesktopSmooth, OverflowMode.Hidden, OverflowMode.Scroll, attachWheelListener: false);
            d.Add(bodyScroller);
            void OnBodyWheel(RoutedEvent evt)
            {
                if (evt.DeltaY == 0f) return;
                bodyScroller.ScrollTo(0f, bodyScroller.ScrollOffsetY + evt.DeltaY, animated: false);
                evt.StopPropagation();
            }
            arena.AddEventListener(body, EventKind.Scroll, OnBodyWheel);
            d.Add(new ActionDisposable(() => { if (arena.IsAlive(body)) arena.RemoveEventListener(body, EventKind.Scroll, OnBodyWheel); }));
            if (DefaultSlot is not null)
            {
                var bodyCtx = c.ForChildContainer();
                MountSlot(ref bodyCtx, body, ref d);
            }

            if (HasSlot("footer"))
            {
                var footer = c.CreateElement(ElementTag.Div, "ant-drawer-footer");
                StyleResolver.SetNodeScope(arena, footer, StyleKey.ScopeId);
                arena.ToggleClass(footer, clsFooter, true);
                arena.AppendChild(panel, footer);
                var footerCtx = c.ForChildContainer();
                MountSlot("footer", ref footerCtx, footer, ref d);
            }

            StyleResolver.ResolveTree(arena, panel);
        });
    }

    private void CloseOverlayCore()
    {
        if (ActiveOverlay is not null && _activeOverlays is not null)
        {
            var entry = ActiveOverlay;
            ActiveOverlay = null;
            _activeOverlays.Close(entry, OverlayDismissReason.Programmatic);
        }
    }
}
