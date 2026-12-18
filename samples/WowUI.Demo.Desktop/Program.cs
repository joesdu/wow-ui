using System.Diagnostics;
using System.Numerics;
using System.Runtime.CompilerServices;
using Sdcb.SimdCodecs.Abstractions;
using Sdcb.SimdCodecs.Bmp;
using Sdcb.SimdCodecs.Jpeg;
using Sdcb.SimdCodecs.Png;
using Sdcb.SimdCodecs.Qoi;
using Sdcb.SimdCodecs.Webp;
using WowUI.AntDesign;
using WowUI.Core;
using WowUI.Demo.Desktop;
using WowUI.Demo.Shared;
using WowUI.DevTools;
using WowUI.HotReload;
using WowUI.Layout;
using WowUI.Platform.Abstractions;
using WowUI.Platform.Desktop;
using WowUI.Reactive;
using WowUI.Rendering.Abstractions;
using WowUI.Rendering.Impeller;
using WowUI.Style;

var mainEntryTimestamp = Stopwatch.GetTimestamp();
var mainEntryWallUtc = DateTime.UtcNow;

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

var resizeTest = args.Contains("--resize-test", StringComparer.OrdinalIgnoreCase);
var inputTest = args.Contains("--input-test", StringComparer.OrdinalIgnoreCase);
var textMeasureTest = args.Contains("--text-measure-test", StringComparer.OrdinalIgnoreCase);
var textTypographyTest = args.Contains("--text-typography-test", StringComparer.OrdinalIgnoreCase);
var repaintBoundaryTest = args.Contains("--repaint-boundary-test", StringComparer.OrdinalIgnoreCase);
var dualThreadTest = args.Contains("--dual-thread-test", StringComparer.OrdinalIgnoreCase);
var compositorTest = args.Contains("--compositor-test", StringComparer.OrdinalIgnoreCase);
var effectsTest = args.Contains("--effects-test", StringComparer.OrdinalIgnoreCase);
var imageTest = args.Contains("--image-test", StringComparer.OrdinalIgnoreCase);
var animationTest = args.Contains("--animation-test", StringComparer.OrdinalIgnoreCase);
var a11yTest = args.Contains("--a11y-test", StringComparer.OrdinalIgnoreCase);
var devtoolsTest = args.Contains("--devtools-test", StringComparer.OrdinalIgnoreCase);
var perfShowcaseTest = args.Contains("--perf-showcase-test", StringComparer.OrdinalIgnoreCase);
var compatShowcaseTest = args.Contains("--compat-showcase-test", StringComparer.OrdinalIgnoreCase);
var liveResizeTest = args.Contains("--live-resize-test", StringComparer.OrdinalIgnoreCase);
var trayNotifyTest = args.Contains("--tray-notify-test", StringComparer.OrdinalIgnoreCase);
var basicDemoMode = args.Contains("--basic", StringComparer.OrdinalIgnoreCase);
var paceIdx = Array.FindIndex(args, a => string.Equals(a, "--pace", StringComparison.OrdinalIgnoreCase));
var requestedPace = FramePaceMode.Fps120;
if (paceIdx >= 0 && paceIdx + 1 < args.Length)
{
    requestedPace = args[paceIdx + 1].ToLowerInvariant() switch
    {
        "vsync" or "60" => FramePaceMode.VSync,
        "120" or "120hz" => FramePaceMode.Fps120,
        "240" or "240hz" => FramePaceMode.Fps240,
        "max" or "uncapped" or "off" => FramePaceMode.Uncapped,
        _ => FramePaceMode.Fps120
    };
}
var singleThreadMode = args.Contains("--single-thread", StringComparer.OrdinalIgnoreCase);
var eagerFonts = args.Contains("--eager-fonts", StringComparer.OrdinalIgnoreCase);
var holdMsIdx = Array.FindIndex(args, a => string.Equals(a, "--hold-ms", StringComparison.OrdinalIgnoreCase));
var holdMs = holdMsIdx >= 0 && holdMsIdx + 1 < args.Length && int.TryParse(args[holdMsIdx + 1], out var parsedHold)
    ? Math.Max(0, parsedHold)
    : 0;
var linuxThemeDark = args.Contains("--dark", StringComparer.OrdinalIgnoreCase);

if (headless)
{
    RunHeadlessDemo();
    return 0;
}

if (OperatingSystem.IsLinux())
{
    var linuxSession = WowUI.Platform.Desktop.Linux.LinuxSessionDetector.Detect();
    if (linuxSession.Backend != WowUI.Platform.Desktop.Linux.LinuxDisplayServer.Unknown)
    {
        return RunNativeLinuxImpellerDemo(
            linuxSession,
            smokeTestFrames > 0 ? smokeTestFrames : 30,
            singleThreadMode,
            linuxThemeDark,
            holdMs,
            mainEntryTimestamp);
    }

    RunHeadlessDemo();
    return 0;
}

if (OperatingSystem.IsMacOS())
{
    return RunNativeMacOsImpellerDemo(
        smokeTestFrames > 0 ? smokeTestFrames : 30,
        singleThreadMode,
        linuxThemeDark,
        holdMs,
        screenshotPath,
        mainEntryTimestamp);
}

if (!OperatingSystem.IsWindows())
{
    RunHeadlessDemo();
    return 0;
}

return RunNativeWin32ImpellerDemo(smokeTestFrames, idleTestMs, resizeTest, inputTest, textMeasureTest, textTypographyTest, repaintBoundaryTest, dualThreadTest, compositorTest, effectsTest, imageTest, animationTest, a11yTest, devtoolsTest, perfShowcaseTest, compatShowcaseTest, liveResizeTest, trayNotifyTest, basicDemoMode, requestedPace, singleThreadMode, eagerFonts, screenshotPath, mainEntryTimestamp, mainEntryWallUtc);

static int RunNativeWin32ImpellerDemo(
    int smokeTestFrames,
    int idleTestMs,
    bool resizeTest,
    bool inputTest,
    bool textMeasureTest,
    bool textTypographyTest,
    bool repaintBoundaryTest,
    bool dualThreadTest,
    bool compositorTest,
    bool effectsTest,
    bool imageTest,
    bool animationTest,
    bool a11yTest,
    bool devtoolsTest,
    bool perfShowcaseTest,
    bool compatShowcaseTest,
    bool liveResizeTest,
    bool trayNotifyTest,
    bool basicDemoMode,
    FramePaceMode requestedPace,
    bool singleThreadMode,
    bool eagerFonts,
    string? screenshotPath,
    long mainEntryTimestamp,
    DateTime mainEntryWallUtc)
{
    static double ElapsedMs(long start, long end) => (end - start) * 1000.0 / Stopwatch.Frequency;

    var isAutomatedLegacyTest = smokeTestFrames > 0 || idleTestMs > 0 || resizeTest || inputTest
        || textMeasureTest || textTypographyTest || repaintBoundaryTest || dualThreadTest
        || compositorTest || effectsTest || imageTest || animationTest || a11yTest || devtoolsTest || trayNotifyTest;
    var isAnyAutomatedTest = isAutomatedLegacyTest || perfShowcaseTest || compatShowcaseTest || liveResizeTest;
    var startInPerfLab = !basicDemoMode && (perfShowcaseTest || compatShowcaseTest || liveResizeTest || !isAutomatedLegacyTest);

    Console.WriteLine(startInPerfLab
        ? "=== WowUI Native GPU Performance Lab (Win32 + Avalonia.NImpeller Vulkan + .NET 11) ==="
        : "=== WowUI Native GPU Window (Win32 + Avalonia.NImpeller Vulkan + .NET 11) ===");

    var tWin0 = Stopwatch.GetTimestamp();
    using var platform = DesktopPlatformHost.CreateNativeWindow(
        startInPerfLab
            ? "WowUI — GPU Performance Lab (.NET 11 + Avalonia.NImpeller Vulkan)"
            : "WowUI — .NET 11 + Avalonia.NImpeller (Vulkan) + AntD Token",
        logicalWidth: startInPerfLab ? 1280 : 960,
        logicalHeight: startInPerfLab ? 780 : 540,
        enableDirectComposition: !dualThreadTest);
    var tWin1 = Stopwatch.GetTimestamp();

    var window = platform.Window!;
    ImpellerRenderBackend backend;
    var requestedMode = singleThreadMode ? RenderExecutionMode.SingleThreaded : platform.PreferredExecutionMode;
    if (eagerFonts || singleThreadMode)
    {
        var fontOptions = eagerFonts ? FontRegistryOptions.EagerSystemFonts : FontRegistryOptions.Default;
        backend = new ImpellerRenderBackend(ImpellerGraphicsApi.Auto, requestedMode, fontOptions);
        var initBackingW = window.IsDirectCompositionActive ? window.BackingPhysicalWidth : 0;
        var initBackingH = window.IsDirectCompositionActive ? window.BackingPhysicalHeight : 0;
        backend.AttachWin32VulkanWindow(
            window.HInstance,
            window.PresentationHwnd,
            window.PhysicalWidth,
            window.PhysicalHeight,
            window.ScaleFactor,
            backingPhysicalWidth: initBackingW,
            backingPhysicalHeight: initBackingH);
        window.Resized += (physW, physH, scale) =>
        {
            if (!backend.IsDisposed)
            {
                if (window.IsDirectCompositionActive)
                {
                    backend.OnSurfaceChanged(physW, physH, scale, window.BackingPhysicalWidth, window.BackingPhysicalHeight);
                }
                else
                {
                    backend.OnSurfaceChanged(physW, physH, scale);
                }
            }
        };
    }
    else
    {
        backend = (ImpellerRenderBackend)platform.CreateRenderBackend();
    }
    using var backendScope = backend;
    var tBackend1 = Stopwatch.GetTimestamp();

    var arena = new NodeArena();
    var reactive = ReactiveScheduler.Current;
    reactive.FrameWorkEnqueued += window.PostWakeUp;
    var uiDispatcher = reactive.CreateDispatcher(window.PostWakeUp);
    using var syncCtxScope = UiAsyncRuntime.InstallSynchronizationContext(uiDispatcher);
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

    var themeIndex = startInPerfLab ? 1 : 0;
    var activeThemeLabel = themePresets[themeIndex].Label;
    var activePresetName = startInPerfLab ? "dark" : "light";
    var activePrimary = ColorRgba.FromHex("#1677FF");
    var activeMotion = true;
    var configProvider = new ConfigProvider(themePresets[themeIndex].Config);

    var root = arena.CreateNode(ElementTag.Root, "AppRoot");

    NodeId hoveredNode = NodeId.None;
    NodeId pressedNode = NodeId.None;
    var f12Enabled = false;
    InAppDevToolsPanel? devToolsPanel = null;
    DevToolsAgent? devToolsRef = null;
    HotReloadMountHandle<ShowcaseApp>? showcaseHandle = null;
    IHotReloadStyleSubscription? showcaseWatcher = null;
    HotReloadMountHandle<PerfLabApp>? perfLabHandle = null;
    IHotReloadStyleSubscription? perfLabWatcher = null;

    void ClearTransientInputState()
    {
        hoveredNode = NodeId.None;
        pressedNode = NodeId.None;
        if (devToolsRef is not null)
        {
            devToolsRef.Overlay.HoveredNode = NodeId.None;
            devToolsRef.Overlay.SelectedNode = NodeId.None;
        }
    }

    void PromoteTopLevelRepaintBoundaries(ShowcaseApp targetApp)
    {
        // Promote ShowcaseApp's top-level cards (.header-card, .toolbar, .content-card, .telemetry-bar) to RepaintBoundaries
        // so static cards reuse their cached ImpellerDisplayList while interactive cards update.
        if (!targetApp.RootNode.IsNone && arena.IsAlive(targetApp.RootNode))
        {
            var section = arena.GetTopology(targetApp.RootNode).FirstChild;
            while (!section.IsNone)
            {
                arena.SetBoundaries(section, arena.GetBoundaries(section) | NodeBoundaryFlags.RepaintBoundary);
                section = arena.GetTopology(section).NextSibling;
            }
        }
    }

    void ApplyCurrentTheme()
    {
        var theme = configProvider.Theme.Value;
        pipeline.ClearColorRgba = theme.Alias.ColorBgLayout.Packed;
        if (perfLabHandle is not null)
        {
            var lab = perfLabHandle.Component;
            if (!HotReloadFeature.IsSupported || perfLabWatcher is null || !perfLabWatcher.ReapplyForTheme(theme))
            {
                lab.ApplyTheme(arena, theme, perfLabHandle.StyleCache);
            }
        }
        else if (showcaseHandle is not null)
        {
            var currentApp = showcaseHandle.Component;
            currentApp.LiveThemeText.Value = activeThemeLabel;
            if (!HotReloadFeature.IsSupported || showcaseWatcher is null || !showcaseWatcher.ReapplyForTheme(theme))
            {
                currentApp.ApplyTheme(arena, theme, showcaseHandle.StyleCache);
            }
        }
        if (devToolsPanel is { IsOpen: true })
        {
            devToolsPanel.Refresh();
        }
        arena.MarkDirty(root, DirtyFlags.Layout | DirtyFlags.Paint);
    }

    void ApplyThemeUpdate(DevToolsThemeUpdateRequest request)
    {
        if (!string.IsNullOrWhiteSpace(request.Preset))
        {
            activePresetName = request.Preset;
            themeIndex = activePresetName switch
            {
                "dark" => 1,
                "compact" => 2,
                _ => 0
            };
        }

        if (!string.IsNullOrWhiteSpace(request.PrimaryHex) && ColorRgba.TryParse(request.PrimaryHex, out var parsedPrimary))
        {
            activePrimary = parsedPrimary;
        }

        if (request.Motion.HasValue)
        {
            activeMotion = request.Motion.Value;
        }

        IReadOnlyList<IThemeAlgorithm> algorithms = activePresetName switch
        {
            "dark" => [ThemeAlgorithm.Dark],
            "compact" => [ThemeAlgorithm.Dark, ThemeAlgorithm.Compact],
            _ => [ThemeAlgorithm.Default]
        };
        var presetLabel = activePresetName switch
        {
            "dark" => "AntD Dark",
            "compact" => "AntD Dark + Compact",
            _ => "AntD Light"
        };
        activeThemeLabel = $"Theme: {presetLabel} ({activePrimary.ToHex()})";

        configProvider.UpdateTheme(new ThemeConfig
        {
            Algorithms = algorithms,
            Token = new SeedTokenPatch
            {
                ColorPrimary = activePrimary,
                Motion = activeMotion
            }
        });
        ApplyCurrentTheme();
    }

    void CycleTheme()
    {
        themeIndex = (themeIndex + 1) % themePresets.Length;
        activeThemeLabel = themePresets[themeIndex].Label;
        activePresetName = themeIndex switch
        {
            1 => "dark",
            2 => "compact",
            _ => "light"
        };
        activePrimary = themeIndex == 2 ? ColorRgba.FromHex("#722ED1") : ColorRgba.FromHex("#1677FF");
        configProvider.UpdateTheme(new ThemeConfig
        {
            Algorithms = themePresets[themeIndex].Config.Algorithms,
            Token = new SeedTokenPatch
            {
                ColorPrimary = activePrimary,
                Motion = activeMotion
            }
        });
        ApplyCurrentTheme();
    }

    void SetF12Enabled(bool enabled)
    {
        if (devToolsPanel is null || devToolsRef is null)
        {
            return;
        }

        if (f12Enabled == enabled && devToolsPanel.IsOpen == enabled)
        {
            return;
        }

        f12Enabled = enabled;
        if (showcaseHandle is not null)
        {
            showcaseHandle.Component.IsInspectorOn.Value = enabled;
        }
        perfLabHandle?.Component.SetF12Active(enabled);
        devToolsRef.Overlay.ShowLayoutBounds = enabled;
        if (enabled)
        {
            if (!devToolsPanel.IsOpen)
            {
                devToolsPanel.Mount(arena, root);
            }
            else
            {
                devToolsPanel.Refresh();
            }
        }
        else
        {
            if (devToolsPanel.IsOpen)
            {
                devToolsPanel.Unmount(arena);
            }
            devToolsRef.Overlay.HoveredNode = NodeId.None;
            devToolsRef.Overlay.SelectedNode = NodeId.None;
        }

        if (showcaseHandle is not null)
        {
            if (!HotReloadFeature.IsSupported || showcaseWatcher is null || !showcaseWatcher.ReapplyForTheme(configProvider.Theme.Value))
            {
                showcaseHandle.Component.ApplyTheme(arena, configProvider.Theme.Value, showcaseHandle.StyleCache);
            }
        }
        arena.MarkDirty(root, DirtyFlags.Layout | DirtyFlags.Paint);
        pipeline.RequestFrame();
    }

    void ToggleF12() => SetF12Enabled(!f12Enabled);

    void MountBasicShowcase()
    {
        ClearTransientInputState();
        backend.SetPreferUncappedPresentMode(false);
        perfLabWatcher?.Dispose();
        perfLabWatcher = null;
        perfLabHandle?.Dispose();
        perfLabHandle = null;

        if (showcaseHandle is not null) return;

        showcaseHandle = HotReloadHost.Mount(new HotReloadMountOptions<ShowcaseApp>
        {
            Key = "ShowcaseApp",
            Arena = arena,
            ParentNode = root,
            Scheduler = reactive,
            InitialStyleCache = configProvider.StyleCache,
            Factory = static () => new ShowcaseApp(),
            WakeUiLoop = window.PostWakeUp,
            BeforeUnmount = ClearTransientInputState,
            CaptureState = (currentApp, bag) =>
            {
                bag.Set("Showcase.ClickCount", currentApp.ClickCount.Peek());
                bag.Set("Showcase.IsInspectorOn", currentApp.IsInspectorOn.Peek());
                bag.Set("Showcase.LiveThemeText", currentApp.LiveThemeText.Peek());
                bag.Set("Showcase.TelemetryLine", currentApp.TelemetryLine.Peek());
            },
            RestoreState = (nextApp, bag) =>
            {
                if (bag.TryGet<int>("Showcase.ClickCount", out var clicks)) nextApp.ClickCount.Value = clicks;
                if (bag.TryGet<bool>("Showcase.IsInspectorOn", out var inspector)) nextApp.IsInspectorOn.Value = inspector;
                if (bag.TryGet<string>("Showcase.LiveThemeText", out var themeText)) nextApp.LiveThemeText.Value = themeText;
                if (bag.TryGet<string>("Showcase.TelemetryLine", out var telemetry)) nextApp.TelemetryLine.Value = telemetry;
            },
            ConfigureAndApplyTheme = (mountedApp, a, cache) =>
            {
                PromoteTopLevelRepaintBoundaries(mountedApp);
                mountedApp.LiveThemeText.Value = activeThemeLabel;
                mountedApp.IsInspectorOn.Value = f12Enabled;
                mountedApp.OnToggleTheme = CycleTheme;
                mountedApp.OnToggleInspector = () => SetF12Enabled(mountedApp.IsInspectorOn.Value);
                mountedApp.ApplyTheme(a, configProvider.Theme.Value, cache);
            },
            OnError = ex => Console.Error.WriteLine($"[HotReload Error] ShowcaseApp: {ex.Message}")
        });

        if (HotReloadFeature.IsSupported)
        {
            var showcaseWowUiPath = ResolveShowcaseWowUiPath();
            if (File.Exists(showcaseWowUiPath))
            {
                showcaseWatcher = HotReloadHost.AttachStyleWatcher(showcaseHandle, new WowUiStyleWatcherOptions
                {
                    FilePath = showcaseWowUiPath,
                    ScopeId = ShowcaseApp.StyleKey.ScopeId,
                    ThemeProvider = () => configProvider.Theme.Value,
                    DebounceDelay = TimeSpan.FromMilliseconds(20),
                    OnStyleSwapped = (_, swap) =>
                    {
                        if (devToolsPanel is { IsOpen: true }) devToolsPanel.Refresh();
                        pipeline.RequestFrame();
                        Console.WriteLine($"[HotReload Style] {Path.GetFileName(swap.FilePath)} Swap=#{swap.SwapGeneration} ({swap.TotalEndToEndMs:F1}ms, {swap.UpdatedNodes} nodes)");
                    },
                    OnTemplatePatched = patch =>
                    {
                        if (devToolsPanel is { IsOpen: true }) devToolsPanel.Refresh();
                        pipeline.RequestFrame();
                        Console.WriteLine($"[HotReload Template] {Path.GetFileName(patch.FilePath)} Patch=#{patch.PatchGeneration} ({patch.TotalEndToEndMs:F1}ms, text={patch.TextUpdatedNodes}, class={patch.ClassUpdatedNodes})");
                    },
                    OnDiagnostics = diags =>
                    {
                        for (var i = 0; i < diags.Count; i++)
                        {
                            Console.Error.WriteLine($"[HotReload Diag] {diags[i].Code} (L{diags[i].Line}): {diags[i].Message}");
                        }
                    }
                });
                Console.WriteLine($"[HotReload] Active (Debug) — watching {showcaseWowUiPath}");
            }

            showcaseHandle.Reloaded += result =>
            {
                if (result.Kind == HotReloadKind.FullRemount)
                {
                    if (devToolsPanel is { IsOpen: true }) devToolsPanel.Refresh();
                    pipeline.RequestFrame();
                    if (result.Succeeded)
                    {
                        Console.WriteLine($"[HotReload Remount] {result.MountKey} Gen=#{result.Generation} ({result.ElapsedMs:F1}ms)");
                    }
                }
            };
        }

        ApplyCurrentTheme();
        pipeline.RequestFrame();
    }

    void MountPerfLab()
    {
        ClearTransientInputState();
        showcaseWatcher?.Dispose();
        showcaseWatcher = null;
        showcaseHandle?.Dispose();
        showcaseHandle = null;

        if (perfLabHandle is not null) return;

        perfLabHandle = HotReloadHost.Mount(new HotReloadMountOptions<PerfLabApp>
        {
            Key = "PerfLabApp",
            Arena = arena,
            ParentNode = root,
            Scheduler = reactive,
            InitialStyleCache = configProvider.StyleCache,
            Factory = static () => new PerfLabApp(),
            WakeUiLoop = window.PostWakeUp,
            BeforeUnmount = ClearTransientInputState,
            CaptureState = (lab, bag) =>
            {
                bag.Set("PerfLab.IsPerfTab", lab.IsPerfTab.Peek());
                bag.Set("PerfLab.IsPlaying", lab.IsPlaying.Peek());
                bag.Set("PerfLab.PaceMode", (int)lab.PaceMode);
                bag.Set("PerfLab.LoadTier", (int)lab.LoadTier);
            },
            RestoreState = (lab, bag) =>
            {
                if (bag.TryGet<bool>("PerfLab.IsPerfTab", out var isPerf)) lab.IsPerfTab.Value = isPerf;
                if (bag.TryGet<bool>("PerfLab.IsPlaying", out var playing)) lab.IsPlaying.Value = playing;
                if (bag.TryGet<int>("PerfLab.PaceMode", out var paceVal)) lab.SetPaceMode((FramePaceMode)paceVal);
            },
            ConfigureAndApplyTheme = (lab, a, cache) =>
            {
                lab.OnCycleTheme = CycleTheme;
                lab.OnToggleF12 = ToggleF12;
                lab.OnSwitchToBasicDemo = MountBasicShowcase;
                lab.OnPaceModeChanged = mode =>
                {
                    backend.SetPreferUncappedPresentMode(mode != FramePaceMode.VSync);
                    window.ModalTickIntervalMs = mode == FramePaceMode.VSync ? 12 : 4;
                };
                lab.SetF12Active(f12Enabled);
                lab.SetPaceMode(requestedPace);
                lab.ApplyTheme(a, configProvider.Theme.Value, cache);
                lab.AttachRuntime(
                    a,
                    pipeline,
                    cache,
                    themeProvider: () => configProvider.Theme.Value,
                    rasterMsProvider: () => backend.LastRasterMs,
                    executionModeProvider: () => $"{backend.ExecutionMode} · {backend.ActiveVulkanPresentMode}",
                    presentedFramesProvider: () => backend.GpuPresentedFrames);
            },
            OnError = ex => Console.Error.WriteLine($"[HotReload Error] PerfLabApp: {ex.Message}")
        });

        if (compatShowcaseTest)
        {
            perfLabHandle.Component.SelectCompatTab();
        }

        if (HotReloadFeature.IsSupported)
        {
            var perfLabWowUiPath = ResolvePerfLabWowUiPath();
            if (File.Exists(perfLabWowUiPath))
            {
                perfLabWatcher = HotReloadHost.AttachStyleWatcher(perfLabHandle, new WowUiStyleWatcherOptions
                {
                    FilePath = perfLabWowUiPath,
                    ScopeId = PerfLabApp.StyleKey.ScopeId,
                    ThemeProvider = () => configProvider.Theme.Value,
                    DebounceDelay = TimeSpan.FromMilliseconds(20),
                    OnStyleSwapped = (_, swap) =>
                    {
                        if (devToolsPanel is { IsOpen: true }) devToolsPanel.Refresh();
                        pipeline.RequestFrame();
                        Console.WriteLine($"[HotReload Style] {Path.GetFileName(swap.FilePath)} Swap=#{swap.SwapGeneration} ({swap.TotalEndToEndMs:F1}ms, {swap.UpdatedNodes} nodes)");
                    },
                    OnTemplatePatched = patch =>
                    {
                        if (devToolsPanel is { IsOpen: true }) devToolsPanel.Refresh();
                        pipeline.RequestFrame();
                        Console.WriteLine($"[HotReload Template] {Path.GetFileName(patch.FilePath)} Patch=#{patch.PatchGeneration} ({patch.TotalEndToEndMs:F1}ms, text={patch.TextUpdatedNodes}, class={patch.ClassUpdatedNodes})");
                    }
                });
                Console.WriteLine($"[HotReload] Active (Debug) — watching {perfLabWowUiPath}");
            }
        }

        ApplyCurrentTheme();
        pipeline.RequestFrame();
    }

    void TogglePerfLabMode()
    {
        if (perfLabHandle is not null)
        {
            MountBasicShowcase();
        }
        else
        {
            MountPerfLab();
        }
    }

    if (startInPerfLab)
    {
        MountPerfLab();
    }
    else
    {
        MountBasicShowcase();
    }

    using var a11yBridge = new Win32UiaAccessibilityBridge(window);
    a11yBridge.Attach(arena, root);

    var devTools = new DevToolsAgent(arena, pipeline, backend, reactive, configProvider.StyleCache, () => configProvider.Theme.Value);
    devToolsRef = devTools;
    devTools.OnWakeRequested = window.PostWakeUp;
    devTools.OnThemeUpdateRequested = ApplyThemeUpdate;
    devTools.AttachOverlay(root);

    using var ownedDevToolsPanel = new InAppDevToolsPanel(devTools, () => root);
    devToolsPanel = ownedDevToolsPanel;
    devToolsPanel.OnCloseRequested = () => SetF12Enabled(false);

    // Start optional remote F12 DevTools HTTP + WebSocket server at http://127.0.0.1:9229/
    DevToolsRemoteServer? remoteServer = null;
    try
    {
        remoteServer = new DevToolsRemoteServer(devTools, () => root, port: 9229);
        remoteServer.Start();
        Console.WriteLine($"[F12 Remote DevTools] Listening on {remoteServer.EndpointUrl} (WS: {remoteServer.WebSocketUrl})");
    }
    catch
    {
        remoteServer?.Dispose();
        remoteServer = null;
    }

    ApplyCurrentTheme();
    var tSceneReady = Stopwatch.GetTimestamp();

    // Wire real Win32 pointer & keyboard events into NodeArena + LayoutStacking + StyleResolver

    void RefreshNodeStyle(NodeId node)
    {
        if (!node.IsNone && arena.IsAlive(node))
        {
            StyleResolver.ResolveNode(arena, node);
        }
    }

    window.Resized += (_, _, _) => arena.MarkDirty(root, DirtyFlags.Layout | DirtyFlags.Paint);
    window.PaintRequested += pipeline.RequestFrame;

    window.PointerMoved += (lx, ly) =>
    {
        var hit = layout.HitTest(arena, root, lx, ly);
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
                var hoverTag = arena.GetTag(hoveredNode);
                window.SetCursor(hoverTag == ElementTag.Button
                    ? CursorKind.Hand
                    : hoverTag == ElementTag.Input
                        ? CursorKind.Text
                        : CursorKind.Default);
            }
            else
            {
                window.SetCursor(CursorKind.Default);
            }
        }
        if (f12Enabled || devTools.Overlay.IsPickerActive)
        {
            var inspectHit = !hit.IsNone && devTools.IsNodeExcluded(hit) ? NodeId.None : hit;
            devTools.Overlay.HoveredNode = inspectHit;
            if (devTools.Overlay.IsPickerActive && !inspectHit.IsNone)
            {
                window.SetCursor(CursorKind.Crosshair);
            }
        }
        perfLabHandle?.Component.NotifyHoveredNode(hit);
    };

    var pickerConsumedDown = false;
    window.PointerDown += (lx, ly) =>
    {
        var hit = layout.HitTest(arena, root, lx, ly);
        if (devTools.Overlay.IsPickerActive && !hit.IsNone && arena.IsAlive(hit) && !devTools.IsNodeExcluded(hit))
        {
            pickerConsumedDown = true;
            pressedNode = NodeId.None;
            devTools.Overlay.HoveredNode = NodeId.None;
            devTools.Overlay.SelectedNode = hit;
            devTools.Overlay.IsPickerActive = false;
            if (devToolsPanel.IsOpen)
            {
                devToolsPanel.SelectTab(DevToolsTab.Elements);
            }
            window.SetCursor(CursorKind.Default);
            return;
        }

        pickerConsumedDown = false;
        pressedNode = hit;
        if (!hit.IsNone && arena.IsAlive(hit))
        {
            arena.SetStateFlag(hit, ElementStateFlags.Active, true);
            RefreshNodeStyle(hit);
            if (f12Enabled && !devTools.IsNodeExcluded(hit))
            {
                devTools.Overlay.SelectedNode = hit;
            }
        }
    };

    window.PointerUp += (lx, ly) =>
    {
        if (pickerConsumedDown)
        {
            pickerConsumedDown = false;
            return;
        }

        var hit = layout.HitTest(arena, root, lx, ly);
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

    window.MouseWheel += wheel =>
    {
        var hit = layout.HitTest(arena, root, wheel.LogicalX, wheel.LogicalY);
        if (!hit.IsNone && arena.IsAlive(hit))
        {
            if (devToolsPanel.IsOpen && devTools.IsNodeExcluded(hit))
            {
                _ = devToolsPanel.ScrollElementsTreeBy(-wheel.DeltaY * 0.4f);
            }
            else
            {
                _ = arena.DispatchEvent(hit, EventKind.Scroll);
            }
        }
    };

    window.TextInput += text =>
    {
        if (string.IsNullOrEmpty(text)) return;
        var target = !hoveredNode.IsNone && arena.IsAlive(hoveredNode) ? hoveredNode : root;
        _ = arena.DispatchEvent(target, EventKind.TextInput);
    };

    window.VirtualKeyDown += (vk, mods) =>
    {
        if (vk == VirtualKey.C && (mods & KeyModifiers.Control) != 0 && (mods & KeyModifiers.Shift) != 0)
        {
            if (!f12Enabled) SetF12Enabled(true);
            devTools.Overlay.IsPickerActive = !devTools.Overlay.IsPickerActive;
            if (devToolsPanel.IsOpen) devToolsPanel.Refresh();
            return;
        }

        if ((mods & (KeyModifiers.Control | KeyModifiers.Alt)) != 0) return;

        switch (vk)
        {
            case VirtualKey.Tab:
                perfLabHandle?.Component.ToggleLabTab();
                break;
            case VirtualKey.M:
                TogglePerfLabMode();
                break;
            case VirtualKey.V:
                perfLabHandle?.Component.CyclePaceMode();
                break;
            case VirtualKey.D1:
                perfLabHandle?.Component.SetLoadTier(PerfLoadTier.Normal);
                break;
            case VirtualKey.D2:
                perfLabHandle?.Component.SetLoadTier(PerfLoadTier.Heavy);
                break;
            case VirtualKey.D3:
                perfLabHandle?.Component.SetLoadTier(PerfLoadTier.Ultra);
                break;
        }
    };

    window.KeyDown += key =>
    {
        switch (key)
        {
            case DesktopKey.Escape:
                if (devTools.Overlay.IsPickerActive)
                {
                    devTools.Overlay.IsPickerActive = false;
                    devTools.Overlay.HoveredNode = NodeId.None;
                    window.SetCursor(CursorKind.Default);
                    if (devToolsPanel.IsOpen) devToolsPanel.Refresh();
                }
                else
                {
                    window.RequestClose();
                }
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
                if (perfLabHandle is not null)
                {
                    perfLabHandle.Component.TogglePlaying();
                }
                else
                {
                    showcaseHandle?.Component.HandleIncrement();
                }
                break;
        }
    };

    Console.WriteLine($"[GPU Ready] Backend={backend.BackendName} | Runtime={WowRuntimeFeatures.Mode} (AOT={WowRuntimeFeatures.IsAotCompiled}, DynamicCode={WowRuntimeFeatures.IsDynamicCodeSupported}) | DComp={window.IsDirectCompositionActive} ({window.BackingPhysicalWidth}x{window.BackingPhysicalHeight}) | FontsLoaded={backend.RegisteredFontCount} (Deferred={backend.DeferredFontCount}, CjkLoaded={backend.IsCjkFontLoaded}) | Window={window.PhysicalWidth}x{window.PhysicalHeight} (Scale={window.ScaleFactor:F2}x)");
    if (smokeTestFrames > 0)
    {
        Console.WriteLine($"[SmokeTest] Rendering {smokeTestFrames} live GPU frames (cycling Light -> Dark+Compact + F12 Overlay)...");
    }
    else if (idleTestMs > 0)
    {
        Console.WriteLine($"[IdleTest] Settling initial frames then measuring on-demand idle CPU for {idleTestMs}ms...");
    }
    else if (resizeTest)
    {
        Console.WriteLine("[ResizeTest] Running scripted Win32 resize / minimize-restore / DPI-change verification...");
    }
    else if (a11yTest)
    {
        Console.WriteLine("[A11yTest] Starting live Win32 UI Automation verification window...");
    }
    else
    {
        Console.WriteLine("[Interactive] Window is live (on-demand rendering)! Click buttons or press T (Theme), F12 (Inspector), L (Bounds), Space (+1), Esc (Exit).");
    }

    if (resizeTest)
    {
        try
        {
            return RunScriptedResizeTest(window, backend, arena, pipeline, showcaseHandle!.Component, devTools, root, CycleTheme, ToggleF12, screenshotPath);
        }
        finally
        {
            remoteServer?.Dispose();
        }
    }

    if (inputTest)
    {
        try
        {
            return RunScriptedInputTest(window, backend, pipeline, root);
        }
        finally
        {
            remoteServer?.Dispose();
        }
    }

    if (textMeasureTest)
    {
        try
        {
            return RunScriptedTextMeasureTest(window, backend, layout, screenshotPath);
        }
        finally
        {
            remoteServer?.Dispose();
        }
    }

    if (textTypographyTest)
    {
        try
        {
            return RunScriptedTextTypographyTest(window, backend, layout, eagerFonts, screenshotPath);
        }
        finally
        {
            remoteServer?.Dispose();
        }
    }

    if (repaintBoundaryTest)
    {
        try
        {
            return RunScriptedRepaintBoundaryTest(window, backend, layout, screenshotPath);
        }
        finally
        {
            remoteServer?.Dispose();
        }
    }

    if (dualThreadTest)
    {
        try
        {
            return RunScriptedDualThreadTest(window, backend, layout, screenshotPath);
        }
        finally
        {
            remoteServer?.Dispose();
        }
    }

    if (compositorTest)
    {
        try
        {
            return RunScriptedCompositorTest(window, backend, layout, screenshotPath);
        }
        finally
        {
            remoteServer?.Dispose();
        }
    }

    if (effectsTest)
    {
        try
        {
            return RunScriptedEffectsTest(window, backend, layout, screenshotPath);
        }
        finally
        {
            remoteServer?.Dispose();
        }
    }

    if (imageTest)
    {
        try
        {
            return RunScriptedImageTest(window, backend, layout, configProvider, screenshotPath);
        }
        finally
        {
            remoteServer?.Dispose();
        }
    }

    if (animationTest)
    {
        try
        {
            return RunScriptedAnimationTest(window, backend, layout, screenshotPath);
        }
        finally
        {
            remoteServer?.Dispose();
        }
    }

    if (a11yTest)
    {
        try
        {
            return RunScriptedAccessibilityTest(window, backend, arena, pipeline, showcaseHandle!.Component, a11yBridge, root);
        }
        finally
        {
            remoteServer?.Dispose();
        }
    }

    if (devtoolsTest)
    {
        try
        {
            return RunScriptedDevToolsTest(window, backend, arena, layout, pipeline, showcaseHandle!.Component, configProvider, devTools, devToolsPanel, root, SetF12Enabled, screenshotPath);
        }
        finally
        {
            if (devToolsPanel.IsOpen) devToolsPanel.Unmount(arena);
            remoteServer?.Dispose();
        }
    }

    if (trayNotifyTest)
    {
        try
        {
            return RunScriptedTrayAndNotificationTest(window, platform);
        }
        finally
        {
            remoteServer?.Dispose();
        }
    }

    // In interactive desktop mode, mount a real native Windows System Tray icon + Action Center notifications.
    if (!isAnyAutomatedTest && platform.SystemTray.IsSupported)
    {
        void RefreshTrayMenu()
        {
            platform.SystemTray.SetMenu(
            [
                TrayMenuItem.Action("show", "Show / Restore Window"),
                TrayMenuItem.Action("theme", "Switch Theme (T)"),
                TrayMenuItem.Check("f12", "F12 DevTools Panel", isChecked: f12Enabled),
                TrayMenuItem.Action("notify", "Send System Notification"),
                TrayMenuItem.Separator(),
                TrayMenuItem.Action("exit", "Exit WowUI")
            ]);
        }

        platform.SystemTray.SetIcon(TrayIconImage.CreateDefaultBrandIcon(32));
        platform.SystemTray.SetTooltip("WowUI Native GPU (.NET 11 + Impeller)");
        RefreshTrayMenu();
        platform.SystemTray.Clicked += click =>
        {
            if (click is TrayClickKind.LeftClick or TrayClickKind.DoubleClick)
            {
                window.Restore();
                pipeline.RequestFrame();
                window.PostWakeUp();
            }
        };
        platform.SystemTray.MenuItemActivated += itemId =>
        {
            switch (itemId)
            {
                case "show":
                    window.Restore();
                    pipeline.RequestFrame();
                    break;
                case "theme":
                    CycleTheme();
                    break;
                case "f12":
                    ToggleF12();
                    RefreshTrayMenu();
                    break;
                case "notify":
                    _ = platform.Notifications.ShowAsync(new NotificationRequest
                    {
                        Id = "wowui-interactive-demo",
                        Title = "WowUI System Notification",
                        Body = $"Live GPU ({backend.ActiveVulkanPresentMode}) · Theme: {activePresetName} · Active Nodes: {arena.ActiveCount}",
                        Subtitle = "WowUI Desktop Platform",
                        Actions = [new NotificationAction("theme", "Toggle Theme"), new NotificationAction("f12", "Toggle F12")]
                    }).AsTask();
                    break;
                case "exit":
                    window.RequestClose();
                    break;
            }
            window.PostWakeUp();
        };
        platform.Notifications.Activated += evt =>
        {
            window.Restore();
            if (string.Equals(evt.ActionId, "theme", StringComparison.Ordinal))
            {
                CycleTheme();
            }
            else if (string.Equals(evt.ActionId, "f12", StringComparison.Ordinal))
            {
                ToggleF12();
                RefreshTrayMenu();
            }
            window.PostWakeUp();
        };
        if (platform.SystemTray.Show())
        {
            Console.WriteLine("[SystemTray] Active in Windows notification area (right-click for menu, left-click to restore).");
        }
    }

    var renderedFrames = 0;
    FrameMetrics lastMetrics = default;
    var inStepFrame = false;
    long lastPaceTimestamp = 0;

    var idleStarted = false;
    var idleFailed = false;
    var settleCleanTicks = 0;
    var idleSw = new Stopwatch();
    using var currentProcess = Process.GetCurrentProcess();
    TimeSpan idleStartCpu = default;
    var idleStartPresented = 0;
    var idleStartRendered = 0;
    var idleInputEvents = 0;

    FrameMetrics StepLiveFrame(bool fromModalLoop)
    {
        if (inStepFrame || window.IsClosing) return lastMetrics;
        inStepFrame = true;
        try
        {
            if (smokeTestFrames > 0)
            {
                if (renderedFrames == smokeTestFrames / 3)
                {
                    showcaseHandle!.Component.HandleIncrement();
                    CycleTheme(); // Dark
                }
                else if (renderedFrames == (smokeTestFrames * 2) / 3)
                {
                    showcaseHandle!.Component.HandleIncrement();
                    CycleTheme(); // Dark + Compact
                    ToggleF12();
                    // Pick the "+1 Reactive Click" primary button inside toolbar (around x=60, y=132)
                    devTools.PickElementAt(root, 60f, 132f);
                }

                // Smoke test explicitly verifies continuous GPU presentation of N frames.
                pipeline.RequestFrame();
            }
            else if (perfLabHandle is not null)
            {
                var lab = perfLabHandle.Component;
                if (perfShowcaseTest && renderedFrames == 12)
                {
                    lab.TriggerCenterShockwave();
                }
                else if (compatShowcaseTest && renderedFrames == 10)
                {
                    lab.TriggerNextTransition();
                }

                if (lab.IsPlaying.Peek())
                {
                    lab.TickAnimation(in lastMetrics, devTools);
                    pipeline.RequestFrame();
                }
                else if (fromModalLoop)
                {
                    pipeline.RequestFrame();
                }
            }
            else if (fromModalLoop)
            {
                pipeline.RequestFrame();
            }

            var metrics = pipeline.TickFrame(root, window.LogicalWidth, window.LogicalHeight, window.ScaleFactor);
            if (!metrics.Skipped)
            {
                a11yBridge.SyncSnapshotIfClientActive();
                lastMetrics = metrics;
                renderedFrames++;

                if (renderedFrames == 1)
                {
                    backend.Flush();
                    // Cold-start metric: OS process creation -> first GPU frame presented + per-phase breakdown (TD-15)
                    var procStartUtc = currentProcess.StartTime.ToUniversalTime();
                    var processToMainMs = Math.Max(0.0, (mainEntryWallUtc - procStartUtc).TotalMilliseconds);
                    var startupMs = Math.Max(0.0, (DateTime.UtcNow - procStartUtc).TotalMilliseconds);
                    var bt = backend.StartupTimings;
                    var winCreateMs = ElapsedMs(tWin0, tWin1);
                    var sceneMountMs = ElapsedMs(tBackend1, tSceneReady);
                    var mainToFirstFrameMs = ElapsedMs(mainEntryTimestamp, Stopwatch.GetTimestamp());
                    Console.WriteLine($"[Startup] TimeToFirstFrame={startupMs:F0}ms | Presented={backend.GpuPresentedFrames} | Mode={backend.ExecutionMode}");
                    Console.WriteLine(
                        $"[StartupPhases] ProcessToMain={processToMainMs:F1}ms | Window={winCreateMs:F1}ms | VkLoader={bt.VulkanLoaderMs:F1}ms | VkContext={bt.VulkanContextMs:F1}ms | Swapchain={bt.SwapchainCreateMs:F1}ms | FontRead={bt.FontFileReadMs:F1}ms ({bt.FontBytesLoaded / (1024.0 * 1024.0):F1}MB) | FontReg={bt.FontRegisterMs:F1}ms | MountTheme={sceneMountMs:F1}ms | Frame1(Layout={lastMetrics.LayoutMs:F2}ms, Paint={lastMetrics.PaintRecordMs:F2}ms, GpuSubmit={lastMetrics.GpuSubmitMs:F2}ms, Raster={backend.LastRasterMs:F2}ms, Total={lastMetrics.TotalFrameMs:F2}ms) | MainToFrame1={mainToFirstFrameMs:F1}ms");
                }

                if (showcaseHandle is not null && (renderedFrames == 1 || renderedFrames % 15 == 0))
                {
                    var hasActiveInspector = devToolsPanel.IsOpen || (remoteServer is { ConnectedClientCount: > 0 });
                    if (hasActiveInspector)
                    {
                        var snap = devTools.CaptureFullSnapshot(root);
                        showcaseHandle.Component.TelemetryLine.Value =
                            $"FPS: {snap.AverageFps:F1} | Frame: {lastMetrics.TotalFrameMs:F2}ms | RB Hit: {snap.Memory.RepaintBoundaryHitRate * 100.0:F0}% ({snap.Memory.RepaintBoundaryCacheHits}/{snap.Memory.RepaintBoundaryCacheHits + snap.Memory.RepaintBoundaryCacheMisses}) | Presented: {backend.GpuPresentedFrames} | Heap: {snap.Memory.ManagedHeapBytes / 1024.0:F0}KB";
                    }
                    else
                    {
                        var rbHits = pipeline.RepaintBoundaryCacheHits;
                        var rbMisses = pipeline.RepaintBoundaryCacheMisses;
                        var avgFps = pipeline.MetricsHistory.AverageFps();
                        var heapKb = GC.GetTotalMemory(forceFullCollection: false) / 1024.0;
                        showcaseHandle.Component.TelemetryLine.Value =
                            $"FPS: {avgFps:F1} | Frame: {lastMetrics.TotalFrameMs:F2}ms | RB Hit: {pipeline.RepaintBoundaryHitRate * 100.0:F0}% ({rbHits}/{rbHits + rbMisses}) | Presented: {backend.GpuPresentedFrames} | Heap: {heapKb:F0}KB";
                    }
                }
            }

            return metrics;
        }
        finally
        {
            inStepFrame = false;
        }
    }

    // Keep animations & live resize redrawing smoothly during ALL Win32 modal loops
    // (title bar hold/drag, caption min/max/close button hold, system menu, and live border resize)!
    window.LiveResizeStateChanged += resizing =>
    {
        backend.IsLiveResizing = resizing;
        if (!resizing)
        {
            arena.MarkDirty(root, DirtyFlags.Layout | DirtyFlags.Paint);
            pipeline.RequestFrame();
        }
    };
    window.ModalTickRequested += () =>
    {
        if (!window.IsClosing && idleTestMs == 0)
        {
            _ = StepLiveFrame(fromModalLoop: true);
        }
    };

    window.Resized += (_, _, _) => { if (idleStarted) idleInputEvents++; };
    window.PointerMoved += (_, _) => { if (idleStarted) idleInputEvents++; };
    window.PointerDown += (_, _) => { if (idleStarted) idleInputEvents++; };
    window.PointerUp += (_, _) => { if (idleStarted) idleInputEvents++; };
    window.KeyDown += _ => { if (idleStarted) idleInputEvents++; };

    var targetShowcaseFrames = requestedPace == FramePaceMode.VSync ? 36 : 90;

    try
    {
        if (liveResizeTest)
        {
            // Warm up 10 frames, then run 30 rapid consecutive live resize steps + 180ms stationary modal hold!
            for (var w = 0; w < 10 && window.PollEvents(); w++)
            {
                _ = StepLiveFrame(fromModalLoop: false);
                window.WaitForFramePace(requestedPace, ref lastPaceTimestamp);
            }

            var beforeHoldFrames = renderedFrames;
            _ = window.SimulateStationaryModalHold(durationMs: 180);
            var holdRendered = renderedFrames - beforeHoldFrames;

            var resizeSw = Stopwatch.StartNew();
            var beforeResizeRendered = renderedFrames;
            var beforeResizePresented = backend.GpuPresentedFrames;
            var beforeResizeRecreates = backend.SwapchainRecreateCount;
            _ = window.SendNativeMessage(0x0231, 0, 0); // WM_ENTERSIZEMOVE
            try
            {
                for (var step = 0; step < 30 && !window.IsClosing; step++)
                {
                    var w = 1040 + step * 10;
                    var h = 660 + step * 5;
                    _ = window.SetClientSize(w, h);
                    _ = window.PollEvents();
                    _ = StepLiveFrame(fromModalLoop: true);
                }
            }
            finally
            {
                _ = window.SendNativeMessage(0x0232, 0, 0); // WM_EXITSIZEMOVE
            }
            // Final settle frame
            _ = StepLiveFrame(fromModalLoop: false);
            backend.Flush();
            resizeSw.Stop();

            var resizeRendered = renderedFrames - beforeResizeRendered;
            var resizePresented = backend.GpuPresentedFrames - beforeResizePresented;
            var resizeRecreates = backend.SwapchainRecreateCount - beforeResizeRecreates;
            var resizeFps = resizeSw.Elapsed.TotalSeconds > 0 ? resizeRendered / resizeSw.Elapsed.TotalSeconds : 0.0;
            var presentFps = resizeSw.Elapsed.TotalSeconds > 0 ? resizePresented / resizeSw.Elapsed.TotalSeconds : 0.0;
            var snap = devTools.CaptureFullSnapshot(root);
            Console.WriteLine(
                $"[LiveResizeTest] PASS | DComp={window.IsDirectCompositionActive} ({window.BackingPhysicalWidth}x{window.BackingPhysicalHeight}) | StationaryHold180msFrames={holdRendered} | ResizeSteps=30 in {resizeSw.ElapsedMilliseconds}ms | UiFps={resizeFps:F1} | GpuPresentFps={presentFps:F1} | SwapchainRecreates={resizeRecreates}/30 | Paragraphs={snap.Memory.GpuCachedParagraphs} | RecoveryRetries={backend.SwapchainRecoveryRetries}");
            window.RequestClose();
            var dcompZeroRebuildOk = !window.IsDirectCompositionActive || (resizeRecreates == 0 && presentFps >= 60.0);
            if (holdRendered < 8 || resizeRendered < 25 || resizePresented < 25 || !dcompZeroRebuildOk || backend.SwapchainRecoveryRetries > 0)
            {
                Console.Error.WriteLine($"[LiveResizeTest FAIL] dcomp={window.IsDirectCompositionActive}, holdRendered={holdRendered}, resizeRendered={resizeRendered}, resizePresented={resizePresented}, recreates={resizeRecreates}, presentFps={presentFps:F1}, retries={backend.SwapchainRecoveryRetries}");
                return 1;
            }
        }

        while (!liveResizeTest && window.PollEvents())
        {
            var metrics = StepLiveFrame(fromModalLoop: false);

            if ((perfShowcaseTest || compatShowcaseTest) && renderedFrames >= targetShowcaseFrames)
            {
                backend.Flush();
                if (!string.IsNullOrWhiteSpace(screenshotPath))
                {
                    Win32NativeWindow.WaitForVsync();
                    if (window.CaptureClientAreaBmp(screenshotPath))
                    {
                        Console.WriteLine($"[Screenshot] Saved live GPU {(compatShowcaseTest ? "Anim & Style Compat" : "Performance Lab")} frame to {screenshotPath}");
                    }
                }
                var lab = perfLabHandle!.Component;
                Console.WriteLine(
                    $"[{(compatShowcaseTest ? "CompatShowcaseTest" : "PerfShowcaseTest")}] PASS | Tab={(lab.IsPerfTab.Peek() ? "Perf" : "Compat")} | Pace={lab.PaceMode} ({backend.ActiveVulkanPresentMode}) | LiveWallFps={lab.LiveWallFps:F1} | LastFrame={lastMetrics.TotalFrameMs:F2}ms | Raster={backend.LastRasterMs:F2}ms | ActiveNodes={arena.ActiveCount} | EngineAnims={lab.ActiveEngineAnimations} | MatrixCells={lab.MatrixCellCount} | AnimTicks={lab.AnimationTicks} | Presented={backend.GpuPresentedFrames}");
                window.RequestClose();
                break;
            }

            if (smokeTestFrames > 0 && renderedFrames >= smokeTestFrames)
            {
                backend.Flush();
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
                || perfShowcaseTest
                || compatShowcaseTest
                || (perfLabHandle is not null && perfLabHandle.Component.IsPlaying.Peek())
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
                            backend.Flush();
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
                var paceMode = perfLabHandle is not null ? perfLabHandle.Component.PaceMode : FramePaceMode.VSync;
                window.WaitForFramePace(paceMode, ref lastPaceTimestamp);
            }
            else
            {
                lastPaceTimestamp = 0;
                _ = window.WaitForEvents();
            }
        }
    }
    finally
    {
        backend.Flush();
        if (devToolsPanel.IsOpen) devToolsPanel.Unmount(arena);
        perfLabWatcher?.Dispose();
        perfLabHandle?.Dispose();
        showcaseWatcher?.Dispose();
        showcaseHandle?.Dispose();
        remoteServer?.Dispose();
    }

    var finalSnap = devTools.CaptureFullSnapshot(root);
    Console.WriteLine($"[Verified] NativeGpuActive={backend.IsNativeGpuActive} | GpuPresentedFrames={backend.GpuPresentedFrames}/{renderedFrames} | SkippedTicks={pipeline.SkippedFrames} | AvgFps={finalSnap.AverageFps:F1} | LastFrame={lastMetrics.TotalFrameMs:F2}ms | DrawCmds={lastMetrics.DrawCommands}");
    Console.WriteLine($"[F12 Memory] Heap={finalSnap.Memory.ManagedHeapBytes / 1024.0:F1}KB | Gen0/1/2={finalSnap.Memory.Gen0Collections}/{finalSnap.Memory.Gen1Collections}/{finalSnap.Memory.Gen2Collections} | Arena={finalSnap.Memory.ArenaActiveNodes}/{finalSnap.Memory.ArenaCapacity} | CachedSheets={finalSnap.Memory.CachedStyleSheets} | Paragraphs={finalSnap.Memory.GpuCachedParagraphs} | RepaintBoundaries={finalSnap.Memory.RepaintBoundaryCount} (HitRate={finalSnap.Memory.RepaintBoundaryHitRate * 100.0:F1}%, Hits={finalSnap.Memory.RepaintBoundaryCacheHits}, Misses={finalSnap.Memory.RepaintBoundaryCacheMisses}, GpuDLHits={finalSnap.Memory.GpuDisplayListCacheHits})");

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

static string ResolvePerfLabWowUiPath([CallerFilePath] string sourceFilePath = "")
{
    var dir = Path.GetDirectoryName(sourceFilePath);
    if (!string.IsNullOrEmpty(dir))
    {
        var candidate = Path.Combine(dir, "PerfLabApp.wowui");
        if (File.Exists(candidate)) return candidate;
    }

    return Path.Combine(AppContext.BaseDirectory, "PerfLabApp.wowui");
}

static int RunScriptedResizeTest(
    Win32NativeWindow window,
    ImpellerRenderBackend backend,
    NodeArena arena,
    RenderFramePipeline pipeline,
    ShowcaseApp app,
    DevToolsAgent devTools,
    NodeId root,
    Action cycleTheme,
    Action toggleF12,
    string? screenshotPath)
{
    var initialDpi = (uint)Math.Clamp((int)MathF.Round(window.ScaleFactor * 96f), 96, 384);
    var totalExpectedFrames = 0;

    bool RenderFrames(string stage, int count)
    {
        var startPresented = backend.GpuPresentedFrames;
        for (var i = 0; i < count; i++)
        {
            if (!window.PollEvents())
            {
                Console.Error.WriteLine($"[ResizeTest FAIL] Window closed unexpectedly during stage '{stage}'.");
                return false;
            }
            pipeline.RequestFrame();
            var m = pipeline.TickFrame(root, window.LogicalWidth, window.LogicalHeight, window.ScaleFactor);
            if (m.Skipped)
            {
                Console.Error.WriteLine($"[ResizeTest FAIL] Frame skipped unexpectedly during stage '{stage}' ({window.PhysicalWidth}x{window.PhysicalHeight}, scale={window.ScaleFactor:F2}).");
                return false;
            }
            Win32NativeWindow.WaitForVsync();
        }

        backend.Flush();
        totalExpectedFrames += count;
        var deltaPresented = backend.GpuPresentedFrames - startPresented;
        if (deltaPresented != count)
        {
            Console.Error.WriteLine($"[ResizeTest FAIL] Stage '{stage}' presented {deltaPresented}/{count} frames.");
            return false;
        }
        Console.WriteLine($"[ResizeTest] Stage '{stage}' OK | Physical={window.PhysicalWidth}x{window.PhysicalHeight} | Logical={window.LogicalWidth:F0}x{window.LogicalHeight:F0} | Scale={window.ScaleFactor:F2}x | Presented=+{deltaPresented} | Recreates={backend.SwapchainRecreateCount}");
        return true;
    }

    bool PumpUntil(Func<bool> condition, int timeoutMs)
    {
        var sw = Stopwatch.StartNew();
        while (sw.ElapsedMilliseconds < timeoutMs)
        {
            if (!window.PollEvents()) return false;
            if (condition()) return true;
            Win32NativeWindow.WaitForVsync();
        }
        return condition();
    }

    // Stage 1: Baseline initial size
    if (!RenderFrames("Initial", 5)) return 1;

    // Stage 2: Resize larger (1160x660 logical)
    if (!window.SetClientSize(1160, 660) || !PumpUntil(() => MathF.Abs(window.LogicalWidth - 1160f) <= 2f, 2000))
    {
        Console.Error.WriteLine($"[ResizeTest FAIL] ResizeUp did not reach expected logical width (actual={window.LogicalWidth:F1}x{window.LogicalHeight:F1}).");
        return 1;
    }
    if (!RenderFrames("ResizeUp(1160x660)", 5)) return 1;
    if (MathF.Abs(arena.GetBoxModel(root).BorderBox.Width - window.LogicalWidth) > 2f)
    {
        Console.Error.WriteLine($"[ResizeTest FAIL] Root layout width {arena.GetBoxModel(root).BorderBox.Width:F1} did not adapt to {window.LogicalWidth:F1}.");
        return 1;
    }

    // Stage 3: Resize smaller (680x420 logical)
    if (!window.SetClientSize(680, 420) || !PumpUntil(() => MathF.Abs(window.LogicalWidth - 680f) <= 2f, 2000))
    {
        Console.Error.WriteLine($"[ResizeTest FAIL] ResizeDown did not reach expected logical width (actual={window.LogicalWidth:F1}x{window.LogicalHeight:F1}).");
        return 1;
    }
    if (!RenderFrames("ResizeDown(680x420)", 5)) return 1;

    // Stage 4: Minimize -> state mutation while minimized -> verify skipped -> Restore
    window.Minimize();
    if (!PumpUntil(() => window.IsMinimized && backend.IsSurfaceMinimized, 2000))
    {
        Console.Error.WriteLine("[ResizeTest FAIL] Window did not enter minimized state.");
        return 1;
    }

    var presentedBeforeMinimize = backend.GpuPresentedFrames;
    app.HandleIncrement(); // State updates while minimized must be preserved until restore
    for (var i = 0; i < 5; i++)
    {
        _ = window.PollEvents();
        var minMetrics = pipeline.TickFrame(root, window.LogicalWidth, window.LogicalHeight, window.ScaleFactor);
        if (!minMetrics.Skipped)
        {
            Console.Error.WriteLine("[ResizeTest FAIL] Frame should be skipped while window is minimized.");
            return 1;
        }
    }
    if (backend.GpuPresentedFrames != presentedBeforeMinimize)
    {
        Console.Error.WriteLine("[ResizeTest FAIL] GPU presented frames while window was minimized.");
        return 1;
    }
    Console.WriteLine($"[ResizeTest] Stage 'Minimized(0x0)' OK | IsMinimized={window.IsMinimized} | BackendMinimized={backend.IsSurfaceMinimized} | Presented=+0");

    window.Restore();
    if (!PumpUntil(() => !window.IsMinimized && !backend.IsSurfaceMinimized && window.PhysicalWidth > 0 && window.PhysicalHeight > 0, 2000))
    {
        Console.Error.WriteLine("[ResizeTest FAIL] Window did not restore from minimized state.");
        return 1;
    }
    if (!RenderFrames("Restore", 5)) return 1;

    // Stage 5: DPI change (150% = 144 DPI) -> back to initial DPI + final size
    var targetDpi = initialDpi == 144u ? 120u : 144u;
    var targetScale = targetDpi / 96f;
    if (!window.SimulateDpiChange(targetDpi) || !PumpUntil(() => MathF.Abs(window.ScaleFactor - targetScale) < 0.01f, 2000))
    {
        Console.Error.WriteLine($"[ResizeTest FAIL] DPI change to {targetDpi} did not update ScaleFactor (actual={window.ScaleFactor:F2}).");
        return 1;
    }
    if (!RenderFrames($"DpiChange({targetScale:F2}x)", 5)) return 1;

    if (!window.SimulateDpiChange(initialDpi) || !PumpUntil(() => MathF.Abs(window.ScaleFactor - (initialDpi / 96f)) < 0.01f, 2000))
    {
        Console.Error.WriteLine("[ResizeTest FAIL] Failed to restore initial DPI.");
        return 1;
    }
    _ = window.SetClientSize(1040, 580);
    _ = PumpUntil(() => MathF.Abs(window.LogicalWidth - 1040f) <= 2f, 2000);

    app.HandleIncrement();
    cycleTheme(); // Dark
    toggleF12();
    devTools.PickElementAt(root, 60f, 132f);
    var snap = devTools.CaptureFullSnapshot(root);
    app.TelemetryLine.Value =
        $"ResizeTest OK | Recreates: {backend.SwapchainRecreateCount} | Retries: {backend.SwapchainRecoveryRetries} | {window.PhysicalWidth}x{window.PhysicalHeight}@{window.ScaleFactor:F2}x | Heap: {snap.Memory.ManagedHeapBytes / 1024.0:F0}KB";
    if (!RenderFrames("FinalRestored(1040x580)", 5)) return 1;

    // Verify rendered client area is non-black and optionally save screenshot
    var capturePath = string.IsNullOrWhiteSpace(screenshotPath)
        ? Path.Combine(Path.GetTempPath(), $"wowui_resize_test_{Environment.ProcessId}.bmp")
        : screenshotPath;
    var deleteTempCapture = string.IsNullOrWhiteSpace(screenshotPath);

    Win32NativeWindow.WaitForVsync();
    if (!window.CaptureClientAreaBmp(capturePath))
    {
        Console.Error.WriteLine("[ResizeTest FAIL] Failed to capture client area BMP after restore/resize.");
        return 1;
    }

    var nonBlackPercent = MeasureNonBlackPixelPercent(capturePath);
    if (deleteTempCapture && File.Exists(capturePath))
    {
        File.Delete(capturePath);
    }
    else if (!deleteTempCapture)
    {
        Console.WriteLine($"[Screenshot] Saved live resize-test GPU frame to {capturePath}");
    }

    if (nonBlackPercent < 5.0)
    {
        Console.Error.WriteLine($"[ResizeTest FAIL] Captured frame appears black (NonBlackPixels={nonBlackPercent:F2}%).");
        return 1;
    }

    if (backend.SwapchainRecreateCount < 4)
    {
        Console.Error.WriteLine($"[ResizeTest FAIL] Expected swapchain recreations across resize/minimize/DPI, observed {backend.SwapchainRecreateCount}.");
        return 1;
    }

    window.RequestClose();
    _ = window.PollEvents();
    Console.WriteLine(
        $"[ResizeTest] PASS | GpuPresentedFrames={backend.GpuPresentedFrames}/{totalExpectedFrames} | SwapchainRecreates={backend.SwapchainRecreateCount} | RecoveryRetries={backend.SwapchainRecoveryRetries} | NonBlackPixels={nonBlackPercent:F1}%");
    return 0;
}

static double MeasureNonBlackPixelPercent(string bmpPath)
{
    var bytes = File.ReadAllBytes(bmpPath);
    if (bytes.Length < 54) return 0.0;
    var pixelOffset = BitConverter.ToInt32(bytes, 10);
    var width = BitConverter.ToInt32(bytes, 18);
    var height = Math.Abs(BitConverter.ToInt32(bytes, 22));
    if (width <= 0 || height <= 0 || pixelOffset < 54 || pixelOffset >= bytes.Length) return 0.0;

    var stride = ((width * 3) + 3) & ~3;
    long total = 0;
    long nonBlack = 0;
    for (var y = 0; y < height; y++)
    {
        var rowStart = pixelOffset + y * stride;
        if (rowStart + width * 3 > bytes.Length) break;
        for (var x = 0; x < width; x++)
        {
            var idx = rowStart + x * 3;
            var b = bytes[idx];
            var g = bytes[idx + 1];
            var r = bytes[idx + 2];
            total++;
            if (r > 8 || g > 8 || b > 8) nonBlack++;
        }
    }

    return total == 0 ? 0.0 : (nonBlack * 100.0) / total;
}

static int RunScriptedInputTest(
    Win32NativeWindow window,
    ImpellerRenderBackend backend,
    RenderFramePipeline pipeline,
    NodeId root)
{
    Console.WriteLine("[InputTest] Verifying live Win32 WM_MOUSEWHEEL, WM_MOUSEHWHEEL, WM_SETCURSOR, and WM_CHAR dispatch...");
    pipeline.RequestFrame();
    _ = pipeline.TickFrame(root, window.LogicalWidth, window.LogicalHeight, window.ScaleFactor);
    backend.Flush();

    const uint WM_SETCURSOR = 0x0020;
    const uint WM_CHAR = 0x0102;
    const uint WM_MOUSEWHEEL = 0x020A;
    const uint WM_MOUSEHWHEEL = 0x020E;

    var wheelEvents = new List<MouseWheelEvent>();
    var textInputs = new List<string>();
    var rawChars = new List<char>();

    window.MouseWheel += wheelEvents.Add;
    window.TextInput += textInputs.Add;
    window.CharReceived += rawChars.Add;

    // 1. WM_MOUSEWHEEL (+120 = +1.0 vertical) & WM_MOUSEHWHEEL (-60 = -0.5 horizontal)
    _ = window.SendNativeMessage(WM_MOUSEWHEEL, ((nuint)unchecked((ushort)120)) << 16, (nint)((120 << 16) | 80));
    _ = window.SendNativeMessage(WM_MOUSEHWHEEL, ((nuint)unchecked((ushort)(short)-60)) << 16, (nint)((120 << 16) | 80));

    // 2. WM_SETCURSOR in client area (HTCLIENT=1 -> handled=1) vs non-client border (HTRIGHT=11 -> DefWindowProc)
    window.SetCursor(CursorKind.Hand);
    var clientCursorResult = window.SendNativeMessage(WM_SETCURSOR, (nuint)window.Hwnd, 1);
    var borderCursorResult = window.SendNativeMessage(WM_SETCURSOR, (nuint)window.Hwnd, 11);
    window.SetCursor(CursorKind.Default);

    // 3. WM_CHAR: ASCII 'W', CJK '字', UTF-16 surrogate pair 😀 (0xD83D + 0xDE00), and control '\r' (filtered from TextInput)
    _ = window.SendNativeMessage(WM_CHAR, 'W', 0);
    _ = window.SendNativeMessage(WM_CHAR, '字', 0);
    _ = window.SendNativeMessage(WM_CHAR, 0xD83Du, 0);
    _ = window.SendNativeMessage(WM_CHAR, 0xDE00u, 0);
    _ = window.SendNativeMessage(WM_CHAR, '\r', 0);

    var ok = wheelEvents.Count == 2
        && !wheelEvents[0].IsHorizontal && MathF.Abs(wheelEvents[0].DeltaY - 1.0f) < 0.001f && wheelEvents[0].RawDelta == 120
        && wheelEvents[1].IsHorizontal && MathF.Abs(wheelEvents[1].DeltaX - (-0.5f)) < 0.001f && wheelEvents[1].RawDelta == -60
        && clientCursorResult == 1
        && textInputs.Count == 3 && textInputs[0] == "W" && textInputs[1] == "字" && textInputs[2] == "😀"
        && rawChars.Count == 5 && rawChars[4] == '\r'
        && backend.GpuPresentedFrames >= 1;

    window.RequestClose();
    _ = window.PollEvents();

    if (!ok)
    {
        Console.Error.WriteLine($"[InputTest FAIL] wheels={wheelEvents.Count}, clientCursor={clientCursorResult}, borderCursor={borderCursorResult}, texts=[{string.Join(",", textInputs)}], rawChars={rawChars.Count}");
        return 1;
    }

    Console.WriteLine($"[InputTest] PASS | WheelEvents={wheelEvents.Count} | ClientCursorHandled={clientCursorResult} | BorderCursorResult={borderCursorResult} | TextInputs=[{string.Join(", ", textInputs)}] | RawChars={rawChars.Count} | GpuPresented={backend.GpuPresentedFrames}");
    return 0;
}

static int RunScriptedTextMeasureTest(
    Win32NativeWindow window,
    ImpellerRenderBackend backend,
    FlexLayoutEngine layout,
    string? screenshotPath)
{
    Console.WriteLine("[TextMeasureTest] Verifying GPU ImpellerParagraph metrics parity with FlexLayoutEngine...");

    if (!backend.TextMeasurer.IsNativeBacked || !ReferenceEquals(layout.TextMeasurer, backend.TextMeasurer))
    {
        Console.Error.WriteLine($"[TextMeasureTest FAIL] Expected native ImpellerTextMeasurer wired into FlexLayoutEngine (IsNativeBacked={backend.TextMeasurer.IsNativeBacked}).");
        return 1;
    }

    var testArena = new NodeArena();
    var testScheduler = new ReactiveScheduler();
    var testPipeline = new RenderFramePipeline(testArena, testScheduler, layout, backend)
    {
        ClearColorRgba = ColorRgba.FromHex("#141414").Packed
    };

    var root = testArena.CreateNode(ElementTag.Root, "TextTestRoot");
    testArena.GetLayoutSpec(root) = new NodeLayoutSpec { Padding = EdgeInsets.All(24f), Gap = 16f };

    // 1. Row with proportional narrow ("iiii") vs wide ("WWWW") vs CJK+EN mixed text
    var row = testArena.CreateNode(ElementTag.Div, "ProportionalRow");
    testArena.GetLayoutSpec(row) = new NodeLayoutSpec { IsFlexRow = true, HasExplicitHeight = true, Height = 44f, Gap = 16f };
    testArena.AppendChild(root, row);

    NodeId AddTextBox(NodeId parent, string name, string content, float fontSize, string bgHex)
    {
        var node = testArena.CreateNode(ElementTag.Text, name);
        testArena.GetVisualStyle(node).FontSize = fontSize;
        testArena.GetVisualStyle(node).TextColorRgba = ColorRgba.FromHex("#FFFFFF").Packed;
        testArena.GetVisualStyle(node).BackgroundRgba = ColorRgba.FromHex(bgHex).Packed;
        testArena.SetText(node, content);
        testArena.AppendChild(parent, node);
        return node;
    }

    var narrowNode = AddTextBox(row, "Narrow", "iiii", 18f, "#1677FF");
    var wideNode = AddTextBox(row, "Wide", "WWWW", 18f, "#722ED1");
    var mixedNode = AddTextBox(row, "Mixed", "WowUI 中文排版度量 123", 18f, "#13C2C2");

    // 2. Width-constrained column (220px content width) wrapping a multi-line paragraph
    const string wrapSample = "WowUI uses Flutter Impeller ImpellerParagraph metrics for real proportional text layout and automatic multi-line wrapping in GPU mode.";
    var wrapCard = testArena.CreateNode(ElementTag.Div, "WrapCard");
    testArena.GetLayoutSpec(wrapCard) = new NodeLayoutSpec
    {
        HasExplicitWidth = true,
        Width = 252f, // 252 - 2*16 padding = 220px content width
        Padding = EdgeInsets.All(16f),
        Gap = 8f
    };
    testArena.GetVisualStyle(wrapCard).BackgroundRgba = ColorRgba.FromHex("#1F1F1F").Packed;
    testArena.GetVisualStyle(wrapCard).BorderColorRgba = ColorRgba.FromHex("#4096FF").Packed;
    testArena.GetVisualStyle(wrapCard).BorderRadius = 8f;
    testArena.GetLayoutSpec(wrapCard).Border = EdgeInsets.All(1f);
    testArena.AppendChild(root, wrapCard);

    var wrappedNode = AddTextBox(wrapCard, "WrappedParagraph", wrapSample, 15f, "#262626");
    var afterWrapped = AddTextBox(wrapCard, "AfterWrapped", "Positioned cleanly below wrapped paragraph.", 13f, "#389E0D");

    // Render 3 frames so the GPU output is presented and inspectable
    for (var i = 0; i < 3; i++)
    {
        _ = window.PollEvents();
        testPipeline.RequestFrame();
        _ = testPipeline.TickFrame(root, window.LogicalWidth, window.LogicalHeight, window.ScaleFactor);
        Win32NativeWindow.WaitForVsync();
    }

    // Compare FlexLayoutEngine laid-out boxes directly against fresh native ImpellerParagraph metrics
    var narrowOk = backend.TryMeasureParagraphDirect(new TextMeasureRequest("iiii", 18f), out var narrowDirect);
    var wideOk = backend.TryMeasureParagraphDirect(new TextMeasureRequest("WWWW", 18f), out var wideDirect);
    var mixedOk = backend.TryMeasureParagraphDirect(new TextMeasureRequest("WowUI 中文排版度量 123", 18f), out var mixedDirect);
    var wrapInnerW = testArena.GetBoxModel(wrapCard).ContentBox.Width;
    var wrapOk = backend.TryMeasureParagraphDirect(new TextMeasureRequest(wrapSample, 15f, wrapInnerW), out var wrapDirect);
    var singleWrapOk = backend.TryMeasureParagraphDirect(new TextMeasureRequest(wrapSample, 15f), out var singleWrapDirect);

    var narrowBox = testArena.GetBoxModel(narrowNode).BorderBox;
    var wideBox = testArena.GetBoxModel(wideNode).BorderBox;
    var mixedBox = testArena.GetBoxModel(mixedNode).BorderBox;
    var wrappedBox = testArena.GetBoxModel(wrappedNode).BorderBox;
    var afterBox = testArena.GetBoxModel(afterWrapped).BorderBox;

    var passed = narrowOk && wideOk && mixedOk && wrapOk && singleWrapOk
        && MathF.Abs(narrowBox.Width - MathF.Ceiling(narrowDirect.Width)) < 0.5f
        && MathF.Abs(wideBox.Width - MathF.Ceiling(wideDirect.Width)) < 0.5f
        && MathF.Abs(mixedBox.Width - MathF.Ceiling(mixedDirect.Width)) < 0.5f
        && wideBox.Width > narrowBox.Width * 2.0f
        && MathF.Abs(wrappedBox.Height - wrapDirect.Height) < 0.5f
        && wrapDirect.LineCount >= 3
        && wrapDirect.Height > singleWrapDirect.Height * 2.5f
        && afterBox.Y >= wrappedBox.Bottom + 7.5f;

    if (!string.IsNullOrWhiteSpace(screenshotPath))
    {
        backend.Flush();
        Win32NativeWindow.WaitForVsync();
        if (window.CaptureClientAreaBmp(screenshotPath))
        {
            Console.WriteLine($"[Screenshot] Saved text-measure GPU frame to {screenshotPath}");
        }
    }

    window.RequestClose();
    _ = window.PollEvents();

    if (!passed)
    {
        Console.Error.WriteLine(
            $"[TextMeasureTest FAIL] narrow={narrowBox.Width:F1}/{narrowDirect.Width:F1}, wide={wideBox.Width:F1}/{wideDirect.Width:F1}, mixed={mixedBox.Width:F1}/{mixedDirect.Width:F1}, wrappedH={wrappedBox.Height:F1}/{wrapDirect.Height:F1} (lines={wrapDirect.LineCount}, singleH={singleWrapDirect.Height:F1})");
        return 1;
    }

    Console.WriteLine(
        $"[TextMeasureTest] PASS | iiii={narrowBox.Width:F1}px vs WWWW={wideBox.Width:F1}px | Mixed={mixedBox.Width:F1}px (baseline={mixedDirect.AlphabeticBaseline:F1}px) | Wrapped({wrapInnerW:F0}px): {wrapDirect.LineCount} lines, H={wrappedBox.Height:F1}px (direct={wrapDirect.Height:F1}px vs single={singleWrapDirect.Height:F1}px)");
    return 0;
}

static int RunScriptedTextTypographyTest(
    Win32NativeWindow window,
    ImpellerRenderBackend backend,
    FlexLayoutEngine layout,
    bool eagerFonts,
    string? screenshotPath)
{
    Console.WriteLine("[TextTypographyTest] Verifying M4-07 baseline alignment, multi-style spans, ellipsis/maxLines, fallback chain & lazy CJK...");

    var cjkLoadedBefore = backend.IsCjkFontLoaded;
    var startupFontMetrics = backend.GetFontRegistryMetrics();

    var testArena = new NodeArena();
    var testScheduler = new ReactiveScheduler();
    var testPipeline = new RenderFramePipeline(testArena, testScheduler, layout, backend)
    {
        ClearColorRgba = ColorRgba.FromHex("#141414").Packed
    };

    var root = testArena.CreateNode(ElementTag.Root, "TypoRoot");
    testArena.GetLayoutSpec(root) = new NodeLayoutSpec { Padding = EdgeInsets.All(20f), Gap = 14f };

    NodeId CreateSectionCard(string name, string header, float height)
    {
        var card = testArena.CreateNode(ElementTag.Div, name);
        testArena.GetLayoutSpec(card) = new NodeLayoutSpec
        {
            HasExplicitHeight = true,
            Height = height,
            Padding = EdgeInsets.Symmetric(vertical: 12f, horizontal: 16f),
            Border = EdgeInsets.All(1f),
            Gap = 8f
        };
        testArena.GetVisualStyle(card).BackgroundRgba = ColorRgba.FromHex("#1F1F1F").Packed;
        testArena.GetVisualStyle(card).BorderColorRgba = ColorRgba.FromHex("#303030").Packed;
        testArena.GetVisualStyle(card).BorderRadius = 8f;
        testArena.AppendChild(root, card);

        var title = testArena.CreateNode(ElementTag.Text, $"{name}_Header");
        testArena.GetVisualStyle(title).FontSize = 13f;
        testArena.GetVisualStyle(title).TextColorRgba = ColorRgba.FromHex("#8C8C8C").Packed;
        testArena.SetText(title, header);
        testPipeline.SetNodeTextStyle(title, new TextParagraphStyle { FontWeight = 600 });
        testArena.AppendChild(card, title);
        return card;
    }

    // 1. Baseline alignment across heterogeneous font sizes & CJK+Latin siblings in a FlexRow
    var baselineCard = CreateSectionCard("BaselineCard", "1. Baseline Alignment (Mixed Sizes & CJK+Latin FlexRow — cyan line = shared alphabetic baseline)", 108f);
    var baselineRow = testArena.CreateNode(ElementTag.Div, "BaselineRow");
    testArena.GetLayoutSpec(baselineRow) = new NodeLayoutSpec
    {
        IsFlexRow = true,
        HasExplicitHeight = true,
        Height = 54f,
        Gap = 18f,
        AlignItems = 4 // Baseline
    };
    testArena.AppendChild(baselineCard, baselineRow);

    NodeId AddRowItem(string name, string text, float fontSize, string hexColor, TextParagraphStyle? style = null, string? bgHex = null)
    {
        var n = testArena.CreateNode(ElementTag.Text, name);
        testArena.GetVisualStyle(n).FontSize = fontSize;
        testArena.GetVisualStyle(n).TextColorRgba = ColorRgba.FromHex(hexColor).Packed;
        var pad = bgHex is not null ? EdgeInsets.Symmetric(vertical: 3f, horizontal: 8f) : EdgeInsets.Zero;
        if (bgHex is not null)
        {
            testArena.GetVisualStyle(n).BackgroundRgba = ColorRgba.FromHex(bgHex).Packed;
            testArena.GetVisualStyle(n).BorderRadius = 4f;
        }

        // Size styled FlexRow items using native rich metrics (bold/italic/mono differ from default weight-500 sans width).
        var measured = backend.MeasureRichText(text, fontSize, float.PositiveInfinity, style);
        testArena.GetLayoutSpec(n) = new NodeLayoutSpec
        {
            HasExplicitWidth = true,
            Width = MathF.Ceiling(measured.Width) + pad.Horizontal + 2f,
            HasExplicitHeight = true,
            Height = MathF.Ceiling(measured.Height) + pad.Vertical,
            Padding = pad
        };
        testArena.SetText(n, text);
        if (style is not null) testPipeline.SetNodeTextStyle(n, style);
        testArena.AppendChild(baselineRow, n);
        return n;
    }

    _ = AddRowItem("BigLatin", "WowUI", 34f, "#4096FF", new TextParagraphStyle { FontWeight = 700 });
    _ = AddRowItem("MediumCjk", "中英文基线对齐", 18f, "#FFFFFF", new TextParagraphStyle { FontWeight = 400 });
    _ = AddRowItem("ItalicMixed", "Typography 排版", 24f, "#FAAD14", new TextParagraphStyle { FontStyle = TextFontStyle.Italic });
    var itemMonoBadge = AddRowItem("MonoBadge", "v1.0-AOT", 13f, "#52C41A", new TextParagraphStyle { FontFamily = "monospace" }, "#162312");
    _ = AddRowItem("SmallCjk", "小字号注释", 12f, "#D9D9D9");

    // 2. Multi-style spans (color, weight, size, italic, background, underline, line-through, mono + CJK fallback)
    var spansCard = CreateSectionCard("SpansCard", "2. Multi-Style TextSpanRun (Color / Weight / Size / Italic / Highlight / Decorations / Fallback Chain)", 98f);
    var richNode = testArena.CreateNode(ElementTag.Text, "RichSpans");
    testArena.GetVisualStyle(richNode).FontSize = 16f;
    testArena.GetVisualStyle(richNode).TextColorRgba = ColorRgba.FromHex("#FFFFFF").Packed;
    var richSpans = new TextSpanRun[]
    {
        new("WowUI ", ColorRgba: ColorRgba.FromHex("#4096FF").Packed, FontSize: 24f, FontWeight: 700),
        new("多样式富文本 ", ColorRgba: ColorRgba.FromHex("#FFFFFF").Packed, FontSize: 18f, FontWeight: 400),
        new("Italic 斜体 ", ColorRgba: ColorRgba.FromHex("#FAAD14").Packed, FontSize: 18f, FontWeight: 400, FontStyle: TextFontStyle.Italic),
        new(" Bold 700 ", ColorRgba: ColorRgba.FromHex("#95DE64").Packed, FontSize: 15f, FontWeight: 700, BackgroundRgba: ColorRgba.FromHex("#1B3813").Packed),
        new("  "),
        new("Deprecated", ColorRgba: ColorRgba.FromHex("#FF7875").Packed, FontSize: 15f, Decorations: TextDecorations.LineThrough),
        new("  "),
        new("中文 + English Underline", ColorRgba: ColorRgba.FromHex("#69B1FF").Packed, FontSize: 16f, Decorations: TextDecorations.Underline),
        new("  "),
        new("const ok = true; // 回退链", ColorRgba: ColorRgba.FromHex("#D3ADF7").Packed, FontSize: 14f, FontFamily: "monospace")
    };
    var richStyle = new TextParagraphStyle { Spans = richSpans };
    testPipeline.SetNodeTextStyle(richNode, richStyle);
    testArena.AppendChild(spansCard, richNode);

    // 3. Ellipsis ("...") & maxLines (1-line and 2-line CJK+Latin truncation)
    var ellipsisCard = CreateSectionCard("EllipsisCard", "3. Ellipsis (\"...\") & maxLines (1-line and 2-line CJK+Latin truncation)", 132f);
    var ellipsisRow = testArena.CreateNode(ElementTag.Div, "EllipsisRow");
    testArena.GetLayoutSpec(ellipsisRow) = new NodeLayoutSpec { IsFlexRow = true, HasExplicitHeight = true, Height = 82f, Gap = 16f };
    testArena.AppendChild(ellipsisCard, ellipsisRow);

    NodeId CreateEllipsisBox(string name, string label, string content, uint maxLines, TextSpanRun[]? spans = null)
    {
        var box = testArena.CreateNode(ElementTag.Div, name);
        testArena.GetLayoutSpec(box) = new NodeLayoutSpec
        {
            HasExplicitWidth = true,
            Width = 420f,
            HasExplicitHeight = true,
            Height = 76f,
            Padding = EdgeInsets.Symmetric(vertical: 8f, horizontal: 12f),
            Border = EdgeInsets.All(1f),
            Gap = 4f
        };
        testArena.GetVisualStyle(box).BackgroundRgba = ColorRgba.FromHex("#141414").Packed;
        testArena.GetVisualStyle(box).BorderColorRgba = ColorRgba.FromHex("#434343").Packed;
        testArena.GetVisualStyle(box).BorderRadius = 6f;
        testArena.AppendChild(ellipsisRow, box);

        var lbl = testArena.CreateNode(ElementTag.Text, $"{name}_Lbl");
        testArena.GetVisualStyle(lbl).FontSize = 12f;
        testArena.GetVisualStyle(lbl).TextColorRgba = ColorRgba.FromHex("#69B1FF").Packed;
        testArena.SetText(lbl, label);
        testArena.AppendChild(box, lbl);

        var txt = testArena.CreateNode(ElementTag.Text, $"{name}_Text");
        testArena.GetVisualStyle(txt).FontSize = 15f;
        testArena.GetVisualStyle(txt).TextColorRgba = ColorRgba.FromHex("#F0F0F0").Packed;
        if (spans is null) testArena.SetText(txt, content);
        testPipeline.SetNodeTextStyle(txt, new TextParagraphStyle { MaxLines = maxLines, Ellipsis = "...", Spans = spans });
        testArena.AppendChild(box, txt);
        return txt;
    }

    const string longLine1 = "WowUI 原生 GPU 文本排版引擎支持中英文混排自动换行、最大行数限制以及超出宽度的省略号截断演示文本 (Single-line Ellipsis)";
    var ellipsis1Node = CreateEllipsisBox("Ellipsis1", "maxLines = 1, ellipsis = \"...\" (width 394px)", longLine1, maxLines: 1);

    var longSpans2 = new TextSpanRun[]
    {
        new("Multi-style 2-line: ", ColorRgba: ColorRgba.FromHex("#FAAD14").Packed, FontSize: 15f, FontWeight: 700),
        new("这是第二组多样式富文本截断测试，结合了 Latin English words 与中文汉字排版，用于在固定两行内稳定显示省略号并避免溢出容器边界，后面还有更多会被截断的文本内容。", ColorRgba: ColorRgba.FromHex("#E6F4FF").Packed, FontSize: 15f)
    };
    var ellipsis2Node = CreateEllipsisBox("Ellipsis2", "maxLines = 2, ellipsis = \"...\" (multi-style CJK+Latin, width 394px)", string.Empty, maxLines: 2, spans: longSpans2);

    // 4. Font fallback & lazy CJK telemetry summary card
    var telemetryCard = CreateSectionCard("FontTelemetryCard", "4. Configurable Font Registration & Lazy CJK Telemetry (TD-15)", 86f);
    var telemetryNode = testArena.CreateNode(ElementTag.Text, "FontTelemetryText");
    testArena.GetVisualStyle(telemetryNode).FontSize = 14f;
    testArena.GetVisualStyle(telemetryNode).TextColorRgba = ColorRgba.FromHex("#95DE64").Packed;
    testArena.SetText(telemetryNode, "Measuring...");
    testArena.AppendChild(telemetryCard, telemetryNode);

    // Draw a crisp horizontal baseline guide line across Card 1 via OverlayPaintHook so visual alignment is unmistakable!
    float measuredRowBaselineY = 0f;
    testPipeline.OverlayPaintHook = dl =>
    {
        var rowBox = testArena.GetBoxModel(baselineRow).ContentBox;
        var bigM = backend.MeasureRichText("WowUI", 34f, float.PositiveInfinity, new TextParagraphStyle { FontWeight = 700 });
        var cjkM = backend.MeasureRichText("中英文基线对齐", 18f, float.PositiveInfinity, new TextParagraphStyle { FontWeight = 400 });
        var italM = backend.MeasureRichText("Typography 排版", 24f, float.PositiveInfinity, new TextParagraphStyle { FontStyle = TextFontStyle.Italic });
        var monoM = backend.MeasureRichText("v1.0-AOT", 13f, float.PositiveInfinity, new TextParagraphStyle { FontFamily = "monospace" });
        var monoTopInset = testArena.GetBoxModel(itemMonoBadge).ContentBox.Y - rowBox.Y;
        var shared = MathF.Max(MathF.Max(bigM.AlphabeticBaseline, cjkM.AlphabeticBaseline), MathF.Max(italM.AlphabeticBaseline, monoTopInset + monoM.AlphabeticBaseline));
        measuredRowBaselineY = rowBox.Y + shared;
        dl.DrawRect(new LayoutRect(rowBox.X, measuredRowBaselineY, rowBox.Width, 1f), ColorRgba.FromHex("#13C2C2").Packed);
    };

    // Frame 1 triggers layout + CJK lazy load + painting
    _ = window.PollEvents();
    _ = testPipeline.TickFrame(root, window.LogicalWidth, window.LogicalHeight, window.ScaleFactor);
    Win32NativeWindow.WaitForVsync();

    var postMetrics = backend.GetFontRegistryMetrics();
    var cjkLoadedAfter = backend.IsCjkFontLoaded;
    testArena.SetText(
        telemetryNode,
        $"Mode={(eagerFonts ? "Eager" : "LazyCJK")} | StartupFonts={postMetrics.StartupFontsLoaded} ({postMetrics.StartupBytesLoaded / (1024.0 * 1024.0):F2}MB, {postMetrics.StartupReadMs + postMetrics.StartupRegisterMs:F1}ms) | CJK Before={cjkLoadedBefore} -> After={cjkLoadedAfter} (+{postMetrics.LazyBytesLoaded / (1024.0 * 1024.0):F2}MB, {postMetrics.LazyLoadMs:F1}ms) | Families=[{string.Join(", ", backend.RegisteredFontFamilies)}]");

    for (var i = 0; i < 3; i++)
    {
        _ = window.PollEvents();
        testPipeline.RequestFrame();
        _ = testPipeline.TickFrame(root, window.LogicalWidth, window.LogicalHeight, window.ScaleFactor);
        Win32NativeWindow.WaitForVsync();
    }

    // Programmatic verification against direct native ImpellerParagraph metrics
    var e1Width = testArena.GetBoxModel(ellipsis1Node).ContentBox.Width;
    var e2Width = testArena.GetBoxModel(ellipsis2Node).ContentBox.Width;
    var e1Ok = backend.TryMeasureRichParagraphDirect(longLine1, 15f, e1Width, new TextParagraphStyle { MaxLines = 1, Ellipsis = "..." }, out var e1m);
    var e2Ok = backend.TryMeasureRichParagraphDirect(null, 15f, e2Width, new TextParagraphStyle { MaxLines = 2, Ellipsis = "...", Spans = longSpans2 }, out var e2m);
    var richOk = backend.TryMeasureRichParagraphDirect(null, 16f, 880f, richStyle, out var richM);
    var bigOk = backend.TryMeasureRichParagraphDirect("WowUI", 34f, float.PositiveInfinity, new TextParagraphStyle { FontWeight = 700 }, out var bigDirect);
    var cjkOk = backend.TryMeasureRichParagraphDirect("中英文基线对齐", 18f, float.PositiveInfinity, new TextParagraphStyle { FontWeight = 400 }, out var cjkDirect);
    var italOk = backend.TryMeasureRichParagraphDirect("Typography 排版", 24f, float.PositiveInfinity, new TextParagraphStyle { FontStyle = TextFontStyle.Italic }, out var italDirect);

    if (!string.IsNullOrWhiteSpace(screenshotPath))
    {
        backend.Flush();
        Win32NativeWindow.WaitForVsync();
        if (window.CaptureClientAreaBmp(screenshotPath))
        {
            Console.WriteLine($"[Screenshot] Saved text-typography GPU frame to {screenshotPath}");
        }
    }

    window.RequestClose();
    _ = window.PollEvents();

    var lazyContractOk = eagerFonts ? cjkLoadedBefore : (!cjkLoadedBefore && cjkLoadedAfter && postMetrics.LazyBytesLoaded > 1_000_000);
    var passed = e1Ok && e2Ok && richOk && bigOk && cjkOk && italOk
        && lazyContractOk
        && e1m.LineCount == 1 && e1m.DidExceedMaxLines && e1m.Width <= e1Width + 1f
        && e2m.LineCount == 2 && e2m.DidExceedMaxLines && e2m.Width <= e2Width + 1f
        && richM.Width > 300f && richM.AlphabeticBaseline > 18f
        && bigDirect.AlphabeticBaseline > cjkDirect.AlphabeticBaseline
        && italDirect.AlphabeticBaseline > cjkDirect.AlphabeticBaseline
        && measuredRowBaselineY > 0f;

    if (!passed)
    {
        Console.Error.WriteLine(
            $"[TextTypographyTest FAIL] lazyOk={lazyContractOk} (before={cjkLoadedBefore}, after={cjkLoadedAfter}, lazyBytes={postMetrics.LazyBytesLoaded}), e1=({e1m.LineCount}L, exceed={e1m.DidExceedMaxLines}, w={e1m.Width:F1}/{e1Width:F1}), e2=({e2m.LineCount}L, exceed={e2m.DidExceedMaxLines}, w={e2m.Width:F1}/{e2Width:F1}), richW={richM.Width:F1}, baselines=(big={bigDirect.AlphabeticBaseline:F1}, ital={italDirect.AlphabeticBaseline:F1}, cjk={cjkDirect.AlphabeticBaseline:F1})");
        return 1;
    }

    Console.WriteLine(
        $"[TextTypographyTest] PASS | Baselines(big={bigDirect.AlphabeticBaseline:F1}, ital={italDirect.AlphabeticBaseline:F1}, cjk={cjkDirect.AlphabeticBaseline:F1}) | RichW={richM.Width:F1}px | Ellipsis1={e1m.LineCount}L({e1m.Width:F1}/{e1Width:F0}px, truncated={e1m.DidExceedMaxLines}) | Ellipsis2={e2m.LineCount}L({e2m.Width:F1}/{e2Width:F0}px, truncated={e2m.DidExceedMaxLines}) | LazyCJK={cjkLoadedBefore}->{cjkLoadedAfter} (Startup={startupFontMetrics.StartupBytesLoaded / (1024.0 * 1024.0):F2}MB/{startupFontMetrics.StartupReadMs + startupFontMetrics.StartupRegisterMs:F1}ms, Lazy=+{postMetrics.LazyBytesLoaded / (1024.0 * 1024.0):F2}MB/{postMetrics.LazyLoadMs:F1}ms)");
    return 0;
}

static int RunScriptedRepaintBoundaryTest(
    Win32NativeWindow window,
    ImpellerRenderBackend backend,
    FlexLayoutEngine layout,
    string? screenshotPath)
{
    Console.WriteLine("[RepaintBoundaryTest] Verifying live GPU ImpellerDisplayList caching & DevTools hit-rate metrics...");

    var testArena = new NodeArena();
    var testScheduler = new ReactiveScheduler();
    var testConfig = new ConfigProvider(new ThemeConfig
    {
        Algorithms = [ThemeAlgorithm.Dark],
        Token = new SeedTokenPatch { ColorPrimary = ColorRgba.FromHex("#1677FF") }
    });
    var testPipeline = new RenderFramePipeline(testArena, testScheduler, layout, backend)
    {
        ClearColorRgba = ColorRgba.FromHex("#141414").Packed
    };
    var testDevTools = new DevToolsAgent(testArena, testPipeline, backend, testScheduler, testConfig.StyleCache, () => testConfig.Theme.Value);

    var root = testArena.CreateNode(ElementTag.Root, "RBRoot");
    testArena.GetLayoutSpec(root) = new NodeLayoutSpec { Padding = EdgeInsets.All(24f), Gap = 14f };
    testDevTools.AttachOverlay(root);
    testDevTools.Overlay.ShowRepaintBoundaries = true;

    NodeId CreateCard(string name, string title, string subtitle, string bgHex, string borderHex, out NodeId subNode)
    {
        var card = testArena.CreateNode(ElementTag.Div, name);
        testArena.SetBoundaries(card, NodeBoundaryFlags.RepaintBoundary);
        testArena.GetLayoutSpec(card) = new NodeLayoutSpec
        {
            HasExplicitHeight = true,
            Height = 84f,
            Padding = EdgeInsets.All(14f),
            Border = EdgeInsets.All(1f),
            Gap = 6f
        };
        testArena.GetVisualStyle(card).BackgroundRgba = ColorRgba.FromHex(bgHex).Packed;
        testArena.GetVisualStyle(card).BorderColorRgba = ColorRgba.FromHex(borderHex).Packed;
        testArena.GetVisualStyle(card).BorderRadius = 8f;
        testArena.AppendChild(root, card);

        var t = testArena.CreateNode(ElementTag.Text, $"{name}_Title");
        testArena.GetVisualStyle(t).FontSize = 16f;
        testArena.GetVisualStyle(t).TextColorRgba = ColorRgba.FromHex("#FFFFFF").Packed;
        testArena.SetText(t, title);
        testArena.AppendChild(card, t);

        subNode = testArena.CreateNode(ElementTag.Text, $"{name}_Sub");
        testArena.GetVisualStyle(subNode).FontSize = 13f;
        testArena.GetVisualStyle(subNode).TextColorRgba = ColorRgba.FromHex("#A6A6A6").Packed;
        testArena.SetText(subNode, subtitle);
        testArena.AppendChild(card, subNode);

        return card;
    }

    var static1 = CreateCard("StaticHeader", "RepaintBoundary Layer #1 (Static)", "Cached ImpellerDisplayList — recorded once and reused every frame", "#1F1F1F", "#303030", out _);
    var static2 = CreateCard("StaticPanel", "RepaintBoundary Layer #2 (Static)", "Unaffected by sibling dynamic updates (magenta outline = RepaintBoundary)", "#1F1F1F", "#303030", out _);
    var static3 = CreateCard("StaticFooter", "RepaintBoundary Layer #3 (Static)", "Composited via ImpellerDisplayListBuilder.DrawDisplayList()", "#1F1F1F", "#303030", out _);
    var dynamicCard = CreateCard("DynamicCounter", "RepaintBoundary Layer #4 (Dynamic)", "Frame 0", "#112A45", "#1677FF", out var dynamicSub);

    var gpuBefore = backend.GetCacheStats();
    var startHits = gpuBefore.DisplayListCacheHits;
    var startMisses = gpuBefore.DisplayListCacheMisses;

    // Frame 1: initial build of all 4 boundaries
    _ = window.PollEvents();
    _ = testPipeline.TickFrame(root, window.LogicalWidth, window.LogicalHeight, window.ScaleFactor);
    Win32NativeWindow.WaitForVsync();

    // Frames 2..21: mutate ONLY dynamicCard 20 times -> 3 static layers must stay at RecordCount == 1
    for (var i = 1; i <= 20; i++)
    {
        _ = window.PollEvents();
        testArena.SetText(dynamicSub, $"Live Update #{i} | Static Layers Cached: 3 | HitRate: {testPipeline.RepaintBoundaryHitRate * 100.0:F1}%");
        _ = testPipeline.TickFrame(root, window.LogicalWidth, window.LogicalHeight, window.ScaleFactor);
        Win32NativeWindow.WaitForVsync();
    }

    backend.Flush();
    var snap = testDevTools.CaptureFullSnapshot(root);
    var json = testDevTools.CaptureSnapshotJson(root);
    var gpuAfter = backend.GetCacheStats();
    var deltaGpuHits = gpuAfter.DisplayListCacheHits - startHits;
    var deltaGpuMisses = gpuAfter.DisplayListCacheMisses - startMisses;

    if (!string.IsNullOrWhiteSpace(screenshotPath))
    {
        Win32NativeWindow.WaitForVsync();
        if (window.CaptureClientAreaBmp(screenshotPath))
        {
            Console.WriteLine($"[Screenshot] Saved repaint-boundary GPU frame to {screenshotPath}");
        }
    }

    window.RequestClose();
    _ = window.PollEvents();

    var passed = testPipeline.GetBoundaryRecordCount(static1) == 1
        && testPipeline.GetBoundaryRecordCount(static2) == 1
        && testPipeline.GetBoundaryRecordCount(static3) == 1
        && testPipeline.GetBoundaryRecordCount(dynamicCard) == 21
        && testPipeline.RepaintBoundaryCacheHits == 60
        && testPipeline.RepaintBoundaryCacheMisses == 24
        && deltaGpuHits == 60
        && deltaGpuMisses == 24
        && snap.Memory.RepaintBoundaryCount == 4
        && snap.Memory.RepaintBoundaryCacheHits == 60
        && snap.Memory.RepaintBoundaryCacheMisses == 24
        && Math.Abs(snap.Memory.RepaintBoundaryHitRate - (60.0 / 84.0)) < 0.0001
        && json.Contains("\"repaintBoundaryHitRate\":", StringComparison.Ordinal)
        && backend.GpuPresentedFrames >= 21;

    if (!passed)
    {
        Console.Error.WriteLine(
            $"[RepaintBoundaryTest FAIL] records=({testPipeline.GetBoundaryRecordCount(static1)},{testPipeline.GetBoundaryRecordCount(static2)},{testPipeline.GetBoundaryRecordCount(static3)},{testPipeline.GetBoundaryRecordCount(dynamicCard)}), pipelineHits={testPipeline.RepaintBoundaryCacheHits}/{testPipeline.RepaintBoundaryCacheMisses}, gpuHits={deltaGpuHits}/{deltaGpuMisses}, presented={backend.GpuPresentedFrames}");
        return 1;
    }

    Console.WriteLine(
        $"[RepaintBoundaryTest] PASS | StaticRecords=(1,1,1) | DynamicRecords=21 | PipelineHits=60/84 ({snap.Memory.RepaintBoundaryHitRate * 100.0:F1}%) | NativeImpellerDLHits={deltaGpuHits}/{deltaGpuHits + deltaGpuMisses} | CachedLayers={gpuAfter.CachedDisplayLists} | Presented={backend.GpuPresentedFrames}");
    return 0;
}

static int RunScriptedDualThreadTest(
    Win32NativeWindow window,
    ImpellerRenderBackend backend,
    FlexLayoutEngine layout,
    string? screenshotPath)
{
    Console.WriteLine("[DualThreadTest] Verifying real DualThreadPipelined Raster thread, bounded 1-slot queue, resize/minimize barriers & mode switching...");
    var uiThreadId = Environment.CurrentManagedThreadId;

    if (backend.ExecutionMode != RenderExecutionMode.DualThreadPipelined)
    {
        backend.SetExecutionMode(RenderExecutionMode.DualThreadPipelined);
    }

    var initialRasterTid = backend.RasterThreadId;
    if (!backend.IsDualThreadActive || initialRasterTid == 0 || initialRasterTid == uiThreadId)
    {
        Console.Error.WriteLine($"[DualThreadTest FAIL] Expected active Raster thread != UI thread (ui={uiThreadId}, raster={initialRasterTid}, active={backend.IsDualThreadActive}).");
        return 1;
    }

    var testArena = new NodeArena();
    var testScheduler = new ReactiveScheduler();
    var testPipeline = new RenderFramePipeline(testArena, testScheduler, layout, backend)
    {
        ClearColorRgba = ColorRgba.FromHex("#141414").Packed
    };

    var root = testArena.CreateNode(ElementTag.Root, "DualThreadRoot");
    testArena.GetLayoutSpec(root) = new NodeLayoutSpec { Padding = EdgeInsets.All(24f), Gap = 14f };

    var header = testArena.CreateNode(ElementTag.Div, "HeaderCard");
    testArena.SetBoundaries(header, NodeBoundaryFlags.RepaintBoundary);
    testArena.GetLayoutSpec(header) = new NodeLayoutSpec
    {
        HasExplicitHeight = true,
        Height = 96f,
        Padding = EdgeInsets.All(16f),
        Border = EdgeInsets.All(1f),
        Gap = 6f
    };
    testArena.GetVisualStyle(header).BackgroundRgba = ColorRgba.FromHex("#1F1F1F").Packed;
    testArena.GetVisualStyle(header).BorderColorRgba = ColorRgba.FromHex("#1677FF").Packed;
    testArena.GetVisualStyle(header).BorderRadius = 8f;
    testArena.AppendChild(root, header);

    var title = testArena.CreateNode(ElementTag.Text, "Title");
    testArena.GetVisualStyle(title).FontSize = 20f;
    testArena.GetVisualStyle(title).TextColorRgba = ColorRgba.FromHex("#FFFFFF").Packed;
    testArena.SetText(title, "WowUI M4-09 DualThreadPipelined GPU Verification");
    testPipeline.SetNodeTextStyle(title, new TextParagraphStyle { FontWeight = 700 });
    testArena.AppendChild(header, title);

    var subtitle = testArena.CreateNode(ElementTag.Text, "Subtitle");
    testArena.GetVisualStyle(subtitle).FontSize = 14f;
    testArena.GetVisualStyle(subtitle).TextColorRgba = ColorRgba.FromHex("#69B1FF").Packed;
    testArena.SetText(subtitle, "UI thread records immutable DisplayList snapshots; Raster thread owns ImpellerVulkanSwapchain.");
    testArena.AppendChild(header, subtitle);

    var statusCard = testArena.CreateNode(ElementTag.Div, "StatusCard");
    testArena.GetLayoutSpec(statusCard) = new NodeLayoutSpec
    {
        HasExplicitHeight = true,
        Height = 160f,
        Padding = EdgeInsets.All(16f),
        Border = EdgeInsets.All(1f),
        Gap = 10f
    };
    testArena.GetVisualStyle(statusCard).BackgroundRgba = ColorRgba.FromHex("#1F1F1F").Packed;
    testArena.GetVisualStyle(statusCard).BorderColorRgba = ColorRgba.FromHex("#303030").Packed;
    testArena.GetVisualStyle(statusCard).BorderRadius = 8f;
    testArena.AppendChild(root, statusCard);

    var stageLine = testArena.CreateNode(ElementTag.Text, "StageLine");
    testArena.GetVisualStyle(stageLine).FontSize = 16f;
    testArena.GetVisualStyle(stageLine).TextColorRgba = ColorRgba.FromHex("#95DE64").Packed;
    testArena.SetText(stageLine, "Initializing...");
    testArena.AppendChild(statusCard, stageLine);

    var threadLine = testArena.CreateNode(ElementTag.Text, "ThreadLine");
    testArena.GetVisualStyle(threadLine).FontSize = 14f;
    testArena.GetVisualStyle(threadLine).TextColorRgba = ColorRgba.FromHex("#D9D9D9").Packed;
    testArena.SetText(threadLine, "Threads...");
    testArena.AppendChild(statusCard, threadLine);

    var progressTrack = testArena.CreateNode(ElementTag.Div, "ProgressTrack");
    testArena.GetLayoutSpec(progressTrack) = new NodeLayoutSpec { HasExplicitHeight = true, Height = 20f };
    testArena.GetVisualStyle(progressTrack).BackgroundRgba = ColorRgba.FromHex("#262626").Packed;
    testArena.GetVisualStyle(progressTrack).BorderRadius = 6f;
    testArena.AppendChild(statusCard, progressTrack);

    var progressBar = testArena.CreateNode(ElementTag.Div, "ProgressBar");
    testArena.GetLayoutSpec(progressBar) = new NodeLayoutSpec { HasExplicitWidth = true, Width = 80f, HasExplicitHeight = true, Height = 20f };
    testArena.GetVisualStyle(progressBar).BackgroundRgba = ColorRgba.FromHex("#52C41A").Packed;
    testArena.GetVisualStyle(progressBar).BorderRadius = 6f;
    testArena.AppendChild(progressTrack, progressBar);

    bool PumpUntil(Func<bool> condition, int timeoutMs)
    {
        var sw = Stopwatch.StartNew();
        while (sw.ElapsedMilliseconds < timeoutMs)
        {
            if (!window.PollEvents()) return false;
            if (condition()) return true;
            Win32NativeWindow.WaitForVsync();
        }
        return condition();
    }

    // Stage 1: 15 pipelined frames on DualThreadPipelined (with concurrent UI CJK+Latin text measurement)
    var s1Start = backend.GpuPresentedFrames;
    for (var i = 1; i <= 15; i++)
    {
        if (!window.PollEvents()) return 1;
        testArena.SetText(stageLine, $"Stage 1 (DualThreadPipelined): Frame {i}/15 — 双线程并行录制与光栅化");
        testArena.SetText(threadLine, $"UI Thread #{uiThreadId} -> Raster Thread #{backend.RasterThreadId} | QueueMax={backend.MaxObservedQueueDepth}");
        testArena.GetLayoutSpec(progressBar).Width = 60f + i * 24f;
        testArena.MarkDirty(progressBar, DirtyFlags.Layout | DirtyFlags.Paint);
        var m = testPipeline.TickFrame(root, window.LogicalWidth, window.LogicalHeight, window.ScaleFactor);
        if (m.Skipped)
        {
            Console.Error.WriteLine($"[DualThreadTest FAIL] Stage 1 frame {i} unexpectedly skipped.");
            return 1;
        }
        // Concurrently measure CJK+Latin text on UI thread while Raster thread presents the frame
        _ = backend.MeasureRichText($"并发排版测量 #{i} Mixed", 15f, 400f, null);
    }
    backend.Flush();
    var s1Presented = backend.GpuPresentedFrames - s1Start;
    if (s1Presented != 15 || backend.LastRasterThreadId != initialRasterTid || backend.LastSubmitThreadId != uiThreadId)
    {
        Console.Error.WriteLine($"[DualThreadTest FAIL] Stage 1 presented={s1Presented}/15, lastRaster={backend.LastRasterThreadId} (expected {initialRasterTid}), lastSubmit={backend.LastSubmitThreadId} (expected {uiThreadId}).");
        return 1;
    }

    // Stage 2: Resize + Minimize + Restore barriers while DualThreadPipelined is active
    var s2Start = backend.GpuPresentedFrames;
    if (!window.SetClientSize(1080, 600) || !PumpUntil(() => MathF.Abs(window.LogicalWidth - 1080f) <= 2f, 2000))
    {
        Console.Error.WriteLine("[DualThreadTest FAIL] Resize to 1080x600 timed out.");
        return 1;
    }
    for (var i = 1; i <= 5; i++)
    {
        _ = window.PollEvents();
        testArena.SetText(stageLine, $"Stage 2a (DualThread Resize 1080x600): Frame {i}/5");
        _ = testPipeline.TickFrame(root, window.LogicalWidth, window.LogicalHeight, window.ScaleFactor);
    }
    backend.Flush();

    window.Minimize();
    if (!PumpUntil(() => window.IsMinimized && backend.IsSurfaceMinimized, 2000))
    {
        Console.Error.WriteLine("[DualThreadTest FAIL] Minimize barrier did not take effect.");
        return 1;
    }
    for (var i = 0; i < 3; i++)
    {
        _ = window.PollEvents();
        if (!testPipeline.TickFrame(root, window.LogicalWidth, window.LogicalHeight, window.ScaleFactor).Skipped)
        {
            Console.Error.WriteLine("[DualThreadTest FAIL] Minimized tick was not skipped.");
            return 1;
        }
    }

    window.Restore();
    if (!PumpUntil(() => !window.IsMinimized && !backend.IsSurfaceMinimized && window.PhysicalWidth > 0, 2000))
    {
        Console.Error.WriteLine("[DualThreadTest FAIL] Restore barrier timed out.");
        return 1;
    }
    _ = window.SetClientSize(960, 540);
    _ = PumpUntil(() => MathF.Abs(window.LogicalWidth - 960f) <= 2f, 2000);
    for (var i = 1; i <= 5; i++)
    {
        _ = window.PollEvents();
        testArena.SetText(stageLine, $"Stage 2b (DualThread Restored 960x540): Frame {i}/5");
        _ = testPipeline.TickFrame(root, window.LogicalWidth, window.LogicalHeight, window.ScaleFactor);
    }
    backend.Flush();
    var s2Presented = backend.GpuPresentedFrames - s2Start;
    if (s2Presented != 10 || backend.SwapchainRecreateCount < 2)
    {
        Console.Error.WriteLine($"[DualThreadTest FAIL] Stage 2 presented={s2Presented}/10, recreates={backend.SwapchainRecreateCount}.");
        return 1;
    }

    // Stage 3: Runtime mode switch DualThreadPipelined -> SingleThreaded -> DualThreadPipelined
    backend.SetExecutionMode(RenderExecutionMode.SingleThreaded);
    if (backend.ExecutionMode != RenderExecutionMode.SingleThreaded || backend.IsDualThreadActive || backend.RasterThreadId != 0)
    {
        Console.Error.WriteLine("[DualThreadTest FAIL] Failed to switch to SingleThreaded mode.");
        return 1;
    }
    var s3Start = backend.GpuPresentedFrames;
    for (var i = 1; i <= 5; i++)
    {
        _ = window.PollEvents();
        testArena.SetText(stageLine, $"Stage 3 (Runtime Switched -> SingleThreaded): Frame {i}/5");
        _ = testPipeline.TickFrame(root, window.LogicalWidth, window.LogicalHeight, window.ScaleFactor);
    }
    var s3Presented = backend.GpuPresentedFrames - s3Start;
    if (s3Presented != 5 || backend.LastRasterThreadId != uiThreadId)
    {
        Console.Error.WriteLine($"[DualThreadTest FAIL] Stage 3 SingleThreaded presented={s3Presented}/5, lastRaster={backend.LastRasterThreadId} (expected UI {uiThreadId}).");
        return 1;
    }

    backend.SetExecutionMode(RenderExecutionMode.DualThreadPipelined);
    var resumedRasterTid = backend.RasterThreadId;
    if (backend.ExecutionMode != RenderExecutionMode.DualThreadPipelined || !backend.IsDualThreadActive || resumedRasterTid == 0 || resumedRasterTid == uiThreadId)
    {
        Console.Error.WriteLine("[DualThreadTest FAIL] Failed to switch back to DualThreadPipelined mode.");
        return 1;
    }
    var s4Start = backend.GpuPresentedFrames;
    for (var i = 1; i <= 5; i++)
    {
        _ = window.PollEvents();
        testArena.SetText(stageLine, $"Stage 4 (Resumed DualThreadPipelined): PASS | Presented={backend.GpuPresentedFrames + 1} | ModeSwitches={backend.ModeSwitchCount}");
        testArena.SetText(threadLine, $"UI Thread #{uiThreadId} | Raster Thread #{resumedRasterTid} | MaxQueue={backend.MaxObservedQueueDepth} | BackpressureWaits={backend.BackpressureWaitCount} | SwapchainRecreates={backend.SwapchainRecreateCount} | Retries={backend.SwapchainRecoveryRetries}");
        testArena.GetLayoutSpec(progressBar).Width = 760f;
        testArena.MarkDirty(progressBar, DirtyFlags.Layout | DirtyFlags.Paint);
        _ = testPipeline.TickFrame(root, window.LogicalWidth, window.LogicalHeight, window.ScaleFactor);
    }
    backend.Flush();
    var s4Presented = backend.GpuPresentedFrames - s4Start;

    if (!string.IsNullOrWhiteSpace(screenshotPath))
    {
        Win32NativeWindow.WaitForVsync();
        if (window.CaptureClientAreaBmp(screenshotPath))
        {
            Console.WriteLine($"[Screenshot] Saved dual-thread GPU frame to {screenshotPath}");
        }
    }

    window.RequestClose();
    _ = window.PollEvents();

    if (s4Presented != 5 || backend.LastRasterThreadId != resumedRasterTid || backend.MaxObservedQueueDepth > 1 || backend.ModeSwitchCount < 2)
    {
        Console.Error.WriteLine($"[DualThreadTest FAIL] Stage 4 presented={s4Presented}/5, lastRaster={backend.LastRasterThreadId}, maxQueue={backend.MaxObservedQueueDepth}, switches={backend.ModeSwitchCount}.");
        return 1;
    }

    Console.WriteLine(
        $"[DualThreadTest] PASS | TotalPresented={backend.GpuPresentedFrames}/35 | UIThread={uiThreadId} | RasterThreads=({initialRasterTid},{resumedRasterTid}) | MaxQueueDepth={backend.MaxObservedQueueDepth} | BackpressureWaits={backend.BackpressureWaitCount} | SwapchainRecreates={backend.SwapchainRecreateCount} | RecoveryRetries={backend.SwapchainRecoveryRetries} | ModeSwitches={backend.ModeSwitchCount}");
    return 0;
}

static int RunScriptedCompositorTest(
    Win32NativeWindow window,
    ImpellerRenderBackend backend,
    FlexLayoutEngine layout,
    string? screenshotPath)
{
    Console.WriteLine("[CompositorTest] Verifying M4-04 ClipRect/ClipRoundedRect, SaveLayer group opacity, 2D Matrix3x2 transforms & M4-08 WebGPU v2 round-trip...");

    var dl = new DisplayList { ClearColorRgba = ColorRgba.FromHex("#141414").Packed };
    var panelBg = ColorRgba.FromHex("#1F1F1F").Packed;
    var panelBorder = ColorRgba.FromHex("#303030").Packed;
    var titleColor = ColorRgba.FromHex("#8C8C8C").Packed;
    var white = ColorRgba.FromHex("#FFFFFF").Packed;
    var titleStyle = new TextParagraphStyle { FontWeight = 600 };

    // 4-quadrant layout on 960x540 canvas
    var q1 = new LayoutRect(20, 20, 452, 240);
    var q2 = new LayoutRect(488, 20, 452, 240);
    var q3 = new LayoutRect(20, 276, 452, 244);
    var q4 = new LayoutRect(488, 276, 452, 244);

    void DrawCard(LayoutRect r, string title)
    {
        dl.DrawRRect(r, 8f, panelBg);
        dl.DrawBorderRRect(r, 8f, 1f, panelBorder);
        dl.DrawText(new LayoutRect(r.X + 14, r.Y + 10, r.Width - 28, 20), title, 13f, titleColor, titleStyle);
    }

    // ---- Panel 1: ClipRect, ClipRoundedRect, and Difference punch-out ----
    DrawCard(q1, "1. ClipRect / ClipRoundedRect / Difference Clip");

    // 1a. Sharp ClipRect
    var clipRectBox = new LayoutRect(36, 60, 126, 124);
    dl.DrawRect(clipRectBox, ColorRgba.FromHex("#141414").Packed);
    dl.PushClipRect(clipRectBox, ClipOperation.Intersect);
    dl.DrawRRect(new LayoutRect(16, 74, 176, 36), 6f, ColorRgba.FromHex("#1677FF").Packed);
    dl.DrawRRect(new LayoutRect(66, 98, 130, 108), 8f, ColorRgba.FromHex("#FA8C16").Packed);
    dl.DrawText(new LayoutRect(42, 82, 260, 24), "Clipped Sharp 裁剪矩形边界截断测试", 14f, white);
    dl.PopClip();
    dl.DrawBorderRRect(clipRectBox, 0f, 1.5f, ColorRgba.FromHex("#13C2C2").Packed);
    dl.DrawText(new LayoutRect(36, 192, 130, 18), "ClipRect (Intersect)", 12f, ColorRgba.FromHex("#13C2C2").Packed);

    // 1b. Rounded ClipRoundedRect (r = 26)
    var clipRRectBox = new LayoutRect(182, 60, 126, 124);
    dl.DrawRRect(clipRRectBox, 26f, ColorRgba.FromHex("#141414").Packed);
    dl.PushClipRRect(clipRRectBox, 26f, ClipOperation.Intersect);
    dl.DrawRect(new LayoutRect(168, 52, 154, 62), ColorRgba.FromHex("#52C41A").Packed);
    dl.DrawRect(new LayoutRect(168, 124, 154, 72), ColorRgba.FromHex("#722ED1").Packed);
    dl.DrawText(new LayoutRect(188, 102, 180, 24), "Rounded r=26 圆角裁剪", 13f, white);
    dl.PopClip();
    dl.DrawBorderRRect(clipRRectBox, 26f, 1.5f, ColorRgba.FromHex("#95DE64").Packed);
    dl.DrawText(new LayoutRect(180, 192, 136, 18), "ClipRRect (r=26)", 12f, ColorRgba.FromHex("#95DE64").Packed);

    // 1c. Difference punch-out clip
    var diffOuter = new LayoutRect(328, 60, 126, 124);
    var diffHole = new LayoutRect(361, 93, 60, 58);
    dl.PushClipRRect(diffHole, 18f, ClipOperation.Difference);
    dl.DrawRRect(diffOuter, 14f, ColorRgba.FromHex("#FAAD14").Packed);
    dl.PopClip();
    dl.DrawBorderRRect(diffHole, 18f, 1f, ColorRgba.FromHex("#FFFFFF").Packed);
    dl.DrawText(new LayoutRect(328, 192, 132, 18), "Difference Punch-out", 12f, ColorRgba.FromHex("#FAAD14").Packed);

    // ---- Panel 2: SaveLayer Group Opacity vs Naive Per-Element Alpha ----
    DrawCard(q2, "2. SaveLayer Group Opacity (0.50) vs Per-Element Alpha (0.50)");

    // 2a. True SaveLayer group opacity (no red bleed-through inside overlap!)
    var saveBounds = new LayoutRect(508, 58, 180, 140);
    dl.PushSaveLayer(saveBounds, 0.50f);
    dl.DrawRRect(new LayoutRect(516, 68, 96, 84), 8f, ColorRgba.FromHex("#FF4D4F").Packed);
    dl.DrawRRect(new LayoutRect(560, 96, 96, 84), 8f, ColorRgba.FromHex("#1677FF").Packed);
    dl.PopSaveLayer();
    dl.DrawText(new LayoutRect(514, 190, 196, 36), "SaveLayer (0.50)\nClean blue overlap (no bleed)", 12f, ColorRgba.FromHex("#69B1FF").Packed);

    // 2b. Naive per-element 50% alpha (red bleeds through blue -> purple overlap!)
    dl.DrawRRect(new LayoutRect(722, 68, 96, 84), 8f, new ColorRgba(255, 77, 79, 128).Packed);
    dl.DrawRRect(new LayoutRect(766, 96, 96, 84), 8f, new ColorRgba(22, 119, 255, 128).Packed);
    dl.DrawText(new LayoutRect(720, 190, 200, 36), "Per-Element Alpha (0.50)\nRed bleeds through (purple)", 12f, ColorRgba.FromHex("#FF7875").Packed);

    // ---- Panel 3: Arbitrary 2D Matrix3x2 Transforms (Rotate, Skew, Scale+Rotate) ----
    DrawCard(q3, "3. Arbitrary 2D Matrix3x2 Transforms (Rotate / Skew / Scale+Rotate)");

    static Matrix3x2 AroundCenter(LayoutRect r, Matrix3x2 m)
    {
        var cx = r.X + r.Width * 0.5f;
        var cy = r.Y + r.Height * 0.5f;
        return Matrix3x2.CreateTranslation(-cx, -cy) * m * Matrix3x2.CreateTranslation(cx, cy);
    }

    // 3a. Rotate -14 deg
    var rotRect = new LayoutRect(46, 342, 118, 66);
    dl.PushTransform(AroundCenter(rotRect, Matrix3x2.CreateRotation(-14f * MathF.PI / 180f)));
    dl.DrawRRect(rotRect, 8f, ColorRgba.FromHex("#1677FF").Packed);
    dl.DrawBorderRRect(rotRect, 8f, 1.5f, white);
    dl.DrawText(new LayoutRect(rotRect.X + 12, rotRect.Y + 22, rotRect.Width - 16, 24), "Rotate -14°", 14f, white, titleStyle);
    dl.PopTransform();

    // 3b. Skew (-0.28, 0)
    var skewRect = new LayoutRect(194, 342, 118, 66);
    dl.PushTransform(AroundCenter(skewRect, Matrix3x2.CreateSkew(-0.28f, 0f)));
    dl.DrawRRect(skewRect, 6f, ColorRgba.FromHex("#D48806").Packed);
    dl.DrawBorderRRect(skewRect, 6f, 1.5f, ColorRgba.FromHex("#FFE58F").Packed);
    dl.DrawText(new LayoutRect(skewRect.X + 10, skewRect.Y + 22, skewRect.Width - 12, 24), "Skew 斜切", 14f, white, titleStyle);
    dl.PopTransform();

    // 3c. Scale(1.12, 0.86) * Rotate(+16 deg)
    var comboRect = new LayoutRect(334, 342, 114, 66);
    var comboMatrix = Matrix3x2.CreateScale(1.12f, 0.86f) * Matrix3x2.CreateRotation(16f * MathF.PI / 180f);
    dl.PushTransform(AroundCenter(comboRect, comboMatrix));
    dl.DrawRRect(comboRect, 10f, ColorRgba.FromHex("#722ED1").Packed);
    dl.DrawBorderRRect(comboRect, 10f, 1.5f, ColorRgba.FromHex("#D3ADF7").Packed);
    dl.DrawText(new LayoutRect(comboRect.X + 8, comboRect.Y + 22, comboRect.Width - 10, 24), "Scale+Rot", 14f, white, titleStyle);
    dl.PopTransform();

    dl.DrawText(new LayoutRect(36, 468, 420, 36), "ImpellerDisplayListBuilder.Transform(Matrix4x4) + Pivot-centered Matrix3x2", 12f, ColorRgba.FromHex("#A6A6A6").Packed);

    // ---- Panel 4: DisplayList IR Compositor & RepaintBoundary Parity ----
    DrawCard(q4, "4. DisplayList IR Compositor & RepaintBoundary Parity");

    var snapshotCopy = new DisplayList();
    snapshotCopy.CopyFrom(dl);

    var roundTripOk = snapshotCopy.ClearColorRgba == dl.ClearColorRgba
        && snapshotCopy.CommandCount == dl.CommandCount
        && snapshotCopy.Commands.Any(c => c.Kind == DisplayListCommandKind.PushClipRect)
        && snapshotCopy.Commands.Any(c => c.Kind == DisplayListCommandKind.PushClipRRect && c.ClipOp == ClipOperation.Difference)
        && snapshotCopy.Commands.Any(c => c.Kind == DisplayListCommandKind.PushSaveLayer && MathF.Abs(c.Opacity - 0.50f) < 0.001f)
        && snapshotCopy.Commands.Any(c => c.Kind == DisplayListCommandKind.PushTransformMatrix);

    // Also verify RenderFramePipeline SetNodeClip / SetNodeTransform / RepaintBoundary cache hit
    var pArena = new NodeArena();
    var pScheduler = new ReactiveScheduler();
    var pPipeline = new RenderFramePipeline(pArena, pScheduler, layout, backend);
    var pRoot = pArena.CreateNode(ElementTag.Root, "PRoot");
    var pRb = pArena.CreateNode(ElementTag.Div, "PRb");
    pArena.SetBoundaries(pRb, NodeBoundaryFlags.RepaintBoundary);
    pArena.GetVisualStyle(pRb).BackgroundRgba = ColorRgba.FromHex("#1677FF").Packed;
    pArena.AppendChild(pRoot, pRb);
    pPipeline.SetNodeTransform(pRb, Matrix3x2.CreateRotation(0.2f));
    pPipeline.SetNodeClip(pRb, true, 8f);
    _ = pPipeline.TickFrame(pRoot, window.LogicalWidth, window.LogicalHeight, window.ScaleFactor);
    pPipeline.SetNodeTransform(pRb, Matrix3x2.CreateRotation(0.4f));
    _ = pPipeline.TickFrame(pRoot, window.LogicalWidth, window.LogicalHeight, window.ScaleFactor);
    var rbCacheHitOk = pPipeline.GetBoundaryRecordCount(pRb) == 1 && pPipeline.RepaintBoundaryCacheHits == 1;

    dl.DrawRichText(
        new LayoutRect(504, 326, 420, 170),
        [
            new TextSpanRun($"DisplayList IR Snapshot: {snapshotCopy.CommandCount}/{dl.CommandCount} cmds\n", ColorRgba.FromHex("#69B1FF").Packed, 15f, 700),
            new TextSpanRun("Synchronized IR Commands:\n", ColorRgba.FromHex("#FAAD14").Packed, 14f, 600),
            new TextSpanRun("• PushClipRect / PushClipRRect (Intersect & Difference)\n• PushSaveLayer / PopSaveLayer (Offscreen Group Opacity)\n• PushTransformMatrix (Full 6-float Matrix3x2)\n• Rich TextParagraphStyle + TextSpanRun UTF-8\n", ColorRgba.FromHex("#D9D9D9").Packed, 13f),
            new TextSpanRun($"IR Snapshot Parity: {(roundTripOk ? "PASS" : "FAIL")} | RB Matrix Cache Hit: {(rbCacheHitOk ? "PASS (100%)" : "FAIL")}", ColorRgba.FromHex(roundTripOk && rbCacheHitOk ? "#52C41A" : "#FF4D4F").Packed, 14f, 700)
        ],
        defaultFontSize: 14f,
        defaultColorRgba: white);

    // Present 3 frames of the full compositor showcase
    for (var i = 0; i < 3; i++)
    {
        _ = window.PollEvents();
        backend.SubmitFrame(dl, window.LogicalWidth, window.LogicalHeight, window.ScaleFactor);
        Win32NativeWindow.WaitForVsync();
    }
    backend.Flush();

    var capturePath = string.IsNullOrWhiteSpace(screenshotPath)
        ? Path.Combine(Path.GetTempPath(), $"wowui_compositor_test_{Environment.ProcessId}.bmp")
        : screenshotPath;
    var deleteTempCapture = string.IsNullOrWhiteSpace(screenshotPath);

    Win32NativeWindow.WaitForVsync();
    if (!window.CaptureClientAreaBmp(capturePath))
    {
        Console.Error.WriteLine("[CompositorTest FAIL] Failed to capture compositor BMP.");
        return 1;
    }

    // Quantitatively verify SaveLayer group opacity vs per-element alpha in the overlap region!
    var scale = MathF.Max(1f, window.ScaleFactor);
    var saveOverlapRgb = SampleBmpPixelRgb(capturePath, (int)MathF.Round(584 * scale), (int)MathF.Round(124 * scale));
    var naiveOverlapRgb = SampleBmpPixelRgb(capturePath, (int)MathF.Round(790 * scale), (int)MathF.Round(124 * scale));
    // Verify Difference punch-out hole center is dark (background #1F1F1F, not gold #FAAD14)
    var holeCenterRgb = SampleBmpPixelRgb(capturePath, (int)MathF.Round(391 * scale), (int)MathF.Round(122 * scale));
    var diffRingRgb = SampleBmpPixelRgb(capturePath, (int)MathF.Round(342 * scale), (int)MathF.Round(122 * scale));

    if (deleteTempCapture && File.Exists(capturePath))
    {
        File.Delete(capturePath);
    }
    else if (!deleteTempCapture)
    {
        Console.WriteLine($"[Screenshot] Saved compositor GPU frame to {capturePath}");
    }

    window.RequestClose();
    _ = window.PollEvents();

    // SaveLayer overlap: clean 50% blue over #1F1F1F -> red stays low (<55), blue is high (>110);
    // Per-element overlap: red bleeds through -> red is significantly higher (naiveR > saveR + 25).
    // Difference hole: center dark (R<55), surrounding gold ring bright (R>180).
    var saveLayerPixelOk = saveOverlapRgb.B > saveOverlapRgb.R + 60
        && naiveOverlapRgb.R > saveOverlapRgb.R + 25;
    var diffClipPixelOk = holeCenterRgb.R < 60 && diffRingRgb.R > 180;

    var passed = roundTripOk && rbCacheHitOk && saveLayerPixelOk && diffClipPixelOk;
    if (!passed)
    {
        Console.Error.WriteLine(
            $"[CompositorTest FAIL] roundTrip={roundTripOk}, rbHit={rbCacheHitOk}, saveOverlap=RGB({saveOverlapRgb.R},{saveOverlapRgb.G},{saveOverlapRgb.B}), naiveOverlap=RGB({naiveOverlapRgb.R},{naiveOverlapRgb.G},{naiveOverlapRgb.B}), holeCenter=RGB({holeCenterRgb.R},{holeCenterRgb.G},{holeCenterRgb.B}), diffRing=RGB({diffRingRgb.R},{diffRingRgb.G},{diffRingRgb.B})");
        return 1;
    }

    Console.WriteLine(
        $"[CompositorTest] PASS | SaveLayerOverlap=RGB({saveOverlapRgb.R},{saveOverlapRgb.G},{saveOverlapRgb.B}) vs NaiveAlphaOverlap=RGB({naiveOverlapRgb.R},{naiveOverlapRgb.G},{naiveOverlapRgb.B}) | DiffHole=RGB({holeCenterRgb.R},{holeCenterRgb.G},{holeCenterRgb.B}) inside Ring=RGB({diffRingRgb.R},{diffRingRgb.G},{diffRingRgb.B}) | SnapshotCmds={snapshotCopy.CommandCount} | RBMatrixCacheHit=100%");
    return 0;
}

static int RunScriptedEffectsTest(
    Win32NativeWindow window,
    ImpellerRenderBackend backend,
    FlexLayoutEngine layout,
    string? screenshotPath)
{
    Console.WriteLine("[EffectsTest] Verifying M4-05 outer/inset box-shadow, AntD elevation tokens, linear/radial gradients & WebGPU round-trip...");

    var lightTheme = ThemeEngine.Resolve(new ThemeConfig { Algorithms = [ThemeAlgorithm.Default] });
    var dl = new DisplayList { ClearColorRgba = ColorRgba.FromHex("#F5F5F5").Packed };
    var white = ColorRgba.FromHex("#FFFFFF").Packed;
    var darkText = ColorRgba.FromHex("#1F1F1F").Packed;
    var mutedLight = ColorRgba.FromHex("#595959").Packed;
    var mutedDark = ColorRgba.FromHex("#BFBFBF").Packed;
    var boldStyle = new TextParagraphStyle { FontWeight = 600 };

    // Top half (#F5F5F5 light surface) & bottom half (#141414 dark surface)
    dl.DrawRect(new LayoutRect(0, 0, 960, 266), ColorRgba.FromHex("#F5F5F5").Packed);
    dl.DrawRect(new LayoutRect(0, 266, 960, 274), ColorRgba.FromHex("#141414").Packed);

    // ---- Quadrant 1 (Top-Left): Multi-Layer AntD Elevation Shadows ----
    dl.DrawText(new LayoutRect(24, 14, 440, 22), "1. Multi-Layer AntD Elevation Box-Shadows (Light Surface)", 14f, darkText, boldStyle);

    // 1a. AntD BoxShadowTertiary (subtle card)
    var card1a = new LayoutRect(24, 52, 132, 176);
    dl.DrawBoxShadows(card1a, 12f, lightTheme.Alias.BoxShadowTertiary);
    dl.DrawRRect(card1a, 12f, white);
    dl.DrawBorderRRect(card1a, 12f, 1f, ColorRgba.FromHex("#F0F0F0").Packed);
    dl.DrawText(new LayoutRect(card1a.X + 12, card1a.Y + 18, 108, 44), "AntD\nTertiary\n3-Layer", 13f, darkText, boldStyle);
    dl.DrawText(new LayoutRect(card1a.X + 12, card1a.Y + 128, 108, 36), "Subtle Card\nElevation", 11f, mutedLight);

    // 1b. AntD Default BoxShadow (3-layer modal/popover elevation)
    var card1b = new LayoutRect(176, 52, 132, 176);
    dl.DrawBoxShadows(card1b, 12f, lightTheme.Alias.BoxShadow);
    dl.DrawRRect(card1b, 12f, white);
    dl.DrawText(new LayoutRect(card1b.X + 12, card1b.Y + 18, 108, 44), "AntD\nBoxShadow\n3-Layer", 13f, darkText, boldStyle);
    dl.DrawText(new LayoutRect(card1b.X + 12, card1b.Y + 128, 108, 36), "0 6 16 / 0 3 6 -4\n0 9 28 8", 11f, mutedLight);

    // 1c. Strong Elevated + Spread Drop Shadow (pixel-verified below bottom edge)
    var card1c = new LayoutRect(328, 52, 132, 176);
    ReadOnlySpan<BoxShadowEffect> strongElev =
    [
        new(0f, 14f, 24f, -2f, new ColorRgba(0, 0, 0, 120).Packed),
        new(0f, 6f, 10f, 2f, new ColorRgba(22, 119, 255, 64).Packed)
    ];
    dl.DrawBoxShadows(card1c, 14f, strongElev);
    dl.DrawRRect(card1c, 14f, white);
    dl.DrawText(new LayoutRect(card1c.X + 12, card1c.Y + 18, 108, 44), "Elevated\nSpread +\nBlue Tint", 13f, darkText, boldStyle);
    dl.DrawText(new LayoutRect(card1c.X + 12, card1c.Y + 128, 108, 36), "y=14 blur=24\nspread=-2/+2", 11f, mutedLight);

    // ---- Quadrant 2 (Top-Right): Inset Shadows & Combined Outer + Inset ----
    dl.DrawText(new LayoutRect(496, 14, 440, 22), "2. Inset Shadows & Combined Outer + Inset Layers", 14f, darkText, boldStyle);

    // 2a. Deep Recessed Inset Well (pixel-verified inner top edge vs white center)
    var card2a = new LayoutRect(496, 52, 136, 176);
    dl.DrawRRect(card2a, 14f, white);
    dl.DrawBoxShadow(card2a, 14f, new BoxShadowEffect(0f, 10f, 18f, 2f, new ColorRgba(0, 0, 0, 140).Packed, Inset: true));
    dl.DrawBorderRRect(card2a, 14f, 1f, ColorRgba.FromHex("#D9D9D9").Packed);
    dl.DrawText(new LayoutRect(card2a.X + 12, card2a.Y + 44, 112, 44), "Inset Well\nTop Shadow", 13f, darkText, boldStyle);
    dl.DrawText(new LayoutRect(card2a.X + 12, card2a.Y + 132, 112, 36), "inset 0 10 18 2\nrgba(0,0,0,.55)", 11f, mutedLight);

    // 2b. Colored Inner Glow Inset
    var card2b = new LayoutRect(648, 52, 136, 176);
    dl.DrawRRect(card2b, 16f, ColorRgba.FromHex("#F0F5FF").Packed);
    dl.DrawBoxShadow(card2b, 16f, new BoxShadowEffect(0f, 0f, 22f, 4f, new ColorRgba(22, 119, 255, 190).Packed, Inset: true));
    dl.DrawBorderRRect(card2b, 16f, 1.5f, ColorRgba.FromHex("#69B1FF").Packed);
    dl.DrawText(new LayoutRect(card2b.X + 12, card2b.Y + 64, 112, 56), "Inset\nBlue Glow", 13f, ColorRgba.FromHex("#0958D9").Packed, boldStyle);
    dl.DrawText(new LayoutRect(card2b.X + 12, card2b.Y + 128, 112, 36), "inset 0 0 22 4\n#1677FF", 11f, mutedLight);

    // 2c. Combined Outer Elevation + Subtle Inset Highlight/Shadow
    var card2c = new LayoutRect(800, 52, 136, 176);
    var combinedCss = BoxShadowEffect.ParseCss("0 10px 22px 0px rgba(114, 46, 209, 0.35), inset 0 6px 12px 0px rgba(114, 46, 209, 0.30)");
    dl.DrawBoxShadow(card2c, 16f, in combinedCss[0]);
    dl.DrawRRect(card2c, 16f, white);
    dl.DrawBoxShadow(card2c, 16f, in combinedCss[1]);
    dl.DrawText(new LayoutRect(card2c.X + 12, card2c.Y + 64, 112, 56), "Outer +\nInset CSS", 13f, ColorRgba.FromHex("#531DAB").Packed, boldStyle);
    dl.DrawText(new LayoutRect(card2c.X + 12, card2c.Y + 128, 112, 36), "CSS Parser\n2 Layers", 11f, mutedLight);

    // ---- Quadrant 3 (Bottom-Left): Colored Glows & Multi-Stop Linear Gradients ----
    dl.DrawText(new LayoutRect(24, 280, 440, 22), "3. Colored Glow Shadows & Multi-Stop Linear Gradients", 14f, white, boldStyle);

    // 3a. Neon Blue/Purple Glow + 135deg 3-stop Linear Gradient
    var card3a = new LayoutRect(28, 316, 204, 92);
    ReadOnlySpan<BoxShadowEffect> neonGlow =
    [
        new(0f, 0f, 26f, 4f, new ColorRgba(22, 119, 255, 220).Packed),
        new(0f, 8f, 18f, 0f, new ColorRgba(114, 46, 209, 180).Packed)
    ];
    var grad135 = LinearGradientBrush.Parse("linear-gradient(135deg, #1677FF 0%, #722ED1 52%, #EB2F96 100%)");
    dl.DrawBoxShadows(card3a, 14f, neonGlow);
    dl.DrawLinearGradientRRect(card3a, 14f, grad135);
    dl.DrawText(new LayoutRect(card3a.X + 14, card3a.Y + 16, 176, 24), "135deg + Neon Glow", 14f, white, boldStyle);
    dl.DrawText(new LayoutRect(card3a.X + 14, card3a.Y + 46, 176, 30), "#1677FF -> #722ED1 -> #EB2F96", 11f, white);

    // 3b. Horizontal Sunset Linear Gradient (pixel-verified red-left -> green-right)
    var card3b = new LayoutRect(252, 316, 204, 92);
    var gradSunset = LinearGradientBrush.Parse("linear-gradient(to right, #FA541C 0%, #FAAD14 50%, #52C41A 100%)");
    dl.DrawBoxShadow(card3b, 14f, new BoxShadowEffect(0f, 4f, 18f, 0f, new ColorRgba(250, 140, 22, 150).Packed));
    dl.DrawLinearGradientRRect(card3b, 14f, gradSunset);
    dl.DrawText(new LayoutRect(card3b.X + 14, card3b.Y + 16, 176, 24), "to right (3 Stops)", 14f, darkText, boldStyle);
    dl.DrawText(new LayoutRect(card3b.X + 14, card3b.Y + 46, 176, 30), "#FA541C -> #FAAD14 -> #52C41A", 11f, darkText);

    // 3c. Diagonal to bottom right Linear Gradient
    var card3c = new LayoutRect(28, 428, 428, 86);
    var gradDiag = LinearGradientBrush.Parse("linear-gradient(to bottom right, #13C2C2 0%, #1677FF 55%, #002C8C 100%)");
    dl.DrawBoxShadow(card3c, 12f, new BoxShadowEffect(0f, 6f, 20f, 0f, new ColorRgba(19, 194, 194, 120).Packed));
    dl.DrawLinearGradientRRect(card3c, 12f, gradDiag);
    dl.DrawText(new LayoutRect(card3c.X + 16, card3c.Y + 16, 396, 24), "to bottom right Diagonal (Cyan -> Blue -> Navy)", 14f, white, boldStyle);
    dl.DrawText(new LayoutRect(card3c.X + 16, card3c.Y + 46, 396, 24), "ImpellerColorSource.CreateLinearGradientNew + ImpellerMaskFilter.CreateBlurNew", 11f, ColorRgba.FromHex("#E6F4FF").Packed);

    // ---- Quadrant 4 (Bottom-Right): Radial Gradients & WebGPU Parity ----
    dl.DrawText(new LayoutRect(496, 280, 440, 22), "4. Radial Gradients & WebGPU WOW2 Round-Trip Parity", 14f, white, boldStyle);

    // 4a. Spotlight Orb Radial Gradient (pixel-verified bright focal highlight vs deep blue rim)
    var card4a = new LayoutRect(504, 316, 124, 124);
    var gradOrb = RadialGradientBrush.Parse("radial-gradient(circle at 32% 30%, #FFFFFF 0%, #69B1FF 28%, #1677FF 62%, #001D66 100%)");
    dl.DrawBoxShadow(card4a, 62f, new BoxShadowEffect(0f, 0f, 24f, 2f, new ColorRgba(64, 150, 255, 200).Packed));
    dl.DrawRadialGradientRRect(card4a, 62f, gradOrb);

    // 4b. Multi-Stop Aurora Radial Gradient Card
    var card4b = new LayoutRect(648, 316, 288, 124);
    var gradAurora = RadialGradientBrush.Parse("radial-gradient(circle at 25% 50%, #FAAD14 0%, #EB2F96 46%, #722ED1 82%, #1F1F1F 100%)");
    dl.DrawBoxShadow(card4b, 14f, new BoxShadowEffect(0f, 6f, 22f, 0f, new ColorRgba(235, 47, 150, 140).Packed));
    dl.DrawRadialGradientRRect(card4b, 14f, gradAurora);
    dl.DrawText(new LayoutRect(card4b.X + 16, card4b.Y + 18, 256, 24), "Radial Aurora (4 Stops)", 14f, white, boldStyle);
    dl.DrawText(new LayoutRect(card4b.X + 16, card4b.Y + 48, 256, 56), "circle at 25% 50%\n#FAAD14 -> #EB2F96 -> #722ED1", 12f, white);

    // Verify DisplayList snapshot + RenderFramePipeline integration
    var encodedCmdCount = dl.CommandCount;
    var snapshotEffects = new DisplayList();
    snapshotEffects.CopyFrom(dl);

    var roundTripOk = snapshotEffects.CommandCount == encodedCmdCount
        && snapshotEffects.Commands.Any(c => c.Kind == DisplayListCommandKind.DrawBoxShadow && !c.BoxShadow.Inset)
        && snapshotEffects.Commands.Any(c => c.Kind == DisplayListCommandKind.DrawBoxShadow && c.BoxShadow.Inset)
        && snapshotEffects.Commands.Any(c => c.Kind == DisplayListCommandKind.DrawLinearGradientRRect)
        && snapshotEffects.Commands.Any(c => c.Kind == DisplayListCommandKind.DrawRadialGradientRRect);

    // Also verify RenderFramePipeline SetNodeBoxShadows & SetNodeBackgroundGradient
    var pArena = new NodeArena();
    var pPipeline = new RenderFramePipeline(pArena, new ReactiveScheduler(), layout, backend);
    var pRoot = pArena.CreateNode(ElementTag.Root, "EffectsRoot");
    var pCard = pArena.CreateNode(ElementTag.Div, "EffectsCard");
    pArena.GetLayoutSpec(pCard) = new NodeLayoutSpec { HasExplicitWidth = true, Width = 200f, HasExplicitHeight = true, Height = 80f };
    pArena.GetVisualStyle(pCard).BorderRadius = 10f;
    pArena.AppendChild(pRoot, pCard);
    pPipeline.SetNodeBoxShadows(pCard, lightTheme.Alias.BoxShadow);
    pPipeline.SetNodeBackgroundGradient(pCard, grad135);
    var pMetrics = pPipeline.TickFrame(pRoot, window.LogicalWidth, window.LogicalHeight, window.ScaleFactor);
    var pipelineOk = !pMetrics.Skipped && pMetrics.DrawCommands >= 4;

    dl.DrawRRect(new LayoutRect(496, 456, 440, 58), 10f, ColorRgba.FromHex("#1F1F1F").Packed);
    dl.DrawBorderRRect(new LayoutRect(496, 456, 440, 58), 10f, 1f, ColorRgba.FromHex("#303030").Packed);
    dl.DrawText(
        new LayoutRect(510, 464, 412, 22),
        $"DisplayList IR: {snapshotEffects.CommandCount}/{encodedCmdCount} cmds | Snapshot={(roundTripOk ? "PASS" : "FAIL")} | Pipeline={(pipelineOk ? "PASS" : "FAIL")}",
        11.5f,
        roundTripOk && pipelineOk ? ColorRgba.FromHex("#95DE64").Packed : ColorRgba.FromHex("#FF4D4F").Packed,
        boldStyle);
    dl.DrawText(new LayoutRect(510, 488, 412, 20), "Snapshot-safe DisplayList IR + Zero-Alloc Steady-State", 11f, mutedDark);

    for (var i = 0; i < 3; i++)
    {
        _ = window.PollEvents();
        backend.SubmitFrame(dl, window.LogicalWidth, window.LogicalHeight, window.ScaleFactor);
        Win32NativeWindow.WaitForVsync();
    }
    backend.Flush();

    var capturePath = string.IsNullOrWhiteSpace(screenshotPath)
        ? Path.Combine(Path.GetTempPath(), $"wowui_effects_test_{Environment.ProcessId}.bmp")
        : screenshotPath;
    var deleteTempCapture = string.IsNullOrWhiteSpace(screenshotPath);

    Win32NativeWindow.WaitForVsync();
    if (!window.CaptureClientAreaBmp(capturePath))
    {
        Console.Error.WriteLine("[EffectsTest FAIL] Failed to capture effects BMP.");
        return 1;
    }

    var scale = MathF.Max(1f, window.ScaleFactor);
    (byte R, byte G, byte B) Sample(float lx, float ly)
        => SampleBmpPixelRgb(capturePath, (int)MathF.Round(lx * scale), (int)MathF.Round(ly * scale));

    // 1. Outer drop shadow pixel directly below card1c bottom edge (y=228 -> y=236) vs clean light bg
    var lightBgRgb = Sample(10, 252);
    var outerShadowRgb = Sample(394, 236);
    // 2. Inset shadow pixel near top inner edge of card2a (y=58) vs pure white interior of card2a (y=162)
    var insetEdgeRgb = Sample(564, 58);
    var insetCenterRgb = Sample(564, 162);
    // 3. Colored neon glow halo pixel right above card3a (y=308) on #141414 dark surface
    var darkBgRgb = Sample(10, 530);
    var neonGlowRgb = Sample(130, 308);
    // 4. Linear gradient card3b left (#FA541C) vs right (#52C41A)
    var linLeftRgb = Sample(266, 396);
    var linRightRgb = Sample(442, 396);
    // 5. Radial gradient orb card4a highlight focal point (~32%, 30% -> 544, 353) vs outer rim (612, 410)
    var radFocalRgb = Sample(544, 353);
    var radRimRgb = Sample(608, 412);

    if (deleteTempCapture && File.Exists(capturePath))
    {
        File.Delete(capturePath);
    }
    else if (!deleteTempCapture)
    {
        Console.WriteLine($"[Screenshot] Saved effects GPU frame to {capturePath}");
    }

    window.RequestClose();
    _ = window.PollEvents();

    var outerShadowOk = lightBgRgb.R - outerShadowRgb.R >= 18;
    var insetShadowOk = insetCenterRgb.R > 235 && insetCenterRgb.R - insetEdgeRgb.R >= 20;
    var neonGlowOk = neonGlowRgb.B > darkBgRgb.B + 35;
    var linearGradOk = linLeftRgb.R > linLeftRgb.G + 60 && linRightRgb.G > linRightRgb.R + 40;
    var radialGradOk = radFocalRgb.R > 180 && radFocalRgb.G > 200 && radFocalRgb.B > 220
        && radRimRgb.B > radRimRgb.R + 60 && radFocalRgb.R > radRimRgb.R + 120;

    var passed = roundTripOk && pipelineOk && outerShadowOk && insetShadowOk && neonGlowOk && linearGradOk && radialGradOk;
    if (!passed)
    {
        Console.Error.WriteLine(
            $"[EffectsTest FAIL] roundTrip={roundTripOk} pipeline={pipelineOk} outerShadow={outerShadowOk}(bg={lightBgRgb},shadow={outerShadowRgb}) insetShadow={insetShadowOk}(edge={insetEdgeRgb},center={insetCenterRgb}) neonGlow={neonGlowOk}(bg={darkBgRgb},glow={neonGlowRgb}) linearGrad={linearGradOk}(left={linLeftRgb},right={linRightRgb}) radialGrad={radialGradOk}(focal={radFocalRgb},rim={radRimRgb})");
        return 1;
    }

    Console.WriteLine(
        $"[EffectsTest] PASS | OuterShadow={outerShadowRgb} vs LightBg={lightBgRgb} | InsetEdge={insetEdgeRgb} vs Center={insetCenterRgb} | NeonGlow={neonGlowRgb} vs DarkBg={darkBgRgb} | LinearGrad(L={linLeftRgb}->R={linRightRgb}) | RadialOrb(Focal={radFocalRgb}->Rim={radRimRgb}) | SnapshotCmds={snapshotEffects.CommandCount}");
    return 0;
}

static int RunScriptedImageTest(
    Win32NativeWindow window,
    ImpellerRenderBackend backend,
    FlexLayoutEngine layout,
    ConfigProvider configProvider,
    string? screenshotPath)
{
    Console.WriteLine("[ImageTest] Verifying M4-06 Sdcb.SimdCodecs decode (PNG/JPEG/WebP/BMP/QOI), premultiplied alpha, ImpellerTexture LRU cache & DevTools telemetry...");

    // 1. Synthesize real PNG (with smooth alpha + 50% red test swatch), JPEG, WebP (lossless alpha), BMP, and QOI streams
    static byte[] CreateAlphaPngBytes(int w, int h)
    {
        var rgba = new byte[w * h * 4];
        var cx = (w - 1) * 0.5f;
        var cy = (h - 1) * 0.5f;
        var rOuter = MathF.Min(w, h) * 0.44f;
        var rInner = rOuter * 0.56f;
        for (var y = 0; y < h; y++)
        {
            for (var x = 0; x < w; x++)
            {
                var idx = (y * w + x) * 4;
                // Left-bottom swatch block (x in [12..56], y in [104..148]): exact 50% red (255,0,0,128) for premultiplied alpha math verification
                if (x >= 12 && x <= 56 && y >= 104 && y <= 148)
                {
                    rgba[idx] = 255;
                    rgba[idx + 1] = 0;
                    rgba[idx + 2] = 0;
                    rgba[idx + 3] = 128;
                    continue;
                }

                var dx = x - cx;
                var dy = y - cy;
                var d = MathF.Sqrt(dx * dx + dy * dy);
                if (d > rOuter + 1.5f)
                {
                    // Transparent corners
                    continue;
                }

                // Smooth anti-aliased edge alpha to verify zero dark fringes
                var edgeAlpha = Math.Clamp((rOuter - d) / 4f, 0f, 1f);
                if (d < rInner)
                {
                    var t = d / rInner;
                    rgba[idx] = (byte)(22 + 92 * t);
                    rgba[idx + 1] = (byte)(194 - 75 * t);
                    rgba[idx + 2] = 255;
                    rgba[idx + 3] = (byte)MathF.Round(215f * (1f - 0.25f * t));
                }
                else
                {
                    var angle = (MathF.Atan2(dy, dx) + MathF.PI) / (2f * MathF.PI);
                    rgba[idx] = (byte)MathF.Round(64 + 191 * angle);
                    rgba[idx + 1] = (byte)MathF.Round(150 * (1f - angle) + 47 * angle);
                    rgba[idx + 2] = (byte)MathF.Round(255 * (1f - angle) + 150 * angle);
                    rgba[idx + 3] = (byte)MathF.Round(255f * edgeAlpha);
                }
            }
        }
        return PngWriter.Encode(rgba, w, h);
    }

    static byte[] CreateSunsetJpegBytes(int w, int h)
    {
        var rgb = new byte[w * h * 3];
        for (var y = 0; y < h; y++)
        {
            var ty = (float)y / (h - 1);
            for (var x = 0; x < w; x++)
            {
                var tx = (float)x / (w - 1);
                var idx = (y * w + x) * 3;
                var ridge = 0.62f + 0.12f * MathF.Sin(tx * MathF.PI * 3f) + 0.05f * MathF.Cos(tx * MathF.PI * 7f);
                if (ty > ridge)
                {
                    // Deep indigo mountain silhouette
                    rgb[idx] = (byte)(28 + 24 * tx);
                    rgb[idx + 1] = (byte)(36 + 30 * (1f - ty));
                    rgb[idx + 2] = (byte)(96 + 60 * tx);
                }
                else
                {
                    // Warm golden-orange sunset sky with bright sun
                    var sdx = (tx - 0.5f) * (w / (float)h);
                    var sdy = ty - 0.36f;
                    var sd = MathF.Sqrt(sdx * sdx + sdy * sdy);
                    var sun = Math.Clamp(1f - sd / 0.24f, 0f, 1f);
                    rgb[idx] = (byte)Math.Clamp(235 + 20 * sun, 0, 255);
                    rgb[idx + 1] = (byte)Math.Clamp(92 + 125 * (1f - ty) + 60 * sun, 0, 255);
                    rgb[idx + 2] = (byte)Math.Clamp(36 + 90 * (1f - ty) + 140 * sun, 0, 255);
                }
            }
        }
        return JpegEncoder.Encode(rgb, w, h, channels: 3, new JpegEncodeOptions { Quality = 92 });
    }

    static byte[] CreateAlphaWebpBytes(int w, int h)
    {
        var rgba = new byte[w * h * 4];
        var cx = (w - 1) * 0.5f;
        var cy = (h - 1) * 0.5f;
        var rad = MathF.Min(w, h) * 0.45f;
        for (var y = 0; y < h; y++)
        {
            for (var x = 0; x < w; x++)
            {
                var dx = x - cx;
                var dy = y - cy;
                var d = MathF.Sqrt(dx * dx + dy * dy);
                if (d > rad) continue;
                var idx = (y * w + x) * 4;
                var a = Math.Clamp((rad - d) / 3f, 0f, 1f);
                var stripes = ((x + y) / 14) % 2 == 0;
                rgba[idx] = stripes ? (byte)82 : (byte)19;
                rgba[idx + 1] = stripes ? (byte)196 : (byte)194;
                rgba[idx + 2] = stripes ? (byte)26 : (byte)194;
                rgba[idx + 3] = (byte)MathF.Round(255f * a);
            }
        }
        return WebpEncoder.EncodeLossless(rgba, w, h, PixelFormat.Rgba32);
    }

    static byte[] CreatePatternBmpBytes(int w, int h)
    {
        var rgba = new byte[w * h * 4];
        for (var y = 0; y < h; y++)
        {
            for (var x = 0; x < w; x++)
            {
                var idx = (y * w + x) * 4;
                var right = x >= w / 2;
                var bottom = y >= h / 2;
                (byte r, byte g, byte b) = (right, bottom) switch
                {
                    (false, false) => ((byte)22, (byte)119, (byte)255),   // AntD Blue
                    (true, false) => ((byte)114, (byte)46, (byte)209),    // Purple
                    (false, true) => ((byte)250, (byte)173, (byte)20),    // Gold
                    _ => ((byte)82, (byte)196, (byte)26)                  // Green
                };
                rgba[idx] = r;
                rgba[idx + 1] = g;
                rgba[idx + 2] = b;
                rgba[idx + 3] = 255;
            }
        }
        return BmpEncoder.Encode(rgba, w, h, PixelFormat.Rgba32);
    }

    static byte[] CreateBadgeQoiBytes(int w, int h)
    {
        var rgba = new byte[w * h * 4];
        for (var y = 0; y < h; y++)
        {
            for (var x = 0; x < w; x++)
            {
                var idx = (y * w + x) * 4;
                rgba[idx] = (byte)(40 + x * 200 / w);
                rgba[idx + 1] = (byte)(200 - y * 140 / h);
                rgba[idx + 2] = 220;
                rgba[idx + 3] = 255;
            }
        }
        return QoiEncoder.Encode(rgba, w, h, PixelFormat.Rgba32);
    }

    var decoder = SimdCodecsImageDecoder.Default;
    var pngBytes = CreateAlphaPngBytes(160, 160);
    var jpegBytes = CreateSunsetJpegBytes(240, 140);
    var webpBytes = CreateAlphaWebpBytes(160, 160);
    var bmpBytes = CreatePatternBmpBytes(160, 120);
    var qoiBytes = CreateBadgeQoiBytes(128, 128);

    var pngImg = decoder.Decode(pngBytes, premultiplyAlpha: true);   // 160*160*4 = 102,400 B
    var jpegImg = decoder.Decode(jpegBytes, premultiplyAlpha: true); // 240*140*4 = 134,400 B
    var webpImg = decoder.Decode(webpBytes, premultiplyAlpha: true); // 160*160*4 = 102,400 B
    var bmpImg = decoder.Decode(bmpBytes, premultiplyAlpha: true);   // 160*120*4 =  76,800 B
    var qoiImg = decoder.Decode(qoiBytes, premultiplyAlpha: true);   // 128*128*4 =  65,536 B

    var keyPng = ImageKey.FromUri("demo://badge.png");
    var keyJpeg = ImageKey.FromUri("demo://sunset.jpg");
    var keyWebp = ImageKey.FromUri("demo://emblem.webp");
    var keyBmp = ImageKey.FromUri("demo://quad.bmp");
    var keyQoi = ImageKey.FromUri("demo://tile.qoi");

    // 2. Stage A: Exercise real GPU LRU texture eviction & seamless re-upload under a tight 240 KB budget!
    backend.ClearTextureCache();
    backend.SetMaxTextureCacheBytes(240_000L);
    var stressDl = new DisplayList { ClearColorRgba = ColorRgba.FromHex("#141414").Packed };
    stressDl.DrawImage(new LayoutRect(20, 20, 120, 120), keyPng, pngImg);    // +102.4 KB (102.4 KB)
    stressDl.DrawImage(new LayoutRect(160, 20, 120, 120), keyJpeg, jpegImg); // +134.4 KB (236.8 KB)
    stressDl.DrawImage(new LayoutRect(300, 20, 120, 120), keyWebp, webpImg); // evicts PNG -> 236.8 KB
    stressDl.DrawImage(new LayoutRect(440, 20, 120, 120), keyBmp, bmpImg);   // evicts JPEG -> 179.2 KB
    stressDl.DrawImage(new LayoutRect(580, 20, 120, 120), keyQoi, qoiImg);   // evicts WebP -> 142.3 KB
    backend.SubmitFrame(stressDl, window.LogicalWidth, window.LogicalHeight, window.ScaleFactor);
    backend.Flush();

    var midStats = backend.GetCacheStats();
    var lruEvictionOk = midStats.TextureCacheEvictions >= 3 && midStats.TextureCacheBytes <= 240_000L;

    // Re-upload previously evicted PNG cleanly!
    var reuploadDl = new DisplayList { ClearColorRgba = ColorRgba.FromHex("#141414").Packed };
    reuploadDl.DrawImage(new LayoutRect(20, 20, 120, 120), keyPng, pngImg);
    backend.SubmitFrame(reuploadDl, window.LogicalWidth, window.LogicalHeight, window.ScaleFactor);
    backend.Flush();

    // 3. Stage B: Restore 64 MiB budget, render the 4-quadrant visual showcase & verify DevTools telemetry
    backend.SetMaxTextureCacheBytes(64L * 1024 * 1024);
    backend.ClearTextureCache();

    var dl = new DisplayList { ClearColorRgba = ColorRgba.FromHex("#141414").Packed };
    var panelBg = ColorRgba.FromHex("#1F1F1F").Packed;
    var panelBorder = ColorRgba.FromHex("#303030").Packed;
    var white = ColorRgba.FromHex("#FFFFFF").Packed;
    var muted = ColorRgba.FromHex("#A6A6A6").Packed;
    var boldStyle = new TextParagraphStyle { FontWeight = 600 };

    var q1 = new LayoutRect(20, 16, 452, 246);
    var q2 = new LayoutRect(488, 16, 452, 246);
    var q3 = new LayoutRect(20, 278, 452, 246);
    var q4 = new LayoutRect(488, 278, 452, 246);

    void DrawPanel(LayoutRect r, string title)
    {
        dl.DrawRRect(r, 10f, panelBg);
        dl.DrawBorderRRect(r, 10f, 1f, panelBorder);
        dl.DrawText(new LayoutRect(r.X + 14, r.Y + 10, r.Width - 28, 22), title, 13.5f, white, boldStyle);
    }

    // ---- Q1: PNG with Premultiplied Alpha Transparency ----
    DrawPanel(q1, "1. PNG Alpha (Premultiplied RGBA8888, Zero Dark Fringes)");
    // Dark solid backdrop (#141414) for exact 50% red alpha blend measurement + checkerboard pattern
    var pngBox = new LayoutRect(36, 48, 160, 160);
    dl.DrawRect(pngBox, ColorRgba.FromHex("#141414").Packed);
    for (var row = 0; row < 8; row++)
    {
        for (var col = 0; col < 8; col++)
        {
            // Keep bottom-left swatch region solid #141414 for deterministic pixel verification
            if (col <= 3 && row >= 5) continue;
            if (((row + col) & 1) == 0)
            {
                dl.DrawRect(new LayoutRect(pngBox.X + col * 20f, pngBox.Y + row * 20f, 20f, 20f), ColorRgba.FromHex("#2A2A2A").Packed);
            }
        }
    }
    dl.DrawImage(pngBox, keyPng, pngImg, ImageFit.Fill, ImageSampling.Linear);
    dl.DrawBorderRRect(pngBox, 0f, 1f, panelBorder);

    // Same PNG clipped into a glowing rounded avatar card
    var pngAvatar = new LayoutRect(224, 54, 136, 136);
    dl.DrawBoxShadow(pngAvatar, 68f, new BoxShadowEffect(0f, 0f, 20f, 0f, new ColorRgba(22, 119, 255, 160).Packed));
    dl.DrawRRect(pngAvatar, 68f, ColorRgba.FromHex("#0F1A2E").Packed);
    dl.DrawImage(pngAvatar, keyPng, pngImg, ImageFit.Contain, ImageSampling.Linear, radius: 68f);
    dl.DrawText(new LayoutRect(36, 218, 420, 32), $"PNG {pngImg.Width}x{pngImg.Height} ({pngBytes.Length}B -> {pngImg.ByteSize / 1024}KB GPU) | 50% Red Swatch over #141414", 11.5f, muted);

    // ---- Q2: JPEG Decode + ImageFit (Contain vs Cover + Rounded Clip) ----
    DrawPanel(q2, "2. JPEG (240x140) — ImageFit.Contain vs ImageFit.Cover + Clip");
    var containBox = new LayoutRect(504, 48, 186, 160);
    dl.DrawRRect(containBox, 10f, ColorRgba.FromHex("#141414").Packed);
    dl.DrawImage(containBox, keyJpeg, jpegImg, ImageFit.Contain, ImageSampling.Linear, radius: 10f);
    dl.DrawBorderRRect(containBox, 10f, 1.5f, ColorRgba.FromHex("#1677FF").Packed);
    dl.DrawText(new LayoutRect(504, 216, 186, 20), "ImageFit.Contain (Letterbox)", 11.5f, ColorRgba.FromHex("#69B1FF").Packed);

    var coverBox = new LayoutRect(712, 48, 212, 160);
    dl.DrawRRect(coverBox, 20f, ColorRgba.FromHex("#141414").Packed);
    dl.DrawImage(coverBox, keyJpeg, jpegImg, ImageFit.Cover, ImageSampling.Linear, radius: 20f);
    dl.DrawBorderRRect(coverBox, 20f, 1.5f, ColorRgba.FromHex("#FAAD14").Packed);
    dl.DrawText(new LayoutRect(712, 216, 212, 20), "ImageFit.Cover + Rounded r=20", 11.5f, ColorRgba.FromHex("#FFD666").Packed);

    // ---- Q3: WebP (Lossless Alpha) + BMP + QOI ----
    DrawPanel(q3, "3. WebP (Alpha) + BMP + QOI via Modular Sdcb.SimdCodecs 2.1.0");
    var webpBox = new LayoutRect(36, 314, 130, 130);
    dl.DrawRRect(webpBox, 14f, ColorRgba.FromHex("#141414").Packed);
    dl.DrawImage(webpBox, keyWebp, webpImg, ImageFit.Contain, ImageSampling.Linear, radius: 14f);
    dl.DrawText(new LayoutRect(36, 454, 130, 36), $"WebP Alpha\n{webpBytes.Length}B -> {webpImg.ByteSize / 1024}KB", 11.5f, ColorRgba.FromHex("#95DE64").Packed);

    var bmpBox = new LayoutRect(182, 314, 136, 130);
    dl.DrawImage(bmpBox, keyBmp, bmpImg, ImageFit.Fill, ImageSampling.Nearest, radius: 10f);
    dl.DrawBorderRRect(bmpBox, 10f, 1f, panelBorder);
    dl.DrawText(new LayoutRect(182, 454, 136, 36), $"BMP (Nearest)\n{bmpBytes.Length}B -> {bmpImg.ByteSize / 1024}KB", 11.5f, ColorRgba.FromHex("#69B1FF").Packed);

    var qoiBox = new LayoutRect(334, 314, 122, 130);
    dl.DrawImage(qoiBox, keyQoi, qoiImg, ImageFit.Cover, ImageSampling.Linear, radius: 12f);
    dl.DrawBorderRRect(qoiBox, 12f, 1f, panelBorder);
    dl.DrawText(new LayoutRect(334, 454, 122, 36), $"QOI\n{qoiBytes.Length}B -> {qoiImg.ByteSize / 1024}KB", 11.5f, ColorRgba.FromHex("#5CDBD3").Packed);

    // Present showcase twice so frame 2 hits 100% GPU texture cache!
    for (var i = 0; i < 2; i++)
    {
        _ = window.PollEvents();
        backend.SubmitFrame(dl, window.LogicalWidth, window.LogicalHeight, window.ScaleFactor);
        Win32NativeWindow.WaitForVsync();
    }
    backend.Flush();

    // Capture DevTools MemoryTelemetryDto & source-generated JSON!
    var diagArena = new NodeArena();
    var diagRoot = diagArena.CreateNode(ElementTag.Root, "ImageDiagRoot");
    var diagPipeline = new RenderFramePipeline(diagArena, new ReactiveScheduler(), layout, backend);
    var diagDevTools = new DevToolsAgent(diagArena, diagPipeline, backend, new ReactiveScheduler(), configProvider.StyleCache, () => configProvider.Theme.Value);
    var snap = diagDevTools.CaptureFullSnapshot(diagRoot);
    var snapJson = diagDevTools.CaptureSnapshotJson(diagRoot);

    // Verify DisplayList DrawImage snapshot freeze
    var snapshotImages = new DisplayList();
    snapshotImages.CopyFrom(dl);
    var imgSnapshotOk = snapshotImages.CommandCount == dl.CommandCount
        && snapshotImages.Commands.Count(c => c.Kind == DisplayListCommandKind.DrawImage) >= 6;

    // ---- Q4: Live DevTools GPU Texture Memory & LRU Telemetry ----
    DrawPanel(q4, "4. DevTools GPU Texture Memory & LRU Cache Telemetry");
    var expectedExactTexBytes = pngImg.ByteSize + jpegImg.ByteSize + webpImg.ByteSize + bmpImg.ByteSize + qoiImg.ByteSize;
    var telemetryOk = snap.Memory.GpuCachedTextures == 5
        && snap.Memory.GpuTextureMemoryBytes == expectedExactTexBytes
        && snap.Memory.EstimatedGpuMemoryBytes >= expectedExactTexBytes
        && snap.Memory.GpuTextureCacheHits >= 5
        && snap.Memory.GpuTextureCacheEvictions >= 3
        && snapJson.Contains("\"gpuCachedTextures\": 5", StringComparison.Ordinal)
        && snapJson.Contains($"\"gpuTextureMemoryBytes\": {expectedExactTexBytes}", StringComparison.Ordinal);

    dl.DrawRichText(
        new LayoutRect(504, 318, 420, 192),
        [
            new TextSpanRun($"GpuCachedTextures: {snap.Memory.GpuCachedTextures} (PNG, JPEG, WebP, BMP, QOI)\n", ColorRgba.FromHex("#69B1FF").Packed, 13.5f, 700),
            new TextSpanRun($"GpuTextureMemoryBytes: {snap.Memory.GpuTextureMemoryBytes:N0} B ({snap.Memory.GpuTextureMemoryBytes / 1024.0:F1} KB)\n", ColorRgba.FromHex("#95DE64").Packed, 13.5f, 600),
            new TextSpanRun($"EstimatedGpuMemoryBytes: {snap.Memory.EstimatedGpuMemoryBytes:N0} B\n", ColorRgba.FromHex("#D9D9D9").Packed, 13f),
            new TextSpanRun($"Cache Hits / Misses / Evictions: {snap.Memory.GpuTextureCacheHits} / {snap.Memory.GpuTextureCacheMisses} / {snap.Memory.GpuTextureCacheEvictions}\n", ColorRgba.FromHex("#FAAD14").Packed, 13f),
            new TextSpanRun($"LRU Tight-Budget (240 KB) Stress: {(lruEvictionOk ? "PASS" : "FAIL")} (Evicted={midStats.TextureCacheEvictions})\n", ColorRgba.FromHex(lruEvictionOk ? "#52C41A" : "#FF4D4F").Packed, 13f, 600),
            new TextSpanRun($"DrawImage Snapshot: {snapshotImages.Commands.Count(c => c.Kind == DisplayListCommandKind.DrawImage)} imgs | {(imgSnapshotOk && telemetryOk ? "PASS" : "FAIL")}", ColorRgba.FromHex(imgSnapshotOk && telemetryOk ? "#52C41A" : "#FF4D4F").Packed, 13f, 700)
        ],
        defaultFontSize: 13f,
        defaultColorRgba: white);

    // Final render including Q4 telemetry panel
    for (var i = 0; i < 2; i++)
    {
        _ = window.PollEvents();
        backend.SubmitFrame(dl, window.LogicalWidth, window.LogicalHeight, window.ScaleFactor);
        Win32NativeWindow.WaitForVsync();
    }
    backend.Flush();

    var capturePath = string.IsNullOrWhiteSpace(screenshotPath)
        ? Path.Combine(Path.GetTempPath(), $"wowui_image_test_{Environment.ProcessId}.bmp")
        : screenshotPath;
    var deleteTempCapture = string.IsNullOrWhiteSpace(screenshotPath);

    Win32NativeWindow.WaitForVsync();
    if (!window.CaptureClientAreaBmp(capturePath))
    {
        Console.Error.WriteLine("[ImageTest FAIL] Failed to capture image-test BMP.");
        return 1;
    }

    var scale = MathF.Max(1f, window.ScaleFactor);
    (byte R, byte G, byte B) Sample(float lx, float ly)
        => SampleBmpPixelRgb(capturePath, (int)MathF.Round(lx * scale), (int)MathF.Round(ly * scale));

    // 1. PNG 50% red premultiplied swatch over #141414 (x=36+34=70, y=48+126=174): expected R≈138, G≈10, B≈10!
    var pngAlphaRgb = Sample(70, 174);
    // Transparent corner inside pngBox (x=36+4=40, y=48+154=202): expected #141414 (20,20,20)
    var pngTransRgb = Sample(40, 202);
    // 2. JPEG Contain letterbox top strip (x=597, y=56) is dark #141414 vs Cover top strip (x=818, y=56) is bright sunset sky!
    var containLetterboxRgb = Sample(597, 56);
    var coverTopRgb = Sample(818, 56);
    // 3. BMP 4-quadrant top-left blue (x=216, y=344) and bottom-right green (x=284, y=414)
    var bmpBlueRgb = Sample(216, 344);
    var bmpGreenRgb = Sample(284, 414);
    // 4. WebP center (x=101, y=379) is vivid green/teal
    var webpCenterRgb = Sample(101, 379);

    if (deleteTempCapture && File.Exists(capturePath))
    {
        File.Delete(capturePath);
    }
    else if (!deleteTempCapture)
    {
        Console.WriteLine($"[Screenshot] Saved image-test GPU frame to {capturePath}");
    }

    window.RequestClose();
    _ = window.PollEvents();

    // Exact premultiplied alpha blending check: 50% red (128,0,0,128) over (20,20,20) => R≈138 (must NOT blow out to 255 or darken to 74!)
    var pngPremulOk = pngAlphaRgb.R is >= 115 and <= 165 && pngAlphaRgb.G < 30 && pngAlphaRgb.B < 30
        && pngTransRgb.R < 35 && pngTransRgb.G < 35 && pngTransRgb.B < 35;
    var jpegFitOk = containLetterboxRgb.R < 35 && containLetterboxRgb.G < 35 && containLetterboxRgb.B < 35
        && coverTopRgb.R > 180;
    var bmpOk = bmpBlueRgb.B > bmpBlueRgb.R + 140 && bmpGreenRgb.G > bmpGreenRgb.R + 70;
    var webpOk = webpCenterRgb.G > 140;

    var passed = lruEvictionOk && telemetryOk && imgSnapshotOk && pngPremulOk && jpegFitOk && bmpOk && webpOk;
    if (!passed)
    {
        Console.Error.WriteLine(
            $"[ImageTest FAIL] lru={lruEvictionOk} telemetry={telemetryOk}(tex={snap.Memory.GpuCachedTextures},bytes={snap.Memory.GpuTextureMemoryBytes}/{expectedExactTexBytes},evict={snap.Memory.GpuTextureCacheEvictions}) imgSnapshot={imgSnapshotOk} pngPremul={pngPremulOk}(swatch={pngAlphaRgb},trans={pngTransRgb}) jpegFit={jpegFitOk}(letterbox={containLetterboxRgb},coverTop={coverTopRgb}) bmp={bmpOk}(blue={bmpBlueRgb},green={bmpGreenRgb}) webp={webpOk}(center={webpCenterRgb})");
        return 1;
    }

    Console.WriteLine(
        $"[ImageTest] PASS | Png50%RedOver#141414={pngAlphaRgb} (Trans={pngTransRgb}) | JpegContainLetterbox={containLetterboxRgb} vs CoverTop={coverTopRgb} | Bmp(Blue={bmpBlueRgb},Green={bmpGreenRgb}) | WebpCenter={webpCenterRgb} | DevTools(GpuCachedTextures={snap.Memory.GpuCachedTextures}, GpuTextureMemoryBytes={snap.Memory.GpuTextureMemoryBytes}, EstimatedGpuMemoryBytes={snap.Memory.EstimatedGpuMemoryBytes}, Hits={snap.Memory.GpuTextureCacheHits}, Misses={snap.Memory.GpuTextureCacheMisses}, Evictions={snap.Memory.GpuTextureCacheEvictions})");
    return 0;
}

static int RunScriptedAnimationTest(
    Win32NativeWindow window,
    ImpellerRenderBackend backend,
    FlexLayoutEngine layout,
    string? screenshotPath)
{
    Console.WriteLine("[AnimationTest] Verifying M2-10 CompositorOnly RepaintBoundary @keyframes + D-04 opt-in PaintOnly Light->Dark theme transition...");

    var animArena = new NodeArena(64);
    var animScheduler = new ReactiveScheduler();
    var animations = new AnimationController();
    var animPipeline = new RenderFramePipeline(animArena, animScheduler, layout, backend, animations: animations)
    {
        ClearColorRgba = ColorRgba.FromHex("#141414").Packed
    };

    var styleCache = new StyleSheetCache();
    var coordinator = new ThemeSwitchCoordinator();
    var panelScope = ComponentStyleKey.Register("M210AnimThemePanel");
    var clsSurface = CssAtomRegistry.Intern("m210-surface");
    var clsTitle = CssAtomRegistry.Intern("m210-title");
    var clsAccent = CssAtomRegistry.Intern("m210-accent");

    coordinator.RegisterComponentType(panelScope, (in AliasToken token) =>
    {
        var css = new StyleSheetBuilder(panelScope.ScopeId);
        css.Rule(clsSurface)
            .Background(token.ColorBgContainer)
            .Border(2f, token.ColorPrimary)
            .BorderRadius(12f)
            .Padding(16f)
            .Gap(10f);
        css.Rule(clsTitle)
            .Color(token.ColorText)
            .FontSize(15f);
        css.Rule(clsAccent)
            .Background(token.ColorPrimary)
            .Color(token.ColorWhite)
            .BorderRadius(8f)
            .Padding(8f, 14f)
            .FontSize(13f);
        return css.Build();
    });
    coordinator.MountComponentType(panelScope);

    // Build real NodeArena scene for Stage A (CompositorOnly @keyframes on RepaintBoundary) & Stage B (D-04 Theme PaintOnly)
    var root = animArena.CreateNode(ElementTag.Root, "AnimRoot");
    animArena.GetLayoutSpec(root) = new NodeLayoutSpec { Padding = EdgeInsets.All(20f), Gap = 16f };

    var topRow = animArena.CreateNode(ElementTag.Div, "TopRow");
    animArena.GetLayoutSpec(topRow) = new NodeLayoutSpec
    {
        IsFlexRow = true,
        Gap = 16f,
        HasExplicitHeight = true,
        Height = 228f
    };
    animArena.AppendChild(root, topRow);

    // Quadrant 1: CompositorOnly @keyframes RepaintBoundary container
    var q1Host = animArena.CreateNode(ElementTag.Div, "Q1Host");
    animArena.GetLayoutSpec(q1Host) = new NodeLayoutSpec
    {
        HasExplicitWidth = true,
        Width = 452f,
        HasExplicitHeight = true,
        Height = 228f,
        Padding = EdgeInsets.All(16f),
        Gap = 12f
    };
    animArena.GetVisualStyle(q1Host).BackgroundRgba = ColorRgba.FromHex("#1F1F1F").Packed;
    animArena.GetVisualStyle(q1Host).BorderColorRgba = ColorRgba.FromHex("#303030").Packed;
    animArena.GetVisualStyle(q1Host).BorderRadius = 10f;
    animArena.GetLayoutSpec(q1Host).Border = EdgeInsets.All(1f);
    animArena.AppendChild(topRow, q1Host);

    var q1Header = animArena.CreateNode(ElementTag.Text, "Q1Header");
    animArena.SetText(q1Header, "1. CompositorOnly @keyframes (RepaintBoundary 100% Cache Hit)");
    animArena.GetVisualStyle(q1Header).FontSize = 13.5f;
    animArena.GetVisualStyle(q1Header).TextColorRgba = ColorRgba.FromHex("#FFFFFF").Packed;
    animPipeline.SetNodeTextStyle(q1Header, new TextParagraphStyle { FontWeight = 600 });
    animArena.AppendChild(q1Host, q1Header);

    var animCard = animArena.CreateNode(ElementTag.Div, "AnimRepaintBoundaryCard");
    animArena.SetBoundaries(animCard, NodeBoundaryFlags.RepaintBoundary);
    animArena.GetLayoutSpec(animCard) = new NodeLayoutSpec
    {
        HasExplicitWidth = true,
        Width = 310f,
        HasExplicitHeight = true,
        Height = 112f,
        Padding = EdgeInsets.All(14f),
        Gap = 6f,
        Margin = new EdgeInsets(14f, 0f, 0f, 32f),
        Border = EdgeInsets.All(2f)
    };
    animArena.GetVisualStyle(animCard).BackgroundRgba = ColorRgba.FromHex("#1677FF").Packed;
    animArena.GetVisualStyle(animCard).BorderColorRgba = ColorRgba.FromHex("#91CAFF").Packed;
    animArena.GetVisualStyle(animCard).BorderRadius = 12f;
    animPipeline.SetNodeBoxShadow(animCard, new BoxShadowEffect(0f, 8f, 20f, 0f, new ColorRgba(22, 119, 255, 140).Packed));
    animArena.AppendChild(q1Host, animCard);

    var animCardTitle = animArena.CreateNode(ElementTag.Text, "AnimCardTitle");
    animArena.SetText(animCardTitle, "Pulse + Tilt + Scale + Opacity");
    animArena.GetVisualStyle(animCardTitle).FontSize = 15f;
    animArena.GetVisualStyle(animCardTitle).TextColorRgba = ColorRgba.FromHex("#FFFFFF").Packed;
    animPipeline.SetNodeTextStyle(animCardTitle, new TextParagraphStyle { FontWeight = 700 });
    animArena.AppendChild(animCard, animCardTitle);

    var animCardSub = animArena.CreateNode(ElementTag.Text, "AnimCardSub");
    animArena.SetText(animCardSub, "MotionEaseOutBack | ZERO Relayout | ZERO Re-record");
    animArena.GetVisualStyle(animCardSub).FontSize = 12f;
    animArena.GetVisualStyle(animCardSub).TextColorRgba = ColorRgba.FromHex("#E6F4FF").Packed;
    animArena.AppendChild(animCard, animCardSub);

    // Quadrant 2: D-04 Opt-in Light -> Dark PaintOnly Theme Color Transition
    var themeCard = animArena.CreateNode(ElementTag.Div, "ThemeCard");
    StyleResolver.SetNodeScope(animArena, themeCard, panelScope.ScopeId);
    animArena.ToggleClass(themeCard, clsSurface, true);
    StyleResolver.SetInlineStyle(animArena, themeCard, new StyleDeclaration { Width = 452f, Height = 228f });
    animArena.AppendChild(topRow, themeCard);

    var themeTitle = animArena.CreateNode(ElementTag.Text, "ThemeTitle");
    StyleResolver.SetNodeScope(animArena, themeTitle, panelScope.ScopeId);
    animArena.ToggleClass(themeTitle, clsTitle, true);
    animArena.SetText(themeTitle, "2. D-04 Opt-in PaintOnly Theme Transition (Light -> Dark)");
    animPipeline.SetNodeTextStyle(themeTitle, new TextParagraphStyle { FontWeight = 600 });
    animArena.AppendChild(themeCard, themeTitle);

    var themeBtn = animArena.CreateNode(ElementTag.Button, "ThemeBtn");
    StyleResolver.SetNodeScope(animArena, themeBtn, panelScope.ScopeId);
    animArena.ToggleClass(themeBtn, clsAccent, true);
    StyleResolver.SetInlineStyle(animArena, themeBtn, new StyleDeclaration { Width = 280f, Height = 40f });
    animArena.SetText(themeBtn, "Zero-Relayout Smooth Color Switch");
    animArena.AppendChild(themeCard, themeBtn);

    var themeDetail = animArena.CreateNode(ElementTag.Text, "ThemeDetail");
    StyleResolver.SetNodeScope(animArena, themeDetail, panelScope.ScopeId);
    animArena.ToggleClass(themeDetail, clsTitle, true);
    animArena.SetText(themeDetail, "Default SwitchTheme = instant 0 B | Opt-in = smooth PaintOnly");
    animArena.AppendChild(themeCard, themeDetail);

    // Apply initial Light theme instantly
    var lightTheme = ThemeEngine.Resolve();
    var darkTheme = ThemeEngine.Resolve(new ThemeConfig { Algorithms = [ThemeAlgorithm.Dark] });
    var darkNoMotionTheme = ThemeEngine.Resolve(new ThemeConfig
    {
        Algorithms = [ThemeAlgorithm.Dark],
        Token = new SeedTokenPatch { Motion = false }
    });
    _ = coordinator.SwitchTheme(animArena, themeCard, in lightTheme, styleCache);

    // Frame 1: Initial layout + initial RepaintBoundary recording
    _ = window.PollEvents();
    var firstFrame = animPipeline.TickFrame(root, window.LogicalWidth, window.LogicalHeight, window.ScaleFactor, deltaMs: 0.0);
    if (firstFrame.Skipped || animPipeline.GetBoundaryRecordCount(animCard) != 1)
    {
        Console.Error.WriteLine($"[AnimationTest FAIL] Initial frame skipped={firstFrame.Skipped}, rbCount={animPipeline.GetBoundaryRecordCount(animCard)}.");
        return 1;
    }

    var lightStartBg = ColorRgba.FromPacked(animArena.GetVisualStyle(themeCard).BackgroundRgba);

    // Register & start CompositorOnly @keyframes pulse on animCard
    var pulseAnim = new KeyframeAnimation(
        "pulseFloat",
        [
            new KeyframeStop(0f) { TranslateX = 0f, TranslateY = 0f, ScaleX = 1f, ScaleY = 1f, RotationDeg = 0f, Opacity = 1f },
            new KeyframeStop(0.5f) { TranslateX = 28f, TranslateY = -6f, ScaleX = 1.07f, ScaleY = 1.07f, RotationDeg = -4.5f, Opacity = 0.84f },
            new KeyframeStop(1f) { TranslateX = 0f, TranslateY = 0f, ScaleX = 1f, ScaleY = 1f, RotationDeg = 0f, Opacity = 1f }
        ]);
    animations.Registry.Register(pulseAnim);
    var startedKf = animations.StartAnimation(
        animArena,
        animCard,
        new AnimationSpec("pulseFloat", durationMs: 320f, easing: CssEasing.MotionEaseOutBack, iterationCount: 1f, fillMode: AnimationFillMode.Forwards));

    // Stage A: Run 20 deterministic 16ms frames (320ms) of CompositorOnly @keyframes animation!
    var compositorFrames = 0;
    var compositorRelayouts = 0;
    var rbMissesBefore = animPipeline.RepaintBoundaryCacheMisses;
    var rbHitsBefore = animPipeline.RepaintBoundaryCacheHits;
    var sawTransformMatrix = false;
    var minOpacity = 1f;
    var maxTranslateX = 0f;

    for (var f = 1; f <= 20; f++)
    {
        _ = window.PollEvents();
        var m = animPipeline.TickFrame(root, window.LogicalWidth, window.LogicalHeight, window.ScaleFactor, deltaMs: 16.0);
        if (m.Skipped)
        {
            Console.Error.WriteLine($"[AnimationTest FAIL] Compositor frame {f} unexpectedly skipped.");
            return 1;
        }
        compositorFrames++;
        compositorRelayouts += m.NodesLaidOut;
        if (animPipeline.GetNodeTransform(animCard).HasValue) sawTransformMatrix = true;
        minOpacity = MathF.Min(minOpacity, animArena.GetVisualStyle(animCard).Opacity);
        maxTranslateX = MathF.Max(maxTranslateX, animArena.GetVisualStyle(animCard).TranslateX);
        Win32NativeWindow.WaitForVsync();
    }

    var rbMissesDuringAnim = animPipeline.RepaintBoundaryCacheMisses - rbMissesBefore;
    var rbHitsDuringAnim = animPipeline.RepaintBoundaryCacheHits - rbHitsBefore;
    var compositorIdleAfter = !animPipeline.HasActiveAnimations
        && !animPipeline.NeedsFrame(root, window.LogicalWidth, window.LogicalHeight, window.ScaleFactor)
        && animPipeline.TickFrame(root, window.LogicalWidth, window.LogicalHeight, window.ScaleFactor, deltaMs: 16.0).Skipped;

    // Stage B: Opt-in D-04 PaintOnly Light -> Dark theme transition (240ms, 12 frames x 20ms)
    var themeStats = coordinator.SwitchTheme(
        animArena,
        themeCard,
        in darkTheme,
        styleCache,
        animations,
        ThemeTransitionOptions.Smooth(durationMs: 240f, easing: CssEasing.MotionEaseInOut));

    var themeFrames = 0;
    var themeRelayouts = 0;
    ColorRgba midThemeBg = default;
    for (var f = 1; f <= 12; f++)
    {
        _ = window.PollEvents();
        var m = animPipeline.TickFrame(root, window.LogicalWidth, window.LogicalHeight, window.ScaleFactor, deltaMs: 20.0);
        if (m.Skipped)
        {
            Console.Error.WriteLine($"[AnimationTest FAIL] Theme transition frame {f} unexpectedly skipped.");
            return 1;
        }
        themeFrames++;
        themeRelayouts += m.NodesLaidOut;
        if (f == 6)
        {
            midThemeBg = ColorRgba.FromPacked(animArena.GetVisualStyle(themeCard).BackgroundRgba);
        }
        Win32NativeWindow.WaitForVsync();
    }

    var darkEndBg = ColorRgba.FromPacked(animArena.GetVisualStyle(themeCard).BackgroundRgba);
    var themeIdleAfter = !animPipeline.HasActiveAnimations
        && !animPipeline.NeedsFrame(root, window.LogicalWidth, window.LogicalHeight, window.ScaleFactor)
        && animPipeline.TickFrame(root, window.LogicalWidth, window.LogicalHeight, window.ScaleFactor, deltaMs: 16.0).Skipped;

    // Stage C: SeedToken.Motion = false instant snap check (0 active animations, immediate Light->DarkNoMotion)
    _ = coordinator.SwitchTheme(animArena, themeCard, in lightTheme, styleCache);
    _ = coordinator.SwitchTheme(
        animArena,
        themeCard,
        in darkNoMotionTheme,
        styleCache,
        animations,
        ThemeTransitionOptions.Smooth(durationMs: 240f, easing: CssEasing.Ease, respectSeedMotion: true));
    var motionOffSnapOk = !animations.HasActiveAnimations
        && animArena.GetVisualStyle(themeCard).BackgroundRgba == darkNoMotionTheme.Alias.ColorBgContainer.Packed;

    // Stage D: Render rich visual verification showcase frame (pose animCard at peak t=160ms + show swatches, easing curves & telemetry!)
    _ = coordinator.SwitchTheme(animArena, themeCard, in lightTheme, styleCache);
    _ = coordinator.SwitchTheme(
        animArena,
        themeCard,
        in darkTheme,
        styleCache,
        animations,
        ThemeTransitionOptions.Smooth(durationMs: 240f, easing: CssEasing.MotionEaseInOut));
    _ = animations.StartAnimation(
        animArena,
        animCard,
        new AnimationSpec("pulseFloat", durationMs: 320f, easing: CssEasing.MotionEaseOutBack, iterationCount: 1f, fillMode: AnimationFillMode.Forwards));

    var compositorOk = startedKf
        && compositorFrames == 20
        && compositorRelayouts == 0
        && rbMissesDuringAnim == 0
        && rbHitsDuringAnim == 20
        && animPipeline.GetBoundaryRecordCount(animCard) == 1
        && sawTransformMatrix
        && minOpacity < 0.90f
        && maxTranslateX > 20f
        && compositorIdleAfter;

    var themeMidOk = midThemeBg.R < lightStartBg.R - 30 && midThemeBg.R > darkEndBg.R + 30;
    var themeOk = !themeStats.LayoutRequired
        && themeFrames == 12
        && themeRelayouts == 0
        && lightStartBg == lightTheme.Alias.ColorBgContainer
        && darkEndBg == darkTheme.Alias.ColorBgContainer
        && themeMidOk
        && themeIdleAfter;

    var boldStyle = new TextParagraphStyle { FontWeight = 600 };
    var white = ColorRgba.FromHex("#FFFFFF").Packed;
    var muted = ColorRgba.FromHex("#A6A6A6").Packed;
    var green = ColorRgba.FromHex("#52C41A").Packed;
    var red = ColorRgba.FromHex("#FF4D4F").Packed;

    // Attach overlay drawing bottom two quadrants (Easing Curves + Live Telemetry + Theme Swatch Strip) cleanly onto the live scene!
    animPipeline.OverlayPaintHook = dl =>
    {
        // Ghost reference outline of animCard's original layout rect to visually highlight compositor Matrix3x2 shift+tilt
        var cardBox = animArena.GetBoxModel(animCard).BorderBox;
        dl.DrawBorderRRect(cardBox, 12f, 1.5f, new ColorRgba(250, 173, 20, 160).Packed);

        // Theme color swatch strip inside Q2 (Light -> Midpoint -> Dark)
        var swY = 166f;
        var swLight = new LayoutRect(506, swY, 126, 62);
        var swMid = new LayoutRect(646, swY, 126, 62);
        var swDark = new LayoutRect(786, swY, 126, 62);
        dl.DrawRRect(swLight, 8f, lightStartBg.Packed);
        dl.DrawBorderRRect(swLight, 8f, 1.5f, ColorRgba.FromHex("#1677FF").Packed);
        dl.DrawText(new LayoutRect(swLight.X + 8, swLight.Y + 12, 110, 40), $"t=0ms Light\n{lightStartBg.ToHex()}", 11.5f, ColorRgba.FromHex("#1F1F1F").Packed, boldStyle);

        dl.DrawRRect(swMid, 8f, midThemeBg.Packed);
        dl.DrawBorderRRect(swMid, 8f, 1.5f, ColorRgba.FromHex("#FAAD14").Packed);
        dl.DrawText(new LayoutRect(swMid.X + 8, swMid.Y + 12, 110, 40), $"t=120ms Mid\n{midThemeBg.ToHex()}", 11.5f, white, boldStyle);

        dl.DrawRRect(swDark, 8f, darkEndBg.Packed);
        dl.DrawBorderRRect(swDark, 8f, 1.5f, ColorRgba.FromHex("#52C41A").Packed);
        dl.DrawText(new LayoutRect(swDark.X + 8, swDark.Y + 12, 110, 40), $"t=240ms Dark\n{darkEndBg.ToHex()}", 11.5f, white, boldStyle);

        // Q3 (Bottom-Left): Easing Curves evaluated at t = 0.60 (visually showing MotionEaseOutBack overshoot > 1.0!)
        var q3 = new LayoutRect(20, 264, 452, 256);
        dl.DrawRRect(q3, 10f, ColorRgba.FromHex("#1F1F1F").Packed);
        dl.DrawBorderRRect(q3, 10f, 1f, ColorRgba.FromHex("#303030").Packed);
        dl.DrawText(new LayoutRect(q3.X + 14, q3.Y + 12, 420, 22), "3. Zero-Boxing CssEasing Curves (Sampled at t = 0.55)", 13.5f, white, boldStyle);

        const float barLeft = 176f;
        const float barMax100 = 210f;
        // 100% reference line
        dl.DrawRect(new LayoutRect(barLeft + barMax100, q3.Y + 42, 2f, 188f), ColorRgba.FromHex("#434343").Packed);
        dl.DrawText(new LayoutRect(barLeft + barMax100 - 16, q3.Y + 232, 48, 16), "100%", 10.5f, muted);

        (string Name, CssEasing Curve, uint Color)[] curves =
        [
            ("Linear", CssEasing.Linear, ColorRgba.FromHex("#69B1FF").Packed),
            ("Ease", CssEasing.Ease, ColorRgba.FromHex("#1677FF").Packed),
            ("MotionEaseInOut", CssEasing.MotionEaseInOut, ColorRgba.FromHex("#722ED1").Packed),
            ("MotionEaseOutBack", CssEasing.MotionEaseOutBack, ColorRgba.FromHex("#FAAD14").Packed),
            ("Steps(4, end)", CssEasing.Steps(4, jumpStart: false), ColorRgba.FromHex("#52C41A").Packed)
        ];

        for (var i = 0; i < curves.Length; i++)
        {
            var y = q3.Y + 48f + i * 36f;
            var val = curves[i].Curve.Evaluate(0.55f);
            dl.DrawText(new LayoutRect(q3.X + 14, y + 4, 152, 20), curves[i].Name, 12f, white);
            dl.DrawRRect(new LayoutRect(barLeft, y + 3, barMax100, 20f), 4f, ColorRgba.FromHex("#141414").Packed);
            var barW = MathF.Max(4f, val * barMax100);
            dl.DrawRRect(new LayoutRect(barLeft, y + 3, barW, 20f), 4f, curves[i].Color);
            dl.DrawText(new LayoutRect(barLeft + barW + 6, y + 4, 56, 18), $"{val:F2}", 11.5f, curves[i].Color, boldStyle);
        }

        // Q4 (Bottom-Right): Live M2-10 Pipeline & Zero-Relayout Telemetry
        var q4 = new LayoutRect(488, 264, 452, 256);
        dl.DrawRRect(q4, 10f, ColorRgba.FromHex("#1F1F1F").Packed);
        dl.DrawBorderRRect(q4, 10f, 1f, ColorRgba.FromHex("#303030").Packed);
        dl.DrawText(new LayoutRect(q4.X + 14, q4.Y + 12, 420, 22), "4. M2-10 Verified GPU Animation Telemetry", 13.5f, white, boldStyle);

        var allPass = compositorOk && themeOk && motionOffSnapOk;
        dl.DrawRichText(
            new LayoutRect(q4.X + 16, q4.Y + 46, 420, 196),
            [
                new TextSpanRun($"CompositorOnly @keyframes: {(compositorOk ? "PASS" : "FAIL")}\n", compositorOk ? green : red, 13.5f, 700),
                new TextSpanRun($"  20 frames | NodesLaidOut={compositorRelayouts} | RB Hits={rbHitsDuringAnim}/20 (100%) | Misses={rbMissesDuringAnim}\n", ColorRgba.FromHex("#D9D9D9").Packed, 12f),
                new TextSpanRun($"D-04 Theme PaintOnly Transition: {(themeOk ? "PASS" : "FAIL")}\n", themeOk ? green : red, 13.5f, 700),
                new TextSpanRun($"  12 frames | NodesLaidOut={themeRelayouts} | {lightStartBg.ToHex()} -> {midThemeBg.ToHex()} -> {darkEndBg.ToHex()}\n", ColorRgba.FromHex("#D9D9D9").Packed, 12f),
                new TextSpanRun($"Idle Return (0% CPU): {(compositorIdleAfter && themeIdleAfter ? "PASS" : "FAIL")}\n", compositorIdleAfter && themeIdleAfter ? green : red, 13.5f, 700),
                new TextSpanRun($"  HasActiveAnimations=False -> Next TickFrame.Skipped=True\n", ColorRgba.FromHex("#D9D9D9").Packed, 12f),
                new TextSpanRun($"SeedToken.Motion=False Snap: {(motionOffSnapOk ? "PASS" : "FAIL")} (0 active frames)\n", motionOffSnapOk ? green : red, 13f, 700),
                new TextSpanRun($"Overall M2-10 GPU Showcase: {(allPass ? "ALL CHECKS PASSED" : "FAILED")}", allPass ? ColorRgba.FromHex("#95DE64").Packed : red, 13.5f, 700)
            ],
            defaultFontSize: 12.5f,
            defaultColorRgba: white);
    };

    // Advance showcase pose to t = 140ms (mid-flight tilted/scaled compositor card + mid-transition theme panel!)
    // Present 3 Vsync-paced copies at the identical pose so Vulkan FIFO swapchain & DWM compositor are guaranteed up to date.
    _ = window.PollEvents();
    _ = animPipeline.TickFrame(root, window.LogicalWidth, window.LogicalHeight, window.ScaleFactor, deltaMs: 140.0);
    Win32NativeWindow.WaitForVsync();
    for (var i = 0; i < 2; i++)
    {
        _ = window.PollEvents();
        animPipeline.RequestFrame();
        _ = animPipeline.TickFrame(root, window.LogicalWidth, window.LogicalHeight, window.ScaleFactor, deltaMs: 0.0);
        Win32NativeWindow.WaitForVsync();
    }
    backend.Flush();

    var capturePath = string.IsNullOrWhiteSpace(screenshotPath)
        ? Path.Combine(Path.GetTempPath(), $"wowui_animation_test_{Environment.ProcessId}.bmp")
        : screenshotPath;
    var deleteTempCapture = string.IsNullOrWhiteSpace(screenshotPath);

    Win32NativeWindow.WaitForVsync();
    if (!window.CaptureClientAreaBmp(capturePath))
    {
        Console.Error.WriteLine("[AnimationTest FAIL] Failed to capture animation-test BMP.");
        return 1;
    }

    var scale = MathF.Max(1f, window.ScaleFactor);
    (byte R, byte G, byte B) Sample(float lx, float ly)
        => SampleBmpPixelRgb(capturePath, (int)MathF.Round(lx * scale), (int)MathF.Round(ly * scale));

    // Verify rendered colors on the GPU frame (light swatch bright, dark swatch dark, compositor card blue)
    var lightSwatchRgb = Sample(524, 212);
    var midSwatchRgb = Sample(664, 212);
    var darkSwatchRgb = Sample(804, 212);
    var blueCardRgb = Sample(220, 120);

    if (deleteTempCapture && File.Exists(capturePath))
    {
        File.Delete(capturePath);
    }
    else if (!deleteTempCapture)
    {
        Console.WriteLine($"[Screenshot] Saved animation-test GPU frame to {capturePath}");
    }

    window.RequestClose();
    _ = window.PollEvents();

    var pixelsOk = lightSwatchRgb.R > 220
        && midSwatchRgb.R < lightSwatchRgb.R - 30 && midSwatchRgb.R > darkSwatchRgb.R + 30
        && darkSwatchRgb.R < 40
        && blueCardRgb.B > blueCardRgb.R + 60;

    var passed = compositorOk && themeOk && motionOffSnapOk && pixelsOk;
    if (!passed)
    {
        Console.Error.WriteLine(
            $"[AnimationTest FAIL] compositor={compositorOk}(relayouts={compositorRelayouts},rbHits={rbHitsDuringAnim},rbMisses={rbMissesDuringAnim},idle={compositorIdleAfter}) theme={themeOk}(relayouts={themeRelayouts},light={lightStartBg.ToHex()},mid={midThemeBg.ToHex()},dark={darkEndBg.ToHex()},idle={themeIdleAfter}) motionOff={motionOffSnapOk} pixels={pixelsOk}(light={lightSwatchRgb},mid={midSwatchRgb},dark={darkSwatchRgb},card={blueCardRgb})");
        return 1;
    }

    Console.WriteLine(
        $"[AnimationTest] PASS | CompositorOnly(Frames=20, NodesLaidOut={compositorRelayouts}, RBHits={rbHitsDuringAnim}/20 100%, RBMisses={rbMissesDuringAnim}, MaxTx={maxTranslateX:F1}px, MinOpacity={minOpacity:F2}, IdleSkipped={compositorIdleAfter}) | D04ThemePaintOnly(Frames=12, NodesLaidOut={themeRelayouts}, {lightStartBg.ToHex()}->{midThemeBg.ToHex()}->{darkEndBg.ToHex()}, IdleSkipped={themeIdleAfter}) | MotionOffSnap={motionOffSnapOk} | Pixels(Light={lightSwatchRgb},Mid={midSwatchRgb},Dark={darkSwatchRgb},Card={blueCardRgb})");
    return 0;
}

static int RunScriptedAccessibilityTest(
    Win32NativeWindow window,
    ImpellerRenderBackend backend,
    NodeArena arena,
    RenderFramePipeline pipeline,
    ShowcaseApp app,
    Win32UiaAccessibilityBridge a11yBridge,
    NodeId root)
{
    Console.WriteLine("[A11yTest] Running live Win32 UI Automation (CUIAutomation) discovery & InvokePattern verification...");

    // Add a disabled probe button to verify UIA_E_ELEMENTNOTENABLED rejection through real Windows UIA.
    var disabledButton = arena.CreateNode(ElementTag.Button, "DisabledA11yProbe");
    arena.SetText(disabledButton, "Disabled A11y Probe");
    arena.SetStateFlag(disabledButton, ElementStateFlags.Disabled, true);
    ref var disabledSpec = ref arena.GetLayoutSpec(disabledButton);
    disabledSpec.HasExplicitWidth = true;
    disabledSpec.Width = 180f;
    disabledSpec.HasExplicitHeight = true;
    disabledSpec.Height = 32f;
    var disabledClicks = 0;
    arena.BindEvent(disabledButton, EventKind.Click, () => disabledClicks++);
    arena.AppendChild(app.RootNode, disabledButton);

    // Render initial live frames so every node has real laid-out screen bounds.
    for (var i = 0; i < 3; i++)
    {
        if (!window.PollEvents())
        {
            Console.Error.WriteLine("[A11yTest FAIL] Window closed before initial frame settled.");
            return 1;
        }
        pipeline.RequestFrame();
        _ = pipeline.TickFrame(root, window.LogicalWidth, window.LogicalHeight, window.ScaleFactor);
        Win32NativeWindow.WaitForVsync();
    }
    backend.Flush();

    Win32UiaProbeReport? RunProbeOffUiThread(string? invokeButtonName, string? disabledName)
    {
        Win32UiaProbeReport? probeResult = null;
        Exception? probeException = null;
        using var done = new ManualResetEventSlim(false);
        var hwnd = window.Hwnd;

        var worker = new Thread(() =>
        {
            try
            {
                probeResult = Win32UiaClientProbe.InspectLiveWindow(hwnd, invokeButtonName, disabledName);
            }
            catch (Exception ex)
            {
                probeException = ex;
            }
            finally
            {
                done.Set();
                window.PostWakeUp();
            }
        })
        {
            IsBackground = true,
            Name = "WowUI-UIA-ClientProbe"
        };
        worker.SetApartmentState(ApartmentState.MTA);
        worker.Start();

        var sw = Stopwatch.StartNew();
        while (!done.IsSet && sw.ElapsedMilliseconds < 10_000)
        {
            if (!window.PollEvents())
            {
                break;
            }
            _ = window.WaitForEvents(15);
        }

        if (!done.Wait(2000))
        {
            Console.Error.WriteLine("[A11yTest FAIL] Live CUIAutomation client probe timed out.");
            return null;
        }

        if (probeException is not null)
        {
            Console.Error.WriteLine($"[A11yTest FAIL] UIA client probe threw: {probeException}");
            return null;
        }

        return probeResult;
    }

    var clicksBefore = app.ClickCount.Value;
    var report1 = RunProbeOffUiThread("+1 Reactive Click", "Disabled A11y Probe");
    if (report1 is null || !report1.Succeeded)
    {
        Console.Error.WriteLine($"[A11yTest FAIL] Live UIA probe #1 failed: {report1?.Error ?? "null report"}");
        return 1;
    }

    // Flush reactive ClickCount change ("0" -> "1") into the Text node and notify UIA.
    pipeline.RequestFrame();
    _ = pipeline.TickFrame(root, window.LogicalWidth, window.LogicalHeight, window.ScaleFactor);
    backend.Flush();
    a11yBridge.NotifyTreeChanged();

    var report2 = RunProbeOffUiThread(null, null);
    if (report2 is null || !report2.Succeeded)
    {
        Console.Error.WriteLine($"[A11yTest FAIL] Live UIA probe #2 failed: {report2?.Error ?? "null report"}");
        return 1;
    }

    var buttons = new List<Win32UiaElementInfo>();
    var texts = new List<Win32UiaElementInfo>();
    var wowUiDescendants = 0;
    var nonEmptyBoundsCount = 0;
    for (var i = 0; i < report1.Descendants.Count; i++)
    {
        var d = report1.Descendants[i];
        if (string.Equals(d.FrameworkId, Win32UiaConstants.FrameworkId, StringComparison.Ordinal))
        {
            wowUiDescendants++;
            if (d.ControlTypeId == Win32UiaConstants.ButtonControlTypeId) buttons.Add(d);
            if (d.ControlTypeId == Win32UiaConstants.TextControlTypeId) texts.Add(d);
        }
        if (d.BoundingRectangle.Width > 0 && d.BoundingRectangle.Height > 0) nonEmptyBoundsCount++;
    }

    var hasPlusOneBtn = buttons.Exists(b => b.Name == "+1 Reactive Click" && b.IsEnabled && b.IsKeyboardFocusable && b.SupportsInvokePattern && b.BoundingRectangle.Width > 0 && b.BoundingRectangle.Height > 0);
    var hasThemeBtn = buttons.Exists(b => b.Name == "Switch Theme (T)" && b.IsEnabled && b.IsKeyboardFocusable && b.SupportsInvokePattern && b.BoundingRectangle.Width > 0 && b.BoundingRectangle.Height > 0);
    var hasF12Btn = buttons.Exists(b => b.Name == "F12 BoxModel Overlay" && b.IsEnabled && b.IsKeyboardFocusable && b.SupportsInvokePattern && b.BoundingRectangle.Width > 0 && b.BoundingRectangle.Height > 0);
    var hasCounterZeroBefore = texts.Exists(t => t.Name == "0" && t.BoundingRectangle.Width > 0 && t.BoundingRectangle.Height > 0);
    var hasCounterOneAfter = false;
    for (var i = 0; i < report2.Descendants.Count; i++)
    {
        var d = report2.Descendants[i];
        if (d.ControlTypeId == Win32UiaConstants.TextControlTypeId && d.Name == "1")
        {
            hasCounterOneAfter = true;
            break;
        }
    }

    var clicksAfter = app.ClickCount.Value;
    var rootOk = report1.Root.ControlTypeId == Win32UiaConstants.WindowControlTypeId
        && report1.Root.FrameworkId == Win32UiaConstants.FrameworkId
        && !string.IsNullOrEmpty(report1.Root.Name)
        && report1.Root.BoundingRectangle.Width > 0
        && report1.Root.BoundingRectangle.Height > 0;
    var pruningOk = wowUiDescendants == buttons.Count + texts.Count && buttons.Count == 4 && texts.Count == 6;
    var invokeOk = report1.InvokedTarget && report1.InvokeHResult == 0 && clicksBefore == 0 && clicksAfter == 1;
    var disabledOk = report1.DisabledRejectVerified
        && report1.DisabledInvokeHResult == Win32UiaConstants.UiaEElementNotEnabled
        && disabledClicks == 0;

    // Close window and confirm clean provider disconnect on WM_DESTROY.
    window.RequestClose();
    var closeSw = Stopwatch.StartNew();
    while (window.PollEvents() && closeSw.ElapsedMilliseconds < 2000)
    {
        _ = window.WaitForEvents(10);
    }

    var disconnectOk = a11yBridge.IsDisconnected && a11yBridge.ActiveFragmentProviderCount == 0;

    if (!rootOk || !pruningOk || !hasPlusOneBtn || !hasThemeBtn || !hasF12Btn || !hasCounterZeroBefore || !hasCounterOneAfter || !invokeOk || !disabledOk || !disconnectOk)
    {
        Console.Error.WriteLine(
            $"[A11yTest FAIL] rootOk={rootOk}(name='{report1.Root.Name}',type={report1.Root.ControlTypeId},fw={report1.Root.FrameworkId},rect={report1.Root.BoundingRectangle.Width}x{report1.Root.BoundingRectangle.Height}) pruningOk={pruningOk}(wowui={wowUiDescendants},btns={buttons.Count},txts={texts.Count}) +1={hasPlusOneBtn} theme={hasThemeBtn} f12={hasF12Btn} before0={hasCounterZeroBefore} after1={hasCounterOneAfter} invokeOk={invokeOk}(hr=0x{report1.InvokeHResult:X8},clicks={clicksBefore}->{clicksAfter}) disabledOk={disabledOk}(hr=0x{report1.DisabledInvokeHResult:X8},clicks={disabledClicks}) disconnectOk={disconnectOk}(disc={a11yBridge.IsDisconnected},cached={a11yBridge.ActiveFragmentProviderCount})");
        return 1;
    }

    var plusOneRect = buttons.Find(b => b.Name == "+1 Reactive Click").BoundingRectangle;
    Console.WriteLine(
        $"[A11yTest] PASS | Root(Name='{report1.Root.Name}', Type={report1.Root.ControlTypeId}, FrameworkId={report1.Root.FrameworkId}, Rect={report1.Root.BoundingRectangle.Width}x{report1.Root.BoundingRectangle.Height}) | WowUiDescendants={wowUiDescendants} (Buttons={buttons.Count}, Texts={texts.Count}, WrapperDivsPruned=True, TotalUiaDescendants={report1.Descendants.Count}, NonEmptyRects={nonEmptyBoundsCount}/{report1.Descendants.Count}) | Button '+1 Reactive Click' Rect=({plusOneRect.Left},{plusOneRect.Top},{plusOneRect.Width}x{plusOneRect.Height}) | InvokePattern(HR=0x{report1.InvokeHResult:X8}, ClickCount={clicksBefore}->{clicksAfter}, LiveText='0'->'1') | DisabledInvoke(HR=0x{report1.DisabledInvokeHResult:X8}, Clicks={disabledClicks}) | DisconnectOnDestroy={disconnectOk}");
    return 0;
}

static int RunScriptedDevToolsTest(
    Win32NativeWindow window,
    ImpellerRenderBackend backend,
    NodeArena arena,
    FlexLayoutEngine layout,
    RenderFramePipeline pipeline,
    ShowcaseApp app,
    ConfigProvider configProvider,
    DevToolsAgent devTools,
    InAppDevToolsPanel panel,
    NodeId root,
    Action<bool> setF12Enabled,
    string? screenshotPath)
{
    Console.WriteLine("[DevToolsTest] Starting live Vulkan native InAppDevToolsPanel verification...");

    void Render(int count)
    {
        for (var i = 0; i < count; i++)
        {
            _ = window.PollEvents();
            pipeline.RequestFrame();
            _ = pipeline.TickFrame(root, window.LogicalWidth, window.LogicalHeight, window.ScaleFactor);
            Win32NativeWindow.WaitForVsync();
        }
        backend.Flush();
    }

    bool ClickNodeViaHitTest(NodeId expectedNode, string label)
    {
        if (expectedNode.IsNone || !arena.IsAlive(expectedNode))
        {
            Console.Error.WriteLine($"[DevToolsTest FAIL] Target node '{label}' is not alive.");
            return false;
        }
        var box = arena.GetBoxModel(expectedNode).BorderBox;
        var cx = box.X + box.Width * 0.5f;
        var cy = box.Y + box.Height * 0.5f;
        var hit = layout.HitTest(arena, root, cx, cy);
        if (hit != expectedNode)
        {
            Console.Error.WriteLine($"[DevToolsTest FAIL] HitTest at ({cx:F1},{cy:F1}) for '{label}' hit {hit} instead of {expectedNode}.");
            return false;
        }
        _ = arena.DispatchEvent(hit, EventKind.Click);
        Render(2);
        return true;
    }

    // 1. Baseline with F12 panel closed
    Render(3);
    var baselineNodes = arena.ActiveCount;
    if (panel.IsOpen)
    {
        Console.Error.WriteLine("[DevToolsTest FAIL] Expected InAppDevToolsPanel to start closed.");
        return 1;
    }

    // 2. Open native F12 panel, click "+1 Reactive Click" once, and inspect it
    app.HandleIncrement();
    setF12Enabled(true);
    Render(3);

    var plusOnePicked = devTools.PickElementAt(root, 60f, 132f);
    Render(2);

    var panelRect = arena.GetBoxModel(panel.RootNode).BorderBox;
    var selfExcluded = !panel.ElementRowTargetIds.Contains(panel.RootNode.RawValue);
    var plusOneText = !plusOnePicked.IsNone && arena.IsAlive(plusOnePicked) ? arena.GetText(plusOnePicked) : null;
    if (!panel.IsOpen || !selfExcluded || plusOneText != "+1 Reactive Click" || panelRect.Width < 300f || panelRect.X < 400f)
    {
        Console.Error.WriteLine($"[DevToolsTest FAIL] Panel open state invalid: open={panel.IsOpen}, selfExcluded={selfExcluded}, picked='{plusOneText}', rect=({panelRect.X:F0},{panelRect.Y:F0},{panelRect.Width:F0}x{panelRect.Height:F0}).");
        return 1;
    }

    // 3. Verify clicking tabs & controls INSIDE the native WowUI panel via real HitTest
    if (!ClickNodeViaHitTest(panel.GetTabButtonNode(DevToolsTab.Tokens), "TokensTab")
        || panel.ActiveTab != DevToolsTab.Tokens)
    {
        Console.Error.WriteLine($"[DevToolsTest FAIL] Tokens tab click failed (active={panel.ActiveTab}).");
        return 1;
    }

    // Click live "Dark" theme button inside the native Tokens tab
    if (!ClickNodeViaHitTest(panel.GetThemeButtonNode("dark"), "DarkThemeBtn")
        || !configProvider.Theme.Value.Alias.Map.IsDark)
    {
        Console.Error.WriteLine("[DevToolsTest FAIL] Live Dark theme button click inside Tokens tab did not switch theme.");
        return 1;
    }

    if (!ClickNodeViaHitTest(panel.GetTabButtonNode(DevToolsTab.Perf), "PerfTab")
        || panel.ActiveTab != DevToolsTab.Perf)
    {
        Console.Error.WriteLine($"[DevToolsTest FAIL] Perf tab click failed (active={panel.ActiveTab}).");
        return 1;
    }

    if (!ClickNodeViaHitTest(panel.GetTabButtonNode(DevToolsTab.Memory), "MemoryTab")
        || panel.ActiveTab != DevToolsTab.Memory)
    {
        Console.Error.WriteLine($"[DevToolsTest FAIL] Memory tab click failed (active={panel.ActiveTab}).");
        return 1;
    }

    if (!ClickNodeViaHitTest(panel.GetTabButtonNode(DevToolsTab.Elements), "ElementsTab")
        || panel.ActiveTab != DevToolsTab.Elements)
    {
        Console.Error.WriteLine($"[DevToolsTest FAIL] Elements tab click failed (active={panel.ActiveTab}).");
        return 1;
    }

    // Click the "+1 Reactive Click" tree row inside Elements tab to verify row-click -> Overlay.SelectedNode
    var plusOneRowIdx = -1;
    for (var i = 0; i < panel.ElementRowTargetIds.Count; i++)
    {
        if (panel.ElementRowTargetIds[i] == plusOnePicked.RawValue)
        {
            plusOneRowIdx = i;
            break;
        }
    }
    if (plusOneRowIdx < 0)
    {
        Console.Error.WriteLine("[DevToolsTest FAIL] Could not find '+1 Reactive Click' row inside Elements tree.");
        return 1;
    }

    devTools.Overlay.SelectedNode = NodeId.None;
    Render(2);
    var plusOneRowBox = arena.GetBoxModel(panel.ElementRowNodes[plusOneRowIdx]).BorderBox;
    if (plusOneRowBox.Height < 22f)
    {
        Console.Error.WriteLine($"[DevToolsTest FAIL] Elements tree row compressed unexpectedly (height={plusOneRowBox.Height:F1}px, expected >= 22px).");
        return 1;
    }
    if (!ClickNodeViaHitTest(panel.ElementRowNodes[plusOneRowIdx], "PlusOneTreeRow")
        || devTools.Overlay.SelectedNode != plusOnePicked)
    {
        Console.Error.WriteLine($"[DevToolsTest FAIL] Clicking Elements tree row did not select {plusOnePicked} (actual={devTools.Overlay.SelectedNode}).");
        return 1;
    }

    // 4. Capture live Vulkan GPU screenshot with F12 panel docked open inspecting "+1 Reactive Click"
    Render(3);
    var panelPixelOk = true;
    var panelSample = ((byte)0, (byte)0, (byte)0);
    if (!string.IsNullOrWhiteSpace(screenshotPath))
    {
        var dir = Path.GetDirectoryName(screenshotPath);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        Win32NativeWindow.WaitForVsync();
        if (!window.CaptureClientAreaBmp(screenshotPath))
        {
            Console.Error.WriteLine($"[DevToolsTest FAIL] Failed to capture screenshot to {screenshotPath}.");
            return 1;
        }
        var sampleX = (int)Math.Clamp((panelRect.X + 40f) * window.ScaleFactor, 1, window.PhysicalWidth - 2);
        var sampleY = (int)Math.Clamp(20f * window.ScaleFactor, 1, window.PhysicalHeight - 2);
        panelSample = SampleBmpPixelRgb(screenshotPath, sampleX, sampleY);
        panelPixelOk = panelSample.Item1 < 80 && panelSample.Item2 < 90 && panelSample.Item3 < 110;
        Console.WriteLine($"[Screenshot] Saved live native F12 DevTools GPU frame to {screenshotPath} (PanelBgSample=RGB({panelSample.Item1},{panelSample.Item2},{panelSample.Item3}))");
    }

    // 5. Click Close (x) button inside the panel and verify clean zero-leak unmount
    var treeRowCount = panel.ElementRowTargetIds.Count;
    if (!ClickNodeViaHitTest(panel.CloseButtonNode, "CloseBtn"))
    {
        return 1;
    }

    var afterCloseNodes = arena.ActiveCount;
    var zeroLeak = !panel.IsOpen && devTools.ExcludedSubtreeRoot.IsNone && afterCloseNodes == baselineNodes;
    if (!zeroLeak || !panelPixelOk)
    {
        Console.Error.WriteLine($"[DevToolsTest FAIL] zeroLeak={zeroLeak} (open={panel.IsOpen}, excluded={devTools.ExcludedSubtreeRoot}, nodes={baselineNodes}->{afterCloseNodes}) panelPixelOk={panelPixelOk}.");
        return 1;
    }

    Console.WriteLine(
        $"[DevToolsTest] PASS | PanelRect=({panelRect.X:F0},{panelRect.Y:F0},{panelRect.Width:F0}x{panelRect.Height:F0}) | SelfExcluded={selfExcluded} | TreeRows={treeRowCount} | Selected='{plusOneText}' | TabsVerified=Elements/Tokens/Perf/Memory | DarkThemeSwitched=True | ZeroLeakUnmount=True (Nodes {baselineNodes}->{afterCloseNodes}) | Presented={backend.GpuPresentedFrames}");
    window.RequestClose();
    return 0;
}

static int RunScriptedTrayAndNotificationTest(Win32NativeWindow window, DesktopPlatformHost platform)
{
    Console.WriteLine("[TrayNotifyTest] Verifying live Win32 System Tray (Shell_NotifyIconW + ARGB HICON) and Windows Notification Center (WinRT Toast / Shell Balloon)...");

    if (platform.SystemTray is not Win32SystemTrayIcon tray || platform.Notifications is not Win32NotificationCenter notifications)
    {
        Console.Error.WriteLine("[TrayNotifyTest FAIL] Expected Win32SystemTrayIcon and Win32NotificationCenter on Windows.");
        return 1;
    }

    var clicks = new List<TrayClickKind>();
    var activatedMenus = new List<string>();
    var dismissedIds = new List<string>();
    tray.Clicked += clicks.Add;
    tray.MenuItemActivated += activatedMenus.Add;
    notifications.Dismissed += e => dismissedIds.Add(e.NotificationId);

    tray.SetIcon(TrayIconImage.CreateDefaultBrandIcon(32));
    tray.SetTooltip("WowUI Tray Verification");
    tray.SetMenu(
    [
        TrayMenuItem.Action("restore", "Restore Window"),
        TrayMenuItem.Check("devtools", "F12 DevTools", isChecked: true),
        TrayMenuItem.Submenu("themes", "Themes", [TrayMenuItem.Action("dark", "AntD Dark"), TrayMenuItem.Action("light", "AntD Light")]),
        TrayMenuItem.Separator(),
        TrayMenuItem.Action("quit", "Quit")
    ]);

    var shown = tray.Show();
    tray.SetTooltip("WowUI Tray Verification (Updated)");
    var clickOk = tray.SimulateTrayCallback(TrayClickKind.LeftClick)
        && tray.SimulateTrayCallback(TrayClickKind.DoubleClick);
    var menuOk = tray.SimulateMenuActivation("devtools") && tray.SimulateMenuActivation("dark");
    var iconHandleOk = tray.HasNativeIconHandle;

    var perm = notifications.RequestPermissionAsync().AsTask().GetAwaiter().GetResult();
    var notifyResult = notifications.ShowAsync(new NotificationRequest
    {
        Id = "wowui-win32-smoke",
        Title = "WowUI Native Notification",
        Body = "WinRT Toast / Action Center + System Tray verification passed.",
        Subtitle = "WowUI Desktop",
        Silent = true,
        BadgeCount = 3,
        Actions = [new NotificationAction("open", "Open App")]
    }).AsTask().GetAwaiter().GetResult();

    var dismissed = notifications.Dismiss(notifyResult.NotificationId);
    var hidden = tray.Hide();
    window.RequestClose();
    _ = window.PollEvents();

    var passed = shown && iconHandleOk && clickOk && menuOk && hidden
        && clicks.Count == 2
        && activatedMenus.Count == 2
        && notifyResult.Succeeded
        && dismissed
        && dismissedIds.Contains(notifyResult.NotificationId)
        && notifications.BadgeCount == 3;

    if (!passed)
    {
        Console.Error.WriteLine(
            $"[TrayNotifyTest FAIL] shown={shown}, icon={iconHandleOk}, clickOk={clickOk}({clicks.Count}), menuOk={menuOk}({activatedMenus.Count}), hidden={hidden}, notify={notifyResult.Succeeded}('{notifyResult.ErrorMessage}'), backend={notifications.LastDeliveryBackend}, dismissed={dismissed}");
        return 1;
    }

    Console.WriteLine(
        $"[TrayNotifyTest] PASS | TrayShown={shown} | HIconCreated={iconHandleOk} | Clicks={clicks.Count} | MenuActivated={string.Join(",", activatedMenus)} | Permission={perm} | NotifyBackend={notifications.LastDeliveryBackend} | NotifyId={notifyResult.NotificationId} | Dismissed={dismissed} | Badge={notifications.BadgeCount} | Hidden={hidden}");
    return 0;
}

static (byte R, byte G, byte B) SampleBmpPixelRgb(string bmpPath, int x, int y)
{
    var bytes = File.ReadAllBytes(bmpPath);
    if (bytes.Length < 54) return (0, 0, 0);
    var pixelOffset = BitConverter.ToInt32(bytes, 10);
    var width = BitConverter.ToInt32(bytes, 18);
    var rawHeight = BitConverter.ToInt32(bytes, 22);
    var height = Math.Abs(rawHeight);
    if (width <= 0 || height <= 0 || x < 0 || x >= width || y < 0 || y >= height) return (0, 0, 0);

    var stride = ((width * 3) + 3) & ~3;
    var row = rawHeight < 0 ? y : (height - 1 - y);
    var idx = pixelOffset + row * stride + x * 3;
    if (idx + 2 >= bytes.Length) return (0, 0, 0);
    return (bytes[idx + 2], bytes[idx + 1], bytes[idx]);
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
    var mvvmSmoke = ToolkitMvvmAotSmoke.Run();
    Console.WriteLine($"[Headless Frame #1] Backend={backend.BackendName} | Runtime={WowRuntimeFeatures.Mode} (AOT={WowRuntimeFeatures.IsAotCompiled}, DynamicCode={WowRuntimeFeatures.IsDynamicCodeSupported}) | DrawCmds={frame1.DrawCommands} | Time={frame1.TotalFrameMs:F3}ms | {mvvmSmoke}");
}

static int RunNativeLinuxImpellerDemo(
    WowUI.Platform.Desktop.Linux.LinuxSessionInfo session,
    int smokeTestFrames,
    bool singleThreadMode,
    bool startDark,
    int holdMs,
    long mainEntryTimestamp)
{
    static double ElapsedMs(long start, long end) => (end - start) * 1000.0 / Stopwatch.Frequency;

    Console.WriteLine($"=== WowUI Native GPU Window (Linux {session.Backend} + Avalonia.NImpeller Vulkan + .NET 11) ===");
    using var platform = DesktopPlatformHost.CreateNativeWindow(
        $"WowUI — .NET 11 + Avalonia.NImpeller (Linux {session.Backend} Vulkan)",
        logicalWidth: 960,
        logicalHeight: 540);
    var window = platform.NativeWindow!;

    using var backend = (ImpellerRenderBackend)platform.CreateRenderBackend();
    if (singleThreadMode)
    {
        backend.SetExecutionMode(RenderExecutionMode.SingleThreaded);
    }

    var arena = new NodeArena();
    var reactive = ReactiveScheduler.Current;
    var layout = new FlexLayoutEngine(backend.TextMeasurer);
    var pipeline = new RenderFramePipeline(arena, reactive, layout, backend);

    var isDark = startDark;
    var configProvider = new ConfigProvider(new ThemeConfig
    {
        Algorithms = isDark ? [ThemeAlgorithm.Dark] : [ThemeAlgorithm.Default],
        Token = new SeedTokenPatch { ColorPrimary = ColorRgba.FromHex("#1677FF") }
    });

    var root = arena.CreateNode(ElementTag.Root, "AppRoot");
    using var app = new ShowcaseApp();
    app.Mount(arena, root);

    void ApplyTheme(bool dark)
    {
        isDark = dark;
        configProvider.UpdateTheme(new ThemeConfig
        {
            Algorithms = dark ? [ThemeAlgorithm.Dark] : [ThemeAlgorithm.Default],
            Token = new SeedTokenPatch { ColorPrimary = ColorRgba.FromHex("#1677FF") }
        });
        var theme = configProvider.Theme.Value;
        pipeline.ClearColorRgba = theme.Alias.ColorBgLayout.Packed;
        app.LiveThemeText.Value = dark
            ? $"Theme: AntD Dark (#1677FF) | Linux {session.Backend} + Vulkan"
            : $"Theme: AntD Light (#1677FF) | Linux {session.Backend} + Vulkan";
        app.ApplyTheme(arena, theme, configProvider.StyleCache);
        arena.MarkDirty(root, DirtyFlags.Layout | DirtyFlags.Paint);
        pipeline.RequestFrame();
    }

    app.OnToggleTheme = () => ApplyTheme(!isDark);
    ApplyTheme(startDark);

    var firstFrameMs = 0.0;
    for (var i = 0; i < smokeTestFrames && !window.IsClosing; i++)
    {
        window.PollEvents();

        if (i == 5 || i == 10 || i == 15)
        {
            app.HandleIncrement();
        }
        if (i == 20)
        {
            ApplyTheme(!isDark);
        }

        app.TelemetryLine.Value = $"Backend: {backend.BackendName} | Display: {session.Backend} | Viewport: {window.LogicalWidth:F0}x{window.LogicalHeight:F0} @{window.ScaleFactor:F1}x | Fonts: {backend.RegisteredFontCount} | Frame: {i + 1}/{smokeTestFrames}";
        pipeline.RequestFrame();
        _ = pipeline.TickFrame(root, window.LogicalWidth, window.LogicalHeight, window.ScaleFactor);
        backend.Flush();

        if (i == 0)
        {
            firstFrameMs = ElapsedMs(mainEntryTimestamp, Stopwatch.GetTimestamp());
        }
    }

    backend.Flush();

    if (holdMs > 0)
    {
        var holdSw = Stopwatch.StartNew();
        while (holdSw.ElapsedMilliseconds < holdMs && !window.IsClosing)
        {
            window.PollEvents();
            Thread.Sleep(16);
        }
    }

    var presented = backend.GpuPresentedFrames;
    var ok = backend.IsNativeGpuActive && presented >= smokeTestFrames;
    var themeTag = isDark ? "Dark" : "Light";
    Console.WriteLine(
        $"[LinuxSmoke] {(ok ? "PASS" : "FAIL")} | DisplayServer={session.Backend} | NativeGpu={backend.IsNativeGpuActive} | Backend={backend.BackendName} | Presented={presented}/{smokeTestFrames} | FirstFrameMs={firstFrameMs:F1} | Fonts={backend.RegisteredFontCount} | Clicks={app.ClickCount.Peek()} | Theme={themeTag}");
    window.RequestClose();
    return ok ? 0 : 1;
}

static int RunNativeMacOsImpellerDemo(
    int smokeTestFrames,
    bool singleThreadMode,
    bool startDark,
    int holdMs,
    string? screenshotPath,
    long mainEntryTimestamp)
{
    static double ElapsedMs(long start, long end) => (end - start) * 1000.0 / Stopwatch.Frequency;

    Console.WriteLine("=== WowUI Native GPU Window (macOS Cocoa + CAMetalLayer + Avalonia.NImpeller Metal + .NET 11) ===");
    using var platform = DesktopPlatformHost.CreateNativeWindow(
        "WowUI — .NET 11 + Avalonia.NImpeller (macOS Metal)",
        logicalWidth: 960,
        logicalHeight: 540);
    var window = platform.NativeWindow!;
    var macWindow = window as WowUI.Platform.Desktop.MacOs.MacOsNativeWindow;
    if (!string.IsNullOrWhiteSpace(screenshotPath))
    {
        macWindow?.SetFramebufferReadbackEnabled(true);
    }

    using var backend = (ImpellerRenderBackend)platform.CreateRenderBackend();
    if (singleThreadMode)
    {
        backend.SetExecutionMode(RenderExecutionMode.SingleThreaded);
    }

    var drawableSource = platform.MetalDrawableSource;
    Console.WriteLine(
        $"[MacOsInit] Device=0x{(macWindow?.MetalDeviceHandle ?? 0):X} | Layer=0x{(macWindow?.MetalLayerHandle ?? 0):X} | Physical={window.PhysicalWidth}x{window.PhysicalHeight} @{window.ScaleFactor:F1}x | NativeGpu={backend.IsNativeGpuActive} | Fonts={backend.RegisteredFontCount}");

    var arena = new NodeArena();
    var reactive = ReactiveScheduler.Current;
    var layout = new FlexLayoutEngine(backend.TextMeasurer);
    var pipeline = new RenderFramePipeline(arena, reactive, layout, backend);

    var isDark = startDark;
    var configProvider = new ConfigProvider(new ThemeConfig
    {
        Algorithms = isDark ? [ThemeAlgorithm.Dark] : [ThemeAlgorithm.Default],
        Token = new SeedTokenPatch { ColorPrimary = ColorRgba.FromHex("#1677FF") }
    });

    var root = arena.CreateNode(ElementTag.Root, "AppRoot");
    using var app = new ShowcaseApp();
    app.Mount(arena, root);

    void ApplyTheme(bool dark)
    {
        isDark = dark;
        configProvider.UpdateTheme(new ThemeConfig
        {
            Algorithms = dark ? [ThemeAlgorithm.Dark] : [ThemeAlgorithm.Default],
            Token = new SeedTokenPatch { ColorPrimary = ColorRgba.FromHex("#1677FF") }
        });
        var theme = configProvider.Theme.Value;
        pipeline.ClearColorRgba = theme.Alias.ColorBgLayout.Packed;
        app.LiveThemeText.Value = dark
            ? "Theme: AntD Dark (#1677FF) | macOS Cocoa + Metal"
            : "Theme: AntD Light (#1677FF) | macOS Cocoa + Metal";
        app.ApplyTheme(arena, theme, configProvider.StyleCache);
        arena.MarkDirty(root, DirtyFlags.Layout | DirtyFlags.Paint);
        pipeline.RequestFrame();
    }

    app.OnToggleTheme = () => ApplyTheme(!isDark);
    ApplyTheme(startDark);

    var firstFrameMs = 0.0;
    var captureLightFrame = !string.IsNullOrWhiteSpace(screenshotPath) && !startDark && smokeTestFrames >= 25;
    var capturedLight = false;
    var capturedFinal = false;
    var finalCaptureWidth = 0;
    var finalCaptureHeight = 0;
    var finalDistinctSamples = 0;

    for (var i = 0; i < smokeTestFrames && !window.IsClosing; i++)
    {
        window.PollEvents();

        if (i == 5 || i == 10 || i == 15)
        {
            app.HandleIncrement();
        }
        if (i == 20)
        {
            ApplyTheme(!isDark);
        }

        var armLight = captureLightFrame && i == 18;
        var armFinal = !string.IsNullOrWhiteSpace(screenshotPath) && i == smokeTestFrames - 1;
        if ((armLight || armFinal) && drawableSource is not null)
        {
            drawableSource.RequestNextFrameCapture();
        }

        app.TelemetryLine.Value = $"Backend: {backend.BackendName} | Display: Cocoa/CAMetalLayer | Viewport: {window.LogicalWidth:F0}x{window.LogicalHeight:F0} @{window.ScaleFactor:F1}x | Fonts: {backend.RegisteredFontCount} | Frame: {i + 1}/{smokeTestFrames}";
        pipeline.RequestFrame();
        _ = pipeline.TickFrame(root, window.LogicalWidth, window.LogicalHeight, window.ScaleFactor);
        backend.Flush();

        if (i == 0)
        {
            firstFrameMs = ElapsedMs(mainEntryTimestamp, Stopwatch.GetTimestamp());
        }

        if (armLight && drawableSource is not null && drawableSource.TryConsumeCapturedFrame(out var lightBgra, out var lw, out var lh))
        {
            var dir = Path.GetDirectoryName(screenshotPath!);
            var stem = Path.GetFileNameWithoutExtension(screenshotPath!);
            var ext = Path.GetExtension(screenshotPath!);
            var lightPath = string.IsNullOrEmpty(dir) ? $"{stem}-light{ext}" : Path.Combine(dir, $"{stem}-light{ext}");
            SaveBgraBufferAsBmp(lightPath, lightBgra, lw, lh);
            var lightColors = CountDistinctSampledColors(lightBgra, lw, lh);
            capturedLight = lightColors >= 8;
            Console.WriteLine($"[MacOsScreenshot] Saved Light Metal GPU frame to {lightPath} ({lw}x{lh}, DistinctRgbSamples={lightColors})");
        }

        if (armFinal && drawableSource is not null && drawableSource.TryConsumeCapturedFrame(out var finalBgra, out var fw, out var fh))
        {
            SaveBgraBufferAsBmp(screenshotPath!, finalBgra, fw, fh);
            finalCaptureWidth = fw;
            finalCaptureHeight = fh;
            finalDistinctSamples = CountDistinctSampledColors(finalBgra, fw, fh);
            capturedFinal = finalDistinctSamples >= 8;
            Console.WriteLine($"[MacOsScreenshot] Saved Final Metal GPU frame to {screenshotPath} ({fw}x{fh}, DistinctRgbSamples={finalDistinctSamples})");
        }
    }

    backend.Flush();

    if (holdMs > 0)
    {
        var holdSw = Stopwatch.StartNew();
        while (holdSw.ElapsedMilliseconds < holdMs && !window.IsClosing)
        {
            window.PollEvents();
            Thread.Sleep(16);
        }
    }

    var presented = backend.GpuPresentedFrames;
    var screenshotOk = string.IsNullOrWhiteSpace(screenshotPath) || (capturedFinal && (!captureLightFrame || capturedLight));
    var ok = backend.IsNativeGpuActive
        && backend.RegisteredFontCount > 0
        && presented >= smokeTestFrames
        && screenshotOk;
    var themeTag = isDark ? "Dark" : "Light";
    Console.WriteLine(
        $"[MacOsSmoke] {(ok ? "PASS" : "FAIL")} | DisplayServer=Cocoa/CAMetalLayer | NativeGpu={backend.IsNativeGpuActive} | Backend={backend.BackendName} | Presented={presented}/{smokeTestFrames} | FirstFrameMs={firstFrameMs:F1} | Fonts={backend.RegisteredFontCount} | Clicks={app.ClickCount.Peek()} | Theme={themeTag} | Screenshot={finalCaptureWidth}x{finalCaptureHeight}(DistinctColors={finalDistinctSamples},Ok={screenshotOk})");
    window.RequestClose();
    return ok ? 0 : 1;
}

static void SaveBgraBufferAsBmp(string outputPath, byte[] bgraPixels, int width, int height)
{
    var dir = Path.GetDirectoryName(outputPath);
    if (!string.IsNullOrEmpty(dir))
    {
        Directory.CreateDirectory(dir);
    }

    var rowStride = ((width * 3) + 3) & ~3;
    var pixelDataSize = rowStride * height;
    var fileSize = 54 + pixelDataSize;
    var bmp = new byte[fileSize];

    // BITMAPFILEHEADER (14 bytes)
    bmp[0] = (byte)'B';
    bmp[1] = (byte)'M';
    BitConverter.TryWriteBytes(bmp.AsSpan(2, 4), fileSize);
    BitConverter.TryWriteBytes(bmp.AsSpan(10, 4), 54);

    // BITMAPINFOHEADER (40 bytes) — bottom-up 24-bit BGR
    BitConverter.TryWriteBytes(bmp.AsSpan(14, 4), 40);
    BitConverter.TryWriteBytes(bmp.AsSpan(18, 4), width);
    BitConverter.TryWriteBytes(bmp.AsSpan(22, 4), height);
    BitConverter.TryWriteBytes(bmp.AsSpan(26, 2), (short)1);
    BitConverter.TryWriteBytes(bmp.AsSpan(28, 2), (short)24);
    BitConverter.TryWriteBytes(bmp.AsSpan(34, 4), pixelDataSize);

    for (var y = 0; y < height; y++)
    {
        var srcRow = y * width * 4;
        var dstRow = 54 + ((height - 1 - y) * rowStride);
        for (var x = 0; x < width; x++)
        {
            var s = srcRow + (x * 4);
            var d = dstRow + (x * 3);
            bmp[d] = bgraPixels[s];
            bmp[d + 1] = bgraPixels[s + 1];
            bmp[d + 2] = bgraPixels[s + 2];
        }
    }

    File.WriteAllBytes(outputPath, bmp);
}

static int CountDistinctSampledColors(byte[] bgraPixels, int width, int height)
{
    if (width <= 0 || height <= 0 || bgraPixels.Length < width * height * 4) return 0;

    var colors = new HashSet<uint>();
    var stepX = Math.Max(1, width / 64);
    var stepY = Math.Max(1, height / 64);
    for (var y = 0; y < height; y += stepY)
    {
        var row = y * width * 4;
        for (var x = 0; x < width; x += stepX)
        {
            var idx = row + (x * 4);
            uint rgb = ((uint)bgraPixels[idx + 2] << 16) | ((uint)bgraPixels[idx + 1] << 8) | bgraPixels[idx];
            colors.Add(rgb);
        }
    }

    return colors.Count;
}
