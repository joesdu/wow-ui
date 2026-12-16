# WowUI Visual Studio Extension (`tooling/vs-wowui`)

Visual Studio 2022 / 2026 VSIX 扩展工程，与 VS Code 扩展共享：
1. `tooling/grammars/wowui.tmLanguage.json` 与 `wowui.language-configuration.json`（通过 `.pkgdef` 注册至 `TextMate\Repositories`）；
2. `src/WowUI.LanguageServer`（通过 `ILanguageClient` 以 `--stdio` 启动 Native AOT `server\wowui-lsp.exe`，支持 LSP v2 增量同步、补全、悬停、跳转定义、文档大纲与虚拟 C# 投影）。

## 第一步：暂存 Native AOT `wowui-lsp.exe`（本机可执行）

运行以下纯 ASCII PowerShell 5.1 脚本，将以 `-warnaserror` 发布 0 IL 警告的 Native AOT `wowui-lsp.exe` 到 `tooling/vs-wowui/server/` 并执行实时 stdio LSP v2 冒烟校验：

```powershell
.\tooling\vs-wowui\stage-lsp.ps1
```

`WowUI.VisualStudio.csproj` 已配置条件 `<Content Include="server\wowui-lsp.exe" Condition="Exists('server\wowui-lsp.exe')">`，构建 VSIX 时会自动将 `server\wowui-lsp.exe` 打包进 `.vsix` 供 `WowUiLanguageClient` 启动。`tooling/vs-wowui/server/` 已由本地 `.gitignore` 忽略，不会被提交至仓库。

## 第二步：构建 VSIX（需 Visual Studio 扩展开发工作负载）

因 VSIX 打包依赖 **Visual Studio 扩展开发工作负载**（`net472` 参考程序集 + `Microsoft.VSSDK.BuildTools`），本工程未默认加入 `WowUI.slnx` 命令行构建，以便无 VS SDK 的环境正常编译核心框架。在安装了「Visual Studio 扩展开发」工作负载的 Visual Studio 中先执行 `stage-lsp.ps1`，再打开 `WowUI.VisualStudio.csproj` 即可构建 `.vsix` 并按 F5 调试。
