using WowUI.Controls;
using WowUI.Core;
using WowUI.Layout;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.AntDesign;

/// <summary>
/// Ant Design v5 CSS-in-C# style generator for <see cref="AntModal"/>.
/// </summary>
public static class ModalStyles
{
    /// <summary>Registered component style scope key for <see cref="AntModal"/>.</summary>
    public static readonly ComponentStyleKey StyleKey = ComponentStyleKey.Register("AntModal");

    public static readonly ushort ClassModal = CssAtomRegistry.Intern("ant-modal-content");
    public static readonly ushort ClassHeader = CssAtomRegistry.Intern("ant-modal-header");
    public static readonly ushort ClassTitle = CssAtomRegistry.Intern("ant-modal-title");
    public static readonly ushort ClassClose = CssAtomRegistry.Intern("ant-modal-close");
    public static readonly ushort ClassDivider = CssAtomRegistry.Intern("ant-modal-divider");
    public static readonly ushort ClassBody = CssAtomRegistry.Intern("ant-modal-body");
    public static readonly ushort ClassFooter = CssAtomRegistry.Intern("ant-modal-footer");
    public static readonly ushort ClassBtn = CssAtomRegistry.Intern("ant-modal-btn");
    public static readonly ushort ClassBtnPrimary = CssAtomRegistry.Intern("ant-modal-btn-primary");
    public static readonly ushort ClassBtnLoading = CssAtomRegistry.Intern("ant-modal-btn-loading");

    /// <summary>Generates a scoped Ant Design v5 stylesheet for <see cref="AntModal"/>.</summary>
    public static ResolvedStyleSheet Generate(in ModalToken token)
    {
        var t = token;
        var css = new StyleSheetBuilder(StyleKey.ScopeId);

        css.Rule(ClassModal)
            .FlexColumn()
            .Background(t.ContentBg)
            .Color(t.Alias.ColorText)
            .BorderRadius(t.BorderRadiusLG)
            .BoxShadow(t.ContentShadow)
            .FontSize(t.Alias.FontSize)
            .LineHeight(t.Alias.LineHeight);

        css.Rule(ClassHeader)
            .FlexRow()
            .AlignCenter()
            .Background(t.HeaderBg)
            .Padding(t.HeaderPaddingVertical, t.HeaderPaddingHorizontal);

        css.Rule(ClassTitle)
            .FlexGrow(1f)
            .Color(t.TitleColor)
            .FontSize(t.TitleFontSize)
            .LineHeight(t.TitleLineHeight)
            .FontWeight(t.Alias.FontWeightStrong);

        css.Rule(ClassClose)
            .FlexRow()
            .JustifyCenter()
            .AlignCenter()
            .Width(28f)
            .Height(28f)
            .BorderRadius(t.Alias.BorderRadiusSM)
            .Background(ColorRgba.FromPacked(0))
            .Color(t.Alias.ColorIcon)
            .FontSize(t.Alias.FontSizeLG)
            .When(ElementStateFlags.Hover, r => r
                .Background(t.Alias.ColorBgTextHover)
                .Color(t.Alias.ColorIconHover));

        css.Rule(ClassDivider)
            .Height(t.Alias.LineWidth)
            .Background(t.Alias.ColorSplit);

        css.Rule(ClassBody)
            .FlexColumn()
            .Padding(t.BodyPaddingVertical, t.BodyPaddingHorizontal)
            .Color(t.Alias.ColorText)
            .FontSize(t.Alias.FontSize)
            .LineHeight(t.Alias.LineHeight);

        css.Rule(ClassFooter)
            .FlexRow()
            .AlignCenter()
            .Gap(t.Alias.MarginXS)
            .Background(t.FooterBg)
            .Padding(t.HeaderPaddingVertical, t.HeaderPaddingHorizontal)
            .Margin(new CssEdgeInsets(CssLength.Px(t.FooterMarginTop), CssLength.Zero, CssLength.Zero, CssLength.Zero));

        css.Rule(ClassBtn)
            .FlexRow()
            .JustifyCenter()
            .AlignCenter()
            .Height(t.Alias.ControlHeight)
            .Padding(0f, t.Alias.PaddingMD - 1f)
            .BorderRadius(t.Alias.BorderRadius)
            .Background(t.Alias.ColorBgContainer)
            .Border(t.Alias.LineWidth, t.Alias.ColorBorder)
            .Color(t.Alias.ColorText)
            .FontSize(t.Alias.FontSize)
            .When(ElementStateFlags.Hover, r => r
                .BorderColor(t.Alias.ColorPrimaryHover)
                .Color(t.Alias.ColorPrimaryHover))
            .When(ElementStateFlags.Disabled, r => r
                .Background(t.Alias.ColorBgContainerDisabled)
                .Color(t.Alias.ColorTextDisabled));

        css.Rule(ClassBtn, ClassBtnPrimary)
            .Background(t.Alias.ColorPrimary)
            .BorderColor(t.Alias.ColorPrimary)
            .Color(t.Alias.ColorTextLightSolid)
            .When(ElementStateFlags.Hover, r => r
                .Background(t.Alias.ColorPrimaryHover)
                .BorderColor(t.Alias.ColorPrimaryHover)
                .Color(t.Alias.ColorTextLightSolid))
            .When(ElementStateFlags.Active, r => r
                .Background(t.Alias.ColorPrimaryActive)
                .BorderColor(t.Alias.ColorPrimaryActive)
                .Color(t.Alias.ColorTextLightSolid));

        css.Rule(ClassBtn, ClassBtnLoading)
            .Opacity(t.Alias.OpacityLoading);

        return css.Build();
    }
}

/// <summary>
/// Ant Design v5 Modal dialog mounted in a centered <see cref="PortalOverlayManager"/> layer with dimmed backdrop,
/// <see cref="Closable"/> close button, <see cref="MaskClosable"/> backdrop dismissal, <see cref="Keyboard"/> Escape dismissal,
/// <see cref="ConfirmLoading"/> state, and Header/Body/Footer slots.
/// </summary>
public sealed partial class AntModal : IAntdThemedComponent
{
    private bool _open;
    private string? _title;
    private string _okText = "OK";
    private string _cancelText = "Cancel";
    private bool _closable = true;
    private bool _maskClosable = true;
    private bool _keyboard = true;
    private bool _confirmLoading;
    private string? _bodyText;
    private ColorRgba _maskBg = OverlayOptions.DefaultBackdropColor;

    private Signal<bool>? _openSignal;
    private Signal<string?>? _titleSignal;
    private Signal<string>? _okTextSignal;
    private Signal<string>? _cancelTextSignal;
    private Signal<bool>? _closableSignal;
    private Signal<bool>? _maskClosableSignal;
    private Signal<bool>? _keyboardSignal;
    private Signal<bool>? _confirmLoadingSignal;
    private Signal<string?>? _bodyTextSignal;

    private NodeArena? _mountedArena;
    private ReactiveScheduler? _mountedScheduler;
    private PortalOverlayManager? _ownedOverlayManager;
    private ReactiveEffect? _ambientThemeEffect;
    private bool _closingInternally;

    /// <summary>Most recently applied scoped stylesheet.</summary>
    public ResolvedStyleSheet? ActiveStyleSheet { get; private set; }

    /// <summary>Overlay manager hosting this modal's backdrop and dialog portal.</summary>
    public PortalOverlayManager? OverlayManager { get; set; }

    /// <summary>Currently open <see cref="OverlayEntry"/>, or <see langword="null"/> when closed.</summary>
    public OverlayEntry? ActiveOverlay { get; private set; }

    /// <summary>Modal card root node inside the active portal, or <see cref="NodeId.None"/>.</summary>
    public NodeId DialogNode { get; private set; } = NodeId.None;

    /// <summary>Modal header container node, or <see cref="NodeId.None"/>.</summary>
    public NodeId HeaderNode { get; private set; } = NodeId.None;

    /// <summary>Modal title text node, or <see cref="NodeId.None"/>.</summary>
    public NodeId TitleNode { get; private set; } = NodeId.None;

    /// <summary>Modal body container node, or <see cref="NodeId.None"/>.</summary>
    public NodeId BodyNode { get; private set; } = NodeId.None;

    /// <summary>Modal footer container node, or <see cref="NodeId.None"/>.</summary>
    public NodeId FooterNode { get; private set; } = NodeId.None;

    /// <summary>Default OK button node, or <see cref="NodeId.None"/> when closed or replaced by a custom footer slot.</summary>
    public NodeId OkButtonNode { get; private set; } = NodeId.None;

    /// <summary>Default Cancel button node, or <see cref="NodeId.None"/> when closed or replaced by a custom footer slot.</summary>
    public NodeId CancelButtonNode { get; private set; } = NodeId.None;

    /// <summary>Top-right close button node, or <see cref="NodeId.None"/> when closed or <see cref="Closable"/> is false.</summary>
    public NodeId CloseButtonNode { get; private set; } = NodeId.None;

    /// <summary>Whether the modal dialog is currently visible.</summary>
    public bool Open
    {
        get => _openSignal is not null ? _openSignal.Value : _open;
        set
        {
            _open = value;
            if (_openSignal is not null)
            {
                _openSignal.Value = value;
            }
        }
    }

    /// <summary>Modal dialog title text.</summary>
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

    /// <summary>Convenience body text shown when <see cref="WowComponent.DefaultSlot"/> is not supplied.</summary>
    public string? BodyText
    {
        get => _bodyTextSignal is not null ? _bodyTextSignal.Value : _bodyText;
        set
        {
            _bodyText = value;
            if (_bodyTextSignal is not null)
            {
                _bodyTextSignal.Value = value;
            }
        }
    }

    /// <summary>Confirm button label (default <c>"OK"</c>).</summary>
    public string OkText
    {
        get => _okTextSignal is not null ? _okTextSignal.Value : _okText;
        set
        {
            _okText = value ?? "OK";
            if (_okTextSignal is not null)
            {
                _okTextSignal.Value = _okText;
            }
        }
    }

    /// <summary>Cancel button label (default <c>"Cancel"</c>).</summary>
    /// <summary>When false, omits the default Cancel button in the footer (used by Info/Success/Warning/Error dialogs).</summary>
    public bool ShowCancel { get; set; } = true;

    public string CancelText
    {
        get => _cancelTextSignal is not null ? _cancelTextSignal.Value : _cancelText;
        set
        {
            _cancelText = value ?? "Cancel";
            if (_cancelTextSignal is not null)
            {
                _cancelTextSignal.Value = _cancelText;
            }
        }
    }

    /// <summary>Whether to render the top-right close (<c>×</c>) button (default <see langword="true"/>).</summary>
    public bool Closable
    {
        get => _closableSignal is not null ? _closableSignal.Value : _closable;
        set
        {
            _closable = value;
            if (_closableSignal is not null)
            {
                _closableSignal.Value = value;
            }
        }
    }

    /// <summary>Whether clicking the dimmed backdrop closes the modal (default <see langword="true"/>).</summary>
    public bool MaskClosable
    {
        get => _maskClosableSignal is not null ? _maskClosableSignal.Value : _maskClosable;
        set
        {
            _maskClosable = value;
            if (_maskClosableSignal is not null)
            {
                _maskClosableSignal.Value = value;
            }
        }
    }

    /// <summary>Whether pressing the Escape key closes the modal (default <see langword="true"/>).</summary>
    public bool Keyboard
    {
        get => _keyboardSignal is not null ? _keyboardSignal.Value : _keyboard;
        set
        {
            _keyboard = value;
            if (_keyboardSignal is not null)
            {
                _keyboardSignal.Value = value;
            }
        }
    }

    /// <summary>Whether the confirm (OK) button is in loading state (disables repeated clicks).</summary>
    public bool ConfirmLoading
    {
        get => _confirmLoadingSignal is not null ? _confirmLoadingSignal.Value : _confirmLoading;
        set
        {
            _confirmLoading = value;
            if (_confirmLoadingSignal is not null)
            {
                _confirmLoadingSignal.Value = value;
            }
        }
    }

    /// <summary>Dialog width in logical pixels (default <c>520</c>).</summary>
    public float Width { get; set => field = float.IsFinite(value) && value > 0f ? value : 520f; } = 520f;

    /// <summary>Optional custom header slot (synchronized with named slot <c>"header"</c>).</summary>
    public WowSlot? HeaderSlot
    {
        get => GetSlot("header");
        set => SetSlot("header", value);
    }

    /// <summary>Optional custom footer slot (synchronized with named slot <c>"footer"</c>).</summary>
    public WowSlot? FooterSlot
    {
        get => GetSlot("footer");
        set => SetSlot("footer", value);
    }

    /// <summary>Callback raised when the OK button is clicked.</summary>
    public Action? OnOk { get; set; }

    /// <summary>Callback raised when Cancel, Close (<c>×</c>), Backdrop click, or Escape dismisses the modal.</summary>
    public Action? OnCancel { get; set; }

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

    /// <summary>Resolves and applies the <see cref="ModalToken"/> stylesheet to this modal and any open portal subtree.</summary>
    public void ApplyTheme(
        NodeArena arena,
        in ResolvedTheme theme,
        StyleSheetCache cache,
        in ModalTokenPatch patch)
    {
        ArgumentNullException.ThrowIfNull(arena);
        ArgumentNullException.ThrowIfNull(cache);

        var token = ModalToken.FromAlias(theme.Alias, in patch);
        _maskBg = token.MaskBg;

        var handle = cache.GetOrCreate(in theme, StyleKey, in token, patch.GetHash(), ModalStyles.Generate);
        if (cache.TryGetSheet(handle, out var sheet) && sheet is not null)
        {
            ActiveStyleSheet = sheet;
            StyleResolver.RegisterScopedStyleSheet(arena, sheet);
            if (!RootNode.IsNone && arena.IsAlive(RootNode))
            {
                StyleResolver.ResolveTree(arena, RootNode);
            }
            if (ActiveOverlay is { IsOpen: true } overlay)
            {
                if (!overlay.BackdropNode.IsNone && arena.IsAlive(overlay.BackdropNode))
                {
                    arena.GetVisualStyle(overlay.BackdropNode).BackgroundRgba = _maskBg.Packed;
                    arena.MarkDirty(overlay.BackdropNode, DirtyFlags.Paint);
                }
                if (arena.IsAlive(overlay.ContentNode))
                {
                    StyleResolver.ResolveTree(arena, overlay.ContentNode);
                }
            }
        }
    }

    partial void OnBuilt(ref ComponentMountContext ctx, NodeId rootNode, ref DisposableBag disposables)
    {
        var placeholder = rootNode;
        var arena = ctx.Arena;
        var scheduler = ReactiveScheduler.Current;

        _mountedArena = arena;
        _mountedScheduler = scheduler;

        _openSignal = new Signal<bool>(_open, scheduler);
        _titleSignal = new Signal<string?>(_title, scheduler);
        _okTextSignal = new Signal<string>(_okText, scheduler);
        _cancelTextSignal = new Signal<string>(_cancelText, scheduler);
        _closableSignal = new Signal<bool>(_closable, scheduler);
        _maskClosableSignal = new Signal<bool>(_maskClosable, scheduler);
        _keyboardSignal = new Signal<bool>(_keyboard, scheduler);
        _confirmLoadingSignal = new Signal<bool>(_confirmLoading, scheduler);
        _bodyTextSignal = new Signal<string?>(_bodyText, scheduler);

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

        disposables.Add(new ReactiveEffect(() =>
        {
            var maskClosable = _maskClosableSignal.Value;
            var keyboard = _keyboardSignal.Value;
            if (ActiveOverlay is { IsOpen: true } overlay)
            {
                overlay.DismissOnClickOutside = maskClosable;
                overlay.DismissOnEscape = keyboard;
            }
        }, scheduler));

        disposables.Add(new ActionDisposable(ClosePortalProgrammatically));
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
                    ApplyTheme(arena, cfg);
                }
                else
                {
                    if (!ReferenceEquals(themeScheduler, targetScheduler) && ActiveStyleSheet is null)
                    {
                        ApplyTheme(arena, cfg);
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
        ClosePortalProgrammatically();
        if (_ownedOverlayManager is not null)
        {
            var layerRoot = _ownedOverlayManager.OverlayLayerRoot;
            var layerArena = _ownedOverlayManager.Arena;
            _ownedOverlayManager.Dispose();
            _ownedOverlayManager = null;
            if (!layerRoot.IsNone && layerArena.IsAlive(layerRoot))
            {
                layerArena.DestroySubtree(layerRoot);
            }
        }
        _mountedArena = null;
        _mountedScheduler = null;
        _openSignal = null;
        _titleSignal = null;
        _okTextSignal = null;
        _cancelTextSignal = null;
        _closableSignal = null;
        _maskClosableSignal = null;
        _keyboardSignal = null;
        _confirmLoadingSignal = null;
        _bodyTextSignal = null;
        base.OnUnmounting();
    }

    private PortalOverlayManager ResolveOverlayManager()
    {
        if (OverlayManager is not null)
        {
            return OverlayManager;
        }
        if (_mountedArena is { } arena)
        {
            if (PortalOverlayManager.TryGetForArena(arena) is { } ambient)
            {
                return ambient;
            }
            if (_ownedOverlayManager is not null)
            {
                return _ownedOverlayManager;
            }
            var root = RootNode;
            while (!root.IsNone && arena.IsAlive(root))
            {
                var parent = arena.GetTopology(root).Parent;
                if (parent.IsNone) break;
                root = parent;
            }
            if (!root.IsNone && arena.IsAlive(root))
            {
                var portalLayer = arena.CreateNode(ElementTag.Portal, "ant-modal-portal");
                arena.AppendChild(root, portalLayer);
                _ownedOverlayManager = new PortalOverlayManager(arena, portalLayer);
                return _ownedOverlayManager;
            }
        }
        throw new InvalidOperationException("AntModal.OverlayManager must be assigned before setting Open = true.");
    }

    private void EnsurePortalOpen()
    {
        if (ActiveOverlay is { IsOpen: true })
        {
            return;
        }

        var manager = ResolveOverlayManager();
        var arena = _mountedArena ?? manager.Arena;
        var scheduler = _mountedScheduler ?? ReactiveScheduler.Current;
        var scopeId = StyleKey.ScopeId;

        var options = new OverlayOptions
        {
            Kind = OverlayKind.Modal,
            DebugName = "AntModalPortal",
            ShowBackdrop = true,
            BackdropColor = _maskBg,
            DismissOnClickOutside = _maskClosableSignal?.Peek() ?? _maskClosable,
            DismissOnEscape = _keyboardSignal?.Peek() ?? _keyboard,
            BlockUnderlyingPointerEvents = true,
            RestoreFocusOnClose = true,
            AutoFocusFirstTabbable = true,
            CenterInViewport = true,
            Width = Width,
            OnClosed = (entry, reason) =>
            {
                if (ReferenceEquals(ActiveOverlay, entry))
                {
                    ActiveOverlay = null;
                    ClearDialogHandles();
                }

                if (!_closingInternally && reason != OverlayDismissReason.Programmatic && reason != OverlayDismissReason.OverlayLayerDisposed)
                {
                    _open = false;
                    if (_openSignal is not null)
                    {
                        _openSignal.Value = false;
                    }
                    OnCancel?.Invoke();
                }
            }
        };

        ActiveOverlay = manager.Open(options, (ref ComponentMountContext pctx, NodeId portalRoot, NodeId insertBefore, ref DisposableBag pdisp) =>
        {
            var dialog = pctx.CreateElement(ElementTag.Div, "AntModalContent");
            StyleResolver.SetNodeScope(arena, dialog, scopeId);
            arena.ToggleClass(dialog, ModalStyles.ClassModal, true);
            pctx.AttachChild(portalRoot, dialog, insertBefore);
            DialogNode = dialog;
            SemanticsTree.SetSemantics(
                arena,
                dialog,
                role: SemanticsRole.Dialog,
                name: !string.IsNullOrEmpty(Title) ? Title : "Modal");

            // Header (custom HeaderSlot or default Title + optional Close button)
            var header = pctx.CreateElement(ElementTag.Div, "AntModalHeader");
            StyleResolver.SetNodeScope(arena, header, scopeId);
            arena.ToggleClass(header, ModalStyles.ClassHeader, true);
            pctx.AttachChild(dialog, header);
            HeaderNode = header;

            ref var headerExt = ref LayoutStyleTable.Edit(arena, header);
            headerExt.HasJustifyContent = true;
            headerExt.JustifyContent = JustifyContent.SpaceBetween;
            headerExt.HasAlignItems = true;
            headerExt.AlignItems = AlignItems.Center;

            if (HasSlot("header"))
            {
                var hAnchor = new AnchorSlot(arena, header);
                hAnchor.Mount((ref ComponentMountContext sctx, NodeId sparent, NodeId sbefore, ref DisposableBag sdisp) =>
                {
                    MountSlot("header", ref sctx, sparent, ref sdisp, sbefore);
                });
                pdisp.Add(hAnchor);
            }
            else
            {
                var titleNode = pctx.CreateElement(ElementTag.Text, "AntModalTitle");
                StyleResolver.SetNodeScope(arena, titleNode, scopeId);
                arena.ToggleClass(titleNode, ModalStyles.ClassTitle, true);
                pctx.AttachChild(header, titleNode);
                TitleNode = titleNode;

                pdisp.Add(new ReactiveEffect(() =>
                {
                    if (arena.IsAlive(titleNode))
                    {
                        arena.SetText(titleNode, _titleSignal!.Value ?? string.Empty);
                    }
                }, scheduler));
            }

            _ = ReactiveSlotBindings.BindConditional(
                arena,
                header,
                ref pdisp,
                branchSelector: () => _closableSignal!.Value ? 0 : ConditionalSlot.NoBranch,
                branchFactory: _closeBranch => (ref ComponentMountContext cctx, NodeId cparent, NodeId cbefore, ref DisposableBag cdisp) =>
                {
                    var closeBtn = cctx.CreateElement(ElementTag.Button, "AntModalClose");
                    StyleResolver.SetNodeScope(arena, closeBtn, scopeId);
                    arena.ToggleClass(closeBtn, ModalStyles.ClassClose, true);
                    arena.SetText(closeBtn, "×");
                    arena.SetTabIndex(closeBtn, 0);
                    cctx.AttachChild(cparent, closeBtn, cbefore);
                    CloseButtonNode = closeBtn;

                    arena.AddEventListener(closeBtn, EventKind.Click, _ => RequestCancel());
                    cdisp.Add(new ActionDisposable(() => CloseButtonNode = NodeId.None));
                },
                scheduler: scheduler);

            var topDivider = pctx.CreateElement(ElementTag.Div, "AntModalHeaderDivider");
            StyleResolver.SetNodeScope(arena, topDivider, scopeId);
            arena.ToggleClass(topDivider, ModalStyles.ClassDivider, true);
            pctx.AttachChild(dialog, topDivider);

            // Body (DefaultSlot or BodyText)
            var body = pctx.CreateElement(ElementTag.Div, "AntModalBody");
            StyleResolver.SetNodeScope(arena, body, scopeId);
            arena.ToggleClass(body, ModalStyles.ClassBody, true);
            pctx.AttachChild(dialog, body);
            BodyNode = body;

            if (HasSlot())
            {
                var bAnchor = new AnchorSlot(arena, body);
                bAnchor.Mount((ref ComponentMountContext sctx, NodeId sparent, NodeId sbefore, ref DisposableBag sdisp) =>
                {
                    MountSlot(ref sctx, sparent, ref sdisp, sbefore);
                });
                pdisp.Add(bAnchor);
            }
            else
            {
                var bodyTextNode = pctx.CreateElement(ElementTag.Text, "AntModalBodyText");
                StyleResolver.SetNodeScope(arena, bodyTextNode, scopeId);
                pctx.AttachChild(body, bodyTextNode);

                pdisp.Add(new ReactiveEffect(() =>
                {
                    if (arena.IsAlive(bodyTextNode))
                    {
                        arena.SetText(bodyTextNode, _bodyTextSignal!.Value ?? string.Empty);
                    }
                }, scheduler));
            }

            // Footer (custom FooterSlot or default Cancel + OK buttons)
            var footer = pctx.CreateElement(ElementTag.Div, "AntModalFooter");
            StyleResolver.SetNodeScope(arena, footer, scopeId);
            arena.ToggleClass(footer, ModalStyles.ClassFooter, true);
            pctx.AttachChild(dialog, footer);
            FooterNode = footer;

            ref var footerExt = ref LayoutStyleTable.Edit(arena, footer);
            footerExt.HasJustifyContent = true;
            footerExt.JustifyContent = JustifyContent.End;
            footerExt.HasAlignItems = true;
            footerExt.AlignItems = AlignItems.Center;

            if (HasSlot("footer"))
            {
                var fAnchor = new AnchorSlot(arena, footer);
                fAnchor.Mount((ref ComponentMountContext sctx, NodeId sparent, NodeId sbefore, ref DisposableBag sdisp) =>
                {
                    MountSlot("footer", ref sctx, sparent, ref sdisp, sbefore);
                });
                pdisp.Add(fAnchor);
            }
            else
            {
                if (ShowCancel)
                {
                    var cancelBtn = pctx.CreateElement(ElementTag.Button, "AntModalCancelBtn");
                    StyleResolver.SetNodeScope(arena, cancelBtn, scopeId);
                    arena.ToggleClass(cancelBtn, ModalStyles.ClassBtn, true);
                    arena.SetTabIndex(cancelBtn, 0);
                    pctx.AttachChild(footer, cancelBtn);
                    CancelButtonNode = cancelBtn;

                    pdisp.Add(new ReactiveEffect(() =>
                    {
                        if (arena.IsAlive(cancelBtn))
                        {
                            arena.SetText(cancelBtn, _cancelTextSignal!.Value);
                        }
                    }, scheduler));

                    arena.AddEventListener(cancelBtn, EventKind.Click, _ => RequestCancel());
                }

                var okBtn = pctx.CreateElement(ElementTag.Button, "AntModalOkBtn");
                StyleResolver.SetNodeScope(arena, okBtn, scopeId);
                arena.ToggleClass(okBtn, ModalStyles.ClassBtn, true);
                arena.ToggleClass(okBtn, ModalStyles.ClassBtnPrimary, true);
                arena.SetTabIndex(okBtn, 0);
                pctx.AttachChild(footer, okBtn);
                OkButtonNode = okBtn;

                pdisp.Add(new ReactiveEffect(() =>
                {
                    if (!arena.IsAlive(okBtn))
                    {
                        return;
                    }

                    var loading = _confirmLoadingSignal!.Value;
                    var text = _okTextSignal!.Value;
                    arena.SetText(okBtn, loading ? $"{text}..." : text);
                    arena.ToggleClass(okBtn, ModalStyles.ClassBtnLoading, loading);
                    arena.SetStateFlag(okBtn, ElementStateFlags.Loading, loading);
                    arena.SetStateFlag(okBtn, ElementStateFlags.Disabled, loading);
                }, scheduler));

                arena.AddEventListener(okBtn, EventKind.Click, _ =>
                {
                    if (!(_confirmLoadingSignal?.Peek() ?? _confirmLoading))
                    {
                        OnOk?.Invoke();
                    }
                });
            }

            pdisp.Add(new ActionDisposable(ClearDialogHandles));
        });

        if (ActiveOverlay is { IsOpen: true } opened && arena.IsAlive(opened.ContentNode))
        {
            StyleResolver.ResolveTree(arena, opened.ContentNode);
        }
    }

    private void RequestCancel()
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
        Open = false;
        OnCancel?.Invoke();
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
        ClearDialogHandles();
    }

    private void ClearDialogHandles()
    {
        DialogNode = NodeId.None;
        HeaderNode = NodeId.None;
        TitleNode = NodeId.None;
        BodyNode = NodeId.None;
        FooterNode = NodeId.None;
        OkButtonNode = NodeId.None;
        CancelButtonNode = NodeId.None;
        CloseButtonNode = NodeId.None;
    }
}
