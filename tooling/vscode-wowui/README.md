# WowUI VS Code Extension (`tooling/vscode-wowui`)

为 `.wowui` 单文件组件提供：
1. **TextMate 语法高亮**（`@namespace`/`@using`/`@import`/`@param`/`@if`/`@for`/`@switch` 指令、`<script>` C#、`<template>` PascalCase 自定义组件与 `<slot>` 绑定、`<style scoped lang="less" token="...">` LESS 与 Design Token 插值）；
2. **LSP v2 增量智能感知**（直连 `src/WowUI.LanguageServer` 共享 Native AOT `wowui-lsp.exe --stdio`）：
   - 增量文档同步（`textDocumentSync: 2`，精确 UTF-16 范围变更）；
   - 实时诊断（`WOW001`~`WOW016` 及 LESS 诊断）；
   - 编译器元数据驱动补全（全量 59 项 CSS 属性与枚举值、按 `<style token="X">` 作用域过滤的全部 25 组 Design Token、LESS `@var`/`.mixin()`、`@param`/`<script>` 符号、工作区自定义组件及其 `@param` 属性）；
   - Go-to-Definition 跳转定义（跨文件跳转至目标 `.wowui` 组件与 `@param`、文件内 `<script>` 成员与 LESS `@var`/`.mixin()`）；
   - DocumentSymbol 层级大纲树与富 Markdown 悬停文档；
   - 虚拟 C# 投影预览命令（`WowUI: Show Virtual Projected C# (.g.cs)`，`wowui/projectedDocument`）；
3. **F12 DevTools 快捷入口**（命令面板执行 `WowUI: Open F12 DevTools Inspector`）。

## 基于 Bun 的测试与 `.vsix` 打包

本扩展零 `npm` 运行时依赖，可直接使用 **Bun**（无需 Node.js）执行端到端实测与 OPC 标准 `.vsix` 打包：

```powershell
# 1. 发布 Native AOT 语言服务器（0 IL 警告）
dotnet publish src/WowUI.LanguageServer -c Release -r win-x64 -o artifacts/aot-lsp/win-x64 -warnaserror

# 2. 运行 Bun E2E 测试（启动真实 Native AOT wowui-lsp.exe --stdio 覆盖全清单）
Set-Location tooling/vscode-wowui
bun test

# 3. 打包标准 OPC .vsix 归档（输出 wowui-vscode-0.1.0.vsix，已被 .gitignore 忽略）
bun run scripts/package-vsix.js
```

> 注：语法文件唯一真源为 `tooling/grammars/wowui.tmLanguage.json`，`syntaxes/wowui.tmLanguage.json` 必须与其保持字节一致（由 `bun test` 与 `dotnet test` 双重校验）。
