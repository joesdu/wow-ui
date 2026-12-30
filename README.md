# WowUI

**简体中文** | [English](README.en.md)

[![.NET 11](https://img.shields.io/badge/.NET-11%20%7C%20C%23%2015-512BD4?logo=dotnet)](https://dotnet.microsoft.com/)
[![Version](https://img.shields.io/badge/version-0.2.1-1677FF)](CHANGELOG.md)
[![License: MIT](https://img.shields.io/badge/license-MIT-22C55E)](LICENSE)
[![Platforms](https://img.shields.io/badge/platforms-Win%20%7C%20macOS%20%7C%20Linux%20%7C%20Android%20%7C%20iOS%20%7C%20WASM-0EA5E9)](docs/CROSS_PLATFORM.md)
[![Online Playground](https://img.shields.io/badge/Playground-WASM%20Live-F59E0B)](https://joesdu.github.io/wow-ui/playground/)

> 基于 **.NET 11 / C# 15**、**Native AOT / WASM-AOT 优先**、采用**全六端统一可插拔硬件 GPU 渲染架构**（面向 **Windows / macOS / Linux / Android / iOS / WebAssembly**）的高性能原生 GPU 声明式 UI 框架。<br />
> [在线 WebAssembly Playground](https://joesdu.github.io/wow-ui/playground/) · [从入门到精通教程](docs/tutorial/README.md) · [GitHub Releases](https://github.com/joesdu/wow-ui/releases) · [更新日志](CHANGELOG.md)

---

## 目录

- [核心特点](#核心特点)
- [快速入门](#快速入门)
  - [1. 环境准备](#1-环境准备)
  - [2. 安装 IDE 插件（Visual Studio / VS Code `v0.4.2`）](#2-安装-ide-插件visual-studio--vs-code-v042)
  - [3. 安装项目模板并创建应用](#3-安装项目模板并创建应用)
  - [4. 引用 NuGet 包与切换渲染引擎（类 Avalonia 标准模式）](#4-引用-nuget-包与切换渲染引擎类-avalonia-标准模式)
  - [5. 开发调试、热重载与发布事项](#5-开发调试热重载与发布事项)
- [`.wowui` 语法特点](#wowui-语法特点)
- [渲染原理与核心架构](#渲染原理与核心架构)
  - [总体分层架构](#总体分层架构)
  - [六阶段按需 GPU 渲染管线](#六阶段按需-gpu-渲染管线)
  - [六端可插拔图形、排版与窗口后端矩阵](#六端可插拔图形排版与窗口后端矩阵)
  - [Design Token 与双层按需样式引擎](#design-token-与双层按需样式引擎)
  - [面向数据的 `NodeArena` 与纯 C# 布局引擎](#面向数据的-nodearena-与纯-c-布局引擎)
  - [单核多前端响应式架构](#单核多前端响应式架构)
- [实测性能、内存与 Native AOT 基线](#实测性能内存与-native-aot-基线)
- [组件生态与工程结构](#组件生态与工程结构)
- [从源码构建与验证](#从源码构建与验证)
- [文档导航](#文档导航)

---

## 核心特点

- **编译期声明式 `.wowui` 单文件组件（零运行时模板解析、零 VDOM Diff）**：通过 Roslyn 增量源生成器（`WowUI.Compiler`）在编译期将 `.wowui`（支持推荐 C+D `@component`、经典三段式及纯 C# `DeclarativeUi` 双向无缝混用）降级为「静态保留节点骨架（Retained Tree）+ 细粒度响应式绑定槽（Effect Slots）」，兼顾 React/Vue 的直观开发体验与 Native AOT 零反射性能。
- **全六端统一可插拔硬件 GPU 渲染架构（默认 `< 100 MB` 轻量 `WowUI.Rendering.Gpu` + 按需 `Impeller` / `SkiaWasm`）**：
  - **六端默认零外部原生库依赖（`WowUI.Rendering.Gpu`）**：桌面（`WowUI.Desktop`）、移动（`WowUI.Mobile`）与浏览器（`WowUI.Browser`）统一默认搭载 `1x` 单采样解析 SDF 硬件 GPU 引擎——直连 Windows **Direct3D 11 + 预编译 DXBC + DirectWrite**、macOS / iOS **Metal + CoreText**、Linux / Android **OpenGL ES 3.0 + `mmap` `.ttc`/COLR TrueType**、WebAssembly **WebGL 2.0 + `Canvas2D` 原生系统字体动态图集**。桌面硬件 GPU 专用工作集常态仅 **`30–64 MB`**（2K 全屏下亦 `< 100 MB`），Windows 单文件 AOT 零外部 DLL，Android `arm64-v8a` NativeAOT APK 仅 **`5.70 MB`**，WASM **`0 KB` 字体下载**。
  - **统一 19 类 `DisplayList IR` 与一行代码按需插拔**：通过 `IWowUIRenderBackendFactory` SPI，可按需安装独立包切换至 **`WowUI.Rendering.Impeller`（`builder.UseImpeller()`，Flutter Impeller Vulkan/Metal/GLES 预编译着色器）**、**`WowUI.Rendering.Web`（`builder.UseSkiaWasm()`，Skwasm / SkiaSharp）** 或自定义 `builder.UseRenderBackend(...)`；Native AOT 下未使用的渲染引擎自动静态裁剪至 **0 字节**。
- **对标 Ant Design 的 Design Token 驱动 CSS-in-C# 与现代 CSS / LESS 引擎**：内置 `SeedToken -> Algorithm (Default/Dark/Compact) -> MapToken -> AliasToken -> ComponentToken` 三层派生、样式声明冷热分层（`~208 B`）、五大设计系统组件样式表**挂载时按需注册**与源生成零反射 `*TokenPatch`；支持完整编译期 LESS 函数库 / Mixin Guards / Maps、运行时继承 `--*` 自定义属性与全量 135 属性 `var()`、`@media` Level 4 范围查询、`vw`/`vh` 与 `min()`/`max()`/`clamp()`、`@keyframes` / `transition` 动画，万节点亮/暗换肤仅 `~1.15 ms / 0 B`。
- **纯 C# 数据导向布局引擎与紧凑 `NodeArena`（SoA）**：内置 W3C Flexbox L1、CSS Grid L1（含 `grid-template-areas`、`auto-fit`/`auto-fill`、`dense`）、Positioned L3（含 `sticky` 与滚动裁剪容器内 `fixed` 浮层逃逸）、`align-items: baseline`、`RelayoutBoundary`、9-slot 测量缓存、`direction: rtl` 镜像及自顶向下逆层叠剪枝 `HitTest`（2,375 节点单次命中 `~20.9 μs / 0 B`），全六端零 FFI 跨界文本测量乒乓开销。
- **单核多前端响应式体系**：底层基于 Glitch-Free Push-Pull Signal DAG，同时原生兼容 **R3（`WowUI.Reactive.R3` + `builder.UseR3()`，按窗口隔离帧驱动、空载 0% CPU，AOT / 单线程 WASM 官方首选）**、**编译期零反射 MVVM（`CommunityToolkit.Mvvm`）** 与 **Rx.NET（`WowUI.Reactive.Rx`）**。
- **完整组件生态与 38 个锁步 NuGet 包（类 Avalonia 单包开箱编译）**：安装顶层核心聚合包 **`WowUI`**、一站式宿主包（`WowUI.Desktop` / `WowUI.Mobile` / `WowUI.Browser`）或任意 UI 组件库均自底向上自动传递编译期源生成器（`WowUI.Compiler` + `CommunityToolkit.Mvvm`），跨平台类库或插件仅需安装 **1 个包** 即可编译 `.wowui`，且 `WowUI.Desktop.DevTools` / `WowUI.Mobile.DevTools` 在 Release 构建与发布时自动剥离至 **0 个编译期/开发期 DLL**；内置 8 大原生 GPU 组件与图标库（`WowUI.Controls`、`WowUI.AntDesign` 70 组件 / 102 文件、`WowUI.ArcDesign` 276 组件、`WowUI.AntDesign.Mobile` 69 组件、`WowUI.AntDesign.Charts` 42 图表、`WowUI.AntDesign.X` 16 AI 组件、`WowUI.AntDesign.Web3` 12 多链组件、`WowUI.Lucide.Icons` 2,199 矢量图标 + 325 别名）、流式原生 GPU Markdown/LaTeX/Mermaid 引擎（`WowUI.LiveMarkdown`，27 语言高亮、流式同步提速 `52x–116x`）、零反射声明式路由（`WowUI.Router`）与 5 套官方 `dotnet new` 模板（`WowUI.Templates`）。
- **双 IDE 进程内 Roslyn 实时设计器（`v0.4.2`）与浏览器级 F12 DevTools v2 工作台**：
  - **Visual Studio 2022/2026 & VS Code 扩展 `v0.4.2`**：共享 Native AOT 语言服务器（`wowui-lsp`，`4.84 MB`）与集成**进程内有状态 Roslyn 增量热编译器**的实时预览宿主（`WowUI.PreviewHost`）——未保存的 `<template>` / `<script>` / `@param` / `.wowui.cs` 编辑无需落盘或启动 `dotnet build`，直接内存热编译进入可交互 `LIVE` 模式（中位 `~243 ms`，提速 `26.1x`，零 `bin/*.dll` 文件锁，支持无 `.csproj` 独立 `.wowui` 直编），配备双端保留焦点的交互式 **`Props (N · M*)` 控制面板**（`0.57 ms` 实时更新 `Signal<T>`）、设计时智能注水与零 PNG 四层矢量盒模型。
  - **F12 DevTools v2 工作台**：一行 `builder.UseDeveloperTools()` 接入 Debug 双路径热重载与应用内停靠 / 独立原生 GPU 窗口（`Win↗` / `DockIn`）/ 远程浏览器（含移动端 `adb forward`）F12 调试器——支持编译期零反射 `@param` & `Signal<T>` 实时编辑、临时预览与数值 Scrubbing、鼠标滚轮重叠层穿透拾取、业务弹层与动画时钟冻结单步，以及带 `.wowui:line` 源码直跳和一键导出 AI 诊断 Markdown 的 `Changes` 变更账本（Release / Native AOT 自动零字节裁剪）。

---

## 快速入门

### 1. 环境准备

| 依赖项 | 最低要求 | 用途说明 |
| :--- | :--- | :--- |
| **.NET 11 SDK** | `11.0.100+`（`LangVersion=preview`） | 构建、运行、单元测试与 NuGet 打包 |
| **原生图形运行时** | 系统内置 D3D11（Win）/ Metal（Mac·iOS）/ GLES 3.0（Linux·Android）/ WebGL 2.0（WASM） | 默认 `WowUI.Rendering.Gpu` 开箱即用；按需 `UseImpeller()` 在 Win/Linux/Android 需 Vulkan（无 GPU 环境可用 `--headless`） |
| **Visual Studio C++ 生成工具** | 可选（Windows Native AOT 链接所需） | 发布 `<PublishAot>true</PublishAot>` 单文件原生程序 |
| **移动端 / WASM 工作负载** | 可选（`android` / `ios` / `wasm-tools`） | 构建 Android、iOS 或 WebAssembly 目标时按需安装（已装 `android` 时自动激活 VS F5 设备下拉栏） |

---

### 2. 安装 IDE 插件（Visual Studio / VS Code `v0.4.2`）

每次发版 CI 会自动编译 **Visual Studio VSIX** 与三平台 **VS Code VSIX**（均内嵌对应平台的 Native AOT `wowui-lsp` 语言服务器与集成进程内 Roslyn 热编译器的 `wowui-preview-host` 实时设计器宿主），并上传至 [GitHub Releases](https://github.com/joesdu/wow-ui/releases) 资产列表。

#### Visual Studio 2022 / 2026（`amd64`）

1. 前往 [GitHub Releases](https://github.com/joesdu/wow-ui/releases) 下载 `WowUI.VisualStudio-<version>.vsix`（当前扩展版本 `0.4.2`）。
2. 关闭 Visual Studio 后**双击 `.vsix` 文件**完成安装（支持原位覆盖升级，无需先卸载旧版）。
3. 打开任意 `.wowui` 文件即可获得：
   - TextMate 语法高亮与 LSP v2 增量智能感知（自动 `@using`、跨文件 C# 补全、基类继承参数识别、键入 `;`/`}`/`Enter` 格式化、F2 跨区重命名）；
   - 编辑器内可拖拽四向分屏的**实时交互设计器**：未保存的 `<script>` / `<template>` / `@param` 变更自动在进程内通过 Roslyn 热编译为 `LIVE` 实例并保留已修改信号状态，顶栏 **`Props (N · M*)`** 打开 Fluent 侧边属性抽屉实时调节 `@param` 与 `Signal<T>`，开启 **Inspect** 即享零 PNG 矢量盒模型悬停与点击跳源码。

#### VS Code（`^1.95.0`）

1. 前往 [GitHub Releases](https://github.com/joesdu/wow-ui/releases) 按操作系统下载对应 `.vsix`：
   - Windows x64：`wowui-vscode-win32-x64-<version>.vsix`
   - Linux x64：`wowui-vscode-linux-x64-<version>.vsix`
   - macOS Apple Silicon：`wowui-vscode-darwin-arm64-<version>.vsix`
2. 通过命令行或在 VS Code 扩展面板（右上角 `...` -> **Install from VSIX...**）安装：

```powershell
code --install-extension wowui-vscode-win32-x64-0.4.2.vsix
```

3. 打开 `.wowui` 文件后，点击编辑器标题栏右上角的 **Open Live Preview to the Side** / **Open Live Preview Below** 图标即可开启实时设计器（支持无 `.csproj` 独立 `.wowui` 内存直编 `LIVE` 交互、未保存代码 ~243ms 增量热编译、`Props` 交互控制抽屉、主题/视口切换及四层矢量盒模型点击跳转源码）。

> [!TIP]
> 如需从源码本地自行打包 IDE 插件：
> - Visual Studio：`.\tooling\vs-wowui\build-vsix.ps1`（输出至 `artifacts\vsix\WowUI.VisualStudio.vsix`）
> - VS Code：在 `tooling/vscode-wowui` 目录运行 `bun run package`（详见 [tooling/vscode-wowui/README.md](tooling/vscode-wowui/README.md) 与 [tooling/vs-wowui/README.md](tooling/vs-wowui/README.md)）

---

### 3. 安装项目模板并创建应用

安装官方脚手架包 `WowUI.Templates`（内置 5 套标准 `<PackageReference>` 项目模板，可直接在 IDE NuGet 包管理器中一键升级版本）：

```powershell
# 安装最新版本官方模板包（或指定版本：dotnet new install WowUI.Templates::0.2.1）
dotnet new install WowUI.Templates

# 查看已安装的 WowUI 模板
dotnet new list wowui
```

| 模板短名称 | 适用场景 | 包含能力 |
| :--- | :--- | :--- |
| `wowui-desktop` | 最小原生 GPU 桌面应用 | `WowUI.Desktop`（默认 D3D11/Metal/GLES3 `1x` GPU）+ `WowUI.Desktop.DevTools`、DI、FPS 控制（`--fps`） |
| `wowui-antd` | 多页 Ant Design 桌面应用 | `WowUI.Desktop` + `WowUI.Desktop.DevTools` + `WowUI.AntDesign` + `WowUI.Router` |
| `wowui-arc` | Arc Design 桌面应用 | `WowUI.Desktop` + `WowUI.Desktop.DevTools` + `WowUI.ArcDesign`（OKLCH 强调色与紧凑主题） |
| `wowui-mobile` | 跨平台移动应用（Android / iOS） | `WowUI.Mobile`（零样板 `WowUiAndroidActivity` / `WowUiIos*` 宿主基类）+ `WowUI.Mobile.DevTools` + `WowUI.AntDesign.Mobile` |
| `wowui-wasm` | 浏览器 WebGL 2.0 应用（WebAssembly） | `WowUI.Browser`（默认 WebGL 2.0 SDF + `Canvas2D` 系统字体，零 `SkiaSharp` / 零 C++ 重链接）+ `WowUI.AntDesign` |

创建一个内置 Ant Design 与声明式路由的桌面应用并立即运行：

```powershell
# --fps 支持 vsync（默认）| 60 | 120 | 144 | uncapped
dotnet new wowui-antd -n MyWowApp --fps 120
cd MyWowApp
dotnet run
```

---

### 4. 引用 NuGet 包与切换渲染引擎（类 Avalonia 标准模式）

WowUI 采用对标 **Avalonia** 的单包聚合与编译期资产自动传递设计：
- **无需手写 `WowUI.Compiler`、`WowUI.Mvvm` 或 `<AdditionalFiles>`**：无论安装顶层核心包 **`WowUI`**、平台宿主包（`WowUI.Desktop` / `WowUI.Mobile` / `WowUI.Browser`），还是任意 UI 组件库（`WowUI.ArcDesign` / `WowUI.AntDesign`），都会自底向上自动传递编译期 `.wowui`、`[DesignToken]` 与 `CommunityToolkit.Mvvm` 源生成器，且分析器绝不进入 `bin/` 或发布目录。
- **直接通过 NuGet 管理器一键升级**：所有依赖均为标准 `<PackageReference>`，可在 Visual Studio / Rider NuGet 包管理器、`dotnet add package` 或 `Directory.Packages.props` 中直接管理版本。
- **开发期工具在 Release 下自动物理剥离**：即使直接从 NuGet 界面无条件安装 `WowUI.Desktop.DevTools` 或 `WowUI.Mobile.DevTools`（无需手写 `Condition`），Debug 下自动激活 F12 调试器与热重载，**Release 构建与发布时其内置 MSBuild 目标会自动从 `bin/Release/`、`publish/` 与 `*.deps.json` 中完全剥离全部开发期/编译期 DLL（0 残留）**。

```xml
<!-- 场景 1：桌面应用宿主项目（标准 Microsoft.NET.Sdk） -->
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <!-- 发布正式桌面应用可改为 WinExe 以隐藏控制台窗口 -->
    <OutputType>Exe</OutputType>
    <TargetFramework>net11.0</TargetFramework>
  </PropertyGroup>

  <ItemGroup>
    <!-- 默认内置轻量 WowUI.Rendering.Gpu（Win D3D11 / Mac Metal / Linux GLES3，零外部原生 DLL） -->
    <PackageReference Include="WowUI.Desktop" Version="0.2.1" />
    <!-- 可选开发期 F12 工作台与热重载：无需写 Condition，Release 构建/发布自动 0 DLL 剥离 -->
    <PackageReference Include="WowUI.Desktop.DevTools" Version="0.2.1" />
    <!-- 按需选择 UI 组件库与可选能力 -->
    <PackageReference Include="WowUI.AntDesign" Version="0.2.1" />
    <PackageReference Include="WowUI.Router" Version="0.2.1" />
    <PackageReference Include="WowUI.Reactive.R3" Version="0.2.1" />
    <!-- 可选：如需切换至 Flutter Impeller（Vulkan / Metal）后端，按需添加 WowUI.Rendering.Impeller -->
    <!-- <PackageReference Include="WowUI.Rendering.Impeller" Version="0.2.1" /> -->
  </ItemGroup>
</Project>
```

```xml
<!-- 场景 2：跨平台 UI / Views / ViewModels 类库（类 Avalonia，仅需 1 个包即可编译 .wowui 与 MVVM！） -->
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <TargetFramework>net11.0</TargetFramework>
  </PropertyGroup>
  <ItemGroup>
    <!-- 仅需 1 个顶层包（若类库直接使用 ArcDesign / AntDesign，也可只引对应 UI 库 1 个包） -->
    <PackageReference Include="WowUI" Version="0.2.1" />
  </ItemGroup>
</Project>
```

```xml
<!-- 场景 3：动态加载插件类库（编译 .wowui 且输出目录与 deps.json 0 个 WowUI 运行时 DLL） -->
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <TargetFramework>net11.0</TargetFramework>
    <EnableDynamicLoading>true</EnableDynamicLoading>
  </PropertyGroup>
  <ItemGroup>
    <PackageReference Include="WowUI" Version="0.2.1" ExcludeAssets="runtime" />
  </ItemGroup>
</Project>
```

最小 `Program.cs` 入口：

```csharp
using WowUI.AntDesign;
using WowUI.Desktop;
using WowUI.Reactive.R3;
using WowUI.Router;
using MyWowApp;
using MyWowApp.Pages;

var builder = WowUIDesktopApplication.CreateBuilder(args);
builder.Window.Title = "My WowUI App";
builder.Window.Width = 1040;
builder.Window.Height = 680;

builder.UseAntDesign()
    .UseR3()
    .UseRouter(routes => routes
        .Map<HomePage>("/")
        .MapFallback<HomePage>())
    .UseDeveloperTools(); // Debug 下启用热重载与 F12 v2 工作台，Release/AOT 零字节裁剪

// 可选：安装对应独立渲染包后，一行代码按需切换渲染引擎（AOT 下自动零字节裁剪未用引擎）
// builder.UseImpeller();           // WowUI.Rendering.Impeller（Flutter Impeller Vulkan / Metal / GLES）
// builder.UseSkiaWasm();           // WowUI.Rendering.Web（WebAssembly Skwasm / SkiaSharp）
// builder.UseRenderBackend(...);   // 自定义 IWowUIRenderBackendFactory 实现

using var app = builder.Build();
return app.Run<AppShell>();
```

> [!NOTE]
> - **体积敏感的 Native AOT 应用**：可用 `WowUIDesktopApplication.CreateSlimBuilder(args)` 替代 `CreateBuilder(args)`，仅保留 DI、命令行配置与主机生命周期，进一步压缩单文件二进制体积。
> - **无闪烁冷启动与后台低内存**：桌面宿主默认开启首帧预渲染后再显影窗口（`DeferShow`）与最小化自动释放交换链/收缩缓存（`TrimMemoryOnMinimize`），亦可通过 `session.TrimMemory(clearGpuTextures: true, trimOsWorkingSet: true)` 在托盘驻留时主动压缩物理内存。

---

### 5. 开发调试、热重载与发布事项

- **Debug 双路径热重载 + F12 DevTools v2 工作台**：
  - 使用 `dotnet watch run` 启动后，修改 `.wowui` 或外置 `.css`/`.less` 走**亚 100ms 多源样式热替换快路径**（0 节点重建、完整保留输入框焦点与 Signal 状态）；修改结构或 C# 逻辑走 `.NET MetadataUpdateHandler` 原位重挂载并保留 `HotReloadStateBag`。
  - 调用 `builder.UseDeveloperTools()` 后，按 **F12** 打开应用内调试工作台（支持点击 **`Win↗`** 弹出独立原生 GPU 调试窗口、直接读写 `.wowui` 组件 `@param` 与 `Signal<T>`、键入/悬停实时临时预览与 `Esc` 回滚、鼠标滚轮重叠层穿透拾取 + `Ctrl+Shift` 秒选、`Ctrl+Alt+F` 冻结弹层、`Ctrl+Alt+Space` 暂停/单步动画时钟，以及在 **`Changes`** 账本点击 `.wowui:line ↗` 跳回源码或一键复制 AI 诊断 Markdown）；移动端安装 `WowUI.Mobile.DevTools` 后可通过 `adb forward tcp:9229 tcp:9229` 在桌面浏览器远程调试真机。
- **Native AOT 与裁剪发布**：
  - 支持标准 `<PublishAot>true</PublishAot>`，或通过 `WowUI.Core` 传递的编译模式开关 `-p:WowUICompilationMode=Aot|Jit|TrimmedJit` 发布：
    ```powershell
    # 默认 WowUI.Rendering.Gpu 下直接产出零外部 DLL 的单文件原生可执行程序
    dotnet publish -c Release -r win-x64 -p:PublishAot=true
    ```
  - 切勿对同时包含 `netstandard2.0` 源生成器的多项目解决方案全局传入 `-p:PublishTrimmed=true`（会触发 `NETSDK1124`）；请使用项目级开关 `-p:WowUICompilationMode=TrimmedJit`（或仓库内 `-p:WowUIVerifyTrimmed=true`）。
- **移动端与 WebAssembly 条件构建**：
  ```powershell
  # 安装可选工作负载
  dotnet workload install android ios wasm-tools

  # Android / iOS 条件目标构建（Android NativeAOT 可加 -p:WowUIAndroidAot=true）
  dotnet build -p:EnableMobileTargets=true

  # WebAssembly 浏览器发布（默认 WebGL 2.0 + Canvas2D 系统字体，无需 C++ 原生重链接）
  dotnet publish -c Release -p:EnableWasmTarget=true
  ```

---

## `.wowui` 语法特点

`.wowui` 融合了 **React TSX 的直观组合**、**单文件组件的高内聚** 与 **C# 15 的零反射强类型安全**，同时支持三种完全互通的开发风格：
1. **C+D `@component` 声明形式（推荐）**：显式导出组件类名与响应式参数，支持相对路径 `@import` 引入 `.wowui`、`.css`、`.less`、`.svg`，默认启用 `scoped` 样式隔离，可选配合同名 `.wowui.cs` 代码后置文件（IDE 自动嵌套折叠）。
2. **经典三段式形式（100% 向后兼容）**：顶层指令（`@namespace` / `@using` / `@param` / `@inherits` / `@typeparam`）+ `<script>` / `<template>` / `<style>`。
3. **纯 C# 声明式构建（`DeclarativeUi` / `Ui.*`）**：支持 `Ui.Div`、`Ui.Dynamic`、`Ui.ForReactive`、`Ui.Switch`，与 `.wowui` 双向无缝互操作。

```wowui
@namespace MyApp.Pages;
@using WowUI.AntDesign;
@using WowUI.Reactive;
@import "./components/PageHeader.wowui";
@import SaveIcon = "./assets/save-icon.svg";
@import "./styles/shared.less";

@component TaskBoard(string Title = "Tasks") {
    private readonly Signal<string> _draft = new("");
    private readonly Signal<bool> _compact = new(false);
    private readonly Signal<List<string>> _items = new(["1x SDF GPU Engine", "Roslyn Live Designer"]);

    private void AddTask()
    {
        if (string.IsNullOrWhiteSpace(_draft.Value)) return;
        _items.Value = [.._items.Value, _draft.Value.Trim()];
        _draft.Value = "";
    }

    return (
        <div id="task-board" class="board" class:compact={_compact.Value}>
            <PageHeader Title={Title}>
                <AntButton slot="extra" Type={AntButtonType.Primary} OnClick={AddTask}>
                    <SaveIcon Size={14} />
                    <text>添加任务</text>
                </AntButton>
            </PageHeader>

            <!-- 零反射双向绑定（支持 Signal<T> 与 INPC / CommunityToolkit.Mvvm 多段属性路径） -->
            <input class="draft-input" bind:value={_draft} placeholder="输入任务标题..." />

            <!-- 条件分支 & Keyed LIS 增量列表 -->
            @if (_items.Value.Count == 0) {
                <AntEmpty />
            } @else {
                <div class="list">
                    @for (var item in _items.Value; key: item; index: idx) {
                        <div class="row" style:translateX={_compact.Value ? 0f : 4f}>
                            <text class="row-text">#{idx + 1} {item}</text>
                        </div>
                    }
                </div>
            }
        </div>
    );
}

<style scoped lang="less" token="AliasToken">
@radius: 8px;

.board {
  --row-accent: {token.ColorPrimary};
  display: flex;
  flex-direction: column;
  gap: {token.MarginMD};
  padding: clamp(12px, 2vw, 24px);
  background: {token.ColorBgContainer};
  border-radius: {token.BorderRadiusLG};

  &.compact {
    padding: {token.PaddingSM};
  }
}

.row {
  padding: {token.PaddingXS} {token.PaddingSM};
  border-radius: @radius;
  border: 1px solid {token.ColorBorderSecondary};

  &:hover {
    border-color: var(--row-accent);
  }
}
</style>
```

### 编译期增量代码生成原理

```mermaid
flowchart LR
    subgraph Inputs["项目源码输入 (AdditionalFiles & C#)"]
        W[".wowui 单文件组件"]
        CB[".wowui.cs 代码后置 (partial class)"]
        CSS["外置 .css / .less 样式表"]
        SVG["本地 .svg 矢量图标"]
    end

    subgraph Compiler["WowUI.Compiler (Roslyn 增量源生成器)"]
        PARSE["词法/语法解析 + 契约校验 (WOW001-WOW033)"]
        SPLIT["按依赖切片增量缓存 (ExportHeader / ScopedInput)"]
        EMIT_UI["保留树构建 + 细粒度 EffectSlot / INPC / DevTools 元数据"]
        EMIT_CSS["Token-CSS / LESS -> 强类型 StyleSheetBuilder 工厂"]
        EMIT_SVG["SvgAssetParser -> 零 XML 静态 VectorPath SharedSpec"]
    end

    subgraph Output["编译期产物 (100% Native AOT 零反射)"]
        GCS["*.wowui.g.cs & Generated.Svg (无运行时模板解析 / 无 VDOM Diff)"]
    end

    W --> PARSE
    CB --> SPLIT
    CSS --> PARSE
    SVG --> EMIT_SVG
    PARSE --> SPLIT
    SPLIT --> EMIT_UI
    SPLIT --> EMIT_CSS
    EMIT_UI --> GCS
    EMIT_CSS --> GCS
    EMIT_SVG --> GCS
```

**关键语法与编译器特性速览**：
- **编译期零 XML SVG 与声明式 `<img>`**：`@import Icon = "./logo.svg";` 在编译期预烘焙为原生 GPU `VectorPath` 静态共享常量（运行时零 `System.Xml` 依赖）；内置 `<img src=... fit=... />` 自动对接异步流式解码（支持本地文件、`http(s)://`、`data:image/*` 与 SVG）。
- **现代 CSS 与完整编译期 LESS 引擎**：支持 `#id`、`>` / `+` / `~` 组合器、`:not()` / `:is()` / `:where()` / `:nth-child()` / `:focus-within` / `!important`、继承 `--*` 变量与全量 135 属性 `var()`、`@media` 响应式范围查询、`vw`/`vh` 与 `min()`/`max()`/`clamp()`、`grid-template-areas`、`position: sticky`、`border-style`（`solid`/`dashed`/`dotted`/`double`）、渐变、`@keyframes` / `transition` 以及 LESS 内置函数库、Mixin Guards（`when`）、Detached Rulesets 与跨文件 `@import (reference)`。
- **合成器与内联布局快车道**：`style:translateX` / `style:translateY` / `style:opacity` 直接标脏 `CompositorOnly` 跳过布局与重录；支持动态 `style:flexGrow` / `style:left` / `top` / `right` / `bottom` / `minWidth` / `maxWidth` 内联布局绑定并对未知键产出 `WOW033` 编译期告警；`state:disabled` / `class:active` 走位掩码 O(1) 更新。
- **插槽与跨程序集元数据**：支持默认 `<slot />` 与具名 `<slot name="extra" />`，编译器自动发射 `[WowDeclaredSlots]` PE 元数据，外部 NuGet 消费者同样享有准确的 LSP 补全与 `WOW030` 校验。

完整规范与 `WOW001`–`WOW033` 诊断表详见 [docs/WOWUI_SYNTAX.md](docs/WOWUI_SYNTAX.md)。

---

## 渲染原理与核心架构

### 总体分层架构

WowUI 采用严格分层的零反射架构，核心运行时与渲染抽象层完全平台无关，通过统一的 **19 类 `DisplayList IR`** 指令流与 **`IWowUIRenderBackendFactory` SPI** 解耦默认轻量 **`WowUI.Rendering.Gpu`** 与按需 **`Impeller`** / **`SkiaWasm`** 后端：

```mermaid
flowchart TD
    subgraph DX["开发层与编译工具链 (Build-Time / IDE)"]
        SFC[".wowui 单文件组件 + .less / .svg"]
        CS["纯 C# 15 组件 / CSS-in-C# / ViewModel"]
        GEN["WowUI.Compiler (Roslyn Incremental Source Generator)"]
        IDE["LSP v2 (wowui-lsp) + Roslyn Live Designer (v0.4.2) + VS / VS Code"]
    end

    subgraph CORE["WowUI 核心运行时 (.NET 11 Native AOT / Zero Reflection)"]
        REACTIVE["统一响应式内核 (Glitch-Free Signals + R3 首选 / Rx.NET + MVVM)"]
        THEME["Design Token 引擎 (Seed -> Map -> Alias -> Component + 按需懒注册)"]
        ARENA["面向数据 NodeArena (SoA) + 保留树 + Keyed LIS Reconciler"]
        STYLE["双层样式引擎 (冷热分层 ~208B + StyleSheetHandle + InlineStyleSlot)"]
        LAYOUT["纯 C# 原生布局引擎 (Flexbox L1 + CSS Grid L1 + Sticky/Fixed + RTL)"]
        INPUT["输入与无障碍系统 (逆层叠剪枝 HitTest / 焦点 / IME / DragDrop / SemanticsTree)"]
    end

    subgraph RENDER["统一可插拔渲染层与六端宿主 (19 类 DisplayList IR + SPI)"]
        PIPE["6 阶段帧渲染管线 (RepaintBoundary 缓存 + 双线程光栅 + 表面直读截屏)"]
        RGPU["WowUI.Rendering.Gpu (六端默认 1x 解析 SDF: D3D11 / Metal / GLES3 / WebGL2)"]
        RIMP["WowUI.Rendering.Impeller (按需 UseImpeller: Vulkan / Metal / GLES AOT Shaders)"]
        RWEB["WowUI.Rendering.Web (按需 UseSkiaWasm: Skwasm / SkiaSharp WASM)"]
        PAL["纯原生 PAL (Win32 / Cocoa / Wayland+X11 / Android / iOS / Browser)"]
        HW["系统原生 GPU (D3D11 / Metal / Vulkan / GLES3) & 浏览器 Canvas (WebGL2)"]
    end

    SFC --> GEN
    CS --> GEN
    IDE -.->|"内存增量热编译 / Props 调试"| SFC
    GEN --> REACTIVE
    GEN --> THEME
    GEN --> ARENA

    REACTIVE -->|"O(1) 精准 Slot 写入"| ARENA
    REACTIVE -->|"主题变更"| THEME
    INPUT -->|"交互事件 / 伪类状态"| REACTIVE
    INPUT -->|"Hover / Focus 脏标记"| STYLE
    THEME --> STYLE
    ARENA --> STYLE
    STYLE --> LAYOUT
    LAYOUT --> PIPE
    PIPE -->|"六端默认 (零外部 DLL / <100MB)"| RGPU
    PIPE -->|"按需切换 (UseImpeller)"| RIMP
    PIPE -->|"按需切换 (UseSkiaWasm)"| RWEB
    RGPU --> HW
    RIMP --> HW
    RWEB --> HW
    PAL -->|"Surface / Vsync / 生命周期"| PIPE
    PAL -->|"键鼠 / 触控手势 / IME / 权限与文件"| INPUT
```

---

### 六阶段按需 GPU 渲染管线

为同时满足 120fps（8.33 ms 帧预算）、`< 100 MB` 桌面物理内存与静止界面零 CPU 消耗，WowUI 实现了严格的**按需驱动 6 阶段渲染管线**与不可变 `DisplayList` 缓存：

```mermaid
sequenceDiagram
    participant OS as OS 窗口 / Vsync / 输入唤醒
    participant UI as UI 线程 (Managed Native AOT)
    participant RAS as Raster 光栅线程 (DualThreadPipelined)
    participant GPU as D3D11 / Metal / GLES3 / WebGL2 / Impeller

    OS->>UI: 1. 亚毫秒输入即时唤醒或 Vsync Tick (Mouse / Touch / Key / IME)
    UI->>UI: 2. 逆层叠剪枝 HitTest 与三阶段路由事件 (更新 :hover / :active / :focus)
    UI->>UI: 3. Reactive Flush (推进 R3 帧驱动 -> 拓扑求值 Signal DAG -> 动画插值)
    UI->>UI: 4. 增量 Style 与 Layout (仅遍历 Dirty 子树, 止步于 RelayoutBoundary)
    Note over UI: 若整棵树无脏标记, 跳过后续阶段直接休眠 (Idle CPU = 0%)
    UI->>RAS: 5. Paint: 仅重录 Dirty RepaintBoundary 的不可变 DisplayList IR
    RAS->>GPU: 6. 编译 SDF 批次或提交原生 DisplayList 至 GPU Surface
    GPU->>OS: Swapchain Present (零 Shader Jank / 零首帧白屏闪烁)
```

**渲染性能与低内存核心设计**：
- **`1x` 单采样解析 SDF 零显存膨胀（`WowUI.Rendering.Gpu`）**：通过解析有向距离场（SDF）抗锯齿着色器与 256 级梯形覆盖率矢量光栅器（`GpuAnalyticPathRasterizer` + 动态 `GpuShelfAtlas`），以 **`0 MB` 4x MSAA 附件、`0 MB` 深度模板缓冲、`0` 外部原生 DLL** 完整硬件加速全部 19 类绘制指令（含四角圆角、四类边框、二维高斯积分内外阴影、多停靠渐变、差集裁剪与 `SaveLayer`）；Windows 端将 `-O3` 预编译 SM 5.0 DXBC 字节码内嵌至 PE `.rdata`，彻底省去运行时加载 `5.5 MB` `d3dcompiler_47.dll` 与着色器编译卡顿。
- **亚毫秒输入响应与无闪烁启动**：Windows 默认 VSync 采用与显示器刷新率同步的 `WaitUntilTimestampOrInput` 可等待定时器（帧间输入唤醒延迟仅 **`0.064–0.094 ms`**），首帧完成 GPU 绘制后再显影窗口（`DeferShow`），最小化自动释放交换链并调用 `IDXGIDevice3::Trim()` 回收显存。
- **不可变 `RepaintBoundary` 缓存与双线程流水线**：滚动容器、弹窗与动画层建立重绘边界，列表滚动时子项 `DisplayList` 零重录；`DualThreadPipelined` 模式下 UI 线程录制完成后立即移交独立 Raster 线程提交 GPU。
- **零 LOH 流式排版与 SIMD 纹理池**：各端直连系统原生排版引擎（DirectWrite / CoreText / `mmap` TrueType `.ttc` & COLR / 浏览器 `Canvas2D`），图片采用纯托管 `Sdcb.SimdCodecs` 解码并支持 GPU 上传后按需释放 CPU 像素缓冲。

---

### 六端可插拔图形、排版与窗口后端矩阵

| 目标平台 | .NET 11 运行与编译模式 | 默认图形与原生排版引擎（`WowUI.Rendering.Gpu`） | 可选按需渲染包 | 纯原生窗口与宿主方案 | 一站式宿主包 |
| :--- | :--- | :--- | :--- | :--- | :--- |
| **Windows** | CoreCLR + **Native AOT** | **Direct3D 11**（预编译 DXBC）+ **DirectWrite**（含 COLR Emoji） | `WowUI.Rendering.Impeller`（Vulkan） | 纯原生 Win32 `HWND` + DXGI Flip / DirectComposition | `WowUI.Desktop` |
| **macOS** | CoreCLR + **Native AOT** | **Metal** + **CoreText / CoreGraphics**（零 LOH） | `WowUI.Rendering.Impeller`（Metal） | 纯原生 `[LibraryImport]` Cocoa `NSView` + `CAMetalLayer` | `WowUI.Desktop` |
| **Linux** | CoreCLR + **Native AOT** | **OpenGL ES 3.0** + `mmap` **TrueType / `.ttc` / COLR** | `WowUI.Rendering.Impeller`（Vulkan / GLES） | 纯原生 `[LibraryImport]` Wayland / X11（零 SDL3） | `WowUI.Desktop` |
| **Android** | CoreCLR / **Native AOT** | **OpenGL ES 3.0**（`EGLSurface`）+ `mmap` **`.ttc` / COLR** | `WowUI.Rendering.Impeller`（Vulkan / GLES） | `WowUiAndroidActivity` + `SurfaceView`（切后台无损恢复） | `WowUI.Mobile` |
| **iOS** | CoreCLR + **强制 Native AOT** | **Metal** + **CoreText / CoreGraphics** | `WowUI.Rendering.Impeller`（Metal） | `WowUiIos*` 基类 + `UIView` / `CAMetalLayer` + ProMotion | `WowUI.Mobile` |
| **WebAssembly** | Mono WASM（Interp / **WASM-AOT**） | **WebGL 2.0**（`#version 300 es` SDF）+ **`Canvas2D` 系统字体图集**（`0 KB` 字体下载） | `WowUI.Rendering.Web`（Skwasm / SkiaSharp） | HTML `<canvas>` + 隐藏 `<input>` CJK IME + ARIA 语义镜像 | `WowUI.Browser` |

---

### Design Token 与双层按需样式引擎

Web 端 CSS-in-JS 需要拼接 CSS 字符串并注入 `<style>` 由浏览器重新解析 CSSOM；WowUI 自持渲染与样式引擎，编译期直接求值为紧凑二进制规则表（`ResolvedStyleSheet`），并通过**冷热字段拆分（`1,696 B -> ~208 B`）**、**组件挂载时按需懒注册**与**有界 MRU 主题缓存**大幅压低常驻内存：

```mermaid
flowchart LR
    SEED["1. SeedToken (主色 / 字号 / 圆角 / 动效单位)"] --> ALG["可组合 Algorithm (Default / Dark / Compact)"]
    ALG --> MAP["2. MapToken (HSV 10 阶色板 / 高度与阴影梯级)"]
    MAP --> ALIAS["3. AliasToken (语义变量: ColorBgContainer / ColorText)"]
    ALIAS --> COMP["4. ComponentToken ([DesignToken] 生成零反射 *TokenPatch)"]
    COMP -->|"首次挂载按需注册 + ThemeHash 共享句柄"| L1["Layer 1: 主题共享 StyleSheetHandle (切主题仅重算已挂载组件)"]

    SIG["细粒度 Signal (style:translateX / flexGrow / opacity)"] --> L2["Layer 2: 节点级 InlineStyleSlot (O(1) 直写, 零缓存失效)"]

    L1 --> DIRTY{"属性脏位分级"}
    L2 --> DIRTY
    DIRTY -->|"transform / opacity"| D1["CompositorOnly (跳过布局与重录)"]
    DIRTY -->|"color / background / shadow"| D2["PaintOnly (零重排, 仅重录边界)"]
    DIRTY -->|"width / padding / font-size"| D3["LayoutAffecting (止步于 RelayoutBoundary)"]
```

---

### 面向数据的 `NodeArena` 与纯 C# 布局引擎

- **紧凑 Arena 内存布局（SoA）与内联小槽位**：UI 树不再是充满重型对象引用的 `DependencyObject` 图，而是由 4 字节 `NodeId`（索引 + 代际版本号防悬垂引用）索引的连续结构体数组，配合内联 `SmallClassAtomSet`（0..4 类名零堆分配 + 64 位 Bloom 掩码）、`SmallRoutedListenerSlot` 与 `SmallDataAttrSlot`，消除节点增删改查的托管堆分配。
- **为什么坚持纯 C# 布局引擎而非 FFI 绑定 Yoga / Taffy？**  
  布局 Flexbox / Grid 测量文本节点（含富文本行内代码片段 `INodeTextMeasurer`）时，必须回调排版引擎获取文本固有尺寸。若通过 FFI 调用外部 C++/Rust 布局库，每个文本节点都会触发跨托管/原生边界的高频乒乓调用，且需维护 9+ 平台 ABI 的原生交叉编译。纯 C# 15 实现的 `WowUI.Layout` 与 `NodeArena` 零拷贝共享内存，天然覆盖六端（含 WASM），内置 **9-slot 测量缓存**防止嵌套 Flex 指数退化（`O(2^n) -> O(n)`）。

---

### 单核多前端响应式架构

- **Glitch-Free Push-Pull Signal DAG**：状态写入仅推送脏标记，绝不重复求值菱形依赖；在每帧 `FlushReactive` 阶段按拓扑顺序批量合帧求值。
- **官方首选流式引擎 `WowUI.Reactive.R3`**：一行 `builder.UseR3()` 注册按窗口隔离的 `WowUiR3FrameProvider`（无 `ThreadPool` 依赖、有活跃流时按需唤醒帧循环、静止 0% CPU），提供 `ObserveOnFrame` / `DelayFrame` / `ChunkFrame`、版本守卫无竞态双向绑定 `BindTwoWay` / `ToTwoWaySignal`、`R3StreamState<T>`、`WowR3AsyncCommand` 与组件生命周期 `UseObservable` / `AddTo(this)`。
- **零反射 MVVM 与 Rx.NET 协同**：直接兼容 `CommunityToolkit.Mvvm`（`[ObservableProperty]` / `[RelayCommand]` / `IAsyncRelayCommand`），编译期静态展开多段属性路径观察者（如 `vm.Order.Customer.Name`）；`WowUI.Reactive.Rx` 为存量 `System.Reactive` / ReactiveUI 项目提供零警告兼容适配。

---

## 实测性能、内存与 Native AOT 基线

以下数据均来自本仓库实测报告与自动化预算门禁（详见 [docs/BENCHMARKS_AND_AOT.md](docs/BENCHMARKS_AND_AOT.md)、`benchmarks/WowUI.Benchmarks` 与 `build/aot-budgets.json`）：

### 1. 核心算法微基准与交互延迟（`win-x64` Release）

| 测量维度 | 场景 | 实测结果 | 托管分配 / GC |
| :--- | :--- | ---: | :--- |
| **Flexbox 布局** | 10,000 节点全量布局 / `RelayoutBoundary` 局部重排 | **1,614 μs / 10.11 μs** | **0 B** |
| **CSS Grid 布局** | 1,000 单元格（`10×100` 混合轨道） | **140.30 μs** | **0 B** |
| **样式解析** | 10,000 节点全量 / 单脏节点增量重算 | **1,336 μs / 2.94 μs** | **0 B** |
| **全局主题切换** | 10,000 节点 Light ↔ Dark（`PaintOnly`） | **1.153 ms** | **0 B** |
| **逆层叠命中测试** | 2,375 节点复杂窗口自顶向下剪枝 `HitTest` | **20.93 μs** | **0 B** |
| **帧间输入唤醒** | Windows 默认 VSync 下输入事件唤醒延迟 | **0.064–0.094 ms** | — |
| **虚拟列表滚动** | 100,000 项变高 Fenwick 树步进（120 px） | **6.59 μs** | 1.81 KB |
| **流式 Markdown** | `WowUI.LiveMarkdown` 3,852 字符 / 642 分片流式追加 | **6.13 ms**（提速 `116.8x`） | 较基线 `-99.2%` |
| **稳态帧门禁** | Release `ZeroAlloc` 自动化回归套件 | **16/16 全数通过** | **0 B / 0 GC** |

### 2. 硬件 GPU 内存占用与 Native AOT 可部署体积基线

| 目标产物 | 渲染后端与配置 | 可部署总体积 | 5 轮中位冷启动 | 实测专用工作集（GPU） | AOT 裁剪告警 |
| :--- | :--- | ---: | ---: | ---: | :--- |
| **`wowui-lsp`**（`win-x64` AOT） | Native AOT 语言服务器（单 `.exe`） | **4.84 MB** | **25.4 ms** | — | **0 `IL2xxx`/`IL3xxx`** |
| **`Demo.HotReload`**（`win-x64` AOT） | 默认 `WowUI.Rendering.Gpu`（单 `.exe`，0 外部 DLL） | **5.61 MB** | **108.0 ms** | **30.82 MB** | **0 `IL2xxx`/`IL3xxx`** |
| **`Demo.Gallery`**（`win-x64` AOT） | 默认 `WowUI.Rendering.Gpu`（172 组件全生态，单 `.exe`） | **13.05 MB** | **126.0 ms** | **52.54 MB** | **0 `IL2xxx`/`IL3xxx`** |
| **`Demo.ArcGallery`**（`win-x64`） | 默认 `WowUI.Rendering.Gpu`（276 组件，`2560×1400` 2K 全屏） | — | — | **63.27 MB**（`< 100 MB`） | **0 `IL2xxx`/`IL3xxx`** |
| **`Demo.Desktop`**（`win-x64` AOT） | 按需 `UseImpeller` + 内置 F12 工作台（含 `impeller.dll`） | **17.22 MB** | **226.0 ms** | — | **0 `IL2xxx`/`IL3xxx`** |
| **`Demo.Mobile`**（`android-arm64` AOT） | `.NET 11` Android NativeAOT 签名 APK（默认 `Gpu` / 按需 `Impeller`） | **5.70 MB** / 8.72 MB | **191.0 ms** | — | **0 `IL2xxx`/`IL3xxx`** |

---

## 组件生态与工程结构

### 组件与扩展包生态（38 个锁步 NuGet 包）

| 类别 | 核心包 | 亮点能力 |
| :--- | :--- | :--- |
| **顶层跨平台核心包** | **`WowUI`** | 对标 `Avalonia` 的单包聚合入口：整合 `Core`/`Reactive`/`Mvvm`/`Style`/`Layout`/`Controls`/`Hosting` 与编译期源生成器（零平台后端污染、零额外空壳 DLL） |
| **一站式应用宿主** | `WowUI.Desktop` · `WowUI.Mobile` · `WowUI.Browser` · `WowUI.Hosting` | 统一通用主机（DI/配置/日志）、默认搭载 `WowUI.Rendering.Gpu`、多窗口与焦点交接、窗口不透明度、原生文件对话框、剪贴板图文读写、Drag & Drop、i18n、移动端零样板 Activity/Delegate 基类 |
| **可插拔渲染层** | `WowUI.Rendering.Gpu` · `WowUI.Rendering.Impeller` · `WowUI.Rendering.Web` · `WowUI.Rendering.Abstractions` | 统一 19 类 `DisplayList IR` 与 `IWowUIRenderBackendFactory` SPI：六端默认轻量 `1x` SDF 硬件 GPU 引擎，支持一行 `.UseImpeller()` 或 `.UseSkiaWasm()` 按需切换 |
| **响应式与路由** | `WowUI.Reactive` · `WowUI.Reactive.R3` · `WowUI.Reactive.Rx` · `WowUI.Mvvm` · `WowUI.Router` | Glitch-Free Signal 内核、`UseR3()` 帧驱动流式编程、零反射 MVVM、静态声明式路由（移动端自动联动 Android 预测性返回与 iOS 侧滑返回） |
| **基础与文档控件** | `WowUI.Controls` · `WowUI.LiveMarkdown` | 惯性滚动、10 万项虚拟列表、实时跟随锚点 Portal 浮层、IME 文本编辑、原生 GPU 流式 Markdown / 27 语言 16 主题代码高亮 / 纯 C# LaTeX / 6 类 GPU 矢量 Mermaid |
| **Ant Design 生态** | `WowUI.AntDesign` · `.Mobile` · `.Charts` · `.X` · `.Web3` | 70 桌面组件（102 文件）、69 移动组件（含自适应安全区/下拉刷新/双指缩放/触觉反馈）、42 矢量图表、16 AI 对话与流式 Agent 组件、12 多链 Web3 组件，全库接入 `SemanticsTree` |
| **Arc Design 生态** | `WowUI.ArcDesign` | 276 个现代 C+D 组件、OKLCH 8 强调色、`ArcTextarea` 原生 Markdown/10 语言高亮、级联 `ArcContextMenu`、Dock / Workflow / EditorsPro / AI / Blocks / Mobile |
| **矢量图标库** | `WowUI.Lucide.Icons` | Lucide `v1.94.0` 全部 **2,199 个原生 GPU 矢量图标 + 325 别名**，三层 Native AOT Tree-Shaking |
| **编译器、模板与工具** | `WowUI.Desktop.DevTools` · `WowUI.Mobile.DevTools` · `WowUI.DevTools*` · `WowUI.HotReload` · `WowUI.Compiler*` · `WowUI.Templates` | Debug 双路径热重载与 F12 v2 工作台（Release 自动 0 DLL 剥离）、Roslyn 增量源生成器、5 套官方 `dotnet new` 模板 |

完整 38 包分层依赖图详见 [docs/VERSIONING.md](docs/VERSIONING.md)。

### 仓库目录结构

- `src/WowUI` / `WowUI.Core`：顶层跨平台聚合元包、紧凑 `NodeArena`（SoA）、组件基类、路由事件、焦点、Drag & Drop、`SemanticsTree` 与源生成器根传递。
- `src/WowUI.Reactive*` / `WowUI.Mvvm`：Glitch-Free Signal 内核、R3 官方首选帧驱动适配、Rx.NET 兼容与 MVVM 零反射绑定。
- `src/WowUI.Style` / `WowUI.Layout`：三层 Design Token、冷热分层 `StyleDeclaration`、CSS/动画引擎与纯 C# Flexbox / Grid / Sticky·Fixed / RTL 布局引擎。
- `src/WowUI.Rendering.Abstractions` / `.Gpu` / `.Impeller` / `.Web`：19 类 `DisplayList IR`、6 阶段帧管线、六端默认 `1x` SDF 硬件 GPU 引擎及可选 Impeller / Skwasm 后端。
- `src/WowUI.Platform.*` / `WowUI.Hosting` / `WowUI.Desktop*` / `WowUI.Mobile*` / `WowUI.Browser`：六端纯原生平台宿主、一站式主机与 Release 自动剥离的 DevTools 挂接包。
- `src/WowUI.Controls` / `WowUI.LiveMarkdown` / `WowUI.Router` / `WowUI.AntDesign*` / `WowUI.ArcDesign` / `WowUI.Lucide.Icons`：核心原语、流式 Markdown、路由与 8 大组件/图标库。
- `src/WowUI.Compiler.Core` / `WowUI.Compiler`：`.wowui` 与 CSS/LESS/SVG 解析器及 Roslyn 增量源生成器。
- `src/WowUI.LanguageServer` / `WowUI.HotReload` / `WowUI.DevTools*`：Native AOT LSP v2 服务器、双路径热重载与 F12 DevTools v2 工作台。
- `src/WowUI.Templates` / `templates/`：5 套官方 `dotnet new` 脚手架模板。
- `tooling/`：`WowUI.PreviewHost`（集成进程内 Roslyn 增量热编译器与 `PreviewPropsInspector`）、`grammars/` 唯一真源 TextMate 语法、`vscode-wowui` 与 `vs-wowui` `v0.4.2` IDE 扩展。
- `samples/` / `tests/` / `benchmarks/` / `build/`：桌面/画廊/R3/热重载/移动/浏览器全套示例、3 个测试工程、BenchmarkDotNet 微基准与自动化校验/打包脚本。

---

## 从源码构建与验证

克隆仓库后请先启用提交校验钩子，再运行标准验收脚本：

```powershell
# 0. 启用提交校验钩子
git config core.hooksPath .githooks

# 1. 标准一键验收：完整重建（--no-incremental -warnaserror）+ 全量单测 + 无头演示
.\build\verify.ps1

# 2. 追加 GPU 冒烟截屏、Native AOT 发布与全目标 AOT 体积/冷启动门禁
.\build\verify.ps1 -Gpu -Aot -Screenshot artifacts\verify\gpu.bmp
.\build\check-aot-budget.ps1

# 3. 体验内置演示程序
dotnet run --project samples/WowUI.Demo.QuickStart    # 最小 DI + Ant Design 快速起步示例
dotnet run --project samples/WowUI.Demo.Desktop       # 桌面渲染实验室 + 内置 F12 DevTools v2 工作台
dotnet run --project samples/WowUI.Demo.Gallery       # Ant Design 全生态画廊（Core + Charts + Web3 + X）
dotnet run --project samples/WowUI.Demo.ArcGallery    # Arc Design 276 组件画廊（默认 WowUI.Rendering.Gpu）
dotnet run --project samples/WowUI.Demo.R3Arc         # R3 响应式流 + 多窗口 + OKLCH 实时交互工作台
dotnet watch --project samples/WowUI.Demo.HotReload   # Debug 双路径热重载演示

# 4. 本地打包全部 38 个 NuGet 包（+ 35 个 .snupkg）并运行仓库外单包/桌面零残留/5 套模板端到端烟雾测试
.\build\pack.ps1
```

---

## 文档导航

| 文档 | 内容说明 |
| :--- | :--- |
| [在线 WebAssembly Playground](https://joesdu.github.io/wow-ui/playground/) · [docs/playground/README.md](docs/playground/README.md) | 浏览器零安装直接体验 WowUI WebAssembly 交互工作台 |
| [docs/tutorial/README.md](docs/tutorial/README.md) | 10 章中文实战教程：从环境准备、组件编写到复杂布局与 AOT 发布 |
| [docs/GETTING_STARTED.md](docs/GETTING_STARTED.md) | 快速上手参考：宿主配置、手动循环、R3 接入、热重载、F12 与 AOT 细节 |
| [docs/WOWUI_SYNTAX.md](docs/WOWUI_SYNTAX.md) | `.wowui` 完整语法规范（C+D `@component`、经典三段式、`WOW001`–`WOW033`） |
| [docs/ARCHITECTURE.md](docs/ARCHITECTURE.md) | 框架完整架构设计、可插拔 GPU 渲染引擎与工程权衡 |
| [docs/COMPONENTS.md](docs/COMPONENTS.md) · [docs/LUCIDE_ICONS.md](docs/LUCIDE_ICONS.md) | Ant Design 全量组件与 Token 目录、Lucide 2,199 矢量图标指南 |
| [docs/CROSS_PLATFORM.md](docs/CROSS_PLATFORM.md) | 六端平台实现细则、可插拔后端、工作负载安装与诚实验证边界 |
| [docs/BENCHMARKS_AND_AOT.md](docs/BENCHMARKS_AND_AOT.md) | BenchmarkDotNet 微基准、零分配回归与 Native AOT 预算门禁 |
| [docs/VERSIONING.md](docs/VERSIONING.md) | 38 个 NuGet 包分层拓扑、单包编译与零残留隔离规范、SemVer 2.0 承诺与发布清单 |
| [docs/ROADMAP.md](docs/ROADMAP.md) · [CHANGELOG.md](CHANGELOG.md) | 路线图、里程碑验收记录与版本变更日志 |
| [AGENTS.md](AGENTS.md) | 贡献者与 AI 代理工程规范 |

## 许可证

本项目基于 [MIT License](LICENSE) 开源。
