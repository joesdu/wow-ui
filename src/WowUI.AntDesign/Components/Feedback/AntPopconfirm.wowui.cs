using WowUI.Controls;
using WowUI.Core;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.AntDesign;

/// <summary>
/// Ant Design v5 Popconfirm (<c>AntPopconfirm.wowui</c> + <c>AntPopconfirm.wowui.cs</c>)
/// anchored confirmation popover with OK/Cancel actions, locale defaults, and Esc/outside-click dismissal.
/// </summary>
public partial class AntPopconfirm
{
    private readonly ScopedState<bool> _uncontrolledOpen = new(false);
    private NodeId _triggerNode = NodeId.None;
    private PortalOverlayManager? _activeOverlays;
    private NodeId _ownedPortalRoot = NodeId.None;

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

    /// <summary>Optional viewport rectangle for popup positioning (auto-detected from root arena bounds when unset).</summary>
    public LayoutRect ViewportRect { get; set; }

    /// <summary>Effective visibility state.</summary>
    public bool IsOpen => Open ?? _uncontrolledOpen.Value;

    /// <summary>Active portal entry while open.</summary>
    public OverlayEntry? ActiveOverlay { get; private set; }

    /// <summary>Opens or closes the popconfirm programmatically.</summary>
    public void SetOpen(bool open)
    {
        if (Disabled && open) return;
        if (!Open.HasValue) _uncontrolledOpen.Value = open;
        SyncOverlay();
        OnOpenChange?.Invoke(open);
    }

    /// <summary>Confirms and closes the popconfirm programmatically.</summary>
    public void Confirm()
    {
        OnConfirm?.Invoke();
        SetOpen(false);
    }

    /// <summary>Cancels and closes the popconfirm programmatically.</summary>
    public void Cancel()
    {
        OnCancel?.Invoke();
        SetOpen(false);
    }

    partial void OnBuilding(ref ComponentMountContext ctx, ref DisposableBag disposables)
    {
        AttachArena(ctx.Arena);
        _uncontrolledOpen.Attach(ref disposables);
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
            _ownedPortalRoot = arena.CreateNode(ElementTag.Portal, "ant-popconfirm-portal");
            arena.AppendChild(rootNode, _ownedPortalRoot);
            var ownedOverlays = new PortalOverlayManager(arena, _ownedPortalRoot);
            _activeOverlays = ownedOverlays;
            disposables.Add(ownedOverlays);
        }

        var scheduler = ReactiveScheduler.Current;
        disposables.Add(new ReactiveEffect(() =>
        {
            _ = IsOpen;
            if (arena.IsAlive(rootNode)) SyncOverlay();
        }, scheduler));

        disposables.Add(new ActionDisposable(() =>
        {
            CloseOverlayCore();
            _activeOverlays = null;
            _ownedPortalRoot = NodeId.None;
        }));

        BindConfigThemeIfPresent(arena, rootNode, ref disposables);
    }

    protected override void RegisterOwnStyleSheet(NodeArena arena, in ResolvedTheme theme, StyleSheetCache cache, ConfigProvider? config)
    {
        var token = PopconfirmToken.FromAlias(theme.Alias);
        ActiveStyleSheet = RegisterGeneratedStyleSheet(arena, in theme, in token, cache, 0u);
        if (ActiveOverlay is { IsOpen: true } overlay && arena.IsAlive(overlay.ContentNode))
        {
            StyleResolver.ResolveTree(arena, overlay.ContentNode);
        }
    }

    private void SyncOverlay()
    {
        if (IsOpen && !Disabled) OpenOverlayCore();
        else CloseOverlayCore();
    }

    private void OpenOverlayCore()
    {
        if (ActiveOverlay is not null || MountedArena is not { } arena || _activeOverlays is null || _triggerNode.IsNone) return;

        var locale = AntConfigContext.GetLocale(arena, RootNode);
        var clsInner = CssAtomRegistry.Intern("ant-popconfirm-inner");
        var clsMsg = CssAtomRegistry.Intern("ant-popconfirm-message");
        var clsIcon = CssAtomRegistry.Intern("ant-popconfirm-icon");
        var clsBody = CssAtomRegistry.Intern("ant-popconfirm-body");
        var clsTitle = CssAtomRegistry.Intern("ant-popconfirm-title");
        var clsDesc = CssAtomRegistry.Intern("ant-popconfirm-description");
        var clsBtns = CssAtomRegistry.Intern("ant-popconfirm-buttons");

        ActiveOverlay = _activeOverlays.OpenAnchored(
            kind: OverlayKind.Popover,
            anchorNode: _triggerNode,
            viewportRect: ResolveViewportRect(ViewportRect),
            popupWidth: 240f,
            popupHeight: string.IsNullOrEmpty(Description) ? 88f : 114f,
            placement: Placement,
            offset: 8f,
            renderContent: (ref ComponentMountContext c, NodeId host, NodeId before, ref DisposableBag d) =>
            {
                var inner = c.CreateElement(ElementTag.Div, "ant-popconfirm-inner");
                StyleResolver.SetNodeScope(arena, inner, StyleKey.ScopeId);
                arena.ToggleClass(inner, clsInner, true);
                c.AttachChild(host, inner, before);
                SemanticsTree.SetSemantics(
                    arena,
                    inner,
                    role: AriaRole ?? SemanticsRole.Dialog,
                    name: AriaLabel ?? (!string.IsNullOrEmpty(Title) ? Title : "Confirm"),
                    helpText: AriaHelpText ?? Description);

                var msg = c.CreateElement(ElementTag.Div, "ant-popconfirm-message");
                StyleResolver.SetNodeScope(arena, msg, StyleKey.ScopeId);
                arena.ToggleClass(msg, clsMsg, true);
                arena.AppendChild(inner, msg);

                if (Icon != AntIconName.None)
                {
                    var iconWrap = c.CreateElement(ElementTag.Div, "ant-popconfirm-icon");
                    StyleResolver.SetNodeScope(arena, iconWrap, StyleKey.ScopeId);
                    arena.ToggleClass(iconWrap, clsIcon, true);
                    arena.AppendChild(msg, iconWrap);
                    c.MountChild(new AntIcon { Name = Icon, Size = 16f }, iconWrap, ref d);
                }

                var body = c.CreateElement(ElementTag.Div, "ant-popconfirm-body");
                StyleResolver.SetNodeScope(arena, body, StyleKey.ScopeId);
                arena.ToggleClass(body, clsBody, true);
                arena.AppendChild(msg, body);

                var titleNode = c.CreateText(body, Title, "ant-popconfirm-title");
                StyleResolver.SetNodeScope(arena, titleNode, StyleKey.ScopeId);
                arena.ToggleClass(titleNode, clsTitle, true);

                if (!string.IsNullOrEmpty(Description))
                {
                    var descNode = c.CreateText(body, Description!, "ant-popconfirm-description");
                    StyleResolver.SetNodeScope(arena, descNode, StyleKey.ScopeId);
                    arena.ToggleClass(descNode, clsDesc, true);
                }

                var btns = c.CreateElement(ElementTag.Div, "ant-popconfirm-buttons");
                StyleResolver.SetNodeScope(arena, btns, StyleKey.ScopeId);
                arena.ToggleClass(btns, clsBtns, true);
                arena.AppendChild(inner, btns);

                var theme = CurrentTheme;
                var cache = ResolveStyleCache();
                if (ShowCancel)
                {
                    var cancelBtn = new AntButton { Text = CancelText ?? locale.CancelText, Size = AntButtonSize.Small, OnClick = Cancel };
                    c.MountChild(cancelBtn, btns, ref d);
                    cancelBtn.ApplyTheme(arena, in theme, cache);
                }

                var okBtn = new AntButton { Text = OkText ?? locale.OkText, Type = OkType, Size = AntButtonSize.Small, OnClick = Confirm };
                c.MountChild(okBtn, btns, ref d);
                okBtn.ApplyTheme(arena, in theme, cache);

                StyleResolver.ResolveTree(arena, inner);
            },
            onClosed: (_, reason) =>
            {
                ActiveOverlay = null;
                if (reason is not OverlayDismissReason.Programmatic and not OverlayDismissReason.OverlayLayerDisposed)
                {
                    if (!Open.HasValue) _uncontrolledOpen.Value = false;
                    OnCancel?.Invoke();
                    OnOpenChange?.Invoke(false);
                }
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

    private void HandleTriggerClick()
    {
        if (Disabled) return;
        SetOpen(!IsOpen);
    }
}
