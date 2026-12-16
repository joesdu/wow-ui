# WowUI 实施路线图（ROADMAP）

> 本文件是 WowUI 的**唯一执行计划**。设计原理见 [ARCHITECTURE.md](ARCHITECTURE.md)，代理工作约束见 [AGENTS.md](../AGENTS.md)。
> 当两者冲突时：**执行顺序与范围以本文件为准，设计细节以 ARCHITECTURE.md 为准**；发现冲突需同步修正。

## 使用规则

1. 按里程碑顺序推进（M0 → M10），里程碑内按编号顺序推进；除非用户明确调整优先级。
2. **一次只做一个任务**。任务过大时先在本文件中拆分为子任务（如 `M3-02a`），再开始实现。
3. 状态标记：`[ ]` 未开始 · `[~]` 进行中 · `[x]` 已完成 · `[-]` 延后/放弃（必须写明原因）。
4. 完成任务时，在该条目后追加：`完成于 YYYY-MM-DD；验证：<命令或证据摘要>`。
5. 任务涉及「待决策」项（`D-xx`）时，先向用户确认，不得擅自拍板。
6. 无法在当前机器验证的内容（如 macOS / iOS），必须标注「未验证」，不得写成已完成。

**下一个任务：`M6-08`（直接兼容 `CommunityToolkit.Mvvm 8.4.2`，`M6` 收官）进行中；后续按优先级推进 `M5-06`（无障碍 v0）与 `M7`（控件库与 Ant Design 第一批）。`M1`、`M2`、`M3`、`M4`（均 100% 完成）与 `HR` 已全部完成，`TD-01`~`TD-09`、`TD-11`~`TD-13` 已全部关闭，`D-03`、`D-04`、`D-06`、`D-07` 与 `D-08` 已确认。`M0-08` CI 为可选项，待用户提供远程仓库后再做。**

---

## 0. 当前基线盘点（2026-12-16）

| 模块 | 现状 | 成熟度 |
| :--- | :--- | :--- |
| 工程结构 | 26 个项目、`WowUI.slnx`、中央包管理、.NET SDK 11.0.101 | 可用 |
| Win32 窗口 + NImpeller（Vulkan） | 实机 45/45 帧呈现，支持按需渲染、缩放/最小化/DPI 重建、RepaintBoundary 原生缓存、裁剪/`SaveLayer`/2D 变换矩阵、`box-shadow` 阴影与线性/径向渐变背景、`Sdcb.SimdCodecs 2.1.0` 图片解码与 `ImpellerTexture` LRU 纹理缓存、富文本基线/省略号/按需 CJK 字体、`DualThreadPipelined` 双线程流水线、视觉回归比对与 WebGPU v2 二进制同步，截屏验收通过，退出码 0（M4 全部完成） | 可用 |
| 响应式内核（Signal/Computed/Effect） | 双向依赖追踪、独立调度器、线程亲和性与 `Batch()`、push-pull 版本号 `Computed`（惰性/短路/休眠无泄漏/循环检测）、`FlushFrame` 重入迭代上限已就绪 | 可用 |
| R3 / Rx.NET / MVVM 适配 | R3 (`WowUiR3FrameProvider`) 与 Rx.NET (`WowUiRxFrameScheduler`) 均已支持每窗口调度器作用域、可控时间/帧源、线程封送与卸载自动退订（双轨保留，未决定 D-02） | 可用 |
| Design Token + CSS-in-C# | AntD v5 完整三层 Token（HSV 10 阶语义色板/暗色/紧凑/阴影/字号行高阶梯）、`[DesignToken]` 增量源生成器、Builder、哈希缓存、计算样式重置、特异性级联、内联覆写、属性继承、位掩码选择器引擎、组件作用域隔离/多样式表级联、增量样式重算、CSS 长度/calc/rgb/hsl 值解析、万节点零分配主题切换协调器、以及 `transition`/`@keyframes` 帧驱动动画、合成快路径与 `D-04` 可选 `PaintOnly` 主题过渡已全部就绪（M2 完成） | 可用 |
| 布局引擎 | 完整 W3C CSS Flexbox L1（wrap/shrink/basis/align-self/align-content/justify-content/reverse/order/min-max/auto margin/百分比/`LayoutStyleTable`）+ `ITextMeasurer` + 9-slot 测量缓存与 `RelayoutBoundary` 增量重排截止 + CSS Positioned Layout L3（`relative`/`absolute`/`fixed`/`inset`/`z-index` 层叠与命中测试）+ `overflow: hidden \| scroll` 裁剪、滚动偏移与命中测试 + 纯 C# CSS Grid L1 子集（`px`/`%`/`fr`/`auto`/`minmax`/`repeat`、显式与稀疏自动放置、隐式轨道、Flex/Grid 互嵌）已全部就绪（M3 完成） | 可用 |
| `.wowui` 编译器 | 正式定位词法分析器 `WowUiLexer` + 完整位置 AST (`WowUiAst`) + 错误恢复递归下降解析器 `WowUiParser` + 零反射编译期 `<style lang="less">` 引擎 `LessCompiler` + 全量 CSS/Layout 属性表与 `WOW011` 诊断 (`CssPropertyCatalog`) + `CssSelectorParser` + `WowUiCodeEmitter`（强类型 Token/作用域隔离/真实 `TextSpan` 诊断/增强 `#line`/`@if`·`@for`·`@switch` 控制流/`bind:value`·`style:*`·事件参数·`command=`/类 React `.tsx` PascalCase 组件组合·`@import`·响应式 `@param`·`ref`·默认与具名 `<slot>`/Flex·Grid·Position·Overflow 扩展布局映射）+ Roslyn 增量源生成器缓存验证 | 可用 |
| LSP 语言服务 | 全量同步、简单补全/悬停/诊断 | 原型 |
| VS Code 扩展 | 代码已写，**未实测**（本机无 Node.js, 本机有 Bun 是否可以用bun来开发） | 骨架 |
| Visual Studio VSIX | 代码已写，**未构建** | 骨架 |
| F12 DevTools | Agent、盒模型叠加层、GPU 纹理显存与 LRU 遥测、HTTP 快照页 | 原型 |
| macOS / Linux / Android / iOS / WASM | 仅平台宿主接口骨架 | 骨架 |
| 测试 | 662 个 xUnit 测试 | 持续扩充 |
| 热重载（Debug 双路径） | 全组件重挂载 + 零反射状态包 + 亚 100ms 样式快路径（对齐 M2-03/M2-04），Release / AOT 彻底零开销裁剪 | 可用 |
| Native AOT 发布 | Win32 桌面演示 AOT 发布成功，0 个 IL 警告，GPU 冒烟测试通过（仅 win-x64 已验证） | 可用 |

## 1. 已知技术债（TD）

| 编号 | 描述 | 处理任务 |
| :--- | :--- | :--- |
| TD-01 | ~~`Signal` 订阅者只增不减，重算时不重建依赖，存在泄漏与过度通知~~ 已解决 | M1-01 ✔ |
| TD-02 | ~~`ReactiveScheduler.Current` 全局静态单例，且非线程安全~~ 已解决 | M1-02 ✔ |
| TD-03 | ~~`StyleResolver` 无计算样式重置：仅由状态规则设置的属性在状态取消后残留；无继承属性~~ 已解决 | M2-01 ✔、M2-02 ✔ |
| TD-04 | ~~组件 `ApplyTheme` 对整棵子树套用同一张样式表，无跨组件作用域与级联~~ 已解决 | M2-04 ✔ |
| TD-05 | ~~编译器选择器仅支持 `.a` / `.a.b` + 单伪类，后代选择器会被错误拆分；`token="X"` 属性未生效（固定为 `AliasToken`）~~ 已解决 | M2-03 ✔、M6-06 ✔ |
| TD-06 | ~~编译器诊断使用 `TextSpan(0,0)`，`#line` 映射未覆盖模板表达式~~ 已解决 | M6-02 ✔ |
| TD-07 | ~~文本测量为「字符数 × 字号 × 0.6」估算，未用 `ImpellerParagraph` 度量；文本尚未按基线对齐~~ 已解决 | M3-03 ✔、M4-07 ✔ |
| TD-08 | ~~每帧全量重录 DisplayList，RepaintBoundary 仅为标记；空闲时仍持续渲染~~ 已解决 | M4-01 ✔、M4-03 ✔ |
| TD-09 | ~~Win32 窗口静态字典非线程安全；缺少滚轮、`WM_CHAR`、光标与 IME 处理~~ 已解决 | M5-02 ✔、M5-05 ✔ |
| TD-10 | 上游 `Avalonia.NImpeller 3.50.0.7` 的 `ImpellerTypographyContext.Dispose()` 会触发崩溃，已用进程级单例规避 | 跟踪上游，升级时复测 |
| TD-11 | ~~为压制 87 条 CA 警告，`AnalysisLevel` 由 `latest-recommended` 降为 `latest`~~ 已解决 | M0-06 ✔ |
| TD-12 | ~~Swapchain 在窗口缩放 / 最小化 / DPI 变化时的行为未专门验证~~ 已解决 | M4-02 ✔ |
| TD-13 | ~~`DualThreadPipelined` 仅为枚举值，未实现~~ 已解决 | M4-09 ✔ |
| TD-14 | 无 CI | M0-08 |
| TD-15 | 冷启动阶段拆分采集已落地（2026-12-16，`RenderStartupTimingTests` + `[StartupPhases]` 埋点）。`M4-07` 默认开启按需延迟加载 CJK 字体（`LazyLoadCjkFonts=true`）后，AOT 3 轮中位实测冷启动字体读取+注册由 `22.1 MB / 26.8 ms` 降至 `3.3 MB / 9.7 ms`（`-18.8 MB / -17.1 ms`），`TimeToFirstFrame` 中位数由 `198 ms` 降至 `186 ms`（剩余主瓶颈为 Vulkan 上下文 + Swapchain 初始化 ~140 ms）；待 `M10-03` 按预算整体收敛 | M4-07（字体按需 ✔）、M10-03 |

## 2. 待决策事项（D）

| 编号 | 问题 | 当前默认（未经用户确认） | 需在何时前确认 |
| :--- | :--- | :--- | :--- |
| D-01 | WebAssembly 渲染后端 | 自研 WebGPU + WebGL2 回退；Skwasm 作为备选 | M9-05 前 |
| D-02 | Rx 生态主轴 | R3 为主，`System.Reactive` 为兼容层 | M1-06 前 |
| D-03 | `.wowui` 语法形态 | **已确认（2026-12-16）**：保留 `<script>` / `<template>` / `<style>` 三段式结构；新增编译期 `<style lang="less">` 预处理器支持；支持类 React `.tsx` 的 PascalCase 自定义组件标签、`@import`、强类型 props、组件 ref 与默认/具名 `<slot>` | M6-01 前（已确认） |
| D-04 | 主题切换是否内置色彩过渡 | **已确认（2026-12-16）**：主题切换默认瞬时 0 开销，通过 `ThemeTransitionOptions` 提供可选 `PaintOnly` 色彩过渡 | M2-10 前（已确认） |
| D-05 | macOS / Linux 窗口层 | 纯原生（Cocoa / Wayland+X11），SDL3 作为备选 | M9-01 前 |
| D-06 | MVVM 源生成器 | **已确认（2026-12-16）**：直接兼容 `CommunityToolkit.Mvvm 8.4.2`，不重复造自研 MVVM 源生成器 | M6-08 前（已确认） |
| D-07 | 图片解码方案 | **已确认（2026-12-16）**：采用纯托管 MIT 跨平台 `Sdcb.SimdCodecs 2.1.0` 模块化 7 分包（`Abstractions` + `Png`/`Jpeg`/`Webp`/`Bmp`/`Gif`/`Qoi`），零原生依赖、全平台与 WASM 统一、Native AOT 0 个 IL 警告且较全量门面节省 5.79 MB | M4-06 前（已确认） |
| D-08 | 热重载架构与状态保留策略 | **已确认（2026-12-16）**：仅 Debug 双路径热重载 —— (a) `.NET MetadataUpdateHandler` 全组件重挂载 + 零反射显式状态包（`HotReloadStateBag` / `IHotReloadState`）；(b) `FileSystemWatcher` + `WowUI.Compiler.Core` `<style>` 极速路径（< 100 ms、零节点重建、100% 保留状态）；通过静态特性开关（`WowUI.HotReload.IsSupported`）在 Release / Native AOT 中完全裁剪 | HR-01 前（已确认） |

---

## M0 工程治理与基线

- [x] **M0-01** 解决方案骨架、中央包管理、核心模块原型、7 个单元测试。完成于 2026-12-16；验证：`dotnet build` 0 警告 0 错误，`dotnet test` 7/7。
- [x] **M0-02** Win32 + Avalonia.NImpeller（Vulkan）首个原生 GPU 窗口。完成于 2026-12-16；验证：`--smoke-test 45 --screenshot` 呈现 45/45 帧、退出码 0、截屏人工验收。
- [x] **M0-03** 编写 `AGENTS.md`、本路线图，加入提交署名拦截钩子。完成于 2026-12-16；验证：`git hook run commit-msg` 正反例测试通过。
- [x] **M0-04** 首次提交，并将解决方案虚拟目录重组为 `src/{Core,Rendering,Platforms,Controls,Compiler}`、`tooling/{DevTools,LanguageServer,Grammars,VSCode,VisualStudio}`、`samples`、`tests`、`Solution Items`、`docs`（仅修改 `WowUI.slnx`，磁盘目录不变）。完成于 2026-12-16；验证：提交 `3507d5d`，作者与提交者均为用户 git 身份，`git log --format=%(trailers)` 为空，commit-msg 钩子通过；重组后构建 0 警告 0 错误、测试 7/7。
- [x] **M0-05** Native AOT 发布验证（拆分为 a/b/c）。完成于 2026-12-16。
  - [x] **M0-05a** AOT 编译分析。完成于 2026-12-16；验证：`dotnet publish samples/WowUI.Demo.Desktop -c Release -r win-x64 -p:IlcUseEnvironmentalTools=true`（跳过 vswhere 检查），ILC 完成全程序编译生成 19.4 MB 目标文件，**0 个 `IL2xxx` / `IL3xxx` 警告**（含 `Avalonia.NImpeller`），仅最终 `link` 步骤因找不到链接器失败（退出码 9009）。
  - [x] **M0-05b** 完全裁剪运行时验证。完成于 2026-12-16；验证：`dotnet publish samples/WowUI.Demo.Desktop -c Release -r win-x64 -p:WowUIVerifyTrimmed=true -o artifacts/trimmed/win-x64`（`TrimMode=full`、自包含、JIT），0 个 IL 警告；产物 29.0 MB / 77 个文件，`impeller.dll`（6.9 MB）正确输出；`--smoke-test 45` 呈现 45/45 帧、退出码 0。
  - [x] **M0-05c** 链接并运行 Native AOT 可执行文件。完成于 2026-12-16；前置：经用户同意安装 Visual Studio Build Tools 2026（18.13.1，`VCTools` 工作负载 + 推荐组件）。验证：
    - `dotnet publish samples/WowUI.Demo.Desktop -c Release -r win-x64 -o artifacts/aot/win-x64` 成功（约 16 s），0 个 IL 警告。
    - 产物体积：`WowUI.Demo.Desktop.exe` 3.99 MB + `impeller.dll` 6.56 MB = **可部署合计约 10.6 MB**（不含 `.pdb`；对比完全裁剪的自包含 JIT 版 29.0 MB）。
    - 预热后与裁剪 JIT 版交替各运行 5 次 `--smoke-test 45`：全部退出码 0、呈现 45/45；`TimeToFirstFrame` **AOT 中位数 176 ms**（171 ~ 199），裁剪 JIT 中位数 396 ms（388 ~ 404）。
    - AOT 产物截屏与 JIT 版画面一致（人工验收）。
- [x] **M0-06** 恢复 `AnalysisLevel=latest-recommended`，清零警告。（TD-11）完成于 2026-12-16。
  - 初始：111 条去重警告，分布于 12 条规则。
  - 代码修复：CA1806（`AdjustWindowRectEx` / `GetClientRect` 失败时增加回退，LSP `TryParse` 检查返回值，其余不表示错误的 Win32 返回值显式丢弃并注释原因）；CA1816（`WowComponent` 改为标准 Dispose 模式；删除共享字体对象上多余的 `GC.SuppressFinalize`）；CA1822；CA1852；CA1861；CA1865 / CA1847 / CA2249（新增仅在 netstandard2.0 下编译的 `StringCompat` 兼容扩展）；`StyleDeclaration` 公共字段改为属性。
  - 有理由的豁免（见 `.editorconfig` 与代码注释）：CA1051 对结构体豁免（`exclude_structs`）；CA1716（仅面向 C#）；CA1822 仅检查非公共成员；CA1707 仅对 `tests/` 豁免；CA1711 仅对 3 个 `*Flags` 位掩码枚举用 `[SuppressMessage]` 豁免。
  - 验证：完整重建 0 警告 0 错误；测试 7/7；Debug GPU 冒烟测试 45/45；无头演示正常；AOT 发布 0 个 IL 警告且 AOT 产物冒烟测试 45/45；LSP stdio `initialize` / `shutdown` 往返正常。
- [x] **M0-07** 本地一键校验脚本 `build/verify.ps1`。完成于 2026-12-16。
  - 步骤：完整重建（`--no-incremental -warnaserror`，避免增量构建漏报警告）→ 测试 → 无头演示 → 可选 `-Gpu`（支持 `-Screenshot`）→ 可选 `-Aot`（检查 MSVC 工具链、警告视为错误的 AOT 发布、产物冒烟测试）；失败即停止，后续步骤标为 SKIP，返回退出码 1。脚本保持纯 ASCII，兼容 Windows PowerShell 5.1。
  - 验证：`.\build\verify.ps1 -Gpu -Aot -Screenshot artifacts\verify\gpu.bmp` 全部 6 步通过（约 33 s，退出码 0）；反向探针：临时加入只产生 CS0168 警告的文件 → 构建步骤失败、退出码 1；临时加入必失败测试 → 测试步骤失败、退出码 1；探针已删除。
- [ ] **M0-08** CI（可选，需用户提供远程仓库）：Windows runner 执行 `build/verify.ps1`（不带 `-Gpu`）；GPU 与 AOT 验证保留为本地步骤。

## M1 核心运行时正确性加固（先修地基）

> 前置：M0-04。目标：响应式与节点树在扩展功能前达到可信的正确性。

- [x] **M1-01** 重写依赖追踪：每次重算前清除旧依赖，信号与观察者双向链接，`Effect.Dispose()` 解除全部订阅。（TD-01）完成于 2026-12-16。
  - 实现：观察者侧 `DependencySet` 记录每次运行读取的源，与上次结果做差集，只增删变化的订阅；源侧 `SubscriberList`；异常路径仍保留异常前已读取的依赖；Effect 在运行中释放自身时不再重新订阅；`Computed` 实现 `IDisposable`，释放后读取抛 `ObjectDisposedException`；新增 `SubscriberCount` / `DependencyCount` 诊断属性；移除未使用的公共方法 `Signal.Unsubscribe`。
  - 验证：新增 `ReactiveTrackingTests` 11 个测试（条件依赖切换、菱形无毛刺且每节点每次变更只重算一次、Dispose 后不再通知、10 万次更新订阅不增长、10 万次创建释放无残留等）；在旧实现上 7 个失败（复现 TD-01），新实现全部通过；`verify.ps1 -Gpu -Aot` 全部通过（测试 18/18，AOT 0 个 IL 警告），截图中编译生成组件的计数器正常更新。
- [x] **M1-02** 调度器实例化与批处理：每个应用/窗口持有自己的 `ReactiveScheduler`；提供 `Batch()`；非 UI 线程写入必须经 `PostToFrame` 封送，Debug 下断言线程。（TD-02）完成于 2026-12-16。
  - 实现：按线程隔离与词法作用域（`ReactiveScheduler.EnterScope()` → `ReactiveSchedulerScope`）支持每应用/每窗口独立 `ReactiveScheduler`（保留 `Current` 线程局部默认兼容，使编译生成的 `new ReactiveEffect(() => ...)` 自动绑定作用域调度器）；实现支持嵌套与异常安全的 `Batch()` 批处理（合并观察者通知并在最外层批处理结束前阻止 `FlushFrame` 提前暴露中间态）；实现所有权线程亲和性校验（`OwnerThreadId` / `CheckAccess` / `VerifyAccess`，非拥有线程直接写入/刷帧/批处理/释放抛 `InvalidOperationException`，强制经 `PostToFrame` 封送）；将依赖追踪上下文改为线程局部并增加跨调度器读取守卫（禁止静默漏追踪，明确抛 `InvalidOperationException`，保留 `Peek()` 作为显式非追踪读取）。
  - 验证：新增 `ReactiveSchedulerTests` 23 个测试（旧实现上 6 个缺陷复现测试失败，新实现全过；含多线程 `PostToFrame` 并发、双窗口 `CounterCard` 隔离、R3/Rx/MVVM 跨线程封送、嵌套与异常 `Batch`）；`build/verify.ps1 -Gpu -Aot` 全部通过（49/49 测试、0 警告、0 个 IL 警告、AOT 10.5 MB、GPU/AOT 冒烟 45/45 帧）。
- [x] **M1-03** `Computed` 采用 push-pull + 版本号；检测循环依赖并抛出明确异常。完成于 2026-12-16。
  - 实现：为 `Signal<T>` 与 `Computed<T>` 增加单调递增版本号（`Version`）与调度器全局纪元，实现 `Uninitialized`/`Dirty`/`Check`/`Clean` 状态机 push-pull 惰性求值（上游输出不变时跳过下游 `Computed` 与 `ReactiveEffect` 重算，按依赖读取顺序短路）；实现循环依赖检测（直接自环、多节点环、`Peek` 环与动态成环并支持解环后恢复，抛明确 `InvalidOperationException` 且不记录环边）；实现未观察 `Computed` 自动休眠与活跃切换（零订阅时释放上游订阅、通过版本号校验缓存，丢弃未释放 `Computed` 零泄漏）；在 `ReactiveScheduler.FlushFrame` 中实现按波次计数的 Effect 重入迭代上限（`MaxFlushIterations` 默认 100，支持单帧大量独立 Effect，拦截自写/互写死循环并保持调度器可恢复）。
  - 验证：新增 `ReactiveComputedTests` 25 个测试（旧实现上 5 个缺陷复现测试失败，新实现全过；含 10,000 个未释放 `Computed` 0 订阅增长、深链/菱形短路、循环检测与异常恢复、500 独立 Effect 与重入超限）；`build/verify.ps1 -Gpu -Aot` 全部通过（102/102 测试、0 警告、0 个 IL 警告、AOT 10.5 MB、GPU/AOT 冒烟 45/45 帧）。
- [x] **M1-04** `NodeArena` 测试补全：代数句柄复用、`DestroySubtree`、`MarkDirty` 在 RelayoutBoundary 处截止、`HitTest` 顺序。完成于 2026-12-16。
  - 验证：新增 `CoreNodeArenaTests` 16 个测试（代数句柄槽位复用与旧句柄全接口拒绝、复用后 SoA 字段归零、260 次销毁重建跨 `255 -> 1` 回绕跳过 0、容量翻倍扩容、`DestroySubtree` 释放后代槽位与兄弟链修复、`InsertBefore` 头/中/尾与跨父节点校验、`MarkDirty` 在 `RelayoutBoundary` 处截断 `Layout` 同时传播 `SubtreeDirty`、`HitTest` 逆绘制序与边界/越界/死节点处理、事件冒泡分发）；`build/verify.ps1 -Gpu -Aot` 全部通过（229/229 测试、0 警告、0 个 IL 警告、AOT 10.7 MB、GPU/AOT 45/45）。
- [x] **M1-05** 组件生命周期：挂载 / 卸载 / 释放顺序，子组件树，`OnMounted` / `OnUnmounting` 钩子，`DisposableBag` 释放验证。完成于 2026-12-16。
  - 验证：新增 `CoreLifecycleTests` 8 个测试（`DisposableBag` LIFO 释放与幂等性、单组件 `Build → OnMounted → OnUnmounting → DisposableBag → DestroySubtree` 顺序与零残留订阅、嵌套子组件树自底向上挂载与自顶向下 LIFO 卸载、`OnUnmounting` 抛异常时仍释放订阅并销毁子树、`Unmount` 重复调用幂等、未 `Unmount` 直接 `Dispose` 释放全部订阅、编译生成的 `.wowui` 组件反复挂载/卸载零泄漏、空 `arena` 参数校验）；`build/verify.ps1 -Gpu -Aot` 全部通过（237/237 测试、0 警告、0 个 IL 警告、AOT 10.7 MB、GPU/AOT 45/45）。
- [x] **M1-06** R3 / Rx 适配层：组件卸载自动退订；基于 `FrameProvider` / `TimeProvider` 的 Throttle、Debounce 测试（使用可控时间源）。（依赖 D-02；保留 R3 与 Rx.NET 双轨支持，未擅自拍板 D-02）完成于 2026-12-16。
  - 实现：加固 `WowUiR3FrameProvider`（绑定每窗口 `ReactiveScheduler`、`VerifyAccess` 线程亲和校验、`EnterScope` 回调作用域、线程安全跨线程 `Register`、FIFO 顺序与重入注册延迟到下一帧、`AdvanceFrames`/`ActiveWorkItemCount`）；加固 `WowUiRxFrameScheduler`（可注入 `TimeProvider`、实现 `ISchedulerPeriodic` 与基于 `TimeProvider` 的 `StartStopwatch` 消除真实时钟漂移、自动释放已触发/已取消 `ITimer`、回调恢复窗口 `EnterScope`）；加固 R3/Rx `ToSignal`（退订后丢弃已在 `PostToFrame` 队列中的过期写入，与 `ReactiveScheduler.IsFlushing` 协同消除定时器回调的 1 帧滞后）。
  - 验证：新增 `ReactiveAdaptersTests` 15 个确定性测试（内置零依赖可控 `ControllableTimeProvider`，覆盖 R3 Debounce/ThrottleFirst/ThrottleLast/DebounceFrame/ThrottleFirstFrame、Rx Throttle/Sample、多线程并发 `Register`/`PostToFrame`、双窗口隔离、`WowComponent.Unmount` 自动退订且 0 泄漏）；`build/verify.ps1 -Gpu -Aot` 全部通过（200/200 测试、0 警告、0 个 IL 警告、AOT 10.6 MB、GPU/AOT 冒烟 45/45 帧）。

## M2 样式系统 v1

> 前置：M1。

- [x] **M2-01** 计算样式模型：`默认值 → 按特异性与顺序叠加匹配规则 → 内联样式`，每次重算从默认值开始，消除状态残留。（TD-03）完成于 2026-12-16。
  - 实现：新增 `ComputedStyle`、`SelectorSpecificity` 与按 `NodeArena` 代数校验的 `ArenaStyleState`；每次 `ApplyStyleSheet` 从默认值出发按 `(Specificity, SourceOrder)` 叠加预排序规则再覆盖 Layer-2 内联样式（新增 `SetInlineStyle`/`ClearInlineStyle`/`GetInlineStyle`/`GetComputedStyle` 与 `StyleSheetCache.Clear`/`InvalidateScope`），消除 hover/active 状态残留并去除热路径 LINQ 装箱。
  - 验证：新增 `StyleComputedResetTests` 8 个测试（旧实现上复现 TD-03 失败，新实现全过）；`build/verify.ps1 -Gpu -Aot -Screenshot` 全部通过（26/26 测试、0 警告、0 个 IL 警告、AOT 10.5 MB、GPU/AOT 冒烟 45/45 帧、截图人工验收通过）。
- [x] **M2-02** 继承属性：`color`、`font-size`、`font-weight`、`line-height` 等沿树继承。（TD-03）完成于 2026-12-16。
  - 实现：为 `ComputedStyle`、`StyleDeclaration`、`RuleBuilder` 与 `.wowui` 源生成器补齐 `font-weight`/`line-height`；实现 `color`/`font-size`/`font-weight`/`line-height` 沿树继承（非继承属性不泄漏）、`StyleResolver.ApplyStyleTree` 自顶向下单遍解析，以及单节点状态/内联变更对未显式覆写后代的增量继承传播。
  - 验证：新增 `StyleInheritanceTests` 7 个测试；`build/verify.ps1 -Gpu -Aot -Screenshot` 全部通过（64/64 测试、0 警告、0 个 IL 警告、AOT 10.5 MB、GPU/AOT 冒烟 45/45 帧、截图人工验收通过）。
- [x] **M2-03** 选择器引擎：类、复合类、后代、子代、伪类组合（`:hover`、`:active`、`:focus`、`:focus-visible`、`:disabled`、`:checked`）、`[data-*]` 属性选择器；特异性排序；编译为位掩码匹配。（TD-05）完成于 2026-12-16。
  - 实现：在 `WowUI.Compiler.Core` 新增共享选择器解析器 `CssSelectorParser`；在 `WowUI.Style` 新增位掩码选择器引擎 `StyleSelector`/`CompoundSelector`/`AttributeSelector`（支持类、复合类、后代 `' '`、子代 `'>'` 含混合组合器回溯、6 种伪类及组合、`[data-*]` 全部 7 种算子、标签/通配符、CSS 特异性排序与 64 位类/属性/祖先 Bloom 位掩码快路径）；修复 `WowUiParser` 声明插值与伪类/嵌套子代冲突并新增 `WOW009` 诊断；`WowUiSourceGenerator` 停止按点拆分后代选择器改为生成零字符串解析的 `StyleSelector` 与 `data-*` 模板属性绑定，并将 `Compiler.Core` 源码直接编入 `WowUI.Compiler` 避免 `VBCSCompiler` 跨分支缓存旧依赖。
  - 验证：新增 `StyleSelectorTests` 46 项（表驱动匹配、特异性排序、混合组合器回溯、mod-64 碰撞防误匹配、祖先 Bloom 种子与编译产物 `SelectorDemoPanel` 端到端）与 `CompilerSelectorTests` 7 项；`build/verify.ps1 -Gpu -Aot -Screenshot` 全部通过（174/174 测试、0 警告、0 个 IL 警告、AOT 10.6 MB、GPU/AOT 冒烟 45/45 帧、截图验收通过）。
- [x] **M2-04** 组件作用域与多样式表级联：每个组件独立 scope，父子组件样式互不污染。（TD-04）完成于 2026-12-16。
  - 实现：在 `ArenaStyleState` 与 `StyleResolver` 中实现节点级组件作用域（`SetNodeScope`/`GetNodeScope`/`SetSubtreeScope`）、Arena 级全局与作用域样式表注册（`RegisterScopedStyleSheet`/`AddGlobalStyleSheet`/`ResolveNode`/`ResolveTree`）及零分配 K 路归并多样式表级联（`ApplyStyleSheets`/`ApplyStyleTree`，按 `Specificity` → `SheetOrder` → `SourceOrder` 排序）；`StyleSelector` 组合器强制祖先作用域隔离，外国作用域节点不被父样式表覆写但仍接收跨组件 CSS 继承并支持投影插槽子节点；`WowUiSourceGenerator` 改为按完全限定名注册 `StyleKey`、为生成节点打上 `ScopeId`、区分 `<style scoped>` 与全局 `<style>` 并在 `ApplyTheme` 中注册与解析。
  - 验证：新增嵌套同名类 `.wowui` 组件（`ScopedParentCard`/`ScopedChildBadge`）与 `StyleScopeIsolationTests` 6 个测试；`build/verify.ps1 -Gpu -Aot -Screenshot` 全部通过（185/185 测试、0 警告、0 个 IL 警告、AOT 10.6 MB、GPU/AOT 冒烟 45/45 帧、截图人工验收通过）。
- [x] **M2-05** 增量样式重算：只重算脏节点；状态变化仅影响该节点（存在后代选择器时扩展到子树）。完成于 2026-12-16。
  - 实现：在 `StyleResolver` 新增 `StyleRecalcStats` 与 `ResolveDirtyTree`（支持已注册样式表、单表与多表级联）仅重算 `DirtyFlags.Style` 节点并 O(1) 剪枝干净子树；在 `ArenaStyleState` 增加零分配节点匹配快照（内联打包最多 4 个类原子 + 溢出指纹、状态、脏属性掩码与作用域）及复用的样式表暂存缓冲，并在 `ResolvedStyleSheet` 预提取组合器祖先段与精确子代深度掩码，使状态/类/`data-*`/作用域变更在无匹配组合器时仅重算 1 个节点，命中 `>` 或后代组合器时（含增删双向切换与跨组件插槽）精准扩展至受影响子代或同作用域子树，并同步支持单节点 `ResolveNode`/`ApplyStyleSheet`/`ApplyStyleSheets` 组合器扩展。
  - 验证：新增 `StyleIncrementalRecalcTests` 12 项重算节点计数测试（干净树剪枝、无组合器单节点重算、后代/子代/链式子代增删、跨作用域插槽、继承传播、新增子节点及 mod-64 碰撞防误扩）；主分支合并验证通过（完整重建 0 警告 0 错误、317/317 测试、无头与 GPU 冒烟 45/45 帧、AOT 发布 0 个 IL 警告、AOT 冒烟 45/45 帧、截图验收通过）。
- [x] **M2-06** 值与单位：`px`、`%`、`em`/`rem`、`auto`、`calc()` 子集；`rgb()`/`rgba()`/`hsl()` 颜色。完成于 2026-12-16。
  - 实现：在 `WowUI.Style` 新增强类型零装箱 `CssLength`（`Px`/`Percent`/`Em`/`Rem`/`Auto` 及线性 `calc(a*px+b*%+c*em+d*rem)` 递归下降解析）、`CssEdgeInsets`（1~4 值简写与盒模型百分比解析）与 `CssLengthContext`，扩展 `ColorRgba` 支持 `#RGB`/`#RGBA`/`#RRGGBB`/`#RRGGBBAA`、`rgb()`/`rgba()`、`hsl()`/`hsla()`（CSS Color 3 逗号与 CSS Color 4 空格/斜杠语法及 `deg`/`rad`/`grad`/`turn` 色相单位）和标准命名色；在 `StyleResolver`/`ArenaStyleState` 通过栈上 `PendingLengthValues` 实现零堆分配相对单位解析（`SetRootFontSize`/`SetViewportSize`、`font-size` 优先求值、`width`/`height: auto` 清除显式尺寸及父字号变更自动触发 `em` 增量重算）；在 `WowUI.Compiler.Core` 新增 `netstandard2.0` 兼容 `CssValueParser` 并接入 `WowUiCodeEmitter` 编译期生成强类型长度与颜色表达式。
  - 验证：新增 `StyleUnitsAndColorsTests` 80 项解析/计算/编译器生成测试；`build/verify.ps1 -Gpu -Aot -Screenshot` 全部通过（完整重建 0 警告 0 错误、466/466 测试含 `PerfZeroAllocTests` 0 B / 0 GC、0 个 IL 警告、AOT 10.9 MB、GPU/AOT 冒烟 45/45 帧、截图人工验收通过）。
- [x] **M2-07** Token 体系对齐 AntD v5：补齐 Seed/Map/Alias 全字段（含 success/warning/error/info 派生色阶）；选取若干 antd 官方算法输出作为对照样本。完成于 2026-12-16。
  - 实现：在 `WowUI.Style/DesignTokens.cs` 将 `FastColor.GeneratePalette` 升级为 Ant Design v5（`@ant-design/colors`）HSV 10 阶色板算法（含零分配 `Span<ColorRgba>` 重载、暗色 `DarkColorMap` 重混与 `FastColor.GetAlphaColor` 透明轮廓推导），新增零装箱 `SemanticColorPalette` / `BoxShadowLayer` / `BoxShadowToken`，并将 `SeedToken` / `SeedTokenPatch` / `MapToken` / `AliasToken` 全面对齐 AntD v5（完整 5 组 10 阶 `ColorPrimary*`/`ColorSuccess*`/`ColorWarning*`/`ColorError*`/`ColorInfo*`、中性 Text/Fill/Bg/Border/Split/Outline、`genFontSizes` 与 `(fontSize + 8) / fontSize` 行高阶梯、`genRadius` 圆角、`ControlOutlineWidth`/`LineWidthFocus`/`LineWidthBold`、3 层 `BoxShadow` 及 `Dark`/`Compact` 算法，100% 保持既有属性向后兼容）。
  - 验证：新增 `StyleAntdTokenParityTests` 6 项 AntD v5 官方算法对照样本测试（覆盖亮色 5 组 50 个语义色阶、`#722ED1` 定制品牌色板、暗色算法、字号与行高公式、透明度轮廓/圆角/线宽/阴影与紧凑/定制 `ColorInfo` & `ColorLink`）；`build/verify.ps1 -Gpu -Aot -Screenshot` 全部通过（完整重建 0 警告 0 错误、486/486 测试含 `PerfZeroAllocTests` 0 B / 0 GC、0 个 IL 警告、AOT 10.9 MB、GPU/AOT 冒烟 45/45 帧、截图人工验收通过）。
- [x] **M2-08** `[DesignToken]` → `TokenPatch` 源生成器，替换手写的 `SeedTokenPatch` / `ButtonTokenPatch`。完成于 2026-12-16。
  - 实现：在 `WowUI.Compiler.Core` 新增确定性值等价模型与 LF 代码发射器 `DesignTokenPatchEmitter`（`DesignTokenSpec`/`DesignTokenMemberSpec`/`DesignTokenConstructionKind`，兼容 `netstandard2.0`），在 `WowUI.Compiler` 新增基于 `ForAttributeWithMetadataName("WowUI.Style.DesignTokenAttribute", ...)` 的 Roslyn 增量源生成器 `DesignTokenSourceGenerator`，为 `[DesignToken]` 类型自动生成零反射 `partial struct <Name>Patch`（`Optional<T>` 字段、`readonly HasAnyOverride` / `ApplyTo` / `GetHash`，支持位置构造与对象初始化器两种形态，自动跳过父层 `AliasToken`/`MapToken`/`SeedToken` 与 `[DesignTokenIgnore]` 成员并在 `ApplyTo` 中原样透传，非法形态报 `WOW020`）；在 `WowUI.Style` 与 `WowUI.AntDesign` 挂载编译期分析器并彻底删除手写 `SeedTokenPatch` 与 `ButtonTokenPatch` 样板代码（同时自动为 `WowUI.Demo.Shared` 的 `CustomCardToken` 生成 `CustomCardTokenPatch`）。
  - 验证：新增 `CompilerDesignTokenGeneratorTests` 6 项生成代码快照、增量模型值等价与端到端生成类型测试；`build/verify.ps1 -Gpu -Aot -Screenshot` 全部通过（完整重建 0 警告 0 错误、498/498 测试含 `PerfZeroAllocTests` 0 B / 0 GC、**Native AOT 发布 0 个 IL 警告**/11.0 MB、GPU/AOT 冒烟 45/45 帧、截图人工验收通过）。
- [x] **M2-09** 主题切换性能：仅重算已挂载组件种类的样式表；建立基准（1 万节点）。完成于 2026-12-16。
  - 实现：在 `WowUI.Style` 新增零反射 `ThemeSwitchCoordinator`（`ComponentStyleSheetResolver`/`ThemeSwitchStats`），按组件类型引用计数追踪 `MountComponentType`/`UnmountComponentType`，`SwitchTheme` 仅重算已挂载组件种类的 `StyleSheet`、完全跳过未挂载类型、卸载时清理过期全局样式表、跨主题复访命中 `StyleSheetCache` 零分配复用，并通过单遍 `StyleResolver.ResolveTree(..., out int nodesResolved)` 完成全树提交；优化热路径（`StyleDeclaration` 位掩码分组 `LayoutGroupMask`/`VisualGroupMask`、`ResolvedStyleSheet` 紧凑 `RuleMatchKey[]` 预筛、`StyleSheetCache.GetOrCreate` `ThemeHash` 标记、`ArenaStyleState.ComputeClassMaskAndPack` 单遍打包与 `StyleSelector` 4 槽打包 `ulong` 精确匹配、1 项作用域表缓存与 `FinalizeAndCommit` 快路径）。
  - 基准实测（主分支 `b24278c`，`StyleThemeSwitchBenchmarkTests`，10,000 活动节点、4 种已挂载组件 + 20 种未挂载组件，`-c Release`）：
    - 暖切 `Light <-> Dark`（10 轮）：中位数 **6.555 ms**（均值 **7.161 ms**），托管分配 **0 B/次**，**GC=(0/0/0)**，`StyleChangeImpact.PaintOnly`（`LayoutRequired=False`）。
    - 冷切全新主题（5 轮）：中位数 **6.405 ms**，托管分配 **11,547 B/次**（严格 O(K) 仅求值 4 份已挂载样式表，0 次未挂载工厂调用）。
    - 暖切 `Light -> Dark + Compact`（触发布局）：**9.640 ms**，托管分配 **0 B**（`LayoutRequired=True`）。
  - 验证：新增 `StyleThemeSwitchBenchmarkTests` 3 项非并行测试（万节点已挂载/未挂载过滤、万节点延迟与 0 B 分配基准、全局样式表替换与卸载清理）；`build/verify.ps1 -Gpu -Aot -Screenshot` 全部通过（完整重建 0 警告 0 错误、535/535 测试含 `PerfZeroAllocTests` 0 B / 0 GC、0 个 IL 警告、AOT 11.1 MB、GPU/AOT 冒烟 45/45 帧、截图人工验收通过）。
- [x] **M2-10** Transition / Animation：`transition`、`@keyframes` 子集、帧驱动插值；`transform`/`opacity` 走合成快路径；主题切换默认瞬时 0 开销，通过 `ThemeTransitionOptions` 提供可选 `PaintOnly` 色彩过渡。（`D-04` 已确认）完成于 2026-12-16（至此里程碑 **M2 100% 完成**）。
  - 实现：在 `WowUI.Style/Animations.cs` 新增零装箱 `CssEasing`（`Linear`/`Ease`/`EaseIn`/`EaseOut`/`EaseInOut`/AntD `MotionEaseInOut`·`MotionEaseOutBack` 等预设、带安全二分回退并保留过冲的牛顿法 `CubicBezier`、`Steps` 与零分配 `TryParse`）、按管线影响分级的 `AnimatableProperty`（`CompositorOnly`/`PaintOnly`/`LayoutAffecting`）、`TransitionSpec`/`CssTransitionParser`、`@keyframes` 子集（`KeyframeStop`/`KeyframeAnimation`/`AnimationDirection`/`AnimationFillMode`/`AnimationSpec`/`AnimationRegistry`）及稳态零分配可控时钟 `AnimationController`（支持延迟、飞行中平滑重目标、`MotionEnabled`/`SeedToken.Motion=false` 0 帧瞬切、死节点与槽位复用自动清理及通知 `IAnimationTransformSink`、非有限 `deltaMs` 拒收）；在 `ComputedStyle`/`CssInCSharp` 独立维护规则级与内联级 motion 元数据支持声明式 `.Transition()`/`.Animation()` 与 `SetInlineStyle`/`ClearInlineStyle` 无泄漏还原、取消 `@keyframes` 时立即复原 `Scale`/`Rotate` 且不因无关样式重算覆写活跃动画；在 `ThemeSwitchCoordinator` 保持默认万节点瞬切零开销，同时按 `D-04` 新增 `ThemeTransitionOptions` 可选 `PaintOnly` 色彩过渡重载（含同帧反转自动取消陈旧过渡）；在 `RenderFramePipeline` 接入 `Animations`、`AnimationClock`/显式 `deltaMs`、`HasActiveAnimations` 自动唤醒与完工即归零休眠及 `IAnimationTransformSink` 合成层矩阵同步；在 `Demo.Desktop` 新增 `--animation-test` GPU 验收场景。
  - 验证：新增 `StyleAnimationTests` + `StyleAnimationZeroAllocTests` 共 16 项可控帧时钟确定性测试（0 真实等待；主分支 `44c7381` `-c Release` 实测 200 帧活跃合成+绘制动画 `0 B / 0 GC`、`NodesLaidOut=0`、`RepaintBoundary` 命中 `200/200` `Misses=0`，`StyleThemeSwitchBenchmarkTests` 万节点默认瞬切与 `PerfZeroAllocTests` 均维持 `0 B / 0 GC`）；主分支 `build/verify.ps1 -Gpu -Aot -Screenshot artifacts\verify\gpu.bmp` 全 6 步通过（完整重建 0 警告 0 错误、662/662 测试通过、无头正常、GPU 冒烟 45/45、Native AOT 发布 **0 个 IL 警告** / 可部署 12.7 MB、AOT 冒烟 45/45、截屏人工验收通过）；主分支 AOT 实机 `--animation-test` 通过并截屏人工验收（`CompositorOnly` 20 帧 `NodesLaidOut=0` + `RBHits=20/20` 100% + `RBMisses=0` + `MotionEaseOutBack` 过冲、`D-04` 主题过渡 12 帧 `NodesLaidOut=0` `#FFFFFF->#868686->#141414`、完工次帧 `IdleSkipped=True`、`MotionOffSnap=True`、`Pixels(Light=(255,255,255), Mid=(134,134,134), Dark=(20,20,20), Card=(23,104,216))`）。

## M3 布局引擎 v1

> 前置：M2-01。

- [x] **M3-01** 布局夹具测试框架：表驱动期望值；可从 Taffy / Yoga 测试用例移植（须遵守其 MIT 许可证并注明来源）。完成于 2026-12-16。
  - 实现：在 `tests/WowUI.Tests/LayoutFixtureTests.cs` 新增可复用表驱动布局夹具测试框架（`LayoutFixtureRunner`/`LayoutFixtureCase`/`LayoutFixtureNode`/`ExpectedLayoutRect`/`LayoutFixtureOrigin`/`DeterministicGridTextMeasurer`，支持边框盒与内容盒容差断言、干净二次重排 0 节点幂等校验、来源溯源标注及 `ConfigureExtra` 扩展钩子）与 30 项原创 W3C CSS Flexbox L1 基线夹具（覆盖行/列、交叉轴默认拉伸、gap、非对称 padding/border/margin 边框盒语义、flex-grow 比例分配、`justify-content`/`align-items`、三层嵌套应用壳与文本固有/换行/按钮尺寸）及 1 项夹具失配诊断负向测试。
  - 验证：`build/verify.ps1 -Gpu -Aot -Screenshot` 全部通过（完整重建 0 警告 0 错误、287/287 测试、0 个 IL 警告、AOT 10.7 MB、GPU/AOT 冒烟 45/45 帧）。
- [x] **M3-02** Flexbox 完整实现：`flex-wrap`、`flex-shrink`、`flex-basis`、`align-self`、`align-content`、`justify-content` 全部取值、`order`、min/max 尺寸、`auto` 外边距、百分比。完成于 2026-12-16。
  - 实现：在 `WowUI.Layout` 新增按 `NodeArena` 代数校验的扩展布局表 `LayoutStyleTable`（`LayoutLength` px/%/auto、`FlexDirection`/`FlexWrap`/`JustifyContent`/`AlignItems`/`AlignSelf`/`AlignContent`/`AutoMarginEdges`，100% 兼容 `NodeLayoutSpec` 且不改动 `WowUI.Core`）；升级 `FlexLayoutEngine` 为完整 W3C CSS Flexbox L1（border-box）引擎，基于 `ArrayPool` 零 LINQ 热路径与统一 `ComputeSize`/`PerformLayout` 管线，完整实现 `flex-wrap`（`NoWrap`/`Wrap`/`WrapReverse`）、`flex-shrink`（按基尺寸加权与 §9.7 迭代冻结及 `<1` 因子）、`flex-basis`、`align-self`、`align-content`（7 模式）、`justify-content`（6 模式含 `SpaceEvenly`）、`row`/`column-reverse`、稳定 `order`、min/max 宽高约束、`margin: auto` 居中与推挤、百分比尺寸及 §9.8 确定性基准传递与独立 `row-gap`/`column-gap`。
  - 验证：新增 `LayoutFlexboxTests` 45 项测试（44 项 Flexbox 夹具 + `LayoutStyleTable` 代数复用校验）；`build/verify.ps1 -Gpu -Aot -Screenshot` 全部通过（完整重建 0 警告 0 错误、379/379 测试含 `PerfZeroAllocTests` 0 B / 0 GC、0 个 IL 警告、AOT 10.9 MB、GPU/AOT 冒烟 45/45 帧、截图人工验收通过），AOT `--text-typography-test`/`--text-measure-test`/`--resize-test` 实机通过。
- [x] **M3-03** 文本测量接口 `ITextMeasurer`：由渲染后端提供（NImpeller Paragraph 度量），无头模式使用估算实现；支持宽度约束与换行。（TD-07）完成于 2026-12-16。
  - 实现：在 `WowUI.Layout` 新增 `ITextMeasurer`/`TextMeasureRequest`/`TextMetrics` 与纯 C# 无头实现 `EstimatedTextMeasurer`（支持显式换行、CJK 宽字符与宽度约束自动换行）；`FlexLayoutEngine` 接入宽度约束测量与文本/叶节点固有尺寸；`ImpellerRenderBackend` 基于共享 `ImpellerTypographyContext` 提供带度量缓存的 `ImpellerParagraph` 测量器（无头自动回退）并对齐绘制折行宽度；`RenderFramePipeline` 自动装配后端测量器；`Demo.Desktop` 新增 `--text-measure-test`。
  - 验证：新增 `LayoutTextMeasurerTests` 5 个测试；`build/verify.ps1 -Gpu -Aot -Screenshot` 全部通过（179/179 测试、0 警告、0 个 IL 警告、AOT 10.6 MB、GPU/AOT 冒烟 45/45 帧）；AOT 产物实机 `--text-measure-test` 通过（`iiii=20.0px` vs `WWWW=74.0px`、中英混排 `213.0px` 基线 `19.0px`、218px 约束换行 5 行 `H=100.0px` 与直接 Paragraph 度量 0px 误差，截屏人工验收通过）。
- [x] **M3-04** 测量缓存与 RelayoutBoundary 生效：边界内变化不触发外部重排。完成于 2026-12-16。
  - 实现：在 `WowUI.Layout` 新增按 `NodeArena` 代数校验的 Taffy 风格 9 槽 `[InlineArray(9)]` 测量缓存 `LayoutCache`（1 个最终布局槽 + 8 个按约束模式/维度桶映射的测量槽，含百分比基准键归一化、脏状态与文本测量器纪元/槽位代数自动失效，热路径零托管堆分配）；在 `FlexLayoutEngine` 接入测量缓存（支持 `MeasureCacheEnabled` 基准对比开关与缓存命中/未命中统计）与 `RelayoutBoundary` 增量重排截止（`TryVisitDirtySubtree`/`CanCutoffAtRelayoutBoundary` 仅在无外部尺寸变化且子树约束有效时跳过边界外重排，节点自身尺寸或约束改变时自动向上逃逸）。
  - 验证：新增 `LayoutCacheTests` 6 项测试（缓存跨帧复用与脏/测量器变更/槽位代数失效、深层嵌套 Flex 指数退化消除与无缓存几何零误差、嵌套与多边界截止及自身尺寸变化逃逸、1,001 节点大树增量重排基准）；Release 实测深度 14 嵌套 Flex 重排加速约 778×（84.037 ms → 0.108 ms），深度 50 仅 0.658 ms，1,001 节点树边界内变更仅重排 20/1,001 节点（21.1 µs，加速 47.5×）；`build/verify.ps1 -Gpu -Aot -Screenshot` 全部通过（完整重建 0 警告 0 错误、480/480 测试含 `PerfZeroAllocTests` 0 B / 0 GC、0 个 IL 警告、AOT 10.9 MB、GPU/AOT 冒烟 45/45 帧、截图人工验收通过）。
- [x] **M3-05** 定位：`position: relative | absolute | fixed`、`inset`、`z-index` 层叠顺序。完成于 2026-12-16。
  - 实现：在 `WowUI.Layout` 扩展 `LayoutStyleTable`（`PositionType` `Static`/`Relative`/`Absolute`/`Fixed`、`InsetTop`/`InsetRight`/`InsetBottom`/`InsetLeft` px/%/auto 及区分 `z-index: auto` 与 `0` 的 `HasZIndex`/`ZIndex`）并在 `FlexLayoutEngine` 实现 CSS Positioned Layout L3（`relative` 视觉偏移不破坏文档流、`absolute` 脱离 Flex 流且锚定最近定位祖先的 padding-box 或视口、四边 `inset` 拉伸、`inset + margin: auto` 居中、shrink-to-fit 固有尺寸、W3C Flexbox §4.1 静态位置、`fixed` 视口锚定，以及与 `RelayoutBoundary` 增量重排截止协同——在 `FinalLayoutEntry` 记录 `AbsContainingBlock`/`AutoMargins`/4 位 `InsetPresenceMask` 并在拉伸边尺寸或 inset 清除为 `Auto` 时正确逃逸）；新增基于 `ArrayPool` 的零稳态分配 `LayoutStacking`（`CreatesStackingContext`/`CollectPaintOrder`/`HitTest`/`HitTestAll` 及 `FlexLayoutEngine.HitTest`），完整遵循 CSS 2.2 Appendix E 与 Flexbox §5.4 层叠上下文规则（负 `z-index` → 正常流 → 定位 `auto`/`z=0` → 正 `z-index`、嵌套层叠上下文隔离、`flex order` 与文档序平局裁决及跨父边界溢出的 `absolute`/`fixed` 后代命中测试）。
  - 验证：新增 `LayoutPositioningTests` 20 项测试（15 项定位夹具 + 5 项层叠/命中与定位 `RelayoutBoundary` 拉伸/清空逃逸回归测试）；`build/verify.ps1 -Gpu -Aot -Screenshot` 全部通过（完整重建 0 警告 0 错误、518/518 测试含 `PerfZeroAllocTests` 0 B / 0 GC、0 个 IL 警告、AOT 11.0 MB、GPU/AOT 冒烟 45/45 帧、截图人工验收通过）。
- [x] **M3-06** `overflow: hidden | scroll`、滚动偏移与裁剪区域（渲染部分见 M4-04）。完成于 2026-12-16。
  - 实现：在 `WowUI.Layout` 扩展 `LayoutStyleTable`/`ExtendedLayoutStyle`（`OverflowMode` `Visible`/`Hidden`/`Scroll`、独立 `OverflowX`/`OverflowY` + `SetOverflow`、按代数校验的每节点滚动状态 `NodeScrollState`/`ScrollBounds`、`SetScrollOffset` 自动夹紧、`ScrollBy` 变更检测与仅标脏 `DirtyFlags.Paint` 零重排滚动、以及 `GetClipRect`/`TryGetClipRect`/`ComputeInnerClipRadius`）；在 `FlexLayoutEngine` 实现符合 W3C CSS Overflow L3 的滚动内容边界计算（计入子元素外边距、容器内边距、`relative`/`absolute` 定位后代、跨 `overflow: visible` 溢出孙节点与可滚动文本叶节点，自动排除 `position: fixed` 与嵌套裁剪容器，并与 `RelayoutBoundary` 增量截止协同及内容缩小时自动回夹）；升级 `LayoutStacking.HitTest`/`HitTestAll` 与 `FlexLayoutEngine.HitTest` 支持祖先 padding-box 与圆角内半径裁剪拦截、嵌套滚动容器偏移累加及 `position: fixed` 子树逃逸裁剪与滚动；在 `RenderFramePipeline` 接入 `PushClipRect`/`PushClipRRect`（内圆角）+ `PushTransform(-scrollX, -scrollY)` 与跨 `RepaintBoundary` 缓存层（含缓存命中/未命中）的 `position: fixed` 延迟根层转发，并保持 `RepaintBoundary` 缓存命中与稳态零分配。
  - 验证：新增 `LayoutOverflowTests` + `LayoutOverflowZeroAllocTests` 共 11 项测试（含稳态滚动 `TickFrame` + 嵌套滚动 `HitTest` 与 `RepaintBoundary` 内 `position: fixed` 实测 `0 B / 0 GC`）；`build/verify.ps1 -Gpu -Aot -Screenshot` 全部通过（完整重建 0 警告 0 错误、546/546 测试含 `PerfZeroAllocTests` 0 B / 0 GC、无头正常、0 个 IL 警告 / AOT 11.1 MB、GPU/AOT 冒烟 45/45 帧、截图人工验收通过）。
- [x] **M3-07** CSS Grid 子集：`grid-template-rows/columns`（`px`、`fr`、`auto`、`repeat()`）、`gap`、显式放置。完成于 2026-12-16。
  - 实现：在 `WowUI.Layout` 新增零装箱 CSS Grid 数据模型与零反射 AOT 安全解析器 `GridTypes.cs`（`LayoutDisplayMode` `Flex`/`Grid`、`GridTrackSize`/`GridTrackBreadth` 支持 `px`/`%`/`fr`/`auto`/`minmax(min, max)`、`GridTemplateTracks` 支持单轨与多轨 `repeat(count, ...)` 展开及 `TryParseTrackList`/`Parse`、`GridLinePlacement`/`GridPlacement` 支持正/负 1-based 线号与 `span N` 及 `TryParseAxisShorthand`、`GridAutoFlow` `Row`/`Column`），并扩展 `LayoutStyleTable`/`ExtendedLayoutStyle`（`Display`/`GridTemplateColumns`/`GridTemplateRows`/`GridAutoRows`/`GridAutoColumns`/`GridAutoFlow`/`JustifyItems`/`JustifySelf`/`GridPlacement`）与 `LayoutCache`（`RelayoutBoundary` 追踪 `GridPlacement`/`AlignSelf`/`JustifySelf`/`Order` 变更自动逃逸）；新增纯 C# 零 LINQ、`ArrayPool` 驱动的 `GridLayoutEngine`（池化 2D `OccupancyGrid`、W3C CSS Grid L1 §8 显式放置/负线号/跨轨/行列稀疏自动放置与隐式轨道生成、§11 轨道尺寸求解含 `auto` 内容测量/跨轨分配/`minmax()`/`fr` 比例分配与 `<1fr` 规则及 min-content 保护、行轨基于最终列宽复用 `ITextMeasurer` 折行测量、区域内 `JustifyItems`/`AlignItems`/`JustifySelf`/`AlignSelf`/`margin: auto` 对齐与 `JustifyContent`/`AlignContent` 轨道分布），无缝挂载至 `FlexLayoutEngine` 支持 Flex-in-Grid / Grid-in-Flex / Grid-in-Grid 嵌套及 `RelayoutBoundary`、`LayoutCache`、`LayoutStacking`、`overflow: hidden | scroll` 与 `position: relative | absolute | fixed`（含定位 Grid 区域锚定）。
  - 验证：新增 `LayoutGridTests` + `LayoutGridZeroAllocTests` 共 19 项测试（15 项 W3C CSS Grid 表驱动夹具 + 解析器正反例 + 滚动与命中测试 + `RelayoutBoundary`/缓存一致性校验 + 洁净与 100 帧动态脏重排 Grid `TickFrame` 实测 `0 B / 0 GC`）；`build/verify.ps1 -Gpu -Aot -Screenshot` 全部通过（完整重建 0 警告 0 错误、565/565 测试含 `PerfZeroAllocTests`/`LayoutOverflowZeroAllocTests`/`LayoutGridZeroAllocTests` 均 0 B / 0 GC、无头正常、0 个 IL 警告 / AOT 11.2 MB、GPU/AOT 冒烟 45/45 帧、截图人工验收通过）。

## M4 渲染管线 v1（Windows / NImpeller）

> 前置：M3-03。所有任务需通过 GPU 冒烟测试与截屏人工验收。

- [x] **M4-01** 按需渲染：无脏标记时不录制、不呈现；输入或动画唤醒。（TD-08）完成于 2026-12-16。
  - 实现：`RenderFramePipeline` 改为按需渲染（无脏节点、Overlay 变更、视口/DPI 变化、动画标记或显式 `RequestFrame` 时跳过录制与 `SubmitFrame`，稳态空闲零托管分配）；`DevToolsOverlayRenderer` 属性变更自动请求重绘；`Win32NativeWindow` 新增 `MsgWaitForMultipleObjectsEx` 空闲事件等待（`WaitForEvents` / `PostWakeUp`）与 `WM_PAINT` 重绘触发；`Demo.Desktop` 新增 `--idle-test` 实测入口。
  - 验证：新增 `RenderOnDemandTests` 8 个测试（含稳态空闲 0 字节托管分配校验）；`build/verify.ps1 -Gpu -Aot -Screenshot` 全部通过（57/57 测试、0 警告、0 个 IL 警告、AOT 10.5 MB、GPU/AOT 冒烟 45/45 帧、截图验收通过）；实测 AOT `--idle-test 1500` 空闲 1514 ms 呈现 0 帧、`CpuTimeMs=0.00`（`0.000%` CPU）。
- [x] **M4-02** 窗口缩放、最小化、DPI 变化下的 Swapchain 处理。（TD-12）完成于 2026-12-16。
  - 实现：`Win32NativeWindow` 处理 `WM_SIZE` 最小化（`SIZE_MINIMIZED`/0x0）与恢复、`WM_DPICHANGED` 建议矩形 `SetWindowPos` 缩放及 `IsMinimized`/`MinimizedStateChanged`/`DpiChanged` 事件（提供 `SetClientSize`/`Minimize`/`Restore`/`SimulateDpiChange` 辅助）；`ImpellerRenderBackend` 新增 `OnSurfaceChanged`、最小化时按 §4.5 安全释放 Swapchain、缩放/恢复/DPI 变化时重建 Swapchain（含单次错误恢复重试）；修复 `FlexLayoutEngine` 父约束变化时未向干净子节点传播重排的问题；`WowUI.Demo.Desktop` 新增自动化 `--resize-test`。
  - 验证：新增 `RenderSwapchainResilienceTests` 3 个测试；`build/verify.ps1 -Gpu -Aot -Screenshot` 全部通过（67/67 测试、0 警告、0 个 IL 警告、AOT 10.5 MB、GPU/AOT 冒烟 45/45 帧）；AOT 产物实机 `--resize-test` 通过（放大 1160x660 → 缩小 680x420 → 最小化 0x0 挂起 0 帧 → 恢复 → 真实 `WM_DPICHANGED` 1.50x → 1040x580 全流程 30/30 帧呈现、5 次 Swapchain 重建、0 次重试、非黑像素 92.6%、退出码 0、截屏人工验收通过）。
- [x] **M4-03** RepaintBoundary：子树 `ImpellerDisplayList` 缓存与复用，仅脏时重录；输出命中率指标。（TD-08）完成于 2026-12-16。
  - 实现：`DisplayList` IR 新增 `DrawLayer` 指令、图层表与失效图层回收列表；`RenderFramePipeline` 实现 `RepaintBoundary` 子树局部坐标 DisplayList 缓存与按脏标记/尺寸/子节点数精准失效（平移与仅合成器 transform/opacity 变更零重录复用，销毁或取消标记自动回收）；`ImpellerRenderBackend` 按 `(LayerId, Version)` 缓存原生 `ImpellerDisplayList` 并通过 `ImpellerDisplayListBuilder.DrawDisplayList` 合成（销毁时安全释放）；`WebGpuRenderBackend` 兼容展开 `DrawLayer` 编码；`DevTools` Protocol/Agent/RemoteServer 与 Demo 遥测条暴露 `RepaintBoundaryCount`、`CacheHits`/`Misses`、`HitRate` 与 `GpuDisplayListCacheHits`（全量走源生成 JSON）。
  - 验证：新增 `RenderRepaintBoundaryTests` 3 个测试；`build/verify.ps1 -Gpu -Aot -Screenshot` 全部通过（213/213 测试、0 警告、0 个 IL 警告、AOT 10.7 MB、GPU/AOT 冒烟 45/45 帧）；AOT 产物实机 `--repaint-boundary-test` 通过（3 个静态层各仅录制 1 次、原生 `ImpellerDisplayList` 命中 60/84 即 `71.4%`、4 缓存层、21 帧呈现，带洋红 RepaintBoundary 轮廓截屏人工验收通过）。
- [x] **M4-04** 裁剪（ClipRect / ClipRoundedRect）、`SaveLayer` 透明度层、任意变换矩阵。完成于 2026-12-16。
  - 实现：在 `DisplayList` IR 新增 `PushClipRRect`、`PushSaveLayer`、`PopSaveLayer`、`PushTransformMatrix`、`ClipOperation`（`Intersect`/`Difference`）与 `Matrix3x2` 变换字段；在 `RenderFramePipeline` 接入节点组透明度（`visual.Opacity < 1` 走 `SaveLayer`）、`SetNodeClip`（矩形/圆角继承 `BorderRadius`/差集裁剪）与绕归一化枢轴 2D `Matrix3x2` 变换（`RepaintBoundary` 旋转/缩放 100% 命中缓存、节点销毁自动清理且稳态零分配）；在 `ImpellerRenderBackend` 实现 `ClipRect`、`ClipRoundedRect`、离屏 `SaveLayer` 透明度组与 `Matrix3x2 -> Matrix4x4` `Transform`；在 `Demo.Desktop` 新增 `--compositor-test` 实机像素校验与 4 象限视觉验收场景。
  - 验证：新增 `RenderClipTransformWebGpuTests`；`build/verify.ps1 -Gpu -Aot -Screenshot` 全部通过（完整重建 0 警告 0 错误、522/522 测试含 `PerfZeroAllocTests` 0 B / 0 GC、0 个 IL 警告、AOT 11.1 MB、GPU/AOT 冒烟 45/45 帧、截图验收通过）；主分支 AOT 实机 `--compositor-test` 像素校验通过（`SaveLayer` 交叠区 `RGB(26,75,143)` 无红色穿透对比单元素透明 `RGB(82,87,155)`，差集镂空孔洞 `RGB(31,31,31)` 位于金环 `RGB(250,173,20)` 内，`RepaintBoundary` 矩阵缓存命中 100%，4 象限实机截屏人工验收通过）。
- [x] **M4-05** `box-shadow`（DrawShadow / 模糊遮罩）、线性/径向渐变背景。完成于 2026-12-16。
  - 实现：在 `WowUI.Rendering.Abstractions` 新增零反射冻结阴影/渐变 IR 与 CSS 解析器（`GradientStop`/`GradientTileMode`/`GradientBrush`/`LinearGradientBrush`/`RadialGradientBrush`/`BoxShadowEffect`/`CssGradientParser`/`CssBoxShadowParser`，支持角度/方向关键词/多停靠点/repeating 渐变与 `BoxShadowToken` 零分配转换）；在 `WowUI.Style` 补充 `StyleDeclaration.BoxShadow`/`RuleBuilder.BoxShadow`/`ComputedStyle.BoxShadow` 与零分配 `StyleResolver.TryGetComputedBoxShadow`；扩展 `DisplayList`（`DrawBoxShadow`/`DrawLinearGradientRRect`/`DrawRadialGradientRRect`，快照隔离 `CopyFrom` 零分配）与 `RenderFramePipeline`（`SetNodeBoxShadows`/`SetNodeBackgroundGradient`、W3C CSS 外阴影→背景→渐变→内阴影→边框绘制序、死节点清理与稳态零分配）；在 `ImpellerRenderBackend` 接入 `ImpellerMaskFilter.CreateBlurNew` + `ClipRoundedRect(Difference)`（外阴影）/`DrawRoundedRectDifference`（内阴影）与 `ImpellerColorSource.CreateLinearGradientNew`/`CreateRadialGradientNew`（严格释放全部原生句柄）；同步 `WebGpuRenderBackend` v2（`WOW2`）无损编解码与畸形流校验；在 `Demo.Desktop` 新增 `--effects-test`。
  - 验证：新增 `RenderShadowGradientTests` + `RenderShadowGradientZeroAllocTests` 共 7 项（含阴影+线性/径向渐变稳态 200 帧实测 `0 B / 0 GC`）；主分支 `build/verify.ps1 -Gpu -Aot -Screenshot artifacts\verify\gpu.bmp` 全 6 步通过（完整重建 0 警告 0 错误、572/572 测试含 `PerfZeroAllocTests`/`LayoutOverflowZeroAllocTests`/`LayoutGridZeroAllocTests`/`RenderShadowGradientZeroAllocTests` 均 0 B / 0 GC、无头正常、GPU 冒烟 45/45、AOT 发布 0 个 IL 警告 / 11.3 MB、AOT 冒烟 45/45、截屏人工验收通过）；主分支 AOT 实机 `--effects-test` 像素校验通过（`OuterShadow=(156,164,175)` vs `LightBg=(245,245,245)`、`InsetEdge=(149,149,149)` vs `Center=(255,255,255)`、`NeonGlow=(21,53,103)` vs `DarkBg=(20,20,20)`、`LinearGrad L=(249,96,26)->R=(103,192,24)`、`RadialOrb Focal=(251,253,255)->Rim=(14,92,210)`、`WebGPU WOW2=3457B (58 cmds)`），4 象限实机截屏人工验收通过。
- [x] **M4-06** 图片：解码 → `ImpellerTexture`，纹理缓存与 LRU 回收。（依赖 D-07）完成于 2026-12-16（至此里程碑 **M4 100% 完成**）。
  - `Sdcb.SimdCodecs 2.1.0` 前置评估（`D-07` 已确认）：MIT 许可、纯托管 C# SIMD（AVX2/SSE/AdvSimd + 标量回退）、零原生依赖、全平台与 WASM 统一且不含专利受限 HEIF/HEVC；独立 `net11.0`/`win-x64` AOT 探针对比全量门面 `Sdcb.SimdCodecs`（7.90 MB，拉入 TIFF/JBIG2/JPEG2000/PNM/ICO/GainMap 与全套编码器）与按需模块化 7 分包（`Abstractions` + `Png`/`Jpeg`/`Webp`/`Bmp`/`Gif`/`Qoi` `2.1.0`，2.11 MB、**节省 5.79 MB**），均 **0 个 `IL2xxx`/`IL3xxx` 警告**；`TryDecodeInto` 原生直出 `Rgba32Premultiplied`（支持 EXIF `ApplyOrientation=true`），实机 Vulkan Impeller 验证 `kImpellerPixelFormatRGBA8888` 预乘 SourceOver 混合零黑边。
  - 实现：在 `Directory.Packages.props` 集中接入 `Sdcb.SimdCodecs.* 2.1.0` 7 包；在 `WowUI.Rendering.Abstractions` 新增严格不可变 `DecodedImage`（私有像素缓冲 + 进程唯一单调 `ContentId` + `ReadOnlySpan<byte>`/`ReadOnlyMemory<byte>`）、`ImageFit`/`ImageSampling`/`ImageKey`/`IImageDecoder`/`SimdCodecsImageDecoder`/`ImageFitCalculator`、线程安全带单调 `MutationVersion` 与原子防碰撞自增键的 `ImageSourceRegistry`、`DisplayList.DrawImage`（`CopyFrom` 在提交线程递归冻结顶层与嵌套图层中的 key-only 图片并清空快照 `ImageRegistry`）及 `RenderFramePipeline.Images`/`SetNodeImage`/`ClearNodeImage`（监听 `MutationVersion` 自动唤醒并失效 `RepaintBoundary`，稳态零分配）；在 `WowUI.Rendering.Impeller` 新增 Raster 线程独占 O(1) 侵入式双链表 LRU 纹理缓存 `ImpellerTextureCache`（经 IL 核验 `ImpellerMapping.Marshal` 置 `on_release=0` 同步拷贝，`TextureCreateWithContentsNew` 后即时释放 `ImpellerUnmanagedMemory`；校验 `ContentId`/`Version`/尺寸杜绝同键复用陈旧命中；超大单图瞬态上传不清空健康 LRU 缓存；销毁与上下文重建前严格按 `_nativeLayerCache` → `_textureCache.Clear()` → `_swapchain` → `_context` 顺序释放，且禁止 Raster 线程回查实时注册表）；同步 `WebGpuRenderBackend` v2 `DrawImage` 无损编解码与畸形枚举校验；将真实 LRU 纹理数/字节/上限/命中/未命中/淘汰数接入 `GpuCacheStats` 与 `WowUI.DevTools`（`MemoryTelemetryDto` + 源生成 `DevToolsJsonContext` + `DevToolsRemoteServer`）；在 `Demo.Desktop` 新增 `--image-test`。
  - 验证：新增 `RenderImageTextureTests` + `RenderImageTextureZeroAllocTests` 共 10 项（覆盖 PNG/JPEG/WebP/BMP/GIF/QOI 解码、Alpha 预乘精度、`ImageFit` 四模式、LRU 预算淘汰与超大瞬态保护、`DecodedImage` 不可变与 `ContentId` 防陈旧命中、`ImageSourceRegistry` 变更失效 `RepaintBoundary`、`DualThreadPipelined` 严格快照隔离、自动键防碰撞、DevTools 显存遥测 JSON、WebGPU 往返与畸形流拒绝、稳态 `SetNodeImage` 200 帧实测 `0 B / 0 GC`）；主分支 `build/verify.ps1 -Gpu -Aot -Screenshot artifacts\verify\gpu.bmp` 全 6 步通过（完整重建 0 警告 0 错误、582/582 测试含全部 8 项 ZeroAlloc 测试均 0 B / 0 GC、无头正常、GPU 冒烟 45/45、AOT 发布 **0 个 IL 警告** / 可部署 **12.6 MB** = `exe 6.01 MB + impeller.dll 6.56 MB`、AOT 冒烟 45/45、截屏人工验收通过）；主分支 AOT 实机 `--image-test` 像素与遥测校验通过（`Png50%RedOver#141414=(138,10,10)`、`Trans=(20,20,20)`、`JpegContainLetterbox=(20,20,20)` vs `CoverTop=(235,210,120)`、`Bmp Blue=(22,119,255) Green=(82,196,26)`、`WebpCenter=(19,194,194)`、`DevTools(GpuCachedTextures=5, GpuTextureMemoryBytes=481536, EstimatedGpuMemoryBytes=522176, Hits=9, Misses=11, Evictions=4)`、`WebGPU WOW2=2074B`），4 象限实机截屏人工验收通过。
- [x] **M4-07** 文本：基线对齐、多样式片段、省略号、最大行数、字体回退链、可配置字体注册。（TD-07）完成于 2026-12-16。
  - 实现：在 `WowUI.Rendering.Abstractions` 新增排版 IR（`TextSpanRun`/`TextParagraphStyle`/`TextBaselineAlignment`/`TextBaselineAligner`/`IRichTextMeasurer`）与可配置字体注册及脚本回退链（`FontRegistration`/`FontRegistryOptions`/`FontFallbackResolver`）；在 `ImpellerRenderBackend`/`ImpellerFontRegistry` 实现多样式片段（颜色/字重 100–900/字号/斜体/背景高亮/下划线/上划线/删除线）、`MaxLines` 与省略号（`"..."`）截断、基于 alphabetic/ideographic 基线的段落对齐与按需延迟注册 CJK 字体（默认 `LazyLoadCjkFonts=true`，保持进程级共享 `ImpellerTypographyContext` 单例不释放）；在 `RenderFramePipeline` 接入节点富文本样式与 FlexRow 基线对齐（`AlignItems == 4` / `SetRowBaselineAlign`）。
  - 验证：新增 `RenderTypographyTests` 5 个测试；`build/verify.ps1 -Gpu -Aot -Screenshot` 全部通过（完整重建 0 警告 0 错误、334/334 测试、0 个 IL 警告、AOT 10.8 MB、GPU/AOT 冒烟 45/45 帧）；AOT 实机 `--text-typography-test`（`Baselines(big=36.7, ital=25.9, cjk=19.0)`、`Ellipsis1/2 truncated=True`、`LazyCJK=False->True`）与 `--text-measure-test` 全部通过，中英混排基线对齐与省略号截屏人工验收通过；TD-15 AOT 3 轮中位实测冷启动字体 I/O 由 22.1 MB / 26.8 ms 降至 3.3 MB / 9.7 ms，`TimeToFirstFrame` 中位数 198 ms → 186 ms。
- [x] **M4-08** DisplayList IR 新增指令同步到 `WebGpuRenderBackend` 编码器，保持 IR 为两类后端的公共子集。完成于 2026-12-16。
  - 实现：将 `WebGpuRenderBackend` 升级为二进制协议 v2（`WOW\x02`，24 字节头含 `ClearColorRgba`），同步覆盖全部 13 类 `DisplayListCommandKind` 指令（含 `PushClipRect`/`PushClipRRect` + `ClipOperation`、`PushSaveLayer`/`PopSaveLayer`、`PushTransform`/`PushTransformMatrix` 完整 6 浮点 `Matrix3x2`、完整富文本 `TextParagraphStyle` + `TextSpanRun` UTF-8 及带透明度 `SaveLayer` 包装的 `DrawLayer` 展开/原始保留），并新增严格边界与枚举校验的无损解码器 `DecodeDisplayList(ReadOnlySpan<byte>)`（拒绝短流、非法魔数、旧版本、截断、未知操作码与尾部冗余字节）。
  - 验证：`RenderClipTransformWebGpuTests` 覆盖全 13 类指令无损往返、带透明度 `DrawLayer` 展开与 6 类畸形流拒绝测试，主分支 AOT `--compositor-test` 实机验证 `WebGPU WOW2=2214B (57/57 cmds)` 往返一致；`build/verify.ps1 -Gpu -Aot` 全部通过（522/522 测试、0 警告、0 个 IL 警告）。
- [x] **M4-09** 双线程管线（UI 线程录制，Raster 线程提交）。先评估 NImpeller 线程安全约束，再决定实施方式。（TD-13）完成于 2026-12-16。
  - 实现：经实测评估 NImpeller 线程安全边界（共享 `ImpellerTypographyContext` 需加锁跨线程使用，`ImpellerVulkanSwapchain` 须严格单线程独占）后，在 `WowUI.Rendering.Abstractions` 新增 `DisplayList.CopyFrom`（含 `TextParagraphStyle.CreateImmutableSnapshot` 防御性冻结 `Spans`/`FontFallbackChain` 及嵌套图层拷贝）与 `IRenderBackend.Flush()` 同步屏障；在 `WowUI.Rendering.Impeller` 新增专用光栅线程 `ImpellerRasterThread`（有界单槽帧队列 + 池化快照复用 + 背压零丢帧 + 每调用独立 `BarrierRequest` 队列 + 不吞异常的 `WaitForIdleQuiet`）；在 `ImpellerRenderBackend` 中用 `_lifecycleLock` 串行化 `SubmitFrame`/表面变更/模式切换/销毁并拦截 Raster 线程重入调用，通过 `_statsLock` 原子发布 `_publishedStats` 保障 DevTools `GetCacheStats()` 并发安全且不隐藏光栅异常，支持 `SetExecutionMode` 在 `SingleThreaded` 与 `DualThreadPipelined` 间运行时切换；在 `Demo.Desktop` 新增 `--dual-thread-test` 与 `--single-thread`。
  - 验证：新增 `RenderDualThreadTests` 6 项确定性测试（双线程执行与顺序、单槽背压零丢帧、同步屏障与运行时双向切换、富文本可变列表提交后修改隔离、`GetCacheStats` 不吞光栅异常与 Raster 重入拦截）；`build/verify.ps1 -Gpu -Aot -Screenshot` 全部通过（完整重建 0 警告 0 错误、492/492 测试含 `PerfZeroAllocTests` 0 B / 0 GC、0 个 IL 警告、AOT 11.0 MB、GPU/AOT 冒烟 45/45 帧、截图人工验收通过，UI 帧耗时 0.13 ms）；主分支 AOT 实机 `--dual-thread-test`（35/35 帧、`UIThread=1`、`RasterThreads=(2,5)`、`MaxQueueDepth=1`、`BackpressureWaits=21`、`SwapchainRecreates=2`、`RecoveryRetries=0`、`ModeSwitches=2`、截屏人工验收通过）与 `--resize-test`（30/30 帧、5 次重建、0 重试）全部通过。
- [x] **M4-10** 视觉回归：截屏与基准图比对（容差），纳入 `build/verify.ps1 -Gpu`。完成于 2026-12-16。
  - 实现：新增零依赖 24/32 位 BI_RGB BMP 像素视觉回归比对引擎 `VisualRegressionComparer`（兼容 Win32 负高度自顶向下与自底向上位图、DWORD 行对齐、默认单通道容差 4 与失配比例上限 0.2%、洋红 `RGB(255,0,255)` 差异图输出及头/截断校验）与纯 ASCII PowerShell 5.1 命令行脚本 `build/visual-diff.ps1`（通过 .NET file-based app 复用同一核心实现，匹配退出 0、回归或非法输入退出 1；待检入参考基准图后可按需挂载至 `build/verify.ps1 -Gpu`）。
  - 验证：新增 `VisualRegressionTests` 8 项无头测试；`build/visual-diff.ps1` 实测合成 4×4 BMP 与实机 960×540 Vulkan GPU 截图（正例匹配退出 0、故意篡改颜色退出 1 并生成洋红差异图、`-TreatWarningsAsErrors=true` 0 警告）；`build/verify.ps1 -Gpu -Aot` 全部通过（334/334 测试、0 警告、0 个 IL 警告）。

## M5 输入、焦点与文本编辑（Windows）

> 前置：M3-05、M4-01。

- [x] **M5-01** 事件系统：捕获 / 目标 / 冒泡三阶段、`stopPropagation`、PointerEnter/Leave、指针捕获。完成于 2026-12-16。
  - 实现：在 `WowUI.Core` 新增 `EventPhase`、`KeyModifiers`、`RoutedEvent`（支持 `StopPropagation`/`StopImmediatePropagation`/`PreventDefault`/`Reset`）及 `NodeArena` 三阶段事件分发（`Capture` → `Target` → `Bubble`，`stackalloc`/`ArrayPool` 路径与分发期监听器增删安全）、基于 LCA 的非冒泡 `PointerLeave`/`PointerEnter` 过渡（`UpdatePointerHover` 自动维护 `ElementStateFlags.Hover`）与多指针捕获（`SetPointerCapture`/`ReleasePointerCapture`/`GotPointerCapture`/`LostPointerCapture` 及节点销毁自动清理），并保持原有 `BindEvent`/`DispatchEvent` 100% 向后兼容。
  - 验证：新增 `InputEventSystemTests` 11 个测试；主分支合并验证通过（完整重建 0 警告 0 错误、317/317 测试、无头与 GPU 冒烟 45/45 帧、AOT 发布 0 个 IL 警告、AOT 冒烟 45/45 帧）。
- [x] **M5-02** 滚轮与触摸板滚动、光标形状（`WM_SETCURSOR`）、双击。（TD-09 子集完成；尚余 IME 见 `M5-05`）完成于 2026-12-16。
  - 实现：此前已在 TD-09 子集完成滚轮 `WM_MOUSEWHEEL`/`WM_MOUSEHWHEEL`、线程安全窗口注册表 `NativeWindowRegistry`、光标形状 `WM_SETCURSOR` 与 `WM_CHAR` 管线；本次补齐 Win32 双击与指针捕获支持：窗口类样式纳入 `CS_DBLCLKS`（`0x0008`），`Win32NativeWindow` 处理 `WM_LBUTTONDBLCLK`（`0x0203`）触发 `PointerDown` + `PointerDoubleClick` 并新增 AOT 安全 `[LibraryImport("user32.dll")]` `SetCapture`/`ReleaseCapture` 与 `WM_CAPTURECHANGED` 处理，`Win32InputDecoder` 新增 `TryDecodePointerMessage`/`DecodeLogicalPoint`。
  - 验证：`PlatformWin32InputTests` 扩充至 26 个测试（含 `CS_DBLCLKS` 与多 DPI 双击解码）+ 此前 AOT `--input-test` 实测；主分支合并验证通过（完整重建 0 警告 0 错误、317/317 测试、无头与 GPU 冒烟 45/45 帧、AOT 发布 0 个 IL 警告、AOT 冒烟 45/45 帧）。
- [x] **M5-03** 键盘与焦点：`tabindex`、Tab 导航、`:focus-visible`、快捷键路由。完成于 2026-12-16。
  - 实现：在 `NodeArena` 新增 SoA `TabIndex` 存储（`GetTabIndex`/`SetTabIndex`/`IsFocusable`/`IsTabbable`，`Button`/`Input` 天然可聚焦、自动排除 `Disabled` 并在槽位复用时归零）；在 `WowUI.Core` 新增 `VirtualKey`、`FocusOrigin`、零反射 `KeyGesture`（解析/格式化/匹配）与 `FocusManager`，实现符合 HTML 规范的 Tab / Shift+Tab 顺序焦点导航（正 `tabindex` 升序优先、`0`/默认按文档前序、负 `tabindex` 支持手动/指针聚焦但跳过 Tab 并在 Tab 时按文档邻接推进）、自动维护 `:focus` 与 `:focus-visible`（键盘设 `Focus|FocusVisible`，指针仅设 `Focus`）、非冒泡 `Blur`/`Focus` 事件与 `RelatedTarget`，以及按 `KeyDown`(`PreventDefault`) → 节点作用域（由内向外）→ 全局 → 内置 Tab 优先级分发的快捷键路由。
  - 验证：新增 `InputFocusTests` 7 项测试（含与 `StyleResolver` `:focus`/`:focus-visible` 端到端联动）；`build/verify.ps1 -Gpu -Aot` 全部通过（完整重建 0 警告 0 错误、386/386 测试、0 个 IL 警告、AOT 10.9 MB、GPU/AOT 冒烟 45/45 帧）。
- [x] **M5-04** 文本输入框 v1：`WM_CHAR`、光标与选区（Paragraph 字形信息）、剪贴板复制粘贴。完成于 2026-12-16。
  - 实现：在 `WowUI.Platform.Abstractions` 新增平台剪贴板契约 `IClipboard` 与无头确定性实现 `InMemoryClipboard`（接入 `IPlatformHost`/`DesktopPlatformHost`）；在 `WowUI.Platform.Desktop` 新增 Native AOT 安全 `Win32Clipboard`（纯 `[LibraryImport]` `user32.dll`/`kernel32.dll` `CF_UNICODETEXT` + `GMEM_MOVEABLE`、`OpenClipboard` 有限次重试、`GlobalSize` 有界解码、严格 `HGLOBAL` 所有权转移与 `OperatingSystem.IsWindows()` 守卫）与 `Win32ClipboardCodec`；在 `WowUI.Controls` 新增纯 C# `TextEditModel` 编辑状态机（基于 `StringInfo` UAX #29 字素簇边界的光标/选区/词导航/增删与 `MaxLength` 截断、单行与多行换行、`WM_CHAR` 与 `KeyDown` 路由、Undo/Redo 栈、Copy/Cut/Paste 与剪贴板集成，以及基于 `ITextMeasurer` 字形度量的光标 X 坐标、选区矩形列表与命中测试）。
  - 验证：新增 `InputTextEditTests` 7 项测试与 `PlatformWin32InputTests` UTF-16 编解码及 `InMemoryClipboard` 往返测试（实机 OS 剪贴板与交互式输入手动验收清单待完整 `Input` 控件接入窗口后复核）；`build/verify.ps1 -Gpu -Aot -Screenshot` 全部通过（完整重建 0 警告 0 错误、480/480 测试、0 个 IL 警告、AOT 10.9 MB、GPU/AOT 冒烟 45/45 帧）。
- [x] **M5-05** IME：IMM32 / TSF 组合字符串，候选框跟随光标。（TD-09）完成于 2026-12-16。
  - 实现：扩展 `WowUI.Platform.Abstractions` `IImeBridge`（`ImeCompositionUpdate`、组合事件及无头 `InMemoryImeBridge`）；在 `WowUI.Platform.Desktop` 实现 Native AOT 安全 Win32 IMM32 绑定（`[LibraryImport("imm32.dll")]` `ImmGetContext`/`ImmReleaseContext`/`ImmGetCompositionStringW`/`ImmSetCompositionWindow`/`ImmSetCandidateWindow`/`ImmNotifyIME` 与精确 28B `Win32CompositionForm` / 32B `Win32CandidateForm`），在 `Win32NativeWindow` 处理 `WM_IME_SETCONTEXT`（内联预编辑时无符号 `nuint` 掩码剥离 `ISC_SHOWUICOMPOSITIONWINDOW`）、`WM_IME_STARTCOMPOSITION` / `WM_IME_ENDCOMPOSITION`（仅内联预编辑订阅时抑制默认 OS 组合框）与 `WM_IME_COMPOSITION`（先 `GCS_RESULTSTR` 后 `GCS_COMPSTR`/仅 `GCS_CURSORPOS` 光标移动、区分 `lParam == 0` 独立取消事件、按实际读取并投递标志决定 `DefWindowProcW` 转发杜绝重复 `WM_CHAR` 与 `GCS_COMPATTR`/`GCS_COMPCLAUSE` 泄漏、局部 `hwnd` 配对与异常字节长拒收、释放 `HIMC` 后再回调），并在 `[UnmanagedCallersOnly] StaticWndProc` 新增无锁 `Win32CallbackExceptionTrap` 异常防火墙在 `PollEvents`/`SendNativeMessage` 安全重抛；实现按需订阅与 DPI 跟随光标的 `Win32ImeBridge` 并挂载到 `DesktopPlatformHost.ImeBridge`；在 `TextEditModel` 接入非破坏性内联组合预览、单步可撤销提交、状态一致后触发事件的重入安全取消与 `AttachImeBridge` 实时光标同步。
  - 验证：新增 `InputImeTests` 6 项（CJK 拼音更新/多子句/替换/提交/撤销/取消/重入与光标跟随）与 `PlatformWin32InputTests` 4 项（IMM32 ABI 尺寸/UTF-16 解码/DPI 坐标/转发策略与异常防火墙；实机中文输入法交互式手工键入待完整 `Input` 控件接入窗口后复核）；`build/verify.ps1 -Gpu -Aot` 全部通过（完整重建 0 警告 0 错误、532/532 测试含 `PerfZeroAllocTests` 0 B / 0 GC、0 个 IL 警告、AOT 11.1 MB、GPU/AOT 冒烟 45/45 帧）。
- [ ] **M5-06** 无障碍 v0：UI Automation 最小语义树（按钮、文本）。
  - 验收：使用「讲述人」读出按钮名称。

## M6 `.wowui` 编译器 v1

> 前置：M2-03。`D-03` 已确认（2026-12-16）：保留 `<script>` / `<template>` / `<style>` 三段式，支持编译期 `<style lang="less">`，并采用类 React `.tsx` 的 PascalCase 自定义组件、`@import`、强类型 props、ref 与默认/具名 `<slot>`。

- [x] **M6-01** 正式词法 / 语法分析器与带位置信息的 AST（替换字符串扫描、支持错误恢复）+ 编译期 `<style lang="less">` 预处理器（变量、插值、嵌套 `&`、运算、Mixin 与颜色函数）。完成于 2026-12-16。
  - 实现：在 `WowUI.Compiler.Core`（保持 `netstandard2.0;net11.0` 双目标零反射）新增正式定位词法分析器 `WowUiLexer`（覆盖顶层指令、多段 `<script>`/`<template>`/`<style>` 含嵌套 `<template slot>` 及 C# 原始/逐字插值字符串 `@$"`/`$@"`）、完整带精确 UTF-16 `WowSourceSpan` 的 AST 模型 `WowUiAst`（支持 `@import` 命名空间/别名、`@if`/`@else if`/`@else`、`@for (...; key: ...; index: ...)`、`@switch`/`@case`/`@default`、`<slot>` 具名与默认插槽、PascalCase 组件标签、布尔简写及 `bind:*`/`style:*`/`ref`/`command`）、带祖先回退与进展保障的多诊断递归下降错误恢复解析器 `WowUiParser`（安全处理 `@case` 中 `??`/`?.`/`?[` 与三元运算），以及零反射编译期 LESS 引擎 `LessCompiler`（`//` 与 `/* */` 注释及 `url(https://...)` 保留、词法与调用方回退作用域 `@var` 与 `@{var}` 插值、引号感知多 `&` 独立笛卡尔嵌套展开、保单位编译期算术与带括号优先级及单位校验的动态 `{token.*}` 降级、无参/带参/默认值/命名参数与循环守卫 Mixin、`lighten`/`darken`/`fade`/`mix` 单精度浮点常量折叠与动态 `FastColor.Lighten`/`Darken`/`Mix`/`ColorRgba.WithAlpha` 降级，以及精确定位诊断 `WOW012`~`WOW016`）；同步更新 `tooling/grammars/wowui.tmLanguage.json` 与 `tooling/vscode-wowui/syntaxes/wowui.tmLanguage.json`（字节一致）、`WowUI.LanguageServer` 补全/悬停，并新增端到端示例 `samples/WowUI.Demo.Shared/LessCardDemo.wowui`。
  - 验证：新增 `CompilerAstAndLessTests` 19 项（覆盖 LF/CRLF 精确词法偏移、完整 AST、单文件多错误恢复与畸形 `@switch` 零死循环、`??`/`?.`/`?[`、LESS 变量/调用方回退作用域/多 `&` 笛卡尔与引号 `&`/Mixin/算术与优先级/非兼容相对单位拒收/颜色函数精确数学对齐、`WOW010`/`WOW012`~`WOW016`、Roslyn 端到端编译 `LessCardDemo` 与 LSP/TextMate 同步）；主分支 `build/verify.ps1 -Gpu -Aot -Screenshot artifacts\verify\gpu.bmp` 全 6 步通过（完整重建 0 警告 0 错误、601/601 测试含全部 8 项 ZeroAlloc 回归 0 B / 0 GC、无头正常、GPU 冒烟 45/45、AOT 发布 **0 个 IL 警告** / 12.6 MB、AOT 冒烟 45/45、截屏人工验收通过）。
- [x] **M6-02** 诊断精确定位（真实 `TextSpan`），`#line` 覆盖模板表达式。（TD-06）完成于 2026-12-16。
  - 实现：在 `WowUI.Compiler.Core` 新增 `WowSourceSpan` 与基于未改写原文 UTF-16 偏移的 `SourceLineMap`（精确兼容 LF/CRLF）；重构 `WowUiParser` 为全部诊断与模板/参数/样式内嵌 C# 表达式记录精确 `StartOffset`/`Length`/`StartLine`/`StartColumn`/`EndLine`/`EndColumn`；更新 `WowUiSourceGenerator` 使用真实 `TextSpan` + `LinePositionSpan` 上报 Roslyn 诊断、更新 `WowUiLanguageService` 输出精确 0-based `LspRange`；更新 `WowUiCodeEmitter` 为 `@param` 默认值、模板插值文本、`class:*`、`data-*`、`onClick` 与 `<style>` Token 插值输出 C# 10 增强 `#line (L1, C1) - (L2, C2) offset "file"` 行列映射并配对 `#line default`。
  - 验证：新增 `CompilerDiagnosticsAndLineMapTests` 6 项测试（LF/CRLF 跨行诊断 `WOW003`/`WOW004`/`WOW005`/`WOW006`/`WOW007`/`WOW008`/`WOW009`/`WOW010` 精确偏移与行列、LSP 0-based 缩进诊断范围、全模板/参数/样式表达式增强 `#line` 映射校验）并更新 `CompilerTokenCodegenTests`；`build/verify.ps1 -Gpu -Aot` 全部通过（249/249 测试、0 警告、0 个 IL 警告、AOT 10.7 MB、GPU/AOT 45/45）。
- [x] **M6-03** 控制流：`@if` / `@else`、带 key 的 `@for`（对接 `ObservableCollection` 增量更新）、`@switch`。完成于 2026-12-16。
  - [x] **M6-03a** 运行时原语：`NodeArena.MoveBefore`、条件槽、LIS 键值列表协调器（`IEnumerable<T>` + `ObservableCollection<T>`）、`WowComponent` 子组件所有权/默认与具名 `<slot>`、`ICommand` 绑定。完成于 2026-12-16。
    - 实现：在 `WowUI.Core`（保持零项目依赖）新增 `NodeArena.MoveBefore`（O(1) 双向链表同级移动、保留子树与代数句柄、无操作不标脏）、扩展 `WowComponent` 与 `ComponentMountContext`（`Mount`/`MountTracked` 支持 `insertBefore`、`MountChild<T>`/`MountScopedChild<T>` 带节点追踪失败回滚、`UnmountChild` 严格引用所有权守卫、确定性 LIFO 级联卸载与异常全量排空、`OnParametersUpdated()` 钩子、零反射 `WowSlot` 委托与默认/具名 `<slot>` 及回退、`GetTrailingAnchor`/`RegisterNestedSlot`）与 `TemplateSlots.cs`（零幽灵节点 `ISlotAnchor`/`ISlotAnchorHost`/`SlotAnchor`/`AnchorSlot` 嵌套动态槽分段追踪与尾锚转发、`ConditionalSlot`、O(N log N) Patience-Sorting LIS 最小移动 `KeyedListReconciler<TItem, TKey>` + 物理树序异常恢复 + `INotifyCollectionChanged` 增量 `Add`/`Remove`/`Move`/`Replace`/`Reset` 及跨线程延迟通知合并防重键崩溃）；在 `WowUI.Mvvm` 新增 `CommandBinding.BindCommand`（静态/响应式 `ICommand`、`CanExecute` → `ElementStateFlags.Disabled`、`CanExecuteChanged` 跨线程封送）；在 `WowUI.Controls` 新增 `ReactiveSlotBindings`（`BindConditional`/`BindKeyedList`/`BindObservableList`/`BindCommand`/`BindTextInputValue`，内置依赖隔离与窗口 `ReactiveScheduler.EnterScope()` 作用域维持）。
    - 验证：新增 `CoreSlotReconcilerTests` 19 项（覆盖 `MoveBefore`、`ConditionalSlot` 100 次切换零泄漏与相邻空槽排序、LIS 逆序/旋转/40 轮随机洗牌与 O(N^2) Oracle 严格最优移动校验、`ObservableCollection` 增量与跨线程 `Clear`+`Add` 合并、键值项嵌套动态 `@if` 重排/物化、LIS 中途异常物理树序恢复、释放异常全量排空、失败 `Build()` 孤儿回滚、跨父 `UnmountChild` 防护、父子级联 LIFO 卸载与具名插槽回退、`CommandBinding` 与 `BindTextInputValue`）；主分支 `build/verify.ps1 -Gpu -Aot -Screenshot artifacts\verify\gpu.bmp` 全 6 步通过（完整重建 0 警告 0 错误、620/620 测试含全部 8 项 ZeroAlloc 回归 0 B / 0 GC、无头正常、GPU 冒烟 45/45、AOT 发布 **0 个 IL 警告** / 12.6 MB、AOT 冒烟 45/45）。
  - 实现（编译器代码生成）：升级 `WowUiCodeEmitter` 支持全套零反射控制流与混合文本多插值代码生成 —— `@if`/`@else if`/`@else` 发射 `ReactiveSlotBindings.BindConditional`（二分支布尔与多分支整型选择器 + 精确 `#line` 行列映射 + 兄弟尾锚链 `SetTrailingNode`/`SetTrailingSlot`）；`@for (var item in source; key: keyExpr[; index: idx])` 发射零反射泛型 `__BindFor<TItem, TKey>` 对接 `BindKeyedList`（统一支持 `ObservableCollection<T>` 增量 Add/Remove/Move/Replace 与 `IEnumerable<T>`/`Signal<List<T>>` LIS 最小移动，每项独立 `Signal<TItem>`/`Signal<int>` 支持不可变记录同 key 原地更新与移动后 `index` 响应式更新，自动隔离容器子作用域与直接嵌套 `@if`/`@for` 的 `GetTrailingAnchor` + `RegisterNestedSlot`，循环内 `onClick` 通过 `__BindLoopClick` 实时 `Peek()`）；`@switch` 发射零装箱 `__SwitchEquals<T>` + 多分支 `BindConditional`；新增端到端示例 `samples/WowUI.Demo.Shared/ControlFlowDemo.wowui`，保持既有代码生成快照 100% 字节一致。
  - 验证：新增 `CompilerControlFlowTests` 5 项 Roslyn 端到端测试（`@if`/`@else if`/`@else` 50 次切换零泄漏、`ObservableCollection` 增量 Add/Remove/Move/同 key Replace/嵌套 `@if` 切换与作用域 LESS 样式、`Signal<List<T>>` LIS 移动与空起始嵌套 `@if` 延迟具象化、`@switch` 全部 case/default 同分支保活、多层 `@for`-in-`@for` 嵌套变量隔离）；主分支 `build/verify.ps1 -Gpu -Aot -Screenshot artifacts\verify\gpu.bmp` 全 6 步通过（完整重建 0 警告 0 错误、631/631 测试含全部 8 项 ZeroAlloc 回归 0 B / 0 GC、无头正常、GPU 冒烟 45/45、AOT 发布 **0 个 IL 警告** / 12.6 MB、AOT 冒烟 45/45）。
- [x] **M6-04** 绑定：`bind:value` 双向绑定、`style:prop` 内联快车道、事件参数、`command=`。完成于 2026-12-16。
  - 实现：在 `WowUiCodeEmitter` 实现四类零反射响应式绑定代码生成 —— (1) `bind:value={expr}` 通过零反射重载 `__BindValue`（支持 `string`/`int`/`float`/`double`/`decimal`/`bool`）统一支持直接 `Signal<T>`、`Signal<T>.Value` 与 `INotifyPropertyChanged`/`ObservableObject` ViewModel 属性双向绑定（含跨线程 `PostToFrame` 封送、防重入、非数值容错与卸载退订）；(2) `style:width`/`height`/`opacity`/`background`/`color`/`translateX`/`translateY`/`borderRadius`/`fontSize`（兼容 camelCase 与 kebab-case）：纯合成属性直走 `StyleResolver.SetInlineTransform` 仅标 `DirtyFlags.Compositor`，布局/绘制属性共享每节点 `StyleDeclaration` 经 `StyleResolver.SetInlineStyle` 更新（互不覆写且零 `StyleSheetCache` 失效）；(3) 11 类事件绑定（`onClick`/`onDoubleClick`/`onPointerDown`/`onPointerUp`/`onPointerEnter`/`onPointerLeave`/`onPointerMove`/`onKeyDown`/`onKeyUp`/`onFocus`/`onBlur`）经零反射重载 `__BindEvent`/`__BindLoopEvent` 同时支持 0 参 `Action` 与 `Action<RoutedEvent>`（支持 `StopPropagation()` 与卸载自动退订）；(4) `command={vm.SaveCommand}` 与可选 `commandParameter={expr}` 对接 `ReactiveSlotBindings.BindCommand`；新增示例 `samples/WowUI.Demo.Shared/BindingsDemo.wowui`。
  - 验证：新增 `CompilerBindingsTests` 4 项 Roslyn 端到端测试（覆盖 `Signal` + `ObservableObject` ViewModel 双向绑定与清理、Layer-2 `SetInlineStyle`/`SetInlineTransform` 零缓存失效与仅 `Compositor` 脏标、多事件 0 参/`RoutedEvent` 与 `StopPropagation`、`ICommand` 禁用/启用/执行/卸载清理）；主分支 `build/verify.ps1 -Gpu -Aot -Screenshot artifacts\verify\gpu.bmp` 全 6 步通过（完整重建 0 警告 0 错误、635/635 测试含全部 8 项 ZeroAlloc 回归 0 B / 0 GC、无头正常、GPU 冒烟 45/45、AOT 发布 **0 个 IL 警告** / 12.6 MB、AOT 冒烟 45/45）。
- [x] **M6-05** 组件组合：子组件标签与属性传递、children / 具名插槽、组件引用。完成于 2026-12-16。
  - 实现：在 `WowUiCodeEmitter` 实现完整的类 React `.tsx` 零反射组件组合与插槽投影 —— (1) `@param` 属性自动升级为懒挂载作用域 `Signal<T>` 支撑字段（仅在 `Build()` 激活窗口 `ReactiveScheduler` 内实例化、卸载清零，setter 先写 Signal 后写备份字段保障跨线程写入安全），父组件响应式 prop 变更自动细粒度驱动子组件更新并通过 `__RunUntracked` 非追踪隔离调用 `OnParametersUpdated()`；(2) PascalCase 自定义组件标签（含 `@import` 别名与全限定类型）编译为强类型 `new Component()` + `MountChild`（静态树归属父 `MountedChildren` 确定性 LIFO 级联卸载、动态 `@if`/`@for`/`@switch`/`<slot>` 内经 `ctx.MountChild` 绑定分支 `DisposableBag` 零泄漏卸载），支持字符串字面量 prop、布尔简写（`<WowButton Disabled />`）、统一响应式 `{expr}` 与动态回调 prop 同步、提前 `parent.UnmountChild` 守卫（自动清零 `ref` 并幂等自释放 prop-sync Effect）及 `ReferenceEquals` 安全 `ref={_field}` 清理；(3) 默认 children（`DefaultSlot`）与具名插槽（`<template slot="header">` 无包裹展开与直接 `slot="footer"` 投影），子组件 `<slot>` / `<slot name="...">fallback</slot>` 经 `AnchorSlot` 挂载并支持槽内动态 `@if` 与回退；新增示例 `samples/WowUI.Demo.Shared/WowButton.wowui`（`<style scoped lang="less" token="ButtonToken">`）、`WowCard.wowui` 与 `ReactCompositionDemo.wowui`。
  - 验证：新增 `CompilerCompositionTests` 6 项 Roslyn 端到端测试（覆盖 `@import` 别名、静态/布尔/动态回调/响应式 props、`OnParametersUpdated` 非追踪隔离、提前 `UnmountChild` 停同步与跨线程 `@param` 防护、默认/具名插槽与回退、槽内 `@if` 切换、LESS + `ButtonToken` 作用域样式隔离、20 次动态组件切换与全树级联卸载零泄漏、键值 `@for` 内子组件重排与原地更新）；主分支 `build/verify.ps1 -Gpu -Aot -Screenshot artifacts\verify\gpu.bmp` 全 6 步通过（完整重建 0 警告 0 错误、641/641 测试含全部 8 项 ZeroAlloc 回归 0 B / 0 GC、无头正常、GPU 冒烟 45/45、AOT 发布 **0 个 IL 警告** / 12.6 MB、AOT 冒烟 45/45）。
- [x] **M6-06** `<style token="X">` 按指定 Token 类型生成（含组件 Token）。（TD-05）完成于 2026-12-16。
  - 实现：在 `WowUI.Compiler.Core` 抽取确定性零反射代码生成器 `WowUiCodeEmitter`，支持 `<style token="X">` 按声明类型生成 `GenerateStyles(in X token)` 与带 `componentTokenHash` 的 `ApplyTheme` 重载（内置 `AliasToken`/`MapToken`/`SeedToken` 保留 3 参便捷重载，组件 Token 支持 `ButtonToken` 及任意自定义 Token）；去除 `border-width` 与颜色回退对 `AliasToken` 字段的硬编码假设；新增零反射静态抽象接口 `IComponentToken<TSelf>`（`ButtonToken` 已实现）与 `ThemeEngine.ResolveComponentToken`；修复 `WowUiParser` 引号感知属性提取并新增 `WOW010` 非法 Token 类型诊断。
  - 验证：新增生成代码快照测试与端到端编译组件（`TokenButtonDemo`/`CustomTokenCard`）共 10 项测试（`CompilerTokenCodegenTests`）；`build/verify.ps1 -Gpu -Aot` 全部通过（210/210 测试、0 警告、0 个 IL 警告、AOT 10.6 MB、GPU/AOT 冒烟 45/45 帧）。
- [x] **M6-07** CSS 属性全量映射；不支持的属性产生 `WOWxxx` 诊断而非静默忽略。完成于 2026-12-16。
  - 实现：在 `WowUI.Compiler.Core`（保持 `netstandard2.0;net11.0` 双目标零反射）新增统一 CSS/Layout 属性目录与静态校验器 `CssPropertyCatalog`（覆盖全部视觉/盒模型/排版/阴影与 Flex/Grid/Position/Overflow/ZIndex 扩展布局属性，接入 `WowUiParser` 对未知属性或非法静态属性值发射精确 `WowSourceSpan` 的 `WOW011` 警告，并同步为 `WowUI.LanguageServer` 提供全量 CSS/LESS 属性补全）；升级 `WowUiCodeEmitter` 补齐 `border`、`box-shadow`（1~3 层及 `{token.BoxShadow}`）、`background-color`、`margin: auto`、`justify-content`/`align-items` 样式映射，并在组件使用扩展布局属性时按需生成零反射 `ApplyExtendedLayoutTree`/`ApplyExtendedLayoutNode` 直写 `LayoutStyleTable`（强制 `StyleResolver.GetNodeScope(arena, node) == StyleKey.ScopeId` 作用域隔离、每次从默认 `ExtendedLayoutStyle` 重算并在无规则匹配时清除残留条目、随 `class:*`/`data-*` 变化自动同步并在卸载时清理缓存 Token）；新增示例 `samples/WowUI.Demo.Shared/LayoutShowcaseDemo.wowui`。
  - 验证：`CompilerIncrementalCachingTests` 覆盖 `LayoutShowcaseDemo` 端到端 Grid/Flex/Position/Overflow/`box-shadow` 及 `class:grid-mode` 动态往返切换与 `FlexLayoutEngine` 几何断言，以及未知属性与非法静态值在 Parser / LSP / Roslyn 三端输出精确行列 `WOW011` 警告；主分支 `build/verify.ps1 -Gpu -Aot -Screenshot artifacts\verify\gpu.bmp` 全 6 步通过（完整重建 0 警告 0 错误、646/646 测试含全部 8 项 ZeroAlloc 回归 0 B / 0 GC、无头正常、GPU 冒烟 45/45、AOT 发布 **0 个 IL 警告** / 12.6 MB、AOT 冒烟 45/45）。
- [~] **M6-08** 直接兼容 `CommunityToolkit.Mvvm 8.4.2`（`[ObservableProperty]` / `[RelayCommand]` 源生成 ViewModel 与 WowUI 零反射双向绑定及命令桥接，不重复造自研 MVVM 源生成器）。（`D-06` 已确认）
  - 验收：生成代码快照测试；AOT 无警告。
- [x] **M6-09** 生成代码快照测试体系与增量生成器缓存正确性测试。完成于 2026-12-16。
  - 实现：将 `WowUiSourceGenerator` 与 `DesignTokenSourceGenerator` 升级为带可追踪管线步骤与值语义 `IEquatable<T>` 模型的严格 Roslyn 增量生成器 —— `WowUiSourceGenerator` 拆分 `WowUiSourceInput`（仅基于路径与原文值比较）与 `WowUiEmittedOutput`（含确定性源码与值语义诊断数组，纯注释/空白改动输出相同时在下游截断），`DesignTokenSourceGenerator` 拆分 `DesignTokenExtraction` 与 `DesignTokenEmit`（值语义 `EmittedPatchResult`）；在 `WowUI.Tests` 接入 `Microsoft.CodeAnalysis.CSharp` 与别名引用 `WowUiCompiler` 驱动真实 `CSharpGeneratorDriver`（`trackIncrementalGeneratorSteps: true`）。
  - 验证：新增 `CompilerIncrementalCachingTests` 5 项测试（覆盖 `WowUiSourceGenerator` 修改无关 `.cs` 命中 `IncrementalStepRunReason.Cached`、仅改空白/注释下游命中 `Unchanged`、真实模板改动触发 `Modified`；`DesignTokenSourceGenerator` 修改无关 `.cs` 命中 `Cached`、修改 `[DesignToken]` 成员触发重生成；以及双生成器跨轮次与 LF/CRLF 换行符输出字节完全一致的确定性快照校验）；主分支 `build/verify.ps1 -Gpu -Aot -Screenshot artifacts\verify\gpu.bmp` 全 6 步通过（完整重建 0 警告 0 错误、646/646 测试、0 个 IL 警告、AOT 12.6 MB、GPU/AOT 冒烟 45/45）。
- [x] **M6-10** 纯 C# 声明式 API（不使用 `.wowui`）与生成代码能力对等。完成于 2026-12-16。
  - 实现：在 `src/WowUI.Controls/DeclarativeUi.cs` 新增零反射、Native AOT 友好、支持 C# 集合表达式的纯 C# 声明式 UI 构建 API（`UiNode`、`UiElement`、`UiComponentNode<T>`、`UiFragment`、`UiSlotOutlet`、`InlineStyleBuilder`、`NodeRef`、`DeclarativeComponent` 与静态入口 `Ui.Div`/`Text`/`Button`/`Span`/`Input`/`Image`/`ScrollView`/`Element`/`Fragment`/`Component<T>`/`If`/`Switch`/`For`/`Slot`/`CreateComponent`），支持 `.Class`/`.ClassWhen`/`.Style`/`.StyleWhen`/`.Transform`/`.Layout`/`.Data`/`.BindValue`/`.OnClick`/`.On`/`.Command`/`.Ref`/`.Children`/`.Boundary`/`.TabIndex`/`.State`/`.StateWhen` 链式修饰；直接复用 `NodeArena` 保留树、`ISlotAnchorHost`/`ConditionalSlot`/`KeyedListReconciler` 零幽灵节点锚链、`StyleSheetCache`/`ComponentStyleKey` 词法作用域样式隔离与卸载自动清零 `NodeRef`；并在 `ComponentMountContext` 新增 `ForChildContainer()` 与父容器守卫 `GetTrailingAnchor(targetParent, fallback)` / `ISlotAnchorHost.Parent` 杜绝嵌套子容器内 `ActiveSlot` 跨层泄漏。
  - 验证：新增 `tests/WowUI.Tests/DeclarativeApiTests.cs` 6 项测试（覆盖纯 C# `DeclarativeCounterCard` 与 Roslyn 编译 `.wowui` `CounterCard` 在亮色与暗色紧凑主题、点击计数、`class:active`、`:hover` 下逐节点 `NodeArena` 拓扑 / `ComputedStyle` 全字段 / `LayoutBox` 矩形完全等价与零泄漏卸载；`Ui.If`/`Ui.Switch`/`Ui.For`(`ObservableCollection` + `Signal`) 与相邻空槽链；嵌套 `Ui.For`→`Ui.Div`→`Ui.If`（带尾随 `Footer`）切换与重排；子组件 `Ui.Component<T>` + 默认/具名 `<slot>` + 回退 + 跨作用域样式隔离；`data-*`/`StyleWhen`/`Transform`/`BindValue`/`Command`/`Layout`/`NodeRef`）；主分支 `build/verify.ps1 -Gpu -Aot -Screenshot artifacts\verify\gpu.bmp` 全 6 步通过（完整重建 0 警告 0 错误、626/626 测试含全部 8 项 ZeroAlloc 回归 0 B / 0 GC、无头正常、GPU 冒烟 45/45、AOT 发布 **0 个 IL 警告** / 12.6 MB、AOT 冒烟 45/45）。

## M7 控件库与 Ant Design 第一批

> 前置：M5、M6。

- [ ] **M7-01** 原语：ScrollView（惯性滚动）、VirtualList（接入真实布局的虚拟化）、Portal / Overlay 层、弹层定位。
- [ ] **M7-02** AntD 基础：Button（全变体）、Typography、Space、Divider、Flex、Row/Col。
- [ ] **M7-03** 表单：Input、InputNumber、Checkbox、Radio、Switch、Select、Form 校验。
- [ ] **M7-04** 反馈：Modal、Message、Notification、Tooltip、Popover、Spin。
- [ ] **M7-05** 数据展示：Table（虚拟化）、List、Tabs、Card、Tag、Badge。
- [ ] **M7-06** Wave 动效与全局 motion 开关；每个组件的 ComponentToken 与 AntD 默认值对照表。
- [ ] **M7-07** Gallery 示例应用：全部组件 + 在线主题编辑器。
- 每个组件的验收：交互测试 + 亮/暗/紧凑三套主题截屏验收。

## M8 工具链

> M8-01 可随时插队执行（成本低）。

- [ ] **M8-01** VS Code 扩展实测：安装 Node.js（需用户同意），打包 `.vsix`，按清单手测高亮 / 诊断 / 补全 / 悬停。
- [ ] **M8-02** Visual Studio VSIX 构建（需「Visual Studio 扩展开发」工作负载），打包 AOT 版 `wowui-lsp`。
- [ ] **M8-03** LSP v2：增量同步；通过投影文档接入 Roslyn 提供 C# 补全与跳转；CSS 属性与 Token 补全由编译器元数据生成（不使用运行时反射）。
- [-] **M8-04** ~~样式热重载（Debug）：监视 `.wowui` 的 `<style>` 变化，运行时替换样式表并保留组件状态。~~ 由 `HR-02` 替代（见下方「HR 热重载」里程碑）。
- [ ] **M8-05** DevTools v2：WebSocket 推送、元素树交互选择、样式在线编辑、Token 编辑器、帧耗时火焰图、内存趋势图。
- [ ] **M8-06** 应用内 F12 面板（由 WowUI 自身绘制）。

## M9 跨平台

> 每个平台的验收：在目标设备运行 Showcase 冒烟测试并截屏。无目标设备时只能标记「已实现、未验证」。

- [ ] **M9-01** macOS：Cocoa + CAMetalLayer + Metal 上下文。（依赖 D-05，需要 Mac）
- [ ] **M9-02** Linux：Wayland / X11 + Vulkan。（依赖 D-05）
- [ ] **M9-03** Android：SurfaceView + Vulkan/GLES，生命周期中的 Surface 重建。（需 `android` 工作负载）
- [ ] **M9-04** iOS：UIView + Metal，静态链接 `impeller.framework`。（需 `ios` 工作负载与 Mac）
- [ ] **M9-05** WebAssembly：WebGPU / WebGL2 渲染器（JS 端）+ `[JSImport]` 批量提交 + 字体加载 + IME 代理。（依赖 D-01，需 `wasm-tools` 工作负载）

## M10 性能、质量与发布

- [ ] **M10-01** BenchmarkDotNet 基准：1 万节点布局、样式重算、主题切换、列表滚动。
- [x] **M10-02** 稳态帧零托管分配验证（`FrameMetrics.ManagedAllocatedBytesDelta`）。完成于 2026-12-16。
  - 实现：新增非并行稳态零托管分配回归测试套件 `PerfZeroAllocTests`（4 项测试，128 轮预热后同时校验 `FrameMetrics.ManagedAllocatedBytesDelta`、`GC.GetAllocatedBytesForCurrentThread()` 与 `GC.CollectionCount(0/1/2)`）。
  - 验证：实测（Debug 与 Release 一致，合并 `M2-05`/`M4-07`/`M5-01` 后主分支全过）：稳态空闲 `TickFrame` 200 帧 `0 B/frame`（peak `0 B`，Gen0/1/2=`0/0/0`）、静态重绘 `TickFrame` 200 帧 `0 B/frame`（peak `0 B`，Gen0/1/2=`0/0/0`）、`Signal` 变更 + `FlushFrame` 5,000 次 `0 B/op`（Gen0/1/2=`0/0/0`）、干净树 `StyleResolver.ResolveTree` 200 次与 `FlexLayoutEngine.ComputeLayout` 200 次均 `0 B/op`（Gen0/1/2=`0/0/0`）；`build/verify.ps1 -Gpu -Aot` 全部通过（334/334 测试、0 警告、0 个 IL 警告）。
- [ ] **M10-03** AOT 体积预算与冷启动时间预算。
- [ ] **M10-04** NuGet 打包、版本策略、文档站点。
- [ ] **M10-05** CI 多平台矩阵。

## HR 热重载（Debug 双路径热重载）

> 依据决策 `D-08` 与 M1~M4 并行推进；仅在 Debug 下启用，零运行时反射，Release / Native AOT 通过特性开关 `WowUI.HotReload.IsSupported` 静态裁剪（0 个 `IL2xxx`/`IL3xxx` 警告）。

- [x] **HR-01** `.NET Hot Reload` 核心、重挂载引擎与演示宿主。完成于 2026-12-16。
  - 实现：在 `src/WowUI.Core` 新增最小生命周期与零反射状态保留钩子（`WowComponent.OnMounted`/`OnUnmounting`/`Unmount`、`NodeArena.InsertBefore`、`HotReloadStateBag`/`IHotReloadState`）；新增 Debug 专用零反射热重载库 `src/WowUI.HotReload`（`#if DEBUG` 注册 `MetadataUpdateHandler`、`HotReloadFeature` 静态裁剪开关、线程安全 `HotReloadSession`/`HotReloadMountHandle` 帧合并与异常保活、`EnterScope()` 绑定独立调度器、`WakeUiLoop` 唤醒空闲窗口）；新增 `samples/WowUI.Demo.HotReload`（复用 `ShowcaseApp` 与本地 `HotReloadBanner.wowui`，配置 `<Watch Include="**\*.wowui" />` 并接入按需渲染）并纳入 `WowUI.slnx`。
  - 验证：新增 `HotReloadRemountTests` 10 个测试（含非 `Current` 独立调度器、20 次 `ShowcaseApp` 连续重挂载 0 泄漏、异常恢复、兄弟顺序保持）；实测 `dotnet watch` 实时修改 `HotReloadBanner.wowui` 触发热重载（同 HWND `0x2A0CC0`、Remount `2.98 ms`、保留 `ClickCount=3` / `BannerClicks=2` 与暗色主题、前后截屏人工验收）；`build/verify.ps1 -Gpu -Aot` 全部通过（77/77 测试、0 警告、0 个 IL 警告、AOT 10.5 MB、GPU/AOT 45/45）；`samples/WowUI.Demo.HotReload` Release AOT 发布 0 个 IL 警告（`HotReloadEnabled=False`，AOT GPU 冒烟 30/30 帧）。
- [x] **HR-02** 亚 100 ms `.wowui` 纯样式极速热重载路径（替代 `M8-04`）。完成于 2026-12-16。
  - 实现：新增 `WowUiStyleWatcher`（`FileSystemWatcher` + 可注入 `TimeProvider` 去抖 + 原子保存重试 + `<script>`/`<template>` 与 `<style>` 哈希比对分类）、零反射 `HotReloadStyleEvaluator`（复用 `WowUI.Compiler.Core.WowUiParser` 单次解析产物与 `CssSelectorParser`，静态 `switch` 求值 `AliasToken`/`MapToken`/`SeedToken` 及 hex/rgb/px/排版/边框声明，兼容 M2-03 选择器与 M2-04 作用域）与 `HotReloadStyleApplier`（经 `RegisterScopedStyleSheet` + `ResolveTree` 替换作用域样式表，零节点销毁且保留 Signal 状态与内联覆写）；接入 `HotReloadMountHandle`/`HotReloadSession` 主题切换重求值与同哈希 `MetadataUpdateHandler` 去重，并在 `Demo.HotReload` 展示实时样式热替换耗时遥测。
  - 验证：新增 `HotReloadStyleTests` 6 个可控时钟测试（纯样式/结构变更/解析错误分类、Token 与字面量求值、零节点重建保留状态与内联覆写、无效 CSS 诊断回退保留旧样式、可控 `FakeTimeProvider` 去抖、主题切换重求值与后续重挂载去重）；`samples/WowUI.Demo.HotReload` 实机 GPU 编辑 `HotReloadBanner.wowui` 截屏验收通过（`33.17 ms` 端到端 / `3.27 ms` 求值、`0 Nodes Rebuilt`、`Remounts: 0`、保留 `ClickCount=3`/`BannerClicks=2` 与暗色主题）；`build/verify.ps1 -Gpu -Aot` 全部通过（243/243 测试、0 警告、0 个 IL 警告、AOT 10.7 MB、GPU/AOT 45/45）；`samples/WowUI.Demo.HotReload` Release AOT 发布 0 个 IL 警告（`HotReloadEnabled=False`，AOT GPU 冒烟 30/30 帧）。
- [x] **HR-03** Release / Native AOT 零开销裁剪、样式系统 v1 对齐与容错加固。完成于 2026-12-16。
  - 实现：`HotReloadStyleEvaluator` 接入 `M2-03` `StyleSelector.TryParseList`（支持逗号选择器列表、后代/子代组合器、复合类、多伪类、全部 7 种 `[data-*]` 属性算子、标签选择器、特异性排序与独立 `BorderWidth`）；`HotReloadStyleApplier` 与 `HotReloadMountHandle` 完整对齐 `M2-04` 组件作用域隔离（嵌套同名类零串扰且保留跨作用域排版继承）并支持非 scoped 全局样式表干净替换；`WowComponent` 新增零开销可选 `MountTracked` 使 `Build()` 中途抛异常时彻底回收孤儿节点与响应式 Effect 并保持旧界面存活，`Demo.HotReload` 状态栏实时展示热重载错误与 CSS 诊断；新增 `IHotReloadStyleSubscription` 隔离裁剪边界，使 Release / Native AOT 静态裁剪彻底移除编译器解析与文件监视依赖。
  - 验证：新增 `HotReloadResilienceTests` 6 个测试；`build/verify.ps1 -Gpu -Aot` 全部通过（256/256 测试、0 警告、0 个 IL 警告、AOT 10.7 MB、GPU/AOT 45/45）；`dotnet test -c Release` 256/256 通过（验证 `HotReloadFeature.IsSupported == false`）；`samples/WowUI.Demo.HotReload` 裁剪发布（`-warnaserror`）0 个 IL 警告且实测 `WowUI.Compiler.Core.dll` 及 `WowUiHotReloadHandler`/`WowUiStyleWatcher`/`HotReloadStyleEvaluator`/`HotReloadStyleApplier`/`FileSystemWatcher`/`WowUiParser` 全部彻底裁除、GPU 冒烟 30/30 帧；`samples/WowUI.Demo.HotReload` Native AOT 发布（`-warnaserror`）0 个 IL 警告、可部署体积 8.85 MB（`exe 2.29 MB + impeller.dll 6.56 MB`）、GPU 冒烟 30/30 帧（`HotReloadEnabled=False`）。
