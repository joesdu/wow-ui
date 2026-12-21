# WowUI 从入门到精通：中文实战教程

欢迎来到 **WowUI** 官方风格实战教程。本系列面向**初次接触 WowUI 的 .NET 开发者**，基于仓库当前实际实现（`0.2.0-beta.1`，`.NET 11` / `C# 15 preview`），带你从零准备环境、安装 NuGet 包开始，亲手构建并演进一个贯穿全系列的桌面应用 **`NoteDesk`（笔记任务工作台）**，逐步掌握 `.wowui` 组件编写、桌面 APP 宿主、响应式与 MVVM、Design Token 换肤、全系组件库组合、复杂 UI 布局，以及调试、热重载与 Native AOT 发布。

> [!NOTE]
> 本系列所有包名、命名空间、API、诊断代码与命令均以当前仓库 `src/`、`samples/` 与 `build/` 的实际实现为准。当前版本 **`0.2.0-beta.1`** 支持直接通过官方模板包（`dotnet new install WowUI.Templates::0.2.0-beta.1`）、BaGetter 预发布源、本地打包源（`artifacts/nupkgs/`）或仓库内项目引用安装；第 02 章会手把手带你跑通完整环境。

---

## 系列目录

| 章节 | 文档 | 阶段 | 你将完成什么 |
| :--- | :--- | :--- | :--- |
| **目录** | [README.md](README.md) | 导航 | 了解系列结构、学习路径与贯穿示例演进 |
| **第 01 章** | [认识 WowUI 与核心设计思路](01-overview-and-architecture.md) | 入门 · 认知 | 理解 WowUI 的五项架构决策、分层模型、33 个 NuGet 包的完整地图与选型规则 |
| **第 02 章** | [开发环境准备与包安装](02-environment-and-packages.md) | 入门 · 起步 | 检查 SDK / Vulkan / MSVC；通过本地 NuGet 源或 `ProjectReference` 安装包；跑通环境自检项目 |
| **第 03 章** | [编写第一个 `.wowui` 组件](03-first-wowui-component.md) | 入门 · 核心 | 创建 `NoteDesk` 工程并编写 `QuickNoteCard.wowui`；逐行理解 `@component`、响应式状态、`return (...)` 与 Token-CSS |
| **第 04 章** | [创建并运行第一个桌面 APP](04-first-desktop-app.md) | 入门 · 实战 | 把第 03 章的组件挂载进原生 GPU 窗口；串起帧管线、鼠标交互、按需渲染、主题切换与 `--headless` 自检 |
| **第 05 章** | [`.wowui` 组件语法进阶与双向互操作](05-wowui-syntax-and-interop.md) | 进阶 · 组件 | 掌握 `.wowui.cs` 代码后置、相对路径 `@import`（`.wowui`/`.css`/`.less`/`.svg`）、`<slot>`、控制流、`bind:value`、`style:*` 快车道、14 类事件及纯 C# 双向互操作 |
| **第 06 章** | [响应式内核、MVVM 与流式编程](06-reactivity-mvvm-and-async.md) | 进阶 · 状态 | 使用 `Signal`/`Computed`/`Effect`/`Batch`、`WowUI.Reactive.R3`（首选）/ `Rx` 适配与 `CommunityToolkit.Mvvm` 重构出 `NoteDeskViewModel` |
| **第 07 章** | [Design Token、Token-CSS 与动效换肤](07-design-tokens-styling-and-motion.md) | 进阶 · 视觉 | 理解 AntD 三层派生 Token、自定义 `[DesignToken]` 生成 `*TokenPatch`、LESS 预处理器、作用域隔离、`ThemeSwitchCoordinator` 与动画降级 |
| **第 08 章** | [各类组件库选型、使用与组合实战](08-component-libraries-and-composition.md) | 精通 · 生态 | 系统认识仓库 8 大 UI/图标包（`AntDesign`、`Lucide.Icons`、`Charts`、`X`、`ArcDesign`、`Mobile`、`Web3`、`Controls`），并通过 `NoteDesk` 组合实例完成选型与装配 |
| **第 09 章** | [UI 布局从基础到精通](09-ui-layout-basics-to-mastery.md) | 精通 · 布局 | 掌握默认 `flex-direction: column` 与 `border-box` 心智模型、Flexbox、AntD 布局组件、CSS Grid、定位与滚动，并完成 `NoteDesk` 四阶段布局重构 |
| **第 10 章** | [调试、热重载、测试、跨平台与 Native AOT 发布](10-devtools-hotreload-aot-and-crossplatform.md) | 精通 · 工程 | 使用 LSP / VS Code / VS 实时预览、Debug 双路径热重载、F12 DevTools、无 GPU 单元测试、六端构建与 `win-x64` Native AOT 发布 |

---

## 推荐学习路径

### 路线 A：快速跑通第一个桌面应用（约 30 分钟）

`第 01 章` → `第 02 章` → `第 03 章` → `第 04 章`

完成时你将拥有：一个引用 WowUI 包、包含自定义 `.wowui` 组件、可在原生 Vulkan 窗口（或 `--headless` 模式）运行的桌面应用。

### 路线 B：日常业务界面开发（再加 1～2 小时）

在路线 A 基础上继续：`第 05 章` → `第 06 章` → `第 07 章` → `第 08 章` → `第 09 章`

完成时你将掌握：多组件拆分、外部样式/SVG 导入、R3/MVVM 数据流、自定义 Design Token 与换肤、Ant Design / Lucide / Charts / X / ArcDesign 组件组合，以及从卡片到复杂工作台的布局设计。

### 路线 C：工程化落地与发布（精通）

按顺序完成全部 `第 01 章` ～ `第 10 章`，掌握热重载、F12 盒模型审查、无 GPU 自动化测试、跨平台构建约束以及零警告 Native AOT 打包。

---

## 贯穿全系列的示例项目：`NoteDesk`

为了让你每读一章都能在上一章的成果上自然演进，本教程围绕 **`NoteDesk`（笔记任务工作台）** 逐步展开：

```mermaid
flowchart LR
    C2["第 02 章: 环境自检工程\n(安装本地 NuGet 包)"] --> C3["第 03 章: QuickNoteCard.wowui\n(第一个 .wowui 组件)"]
    C3 --> C4["第 04 章: NoteDesk.Desktop\n(原生 GPU 窗口运行组件)"]
    C4 --> C5["第 05 章: NotePanel + SVG + CSS\n(多文件拆分与纯 C# 互操作)"]
    C5 --> C6["第 06 章: NoteDeskViewModel\n(R3 + MVVM + 异步命令)"]
    C6 --> C7["第 07 章: NoteBadgeToken\n(自定义 Token 与深浅换肤)"]
    C7 --> C8["第 08 章: 组件库组合工作台\n(AntD + Lucide + Charts + X)"]
    C8 --> C9["第 09 章: 四阶段布局重构\n(标题栏 + 侧栏 + Grid + 角标)"]
    C9 --> C10["第 10 章: 热重载 + F12 + AOT\n(生产级工程闭环)"]
```

教程中 `NoteDesk` 的核心文件已在仓库外的独立验证工程中基于 `artifacts/nupkgs/` 以 `-warnaserror` 编译并通过运行验证。你也可以随时打开仓库里的 [samples/](../../samples) 对照官方演示：

- `samples/WowUI.Demo.Desktop`：基础桌面性能实验室与 F12 DevTools 演示。
- `samples/WowUI.Demo.Gallery`：Ant Design v5/v6 全量 70 组件 + Lucide 图标 + 无边框标题栏 + 实时主题编辑器画廊。
- `samples/WowUI.Demo.ArcGallery`：WowUI.ArcDesign 276 组件与 OKLCH / Compact 主题画廊。
- `samples/WowUI.Demo.HotReload`：Debug 双路径热重载演示。
- `samples/WowUI.Demo.Shared/Interop/`：C+D `@component`、`.wowui.cs`、`.svg` 导入与纯 C# 双向互操作参考集合。
- `samples/WowUI.Demo.Mobile` / `samples/WowUI.Demo.Browser`：移动端与 WebAssembly 独立演示。

---

## 与仓库现有参考文档的关系

本教程侧重**循序渐进的动手实践**；当你需要查询完整 API 清单、语法细节或规范说明时，可配合以下文档查阅：

- [docs/GETTING_STARTED.md](../GETTING_STARTED.md)：速查版上手指南。
- [docs/WOWUI_SYNTAX.md](../WOWUI_SYNTAX.md)：`.wowui` 完整语法规范与 `WOW001`–`WOW031` 诊断表。
- [docs/COMPONENTS.md](../COMPONENTS.md)：70 个 Ant Design 组件与 57 组 `[DesignToken]` 总目录。
- [docs/LUCIDE_ICONS.md](../LUCIDE_ICONS.md)：Lucide `v1.94.0`（2,199 图标 + 325 别名）专题文档。
- [docs/ARCHITECTURE.md](../ARCHITECTURE.md)：规范版架构设计文档。
- [docs/CROSS_PLATFORM.md](../CROSS_PLATFORM.md)：六端构建细则与诚实验证边界。
- [docs/BENCHMARKS_AND_AOT.md](../BENCHMARKS_AND_AOT.md)：性能微基准、零分配回归与 AOT 预算。
- [docs/VERSIONING.md](../VERSIONING.md)：SemVer 2.0 版本策略与包分层约定。
- [docs/ROADMAP.md](../ROADMAP.md)：唯一执行计划与里程碑状态。

---

准备好了吗？让我们从 [第 01 章：认识 WowUI 与核心设计思路](01-overview-and-architecture.md) 开始。
