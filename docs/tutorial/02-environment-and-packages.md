# 第 02 章：开发环境准备与包安装

本章带你在 Windows PowerShell 5.1 环境下完成：

1. 检查 `.NET 11` SDK 与可选工具（Vulkan、MSVC Build Tools、移动端/WASM 工作负载、IDE 扩展）。
2. 按项目**当前实际支持的方式**安装 WowUI 的包（本地 NuGet 打包源，或仓库内 `ProjectReference`）。
3. 创建一个最小验证工程，确认源生成器 `WowUI.Compiler` 与核心运行时已经可以正常工作。

> [!NOTE]
> 本文所有命令默认在 **Windows PowerShell 5.1** 中运行。请不要使用 bash 的 `&&` / `||` 连接符；多条命令请换行或用 `;` 分隔并检查 `$LASTEXITCODE`。

---

## 2.1 检查开发环境

| 依赖项 | 是否必需 | 说明 |
| :--- | :--- | :--- |
| **.NET 11 SDK** | **必需** | 当前仓库基线 `11.0.101`（`net11.0` + `LangVersion=preview`） |
| **Vulkan 运行时（`vulkan-1.dll`）** | 运行桌面 GPU 窗口必需 | 无 GPU 时仍可构建、运行 `--headless` 无头模式与全部单元测试 |
| **MSVC C++ 桌面生成工具 + Windows SDK** | 仅 Native AOT 发布必需 | 日常 `dotnet build` / `dotnet run` 不需要；启用 `PublishAot=true` 时必需 |
| **`android` / `ios` / `wasm-tools` 工作负载** | 可选 | 默认桌面构建**不需要**安装这些工作负载 |
| **VS Code 或 Visual Studio 2026 扩展** | 可选但强烈推荐 | 提供 `.wowui` 语法高亮、LSP 智能补全、自动 `@using` 与实时分栏预览 |

在 PowerShell 中执行以下检查：

```powershell
# 1. 确认 .NET SDK 版本（应输出 11.0.100 或更高，如 11.0.101）
dotnet --version

# 2. （可选）检查本机是否具备 Vulkan 运行时
Test-Path "$env:WINDIR\System32\vulkan-1.dll"

# 3. 克隆仓库后建议立即启用提交钩子（仅需执行一次）
Set-Location G:\wow-ui
git config core.hooksPath .githooks
```

**如何确认准备就绪？**

- `dotnet --version` 输出 `11.0.1xx`（或更新的 11.x 预览/正式版）。
- `Test-Path "$env:WINDIR\System32\vulkan-1.dll"` 返回 `True` 表示可运行原生 Vulkan 窗口；返回 `False` 也不影响学习第 02、03、05～09 章及第 04 章的 `--headless` 模式。

### 可选：安装 IDE `.wowui` 扩展

- **VS Code**：在 `tooling/vscode-wowui/` 目录下已有打包好的 `.vsix`（详见该目录 `README.md`），在 VS Code 中执行 `Extensions: Install from VSIX...` 选择最新版即可。
- **Visual Studio 2026**：在仓库根目录执行 `.\tooling\vs-wowui\build-vsix.ps1` 构建 `WowUI.VisualStudio.vsix` 并安装（详见 `tooling/vs-wowui/README.md`）。

---

## 2.2 理解当前支持的两种包安装方式

WowUI 当前版本为 **`0.1.18`**（提供 **38 个锁步 NuGet 包**与官方脚手架模板 `dotnet new install WowUI.Templates::0.1.18`）。与 Avalonia 一样，任意 `WowUI` / `WowUI.*` 包均会自动传递编译期源生成器，无需手工安装 `WowUI.Compiler`。本教程演示最贴近离线/源码开发的两种安装方式：

| 方式 | 适用场景 | 优点 |
| :--- | :--- | :--- |
| **方式 A：本地 NuGet 源（`.nupkg`）** | 在仓库外的独立新项目中使用 WowUI（最贴近真实业务开发） | 完整体验 `PackageReference`、`buildTransitive/WowUI.Compiler.props` 与 `WowUI.Core.props` 传递机制 |
| **方式 B：仓库内 `ProjectReference`** | 在本仓库 `samples/` 或子项目中开发框架或联调源码 | 改动 `src/` 后立刻生效，无需重新打包 |

> [!TIP]
> 本教程后续章节默认按 **方式 A（独立项目 + 本地 NuGet 源）** 演示；如果你打算直接在仓库里新建示例，只需把 `<PackageReference>` 换成对应 `src/` 下的 `<ProjectReference>` 即可（第 2.4 节会给出完整对照）。

---

## 2.3 方式 A（推荐）：打包本地 NuGet 源并创建 `NoteDesk` 项目

### 步骤 1：运行打包脚本生成 38 个 `.nupkg`

在仓库根目录 `G:\wow-ui` 执行：

```powershell
.\build\pack.ps1
```

该脚本会依次执行 4 件事：

1. 对 `WowUI.slnx` 运行 `dotnet pack -c Release -warnaserror`，把所有 **38 个 NuGet 包**（含 34 个 `.snupkg` 符号包；`WowUI` 顶层聚合元包、`WowUI.Compiler` 纯分析器包、`WowUI.Sdk` 与 `WowUI.Templates` 模板包无 `.snupkg`）输出到 **`G:\wow-ui\artifacts\nupkgs\`**。
2. 逐包校验元数据、`README.md`、`MIT` 许可证、`WowUI` 顶层聚合契约、`WowUI.Core` -> `WowUI.Compiler` 传递契约，以及 `WowUI.Templates` 中的全部 5 套模板清单。
3. 在仓库外的临时目录执行单包消费者（仅引用 1 个包即可编译 `.wowui` 与 MVVM 且 `bin/` 零编译器残留）、非 SDK 桌面消费者（验证 `WowUI.Desktop.DevTools` 在 Release 发布下自动 0 DLL 剥离）以及 5 套 `dotnet new` 模板与 `WowUI.Sdk` 烟雾测试。

**预期成功结果**：

终端末尾输出：

```text
PACK PASSED
```

且你能在 `G:\wow-ui\artifacts\nupkgs\` 中看到 `WowUI.0.1.18.nupkg`、`WowUI.Desktop.0.1.18.nupkg`、`WowUI.AntDesign.0.1.18.nupkg`、`WowUI.Platform.Desktop.0.1.18.nupkg`、`WowUI.Templates.0.1.18.nupkg` 等全部 **38 个** `.nupkg` 文件。

> [!TIP]
> 如果你只为了快速重新打包而暂时跳过临时消费者测试，可以加上 `-SkipSmokeTest` 参数：`.\build\pack.ps1 -SkipSmokeTest`。

### 步骤 2：在仓库外创建独立工作目录与 `nuget.config`

选一个仓库外的位置（例如 `G:\work\NoteDesk`），创建目录并写入 `nuget.config`：

```powershell
New-Item -ItemType Directory -Force -Path G:\work\NoteDesk | Out-Null
Set-Location G:\work\NoteDesk
```

创建文件 **`G:\work\NoteDesk\nuget.config`**，内容如下（请把 `G:\wow-ui\artifacts\nupkgs` 替换成你的实际仓库路径）：

```xml
<?xml version="1.0" encoding="utf-8"?>
<configuration>
  <packageSources>
    <clear />
    <add key="local-wowui" value="G:\wow-ui\artifacts\nupkgs" />
    <add key="nuget.org" value="https://api.nuget.org/v3/index.json" />
  </packageSources>
  <packageSourceMapping>
    <packageSource key="local-wowui">
      <package pattern="WowUI" />
      <package pattern="WowUI.*" />
    </packageSource>
    <packageSource key="nuget.org">
      <package pattern="*" />
    </packageSource>
  </packageSourceMapping>
</configuration>
```

> **为什么要配置 `packageSourceMapping`？**
> 这样既保证所有 `WowUI.*` 包严格从本地 `artifacts/nupkgs` 解析（避免误找远程源或报找不到包），又允许 `Avalonia.NImpeller`、`CommunityToolkit.Mvvm`、`Sdcb.SimdCodecs.*`、`R3` 等第三方传递依赖正常从 `nuget.org`（或本地缓存）还原。

### 步骤 3：创建项目文件 `NoteDesk.csproj`

创建文件 **`G:\work\NoteDesk\NoteDesk.csproj`**：

```xml
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <OutputType>Exe</OutputType>
    <TargetFramework>net11.0</TargetFramework>
    <Nullable>enable</Nullable>
    <ImplicitUsings>enable</ImplicitUsings>
    <TreatWarningsAsErrors>true</TreatWarningsAsErrors>
  </PropertyGroup>

  <ItemGroup>
    <!-- Ant Design v5/v6 组件库（自动传递核心框架、MVVM 源生成器与 WowUI.Compiler .wowui 编译器） -->
    <PackageReference Include="WowUI.AntDesign" Version="0.1.18" />
    <!-- 桌面原生窗口与 Avalonia.NImpeller（Vulkan / Metal / Wayland·X11）渲染后端 -->
    <PackageReference Include="WowUI.Platform.Desktop" Version="0.1.18" />
  </ItemGroup>
</Project>
```

> [!IMPORTANT]
> **无需单独安装 `WowUI.Compiler`，也无需手写 `<AdditionalFiles Include="**\*.wowui" />`！**
> 任意 `WowUI` / `WowUI.*` 包均会自底向上自动传递编译期 `WowUI.Compiler`（纯 Roslyn 分析器，绝不进入输出目录 `bin/`），并由 `buildTransitive/WowUI.Compiler.props` 自动收集以下文件为 `<AdditionalFiles>`、`<Watch>` 与 `<UpToDateCheckInput>`：
> - `**\*.wowui`（组件）
> - `**\*.css` 与 `**\*.less`（外置样式表，排除 `bin/`、`obj/`、`wwwroot/`、`node_modules/`）
> - `**\*.svg`（编译期矢量图标资源）
>
> > 若你正在创建一个不绑定特定 UI 库的**跨平台共享 UI / ViewModels 类库**，只需安装 **1 个包**：`<PackageReference Include="WowUI" Version="0.1.18" />`（与安装 `Avalonia` 单包的体验完全一致）。
>
> 如需接管默认收集行为，可按需设置 `<EnableDefaultWowUiItems>false</EnableDefaultWowUiItems>`、`<EnableDefaultWowUiStyleItems>false</EnableDefaultWowUiStyleItems>`、`<EnableDefaultWowUiSvgItems>false</EnableDefaultWowUiSvgItems>` 或 `<EnableDefaultWowUiWatchItems>false</EnableDefaultWowUiWatchItems>`。

你也可以用 CLI 命令直接安装或追加包（同样会自动走 `nuget.config` 里的 `local-wowui`，后续升级直接更新版本号或在 Visual Studio NuGet 管理器一键升级）：

```powershell
dotnet add package WowUI.AntDesign --version 0.1.18
dotnet add package WowUI.Platform.Desktop --version 0.1.18
```

### 步骤 4：编写最小自检 `Program.cs` 并运行

创建文件 **`G:\work\NoteDesk\Program.cs`**：

```csharp
using WowUI.AntDesign;
using WowUI.Core;
using WowUI.Layout;
using WowUI.Reactive;
using WowUI.Style;

var arena = new NodeArena();
var scheduler = new ReactiveScheduler();
var layout = new FlexLayoutEngine();
using var scope = scheduler.EnterScope();

var config = new ConfigProvider(new ThemeConfig
{
    Algorithms = [ThemeAlgorithm.Default],
    Token = new SeedTokenPatch { ColorPrimary = ColorRgba.FromHex("#1677FF") }
});

var root = arena.CreateNode(ElementTag.Root, "Root");
var label = arena.CreateNode(ElementTag.Text, "HelloLabel");
arena.AppendChild(root, label);
arena.SetText(label, "WowUI 环境已就绪！");

var count = new Signal<int>(0, scheduler);
using var effect = new ReactiveEffect(() =>
{
    arena.SetText(label, $"WowUI 环境已就绪！Count={count.Value}");
});

count.Value = 1;
scheduler.FlushFrame();
layout.ComputeLayout(arena, root, 640f, 480f);

Console.WriteLine($"[Check] Text={arena.GetText(label)} | Primary={config.Theme.Value.Alias.ColorPrimary.ToHex()} | ActiveNodes={arena.ActiveCount}");
```

执行还原、构建与运行：

```powershell
dotnet restore
dotnet run
```

**如何确认操作成功？**

- 构建过程 **0 错误、0 警告**（项目启用了 `TreatWarningsAsErrors=true`）。
- 终端输出：

```text
[Check] Text=WowUI 环境已就绪！Count=1 | Primary=#1677FF | ActiveNodes=2
```

看到这一行，说明 **包还原、Roslyn 源生成器（自动生成了 `SeedTokenPatch`）、`NodeArena`、`ReactiveScheduler`、`Signal`/`Effect` 与 `FlexLayoutEngine`** 已全部就绪！

> [!TIP]
> 关于 `WowUI.Core` 随包传递的 **`WowUICompilationMode`** 属性：日常开发无需设置（默认 `Auto`，Debug 下自动启用热重载特征开关、Release 下自动关闭）。需要做 Native AOT 或裁剪发布时，**在仓库外的独立 NuGet 消费者项目中请显式传入 `-p:PublishAot=true`（或 `-p:PublishTrimmed=true -p:SelfContained=true -p:TrimMode=full`）**——原因与实测说明见第 10 章 §10.5。

---

## 2.4 方式 B（备选）：在仓库内直接通过 `ProjectReference` 使用

如果你直接在 `G:\wow-ui\samples\` 下新增学习项目，请参考仓库现有示例 `samples/WowUI.Demo.Gallery/WowUI.Demo.Gallery.csproj`，使用相对路径项目引用（**不要**在仓库内项目文件中硬编码包版本号，第三方包版本由根目录 `Directory.Packages.props` 统一管理）：

```xml
<ItemGroup>
  <ProjectReference Include="..\..\src\WowUI.AntDesign\WowUI.AntDesign.csproj" />
  <ProjectReference Include="..\..\src\WowUI.Platform.Desktop\WowUI.Platform.Desktop.csproj" />
  <ProjectReference Include="..\..\src\WowUI.Compiler\WowUI.Compiler.csproj"
                    OutputItemType="Analyzer"
                    ReferenceOutputAssembly="false" />
</ItemGroup>
```

并在该 `.csproj` 中显式补充与 `buildTransitive/WowUI.Compiler.props` 等价的 `<AdditionalFiles>` / `<Watch>` 项（因为 `ProjectReference` 不会像 NuGet 包那样自动导入 `buildTransitive/*.props`）：

```xml
<ItemGroup>
  <AdditionalFiles Include="**\*.wowui;**\*.css;**\*.less;**\*.svg" Exclude="bin\**;obj\**" />
  <Watch Include="**\*.wowui;**\*.css;**\*.less;**\*.svg" Exclude="bin\**;obj\**" />
  <CompilerVisibleProperty Include="ProjectDir" />
  <CompilerVisibleProperty Include="MSBuildProjectDirectory" />
</ItemGroup>
```

> [!NOTE]
> 在仓库内运行 `dotnet test WowUI.slnx` 或 `.\build\verify.ps1` 可以验证整座仓库；而外部项目（方式 A）完全独立于 `WowUI.slnx`。

---

## 2.5 常见问题排查

| 现象 | 原因与解决方法 |
| :--- | :--- |
| `NU1101: 找不到包 WowUI.AntDesign` | 未执行 `.\build\pack.ps1`，或 `nuget.config` 的 `local-wowui` 路径不正确；检查该目录下是否存在 `WowUI.AntDesign.0.1.18.nupkg` |
| `NETSDK1045: 当前 .NET SDK 不支持将 .NET 11.0 设置为目标` | 本机 SDK 低于 11.0；请安装 `.NET 11 SDK (11.0.100+)` |
| 仓库内 `ProjectReference` 示例报错 `SeedTokenPatch` 找不到 | 仓库内 `ProjectReference` 工程需添加 `OutputItemType="Analyzer" PrivateAssets="all"` 的 `WowUI.Compiler.csproj` 引用（外部 NuGet `PackageReference` 消费者已自动传递，无需手动添加） |
| `dotnet publish -p:PublishTrimmed=true` 报 `NETSDK1124` | 在含源生成器的仓库内勿用全局 `-p:PublishTrimmed=true`；改用 `-p:WowUIVerifyTrimmed=true` 或 `-p:WowUICompilationMode=TrimmedJit` |

---

## 下一章

环境与包都已经就绪！在 [第 03 章：编写第一个 `.wowui` 组件](03-first-wowui-component.md) 中，我们将保持在 `G:\work\NoteDesk`，写出你的第一个 C+D `@component` 组件 `QuickNoteCard.wowui`。
