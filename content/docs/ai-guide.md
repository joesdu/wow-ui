# 用 AI 构建 WowUI 应用（AI-First 开发指南）

WowUI 天生面向 **确定性编译期检查 + 零反射 Native AOT + 无头自动化验证**，非常契合 AI 编程助手（Antigravity、Claude Code、Codex、Cursor、GitHub Copilot）协同开发。

> [!TIP]
> 你可以直接将本站根目录的 [llms.txt](https://joesdu.github.io/wow-ui/llms.txt) 或全量上下文 [llms-full.txt](https://joesdu.github.io/wow-ui/llms-full.txt) 提供给你的 AI 助手，让它在几秒内准确掌握 `.wowui` 语法、39 个 NuGet 包分层、Design Token、布局心智模型与验证命令。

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
请使用 WowUI（.NET 11 / C# 15 / Native AOT 零反射，v0.2.2）创建一个名为 SettingsView.wowui 的设置页组件：
- 采用 C+D @component 语法与 <style scoped lang="less" token="AliasToken">
- 使用 WowUI.AntDesign（AntCard、AntSwitch、AntSelect、AntButton）与 WowUI.Reactive.Signal<T>
- 所有颜色与间距使用 {token.*}，支持 Light / Dark / Compact 零分配换肤
- 不使用任何运行时反射或动态代码
```

---

## 4. 仓库内置工程规范（AGENTS.md 原文参考）

以下为 WowUI 仓库根目录 `AGENTS.md` 的完整工程约束与验证清单，供在仓库内协作或二次开发时参考：
# AGENTS.md — WowUI 代理工作约束

本文件约束所有在本仓库工作的 AI 代理（以及人类贡献者）。开始任何工作前必须完整阅读。

---

## 0. 最高优先级约束（用户自定义，任何情况下不得违反）

### 0.1 禁止将作者署名写入 git 提交记录

任何代理**不得**以任何形式把作者署名写入 git 提交记录。具体包括但不限于：

- 提交信息中不得出现署名尾注：`Co-authored-by:`、`Signed-off-by:`、`Authored-by:`、`Author:`、`Generated-by:`、`Assisted-by:`、`Created-by:`、`Written-by:` 等。
- 提交信息中不得出现「由某工具/代理/模型生成」类说明，例如 `Generated with ...`、`Created by <代理名>`、`🤖 ...` 及任何代理、模型、工具的名称或链接作为署名。
- 不得使用 `git commit --author`、`--signoff` / `-s`。
- 不得修改 `git config user.name` / `user.email`（任何作用域），不得通过 `GIT_AUTHOR_*` / `GIT_COMMITTER_*` 环境变量覆盖身份。提交一律使用用户现有的 git 配置。
- 同样适用于标签信息（`git tag -m`）与 `git notes`。
- 不得使用 `--no-verify` 跳过钩子，不得修改、删除或停用 `.githooks/commit-msg` 来绕过本规则。

仓库通过 `.githooks/commit-msg` 自动拦截违规提交信息。新克隆的仓库需执行一次：

```powershell
git config core.hooksPath .githooks
```

### 0.2 其他 git 操作约束

- 仅在用户明确要求时才创建提交。
- 未经用户明确要求，不得 `push`、`force push`、`rebase` 已有历史、`reset --hard`、删除分支或修改远程配置。
- 提交信息格式：`<type>(<scope>): <摘要> [任务编号]`，例如 `feat(layout): 实现 flex-wrap [M3-02]`。`type` 取 `feat` / `fix` / `refactor` / `test` / `docs` / `build` / `chore` / `perf`。

---

## 1. 项目速览

WowUI 是基于 **.NET 11 / C# 预览语言版本** 的原生 GPU 声明式 UI 框架：

- `.wowui` 单文件组件（类 React 模板 + C# 脚本 + 基于 Design Token 的 CSS），由 Roslyn 增量源生成器编译。
- 对标 Ant Design 的三层 Design Token + CSS-in-C# 样式系统。
- 细粒度 Signal 响应式内核，兼容 MVVM、R3、Rx.NET。
- 纯 C# 布局引擎；原生端通过 **Avalonia.NImpeller（Flutter Impeller）** 渲染，WebAssembly 端采用 **Skwasm / SkiaSharp**（`D-01`，保留 `WebGpuRenderBackend` 二进制兼容，桌面 AOT 严禁引用 `SkiaSharp`）。
- 目标平台：Windows、macOS、Linux、Android、iOS、WebAssembly；Native AOT 优先。

关键文档：

| 文档 | 作用 |
| :--- | :--- |
| [docs/ROADMAP.md](docs/ROADMAP.md) | **唯一执行计划**：任务顺序、状态、验收标准、技术债、待决策事项 |
| [docs/ARCHITECTURE.md](docs/ARCHITECTURE.md) | 设计原理与架构（规范版本） |
| [README.md](README.md) | 快速开始 |

> 仓库根目录的 `wowui_architecture_design.md` 是用户保存的早期版本，**不要修改**；以 `docs/ARCHITECTURE.md` 为准。

---

## 2. 工作流程（必须遵守）

1. 开始前阅读 `docs/ROADMAP.md`，找到「下一个任务」。除非用户另有指示，只做这一个任务。
2. 不顺手扩大范围。发现的其他问题记录到 ROADMAP 的技术债表或新任务中，而不是直接修改。
3. 任务过大时，先在 ROADMAP 中拆分子任务，再实现。
4. 涉及「待决策」项（`D-xx`）或存在多个合理方案时，先询问用户，不擅自决定。
5. 完成任务后：
   - 在 ROADMAP 中将任务标记为 `[x]`，追加完成日期与验证证据；更新「下一个任务」指针。
   - 若设计发生变化，同步更新 `docs/ARCHITECTURE.md`。
6. 如实报告：未运行的验证不得声称已通过；无法在本机验证的平台（macOS、iOS 等）明确标注「未验证」。

---

## 3. 构建与验证（完成定义）

在仓库根目录 `G:\wow-ui` 执行：

**标准验收入口：`build/verify.ps1`**。执行顺序为：完整重建（警告视为错误）→ 单元测试 → 无头演示；`-Gpu` 追加 GPU 冒烟测试，`-Aot` 追加 Native AOT 发布与产物冒烟测试。任一步失败即停止，并返回退出码 1。

```powershell
.\build\verify.ps1                                              # 每个任务完成前必须通过
.\build\verify.ps1 -Gpu -Screenshot artifacts\verify\gpu.bmp   # 涉及渲染/平台/窗口/布局/样式时
.\build\verify.ps1 -Gpu -Aot                                   # 涉及原生互操作/序列化/泛型/新依赖时
```

需要单独执行某一步时，可使用以下命令：

```powershell
dotnet build WowUI.slnx                       # 必须 0 错误 0 警告（增量构建不会重报已编译项目的警告，以 verify.ps1 结果为准）
dotnet test WowUI.slnx                        # 必须全部通过
dotnet run --project samples/WowUI.Demo.Desktop -- --headless          # 无头演示
dotnet run --project samples/WowUI.Demo.Desktop -- --smoke-test 45     # GPU 冒烟测试（需 Vulkan）
dotnet run --project samples/WowUI.Demo.Desktop -- --smoke-test 45 --screenshot <路径.bmp>

# 裁剪安全性验证（无需 MSVC）：完全裁剪的自包含版本
dotnet publish samples/WowUI.Demo.Desktop -c Release -r win-x64 -p:WowUIVerifyTrimmed=true -o artifacts/trimmed/win-x64
.\artifacts\trimmed\win-x64\WowUI.Demo.Desktop.exe --smoke-test 45

# Native AOT 发布（需要 MSVC C++ 生成工具与 Windows SDK，本机已具备）
dotnet publish samples/WowUI.Demo.Desktop -c Release -r win-x64 -o artifacts/aot/win-x64
.\artifacts\aot\win-x64\WowUI.Demo.Desktop.exe --smoke-test 45
```

```powershell
# NuGet：打包 + 两组仓库外消费者烟雾；推送到 BaGetter 测试源并从远程源回装验证
.\build\pack.ps1
.\build\push.ps1        # ApiKey 依次取 -ApiKey、$env:WOWUI_NUGET_API_KEY（进程/用户级）、仓库根 .env 的 NUGET_API_KEY（已 git 忽略，切勿提交或打印）
```

> 不要用全局 `-p:PublishTrimmed=true` 发布示例：该属性会在还原阶段作用到 netstandard2.0 源生成器项目并报 NETSDK1124。请使用项目级开关 `WowUIVerifyTrimmed`。

一个任务只有满足以下全部条件才算完成：

- `build/verify.ps1` 通过（完整重建 0 错误 0 警告、测试全部通过、无头演示正常）。
- 全部测试通过；**新增行为必须有对应测试**，修复缺陷必须有能复现该缺陷的测试。
- 修改渲染、平台、窗口、布局或样式相关代码时，必须运行 `verify.ps1 -Gpu -Screenshot <路径.bmp>`（退出码 0、呈现帧数等于渲染帧数），并人工查看截图。
- 修改 `src/WowUI.Compiler*` 时，确认 `samples/` 中所有 `.wowui` 仍可编译。
- 修改原生互操作、序列化、泛型或新增依赖时，必须运行 `verify.ps1 -Gpu -Aot`：0 个 `IL2xxx`/`IL3xxx` 警告，且 AOT 产物通过 GPU 冒烟测试。
- ROADMAP 已更新。

---

## 4. 代码约束

### 4.1 目标框架与语言

- 运行时库与应用：`net11.0`，`LangVersion=preview`，启用 Nullable 与 ImplicitUsings（由 `Directory.Build.props` 统一配置，不在项目中重复设置）。
- `WowUI.Compiler`（源生成器）必须保持 `netstandard2.0`；`WowUI.Compiler.Core` 保持 `netstandard2.0;net11.0` 双目标。这两个项目中不得使用 `netstandard2.0` 不支持的 API。
- 移动端与 WASM 目标通过 `EnableMobileTargets` / `EnableWasmTarget` 条件开启，默认构建不得依赖未安装的工作负载。

### 4.2 Native AOT 与裁剪（强制）

- 禁止运行时反射（`GetType().GetProperty`、`Activator.CreateInstance` 等）、`Reflection.Emit`、`Expression.Compile()`、`dynamic`。
- JSON 一律使用 `System.Text.Json` 源生成上下文。
- 原生互操作一律使用 `[LibraryImport]` 与函数指针，不使用 `[DllImport]`；回调使用 `[UnmanagedCallersOnly]`，且**绝不能从托管代码直接调用**被标记的方法。
- 不得通过 `#pragma` 或 `UnconditionalSuppressMessage` 压制 `IL2xxx` / `IL3xxx` 警告，除非经用户同意并注明理由。

### 4.3 依赖管理

- 包版本只能写在 `Directory.Packages.props`（中央包管理），项目文件中不写版本号。
- 新增第三方依赖前必须向用户说明理由并获得同意；优先使用 BCL。

### 4.4 性能

- 帧热路径（样式重算、布局、绘制录制、事件分发）避免分配：不使用 LINQ、不创建闭包、不装箱；优先 `struct`、`Span<T>`、数组池。
- 性能相关声明必须附带实测数据，不写未经测量的数字。

### 4.5 NImpeller 互操作规则（已踩坑，务必遵守）

- `ImpellerContext.VulkanSwapchainCreateNew(surface)` 成功后，`VkSurfaceKHR` 的所有权**转移给 Impeller**，不得再调用 `vkDestroySurfaceKHR`（否则进程退出时堆损坏 `0xC0000374`）。仅在创建失败时手动销毁。
- `ImpellerTypographyContext` 为进程级共享单例，**不得调用其 `Dispose()`**（上游 3.50.0.7 缺陷，会触发 `UnmanagedCallersOnly` 致命错误）。字体只注册一次。
- `ImpellerContext.CreateVulkanNew` 有两个委托重载，传参时必须显式声明 `Func<nint, nint, nint>` 以避免二义性。
- 升级 `Avalonia.NImpeller` 版本后，必须重新运行 GPU 冒烟测试并复查 ROADMAP 中的 TD-10。

### 4.6 测试约束

- 单元测试不得依赖 GPU、窗口或网络；GPU 相关代码必须有无头（headless）路径。
- 测试中不得使用固定端口或真实时间等待；时间相关逻辑使用可控时间源。

### 4.7 风格

- 遵循 `.editorconfig`：文件范围命名空间、4 空格缩进、LF 换行。
- 公共 API 写 XML 文档注释；注释说明「为什么」，不复述代码。
- 代码标识符使用英文；文档与提交信息可使用中文。

---

## 5. 目录职责

| 路径 | 职责 | 约束 |
| :--- | :--- | :--- |
| `src/WowUI.Core` | NodeArena、组件基类、事件 | 不依赖其他 WowUI 项目 |
| `src/WowUI.Reactive*`、`src/WowUI.Mvvm` | 响应式内核与适配 | 核心不依赖 R3 / Rx.NET |
| `src/WowUI.Style` | Token、CSS-in-C#、样式解析 | |
| `src/WowUI.Layout` | 纯 C# 布局 | 不得引用渲染后端 |
| `src/WowUI.Rendering.Abstractions` | DisplayList IR、帧管线 | 不得引用 NImpeller |
| `src/WowUI.Rendering.Impeller` | NImpeller 后端 | 唯一允许直接引用 `Avalonia.NImpeller` 的项目 |
| `src/WowUI.Rendering.Web` | Skwasm / SkiaSharp 渲染后端与 WebGPU v2 编解码 | 严禁桌面应用直接/传递引用 `SkiaSharp` |
| `src/WowUI.Platform.*` | 平台宿主 | 平台 API 必须有 `OperatingSystem.IsXxx()` 守卫 |
| `src/WowUI.Compiler*` | 解析器与源生成器 | 见 4.1 |
| `src/WowUI.LanguageServer` | LSP 服务 | VS Code 与 VS 共用 |
| `src/WowUI.DevTools*` | F12 调试器 | |
| `tooling/` | 语法与 IDE 扩展 | 语法文件以 `tooling/grammars/` 为唯一来源，修改后同步复制到 `tooling/vscode-wowui/` |
| `samples/`、`tests/` | 示例与测试 | |

---

## 6. 环境说明（当前开发机）

- Windows，shell 为 **Windows PowerShell 5.1**：不要使用 `&&`、`||` 或 POSIX 命令；命令输出为中文。
- 已安装 .NET SDK 11.0.101。
- 未安装 android / ios / wasm-tools 工作负载；未安装 Node.js。安装任何工具前须征得用户同意。
- 具备 Vulkan（`vulkan-1.dll`），可运行 GPU 冒烟测试。
- **已安装** Visual Studio Build Tools 2026（18.13.x，C++ 桌面开发工作负载）与 **Visual Studio Enterprise 2026 Insiders**（`18.14.x`，`C:\Program Files\Microsoft Visual Studio\18\Insiders\Common7\IDE\devenv.exe`，需 `vswhere -prerelease` 检出）：可完整执行 Native AOT 发布与 VSIX 实机安装验证。

---

## 7. 禁止事项速查

- ❌ 在提交、标签、notes 中写入任何作者署名（见 §0.1）
- ❌ 修改 git 身份配置、使用 `--author` / `--signoff` / `--no-verify`
- ❌ 未经要求提交、推送或改写历史
- ❌ 运行时反射、动态代码、压制 AOT 警告
- ❌ 在项目文件中写包版本号；未经同意新增依赖
- ❌ 声称未执行的验证已通过；把未验证平台标为完成
- ❌ 修改根目录 `wowui_architecture_design.md`
- ❌ 对 `ImpellerTypographyContext` 调用 `Dispose()`；在 Swapchain 接管后销毁 `VkSurfaceKHR`
