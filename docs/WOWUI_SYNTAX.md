# `.wowui` 单文件组件语法参考（WOWUI Syntax Reference）

`.wowui` 是 WowUI 的声明式单文件组件格式，由 Roslyn 增量源生成器（`WowUI.Compiler` / `WowUiSourceGenerator`）在编译期直接降级为零反射、Native AOT 兼容的 C# `partial class` 与强类型 CSS-in-C# 样式工厂，无运行时模板解析与 Virtual DOM Diff 开销。

---

## 1. 文件结构与顶层指令

`.wowui` 同时支持两种完全互通的组件写法（共用同一模板树、响应式内核与 CSS-in-C# 样式引擎，旧文件无需迁移）：

- **C+D `@component` 声明形式（推荐用于新业务页与组件拆分）**：通过 `@component Name(Params) { ... return (...); }` 显式导出类型名与参数，支持带引号的项目相对路径 `@import`（`.wowui` / `.css` / `.less` / `.svg`）、同文件或 `.wowui.cs` 代码后置逻辑以及多源样式层叠（默认 `scoped`），详见 **§1.1**；
- **经典三段式形式（向后兼容）**：由顶层指令与 `<script>`、`<template>`、`<style>` 区块组成，组件类名默认取自文件名。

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
| `@namespace` | `@namespace Foo.Bar;`（末尾分号可选） | 指定生成类的命名空间 |
| `@using` | `@using System.Collections.ObjectModel;` 或 `@using UiCard = MyApp.Components.WowCard;` | 向生成文件添加 C# `using` 命名空间引用或强类型别名 |
| `@import` | `@import "./components/PageShell.wowui";`、`@import AdminCard = "./admin/WowCard.wowui";`、`@import LogoIcon = "./assets/logo.svg";`、`@import "./assets/save-icon.svg";`、`@import "./index.less";` 或旧式 `@import Alias = Namespace.TypeName` | 带引号路径按当前文件目录引入项目内 `.wowui` 组件、`.svg` 矢量图标组件或 `.css`/`.less` 样式文件；无引号旧式语法继续注册命名空间或组件别名 |
| `@component` | `@component OwnerPage(OwnerText T) { ... return (...); }` | C+D 单文件组件声明：显式声明导出类名、泛型参数/约束、强类型响应式参数、类成员区与末尾视图返回（不可与三段式 `<script>`/`<template>` 混用） |
| `@param` | `@param Type Name [= defaultValue]` | 经典三段式声明强类型组件参数；自动生成惰性作用域 `Signal<T>` 支撑字段，父组件传入的响应式表达式变更时自动细粒度更新并触发 `OnParametersUpdated()` |
| `@inherits` | `@inherits AntComponentBase` | 指定组件基类（缺省为 `WowComponent`），自动生成 `RegisterGeneratedStyleSheet` 及 `OnBuilding`/`OnBuilt` 代码后置构建钩子 |
| `@typeparam` | `@typeparam TItem where TItem : notnull` | 声明泛型类型参数与可选约束（支持多行），并生成非泛型伴生 `<Name>Styles` 静态类避免泛型样式代码膨胀 |
| `@codebehind` | `@codebehind` | 在使用默认 `WowComponent` 基类时显式启用 `OnBuilding` / `OnBuilt` 代码后置分部方法钩子 |
| `@stylekey` | `@stylekey "AntButton"` | 显式指定 `ComponentStyleKey` 注册名称以复用既有样式作用域 ID |

> 经典三段式组件类名默认取自 `.wowui` 文件名（例如 `AntAlert.wowui` 生成 `public partial class AntAlert`）；C+D `@component` 则始终以显式导出名为类名（例如 `pages/owner/index.wowui` 中 `@component OwnerPage(...)` 导出 `OwnerPage`，而非 `index`）。两者均可配合同名 `.wowui.cs` `partial class` 代码后置文件（IDE 自动折叠嵌套）。

### 1.1 C+D `@component` 语法、路径导入与多源样式

```wowui
@namespace Market.Pages.Owner;
@using Market.Components;
@using UiCard = Market.Components.WowCard;
@import "./components/PageShell.wowui";
@import "../../styles/fields.css";
@import "./index.less";

@component OwnerPage(OwnerText T) {
    private readonly Signal<string> Txt = new("");
    private readonly Signal<bool> Saving = new(false);

    private async Task SaveTxtAsync()
    {
        if (Saving.Value) return;
        var ct = UnmountToken;
        Saving.Value = true;
        try { await Drafts.SaveAsync(Txt.Value, ct); }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { }
        finally { if (!ct.IsCancellationRequested) Saving.Value = false; }
    }

    return (
        <PageShell Title={T.MyPlugins}>
            <button slot="extra" onClick={SaveTxtAsync} state:disabled={Saving.Value}>
                {Saving.Value ? T.Saving : T.Save}
            </button>
            <UiCard Title={T.Description}>
                <input class="note" bind:value={Txt.Value} />
            </UiCard>
        </PageShell>
    );
}

<style scoped lang="css" token="AliasToken">
.note { border-radius: {token.BorderRadiusLG}; }
</style>
```

#### 导出名与类成员拆分（同文件 / `.wowui.cs` 代码后置）

- **显式导出名与唯一性**：每个 C+D 文件声明一个 `@component`、一个末尾 `return (...);` 视图返回与单一根元素。类型身份由 `(Namespace, ExportName)` 唯一确定，同一命名空间下重复导出触发 `WOW026`（路径哈希仅用于防 `.g.cs` 生成文件名冲突，不解决类型重名）。
- **成员区与 `return`**：`@component Name(Params) { ... }` 中括号内参数自动生成与 `@param` 等价的强类型响应式属性；`return (...);` 之前可编写实例字段、属性、方法与生命周期钩子（不允许任意顶层执行语句，违例报 `WOW028`）；方法内部的 `return` 语句不会提前结束组件视图。
- **`.wowui.cs` 代码后置**：可将字段与方法移至同目录的 `index.wowui.cs`（`public partial class OwnerPage`），C# 编译器与 LSP 按命名空间和类型名自动合并 `partial` 成员，无需 `@import` `.cs` 文件；`@codebehind` 仅用于启用 `OnBuilding`/`OnBuilt` 分部钩子，不是文件导入指令。`WowUI.Compiler` 在编译期自动识别后置文件中的 `Signal<T>` 与 ViewModel 属性，保障 `bind:value` 双向绑定与细粒度响应式追踪完全一致。

#### 路径 `@import` 与 `@using` 规则

1. **名称用 `@using`**：命名空间与纯 C# 类型别名遵循标准 C# 语义（`@using Market.Components;`、`@using UiCard = Market.Components.WowCard;`），跨项目引用、NuGet 控件与纯 C# 组件均通过类型系统可见。
2. **文件用带引号的 `@import`**：仅接受以 `./` 或 `../` 开头的项目内相对路径，并仅支持 `.wowui`、`.css`、`.less`、`.svg`（禁止导入 `.cs`/`.g.cs`、禁止为样式指定别名、禁止样式表内部递归 `@import`，违例报 `WOW025`）。
3. **严格路径校验**：规范化后严格校验项目输入存在性（`WOW021`）、禁止越界/绝对路径/远程 URI（`WOW022`）及跨平台大小写一致（`WOW023`）。**显式路径解析失败时绝不退回全局同名组件**；不同导入导出同名短名时报错 `WOW027` 并提示使用 `@import Alias = "./path.wowui";`（或 `@import Alias = "./path.svg";`）。

#### 编译期 `.svg` 矢量直接导入

`.wowui` 支持通过项目相对路径 `@import` 直接将本地 `.svg` 文件编译为原生 GPU 矢量组件（`ElementTag.Path` + `VectorPathTable`），无需运行时 XML 解析：

```wowui
@import LogoIcon = "./assets/logo.svg";   // 显式指定组件别名
@import "./assets/save-icon.svg";         // 自动按文件名派生 PascalCase 组件名 SaveIcon（数字开头自动加 Svg 前缀）

@component Toolbar() {
    return (
        <div class="bar">
            <LogoIcon Size={24} Color={ColorRgba.FromHex(0x1677FF)} />
            <SaveIcon Size={16} Rotate={0} ClassName="save-glyph" OnClick={HandleSave} />
        </div>
    );
}
```

- **响应式组件参数**：生成的 `.svg` 组件自动暴露 `Size`（`float`，默认取 `viewBox`/显式宽高并保持纵横比）、`Width`（`float?`）、`Height`（`float?`）、`Color`（`ColorRgba?`，驱动 SVG 内 `currentColor` 填充/描边；未传时继承祖先 CSS `color`）、`Rotate`（`float`）、`ClassName`（`string?`）与 `OnClick`（`Action?`），并同时兼容 `.wowui` 模板与纯 C# 互操作契约。
- **零 XML Native AOT 编译**：`SvgAssetParser` 在编译期将 UI SVG 子集（`<path>`、`<rect>`、`<circle>`、`<ellipse>`、`<line>`、`<polyline>`、`<polygon>`、嵌套 `<g>` 属性继承、内联 `style="..."` 与 2D 仿射 `transform`）预烘焙为规范化路径与进程级静态共享 `SharedSpec`（生成于 `WowUI.Generated.Svg` 命名空间），运行时仅调用 `VectorPath.ParseSvg`，**零 `System.Xml` 运行时依赖、零反射、100% Native AOT 兼容**；且仅对实际被导入的 `.svg` 生成代码。
- **安全与子集诊断（`WOW031`）**：禁用 DTD/外部实体解析（防 XXE）；XML 语法错误、空几何、缺少 `<svg>` 根或 DTD 拒收报 `WOW031` Error，非子集浏览器标签（如 `<filter>`、`<script>`、`<foreignObject>`、`<image>`、`<use>`、`<text>`、`<animate*>`）报 `WOW031` Warning 并安全跳过。

#### 多源样式层叠与组件隔离

- **有序层叠**：组件样式按「外部 `@import` 的 `.css`/`.less` 声明顺序 → 本地 `<style>` 块最后」合并，统一遵循正常 CSS 选择器特异性级联，同等特异性时后者覆写前者；重复导入同一外部样式路径触发 `WOW024` 警告。
- **独立编译与默认 `scoped`**：按扩展名独立编译，外部 `.less` 变量与 Mixin 不跨文件泄漏。C+D `@component` 默认启用组件作用域隔离（`scoped`），经典三段式保持原有显式 `scoped` 语义不变。
- **统一 Token 上下文**：每个组件共享单一强类型 Token 上下文（默认 `AliasToken`）；本地 `<style token="CardToken">` 指定的 Token 类型对全部外置与内嵌样式来源生效。当组件仅使用外置样式表但需非默认 Token 时，可写空标签 `<style scoped token="CardToken"></style>` 声明。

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
  `style:width`、`style:height`、`style:background`、`style:backgroundColor`、`style:color`、`style:borderColor`、`style:borderWidth`、`style:padding`、`style:margin`、`style:gap`、`style:borderRadius`、`style:fontSize`、`style:fontFamily` / `style:font-family`、`style:scaleX`、`style:scaleY`、`style:rotate`
- **元素状态、焦点与渲染边界**：
  `state:disabled={bool}` / `state:checked` / `state:selected` / `state:loading` / `state:hover` / `state:active` / `state:focus` / `state:focus-visible`、`tabindex="0"` / `tabindex={intExpr}`、`boundary="repaint" | "relayout" | "both"`

```xml
<div style:translateX={Tx.Value} style:translateY={Ty.Value} style:opacity={Alpha.Value} />
```

#### 事件绑定（全部 14 类）

原生元素事件绑定均同时支持 **0 参 `Action`**、**`Action<RoutedEvent>`**（可调用 `e.StopPropagation()` / `e.PreventDefault()`），以及异步 **`Func<Task>` / `Func<ValueTask>`**（由 `UiAsyncRuntime.RunFireAndForget` 托管并安全观察异常，建议配合 `UnmountToken` 取消卸载后的状态回写），卸载时自动解绑：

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
| **视觉与排版** | `background`、`background-color`、`color`、`font-family`（支持单字体/引号名/逗号回退栈与自动继承）、`font-size`、`font-weight`、`line-height`、`opacity`、`box-shadow`（支持 1~3 层与 `{token.BoxShadow}`） |
| **Flexbox L1** | `display`（`flex` / `grid`）、`flex-direction`、`flex-wrap`、`flex-grow`、`flex-shrink`、`flex-basis`、`justify-content`、`align-items`、`align-self`、`align-content`、`order`、`gap`、`row-gap`、`column-gap` |
| **CSS Grid L1** | `grid-template-columns`、`grid-template-rows`（`px`、`%`、`fr`、`auto`、`minmax()`、`repeat()`）、`grid-auto-rows`、`grid-auto-columns`、`grid-auto-flow`、`grid-column`、`grid-row`、`grid-column-start/end`、`grid-row-start/end`、`justify-items`、`justify-self` |
| **定位与溢出** | `position`（`static` / `relative` / `absolute` / `fixed`）、`top`、`right`、`bottom`、`left`、`inset`、`z-index`、`overflow`、`overflow-x`、`overflow-y` |

**值与单位**：`px`、`%`、`em`、`rem`、`auto`、`calc()` 线性组合；`#RGB` / `#RGBA` / `#RRGGBB` / `#RRGGBBAA`、`rgb()` / `rgba()`、`hsl()` / `hsla()` 与标准命名色。

---

## 5. 纯 C# 声明式 API 对等能力与双向互操作

无需 `.wowui` 时，可直接在 C# 中继承 `DeclarativeComponent` 并使用 `WowUI.Controls.Ui` 静态入口构建完全等价的零反射 UI 树：

- 元素工厂：`Ui.Div`、`Ui.Text`、`Ui.Button`、`Ui.Span`、`Ui.Input`、`Ui.Image`、`Ui.FontIcon`、`Ui.Svg`、`Ui.ScrollView`、`Ui.Element`、`Ui.Fragment`、`Ui.Empty`（`Ui.Nothing()`）、`Ui.Component<T>`、`Ui.If`、`Ui.Switch` / `Ui.Switch<T>`、`Ui.For`、`Ui.ForReactive`、`Ui.Dynamic`、`Ui.Repeat`、`Ui.Each`、`Ui.Slot`
- 链式修饰：`.Class()`、`.ClassWhen()`、`.Style()`（含 `s.FontFamily(...)`）、`.StyleWhen()`、`.Transform()`、`.Layout()`、`.Data()`、`.BindValue()`、`.OnClick()`、`.On()`、`.Command()`、`.Ref()`、`.Children()`（支持 `params ReadOnlySpan<UiNode?>` 与 `Action<UiChildrenBuilder>`）、`.Slot()`、`.Boundary()`、`.TabIndex()`、`.State()`、`.StateWhen()`

### 5.1 纯 C# 控制流体验增强、图标字体与矢量 SVG 原语

```csharp
protected override UiNode Render() =>
    Ui.Div("panel", b =>
    {
        // 语句块 UiChildrenBuilder：直接使用标准 C# if / for / foreach / switch 与局部变量
        b.Div("header", h =>
        {
            h.FontIcon("FluentIcons", "\uE74E", size: 18f);
            h.Svg("<svg viewBox=\"0 0 24 24\"><path d=\"M4 12h16\" stroke=\"currentColor\"/></svg>", size: 18f);
            h.Text("Dashboard");
        });

        // 可空 UiNode? 自动跳过（或返回零分配单例 Ui.Empty）
        b.Add(_showNotice ? Ui.Text("Static banner") : null);

        // 静态展开：Ui.Repeat / Ui.Each（零包裹 UiFragment）
        b.Repeat(3, i => Ui.Span($"Step {i + 1}"));
        b.Each(_staticTags, (tag, idx) => Ui.Span($"{idx}:{tag}"));

        // 泛型响应式分支：值相等时保持已挂载子树存活
        b.Switch(StatusSignal, status => status switch
        {
            "loading" => Ui.Text("Loading..."),
            "ready" => Ui.Text("Ready"),
            _ => Ui.Empty
        });

        // 逐项原地响应式列表：同 Key 项通过每项 IReadOnlySignal<TItem> / IReadOnlySignal<int> 原地更新不重建节点
        b.ForReactive(() => Items.Value, static item => item.Id, (itemSig, idxSig) =>
            Ui.Div("row",
                Ui.Text(() => $"#{idxSig.Value}: {itemSig.Value.Title}")));

        // 局部响应式逃生舱：追踪内部读取的 Signal 并仅替换该锚点子树，隔离内部细粒度 Effect
        b.Dynamic(d =>
        {
            if (!ShowAdvanced.Value) return;
            foreach (var section in ActiveSections.Value)
            {
                d.Div("section").Text(section);
            }
        });
    });
```

- **语句块构建器 `UiChildrenBuilder`**：`Ui.Div`、`Ui.Span`、`Ui.Button`、`Ui.ScrollView`、`Ui.Fragment`、`Ui.If`、`Ui.Dynamic` 及 `.Children(b => { ... })` 均提供 `Action<UiChildrenBuilder>` 重载，可在回调中自然编写标准 C# `if`/`for`/`foreach`/`switch`，且 `b.Div(...)`/`b.Text(...)` 等方法返回追加后的节点以继续链式配置。
- **可空 `UiNode?` 与 `Ui.Empty`**：全部 `params ReadOnlySpan<UiNode?>`、`IEnumerable<UiNode?>` 及 `b.Add(UiNode?)` 入口自动跳过 `null`；需要显式无节点返回值时可使用零分配单例 `Ui.Empty`（等价 `Ui.Nothing()`）。
- **局部响应式逃生舱 `Ui.Dynamic(...)`**：接受 `Func<UiNode?>` 或 `Action<UiChildrenBuilder>`，求值阶段开启响应式追踪以捕获用户控制流读取的 Signal，挂载阶段进入 `RunUntracked` 以防止子节点的细粒度 `Effect` 误触发外层重建。
- **静态展开与细粒度响应式列表/分支**：`Ui.Repeat` / `Ui.Each` 面向静态或一次展开集合；`Ui.Switch<TValue>` 支持任意类型（可传 `IReadOnlySignal<TValue>` 与自定义 `IEqualityComparer<TValue>`）；`Ui.ForReactive` 在 `KeyedListReconciler`（LIS 最小移动 / `ObservableCollection<T>` 增量同步）之上提供逐项 `IReadOnlySignal<TItem>` 与 `IReadOnlySignal<int>`。
- **图标字体与矢量 SVG 组件**：
  - **`FontIcon` / `Ui.FontIcon`**：基于继承式 `font-family` 渲染图标字体字形（支持 `.wowui` `<FontIcon FontFamily="FluentIcons" Glyph="\uE74E" Size={18} />`、全局默认族 `FontIcon.DefaultFontFamily` 及纯 C# `Ui.FontIcon(...)`），暴露 `FontFamily`/`Glyph`/`Size`/`Color`/`FontWeight`/`Rotate`/`ClassName`/`OnClick` 响应式属性；
  - **`SvgIcon` / `Ui.Svg`**：渲染预构建 `NodeVectorPathSpec`（如编译期 `.svg` 导入生成的 `SharedSpec`）或运行时 `SvgXml`（经 `SvgDocumentParser` 进行 XXE/DTD 防护解析与 256 项有界线程安全 LRU 缓存），暴露 `Spec`/`SvgXml`/`Size`/`Width`/`Height`/`Color`/`Rotate`/`ClassName`/`OnClick`。

### 5.2 纯 C# ↔ `.wowui` 双向互操作契约

所有 `.wowui` 组件与纯 C# `DeclarativeComponent` 均基于同一 `WowComponent` 基类，支持任意方向嵌套（例如 `OwnerPage.cs` → `EditorCard.wowui` → `SaveButton.cs`）：

- **C# 调用 `.wowui` 生成类**：直接通过 `Ui.Component(() => new EditorCard { Copy = _copy, Saving = Saving, OnSave = SaveTxtAsync }).Slot("title", ...).Children(...)` 构造并传参；需要响应式更新时传递 `IReadOnlySignal<T>` 而非静态快照值。
- **`.wowui` 调用纯 C# 组件**：通过 `@using` 引入命名空间后直接使用 `<SaveButton Busy={Saving.Value} OnSave={OnSave}>...</SaveButton>`；要求组件具备可访问的无参构造函数，且仅暴露公开可写属性为模板参数（自动排除只读属性及 `StyleKey`/`RootNode`/`DefaultSlot`/`UnmountToken` 等框架内部属性，违例报 `WOW029`）。
- **插槽互通**：默认插槽统一映射到 `DefaultSlot`，具名插槽映射到 `SetSlot` / `.Slot("name", ...)` / `slot="name"`；当目标组件暴露静态 `<slot name="...">` 元数据时，未知具名插槽触发 `WOW030`（C# 动态槽位避免误报）。
- **事件签名边界**：自定义组件按属性原名赋值；小写 `onClick` 仅在目标组件显式声明了 `OnClick` 时才映射，且禁止同时指定两个入口。将异步 `Func<Task>`/`Func<ValueTask>` 或 `async () => ...` 赋给同步 `void` 委托属性（如 `Action? AntButton.OnClick`）会在编译期与 LSP 中报告 **`WOW029`**（禁止静默丢弃任务或退化为 `async void`；请显式用 `UiAsyncRuntime.RunFireAndForget(...)` 包装或声明 `Func<Task>?`）。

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
| `WOW010` | Error | 无效的 `<style token="...">` C# 类型名，或外部/内嵌样式中引用了目标 Token 上不存在的成员 |
| `WOW011` | Warning | 不支持的 CSS 属性或非法静态属性值 |
| `WOW012` | Error | 未定义的 LESS 变量 `@name` |
| `WOW013` | Error | 无效的 LESS Mixin 定义或参数列表 |
| `WOW014` | Error | 检测到循环 LESS Mixin 调用 |
| `WOW015` | Error | LESS 语法、颜色函数参数、除零或不兼容单位运算错误 |
| `WOW016` | Error | 无效的 `@if` / `@for` / `@switch` / `@case` / `@default` 控制流语法 |
| `WOW020` | Error | 标注 `[DesignToken]` 的类型形态不合法（需为非泛型顶层 `struct`/`class` 且具备匹配公有构造或无参构造） |
| `WOW021` | Error | 带引号的 `@import` 引用的 `.wowui` 组件、`.svg` 矢量资源或 `.css`/`.less` 样式文件不存在、无法读取或未声明在项目输入中（且绝不退回全局同名组件） |
| `WOW022` | Error | `@import` 路径越出项目根目录、使用绝对路径或远程 URI 协议（仅允许 `./` 或 `../` 项目相对路径） |
| `WOW023` | Error | `@import` 相对路径与实际文件大小写不匹配（保障跨平台构建一致性） |
| `WOW024` | Warning | 同一组件中重复 `@import` 相同路径的外部样式文件 |
| `WOW025` | Error | 不支持的 `@import` 文件类型（仅支持 `.wowui`/`.css`/`.less`/`.svg`，禁止 `.cs`/`.g.cs`）、为样式 `@import` 指定别名、或在样式表内部递归使用 `@import` |
| `WOW026` | Error | 同一命名空间下存在重复导出的组件全名（两个 `.wowui` 或非 `partial` C# 类型同名冲突） |
| `WOW027` | Error | 导入的组件短名或别名发生歧义冲突（需通过 `@import Alias = "..."` 或 `@using Alias = Namespace.Type;` 消歧） |
| `WOW028` | Error | C+D `@component` 声明头、参数列表、成员体（如顶层执行语句、混用三段式区块）或末尾 `return (...)` 视图返回语法无效 |
| `WOW029` | Error | 组件互操作契约不匹配：未知参数、只读或框架内部属性赋值、无公开无参构造、非 `WowComponent` 类型标签、重复事件入口，或将异步 `Task`/`ValueTask` 委托/lambda 赋给同步 `void` 事件属性（禁止静默丢弃任务或退化为 `async void`） |
| `WOW030` | Error | 传入自定义组件的具名 `slot="..."` 在目标组件静态声明的 `<slot name="...">` 元数据中不存在 |
| `WOW031` | Error / Warning | `.svg` 文件解析诊断：XML 语法错误、缺少 `<svg>` 根元素、空几何或 DTD/XXE 拒收触发 `Error`；非子集浏览器特性（如 `<filter>`、`<script>`、`<foreignObject>`、`<image>`、`<use>`、`<text>`、`<animate*>` 等）触发 `Warning` 并安全跳过 |
