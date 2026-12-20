# WowUI

> 基于 **.NET 11 / C# 15**、**Native AOT / WASM-AOT 优先**、面向 **Windows / macOS / Linux / Android / iOS / WebAssembly** 六端的高性能原生声明式 UI 框架（当前版本：**`0.2.0-beta.7`** · [更新日志](CHANGELOG.md) · [MIT 许可证](LICENSE) · [在线 Skwasm Playground](https://joesdu.github.io/wow-ui/playground/)）。

## 核心特性

- **React 风格声明式 `.wowui` 单文件组件 + 纯 C# 构建**：通过 Roslyn Incremental Source Generator 在编译期将 `.wowui` 降级为细粒度响应式保留树，无运行时模板解析与全量 VDOM GC 压力。
- **对标 Ant Design 的 Design Token 驱动 CSS-in-C#**：支持 `SeedToken -> Algorithm (Default/Dark/Compact) -> MapToken -> AliasToken -> ComponentToken` 三层派生体系、`ThemeHash` 缓存池、AOT 零反射 `Optional<T>` 主题局部覆盖，同时兼容 `.wowui` 内嵌 Token-CSS 与纯 C# 样式工厂。
- **原生高性能 GPU 渲染**：五大原生平台直连 **Avalonia.NImpeller（Flutter Impeller / Metal / Vulkan / GLES）**；WebAssembly 端通过统一 `DisplayList IR` 接入 **Skwasm / SkiaSharp**（`D-01`，零 HTML DOM 桥接；保留 `WebGpuRenderBackend` 二进制编解码向后兼容，桌面 Native AOT 严禁引用 `SkiaSharp`）。
- **纯 C# 15 Flexbox / CSS Grid 布局与 Arena 内存模型**：无跨 FFI 回调开销，全六端天然共享，内置 `RelayoutBoundary`、`RepaintBoundary`、`direction: rtl` 布局镜像与懒加载彩色 Emoji 回退。
- **统一响应式编程与全端应用框架**：内置 Glitch-Free Signal 内核，同时支持 **MVVM 编译期绑定**、**R3（AOT / WASM 首选）** 与 **Rx.NET（`System.Reactive`）**；配套一站式全端宿主（`WowUI.Desktop` / `WowUI.Mobile` / `WowUI.Browser`）、零反射声明式路由（`WowUI.Router`）、多窗口管理、原生文件对话框、系统级 Drag & Drop、零反射 i18n 本地化与手动 FPS 锁（`TargetFps`）。
- **完整组件生态与 34 个锁步 NuGet 包**：内置 **8 大原生 GPU 组件与图标库**（`WowUI.Controls`、`WowUI.AntDesign` 70 组件 / 102 文件、`WowUI.ArcDesign` 276 组件、`WowUI.AntDesign.Mobile` 69 组件、`WowUI.AntDesign.Charts` 42 图表、`WowUI.AntDesign.X` 16 AI 组件、`WowUI.AntDesign.Web3` 12 多链组件、`WowUI.Lucide.Icons` 2,199 矢量图标 + 325 别名）、原生流式 Markdown / LaTeX / Mermaid 引擎（`WowUI.LiveMarkdown`）与 **5 套官方 `dotnet new` 脚手架模板（`WowUI.Templates`）**，全库接入响应式 `SemanticsTree` 无障碍树。
- **开箱即用的工具链与 F12 调试器**：
  - **共享 LSP 语言服务器（`WowUI.LanguageServer`）+ 实时分栏预览（`tooling/WowUI.PreviewHost`）+ 共享 TextMate 语法（`tooling/grammars/`）**：同时支撑 **VS Code（`tooling/vscode-wowui`）** 与 **Visual Studio（`tooling/vs-wowui`）**。
  - **F12 级 UI 调试器（`WowUI.DevTools`）与 Debug 双路径热重载（`WowUI.HotReload`）**：一行 `builder.UseDeveloperTools()` 开箱即用，Release / Native AOT 静态裁剪至零开销。

## 开发须知

- **在线体验（WebAssembly Skwasm）**：[WowUI Skwasm Playground](https://joesdu.github.io/wow-ui/playground/)（无需安装本地 SDK，浏览器直接体验原生 Skia WASM 渲染与交互）
- **从入门到精通教程**：[docs/tutorial/README.md](docs/tutorial/README.md)（10 章实战系列，从安装 NuGet 包、编写 `.wowui` 组件、构建桌面 APP 到组件库组合、复杂布局与 Native AOT 发布）
- **快速上手与版本包拓扑**：[docs/GETTING_STARTED.md](docs/GETTING_STARTED.md) · [docs/VERSIONING.md](docs/VERSIONING.md)（34 个 NuGet 包分层、SemVer 2.0 与 AOT 承诺）
- **更新日志与许可证**：[CHANGELOG.md](CHANGELOG.md) · [LICENSE](LICENSE)（MIT）
- **执行计划**：[docs/ROADMAP.md](docs/ROADMAP.md)（任务顺序、状态、验收标准、技术债、待决策事项）
- **架构设计**：[docs/ARCHITECTURE.md](docs/ARCHITECTURE.md)
- **组件与图标指南**：[docs/COMPONENTS.md](docs/COMPONENTS.md) · [docs/LUCIDE_ICONS.md](docs/LUCIDE_ICONS.md)（Lucide v1.94.0 原生 GPU 矢量图标库）
- **代理与贡献者约束**：[AGENTS.md](AGENTS.md)（包含禁止在 git 提交记录中写入作者署名的规定）
- 克隆后启用提交钩子：`git config core.hooksPath .githooks`

## 快速开始

### 通过官方 `dotnet new` 模板创建新项目

```powershell
# 安装官方 5 套项目模板包（wowui-desktop / wowui-antd / wowui-arc / wowui-mobile / wowui-wasm）
dotnet new install WowUI.Templates::0.2.0-beta.7

# 创建一个内置 Ant Design 与路由的桌面应用（可选 --fps vsync|60|120|144|uncapped）
dotnet new wowui-antd -n MyWowApp --fps 120
cd MyWowApp
dotnet run
```

### 从源码仓库构建与校验

```powershell
# 0. 一键校验：完整重建（警告视为错误）+ 测试 + 无头演示；-Gpu / -Aot 为可选的 GPU 与 AOT 验证
.\build\verify.ps1 -Gpu -Aot

# 1. 构建完整解决方案 (.NET 11)
dotnet build WowUI.slnx

# 2. 运行单元测试 (覆盖 Compiler / Reactive / Style / Layout / DevTools / LSP)
dotnet test WowUI.slnx

# 3. 运行桌面演示程序（同时输出实时 F12 调试遥测快照）
dotnet run --project samples/WowUI.Demo.Desktop

# 4. 启动 .wowui LSP 语言服务器（供 VS Code / Visual Studio 调试）
dotnet run --project src/WowUI.LanguageServer -- --stdio
```

## 启用移动端与 WebAssembly 工作负载

当前解决方案默认在仅安装 `.NET 11` 桌面 SDK 的环境下即可 100% 构建与测试。需要编译 Android / iOS / WebAssembly 平台产物时，运行：

```powershell
dotnet workload install android ios wasm-tools
```

然后构建时传入对应的启用属性：

```powershell
dotnet build src/WowUI.Platform.Mobile -p:EnableMobileTargets=true
dotnet build src/WowUI.Platform.Browser -p:EnableWasmTarget=true
```

## 工程结构

- `src/WowUI.Core`：紧凑 `NodeArena`（SoA）、`NodeId`、组件基类、路由事件、Drag & Drop、`SemanticsTree` 与零反射 i18n 基础契约。
- `src/WowUI.Reactive` / `WowUI.Reactive.R3` / `WowUI.Reactive.Rx` / `WowUI.Mvvm`：统一响应式内核、MVVM 零反射绑定、R3 & Rx.NET 适配。
- `src/WowUI.Style`：AntD 三层 Design Token、`FastColor` 色彩算法、`ThemeHash` 缓存池、CSS-in-C#、动画引擎与动态内联样式槽。
- `src/WowUI.Layout`：纯 C# 高性能 Flexbox L1 / CSS Grid L1 / Positioned L3 布局引擎（支持 `RelayoutBoundary` 与 `direction: rtl`）。
- `src/WowUI.Rendering.*`：`DisplayList IR`、6 阶段帧管线、`Sdcb.SimdCodecs` 图片解码、NImpeller 原生渲染桥接与 WebAssembly **Skwasm / SkiaSharp** 渲染后端（保留 WebGPU v2 二进制编解码兼容）。
- `src/WowUI.Platform.*` / `WowUI.Hosting` / `WowUI.Desktop` / `WowUI.Mobile` / `WowUI.Browser`：六端抽象层、原生平台宿主与基于 `Microsoft.Extensions.Hosting` 的全端一站式通用主机（含多窗口、原生文件对话框、系统拖放与 `.UseDeveloperTools()`）。
- `src/WowUI.Router`：零反射 Native AOT 声明式路由、嵌套 `<RouterOutlet />` 与同步/异步导航守卫。
- `src/WowUI.Controls` / `WowUI.AntDesign` / `WowUI.ArcDesign` / `WowUI.AntDesign.Mobile` / `WowUI.AntDesign.Charts` / `WowUI.AntDesign.X` / `WowUI.AntDesign.Web3` / `WowUI.Lucide.Icons`：8 大原生 GPU 组件与图标库（详见 [docs/COMPONENTS.md](docs/COMPONENTS.md) 与 [docs/LUCIDE_ICONS.md](docs/LUCIDE_ICONS.md)）。
- `src/WowUI.Compiler.Core` / `src/WowUI.Compiler`：共享 `.wowui` 词法/语法/Token-CSS/LESS 解析器与 Roslyn Incremental Source Generator。
- `src/WowUI.Templates` / `templates/`：官方 5 套 `dotnet new` 项目脚手架模板包（`wowui-desktop`、`wowui-antd`、`wowui-arc`、`wowui-mobile`、`wowui-wasm`）。
- `src/WowUI.LanguageServer`：Native AOT 兼容的 LSP v2（`--stdio`）服务器。
- `src/WowUI.HotReload` / `src/WowUI.DevTools.Protocol` / `src/WowUI.DevTools`：Debug 双路径热重载、F12 调试协议、应用内原生 GPU 调试面板、盒模型叠加层与远程调试服务。
- `tooling/WowUI.PreviewHost` / `tooling/grammars` / `tooling/vscode-wowui` / `tooling/vs-wowui`：双模实时分栏预览宿主、共享 TextMate 语法及 VS Code / Visual Studio 扩展。
