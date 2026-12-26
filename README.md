# WowUI

**简体中文** | [English](README.en.md)

[![.NET 11](https://img.shields.io/badge/.NET-11%20%7C%20C%23%2015-512BD4?logo=dotnet)](https://dotnet.microsoft.com/)
[![Version](https://img.shields.io/badge/version-0.1.16-1677FF)](CHANGELOG.md)
[![License: MIT](https://img.shields.io/badge/license-MIT-22C55E)](LICENSE)
[![Platforms](https://img.shields.io/badge/platforms-Win%20%7C%20macOS%20%7C%20Linux%20%7C%20Android%20%7C%20iOS%20%7C%20WASM-0EA5E9)](docs/CROSS_PLATFORM.md)
[![Online Playground](https://img.shields.io/badge/Playground-Skwasm%20Live-F59E0B)](https://joesdu.github.io/wow-ui/playground/)

> 基于 **.NET 11 / C# 15**、**Native AOT / WASM-AOT 优先**、面向 **Windows / macOS / Linux / Android / iOS / WebAssembly** 六端的高性能原生 GPU 声明式 UI 框架。  
> [在线 Skwasm Playground](https://joesdu.github.io/wow-ui/playground/) · [从入门到精通教程](docs/tutorial/README.md) · [GitHub Releases](https://github.com/joesdu/wow-ui/releases) · [更新日志](CHANGELOG.md)

---

## 目录

- [核心特点](#核心特点)
- [快速入门](#快速入门)
  - [1. 环境准备](#1-环境准备)
  - [2. 安装 IDE 插件（Visual Studio / VS Code）](#2-安装-ide-插件visual-studio--vs-code)
  - [3. 安装项目模板并创建应用](#3-安装项目模板并创建应用)
  - [4. 引用 NuGet 包（推荐，类 Avalonia 模式）或使用 `WowUI.Sdk`](#4-引用-nuget-包推荐类-avalonia-模式或使用-wowuisdk)
  - [5. 开发调试、热重载与发布事项](#5-开发调试热重载与发布事项)
- [`.wowui` 语法特点](#wowui-语法特点)
- [渲染原理与核心架构](#渲染原理与核心架构)
  - [总体分层架构](#总体分层架构)
  - [六阶段按需 GPU 渲染管线](#六阶段按需-gpu-渲染管线)
  - [六端图形与窗口后端矩阵](#六端图形与窗口后端矩阵)
  - [Design Token 与双层样式引擎](#design-token-与双层样式引擎)
  - [面向数据的 `NodeArena` 与纯 C# 布局引擎](#面向数据的-nodearena-与纯-c-布局引擎)
  - [单核多前端响应式架构](#单核多前端响应式架构)
- [实测性能与 AOT 基线](#实测性能与-aot-基线)
- [组件生态与工程结构](#组件生态与工程结构)
- [从源码构建与验证](#从源码构建与验证)
- [文档导航](#文档导航)

---

## 核心特点

- **编译期声明式 `.wowui` 单文件组件（零运行时模板解析、零 VDOM Diff）**：通过 Roslyn 增量源生成器（`WowUI.Compiler`）在编译期将 `.wowui` 降级为「静态保留节点骨架（Retained Tree）+ 细粒度响应式绑定槽（Effect Slots）」，兼顾 React/Vue 风格开发体验与 Native AOT 零反射性能。
- **原生无卡顿 GPU 渲染（NImpeller + Skwasm 双后端统一 IR）**：Windows / macOS / Linux / Android / iOS 五大原生端直连 **Avalonia.NImpeller（Flutter Impeller，预编译 AOT 着色器，消除首帧 Shader Jank）**；WebAssembly 端通过完全一致的 `DisplayList IR` 对接 **Skwasm / SkiaSharp** 渲染至 `<canvas>`（零 HTML DOM 桥接，桌面 Native AOT 严禁引用 `SkiaSharp`）。
- **对标 Ant Design 的 Design Token 驱动 CSS-in-C#**：内置 `SeedToken -> Algorithm (Default/Dark/Compact) -> MapToken -> AliasToken -> ComponentToken` 三层派生、`ThemeHash` 样式缓存池、源生成零反射 `*TokenPatch`（`Optional<T>`），跳过 Web CSS-in-JS 字符串拼接与 CSSOM 重解析，万节点亮/暗换肤仅 ~1.15 ms / 0 B。
- **纯 C# 数据导向布局引擎与 `NodeArena`（SoA）**：内置 W3C Flexbox L1、CSS Grid L1、Positioned L3、`RelayoutBoundary`、9-slot 测量缓存与 `direction: rtl` 镜像，全六端零 FFI 跨界文本测量乒乓开销。
- **单核多前端响应式体系**：底层基于 Glitch-Free Push-Pull Signal DAG，同时原生兼容 **MVVM 编译期零反射绑定（`CommunityToolkit.Mvvm`）**、**R3（`WowUI.Reactive.R3`，AOT/WASM 首选）** 与 **Rx.NET（`WowUI.Reactive.Rx`）**。
- **完整组件生态与 38 个锁步 NuGet 包（类 Avalonia 单包开箱编译）**：顶层核心聚合包 `WowUI` 与一站式宿主包 `WowUI.Desktop` / `WowUI.Mobile` / `WowUI.Browser` 及全系 UI 组件库均自底向上自动传递编译期源生成器（`WowUI.Compiler` + `CommunityToolkit.Mvvm`），跨平台类库或插件仅需安装 **1 个包** 即可编译 `.wowui`，且 `WowUI.Desktop.DevTools` / `WowUI.Mobile.DevTools` 在 Release 构建与发布时自动剥离至 **0 个编译期/开发期 DLL**；内置 8 大原生 GPU 组件与图标库（`WowUI.Controls`、`WowUI.AntDesign` 70 组件 / 102 文件、`WowUI.ArcDesign` 276 组件、`WowUI.AntDesign.Mobile` 69 组件、`WowUI.AntDesign.Charts` 42 图表、`WowUI.AntDesign.X` 16 AI 组件、`WowUI.AntDesign.Web3` 12 多链组件、`WowUI.Lucide.Icons` 2,199 矢量图标 + 325 别名）、流式原生 GPU Markdown/LaTeX/Mermaid 引擎（`WowUI.LiveMarkdown`）、零反射声明式路由（`WowUI.Router`）与 5 套官方 `dotnet new` 模板（`WowUI.Templates`）。
- **开箱即用的双 IDE 工具链与 Chrome F12 级调试器**：共享 Native AOT 语言服务器（`wowui-lsp`）、双模实时交互分栏预览（`WowUI.PreviewHost`）与 TextMate 语法，同步支撑 **Visual Studio 2022/2026** 与 **VS Code**；内置一行 `builder.UseDeveloperTools()` 接入的 Debug 双路径热重载与 F12 调试器（Release / AOT 自动裁剪至零字节）。

---

## 快速入门

### 1. 环境准备

| 依赖项 | 最低要求 | 用途说明 |
| :--- | :--- | :--- |
| **.NET 11 SDK** | `11.0.100+`（`LangVersion=preview`） | 构建、运行、单元测试与 NuGet 打包 |
| **原生图形运行时** | Windows / Linux 需 Vulkan；macOS 需 Metal | NImpeller 原生 GPU 渲染（无 GPU 环境可用 `--headless`） |
| **Visual Studio C++ 生成工具** | 可选（Windows Native AOT 链接所需） | 发布 `<PublishAot>true</PublishAot>` 单文件原生程序 |
| **移动端 / WASM 工作负载** | 可选（`android` / `ios` / `wasm-tools`） | 仅构建 Android、iOS 或 WebAssembly 目标时需要 |

---

### 2. 安装 IDE 插件（Visual Studio / VS Code）

每次发版 CI 会自动编译 **Visual Studio VSIX** 与三平台 **VS Code VSIX**（均内嵌对应平台的 Native AOT `wowui-lsp` 语言服务器与 `wowui-preview-host` 实时预览宿主），并上传至 [GitHub Releases](https://github.com/joesdu/wow-ui/releases) 资产列表。

#### Visual Studio 2022 / 2026（`amd64`）

1. 前往 [GitHub Releases](https://github.com/joesdu/wow-ui/releases) 下载 `WowUI.VisualStudio-<version>.vsix`。
2. 关闭 Visual Studio 后**双击 `.vsix` 文件**完成安装（支持覆盖升级，无需先卸载旧版）。
3. 打开任意 `.wowui` 文件即可获得 TextMate 语法高亮、LSP v2 增量智能感知（含自动 `@using`、C# 补全、键入 `;`/`}`/`Enter` 格式化、F2 重命名）以及编辑器右侧可拖拽四向分屏的**实时交互预览**。

#### VS Code（`^1.95.0`）

1. 前往 [GitHub Releases](https://github.com/joesdu/wow-ui/releases) 按操作系统下载对应 `.vsix`：
   - Windows x64：`wowui-vscode-win32-x64-<version>.vsix`
   - Linux x64：`wowui-vscode-linux-x64-<version>.vsix`
   - macOS Apple Silicon：`wowui-vscode-darwin-arm64-<version>.vsix`
2. 通过命令行或在 VS Code 扩展面板（右上角 `...` -> **Install from VSIX...**）安装：

```powershell
code --install-extension wowui-vscode-win32-x64-0.3.2.vsix
```

3. 打开 `.wowui` 文件后，点击编辑器标题栏右上角的 **Open Live Preview to the Side** / **Open Live Preview Below** 图标即可开启双模实时分栏预览（支持实时运行态交互、亚 50ms 样式热修补、主题/视口切换及 Inspect 盒模型点击跳转源码）。

> [!TIP]
> 如需从源码本地自行打包 IDE 插件：
> - Visual Studio：`.\tooling\vs-wowui\build-vsix.ps1`（输出至 `artifacts\vsix\WowUI.VisualStudio.vsix`）
> - VS Code：在 `tooling/vscode-wowui` 目录运行 `bun run package`（详见 [tooling/vscode-wowui/README.md](tooling/vscode-wowui/README.md) 与 [tooling/vs-wowui/README.md](tooling/vs-wowui/README.md)）

---

### 3. 安装项目模板并创建应用

安装官方脚手架包 `WowUI.Templates`（内置 5 套项目模板）：

```powershell
# 安装最新版本官方模板包（或指定版本：dotnet new install WowUI.Templates::0.1.16）
dotnet new install WowUI.Templates

# 查看已安装的 WowUI 模板
dotnet new list wowui
```

| 模板短名称 | 适用场景 | 包含能力 |
| :--- | :--- | :--- |
| `wowui-desktop` | 最小原生 GPU 桌面应用 | `WowUI.Desktop` + `WowUI.Desktop.DevTools`、DI 依赖注入、FPS 帧率控制（`--fps`） |
| `wowui-antd` | 多页 Ant Design 桌面应用 | `WowUI.Desktop` + `WowUI.Desktop.DevTools` + `WowUI.AntDesign` + `WowUI.Router` |
| `wowui-arc` | Arc Design 桌面应用 | `WowUI.Desktop` + `WowUI.Desktop.DevTools` + `WowUI.ArcDesign`（OKLCH 强调色与紧凑主题） |
| `wowui-mobile` | 跨平台移动应用（Android / iOS） | `WowUI.Mobile` + `WowUI.AntDesign.Mobile`（自动传递 `.wowui` 编译器） |
| `wowui-wasm` | 浏览器 Skwasm 应用（WebAssembly） | `WowUI.Browser` + `WowUI.AntDesign`（自动传递 `.wowui` 编译器） |

创建一个内置 Ant Design 与声明式路由的桌面应用并立即运行：

```powershell
# --fps 支持 vsync（默认）| 60 | 120 | 144 | uncapped
dotnet new wowui-antd -n MyWowApp --fps 120
cd MyWowApp
dotnet run
```

---

### 4. 引用 NuGet 包（推荐，类 Avalonia 模式）或使用 `WowUI.Sdk`

WowUI 采用对标 **Avalonia** 的单包聚合与编译期资产自动传递设计：
- **无需手写 `WowUI.Compiler`、`WowUI.Mvvm` 或 `<AdditionalFiles>`**：无论安装顶层核心包 **`WowUI`**、平台宿主包（`WowUI.Desktop` / `WowUI.Mobile` / `WowUI.Browser`），还是任意 UI 组件库（`WowUI.ArcDesign` / `WowUI.AntDesign`），都会自动传递编译期 `.wowui`、`[DesignToken]` 与 `CommunityToolkit.Mvvm` 源生成器，且分析器绝不进入 `bin/` 或发布目录。
- **直接通过 NuGet 管理器一键升级**：所有依赖均为标准 `<PackageReference>`，可在 Visual Studio / Rider NuGet 包管理器、`dotnet add package` 或 `Directory.Packages.props` 中直接升级版本。
- **开发期工具在 Release 下自动物理剥离**：即使直接从 NuGet 界面无条件安装 `WowUI.Desktop.DevTools`（无需手写 `Condition`），Debug 下自动激活 F12 调试器与热重载，**Release 构建与发布时其内置 MSBuild 目标会自动从 `bin/Release/`、`publish/` 与 `*.deps.json` 中完全剥离全部开发期/编译期 DLL（0 残留）**。

```xml
<!-- 场景 1：桌面应用宿主项目（标准 Microsoft.NET.Sdk） -->
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <!-- 发布正式桌面应用可改为 WinExe 以隐藏控制台窗口 -->
    <OutputType>Exe</OutputType>
    <TargetFramework>net11.0</TargetFramework>
  </PropertyGroup>

  <ItemGroup>
    <PackageReference Include="WowUI.Desktop" Version="0.1.16" />
    <!-- 可选开发期 F12 与热重载：无需写 Condition，Release 构建/发布自动 0 DLL 剥离 -->
    <PackageReference Include="WowUI.Desktop.DevTools" Version="0.1.16" />
    <!-- 按需选择 UI 组件库与可选能力 -->
    <PackageReference Include="WowUI.AntDesign" Version="0.1.16" />
    <PackageReference Include="WowUI.Router" Version="0.1.16" />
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
    <PackageReference Include="WowUI" Version="0.1.16" />
  </ItemGroup>
</Project>
```

```xml
<!-- 场景 3：动态加载插件类库（编译 .wowui 且输出目录 0 个 WowUI 运行时 DLL） -->
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <TargetFramework>net11.0</TargetFramework>
    <EnableDynamicLoading>true</EnableDynamicLoading>
  </PropertyGroup>
  <ItemGroup>
    <PackageReference Include="WowUI" Version="0.1.16" ExcludeAssets="runtime" />
  </ItemGroup>
</Project>
```

> **可选进阶：使用 `WowUI.Sdk`（MSBuild Project SDK）**  
> 对于大型多项目 + CPM（`Directory.Packages.props`）仓库，若希望自动注入核心与开发期包的锁步 `<PackageVersion>`，仍可按需使用 `<Sdk Name="WowUI.Sdk" Version="0.1.16" />`（附加式）、`<Project Sdk="WowUI.Sdk/0.1.16">`（根式）或在 `global.json` 中声明 `"msbuild-sdks": { "WowUI.Sdk": "0.1.16" }`，两种模式 100% 兼容。

最小 `Program.cs` 入口：

```csharp
using WowUI.AntDesign;
using WowUI.Desktop;
using WowUI.Router;
using MyWowApp;
using MyWowApp.Pages;

var builder = WowUIDesktopApplication.CreateBuilder(args);
builder.Window.Title = "My WowUI App";
builder.Window.Width = 1040;
builder.Window.Height = 680;

builder.UseAntDesign()
    .UseRouter(routes => routes
        .Map<HomePage>("/")
        .MapFallback<HomePage>())
    .UseDeveloperTools(); // Debug 下启用热重载与 F12 调试面板，Release/AOT 零字节裁剪

using var app = builder.Build();
return app.Run<AppShell>();
```

> [!NOTE]
> - **体积敏感的 Native AOT 应用**：可用 `WowUIDesktopApplication.CreateSlimBuilder(args)` 替代 `CreateBuilder(args)`，仅保留 DI、命令行配置与主机生命周期，进一步缩减二进制体积。
> - **组件库按需组合**：可自由追加 `WowUI.ArcDesign`、`WowUI.AntDesign.Charts`、`WowUI.AntDesign.X`、`WowUI.AntDesign.Web3`、`WowUI.Lucide.Icons`、`WowUI.LiveMarkdown`、`WowUI.Reactive.R3`（首选流式扩展）或 `WowUI.Reactive.Rx`。

---

### 5. 开发调试、热重载与发布事项

- **Debug 双路径热重载 + F12 调试器**：
  - 使用 `dotnet watch run` 启动后，修改 `.wowui` 的 `<style>` 区块走**亚 100ms 样式热替换快路径**（0 节点重建、保留输入与 Signal 状态）；修改结构或 C# 逻辑则走 `.NET MetadataUpdateHandler` 原位重挂载并保留 `HotReloadStateBag`。
  - 调用 `builder.UseDeveloperTools()` 后，按 **F12** 即可打开应用内原生 GPU 调试面板（支持 65+ CSS 属性热改、样式表开关、盒模型叠加层、64 步 Undo/Redo、6 阶段帧火焰图与远程浏览器检查器）。
- **Native AOT 发布注意事项**：
  - 仓库外通过 `<PackageReference>` 引用的项目，发布 Native AOT 时请在 `.csproj` 中设置 `<PublishAot>true</PublishAot>`，或显式运行：
    ```powershell
    dotnet publish -c Release -r win-x64 -p:PublishAot=true
    ```
  - 切勿对包含 `netstandard2.0` 源生成器的解决方案全局传入 `-p:PublishTrimmed=true`（会触发 `NETSDK1124`）；仓库内示例请使用 `-p:WowUIVerifyTrimmed=true`。
- **移动端与 WebAssembly 条件构建**：
  ```powershell
  # 安装可选工作负载
  dotnet workload install android ios wasm-tools

  # 开启对应平台目标构建
  dotnet build -p:EnableMobileTargets=true
  dotnet publish -c Release -p:EnableWasmTarget=true
  ```

---

## `.wowui` 语法特点

`.wowui` 融合了 **React TSX 的直观组合**、**单文件组件的高内聚** 与 **C# 15 的零反射强类型安全**，同时支持三种完全互通的开发风格：
1. **C+D `@component` 声明形式（推荐）**：显式导出组件类名与响应式参数，支持相对路径 `@import` 引入 `.wowui`、`.css`、`.less`、`.svg`，默认启用 `scoped` 样式隔离，可选配合同名 `.wowui.cs` 代码后置文件（IDE 自动嵌套折叠）。
2. **经典三段式形式（100% 向后兼容）**：顶层指令（`@namespace` / `@using` / `@param`）+ `<script>` / `<template>` / `<style>`。
3. **纯 C# 声明式构建（`DeclarativeUi` / `Ui.*`）**：与 `.wowui` 双向无缝互操作，适合高度动态的组件库编写。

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
    private readonly Signal<List<string>> _items = new(["Design Token", "NImpeller GPU"]);

    private void AddTask()
    {
        if (string.IsNullOrWhiteSpace(_draft.Value)) return;
        _items.Value = [.._items.Value, _draft.Value.Trim()];
        _draft.Value = "";
    }

    return (
        <div class="board" class:compact={_compact.Value}>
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
  display: flex;
  flex-direction: column;
  gap: {token.MarginMD};
  padding: {token.PaddingLG};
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
    border-color: {token.ColorPrimary};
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
        PARSE["词法/语法解析 + 路径校验 (WOW001-WOW031)"]
        SPLIT["按依赖切片增量缓存 (ExportHeader / ScopedInput)"]
        EMIT_UI["保留树构建 + 细粒度 EffectSlot / INPC Observer"]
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

**关键语法特性速览**：
- **编译期零 XML SVG 导入**：`@import Icon = "./logo.svg";` 在编译期预烘焙为原生 GPU `VectorPath` 静态常量，运行时零 `System.Xml` 依赖，支持 `Size` / `Color`（自动继承 `currentColor`）/ `Rotate` / `OnClick`。
- **多源样式有序层叠**：外置 `@import "*.css"` / `"*.less"` 按声明顺序编译，本地 `<style>` 块最后叠加；LESS 变量与 Mixin 按文件隔离不泄漏，全来源共享组件 Design Token。
- **合成器与内联快车道**：`style:translateX` / `style:translateY` / `style:opacity` 直接标脏 `CompositorOnly`，完全跳过布局与重录；`state:disabled` / `state:loading` / `class:active` 走位掩码 $O(1)$ 更新。
- **插槽与跨程序集元数据**：支持默认 `<slot />` 与具名 `<slot name="extra" />`，编译器自动发射 `[WowDeclaredSlots]` PE 元数据，外部 NuGet 消费者同样享有准确的 LSP 补全与 `WOW030` 校验。

完整规范与 `WOW001`–`WOW031` 诊断表详见 [docs/WOWUI_SYNTAX.md](docs/WOWUI_SYNTAX.md)。

---

## 渲染原理与核心架构

### 总体分层架构

WowUI 采用严格分层的零反射架构，核心运行时与渲染抽象层完全平台无关，通过统一的 **18 类 `DisplayList IR`** 指令流隔离五端原生 **NImpeller** 与浏览器端 **Skwasm**：

```mermaid
flowchart TD
    subgraph DX["开发层与编译工具链 (Build-Time / IDE)"]
        SFC[".wowui 单文件组件 + .less / .svg"]
        CS["纯 C# 15 组件 / CSS-in-C# / ViewModel"]
        GEN["WowUI.Compiler (Roslyn Incremental Source Generator)"]
        IDE["LSP v2 (wowui-lsp) + Live Preview + VS / VS Code 插件"]
    end

    subgraph CORE["WowUI 核心运行时 (.NET 11 Native AOT / Zero Reflection)"]
        REACTIVE["统一响应式内核 (Glitch-Free Signals + R3 / Rx.NET + MVVM)"]
        THEME["Design Token 引擎 (Seed -> Map -> Alias -> Component + ThemeHash 缓存)"]
        ARENA["面向数据 NodeArena (SoA) + 保留树 + Keyed LIS Reconciler"]
        STYLE["双层样式引擎 (共享 StyleSheetHandle + 节点 InlineStyleSlot)"]
        LAYOUT["纯 C# 原生布局引擎 (Flexbox L1 + CSS Grid L1 + Positioned + RTL)"]
        INPUT["输入与无障碍系统 (HitTest / 冒泡捕获 / 焦点 / IME / DragDrop / SemanticsTree)"]
    end

    subgraph RENDER["统一渲染抽象与六端后端 (DisplayList IR)"]
        PIPE["6 阶段帧渲染管线 (DisplayList IR + RepaintBoundary + 双线程流水线)"]
        IMP["WowUI.Rendering.Impeller (Avalonia.NImpeller / AOT Shaders)"]
        WEB["WowUI.Rendering.Web (Skwasm / SkiaSharp WASM, 桌面 AOT 零引用)"]
        PAL["纯原生 PAL (Win32 / Cocoa / Wayland+X11 / Android / iOS / Browser)"]
        GPU["原生 GPU (Vulkan / Metal / GLES) & 浏览器 Canvas (Skwasm)"]
    end

    SFC --> GEN
    CS --> GEN
    IDE -.->|"静态分析 / 实时预览"| SFC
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
    PIPE -->|"Win / Mac / Linux / Android / iOS"| IMP
    PIPE -->|"WebAssembly"| WEB
    IMP --> GPU
    WEB --> GPU
    PAL -->|"Surface / Vsync / 生命周期"| PIPE
    PAL -->|"键鼠 / 触控 / IME / 文件对话框"| INPUT
```

---

### 六阶段按需 GPU 渲染管线

为满足 120fps（8.33 ms 帧预算）与静止界面零 CPU 消耗，WowUI 实现了严格的**按需驱动 6 阶段渲染管线**与不可变 `DisplayList` 缓存：

```mermaid
sequenceDiagram
    participant OS as OS 窗口 / Vsync 信号
    participant UI as UI 线程 (Managed Native AOT)
    participant RAS as Raster / NImpeller 线程
    participant GPU as Vulkan / Metal / GLES / Skwasm

    OS->>UI: 1. Vsync Tick 与原生输入事件 (Mouse / Touch / Key / IME)
    UI->>UI: 2. HitTest 命中测试与事件冒泡 (更新 :hover / :active / :focus)
    UI->>UI: 3. Reactive Flush (拓扑求值 Signal DAG / R3 / 动画插值)
    UI->>UI: 4. 增量 Style 与 Layout (仅遍历 Dirty 子树, 止步于 RelayoutBoundary)
    Note over UI: 若整棵树无脏标记, 跳过后续阶段直接休眠 (Idle CPU = 0%)
    UI->>RAS: 5. Paint: 仅重录 Dirty RepaintBoundary 的不可变 DisplayList IR
    RAS->>GPU: 6. 提交根 DisplayList 至 Surface (预编译 AOT Shader 执行)
    GPU->>OS: Swapchain Present (零 Shader Jank)
```

**渲染性能核心设计**：
- **消除首帧着色器卡顿（Zero Shader Jank）**：原生五端基于 Flutter Impeller（`Avalonia.NImpeller`），常用 UI 着色器在构建期预编译（AOT Shaders），避免首次展示圆角、渐变或模糊时临时编译着色器导致掉帧。
- **不可变 `RepaintBoundary` 缓存**：滚动容器、弹窗与高频动画层自动或显式建立重绘边界；列表滚动时子项 `DisplayList` 零重录，仅更新外层平移矩阵。
- **`DualThreadPipelined` 双线程光栅化**：UI 线程录制完成不可变 `DisplayList` 后立即移交独立 Raster 线程提交 GPU，隐藏复杂界面的 GPU 提交延迟。
- **文本排版与纹理缓存**：`ImpellerParagraph` 维护文本指标与段落 LRU 缓存（静态文本每帧零重排），图片使用纯托管 `Sdcb.SimdCodecs` 解码并进入 GPU `ImpellerTexture` LRU 显存池，CJK 与彩色 Emoji 按需懒加载。

---

### 六端图形与窗口后端矩阵

| 目标平台 | .NET 11 运行与编译模式 | 图形后端 | 窗口与 Surface 方案 | 一站式宿主包 |
| :--- | :--- | :--- | :--- | :--- |
| **Windows** | CoreCLR + **Native AOT** | **NImpeller（Vulkan）** | 纯原生 Win32 `HWND` + `VkSurfaceKHR` | `WowUI.Desktop` |
| **macOS** | CoreCLR + **Native AOT** | **NImpeller（Metal）** | 纯原生 `[LibraryImport]` Cocoa `NSView` + `CAMetalLayer`（零 SDL3） | `WowUI.Desktop` |
| **Linux** | CoreCLR + **Native AOT** | **NImpeller（Vulkan / GLES）** | 纯原生 `[LibraryImport]` Wayland / X11 + `VkSurfaceKHR`（零 SDL3） | `WowUI.Desktop` |
| **Android** | CoreCLR + Native AOT / R2R | **NImpeller（Vulkan / GLES）** | `SurfaceView` + `ANativeWindow`（切后台无损重建 Surface） | `WowUI.Mobile` |
| **iOS** | CoreCLR + **强制 Native AOT** | **NImpeller（Metal）** | 纯原生 `UIView` + `CAMetalLayer` + 静态 `impeller.framework` | `WowUI.Mobile` |
| **WebAssembly** | Mono WASM（Interp / **WASM-AOT**） | **Skwasm / SkiaSharp** | HTML `<canvas>` + `wwwroot/wowui-skwasm.js`（零 HTML DOM 桥接） | `WowUI.Browser` |

---

### Design Token 与双层样式引擎

Web 端 CSS-in-JS 需要拼接 CSS 字符串并注入 `<style>` 由浏览器重新解析 CSSOM；WowUI 自持渲染与样式引擎，编译期直接求值为紧凑二进制规则表（`ResolvedStyleSheet`），并严格划分**主题缓存通道**与**高频内联快车道**：

```mermaid
flowchart LR
    SEED["1. SeedToken (主色 / 字号 / 圆角 / 动效单位)"] --> ALG["可组合 Algorithm (Default / Dark / Compact)"]
    ALG --> MAP["2. MapToken (HSV 10 阶色板 / 高度与阴影梯级)"]
    MAP --> ALIAS["3. AliasToken (语义变量: ColorBgContainer / ColorText)"]
    ALIAS --> COMP["4. ComponentToken ([DesignToken] 生成零反射 *TokenPatch)"]
    COMP -->|"按 ThemeHash + CompId 共享 4 字节句柄"| L1["Layer 1: 主题共享 StyleSheetHandle (切主题仅重算挂载组件种类)"]

    SIG["细粒度 Signal (style:translateX / width / opacity)"] --> L2["Layer 2: 节点级 InlineStyleSlot (O(1) 直写, 零缓存失效)"]

    L1 --> DIRTY{"属性脏位分级"}
    L2 --> DIRTY
    DIRTY -->|"transform / opacity"| D1["CompositorOnly (跳过布局与重录)"]
    DIRTY -->|"color / background / shadow"| D2["PaintOnly (零重排, 仅重录边界)"]
    DIRTY -->|"width / padding / font-size"| D3["LayoutAffecting (止步于 RelayoutBoundary)"]
```

---

### 面向数据的 `NodeArena` 与纯 C# 布局引擎

- **紧凑 Arena 内存布局（SoA）**：UI 树不再是充满重型对象引用的 `DependencyObject` 图，而是由 4 字节 `NodeId`（索引 + 代际版本号防悬垂引用）索引的连续结构体数组（拓扑、盒模型、脏标记、视觉样式、变换矩阵分表存放），大幅提升 CPU Cache 局部性并消除帧热路径 GC。
- **为什么坚持纯 C# 布局引擎而非 FFI 绑定 Yoga / Taffy？**  
  布局 Flexbox / Grid 测量文本节点时，必须回调排版引擎获取文本固有尺寸。若通过 FFI 调用外部 C++/Rust 布局库，每个文本节点都会触发 `C# -> Native Layout -> 回调 C# -> Native Impeller -> 返回` 的高频跨边界乒乓开销，且需维护 9+ 平台 ABI 的原生交叉编译。纯 C# 15 实现的 `WowUI.Layout` 与 `NodeArena` 零拷贝共享内存，天然覆盖六端（含 WASM），内置 **9-slot 测量缓存**防止嵌套 Flex 指数退化（$O(2^n) \to O(n)$）。

---

### 单核多前端响应式架构

- **Glitch-Free Push-Pull Signal DAG**：状态写入仅推送 `MaybeDirty` 标记，绝不重复求值菱形依赖；在每帧 `FlushReactive` 阶段按拓扑顺序批量合帧求值。
- **零反射 MVVM 协同**：直接兼容 `CommunityToolkit.Mvvm`（`[ObservableProperty]` / `[RelayCommand]` / `IAsyncRelayCommand`），编译期静态展开多段属性路径观察者（如 `vm.Order.Customer.Name`），支持 `ObservableCollection<T>` 增量同步。
- **双轨流式编程**：`WowUI.Reactive.R3` 为官方首选（零分配、无 `ThreadPool` 依赖，适配 Native AOT 与单线程 WASM）；`WowUI.Reactive.Rx` 为存量 `System.Reactive` / ReactiveUI 项目提供完整兼容适配。

---

## 实测性能与 AOT 基线

以下数据均来自本仓库实测报告（详见 [docs/BENCHMARKS_AND_AOT.md](docs/BENCHMARKS_AND_AOT.md) 与 `benchmarks/WowUI.Benchmarks`）：

| 测量维度 | 场景 | 实测结果 | 托管分配 / 告警 |
| :--- | :--- | ---: | :--- |
| **Flexbox 布局** | 10,000 节点全量布局 | **1,614 μs** | **0 B** |
| **增量重排** | 10,000 节点 `RelayoutBoundary` 局部重排 | **10.11 μs** | **0 B** |
| **CSS Grid 布局** | 1,000 单元格（`10×100` 混合轨道） | **140.30 μs** | **0 B** |
| **样式解析** | 10,000 节点全量 / 单脏节点增量 | **1,336 μs / 2.94 μs** | **0 B** |
| **全局主题切换** | 10,000 节点 Light ↔ Dark（`PaintOnly`） | **1.153 ms** | **0 B** |
| **虚拟列表滚动** | 100,000 项变高 Fenwick 树步进（120 px） | **6.59 μs** | 1.81 KB |
| **稳态帧门禁** | 12 项 Release `ZeroAlloc` 自动化回归测试 | 全数通过 | **0 B / 0 GC** |
| **Native AOT（`win-x64`）** | `wowui-lsp` / `Demo.HotReload` / `Demo.Desktop` / `Demo.Gallery` | **5.29 / 11.43 / 16.45 / 17.76 MB**（含 `impeller.dll`） | **0 个 `IL2xxx`/`IL3xxx` 警告** |

---

## 组件生态与工程结构

### 组件与扩展包生态（38 个锁步 NuGet 包）

| 类别 | 核心包 | 亮点能力 |
| :--- | :--- | :--- |
| **顶层跨平台核心包** | **`WowUI`** | 对标 `Avalonia` 的单包聚合入口：整合 `Core`/`Reactive`/`Mvvm`/`Style`/`Layout`/`Controls`/`Hosting` 与编译期源生成器（零平台后端污染、零额外 DLL） |
| **一站式应用宿主** | `WowUI.Desktop` · `WowUI.Mobile` · `WowUI.Browser` · `WowUI.Hosting` | 统一通用主机（DI/配置/日志）、多窗口、原生文件对话框、系统级 Drag & Drop、i18n、手动 FPS 锁、`.UseDeveloperTools()`，自动传递 `WowUI.Compiler` |
| **声明式路由** | `WowUI.Router` | 零反射静态路由表、路径与查询参数提取、嵌套 `<RouterOutlet />` 与导航守卫 |
| **基础与文档控件** | `WowUI.Controls` · `WowUI.LiveMarkdown` | 惯性滚动、10 万项虚拟列表、12 方位 Portal 浮层、IME 文本编辑、原生 GPU 流式 Markdown / 17 语言代码高亮 / 纯 C# LaTeX / GPU Mermaid |
| **Ant Design 生态** | `WowUI.AntDesign` · `.Mobile` · `.Charts` · `.X` · `.Web3` | 70 桌面组件（102 文件）、69 移动组件、42 矢量图表、16 AI 对话与流式 Agent 组件、12 多链 Web3 组件，全库接入 `SemanticsTree` |
| **Arc Design 生态** | `WowUI.ArcDesign` | 276 个现代 C+D 组件、OKLCH 8 强调色、Dock / Workflow / EditorsPro / AI / Blocks / Mobile |
| **矢量图标库** | `WowUI.Lucide.Icons` | Lucide `v1.94.0` 全部 **2,199 个原生 GPU 矢量图标 + 325 别名**，三层 Native AOT Tree-Shaking |
| **编译器、SDK 与工具** | `WowUI.Desktop.DevTools` · `WowUI.Mobile.DevTools` · `WowUI.Compiler` · `WowUI.Sdk` · `WowUI.Templates` | Debug 热重载与 F12 宿主挂接（Release 自动 0 DLL 剥离）、Roslyn 增量源生成器、可选 MSBuild SDK、5 套官方 `dotnet new` 模板 |

完整 38 包分层依赖图详见 [docs/VERSIONING.md](docs/VERSIONING.md)。

### 仓库目录结构

- `src/WowUI.Core`：紧凑 `NodeArena`（SoA）、`NodeId`、组件基类、路由事件、Drag & Drop、`SemanticsTree` 与 i18n 契约。
- `src/WowUI.Reactive*` / `WowUI.Mvvm`：Glitch-Free Signal 内核、MVVM 零反射绑定、R3 首选与 Rx.NET 兼容适配。
- `src/WowUI.Style` / `WowUI.Layout`：三层 Design Token、`FastColor`、CSS-in-C#、动画引擎与纯 C# Flexbox / Grid / Positioned / RTL 布局引擎。
- `src/WowUI.Rendering.*`：`DisplayList IR`、6 阶段帧管线、`Sdcb.SimdCodecs` 图片解码、NImpeller 原生渲染后端与 WebAssembly Skwasm 后端。
- `src/WowUI.Platform.*` / `WowUI.Hosting` / `WowUI.Desktop` / `WowUI.Mobile` / `WowUI.Browser`：六端纯原生平台宿主与通用主机。
- `src/WowUI.Controls` / `WowUI.LiveMarkdown` / `WowUI.Router` / `WowUI.AntDesign*` / `WowUI.ArcDesign` / `WowUI.Lucide.Icons`：核心原语、路由与全系组件/图标库。
- `src/WowUI.Compiler.Core` / `WowUI.Compiler`：`.wowui` 与 LESS/SVG 解析器及 Roslyn 增量源生成器。
- `src/WowUI.LanguageServer` / `WowUI.HotReload` / `WowUI.DevTools*`：Native AOT LSP v2 服务器、热重载与 F12 调试器。
- `src/WowUI.Templates` / `templates/`：5 套官方 `dotnet new` 脚手架模板。
- `tooling/`：`WowUI.PreviewHost` 双模预览宿主、`grammars/` 唯一真源 TextMate 语法、`vscode-wowui` 与 `vs-wowui` IDE 扩展。
- `samples/` / `tests/` / `benchmarks/` / `build/`：六端演示示例、单元测试、微基准与自动化校验/打包脚本。

---

## 从源码构建与验证

克隆仓库后请先启用提交钩子，再运行标准验收脚本：

```powershell
# 0. 启用提交校验钩子
git config core.hooksPath .githooks

# 1. 标准一键验收：完整重建（-warnaserror）+ 全量单测 + 无头演示
.\build\verify.ps1

# 2. 追加 Vulkan GPU 冒烟截屏与 Native AOT 发布验收
.\build\verify.ps1 -Gpu -Aot -Screenshot artifacts\verify\gpu.bmp

# 3. 体验内置演示程序
dotnet run --project samples/WowUI.Demo.Desktop       # 基础桌面实验室 + F12 调试器
dotnet run --project samples/WowUI.Demo.Gallery       # Ant Design 全生态组件画廊
dotnet run --project samples/WowUI.Demo.ArcGallery    # Arc Design 276 组件画廊
dotnet watch --project samples/WowUI.Demo.HotReload   # Debug 双路径热重载演示

# 4. 本地打包全部 38 个 NuGet 包并运行仓库外单包/桌面/5 套模板/SDK 端到端烟雾测试
.\build\pack.ps1
```

---

## 文档导航

| 文档 | 内容说明 |
| :--- | :--- |
| [在线 Skwasm Playground](https://joesdu.github.io/wow-ui/playground/) | 浏览器零安装直接体验原生 Skia WASM 渲染与交互 |
| [docs/tutorial/README.md](docs/tutorial/README.md) | 10 章中文实战教程：从环境准备、组件编写到复杂布局与 AOT 发布 |
| [docs/GETTING_STARTED.md](docs/GETTING_STARTED.md) | 快速上手参考：宿主配置、手动循环、热重载、F12 与 AOT 细节 |
| [docs/WOWUI_SYNTAX.md](docs/WOWUI_SYNTAX.md) | `.wowui` 完整语法规范（C+D `@component`、经典三段式、`WOW001`–`WOW031`） |
| [docs/ARCHITECTURE.md](docs/ARCHITECTURE.md) | 框架完整架构设计与工程权衡 |
| [docs/COMPONENTS.md](docs/COMPONENTS.md) · [docs/LUCIDE_ICONS.md](docs/LUCIDE_ICONS.md) | Ant Design 全量组件与 Token 目录、Lucide 2,199 矢量图标指南 |
| [docs/CROSS_PLATFORM.md](docs/CROSS_PLATFORM.md) | 六端平台实现细则、工作负载安装与诚实验证边界 |
| [docs/BENCHMARKS_AND_AOT.md](docs/BENCHMARKS_AND_AOT.md) | BenchmarkDotNet 微基准、零分配回归与 Native AOT 预算门禁 |
| [docs/VERSIONING.md](docs/VERSIONING.md) | 38 个 NuGet 包分层拓扑、单包编译与零残留隔离规范、SemVer 2.0 承诺与发布清单 |
| [docs/ROADMAP.md](docs/ROADMAP.md) · [CHANGELOG.md](CHANGELOG.md) | 路线图、里程碑验收记录与版本变更日志 |
| [AGENTS.md](AGENTS.md) | 贡献者与 AI 代理工程规范 |

## 许可证

本项目基于 [MIT License](LICENSE) 开源。
