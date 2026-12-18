using WowUI.Controls;
using WowUI.Core;
using WowUI.Layout;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.ArcDesign;

/// <summary>Single action option rendered inside <see cref="ArcMobileActionSheet"/>.</summary>
public sealed record ArcMobileSheetAction(
    string Key,
    string Label,
    string? Description = null,
    ArcIconName Icon = ArcIconName.None,
    bool Destructive = false,
    bool Disabled = false);

/// <summary>
/// Touch-first mobile action sheet (<c>ArcMobileActionSheet.wowui</c> + <c>ArcMobileActionSheet.wowui.cs</c>)
/// with grouped options, destructive action tone, optional title/description header, separated cancel button,
/// backdrop scrim, and <see cref="PortalOverlayManager"/> integration.
/// </summary>
public partial class ArcMobileActionSheet
{
    private static readonly ushort ClsShell = CssAtomRegistry.Intern("arc-mobile-actionsheet-shell");
    private static readonly ushort ClsGroup = CssAtomRegistry.Intern("arc-mobile-actionsheet-group");
    private static readonly ushort ClsHeader = CssAtomRegistry.Intern("arc-mobile-actionsheet-header");
    private static readonly ushort ClsTitle = CssAtomRegistry.Intern("arc-mobile-actionsheet-title");
    private static readonly ushort ClsDesc = CssAtomRegistry.Intern("arc-mobile-actionsheet-desc");
    private static readonly ushort ClsDivider = CssAtomRegistry.Intern("arc-mobile-actionsheet-divider");
    private static readonly ushort ClsOption = CssAtomRegistry.Intern("arc-mobile-actionsheet-option");
    private static readonly ushort ClsOptionDanger = CssAtomRegistry.Intern("arc-mobile-actionsheet-option-danger");
    private static readonly ushort ClsOptionTextCol = CssAtomRegistry.Intern("arc-mobile-actionsheet-option-text-col");
    private static readonly ushort ClsOptionLabel = CssAtomRegistry.Intern("arc-mobile-actionsheet-option-label");
    private static readonly ushort ClsOptionLabelDanger = CssAtomRegistry.Intern("arc-mobile-actionsheet-option-label-danger");
    private static readonly ushort ClsOptionDesc = CssAtomRegistry.Intern("arc-mobile-actionsheet-option-desc");
    private static readonly ushort ClsCancel = CssAtomRegistry.Intern("arc-mobile-actionsheet-cancel");
    private static readonly ushort ClsCancelText = CssAtomRegistry.Intern("arc-mobile-actionsheet-cancel-text");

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

    /// <summary>Active portal overlay entry while open, or <see langword="null"/>.</summary>
    public OverlayEntry? ActiveOverlay => _openEntry;

    /// <summary>Mounted action-sheet surface node while open, or <see cref="NodeId.None"/>.</summary>
    public NodeId SheetNode { get; private set; } = NodeId.None;

    /// <summary>Selects <paramref name="action"/>, dismisses the sheet, and raises <see cref="OnSelect"/>.</summary>
    public void SelectAction(ArcMobileSheetAction action)
    {
        ArgumentNullException.ThrowIfNull(action);
        if (action.Disabled) return;

        CloseOverlayCore();
        Open = false;
        OnSelect?.Invoke(action);
    }

    /// <summary>Dismisses the action sheet and raises <see cref="OnCancel"/>.</summary>
    public void Cancel()
    {
        CloseOverlayCore();
        Open = false;
        OnCancel?.Invoke();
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
        else
        {
            _ownedPortalRoot = arena.CreateNode(ElementTag.Portal, "arc-mobile-actionsheet-portal");
            arena.AppendChild(rootNode, _ownedPortalRoot);
            _activeOverlays = new PortalOverlayManager(arena, _ownedPortalRoot);
        }

        var scheduler = ReactiveScheduler.Current;
        disposables.Add(new ReactiveEffect(() =>
        {
            var isOpen = Open;
            _ = Title;
            _ = Description;
            _ = Actions;
            _ = CancelText;
            if (!arena.IsAlive(rootNode)) return;

            CloseOverlayCore();
            if (isOpen)
            {
                OpenOverlayCore();
            }
        }, scheduler));

        disposables.Add(new ActionDisposable(() =>
        {
            CloseOverlayCore();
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

        if (_openEntry is { IsOpen: true } entry)
        {
            if (!entry.BackdropNode.IsNone && arena.IsAlive(entry.BackdropNode))
            {
                arena.GetVisualStyle(entry.BackdropNode).BackgroundRgba = _scrimBg.Packed;
                arena.MarkDirty(entry.BackdropNode, DirtyFlags.Paint);
            }
            if (!SheetNode.IsNone && arena.IsAlive(SheetNode))
            {
                var rect = ComputeSheetRect(in token);
                ApplyExtendedLayoutTree(arena, SheetNode, in token);
                ref var sheetExt = ref LayoutStyleTable.Edit(arena, SheetNode);
                sheetExt.Width = LayoutLength.Px(rect.Width);
                StyleResolver.ResolveTree(arena, SheetNode);
            }
        }
    }

    private LayoutRect ComputeSheetRect(in ArcMobileToken token)
    {
        var vp = ResolveViewportRect(ViewportRect);
        var width = MathF.Min(vp.Width, 480f);
        var optionCount = Actions?.Count ?? 0;
        var hasHeader = !string.IsNullOrEmpty(Title) || !string.IsNullOrEmpty(Description);
        var hasCancel = !string.IsNullOrEmpty(CancelText);
        var estimatedH = (hasHeader ? 56f : 0f)
            + optionCount * (token.TouchTargetHeight + 8f)
            + (hasCancel ? token.TouchTargetHeight + token.Gap : 0f)
            + token.PaddingY * 2f;
        var clampedH = MathF.Min(MathF.Max(120f, estimatedH), MathF.Max(120f, vp.Height * 0.85f));
        var x = vp.X + MathF.Max(0f, (vp.Width - width) * 0.5f);
        var y = vp.Y + MathF.Max(0f, vp.Height - clampedH);
        return new LayoutRect(x, y, width, clampedH);
    }

    private void OpenOverlayCore()
    {
        if (_openEntry is { IsOpen: true } || MountedArena is not { } arena || _activeOverlays is null)
        {
            return;
        }

        var theme = CurrentTheme;
        var global = ResolveArcToken(in theme, Config, out _);
        var token = ArcMobileToken.FromGlobal(in global);
        _scrimBg = token.Scrim;
        var cache = ResolveStyleCache();
        var scopeId = StyleKey.ScopeId;
        var rect = ComputeSheetRect(in token);

        var options = new OverlayOptions
        {
            Kind = OverlayKind.Drawer,
            DebugName = "ArcMobileActionSheetPortal",
            ShowBackdrop = true,
            BackdropColor = _scrimBg,
            DismissOnClickOutside = true,
            DismissOnEscape = true,
            BlockUnderlyingPointerEvents = true,
            RestoreFocusOnClose = true,
            AutoFocusFirstTabbable = true,
            InitialRect = rect,
            Width = rect.Width,
            Height = rect.Height,
            OnClosed = (entry, reason) =>
            {
                if (ReferenceEquals(_openEntry, entry))
                {
                    _openEntry = null;
                    SheetNode = NodeId.None;
                }

                if (!_closingInternally && reason != OverlayDismissReason.Programmatic && reason != OverlayDismissReason.OverlayLayerDisposed)
                {
                    Open = false;
                    OnCancel?.Invoke();
                }
            }
        };

        _openEntry = _activeOverlays.Open(options, (ref ComponentMountContext c, NodeId host, NodeId before, ref DisposableBag d) =>
        {
            var shell = c.CreateElement(ElementTag.Div, "arc-mobile-actionsheet-shell");
            StyleResolver.SetNodeScope(arena, shell, scopeId);
            arena.ToggleClass(shell, ClsShell, true);
            c.AttachChild(host, shell, before);
            SheetNode = shell;

            SemanticsTree.SetSemantics(
                arena,
                shell,
                role: AriaRole ?? SemanticsRole.Dialog,
                name: AriaLabel ?? (!string.IsNullOrEmpty(Title) ? Title : "Action sheet"),
                helpText: AriaHelpText ?? Description);

            var group = c.CreateElement(ElementTag.Div, "arc-mobile-actionsheet-group");
            StyleResolver.SetNodeScope(arena, group, scopeId);
            arena.ToggleClass(group, ClsGroup, true);
            arena.AppendChild(shell, group);

            var hasHeader = !string.IsNullOrEmpty(Title) || !string.IsNullOrEmpty(Description);
            if (hasHeader)
            {
                var header = c.CreateElement(ElementTag.Div, "arc-mobile-actionsheet-header");
                StyleResolver.SetNodeScope(arena, header, scopeId);
                arena.ToggleClass(header, ClsHeader, true);
                arena.AppendChild(group, header);

                if (!string.IsNullOrEmpty(Title))
                {
                    var titleNode = c.CreateText(header, Title, "arc-mobile-actionsheet-title");
                    StyleResolver.SetNodeScope(arena, titleNode, scopeId);
                    arena.ToggleClass(titleNode, ClsTitle, true);
                }

                if (!string.IsNullOrEmpty(Description))
                {
                    var descNode = c.CreateText(header, Description, "arc-mobile-actionsheet-desc");
                    StyleResolver.SetNodeScope(arena, descNode, scopeId);
                    arena.ToggleClass(descNode, ClsDesc, true);
                }
            }

            var actions = Actions;
            if (actions is not null)
            {
                for (var i = 0; i < actions.Count; i++)
                {
                    var action = actions[i];
                    if (hasHeader || i > 0)
                    {
                        var divider = c.CreateElement(ElementTag.Div, "arc-mobile-actionsheet-divider");
                        StyleResolver.SetNodeScope(arena, divider, scopeId);
                        arena.ToggleClass(divider, ClsDivider, true);
                        arena.AppendChild(group, divider);
                    }

                    var btn = c.CreateElement(ElementTag.Button, "arc-mobile-actionsheet-option");
                    StyleResolver.SetNodeScope(arena, btn, scopeId);
                    arena.ToggleClass(btn, ClsOption, true);
                    if (action.Destructive)
                    {
                        arena.ToggleClass(btn, ClsOptionDanger, true);
                    }
                    arena.SetStateFlag(btn, ElementStateFlags.Disabled, action.Disabled);
                    arena.SetTabIndex(btn, action.Disabled ? -1 : 0);
                    arena.AppendChild(group, btn);

                    SemanticsTree.SetSemantics(
                        arena,
                        btn,
                        role: SemanticsRole.Button,
                        name: action.Label,
                        helpText: action.Description,
                        isEnabled: !action.Disabled,
                        isFocusable: !action.Disabled);

                    if (action.Icon != ArcIconName.None)
                    {
                        var icon = new ArcIcon { Name = action.Icon, Size = 18f };
                        c.MountChild(icon, btn, ref d);
                        icon.ApplyTheme(arena, in theme, cache);
                    }

                    var textCol = c.CreateElement(ElementTag.Div, "arc-mobile-actionsheet-option-text-col");
                    StyleResolver.SetNodeScope(arena, textCol, scopeId);
                    arena.ToggleClass(textCol, ClsOptionTextCol, true);
                    arena.AppendChild(btn, textCol);

                    var labelNode = c.CreateText(textCol, action.Label, "arc-mobile-actionsheet-option-label");
                    StyleResolver.SetNodeScope(arena, labelNode, scopeId);
                    arena.ToggleClass(labelNode, ClsOptionLabel, true);
                    if (action.Destructive)
                    {
                        arena.ToggleClass(labelNode, ClsOptionLabelDanger, true);
                    }

                    if (!string.IsNullOrEmpty(action.Description))
                    {
                        var itemDesc = c.CreateText(textCol, action.Description, "arc-mobile-actionsheet-option-desc");
                        StyleResolver.SetNodeScope(arena, itemDesc, scopeId);
                        arena.ToggleClass(itemDesc, ClsOptionDesc, true);
                    }

                    var captured = action;
                    void HandleOptionClick(RoutedEvent _) => SelectAction(captured);
                    void HandleOptionKeyDown(RoutedEvent evt)
                    {
                        var key = (VirtualKey)evt.KeyCode;
                        if (key == VirtualKey.Enter || key == VirtualKey.Space)
                        {
                            evt.PreventDefault();
                            SelectAction(captured);
                        }
                    }

                    arena.AddEventListener(btn, EventKind.Click, HandleOptionClick);
                    arena.AddEventListener(btn, EventKind.KeyDown, HandleOptionKeyDown);
                    d.Add(new ActionDisposable(() =>
                    {
                        if (arena.IsAlive(btn))
                        {
                            arena.RemoveEventListener(btn, EventKind.Click, HandleOptionClick);
                            arena.RemoveEventListener(btn, EventKind.KeyDown, HandleOptionKeyDown);
                        }
                    }));
                }
            }

            if (!string.IsNullOrEmpty(CancelText))
            {
                var cancelBtn = c.CreateElement(ElementTag.Button, "arc-mobile-actionsheet-cancel");
                StyleResolver.SetNodeScope(arena, cancelBtn, scopeId);
                arena.ToggleClass(cancelBtn, ClsCancel, true);
                arena.SetTabIndex(cancelBtn, 0);
                arena.AppendChild(shell, cancelBtn);

                SemanticsTree.SetSemantics(
                    arena,
                    cancelBtn,
                    role: SemanticsRole.Button,
                    name: CancelText,
                    isEnabled: true,
                    isFocusable: true);

                var cancelLabel = c.CreateText(cancelBtn, CancelText, "arc-mobile-actionsheet-cancel-text");
                StyleResolver.SetNodeScope(arena, cancelLabel, scopeId);
                arena.ToggleClass(cancelLabel, ClsCancelText, true);

                void HandleCancelClick(RoutedEvent _) => Cancel();
                void HandleCancelKeyDown(RoutedEvent evt)
                {
                    var key = (VirtualKey)evt.KeyCode;
                    if (key == VirtualKey.Enter || key == VirtualKey.Space)
                    {
                        evt.PreventDefault();
                        Cancel();
                    }
                }

                arena.AddEventListener(cancelBtn, EventKind.Click, HandleCancelClick);
                arena.AddEventListener(cancelBtn, EventKind.KeyDown, HandleCancelKeyDown);
                d.Add(new ActionDisposable(() =>
                {
                    if (arena.IsAlive(cancelBtn))
                    {
                        arena.RemoveEventListener(cancelBtn, EventKind.Click, HandleCancelClick);
                        arena.RemoveEventListener(cancelBtn, EventKind.KeyDown, HandleCancelKeyDown);
                    }
                }));
            }

            ApplyExtendedLayoutTree(arena, shell, in token);
            ref var shellExt = ref LayoutStyleTable.Edit(arena, shell);
            shellExt.Width = LayoutLength.Px(rect.Width);
            StyleResolver.ResolveTree(arena, shell);
            d.Add(new ActionDisposable(() => SheetNode = NodeId.None));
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
        SheetNode = NodeId.None;
    }
}
