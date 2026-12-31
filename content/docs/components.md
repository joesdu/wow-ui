# WowUI 组件库与 Design Token 目录（Components & Tokens）

本文档汇总 WowUI 的三层控件与图标体系：

1. **基础原语层（`WowUI.Controls`）**：滚动物理、虚拟化列表、弹层定位、Portal 浮层管理、文本编辑状态机与纯 C# 声明式构建 API。
2. **完整 Ant Design v5/v6 组件库（`WowUI.AntDesign`）**：全面覆盖 [ant.design/components/overview](https://ant.design/components/overview) 全部 **7 大分类 72 个组件**（共 **104 组 `.wowui` + `.wowui.cs` 单文件与代码后置组件**，含跨平台无边框标题栏 `AntWindowTitleBar`、一维码/DataMatrix `AntBarcode` 与扫码输入 `AntBarcodeScannerInput`、**57 组 `[DesignToken]` 组件 Token** 及源生成 `*TokenPatch`、86 个内置原生 GPU 矢量图标与纯 C# ISO/IEC 18004 QRCode 编码器）。
3. **官方 Lucide 原生 GPU 矢量图标库（`WowUI.Lucide.Icons`）**：同步上游 Lucide **`v1.94.0`** 全部 **2,199 个矢量图标**与 **325 个官方别名**，与 `WowUI.AntDesign` 解耦、零反射、三层按需 Native AOT Tree-Shaking，完整指南见 [docs/LUCIDE_ICONS.md](LUCIDE_ICONS.md)。

---

## 1. 基础原语层（`WowUI.Controls`）

| 原语 | 核心类型 | 能力说明 |
| :--- | :--- | :--- |
| **惯性滚动** | `ScrollViewController`、`ScrollViewComponent`、`ScrollPhysicsProfile` | 支持 `DesktopSmooth` / `IosRubberBand` / `AndroidClamped` 三套物理滚动与可控时钟零分配 `Advance(deltaMs)` |
| **虚拟列表** | `VirtualListHost<TItem, TKey>`、`VirtualListEngine` | 直接接入 `NodeArena` + `FlexLayoutEngine` + `KeyedListReconciler`，支持定高 $O(1)$ 与变高 Fenwick 树 $O(\log N)$ |
| **弹层定位** | `OverlayPositioner`、`OverlayPlacement` | 零分配计算 12 方位弹层位置，支持 `AutoFlip` / `AutoShift` 与箭头锚点 |
| **Portal 浮层栈** | `PortalOverlayManager`、`OverlayOptions`、`OverlayEntry` | 基于 `RepaintBoundary` + `PositionType.Fixed` 管理多层弹窗/抽屉/下拉/提示、遮罩分流、Esc 与焦点恢复 |
| **文本编辑引擎** | `TextEditModel` | 基于 UAX #29 字素簇边界的光标/选区/词导航、Undo/Redo、剪贴板与 IMM32 IME 内联预编辑 |
| **原生 GPU 矢量路径** | `VectorPath`、`SvgPathParser`、`VectorPathLayer`、`VectorPathTable` | 零依赖解析全部 20 条 W3C SVG Path 命令（含椭圆弧转三次贝塞尔）、`currentColor` 继承、NImpeller `ImpellerPath` 与 Skwasm `SKPath` 缓存及 WebGPU v2 二进制编解码 |
| **纯 C# 声明式 UI** | `Ui`、`DeclarativeComponent` | 与 `.wowui` 编译器能力对等的零反射 C# 链式声明式 API |

---

## 2. 主题系统、代码后置与统一注册表

- **文件组织**：全部 104 个 Ant Design 组件均采用新一代 C+D `@component` 语法（`AntXxx.wowui`：`@component Name(...) { return (...); }` + `<style scoped lang="less" token="...">`）配合同名代码后置 `AntXxx.wowui.cs`（`partial class`，承接事件、状态机、键盘导航与 `ScopedState<T>` 多窗口调度器安全状态）编写，由 `WowUiSourceGenerator` 在编译期零反射生成，Native AOT **0 个 IL 警告**。
- **`AntConfigProvider` + `ConfigProvider`**：支持嵌套主题作用域、实时切换 Light / Dark / Compact 算法、自定义品牌色、组件级 `*TokenPatch` 覆写，以及 `ComponentSize` / `ComponentDisabled` / `Direction` (LTR/RTL) / `AntLocale`（内置 `EnUS` / `ZhCN`）环境级联。
- **`AntdFullThemeRegistry.RegisterAllComponents(coordinator, config)`**：一键向 `ThemeSwitchCoordinator` 注册全部 70+ 组件作用域样式表，维持按已挂载类型 $O(K)$ 零分配主题切换。

---

## 3. Ant Design 完整 72 组件目录（104 组 `.wowui` + `.wowui.cs`）

### 3.1 General 通用（4 / 4）

| 组件 | `.wowui` 组件类型 | 核心能力 |
| :--- | :--- | :--- |
| **Button** | `AntButton` | 5 变体、3 尺寸、3 形状、`Icon`/`IconPosition`、`Danger`/`Ghost`/`Block`/`Disabled`/`Loading`、`HtmlType`、`Command`、键盘与 `AntWaveEffect` |
| **FloatButton** | `AntFloatButton`、`AntFloatButtonGroup`、`AntBackTop` | 默认/主色、圆/方形、徽标与描述、Click/Hover 四向展开菜单组、滚动高度阈值返回顶部 |
| **Icon** | `AntIcon`、`AntdIconCatalog` | 86 个内置 AntD 原生 GPU 矢量图标 + 任意自定义 `SvgPath`、`currentColor` 自动继承、`Rotate` 与遵循 `Motion` 的 `Spin` 旋转动画 |
| **Typography** | `AntTitle`、`AntText`、`AntParagraph`、`AntLink` | `H1`–`H5`、语义色、代码/加粗/禁用、超链接、段落省略与 `MaxLines` 截断 |

### 3.2 Layout 布局（7 / 7）

| 组件 | `.wowui` 组件类型 | 核心能力 |
| :--- | :--- | :--- |
| **Divider** | `AntDivider` | 水平/垂直、虚线、左/中/右文字标题与 `Plain` |
| **Flex** | `AntFlex` | 弹性布局容器、`Vertical`/`Wrap`/`Justify`/`Align`/Token `Gap` |
| **Grid** | `AntRow`、`AntCol` | 24 列百分比栅格、`Span`/`Offset`/`Order`/`Push`/`Pull`、`Gutter` 与 `Xs`–`Xxl` 响应式断点 |
| **Layout** | `AntLayout`、`AntLayoutHeader`、`AntLayoutSider`、`AntLayoutContent`、`AntLayoutFooter` | 经典应用框架、可折叠侧边栏、Light/Dark 侧栏主题与响应式断点自动折叠 |
| **Masonry** | `AntMasonry<TItem>` | AntD v6 瀑布流容器，按估算高度自动均衡分配至最短列并支持自定义 `Columns`/`Gutter` |
| **Space** | `AntSpace`、`AntSpaceCompact` | 水平/垂直间距预设与零间隙紧凑组合容器 |
| **Splitter** | `AntSplitter`、`AntSplitterPanel` | 水平/垂直拖拽分栏、`Min`/`Max` 边界夹紧、懒更新与快捷折叠按钮 |
| **WindowTitleBar** | `AntWindowTitleBar` | 跨平台无边框窗口标题栏（Windows / macOS 红绿灯 / Linux 样式、动作扩展槽、拖动与双击最大化） |

### 3.3 Navigation 导航（7 / 7）

| 组件 | `.wowui` 组件类型 | 核心能力 |
| :--- | :--- | :--- |
| **Anchor** | `AntAnchor` | 垂直多级嵌套与水平锚点、滚动监听高亮（`UpdateActiveForScroll`）与点击跳转 |
| **Breadcrumb** | `AntBreadcrumb` | 自定义分隔符、图标项与下拉子菜单指示 |
| **Dropdown** | `AntDropdown`、`AntDropdownButton` | Hover/Click/ContextMenu 触发、12 方位自动翻转偏移弹层与组合按钮 |
| **Menu** | `AntMenu` | Horizontal/Vertical/Inline 模式、`SubMenu`/`Group`/`Divider`、`InlineCollapsed`、Light/Dark 主题与键盘导航 |
| **Pagination** | `AntPagination` | 智能页码窗口省略、±5 快捷跳跃、每页条数切换、快速跳转、`Simple`/`Small` 与 `ShowTotal` |
| **Steps** | `AntSteps` | Horizontal/Vertical、`Default`/`Navigation`/`Inline`、`ProgressDot`、状态自动推导与可点击切换 |
| **Tabs** | `AntTabs` | `Line`/`Card` 模式、活跃指示条、`TabPosition`/`Centered`、键盘导航与惰性/保活面板 |

### 3.4 Data Entry 数据录入（18 / 18）

| 组件 | `.wowui` 组件类型 | 核心能力 |
| :--- | :--- | :--- |
| **AutoComplete** | `AntAutoComplete` | 自由输入 + 实时过滤下拉建议、自定义 `FilterOption`、清空与键盘选择 |
| **Cascader** | `AntCascader` | 多级联动菜单列、Click/Hover 展开、`ChangeOnSelect`、全路径搜索与自定义 `DisplayRender` |
| **Checkbox** | `AntCheckbox`、`AntCheckboxGroup` | 复选框、`Indeterminate` 半选、`AntWaveEffect` 与多选组 |
| **ColorPicker** | `AntColorPicker` | 纯 C# HSB/RGB/HEX 互转、色相/透明度滑条、格式切换、预设色板、清空与弹层面板 |
| **DatePicker** | `AntDatePicker`、`AntRangePicker` | Date/Week/Month/Quarter/Year 粒度、预设快捷项、`DisabledDate`、迷你日历弹层与日期范围自动排序 |
| **Form** | `AntForm`、`AntFormItem<TValue>`、`AntFormController` | 零反射泛型规则校验、错误/警告状态自动同步、`Submit` 与 `ResetFields` |
| **Input** | `AntInput`、`AntTextArea`、`AntInputPassword`、`AntInputSearch`、`AntInputOtp` | `TextEditModel`、剪贴板/IME、前缀后缀、多行字数统计、密码显隐切换、搜索按钮与分段 OTP 验证码 |
| **InputNumber** | `AntInputNumber` | `decimal` 精确步进、上下键与失焦夹紧回滚 |
| **Mentions** | `AntMentions` | `@` / 多前缀实时触发候选弹层、过滤与光标处插入 |
| **Radio** | `AntRadio`、`AntRadioGroup<TValue>` | 互斥单选、按钮/实心变体与方向键导航 |
| **Rate** | `AntRate` | 矢量星标、半星精度、再次点击清空、Tooltips 与方向键调节 |
| **Select** | `AntSelect<TValue>` | 弹层自动翻转、`ShowSearch`、键盘导航与清空 |
| **Slider** | `AntSlider` | 单值/双柄范围、水平/垂直、`Step` 步进吸附、`Marks` 刻度、拖拽与方向键/Home/End |
| **Switch** | `AntSwitch` | `CompositorOnly` 零重排滑块动画、开关文案与 `Loading` |
| **TimePicker** | `AntTimePicker`、`AntTimeRangePicker` | 时/分/秒步长滚动列、12/24 小时制、可控时钟 `Now` 与时间区间自动排序 |
| **Transfer** | `AntTransfer` | 双栏穿梭框、双侧搜索、全选跳过禁用项、双向穿梭与 `OneWay` 单向模式 |
| **TreeSelect** | `AntTreeSelect` | 下拉嵌入 `AntTree`、单选/多选/级联勾选与清空 |
| **Upload** | `AntUpload`、`AntUploadDragger` | `Text`/`Picture`/`PictureCard` 文件列表、`BeforeUpload`、`CustomRequest` 进度生命周期、`MaxCount` 与拖拽上传区 |

### 3.5 Data Display 数据展示（20 / 20）

| 组件 | `.wowui` 组件类型 | 核心能力 |
| :--- | :--- | :--- |
| **Avatar** | `AntAvatar`、`AntAvatarGroup` | 圆/方形、3 尺寸与自定义像素、图标/文字自动缩放与 `+N` 溢出聚合 |
| **Badge** | `AntBadge`、`AntBadgeRibbon` | 数字/封顶/小红点/状态点与丝带角标 |
| **Calendar** | `AntCalendar` | CSS Grid 6×7 月视图与 3×4 年视图、Fullscreen/Card 模式、`DisabledDate` 与自定义单元格 |
| **Card** | `AntCard`、`AntCardMeta`、`AntCardGrid` | 标题/Extra/主体、悬停阴影、元信息行与网格子块 |
| **Carousel** | `AntCarousel` | 无限循环轮播、可控时钟 `AdvanceAutoplay`、指示点与左右箭头 |
| **Collapse** | `AntCollapse` | 手风琴/多展开、`Bordered`/`Ghost`、图标位置与禁用面板 |
| **Descriptions** | `AntDescriptions` | 按 `Column` 与 `Span` 自动排版、`Bordered`/水平/垂直与紧凑尺寸 |
| **Empty** | `AntEmpty` | 原生 GPU 矢量 `Default` / `Simple` 空态插画与多语言文案 |
| **Image** | `AntImage`、`AntImagePreviewGroup` | 占位与全屏灯箱预览（缩放、左右旋转、翻转）及多图画廊切换 |
| **List** | `AntList<TItem, TKey>` | 键值 LIS 与 `ObservableCollection<T>` 增量渲染 |
| **Popover** | `AntPopover` | Click/Hover 触发、12 方位自动定位与外部点击关闭 |
| **QRCode** | `AntQRCode`、`QrCodeEncoder` | 纯 C# ISO/IEC 18004 Reed-Solomon 二维码矩阵（V1–V10、L/M/Q/H 纠错、8 掩码优化）渲染为无限清晰原生矢量路径，支持中心图标与 `Active`/`Expired`/`Loading`/`Scanned` 状态 |
| **Segmented** | `AntSegmented` | 分段控制器、3 尺寸、`Block`/`Vertical` 与方向键跳过禁用项 |
| **Statistic** | `AntStatistic`、`AntStatisticCountdown` | 千分位/精度/前后缀/骨架加载态与可控 `TimeProvider` 倒计时 |
| **Table** | `AntTable<TRow, TKey>` | 零反射强类型列、三态排序、过滤与万行真虚拟化（`VirtualListHost`） |
| **Tag** | `AntTag`、`AntCheckableTag` | 语义色与自定义色对比度、可关闭与可选中标签 |
| **Timeline** | `AntTimeline` | Left/Alternate/Right 布局、`Reverse`、语义圆点色与 `Pending` 加载节点 |
| **Tooltip** | `AntTooltip` | 悬停/焦点捕获触发、12 方位定位与可控时钟延迟 |
| **Tour** | `AntTour` | 原生 GPU `VectorFillRule.EvenOdd` 聚光灯挖空遮罩、目标追踪定位与步进引导卡片 |
| **Tree** | `AntTree`、`AntDirectoryTree` | 多级展开、级联勾选与父节点 `HalfChecked` 半选态计算、搜索过滤与文件夹风格 |

### 3.6 Feedback 反馈（11 / 11）

| 组件 | `.wowui` 组件类型 | 核心能力 |
| :--- | :--- | :--- |
| **Alert** | `AntAlert` | 4 语义告警、图标、描述、`Banner`、可关闭与 `action` 插槽 |
| **Drawer** | `AntDrawer` | 四方向视口边缘滑出抽屉、Default(378px)/Large(736px)、遮罩、Esc 与 `extra`/`footer` 插槽 |
| **Message** | `AntMessageHost`、`AntMessage` | 顶部居中 Toast 队列与可控时钟自动关闭 |
| **Modal** | `AntModal` | 居中遮罩弹窗、插槽、`ConfirmLoading` 与焦点恢复 |
| **Notification** | `AntNotificationHost`、`AntNotification` | 四角通知卡片栈与可控时钟自动关闭 |
| **Popconfirm** | `AntPopconfirm` | 锚定确认气泡、多语言默认按钮与外部点击/Esc 取消 |
| **Progress** | `AntProgress` | 线性、分段 `Steps` 以及采用 `VectorPath.CreateCircleArc` 渲染的原生 GPU 矢量 `Circle` / `Dashboard` 圆弧 |
| **Result** | `AntResult` | 4 语义结果页 + 内置原生 GPU 矢量 `403` / `404` / `500` 插画 |
| **Skeleton** | `AntSkeleton` | Avatar/Title/Paragraph、`Button`/`Input`/`Image`/`Avatar` 独立骨架及遵循 `Motion` 的脉冲动画 |
| **Spin** | `AntSpin` | `@keyframes` 旋转指示器、内容遮罩、`Fullscreen` 与 `Percent` |
| **Watermark** | `AntWatermark` | 单行/多行旋转平铺半透明水印浮层 |

### 3.7 Other 其他（3 / 3）

| 组件 | `.wowui` 组件类型 | 核心能力 |
| :--- | :--- | :--- |
| **Affix** | `AntAffix` | 滚动越过锚点后自动切换 `PositionType.Fixed` 顶/底固钉并触发 `OnChange` |
| **App** | `AntApp`、`AntAppContext` | 提供 `AntAppContext.UseApp(arena)` 上下文 `Message` / `Notification` / `Modal.Confirm/Info/Success/Warning/Error`，自动继承主题与多语言 |
| **ConfigProvider** | `AntConfigProvider`、`AntConfigContext` | 声明式主题/尺寸/禁用/方向（LTR/RTL）与多语言（`EnUS`/`ZhCN`）环境作用域 |

---

## 4. 全部 57 组 Ant Design `[DesignToken]` 组件 Token 一览

所有组件 Token 均实现 `IComponentToken<TSelf>` 并标注 `[DesignToken]`，由 `DesignTokenSourceGenerator` 在编译期零反射生成对应 `*TokenPatch`：

| 分组 | ComponentToken（与源生成 `*TokenPatch`） |
| :--- | :--- |
| **General / Basic** | `ButtonToken`、`TypographyToken`、`DividerToken`、`SpaceToken`、`FloatButtonToken` |
| **Layout** | `LayoutToken`、`SplitterToken`、`WindowTitleBarToken` |
| **Navigation** | `AnchorToken`、`BreadcrumbToken`、`DropdownToken`、`MenuToken`、`PaginationToken`、`StepsToken`、`TabsToken` |
| **Data Entry / Form** | `InputToken`、`CheckboxToken`、`RadioToken`、`SwitchToken`、`SelectToken`、`FormToken`、`RateToken`、`SliderToken`、`ColorPickerToken`、`UploadToken`、`DatePickerToken`、`CascaderToken`、`TransferToken` |
| **Data Display** | `CardToken`、`TagToken`、`BadgeToken`、`ListToken`、`TableToken`、`AvatarToken`、`DescriptionsToken`、`StatisticToken`、`SegmentedToken`、`TimelineToken`、`CollapseToken`、`CarouselToken`、`CalendarToken`、`TreeToken`、`TourToken`、`QRCodeToken`、`ImageToken` |
| **Feedback** | `ModalToken`、`MessageToken`、`NotificationToken`、`TooltipToken`、`PopoverToken`、`SpinToken`、`AlertToken`、`DrawerToken`、`PopconfirmToken`、`ProgressToken`、`ResultToken`、`SkeletonToken` |

---

## 5. 官方扩展图标库：`WowUI.Lucide.Icons`

除 `WowUI.AntDesign` 内置的 86 个 `AntIcon` 图标外，WowUI 提供独立的原生 GPU 矢量图标包 **`WowUI.Lucide.Icons`**（仅依赖 `WowUI.Controls`）：

- **全量覆盖与双层保真**：同步上游 Lucide **`v1.94.0`** 全部 **2,199 个图标** + **325 个官方别名**（304 个独立别名类零重复复用 `TargetClass.Data`），支持 27 个含 `fill="currentColor"` 双层着色图标（如 `LucidePalette`、`LucideBrainCircuit`、`LucideVault`）。
- **三层按需导入与 Native AOT Tree-Shaking**：
  1. 直接使用独立图标类（`.wowui` `<LucideHouse />` / `@using House = WowUI.Lucide.Icons.LucideHouse;` 或纯 C# `Lucide.Icon<LucideHouse>()`、`b.Lucide<LucideSearch>()`），未引用图标自动 100% 裁剪；
  2. 数据驱动场景使用 `LucideIconRegistry` 子集动态查找（`<LucideIcon Registry={reg} Name="house" />`），兼顾按名解析与零膨胀；
  3. 仅在全量图标选择器场景按需显式引入 `WowUI.Lucide.Icons.Catalog.LucideIconCatalog`。
- **Design Token 与动效联动**：内置 `[DesignToken] LucideIconToken` + 源生成 `LucideIconTokenPatch` 与 `LucideIconConfig`，支持直接绑定 `ConfigProvider.Theme`、自动继承 `currentColor`、`AbsoluteStrokeWidth` 恒定线宽及遵循 `SeedToken.Motion` 的 `Spin` 旋转动画。
- **详细文档与上游同步脚本**：参见 [docs/LUCIDE_ICONS.md](LUCIDE_ICONS.md) 与 [`tools/Sync-LucideIcons.ps1`](../tools/Sync-LucideIcons.ps1)。

---

## 6. Ant Design 扩展生态组件库（Mobile / Charts / X / Web3）

除桌面端 `WowUI.AntDesign` 外，WowUI 同步提供 4 个原生零反射、Native AOT 兼容的 Ant Design 生态库（全面基于 C+D `@component` 与纯 C# `DeclarativeComponent` 双向互操作）：

| 库名 | 对标官网 | 核心内容与依赖边界 |
| :--- | :--- | :--- |
| **`WowUI.AntDesign.Mobile`** | [mobile.ant.design](https://mobile.ant.design) | 零桌面 `WowUI.AntDesign` 依赖（仅依赖 `WowUI.Controls`）；完整覆盖 8 大类 **69 个官方组件**（84 个公开类、15 组 C+D `.wowui` + `.wowui.cs`、30 个移动端 GPU 矢量图标、`[DesignToken] AdmThemeToken`、`AdmConfigProvider` 与 44–52dp 触控/SafeArea 适配）；`samples/WowUI.Demo.Mobile` 已彻底解耦桌面库改用本库 |
| **`WowUI.AntDesign.Charts`** | [charts.ant.design](https://charts.ant.design/components/overview) | 零第三方图表依赖（仅依赖 `WowUI.Controls`）；纯 C# 原生 GPU `VectorPath` 图表引擎，覆盖全部 **28 类统计图**（33 个具体类）、**8 类关系图**与 **`DotMapChart`**（共 **37 族 / 42 个图表类**）+ C+D `ChartContainer`、`[DesignToken] ChartThemeToken`、AntV 10 色盘、图例过滤与悬停/点击命中 |
| **`WowUI.AntDesign.X`** | [x.ant.design](https://x.ant.design/components/introduce) | 基于 RICH AI 范式（依赖 `WowUI.AntDesign` + `WowUI.Controls`）；包含 `XProvider`、`XBubble`/`XBubbleList`、`XSender`、`XConversations`、`XPrompts`、`XWelcome`、`XSuggestion`、`XAttachments`、`XFileCard`、`XThink`、`XThoughtChain`、`XSources`、`XActions`、`XCodeHighlighter`、`XMermaid`（原生 GPU 矢量流程图/时序图）、`XNotification` 以及零反射流式 SDK（`XStream` SSE/NDJSON、`XRequest`、`XAgent`、`XChatController`） |
| **`WowUI.AntDesign.Web3`** | [web3.ant.design](https://web3.ant.design/components/overview) | UI 与链适配器彻底解耦（依赖 `WowUI.AntDesign` + `WowUI.Controls`）；提供 `Web3ConfigProvider`、12 条主流链与 9 款钱包预设、EVM/Solana/Bitcoin/TON/Sui/TRON 6 大链族适配器基类与 `Web3MockAdapter`，以及全部 **12 个官方组件**（`Web3Connector`、`Web3ConnectButton`、`Web3ConnectModal`、`Web3Address`、`Web3BrowserLink`、`Web3CryptoPrice`、`Web3NftImage`、`Web3NftCard`、`Web3TokenSelect`、`Web3CryptoInput`、`Web3Swap`、`Web3PayPanel`，内置 `AntQRCode` 二维码支持与 `BigInteger` 精确代币格式化） |

---

## 7. 运行交互式 Component Gallery

```powershell
# 启动交互式 Vulkan GPU 窗口（同屏展示全部 7 大类 AntD 组件、Lucide v1.94.0 图标展示与实时主题编辑器）
dotnet run --project samples/WowUI.Demo.Gallery

# 指定主题并导出截屏
dotnet run --project samples/WowUI.Demo.Gallery -- --theme light --screenshot artifacts\gallery-light.bmp
dotnet run --project samples/WowUI.Demo.Gallery -- --theme dark --screenshot artifacts\gallery-dark.bmp
dotnet run --project samples/WowUI.Demo.Gallery -- --theme compact --primary #722ED1 --screenshot artifacts\gallery-compact.bmp

# 跳转到 General 页面查看 AntIcon 与 Lucide Icons 原生 GPU 矢量展示
dotnet run --project samples/WowUI.Demo.Gallery -- --page general --theme light

# 无头自动化校验
dotnet run --project samples/WowUI.Demo.Gallery -- --headless
```
