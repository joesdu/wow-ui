# WowUI Visual Studio Extension (`tooling/vs-wowui`)

Visual Studio 2022 / 2026（`[17.0,19.0)` `amd64`）VSIX 扩展工程，与 VS Code 扩展共享：
1. `tooling/grammars/wowui.tmLanguage.json` 与 `wowui.language-configuration.json`（通过 `.pkgdef` 注册至 `TextMate\Repositories`）；
2. `src/WowUI.LanguageServer`（通过 MEF `ILanguageClient` `WowUiLanguageClient` 以 `--stdio` 启动打包在扩展内的 Native AOT `server\wowui-lsp.exe`，支持 LSP v2 增量同步、补全、悬停、跳转定义、文档大纲与虚拟 C# 投影）。

## 一键构建与端到端实测（无需安装完整 VS IDE）

得益于 `Microsoft.VisualStudio.LanguageServer.Client` 与 `Microsoft.VSSDK.BuildTools 17.12.2069` NuGet 构建目标以及 `Directory.Build.props` / `Directory.Packages.props` 隔离配置，本机仅需 `.NET SDK` + `.NET Framework 4.7.2` 参考程序集 + MSVC C++ 生成工具即可直接产出并验证完整 `.vsix`：

```powershell
.\tooling\vs-wowui\build-vsix.ps1
```

该纯 ASCII PowerShell 5.1 脚本会自动执行全部 4 步：
1. 调用 `.\tooling\vs-wowui\stage-lsp.ps1` 以 `-warnaserror` 发布 0 IL 警告的 Native AOT `server\wowui-lsp.exe`（约 3.86 MB）并执行 stdio 冒烟；
2. 以 `dotnet build WowUI.VisualStudio.csproj -c Release -p:DeployExtension=false --no-incremental -warnaserror` 编译 `net472` `WowUI.VisualStudio.dll` 并经 `Microsoft.VSSDK.BuildTools` 打包生成 `WowUI.VisualStudio.vsix`（约 1.68 MB），输出副本至 `artifacts\vsix\WowUI.VisualStudio.vsix`；
3. 校验 OPC `.vsix` 全部 9 个必需条目、`[Content_Types].xml`、`extension.vsixmanifest` 与 `Grammars/` 语法文件字节一致性；
4. 解包 `.vsix` 至临时目录，在 .NET Framework 运行时直接加载 `WowUI.VisualStudio.dll`，校验 MEF `[Export]`/`[ContentType]`/`[FileExtension(".wowui")]`，调用 `WowUiLanguageClient.ActivateAsync()` 真实拉起 VSIX 内嵌的 `server\wowui-lsp.exe`，端到端验证 `initialize`（`textDocumentSync: 2`）、`didOpen`（`WOW011`）、`completion`（`ColorPrimary`）、`wowui/projectedDocument`（`VsixSmoke.wowui.g.cs` + `mappings`）以及 `shutdown`/`exit` 进程清理。

## 在 Visual Studio IDE 中安装与调试

双击 `artifacts\vsix\WowUI.VisualStudio.vsix` 即可安装到 Visual Studio 2022 / 2026（`amd64`）；在安装了「Visual Studio 扩展开发」工作负载的 VS IDE 中打开 `WowUI.VisualStudio.csproj` 也可直接按 F5 启动实验实例调试。`tooling/vs-wowui/server/`、`bin/`、`obj/` 均已由 `.gitignore` 忽略不入库。
