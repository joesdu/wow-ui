/* ==========================================================================
   WowUI Structured Catalog Data (100% factual from G:\wow-ui repo v0.1.1)
   Powers components.html, samples.html, ecosystem.html, tour.html & ⌘K search
   ========================================================================== */

window.WOWUI_CATALOG = {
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
      desc: '零反射泛型表单校验、内置剪贴板与 CJK IME 的输入框族、HSB/HEX 取色器、自适应滑块与 OS 原生文件上传。',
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
      desc: '万行真虚拟化 AntTable、纯 C# ISO/IEC 18004 矢量二维码、异步解码灯箱 AntImage、EvenOdd 聚光灯引导 Tour。',
      descEn: 'Virtualized AntTable, pure-C# vector QRCode, async-decoded AntImage lightbox, EvenOdd spotlight Tour, and Tree.',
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
      desc: '基于 PortalOverlayManager 的多层浮层、四方向抽屉、GPU 矢量圆弧/仪表盘 Progress 与 403/404/500 插画。',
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
      desc: '嵌套主题作用域、Default/Dark/Compact 算法实时切换、LTR/RTL 方向、多语言与 57 组源生成 *TokenPatch。',
      descEn: 'Nested theme scopes, Light/Dark/Compact algorithms, LTR/RTL direction, locales, and 57 source-generated *TokenPatch.',
      doc: 'docs.html#/tutorial-07',
      snippet: `var config = new ConfigProvider(new ThemeConfig {\n    Algorithms = [ThemeAlgorithm.Dark, ThemeAlgorithm.Compact],\n    Token = new SeedTokenPatch { ColorPrimary = ColorRgba.FromHex("#1677FF") }\n});`
    },

    // ArcDesign (276 components)
    {
      id: 'arc-core',
      stack: 'arc',
      pkg: 'WowUI.ArcDesign',
      name: 'Arc 基础与现代桌面控件',
      nameEn: 'ArcDesign Core & Modern Desktop Controls',
      types: ['ArcWindow', 'ArcButton', 'ArcInput', 'ArcSelect', 'ArcTabs', 'ArcDialog', 'ArcCommandPalette'],
      desc: '276 个现代 C+D 组件，内置 OKLCH 8 强调色、毛玻璃层级表面、紧凑密度与跨程序集具名插槽（leading/toolbar/statusbar）。',
      descEn: '276 modern C+D components with OKLCH 8 accents, refined dark/light surfaces, and ArcWindow named slots.',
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
      desc: '原生拖拽停靠工作区、可视化节点连线画布、高性能虚拟化 DataGrid 与 IDE 级属性检查器，均接入系统级 Drag & Drop。',
      descEn: 'IDE-grade docking workspace, node workflow canvas, virtualized DataGrid, and property inspector with OS Drag & Drop.',
      doc: 'docs.html#/tutorial-08',
      snippet: `<ArcWorkflowCanvas Nodes={_nodes.Value} Edges={_edges.Value} OnConnect={HandleConnect} />`
    },
    {
      id: 'arc-editors',
      stack: 'arc',
      pkg: 'WowUI.ArcDesign',
      name: 'Arc EditorsPro & Blocks',
      nameEn: 'ArcDesign EditorsPro, AI & UI Blocks',
      types: ['ArcCodeEditor', 'ArcDiffViewer', 'ArcMarkdownEditor', 'ArcKanbanBoard'],
      desc: '面向专业生产力工具的高级编辑器族、差异对比视图、看板与即用型页面区块（Blocks）。',
      descEn: 'Productivity editors, diff viewer, Kanban board, and ready-made application UI blocks.',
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
      desc: '地理点图与内置 AntV 10 色盘容器，桌面与 WASM 共享同一 GPU 矢量路径管线。',
      descEn: 'DotMapChart and ChartContainer with AntV 10-color palette across native GPU and Skwasm.',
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
      desc: '专为 Agent 工作流打造的思维链折叠卡片、引用来源徽标、17 语言代码高亮与原生 GPU 矢量 Mermaid 图。',
      descEn: 'ThoughtChain, Think cards, Sources, Actions, 17-language CodeHighlighter, and native GPU vector XMermaid.',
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
      name: '移动端 8 大类组件 (69 组件 / 84 类)',
      nameEn: 'AntDesign.Mobile (69 Components / 84 Classes)',
      types: ['AdmNavBar', 'AdmTabBar', 'AdmActionSheet', 'AdmSwipeAction', 'AdmPullToRefresh', 'AdmSafeArea'],
      desc: '零桌面库耦合（仅依赖 WowUI.Controls），44–52dp 触控热区、SafeArea 刘海/底部安全区与原生惯性滚动。',
      descEn: 'Decoupled from desktop AntD (depends only on WowUI.Controls) with 44–52dp touch targets, SafeArea, and inertia.',
      doc: 'docs.html#/components',
      snippet: `builder.UseAntDesignMobile();\n\n<AdmNavBar Title="消息" />\n<AdmTabBar Items={_tabs} SafeArea={true} />`
    },
    {
      id: 'mobile-theme',
      stack: 'mobile',
      pkg: 'WowUI.AntDesign.Mobile',
      name: 'AdmConfigProvider & 30 矢量图标',
      nameEn: 'AdmConfigProvider, AdmThemeToken & 30 Mobile Icons',
      types: ['AdmConfigProvider', 'AdmThemeToken', 'AdmThemeRegistry'],
      desc: '移动端独立 Design Token 体系，支持 Android 16 Vulkan/GLES 与 iOS 27 Metal 实机渲染。',
      descEn: 'Dedicated mobile Design Token system validated on Android 16 (Vulkan/GLES) and iOS 27 (Metal).',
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
      nameEn: 'LiveMarkdown (Streaming, LaTeX, 17-Lang Code, GPU Mermaid)',
      types: ['MarkdownRenderer', 'MarkdownEditor', 'ObservableStringBuilder', 'MermaidBlockNode', 'MathBlockNode'],
      desc: '零第三方依赖流式 Markdown 引擎：增量前缀块复用、17 语言 16 主题代码高亮、纯 C# LaTeX 数学与原生 GPU Mermaid。',
      descEn: 'Zero-dependency streaming Markdown: incremental prefix reuse, 17-lang syntax highlight, pure-C# LaTeX, and GPU Mermaid.',
      doc: 'docs.html#/changelog',
      snippet: `<MarkdownRenderer MarkdownBuilder={_streamBuilder} StreamingRevealMode={true} />`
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
      desc: '10 万项 Fenwick 树变高虚拟列表（6.59 μs/步进）、三平台物理惯性滚动、12 方位 Portal 弹层与零反射纯 C# UI API。',
      descEn: '100k-item Fenwick VirtualList (6.59 μs), physics ScrollView, 12-placement Portal overlays, and pure-C# DeclarativeUi.',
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
      tags: ['DI Host', 'AntDesign', '14.08 MB AOT'],
      doc: 'docs.html#/getting-started'
    },
    {
      id: 'demo-desktop',
      name: 'WowUI.Demo.Desktop',
      title: '桌面性能实验室与 F12 调试器',
      titleEn: 'Desktop Lab & In-App F12 DevTools',
      platforms: ['desktop', 'devtools'],
      stack: 'WowUI.Desktop + DevTools',
      desc: '集成十场景实时切换栏、阴影/渐变/排版/图片/拖拽压力测试与内置 Chrome F12 级原生调试面板（按 F12 打开）。',
      descEn: 'Ten live lab scenes (shadows, gradients, typography, drag-drop) plus built-in Chrome-F12 native GPU DevTools.',
      cmd: 'dotnet run --project samples/WowUI.Demo.Desktop',
      tags: ['F12 DevTools', 'DualThread GPU', '16.45 MB AOT'],
      doc: 'docs.html#/benchmarks-aot'
    },
    {
      id: 'demo-gallery',
      name: 'WowUI.Demo.Gallery',
      title: 'Ant Design 全生态组件画廊',
      titleEn: 'Full Ant Design Ecosystem Gallery',
      platforms: ['desktop'],
      stack: 'AntDesign + Charts + X + Web3 + Lucide',
      desc: '同屏交互体验全部 70 核心组件（102 文件）、42 个矢量图表、16 个 AI 组件、12 个 Web3 组件、Lucide 图标与实时主题编辑器。',
      descEn: 'Interactive gallery of all 70 AntD components, 42 Charts, 16 AI X components, 12 Web3 components, and live theme editor.',
      cmd: 'dotnet run --project samples/WowUI.Demo.Gallery',
      tags: ['4 Ecosystems', 'Light/Dark/Compact', '18.85 MB AOT'],
      doc: 'docs.html#/components'
    },
    {
      id: 'demo-arcgallery',
      name: 'WowUI.Demo.ArcGallery',
      title: 'Arc Design 276 组件画廊',
      titleEn: 'Arc Design 276-Component Gallery',
      platforms: ['desktop'],
      stack: 'WowUI.ArcDesign',
      desc: '覆盖全部 18 大类 276 个现代 Arc 组件，含实时搜索、OKLCH 8 强调色切换、25 图表悬停提示与交互日志面板。',
      descEn: 'All 276 ArcDesign components across 18 categories with live search, OKLCH accents, and 25 interactive charts.',
      cmd: 'dotnet run --project samples/WowUI.Demo.ArcGallery',
      tags: ['276 Components', 'OKLCH', 'Dock & Workflow'],
      doc: 'docs.html#/tutorial-08'
    },
    {
      id: 'demo-hotreload',
      name: 'WowUI.Demo.HotReload',
      title: 'Debug 双路径热重载演示',
      titleEn: 'Dual-Path Hot Reload Demo',
      platforms: ['desktop', 'devtools'],
      stack: 'WowUI.HotReload',
      desc: '修改 <style> 走亚 100ms 原地样式热替换（0 节点重建）；修改结构/C# 走 MetadataUpdateHandler 并保留 HotReloadStateBag。',
      descEn: 'Sub-100ms style hot-patch with zero node rebuild + MetadataUpdateHandler remount preserving HotReloadStateBag.',
      cmd: 'dotnet watch --project samples/WowUI.Demo.HotReload',
      tags: ['< 100ms Style Patch', 'StateBag', '0 B in Release'],
      doc: 'docs.html#/tutorial-10'
    },
    {
      id: 'demo-browser',
      name: 'WowUI.Demo.Browser',
      title: 'WebAssembly Skwasm 在线演练场',
      titleEn: 'WebAssembly Skwasm Live Playground',
      platforms: ['wasm'],
      stack: 'WowUI.Browser + Rendering.Web (Skwasm)',
      desc: '单线程 .NET 11 WASM + SkiaSharp WASM 渲染真实画布，支持 Light/Dark、en/zh/ar-SA (RTL)、20 个 Lucide 图标、拖放与 F12 盒模型。',
      descEn: 'Single-threaded .NET 11 WASM + SkiaSharp WASM canvas featuring theming, RTL switching, Lucide icons, DnD, and F12 overlay.',
      cmd: 'dotnet run --project samples/WowUI.Demo.Browser -- --playground',
      tags: ['Live Online', 'Zero UI DOM', 'No COOP/COEP'],
      doc: 'docs.html#/playground',
      liveUrl: './playground/'
    },
    {
      id: 'demo-mobile',
      name: 'WowUI.Demo.Mobile',
      title: 'Android & iOS 移动端演示',
      titleEn: 'Android & iOS Mobile Showcase',
      platforms: ['mobile'],
      stack: 'WowUI.Mobile + AntDesign.Mobile',
      desc: '纯原生 SurfaceView / CAMetalLayer 宿主与 AntDesign.Mobile 独立组件库，支持无头桌面冒烟、Android 16 APK 与 iOS 27 Metal。',
      descEn: 'Native SurfaceView & CAMetalLayer host with AntDesign.Mobile; verified on Android 16 and iOS 27 Simulator.',
      cmd: 'dotnet run -c Release --project samples/WowUI.Demo.Mobile',
      tags: ['Android Vulkan/GLES', 'iOS Metal AOT', 'SafeArea'],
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
    { name: 'wowui-desktop', title: '最小原生 GPU 桌面应用', titleEn: 'Minimal Native GPU Desktop App', pkgs: 'WowUI.Desktop', desc: '内置 DI、配置、日志与 --fps 帧率控制预设（vsync / 60 / 120 / 144 / uncapped）。', descEn: 'Includes DI, config, logging, and --fps frame rate presets.' },
    { name: 'wowui-antd', title: '多页 Ant Design 桌面应用', titleEn: 'Multi-Page Ant Design Desktop App', pkgs: 'WowUI.Desktop + AntDesign + Router', desc: '开箱即用的声明式路由、Ant Design 主题系统、热重载与 F12 调试器。', descEn: 'Declarative router, Ant Design theme engine, Hot Reload, and F12 DevTools.' },
    { name: 'wowui-arc', title: 'Arc Design 现代桌面应用', titleEn: 'Arc Design Modern Desktop App', pkgs: 'WowUI.Desktop + ArcDesign', desc: '预置 OKLCH 强调色、ArcWindow 具名插槽与紧凑专业工作台主题。', descEn: 'OKLCH accents, ArcWindow slots, and compact studio theme.' },
    { name: 'wowui-mobile', title: '跨平台移动应用 (Android / iOS)', titleEn: 'Cross-Platform Mobile App', pkgs: 'WowUI.Mobile + AntDesign.Mobile', desc: '面向 Android Vulkan/GLES 与 iOS Metal 强制 Native AOT 的移动端工程。', descEn: 'Configured for Android Vulkan/GLES and iOS Metal AOT targets.' },
    { name: 'wowui-wasm', title: '浏览器 Skwasm 应用 (WASM)', titleEn: 'Browser Skwasm App (WASM)', pkgs: 'WowUI.Browser + AntDesign', desc: '单线程 WebAssembly + SkiaSharp WASM 画布应用，零业务 HTML DOM。', descEn: 'Single-threaded WebAssembly + Skwasm canvas app with zero UI DOM.' }
  ],

  packages: [
    // Tier 1: Core & Reactive (5)
    { id: 'WowUI.Core', tier: 'core', desc: 'NodeArena (SoA)、NodeId、WowComponent、路由事件、DragDrop、SemanticsTree 与 i18n 契约' },
    { id: 'WowUI.Reactive', tier: 'core', desc: 'Glitch-Free Push-Pull Signal<T>、Computed<T>、ReactiveEffect、Batch 与帧调度器' },
    { id: 'WowUI.Reactive.R3', tier: 'core', desc: '官方首选流式适配（零分配、Native AOT / 单线程 WASM 优先，WowUiR3FrameProvider）' },
    { id: 'WowUI.Reactive.Rx', tier: 'core', desc: '官方 System.Reactive (Rx.NET) / ReactiveUI 兼容包与帧调度器' },
    { id: 'WowUI.Mvvm', tier: 'core', desc: 'CommunityToolkit.Mvvm 零反射多段属性路径观察与异步命令桥接' },
    // Tier 2: Style & Layout (2)
    { id: 'WowUI.Style', tier: 'engine', desc: 'AntD 三层 Design Token、FastColor、CSS-in-C#、位掩码选择器、动画引擎与 RTL' },
    { id: 'WowUI.Layout', tier: 'engine', desc: '纯 C# Flexbox L1、CSS Grid L1、Positioned L3、9-slot 测量缓存与 RelayoutBoundary' },
    // Tier 3: Rendering (3)
    { id: 'WowUI.Rendering.Abstractions', tier: 'engine', desc: '18 类不可变 DisplayList IR、6 阶段帧渲染管线、RepaintBoundary 与 SimdCodecs 解码' },
    { id: 'WowUI.Rendering.Impeller', tier: 'engine', desc: 'Avalonia.NImpeller 原生 GPU 渲染后端（Vulkan / Metal / GLES，预编译 AOT 着色器）' },
    { id: 'WowUI.Rendering.Web', tier: 'engine', desc: 'Skwasm / SkiaSharp WASM 渲染后端与 WebGPU v2 二进制编解码（严禁桌面引用）' },
    // Tier 4: Platforms & Hosting (8)
    { id: 'WowUI.Platform.Abstractions', tier: 'platform', desc: '窗口、剪贴板、IME、文件对话框、系统托盘与无障碍抽象契约' },
    { id: 'WowUI.Platform.Desktop', tier: 'platform', desc: '纯原生 [LibraryImport] Win32、macOS Cocoa/Metal、Linux Wayland/X11 宿主' },
    { id: 'WowUI.Platform.Mobile', tier: 'platform', desc: 'Android SurfaceView/Choreographer 与 iOS UIView/CAMetalLayer/CADisplayLink 宿主' },
    { id: 'WowUI.Platform.Browser', tier: 'platform', desc: '浏览器 [JSImport]/[JSExport] 宿主、Canvas DPR、CJK IME 与 ARIA 语义桥' },
    { id: 'WowUI.Hosting', tier: 'platform', desc: '跨六端统一 IWowUIBuilder、DI 集成与各 UI 库 .Use*() 扩展契约' },
    { id: 'WowUI.Desktop', tier: 'platform', desc: '桌面一站式宿主包（含通用主机、原生窗口、Impeller、F12/热重载与传递式 Compiler）' },
    { id: 'WowUI.Mobile', tier: 'platform', desc: '移动端一站式宿主包（自动传递 WowUI.Compiler）' },
    { id: 'WowUI.Browser', tier: 'platform', desc: 'WebAssembly 一站式宿主包（自动传递 WowUI.Compiler）' },
    // Tier 5: Router & Controls & UI Ecosystems (11)
    { id: 'WowUI.Router', tier: 'ui', desc: '零反射静态声明式路由表、参数提取、嵌套 <RouterOutlet /> 与异步导航守卫' },
    { id: 'WowUI.Controls', tier: 'ui', desc: '惯性滚动、10 万项虚拟列表、12 方位 Portal 浮层、IME 文本编辑与纯 C# DeclarativeUi' },
    { id: 'WowUI.LiveMarkdown', tier: 'ui', desc: '零第三方依赖流式 Markdown/LaTeX/17 语言代码高亮/原生 GPU Mermaid 渲染与编辑器' },
    { id: 'WowUI.AntDesign', tier: 'ui', desc: 'Ant Design v5/v6 完整 70 桌面组件（102 文件）、57 组 ComponentToken 与 86 矢量图标' },
    { id: 'WowUI.AntDesign.Mobile', tier: 'ui', desc: '69 个原生移动端组件（84 类）、30 移动矢量图标与 SafeArea 触控适配' },
    { id: 'WowUI.AntDesign.Charts', tier: 'ui', desc: '零依赖原生 GPU VectorPath 图表库（37 族 / 42 个统计与关系图表类）' },
    { id: 'WowUI.AntDesign.X', tier: 'ui', desc: '16 个 RICH AI 对话与 Agent 思维链组件 + 零反射 XStream/XAgent 流式 SDK' },
    { id: 'WowUI.AntDesign.Web3', tier: 'ui', desc: '12 个多链 Web3 组件（6 大链族 / 12 链 / 9 钱包预设 + BigInteger 精度）' },
    { id: 'WowUI.ArcDesign', tier: 'ui', desc: '276 个现代 C+D 组件、OKLCH 8 强调色、Dock / Workflow / EditorsPro / 25 图表' },
    { id: 'WowUI.Lucide.Icons', tier: 'ui', desc: 'Lucide v1.94.0 全部 2,199 原生 GPU 矢量图标 + 325 别名（三层 AOT Tree-Shaking）' },
    // Tier 6: Compiler & DevTools & Templates (6 -> total 34!)
    { id: 'WowUI.Compiler.Core', tier: 'tooling', desc: '.wowui 词法/语法 AST 解析器、LESS 预处理器与编译期 SVG 矢量解析器' },
    { id: 'WowUI.Compiler', tier: 'tooling', desc: 'Roslyn 增量源生成器（netstandard2.0）与 buildTransitive 自动项注入' },
    { id: 'WowUI.HotReload', tier: 'tooling', desc: 'Debug 双路径热重载（亚 100ms 样式快路径 + MetadataUpdateHandler 状态包）' },
    { id: 'WowUI.DevTools.Protocol', tier: 'tooling', desc: 'F12 调试器源生成 JSON 协议与 WebSocket 远程检查器契约' },
    { id: 'WowUI.DevTools', tier: 'tooling', desc: '原生 GPU 应用内 F12 面板 + 远程浏览器 F12 工作区（Release 自动零字节裁剪）' },
    { id: 'WowUI.Templates', tier: 'tooling', desc: '5 套官方 dotnet new 项目脚手架模板（desktop / antd / arc / mobile / wasm）' }
  ],

  quickSearch: [
    { type: 'component', group: '组件生态', groupEn: 'Components', title: 'WowUI.AntDesign (70 组件 / 57 Token)', titleEn: 'WowUI.AntDesign (70 Components)', desc: 'AntButton, AntTable, AntForm, AntQRCode, AntImage, AntTour, AntWindowTitleBar...', descEn: 'Full Ant Design desktop suite with 57 source-generated ComponentTokens', url: 'components.html#antd', keywords: 'antd antdesign button table form qrcode image tour modal drawer' },
    { type: 'component', group: '组件生态', groupEn: 'Components', title: 'WowUI.ArcDesign (276 组件)', titleEn: 'WowUI.ArcDesign (276 Components)', desc: 'OKLCH 强调色、ArcWindow、ArcDock、ArcWorkflowCanvas、ArcDataGrid 与 25 图表', descEn: 'Modern C+D suite with OKLCH accents, Dock, Workflow, DataGrid, and 25 charts', url: 'components.html#arc', keywords: 'arcdesign arc dock workflow datagrid oklch' },
    { type: 'component', group: '组件生态', groupEn: 'Components', title: 'WowUI.LiveMarkdown (流式 Markdown / Mermaid / LaTeX)', titleEn: 'WowUI.LiveMarkdown', desc: '零第三方依赖流式 Markdown、17 语言代码高亮、纯 C# LaTeX 与原生 GPU Mermaid', descEn: 'Streaming Markdown, 17-lang highlight, pure C# LaTeX, and GPU Mermaid', url: 'components.html#core', keywords: 'markdown livemarkdown mermaid latex syntax highlighter' },
    { type: 'component', group: '组件生态', groupEn: 'Components', title: 'WowUI.Lucide.Icons (2,199 矢量图标)', titleEn: 'WowUI.Lucide.Icons (2,199 Icons)', desc: 'Lucide v1.94.0 全部原生 GPU 图标 + 325 别名，三层 Native AOT Tree-Shaking', descEn: '2,199 native GPU vector icons + 325 aliases with AOT tree-shaking', url: 'docs.html#/lucide-icons', keywords: 'lucide icons svg vector path' },
    { type: 'component', group: '组件生态', groupEn: 'Components', title: 'WowUI.AntDesign.Charts (42 矢量图表)', titleEn: 'WowUI.AntDesign.Charts (42 Charts)', desc: '折线、面积、柱状、饼图、K 线、桑基、和弦、点图等纯 C# GPU 图表', descEn: '42 pure C# GPU VectorPath statistical & relational charts', url: 'components.html#charts', keywords: 'charts sankey line bar pie heatmap stock' },
    { type: 'component', group: '组件生态', groupEn: 'Components', title: 'WowUI.AntDesign.X (16 AI 组件 + XStream)', titleEn: 'WowUI.AntDesign.X (16 AI Components)', desc: 'XBubbleList、XSender、XThoughtChain、XMermaid 与零反射 SSE 流式 SDK', descEn: 'RICH AI chat & reasoning components plus zero-reflection SSE streaming SDK', url: 'components.html#ai', keywords: 'ai chat xbubble xsender xthoughtchain xstream' }
  ]
};
