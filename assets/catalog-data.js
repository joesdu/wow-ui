/* ==========================================================================
   WowUI Structured Catalog Data (Auto-stamped from repository v0.2.2)
   Powers components.html, samples.html, ecosystem.html, tour.html & ⌘K search
   ========================================================================== */

window.WOWUI_CATALOG = {
  version: '0.2.2',
  packageCount: 39,

  stacks: [
    { id: 'all', label: '全部组件库', labelEn: 'All Libraries', count: 24 },
    { id: 'antd', label: 'AntDesign (70)', labelEn: 'AntDesign (70)', count: 7 },
    { id: 'arc', label: 'ArcDesign (276)', labelEn: 'ArcDesign (276)', count: 4 },
    { id: 'charts', label: 'Charts (42)', labelEn: 'Charts (42)', count: 3 },
    { id: 'ai', label: 'AntDesign.X (16)', labelEn: 'AI · X (16)', count: 3 },
    { id: 'mobile', label: 'Mobile (69)', labelEn: 'Mobile (69)', count: 2 },
    { id: 'web3', label: 'Web3 (12)', labelEn: 'Web3 (12)', count: 2 },
    { id: 'core', label: 'LiveMarkdown / Controls / Lucide', labelEn: 'LiveMarkdown / Controls / Lucide', count: 3 }
  ],

  components: [
    // AntDesign (7 categories covering all 70 components / 102 files)
    {
      id: 'antd-general',
      stack: 'antd',
      pkg: 'WowUI.AntDesign',
      name: 'General 通用组件 (4)',
      nameEn: 'General (Button, FloatButton, Icon, Typography)',
      types: ['AntButton', 'AntFloatButton', 'AntBackTop', 'AntIcon', 'AntTitle', 'AntText'],
      desc: '5 变体 3 形状 AntButton（含 Command 绑定与波纹动效）、86 个内置原生 GPU 矢量图标与完整排版阶梯。',
      descEn: '5-variant AntButton with ICommand & wave effect, FloatButton/BackTop, 86 GPU vector icons, and Typography scale.',
      doc: 'docs.html#/components',
      snippet: `@using WowUI.AntDesign;\n\n<AntSpace>\n  <AntButton Type={AntButtonType.Primary} OnClick={HandleSave}>保存变更</AntButton>\n  <AntButton Type={AntButtonType.Default} Danger>删除</AntButton>\n  <AntIcon Name="rocket" Spin={true} />\n</AntSpace>`
    },
    {
      id: 'antd-layout',
      stack: 'antd',
      pkg: 'WowUI.AntDesign',
      name: 'Layout 布局与窗口栏 (8)',
      nameEn: 'Layout (Grid, Flex, Splitter, Masonry, WindowTitleBar)',
      types: ['AntLayout', 'AntRow', 'AntCol', 'AntFlex', 'AntMasonry', 'AntSplitter', 'AntWindowTitleBar'],
      desc: '24 列响应式栅格、AntD v6 瀑布流、拖拽分栏 Splitter 与支持 Win/macOS 红绿灯/Linux 的无边框标题栏。',
      descEn: '24-column Grid, AntD v6 Masonry, draggable Splitter, SpaceCompact, and cross-platform frameless WindowTitleBar.',
      doc: 'docs.html#/components',
      snippet: `<AntLayout>\n  <AntWindowTitleBar Title="NoteDesk" ShowThemeToggle />\n  <AntSplitter>\n    <AntSplitterPanel DefaultSize={260}><SideNav /></AntSplitterPanel>\n    <AntSplitterPanel><MainWorkspace /></AntSplitterPanel>\n  </AntSplitter>\n</AntLayout>`
    },
    {
      id: 'antd-navigation',
      stack: 'antd',
      pkg: 'WowUI.AntDesign',
      name: 'Navigation 导航组件 (7)',
      nameEn: 'Navigation (Menu, Tabs, Dropdown, Pagination, Steps)',
      types: ['AntMenu', 'AntTabs', 'AntDropdown', 'AntBreadcrumb', 'AntPagination', 'AntSteps', 'AntAnchor'],
      desc: '支持 InlineCollapsed 的多级 Menu、Line/Card 页签、12 方位自动翻转 Dropdown、智能省略 Pagination 与 Steps。',
      descEn: 'Collapsible multi-level Menu, Line/Card Tabs, 12-placement auto-flip Dropdown, Pagination, Steps, and Anchor.',
      doc: 'docs.html#/components',
      snippet: `<AntTabs ActiveKey={_tab.Value} OnChange={k => _tab.Value = k}>\n  <AntTabPane Key="overview" Tab="概览" />\n  <AntTabPane Key="tokens" Tab="Design Token" />\n</AntTabs>`
    },
    {
      id: 'antd-entry',
      stack: 'antd',
      pkg: 'WowUI.AntDesign',
      name: 'Data Entry 数据录入 (18)',
      nameEn: 'Data Entry (Form, Input, Select, DatePicker, ColorPicker...)',
      types: ['AntForm', 'AntInput', 'AntSelect', 'AntDatePicker', 'AntColorPicker', 'AntSlider', 'AntSwitch', 'AntTransfer', 'AntUpload'],
      desc: '零反射泛型表单校验、全六端剪贴板与 CJK IME 输入框族、HSB/HEX 取色器、自适应滑块与 OS 原生文件上传。',
      descEn: 'Zero-reflection Form validation, ambient Clipboard/IME Inputs, HSB ColorPicker, adaptive Slider, DatePicker, and Upload.',
      doc: 'docs.html#/components',
      snippet: `<AntForm Controller={_form}>\n  <AntFormItem Label="项目名称" Required>\n    <AntInput bind:value={_name} Placeholder="输入应用名..." />\n  </AntFormItem>\n  <AntSlider TrackLengthPx={null} Value={_fps.Value} Min={30} Max={240} />\n</AntForm>`
    },
    {
      id: 'antd-display',
      stack: 'antd',
      pkg: 'WowUI.AntDesign',
      name: 'Data Display 数据展示 (20)',
      nameEn: 'Data Display (Table, Tree, QRCode, Image, Tour, Calendar...)',
      types: ['AntTable', 'AntTree', 'AntQRCode', 'AntImage', 'AntTour', 'AntCalendar', 'AntCard', 'AntStatistic'],
      desc: '万行真虚拟化 AntTable、纯 C# ISO/IEC 18004 矢量二维码、双级磁盘缓存异步解码灯箱 AntImage、EvenOdd 聚光灯 Tour。',
      descEn: 'Virtualized AntTable, pure-C# vector QRCode, 2-tier cached async AntImage lightbox, EvenOdd spotlight Tour, and Tree.',
      doc: 'docs.html#/components',
      snippet: `<AntCard Title="实时发布">\n  <AntQRCode Value="https://joesdu.github.io/wow-ui/" Size={148} />\n  <AntImage Src={_previewUrl.Value} Fit={ImageFit.Cover} />\n</AntCard>`
    },
    {
      id: 'antd-feedback',
      stack: 'antd',
      pkg: 'WowUI.AntDesign',
      name: 'Feedback 反馈与浮层 (11)',
      nameEn: 'Feedback (Modal, Drawer, Message, Notification, Progress...)',
      types: ['AntModal', 'AntDrawer', 'AntMessage', 'AntNotification', 'AntPopconfirm', 'AntProgress', 'AntSkeleton', 'AntResult'],
      desc: '基于 PortalOverlayManager 的多层顶层浮层、四方向抽屉、GPU 矢量圆弧/仪表盘 Progress 与 403/404/500 插画。',
      descEn: 'Portal-backed Modal/Drawer/Message/Notification, GPU vector Circle/Dashboard Progress, Skeleton, and Result.',
      doc: 'docs.html#/components',
      snippet: `<AntProgress Type={AntProgressType.Dashboard} Percent={96} />\n<AntDrawer Open={_open.Value} Placement="right" Title="属性面板" OnClose={Close}>\n  <InspectorBody />\n</AntDrawer>`
    },
    {
      id: 'antd-config',
      stack: 'antd',
      pkg: 'WowUI.AntDesign',
      name: 'ConfigProvider & 57 组 Token',
      nameEn: 'ConfigProvider, App & 57 ComponentTokens',
      types: ['AntConfigProvider', 'AntApp', 'AntAffix', 'SeedTokenPatch', 'ThemeSwitchCoordinator'],
      desc: '嵌套主题作用域、Default/Dark/Compact 算法实时切换、LTR/RTL 方向、多窗口隔离与 57 组源生成 *TokenPatch。',
      descEn: 'Nested theme scopes, Light/Dark/Compact algorithms, LTR/RTL direction, multi-window safety, and 57 *TokenPatch.',
      doc: 'docs.html#/tutorial-07',
      snippet: `var config = new ConfigProvider(new ThemeConfig {\n    Algorithms = [ThemeAlgorithm.Dark, ThemeAlgorithm.Compact],\n    Token = new SeedTokenPatch { ColorPrimary = ColorRgba.FromHex("#1677FF") }\n});`
    },

    // ArcDesign (276 components)
    {
      id: 'arc-core',
      stack: 'arc',
      pkg: 'WowUI.ArcDesign',
      name: 'Arc 基础与现代桌面控件',
      nameEn: 'ArcDesign Core & Top-Layer Portal Popups',
      types: ['ArcWindow', 'ArcButton', 'ArcInput', 'ArcSelect', 'ArcDateTimePicker', 'ArcDialog', 'ArcCommandPalette'],
      desc: '276 个现代 C+D 组件，内置 OKLCH 8 强调色、ArcPopupPortalHost 顶层无遮挡下拉/选择器弹层与 ArcWindow 具名插槽。',
      descEn: '276 modern C+D components with OKLCH 8 accents, top-layer ArcPopupPortalHost popups, and ArcWindow named slots.',
      doc: 'docs.html#/tutorial-08',
      snippet: `builder.UseArcDesign();\n\n<ArcWindow Title="Studio">\n  <ArcButton slot="actions" Variant="primary">Deploy</ArcButton>\n  <ArcCommandPalette Items={_commands} />\n</ArcWindow>`
    },
    {
      id: 'arc-dock',
      stack: 'arc',
      pkg: 'WowUI.ArcDesign',
      name: 'ArcDock & ArcWorkflowCanvas',
      nameEn: 'ArcDock, Workflow Canvas & DataGrid',
      types: ['ArcDock', 'ArcWorkflowCanvas', 'ArcDataGrid', 'ArcPropertyInspector'],
      desc: '原生拖拽停靠工作区、可视化节点连线画布、支持内联编辑的高性能虚拟化 DataGrid 与 IDE 级属性检查器。',
      descEn: 'IDE-grade docking workspace, node workflow canvas, inline-editable virtualized DataGrid, and property inspector.',
      doc: 'docs.html#/tutorial-08',
      snippet: `<ArcWorkflowCanvas Nodes={_nodes.Value} Edges={_edges.Value} OnConnect={HandleConnect} />`
    },
    {
      id: 'arc-editors',
      stack: 'arc',
      pkg: 'WowUI.ArcDesign',
      name: 'Arc EditorsPro、上传与区块',
      nameEn: 'ArcDesign EditorsPro, Native File Upload & UI Blocks',
      types: ['ArcCodeEditor', 'ArcDiffEditor', 'ArcTextarea', 'ArcAvatarUpload', 'ArcFileDropzone', 'ArcKanbanBoard'],
      desc: '多语言原生语法高亮编辑器族、直连系统文件选择器/移动端 SAF 的头像与拖拽上传及即用型页面区块。',
      descEn: 'Syntax-highlighted editors, native OS/mobile SAF AvatarUpload & FileDropzone, Kanban board, and UI blocks.',
      doc: 'docs.html#/tutorial-08',
      snippet: `dotnet run --project samples/WowUI.Demo.ArcGallery`
    },
    {
      id: 'arc-charts',
      stack: 'arc',
      pkg: 'WowUI.ArcDesign',
      name: 'Arc 可视化图表与悬停提示 (25)',
      nameEn: 'ArcDesign Charts & Hover Tooltips (25)',
      types: ['ArcChartHoverTooltipHost', 'ArcLineChart', 'ArcBarChart', 'ArcRadarChart', 'ArcSankeyChart'],
      desc: '全部 25 类基础与高级图表均内置悬停数据提示宿主、滚动画布坐标对齐与 OKLCH 主题联动。',
      descEn: 'All 25 basic & advanced Arc charts with hover region tooltips, scroll-aware hit-testing, and OKLCH theming.',
      doc: 'docs.html#/changelog',
      snippet: `<ArcLineChart Series={_latencySeries} ShowHoverTooltip={true} />`
    },

    // AntDesign.Charts (42 charts)
    {
      id: 'charts-stat',
      stack: 'charts',
      pkg: 'WowUI.AntDesign.Charts',
      name: '统计图表族 (28 类 / 33 具体类)',
      nameEn: 'Statistical Charts (Line, Area, Column, Pie, Radar, Stock...)',
      types: ['LineChart', 'AreaChart', 'ColumnChart', 'PieChart', 'RadarChart', 'StockChart', 'GaugeChart', 'HeatmapChart'],
      desc: '零第三方依赖纯 C# 原生 GPU VectorPath 图表引擎，支持折线、柱状、面积、饼图、雷达、K 线、仪表盘与热力图。',
      descEn: 'Zero-dependency pure C# GPU VectorPath charts: Line, Area, Column, Pie, Radar, Stock, Gauge, and Heatmap.',
      doc: 'docs.html#/components',
      snippet: `builder.UseAntDesignCharts();\n\n<ChartContainer Title="帧耗时趋势">\n  <LineChart Data={_framePoints} Smooth={true} />\n</ChartContainer>`
    },
    {
      id: 'charts-relation',
      stack: 'charts',
      pkg: 'WowUI.AntDesign.Charts',
      name: '关系与流向图 (8 类)',
      nameEn: 'Relational Graphs (Sankey, Chord, RadialTree, Organization...)',
      types: ['SankeyChart', 'ChordChart', 'RadialTreeChart', 'OrganizationGraph', 'FlowAnalysisGraph'],
      desc: '桑基图、和弦图、辐射树、组织架构图与流向分析图，支持图例过滤、点击命中与 ChartThemeToken 自动换肤。',
      descEn: 'Sankey, Chord, RadialTree, Organization, and FlowAnalysis graphs with legend filtering and theme tokens.',
      doc: 'docs.html#/components',
      snippet: `<SankeyChart Nodes={_nodes} Links={_links} />`
    },
    {
      id: 'charts-geo',
      stack: 'charts',
      pkg: 'WowUI.AntDesign.Charts',
      name: 'DotMapChart & ChartContainer',
      nameEn: 'DotMapChart & ChartThemeToken',
      types: ['DotMapChart', 'ChartContainer', 'ChartThemeToken'],
      desc: '地理点图与内置 AntV 10 色盘容器，全六端共享同一 GPU 矢量路径管线。',
      descEn: 'DotMapChart and ChartContainer with AntV 10-color palette across all 6 GPU backends.',
      doc: 'docs.html#/components',
      snippet: `<ChartContainer Title="全球节点"><DotMapChart Points={_regions} /></ChartContainer>`
    },

    // AntDesign.X (16 AI components)
    {
      id: 'x-chat',
      stack: 'ai',
      pkg: 'WowUI.AntDesign.X',
      name: 'RICH AI 对话核心 (XBubble / XSender)',
      nameEn: 'AI Chat Core (XProvider, XBubbleList, XSender, XConversations)',
      types: ['XProvider', 'XBubble', 'XBubbleList', 'XSender', 'XConversations', 'XWelcome', 'XPrompts'],
      desc: '对标 Ant Design X 的原生 GPU AI 界面套件，内置流式消息气泡列表、多会话管理与富文本/附件输入框。',
      descEn: 'Ant Design X native GPU AI chat suite: streaming bubble list, conversation list, welcome prompts, and sender.',
      doc: 'docs.html#/components',
      snippet: `builder.UseAntDesignX();\n\n<XProvider>\n  <XBubbleList Items={_chat.Messages.Value} />\n  <XSender OnSubmit={_chat.SendAsync} />\n</XProvider>`
    },
    {
      id: 'x-reasoning',
      stack: 'ai',
      pkg: 'WowUI.AntDesign.X',
      name: '思维链、来源与工具渲染',
      nameEn: 'Reasoning, Citations & Code/Mermaid Rendering',
      types: ['XThink', 'XThoughtChain', 'XSources', 'XActions', 'XCodeHighlighter', 'XMermaid', 'XAttachments'],
      desc: '专为 Agent 工作流打造的思维链折叠卡片、引用来源徽标、多语言代码高亮与原生 GPU 矢量 Mermaid 图。',
      descEn: 'ThoughtChain, Think cards, Sources, Actions, CodeHighlighter, and native GPU vector XMermaid.',
      doc: 'docs.html#/components',
      snippet: `<XThoughtChain Steps={_agentSteps.Value} />\n<XMermaid Code={_diagramCode.Value} />`
    },
    {
      id: 'x-sdk',
      stack: 'ai',
      pkg: 'WowUI.AntDesign.X',
      name: '零反射流式 SDK (XStream / XAgent)',
      nameEn: 'Zero-Reflection Streaming SDK (XStream, XRequest, XChatController)',
      types: ['XStream', 'XRequest', 'XAgent', 'XChatController'],
      desc: '零反射 SSE / NDJSON 流式解析器与对话控制器，原生适配 Native AOT 与单线程 WASM。',
      descEn: 'Zero-reflection SSE/NDJSON streaming parser and chat controller built for Native AOT & single-threaded WASM.',
      doc: 'docs.html#/components',
      snippet: `await foreach (var chunk in XStream.ReadSseAsync(stream, ct))\n{\n    _builder.Append(chunk.Data);\n}`
    },

    // AntDesign.Mobile (69 components)
    {
      id: 'mobile-ui',
      stack: 'mobile',
      pkg: 'WowUI.AntDesign.Mobile',
      name: '移动端 8 大类组件 (69 组件)',
      nameEn: 'AntDesign.Mobile (69 Components + AdmVirtualList)',
      types: ['AdmNavBar', 'AdmTabBar', 'AdmVirtualList', 'AdmSystemBars', 'AdmSwipeAction', 'AdmPullToRefresh'],
      desc: '零桌面库耦合，内置自适应沉浸状态栏 <AdmSystemBars />、虚拟列表 <AdmVirtualList />、120fps 键盘抬升与原生水滴选字手柄。',
      descEn: 'Decoupled mobile suite with adaptive <AdmSystemBars />, <AdmVirtualList />, 120fps IME lift, and GPU selection handles.',
      doc: 'docs.html#/components',
      snippet: `builder.UseAntDesignMobile();\n\n<AdmSystemBars />\n<AdmNavBar Title="消息" />\n<AdmTabBar Items={_tabs} SafeArea={true} />`
    },
    {
      id: 'mobile-theme',
      stack: 'mobile',
      pkg: 'WowUI.AntDesign.Mobile',
      name: 'AdmConfigProvider & 30 矢量图标',
      nameEn: 'AdmConfigProvider, AdmThemeToken & 30 Mobile Icons',
      types: ['AdmConfigProvider', 'AdmThemeToken', 'AdmThemeRegistry'],
      desc: '移动端独立 Design Token 体系，Android arm64 NativeAOT APK 仅 5.70 MB，并已通过 Android 真机与 iOS Metal 验证。',
      descEn: 'Dedicated mobile Design Token system shipping 5.70 MB Android NativeAOT APKs and iOS Metal AOT apps.',
      doc: 'docs.html#/cross-platform',
      snippet: `dotnet run -c Release --project samples/WowUI.Demo.Mobile`
    },

    // AntDesign.Web3 (12 components)
    {
      id: 'web3-connect',
      stack: 'web3',
      pkg: 'WowUI.AntDesign.Web3',
      name: '多链钱包连接器 (12 主流链 / 9 钱包)',
      nameEn: 'Web3 Connector (12 Chains / 9 Wallets)',
      types: ['Web3ConfigProvider', 'Web3Connector', 'Web3ConnectButton', 'Web3ConnectModal', 'Web3Address'],
      desc: 'UI 与链适配器彻底解耦，内置 EVM / Solana / Bitcoin / TON / Sui / TRON 6 大链族适配器基类与 Mock 适配器。',
      descEn: 'UI decoupled from chain adapters: EVM, Solana, Bitcoin, TON, Sui, and TRON presets + Web3MockAdapter.',
      doc: 'docs.html#/components',
      snippet: `builder.UseAntDesignWeb3();\n\n<Web3ConfigProvider Adapter={_evmAdapter}>\n  <Web3ConnectButton />\n</Web3ConfigProvider>`
    },
    {
      id: 'web3-assets',
      stack: 'web3',
      pkg: 'WowUI.AntDesign.Web3',
      name: 'NFT、代币兑换与支付面板',
      nameEn: 'Web3Swap, CryptoPrice, NftCard & PayPanel',
      types: ['Web3Swap', 'Web3CryptoPrice', 'Web3CryptoInput', 'Web3TokenSelect', 'Web3NftCard', 'Web3PayPanel'],
      desc: 'BigInteger 精确代币格式化、内置 AntQRCode 支付二维码与 NFT 卡片展示，零反射 Native AOT 安全。',
      descEn: 'BigInteger exact token formatting, built-in AntQRCode PayPanel, Swap, and NFT cards—100% Native AOT safe.',
      doc: 'docs.html#/components',
      snippet: `<Web3PayPanel Amount={_amount} Recipient={_addr} ShowQrCode={true} />`
    },

    // LiveMarkdown / Controls / Lucide
    {
      id: 'live-markdown',
      stack: 'core',
      pkg: 'WowUI.LiveMarkdown',
      name: 'LiveMarkdown 流式渲染与编辑器',
      nameEn: 'LiveMarkdown (52x–116x Streaming, LaTeX, 27-Lang Code, GPU Mermaid)',
      types: ['MarkdownRenderer', 'MarkdownEditor', 'ObservableStringBuilder', 'MermaidBlockNode', 'MathBlockNode'],
      desc: '零第三方依赖流式 Markdown 引擎：增量前缀块复用（提速 52x–116x）、27 语言代码高亮、纯 C# LaTeX 与原生 GPU Mermaid。',
      descEn: 'Zero-dependency streaming Markdown (52x–116x faster sync), 27-lang syntax highlight, pure-C# LaTeX, and GPU Mermaid.',
      doc: 'docs.html#/changelog',
      snippet: `<MarkdownRenderer MarkdownBuilder={_streamBuilder} AutoOpenHyperlinks={true} />`
    },
    {
      id: 'lucide-icons',
      stack: 'core',
      pkg: 'WowUI.Lucide.Icons',
      name: 'Lucide v1.94.0 矢量图标 (2,199 + 325 别名)',
      nameEn: 'Lucide v1.94.0 Native GPU Icons (2,199 + 325 Aliases)',
      types: ['LucideHouse', 'LucideSearch', 'LucideSparkles', 'LucideIconRegistry', 'LucideIconToken'],
      desc: '三层按需导入与 Native AOT Tree-Shaking（未用图标零字节），支持 currentColor 继承、双层着色、恒定线宽与 Spin。',
      descEn: 'Three-tier Native AOT tree-shaking (unused icons = 0 bytes), currentColor, dual-layer fills, and Spin animation.',
      doc: 'docs.html#/lucide-icons',
      snippet: `@using WowUI.Lucide.Icons;\n\n<LucideSparkles Size={20} StrokeWidth={1.75f} />\n<LucideRefreshCw Size={18} Spin={true} />`
    },
    {
      id: 'controls-primitives',
      stack: 'core',
      pkg: 'WowUI.Controls',
      name: '核心基础原语与纯 C# DeclarativeUi',
      nameEn: 'Controls Primitives & Pure C# DeclarativeUi',
      types: ['VirtualListHost', 'ScrollViewController', 'PortalOverlayManager', 'TextEditModel', 'VectorPath', 'DeclarativeComponent'],
      desc: '10 万项 Fenwick 树变高虚拟列表（6.59 μs/步进）、多行光标精确命中、顶层 Portal 弹层与零反射纯 C# UI API。',
      descEn: '100k-item Fenwick VirtualList (6.59 μs), multi-line caret hit-testing, top-layer Portal overlays, and DeclarativeUi.',
      doc: 'docs.html#/components',
      snippet: `public sealed class Counter : DeclarativeComponent\n{\n    private readonly Signal<int> _n = new(0);\n    protected override UiNode Build() => Ui.Button(() => _n.Value++, () => $"Count: {_n.Value}");\n}`
    }
  ],

  samples: [
    {
      id: 'demo-quickstart',
      name: 'WowUI.Demo.QuickStart',
      title: '最小一站式桌面应用',
      titleEn: 'Minimal Desktop QuickStart',
      platforms: ['desktop'],
      stack: 'WowUI.Desktop + AntDesign',
      desc: '演示 ASP.NET Core 风格 WowUIDesktopApplication.CreateBuilder、DI 服务注入、.UseAntDesign() 与 --headless / --smoke-test 开关。',
      descEn: 'Minimal WowUIDesktopApplication.CreateBuilder with DI, .UseAntDesign(), and headless/GPU smoke options.',
      cmd: 'dotnet run --project samples/WowUI.Demo.QuickStart',
      tags: ['DI Host', 'AntDesign', '1x GPU Default'],
      doc: 'docs.html#/getting-started'
    },
    {
      id: 'demo-desktop',
      name: 'WowUI.Demo.Desktop',
      title: '双渲染器桌面实验室与 F12 调试器',
      titleEn: 'Dual-Renderer Desktop Lab & F12 DevTools v2',
      platforms: ['desktop', 'devtools'],
      stack: 'WowUI.Desktop + Gpu / Impeller + DevTools',
      desc: '支持 --renderer gpu|impeller 运行时对比、十场景压力测试与内置 F12 DevTools v2（停靠/独立窗口/AI 诊断导出）。',
      descEn: 'Supports --renderer gpu|impeller comparison, ten live lab scenes, and F12 DevTools v2 (docked/windowed/AI export).',
      cmd: 'dotnet run --project samples/WowUI.Demo.Desktop',
      tags: ['F12 DevTools v2', 'Gpu & Impeller', '18.26 MB AOT'],
      doc: 'docs.html#/benchmarks-aot'
    },
    {
      id: 'demo-gallery',
      name: 'WowUI.Demo.Gallery',
      title: 'Ant Design 全生态组件画廊',
      titleEn: 'Full Ant Design Ecosystem Gallery',
      platforms: ['desktop'],
      stack: 'AntDesign + Charts + X + Web3 + Lucide',
      desc: '原生亚 100ms 启动闪屏，同屏交互体验全部 70 核心组件、42 个矢量图表、16 个 AI 组件、12 个 Web3 组件与实时主题编辑器。',
      descEn: 'Sub-100ms native startup splash + interactive gallery of 70 AntD components, 42 Charts, 16 AI X, and 12 Web3 components.',
      cmd: 'dotnet run --project samples/WowUI.Demo.Gallery',
      tags: ['4 Ecosystems', '< 100ms Splash', '13.05 MB AOT'],
      doc: 'docs.html#/components'
    },
    {
      id: 'demo-arcgallery',
      name: 'WowUI.Demo.ArcGallery',
      title: 'Arc Design 276 组件画廊',
      titleEn: 'Arc Design 276-Component Gallery',
      platforms: ['desktop'],
      stack: 'WowUI.ArcDesign',
      desc: '覆盖全部 18 大类 276 个现代 Arc 组件，含顶层无遮挡 Portal 下拉弹层、OKLCH 8 强调色切换与 25 图表悬停提示。',
      descEn: 'All 276 ArcDesign components across 18 categories with top-layer Portal popups, OKLCH accents, and 25 interactive charts.',
      cmd: 'dotnet run --project samples/WowUI.Demo.ArcGallery',
      tags: ['276 Components', 'OKLCH', 'Portal Popups'],
      doc: 'docs.html#/tutorial-08'
    },
    {
      id: 'demo-r3arc',
      name: 'WowUI.Demo.R3Arc',
      title: 'R3 + ArcDesign 响应式实验室',
      titleEn: 'R3 + ArcDesign Reactive Multi-Window Lab',
      platforms: ['desktop', 'devtools'],
      stack: 'WowUI.Reactive.R3 + ArcDesign',
      desc: '零参数交互展示 builder.UseR3() 按窗口隔离帧驱动、流式状态编排、多窗口协同、FPS 切换与 F12 实时调试。',
      descEn: 'Showcases builder.UseR3() per-window frame driver, reactive stream composition, multi-window orchestration, and F12.',
      cmd: 'dotnet run --project samples/WowUI.Demo.R3Arc',
      tags: ['R3 Streams', 'Multi-Window', '0% Idle CPU'],
      doc: 'docs.html#/tutorial-06'
    },
    {
      id: 'demo-hotreload',
      name: 'WowUI.Demo.HotReload',
      title: 'Debug 双路径热重载演示',
      titleEn: 'Dual-Path Hot Reload Demo',
      platforms: ['desktop', 'devtools'],
      stack: 'WowUI.Desktop.DevTools',
      desc: '修改 <style> 走亚 100ms 原地样式热替换（0 节点重建）；修改结构/C# 走 MetadataUpdateHandler 并保留 HotReloadStateBag。',
      descEn: 'Sub-100ms style hot-patch with zero node rebuild + MetadataUpdateHandler remount preserving HotReloadStateBag.',
      cmd: 'dotnet watch --project samples/WowUI.Demo.HotReload',
      tags: ['< 100ms Style Patch', 'StateBag', '5.61 MB AOT'],
      doc: 'docs.html#/tutorial-10'
    },
    {
      id: 'demo-browser',
      name: 'WowUI.Demo.Browser',
      title: 'WebAssembly Skwasm 在线演练场',
      titleEn: 'WebAssembly Skwasm Live Playground',
      platforms: ['wasm'],
      stack: 'WowUI.Browser + Rendering.Web (Skwasm)',
      desc: '单线程 .NET 11 WASM + SkiaSharp WASM 三端响应式工作台，支持桌面/平板/手机视口、RTL、Lucide 图标与拖放。',
      descEn: 'Single-threaded .NET 11 WASM + SkiaSharp WASM responsive workspace with Desktop/Tablet/Phone layouts, RTL & DnD.',
      cmd: 'dotnet run --project samples/WowUI.Demo.Browser -- --playground',
      tags: ['Live Online', 'Zero UI DOM', 'No COOP/COEP'],
      doc: 'docs.html#/playground',
      liveUrl: './playground/'
    },
    {
      id: 'demo-mobile',
      name: 'WowUI.Demo.Mobile',
      title: 'Android & iOS 移动端旗舰演示',
      titleEn: 'Android & iOS NativeAOT Mobile Showcase',
      platforms: ['mobile'],
      stack: 'WowUI.Mobile + AntDesign.Mobile',
      desc: '覆盖自适应沉浸状态栏、backdrop-filter 毛玻璃、GPU 矢量图表、虚拟列表、120fps 软键盘抬升与 Android 5.70 MB NativeAOT APK。',
      descEn: 'Adaptive edge-to-edge system bars, backdrop-filter blur, GPU charts, virtual list, and 5.70 MB Android NativeAOT APK.',
      cmd: 'dotnet run -c Release --project samples/WowUI.Demo.Mobile',
      tags: ['5.70 MB Android AOT', 'iOS Metal AOT', 'Edge-to-Edge'],
      doc: 'docs.html#/cross-platform'
    },
    {
      id: 'notedesk-tutorial',
      name: 'NoteDesk (10-Chapter Tutorial)',
      title: '贯穿 10 章实战教程的笔记工作台',
      titleEn: 'NoteDesk — 10-Chapter Tutorial App',
      platforms: ['desktop', 'devtools'],
      stack: 'AntDesign + R3 + MVVM + Custom Token',
      desc: '从环境自检起步，逐步演进为包含自定义 Design Token、R3/MVVM、SVG 导入、Grid 四阶段布局与 Native AOT 发布的完整应用。',
      descEn: 'Step-by-step workspace evolving from QuickNoteCard to R3/MVVM, custom tokens, Grid layout, and Native AOT.',
      cmd: 'dotnet new wowui-antd -n NoteDesk --fps 120',
      tags: ['10 Chapters', 'R3 + MVVM', 'Step-by-step'],
      doc: 'docs.html#/tutorial-readme'
    }
  ],

  templates: [
    { name: 'wowui-desktop', title: '最小原生 GPU 桌面应用', titleEn: 'Minimal Native GPU Desktop App', pkgs: 'WowUI.Desktop + Desktop.DevTools', desc: '默认 D3D11/Metal/GLES3 1x GPU，内置 DI、日志、--fps 控制与 Release 自动剥离的 F12 开发工具。', descEn: 'Default 1x GPU with DI, logging, --fps presets, and auto-pruned F12 DevTools.' },
    { name: 'wowui-antd', title: '多页 Ant Design 桌面应用', titleEn: 'Multi-Page Ant Design Desktop App', pkgs: 'WowUI.Desktop + AntDesign + Router', desc: '开箱即用的声明式路由、Ant Design 主题系统、双路径热重载与 F12 DevTools v2。', descEn: 'Declarative router, Ant Design theme engine, Hot Reload, and F12 DevTools v2.' },
    { name: 'wowui-arc', title: 'Arc Design 现代桌面应用', titleEn: 'Arc Design Modern Desktop App', pkgs: 'WowUI.Desktop + ArcDesign', desc: '预置 OKLCH 强调色、ArcWindow 具名插槽、顶层 Portal 弹层与紧凑专业工作台主题。', descEn: 'OKLCH accents, ArcWindow slots, top-layer Portal popups, and compact studio theme.' },
    { name: 'wowui-mobile', title: '跨平台移动应用 (Android / iOS)', titleEn: 'Cross-Platform Mobile App', pkgs: 'WowUI.Mobile + AntDesign.Mobile', desc: '零样板 WowUiAndroidActivity / WowUiIosViewController 宿主基类，支持 Android 与 iOS Native AOT。', descEn: 'Zero-boilerplate Android & iOS host base classes ready for Native AOT.' },
    { name: 'wowui-wasm', title: '浏览器 WebGL 2.0 应用 (WASM)', titleEn: 'Browser WebGL 2.0 App (WASM)', pkgs: 'WowUI.Browser + AntDesign', desc: '默认 WebGL 2.0 SDF + Canvas2D 原生系统字体（0 KB 字体下载），支持按需切换 Skwasm。', descEn: 'Default WebGL 2.0 SDF + Canvas2D system fonts (0 KB font download), with optional Skwasm.' }
  ],

  packages: [
    // Tier 1: Umbrella, Core & Reactive (6)
    { id: 'WowUI', tier: 'core', desc: '对标 Avalonia 的一站式跨平台核心聚合包（单包聚合 Core/Reactive/Mvvm/Style/Layout/Controls/Hosting 并自动传递源生成器）', descEn: 'All-in-one platform-neutral umbrella package flowing .wowui, [DesignToken], and MVVM source generators' },
    { id: 'WowUI.Core', tier: 'core', desc: 'NodeArena (SoA)、NodeId、WowComponent、路由事件、DragDrop、SemanticsTree 与 i18n 契约（自根部传递 WowUI.Compiler）', descEn: 'NodeArena (SoA), WowComponent, routed events, DragDrop, SemanticsTree, i18n & transitive WowUI.Compiler' },
    { id: 'WowUI.Reactive', tier: 'core', desc: 'Glitch-Free Push-Pull Signal<T>、Computed<T>、ReactiveEffect、Batch 与按窗口隔离帧调度器', descEn: 'Glitch-Free Push-Pull Signal<T>, Computed<T>, ReactiveEffect, Batch & per-window ReactiveScheduler' },
    { id: 'WowUI.Reactive.R3', tier: 'core', desc: '官方首选流式适配（builder.UseR3()、零分配、空载 0% CPU、Native AOT / 单线程 WASM 优先）', descEn: 'Official primary R3 reactive stream adapter (builder.UseR3(), zero-alloc, Native AOT & WASM first)' },
    { id: 'WowUI.Reactive.Rx', tier: 'core', desc: '官方 System.Reactive (Rx.NET) / ReactiveUI 兼容包与帧调度器', descEn: 'Official System.Reactive (Rx.NET) / ReactiveUI compatibility adapter & frame scheduler' },
    { id: 'WowUI.Mvvm', tier: 'core', desc: 'CommunityToolkit.Mvvm 零反射多段属性路径观察、源生成器透传与异步命令桥接', descEn: 'Zero-reflection multi-segment property path binding & transitive CommunityToolkit.Mvvm analyzer' },
    // Tier 2: Style, Layout & Rendering (6)
    { id: 'WowUI.Style', tier: 'engine', desc: 'AntD 三层 Design Token、CSS-in-C#、135 属性 var()、backdrop-filter、@media 与零分配换肤', descEn: 'Three-tier Design Tokens, CSS-in-C#, 135-property var(), backdrop-filter, @media & zero-alloc theming' },
    { id: 'WowUI.Layout', tier: 'engine', desc: '纯 C# Flexbox L1、CSS Grid L1、Positioned L3、9-slot 测量缓存、RelayoutBoundary 与 RTL 镜像', descEn: 'Pure C# Flexbox L1, CSS Grid L1, Positioned L3, 9-slot measure cache, RelayoutBoundary & RTL' },
    { id: 'WowUI.Rendering.Abstractions', tier: 'engine', desc: '19 类不可变 DisplayList IR、可插拔 IWowUIRenderBackendFactory SPI、6 阶段帧管线与 SimdCodecs', descEn: '19-command immutable DisplayList IR, pluggable IWowUIRenderBackendFactory SPI, 6-stage pipeline & SimdCodecs' },
    { id: 'WowUI.Rendering.Gpu', tier: 'engine', desc: '全六端默认零外部原生库依赖 1x SDF 硬件 GPU 引擎（D3D11+DirectWrite / Metal+CoreText / GLES3 / WebGL2）', descEn: 'Default zero-external-dep 1x SDF GPU engine across D3D11+DirectWrite, Metal+CoreText, GLES3 & WebGL2' },
    { id: 'WowUI.Rendering.Impeller', tier: 'engine', desc: '按需可插拔 Avalonia.NImpeller 原生 GPU 渲染后端（builder.UseImpeller()，Vulkan / Metal / GLES）', descEn: 'Opt-in Avalonia.NImpeller native GPU backend (builder.UseImpeller(), Vulkan / Metal / GLES)' },
    { id: 'WowUI.Rendering.Web', tier: 'engine', desc: '按需可插拔 Skwasm / SkiaSharp WASM 渲染后端（builder.UseSkiaWasm()，严禁桌面应用引用）', descEn: 'Opt-in Skwasm / SkiaSharp WASM backend (builder.UseSkiaWasm(), strictly isolated from desktop AOT)' },
    // Tier 3: Platforms & Hosting (8)
    { id: 'WowUI.Platform.Abstractions', tier: 'platform', desc: '窗口、移动沉浸系统栏、剪贴板、IME、文件对话框、系统托盘与无障碍抽象契约', descEn: 'Window, adaptive mobile system bars, clipboard, IME, file dialogs, tray & accessibility contracts' },
    { id: 'WowUI.Platform.Desktop', tier: 'platform', desc: '纯原生 [LibraryImport] Win32、macOS Cocoa/Metal、Linux Wayland/X11 宿主与原生拖放/文件对话框', descEn: 'Pure native [LibraryImport] Win32, macOS Cocoa & Linux Wayland/X11 host with native DnD & file dialogs' },
    { id: 'WowUI.Platform.Mobile', tier: 'platform', desc: '多目标 (net11.0 / android / ios) 原生宿主基类、120fps 键盘抬升、预测返回与 SAF 文件选择', descEn: 'Multi-target (net11.0 / android / ios) mobile host with 120fps IME lift, predictive back & SAF picker' },
    { id: 'WowUI.Platform.Browser', tier: 'platform', desc: '无条件导出 [JSImport]/[JSExport] 浏览器宿主、Canvas DPR、CJK IME 与增量 ARIA 语义桥', descEn: 'Browser [JSImport]/[JSExport] host, Canvas DPR, CJK IME, file picker & incremental ARIA bridge' },
    { id: 'WowUI.Hosting', tier: 'platform', desc: '跨六端统一 IWowUIBuilder、DI 集成、零反射 i18n 本地化与各 UI 库 .Use*() 扩展契约', descEn: 'Unified 6-platform IWowUIBuilder, DI integration, zero-reflection i18n & design-system .Use*() SPI' },
    { id: 'WowUI.Desktop', tier: 'platform', desc: '桌面一站式宿主包（默认 WowUI.Rendering.Gpu、多窗口管理、原生输入/拖放路由与传递式源生成器）', descEn: 'All-in-one desktop host (default 1x GPU renderer, multi-window manager, native input/DnD & Compiler)' },
    { id: 'WowUI.Mobile', tier: 'platform', desc: '移动端一站式宿主包（自适应系统栏取色、水滴选字手柄、惯性触控物理与传递式源生成器）', descEn: 'All-in-one mobile host (adaptive system bars, GPU selection handles, touch physics & Compiler)' },
    { id: 'WowUI.Browser', tier: 'platform', desc: 'WebAssembly 一站式宿主包（默认 WebGL 2.0 零字体下载渲染、合并 rAF 循环与传递式源生成器）', descEn: 'All-in-one WebAssembly host (default WebGL 2.0 zero-font-download renderer, rAF loop & Compiler)' },
    // Tier 4: Router, Controls & UI Ecosystems (10)
    { id: 'WowUI.Router', tier: 'ui', desc: '零反射静态声明式路由表、参数提取、嵌套 <RouterOutlet /> 与同步/异步导航守卫', descEn: 'Zero-reflection static route table, typed params, nested <RouterOutlet /> & async navigation guards' },
    { id: 'WowUI.Controls', tier: 'ui', desc: '惯性滚动、10 万项虚拟列表、顶层 Portal 浮层、多行光标 IME 文本编辑与纯 C# DeclarativeUi', descEn: 'Physics ScrollView, 100k Fenwick VirtualList, top-layer Portal overlays, IME TextEditModel & DeclarativeUi' },
    { id: 'WowUI.LiveMarkdown', tier: 'ui', desc: '零第三方依赖流式 Markdown（同步提速 52x–116x）、27 语言代码高亮、纯 C# LaTeX 与原生 GPU Mermaid', descEn: 'Zero-dep streaming Markdown (52x–116x faster), 27-lang syntax highlight, pure-C# LaTeX & GPU Mermaid' },
    { id: 'WowUI.AntDesign', tier: 'ui', desc: 'Ant Design v5/v6 完整 70 桌面组件（102 文件）、57 组 ComponentToken 与 86 矢量图标', descEn: 'Full Ant Design v5/v6 desktop suite: 70 components (102 files), 57 ComponentTokens & 86 vector icons' },
    { id: 'WowUI.AntDesign.Mobile', tier: 'ui', desc: '69 个原生移动端组件、AdmSystemBars、AdmVirtualList、30 移动矢量图标与 SafeArea 触控适配', descEn: '69 native mobile components including AdmSystemBars, AdmVirtualList, 30 icons & SafeArea adaptation' },
    { id: 'WowUI.AntDesign.Charts', tier: 'ui', desc: '零依赖原生 GPU VectorPath 图表库（37 族 / 42 个统计与关系图表类）', descEn: 'Zero-dependency pure-C# GPU VectorPath chart suite (37 families / 42 statistical & relational charts)' },
    { id: 'WowUI.AntDesign.X', tier: 'ui', desc: '16 个 RICH AI 对话与 Agent 思维链组件 + 零反射 XStream/XAgent 流式 SDK', descEn: '16 RICH AI chat & reasoning components plus zero-reflection SSE/NDJSON XStream SDK' },
    { id: 'WowUI.AntDesign.Web3', tier: 'ui', desc: '12 个多链 Web3 组件（6 大链族 / 12 链 / 9 钱包预设 + BigInteger 精度）', descEn: '12 multi-chain Web3 components (6 chain families / 12 chains / 9 wallets + exact BigInteger formatting)' },
    { id: 'WowUI.ArcDesign', tier: 'ui', desc: '276 个现代 C+D 组件、OKLCH 8 强调色、顶层 Portal 弹层、Dock / Workflow / EditorsPro / 25 图表', descEn: '276 modern C+D components with OKLCH accents, top-layer Portal popups, Dock, Workflow, EditorsPro & 25 charts' },
    { id: 'WowUI.Lucide.Icons', tier: 'ui', desc: 'Lucide v1.94.0 全部 2,199 原生 GPU 矢量图标 + 325 别名（三层 AOT Tree-Shaking）', descEn: 'All 2,199 Lucide v1.94.0 native GPU vector icons + 325 aliases with 3-tier Native AOT tree-shaking' },
    // Tier 5: Compiler, DevTools & Templates (8)
    { id: 'WowUI.Compiler.Core', tier: 'tooling', desc: '.wowui 词法/语法 AST 解析器、完整 LESS 函数/Mixin 预处理器与编译期 SVG 矢量解析器', descEn: '.wowui lexer/parser AST, compile-time LESS preprocessor & SVG vector path compiler' },
    { id: 'WowUI.Compiler', tier: 'tooling', desc: '自包含 Roslyn 增量源生成器（netstandard2.0，零 lib/ 运行时污染）与 buildTransitive 自动项注入', descEn: 'Self-contained Roslyn incremental source generator (netstandard2.0, zero lib/ DLLs) & buildTransitive props' },
    { id: 'WowUI.Desktop.DevTools', tier: 'tooling', desc: '桌面端开发期 F12 v2 与双路径热重载伴侣包（无需写 Condition，Release 构建与发布自动 0 DLL 剥离）', descEn: 'Desktop Debug F12 v2 & Hot Reload companion package (auto-pruned to 0 dev/compiler DLLs in Release)' },
    { id: 'WowUI.Mobile.DevTools', tier: 'tooling', desc: '移动端开发期远程 Chrome F12 检查器伴侣包（Release 构建与发布自动 0 DLL 剥离）', descEn: 'Mobile Debug remote Chrome F12 companion package (auto-pruned to 0 dev DLLs in Release)' },
    { id: 'WowUI.HotReload', tier: 'tooling', desc: 'Debug 双路径热重载核心（亚 100ms 样式快路径 + MetadataUpdateHandler 状态包）', descEn: 'Debug dual-path Hot Reload engine (sub-100ms style fast-path + MetadataUpdateHandler state bag)' },
    { id: 'WowUI.DevTools.Protocol', tier: 'tooling', desc: 'F12 调试器源生成 JSON 协议与 WebSocket 远程检查器契约', descEn: 'Source-generated Native AOT JSON DTOs & WebSocket protocol contracts for F12 DevTools' },
    { id: 'WowUI.DevTools', tier: 'tooling', desc: 'F12 DevTools v2 工作台（停靠/独立窗口/远程浏览器、@param & Signal 实时编辑与 AI Changes 导出）', descEn: 'F12 DevTools v2 workbench (docked/windowed/remote, live @param & Signal editing, AI Changes Markdown export)' },
    { id: 'WowUI.Templates', tier: 'tooling', desc: '5 套官方 dotnet new 项目脚手架模板（desktop / antd / arc / mobile / wasm，锁步版本 v0.2.2）', descEn: '5 official dotnet new project templates (desktop / antd / arc / mobile / wasm) locked to v0.2.2' },
    { id: 'WowUI.Reporting', tier: 'ui', desc: 'Standalone Native-AOT banded reporting engine, zero-reflection expression evaluator, multi-format PDF/XLSX/HTML/CSV/PNG exporter, ReportViewer, and visual ReportDesigner for WowUI.', descEn: 'Standalone Native-AOT banded reporting engine, zero-reflection expression evaluator, multi-format PDF/XLSX/HTML/CSV/PNG exporter, ReportViewer, and visual ReportDesigner for WowUI.' }
  ],

  quickSearch: [
    { type: 'component', group: '组件生态', groupEn: 'Components', title: 'WowUI.AntDesign (70 组件 / 57 Token)', titleEn: 'WowUI.AntDesign (70 Components)', desc: 'AntButton, AntTable, AntForm, AntQRCode, AntImage, AntTour, AntWindowTitleBar...', descEn: 'Full Ant Design desktop suite with 57 source-generated ComponentTokens', url: 'components.html#antd', keywords: 'antd antdesign button table form qrcode image tour modal drawer' },
    { type: 'component', group: '组件生态', groupEn: 'Components', title: 'WowUI.ArcDesign (276 组件)', titleEn: 'WowUI.ArcDesign (276 Components)', desc: 'OKLCH 强调色、ArcWindow、顶层 Portal 弹层、ArcDock、ArcWorkflowCanvas、ArcDataGrid 与 25 图表', descEn: 'Modern C+D suite with OKLCH accents, Portal popups, Dock, Workflow, DataGrid, and 25 charts', url: 'components.html#arc', keywords: 'arcdesign arc dock workflow datagrid oklch portal' },
    { type: 'component', group: '组件生态', groupEn: 'Components', title: 'WowUI.LiveMarkdown (流式 Markdown / Mermaid / LaTeX)', titleEn: 'WowUI.LiveMarkdown', desc: '流式同步提速 52x–116x、27 语言代码高亮、纯 C# LaTeX 与原生 GPU Mermaid', descEn: '52x–116x faster streaming Markdown, 27-lang highlight, pure C# LaTeX, and GPU Mermaid', url: 'components.html#core', keywords: 'markdown livemarkdown mermaid latex syntax highlighter' },
    { type: 'component', group: '组件生态', groupEn: 'Components', title: 'WowUI.Lucide.Icons (2,199 矢量图标)', titleEn: 'WowUI.Lucide.Icons (2,199 Icons)', desc: 'Lucide v1.94.0 全部原生 GPU 图标 + 325 别名，三层 Native AOT Tree-Shaking', descEn: '2,199 native GPU vector icons + 325 aliases with AOT tree-shaking', url: 'docs.html#/lucide-icons', keywords: 'lucide icons svg vector path' },
    { type: 'component', group: '组件生态', groupEn: 'Components', title: 'WowUI.AntDesign.Charts (42 矢量图表)', titleEn: 'WowUI.AntDesign.Charts (42 Charts)', desc: '折线、面积、柱状、饼图、K 线、桑基、和弦、点图等纯 C# GPU 图表', descEn: '42 pure C# GPU VectorPath statistical & relational charts', url: 'components.html#charts', keywords: 'charts sankey line bar pie heatmap stock' },
    { type: 'component', group: '组件生态', groupEn: 'Components', title: 'WowUI.AntDesign.X (16 AI 组件 + XStream)', titleEn: 'WowUI.AntDesign.X (16 AI Components)', desc: 'XBubbleList、XSender、XThoughtChain、XMermaid 与零反射 SSE 流式 SDK', descEn: 'RICH AI chat & reasoning components plus zero-reflection SSE streaming SDK', url: 'components.html#ai', keywords: 'ai chat xbubble xsender xthoughtchain xstream' }
  ]
};
