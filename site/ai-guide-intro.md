# 用 AI 构建 WowUI 应用（AI-First 开发指南）

WowUI 天生面向 **确定性编译期检查 + 零反射 Native AOT + 无头自动化验证**，非常契合 AI 编程助手（Antigravity、Claude Code、Codex、Cursor、GitHub Copilot）协同开发。

> [!TIP]
> 你可以直接将本站根目录的 [llms.txt](https://joesdu.github.io/wow-ui/llms.txt) 或全量上下文 [llms-full.txt](https://joesdu.github.io/wow-ui/llms-full.txt) 提供给你的 AI 助手，让它在几秒内准确掌握 `.wowui` 语法、{{PACKAGE_COUNT}} 个 NuGet 包分层、Design Token、布局心智模型与验证命令。

## 1. 给 AI 助手的快捷上下文入口

| 资源 | 路径 / 链接 | 适用场景 |
| :--- | :--- | :--- |
| **结构化 AI 索引** | [/llms.txt](https://joesdu.github.io/wow-ui/llms.txt) | 轻量级目录索引：快速定位语法、组件、宿主与命令行入口 |
| **全量文档上下文** | [/llms-full.txt](https://joesdu.github.io/wow-ui/llms-full.txt) | 一次注入完整核心规范：适合大上下文模型或离线文档检索 |
| **仓库代理约束** | `AGENTS.md` | 贡献 WowUI 源码时的构建验收、AOT 规则与原生互操作安全约束 |

## 2. AI 编写 WowUI 代码的 6 条黄金守则

1. **优先使用 C+D `@component` 语法**：通过 `@component Name(Params) { ... return (...); }` 与 `<style scoped lang="less" token="AliasToken">` 编写页面，逻辑复杂时拆至同名 `.wowui.cs` `partial class`。
2. **记住默认布局心智模型**：WowUI 默认 `box-sizing: border-box`，容器默认弹性纵向排布（`flex-direction: column`），禁止使用浏览器历史属性 `float` / `table-layout`。
3. **严格保持零反射 Native AOT 兼容**：禁用 `GetType().GetProperty`、`Activator.CreateInstance`、`Reflection.Emit`、`dynamic`；JSON 使用 `System.Text.Json` 源生成上下文；样式与绑定均依赖编译期源生成。
4. **一站式宿主接入**：跨平台共享类库仅需安装单包 `WowUI`；桌面应用使用 `WowUIDesktopApplication.CreateBuilder(args)`（或体积敏感场景用 `CreateSlimBuilder(args)`），链式调用 `.UseAntDesign()` / `.UseArcDesign()` / `.UseRouter(...)` / `.UseR3()` / `.UseDeveloperTools()`（按需渲染引擎可调用 `.UseImpeller()` 或 `.UseSkiaWasm()`）。
5. **用无头模式与视觉截屏闭环验证**：所有单元测试无需 GPU；桌面演示支持 `--headless`、`--smoke-test 45` 与 `--screenshot <path.bmp>`，让 AI 能直接执行并核验渲染结果。
6. **避免手写 `<AdditionalFiles>`**：引用任意 `WowUI` / `WowUI.*` 包均会自动传递 `WowUI.Compiler` 与 `buildTransitive/WowUI.Compiler.props`；开发工具包 `WowUI.Desktop.DevTools` / `WowUI.Mobile.DevTools` 无需写 `Condition`，Release 构建与发布自动剥离至 0 个开发期 DLL。

## 3. 快速提示词模板

```text
请使用 WowUI（.NET 11 / C# 15 / Native AOT 零反射，v{{WOWUI_VERSION}}）创建一个名为 SettingsView.wowui 的设置页组件：
- 采用 C+D @component 语法与 <style scoped lang="less" token="AliasToken">
- 使用 WowUI.AntDesign（AntCard、AntSwitch、AntSelect、AntButton）与 WowUI.Reactive.Signal<T>
- 所有颜色与间距使用 {token.*}，支持 Light / Dark / Compact 零分配换肤
- 不使用任何运行时反射或动态代码
```

---

## 4. 仓库内置工程规范（AGENTS.md 原文参考）

以下为 WowUI 仓库根目录 `AGENTS.md` 的完整工程约束与验证清单，供在仓库内协作或二次开发时参考：
