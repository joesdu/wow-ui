# WowUI

[简体中文](README.md) | **English**

[![.NET 11](https://img.shields.io/badge/.NET-11%20%7C%20C%23%2015-512BD4?logo=dotnet)](https://dotnet.microsoft.com/)
[![Version](https://img.shields.io/badge/version-0.2.2-1677FF)](CHANGELOG.md)
[![License: MIT](https://img.shields.io/badge/license-MIT-22C55E)](LICENSE)
[![Platforms](https://img.shields.io/badge/platforms-Win%20%7C%20macOS%20%7C%20Linux%20%7C%20Android%20%7C%20iOS%20%7C%20WASM-0EA5E9)](docs/CROSS_PLATFORM.md)
[![Online Playground](https://img.shields.io/badge/Playground-WASM%20Live-F59E0B)](https://joesdu.github.io/wow-ui/playground/)

**Write UI with React/Vue ergonomics. Ship a `5.6 MB` zero-reflection Native AOT GPU binary.**

WowUI is a hardware-accelerated declarative UI framework for **.NET 11 / C# 15** across **Windows, macOS, Linux, Android, iOS, and WebAssembly**—with zero WebView overhead, zero Virtual DOM diffing, **`30–64 MB`** typical desktop GPU working set, **500+ native GPU components**, and an **in-memory Roslyn Live Designer**.

**[Try Live in Browser (WASM Playground)](https://joesdu.github.io/wow-ui/playground/)** · **[30-Second Quick Start](#30-second-quick-start)** · **[Live GPU Showcase](#live-gpu-showcase)** · **[Step-by-Step Tutorial (ZH)](docs/tutorial/README.md)** · **[IDE Extensions & Releases](https://github.com/joesdu/wow-ui/releases)**

![WowUI Multi-Platform Native GPU Showcase (Ant Design Desktop Gallery · Arc Design 276 Dark Workbench · Android Edge-to-Edge Mobile UI)](docs/assets/readme/hero-showcase.png)

---

## Why Try WowUI?

| What Matters | How WowUI Delivers |
| :--- | :--- |
| **No WebView · Featherweight GPU** | Drives native OS graphics APIs directly by default (**D3D11 / Metal / GLES 3.0 / WebGL 2.0**) with **0 external native DLLs**; **`30–64 MB`** desktop GPU working set (`< 100 MB` at 2K fullscreen), **`5.61 MB`** single-file Windows Native AOT `.exe`, **`5.70 MB`** Android NativeAOT APK |
| **React Ergonomics + C# 15 AOT** | `.wowui` Single-File Components compile at build time via Roslyn into a static Retained Tree + fine-grained Signal slots + binary stylesheets—**0 runtime template parsing, 0 VDOM diffing, 0 reflection, 0 steady-state GC** |
| **500+ GPU Components & Enterprise Kit** | Ships **Ant Design** (70 desktop + 69 mobile + 42 charts + 16 AI X + 12 Web3), **Arc Design** (276 modern components), **LiveMarkdown** (streaming Markdown / LaTeX / GPU Mermaid), **`WowUI.Reporting` visual report engine**, and **2,199 Lucide vector icons** |
| **~243 ms In-IDE Live Designer** | **Visual Studio 2022/2026 & VS Code (`v0.4.2`)** embed a stateful in-process Roslyn hot compiler: **no file save or `dotnet build` required**—edits hot-compile in memory into an interactive `LIVE` canvas with a real-time `Props` Signal drawer |
| **Built-In F12 DevTools & Hot Reload** | One-line `.UseDeveloperTools()` unlocks sub-100ms lossless style hot-swapping and a Chrome-grade F12 workbench (4-layer vector box model, property scrubbing, jump-to-source); **physically stripped to 0 dev DLLs in Release builds** |
| **Single-Package Setup & Pluggable GPU** | Referencing **1 NuGet package** automatically flows `.wowui` and MVVM source generators; switch backends in one line with `.UseImpeller()` (Flutter Impeller) or `.UseSkiaWasm()`—unused engines trim to **0 bytes** under Native AOT |

---

## 30-Second Quick Start

No extra native runtime installation needed (just the `.NET 11 SDK`). Spin up a 120fps native GPU desktop app in **3 commands**—or click **[Online WebAssembly Playground](https://joesdu.github.io/wow-ui/playground/)** to try it instantly in your browser:

```powershell
# 1. Install official project templates (or pin a version: dotnet new install WowUI.Templates::0.2.2)
dotnet new install WowUI.Templates

# 2. Scaffold an Ant Design + Router + F12 DevTools desktop app (--fps accepts vsync | 60 | 120 | 144 | uncapped)
dotnet new wowui-antd -n MyWowApp --fps 120

# 3. Launch your native GPU window!
cd MyWowApp
dotnet run
```

**5 Official `dotnet new` Project Templates**:

| Short Name | Target Scenario | Pre-Configured Stack |
| :--- | :--- | :--- |
| `wowui-desktop` | Minimal native GPU desktop app | `WowUI.Desktop` (D3D11/Metal/GLES3) + `DevTools` + DI + `--fps` pacing |
| `wowui-antd` | Enterprise Ant Design desktop app | `WowUI.Desktop` + `WowUI.AntDesign` + `WowUI.Router` + `DevTools` |
| `wowui-arc` | Modern Arc Design desktop app | `WowUI.Desktop` + `WowUI.ArcDesign` (8 OKLCH accents & Compact mode) + `DevTools` |
| `wowui-mobile` | Native Android / iOS mobile app | `WowUI.Mobile` (zero-boilerplate Activity/Delegate bases) + `WowUI.AntDesign.Mobile` + Remote F12 |
| `wowui-wasm` | Browser WebGL 2.0 WebAssembly app | `WowUI.Browser` (system-font dynamic atlas, `0 KB` font download, no C++ relink) + `WowUI.AntDesign` |

---

## Live GPU Showcase

> Every screenshot below is **100% genuine GPU output captured directly from `samples/`** in this repository—clone and run the exact same apps locally in one command.

### 1. Dual Flagship Design Systems: Ant Design Ecosystem & Arc Design 276 Suite

| ![Ant Design Full Ecosystem Gallery](docs/assets/readme/antd-gallery-light.png) | ![Arc Design 276 Dark Violet Workbench](docs/assets/readme/arc-gallery-dark.png) |
| :---: | :---: |
| **`WowUI.AntDesign` Ecosystem Gallery** — 70 desktop components, 10,000-row virtual table, and 1ms 3-tier Design Token theming | **`WowUI.ArcDesign` Modern Suite** — 276 C+D components, 8 OKLCH accent palettes, corner presets, and interactive GPU charts |

### 2. AI-Native Interfaces & Streaming Docs: Agent Workflows, 27-Lang Highlighting & GPU Mermaid

| ![Arc Design AI Agent Suite](docs/assets/readme/arc-ai-suite.png) | ![Ant Design X and Native GPU Vector Mermaid](docs/assets/readme/antd-x-mermaid.png) |
| :---: | :---: |
| **`ArcDesign AI Suite` (22 Components)** — Context-window budget bar, `Ctrl+K` command palette, Agent execution plan & timeline | **`WowUI.AntDesign.X` & `LiveMarkdown`** — Streaming chat, multi-language syntax highlighting, RAG citations & native GPU Mermaid diagrams |

### 3. R3 Frame-Driven Reactivity & Data Visualization: 0% Idle CPU Telemetry & 42 GPU Charts

| ![R3 Frame-Synchronized Reactive Lab](docs/assets/readme/r3-reactive-lab.png) | ![Ant Design Charts 42 Native GPU Plots](docs/assets/readme/antd-charts.png) |
| :---: | :---: |
| **`WowUI.Reactive.R3` Workbench** — `builder.UseR3()` frame-synchronized streams, 0% idle CPU sleep, live smoothed area chart & dual gauges | **`WowUI.AntDesign.Charts` (42 Charts)** — Histograms, box plots, KDE violin plots, heatmaps & interactive hover tooltips |

### 4. 120fps+ Hardware Compositor Lab & In-App Chrome-Grade F12 DevTools

| ![Native GPU Performance & Compositor Lab](docs/assets/readme/gpu-perf-lab.png) | ![In-App F12 DevTools v2 Workbench](docs/assets/readme/devtools-f12.png) |
| :---: | :---: |
| **Native GPU Performance Lab** — `0.98 ms` pipeline frame time, matrix transforms, 2D ripple grid & 16-band spectrum in `3.43 MB` managed heap | **F12 DevTools v2 Workbench** — 4-layer vector box-model overlay, live `Signal<T>` / CSS scrubbing, `.wowui:line` jump-to-source & AI diagnostic export |

### 5. In-Process Roslyn Live Designer (Visual Studio 2022/2026 & VS Code `v0.4.2`)

![Visual Studio 2026 In-Process Roslyn Live Designer and Interactive Props Drawer](docs/assets/readme/vs-live-designer.png)

- **Type and interact immediately—no `Ctrl+S` or `dotnet build` wait**: Embedded stateful Roslyn incremental hot compilation turns unsaved `<template>`, `<script>`, and `@param` edits into a clickable `LIVE` GPU instance in **`~243 ms`** (zero `bin/*.dll` file locks; even standalone `.wowui` files without a `.csproj` compile in memory).
- **Interactive `Props` Signal Drawer & Click-to-Source Box Model**: Scrub `@param` properties and `Signal<T>` state live (`0.57 ms` response) in the side drawer, or toggle **Inspect** to hover 4-layer vector bounds and jump straight to the matching `.wowui` line.

### 6. Native Mobile GPU UI & Device Captures: Immersive Studio, `@liveActivity` Island & GPU Charts

| ![NovaStudio Mobile Native GPU Interface](docs/assets/readme/mobile-nova-studio.png) | ![.wowui Dynamic Island and 120Hz Hardware Lab](docs/assets/readme/mobile-dynamic-island.png) | ![Mobile Native GPU Vector Charts](docs/assets/readme/mobile-gpu-charts.png) |
| :---: | :---: | :---: |
| **Immersive Native GPU Mobile UI** — Gradient hero header, vector progress arcs & floating capsule dock | **`@liveActivity` Island & Hardware Lab** — Cross-platform live capsules, 0-GC camera viewfinder & 120Hz IMU sensors | **`WowUI.AntDesign.Mobile` & `Charts`** — 69 mobile controls, physics touch scrolling & native GPU vector charts |

> [!TIP]
> **Clone & launch every showcase pictured above in one command**:
> ```powershell
> dotnet run --project samples/WowUI.Demo.Gallery       # Ant Design full ecosystem (Core + Charts + Web3 + AI X)
> dotnet run --project samples/WowUI.Demo.ArcGallery    # Arc Design 276-component gallery (OKLCH themes + live charts)
> dotnet run --project samples/WowUI.Demo.R3Arc         # R3 reactive streams + multi-window isolation + live telemetry
> dotnet run --project samples/WowUI.Demo.Desktop       # 120fps+ GPU performance lab + press F12 for DevTools v2
> dotnet watch --project samples/WowUI.Demo.HotReload   # Sub-100ms dual-path style & C# Hot Reload demo
> ```

---

## Code in 10 Seconds: `.wowui` Components & Single-Package Setup

### 1. Declarative `.wowui` Component (Zero-Reflection C# 15 + Scoped Token-LESS)

`.wowui` seamlessly supports **`@component` functional declarations**, **classic `<script>/<template>/<style>` sections**, and **pure-C# `DeclarativeUi` (`Ui.*`)** interop, with zero-XML compile-time `@import` for `.svg` vector icons and `.less` stylesheets:

```wowui
@namespace MyApp.Pages;
@using WowUI.AntDesign;
@using WowUI.Reactive;
@import SaveIcon = "./assets/save-icon.svg";

@component TaskBoard(string Title = "Today's Tasks") {
    private readonly Signal<string> _draft = new("");
    private readonly Signal<List<string>> _items = new(["1x SDF Native GPU Engine", "In-Memory Roslyn Live Designer"]);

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
                    <text>Add</text>
                </AntButton>
            </div>

            <!-- Zero-reflection two-way binding (supports Signal<T> & CommunityToolkit.Mvvm property paths) -->
            <input class="draft" bind:value={_draft} placeholder="Add a new task..." />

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

> Full syntax specification (named `<slot>`, `@media` range queries, `var(--*)`, CSS Grid, compositor animation fast-paths, and `WOW001`–`WOW033` diagnostics): [docs/WOWUI_SYNTAX.md](docs/WOWUI_SYNTAX.md).

---

### 2. Avalonia-Style Single-Package Project & Pluggable Entry Point

No manual analyzer wiring or `<AdditionalFiles>` needed: installing any umbrella/host package (`WowUI`, `WowUI.Desktop`, `WowUI.Mobile`, `WowUI.Browser`) or UI library automatically flows `.wowui`, `[DesignToken]`, and `CommunityToolkit.Mvvm` source generators. `DevTools` packages require no MSBuild `Condition`—**they physically strip 100% of dev/compiler DLLs in Release builds & publishes**.

```xml
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <OutputType>WinExe</OutputType>
    <TargetFramework>net11.0</TargetFramework>
  </PropertyGroup>

  <ItemGroup>
    <!-- Default lightweight WowUI.Rendering.Gpu (Win D3D11 / Mac Metal / Linux GLES3, 0 external DLLs) -->
    <PackageReference Include="WowUI.Desktop" Version="0.2.2" />
    <!-- Debug F12 v2 workbench & Hot Reload; automatically stripped to 0 DLLs in Release -->
    <PackageReference Include="WowUI.Desktop.DevTools" Version="0.2.2" />
    <!-- Pick UI libraries, router & R3 streams as needed (pure cross-platform UI class libs only need 1 package: WowUI) -->
    <PackageReference Include="WowUI.AntDesign" Version="0.2.2" />
    <PackageReference Include="WowUI.Router" Version="0.2.2" />
    <PackageReference Include="WowUI.Reactive.R3" Version="0.2.2" />
  </ItemGroup>
</Project>
```

Minimal `Program.cs` (switch GPU backends in one line or publish a single-file Native AOT executable):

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
    .UseDeveloperTools(); // Active in Debug; 0-byte trimmed in Release / Native AOT

// Optional: install an extra render backend package and switch in one line (unused backends trim to 0 bytes in AOT)
// builder.UseImpeller();   // WowUI.Rendering.Impeller (Flutter Impeller Vulkan / Metal / GLES)
// builder.UseSkiaWasm();   // WowUI.Rendering.Web (WebAssembly Skwasm / SkiaSharp)

using var app = builder.Build();
return app.Run<AppShell>();
```

```powershell
# Publish a zero-external-DLL single-file Native AOT executable on Windows
dotnet publish -c Release -r win-x64 -p:PublishAot=true
```

---

### 3. Install IDE Extensions (Visual Studio 2022/2026 & VS Code `v0.4.2`)

Download prebuilt `.vsix` installers from **[GitHub Releases](https://github.com/joesdu/wow-ui/releases)** (each bundles the `4.84 MB` Native AOT `wowui-lsp` language server and Roslyn Live Designer host):

- **Visual Studio 2022 / 2026 (`amd64`)**: Download `WowUI.VisualStudio-0.4.2.vsix`, close Visual Studio, and double-click to install. Open any `.wowui` file for C# IntelliSense, F2 rename, and the 4-way split Live Designer.
- **VS Code (Windows / Linux / macOS)**: Download `wowui-vscode-<os>-0.4.2.vsix`, run `code --install-extension <file>.vsix`, and click **Open Live Preview** in the top-right editor title bar.

---

## Measured Benchmarks & Pluggable Architecture

### 1. Native AOT Size, Cold Start & GPU Working-Set Baselines

Measured via automated repository gates in `build/aot-budgets.json` and real hardware runs (details in [docs/BENCHMARKS_AND_AOT.md](docs/BENCHMARKS_AND_AOT.md)):

| Target Artifact | Render Engine & Scope | Deployable Size | Median Cold Start | GPU Private Working Set | AOT Trim Warnings |
| :--- | :--- | ---: | ---: | ---: | :--- |
| **`wowui-lsp`** (`win-x64` AOT) | Native AOT language server (single `.exe`) | **4.84 MB** | **25.4 ms** | — | **0 `IL2xxx`/`IL3xxx`** |
| **`Demo.HotReload`** (`win-x64` AOT) | Default `WowUI.Rendering.Gpu` (0 external DLLs) | **5.61 MB** | **108.0 ms** | **30.82 MB** | **0 `IL2xxx`/`IL3xxx`** |
| **`Demo.Gallery`** (`win-x64` AOT) | Default `WowUI.Rendering.Gpu` (172-component suite) | **13.05 MB** | **126.0 ms** | **52.54 MB** | **0 `IL2xxx`/`IL3xxx`** |
| **`Demo.ArcGallery`** (`win-x64`) | Default `WowUI.Rendering.Gpu` (276 components @ 2K) | — | — | **63.27 MB** | **0 `IL2xxx`/`IL3xxx`** |
| **`Demo.Desktop`** (`win-x64` AOT) | Dual renderer (`Gpu` + `Impeller`) + F12 workbench | **18.26 MB** | **226.0 ms** | — | **0 `IL2xxx`/`IL3xxx`** |
| **`Demo.Mobile`** (`android-arm64` AOT) | Signed Android NativeAOT APK (default `Gpu`) | **5.70 MB** | **191.0 ms** | — | **0 `IL2xxx`/`IL3xxx`** |

### 2. Core Engine Micro-Benchmarks (`win-x64` Release)

| Subsystem | Benchmark Scenario | Measured Time | Managed Alloc / GC |
| :--- | :--- | ---: | :--- |
| **Pure C# Flexbox Layout** | 10,000-node full layout / `RelayoutBoundary` local relayout | **1.61 ms / 10.1 μs** | **0 B** |
| **Pure C# CSS Grid Layout** | 1,000 cells (`10×100` mixed tracks) | **140.3 μs** | **0 B** |
| **Design Token Theme Switch** | 10,000-node Light ↔ Dark live switch | **1.15 ms** | **0 B** |
| **Reverse-Z Pruned HitTest** | Single hit-test across a 2,375-node desktop window | **20.9 μs** | **0 B** |
| **Streaming Markdown** | `LiveMarkdown` 3,852 chars across 642 streaming chunks | **6.13 ms** (`116.8x` faster) | `-99.2%` vs baseline |
| **Steady-State Frame Gate** | 16 Release `ZeroAlloc` automated regression suites | **16 / 16 Passed** | **0 B / 0 GC** |

### 3. Unified 6-Platform Pluggable GPU Architecture

The core runtime is 100% platform-independent: `.wowui` compiles down to a data-oriented **`NodeArena` (SoA)** and fine-grained Signal slots, feeding an on-demand 6-stage frame pipeline that emits a **19-command `DisplayList IR`**—rendered by default via WowUI's `1x` analytic SDF GPU engine (**0% idle CPU**, **`0.064–0.094 ms`** Windows input wake latency):

```mermaid
flowchart LR
    subgraph Build["Build-Time & IDE (Zero Reflection)"]
        SFC[".wowui + .less + .svg"] --> GEN["WowUI.Compiler (Roslyn Source Generator)"]
        IDE["VS / VS Code Live Designer (~243ms In-Memory Compile)"] -.-> SFC
    end

    subgraph Core["WowUI Core Runtime (.NET 11 Native AOT)"]
        GEN --> SIG["Signal DAG + R3 / MVVM"]
        GEN --> ARENA["NodeArena (SoA) + 3-Tier Design Tokens"]
        SIG -->|"O(1) Slot Dirtying"| ARENA
        ARENA --> LAYOUT["Pure C# Flexbox / Grid / Sticky Layout"]
    end

    subgraph GPU["19-Command DisplayList IR & Pluggable Backends"]
        LAYOUT --> IR["6-Stage On-Demand Pipeline (RepaintBoundary Cache)"]
        IR -->|"6-Platform Default (<100MB / 0 External DLLs)"| DEF["WowUI.Rendering.Gpu (D3D11 / Metal / GLES3 / WebGL2)"]
        IR -.->|"1-Line Opt-In"| OPT["UseImpeller() / UseSkiaWasm()"]
    end
```

| Platform | Runtime & Compilation | Default GPU & Native Typography (`WowUI.Rendering.Gpu`) | Optional Render Backend | Host Package |
| :--- | :--- | :--- | :--- | :--- |
| **Windows** | CoreCLR + **Native AOT** | **Direct3D 11** (embedded DXBC) + **DirectWrite** (COLR Emoji) | `WowUI.Rendering.Impeller` (Vulkan) | `WowUI.Desktop` |
| **macOS** | CoreCLR + **Native AOT** | **Metal** + **CoreText / CoreGraphics** | `WowUI.Rendering.Impeller` (Metal) | `WowUI.Desktop` |
| **Linux** | CoreCLR + **Native AOT** | **OpenGL ES 3.0** + `mmap` **TrueType / `.ttc` / COLR** | `WowUI.Rendering.Impeller` (Vulkan / GLES) | `WowUI.Desktop` |
| **Android** | CoreCLR / **Native AOT** | **OpenGL ES 3.0** (`EGLSurface`) + `mmap` **`.ttc` / COLR** | `WowUI.Rendering.Impeller` (Vulkan / GLES) | `WowUI.Mobile` |
| **iOS** | CoreCLR + **Mandatory Native AOT** | **Metal** + **CoreText / CoreGraphics** + ProMotion | `WowUI.Rendering.Impeller` (Metal) | `WowUI.Mobile` |
| **WebAssembly** | Mono WASM / **WASM-AOT** | **WebGL 2.0** (analytic SDF) + **`Canvas2D` System Font Atlas** (`0 KB` font download) | `WowUI.Rendering.Web` (Skwasm / SkiaSharp) | `WowUI.Browser` |

---

## Component & NuGet Ecosystem (39 Lockstep Packages)

| Tier | Core NuGet Packages | Key Capabilities |
| :--- | :--- | :--- |
| **Umbrella Core** | **`WowUI`** | Avalonia-style single-package entry: compile `.wowui` and MVVM in any cross-platform class library or plugin (`ExcludeAssets="runtime"`) |
| **All-in-One Hosts** | `WowUI.Desktop` · `WowUI.Mobile` · `WowUI.Browser` · `WowUI.Hosting` | Generic Host (DI/Logging/Config), multi-window, printing, `ISecureStorage` encrypted credentials, file dialogs, clipboard, Drag & Drop, mobile `@liveActivity` & hardware sensors |
| **Pluggable Rendering** | `WowUI.Rendering.Gpu` · `.Impeller` · `.Web` · `.Abstractions` | Default 6-platform `1x` analytic SDF hardware GPU engine, plus `.UseImpeller()` and `.UseSkiaWasm()` |
| **Reactivity & Router** | `WowUI.Reactive` · `.R3` · `.Rx` · `WowUI.Mvvm` · `WowUI.Router` | Glitch-Free Signal DAG, `UseR3()` frame-driven streams, zero-reflection MVVM, declarative router wired to Android/iOS back gestures |
| **Ant Design Suite** | `WowUI.AntDesign` · `.Mobile` · `.Charts` · `.X` · `.Web3` | 70 desktop components, 69 mobile components, 42 vector charts, 16 AI Agent components, 12 multi-chain Web3 components, full `SemanticsTree` a11y |
| **Arc Design Suite** | `WowUI.ArcDesign` | 276 modern desktop/mobile components, 8 OKLCH accents, schema form designer, 1D/DataMatrix barcodes, Dock / Workflow / AI |
| **Reporting, Docs & Icons** | `WowUI.Reporting` · `WowUI.LiveMarkdown` · `WowUI.Controls` · `WowUI.Lucide.Icons` | Banded report engine & visual `ReportDesigner` (PDF/XLSX/HTML/CSV/PNG export), 100k virtual list, streaming GPU Markdown/Mermaid, **2,199 Lucide icons** |
| **DevTools & Templates** | `WowUI.Desktop.DevTools` · `WowUI.Mobile.DevTools` · `WowUI.Templates` | Debug Hot Reload & F12 v2 workbench (including mobile `adb forward` remote inspector; 0-DLL stripped in Release), 5 `dotnet new` templates |

---

## Build from Source & Documentation

```powershell
# Enable repository commit hook and run standard verification (0-warning full rebuild + all unit tests + headless smoke)
git config core.hooksPath .githooks
.\build\verify.ps1

# Add live GPU screenshot smoke test, Native AOT publish verification, and all 39 NuGet package smoke checks
.\build\verify.ps1 -Gpu -Aot -Screenshot artifacts\verify\gpu.bmp
.\build\pack.ps1
```

| Documentation | Topics Covered |
| :--- | :--- |
| [Online WebAssembly Playground](https://joesdu.github.io/wow-ui/playground/) · [Guide](docs/playground/README.md) | Zero-install interactive WowUI WebAssembly workspace in your browser |
| [10-Chapter Tutorial (ZH)](docs/tutorial/README.md) | Step-by-step desktop app tutorial from first component to Native AOT publishing |
| [Getting Started Guide](docs/GETTING_STARTED.md) | Host options, R3 integration, mobile/WASM conditional builds, Hot Reload & trimming |
| [`.wowui` Syntax Reference](docs/WOWUI_SYNTAX.md) | `@component`, classic SFC sections, LESS/Tokens, SVG imports & compiler diagnostics |
| [Component Catalog](docs/COMPONENTS.md) · [Lucide Icons](docs/LUCIDE_ICONS.md) | All 8 component suites, 57 ComponentTokens & 2,199 vector icons |
| [Architecture Blueprint](docs/ARCHITECTURE.md) · [Cross-Platform Guide](docs/CROSS_PLATFORM.md) | `NodeArena`, pure C# layout, 19-command `DisplayList IR` & 6-platform native backends |
| [Benchmarks & AOT Budgets](docs/BENCHMARKS_AND_AOT.md) · [Versioning & Packages](docs/VERSIONING.md) | BenchmarkDotNet reports, ZeroAlloc gates, 39-package topology & release policy |
| [Roadmap](docs/ROADMAP.md) · [Changelog](CHANGELOG.md) · [Contributor Rules](AGENTS.md) | Milestone verification evidence, version history & engineering constraints |

## License

Licensed under the [MIT License](LICENSE).
