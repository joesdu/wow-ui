# WowUI 快速上手指南（Getting Started）

本文介绍如何安装 WowUI NuGet 包（或基于本仓库开发）、编写第一个 `.wowui` 单文件组件应用、启用 Debug 双路径热重载、进行 Native AOT 发布以及使用 F12 DevTools 调试器。

- 完整 `.wowui` 语法与 LESS/Token/MVVM 参考：[WOWUI_SYNTAX.md](WOWUI_SYNTAX.md)
- 基础控件原语与 Ant Design v5 22 组组件与 Token 目录：[COMPONENTS.md](COMPONENTS.md)
- 六端跨平台架构与条件构建指南（Win / Mac / Linux / Android / iOS / WASM）：[CROSS_PLATFORM.md](CROSS_PLATFORM.md)
- SemVer 2.0 版本策略、包分层与 AOT 兼容性保证：[VERSIONING.md](VERSIONING.md)
- 框架架构设计：[ARCHITECTURE.md](ARCHITECTURE.md)

---

## 1. 环境准备

| 依赖 | 要求 | 用途 |
| :--- | :--- | :--- |
| **.NET 11 SDK** | `11.0.100+`（当前基线 `11.0.101`，`LangVersion=preview`） | 构建、测试与运行 |
| **Vulkan 运行时** | Windows 桌面 `vulkan-1.dll` | NImpeller 原生 GPU 渲染 |
| **Visual Studio Build Tools (C++ 桌面)** | 可选（Native AOT 链接所需） | Windows `PublishAot=true` 发布 |
| **移动端 / WASM 工作负载** | 可选（`android`、`ios`、`wasm-tools`） | 仅启用条件目标时需要 |

> 仅安装 `.NET 11` 桌面 SDK 即可完成解决方案全部默认工程的构建、无头运行、单元测试与 NuGet 打包；无 GPU 环境下可直接运行无头模式（`--headless`）。六端（macOS / Linux / Android / iOS / WebAssembly）条件构建与工作负载详见 [CROSS_PLATFORM.md](CROSS_PLATFORM.md)。

---

## 2. 安装 NuGet 包与官方模板

WowUI 按清晰的分层锁步发布 **38 个 NuGet 包**（版本 **`0.1.17`**，含顶层跨平台核心包 `WowUI`、34 个 `.snupkg` 符号包、纯分析器包 `WowUI.Compiler`、可选 `WowUI.Sdk` 与 5 套官方脚手架模板包 `WowUI.Templates`，详见 [VERSIONING.md](VERSIONING.md)）。

### 2.1 一键脚手架创建项目（推荐）

安装官方 `dotnet new` 模板包 `WowUI.Templates`（内置 `wowui-desktop`、`wowui-antd`、`wowui-arc`、`wowui-mobile`、`wowui-wasm` 五套模板，生成的项目均为标准 `<PackageReference>`，可直接在 IDE NuGet 管理器一键升级）：

```powershell
# 安装 0.1.17 官方模板包（支持 NuGet 源、BaGetter 源或本地 artifacts/nupkgs/WowUI.Templates.0.1.17.nupkg）
dotnet new install WowUI.Templates::0.1.17

# 创建最小桌面应用（支持 --fps vsync|60|120|144|uncapped）
dotnet new wowui-desktop -n MyWowApp

# 或创建带 Ant Design + WowUI.Router 的多页桌面应用 / Arc Design / Mobile / WASM 项目
dotnet new wowui-antd -n MyAntdApp --fps 120
dotnet new wowui-arc -n MyArcApp
dotnet new wowui-mobile -n MyMobileApp
dotnet new wowui-wasm -n MyWasmApp
```

### 2.2 标准 NuGet 包引用（类 Avalonia 单包开箱编译）

- **跨平台共享 UI / Views / ViewModels 类库**：只需安装 **1 个包** **`WowUI`**（或直接安装 1 个设计系统包 `WowUI.ArcDesign` / `WowUI.AntDesign`），即可自动传递 `.wowui`、`[DesignToken]` 与 `CommunityToolkit.Mvvm` 源生成器，无需单独安装 `WowUI.Compiler` 或 `WowUI.Mvvm`。
- **桌面应用宿主**：引用一站式宿主包 `WowUI.Desktop`（类似 `Avalonia.Desktop`，`D-11`），可选安装 `WowUI.Desktop.DevTools`（无需写 `Condition`，Debug 自动启用 F12 与热重载，**Release 构建与发布自动剥离至 0 个开发期/编译期 DLL**），再按需添加 UI 库与路由包：

```xml
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <!-- 正式应用可改为 WinExe 以隐藏 Windows 控制台窗口 -->
    <OutputType>Exe</OutputType>
    <TargetFramework>net11.0</TargetFramework>
    <Nullable>enable</Nullable>
    <ImplicitUsings>enable</ImplicitUsings>
  </PropertyGroup>

  <ItemGroup>
    <!-- 通用主机（DI / 配置 / 日志）+ 原生窗口 + Impeller 渲染 + 输入/拖放路由 + 渲染循环 + .wowui 源生成器 -->
    <PackageReference Include="WowUI.Desktop" Version="0.1.17" />
    <!-- 可选开发期工具：无需写 Condition，Release 构建/发布自动从 bin/、publish/ 与 deps.json 完全剥离 -->
    <PackageReference Include="WowUI.Desktop.DevTools" Version="0.1.17" />
    <!-- 可选 UI 库：通过 builder.UseAntDesign() 接入；Arc Design 为 WowUI.ArcDesign + UseArcDesign() -->
    <PackageReference Include="WowUI.AntDesign" Version="0.1.17" />
    <!-- 可选零反射声明式路由：通过 builder.UseRouter(...) 接入 -->
    <PackageReference Include="WowUI.Router" Version="0.1.17" />
  </ItemGroup>
</Project>
```

> [!TIP]
> 测试包已发布到自建 BaGetter 源 `https://bagetter.easilynet.top/v3/index.json`。在项目目录放置 `nuget.config`，把 `WowUI.*` 映射到该源即可：
>
> ```xml
> <configuration>
>   <packageSources>
>     <add key="wowui" value="https://bagetter.easilynet.top/v3/index.json" />
>   </packageSources>
>   <packageSourceMapping>
>     <packageSource key="wowui">
>       <package pattern="WowUI" />
>       <package pattern="WowUI.*" />
>     </packageSource>
>     <packageSource key="nuget.org"><package pattern="*" /></packageSource>
>   </packageSourceMapping>
> </configuration>
> ```

不使用 `WowUI.Desktop`、需要完全手动组装窗口与渲染循环时（见 §3.2.1），仅需引用 `WowUI.Platform.Desktop` + `WowUI.AntDesign`（或 `WowUI`）2 个包（`WowUI.Compiler` 已由底层 `WowUI.Core` 自动传递，无需再手动安装）。

> [!NOTE]
> 任意 `WowUI` / `WowUI.*` 包均会自动传递 `buildTransitive/WowUI.Compiler.props`，将 `**\*.wowui`（及 `.css` / `.less` / `.svg`）注册为 `<AdditionalFiles>` 与 `<Watch>`，**无需**在 `.csproj` 中手写 `<AdditionalFiles Include="**\*.wowui" />`。如需手动接管，可在 `.csproj` 中设置 `<EnableDefaultWowUiItems>false</EnableDefaultWowUiItems>`。

按需追加的可选功能包：

- **响应式流适配（`D-02` 已确认）**：
  - **首选推荐**：`WowUI.Reactive.R3`（零分配、Native AOT 与单线程 WebAssembly 优先，提供 `WowUiR3FrameProvider`、`ToSignal`、`BindToSignal`、`DebounceFrame`、`SubscribeWith`）
  - **官方兼容包**：`WowUI.Reactive.Rx`（面向已有 `System.Reactive` / ReactiveUI 代码库的完整兼容适配，零编译警告）
- **多平台一站式宿主包（`D-01` / `D-05` / `D-11` 已确认，详见 [CROSS_PLATFORM.md](CROSS_PLATFORM.md)）**：
  - 桌面（Windows / macOS Cocoa+Metal / Linux Wayland+X11+Vulkan，纯原生 `[LibraryImport]`）：`WowUI.Desktop`（底层 `WowUI.Platform.Desktop`）
  - 移动端（Android Vulkan/GLES / iOS Metal 静态 `impeller.framework`）：`WowUI.Mobile`（底层 `WowUI.Platform.Mobile`）
  - 浏览器 WebAssembly（Skwasm / Skia WASM `SkiaWasmRenderBackend`）：`WowUI.Browser`（底层 `WowUI.Platform.Browser`）
- **声明式路由（`D-12`）**：`WowUI.Router`（零反射静态路由表、嵌套 `<RouterOutlet />` 与导航守卫）
- **官方脚手架模板**：`WowUI.Templates`（`dotnet new install WowUI.Templates::0.1.17`）
- **Debug 热重载与 F12 调试器**：桌面端直接安装 `WowUI.Desktop.DevTools`（移动端安装 `WowUI.Mobile.DevTools`）并调用一行 `builder.UseDeveloperTools()`，Debug 自动激活，Release 构建与发布自动物理剥离至 0 个开发期/编译期 DLL

### 本地打包与离线验证（仓库内开发）

```powershell
# 打包全部 38 个包（含 34 个 .snupkg、顶层 WowUI 包与 WowUI.Templates）到 artifacts/nupkgs/ 并自动执行外部消费者、5 套模板与 SDK 烟雾测试
.\build\pack.ps1

# 推送到 BaGetter 测试源并从远程源回装验证（有 ApiKey 时设置 $env:WOWUI_NUGET_API_KEY）
.\build\push.ps1
```

---

## 3. 创建第一个 `.wowui` 应用

### 3.1 编写组件 `HelloCard.wowui`

```xml
@namespace MyWowApp
@using WowUI.AntDesign
@using WowUI.Reactive

@param ConfigProvider? ThemeConfig

<script>
public Signal<int> ClickCount { get; } = new(0);
public AntButton? ActionButtonRef { get; private set; }

public void Increment()
{
    ClickCount.Value++;
}
</script>

<template>
  <div class="hello-card">
    <text class="hello-title">Hello WowUI — Clicks: {ClickCount.Value}</text>
    <AntButton ref={ActionButtonRef}
               Config={ThemeConfig}
               Type={AntButtonType.Primary}
               Text="+1 Reactive Click"
               OnClick={Increment} />
  </div>
</template>

<style scoped lang="less" token="AliasToken">
@pad: 16px;

.hello-card {
  flex-direction: column;
  width: 420px;
  padding: @pad;
  gap: @pad / 2;
  background: {token.ColorBgContainer};
  border: 1px solid {token.ColorBorderSecondary};
  border-radius: {token.BorderRadiusLG};
}

.hello-title {
  font-size: {token.FontSizeLG};
  font-weight: 600;
  color: {token.ColorText};
}
</style>
```

### 3.2 启动原生 GPU 窗口（`Program.cs`）

使用 `WowUI.Desktop`，入口与 ASP.NET Core / MAUI 一致：

```csharp
using Microsoft.Extensions.DependencyInjection;
using WowUI.AntDesign;
using WowUI.Desktop;
using MyWowApp;

var builder = WowUIDesktopApplication.CreateBuilder(args);
builder.Window.Title = "My WowUI App";
builder.Window.Width = 960;
builder.Window.Height = 540;

builder.Services.AddSingleton<GreetingService>();   // 普通 DI 注册；appsettings.json / 环境变量 / 日志均已就绪
builder.UseAntDesign();                             // 注入 ConfigProvider、注册全部 AntD 样式表、主题切换自动重应用

using var app = builder.Build();
return app.Run<HelloCard>();                        // 根组件构造函数参数由 DI 解析
```

- 根组件可在 `<script>` 中声明构造函数接收依赖，例如 `public HelloCard(GreetingService greeting, ConfigProvider theme)`；注入 `ConfigProvider` 后调用 `UpdateTheme(...)` 即可全局换肤。此时组件中的 `Config={ThemeConfig}` 可省略，AntD 组件自动使用应用级配置。
- 窗口平台服务可直接注入：`IClipboard`、`IUiDispatcher`、`WowUIContext`；托盘、通知、无障碍、IME 与窗口控制通过 `IWowUIDesktopServices` 获取。
- `builder.Window` 的取值会被配置节 `WowUI` 覆盖（如 `--WowUI:Title=...`）；`--headless` 无窗口运行，`--smoke-test N` 渲染 N 帧后退出，`--screenshot path.bmp` 退出前截图（Windows）。
- `IHostedService` 随窗口启动与停止；调用 `IHostApplicationLifetime.StopApplication()` 会关闭窗口。
- 完整示例：`samples/WowUI.Demo.QuickStart`。
- **体积敏感的 Native AOT 应用**改用 `WowUIDesktopApplication.CreateSlimBuilder(args)`：仅 DI + 命令行配置 + 主机生命周期，不含 appsettings / 环境变量 / 控制台日志（需要时自行 `builder.Configuration.Add...` / `builder.Logging.Add...`）。仓库内 ArcGallery / Gallery / HotReload / Desktop 示例均使用它。
- **自行组织节点树或渲染循环**时使用 `app.Run(session => { ...; return session.Run(); })`：会话不挂载根组件，提供 `Window`、`Backend`、`Arena`、`Pipeline`、`Context`（根节点 / 焦点 / 弹层 / 动画）与 `FrameStarting` / `FrameRendered` 帧钩子；自带 DevTools 等输入处理的应用设置 `builder.Window.EnableInputRouting = false`。`ExecutionMode`、`Fonts`、`ChromeMode`、`ConfigureNativeWindow` 等窗口与渲染选项均在 `builder.Window` 上配置。

#### 3.2.1 进阶：手动组装渲染循环

不引用 `WowUI.Desktop` 时，需要自行创建窗口、后端、管线并编写事件循环：

```csharp
using WowUI.AntDesign;
using WowUI.Core;
using WowUI.Layout;
using WowUI.Platform.Desktop;
using WowUI.Reactive;
using WowUI.Rendering.Abstractions;
using WowUI.Rendering.Impeller;
using WowUI.Style;
using MyWowApp;

using var platform = DesktopPlatformHost.CreateNativeWindow(
    title: "My WowUI App",
    logicalWidth: 960,
    logicalHeight: 540);

var window = platform.Window!;
using var backend = (ImpellerRenderBackend)platform.CreateRenderBackend();
var arena = new NodeArena();
var scheduler = new ReactiveScheduler();
var layout = new FlexLayoutEngine();
var pipeline = new RenderFramePipeline(arena, scheduler, layout, backend);

using var scope = scheduler.EnterScope();

var config = new ConfigProvider(new ThemeConfig
{
    Algorithms = [ThemeAlgorithm.Default],
    Token = new SeedTokenPatch { ColorPrimary = ColorRgba.FromHex("#1677FF") }
});

var root = arena.CreateNode(ElementTag.Root, "AppRoot");
using var card = new HelloCard { ThemeConfig = config };
card.Mount(arena, root);
card.ApplyTheme(arena, config.Theme.Value, config.StyleCache);
pipeline.ClearColorRgba = config.Theme.Value.Alias.ColorBgLayout.Packed;

window.Resized += (_, _, _) => arena.MarkDirty(root, DirtyFlags.Layout | DirtyFlags.Paint);
window.PaintRequested += pipeline.RequestFrame;
window.PointerDown += (x, y) =>
{
    var hit = layout.HitTest(arena, root, x, y);
    if (!hit.IsNone && arena.IsAlive(hit))
    {
        arena.DispatchEvent(hit, EventKind.Click);
        StyleResolver.ResolveDirtyTree(arena, root);
    }
};

while (window.PollEvents())
{
    pipeline.TickFrame(root, window.LogicalWidth, window.LogicalHeight, window.ScaleFactor);
    if (pipeline.NeedsFrame(root, window.LogicalWidth, window.LogicalHeight, window.ScaleFactor))
    {
        if (OperatingSystem.IsWindows())
        {
            Win32NativeWindow.WaitForVsync();
        }
        else
        {
            window.WaitForEvents(8);
        }
    }
    else
    {
        window.WaitForEvents();
    }
}
```

### 3.3 体验仓库内置示例

```powershell
# WowUI.Desktop 最小示例（DI + UseAntDesign，支持 --headless / --smoke-test 30 / --screenshot）
dotnet run --project samples/WowUI.Demo.QuickStart

# 完整桌面演示（支持 --headless / --smoke-test 45 / --screenshot）
dotnet run --project samples/WowUI.Demo.Desktop

# Ant Design v5 全量组件 + 实时主题编辑器 Gallery（支持 --headless / --theme dark / --primary #722ED1）
dotnet run --project samples/WowUI.Demo.Gallery

# Debug 双路径热重载演示
dotnet watch --project samples/WowUI.Demo.HotReload
```

### 3.4 响应式流接入（`D-02`：R3 首选 / Rx.NET 兼容）

对于输入防抖、异步搜索、定时采样等流式场景，推荐引用 `WowUI.Reactive.R3`，为每个窗口实例化独立的 `WowUiR3FrameProvider`（零 `ThreadPool` 依赖，在桌面 Native AOT 与单线程 WebAssembly 上行为一致），并通过 `ref disposables` 自动随组件卸载释放：

```csharp
using R3;
using WowUI.Core;
using WowUI.Reactive;
using WowUI.Reactive.R3;

var frameProvider = new WowUiR3FrameProvider(scheduler);
var querySignal = new Signal<string>("", scheduler);

// 1. 直接将 R3 流绑定到现有 Signal，组件卸载时自动退订并丢弃在途写入
searchStream
    .DebounceFrame(3, frameProvider)
    .BindToSignal(querySignal, ref disposables);

// 2. 或创建只读 Signal / 挂载组件生命周期感知回调
IReadOnlySignal<int> throttledCount = counterStream
    .ThrottleFirstFrame(2, frameProvider)
    .ToSignal(0, ref disposables, scheduler);

statusStream.SubscribeWith(
    status => arena.SetText(statusNode, status),
    ref disposables,
    scheduler);
```

> 若项目已重度使用 `System.Reactive`（Rx.NET / ReactiveUI），可无缝引用官方兼容包 `WowUI.Reactive.Rx`，通过 `new WowUiRxFrameScheduler(scheduler, timeProvider)` 与 `IObservable<T>.ToSignal(...)` 接入同一套每窗口帧调度管线。

---

## 4. Debug 双路径热重载（Hot Reload）

WowUI 提供零反射的 **Debug 双路径热重载**（`WowUI.HotReload`）：

1. **结构/逻辑路径（`.NET MetadataUpdateHandler`）**：通过 `HotReloadHost.Mount` 挂载根组件，修改 C# 或 `.wowui` 模板触发 `dotnet watch` 增量编译后，自动在同一个原生 HWND 内原位重挂载，并通过零反射 `HotReloadStateBag` / `IHotReloadState` 保留 `Signal<T>` 与主题状态。
2. **亚 100ms 样式极速路径**：通过 `HotReloadHost.AttachStyleWatcher` 监听 `.wowui` 文件；若仅修改 `<style>` 区块，跳过重建与节点销毁，直接重新求值作用域样式表并刷新视觉属性（实测端到端 ~33 ms、0 节点重建）。

```csharp
using var bannerHandle = HotReloadHost.Mount(new HotReloadMountOptions<HotReloadBanner>
{
    Key = "HotReloadBanner",
    Arena = arena,
    ParentNode = root,
    Scheduler = scheduler,
    Factory = static () => new HotReloadBanner(),
    WakeUiLoop = window.PostWakeUp,
    ConfigureAndApplyTheme = (c, a, cache) => c.ApplyTheme(a, config.Theme.Value, cache)
});

using var styleSub = HotReloadFeature.IsSupported
    ? HotReloadHost.AttachStyleWatcher(bannerHandle, new WowUiStyleWatcherOptions
    {
        FilePath = "HotReloadBanner.wowui",
        ScopeId = HotReloadBanner.StyleKey.ScopeId,
        ThemeProvider = () => config.Theme.Value
    })
    : null;
```

### Release / Native AOT 彻底零开销裁剪

在应用 `.csproj` 中配置静态特性开关，Release 与 Native AOT 发布将完全裁剪 `WowUI.HotReload` 与 `WowUI.Compiler.Core` 解析逻辑（0 个 `IL2xxx`/`IL3xxx` 警告）：

```xml
<ItemGroup Condition="'$(Configuration)' != 'Debug'">
  <RuntimeHostConfigurationOption Include="WowUI.HotReload.IsSupported" Value="false" Trim="true" />
</ItemGroup>
```

---

## 5. Native AOT 发布与裁剪验证

在应用 `.csproj` 中开启 `<PublishAot>true</PublishAot>` 即可发布独立原生二进制：

```powershell
# Windows x64 Native AOT 发布（需要 MSVC C++ 生成工具与 Windows SDK）
dotnet publish samples/WowUI.Demo.Desktop -c Release -r win-x64 -o artifacts/aot/win-x64 -warnaserror
.\artifacts\aot\win-x64\WowUI.Demo.Desktop.exe --smoke-test 45

# AntD v5 Gallery Native AOT 发布（约 10.5 MB = exe + impeller.dll，0 IL 警告）
dotnet publish samples/WowUI.Demo.Gallery -c Release -r win-x64 -o artifacts/aot-gallery/win-x64 -warnaserror
```

若本机未安装 MSVC 链接器，可使用项目级完全裁剪验证开关（切勿使用全局 `-p:PublishTrimmed=true`，避免影响 `netstandard2.0` 源生成器还原）：

```powershell
dotnet publish samples/WowUI.Demo.Desktop -c Release -r win-x64 -p:WowUIVerifyTrimmed=true -o artifacts/trimmed/win-x64
```

> [!WARNING]
> **仓库外独立 NuGet 消费者注意**：本仓库内因 `Directory.Build.props` 在 `Restore` 前导入了 `WowUI.Core.props`，`-p:WowUICompilationMode=Aot|TrimmedJit` 与 `-p:WowUIVerifyTrimmed=true` 会直接生效；但在仓库外仅通过 `<PackageReference>` 引用的项目中，NuGet `Restore` 阶段会跳过 `nuget.g.props`（`ExcludeRestorePackageImports=true`），请显式使用 `-p:PublishAot=true` 或 `-p:PublishTrimmed=true -p:SelfContained=true -p:TrimMode=full`（或在 `.csproj` 中配置 `<PublishAot>true</PublishAot>`）。详见 [教程第 10 章 §10.5](tutorial/10-devtools-hotreload-aot-and-crossplatform.md)。

---

## 6. F12 DevTools 调试器

引用 `WowUI.DevTools` 后，可在应用中挂载 `DevToolsAgent` 与可选的本地 HTTP 调试服务 `DevToolsRemoteServer`：

```csharp
var devTools = new DevToolsAgent(
    arena,
    pipeline,
    backend,
    scheduler,
    config.StyleCache,
    () => config.Theme.Value);

devTools.AttachOverlay(root);

// 按 F12 切换布局边界与悬停/选中盒模型叠加层
devTools.Overlay.ShowLayoutBounds = true;
devTools.Overlay.ShowRepaintBoundaries = true;

// 采集零反射 JSON 快照（元素树、盒模型、Design Token、6 阶段帧耗时、GPU 纹理 LRU 显存遥测）
string json = devTools.CaptureSnapshotJson(root);

// 可选：暴露本地远程检查器（默认端口 9229，测试中请传入 port: 0 使用系统临时端口）
using var remote = new DevToolsRemoteServer(devTools, () => root, port: 9229);
remote.Start();
```

---

## 7. IDE 工具链（LSP / VS Code / Visual Studio）

- **共享语言服务器（`src/WowUI.LanguageServer`）**：Native AOT 编译为独立 `wowui-lsp` 可执行文件，使用 `--stdio` 提供 `.wowui` 诊断、补全与悬停：
  ```powershell
  dotnet run --project src/WowUI.LanguageServer -- --stdio
  ```
- **VS Code 扩展（`tooling/vscode-wowui`）**：共享 `tooling/grammars/wowui.tmLanguage.json` 语法高亮并自动拉起 `wowui-lsp`。
- **Visual Studio 扩展（`tooling/vs-wowui`）**：复用同一套 TextMate 语法与 `wowui-lsp` 客户端。
- **一键本地全量校验**：
  ```powershell
  .\build\verify.ps1                                              # 重建（-warnaserror）+ 全量单测 + 无头演示
  .\build\verify.ps1 -Gpu -Aot -Screenshot artifacts\verify\gpu.bmp
  ```
