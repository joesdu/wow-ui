# 第 04 章：创建并运行第一个桌面 APP

上一章我们用无头模式验证了 `QuickNoteCard.wowui`。本章保持在同一个 **`G:\work\NoteDesk`** 项目中，把这张卡片挂载到一个**真正的原生 GPU 桌面窗口**（Windows 下为 Win32 + `Avalonia.NImpeller` Vulkan，macOS 下为 Cocoa + Metal，Linux 下为 Wayland/X11 + Vulkan），接上鼠标悬停/点击、按键切换亮/暗主题、按需渲染与空闲休眠，并同时保留 `--headless` 路径便于在无 GPU 环境验证。

---

## 4.1 确认项目引用

沿用第 02 章的 `G:\work\NoteDesk\NoteDesk.csproj`，无需新增任何包（已经包含 `WowUI.AntDesign` 与 `WowUI.Platform.Desktop`，源生成器 `WowUI.Compiler` 已自动传递）。

目录结构如下：

```text
G:\work\NoteDesk\
├── nuget.config
├── NoteDesk.csproj
├── Program.cs                        ← 本章修改此文件
└── Components\
    └── QuickNoteCard.wowui           ← 复用第 03 章的组件
```

---

## 4.2 编写桌面宿主入口：`Program.cs`

将 **`G:\work\NoteDesk\Program.cs`** 替换为以下完整代码：

```csharp
using NoteDesk.Components;
using WowUI.AntDesign;
using WowUI.Core;
using WowUI.Layout;
using WowUI.Platform.Abstractions;
using WowUI.Platform.Desktop;
using WowUI.Reactive;
using WowUI.Rendering.Abstractions;
using WowUI.Rendering.Impeller;
using WowUI.Style;

var headless = args.Contains("--headless", StringComparer.OrdinalIgnoreCase);

if (headless || !(OperatingSystem.IsWindows() || OperatingSystem.IsMacOS() || OperatingSystem.IsLinux()))
{
    return RunHeadless();
}

return RunDesktopWindow();

static int RunHeadless()
{
    var arena = new NodeArena();
    var scheduler = new ReactiveScheduler();
    var layout = new FlexLayoutEngine();
    using var scope = scheduler.EnterScope();

    var config = new ConfigProvider(new ThemeConfig
    {
        Algorithms = [ThemeAlgorithm.Default],
        Token = new SeedTokenPatch { ColorPrimary = ColorRgba.FromHex("#1677FF") }
    });

    var root = arena.CreateNode(ElementTag.Root, "AppRoot");
    using var card = new QuickNoteCard { Title = "NoteDesk（无头模式）", ThemeConfig = config };
    card.Mount(arena, root);
    AntdFullThemeRegistry.ApplyFullTheme(arena, root, config.Theme.Value, config.StyleCache, config);
    card.ApplyTheme(arena, config.Theme.Value, config.StyleCache);
    scheduler.FlushFrame();

    layout.ComputeLayout(arena, root, 960f, 540f);
    var box = arena.GetBoxModel(card.RootNode).BorderBox;
    card.CompleteOne();
    scheduler.FlushFrame();

    Console.WriteLine($"[NoteDesk Headless] PASS | Box={box.Width:F0}x{box.Height:F0} | Completed={card.CompletedCount.Peek()}");
    card.Unmount(arena);
    return arena.ActiveCount == 1 ? 0 : 1;
}

static int RunDesktopWindow()
{
    // 1. 创建纯原生 OS 窗口（默认启用 DirectComposition；支持窗口居中与最小尺寸）
    var windowOptions = new WindowCreateOptions
    {
        CenterOnScreen = true,
        MinLogicalWidth = 480f,
        MinLogicalHeight = 320f
    };

    using var platform = DesktopPlatformHost.CreateNativeWindow(
        title: "NoteDesk — 我的第一个 WowUI 桌面应用",
        logicalWidth: 960,
        logicalHeight: 540,
        enableDirectComposition: true,
        options: windowOptions);

    var window = platform.Window!;
    using var backend = (ImpellerRenderBackend)platform.CreateRenderBackend();

    // 2. 初始化核心运行时：Arena + 独立调度器 + 布局引擎 + 6 阶段帧管线
    var arena = new NodeArena();
    var scheduler = new ReactiveScheduler();
    using var schedulerScope = scheduler.EnterScope();
    scheduler.FrameWorkEnqueued += window.PostWakeUp;

    var uiDispatcher = scheduler.CreateDispatcher(window.PostWakeUp);
    using var syncCtxScope = UiAsyncRuntime.InstallSynchronizationContext(uiDispatcher);

    var layout = new FlexLayoutEngine();
    var pipeline = new RenderFramePipeline(arena, scheduler, layout, backend);
    var animations = new AnimationController();
    animations.AttachToArena(arena);
    pipeline.Animations = animations;

    // 3. 创建主题配置（支持在亮色 / 暗色 / 暗色+紧凑之间切换）
    var themePresets = new ThemeConfig[]
    {
        new() { Algorithms = [ThemeAlgorithm.Default], Token = new SeedTokenPatch { ColorPrimary = ColorRgba.FromHex("#1677FF") } },
        new() { Algorithms = [ThemeAlgorithm.Dark], Token = new SeedTokenPatch { ColorPrimary = ColorRgba.FromHex("#1677FF") } },
        new() { Algorithms = [ThemeAlgorithm.Dark, ThemeAlgorithm.Compact], Token = new SeedTokenPatch { ColorPrimary = ColorRgba.FromHex("#722ED1") } }
    };
    var themeIndex = 0;
    var config = new ConfigProvider(themePresets[themeIndex]);

    // 4. 创建根节点，让 QuickNoteCard 居中显示在窗口中
    var root = arena.CreateNode(ElementTag.Root, "AppRoot");
    pipeline.StyleRecalcHook = () => StyleResolver.ResolveDirtyTree(arena, root);

    using var card = new QuickNoteCard
    {
        Title = "NoteDesk — 今日待办",
        ThemeConfig = config
    };
    card.Mount(arena, root);

    void ApplyCurrentTheme()
    {
        var theme = config.Theme.Value;
        pipeline.ClearColorRgba = theme.Alias.ColorBgLayout.Packed;
        animations.ApplyThemeMotion(in theme);

        // 给根节点设置内联样式：居中摆放 QuickNoteCard，并随窗口缩放填满视口
        StyleResolver.SetInlineStyle(arena, root, new StyleDeclaration
        {
            IsFlexRow = false,
            JustifyContent = (byte)JustifyContent.Center,
            AlignItems = (byte)AlignItems.Center,
            Width = window.LogicalWidth,
            Height = window.LogicalHeight,
            Background = theme.Alias.ColorBgLayout
        });

        AntdFullThemeRegistry.ApplyFullTheme(arena, root, in theme, config.StyleCache, config);
        card.ApplyTheme(arena, in theme, config.StyleCache);
        StyleResolver.ResolveTree(arena, root);
        arena.MarkDirty(root, DirtyFlags.Layout | DirtyFlags.Paint);
        pipeline.RequestFrame();
    }

    void CycleTheme()
    {
        themeIndex = (themeIndex + 1) % themePresets.Length;
        config.UpdateTheme(themePresets[themeIndex]);
        ApplyCurrentTheme();
    }

    ApplyCurrentTheme();

    // 5. 接入窗口输入事件：缩放 / 重绘 / 悬停 / 按下 / 点击 / 快捷键 T 切换主题
    var hoveredNode = NodeId.None;
    var pressedNode = NodeId.None;

    window.Resized += (_, _, _) =>
    {
        ApplyCurrentTheme();
        arena.MarkDirty(root, DirtyFlags.Layout | DirtyFlags.Paint);
    };
    window.PaintRequested += pipeline.RequestFrame;

    window.PointerMoved += (lx, ly) =>
    {
        var hit = LayoutStacking.HitTest(arena, root, lx, ly);
        if (hit == hoveredNode) return;

        if (!hoveredNode.IsNone && arena.IsAlive(hoveredNode))
        {
            arena.SetStateFlag(hoveredNode, ElementStateFlags.Hover, false);
            StyleResolver.ResolveNode(arena, hoveredNode);
        }

        hoveredNode = hit;
        if (!hoveredNode.IsNone && arena.IsAlive(hoveredNode))
        {
            arena.SetStateFlag(hoveredNode, ElementStateFlags.Hover, true);
            StyleResolver.ResolveNode(arena, hoveredNode);
            var tag = arena.GetTag(hoveredNode);
            window.SetCursor(tag == ElementTag.Button ? CursorKind.Hand : CursorKind.Default);
        }
        else
        {
            window.SetCursor(CursorKind.Default);
        }
    };

    window.PointerDown += (lx, ly) =>
    {
        var hit = LayoutStacking.HitTest(arena, root, lx, ly);
        pressedNode = hit;
        if (!hit.IsNone && arena.IsAlive(hit))
        {
            arena.SetStateFlag(hit, ElementStateFlags.Active, true);
            StyleResolver.ResolveNode(arena, hit);
        }
    };

    window.PointerUp += (lx, ly) =>
    {
        var hit = LayoutStacking.HitTest(arena, root, lx, ly);
        if (!pressedNode.IsNone && arena.IsAlive(pressedNode))
        {
            arena.SetStateFlag(pressedNode, ElementStateFlags.Active, false);
            StyleResolver.ResolveNode(arena, pressedNode);
            if (pressedNode == hit)
            {
                arena.DispatchEvent(hit, EventKind.Click);
                StyleResolver.ResolveDirtyTree(arena, root);
            }
        }
        pressedNode = NodeId.None;
    };

    window.KeyDown += key =>
    {
        if (key == DesktopKey.KeyT)
        {
            CycleTheme();
        }
        else if (key == DesktopKey.Escape)
        {
            window.RequestClose();
        }
    };

    // 6. 主事件与按需渲染循环（无脏标记时阻塞等待系统事件，空闲 CPU ≈ 0%）
    while (window.PollEvents())
    {
        if (window.IsMinimized || window.LogicalWidth <= 0f || window.LogicalHeight <= 0f)
        {
            window.WaitForEvents(50);
            continue;
        }

        pipeline.TickFrame(root, window.LogicalWidth, window.LogicalHeight, window.ScaleFactor);
        if (pipeline.NeedsFrame(root, window.LogicalWidth, window.LogicalHeight, window.ScaleFactor))
        {
            if (OperatingSystem.IsWindows())
            {
                Win32NativeWindow.WaitForVsync();
            }
            else
            {
                window.WaitForEvents(8);
            }
        }
        else
        {
            window.WaitForEvents();
        }
    }

    // 7. 先卸载组件再释放 GPU backend（顺序与 using 声明 LIFO 自动保持一致）
    card.Unmount(arena);
    return 0;
}
```

> [!WARNING]
> **必须核对的两个关键细节（避免新手常见踩坑）**：
> 1. **在 `Program.cs` 中不要忘了 `pipeline.StyleRecalcHook = () => StyleResolver.ResolveDirtyTree(arena, root);`**！否则当 `@if` / `@for` 动态创建新节点或 Signal 切换 `class:*` 时，新节点或变化节点可能不会在帧内即时重算样式。
> 2. **点击命中推荐使用 `LayoutStacking.HitTest(arena, root, x, y)`**（而不是只遍历普通流的简单 HitTest），这样第 09 章加入 `position: fixed`、`position: absolute`、`z-index` 层叠与弹层时，命中顺序依然和屏幕绘制顺序完全一致！
> 3. **严禁手动调用 `vkDestroySurfaceKHR` 或 `ImpellerTypographyContext.Dispose()`**。这两项均由 `ImpellerRenderBackend` 内部严格托管（见 `AGENTS.md §4.5`）。

---

## 4.3 代码关键环节逐段理解

| 代码段 | 为什么这样写 |
| :--- | :--- |
| `DesktopPlatformHost.CreateNativeWindow(...)` | 自动按运行操作系统选择纯原生后端：Windows（Win32 + Vulkan）、macOS（Cocoa + Metal）、Linux（Wayland/X11 + Vulkan），零第三方 SDL 依赖 |
| `using var schedulerScope = scheduler.EnterScope();` | 把独立 `ReactiveScheduler` 绑定到当前窗口线程作用域，让组件内 `new Signal<T>()` 与 `new ReactiveEffect()` 自动归属当前窗口；多窗口时互不串扰 |
| `scheduler.FrameWorkEnqueued += window.PostWakeUp;` | 当后台线程通过 `PostToFrame` 提交更新时，立即唤醒处于 `WaitForEvents()` 休眠状态的窗口循环 |
| `UiAsyncRuntime.InstallSynchronizationContext(uiDispatcher)` | 让 `.wowui` 中的 `async Task` 事件回调在 `await` 返回后回到 UI 线程作用域执行 |
| `AntdFullThemeRegistry.ApplyFullTheme(...)` | 一次性为 `AntButton` 等 Ant Design 组件注册完整作用域样式表；第 08 章接入更多 AntD 组件时无需逐个注册 |
| `pipeline.NeedsFrame(...)` + `window.WaitForEvents()` | 实现按需渲染：画面静止时线程挂起等待 OS 事件，只有悬停、点击、动画、缩放或信号变更才唤醒渲染下一帧 |

---

## 4.4 运行与验收

### ① 运行无头模式（无 GPU 环境也能验收）

```powershell
Set-Location G:\work\NoteDesk
dotnet run -- --headless
```

**预期输出**：

```text
[NoteDesk Headless] PASS | Box=360x129 | Completed=1
```

### ② 启动原生 GPU 桌面窗口（需要 Vulkan，Windows 已验证）

```powershell
dotnet run
```

**如何确认桌面 APP 运行成功？**

1. 屏幕中央弹出一个 `960×540` 的原生窗口，标题为 **`NoteDesk — 我的第一个 WowUI 桌面应用`**。
2. 窗口正中居中显示一张白底圆角卡片 `QuickNoteCard`，顶部有 **`NoteDesk — 今日待办`** 与 **`置顶`** 按钮，中间有 **`已完成：0 项`**，底部有蓝色 **`完成 +1`** 主按钮（`AntButton`）。
3. **验证交互与细粒度更新**：
   - 把鼠标移到 **`置顶`** 按钮上，鼠标指针变为手型，按钮背景按 `:hover` 伪类变深。
   - 点击 **`置顶`**，按钮文案原地变成 **`已置顶`**，卡片边框变为蓝色（`#1677FF`）。
   - 点击 **`完成 +1`**，文案原地变成 **`已完成：1 项`**、`2 项`……
4. **验证主题算法切换**：
   - 按键盘 **`T`** 键：第 1 次切到 **Dark（暗色）**，窗口底色与卡片背景同步变深；第 2 次切到 **Dark + Compact（紫色 `#722ED1` 主色 + 紧凑密度）**，按钮与字号更紧凑、高亮边框与主按钮变为紫色；第 3 次回到 **Light**。
5. 按 **`Esc`** 或点右上角关闭按钮，进程以退出码 `0` 干净退出。

> [!TIP]
> **对照仓库内置桌面示例**：如果你想立刻体验带 F12 DevTools、实时性能曲线、动画测试与远程检查器的完整桌面宿主，可在仓库根目录运行：
> ```powershell
> dotnet run --project samples/WowUI.Demo.Desktop
> # 或无 GPU 环境：
> dotnet run --project samples/WowUI.Demo.Desktop -- --headless
> # 或自动截屏冒烟（Vulkan）：
> dotnet run --project samples/WowUI.Demo.Desktop -- --smoke-test 45 --screenshot artifacts\verify\gpu.bmp
> ```

---

## 下一章

你已经拥有一个真正跑在原生 GPU 上的 `.wowui` 桌面 APP 了！在 [第 05 章：`.wowui` 组件语法进阶与双向互操作](05-wowui-syntax-and-interop.md) 中，我们会把界面拆成可复用的多文件组件、引入外部 `.css`/`.less`/`.svg`，学习 `<slot>`、`@if`/`@for`/`@switch`、`bind:value`、`style:*` 快车道、全部 14 类事件，以及与纯 C# 组件的双向互操作。
