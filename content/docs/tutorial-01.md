# 第 01 章：认识 WowUI 与核心设计思路

在动手写第一行代码之前，用几分钟理解 **WowUI 为什么这样设计**，会让你后面写 `.wowui` 组件、设计布局、调优性能时少走很多弯路。

---

## 1.1 WowUI 是什么？

WowUI 是一个基于 **.NET 11 / C# 15（`LangVersion=preview`）**、**Native AOT / WASM-AOT 优先**的声明式 GPU UI 框架，目标覆盖 **Windows、macOS、Linux、Android、iOS、WebAssembly** 六个平台。

它融合了几种成熟前端与原生 UI 的优点：

- **开发体验像 React + Vue SFC**：用 `.wowui` 单文件组件把逻辑、模板和样式写在一起（也完全支持纯 C# `DeclarativeComponent` 写法）。
- **样式体系对标 Ant Design v5/v6**：使用 `SeedToken → Algorithm → MapToken → AliasToken → ComponentToken` 的三层 Design Token，原生支持亮色、暗色、紧凑密度与局部嵌套换肤。
- **状态管理兼顾现代与传统**：内置 Glitch-Free Signal 内核，同时无缝接入 **R3（首选）**、**Rx.NET（兼容）** 和 **CommunityToolkit.Mvvm**。
- **底层渲染走原生 GPU**：五个原生平台直连 **Avalonia.NImpeller（Flutter Impeller）**（Vulkan / Metal / OpenGL ES）；WebAssembly 端通过同一套 `DisplayList IR` 接入 **Skwasm / SkiaSharp**，不生成业务 HTML DOM。

---

## 1.2 为什么要坚持五项核心设计原则？

很多跨平台 UI 框架在试图同时做到「类 React 语法 + CSS 样式 + MVVM/Rx + Native AOT + 120fps」时，容易掉进三个坑：**全量 Virtual DOM Diff 的 GC 压力**、**运行时解析 CSS 字符串的开销**、以及**反射绑定破坏 AOT 裁剪**。

WowUI 在架构层从源头上避开了这三点：

1. **React 语法外壳，细粒度响应式内核（Retained Tree + Signals）**
   你写起来像声明式 JSX，但 `WowUI.Compiler`（Roslyn 增量源生成器）在**编译期**就把模板拆解成「静态保留节点骨架」和「细粒度动态绑定槽」。某个 `Signal<int>` 变化时，只原地更新绑定的那个文本节点或样式位，**不会**每帧重建整棵对象树。
2. **AOT 零反射（Zero Reflection, Zero IL Emit）**
   模板编译、CSS 样式表、自定义 `[DesignToken]` 局部覆盖（`*TokenPatch`）、MVVM 多段属性路径（`ViewModel.Profile.DisplayName`）与 JSON 协议全部在编译期生成强类型 C# 代码，满足 `IsAotCompatible=true` 与 `EnableTrimAnalyzer=true`。
3. **面向数据的紧凑内存模型（`NodeArena`）**
   UI 节点不再是 WPF/Avalonia 那种沉重的对象图，而是存放在连续结构体数组（SoA）中的轻量数据，对外通过带代数防悬空的 32 位句柄 **`NodeId`**（24 位索引 + 8 位代数）访问。
4. **Token 驱动的原生 CSS-in-C#（无字符串往返）**
   `<style scoped lang="less" token="AliasToken">` 在编译期直接翻译为强类型样式工厂函数，选择器降级为整型原子（`CssAtomRegistry`）与位掩码；运行时按 `(ThemeHash, ComponentKey, ComponentTokenHash)` 缓存，同类组件即使挂载一万次也只求值一次样式表。
5. **纯 C# 布局 + 统一 `DisplayList IR` 渲染管线**
   布局引擎（`WowUI.Layout`）用纯 C# 实现 Flexbox L1 / CSS Grid L1 / 定位与滚动，直接读取 `NodeArena`，彻底避免了 Rust/C++ 布局引擎回调原生文本测量时的跨 FFI 乒乓开销。

> [!TIP]
> **理解这两层样式通道会极大提升你的调优直觉**：
> - **Layer 1（共享样式表 `StyleSheetHandle`）**：负责主题、伪类（`:hover`/`:active`/`:focus`/`:disabled`）与组件变体；切换主题只需重新求值**已挂载的组件种类**（$O(K)$），而不是遍历上万个节点。
> - **Layer 2（高频内联快车道 `style:*`）**：`style:translateX`、`style:translateY`、`style:opacity` 只标记 `DirtyFlags.Compositor`，**跳过样式重建、跳过布局、跳过重绘**，直接改 GPU 合成矩阵。

---

## 1.3 整体分层与一帧是如何画出来的？

```mermaid
flowchart TD
    DEV[".wowui 组件 / 纯 C# DeclarativeComponent"] --> COMP["WowUI.Compiler (Roslyn 编译期源生成器)"]
    COMP --> CORE["WowUI.Core (NodeArena / WowComponent / 事件 / 焦点 / 语义树)"]
    REACTIVE["WowUI.Reactive (+ R3 / Rx / Mvvm)"] -->|"O(1) 精确更新槽"| CORE
    STYLE["WowUI.Style (Design Token / CSS-in-C# / 动画)"] --> CORE
    CORE --> LAYOUT["WowUI.Layout (纯 C# Flexbox / CSS Grid / 定位 / 缓存)"]
    LAYOUT --> PIPELINE["WowUI.Rendering.Abstractions (DisplayList IR + RenderFramePipeline)"]
    PIPELINE --> IMP["WowUI.Rendering.Impeller (NImpeller: Vulkan / Metal / GLES)"]
    PIPELINE --> WEB["WowUI.Rendering.Web (Skwasm / SkiaSharp, 保留 WOW2 协议)"]
    IMP --> DESK["WowUI.Platform.Desktop / Mobile"]
    WEB --> BROW["WowUI.Platform.Browser"]
```

每一帧 `RenderFramePipeline.TickFrame(...)` 会按清晰顺序推进 6 个阶段：

1. **输入与事件**：原生窗口收集鼠键/滚轮/IME/缩放事件，经 `HitTest` 分发并更新 `:hover` / `:active` / `:focus` 状态标志。
2. **响应式刷新（Reactive Flush）**：`ReactiveScheduler` 按拓扑顺序批量求值 `Computed` 与 `Effect`，写入节点脏标记。
3. **增量样式计算**：`StyleResolver.ResolveDirtyTree` 仅重算标脏 `DirtyFlags.Style` 的节点。
4. **增量布局**：`FlexLayoutEngine` / `GridLayoutEngine` 仅重排脏子树，遇到 `RelayoutBoundary` 即截断冒泡。
5. **录制 `DisplayList`**：仅重录标脏的 `RepaintBoundary` 子树；未变化子树直接复用不可变 `DisplayList`。
6. **GPU 提交与呈现**：交由 `ImpellerRenderBackend`（桌面默认 `DualThreadPipelined` 双线程流水线）或 `SkiaWasmRenderBackend`（浏览器默认 `SingleThreaded`）提交绘制；**当没有任何脏标记时，直接跳过绘制（空闲休眠）**。

---

## 1.4 仓库的 38 个可打包 NuGet 包全景图

`src/` 目录下共有 39 个 `.csproj` 项目：其中 **`WowUI.LanguageServer`** 是随 IDE 扩展分发的独立 Native AOT 可执行程序（`wowui-lsp`），其余 **38 个**全部配置为锁步版本（当前 **`0.2.1`**）的可打包 NuGet 包（含对标 `Avalonia` 的顶层核心聚合包 **`WowUI`**、35 个 `.snupkg` 符号包、纯分析器包 `WowUI.Compiler` 与模板包 `WowUI.Templates`）：

| 分层 | 包名 | 职责说明 |
| :--- | :--- | :--- |
| **顶层跨平台核心包**（1） | **`WowUI`** | **对标 `Avalonia` 的单包聚合入口**：单包聚合平台无关核心框架（`Core`/`Reactive`/`Mvvm`/`Style`/`Layout`/`Controls`/`Hosting`）并自动传递 `.wowui`、`[DesignToken]` 与 MVVM 源生成器，零平台后端污染、零额外空壳 DLL |
| **核心与响应式**（5） | `WowUI.Core` | `NodeArena`、`NodeId`、`WowComponent`、路由事件、`FocusManager`、`SemanticsTree`、`[WowPreview]`；含 `buildTransitive/WowUI.Core.props` & `.targets` 并从根节点传递 `WowUI.Compiler` |
| | `WowUI.Reactive` | Glitch-Free `Signal<T>`、`Computed<T>`、`ReactiveEffect`、`ReactiveScheduler`、`Batch()` |
| | `WowUI.Reactive.R3` | **官方首选流适配（`D-02`）**：零分配、AOT 与单线程 WASM 优先，`WowUiR3FrameProvider` 等 |
| | `WowUI.Reactive.Rx` | **官方兼容流适配（`D-02`）**：`System.Reactive` / ReactiveUI 桥接，`WowUiRxFrameScheduler` |
| | `WowUI.Mvvm` | 透传 `CommunityToolkit.Mvvm 8.4.2`，提供零反射属性链观察与 `ICommand` 绑定 |
| **样式与布局**（2） | `WowUI.Style` | AntD 三层 Token、`FastColor`、`ThemeSwitchCoordinator`、CSS-in-C#、动画控制器、SVG 路径解析 |
| | `WowUI.Layout` | 纯 C# Flexbox L1、CSS Grid L1、定位 L3、层叠 `LayoutStacking`、测量缓存与 `RelayoutBoundary` |
| **渲染层**（4） | `WowUI.Rendering.Abstractions` | `DisplayList IR`、`RenderFramePipeline`、可插拔 `IWowUIRenderBackendFactory`、富文本 IR、`Sdcb.SimdCodecs 2.1.0` 图像解码 |
| | `WowUI.Rendering.Gpu` | 全六端默认 `1x` 解析 SDF 硬件 GPU 渲染引擎（Win32 D3D11 + DirectWrite / Apple Metal + CoreText / Linux·Android GLES 3.0 + `mmap` `.ttc` / Browser WebGL 2.0 + `Canvas2D`） |
| | `WowUI.Rendering.Impeller` | 可选按需 `Avalonia.NImpeller` 后端（`UseImpeller()`），覆盖 Vulkan / Metal / OpenGL ES |
| | `WowUI.Rendering.Web` | 可选按需 `SkiaWasmRenderBackend`（`UseSkiaWasm()`，`SkiaSharp`）与 `WebGpuRenderBackend`（`WOW2` 协议）；**桌面 AOT 严禁引用** |
| **平台宿主层**（4） | `WowUI.Platform.Abstractions` | 窗口、无边框标题栏选项、剪贴板、文件对话框、外部拖放、IME、无障碍、托盘、通知契约 |
| | `WowUI.Platform.Desktop` | 纯原生 `[LibraryImport]` 桌面宿主（Win32+Vulkan / Cocoa+Metal / Wayland·X11+Vulkan） |
| | `WowUI.Platform.Mobile` | Android（Vulkan/GLES）与 iOS（Metal + `impeller.framework`）宿主（条件目标） |
| | `WowUI.Platform.Browser` | WebAssembly 浏览器宿主（`[JSImport]` + `wowui-skwasm.js`）（条件目标） |
| **一站式应用宿主与路由**（5） | `WowUI.Hosting` | 平台无关通用主机契约（`IWowUIBuilder`、`IWowUIDesignSystem`、`WowUIContext` 与响应式 i18n `.UseLocalization()`） |
| | `WowUI.Desktop` | 桌面一站式宿主（`WowUIDesktopApplication`、DI/配置/日志、多窗口、手动 FPS 锁、`.UseDeveloperTools()` 与传递 `WowUI.Compiler`） |
| | `WowUI.Mobile` | 移动端一站式宿主（`WowUIMobileApplication`、DI、触控路由、安全区/软键盘同步与传递 `WowUI.Compiler`） |
| | `WowUI.Browser` | 浏览器 Skwasm 一站式宿主（`WowUIBrowserApplication`、DI、`rAF` 合并循环、ARIA 镜像与传递 `WowUI.Compiler`） |
| | `WowUI.Router` | 零反射 Native AOT 声明式路由（静态路由表、路径/查询参数、嵌套 `<RouterOutlet />`、同步/异步守卫与 `.UseRouter()`） |
| **基础控件与 UI 生态**（9） | `WowUI.Controls` | 滚动、虚拟列表、弹层定位、Portal 浮层栈、文本编辑状态机、`DeclarativeComponent` / `Ui.*`、`FontIcon` / `SvgIcon` |
| | `WowUI.LiveMarkdown` | 原生 GPU 流式 Markdown 渲染器与编辑器（17 语言代码高亮、纯 C# LaTeX、GPU Mermaid 与异步图片加载） |
| | `WowUI.AntDesign` | Ant Design v5/v6 完整 70 组件（102 组 `.wowui` + `.wowui.cs`、57 组 `[DesignToken]`、86 图标、无边框标题栏） |
| | `WowUI.Lucide.Icons` | 上游 Lucide `v1.94.0` 全量 2,199 个矢量图标 + 325 别名（与 AntD 解耦，三层按需树摇） |
| | `WowUI.ArcDesign` | 另一套完整设计系统（276 个 C+D 组件、OKLCH 强调色、Compact/AntD 圆角、Dock/Workflow/EditorsPro/AI/Blocks/Mobile） |
| | `WowUI.AntDesign.Mobile` | 移动端组件库（69 个官方组件，零桌面 `WowUI.AntDesign` 依赖） |
| | `WowUI.AntDesign.Charts` | 原生 GPU 矢量图表库（37 族 / 42 个图表类，零第三方图表依赖） |
| | `WowUI.AntDesign.X` | AI 对话 / Agent 组件库（RICH 范式 16 类组件 + `XStream`/`XRequest`/`XAgent`/`XChatController`） |
| | `WowUI.AntDesign.Web3` | 多链 dApp 组件库（12 组件 + 6 大链族适配器 + `Web3MockAdapter`） |
| **编译器、模板与工程工具**（8） | `WowUI.Compiler.Core` | `.wowui` 词法/语法/AST、LESS 预处理器、CSS 属性目录、SVG 子集解析器（`netstandard2.0;net11.0`，供 LSP/HotReload/PreviewHost 复用） |
| | `WowUI.Compiler` | Roslyn 增量源生成器 + 互操作分析器（`analyzers/dotnet/cs/` + `buildTransitive/WowUI.Compiler.props`，自动随全系包传递，0 运行时 DLL） |
| | `WowUI.Desktop.DevTools` | 桌面端 Debug 热重载与 F12 自动挂接包（Release 构建/发布自动从输出目录与 `deps.json` 完全剥离） |
| | `WowUI.Mobile.DevTools` | 移动端 Debug 远程 Chrome F12 自动挂接包（Release 自动 0 DLL 剥离） |
| | `WowUI.Templates` | 官方 5 套 `dotnet new` 项目脚手架模板包（`wowui-desktop`、`wowui-antd`、`wowui-arc`、`wowui-mobile`、`wowui-wasm`） |
| | `WowUI.HotReload` | Debug 双路径热重载（Release / Native AOT 静态裁剪至零开销） |
| | `WowUI.DevTools.Protocol` | F12 调试协议 DTO（`System.Text.Json` 源生成） |
| | `WowUI.DevTools` | F12 调试代理、盒模型叠加层、应用内调试面板 `InAppDevToolsPanel`、远程 HTTP/WS 服务 |

> [!IMPORTANT]
> **新手起步方式**：
> - **最快方式（推荐）**：运行 `dotnet new install WowUI.Templates::0.2.1` 生成 `wowui-antd` / `wowui-desktop` 项目；跨平台 UI 类库只需引用 **1 个包** `WowUI`（或 1 个组件库 `WowUI.AntDesign` / `WowUI.ArcDesign`），桌面宿主只需引用 `WowUI.Desktop`（+ 可选 `WowUI.Desktop.DevTools`），后续直接在 IDE NuGet 管理器一键升级版本。
> - **本教程底层拆解方式**：为了带你透彻理解窗口、管线与渲染循环的每一步，第 02～04 章仅引用 `WowUI.AntDesign` 与 `WowUI.Platform.Desktop`（`WowUI.Compiler` 源生成器与核心运行时已通过 `WowUI.Core` 自动传递，无需单独安装 `WowUI.Compiler`）。

---

## 1.5 关于跨平台验证与当前边界

在开始动手前，先了解仓库当前各平台的实际验证状态（遵循诚实原则，详见 [docs/CROSS_PLATFORM.md](../CROSS_PLATFORM.md)）：

- **Windows（`win-x64`）**：已在本地开发机完成 Debug/Release 完整重建、Vulkan GPU 实机渲染、Native AOT 发布与门禁、NuGet 打包、外部消费者烟雾测试和 Visual Studio 2026 扩展安装验证。
- **Linux / macOS / Android / iOS / WebAssembly**：仓库已提供完整实现与构建参数；其中 macOS（`osx-arm64`）、iOS（`iossimulator-arm64`）、Linux（`linux-x64`）、Android 与 WebAssembly 已在对应环境或云端完成验收，但在没有对应硬件/工作负载的 Windows 本机上运行时，会走 `--headless` 无头模式或需要安装对应工作负载后再交叉构建。

---

## 下一章

现在你已经清楚 WowUI 的设计脉络了。下一步进入 [第 02 章：开发环境准备与包安装](02-environment-and-packages.md)，检查工具链并把 WowUI 包安装到你的第一个独立项目中。
