# WowUI VS Code Extension (`tooling/vscode-wowui`)

为 `.wowui` 单文件组件提供：
1. **TextMate 语法高亮**（`@namespace`/`@param`/`@if`/`@for` 指令、`<script>` C# 15、`<template>` JSX 绑定与 `<style scoped token="...">` 嵌套 Token-CSS）；
2. **实时诊断、自动补全与悬停文档**（直连 `src/WowUI.LanguageServer` 共享 Native AOT LSP 服务）；
3. **F12 DevTools 快捷入口**（命令面板执行 `WowUI: Open F12 DevTools Inspector`）。

## 本地开发调试
- 本扩展采用零 `npm` 依赖实现，直接用 VS Code 打开 `tooling/vscode-wowui` 目录并按 **F5** 即可启动 Extension Development Host；
- 推荐先发布 Native AOT 版语言服务器以获得 < 20ms 冷启动：
  ```powershell
  dotnet publish src/WowUI.LanguageServer -c Release
  ```
  然后在 VS Code 设置 `wowui.lsp.serverPath` 指向生成的 `wowui-lsp.exe`。
