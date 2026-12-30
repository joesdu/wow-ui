using WowUI.Controls;
using WowUI.Core;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.ArcDesign;

/// <summary>
/// Split action button (<c>ArcSplitButton.wowui</c> + <c>ArcSplitButton.wowui.cs</c>) pairing a primary
/// action button with a secondary dropdown trigger. Anchors its dropdown menu through
/// <see cref="PortalOverlayManager"/> when provided, or renders a crisp inline dropdown panel otherwise.
/// </summary>
public partial class ArcSplitButton
{
    private static readonly ushort ClassPortalMenu = CssAtomRegistry.Intern("arc-split-portal-menu");
    private static readonly ushort ClassMenuItem = CssAtomRegistry.Intern("arc-split-menu-item");
    private static readonly ushort ClassMenuItemDanger = CssAtomRegistry.Intern("arc-split-menu-item-danger");
    private static readonly ushort ClassMenuLabel = CssAtomRegistry.Intern("arc-split-menu-label");
    private static readonly ushort ClassMenuShortcut = CssAtomRegistry.Intern("arc-split-menu-shortcut");

    private NodeId _anchorNode = NodeId.None;
    private NodeId _portalMenuNode = NodeId.None;
    private PortalOverlayManager? _openOverlayHost;
    private bool _suppressCloseNotify;

    /// <summary>Optional viewport rectangle for portal dropdown placement (auto-detected when unset).</summary>
    public LayoutRect ViewportRect { get; set; }

    /// <summary>Active portal overlay entry while open via <see cref="OverlayManager"/>, or <see langword="null"/>.</summary>
    public OverlayEntry? ActiveOverlay { get; private set; }

    /// <summary>True when either <see cref="Disabled"/> or the ambient <see cref="ArcThemeProvider"/> is disabled.</summary>
    public bool EffectiveDisabled => Disabled || AmbientDisabled;

    internal IReadOnlyList<ArcButtonItem> SafeMenuItems => MenuItems ?? [];

    private float ResolvedIconSize => Size switch
    {
        ArcControlSize.Small => 13f,
        ArcControlSize.Large => 18f,
        _ => 15f
    };

    /// <summary>Opens or closes the secondary dropdown menu and notifies <see cref="OnMenuOpenChange"/>.</summary>
    public void SetMenuOpen(bool open)
    {
        if (EffectiveDisabled && open) return;
        if (MenuOpen == open) return;
        MenuOpen = open;
        SyncPortalOverlay();
        OnMenuOpenChange?.Invoke(open);
    }

    /// <summary>Selects <paramref name="item"/> when enabled, closes the menu, and invokes <see cref="OnMenuItemClick"/>.</summary>
    public void SelectMenuItem(ArcButtonItem item)
    {
        ArgumentNullException.ThrowIfNull(item);
        if (EffectiveDisabled || item.Disabled) return;
        SetMenuOpen(false);
        OnMenuItemClick?.Invoke(item);
    }

    partial void OnBuilding(ref ComponentMountContext ctx, ref DisposableBag disposables)
    {
        AttachArena(ctx.Arena);
    }

    partial void OnBuilt(ref ComponentMountContext ctx, NodeId rootNode, ref DisposableBag disposables)
    {
        var arena = ctx.Arena;
        var scheduler = ReactiveScheduler.Current;

        disposables.Add(new ReactiveEffect(() =>
        {
            _ = MenuOpen;
            _ = OverlayManager;
            if (!arena.IsAlive(rootNode)) return;
            SyncPortalOverlay();
            ApplyRootSemantics(
                arena,
                rootNode,
                role: SemanticsRole.Group,
                name: string.IsNullOrEmpty(Text) ? "Split Button" : Text,
                value: MenuOpen ? "open" : "closed",
                isEnabled: !EffectiveDisabled);
        }, scheduler));

        disposables.Add(new ActionDisposable(ClosePortalOverlayCore));

        BindConfigThemeIfPresent(arena, rootNode, ref disposables);
    }

    protected override void RegisterOwnStyleSheet(
        NodeArena arena,
        in ResolvedTheme theme,
        StyleSheetCache cache,
        ArcConfigProvider? config)
    {
        var patch = config?.GlobalTokenOverride ?? default;
        var token = ArcButtonToken.FromAlias(theme.Alias, in patch);
        ActiveStyleSheet = RegisterGeneratedStyleSheet(arena, in theme, in token, cache, patch.GetHash());
        if (!_portalMenuNode.IsNone && arena.IsAlive(_portalMenuNode))
        {
            ApplyExtendedLayoutTree(arena, _portalMenuNode, in token);
            StyleResolver.ResolveTree(arena, _portalMenuNode);
        }
    }

    private PortalOverlayManager? EffectiveOverlayManager
        => OverlayManager ?? (MountedArena is { } arena ? PortalOverlayManager.TryGetForArena(arena) : null);

    private void SyncPortalOverlay()
    {
        var currentHost = EffectiveOverlayManager;
        if (_openOverlayHost is not null && !ReferenceEquals(_openOverlayHost, currentHost))
        {
            ClosePortalOverlayCore();
        }

        if (currentHost is null)
        {
            ClosePortalOverlayCore();
            return;
        }

        if (MenuOpen && !EffectiveDisabled)
        {
            OpenPortalOverlayCore(currentHost);
        }
        else
        {
            ClosePortalOverlayCore();
        }
    }

    private void OpenPortalOverlayCore(PortalOverlayManager overlays)
    {
        if (ActiveOverlay is not null || MountedArena is not { } arena || _anchorNode.IsNone || !arena.IsAlive(_anchorNode))
        {
            return;
        }

        var items = SafeMenuItems;
        var estimatedHeight = MathF.Max(40f, (items.Count * 32f) + 12f);
        var viewport = ResolveViewportRect(ViewportRect);

        _openOverlayHost = overlays;
        ActiveOverlay = overlays.OpenAnchored(
            kind: OverlayKind.Dropdown,
            anchorNode: _anchorNode,
            viewportRect: viewport,
            popupWidth: 196f,
            popupHeight: estimatedHeight,
            placement: OverlayPlacement.BottomRight,
            offset: 4f,
            autoFlip: true,
            autoShift: true,
            dismissOnClickOutside: true,
            dismissOnEscape: true,
            renderContent: (ref ComponentMountContext c, NodeId host, NodeId before, ref DisposableBag d) =>
            {
                var menuNode = c.CreateElement(ElementTag.Div, "arc-split-portal-menu");
                StyleResolver.SetNodeScope(arena, menuNode, StyleKey.ScopeId);
                arena.ToggleClass(menuNode, ClassPortalMenu, true);
                c.AttachChild(host, menuNode, before);
                _portalMenuNode = menuNode;

                for (var i = 0; i < items.Count; i++)
                {
                    var captured = items[i];
                    var itemNode = c.CreateElement(ElementTag.Button, "arc-split-menu-item");
                    StyleResolver.SetNodeScope(arena, itemNode, StyleKey.ScopeId);
                    arena.ToggleClass(itemNode, ClassMenuItem, true);
                    if (captured.Danger)
                    {
                        arena.ToggleClass(itemNode, ClassMenuItemDanger, true);
                    }
                    var itemDisabled = EffectiveDisabled || captured.Disabled;
                    arena.SetStateFlag(itemNode, ElementStateFlags.Disabled, itemDisabled);
                    arena.SetTabIndex(itemNode, itemDisabled ? null : 0);
                    arena.AppendChild(menuNode, itemNode);

                    if (captured.Icon != ArcIconName.None)
                    {
                        var iconComp = new ArcIcon { Name = captured.Icon, Size = 14f };
                        c.MountChild(iconComp, itemNode, ref d);
                        var theme = CurrentTheme;
                        iconComp.ApplyTheme(arena, in theme, ResolveStyleCache());
                    }

                    var labelNode = c.CreateText(itemNode, captured.Label, "arc-split-menu-label");
                    StyleResolver.SetNodeScope(arena, labelNode, StyleKey.ScopeId);
                    arena.ToggleClass(labelNode, ClassMenuLabel, true);

                    if (!string.IsNullOrEmpty(captured.Shortcut))
                    {
                        var scNode = c.CreateText(itemNode, captured.Shortcut, "arc-split-menu-shortcut");
                        StyleResolver.SetNodeScope(arena, scNode, StyleKey.ScopeId);
                        arena.ToggleClass(scNode, ClassMenuShortcut, true);
                    }

                    void OnItemClick(RoutedEvent evt)
                    {
                        evt.StopPropagation();
                        SelectMenuItem(captured);
                    }

                    arena.AddEventListener(itemNode, EventKind.Click, OnItemClick);
                    d.Add(new ActionDisposable(() =>
                    {
                        if (arena.IsAlive(itemNode))
                        {
                            arena.RemoveEventListener(itemNode, EventKind.Click, OnItemClick);
                        }
                    }));
                }

                var activeTheme = CurrentTheme;
                var activePatch = ResolveActiveConfigProvider()?.GlobalTokenOverride ?? default;
                var btnToken = ArcButtonToken.FromAlias(activeTheme.Alias, in activePatch);
                ApplyExtendedLayoutTree(arena, menuNode, in btnToken);
                StyleResolver.ResolveTree(arena, menuNode);
            },
            onClosed: (_, reason) =>
            {
                ActiveOverlay = null;
                _openOverlayHost = null;
                _portalMenuNode = NodeId.None;
                var wasOpen = MenuOpen;
                if (wasOpen)
                {
                    MenuOpen = false;
                }
                if (!_suppressCloseNotify && reason != OverlayDismissReason.OverlayLayerDisposed && wasOpen)
                {
                    OnMenuOpenChange?.Invoke(false);
                }
            });
    }

    private void ClosePortalOverlayCore()
    {
        if (ActiveOverlay is not null && _openOverlayHost is { } overlays)
        {
            var entry = ActiveOverlay;
            ActiveOverlay = null;
            _openOverlayHost = null;
            _portalMenuNode = NodeId.None;
            _suppressCloseNotify = true;
            try
            {
                overlays.Close(entry, OverlayDismissReason.Programmatic);
            }
            finally
            {
                _suppressCloseNotify = false;
            }
        }
        else
        {
            ActiveOverlay = null;
            _openOverlayHost = null;
            _portalMenuNode = NodeId.None;
        }
    }

    private void HandlePrimaryClick()
    {
        if (EffectiveDisabled) return;
        OnPrimaryClick?.Invoke();
    }

    private void HandleTriggerClick()
    {
        if (EffectiveDisabled) return;
        SetMenuOpen(!MenuOpen);
    }

    private void HandleKeyDown(RoutedEvent evt)
    {
        if (EffectiveDisabled) return;
        var key = (VirtualKey)evt.KeyCode;
        if (key == VirtualKey.Escape && MenuOpen)
        {
            evt.PreventDefault();
            SetMenuOpen(false);
        }
        else if (key == VirtualKey.Down && !MenuOpen)
        {
            evt.PreventDefault();
            SetMenuOpen(true);
        }
    }
}
