using WowUI.Controls;
using WowUI.Core;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.ArcDesign;

/// <summary>
/// Ctrl+Tab keyboard IDE pane switcher overlay (<c>ArcDockPaneSwitcher.wowui</c> + <c>ArcDockPaneSwitcher.wowui.cs</c>)
/// mounted in a centered <see cref="PortalOverlayManager"/> modal layer with Next/Previous cycling,
/// Enter/click commit, and Escape/outside-click dismissal.
/// </summary>
public partial class ArcDockPaneSwitcher
{
    private static readonly ushort ClsSurface = CssAtomRegistry.Intern("arc-dock-switcher-surface");
    private static readonly ushort ClsHeader = CssAtomRegistry.Intern("arc-dock-switcher-header");
    private static readonly ushort ClsHeading = CssAtomRegistry.Intern("arc-dock-switcher-heading");
    private static readonly ushort ClsHint = CssAtomRegistry.Intern("arc-dock-switcher-hint");
    private static readonly ushort ClsDivider = CssAtomRegistry.Intern("arc-dock-switcher-divider");
    private static readonly ushort ClsList = CssAtomRegistry.Intern("arc-dock-switcher-list");
    private static readonly ushort ClsItem = CssAtomRegistry.Intern("arc-dock-switcher-item");
    private static readonly ushort ClsItemSelected = CssAtomRegistry.Intern("arc-dock-switcher-item-selected");
    private static readonly ushort ClsItemLeft = CssAtomRegistry.Intern("arc-dock-switcher-item-left");
    private static readonly ushort ClsItemTitle = CssAtomRegistry.Intern("arc-dock-switcher-item-title");
    private static readonly ushort ClsItemSub = CssAtomRegistry.Intern("arc-dock-switcher-item-sub");
    private static readonly ushort ClsFooter = CssAtomRegistry.Intern("arc-dock-switcher-footer");
    private static readonly ushort ClsEmpty = CssAtomRegistry.Intern("arc-dock-switcher-empty");

    private PortalOverlayManager? _overlayManager;
    private PortalOverlayManager? _activeOverlays;
    private NodeId _ownedPortalRoot = NodeId.None;
    private OverlayEntry? _openEntry;
    private readonly List<NodeId> _rowNodes = new(8);
    private NodeId _footerTextNode = NodeId.None;
    private ColorRgba _scrimBg = ArcNeutralColors.Light.Scrim;
    private bool _closingInternally;

    /// <summary>Optional external <see cref="PortalOverlayManager"/>; falls back to an owned portal host.</summary>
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

    /// <summary>Optional callback invoked when <see cref="Open"/> transitions due to commit or dismissal.</summary>
    public Action<bool>? OnOpenChange { get; set; }

    /// <summary>Mounted switcher dialog surface node inside the portal while open, or <see cref="NodeId.None"/>.</summary>
    public NodeId SwitcherNode { get; private set; } = NodeId.None;

    /// <summary>Clamped active selection index within <see cref="Panes"/>, or <c>-1</c> when empty.</summary>
    public int EffectiveSelectedIndex => NormalizeIndex(SelectedIndex, Panes?.Count ?? 0);

    /// <summary>Currently highlighted <see cref="ArcDockPaneModel"/>, or <see langword="null"/> when empty.</summary>
    public ArcDockPaneModel? SelectedPane
    {
        get
        {
            var panes = Panes;
            var idx = EffectiveSelectedIndex;
            return panes is not null && idx >= 0 && idx < panes.Count ? panes[idx] : null;
        }
    }

    /// <summary>Advances selection to the next pane, wrapping from the last pane to the first.</summary>
    public void Next()
    {
        var count = Panes?.Count ?? 0;
        if (count <= 0)
        {
            SelectedIndex = 0;
            return;
        }
        var current = NormalizeIndex(SelectedIndex, count);
        SelectedIndex = (current + 1) % count;
    }

    /// <summary>Moves selection to the previous pane, wrapping from the first pane to the last.</summary>
    public void Previous()
    {
        var count = Panes?.Count ?? 0;
        if (count <= 0)
        {
            SelectedIndex = 0;
            return;
        }
        var current = NormalizeIndex(SelectedIndex, count);
        SelectedIndex = (current - 1 + count) % count;
    }

    /// <summary>
    /// Commits the currently selected pane, closes the switcher, invokes <see cref="OnSelectPane"/>
    /// and <see cref="OnOpenChange"/>, and returns the selected pane ID (or <see langword="null"/> when empty).
    /// </summary>
    public string? Commit()
    {
        var chosen = SelectedPane;
        var wasOpen = Open;
        CloseOverlayCore();
        Open = false;
        if (wasOpen)
        {
            OnOpenChange?.Invoke(false);
        }
        if (chosen is not null)
        {
            OnSelectPane?.Invoke(chosen.PaneId);
            return chosen.PaneId;
        }
        return null;
    }

    /// <summary>Dismisses the switcher without changing the active pane.</summary>
    public void Dismiss()
    {
        var wasOpen = Open;
        CloseOverlayCore();
        Open = false;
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
            _ownedPortalRoot = arena.CreateNode(ElementTag.Portal, "arc-dock-switcher-portal");
            arena.AppendChild(rootNode, _ownedPortalRoot);
            _activeOverlays = new PortalOverlayManager(arena, _ownedPortalRoot);
        }

        var scheduler = ReactiveScheduler.Current;
        disposables.Add(new ReactiveEffect(() =>
        {
            var isOpen = Open;
            _ = Panes;
            if (!arena.IsAlive(rootNode)) return;
            if (isOpen)
            {
                CloseOverlayCore();
                OpenOverlayCore();
            }
            else
            {
                CloseOverlayCore();
            }
        }, scheduler));

        disposables.Add(new ReactiveEffect(() =>
        {
            var idx = EffectiveSelectedIndex;
            if (!arena.IsAlive(rootNode)) return;
            SyncSelectionVisuals(arena, idx);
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
        var token = ArcDockToken.FromTheme(in theme, config, out var patchHash);
        _scrimBg = token.ScrimBg;
        ActiveStyleSheet = RegisterGeneratedStyleSheet(arena, in theme, in token, cache, patchHash);

        if (_openEntry is { IsOpen: true } entry)
        {
            if (!entry.BackdropNode.IsNone && arena.IsAlive(entry.BackdropNode))
            {
                arena.GetVisualStyle(entry.BackdropNode).BackgroundRgba = _scrimBg.Packed;
                arena.MarkDirty(entry.BackdropNode, DirtyFlags.Paint);
            }
            if (!SwitcherNode.IsNone && arena.IsAlive(SwitcherNode))
            {
                ApplyExtendedLayoutTree(arena, SwitcherNode, in token);
                StyleResolver.ResolveTree(arena, SwitcherNode);
            }
        }
    }

    private void OpenOverlayCore()
    {
        if (MountedArena is not { } arena || _activeOverlays is null) return;

        var theme = CurrentTheme;
        var token = ArcDockToken.FromTheme(in theme, Config, out _);
        _scrimBg = token.ScrimBg;
        var cache = ResolveStyleCache();
        var scopeId = StyleKey.ScopeId;

        var options = new OverlayOptions
        {
            Kind = OverlayKind.Modal,
            DebugName = "ArcDockPaneSwitcherPortal",
            ShowBackdrop = true,
            BackdropColor = _scrimBg,
            DismissOnClickOutside = true,
            DismissOnEscape = true,
            BlockUnderlyingPointerEvents = true,
            RestoreFocusOnClose = true,
            AutoFocusFirstTabbable = true,
            CenterInViewport = true,
            Width = 380f,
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
                    OnOpenChange?.Invoke(false);
                }
            }
        };

        _openEntry = _activeOverlays.Open(options, (ref ComponentMountContext c, NodeId host, NodeId before, ref DisposableBag d) =>
        {
            _rowNodes.Clear();
            var surface = c.CreateElement(ElementTag.Div, "arc-dock-switcher-surface");
            StyleResolver.SetNodeScope(arena, surface, scopeId);
            arena.ToggleClass(surface, ClsSurface, true);
            arena.SetTabIndex(surface, 0);
            c.AttachChild(host, surface, before);
            SwitcherNode = surface;

            SemanticsTree.SetSemantics(
                arena,
                surface,
                role: AriaRole ?? SemanticsRole.Dialog,
                name: AriaLabel ?? "Switch pane",
                helpText: AriaHelpText ?? "Press Tab or arrows to choose a pane and Enter to switch");

            void HandleSurfaceKeyDown(RoutedEvent evt) => OnSwitcherKeyDown(evt);
            arena.AddEventListener(surface, EventKind.KeyDown, HandleSurfaceKeyDown);
            d.Add(new ActionDisposable(() =>
            {
                if (arena.IsAlive(surface))
                {
                    arena.RemoveEventListener(surface, EventKind.KeyDown, HandleSurfaceKeyDown);
                }
                ClearHandles();
            }));

            var header = c.CreateElement(ElementTag.Div, "arc-dock-switcher-header");
            StyleResolver.SetNodeScope(arena, header, scopeId);
            arena.ToggleClass(header, ClsHeader, true);
            arena.AppendChild(surface, header);

            var heading = c.CreateText(header, "Active Panes", "arc-dock-switcher-heading");
            StyleResolver.SetNodeScope(arena, heading, scopeId);
            arena.ToggleClass(heading, ClsHeading, true);

            var hint = c.CreateText(header, "Ctrl+Tab / Enter", "arc-dock-switcher-hint");
            StyleResolver.SetNodeScope(arena, hint, scopeId);
            arena.ToggleClass(hint, ClsHint, true);

            var divTop = c.CreateElement(ElementTag.Div, "arc-dock-switcher-divider");
            StyleResolver.SetNodeScope(arena, divTop, scopeId);
            arena.ToggleClass(divTop, ClsDivider, true);
            arena.AppendChild(surface, divTop);

            var listNode = c.CreateElement(ElementTag.Div, "arc-dock-switcher-list");
            StyleResolver.SetNodeScope(arena, listNode, scopeId);
            arena.ToggleClass(listNode, ClsList, true);
            arena.AppendChild(surface, listNode);
            SemanticsTree.SetSemantics(arena, listNode, role: SemanticsRole.List, name: "Panes");

            var panes = Panes;
            var activeIdx = EffectiveSelectedIndex;
            if (panes is null || panes.Count == 0)
            {
                var empty = c.CreateText(listNode, "No open panes", "arc-dock-switcher-empty");
                StyleResolver.SetNodeScope(arena, empty, scopeId);
                arena.ToggleClass(empty, ClsEmpty, true);
            }
            else
            {
                for (var i = 0; i < panes.Count; i++)
                {
                    var capturedIdx = i;
                    var pane = panes[i];
                    var row = c.CreateElement(ElementTag.Button, "arc-dock-switcher-item");
                    StyleResolver.SetNodeScope(arena, row, scopeId);
                    arena.ToggleClass(row, ClsItem, true);
                    arena.ToggleClass(row, ClsItemSelected, i == activeIdx);
                    arena.SetStateFlag(row, ElementStateFlags.Selected, i == activeIdx);
                    arena.SetTabIndex(row, 0);
                    arena.AppendChild(listNode, row);
                    _rowNodes.Add(row);

                    SemanticsTree.SetSemantics(
                        arena,
                        row,
                        role: SemanticsRole.ListItem,
                        name: pane.Title,
                        isFocusable: true,
                        isChecked: i == activeIdx);

                    var left = c.CreateElement(ElementTag.Div, "arc-dock-switcher-item-left");
                    StyleResolver.SetNodeScope(arena, left, scopeId);
                    arena.ToggleClass(left, ClsItemLeft, true);
                    arena.AppendChild(row, left);

                    if (pane.Icon != ArcIconName.None)
                    {
                        var icon = new ArcIcon { Name = pane.Icon, Size = 14f };
                        c.MountChild(icon, left, ref d);
                        icon.ApplyTheme(arena, in theme, cache);
                    }

                    var titleNode = c.CreateText(left, pane.Title, "arc-dock-switcher-item-title");
                    StyleResolver.SetNodeScope(arena, titleNode, scopeId);
                    arena.ToggleClass(titleNode, ClsItemTitle, true);

                    if (!string.IsNullOrWhiteSpace(pane.Subtitle))
                    {
                        var subNode = c.CreateText(row, pane.Subtitle, "arc-dock-switcher-item-sub");
                        StyleResolver.SetNodeScope(arena, subNode, scopeId);
                        arena.ToggleClass(subNode, ClsItemSub, true);
                    }

                    void HandleRowClick(RoutedEvent _)
                    {
                        SelectedIndex = capturedIdx;
                        Commit();
                    }

                    arena.AddEventListener(row, EventKind.Click, HandleRowClick);
                    d.Add(new ActionDisposable(() =>
                    {
                        if (arena.IsAlive(row))
                        {
                            arena.RemoveEventListener(row, EventKind.Click, HandleRowClick);
                        }
                    }));
                }
            }

            var divBottom = c.CreateElement(ElementTag.Div, "arc-dock-switcher-divider");
            StyleResolver.SetNodeScope(arena, divBottom, scopeId);
            arena.ToggleClass(divBottom, ClsDivider, true);
            arena.AppendChild(surface, divBottom);

            var footer = c.CreateElement(ElementTag.Div, "arc-dock-switcher-footer");
            StyleResolver.SetNodeScope(arena, footer, scopeId);
            arena.ToggleClass(footer, ClsFooter, true);
            arena.AppendChild(surface, footer);

            var initialSub = SelectedPane is { } sel
                ? (!string.IsNullOrWhiteSpace(sel.Subtitle) ? sel.Subtitle : sel.PaneId)
                : string.Empty;
            var footerText = c.CreateText(footer, initialSub, "arc-dock-switcher-hint");
            StyleResolver.SetNodeScope(arena, footerText, scopeId);
            arena.ToggleClass(footerText, ClsHint, true);
            _footerTextNode = footerText;

            ApplyExtendedLayoutTree(arena, surface, in token);
            StyleResolver.ResolveTree(arena, surface);
        });
    }

    private void SyncSelectionVisuals(NodeArena arena, int activeIndex)
    {
        for (var i = 0; i < _rowNodes.Count; i++)
        {
            var node = _rowNodes[i];
            if (!node.IsNone && arena.IsAlive(node))
            {
                var isSelected = i == activeIndex;
                arena.ToggleClass(node, ClsItemSelected, isSelected);
                arena.SetStateFlag(node, ElementStateFlags.Selected, isSelected);
            }
        }

        if (!_footerTextNode.IsNone && arena.IsAlive(_footerTextNode))
        {
            var sel = SelectedPane;
            var text = sel is not null
                ? (!string.IsNullOrWhiteSpace(sel.Subtitle) ? sel.Subtitle : sel.PaneId)
                : string.Empty;
            arena.SetText(_footerTextNode, text);
        }

        if (!SwitcherNode.IsNone && arena.IsAlive(SwitcherNode))
        {
            StyleResolver.ResolveTree(arena, SwitcherNode);
        }
    }

    private void OnSwitcherKeyDown(RoutedEvent evt)
    {
        var key = (VirtualKey)evt.KeyCode;
        switch (key)
        {
            case VirtualKey.Tab:
                if ((evt.Modifiers & KeyModifiers.Shift) != 0) Previous();
                else Next();
                evt.PreventDefault();
                evt.StopPropagation();
                break;
            case VirtualKey.Down:
            case VirtualKey.Right:
                Next();
                evt.PreventDefault();
                evt.StopPropagation();
                break;
            case VirtualKey.Up:
            case VirtualKey.Left:
                Previous();
                evt.PreventDefault();
                evt.StopPropagation();
                break;
            case VirtualKey.Enter:
            case VirtualKey.Space:
                Commit();
                evt.PreventDefault();
                evt.StopPropagation();
                break;
            case VirtualKey.Escape:
                Dismiss();
                evt.PreventDefault();
                evt.StopPropagation();
                break;
        }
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
        SwitcherNode = NodeId.None;
        _footerTextNode = NodeId.None;
        _rowNodes.Clear();
    }

    private static int NormalizeIndex(int index, int count)
    {
        if (count <= 0) return -1;
        return ((index % count) + count) % count;
    }
}
