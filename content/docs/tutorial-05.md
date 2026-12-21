# 第 05 章：`.wowui` 组件语法进阶与双向互操作

真实应用不会把所有 UI 塞进一个 `QuickNoteCard.wowui`。本章带你掌握 `.wowui` 的进阶核心能力：

1. 使用 **`.wowui.cs` 代码后置**拆分界面与逻辑。
2. 使用相对路径 **`@import`** 引入子组件（`.wowui`）、外置样式（`.css`/`.less`）与编译期矢量图标（`.svg`）。
3. 使用 **默认与具名 `<slot>`** 打造容器组件 **`NotePanel.wowui`**。
4. 掌握 **`@if` / `@for (key:)` / `@switch`**、`bind:value`、`style:*` 合成器快车道与 **14 类事件绑定**。
5. 在 `.wowui` 与纯 C# **`DeclarativeComponent` / `Ui.*`** 之间双向无缝互操作。

---

## 5.1 准备工作：创建共享资源目录

继续在 `G:\work\NoteDesk` 中新建 `Assets\` 和 `Styles\` 目录：

```powershell
New-Item -ItemType Directory -Force -Path G:\work\NoteDesk\Assets, G:\work\NoteDesk\Styles | Out-Null
```

### ① 新建外置样式 `Styles\fields.css`

```css
.note-input {
  height: 36px;
  padding: 0px 12px;
  border-width: 1px;
  border-color: {token.ColorBorder};
  background: {token.ColorBgContainer};
  color: {token.ColorText};
  border-radius: {token.BorderRadius};
}

.note-input:focus {
  border-color: {token.ColorPrimary};
}
```

### ② 新建矢量图标 `Assets\note-icon.svg`

```xml
<svg viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="2" stroke-linecap="round" stroke-linejoin="round">
  <path d="M14 2H6a2 2 0 0 0-2 2v16a2 2 0 0 0 2 2h12a2 2 0 0 0 2-2V8z" />
  <polyline points="14 2 14 8 20 8" />
  <line x1="8" y1="13" x2="16" y2="13" />
  <line x1="8" y1="17" x2="13" y2="17" />
</svg>
```

> **零 XML 运行时依赖！** `WowUI.Compiler` 的 `SvgAssetParser` 会在编译期把 `.svg` 子集（`<path>`、`<rect>`、`<circle>`、`<ellipse>`、`<line>`、`<polyline>`、`<polygon>`、`<g>` 与 2D `transform`）预烘焙为原生 GPU `VectorPath` 组件，生成在 `WowUI.Generated.Svg` 命名空间下，运行时完全不依赖 `System.Xml`，且会禁用 DTD/外部实体防止 XXE。

---

## 5.2 编写带 `<slot>` 与路径 `@import` 的容器组件：`Components\NotePanel.wowui`

创建 **`G:\work\NoteDesk\Components\NotePanel.wowui`**：

```wowui
@namespace NoteDesk.Components;
@import NoteIcon = "../Assets/note-icon.svg";
@import "../Styles/fields.css";

@component NotePanel(
  string Heading = "笔记面板",
  bool Elevated = false
) {
  return (
    <div class="panel" class:elevated={Elevated}>
      <div class="panel-header">
        <div class="panel-title-group">
          <NoteIcon Size={16f} />
          <text class="panel-heading">{Heading}</text>
        </div>
        <slot name="extra" />
      </div>
      <div class="panel-body">
        <slot>
          <text class="panel-empty">暂无内容</text>
        </slot>
      </div>
    </div>
  );
}

<style scoped lang="less" token="AliasToken">
.panel {
  flex-direction: column;
  padding: {token.PaddingMD};
  gap: {token.MarginSM};
  background: {token.ColorBgContainer};
  border: 1px solid {token.ColorBorderSecondary};
  border-radius: {token.BorderRadiusLG};

  &.elevated {
    border-color: {token.ColorPrimary};
    box-shadow: {token.BoxShadow};
  }
}

.panel-header {
  flex-direction: row;
  align-items: center;
  justify-content: space-between;
  gap: 8px;
}

.panel-title-group {
  flex-direction: row;
  align-items: center;
  gap: 6px;
}

.panel-heading {
  font-size: {token.FontSizeLG};
  font-weight: 600;
  color: {token.ColorText};
}

.panel-body {
  flex-direction: column;
  gap: 8px;
}

.panel-empty {
  font-size: {token.FontSize};
  color: {token.ColorTextSecondary};
}
</style>
```

### `@import` 与 `@using` 的清晰分工

1. **名称用 `@using`**：命名空间引用（`@using WowUI.AntDesign;`）和纯 C# / NuGet 类型别名（`@using UiCard = MyApp.Components.WowCard;`）。
2. **项目内文件用带引号相对路径 `@import`**：仅接受以 `./` 或 `../` 开头的项目相对路径，仅支持 `.wowui`、`.css`、`.less`、`.svg`：
   - `@import NoteIcon = "../Assets/note-icon.svg";`：显式指定别名导入 SVG 组件（不写别名则按文件名派生 PascalCase，如 `save-icon.svg` → `SaveIcon`）。
   - `@import "../Styles/fields.css";`：有序合并外部样式表（**外部 `@import` 声明顺序 → 本地 `<style>` 最后**），C+D 默认全部 `scoped` 隔离；不同文件的 `.less` 变量和 Mixin 不互相泄漏。
   - **禁止导入 `.cs` / `.g.cs`**、禁止越出项目根目录、禁止远程 URI、禁止样式表内部递归 `@import`；路径大小写必须与磁盘严格一致（跨平台保证）。相关错误会给出 `WOW021`～`WOW025` 精准诊断。

### 默认插槽与具名插槽投影

- 子组件中写 `<slot>回退内容</slot>` 或 `<slot name="extra" />`。
- 父组件调用时：
  - 直接写在标签内的内容进入默认 `<slot>`。
  - 在单个子元素/子组件上写 `slot="extra"` 即可投递进具名插槽。
  - 如果要一次性投递多个平级节点而不增加额外包裹 `<div>`，使用 `<template slot="extra">...</template>`。
- 如果传了目标组件静态 `<slot name="...">` 中不存在的插槽名，编译器会直接报错 **`WOW030`**。

---

## 5.3 用 `.wowui.cs` 代码后置拆分逻辑

当组件状态、事件和异步方法变多时，把 C# 成员拆到同目录的 **`同名.wowui.cs`** 文件中（VS 与 VS Code 扩展会自动折叠嵌套）。参考仓库中的 `samples/WowUI.Demo.Shared/Interop/Pages/Owner/index.wowui` 与 `index.wowui.cs`：

```csharp
// Components/NotePanel.wowui.cs（示例）
namespace NoteDesk.Components;

public partial class NotePanel
{
    protected override void OnMounted()
    {
        // 组件挂载完成、RootNode 已就绪
    }

    protected override void OnUnmounting()
    {
        // 卸载前清理外部资源（Signal/Effect/事件已由 DisposableBag 自动清理）
    }
}
```

- 无需 `@import` `.wowui.cs` 文件，C# 编译器与 LSP 会按命名空间和类名自动合并 `partial class`。
- 需要生成 `OnBuilding` / `OnBuilt` 这两个底层构建钩子时，在 `.wowui` 顶部加上 `@codebehind;`（或 `@inherits AntComponentBase;`）。
- 在异步事件方法（`async Task`）中，**始终使用组件自带的 `UnmountToken`** 检查或取消，避免组件卸载后继续写回已释放状态。

---

## 5.4 控制流、`bind:value`、`style:*` 快车道与 14 类事件

### ① 条件分支 `@if` / `@else if` / `@else`

```wowui
@if (IsLoading.Value) {
  <text>正在加载...</text>
} @else if (Items.Count == 0) {
  <text>暂无任务</text>
} @else {
  <text>共 {Items.Count} 项</text>
}
```

编译为零幽灵节点的 `ReactiveSlotBindings.BindConditional`；分支切走时自动卸载旧分支并退订其全部订阅。

### ② 带 Key 的列表 `@for`

```wowui
@for (var item in Notes; key: item.Id; index: idx) {
  <div class="note-row" data-id={item.Id}>
    <text>#{idx}: {item.Title}</text>
  </div>
}
```

- 若 `Notes` 是 `ObservableCollection<T>`，走增量 `Add`/`Remove`/`Move`/`Replace`/`Reset` 协调路径。
- 若是普通 `IEnumerable<T>` 或 `Signal<List<T>>`，走 Patience-Sorting **LIS 最小节点移动**算法，同 `key` 项原地更新而不重建节点。

### ③ 分支匹配 `@switch` / `@case` / `@default`

```wowui
@switch (Status.Value) {
  @case "loading":
    <text>加载中...</text>
  @case "ready":
    <text>就绪</text>
  @default:
    <text>空闲</text>
}
```

### ④ 双向绑定 `bind:value`

零反射支持 `string`、`int`、`float`、`double`、`decimal`、`bool`，可绑定 `Signal<T>`、`Signal<T>.Value` 或 `INotifyPropertyChanged` 多段属性路径：

```wowui
<input class="note-input" bind:value={Draft.Value} />
<input class="note-input" bind:value={ViewModel.DraftTitle} />
```

### ⑤ 内联快车道 `style:*` 与状态属性 `state:*`

- **合成器快路径（推荐做高频动画/拖拽）**：`style:translateX`、`style:translateY`、`style:opacity` —— 仅标脏 `DirtyFlags.Compositor`，**零布局、零重绘、零样式缓存失效**。
- **内联视觉/布局槽**：`style:width`、`style:height`、`style:background`、`style:backgroundColor`、`style:color`、`style:borderColor`、`style:borderWidth`、`style:padding`、`style:margin`、`style:gap`、`style:borderRadius`、`style:fontSize`、`style:fontFamily`（或 `style:font-family`）、`style:scaleX`、`style:scaleY`、`style:rotate`。
- **伪类状态与渲染边界**：`state:disabled={bool}`、`state:checked`、`state:selected`、`state:loading`、`state:hover`、`state:active`、`state:focus`、`state:focus-visible`、`tabindex="0"`、`boundary="repaint" | "relayout" | "both"`。

### ⑥ 全部 14 类原生事件与 `WOW029` 异步安全边界

原生元素支持 `onClick`、`onDoubleClick`、`onPointerDown`、`onPointerUp`、`onPointerEnter`、`onPointerLeave`、`onPointerMove`、`onPointerCancel`、`onKeyDown`、`onKeyUp`、`onFocus`、`onBlur`、`onScroll`、`onTextInput`，同时兼容：

- 0 参 `Action`
- `Action<RoutedEvent>`（可调 `e.StopPropagation()` / `e.PreventDefault()`）
- 异步 `Func<Task>` / `Func<ValueTask>`（由 `UiAsyncRuntime.RunFireAndForget` 托管并观察异常）

> [!CAUTION]
> **注意 `WOW029` 编译期拦截**：原生 `<button onClick={SaveAsync}>` 支持异步方法，但把 `async () => ...` 或 `Func<Task>` 赋给同步 `Action?` 组件属性（如 `AntButton.OnClick`）会被编译期报错 **`WOW029`**，防止任务被静默丢弃或退化为 `async void`。此时应显式用 `UiAsyncRuntime.RunFireAndForget(SaveAsync)` 包装，或把自定义组件属性声明为 `Func<Task>?`。

---

## 5.5 与纯 C# `DeclarativeComponent` / `Ui.*` 双向互操作

在 WowUI 中，`.wowui` 和纯 C# 声明式组件继承同一个 `WowComponent` 基类，可以任意方向嵌套（例如 `C# 页面 → .wowui 卡片 → C# 按钮`）。以下是与 `NotePanel.wowui` 等价的纯 C# 写法示例（参考 `samples/WowUI.Demo.Shared/Interop/Pages/Owner/PureOwnerPage.cs`）：

```csharp
using WowUI.Controls;
using WowUI.Core;
using WowUI.Reactive;
using WowUI.Style;
using NoteDesk.Components;

namespace NoteDesk.Pages;

public sealed class PureSummaryBanner : DeclarativeComponent
{
    private static readonly ComponentStyleKey Key =
        ComponentStyleKey.Register("NoteDesk.Pages.PureSummaryBanner");

    public Signal<string> Note { get; } = new("");
    public Signal<bool> ShowHint { get; } = new(true);

    public override ComponentStyleKey StyleKey => Key;

    protected override UiNode Render() =>
        Ui.Component(() => new NotePanel { Heading = "纯 C# 互操作示例", Elevated = true })
          .Slot("extra", Ui.Span("C#").Class("pill"))
          .Children(b =>
          {
              b.Input(Note).Class("note-input");
              // 语句块 UiChildrenBuilder 里可直接使用标准 C# if / for / foreach / switch
              b.Dynamic(d =>
              {
                  if (ShowHint.Value)
                  {
                      d.Text($"当前输入：{Note.Value}");
                  }
              });
          });

    protected override void BuildStyles(StyleSheetBuilder css, in AliasToken token)
    {
        css.Rule(".pill")
            .Padding(2f, 8f)
            .BorderRadius(token.BorderRadiusSM)
            .Background(token.ColorPrimaryBg)
            .Color(token.ColorPrimary);
    }
}
```

- 在纯 C# 中调用 `.wowui` 组件：`Ui.Component(() => new NotePanel { ... })`。
- 在 `.wowui` 中调用纯 C# 组件：`@using NoteDesk.Pages;` 后直接写 `<PureSummaryBanner />`（要求公开无参构造，只允许给公开可写属性赋值，否则报 `WOW029`）。

---

## 验证本阶段成果

在 `G:\work\NoteDesk` 中确认添加 `Assets\note-icon.svg`、`Styles\fields.css`、`Components\NotePanel.wowui` 后执行：

```powershell
dotnet build -warnaserror
```

只要出现 **0 个警告、0 个错误**，就说明编译期 `.svg` 导入、外置 `.css` 层叠与 `<slot>` 全部通过校验。如果想查看官方最完整的 C+D 互操作示例，可以浏览仓库的 `samples/WowUI.Demo.Shared/Interop/` 目录。

---

## 下一章

组件结构已经能够自由拆分与互操作了。在 [第 06 章：响应式内核、MVVM 与流式编程](06-reactivity-mvvm-and-async.md) 中，我们会把 `NoteDesk` 的状态管理升级为完整的数据流体系：Glitch-Free Signal、`WowUI.Reactive.R3`（首选）、`Rx.NET` 兼容包与 `CommunityToolkit.Mvvm` 零反射绑定。
