using System.Globalization;
using WowUI.Controls;
using WowUI.Core;
using WowUI.DevTools.Protocol;
using WowUI.Layout;
using WowUI.Style;

namespace WowUI.DevTools;

/// <summary>Active inspection tab displayed inside <see cref="InAppDevToolsPanel"/>.</summary>
public enum DevToolsTab : byte
{
    /// <summary>Interactive element tree, 4-layer box model readout, and quick inline style tweaks.</summary>
    Elements = 0,

    /// <summary>Active theme hash, algorithms, semantic color swatches, and one-click theme switcher.</summary>
    Tokens = 1,

    /// <summary>Live FPS, frame time, 6-stage proportional bar breakdown, and RepaintBoundary hit rate.</summary>
    Perf = 2,

    /// <summary>Live managed heap, GC collections, NodeArena, StyleSheetCache, and GPU texture cache metrics.</summary>
    Memory = 3
}

/// <summary>Viewport docking edge for <see cref="InAppDevToolsPanel"/>.</summary>
public enum DevToolsDockPosition : byte
{
    /// <summary>Docked along the right edge of the viewport.</summary>
    Right = 0,

    /// <summary>Docked along the bottom edge of the viewport.</summary>
    Bottom = 1
}

/// <summary>
/// Native in-app F12 DevTools panel rendered 100% directly by WowUI on Vulkan/Impeller (zero HTML/browser).
/// Mounts into the host overlay layer with <see cref="NodeBoundaryFlags.RepaintBoundary"/>,
/// <see cref="PositionType.Fixed"/>, and high <c>z-index</c>; unmounts cleanly when closed so idle
/// steady-state frames stay 0 B / 0 GC.
/// </summary>
public sealed class InAppDevToolsPanel : WowComponent
{
    /// <summary>Component CSS scope key isolating DevTools panel styles from the inspected application.</summary>
    public static readonly ComponentStyleKey StyleKey = ComponentStyleKey.Register("WowUI.InAppDevToolsPanel");

    private const int PanelZIndex = 9000;
    private const float DefaultRightWidth = 376f;
    private const float DefaultBottomHeight = 256f;
    private const float BarTrackWidth = 334f;
    private const int MaxTreeRows = 64;

    private static readonly ushort ClassPanel = CssAtomRegistry.Intern("wdt-panel");
    private static readonly ushort ClassHeader = CssAtomRegistry.Intern("wdt-header");
    private static readonly ushort ClassTitle = CssAtomRegistry.Intern("wdt-title");
    private static readonly ushort ClassToolBtn = CssAtomRegistry.Intern("wdt-tool-btn");
    private static readonly ushort ClassToolBtnActive = CssAtomRegistry.Intern("wdt-tool-btn-active");
    private static readonly ushort ClassToolBtnMagenta = CssAtomRegistry.Intern("wdt-tool-btn-magenta");
    private static readonly ushort ClassCloseBtn = CssAtomRegistry.Intern("wdt-close-btn");
    private static readonly ushort ClassTabBar = CssAtomRegistry.Intern("wdt-tab-bar");
    private static readonly ushort ClassTabBtn = CssAtomRegistry.Intern("wdt-tab-btn");
    private static readonly ushort ClassTabBtnActive = CssAtomRegistry.Intern("wdt-tab-btn-active");
    private static readonly ushort ClassBody = CssAtomRegistry.Intern("wdt-body");
    private static readonly ushort ClassCard = CssAtomRegistry.Intern("wdt-card");
    private static readonly ushort ClassCardTitle = CssAtomRegistry.Intern("wdt-card-title");
    private static readonly ushort ClassTreeScroll = CssAtomRegistry.Intern("wdt-tree-scroll");
    private static readonly ushort ClassTreeRow = CssAtomRegistry.Intern("wdt-tree-row");
    private static readonly ushort ClassTreeRowSelected = CssAtomRegistry.Intern("wdt-tree-row-selected");
    private static readonly ushort ClassActionBtn = CssAtomRegistry.Intern("wdt-action-btn");
    private static readonly ushort ClassActionBtnActive = CssAtomRegistry.Intern("wdt-action-btn-active");
    private static readonly ushort ClassRow = CssAtomRegistry.Intern("wdt-row");
    private static readonly ushort ClassMetaText = CssAtomRegistry.Intern("wdt-meta-text");
    private static readonly ushort ClassMutedText = CssAtomRegistry.Intern("wdt-muted-text");
    private static readonly ushort ClassSwatchRow = CssAtomRegistry.Intern("wdt-swatch-row");

    private static readonly ColorRgba PanelBg = new(17, 20, 27, 244);
    private static readonly ColorRgba PanelBorder = new(48, 57, 74, 255);
    private static readonly ColorRgba CardBg = new(22, 27, 38, 255);
    private static readonly ColorRgba CardBorder = new(41, 50, 68, 255);
    private static readonly ColorRgba TreeBg = new(13, 17, 23, 255);
    private static readonly ColorRgba AccentBlue = new(64, 150, 255, 255);
    private static readonly ColorRgba AccentLightBlue = new(145, 202, 255, 255);
    private static readonly ColorRgba TextPrimary = new(230, 236, 245, 255);
    private static readonly ColorRgba TextMuted = new(142, 155, 176, 255);

    private static readonly ColorRgba StageInputColor = ColorRgba.FromHex("#597EF7");
    private static readonly ColorRgba StageReactiveColor = ColorRgba.FromHex("#B37FEB");
    private static readonly ColorRgba StageStyleColor = ColorRgba.FromHex("#F759AB");
    private static readonly ColorRgba StageLayoutColor = ColorRgba.FromHex("#FFA940");
    private static readonly ColorRgba StagePaintColor = ColorRgba.FromHex("#73D13D");
    private static readonly ColorRgba StageGpuColor = ColorRgba.FromHex("#36CFC9");

    private readonly DevToolsAgent _agent;
    private readonly Func<NodeId> _inspectedRootProvider;
    private readonly List<NodeId> _elementRowNodes = new(32);
    private readonly List<uint> _elementRowTargetIds = new(32);
    private readonly NodeId[] _tabButtons = new NodeId[4];

    private NodeArena? _arena;
    private ResolvedStyleSheet? _panelSheet;
    private NodeId _bodyContainer = NodeId.None;
    private NodeId _treeScrollNode = NodeId.None;
    private NodeId _boundsButton = NodeId.None;
    private NodeId _repaintButton = NodeId.None;
    private NodeId _closeButton = NodeId.None;
    private NodeId _themeLightButton = NodeId.None;
    private NodeId _themeDarkButton = NodeId.None;
    private NodeId _themeCompactButton = NodeId.None;
    private NodeId _opacityDownButton = NodeId.None;
    private NodeId _opacityUpButton = NodeId.None;
    private NodeId _resetStyleButton = NodeId.None;
    private NodeId _lastObservedSelected = NodeId.None;
    private bool _lastObservedBounds;
    private bool _lastObservedRepaint;
    private bool _isRefreshing;
    private bool _overlaySubscribed;
    private DevToolsTab _activeTab = DevToolsTab.Elements;
    private DevToolsDockPosition _dockPosition = DevToolsDockPosition.Right;
    private float _panelSize = DefaultRightWidth;

    /// <summary>Creates an unmounted native in-app DevTools panel bound to <paramref name="agent"/>.</summary>
    public InAppDevToolsPanel(DevToolsAgent agent, Func<NodeId> inspectedRootProvider)
    {
        _agent = agent ?? throw new ArgumentNullException(nameof(agent));
        _inspectedRootProvider = inspectedRootProvider ?? throw new ArgumentNullException(nameof(inspectedRootProvider));
    }

    /// <summary>True while this panel is mounted inside a <see cref="NodeArena"/>.</summary>
    public bool IsOpen => !RootNode.IsNone && _arena is not null && _arena.IsAlive(RootNode);

    /// <summary>Currently active tab inside the panel.</summary>
    public DevToolsTab ActiveTab => _activeTab;

    /// <summary>Dock edge (<see cref="DevToolsDockPosition.Right"/> or <see cref="DevToolsDockPosition.Bottom"/>).</summary>
    public DevToolsDockPosition DockPosition
    {
        get => _dockPosition;
        set
        {
            if (_dockPosition == value) return;
            _dockPosition = value;
            _panelSize = value == DevToolsDockPosition.Right ? DefaultRightWidth : DefaultBottomHeight;
            if (IsOpen && _arena is not null)
            {
                ApplyRootPositioning(_arena, RootNode);
                _agent.Pipeline.RequestFrame();
            }
        }
    }

    /// <summary>Width (for right dock) or height (for bottom dock) in logical pixels.</summary>
    public float PanelSize
    {
        get => _panelSize;
        set
        {
            var clamped = Math.Clamp(value, 200f, 720f);
            if (MathF.Abs(_panelSize - clamped) < 0.5f) return;
            _panelSize = clamped;
            if (IsOpen && _arena is not null)
            {
                ApplyRootPositioning(_arena, RootNode);
                _agent.Pipeline.RequestFrame();
            }
        }
    }

    /// <summary>Most recently captured snapshot displayed by this panel.</summary>
    public DevToolsFullSnapshotDto? LastSnapshot { get; private set; }

    /// <summary>Clickable tree row <see cref="NodeId"/>s currently rendered in the Elements tab.</summary>
    public IReadOnlyList<NodeId> ElementRowNodes => _elementRowNodes;

    /// <summary>Inspected target <see cref="NodeId"/> raw values corresponding to <see cref="ElementRowNodes"/>.</summary>
    public IReadOnlyList<uint> ElementRowTargetIds => _elementRowTargetIds;

    /// <summary>Node handle for the header close (<c>×</c>) button when mounted.</summary>
    public NodeId CloseButtonNode => _closeButton;

    /// <summary>Node handle for the header Layout Bounds toggle button when mounted.</summary>
    public NodeId LayoutBoundsButtonNode => _boundsButton;

    /// <summary>Node handle for the header Repaint Boundaries toggle button when mounted.</summary>
    public NodeId RepaintBoundariesButtonNode => _repaintButton;

    /// <summary>Node handle for the Elements tab <c>-Opacity</c> button when the Elements tab is active.</summary>
    public NodeId OpacityDownButtonNode => _opacityDownButton;

    /// <summary>Node handle for the Elements tab <c>+Opacity</c> button when the Elements tab is active.</summary>
    public NodeId OpacityUpButtonNode => _opacityUpButton;

    /// <summary>Node handle for the Elements tab <c>Reset</c> inline style button when the Elements tab is active.</summary>
    public NodeId ResetStyleButtonNode => _resetStyleButton;

    /// <summary>Invoked when the user clicks the panel's <c>×</c> close button.</summary>
    public Action? OnCloseRequested { get; set; }

    /// <summary>Invoked whenever the active tab changes.</summary>
    public Action<DevToolsTab>? OnTabChanged { get; set; }

    /// <summary>Returns the header tab button <see cref="NodeId"/> for <paramref name="tab"/>.</summary>
    public NodeId GetTabButtonNode(DevToolsTab tab) => _tabButtons[(int)tab];

    /// <summary>Returns the Tokens tab theme switch button <see cref="NodeId"/> (<c>light</c>, <c>dark</c>, or <c>compact</c>).</summary>
    public NodeId GetThemeButtonNode(string preset)
    {
        if (string.Equals(preset, "light", StringComparison.OrdinalIgnoreCase)) return _themeLightButton;
        if (string.Equals(preset, "dark", StringComparison.OrdinalIgnoreCase)) return _themeDarkButton;
        if (string.Equals(preset, "compact", StringComparison.OrdinalIgnoreCase)) return _themeCompactButton;
        return NodeId.None;
    }

    /// <summary>Switches to <paramref name="tab"/> and immediately refreshes its rendered native UI.</summary>
    public void SelectTab(DevToolsTab tab)
    {
        if (_activeTab != tab)
        {
            _activeTab = tab;
            OnTabChanged?.Invoke(tab);
        }

        if (IsOpen)
        {
            UpdateTabButtonStates();
            Refresh();
        }
    }

    /// <summary>Scrolls the Elements tree scrollport vertically by <paramref name="deltaY"/> logical pixels.</summary>
    public bool ScrollElementsTreeBy(float deltaY)
    {
        if (_arena is null || _treeScrollNode.IsNone || !_arena.IsAlive(_treeScrollNode))
        {
            return false;
        }

        var changed = LayoutStyleTable.ScrollBy(_arena, _treeScrollNode, 0f, deltaY);
        if (changed)
        {
            _agent.Pipeline.RequestFrame();
        }
        return changed;
    }

    /// <summary>Captures a fresh telemetry snapshot and re-renders the active tab's native WowUI controls.</summary>
    public void Refresh()
    {
        if (_isRefreshing || _arena is null || RootNode.IsNone || !_arena.IsAlive(RootNode))
        {
            return;
        }

        _isRefreshing = true;
        try
        {
            var inspectedRoot = _inspectedRootProvider();
            var snapshot = _agent.CaptureFullSnapshot(inspectedRoot);
            LastSnapshot = snapshot;

            _lastObservedSelected = _agent.Overlay.SelectedNode;
            _lastObservedBounds = _agent.Overlay.ShowLayoutBounds;
            _lastObservedRepaint = _agent.Overlay.ShowRepaintBoundaries;

            UpdateHeaderToggleStates();
            UpdateTabButtonStates();
            RebuildActiveTabBody(_arena, snapshot);

            StyleResolver.ResolveTree(_arena, RootNode);
            _arena.MarkDirty(RootNode, DirtyFlags.Layout | DirtyFlags.Paint);
            _agent.Pipeline.RequestFrame();
        }
        finally
        {
            _isRefreshing = false;
        }
    }

    /// <inheritdoc />
    protected override NodeId Build(ref ComponentMountContext ctx, ref DisposableBag disposables)
    {
        var arena = ctx.Arena;
        _arena = arena;
        _panelSheet ??= BuildPanelStyleSheet();
        StyleResolver.RegisterScopedStyleSheet(arena, _panelSheet);

        var root = CreateScopedNode(arena, ElementTag.Overlay, "InAppDevToolsPanel", ClassPanel);
        arena.SetBoundaries(root, NodeBoundaryFlags.RepaintBoundary | NodeBoundaryFlags.RelayoutBoundary);
        ApplyRootPositioning(arena, root);

        // Header bar: Title + Bounds + RB + Close (x)
        var header = CreateScopedNode(arena, ElementTag.Div, "DevToolsHeader", ClassHeader);
        arena.AppendChild(root, header);

        var title = CreateScopedNode(arena, ElementTag.Text, "DevToolsTitle", ClassTitle);
        arena.SetText(title, "WowUI F12 DevTools");
        arena.AppendChild(header, title);

        _boundsButton = CreateScopedNode(arena, ElementTag.Button, "DevToolsBoundsBtn", ClassToolBtn);
        arena.SetText(_boundsButton, "Bounds");
        arena.BindEvent(_boundsButton, EventKind.Click, () =>
        {
            _ = _agent.ExecuteCommand(new DevToolsCommandDto(
                "setOverlayFlags",
                ShowLayoutBounds: !_agent.Overlay.ShowLayoutBounds));
            Refresh();
        });
        arena.AppendChild(header, _boundsButton);

        _repaintButton = CreateScopedNode(arena, ElementTag.Button, "DevToolsRepaintBtn", ClassToolBtn);
        arena.SetText(_repaintButton, "RB");
        arena.BindEvent(_repaintButton, EventKind.Click, () =>
        {
            _ = _agent.ExecuteCommand(new DevToolsCommandDto(
                "setOverlayFlags",
                ShowRepaintBoundaries: !_agent.Overlay.ShowRepaintBoundaries));
            Refresh();
        });
        arena.AppendChild(header, _repaintButton);

        _closeButton = CreateScopedNode(arena, ElementTag.Button, "DevToolsCloseBtn", ClassCloseBtn);
        arena.SetText(_closeButton, "×");
        arena.BindEvent(_closeButton, EventKind.Click, () =>
        {
            var handler = OnCloseRequested;
            if (handler is not null)
            {
                handler();
            }
            else if (_arena is not null)
            {
                Unmount(_arena);
            }
        });
        arena.AppendChild(header, _closeButton);

        // 4 interactive tabs: Elements | Tokens | Perf | Memory
        var tabBar = CreateScopedNode(arena, ElementTag.Div, "DevToolsTabBar", ClassTabBar);
        arena.AppendChild(root, tabBar);

        AddTabButton(arena, tabBar, DevToolsTab.Elements, "Elements");
        AddTabButton(arena, tabBar, DevToolsTab.Tokens, "Tokens");
        AddTabButton(arena, tabBar, DevToolsTab.Perf, "Perf");
        AddTabButton(arena, tabBar, DevToolsTab.Memory, "Memory");

        // Tab content body
        _bodyContainer = CreateScopedNode(arena, ElementTag.Div, "DevToolsBody", ClassBody);
        LayoutStyleTable.Edit(arena, _bodyContainer).SetOverflow(OverflowMode.Hidden, OverflowMode.Hidden);
        arena.AppendChild(root, _bodyContainer);

        return root;
    }

    /// <inheritdoc />
    protected override void OnMounted()
    {
        if (!RootNode.IsNone)
        {
            _agent.ExcludedSubtreeRoot = RootNode;
        }

        if (!_overlaySubscribed)
        {
            _agent.Overlay.Changed += HandleOverlayChanged;
            _overlaySubscribed = true;
        }

        Refresh();
    }

    /// <inheritdoc />
    protected override void OnUnmounting()
    {
        if (_overlaySubscribed)
        {
            _agent.Overlay.Changed -= HandleOverlayChanged;
            _overlaySubscribed = false;
        }

        if (!RootNode.IsNone && _agent.ExcludedSubtreeRoot == RootNode)
        {
            _agent.ExcludedSubtreeRoot = NodeId.None;
        }

        _elementRowNodes.Clear();
        _elementRowTargetIds.Clear();
        _bodyContainer = NodeId.None;
        _treeScrollNode = NodeId.None;
        _boundsButton = NodeId.None;
        _repaintButton = NodeId.None;
        _closeButton = NodeId.None;
        _themeLightButton = NodeId.None;
        _themeDarkButton = NodeId.None;
        _themeCompactButton = NodeId.None;
        _opacityDownButton = NodeId.None;
        _opacityUpButton = NodeId.None;
        _resetStyleButton = NodeId.None;
        Array.Clear(_tabButtons);
        _arena = null;
        _agent.Pipeline.RequestFrame();
    }

    /// <inheritdoc />
    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            if (_arena is not null && !RootNode.IsNone && _arena.IsAlive(RootNode))
            {
                Unmount(_arena);
            }
            else if (_overlaySubscribed)
            {
                _agent.Overlay.Changed -= HandleOverlayChanged;
                _overlaySubscribed = false;
                if (!RootNode.IsNone && _agent.ExcludedSubtreeRoot == RootNode)
                {
                    _agent.ExcludedSubtreeRoot = NodeId.None;
                }
            }
        }
        base.Dispose(disposing);
    }

    private void HandleOverlayChanged()
    {
        if (_isRefreshing || !IsOpen)
        {
            return;
        }

        // Ignore high-frequency hover-only changes so pointer movement stays smooth;
        // refresh when selection or debug boundary toggles actually change.
        var selChanged = _agent.Overlay.SelectedNode != _lastObservedSelected;
        var boundsChanged = _agent.Overlay.ShowLayoutBounds != _lastObservedBounds;
        var rbChanged = _agent.Overlay.ShowRepaintBoundaries != _lastObservedRepaint;

        if (!selChanged && !boundsChanged && !rbChanged)
        {
            return;
        }

        if (selChanged && _activeTab == DevToolsTab.Elements)
        {
            Refresh();
            return;
        }

        _lastObservedSelected = _agent.Overlay.SelectedNode;
        _lastObservedBounds = _agent.Overlay.ShowLayoutBounds;
        _lastObservedRepaint = _agent.Overlay.ShowRepaintBoundaries;
        UpdateHeaderToggleStates();
        if (_arena is not null && !RootNode.IsNone && _arena.IsAlive(RootNode))
        {
            StyleResolver.ResolveNode(_arena, _boundsButton);
            StyleResolver.ResolveNode(_arena, _repaintButton);
        }
    }

    private void AddTabButton(NodeArena arena, NodeId tabBar, DevToolsTab tab, string label)
    {
        var btn = CreateScopedNode(arena, ElementTag.Button, $"DevToolsTab_{label}", ClassTabBtn);
        arena.SetText(btn, label);
        arena.BindEvent(btn, EventKind.Click, () => SelectTab(tab));
        arena.AppendChild(tabBar, btn);
        _tabButtons[(int)tab] = btn;
    }

    private void UpdateHeaderToggleStates()
    {
        if (_arena is null) return;
        if (!_boundsButton.IsNone && _arena.IsAlive(_boundsButton))
        {
            _arena.ToggleClass(_boundsButton, ClassToolBtnActive, _agent.Overlay.ShowLayoutBounds);
        }
        if (!_repaintButton.IsNone && _arena.IsAlive(_repaintButton))
        {
            _arena.ToggleClass(_repaintButton, ClassToolBtnMagenta, _agent.Overlay.ShowRepaintBoundaries);
        }
    }

    private void UpdateTabButtonStates()
    {
        if (_arena is null) return;
        for (var i = 0; i < _tabButtons.Length; i++)
        {
            var btn = _tabButtons[i];
            if (!btn.IsNone && _arena.IsAlive(btn))
            {
                _arena.ToggleClass(btn, ClassTabBtnActive, i == (int)_activeTab);
            }
        }
    }

    private void RebuildActiveTabBody(NodeArena arena, DevToolsFullSnapshotDto snapshot)
    {
        if (_bodyContainer.IsNone || !arena.IsAlive(_bodyContainer))
        {
            return;
        }

        ClearChildren(arena, _bodyContainer);
        _elementRowNodes.Clear();
        _elementRowTargetIds.Clear();
        _treeScrollNode = NodeId.None;
        _themeLightButton = NodeId.None;
        _themeDarkButton = NodeId.None;
        _themeCompactButton = NodeId.None;
        _opacityDownButton = NodeId.None;
        _opacityUpButton = NodeId.None;
        _resetStyleButton = NodeId.None;

        switch (_activeTab)
        {
            case DevToolsTab.Elements:
                BuildElementsTab(arena, _bodyContainer, snapshot);
                break;
            case DevToolsTab.Tokens:
                BuildTokensTab(arena, _bodyContainer, snapshot);
                break;
            case DevToolsTab.Perf:
                BuildPerfTab(arena, _bodyContainer, snapshot);
                break;
            case DevToolsTab.Memory:
                BuildMemoryTab(arena, _bodyContainer, snapshot);
                break;
        }
    }

    private void BuildElementsTab(NodeArena arena, NodeId parent, DevToolsFullSnapshotDto snapshot)
    {
        // 1. Scrollable Elements Tree
        var treeScroll = CreateScopedNode(arena, ElementTag.ScrollView, "DevToolsElementsTree", ClassTreeScroll);
        ref var treeScrollExt = ref LayoutStyleTable.Edit(arena, treeScroll);
        treeScrollExt.SetOverflow(OverflowMode.Hidden, OverflowMode.Scroll);
        treeScrollExt.HasFlexShrink = true;
        treeScrollExt.FlexShrink = 0f;
        arena.BindEvent(treeScroll, EventKind.Scroll, () => _ = ScrollElementsTreeBy(24f));
        arena.AppendChild(parent, treeScroll);
        _treeScrollNode = treeScroll;

        var selectedId = _agent.Overlay.SelectedNode.RawValue;
        ElementNodeDto? selectedDto = null;

        if (snapshot.RootElement is not null)
        {
            var added = 0;
            AppendElementTreeRows(arena, treeScroll, snapshot.RootElement, depth: 0, selectedId, ref selectedDto, ref added);
            if (selectedDto is null && selectedId != 0u)
            {
                selectedDto = FindNodeById(snapshot.RootElement, selectedId);
            }
        }
        else
        {
            var empty = CreateScopedNode(arena, ElementTag.Text, "DevToolsTreeEmpty", ClassMutedText);
            arena.SetText(empty, "(No inspected nodes)");
            arena.AppendChild(treeScroll, empty);
        }

        // 2. Box Model Readout Card
        var boxCard = CreateScopedNode(arena, ElementTag.Div, "DevToolsBoxCard", ClassCard);
        arena.AppendChild(parent, boxCard);

        var selTitle = CreateScopedNode(arena, ElementTag.Text, "DevToolsSelectedHeader", ClassCardTitle);
        if (selectedDto is not null)
        {
            var classSuffix = selectedDto.Classes.Length > 0 ? $" .{string.Join('.', selectedDto.Classes)}" : string.Empty;
            var nameSuffix = string.IsNullOrEmpty(selectedDto.Name) ? string.Empty : $" #{selectedDto.Name}";
            arena.SetText(selTitle, Truncate($"<{selectedDto.Tag}>{classSuffix}{nameSuffix}", 44));
        }
        else
        {
            arena.SetText(selTitle, "Box Model — Click any node above");
        }
        arena.AppendChild(boxCard, selTitle);

        if (selectedDto is not null)
        {
            var bm = selectedDto.BoxModel;
            var cs = selectedDto.ComputedStyle;

            AddTextLine(arena, boxCard, ClassMetaText,
                FormattableString.Invariant(
                    $"BorderBox: ({bm.BorderBox.X:F0}, {bm.BorderBox.Y:F0}) {bm.BorderBox.Width:F0}x{bm.BorderBox.Height:F0} | Content: {bm.ContentBox.Width:F0}x{bm.ContentBox.Height:F0}"));

            AddTextLine(arena, boxCard, ClassMutedText,
                FormattableString.Invariant(
                    $"Bg: {cs.BackgroundHex} | Color: {cs.TextColorHex} | Op: {cs.Opacity:F2} | R: {cs.BorderRadius:F0}px"));

            // 4-layer colored Box Model pills
            var pillsRow = CreateScopedNode(arena, ElementTag.Div, "DevToolsBoxPills", ClassRow);
            arena.AppendChild(boxCard, pillsRow);

            AddBoxPill(arena, pillsRow,
                FormattableString.Invariant($"M {bm.Margin.Top:F0}/{bm.Margin.Right:F0}/{bm.Margin.Bottom:F0}/{bm.Margin.Left:F0}"),
                new ColorRgba(246, 178, 107, 46), new ColorRgba(246, 178, 107, 255));
            AddBoxPill(arena, pillsRow,
                FormattableString.Invariant($"B {bm.Border.Top:F0}"),
                new ColorRgba(255, 229, 153, 40), new ColorRgba(255, 229, 153, 255));
            AddBoxPill(arena, pillsRow,
                FormattableString.Invariant($"P {bm.Padding.Top:F0}/{bm.Padding.Left:F0}"),
                new ColorRgba(147, 196, 125, 46), new ColorRgba(147, 196, 125, 255));
            AddBoxPill(arena, pillsRow,
                FormattableString.Invariant($"C {bm.ContentBox.Width:F0}x{bm.ContentBox.Height:F0}"),
                new ColorRgba(111, 168, 220, 60), AccentLightBlue);
        }
        else
        {
            AddTextLine(arena, boxCard, ClassMutedText, "Select an element row or click in the app viewport.");
            AddTextLine(arena, boxCard, ClassMutedText, "Overlay highlights Margin / Border / Padding / Content.");
        }

        // 3. Quick Inline Style Tweaks Card
        var tweakCard = CreateScopedNode(arena, ElementTag.Div, "DevToolsStyleTweaks", ClassCard);
        arena.AppendChild(parent, tweakCard);

        AddTextLine(arena, tweakCard, ClassCardTitle, "Quick Inline Style Tweaks");

        var btnRow = CreateScopedNode(arena, ElementTag.Div, "DevToolsStyleBtnRow", ClassRow);
        arena.AppendChild(tweakCard, btnRow);

        _opacityDownButton = CreateScopedNode(arena, ElementTag.Button, "DevToolsOpacityDown", ClassActionBtn);
        arena.SetText(_opacityDownButton, "-Opacity");
        arena.BindEvent(_opacityDownButton, EventKind.Click, () => AdjustSelectedOpacity(-0.2f));
        arena.AppendChild(btnRow, _opacityDownButton);

        _opacityUpButton = CreateScopedNode(arena, ElementTag.Button, "DevToolsOpacityUp", ClassActionBtn);
        arena.SetText(_opacityUpButton, "+Opacity");
        arena.BindEvent(_opacityUpButton, EventKind.Click, () => AdjustSelectedOpacity(+0.2f));
        arena.AppendChild(btnRow, _opacityUpButton);

        var accentBtn = CreateScopedNode(arena, ElementTag.Button, "DevToolsRadiusBump", ClassActionBtn);
        arena.SetText(accentBtn, "Radius 14");
        arena.BindEvent(accentBtn, EventKind.Click, () =>
        {
            var sel = _agent.Overlay.SelectedNode;
            if (!sel.IsNone && arena.IsAlive(sel))
            {
                _ = _agent.ExecuteCommand(new DevToolsCommandDto("setInlineStyle", NodeId: sel.RawValue, Property: "borderRadius", Value: "14px"));
                Refresh();
            }
        });
        arena.AppendChild(btnRow, accentBtn);

        _resetStyleButton = CreateScopedNode(arena, ElementTag.Button, "DevToolsResetStyle", ClassActionBtn);
        arena.SetText(_resetStyleButton, "Reset");
        arena.BindEvent(_resetStyleButton, EventKind.Click, () =>
        {
            var sel = _agent.Overlay.SelectedNode;
            if (!sel.IsNone && arena.IsAlive(sel))
            {
                _ = _agent.ExecuteCommand(new DevToolsCommandDto("clearInlineStyle", NodeId: sel.RawValue));
                Refresh();
            }
        });
        arena.AppendChild(btnRow, _resetStyleButton);
    }

    private void AdjustSelectedOpacity(float delta)
    {
        if (_arena is null) return;
        var sel = _agent.Overlay.SelectedNode;
        if (sel.IsNone || !_arena.IsAlive(sel)) return;

        var current = _arena.GetVisualStyle(sel).Opacity;
        var next = Math.Clamp(MathF.Round((current + delta) * 100f) / 100f, 0.2f, 1f);
        _ = _agent.ExecuteCommand(new DevToolsCommandDto(
            "setInlineStyle",
            NodeId: sel.RawValue,
            Property: "opacity",
            Value: next.ToString("0.00", CultureInfo.InvariantCulture)));
        Refresh();
    }

    private void AppendElementTreeRows(
        NodeArena arena,
        NodeId container,
        ElementNodeDto node,
        int depth,
        uint selectedId,
        ref ElementNodeDto? selectedDto,
        ref int added)
    {
        if (node.NodeId == selectedId)
        {
            selectedDto = node;
        }

        if (added >= MaxTreeRows)
        {
            return;
        }

        added++;
        var isSelected = node.NodeId == selectedId;
        var row = CreateScopedNode(arena, ElementTag.Button, $"DevToolsRow_{node.NodeId}", ClassTreeRow);
        ref var rowExt = ref LayoutStyleTable.Edit(arena, row);
        rowExt.HasFlexShrink = true;
        rowExt.FlexShrink = 0f;
        if (isSelected)
        {
            arena.ToggleClass(row, ClassTreeRowSelected, true);
        }

        var indent = new string(' ', Math.Min(depth, 6) * 2);
        var cls = node.Classes.Length > 0 ? $" .{node.Classes[0]}" : string.Empty;
        var showDebugName = !string.IsNullOrEmpty(node.Name)
            && !node.Name.Equals(node.Tag, StringComparison.OrdinalIgnoreCase);
        var dbg = showDebugName ? $" #{node.Name}" : string.Empty;
        var txt = string.IsNullOrWhiteSpace(node.Text) ? string.Empty : $" \"{Truncate(node.Text, 18)}\"";
        var rb = node.BoundaryFlags.Contains("RepaintBoundary", StringComparison.Ordinal) ? " [RB]" : string.Empty;
        var label = Truncate($"{indent}<{node.Tag}>{cls}{dbg}{txt}{rb}", 46);
        arena.SetText(row, label);

        var targetId = node.NodeId;
        arena.BindEvent(row, EventKind.Click, () =>
        {
            _ = _agent.ExecuteCommand(new DevToolsCommandDto("selectNode", NodeId: targetId));
            Refresh();
        });

        arena.AppendChild(container, row);
        _elementRowNodes.Add(row);
        _elementRowTargetIds.Add(targetId);

        for (var i = 0; i < node.Children.Length; i++)
        {
            AppendElementTreeRows(arena, container, node.Children[i], depth + 1, selectedId, ref selectedDto, ref added);
        }
    }

    private void BuildTokensTab(NodeArena arena, NodeId parent, DevToolsFullSnapshotDto snapshot)
    {
        var t = snapshot.Theme;

        // 1. Theme metadata card
        var metaCard = CreateScopedNode(arena, ElementTag.Div, "DevToolsThemeMeta", ClassCard);
        arena.AppendChild(parent, metaCard);

        AddTextLine(arena, metaCard, ClassCardTitle,
            FormattableString.Invariant($"Theme Hash: 0x{t.ThemeHash:X8}"));
        AddTextLine(arena, metaCard, ClassMetaText,
            $"Algorithms: {(t.Algorithms.Length > 0 ? string.Join(" + ", t.Algorithms) : "Default")}");
        AddTextLine(arena, metaCard, ClassMutedText,
            FormattableString.Invariant($"Radius: {t.BorderRadius:F0}px | ControlH: {t.ControlHeight:F0}px | PadMD: {t.PaddingMD:F0}px | Motion: {(t.Motion ? "ON" : "OFF")}"));

        // 2. Live Theme Switcher Card
        var switchCard = CreateScopedNode(arena, ElementTag.Div, "DevToolsThemeSwitch", ClassCard);
        arena.AppendChild(parent, switchCard);

        AddTextLine(arena, switchCard, ClassCardTitle, "Live Theme Presets");

        var btnRow = CreateScopedNode(arena, ElementTag.Div, "DevToolsThemeBtnRow", ClassRow);
        arena.AppendChild(switchCard, btnRow);

        _themeLightButton = CreateThemePresetButton(arena, "Light", "light", !t.IsDark && !t.IsCompact);
        _themeDarkButton = CreateThemePresetButton(arena, "Dark", "dark", t.IsDark && !t.IsCompact);
        _themeCompactButton = CreateThemePresetButton(arena, "Dark+Compact", "compact", t.IsCompact);

        arena.AppendChild(btnRow, _themeLightButton);
        arena.AppendChild(btnRow, _themeDarkButton);
        arena.AppendChild(btnRow, _themeCompactButton);

        // 3. Semantic Color Swatches Card
        var swatchCard = CreateScopedNode(arena, ElementTag.Div, "DevToolsSwatchCard", ClassCard);
        arena.AppendChild(parent, swatchCard);

        AddTextLine(arena, swatchCard, ClassCardTitle, "Design Token Color Swatches");

        AddTokenSwatch(arena, swatchCard, "ColorPrimary", t.ColorPrimary);
        AddTokenSwatch(arena, swatchCard, "ColorBgContainer", t.ColorBgContainer);
        AddTokenSwatch(arena, swatchCard, "ColorBgLayout", t.ColorBgLayout);
        AddTokenSwatch(arena, swatchCard, "ColorText", t.ColorText);
        AddTokenSwatch(arena, swatchCard, "ColorBorder", t.ColorBorder);
    }

    private NodeId CreateThemePresetButton(NodeArena arena, string label, string preset, bool isActive)
    {
        var btn = CreateScopedNode(arena, ElementTag.Button, $"DevToolsTheme_{preset}", ClassActionBtn);
        if (isActive)
        {
            arena.ToggleClass(btn, ClassActionBtnActive, true);
        }
        arena.SetText(btn, label);
        arena.BindEvent(btn, EventKind.Click, () =>
        {
            _ = _agent.ExecuteCommand(new DevToolsCommandDto("updateTheme", Preset: preset));
            Refresh();
        });
        return btn;
    }

    private static void AddTokenSwatch(NodeArena arena, NodeId card, string tokenName, string hex)
    {
        var row = CreateScopedNode(arena, ElementTag.Div, $"Swatch_{tokenName}", ClassSwatchRow);
        arena.AppendChild(card, row);

        var chip = CreateScopedNode(arena, ElementTag.Div, $"Chip_{tokenName}");
        var decl = new StyleDeclaration();
        var builder = new InlineStyleBuilder(decl)
            .Width(18f)
            .Height(18f)
            .BorderRadius(4f)
            .Border(1f, new ColorRgba(120, 134, 158, 255));
        if (ColorRgba.TryParse(hex, out var color))
        {
            builder.Background(color);
        }
        StyleResolver.SetInlineStyle(arena, chip, decl);
        arena.AppendChild(row, chip);

        var nameText = CreateScopedNode(arena, ElementTag.Text, $"SwatchName_{tokenName}", ClassMetaText);
        var nameDecl = new StyleDeclaration { FlexGrow = 1f };
        StyleResolver.SetInlineStyle(arena, nameText, nameDecl);
        arena.SetText(nameText, tokenName);
        arena.AppendChild(row, nameText);

        var hexText = CreateScopedNode(arena, ElementTag.Text, $"SwatchHex_{tokenName}", ClassMutedText);
        arena.SetText(hexText, hex);
        arena.AppendChild(row, hexText);
    }

    private static void BuildPerfTab(NodeArena arena, NodeId parent, DevToolsFullSnapshotDto snapshot)
    {
        var latest = snapshot.RecentFrames.Length > 0
            ? snapshot.RecentFrames[^1]
            : new FrameTelemetryDto(0, 0, 0, 0, 0, 0, 0, 0, snapshot.Memory.ArenaActiveNodes, 0, 0, 0);

        // 1. Live FPS & RepaintBoundary card
        var topCard = CreateScopedNode(arena, ElementTag.Div, "DevToolsPerfSummary", ClassCard);
        arena.AppendChild(parent, topCard);

        AddTextLine(arena, topCard, ClassCardTitle,
            FormattableString.Invariant($"FPS: {snapshot.AverageFps:F1} | Frame #{latest.FrameNumber}: {latest.TotalFrameMs:F2} ms"));
        AddTextLine(arena, topCard, ClassMetaText,
            FormattableString.Invariant($"ActiveNodes: {latest.ActiveNodes} | LaidOut: {latest.NodesLaidOut} | DrawCmds: {latest.DrawCommands}"));
        AddTextLine(arena, topCard, ClassMutedText,
            FormattableString.Invariant(
                $"RepaintBoundary Hit Rate: {snapshot.Memory.RepaintBoundaryHitRate * 100.0:F1}% ({snapshot.Memory.RepaintBoundaryCacheHits}H / {snapshot.Memory.RepaintBoundaryCacheMisses}M, {snapshot.Memory.RepaintBoundaryCount} layers)"));

        // 2. 6-Stage Proportional Bar Breakdown Card
        var stagesCard = CreateScopedNode(arena, ElementTag.Div, "DevToolsPerfStages", ClassCard);
        arena.AppendChild(parent, stagesCard);

        AddTextLine(arena, stagesCard, ClassCardTitle, "6-Stage Frame Pipeline Breakdown");

        var stageSum = Math.Max(0.0001,
            latest.InputMs + latest.ReactiveFlushMs + latest.StyleMs + latest.LayoutMs + latest.PaintRecordMs + latest.GpuSubmitMs);

        // Combined stacked horizontal bar
        var stackedTrack = CreateScopedNode(arena, ElementTag.Div, "DevToolsPerfStackedTrack");
        StyleResolver.SetInlineStyle(arena, stackedTrack, new InlineStyleBuilder(new StyleDeclaration())
            .FlexRow()
            .Height(14f)
            .Background(TreeBg)
            .BorderRadius(4f)
            .Declaration);
        arena.AppendChild(stagesCard, stackedTrack);

        AddStackedSegment(arena, stackedTrack, latest.InputMs / stageSum, StageInputColor);
        AddStackedSegment(arena, stackedTrack, latest.ReactiveFlushMs / stageSum, StageReactiveColor);
        AddStackedSegment(arena, stackedTrack, latest.StyleMs / stageSum, StageStyleColor);
        AddStackedSegment(arena, stackedTrack, latest.LayoutMs / stageSum, StageLayoutColor);
        AddStackedSegment(arena, stackedTrack, latest.PaintRecordMs / stageSum, StagePaintColor);
        AddStackedSegment(arena, stackedTrack, latest.GpuSubmitMs / stageSum, StageGpuColor);

        // 6 individual proportional bars
        AddStageRow(arena, stagesCard, "Input", latest.InputMs, stageSum, StageInputColor);
        AddStageRow(arena, stagesCard, "Reactive", latest.ReactiveFlushMs, stageSum, StageReactiveColor);
        AddStageRow(arena, stagesCard, "Style", latest.StyleMs, stageSum, StageStyleColor);
        AddStageRow(arena, stagesCard, "Layout", latest.LayoutMs, stageSum, StageLayoutColor);
        AddStageRow(arena, stagesCard, "Paint", latest.PaintRecordMs, stageSum, StagePaintColor);
        AddStageRow(arena, stagesCard, "GPU", latest.GpuSubmitMs, stageSum, StageGpuColor);

        // 3. Budget & Allocation Card
        var budgetCard = CreateScopedNode(arena, ElementTag.Div, "DevToolsPerfBudget", ClassCard);
        arena.AppendChild(parent, budgetCard);

        AddTextLine(arena, budgetCard, ClassMetaText,
            FormattableString.Invariant($"Frame Managed Alloc Delta: {latest.ManagedAllocatedBytesDelta} B"));
        AddTextLine(arena, budgetCard, ClassMutedText,
            "Budgets: 8.33 ms (120 fps) | 16.67 ms (60 fps)");
    }

    private static void AddStackedSegment(NodeArena arena, NodeId track, double ratio, ColorRgba color)
    {
        var w = (float)Math.Clamp(ratio * BarTrackWidth, 3.0, BarTrackWidth);
        var seg = CreateScopedNode(arena, ElementTag.Div, "PerfStackedSeg");
        StyleResolver.SetInlineStyle(arena, seg, new InlineStyleBuilder(new StyleDeclaration())
            .Width(w)
            .Height(14f)
            .Background(color)
            .Declaration);
        arena.AppendChild(track, seg);
    }

    private static void AddStageRow(NodeArena arena, NodeId card, string name, double ms, double totalMs, ColorRgba color)
    {
        var ratio = Math.Clamp(ms / totalMs, 0.0, 1.0);
        var row = CreateScopedNode(arena, ElementTag.Div, $"PerfStage_{name}");
        StyleResolver.SetInlineStyle(arena, row, new InlineStyleBuilder(new StyleDeclaration())
            .FlexColumn()
            .Gap(2f)
            .Declaration);
        arena.AppendChild(card, row);

        var label = CreateScopedNode(arena, ElementTag.Text, $"PerfStageLbl_{name}", ClassMutedText);
        arena.SetText(label, FormattableString.Invariant($"{name,-9} {ms,6:F3} ms  ({ratio * 100.0,4:F0}%)"));
        arena.AppendChild(row, label);

        var track = CreateScopedNode(arena, ElementTag.Div, $"PerfStageTrack_{name}");
        StyleResolver.SetInlineStyle(arena, track, new InlineStyleBuilder(new StyleDeclaration())
            .FlexRow()
            .Height(6f)
            .Background(new ColorRgba(29, 36, 50, 255))
            .BorderRadius(3f)
            .Declaration);
        arena.AppendChild(row, track);

        var fill = CreateScopedNode(arena, ElementTag.Div, $"PerfStageFill_{name}");
        var fillWidth = (float)Math.Clamp(ratio * BarTrackWidth, 4.0, BarTrackWidth);
        StyleResolver.SetInlineStyle(arena, fill, new InlineStyleBuilder(new StyleDeclaration())
            .Width(fillWidth)
            .Height(6f)
            .Background(color)
            .BorderRadius(3f)
            .Declaration);
        arena.AppendChild(track, fill);
    }

    private static void BuildMemoryTab(NodeArena arena, NodeId parent, DevToolsFullSnapshotDto snapshot)
    {
        var m = snapshot.Memory;

        // 1. Managed Heap & GC Card
        var gcCard = CreateScopedNode(arena, ElementTag.Div, "DevToolsMemGc", ClassCard);
        arena.AppendChild(parent, gcCard);

        AddTextLine(arena, gcCard, ClassCardTitle, "Managed Heap & GC");
        AddTextLine(arena, gcCard, ClassMetaText,
            FormattableString.Invariant($"Managed Heap: {m.ManagedHeapBytes / 1024.0:F1} KB"));
        AddTextLine(arena, gcCard, ClassMetaText,
            FormattableString.Invariant($"Gen0: {m.Gen0Collections} | Gen1: {m.Gen1Collections} | Gen2: {m.Gen2Collections}"));
        AddTextLine(arena, gcCard, ClassMutedText,
            FormattableString.Invariant($"Process Total Allocated: {m.TotalAllocatedBytes / 1024.0:F1} KB"));

        // 2. NodeArena & StyleSheetCache Card
        var arenaCard = CreateScopedNode(arena, ElementTag.Div, "DevToolsMemArena", ClassCard);
        arena.AppendChild(parent, arenaCard);

        AddTextLine(arena, arenaCard, ClassCardTitle, "NodeArena & StyleSheetCache");
        AddTextLine(arena, arenaCard, ClassMetaText,
            FormattableString.Invariant($"NodeArena: {m.ArenaActiveNodes} / {m.ArenaCapacity} active ({m.ArenaFreeSlots} free)"));
        AddTextLine(arena, arenaCard, ClassMetaText,
            FormattableString.Invariant($"StyleSheetCache: {m.CachedStyleSheets} sheets ({m.StyleCacheHits}H / {m.StyleCacheMisses}M)"));
        AddTextLine(arena, arenaCard, ClassMutedText,
            FormattableString.Invariant($"Reactive Effects: {m.ActiveReactiveEffects} | Notifications: {m.TotalReactiveNotifications}"));

        // 3. GPU Caches & Texture Memory Card
        var gpuCard = CreateScopedNode(arena, ElementTag.Div, "DevToolsMemGpu", ClassCard);
        arena.AppendChild(parent, gpuCard);

        AddTextLine(arena, gpuCard, ClassCardTitle, "GPU Caches & Texture Memory");
        AddTextLine(arena, gpuCard, ClassMetaText, $"Backend: {m.GpuBackendName}");
        AddTextLine(arena, gpuCard, ClassMetaText,
            FormattableString.Invariant($"GpuCachedTextures: {m.GpuCachedTextures} | TextureMem: {m.GpuTextureMemoryBytes / 1024.0:F1} KB"));
        AddTextLine(arena, gpuCard, ClassMutedText,
            FormattableString.Invariant($"DisplayLists: {m.GpuCachedDisplayLists} (H:{m.GpuDisplayListCacheHits}) | Paragraphs: {m.GpuCachedParagraphs}"));
        AddTextLine(arena, gpuCard, ClassMutedText,
            FormattableString.Invariant($"Estimated GPU Mem: {m.EstimatedGpuMemoryBytes / 1024.0:F1} KB"));

        // 4. Native Heap Trend Sparkline Bars
        var trendCard = CreateScopedNode(arena, ElementTag.Div, "DevToolsMemTrend", ClassCard);
        arena.AppendChild(parent, trendCard);

        var trend = snapshot.MemoryTrend ?? [];
        AddTextLine(arena, trendCard, ClassMutedText,
            FormattableString.Invariant($"Memory Trend History ({trend.Length} samples)"));

        var barsRow = CreateScopedNode(arena, ElementTag.Div, "DevToolsMemTrendBars");
        var barsDecl = new InlineStyleBuilder(new StyleDeclaration())
            .FlexRow()
            .Height(36f)
            .Gap(3f)
            .Padding(4f)
            .Background(TreeBg)
            .BorderRadius(4f)
            .Declaration;
        barsDecl.AlignItems = (byte)AlignItems.End;
        StyleResolver.SetInlineStyle(arena, barsRow, barsDecl);
        arena.AppendChild(trendCard, barsRow);

        var count = Math.Min(trend.Length, 24);
        if (count > 0)
        {
            var start = trend.Length - count;
            long maxHeap = 1;
            for (var i = start; i < trend.Length; i++)
            {
                if (trend[i].ManagedHeapBytes > maxHeap) maxHeap = trend[i].ManagedHeapBytes;
            }

            var barWidth = MathF.Max(6f, (BarTrackWidth - 16f - (count - 1) * 3f) / Math.Max(count, 1));
            for (var i = start; i < trend.Length; i++)
            {
                var h = Math.Clamp((float)((double)trend[i].ManagedHeapBytes / maxHeap * 26.0), 4f, 26f);
                var bar = CreateScopedNode(arena, ElementTag.Div, "MemTrendBar");
                StyleResolver.SetInlineStyle(arena, bar, new InlineStyleBuilder(new StyleDeclaration())
                    .Width(barWidth)
                    .Height(h)
                    .Background(AccentBlue)
                    .BorderRadius(2f)
                    .Declaration);
                arena.AppendChild(barsRow, bar);
            }
        }
    }

    private static void AddTextLine(NodeArena arena, NodeId parent, ushort classAtom, string text)
    {
        var node = CreateScopedNode(arena, ElementTag.Text, "DevToolsText", classAtom);
        arena.SetText(node, text);
        arena.AppendChild(parent, node);
    }

    private static void AddBoxPill(NodeArena arena, NodeId row, string text, ColorRgba bg, ColorRgba fg)
    {
        var pill = CreateScopedNode(arena, ElementTag.Div, "BoxPill");
        StyleResolver.SetInlineStyle(arena, pill, new InlineStyleBuilder(new StyleDeclaration())
            .FlexGrow(1f)
            .Height(22f)
            .Padding(3f, 4f)
            .Background(bg)
            .Border(1f, fg)
            .BorderRadius(3f)
            .Color(fg)
            .FontSize(10f)
            .Declaration);
        var lbl = CreateScopedNode(arena, ElementTag.Text, "BoxPillLbl");
        StyleResolver.SetInlineStyle(arena, lbl, new InlineStyleBuilder(new StyleDeclaration())
            .Color(fg)
            .FontSize(10f)
            .Declaration);
        arena.SetText(lbl, text);
        arena.AppendChild(pill, lbl);
        arena.AppendChild(row, pill);
    }

    private void ApplyRootPositioning(NodeArena arena, NodeId root)
    {
        ref var ext = ref LayoutStyleTable.Edit(arena, root);
        ext.Position = PositionType.Fixed;
        ext.SetZIndex(PanelZIndex);
        ext.SetOverflow(OverflowMode.Hidden, OverflowMode.Hidden);

        var decl = new StyleDeclaration();
        var builder = new InlineStyleBuilder(decl);

        if (_dockPosition == DevToolsDockPosition.Right)
        {
            ext.SetInset(
                top: LayoutLength.Px(0f),
                right: LayoutLength.Px(0f),
                bottom: LayoutLength.Px(0f),
                left: LayoutLength.Auto);
            builder.Width(_panelSize);
            decl.Height = Optional<float>.None;
        }
        else
        {
            ext.SetInset(
                top: LayoutLength.Auto,
                right: LayoutLength.Px(0f),
                bottom: LayoutLength.Px(0f),
                left: LayoutLength.Px(0f));
            builder.Height(_panelSize);
            decl.Width = Optional<float>.None;
        }

        StyleResolver.SetInlineStyle(arena, root, decl);
    }

    private static NodeId CreateScopedNode(NodeArena arena, ElementTag tag, string debugName, ushort classAtom = 0)
    {
        var node = arena.CreateNode(tag, debugName);
        StyleResolver.SetNodeScope(arena, node, StyleKey.ScopeId);
        if (classAtom != 0)
        {
            arena.ToggleClass(node, classAtom, true);
            if (classAtom == ClassHeader || classAtom == ClassTabBar || classAtom == ClassCard || classAtom == ClassSwatchRow)
            {
                ref var ext = ref LayoutStyleTable.Edit(arena, node);
                ext.HasFlexShrink = true;
                ext.FlexShrink = 0f;
            }
        }
        return node;
    }

    private static void ClearChildren(NodeArena arena, NodeId parent)
    {
        var child = arena.GetTopology(parent).FirstChild;
        while (!child.IsNone)
        {
            var next = arena.GetTopology(child).NextSibling;
            arena.DestroySubtree(child);
            child = next;
        }
    }

    private static ElementNodeDto? FindNodeById(ElementNodeDto node, uint targetId)
    {
        if (node.NodeId == targetId) return node;
        for (var i = 0; i < node.Children.Length; i++)
        {
            var found = FindNodeById(node.Children[i], targetId);
            if (found is not null) return found;
        }
        return null;
    }

    private static string Truncate(string text, int maxChars)
    {
        if (text.Length <= maxChars) return text;
        return string.Concat(text.AsSpan(0, Math.Max(1, maxChars - 1)), "…");
    }

    private static ResolvedStyleSheet BuildPanelStyleSheet()
    {
        var css = new StyleSheetBuilder(StyleKey.ScopeId);

        css.Rule(".wdt-panel")
            .FlexColumn()
            .Padding(10f)
            .Gap(8f)
            .Background(PanelBg)
            .Border(1f, PanelBorder)
            .Color(TextPrimary)
            .FontSize(12f);

        css.Rule(".wdt-header")
            .FlexRow()
            .Height(26f)
            .Gap(6f)
            .AlignCenter();

        css.Rule(".wdt-title")
            .FlexGrow(1f)
            .FontSize(13f)
            .FontWeight(600)
            .Color(AccentLightBlue);

        css.Rule(".wdt-tool-btn")
            .Height(24f)
            .Padding(3f, 8f)
            .Background(new ColorRgba(28, 34, 46, 255))
            .Border(1f, PanelBorder)
            .BorderRadius(4f)
            .Color(TextMuted)
            .FontSize(11f);

        css.Rule(".wdt-tool-btn:hover")
            .BorderColor(AccentBlue)
            .Color(TextPrimary);

        css.Rule(".wdt-tool-btn.wdt-tool-btn-active")
            .Background(new ColorRgba(21, 52, 89, 255))
            .BorderColor(AccentBlue)
            .Color(AccentLightBlue);

        css.Rule(".wdt-tool-btn.wdt-tool-btn-magenta")
            .Background(new ColorRgba(78, 22, 52, 255))
            .BorderColor(new ColorRgba(255, 64, 129, 255))
            .Color(new ColorRgba(255, 133, 192, 255));

        css.Rule(".wdt-close-btn")
            .Width(26f)
            .Height(24f)
            .Padding(2f, 7f)
            .Background(new ColorRgba(58, 27, 34, 255))
            .Border(1f, new ColorRgba(125, 48, 60, 255))
            .BorderRadius(4f)
            .Color(new ColorRgba(255, 140, 145, 255))
            .FontSize(13f);

        css.Rule(".wdt-close-btn:hover")
            .Background(new ColorRgba(125, 36, 48, 255))
            .Color(ColorRgba.FromHex("#FFFFFF"));

        css.Rule(".wdt-tab-bar")
            .FlexRow()
            .Height(28f)
            .Gap(4f);

        css.Rule(".wdt-tab-btn")
            .FlexGrow(1f)
            .Height(26f)
            .Padding(4f, 6f)
            .Background(new ColorRgba(26, 32, 44, 255))
            .Border(1f, CardBorder)
            .BorderRadius(4f)
            .Color(TextMuted)
            .FontSize(11f);

        css.Rule(".wdt-tab-btn:hover")
            .BorderColor(AccentBlue)
            .Color(TextPrimary);

        css.Rule(".wdt-tab-btn.wdt-tab-btn-active")
            .Background(new ColorRgba(21, 52, 89, 255))
            .BorderColor(AccentBlue)
            .Color(AccentLightBlue);

        css.Rule(".wdt-body")
            .FlexColumn()
            .FlexGrow(1f)
            .Gap(8f);

        css.Rule(".wdt-card")
            .FlexColumn()
            .Padding(8f)
            .Gap(5f)
            .Background(CardBg)
            .Border(1f, CardBorder)
            .BorderRadius(6f);

        css.Rule(".wdt-card-title")
            .FontSize(11f)
            .FontWeight(600)
            .Color(AccentLightBlue);

        css.Rule(".wdt-tree-scroll")
            .FlexColumn()
            .Height(224f)
            .Padding(6f)
            .Gap(3f)
            .Background(TreeBg)
            .Border(1f, CardBorder)
            .BorderRadius(6f);

        css.Rule(".wdt-tree-row")
            .Height(24f)
            .Padding(4f, 6f)
            .Background(new ColorRgba(18, 23, 32, 255))
            .Border(1f, new ColorRgba(26, 33, 46, 255))
            .BorderRadius(3f)
            .Color(TextPrimary)
            .FontSize(11f);

        css.Rule(".wdt-tree-row:hover")
            .Background(new ColorRgba(30, 40, 56, 255))
            .BorderColor(new ColorRgba(64, 150, 255, 160));

        css.Rule(".wdt-tree-row.wdt-tree-row-selected")
            .Background(new ColorRgba(24, 58, 102, 255))
            .BorderColor(AccentBlue)
            .Color(ColorRgba.FromHex("#FFFFFF"));

        css.Rule(".wdt-row")
            .FlexRow()
            .Gap(6f)
            .AlignCenter();

        css.Rule(".wdt-action-btn")
            .FlexGrow(1f)
            .Height(26f)
            .Padding(4f, 6f)
            .Background(new ColorRgba(30, 38, 52, 255))
            .Border(1f, PanelBorder)
            .BorderRadius(4f)
            .Color(TextPrimary)
            .FontSize(11f);

        css.Rule(".wdt-action-btn:hover")
            .BorderColor(AccentBlue)
            .Background(new ColorRgba(36, 52, 76, 255));

        css.Rule(".wdt-action-btn.wdt-action-btn-active")
            .Background(new ColorRgba(21, 52, 89, 255))
            .BorderColor(AccentBlue)
            .Color(AccentLightBlue);

        css.Rule(".wdt-meta-text")
            .FontSize(11f)
            .Color(TextPrimary);

        css.Rule(".wdt-muted-text")
            .FontSize(11f)
            .Color(TextMuted);

        css.Rule(".wdt-swatch-row")
            .FlexRow()
            .Height(28f)
            .Padding(4f, 8f)
            .Gap(8f)
            .AlignCenter()
            .Background(TreeBg)
            .Border(1f, new ColorRgba(34, 42, 58, 255))
            .BorderRadius(4f);

        return css.Build();
    }
}
