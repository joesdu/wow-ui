# `.wowui` 单文件组件语法参考（WOWUI Syntax Reference）

`.wowui` 是 WowUI 的声明式单文件组件格式，由 Roslyn 增量源生成器（`WowUI.Compiler` / `WowUiSourceGenerator`）在编译期直接降级为零反射、Native AOT 兼容的 C# `partial class` 与强类型 CSS-in-C# 样式工厂，无运行时模板解析与 Virtual DOM Diff 开销。

---

## 1. 文件结构与顶层指令

一个 `.wowui` 文件由 **顶层指令** 与 `<script>`、`<template>`、`<style>` 三段式区块组成：

```xml
@namespace MyApp.Components
@using System.Collections.Generic
@using WowUI.Reactive
@import ActionBtn = MyApp.Components.WowButton

@param string Title = "Untitled"
@param bool Disabled = false
@param Action? OnConfirm

<script>
// 类成员：Signal、Computed、字段、属性、事件处理与生命周期钩子
</script>

<template>
  <!-- 声明式 UI 树（要求单一根元素） -->
</template>

<style scoped lang="less" token="AliasToken">
/* 编译期 LESS / Token-CSS 样式表 */
</style>
```

### 顶层指令一览

| 指令 | 语法 | 说明 |
| :--- | :--- | :--- |
| `@namespace` | `@namespace Foo.Bar` | 指定生成类的命名空间 |
| `@using` | `@using System.Collections.ObjectModel` | 向生成文件添加 C# `using` 引用 |
| `@import` | `@import Alias = Namespace.TypeName` | 为自定义组件注册短别名（支持泛型类型参数），供 `<Alias ... />` 标签使用 |
| `@param` | `@param Type Name [= defaultValue]` | 声明强类型组件参数；自动生成惰性作用域 `Signal<T>` 支撑字段，父组件传入的响应式表达式变更时自动细粒度更新并触发 `OnParametersUpdated()` |
| `@inherits` | `@inherits AntComponentBase` | 指定组件基类（缺省为 `WowComponent`），自动生成 `RegisterGeneratedStyleSheet` 及 `OnBuilding`/`OnBuilt` 代码后置构建钩子 |
| `@typeparam` | `@typeparam TItem where TItem : notnull` | 声明泛型类型参数与可选约束（支持多行），并生成非泛型伴生 `<Name>Styles` 静态类避免泛型样式代码膨胀 |
| `@codebehind` | `@codebehind` | 在使用默认 `WowComponent` 基类时显式启用 `OnBuilding` / `OnBuilt` 代码后置分部方法钩子 |
| `@stylekey` | `@stylekey "AntButton"` | 显式指定 `ComponentStyleKey` 注册名称以复用既有样式作用域 ID |

> 组件类名默认取自 `.wowui` 文件名（例如 `AntAlert.wowui` 生成 `public partial class AntAlert`），推荐将脚本逻辑放在同名的 `AntAlert.wowui.cs` 代码后置文件中（IDE 自动折叠嵌套）。

---

## 2. `<script>` 区块

`<script>` 中的代码直接嵌入生成的 `partial class` 类体中，可使用完整 C# 15 语法：

- **响应式状态**：`public Signal<int> Count { get; } = new(0);`、`Computed<T>`
- **节点与子组件引用**：`public NodeId RootRef { get; private set; }`、`public AntButton? SubmitBtnRef { get; private set; }`
- **生命周期钩子**：重写 `OnMounted()`、`OnUnmounting()`、`OnParametersUpdated()`（`OnParametersUpdated()` 在非追踪上下文中调用，避免误建立依赖环）

---

## 3. `<template>` 区块

### 3.1 内置元素标签（映射至 `ElementTag`）

| 标签 | 对应 `ElementTag` | 用途 |
| :--- | :--- | :--- |
| `<div>` | `ElementTag.Div` | 通用布局容器 |
| `<span>` | `ElementTag.Span` | 行内/徽标轻量容器 |
| `<text>` | `ElementTag.Text` | 文本节点 |
| `<button>` | `ElementTag.Button` | 原生可聚焦交互按钮 |
| `<input>` | `ElementTag.Input` | 文本输入节点（可配合 `bind:value`） |
| `<img>` | `ElementTag.Image` | 图像节点 |
| `<scroll-view>` | `ElementTag.ScrollView` | 滚动容器 |
| `<virtual-list>` | `ElementTag.VirtualList` | 虚拟列表容器 |
| `<portal>` | `ElementTag.Portal` | 跨层弹层宿主 |
| `<overlay>` | `ElementTag.Overlay` | 浮层容器 |
| `<path>` | `ElementTag.Path` | 原生 GPU 矢量路径节点（搭配 `VectorPathTable` 渲染 SVG 图标、圆弧进度条、QRCode 与插画） |
| `<root>` | `ElementTag.Root` | 根容器 |

### 3.2 文本插值、类名、数据属性与引用

```xml
<div class="card" class:active={IsActive.Value} data-variant={Variant} ref={CardRef}>
  <text class="title">Count: {Count.Value} (Double: {Count.Value * 2})</text>
</div>
```

- **混合文本插值**：支持在同一文本节点中混写静态字面量与多个 `{expr}` 表达式；每次变更仅更新该文本节点。
- **静态类名与动态类名**：`class="a b"` 静态挂载；`class:foo={boolExpr}` 响应式切换类原子（`CssAtomRegistry.Intern`）。
- **数据属性**：`data-key="literal"` 或 `data-key={expr}`，支持 CSS `[data-*]` 属性选择器匹配。
- **元素 / 组件引用**：`ref={MyField}` 将挂载后的 `NodeId`（内置标签）或子组件实例（自定义组件标签）赋给字段，卸载时自动按 `ReferenceEquals` 安全清零。

### 3.3 控制流：`@if` / `@for` / `@switch`

#### `@if` / `@else if` / `@else`

编译为零幽灵节点的 `ReactiveSlotBindings.BindConditional`，卸载分支时自动清理该分支全部节点与订阅：

```xml
@if (ShowBanner.Value) {
  <div class="banner"><text>Banner Active</text></div>
} @else if (ShowWarning.Value) {
  <div class="warning"><text>Warning Active</text></div>
} @else {
  <text class="idle">All Quiet</text>
}
```

#### 带 Key 的 `@for`

语法：`@for (var item in source; key: keyExpr[; index: idxName]) { ... }`

- 当 `source` 为 `ObservableCollection<T>`（实现 `INotifyCollectionChanged`）时，走增量 `Add`/`Remove`/`Move`/`Replace`/`Reset` 协调路径；
- 当 `source` 为 `IEnumerable<T>` 或 `Signal<List<T>>` 时，走 $O(N \log N)$ Patience-Sorting **LIS 最小节点移动** 算法，同 key 项原地通过每项独立 `Signal<TItem>` 与 `Signal<int>` 更新，不重建节点：

```xml
@for (var item in ObservableItems; key: item.Id; index: idx) {
  <div class="row" data-id={item.Id}>
    <text>#{idx}: {item.Title}</text>
    <button onClick={() => SelectItem(item.Id)}>Pick</button>
  </div>
}
```

#### `@switch` / `@case` / `@default`

使用零装箱 `__SwitchEquals<T>` 匹配分支，同分支不变时保持子树存活：

```xml
@switch (Status.Value) {
  @case "loading":
    <text>Loading...</text>
  @case "ready":
    <text>Ready!</text>
  @default:
    <text>Idle</text>
}
```

### 3.4 响应式绑定与事件

#### 双向绑定 `bind:value`

零反射支持 `string`、`int`、`float`、`double`、`decimal`、`bool`，可直接绑定 `Signal<T>`、`Signal<T>.Value` 或 `INotifyPropertyChanged` / `ObservableObject` ViewModel 属性（含多段属性路径，如 `ViewModel.Profile.DisplayName`）：

```xml
<input bind:value={UserName} />
<input bind:value={Age.Value} />
<input bind:value={ViewModel.Profile.DisplayName} />
```

#### 内联快车道 `style:*`

兼容 `camelCase` 与 `kebab-case`：

- **合成器快路径**（仅标脏 `DirtyFlags.Compositor`，零布局/零重绘/零样式缓存失效，调用 `StyleResolver.SetInlineTransform`）：
  `style:translateX`、`style:translateY`、`style:opacity`
- **内联布局/视觉槽**（共享节点 `StyleDeclaration`，调用 `StyleResolver.SetInlineStyle`）：
  `style:width`、`style:height`、`style:background`、`style:backgroundColor`、`style:color`、`style:borderColor`、`style:borderWidth`、`style:padding`、`style:margin`、`style:gap`、`style:borderRadius`、`style:fontSize`、`style:scaleX`、`style:scaleY`、`style:rotate`
- **元素状态、焦点与渲染边界**：
  `state:disabled={bool}` / `state:checked` / `state:selected` / `state:loading` / `state:hover` / `state:active` / `state:focus` / `state:focus-visible`、`tabindex="0"` / `tabindex={intExpr}`、`boundary="repaint" | "relayout" | "both"`

```xml
<div style:translateX={Tx.Value} style:translateY={Ty.Value} style:opacity={Alpha.Value} />
```

#### 事件绑定（全部 11 类）

所有事件绑定均同时支持 **0 参 `Action`** 与 **`Action<RoutedEvent>`**（可调用 `e.StopPropagation()` / `e.PreventDefault()`），卸载时自动解绑：

| 模板属性 | 对应 `EventKind` |
| :--- | :--- |
| `onClick` | `EventKind.Click` |
| `onDoubleClick` | `EventKind.DoubleClick` |
| `onPointerDown` | `EventKind.PointerDown` |
| `onPointerUp` | `EventKind.PointerUp` |
| `onPointerEnter` | `EventKind.PointerEnter` |
| `onPointerLeave` | `EventKind.PointerLeave` |
| `onPointerMove` | `EventKind.PointerMove` |
| `onKeyDown` | `EventKind.KeyDown` |
| `onKeyUp` | `EventKind.KeyUp` |
| `onFocus` | `EventKind.Focus` |
| `onBlur` | `EventKind.Blur` |
| `onScroll` | `EventKind.Scroll` |
| `onPointerCancel` | `EventKind.PointerCancel` |
| `onTextInput` | `EventKind.TextInput` |

#### MVVM 命令绑定 `command=` 与 `commandParameter=`

直接对接 `ICommand` 与 `CommunityToolkit.Mvvm` 的 `IRelayCommand` / `IAsyncRelayCommand`：

- `CanExecute == false` 自动同步 `ElementStateFlags.Disabled`（匹配 `:disabled` 伪类）
- `IAsyncRelayCommand.IsRunning == true` 自动同步 `ElementStateFlags.Loading`（匹配 `:loading` 伪类）

```xml
<button command={ViewModel.SaveCommand}>Save</button>
<button command={ViewModel.ApplyTagCommand} commandParameter={ViewModel.SelectedTag}>Apply Tag</button>
<button command={ViewModel.SyncAsyncCommand}>Sync Cloud</button>
```

### 3.5 类 React 自定义组件与插槽（`<slot>`）

以 **PascalCase** 命名的标签（或带命名空间全限定名、或经 `@import` 声明的别名）会被编译为强类型子组件实例化与 `MountChild` 生命周期托管：

- **布尔简写**：`<WowButton Disabled />` 等价于 `Disabled={true}`
- **字符串字面量与响应式表达式**：`Variant="primary"`、`Label={SaveLabel.Value}`、`OnClick={HandleSave}`
- **默认与具名插槽投影**：
  - 子组件内使用 `<slot>默认回退内容</slot>` 与 `<slot name="header">默认标题</slot>`（或自闭合 `<slot name="footer" />`）
  - 父组件使用 `<template slot="header">...</template>`（无包裹多节点投影）或直接在子元素/子组件上写 `slot="footer"`

```xml
<PanelCard ref={MainCardRef} Elevated Title={CardHeading.Value}>
  <template slot="header">
    <text class="custom-header">{CardHeading.Value}</text>
    <span class="header-pill">v1</span>
  </template>

  <text class="body-line">Projected Body Content</text>

  <div class="footer-actions" slot="footer">
    <ActionBtn Variant="primary" Label={SaveLabel.Value} Disabled={IsSaving.Value} OnClick={HandleSave} />
  </div>
</PanelCard>
```

### 3.6 `CommunityToolkit.Mvvm` 协同

`WowUI.Mvvm` 直接透传 `CommunityToolkit.Mvvm 8.4.2`（`PrivateAssets="none"`）。在 `.wowui` 模板中访问实现 `INotifyPropertyChanged` 的 ViewModel（包括 `[ObservableProperty]` 与 `[RelayCommand]` 生成成员）时，编译器自动按需发射零反射 `__InpcObserver`，支持多段路径（如 `{ViewModel.Profile?.DisplayName}`）、`bind:value` 双向绑定以及 `IAsyncRelayCommand` 异步命令状态同步，全程 **Native AOT 0 个 IL 警告**。

纯 C# 侧也可直接调用：
- `CompiledBinding.ToSignal(...)` / `CompiledBinding.BindPropertyPath(...)`
- `CommandBinding.BindCommand(...)`

---

## 4. `<style>` 区块：Token-CSS 与编译期 LESS

```xml
<style scoped lang="less" token="AliasToken">
@pad: 8px;
@brand: {token.ColorPrimary};

.pill(@h: 32px) {
  height: @h;
  border-radius: @h / 2;
}

.action-btn {
  .pill(36px);
  padding: (@pad / 2) (@pad * 2);
  background: @brand;
  color: #FFFFFF;

  &:hover {
    background: lighten(@brand, 15%);
  }

  &:active {
    background: darken(@brand, 15%);
  }

  &[data-variant="ghost"] {
    background: fade(@brand, 15%);
  }
}
</style>
```

### 4.1 `<style>` 标签属性

| 属性 | 说明 |
| :--- | :--- |
| `scoped` | 启用组件作用域隔离（`StyleKey.ScopeId`），父子组件同名类互不污染，同时保留 CSS 排版继承属性沿树穿透 |
| `lang="less"` | 启用零反射编译期 LESS 预处理器（`LessCompiler`） |
| `token="TypeName"` | 指定强类型 Design Token（默认 `AliasToken`，也支持 `MapToken`、`SeedToken`、`ButtonToken` 或任意自定义 `[DesignToken]` 结构） |

### 4.2 编译期 LESS 特性

- **注释**：支持 `//` 单行注释与 `/* ... */` 块注释（保留 `url(https://...)`）。
- **变量与插值**：`@var: value;` 与选择器插值 `@{var}`（词法作用域 + 调用方回退作用域）。
- **嵌套与 `&` 展开**：支持任意层嵌套、多 `&` 独立笛卡尔展开与伪类/属性组合（`&:hover`、`&.active`、`&-primary`、`&[data-state="on"]`）。
- **算术运算**：支持 `+`、`-`、`*`、`/` 与括号优先级；静态常量折叠保留单位，涉及 `{token.*}` 时自动降级生成高效 C# 算术表达式（仅允许无单位或 `px` 与 Token 组合，非法相对单位组合报 `WOW015`）。
- **Mixin**：支持无参、带参、默认值与命名参数，并带循环调用检测（`WOW014`）。
- **颜色函数**：支持 `lighten(color, pct)`、`darken(color, pct)`、`fade(color, pct)`、`mix(c1, c2[, weight])`；静态颜色在编译期折叠为常量，动态 Token 颜色自动降级为 `FastColor.Lighten` / `FastColor.Darken` / `FastColor.Mix` / `ColorRgba.WithAlpha`。

### 4.3 支持的选择器与伪类

- **基础与组合选择器**：`.class`、`.a.b`、标签选择器、`*`、后代组合器（空格）、直接子代组合器（`>`）、逗号选择器列表
- **属性选择器**：`[data-*]` 全部 7 种算子（`[attr]`、`=`、`~=`、`|=`、`^=`、`$=`、`*=`）
- **伪类（8 种）**：`:hover`、`:active`、`:focus`、`:focus-visible`、`:disabled`、`:checked`、`:selected`、`:loading`

### 4.4 支持的 CSS 与布局属性目录（`CssPropertyCatalog`）

所有未在目录中的属性或非法静态值均会产生精确源码定位的 **`WOW011` 警告**（不再静默忽略）：

| 类别 | 支持的属性 |
| :--- | :--- |
| **尺寸与盒模型** | `width`、`height`、`min-width`、`max-width`、`min-height`、`max-height`、`padding`、`margin`（含 `auto`）、`border`、`border-width`、`border-color`、`border-radius` |
| **视觉与排版** | `background`、`background-color`、`color`、`font-size`、`font-weight`、`line-height`、`opacity`、`box-shadow`（支持 1~3 层与 `{token.BoxShadow}`） |
| **Flexbox L1** | `display`（`flex` / `grid`）、`flex-direction`、`flex-wrap`、`flex-grow`、`flex-shrink`、`flex-basis`、`justify-content`、`align-items`、`align-self`、`align-content`、`order`、`gap`、`row-gap`、`column-gap` |
| **CSS Grid L1** | `grid-template-columns`、`grid-template-rows`（`px`、`%`、`fr`、`auto`、`minmax()`、`repeat()`）、`grid-auto-rows`、`grid-auto-columns`、`grid-auto-flow`、`grid-column`、`grid-row`、`grid-column-start/end`、`grid-row-start/end`、`justify-items`、`justify-self` |
| **定位与溢出** | `position`（`static` / `relative` / `absolute` / `fixed`）、`top`、`right`、`bottom`、`left`、`inset`、`z-index`、`overflow`、`overflow-x`、`overflow-y` |

**值与单位**：`px`、`%`、`em`、`rem`、`auto`、`calc()` 线性组合；`#RGB` / `#RGBA` / `#RRGGBB` / `#RRGGBBAA`、`rgb()` / `rgba()`、`hsl()` / `hsla()` 与标准命名色。

---

## 5. 纯 C# 声明式 API 对等能力（`DeclarativeUi`）

无需 `.wowui` 时，可直接在 C# 中继承 `DeclarativeComponent` 并使用 `WowUI.Controls.Ui` 静态入口构建完全等价的零反射 UI 树：

- 元素工厂：`Ui.Div`、`Ui.Text`、`Ui.Button`、`Ui.Span`、`Ui.Input`、`Ui.Image`、`Ui.ScrollView`、`Ui.Element`、`Ui.Fragment`、`Ui.Component<T>`、`Ui.If`、`Ui.Switch`、`Ui.For`、`Ui.Slot`
- 链式修饰：`.Class()`、`.ClassWhen()`、`.Style()`、`.StyleWhen()`、`.Transform()`、`.Layout()`、`.Data()`、`.BindValue()`、`.OnClick()`、`.On()`、`.Command()`、`.Ref()`、`.Children()`、`.Boundary()`、`.TabIndex()`、`.State()`、`.StateWhen()`

---

## 6. 编译器诊断代码速查表

| 代码 | 级别 | 触发场景 |
| :--- | :--- | :--- |
| `WOW001` | Warning | 空的 `.wowui` 文件 |
| `WOW002` | Error | 缺少 `<template>` 区块 |
| `WOW003` | Error | 顶层指令（`@namespace` / `@using` / `@import` / `@param`）语法无效 |
| `WOW004` | Error | 未闭合的注释、块、括号或插值表达式 |
| `WOW005` | Error | 闭合标签不匹配（`</...>`） |
| `WOW006` | Warning | `<template>` 存在多个根元素 |
| `WOW007` | Error | 模板元素或 `<slot>` 未闭合 |
| `WOW008` | Warning | 无效的 CSS 声明语法 |
| `WOW009` | Error | 无效的 CSS 选择器 |
| `WOW010` | Error | 无效的 `<style token="...">` C# 类型名 |
| `WOW011` | Warning | 不支持的 CSS 属性或非法静态属性值 |
| `WOW012` | Error | 未定义的 LESS 变量 `@name` |
| `WOW013` | Error | 无效的 LESS Mixin 定义或参数列表 |
| `WOW014` | Error | 检测到循环 LESS Mixin 调用 |
| `WOW015` | Error | LESS 语法、颜色函数参数、除零或不兼容单位运算错误 |
| `WOW016` | Error | 无效的 `@if` / `@for` / `@switch` / `@case` / `@default` 控制流语法 |
| `WOW020` | Error | 标注 `[DesignToken]` 的类型形态不合法（需为非泛型顶层 `struct`/`class` 且具备匹配公有构造或无参构造） |
