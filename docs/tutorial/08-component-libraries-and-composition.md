# 第 08 章：各类组件库选型、使用与组合实战

WowUI 不是单一控件包，而是一套层次清晰、彼此解耦的组件生态。本章先给你一张**全仓 8 大 UI 与图标库选型总表**，再通过 **`NoteDesk` 组合工作台**的实际代码演示如何安装、注册主题并把多个组件库自然组合在一起。

---

## 8.1 全仓 8 大 UI 与图标库选型总表

| 包名 | 命名空间 | 依赖边界 | 规模与定位 | 什么时候选它？ |
| :--- | :--- | :--- | :--- | :--- |
| **`WowUI.Controls`** | `WowUI.Controls` | 无 UI 库依赖 | 惯性滚动、虚拟列表、`OverlayPositioner`、`PortalOverlayManager`、`TextEditModel`、纯 C# `Ui.*`、`FontIcon`/`SvgIcon` | 需要最轻量自定义设计系统，或直接使用底层原语（滚动、十万行虚拟列表、弹窗层栈） |
| **`WowUI.AntDesign`** | `WowUI.AntDesign` | 依赖 `Controls` | **7 大类 70 个官方组件**（102 组 `.wowui` + `.wowui.cs`、57 组 `[DesignToken]`、86 内置图标、无边框标题栏 `AntWindowTitleBar`） | **中后台、桌面工具、企业应用首选** |
| **`WowUI.Lucide.Icons`** | `WowUI.Lucide.Icons`（目录在 `.Catalog`） | 仅依赖 `Controls`（解耦 AntD） | 上游 **Lucide `v1.94.0`**：2,199 矢量图标 + 325 别名，三层按需 AOT 树摇 | 想要统一精致的现代线条图标，且希望未用图标 0 字节裁剪 |
| **`WowUI.AntDesign.Charts`** | `WowUI.AntDesign.Charts` | 仅依赖 `Controls` | **37 族 / 42 个原生 GPU 矢量图表类**（28 统计图 + 8 关系图 + `DotMapChart`）+ `ChartContainer`、AntV 10 色盘 | 数据看板、趋势折线、柱状/饼图、桑基/关系图（零第三方图表库依赖） |
| **`WowUI.AntDesign.X`** | `WowUI.AntDesign.X` | 依赖 `AntDesign` + `Controls` | AI 对话 / Agent **16 类 RICH 组件**（`XProvider`、`XBubble`、`XSender`、`XThoughtChain`、`XMermaid` 等）+ 流式 SDK（`XStream`/`XRequest`/`XAgent`/`XChatController`） | 在应用里嵌入 AI 助手、思维链、代码高亮、Mermaid 流程图 |
| **`WowUI.ArcDesign`** | `WowUI.ArcDesign` | 仅依赖 `Controls`（与 AntD 平行） | **276 个 C+D `.wowui` 组件**、OKLCH 8 强调色、AntD/Compact/Square 圆角、含 `Dock`、`Workflow`、`Ribbon`、`EditorsPro`（代码/Diff/终端/PDF/音视频）、`Ai`、`Blocks`、`Mobile` | 偏好现代 OKLCH 视觉、需要 IDE 停靠/工作流画布/Ribbon/专业编辑器套件 |
| **`WowUI.AntDesign.Mobile`** | `WowUI.AntDesign.Mobile` | 仅依赖 `Controls`（**零桌面 AntD 依赖**） | **8 大类 69 个移动端组件**（触控 44–52dp、`SafeArea`、`AdmNavBar`、`AdmTabBar`、`AdmThemeToken`） | Android / iOS / 窄屏触控应用 |
| **`WowUI.AntDesign.Web3`** | `WowUI.AntDesign.Web3` | 依赖 `AntDesign` + `Controls` | **12 个官方 Web3 组件** + 12 链 / 9 钱包 / 6 大链族适配器 + `Web3MockAdapter` | 钱包连接、地址/余额展示、NFT 卡片、DEX Swap、多链支付 |

> [!TIP]
> **组合原则**：
> - `WowUI.AntDesign` + `WowUI.Lucide.Icons` + `WowUI.AntDesign.Charts` + `WowUI.AntDesign.X` 是**同一套 `AliasToken` 家族**，可以无缝混排在同一窗口里。
> - `WowUI.ArcDesign` 与 `WowUI.AntDesign.Mobile` 各自有独立的主题体系（`ArcConfigProvider` + `ArcFullThemeRegistry`、`AdmThemeRegistry`），**通常按应用选一套主体系**，避免视觉风格混杂。

---

## 8.2 给 `NoteDesk` 安装组合组件包

编辑 **`G:\work\NoteDesk\NoteDesk.csproj`**，按需追加我们要演示的包（全部通过 `nuget.config` 从 `artifacts/nupkgs/` 解析）：

```xml
<ItemGroup>
  <PackageReference Include="WowUI.AntDesign" Version="0.1.0-alpha.1" />
  <PackageReference Include="WowUI.AntDesign.Charts" Version="0.1.0-alpha.1" />
  <PackageReference Include="WowUI.AntDesign.X" Version="0.1.0-alpha.1" />
  <PackageReference Include="WowUI.Lucide.Icons" Version="0.1.0-alpha.1" />
  <PackageReference Include="WowUI.Reactive.R3" Version="0.1.0-alpha.1" />
  <PackageReference Include="WowUI.Platform.Desktop" Version="0.1.0-alpha.1" />
  <PackageReference Include="WowUI.Compiler" Version="0.1.0-alpha.1" />
</ItemGroup>
```

> 若你还想在同一工程体验 `WowUI.ArcDesign`，只需再加一行 `<PackageReference Include="WowUI.ArcDesign" Version="0.1.0-alpha.1" />`。

---

## 8.3 实战 1：认识 `WowUI.AntDesign` 7 大类组件与统一注册

在应用启动时（第 04 章 `ApplyCurrentTheme` 里已经示范），只需一行就能为全部 70 个 AntD 组件（102 个 `.wowui` 类型）注册作用域样式表：

```csharp
AntdFullThemeRegistry.ApplyFullTheme(arena, root, in theme, config.StyleCache, config);
```

日常最常用的 7 大类组件速查（完整清单见 [docs/COMPONENTS.md](../COMPONENTS.md)）：

- **General 通用**：`AntButton`、`AntFloatButton`、`AntBackTop`、`AntIcon`、`AntTitle`/`AntText`/`AntParagraph`/`AntLink`
- **Layout 布局**：`AntLayout`（`Header`/`Sider`/`Content`/`Footer`）、`AntRow`/`AntCol`、`AntFlex`、`AntSpace`/`AntSpaceCompact`、`AntDivider`、`AntSplitter`/`AntSplitterPanel`、`AntMasonry<TItem>`、`AntWindowTitleBar`
- **Navigation 导航**：`AntMenu`、`AntTabs`、`AntBreadcrumb`、`AntDropdown`、`AntPagination`、`AntSteps`、`AntAnchor`
- **Data Entry 数据录入**：`AntForm`/`AntFormItem<TValue>`、`AntInput`/`AntTextArea`/`AntInputPassword`/`AntInputSearch`/`AntInputOtp`、`AntInputNumber`、`AntSelect<TValue>`、`AntCheckbox`/`AntRadio`/`AntSwitch`、`AntSlider`/`AntRate`、`AntDatePicker`/`AntRangePicker`（支持 `ShowTime`）、`AntTimePicker`、`AntColorPicker`、`AntCascader`、`AntTreeSelect`、`AntTransfer`、`AntAutoComplete`、`AntMentions`、`AntUpload`
- **Data Display 数据展示**：`AntCard`（`Meta`/`Grid`）、`AntTable<TRow, TKey>`（真虚拟化万行表）、`AntList<TItem, TKey>`、`AntDescriptions`、`AntStatistic`、`AntTag`、`AntBadge`、`AntAvatar`、`AntCalendar`、`AntTree`、`AntCollapse`、`AntCarousel`、`AntTimeline`、`AntSegmented`、`AntQRCode`、`AntImage`、`AntTooltip`/`AntPopover`、`AntTour`、`AntEmpty`
- **Feedback 反馈**：`AntAlert`、`AntModal`、`AntDrawer`、`AntPopconfirm`、`AntMessageHost`、`AntNotificationHost`、`AntProgress`、`AntResult`、`AntSkeleton`、`AntSpin`、`AntWatermark`
- **Other 其他**：`AntConfigProvider`、`AntApp`（提供 `AntAppContext.UseApp(arena)`）、`AntAffix`

### 用 `<AntApp>` 弹出上下文消息 / 确认框

把根界面包进 `<AntConfigProvider>` 与 `<AntApp>` 后，业务代码就能直接通过上下文调用命令式反馈（自动继承主题与多语言 `ZhCN` / `EnUS`）：

```csharp
var app = AntAppContext.UseApp(arena);
app.Message.Success("笔记已保存");
app.Modal.Confirm("删除笔记", "确认删除当前选中的笔记吗？", onOk: () => { /* 删除 */ });
```

### 在仓库里一键体验全量组件画廊

```powershell
Set-Location G:\wow-ui
dotnet run --project samples/WowUI.Demo.Gallery
# 可选主题与页面：
dotnet run --project samples/WowUI.Demo.Gallery -- --theme dark --primary #722ED1 --page dataentry
# 无头校验：
dotnet run --project samples/WowUI.Demo.Gallery -- --headless
```

---

## 8.4 实战 2：图标怎么选？（四条路径对比）

| 路径 | 适用场景 | 写法 | Native AOT 体积 |
| :--- | :--- | :--- | :--- |
| **1. `AntIcon`**（86 个内置图标） | 已经在用 AntD，需要常用界面图标 | `<AntIcon Name={AntIconName.Home} Size={16f} />` | 极小（内置矢量路径） |
| **2. `WowUI.Lucide.Icons`**（2,199 个） | 需要风格统一的现代线条图标库 | **Tier 1（推荐）**：`<LucideHouse Size={16f} />` | **未引用图标 100% 裁剪** |
| **3. 编译期 `.svg` `@import`** | 品牌 Logo、设计师导出的专属 SVG | `@import NoteIcon = "../Assets/note-icon.svg";` + `<NoteIcon Size={16f} />` | 零 `System.Xml`，只编译被导入的 `.svg` |
| **4. `FontIcon` 图标字体** | 已有 Segoe Fluent / Iconfont `.ttf` | `<FontIcon FontFamily="FluentIcons" Glyph="\uE74E" Size={18f} />` | 走字体回退链 |

> [!TIP]
> **Lucide 的三层按需树摇策略**（详见 [docs/LUCIDE_ICONS.md](../LUCIDE_ICONS.md)）：
> - **Tier 1**：直接写 `<LucideHouse />` 或 `@using Search = WowUI.Lucide.Icons.LucideSearch;`（最推荐，未用图标 0 字节）。
> - **Tier 2**：菜单/路由按字符串配置图标时，用 `LucideIconRegistry.Create(LucideHouse.Data, LucideSettings.Data)` + `<LucideIcon Registry={appIcons} Name="house" />`（仅保留白名单子集）。
> - **Tier 3**：仅做「图标选择器」时才显式引入 `WowUI.Lucide.Icons.Catalog.LucideIconCatalog`。

---

## 8.5 实战 3：组合 `Charts` + `AntDesign.X` + `Lucide` 构建 `NoteDeskWorkspace.wowui`

在 `G:\work\NoteDesk` 新建 `Pages\` 目录并创建 **`Pages\NoteDeskWorkspace.wowui`**，它同时组合了：

- 第 05 章的 **`NotePanel`**（内置编译期 `.svg` 图标 + `fields.css` + 具名插槽 `extra`）
- 第 06 章的 **`NoteDeskViewModel`**（`bind:value`、`command=`、`ObservableCollection<NoteItem>`）
- **`WowUI.AntDesign`**（`AntWindowTitleBar`、`AntLayout`、`AntLayoutSider`、`AntLayoutContent`）
- **`WowUI.Lucide.Icons`**（`LucideHouse`、`LucideFileText`、`LucidePalette`）
- **`WowUI.AntDesign.Charts`**（`ChartContainer` + `LineChart` + `ChartDatum`）
- **`WowUI.AntDesign.X`**（`XBubble` + `XSender`）

```powershell
New-Item -ItemType Directory -Force -Path G:\work\NoteDesk\Pages | Out-Null
```

写入 **`G:\work\NoteDesk\Pages\NoteDeskWorkspace.wowui`**：

```wowui
@namespace NoteDesk.Pages;
@using NoteDesk.Components;
@using NoteDesk.ViewModels;
@using WowUI.AntDesign;
@using WowUI.AntDesign.Charts;
@using WowUI.AntDesign.X;
@using WowUI.Lucide.Icons;
@using WowUI.Reactive;
@using WowUI.Style;
@import "../Styles/fields.css";

@component NoteDeskWorkspace(
  NoteDeskViewModel ViewModel,
  ConfigProvider? ThemeConfig = null
) {
  public Signal<bool> SiderCollapsed { get; } = new(false);
  public Signal<string> ActiveFilter { get; } = new("全部");
  public Signal<string> AiReply { get; } = new("已整理好本周 3 条重点任务。");

  public IReadOnlyList<ChartDatum> WeeklyStats { get; } =
  [
    new("周一", 3, "完成"),
    new("周二", 5, "完成"),
    new("周三", 4, "完成"),
    new("周四", 7, "完成"),
    new("周五", 6, "完成")
  ];

  public void ToggleSider() => SiderCollapsed.Value = !SiderCollapsed.Value;
  public void SetFilter(string filter) => ActiveFilter.Value = filter;

  private void HandleAiSubmit(string prompt)
  {
    if (!string.IsNullOrWhiteSpace(prompt))
    {
      AiReply.Value = $"收到指令：「{prompt.Trim()}」，当前共 {ViewModel.Notes.Count} 条笔记。";
    }
  }

  return (
    <div class="workspace-root">
      <AntWindowTitleBar Title="NoteDesk 工作台" Icon={AntIconName.Home} />

      <AntLayout HasSider={true}>
        <AntLayoutSider Width={200f}
                        CollapsedWidth={64f}
                        Collapsible={true}
                        Collapsed={SiderCollapsed.Value}>
          <div class="sider-nav">
            <button class="nav-item"
                    class:active={ActiveFilter.Value == "全部"}
                    onClick={() => SetFilter("全部")}>
              <LucideHouse Size={16f} />
              @if (!SiderCollapsed.Value) {
                <text class="nav-label">全部笔记</text>
              }
            </button>
            <button class="nav-item"
                    class:active={ActiveFilter.Value == "工作"}
                    onClick={() => SetFilter("工作")}>
              <LucideFileText Size={16f} />
              @if (!SiderCollapsed.Value) {
                <text class="nav-label">工作任务</text>
              }
            </button>
            <button class="nav-item"
                    class:active={ActiveFilter.Value == "设计"}
                    onClick={() => SetFilter("设计")}>
              <LucidePalette Size={16f} />
              @if (!SiderCollapsed.Value) {
                <text class="nav-label">UI 设计</text>
              }
            </button>
          </div>
        </AntLayoutSider>

        <AntLayout>
          <AntLayoutContent>
            <div class="content-grid">
              <div class="grid-main">
                <NotePanel Heading="新建任务" Elevated={true}>
                  <button slot="extra"
                          class="sync-btn"
                          command={ViewModel.SyncNotesCommand}>
                    同步
                  </button>
                  <div class="add-row">
                    <input class="note-input add-input" bind:value={ViewModel.DraftTitle} />
                    <button class="add-btn" command={ViewModel.AddNoteCommand}>添加</button>
                  </div>
                  <text class="status-line">状态：{ViewModel.StatusMessage}</text>
                  <div class="note-list">
                    @for (var item in ViewModel.Notes; key: item.Id) {
                      <div class="note-row">
                        <text class="note-row-title">{item.Title}</text>
                        <span class="note-cat">{item.Category}</span>
                      </div>
                    }
                  </div>
                </NotePanel>
              </div>

              <div class="grid-side">
                <ChartContainer Title="本周完成趋势" Subtitle="原生 GPU 矢量折线图">
                  <LineChart Data={WeeklyStats} Smooth={true} Height={180f} />
                </ChartContainer>

                <NotePanel Heading="AI 助手 (Ant Design X)">
                  <XBubble Placement={XBubblePlacement.Start}
                           Role={XMessageRole.Assistant}
                           Content={AiReply.Value} />
                  <XSender Placeholder="输入整理指令..." OnSubmit={HandleAiSubmit} />
                </NotePanel>
              </div>

              <span class="corner-badge">BETA</span>
            </div>
          </AntLayoutContent>
        </AntLayout>
      </AntLayout>
    </div>
  );
}

<style scoped lang="less" token="AliasToken">
.workspace-root {
  flex-direction: column;
  flex-grow: 1;
  background: {token.ColorBgLayout};
}

.sider-nav {
  flex-direction: column;
  padding: 12px 8px;
  gap: 6px;
}

.nav-item {
  flex-direction: row;
  align-items: center;
  gap: 8px;
  height: 36px;
  padding: 0px 10px;
  border-radius: {token.BorderRadius};
  color: #FFFFFF;

  &.active {
    background: {token.ColorPrimary};
  }
}

.nav-label {
  font-size: {token.FontSize};
  color: #FFFFFF;
}

.content-grid {
  display: grid;
  grid-template-columns: minmax(320px, 1.4fr) minmax(280px, 1fr);
  gap: 16px;
  padding: 16px;
  position: relative;
  flex-grow: 1;
}

.grid-main {
  flex-direction: column;
  gap: 12px;
}

.grid-side {
  flex-direction: column;
  gap: 12px;
}

.add-row {
  flex-direction: row;
  gap: 8px;
}

.add-input {
  flex-grow: 1;
}

.add-btn,
.sync-btn {
  padding: 0px 14px;
  height: 36px;
  border-radius: {token.BorderRadius};
  background: {token.ColorPrimary};
  color: #FFFFFF;

  &:disabled {
    opacity: 0.5;
  }

  &:loading {
    opacity: 0.7;
  }
}

.status-line {
  font-size: {token.FontSizeSM};
  color: {token.ColorTextSecondary};
}

.note-list {
  flex-direction: column;
  gap: 6px;
}

.note-row {
  flex-direction: row;
  align-items: center;
  justify-content: space-between;
  padding: 8px 12px;
  border-radius: {token.BorderRadius};
  background: {token.ColorFillTertiary};
}

.note-row-title {
  font-size: {token.FontSize};
  color: {token.ColorText};
}

.note-cat {
  padding: 2px 8px;
  border-radius: {token.BorderRadiusSM};
  background: {token.ColorPrimaryBg};
  color: {token.ColorPrimary};
  font-size: {token.FontSizeSM};
}

.corner-badge {
  position: absolute;
  top: 8px;
  right: 8px;
  z-index: 10;
  padding: 2px 8px;
  border-radius: 999px;
  background: {token.ColorPrimary};
  color: #FFFFFF;
  font-size: 11px;
}
</style>
```

### 在 `Program.cs` 中注册多库主题并挂载

```csharp
using NoteDesk.Pages;
using NoteDesk.ViewModels;
using WowUI.AntDesign;
using WowUI.AntDesign.X;

var vm = new NoteDeskViewModel();
using var workspace = new NoteDeskWorkspace { ViewModel = vm, ThemeConfig = config };
workspace.Mount(arena, root);

// 分别注册 AntDesign 与 AntDesign.X 的样式表，然后调用组件 ApplyTheme（Charts/Lucide/NotePanel 自动随树解析）
AntdFullThemeRegistry.ApplyFullTheme(arena, root, config.Theme.Value, config.StyleCache, config);
XThemeRegistry.ApplyTheme(arena, root, config.Theme.Value, config.StyleCache);
workspace.ApplyTheme(arena, config.Theme.Value, config.StyleCache);
scheduler.FlushFrame();
```

> **如何确认成功？** 在 `1280×800` 无头布局下，`workspace` 会精确铺满 `1280x800`，左侧出现可折叠导航栏，中间是新建任务面板，右侧上下排列着折线图与 AI 对话助手，右上角悬浮 `BETA` 角标。卸载后 `arena.ActiveCount` 应回到 `1`。

---

## 8.6 其他三大生态库接入导览

### ① `WowUI.ArcDesign`（276 组件、OKLCH 强调色、Dock/Workflow/EditorsPro）

适合需要现代极简 OKLCH 视觉、IDE 停靠面板、节点工作流画布、Office 功能区或代码编辑器的应用：

```csharp
using WowUI.ArcDesign;

var arcConfig = new ArcConfigProvider(
    ArcThemeConfig.DarkCompact with { Accent = ArcAccentPreset.Violet },
    scheduler);

using var arcBtn = new ArcButton { Text = "Arc Action", Variant = ArcButtonVariant.Primary };
arcBtn.Mount(arena, root);
ArcFullThemeRegistry.ApplyFullTheme(arena, root, arcConfig.Theme.Value, arcConfig.StyleCache, arcConfig);
```

在仓库根目录可直接体验官方画廊：

```powershell
dotnet run --project samples/WowUI.Demo.ArcGallery -- --theme dark-compact --accent violet
```

### ② `WowUI.AntDesign.Mobile`（移动端 69 组件，零桌面依赖）

采用 `AdmConfigProvider` / `AdmThemeRegistry.ApplyThemeTree(...)`、`AdmNavBar`、`AdmNoticeBar`、`AdmCard`、`AdmList`、`AdmButton`、`AdmTabBar` 与 `AdmThemeToken`（详见 `samples/WowUI.Demo.Mobile/MobileShowcaseApp.wowui`）。

### ③ `WowUI.AntDesign.Web3`（多链 dApp 12 组件）

用 `<Web3ConfigProvider Adapter={mockAdapter}>` 包裹应用，使用 `Web3ThemeRegistry.ApplyWeb3Theme(arena, root, in theme, cache)` 注册样式表；本地测试可直接使用内置离线 `new Web3MockAdapter(Web3ChainFamily.Evm)`（支持 EVM / Solana / Bitcoin / TON / Sui / TRON 6 大链族，无需联网）。

### ④ `WowUI.Controls` 底层原语（万行列表 / 弹层 / 滚动）

- **`ScrollViewController` / `ScrollViewComponent`**：支持 `DesktopSmooth` / `IosRubberBand` / `AndroidClamped` 三套惯性滚动物理。
- **`VirtualListHost<TItem, TKey>`**：支持定高 $O(1)$ 与变高 Fenwick 树 $O(\log N)$ 虚拟化，十万行数据只挂载屏幕可见的十几行。
- **`PortalOverlayManager` + `OverlayPositioner`**：支持 12 方位自动翻转偏移、模态遮罩、Esc 关闭与焦点恢复。
- **`TextEditModel`**：UAX #29 字素簇安全光标、选区、Undo/Redo 与中文 IME 内联预编辑。

---

## 下一章

你已经会挑选和组合组件了！接下来进入最关键的设计能力——[第 09 章：UI 布局从基础到精通](09-ui-layout-basics-to-mastery.md)。我们会从 **WowUI 布局与 Web CSS 的关键差异**出发，一步步把 `NoteDesk` 从最简单的单列卡片重构为生产级桌面工作台布局。
