using Microsoft.Extensions.DependencyInjection;
using WowUI.ArcDesign;
using WowUI.Controls;
using WowUI.Core;
using WowUI.Demo.ArcGallery;
using WowUI.Desktop;
using WowUI.DevTools;
using WowUI.Platform.Desktop;
using WowUI.Rendering.Abstractions;

var themeArg = GetOption(args, "--theme") ?? "light";
var accentArg = GetOption(args, "--accent") ?? "neutral";
var cornersArg = GetOption(args, "--corners") ?? "antd";
var singleThreadMode = args.Contains("--single-thread", StringComparer.OrdinalIgnoreCase);
var clickSmoke = args.Contains("--click-smoke", StringComparer.OrdinalIgnoreCase);
var reportingDemo = args.Contains("--reporting-demo", StringComparer.OrdinalIgnoreCase);
var screenshotPath = GetOption(args, "--screenshot");
var initialConfig = BuildConfig(themeArg, accentArg, cornersArg);
var initialPage = ArcGalleryShowcase.ParsePage(GetOption(args, "--page") ?? "overview");

var hostArgs = args.Where(a =>
    !string.Equals(a, "--single-thread", StringComparison.OrdinalIgnoreCase)
    && !string.Equals(a, "--click-smoke", StringComparison.OrdinalIgnoreCase)
    && !string.Equals(a, "--reporting-demo", StringComparison.OrdinalIgnoreCase)).ToArray();

var builder = WowUIDesktopApplication.CreateSlimBuilder(hostArgs);
builder.Window.Title = "WowUI.ArcDesign Gallery (276 / 276 Components · Hover Chart Tooltips · Vulkan Impeller)";
builder.Window.Width = 1360;
builder.Window.Height = 840;
builder.Window.MinWidth = 960f;
builder.Window.MinHeight = 600f;
if (singleThreadMode)
{
    builder.Window.ExecutionMode = RenderExecutionMode.SingleThreaded;
}
if (clickSmoke)
{
    builder.Window.AutoExitAfterFrames = 0;
}
else if (screenshotPath is not null && GetOption(args, "--smoke-test") is null)
{
    builder.Window.AutoExitAfterFrames = 12;
}

builder.UseArcDesign(o => o.Theme = initialConfig);
builder.UseDeveloperTools(opts => opts.EnableHotReload = false);
builder.Services.AddSingleton(sp => new ArcGalleryShowcase
{
    Config = sp.GetRequiredService<ArcConfigProvider>(),
    ActivePage = initialPage,
    TelemetryText = "Vulkan Impeller | 276/276 ArcDesign Components | Hover Chart Tooltips"
});

using var app = builder.Build();
if (reportingDemo)
{
    return app.Run(session =>
    {
        var designer = ReportingDemoFactory.CreateDemoDesigner();
        session.Mount(designer);
        if (app.Options.Headless)
        {
            _ = session.RenderFrame(16.0);
            designer.IsPreviewMode = true;
            _ = session.RenderFrame(16.0);
            designer.Unmount(session.Arena);
            return 0;
        }
        return session.Run();
    });
}
return app.Run(app.Options.Headless ? RunHeadless : RunWindow);

int RunWindow(WowUIDesktopSession session)
{
    var showcase = app.Services.GetRequiredService<ArcGalleryShowcase>();
    var config = app.Services.GetRequiredService<ArcConfigProvider>();
    showcase.OverlayManager = session.Context.Overlays;
    showcase.Clipboard = session.Platform.Clipboard;

    int[] fpsPresets =
    [
        WowUIDesktopOptions.VSyncFps,
        60,
        120,
        144,
        240,
        WowUIDesktopOptions.UncappedFps
    ];

    void SyncRuntimeControls()
    {
        var cur = config.CurrentConfig;
        var fpsLabel = WowUIDesktopOptions.FormatTargetFps(session.TargetFps);
        var isSingle = session.Backend.ExecutionMode == RenderExecutionMode.SingleThreaded;
        var execLabel = isSingle ? "SingleThread" : "DualThread";

        showcase.TargetFpsLabel = fpsLabel;
        showcase.IsCustomFps = session.TargetFps != WowUIDesktopOptions.VSyncFps;
        showcase.ExecutionModeLabel = execLabel;
        showcase.IsSingleThreaded = isSingle;
        showcase.TelemetryText = $"{session.Backend.BackendName} | {cur.Appearance} | {cur.Density} | {cur.Accent} | {ArcGalleryShowcase.FormatCornerStyle(cur.CornerStyle)} | {fpsLabel} | {execLabel}";
    }

    showcase.ShowRuntimeControls = true;
    showcase.ThemeChanged = () =>
    {
        SyncRuntimeControls();
        session.Context.InvalidateTheme();
        session.Pipeline.RequestFrame();
    };
    showcase.OnCycleTargetFps = () =>
    {
        var idx = Array.IndexOf(fpsPresets, session.TargetFps);
        var next = fpsPresets[(idx + 1) % fpsPresets.Length];
        session.SetTargetFps(next);
        SyncRuntimeControls();
        session.Pipeline.RequestFrame();
    };
    showcase.OnToggleExecutionMode = () =>
    {
        var next = session.Backend.ExecutionMode == RenderExecutionMode.SingleThreaded
            ? RenderExecutionMode.DualThreadPipelined
            : RenderExecutionMode.SingleThreaded;
        session.Backend.SetExecutionMode(next);
        SyncRuntimeControls();
        session.Pipeline.RequestFrame();
    };
    SyncRuntimeControls();

    session.FrameRendered += metrics =>
    {
        if (session.RenderedFrames == 1)
        {
            Console.WriteLine($"[ArcGalleryStartup] Backend={session.Backend.BackendName} | Catalog={ArcComponentCatalog.AllEntries.Count} | ActiveNodes={session.Arena.ActiveCount} | DrawCmds={metrics.DrawCommands}");
        }
    };
    if (DevToolsFeature.IsSupported && session.TryGetDevToolsAgent() is { } devAgent)
    {
        devAgent.OnThemeUpdateRequested = req =>
        {
            var cur = config.CurrentConfig;
            var appearance = req.Preset switch
            {
                "dark" or "compact" => ArcAppearance.Dark,
                "light" => ArcAppearance.Light,
                _ => cur.Appearance
            };
            var density = string.Equals(req.Preset, "compact", StringComparison.OrdinalIgnoreCase)
                ? ArcDensity.Compact
                : (string.Equals(req.Preset, "light", StringComparison.OrdinalIgnoreCase) || string.Equals(req.Preset, "dark", StringComparison.OrdinalIgnoreCase))
                    ? ArcDensity.Default
                    : cur.Density;
            config.UpdateTheme(cur with { Appearance = appearance, Density = density });
            SyncRuntimeControls();
            session.Context.InvalidateTheme();
            session.Pipeline.RequestFrame();
        };
    }

    session.Mount(showcase, ownsComponent: false);

    if (clickSmoke && OperatingSystem.IsWindows() && session.Window is Win32NativeWindow win32)
    {
        return RunClickSmoke(session, win32, session.Backend, showcase, config, screenshotPath);
    }

    var exit = session.Run();
    var finalCfg = config.CurrentConfig;
    var presented = session.Backend.IsNativeGpuActive ? session.Backend.GpuPresentedFrames : session.RenderedFrames;
    Console.WriteLine($"[ArcGallerySmoke] {(exit == 0 ? "PASS" : "FAIL")} | Catalog={ArcComponentCatalog.AllEntries.Count} | Rendered={session.RenderedFrames} | Presented={presented} | Appearance={finalCfg.Appearance} | Density={finalCfg.Density} | Accent={finalCfg.Accent} | Corners={ArcGalleryShowcase.FormatCornerStyle(finalCfg.CornerStyle)}");
    return exit;
}

static int RunClickSmoke(
    WowUIDesktopSession session,
    Win32NativeWindow window,
    IRenderBackend backend,
    ArcGalleryShowcase showcase,
    ArcConfigProvider config,
    string? tooltipScreenshot)
{
    var arena = session.Arena;
    var overlays = session.Context.Overlays;
    var result = 0;

    nint PackClientPoint(float logicalX, float logicalY)
    {
        var px = (int)MathF.Round(logicalX * window.ScaleFactor);
        var py = (int)MathF.Round(logicalY * window.ScaleFactor);
        return (nint)((py << 16) | (px & 0xFFFF));
    }

    void RenderFrames(int count)
    {
        for (var i = 0; i < count; i++)
        {
            window.PollEvents();
            session.Pipeline.RequestFrame();
            _ = session.RenderFrame(16.0);
        }
    }

    NodeId FindByText(NodeId scope, string text)
    {
        if (scope.IsNone || !arena.IsAlive(scope)) return NodeId.None;
        if (string.Equals(arena.GetText(scope), text, StringComparison.Ordinal)) return scope;
        var ch = arena.GetTopology(scope).FirstChild;
        while (!ch.IsNone)
        {
            var found = FindByText(ch, text);
            if (!found.IsNone) return found;
            ch = arena.GetTopology(ch).NextSibling;
        }
        return NodeId.None;
    }

    void SendClick(NodeId node, string label)
    {
        if (node.IsNone || !arena.IsAlive(node))
        {
            Console.Error.WriteLine($"[ArcClickSmoke FAIL] Target '{label}' not found.");
            result = 1;
            return;
        }
        var r = OverlayPositioner.ComputeNodeViewportRect(arena, node);
        var lx = r.X + (r.Width * 0.5f);
        var ly = r.Y + (r.Height * 0.5f);
        var lp = PackClientPoint(lx, ly);
        _ = window.SendNativeMessage(Win32InputDecoder.WmMouseMove, 0, lp);
        _ = window.SendNativeMessage(Win32InputDecoder.WmLeftButtonDown, 1, lp);
        _ = window.SendNativeMessage(Win32InputDecoder.WmLeftButtonUp, 0, lp);
        RenderFrames(3);
        Console.WriteLine($"[ArcClickSmoke] Click '{label}' ({lx:F0},{ly:F0}) -> Page={showcase.ActivePage} | Mode={config.CurrentConfig.Appearance}/{config.CurrentConfig.Density} | Events={showcase.InteractionCount} | Overlays={overlays.Count}");
    }

    RenderFrames(4);

    // 1. Hover over Overview ArcBarChart via real Win32 WM_MOUSEMOVE and verify floating hover tooltip overlay mounts and renders.
    var bar = showcase.OverviewBarChart;
    if (bar is not null && !bar.CanvasNode.IsNone && arena.IsAlive(bar.CanvasNode))
    {
        var box = OverlayPositioner.ComputeNodeViewportRect(arena, bar.CanvasNode);
        var hx = box.X + (box.Width * 0.25f);
        var hy = box.Y + (box.Height * 0.55f);
        var hit = session.Context.Layout.HitTest(arena, session.Context.Root, hx, hy);
        _ = window.SendNativeMessage(Win32InputDecoder.WmMouseMove, 0, PackClientPoint(hx, hy));
        // Render directly without PollEvents() draining a hardware-cursor WM_MOUSELEAVE while the OS pointer is outside the window.
        for (var f = 0; f < 3; f++)
        {
            session.Pipeline.RequestFrame();
            _ = session.RenderFrame(16.0);
        }
        if (bar.HoveredTooltip is null)
        {
            Console.Error.WriteLine($"[ArcClickSmoke FAIL] Overview ArcBarChart did not show HoveredTooltip on mouse move. box=({box.X:F1},{box.Y:F1},{box.Width:F1},{box.Height:F1}) pt=({hx:F1},{hy:F1}) hit={hit} canvas={bar.CanvasNode}");
            result = 1;
        }
        else
        {
            Console.WriteLine($"[ArcClickSmoke] Hover ArcBarChart ({hx:F0},{hy:F0}) -> Tooltip='{bar.HoveredTooltip.Title}' ({bar.HoveredTooltip.Items.Count} metrics) | Overlays={overlays.Count}");
            if (!string.IsNullOrWhiteSpace(tooltipScreenshot))
            {
                Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(tooltipScreenshot))!);
                backend.Flush();
                Win32NativeWindow.WaitForVsync();
                var saved = window.CaptureClientAreaBmp(tooltipScreenshot);
                Console.WriteLine($"[ArcClickSmoke] Hover tooltip screenshot {(saved ? "SAVED" : "SKIPPED")}: {tooltipScreenshot}");
            }
            // Verify leaving window clears the floating tooltip cleanly.
            session.Input.OnPointerExited();
            RenderFrames(2);
            if (bar.HoveredTooltip is not null || overlays.Count != 0)
            {
                Console.Error.WriteLine($"[ArcClickSmoke FAIL] PointerExited did not clear chart tooltip (Overlays={overlays.Count}).");
                result = 1;
            }
        }
    }
    else
    {
        Console.Error.WriteLine("[ArcClickSmoke FAIL] OverviewBarChart not mounted.");
        result = 1;
    }

    // 2. Click Dark + Compact theme buttons via real Win32 messages.
    SendClick(FindByText(showcase.RootNode, "Dark"), "Dark");
    if (config.CurrentConfig.Appearance != ArcAppearance.Dark) { Console.Error.WriteLine("[ArcClickSmoke FAIL] Dark button did not switch appearance."); result = 1; }
    SendClick(FindByText(showcase.RootNode, "Compact"), "Compact");
    if (config.CurrentConfig.Density != ArcDensity.Compact) { Console.Error.WriteLine("[ArcClickSmoke FAIL] Compact button did not switch density."); result = 1; }
    SendClick(FindByText(showcase.RootNode, "Light"), "Light");
    SendClick(FindByText(showcase.RootNode, "Default"), "Default");

    // 3. Navigate via sidebar clicks to Charts (14), Buttons & Theme, Overlays & Menus.
    SendClick(FindByText(showcase.RootNode, "Charts (14)"), "Sidebar:Charts");
    if (showcase.ActivePage != ArcGalleryPage.Charts || showcase.MountedCatalogCards.Count != 14)
    {
        Console.Error.WriteLine($"[ArcClickSmoke FAIL] Charts page expected 14 cards, got {showcase.MountedCatalogCards.Count}.");
        result = 1;
    }

    SendClick(FindByText(showcase.RootNode, "Buttons & Theme"), "Sidebar:Buttons");
    if (showcase.ActivePage != ArcGalleryPage.Buttons || showcase.MountedCatalogCards.Count != 13)
    {
        Console.Error.WriteLine($"[ArcClickSmoke FAIL] Buttons page expected 13 cards, got {showcase.MountedCatalogCards.Count}.");
        result = 1;
    }

    SendClick(FindByText(showcase.RootNode, "Overlays & Menus"), "Sidebar:Overlays");
    if (showcase.ActivePage != ArcGalleryPage.Overlays || showcase.MountedCatalogCards.Count != 11)
    {
        Console.Error.WriteLine($"[ArcClickSmoke FAIL] Overlays page expected 11 cards, got {showcase.MountedCatalogCards.Count}.");
        result = 1;
    }

    // Open ArcDialog through real click and verify Portal overlay opens and closes on Cancel.
    SendClick(FindByText(showcase.RootNode, "Open ArcDialog"), "Open ArcDialog");
    if (overlays.Count < 1) { Console.Error.WriteLine("[ArcClickSmoke FAIL] Clicking Open ArcDialog did not mount portal overlay."); result = 1; }
    SendClick(FindByText(overlays.OverlayLayerRoot, "Cancel"), "Dialog:Cancel");
    if (overlays.Count != 0) { Console.Error.WriteLine($"[ArcClickSmoke FAIL] Clicking Cancel left {overlays.Count} overlay(s) open."); result = 1; }

    backend.Flush();
    window.RequestClose();
    Console.WriteLine($"[ArcGalleryClickSmoke] {(result == 0 ? "PASS" : "FAIL")} | Catalog={ArcComponentCatalog.AllEntries.Count}/276 | Rendered={session.RenderedFrames} | Presented={backend.GpuPresentedFrames} | Events={showcase.InteractionCount}");
    return result;
}

int RunHeadless(WowUIDesktopSession session)
{
    var showcase = app.Services.GetRequiredService<ArcGalleryShowcase>();
    var config = app.Services.GetRequiredService<ArcConfigProvider>();
    showcase.OverlayManager = session.Context.Overlays;
    showcase.Clipboard = session.Platform.Clipboard;
    showcase.TelemetryText = "Headless Verification | 276/276 ArcDesign Components";
    var baselineNodes = session.Arena.ActiveCount;
    session.Mount(showcase, ownsComponent: false);
    var m1 = session.RenderFrame(16.0);

    var pages = Enum.GetValues<ArcGalleryPage>();
    foreach (var page in pages)
    {
        showcase.ActivePage = page;
        session.Context.InvalidateTheme();
        _ = session.RenderFrame(16.0);
    }

    config.UpdateTheme(ArcThemeConfig.DarkCompact with { Accent = ArcAccentPreset.Violet });
    _ = session.RenderFrame(16.0);
    var m2 = session.RenderFrame(16.0);

    var activeNodes = session.Arena.ActiveCount;
    showcase.Unmount(session.Arena);
    var leaked = session.Arena.ActiveCount - baselineNodes;
    Console.WriteLine($"[ArcGalleryHeadless] {(leaked == 0 ? "PASS" : "FAIL")} | Catalog={ArcComponentCatalog.AllEntries.Count}/276 | Pages={pages.Length}/{pages.Length} | Nodes={activeNodes} | Frame1Cmds={m1.DrawCommands} | Frame2Cmds={m2.DrawCommands} | Leaked={leaked}");
    return leaked == 0 ? 0 : 1;
}

static string? GetOption(string[] arguments, string name)
{
    var idx = Array.FindIndex(arguments, a => string.Equals(a, name, StringComparison.OrdinalIgnoreCase));
    return idx >= 0 && idx + 1 < arguments.Length ? arguments[idx + 1] : null;
}

static ArcThemeConfig BuildConfig(string theme, string accent, string corners)
{
    var appearance = theme.Contains("dark", StringComparison.OrdinalIgnoreCase)
        ? ArcAppearance.Dark
        : ArcAppearance.Light;
    var density = theme.Contains("compact", StringComparison.OrdinalIgnoreCase)
        ? ArcDensity.Compact
        : ArcDensity.Default;
    var preset = accent.Trim().ToLowerInvariant() switch
    {
        "violet" => ArcAccentPreset.Violet,
        "blue" => ArcAccentPreset.Blue,
        "green" => ArcAccentPreset.Green,
        "amber" => ArcAccentPreset.Amber,
        "orange" => ArcAccentPreset.Orange,
        "coral" => ArcAccentPreset.Coral,
        "rose" => ArcAccentPreset.Rose,
        _ => ArcAccentPreset.Neutral
    };
    var cornerStyle = corners.Trim().ToLowerInvariant() switch
    {
        "compact" => ArcCornerStyle.Compact,
        "square" => ArcCornerStyle.Square,
        "original" => ArcCornerStyle.ArcOriginal,
        _ => ArcCornerStyle.AntD
    };
    return new ArcThemeConfig
    {
        Appearance = appearance,
        Accent = preset,
        Density = density,
        CornerStyle = cornerStyle
    };
}
