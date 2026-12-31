# WowUI 版本策略、包分层与 Native AOT 兼容性保证（Versioning & Packaging）

本文档定义 WowUI 的 **SemVer 2.0** 版本规范、**39 个 NuGet 包**的分层依赖拓扑、对标 Avalonia 的单包开箱编译与编译期/开发期程序集零残留隔离机制、Native AOT / 裁剪兼容性承诺、6 端 CI 验证状态与发布检查清单。完整版本变更见根目录 [CHANGELOG.md](../CHANGELOG.md)，许可证见 [LICENSE](../LICENSE)。

---

## 1. SemVer 2.0 版本策略

WowUI 严格遵循 [Semantic Versioning 2.0.0](https://semver.org/)，版本号在根目录 `Directory.Build.props` 的 `<Version>` 统一维护（所有 39 个 NuGet 包与 5 套 `dotnet new` 模板清单采用 **锁步版本（Lockstep Versioning）** 同步发布）：

| 阶段 | 版本格式 | 兼容性承诺 |
| :--- | :--- | :--- |
| **Alpha 预发布（已完成）** | `0.1.0-alpha.1` ~ `0.1.0-alpha.2` | 早期架构奠基、全系组件库实机验证与宿主生态探索阶段（已在 BaGetter 测试源验证） |
| **0.x 公开迭代（当前）** | `0.2.x`（当前为 **`0.2.2`**） | 稳定核心运行时（`WowUI` / `Core` / `Reactive` / `Style` / `Layout` / `Hosting` / `Router`）与 `.wowui` 语法，聚焦生产体验、跨端一致与社区反馈；任何调整均记录于 [CHANGELOG.md](../CHANGELOG.md) |
| **RC 预发布** | `1.0.0-rc.N` | 冻结全部公共 API 签名，仅修复阻断级缺陷与性能回归 |
| **稳定版 `1.0.0+`** | `MAJOR.MINOR.PATCH` | `PATCH` 仅含向后兼容缺陷修复；`MINOR` 仅增向后兼容功能；`MAJOR` 方可引入破坏性 API 变更（并至少提前一个 `MINOR` 标注 `[Obsolete]`） |

所有可打包项目统一采用：
- **许可证**：`MIT`（`<PackageLicenseExpression>MIT</PackageLicenseExpression>`，根目录附完整 [LICENSE](../LICENSE)）
- **仓库与项目元数据**：统一声明 `<RepositoryType>git</RepositoryType>`、`<RepositoryUrl>https://github.com/joesdu/wow-ui</RepositoryUrl>`、`<PackageProjectUrl>https://joesdu.github.io/wow-ui/</PackageProjectUrl>` 与 `<PackageReleaseNotes>`
- **符号包**：所有 **36 个运行时库**同步产出 `.snupkg`（`<IncludeSymbols>true</IncludeSymbols>`、`<SymbolPackageFormat>snupkg</SymbolPackageFormat>`）；仅纯聚合元包 `WowUI`、纯分析器包 `WowUI.Compiler` 与纯模板包 `WowUI.Templates` 关闭 `.snupkg`
- **确定性构建**：`<Deterministic>true</Deterministic>`，CI 环境下自动开启 `<ContinuousIntegrationBuild>true</ContinuousIntegrationBuild>`
- **包内文档**：所有 `.nupkg` 均内置根 `README.md`（`<PackageReadmeFile>README.md</PackageReadmeFile>`）

---

## 2. NuGet 包分层与依赖图

WowUI 将全部 **39 个可打包项目**划分为 8 个清晰层次（`samples/*`、`tests/*`、`benchmarks/*`、`tooling/*` 与独立 AOT CLI `WowUI.LanguageServer` 均通过 `Directory.Build.props` 设为 `<IsPackable>false</IsPackable>`）：

```mermaid
flowchart BT
    COMP["WowUI.Compiler (Analyzer + buildTransitive, 0 lib/)"]
    CORE["WowUI.Core"] --> COMP
    REACTIVE["WowUI.Reactive"] --> CORE
    R3["WowUI.Reactive.R3"] --> REACTIVE
    R3 --> HOST
    RX["WowUI.Reactive.Rx"] --> REACTIVE
    MVVM["WowUI.Mvvm (+ CommunityToolkit.Mvvm Analyzer)"] --> REACTIVE
    STYLE["WowUI.Style"] --> CORE
    LAYOUT["WowUI.Layout"] --> CORE
    LAYOUT --> STYLE

    RABS["WowUI.Rendering.Abstractions"] --> CORE
    RABS --> STYLE
    RABS --> LAYOUT
    RABS --> REACTIVE
    RGPU["WowUI.Rendering.Gpu (Default 1x GPU)"] --> RABS
    RIMP["WowUI.Rendering.Impeller (Opt-In)"] --> RABS
    RWEB["WowUI.Rendering.Web (Opt-In)"] --> RABS

    PABS["WowUI.Platform.Abstractions"] --> CORE
    PABS --> RABS
    PDESK["WowUI.Platform.Desktop"] --> PABS
    PMOB["WowUI.Platform.Mobile"] --> PABS
    PBROW["WowUI.Platform.Browser"] --> PABS

    CTRL["WowUI.Controls"] --> CORE
    CTRL --> REACTIVE
    CTRL --> MVVM
    CTRL --> STYLE
    CTRL --> LAYOUT
    CTRL --> PABS

    HOST["WowUI.Hosting"] --> CTRL
    UMBRELLA["WowUI (All-in-One Platform-Neutral Meta-Package)"] --> HOST
    UMBRELLA --> COMP
    ROUTER["WowUI.Router"] --> HOST
    DESK["WowUI.Desktop (0 DevTools deps)"] --> HOST
    DESK --> PDESK
    DESK --> RGPU
    DESK --> COMP
    MOB["WowUI.Mobile (0 DevTools deps)"] --> HOST
    MOB --> PMOB
    MOB --> RGPU
    MOB --> COMP
    BROW["WowUI.Browser"] --> HOST
    BROW --> PBROW
    BROW --> RGPU
    BROW --> COMP

    ANTD["WowUI.AntDesign"] --> CTRL
    ANTD --> HOST
    ANTDM["WowUI.AntDesign.Mobile"] --> CTRL
    ANTDM --> HOST
    ANTDC["WowUI.AntDesign.Charts"] --> CTRL
    ANTDC --> HOST
    ANTDX["WowUI.AntDesign.X"] --> ANTD
    ANTDX --> HOST
    ANTDW3["WowUI.AntDesign.Web3"] --> ANTD
    ANTDW3 --> HOST
    LUCIDE["WowUI.Lucide.Icons"] --> CTRL
    LIVEMD["WowUI.LiveMarkdown"] --> CTRL
    ARC["WowUI.ArcDesign"] --> CTRL
    ARC --> HOST

    CCORE["WowUI.Compiler.Core"]
    HR["WowUI.HotReload"] --> CCORE
    HR --> CORE
    DTP["WowUI.DevTools.Protocol"]
    DT["WowUI.DevTools"] --> DTP
    DT --> CTRL
    DDT["WowUI.Desktop.DevTools (Auto-Stripped in Release)"] --> DESK
    DDT --> DT
    DDT --> HR
    MDT["WowUI.Mobile.DevTools (Auto-Stripped in Release)"] --> MOB
    MDT --> DT
    TPL["WowUI.Templates (dotnet new Template Pack)"]
```

### 2.1 全量 39 个 NuGet 包清单

| 分层 | Package ID | TFM | `.snupkg` | 关键第三方依赖 | 职责 |
| :--- | :--- | :--- | :-: | :--- | :--- |
| **顶层跨平台核心包（1）** | **`WowUI`** | `net11.0`（纯聚合元包） | 否 | 传递 `CommunityToolkit.Mvvm`、`Sdcb.SimdCodecs.*` | **对标 `Avalonia` 的一站式跨平台核心包**：单包聚合 `Core`/`Reactive`/`Mvvm`/`Style`/`Layout`/`Rendering.Abstractions`/`Platform.Abstractions`/`Controls`/`Hosting` 并自动传递 `WowUI.Compiler` 与 MVVM 源生成器，零平台渲染后端污染、零额外空壳 DLL |
| **核心与响应式（5）** | `WowUI.Core` | `net11.0` | 是 | 无（传递 `WowUI.Compiler` 分析器） | `NodeArena`（SoA）、`NodeId`、`WowComponent`、路由事件、`FocusManager`、`DragDropCoordinator`、`SemanticsTree`、零反射 i18n 基础契约；含 `buildTransitive/WowUI.Core.props` & `.targets` 并从根节点传递 `WowUI.Compiler` |
| | `WowUI.Reactive` | `net11.0` | 是 | 无 | Glitch-Free `Signal<T>`、`Computed<T>`、`ReactiveEffect`、`ReactiveScheduler`、`Batch()` |
| | `WowUI.Reactive.R3` | `net11.0` | 是 | `R3`（传递 `WowUI.Hosting`） | **官方首选响应式流适配（`D-02`）**：零分配、Native AOT / WASM 优先，`UseR3()` 三端宿主集成、`WowUiR3FrameProvider`、双向 `Signal`/`ReactiveProperty` 桥接、`ObserveOnFrame`、`R3StreamState`、`WowR3AsyncCommand` 与组件级 `UseObservable`/`AddTo` |
| | `WowUI.Reactive.Rx` | `net11.0` | 是 | `System.Reactive` | **官方 Rx.NET 兼容包（`D-02`）**：面向既有 `System.Reactive` / ReactiveUI 代码库的帧调度器与 `ToSignal` 适配（零警告、完整支持） |
| | `WowUI.Mvvm` | `net11.0` | 是 | `CommunityToolkit.Mvvm`（透传源生成器） | 零反射多段属性路径绑定与异步命令桥接 |
| **样式与布局（2）** | `WowUI.Style` | `net11.0` | 是 | 无 | AntD v5 三层 Design Token、`FastColor`、CSS-in-C#、位掩码选择器、动画引擎、`direction: rtl` 继承属性 |
| | `WowUI.Layout` | `net11.0` | 是 | 无 | 纯 C# W3C Flexbox L1、CSS Grid L1、Positioned L3、Overflow/Scroll、`LayoutCache` 与完整 `direction: rtl` 布局镜像 |
| **渲染层（4）** | `WowUI.Rendering.Abstractions` | `net11.0` | 是 | `Sdcb.SimdCodecs.*`（7 模块化包） | `DisplayList` IR、6 阶段 `RenderFramePipeline`、可插拔 `IWowUIRenderBackendFactory`、富文本 IR、SIMD 图片解码与懒加载彩色 Emoji 簇分段 |
| | `WowUI.Rendering.Gpu` | `net11.0` | 是 | 无（零外部原生库） | **全六端默认 `1x` 硬件 GPU 渲染引擎（`D-13`/`D-14`）**：Win32 D3D11 + 预编译 DXBC + DirectWrite、macOS/iOS Metal + CoreText、Linux/Android GLES 3.0 + `mmap` `.ttc`/COLR、Browser WebGL 2.0 + `Canvas2D` 系统字体 |
| | `WowUI.Rendering.Impeller` | `net11.0` | 是 | `Avalonia.NImpeller` | 可选按需五端原生 Vulkan/Metal/GLES 后端（`builder.UseImpeller(...)`），支持 RepaintBoundary 缓存、LRU 纹理与双线程光栅化 |
| | `WowUI.Rendering.Web` | `net11.0` | 是 | `SkiaSharp`（`net11.0-browser` 追加 `SkiaSharp.NativeAssets.WebAssembly`） | 可选按需 Skwasm / Skia 后端（`builder.UseSkiaWasm(...)`），消费全部 `DisplayList` 指令并保留 `WebGpuRenderBackend`（`WOW2`）二进制编解码兼容（严禁桌面包引用） |
| **平台宿主层（4）** | `WowUI.Platform.Abstractions` | `net11.0` | 是 | 无 | 窗口、移动生命周期/触摸、剪贴板（`IClipboard`）、文件对话框（`IFileDialogService`）、外部拖放（`ExternalDragEventArgs`）、IME（`IImeBridge`）、无障碍（`IAccessibilityBridge`）契约 |
| | `WowUI.Platform.Desktop` | `net11.0` | 是 | 无（传递 Impeller） | **纯原生桌面宿主（`D-05`）**：Win32 HWND/Vulkan + macOS Cocoa/Metal + Linux Wayland/X11/Vulkan（零 SDL3 外部封装，含原生文件对话框与系统拖放桥接） |
| | `WowUI.Platform.Mobile` | `net11.0`（条件 `android`/`ios`） | 是 | 无（传递 Impeller） | Android（`SurfaceView`/`ANativeWindow` + Vulkan/GLES 生命周期恢复）与 iOS（`UIView`/`CAMetalLayer` + 静态 `impeller.framework`），通过 `EnableMobileTargets=true` 开启条件目标 |
| | `WowUI.Platform.Browser` | `net11.0` | 是 | 无（传递 Web） | Browser / WebAssembly 宿主（`SkiaWasmRenderBackend`、`[JSImport]`/`wowui-skwasm.js`、隐藏 `<input>` IME、File Picker、Browser `drop`、字体加载与 ARIA 投影），通过 `EnableWasmTarget=true` 开启条件目标 |
| **一站式应用宿主与路由（5）** | `WowUI.Hosting` | `net11.0` | 是 | 无（传递 `WowUI.Controls`） | 平台无关应用宿主契约：`IWowUIBuilder`、`IWowUIDesignSystem`、`WowUIContext`、共享主题槽及响应式 `WowLocalizationService` / `.UseLocalization()` |
| | `WowUI.Desktop` | `net11.0` | 是 | `Microsoft.Extensions.Hosting`（传递 `WowUI.Compiler`） | **桌面一站式应用宿主（`D-11`）**：通用主机（DI/配置/日志）、多窗口管理、手动 FPS 锁（`TargetFps`）、输入/拖放路由、`.UseDeveloperTools()`（Debug 热重载 + F12 面板，Release 零字节裁剪） |
| | `WowUI.Mobile` | `net11.0`（条件 `android`/`ios`） | 是 | `Microsoft.Extensions.Hosting`（传递 `WowUI.Compiler`） | **移动端一站式应用宿主**：统一 `IWowUIBuilder`、DI、`MobilePlatformHost`、Impeller 后端、触控路由、安全区与软键盘同步、Surface 重建保护 |
| | `WowUI.Browser` | `net11.0` | 是 | `Microsoft.Extensions.Hosting`（传递 `WowUI.Compiler`） | **浏览器 Skwasm 一站式应用宿主**：统一 `IWowUIBuilder`、DI、`BrowserPlatformHost`、`SkiaWasmRenderBackend`、合并 `rAF` 渲染循环、ARIA 镜像、文件选择与外部拖放 |
| | `WowUI.Router` | `net11.0` | 是 | 无（传递 `WowUI.Hosting`） | **独立零反射声明式路由（`D-12`）**：强类型静态路由表、路径与查询参数提取、嵌套 `<RouterOutlet />`、`<RouterLink />`、同步/异步导航守卫、`UseRouter()` |
| **控件与组件库（10）** | `WowUI.Controls` | `net11.0` | 是 | 无 | `ScrollView`、`VirtualListHost`、`OverlayPositioner`、`PortalOverlayManager`、`TextEditModel`、`DeclarativeUi`、打印导出（`PdfExporter`/`XlsxExporter`/`HtmlExporter`/`CsvExporter`/`PngPageExporter`）与一维/Data Matrix 条码编码核心 |
| | `WowUI.Reporting` | `net11.0` | 是 | 无（传递 `WowUI.Controls`） | 独立零反射带区报表运行时引擎（`ReportDocumentEngine`/`ReportViewer`）、多格式一致导出打印与三栏可视化报表设计器（`ReportDesigner`） |
| | `WowUI.LiveMarkdown` | `net11.0` | 是 | 无（传递 `WowUI.Controls`） | 原生 GPU 流式 Markdown 渲染器与编辑器（17 语言代码高亮、纯 C# LaTeX、原生矢量 Mermaid、文本搜索与异步图片加载） |
| | `WowUI.AntDesign` | `net11.0` | 是 | 无（传递 `WowUI.Controls` / `Hosting`） | Ant Design v5/v6 完整 70 组件（102 组 `.wowui` + `.wowui.cs`）、57 组组件 Token、86 内置图标、`.UseAntDesign()` 与全套 `SemanticsTree` |
| | `WowUI.AntDesign.Mobile` | `net11.0` | 是 | 无（传递 `WowUI.Controls` / `Hosting`，零桌面 AntD 依赖） | Ant Design Mobile v5 移动端 69 组件、`AdmThemeToken`、30 矢量图标、`.UseAntDesignMobile()` 与 `SemanticsTree` |
| | `WowUI.AntDesign.Charts` | `net11.0` | 是 | 无（传递 `WowUI.Controls` / `Hosting`） | 纯 C# 原生 GPU 矢量图表库（37 族 / 42 个图表类、`ChartContainer`、`ChartThemeToken`、`.UseAntDesignCharts()`） |
| | `WowUI.AntDesign.X` | `net11.0` | 是 | 无（传递 `WowUI.AntDesign` / `Hosting`） | RICH AI 对话与 Agent 16 类组件、零反射流式 SDK（`XStream`/`XRequest`/`XAgent`/`XChatController`）、`.UseAntDesignX()` 与 `SemanticsTree` |
| | `WowUI.AntDesign.Web3` | `net11.0` | 是 | 无（传递 `WowUI.AntDesign` / `Hosting`） | Web3 多链 dApp 12 个组件、6 大链族适配器基类、离线 `Web3MockAdapter`、`.UseAntDesignWeb3()` 与 `SemanticsTree` |
| | `WowUI.Lucide.Icons` | `net11.0` | 是 | 无（传递 `WowUI.Controls`） | Lucide `v1.94.0` 原生 GPU 矢量图标库（2,199 图标 + 325 别名，三层按需 Native AOT Tree-Shaking） |
| | `WowUI.ArcDesign` | `net11.0` | 是 | 无（传递 `WowUI.Controls` / `Hosting`） | 276 个 C+D 组件、OKLCH 8 强调色、Compact/AntD 圆角、Dock/Workflow/EditorsPro/AI/Blocks/Mobile、`.UseArcDesign()` 与 `SemanticsTree` |
| **编译器、模板与开发工具（8）** | `WowUI.Compiler.Core` | `netstandard2.0;net11.0` | 是 | 无 | `.wowui` 词法/语法/AST/LESS/CSS 属性目录与代码发射器（仅供 `WowUI.LanguageServer` / `WowUI.HotReload` / `PreviewHost` 使用，普通应用无需安装） |
| | `WowUI.Compiler` | `netstandard2.0`（分析器，`DevelopmentDependency=true`） | 否 | 无（内置全部 Core 源码） | Roslyn 增量源生成器（`analyzers/dotnet/cs/WowUI.Compiler.dll` + `buildTransitive/WowUI.Compiler.props`，无 `lib/` 运行时程序集） |
| | `WowUI.Desktop.DevTools` | `net11.0`（`DevelopmentDependency=true`） | 是 | 无 | 桌面端 Debug 热重载与 F12 宿主自动挂接（`buildTransitive/WowUI.Desktop.DevTools.targets`：Debug 自动激活，**Release 构建与发布自动从 `bin/`、`publish/` 与 `deps.json` 剥离全部开发期/编译期 DLL**） |
| | `WowUI.Mobile.DevTools` | `net11.0`（`DevelopmentDependency=true`） | 是 | 无 | 移动端 Debug 远程 Chrome F12 宿主自动挂接（Release 构建与发布自动 0 DLL 剥离） |
| | `WowUI.HotReload` | `net11.0` | 是 | 无 | Debug 双路径热重载（Release/AOT 静态裁剪至零开销） |
| | `WowUI.DevTools.Protocol` | `net11.0` | 是 | 无 | 源生成 JSON DevTools 协议 DTO |
| | `WowUI.DevTools` | `net11.0` | 是 | 无 | F12 调试代理、应用内原生 GPU 面板 `InAppDevToolsPanel`、盒模型叠加层、帧与显存遥测、远程 HTTP/WS 服务 |
| | `WowUI.Templates` | `net11.0`（`PackageType=Template`） | 否 | 无 | 官方 5 套 `dotnet new` 项目脚手架模板（`wowui-desktop`、`wowui-antd`、`wowui-arc`、`wowui-mobile`、`wowui-wasm`） |

> **CLI 与 IDE 插件分发**：`src/WowUI.LanguageServer`（`wowui-lsp`）与 `tooling/WowUI.PreviewHost` 以平台原生二进制形式随 IDE 扩展（`tooling/vscode-wowui` `.vsix` 与 `tooling/vs-wowui` VSIX）通过 `.github/workflows/release.yml` 分发至 VS Code Marketplace 与 Visual Studio Marketplace，不作为库包上传 NuGet。

### 2.2 推荐消费者安装组合（类 Avalonia 标准 NuGet 模式）

- **脚手架一键起步（推荐）**：`dotnet new install WowUI.Templates::0.2.2`（生成标准 `<PackageReference>` 项目，可直接在 Visual Studio / Rider NuGet 包管理器一键升级）
- **跨平台共享 UI / Views / ViewModels 类库**：仅需 **1 个包** **`WowUI`**（或者仅装 1 个设计系统包 `WowUI.ArcDesign` / `WowUI.AntDesign`，已自动包含核心框架与 `.wowui` / `[DesignToken]` / MVVM 源生成器，**无需**单独安装 `WowUI.Compiler` 或 `WowUI.Mvvm`）
- **动态加载插件类库（`EnableDynamicLoading=true`）**：仅需 **1 个包** `<PackageReference Include="WowUI" Version="0.2.2" ExcludeAssets="runtime" />`（或对 `WowUI.ArcDesign` 设 `ExcludeAssets="runtime"`），正常编译 `.wowui` 且输出目录与 `deps.json` **0 个 WowUI 运行时 DLL**
- **原生桌面应用（Windows / macOS / Linux，`D-05` / `D-11`）**：`WowUI.Desktop` + 可选开发期 `WowUI.Desktop.DevTools`（无需写 `Condition`，Release 自动 0 DLL 剥离）+ 按需添加 `WowUI.ArcDesign` 或 `WowUI.AntDesign` + 可选 `WowUI.Router`
- **移动端应用（Android / iOS）**：`WowUI.Mobile` + 可选 `WowUI.Mobile.DevTools` + `WowUI.AntDesign.Mobile`（见 [CROSS_PLATFORM.md](CROSS_PLATFORM.md)）
- **WebAssembly 浏览器应用（Skwasm / Skia WASM，`D-01`）**：`WowUI.Browser` + `WowUI.AntDesign`（见 [CROSS_PLATFORM.md](CROSS_PLATFORM.md)）
- **响应式流生态（`D-02`）**：新项目推荐追加 `WowUI.Reactive.R3`；已有 Rx.NET / ReactiveUI 代码库追加官方兼容包 `WowUI.Reactive.Rx`
- **手动组装渲染循环（无通用主机）**：`WowUI.Platform.Desktop` + `WowUI.AntDesign`（或 `WowUI`）（已自动传递 `WowUI.Compiler`，见 [GETTING_STARTED.md](GETTING_STARTED.md) §3.2.1）

---

## 3. `WowUI.Compiler` 全包链自动传递与开发期程序集零残留机制

1. **自底向上源生成器自动传递（无需单独安装 `WowUI.Compiler`）**：  
   `WowUI.Compiler.<version>.nupkg` 采用零 `lib/` 的自包含 Roslyn 分析器布局，由依赖树根节点 **`WowUI.Core`** 声明 `include="All"`，并通过 `Directory.Build.targets` 在所有运行时/UI 库间保持 `PrivateAssets="none"`（不生成 `exclude="Build,Analyzers"`），从而使安装**任意单个 `WowUI` / `WowUI.*` 包**的项目自动获得 `.wowui`、`[DesignToken]` 与 `CommunityToolkit.Mvvm` 源生成器。
2. **输出目录零编译器/分析器/开发工具残留（标准 `<PackageReference>` 开箱即用）**：
   - `WowUI.Compiler`、`WowUI.Desktop.DevTools`、`WowUI.Mobile.DevTools` 均声明 `<DevelopmentDependency>true</DevelopmentDependency>`（`dotnet add package` 与 VS NuGet 界面自动写入 `PrivateAssets="all"`，类库打包绝不向外泄漏开发依赖）。
   - `WowUI.Desktop.DevTools.targets` 与 `WowUI.Mobile.DevTools.targets` 在 `Release` 构建与 `dotnet publish` 时（除非显式设置 `<WowUIEnableDevTools>true</WowUIEnableDevTools>`），自动跳过 `Bootstrap.cs` 注入并从 `RuntimeCopyLocalItems`、`ReferencePath`、`ReferenceCopyLocalPaths`、`ResolvedFileToPublish` 及 `*.deps.json` 中剔除 `WowUI.Desktop.DevTools.dll`、`WowUI.Mobile.DevTools.dll`、`WowUI.DevTools.dll`、`WowUI.DevTools.Protocol.dll`、`WowUI.HotReload.dll` 与 `WowUI.Compiler.Core.dll`。

```text
WowUI.Compiler.<version>.nupkg
├── README.md
├── WowUI.Compiler.nuspec               (developmentDependency=true, 无任何运行时依赖)
├── analyzers/dotnet/cs/
│   └── WowUI.Compiler.dll              (已直接编入 WowUI.Compiler.Core 源码，杜绝 VBCSCompiler 缓存冲突)
└── buildTransitive/
    └── WowUI.Compiler.props            (自动向直接与传递消费者注入 **\*.wowui / *.css / *.less / *.svg 的 AdditionalFiles 与 Watch)
```

消费者可通过 MSBuild 属性按需关闭默认收集：

```xml
<PropertyGroup>
  <EnableDefaultWowUiItems>false</EnableDefaultWowUiItems>
  <EnableDefaultWowUiWatchItems>false</EnableDefaultWowUiWatchItems>
</PropertyGroup>
```

---

## 4. Native AOT 兼容性保证、6 端 CI 状态与 Beta 就绪标准

### 4.1 Native AOT 与全量裁剪兼容性保证

1. **全库启用 AOT/Trim/SingleFile 分析器**：`Directory.Build.props` 对所有 `net11.0` 目标统一开启 `IsAotCompatible=true`、`EnableTrimAnalyzer=true`、`EnableSingleFileAnalyzer=true`，并在 `AnalysisLevel=latest-recommended` 下要求 **0 错误、0 警告**。
2. **零 `IL2xxx` / `IL3xxx` 警告红线**：禁止运行时反射（`GetType().GetProperty`、`Activator.CreateInstance`）、`Reflection.Emit`、`Expression.Compile()` 与 `dynamic`；JSON 统一走 `System.Text.Json` 源生成上下文；原生互操作统一采用 `[LibraryImport]`、`[UnmanagedCallersOnly]` 与 `[GeneratedComInterface]`。
3. **开发工具零生产开销**：通过 `WowUI.HotReload.IsSupported` 与 `WowUI.DevTools.IsSupported` 特性开关（`Trim="true"`）在 Release / Native AOT 构建中彻底裁剪热重载、F12 面板与解析器依赖。
4. **桌面 AOT 零 `SkiaSharp` 污染**：`SkiaSharp` 依赖仅存在于 `WowUI.Rendering.Web` 及传递引用它的浏览器宿主，所有桌面与移动端包及原生 AOT 产物均保持纯 `Avalonia.NImpeller` 依赖与严格体积预算。
5. **上游 `TD-10` 治理**：已于 `0.2.0-beta.1` 复查 NuGet.org，上游 `Avalonia.NImpeller 3.50.0.7` 仍为最新且唯一发布版本；继续保留进程级共享单例 `ImpellerTypographyContext` 规避（永不调用 `Dispose()`），并通过 `M12AccessibilityAndGovernanceTests` 自动校验中央版本号与 `ImpellerIosFrameworkContract.DefaultPackageVersion` 零漂移及多生命周期安全复用。

### 4.2 六端 CI 矩阵与诚实验证状态

截至 **`0.2.0-beta.1`**，`.github/workflows/ci.yml` 的 **8 个云端作业**已实现 **6/6 全目标平台** 自动化构建与回归门禁：

| 目标平台 / 管线 | CI 作业与 Runner | 当前验证状态 |
| :--- | :--- | :--- |
| **Windows (`win-x64`)** | `windows-x64`（`windows-latest`）+ 本机实机验证 | 全仓重建 0 警告、全量单测 + Release ZeroAlloc、Vulkan GPU 实机渲染、Native AOT 预算门禁（0 IL 警告）、确定性像素视觉回归门禁（`build/check-visual-regression.ps1`）、33 包打包与 5 套 `dotnet new` 模板烟雾全绿 |
| **Linux (`linux-x64`)** | `cross-platform`（`ubuntu-latest`） | 全仓重建 0 警告、全量单测与跨平台测试、`linux-x64` Native AOT `wowui-lsp`（0 IL 警告）与 `--stdio` 往返通过（实体桌面 Wayland/X11 手工交互待实机复核） |
| **macOS (`osx-arm64`)** | `cross-platform`（`macos-latest` Apple Silicon） | 全仓重建 0 警告、全量单测、`osx-arm64` Native AOT `Demo.Desktop` + Cocoa/Metal 30/30 帧与 Light/Dark 双截屏、`osx-arm64` AOT `wowui-lsp` 通过（实体 Mac 交互待复核） |
| **Android (`net11.0-android`)** | `android-apk`（`ubuntu-latest`） | Release APK 构建 0 警告并校验 `AndroidManifest.xml` / `classes*.dex` / `libimpeller.so`（真机触控与 Vulkan/GLES 手工交互待真机复核） |
| **iOS (`net11.0-ios`)** | `ios-simulator`（`macos-latest` + `xcode-27`） | `ios-arm64` 真机 AOT 链接 + `iPhone` 模拟器实跑 Metal 截屏通过（物理真机待真机复核） |
| **WebAssembly (`browser-wasm`)** | `wasm-publish`（`ubuntu-latest`）+ `pages.yml` | Release `EnableWasmTarget=true` 发布 0 警告、校验 `.wasm` 产物与 `wowui-skwasm.js` Bun 单测，并自动发布在线 Skwasm Playground 至 GitHub Pages |
| **IDE 扩展与提交守卫** | `vscode-extension` + `commit-attribution-guard` | Bun E2E + OPC `.vsix` 打包、VS 2026 VSIX 实机安装验收、全量提交零署名校验通过 |

### 4.3 `0.2.0-beta.1` Beta 就绪标准（已达成）

- [x] 核心运行时（`Core` / `Reactive` / `Style` / `Layout` / `Hosting` / `Router`）与 `.wowui` 语法冻结，全仓 0 警告 0 错误。
- [x] 全 33 个 NuGet 包与 5 套 `dotnet new` 模板锁步 `0.2.0-beta.1`，通过外部独立消费者与隔离自定义模板蜂巢端到端烟雾测试。
- [x] 全部 8 个组件与图标库通过实机 Vulkan GPU 审查并完成 `SemanticsTree` 无障碍覆盖。
- [x] 补齐多窗口、原生文件对话框、手动 FPS 锁、系统级 Drag & Drop、零反射 i18n、Flex/Grid RTL 与彩色 Emoji 回退。
- [x] 6/6 全平台 CI 矩阵与确定性像素视觉回归门禁持续全绿，Native AOT 0 `IL2xxx`/`IL3xxx` 警告且零 `SkiaSharp` 桌面污染。
- [x] 根目录 `LICENSE`（MIT）、`CHANGELOG.md`、在线 Skwasm Playground（`.github/workflows/pages.yml`）与 NuGet / VS Code / Visual Studio Marketplace 自动化发布流水线（`.github/workflows/release.yml`）齐备。

---

## 5. 发布检查清单（Release Checklist）

发布任何新版本前必须依次确认：

1. **同步版本号与变更记录**：
   - 更新 `Directory.Build.props` 的 `<Version>` 与 `<PackageReleaseNotes>`（遵循 SemVer 2.0）。
   - 同步更新 `templates/*/.template.config/template.json` 与 5 套模板 `.csproj` 版本（由 `PackagingVerificationTests` 自动守卫）。
   - 在根目录 [CHANGELOG.md](../CHANGELOG.md) 记录本版本条目与上游 `TD-10` 复查结论。
2. **提交规范审计**：确保 `git config core.hooksPath` 为 `.githooks`，且全部待发布提交通过 `.githooks/commit-msg` 零作者署名检查。
3. **全量本地校验**：
   ```powershell
   .\build\verify.ps1 -Gpu -Aot -Screenshot artifacts\verify\gpu.bmp
   .\build\check-visual-regression.ps1 -Configuration Release -NoBuild
   .\build\check-aot-budget.ps1
   ```
   确认完整重建 0 错误 0 警告、全部单元测试与 Release ZeroAlloc 套件通过、Native AOT 发布 0 个 `IL2xxx`/`IL3xxx` 警告、AOT 体积与冷启动达标、且 GPU 截屏与视觉回归门禁通过。
4. **NuGet 打包与 5 套模板实测**：
   ```powershell
   .\build\pack.ps1
   ```
   确认全部 **39 个 `.nupkg`** 与 **36 个 `.snupkg`** 产物完整、`WowUI` 顶层聚合包与 `WowUI.Core` 自动传递 `WowUI.Compiler`、`WowUI.Desktop.DevTools` 在 `Release` 发布下 0 开发期/编译期 DLL 残留，且仓库外单包消费者、桌面消费者与 5 模板隔离蜂巢全部通过 `[NuGetSmoke] PASS` / `[DesktopNuGetSmoke] PASS` / `[TemplatesSmoke] PASS`。
5. **CI 多平台矩阵通过**：确认 `.github/workflows/ci.yml` 全部 8 个作业（含 6 端构建、视觉回归门禁与 VS Code 扩展测试）全绿。
6. **发布与推送**：经仓库维护者明确批准后，通过 `build/push.ps1`（BaGetter 测试源）或推送 SemVer 标签触发 `.github/workflows/release.yml` 发布 NuGet 包、VS Code Marketplace 与 Visual Studio Marketplace 扩展，并确认 `.github/workflows/pages.yml` 刷新在线 Skwasm Playground。
