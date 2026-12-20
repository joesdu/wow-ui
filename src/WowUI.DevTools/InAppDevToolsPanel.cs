using System.Globalization;
using WowUI.Controls;
using WowUI.Core;
using WowUI.DevTools.Protocol;
using WowUI.Layout;
using WowUI.Platform.Abstractions;
using WowUI.Style;

namespace WowUI.DevTools;

/// <summary>Active inspection tab displayed inside <see cref="InAppDevToolsPanel"/>.</summary>
public enum DevToolsTab : byte
{
    /// <summary>Interactive element tree, search, breadcrumb, Styles cascade, Box Model, and live Content/DOM editor.</summary>
    Elements = 0,

    /// <summary>Active theme hash, algorithms, motion toggle, primary color palette, and semantic color swatches.</summary>
    Tokens = 1,

    /// <summary>Live FPS, recent frame-time timeline, 6-stage proportional breakdown, and RepaintBoundary hit rate.</summary>
    Perf = 2,

    /// <summary>Live Working Set, Managed Heap, Force GC, Heap Snapshot Diff, Arena/GPU progress bars, and trend sparkline.</summary>
    Memory = 3
}

/// <summary>Inspector sub-tab inside the Elements workspace of <see cref="InAppDevToolsPanel"/>.</summary>
public enum DevToolsElementsSubTab : byte
{
    /// <summary>Live <c>element.style</c> declaration editor, quick tweaks, and editable matched CSS cascade rules.</summary>
    Styles = 0,

    /// <summary>Interactive 4-layer Chrome Box Model editor and full computed style table.</summary>
    Computed = 1,

    /// <summary>Live element text, debug name, CSS classes, <c>data-*</c> attributes, and DOM tree mutation tools.</summary>
    Content = 2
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
/// Supports drag-to-resize docking (Right / Bottom with adaptive 2-column split), optional viewport-split mode,
/// live arbitrary CSS editing (<c>element.style</c> &amp; matched stylesheet rules with checkboxes and arrow-key nudging),
/// live element text/class/<c>data-*</c>/DOM mutations, Undo/Redo, and CSS export.
/// Unmounts cleanly when closed so idle steady-state frames stay 0 B / 0 GC.
/// </summary>
public sealed partial class InAppDevToolsPanel : WowComponent
{
    /// <summary>Component CSS scope key isolating DevTools panel styles from the inspected application.</summary>
    public static readonly ComponentStyleKey StyleKey = ComponentStyleKey.Register("WowUI.InAppDevToolsPanel");

    private const int PanelZIndex = 9000;
    private const float DefaultRightWidth = 440f;
    private const float DefaultBottomHeight = 320f;
    private const float BarTrackWidth = 376f;
    private const int MaxTreeRows = 160;

    private static readonly ushort ClassPanel = CssAtomRegistry.Intern("wdt-panel");
    private static readonly ushort ClassSplitter = CssAtomRegistry.Intern("wdt-splitter");
    private static readonly ushort ClassSplitterActive = CssAtomRegistry.Intern("wdt-splitter-active");
    private static readonly ushort ClassMainShell = CssAtomRegistry.Intern("wdt-main-shell");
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
    private static readonly ushort ClassSubTabBar = CssAtomRegistry.Intern("wdt-subtab-bar");
    private static readonly ushort ClassSubTabBtn = CssAtomRegistry.Intern("wdt-subtab-btn");
    private static readonly ushort ClassSubTabBtnActive = CssAtomRegistry.Intern("wdt-subtab-btn-active");
    private static readonly ushort ClassBody = CssAtomRegistry.Intern("wdt-body");
    private static readonly ushort ClassSplitRow = CssAtomRegistry.Intern("wdt-split-row");
    private static readonly ushort ClassSplitPane = CssAtomRegistry.Intern("wdt-split-pane");
    private static readonly ushort ClassCard = CssAtomRegistry.Intern("wdt-card");
    private static readonly ushort ClassCardTitle = CssAtomRegistry.Intern("wdt-card-title");
    private static readonly ushort ClassTreeScroll = CssAtomRegistry.Intern("wdt-tree-scroll");
    private static readonly ushort ClassTreeRow = CssAtomRegistry.Intern("wdt-tree-row");
    private static readonly ushort ClassTreeRowSelected = CssAtomRegistry.Intern("wdt-tree-row-selected");
    private static readonly ushort ClassTreeRowHidden = CssAtomRegistry.Intern("wdt-tree-row-hidden");
    private static readonly ushort ClassActionBtn = CssAtomRegistry.Intern("wdt-action-btn");
    private static readonly ushort ClassActionBtnActive = CssAtomRegistry.Intern("wdt-action-btn-active");
    private static readonly ushort ClassActionBtnWarn = CssAtomRegistry.Intern("wdt-action-btn-warn");
    private static readonly ushort ClassMiniBtn = CssAtomRegistry.Intern("wdt-mini-btn");
    private static readonly ushort ClassCheckBtn = CssAtomRegistry.Intern("wdt-check-btn");
    private static readonly ushort ClassCheckBtnOff = CssAtomRegistry.Intern("wdt-check-btn-off");
    private static readonly ushort ClassRow = CssAtomRegistry.Intern("wdt-row");
    private static readonly ushort ClassMetaText = CssAtomRegistry.Intern("wdt-meta-text");
    private static readonly ushort ClassMutedText = CssAtomRegistry.Intern("wdt-muted-text");
    private static readonly ushort ClassOverriddenText = CssAtomRegistry.Intern("wdt-overridden-text");
    private static readonly ushort ClassPropKey = CssAtomRegistry.Intern("wdt-prop-key");
    private static readonly ushort ClassPropVal = CssAtomRegistry.Intern("wdt-prop-val");
    private static readonly ushort ClassRuleBlock = CssAtomRegistry.Intern("wdt-rule-block");
    private static readonly ushort ClassRuleSelector = CssAtomRegistry.Intern("wdt-rule-selector");
    private static readonly ushort ClassDeclRow = CssAtomRegistry.Intern("wdt-decl-row");
    private static readonly ushort ClassInput = CssAtomRegistry.Intern("wdt-input");
    private static readonly ushort ClassInputPlaceholder = CssAtomRegistry.Intern("wdt-input-placeholder");
    private static readonly ushort ClassInputFocused = CssAtomRegistry.Intern("wdt-input-focused");
    private static readonly ushort ClassChip = CssAtomRegistry.Intern("wdt-chip");
    private static readonly ushort ClassStatusBar = CssAtomRegistry.Intern("wdt-status-bar");
    private static readonly ushort ClassSwatchRow = CssAtomRegistry.Intern("wdt-swatch-row");

    private static readonly ColorRgba PanelBg = new(17, 20, 27, 255);
    private static readonly ColorRgba PanelBorder = new(48, 57, 74, 255);
    private static readonly ColorRgba CardBg = new(22, 27, 38, 255);
    private static readonly ColorRgba CardBorder = new(41, 50, 68, 255);
    private static readonly ColorRgba TreeBg = new(13, 17, 23, 255);
    private static readonly ColorRgba RuleBg = new(16, 20, 29, 255);
    private static readonly ColorRgba InputBg = new(11, 14, 20, 255);
    private static readonly ColorRgba AccentBlue = new(64, 150, 255, 255);
    private static readonly ColorRgba AccentLightBlue = new(145, 202, 255, 255);
    private static readonly ColorRgba AccentCyan = new(54, 207, 201, 255);
    private static readonly ColorRgba AccentGreen = new(82, 196, 26, 255);
    private static readonly ColorRgba AccentAmber = new(250, 173, 20, 255);
    private static readonly ColorRgba AccentRed = new(255, 77, 79, 255);
    private static readonly ColorRgba AccentPurple = new(179, 127, 235, 255);
    private static readonly ColorRgba TextPrimary = new(230, 236, 245, 255);
    private static readonly ColorRgba TextMuted = new(142, 155, 176, 255);
    private static readonly ColorRgba TextDim = new(96, 108, 128, 255);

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

    private sealed record RuleEditTarget(ushort ScopeId, int SheetIndex, int RuleIndex, string Selector);

    private readonly DevToolsAgent _agent;
    private readonly Func<NodeId> _inspectedRootProvider;
    private readonly List<NodeId> _elementRowNodes = new(32);
    private readonly List<uint> _elementRowTargetIds = new(32);
    private readonly HashSet<uint> _collapsedNodeIds = [];
    private readonly NodeId[] _tabButtons = new NodeId[4];
    private readonly NodeId[] _elementsSubTabButtons = new NodeId[3];

    private IClipboard _clipboard = new InMemoryClipboard();
    private NodeArena? _arena;
    private ResolvedStyleSheet? _panelSheet;
    private NodeId _splitterNode = NodeId.None;
    private NodeId _mainShell = NodeId.None;
    private NodeId _bodyContainer = NodeId.None;
    private NodeId _treeScrollNode = NodeId.None;
    private NodeId _inspectorScrollNode = NodeId.None;
    private NodeId _statusBarText = NodeId.None;
    private float _savedTreeScrollY;
    private float _savedInspectorScrollY;

    // Header buttons
    private NodeId _pickerButton = NodeId.None;
    private NodeId _undoButton = NodeId.None;
    private NodeId _redoButton = NodeId.None;
    private NodeId _boundsButton = NodeId.None;
    private NodeId _repaintButton = NodeId.None;
    private NodeId _splitButton = NodeId.None;
    private NodeId _dockButton = NodeId.None;
    private NodeId _webButton = NodeId.None;
    private NodeId _closeButton = NodeId.None;

    // Tab controls
    private NodeId _themeLightButton = NodeId.None;
    private NodeId _themeDarkButton = NodeId.None;
    private NodeId _themeCompactButton = NodeId.None;
    private NodeId _opacityDownButton = NodeId.None;
    private NodeId _opacityUpButton = NodeId.None;
    private NodeId _resetStyleButton = NodeId.None;
    private NodeId _copyCssButton = NodeId.None;
    private NodeId _forceGcButton = NodeId.None;
    private NodeId _takeMemorySnapshotButton = NodeId.None;

    // Native live inputs
    private DevToolsInlineInput? _searchInput;
    private DevToolsInlineInput? _cssPropInput;
    private DevToolsInlineInput? _cssValInput;
    private NodeId _cssApplyButton = NodeId.None;
    private DevToolsInlineInput? _textContentInput;
    private NodeId _textApplyButton = NodeId.None;
    private DevToolsInlineInput? _nameInput;
    private DevToolsInlineInput? _addClassInput;
    private DevToolsInlineInput? _attrNameInput;
    private DevToolsInlineInput? _attrValInput;
    private DevToolsInlineInput? _boxValueInput;

    // Persistent drafts across refresh cycles
    private string _searchQuery = string.Empty;
    private string _cssPropDraft = "background";
    private string _cssValDraft = "#722ED1";
    private string _boxPropDraft = "padding";
    private string _boxValDraft = "12px";
    private string _attrNameDraft = "data-state";
    private string _attrValDraft = "active";
    private string _statusMessage = "Ready — F12 Chrome Inspector (Enter to apply, ↑/↓ nudge values, Ctrl+Z undo)";
    private RuleEditTarget? _activeRuleEditTarget;

    // Resize drag state
    private bool _isDraggingSplitter;
    private float _dragStartPointer;
    private float _dragStartSize;

    // Optional viewport-split root padding restoration state
    private bool _splitViewport;
    private bool _hasAppliedSplitPadding;
    private NodeId _splitRootNode = NodeId.None;
    private StyleDeclaration? _savedRootInlineBeforeSplit;

    private NodeId _lastObservedSelected = NodeId.None;
    private bool _lastObservedBounds;
    private bool _lastObservedRepaint;
    private bool _lastObservedPicker;
    private bool _isRefreshing;
    private bool _overlaySubscribed;
    private DevToolsTab _activeTab = DevToolsTab.Elements;
    private DevToolsElementsSubTab _activeElementsSubTab = DevToolsElementsSubTab.Styles;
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

    /// <summary>Currently active top-level tab inside the panel.</summary>
    public DevToolsTab ActiveTab => _activeTab;

    /// <summary>Currently active inspector sub-tab inside the Elements workspace.</summary>
    public DevToolsElementsSubTab ActiveElementsSubTab => _activeElementsSubTab;

    /// <summary>Pinned baseline memory snapshot used for live leak/growth diffing in the Memory tab.</summary>
    public MemoryTelemetryDto? BaselineMemorySnapshot => _baselineMemorySnapshot;

    /// <summary>Clipboard integration used by Copy CSS and input Copy/Cut/Paste shortcuts.</summary>
    public IClipboard Clipboard
    {
        get => _clipboard;
        set => _clipboard = value ?? new InMemoryClipboard();
    }

    /// <summary>Optional loopback HTTP URL of an active <see cref="DevToolsRemoteServer"/> shown in the header.</summary>
    public string? RemoteEndpointUrl { get; set; }

    /// <summary>Optional callback invoked when the user clicks the header <c>Web</c> button to launch the browser F12 view.</summary>
    public Action? OnOpenRemoteRequested { get; set; }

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
                SyncViewportSplitPadding();
                Refresh();
            }
        }
    }

    /// <summary>
    /// When <see langword="true"/>, reserves matching right/bottom padding on the inspected root so the application
    /// reflows alongside the docked DevTools panel (Chrome split-dock behavior) instead of being overlapped.
    /// Automatically restores original root padding on toggle-off or unmount.
    /// </summary>
    public bool SplitViewport
    {
        get => _splitViewport;
        set
        {
            if (_splitViewport == value) return;
            _splitViewport = value;
            if (IsOpen)
            {
                SyncViewportSplitPadding();
                UpdateHeaderToggleStates();
                if (_arena is not null && !_splitButton.IsNone && _arena.IsAlive(_splitButton))
                {
                    StyleResolver.ResolveNode(_arena, _splitButton);
                }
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
            var clamped = _dockPosition == DevToolsDockPosition.Right
                ? Math.Clamp(value, 260f, 920f)
                : Math.Clamp(value, 220f, 640f);
            if (MathF.Abs(_panelSize - clamped) < 0.5f) return;
            var wasWide = _panelSize >= 640f;
            _panelSize = clamped;
            if (IsOpen && _arena is not null)
            {
                ApplyRootPositioning(_arena, RootNode);
                SyncViewportSplitPadding();
                if (_dockPosition == DevToolsDockPosition.Right && wasWide != (_panelSize >= 640f) && _activeTab == DevToolsTab.Elements)
                {
                    Refresh();
                }
                else
                {
                    _agent.Pipeline.RequestFrame();
                }
            }
        }
    }

    /// <summary>Most recently captured snapshot displayed by this panel.</summary>
    public DevToolsFullSnapshotDto? LastSnapshot { get; private set; }

    /// <summary>Most recent feedback message displayed in the panel status bar.</summary>
    public string LastStatusMessage => _statusMessage;

    /// <summary>Clickable tree row <see cref="NodeId"/>s currently rendered in the Elements tab.</summary>
    public IReadOnlyList<NodeId> ElementRowNodes => _elementRowNodes;

    /// <summary>Inspected target <see cref="NodeId"/> raw values corresponding to <see cref="ElementRowNodes"/>.</summary>
    public IReadOnlyList<uint> ElementRowTargetIds => _elementRowTargetIds;

    /// <summary>Node handle for the header Element Picker toggle button when mounted.</summary>
    public NodeId PickerButtonNode => _pickerButton;

    /// <summary>Node handle for the header Undo button when mounted.</summary>
    public NodeId UndoButtonNode => _undoButton;

    /// <summary>Node handle for the header Redo button when mounted.</summary>
    public NodeId RedoButtonNode => _redoButton;

    /// <summary>Node handle for the header Dock position toggle button when mounted.</summary>
    public NodeId DockToggleButtonNode => _dockButton;

    /// <summary>Node handle for the header Split/Float viewport toggle button when mounted.</summary>
    public NodeId SplitToggleButtonNode => _splitButton;

    /// <summary>Node handle for the header close (<c>×</c>) button when mounted.</summary>
    public NodeId CloseButtonNode => _closeButton;

    /// <summary>Node handle for the header Layout Bounds toggle button when mounted.</summary>
    public NodeId LayoutBoundsButtonNode => _boundsButton;

    /// <summary>Node handle for the header Repaint Boundaries toggle button when mounted.</summary>
    public NodeId RepaintBoundariesButtonNode => _repaintButton;

    /// <summary>Node handle for the drag-to-resize splitter strip when mounted.</summary>
    public NodeId ResizeSplitterNode => _splitterNode;

    /// <summary>Node handle for the Elements tab <c>-Op</c> button when the Elements Styles sub-tab is active.</summary>
    public NodeId OpacityDownButtonNode => _opacityDownButton;

    /// <summary>Node handle for the Elements tab <c>+Op</c> button when the Elements Styles sub-tab is active.</summary>
    public NodeId OpacityUpButtonNode => _opacityUpButton;

    /// <summary>Node handle for the Elements tab <c>Reset</c> inline style button when active.</summary>
    public NodeId ResetStyleButtonNode => _resetStyleButton;

    /// <summary>Node handle for the Copy CSS button when the Elements Styles sub-tab is active.</summary>
    public NodeId CopyCssButtonNode => _copyCssButton;

    /// <summary>Node handle for the Elements tree search filter <see cref="ElementTag.Input"/>.</summary>
    public NodeId SearchInputNode => _searchInput?.Node ?? NodeId.None;

    /// <summary>Node handle for the freeform CSS property name <see cref="ElementTag.Input"/>.</summary>
    public NodeId CssPropertyInputNode => _cssPropInput?.Node ?? NodeId.None;

    /// <summary>Node handle for the freeform CSS property value <see cref="ElementTag.Input"/>.</summary>
    public NodeId CssValueInputNode => _cssValInput?.Node ?? NodeId.None;

    /// <summary>Node handle for the Apply CSS button.</summary>
    public NodeId CssApplyButtonNode => _cssApplyButton;

    /// <summary>Node handle for the element text content <see cref="ElementTag.Input"/> when Content sub-tab is active.</summary>
    public NodeId TextContentInputNode => _textContentInput?.Node ?? NodeId.None;

    /// <summary>Node handle for the Set Text button when Content sub-tab is active.</summary>
    public NodeId TextApplyButtonNode => _textApplyButton;

    /// <summary>Node handle for the Add Class <see cref="ElementTag.Input"/> when Content sub-tab is active.</summary>
    public NodeId AddClassInputNode => _addClassInput?.Node ?? NodeId.None;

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

    /// <summary>Returns the Elements inspector sub-tab button <see cref="NodeId"/> for <paramref name="subTab"/>.</summary>
    public NodeId GetElementsSubTabButtonNode(DevToolsElementsSubTab subTab) => _elementsSubTabButtons[(int)subTab];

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

    /// <summary>Switches the active Elements inspector sub-tab (<c>Styles</c> / <c>Computed</c> / <c>Content</c>).</summary>
    public void SelectElementsSubTab(DevToolsElementsSubTab subTab)
    {
        if (_activeElementsSubTab != subTab)
        {
            _activeElementsSubTab = subTab;
            _savedInspectorScrollY = 0f;
        }
        if (IsOpen && _activeTab == DevToolsTab.Elements)
        {
            Refresh();
        }
    }

    /// <summary>Returns a custom cursor hint (resize splitter, text input, hand) when <paramref name="hitNode"/> lies inside this panel.</summary>
    public CursorKind? ResolveCursorForNode(NodeId hitNode)
    {
        if (!IsOpen || _arena is null || hitNode.IsNone || !_arena.IsAlive(hitNode)) return null;
        if (!_splitterNode.IsNone && hitNode == _splitterNode)
        {
            return _dockPosition == DevToolsDockPosition.Right ? CursorKind.ResizeEW : CursorKind.ResizeNS;
        }
        if (_arena.GetTag(hitNode) == ElementTag.Input) return CursorKind.Text;
        if (_arena.GetTag(hitNode) == ElementTag.Button) return CursorKind.Hand;
        return null;
    }

    /// <summary>
    /// If <paramref name="hitNode"/> is one of this panel's Elements tree rows, returns <see langword="true"/>
    /// with the corresponding inspected target <see cref="NodeId"/> so hosts can live-highlight it in the viewport.
    /// </summary>
    public bool TryGetTreeRowTarget(NodeId hitNode, out NodeId target)
    {
        target = NodeId.None;
        if (!IsOpen || _arena is null || hitNode.IsNone || !_arena.IsAlive(hitNode)) return false;
        for (var i = 0; i < _elementRowNodes.Count; i++)
        {
            if (_elementRowNodes[i] == hitNode)
            {
                var candidate = new NodeId(_elementRowTargetIds[i]);
                if (_arena.IsAlive(candidate) && !_agent.IsNodeExcluded(candidate))
                {
                    target = candidate;
                    return true;
                }
                return false;
            }
        }
        return false;
    }

    /// <summary>Handles keyboard shortcuts (<c>Ctrl+Z</c>, <c>Ctrl+Y</c>, <c>H</c> hide toggle) when no text input inside the panel is focused.</summary>
    public bool HandlePanelKeyDown(VirtualKey key, KeyModifiers modifiers)
    {
        if (!IsOpen || _arena is null) return false;
        if (IsAnyPanelInputFocused()) return false;

        var ctrl = (modifiers & (KeyModifiers.Control | KeyModifiers.Meta)) != 0;
        var shift = (modifiers & KeyModifiers.Shift) != 0;

        if (ctrl && key == VirtualKey.Z)
        {
            ExecuteAndReport(new DevToolsCommandDto(shift ? "redo" : "undo"));
            return true;
        }
        if (ctrl && key == VirtualKey.Y)
        {
            ExecuteAndReport(new DevToolsCommandDto("redo"));
            return true;
        }
        if (!ctrl && modifiers == KeyModifiers.None && key == VirtualKey.H && _activeTab == DevToolsTab.Elements)
        {
            var sel = _agent.Overlay.SelectedNode;
            if (!sel.IsNone && _arena.IsAlive(sel))
            {
                ExecuteAndReport(new DevToolsCommandDto("toggleHidden", NodeId: sel.RawValue));
                return true;
            }
        }
        return false;
    }

    /// <summary>Scrolls the nearest scrollable pane inside the DevTools panel containing <paramref name="hitNode"/>.</summary>
    public bool HandleWheelAt(NodeId hitNode, float deltaY)
    {
        if (_arena is null || !IsOpen) return false;
        var cur = hitNode;
        while (!cur.IsNone && _arena.IsAlive(cur))
        {
            if (cur == _treeScrollNode && LayoutStyleTable.ScrollBy(_arena, _treeScrollNode, 0f, deltaY))
            {
                _savedTreeScrollY = LayoutStyleTable.GetScrollState(_arena, _treeScrollNode).ScrollOffsetY;
                _agent.Pipeline.RequestFrame();
                return true;
            }
            if (cur == _inspectorScrollNode && LayoutStyleTable.ScrollBy(_arena, _inspectorScrollNode, 0f, deltaY))
            {
                _savedInspectorScrollY = LayoutStyleTable.GetScrollState(_arena, _inspectorScrollNode).ScrollOffsetY;
                _agent.Pipeline.RequestFrame();
                return true;
            }
            if (cur == _bodyContainer && LayoutStyleTable.ScrollBy(_arena, _bodyContainer, 0f, deltaY))
            {
                _agent.Pipeline.RequestFrame();
                return true;
            }
            if (cur == RootNode) break;
            cur = _arena.GetTopology(cur).Parent;
        }
        return ScrollElementsTreeBy(deltaY);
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
        if (!_inspectorScrollNode.IsNone && _arena.IsAlive(_inspectorScrollNode) && LayoutStyleTable.ScrollBy(_arena, _inspectorScrollNode, 0f, deltaY))
        {
            _savedInspectorScrollY = LayoutStyleTable.GetScrollState(_arena, _inspectorScrollNode).ScrollOffsetY;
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
            UpdateStatusBarText();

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

        // Drag-to-resize splitter strip on the inner edge of the docked panel
        _splitterNode = CreateScopedNode(arena, ElementTag.Div, "DevToolsSplitter", ClassSplitter);
        ref var splitExt = ref LayoutStyleTable.Edit(arena, _splitterNode);
        splitExt.HasFlexShrink = true;
        splitExt.FlexShrink = 0f;
        arena.AddEventListener(_splitterNode, EventKind.PointerDown, evt =>
        {
            _isDraggingSplitter = true;
            _dragStartPointer = _dockPosition == DevToolsDockPosition.Right ? evt.PointerX : evt.PointerY;
            _dragStartSize = _panelSize;
            arena.ToggleClass(_splitterNode, ClassSplitterActive, true);
            StyleResolver.ResolveNode(arena, _splitterNode);
            evt.StopPropagation();
        });
        arena.AddEventListener(_splitterNode, EventKind.PointerMove, evt =>
        {
            if (!_isDraggingSplitter) return;
            var curPos = _dockPosition == DevToolsDockPosition.Right ? evt.PointerX : evt.PointerY;
            var delta = _dragStartPointer - curPos;
            PanelSize = _dragStartSize + delta;
            evt.StopPropagation();
        });
        arena.AddEventListener(_splitterNode, EventKind.PointerUp, evt =>
        {
            if (!_isDraggingSplitter) return;
            _isDraggingSplitter = false;
            if (arena.IsAlive(_splitterNode))
            {
                arena.ToggleClass(_splitterNode, ClassSplitterActive, false);
                StyleResolver.ResolveNode(arena, _splitterNode);
            }
            evt.StopPropagation();
        });
        arena.AppendChild(root, _splitterNode);

        _mainShell = CreateScopedNode(arena, ElementTag.Div, "DevToolsMainShell", ClassMainShell);
        arena.AppendChild(root, _mainShell);

        ApplyRootPositioning(arena, root);

        // Chrome F12 Header Bar: [Pick] Title [↶] [↷] [Bounds] [RB] [Split] [Dock] [Web?] [×]
        var header = CreateScopedNode(arena, ElementTag.Div, "DevToolsHeader", ClassHeader);
        arena.AppendChild(_mainShell, header);

        _pickerButton = CreateScopedNode(arena, ElementTag.Button, "DevToolsPickBtn", ClassToolBtn);
        arena.SetText(_pickerButton, "Pick");
        arena.BindEvent(_pickerButton, EventKind.Click, () =>
        {
            ExecuteAndReport(new DevToolsCommandDto("setPickerMode", PickerMode: !_agent.Overlay.IsPickerActive));
        });
        arena.AppendChild(header, _pickerButton);

        var title = CreateScopedNode(arena, ElementTag.Text, "DevToolsTitle", ClassTitle);
        arena.SetText(title, "WowUI F12");
        arena.AppendChild(header, title);

        _undoButton = CreateScopedNode(arena, ElementTag.Button, "DevToolsUndoBtn", ClassToolBtn);
        arena.SetText(_undoButton, "↶");
        arena.BindEvent(_undoButton, EventKind.Click, () => ExecuteAndReport(new DevToolsCommandDto("undo")));
        arena.AppendChild(header, _undoButton);

        _redoButton = CreateScopedNode(arena, ElementTag.Button, "DevToolsRedoBtn", ClassToolBtn);
        arena.SetText(_redoButton, "↷");
        arena.BindEvent(_redoButton, EventKind.Click, () => ExecuteAndReport(new DevToolsCommandDto("redo")));
        arena.AppendChild(header, _redoButton);

        _boundsButton = CreateScopedNode(arena, ElementTag.Button, "DevToolsBoundsBtn", ClassToolBtn);
        arena.SetText(_boundsButton, "Bounds");
        arena.BindEvent(_boundsButton, EventKind.Click, () =>
        {
            ExecuteAndReport(new DevToolsCommandDto("setOverlayFlags", ShowLayoutBounds: !_agent.Overlay.ShowLayoutBounds));
        });
        arena.AppendChild(header, _boundsButton);

        _repaintButton = CreateScopedNode(arena, ElementTag.Button, "DevToolsRepaintBtn", ClassToolBtn);
        arena.SetText(_repaintButton, "RB");
        arena.BindEvent(_repaintButton, EventKind.Click, () =>
        {
            ExecuteAndReport(new DevToolsCommandDto("setOverlayFlags", ShowRepaintBoundaries: !_agent.Overlay.ShowRepaintBoundaries));
        });
        arena.AppendChild(header, _repaintButton);

        _splitButton = CreateScopedNode(arena, ElementTag.Button, "DevToolsSplitBtn", ClassToolBtn);
        arena.SetText(_splitButton, _splitViewport ? "Split" : "Float");
        arena.BindEvent(_splitButton, EventKind.Click, () => SplitViewport = !SplitViewport);
        arena.AppendChild(header, _splitButton);

        _dockButton = CreateScopedNode(arena, ElementTag.Button, "DevToolsDockBtn", ClassToolBtn);
        arena.SetText(_dockButton, _dockPosition == DevToolsDockPosition.Right ? "Dock:B" : "Dock:R");
        arena.BindEvent(_dockButton, EventKind.Click, () =>
        {
            DockPosition = _dockPosition == DevToolsDockPosition.Right
                ? DevToolsDockPosition.Bottom
                : DevToolsDockPosition.Right;
        });
        arena.AppendChild(header, _dockButton);

        if (!string.IsNullOrWhiteSpace(RemoteEndpointUrl) || OnOpenRemoteRequested is not null)
        {
            _webButton = CreateScopedNode(arena, ElementTag.Button, "DevToolsWebBtn", ClassToolBtn);
            arena.SetText(_webButton, "Web");
            arena.BindEvent(_webButton, EventKind.Click, () =>
            {
                if (OnOpenRemoteRequested is not null)
                {
                    OnOpenRemoteRequested();
                    SetStatus($"Opened remote F12: {RemoteEndpointUrl ?? "browser"}");
                }
                else if (!string.IsNullOrWhiteSpace(RemoteEndpointUrl))
                {
                    _clipboard.SetText(RemoteEndpointUrl);
                    SetStatus($"Copied remote F12 URL: {RemoteEndpointUrl}");
                }
            });
            arena.AppendChild(header, _webButton);
        }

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
        arena.AppendChild(_mainShell, tabBar);

        AddTabButton(arena, tabBar, DevToolsTab.Elements, "Elements");
        AddTabButton(arena, tabBar, DevToolsTab.Tokens, "Tokens");
        AddTabButton(arena, tabBar, DevToolsTab.Perf, "Perf");
        AddTabButton(arena, tabBar, DevToolsTab.Memory, "Memory");

        // Tab content body
        _bodyContainer = CreateScopedNode(arena, ElementTag.ScrollView, "DevToolsBody", ClassBody);
        LayoutStyleTable.Edit(arena, _bodyContainer).SetOverflow(OverflowMode.Hidden, OverflowMode.Scroll);
        arena.AppendChild(_mainShell, _bodyContainer);

        // Status bar footer
        var statusBar = CreateScopedNode(arena, ElementTag.Div, "DevToolsStatusBar", ClassStatusBar);
        ref var sbExt = ref LayoutStyleTable.Edit(arena, statusBar);
        sbExt.HasFlexShrink = true;
        sbExt.FlexShrink = 0f;
        arena.AppendChild(_mainShell, statusBar);

        _statusBarText = CreateScopedNode(arena, ElementTag.Text, "DevToolsStatusText", ClassMutedText);
        arena.SetText(_statusBarText, _statusMessage);
        arena.AppendChild(statusBar, _statusBarText);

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

        SyncViewportSplitPadding();
        Refresh();
    }

    /// <inheritdoc />
    protected override void OnUnmounting()
    {
        RestoreViewportSplitPadding();

        if (_overlaySubscribed)
        {
            _agent.Overlay.Changed -= HandleOverlayChanged;
            _overlaySubscribed = false;
        }

        _agent.Overlay.IsPickerActive = false;
        _isDraggingSplitter = false;

        if (!RootNode.IsNone && _agent.ExcludedSubtreeRoot == RootNode)
        {
            _agent.ExcludedSubtreeRoot = NodeId.None;
        }

        ClearTransientControlHandles();
        _splitterNode = NodeId.None;
        _mainShell = NodeId.None;
        _bodyContainer = NodeId.None;
        _statusBarText = NodeId.None;
        _pickerButton = NodeId.None;
        _undoButton = NodeId.None;
        _redoButton = NodeId.None;
        _boundsButton = NodeId.None;
        _repaintButton = NodeId.None;
        _splitButton = NodeId.None;
        _dockButton = NodeId.None;
        _webButton = NodeId.None;
        _closeButton = NodeId.None;
        _collapsedNodeIds.Clear();
        _activeRuleEditTarget = null;
        Array.Clear(_tabButtons);
        Array.Clear(_elementsSubTabButtons);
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
                RestoreViewportSplitPadding();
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

    private void ClearTransientControlHandles()
    {
        _elementRowNodes.Clear();
        _elementRowTargetIds.Clear();
        _treeScrollNode = NodeId.None;
        _inspectorScrollNode = NodeId.None;
        _themeLightButton = NodeId.None;
        _themeDarkButton = NodeId.None;
        _themeCompactButton = NodeId.None;
        _opacityDownButton = NodeId.None;
        _opacityUpButton = NodeId.None;
        _resetStyleButton = NodeId.None;
        _copyCssButton = NodeId.None;
        _forceGcButton = NodeId.None;
        _takeMemorySnapshotButton = NodeId.None;
        _cssApplyButton = NodeId.None;
        _textApplyButton = NodeId.None;
        _searchInput = null;
        _cssPropInput = null;
        _cssValInput = null;
        _textContentInput = null;
        _nameInput = null;
        _addClassInput = null;
        _attrNameInput = null;
        _attrValInput = null;
        _boxValueInput = null;
        Array.Clear(_elementsSubTabButtons);
    }

    private bool IsAnyPanelInputFocused()
        => (_searchInput?.IsFocused ?? false)
        || (_cssPropInput?.IsFocused ?? false)
        || (_cssValInput?.IsFocused ?? false)
        || (_textContentInput?.IsFocused ?? false)
        || (_nameInput?.IsFocused ?? false)
        || (_addClassInput?.IsFocused ?? false)
        || (_attrNameInput?.IsFocused ?? false)
        || (_attrValInput?.IsFocused ?? false)
        || (_boxValueInput?.IsFocused ?? false);

    private void SetStatus(string message)
    {
        _statusMessage = message;
        UpdateStatusBarText();
    }

    private void UpdateStatusBarText()
    {
        if (_arena is not null && !_statusBarText.IsNone && _arena.IsAlive(_statusBarText))
        {
            _arena.SetText(_statusBarText, Truncate(_statusMessage, 78));
        }
    }

    private DevToolsCommandResultDto ExecuteAndReport(DevToolsCommandDto cmd, bool refreshAfter = true)
    {
        var res = _agent.ExecuteCommand(cmd);
        if (!string.IsNullOrWhiteSpace(res.Message))
        {
            _statusMessage = (res.Success ? "[OK] " : "[ERR] ") + res.Message;
        }
        if (refreshAfter)
        {
            Refresh();
        }
        else
        {
            UpdateStatusBarText();
            UpdateHeaderToggleStates();
            _agent.Pipeline.RequestFrame();
        }
        return res;
    }

    private void SyncViewportSplitPadding()
    {
        if (_arena is null) return;
        if (!_splitViewport)
        {
            RestoreViewportSplitPadding();
            return;
        }

        var inspectedRoot = _inspectedRootProvider();
        if (inspectedRoot.IsNone || !_arena.IsAlive(inspectedRoot) || inspectedRoot == RootNode)
        {
            return;
        }

        if (!_hasAppliedSplitPadding || _splitRootNode != inspectedRoot)
        {
            RestoreViewportSplitPadding();
            _savedRootInlineBeforeSplit = StyleResolver.GetInlineStyle(_arena, inspectedRoot);
            _splitRootNode = inspectedRoot;
            _hasAppliedSplitPadding = true;
        }

        var baseDecl = _savedRootInlineBeforeSplit?.Clone() ?? new StyleDeclaration();
        var curPad = baseDecl.Padding.HasValue ? baseDecl.Padding.Value : _arena.GetBoxModel(inspectedRoot).Padding;
        if (_dockPosition == DevToolsDockPosition.Right)
        {
            baseDecl.Padding = curPad with { Right = curPad.Right + _panelSize };
        }
        else
        {
            baseDecl.Padding = curPad with { Bottom = curPad.Bottom + _panelSize };
        }
        baseDecl.PaddingLength = Optional<CssEdgeInsets>.None;
        StyleResolver.SetInlineStyle(_arena, inspectedRoot, baseDecl);
        _arena.MarkDirty(inspectedRoot, DirtyFlags.Layout | DirtyFlags.Paint);
    }

    private void RestoreViewportSplitPadding()
    {
        if (!_hasAppliedSplitPadding) return;
        _hasAppliedSplitPadding = false;
        if (_arena is not null && !_splitRootNode.IsNone && _arena.IsAlive(_splitRootNode))
        {
            StyleResolver.SetInlineStyle(_arena, _splitRootNode, _savedRootInlineBeforeSplit?.Clone());
            _arena.MarkDirty(_splitRootNode, DirtyFlags.Layout | DirtyFlags.Paint);
        }
        _splitRootNode = NodeId.None;
        _savedRootInlineBeforeSplit = null;
    }

    private void HandleOverlayChanged()
    {
        if (_isRefreshing || !IsOpen) return;

        var selChanged = _agent.Overlay.SelectedNode != _lastObservedSelected;
        var boundsChanged = _agent.Overlay.ShowLayoutBounds != _lastObservedBounds;
        var rbChanged = _agent.Overlay.ShowRepaintBoundaries != _lastObservedRepaint;
        var pickerChanged = _agent.Overlay.IsPickerActive != _lastObservedPicker;

        if (!selChanged && !boundsChanged && !rbChanged && !pickerChanged) return;

        if (selChanged)
        {
            _activeRuleEditTarget = null;
        }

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
            ResolveIfAlive(_arena, _pickerButton);
            ResolveIfAlive(_arena, _boundsButton);
            ResolveIfAlive(_arena, _repaintButton);
            ResolveIfAlive(_arena, _undoButton);
            ResolveIfAlive(_arena, _redoButton);
        }
    }

    private static void ResolveIfAlive(NodeArena arena, NodeId node)
    {
        if (!node.IsNone && arena.IsAlive(node)) StyleResolver.ResolveNode(arena, node);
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
            _arena.ToggleClass(_pickerButton, ClassToolBtnCyan, _agent.Overlay.IsPickerActive);
        if (!_boundsButton.IsNone && _arena.IsAlive(_boundsButton))
            _arena.ToggleClass(_boundsButton, ClassToolBtnActive, _agent.Overlay.ShowLayoutBounds);
        if (!_repaintButton.IsNone && _arena.IsAlive(_repaintButton))
            _arena.ToggleClass(_repaintButton, ClassToolBtnMagenta, _agent.Overlay.ShowRepaintBoundaries);
        if (!_splitButton.IsNone && _arena.IsAlive(_splitButton))
        {
            _arena.ToggleClass(_splitButton, ClassToolBtnActive, _splitViewport);
            _arena.SetText(_splitButton, _splitViewport ? "Split" : "Float");
        }
        if (!_dockButton.IsNone && _arena.IsAlive(_dockButton))
            _arena.SetText(_dockButton, _dockPosition == DevToolsDockPosition.Right ? "Dock:B" : "Dock:R");
        if (!_undoButton.IsNone && _arena.IsAlive(_undoButton))
            _arena.ToggleClass(_undoButton, ClassToolBtnActive, _agent.CanUndo);
        if (!_redoButton.IsNone && _arena.IsAlive(_redoButton))
            _arena.ToggleClass(_redoButton, ClassToolBtnActive, _agent.CanRedo);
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
        if (!_inspectorScrollNode.IsNone && arena.IsAlive(_inspectorScrollNode))
        {
            _savedInspectorScrollY = LayoutStyleTable.GetScrollState(arena, _inspectorScrollNode).ScrollOffsetY;
        }

        ClearChildren(arena, _bodyContainer);
        ClearTransientControlHandles();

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

    private bool UseHorizontalElementsSplit => _dockPosition == DevToolsDockPosition.Bottom || _panelSize >= 640f;

    private void BuildElementsTab(NodeArena arena, NodeId parent, DevToolsFullSnapshotDto snapshot)
    {
        var selectedId = _agent.Overlay.SelectedNode.RawValue;
        ElementNodeDto? selectedDto = snapshot.RootElement is not null && selectedId != 0u
            ? FindNodeById(snapshot.RootElement, selectedId)
            : null;

        var horizontalSplit = UseHorizontalElementsSplit;

        NodeId treeColumn;
        NodeId inspectorColumn;
        if (horizontalSplit)
        {
            var splitContainer = CreateScopedNode(arena, ElementTag.Div, "DevToolsElementsSplit", ClassSplitRow);
            StyleResolver.SetInlineStyle(arena, splitContainer, new InlineStyleBuilder(new StyleDeclaration())
                .FlexRow()
                .FlexGrow(1f)
                .Gap(6f)
                .Declaration);
            arena.AppendChild(parent, splitContainer);

            treeColumn = CreateScopedNode(arena, ElementTag.Div, "DevToolsTreePane", ClassSplitPane);
            StyleResolver.SetInlineStyle(arena, treeColumn, new InlineStyleBuilder(new StyleDeclaration())
                .FlexColumn()
                .FlexGrow(1f)
                .Gap(4f)
                .Declaration);
            arena.AppendChild(splitContainer, treeColumn);

            inspectorColumn = CreateScopedNode(arena, ElementTag.ScrollView, "DevToolsInspectorPane", ClassSplitPane);
            LayoutStyleTable.Edit(arena, inspectorColumn).SetOverflow(OverflowMode.Hidden, OverflowMode.Scroll);
            StyleResolver.SetInlineStyle(arena, inspectorColumn, new InlineStyleBuilder(new StyleDeclaration())
                .FlexColumn()
                .FlexGrow(1.15f)
                .Gap(5f)
                .Declaration);
            if (_savedInspectorScrollY > 0f)
            {
                LayoutStyleTable.SetScrollOffset(arena, inspectorColumn, 0f, _savedInspectorScrollY);
            }
            arena.AppendChild(splitContainer, inspectorColumn);
            _inspectorScrollNode = inspectorColumn;
        }
        else
        {
            treeColumn = parent;
            inspectorColumn = parent;
        }

        // 1. Search filter + Tree actions row
        var searchRow = CreateScopedNode(arena, ElementTag.Div, "DevToolsSearchRow", ClassRow);
        SetNoShrink(arena, searchRow);
        arena.AppendChild(treeColumn, searchRow);

        _searchInput = CreateInlineInput(
            arena,
            searchRow,
            debugName: "DevToolsSearchInput",
            initialValue: _searchQuery,
            placeholder: "Filter tag / .class / #name / text...",
            flexGrow: 1f,
            enableNumericNudge: false,
            onTextChanged: q =>
            {
                _searchQuery = q;
                RebuildTreeRowsOnly();
            },
            onCommit: q =>
            {
                _searchQuery = q;
                RebuildTreeRowsOnly();
            });

        AddMiniActionButton(arena, searchRow, "DevToolsSelectParent", "↑Par", () =>
        {
            var sel = _agent.Overlay.SelectedNode;
            if (!sel.IsNone && arena.IsAlive(sel))
            {
                var p = arena.GetTopology(sel).Parent;
                if (!p.IsNone && arena.IsAlive(p))
                {
                    ExecuteAndReport(new DevToolsCommandDto("selectNode", NodeId: p.RawValue));
                }
            }
        });

        AddMiniActionButton(arena, searchRow, "DevToolsToggleFold",
            selectedId != 0u && _collapsedNodeIds.Contains(selectedId) ? "Exp" : "Fold",
            () =>
            {
                var sel = _agent.Overlay.SelectedNode.RawValue;
                if (sel != 0u)
                {
                    if (!_collapsedNodeIds.Remove(sel)) _collapsedNodeIds.Add(sel);
                    Refresh();
                }
            });

        // 2. Scrollable Collapsible Elements Tree (placed directly under search bar like Chrome F12)
        var treeScroll = CreateScopedNode(arena, ElementTag.ScrollView, "DevToolsElementsTree", ClassTreeScroll);
        ref var treeScrollExt = ref LayoutStyleTable.Edit(arena, treeScroll);
        treeScrollExt.SetOverflow(OverflowMode.Hidden, OverflowMode.Scroll);
        if (horizontalSplit)
        {
            StyleResolver.SetInlineStyle(arena, treeScroll, new InlineStyleBuilder(new StyleDeclaration())
                .FlexGrow(1f)
                .Declaration);
        }
        else
        {
            treeScrollExt.HasFlexShrink = true;
            treeScrollExt.FlexShrink = 0f;
            StyleResolver.SetInlineStyle(arena, treeScroll, new InlineStyleBuilder(new StyleDeclaration())
                .Height(216f)
                .Declaration);
        }
        arena.AddEventListener(treeScroll, EventKind.Scroll, evt =>
        {
            var dy = MathF.Abs(evt.DeltaY) > 0.01f ? evt.DeltaY : 24f;
            _ = ScrollElementsTreeBy(dy);
        });
        if (_savedTreeScrollY > 0f)
        {
            LayoutStyleTable.SetScrollOffset(arena, treeScroll, 0f, _savedTreeScrollY);
        }
        arena.AppendChild(treeColumn, treeScroll);
        _treeScrollNode = treeScroll;

        PopulateElementTreeRows(arena, treeScroll, snapshot.RootElement, selectedId, ref selectedDto);

        // 3. Breadcrumb bar + Quick DOM Toolbar (+Div, +Txt, +Btn, Dup, Hide, Del) below tree
        var crumbRow = CreateScopedNode(arena, ElementTag.Div, "DevToolsCrumbRow", ClassRow);
        SetNoShrink(arena, crumbRow);
        arena.AppendChild(treeColumn, crumbRow);
        var crumbText = CreateScopedNode(arena, ElementTag.Text, "DevToolsCrumb", ClassMutedText);
        StyleResolver.SetInlineStyle(arena, crumbText, new StyleDeclaration { FlexGrow = 1f });
        var crumb = snapshot.RootElement is not null && selectedId != 0u
            ? BuildBreadcrumb(snapshot.RootElement, selectedId)
            : (_agent.Overlay.IsPickerActive ? "PICK MODE: click any element in viewport..." : "Click an element in tree or press Pick (Ctrl+Shift+C)");
        arena.SetText(crumbText, TruncateLeft(crumb, 54));
        arena.AppendChild(crumbRow, crumbText);

        var domBar = CreateScopedNode(arena, ElementTag.Div, "DevToolsDomToolbar", ClassRow);
        SetNoShrink(arena, domBar);
        arena.AppendChild(treeColumn, domBar);

        AddMiniActionButton(arena, domBar, "DevToolsAddDiv", "+Div", () => InsertChildQuick("div", null));
        AddMiniActionButton(arena, domBar, "DevToolsAddTxt", "+Txt", () => InsertChildQuick("text", "New Text"));
        AddMiniActionButton(arena, domBar, "DevToolsAddBtn", "+Btn", () => InsertChildQuick("button", "Button"));
        AddMiniActionButton(arena, domBar, "DevToolsDupNode", "Dup", () =>
        {
            var sel = _agent.Overlay.SelectedNode;
            if (!sel.IsNone) ExecuteAndReport(new DevToolsCommandDto("duplicateNode", NodeId: sel.RawValue));
        });
        var hideBtn = AddMiniActionButton(arena, domBar, "DevToolsHideNode", selectedDto is { IsHidden: true } ? "Show" : "Hide", () =>
        {
            var sel = _agent.Overlay.SelectedNode;
            if (!sel.IsNone) ExecuteAndReport(new DevToolsCommandDto("toggleHidden", NodeId: sel.RawValue));
        });
        if (selectedDto is { IsHidden: true }) arena.ToggleClass(hideBtn, ClassToolBtnActive, true);
        var delBtn = AddMiniActionButton(arena, domBar, "DevToolsDelNode", "Del", () =>
        {
            var sel = _agent.Overlay.SelectedNode;
            if (!sel.IsNone) ExecuteAndReport(new DevToolsCommandDto("deleteNode", NodeId: sel.RawValue));
        });
        arena.ToggleClass(delBtn, ClassActionBtnWarn, true);

        // 5. Right / Bottom Inspector Sub-Tabs: Styles | Computed | Content
        var subTabBar = CreateScopedNode(arena, ElementTag.Div, "DevToolsSubTabBar", ClassSubTabBar);
        SetNoShrink(arena, subTabBar);
        arena.AppendChild(inspectorColumn, subTabBar);

        AddElementsSubTabButton(arena, subTabBar, DevToolsElementsSubTab.Styles, "Styles");
        AddElementsSubTabButton(arena, subTabBar, DevToolsElementsSubTab.Computed, "Computed");
        AddElementsSubTabButton(arena, subTabBar, DevToolsElementsSubTab.Content, "Content");

        switch (_activeElementsSubTab)
        {
            case DevToolsElementsSubTab.Styles:
                BuildStylesSubTab(arena, inspectorColumn, selectedDto);
                break;
            case DevToolsElementsSubTab.Computed:
                BuildComputedSubTab(arena, inspectorColumn, selectedDto);
                break;
            case DevToolsElementsSubTab.Content:
                BuildContentSubTab(arena, inspectorColumn, selectedDto);
                break;
        }
    }

    private void InsertChildQuick(string tag, string? text)
    {
        if (_arena is null) return;
        var target = _agent.Overlay.SelectedNode;
        if (target.IsNone || !_arena.IsAlive(target))
        {
            target = _inspectedRootProvider();
        }
        if (target.IsNone || !_arena.IsAlive(target)) return;
        ExecuteAndReport(new DevToolsCommandDto("insertElement", NodeId: target.RawValue, Tag: tag, Text: text, PositionMode: "append"));
    }

    private void RebuildTreeRowsOnly()
    {
        if (_arena is null || _treeScrollNode.IsNone || !_arena.IsAlive(_treeScrollNode) || LastSnapshot is null)
        {
            return;
        }

        ClearChildren(_arena, _treeScrollNode);
        _elementRowNodes.Clear();
        _elementRowTargetIds.Clear();
        ElementNodeDto? selDto = null;
        PopulateElementTreeRows(_arena, _treeScrollNode, LastSnapshot.RootElement, _agent.Overlay.SelectedNode.RawValue, ref selDto);
        StyleResolver.ResolveTree(_arena, _treeScrollNode);
        _arena.MarkDirty(_treeScrollNode, DirtyFlags.Layout | DirtyFlags.Paint);
        _agent.Pipeline.RequestFrame();
    }

    private void PopulateElementTreeRows(
        NodeArena arena,
        NodeId treeScroll,
        ElementNodeDto? rootElement,
        uint selectedId,
        ref ElementNodeDto? selectedDto)
    {
        if (rootElement is not null)
        {
            var q = _searchQuery.Trim();
            var added = 0;
            AppendElementTreeRows(arena, treeScroll, rootElement, depth: 0, selectedId, q, ref selectedDto, ref added);
            if (added == 0)
            {
                AddTextLine(arena, treeScroll, ClassMutedText, $"(No nodes matching \"{q}\")");
            }
            if (selectedDto is null && selectedId != 0u)
            {
                selectedDto = FindNodeById(rootElement, selectedId);
            }
        }
        else
        {
            AddTextLine(arena, treeScroll, ClassMutedText, "(No inspected nodes)");
        }
    }

    private static bool NodeMatchesQuery(ElementNodeDto node, string q)
    {
        if (q.Length == 0) return true;
        if (node.Tag.Contains(q, StringComparison.OrdinalIgnoreCase)) return true;
        if (!string.IsNullOrEmpty(node.Name) && node.Name.Contains(q, StringComparison.OrdinalIgnoreCase)) return true;
        if (!string.IsNullOrEmpty(node.Text) && node.Text.Contains(q, StringComparison.OrdinalIgnoreCase)) return true;
        for (var i = 0; i < node.Classes.Length; i++)
        {
            if (node.Classes[i].Contains(q, StringComparison.OrdinalIgnoreCase)) return true;
        }
        return false;
    }

    private static bool SubtreeMatchesQuery(ElementNodeDto node, string q)
    {
        if (q.Length == 0 || NodeMatchesQuery(node, q)) return true;
        for (var i = 0; i < node.Children.Length; i++)
        {
            if (SubtreeMatchesQuery(node.Children[i], q)) return true;
        }
        return false;
    }

    private void AppendElementTreeRows(
        NodeArena arena,
        NodeId container,
        ElementNodeDto node,
        int depth,
        uint selectedId,
        string query,
        ref ElementNodeDto? selectedDto,
        ref int added)
    {
        if (node.NodeId == selectedId)
        {
            selectedDto = node;
        }

        if (added >= MaxTreeRows) return;
        if (query.Length > 0 && !SubtreeMatchesQuery(node, query)) return;

        added++;
        var isSelected = node.NodeId == selectedId;
        var hasChildren = node.Children.Length > 0;
        var isCollapsed = hasChildren && query.Length == 0 && _collapsedNodeIds.Contains(node.NodeId);

        var row = CreateScopedNode(arena, ElementTag.Button, $"DevToolsRow_{node.NodeId}", ClassTreeRow);
        SetNoShrink(arena, row);
        if (isSelected) arena.ToggleClass(row, ClassTreeRowSelected, true);
        if (node.IsHidden) arena.ToggleClass(row, ClassTreeRowHidden, true);

        var indent = new string(' ', Math.Min(depth, 6) * 2);
        var arrow = hasChildren ? (isCollapsed ? "▸ " : "▾ ") : "  ";
        var cls = node.Classes.Length > 0 ? $" .{node.Classes[0]}" : string.Empty;
        var showDebugName = !string.IsNullOrEmpty(node.Name)
            && !node.Name.Equals(node.Tag, StringComparison.OrdinalIgnoreCase);
        var dbg = showDebugName ? $" #{node.Name}" : string.Empty;
        var txt = string.IsNullOrWhiteSpace(node.Text) ? string.Empty : $" \"{Truncate(node.Text, 16)}\"";
        var hid = node.IsHidden ? " [hidden]" : string.Empty;
        var rb = node.BoundaryFlags.Contains("RepaintBoundary", StringComparison.Ordinal) ? " [RB]" : string.Empty;
        var mod = node.InlineOverrides is { Length: > 0 } ? " *" : string.Empty;
        var label = Truncate($"{indent}{arrow}<{node.Tag}>{cls}{dbg}{txt}{hid}{rb}{mod}", 56);
        arena.SetText(row, label);

        var targetId = node.NodeId;
        arena.BindEvent(row, EventKind.Click, () =>
        {
            ExecuteAndReport(new DevToolsCommandDto("selectNode", NodeId: targetId));
        });
        arena.AddEventListener(row, EventKind.DoubleClick, evt =>
        {
            _ = _agent.ExecuteCommand(new DevToolsCommandDto("selectNode", NodeId: targetId));
            _activeElementsSubTab = DevToolsElementsSubTab.Content;
            Refresh();
        });
        arena.AddEventListener(row, EventKind.PointerEnter, _ =>
        {
            var t = new NodeId(targetId);
            if (_arena is not null && _arena.IsAlive(t) && !_agent.IsNodeExcluded(t))
            {
                _agent.Overlay.HoveredNode = t;
            }
        });
        arena.AddEventListener(row, EventKind.PointerLeave, _ =>
        {
            if (_agent.Overlay.HoveredNode.RawValue == targetId)
            {
                _agent.Overlay.HoveredNode = NodeId.None;
            }
        });

        arena.AppendChild(container, row);
        _elementRowNodes.Add(row);
        _elementRowTargetIds.Add(targetId);

        if (!isCollapsed)
        {
            for (var i = 0; i < node.Children.Length; i++)
            {
                AppendElementTreeRows(arena, container, node.Children[i], depth + 1, selectedId, query, ref selectedDto, ref added);
            }
        }
    }

    private void AddElementsSubTabButton(NodeArena arena, NodeId bar, DevToolsElementsSubTab subTab, string label)
    {
        var btn = CreateScopedNode(arena, ElementTag.Button, $"DevToolsSubTab_{label}", ClassSubTabBtn);
        if (_activeElementsSubTab == subTab) arena.ToggleClass(btn, ClassSubTabBtnActive, true);
        arena.SetText(btn, label);
        arena.BindEvent(btn, EventKind.Click, () => SelectElementsSubTab(subTab));
        arena.AppendChild(bar, btn);
        _elementsSubTabButtons[(int)subTab] = btn;
    }

    private DevToolsInlineInput CreateInlineInput(
        NodeArena arena,
        NodeId parent,
        string debugName,
        string? initialValue,
        string placeholder,
        float flexGrow = 1f,
        float? fixedWidth = null,
        bool enableNumericNudge = false,
        Action<string>? onTextChanged = null,
        Action<string>? onCommit = null,
        Action<string>? onNudge = null)
    {
        var node = CreateScopedNode(arena, ElementTag.Input, debugName, ClassInput);
        var decl = new StyleDeclaration();
        if (fixedWidth.HasValue) decl.Width = fixedWidth.Value;
        else decl.FlexGrow = flexGrow;
        StyleResolver.SetInlineStyle(arena, node, decl);
        arena.AppendChild(parent, node);

        var ctrl = new DevToolsInlineInput(
            _agent.Pipeline,
            initialValue,
            placeholder,
            ClassInputPlaceholder,
            ClassInputFocused,
            _clipboard,
            enableNumericNudge,
            onTextChanged,
            onCommit,
            onNudge);
        ctrl.Attach(arena, node);
        return ctrl;
    }

    private static NodeId AddMiniActionButton(NodeArena arena, NodeId parent, string debugName, string label, Action onClick)
    {
        var btn = CreateScopedNode(arena, ElementTag.Button, debugName, ClassMiniBtn);
        arena.SetText(btn, label);
        arena.BindEvent(btn, EventKind.Click, onClick);
        arena.AppendChild(parent, btn);
        return btn;
    }

    private static void SetNoShrink(NodeArena arena, NodeId node)
    {
        ref var ext = ref LayoutStyleTable.Edit(arena, node);
        ext.HasFlexShrink = true;
        ext.FlexShrink = 0f;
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
            builder.FlexRow().Width(_panelSize);
            decl.Height = Optional<float>.None;
        }
        else
        {
            ext.SetInset(
                top: LayoutLength.Auto,
                right: LayoutLength.Px(0f),
                bottom: LayoutLength.Px(0f),
                left: LayoutLength.Px(0f));
            builder.FlexColumn().Height(_panelSize);
            decl.Width = Optional<float>.None;
        }

        StyleResolver.SetInlineStyle(arena, root, decl);

        if (!_splitterNode.IsNone && arena.IsAlive(_splitterNode))
        {
            var sDecl = new StyleDeclaration();
            if (_dockPosition == DevToolsDockPosition.Right) sDecl.Width = 5f;
            else sDecl.Height = 5f;
            StyleResolver.SetInlineStyle(arena, _splitterNode, sDecl);
        }
    }

    private static NodeId CreateScopedNode(NodeArena arena, ElementTag tag, string debugName, ushort classAtom = 0)
    {
        var node = arena.CreateNode(tag, debugName);
        StyleResolver.SetNodeScope(arena, node, StyleKey.ScopeId);
        if (classAtom != 0)
        {
            arena.ToggleClass(node, classAtom, true);
            if (classAtom == ClassHeader || classAtom == ClassTabBar || classAtom == ClassSubTabBar
                || classAtom == ClassCard || classAtom == ClassSwatchRow || classAtom == ClassRuleBlock)
            {
                SetNoShrink(arena, node);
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
            .Background(PanelBg)
            .Border(1f, PanelBorder)
            .Color(TextPrimary)
            .FontSize(11.5f);

        css.Rule(".wdt-splitter")
            .Background(new ColorRgba(34, 42, 58, 255));

        css.Rule(".wdt-splitter:hover")
            .Background(AccentBlue);

        css.Rule(".wdt-splitter.wdt-splitter-active")
            .Background(AccentCyan);

        css.Rule(".wdt-main-shell")
            .FlexColumn()
            .FlexGrow(1f)
            .Padding(6f)
            .Gap(5f);

        css.Rule(".wdt-header")
            .FlexRow()
            .Height(24f)
            .Gap(3f)
            .AlignCenter();

        css.Rule(".wdt-title")
            .FlexGrow(1f)
            .FontSize(11.5f)
            .FontWeight(600)
            .Color(AccentLightBlue);

        css.Rule(".wdt-tool-btn")
            .Height(22f)
            .Padding(2f, 5f)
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
            .Width(22f)
            .Height(22f)
            .Padding(1f, 5f)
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

        css.Rule(".wdt-subtab-bar")
            .FlexRow()
            .Height(22f)
            .Gap(3f);

        css.Rule(".wdt-subtab-btn")
            .FlexGrow(1f)
            .Height(22f)
            .Padding(2f, 6f)
            .Background(new ColorRgba(20, 25, 35, 255))
            .Border(1f, CardBorder)
            .BorderRadius(4f)
            .Color(TextMuted)
            .FontSize(10.5f);

        css.Rule(".wdt-subtab-btn:hover")
            .BorderColor(AccentBlue)
            .Color(TextPrimary);

        css.Rule(".wdt-subtab-btn.wdt-subtab-btn-active")
            .Background(new ColorRgba(24, 48, 82, 255))
            .BorderColor(AccentBlue)
            .Color(AccentLightBlue);

        css.Rule(".wdt-body")
            .FlexColumn()
            .FlexGrow(1f)
            .Gap(5f);

        css.Rule(".wdt-split-row")
            .FlexRow()
            .FlexGrow(1f)
            .Gap(6f);

        css.Rule(".wdt-split-pane")
            .FlexColumn()
            .Gap(4f);

        css.Rule(".wdt-card")
            .FlexColumn()
            .Padding(5f)
            .Gap(3f)
            .Background(CardBg)
            .Border(1f, CardBorder)
            .BorderRadius(5f);

        css.Rule(".wdt-card-title")
            .FontSize(11f)
            .FontWeight(600)
            .Color(AccentLightBlue);

        css.Rule(".wdt-tree-scroll")
            .FlexColumn()
            .Padding(3f)
            .Gap(1f)
            .Background(TreeBg)
            .Border(1f, CardBorder)
            .BorderRadius(5f);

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

        css.Rule(".wdt-tree-row.wdt-tree-row-hidden")
            .Color(TextDim)
            .Opacity(0.65f);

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

        css.Rule(".wdt-mini-btn")
            .Height(20f)
            .Padding(1f, 5f)
            .Background(new ColorRgba(28, 35, 48, 255))
            .Border(1f, PanelBorder)
            .BorderRadius(3f)
            .Color(TextPrimary)
            .FontSize(10f);

        css.Rule(".wdt-mini-btn:hover")
            .BorderColor(AccentBlue)
            .Background(new ColorRgba(36, 52, 76, 255));

        css.Rule(".wdt-mini-btn.wdt-tool-btn-active")
            .Background(new ColorRgba(21, 52, 89, 255))
            .BorderColor(AccentBlue)
            .Color(AccentLightBlue);

        css.Rule(".wdt-mini-btn.wdt-action-btn-warn")
            .Background(new ColorRgba(52, 29, 36, 255))
            .BorderColor(new ColorRgba(128, 52, 66, 255))
            .Color(new ColorRgba(255, 163, 158, 255));

        css.Rule(".wdt-check-btn")
            .Width(18f)
            .Height(18f)
            .Padding(0f, 3f)
            .Background(new ColorRgba(20, 56, 98, 255))
            .Border(1f, AccentBlue)
            .BorderRadius(3f)
            .Color(AccentLightBlue)
            .FontSize(10f);

        css.Rule(".wdt-check-btn.wdt-check-btn-off")
            .Background(InputBg)
            .BorderColor(PanelBorder)
            .Color(TextDim);

        css.Rule(".wdt-input")
            .Height(22f)
            .Padding(2f, 6f)
            .Background(InputBg)
            .Border(1f, PanelBorder)
            .BorderRadius(4f)
            .Color(TextPrimary)
            .FontSize(10.5f);

        css.Rule(".wdt-input.wdt-input-placeholder")
            .Color(TextDim);

        css.Rule(".wdt-input.wdt-input-focused")
            .BorderColor(AccentBlue)
            .Background(new ColorRgba(14, 20, 30, 255));

        css.Rule(".wdt-rule-block")
            .FlexColumn()
            .Padding(5f)
            .Gap(3f)
            .Background(RuleBg)
            .Border(1f, new ColorRgba(34, 42, 58, 255))
            .BorderRadius(5f);

        css.Rule(".wdt-rule-selector")
            .FontSize(10.5f)
            .FontWeight(600)
            .Color(new ColorRgba(229, 192, 123, 255));

        css.Rule(".wdt-decl-row")
            .FlexRow()
            .Gap(4f)
            .AlignCenter()
            .Padding(1f, 2f);

        css.Rule(".wdt-prop-key")
            .FontSize(10.5f)
            .Color(new ColorRgba(121, 192, 255, 255));

        css.Rule(".wdt-prop-val")
            .FontSize(10.5f)
            .Color(new ColorRgba(255, 166, 87, 255));

        css.Rule(".wdt-overridden-text")
            .FontSize(10.5f)
            .Color(TextDim);

        css.Rule(".wdt-chip")
            .Height(20f)
            .Padding(1f, 6f)
            .Background(new ColorRgba(28, 39, 58, 255))
            .Border(1f, new ColorRgba(58, 78, 112, 255))
            .BorderRadius(4f)
            .Color(AccentLightBlue)
            .FontSize(10f);

        css.Rule(".wdt-chip:hover")
            .BorderColor(AccentRed)
            .Color(new ColorRgba(255, 163, 158, 255));

        css.Rule(".wdt-status-bar")
            .FlexRow()
            .Height(18f)
            .Padding(1f, 4f)
            .Background(TreeBg)
            .Border(1f, CardBorder)
            .BorderRadius(3f)
            .AlignCenter();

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
