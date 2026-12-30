# IDE 插件、LSP v2 与进程内 Roslyn 实时设计器

WowUI 为 **Visual Studio 2022 / 2026**（`v{{VS_VSIX_VERSION}}`）与 **VS Code (`^1.95.0`)**（`v{{VSCODE_VSIX_VERSION}}`）提供共享核心的官方 IDE 工具链：

- **统一 TextMate 语法真源**：`tooling/grammars/wowui.tmLanguage.json` 与 `wowui.language-configuration.json` 同步驱动双 IDE 高亮与括号匹配。
- **Native AOT 语言服务器（`wowui-lsp` `v{{VSCODE_VSIX_VERSION}}`）**：`{{LSP_AOT_MB}} MB` 零 IL 警告独立二进制（`initialize` 中位往返 `{{LSP_RTT_MS}} ms`），支持 LSP v2 增量同步、Design Token / 135 项 CSS 属性补全、跨文件 C# ↔ `.wowui` 双向互操作、自动 `@using` 导入、三模式格式化与 F2 跨区重命名。
- **双模交互式实时设计器（`WowUI.PreviewHost`）**：集成**进程内有状态 Roslyn 增量热编译器**（未保存的 `<script>` / `<template>` / `@param` / 零 `.csproj` 独立 `.wowui` ~243ms 内存直编进入可交互 `LIVE` 模式并保留信号状态）+ 交互式 **`Props (N · M*)` 控制抽屉** + 亚 50ms 样式热修补 + 编译报错 Static AST 兜底 + 零 PNG 四层矢量盒模型点击跳转源码。
- **官方下载**：每次发版 CI 自动编译并上传至 [GitHub Releases](https://github.com/joesdu/wow-ui/releases)（含 `SHA256SUMS.txt` 校验文件）。
