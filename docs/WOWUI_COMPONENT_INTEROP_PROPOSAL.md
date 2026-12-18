# WowUI 组件设计提案：C+D 语法、纯 C# 与双向互操作

> 2026-12-18 · 第 3 版对照稿 · **待评审，尚未实施**。本文可独立阅读，不依赖交互对照页。现行语法见 [WOWUI_SYNTAX.md](WOWUI_SYNTAX.md)，现行架构见 [ARCHITECTURE.md](ARCHITECTURE.md)。本文不改变既有决策或任务状态；实施顺序以 [ROADMAP.md](ROADMAP.md) 为准。

**目标：组件用哪种语言编写，不应决定其他组件怎样使用它。** 业务页可以用类似 TSX 的结构，控件可以完全用 C# 编写。两者共用强类型参数、事件、插槽、响应式状态和生命周期。编辑器在开发者手动构建之前就应认识它们。

## 1. 方案与边界

| 设计点 | 当前基础 | 本版提案 |
| --- | --- | --- |
| C：组件表达 | `<script>`、`<template>`、`<style>`，类名来自文件名 | `@component OwnerPage(OwnerText T)` 声明类型与参数，末尾 `return (…);` 表达视图 |
| D：文件拆分 | C# `partial` 后置、内嵌 CSS / LESS | 逻辑可留在组件中或移至 `.wowui.cs`；样式可内嵌、外置或混合 |
| 名称与文件 | `@using`、非路径 `@import` 生成 C# 引用或别名 | 名称用 `@using`，带引号的 `@import` 引入项目文件 |
| 纯 C# | `DeclarativeComponent`、`Ui.*`、`BuildStyles` | 作为独立编写方式，不要求配套模板或运行时解释器 |
| 双向混用 | 两种组件最终都基于 `WowComponent` | 编译器与编辑器对同一类型、参数、事件及插槽给出一致结果 |
| 设计时体验 | 增量源生成器、LSP 索引、虚拟 C# 投影 | 未保存的修改也参与双向补全、类型检查、诊断和 F12 跳转，无需手动 Build |

C 和 D 不是两套语言。C 决定如何表达视图，D 决定成员和样式放在哪里。沿用 Signal 精细更新，不引入 React Hook 调用顺序、整页函数重跑或 Virtual DOM。新语法是 WowUI 的编译器输入，不是可以直接交给普通 C# 编译器的函数。

以下用同一个场景对照：**编辑插件说明，点击页头保存，保存期间防止重复提交，切换语言不丢草稿**。三版 `OwnerPage` 互为替代，不要同时编入相同命名空间。`OwnerText`（含 `ZhCN`、`MyPlugins`、`Description`、`Save`、`Saving`）、`Drafts.SaveAsync(string, CancellationToken)` 与 `WowCard` 是示例应用提供的文案、业务服务和卡片，不是拟新增的框架 API。代码用于设计评审，不是已验证的可运行工程。

## 2. C+D：组件、目录与导入

### 2.1 推荐目录

```text
Market/
├─ App.wowui
├─ Components/WowCard.wowui
├─ Localization/OwnerText.cs
├─ Services/Drafts.cs
├─ styles/fields.css
└─ pages/owner/
   ├─ index.wowui
   ├─ index.wowui.cs           可选，C# 后置
   ├─ index.less               可选，显式导入才生效
   └─ components/PageShell.wowui
```

可复用组件放在项目公共目录，页面专属的抽屉、表格等放在页面内。参考 `owner/index.tsx` 的组织方式：导入 → 状态与事件 → 返回视图。原页的 `PageShell.extra` 对应具名插槽，`children` 对应默认插槽。列表使用 `@for (var item in Items.Value; key: item.Id)` 保留行身份；需要传入行数据的 `columns.render(row)` 不等同于普通插槽，带参插槽另行设计。

### 2.2 页面入口：`pages/owner/index.wowui`

```wowui
@namespace Market.Pages.Owner;
@using Market.Components;
@using Market.Localization;
@import "./components/PageShell.wowui";
@import "../../styles/fields.css";
@import "./index.less";

@component OwnerPage(OwnerText T) {
    return (
        <PageShell Title={T.MyPlugins}>
            <button slot="extra" onClick={SaveTxtAsync}
                    state:disabled={Saving.Value}>
                {Saving.Value ? T.Saving : T.Save}
            </button>
            <WowCard Title={T.Description}>
                <input class="note" bind:value={Txt.Value} />
            </WowCard>
        </PageShell>
    );
}

<style scoped lang="css" token="AliasToken">
.note { border-radius: {token.BorderRadiusLG}; }
</style>
```

- 新形式建议每文件一个显式导出、一个末尾视图返回、一个根节点。`index.wowui` 导出 `OwnerPage`，不是名为 `index` 的类。类型由项目、命名空间与导出名确定。路径哈希只能区分生成文件名，不能解决类型重名。
- 参数生成可由 C# 使用的强类型属性，保留响应式更新语义。在 `return` 前可以写实例字段、属性、方法和生命周期成员；不允许任意顶层执行语句。方法内的 `return` 不结束组件视图。
- 保留 `@if`、带键 `@for`、`@switch`、`ref`、`bind:value`、`state:*`、`style:*` 和默认/具名插槽。多根组件的布局、焦点与卸载语义暂不纳入，不隐式包一层 `div`。

### 2.3 逻辑：后置或同文件

`pages/owner/index.wowui.cs`：

```csharp
using System;
using System.Threading.Tasks;
using Market.Services;
using WowUI.Reactive;

namespace Market.Pages.Owner;

public partial class OwnerPage
{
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
}
```

**同文件版**：将上面类体内的字段与方法原样放到 `@component` 的 `return` 之前，把所需 `using` 改为顶部 `@using`。不要再包一层 `class`，也不要同时在后置文件中声明相同成员。允许按成员拆分。C# 按命名空间和类型名合并 `partial`，无需 `@import` 后置文件；现有 `@codebehind` 用于构建钩子，不是文件导入指令。

`UnmountToken` 在等待前获取。只有与该令牌相关的卸载取消可被忽略，其他失败应交给应用错误处理和重试界面。保存操作本身仍须防重入，不能只依赖按钮外观。

### 2.4 页面容器：`components/PageShell.wowui`

```wowui
@namespace Market.Pages.Owner.Components;

@component PageShell(string Title) {
    return (
        <div class="page">
            <div class="toolbar">
                <text>{Title}</text>
                <slot name="extra" />
            </div>
            <slot />
        </div>
    );
}
```

父组件决定内容，子组件决定插入位置。多个页头操作可以使用 `<template slot="extra">…</template>`，不增加布局节点。插槽表达式和样式保留声明方作用域；卸载、重排和焦点行为遵循实际挂载关系。

### 2.5 导入规则

以下各行是独立示例：

```wowui
@using Market.Components;
@using UiCard = Market.Components.WowCard;
@import "./components/PageShell.wowui";
@import AdminCard = "./admin/WowCard.wowui";
@import "./index.less";
@import "./index.css";
```

1. `@using` 遵循 C# 语义。若 `WowCard` 是类，使用 `@using Market.Components;` 后写 `<WowCard />`，或按类型起别名后写 `<UiCard />`。不要把 `@using Market.Components.WowCard;` 当作命名空间导入。
2. 带引号的 `@import` 按引用文件所在目录解析。组件文件暴露导出名或显式别名，样式文件不产生标签。项目引用、NuGet 控件与纯 C# 组件通过类型系统引用，不导入 `.cs` 或 `.g.cs`。
3. 规范化路径后仅接受项目声明的输入，校验大小写、缺失文件、越界和重名。显式路径解析失败不得退回全局同名组件；歧义提示使用别名。文件之间可互相引用类型，但不能形成无终止条件的实例递归。
4. 旧的 `@import Namespace`、`@import Alias = Namespace.Type` 和旧三段式继续按现有语义处理，不要求批量重写。

## 3. 样式：两种逻辑位置 × 四种来源

| 样式来源 | C# 同文件 | C# 后置 | 样式入口 |
| --- | --- | --- | --- |
| 仅内嵌 | `inline-here` | `inline-back` | 仅 `<style>`，CSS 或 `lang="less"` |
| 外置 LESS | `less-here` | `less-back` | `@import "./index.less";` |
| 外置 CSS | `css-here` | `css-back` | `@import "./index.css";` |
| 混合 | `mix-here` | `mix-back` | 先共享 CSS，再页面 LESS，最后内嵌覆盖 |

表中的标识仅用于对照和测试，不是配置项。第 2 节展示 `mix-back`。以下是它引用的两份文件：

```css
/* styles/fields.css */
.note {
    height: 40px;
    border-radius: 6px;
}
```

```less
/* pages/owner/index.less */
@pad: {token.PaddingSM};
.note {
    padding: @pad;
    color: {token.ColorText};
    background: {token.ColorBgContainer};
}
```

`.note` 的高度来自共享 CSS，间距和颜色来自 LESS，内嵌规则把同等优先级的 `6px` 圆角改为 `token.BorderRadiusLG`。切到单一来源时，把以下规则放入 `index.css`、`index.less` 或本地 `<style>`，移除其他样式入口即可：

```css
.note {
    height: 40px;
    padding: {token.PaddingSM};
    color: {token.ColorText};
    background: {token.ColorBgContainer};
    border-radius: {token.BorderRadiusLG};
}
```

- **顺序与隔离**：外部来源按 `@import` 顺序排列，本地块最后。仍按正常选择器优先级层叠，同等优先级才由后者胜出。`<style>` 不是元素上的 `style:*`。新形式默认组件隔离，重复路径给出诊断；旧文件不改变原有 `scoped` 行为。
- **编译与 Token**：按后缀独立编译，LESS 变量不跨文件泄漏。每个组件一个 Token 上下文，默认 `AliasToken`。本地块指定的 `token` 对全部来源生效；仅外置时可用空的 `<style scoped token="CardToken"></style>` 指定其他类型。`{token.X}` 是 WowUI 扩展，并非浏览器 CSS。编译期展开 LESS，保留样式工厂中的强类型 Token 访问。
- **只设一个外置入口**：本版推荐顶层 `@import`，不同时引入上一版候选 `<style src="…" />`，避免两套顺序和语言推断规则。首版不承诺远程 URL、样式递归导入或完整 Less.js 兼容。
- **主题与语言分开**：沿用 Seed → Map → Alias 和组件 Token。`AntConfigProvider` 提供主题、语言及方向，应用按语言选择业务文案。切语言应更新文本、测量、方向和无障碍名称，不重建输入状态。嵌套 Provider、弹层及多个窗口不能互相污染。

```wowui
<AntConfigProvider Theme={Theme.Value} Locale={Locale.Value} Direction={Direction.Value}>
    <OwnerPage T={Copy.Value} />
</AntConfigProvider>
```

## 4. 纯 C#：不创建任何 `.wowui` 文件

这不是后置代码。`OwnerPage.cs` 直接继承 `DeclarativeComponent`，通过现有 `Ui` API 构建整页。页头和卡片用 `Ui.Div` 实现，不依赖模板组件。对照的是编辑与保存行为，不假定布局像素完全相同。

```csharp
using System;
using System.Threading.Tasks;
using Market.Localization;
using Market.Services;
using WowUI.Controls;
using WowUI.Core;
using WowUI.Reactive;
using WowUI.Style;

namespace Market.Pages.Owner;

public sealed class OwnerPage : DeclarativeComponent
{
    private readonly Signal<OwnerText> _copy = new(OwnerText.ZhCN);
    private readonly Signal<string> Txt = new("");
    private readonly Signal<bool> Saving = new(false);

    public OwnerText T
    {
        get => _copy.Value;
        set => _copy.Value = value;
    }

    private static readonly ComponentStyleKey Key =
        ComponentStyleKey.Register("Market.Pages.Owner.OwnerPage");

    public override ComponentStyleKey StyleKey => Key;

    protected override UiNode Render() =>
        Ui.Div("page",
            Ui.Div("toolbar",
                Ui.Text(() => T.MyPlugins),
                Ui.Button(() => Saving.Value ? T.Saving : T.Save)
                    .StateWhen(ElementStateFlags.Disabled, () => Saving.Value)
                    .OnClick(() => UiAsyncRuntime.RunFireAndForget(SaveTxtAsync))),
            Ui.Div("card",
                Ui.Text(() => T.Description),
                Ui.Input(Txt).Class("note")));

    private async Task SaveTxtAsync()
    {
        if (Saving.Value) return;
        var ct = UnmountToken;
        Saving.Value = true;
        try { await Drafts.SaveAsync(Txt.Value, ct); }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { }
        finally { if (!ct.IsCancellationRequested) Saving.Value = false; }
    }

    protected override void BuildStyles(StyleSheetBuilder css, in AliasToken token)
    {
        css.Rule(".page").FlexColumn().Gap(token.MarginSM);
        css.Rule(".toolbar").FlexRow().AlignCenter().Gap(token.MarginSM);
        css.Rule(".card").FlexColumn().Padding(token.PaddingMD)
            .Background(token.ColorBgContainer).BorderRadius(token.BorderRadiusLG);
        css.Rule(".note").Height(40f).Padding(token.PaddingSM)
            .Color(token.ColorText).Background(token.ColorBgContainer)
            .BorderRadius(token.BorderRadiusLG);
    }
}
```

`Ui.Input(Txt)` 对应 `bind:value`，`StateWhen` 对应 `state:disabled`。文案 getter 读取 Signal，语言切换不需要重建页面。`BuildStyles` 与模板样式工厂共享主题模型，由宿主传入当前主题。纯 C# 不解释 `@import`；若需要关联外部样式，应另行定义编译期入口。

## 5. 双向混用：C# → `.wowui` → C#

```text
OwnerPage.cs            持有草稿、文案与保存任务
└─ EditorCard.wowui     布局、默认内容与 title 插槽
   └─ SaveButton.cs     按钮状态、默认插槽与点击处理
```

### 5.1 C# 调用由模板生成的类

在第 4 节的 `OwnerPage.cs` 中替换 `Render()`，`BuildStyles` 仅保留 `.note` 规则。其他成员不变。`EditorCard` 与页面在同一命名空间，直接构造即可。

```csharp
protected override UiNode Render() =>
    Ui.Component(() => new EditorCard
    {
        Copy = _copy,
        Saving = Saving,
        OnSave = SaveTxtAsync
    })
    .Slot("title", Ui.Text(() => T.MyPlugins))
    .Children(Ui.Text(() => T.Description), Ui.Input(Txt).Class("note"));
```

这里传递只读 Signal，而不是在工厂中复制 `Saving.Value`。现有 `Configure` 是挂载前配置，并不自动重新执行。标题和输入框由页面声明，`.note` 保留页面作用域。

### 5.2 模板调用手写 C# 组件：`EditorCard.wowui`

```wowui
@namespace Market.Pages.Owner;
@using System.Threading.Tasks;
@using Market.Controls;
@using Market.Localization;
@using WowUI.Reactive;

@component EditorCard(
    IReadOnlySignal<OwnerText> Copy,
    IReadOnlySignal<bool> Saving,
    Func<Task> OnSave
) {
    return (
        <div class="page">
            <div class="toolbar">
                <slot name="title" />
                <SaveButton Busy={Saving.Value} OnSave={OnSave}>
                    <text>{Saving.Value ? Copy.Value.Saving : Copy.Value.Save}</text>
                </SaveButton>
            </div>
            <div class="card"><slot /></div>
        </div>
    );
}

<style scoped token="AliasToken">
.page { flex-direction: column; gap: {token.MarginSM}; }
.toolbar { flex-direction: row; align-items: center; gap: {token.MarginSM}; }
.card {
    flex-direction: column;
    padding: {token.PaddingMD};
    background: {token.ColorBgContainer};
    border-radius: {token.BorderRadiusLG};
}
</style>
```

### 5.3 C# 子组件：`SaveButton.cs`

```csharp
using System;
using System.Threading.Tasks;
using WowUI.Controls;
using WowUI.Core;
using WowUI.Reactive;

namespace Market.Controls;

public sealed class SaveButton : DeclarativeComponent
{
    private readonly Signal<bool> _busy = new(false);

    public bool Busy
    {
        get => _busy.Value;
        set => _busy.Value = value;
    }

    public Func<Task>? OnSave { get; set; }

    protected override UiNode Render() =>
        Ui.Button(Ui.Slot())
            .StateWhen(ElementStateFlags.Disabled, () => Busy)
            .OnClick(Click);

    private void Click()
    {
        if (!Busy && OnSave is { } save)
            UiAsyncRuntime.RunFireAndForget(save);
    }
}
```

`OnSave={OnSave}` 左侧是按钮属性，右侧是模板参数。点击后经 `Func<Task>` 回到 `OwnerPage.SaveTxtAsync`。按钮的 `Ui.Slot()` 接收模板传入的文字。组件卸载时应统一清理子组件、事件、订阅与引用。

### 5.4 共同契约与事件边界

- 以可访问的 `WowComponent` 派生类为基础。当前模板发射器使用无参构造和属性赋值，工具应检查可构造性、参数可写性、可空性、泛型约束和委托签名。合并同一类型的 `partial` 成员，不把框架内部属性或只读属性当作可写参数。
- 默认插槽映射 `DefaultSlot`，具名插槽映射 `SetSlot`。由 C# 动态创建的槽位不能全靠扫描标签推断；静态元数据可用时检查名称，否则避免误报。
- 原生 `<button onClick={SaveTxtAsync}>` 已有同步、`Task`、`ValueTask` 及带 `RoutedEvent` 参数的发射分支。当前 `Ui.Button().OnClick` 接受同步委托，故示例用 `UiAsyncRuntime` 观察任务。
- 自定义组件按属性原名赋值。现有 `AntButton.OnClick` 是 `Action?`，不是 `Func<Task>`。保留同步 API；需要兼容小写 `onClick` 时只对明确声明的事件映射。签名不符、同时指定两个入口时给出诊断，禁止静默丢弃任务或退化为 `async void`。

## 6. 设计时解析：不以手动 Build 为前提

**验收条件是正常的 `.cs` 编辑器也能识别未保存的 `.wowui` 声明，而不只是能够查看 `.g.cs`。** 这不等于取消后台增量分析，也不意味着运行中的应用无需热重载或正式编译。

```text
当前项目 / 目标框架 / 带版本的编辑缓冲区
  ├─ .wowui → 声明索引 → C# 生成文档 → C# 项目语义、补全和导航
  ├─ .cs 与项目引用 → C# 符号 → 组件契约 → .wowui 参数、事件和槽位校验
  └─ .css / .less → 样式依赖与来源映射 → Token 补全、诊断及热更新
```

以第 5 节为例，生成类的公共形状如下。这里只摘录签名，不是可直接编译的完整类，也不应手写第二份类型。

```csharp
namespace Market.Pages.Owner;

public partial class EditorCard : WowComponent
{
    public IReadOnlySignal<OwnerText> Copy { get; set; }
    public IReadOnlySignal<bool> Saving { get; set; }
    public Func<Task> OnSave { get; set; }
    // 正式输出还包含响应式访问器、Build、插槽、释放逻辑和样式工厂。
}
```

1. **同一项目快照**：登记 `.wowui` 和受管样式文件。打开的缓冲区优先于磁盘，按项目、目标框架、文档和版本处理变更。支持新增、重命名、删除和关闭；取消过期计算，旧诊断不得覆盖新文档。
2. **先识别声明，再绑定正文**：从模板头收集命名空间、导出名、参数及插槽。由生成器静态发射 C#，同次编译解析手写与生成类型的引用，不要求生成器先读到自己的输出，也不加载上次构建的 DLL。
3. **回到实际的 C# 工作区**：优先把最新附加文档同步到提供 C# IntelliSense 的项目，复用 Roslyn 增量生成器。生成符号的定义映射回 `.wowui`，不能反复插入同一份 `partial`，不能依赖 `obj` 下的旧文件。创建独立的 `Solution` 快照不代表 IDE 已经采用它。
4. **反向解析**：利用当前 C# 项目的真实类型、继承关系、后置成员和引用程序集元数据，向模板提供可见组件及参数。文件路径、类型别名与短名解析必须与正式编译一致。保留原文件 URI 和 UTF-16 范围，覆盖多行表达式、中文及 emoji。
5. **容错**：正文未写完但声明可恢复时，设计时保留同签名的临时实现并显示当前错误。头部损坏时标注结果不完整，不以旧结果冒充成功。临时实现不得进入发布输出。
6. **宿主差异**：分别验证 Visual Studio 与 VS Code 的 C# 服务是否支持未保存附加文档。若需要专用桥接，Roslyn 工作区能力只留在开发工具侧，保持 `wowui-lsp` 与运行库的 AOT 边界。独立 LSP 能给模板补全，不代表原生 C# 红线会消失；仅保存后才同步属于降级，不算完全验收。

### 6.1 不构建的双向验收用例

| 编辑动作 | 另一端应发生什么 |
| --- | --- |
| 项目加载后新增 `EditorCard.wowui`，不先构建 | 普通 `.cs` 能补全 `new EditorCard` 及其参数，F12 进入模板声明 |
| 未保存时把模板 `OnSave` 改成 `OnCommit` | `.cs` 初始化器旧名称报错，补全提示 `OnCommit`；模板中按钮属性仍叫 `OnSave`，仅右侧表达式改名 |
| 未保存时把 C# `Busy` 改为 `IsBusy` | 模板在旧属性处报错，提示 `IsBusy: bool`，F12 进入 `SaveButton.cs` |
| 临时留下 `OnSave={` | 模板报告缺失表达式；可恢复的 `EditorCard` 与参数不会在 C# 侧全部消失 |
| 修复引用、保存，再执行正式编译 | 过期错误消失；设计时和正式生成的公开签名一致，无重复成员或假成功 |

## 7. 工具链影响与兼容性

以下是源码落点与相对改动范围，不是工时估算或性能实测。

| 范围 | 主要落点 | 需要解决的问题 |
| --- | --- | --- |
| 语法与 AST（大） | `WowUiLexer`、`WowUiParser`、`WowUiAst` | 新旧入口共用模板树；识别泛型、嵌套 lambda、字符串与注释中的 `return`；将单个 `StyleSpan` 扩展为有序来源 |
| 发射与增量生成（大） | `WowUiCodeEmitter`、`WowUiSourceGenerator`、`WowUI.Compiler.props` | 从单文件扩展到项目导出索引；样式纳入 `AdditionalFiles` 和 `Watch`，按依赖失效，避免改颜色就重发全部页面；后置字段须回归 `bind:value` |
| LanguageServer（大） | `WorkspaceSymbolIndex`、`WowUiLanguageService`、`CSharpCompletionEngine` | 合并 C# 与模板契约；路径不能按短名兜底；同步悬停、补全、定义、大纲、反向引用和诊断 |
| 投影与项目桥接（大） | `WowUiCSharpProjection`、`WowUiSemanticTokensProvider`、`Program.cs`、IDE 项目系统 | 正常投影及兜底骨架一致；更新 `#line` 双向映射，保证虚拟文档与真实 C# 项目可见声明一致 |
| 编辑器（中至大） | `tooling/grammars`、`tooling/vscode-wowui`、`tooling/vs-wowui` | 同步语法、折叠、片段、文件嵌套和高亮。按客户端能力处理移动文件后的引用更新，不接管项目全部 CSS |
| 样式与调试（中至大） | `LessCompiler`、`CssPropertyCatalog`、`StyleSheetCache`、DevTools | 保留外部文件行列、选择器来源和覆盖原因；共享文件按引用组件的 Token 类型分别诊断 |
| 热重载（中至大） | `WowUiStyleWatcher`、`HotReloadStyleEvaluator`、`HotReloadTemplatePatcher` | 从单路径监视扩展到依赖方，处理原子保存和改名。纯样式保留节点、输入及焦点，错误时保留最后有效样式。逻辑或导入目标变化走结构更新 |

**兼容底线**：沿用 D-03、D-08、D-09 的旧组件、Debug 热重载和公共 API 约束。旧文件不强迁移；`@inherits`、`@typeparam`、`@stylekey`、构建钩子和同名后置文件均需回归。`WowUI.Compiler` 保持 `netstandard2.0`，`WowUI.Compiler.Core` 保持 `netstandard2.0;net11.0`。不引入运行时反射、动态编译或新的模板解释器。

## 8. 重构前的评审与验收清单

**最先需要验证的是 IDE 宿主能否把未保存的模板变更送入真实 C# 项目。** 建议先用 `EditorCard` 和 `SaveButton` 验证第 6.1 节，再决定桥接方式。这一风险不能由静态截图或生成代码预览消除。

- [ ] 评审确认新语法入口、路径导入、样式顺序、非默认 Token 声明和异步事件兼容规则；正式任务另入 ROADMAP。
- [ ] 纯 C#、双向混用及 C+D 八种组合均能编辑和保存。重复单击仅提交一次；保存时卸载不回写；主题、语言和纯样式切换不丢文本与焦点。
- [ ] 同名组件、路径越界、大小写错误、重复来源、缺失文件、错误事件类型均能定位原文件。列表重排和插槽卸载不残留事件、引用或订阅。
- [ ] 两套 IDE 分别覆盖无历史输出、未保存修改、模板残缺、多目标工程、改名和删除；记录完整支持、降级与未验证项。
- [ ] 外部样式更新只影响依赖方；失败保留可用视图，修复后恢复。验证生成器缓存、样式作用域及两端语法包一致性。
- [ ] 实施后按仓库要求回归旧样例、标准验证、相关 GPU、Native AOT 与性能门禁。本文中的示例与检查项不代表这些验收已经通过。

**可复查依据**：`samples/WowUI.Demo.Shared/ReactCompositionDemo.wowui`、`src/WowUI.Controls/DeclarativeUi.cs`、`tests/WowUI.Tests/DeclarativeApiTests.cs`、`src/WowUI.Compiler/WowUiSourceGenerator.cs`、`src/WowUI.LanguageServer/WowUiCSharpProjection.cs`、`tooling/vscode-wowui/extension.js`。设计时接口参考：[Roslyn 增量生成器](https://github.com/dotnet/roslyn/blob/main/docs/features/incremental-generators.md)、[WithAdditionalDocumentText](https://learn.microsoft.com/dotnet/api/microsoft.codeanalysis.solution.withadditionaldocumenttext)、[GetSourceGeneratedDocumentsAsync](https://learn.microsoft.com/dotnet/api/microsoft.codeanalysis.project.getsourcegenerateddocumentsasync)。
