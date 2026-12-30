using WowUI.Controls;
using WowUI.Core;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.ArcDesign;

/// <summary>
/// Arc Design modal dialog (<c>ArcDialog.wowui</c> + <c>ArcDialog.wowui.cs</c>) mounted in a centered
/// <see cref="PortalOverlayManager"/> layer with backdrop scrim, AntD-calibrated <c>RadiusSurface</c> corners,
/// <c>ShadowFloating</c> elevation, Escape/mask dismissal, focus save/restore, and default + footer slots.
/// </summary>
public partial class ArcDialog
{
    private static readonly ushort ClsSurface = CssAtomRegistry.Intern("arc-dialog-surface");
    private static readonly ushort ClsHeader = CssAtomRegistry.Intern("arc-dialog-header");
    private static readonly ushort ClsHeaderText = CssAtomRegistry.Intern("arc-dialog-header-text");
    private static readonly ushort ClsTitle = CssAtomRegistry.Intern("arc-dialog-title");
    private static readonly ushort ClsDescription = CssAtomRegistry.Intern("arc-dialog-description");
    private static readonly ushort ClsClose = CssAtomRegistry.Intern("arc-dialog-close");
    private static readonly ushort ClsDivider = CssAtomRegistry.Intern("arc-dialog-divider");
    private static readonly ushort ClsBody = CssAtomRegistry.Intern("arc-dialog-body");
    private static readonly ushort ClsFooter = CssAtomRegistry.Intern("arc-dialog-footer");
    private static readonly ushort ClsBtn = CssAtomRegistry.Intern("arc-dialog-btn");
    private static readonly ushort ClsBtnPrimary = CssAtomRegistry.Intern("arc-dialog-btn-primary");
    private static readonly ushort ClsBtnDanger = CssAtomRegistry.Intern("arc-dialog-btn-danger");
    private PortalOverlayManager? _activeOverlays;
    private PortalOverlayManager? _ownedOverlays;
    private NodeId _ownedPortalRoot = NodeId.None;
    private ColorRgba _scrimBg = ArcNeutralColors.Light.Scrim;
    private bool _closingInternally;

    /// <summary>Optional external <see cref="PortalOverlayManager"/>; falls back to a self-managed portal host.</summary>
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

    /// <summary>Whether pressing Escape dismisses this dialog (default <see langword="true"/>).</summary>
    public bool Keyboard { get; set; } = true;

    /// <summary>Optional custom footer slot synchronized with <c>slot="footer"</c>.</summary>
    public WowSlot? FooterSlot
    {
        get => GetSlot("footer");
        set => SetSlot("footer", value);
    }

    /// <summary>Active <see cref="OverlayEntry"/> while open, or <see langword="null"/>.</summary>
    public OverlayEntry? ActiveOverlay { get; private set; }

    /// <summary>Dialog surface node inside the active portal, or <see cref="NodeId.None"/>.</summary>
    public NodeId DialogNode { get; private set; } = NodeId.None;

    /// <summary>Dialog body container node, or <see cref="NodeId.None"/>.</summary>
    public NodeId BodyNode { get; private set; } = NodeId.None;

    /// <summary>Dialog footer container node, or <see cref="NodeId.None"/>.</summary>
    public NodeId FooterNode { get; private set; } = NodeId.None;

    /// <summary>Default confirm button node, or <see cref="NodeId.None"/>.</summary>
    public NodeId ConfirmButtonNode { get; private set; } = NodeId.None;

    /// <summary>Default cancel button node, or <see cref="NodeId.None"/>.</summary>
    public NodeId CancelButtonNode { get; private set; } = NodeId.None;

    /// <summary>Header close button node, or <see cref="NodeId.None"/>.</summary>
    public NodeId CloseButtonNode { get; private set; } = NodeId.None;

    /// <summary>Programmatically opens or closes the dialog and notifies <see cref="OnOpenChange"/>.</summary>
    public void SetOpen(bool open)
    {
        var prev = Open;
        Open = open;
        if (prev != open)
        {
            OnOpenChange?.Invoke(open);
        }
    }

    /// <summary>Invokes the dialog confirmation callback (closing automatically when no external handler intercepts it).</summary>
    public void Confirm()
    {
        if (OnConfirm is not null)
        {
            OnConfirm.Invoke();
            return;
        }

        CloseOverlayCore();
        var wasOpen = Open;
        Open = false;
        if (wasOpen)
        {
            OnOpenChange?.Invoke(false);
        }
    }

    /// <summary>Closes the dialog and invokes <see cref="OnCancel"/> and <see cref="OnOpenChange"/>.</summary>
    public void Cancel()
    {
        CloseOverlayCore();
        var wasOpen = Open;
        Open = false;
        OnCancel?.Invoke();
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
            _ownedPortalRoot = arena.CreateNode(ElementTag.Portal, "arc-dialog-portal");
            arena.AppendChild(rootNode, _ownedPortalRoot);
            _ownedOverlays = new PortalOverlayManager(arena, _ownedPortalRoot);
            _activeOverlays = _ownedOverlays;
        }

        var scheduler = ReactiveScheduler.Current;
        disposables.Add(new ReactiveEffect(() =>
        {
            var isOpen = Open;
            if (!arena.IsAlive(rootNode)) return;
            if (isOpen) OpenOverlayCore();
            else CloseOverlayCore();
        }, scheduler));

        disposables.Add(new ReactiveEffect(() =>
        {
            var maskClosable = MaskClosable;
            if (ActiveOverlay is { IsOpen: true } entry)
            {
                entry.DismissOnClickOutside = maskClosable;
                entry.DismissOnEscape = Keyboard;
            }
        }, scheduler));

        disposables.Add(new ActionDisposable(() =>
        {
            CloseOverlayCore();
            _ownedOverlays?.Dispose();
            _ownedOverlays = null;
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

        if (ActiveOverlay is { IsOpen: true } entry)
        {
            if (!entry.BackdropNode.IsNone && arena.IsAlive(entry.BackdropNode))
            {
                arena.GetVisualStyle(entry.BackdropNode).BackgroundRgba = _scrimBg.Packed;
                arena.MarkDirty(entry.BackdropNode, DirtyFlags.Paint);
            }
            if (!DialogNode.IsNone && arena.IsAlive(DialogNode))
            {
                ApplyExtendedLayoutTree(arena, DialogNode, in token);
                StyleResolver.ResolveTree(arena, DialogNode);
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
        var token = ArcOverlayToken.FromGlobal(in global);
        _scrimBg = token.ScrimBg;
        var cache = ResolveStyleCache();
        var scopeId = StyleKey.ScopeId;
        var locale = AmbientLocale;
        var effectiveWidth = float.IsFinite(Width) && Width > 0f ? Width : 460f;
        var scheduler = ReactiveScheduler.Current;

        var options = new OverlayOptions
        {
            Kind = OverlayKind.Modal,
            DebugName = "ArcDialogPortal",
            ShowBackdrop = true,
            BackdropColor = _scrimBg,
            DismissOnClickOutside = MaskClosable,
            DismissOnEscape = Keyboard,
            BlockUnderlyingPointerEvents = true,
            RestoreFocusOnClose = true,
            AutoFocusFirstTabbable = true,
            CenterInViewport = true,
            Width = effectiveWidth,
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
                    OnCancel?.Invoke();
                    OnOpenChange?.Invoke(false);
                }
            }
        };

        ActiveOverlay = _activeOverlays.Open(options, (ref ComponentMountContext c, NodeId host, NodeId before, ref DisposableBag d) =>
        {
            var surface = c.CreateElement(ElementTag.Div, "arc-dialog-surface");
            StyleResolver.SetNodeScope(arena, surface, scopeId);
            arena.ToggleClass(surface, ClsSurface, true);
            c.AttachChild(host, surface, before);
            DialogNode = surface;

            SemanticsTree.SetSemantics(
                arena,
                surface,
                role: AriaRole ?? SemanticsRole.Dialog,
                name: AriaLabel ?? (!string.IsNullOrEmpty(Title) ? Title : "Dialog"),
                helpText: AriaHelpText ?? Description);

            if (!string.IsNullOrEmpty(Title) || !string.IsNullOrEmpty(Description) || Closable)
            {
                var header = c.CreateElement(ElementTag.Div, "arc-dialog-header");
                StyleResolver.SetNodeScope(arena, header, scopeId);
                arena.ToggleClass(header, ClsHeader, true);
                arena.AppendChild(surface, header);

                var headerText = c.CreateElement(ElementTag.Div, "arc-dialog-header-text");
                StyleResolver.SetNodeScope(arena, headerText, scopeId);
                arena.ToggleClass(headerText, ClsHeaderText, true);
                arena.AppendChild(header, headerText);

                if (!string.IsNullOrEmpty(Title))
                {
                    var titleNode = c.CreateText(headerText, Title, "arc-dialog-title");
                    StyleResolver.SetNodeScope(arena, titleNode, scopeId);
                    arena.ToggleClass(titleNode, ClsTitle, true);
                    d.Add(new ReactiveEffect(() =>
                    {
                        if (arena.IsAlive(titleNode)) arena.SetText(titleNode, Title);
                    }, scheduler));
                }

                if (!string.IsNullOrEmpty(Description))
                {
                    var descNode = c.CreateText(headerText, Description, "arc-dialog-description");
                    StyleResolver.SetNodeScope(arena, descNode, scopeId);
                    arena.ToggleClass(descNode, ClsDescription, true);
                    d.Add(new ReactiveEffect(() =>
                    {
                        if (arena.IsAlive(descNode)) arena.SetText(descNode, Description ?? string.Empty);
                    }, scheduler));
                }

                if (Closable)
                {
                    var closeBtn = c.CreateElement(ElementTag.Button, "arc-dialog-close");
                    StyleResolver.SetNodeScope(arena, closeBtn, scopeId);
                    arena.ToggleClass(closeBtn, ClsClose, true);
                    arena.SetTabIndex(closeBtn, 0);
                    arena.AppendChild(header, closeBtn);
                    CloseButtonNode = closeBtn;
                    SemanticsTree.SetSemantics(arena, closeBtn, role: SemanticsRole.Button, name: locale.CloseText, isFocusable: true);

                    var closeIcon = new ArcIcon { Name = ArcIconName.X, Size = 15f };
                    c.MountChild(closeIcon, closeBtn, ref d);
                    closeIcon.ApplyTheme(arena, in theme, cache);

                    void HandleCloseClick(RoutedEvent _) => Cancel();
                    arena.AddEventListener(closeBtn, EventKind.Click, HandleCloseClick);
                    d.Add(new ActionDisposable(() =>
                    {
                        if (arena.IsAlive(closeBtn)) arena.RemoveEventListener(closeBtn, EventKind.Click, HandleCloseClick);
                    }));
                }

                var headerDivider = c.CreateElement(ElementTag.Div, "arc-dialog-divider");
                StyleResolver.SetNodeScope(arena, headerDivider, scopeId);
                arena.ToggleClass(headerDivider, ClsDivider, true);
                arena.AppendChild(surface, headerDivider);
            }

            if (HasSlot())
            {
                var body = c.CreateElement(ElementTag.Div, "arc-dialog-body");
                StyleResolver.SetNodeScope(arena, body, scopeId);
                arena.ToggleClass(body, ClsBody, true);
                arena.AppendChild(surface, body);
                BodyNode = body;

                var bodyCtx = c.ForChildContainer();
                MountSlot(ref bodyCtx, body, ref d);
            }

            if (ShowFooter)
            {
                var footerDivider = c.CreateElement(ElementTag.Div, "arc-dialog-divider");
                StyleResolver.SetNodeScope(arena, footerDivider, scopeId);
                arena.ToggleClass(footerDivider, ClsDivider, true);
                arena.AppendChild(surface, footerDivider);

                var footer = c.CreateElement(ElementTag.Div, "arc-dialog-footer");
                StyleResolver.SetNodeScope(arena, footer, scopeId);
                arena.ToggleClass(footer, ClsFooter, true);
                arena.AppendChild(surface, footer);
                FooterNode = footer;

                if (HasSlot("footer"))
                {
                    var footerCtx = c.ForChildContainer();
                    MountSlot("footer", ref footerCtx, footer, ref d);
                }
                else
                {
                    var cancelBtn = c.CreateElement(ElementTag.Button, "arc-dialog-cancel");
                    StyleResolver.SetNodeScope(arena, cancelBtn, scopeId);
                    arena.ToggleClass(cancelBtn, ClsBtn, true);
                    arena.SetTabIndex(cancelBtn, 0);
                    arena.SetText(cancelBtn, CancelText ?? locale.CancelText);
                    arena.AppendChild(footer, cancelBtn);
                    CancelButtonNode = cancelBtn;

                    void HandleCancelClick(RoutedEvent _) => Cancel();
                    arena.AddEventListener(cancelBtn, EventKind.Click, HandleCancelClick);
                    d.Add(new ActionDisposable(() =>
                    {
                        if (arena.IsAlive(cancelBtn)) arena.RemoveEventListener(cancelBtn, EventKind.Click, HandleCancelClick);
                    }));

                    var confirmBtn = c.CreateElement(ElementTag.Button, "arc-dialog-confirm");
                    StyleResolver.SetNodeScope(arena, confirmBtn, scopeId);
                    arena.ToggleClass(confirmBtn, ClsBtn, true);
                    arena.ToggleClass(confirmBtn, Danger ? ClsBtnDanger : ClsBtnPrimary, true);
                    arena.SetTabIndex(confirmBtn, 0);
                    arena.SetText(confirmBtn, ConfirmText ?? locale.ConfirmText);
                    arena.AppendChild(footer, confirmBtn);
                    ConfirmButtonNode = confirmBtn;

                    void HandleConfirmClick(RoutedEvent _) => Confirm();
                    arena.AddEventListener(confirmBtn, EventKind.Click, HandleConfirmClick);
                    d.Add(new ActionDisposable(() =>
                    {
                        if (arena.IsAlive(confirmBtn)) arena.RemoveEventListener(confirmBtn, EventKind.Click, HandleConfirmClick);
                    }));
                }
            }

            ApplyExtendedLayoutTree(arena, surface, in token);
            StyleResolver.ResolveTree(arena, surface);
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
        DialogNode = NodeId.None;
        BodyNode = NodeId.None;
        FooterNode = NodeId.None;
        ConfirmButtonNode = NodeId.None;
        CancelButtonNode = NodeId.None;
        CloseButtonNode = NodeId.None;
    }
}
