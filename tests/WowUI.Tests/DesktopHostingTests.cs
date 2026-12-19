using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using WowUI.AntDesign;
using WowUI.AntDesign.Charts;
using WowUI.AntDesign.Mobile;
using WowUI.AntDesign.Web3;
using WowUI.AntDesign.X;
using WowUI.ArcDesign;
using WowUI.Compiler.Core;
using WowUI.Core;
using WowUI.Desktop;
using WowUI.Hosting;
using WowUI.Platform.Abstractions;
using WowUI.Style;
using Xunit;

namespace WowUI.Tests;

/// <summary>Headless coverage of the WowUI.Desktop generic host, WowUI.Hosting contracts and UseAntDesign / UseArcDesign (M22).</summary>
public sealed class DesktopHostingTests
{
    private static WowUIDesktopApplicationBuilder CreateHeadlessBuilder(params string[] args)
    {
        var builder = WowUIDesktopApplication.CreateBuilder(["--headless", .. args]);
        builder.Logging.ClearProviders();
        builder.Window.Width = 640;
        builder.Window.Height = 480;
        builder.Services.AddSingleton<ProbeService>();
        return builder;
    }

    [Fact]
    public void Run_Headless_InjectsRootDependenciesAndExitsAfterRequestedFrames()
    {
        var builder = CreateHeadlessBuilder("--smoke-test", "4");
        using var app = builder.Build();

        var exitCode = app.Run<ProbeRoot>();

        var probe = app.Services.GetRequiredService<ProbeService>();
        Assert.Equal(0, exitCode);
        Assert.Equal(4, app.Options.AutoExitAfterFrames);
        Assert.NotNull(probe.LastRoot);
        Assert.Same(probe, probe.LastRoot!.Probe);
        Assert.True(probe.LastRoot.Disposed, "Host-constructed root components are disposed when the window closes.");
        Assert.False(app.Services.GetRequiredService<IWowUIDesktopServices>().IsRunning);
    }

    [Fact]
    public void Configuration_OverridesCodeOptions_AndHeadlessDefaultsToThreeFrames()
    {
        var builder = CreateHeadlessBuilder("--WowUI:Title=FromCommandLine", "--WowUI:Height=300");
        builder.Window.Title = "FromCode";
        using var app = builder.Build();

        Assert.True(app.Options.Headless);
        Assert.Equal("FromCommandLine", app.Options.Title);
        Assert.Equal(640, app.Options.Width);
        Assert.Equal(300, app.Options.Height);
        Assert.Equal(3, app.Options.AutoExitAfterFrames);
        Assert.Same(app.Options, app.Services.GetRequiredService<WowUIDesktopOptions>());
    }

    [Fact]
    public void PlatformServices_ResolveOnlyWhileSessionIsRunning()
    {
        using var app = CreateHeadlessBuilder().Build();
        var desktop = app.Services.GetRequiredService<IWowUIDesktopServices>();
        Assert.False(desktop.IsRunning);
        Assert.Throws<InvalidOperationException>(() => app.Services.GetRequiredService<IClipboard>());

        using (var session = app.CreateSession<ProbeRoot>())
        {
            Assert.True(desktop.IsRunning);
            Assert.Same(session.Context, app.Services.GetRequiredService<WowUIContext>());
            Assert.Same(session.Dispatcher, app.Services.GetRequiredService<IUiDispatcher>());
            Assert.Same(session.Platform.Clipboard, app.Services.GetRequiredService<IClipboard>());
            Assert.Same(session.Window, desktop.Window);
            Assert.Equal("WowUI", ((HeadlessDesktopWindow)session.Window).Title);
        }

        Assert.False(desktop.IsRunning);
    }

    [Fact]
    public void Session_RoutesClicksStretchesRootAndFollowsResize()
    {
        using var app = CreateHeadlessBuilder().Build();
        using var session = app.CreateSession<ProbeRoot>();
        var root = Assert.IsType<ProbeRoot>(session.RootComponent);
        var window = Assert.IsType<HeadlessDesktopWindow>(session.Window);
        var backend = Assert.IsType<HeadlessRenderBackend>(session.Backend);

        var first = session.RenderFrame(16.0);
        Assert.False(first.Skipped);
        Assert.Equal(1, backend.SubmittedFrames);
        Assert.Equal(640f, session.Arena.GetBoxModel(root.RootNode).BorderBox.Width, 0.5f);
        Assert.Equal(480f, session.Arena.GetBoxModel(root.RootNode).BorderBox.Height, 0.5f);

        window.SimulatePointerMove(20f, 20f);
        Assert.Equal(CursorKind.Hand, window.Cursor);
        window.SimulateClick(20f, 20f);
        Assert.Equal(1, root.Clicks);
        Assert.False(window.IsPointerCaptured);

        window.SimulateClick(400f, 400f);
        Assert.Equal(1, root.Clicks);

        window.SimulateResize(800, 500);
        _ = session.RenderFrame(16.0);
        Assert.Equal(800f, session.Arena.GetBoxModel(root.RootNode).BorderBox.Width, 0.5f);
        Assert.Equal(500f, session.Context.ViewportHeight, 0.5f);
    }

    [Fact]
    public void Session_WithoutDesignSystem_AppliesDefaultThemeToThemeableRoot()
    {
        using var app = CreateHeadlessBuilder().Build();
        using var session = app.CreateSession<ProbeRoot>();
        var root = Assert.IsType<ProbeRoot>(session.RootComponent);
        var expected = ThemeEngine.Resolve();

        Assert.Equal(1, root.ThemeApplications);
        Assert.Equal(expected.Alias.ColorBgContainer.Packed, session.Pipeline.ClearColorRgba);
        Assert.Equal(expected.Alias.ColorText, session.Context.Foreground);
    }

    [Fact]
    public void UseAntDesign_RegistersProviderAndReappliesThemeOnChange()
    {
        var builder = CreateHeadlessBuilder();
        builder.UseAntDesign(o => o.ComponentSize = AntControlSize.Large).UseAntDesign();
        using var app = builder.Build();

        Assert.Single(app.Services.GetServices<IWowUIDesignSystem>());
        using var session = app.CreateSession<ProbeRoot>();
        var root = Assert.IsType<ProbeRoot>(session.RootComponent);
        var provider = app.Services.GetRequiredService<ConfigProvider>();
        var ambient = AntConfigContext.TryGetForNode(session.Arena, root.Button);

        Assert.NotNull(ambient);
        Assert.Same(provider, ambient!.Provider);
        Assert.Equal(AntControlSize.Large, ambient.ComponentSize);
        Assert.Equal(1, root.ThemeApplications);
        Assert.Equal(provider.Theme.Value.Alias.ColorBgLayout.Packed, session.Pipeline.ClearColorRgba);
        var lightClear = session.Pipeline.ClearColorRgba;
        _ = session.RenderFrame(16.0);

        provider.UpdateTheme(new ThemeConfig { Algorithms = [ThemeAlgorithm.Dark] });
        _ = session.RenderFrame(16.0);
        _ = session.RenderFrame(16.0);

        Assert.Equal(2, root.ThemeApplications);
        Assert.NotEqual(lightClear, session.Pipeline.ClearColorRgba);
        Assert.Equal(provider.Theme.Value.Alias.ColorBgLayout.Packed, session.Pipeline.ClearColorRgba);
    }

    [Fact]
    public void UseAntDesign_ThemesAntComponentsInsideAPlainRoot()
    {
        var builder = CreateHeadlessBuilder();
        builder.UseAntDesign();
        using var app = builder.Build();
        using var session = app.CreateSession<AntButtonRoot>();
        var root = Assert.IsType<AntButtonRoot>(session.RootComponent);
        var provider = app.Services.GetRequiredService<ConfigProvider>();
        _ = session.RenderFrame(16.0);

        var background = ColorRgba.FromPacked(StyleResolver.GetComputedStyle(session.Arena, root.Button.RootNode).BackgroundRgba);
        Assert.Equal(provider.Theme.Value.Alias.ColorPrimary, background);
    }

    [Fact]
    public void UseArcDesign_RegistersProviderAndClearColor()
    {
        var builder = CreateHeadlessBuilder();
        builder.UseArcDesign(o => o.Theme = ArcThemeConfig.LightDefault with { Appearance = ArcAppearance.Dark });
        using var app = builder.Build();
        using var session = app.CreateSession<ProbeRoot>();
        var provider = app.Services.GetRequiredService<ArcConfigProvider>();
        var alias = provider.Theme.Value.Alias;

        Assert.Equal(ArcAppearance.Dark, provider.CurrentConfig.Appearance);
        Assert.Equal(ArcGlobalToken.FromAlias(in alias).Background.Packed, session.Pipeline.ClearColorRgba);
        Assert.IsType<ArcDesignSystem>(Assert.Single(app.Services.GetServices<IWowUIDesignSystem>()));
    }

    [Fact]
    public void StopApplication_ClosesTheWindow()
    {
        using var app = CreateHeadlessBuilder().Build();
        using var session = app.CreateSession<ProbeRoot>();
        session.Dispatcher.Post(session.Window.RequestClose);
        _ = session.RenderFrame(16.0);
        Assert.True(session.Window.IsClosing);
    }

    [Fact]
    public void GeneratedComponents_ImplementIThemeableComponent_UnlessTheyInherit()
    {
        Assert.True(typeof(IThemeableComponent).IsAssignableFrom(typeof(WowUI.Demo.Shared.ScopedChildBadge)));
        Assert.True(typeof(IThemeableComponent).IsAssignableFrom(typeof(WowUI.Controls.DeclarativeComponent)));

        const string inherited = """
            @namespace Probe
            @inherits WowUI.AntDesign.AntComponentBase

            <template>
              <div class="x" />
            </template>
            """;
        var emitted = WowUiCodeEmitter.EmitComponentCode(WowUiParser.Parse("Inherited.wowui", inherited));
        Assert.DoesNotContain("IThemeableComponent", emitted, StringComparison.Ordinal);
    }

    [Fact]
    public void SlimBuilder_HasNoLoggingProvidersButHonorsCommandLineAndHeadless()
    {
        var builder = WowUIDesktopApplication.CreateSlimBuilder(["--headless", "--smoke-test", "2", "--WowUI:Title=Slim"]);
        builder.Services.AddSingleton<ProbeService>();
        using var app = builder.Build();

        Assert.True(app.Options.Headless);
        Assert.Equal(2, app.Options.AutoExitAfterFrames);
        Assert.Equal("Slim", app.Options.Title);
        Assert.Empty(app.Services.GetServices<ILoggerProvider>());
        Assert.Equal(0, app.Run<ProbeRoot>());
    }

    [Fact]
    public void RunBody_ProvidesRootlessSessionWithFrameHooks()
    {
        var builder = CreateHeadlessBuilder();
        builder.Window.EnableInputRouting = false;
        using var app = builder.Build();
        var starting = 0;
        var rendered = 0;
        var clicks = 0;

        var exit = app.Run(session =>
        {
            Assert.Null(session.RootComponent);
            var button = session.Arena.CreateNode(ElementTag.Button, "manual-button");
            session.Arena.AppendChild(session.Context.Root, button);
            StyleResolver.SetInlineStyle(session.Arena, button, new StyleDeclaration { Width = 100f, Height = 40f });
            session.Arena.AddEventListener(button, EventKind.Click, _ => clicks++);
            session.FrameStarting += _ => starting++;
            session.FrameRendered += _ => rendered++;

            _ = session.RenderFrame(16.0);
            ((HeadlessDesktopWindow)session.Window).SimulateClick(10f, 10f);
            Assert.Equal(0, clicks);

            session.Input.OnPointerDown(10f, 10f);
            session.Input.OnPointerUp(10f, 10f);
            Assert.Equal(1, clicks);
            return 7;
        });

        Assert.Equal(7, exit);
        Assert.Equal(1, starting);
        Assert.Equal(1, rendered);
    }

    [Fact]
    public void CreateSession_ConfiguresNativeWindowBeforeBackendAndRecordsStartupTimestamps()
    {
        var builder = CreateHeadlessBuilder();
        ConfiguredWindowProbe? configured = null;
        builder.Window.ConfigureNativeWindow = window => configured = new ConfiguredWindowProbe(window);
        using var app = builder.Build();
        using var session = app.CreateSession();
        var stamps = session.StartupTimestamps;

        Assert.NotNull(configured);
        Assert.Same(session.Window, configured!.Window);
        Assert.True(stamps.WindowCreateStart > 0);
        Assert.True(stamps.WindowCreateStart <= stamps.WindowCreated);
        Assert.True(stamps.WindowCreated <= stamps.BackendCreated);
    }

    private sealed record ConfiguredWindowProbe(WowUI.Platform.Desktop.INativeDesktopWindow Window);

    [Fact]
    public void RootlessSession_WithDesignSystem_AppliesThemeBeforeAnyMount()
    {
        var builder = CreateHeadlessBuilder();
        builder.UseAntDesign();
        using var app = builder.Build();
        using var session = app.CreateSession();
        var provider = app.Services.GetRequiredService<ConfigProvider>();

        Assert.Equal(provider.Theme.Value.Alias.ColorBgLayout.Packed, session.Pipeline.ClearColorRgba);
        Assert.Equal(provider.Theme.Value.Alias.ColorText, session.Context.Foreground);
    }

    [Fact]
    public void Packaging_DesktopFlowsCompilerAndPushScriptIsAsciiAndRegistered()
    {
        var root = FindRepoRoot();
        var desktopCsproj = File.ReadAllText(Path.Combine(root, "src", "WowUI.Desktop", "WowUI.Desktop.csproj"));
        Assert.Contains("WowUI.Compiler.csproj", desktopCsproj, StringComparison.Ordinal);
        Assert.Contains("PrivateAssets=\"none\"", desktopCsproj, StringComparison.Ordinal);
        Assert.DoesNotContain("ReferenceOutputAssembly=\"false\"", desktopCsproj, StringComparison.Ordinal);

        var pushBytes = File.ReadAllBytes(Path.Combine(root, "build", "push.ps1"));
        Assert.True(Array.FindIndex(pushBytes, static b => b > 127) < 0, "build/push.ps1 must be pure ASCII.");
        var push = System.Text.Encoding.ASCII.GetString(pushBytes);
        Assert.Contains("https://bagetter.easilynet.top/v3/index.json", push, StringComparison.Ordinal);
        Assert.Contains("WOWUI_NUGET_API_KEY", push, StringComparison.Ordinal);
        Assert.Contains("--skip-duplicate", push, StringComparison.Ordinal);

        var slnx = File.ReadAllText(Path.Combine(root, "WowUI.slnx"));
        Assert.Contains("build/push.ps1", slnx, StringComparison.Ordinal);
        Assert.Contains("src/WowUI.Desktop/WowUI.Desktop.csproj", slnx, StringComparison.Ordinal);
        Assert.Contains("src/WowUI.Hosting/WowUI.Hosting.csproj", slnx, StringComparison.Ordinal);
        Assert.Contains("samples/WowUI.Demo.QuickStart/WowUI.Demo.QuickStart.csproj", slnx, StringComparison.Ordinal);
        Assert.Contains("Desktop consumer smoke test", File.ReadAllText(Path.Combine(root, "build", "pack.ps1")), StringComparison.Ordinal);
    }

    [Fact]
    public void UseAntDesignCharts_Standalone_ThemesChartsAndReappliesOnUpdate()
    {
        var customStroke = 3.5f;
        var builder = CreateHeadlessBuilder();
        builder.UseAntDesignCharts(o => o.TokenPatch = new ChartThemeTokenPatch { DefaultStrokeWidth = customStroke })
            .UseAntDesignCharts();
        using var app = builder.Build();

        Assert.IsType<AntDesignChartsDesignSystem>(Assert.Single(app.Services.GetServices<IWowUIDesignSystem>()));
        using var session = app.CreateSession<ChartRoot>();
        var root = Assert.IsType<ChartRoot>(session.RootComponent);
        var chartConfig = app.Services.GetRequiredService<ChartConfigContext>();

        _ = session.RenderFrame(16.0);

        Assert.Same(chartConfig, ChartConfigContext.TryGetForNode(session.Arena, root.Chart.RootNode));
        Assert.False(root.Chart.ChartToken.IsDark);
        Assert.Equal(customStroke, root.Chart.ChartToken.DefaultStrokeWidth);
        Assert.NotEmpty(root.Chart.LastRenderedLayers);
        var lightClear = session.Pipeline.ClearColorRgba;

        chartConfig.UpdateTheme(new ThemeConfig { Algorithms = [ThemeAlgorithm.Dark] });
        _ = session.RenderFrame(16.0);
        _ = session.RenderFrame(16.0);

        Assert.True(root.Chart.ChartToken.IsDark);
        Assert.NotEqual(lightClear, session.Pipeline.ClearColorRgba);
        Assert.Equal(ChartThemeToken.FromAlias(chartConfig.CurrentTheme.Alias).BackgroundColor.Packed, session.Pipeline.ClearColorRgba);
    }

    [Fact]
    public void UseAntDesign_ComposedWithCharts_FollowsPrimaryThemeSwitchesAutomatically()
    {
        var builder = CreateHeadlessBuilder();
        builder.UseAntDesign().UseAntDesignCharts();
        using var app = builder.Build();

        Assert.Equal(2, app.Services.GetServices<IWowUIDesignSystem>().Count());
        using var session = app.CreateSession<ChartRoot>();
        var root = Assert.IsType<ChartRoot>(session.RootComponent);
        var antProvider = app.Services.GetRequiredService<ConfigProvider>();

        _ = session.RenderFrame(16.0);
        Assert.Equal(antProvider.Theme.Value.Alias.ColorBgLayout.Packed, session.Pipeline.ClearColorRgba);
        Assert.False(root.Chart.ChartToken.IsDark);

        antProvider.UpdateTheme(new ThemeConfig { Algorithms = [ThemeAlgorithm.Dark] });
        _ = session.RenderFrame(16.0);
        _ = session.RenderFrame(16.0);

        Assert.Equal(antProvider.Theme.Value.Alias.ColorBgLayout.Packed, session.Pipeline.ClearColorRgba);
        Assert.True(root.Chart.ChartToken.IsDark);
    }

    [Fact]
    public void UseAntDesignX_RegistersProviderContextAndReappliesOnThemeAndPatchChange()
    {
        var builder = CreateHeadlessBuilder();
        builder.UseAntDesignX(o =>
        {
            o.Locale = XLocale.ZhCN;
            o.DefaultBubbleAvatar = "AI";
            o.ShortcutKey = XShortcutKey.CtrlEnter;
        }).UseAntDesignX();
        using var app = builder.Build();

        Assert.Equal(2, app.Services.GetServices<IWowUIDesignSystem>().Count());
        using var session = app.CreateSession<XRoot>();
        var root = Assert.IsType<XRoot>(session.RootComponent);
        var xCtx = app.Services.GetRequiredService<XConfigContext>();
        var antProvider = app.Services.GetRequiredService<ConfigProvider>();

        _ = session.RenderFrame(16.0);

        var resolved = XConfigContext.TryGetForNode(session.Arena, root.Bubble.RootNode);
        Assert.Same(xCtx, resolved);
        Assert.Equal(XLocale.ZhCN, resolved!.Locale);
        Assert.Equal("AI", resolved.DefaultBubbleAvatar);
        Assert.Equal(XShortcutKey.CtrlEnter, resolved.ShortcutKey);

        var customRadius = 22f;
        xCtx.UpdateTokenPatch(new XThemeTokenPatch { BubbleRadius = customRadius });
        _ = session.RenderFrame(16.0);
        Assert.Equal(customRadius, xCtx.ResolveXToken().BubbleRadius);

        var lightClear = session.Pipeline.ClearColorRgba;
        antProvider.UpdateTheme(new ThemeConfig { Algorithms = [ThemeAlgorithm.Dark] });
        _ = session.RenderFrame(16.0);
        _ = session.RenderFrame(16.0);
        Assert.NotEqual(lightClear, session.Pipeline.ClearColorRgba);
    }

    [Fact]
    public void UseAntDesignWeb3_ResolvesDiAdapterAndThemesWeb3Components()
    {
        var mockAdapter = new Web3MockAdapter(Web3ChainFamily.Solana);
        var builder = CreateHeadlessBuilder();
        builder.Services.AddSingleton<IWeb3Adapter>(mockAdapter);
        builder.UseAntDesignWeb3(o => o.Locale = Web3Locale.ZhCN).UseAntDesignWeb3();
        using var app = builder.Build();

        Assert.Equal(2, app.Services.GetServices<IWowUIDesignSystem>().Count());
        using var session = app.CreateSession<Web3Root>();
        var root = Assert.IsType<Web3Root>(session.RootComponent);
        var web3Ctx = app.Services.GetRequiredService<Web3Context>();
        var antProvider = app.Services.GetRequiredService<ConfigProvider>();

        _ = session.RenderFrame(16.0);

        Assert.Same(mockAdapter, web3Ctx.Adapter);
        Assert.Equal(Web3Chains.Solana, web3Ctx.Chain.Value);
        Assert.Equal(Web3Locale.ZhCN, web3Ctx.Locale);
        Assert.Same(web3Ctx, Web3Context.TryGetForNode(session.Arena, root.Address.RootNode));

        var lightClear = session.Pipeline.ClearColorRgba;
        antProvider.UpdateTheme(new ThemeConfig { Algorithms = [ThemeAlgorithm.Dark] });
        _ = session.RenderFrame(16.0);
        _ = session.RenderFrame(16.0);
        Assert.NotEqual(lightClear, session.Pipeline.ClearColorRgba);
    }

    [Fact]
    public void UseAntDesignMobile_StandaloneWithoutAntDesign_BindsPortalAndSwitchesTheme()
    {
        var builder = CreateHeadlessBuilder();
        builder.UseAntDesignMobile(o =>
        {
            o.Locale = AdmLocale.EnUS;
            o.SafeAreaTop = 44f;
        }).UseAntDesignMobile();
        using var app = builder.Build();

        Assert.IsType<AntDesignMobileDesignSystem>(Assert.Single(app.Services.GetServices<IWowUIDesignSystem>()));
        Assert.Null(app.Services.GetService<ConfigProvider>());

        AdmConfigContext admConfig;
        using (var session = app.CreateSession<MobileRoot>())
        {
            var root = Assert.IsType<MobileRoot>(session.RootComponent);
            admConfig = app.Services.GetRequiredService<AdmConfigContext>();

            _ = session.RenderFrame(16.0);

            Assert.Same(admConfig, AdmConfigContext.Resolve(null, session.Arena, root.Button.RootNode));
            Assert.Equal(AdmLocale.EnUS, admConfig.Locale);
            Assert.Equal(44f, admConfig.SafeAreaTop);
            Assert.Same(session.Context.Overlays, admConfig.PortalManager);

            var lightClear = session.Pipeline.ClearColorRgba;
            var btnBg = ColorRgba.FromPacked(StyleResolver.GetComputedStyle(session.Arena, root.Button.RootNode).BackgroundRgba);
            Assert.Equal(AdmThemeToken.DefaultPrimary, btnBg);

            admConfig.UpdateTheme(AdmThemeRegistry.CreateDarkConfig());
            _ = session.RenderFrame(16.0);
            _ = session.RenderFrame(16.0);

            Assert.NotEqual(lightClear, session.Pipeline.ClearColorRgba);
        }

        Assert.Null(admConfig.PortalManager);
    }

    [Fact]
    public void UseAllAntDesignEcosystemExtensions_ComposeIdempotentlyInSingleHost()
    {
        var builder = CreateHeadlessBuilder();
        builder.UseAntDesign()
            .UseAntDesignCharts()
            .UseAntDesignX()
            .UseAntDesignWeb3()
            .UseAntDesignCharts()
            .UseAntDesignX()
            .UseAntDesignWeb3();
        using var app = builder.Build();

        Assert.Equal(4, app.Services.GetServices<IWowUIDesignSystem>().Count());
        using var session = app.CreateSession<ProbeRoot>();
        _ = session.RenderFrame(16.0);

        Assert.NotNull(AntConfigContext.TryGetForNode(session.Arena, session.Context.Root));
        Assert.NotNull(ChartConfigContext.TryGetForNode(session.Arena, session.Context.Root));
        Assert.NotNull(XConfigContext.TryGetForNode(session.Arena, session.Context.Root));
        Assert.NotNull(Web3Context.TryGetForNode(session.Arena, session.Context.Root));

        var antProvider = app.Services.GetRequiredService<ConfigProvider>();
        var chartConfig = app.Services.GetRequiredService<ChartConfigContext>();
        antProvider.UpdateTheme(new ThemeConfig { Algorithms = [ThemeAlgorithm.Dark] });
        _ = session.RenderFrame(16.0);
        _ = session.RenderFrame(16.0);

        Assert.True(chartConfig.CurrentTheme.Alias.Map.IsDark);
    }

    private static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "WowUI.slnx")))
        {
            dir = dir.Parent;
        }
        return dir?.FullName ?? throw new InvalidOperationException("Repository root (WowUI.slnx) not found.");
    }

    public sealed class ProbeService
    {
        public ProbeRoot? LastRoot { get; set; }
    }

    public sealed class ProbeRoot : WowComponent, IThemeableComponent
    {
        public ProbeRoot(ProbeService probe)
        {
            Probe = probe;
            probe.LastRoot = this;
        }

        public ProbeService Probe { get; }
        public NodeId Button { get; private set; }
        public int Clicks { get; private set; }
        public int ThemeApplications { get; private set; }
        public bool Disposed { get; private set; }

        public void ApplyTheme(NodeArena arena, in ResolvedTheme theme, StyleSheetCache cache) => ThemeApplications++;

        protected override NodeId Build(ref ComponentMountContext ctx, ref DisposableBag disposables)
        {
            var root = ctx.CreateElement(ElementTag.Div, "probe-root");
            Button = ctx.CreateElement(ElementTag.Button, "probe-button");
            ctx.AttachChild(root, Button);
            StyleResolver.SetInlineStyle(ctx.Arena, Button, new StyleDeclaration { Width = 120f, Height = 40f });
            ctx.Arena.AddEventListener(Button, EventKind.Click, _ => Clicks++);
            return root;
        }

        protected override void Dispose(bool disposing)
        {
            Disposed = true;
            base.Dispose(disposing);
        }
    }

    public sealed class AntButtonRoot : WowComponent
    {
        public AntButton Button { get; } = new() { Type = AntButtonType.Primary, Text = "OK" };

        protected override NodeId Build(ref ComponentMountContext ctx, ref DisposableBag disposables)
        {
            var root = ctx.CreateElement(ElementTag.Div, "ant-root");
            ctx.MountChild(Button, root, ref disposables);
            return root;
        }
    }

    public sealed class ChartRoot : WowComponent
    {
        public LineChart Chart { get; } = new()
        {
            Title = "Latency",
            Width = 360f,
            Height = 200f,
            Data =
            [
                new ChartDatum("T1", 12),
                new ChartDatum("T2", 18),
                new ChartDatum("T3", 9)
            ]
        };

        protected override NodeId Build(ref ComponentMountContext ctx, ref DisposableBag disposables)
        {
            var root = ctx.CreateElement(ElementTag.Div, "chart-root");
            ctx.MountChild(Chart, root, ref disposables);
            return root;
        }
    }

    public sealed class XRoot : WowComponent
    {
        public XBubble Bubble { get; } = new() { Content = "Hello AI", Role = XMessageRole.Assistant };
        public XPrompts Prompts { get; } = new()
        {
            Title = "Try",
            Items = [new XPromptItem("p1", "Summarize")]
        };

        protected override NodeId Build(ref ComponentMountContext ctx, ref DisposableBag disposables)
        {
            var root = ctx.CreateElement(ElementTag.Div, "x-root");
            ctx.MountChild(Bubble, root, ref disposables);
            ctx.MountChild(Prompts, root, ref disposables);
            return root;
        }
    }

    public sealed class Web3Root : WowComponent
    {
        public Web3Address Address { get; } = new()
        {
            Address = "7xKXtg2CW87d97TXJSDpbD5jBkheTqA83TZRuJosgAsU",
            Ellipsis = true
        };

        protected override NodeId Build(ref ComponentMountContext ctx, ref DisposableBag disposables)
        {
            var root = ctx.CreateElement(ElementTag.Div, "web3-root");
            ctx.MountChild(Address, root, ref disposables);
            return root;
        }
    }

    public sealed class MobileRoot : WowComponent
    {
        public AdmButton Button { get; } = new() { Color = AdmButtonColor.Primary, Text = "Tap" };

        protected override NodeId Build(ref ComponentMountContext ctx, ref DisposableBag disposables)
        {
            var root = ctx.CreateElement(ElementTag.Div, "mobile-root");
            ctx.MountChild(Button, root, ref disposables);
            return root;
        }
    }
}
