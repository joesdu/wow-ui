# WowUI

> 基于 **.NET 11 / C# 15**、**Native AOT / WASM-AOT 优先**、面向 **Windows / macOS / Linux / Android / iOS / WebAssembly** 六端的高性能原生声明式 UI 框架。

## 核心特性

- **React 风格声明式 `.wowui` 单文件组件 + 纯 C# 构建**：通过 Roslyn Incremental Source Generator 在编译期将 `.wowui` 降级为细粒度响应式保留树，无运行时模板解析与全量 VDOM GC 压力。
- **对标 Ant Design 的 Design Token 驱动 CSS-in-C#**：支持 `SeedToken -> Algorithm (Default/Dark/Compact) -> MapToken -> AliasToken -> ComponentToken` 三层派生体系、`ThemeHash` 缓存池、AOT 零反射 `Optional<T>` 主题局部覆盖，同时兼容 `.wowui` 内嵌 Token-CSS 与纯 C# 样式工厂。
- **原生高性能 GPU 渲染**：五大原生平台直连 **NImpeller（Flutter Impeller / Metal / Vulkan / GLES）**；WebAssembly 端通过统一 `DisplayList IR` 编码对接 **WebGPU / WebGL2**（零 HTML DOM 桥接）。
- **纯 C# 15 Flexbox/Grid 布局与 Arena 内存模型**：无跨 FFI 回调开销，全六端天然共享，内置 `RelayoutBoundary` 与 `RepaintBoundary`。
- **统一响应式编程**：内置 Glitch-Free Signal 内核，同时支持 **MVVM 编译期绑定**、**R3（AOT / WASM 首选）** 与 **Rx.NET（`System.Reactive`）**。
- **开箱即用的工具链与 F12 调试器**：
  - **共享 LSP 语言服务器（`WowUI.LanguageServer`）+ 共享 TextMate 语法（`tooling/grammars/`）**：同时支撑 **VS Code（`tooling/vscode-wowui`）** 与 **Visual Studio（`tooling/vs-wowui`）**。
  - **F12 级 UI 调试器（`WowUI.DevTools`）**：元素树与四层盒模型高亮审查、Token 实时调色换肤、6 阶段帧耗时火焰图与内存/GC/Arena/GPU 缓存遥测。

## 开发须知

- **从入门到精通教程**：[docs/tutorial/README.md](docs/tutorial/README.md)（10 章实战系列，从安装本地包、编写 `.wowui` 组件、构建桌面 APP 到组件库组合、复杂布局与 Native AOT 发布）
- **执行计划**：[docs/ROADMAP.md](docs/ROADMAP.md)（任务顺序、状态、验收标准、技术债、待决策事项）
- **架构设计**：[docs/ARCHITECTURE.md](docs/ARCHITECTURE.md)
- **组件与图标指南**：[docs/COMPONENTS.md](docs/COMPONENTS.md) · [docs/LUCIDE_ICONS.md](docs/LUCIDE_ICONS.md)（Lucide v1.94.0 原生 GPU 矢量图标库）
- **代理与贡献者约束**：[AGENTS.md](AGENTS.md)（包含禁止在 git 提交记录中写入作者署名的规定）
- 克隆后启用提交钩子：`git config core.hooksPath .githooks`

## 快速开始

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

- `src/WowUI.Core`：紧凑 `NodeArena`（SoA）、`NodeId`、组件基类、事件与生命周期。
- `src/WowUI.Reactive` / `WowUI.Reactive.R3` / `WowUI.Reactive.Rx` / `WowUI.Mvvm`：统一响应式内核、MVVM 零反射绑定、R3 & Rx.NET 适配。
- `src/WowUI.Style`：AntD 三层 Design Token、`FastColor` 色彩算法、`ThemeHash` 缓存池、CSS-in-C# 与动态内联样式槽。
- `src/WowUI.Layout`：纯 C# 高性能 Flexbox 布局引擎原型（支持 `RelayoutBoundary`）。
- `src/WowUI.Rendering.*`：`DisplayList IR`、6 阶段帧管线、NImpeller 原生渲染桥接与 WebGPU 二进制指令编码器。
- `src/WowUI.Platform.*`：六端抽象层与平台宿主骨架。
- `src/WowUI.Controls` / `src/WowUI.AntDesign`：基础原生控件原语与 Ant Design v5/v6 完整 70 组件库（详见 [docs/COMPONENTS.md](docs/COMPONENTS.md)）。
- `src/WowUI.Lucide.Icons`：基于 Lucide `v1.94.0` 的 2,199 个原生 GPU 矢量图标库（+ 325 别名），零运行时 XML/反射、三层按需 Native AOT Tree-Shaking（详见 [docs/LUCIDE_ICONS.md](docs/LUCIDE_ICONS.md)）。
- `src/WowUI.Compiler.Core` / `src/WowUI.Compiler`：共享 `.wowui` 词法/语法/Token-CSS 解析器与 Roslyn Incremental Source Generator。
- `src/WowUI.LanguageServer`：Native AOT 兼容的 LSP（`--stdio`）服务器。
- `src/WowUI.DevTools.Protocol` / `src/WowUI.DevTools`：F12 调试协议、零分配帧/内存采样器、盒模型高亮渲染器及本地调试服务。
- `tooling/grammars` / `tooling/vscode-wowui` / `tooling/vs-wowui`：VS Code 与 Visual Studio 语法高亮及 LSP 客户端插件。
