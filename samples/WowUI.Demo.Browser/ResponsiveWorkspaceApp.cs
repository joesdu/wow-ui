using System.Globalization;
using WowUI.Controls;
using WowUI.Core;
using WowUI.Layout;
using WowUI.Lucide.Icons;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.Demo.Browser;

/// <summary>Responsive viewport breakpoint tiers for <see cref="ResponsiveWorkspaceApp"/>.</summary>
public enum WorkspaceBreakpoint : byte
{
    /// <summary>Desktop layout (&gt;= 920px): full left sidebar, 4-column KPI grid, side-by-side panels.</summary>
    Desktop = 0,

    /// <summary>Tablet layout (560px..919px): 64px compact icon rail, 2x2 KPI grid, side-by-side panels.</summary>
    Tablet = 1,

    /// <summary>Phone layout (&lt; 560px): compact top bar, 2x2 mobile KPI grid, single-column stack, fixed bottom tab bar.</summary>
    Phone = 2
}

/// <summary>
/// Full native WowUI responsive workspace demo designed for real WebAssembly (Skwasm) rendering across
/// Desktop, Tablet, and Phone viewports using one shared component tree, <see cref="NodeArena"/>,
/// pure C# Flexbox layout, <see cref="ScrollViewController"/>, Lucide GPU vector icons, and Ant Design tokens.
/// </summary>
public sealed class ResponsiveWorkspaceApp : WowComponent
{
    private static readonly ComponentStyleKey StyleKey = ComponentStyleKey.Register("ResponsiveWorkspaceApp");

    private static readonly ushort ClsRoot = CssAtomRegistry.Intern("rw-root");
    private static readonly ushort ClsBodyRow = CssAtomRegistry.Intern("rw-body-row");
    private static readonly ushort ClsSidebar = CssAtomRegistry.Intern("rw-sidebar");
    private static readonly ushort ClsSidebarCompact = CssAtomRegistry.Intern("rw-sidebar-compact");
    private static readonly ushort ClsBrand = CssAtomRegistry.Intern("rw-brand");
    private static readonly ushort ClsBrandBadge = CssAtomRegistry.Intern("rw-brand-badge");
    private static readonly ushort ClsBrandTitle = CssAtomRegistry.Intern("rw-brand-title");
    private static readonly ushort ClsBrandSub = CssAtomRegistry.Intern("rw-brand-sub");
    private static readonly ushort ClsNavList = CssAtomRegistry.Intern("rw-nav-list");
    private static readonly ushort ClsNavBtn = CssAtomRegistry.Intern("rw-nav-btn");
    private static readonly ushort ClsNavBtnCompact = CssAtomRegistry.Intern("rw-nav-btn-compact");
    private static readonly ushort ClsNavBtnActive = CssAtomRegistry.Intern("rw-nav-btn-active");
    private static readonly ushort ClsNavText = CssAtomRegistry.Intern("rw-nav-text");
    private static readonly ushort ClsSidebarFooter = CssAtomRegistry.Intern("rw-sidebar-footer");
    private static readonly ushort ClsMainCol = CssAtomRegistry.Intern("rw-main-col");
    private static readonly ushort ClsTopBar = CssAtomRegistry.Intern("rw-topbar");
    private static readonly ushort ClsTopBarPhone = CssAtomRegistry.Intern("rw-topbar-phone");
    private static readonly ushort ClsTopLeft = CssAtomRegistry.Intern("rw-top-left");
    private static readonly ushort ClsTopRight = CssAtomRegistry.Intern("rw-top-right");
    private static readonly ushort ClsCrumb = CssAtomRegistry.Intern("rw-crumb");
    private static readonly ushort ClsPageTitle = CssAtomRegistry.Intern("rw-page-title");
    private static readonly ushort ClsBpPill = CssAtomRegistry.Intern("rw-bp-pill");
    private static readonly ushort ClsIconBtn = CssAtomRegistry.Intern("rw-icon-btn");
    private static readonly ushort ClsPrimaryBtn = CssAtomRegistry.Intern("rw-primary-btn");
    private static readonly ushort ClsScroll = CssAtomRegistry.Intern("rw-scroll");
    private static readonly ushort ClsContent = CssAtomRegistry.Intern("rw-content");
    private static readonly ushort ClsContentCompact = CssAtomRegistry.Intern("rw-content-compact");
    private static readonly ushort ClsKpiOuter = CssAtomRegistry.Intern("rw-kpi-outer");
    private static readonly ushort ClsKpiOuterStacked = CssAtomRegistry.Intern("rw-kpi-outer-stacked");
    private static readonly ushort ClsKpiHalf = CssAtomRegistry.Intern("rw-kpi-half");
    private static readonly ushort ClsKpiCard = CssAtomRegistry.Intern("rw-kpi-card");
    private static readonly ushort ClsKpiCardPhone = CssAtomRegistry.Intern("rw-kpi-card-phone");
    private static readonly ushort ClsKpiLabel = CssAtomRegistry.Intern("rw-kpi-label");
    private static readonly ushort ClsKpiValue = CssAtomRegistry.Intern("rw-kpi-value");
    private static readonly ushort ClsKpiValuePhone = CssAtomRegistry.Intern("rw-kpi-value-phone");
    private static readonly ushort ClsKpiDelta = CssAtomRegistry.Intern("rw-kpi-delta");
    private static readonly ushort ClsSplitGrid = CssAtomRegistry.Intern("rw-split-grid");
    private static readonly ushort ClsSplitStacked = CssAtomRegistry.Intern("rw-split-stacked");
    private static readonly ushort ClsCard = CssAtomRegistry.Intern("rw-card");
    private static readonly ushort ClsCardGrow = CssAtomRegistry.Intern("rw-card-grow");
    private static readonly ushort ClsCardHead = CssAtomRegistry.Intern("rw-card-head");
    private static readonly ushort ClsCardHeadStacked = CssAtomRegistry.Intern("rw-card-head-stacked");
    private static readonly ushort ClsLegendRow = CssAtomRegistry.Intern("rw-legend-row");
    private static readonly ushort ClsLegendDot = CssAtomRegistry.Intern("rw-legend-dot");
    private static readonly ushort ClsCardTitle = CssAtomRegistry.Intern("rw-card-title");
    private static readonly ushort ClsCardSub = CssAtomRegistry.Intern("rw-card-sub");
    private static readonly ushort ClsChartArea = CssAtomRegistry.Intern("rw-chart-area");
    private static readonly ushort ClsBarCol = CssAtomRegistry.Intern("rw-bar-col");
    private static readonly ushort ClsBarPair = CssAtomRegistry.Intern("rw-bar-pair");
    private static readonly ushort ClsBarPrimary = CssAtomRegistry.Intern("rw-bar-primary");
    private static readonly ushort ClsBarMint = CssAtomRegistry.Intern("rw-bar-mint");
    private static readonly ushort ClsBarSelected = CssAtomRegistry.Intern("rw-bar-selected");
    private static readonly ushort ClsBarLabel = CssAtomRegistry.Intern("rw-bar-label");
    private static readonly ushort ClsTrackList = CssAtomRegistry.Intern("rw-track-list");
    private static readonly ushort ClsTrackRow = CssAtomRegistry.Intern("rw-track-row");
    private static readonly ushort ClsTrackRowSelected = CssAtomRegistry.Intern("rw-track-row-selected");
    private static readonly ushort ClsTrackMeta = CssAtomRegistry.Intern("rw-track-meta");
    private static readonly ushort ClsTrackName = CssAtomRegistry.Intern("rw-track-name");
    private static readonly ushort ClsTrackDetail = CssAtomRegistry.Intern("rw-track-detail");
    private static readonly ushort ClsStatusBadge = CssAtomRegistry.Intern("rw-status-badge");
    private static readonly ushort ClsIconGrid = CssAtomRegistry.Intern("rw-icon-grid");
    private static readonly ushort ClsIconTile = CssAtomRegistry.Intern("rw-icon-tile");
    private static readonly ushort ClsIconTilePhone = CssAtomRegistry.Intern("rw-icon-tile-phone");
    private static readonly ushort ClsIconLabel = CssAtomRegistry.Intern("rw-icon-label");
    private static readonly ushort ClsSwatchRow = CssAtomRegistry.Intern("rw-swatch-row");
    private static readonly ushort ClsSwatch = CssAtomRegistry.Intern("rw-swatch");
    private static readonly ushort ClsSwatchActive = CssAtomRegistry.Intern("rw-swatch-active");
    private static readonly ushort ClsBottomNav = CssAtomRegistry.Intern("rw-bottom-nav");
    private static readonly ushort ClsBottomTab = CssAtomRegistry.Intern("rw-bottom-tab");
    private static readonly ushort ClsBottomTabActive = CssAtomRegistry.Intern("rw-bottom-tab-active");
    private static readonly ushort ClsBottomTabText = CssAtomRegistry.Intern("rw-bottom-tab-text");
    private static readonly ushort ClsProgTrack = CssAtomRegistry.Intern("rw-prog-track");
    private static readonly ushort ClsProgFill = CssAtomRegistry.Intern("rw-prog-fill");
    private static readonly ushort ClsActionChip = CssAtomRegistry.Intern("rw-action-chip");
    private static readonly ushort ClsActionChipActive = CssAtomRegistry.Intern("rw-action-chip-active");

    private static readonly string[] NavTitles = ["Dashboard", "Components", "Benchmarks", "Settings"];
    private static readonly string[] MobileNavTitles = ["Home", "UI", "Stats", "Prefs"];
    private static readonly string[] AccentHexes = ["#1677FF", "#00B96B", "#722ED1", "#EB2F96"];
    private static readonly string[] AccentNames = ["Ant Blue", "Mint", "Violet", "Magenta"];

    private static readonly (string Label, float PrimaryH, float MintH, string Detail)[] ChartBars =
    [
        ("Mon", 72f, 52f, "Mon: 1.42ms layout · 120fps"),
        ("Tue", 104f, 84f, "Tue: 1.51ms layout · 0 B alloc"),
        ("Wed", 88f, 68f, "Wed: 1.15ms theme swap · 10k nodes"),
        ("Thu", 122f, 98f, "Thu: 10.1us RelayoutBoundary"),
        ("Fri", 112f, 92f, "Fri: 6.59us 100k VirtualList"),
        ("Sat", 96f, 78f, "Sat: 0 IL warnings · Native AOT")
    ];

    private static readonly (string Name, string Detail, string Status)[] PlatformTracks =
    [
        ("Windows · Vulkan", "Win32 HWND + NImpeller AOT", "Verified"),
        ("macOS · Metal", "Cocoa CAMetalLayer (arm64)", "Verified"),
        ("Linux · Wayland", "Wayland / X11 + Vulkan", "Verified"),
        ("Android · Vulkan", "SurfaceView + GLES3 fallback", "Verified"),
        ("iOS · Metal AOT", "UIView + impeller.framework", "Verified"),
        ("Web · Skwasm", "SkiaSharp WASM + WebGL2", "Live")
    ];

    private static readonly (string Name, string Value, float Ratio)[] BenchmarkRows =
    [
        ("Flexbox 10k Layout (0 B)", "1.61 ms", 0.72f),
        ("RelayoutBoundary 10k (0 B)", "10.1 us", 0.96f),
        ("CSS Grid 1,000 Cells (0 B)", "140 us", 0.88f),
        ("10k Theme Switch (0 B)", "1.15 ms", 0.80f),
        ("100k Fenwick VirtualList", "6.59 us", 0.94f),
        ("AOT Cold Start TTFF (Win)", "188 ms", 0.68f)
    ];

    private readonly Signal<int> _activeTab = new(0);
    private readonly Signal<int> _buildRuns = new(12);
    private readonly Signal<int> _selectedBar = new(3);
    private readonly Signal<int> _selectedTrack = new(5);
    private readonly Signal<string> _selectedIcon = new("Click any GPU vector icon (2,199 in Lucide v1.94.0)");
    private readonly Signal<string> _telemetryText = new("Skwasm Ready · 0 B steady allocation · 0 Shader Jank");
    private readonly Signal<string> _viewportBadge = new("DESKTOP · 1240x640");
    private readonly Signal<bool> _isDark = new(false);
    private readonly Signal<bool> _isRtl = new(false);
    private readonly Signal<bool> _isInspector = new(false);
    private readonly Signal<string> _activeAccent = new("#1677FF");

    private readonly List<NodeId> _sidebarNavButtons = new(4);
    private readonly List<NodeId> _sidebarNavLabels = new(4);
    private readonly List<NodeId> _bottomNavButtons = new(4);
    private readonly List<NodeId> _barColumns = new(6);
    private readonly List<NodeId> _trackRows = new(6);
    private readonly List<NodeId> _kpiCards = new(4);
    private readonly List<NodeId> _kpiValues = new(4);
    private readonly List<NodeId> _iconTiles = new(12);
    private readonly List<NodeId> _swatchNodes = new(4);
    private readonly List<NodeId> _tabPages = new(4);

    private NodeId _sidebarNode;
    private NodeId _brandTextWrap;
    private NodeId _sidebarFooterNode;
    private NodeId _topBarNode;
    private NodeId _crumbNode;
    private NodeId _pageTitleNode;
    private NodeId _primaryBtnTextNode;
    private NodeId _scrollNode;
    private NodeId _contentNode;
    private NodeId _kpiOuterNode;
    private NodeId _splitGridNode;
    private NodeId _chartHeadNode;
    private NodeId _lucideHeadNode;
    private NodeId _bottomNavNode;
    private NodeId _themeBtnNode;
    private NodeId _rtlBtnNode;
    private NodeId _inspectorBtnNode;
    private ScrollViewController? _scrollController;
    private NodeArena? _mountedArena;

    private float _viewportWidth = 1240f;
    private float _viewportHeight = 640f;
    private WorkspaceBreakpoint _breakpoint = WorkspaceBreakpoint.Desktop;

    /// <summary>Callback invoked when the user requests Light/Dark theme toggle.</summary>
    public Action? OnToggleTheme { get; set; }

    /// <summary>Callback invoked when the user selects a new primary seed color.</summary>
    public Action<string>? OnSelectAccent { get; set; }

    /// <summary>Callback invoked when the user toggles LTR/RTL locale direction.</summary>
    public Action? OnToggleDirection { get; set; }

    /// <summary>Callback invoked when the user toggles the F12 BoxModel overlay.</summary>
    public Action? OnToggleInspector { get; set; }

    /// <summary>Callback invoked when any interactive state changes so the browser host schedules a repaint.</summary>
    public Action? OnInteraction { get; set; }

    /// <summary>Current active navigation tab index (0=Dashboard, 1=Components, 2=Benchmarks, 3=Settings).</summary>
    public Signal<int> ActiveTab => _activeTab;

    /// <summary>Reactive build/click counter displayed on the KPI card.</summary>
    public Signal<int> BuildRuns => _buildRuns;

    /// <summary>Current computed responsive breakpoint tier.</summary>
    public WorkspaceBreakpoint CurrentBreakpoint => _breakpoint;

    /// <summary>Current active theme state mirrored into button labels.</summary>
    public Signal<bool> IsDark => _isDark;

    /// <summary>Current active F12 BoxModel overlay toggle state.</summary>
    public Signal<bool> IsInspectorOn => _isInspector;

    /// <summary>Live telemetry line updated by the host.</summary>
    public Signal<string> TelemetryText => _telemetryText;

    /// <summary>Scroll controller attached to the main workspace content scrollport.</summary>
    public ScrollViewController? ScrollController => _scrollController;

    /// <summary>Computes the canonical breakpoint tier for <paramref name="logicalWidth"/>.</summary>
    public static WorkspaceBreakpoint ClassifyBreakpoint(float logicalWidth)
    {
        if (logicalWidth < 560f) return WorkspaceBreakpoint.Phone;
        if (logicalWidth < 920f) return WorkspaceBreakpoint.Tablet;
        return WorkspaceBreakpoint.Desktop;
    }

    /// <summary>Increments the reactive build counter and refreshes the KPI signal.</summary>
    public void IncrementBuildRuns()
    {
        _buildRuns.Value++;
        OnInteraction?.Invoke();
    }

    /// <summary>Switches to the requested workspace tab (0..3).</summary>
    public void SelectTab(int index)
    {
        var clamped = Math.Clamp(index, 0, NavTitles.Length - 1);
        _activeTab.Value = clamped;
        if (_mountedArena is { } arena && !_scrollNode.IsNone && arena.IsAlive(_scrollNode))
        {
            LayoutStyleTable.SetScrollOffset(arena, _scrollNode, 0f, 0f);
        }
        OnInteraction?.Invoke();
    }

    /// <summary>Updates theme/direction/accent visual states mirrored by Settings controls.</summary>
    public void SyncHostState(bool isDark, string primaryHex, bool isRtl, bool isInspector)
    {
        _isDark.Value = isDark;
        _activeAccent.Value = primaryHex;
        _isRtl.Value = isRtl;
        _isInspector.Value = isInspector;
    }

    /// <summary>
    /// Updates the responsive breakpoint and adjusts visibility, sidebar density, KPI columns, and stacked cards
    /// to fit Desktop, Tablet, and Phone viewports cleanly with zero horizontal clipping.
    /// </summary>
    public void SetViewport(float logicalWidth, float logicalHeight)
    {
        _viewportWidth = MathF.Max(240f, logicalWidth);
        _viewportHeight = MathF.Max(240f, logicalHeight);
        _breakpoint = ClassifyBreakpoint(_viewportWidth);

        var tierName = _breakpoint switch
        {
            WorkspaceBreakpoint.Phone => "PHONE",
            WorkspaceBreakpoint.Tablet => "TABLET",
            _ => "DESKTOP"
        };
        _viewportBadge.Value = _breakpoint == WorkspaceBreakpoint.Phone
            ? tierName
            : string.Create(CultureInfo.InvariantCulture, $"{tierName} · {_viewportWidth:F0}x{_viewportHeight:F0}");

        if (_mountedArena is { } arena && !RootNode.IsNone && arena.IsAlive(RootNode))
        {
            ApplyBreakpointLayout(arena);
            StyleResolver.ResolveTree(arena, RootNode);
            arena.MarkDirty(RootNode, DirtyFlags.Layout | DirtyFlags.Paint);
        }
    }

    /// <inheritdoc />
    protected override NodeId Build(ref ComponentMountContext ctx, ref DisposableBag disposables)
    {
        var arena = ctx.Arena;
        var scheduler = ReactiveScheduler.Current;
        _mountedArena = arena;

        _sidebarNavButtons.Clear();
        _sidebarNavLabels.Clear();
        _bottomNavButtons.Clear();
        _barColumns.Clear();
        _trackRows.Clear();
        _kpiCards.Clear();
        _kpiValues.Clear();
        _iconTiles.Clear();
        _swatchNodes.Clear();
        _tabPages.Clear();

        var root = CreateScoped(ref ctx, ElementTag.Div, "WorkspaceRoot", ClsRoot);

        // Main horizontal body (Left sidebar + Main content column)
        var bodyRow = CreateScoped(ref ctx, ElementTag.Div, "BodyRow", ClsBodyRow);
        LayoutStyleTable.Edit(arena, bodyRow).MinHeight = LayoutLength.Px(0f);
        LayoutStyleTable.Edit(arena, bodyRow).MinWidth = LayoutLength.Px(0f);
        ctx.AttachChild(root, bodyRow);

        // 1. Adaptive Left Sidebar (Full on Desktop, 64px Icon Rail on Tablet, Hidden on Phone)
        _sidebarNode = CreateScoped(ref ctx, ElementTag.Div, "Sidebar", ClsSidebar);
        LayoutStyleTable.Edit(arena, _sidebarNode).HasFlexShrink = true;
        LayoutStyleTable.Edit(arena, _sidebarNode).FlexShrink = 0f;
        ctx.AttachChild(bodyRow, _sidebarNode);

        var brand = CreateScoped(ref ctx, ElementTag.Div, "SidebarBrand", ClsBrand);
        ctx.AttachChild(_sidebarNode, brand);

        var brandBadge = CreateScoped(ref ctx, ElementTag.Div, "BrandBadge", ClsBrandBadge);
        ctx.AttachChild(brand, brandBadge);
        MountChild(new LucideLayers { Size = 16f, Color = ColorRgba.FromHex("#FFFFFF") }, arena, brandBadge);

        _brandTextWrap = CreateScoped(ref ctx, ElementTag.Div, "BrandTextWrap", 0);
        ctx.AttachChild(brand, _brandTextWrap);
        var brandTitle = CreateScopedText(ref ctx, _brandTextWrap, "WowUI Studio", "BrandTitle", ClsBrandTitle);
        _ = brandTitle;
        var brandSub = CreateScopedText(ref ctx, _brandTextWrap, "Skwasm · v0.1.16", "BrandSub", ClsBrandSub);
        _ = brandSub;

        var navList = CreateScoped(ref ctx, ElementTag.Div, "NavList", ClsNavList);
        ctx.AttachChild(_sidebarNode, navList);

        for (var i = 0; i < NavTitles.Length; i++)
        {
            var tabIdx = i;
            var btn = CreateScoped(ref ctx, ElementTag.Button, $"NavBtn:{NavTitles[i]}", ClsNavBtn);
            ctx.AttachChild(navList, btn);
            MountChild(CreateNavIcon(i, 16f), arena, btn);
            var lbl = CreateScopedText(ref ctx, btn, NavTitles[i], $"NavLbl:{NavTitles[i]}", ClsNavText);
            arena.AddEventListener(btn, EventKind.Click, _ => SelectTab(tabIdx));
            _sidebarNavButtons.Add(btn);
            _sidebarNavLabels.Add(lbl);
        }

        _sidebarFooterNode = CreateScoped(ref ctx, ElementTag.Div, "SidebarFooter", ClsSidebarFooter);
        ctx.AttachChild(_sidebarNode, _sidebarFooterNode);
        _ = CreateScopedText(ref ctx, _sidebarFooterNode, "1 Codebase · 6 Platforms", "FooterHint", ClsBrandSub);
        _ = CreateScopedText(ref ctx, _sidebarFooterNode, "Resize window or toggle presets", "FooterHint2", ClsBrandSub);

        // 2. Main Right Column (Top bar + Scrollable body)
        var mainCol = CreateScoped(ref ctx, ElementTag.Div, "MainCol", ClsMainCol);
        LayoutStyleTable.Edit(arena, mainCol).MinWidth = LayoutLength.Px(0f);
        LayoutStyleTable.Edit(arena, mainCol).MinHeight = LayoutLength.Px(0f);
        ctx.AttachChild(bodyRow, mainCol);

        // Top Bar
        _topBarNode = CreateScoped(ref ctx, ElementTag.Div, "TopBar", ClsTopBar);
        LayoutStyleTable.Edit(arena, _topBarNode).HasFlexShrink = true;
        LayoutStyleTable.Edit(arena, _topBarNode).FlexShrink = 0f;
        ctx.AttachChild(mainCol, _topBarNode);

        var topLeft = CreateScoped(ref ctx, ElementTag.Div, "TopLeft", ClsTopLeft);
        LayoutStyleTable.Edit(arena, topLeft).MinWidth = LayoutLength.Px(0f);
        ctx.AttachChild(_topBarNode, topLeft);

        _crumbNode = CreateScopedText(ref ctx, topLeft, "Workspace /", "Crumb", ClsCrumb);
        _pageTitleNode = CreateScopedText(ref ctx, topLeft, NavTitles[0], "PageTitle", ClsPageTitle);

        var topRight = CreateScoped(ref ctx, ElementTag.Div, "TopRight", ClsTopRight);
        LayoutStyleTable.Edit(arena, topRight).HasFlexShrink = true;
        LayoutStyleTable.Edit(arena, topRight).FlexShrink = 0f;
        ctx.AttachChild(_topBarNode, topRight);

        var bpPill = CreateScopedText(ref ctx, topRight, _viewportBadge.Peek(), "BpPill", ClsBpPill);
        disposables.Add(new ReactiveEffect(() =>
        {
            if (arena.IsAlive(bpPill))
            {
                arena.SetText(bpPill, _viewportBadge.Value);
            }
        }, scheduler));

        var themeIconBtn = CreateScoped(ref ctx, ElementTag.Button, "ThemeIconBtn", ClsIconBtn);
        ctx.AttachChild(topRight, themeIconBtn);
        MountChild(new LucideSun { Size = 15f }, arena, themeIconBtn);
        arena.AddEventListener(themeIconBtn, EventKind.Click, _ => OnToggleTheme?.Invoke());

        var primaryBtn = CreateScoped(ref ctx, ElementTag.Button, "RunBuildBtn", ClsPrimaryBtn);
        ctx.AttachChild(topRight, primaryBtn);
        _primaryBtnTextNode = CreateScopedText(ref ctx, primaryBtn, "+ Run Build", "RunBuildLbl", 0);
        arena.AddEventListener(primaryBtn, EventKind.Click, _ => IncrementBuildRuns());

        // Scrollable Content Area
        _scrollNode = CreateScoped(ref ctx, ElementTag.ScrollView, "WorkspaceScroll", ClsScroll);
        LayoutStyleTable.Edit(arena, _scrollNode).MinHeight = LayoutLength.Px(0f);
        ctx.AttachChild(mainCol, _scrollNode);
        _scrollController = new ScrollViewController(
            arena,
            _scrollNode,
            ScrollPhysicsProfile.DesktopSmooth,
            OverflowMode.Hidden,
            OverflowMode.Scroll,
            attachWheelListener: true);
        disposables.Add(_scrollController);

        _contentNode = CreateScoped(ref ctx, ElementTag.Div, "WorkspaceContent", ClsContent);
        ctx.AttachChild(_scrollNode, _contentNode);

        // Build all 4 tab pages (display: none toggles cleanly with zero rebuild!)
        var pageDashboard = BuildDashboardPage(ref ctx, ref disposables, scheduler);
        var pageComponents = BuildComponentsPage(ref ctx, ref disposables, scheduler);
        var pageBenchmarks = BuildBenchmarksPage(ref ctx, ref disposables, scheduler);
        var pageSettings = BuildSettingsPage(ref ctx, ref disposables, scheduler);

        _tabPages.Add(pageDashboard);
        _tabPages.Add(pageComponents);
        _tabPages.Add(pageBenchmarks);
        _tabPages.Add(pageSettings);

        // 3. Phone Bottom Navigation Bar (Visible ONLY on Phone breakpoint < 560px)
        _bottomNavNode = CreateScoped(ref ctx, ElementTag.Div, "BottomNav", ClsBottomNav);
        LayoutStyleTable.Edit(arena, _bottomNavNode).HasFlexShrink = true;
        LayoutStyleTable.Edit(arena, _bottomNavNode).FlexShrink = 0f;
        ctx.AttachChild(root, _bottomNavNode);

        for (var i = 0; i < MobileNavTitles.Length; i++)
        {
            var tabIdx = i;
            var tab = CreateScoped(ref ctx, ElementTag.Button, $"BottomTab:{MobileNavTitles[i]}", ClsBottomTab);
            ctx.AttachChild(_bottomNavNode, tab);
            MountChild(CreateNavIcon(i, 17f), arena, tab);
            _ = CreateScopedText(ref ctx, tab, MobileNavTitles[i], $"BottomLbl:{MobileNavTitles[i]}", ClsBottomTabText);
            arena.AddEventListener(tab, EventKind.Click, _ => SelectTab(tabIdx));
            _bottomNavButtons.Add(tab);
        }

        // Reactive Tab Synchronization Effect
        disposables.Add(new ReactiveEffect(() =>
        {
            var active = _activeTab.Value;
            if (arena.IsAlive(_pageTitleNode))
            {
                arena.SetText(_pageTitleNode, NavTitles[active]);
            }
            for (var i = 0; i < _tabPages.Count; i++)
            {
                if (arena.IsAlive(_tabPages[i]))
                {
                    LayoutStyleTable.Edit(arena, _tabPages[i]).Display =
                        i == active ? LayoutDisplayMode.Flex : LayoutDisplayMode.None;
                }
            }
            for (var i = 0; i < _sidebarNavButtons.Count; i++)
            {
                if (arena.IsAlive(_sidebarNavButtons[i]))
                {
                    arena.ToggleClass(_sidebarNavButtons[i], ClsNavBtnActive, i == active);
                }
            }
            for (var i = 0; i < _bottomNavButtons.Count; i++)
            {
                if (arena.IsAlive(_bottomNavButtons[i]))
                {
                    arena.ToggleClass(_bottomNavButtons[i], ClsBottomTabActive, i == active);
                }
            }
            if (arena.IsAlive(root))
            {
                StyleResolver.ResolveDirtyTree(arena, root);
                arena.MarkDirty(root, DirtyFlags.Layout | DirtyFlags.Paint);
            }
        }, scheduler));

        ApplyBreakpointLayout(arena);
        return root;
    }

    /// <summary>Registers and resolves the Ant Design token-driven responsive stylesheet.</summary>
    public void ApplyTheme(NodeArena arena, in ResolvedTheme theme, StyleSheetCache cache)
    {
        ArgumentNullException.ThrowIfNull(arena);
        ArgumentNullException.ThrowIfNull(cache);

        var alias = theme.Alias;
        var handle = cache.GetOrCreate(in theme, StyleKey, in alias, 0u, static (in AliasToken token) =>
        {
            var b = new StyleSheetBuilder(StyleKey.ScopeId);
            var mint = ColorRgba.FromHex("#10B981");
            var mintSoft = new ColorRgba(16, 185, 129, 36);
            var white = ColorRgba.FromHex("#FFFFFF");
            var transparent = new ColorRgba(0, 0, 0, 0);

            b.Rule(ClsRoot)
                .FlexColumn()
                .FlexGrow(1f)
                .Background(token.ColorBgLayout)
                .Color(token.ColorText);

            b.Rule(ClsBodyRow)
                .FlexRow()
                .FlexGrow(1f);

            b.Rule(ClsSidebar)
                .FlexColumn()
                .Width(216f)
                .Padding(14f, 12f)
                .Gap(12f)
                .Background(token.ColorBgContainer)
                .BorderRight(1f, token.ColorBorderSecondary);

            b.Rule(ClsSidebarCompact)
                .Width(64f)
                .Padding(12f, 8f)
                .AlignCenter();

            b.Rule(ClsBrand)
                .FlexRow()
                .Gap(10f)
                .AlignCenter()
                .Padding(4f, 4f);

            b.Rule(ClsBrandBadge)
                .FlexRow()
                .Width(32f)
                .Height(32f)
                .JustifyCenter()
                .AlignCenter()
                .BorderRadius(8f)
                .Background(token.ColorPrimary);

            b.Rule(ClsBrandTitle)
                .FontSize(14f)
                .FontWeight(700)
                .Color(token.ColorText)
                .WhiteSpaceNoWrap();

            b.Rule(ClsBrandSub)
                .FontSize(11f)
                .Color(token.ColorTextSecondary)
                .WhiteSpaceNoWrap()
                .TextOverflowEllipsis();

            b.Rule(ClsNavList)
                .FlexColumn()
                .FlexGrow(1f)
                .Gap(4f);

            b.Rule(ClsNavBtn)
                .FlexRow()
                .Height(36f)
                .Padding(0f, 10f)
                .Gap(10f)
                .AlignCenter()
                .BorderRadius(8f)
                .Background(transparent)
                .Color(token.ColorTextSecondary);

            b.Rule(ClsNavBtn, state: ElementStateFlags.Hover)
                .Background(token.ColorFillTertiary)
                .Color(token.ColorText);

            b.Rule(ClsNavBtnCompact)
                .Width(42f)
                .Height(40f)
                .Padding(0f)
                .JustifyCenter();

            b.Rule(ClsNavBtnActive)
                .Background(token.ColorPrimaryBg)
                .Color(token.ColorPrimary)
                .FontWeight(600);

            b.Rule(ClsNavText)
                .FontSize(13f)
                .WhiteSpaceNoWrap();

            b.Rule(ClsSidebarFooter)
                .FlexColumn()
                .Gap(4f)
                .Padding(10f)
                .BorderRadius(10f)
                .Background(token.ColorBgLayout)
                .Border(1f, token.ColorBorderSecondary);

            b.Rule(ClsMainCol)
                .FlexColumn()
                .FlexGrow(1f);

            b.Rule(ClsTopBar)
                .FlexRow()
                .Height(54f)
                .Padding(0f, 20f)
                .JustifyContent(3)
                .AlignCenter()
                .Gap(10f)
                .Background(token.ColorBgContainer)
                .BorderBottom(1f, token.ColorBorderSecondary);

            b.Rule(ClsTopBarPhone)
                .Height(48f)
                .Padding(0f, 12f)
                .Gap(6f);

            b.Rule(ClsTopLeft)
                .FlexRow()
                .FlexGrow(1f)
                .Gap(6f)
                .AlignCenter();

            b.Rule(ClsTopRight)
                .FlexRow()
                .Gap(8f)
                .AlignCenter();

            b.Rule(ClsCrumb)
                .FontSize(13f)
                .Color(token.ColorTextSecondary)
                .WhiteSpaceNoWrap();

            b.Rule(ClsPageTitle)
                .FontSize(15f)
                .FontWeight(700)
                .Color(token.ColorText)
                .WhiteSpaceNoWrap()
                .TextOverflowEllipsis();

            b.Rule(ClsBpPill)
                .Padding(4f, 8f)
                .BorderRadius(999f)
                .Background(token.ColorPrimaryBg)
                .Border(1f, token.ColorPrimaryBorder)
                .Color(token.ColorPrimary)
                .FontSize(11f)
                .FontWeight(600)
                .WhiteSpaceNoWrap();

            b.Rule(ClsIconBtn)
                .FlexRow()
                .Width(32f)
                .Height(32f)
                .JustifyCenter()
                .AlignCenter()
                .BorderRadius(8f)
                .Background(token.ColorBgLayout)
                .Border(1f, token.ColorBorderSecondary)
                .Color(token.ColorText);

            b.Rule(ClsIconBtn, state: ElementStateFlags.Hover)
                .BorderColor(token.ColorPrimary)
                .Color(token.ColorPrimary);

            b.Rule(ClsPrimaryBtn)
                .FlexRow()
                .Height(32f)
                .Padding(0f, 12f)
                .JustifyCenter()
                .AlignCenter()
                .BorderRadius(8f)
                .Background(token.ColorPrimary)
                .Color(white)
                .FontSize(12.5f)
                .FontWeight(600);

            b.Rule(ClsPrimaryBtn, state: ElementStateFlags.Hover)
                .Background(token.ColorPrimaryHover);

            b.Rule(ClsScroll)
                .FlexColumn()
                .FlexGrow(1f);

            b.Rule(ClsContent)
                .FlexColumn()
                .Padding(18f, 20f)
                .Gap(16f);

            b.Rule(ClsContentCompact)
                .Padding(12f, 12f)
                .Gap(12f);

            // Responsive KPI grid: Row of two 2-card halves on Desktop (4 cols); Column of two 2-card halves on Tablet/Phone (2x2)!
            b.Rule(ClsKpiOuter)
                .FlexRow()
                .Gap(12f);

            b.Rule(ClsKpiOuterStacked)
                .FlexColumn()
                .Gap(10f);

            b.Rule(ClsKpiHalf)
                .FlexRow()
                .FlexGrow(1f)
                .Gap(12f);

            b.Rule(ClsKpiCard)
                .FlexColumn()
                .FlexGrow(1f)
                .Padding(14f, 16f)
                .Gap(6f)
                .BorderRadius(12f)
                .Background(token.ColorBgContainer)
                .Border(1f, token.ColorBorderSecondary);

            b.Rule(ClsKpiCardPhone)
                .Padding(11f, 12f)
                .Gap(4f);

            b.Rule(ClsKpiLabel)
                .FontSize(12f)
                .Color(token.ColorTextSecondary)
                .WhiteSpaceNoWrap()
                .TextOverflowEllipsis();

            b.Rule(ClsKpiValue)
                .FontSize(24f)
                .FontWeight(700)
                .Color(token.ColorText)
                .WhiteSpaceNoWrap();

            b.Rule(ClsKpiValuePhone)
                .FontSize(20f);

            b.Rule(ClsKpiDelta)
                .FontSize(11f)
                .Color(mint)
                .WhiteSpaceNoWrap()
                .TextOverflowEllipsis();

            // Lower Split Grid: 2 columns on Desktop/Tablet, 1 column stack on Phone
            b.Rule(ClsSplitGrid)
                .FlexRow()
                .Gap(14f);

            b.Rule(ClsSplitStacked)
                .FlexColumn()
                .Gap(12f);

            b.Rule(ClsCard)
                .FlexColumn()
                .Padding(16f)
                .Gap(12f)
                .BorderRadius(12f)
                .Background(token.ColorBgContainer)
                .Border(1f, token.ColorBorderSecondary);

            b.Rule(ClsCardGrow)
                .FlexGrow(1f);

            b.Rule(ClsCardHead)
                .FlexRow()
                .JustifyContent(3)
                .AlignCenter()
                .Gap(8f);

            b.Rule(ClsCardHeadStacked)
                .FlexColumn()
                .AlignItems(1)
                .Gap(3f);

            b.Rule(ClsLegendRow)
                .FlexRow()
                .Gap(14f)
                .AlignCenter()
                .Padding(10f, 12f)
                .BorderRadius(9f)
                .Background(token.ColorBgLayout)
                .Border(1f, token.ColorBorderSecondary);

            b.Rule(ClsLegendDot)
                .Width(9f)
                .Height(9f)
                .BorderRadius(999f);

            b.Rule(ClsCardTitle)
                .FontSize(14.5f)
                .FontWeight(700)
                .Color(token.ColorText)
                .WhiteSpaceNoWrap()
                .TextOverflowEllipsis();

            b.Rule(ClsCardSub)
                .FontSize(12f)
                .Color(token.ColorTextSecondary)
                .TextOverflowEllipsis();

            // Bar Chart
            b.Rule(ClsChartArea)
                .FlexRow()
                .Height(176f)
                .Padding(12f, 8f)
                .Gap(8f)
                .AlignItems(3)
                .BorderRadius(10f)
                .Background(token.ColorBgLayout)
                .Border(1f, token.ColorBorderSecondary);

            b.Rule(ClsBarCol)
                .FlexColumn()
                .FlexGrow(1f)
                .Gap(6f)
                .AlignCenter()
                .Padding(4f, 2f)
                .BorderRadius(8f);

            b.Rule(ClsBarCol, state: ElementStateFlags.Hover)
                .Background(token.ColorFillQuaternary);

            b.Rule(ClsBarSelected)
                .Background(token.ColorPrimaryBg);

            b.Rule(ClsBarPair)
                .FlexRow()
                .Gap(4f)
                .AlignItems(3);

            b.Rule(ClsBarPrimary)
                .Width(13f)
                .BorderRadius(4f)
                .Background(token.ColorPrimary);

            b.Rule(ClsBarMint)
                .Width(13f)
                .BorderRadius(4f)
                .Background(mint);

            b.Rule(ClsBarLabel)
                .FontSize(11f)
                .Color(token.ColorTextSecondary)
                .WhiteSpaceNoWrap();

            // Platform Track Rows
            b.Rule(ClsTrackList)
                .FlexColumn()
                .Gap(6f);

            b.Rule(ClsTrackRow)
                .FlexRow()
                .Padding(9f, 11f)
                .JustifyContent(3)
                .AlignCenter()
                .Gap(8f)
                .BorderRadius(9f)
                .Background(token.ColorBgLayout)
                .Border(1f, token.ColorBorderSecondary);

            b.Rule(ClsTrackRow, state: ElementStateFlags.Hover)
                .BorderColor(token.ColorPrimaryBorder);

            b.Rule(ClsTrackRowSelected)
                .BorderColor(token.ColorPrimary)
                .Background(token.ColorPrimaryBg);

            b.Rule(ClsTrackMeta)
                .FlexColumn()
                .FlexGrow(1f)
                .Gap(2f);

            b.Rule(ClsTrackName)
                .FontSize(12.5f)
                .FontWeight(600)
                .Color(token.ColorText)
                .WhiteSpaceNoWrap()
                .TextOverflowEllipsis();

            b.Rule(ClsTrackDetail)
                .FontSize(11f)
                .Color(token.ColorTextSecondary)
                .WhiteSpaceNoWrap()
                .TextOverflowEllipsis();

            b.Rule(ClsStatusBadge)
                .Padding(3f, 8f)
                .BorderRadius(999f)
                .Background(mintSoft)
                .Color(mint)
                .FontSize(10.5f)
                .FontWeight(600)
                .WhiteSpaceNoWrap();

            // Responsive Lucide Icons Grid (FlexWrap!)
            b.Rule(ClsIconGrid)
                .FlexRow()
                .Gap(10f);

            b.Rule(ClsIconTile)
                .FlexColumn()
                .Width(104f)
                .Height(74f)
                .Padding(8f)
                .Gap(6f)
                .JustifyCenter()
                .AlignCenter()
                .BorderRadius(10f)
                .Background(token.ColorBgLayout)
                .Border(1f, token.ColorBorderSecondary)
                .Color(token.ColorText);

            b.Rule(ClsIconTile, state: ElementStateFlags.Hover)
                .BorderColor(token.ColorPrimary)
                .Color(token.ColorPrimary);

            b.Rule(ClsIconTilePhone)
                .Width(98f)
                .Height(68f);

            b.Rule(ClsIconLabel)
                .FontSize(11f)
                .Color(token.ColorTextSecondary)
                .WhiteSpaceNoWrap();

            // Benchmarks Progress Bars
            b.Rule(ClsProgTrack)
                .FlexRow()
                .Height(8f)
                .BorderRadius(999f)
                .Background(token.ColorFillSecondary);

            b.Rule(ClsProgFill)
                .Height(8f)
                .BorderRadius(999f)
                .Background(token.ColorPrimary);

            // Settings Swatches & Chips
            b.Rule(ClsSwatchRow)
                .FlexRow()
                .Gap(10f)
                .AlignCenter();

            b.Rule(ClsSwatch)
                .FlexRow()
                .Height(34f)
                .Padding(0f, 12f)
                .JustifyCenter()
                .AlignCenter()
                .BorderRadius(999f)
                .Border(2f, transparent)
                .Color(white)
                .FontSize(12f)
                .FontWeight(600);

            b.Rule(ClsSwatchActive)
                .BorderColor(token.ColorText);

            b.Rule(ClsActionChip)
                .FlexRow()
                .Height(34f)
                .Padding(0f, 14f)
                .JustifyCenter()
                .AlignCenter()
                .BorderRadius(8f)
                .Background(token.ColorBgLayout)
                .Border(1f, token.ColorBorder)
                .Color(token.ColorText)
                .FontSize(12.5f)
                .FontWeight(600);

            b.Rule(ClsActionChip, state: ElementStateFlags.Hover)
                .BorderColor(token.ColorPrimary)
                .Color(token.ColorPrimary);

            b.Rule(ClsActionChipActive)
                .Background(token.ColorPrimaryBg)
                .BorderColor(token.ColorPrimary)
                .Color(token.ColorPrimary);

            // Phone Bottom Navigation Bar
            b.Rule(ClsBottomNav)
                .FlexRow()
                .Height(58f)
                .Padding(6f, 8f)
                .Gap(6f)
                .AlignCenter()
                .Background(token.ColorBgContainer)
                .BorderTop(1f, token.ColorBorderSecondary);

            b.Rule(ClsBottomTab)
                .FlexColumn()
                .FlexGrow(1f)
                .Height(46f)
                .Gap(3f)
                .JustifyCenter()
                .AlignCenter()
                .BorderRadius(10f)
                .Background(transparent)
                .Color(token.ColorTextSecondary);

            b.Rule(ClsBottomTabActive)
                .Background(token.ColorPrimaryBg)
                .Color(token.ColorPrimary);

            b.Rule(ClsBottomTabText)
                .FontSize(10.5f)
                .FontWeight(600)
                .WhiteSpaceNoWrap();

            return b.Build();
        });

        if (cache.TryGetSheet(handle, out var sheet) && sheet is not null)
        {
            StyleResolver.RegisterScopedStyleSheet(arena, sheet);
        }
        if (!RootNode.IsNone && arena.IsAlive(RootNode))
        {
            StyleResolver.ResolveTree(arena, RootNode);
        }
    }

    private NodeId BuildDashboardPage(ref ComponentMountContext ctx, ref DisposableBag disposables, ReactiveScheduler scheduler)
    {
        var arena = ctx.Arena;
        var page = CreateScoped(ref ctx, ElementTag.Div, "PageDashboard", 0);
        StyleResolver.SetInlineStyle(arena, page, new StyleDeclaration { IsFlexRow = false, Gap = 14f });
        ctx.AttachChild(_contentNode, page);

        // Responsive 4-Card KPI Row (4 cols on Desktop; 2x2 grid on Tablet & Phone)
        _kpiOuterNode = CreateScoped(ref ctx, ElementTag.Div, "KpiOuter", ClsKpiOuter);
        ctx.AttachChild(page, _kpiOuterNode);

        var half1 = CreateScoped(ref ctx, ElementTag.Div, "KpiHalf1", ClsKpiHalf);
        var half2 = CreateScoped(ref ctx, ElementTag.Div, "KpiHalf2", ClsKpiHalf);
        ctx.AttachChild(_kpiOuterNode, half1);
        ctx.AttachChild(_kpiOuterNode, half2);

        AddKpiCard(ref ctx, half1, "Active Targets", "6", "6 platforms live");
        var buildsValNode = AddKpiCard(ref ctx, half1, "Build Runs", _buildRuns.Peek().ToString(CultureInfo.InvariantCulture), "+1 Signal slot");
        AddKpiCard(ref ctx, half2, "Steady Alloc", "0 B", "0 GC verified");
        AddKpiCard(ref ctx, half2, "AOT Cold Start", "188 ms", "Win-x64 TTFF");

        disposables.Add(new ReactiveEffect(() =>
        {
            if (arena.IsAlive(buildsValNode))
            {
                arena.SetText(buildsValNode, _buildRuns.Value.ToString(CultureInfo.InvariantCulture));
            }
        }, scheduler));

        // Lower Responsive Split (2-column on Desktop/Tablet; stacked single-column on Phone)
        _splitGridNode = CreateScoped(ref ctx, ElementTag.Div, "SplitGrid", ClsSplitGrid);
        ctx.AttachChild(page, _splitGridNode);

        // Left Card: Interactive Weekly Throughput & Frame Budget Bar Chart
        var chartCard = CreateScoped(ref ctx, ElementTag.Div, "ChartCard", ClsCard);
        arena.ToggleClass(chartCard, ClsCardGrow, true);
        LayoutStyleTable.Edit(arena, chartCard).MinWidth = LayoutLength.Px(0f);
        ctx.AttachChild(_splitGridNode, chartCard);

        _chartHeadNode = CreateScoped(ref ctx, ElementTag.Div, "ChartHead", ClsCardHead);
        ctx.AttachChild(chartCard, _chartHeadNode);
        _ = CreateScopedText(ref ctx, _chartHeadNode, "Weekly Frame Throughput", "ChartTitle", ClsCardTitle);
        var chartDetail = CreateScopedText(ref ctx, _chartHeadNode, ChartBars[_selectedBar.Peek()].Detail, "ChartSub", ClsCardSub);

        var chartArea = CreateScoped(ref ctx, ElementTag.Div, "ChartArea", ClsChartArea);
        ctx.AttachChild(chartCard, chartArea);

        for (var i = 0; i < ChartBars.Length; i++)
        {
            var barIdx = i;
            var spec = ChartBars[i];
            var col = CreateScoped(ref ctx, ElementTag.Div, $"BarCol:{spec.Label}", ClsBarCol);
            ctx.AttachChild(chartArea, col);

            var pair = CreateScoped(ref ctx, ElementTag.Div, $"BarPair:{spec.Label}", ClsBarPair);
            ctx.AttachChild(col, pair);

            var barA = CreateScoped(ref ctx, ElementTag.Div, $"BarA:{spec.Label}", ClsBarPrimary);
            StyleResolver.SetInlineStyle(arena, barA, new StyleDeclaration { Height = spec.PrimaryH });
            ctx.AttachChild(pair, barA);

            var barB = CreateScoped(ref ctx, ElementTag.Div, $"BarB:{spec.Label}", ClsBarMint);
            StyleResolver.SetInlineStyle(arena, barB, new StyleDeclaration { Height = spec.MintH });
            ctx.AttachChild(pair, barB);

            _ = CreateScopedText(ref ctx, col, spec.Label, $"BarLbl:{spec.Label}", ClsBarLabel);
            arena.AddEventListener(col, EventKind.Click, _ =>
            {
                _selectedBar.Value = barIdx;
                OnInteraction?.Invoke();
            });
            _barColumns.Add(col);
        }

        disposables.Add(new ReactiveEffect(() =>
        {
            var sel = _selectedBar.Value;
            if (arena.IsAlive(chartDetail))
            {
                arena.SetText(chartDetail, ChartBars[sel].Detail);
            }
            for (var i = 0; i < _barColumns.Count; i++)
            {
                if (arena.IsAlive(_barColumns[i]))
                {
                    arena.ToggleClass(_barColumns[i], ClsBarSelected, i == sel);
                }
            }
        }, scheduler));

        var legendRow = CreateScoped(ref ctx, ElementTag.Div, "ChartLegend", ClsLegendRow);
        LayoutStyleTable.Edit(arena, legendRow).FlexWrap = FlexWrap.Wrap;
        ctx.AttachChild(chartCard, legendRow);

        var dot1 = CreateScoped(ref ctx, ElementTag.Div, "DotPrimary", ClsLegendDot);
        StyleResolver.SetInlineStyle(arena, dot1, new StyleDeclaration { Background = ColorRgba.FromHex("#1677FF") });
        ctx.AttachChild(legendRow, dot1);
        _ = CreateScopedText(ref ctx, legendRow, "GPU Frame (120fps)", "Legend1", ClsBarLabel);

        var dot2 = CreateScoped(ref ctx, ElementTag.Div, "DotMint", ClsLegendDot);
        StyleResolver.SetInlineStyle(arena, dot2, new StyleDeclaration { Background = ColorRgba.FromHex("#10B981") });
        ctx.AttachChild(legendRow, dot2);
        _ = CreateScopedText(ref ctx, legendRow, "0 B Alloc", "Legend2", ClsBarLabel);

        var liveFooter = CreateScopedText(ref ctx, chartCard, _telemetryText.Peek(), "DashTelemetry", ClsCardSub);
        disposables.Add(new ReactiveEffect(() =>
        {
            if (arena.IsAlive(liveFooter))
            {
                arena.SetText(liveFooter, _telemetryText.Value);
            }
        }, scheduler));

        // Right Card: Active Six-Platform Tracks
        var tracksCard = CreateScoped(ref ctx, ElementTag.Div, "TracksCard", ClsCard);
        arena.ToggleClass(tracksCard, ClsCardGrow, true);
        LayoutStyleTable.Edit(arena, tracksCard).MinWidth = LayoutLength.Px(0f);
        ctx.AttachChild(_splitGridNode, tracksCard);

        var tracksHead = CreateScoped(ref ctx, ElementTag.Div, "TracksHead", ClsCardHead);
        ctx.AttachChild(tracksCard, tracksHead);
        _ = CreateScopedText(ref ctx, tracksHead, "Six-Platform Tracks", "TracksTitle", ClsCardTitle);
        _ = CreateScopedText(ref ctx, tracksHead, "6/6 CI Verified", "TracksSub", ClsCardSub);

        var trackList = CreateScoped(ref ctx, ElementTag.Div, "TrackList", ClsTrackList);
        ctx.AttachChild(tracksCard, trackList);

        for (var i = 0; i < PlatformTracks.Length; i++)
        {
            var trackIdx = i;
            var tr = PlatformTracks[i];
            var row = CreateScoped(ref ctx, ElementTag.Div, $"Track:{tr.Name}", ClsTrackRow);
            ctx.AttachChild(trackList, row);

            var meta = CreateScoped(ref ctx, ElementTag.Div, $"TrackMeta:{tr.Name}", ClsTrackMeta);
            LayoutStyleTable.Edit(arena, meta).MinWidth = LayoutLength.Px(0f);
            ctx.AttachChild(row, meta);
            _ = CreateScopedText(ref ctx, meta, tr.Name, $"TrackName:{tr.Name}", ClsTrackName);
            _ = CreateScopedText(ref ctx, meta, tr.Detail, $"TrackDet:{tr.Name}", ClsTrackDetail);

            var badge = CreateScopedText(ref ctx, row, tr.Status, $"TrackStatus:{tr.Name}", ClsStatusBadge);
            LayoutStyleTable.Edit(arena, badge).HasFlexShrink = true;
            LayoutStyleTable.Edit(arena, badge).FlexShrink = 0f;

            arena.AddEventListener(row, EventKind.Click, _ =>
            {
                _selectedTrack.Value = trackIdx;
                OnInteraction?.Invoke();
            });
            _trackRows.Add(row);
        }

        disposables.Add(new ReactiveEffect(() =>
        {
            var sel = _selectedTrack.Value;
            for (var i = 0; i < _trackRows.Count; i++)
            {
                if (arena.IsAlive(_trackRows[i]))
                {
                    arena.ToggleClass(_trackRows[i], ClsTrackRowSelected, i == sel);
                }
            }
        }, scheduler));

        return page;
    }

    private NodeId BuildComponentsPage(ref ComponentMountContext ctx, ref DisposableBag disposables, ReactiveScheduler scheduler)
    {
        var arena = ctx.Arena;
        var page = CreateScoped(ref ctx, ElementTag.Div, "PageComponents", 0);
        StyleResolver.SetInlineStyle(arena, page, new StyleDeclaration { IsFlexRow = false, Gap = 14f });
        ctx.AttachChild(_contentNode, page);

        var card = CreateScoped(ref ctx, ElementTag.Div, "LucideShowcaseCard", ClsCard);
        ctx.AttachChild(page, card);

        _lucideHeadNode = CreateScoped(ref ctx, ElementTag.Div, "LucideHead", ClsCardHead);
        ctx.AttachChild(card, _lucideHeadNode);
        _ = CreateScopedText(ref ctx, _lucideHeadNode, "Lucide v1.94.0 GPU Vectors", "LucideTitle", ClsCardTitle);
        _ = CreateScopedText(ref ctx, _lucideHeadNode, "FlexWrap Responsive Grid", "LucideSub", ClsCardSub);

        var status = CreateScopedText(ref ctx, card, _selectedIcon.Peek(), "LucideStatus", ClsKpiDelta);
        disposables.Add(new ReactiveEffect(() =>
        {
            if (arena.IsAlive(status))
            {
                arena.SetText(status, _selectedIcon.Value);
            }
        }, scheduler));

        var grid = CreateScoped(ref ctx, ElementTag.Div, "LucideFlexWrapGrid", ClsIconGrid);
        LayoutStyleTable.Edit(arena, grid).FlexWrap = FlexWrap.Wrap;
        ctx.AttachChild(card, grid);

        MountIconTile(ref ctx, grid, "House", new LucideHouse { Size = 22f });
        MountIconTile(ref ctx, grid, "Search", new LucideSearch { Size = 22f });
        MountIconTile(ref ctx, grid, "Rocket", new LucideRocket { Size = 22f });
        MountIconTile(ref ctx, grid, "Sparkles", new LucideSparkles { Size = 22f });
        MountIconTile(ref ctx, grid, "Terminal", new LucideTerminal { Size = 22f });
        MountIconTile(ref ctx, grid, "Shield", new LucideShieldCheck { Size = 22f });
        MountIconTile(ref ctx, grid, "Cpu", new LucideCpu { Size = 22f });
        MountIconTile(ref ctx, grid, "Layers", new LucideLayers { Size = 22f });
        MountIconTile(ref ctx, grid, "Palette", new LucidePalette { Size = 22f });
        MountIconTile(ref ctx, grid, "Brain", new LucideBrainCircuit { Size = 22f });
        MountIconTile(ref ctx, grid, "Heart", new LucideHeart { Size = 22f, Color = ColorRgba.FromHex("#EB2F96"), Fill = ColorRgba.FromHex("#FFADD2") });
        MountIconTile(ref ctx, grid, "Star", new LucideStar { Size = 22f, Color = ColorRgba.FromHex("#FAAD14"), Fill = ColorRgba.FromHex("#FFF1B8") });

        return page;
    }

    private NodeId BuildBenchmarksPage(ref ComponentMountContext ctx, ref DisposableBag disposables, ReactiveScheduler scheduler)
    {
        var arena = ctx.Arena;
        var page = CreateScoped(ref ctx, ElementTag.Div, "PageBenchmarks", 0);
        StyleResolver.SetInlineStyle(arena, page, new StyleDeclaration { IsFlexRow = false, Gap = 14f });
        ctx.AttachChild(_contentNode, page);

        var card = CreateScoped(ref ctx, ElementTag.Div, "BenchCard", ClsCard);
        ctx.AttachChild(page, card);

        var head = CreateScoped(ref ctx, ElementTag.Div, "BenchHead", ClsCardHead);
        ctx.AttachChild(card, head);
        _ = CreateScopedText(ref ctx, head, "Measured .NET 11 Benchmarks", "BenchTitle", ClsCardTitle);
        _ = CreateScopedText(ref ctx, head, "0 B / 0 GC Steady State", "BenchSub", ClsCardSub);

        foreach (var row in BenchmarkRows)
        {
            var wrap = CreateScoped(ref ctx, ElementTag.Div, $"Bench:{row.Name}", 0);
            StyleResolver.SetInlineStyle(arena, wrap, new StyleDeclaration { IsFlexRow = false, Gap = 6f });
            ctx.AttachChild(card, wrap);

            var top = CreateScoped(ref ctx, ElementTag.Div, $"BenchTop:{row.Name}", ClsCardHead);
            ctx.AttachChild(wrap, top);
            _ = CreateScopedText(ref ctx, top, row.Name, $"BenchLbl:{row.Name}", ClsTrackName);
            _ = CreateScopedText(ref ctx, top, row.Value, $"BenchVal:{row.Name}", ClsStatusBadge);

            var track = CreateScoped(ref ctx, ElementTag.Div, $"BenchTrack:{row.Name}", ClsProgTrack);
            ctx.AttachChild(wrap, track);
            var fill = CreateScoped(ref ctx, ElementTag.Div, $"BenchFill:{row.Name}", ClsProgFill);
            LayoutStyleTable.Edit(arena, fill).Width = LayoutLength.Percent(row.Ratio * 100f);
            ctx.AttachChild(track, fill);
        }

        var liveCard = CreateScoped(ref ctx, ElementTag.Div, "LiveStatsCard", ClsCard);
        ctx.AttachChild(page, liveCard);
        _ = CreateScopedText(ref ctx, liveCard, "Live Skwasm Frame Telemetry", "LiveStatsTitle", ClsCardTitle);
        var telNode = CreateScopedText(ref ctx, liveCard, _telemetryText.Peek(), "LiveStatsVal", ClsCardSub);
        disposables.Add(new ReactiveEffect(() =>
        {
            if (arena.IsAlive(telNode))
            {
                arena.SetText(telNode, _telemetryText.Value);
            }
        }, scheduler));

        return page;
    }

    private NodeId BuildSettingsPage(ref ComponentMountContext ctx, ref DisposableBag disposables, ReactiveScheduler scheduler)
    {
        var arena = ctx.Arena;
        var page = CreateScoped(ref ctx, ElementTag.Div, "PageSettings", 0);
        StyleResolver.SetInlineStyle(arena, page, new StyleDeclaration { IsFlexRow = false, Gap = 14f });
        ctx.AttachChild(_contentNode, page);

        var themeCard = CreateScoped(ref ctx, ElementTag.Div, "SettingsThemeCard", ClsCard);
        ctx.AttachChild(page, themeCard);
        _ = CreateScopedText(ref ctx, themeCard, "Design Token Live Controls", "SettingsTitle", ClsCardTitle);
        _ = CreateScopedText(ref ctx, themeCard, "SeedToken -> Algorithm -> AliasToken hot-swapped in 1 frame.", "SettingsSub", ClsCardSub);

        var actionRow = CreateScoped(ref ctx, ElementTag.Div, "SettingsActions", ClsSwatchRow);
        LayoutStyleTable.Edit(arena, actionRow).FlexWrap = FlexWrap.Wrap;
        ctx.AttachChild(themeCard, actionRow);

        _themeBtnNode = CreateScoped(ref ctx, ElementTag.Button, "SettingsThemeBtn", ClsActionChip);
        var themeLbl = CreateScopedText(ref ctx, _themeBtnNode, "Theme: Light (T)", "SettingsThemeLbl", 0);
        ctx.AttachChild(actionRow, _themeBtnNode);
        arena.AddEventListener(_themeBtnNode, EventKind.Click, _ => OnToggleTheme?.Invoke());

        _rtlBtnNode = CreateScoped(ref ctx, ElementTag.Button, "SettingsRtlBtn", ClsActionChip);
        var rtlLbl = CreateScopedText(ref ctx, _rtlBtnNode, "Direction: LTR (L)", "SettingsRtlLbl", 0);
        ctx.AttachChild(actionRow, _rtlBtnNode);
        arena.AddEventListener(_rtlBtnNode, EventKind.Click, _ => OnToggleDirection?.Invoke());

        _inspectorBtnNode = CreateScoped(ref ctx, ElementTag.Button, "SettingsInspBtn", ClsActionChip);
        var inspLbl = CreateScopedText(ref ctx, _inspectorBtnNode, "BoxModel Overlay (F12)", "SettingsInspLbl", 0);
        ctx.AttachChild(actionRow, _inspectorBtnNode);
        arena.AddEventListener(_inspectorBtnNode, EventKind.Click, _ => OnToggleInspector?.Invoke());

        _ = CreateScopedText(ref ctx, themeCard, "SeedToken.ColorPrimary", "SwatchesTitle", ClsTrackName);
        var swatchRow = CreateScoped(ref ctx, ElementTag.Div, "SwatchRow", ClsSwatchRow);
        LayoutStyleTable.Edit(arena, swatchRow).FlexWrap = FlexWrap.Wrap;
        ctx.AttachChild(themeCard, swatchRow);

        for (var i = 0; i < AccentHexes.Length; i++)
        {
            var hex = AccentHexes[i];
            var btn = CreateScoped(ref ctx, ElementTag.Button, $"Swatch:{hex}", ClsSwatch);
            StyleResolver.SetInlineStyle(arena, btn, new StyleDeclaration { Background = ColorRgba.FromHex(hex) });
            _ = CreateScopedText(ref ctx, btn, AccentNames[i], $"SwatchLbl:{hex}", 0);
            ctx.AttachChild(swatchRow, btn);
            arena.AddEventListener(btn, EventKind.Click, _ => OnSelectAccent?.Invoke(hex));
            _swatchNodes.Add(btn);
        }

        disposables.Add(new ReactiveEffect(() =>
        {
            if (arena.IsAlive(themeLbl))
            {
                arena.SetText(themeLbl, _isDark.Value ? "Theme: Dark (T)" : "Theme: Light (T)");
            }
            if (arena.IsAlive(_themeBtnNode))
            {
                arena.ToggleClass(_themeBtnNode, ClsActionChipActive, _isDark.Value);
            }
            if (arena.IsAlive(rtlLbl))
            {
                arena.SetText(rtlLbl, _isRtl.Value ? "Direction: RTL (L)" : "Direction: LTR (L)");
            }
            if (arena.IsAlive(_rtlBtnNode))
            {
                arena.ToggleClass(_rtlBtnNode, ClsActionChipActive, _isRtl.Value);
            }
            if (arena.IsAlive(inspLbl))
            {
                arena.SetText(inspLbl, _isInspector.Value ? "BoxModel: ON (F12)" : "BoxModel: OFF (F12)");
            }
            if (arena.IsAlive(_inspectorBtnNode))
            {
                arena.ToggleClass(_inspectorBtnNode, ClsActionChipActive, _isInspector.Value);
            }
            var accent = _activeAccent.Value;
            for (var i = 0; i < _swatchNodes.Count; i++)
            {
                if (arena.IsAlive(_swatchNodes[i]))
                {
                    arena.ToggleClass(_swatchNodes[i], ClsSwatchActive, string.Equals(AccentHexes[i], accent, StringComparison.OrdinalIgnoreCase));
                }
            }
        }, scheduler));

        return page;
    }

    private void ApplyBreakpointLayout(NodeArena arena)
    {
        var isPhone = _breakpoint == WorkspaceBreakpoint.Phone;
        var isTablet = _breakpoint == WorkspaceBreakpoint.Tablet;
        var isDesktop = _breakpoint == WorkspaceBreakpoint.Desktop;

        // Sidebar: Full on Desktop, 64px Icon Rail on Tablet, Hidden (display: none) on Phone
        LayoutStyleTable.Edit(arena, _sidebarNode).Display = isPhone ? LayoutDisplayMode.None : LayoutDisplayMode.Flex;
        arena.ToggleClass(_sidebarNode, ClsSidebarCompact, isTablet);
        LayoutStyleTable.Edit(arena, _brandTextWrap).Display = isDesktop ? LayoutDisplayMode.Flex : LayoutDisplayMode.None;
        LayoutStyleTable.Edit(arena, _sidebarFooterNode).Display = isDesktop ? LayoutDisplayMode.Flex : LayoutDisplayMode.None;

        for (var i = 0; i < _sidebarNavButtons.Count; i++)
        {
            arena.ToggleClass(_sidebarNavButtons[i], ClsNavBtnCompact, isTablet);
            LayoutStyleTable.Edit(arena, _sidebarNavLabels[i]).Display = isDesktop ? LayoutDisplayMode.Flex : LayoutDisplayMode.None;
        }

        // Bottom Navigation Bar: Visible ONLY on Phone
        LayoutStyleTable.Edit(arena, _bottomNavNode).Display = isPhone ? LayoutDisplayMode.Flex : LayoutDisplayMode.None;

        // Top Bar density
        arena.ToggleClass(_topBarNode, ClsTopBarPhone, isPhone);
        LayoutStyleTable.Edit(arena, _crumbNode).Display = isDesktop ? LayoutDisplayMode.Flex : LayoutDisplayMode.None;
        if (arena.IsAlive(_primaryBtnTextNode))
        {
            arena.SetText(_primaryBtnTextNode, isPhone ? "+1" : (isTablet ? "+ Build" : "+ Run Build"));
        }

        // Content padding & KPI 4-col vs 2x2 grid
        arena.ToggleClass(_contentNode, ClsContentCompact, isPhone);
        arena.ToggleClass(_kpiOuterNode, ClsKpiOuterStacked, !isDesktop);
        for (var i = 0; i < _kpiCards.Count; i++)
        {
            arena.ToggleClass(_kpiCards[i], ClsKpiCardPhone, isPhone);
            arena.ToggleClass(_kpiValues[i], ClsKpiValuePhone, isPhone);
        }

        // Lower Split Cards: Side-by-side on Desktop & Tablet, single-column stack on Phone
        arena.ToggleClass(_splitGridNode, ClsSplitStacked, isPhone);
        arena.ToggleClass(_chartHeadNode, ClsCardHeadStacked, !isDesktop);
        arena.ToggleClass(_lucideHeadNode, ClsCardHeadStacked, isPhone);

        // Lucide icon tiles adapt width cleanly on Phone
        for (var i = 0; i < _iconTiles.Count; i++)
        {
            arena.ToggleClass(_iconTiles[i], ClsIconTilePhone, isPhone);
        }
    }

    private NodeId AddKpiCard(ref ComponentMountContext ctx, NodeId parent, string label, string value, string delta)
    {
        var arena = ctx.Arena;
        var card = CreateScoped(ref ctx, ElementTag.Div, $"Kpi:{label}", ClsKpiCard);
        LayoutStyleTable.Edit(arena, card).MinWidth = LayoutLength.Px(0f);
        ctx.AttachChild(parent, card);

        _ = CreateScopedText(ref ctx, card, label, $"KpiLbl:{label}", ClsKpiLabel);
        var valNode = CreateScopedText(ref ctx, card, value, $"KpiVal:{label}", ClsKpiValue);
        _ = CreateScopedText(ref ctx, card, delta, $"KpiDelta:{label}", ClsKpiDelta);

        _kpiCards.Add(card);
        _kpiValues.Add(valNode);
        return valNode;
    }

    private void MountIconTile(ref ComponentMountContext ctx, NodeId grid, string label, LucideIconBase icon)
    {
        var arena = ctx.Arena;
        var tile = CreateScoped(ref ctx, ElementTag.Div, $"IconTile:{label}", ClsIconTile);
        ctx.AttachChild(grid, tile);

        void HandleClick()
        {
            _selectedIcon.Value = $"Selected GPU Vector: Lucide{label} (Zero XML · AOT Tree-Shaken)";
            OnInteraction?.Invoke();
        }

        icon.OnClick = HandleClick;
        MountChild(icon, arena, tile);
        arena.AddEventListener(tile, EventKind.Click, e =>
        {
            if (e.Target != icon.RootNode) HandleClick();
        });
        _ = CreateScopedText(ref ctx, tile, label, $"IconLbl:{label}", ClsIconLabel);
        _iconTiles.Add(tile);
    }

    private static LucideIconBase CreateNavIcon(int idx, float size) => idx switch
    {
        0 => new LucideHouse { Size = size },
        1 => new LucideSparkles { Size = size },
        2 => new LucideCpu { Size = size },
        _ => new LucideSettings { Size = size }
    };

    private static NodeId CreateScoped(ref ComponentMountContext ctx, ElementTag tag, string debugName, ushort cls)
    {
        var node = ctx.CreateElement(tag, debugName);
        StyleResolver.SetNodeScope(ctx.Arena, node, StyleKey.ScopeId);
        if (cls != 0)
        {
            ctx.Arena.ToggleClass(node, cls, true);
        }
        return node;
    }

    private static NodeId CreateScopedText(ref ComponentMountContext ctx, NodeId parent, string text, string debugName, ushort cls)
    {
        var node = ctx.CreateText(parent, text, debugName);
        StyleResolver.SetNodeScope(ctx.Arena, node, StyleKey.ScopeId);
        if (cls != 0)
        {
            ctx.Arena.ToggleClass(node, cls, true);
        }
        return node;
    }
}
