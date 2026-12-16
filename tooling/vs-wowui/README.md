# WowUI Visual Studio Extension (`tooling/vs-wowui`)

Visual Studio 2022 / 2026 VSIX 扩展脚手架，与 VS Code 扩展共享：
1. `tooling/grammars/wowui.tmLanguage.json` 与 `wowui.language-configuration.json`（通过 `.pkgdef` 注册至 `TextMate\Repositories`）；
2. `src/WowUI.LanguageServer`（通过 `ILanguageClient` 以 `--stdio` 启动 Native AOT `wowui-lsp.exe`）。

## 构建说明
因 VSIX 项目依赖 Visual Studio SDK（`net472` + `Microsoft.VSSDK.BuildTools`），未默认加入 `WowUI.slnx` 命令行构建，以便无 VS SDK 环境正常编译核心框架。在安装「Visual Studio 扩展开发」工作负载的 Visual Studio 中直接打开 `WowUI.VisualStudio.csproj` 即可构建和 F5 调试（并将发布好的 `wowui-lsp.exe` 放入输出目录 `server/` 子目录）。
