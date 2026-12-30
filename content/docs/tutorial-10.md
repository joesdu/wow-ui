# 第 10 章：调试、热重载、测试、跨平台与 Native AOT 发布

学会写界面只是完成了一半。本章补齐生产工程化的最后一块拼图：

1. **IDE 工具链**：`wowui-lsp`、实时分栏预览、`[WowPreview]` 多场景与常见诊断代码速查。
2. **Debug 双路径热重载（`WowUI.HotReload`）**。
3. **F12 DevTools 调试器（`WowUI.DevTools`）**。
4. **无 GPU 确定性单元测试**。
5. **`WowUICompilationMode` 与 Native AOT 发布、体积预算门禁**。
6. **六端跨平台构建与 NImpeller / AOT 必查清单**。

---

## 10.1 IDE 工具链：LSP、自动 `@using` 与实时分栏预览

- **语言服务器 `wowui-lsp`（`src/WowUI.LanguageServer`）**：编译为独立 Native AOT 二进制，通过 `--stdio` 为 VS Code（`tooling/vscode-wowui`）与 Visual Studio 2026（`tooling/vs-wowui`）提供：
  - `.wowui` / `.css` / `.less` / `.svg` 语法高亮与增量诊断；
  - 自动 `@using` 补全与 `Ctrl+.` 快速修复（解决 `WOW032` 未导入组件）；
  - 属性、枚举值、方法签名提示（`signatureHelp`）、跨文件 F12 跳转与 `wowui-generated:` 虚拟 C# 投影。
- **双模实时交互预览器（`tooling/WowUI.PreviewHost`）**：在 VS Code 右上角点击 `Open Live Preview to the Side`，或在 Visual Studio 打开 `.wowui` 展开右侧分栏即可边改边点，并支持切换主题、视口与点击盒模型跳回源码。
- **声明多场景预览 `[WowPreview]`**：给组件或静态场景方法加上 `[WowPreview]`（位于 `WowUI.Core`，AOT 零反射安全）即可在预览器下拉菜单中切换状态。

### 常见编译器诊断速查

| 诊断码 | 级别 | 常见原因与修复方式 |
| :--- | :--- | :--- |
| `WOW002` / `WOW005` / `WOW007` | Error | 缺少 `<template>`、闭合标签不匹配或元素/插槽未闭合 |
| `WOW010` | Error | `<style token="...">` 类型无效，或引用了 Token 上不存在的成员 |
| `WOW011` | Warning | 不支持的 CSS 属性名或非法静态属性值 |
| `WOW012` / `WOW014` / `WOW015` | Error | 未定义的 LESS 变量、循环 Mixin、非法颜色函数或单位运算 |
| `WOW020` | Error | `[DesignToken]` 标在了非法形态的类型上（需非泛型顶层 `struct`/`class`） |
| `WOW021`–`WOW025` | Error/Warn | `@import` 文件不存在、越界/绝对路径、大小写不一致、重复样式导入或不支持扩展名 |
| `WOW026`–`WOW028` | Error | 同命名空间重名导出、短名歧义冲突、`@component` 语法或顶层语句违例 |
| `WOW029` | Error | 组件参数/属性不匹配，或把异步 `Func<Task>` 赋给同步 `void` 事件属性 |
| `WOW030` | Error | 传入自定义组件的具名 `slot="..."` 在静态 `<slot>` 元数据中不存在 |
| `WOW031` | Error/Warn | `.svg` 语法错误/DTD 拒收/空几何，或使用了非子集标签（如 `<filter>`/`<script>`） |
| `WOW032` | Error/Warn | 使用了未通过 `@using` / `@import` 导入的组件（按 `Ctrl+.` 自动补全） |

完整表见 [docs/WOWUI_SYNTAX.md](../WOWUI_SYNTAX.md)。

---

## 10.2 Debug 双路径热重载（`WowUI.HotReload`）

追加引用 `WowUI.HotReload`（版本 `0.2.0-beta.1`）后，开发期 `dotnet watch` 可获得两条零反射热重载路径：

1. **结构 / 逻辑路径（`.NET MetadataUpdateHandler`）**：改模板或 C# 代码触发增量编译后，在同一个原生窗口内原位重挂载组件，并通过 `HotReloadStateBag` / `IHotReloadState` 保留 `Signal<T>` 与主题状态。
2. **亚 100ms 样式极速路径（`FileSystemWatcher`）**：只改 `<style>` 时跳过节点销毁，直接重新求值作用域样式表并刷新视觉属性（仓库 `Demo.HotReload` 实测端到端约 `33 ms`、0 节点重建）。

```csharp
using WowUI.HotReload;

using var handle = HotReloadHost.Mount(new HotReloadMountOptions<QuickNoteCard>
{
    Key = "QuickNoteCard",
    Arena = arena,
    ParentNode = root,
    Scheduler = scheduler,
    InitialStyleCache = config.StyleCache,
    Factory = static () => new QuickNoteCard(),
    WakeUiLoop = window.PostWakeUp,
    CaptureState = (c, bag) => bag.Set("Note.Completed", c.CompletedCount.Peek()),
    RestoreState = (c, bag) =>
    {
        if (bag.TryGet<int>("Note.Completed", out var n)) c.CompletedCount.Value = n;
    },
    ConfigureAndApplyTheme = (c, a, cache) => c.ApplyTheme(a, config.Theme.Value, cache)
});

using var styleSub = HotReloadFeature.IsSupported
    ? HotReloadHost.AttachStyleWatcher(handle, new WowUiStyleWatcherOptions
    {
        FilePath = "Components/QuickNoteCard.wowui",
        ScopeId = QuickNoteCard.StyleKey.ScopeId,
        ThemeProvider = () => config.Theme.Value
    })
    : null;
```

**Release / Native AOT 零开销**：`WowUI.Core` 传递的 `WowUI.Core.targets` 会在 `Configuration != Debug` 时自动把 `WowUI.HotReload.IsSupported` 设为 `false`（`Trim="true"`），编译器与链接器会彻底裁掉热重载与解析代码，零体积膨胀。

体验仓库内置演示：

```powershell
Set-Location G:\wow-ui
dotnet watch --project samples/WowUI.Demo.HotReload
```

---

## 10.3 F12 DevTools 运行时调试器（`WowUI.DevTools`）

引用 `WowUI.DevTools`（版本 `0.2.0-beta.1`）即可在应用内接入原生绘制的 F12 面板与可选远程 HTTP/WS 调试服务：

```csharp
using WowUI.DevTools;

var devTools = new DevToolsAgent(
    arena,
    pipeline,
    backend,
    scheduler,
    config.StyleCache,
    () => config.Theme.Value);
devTools.AttachOverlay(root);

// 1. 应用内原生 GPU 调试面板（含元素树、盒模型、Token 调色盘、6 阶段帧火焰图、内存趋势）
using var panel = new InAppDevToolsPanel(devTools, () => root);
panel.Mount(arena, root);

// 2. 可选：打开四层盒模型与重绘边界高亮
devTools.Overlay.ShowLayoutBounds = true;
devTools.Overlay.ShowRepaintBoundaries = true;

// 3. 可选：采集零反射 JSON 快照，或启动本地远程服务（测试中请传 port: 0）
string snapshotJson = devTools.CaptureSnapshotJson(root);
using var remote = new DevToolsRemoteServer(devTools, () => root, port: 9229);
remote.Start();
```

---

## 10.4 无 GPU 确定性单元测试

WowUI 鼓励为组件、状态、布局与异步逻辑编写**不依赖 GPU、窗口、网络、真实时钟等待**的单元测试：

- 用 `new NodeArena()` + `new ReactiveScheduler()` + `new FlexLayoutEngine()` 直接挂载 `.wowui` 组件，断言布局框 `arena.GetBoxModel(node).BorderBox`、计算样式与文本。
- 每次卸载组件后检查 `arena.ActiveCount == 1`（只剩 `root`），确保零节点泄漏。
- 时间相关逻辑（防抖、动画、倒计时、Tooltip 延迟）一律使用 `WowUiR3FrameProvider.AdvanceFrames(...)` 或可控 `TimeProvider`，禁止 `Thread.Sleep` / `Task.Delay`。
- 在仓库内运行全部测试与零分配回归：
  ```powershell
  Set-Location G:\wow-ui
  dotnet test WowUI.slnx
  dotnet test WowUI.slnx -c Release --filter "FullyQualifiedName~ZeroAlloc"
  ```

---

## 10.5 `WowUICompilationMode` 与 Native AOT / 裁剪配置

WowUI 从底层就针对 Native AOT 设计。`WowUI.Core` 随包提供了 `buildTransitive/WowUI.Core.props` 与 `WowUI.Core.targets`，提供 `WowUICompilationMode`、`WowUIConfigureLowMemoryGC`、`WowUIEnableHotReload` 等项目级配置。

### ① 仓库内项目 vs 仓库外 NuGet 消费者的关键区别

| 项目类型 | 是否能直接只传 `-p:WowUICompilationMode=Aot` | 推荐发布方式 |
| :--- | :---: | :--- |
| **仓库内项目**（`Directory.Build.props` 在 `Restore` 前直接导入 `WowUI.Core.props`） | 是 | `-p:WowUICompilationMode=Aot` / `TrimmedJit` / `Jit`（或 `-p:WowUIVerifyTrimmed=true`） |
| **仓库外独立 NuGet 消费者**（仅通过 `<PackageReference>` 引用） | **否**（`Restore` 阶段设 `ExcludeRestorePackageImports=true` 会跳过 `nuget.g.props`，导致未拉取 `ILCompiler`） | 显式传入 **`-p:PublishAot=true`**，或 **`-p:PublishTrimmed=true -p:SelfContained=true -p:TrimMode=full`**（也可写入 `.csproj`） |

### ② 配置方式 A：命令行按需发布（`G:\work\NoteDesk`）

在 `G:\work\NoteDesk`（Native AOT 链接需要本机安装 MSVC C++ 生成工具与 Windows SDK）：

```powershell
# 1. Native AOT 发布（仓库外独立 NuGet 项目必须显式传 -p:PublishAot=true）
dotnet publish -c Release -r win-x64 -p:PublishAot=true -o artifacts\aot\win-x64 -warnaserror

# 2. 若暂无 MSVC 链接器，改为完全裁剪自包含 JIT 发布（同样校验 0 IL 警告）
dotnet publish -c Release -r win-x64 -p:PublishTrimmed=true -p:SelfContained=true -p:TrimMode=full -o artifacts\trimmed\win-x64 -warnaserror

# 3. 体积敏感时可附加 OptimizationPreference=Size
dotnet publish -c Release -r win-x64 -p:PublishAot=true -p:OptimizationPreference=Size -o artifacts\aot-size\win-x64 -warnaserror
```

### ③ 配置方式 B：写入 `.csproj` 长期配置

如果你希望 `NoteDesk` 在 `Release` 发布时默认启用 Native AOT 与相关优化，可把以下属性写入 **`NoteDesk.csproj`**：

```xml
<PropertyGroup>
  <OutputType>Exe</OutputType>
  <TargetFramework>net11.0</TargetFramework>
  <LangVersion>preview</LangVersion>
  <Nullable>enable</Nullable>
  <ImplicitUsings>enable</ImplicitUsings>
  <TreatWarningsAsErrors>true</TreatWarningsAsErrors>

  <!-- 仅在 Release 下默认开启 Native AOT，避免拖慢 Debug 日常开发编译速度 -->
  <PublishAot Condition="'$(Configuration)' == 'Release'">true</PublishAot>
  <!-- 可选：Speed（默认，保障布局/样式/响应式吞吐）或 Size（更小 exe 体积） -->
  <OptimizationPreference>Speed</OptimizationPreference>

  <!-- 可选：关闭 WowUI 默认注入的工作站低内存 GC 参数（默认 true，即 ServerGC=false / ConserveMemory=7） -->
  <!-- <WowUIConfigureLowMemoryGC>false</WowUIConfigureLowMemoryGC> -->

  <!-- 可选：显式覆盖热重载特征开关（默认 Debug=true / Release=false，Release 下自动裁剪 WowUI.HotReload） -->
  <!-- <WowUIEnableHotReload>false</WowUIEnableHotReload> -->
</PropertyGroup>
```

> [!TIP]
> 当应用同时依赖 `WowUI.HotReload` 时，`WowUI.Core.targets` 会在 `Configuration != Debug` 时自动注入 `<RuntimeHostConfigurationOption Include="WowUI.HotReload.IsSupported" Value="false" Trim="true" />`，无需再手写重复配置；只有当你的应用**未引用** `WowUI.Core` 传递链或需要强制覆盖默认策略时，才需显式设置 `WowUIEnableHotReload`。

### ④ 如何确认产物真的是 Native AOT（对照本教程实测）

| 检查项 | 误退化为未裁剪 JIT（仅传 `WowUICompilationMode`） | 完全裁剪 JIT（`-p:PublishTrimmed=true`） | 真正的 Native AOT（`-p:PublishAot=true`） |
| :--- | :--- | :--- | :--- |
| 构建日志出现 `Generating native code` | 否 | 否 | **是** |
| 目录含 `coreclr.dll` / `clrjit.dll` | 是 | 是 | **否** |
| 目录含 `SkiaSharp` 文件 | 0 | 0 | **0** |
| `IL2xxx` / `IL3xxx` 警告 | 0 | 0 | **0**（`-warnaserror`） |
| Release 下 `HotReloadFeature.IsSupported` | 未单独实跑（配置默认 `false`） | **`False`** | **`False`** |
| 本教程 `NoteDesk` 实测产物 | 232 文件 / **105.18 MB** | 61 文件 / **29.57 MB** | `NoteDesk.exe` **5.51 MB** + `impeller.dll` **6.56 MB**（不含 `.pdb`） |

发布后可运行无头命令确认可执行文件工作正常：

```powershell
.\artifacts\aot\win-x64\NoteDesk.exe --headless
```

### ⑤ 常见 AOT 误配置排查

| 现象 | 原因 | 解决方法 |
| :--- | :--- | :--- |
| `publish` 成功但目录里出现 `coreclr.dll` / `NoteDesk.dll` | 仓库外独立项目只传了 `-p:WowUICompilationMode=Aot` | 改传 `-p:PublishAot=true` 或写入 `.csproj` 的 `<PublishAot>` |
| `publish` 报 `NETSDK1124` | 在包含 `netstandard2.0` 源生成器项目的仓库/解决方案根目录传了全局 `-p:PublishTrimmed=true` | 改用 `-p:WowUICompilationMode=TrimmedJit`（或 `-p:WowUIVerifyTrimmed=true`），或只针对应用 `.csproj` 发布 |
| 链接失败或提示找不到 `link.exe` / Windows SDK | 未安装 MSVC C++ 桌面生成工具 | 安装 Visual Studio Build Tools（C++ 桌面开发工作负载），或先用裁剪 JIT 路径验证 |
| 产物目录出现 `SkiaSharp` 相关 DLL | 桌面项目直接或传递引用了 `WowUI.Rendering.Web` / `WowUI.Platform.Browser` | 移除 Web 后端引用；桌面端仅使用 `WowUI.Platform.Desktop` / `WowUI.Rendering.Impeller` |
| 出现 `IL2xxx` / `IL3xxx` 警告 | 使用了反射、`dynamic`、`Expression.Compile()` 或未走源生成器的 JSON 序列化 | 改用强类型/源生成路径（`System.Text.Json` 源生成上下文、`[DesignToken]` 等），不要用压制特性掩盖 |

### 仓库自带的三道质量门禁脚本

在仓库根目录 `G:\wow-ui` 可随时运行：

```powershell
# 1. 标准验收：完整重建（-warnaserror）+ 全量单测 + 无头演示 + Vulkan GPU 截屏 + Native AOT
.\build\verify.ps1 -Gpu -Aot -Screenshot artifacts\verify\gpu.bmp

# 2. Native AOT 体积与 5 轮中位冷启动预算门禁（详见 docs/BENCHMARKS_AND_AOT.md）
.\build\check-aot-budget.ps1

# 3. 打包全部 38 个 NuGet 包并执行仓库外单包消费者、桌面消费者、5 套模板与 SDK 烟雾测试
.\build\pack.ps1
```

参考实测基线（来源：[docs/BENCHMARKS_AND_AOT.md](../BENCHMARKS_AND_AOT.md) 与 [docs/ROADMAP.md](../ROADMAP.md)）：`Demo.Desktop`（Vulkan AOT）可部署体积约 14～15 MB（含 `impeller.dll` 6.56 MB）、冷启动约 200 ms，`Demo.Gallery` 约 14 MB、`wowui-lsp` 约 4.6～5.05 MB；`Win-x64` 下全部目标均 **0 个 `IL2xxx`/`IL3xxx` 警告**。对包体积极端敏感时可尝试 `-p:OptimizationPreference=Size`。

---

## 10.6 六端跨平台构建速查

详情与各端诚实验证状态见 [docs/CROSS_PLATFORM.md](../CROSS_PLATFORM.md)：

| 平台 | 包 / 目标属性 | 构建 / 发布提示 |
| :--- | :--- | :--- |
| **Windows** | `WowUI.Platform.Desktop` / `win-x64` | 本机已全量实机验证（Vulkan + DirectComposition + Native AOT） |
| **macOS** | `WowUI.Platform.Desktop` / `osx-arm64` | 纯原生 Cocoa + Metal（云端 Apple Silicon 已验收；实体 Mac 交互可复核） |
| **Linux** | `WowUI.Platform.Desktop` / `linux-x64` | 纯原生 Wayland / X11 + Vulkan（可用 `WOWUI_LINUX_BACKEND=x11` 切换） |
| **Android** | `WowUI.Platform.Mobile` / `-p:EnableAndroidTarget=true -f net11.0-android` | 需先 `dotnet workload install android`；切后台自动保树重建 Surface |
| **iOS** | `WowUI.Platform.Mobile` / `-p:EnableIosTarget=true -f net11.0-ios` | 需 macOS + Xcode + `ios` 工作负载；强制 Native AOT + 内嵌 `impeller.framework` |
| **WebAssembly** | `WowUI.Platform.Browser` / `-p:EnableWasmTarget=true` | 需 `dotnet workload install wasm-tools`；Skwasm / Skia WASM，默认单线程 |

---

## 10.7 发布前必查清单（踩坑汇总）

- ❌ 不要使用运行时反射（`GetType().GetProperty`、`Activator.CreateInstance`、`Reflection.Emit`、`dynamic`）；JSON 统一走 `System.Text.Json` 源生成上下文。
- ❌ 不要在桌面应用中直接或传递引用 `WowUI.Rendering.Web` / `SkiaSharp`。
- ❌ 不要在 `ImpellerContext.VulkanSwapchainCreateNew(surface)` 成功后手动调用 `vkDestroySurfaceKHR`。
- ❌ 不要对进程级共享单例 `ImpellerTypographyContext` 调用 `Dispose()`（上游 `Avalonia.NImpeller 3.50.0.7` `TD-10` 缺陷）。
- ❌ 不要在 `[LibraryImport]` / `[UnmanagedCallersOnly]` 场景中从托管代码直接调用被 `[UnmanagedCallersOnly]` 标记的方法。
- ❌ 不要在含 `netstandard2.0` 源生成器项目的解决方案/仓库根目录传全局 `-p:PublishTrimmed=true`（请用 `-p:WowUICompilationMode=TrimmedJit` 或 `-p:WowUIVerifyTrimmed=true`）；仓库外只含 `net11.0` 应用的独立项目则需显式传 `-p:PublishAot=true` 或 `-p:PublishTrimmed=true -p:SelfContained=true -p:TrimMode=full`。
- ✅ 帧热路径尽量避免 LINQ、闭包、装箱；高频动画优先 `style:translateX` / `style:translateY` / `style:opacity`。
- ✅ 异步事件回调中使用 `UnmountToken` 防止组件卸载后回写状态。

---

## 结语

恭喜你完成了 WowUI 从入门到精通的全部 10 章实战！接下来你可以：

- 返回 [系列目录](README.md) 回顾任意章节；
- 打开 `samples/WowUI.Demo.Gallery` 与 `samples/WowUI.Demo.ArcGallery` 探索更多真实组件用法；
- 查阅 [docs/WOWUI_SYNTAX.md](../WOWUI_SYNTAX.md)、[docs/COMPONENTS.md](../COMPONENTS.md) 与 [docs/ARCHITECTURE.md](../ARCHITECTURE.md) 深入框架细节。
