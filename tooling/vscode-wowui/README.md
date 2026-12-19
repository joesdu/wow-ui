# WowUI VS Code Extension (`tooling/vscode-wowui`)

为 `.wowui` 单文件组件提供：
1. **TextMate 语法高亮**（`@component`/`@namespace`/`@using`/`@import`/`@param`/`@if`/`@for`/`@switch` 指令、`<script>` C#、`<template>` PascalCase 自定义组件与 `<slot>` 绑定、`<style scoped lang="less" token="...">` LESS 与 Design Token 插值）；
2. **双模实时交互预览面板**（编辑器标题栏右上角一键 **Open Live Preview to the Side** / **Open Live Preview Below**，基于独立进程 `tooling/WowUI.PreviewHost`）：
   - **Live 运行态渲染（主模式）**：增量构建并在影子拷贝可卸载 `AssemblyLoadContext` 中真实运行组件（完整还原 AntDesign / ArcDesign / `.wowui.cs` / Signal 响应与鼠标、滚轮、键盘交互）；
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

# 3. 打包标准 OPC .vsix 归档（默认自动递增三段式 SemVer Patch，如 wowui-vscode-0.3.219781600.vsix，不修改 package.json，已被 .gitignore 忽略）
bun run scripts/package-vsix.js

# 可选：内嵌 Native AOT wowui-lsp.exe（自动递增版本号会让 VS Code 解压到新版本目录，避免运行中 exe 的 Windows 文件锁）
bun run scripts/package-vsix.js --bundle-lsp ..\..\artifacts\aot-lsp\win-x64\wowui-lsp.exe

# 可选：打固定正式版（保留 package.json 原始版本或显式指定三段式版本号，用于发布）
bun run scripts/package-vsix.js --no-auto-version
bun run scripts/package-vsix.js --version 0.3.2
```

> 注：语法文件唯一真源为 `tooling/grammars/wowui.tmLanguage.json`，`syntaxes/wowui.tmLanguage.json` 必须与其保持字节一致（由 `bun test` 与 `dotnet test` 双重校验）。
