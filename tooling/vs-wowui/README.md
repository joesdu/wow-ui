# WowUI Visual Studio Extension (`tooling/vs-wowui`)

Visual Studio 2022 / 2026（`[17.0,19.0)` `amd64`）VSIX 扩展工程，与 VS Code 扩展共享：
1. `tooling/grammars/wowui.tmLanguage.json` 与 `wowui.language-configuration.json`（通过 `.pkgdef` 注册至 `TextMate\Repositories`）；
2. `src/WowUI.LanguageServer`（通过 MEF `ILanguageClient` `WowUiLanguageClient` 以 `--stdio` 启动打包在扩展内的 Native AOT `server\wowui-lsp.exe`，支持 LSP v2 增量同步、补全、悬停、跳转定义、查找引用、语义着色、文档大纲与虚拟 C# 投影）；
3. `tooling/WowUI.PreviewHost`（通过 MEF 四向可调分栏边距 `WowUiPreviewMarginProvider` / `Bottom` / `Left` / `Top` + 原生 WPF `WowUiPreviewControl` + `WowUiPreviewHostClient` 接入双模混合实时预览：真实运行态渲染、`HotReload` 亚 50ms 样式/静态模板原地补丁、编译报错时 Static AST 零编译兜底、支持拖拽分隔条自由调整宽/高度与双击重置 50/50、左右分屏/上下分屏/互换视图一键切换并记忆布局、工具栏独立关闭 `×` 按钮且无需重开文件、Light/Dark/Compact 主题与视口/`[WowPreview]` 场景切换，以及 Inspect 盒模型点击跳转编辑器光标）。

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
.\tooling\vs-wowui\build-vsix.ps1 -VsixVersion 0.3.2
```

打开任意 `.wowui` 文件后，点击编辑器右侧顶部精简 **Preview** 栏（或快捷 **左右分屏** / **上下分屏** 图标，右键可直选四向停靠）即可展开实时交互分栏预览；拖动分隔条即可无抖动调整宽度或高度（双击分隔条重置 50/50），点击预览工具栏右上角的 **左右分屏 / 上下分屏 / 互换视图 / 关闭 (`×`)** 按钮可随时切换布局或独立关闭预览并归还编辑器焦点。`tooling/vs-wowui/server/`、`preview/`、`bin/`、`obj/` 均已由 `.gitignore` 忽略不入库。
