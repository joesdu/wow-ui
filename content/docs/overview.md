# WowUI

**简体中文** | [English](README.en.md)

[![.NET 11](https://img.shields.io/badge/.NET-11%20%7C%20C%23%2015-512BD4?logo=dotnet)](https://dotnet.microsoft.com/)
[![Version](https://img.shields.io/badge/version-0.2.2-1677FF)](CHANGELOG.md)
[![License: MIT](https://img.shields.io/badge/license-MIT-22C55E)](LICENSE)
[![Platforms](https://img.shields.io/badge/platforms-Win%20%7C%20macOS%20%7C%20Linux%20%7C%20Android%20%7C%20iOS%20%7C%20WASM-0EA5E9)](docs/CROSS_PLATFORM.md)
[![Online Playground](https://img.shields.io/badge/Playground-WASM%20Live-F59E0B)](https://joesdu.github.io/wow-ui/playground/)

**写起来像 React / Vue 一样直观爽快，跑起来是 `5.6 MB` 零反射 Native AOT 原生 GPU 程序。**

WowUI 是基于 **.NET 11 / C# 15** 的全六端（**Windows · macOS · Linux · Android · iOS · WebAssembly**）硬件加速声明式 UI 框架——无浏览器内核、无 Virtual DOM Diff，桌面 GPU 常态内存仅 **`30–64 MB`**，开箱内置 **500+ 原生 GPU 组件**与**毫秒级 IDE 实时交互设计器**。

**[浏览器零安装在线试玩 (WASM Playground)](https://joesdu.github.io/wow-ui/playground/)** · **[30 秒极速上手](#30-秒极速上手)** · **[全场景实机截图](#全场景实机画廊)** · **[10 章中文实战教程](docs/tutorial/README.md)** · **[下载 IDE 插件与 Releases](https://github.com/joesdu/wow-ui/releases)**

![WowUI 多端原生 GPU 实机展示（Ant Design 桌面画廊 · Arc Design 276 暗色工作台 · Android 真机沉浸界面）](docs/assets/readme/hero-showcase.png)

---

## 为什么值得一试？

| 核心体验 | WowUI 给你的答案 |
| :--- | :--- |
| **告别百兆内存与臃肿外壳** | 六端默认直连系统原生图形 API（**D3D11 / Metal / GLES 3.0 / WebGL 2.0**），**0 外部原生 DLL**；桌面 GPU 工作集常态 **`30–64 MB`**（2K 全屏 `< 100 MB`），Windows 单文件 AOT **`5.61 MB`** 起，Android NativeAOT APK **`5.70 MB`** |
| **React 级手感 + C# 15 零反射** | `.wowui` 单文件组件由 Roslyn 编译期直出「静态保留树 + 细粒度 Signal 绑定槽 + 二进制样式表」——**0 运行时模板解析、0 VDOM Diff、0 反射、稳态帧 0 GC** |
| **500+ 原生 GPU 组件与企业套件** | 内置 **Ant Design**（70 桌面 + 69 移动 + 42 图表 + 16 AI X + 12 Web3）、**Arc Design**（276 现代组件）、**LiveMarkdown**、**`WowUI.Reporting` 可视化报表引擎**与 **2,199 个 Lucide 矢量图标** |
| **~243 ms IDE 实时交互设计器** | **Visual Studio 2022/2026 & VS Code (`v0.4.2`)** 内置进程内 Roslyn 增量热编译器：**代码无需保存、无需 `dotnet build`**，直接内存热编译为可点击 `LIVE` 界面，右侧 `Props` 抽屉实时拨动 `Signal<T>` |
| **内置 F12 调试器 & 双路热重载** | 一行 `.UseDeveloperTools()` 获得亚 100ms 样式无损热替换与 Chrome 级 F12 工作台（4 层矢量盒模型、属性 Scrubbing、源码直跳）；**Release 构建与发布自动物理剥离至 0 开发期 DLL** |
| **类 Avalonia 单包即编 & 可插拔引擎** | 引用 **1 个 NuGet 包**自动传递 `.wowui` 与 MVVM 源生成器；支持一行 `.UseImpeller()`（Flutter Impeller）或 `.UseSkiaWasm()` 按需切换渲染后端，未用引擎 AOT 自动裁剪至 **0 字节** |

---

## 30 秒极速上手

无需安装额外原生依赖（仅需 `.NET 11 SDK`），**3 行命令**跑起你的第一个 120fps 原生 GPU 应用；或者先点击 **[在线 WebAssembly Playground](https://joesdu.github.io/wow-ui/playground/)** 在浏览器里直接体验：

```powershell
# 1. 安装官方项目模板包（也可指定版本：dotnet new install WowUI.Templates::0.2.2）
dotnet new install WowUI.Templates

# 2. 创建内置 Ant Design + 路由 + F12 调试器的桌面应用（--fps 支持 vsync | 60 | 120 | 144 | uncapped）
dotnet new wowui-antd -n MyWowApp --fps 120

# 3. 立即启动原生 GPU 窗口！
cd MyWowApp
dotnet run
```

**5 套官方 `dotnet new` 模板按需任选**：

| 模板短名称 | 适用场景 | 开箱预置能力 |
| :--- | :--- | :--- |
| `wowui-desktop` | 轻量原生 GPU 桌面应用 | `WowUI.Desktop`（D3D11/Metal/GLES3）+ `DevTools` + DI + `--fps` 帧率控制 |
| `wowui-antd` | 企业级 Ant Design 桌面应用 | `WowUI.Desktop` + `WowUI.AntDesign` + `WowUI.Router` + `DevTools` |
| `wowui-arc` | 现代风 Arc Design 桌面应用 | `WowUI.Desktop` + `WowUI.ArcDesign`（OKLCH 8 强调色 & 紧凑模式）+ `DevTools` |
| `wowui-mobile` | Android / iOS 原生移动应用 | `WowUI.Mobile`（零样板 Activity/Delegate 基类）+ `WowUI.AntDesign.Mobile` + 远程 F12 |
| `wowui-wasm` | 浏览器 WebGL 2.0 应用 | `WowUI.Browser`（系统字体动态图集，`0 KB` 字体下载、无需 C++ 重链接）+ `WowUI.AntDesign` |

---

## 全场景实机画廊

> 以下截图 **100% 来自本仓库 `samples/` 真实 GPU 渲染输出**（非设计稿），克隆仓库即可在本地一键运行同款工程。

### 1. 双旗舰设计系统：Ant Design 全家桶 & Arc Design 276 组件库

| ![Ant Design 全生态桌面画廊](docs/assets/readme/antd-gallery-light.png) | ![Arc Design 276 暗色紫罗兰工作台](docs/assets/readme/arc-gallery-dark.png) |
| :---: | :---: |
| **`WowUI.AntDesign` 全生态画廊** — 70 桌面组件、万行虚拟表格与三层 Design Token 毫秒级换肤 | **`WowUI.ArcDesign` 现代套件** — 276 个 C+D 组件、OKLCH 8 套强调色、圆角预设与实时 GPU 图表 |

### 2. AI 原生桌面与流式文档：Agent 工作流、27 语言高亮与原生 GPU Mermaid

| ![Arc Design AI Agent 组件套件](docs/assets/readme/arc-ai-suite.png) | ![Ant Design X 与原生 GPU 矢量 Mermaid](docs/assets/readme/antd-x-mermaid.png) |
| :---: | :---: |
| **`ArcDesign AI Suite` (22 组件)** — 上下文窗口预算条、命令面板、Agent 执行计划与思维链轨迹 | **`WowUI.AntDesign.X` & `LiveMarkdown`** — 流式对话、多语言语法高亮、RAG 引用与纯 GPU 矢量 Mermaid 图 |

### 3. R3 响应式流与数据可视化：空载 0% CPU 遥测 & 42 类 GPU 矢量图表

| ![R3 帧同步响应式流实验室](docs/assets/readme/r3-reactive-lab.png) | ![Ant Design Charts 42 类原生 GPU 图表](docs/assets/readme/antd-charts.png) |
| :---: | :---: |
| **`WowUI.Reactive.R3` 工作台** — `builder.UseR3()` 帧驱动流、静止 0% CPU 休眠、平滑面积图与双圆环仪表 | **`WowUI.AntDesign.Charts` (42 图表)** — 直方图、箱线图、KDE 小提琴图、热力图与悬停数据浮层 |

### 4. 120fps+ 硬件合成器实验室 & 应用内 Chrome 级 F12 调试工作台

| ![原生 GPU 性能与合成器实验室](docs/assets/readme/gpu-perf-lab.png) | ![应用内 F12 DevTools v2 调试工作台](docs/assets/readme/devtools-f12.png) |
| :---: | :---: |
| **硬件 GPU 性能实验室** — `0.98 ms` 管线帧耗时、矩阵变换与 2D 涟漪矩阵、16 段频谱，托管堆仅 `3.43 MB` | **F12 DevTools v2 工作台** — 4 层矢量盒模型透视、`Signal<T>` / CSS 实时微调、`.wowui:line` 源码直跳与 AI 诊断导出 |

### 5. 双 IDE 进程内 Roslyn 实时交互设计器（Visual Studio 2022/2026 & VS Code `v0.4.2`）

![Visual Studio 2026 进程内 Roslyn 实时交互设计器与 Props 信号面板](docs/assets/readme/vs-live-designer.png)

- **敲代码即见真交互，无需按 `Ctrl+S` 或等待 `dotnet build`**：内嵌有状态 Roslyn 增量热编译器，未保存的 `<template>` / `<script>` / `@param` 修改在 **`~243 ms`** 内直接内存热编译为可点击 `LIVE` 实例（零 `bin/*.dll` 文件锁，支持无 `.csproj` 的独立 `.wowui` 直编）。
- **`Props` 实时信号抽屉 + 盒模型点选跳源码**：在右侧抽屉直接拨动 `@param` 与 `Signal<T>`（`0.57 ms` 即时响应），开启 **Inspect** 悬停查看四层矢量盒模型并一键跳回对应 `.wowui` 行号。

### 6. 原生移动端交互与真机实拍：沉浸式工作台、`@liveActivity` 灵动胶囊与 GPU 图表

| ![NovaStudio 移动端原生 GPU 沉浸界面](docs/assets/readme/mobile-nova-studio.png) | ![.wowui 灵动胶囊与 120Hz 传感器实验室](docs/assets/readme/mobile-dynamic-island.png) | ![移动端原生 GPU 矢量图表](docs/assets/readme/mobile-gpu-charts.png) |
| :---: | :---: | :---: |
| **原生 GPU 沉浸式移动工作台** — 渐变沉浸顶栏、矢量圆环与悬浮胶囊导航栏 | **`@liveActivity` 灵动岛 & 硬件实验室** — 双端灵动胶囊、0-GC 相机流与 120Hz 传感器 | **`WowUI.AntDesign.Mobile` & `Charts`** — 69 个移动组件、触摸惯性滚动与 GPU 图表 |

> [!TIP]
> **克隆仓库一键体验上图全部同款 Demo**：
> ```powershell
> dotnet run --project samples/WowUI.Demo.Gallery       # Ant Design 全生态画廊（Core + Charts + Web3 + AI X）
> dotnet run --project samples/WowUI.Demo.ArcGallery    # Arc Design 276 组件画廊（OKLCH 换肤 + 交互图表）
> dotnet run --project samples/WowUI.Demo.R3Arc         # R3 响应式流 + 多窗口隔离 + 实时遥测实验室
> dotnet run --project samples/WowUI.Demo.Desktop       # 120fps+ GPU 性能实验室 + 按 F12 唤出调试工作台
> dotnet watch --project samples/WowUI.Demo.HotReload   # 体验亚 100ms 样式与逻辑双路径热重载
> ```

---

## 10 秒看懂代码：`.wowui` 单文件组件与单包集成

### 1. 声明式 `.wowui` 组件（零反射 C# 15 + Token-LESS 作用域样式）

`.wowui` 同时支持推荐的 **`@component` 函数式声明**、**经典三段式**及**纯 C# `DeclarativeUi`（`Ui.*`）**双向无缝混写，并可直接通过 `@import` 在编译期零 XML 开销内联 `.svg` 矢量图标与 `.less` 样式：

```wowui
@namespace MyApp.Pages;
@using WowUI.AntDesign;
@using WowUI.Reactive;
@import SaveIcon = "./assets/save-icon.svg";

@component TaskBoard(string Title = "今日待办") {
    private readonly Signal<string> _draft = new("");
    private readonly Signal<List<string>> _items = new(["1x SDF 原生 GPU 引擎", "Roslyn 内存实时设计器"]);

    private void AddTask()
    {
        if (string.IsNullOrWhiteSpace(_draft.Value)) return;
        _items.Value = [.._items.Value, _draft.Value.Trim()];
        _draft.Value = "";
    }

    return (
        <div class="board">
            <div class="header">
                <text class="title">{Title} ({_items.Value.Count})</text>
                <AntButton Type={AntButtonType.Primary} OnClick={AddTask}>
                    <SaveIcon Size={14} />
                    <text>添加</text>
                </AntButton>
            </div>

            <!-- 零反射双向绑定（同时支持 Signal<T> 与 CommunityToolkit.Mvvm 多段属性路径） -->
            <input class="draft" bind:value={_draft} placeholder="输入新任务..." />

            @for (var item in _items.Value; key: item; index: i) {
                <div class="row">
                    <text>#{i + 1} {item}</text>
                </div>
            }
        </div>
    );
}

<style scoped lang="less" token="AliasToken">
.board {
  display: flex;
  flex-direction: column;
  gap: {token.MarginSM};
  padding: {token.PaddingLG};
  background: {token.ColorBgContainer};
  border-radius: {token.BorderRadiusLG};
}

.header {
  flex-direction: row;
  justify-content: space-between;
  align-items: center;
}

.row {
  padding: {token.PaddingXS} {token.PaddingSM};
  border-radius: {token.BorderRadius};
  border: 1px solid {token.ColorBorderSecondary};
  &:hover { border-color: {token.ColorPrimary}; }
}
</style>
```

> 完整语法规范（插槽 `<slot>`、`@media` 响应式查询、`var(--*)`、CSS Grid、合成器动画快车道与 `WOW001`–`WOW033` 编译期诊断）详见 [docs/WOWUI_SYNTAX.md](docs/WOWUI_SYNTAX.md)。

---

### 2. 类 Avalonia 单包引用与可插拔入口

无需手写源生成器引用或 `<AdditionalFiles>`：安装任意顶层包（`WowUI` / `WowUI.Desktop` / `WowUI.Mobile` / `WowUI.Browser`）或组件库包均自动传递 `.wowui`、`[DesignToken]` 与 `CommunityToolkit.Mvvm` 编译能力；`DevTools` 包无需写 `Condition`，**Release 构建与发布自动剥离至 0 残留 DLL**。

```xml
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <OutputType>WinExe</OutputType>
    <TargetFramework>net11.0</TargetFramework>
  </PropertyGroup>

  <ItemGroup>
    <!-- 默认搭载轻量 WowUI.Rendering.Gpu（Win D3D11 / Mac Metal / Linux GLES3，0 外部 DLL） -->
    <PackageReference Include="WowUI.Desktop" Version="0.2.2" />
    <!-- Debug 自动启用热重载与 F12 v2 工作台；Release 发布自动 0 DLL 物理剥离 -->
    <PackageReference Include="WowUI.Desktop.DevTools" Version="0.2.2" />
    <!-- 按需选用组件库、路由与 R3 流式响应式（跨平台纯 UI 类库仅引 1 个 WowUI 包即可！） -->
    <PackageReference Include="WowUI.AntDesign" Version="0.2.2" />
    <PackageReference Include="WowUI.Router" Version="0.2.2" />
    <PackageReference Include="WowUI.Reactive.R3" Version="0.2.2" />
  </ItemGroup>
</Project>
```

简洁直观的 `Program.cs`（一行代码切换渲染后端或发布单文件 Native AOT）：

```csharp
using WowUI.AntDesign;
using WowUI.Desktop;
using WowUI.Reactive.R3;
using WowUI.Router;
using MyApp.Pages;

var builder = WowUIDesktopApplication.CreateBuilder(args);
builder.Window.Title = "My WowUI App";
builder.Window.Width = 1080;
builder.Window.Height = 720;

builder.UseAntDesign()
    .UseR3()
    .UseRouter(routes => routes.Map<TaskBoard>("/").MapFallback<TaskBoard>())
    .UseDeveloperTools(); // Debug 激活 F12 与热重载，Release/AOT 0 字节裁剪

// 可选：安装对应独立渲染包后，一行按需切换后端（未用后端 AOT 自动 0 字节裁剪）
// builder.UseImpeller();   // WowUI.Rendering.Impeller（Flutter Impeller Vulkan / Metal / GLES）
// builder.UseSkiaWasm();   // WowUI.Rendering.Web（WebAssembly Skwasm / SkiaSharp）

using var app = builder.Build();
return app.Run<AppShell>();
```

```powershell
# 一键发布零外部 DLL 的 Windows Native AOT 单文件原生程序
dotnet publish -c Release -r win-x64 -p:PublishAot=true
```

---

### 3. 安装 IDE 插件（Visual Studio 2022/2026 & VS Code `v0.4.2`）

前往 **[GitHub Releases](https://github.com/joesdu/wow-ui/releases)** 下载对应平台的 `.vsix` 安装包（已内嵌 `4.84 MB` Native AOT `wowui-lsp` 语言服务器与 Roslyn 实时设计器宿主）：

- **Visual Studio 2022 / 2026（`amd64`）**：下载 `WowUI.VisualStudio-0.4.2.vsix`，关闭 VS 后双击安装，打开 `.wowui` 即可享受智能补全、F2 重命名与编辑器内四向分屏实时交互设计器。
- **VS Code（Windows / Linux / macOS）**：下载对应系统的 `wowui-vscode-<os>-0.4.2.vsix` 后执行 `code --install-extension <文件名>.vsix`，点击 `.wowui` 右上角 **Open Live Preview** 图标即可开启实时设计器。

---

## 硬核实测数据与可插拔架构

### 1. Native AOT 体积、冷启动与 GPU 物理内存实测

以下数据来自仓库自动化门禁 `build/aot-budgets.json` 与实机测量（详见 [docs/BENCHMARKS_AND_AOT.md](docs/BENCHMARKS_AND_AOT.md)）：

| 目标产物 | 渲染引擎与规模 | 可部署总体积 | 中位冷启动 | 实测 GPU 专用工作集 | AOT 裁剪警告 |
| :--- | :--- | ---: | ---: | ---: | :--- |
| **`wowui-lsp`**（`win-x64` AOT） | Native AOT 语言服务器（单 `.exe`） | **4.84 MB** | **25.4 ms** | — | **0 `IL2xxx`/`IL3xxx`** |
| **`Demo.HotReload`**（`win-x64` AOT） | 默认 `WowUI.Rendering.Gpu`（0 外部 DLL） | **5.61 MB** | **108.0 ms** | **30.82 MB** | **0 `IL2xxx`/`IL3xxx`** |
| **`Demo.Gallery`**（`win-x64` AOT） | 默认 `WowUI.Rendering.Gpu`（172 组件全生态） | **13.05 MB** | **126.0 ms** | **52.54 MB** | **0 `IL2xxx`/`IL3xxx`** |
| **`Demo.ArcGallery`**（`win-x64`） | 默认 `WowUI.Rendering.Gpu`（276 组件 2K 全屏） | — | — | **63.27 MB** | **0 `IL2xxx`/`IL3xxx`** |
| **`Demo.Desktop`**（`win-x64` AOT） | 双渲染引擎（`Gpu` + `Impeller`）+ F12 工作台 | **18.26 MB** | **226.0 ms** | — | **0 `IL2xxx`/`IL3xxx`** |
| **`Demo.Mobile`**（`android-arm64` AOT） | Android NativeAOT 签名 APK（默认 `Gpu`） | **5.70 MB** | **191.0 ms** | — | **0 `IL2xxx`/`IL3xxx`** |

### 2. 核心引擎微基准（`win-x64` Release）

| 核心链路 | 基准场景 | 实测耗时 | 托管堆分配 / GC |
| :--- | :--- | ---: | :--- |
| **纯 C# Flexbox 布局** | 10,000 节点全量布局 / `RelayoutBoundary` 局部重排 | **1.61 ms / 10.1 μs** | **0 B** |
| **纯 C# CSS Grid 布局** | 1,000 单元格（`10×100` 混合轨道） | **140.3 μs** | **0 B** |
| **Design Token 全局换肤** | 10,000 节点 Light ↔ Dark 实时切换 | **1.15 ms** | **0 B** |
| **逆层叠剪枝命中测试** | 2,375 节点复杂桌面窗口单次 `HitTest` | **20.9 μs** | **0 B** |
| **流式 Markdown 渲染** | `LiveMarkdown` 3,852 字符 / 642 分片流式追加 | **6.13 ms**（提速 `116.8x`） | 较基线 `-99.2%` |
| **稳态帧零分配门禁** | 16 项 Release `ZeroAlloc` 自动化回归套件 | **16 / 16 全通过** | **0 B / 0 GC** |

### 3. 全六端统一可插拔 GPU 渲染架构

核心运行时与平台完全解耦：`.wowui` 在编译期降级为面向数据的紧凑 **`NodeArena`（SoA）** 与细粒度 Signal 槽，经按需 6 阶段管线输出 **19 类 `DisplayList IR`**，默认由 `1x` 解析 SDF 轻量引擎直驱六端原生 GPU（静止界面 **0% CPU**，Windows 帧间输入唤醒仅 **`0.064–0.094 ms`**）：

```mermaid
flowchart LR
    subgraph Build["编译期与 IDE (Zero Reflection)"]
        SFC[".wowui + .less + .svg"] --> GEN["WowUI.Compiler (Roslyn 源生成器)"]
        IDE["VS / VS Code 实时设计器 (~243ms 内存热编译)"] -.-> SFC
    end

    subgraph Core["WowUI 核心运行时 (.NET 11 Native AOT)"]
        GEN --> SIG["Signal DAG + R3 / MVVM"]
        GEN --> ARENA["NodeArena (SoA) + 三层 Design Token"]
        SIG -->|"O(1) 精准标脏"| ARENA
        ARENA --> LAYOUT["纯 C# Flexbox / Grid / Sticky 布局"]
    end

    subgraph GPU["19 类 DisplayList IR 与可插拔 GPU 后端"]
        LAYOUT --> IR["6 阶段按需管线 (RepaintBoundary 缓存)"]
        IR -->|"六端默认 (<100MB / 0 外部 DLL)"| DEF["WowUI.Rendering.Gpu (D3D11 / Metal / GLES3 / WebGL2)"]
        IR -.->|"按需一行切换"| OPT["UseImpeller() / UseSkiaWasm()"]
    end
```

| 目标平台 | 编译与运行模式 | 默认轻量 GPU 与系统原生排版（`WowUI.Rendering.Gpu`） | 可选渲染后端 | 一站式宿主包 |
| :--- | :--- | :--- | :--- | :--- |
| **Windows** | CoreCLR + **Native AOT** | **Direct3D 11**（内嵌预编译 DXBC）+ **DirectWrite**（COLR Emoji） | `WowUI.Rendering.Impeller`（Vulkan） | `WowUI.Desktop` |
| **macOS** | CoreCLR + **Native AOT** | **Metal** + **CoreText / CoreGraphics** | `WowUI.Rendering.Impeller`（Metal） | `WowUI.Desktop` |
| **Linux** | CoreCLR + **Native AOT** | **OpenGL ES 3.0** + `mmap` **TrueType / `.ttc` / COLR** | `WowUI.Rendering.Impeller`（Vulkan / GLES） | `WowUI.Desktop` |
| **Android** | CoreCLR / **Native AOT** | **OpenGL ES 3.0**（`EGLSurface`）+ `mmap` **`.ttc` / COLR** | `WowUI.Rendering.Impeller`（Vulkan / GLES） | `WowUI.Mobile` |
| **iOS** | CoreCLR + **强制 Native AOT** | **Metal** + **CoreText / CoreGraphics** + ProMotion | `WowUI.Rendering.Impeller`（Metal） | `WowUI.Mobile` |
| **WebAssembly** | Mono WASM / **WASM-AOT** | **WebGL 2.0**（解析 SDF）+ **`Canvas2D` 系统字体图集**（`0 KB` 字体下载） | `WowUI.Rendering.Web`（Skwasm / SkiaSharp） | `WowUI.Browser` |

---

## 组件与 NuGet 包生态（39 个锁步包）

| 分层 | 核心 NuGet 包 | 能力速览 |
| :--- | :--- | :--- |
| **单包跨平台核心** | **`WowUI`** | 类 `Avalonia` 顶层聚合包：引 1 个包即可在跨平台类库或插件（`ExcludeAssets="runtime"`）中编译 `.wowui` 与 MVVM |
| **六端应用宿主** | `WowUI.Desktop` · `WowUI.Mobile` · `WowUI.Browser` · `WowUI.Hosting` | 通用主机（DI/日志/配置）、多窗口、原生打印、`ISecureStorage` 加密凭据、文件框、剪贴板、拖拽、移动端 `@liveActivity` 与硬件传感器 |
| **可插拔渲染引擎** | `WowUI.Rendering.Gpu` · `.Impeller` · `.Web` · `.Abstractions` | 六端默认 `1x` 解析 SDF 硬件 GPU 引擎，支持 `.UseImpeller()` 与 `.UseSkiaWasm()` 按需切换 |
| **响应式与路由** | `WowUI.Reactive` · `.R3` · `.Rx` · `WowUI.Mvvm` · `WowUI.Router` | Glitch-Free Signal 内核、`UseR3()` 帧同步流、零反射 MVVM、联动 Android/iOS 返回手势的声明式路由 |
| **Ant Design 生态** | `WowUI.AntDesign` · `.Mobile` · `.Charts` · `.X` · `.Web3` | 70 桌面组件、69 移动组件、42 矢量图表、16 AI Agent 组件、12 多链 Web3 组件，全库支持无障碍 `SemanticsTree` |
| **Arc Design 生态** | `WowUI.ArcDesign` | 276 个现代桌面/移动组件、OKLCH 8 强调色、Schema 表单设计器、一维/DataMatrix 条码、Dock / Workflow / AI |
| **报表、文档与图标** | `WowUI.Reporting` · `WowUI.LiveMarkdown` · `WowUI.Controls` · `WowUI.Lucide.Icons` | 分带报表引擎与可视化 `ReportDesigner`（PDF/XLSX/HTML/CSV/PNG 导出）、10 万项虚拟列表、流式 GPU Markdown/Mermaid、**2,199 个 Lucide 图标** |
| **开发工具与模板** | `WowUI.Desktop.DevTools` · `WowUI.Mobile.DevTools` · `WowUI.Templates` | Debug 热重载与 F12 v2 工作台（含移动端 `adb forward` 远程调试，Release 自动 0 DLL 剥离）、5 套 `dotnet new` 模板 |

---

## 从源码构建与文档导航

```powershell
# 启用提交校验钩子并执行标准一键验收（完整 0 警告重建 + 全量单元测试 + 无头演示）
git config core.hooksPath .githooks
.\build\verify.ps1

# 追加实机 GPU 冒烟截屏、Native AOT 编译验证与全量 39 个 NuGet 包打包烟雾测试
.\build\verify.ps1 -Gpu -Aot -Screenshot artifacts\verify\gpu.bmp
.\build\pack.ps1
```

| 深入阅读 | 内容摘要 |
| :--- | :--- |
| [在线 WebAssembly Playground](https://joesdu.github.io/wow-ui/playground/) · [说明](docs/playground/README.md) | 浏览器零安装直接交互体验 WowUI WebAssembly 画布 |
| [10 章中文实战教程](docs/tutorial/README.md) | 从零搭建桌面应用、响应式架构、布局精通到 Native AOT 发布 |
| [快速上手参考](docs/GETTING_STARTED.md) | 宿主配置、R3 接入、移动端/WASM 条件构建、热重载与裁剪发布细节 |
| [`.wowui` 语法参考](docs/WOWUI_SYNTAX.md) | `@component`、经典三段式、LESS/Token、SVG 导入与编译期诊断码 |
| [组件与图标目录](docs/COMPONENTS.md) · [Lucide 图标](docs/LUCIDE_ICONS.md) | 8 大组件库清单、57 组 ComponentToken 与 2,199 个矢量图标用法 |
| [架构与渲染蓝图](docs/ARCHITECTURE.md) · [跨平台矩阵](docs/CROSS_PLATFORM.md) | `NodeArena`、纯 C# 布局、19 类 `DisplayList IR` 与六端原生实现细则 |
| [性能与 AOT 基线](docs/BENCHMARKS_AND_AOT.md) · [版本与包拓扑](docs/VERSIONING.md) | BenchmarkDotNet 报告、零分配门禁、39 包分层图与发布规范 |
| [路线图](docs/ROADMAP.md) · [更新日志](CHANGELOG.md) · [贡献规范](AGENTS.md) | 里程碑验收记录、版本演进历史与工程约束 |

## 许可证

本项目基于 [MIT License](LICENSE) 开源。
