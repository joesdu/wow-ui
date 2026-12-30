# 第 06 章：响应式内核、MVVM 与流式编程

WowUI 的响应式体系采用「**单核多前端**」设计：底层是零分配、无毛刺（Glitch-Free）的 Push-Pull Signal DAG，上层同时支持三种编程范式：

1. **局部细粒度状态**：`Signal<T>`、`Computed<T>`、`ReactiveEffect`、`Batch()`（零额外依赖）。
2. **异步与流式编程（`D-02`）**：首选 **`WowUI.Reactive.R3`**（零分配、Native AOT 与单线程 WebAssembly 优先）；兼容 **`WowUI.Reactive.Rx`**（面向已有 `System.Reactive` / ReactiveUI 项目）。
3. **MVVM（`D-06`）**：直接集成 **`CommunityToolkit.Mvvm 8.4.2`**（由 `WowUI.Mvvm` 透传），在 `.wowui` 中自动零反射观察 `[ObservableProperty]`、`[RelayCommand]` 与 `ObservableCollection<T>`。

本章先掌握核心规则，再为 **`NoteDesk`** 创建 `ViewModels\NoteDeskViewModel.cs`。

---

## 6.1 底层内核：`Signal`、`Computed`、`Effect`、`Batch` 与调度器

```csharp
using WowUI.Reactive;

var scheduler = new ReactiveScheduler();
using var scope = scheduler.EnterScope();

var done = new Signal<int>(2, scheduler);
var total = new Signal<int>(5, scheduler);

// Computed 采用 Push-Pull + 版本号惰性求值，菱形依赖绝不重复计算（Glitch-Free）
using var progressText = new Computed<string>(() =>
{
    var pct = total.Value == 0 ? 0 : (int)MathF.Round(done.Value * 100f / total.Value);
    return $"进度：{done.Value}/{total.Value}（{pct}%）";
}, scheduler);

using var effect = new ReactiveEffect(() =>
{
    Console.WriteLine(progressText.Value);
});

// Batch() 把多次写入合并为一波，避免中间态闪烁（例如只输出最终 3/6，不输出 3/5）
scheduler.Batch(() =>
{
    done.Value = 3;
    total.Value = 6;
});
scheduler.FlushFrame();
```

### 三个必须记住的安全规则

1. **每个窗口持有自己的 `ReactiveScheduler`**：通过 `using var scope = scheduler.EnterScope();` 绑定作用域。跨调度器读取 Signal 会明确抛 `InvalidOperationException`；如果你只需要读取当前快照而**不想**建立响应式依赖，使用 **`signal.Peek()`**。
2. **UI 线程亲和性**：非 UI 线程禁止直接写 `Signal.Value` 或调用 `FlushFrame()`，必须经 `scheduler.PostToFrame(() => sig.Value = next)` 封送回 UI 线程（我们在第 04 章已订阅 `scheduler.FrameWorkEnqueued += window.PostWakeUp;`）。
3. **释放与防循环**：`Computed<T>` 与 `ReactiveEffect` 都实现了 `IDisposable`；循环依赖会抛明确异常，单帧 Effect 重入超过 `MaxFlushIterations`（默认 `100`）会被拦截以防死循环。

---

## 6.2 流式编程首选：`WowUI.Reactive.R3`（`D-02`）

处理搜索框防抖、节流点击、实时遥测采样、双向 `ReactiveProperty` 表单与并发可控异步命令时，给项目追加 `WowUI.Reactive.R3` 并在宿主入口调用 **`builder.UseR3()`**（支持 Desktop / Mobile / Browser 三端及多窗口隔离，零 `ThreadPool` 依赖、有帧任务时自动按 VSync/rAF 推进、空闲时自动 0% CPU 休眠）：

```csharp
var builder = WowUIDesktopApplication.CreateBuilder(args);
builder.UseR3();          // 自动按窗口挂接 WowUiR3FrameProvider、TimeProvider 与异常桥接
builder.UseArcDesign();   // 或 builder.UseAntDesign()
```

在 `.wowui` 组件（支持直接写 `@using R3;`，无需担心 `DisposableBag` 冲突）或代码后置中使用组件级辅助方法，组件卸载时所有 R3 订阅与帧任务自动 LIFO 释放：

```csharp
using R3;
using WowUI.Reactive;
using WowUI.Reactive.R3;

// 1. Signal -> R3 -> Signal 双向搜索防抖 + AwaitOperation.Switch 自动取消过期请求
var searchQuery = new Signal<string>("");
IReadOnlySignal<SearchResult> results = searchQuery
    .ToObservable(emitInitialValue: false)
    .Debounce(TimeSpan.FromMilliseconds(220), timeProvider) // 或 .DebounceFrame(10, this.UseFrameProvider())
    .DistinctUntilChanged()
    .SelectAwait((q, ct) => searchService.SearchAsync(q, ct), AwaitOperation.Switch)
    .ToSignal(SearchResult.Empty, this);

// 2. 纯 R3 ViewModel 的 ReactiveProperty<T> 与 WowUI Signal<T> 双向同步（跨线程安全、无回环）
Signal<double> seats = this.UseTwoWayReactiveProperty(vm.SeatCount);
IReadOnlySignal<bool> canDeploy = this.UseReactiveProperty(vm.CanDeploy);

// 3. 并发策略可控的 R3 异步命令（支持 Drop / Switch / Sequential / Parallel，直接绑定 ArcButton Command/Loading）
var deployCmd = new WowR3AsyncCommand(
    DeployAsync,
    canExecute: canDeploy,
    awaitOperation: AwaitOperation.Switch).AddTo(this);

// 4. 后台线程事件流通过 ObserveOnFrame + ChunkFrame 安全合帧上屏
bgSubject
    .ObserveOnFrame()
    .ChunkFrame(4, this.UseFrameProvider())
    .SubscribeWith(batch => ProcessBatch(batch), this);
```

> **完整实战示例**：查看仓库内基于 `WowUI.ArcDesign` 的四页签演示工程 [`samples/WowUI.Demo.R3Arc`](../../samples/WowUI.Demo.R3Arc)（涵盖实时 GPU 图表遥测、搜索防抖与 `Switch` 取消、`ReactiveProperty` + `CombineLatest` + `WowR3AsyncCommand` 表单、动态子组件卸载零泄漏验证）。
>
> **Rx.NET 兼容提示**：如果你已有基于 `System.Reactive`（Rx.NET / ReactiveUI）的代码库，可安装 **`WowUI.Reactive.Rx`** 兼容包，通过 `new WowUiRxFrameScheduler(scheduler, timeProvider)` 与 `observable.ToSignal(...)` 无缝接入同一帧循环。

---

## 6.3 实战：为 `NoteDesk` 创建 `NoteDeskViewModel`（`CommunityToolkit.Mvvm`）

`WowUI.AntDesign` 已经传递引用了 `WowUI.Mvvm`，而 `WowUI.Mvvm` 透传了 `CommunityToolkit.Mvvm 8.4.2` 的源生成器，**不需要**你再额外装 `CommunityToolkit.Mvvm` 包。

在 `G:\work\NoteDesk` 下新建 `ViewModels\` 目录并创建 **`ViewModels\NoteDeskViewModel.cs`**：

```powershell
New-Item -ItemType Directory -Force -Path G:\work\NoteDesk\ViewModels | Out-Null
```

写入以下完整代码：

```csharp
using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace NoteDesk.ViewModels;

public sealed record NoteItem(int Id, string Title, string Category);

public sealed partial class NoteDeskViewModel : ObservableObject
{
    [ObservableProperty]
    private string _draftTitle = "";

    [ObservableProperty]
    private string _statusMessage = "就绪";

    public ObservableCollection<NoteItem> Notes { get; } =
    [
        new(1, "整理架构笔记", "工作"),
        new(2, "验证 Native AOT 发布", "工程"),
        new(3, "设计工作台布局", "设计")
    ];

    private int _nextId = 4;

    private bool CanAddNote() => !string.IsNullOrWhiteSpace(DraftTitle);

    partial void OnDraftTitleChanged(string value)
    {
        AddNoteCommand.NotifyCanExecuteChanged();
    }

    [RelayCommand(CanExecute = nameof(CanAddNote))]
    private void AddNote()
    {
        var title = DraftTitle.Trim();
        Notes.Add(new NoteItem(_nextId++, title, "待办"));
        DraftTitle = "";
        StatusMessage = $"已添加：{title}";
    }

    [RelayCommand]
    private async Task SyncNotesAsync(CancellationToken ct)
    {
        StatusMessage = "正在同步...";
        await Task.Yield();
        ct.ThrowIfCancellationRequested();
        StatusMessage = $"已同步 {Notes.Count} 条笔记";
    }
}
```

### 在 `.wowui` 模板中绑定 ViewModel 时会发生什么？

```wowui
<input class="note-input" bind:value={ViewModel.DraftTitle} />
<button class="add-btn" command={ViewModel.AddNoteCommand}>添加</button>
<button class="sync-btn" command={ViewModel.SyncNotesCommand}>同步</button>
<text class="status-line">状态：{ViewModel.StatusMessage}</text>

@for (var item in ViewModel.Notes; key: item.Id) {
  <div class="note-row">
    <text>{item.Title}</text>
  </div>
}
```

- **`WowUI.Compiler`** 自动发射零反射 `__InpcObserver`，监听 `DraftTitle` 和 `StatusMessage` 的 `PropertyChanged`。
- **`command={ViewModel.AddNoteCommand}`**：当 `DraftTitle` 为空、`CanExecute == false` 时，按钮自动加上 **`ElementStateFlags.Disabled`**（匹配 CSS `:disabled` 伪类）！
- **`command={ViewModel.SyncNotesCommand}`**：异步执行期间 `IAsyncRelayCommand.IsRunning == true`，按钮自动加上 **`ElementStateFlags.Loading`**（匹配 CSS `:loading` 伪类）！
- **`ObservableCollection<NoteItem>`**：调用 `Notes.Add(...)` 时只增量插入 1 个新节点，已有的 3 条笔记节点原地不动。

---

## 6.4 验证 ViewModel 与 R3

在 `NoteDesk` 中运行 `dotnet build -warnaserror`，或临时在 `Program.cs` 中验证：

```csharp
var vm = new NoteDesk.ViewModels.NoteDeskViewModel();
Console.WriteLine($"Initial CanAdd={vm.AddNoteCommand.CanExecute(null)}, Notes={vm.Notes.Count}");
vm.DraftTitle = "写好教程文档";
Console.WriteLine($"After Draft CanAdd={vm.AddNoteCommand.CanExecute(null)}");
vm.AddNoteCommand.Execute(null);
Console.WriteLine($"After Add Notes={vm.Notes.Count}, Status={vm.StatusMessage}");
```

**预期输出**：

```text
Initial CanAdd=False, Notes=3
After Draft CanAdd=True
After Add Notes=4, Status=已添加：写好教程文档
```

> **选型建议**：纯组件内部 UI 状态（置顶、折叠、悬停弹窗）优先用 `Signal<T>`；跨页面共享业务表单/命令/校验可优先用 `CommunityToolkit.Mvvm`；搜索防抖、SSE、定时器采样等流式事件优先用 `WowUI.Reactive.R3`。三者可在同一个组件里自然混用。

---

## 下一章

状态与数据流已经通畅。接下来进入 [第 07 章：Design Token、Token-CSS 与动效换肤](07-design-tokens-styling-and-motion.md)，深入学习三层派生 Token、自定义 `[DesignToken]` 零反射补丁、LESS 预处理器与主题切换动画。
