# WowUI 版本策略、包分层与 Native AOT 兼容性保证（Versioning & Packaging）

本文档定义 WowUI 的 **SemVer 2.0** 版本规范、27 个 NuGet 包的分层依赖拓扑、`WowUI.Compiler` 分析器传递约定、Native AOT / 裁剪兼容性承诺以及发布检查清单。

---

## 1. SemVer 2.0 版本策略

WowUI 严格遵循 [Semantic Versioning 2.0.0](https://semver.org/)，版本号在根目录 `Directory.Build.props` 的 `<Version>` 统一维护（所有 27 个 NuGet 包采用 **锁步版本（Lockstep Versioning）** 同步发布）：

| 阶段 | 版本格式 | 兼容性承诺 |
| :--- | :--- | :--- |
| **Alpha 预发布（当前）** | `0.1.0-alpha.N`（当前为 `0.1.0-alpha.1`） | 公开 API 与 `.wowui` 编译器细节仍在快速打磨，允许小版本间不兼容变更，但在变更记录中显式注明 |
| **Beta / RC 预发布** | `0.x.0-beta.N` / `1.0.0-rc.N` | 冻结核心运行时（`Core` / `Reactive` / `Style` / `Layout`）与 `.wowui` 语法，仅修缺陷与性能回归 |
| **稳定版 `1.0.0+`** | `MAJOR.MINOR.PATCH` | `PATCH` 仅含向后兼容缺陷修复；`MINOR` 仅增向后兼容功能；`MAJOR` 方可引入破坏性 API 变更（并至少提前一个 `MINOR` 标注 `[Obsolete]`） |

所有库包统一采用：
- **许可证**：`MIT`（`<PackageLicenseExpression>MIT</PackageLicenseExpression>`）
- **符号包**：所有运行时库同步产出 `.snupkg`（`<IncludeSymbols>true</IncludeSymbols>`、`<SymbolPackageFormat>snupkg</SymbolPackageFormat>`），仅纯分析器包 `WowUI.Compiler` 关闭 `.snupkg`
- **确定性构建**：`<Deterministic>true</Deterministic>`，CI 环境下自动开启 `<ContinuousIntegrationBuild>true</ContinuousIntegrationBuild>`
- **包内文档**：所有 `.nupkg` 均内置根 `README.md`（`<PackageReadmeFile>README.md</PackageReadmeFile>`）

---

## 2. NuGet 包分层与依赖图

WowUI 将全部 27 个可打包库划分为 6 个清晰层次（`samples/*`、`tests/*`、`benchmarks/*`、`tooling/*` 与独立 AOT CLI `WowUI.LanguageServer` 均通过 `Directory.Build.props` 设为 `<IsPackable>false</IsPackable>`）：

```mermaid
flowchart BT
    CORE["WowUI.Core"]
    REACTIVE["WowUI.Reactive"] --> CORE
    R3["WowUI.Reactive.R3"] --> REACTIVE
    RX["WowUI.Reactive.Rx"] --> REACTIVE
    MVVM["WowUI.Mvvm"] --> REACTIVE
    STYLE["WowUI.Style"] --> CORE
    LAYOUT["WowUI.Layout"] --> CORE
    LAYOUT --> STYLE

    RABS["WowUI.Rendering.Abstractions"] --> CORE
    RABS --> STYLE
    RABS --> LAYOUT
    RABS --> REACTIVE
    RIMP["WowUI.Rendering.Impeller"] --> RABS
    RWEB["WowUI.Rendering.Web"] --> RABS

    PABS["WowUI.Platform.Abstractions"] --> CORE
    PABS --> RABS
    PDESK["WowUI.Platform.Desktop"] --> PABS
    PDESK --> RIMP
    PMOB["WowUI.Platform.Mobile"] --> PABS
    PMOB --> RIMP
    PBROW["WowUI.Platform.Browser"] --> PABS
    PBROW --> RWEB

    CTRL["WowUI.Controls"] --> CORE
    CTRL --> REACTIVE
    CTRL --> MVVM
    CTRL --> STYLE
    CTRL --> LAYOUT
    CTRL --> PABS
    ANTD["WowUI.AntDesign"] --> CTRL
    ANTDM["WowUI.AntDesign.Mobile"] --> CTRL
    ANTDC["WowUI.AntDesign.Charts"] --> CTRL
    ANTDX["WowUI.AntDesign.X"] --> ANTD
    ANTDX --> CTRL
    ANTDW3["WowUI.AntDesign.Web3"] --> ANTD
    ANTDW3 --> CTRL
    LUCIDE["WowUI.Lucide.Icons"] --> CTRL
    ARC["WowUI.ArcDesign"] --> CTRL

    CCORE["WowUI.Compiler.Core"]
    COMP["WowUI.Compiler (Analyzer + buildTransitive)"]
    HR["WowUI.HotReload"] --> CCORE
    HR --> CORE
    HR --> REACTIVE
    HR --> STYLE

    DTP["WowUI.DevTools.Protocol"]
    DT["WowUI.DevTools"] --> DTP
    DT --> CORE
    DT --> STYLE
    DT --> LAYOUT
    DT --> REACTIVE
    DT --> RABS
```

### 2.1 全量 27 个 NuGet 包清单

| 分层 | Package ID | TFM | `.snupkg` | 关键第三方依赖 | 职责 |
| :--- | :--- | :--- | :-: | :--- | :--- |
| **核心与响应式** | `WowUI.Core` | `net11.0` | 是 | 无 | `NodeArena`（SoA）、`NodeId`、`WowComponent`、路由事件、`FocusManager`、`SemanticsTree` |
| | `WowUI.Reactive` | `net11.0` | 是 | 无 | Glitch-Free `Signal<T>`、`Computed<T>`、`ReactiveEffect`、`ReactiveScheduler` |
| | `WowUI.Reactive.R3` | `net11.0` | 是 | `R3` | **官方首选响应式流适配（`D-02`）**：零分配、Native AOT / WASM 优先，`WowUiR3FrameProvider`、`ToSignal`、`BindToSignal`、`DebounceFrame`、`SubscribeWith` |
| | `WowUI.Reactive.Rx` | `net11.0` | 是 | `System.Reactive` | **官方 Rx.NET 兼容包（`D-02`）**：面向既有 `System.Reactive` / ReactiveUI 代码库的帧调度器与 `ToSignal` 适配（零警告、完整支持） |
| | `WowUI.Mvvm` | `net11.0` | 是 | `CommunityToolkit.Mvvm`（透传源生成器） | 零反射多段属性路径绑定与异步命令桥接 |
| **样式与布局** | `WowUI.Style` | `net11.0` | 是 | 无 | AntD v5 三层 Design Token、`FastColor`、CSS-in-C#、位掩码选择器、动画引擎 |
| | `WowUI.Layout` | `net11.0` | 是 | 无 | 纯 C# W3C Flexbox L1、CSS Grid L1、Positioned L3、Overflow/Scroll、`LayoutCache` |
| **渲染层** | `WowUI.Rendering.Abstractions` | `net11.0` | 是 | `Sdcb.SimdCodecs.*`（7 模块化包） | `DisplayList` IR、6 阶段 `RenderFramePipeline`、富文本 IR、SIMD 图片解码 |
| | `WowUI.Rendering.Impeller` | `net11.0` | 是 | `Avalonia.NImpeller` | 五端原生 Vulkan/Metal/GLES 后端（`IVulkanSurfaceProvider` / `IMetalDrawableSource` / `IOpenGlesFramebufferProvider`）、RepaintBoundary 缓存、LRU 纹理与双线程光栅化 |
| | `WowUI.Rendering.Web` | `net11.0` | 是 | `SkiaSharp`（`net11.0-browser` 追加 `SkiaSharp.NativeAssets.WebAssembly`） | **WebAssembly 首选后端（`D-01`）**：`SkiaWasmRenderBackend` 消费全部 17 类 `DisplayList` 指令，保留 `WebGpuRenderBackend`（`WOW2`）二进制编解码向后兼容（严禁桌面包引用） |
| **平台宿主层** | `WowUI.Platform.Abstractions` | `net11.0` | 是 | 无 | 窗口、移动生命周期/触摸、剪贴板（`IClipboard`）、IME（`IImeBridge`）、无障碍（`IAccessibilityBridge`）契约 |
| | `WowUI.Platform.Desktop` | `net11.0` | 是 | 无（传递 Impeller） | **纯原生桌面宿主（`D-05`）**：Win32 HWND/Vulkan + macOS Cocoa/Metal + Linux Wayland/X11/Vulkan（零 SDL3 外部封装） |
| | `WowUI.Platform.Mobile` | `net11.0` | 是 | 无（传递 Impeller） | Android（`SurfaceView`/`ANativeWindow` + Vulkan/GLES 生命周期恢复）与 iOS（`UIView`/`CAMetalLayer` + 静态 `impeller.framework`），通过 `EnableMobileTargets=true` 开启条件目标 |
| | `WowUI.Platform.Browser` | `net11.0` | 是 | 无（传递 Web） | Browser / WebAssembly 宿主（`SkiaWasmRenderBackend`、`[JSImport]`/`wowui-skwasm.js`、隐藏 `<input>` IME、字体加载与 ARIA 投影），通过 `EnableWasmTarget=true` 开启条件目标 |
| **控件与组件库** | `WowUI.Controls` | `net11.0` | 是 | 无 | `ScrollView`、`VirtualListHost`、`OverlayPositioner`、`PortalOverlayManager`、`TextEditModel`、`DeclarativeUi` |
| | `WowUI.AntDesign` | `net11.0` | 是 | 无（传递 `WowUI.Controls`） | Ant Design v5/v6 完整 70 组件（102 组 `.wowui` + `.wowui.cs`）、57 组组件 Token 与 86 个内置图标 |
| | `WowUI.AntDesign.Mobile` | `net11.0` | 是 | 无（传递 `WowUI.Controls`，零桌面 AntD 依赖） | Ant Design Mobile v5 移动端 69 组件、`AdmThemeToken` 与 30 个移动端 GPU 矢量图标 |
| | `WowUI.AntDesign.Charts` | `net11.0` | 是 | 无（传递 `WowUI.Controls`） | 纯 C# 原生 GPU 矢量图表库（37 族 / 42 个图表类、`ChartContainer`、`ChartThemeToken`） |
| | `WowUI.AntDesign.X` | `net11.0` | 是 | 无（传递 `WowUI.AntDesign` / `WowUI.Controls`） | RICH AI 对话与 Agent 16 类组件及零反射流式 SDK（`XStream`/`XRequest`/`XAgent`/`XChatController`） |
| | `WowUI.AntDesign.Web3` | `net11.0` | 是 | 无（传递 `WowUI.AntDesign` / `WowUI.Controls`） | Web3 多链 dApp 12 个组件、6 大链族适配器基类与离线 `Web3MockAdapter` |
| | `WowUI.Lucide.Icons` | `net11.0` | 是 | 无（传递 `WowUI.Controls`） | Lucide `v1.94.0` 原生 GPU 矢量图标库（2,199 图标 + 325 别名，三层按需 Native AOT Tree-Shaking） |
| | `WowUI.ArcDesign` | `net11.0` | 是 | 无（传递 `WowUI.Controls`） | 276 个 C+D 组件、OKLCH 8 强调色、Compact/AntD 圆角与 Dock/Workflow/EditorsPro/AI/Blocks/Mobile 模块 |
| **编译器与工具** | `WowUI.Compiler.Core` | `netstandard2.0;net11.0` | 是 | 无 | `.wowui` 词法/语法/AST/LESS/CSS 属性目录与代码发射器 |
| | `WowUI.Compiler` | `netstandard2.0`（分析器） | 否 | 无（内置全部 Core 源码） | Roslyn 增量源生成器（`analyzers/dotnet/cs/WowUI.Compiler.dll` + `buildTransitive/WowUI.Compiler.props`） |
| | `WowUI.HotReload` | `net11.0` | 是 | 无 | Debug 双路径热重载（Release/AOT 静态裁剪） |
| | `WowUI.DevTools.Protocol` | `net11.0` | 是 | 无 | 源生成 JSON DevTools 协议 DTO |
| | `WowUI.DevTools` | `net11.0` | 是 | 无 | F12 调试代理、盒模型叠加层、帧与显存遥测、远程 HTTP 服务 |

> **CLI 与 IDE 插件分发**：`src/WowUI.LanguageServer`（`wowui-lsp`）以平台原生 Native AOT 二进制形式随 IDE 扩展（`tooling/vscode-wowui` `.vsix` 与 `tooling/vs-wowui` VSIX）分发，不作为库包上传 NuGet。

### 2.2 推荐消费者安装组合

- **跨平台共享 UI 组件库**：`WowUI.AntDesign` + `WowUI.Compiler`
- **原生桌面应用（Windows / macOS / Linux，`D-05`）**：`WowUI.AntDesign` + `WowUI.Platform.Desktop` + `WowUI.Compiler`
- **移动端应用（Android / iOS）**：`WowUI.AntDesign` + `WowUI.Platform.Mobile` + `WowUI.Compiler`（见 [CROSS_PLATFORM.md](CROSS_PLATFORM.md)）
- **WebAssembly 浏览器应用（Skwasm / Skia WASM，`D-01`）**：`WowUI.AntDesign` + `WowUI.Platform.Browser` + `WowUI.Compiler`（见 [CROSS_PLATFORM.md](CROSS_PLATFORM.md)）
- **响应式流生态（`D-02`）**：新项目推荐追加 `WowUI.Reactive.R3`；已有 Rx.NET / ReactiveUI 代码库追加官方兼容包 `WowUI.Reactive.Rx`
- **完整研发体验（+ 热重载与 F12 调试）**：在上述基础上追加 `WowUI.HotReload` + `WowUI.DevTools`
- **仅使用纯 C# 声明式 API（无 `.wowui`）**：`WowUI.AntDesign` + 对应平台包（若需自定义 `[DesignToken]`，追加 `WowUI.Compiler`）

---

## 3. `WowUI.Compiler` 打包与传递属性契约

`WowUI.Compiler.<version>.nupkg` 采用自包含 Roslyn 分析器布局：

```text
WowUI.Compiler.<version>.nupkg
├── README.md
├── WowUI.Compiler.nuspec               (无冗余运行时依赖)
├── analyzers/dotnet/cs/
│   └── WowUI.Compiler.dll              (已直接编入 WowUI.Compiler.Core 源码，杜绝 VBCSCompiler 缓存冲突)
└── buildTransitive/
    └── WowUI.Compiler.props            (自动向直接与传递消费者注入 **\*.wowui 的 AdditionalFiles 与 Watch)
```

消费者可通过 MSBuild 属性按需关闭默认收集：

```xml
<PropertyGroup>
  <EnableDefaultWowUiItems>false</EnableDefaultWowUiItems>
  <EnableDefaultWowUiWatchItems>false</EnableDefaultWowUiWatchItems>
</PropertyGroup>
```

---

## 4. Native AOT 与全量裁剪兼容性保证

1. **全库启用 AOT/Trim/SingleFile 分析器**：`Directory.Build.props` 对所有 `net11.0` 目标统一开启 `IsAotCompatible=true`、`EnableTrimAnalyzer=true`、`EnableSingleFileAnalyzer=true`，并在 `AnalysisLevel=latest-recommended` 下要求 **0 错误、0 警告**。
2. **零 `IL2xxx` / `IL3xxx` 警告红线**：禁止运行时反射（`GetType().GetProperty`、`Activator.CreateInstance`）、`Reflection.Emit`、`Expression.Compile()` 与 `dynamic`；JSON 统一走 `System.Text.Json` 源生成上下文；原生互操作统一采用 `[LibraryImport]`、`[UnmanagedCallersOnly]` 与 `[GeneratedComInterface]`。
3. **热重载零生产开销**：通过 `WowUI.HotReload.IsSupported` 特性开关（`<RuntimeHostConfigurationOption Include="WowUI.HotReload.IsSupported" Value="false" Trim="true" />`）在 Release / Native AOT 构建中彻底裁剪热重载与编译期解析依赖。
4. **实机验证范围声明**：截至 `0.1.0-alpha.1`，Windows `win-x64`（Vulkan + Native AOT 全部 4 目标）已完成全量实机验证；WebAssembly 后端已完成本机 `SkiaSharp` 全指令光栅化截屏与 Bun JS 宿主单测；macOS / Linux / Android / iOS 真机 GPU 与 `wasm-tools` `.wasm` 浏览器实跑在取得对应真机/工作负载前保持诚实标注（详见 [CROSS_PLATFORM.md](CROSS_PLATFORM.md) 与 [ROADMAP.md](ROADMAP.md)）。
5. **桌面 AOT 零 SkiaSharp 污染**：`SkiaSharp` 依赖仅存在于 `WowUI.Rendering.Web` 及传递引用它的浏览器宿主，所有桌面包与原生 AOT 产物均保持纯 `Avalonia.NImpeller` 依赖与严格体积预算。

---

## 5. 发布检查清单（Release Checklist）

发布任何新版本前必须依次确认：

1. **更新版本**：在 `Directory.Build.props` 更新 `<Version>`（遵循 SemVer 2.0）。
2. **提交规范审计**：确保 `git config core.hooksPath` 为 `.githooks`，且全部待发布提交通过 `.githooks/commit-msg` 零作者署名检查。
3. **全量本地校验**：
   ```powershell
   .\build\verify.ps1 -Gpu -Aot -Screenshot artifacts\verify\gpu.bmp
   ```
   确认完整重建 0 错误 0 警告、全部单元测试与 Release ZeroAlloc 套件通过、Native AOT 发布 0 个 `IL2xxx`/`IL3xxx` 警告且 GPU 截屏验收通过。
4. **NuGet 打包与独立外部消费者实测**：
   ```powershell
   .\build\pack.ps1
   ```
   确认全部 27 个 `.nupkg` 与 26 个 `.snupkg` 产物完整、`WowUI.Compiler` 含 `analyzers/dotnet/cs/WowUI.Compiler.dll` 与 `buildTransitive/WowUI.Compiler.props`，且仓库外独立 `.NET 11` 消费者项目通过 `[NuGetSmoke] PASS`。
5. **CI 多平台矩阵通过**：确认 `.github/workflows/ci.yml` 中零署名守卫、Windows x64 全量校验 + AOT + 打包、Linux/macOS 跨平台单测与 AOT `wowui-lsp` 发布、以及 VS Code 扩展 Bun CI 全部绿灯。
6. **推送包与符号**：按包层级顺序推送 `artifacts/nupkgs/*.nupkg` 与 `*.snupkg`（经仓库维护者明确批准后执行）。
