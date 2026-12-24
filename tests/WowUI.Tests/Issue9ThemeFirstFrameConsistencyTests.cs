using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using WowUI.AntDesign;
using WowUI.AntDesign.Mobile;
using WowUI.ArcDesign;
using WowUI.Browser;
using WowUI.Core;
using WowUI.Desktop;
using WowUI.Hosting;
using WowUI.Mobile;
using WowUI.Platform.Desktop;
using WowUI.Reactive;
using WowUI.Rendering.Abstractions;
using WowUI.Rendering.Impeller;
using WowUI.Style;
using Xunit;

namespace WowUI.Tests;

/// <summary>
/// Headless regression tests for Issue #9:
/// Verifies that switching theme via provider signals produces a 100% color-consistent
/// first submitted <see cref="DisplayList"/> (ClearColorRgba, root background, and controls)
/// across single-window, dual-window (main + secondary with isolated schedulers), reverse switch,
/// secondary-first tick, and Desktop/Mobile/Browser hosts, applying theme exactly once per window per switch.
/// </summary>
public sealed class Issue9ThemeFirstFrameConsistencyTests
{
    private readonly record struct SubmittedFrameSnapshot(uint ClearColorRgba, uint[] DrawColors);

    private sealed class CountingDesignSystemSpy : IWowUIDesignSystem
    {
        public string Name => "ApplyThemeCounter";
        public Dictionary<WowUIContext, int> ApplyCounts { get; } = new();

        public IDisposable? Attach(WowUIContext context) => null;

        public void ApplyTheme(WowUIContext context, WowComponent? rootComponent)
        {
            ApplyCounts[context] = ApplyCounts.TryGetValue(context, out var cur) ? cur + 1 : 1;
        }
    }

    private static SubmittedFrameSnapshot Snapshot(DisplayList displayList)
    {
        var colors = new HashSet<uint>();
        for (var i = 0; i < displayList.Commands.Count; i++)
        {
            var cmd = displayList.Commands[i];
            if (cmd.Kind is DisplayListCommandKind.DrawRect
                or DisplayListCommandKind.DrawRRect
                or DisplayListCommandKind.DrawText)
            {
                colors.Add(cmd.ColorRgba);
            }
        }
        return new SubmittedFrameSnapshot(displayList.ClearColorRgba, [.. colors]);
    }

    private static uint ExpectedArcBg(ArcConfigProvider cfg)
    {
        var theme = ReactiveScheduler.RunUntracked(() => cfg.Theme.Value);
        var alias = theme.Alias;
        var patch = cfg.GlobalTokenOverride;
        return ArcGlobalToken.FromAlias(in alias, in patch).Background.Packed;
    }

    [Fact]
    public void ArcDesign_SingleWindow_DarkToLightAndReverse_FirstSubmittedDisplayListIsConsistent()
    {
        var scheduler = new ReactiveScheduler();
        using var scope = scheduler.EnterScope();

        var builder = WowUIDesktopApplication.CreateSlimBuilder(["--headless"]);
        builder.Window.Width = 360;
        builder.Window.Height = 240;
        builder.UseArcDesign(o => o.Theme = new ArcThemeConfig
        {
            Appearance = ArcAppearance.Dark,
            MotionLevel = ArcMotionLevel.Off
        });
        var spy = new CountingDesignSystemSpy();
        builder.Services.AddSingleton<IWowUIDesignSystem>(spy);

        using var app = builder.Build();
        var cfg = app.Services.GetRequiredService<ArcConfigProvider>();
        var designSystems = app.Services.GetServices<IWowUIDesignSystem>();

        using var win = new HeadlessDesktopWindow(360, 240);
        using var host = DesktopPlatformHost.FromWindow(win);
        using var backend = new ImpellerRenderBackend(ImpellerGraphicsApi.Auto, RenderExecutionMode.SingleThreaded);
        var submitted = new List<SubmittedFrameSnapshot>();
        backend.RasterFrameExecuting += d => submitted.Add(Snapshot(d));

        using var session = new WowUIDesktopSession(
            win,
            backend,
            host,
            app.Services,
            app.Options,
            designSystems,
            logger: null,
            dedicatedScheduler: null,
            installSyncContext: false);
        session.Mount(new ArcButton { Text = "primary" });

        _ = session.RenderFrame(16.0);
        var darkBg = ExpectedArcBg(cfg);
        Assert.Single(submitted);
        Assert.Equal(darkBg, submitted[0].ClearColorRgba);

        // Dark -> Light: VERY FIRST submitted DisplayList must be pure Light, with ApplyTheme called once!
        submitted.Clear();
        var appliesBefore = spy.ApplyCounts[session.Context];
        cfg.SetAppearance(ArcAppearance.Light);
        var lightBg = ExpectedArcBg(cfg);
        Assert.NotEqual(darkBg, lightBg);

        var m1 = session.RenderFrame(16.0);
        Assert.False(m1.Skipped);
        Assert.Single(submitted);
        Assert.Equal(lightBg, submitted[0].ClearColorRgba);
        Assert.DoesNotContain(darkBg, submitted[0].DrawColors);
        Assert.Contains(lightBg, submitted[0].DrawColors);
        Assert.Equal(appliesBefore + 1, spy.ApplyCounts[session.Context]);

        // Next tick requires zero fixup frames
        var m2 = session.RenderFrame(16.0);
        Assert.True(m2.Skipped);
        Assert.Single(submitted);

        // Reverse Light -> Dark: VERY FIRST submitted DisplayList must be pure Dark!
        submitted.Clear();
        appliesBefore = spy.ApplyCounts[session.Context];
        cfg.SetAppearance(ArcAppearance.Dark);

        var m3 = session.RenderFrame(16.0);
        Assert.False(m3.Skipped);
        Assert.Single(submitted);
        Assert.Equal(darkBg, submitted[0].ClearColorRgba);
        Assert.DoesNotContain(lightBg, submitted[0].DrawColors);
        Assert.Contains(darkBg, submitted[0].DrawColors);
        Assert.Equal(appliesBefore + 1, spy.ApplyCounts[session.Context]);
    }

    [Theory]
    [InlineData(false, false, false)] // Contrast A: SetAppearance only
    [InlineData(true, false, false)]  // Contrast B: SetAppearance + main.Context.InvalidateTheme()
    [InlineData(true, true, false)]   // Contrast C: SetAppearance + both main & child InvalidateTheme()
    [InlineData(false, false, true)]  // Contrast D: SetAppearance only, secondary ticked BEFORE main
    public void ArcDesign_DualWindow_FirstSubmittedDisplayListMatchesAcrossAllContrastsWithSingleApplyPerWindow(
        bool invalidateMain,
        bool invalidateChild,
        bool secondaryTickedFirst)
    {
        var scheduler = new ReactiveScheduler();
        using var scope = scheduler.EnterScope();

        var builder = WowUIDesktopApplication.CreateSlimBuilder(["--headless"]);
        builder.Window.Width = 360;
        builder.Window.Height = 240;
        builder.UseArcDesign(o => o.Theme = new ArcThemeConfig
        {
            Appearance = ArcAppearance.Dark,
            MotionLevel = ArcMotionLevel.Off
        });
        var spy = new CountingDesignSystemSpy();
        builder.Services.AddSingleton<IWowUIDesignSystem>(spy);

        using var app = builder.Build();
        using var main = app.CreateSession();
        main.Mount(new ArcButton { Text = "primary" });
        using var child = app.Windows.OpenWindow(
            _ => new ArcButton { Text = "secondary" },
            new WowUIWindowOpenOptions { Owner = main, Width = 320, Height = 180, Headless = true });

        Assert.NotSame(main.Scheduler, child.Scheduler);

        var cfg = app.Services.GetRequiredService<ArcConfigProvider>();
        var mainFrames = new List<SubmittedFrameSnapshot>();
        var childFrames = new List<SubmittedFrameSnapshot>();

        // Capture exact DisplayLists submitted on each window by attaching a lightweight overlay-free capture hook
        // directly to the pipeline's DisplayList via OverlayPaintHook (runs right before SubmitFrame with final ClearColor & commands!).
        main.Pipeline.OverlayPaintHook = d => mainFrames.Add(Snapshot(d));
        child.Pipeline.OverlayPaintHook = d => childFrames.Add(Snapshot(d));

        void Tick()
        {
            if (secondaryTickedFirst)
            {
                _ = app.Windows.TickSecondaryWindows(16.0);
                _ = main.RenderFrame(16.0);
            }
            else
            {
                _ = main.RenderFrame(16.0);
                _ = app.Windows.TickSecondaryWindows(16.0);
            }
        }

        // Warm baseline Dark
        Tick();
        Tick();
        var darkBg = ExpectedArcBg(cfg);
        Assert.Equal(darkBg, mainFrames[^1].ClearColorRgba);
        Assert.Equal(darkBg, childFrames[^1].ClearColorRgba);

        // 1. Switch Dark -> Light
        mainFrames.Clear();
        childFrames.Clear();
        var mainAppliesBefore = spy.ApplyCounts[main.Context];
        var childAppliesBefore = spy.ApplyCounts[child.Context];

        cfg.SetAppearance(ArcAppearance.Light);
        var lightBg = ExpectedArcBg(cfg);
        if (invalidateMain) main.Context.InvalidateTheme();
        if (invalidateChild) child.Context.InvalidateTheme();

        Tick();

        Assert.Single(mainFrames);
        Assert.Single(childFrames);
        Assert.Equal(lightBg, mainFrames[0].ClearColorRgba);
        Assert.Equal(lightBg, childFrames[0].ClearColorRgba);
        Assert.DoesNotContain(darkBg, mainFrames[0].DrawColors);
        Assert.DoesNotContain(darkBg, childFrames[0].DrawColors);
        Assert.Equal(mainAppliesBefore + 1, spy.ApplyCounts[main.Context]);
        Assert.Equal(childAppliesBefore + 1, spy.ApplyCounts[child.Context]);

        // Tick #2 needs no corrective frame
        Tick();
        Assert.Single(mainFrames);
        Assert.Single(childFrames);

        // 2. Reverse switch Light -> Dark
        mainFrames.Clear();
        childFrames.Clear();
        mainAppliesBefore = spy.ApplyCounts[main.Context];
        childAppliesBefore = spy.ApplyCounts[child.Context];

        cfg.SetAppearance(ArcAppearance.Dark);
        if (invalidateMain) main.Context.InvalidateTheme();
        if (invalidateChild) child.Context.InvalidateTheme();

        Tick();

        Assert.Single(mainFrames);
        Assert.Single(childFrames);
        Assert.Equal(darkBg, mainFrames[0].ClearColorRgba);
        Assert.Equal(darkBg, childFrames[0].ClearColorRgba);
        Assert.DoesNotContain(lightBg, mainFrames[0].DrawColors);
        Assert.DoesNotContain(lightBg, childFrames[0].DrawColors);
        Assert.Equal(mainAppliesBefore + 1, spy.ApplyCounts[main.Context]);
        Assert.Equal(childAppliesBefore + 1, spy.ApplyCounts[child.Context]);
    }

    [Fact]
    public void AntDesign_DualWindow_FirstSubmittedDisplayList_MatchesImmediatelyOnSwitchAndReverse()
    {
        var scheduler = new ReactiveScheduler();
        using var scope = scheduler.EnterScope();

        var builder = WowUIDesktopApplication.CreateSlimBuilder(["--headless"]);
        builder.Window.Width = 360;
        builder.Window.Height = 240;
        builder.UseAntDesign();
        using var app = builder.Build();

        using var main = app.CreateSession();
        main.Mount(new AntButton { Text = "Primary", Type = AntButtonType.Primary });
        using var child = app.Windows.OpenWindow(
            _ => new AntButton { Text = "Secondary", Type = AntButtonType.Default },
            new WowUIWindowOpenOptions { Owner = main, Width = 320, Height = 180, Headless = true });

        var provider = app.Services.GetRequiredService<ConfigProvider>();
        var mainFrames = new List<SubmittedFrameSnapshot>();
        var childFrames = new List<SubmittedFrameSnapshot>();
        main.Pipeline.OverlayPaintHook = d => mainFrames.Add(Snapshot(d));
        child.Pipeline.OverlayPaintHook = d => childFrames.Add(Snapshot(d));

        _ = main.RenderFrame(16.0);
        _ = app.Windows.TickSecondaryWindows(16.0);
        var lightClear = provider.Theme.Value.Alias.ColorBgLayout.Packed;
        Assert.Equal(lightClear, mainFrames[^1].ClearColorRgba);
        Assert.Equal(lightClear, childFrames[^1].ClearColorRgba);

        // Light -> Dark
        mainFrames.Clear();
        childFrames.Clear();
        provider.UpdateTheme(new ThemeConfig { Algorithms = [ThemeAlgorithm.Dark] });
        var darkClear = provider.Theme.Value.Alias.ColorBgLayout.Packed;
        Assert.NotEqual(lightClear, darkClear);

        _ = main.RenderFrame(16.0);
        _ = app.Windows.TickSecondaryWindows(16.0);

        Assert.Single(mainFrames);
        Assert.Single(childFrames);
        Assert.Equal(darkClear, mainFrames[0].ClearColorRgba);
        Assert.Equal(darkClear, childFrames[0].ClearColorRgba);
        Assert.DoesNotContain(lightClear, mainFrames[0].DrawColors);
        Assert.DoesNotContain(lightClear, childFrames[0].DrawColors);

        // Dark -> Light
        mainFrames.Clear();
        childFrames.Clear();
        provider.UpdateTheme(new ThemeConfig { Algorithms = [ThemeAlgorithm.Default] });

        _ = main.RenderFrame(16.0);
        _ = app.Windows.TickSecondaryWindows(16.0);

        Assert.Single(mainFrames);
        Assert.Single(childFrames);
        Assert.Equal(lightClear, mainFrames[0].ClearColorRgba);
        Assert.Equal(lightClear, childFrames[0].ClearColorRgba);
        Assert.DoesNotContain(darkClear, mainFrames[0].DrawColors);
        Assert.DoesNotContain(darkClear, childFrames[0].DrawColors);
    }

    [Fact]
    public void MobileAndBrowserSessions_FirstSubmittedDisplayList_ReflectsNewThemeImmediately()
    {
        // 1. Mobile session (AntDesign Mobile)
        var mobBuilder = WowUIMobileApplication.CreateBuilder();
        mobBuilder.Logging.ClearProviders();
        mobBuilder.UseAntDesignMobile();
        using var mobApp = mobBuilder.Build();
        using var mobSession = mobApp.CreateSession();
        mobSession.Mount(new AdmButton { Text = "Tap" });

        var admCfg = mobApp.Services.GetRequiredService<AdmConfigContext>();
        var mobFrames = new List<SubmittedFrameSnapshot>();
        mobSession.Pipeline.OverlayPaintHook = d => mobFrames.Add(Snapshot(d));

        _ = mobSession.RenderFrame(forceRender: false, deltaMs: 16.0);
        var mobLightClear = mobFrames[^1].ClearColorRgba;

        mobFrames.Clear();
        admCfg.Theme = ThemeEngine.Resolve(AdmThemeRegistry.CreateDarkConfig());
        _ = mobSession.RenderFrame(forceRender: false, deltaMs: 16.0);
        Assert.Single(mobFrames);
        Assert.NotEqual(mobLightClear, mobFrames[0].ClearColorRgba);

        // 2. Browser session (AntDesign)
        var brBuilder = WowUIBrowserApplication.CreateBuilder();
        brBuilder.Logging.ClearProviders();
        brBuilder.UseAntDesign();
        using var brApp = brBuilder.Build();
        using var brSession = brApp.CreateSession();
        brSession.Mount(new AntButton { Text = "Web" });

        var webProvider = brApp.Services.GetRequiredService<ConfigProvider>();
        var brFrames = new List<SubmittedFrameSnapshot>();
        brSession.Pipeline.OverlayPaintHook = d => brFrames.Add(Snapshot(d));

        _ = brSession.RenderFrame(16.0);
        var brLightClear = brFrames[^1].ClearColorRgba;

        brFrames.Clear();
        webProvider.UpdateTheme(new ThemeConfig { Algorithms = [ThemeAlgorithm.Dark] });
        var brDarkClear = webProvider.Theme.Value.Alias.ColorBgLayout.Packed;
        _ = brSession.RenderFrame(16.0);
        Assert.Single(brFrames);
        Assert.Equal(brDarkClear, brFrames[0].ClearColorRgba);
        Assert.NotEqual(brLightClear, brFrames[0].ClearColorRgba);
    }
}
