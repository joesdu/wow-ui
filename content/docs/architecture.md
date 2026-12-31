# WowUI 框架架构规划与技术设计蓝图

> **目标定位**：基于 **.NET 11 / C# 15**、**Native AOT / WASM-AOT 优先**、采用**全六端统一可插拔硬件 GPU 渲染引擎架构（`D-13` / `D-14`）**——桌面、移动与 WebAssembly 全 6 端（`WowUI.Desktop` / `WowUI.Mobile` / `WowUI.Browser`）统一默认搭载零外部原生动态库依赖的 **`WowUI.Rendering.Gpu`（`1x` 单采样解析 SDF 硬件 GPU 引擎：Windows Direct3D 11 + DirectWrite + 预编译 DXBC、macOS/iOS Metal + CoreText、Linux/Android OpenGL ES 3.0 + `mmap` `.ttc`/COLR TrueType、WebAssembly WebGL 2.0 + `Canvas2D` 原生系统字体图集，桌面常态 `< 100 MB` 内存、Android NativeAOT APK `5.70 MB`、WASM `0 KB` 字体下载）**，同时支持按需一行切换独立包 **`WowUI.Rendering.Impeller`（Flutter Impeller，`builder.UseImpeller()`）**、**`WowUI.Rendering.Web`（Skwasm / SkiaSharp，`builder.UseSkiaWasm()`，`D-01`）** 或自定义 `IWowUIRenderBackendFactory`（`builder.UseRenderBackend(...)`）的全平台（**Windows / macOS / Linux / Android / iOS / WebAssembly**）高性能声明式 UI 框架。提供 **React 风格声明式组件（`.wowui`）+ 对标 Ant Design 的 Design Token 驱动 CSS-in-C# / Token 化 CSS 样式系统 + 编译期零反射 MVVM / R3 首选（Rx.NET 兼容，`D-02`）响应式数据绑定**。六端实现与构建细则另见 [CROSS_PLATFORM.md](CROSS_PLATFORM.md)。

---

## 1. 核心设计哲学与架构决策

在同时满足「类似 React 的开发体验」、「CSS 样式系统」、「MVVM + Rx 响应式」、「Native AOT」和「120fps 原生渲染性能」五个目标时，最容易陷入的性能陷阱是：**直接照搬 Web 浏览器的运行时机制（运行时 CSS 字符串解析 + 运行时全量 Virtual DOM Diff + 反射绑定）**。

WowUI 确立以下 **五项核心架构原则**：

1. **React 语法外壳，细粒度响应式内核（SolidJS / Leptos 思想）**
   - 开发层采用类似 React JSX 的 `.wowui` 声明式组件语法；
   - **编译期**通过 Roslyn Incremental Source Generator 将 `.wowui` 拆分为「静态保留节点骨架（Retained Tree）」与「动态绑定槽（Fine-Grained Reactive Slots）」；
   - 状态变更时直接执行 **$O(1)$ 精准局部更新**，避免每帧分配大量 Virtual DOM 对象导致的 GC 停顿；仅在条件分支/列表变更时启用轻量级 Keyed Reconciler。
2. **AOT 零反射（Zero Reflection, Zero IL Emit）**
   - 完整兼容 .NET 11 `<PublishAot>true</PublishAot>` 与全量裁剪（Trimming）；
   - `.wowui` 模板、CSS 样式表、MVVM 绑定路径（`vm.User.Name`）全部在编译期生成强类型 C# 15 代码，杜绝运行时 `PropertyInfo` 反射与 `Expression.Compile()`。
3. **全六端统一可插拔零卡顿 GPU 渲染（`D-13` / `D-14`：`WowUI.Rendering.Gpu` 默认 + `Impeller` / `SkiaWasm` 按需）**
   - 桌面、移动与浏览器全 6 端统一默认通过零第三方原生库依赖的 `WowUI.Rendering.Gpu` 直连 Direct3D 11（预编译 SM 5.0 DXBC 内嵌 PE `.rdata`）+ DirectWrite、macOS/iOS Metal + CoreText、Linux/Android OpenGL ES 3.0 + `mmap` TrueType（支持 `.ttc` 与 `COLR`/`CPAL` v0）及浏览器 WebGL 2.0 + `Canvas2D` 原生系统字体图集（`0 KB` 字体下载），将桌面应用物理内存压入 **30–65 MB（`< 100 MB`）**、Android NativeAOT APK 压至 **`5.70 MB`**；
   - 同时保留独立按需包 `WowUI.Rendering.Impeller`（`builder.UseImpeller()`）与 `WowUI.Rendering.Web`（`builder.UseSkiaWasm()`，启用时均自动通过特性开关将未用默认引擎静态裁剪至 0 字节），并通过 `IWowUIRenderBackendFactory`（`builder.UseRenderBackend(...)`）开放自定义渲染引擎接入。
4. **面向数据的紧凑内存模型（Data-Oriented UI Tree）**
   - 借鉴 ECS / Arena 思想，将布局盒、脏标记、变换矩阵、树拓扑索引存储在连续结构体数组中（`NodeId` 句柄），替代传统 WPF/Avalonia 庞大的重型 `DependencyObject` 对象图，大幅提升 CPU Cache 命中率并压低 GC 压力。
5. **Token 驱动的 CSS-in-C# 样式引擎（对标 Ant Design，零字符串开销）**
   - 默认 `box-sizing: border-box`，主打 **Flexbox + CSS Grid + Absolute/Fixed 定位**，放弃 `float`、`table-layout` 等浏览器历史包袱；
   - 采用 **Seed → Map → Alias → Component Token** 三层派生体系与哈希缓存（对标 `@ant-design/cssinjs`），但因为 WowUI 自持原生渲染引擎，**彻底免除了 Web CSS-in-JS 拼接字符串 → 注入 `<style>` → 浏览器重解析 CSSOM 的性能损耗**，直接求值为强类型二进制样式表，兼顾动态换肤、组件态切换与极速渲染。

---

## 2. 总体分层架构

```mermaid
flowchart TD
    subgraph DX["开发层与编译工具链 (Build-Time / AOT)"]
        WOWUI[".wowui 单文件组件 (JSX + C# 15 + Token CSS)"]
        CS["纯 C# 15 组件 / CSS-in-C# 样式工厂 / ViewModel / Rx"]
        GEN["Roslyn Incremental Source Generator (WowUI.Compiler)"]
        CSSC["Token-CSS 编译器 (CSS -> 强类型 StyleFactory & TokenPatch)"]
        MVVMC["Compiled Binding & MVVM 生成器"]
    end

    subgraph CORE["WowUI 核心运行时 (Managed .NET 11 Native AOT)"]
        REACTIVE["统一响应式内核 (Glitch-Free Signals + Rx.NET / R3 + MVVM 桥接)"]
        THEME["Design Token 引擎 (Seed/Map/Alias/Component + ThemeHash 缓存池)"]
        TREE["保留元素树与节点 Arena (Retained UI Tree + Keyed Reconciler)"]
        STYLE["双层样式引擎 (Token 共享 StyleSheet + 高频动态 Inline 槽)"]
        LAYOUT["纯 C# 原生布局引擎 (Flexbox + CSS Grid + Relayout Boundary)"]
        INPUT["事件与输入系统 (HitTest / 冒泡捕获 / 焦点 / IME / 无障碍)"]
    end

    subgraph RENDER["可插拔渲染抽象层与全平台后端 (6 Targets, D-13)"]
        PIPELINE["帧渲染管线 (Layer Tree + DisplayList IR + IWowUIRenderBackendFactory SPI)"]
        GPURENDER["WowUI.Rendering.Gpu (默认 1x 解析 SDF 引擎: D3D11+DWrite / Metal / GLES3)"]
        NIMPELLER["WowUI.Rendering.Impeller (按需 NImpeller / 移动端默认)"]
        WEBRENDER["WowUI.Rendering.Web (Skwasm / Skia WASM 首选, 保留 WebGPU 二进制兼容)"]
        PAL["平台抽象层 PAL (Win / Mac / Linux / Android / iOS / Browser)"]
        GPU["原生 GPU (D3D11 / Metal / Vulkan / GLES3) & 浏览器 GPU (WebGPU / WebGL2)"]
    end

    WOWUI --> GEN
    CS --> GEN
    GEN --> CSSC
    GEN --> MVVMC
    CSSC --> THEME
    THEME --> STYLE
    MVVMC --> REACTIVE

    REACTIVE -->|"O(1) 精准属性写入 / 动态样式槽"| TREE
    REACTIVE -->|"动态主题 / Token 变更"| THEME
    INPUT -->|"交互事件 / 伪类状态"| REACTIVE
    INPUT -->|"Hover / Focus 脏标记"| STYLE
    TREE --> STYLE
    STYLE --> LAYOUT
    LAYOUT --> PIPELINE
    PIPELINE -->|"桌面默认 / 跨端轻量"| GPURENDER
    PIPELINE -->|"按需 UseImpeller / 移动端"| NIMPELLER
    PIPELINE -->|"WebAssembly 端"| WEBRENDER
    GPURENDER --> GPU
    NIMPELLER --> GPU
    WEBRENDER --> GPU
    PAL -->|"Surface / Vsync / 生命周期"| PIPELINE
    PAL -->|"触控 / 键鼠 / IME / 安全区"| INPUT
```

---

## 3. `.wowui` 单文件组件语法与编译原理

### 3.1 `.wowui` 语法设计

`.wowui` 融合了 **React TSX 的直观表达力**、**Vue/Svelte SFC 的组件内聚性** 以及 **C# 15 的强类型安全**。同时，任何 `.wowui` 都会编译为标准 C# 15 类，因此框架**天然同时支持 `.wowui` 与纯 C# 代码构建 UI**。

示例 `UserCard.wowui`：

```xml
@namespace MyApp.Components
@using System.Reactive.Linq
@using MyApp.ViewModels

<!-- 组件参数 / 强类型 ViewModel 绑定 -->
@param UserProfileViewModel ViewModel { get; set; }
@param Action<string>? OnSelect { get; set; }

<script>
// 纯 C# 15 逻辑区：可混合局部细粒度 State、MVVM ViewModel 与 Rx/R3 流
private readonly State<bool> _isExpanded = UseState(false);

// 将 ViewModel 的 Rx 流直接映射为受组件生命周期自动管理的只读 Signal
// 组件卸载时自动 Dispose，杜绝内存泄漏
private ReadOnlySignal<string> _liveStatus =>
    UseObservable(
        ViewModel.StatusStream
            .Throttle(TimeSpan.FromMilliseconds(100), WowUiScheduler.Frame),
        initialValue: "离线"
    );

private void ToggleExpand() => _isExpanded.Value = !_isExpanded.Value;
</script>

<template>
  <div class="card" class:expanded={_isExpanded.Value} onClick={ToggleExpand}>
    <div class="header">
      <img class="avatar" src={ViewModel.AvatarUrl} />
      <div class="meta">
        <!-- 静态编译的 MVVM 路径绑定（零反射） -->
        <text class="name">{ViewModel.DisplayName}</text>
        <!-- Rx 流响应式绑定（自动订阅 + O(1) 精准更新该 Text 节点） -->
        <text class="status">{_liveStatus.Value}</text>
      </div>
      <!-- Two-way 绑定 + MVVM ICommand -->
      <input class="note-input" bind:value={ViewModel.QuickNote} placeholder="输入备注..." />
      <button class="btn-primary" command={ViewModel.SaveCommand}>保存</button>
    </div>

    <!-- 条件分支：编译为轻量 Switch/Conditional Slot -->
    @if (_isExpanded.Value) {
      <div class="tags">
        <!-- Keyed 列表渲染：支持 ObservableCollection 增量 Diff -->
        @for (var tag in ViewModel.Tags; key: tag.Id) {
          <span class="tag" onClick={() => OnSelect?.Invoke(tag.Id)}>{tag.Label}</span>
        }
      </div>
    }
  </div>
</template>

<style scoped token="UserCardToken">
.card {
  display: flex;
  flex-direction: column;
  gap: {token.MarginSM};
  padding: {token.PaddingMD};
  background: {token.ColorBgContainer};
  border: 1px solid {token.ColorBorderSecondary};
  border-radius: {token.BorderRadiusLG};
  transition: transform {token.MotionDurationMid} {token.MotionEaseInOut}, background {token.MotionDurationFast};

  &:hover {
    background: {token.ColorBgElevated};
    transform: translateY(-2px);
  }

  &.expanded {
    border-color: {token.ColorPrimary};
  }
}

.header {
  display: flex;
  align-items: center;
  gap: {token.MarginSM};
}

.name {
  font-size: {token.FontSizeLG};
  font-weight: {token.FontWeightStrong};
  color: {token.ColorText};
}

.tags {
  display: flex;
  flex-wrap: wrap;
  gap: {token.MarginXXS};
}
</style>
```

### 3.2 Roslyn 编译期转换机制（零运行时模板解析）

`WowUI.Compiler` 作为 **Roslyn Incremental Source Generator** 挂载在 MSBuild 构建管线中，监听所有 `.wowui`（通过 `<AdditionalFiles Include="**/*.wowui" />`）：

1. **词法与语法解析**：使用自研零分配手写递归下降解析器将 `.wowui` 拆分为 `DirectiveAST`、`CSharpScriptSpan`、`TemplateAST`、`CssAST`。
2. **依赖与绑定静态分析**：
   - 自动识别 `{ViewModel.DisplayName}` 为 `INotifyPropertyChanged` 属性链，生成零反射的 `PropertyObserver`；
   - 自动识别 `{_isExpanded.Value}` / `{_liveStatus.Value}` 为 Signal 读取，包裹进细粒度 `EffectSlot`；
   - 所有静态节点（属性、固定 class、固定文本）生成一次性常量初始化代码。
3. **Token-CSS 编译为强类型 CSS-in-C# 工厂**：
   - `<style scoped token="UserCardToken">` 中的嵌套 CSS 与 `{token.*}` 表达式在编译期被直接翻译为一个**无反射、零字符串解析的强类型 `GenStyle(UserCardToken token)` 工厂函数**；
   - 选择器（`.card`、`&:hover`、`&.expanded`）全部降级为整型 `CssAtom` 与位掩码；运行时按 `(ThemeHash, ComponentId, ComponentTokenHash)` 查表缓存，相同主题下所有同类组件共享同一份 `StyleSheetHandle`。
4. **C# 15 代码生成示例（概念示意）**：

```csharp
// 由 WowUI.Compiler 自动生成 (UserCard.wowui.g.cs)，100% Native AOT 安全
partial class UserCard : WowComponent
{
    // 编译期由 <style scoped token="UserCardToken"> 生成的强类型 CSS-in-C# 工厂
    private static ResolvedStyleSheet __GenStyles(in UserCardToken token)
    {
        var b = new StyleSheetBuilder(ScopeId_UserCard);
        b.Rule(ClassAtom_Card)
            .Display(Display.Flex).FlexDirection(FlexDirection.Column)
            .Gap(token.MarginSM).Padding(token.PaddingMD)
            .Background(token.ColorBgContainer)
            .Border(1f, BorderStyle.Solid, token.ColorBorderSecondary)
            .BorderRadius(token.BorderRadiusLG);
        b.Rule(ClassAtom_Card, state: ElementStateFlags.Hover)
            .Background(token.ColorBgElevated)
            .Transform(Transform2D.TranslateY(-2f));
        b.Rule(ClassAtom_Card, extraClass: ClassAtom_Expanded)
            .BorderColor(token.ColorPrimary);
        // ...其余规则
        return b.Build();
    }

    protected override void Build(ref RenderContext ctx, ref DisposableBag disposables)
    {
        // 0. 按当前 ConfigProvider 作用域哈希缓存并订阅 Token 样式表（同主题 10,000 个实例仅求值 1 次）
        var styleHandle = ctx.UseTokenStyle<UserCardToken>(StyleKey_UserCard, __GenStyles);

        // 1. 直接在 Arena 中分配紧凑保留节点，绑定 StyleSheetHandle（4 字节句柄）
        var card = ctx.CreateElement(ElementTag.Div, styleHandle, Classes_Card);
        ctx.BindEvent(card, EventKind.Click, ToggleExpand);

        // 2. 细粒度响应式槽：仅更新 expanded class 位掩码，不重建子节点
        ctx.BindEffect(ref disposables, () =>
            ctx.ToggleClass(card, ClassAtom_Expanded, _isExpanded.Value));

        var nameText = ctx.CreateText(card, Classes_Name);
        // 3. 编译期零反射 MVVM 绑定：直连 INotifyPropertyChanged
        ctx.BindProperty(ref disposables, ViewModel,
            static vm => vm.DisplayName, nameof(UserProfileViewModel.DisplayName),
            value => ctx.SetText(nameText, value));

        var statusText = ctx.CreateText(card, Classes_Status);
        // 4. Signal / Rx 绑定：状态变更时 O(1) 更新文本并标记局部 Layout/Paint 脏位
        ctx.BindEffect(ref disposables, () =>
            ctx.SetText(statusText, _liveStatus.Value));

        // 5. 条件槽与 Keyed 列表槽
        ctx.CreateConditionalSlot(card, ref disposables,
            condition: () => _isExpanded.Value,
            thenBranch: (ref RenderContext sub, ref DisposableBag subDisp) =>
            {
                var tagsDiv = sub.CreateElement(ElementTag.Div, __Styles.ScopeId, Classes_Tags);
                sub.CreateKeyedListSlot(tagsDiv, ref subDisp,
                    source: ViewModel.Tags,
                    keySelector: static t => t.Id,
                    itemBuilder: /* ... */);
            });
    }
}
```

> [!TIP]
> **充分利用 .NET 11 & C# 15 特性**：
> - **C# 15 Union Types & Closed Hierarchies**：用于定义 `CssValue`（`Px | Percent | Auto | Fr | Var`）、`RenderCommand`、`InputEvent`、`PatchOp`，实现零装箱（Zero-Boxing）和编译器穷尽检查。
> - **C# 15 Collection Expression Arguments**：让纯 C# 声明式构建 UI 树时语法更简洁自然（如 `new Stack([ ..items ])`）。
> - **增量构建提速**：配合 .NET 11 默认启用的 Warm MSBuild Server 与增量 Source Generator，单文件 `.wowui` 编辑重编延迟可控制在百毫秒级。

### 3.3 C+D 组件语法、多源样式、SVG 编译与双向互操作架构

在保留经典三段式 `.wowui` 100% 向后兼容的基础上，编译器、样式引擎、热重载与语言服务统一支持 **C+D `@component` 声明形式**、**编译期 `.svg` 矢量直导** 与 **纯 C# `DeclarativeComponent` ↔ `.wowui` 双向无缝混用**（完整语法与 `WOW021`–`WOW031` 诊断规范见 [WOWUI_SYNTAX.md](WOWUI_SYNTAX.md)）：

1. **项目导出索引与按依赖切片增量缓存（`WowUiSourceGenerator`）**：
   - 将单文件生成升级为值等价 Roslyn 增量管线（`SourceInput` → `ExportHeader` → `StyleInput` / `SvgInput` → `CodeBehindInfo` → `ScopedInput` → `EmittedOutput` / `SvgEmittedOutput`）；
   - `ExportHeader` 仅抽取命名空间、显式导出名（如 `index.wowui` 导出 `OwnerPage`）、参数签名、静态 `<slot name="...">` 与路径导入，屏蔽实现体与样式内容变更；`ScopedInput` 按单个组件实际引用的外部文件与同名 `partial` 代码后置切片，确保修改无关 `.cs`、未引用的 `.css`/`.less`/`.svg` 或其他组件样式/实现体时命中 Roslyn 增量缓存；
   - 严格校验项目相对路径 `@import`（存在性 `WOW021`、防越界/绝对路径/远程 URI `WOW022`、跨平台大小写 `WOW023`、重复样式 `WOW024`、非法扩展或递归样式导入 `WOW025`、重名导出 `WOW026`、别名歧义 `WOW027`），路径失败时绝不退回全局同名组件；
   - 配套 `WowUiInteropAnalyzer` 在编译期对用户 C# 代码与 `#line` 映射后的 `.wowui.g.cs` 校验互操作契约（如禁止将异步 `Func<Task>`/`async () => ...` 赋给同步 `void` 事件属性，报 `WOW029`；静态插槽不匹配报 `WOW030`）。
2. **多源样式来源与统一作用域（Multi-Source Style Origins）**：
   - 单个组件可同时组合多份外置 `@import "*.css"` / `"*.less"` 与本地 `<style>` 块，按「外部导入声明顺序 → 内嵌块最后」独立编译（LESS 变量与 Mixin 不跨文件泄漏），并保留每条规则的原始文件路径、行列与来源序元数据（用于精准诊断、DevTools 溯源与 `#line` 映射）；
   - 全来源共享该组件单一 Design Token 类型（默认 `AliasToken`，纯外置样式可通过空 `<style scoped token="CardToken"></style>` 指定组件 Token）；C+D 组件默认启用 `scoped` 作用域隔离。
3. **多目录热重载样式与 SVG 依赖监视（`WowUiStyleWatcher`）**：
   - Debug 样式热重载从单文件扩展为依赖图驱动的多目录监视（含跨目录共享 `.css`/`.less`/`.svg`、编辑器原子替换保存与重命名），样式文件变更时仅重求值受影响组件的有序多源样式表，完整保留保留树节点、输入框文本与焦点；语法错误时保留最后一次有效样式不中断预览，组件结构、`@import` 目标或导入 `.svg` 变更时自动校验 `WOW031` 并转交结构热更新路径。
4. **编译期 `.svg` 子集编译与运行时 SVG 双路径**：
   - **编译期零 XML 路径（Native AOT 优先）**：`SvgAssetParser`（`WowUI.Compiler.Core`，`netstandard2.0;net11.0` 双目标，禁止 DTD/XXE）解析 UI SVG XML 子集（`<path>`、`<rect>`、`<circle>`、`<ellipse>`、`<line>`、`<polyline>`、`<polygon>`、嵌套 `<g>` 属性继承、内联 `style` 与 2D 仿射 `transform` 预烘焙）并产出精准行列 `WOW031`；`WowUiSourceGenerator` 维护**纯路径 `svgIndex`**（仅存原始/规范路径而不含 XML 正文，修改 `.svg` 内容时仅重编该 SVG 组件，导入它的 `.wowui` 保持 100% 增量缓存命中），并仅对实际被 `.wowui` 导入的 `.svg` 发射 `WowUI.Generated.Svg.*` 强类型 `WowComponent`（进程级静态共享 `SharedSpec`、零 `System.Xml` 运行时依赖，暴露 `Size`/`Width`/`Height`/`Color`/`Rotate`/`ClassName`/`OnClick` 响应式属性）。
   - **运行时动态 SVG 路径**：对于网络或配置动态下发的 SVG 文本，`SvgDocumentParser`（`WowUI.Style`，禁用 DTD/外部实体解析器并限制最大文档长度，零反射）配合 `SvgIcon` / `Ui.Svg`（内置线程安全 256 项有界 LRU 缓存与 `viewBox` 等比缩放）安全转换为 GPU `NodeVectorPathSpec`。
5. **纯 C# `DeclarativeUi` 控制流与声明式体验增强**：
   - `UiChildrenBuilder` 支持在 `Ui.Div("cls", b => { ... })`、`Ui.If(..., b => { ... })` 等语句块中直接书写标准 C# `if`/`for`/`foreach`/`switch` 与局部变量，所有容器/构建器自动跳过可空 `UiNode?` 并提供零分配单例 `Ui.Empty`；
   - `Ui.Dynamic` 提供锚点隔离的局部响应式逃生舱（求值阶段追踪控制流读取的 Signal，挂载阶段 `RunUntracked` 隔离内部细粒度 `Effect` 防止外层重挂载）；
   - `Ui.ForReactive` 在 `KeyedListReconciler` 之上向回调注入每项独立 `IReadOnlySignal<TItem>` 与 `IReadOnlySignal<int>` 实现原地无重建更新；泛型 `Ui.Switch<TValue>` 基于值相等比较保持同分支子树存活，辅以 `Ui.Repeat`/`Ui.Each` 静态展开，达成与 `.wowui` 控制流一致的零反射性能与人体工学体验。

---

## 4. 统一响应式架构：Signals + MVVM + Rx.NET / R3

为了同时兼容 React 局部状态、传统 MVVM、以及 Rx 流式编程，WowUI 内部采用 **「单核多前端」** 的响应式架构：

```mermaid
flowchart LR
    subgraph Sources["三种开发者编程范式"]
        S1["React 风格局部状态: State / Computed / Effect"]
        S2["MVVM: ViewModel (INPC / ObservableCollection / ICommand)"]
        S3["响应式流: Rx.NET (IObservable) / R3 (Observable)"]
    end

    subgraph Kernel["WowUI Glitch-Free 响应式内核"]
        GRAPH["Push-Pull Signal DAG (无毛刺拓扑调度)"]
        SCHED["WowUiFrameScheduler (对齐 Vsync 批量合帧)"]
        LIFE["Component DisposableBag (卸载自动退订)"]
    end

    subgraph Target["保留树局部变更"]
        PATCH["精确节点属性/样式/文本 Patch"]
        KEYED["Keyed LIS 列表增量更新 / 虚拟化"]
    end

    S1 --> GRAPH
    S2 -->|"编译期零反射适配器"| GRAPH
    S3 -->|"UseObservable / FrameScheduler"| GRAPH
    GRAPH --> SCHED
    LIFE -.->|"Unmount 清理"| GRAPH
    SCHED --> PATCH
    SCHED --> KEYED
```

### 4.1 统一底层：零分配 Push-Pull Signal 图
- 采用类似 Alien-Signals / Preact Signals 的 **Push-Pull 拓扑脏标记**机制：
  - 写入状态时仅向下游推送 `MaybeDirty` 标记（Push），**绝不立即重复计算菱形依赖（Glitch-Free）**；
  - 在当前帧 Vsync 到来前的 `FlushReactive` 阶段统一按拓扑顺序批量求值（Pull）并合批写入节点，避免一帧内多次无意义重绘。

### 4.2 MVVM 编译期零反射支持
- 提供内置源生成器特性：`[ObservableProperty]`、`[ComputedProperty]`、`[RelayCommand]`（也可无缝兼容 `CommunityToolkit.Mvvm`）；
- **编译期绑定路径**：对于 `{vm.Order.Customer.Name}`，生成器会静态展开每一层 `INotifyPropertyChanged` 订阅，当 `Order` 替换时自动解绑旧 `Order` 并重绑新 `Order`，**完全不依赖反射**；
- **集合增量同步**：针对 `ObservableCollection<T>` 与 `DynamicData` 的 `IChangeSet<T>`，直接响应 `Add / Remove / Move / Replace` 事件操作 Keyed 节点槽，无需全量 Diff。

### 4.3 Rx.NET 与 R3 的已确认双轨选型（`D-02` 已确认）

> [!IMPORTANT]
> **关于 `R3` 与 `System.Reactive`（Rx.NET）的工程权衡与最终决策（`D-02`）**：
> 传统的 `System.Reactive` 设计早于 Native AOT 时代，其内部大量依赖 `IScheduler`、泛型深层展开以及部分历史动态代码路径，在严格 Native AOT 裁剪下更容易引入体积与堆分配负担。
> 而现代 .NET 生态中的 **R3** 是专为 Native AOT 与高性能帧循环打造的零分配响应式库，使用 `TimeProvider` 与 `FrameProvider` 替代了笨重的 `IScheduler`，且无 `ThreadPool` 依赖，天然适配单线程 WebAssembly。

WowUI 已正式确认 **双轨策略（`D-02`）**：
1. **`WowUI.Reactive.R3`（官方首选推荐主轴）**：
   - **三端统一宿主集成（`builder.UseR3()`）**：基于平台无关 `WowUIContext.RegisterFrameDriver` 与 `RenderFramePipeline.FrameActivePredicate`，在 Desktop（含多窗口）、Mobile、Browser 三端自动为每个窗口挂载隔离的 `WowUiR3FrameProvider`（经 DI 与 `R3Ambient` 暴露）。有活跃帧算子时在每帧 `ReactiveFlush` 之前同帧推进（零 1 帧滞后），无活跃项时自动回到 0% CPU 空载休眠，并默认将 R3 未处理异常桥接至 `UiAsyncRuntime.ReportUnhandledException`。
   - **双向桥接与零泄漏组件人体工学**：支持 `Observable<T>` ↔ `Signal<T>` 双向转换（`ToSignal` / `BindToSignal` / `Signal.ToObservable` / `Computed.ToObservable` / `ToReadOnlyReactiveProperty`）、版本守卫无回环的 `ReactiveProperty<T>` 双向同步（`BindTwoWay` / `ToTwoWaySignal`）、完整状态流容器 `R3StreamState<T>`（`ToStreamState` 跟踪 `Value`/`HasValue`/`EmissionCount`/`LastError`/`IsFaulted`/`IsCompleted`）、跨线程帧作用域封送 `ObserveOnFrame`、帧同步算子（`IntervalFrame`/`TimerFrame`/`EveryUpdate`/`DebounceFrame`/`ThrottleFirstFrame`/`ThrottleLastFrame`/`DelayFrame`/`ChunkFrame`）、支持 `Drop`/`Switch`/`Sequential`/`Parallel` 的 `WowR3AsyncCommand` 与 `IReadOnlySignal<bool>.ToReactiveCommand`，以及 `WowComponent` 的 `AddTo(this)` / `UseObservable` / `UseReactiveProperty` / `UseTwoWayReactiveProperty` / `UseStreamState` / `UseFrameProvider`（`WowUiCodeEmitter` 已全限定 `global::WowUI.Core.DisposableBag` 以原生兼容 `.wowui` 中的 `@using R3;`）。
   - **交互示例**：参见基于 `WowUI.ArcDesign` 构建的四页签演示应用 `samples/WowUI.Demo.R3Arc`。
2. **`WowUI.Reactive.Rx`（官方兼容包）**：为已有基于 `System.Reactive`（Rx.NET / ReactiveUI）的业务代码库提供零编译警告、100% 完整可用的兼容适配，内置支持可控 `TimeProvider` 与每窗口作用域的 `WowUiRxFrameScheduler` 与 `IObservable<T>.ToSignal` 桥接。

---

## 5. 基于 Design Token 的 CSS-in-C# 样式体系与原生布局引擎

为支持后续无缝迁移 **Ant Design（antd v5/v6 架构）**，并解决主题热切换、局部嵌套换肤、组件变体状态管理与运行时动态调优，WowUI 的样式系统彻底升级为 **「Token-First CSS-in-C#」** 架构。

### 5.1 为什么原生 CSS-in-C# 比 Web CSS-in-JS 快一个数量级？

Web 端 `@ant-design/cssinjs` / Emotion 的主要开销在于：**JS 对象 → 拼接巨量 CSS 字符串 → 插入 `<style>` DOM → 浏览器 C++ 重新解析 CSS 文本与重算 CSSOM**。
而 WowUI 自持渲染引擎，完全跳过字符串序列化与浏览器解析：样式工厂函数直接产出**强类型、紧凑连续的二进制规则表（`ResolvedStyleSheet`）**，兼具 CSS-in-JS 的极致动态表达力与原生 AOT 的零开销性能。

### 5.2 对标 Ant Design 的三层 Design Token 派生体系

```mermaid
flowchart LR
    SEED["1. SeedToken (设计基因: ColorPrimary / BorderRadius / FontSize / MotionUnit)"]
    ALG["可组合派生算法 Algorithm (Default / Dark / Compact / 自定义)"]
    MAP["2. MapToken (色阶梯度 1-10 / 控件高度梯度 / 圆角与阴影体系)"]
    ALIAS["3. AliasToken (语义别名: ColorLink / ColorBgContainer / ControlOutline)"]
    COMP["4. ComponentToken (组件专属 Token: ButtonToken / TableToken / InputToken)"]
    CACHE["ThemeHash 样式缓存池 (ThemeHash + CompId + CompTokenHash -> StyleSheetHandle)"]

    SEED --> ALG
    ALG --> MAP
    MAP --> ALIAS
    ALIAS --> COMP
    COMP -->|"同类组件仅求值 1 次"| CACHE
```

1. **三层 + 组件级 Token 强类型模型（Native AOT 零反射）**：
   - **`SeedToken`**：极简核心设计基因（主色、成功/警告/错误色、基础字号、基础圆角、线框模式、动效单位）；
   - **`ThemeAlgorithm`（支持数组管道组合）**：纯函数 `MapToken Derive(in SeedToken seed, in MapToken? prev)`，内置 `DefaultAlgorithm`、`DarkAlgorithm`、`CompactAlgorithm`，支持类似 AntD 的 `[DarkAlgorithm, CompactAlgorithm]` 自由叠加；内置高性能零分配色彩运算库（移植 `@ant-design/fast-color` 与 HSV 10 阶色板算法）；
   - **`AliasToken` & `ComponentToken`**：为每个组件（如 `Button`、`Input`、`Table`）提供专属 Token 派生钩子（`InitComponentToken(in AliasToken)`），允许在 `<ConfigProvider>` 中精准覆盖单个组件样式而不污染全局。
2. **AOT 零反射部分覆盖难题破解（Source-Generated `TokenPatch`）**：
   - JS 中 `{ ...parentToken, colorPrimary: '#1677ff' }` 依赖动态对象展开，在 C# Native AOT 下若用反射合并会导致裁剪报错。
   - **WowUI 解决方案**：给 Token 类型标注 `[DesignToken]`，由 Roslyn Source Generator 自动生成对应的强类型 `SeedTokenPatch` / `ButtonTokenPatch`（字段类型为零装箱结构体 `Optional<T>`，精确区分「未设置」与「显式覆盖」）以及静态 `ApplyTo(ref Token)` 合并代码，写法依然极简：

```csharp
// 嵌套 ConfigProvider：主页面亮色，侧边栏局部暗色 + 紧凑 + 定制按钮圆角（100% Native AOT 零反射）
<ConfigProvider Theme={new ThemeConfig {
    Algorithm = [ThemeAlgorithm.Dark, ThemeAlgorithm.Compact],
    Token = new SeedTokenPatch { ColorPrimary = Color.FromHex("#722ED1") },
    Components = [new ButtonTokenPatch { BorderRadius = 20f }]
}}>
    <Sidebar />
</ConfigProvider>
```

### 5.3 双写法统一与 AntD 迁移直通车

WowUI 将两种样式书写方式统一编译到同一个底层引擎，开发者按场景自由选用：

1. **写法一：`.wowui` 内嵌 Token-CSS（业务页面开发首选）**
   - 在 `<style scoped token="MyToken">` 中编写标准嵌套 CSS 语法，直接通过 `{token.ColorPrimary}` 引用强类型 Token（见 3.1 节示例），编译期零成本翻译为强类型 `StyleFactory`。
2. **写法二：纯 C# CSS-in-C# 样式工厂（迁移 Ant Design 组件库首选）**
   - 当迁移 AntD 的 `Button` / `Table` / `Select` 等存在大量 `variant × color × size × status` 组合与循环规则生成的复杂组件时，直接用纯 C# 编写 `GenComponentStyleHook<ButtonToken>`，借助循环、条件分支与 C# 15 表达式几乎可 **1:1 迁移 AntD 的 `style/index.ts`**：

```csharp
public static class ButtonStyles
{
    public static readonly ComponentStyleKey Key = ComponentStyleKey.Register("AntButton");

    public static ResolvedStyleSheet Generate(in ButtonToken token)
    {
        var css = new StyleSheetBuilder(Key.ScopeId);

        css.Rule(Atom.Btn)
            .Display(Display.InlineFlex).AlignItems(Align.Center).JustifyContent(Justify.Center)
            .Height(token.ControlHeight).PaddingInline(token.PaddingInline)
            .FontSize(token.ContentFontSize).BorderRadius(token.BorderRadius)
            .Transition(CssProp.Background | CssProp.BorderColor | CssProp.Color, token.MotionDurationMid);

        // 类似 AntD 循环生成 Primary / Default / Dashed / Danger × Hover / Active / Disabled 状态矩阵
        css.Rule(Atom.Btn, extraClass: Atom.BtnPrimary)
            .Background(token.ColorPrimary).Color(token.PrimaryColor)
            .When(ElementStateFlags.Hover, r => r.Background(token.ColorPrimaryHover))
            .When(ElementStateFlags.Active, r => r.Background(token.ColorPrimaryActive))
            .When(ElementStateFlags.Disabled, r => r
                .Background(token.ColorBgContainerDisabled)
                .Color(token.ColorTextDisabled));

        return css.Build();
    }
}
```

### 5.4 双层样式架构：共享主题缓存 + 高频动态样式快车道

为了兼顾「全局换肤极速」与「单个元素实时动态调整（如拖拽宽高、颜色拾取器、跟手动画）」，运行时严格划分两层样式通道：

| 层次 | 适用场景 | 缓存与更新机制 | 性能表现 |
| :--- | :--- | :--- | :--- |
| **Layer 1: Token 缓存样式表 (`StyleSheetHandle`)** | 主题切换（亮/暗/紧凑/品牌主色）、组件静态与伪类状态（`:hover`/`:focus`/`:disabled`）、变体（`size`/`variant`） | 按 `(ThemeHash, CompKey, CompTokenHash)` 缓存；切换主题时仅对**已挂载的组件种类（约 20–50 种）**重新求值，**而非遍历数万个节点**；所有同主题组件共享 4 字节句柄 | 切换全局主题 < 1~2ms，支持实时拖动调色盘 120fps 换肤 |
| **Layer 2: 节点级高频动态样式 (`InlineStyleSlot`)** | 单个元素的实时动态属性（`style:width={splitWidth}`、`style:transform={TranslateX(x)}`、`style:background={customColor}`） | 通过细粒度 Signal 直写节点的 `InlineStyleBuffer`，**绝不触发 StyleSheet 重建或缓存失效** | $O(1)$ 零分配局部更新，0 GC |

**样式变更分级脏标记（避免无意义全屏重排）**：
每个 CSS 属性在引擎内部都带有一位静态分类掩码，动态样式或主题变化时按影响范围精准触发管线：
- **`CompositorOnly`（`transform`、`opacity`）**：跳过 Layout 与 DisplayList 重录，直接更新合成层 GPU 矩阵；
- **`PaintOnly`（`color`、`background`、`border-color`、`box-shadow`）**：**完全跳过布局（Zero Relayout）**，仅重录受影响 `RepaintBoundary` 的 `DisplayList` —— 这使得亮/暗主题与配色切换极快；
- **`LayoutAffecting`（`width`、`padding`、`font-size`、`gap`，如切换 `CompactAlgorithm`）**：仅标记受影响子树 `DirtyLayout` 并止步于 `RelayoutBoundary`。

### 5.5 CSS / LESS 能力边界与 AntD 专项支持
- **核心 CSS 支持（`CSS-01`~`CSS-05` 全面补齐）**：
  - **布局与盒模型**：Flexbox（含 `flex`/`flex-flow` 简写、`align-items`/`align-self: baseline`）、CSS Grid（含 `grid-template-areas`/`grid-area`、`repeat(auto-fit|auto-fill, ...)`、`grid-auto-flow: dense`、`place-*` 简写）、`display: flex | inline-flex | grid | inline-grid | none`、`box-sizing: border-box | content-box`、`aspect-ratio`、`position: static | relative | absolute | fixed | sticky`、`z-index`、`gap`/`row-gap`/`column-gap`、单边与简写 `padding-*`/`margin-*`（含单边 `auto`）、`overflow`/`overflow-x`/`overflow-y`。
  - **视觉、排版与颜色**：W3C 148 命名颜色 + Hex/RGB(A)/HSL(A) + `currentColor`、四边独立 `border-width`/`border-color`/`border-style`（`solid`/`dashed`/`dotted`/`double`/`none` 原生 GPU/Skia 真渲染）、四角独立 `border-*-radius`、`outline`/`outline-offset`、`box-shadow`（1~3 层）、`backdrop-filter: blur(<px>)`（全平台 `1x` GPU 级联降采样双线性高斯实时毛玻璃 + 圆角 SDF 裁剪，以及 Skia/Impeller 背景滤镜）、线性/径向渐变、`visibility`/`pointer-events`/`cursor`、`font-style`/`text-decoration*`/`text-transform`/`letter-spacing`/`word-break`/`overflow-wrap`/`text-shadow`/`text-align`/`white-space`/`text-overflow`；所有静态属性均经 `CssPropertyCatalog` 严格校验，非法值报 `WOW011` 杜绝静默回退为零。
  - **单位、数学、变量与响应式**：`px`/`%`/`em`/`rem`/`vw`/`vh`/`vmin`/`vmax`、任意嵌套 `calc()`/`min()`/`max()`/`clamp()`（经 `CssMathExpressionRegistry` 句柄化，保持 `CssLength` 纯 `unmanaged` 零 GC 扫描）、运行时继承 `--*` 自定义属性与 `var(--name, fallback)`、`@media` 响应式查询（含 Media Queries Level 4 范围语法、`prefers-color-scheme`/`prefers-reduced-motion` 及 `RenderFramePipeline` 自动视口同步）。
  - **动画与变换**：`transform`（`translate`/`scale`/`rotate`/`skew`/`matrix` 多函数组合 + `LayoutStacking` 逆矩阵命中测试）、`transform-origin`、`transition` 及 4 项展开属性、`@keyframes`（样式表挂载自动注册）与 `animation` 及 8 项展开属性（含 `animation-play-state: paused` 原地暂停）以及 AntD **Wave 水波纹与 `Motion = false` 全局降级**。
  - **选择器与层叠优先级**：`#id`（含模板 `id` 属性）、类/标签/通配/`[data-*]`、后代/子/兄弟（`+`/`~`）组合器、状态伪类（`:hover`/`:active`/`:focus`/`:focus-visible`/`:focus-within`/`:disabled`/`:enabled`/`:checked`/`:selected`/`:loading`/`:dragging`/`:drag-over`）、结构与函数伪类（`:first-child`/`:last-child`/`:only-child`/`:empty`/`:nth-child()`/`:nth-last-child()`/`:not()`/`:is()`/`:where()`）以及 `!important` 级联优先级。
- **LESS 预处理器支持（`CSS-06` 全面升级）**：作用域变量与插值（`@var` / `@{var}` / `@@var`）、嵌套与 `&` 笛卡尔展开、`@media` 嵌套冒泡、跨文件 `@import`（含 `(reference)` / `(multiple)`、外部模块隔离与组件内联 `<style lang="less">` 共享作用域）、Mixin 重载/模式匹配/Guards（`when`/`and`/`not`/`default()`）/可变参数（`@arguments`/`@rest...`）/ `.mixin() !important`、Detached Rulesets、Namespaces（`#ns > .btn()`）、Maps（`#colors[primary]`/`@map[key]`）、属性合并（`+:`/`+_:`）、转义（`~""`/`e()`）及完整标准 LESS 颜色/混合模式/数学/逻辑/列表/字符串/类型函数库（`lighten`/`darken`/`fade`/`mix` 保持与运行时 `FastColor` 精确一致）。
- **刻意裁剪**：`float`、`clear`、CSS `table` 布局、伪元素（`::before`/`::after`）及 `@container`/`@supports`（编译期给出明确诊断提示）。

### 5.6 原生布局引擎：为什么推荐「纯 C# SIMD + Arena 布局引擎」？

NImpeller 仅负责 GPU 渲染和段落文本排版（`Paragraph`），**不包含 CSS 布局算法**。在布局引擎选型上有两条路线：

1. **路线 A：通过 FFI 绑定 Rust 的 Taffy 或 C++ 的 Yoga**
   - *优点*：开箱即用，算法成熟。
   - *致命隐藏瓶颈*：**文本测量回调（Measure Callback）的双重跨边界乒乓开销**。布局 Flexbox/Grid 时，遇到文本节点必须调用 NImpeller 的 `ParagraphBuilder.Layout(maxWidth)` 获取固有宽高；如果布局在 Rust/C++ 中运行，每测量一个文本节点就会发生 `C# -> Native Layout -> 回调 C# -> Native Impeller -> 返回 C# -> 返回 Native Layout` 的高频跨界调用，不仅难以内联优化，还会增加 Native AOT 多平台编译和分发 Rust/C++ 静态库的复杂度。
2. **路线 B（强烈推荐）：纯 C# 15 实现 Taffy 架构风格的 Flexbox + Grid 布局引擎（`WowUI.Layout`）**
   - 直接运行在 .NET 11 Native AOT 与 WASM-AOT 中，与 `NodeArena` 共享连续结构体数组，**零 FFI 边界开销**；
   - **全六端零跨编译负担**：一份纯 C# 代码直接编译覆盖 Windows/macOS/Linux/Android/iOS/WebAssembly，无需为 9+ 种原生 ABI（含 iOS 静态库与 Emscripten WASM）维护 Rust/C++ 交叉编译和产物体积膨胀；
   - 可利用 `System.Runtime.Intrinsics`（SIMD `Vector128<float>`）加速几何矩阵与盒模型计算；
   - **增量重排（Incremental Layout）与 Relayout Boundary**：仿照 Flutter 机制，当一个节点尺寸固定（如 `width: 300px; height: 200px` 或 `contain: layout`）时自动成为重排边界，其内部文本变化不会向上冒泡触发全屏重排；
   - **测量缓存（Layout Cache）**：类似 Taffy 的 9-slot 测量缓存，避免嵌套 Flex 容器在二次测量时出现指数级退化（$O(2^n) \to O(n)$）。

### 5.7 零分配 `font-family` 继承链路与 `FontIcon` 图标字体路由

为支持自定义字体栈与第三方图标字体（如 Segoe Fluent Icons、Material Icons、FontAwesome、Iconfont）且不破坏帧热路径 `0 B / 0 GC` 约束，WowUI 建立端到端原子化字体族链路：

1. **原子驻留表（`FontFamilyAtomRegistry`，`WowUI.Core`）**：将规范化后的 CSS `font-family` 字符串大小写不敏感地驻留为 16 位 `ushort` 原子（`0` = 未设置/默认），写入加锁去重，热路径 `Resolve(ushort)` 保证 **100% 无锁、$O(1)$、零分配**。
2. **样式继承与布局传递**：`StyleResolver` 将 `font-family`（来自 CSS 规则、`style:fontFamily`/`style:font-family` 或 `InlineStyleBuilder.FontFamily`）写入 `NodeVisualStyle.FontFamilyAtom`，并随 `InheritedPropertyFlags.FontFamily` 沿保留树增量向下继承；`FlexLayoutEngine` 在文本测量时零分配解析 `FontFamilyAtom` 并透传至 `TextMeasureRequest.FontFamily`。
3. **管线段落样式缓存与图标字形路由**：`RenderFramePipeline` 维护按字体族与对齐方式键控的不可变 `TextParagraphStyle` 缓存（`_fontFamilyStyleCache` / `_fontFamilyAlignedStyleCache`），避免每帧重建段落样式对象；`FontFallbackResolver` 在脚本分段时识别显式注册为 `FontScriptCoverage.Symbol` 的专用图标字体及 Unicode BMP 私用区（`U+E000..U+F8FF`）字形，确保 `FontIcon` / `Ui.FontIcon` 在纯图标与中英混排文本中均精准命中目标字形面。

### 5.8 延迟 CSS 百分比维度传递（`StylePercentDimensions`）

当组件样式中存在 `width: 100%`、`height: 50%` 或 `width: calc(50% - 10px)` 时，样式解析阶段（`StyleResolver.ResolveTree`）尚未运行 Flexbox/Grid 布局，父容器的真实包含块尺寸仍未知。为保证单帧单遍（Single-Pass）首帧布局准确且维持 `0 B / 0 GC` 帧热路径：

1. **零分配元数据表（`StylePercentDimensions` / `StylePercentDimensionTable`，`WowUI.Style`）**：`StyleResolver` 在提交节点计算样式时保留百分比比例与固定像素偏移（`Percent` + `OffsetPx`），按节点槽位惰性存储于 `ArenaStyleState` 并在节点代际变化、内联覆写或清除时同步更新与失效。
2. **布局期真实包含块求值（`FlexLayoutEngine` / `GridLayoutEngine`，`WowUI.Layout`）**：`ComputeLayout` 在帧入口通过 `StyleResolver.TryGetPercentDimensionTable` 绑定当前 Arena 的百分比表，并在全部主/交叉轴、Grid 轨道及 9-slot 测量缓存判定中针对实际包含块尺寸求值（优先级：`NodeLayoutSpec` 显式长度 > `StylePercentDimensions` 延迟百分比 > 固定像素尺寸）。

---

## 6. 可插拔原生 GPU 渲染管线（`WowUI.Rendering.Gpu` 与 `WowUI.Rendering.Impeller`，`D-13`）

### 6.0 可插拔渲染引擎 SPI 与默认 `1x` 解析 SDF 引擎（`WowUI.Rendering.Gpu`）

为在核显（UMA）与高分屏（2K/4K）桌面环境下彻底消除 `4x MSAA` 离屏颜色/深度模板附件（`2560×1400` 下高达 `129 MB`）及双份 Vulkan ICD 驱动驻留，`WowUI.Rendering.Abstractions` 与 `WowUI.Hosting` 提供零耦合渲染后端 SPI（`IWowUIRenderBackendFactory`、`Win32RenderSurface`、`NativeRenderSurface`、`INativeVulkanSurfaceProvider`、`INativeMetalDrawableSource`、`INativeOpenGlesFramebufferProvider` 与 `builder.UseRenderBackend(...)`）：

- **默认轻量跨平台硬件 GPU 引擎（`WowUI.Rendering.Gpu`，`builder.UseGpuRenderer(...)`）**：
  - **零外部原生 DLL / 零 `4x MSAA` / 零深度模板附件**：通过统一 `GpuBatchCompiler` 将全部 19 类 `DisplayListCommandKind` 编译为 `1x` 单采样实例批次（`GpuPrimitiveInstance`，64 B/实例），在片段着色器中以解析有向距离场（Analytical SDF）实现亚像素抗锯齿圆角矩形、四类边框（`solid`/`dashed`/`dotted`/`double`）、任意角度线段、内联/多停靠点渐变、解析二维高斯积分内外 `box-shadow` 及圆角/`Difference` 差集裁剪；
  - **矢量与字形动态图集（`GpuShelfAtlas` + `GpuAnalyticPathRasterizer`）**：惰性分配 `1024×1024` `R8` 覆盖率图集与 `512×256` `RGBA8` 彩色图集（带 `LayoutEpoch` 扩容/重置世代追踪与帧内原地无缝扩容 UV 自动重缩放）；SVG 矢量路径按真实几何紧致包围盒裁剪，二点直线段（网格/坐标轴/刻度）直走 0 纹理开销解析 SDF `LineSegment`；小标记/图标优先打包进 `R8` 图集的独立矢量架（最多 256 项 / 60% 高度，与纯字形架物理隔离，超出后回退至外部纹理），避免动态 `VectorPath` 挤占静态字形行；字体注册/延迟字体物化会原子清空字形 bearings、R8 图集与图层实例快照，并以基于字体文件引用键（`IDWriteFontFile::GetLoader` + `GetReferenceKey` + TTC 索引 + `DWRITE_FONT_SIMULATIONS`）的稳定内容标识 + typography generation 生成 glyph key，避免跨帧瞬态 `IDWriteFontFace*` 指针变化造成重复栅格化或从旧字体/旧 UV 复用；中大型图表层缓存于带同帧防淘汰钉住（Frame-Pinning）的 32 MiB LRU `GpuTextureCache`，`RepaintBoundary` 支持跨图集与常驻外部纹理的多子批次快速平移复用；
  - **全平台原生后端与构建期预编译 DXBC**：Windows 端直连硬件 `d3d11.dll` + 2 缓冲 DXGI Flip Swapchain（兼容 DirectComposition 透明窗口、Staging 表面截图回读与最小化 `IDXGIDevice3::Trim()`）+ `dwrite.dll` 原生 COM vtable 文本排版（含 `IDWriteFactory5` 内存自定义字体加载器与 `COLR` 彩色 Emoji），并将 `-O3` 预编译 SM 5.0 DXBC 字节码内嵌至 PE `.rdata` 只读段（`GpuShaders.Dxbc.cs`，彻底省去运行时加载 `5.52 MB` `d3dcompiler_47.dll` 与 `~275 ms` FXC 编译）；Windows DirectWrite 同样按 `FontFallbackResolver.SegmentTextByScript` 将 `FontFallbackChain` / `FontScriptCoverage` 路由到 CJK、Emoji、Symbol 与 Latin 文本范围；共享字体脚本识别按 Unicode code point 解码 UTF-16 surrogate pair，覆盖 U+20000–U+2FA1F 补充平面 CJK，并保持各后端的换行边界一致；macOS/iOS 端对接原生 Metal（`AppleMetalGpuDevice`）+ CoreText；Android 端对接 OpenGL ES 3.0（`UnixOpenGlesGpuDevice`）+ 原生系统排版桥接（`AndroidSystemTypographyBridge` / `libjnigraphics.so`）；Linux 与无头/自定义内存字体端采用纯 C# OpenType/TrueType/CFF/CFF2 字形引擎（`TrueTypeFontParser` + `CffOutlineDecoder` + `ManagedFallbackTextEngine`）。
- **按需独立包（`WowUI.Rendering.Impeller`，`builder.UseImpeller(...)`）**：
  - 桌面应用显式安装 `WowUI.Rendering.Impeller` 并调用 `builder.UseImpeller()` 即可切换至 Flutter Impeller 管线；随包 `buildTransitive/WowUI.Rendering.Impeller.targets` 自动注入 `WowUI.Rendering.DefaultGpu.IsSupported=false`，在 Native AOT / Trimmed 发布时将未使用的默认 `WowUI.Rendering.Gpu` 静态裁剪至 0 字节。

### 6.1 NImpeller 能力映射与原生封装（`WowUI.Rendering.Impeller`）

基于 `AvaloniaUI/NImpeller`（封装 `impeller.h`），WowUI 渲染后端直接操作 Impeller 的核心原语：

| Impeller 原语 | 在 WowUI 中的职责 | 性能优化手段 |
| :--- | :--- | :--- |
| **`ImpellerContext`** | 管理 Metal / Vulkan / OpenGL ES GPU 上下文与预编译着色器管线 | 全局单例 / 按窗口复用，构建期预编译全部常用 UI Shader |
| **`ImpellerSurface`** | 绑定 OS 窗口 Swapchain（`CAMetalLayer` / `VkSurfaceKHR`） | 支持可变刷新率（ProMotion 120Hz）与 Vsync 帧同步 |
| **`ImpellerDisplayListBuilder` & `DisplayList`** | 录制 2D 绘制指令（矩形、圆角、路径、渐变、阴影、裁剪、图像） | **核心优化点**：将 `DisplayList` 作为不可变绘制缓存挂在 **RepaintBoundary** 节点上；未变化子树直接 `DrawDisplayList` 复用！ |
| **`ImpellerTypographyContext` & `ImpellerParagraph`** | 文本整形（Shaping）、断行、多字体回退、GPU 字形图集渲染 | 引入 **Paragraph LRU 缓存**（键为 `文本哈希 + 样式ID + 约束宽度`），静态文本每帧 0 重新排版 |
| **`ImpellerImageFilter` / `ColorFilter`** | 高斯模糊（实现毛玻璃 `backdrop-filter`）、阴影、颜色矩阵 | 仅在必要层级开启 `SaveLayer`，编译期/运行时监控并提示过度绘制 |
| **`ImpellerTexture`** | 图片解码后上传 GPU（PNG/WebP/SVG 栅格化）与外部视频/3D 纹理合成 | 后台线程池异步解码 + 纹理图集/LRU 显存回收 |

### 6.2 120fps（8.33ms 帧预算）六阶段渲染管线

```mermaid
sequenceDiagram
    participant OS as OS 窗口 / Vsync 信号
    participant UI as UI 线程 (Managed AOT)
    participant IMP as NImpeller / Raster 线程
    participant GPU as Metal / Vulkan GPU

    OS->>UI: 1. Vsync Tick & 批量原生输入事件 (Mouse/Touch/Key/IME)
    UI->>UI: 2. HitTest 与事件分发 (更新 :hover/:active 伪类)
    UI->>UI: 3. Reactive Flush (执行 Rx/Signal 队列 + 动画插值器)
    UI->>UI: 4. 增量 Style & Layout (仅遍历 Dirty 子树 + RelayoutBoundary)
    UI->>IMP: 5. Paint: 仅重录 Dirty RepaintBoundary 的 DisplayList
    Note over UI,IMP: 若当前帧无任何脏标记，直接休眠 (Idle CPU = 0%)
    IMP->>GPU: 6. 提交根 DisplayList 到 Surface & GPU 预编译管线执行
    GPU->>OS: Swapchain Present (无 Shader Jank)
```

### 6.3 关键渲染加速策略
1. **自动与显式 RepaintBoundary（重绘边界）**：
   - 滚动容器（`overflow: scroll`）、高频动画元素（`will-change: transform, opacity`）、独立弹窗默认提升为合成层；
   - 列表滚动时，子项的 `DisplayList` 完全无需重新录制，仅修改外层 `Translate` 变换矩阵即可实现 120fps 丝滑滚动。
2. **双线程流水线（UI Thread + Raster Thread）**：
   - `DisplayList` 录制完毕后成为不可变对象（Immutable），可直接移交至独立的 Raster 线程提交给 Impeller Surface 渲染；同时 UI 线程立即准备下一帧输入与布局，在复杂界面下可隐藏 GPU 提交延迟。
3. **文本编辑与 IME（中文输入法）专项补强**：
   - Impeller 的 `Paragraph` 擅长高效排版与绘制，但在**原生桌面级富文本/输入框编辑**（光标定位、选区矩形、Grapheme 簇切分、CJK 组合输入法 IME 候选窗坐标定位）方面，`impeller.h` 暴露的底层指标 API 可能存在局限；
   - **架构应对**：在 PAL 层接入各平台原生 IME 接口（Windows TSF/IMM32、macOS `NSTextInputClient`、Linux IBus/Fcitx），并封装独立的 `TextEditingService`（结合 Unicode UAX #29 分词与 `Paragraph` 行高/字形度量）处理光标与选区，确保中文输入体验与系统原生一致。

---

## 7. 六端全平台架构设计（Win / Mac / Linux / Android / iOS / WebAssembly）

将平台版图扩展至桌面、移动端与 WebAssembly 后，必须在架构顶层处理好三大核心差异：**运行时与 AOT 形态差异**、**Impeller 在 Web 端的渲染替代机制**，以及**线程模型与系统交互差异**。

### 7.1 六端运行时、编译与图形后端矩阵（基于 .NET 11）

| 目标平台 | .NET 11 运行时与编译模式 | 图形渲染后端 | 窗口与 Surface 承载 | 帧同步信号（Vsync） | 原生互操作与打包约束 |
| :--- | :--- | :--- | :--- | :--- | :--- |
| **Windows** | CoreCLR + **Native AOT** | **NImpeller**（Vulkan） | Win32 `HWND` + `VkSurfaceKHR` | `DwmFlush` / Vulkan FIFO | `impeller.dll` + `[LibraryImport]`（已实机验证） |
| **macOS** | CoreCLR + **Native AOT** | **NImpeller**（Metal） | 纯原生 `[LibraryImport]` Cocoa `NSView` + `CAMetalLayer`（`D-05`，无 SDL3） | `CADisplayLink` | `libimpeller.dylib` + `/usr/lib/libobjc.A.dylib` |
| **Linux** | CoreCLR + **Native AOT** | **NImpeller**（Vulkan 主路径 / GLES 回退） | 纯原生 `[LibraryImport]` Wayland / X11 + `VkSurfaceKHR`（`D-05`，无 SDL3） | Wayland Frame Callback / X11 | `libimpeller.so` + `libwayland-client.so.0` / `libX11.so.6` |
| **Android** | **CoreCLR（.NET 11 默认）** + Native AOT / R2R | **NImpeller**（Vulkan 主路径 + `AndroidVulkanSurfaceExtentPatcher` / GLES 3.0 回退） | `WowUiAndroidSurfaceView` + `ANativeWindow`（`DetachSurfaceKeepContext` / `ReattachVulkanSurface`） | `AndroidChoreographerPacer`（`Choreographer`） | `libimpeller.so`（`arm64-v8a` / `x86_64`）；切后台无损重建 Surface |
| **iOS** | **CoreCLR（.NET 11 默认）** + **强制 Native AOT** | **NImpeller**（Metal，强制原生；Raster 线程 `AppleAutoreleasePoolScope`） | `WowUiIosMetalView`（`UIView` + `CAMetalLayer` + `IUIKeyInput`） | `IosDisplayLinkPacer`（`CADisplayLink`，ProMotion 120Hz） | **禁止 JIT**；内嵌 `impeller.framework`（`Avalonia.NImpeller.Native.ios`） |
| **WebAssembly** | **Mono WASM**（Interp / **WASM-AOT**） | **`WowUI.Rendering.Web`：`SkiaWasmRenderBackend`（Skwasm / Skia WASM，`D-01`）**，保留 `WebGpuRenderBackend` 二进制兼容 | HTML `<canvas>` + `wwwroot/wowui-skwasm.js` | `requestAnimationFrame` | `[JSImport]` / `[JSExport]` 零反射互操作；默认**单线程**；`SkiaSharp` 隔离于 Web 后端不污染桌面 AOT |

### 7.2 破解关键难题：WebAssembly 如何与 NImpeller 保持架构统一？（`D-01` 已确认）

> [!IMPORTANT]
> **核心现实约束与 `D-01` 最终结论**：Flutter **Impeller** 是面向底层原生图形 API（Metal / Vulkan / OpenGL ES）设计的引擎，**官方目前并未提供生产级的 Impeller WebAssembly 后端**（Flutter Web 本身使用编译为 WASM 的 Skia，即 CanvasKit / Skwasm）。WowUI 已正式确认 **`D-01` 采用 Skwasm / Skia WASM（`SkiaSharp 3.119.4` + `SkiaSharp.NativeAssets.WebAssembly 3.119.4`）作为 WebAssembly 主渲染后端**，详情见 [CROSS_PLATFORM.md](CROSS_PLATFORM.md)。

为了保证「**桌面与移动端享受 NImpeller 的零卡顿原生 GPU 渲染**，同时 **WebAssembly 端也不退化为低性能 HTML/DOM 桥接且达成桌面级像素一致性**」，WowUI 在架构上严格隔离 **`DisplayList` 渲染指令中间层（`WowUI.Rendering.Abstractions`）**：

- **5 个原生平台（Win / Mac / Linux / Android / iOS）**：通过 `ImpellerRenderBackend` 及统一多平台 Surface 契约（`IVulkanSurfaceProvider` / `IMetalDrawableSource` / `IOpenGlesFramebufferProvider`）直接将 `DisplayList` 指令映射至 `NImpeller`。
- **WebAssembly 平台（`WowUI.Rendering.Web`）**：直接消费完全相同的 18 类 `DisplayList` 指令流绘制到 `<canvas>`，不生成任何业务 HTML DOM 节点：
  1. **正式主后端（`D-01` 已确认）：`SkiaWasmRenderBackend`（Skwasm / Skia WASM）**
     - 基于 `SkiaSharp 3.119.4` + `SkiaSharp.NativeAssets.WebAssembly 3.119.4`，在浏览器端支持 Skwasm WebGL2 `GRContext` GPU 表面，同时提供零拷贝 CPU 光栅 `SKSurface` 回退与本机 PNG/BMP 视觉回归能力；
     - 完整覆盖全部 18 类 `DisplayListCommandKind` 指令（含 `DrawPath` 原生矢量 SVG 路径 / 椭圆弧 / `EvenOdd` 挖空遮罩、高斯模糊内外阴影、线性/径向渐变、`ClipOperation.Difference` 差集裁剪、`SaveLayer`、`RepaintBoundary` `SKPicture` 缓存、接入 `Sdcb.SimdCodecs` 的 `SkiaTextureCache` 与富文本 `IRichTextMeasurer`）；
     - 严格隔离在 `WowUI.Rendering.Web` / `WowUI.Platform.Browser` / `samples/WowUI.Demo.Browser`，**绝不被桌面应用引用**，确保桌面 Native AOT 零体积增长。
  2. **保留兼容路径：`WebGpuRenderBackend`（`WOW2` 二进制指令编码）**
     - 完整保留既有紧凑二进制 `DisplayList` v2（`WOW2`）编解码与 M4-08 协议测试向后兼容，可作为未来极致轻量 WebGPU 渲染器的演进基础。

### 7.3 适应六端的线程与调度模型（单线程 WASM vs 双线程原生）

浏览器默认环境（未开启 COOP/COEP `SharedArrayBuffer` 响应头时）是**严格单线程且无真实 OS ThreadPool** 的，这要求 WowUI 从第一天起就具备可配置的执行模式：

- **`RenderExecutionMode.DualThreadPipelined`（桌面端 & 旗舰移动端默认）**：UI 线程负责响应式计算、布局与 `DisplayList` 录制，完成后将不可变 `DisplayList` 移交 Raster 线程提交 Impeller GPU 渲染。
- **`RenderExecutionMode.SingleThreaded`（WebAssembly 默认 & 低端移动设备）**：在 `requestAnimationFrame` / Vsync 回调中于同一线程顺序完成 Input → Reactive Flush → Layout → Paint → Submit。
- **响应式调度器强约束**：正因为 WebAssembly 默认无 OS 线程池，**严禁核心框架依赖 `ThreadPoolScheduler`**。统一以 WowUI 内置 Signal 引擎 + **R3 的 `FrameProvider` / `TimeProvider`** 驱动定时与节流逻辑（传统 `Rx.NET` 则通过 `WowUiFrameScheduler` 路由至统一帧循环），从而实现一套代码六端零死锁运行。

### 7.4 移动端（Android / iOS）与 WebAssembly 专属能力适配

1. **移动端平台抽象与原生能力契约（`WowUI.Platform.Abstractions`）**
   - 在 `IPlatformHost` / `ISurfaceLifecycleHost` 之上统一抽象 `IMobilePermissionService`（运行时权限查询/申请）、`IMobileDeviceFeatureService`（本地通知、后台服务、音频合成、相机采集与应用图标切换）、`IMobileSensorService`（陀螺仪、加速度计、磁力计、四元数空间姿态与罗盘、气压计及滤波摇一摇，退后台自动零功耗挂起）、`IMobileBiometricService`（Face ID / Touch ID / Android `BiometricPrompt`）、`IMobileLocationService`（GNSS/GPS 单次定位与持续追踪）、`IMobileCameraPreviewService`（稳态零 GC 三槽环形 `VideoFrameBuffer` 应用内实时相机流与 `<AdmCameraView />`）、`IMobileLiveActivityService`（`@liveActivity` `.wowui` 双目标编译驱动 iOS `ActivityKit` 灵动岛、App Group 纯 CPU 离屏快照槽、Android 16+ 状态栏实时胶囊与 `<AdmDynamicIsland />`）、`IClipboard`、`INotificationCenter` 与 `IImeBridge`，全部提供无头确定性实现，确保 CI 与单元测试零 GPU / 零真机依赖。
2. **Android 平台宿主与 GPU 恢复（`WowUI.Platform.Mobile`）**
   - `AndroidSurfaceHost` 管理 `ANativeWindow` 生命周期状态机（`DetachSurfaceKeepContext` / `ReattachVulkanSurface`），切后台或旋转屏幕时仅重建 GPU Swapchain，完整保留 `NodeArena` 逻辑树、Signal 状态与滚动位置；`AndroidVulkanSurfaceExtentPatcher` 拦截修正 `VkSurfaceCapabilitiesKHR` 尺寸，防止 Impeller Vulkan Swapchain 退化为 `1×1`；`AndroidChoreographerPacer` 对接原生 `Choreographer` 驱动按需 VSync 帧节拍；
   - `WowUiAndroidSurfaceView` 通过 `OnCreateInputConnection` + `InputMethodManager` 直连系统软键盘与 CJK 输入法；配套 `AndroidMobilePermissionService`、`AndroidPlatformNotificationAdapter`、`AndroidPlatformClipboardAdapter` 与 `AndroidMobileDeviceService` 提供完整原生能力。
3. **iOS 平台宿主与 Metal 管线安全（`WowUI.Platform.Mobile`）**
   - `IosSurfaceHost` 与 `WowUiIosMetalView`（`CAMetalLayer` 承载渲染、`IUIKeyInput` 承载软/硬键盘输入、`UIScreenEdgePanGestureRecognizer` 承载左边缘右滑返回）驱动原生 iOS 交互；`IosDisplayLinkPacer` 对接 `CADisplayLink`（支持 ProMotion 60/120Hz），并在 Impeller Metal Raster 线程的附加、重绑与每帧执行阶段全程启用 `AppleAutoreleasePoolScope`，及时回收 `CAMetalDrawable`；
   - `IosSafeAreaObserver` 统一采集刘海屏 / 灵动岛硬件安全区与净软键盘高度（分离硬件底边距与键盘高度避免双重留白），并注入标准 CSS 环境变量 `env(safe-area-inset-*)` 与 `env(keyboard-inset-height)`；配套 `IosPlatformNotificationAdapter`、`IosMobilePermissionService` 与 `IosMobileDeviceService`。
4. **双端触控输入路由与精确命中（`TouchInputRouter`）**
   - `TouchInputRouter` 使用零分配固定指针槽追踪多点触控 `PointerId`（点击/双击、拖拽滚动、速度采样甩动冲量 `TouchScrollImpulse` 与双指缩放），并通过委托至 `LayoutStacking.HitTest`（感知滚动偏移、裁剪盒与 `z-index` 层叠顺序）保证命中测试与 GPU 渲染严格一致。
5. **WebAssembly 字体加载、资源压缩与输入法/无障碍**
   - **字体沙盒突破**：浏览器不允许 WASM 直接读取操作系统字体文件。`WowUI.Rendering.Web` 内置异步字体管线，支持按 Unicode 区间分片按需拉取子集字体（结合 **.NET 11 内置 Zstandard** 解压，大幅压低中文字体首屏流量），并可选择利用浏览器 Canvas2D 按需栅格化生僻字上传至 GPU 字形图集（Glyph Atlas）；
   - **Web IME 与移动端软键盘**：通过单个透明隐藏 `<input>` / `<textarea>` 代理 `compositionstart / compositionupdate / compositionend` 事件，并与 WowUI 光标坐标同步定位候选框，确保中/日/韩输入法与手机虚拟键盘丝滑可用；
   - **语义化无障碍投影（Semantics Tree）**：在所有 6 个平台统一维护轻量化语义树（仅在系统检测到屏幕阅读器开启时激活，零常规性能开销），分别桥接 Windows UI Automation、macOS/iOS Accessibility、Android AccessibilityNodeProvider 及 Web 隐藏 ARIA DOM 投影。

### 7.5 应用宿主：`WowUI.Hosting` + `WowUI.Desktop`（`D-11` 已确认）

目标：跨平台类库只引用单个顶层 **`WowUI`** 包（类 `Avalonia`），桌面/移动/浏览器应用只引用 `WowUI.Desktop` / `WowUI.Mobile` / `WowUI.Browser`（+ 可选 UI 库与 `WowUI.*.DevTools`），以 .NET 通用主机方式开发，不再手写窗口 / 后端 / 管线 / 输入 / 渲染循环，也不需要单独安装 `WowUI.Compiler` 或 `WowUI.Mvvm`。

```text
WowUI (顶层跨平台聚合包，0 平台后端污染，0 空壳 DLL)
   └─ WowUI.Core (随包自动传递 WowUI.Compiler 分析器与 WowUI.Core.props/.targets)
      + WowUI.Reactive + WowUI.Mvvm (透传 CommunityToolkit.Mvvm 源生成器)
      + WowUI.Style + WowUI.Layout + WowUI.Rendering.Abstractions + WowUI.Platform.Abstractions
      + WowUI.Controls + WowUI.Hosting

WowUI.Desktop ── Microsoft.Extensions.Hosting + WowUI.Platform.Desktop + 默认 WowUI.Rendering.Gpu（0 外部原生 DLL）
WowUI.Mobile  ── Microsoft.Extensions.Hosting + WowUI.Platform.Mobile  + 默认 WowUI.Rendering.Gpu（0 libimpeller.so / 0 impeller.framework）
WowUI.Browser ── Microsoft.Extensions.Hosting + WowUI.Platform.Browser + 默认 WowUI.Rendering.Gpu（WebGL2 + 系统字体图集，0 SkiaSharp）
   │              （按需安装 WowUI.Rendering.Impeller 调用 .UseImpeller() 或安装 WowUI.Rendering.Web 调用 .UseSkiaWasm()，
   │               AOT/ILLink 自动 0 字节裁剪未用默认引擎；或通过 .UseRenderBackend(...) 接入自定义 IWowUIRenderBackendFactory；
   │               可选 WowUI.{Desktop|Mobile}.DevTools：Debug 零反射 [ModuleInitializer] 挂接，Release 自动 0 DLL 剥离）
   └─ WowUI.Hosting（平台无关，零额外依赖）── IWowUIBuilder / IWowUIDesignSystem / IWowUIRenderBackendFactory / WowUIContext
          ▲                  ▲                       ▲                        ▲
   WowUI.AntDesign    WowUI.ArcDesign    WowUI.AntDesign.Mobile          WowUI.Router
   .UseAntDesign()    .UseArcDesign()    .UseAntDesignMobile()           .UseRouter()
```

- **入口**：`WowUIDesktopApplication.CreateBuilder(args)` 返回实现 `IHostApplicationBuilder` 的构建器（标准 `Microsoft.Extensions.*` 扩展方法可直接使用）；`Build().Run<TRoot>()` 启动托管服务、在调用线程创建窗口并运行按需渲染循环，窗口关闭后停止主机。根组件优先从 DI 解析，未注册时用 `ActivatorUtilities` 构造函数注入（泛型参数带 `DynamicallyAccessedMembers(PublicConstructors)`，Native AOT 0 IL 警告）。
- **会话 `WowUIDesktopSession`**：每窗口一份 `NodeArena` / `ReactiveScheduler` / `RenderFramePipeline` / `FocusManager` / `PortalOverlayManager` / `AnimationController`，安装 UI `SynchronizationContext`；`WowUIDesktopInputRouter` 负责命中测试、hover/active、焦点与 Tab、弹层轻关闭、点击合成与光标；`IHostApplicationLifetime.StopApplication()` 经 UI 调度器关闭窗口。
- **主题契约**：`WowUI.Style.IThemeableComponent` 由所有无 `@inherits` 的 `.wowui` 生成组件与 `DeclarativeComponent` 实现，宿主据此零反射为任意根组件应用主题；无设计系统时使用 `ThemeEngine.Resolve()` 默认主题。
- **设计系统 `IWowUIDesignSystem`（默认按需样式表求值，`D-13`）**：`Attach`（根组件挂载前安装环境配置，如 AntD 的 `AntConfigContext` 栈 + 根子树作用域，并以 `ReactiveEffect` 监听主题信号调用 `WowUIContext.InvalidateTheme()`）→ `ApplyTheme`（默认通过 `StyleResolver.RegisterLazyScopedSheetResolver` 在组件实际挂载时按需首次求值对应 `<style scoped>` 样式表，彻底避免启动期一次性实例化数百个未挂载组件样式表，同时保留 `EagerRegisterAllStyleSheets = true` 兼容开关；主题化根组件、设置清屏色 / 根背景 / 继承前景色）→ 释放 `Attach` 返回的句柄。`ConfigProvider` / `ArcConfigProvider` 为 DI 单例，在 UI 线程惰性创建，使其 `Signal` 绑定 UI 调度器。
- **DI 生命周期**：DI 容器会释放其工厂返回的 `IDisposable` 实例，因此窗口持有的托盘 / 通知 / 无障碍 / 窗口对象只经非可释放外观 `IWowUIDesktopServices` 暴露；直接注册的仅有 `IClipboard`、`IUiDispatcher`、`WowUIContext`。
- **配置**：`WowUI` 配置节覆盖代码中的 `WowUIDesktopOptions`（手写读取，无反射绑定器）；`--headless`（`HeadlessDesktopWindow` + `HeadlessRenderBackend`，供 CI 与单元测试）、`--smoke-test N`、`--screenshot path.bmp` 为内置开关。
- **两种构建器（`M23`）**：`CreateBuilder` = `Host.CreateApplicationBuilder`（appsettings / 环境变量 / 控制台日志）；`CreateSlimBuilder` = `Host.CreateEmptyApplicationBuilder` + 命令行配置。宿主工厂由入口方法以委托传入构建器，使 Native AOT 裁剪只保留实际调用的那一套默认值（若以布尔开关在同一构造函数内二选一，两套默认值都会被保留，实测多出约 1.9 MB）。
- **无根组件会话与自定义循环（`M23`）**：`Run(Func<WowUIDesktopSession,int>)` / `CreateSession()` 供自行挂载节点树（热重载挂载句柄、`GalleryApp`）或自带帧循环（`Demo.Desktop` 脚本化 GPU 回归）的应用使用；内置 `Run()` 循环才订阅 Win32 模态缩放回调，避免与应用自身的模态渲染重复。会话还提供 `FrameStarting` / `FrameRendered` 钩子、`StartupTimestamps`（窗口 / 后端创建时间戳）与 `EnableInputRouting`、`ExecutionMode`、`Fonts`、`ConfigureNativeWindow` 选项；窗口缩放只重设根节点内联尺寸（内联样式立即提交），整树样式解析仅在主题应用时进行。

### 7.6 移动端应用宿主、设计系统与路由集成（`WowUI.Mobile` / `WowUI.AntDesign.Mobile` / `WowUI.Router`）

移动端沿用与 `WowUI.Desktop` 对称的通用主机与解耦扩展架构（遵循 `D-11` / `D-12`：`WowUI.Mobile` 不直接依赖具体 UI 库或路由包）：

- **移动通用主机与 DI（`WowUIMobileApplication`）**：通过 `CreateBuilder` / `IWowUIBuilder` 统一组合设计系统、路由、Debug 远程 DevTools（`.UseDeveloperTools()`，Release 经 `DevToolsFeature.IsSupported` 零字节裁剪）与业务服务，并将 `IMobilePermissionService`、`IMobileDeviceFeatureService`、`IMobileSensorService`、`IMobileBiometricService`、`IMobileLocationService`、`IMobileCameraPreviewService`、`IMobileLiveActivityService`、`IMobileHapticsService`、`IFileDialogService`、`IMobileShareService`、`INotificationCenter`、`IClipboard` 与 `IImeBridge` 自动注册到 DI 容器及 Arena 环境表（`*Ambient`），页面组件按接口直接注入而无需平台条件编译。
- **移动端运行时会话（`WowUIMobileSession`）**：
  - **触控聚焦 IME、动态软键盘、长按选词水滴游标与手势速度拟合**：点击输入控件按 `NodeTextInputOptionsTable`（`TextInputOptions`：数字/小数/电话/邮箱/搜索/密码禁记忆/多行及回车动作文案）精准唤起原生软键盘并同步光标与选区；`TouchInputRouter` 内置 `[InlineArray(8)]` 零分配 90ms 时间窗加权 `TouchVelocityTracker`、可控时钟 500ms `LongPress`（`EventKind.ContextMenu`）、轴向锁定（`TouchPanAxisLock`）与 `EventKind.PinchZoom`；`MobileTouchSelectionController` 提供输入框长按/双击选词、原生 GPU 矢量左右水滴拖拽手柄与深色胶囊「Cut / Copy / Paste / Select All」悬浮菜单（密码框自动禁用复制/剪切保护隐私）；
  - **120Hz VSync 惯性滚动、父子嵌套滚动链、120fps 跟手软键盘升降与自动滚入可视区**：`TouchMove` 按 `AChoreographer` / `CADisplayLink` VSync 合并以非阻塞双线程模式提交，支持从最内层可滚动容器向外层祖先逐级消费滚动余量的父子嵌套滚动链（Nested Scroll Handoff）、指数衰减惯性滚动、边缘橡皮筋过滚回弹与零分配自动淡出滚动条；Android API 30+ `WindowInsetsAnimation.Callback` 与会话键盘平滑插值器实现 120fps 跟手软键盘升降，并在输入框聚焦或键盘抬升时自动执行 `EnsureFocusedInputVisible` 将遮挡输入框滚入可视区；
  - **智能双端系统栏自适应引擎 v2（`IMobileSystemBarsController` + 双区冲突护眼罩 + 横屏安全区）**：提供 `Auto`（默认零配置）、`Custom`（用户显式配色）与 `Immersive`（全屏穿透）三模式及可乱序退栈句柄栈；`Auto` 模式在 `UnderlayPaintHook` 阶段零分配采样顶/底及横屏左/右安全区的通栏纯色或 CSS 渐变，对水平顶栏渐变同时执行左区（`15%`）与右区（`85%`）双分区亮度检测——冲突时自动叠加预冻结顶部渐晕护眼罩（`AutoTopScrim`）确保全栏白色系统图标清晰可读；同时支持 iOS `AutoHideHomeIndicator` 与 `DeferSystemEdgeGestures`、系统无障碍 `FontScale` 钳制（同步全局 `rem` 根字号）与折叠屏 `MobileDisplayPosture` 契约；
  - **跟手交互式预测性返回视差预览、后台保护与二级图片磁盘缓存**：Android API 34+ `IOnBackAnimationCallback` 与 iOS `UIScreenEdgePanGestureRecognizer` 经 `WowUIContext` 交互式返回通道实时驱动 `RouterOutlet` 跟手 GPU 合成视差平移与取消回弹；移动端默认挂载 `ImageDiskCache`（128 MiB SHA-256 原子持久化二级磁盘 LRU 图片缓存）并在 NativeAOT 发布时经 `WowUI.Mobile.targets` 自动归档 `*.dbg.so` 调试符号；
  - **后台 Metal 帧跳过**：在 `Paused` / `Stopped` / `Destroyed` 状态下自动跳过 Metal 帧渲染与提交，避免 iOS 后台 GPU 操作触发系统强杀；
  - **解耦返回、Deep Link 与状态恢复通道**：订阅 `WowUIContext` 的 LIFO 返回通道（`RegisterBackNavigationHandler`）、Deep Link 通道（`RegisterDeepLinkHandler`）与 `CurrentRoutePathProvider`，统一编排弹层轻关闭、路由返回、外部 URI 直达与 Android `OnSaveInstanceState` 路由恢复。
- **对称双端框架基类宿主**：
  - **Android（`WowUiAndroidActivity`）**：封装 Edge-to-Edge 系统栏、API 29+ 禁用系统半透明对比度遮罩（`NavigationBarContrastEnforced = false` / `StatusBarContrastEnforced = false`）与按页面实际边缘亮度独立同步状态栏/导航栏图标对比度（`SystemBarsAppearanceChanged`）、自适应 `WindowInsets`（状态栏/挖孔/导航栏/软键盘）、`WowUiAndroidSurfaceView`（IME + 惰性 TalkBack `AccessibilityNodeProvider`）与 `ANativeWindow` 生命周期恢复、`AndroidChoreographerPacer` 连续 VSync 帧泵、Android 13+ Predictive Back、Deep Link（`OnCreate`/`OnNewIntent`）与 `OnSaveInstanceState` 路由恢复，以及权限 / 通知 / 剪贴板 / 触觉（`AndroidMobileHapticsService`）/ SAF 文件选择（`AndroidFileDialogService`）/ 分享（`AndroidMobileShareService`）/ `AndroidMobileDeviceService` 挂接；支持 `.NET 11` Android NativeAOT（`-p:WowUIAndroidAot=true`）产出纯原生 `arm64-v8a` APK；
  - **iOS（`WowUiIosApplicationDelegate` / `WowUiIosSceneDelegate` / `WowUiIosViewController`）**：适配现代 `UIScene` 生命周期、前后台 Metal 暂停恢复、`0×0` 保护 `CAMetalLayer` 附加、`WowUiIosMetalView`（IME + 惰性 VoiceOver `[Export("accessibilityElements")]` `UIAccessibilityElement` 投影 + 左侧滑返回）、安全区与键盘监听、按页面顶部实时亮度驱动 `PreferredStatusBarStyle` + `SetNeedsStatusBarAppearanceUpdate`、Deep Link（`WillConnect`/`OpenUrlContexts`）、`IosDisplayLinkPacer` VSync 帧泵，以及 `IosPlatformClipboardAdapter` / `IosMobileHapticsService` / `IosFileDialogService` / `IosMobileShareService` / `IosMobileDeviceService`（`AVAudioEngine` 合成音频 + `UIImagePickerController` 拍照）。
- **移动设计系统自动联动（`WowUI.AntDesign.Mobile`）**：
  - `UseAntDesignMobile()` 注册 `AdmConfigContext` 并订阅 `WowUIContext` 安全区变化，自动同步硬件 `SafeArea`、`KeyboardHeight` 与 `IsKeyboardVisible`；
  - `<AdmSystemBars />` 零布局占位（`LayoutDisplayMode.None`）声明式组件支持页面级配置 `TopColor`、`BottomColor`、`TopImmersive`、`BottomImmersive`、`StatusBarIcons` 与 `NavigationBarIcons`，路由离开卸载时自动恢复上一层或全局系统栏样式；`AdmNavBar`（仅底边描边）与 `AdmTabBar`（仅顶边描边且默认 `HideOnKeyboard = true`）与系统安全区背景零缝隙衔接；
  - `AdmPullToRefresh` 内置实时触控下拉刷新手势（顶部滚动判定、阻尼拉伸、松手触发异步刷新及空闲零高度折叠），`<AdmVirtualList<TItem>>` 进一步整合顶部下拉刷新、O(visible) 视口槽位复用虚拟化（支持固定行高与前缀和二分不等高）与触底防重入 `OnLoadMoreAsync` 无限加载。
- **解耦路由与系统返回集成（`WowUI.Router`）**：
  - `RouterDesignSystem` 挂载时自动将 `WowRouter` 注册至 `WowUIContext` 返回通道并监听导航变更，使 Android Predictive Back 与 iOS 左边缘右滑返回自动驱动路由回退，零业务胶水代码；
  - `RouterOutlet.TransitionDurationMs`（默认 `0` 保持即时与测试确定性）提供可选的合成层平滑滑入/淡入路由切换转场。

---

## 8. 面向高性能的内存与 AOT 工程规范

为确保运行时长时间稳定运行、极少触发 GC（尤其是 Gen2 GC）：

1. **Arena + 结构体数组（SoA）存储节点热数据**：
   - `NodeId` 为轻量 `readonly struct`（32 位：`24-bit index + 8-bit generation`，防悬空引用）；
   - 将 `TreeTopology`（Parent/FirstChild/NextSibling）、`LayoutResult`（X/Y/W/H）、`DirtyFlags` 分别存放在由 `ArrayPool` 扩展的扁平结构体数组中，遍历整棵 10,000 节点的树仅需数十微秒。
2. **全链路无反射 & 裁剪验证**：
   - 每个核心程序集启用 `<IsAotCompatible>true</IsAotCompatible>`、`<EnableTrimAnalyzer>true</EnableTrimAnalyzer>`；
   - CI 流水线强制执行全平台 AOT 发布验证（`win-x64`、`osx-arm64`、`linux-x64`、`android-arm64`、`ios-arm64`、`browser-wasm`）并检查零 `IL2xxx`/`IL3xxx` 裁剪与 AOT 警告。
3. **大列表虚拟化（Built-in Virtualization）**：
   - 内置 `<VirtualList>` 与 `<VirtualGrid>`，配合滚动视口仅实例化可见区域 ± 缓冲区内的节点，支持 10 万级数据瞬间渲染与固定内存占用。
4. **原生互操作规范**：
   - 全部 P/Invoke 使用 `[LibraryImport]` + `SafeHandle` / 非托管函数指针（`delegate* unmanaged[Cdecl]<...>`），避免旧版 `[DllImport]` 的运行时封送开销。

---

## 9. 开发者体验（DX）、IDE 语法插件与 F12 级 UI 调试器架构

一个现代 UI 框架能否成功，**工具链与调试体验占比高达 50%**。WowUI 采用 **「一份解析内核 + 一份语法定义 + 一套调试协议」** 的复架构，同时覆盖 **VS Code**、**Visual Studio** 以及 **全六端 F12 UI 调试器**。

### 9.1 VS Code 与 Visual Studio 共享语言服务架构

```mermaid
flowchart LR
    subgraph CORE["共享语言与语法内核 (零重复维护)"]
        PARSER["WowUI.Compiler.Core (netstandard2.0 / net11.0 词法/语法/诊断)"]
        GRAMMAR["tooling/grammars/wowui.tmLanguage.json & language-configuration.json"]
        LSP["WowUI.LanguageServer (.NET 11 Native AOT --stdio JSON-RPC)"]
    end

    subgraph BUILD["编译构建链路"]
        SG["WowUI.Compiler (Roslyn Incremental Source Generator)"]
    end

    subgraph IDES["双 IDE 插件前端"]
        VSC["VS Code 扩展 (tooling/vscode-wowui)"]
        VS["Visual Studio VSIX (tooling/vs-wowui: ILanguageClient + .pkgdef)"]
    end

    PARSER --> SG
    PARSER --> LSP
    GRAMMAR --> VSC
    GRAMMAR --> VS
    LSP -->|"LSP over stdio"| VSC
    LSP -->|"ILanguageClient over stdio"| VS
```

- **共享词法与诊断内核（`WowUI.Compiler.Core`）**：同时被 Roslyn Source Generator（`netstandard2.0`）和 `WowUI.LanguageServer`（`net11.0` Native AOT）引用，确保命令行编译错误、VS Code 红色波浪线与 Visual Studio 诊断（`WOW001`–`WOW031`）100% 一致。
- **共享 TextMate 语法高亮（`tooling/grammars/`）**：一份 `wowui.tmLanguage.json` 同时服务 VS Code（`contributes.grammars`）和 Visual Studio（`.pkgdef` 注册 `TextMate\Repositories`），覆盖 `@component`/`@namespace`/`@using`/`@import`/`@param`/`@if`/`@for` 指令、`<script>` 与 `@component` 内嵌 C# 15、`<template>` / `return (...)` 视图绑定（`bind:`/`class:`/`style:`/`state:`）与 `<style scoped token="...">` 嵌套 CSS/LESS + `{token.*}` 插值。
- **零反射 Native AOT 统一语言服务与双向契约引擎（`WowUI.LanguageServer`）**：
  - 使用 `System.Text.Json` 源生成实现标准 JSON-RPC over `--stdio`（`textDocumentSync: 2` 增量同步），同时实时跟踪未保存的 `.wowui` / `.cs` / `.css` / `.less` / `.svg` 编辑器缓冲区及 `workspace/didChangeWatchedFiles` 磁盘事件，无需手动 Build 即可驱动跨文件诊断刷新；
  - **统一双向组件契约（`WorkspaceSymbolIndex` / `ComponentContract`）**：自动合并 `.wowui` 声明、同名 `partial` `.wowui.cs` 代码后置与纯 C# `WowComponent`/`DeclarativeComponent`（含基类继承与只读/框架内部属性过滤），向 `.wowui`、`.cs` 与受管外置 `.css`/`.less` 提供双向补全、悬停、F12 跳转定义、跨语言 `textDocument/references`、分层大纲与语义着色（仅对受管样式与 WowUI 符号响应，不接管全局 C#/CSS 编辑器）；
  - **容错设计时虚拟投影（`WowUiCSharpProjection`）**：通过 `wowui/projectedDocument`、`wowui/projectedDocumentChanged`（驱动 VS Code 实时 `wowui-generated:` 虚拟文档）与 `wowui/mapPosition` 提供覆盖组件声明、参数、脚本、模板表达式及外置 `.css`/`.less` `{token.*}` 的双向 UTF-16 映射；当视图处于半编辑态（如 `OnSave={`）但声明头可恢复时，自动发射 `EmitFallbackSkeleton` 保留公开类型与参数签名，并保持 `wowui-lsp` 与运行库 100% Native AOT 零反射边界。
- **双模式开发工作流**：
  - **Debug 模式**：支持 JIT + Hot Reload，修改内嵌 `<style>` 或外置 `@import` 样式文件时热替换受影响组件 `StyleSheet`（保留节点、文本与焦点）；
  - **Release 模式**：一键发布为单文件 Native AOT / WASM-AOT 产物。

### 9.2 F12 级 UI 调试器架构（布局审查 / Token 调优 / 性能 / 内存）

对标 Chrome DevTools（F12）与 Flutter DevTools，设计 **「协议驱动 + 双前端模式」** 的调试体系：

```mermaid
flowchart TD
    subgraph APP["被调试的 WowUI 应用 (Desktop / Mobile / WASM)"]
        ARENA["NodeArena & LayoutBox 树"]
        STYLE_ENG["ThemeEngine & ComputedStyle"]
        PERF["FrameMetricsRingBuffer (零分配帧耗时环形缓冲)"]
        MEM["Memory & Cache Telemetry (GC / Arena / GPU 缓存计数)"]
        AGENT["WowUI.DevTools Agent (运行时采集器 + BoxModel 高亮叠加层)"]
    end

    subgraph PROTO["统一调试协议 (WowUI.DevTools.Protocol)"]
        RPC["JSON-RPC / WebSocket (ws://127.0.0.1:9229/wowui-devtools)"]
    end

    subgraph UI["三种调试形态"]
        OVERLAY["模式 A1: 应用内 F12 原生停靠面板 (Right/Bottom, Split/Float)"]
        WINDOW["模式 A2: 独立原生 GPU 调试窗口 (IWowUIWindowManager 一键弹出/回嵌)"]
        REMOTE["模式 B: 独立远程 DevTools 客户端 (跨设备调试 Android / iOS / WASM)"]
    end

    ARENA --> AGENT
    STYLE_ENG --> AGENT
    PERF --> AGENT
    MEM --> AGENT
    AGENT --> OVERLAY
    AGENT --> WINDOW
    AGENT <--> RPC
    RPC <--> REMOTE
```

**五大核心 F12 工作台能力**：
1. **Elements、零反射组件 `@param` 与富属性审查（`Properties` / `Layout` / `Styles` / `Content`）**：
   - 支持 **`Hybrid`（组件+节点）/ `Comp`（纯 `.wowui` 组件）/ `Nodes`（底层 `NodeArena` 节点）** 三模式虚拟化滚动树与底部可点击面包屑，拾取模式（`Pick` / `Ctrl+Shift+C`）支持鼠标滚轮穿透重叠层（`LayoutStacking.HitTestStack`）、`Alt` 包含不可命中层与 `Ctrl+Shift` 悬停秒选；
   - **编译期零反射组件属性读写**：`WowUI.Compiler` 在 `WowDevToolsFeature.IsSupported` 守卫下为 `.wowui` 组件自动生成 `IDevToolsInspectableComponent`（暴露 `@param`、`Signal<T>` 与编译期枚举选项表，Release/AOT 100% 静态裁剪为 0 字节）；
   - **类型化原地编辑器**：常驻增量刷新面板（零焦点丢失、支持按住 `Ctrl` 暂停刷新），提供分段/下拉枚举选择、布尔开关、失焦自动提交与光标多数字微调/拖拽 Scrubbing 的 `DevToolsInlineInput`、上右下左四边原地输入盒模型、2D HSV + `AliasToken` 语义色板取色器及 CSS 自动补全，并支持顶栏一键冻结业务弹层（`PortalOverlayManager.IsPopupFreezeEnabled`）与动画倍速/暂停/`+16.7ms` 单帧步进（`AnimationController.StepClock`）。
2. **Live Change Ledger（`Changes` 会话变更账本与源码跳转）**：
   - 自动合并记录会话内对组件参数、内联样式、匹配样式表规则、类名与文本的 `Old → New` 变更轨迹，支持单条/全部一键还原、点击 `.wowui:line` 跳转 IDE 源码行，以及一键导出 CSS 片段或 AI 诊断 Markdown。
3. **Design Token & Theme Live Inspector（主题与 Token 实时调试）**：
   - 检查当前 `<ConfigProvider>` 层级下的 `SeedToken → MapToken → AliasToken → ComponentToken` 派生值；
   - 支持在线切换 `Default / Dark / Compact` 算法与拖拽修改主色实时观察 120fps 换肤效果。
4. **Performance & Frame Profiler（帧管线性能分析）**：
   - 零分配 `FrameMetricsRingBuffer` 实时采样每一帧的 6 阶段耗时（`Input` / `ReactiveFlush` / `Style` / `Layout` / `PaintRecord` / `GpuSubmit`），对照 120fps（8.33ms）/ 60fps（16.67ms）预算红线；
   - 统计每帧 `DirtyLayoutNodes`、`DisplayListCacheHitRate`、`ParagraphCacheHitRate`、`SignalUpdates`，支持开启「重绘彩虹框（Repaint Rainbow）」与「布局边界线」可视化排查掉帧根因。
5. **Memory & Leak Diagnostics（内存、GC 与显存指标）**：
   - 托管堆监控：实时追踪 `GC.GetTotalMemory`、Gen0/Gen1/Gen2 回收次数、**单帧内存分配速率（Bytes/Frame，快速定位热路径隐式装箱/闭包分配）**；
   - 原生与框架内部统计：`NodeArena` 存活节点数/槽位碎片率、`StyleSheetCache` 条目数、NImpeller `DisplayList` / `Paragraph` / `Texture` 缓存数量与显存估算、以及 Signal/Rx 订阅数泄漏追踪。

---

## 10. 推荐项目模块划分（Solution Structure）

```text
WowUI/
├── Directory.Build.props            # 统一 .NET 11 / C# 15 / AOT / TrimAnalyzer / Nullable / NuGet 打包配置
├── Directory.Build.targets          # 全包链源生成器传递 (PrivateAssets=none) 与仓库内 WowUI.Compiler 零运行期输出隔离
├── Directory.Packages.props         # NuGet 中央包版本管理 (CPM)
├── WowUI.slnx                       # 现代 XML 解决方案文件
├── src/
│   ├── WowUI/                       # 顶层跨平台核心聚合包（对标 Avalonia，单包聚合核心框架与源生成器，无空壳 DLL）
│   ├── WowUI.Core/                  # NodeArena、组件基类、生命周期、事件系统、DirtyFlags 与编译器根传递 (net11.0)
│   ├── WowUI.HotReload/             # Debug 双路径热重载（Release/AOT 静态裁剪）
│   ├── WowUI.Reactive/              # Glitch-Free Signal 内核、FrameScheduler、DisposableBag
│   ├── WowUI.Reactive.R3/           # R3 零分配 AOT 响应式适配（D-02 官方首选，六端与 WASM 优先）
│   ├── WowUI.Reactive.Rx/           # System.Reactive (Rx.NET) 官方兼容适配（D-02，自定义 FrameScheduler）
│   ├── WowUI.Mvvm/                  # ICommand、ObservableCollection 增量桥接、编译期属性通知
│   ├── WowUI.Style/                 # Design Token 派生引擎、FastColor、ThemeHash 缓存池、CSS-in-C#、InlineStyle
│   ├── WowUI.Layout/                # 纯 C# 15 高性能 Flexbox + CSS Grid 布局引擎 (六端通用)
│   ├── WowUI.Rendering.Abstractions/# DisplayList IR、LayerTree、IRenderBackend、IWowUIRenderBackendFactory、RenderFramePipeline
│   ├── WowUI.Rendering.Gpu/         # D-13 默认轻量 1x 解析 SDF 硬件 GPU 引擎 (Win32 D3D11+DWrite+DXBC / Metal / GLES3+TrueType)
│   ├── WowUI.Rendering.Impeller/    # D-13 按需独立 NImpeller 五端原生后端 (.UseImpeller()，Vulkan / Metal / GLES)
│   ├── WowUI.Rendering.Web/         # D-01 Skwasm/Skia WASM 渲染后端 + WebGPU WOW2 二进制编码兼容
│   ├── WowUI.Platform.Abstractions/ # IPlatformHost、ISurfaceLifecycleHost、Touch、IImeBridge、IClipboard、INotificationCenter、IMobilePermissionService、IMobileDeviceFeatureService
│   ├── WowUI.Platform.Desktop/      # D-05 纯原生桌面宿主（Win32 Vulkan + macOS Cocoa/Metal + Linux Wayland/X11/Vulkan）
│   ├── WowUI.Hosting/               # D-11 平台无关应用宿主契约（IWowUIBuilder / IWowUIDesignSystem / WowUIContext + 解耦返回通道）
│   ├── WowUI.Desktop/               # D-11 一站式桌面应用包（通用主机 + DI + 窗口 + 渲染循环 + 源生成器传递，0 开发期依赖）
│   ├── WowUI.Desktop.DevTools/      # 桌面端 Debug 热重载 + F12 自动挂接包（Release 自动从 bin/、publish/ 与 deps.json 零残留剥离）
│   ├── WowUI.Platform.Mobile/       # Android (WowUiAndroidSurfaceView/Vulkan+GLES/Choreographer/原生服务) & iOS (WowUiIosMetalView/Metal/CADisplayLink/SafeArea) & TouchInputRouter
│   ├── WowUI.Mobile/                # 一站式移动应用宿主包（WowUIMobileApplication / WowUIMobileSession / WowUiAndroidActivity / WowUiIos* 基类，0 开发期依赖）
│   ├── WowUI.Mobile.DevTools/       # 移动端 Debug 远程 Chrome F12 自动挂接包（Release 自动 0 DLL 剥离）
│   ├── WowUI.Platform.Browser/      # WebAssembly [JSImport] Skwasm Canvas / 隐藏 input IME / Font / ARIA 宿主
│   ├── WowUI.Browser/               # 一站式浏览器应用宿主包（通用主机 + Skwasm 渲染管线）
│   ├── WowUI.Controls/              # 无样式原生原语控件 (Input, ScrollView, VirtualList, Portal, Overlay)
│   ├── WowUI.Router/                # 跨平台路由（WowRouter / RouterDesignSystem 自动对接系统返回 / RouterOutlet 转场）
│   ├── WowUI.AntDesign/             # Ant Design v5 22 组组件 Token 与全量组件库
│   ├── WowUI.AntDesign.Mobile/      # Ant Design Mobile v5 移动组件库（UseAntDesignMobile / AdmConfigContext / AdmTabBar / AdmPullToRefresh）
│   ├── WowUI.Compiler.Core/         # 共享 .wowui 词法/语法/Token-CSS 解析与诊断内核 (netstandard2.0;net11.0)
│   ├── WowUI.Compiler/              # Roslyn Incremental Source Generator (.wowui / Token-CSS / TokenPatch)
│   ├── WowUI.LanguageServer/        # 统一 LSP (--stdio) 语言服务器，供 VS Code 与 Visual Studio 共享
│   ├── WowUI.DevTools.Protocol/     # F12 调试协议模型 (Element/BoxModel/Token/Frame/Memory JSON-RPC)
│   └── WowUI.DevTools/              # F12 运行时 Agent、零分配帧/内存采样器、BoxModel 高亮叠加层与远程服务
├── tooling/
│   ├── grammars/                    # VS Code 与 Visual Studio 共享的 TextMate 语法与语言配置
│   ├── WowUI.PreviewHost/           # 独立双模 IDE 实时预览宿主（运行态影子拷贝 ALC + 样式热修 + 静态 AST 兜底，--stdio/--snapshot）
│   ├── vscode-wowui/                # VS Code 语法高亮 + LSP 客户端 + 双模 Webview 实时交互预览 + DevTools 集成扩展
│   └── vs-wowui/                    # Visual Studio VSIX 扩展 (ILanguageClient + MEF 右侧 WPF 实时预览分栏 + .pkgdef TextMate 注册)
├── benchmarks/
│   └── WowUI.Benchmarks/            # BenchmarkDotNet 微基准套件（10k 布局/样式/换肤、100k 虚拟列表）
├── samples/
│   ├── WowUI.Demo.Shared/           # 跨六端共享的 .wowui 业务组件、ViewModel 与主题示例
│   ├── WowUI.Demo.Desktop/          # 桌面 Native AOT 演示宿主（含 F12 DevTools 遥测与面板）
│   ├── WowUI.Demo.Gallery/          # Ant Design v5 全量组件 + 在线主题编辑器演示
│   ├── WowUI.Demo.HotReload/        # Debug 双路径热重载演示宿主
│   ├── WowUI.Demo.Mobile/           # Android / iOS 跨平台移动端 Showcase 宿主
│   └── WowUI.Demo.Browser/          # WebAssembly (Skwasm) 浏览器 Showcase 宿主与 Bun JS 测试
└── tests/
    ├── WowUI.Tests/                 # 覆盖 Compiler / Reactive / Style / Layout / Platforms / DevTools / LSP 的单元测试
    ├── WowUI.ArcDesign.Tests/       # ArcDesign 160 组件与主题引擎测试
    └── WowUI.PreviewHost.Tests/     # IDE 双模实时预览引擎、[WowPreview] 场景、静态 AST 兜底与 stdio 协议测试
```

### 10.1 IDE 双模实时交互预览架构（`M19`）

为了在不影响 `wowui-lsp` Native AOT 体积预算与桌面应用零 `SkiaSharp` 隔离约束的前提下为 VS Code 与 Visual Studio 提供统一的可视化实时预览体验，预览引擎以独立进程 `tooling/WowUI.PreviewHost`（`wowui-preview-host --stdio`）运行，并采用三层双模混合渲染策略：

1. **运行态真实渲染（Live 主模式）**：向上定位 `.wowui` 所属 `.csproj`，以内存影子拷贝（`File.ReadAllBytes` → `AssemblyLoadContext.LoadFromStream`）方式载入目标程序集及非共享依赖（零 Windows DLL 文件锁），核心运行时程序集共享默认上下文保证 `WowComponent` 类型同一性；自动探测无参/默认参数构造及 `[WowPreview]` 类特性/静态工厂场景，自动注册 AntDesign / ArcDesign 及插槽子组件作用域样式表，并经 `SkiaWasmRenderBackend(CpuRaster)` 离屏光栅输出无损 PNG 帧与实时鼠键/滚轮交互。
2. **热重载亚 50ms 原地补丁（Hot Patch 快路径）**：复用 `WowUI.HotReload` 的 `HotReloadStyleEvaluator` 与 `HotReloadStyleApplier` 及静态文本/类名差分补丁，修改 `<style>` 或静态文本时原地刷新活实例并保留 `Signal` 运行状态。
3. **零编译静态 AST 兜底（Static AST 模式）**：当项目尚未构建、打开孤立 `.wowui` 文件或存在编译错误时，自动降级为基于 `WowUI.Compiler.Core` AST、`WowUI.Style` 与 `WowUI.Layout` 的纯静态渲染（支持局部 `@import` 组件递归展开、`<slot>` 投影、LESS、`.svg` 矢量与 `Signal`/`@param` 初值推断），并通过 `PreviewSourceMapper` 在双模式下统一支持 Inspect 盒模型叠加与 1-based `.wowui` 源码行列双向定位。

---

## 11. 分阶段落地路线图与核心风险点

> [!IMPORTANT]
> 本节为早期规划，仅保留作为设计背景。**实际执行顺序、任务状态与验收标准以 [ROADMAP.md](ROADMAP.md) 为准。**

### 分阶段实施计划

| 阶段 | 里程碑目标 | 关键交付物 |
| :--- | :--- | :--- |
| **Phase 1: 最小垂直切片 (Desktop MVP)** | 跑通「窗口 + NImpeller 渲染 + 纯 C# Flexbox + Native AOT」 | 搭建 `IRenderBackend` / `DisplayList IR` 与桌面 PAL（初期可用 SDL3 或极简 Win32/Cocoa 快速验证），接入 `NImpeller`，实现矩形/圆角/文本/Flexbox 渲染并成功 `PublishAot`。 |
| **Phase 2: 编译器、Token 引擎与响应式内核** | 跑通 `.wowui` 编译 + Design Token / CSS-in-C# + Signal/MVVM/Rx/R3 | 完成 `WowUI.Compiler`（`.wowui` 解析、Token-CSS 工厂生成、`[DesignToken]` Patch 生成、Compiled Binding）与 `ConfigProvider` 嵌套实时换肤（亮/暗/紧凑算法），跑通 TodoMVC 与 1 万项列表基准测试。 |
| **Phase 3: 移动端落地（Android & iOS）** | 验证五原生端统一 NImpeller 管线 | 交付 `WowUI.Platform.Android`（Surface 生命周期恢复 + Vulkan/GLES）与 `WowUI.Platform.iOS`（`.xcframework` 静态链接 + Metal + Native AOT）；完善触控惯性滚动、Safe Area `env()`、软键盘与 CJK IME 输入框。 |
| **Phase 4: WebAssembly 与 AntD 核心原语迁移** | 跑通六端全覆盖并启动 AntD 组件体系 | 交付 `WowUI.Rendering.Web`（WebGPU/WebGL2 批处理渲染器 + Zstd 子集字体加载 + Hidden Input IME）与 `WowUI.Platform.Browser`；补齐 CSS Grid、动画、Portal/Overlay/VirtualList 原语，首批基于 Token 体系落地 `WowUI.AntDesign` 高频组件（Button/Input/Form/Modal/Select/Table）。 |
| **Phase 5: DX 工具链与生产化打磨** | 达到可开发商业级全平台应用水准 | CSS Hot Reload、VS Code LSP 语言服务、内置 DevTools、全六端原生无障碍语义树（UIA/VoiceOver/TalkBack/ARIA）、多窗口与性能自动化压测。 |

### 五大核心技术风险与规避策略

> [!WARNING]
> 在正式动手写代码前，必须提前对以下五个高风险点做原型验证（Spike）：
> 1. **WebAssembly 渲染一致性与体积极限**：Impeller 不覆盖 WASM，自研 WebGPU/WebGL2 2D 后端需要持续维护与 NImpeller 的视觉一致性（尤其是阴影、模糊与圆角裁剪）；需在 Phase 1 就确立最小化的 `DisplayList IR` 原语集，避免过度依赖 Impeller 专有高阶特性导致 Web 端难以对齐。
> 2. **NImpeller 五端原生产物与 iOS 静态链接**：需尽早验证 `libimpeller` 在 Windows（Vulkan）、macOS（Metal）、Linux（Vulkan）、Android（`.so` 多 ABI）及 iOS（静态 `.xcframework` + `__Internal`）上的自动化 CI 构建与 NuGet Native Assets 分发。
> 3. **全六端文本输入框与中文输入法（IME）**：桌面端 TSF/AppKit/IBus、移动端软键盘联动、以及 WASM 隐藏 `<input>` 组合事件差异巨大；建议抽象统一 `ITextInputSession` 协议并在 Phase 3 早期专门立项攻克。
> 4. **WASM 单线程限制与 Rx 生态兼容性**：务必在早期同时验证 `net11.0-browser` 下的 WASM-AOT 发布体积与单线程帧调度，确保响应式操作符不隐式依赖多线程 `ThreadPool`。
> 5. **`.wowui` 自定义 DSL 的 IDE 体验**：前期优先保证生成的 `.g.cs` 精准保留 `#line` 映射，让编译错误直指 `.wowui` 源码行号，并尽早提供基础 VS Code 语法高亮插件。
