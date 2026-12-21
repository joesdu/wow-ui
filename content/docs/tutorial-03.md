# 第 03 章：编写第一个 `.wowui` 组件

本章继续在上一章创建的 **`G:\work\NoteDesk`** 项目中，编写你的第一个 `.wowui` 单文件组件 **`QuickNoteCard.wowui`**（一个带置顶高亮切换和完成计数的待办卡片），逐段拆解它的每个组成部分、编译期生成原理，并用无头方式验证组件行为与布局尺寸。

---

## 3.1 新建文件：`Components\QuickNoteCard.wowui`

在 `G:\work\NoteDesk` 下新建 `Components` 文件夹并创建 **`Components\QuickNoteCard.wowui`**：

```powershell
New-Item -ItemType Directory -Force -Path G:\work\NoteDesk\Components | Out-Null
```

写入以下完整代码：

```wowui
@namespace NoteDesk.Components;
@using WowUI.AntDesign;
@using WowUI.Reactive;

@component QuickNoteCard(
  string Title = "今日待办",
  ConfigProvider? ThemeConfig = null
) {
  public Signal<int> CompletedCount { get; } = new(0);
  public Signal<bool> IsPinned { get; } = new(false);

  public void CompleteOne()
  {
    CompletedCount.Value++;
  }

  public void TogglePin()
  {
    IsPinned.Value = !IsPinned.Value;
  }

  return (
    <div class="note-card" class:pinned={IsPinned.Value}>
      <div class="note-header">
        <text class="note-title">{Title}</text>
        <button class="pin-btn" onClick={TogglePin}>
          {IsPinned.Value ? "已置顶" : "置顶"}
        </button>
      </div>

      <text class="note-count">已完成：{CompletedCount.Value} 项</text>

      <div class="note-actions">
        <AntButton Config={ThemeConfig}
                   Type={AntButtonType.Primary}
                   Text="完成 +1"
                   OnClick={CompleteOne} />
      </div>
    </div>
  );
}

<style scoped lang="less" token="AliasToken">
@card-pad: 16px;

.note-card {
  flex-direction: column;
  width: 360px;
  padding: @card-pad;
  gap: @card-pad / 2;
  background: {token.ColorBgContainer};
  border: 1px solid {token.ColorBorderSecondary};
  border-radius: {token.BorderRadiusLG};

  &.pinned {
    border-color: {token.ColorPrimary};
  }
}

.note-header {
  flex-direction: row;
  align-items: center;
  justify-content: space-between;
  gap: 8px;
}

.note-title {
  font-size: {token.FontSizeLG};
  font-weight: 600;
  color: {token.ColorText};
}

.note-count {
  font-size: {token.FontSize};
  color: {token.ColorTextSecondary};
}

.pin-btn {
  padding: 4px 10px;
  border-radius: {token.BorderRadiusSM};
  background: {token.ColorFillTertiary};
  color: {token.ColorText};

  &:hover {
    background: {token.ColorFillSecondary};
  }
}

.note-actions {
  flex-direction: row;
  gap: 8px;
}
</style>
```

> [!TIP]
> 无需修改 `NoteDesk.csproj`！`WowUI.Compiler` 的 `buildTransitive/WowUI.Compiler.props` 会自动发现 `Components\QuickNoteCard.wowui`。

---

## 3.2 逐段拆解每个部分的作用

### ① 顶层指令区

```wowui
@namespace NoteDesk.Components;
@using WowUI.AntDesign;
@using WowUI.Reactive;
```

- `@namespace`：指定生成 C# `partial class` 的命名空间（末尾分号可选）。
- `@using`：就像普通 C# 文件一样引入命名空间（也可以写 `@using Btn = WowUI.AntDesign.AntButton;` 这种类型别名）。其中 `ConfigProvider` 和 `AntButton` 都位于 `WowUI.AntDesign`；而 `AliasToken`、`ThemeConfig`、`ColorRgba` 等位于 `WowUI.Style`（编译器已为 `.wowui` 默认导入常用核心命名空间，但在纯 C# 文件如 `Program.cs` 中仍需显式 `using`）。

### ② `@component` 声明与强类型参数（C+D 推荐语法）

```wowui
@component QuickNoteCard(
  string Title = "今日待办",
  ConfigProvider? ThemeConfig = null
) { ... }
```

- 导出的类型名是显式声明的 **`QuickNoteCard`**（继承 `WowComponent`），而不是强行绑死文件名——这意味着哪怕文件名叫 `pages/owner/index.wowui`，也可以导出 `OwnerPage`。
- 括号中的参数（`Title`、`ThemeConfig`）会自动生成强类型响应式属性（底层由惰性作用域 `Signal<T>` 支撑）。父组件更新参数时，绑定了 `{Title}` 的文本节点会细粒度更新，并触发 `OnParametersUpdated()` 回调。
- 每个 `@component` 文件要求：一个 `@component`、一个末尾 `return (...);` 视图返回、以及**单一根元素**（这里是 `<div class="note-card">`）。

### ③ 类成员区（响应式状态与事件方法）

```csharp
public Signal<int> CompletedCount { get; } = new(0);
public Signal<bool> IsPinned { get; } = new(false);

public void CompleteOne()
{
  CompletedCount.Value++;
}

public void TogglePin()
{
  IsPinned.Value = !IsPinned.Value;
}
```

- `Signal<T>` 是 WowUI 最基本的细粒度响应式状态容器。
- 你可以把字段、属性、事件方法、生命周期钩子（`OnMounted` / `OnUnmounting` / `OnParametersUpdated`）都写在 `return (...);` 之前；不能在成员区写任意顶层执行语句（否则报 `WOW028`）。
- 也可以把这段逻辑拆到同目录的 `QuickNoteCard.wowui.cs`（`public partial class QuickNoteCard`）中，第 05 章会演示这种代码后置写法。

### ④ 视图返回区 `return (...)`

```xml
<div class="note-card" class:pinned={IsPinned.Value}>
  <div class="note-header">
    <text class="note-title">{Title}</text>
    <button class="pin-btn" onClick={TogglePin}>
      {IsPinned.Value ? "已置顶" : "置顶"}
    </button>
  </div>

  <text class="note-count">已完成：{CompletedCount.Value} 项</text>

  <div class="note-actions">
    <AntButton Config={ThemeConfig}
               Type={AntButtonType.Primary}
               Text="完成 +1"
               OnClick={CompleteOne} />
  </div>
</div>
```

重点观察 5 个常见写法：

1. **内置元素小写标签**：`<div>`、`<text>`、`<button>`（映射为 `ElementTag.Div` / `Text` / `Button`）。注意在 WowUI 中文字必须放在 `<text>` 中（或作为 `<button>`/`<span>` 的直接文本），不能随手裸写在 `<div>` 里当 HTML 段落流。
2. **混合文本插值**：`已完成：{CompletedCount.Value} 项` 会自动在编译期建立细粒度 `ReactiveEffect`；`CompletedCount.Value++` 时**只更新这一个 `<text>` 节点**。
3. **动态类名**：`class:pinned={IsPinned.Value}` 会随布尔信号自动切换 `.pinned` 原子类，触发边框颜色变为 `{token.ColorPrimary}`，无需重建节点。
4. **原生事件 vs 组件属性**：
   - 原生 `<button>` 使用小写 `onClick={TogglePin}`。
   - 自定义 PascalCase 组件 `<AntButton>` 使用其公开属性名 **`OnClick={CompleteOne}`**、**`Text`**、**`Type`**、**`Config`**。
5. **自定义组件需要 `@using` 引入命名空间**：这里我们已经在顶部写了 `@using WowUI.AntDesign;`。如果忘了写，LSP 与分析器会提示未导入组件诊断 **`WOW032`**，并支持 `Ctrl+.` 快速自动补上 `@using`。

### ⑤ 样式区 `<style scoped lang="less" token="AliasToken">`

- **`scoped`**：启用组件作用域隔离（`StyleKey.ScopeId`），即使别的组件也定义了 `.note-card`，彼此也**绝不会**串扰；但 `color`、`font-size`、`font-weight`、`line-height`、`font-family` 等排版属性仍会沿树自然继承。
- **`lang="less"`**：启用零反射编译期 LESS 预处理器——这里使用了 `@card-pad: 16px;` 变量、算术表达式 `@card-pad / 2` 以及 `&.pinned`、`&:hover` 嵌套。
- **`token="AliasToken"`**：让 `{token.*}` 绑定到强类型 `AliasToken` 结构体；拼错 Token 成员名会在**编译期**报错 **`WOW010`**，切换亮/暗/紧凑主题时颜色和圆角会自动跟着变！
- **留意 `flex-direction`**：`note-card` 显式写了 `flex-direction: column;`，`note-header` 与 `note-actions` 显式写了 `flex-direction: row;`。在 WowUI 布局引擎中**默认主轴方向是 `column`（纵向）**，这与 Web CSS 默认 `row` 不同，第 09 章会重点讲解。

> [!NOTE]
> **与早期「经典三段式」写法的对照**：仓库也 100% 向后兼容旧式 `<script>` / `<template>` / `<style>` 三段式 `.wowui`（类名取自文件名，参数用 `@param` 声明）：
> ```wowui
> @namespace NoteDesk.Components;
> @param string Title = "今日待办"
> <script>
> public Signal<int> CompletedCount { get; } = new(0);
> </script>
> <template>
>   <div class="card"><text>{Title}: {CompletedCount.Value}</text></div>
> </template>
> <style scoped token="AliasToken">
> .card { padding: {token.PaddingMD}; }
> </style>
> ```
> 新写组件与业务页面统一推荐使用 **C+D `@component`** 形式，仓库的 Ant Design 102 个组件与 276 个 ArcDesign 组件也均已采用 C+D 形式。

---

## 3.3 编译期发生了什么？

当你执行 `dotnet build` 时，`WowUI.Compiler` 会把 `QuickNoteCard.wowui` 悄悄编译成类似下面的零反射 `partial class`（写入内存编译树，不污染你的源码目录）：

- 静态样式工厂 `GenerateStyles(in AliasToken token)`：把 `.note-card`、`&.pinned`、`&:hover` 直接编译为强类型 `StyleSheetBuilder` 与位掩码选择器，**零字符串解析**。
- `Build(...)` 方法：在 `NodeArena` 里依次创建 `Div` / `Text` / `Button` 节点、挂载子组件 `AntButton`，并为 `{CompletedCount.Value}`、`{IsPinned.Value}`、`class:pinned` 注册细粒度 `ReactiveEffect`。
- `ApplyTheme(...)` 方法：向 `StyleResolver` 注册本组件作用域样式表并解析主题颜色。
- `#line` 映射：编译错误与断点会自动映射回 `QuickNoteCard.wowui` 的对应行号。

---

## 3.4 用无头模式验证 `QuickNoteCard`

先不急着开 GPU 窗口，我们把 **`G:\work\NoteDesk\Program.cs`** 改成测试 `QuickNoteCard` 挂载、点击、置顶、切暗色主题、布局计算与卸载清理的脚本：

```csharp
using NoteDesk.Components;
using WowUI.AntDesign;
using WowUI.Core;
using WowUI.Layout;
using WowUI.Reactive;
using WowUI.Style;

var arena = new NodeArena();
var scheduler = new ReactiveScheduler();
var layout = new FlexLayoutEngine();
using var scope = scheduler.EnterScope();

var config = new ConfigProvider(new ThemeConfig
{
    Algorithms = [ThemeAlgorithm.Default],
    Token = new SeedTokenPatch { ColorPrimary = ColorRgba.FromHex("#1677FF") }
});

var root = arena.CreateNode(ElementTag.Root, "TestRoot");
using var card = new QuickNoteCard
{
    Title = "我的第一张卡片",
    ThemeConfig = config
};

card.Mount(arena, root);
card.ApplyTheme(arena, config.Theme.Value, config.StyleCache);
scheduler.FlushFrame();

// 记录亮色背景与初始布局尺寸
var lightBg = ColorRgba.FromPacked(StyleResolver.GetComputedStyle(arena, card.RootNode).BackgroundRgba);
layout.ComputeLayout(arena, root, 960f, 640f);
var box = arena.GetBoxModel(card.RootNode).BorderBox;

// 模拟操作：完成 2 项 + 置顶
card.CompleteOne();
card.CompleteOne();
card.TogglePin();
scheduler.FlushFrame();

// 切换到暗色主题并重新应用
config.UpdateTheme(new ThemeConfig
{
    Algorithms = [ThemeAlgorithm.Dark],
    Token = new SeedTokenPatch { ColorPrimary = ColorRgba.FromHex("#722ED1") }
});
card.ApplyTheme(arena, config.Theme.Value, config.StyleCache);
scheduler.FlushFrame();
var darkBg = ColorRgba.FromPacked(StyleResolver.GetComputedStyle(arena, card.RootNode).BackgroundRgba);

Console.WriteLine(
    $"[QuickNoteCard] Box={box.Width:F0}x{box.Height:F0} | Completed={card.CompletedCount.Peek()} | " +
    $"Pinned={card.IsPinned.Peek()} | LightBg={lightBg.ToHex()} | DarkBg={darkBg.ToHex()}");

card.Unmount(arena);
Console.WriteLine($"[AfterUnmount] ActiveNodes={arena.ActiveCount}");
```

运行：

```powershell
Set-Location G:\work\NoteDesk
dotnet run
```

**预期成功结果**：

- `0 个警告、0 个错误`。
- 终端输出类似于（高度会因字体度量略有微差，宽度固定 `360`）：

```text
[QuickNoteCard] Box=360x129 | Completed=2 | Pinned=True | LightBg=#FFFFFF | DarkBg=#141414
[AfterUnmount] ActiveNodes=1
```

注意几个验收信号：
- `Box` 宽度为 `360`，高度大于 `0`（说明 Flexbox 纵向布局与 `border-box` 生效）。
- `LightBg=#FFFFFF` → `DarkBg=#141414`（说明 `{token.ColorBgContainer}` 自动响应了暗色主题算法）。
- `AfterUnmount` 的 `ActiveNodes=1`（只剩 `root` 节点，说明组件卸载没有泄漏任何子节点或订阅）。

---

## 下一章

现在 `QuickNoteCard` 已经在内存中跑得非常稳了！接下来进入 [第 04 章：创建并运行第一个桌面 APP](04-first-desktop-app.md)，把它真正渲染到原生 GPU 窗口里，并响应你的鼠标悬停、点击与主题切换！
