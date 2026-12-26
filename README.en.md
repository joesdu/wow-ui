# WowUI

[简体中文](README.md) | **English**

[![.NET 11](https://img.shields.io/badge/.NET-11%20%7C%20C%23%2015-512BD4?logo=dotnet)](https://dotnet.microsoft.com/)
[![Version](https://img.shields.io/badge/version-0.1.16-1677FF)](CHANGELOG.md)
[![License: MIT](https://img.shields.io/badge/license-MIT-22C55E)](LICENSE)
[![Platforms](https://img.shields.io/badge/platforms-Win%20%7C%20macOS%20%7C%20Linux%20%7C%20Android%20%7C%20iOS%20%7C%20WASM-0EA5E9)](docs/CROSS_PLATFORM.md)
[![Online Playground](https://img.shields.io/badge/Playground-Skwasm%20Live-F59E0B)](https://joesdu.github.io/wow-ui/playground/)

> A high-performance, **Native AOT & WASM-AOT first** declarative native GPU UI framework for **.NET 11 / C# 15**, targeting **Windows, macOS, Linux, Android, iOS, and WebAssembly**.  
> [Online Skwasm Playground](https://joesdu.github.io/wow-ui/playground/) · [Step-by-Step Tutorial (ZH)](docs/tutorial/README.md) · [GitHub Releases](https://github.com/joesdu/wow-ui/releases) · [Changelog](CHANGELOG.md)

---

## Table of Contents

- [Highlights](#highlights)
- [Quick Start](#quick-start)
  - [1. Prerequisites](#1-prerequisites)
  - [2. Install IDE Extensions (Visual Studio & VS Code)](#2-install-ide-extensions-visual-studio--vs-code)
  - [3. Install Project Templates & Create an App](#3-install-project-templates--create-an-app)
  - [4. Referencing NuGet Packages (Recommended, Avalonia-Style) or Using `WowUI.Sdk`](#4-referencing-nuget-packages-recommended-avalonia-style-or-using-wowuisdk)
  - [5. DevTools, Hot Reload & Publishing Notes](#5-devtools-hot-reload--publishing-notes)
- [`.wowui` Syntax Highlights](#wowui-syntax-highlights)
- [Rendering Principles & Architecture](#rendering-principles--architecture)
  - [Layered Architecture](#layered-architecture)
  - [Six-Stage On-Demand GPU Render Pipeline](#six-stage-on-demand-gpu-render-pipeline)
  - [Six-Platform Graphics & Host Matrix](#six-platform-graphics--host-matrix)
  - [Design Token Engine & Dual-Layer Styling](#design-token-engine--dual-layer-styling)
  - [Data-Oriented `NodeArena` & Pure C# Layout Engine](#data-oriented-nodearena--pure-c-layout-engine)
  - [Single-Kernel Multi-Frontend Reactivity](#single-kernel-multi-frontend-reactivity)
- [Measured Benchmarks & AOT Baselines](#measured-benchmarks--aot-baselines)
- [Component Ecosystem & Repository Layout](#component-ecosystem--repository-layout)
- [Building & Verifying from Source](#building--verifying-from-source)
- [Documentation](#documentation)

---

## Highlights

- **Compiled `.wowui` Single-File Components (Zero Runtime Parsing, Zero VDOM Diff)**: `WowUI.Compiler` (Roslyn Incremental Source Generator) compiles `.wowui` files at build time into a static Retained UI Tree with fine-grained reactive `EffectSlot` bindings—combining React/Vue ergonomics with zero-reflection Native AOT performance.
- **Native Jank-Free GPU Rendering (NImpeller + Skwasm over a Unified IR)**: All five native platforms render directly via **Avalonia.NImpeller (Flutter Impeller with AOT-precompiled shaders to eliminate Shader Jank)**; WebAssembly consumes the exact same `DisplayList IR` via **Skwasm / SkiaSharp** onto an HTML `<canvas>` (zero HTML DOM bridge; desktop Native AOT builds strictly exclude `SkiaSharp`).
- **Ant Design-Grade Design Token CSS-in-C#**: Implements `SeedToken -> Algorithm (Default/Dark/Compact) -> MapToken -> AliasToken -> ComponentToken` derivation, a `ThemeHash` stylesheet cache pool, and source-generated zero-reflection `*TokenPatch` (`Optional<T>`). By skipping Web CSS-in-JS string concatenation and CSSOM reparsing, a 10,000-node Light/Dark switch completes in ~1.15 ms with 0 B allocated.
- **Pure C# Data-Oriented Layout & `NodeArena` (SoA)**: Built-in W3C Flexbox L1, CSS Grid L1, Positioned L3, `RelayoutBoundary`, 9-slot measure cache, and `direction: rtl` mirroring—shared across all six platforms without FFI text-measurement round-trip overhead.
- **Unified Reactive Programming**: Powered by a Glitch-Free Push-Pull Signal DAG that seamlessly integrates **zero-reflection compiled MVVM (`CommunityToolkit.Mvvm`)**, **R3 (`WowUI.Reactive.R3`, primary for AOT/WASM)**, and **Rx.NET (`WowUI.Reactive.Rx`)**.
- **Rich Ecosystem (38 Lockstep NuGet Packages, Avalonia-Style Single-Package Compilation)**: Installing the top-level `WowUI` package, any platform host (`WowUI.Desktop` / `WowUI.Mobile` / `WowUI.Browser`), or any UI library (`WowUI.ArcDesign` / `WowUI.AntDesign`) automatically flows compile-time `.wowui`, `[DesignToken]`, and `CommunityToolkit.Mvvm` source generators with zero compiler/analyzer DLLs in output directories, while `WowUI.Desktop.DevTools` / `WowUI.Mobile.DevTools` automatically strip 100% of dev/compiler DLLs in Release builds & publishes. Ships 8 native GPU component & icon libraries (`WowUI.Controls`, `WowUI.AntDesign` 70 components / 102 files, `WowUI.ArcDesign` 276 components, `WowUI.AntDesign.Mobile` 69 components, `WowUI.AntDesign.Charts` 42 charts, `WowUI.AntDesign.X` 16 AI components, `WowUI.AntDesign.Web3` 12 multi-chain components, `WowUI.Lucide.Icons` 2,199 vector icons + 325 aliases), a streaming GPU Markdown/LaTeX/Mermaid engine (`WowUI.LiveMarkdown`), a zero-reflection declarative router (`WowUI.Router`), and 5 official `dotnet new` templates (`WowUI.Templates`).
- **First-Class IDE Tooling & Browser-Grade F12 DevTools**: A shared Native AOT LSP server (`wowui-lsp`), dual-mode interactive Live Preview (`WowUI.PreviewHost`), and single-source TextMate grammar power both **Visual Studio 2022/2026** and **VS Code**. One-line `builder.UseDeveloperTools()` activates Debug dual-path Hot Reload and an in-app/remote F12 DevTools inspector that trims down to 0 bytes in Release / Native AOT.

---

## Quick Start

### 1. Prerequisites

| Requirement | Minimum Version | Purpose |
| :--- | :--- | :--- |
| **.NET 11 SDK** | `11.0.100+` (`LangVersion=preview`) | Build, run, test, and pack |
| **Native GPU Runtime** | Vulkan on Windows/Linux; Metal on macOS | NImpeller GPU rendering (`--headless` works without a GPU) |
| **Visual Studio C++ Build Tools** | Optional (required for Windows Native AOT) | Native AOT linking (`<PublishAot>true</PublishAot>`) |
| **Mobile / WASM Workloads** | Optional (`android`, `ios`, `wasm-tools`) | Only needed when targeting Android, iOS, or WebAssembly |

---

### 2. Install IDE Extensions (Visual Studio & VS Code)

Every release automatically builds and publishes both the **Visual Studio VSIX** and platform-specific **VS Code VSIXs** (each bundling the Native AOT `wowui-lsp` language server and `wowui-preview-host` live preview engine) directly to [GitHub Releases](https://github.com/joesdu/wow-ui/releases).

#### Visual Studio 2022 / 2026 (`amd64`)

1. Download `WowUI.VisualStudio-<version>.vsix` from [GitHub Releases](https://github.com/joesdu/wow-ui/releases).
2. Close Visual Studio and **double-click the `.vsix` file** to install or upgrade in place.
3. Open any `.wowui` file for TextMate syntax highlighting, LSP v2 IntelliSense (auto-`@using`, C# completion, on-type formatting on `;`/`}`/`Enter`, F2 rename), and a resizable 4-dock **Live Preview** split pane.

#### VS Code (`^1.95.0`)

1. Download the `.vsix` matching your OS from [GitHub Releases](https://github.com/joesdu/wow-ui/releases):
   - Windows x64: `wowui-vscode-win32-x64-<version>.vsix`
   - Linux x64: `wowui-vscode-linux-x64-<version>.vsix`
   - macOS Apple Silicon: `wowui-vscode-darwin-arm64-<version>.vsix`
2. Install via CLI or through the Extensions view (`...` -> **Install from VSIX...**):

```bash
code --install-extension wowui-vscode-win32-x64-0.3.2.vsix
```

3. Open any `.wowui` file and click **Open Live Preview to the Side** or **Open Live Preview Below** in the editor title bar for live runtime preview, sub-50ms style hot-patching, theme/viewport switching, and click-to-source box-model inspection.

> [!TIP]
> To build the IDE extensions locally from source:
> - Visual Studio: `.\tooling\vs-wowui\build-vsix.ps1` (outputs `artifacts\vsix\WowUI.VisualStudio.vsix`)
> - VS Code: run `bun run package` inside `tooling/vscode-wowui` (see [tooling/vscode-wowui/README.md](tooling/vscode-wowui/README.md) and [tooling/vs-wowui/README.md](tooling/vs-wowui/README.md))

---

### 3. Install Project Templates & Create an App

Install the official `WowUI.Templates` package (5 `dotnet new` templates):

```bash
# Install the latest official templates (or pin a version: dotnet new install WowUI.Templates::0.1.16)
dotnet new install WowUI.Templates

# List installed WowUI templates
dotnet new list wowui
```

| Template Short Name | Target Scenario | Included Stack |
| :--- | :--- | :--- |
| `wowui-desktop` | Minimal native GPU desktop app | `WowUI.Desktop` + `WowUI.Desktop.DevTools`, DI, frame-rate cap presets (`--fps`) |
| `wowui-antd` | Multi-page Ant Design desktop app | `WowUI.Desktop` + `WowUI.Desktop.DevTools` + `WowUI.AntDesign` + `WowUI.Router` |
| `wowui-arc` | Arc Design desktop app | `WowUI.Desktop` + `WowUI.Desktop.DevTools` + `WowUI.ArcDesign` (OKLCH accents & Compact theme) |
| `wowui-mobile` | Cross-platform mobile app (Android / iOS) | `WowUI.Mobile` + `WowUI.AntDesign.Mobile` (transitive `.wowui` compiler) |
| `wowui-wasm` | Browser Skwasm app (WebAssembly) | `WowUI.Browser` + `WowUI.AntDesign` (transitive `.wowui` compiler) |

Scaffold and run a multi-page Ant Design desktop application:

```bash
# --fps accepts vsync (default) | 60 | 120 | 144 | uncapped
dotnet new wowui-antd -n MyWowApp --fps 120
cd MyWowApp
dotnet run
```

---

### 4. Referencing NuGet Packages (Recommended, Avalonia-Style) or Using `WowUI.Sdk`

WowUI follows an **Avalonia-style single-package & transitive source-generator architecture**:
- **Zero manual `WowUI.Compiler`, `WowUI.Mvvm`, or `<AdditionalFiles>` boilerplate**: Referencing the top-level **`WowUI`** package, any platform host (`WowUI.Desktop` / `WowUI.Mobile` / `WowUI.Browser`), or any UI component library (`WowUI.ArcDesign` / `WowUI.AntDesign`) automatically flows the `.wowui`, `[DesignToken]`, and `CommunityToolkit.Mvvm` source generators at compile time without ever copying compiler/analyzer DLLs to `bin/`.
- **One-click NuGet upgrades**: Every dependency is a standard `<PackageReference>`, upgradable directly in Visual Studio / Rider NuGet Package Manager, `dotnet add package`, Dependabot, or `Directory.Packages.props`.
- **Automatic Release stripping for DevTools**: Even when `WowUI.Desktop.DevTools` is installed unconditionally via NuGet GUI (no `Condition` attribute needed), it enables F12 DevTools & Hot Reload in Debug and **automatically strips 100% of dev/compiler DLLs from `bin/Release/`, `publish/`, and `*.deps.json` in Release builds & publishes**.

```xml
<!-- Scenario 1: Desktop application host (standard Microsoft.NET.Sdk) -->
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <!-- Switch to WinExe for production desktop apps to hide the console window -->
    <OutputType>Exe</OutputType>
    <TargetFramework>net11.0</TargetFramework>
  </PropertyGroup>

  <ItemGroup>
    <PackageReference Include="WowUI.Desktop" Version="0.1.16" />
    <!-- Optional Debug F12 & Hot Reload: no Condition needed; auto-stripped to 0 DLLs in Release -->
    <PackageReference Include="WowUI.Desktop.DevTools" Version="0.1.16" />
    <!-- Optional UI libraries & routing -->
    <PackageReference Include="WowUI.AntDesign" Version="0.1.16" />
    <PackageReference Include="WowUI.Router" Version="0.1.16" />
  </ItemGroup>
</Project>
```

```xml
<!-- Scenario 2: Cross-platform UI / Views / ViewModels class library (1 package, just like Avalonia!) -->
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <TargetFramework>net11.0</TargetFramework>
  </PropertyGroup>
  <ItemGroup>
    <!-- Only 1 package needed (or reference WowUI.ArcDesign / WowUI.AntDesign directly) -->
    <PackageReference Include="WowUI" Version="0.1.16" />
  </ItemGroup>
</Project>
```

```xml
<!-- Scenario 3: Dynamically loaded plugin library (compiles .wowui with 0 WowUI runtime DLLs in bin/) -->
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

> **Optional MSBuild SDK (`WowUI.Sdk`)**: Multi-project CPM (`Directory.Packages.props`) repositories that want automatic lockstep `<PackageVersion>` defaults for core/dev packages can also use `<Sdk Name="WowUI.Sdk" Version="0.1.16" />` (additive), `<Project Sdk="WowUI.Sdk/0.1.16">` (root), or `"msbuild-sdks": { "WowUI.Sdk": "0.1.16" }` in `global.json`.

Minimal `Program.cs`:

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
    .UseDeveloperTools(); // Enables Debug Hot Reload & F12 DevTools; trimmed to 0 bytes in Release/AOT

using var app = builder.Build();
return app.Run<AppShell>();
```

> [!NOTE]
> - **Size-sensitive Native AOT apps**: Use `WowUIDesktopApplication.CreateSlimBuilder(args)` instead of `CreateBuilder(args)` for DI + CLI config + host lifetime without default JSON/console-logging overhead.
> - **Composable libraries**: Add `WowUI.ArcDesign`, `WowUI.AntDesign.Charts`, `WowUI.AntDesign.X`, `WowUI.AntDesign.Web3`, `WowUI.Lucide.Icons`, `WowUI.LiveMarkdown`, `WowUI.Reactive.R3` (recommended reactive streams), or `WowUI.Reactive.Rx` as needed.

---

### 5. DevTools, Hot Reload & Publishing Notes

- **Debug Dual-Path Hot Reload & F12 DevTools**:
  - Run with `dotnet watch run`: editing `<style>` blocks takes the **sub-100ms style fast path** (0 node rebuilds, preserving focus and Signal state); structural or C# edits trigger `.NET MetadataUpdateHandler` in-place remounting while preserving `HotReloadStateBag`.
  - With `builder.UseDeveloperTools()`, press **F12** to toggle the in-app GPU DevTools workspace (65+ editable CSS/layout properties, live Copy-on-Write stylesheet rules, interactive box-model overlay, 64-step Undo/Redo, 6-stage frame flame graph, and remote browser inspector).
- **Native AOT Publishing**:
  - For standalone NuGet consumer projects outside this repository, set `<PublishAot>true</PublishAot>` in your `.csproj` or publish explicitly with:
    ```bash
    dotnet publish -c Release -r win-x64 -p:PublishAot=true
    ```
  - Never pass global `-p:PublishTrimmed=true` across a solution containing `netstandard2.0` source generators (triggers `NETSDK1124`); for in-repo samples, use `-p:WowUIVerifyTrimmed=true`.
- **Optional Mobile & WebAssembly Targets**:
  ```bash
  dotnet workload install android ios wasm-tools

  dotnet build -p:EnableMobileTargets=true
  dotnet publish -c Release -p:EnableWasmTarget=true
  ```

---

## `.wowui` Syntax Highlights

`.wowui` blends **React TSX composability**, **single-file cohesion**, and **C# 15 zero-reflection type safety**, while supporting three fully interoperable authoring styles:
1. **Modern C+D `@component` syntax (Recommended)**: Explicit exported component name & reactive parameters, project-relative `@import` for `.wowui`, `.css`, `.less`, and `.svg`, scoped styles by default, and optional paired `.wowui.cs` code-behind `partial class` files (auto-nested in IDE explorers).
2. **Classic 3-section syntax (100% backwards compatible)**: Top-level directives (`@namespace` / `@using` / `@param`) + `<script>` / `<template>` / `<style>`.
3. **Pure C# Declarative UI (`DeclarativeUi` / `Ui.*`)**: Seamlessly mixes with `.wowui` components in both directions.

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
                    <text>Add Task</text>
                </AntButton>
            </PageHeader>

            <!-- Zero-reflection two-way binding (Signal<T> & INPC / CommunityToolkit.Mvvm property paths) -->
            <input class="draft-input" bind:value={_draft} placeholder="Enter task title..." />

            <!-- Conditional branches & keyed LIS minimal-move lists -->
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

### Compile-Time Incremental Code Generation

```mermaid
flowchart LR
    subgraph Inputs["Project Source Inputs (AdditionalFiles & C#)"]
        W[".wowui Single-File Component"]
        CB[".wowui.cs Code-Behind (partial class)"]
        CSS["External .css / .less Stylesheets"]
        SVG["Local .svg Vector Assets"]
    end

    subgraph Compiler["WowUI.Compiler (Roslyn Incremental Source Generator)"]
        PARSE["Lexer / Parser & Strict Path Checks (WOW001-WOW031)"]
        SPLIT["Dependency-Sliced Incremental Cache (ExportHeader / ScopedInput)"]
        EMIT_UI["Retained Tree Builder + Fine-Grained EffectSlot / INPC Observer"]
        EMIT_CSS["Token-CSS / LESS -> Typed StyleSheetBuilder Factory"]
        EMIT_SVG["SvgAssetParser -> Zero-XML Static VectorPath SharedSpec"]
    end

    subgraph Output["Generated C# (100% Native AOT, Zero Reflection)"]
        GCS["*.wowui.g.cs & Generated.Svg (No Runtime Template Parsing / No VDOM Diff)"]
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

**Key Syntax Capabilities**:
- **Zero-XML Compile-Time SVG Imports**: `@import Icon = "./logo.svg";` pre-bakes SVG geometry into static GPU `VectorPath` specs with zero runtime `System.Xml` dependency, exposing `Size`, `Color` (inheriting `currentColor`), `Rotate`, and `OnClick`.
- **Multi-Source Cascading Styles**: External `@import "*.css"` / `"*.less"` files compile independently in declaration order, followed by the local `<style>` block; all sources share the component's strongly-typed Design Token context.
- **Compositor & Inline Fast Paths**: `style:translateX`, `style:translateY`, and `style:opacity` mark `CompositorOnly` (skipping both layout and DisplayList recording); `state:*` and `class:*` update bitmasks in $O(1)$.
- **Slots & Cross-Assembly PE Metadata**: Supports default `<slot />` and named `<slot name="extra" />`, emitting `[WowDeclaredSlots]` PE metadata so external NuGet consumers get full LSP completion and `WOW030` validation.

See [docs/WOWUI_SYNTAX.md](docs/WOWUI_SYNTAX.md) for the full specification and `WOW001`–`WOW031` diagnostic reference.

---

## Rendering Principles & Architecture

### Layered Architecture

WowUI isolates its platform-agnostic core runtime from platform backends via a unified **18-command `DisplayList IR`**, enabling **NImpeller** across all five native OSes and **Skwasm** in WebAssembly:

```mermaid
flowchart TD
    subgraph DX["Authoring & Build-Time Toolchain"]
        SFC[".wowui SFC + .less / .svg"]
        CS["Pure C# 15 Components / CSS-in-C# / ViewModels"]
        GEN["WowUI.Compiler (Roslyn Incremental Source Generator)"]
        IDE["LSP v2 (wowui-lsp) + Live Preview + VS / VS Code Extensions"]
    end

    subgraph CORE["WowUI Core Runtime (.NET 11 Native AOT / Zero Reflection)"]
        REACTIVE["Unified Reactive Core (Glitch-Free Signals + R3 / Rx.NET + MVVM)"]
        THEME["Design Token Engine (Seed -> Map -> Alias -> Component + ThemeHash Pool)"]
        ARENA["Data-Oriented NodeArena (SoA) + Retained Tree + Keyed LIS Reconciler"]
        STYLE["Dual-Layer Style Engine (Shared StyleSheetHandle + Node InlineStyleSlot)"]
        LAYOUT["Pure C# Native Layout Engine (Flexbox L1 + CSS Grid L1 + Positioned + RTL)"]
        INPUT["Input & Accessibility (HitTest / Bubbling / Focus / IME / DragDrop / SemanticsTree)"]
    end

    subgraph RENDER["Unified Render Abstraction & 6-Target Backends (DisplayList IR)"]
        PIPE["6-Stage Frame Pipeline (DisplayList IR + RepaintBoundary + Dual-Thread Raster)"]
        IMP["WowUI.Rendering.Impeller (Avalonia.NImpeller / AOT Shaders)"]
        WEB["WowUI.Rendering.Web (Skwasm / SkiaSharp WASM, Excluded from Desktop AOT)"]
        PAL["Pure Native PAL (Win32 / Cocoa / Wayland+X11 / Android / iOS / Browser)"]
        GPU["Native GPU (Vulkan / Metal / GLES) & Browser Canvas (Skwasm)"]
    end

    SFC --> GEN
    CS --> GEN
    IDE -.->|"Static Analysis / Live Preview"| SFC
    GEN --> REACTIVE
    GEN --> THEME
    GEN --> ARENA

    REACTIVE -->|"O(1) Fine-Grained Slot Writes"| ARENA
    REACTIVE -->|"Theme Updates"| THEME
    INPUT -->|"Events / Pseudo-States"| REACTIVE
    INPUT -->|"Hover / Focus Dirty Flags"| STYLE
    THEME --> STYLE
    ARENA --> STYLE
    STYLE --> LAYOUT
    LAYOUT --> PIPE
    PIPE -->|"Win / Mac / Linux / Android / iOS"| IMP
    PIPE -->|"WebAssembly"| WEB
    IMP --> GPU
    WEB --> GPU
    PAL -->|"Surface / Vsync / Lifecycle"| PIPE
    PAL -->|"Pointer / Touch / IME / File Dialogs"| INPUT
```

---

### Six-Stage On-Demand GPU Render Pipeline

Designed around a 120fps (8.33 ms) frame budget with **0% idle CPU usage** when no dirty flags are set:

```mermaid
sequenceDiagram
    participant OS as OS Window / Vsync
    participant UI as UI Thread (Managed Native AOT)
    participant RAS as Raster / NImpeller Thread
    participant GPU as Vulkan / Metal / GLES / Skwasm

    OS->>UI: 1. Vsync Tick & Native Input Batch (Mouse / Touch / Key / IME)
    UI->>UI: 2. HitTest & Event Routing (Updates :hover / :active / :focus)
    UI->>UI: 3. Reactive Flush (Topological Signal DAG / R3 / Animations)
    UI->>UI: 4. Incremental Style & Layout (Dirty Subtrees only, stops at RelayoutBoundary)
    Note over UI: If nothing is dirty, sleep immediately (Idle CPU = 0%)
    UI->>RAS: 5. Paint: Re-record Immutable DisplayList IR only for Dirty RepaintBoundaries
    RAS->>GPU: 6. Submit Root DisplayList to Surface (Precompiled AOT Shaders)
    GPU->>OS: Swapchain Present (Zero Shader Jank)
```

**Core Rendering Optimizations**:
- **Zero Shader Jank**: Native platforms leverage Flutter Impeller (`Avalonia.NImpeller`) with build-time AOT-compiled UI shaders, eliminating first-frame shader compilation stutter.
- **Immutable `RepaintBoundary` Caching**: Scroll containers, overlays, and high-frequency animated subtrees cache recorded `DisplayList` objects; scrolling updates only the outer transform matrix without re-recording child items.
- **`DualThreadPipelined` Execution**: Once recorded, an immutable `DisplayList` is handed off to a dedicated Raster thread for GPU submission while the UI thread prepares the next frame.
- **Paragraph & Texture LRU Caching**: `ImpellerParagraph` caches text layout/metrics (zero re-shaping on static text), managed `Sdcb.SimdCodecs` decodes images into a GPU `ImpellerTexture` LRU pool, and CJK/color emoji fonts load lazily on demand.

---

### Six-Platform Graphics & Host Matrix

| Platform | .NET 11 Runtime / Compilation | Graphics Backend | Window & Surface Layer | All-in-One Host Package |
| :--- | :--- | :--- | :--- | :--- |
| **Windows** | CoreCLR + **Native AOT** | **NImpeller (Vulkan)** | Pure native Win32 `HWND` + `VkSurfaceKHR` | `WowUI.Desktop` |
| **macOS** | CoreCLR + **Native AOT** | **NImpeller (Metal)** | Pure native `[LibraryImport]` Cocoa `NSView` + `CAMetalLayer` (no SDL3) | `WowUI.Desktop` |
| **Linux** | CoreCLR + **Native AOT** | **NImpeller (Vulkan / GLES)** | Pure native `[LibraryImport]` Wayland / X11 + `VkSurfaceKHR` (no SDL3) | `WowUI.Desktop` |
| **Android** | CoreCLR + Native AOT / R2R | **NImpeller (Vulkan / GLES)** | `SurfaceView` + `ANativeWindow` (lossless Surface reattach) | `WowUI.Mobile` |
| **iOS** | CoreCLR + **Strict Native AOT** | **NImpeller (Metal)** | Pure native `UIView` + `CAMetalLayer` + static `impeller.framework` | `WowUI.Mobile` |
| **WebAssembly** | Mono WASM (Interp / **WASM-AOT**) | **Skwasm / SkiaSharp** | HTML `<canvas>` + `wwwroot/wowui-skwasm.js` (zero HTML DOM bridge) | `WowUI.Browser` |

---

### Design Token Engine & Dual-Layer Styling

Because WowUI owns its rendering engine, CSS-in-C# evaluates directly into compact binary `ResolvedStyleSheet` tables instead of serializing CSS strings into DOM `<style>` tags:

```mermaid
flowchart LR
    SEED["1. SeedToken (Primary Color / FontSize / Radius / Motion)"] --> ALG["Composable Algorithms (Default / Dark / Compact)"]
    ALG --> MAP["2. MapToken (HSV 10-Step Palettes / Heights / Shadows)"]
    MAP --> ALIAS["3. AliasToken (Semantic Roles: ColorBgContainer / ColorText)"]
    ALIAS --> COMP["4. ComponentToken ([DesignToken] -> Zero-Reflection *TokenPatch)"]
    COMP -->|"Shared 4-Byte Handle by ThemeHash + CompId"| L1["Layer 1: Theme-Cached StyleSheetHandle (Re-evaluates Only Mounted Types)"]

    SIG["Fine-Grained Signal (style:translateX / width / opacity)"] --> L2["Layer 2: Node InlineStyleSlot (O(1) Direct Write, Zero Cache Invalidation)"]

    L1 --> DIRTY{"Dirty Impact Classification"}
    L2 --> DIRTY
    DIRTY -->|"transform / opacity"| D1["CompositorOnly (Skip Layout & Paint)"]
    DIRTY -->|"color / background / shadow"| D2["PaintOnly (Zero Relayout, Repaint Boundary Only)"]
    DIRTY -->|"width / padding / font-size"| D3["LayoutAffecting (Stops at RelayoutBoundary)"]
```

---

### Data-Oriented `NodeArena` & Pure C# Layout Engine

- **Structure-of-Arrays (`NodeArena`)**: Replaces heavy `DependencyObject` graphs with contiguous struct arrays addressed by 4-byte generational `NodeId` handles (topology, box models, dirty flags, visual styles, transforms), maximizing CPU cache locality and minimizing GC pressure.
- **Why Pure C# Layout Instead of FFI Yoga/Taffy?**  
  Measuring text during Flexbox/Grid layout requires calling back into the text shaper. Binding a C++/Rust layout library over FFI forces a high-frequency `C# -> Native Layout -> C# Callback -> Native Impeller` round-trip per text node and requires maintaining 9+ native ABI toolchains. `WowUI.Layout` runs directly in C# 15 over `NodeArena` with zero FFI boundary crossings across all 6 platforms (including WASM), incorporating a **9-slot layout cache** to eliminate $O(2^n)$ nested Flex blowup.

---

### Single-Kernel Multi-Frontend Reactivity

- **Glitch-Free Push-Pull Signal DAG**: Writes propagate lightweight `MaybeDirty` flags without redundant diamond recalculations; `FlushReactive` evaluates dirty nodes once per frame in topological order.
- **Zero-Reflection MVVM**: Native compatibility with `CommunityToolkit.Mvvm` (`[ObservableProperty]`, `[RelayCommand]`, `IAsyncRelayCommand`), compile-time multi-segment `INotifyPropertyChanged` observers, and incremental `ObservableCollection<T>` list reconciliation.
- **Dual Reactive Stream Support**: `WowUI.Reactive.R3` is the primary recommendation (zero-allocation, `ThreadPool`-free for Native AOT & single-threaded WASM), while `WowUI.Reactive.Rx` provides full compatibility for existing `System.Reactive` / ReactiveUI codebases.

---

## Measured Benchmarks & AOT Baselines

All figures below are measured on `.NET 11.0.1` (`win-x64`, RyuJIT AVX2 / Native AOT); full methodology and reproduction commands live in [docs/BENCHMARKS_AND_AOT.md](docs/BENCHMARKS_AND_AOT.md):

| Benchmark / Gate | Scenario | Measured Result | Managed Allocation / Warnings |
| :--- | :--- | ---: | :--- |
| **Flexbox Layout** | 10,000-node full layout | **1,614 μs** | **0 B** |
| **Incremental Relayout** | 10,000 nodes with `RelayoutBoundary` | **10.11 μs** | **0 B** |
| **CSS Grid Layout** | 1,000 cells (`10×100` mixed tracks) | **140.30 μs** | **0 B** |
| **Style Resolution** | 10,000 nodes full / 1 dirty node incremental | **1,336 μs / 2.94 μs** | **0 B** |
| **Global Theme Switch** | 10,000-node warm Light ↔ Dark (`PaintOnly`) | **1.153 ms** | **0 B** |
| **Virtual List Scroll** | 100,000 variable-height items (Fenwick tree, 120 px step) | **6.59 μs** | 1.81 KB |
| **Steady-State Frame Gate** | 12 Release `ZeroAlloc` automated regression suites | All passing | **0 B / 0 GC** |
| **Native AOT (`win-x64`)** | `wowui-lsp` / `Demo.HotReload` / `Demo.Desktop` / `Demo.Gallery` | **5.29 / 11.43 / 16.45 / 17.76 MB** (incl. `impeller.dll`) | **0 `IL2xxx`/`IL3xxx` warnings** |

---

## Component Ecosystem & Repository Layout

### Component & Package Ecosystem (38 Lockstep NuGet Packages)

| Layer | Packages | Highlights |
| :--- | :--- | :--- |
| **Core Umbrella Package** | **`WowUI`** | Avalonia-style single-package framework entry: aggregates `Core`/`Reactive`/`Mvvm`/`Style`/`Layout`/`Controls`/`Hosting` + transitive source generators (zero platform backend pollution, zero extra DLLs) |
| **All-in-One Hosts** | `WowUI.Desktop` · `WowUI.Mobile` · `WowUI.Browser` · `WowUI.Hosting` | Generic Host (DI/Config/Logging), multi-window, native file dialogs, OS Drag & Drop, i18n, `TargetFps` limiter, `.UseDeveloperTools()`, transitive `WowUI.Compiler` |
| **Declarative Router** | `WowUI.Router` | Zero-reflection static routes, path & query params, nested `<RouterOutlet />`, sync/async guards |
| **Primitives & Markdown** | `WowUI.Controls` · `WowUI.LiveMarkdown` | Inertial scrolling, 100k-item virtual list, 12-placement Portal overlays, IME text editing, streaming GPU Markdown / 17-language syntax highlighting / pure C# LaTeX / GPU Mermaid |
| **Ant Design Suite** | `WowUI.AntDesign` · `.Mobile` · `.Charts` · `.X` · `.Web3` | 70 desktop components (102 files), 69 mobile components, 42 vector charts, 16 AI chat/Agent components, 12 multi-chain Web3 components, full `SemanticsTree` accessibility |
| **Arc Design Suite** | `WowUI.ArcDesign` | 276 modern C+D components, 8 OKLCH accents, Dock / Workflow / EditorsPro / AI / Blocks / Mobile |
| **Vector Icons** | `WowUI.Lucide.Icons` | All **2,199 GPU vector icons + 325 aliases** from Lucide `v1.94.0` with 3-tier Native AOT tree-shaking |
| **Compiler, SDK & Tooling** | `WowUI.Desktop.DevTools` · `WowUI.Mobile.DevTools` · `WowUI.Compiler` · `WowUI.Sdk` · `WowUI.Templates` | Debug Hot Reload & F12 host wiring (auto-stripped to 0 DLLs in Release), Roslyn incremental source generator, optional MSBuild SDK, 5 official `dotnet new` templates |

See [docs/VERSIONING.md](docs/VERSIONING.md) for the complete 38-package dependency graph.

### Repository Layout

- `src/WowUI.Core`: Compact `NodeArena` (SoA), `NodeId`, component base, routed events, Drag & Drop, `SemanticsTree`, and i18n contracts.
- `src/WowUI.Reactive*` / `WowUI.Mvvm`: Glitch-free Signal kernel, zero-reflection MVVM bindings, R3 primary & Rx.NET compatibility adapters.
- `src/WowUI.Style` / `WowUI.Layout`: 3-tier Design Tokens, `FastColor`, CSS-in-C#, animations, and pure C# Flexbox / Grid / Positioned / RTL layout engine.
- `src/WowUI.Rendering.*`: `DisplayList IR`, 6-stage frame pipeline, `Sdcb.SimdCodecs` image decoding, NImpeller native backend, and WebAssembly Skwasm backend.
- `src/WowUI.Platform.*` / `WowUI.Hosting` / `WowUI.Desktop` / `WowUI.Mobile` / `WowUI.Browser`: Pure-native platform hosts and Generic Host integration.
- `src/WowUI.Controls` / `WowUI.LiveMarkdown` / `WowUI.Router` / `WowUI.AntDesign*` / `WowUI.ArcDesign` / `WowUI.Lucide.Icons`: Core primitives, router, and component/icon libraries.
- `src/WowUI.Compiler.Core` / `WowUI.Compiler`: `.wowui` / LESS / SVG parsers and Roslyn Incremental Source Generator.
- `src/WowUI.LanguageServer` / `WowUI.HotReload` / `WowUI.DevTools*`: Native AOT LSP v2 server, Hot Reload, and F12 DevTools.
- `src/WowUI.Templates` / `templates/`: 5 official `dotnet new` project templates.
- `tooling/`: `WowUI.PreviewHost`, single-source `grammars/` TextMate definitions, `vscode-wowui`, and `vs-wowui` IDE extensions.
- `samples/` / `tests/` / `benchmarks/` / `build/`: Sample apps, test suites, BenchmarkDotNet micro-benchmarks, and verification/packaging scripts.

---

## Building & Verifying from Source

After cloning, enable the repository commit hook and run the standard verification pipeline:

```powershell
# 0. Enable repository commit hook
git config core.hooksPath .githooks

# 1. Standard verification: clean rebuild (-warnaserror) + all unit tests + headless demo
.\build\verify.ps1

# 2. Include Vulkan GPU smoke screenshot & Native AOT publish verification
.\build\verify.ps1 -Gpu -Aot -Screenshot artifacts\verify\gpu.bmp

# 3. Run built-in showcase apps
dotnet run --project samples/WowUI.Demo.Desktop       # Core desktop lab + F12 DevTools
dotnet run --project samples/WowUI.Demo.Gallery       # Full Ant Design ecosystem gallery
dotnet run --project samples/WowUI.Demo.ArcGallery    # 276-component Arc Design gallery
dotnet watch --project samples/WowUI.Demo.HotReload   # Debug dual-path Hot Reload demo

# 4. Pack all 38 NuGet packages and run isolated single-package, desktop, 5-template & SDK smoke tests
.\build\pack.ps1
```

---

## Documentation

| Document | Description |
| :--- | :--- |
| [Online Skwasm Playground](https://joesdu.github.io/wow-ui/playground/) | Try native Skia WASM rendering live in your browser |
| [docs/tutorial/README.md](docs/tutorial/README.md) | 10-chapter hands-on tutorial (Chinese): setup to Native AOT publishing |
| [docs/GETTING_STARTED.md](docs/GETTING_STARTED.md) | Quick-reference guide for hosts, custom loops, Hot Reload, F12, and AOT |
| [docs/WOWUI_SYNTAX.md](docs/WOWUI_SYNTAX.md) | Complete `.wowui` language spec & `WOW001`–`WOW031` diagnostic catalog |
| [docs/ARCHITECTURE.md](docs/ARCHITECTURE.md) | Authoritative architectural design blueprint |
| [docs/COMPONENTS.md](docs/COMPONENTS.md) · [docs/LUCIDE_ICONS.md](docs/LUCIDE_ICONS.md) | Ant Design component & token catalog, Lucide 2,199-icon guide |
| [docs/CROSS_PLATFORM.md](docs/CROSS_PLATFORM.md) | Six-platform build rules, workloads, and verification boundaries |
| [docs/BENCHMARKS_AND_AOT.md](docs/BENCHMARKS_AND_AOT.md) | BenchmarkDotNet baselines, ZeroAlloc gates, and AOT budgets |
| [docs/VERSIONING.md](docs/VERSIONING.md) | 38-package dependency graph, single-package compilation & zero-leak rules, SemVer 2.0 guarantees, and release checklist |
| [docs/ROADMAP.md](docs/ROADMAP.md) · [CHANGELOG.md](CHANGELOG.md) | Execution roadmap, milestone evidence, and release history |
| [AGENTS.md](AGENTS.md) | Contributor & AI agent engineering constraints |

## License

Licensed under the [MIT License](LICENSE).
