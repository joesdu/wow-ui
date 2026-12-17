using System.Diagnostics;
using System.Globalization;
using System.Runtime.CompilerServices;
using WowUI.AntDesign;
using WowUI.Core;
using WowUI.Demo.HotReload;
using WowUI.Demo.Shared;
using WowUI.DevTools;
using WowUI.HotReload;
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

var waitDirIdx = Array.FindIndex(args, a => string.Equals(a, "--wait-for-reload", StringComparison.OrdinalIgnoreCase));
var captureDir = waitDirIdx >= 0 && waitDirIdx + 1 < args.Length
    ? args[waitDirIdx + 1]
    : Environment.GetEnvironmentVariable("WOWUI_HOTRELOAD_CAPTURE_DIR");

var waitStyleIdx = Array.FindIndex(args, a => string.Equals(a, "--wait-for-style-swap", StringComparison.OrdinalIgnoreCase));
var styleCaptureDir = waitStyleIdx >= 0 && waitStyleIdx + 1 < args.Length
    ? args[waitStyleIdx + 1]
    : Environment.GetEnvironmentVariable("WOWUI_HOTRELOAD_STYLE_CAPTURE_DIR");

var timeoutIdx = Array.FindIndex(args, a => string.Equals(a, "--timeout", StringComparison.OrdinalIgnoreCase));
var waitTimeoutSeconds = timeoutIdx >= 0 && timeoutIdx + 1 < args.Length && int.TryParse(args[timeoutIdx + 1], out var parsedTimeout)
    ? Math.Max(5, parsedTimeout)
    : 45;

if (headless || !OperatingSystem.IsWindows())
{
    RunHeadlessDemo();
    return 0;
}

return RunNativeHotReloadDemo(smokeTestFrames, screenshotPath, captureDir, styleCaptureDir, waitTimeoutSeconds);

static int RunNativeHotReloadDemo(
    int smokeTestFrames,
    string? screenshotPath,
    string? captureDir,
    string? styleCaptureDir,
    int waitTimeoutSeconds)
{
    Console.WriteLine($"=== WowUI Hot Reload Demo (HotReloadEnabled={HotReloadFeature.IsSupported} | .NET 11 + NImpeller Vulkan) ===");

    using var platform = DesktopPlatformHost.CreateNativeWindow(
        "WowUI — Live Hot Reload Host (.NET 11 + Avalonia.NImpeller Vulkan)",
        logicalWidth: 960,
        logicalHeight: 620);

    var window = platform.Window!;
    var initialHwnd = window.Hwnd;
    using var backend = (ImpellerRenderBackend)platform.CreateRenderBackend();
    var arena = new NodeArena();
    var reactive = new ReactiveScheduler();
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
    ConfigProvider configProvider;
    using (reactive.EnterScope())
    {
        configProvider = new ConfigProvider(themePresets[0].Config);
    }
    var root = arena.CreateNode(ElementTag.Root, "AppRoot");

    var devTools = new DevToolsAgent(arena, pipeline, backend, reactive, configProvider.StyleCache, () => configProvider.Theme.Value);
    devTools.AttachOverlay(root);

    var f12Enabled = false;
    NodeId hoveredNode = NodeId.None;
    NodeId pressedNode = NodeId.None;

    HotReloadMountHandle<HotReloadBanner>? bannerHandle = null;
    HotReloadMountHandle<ShowcaseApp>? showcaseHandle = null;
    IHotReloadStyleSubscription? bannerStyleWatcher = null;
    IHotReloadStyleSubscription? showcaseStyleWatcher = null;

    void ClearTransientPointers()
    {
        hoveredNode = NodeId.None;
        pressedNode = NodeId.None;
        devTools.Overlay.HoveredNode = NodeId.None;
        devTools.Overlay.SelectedNode = NodeId.None;
    }

    void ApplyCurrentTheme()
    {
        var theme = configProvider.Theme.Value;
        pipeline.ClearColorRgba = theme.Alias.ColorBgLayout.Packed;

        if (bannerHandle is not null)
        {
            if (!HotReloadFeature.IsSupported || bannerStyleWatcher is null || !bannerStyleWatcher.ReapplyForTheme(theme))
            {
                bannerHandle.Component.ApplyTheme(arena, theme, bannerHandle.StyleCache);
            }
        }

        if (showcaseHandle is not null)
        {
            showcaseHandle.Component.LiveThemeText.Value = themePresets[themeIndex].Label;
            if (!HotReloadFeature.IsSupported || showcaseStyleWatcher is null || !showcaseStyleWatcher.ReapplyForTheme(theme))
            {
                showcaseHandle.Component.ApplyTheme(arena, theme, showcaseHandle.StyleCache);
            }
        }

        arena.MarkDirty(root, DirtyFlags.Layout | DirtyFlags.Paint);
    }

    void CycleTheme()
    {
        themeIndex = (themeIndex + 1) % themePresets.Length;
        configProvider.UpdateTheme(themePresets[themeIndex].Config);
        ApplyCurrentTheme();
    }

    void SetInspectorState(bool enabled)
    {
        f12Enabled = enabled;
        devTools.Overlay.ShowLayoutBounds = f12Enabled;
        if (!f12Enabled)
        {
            devTools.Overlay.HoveredNode = NodeId.None;
            devTools.Overlay.SelectedNode = NodeId.None;
        }
        if (showcaseHandle is not null)
        {
            showcaseHandle.Component.IsInspectorOn.Value = f12Enabled;
            showcaseHandle.Component.ApplyTheme(arena, configProvider.Theme.Value, showcaseHandle.StyleCache);
        }
    }

    void ToggleF12() => SetInspectorState(!f12Enabled);

    void WireShowcase(ShowcaseApp app, NodeArena a, StyleSheetCache cache)
    {
        var theme = configProvider.Theme.Value;
        pipeline.ClearColorRgba = theme.Alias.ColorBgLayout.Packed;
        app.LiveThemeText.Value = themePresets[themeIndex].Label;
        app.IsInspectorOn.Value = f12Enabled;
        app.OnToggleTheme = CycleTheme;
        app.OnToggleInspector = () => SetInspectorState(app.IsInspectorOn.Value);
        app.ApplyTheme(a, theme, cache);
    }

    bannerHandle = HotReloadHost.Mount(new HotReloadMountOptions<HotReloadBanner>
    {
        Key = "HotReloadBanner",
        Arena = arena,
        ParentNode = root,
        Scheduler = reactive,
        Factory = static () => new HotReloadBanner(),
        BeforeUnmount = ClearTransientPointers,
        WakeUiLoop = window.PostWakeUp,
        ConfigureAndApplyTheme = (banner, a, cache) =>
        {
            banner.ApplyTheme(a, configProvider.Theme.Value, cache);
        },
        OnError = ex => Console.Error.WriteLine($"[HotReload Error] HotReloadBanner: {ex.Message}")
    });

    showcaseHandle = HotReloadHost.Mount(new HotReloadMountOptions<ShowcaseApp>
    {
        Key = "ShowcaseApp",
        Arena = arena,
        ParentNode = root,
        Scheduler = reactive,
        Factory = static () => new ShowcaseApp(),
        BeforeUnmount = ClearTransientPointers,
        WakeUiLoop = window.PostWakeUp,
        CaptureState = (app, bag) =>
        {
            bag.Set("Showcase.ClickCount", app.ClickCount.Peek());
            bag.Set("Showcase.IsInspectorOn", app.IsInspectorOn.Peek());
            bag.Set("Showcase.LiveThemeText", app.LiveThemeText.Peek());
            bag.Set("Showcase.TelemetryLine", app.TelemetryLine.Peek());
        },
        RestoreState = (app, bag) =>
        {
            if (bag.TryGet<int>("Showcase.ClickCount", out var clicks)) app.ClickCount.Value = clicks;
            if (bag.TryGet<bool>("Showcase.IsInspectorOn", out var inspector)) app.IsInspectorOn.Value = inspector;
            if (bag.TryGet<string>("Showcase.LiveThemeText", out var themeText)) app.LiveThemeText.Value = themeText;
            if (bag.TryGet<string>("Showcase.TelemetryLine", out var telemetry)) app.TelemetryLine.Value = telemetry;
        },
        ConfigureAndApplyTheme = WireShowcase,
        OnError = ex => Console.Error.WriteLine($"[HotReload Error] ShowcaseApp: {ex.Message}")
    });

    var liveReloadDetected = false;
    var styleSwapDetected = false;
    HotReloadResult lastBannerReload = default;
    HotReloadStyleSwapEvent lastStyleSwap = default;

    var bannerWowUiPath = ResolveBannerWowUiPath();
    if (HotReloadFeature.IsSupported && File.Exists(bannerWowUiPath))
    {
        bannerStyleWatcher = HotReloadHost.AttachStyleWatcher(bannerHandle, new WowUiStyleWatcherOptions
        {
            FilePath = bannerWowUiPath,
            ScopeId = HotReloadBanner.StyleKey.ScopeId,
            ThemeProvider = () => configProvider.Theme.Value,
            DebounceDelay = TimeSpan.FromMilliseconds(10),
            OnStyleSwapped = (_, swap) =>
            {
                lastStyleSwap = swap;
                styleSwapDetected = true;
                var banner = bannerHandle.Component;
                var showcase = showcaseHandle.Component;
                banner.StatusLine.Value = string.Format(
                    CultureInfo.InvariantCulture,
                    "Style Fast-Path #{0} ({1:F2}ms e2e / {2:F2}ms eval) | 0 Nodes Rebuilt | ClickCount={3} | BannerClicks={4}",
                    swap.SwapGeneration,
                    swap.TotalEndToEndMs,
                    swap.ParseAndEvalMs,
                    showcase.ClickCount.Peek(),
                    banner.BannerClicks.Peek());
                var swapSnap = devTools.CaptureFullSnapshot(root);
                showcase.TelemetryLine.Value = string.Format(
                    CultureInfo.InvariantCulture,
                    "FPS: {0:F1} | StyleSwap: {1:F2}ms | Swaps: {2} | Remounts: {3} | Arena: {4}",
                    swapSnap.AverageFps,
                    swap.TotalEndToEndMs,
                    bannerHandle.StyleSwapGeneration,
                    bannerHandle.ReloadGeneration,
                    arena.ActiveCount);
                Console.WriteLine(
                    $"[StyleFastPath] Swapped {Path.GetFileName(swap.FilePath)} Swap=#{swap.SwapGeneration} | E2E={swap.TotalEndToEndMs:F2}ms Eval={swap.ParseAndEvalMs:F2}ms Impact={swap.Impact} UpdatedNodes={swap.UpdatedNodes} | ClickCount={showcase.ClickCount.Peek()} BannerClicks={banner.BannerClicks.Peek()}");
            },
            OnDiagnostics = diags =>
            {
                if (diags.Count > 0)
                {
                    bannerHandle.Component.StatusLine.Value =
                        $"Style Error ({diags[0].Code} L{diags[0].Line}): {diags[0].Message} — previous valid style kept";
                }
                for (var i = 0; i < diags.Count; i++)
                {
                    Console.Error.WriteLine($"[StyleFastPath Diag] {diags[i].Code} (L{diags[i].Line}): {diags[i].Message}");
                }
            }
        });
    }

    bannerHandle.Reloaded += result =>
    {
        if (result.Kind != HotReloadKind.FullRemount)
        {
            return;
        }

        lastBannerReload = result;
        if (result.Succeeded)
        {
            liveReloadDetected = true;
            var banner = bannerHandle.Component;
            var showcase = showcaseHandle.Component;
            banner.StatusLine.Value = string.Format(
                CultureInfo.InvariantCulture,
                "Hot Reload Gen #{0} ({1}, {2:F2}ms) | HWND=0x{3:X} | ClickCount={4} | BannerClicks={5}",
                result.Generation,
                result.Kind,
                result.ElapsedMs,
                window.Hwnd,
                showcase.ClickCount.Peek(),
                banner.BannerClicks.Peek());
            var reloadSnap = devTools.CaptureFullSnapshot(root);
            showcase.TelemetryLine.Value = string.Format(
                CultureInfo.InvariantCulture,
                "FPS: {0:F1} | Remount: {1:F2}ms | HotReload Gen: {2} | Presented: {3} | Arena: {4}",
                reloadSnap.AverageFps,
                result.ElapsedMs,
                bannerHandle.ReloadGeneration,
                backend.GpuPresentedFrames,
                arena.ActiveCount);
            Console.WriteLine(
                $"[HotReload] Remounted {result.MountKey} Gen=#{result.Generation} ({result.ElapsedMs:F2}ms) | HWND=0x{window.Hwnd:X} SameHwnd={window.Hwnd == initialHwnd} | ClickCount={showcase.ClickCount.Peek()} | BannerClicks={banner.BannerClicks.Peek()} | Theme={themePresets[themeIndex].Label}");
        }
        else
        {
            bannerHandle.Component.StatusLine.Value =
                $"Hot Reload Error ({result.MountKey}): {result.ErrorMessage} — previous UI kept alive";
            Console.Error.WriteLine($"[HotReload] Failed {result.MountKey}: {result.ErrorMessage}");
        }
    };

    var showcaseWowUiPath = ResolveShowcaseWowUiPath();
    if (HotReloadFeature.IsSupported && File.Exists(showcaseWowUiPath))
    {
        showcaseStyleWatcher = HotReloadHost.AttachStyleWatcher(showcaseHandle, new WowUiStyleWatcherOptions
        {
            FilePath = showcaseWowUiPath,
            ScopeId = ShowcaseApp.StyleKey.ScopeId,
            ThemeProvider = () => configProvider.Theme.Value,
            DebounceDelay = TimeSpan.FromMilliseconds(20),
            OnStyleSwapped = (_, swap) =>
            {
                pipeline.RequestFrame();
                Console.WriteLine($"[StyleFastPath] Swapped {Path.GetFileName(swap.FilePath)} Swap=#{swap.SwapGeneration} | E2E={swap.TotalEndToEndMs:F2}ms UpdatedNodes={swap.UpdatedNodes}");
            },
            OnTemplatePatched = patch =>
            {
                pipeline.RequestFrame();
                Console.WriteLine($"[TemplateFastPath] Patched {Path.GetFileName(patch.FilePath)} Patch=#{patch.PatchGeneration} | E2E={patch.TotalEndToEndMs:F2}ms Text={patch.TextUpdatedNodes} Class={patch.ClassUpdatedNodes}");
            }
        });
    }

    using var showcaseStyleWatcherRegistration = showcaseStyleWatcher;
    using var styleWatcherRegistration = bannerStyleWatcher;
    using var bannerRegistration = bannerHandle;
    using var showcaseRegistration = showcaseHandle;

    ApplyCurrentTheme();

    void RefreshNodeStyle(NodeId node)
    {
        if (node.IsNone || !arena.IsAlive(node)) return;

        if (StyleResolver.GetNodeScope(arena, node) != 0)
        {
            StyleResolver.ResolveNode(arena, node);
            return;
        }

        ResolvedStyleSheet? sheet = null;
        if (IsInSubtree(arena, node, bannerHandle.Component.RootNode))
        {
            sheet = bannerHandle.GetEffectiveStyleSheet(bannerHandle.Component.ActiveStyleSheet);
        }
        else if (IsInSubtree(arena, node, showcaseHandle.Component.RootNode))
        {
            sheet = showcaseHandle.GetEffectiveStyleSheet(showcaseHandle.Component.ActiveStyleSheet);
        }

        if (sheet is not null)
        {
            StyleResolver.ApplyStyleSheet(arena, node, sheet);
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
                showcaseHandle.Component.HandleIncrement();
                break;
        }
    };

    Console.WriteLine($"[GPU Ready] Backend={backend.BackendName} | HWND=0x{window.Hwnd:X} | Window={window.PhysicalWidth}x{window.PhysicalHeight} (Scale={window.ScaleFactor:F2}x)");

    var waitingForLiveReload = !string.IsNullOrWhiteSpace(captureDir);
    var waitingForStyleSwap = !string.IsNullOrWhiteSpace(styleCaptureDir);
    var activeCaptureDir = waitingForStyleSwap ? styleCaptureDir : captureDir;
    var initialBannerComponent = bannerHandle.Component;
    var initialBannerRootNode = bannerHandle.Component.RootNode;

    if (waitingForLiveReload || waitingForStyleSwap)
    {
        Directory.CreateDirectory(activeCaptureDir!);
        // Establish recognizable non-default state (ClickCount=3, BannerClicks=2, AntD Dark theme) before edit
        showcaseHandle.Component.HandleIncrement();
        showcaseHandle.Component.HandleIncrement();
        showcaseHandle.Component.HandleIncrement();
        bannerHandle.Component.HandleBannerClick();
        bannerHandle.Component.HandleBannerClick();
        CycleTheme(); // Switch to Dark theme
        bannerHandle.Component.StatusLine.Value = waitingForStyleSwap
            ? $"Awaiting live <style> edit... | HWND=0x{window.Hwnd:X} | ClickCount=3 | BannerClicks=2"
            : $"Awaiting live dotnet watch edit... | HWND=0x{window.Hwnd:X} | ClickCount=3 | BannerClicks=2";
    }

    var renderedFrames = 0;
    var beforeCaptured = false;
    var postReloadFrames = 0;
    var waitWatch = Stopwatch.StartNew();
    FrameMetrics lastMetrics = default;

    while (window.PollEvents())
    {
        if (smokeTestFrames > 0)
        {
            if (renderedFrames == smokeTestFrames / 3)
            {
                showcaseHandle.Component.HandleIncrement();
                showcaseHandle.Component.HandleIncrement();
                CycleTheme(); // Dark
            }
            else if (renderedFrames == (smokeTestFrames * 2) / 3 && HotReloadFeature.IsSupported)
            {
                // Exercise in-process Hot Reload notification path during Debug smoke test
                HotReloadSession.Default.NotifyClearCache([typeof(HotReloadBanner), typeof(ShowcaseApp)]);
                HotReloadSession.Default.NotifyUpdateApplication([typeof(HotReloadBanner), typeof(ShowcaseApp)]);
            }

            // Smoke test explicitly verifies continuous GPU presentation of N frames under on-demand pipeline.
            pipeline.RequestFrame();
        }
        else if ((waitingForLiveReload || waitingForStyleSwap) && (!beforeCaptured || (waitingForStyleSwap ? styleSwapDetected : liveReloadDetected)))
        {
            // Ensure warm-up and post-reload frames present cleanly for screenshot capture.
            pipeline.RequestFrame();
        }

        var metrics = pipeline.TickFrame(root, window.LogicalWidth, window.LogicalHeight, window.ScaleFactor);
        if (!metrics.Skipped)
        {
            lastMetrics = metrics;
            renderedFrames++;

            if (renderedFrames == 1)
            {
                var startupMs = (DateTime.Now - Process.GetCurrentProcess().StartTime).TotalMilliseconds;
                Console.WriteLine($"[Startup] TimeToFirstFrame={startupMs:F0}ms | Presented={backend.GpuPresentedFrames}");
            }

            if (renderedFrames == 1 || renderedFrames % 15 == 0)
            {
                var snap = devTools.CaptureFullSnapshot(root);
                showcaseHandle.Component.TelemetryLine.Value =
                    $"FPS: {snap.AverageFps:F1} | Frame: {lastMetrics.TotalFrameMs:F2}ms | HotReload Gen: {bannerHandle.ReloadGeneration} | StyleSwaps: {bannerHandle.StyleSwapGeneration} | Arena: {arena.ActiveCount}";
            }
        }

        if (waitingForLiveReload || waitingForStyleSwap)
        {
            var targetDetected = waitingForStyleSwap ? styleSwapDetected : liveReloadDetected;
            if (!beforeCaptured && renderedFrames >= 8)
            {
                beforeCaptured = true;
                var beforeBmp = Path.Combine(activeCaptureDir!, "before.bmp");
                Win32NativeWindow.WaitForVsync();
                window.CaptureClientAreaBmp(beforeBmp);
                var readyPath = Path.Combine(activeCaptureDir!, "ready.txt");
                File.WriteAllText(
                    readyPath,
                    $"HWND=0x{window.Hwnd:X}\nBannerRoot={initialBannerRootNode}\nClickCount={showcaseHandle.Component.ClickCount.Peek()}\nBannerClicks={bannerHandle.Component.BannerClicks.Peek()}\nTheme={themePresets[themeIndex].Label}\n");
                Console.WriteLine($"[HotReload Verify] Captured before frame -> {beforeBmp}; waiting up to {waitTimeoutSeconds}s...");
            }
            else if (beforeCaptured && targetDetected)
            {
                postReloadFrames++;
                if (postReloadFrames >= 6)
                {
                    var afterBmp = Path.Combine(activeCaptureDir!, "after.bmp");
                    Win32NativeWindow.WaitForVsync();
                    window.CaptureClientAreaBmp(afterBmp);
                    var donePath = Path.Combine(activeCaptureDir!, "done.txt");
                    if (waitingForStyleSwap)
                    {
                        File.WriteAllText(
                            donePath,
                            $"HWND_BEFORE=0x{initialHwnd:X}\nHWND_AFTER=0x{window.Hwnd:X}\nSameHwnd={window.Hwnd == initialHwnd}\nSameBannerInstance={ReferenceEquals(initialBannerComponent, bannerHandle.Component)}\nSameBannerRootNode={initialBannerRootNode == bannerHandle.Component.RootNode}\nClickCount={showcaseHandle.Component.ClickCount.Peek()}\nBannerClicks={bannerHandle.Component.BannerClicks.Peek()}\nTheme={themePresets[themeIndex].Label}\nReloadGeneration={bannerHandle.ReloadGeneration}\nStyleSwapGeneration={bannerHandle.StyleSwapGeneration}\nParseAndEvalMs={lastStyleSwap.ParseAndEvalMs.ToString("F2", CultureInfo.InvariantCulture)}\nTotalEndToEndMs={lastStyleSwap.TotalEndToEndMs.ToString("F2", CultureInfo.InvariantCulture)}\nImpact={lastStyleSwap.Impact}\nUpdatedNodes={lastStyleSwap.UpdatedNodes}\nArenaActiveNodes={arena.ActiveCount}\n");
                    }
                    else
                    {
                        File.WriteAllText(
                            donePath,
                            $"HWND_BEFORE=0x{initialHwnd:X}\nHWND_AFTER=0x{window.Hwnd:X}\nSameHwnd={window.Hwnd == initialHwnd}\nClickCount={showcaseHandle.Component.ClickCount.Peek()}\nBannerClicks={bannerHandle.Component.BannerClicks.Peek()}\nTheme={themePresets[themeIndex].Label}\nReloadGeneration={bannerHandle.ReloadGeneration}\nRemountMs={lastBannerReload.ElapsedMs.ToString("F2", CultureInfo.InvariantCulture)}\nArenaActiveNodes={arena.ActiveCount}\n");
                    }
                    Console.WriteLine($"[HotReload Verify] Captured after frame -> {afterBmp}; exiting cleanly.");
                    window.RequestClose();
                    break;
                }
            }
            else if (beforeCaptured && waitWatch.Elapsed.TotalSeconds >= waitTimeoutSeconds)
            {
                Console.Error.WriteLine($"[HotReload Verify] Timed out after {waitTimeoutSeconds}s waiting for live update.");
                window.RequestClose();
                return 2;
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
            || ((waitingForLiveReload || waitingForStyleSwap) && (!beforeCaptured || (waitingForStyleSwap ? styleSwapDetected : liveReloadDetected)))
            || pipeline.NeedsFrame(root, window.LogicalWidth, window.LogicalHeight, window.ScaleFactor);

        if (needsMoreFrames)
        {
            Win32NativeWindow.WaitForVsync();
        }
        else if (waitingForLiveReload || waitingForStyleSwap)
        {
            window.WaitForEvents(timeoutMs: 200);
        }
        else
        {
            window.WaitForEvents();
        }
    }

    Console.WriteLine($"[Verified] NativeGpuActive={backend.IsNativeGpuActive} | GpuPresentedFrames={backend.GpuPresentedFrames}/{renderedFrames} | SameHwnd={window.Hwnd == initialHwnd} | ClickCount={showcaseHandle.Component.ClickCount.Peek()} | ReloadGen={bannerHandle.ReloadGeneration}");

    if (smokeTestFrames > 0 && (!backend.IsNativeGpuActive || backend.GpuPresentedFrames == 0))
    {
        Console.Error.WriteLine("[FAIL] Native NImpeller Vulkan GPU did not present any frames!");
        return 1;
    }

    return 0;
}

static string ResolveBannerWowUiPath([CallerFilePath] string sourceFilePath = "")
{
    var dir = Path.GetDirectoryName(sourceFilePath);
    if (!string.IsNullOrEmpty(dir))
    {
        var candidate = Path.Combine(dir, "HotReloadBanner.wowui");
        if (File.Exists(candidate)) return candidate;
    }

    return Path.Combine(AppContext.BaseDirectory, "HotReloadBanner.wowui");
}

static string ResolveShowcaseWowUiPath([CallerFilePath] string sourceFilePath = "")
{
    var dir = Path.GetDirectoryName(sourceFilePath);
    if (!string.IsNullOrEmpty(dir))
    {
        var candidate = Path.GetFullPath(Path.Combine(dir, "..", "WowUI.Demo.Shared", "ShowcaseApp.wowui"));
        if (File.Exists(candidate)) return candidate;
    }

    return Path.Combine(AppContext.BaseDirectory, "ShowcaseApp.wowui");
}

static bool IsInSubtree(NodeArena arena, NodeId node, NodeId ancestor)
{
    if (ancestor.IsNone || !arena.IsAlive(ancestor)) return false;
    var current = node;
    while (!current.IsNone && arena.IsAlive(current))
    {
        if (current == ancestor) return true;
        current = arena.GetTopology(current).Parent;
    }
    return false;
}

static void RunHeadlessDemo()
{
    Console.WriteLine($"=== WowUI Hot Reload Headless Demo (HotReloadEnabled={HotReloadFeature.IsSupported}) ===");
    using var platform = new DesktopPlatformHost(960, 620, scaleFactor: 1f);
    using var backend = platform.CreateRenderBackend();
    var arena = new NodeArena();
    var reactive = ReactiveScheduler.Current;
    var layout = new FlexLayoutEngine();
    var pipeline = new RenderFramePipeline(arena, reactive, layout, backend);
    var configProvider = new ConfigProvider(new ThemeConfig
    {
        Algorithms = [ThemeAlgorithm.Dark],
        Token = new SeedTokenPatch { ColorPrimary = ColorRgba.FromHex("#1677FF") }
    });

    var root = arena.CreateNode(ElementTag.Root, "AppRoot");
    using var banner = HotReloadHost.Mount(new HotReloadMountOptions<HotReloadBanner>
    {
        Key = "HeadlessBanner",
        Arena = arena,
        ParentNode = root,
        Scheduler = reactive,
        Factory = static () => new HotReloadBanner(),
        ConfigureAndApplyTheme = (c, a, cache) => c.ApplyTheme(a, configProvider.Theme.Value, cache)
    });
    using var showcase = HotReloadHost.Mount(new HotReloadMountOptions<ShowcaseApp>
    {
        Key = "HeadlessShowcase",
        Arena = arena,
        ParentNode = root,
        Scheduler = reactive,
        Factory = static () => new ShowcaseApp(),
        CaptureState = (c, bag) => bag.Set("Clicks", c.ClickCount.Peek()),
        RestoreState = (c, bag) => { if (bag.TryGet<int>("Clicks", out var v)) c.ClickCount.Value = v; },
        ConfigureAndApplyTheme = (c, a, cache) => c.ApplyTheme(a, configProvider.Theme.Value, cache)
    });

    showcase.Component.HandleIncrement();
    showcase.Component.HandleIncrement();
    banner.Component.HandleBannerClick();

    var frame1 = pipeline.TickFrame(root, 960, 620, 1f);
    if (HotReloadFeature.IsSupported)
    {
        HotReloadSession.Default.NotifyClearCache([typeof(HotReloadBanner), typeof(ShowcaseApp)]);
        HotReloadSession.Default.NotifyUpdateApplication([typeof(HotReloadBanner), typeof(ShowcaseApp)]);
    }

    var frame2 = pipeline.TickFrame(root, 960, 620, 1f);
    Console.WriteLine($"[Headless HotReload] Frame1Cmds={frame1.DrawCommands} | Frame2Cmds={frame2.DrawCommands} | ReloadGen={showcase.ReloadGeneration} | Clicks={showcase.Component.ClickCount.Peek()} | BannerClicks={banner.Component.BannerClicks.Peek()}");
}
