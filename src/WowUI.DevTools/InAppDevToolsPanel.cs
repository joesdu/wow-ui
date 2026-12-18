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
    /// <summary>Interactive element tree, breadcrumb, 4-layer box model, :hov states, and rich live style editor.</summary>
    Elements = 0,

    /// <summary>Active theme hash, algorithms, motion toggle, primary color palette, and semantic color swatches.</summary>
    Tokens = 1,

    /// <summary>Live FPS, recent frame-time timeline, 6-stage proportional breakdown, and RepaintBoundary hit rate.</summary>
    Perf = 2,

    /// <summary>Live Working Set, Managed Heap, Force GC, Heap Snapshot Diff, Arena/GPU progress bars, and trend sparkline.</summary>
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
/// Native Chrome-F12-style in-app DevTools panel rendered 100% directly by WowUI on Vulkan/Metal/GLES (zero HTML/browser).
/// Mounts into the host overlay layer with <see cref="NodeBoundaryFlags.RepaintBoundary"/>,
/// <see cref="PositionType.Fixed"/>, and high <c>z-index</c>; unmounts cleanly when closed so idle
/// steady-state frames stay 0 B / 0 GC.
/// </summary>
public sealed class InAppDevToolsPanel : WowComponent
{
    /// <summary>Component CSS scope key isolating DevTools panel styles from the inspected application.</summary>
    public static readonly ComponentStyleKey StyleKey = ComponentStyleKey.Register("WowUI.InAppDevToolsPanel");

    private const int PanelZIndex = 9000;
    private const float DefaultRightWidth = 420f;
    private const float DefaultBottomHeight = 276f;
    private const float BarTrackWidth = 376f;
    private const int MaxTreeRows = 72;

    private static readonly ushort ClassPanel = CssAtomRegistry.Intern("wdt-panel");
    private static readonly ushort ClassHeader = CssAtomRegistry.Intern("wdt-header");
    private static readonly ushort ClassTitle = CssAtomRegistry.Intern("wdt-title");
    private static readonly ushort ClassToolBtn = CssAtomRegistry.Intern("wdt-tool-btn");
    private static readonly ushort ClassToolBtnActive = CssAtomRegistry.Intern("wdt-tool-btn-active");
    private static readonly ushort ClassToolBtnCyan = CssAtomRegistry.Intern("wdt-tool-btn-cyan");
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
    private static readonly ushort ClassActionBtnWarn = CssAtomRegistry.Intern("wdt-action-btn-warn");
    private static readonly ushort ClassRow = CssAtomRegistry.Intern("wdt-row");
    private static readonly ushort ClassMetaText = CssAtomRegistry.Intern("wdt-meta-text");
    private static readonly ushort ClassMutedText = CssAtomRegistry.Intern("wdt-muted-text");
    private static readonly ushort ClassSwatchRow = CssAtomRegistry.Intern("wdt-swatch-row");

    private static readonly ColorRgba PanelBg = new(17, 20, 27, 246);
    private static readonly ColorRgba PanelBorder = new(48, 57, 74, 255);
    private static readonly ColorRgba CardBg = new(22, 27, 38, 255);
    private static readonly ColorRgba CardBorder = new(41, 50, 68, 255);
    private static readonly ColorRgba TreeBg = new(13, 17, 23, 255);
    private static readonly ColorRgba AccentBlue = new(64, 150, 255, 255);
    private static readonly ColorRgba AccentLightBlue = new(145, 202, 255, 255);
    private static readonly ColorRgba AccentCyan = new(54, 207, 201, 255);
    private static readonly ColorRgba AccentGreen = new(82, 196, 26, 255);
    private static readonly ColorRgba AccentAmber = new(250, 173, 20, 255);
    private static readonly ColorRgba AccentRed = new(255, 77, 79, 255);
    private static readonly ColorRgba TextPrimary = new(230, 236, 245, 255);
    private static readonly ColorRgba TextMuted = new(142, 155, 176, 255);

    private static readonly ColorRgba StageInputColor = ColorRgba.FromHex("#597EF7");
    private static readonly ColorRgba StageReactiveColor = ColorRgba.FromHex("#B37FEB");
    private static readonly ColorRgba StageStyleColor = ColorRgba.FromHex("#F759AB");
    private static readonly ColorRgba StageLayoutColor = ColorRgba.FromHex("#FFA940");
    private static readonly ColorRgba StagePaintColor = ColorRgba.FromHex("#73D13D");
    private static readonly ColorRgba StageGpuColor = ColorRgba.FromHex("#36CFC9");

    private static readonly string[] StyleColorPalette =
    [
        "#1677FF", "#722ED1", "#13C2C2", "#52C41A", "#FAAD14", "#F5222D"
    ];

    private static readonly string[] BrandColorPalette =
    [
        "#1677FF", "#722ED1", "#13C2C2", "#52C41A", "#FA541C", "#EB2F96"
    ];

    private readonly DevToolsAgent _agent;
    private readonly Func<NodeId> _inspectedRootProvider;
    private readonly List<NodeId> _elementRowNodes = new(32);
    private readonly List<uint> _elementRowTargetIds = new(32);
    private readonly HashSet<uint> _collapsedNodeIds = [];
    private readonly NodeId[] _tabButtons = new NodeId[4];

    private NodeArena? _arena;
    private ResolvedStyleSheet? _panelSheet;
    private NodeId _bodyContainer = NodeId.None;
    private NodeId _treeScrollNode = NodeId.None;
    private float _savedTreeScrollY;
    private NodeId _pickerButton = NodeId.None;
    private NodeId _boundsButton = NodeId.None;
    private NodeId _repaintButton = NodeId.None;
    private NodeId _dockButton = NodeId.None;
    private NodeId _closeButton = NodeId.None;
    private NodeId _themeLightButton = NodeId.None;
    private NodeId _themeDarkButton = NodeId.None;
    private NodeId _themeCompactButton = NodeId.None;
    private NodeId _opacityDownButton = NodeId.None;
    private NodeId _opacityUpButton = NodeId.None;
    private NodeId _resetStyleButton = NodeId.None;
    private NodeId _forceGcButton = NodeId.None;
    private NodeId _takeMemorySnapshotButton = NodeId.None;
    private NodeId _lastObservedSelected = NodeId.None;
    private bool _lastObservedBounds;
    private bool _lastObservedRepaint;
    private bool _lastObservedPicker;
    private bool _isRefreshing;
    private bool _overlaySubscribed;
    private DevToolsTab _activeTab = DevToolsTab.Elements;
    private DevToolsDockPosition _dockPosition = DevToolsDockPosition.Right;
    private float _panelSize = DefaultRightWidth;
    private MemoryTelemetryDto? _baselineMemorySnapshot;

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

    /// <summary>Pinned baseline memory snapshot used for live leak/growth diffing in the Memory tab.</summary>
    public MemoryTelemetryDto? BaselineMemorySnapshot => _baselineMemorySnapshot;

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
                Refresh();
            }
        }
    }

    /// <summary>Width (for right dock) or height (for bottom dock) in logical pixels.</summary>
    public float PanelSize
    {
        get => _panelSize;
        set
        {
            var clamped = Math.Clamp(value, 220f, 760f);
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

    /// <summary>Node handle for the header Element Picker toggle button when mounted.</summary>
    public NodeId PickerButtonNode => _pickerButton;

    /// <summary>Node handle for the header Dock position toggle button when mounted.</summary>
    public NodeId DockToggleButtonNode => _dockButton;

    /// <summary>Node handle for the header close (<c>×</c>) button when mounted.</summary>
    public NodeId CloseButtonNode => _closeButton;

    /// <summary>Node handle for the header Layout Bounds toggle button when mounted.</summary>
    public NodeId LayoutBoundsButtonNode => _boundsButton;

    /// <summary>Node handle for the header Repaint Boundaries toggle button when mounted.</summary>
    public NodeId RepaintBoundariesButtonNode => _repaintButton;

    /// <summary>Node handle for the Elements tab <c>-Op</c> button when the Elements tab is active.</summary>
    public NodeId OpacityDownButtonNode => _opacityDownButton;

    /// <summary>Node handle for the Elements tab <c>+Op</c> button when the Elements tab is active.</summary>
    public NodeId OpacityUpButtonNode => _opacityUpButton;

    /// <summary>Node handle for the Elements tab <c>Reset</c> inline style button when the Elements tab is active.</summary>
    public NodeId ResetStyleButtonNode => _resetStyleButton;

    /// <summary>Node handle for the Memory tab <c>Force GC</c> button when the Memory tab is active.</summary>
    public NodeId ForceGcButtonNode => _forceGcButton;

    /// <summary>Node handle for the Memory tab <c>Snapshot</c> button when the Memory tab is active.</summary>
    public NodeId TakeMemorySnapshotButtonNode => _takeMemorySnapshotButton;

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

    /// <summary>Scrolls the active Elements tree scrollport (or panel body) vertically by <paramref name="deltaY"/> logical pixels.</summary>
    public bool ScrollElementsTreeBy(float deltaY)
    {
        if (_arena is null) return false;
        if (!_treeScrollNode.IsNone && _arena.IsAlive(_treeScrollNode) && LayoutStyleTable.ScrollBy(_arena, _treeScrollNode, 0f, deltaY))
        {
            _savedTreeScrollY = LayoutStyleTable.GetScrollState(_arena, _treeScrollNode).ScrollOffsetY;
            _agent.Pipeline.RequestFrame();
            return true;
        }
        if (!_bodyContainer.IsNone && _arena.IsAlive(_bodyContainer) && LayoutStyleTable.ScrollBy(_arena, _bodyContainer, 0f, deltaY))
        {
            _agent.Pipeline.RequestFrame();
            return true;
        }
        return false;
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
            _lastObservedPicker = _agent.Overlay.IsPickerActive;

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

        // Chrome F12 Header Bar: [Pick] Title [Bounds] [RB] [Dock] [×]
        var header = CreateScopedNode(arena, ElementTag.Div, "DevToolsHeader", ClassHeader);
        arena.AppendChild(root, header);

        _pickerButton = CreateScopedNode(arena, ElementTag.Button, "DevToolsPickBtn", ClassToolBtn);
        arena.SetText(_pickerButton, "Pick");
        arena.BindEvent(_pickerButton, EventKind.Click, () =>
        {
            _ = _agent.ExecuteCommand(new DevToolsCommandDto("setPickerMode", PickerMode: !_agent.Overlay.IsPickerActive));
            Refresh();
        });
        arena.AppendChild(header, _pickerButton);

        var title = CreateScopedNode(arena, ElementTag.Text, "DevToolsTitle", ClassTitle);
        arena.SetText(title, "WowUI F12");
        arena.AppendChild(header, title);

        _boundsButton = CreateScopedNode(arena, ElementTag.Button, "DevToolsBoundsBtn", ClassToolBtn);
        arena.SetText(_boundsButton, "Bounds");
        arena.BindEvent(_boundsButton, EventKind.Click, () =>
        {
            _ = _agent.ExecuteCommand(new DevToolsCommandDto("setOverlayFlags", ShowLayoutBounds: !_agent.Overlay.ShowLayoutBounds));
            Refresh();
        });
        arena.AppendChild(header, _boundsButton);

        _repaintButton = CreateScopedNode(arena, ElementTag.Button, "DevToolsRepaintBtn", ClassToolBtn);
        arena.SetText(_repaintButton, "RB");
        arena.BindEvent(_repaintButton, EventKind.Click, () =>
        {
            _ = _agent.ExecuteCommand(new DevToolsCommandDto("setOverlayFlags", ShowRepaintBoundaries: !_agent.Overlay.ShowRepaintBoundaries));
            Refresh();
        });
        arena.AppendChild(header, _repaintButton);

        _dockButton = CreateScopedNode(arena, ElementTag.Button, "DevToolsDockBtn", ClassToolBtn);
        arena.SetText(_dockButton, _dockPosition == DevToolsDockPosition.Right ? "Dock:B" : "Dock:R");
        arena.BindEvent(_dockButton, EventKind.Click, () =>
        {
            DockPosition = _dockPosition == DevToolsDockPosition.Right
                ? DevToolsDockPosition.Bottom
                : DevToolsDockPosition.Right;
        });
        arena.AppendChild(header, _dockButton);

        _closeButton = CreateScopedNode(arena, ElementTag.Button, "DevToolsCloseBtn", ClassCloseBtn);
        arena.SetText(_closeButton, "×");
        arena.BindEvent(_closeButton, EventKind.Click, () =>
        {
            _agent.Overlay.IsPickerActive = false;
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

        // Scrollable tab content body so rich controls never clip on compact viewports
        _bodyContainer = CreateScopedNode(arena, ElementTag.ScrollView, "DevToolsBody", ClassBody);
        LayoutStyleTable.Edit(arena, _bodyContainer).SetOverflow(OverflowMode.Hidden, OverflowMode.Scroll);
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

        _agent.Overlay.IsPickerActive = false;

        if (!RootNode.IsNone && _agent.ExcludedSubtreeRoot == RootNode)
        {
            _agent.ExcludedSubtreeRoot = NodeId.None;
        }

        _elementRowNodes.Clear();
        _elementRowTargetIds.Clear();
        _collapsedNodeIds.Clear();
        _bodyContainer = NodeId.None;
        _treeScrollNode = NodeId.None;
        _pickerButton = NodeId.None;
        _boundsButton = NodeId.None;
        _repaintButton = NodeId.None;
        _dockButton = NodeId.None;
        _closeButton = NodeId.None;
        _themeLightButton = NodeId.None;
        _themeDarkButton = NodeId.None;
        _themeCompactButton = NodeId.None;
        _opacityDownButton = NodeId.None;
        _opacityUpButton = NodeId.None;
        _resetStyleButton = NodeId.None;
        _forceGcButton = NodeId.None;
        _takeMemorySnapshotButton = NodeId.None;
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
        if (_isRefreshing || !IsOpen) return;

        var selChanged = _agent.Overlay.SelectedNode != _lastObservedSelected;
        var boundsChanged = _agent.Overlay.ShowLayoutBounds != _lastObservedBounds;
        var rbChanged = _agent.Overlay.ShowRepaintBoundaries != _lastObservedRepaint;
        var pickerChanged = _agent.Overlay.IsPickerActive != _lastObservedPicker;

        if (!selChanged && !boundsChanged && !rbChanged && !pickerChanged) return;

        if (selChanged && _activeTab == DevToolsTab.Elements)
        {
            Refresh();
            return;
        }

        _lastObservedSelected = _agent.Overlay.SelectedNode;
        _lastObservedBounds = _agent.Overlay.ShowLayoutBounds;
        _lastObservedRepaint = _agent.Overlay.ShowRepaintBoundaries;
        _lastObservedPicker = _agent.Overlay.IsPickerActive;
        UpdateHeaderToggleStates();
        if (_arena is not null && !RootNode.IsNone && _arena.IsAlive(RootNode))
        {
            StyleResolver.ResolveNode(_arena, _pickerButton);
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
        if (!_pickerButton.IsNone && _arena.IsAlive(_pickerButton))
        {
            _arena.ToggleClass(_pickerButton, ClassToolBtnCyan, _agent.Overlay.IsPickerActive);
        }
        if (!_boundsButton.IsNone && _arena.IsAlive(_boundsButton))
        {
            _arena.ToggleClass(_boundsButton, ClassToolBtnActive, _agent.Overlay.ShowLayoutBounds);
        }
        if (!_repaintButton.IsNone && _arena.IsAlive(_repaintButton))
        {
            _arena.ToggleClass(_repaintButton, ClassToolBtnMagenta, _agent.Overlay.ShowRepaintBoundaries);
        }
        if (!_dockButton.IsNone && _arena.IsAlive(_dockButton))
        {
            _arena.SetText(_dockButton, _dockPosition == DevToolsDockPosition.Right ? "Dock:B" : "Dock:R");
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
        if (_bodyContainer.IsNone || !arena.IsAlive(_bodyContainer)) return;

        if (!_treeScrollNode.IsNone && arena.IsAlive(_treeScrollNode))
        {
            _savedTreeScrollY = LayoutStyleTable.GetScrollState(arena, _treeScrollNode).ScrollOffsetY;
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
        _forceGcButton = NodeId.None;
        _takeMemorySnapshotButton = NodeId.None;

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
        var selectedId = _agent.Overlay.SelectedNode.RawValue;
        ElementNodeDto? selectedDto = null;

        // 1. Breadcrumb & Tree Controls bar
        var navRow = CreateScopedNode(arena, ElementTag.Div, "DevToolsNavRow", ClassRow);
        ref var navExt = ref LayoutStyleTable.Edit(arena, navRow);
        navExt.HasFlexShrink = true;
        navExt.FlexShrink = 0f;
        arena.AppendChild(parent, navRow);

        var crumbText = CreateScopedNode(arena, ElementTag.Text, "DevToolsCrumb", ClassMutedText);
        StyleResolver.SetInlineStyle(arena, crumbText, new StyleDeclaration { FlexGrow = 1f });
        var crumb = snapshot.RootElement is not null && selectedId != 0u
            ? BuildBreadcrumb(snapshot.RootElement, selectedId)
            : (_agent.Overlay.IsPickerActive ? "PICK MODE: click any element..." : "Click element or Pick (Ctrl+Shift+C)");
        arena.SetText(crumbText, TruncateLeft(crumb, 40));
        arena.AppendChild(navRow, crumbText);

        var parentBtn = CreateScopedNode(arena, ElementTag.Button, "DevToolsSelectParent", ClassToolBtn);
        arena.SetText(parentBtn, "Parent");
        arena.BindEvent(parentBtn, EventKind.Click, () =>
        {
            var sel = _agent.Overlay.SelectedNode;
            if (!sel.IsNone && arena.IsAlive(sel))
            {
                var p = arena.GetTopology(sel).Parent;
                if (!p.IsNone && arena.IsAlive(p))
                {
                    _ = _agent.ExecuteCommand(new DevToolsCommandDto("selectNode", NodeId: p.RawValue));
                    Refresh();
                }
            }
        });
        arena.AppendChild(navRow, parentBtn);

        var foldBtn = CreateScopedNode(arena, ElementTag.Button, "DevToolsToggleFold", ClassToolBtn);
        arena.SetText(foldBtn, selectedId != 0u && _collapsedNodeIds.Contains(selectedId) ? "Expand" : "Fold");
        arena.BindEvent(foldBtn, EventKind.Click, () =>
        {
            var sel = _agent.Overlay.SelectedNode.RawValue;
            if (sel != 0u)
            {
                if (!_collapsedNodeIds.Remove(sel)) _collapsedNodeIds.Add(sel);
                Refresh();
            }
        });
        arena.AppendChild(navRow, foldBtn);

        // 2. Scrollable Collapsible Elements Tree
        var treeScroll = CreateScopedNode(arena, ElementTag.ScrollView, "DevToolsElementsTree", ClassTreeScroll);
        ref var treeScrollExt = ref LayoutStyleTable.Edit(arena, treeScroll);
        treeScrollExt.SetOverflow(OverflowMode.Hidden, OverflowMode.Scroll);
        treeScrollExt.HasFlexShrink = true;
        treeScrollExt.FlexShrink = 0f;
        arena.AddEventListener(treeScroll, EventKind.Scroll, evt =>
        {
            var dy = MathF.Abs(evt.DeltaY) > 0.01f ? evt.DeltaY : 24f;
            _ = ScrollElementsTreeBy(dy);
        });
        if (_savedTreeScrollY > 0f)
        {
            LayoutStyleTable.SetScrollOffset(arena, treeScroll, 0f, _savedTreeScrollY);
        }
        arena.AppendChild(parent, treeScroll);
        _treeScrollNode = treeScroll;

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
            AddTextLine(arena, treeScroll, ClassMutedText, "(No inspected nodes)");
        }

        // 3. Box Model & Computed Readout Card
        var boxCard = CreateScopedNode(arena, ElementTag.Div, "DevToolsBoxCard", ClassCard);
        arena.AppendChild(parent, boxCard);

        var selTitle = CreateScopedNode(arena, ElementTag.Text, "DevToolsSelectedHeader", ClassCardTitle);
        if (selectedDto is not null)
        {
            var classSuffix = selectedDto.Classes.Length > 0 ? $" .{string.Join('.', selectedDto.Classes)}" : string.Empty;
            var nameSuffix = string.IsNullOrEmpty(selectedDto.Name) ? string.Empty : $" #{selectedDto.Name}";
            arena.SetText(selTitle, Truncate($"<{selectedDto.Tag}>{classSuffix}{nameSuffix}", 48));
        }
        else
        {
            arena.SetText(selTitle, "Box Model — Click a node or press Pick");
        }
        arena.AppendChild(boxCard, selTitle);

        if (selectedDto is not null)
        {
            var bm = selectedDto.BoxModel;
            var cs = selectedDto.ComputedStyle;

            AddTextLine(arena, boxCard, ClassMetaText,
                FormattableString.Invariant(
                    $"Box: ({bm.BorderBox.X:F0},{bm.BorderBox.Y:F0}) {bm.BorderBox.Width:F0}x{bm.BorderBox.Height:F0} | {cs.FlexDirection} gap:{cs.Gap:F0} | Op:{cs.Opacity:F2} R:{cs.BorderRadius:F0} F:{cs.FontSize:F0}"));

            AddTextLine(arena, boxCard, ClassMutedText,
                $"Bg:{cs.BackgroundHex} | Color:{cs.TextColorHex} | Border:{cs.BorderColorHex}");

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

            // Chrome :hov Force Pseudo-State Row
            var hovRow = CreateScopedNode(arena, ElementTag.Div, "DevToolsHovRow", ClassRow);
            arena.AppendChild(boxCard, hovRow);
            AddPseudoStateButton(arena, hovRow, selectedDto, ":hover", "hover", ElementStateFlags.Hover);
            AddPseudoStateButton(arena, hovRow, selectedDto, ":active", "active", ElementStateFlags.Active);
            AddPseudoStateButton(arena, hovRow, selectedDto, ":focus", "focus", ElementStateFlags.Focus);
            AddPseudoStateButton(arena, hovRow, selectedDto, ":disabled", "disabled", ElementStateFlags.Disabled);
        }
        else
        {
            AddTextLine(arena, boxCard, ClassMutedText, "Use Pick (Ctrl+Shift+C) to inspect without firing clicks.");
        }

        // 4. Rich Live Style Editor Card (Steppers + Layout + Background Palette + Inline Summary)
        var tweakCard = CreateScopedNode(arena, ElementTag.Div, "DevToolsStyleTweaks", ClassCard);
        arena.AppendChild(parent, tweakCard);

        AddTextLine(arena, tweakCard, ClassCardTitle, "Live Inline Style Editor (element.style)");

        // Row 1: Opacity & Radius & Reset
        var row1 = CreateScopedNode(arena, ElementTag.Div, "DevToolsStyleRow1", ClassRow);
        arena.AppendChild(tweakCard, row1);

        _opacityDownButton = CreateScopedNode(arena, ElementTag.Button, "DevToolsOpacityDown", ClassActionBtn);
        arena.SetText(_opacityDownButton, "-Op");
        arena.BindEvent(_opacityDownButton, EventKind.Click, () => AdjustSelectedOpacity(-0.2f));
        arena.AppendChild(row1, _opacityDownButton);

        _opacityUpButton = CreateScopedNode(arena, ElementTag.Button, "DevToolsOpacityUp", ClassActionBtn);
        arena.SetText(_opacityUpButton, "+Op");
        arena.BindEvent(_opacityUpButton, EventKind.Click, () => AdjustSelectedOpacity(+0.2f));
        arena.AppendChild(row1, _opacityUpButton);

        AddStyleStepButton(arena, row1, "-Rad", () => AdjustSelectedNumericStyle("borderRadius", -4f, 0f, 32f, v => v.BorderRadius));
        AddStyleStepButton(arena, row1, "+Rad", () => AdjustSelectedNumericStyle("borderRadius", +4f, 0f, 32f, v => v.BorderRadius));

        _resetStyleButton = CreateScopedNode(arena, ElementTag.Button, "DevToolsResetStyle", ClassActionBtn);
        arena.ToggleClass(_resetStyleButton, ClassActionBtnWarn, true);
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
        arena.AppendChild(row1, _resetStyleButton);

        // Row 2: Padding, FontSize, FlexDirection
        var row2 = CreateScopedNode(arena, ElementTag.Div, "DevToolsStyleRow2", ClassRow);
        arena.AppendChild(tweakCard, row2);

        AddStyleStepButton(arena, row2, "-Pad", () => AdjustSelectedPadding(-4f));
        AddStyleStepButton(arena, row2, "+Pad", () => AdjustSelectedPadding(+4f));
        AddStyleStepButton(arena, row2, "-Font", () => AdjustSelectedNumericStyle("fontSize", -2f, 8f, 48f, v => v.FontSize));
        AddStyleStepButton(arena, row2, "+Font", () => AdjustSelectedNumericStyle("fontSize", +2f, 8f, 48f, v => v.FontSize));
        AddStyleStepButton(arena, row2, "Row/Col", ToggleSelectedFlexDirection);

        // Row 3: 6 Live Background Color Swatches
        var row3 = CreateScopedNode(arena, ElementTag.Div, "DevToolsBgPaletteRow", ClassRow);
        arena.AppendChild(tweakCard, row3);

        var bgLbl = CreateScopedNode(arena, ElementTag.Text, "DevToolsBgLbl", ClassMutedText);
        arena.SetText(bgLbl, "Bg:");
        arena.AppendChild(row3, bgLbl);

        for (var i = 0; i < StyleColorPalette.Length; i++)
        {
            var hex = StyleColorPalette[i];
            var swatchBtn = CreateScopedNode(arena, ElementTag.Button, $"DevToolsBg_{i}");
            var swDecl = new InlineStyleBuilder(new StyleDeclaration())
                .FlexGrow(1f)
                .Height(20f)
                .BorderRadius(4f)
                .Border(1f, new ColorRgba(255, 255, 255, 70))
                .Declaration;
            if (ColorRgba.TryParse(hex, out var col)) swDecl.Background = col;
            StyleResolver.SetInlineStyle(arena, swatchBtn, swDecl);
            arena.BindEvent(swatchBtn, EventKind.Click, () =>
            {
                var sel = _agent.Overlay.SelectedNode;
                if (!sel.IsNone && arena.IsAlive(sel))
                {
                    _ = _agent.ExecuteCommand(new DevToolsCommandDto("setInlineStyle", NodeId: sel.RawValue, Property: "background", Value: hex));
                    Refresh();
                }
            });
            arena.AppendChild(row3, swatchBtn);
        }

        if (selectedDto?.InlineOverrides is { Length: > 0 } overrides)
        {
            var summary = string.Join("; ", overrides.Take(4).Select(o => $"{o.Property}:{o.Value}"));
            AddTextLine(arena, tweakCard, ClassMutedText, Truncate($"Active: {summary}", 52));
        }
    }

    private void AddPseudoStateButton(NodeArena arena, NodeId row, ElementNodeDto dto, string label, string stateName, ElementStateFlags flag)
    {
        var isOn = _arena is not null && _arena.IsAlive(new NodeId(dto.NodeId)) && (_arena.GetState(new NodeId(dto.NodeId)) & flag) != 0;
        var btn = CreateScopedNode(arena, ElementTag.Button, $"DevToolsHov_{stateName}", ClassActionBtn);
        if (isOn) arena.ToggleClass(btn, ClassActionBtnActive, true);
        arena.SetText(btn, label);
        var targetId = dto.NodeId;
        arena.BindEvent(btn, EventKind.Click, () =>
        {
            _ = _agent.ExecuteCommand(new DevToolsCommandDto("toggleState", NodeId: targetId, StateName: stateName));
            Refresh();
        });
        arena.AppendChild(row, btn);
    }

    private static void AddStyleStepButton(NodeArena arena, NodeId row, string label, Action onClick)
    {
        var btn = CreateScopedNode(arena, ElementTag.Button, $"DevToolsStyle_{label}", ClassActionBtn);
        arena.SetText(btn, label);
        arena.BindEvent(btn, EventKind.Click, onClick);
        arena.AppendChild(row, btn);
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

    private void AdjustSelectedNumericStyle(string property, float delta, float min, float max, Func<NodeVisualStyle, float> reader)
    {
        if (_arena is null) return;
        var sel = _agent.Overlay.SelectedNode;
        if (sel.IsNone || !_arena.IsAlive(sel)) return;

        var current = reader(_arena.GetVisualStyle(sel));
        var next = Math.Clamp(MathF.Round(current + delta), min, max);
        _ = _agent.ExecuteCommand(new DevToolsCommandDto(
            "setInlineStyle",
            NodeId: sel.RawValue,
            Property: property,
            Value: FormattableString.Invariant($"{next:0}px")));
        Refresh();
    }

    private void AdjustSelectedPadding(float delta)
    {
        if (_arena is null) return;
        var sel = _agent.Overlay.SelectedNode;
        if (sel.IsNone || !_arena.IsAlive(sel)) return;

        var current = _arena.GetBoxModel(sel).Padding.Top;
        var next = Math.Clamp(MathF.Round(current + delta), 0f, 48f);
        _ = _agent.ExecuteCommand(new DevToolsCommandDto(
            "setInlineStyle",
            NodeId: sel.RawValue,
            Property: "padding",
            Value: FormattableString.Invariant($"{next:0}px")));
        Refresh();
    }

    private void ToggleSelectedFlexDirection()
    {
        if (_arena is null) return;
        var sel = _agent.Overlay.SelectedNode;
        if (sel.IsNone || !_arena.IsAlive(sel)) return;

        var isRow = _arena.GetLayoutSpec(sel).IsFlexRow;
        _ = _agent.ExecuteCommand(new DevToolsCommandDto(
            "setInlineStyle",
            NodeId: sel.RawValue,
            Property: "flexDirection",
            Value: isRow ? "column" : "row"));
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

        if (added >= MaxTreeRows) return;

        added++;
        var isSelected = node.NodeId == selectedId;
        var hasChildren = node.Children.Length > 0;
        var isCollapsed = hasChildren && _collapsedNodeIds.Contains(node.NodeId);

        var row = CreateScopedNode(arena, ElementTag.Button, $"DevToolsRow_{node.NodeId}", ClassTreeRow);
        ref var rowExt = ref LayoutStyleTable.Edit(arena, row);
        rowExt.HasFlexShrink = true;
        rowExt.FlexShrink = 0f;
        if (isSelected)
        {
            arena.ToggleClass(row, ClassTreeRowSelected, true);
        }

        var indent = new string(' ', Math.Min(depth, 6) * 2);
        var arrow = hasChildren ? (isCollapsed ? "▸ " : "▾ ") : "  ";
        var cls = node.Classes.Length > 0 ? $" .{node.Classes[0]}" : string.Empty;
        var showDebugName = !string.IsNullOrEmpty(node.Name)
            && !node.Name.Equals(node.Tag, StringComparison.OrdinalIgnoreCase);
        var dbg = showDebugName ? $" #{node.Name}" : string.Empty;
        var txt = string.IsNullOrWhiteSpace(node.Text) ? string.Empty : $" \"{Truncate(node.Text, 18)}\"";
        var rb = node.BoundaryFlags.Contains("RepaintBoundary", StringComparison.Ordinal) ? " [RB]" : string.Empty;
        var mod = node.InlineOverrides is { Length: > 0 } ? " *" : string.Empty;
        var label = Truncate($"{indent}{arrow}<{node.Tag}>{cls}{dbg}{txt}{rb}{mod}", 52);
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

        if (!isCollapsed)
        {
            for (var i = 0; i < node.Children.Length; i++)
            {
                AppendElementTreeRows(arena, container, node.Children[i], depth + 1, selectedId, ref selectedDto, ref added);
            }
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
            FormattableString.Invariant($"Radius: {t.BorderRadius:F0}px | ControlH: {t.ControlHeight:F0}px | PadMD: {t.PaddingMD:F0}px"));

        // 2. Live Theme Presets + Motion Toggle + Primary Brand Swatches
        var switchCard = CreateScopedNode(arena, ElementTag.Div, "DevToolsThemeSwitch", ClassCard);
        arena.AppendChild(parent, switchCard);

        AddTextLine(arena, switchCard, ClassCardTitle, "Live Theme Presets & Motion");

        var btnRow = CreateScopedNode(arena, ElementTag.Div, "DevToolsThemeBtnRow", ClassRow);
        arena.AppendChild(switchCard, btnRow);

        _themeLightButton = CreateThemePresetButton(arena, "Light", "light", !t.IsDark && !t.IsCompact);
        _themeDarkButton = CreateThemePresetButton(arena, "Dark", "dark", t.IsDark && !t.IsCompact);
        _themeCompactButton = CreateThemePresetButton(arena, "Compact", "compact", t.IsCompact);
        var motionBtn = CreateScopedNode(arena, ElementTag.Button, "DevToolsMotionToggle", ClassActionBtn);
        if (t.Motion) arena.ToggleClass(motionBtn, ClassActionBtnActive, true);
        arena.SetText(motionBtn, t.Motion ? "Motion:ON" : "Motion:OFF");
        arena.BindEvent(motionBtn, EventKind.Click, () =>
        {
            _ = _agent.ExecuteCommand(new DevToolsCommandDto("updateTheme", Motion: !t.Motion));
            Refresh();
        });

        arena.AppendChild(btnRow, _themeLightButton);
        arena.AppendChild(btnRow, _themeDarkButton);
        arena.AppendChild(btnRow, _themeCompactButton);
        arena.AppendChild(btnRow, motionBtn);

        // Live Brand Primary Color Swatches
        var brandRow = CreateScopedNode(arena, ElementTag.Div, "DevToolsBrandRow", ClassRow);
        arena.AppendChild(switchCard, brandRow);
        var brandLbl = CreateScopedNode(arena, ElementTag.Text, "DevToolsBrandLbl", ClassMutedText);
        arena.SetText(brandLbl, "Primary:");
        arena.AppendChild(brandRow, brandLbl);

        for (var i = 0; i < BrandColorPalette.Length; i++)
        {
            var hex = BrandColorPalette[i];
            var btn = CreateScopedNode(arena, ElementTag.Button, $"DevToolsPrimary_{i}");
            var decl = new InlineStyleBuilder(new StyleDeclaration())
                .FlexGrow(1f)
                .Height(22f)
                .BorderRadius(4f)
                .Border(string.Equals(t.ColorPrimary, hex, StringComparison.OrdinalIgnoreCase) ? 2f : 1f, ColorRgba.FromHex("#FFFFFF"))
                .Declaration;
            if (ColorRgba.TryParse(hex, out var col)) decl.Background = col;
            StyleResolver.SetInlineStyle(arena, btn, decl);
            arena.BindEvent(btn, EventKind.Click, () =>
            {
                _ = _agent.ExecuteCommand(new DevToolsCommandDto("updateTheme", PrimaryHex: hex));
                Refresh();
            });
            arena.AppendChild(brandRow, btn);
        }

        // 3. Semantic Color Swatches Card
        var swatchCard = CreateScopedNode(arena, ElementTag.Div, "DevToolsSwatchCard", ClassCard);
        arena.AppendChild(parent, swatchCard);

        AddTextLine(arena, swatchCard, ClassCardTitle, "Resolved Design Token Swatches");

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
        StyleResolver.SetInlineStyle(arena, nameText, new StyleDeclaration { FlexGrow = 1f });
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

        // 1. Live FPS & Budget Summary Card
        var topCard = CreateScopedNode(arena, ElementTag.Div, "DevToolsPerfSummary", ClassCard);
        arena.AppendChild(parent, topCard);

        var budgetTag = latest.TotalFrameMs <= 8.33 ? "120fps OK" : (latest.TotalFrameMs <= 16.67 ? "60fps OK" : "OVER 16.7ms");
        AddTextLine(arena, topCard, ClassCardTitle,
            FormattableString.Invariant($"FPS: {snapshot.AverageFps:F1} | #{latest.FrameNumber}: {latest.TotalFrameMs:F2} ms [{budgetTag}]"));
        AddTextLine(arena, topCard, ClassMetaText,
            FormattableString.Invariant($"Nodes: {latest.ActiveNodes} | LaidOut: {latest.NodesLaidOut} | DrawCmds: {latest.DrawCommands} | Alloc: {latest.ManagedAllocatedBytesDelta} B"));
        AddTextLine(arena, topCard, ClassMutedText,
            FormattableString.Invariant(
                $"RepaintBoundary: {snapshot.Memory.RepaintBoundaryHitRate * 100.0:F1}% ({snapshot.Memory.RepaintBoundaryCacheHits}H/{snapshot.Memory.RepaintBoundaryCacheMisses}M, {snapshot.Memory.RepaintBoundaryCount} layers)"));

        // 2. Recent 24-Frame Budget Bar Timeline
        var timelineCard = CreateScopedNode(arena, ElementTag.Div, "DevToolsPerfTimeline", ClassCard);
        arena.AppendChild(parent, timelineCard);

        var recent = snapshot.RecentFrames;
        var count = Math.Min(recent.Length, 24);
        AddTextLine(arena, timelineCard, ClassCardTitle, FormattableString.Invariant($"Recent Frame Timeline ({count} frames | green <=8.3ms, amber <=16.7ms)"));

        var barsRow = CreateScopedNode(arena, ElementTag.Div, "DevToolsPerfBars");
        var barsDecl = new InlineStyleBuilder(new StyleDeclaration())
            .FlexRow()
            .Height(42f)
            .Gap(2f)
            .Padding(4f)
            .Background(TreeBg)
            .BorderRadius(4f)
            .Declaration;
        barsDecl.AlignItems = (byte)AlignItems.End;
        StyleResolver.SetInlineStyle(arena, barsRow, barsDecl);
        arena.AppendChild(timelineCard, barsRow);

        if (count > 0)
        {
            var start = recent.Length - count;
            var maxMs = 16.7;
            for (var i = start; i < recent.Length; i++)
            {
                if (recent[i].TotalFrameMs > maxMs) maxMs = recent[i].TotalFrameMs;
            }
            var barW = MathF.Max(6f, (BarTrackWidth - 16f - (count - 1) * 2f) / Math.Max(count, 1));
            for (var i = start; i < recent.Length; i++)
            {
                var ms = recent[i].TotalFrameMs;
                var h = Math.Clamp((float)(ms / maxMs * 32.0), 4f, 32f);
                var col = ms <= 8.33 ? AccentGreen : (ms <= 16.67 ? AccentAmber : AccentRed);
                var bar = CreateScopedNode(arena, ElementTag.Div, "PerfFrameBar");
                StyleResolver.SetInlineStyle(arena, bar, new InlineStyleBuilder(new StyleDeclaration())
                    .Width(barW)
                    .Height(h)
                    .Background(col)
                    .BorderRadius(2f)
                    .Declaration);
                arena.AppendChild(barsRow, bar);
            }
        }

        // 3. 6-Stage Proportional Bar Breakdown Card
        var stagesCard = CreateScopedNode(arena, ElementTag.Div, "DevToolsPerfStages", ClassCard);
        arena.AppendChild(parent, stagesCard);

        AddTextLine(arena, stagesCard, ClassCardTitle, "6-Stage Frame Pipeline Breakdown");

        var stageSum = Math.Max(0.0001,
            latest.InputMs + latest.ReactiveFlushMs + latest.StyleMs + latest.LayoutMs + latest.PaintRecordMs + latest.GpuSubmitMs);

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

        AddStageRow(arena, stagesCard, "Input", latest.InputMs, stageSum, StageInputColor);
        AddStageRow(arena, stagesCard, "Reactive", latest.ReactiveFlushMs, stageSum, StageReactiveColor);
        AddStageRow(arena, stagesCard, "Style", latest.StyleMs, stageSum, StageStyleColor);
        AddStageRow(arena, stagesCard, "Layout", latest.LayoutMs, stageSum, StageLayoutColor);
        AddStageRow(arena, stagesCard, "Paint", latest.PaintRecordMs, stageSum, StagePaintColor);
        AddStageRow(arena, stagesCard, "GPU", latest.GpuSubmitMs, stageSum, StageGpuColor);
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

    private void BuildMemoryTab(NodeArena arena, NodeId parent, DevToolsFullSnapshotDto snapshot)
    {
        var m = snapshot.Memory;

        // 1. Memory Controls Row (Force GC + Take Snapshot + Clear Snapshot)
        var actionCard = CreateScopedNode(arena, ElementTag.Div, "DevToolsMemActions", ClassCard);
        arena.AppendChild(parent, actionCard);

        var btnRow = CreateScopedNode(arena, ElementTag.Div, "DevToolsMemBtnRow", ClassRow);
        arena.AppendChild(actionCard, btnRow);

        _forceGcButton = CreateScopedNode(arena, ElementTag.Button, "DevToolsForceGcBtn", ClassActionBtn);
        arena.SetText(_forceGcButton, "Force GC");
        arena.BindEvent(_forceGcButton, EventKind.Click, () =>
        {
            _ = _agent.ExecuteCommand(new DevToolsCommandDto("forceGc"));
            Refresh();
        });
        arena.AppendChild(btnRow, _forceGcButton);

        _takeMemorySnapshotButton = CreateScopedNode(arena, ElementTag.Button, "DevToolsSnapMemBtn", ClassActionBtn);
        if (_baselineMemorySnapshot is not null) arena.ToggleClass(_takeMemorySnapshotButton, ClassActionBtnActive, true);
        arena.SetText(_takeMemorySnapshotButton, "Take Snapshot");
        arena.BindEvent(_takeMemorySnapshotButton, EventKind.Click, () =>
        {
            _baselineMemorySnapshot = m;
            Refresh();
        });
        arena.AppendChild(btnRow, _takeMemorySnapshotButton);

        var clearSnapBtn = CreateScopedNode(arena, ElementTag.Button, "DevToolsClearSnapBtn", ClassActionBtn);
        arena.SetText(clearSnapBtn, "Clear Diff");
        arena.BindEvent(clearSnapBtn, EventKind.Click, () =>
        {
            _baselineMemorySnapshot = null;
            Refresh();
        });
        arena.AppendChild(btnRow, clearSnapBtn);

        if (_baselineMemorySnapshot is { } b)
        {
            var dHeapKb = (m.ManagedHeapBytes - b.ManagedHeapBytes) / 1024.0;
            var dNodes = m.ArenaActiveNodes - b.ArenaActiveNodes;
            var dEffects = m.ActiveReactiveEffects - b.ActiveReactiveEffects;
            var dTexKb = (m.GpuTextureMemoryBytes - b.GpuTextureMemoryBytes) / 1024.0;
            AddTextLine(arena, actionCard, ClassMetaText,
                FormattableString.Invariant($"Δ Diff: Heap {dHeapKb:+0.0;-0.0;0.0} KB | Nodes {dNodes:+0;-0;0} | Effects {dEffects:+0;-0;0} | Tex {dTexKb:+0.0;-0.0;0.0} KB"));
        }

        // 2. Managed Heap, Working Set & GC Card
        var gcCard = CreateScopedNode(arena, ElementTag.Div, "DevToolsMemGc", ClassCard);
        arena.AppendChild(parent, gcCard);

        AddTextLine(arena, gcCard, ClassCardTitle, "Process Working Set & Managed GC");
        AddTextLine(arena, gcCard, ClassMetaText,
            FormattableString.Invariant($"Heap: {m.ManagedHeapBytes / 1024.0:F1} KB | WorkingSet: {m.ProcessWorkingSetBytes / (1024.0 * 1024.0):F1} MB | Load: {m.GcMemoryLoadPercent}%"));
        AddTextLine(arena, gcCard, ClassMutedText,
            FormattableString.Invariant($"GC Gen0:{m.Gen0Collections}  Gen1:{m.Gen1Collections}  Gen2:{m.Gen2Collections} | TotalAlloc: {m.TotalAllocatedBytes / 1024.0:F0} KB"));

        // 3. NodeArena, StyleCache & GPU Texture Utilization Card
        var arenaCard = CreateScopedNode(arena, ElementTag.Div, "DevToolsMemArena", ClassCard);
        arena.AppendChild(parent, arenaCard);

        AddTextLine(arena, arenaCard, ClassCardTitle, "Arena, StyleCache & GPU Resources");
        var arenaRatio = m.ArenaCapacity > 0 ? (double)m.ArenaActiveNodes / m.ArenaCapacity : 0.0;
        AddProgressBarRow(
            arena,
            arenaCard,
            FormattableString.Invariant($"Arena: {m.ArenaActiveNodes}/{m.ArenaCapacity} ({arenaRatio * 100.0:F0}%)"),
            arenaRatio,
            AccentGreen);

        var texRatio = m.GpuTextureCacheMaxBytes > 0 ? (double)m.GpuTextureMemoryBytes / m.GpuTextureCacheMaxBytes : 0.0;
        AddTextLine(arena, arenaCard, ClassMetaText,
            FormattableString.Invariant($"GPU: {m.GpuBackendName} | Tex: {m.GpuCachedTextures} ({m.GpuTextureMemoryBytes / 1024.0:F1} KB, {texRatio * 100.0:F1}%)"));
        AddTextLine(arena, arenaCard, ClassMutedText,
            FormattableString.Invariant($"StyleCache: {m.CachedStyleSheets} ({m.StyleCacheHits}H/{m.StyleCacheMisses}M) | Effects: {m.ActiveReactiveEffects} | DLs: {m.GpuCachedDisplayLists}"));

        // 4. Native Heap Trend Sparkline Bars
        var trendCard = CreateScopedNode(arena, ElementTag.Div, "DevToolsMemTrend", ClassCard);
        arena.AppendChild(parent, trendCard);

        var trend = snapshot.MemoryTrend ?? [];
        AddTextLine(arena, trendCard, ClassMutedText,
            FormattableString.Invariant($"Managed Heap Trend ({trend.Length} samples)"));

        var barsRow = CreateScopedNode(arena, ElementTag.Div, "DevToolsMemTrendBars");
        var barsDecl = new InlineStyleBuilder(new StyleDeclaration())
            .FlexRow()
            .Height(40f)
            .Gap(2f)
            .Padding(4f)
            .Background(TreeBg)
            .BorderRadius(4f)
            .Declaration;
        barsDecl.AlignItems = (byte)AlignItems.End;
        StyleResolver.SetInlineStyle(arena, barsRow, barsDecl);
        arena.AppendChild(trendCard, barsRow);

        var count = Math.Min(trend.Length, 28);
        if (count > 0)
        {
            var start = trend.Length - count;
            long maxHeap = 1;
            for (var i = start; i < trend.Length; i++)
            {
                if (trend[i].ManagedHeapBytes > maxHeap) maxHeap = trend[i].ManagedHeapBytes;
            }

            var barWidth = MathF.Max(6f, (BarTrackWidth - 16f - (count - 1) * 2f) / Math.Max(count, 1));
            for (var i = start; i < trend.Length; i++)
            {
                var h = Math.Clamp((float)((double)trend[i].ManagedHeapBytes / maxHeap * 30.0), 4f, 30f);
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

    private static string BuildBreadcrumb(ElementNodeDto root, uint targetId)
    {
        var path = new List<string>(8);
        if (!CollectBreadcrumbPath(root, targetId, path))
        {
            return $"Node #{targetId}";
        }
        return string.Join(" > ", path);
    }

    private static bool CollectBreadcrumbPath(ElementNodeDto node, uint targetId, List<string> path)
    {
        var label = node.Classes.Length > 0 ? $"{node.Tag}.{node.Classes[0]}" : node.Tag;
        path.Add(label);
        if (node.NodeId == targetId) return true;
        for (var i = 0; i < node.Children.Length; i++)
        {
            if (CollectBreadcrumbPath(node.Children[i], targetId, path)) return true;
        }
        path.RemoveAt(path.Count - 1);
        return false;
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

    private static void AddProgressBarRow(NodeArena arena, NodeId card, string labelText, double ratio, ColorRgba color)
    {
        var clamped = Math.Clamp(ratio, 0.0, 1.0);
        var row = CreateScopedNode(arena, ElementTag.Div, "DevToolsProgressRow");
        StyleResolver.SetInlineStyle(arena, row, new InlineStyleBuilder(new StyleDeclaration())
            .FlexColumn()
            .Gap(2f)
            .Declaration);
        arena.AppendChild(card, row);

        var label = CreateScopedNode(arena, ElementTag.Text, "DevToolsProgressLbl", ClassMutedText);
        arena.SetText(label, labelText);
        arena.AppendChild(row, label);

        var track = CreateScopedNode(arena, ElementTag.Div, "DevToolsProgressTrack");
        StyleResolver.SetInlineStyle(arena, track, new InlineStyleBuilder(new StyleDeclaration())
            .FlexRow()
            .Height(6f)
            .Background(new ColorRgba(29, 36, 50, 255))
            .BorderRadius(3f)
            .Declaration);
        arena.AppendChild(row, track);

        var fill = CreateScopedNode(arena, ElementTag.Div, "DevToolsProgressFill");
        var fillWidth = (float)Math.Clamp(clamped * BarTrackWidth, 4.0, BarTrackWidth);
        StyleResolver.SetInlineStyle(arena, fill, new InlineStyleBuilder(new StyleDeclaration())
            .Width(fillWidth)
            .Height(6f)
            .Background(color)
            .BorderRadius(3f)
            .Declaration);
        arena.AppendChild(track, fill);
    }

    private static string Truncate(string text, int maxChars)
    {
        if (text.Length <= maxChars) return text;
        return string.Concat(text.AsSpan(0, Math.Max(1, maxChars - 1)), "…");
    }

    private static string TruncateLeft(string text, int maxChars)
    {
        if (text.Length <= maxChars) return text;
        return string.Concat("…", text.AsSpan(text.Length - Math.Max(1, maxChars - 1)));
    }

    private static ResolvedStyleSheet BuildPanelStyleSheet()
    {
        var css = new StyleSheetBuilder(StyleKey.ScopeId);

        css.Rule(".wdt-panel")
            .FlexColumn()
            .Padding(8f)
            .Gap(5f)
            .Background(PanelBg)
            .Border(1f, PanelBorder)
            .Color(TextPrimary)
            .FontSize(11.5f);

        css.Rule(".wdt-header")
            .FlexRow()
            .Height(24f)
            .Gap(4f)
            .AlignCenter();

        css.Rule(".wdt-title")
            .FlexGrow(1f)
            .FontSize(12f)
            .FontWeight(600)
            .Color(AccentLightBlue);

        css.Rule(".wdt-tool-btn")
            .Height(22f)
            .Padding(2f, 6f)
            .Background(new ColorRgba(28, 34, 46, 255))
            .Border(1f, PanelBorder)
            .BorderRadius(4f)
            .Color(TextMuted)
            .FontSize(10.5f);

        css.Rule(".wdt-tool-btn:hover")
            .BorderColor(AccentBlue)
            .Color(TextPrimary);

        css.Rule(".wdt-tool-btn.wdt-tool-btn-active")
            .Background(new ColorRgba(21, 52, 89, 255))
            .BorderColor(AccentBlue)
            .Color(AccentLightBlue);

        css.Rule(".wdt-tool-btn.wdt-tool-btn-cyan")
            .Background(new ColorRgba(17, 62, 66, 255))
            .BorderColor(AccentCyan)
            .Color(new ColorRgba(135, 232, 222, 255));

        css.Rule(".wdt-tool-btn.wdt-tool-btn-magenta")
            .Background(new ColorRgba(78, 22, 52, 255))
            .BorderColor(new ColorRgba(255, 64, 129, 255))
            .Color(new ColorRgba(255, 133, 192, 255));

        css.Rule(".wdt-close-btn")
            .Width(24f)
            .Height(22f)
            .Padding(1f, 6f)
            .Background(new ColorRgba(58, 27, 34, 255))
            .Border(1f, new ColorRgba(125, 48, 60, 255))
            .BorderRadius(4f)
            .Color(new ColorRgba(255, 140, 145, 255))
            .FontSize(12f);

        css.Rule(".wdt-close-btn:hover")
            .Background(new ColorRgba(125, 36, 48, 255))
            .Color(ColorRgba.FromHex("#FFFFFF"));

        css.Rule(".wdt-tab-bar")
            .FlexRow()
            .Height(24f)
            .Gap(4f);

        css.Rule(".wdt-tab-btn")
            .FlexGrow(1f)
            .Height(24f)
            .Padding(3f, 6f)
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
            .Gap(5f);

        css.Rule(".wdt-card")
            .FlexColumn()
            .Padding(6f)
            .Gap(4f)
            .Background(CardBg)
            .Border(1f, CardBorder)
            .BorderRadius(6f);

        css.Rule(".wdt-card-title")
            .FontSize(11f)
            .FontWeight(600)
            .Color(AccentLightBlue);

        css.Rule(".wdt-tree-scroll")
            .FlexColumn()
            .Height(208f)
            .Padding(4f)
            .Gap(2f)
            .Background(TreeBg)
            .Border(1f, CardBorder)
            .BorderRadius(6f);

        css.Rule(".wdt-tree-row")
            .Height(23f)
            .Padding(3f, 6f)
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
            .Gap(4f)
            .AlignCenter();

        css.Rule(".wdt-action-btn")
            .FlexGrow(1f)
            .Height(22f)
            .Padding(2f, 4f)
            .Background(new ColorRgba(30, 38, 52, 255))
            .Border(1f, PanelBorder)
            .BorderRadius(4f)
            .Color(TextPrimary)
            .FontSize(10.5f);

        css.Rule(".wdt-action-btn:hover")
            .BorderColor(AccentBlue)
            .Background(new ColorRgba(36, 52, 76, 255));

        css.Rule(".wdt-action-btn.wdt-action-btn-active")
            .Background(new ColorRgba(21, 52, 89, 255))
            .BorderColor(AccentBlue)
            .Color(AccentLightBlue);

        css.Rule(".wdt-action-btn.wdt-action-btn-warn")
            .Background(new ColorRgba(52, 29, 36, 255))
            .BorderColor(new ColorRgba(128, 52, 66, 255))
            .Color(new ColorRgba(255, 163, 158, 255));

        css.Rule(".wdt-meta-text")
            .FontSize(11f)
            .Color(TextPrimary);

        css.Rule(".wdt-muted-text")
            .FontSize(10.5f)
            .Color(TextMuted);

        css.Rule(".wdt-swatch-row")
            .FlexRow()
            .Height(26f)
            .Padding(4f, 8f)
            .Gap(8f)
            .AlignCenter()
            .Background(TreeBg)
            .Border(1f, new ColorRgba(34, 42, 58, 255))
            .BorderRadius(4f);

        return css.Build();
    }
}
