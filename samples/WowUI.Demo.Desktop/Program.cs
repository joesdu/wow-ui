using System.Diagnostics;
using WowUI.AntDesign;
using WowUI.Core;
using WowUI.Demo.Shared;
using WowUI.DevTools;
using WowUI.Layout;
using WowUI.Platform.Desktop;
using WowUI.Reactive;
using WowUI.Rendering.Abstractions;
using WowUI.Rendering.Impeller;
using WowUI.Style;

var headless = args.Contains("--headless", StringComparer.OrdinalIgnoreCase);
var smokeTestIdx = Array.FindIndex(args, a => string.Equals(a, "--smoke-test", StringComparison.OrdinalIgnoreCase));
var smokeTestFrames = 0;
if (smokeTestIdx >= 0)
{
    smokeTestFrames = smokeTestIdx + 1 < args.Length && int.TryParse(args[smokeTestIdx + 1], out var parsed)
        ? Math.Max(3, parsed)
        : 30;
}

var screenshotIdx = Array.FindIndex(args, a => string.Equals(a, "--screenshot", StringComparison.OrdinalIgnoreCase));
var screenshotPath = screenshotIdx >= 0 && screenshotIdx + 1 < args.Length ? args[screenshotIdx + 1] : null;

var idleTestIdx = Array.FindIndex(args, a => string.Equals(a, "--idle-test", StringComparison.OrdinalIgnoreCase));
var idleTestMs = 0;
if (idleTestIdx >= 0)
{
    idleTestMs = idleTestIdx + 1 < args.Length && int.TryParse(args[idleTestIdx + 1], out var parsedIdle)
        ? Math.Max(250, parsedIdle)
        : 2000;
}

if (headless || !OperatingSystem.IsWindows())
{
    RunHeadlessDemo();
    return 0;
}

return RunNativeWin32ImpellerDemo(smokeTestFrames, idleTestMs, screenshotPath);

static int RunNativeWin32ImpellerDemo(int smokeTestFrames, int idleTestMs, string? screenshotPath)
{
    Console.WriteLine("=== WowUI Native GPU Window (Win32 + Avalonia.NImpeller Vulkan + .NET 11) ===");

    using var platform = DesktopPlatformHost.CreateNativeWindow(
        "WowUI — .NET 11 + Avalonia.NImpeller (Vulkan) + AntD Token",
        logicalWidth: 960,
        logicalHeight: 540);

    var window = platform.Window!;
    using var backend = (ImpellerRenderBackend)platform.CreateRenderBackend();
    var arena = new NodeArena();
    var reactive = ReactiveScheduler.Current;
    var layout = new FlexLayoutEngine();
    var pipeline = new RenderFramePipeline(arena, reactive, layout, backend);

    var themePresets = new (string Label, ThemeConfig Config)[]
    {
        ("Theme: AntD Light (#1677FF)", new ThemeConfig
        {
            Algorithms = [ThemeAlgorithm.Default],
            Token = new SeedTokenPatch { ColorPrimary = ColorRgba.FromHex("#1677FF") }
        }),
        ("Theme: AntD Dark (#1677FF)", new ThemeConfig
        {
            Algorithms = [ThemeAlgorithm.Dark],
            Token = new SeedTokenPatch { ColorPrimary = ColorRgba.FromHex("#1677FF") }
        }),
        ("Theme: AntD Dark + Compact (#722ED1)", new ThemeConfig
        {
            Algorithms = [ThemeAlgorithm.Dark, ThemeAlgorithm.Compact],
            Token = new SeedTokenPatch { ColorPrimary = ColorRgba.FromHex("#722ED1") }
        })
    };

    var themeIndex = 0;
    var configProvider = new ConfigProvider(themePresets[0].Config);

    var root = arena.CreateNode(ElementTag.Root, "AppRoot");
    using var app = new ShowcaseApp();
    app.Mount(arena, root);

    void ApplyCurrentTheme()
    {
        var theme = configProvider.Theme.Value;
        pipeline.ClearColorRgba = theme.Alias.ColorBgLayout.Packed;
        app.LiveThemeText.Value = themePresets[themeIndex].Label;
        app.ApplyTheme(arena, theme, configProvider.StyleCache);
        arena.MarkDirty(root, DirtyFlags.Layout | DirtyFlags.Paint);
    }

    void CycleTheme()
    {
        themeIndex = (themeIndex + 1) % themePresets.Length;
        configProvider.UpdateTheme(themePresets[themeIndex].Config);
        ApplyCurrentTheme();
    }

    var devTools = new DevToolsAgent(arena, pipeline, backend, reactive, configProvider.StyleCache, () => configProvider.Theme.Value);
    devTools.AttachOverlay(root);

    var f12Enabled = false;
    void ToggleF12()
    {
        f12Enabled = !f12Enabled;
        app.IsInspectorOn.Value = f12Enabled;
        devTools.Overlay.ShowLayoutBounds = f12Enabled;
        if (!f12Enabled)
        {
            devTools.Overlay.HoveredNode = NodeId.None;
            devTools.Overlay.SelectedNode = NodeId.None;
        }
        app.ApplyTheme(arena, configProvider.Theme.Value, configProvider.StyleCache);
    }

    app.OnToggleTheme = CycleTheme;
    app.OnToggleInspector = () =>
    {
        f12Enabled = app.IsInspectorOn.Value;
        devTools.Overlay.ShowLayoutBounds = f12Enabled;
        if (!f12Enabled)
        {
            devTools.Overlay.HoveredNode = NodeId.None;
            devTools.Overlay.SelectedNode = NodeId.None;
        }
        app.ApplyTheme(arena, configProvider.Theme.Value, configProvider.StyleCache);
    };

    // Start optional remote F12 DevTools HTTP server at http://127.0.0.1:9229/
    DevToolsRemoteServer? remoteServer = null;
    try
    {
        remoteServer = new DevToolsRemoteServer(devTools, () => root, port: 9229);
        remoteServer.Start();
        Console.WriteLine($"[F12 Remote DevTools] Listening on {remoteServer.EndpointUrl}");
    }
    catch
    {
        remoteServer?.Dispose();
        remoteServer = null;
    }

    ApplyCurrentTheme();

    // Wire real Win32 pointer & keyboard events into NodeArena + StyleResolver
    NodeId hoveredNode = NodeId.None;
    NodeId pressedNode = NodeId.None;

    void RefreshNodeStyle(NodeId node)
    {
        if (!node.IsNone && arena.IsAlive(node) && app.ActiveStyleSheet is not null)
        {
            StyleResolver.ApplyStyleSheet(arena, node, app.ActiveStyleSheet);
        }
    }

    window.Resized += (_, _, _) => arena.MarkDirty(root, DirtyFlags.Layout | DirtyFlags.Paint);
    window.PaintRequested += pipeline.RequestFrame;

    window.PointerMoved += (lx, ly) =>
    {
        var hit = arena.HitTest(root, lx, ly);
        if (hit != hoveredNode)
        {
            if (!hoveredNode.IsNone && arena.IsAlive(hoveredNode))
            {
                arena.SetStateFlag(hoveredNode, ElementStateFlags.Hover, false);
                RefreshNodeStyle(hoveredNode);
            }
            hoveredNode = hit;
            if (!hoveredNode.IsNone && arena.IsAlive(hoveredNode))
            {
                arena.SetStateFlag(hoveredNode, ElementStateFlags.Hover, true);
                RefreshNodeStyle(hoveredNode);
            }
        }
        if (f12Enabled)
        {
            devTools.Overlay.HoveredNode = hit;
        }
    };

    window.PointerDown += (lx, ly) =>
    {
        var hit = arena.HitTest(root, lx, ly);
        pressedNode = hit;
        if (!hit.IsNone && arena.IsAlive(hit))
        {
            arena.SetStateFlag(hit, ElementStateFlags.Active, true);
            RefreshNodeStyle(hit);
            if (f12Enabled) devTools.Overlay.SelectedNode = hit;
        }
    };

    window.PointerUp += (lx, ly) =>
    {
        var hit = arena.HitTest(root, lx, ly);
        if (!pressedNode.IsNone && arena.IsAlive(pressedNode))
        {
            arena.SetStateFlag(pressedNode, ElementStateFlags.Active, false);
            RefreshNodeStyle(pressedNode);
            if (pressedNode == hit)
            {
                arena.DispatchEvent(hit, EventKind.Click);
                RefreshNodeStyle(hit);
            }
        }
        pressedNode = NodeId.None;
    };

    window.KeyDown += key =>
    {
        switch (key)
        {
            case DesktopKey.Escape:
                window.RequestClose();
                break;
            case DesktopKey.KeyT:
                CycleTheme();
                break;
            case DesktopKey.F12:
                ToggleF12();
                break;
            case DesktopKey.KeyL:
                devTools.Overlay.ShowLayoutBounds = !devTools.Overlay.ShowLayoutBounds;
                break;
            case DesktopKey.Space:
            case DesktopKey.Enter:
                app.HandleIncrement();
                break;
        }
    };

    Console.WriteLine($"[GPU Ready] Backend={backend.BackendName} | FontsLoaded={backend.RegisteredFontCount} | Window={window.PhysicalWidth}x{window.PhysicalHeight} (Scale={window.ScaleFactor:F2}x)");
    if (smokeTestFrames > 0)
    {
        Console.WriteLine($"[SmokeTest] Rendering {smokeTestFrames} live GPU frames (cycling Light -> Dark+Compact + F12 Overlay)...");
    }
    else if (idleTestMs > 0)
    {
        Console.WriteLine($"[IdleTest] Settling initial frames then measuring on-demand idle CPU for {idleTestMs}ms...");
    }
    else
    {
        Console.WriteLine("[Interactive] Window is live (on-demand rendering)! Click buttons or press T (Theme), F12 (Inspector), L (Bounds), Space (+1), Esc (Exit).");
    }

    var renderedFrames = 0;
    FrameMetrics lastMetrics = default;

    var idleStarted = false;
    var idleFailed = false;
    var settleCleanTicks = 0;
    var idleSw = new Stopwatch();
    using var currentProcess = Process.GetCurrentProcess();
    TimeSpan idleStartCpu = default;
    var idleStartPresented = 0;
    var idleStartRendered = 0;
    var idleInputEvents = 0;

    window.Resized += (_, _, _) => { if (idleStarted) idleInputEvents++; };
    window.PointerMoved += (_, _) => { if (idleStarted) idleInputEvents++; };
    window.PointerDown += (_, _) => { if (idleStarted) idleInputEvents++; };
    window.PointerUp += (_, _) => { if (idleStarted) idleInputEvents++; };
    window.KeyDown += _ => { if (idleStarted) idleInputEvents++; };

    try
    {
        while (window.PollEvents())
        {
            // Automated smoke-test choreography across themes & F12 overlay
            if (smokeTestFrames > 0)
            {
                if (renderedFrames == smokeTestFrames / 3)
                {
                    app.HandleIncrement();
                    CycleTheme(); // Dark
                }
                else if (renderedFrames == (smokeTestFrames * 2) / 3)
                {
                    app.HandleIncrement();
                    CycleTheme(); // Dark + Compact
                    ToggleF12();
                    // Pick the "+1 Reactive Click" primary button inside toolbar (around x=60, y=132)
                    devTools.PickElementAt(root, 60f, 132f);
                }

                // Smoke test explicitly verifies continuous GPU presentation of N frames.
                pipeline.RequestFrame();
            }

            var metrics = pipeline.TickFrame(root, window.LogicalWidth, window.LogicalHeight, window.ScaleFactor);
            if (!metrics.Skipped)
            {
                lastMetrics = metrics;
                renderedFrames++;

                if (renderedFrames == 1)
                {
                    // Cold-start metric: OS process creation -> first GPU frame presented
                    var startupMs = (DateTime.Now - currentProcess.StartTime).TotalMilliseconds;
                    Console.WriteLine($"[Startup] TimeToFirstFrame={startupMs:F0}ms | Presented={backend.GpuPresentedFrames}");
                }

                if (renderedFrames == 1 || renderedFrames % 15 == 0)
                {
                    var snap = devTools.CaptureFullSnapshot(root);
                    app.TelemetryLine.Value =
                        $"FPS: {snap.AverageFps:F1} | Frame: {lastMetrics.TotalFrameMs:F2}ms | {backend.BackendName} | Presented: {backend.GpuPresentedFrames} | Heap: {snap.Memory.ManagedHeapBytes / 1024.0:F0}KB | GC: {snap.Memory.Gen0Collections}/{snap.Memory.Gen1Collections}/{snap.Memory.Gen2Collections}";
                }
            }

            if (smokeTestFrames > 0 && renderedFrames >= smokeTestFrames)
            {
                if (!string.IsNullOrWhiteSpace(screenshotPath))
                {
                    Win32NativeWindow.WaitForVsync();
                    if (window.CaptureClientAreaBmp(screenshotPath))
                    {
                        Console.WriteLine($"[Screenshot] Saved live Vulkan GPU frame to {screenshotPath}");
                    }
                }
                window.RequestClose();
                break;
            }

            var needsMoreFrames = smokeTestFrames > 0
                || pipeline.NeedsFrame(root, window.LogicalWidth, window.LogicalHeight, window.ScaleFactor);

            if (idleTestMs > 0)
            {
                if (!idleStarted)
                {
                    if (renderedFrames >= 1 && metrics.Skipped && !needsMoreFrames)
                    {
                        settleCleanTicks++;
                        if (settleCleanTicks >= 3)
                        {
                            currentProcess.Refresh();
                            idleStartCpu = currentProcess.TotalProcessorTime;
                            idleStartPresented = backend.GpuPresentedFrames;
                            idleStartRendered = renderedFrames;
                            idleSw.Restart();
                            idleStarted = true;
                        }
                    }
                    else
                    {
                        settleCleanTicks = 0;
                    }

                    if (!idleStarted)
                    {
                        Win32NativeWindow.WaitForVsync();
                        continue;
                    }
                }

                var elapsedMs = idleSw.ElapsedMilliseconds;
                if (elapsedMs >= idleTestMs)
                {
                    currentProcess.Refresh();
                    var cpuDeltaMs = Math.Max(0.0, (currentProcess.TotalProcessorTime - idleStartCpu).TotalMilliseconds);
                    var idleRendered = renderedFrames - idleStartRendered;
                    var idlePresented = backend.GpuPresentedFrames - idleStartPresented;
                    var cpuPercent = elapsedMs > 0 ? (cpuDeltaMs / (elapsedMs * Environment.ProcessorCount)) * 100.0 : 0.0;
                    var singleCorePercent = elapsedMs > 0 ? (cpuDeltaMs / elapsedMs) * 100.0 : 0.0;
                    Console.WriteLine(
                        $"[IdleTest] DurationMs={elapsedMs} | IdleRenderedFrames={idleRendered} | IdlePresentedFrames={idlePresented} | IdleInputEvents={idleInputEvents} | SkippedTicks={pipeline.SkippedFrames} | CpuTimeMs={cpuDeltaMs:F2} | CpuPercent={cpuPercent:F3}% | SingleCoreCpuPercent={singleCorePercent:F3}%");
                    if (idleInputEvents == 0 && (idleRendered != 0 || idlePresented != 0))
                    {
                        idleFailed = true;
                        Console.Error.WriteLine($"[FAIL] Expected 0 rendered/presented frames during idle window with 0 input events, observed rendered={idleRendered}, presented={idlePresented}.");
                    }
                    window.RequestClose();
                    break;
                }

                if (needsMoreFrames || !metrics.Skipped)
                {
                    Win32NativeWindow.WaitForVsync();
                }
                else
                {
                    var remaining = (int)Math.Clamp(idleTestMs - elapsedMs, 1, int.MaxValue);
                    _ = window.WaitForEvents(remaining);
                }
                continue;
            }

            if (needsMoreFrames || !metrics.Skipped)
            {
                Win32NativeWindow.WaitForVsync();
            }
            else
            {
                _ = window.WaitForEvents();
            }
        }
    }
    finally
    {
        remoteServer?.Dispose();
    }

    var finalSnap = devTools.CaptureFullSnapshot(root);
    Console.WriteLine($"[Verified] NativeGpuActive={backend.IsNativeGpuActive} | GpuPresentedFrames={backend.GpuPresentedFrames}/{renderedFrames} | SkippedTicks={pipeline.SkippedFrames} | AvgFps={finalSnap.AverageFps:F1} | LastFrame={lastMetrics.TotalFrameMs:F2}ms | DrawCmds={lastMetrics.DrawCommands}");
    Console.WriteLine($"[F12 Memory] Heap={finalSnap.Memory.ManagedHeapBytes / 1024.0:F1}KB | Gen0/1/2={finalSnap.Memory.Gen0Collections}/{finalSnap.Memory.Gen1Collections}/{finalSnap.Memory.Gen2Collections} | Arena={finalSnap.Memory.ArenaActiveNodes}/{finalSnap.Memory.ArenaCapacity} | CachedSheets={finalSnap.Memory.CachedStyleSheets} | Paragraphs={finalSnap.Memory.GpuCachedParagraphs}");

    if (smokeTestFrames > 0 && (!backend.IsNativeGpuActive || backend.GpuPresentedFrames == 0))
    {
        Console.Error.WriteLine("[FAIL] Native NImpeller Vulkan GPU did not present any frames!");
        return 1;
    }

    if (idleFailed)
    {
        return 1;
    }

    return 0;
}

static void RunHeadlessDemo()
{
    Console.WriteLine("=== WowUI Headless Bootstrap Demo ===");
    using var platform = new DesktopPlatformHost(1280, 720, scaleFactor: 2f);
    using var backend = platform.CreateRenderBackend();
    var arena = new NodeArena();
    var reactive = ReactiveScheduler.Current;
    var layout = new FlexLayoutEngine();
    var pipeline = new RenderFramePipeline(arena, reactive, layout, backend);

    var configProvider = new ConfigProvider(new ThemeConfig
    {
        Algorithms = [ThemeAlgorithm.Default],
        Token = new SeedTokenPatch { ColorPrimary = ColorRgba.FromHex("#1677FF") }
    });

    var root = arena.CreateNode(ElementTag.Root, "AppRoot");
    using var card = new CounterCard { Heading = "WowUI Compiled .wowui Component" };
    card.Mount(arena, root);
    card.ApplyTheme(arena, configProvider.Theme.Value, configProvider.StyleCache);

    var frame1 = pipeline.TickFrame(root, 1280, 720, 2f);
    Console.WriteLine($"[Headless Frame #1] Backend={backend.BackendName} | DrawCmds={frame1.DrawCommands} | Time={frame1.TotalFrameMs:F3}ms");
}
