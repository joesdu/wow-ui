# IDE 插件、LSP v2 与进程内 Roslyn 实时设计器

WowUI 为 **Visual Studio 2022 / 2026**（`v0.4.2`）与 **VS Code (`^1.95.0`)**（`v0.4.2`）提供共享核心的官方 IDE 工具链：

- **统一 TextMate 语法真源**：`tooling/grammars/wowui.tmLanguage.json` 与 `wowui.language-configuration.json` 同步驱动双 IDE 高亮与括号匹配。
- **Native AOT 语言服务器（`wowui-lsp` `v0.4.2`）**：`4.84 MB` 零 IL 警告独立二进制（`initialize` 中位往返 `25.4 ms`），支持 LSP v2 增量同步、Design Token / 135 项 CSS 属性补全、跨文件 C# ↔ `.wowui` 双向互操作、自动 `@using` 导入、三模式格式化与 F2 跨区重命名。
- **双模交互式实时设计器（`WowUI.PreviewHost`）**：集成**进程内有状态 Roslyn 增量热编译器**（未保存的 `<script>` / `<template>` / `@param` / 零 `.csproj` 独立 `.wowui` ~243ms 内存直编进入可交互 `LIVE` 模式并保留信号状态）+ 交互式 **`Props (N · M*)` 控制抽屉** + 亚 50ms 样式热修补 + 编译报错 Static AST 兜底 + 零 PNG 四层矢量盒模型点击跳转源码。
- **官方下载**：每次发版 CI 自动编译并上传至 [GitHub Releases](https://github.com/joesdu/wow-ui/releases)（含 `SHA256SUMS.txt` 校验文件）。

---

# WowUI VS Code Extension (`tooling/vscode-wowui`)

为 `.wowui` 单文件组件提供：
1. **TextMate 语法高亮**（`@component`/`@namespace`/`@using`/`@import`/`@param`/`@if`/`@for`/`@switch` 指令、`<script>` C#、`<template>` PascalCase 自定义组件与 `<slot>` 绑定、`<style scoped lang="less" token="...">` LESS 与 Design Token 插值）；
2. **双模实时交互预览面板**（编辑器标题栏右上角一键 **Open Live Preview to the Side** / **Open Live Preview Below**，基于独立进程 `tooling/WowUI.PreviewHost`）：
   - **Live 运行态渲染与进程内 Roslyn 增量热编译（主模式）**：未保存的 `<script>` / `<template>` / `@param` / `.wowui.cs` 与零 `.csproj` 独立 `.wowui` 编辑直接经进程内 Roslyn 增量热编译进入可交互 `LIVE` 模式并跨重编保留 `Signal<T>` 状态（完整还原 AntDesign / ArcDesign / 鼠标、滚轮、键盘交互）；
   - **交互式 Props 控制面板**：工具栏 `Props (N · M*)` 一键展开右侧属性抽屉，实时编辑 `@param` 与 `Signal<T>`（布尔/枚举/数值/颜色/文本、搜索过滤、单项与全部 `↺ Reset`、点击属性名跳转源码行）；
   - **Hot Patch 亚 50ms 快路径**：修改 `<style>` 或静态文本/`class` 时原地热替换，保留运行态 Signal 计数与焦点状态；
   - **Static AST 零编译兜底**：项目未编译或存在编译错误时自动降级展示结构与样式，底部可点击诊断条直接跳转报错行；
   - **自适应分屏与独立关闭**：默认 `Auto Fit` 随拖动分栏实时自适应面板尺寸（85ms 防抖 `ResizeObserver`）、内置工具栏一键切换左右/上下分屏与独立关闭 `×`（同时提供 `wowui.openPreviewBelow` / `wowui.togglePreviewSplitLayout` / `wowui.closePreview` 命令），切换 `.wowui` 文件时保持用户已选分屏组；
   - **主题/视口/多场景/源码定位**：支持 `Auto (VS Code)` 跟随 IDE 明暗主题、Light / Dark / Compact / Dark+Compact 与主色切换、Auto Fit / Desktop / Laptop / Tablet / Mobile 视口、`[WowPreview]` 场景切换，以及 Inspect 盒模型悬停与点击跳转 `.wowui` 源码行列；
3. **LSP v2 增量智能感知**（直连 `src/WowUI.LanguageServer` 共享 Native AOT `wowui-lsp.exe --stdio`）：增量文档同步、实时诊断、补全、悬停、F12 跳转定义、查找引用、大纲树、语义着色与虚拟 C# `.g.cs` 投影；
4. **F12 DevTools 快捷入口**（命令面板执行 `WowUI: Open F12 DevTools Inspector`）。

## 基于 Bun 的测试与 `.vsix` 打包

本扩展零 `npm` 运行时依赖，可直接使用 **Bun** 执行端到端实测与 OPC 标准 `.vsix` 打包：

```powershell
# 1. 发布 Native AOT 语言服务器与构建 PreviewHost
dotnet publish src/WowUI.LanguageServer -c Release -r win-x64 -o artifacts/aot-lsp/win-x64 -warnaserror
dotnet build tooling/WowUI.PreviewHost/WowUI.PreviewHost.csproj -c Debug -warnaserror

# 2. 运行 Bun E2E 测试（含 LSP v2 与真实 PreviewHost 双模预览端到端测试）
Set-Location tooling/vscode-wowui
bun test

# 3. 打包标准 OPC .vsix 归档（默认自动递增三段式 SemVer Patch，如 wowui-vscode-0.4.220486000.vsix，不修改 package.json，已被 .gitignore 忽略）
bun run scripts/package-vsix.js

# 可选：内嵌 Native AOT wowui-lsp.exe（自动递增版本号会让 VS Code 解压到新版本目录，避免运行中 exe 的 Windows 文件锁）
bun run scripts/package-vsix.js --bundle-lsp ..\..\artifacts\aot-lsp\win-x64\wowui-lsp.exe

# 可选：打固定正式版（保留 package.json 原始版本或显式指定三段式版本号，用于发布）
bun run scripts/package-vsix.js --no-auto-version
bun run scripts/package-vsix.js --version 0.4.2
```

> 注：语法文件唯一真源为 `tooling/grammars/wowui.tmLanguage.json`，`syntaxes/wowui.tmLanguage.json` 必须与其保持字节一致（由 `bun test` 与 `dotnet test` 双重校验）。

---

# WowUI Visual Studio Extension (`tooling/vs-wowui`)

Visual Studio 2022 / 2026（`[17.0,19.0)` `amd64`）VSIX 扩展工程，与 VS Code 扩展共享：
1. `tooling/grammars/wowui.tmLanguage.json` 与 `wowui.language-configuration.json`（通过 `.pkgdef` 注册至 `TextMate\Repositories`）；
2. `src/WowUI.LanguageServer`（通过 MEF `ILanguageClient` `WowUiLanguageClient` 以 `--stdio` 启动打包在扩展内的 Native AOT `server\wowui-lsp.exe`，支持 LSP v2 增量同步、补全、悬停、跳转定义、查找引用、语义着色、文档大纲与虚拟 C# 投影）；
3. `tooling/WowUI.PreviewHost`（通过 MEF 四向可调分栏边距 `WowUiPreviewMarginProvider` / `Bottom` / `Left` / `Top` + 原生 WPF `WowUiPreviewControl` + `WowUiPreviewHostClient` 接入双模混合实时预览：真实运行态渲染、未保存 `<script>`/`<template>`/`@param` 进程内 Roslyn 增量热编译与跨重编信号状态保留、`HotReload` 亚 50ms 样式/静态模板原地补丁、编译报错时 Static AST 零编译兜底、交互式 `@param` & `Signal<T>` Props 控制面板、支持拖拽分隔条自由调整宽/高度与双击重置 50/50、左右分屏/上下分屏/互换视图一键切换并记忆布局、工具栏独立关闭 `×` 按钮且无需重开文件、Light/Dark/Compact 主题与视口/`[WowPreview]` 场景切换，以及零 PNG 重编码矢量 Inspect 盒模型点击跳转编辑器光标）。

## 一键构建与端到端实测（无需安装完整 VS IDE）

得益于 `Microsoft.VisualStudio.LanguageServer.Client`、`Microsoft.VisualStudio.Text.UI.Wpf` 与 `Microsoft.VSSDK.BuildTools 17.12.2069` NuGet 构建目标以及 `Directory.Build.props` / `Directory.Packages.props` 隔离配置，本机仅需 `.NET SDK` + `.NET Framework 4.7.2` 参考程序集 + MSVC C++ 生成工具即可直接产出并验证完整 `.vsix`：

```powershell
.\tooling\vs-wowui\build-vsix.ps1
```

该纯 ASCII PowerShell 5.1 脚本会自动执行全部 4 步：
1. 调用 `.\tooling\vs-wowui\stage-lsp.ps1` 以 `-warnaserror` 发布 0 IL 警告的 Native AOT `server\wowui-lsp.exe` 并执行 stdio 冒烟；
2. 以 `dotnet build WowUI.VisualStudio.csproj -c Release -p:DeployExtension=false --no-incremental -warnaserror` 编译 `net472` `WowUI.VisualStudio.dll` 并经 `Microsoft.VSSDK.BuildTools` 打包生成 `WowUI.VisualStudio.vsix`，输出副本至 `artifacts\vsix\WowUI.VisualStudio.vsix`；
3. 校验 OPC `.vsix` 全部必需条目、`[Content_Types].xml`、`extension.vsixmanifest` 与 `Grammars/` 语法文件字节一致性；
4. 解包 `.vsix` 至临时目录，在 .NET Framework 运行时直接加载 `WowUI.VisualStudio.dll`，校验 MEF `[Export]`（`WowUiLanguageClient` 与 `WowUiPreviewMarginProvider`），端到端实测：
   - `WowUiLanguageClient.ActivateAsync()` 真进程 LSP v2 往返；
   - `WowUiPreviewHostClient` 真进程双模预览往返（`ShowcaseApp.wowui` Live PNG 渲染、Inspect 命中定位 `.wowui` 行号、暗色主色切换、亚 50ms 样式热修与干净退出）。

## 在 Visual Studio IDE 中安装与调试

双击 `artifacts\vsix\WowUI.VisualStudio.vsix` 即可安装或**直接覆盖升级**到 Visual Studio 2022 / 2026（`amd64`），无需先卸载旧版：每次构建（无论是 `build-vsix.ps1`、`dotnet build` 还是 VS IDE 内编译）都会自动在中间清单中附加单调递增的第 4 段修订号（如 `0.3.1.219781151`，基于 UTC 2020-01-01 起的秒数，且不修改仓库跟踪的 `source.extension.vsixmanifest`），从而让 `VSIXInstaller` 自动识别为更新版本并原地替换旧版。

如需打包固定正式版本号（不含第 4 段自动修订号，例如发布到 Marketplace），可传入 `-NoAutoRevision` 或显式 `-VsixVersion`：

```powershell
.\tooling\vs-wowui\build-vsix.ps1 -NoAutoRevision
.\tooling\vs-wowui\build-vsix.ps1 -VsixVersion 0.4.2
```

打开任意 `.wowui` 文件后，点击编辑器右侧顶部精简 **Preview** 栏（或快捷 **左右分屏** / **上下分屏** 图标，右键可直选四向停靠）即可展开实时交互分栏预览；拖动分隔条即可无抖动调整宽度或高度（双击分隔条重置 50/50），点击预览工具栏右上角的 **左右分屏 / 上下分屏 / 互换视图 / 关闭 (`×`)** 按钮可随时切换布局或独立关闭预览并归还编辑器焦点。`tooling/vs-wowui/server/`、`preview/`、`bin/`、`obj/` 均已由 `.gitignore` 忽略不入库。
