using Microsoft.Extensions.DependencyInjection;
using WowUI.ArcDesign;
using WowUI.Demo.R3Arc;
using WowUI.Demo.R3Arc.Components;
using WowUI.Demo.R3Arc.Services;
using WowUI.Demo.R3Arc.ViewModels;
using WowUI.Desktop;
using WowUI.Platform.Desktop;
using WowUI.Core;
using WowUI.Reactive.R3;
using WowUI.Rendering.Impeller;

// Zero-argument interactive launch: every theme, accent, corner, tab, FPS, render-thread,
// multi-window, latency, screenshot, and F12 DevTools toggle lives directly in the UI.
// Automated --headless / --smoke-test / --screenshot flags remain supported by WowUIDesktopApplication.
var builder = WowUIDesktopApplication.CreateSlimBuilder(args);
builder.Window.Title = "WowUI · R3 Reactive Lab (WowUI.Reactive.R3 + WowUI.ArcDesign)";
builder.Window.Width = 1320;
builder.Window.Height = 860;
builder.Window.MinWidth = 1020f;
builder.Window.MinHeight = 660f;

// 1. Register first-class R3 reactive runtime (per-window WowUiR3FrameProvider + automatic host frame driver).
builder.UseR3();

// 2. Register ArcDesign component library & theme provider (switchable live inside the UI).
builder.UseArcDesign(o => o.Theme = new ArcThemeConfig
{
    Appearance = ArcAppearance.Light,
    Density = ArcDensity.Default,
    Accent = ArcAccentPreset.Blue,
    CornerStyle = ArcCornerStyle.AntD
});

// 3. Register Debug F12 DevTools (physically absent from Release builds; zero-byte trimmed in AOT).
builder.UseDeveloperTools(enableHotReload: false);

// 4. Register pure-R3 ViewModel and services via standard Microsoft.Extensions.DependencyInjection.
builder.Services.AddSingleton<R3LabViewModel>();
builder.Services.AddSingleton<CatalogSearchService>();

using var app = builder.Build();
return app.Run(app.Options.Headless ? RunHeadless : RunWindow);

int RunWindow(WowUIDesktopSession session)
{
    var workbench = ActivatorUtilities.CreateInstance<R3ArcWorkbench>(app.Services);
    int[] fpsPresets =
    [
        WowUIDesktopOptions.VSyncFps,
        60,
        120,
        144,
        240,
        WowUIDesktopOptions.UncappedFps
    ];
    var secondaryCounter = 0;

    void SyncRuntimeControls()
    {
        var fpsLabel = WowUIDesktopOptions.FormatTargetFps(session.TargetFps);
        var impeller = session.Backend as ImpellerRenderBackend;
        var isSingle = impeller is { ExecutionMode: RenderExecutionMode.SingleThreaded };
        var execLabel = impeller is not null
            ? (isSingle ? "SingleThread" : "DualThread")
            : session.Backend.BackendName;

        workbench.TargetFpsLabel = fpsLabel;
        workbench.IsCustomFps = session.TargetFps != WowUIDesktopOptions.VSyncFps;
        workbench.ExecutionModeLabel = execLabel;
        workbench.IsSingleThreaded = isSingle;
    }

    workbench.ShowRuntimeControls = true;
    workbench.IsDevToolsAvailable = session.DeveloperTools is { IsDevToolsEnabled: true };
    workbench.ThemeChanged = () =>
    {
        session.Context.InvalidateTheme();
        session.Pipeline.RequestFrame();
    };
    workbench.OnCycleTargetFps = () =>
    {
        var idx = Array.IndexOf(fpsPresets, session.TargetFps);
        var next = fpsPresets[(idx + 1) % fpsPresets.Length];
        session.SetTargetFps(next);
        SyncRuntimeControls();
        workbench.RuntimeStatusBanner = $"Target FPS switched -> {WowUIDesktopOptions.FormatTargetFps(next)}";
        session.Pipeline.RequestFrame();
    };
    workbench.OnToggleExecutionMode = () =>
    {
        if (session.Backend is ImpellerRenderBackend impeller)
        {
            var next = impeller.ExecutionMode == RenderExecutionMode.SingleThreaded
                ? RenderExecutionMode.DualThreadPipelined
                : RenderExecutionMode.SingleThreaded;
            impeller.SetExecutionMode(next);
            SyncRuntimeControls();
            workbench.RuntimeStatusBanner = $"Impeller execution mode switched -> {workbench.ExecutionModeLabel}";
            session.Pipeline.RequestFrame();
        }
    };
    workbench.OnOpenSecondaryWindow = () =>
    {
        var num = ++secondaryCounter;
        var title = $"R3 Isolated Window #{num}";
        _ = app.Windows.OpenWindow(
            sp =>
            {
                var view = ActivatorUtilities.CreateInstance<R3SecondaryWindowView>(sp);
                view.WindowLabel = title;
                return view;
            },
            new WowUIWindowOpenOptions
            {
                Title = title,
                Width = 560,
                Height = 380,
                MinWidth = 460f,
                MinHeight = 320f,
                Owner = session,
                CenterOnScreen = false
            });
        workbench.RuntimeStatusBanner = $"Opened '{title}' with its own isolated WowUiR3FrameProvider & ReactiveScheduler.";
        session.Pipeline.RequestFrame();
    };
    workbench.OnCaptureScreenshot = () =>
    {
        if (OperatingSystem.IsWindows() && session.Window is Win32NativeWindow win32)
        {
            var dir = Path.GetFullPath(Path.Combine("artifacts", "verify"));
            Directory.CreateDirectory(dir);
            var file = Path.Combine(dir, $"r3arc-live-{workbench.ActiveTabKey}-{DateTime.Now:HHmmss}.bmp");
            session.Backend.Flush();
            Win32NativeWindow.WaitForVsync();
            var ok = win32.CaptureClientAreaBmp(file);
            workbench.RuntimeStatusBanner = ok
                ? $"Live GPU screenshot saved to {file}"
                : $"Screenshot capture failed for {file}";
        }
        else
        {
            workbench.RuntimeStatusBanner = "Live client-area BMP capture is only supported on native Windows windows.";
        }
        session.Pipeline.RequestFrame();
    };
    workbench.OnToggleDevTools = () =>
    {
        session.DeveloperTools?.ToggleDevTools();
        session.Pipeline.RequestFrame();
    };

    session.Mount(workbench, ownsComponent: true);
    SyncRuntimeControls();

    var exit = session.Run();
    var presented = session.Backend is ImpellerRenderBackend imp ? imp.GpuPresentedFrames : session.RenderedFrames;
    Console.WriteLine(
        $"[R3ArcDemo] {(exit == 0 ? "PASS" : "FAIL")} | Rendered={session.RenderedFrames} | Presented={presented} | R3Frames={workbench.FrameProvider.GetFrameCount()} | Samples={workbench.TelemetrySampleCount} | WorkItems={workbench.FrameProvider.ActiveWorkItemCount}");
    return exit;
}

int RunHeadless(WowUIDesktopSession session)
{
    var search = app.Services.GetRequiredService<CatalogSearchService>();
    search.SimulatedLatencyMs = 0;

    var workbench = ActivatorUtilities.CreateInstance<R3ArcWorkbench>(app.Services);
    workbench.ShowRuntimeControls = true;
    workbench.DeployDelayMs = 0;
    var baselineNodes = session.Arena.ActiveCount;

    session.Mount(workbench, ownsComponent: false);
    for (var i = 0; i < 12; i++)
    {
        _ = session.RenderFrame(16.0);
    }

    var telemetrySamples = workbench.TelemetrySampleCount;

    // Exercise Search tab with DebounceFrame mode (deterministic, zero real-time wait).
    workbench.SelectTab("search");
    workbench.SetSearchMode("debounce-frame");
    _ = session.RenderFrame(16.0);
    workbench.HandleSearchInput("Frame");
    for (var i = 0; i < 14; i++)
    {
        _ = session.RenderFrame(16.0);
    }

    // Exercise Form tab two-way ReactiveProperty + theme/corner/accent controls.
    workbench.SelectTab("form");
    workbench.SelectDark();
    workbench.SelectCompactDensity();
    workbench.SelectAccent(ArcAccentPreset.Coral);
    workbench.SelectCornerStyle(ArcCornerStyle.Square);
    workbench.SetProjectName("wowui-r3-prod");
    workbench.SetSeatCount(40.0);
    workbench.SetCommandPolicy("switch");
    _ = session.RenderFrame(16.0);
    workbench.ViewModel.AnnualBilling.Value = false;
    _ = session.RenderFrame(16.0);

    // Exercise secondary isolated R3 window mount/tick/unmount.
    using var secondary = app.Windows.OpenWindow(
        sp => ActivatorUtilities.CreateInstance<R3SecondaryWindowView>(sp),
        new WowUIWindowOpenOptions { Headless = true, Title = "Secondary Headless" });
    for (var i = 0; i < 6; i++)
    {
        _ = secondary.RenderFrame(16.0);
    }
    var secondaryProvider = R3Ambient.TryGetFrameProvider(secondary.Arena);
    var isolatedOk = secondaryProvider is not null && !ReferenceEquals(secondaryProvider, workbench.FrameProvider);
    secondary.Dispose();

    // Exercise Lifecycle tab mount/unmount zero-leak check.
    workbench.SelectTab("lifecycle");
    _ = session.RenderFrame(16.0);
    workbench.SendBusBroadcast();
    workbench.SendBusRecoverableError();
    _ = session.RenderFrame(16.0);
    var mountedChildSubs = workbench.ActiveChildSubs;

    workbench.SetChildMounted(false);
    workbench.SetStreamRunning(false);
    for (var i = 0; i < 3; i++)
    {
        _ = session.RenderFrame(16.0);
    }
    var unmountedChildSubs = workbench.ActiveChildSubs;

    workbench.Unmount(session.Arena);
    workbench.Dispose();
    workbench.FrameProvider.AdvanceFrame(16.0);

    var leakedNodes = session.Arena.ActiveCount - baselineNodes;
    var leakedWorkItems = workbench.FrameProvider.ActiveWorkItemCount;
    var ok = telemetrySamples > 0
        && search.CompletedRequests >= 1
        && isolatedOk
        && mountedChildSubs == 1
        && unmountedChildSubs == 0
        && leakedNodes == 0
        && leakedWorkItems == 0;

    Console.WriteLine(
        $"[R3ArcHeadless] {(ok ? "PASS" : "FAIL")} | Samples={telemetrySamples} | SearchDone={search.CompletedRequests} | MultiWinIsolated={isolatedOk} | ChildSubs={mountedChildSubs}->{unmountedChildSubs} | LeakedNodes={leakedNodes} | LeakedWorkItems={leakedWorkItems}");
    return ok ? 0 : 1;
}
