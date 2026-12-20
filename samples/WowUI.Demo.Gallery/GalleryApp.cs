using System.Globalization;
using WowUI.AntDesign;
using WowUI.AntDesign.Charts;
using WowUI.AntDesign.Web3;
using WowUI.AntDesign.X;
using WowUI.Controls;
using WowUI.Core;
using WowUI.Layout;
using WowUI.Platform.Abstractions;
using WowUI.Reactive;
using WowUI.Rendering.Abstractions;
using WowUI.Style;

namespace WowUI.Demo.Gallery;

/// <summary>Theme preset mode selectable in the live Gallery Theme Editor bar.</summary>
public enum GalleryThemeMode : byte
{
    /// <summary>Ant Design v5 Default Light theme.</summary>
    Light = 0,
    /// <summary>Ant Design v5 Dark theme.</summary>
    Dark = 1,
    /// <summary>Ant Design v5 Dark + Compact density theme.</summary>
    DarkCompact = 2
}

/// <summary>Category page selectable in the Gallery navigation sidebar or via CLI <c>--page</c>.</summary>
public enum GalleryPage : byte
{
    Overview = 0,
    General = 1,
    Layout = 2,
    Navigation = 3,
    DataEntry = 4,
    DataDisplay = 5,
    Feedback = 6,
    Charts = 7,
    Web3 = 8,
    AntDesignX = 9
}

/// <summary>Strongly-typed row model for the Gallery's 10,000-row virtualized <see cref="AntTable{TRow, TKey}"/>.</summary>
public sealed record GalleryTableRow(int Id, string Component, string Category, string Status);

/// <summary>
/// Full Ant Design v5/v6 Component Gallery showcasing all 70 Ant Design components (all 102 <c>.wowui</c> types)
/// organized across Overview, General &amp; Other, Layout, Navigation, Data Entry, Data Display, and Feedback pages,
/// hosted inside <see cref="AntConfigProvider"/>, <see cref="AntApp"/>, and <see cref="AntLayout"/> with live
/// Light / Dark / Dark+Compact theme switching, primary color presets, motion toggle, and smooth vertical scrolling.
/// </summary>
public sealed partial class GalleryApp : IDisposable
{
    public static readonly ComponentStyleKey GalleryStyleKey = ComponentStyleKey.Register("AntdGalleryShell");
    private static readonly ushort ClassShell = CssAtomRegistry.Intern("gallery-shell");
    private static readonly ushort ClassEditorBar = CssAtomRegistry.Intern("gallery-editor-bar");
    private static readonly ushort ClassEditorGroup = CssAtomRegistry.Intern("gallery-editor-group");
    private static readonly ushort ClassEditorLabel = CssAtomRegistry.Intern("gallery-editor-label");
    private static readonly ushort ClassBadgeRow = CssAtomRegistry.Intern("gallery-badge-row");
    private static readonly ushort ClassBadgeBox = CssAtomRegistry.Intern("gallery-badge-box");
    private static readonly ushort ClassSwatch = CssAtomRegistry.Intern("gallery-swatch");
    private static readonly ushort ClassSpinPreviewBox = CssAtomRegistry.Intern("gallery-spin-box");
    private static readonly ushort ClassFooterNote = CssAtomRegistry.Intern("gallery-footer-note");
    private static readonly ushort ClassContentScroll = CssAtomRegistry.Intern("gallery-content-scroll");
    private static readonly ushort ClassPageContainer = CssAtomRegistry.Intern("gallery-page-container");
    private static readonly ushort ClassPageHeader = CssAtomRegistry.Intern("gallery-page-header");
    private static readonly ushort ClassSiderHeader = CssAtomRegistry.Intern("gallery-sider-header");
    private static readonly ushort ClassDemoBox = CssAtomRegistry.Intern("gallery-demo-box");
    private static readonly ushort ClassDemoBoxAlt = CssAtomRegistry.Intern("gallery-demo-box-alt");
    private static readonly ushort ClassIconTile = CssAtomRegistry.Intern("gallery-icon-tile");
    private static readonly ushort ClassIconLabel = CssAtomRegistry.Intern("gallery-icon-label");
    private static readonly ushort ClassFloatDock = CssAtomRegistry.Intern("gallery-float-dock");
    private static readonly ushort ClassWatermarkBody = CssAtomRegistry.Intern("gallery-watermark-body");
    private static readonly ushort ClassMiniLayoutBox = CssAtomRegistry.Intern("gallery-mini-layout");
    private static readonly ushort ClassTopTabBar = CssAtomRegistry.Intern("gallery-top-tab-bar");
    private static readonly ushort ClassSubTabBar = CssAtomRegistry.Intern("gallery-sub-tab-bar");

    private readonly NodeArena _arena;
    private readonly ReactiveScheduler _scheduler;
    private readonly RenderFramePipeline? _pipeline;
    private readonly FocusManager _focus;
    private readonly PortalOverlayManager _overlays;
    private readonly AnimationController _animations;
    private readonly ConfigProvider _config;
    private readonly TimeProvider _clock;
    private readonly IClipboard _clipboard;
    private readonly IImeBridge? _imeBridge;
    private readonly IWindowChromeController? _windowController;
    private readonly WindowChromeStyle _initialChromeStyle;
    private readonly List<WowComponent> _shellComponents = new(24);
    private readonly List<WowComponent> _pageComponents = new(128);
    private readonly List<IDisposable> _pageDisposables = new(8);

    private NodeId _shellNode = NodeId.None;
    private NodeId _subTabBarHostNode = NodeId.None;
    private NodeId _contentScrollNode = NodeId.None;
    private NodeId _pageHostNode = NodeId.None;
    private NodeId _themeStatusNode = NodeId.None;
    private NodeId _tokenSummaryNode = NodeId.None;
    private NodeId _tableMetaNode = NodeId.None;
    private ScrollViewController? _contentScroll;

    private GalleryThemeMode _themeMode = GalleryThemeMode.Light;
    private ColorRgba _primaryColor = ColorRgba.FromHex("#1677FF");
    private bool _motionEnabled = true;
    private GalleryPage _activePage;
    private GalleryPage _lastCorePage = GalleryPage.Overview;
    private float _viewportWidth = 1360f;
    private float _viewportHeight = 840f;

    // Shell components
    private AntConfigProvider? _configProviderComp;
    private AntApp? _antApp;
    private AntWindowTitleBar? _titleBar;
    private AntButton? _btnChromeWin;
    private AntButton? _btnChromeMac;
    private AntButton? _btnChromeLinux;
    private AntLayoutSider? _sider;
    private AntMenu? _navMenu;
    private AntTabs? _ecosystemTabs;
    private AntTabs? _coreCategoryTabs;
    private AntButton? _btnLight;
    private AntButton? _btnDark;
    private AntButton? _btnCompact;
    private AntSwitch? _motionSwitch;
    private AntTag? _activeThemeTag;
    private AntTag? _primaryHexTag;
    private AntModal? _modal;
    private AntDrawer? _drawer;
    private AntTour? _tour;
    private AntBackTop? _backTop;
    private AntFloatButtonGroup? _floatGroup;
    private AntMessage? _messageApi;
    private AntNotification? _notificationApi;

    // Active page interactive handles (exposed for tests and viewport/layout sync)
    private AntTable<GalleryTableRow, int>? _virtualTable;
    private AntTooltip? _tooltip;
    private AntPopover? _popover;
    private AntPopconfirm? _popconfirm;
    private AntSpin? _spinDefault;
    private AntSelect<string>? _backendSelect;
    private AntForm? _demoForm;
    private AntFormController? _formController;
    private AntAffix? _affix;
    private AntAnchor? _anchor;
    private AntCarousel? _carousel;
    private AntStatisticCountdown? _countdown;
    private AntSplitter? _splitter;
    private AntTransfer? _transfer;
    private AntTree? _tree;
    private AntCalendar? _calendar;
    private AntDropdown? _dropdown;
    private AntDropdownButton? _dropdownButton;
    private AntDatePicker? _datePicker;
    private AntDatePicker? _dateTimePicker;
    private AntRangePicker? _rangePicker;
    private AntTimePicker? _timePicker;
    private AntTimeRangePicker? _timeRangePicker;
    private AntColorPicker? _colorPicker;
    private AntCascader? _cascader;
    private AntTreeSelect? _treeSelect;
    private AntAutoComplete? _autoComplete;
    private AntMentions? _mentions;
    private AntCollapse? _collapse;
    private AntTabs? _dataTabs;
    private AntUpload? _upload;
    private AntUploadDragger? _uploadDragger;
    private AntImage? _previewImage;
    private AntImagePreviewGroup? _previewImageGroup;
    private AntSlider? _slider;
    private AntRate? _rate;
    private AntSegmented? _segmented;
    private AntPagination? _pagination;
    private AntSteps? _steps;
    private AntInput? _projectInput;
    private AntTextArea? _textArea;
    private AntInputPassword? _passwordInput;
    private AntInputSearch? _searchInput;
    private AntInputOtp? _otpInput;
    private AntInputNumber? _inputNumber;
    private AntWatermark? _watermark;
    private AntButton? _watermarkInnerButton;
    private AntResult? _result;
    private AntSkeleton? _skeleton;
    private AntQRCode? _qrCode;

    // Charts page handles
    private AntTabs? _chartsTabs;
    private LineChart? _chartLine;
    private ColumnChart? _chartColumn;
    private BarChart? _chartBar;
    private AreaChart? _chartArea;
    private LiquidChart? _chartLiquid;
    private TinyChart? _chartTinyUnified;
    private FlowDirectionGraph? _chartFlowDirection;
    private DotMapChart? _chartDotMap;

    // Web3 page handles
    private Web3ConfigProvider? _web3EvmProvider;
    private Web3ConfigProvider? _web3SolanaProvider;
    private Web3Connector? _web3EvmConnector;
    private Web3Connector? _web3SolanaConnector;
    private Web3ConnectModal? _web3StandaloneModal;
    private Web3Address? _web3AddressDemo;
    private Web3BrowserLink? _web3LinkDemo;
    private Web3CryptoPrice? _web3PriceDemo;
    private Web3TokenSelect? _web3TokenSelectDemo;
    private Web3CryptoInput? _web3CryptoInputDemo;
    private Web3Swap? _web3SwapDemo;
    private Web3PayPanel? _web3PayPanelDemo;
    private Web3NftImage? _web3NftImageDemo;
    private Web3NftCard? _web3NftCardDemo;

    // Ant Design X page handles
    private XProvider? _xProviderDemo;
    private XChatController? _xChatController;
    private XConversations? _xConversationsDemo;
    private XBubbleList? _xBubbleListDemo;
    private XSender? _xSenderDemo;
    private XSuggestion? _xSuggestionDemo;
    private XAttachments? _xAttachmentsDemo;
    private XThink? _xThinkDemo;
    private XThoughtChain? _xThoughtChainDemo;
    private XSources? _xSourcesDemo;
    private XActions? _xActionsDemo;
    private XNotification? _xNotificationDemo;
    private XCodeHighlighter? _xCodeHighlighterDemo;
    private XMermaid? _xMermaidDemo;
    private XBubble? _xTypingBubbleDemo;

    private bool _disposed;

    public GalleryApp(
        NodeArena arena,
        NodeId hostRoot,
        ReactiveScheduler scheduler,
        FocusManager focus,
        PortalOverlayManager overlays,
        AnimationController animations,
        RenderFramePipeline? pipeline = null,
        TimeProvider? clock = null,
        IClipboard? clipboard = null,
        IImeBridge? imeBridge = null,
        GalleryPage initialPage = GalleryPage.Overview,
        IWindowChromeController? windowController = null,
        WindowChromeStyle initialChromeStyle = WindowChromeStyle.Auto)
    {
        ArgumentNullException.ThrowIfNull(arena);
        ArgumentNullException.ThrowIfNull(scheduler);
        ArgumentNullException.ThrowIfNull(focus);
        ArgumentNullException.ThrowIfNull(overlays);
        ArgumentNullException.ThrowIfNull(animations);

        _arena = arena;
        _scheduler = scheduler;
        _focus = focus;
        _overlays = overlays;
        _animations = animations;
        _pipeline = pipeline;
        _clock = clock ?? TimeProvider.System;
        _clipboard = clipboard ?? new InMemoryClipboard();
        _imeBridge = imeBridge;
        _windowController = windowController;
        _initialChromeStyle = initialChromeStyle;
        _activePage = initialPage;
        if (IsCorePage(initialPage))
        {
            _lastCorePage = initialPage;
        }

        using (_scheduler.EnterScope())
        {
            _config = new ConfigProvider(BuildThemeConfig());
            MountShell(hostRoot);
            SyncCoreSubTabBar();
            MountActivePage();
            _scheduler.FlushFrame();
        }

        ApplyCurrentTheme();
    }

    public NodeId ShellNode => _shellNode;
    public ConfigProvider Config => _config;
    public GalleryThemeMode ThemeMode => _themeMode;
    public ColorRgba PrimaryColor => _primaryColor;
    public bool MotionEnabled => _motionEnabled;
    public GalleryPage ActivePage => _activePage;
    public ScrollViewController? ContentScrollView => _contentScroll;
    public AntAppContext? AppContext => _antApp?.Context;
    public AntWindowTitleBar? TitleBar => _titleBar;
    public AntLayoutSider? Sider => _sider;
    public AntMenu? NavMenu => _navMenu;
    public AntTabs? EcosystemTabs => _ecosystemTabs;
    public AntTabs? CoreCategoryTabs => _coreCategoryTabs;
    public AntButton? LightThemeButton => _btnLight;
    public AntButton? DarkThemeButton => _btnDark;
    public AntButton? CompactThemeButton => _btnCompact;
    public AntSwitch? MotionSwitch => _motionSwitch;
    public AntFloatButtonGroup? FloatGroup => _floatGroup;
    public AntTable<GalleryTableRow, int>? VirtualTable => _virtualTable;
    public AntModal? Modal => _modal;
    public AntDrawer? Drawer => _drawer;
    public AntTour? Tour => _tour;
    public AntMessageHost? MessageHost => _antApp?.MessageHost;
    public AntNotificationHost? NotificationHost => _antApp?.NotificationHost;
    public AntTooltip? Tooltip => _tooltip;
    public AntPopover? Popover => _popover;
    public AntPopconfirm? Popconfirm => _popconfirm;
    public AntSpin? DefaultSpin => _spinDefault;
    public AntForm? DemoForm => _demoForm;
    public AntSelect<string>? BackendSelect => _backendSelect;
    public AntAffix? Affix => _affix;
    public AntAnchor? Anchor => _anchor;
    public AntBackTop? BackTop => _backTop;
    public AntCarousel? Carousel => _carousel;
    public AntStatisticCountdown? Countdown => _countdown;
    public AntSplitter? Splitter => _splitter;
    public AntTransfer? Transfer => _transfer;
    public AntTree? Tree => _tree;
    public AntCalendar? Calendar => _calendar;
    public AntDropdown? Dropdown => _dropdown;
    public AntDropdownButton? DropdownButton => _dropdownButton;
    public AntDatePicker? DatePicker => _datePicker;
    public AntDatePicker? DateTimePicker => _dateTimePicker;
    public AntRangePicker? RangePicker => _rangePicker;
    public AntTimePicker? TimePicker => _timePicker;
    public AntTimeRangePicker? TimeRangePicker => _timeRangePicker;
    public AntColorPicker? ColorPicker => _colorPicker;
    public AntCascader? Cascader => _cascader;
    public AntTreeSelect? TreeSelect => _treeSelect;
    public AntAutoComplete? AutoComplete => _autoComplete;
    public AntMentions? Mentions => _mentions;
    public AntCollapse? Collapse => _collapse;
    public AntTabs? DataTabs => _dataTabs;
    public AntUpload? Upload => _upload;
    public AntUploadDragger? UploadDragger => _uploadDragger;
    public AntImage? PreviewImage => _previewImage;
    public AntImagePreviewGroup? PreviewImageGroup => _previewImageGroup;
    public AntSlider? Slider => _slider;
    public AntRate? Rate => _rate;
    public AntSegmented? Segmented => _segmented;
    public AntPagination? Pagination => _pagination;
    public AntSteps? Steps => _steps;
    public AntInput? ProjectInput => _projectInput;
    public AntTextArea? TextArea => _textArea;
    public AntInputPassword? PasswordInput => _passwordInput;
    public AntInputSearch? SearchInput => _searchInput;
    public AntInputOtp? OtpInput => _otpInput;
    public AntInputNumber? InputNumber => _inputNumber;
    public AntWatermark? Watermark => _watermark;
    public AntButton? WatermarkInnerButton => _watermarkInnerButton;
    public AntResult? Result => _result;
    public AntSkeleton? Skeleton => _skeleton;
    public AntQRCode? QRCode => _qrCode;

    // Charts handles
    public AntTabs? ChartsTabs => _chartsTabs;
    public LineChart? ChartLine => _chartLine;
    public ColumnChart? ChartColumn => _chartColumn;
    public BarChart? ChartBar => _chartBar;
    public AreaChart? ChartArea => _chartArea;
    public LiquidChart? ChartLiquid => _chartLiquid;
    public TinyChart? ChartTinyUnified => _chartTinyUnified;
    public FlowDirectionGraph? FlowDirectionChart => _chartFlowDirection;
    public DotMapChart? ChartDotMap => _chartDotMap;

    // Web3 handles
    public Web3ConfigProvider? Web3EvmProvider => _web3EvmProvider;
    public Web3ConfigProvider? Web3SolanaProvider => _web3SolanaProvider;
    public Web3Connector? Web3EvmConnector => _web3EvmConnector;
    public Web3Connector? Web3SolanaConnector => _web3SolanaConnector;
    public Web3ConnectModal? Web3StandaloneModal => _web3StandaloneModal;
    public Web3Address? Web3AddressDemo => _web3AddressDemo;
    public Web3BrowserLink? Web3LinkDemo => _web3LinkDemo;
    public Web3CryptoPrice? Web3PriceDemo => _web3PriceDemo;
    public Web3TokenSelect? Web3TokenSelectDemo => _web3TokenSelectDemo;
    public Web3CryptoInput? Web3CryptoInputDemo => _web3CryptoInputDemo;
    public Web3Swap? Web3SwapDemo => _web3SwapDemo;
    public Web3PayPanel? Web3PayPanelDemo => _web3PayPanelDemo;
    public Web3NftImage? Web3NftImageDemo => _web3NftImageDemo;
    public Web3NftCard? Web3NftCardDemo => _web3NftCardDemo;

    // Ant Design X handles
    public XProvider? XProviderDemo => _xProviderDemo;
    public XChatController? XChat => _xChatController;
    public XConversations? XConversationsDemo => _xConversationsDemo;
    public XBubbleList? XBubbleListDemo => _xBubbleListDemo;
    public XSender? XSenderDemo => _xSenderDemo;
    public XSuggestion? XSuggestionDemo => _xSuggestionDemo;
    public XAttachments? XAttachmentsDemo => _xAttachmentsDemo;
    public XThink? XThinkDemo => _xThinkDemo;
    public XThoughtChain? XThoughtChainDemo => _xThoughtChainDemo;
    public XSources? XSourcesDemo => _xSourcesDemo;
    public XActions? XActionsDemo => _xActionsDemo;
    public XNotification? XNotificationDemo => _xNotificationDemo;
    public XCodeHighlighter? XCodeHighlighterDemo => _xCodeHighlighterDemo;
    public XMermaid? XMermaidDemo => _xMermaidDemo;
    public XBubble? XTypingBubbleDemo => _xTypingBubbleDemo;

    /// <summary>Callback invoked after theme changes so the desktop host can request a GPU frame.</summary>
    public Action? ThemeChanged { get; set; }

    /// <summary>Callback invoked after switching category pages.</summary>
    public Action<GalleryPage>? PageChanged { get; set; }

    /// <summary>Parses a CLI <c>--page</c> token into a <see cref="GalleryPage"/>.</summary>
    public static GalleryPage ParsePage(string? pageArg)
    {
        if (string.IsNullOrWhiteSpace(pageArg)) return GalleryPage.Overview;
        return pageArg.Trim().ToLowerInvariant() switch
        {
            "general" or "other" => GalleryPage.General,
            "layout" => GalleryPage.Layout,
            "navigation" or "nav" => GalleryPage.Navigation,
            "data-entry" or "dataentry" or "entry" or "form" => GalleryPage.DataEntry,
            "data-display" or "datadisplay" or "display" => GalleryPage.DataDisplay,
            "feedback" => GalleryPage.Feedback,
            "charts" or "chart" => GalleryPage.Charts,
            "web3" => GalleryPage.Web3,
            "x" or "ai" or "antdesignx" or "ant-design-x" or "antd-x" => GalleryPage.AntDesignX,
            _ => GalleryPage.Overview
        };
    }

    /// <summary>Navigates to another AntD category page, cleanly tearing down the previous page's components.</summary>
    public void NavigateTo(GalleryPage page)
    {
        if (_disposed || (_activePage == page && _pageComponents.Count > 0))
        {
            return;
        }

        _overlays.CloseAll(OverlayDismissReason.Programmatic);
        _activePage = page;
        if (IsCorePage(page))
        {
            _lastCorePage = page;
        }

        using (_scheduler.EnterScope())
        {
            UnmountCurrentPage();
            SyncCoreSubTabBar();
            MountActivePage();
            if (_navMenu is not null)
            {
                _navMenu.SelectedKeys = [PageKey(page)];
            }
            if (_ecosystemTabs is not null)
            {
                _ecosystemTabs.ActiveKey = EcosystemKey(page);
            }
            if (_coreCategoryTabs is not null && IsCorePage(page))
            {
                _coreCategoryTabs.ActiveKey = PageKey(page);
            }
            _scheduler.FlushFrame();
        }

        _contentScroll?.ScrollTo(0f, 0f, animated: false);
        _backTop?.NotifyScrollOffset(0f);
        ApplyCurrentTheme();
        UpdateViewport(_viewportWidth, _viewportHeight);
        PageChanged?.Invoke(page);
        ThemeChanged?.Invoke();
    }

    /// <summary>Switches theme mode (Light / Dark / Dark+Compact), optional brand primary color, and motion flag.</summary>
    public void SetTheme(GalleryThemeMode mode, ColorRgba? primaryColor = null, bool? motion = null)
    {
        _themeMode = mode;
        if (primaryColor.HasValue)
        {
            _primaryColor = primaryColor.Value;
        }
        if (motion.HasValue)
        {
            _motionEnabled = motion.Value;
        }

        using (_scheduler.EnterScope())
        {
            _config.UpdateTheme(BuildThemeConfig());
            SyncEditorState();
            _scheduler.FlushFrame();
        }

        ApplyCurrentTheme();
        ThemeChanged?.Invoke();
    }

    /// <summary>Applies the active resolved theme across all 70+ AntD component stylesheets and the gallery shell.</summary>
    public void ApplyCurrentTheme()
    {
        var theme = _config.Theme.Value;
        _animations.ApplyThemeMotion(in theme);

        if (_pipeline is not null)
        {
            _pipeline.ClearColorRgba = theme.Alias.ColorBgLayout.Packed;
        }

        var shellHandle = _config.StyleCache.GetOrCreate(in theme, GalleryStyleKey, theme.Alias, 0u, GenerateShellStyles);
        if (_config.StyleCache.TryGetSheet(shellHandle, out var shellSheet) && shellSheet is not null)
        {
            StyleResolver.RegisterScopedStyleSheet(_arena, shellSheet);
        }

        // Register all 70+ Ant Design, Charts, Web3, and X component stylesheets in one unified pass.
        AntdFullThemeRegistry.RegisterAllSheets(_arena, in theme, _config.StyleCache, _config);
        _ = Web3ThemeRegistry.ApplyWeb3Theme(_arena, NodeId.None, in theme, _config.StyleCache);
        _ = XThemeRegistry.ApplyTheme(_arena, NodeId.None, in theme, _config.StyleCache);

        var chartToken = ChartThemeToken.FromAlias(theme.Alias);
        var chartContainerHandle = _config.StyleCache.GetOrCreate(in theme, ChartContainer.StyleKey, in chartToken, 0u, ChartContainer.GenerateStyles);
        if (_config.StyleCache.TryGetSheet(chartContainerHandle, out var chartContainerSheet) && chartContainerSheet is not null)
        {
            StyleResolver.RegisterScopedStyleSheet(_arena, chartContainerSheet);
        }

        // Cascade component-level theme updates (e.g., vector arc paths, QR matrices, GPU charts, internal hosts).
        using (_scheduler.EnterScope())
        {
            ApplyComponentListThemes(_shellComponents, in theme);
            if (_coreCategoryTabs is not null && !_coreCategoryTabs.RootNode.IsNone && _arena.IsAlive(_coreCategoryTabs.RootNode))
            {
                _coreCategoryTabs.ApplyTheme(_arena, _config);
            }
            ApplyComponentListThemes(_pageComponents, in theme);
            _scheduler.FlushFrame();
        }

        UpdateTokenSummaryText(in theme);
        StyleResolver.ResolveTree(_arena, _shellNode);
        if (_arena.IsAlive(_overlays.OverlayLayerRoot))
        {
            StyleResolver.ResolveTree(_arena, _overlays.OverlayLayerRoot);
        }
        _arena.MarkDirty(_shellNode, DirtyFlags.Layout | DirtyFlags.Paint);
    }

    /// <summary>Updates viewport bounds on the shell layout and all anchored popups/overlays after window resize.</summary>
    public void UpdateViewport(float width, float height)
    {
        if (width <= 0f || height <= 0f) return;
        _viewportWidth = width;
        _viewportHeight = height;

        if (!_shellNode.IsNone && _arena.IsAlive(_shellNode))
        {
            ref var shellLayout = ref _arena.GetLayoutSpec(_shellNode);
            shellLayout.Width = width;
            shellLayout.Height = height;
            shellLayout.HasExplicitWidth = true;
            shellLayout.HasExplicitHeight = true;
            _arena.MarkDirty(_shellNode, DirtyFlags.Layout);
        }

        var rect = new LayoutRect(0f, 0f, width, height);
        if (MessageHost is not null) MessageHost.ViewportWidth = width;
        if (NotificationHost is not null) NotificationHost.ViewportRect = rect;
        if (_drawer is not null) _drawer.ViewportRect = rect;
        if (_tour is not null) _tour.ViewportRect = rect;
        if (_tooltip is not null) _tooltip.ViewportRect = rect;
        if (_popover is not null) _popover.ViewportRect = rect;
        if (_popconfirm is not null) _popconfirm.ViewportRect = rect;
        if (_backendSelect is not null) _backendSelect.ViewportRect = rect;
        if (_dropdown is not null) _dropdown.ViewportRect = rect;
        if (_dropdownButton is not null) _dropdownButton.ViewportRect = rect;
        if (_datePicker is not null) _datePicker.ViewportRect = rect;
        if (_dateTimePicker is not null) _dateTimePicker.ViewportRect = rect;
        if (_rangePicker is not null) _rangePicker.ViewportRect = rect;
        if (_timePicker is not null) _timePicker.ViewportRect = rect;
        if (_timeRangePicker is not null) _timeRangePicker.ViewportRect = rect;
        if (_colorPicker is not null) _colorPicker.ViewportRect = rect;
        if (_cascader is not null) _cascader.ViewportRect = rect;
        if (_treeSelect is not null) _treeSelect.ViewportRect = rect;
        if (_autoComplete is not null) _autoComplete.ViewportRect = rect;
        if (_mentions is not null) _mentions.ViewportRect = rect;
        _overlays.RepositionAll(rect);
    }

    /// <summary>Advances smooth scroll inertia, carousel autoplay, countdown, and overlay hover/toast timers each frame.</summary>
    public bool Tick(double deltaMs)
    {
        var active = false;
        if (_contentScroll is not null && _contentScroll.IsAnimating)
        {
            _contentScroll.Advance(deltaMs);
            SyncAfterScroll();
            active = true;
        }
        if (_virtualTable?.VirtualList?.ScrollController is { IsAnimating: true } tableScroll)
        {
            tableScroll.Advance(deltaMs);
            _virtualTable.SyncWithLayout();
            active = true;
        }
        if (_carousel is { Autoplay: true })
        {
            _carousel.AdvanceAutoplay(deltaMs);
            active = true;
        }
        if (_countdown is not null && _countdown.Remaining > TimeSpan.Zero)
        {
            _countdown.Refresh();
        }
        if (_tooltip is not null && _tooltip.ProcessPendingTimers())
        {
            active = true;
        }
        if (_popover is not null && _popover.ProcessPendingTimers())
        {
            active = true;
        }
        if (MessageHost is not null && MessageHost.ProcessExpired() > 0)
        {
            active = true;
        }
        if (NotificationHost is not null && NotificationHost.ProcessExpired() > 0)
        {
            active = true;
        }
        return active;
    }

    /// <summary>Synchronizes virtualized table rows and scroll-linked widgets after layout.</summary>
    public void SyncAfterLayout()
    {
        _virtualTable?.SyncWithLayout();
        if (_virtualTable?.VirtualList is { } vl && !_tableMetaNode.IsNone && _arena.IsAlive(_tableMetaNode))
        {
            _arena.SetText(_tableMetaNode, $"10,000 rows | Mounted: {vl.MountedItemCount} | Arena: {_arena.ActiveCount}");
        }
        SyncAfterScroll();
    }

    /// <summary>Synchronizes <see cref="AntBackTop"/>, <see cref="AntAffix"/>, and <see cref="AntAnchor"/> with the current content scroll offset.</summary>
    public void SyncAfterScroll()
    {
        var scrollY = _contentScroll?.ScrollOffsetY ?? 0f;
        _backTop?.NotifyScrollOffset(scrollY);
        _affix?.UpdatePosition(scrollY, _viewportHeight);
    }

    /// <summary>Updates the live telemetry status label in the header bar.</summary>
    public void UpdateHeaderTelemetry(string text)
    {
        if (!_themeStatusNode.IsNone && _arena.IsAlive(_themeStatusNode))
        {
            _arena.SetText(_themeStatusNode, text);
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;

        _overlays.CloseAll(OverlayDismissReason.Programmatic);
        UnmountCurrentPage();
        UnmountCoreSubTabs();

        _contentScroll?.Dispose();
        _contentScroll = null;

        for (var i = _shellComponents.Count - 1; i >= 0; i--)
        {
            var comp = _shellComponents[i];
            try
            {
                if (!comp.RootNode.IsNone && _arena.IsAlive(comp.RootNode))
                {
                    comp.Unmount(_arena);
                }
            }
            finally
            {
                comp.Dispose();
            }
        }
        _shellComponents.Clear();

        if (!_shellNode.IsNone && _arena.IsAlive(_shellNode))
        {
            _arena.DestroySubtree(_shellNode);
        }
        _shellNode = NodeId.None;
    }

    private ThemeConfig BuildThemeConfig()
    {
        IReadOnlyList<IThemeAlgorithm> algorithms = _themeMode switch
        {
            GalleryThemeMode.Dark => [ThemeAlgorithm.Dark],
            GalleryThemeMode.DarkCompact => [ThemeAlgorithm.Dark, ThemeAlgorithm.Compact],
            _ => [ThemeAlgorithm.Default]
        };

        return new ThemeConfig
        {
            Algorithms = algorithms,
            Token = new SeedTokenPatch
            {
                ColorPrimary = _primaryColor,
                Motion = _motionEnabled
            }
        };
    }

    private void MountShell(NodeId hostRoot)
    {
        var shell = _arena.CreateNode(ElementTag.Div, "GalleryShell");
        StyleResolver.SetNodeScope(_arena, shell, GalleryStyleKey.ScopeId);
        _arena.ToggleClass(shell, ClassShell, true);
        ref var shellLayout = ref _arena.GetLayoutSpec(shell);
        shellLayout.Width = _viewportWidth;
        shellLayout.Height = _viewportHeight;
        shellLayout.HasExplicitWidth = true;
        shellLayout.HasExplicitHeight = true;
        _arena.AppendChild(hostRoot, shell);
        _shellNode = shell;

        // Wrap entire Gallery inside AntConfigProvider + AntApp so all 70 components & overlays share ambient theme & App.useApp().
        _configProviderComp = TrackShell(new AntConfigProvider
        {
            Provider = _config,
            Locale = AntLocale.EnUS,
            DefaultSlot = (ref ComponentMountContext cctx, NodeId cparent, NodeId cbefore, ref DisposableBag _) =>
            {
                _antApp = TrackShell(new AntApp
                {
                    Config = _config,
                    OverlayManager = _overlays,
                    TimeProvider = _clock,
                    DefaultSlot = (ref ComponentMountContext actx, NodeId aparent, NodeId abefore, ref DisposableBag _) =>
                    {
                        MountShellLayout(actx.Arena, aparent, abefore);
                    }
                });
                _antApp.Mount(cctx.Arena, cparent, cbefore);
                MakeFlexFill(_antApp.RootNode);
            }
        });
        _configProviderComp.Mount(_arena, shell);
        MakeFlexFill(_configProviderComp.RootNode);

        _messageApi = _antApp?.Context?.Message;
        _notificationApi = _antApp?.Context?.Notification;

        // Global Modal, Drawer, Tour & FloatButtonGroup mounted at shell level so any page can trigger them.
        _modal = TrackShell(new AntModal
        {
            OverlayManager = _overlays,
            Title = "Ant Design v5 Modal (PortalOverlayManager)",
            BodyText = "Centered modal rendered on the hardware Vulkan GPU RepaintBoundary overlay layer with backdrop, focus restore, and Escape dismissal.",
            OkText = "Confirm",
            CancelText = "Cancel",
            Closable = true,
            MaskClosable = true,
            Keyboard = true,
            OnOk = () =>
            {
                if (_modal is not null) _modal.Open = false;
                _messageApi?.Success("Modal confirmed!");
            },
            OnCancel = () => _messageApi?.Info("Modal closed")
        });
        _modal.Mount(_arena, shell);

        _drawer = TrackShell(new AntDrawer
        {
            OverlayManager = _overlays,
            Config = _config,
            Title = "Ant Design v5 Drawer",
            Placement = AntDrawerPlacement.Right,
            Width = 360f,
            Closable = true,
            Mask = true,
            MaskClosable = true,
            Keyboard = true,
            ViewportRect = new LayoutRect(0f, 0f, _viewportWidth, _viewportHeight),
            DefaultSlot = (ref ComponentMountContext dctx, NodeId dparent, NodeId dbefore, ref DisposableBag ddisp) =>
            {
                var body = new AntSpace
                {
                    Config = _config,
                    Direction = AntSpaceDirection.Vertical,
                    Size = AntSpaceSize.Middle,
                    Children =
                    [
                        new AntParagraph { Config = _config, Text = "Edge-anchored Drawer rendered via PortalOverlayManager with mask backdrop, Escape dismissal, and focus restoration.", Pipeline = _pipeline },
                        new AntAlert { Config = _config, Type = AntAlertType.Info, Message = "Supports Right, Left, Top, and Bottom placements.", ShowIcon = true }
                    ]
                };
                dctx.MountChild(body, dparent, ref ddisp, dbefore);
            },
            OnClose = () => _messageApi?.Info("Drawer closed")
        });
        _drawer.Mount(_arena, shell);

        _tour = TrackShell(new AntTour
        {
            OverlayManager = _overlays,
            Config = _config,
            Mask = true,
            Indicators = true,
            ViewportRect = new LayoutRect(0f, 0f, _viewportWidth, _viewportHeight),
            Steps =
            [
                new AntTourStep("Theme Editor Bar", "Switch Light, Dark, Dark+Compact, brand primary color, and motion live on Vulkan GPU.", _btnDark?.RootNode ?? NodeId.None, OverlayPlacement.Bottom),
                new AntTourStep("70 AntD Components", "Browse all 7 Ant Design categories via the collapsible sidebar navigation.", _navMenu?.RootNode ?? NodeId.None, OverlayPlacement.Right),
                new AntTourStep("Zero-Reflection Native AOT", "All 102 .wowui components compile statically with 0 IL trim/AOT warnings.", _themeStatusNode, OverlayPlacement.BottomLeft)
            ],
            OnFinish = () => _messageApi?.Success("Gallery Tour completed!")
        });
        _tour.Mount(_arena, shell);

        MountFloatDock(shell);
    }

    private void MountShellLayout(NodeArena arena, NodeId parent, NodeId before)
    {
        // Borderless cross-platform custom title bar (Avalonia / VelaShell style) with
        // extensible actions slot immediately left of Minimize and adaptive Win/macOS/Linux controls.
        MountWindowTitleBar(parent);

        // Live Theme Editor Bar
        MountThemeEditorBar(parent);

        // Main horizontal body: Collapsible AntLayoutSider + Scrollable AntLayoutContent
        var bodyLayout = TrackShell(new AntLayout
        {
            HasSider = true,
            Config = _config,
            DefaultSlot = (ref ComponentMountContext bctx, NodeId bparent, NodeId bbefore, ref DisposableBag _) =>
            {
                _sider = TrackShell(new AntLayoutSider
                {
                    Width = 196f,
                    CollapsedWidth = 64f,
                    Collapsible = true,
                    Theme = AntSiderTheme.Light,
                    Config = _config,
                    OnCollapse = (collapsed, _) =>
                    {
                        if (_navMenu is not null) _navMenu.InlineCollapsed = collapsed;
                        ThemeChanged?.Invoke();
                    },
                    DefaultSlot = (ref ComponentMountContext sctx, NodeId sparent, NodeId sbefore, ref DisposableBag disposables) =>
                    {
                        var hdr = sctx.CreateElement(ElementTag.Div, "SiderHeader");
                        StyleResolver.SetNodeScope(sctx.Arena, hdr, GalleryStyleKey.ScopeId);
                        sctx.Arena.ToggleClass(hdr, ClassSiderHeader, true);
                        sctx.AttachChild(sparent, hdr, sbefore);
                        sctx.CreateText(hdr, "AntD Ecosystem", "SiderHeaderText");

                        _navMenu = TrackShell(new AntMenu
                        {
                            Mode = AntMenuMode.Inline,
                            Theme = AntSiderTheme.Light,
                            Config = _config,
                            SelectedKeys = [PageKey(_activePage)],
                            Items =
                            [
                                new AntMenuItem("overview", "Overview", AntIconName.Appstore),
                                new AntMenuItem("general", "General & Other", AntIconName.Star),
                                new AntMenuItem("layout", "Layout", AntIconName.Bars),
                                new AntMenuItem("navigation", "Navigation", AntIconName.Home),
                                new AntMenuItem("data-entry", "Data Entry", AntIconName.Edit),
                                new AntMenuItem("data-display", "Data Display", AntIconName.Eye),
                                new AntMenuItem("feedback", "Feedback", AntIconName.Bell),
                                AntMenuItem.Divider("ecosystem-divider"),
                                new AntMenuItem("charts", "Charts (42)", AntIconName.ShareAlt),
                                new AntMenuItem("web3", "Web3 (12)", AntIconName.Swap),
                                new AntMenuItem("x", "Ant Design X", AntIconName.Comment)
                            ],
                            OnClick = info => NavigateTo(ParsePage(info.Key))
                        });
                        _navMenu.Mount(sctx.Arena, sparent, sbefore);
                    }
                });
                _sider.Mount(bctx.Arena, bparent, bbefore);

                var contentArea = TrackShell(new AntLayoutContent
                {
                    Config = _config,
                    DefaultSlot = (ref ComponentMountContext mctx, NodeId mparent, NodeId mbefore, ref DisposableBag _) =>
                    {
                        // Pinned top-level Ecosystem AntTabs bar: switch Core / Charts / Web3 / Ant Design X directly in-page.
                        var topTabWrap = mctx.CreateElement(ElementTag.Div, "GalleryEcosystemTabBar");
                        StyleResolver.SetNodeScope(mctx.Arena, topTabWrap, GalleryStyleKey.ScopeId);
                        mctx.Arena.ToggleClass(topTabWrap, ClassTopTabBar, true);
                        ref var topTabExt = ref LayoutStyleTable.Edit(mctx.Arena, topTabWrap);
                        topTabExt.HasFlexShrink = true;
                        topTabExt.FlexShrink = 0f;
                        mctx.AttachChild(mparent, topTabWrap, mbefore);

                        _ecosystemTabs = TrackShell(new AntTabs
                        {
                            TabType = AntTabType.Line,
                            ActiveKey = EcosystemKey(_activePage),
                            FocusManager = _focus,
                            Items =
                            [
                                new AntTabItem { Key = "core", Label = "Ant Design Core (102)" },
                                new AntTabItem { Key = "charts", Label = "Ant Design Charts (42)" },
                                new AntTabItem { Key = "web3", Label = "Ant Design Web3 (12)" },
                                new AntTabItem { Key = "x", Label = "Ant Design X (16)" }
                            ],
                            OnChange = key =>
                            {
                                var target = key switch
                                {
                                    "charts" => GalleryPage.Charts,
                                    "web3" => GalleryPage.Web3,
                                    "x" => GalleryPage.AntDesignX,
                                    _ => _lastCorePage
                                };
                                NavigateTo(target);
                            }
                        });
                        _ecosystemTabs.Mount(mctx.Arena, topTabWrap);
                        if (!_ecosystemTabs.NavNode.IsNone && mctx.Arena.IsAlive(_ecosystemTabs.NavNode))
                        {
                            StyleResolver.SetInlineStyle(mctx.Arena, _ecosystemTabs.NavNode, new StyleDeclaration { Margin = EdgeInsets.Zero });
                        }

                        // Pinned secondary Core category AntTabs host (mounted while viewing any Core category page).
                        var subTabHost = mctx.CreateElement(ElementTag.Div, "GalleryCoreSubTabHost");
                        StyleResolver.SetNodeScope(mctx.Arena, subTabHost, GalleryStyleKey.ScopeId);
                        ref var subTabExt = ref LayoutStyleTable.Edit(mctx.Arena, subTabHost);
                        subTabExt.HasFlexShrink = true;
                        subTabExt.FlexShrink = 0f;
                        mctx.AttachChild(mparent, subTabHost, mbefore);
                        _subTabBarHostNode = subTabHost;

                        var scrollNode = mctx.CreateElement(ElementTag.ScrollView, "GalleryContentScroll");
                        StyleResolver.SetNodeScope(mctx.Arena, scrollNode, GalleryStyleKey.ScopeId);
                        mctx.Arena.ToggleClass(scrollNode, ClassContentScroll, true);
                        mctx.AttachChild(mparent, scrollNode, mbefore);
                        MakeFlexFill(scrollNode);
                        _contentScrollNode = scrollNode;
                        _contentScroll = new ScrollViewController(
                            mctx.Arena,
                            scrollNode,
                            ScrollPhysicsProfile.DesktopSmooth,
                            OverflowMode.Hidden,
                            OverflowMode.Scroll);

                        var pageHost = mctx.CreateElement(ElementTag.Div, "GalleryPageHost");
                        StyleResolver.SetNodeScope(mctx.Arena, pageHost, GalleryStyleKey.ScopeId);
                        mctx.Arena.ToggleClass(pageHost, ClassPageContainer, true);
                        ref var pageExt = ref LayoutStyleTable.Edit(mctx.Arena, pageHost);
                        pageExt.HasFlexShrink = true;
                        pageExt.FlexShrink = 0f;
                        mctx.Arena.AppendChild(scrollNode, pageHost);
                        _pageHostNode = pageHost;
                    }
                });
                contentArea.Mount(bctx.Arena, bparent, bbefore);
                MakeFlexFill(contentArea.RootNode);
            }
        });
        bodyLayout.Mount(arena, parent, before);
        MakeFlexFill(bodyLayout.RootNode);
    }

    private void MountFloatDock(NodeId shell)
    {
        var dock = _arena.CreateNode(ElementTag.Div, "GalleryFloatDock");
        StyleResolver.SetNodeScope(_arena, dock, GalleryStyleKey.ScopeId);
        _arena.ToggleClass(dock, ClassFloatDock, true);
        ref var dockExt = ref LayoutStyleTable.Edit(_arena, dock);
        dockExt.Position = PositionType.Fixed;
        dockExt.InsetRight = LayoutLength.Px(24f);
        dockExt.InsetBottom = LayoutLength.Px(24f);
        dockExt.SetZIndex(900);
        _arena.AppendChild(shell, dock);

        _backTop = TrackShell(new AntBackTop
        {
            TargetScrollView = _contentScroll,
            VisibilityHeight = 120f,
            Config = _config
        });

        _floatGroup = TrackShell(new AntFloatButtonGroup
        {
            Trigger = AntFloatButtonGroupTrigger.Click,
            Placement = AntFloatButtonPlacement.Top,
            Type = AntFloatButtonType.Primary,
            Icon = AntIconName.Setting,
            Config = _config,
            DefaultSlot = (ref ComponentMountContext fctx, NodeId fparent, NodeId fbefore, ref DisposableBag disposables) =>
            {
                var tourBtn = new AntFloatButton
                {
                    Icon = AntIconName.InfoCircle,
                    Description = "Tour",
                    Config = _config,
                    OnClick = () =>
                    {
                        if (_tour is not null) _tour.Open = true;
                        ThemeChanged?.Invoke();
                    }
                };
                fctx.MountChild(tourBtn, fparent, ref disposables, fbefore);

                var themeBtn = new AntFloatButton
                {
                    Icon = AntIconName.Sync,
                    Description = "Theme",
                    Config = _config,
                    OnClick = () =>
                    {
                        var next = _themeMode switch
                        {
                            GalleryThemeMode.Light => GalleryThemeMode.Dark,
                            GalleryThemeMode.Dark => GalleryThemeMode.DarkCompact,
                            _ => GalleryThemeMode.Light
                        };
                        SetTheme(next);
                    }
                };
                fctx.MountChild(themeBtn, fparent, ref disposables, fbefore);
            }
        });

        _backTop.Mount(_arena, dock);
        _floatGroup.Mount(_arena, dock);
    }

    private void MountWindowTitleBar(NodeId parent)
    {
        _titleBar = TrackShell(new AntWindowTitleBar
        {
            Title = "WowUI — Ant Design Ecosystem Gallery (Core · Charts · Web3 · X)",
            Icon = AntIconName.Appstore,
            Height = 36f,
            ChromeStyle = _initialChromeStyle,
            WindowController = _windowController,
            Config = _config,
            ActionsSlot = (ref ComponentMountContext ctx, NodeId actionsParent, NodeId actionsBefore, ref DisposableBag _) =>
            {
                // Extensible controls placed directly to the left of Minimize (Windows/Linux) or on right (macOS)
                _btnChromeWin = TrackShell(new AntButton
                {
                    Text = "Win",
                    Type = AntButtonType.Text,
                    Size = AntButtonSize.Small,
                    Config = _config,
                    OnClick = () => SetChromeStyle(WindowChromeStyle.Windows)
                });
                _btnChromeWin.Mount(ctx.Arena, actionsParent, actionsBefore);

                _btnChromeMac = TrackShell(new AntButton
                {
                    Text = "macOS",
                    Type = AntButtonType.Text,
                    Size = AntButtonSize.Small,
                    Config = _config,
                    OnClick = () => SetChromeStyle(WindowChromeStyle.MacOS)
                });
                _btnChromeMac.Mount(ctx.Arena, actionsParent, actionsBefore);

                _btnChromeLinux = TrackShell(new AntButton
                {
                    Text = "Linux",
                    Type = AntButtonType.Text,
                    Size = AntButtonSize.Small,
                    Config = _config,
                    OnClick = () => SetChromeStyle(WindowChromeStyle.Linux)
                });
                _btnChromeLinux.Mount(ctx.Arena, actionsParent, actionsBefore);

                var tourQuickBtn = TrackShell(new AntButton
                {
                    Text = "Tour",
                    Icon = AntIconName.InfoCircle,
                    Type = AntButtonType.Text,
                    Size = AntButtonSize.Small,
                    Config = _config,
                    OnClick = () =>
                    {
                        if (_tour is not null) _tour.Open = true;
                        ThemeChanged?.Invoke();
                    }
                });
                tourQuickBtn.Mount(ctx.Arena, actionsParent, actionsBefore);
            }
        });
        _titleBar.Mount(_arena, parent);
        SyncChromeStyleButtons();
    }

    /// <summary>Switches the active window title bar chrome style (Windows / macOS Traffic Lights / Linux CSD).</summary>
    public void SetChromeStyle(WindowChromeStyle style)
    {
        if (_titleBar is null) return;
        using (_scheduler.EnterScope())
        {
            _titleBar.SetChromeStyle(style);
            SyncChromeStyleButtons();
            _scheduler.FlushFrame();
        }
        ApplyCurrentTheme();
        ThemeChanged?.Invoke();
    }

    private void SyncChromeStyleButtons()
    {
        if (_titleBar is null) return;
        var active = _titleBar.EffectiveChromeStyle;
        if (_btnChromeWin is not null) _btnChromeWin.Type = active == WindowChromeStyle.Windows ? AntButtonType.Primary : AntButtonType.Text;
        if (_btnChromeMac is not null) _btnChromeMac.Type = active == WindowChromeStyle.MacOS ? AntButtonType.Primary : AntButtonType.Text;
        if (_btnChromeLinux is not null) _btnChromeLinux.Type = active == WindowChromeStyle.Linux ? AntButtonType.Primary : AntButtonType.Text;
    }

    private void MountThemeEditorBar(NodeId parent)
    {
        var bar = _arena.CreateNode(ElementTag.Div, "ThemeEditorBar");
        StyleResolver.SetNodeScope(_arena, bar, GalleryStyleKey.ScopeId);
        _arena.ToggleClass(bar, ClassEditorBar, true);
        _arena.AppendChild(parent, bar);

        ref var barExt = ref LayoutStyleTable.Edit(_arena, bar);
        barExt.HasJustifyContent = true;
        barExt.JustifyContent = JustifyContent.SpaceBetween;
        barExt.HasAlignItems = true;
        barExt.AlignItems = AlignItems.Center;
        barExt.HasFlexShrink = true;
        barExt.FlexShrink = 0f;

        var leftGroup = CreateScopedDiv(bar, ClassEditorGroup, "BrandGroup");
        var title = TrackShell(new AntTitle { Level = 5, Text = "WowUI AntD", Pipeline = _pipeline, Config = _config });
        title.Mount(_arena, leftGroup);
        ref var titleExt = ref LayoutStyleTable.Edit(_arena, title.RootNode);
        titleExt.HasFlexShrink = true;
        titleExt.FlexShrink = 0f;
        titleExt.MinWidth = LayoutLength.Px(120f);

        _activeThemeTag = TrackShell(new AntTag { Text = "Light", Color = AntTagColor.Primary });
        _activeThemeTag.Mount(_arena, leftGroup);

        _primaryHexTag = TrackShell(new AntTag { Text = "#1677FF", CustomColor = _primaryColor });
        _primaryHexTag.Mount(_arena, leftGroup);

        var centerGroup = CreateScopedDiv(bar, ClassEditorGroup, "ControlsGroup");

        _btnLight = TrackShell(new AntButton
        {
            Text = "Light",
            Type = AntButtonType.Primary,
            Size = AntButtonSize.Small,
            Animations = _animations,
            Config = _config,
            OnClick = () => SetTheme(GalleryThemeMode.Light)
        });
        _btnLight.Mount(_arena, centerGroup);

        _btnDark = TrackShell(new AntButton
        {
            Text = "Dark",
            Type = AntButtonType.Default,
            Size = AntButtonSize.Small,
            Animations = _animations,
            Config = _config,
            OnClick = () => SetTheme(GalleryThemeMode.Dark)
        });
        _btnDark.Mount(_arena, centerGroup);

        _btnCompact = TrackShell(new AntButton
        {
            Text = "Dark + Compact",
            Type = AntButtonType.Default,
            Size = AntButtonSize.Small,
            Animations = _animations,
            Config = _config,
            OnClick = () => SetTheme(GalleryThemeMode.DarkCompact)
        });
        _btnCompact.Mount(_arena, centerGroup);

        AddColorPresetButton(centerGroup, "Blue", "#1677FF");
        AddColorPresetButton(centerGroup, "Purple", "#722ED1");
        AddColorPresetButton(centerGroup, "Cyan", "#13C2C2");
        AddColorPresetButton(centerGroup, "Green", "#52C41A");

        var motionLabel = _arena.CreateNode(ElementTag.Text, "MotionLabel");
        StyleResolver.SetNodeScope(_arena, motionLabel, GalleryStyleKey.ScopeId);
        _arena.ToggleClass(motionLabel, ClassEditorLabel, true);
        _arena.SetText(motionLabel, "Motion");
        _arena.AppendChild(centerGroup, motionLabel);

        _motionSwitch = TrackShell(new AntSwitch
        {
            Checked = _motionEnabled,
            Size = AntSwitchSize.Default,
            Animations = _animations,
            Config = _config,
            CheckedChanged = enabled => SetTheme(_themeMode, motion: enabled)
        });
        _motionSwitch.Mount(_arena, centerGroup);

        _themeStatusNode = _arena.CreateNode(ElementTag.Text, "ThemeStatus");
        StyleResolver.SetNodeScope(_arena, _themeStatusNode, GalleryStyleKey.ScopeId);
        _arena.ToggleClass(_themeStatusNode, ClassFooterNote, true);
        _arena.SetText(_themeStatusNode, "Core 102 | Charts 42 | Web3 12 | X 16");
        LayoutStyleTable.Edit(_arena, _themeStatusNode).MinWidth = LayoutLength.Px(276f);
        _arena.AppendChild(bar, _themeStatusNode);
    }

    private void AddColorPresetButton(NodeId parent, string label, string hex)
    {
        var color = ColorRgba.FromHex(hex);
        var btn = TrackShell(new AntButton
        {
            Text = label,
            Type = AntButtonType.Default,
            Size = AntButtonSize.Small,
            Animations = _animations,
            Config = _config,
            OnClick = () => SetTheme(_themeMode, primaryColor: color)
        });
        btn.Mount(_arena, parent);

        var swatch = _arena.CreateNode(ElementTag.Span, $"Swatch:{label}");
        StyleResolver.SetNodeScope(_arena, swatch, GalleryStyleKey.ScopeId);
        _arena.ToggleClass(swatch, ClassSwatch, true);
        StyleResolver.SetInlineStyle(_arena, swatch, new StyleDeclaration { Background = color });
        _arena.InsertBefore(btn.RootNode, swatch, btn.LabelNode);
    }

    private void MountActivePage()
    {
        if (_pageHostNode.IsNone || !_arena.IsAlive(_pageHostNode)) return;

        switch (_activePage)
        {
            case GalleryPage.General:
                MountGeneralPage(_pageHostNode);
                break;
            case GalleryPage.Layout:
                MountLayoutPage(_pageHostNode);
                break;
            case GalleryPage.Navigation:
                MountNavigationPage(_pageHostNode);
                break;
            case GalleryPage.DataEntry:
                MountDataEntryPage(_pageHostNode);
                break;
            case GalleryPage.DataDisplay:
                MountDataDisplayPage(_pageHostNode);
                break;
            case GalleryPage.Feedback:
                MountFeedbackPage(_pageHostNode);
                break;
            case GalleryPage.Charts:
                MountChartsPage(_pageHostNode);
                break;
            case GalleryPage.Web3:
                MountWeb3Page(_pageHostNode);
                break;
            case GalleryPage.AntDesignX:
                MountAntDesignXPage(_pageHostNode);
                break;
            default:
                MountOverviewPage(_pageHostNode);
                break;
        }
    }

    private void UnmountCurrentPage()
    {
        ClearPageHandles();
        for (var i = _pageComponents.Count - 1; i >= 0; i--)
        {
            var comp = _pageComponents[i];
            try
            {
                if (!comp.RootNode.IsNone && _arena.IsAlive(comp.RootNode))
                {
                    comp.Unmount(_arena);
                }
            }
            finally
            {
                comp.Dispose();
            }
        }
        _pageComponents.Clear();

        for (var i = _pageDisposables.Count - 1; i >= 0; i--)
        {
            _pageDisposables[i].Dispose();
        }
        _pageDisposables.Clear();

        if (!_pageHostNode.IsNone && _arena.IsAlive(_pageHostNode))
        {
            var child = _arena.GetTopology(_pageHostNode).FirstChild;
            while (!child.IsNone)
            {
                var next = _arena.GetTopology(child).NextSibling;
                _arena.DestroySubtree(child);
                child = next;
            }
        }
    }

    private void ClearPageHandles()
    {
        _virtualTable = null;
        _tooltip = null;
        _popover = null;
        _popconfirm = null;
        _spinDefault = null;
        _backendSelect = null;
        _demoForm = null;
        _formController = null;
        _affix = null;
        _anchor = null;
        _carousel = null;
        _countdown = null;
        _splitter = null;
        _transfer = null;
        _tree = null;
        _calendar = null;
        _dropdown = null;
        _dropdownButton = null;
        _datePicker = null;
        _dateTimePicker = null;
        _rangePicker = null;
        _timePicker = null;
        _timeRangePicker = null;
        _colorPicker = null;
        _cascader = null;
        _treeSelect = null;
        _autoComplete = null;
        _mentions = null;
        _collapse = null;
        _dataTabs = null;
        _upload = null;
        _uploadDragger = null;
        _previewImage = null;
        _previewImageGroup = null;
        _slider = null;
        _rate = null;
        _segmented = null;
        _pagination = null;
        _steps = null;
        _projectInput = null;
        _textArea = null;
        _passwordInput = null;
        _searchInput = null;
        _otpInput = null;
        _inputNumber = null;
        _watermark = null;
        _watermarkInnerButton = null;
        _result = null;
        _skeleton = null;
        _qrCode = null;
        _chartsTabs = null;
        _chartLine = null;
        _chartColumn = null;
        _chartBar = null;
        _chartArea = null;
        _chartLiquid = null;
        _chartTinyUnified = null;
        _chartFlowDirection = null;
        _chartDotMap = null;
        _web3EvmProvider = null;
        _web3SolanaProvider = null;
        _web3EvmConnector = null;
        _web3SolanaConnector = null;
        _web3StandaloneModal = null;
        _web3AddressDemo = null;
        _web3LinkDemo = null;
        _web3PriceDemo = null;
        _web3TokenSelectDemo = null;
        _web3CryptoInputDemo = null;
        _web3SwapDemo = null;
        _web3PayPanelDemo = null;
        _web3NftImageDemo = null;
        _web3NftCardDemo = null;
        _xProviderDemo = null;
        _xChatController = null;
        _xConversationsDemo = null;
        _xBubbleListDemo = null;
        _xSenderDemo = null;
        _xSuggestionDemo = null;
        _xAttachmentsDemo = null;
        _xThinkDemo = null;
        _xThoughtChainDemo = null;
        _xSourcesDemo = null;
        _xActionsDemo = null;
        _xNotificationDemo = null;
        _xCodeHighlighterDemo = null;
        _xMermaidDemo = null;
        _xTypingBubbleDemo = null;
        _tokenSummaryNode = NodeId.None;
        _tableMetaNode = NodeId.None;
    }

    private void MountPageBanner(NodeId host, string title, string subtitle, string countTag)
    {
        var banner = CreateScopedDiv(host, ClassPageHeader, "PageHeader");
        var left = Track(new AntSpace
        {
            Direction = AntSpaceDirection.Vertical,
            Size = AntSpaceSize.FromPixels(2f),
            Children =
            [
                Track(new AntTitle { Level = 4, Text = title, Pipeline = _pipeline, Config = _config }),
                Track(new AntText { Text = subtitle, Type = AntTypographyType.Secondary, Pipeline = _pipeline, Config = _config })
            ]
        });
        left.Mount(_arena, banner);

        var tag = Track(new AntTag { Text = countTag, Color = AntTagColor.Primary });
        tag.Mount(_arena, banner);
        ref var tagExt = ref LayoutStyleTable.Edit(_arena, tag.RootNode);
        tagExt.HasFlexShrink = true;
        tagExt.FlexShrink = 0f;
    }

    private void SyncEditorState()
    {
        if (_btnLight is not null) _btnLight.Type = _themeMode == GalleryThemeMode.Light ? AntButtonType.Primary : AntButtonType.Default;
        if (_btnDark is not null) _btnDark.Type = _themeMode == GalleryThemeMode.Dark ? AntButtonType.Primary : AntButtonType.Default;
        if (_btnCompact is not null) _btnCompact.Type = _themeMode == GalleryThemeMode.DarkCompact ? AntButtonType.Primary : AntButtonType.Default;
        if (_motionSwitch is not null && _motionSwitch.Checked != _motionEnabled) _motionSwitch.Checked = _motionEnabled;
        if (_activeThemeTag is not null)
        {
            _activeThemeTag.Text = _themeMode switch
            {
                GalleryThemeMode.Dark => "Dark",
                GalleryThemeMode.DarkCompact => "Dark + Compact",
                _ => "Light"
            };
        }
        if (_primaryHexTag is not null)
        {
            _primaryHexTag.Text = _primaryColor.ToHex();
            _primaryHexTag.CustomColor = _primaryColor;
        }
        if (_sider is not null)
        {
            _sider.Theme = _themeMode == GalleryThemeMode.Light ? AntSiderTheme.Light : AntSiderTheme.Dark;
        }
        if (_navMenu is not null)
        {
            _navMenu.Theme = _themeMode == GalleryThemeMode.Light ? AntSiderTheme.Light : AntSiderTheme.Dark;
        }
    }

    private void UpdateTokenSummaryText(in ResolvedTheme theme)
    {
        if (_tokenSummaryNode.IsNone || !_arena.IsAlive(_tokenSummaryNode)) return;
        var a = theme.Alias;
        _arena.SetText(
            _tokenSummaryNode,
            $"Primary={a.ColorPrimary.ToHex()} | Container={a.ColorBgContainer.ToHex()} | Layout={a.ColorBgLayout.ToHex()} | ControlH={a.ControlHeight:0}px | Radius={a.BorderRadius:0}px | Motion={(a.Map.Seed.Motion ? "ON" : "OFF")}");
    }

    private void MakeFlexFill(NodeId node)
    {
        if (node.IsNone || !_arena.IsAlive(node)) return;
        _arena.GetLayoutSpec(node).FlexGrow = 1f;
        ref var ext = ref LayoutStyleTable.Edit(_arena, node);
        ext.HasFlexShrink = true;
        ext.FlexShrink = 1f;
        ext.MinHeight = LayoutLength.Px(0f);
        ext.MinWidth = LayoutLength.Px(0f);
    }

    private NodeId CreateScopedDiv(NodeId parent, ushort classAtom, string debugName)
    {
        var node = _arena.CreateNode(ElementTag.Div, debugName);
        StyleResolver.SetNodeScope(_arena, node, GalleryStyleKey.ScopeId);
        _arena.ToggleClass(node, classAtom, true);
        _arena.AppendChild(parent, node);
        return node;
    }

    private T TrackShell<T>(T component) where T : WowComponent
    {
        ConfigureTrackedComponent(component);
        _shellComponents.Add(component);
        return component;
    }

    private T Track<T>(T component) where T : WowComponent
    {
        ConfigureTrackedComponent(component);
        _pageComponents.Add(component);
        return component;
    }

    private T TrackDisposable<T>(T disposable) where T : IDisposable
    {
        _pageDisposables.Add(disposable);
        return disposable;
    }

    private void ConfigureTrackedComponent(WowComponent component)
    {
        if (component is AntComponentBase ant && ant.Config is null)
        {
            ant.Config = _config;
        }
        else if (component is Web3DeclarativeComponentBase web3 && web3.Config is null)
        {
            web3.Config = _config;
        }
        else if (component is XDeclarativeComponentBase xComp && xComp.Config is null)
        {
            xComp.Config = _config;
        }
        else if (component is ChartCanvasBase chart)
        {
            chart.CurrentTheme = ReactiveScheduler.RunUntracked(() => _config.Theme.Value);
        }
    }

    private void ApplyComponentListThemes(List<WowComponent> components, in ResolvedTheme theme)
    {
        for (var i = 0; i < components.Count; i++)
        {
            var comp = components[i];
            if (comp.RootNode.IsNone || !_arena.IsAlive(comp.RootNode))
            {
                continue;
            }

            if (comp is IAntdThemedComponent themed)
            {
                themed.ApplyTheme(_arena, _config);
            }
            else if (comp is ChartContainer container)
            {
                container.ApplyTheme(_arena, in theme, _config.StyleCache);
            }
            else if (comp is IThemeableComponent themeable)
            {
                themeable.ApplyTheme(_arena, in theme, _config.StyleCache);
            }
        }
    }

    private static bool IsCorePage(GalleryPage page)
        => page is not (GalleryPage.Charts or GalleryPage.Web3 or GalleryPage.AntDesignX);

    private static string EcosystemKey(GalleryPage page) => page switch
    {
        GalleryPage.Charts => "charts",
        GalleryPage.Web3 => "web3",
        GalleryPage.AntDesignX => "x",
        _ => "core"
    };

    private void SyncCoreSubTabBar()
    {
        if (_subTabBarHostNode.IsNone || !_arena.IsAlive(_subTabBarHostNode))
        {
            return;
        }

        if (!IsCorePage(_activePage))
        {
            UnmountCoreSubTabs();
            _arena.ToggleClass(_subTabBarHostNode, ClassSubTabBar, false);
            return;
        }

        _arena.ToggleClass(_subTabBarHostNode, ClassSubTabBar, true);
        if (_coreCategoryTabs is not null)
        {
            _coreCategoryTabs.ActiveKey = PageKey(_activePage);
            return;
        }

        _coreCategoryTabs = new AntTabs
        {
            TabType = AntTabType.Card,
            ActiveKey = PageKey(_activePage),
            FocusManager = _focus,
            Items =
            [
                new AntTabItem { Key = "overview", Label = "Overview" },
                new AntTabItem { Key = "general", Label = "General" },
                new AntTabItem { Key = "layout", Label = "Layout" },
                new AntTabItem { Key = "navigation", Label = "Navigation" },
                new AntTabItem { Key = "data-entry", Label = "Data Entry" },
                new AntTabItem { Key = "data-display", Label = "Data Display" },
                new AntTabItem { Key = "feedback", Label = "Feedback" }
            ],
            OnChange = key => NavigateTo(ParsePage(key))
        };
        _coreCategoryTabs.Mount(_arena, _subTabBarHostNode);
        if (!_coreCategoryTabs.NavNode.IsNone && _arena.IsAlive(_coreCategoryTabs.NavNode))
        {
            StyleResolver.SetInlineStyle(_arena, _coreCategoryTabs.NavNode, new StyleDeclaration { Margin = EdgeInsets.Zero });
        }
    }

    private void UnmountCoreSubTabs()
    {
        if (_coreCategoryTabs is null)
        {
            return;
        }

        try
        {
            if (!_coreCategoryTabs.RootNode.IsNone && _arena.IsAlive(_coreCategoryTabs.RootNode))
            {
                _coreCategoryTabs.Unmount(_arena);
            }
        }
        finally
        {
            _coreCategoryTabs.Dispose();
            _coreCategoryTabs = null;
        }
    }

    private static string PageKey(GalleryPage page) => page switch
    {
        GalleryPage.General => "general",
        GalleryPage.Layout => "layout",
        GalleryPage.Navigation => "navigation",
        GalleryPage.DataEntry => "data-entry",
        GalleryPage.DataDisplay => "data-display",
        GalleryPage.Feedback => "feedback",
        GalleryPage.Charts => "charts",
        GalleryPage.Web3 => "web3",
        GalleryPage.AntDesignX => "x",
        _ => "overview"
    };

    private static GalleryTableRow[] CreateTenThousandRows()
    {
        string[] components =
        [
            "AntButton", "AntFloatButton", "AntIcon", "AntTypography", "AntLayout", "AntSplitter", "AntMasonry",
            "AntMenu", "AntDropdown", "AntBreadcrumb", "AntSteps", "AntPagination", "AntTabs", "AntAnchor",
            "AntForm", "AntInput", "AntInputNumber", "AntSelect", "AntCheckbox", "AntRadio", "AntSwitch",
            "AntSlider", "AntRate", "AntDatePicker", "AntTimePicker", "AntColorPicker", "AntCascader",
            "AntTreeSelect", "AntTransfer", "AntUpload", "AntTable", "AntTree", "AntCalendar", "AntQRCode",
            "AntTour", "AntModal", "AntDrawer", "AntAlert", "AntProgress", "AntResult", "AntSkeleton", "AntWatermark"
        ];
        string[] categories = ["General", "Layout", "Navigation", "Data Entry", "Data Display", "Feedback", "Other"];
        string[] statuses = ["Verified", "AOT Ready", "GPU Live", "Zero-Alloc"];

        var rows = new GalleryTableRow[10_000];
        for (var i = 0; i < rows.Length; i++)
        {
            rows[i] = new GalleryTableRow(
                Id: i + 1,
                Component: $"{components[i % components.Length]} #{i + 1:D5}",
                Category: categories[i % categories.Length],
                Status: statuses[i % statuses.Length]);
        }
        return rows;
    }

    private static ResolvedStyleSheet GenerateShellStyles(in AliasToken alias)
    {
        var css = new StyleSheetBuilder(GalleryStyleKey.ScopeId);

        css.Rule(ClassShell)
            .FlexColumn()
            .Background(alias.ColorBgLayout)
            .Color(alias.ColorText)
            .FontSize(alias.FontSize)
            .LineHeight(alias.LineHeight);

        css.Rule(ClassEditorBar)
            .FlexRow()
            .AlignCenter()
            .Gap(alias.MarginSM)
            .Padding(alias.PaddingXS, alias.Padding)
            .Background(alias.ColorBgContainer)
            .Border(alias.LineWidth, alias.ColorBorderSecondary)
            .BoxShadow(alias.BoxShadowTertiary);

        css.Rule(ClassEditorGroup)
            .FlexRow()
            .AlignCenter()
            .Gap(alias.MarginXS);

        css.Rule(ClassEditorLabel)
            .Color(alias.ColorTextSecondary)
            .FontSize(alias.FontSizeSM);

        css.Rule(ClassSiderHeader)
            .FlexRow()
            .AlignCenter()
            .Padding(12f, 16f)
            .Color(alias.ColorTextSecondary)
            .FontSize(alias.FontSizeSM)
            .FontWeight(600);

        css.Rule(ClassContentScroll)
            .FlexColumn()
            .Background(alias.ColorBgLayout);

        css.Rule(ClassPageContainer)
            .FlexColumn()
            .Gap(14f)
            .Padding(new CssEdgeInsets(CssLength.Px(16f), CssLength.Px(16f), CssLength.Px(76f), CssLength.Px(16f)));

        css.Rule(ClassPageHeader)
            .FlexRow()
            .JustifyContent((byte)JustifyContent.SpaceBetween)
            .AlignCenter()
            .Padding(10f, 16f)
            .Background(alias.ColorBgContainer)
            .Border(alias.LineWidth, alias.ColorBorderSecondary)
            .BorderRadius(alias.BorderRadiusLG);

        css.Rule(ClassBadgeRow)
            .FlexRow()
            .AlignCenter()
            .Gap(16f)
            .Padding(new CssEdgeInsets(CssLength.Px(10f), CssLength.Px(4f), CssLength.Px(4f), CssLength.Px(4f)));

        css.Rule(ClassBadgeBox)
            .FlexRow()
            .JustifyCenter()
            .AlignCenter()
            .Padding(6f, 12f)
            .Background(alias.ColorFillTertiary)
            .Border(alias.LineWidth, alias.ColorBorderSecondary)
            .BorderRadius(alias.BorderRadius)
            .Color(alias.ColorText)
            .FontSize(alias.FontSizeSM);

        css.Rule(ClassSwatch)
            .Width(10f)
            .Height(10f)
            .BorderRadius(5f)
            .Margin(new CssEdgeInsets(CssLength.Zero, CssLength.Px(4f), CssLength.Zero, CssLength.Zero));

        css.Rule(ClassSpinPreviewBox)
            .FlexRow()
            .JustifyCenter()
            .AlignCenter()
            .Width(172f)
            .Height(58f)
            .Background(alias.ColorFillQuaternary)
            .Border(alias.LineWidth, alias.ColorBorderSecondary)
            .BorderRadius(alias.BorderRadius)
            .Color(alias.ColorTextSecondary)
            .FontSize(alias.FontSizeSM);

        css.Rule(ClassFooterNote)
            .Color(alias.ColorTextSecondary)
            .FontSize(alias.FontSizeSM);

        css.Rule(ClassDemoBox)
            .FlexRow()
            .JustifyCenter()
            .AlignCenter()
            .Padding(10f, 12f)
            .Background(alias.ColorPrimaryBg)
            .Border(alias.LineWidth, alias.ColorPrimaryBorder)
            .BorderRadius(alias.BorderRadius)
            .Color(alias.ColorPrimaryText)
            .FontSize(alias.FontSizeSM);

        css.Rule(ClassDemoBoxAlt)
            .FlexRow()
            .JustifyCenter()
            .AlignCenter()
            .Padding(10f, 12f)
            .Background(alias.ColorFillTertiary)
            .Border(alias.LineWidth, alias.ColorBorderSecondary)
            .BorderRadius(alias.BorderRadius)
            .Color(alias.ColorText)
            .FontSize(alias.FontSizeSM);

        css.Rule(ClassIconTile)
            .FlexColumn()
            .AlignCenter()
            .JustifyCenter()
            .Gap(4f)
            .Width(136f)
            .Height(62f)
            .Padding(6f)
            .Background(alias.ColorFillQuaternary)
            .Border(alias.LineWidth, alias.ColorBorderSecondary)
            .BorderRadius(alias.BorderRadius);

        css.Rule(ClassIconLabel)
            .Color(alias.ColorTextSecondary)
            .FontSize(11f);

        css.Rule(ClassFloatDock)
            .FlexColumn()
            .AlignCenter()
            .Gap(12f);

        css.Rule(ClassWatermarkBody)
            .FlexColumn()
            .Gap(10f)
            .Padding(18f)
            .Height(150f)
            .Background(alias.ColorBgContainer)
            .Border(alias.LineWidth, alias.ColorBorderSecondary)
            .BorderRadius(alias.BorderRadius);

        css.Rule(ClassMiniLayoutBox)
            .FlexColumn()
            .Height(220f)
            .Border(alias.LineWidth, alias.ColorBorderSecondary)
            .BorderRadius(alias.BorderRadius);

        css.Rule(ClassTopTabBar)
            .FlexColumn()
            .Padding(new CssEdgeInsets(CssLength.Zero, CssLength.Px(16f), CssLength.Zero, CssLength.Px(16f)))
            .Background(alias.ColorBgContainer);

        css.Rule(ClassSubTabBar)
            .FlexColumn()
            .Padding(new CssEdgeInsets(CssLength.Px(4f), CssLength.Px(16f), CssLength.Px(4f), CssLength.Px(16f)))
            .Background(alias.ColorBgContainer)
            .Border(alias.LineWidth, alias.ColorBorderSecondary);

        return css.Build();
    }
}
