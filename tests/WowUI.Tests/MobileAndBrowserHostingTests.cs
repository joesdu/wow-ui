using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using WowUI.AntDesign;
using WowUI.AntDesign.Mobile;
using WowUI.Browser;
using WowUI.Core;
using WowUI.Hosting;
using WowUI.Mobile;
using WowUI.Platform.Abstractions;
using WowUI.Platform.Browser;
using WowUI.Platform.Mobile;
using WowUI.Reactive;
using WowUI.Router;
using WowUI.Style;
using Xunit;

namespace WowUI.Tests;

/// <summary>
/// Headless coverage of M26-01 unified <see cref="IWowUIBuilder"/> hosts:
/// <see cref="WowUIMobileApplication"/> (<c>WowUI.Mobile</c>) and
/// <see cref="WowUIBrowserApplication"/> (<c>WowUI.Browser</c>).
/// </summary>
public sealed class MobileAndBrowserHostingTests
{
    private static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "WowUI.slnx"))) return dir.FullName;
            dir = dir.Parent;
        }
        throw new InvalidOperationException("Could not locate WowUI.slnx above AppContext.BaseDirectory.");
    }

    [Fact]
    public async Task MobileHost_UnifiedBuilder_SupportsDiAntDesignMobileRouterSafeAreaAndSurfaceLifecycle()
    {
        var builder = WowUIMobileApplication.CreateBuilder();
        builder.Logging.ClearProviders();
        builder.ConfigureMobile(m =>
        {
            m.Platform = TargetPlatformKind.IOS;
            m.InitialSafeArea = new SafeAreaInsets(Top: 47f, Right: 0f, Bottom: 34f, Left: 0f);
        });
        builder.Services.AddSingleton(new GreetingToken("Hello Mobile"));
        builder.UseAntDesignMobile(opts => opts.Locale = AdmLocale.EnUS)
            .UseRouter(routes => routes
                .Map("/", static _ => new MobileSimplePage("Home"))
                .Map("/details", static _ => new MobileSimplePage("Details")));

        using var app = builder.Build();
        var mobileServices = app.Services.GetRequiredService<IWowUIMobileServices>();
        Assert.False(mobileServices.IsRunning);
        Assert.Throws<InvalidOperationException>(() => app.Services.GetRequiredService<TouchInputRouter>());

        using (var session = app.CreateSession<MobileDiRoot>())
        {
            Assert.True(mobileServices.IsRunning);
            Assert.Same(session.Context, app.Services.GetRequiredService<WowUIContext>());
            Assert.Same(session.Platform, app.Services.GetRequiredService<MobilePlatformHost>());
            Assert.Same(session.TouchRouter, app.Services.GetRequiredService<TouchInputRouter>());

            var root = Assert.IsType<MobileDiRoot>(session.RootComponent);
            Assert.Equal("Hello Mobile", root.Greeting.Value);

            session.Platform.OnAppLifecycleChanged(MobileAppLifecycleState.Resumed);
            session.Platform.OnSurfaceCreated(0x2001, physicalWidth: 1179, physicalHeight: 2556, scaleFactor: 3f);

            var lightFrame = session.RenderFrame(forceRender: true);
            Assert.False(lightFrame.Skipped);
            Assert.True(lightFrame.DrawCommands > 0);
            Assert.Equal(47f, session.RootPadding.Top, 0.5f);
            Assert.Equal(34f, session.RootPadding.Bottom, 0.5f);

            // Safe-area + virtual keyboard update automatically pads the root node.
            session.Platform.OnSafeAreaChanged(new SafeAreaInsets(Top: 47f, Right: 0f, Bottom: 34f, Left: 0f, KeyboardHeight: 260f));
            Assert.Equal(294f, session.RootPadding.Bottom, 0.5f);

            // Router navigation works seamlessly via unified IWowUIBuilder.UseRouter.
            var router = app.Services.GetRequiredService<WowRouter>();
            var nav = await router.NavigateAsync("/details");
            Assert.Equal(NavigationStatus.Succeeded, nav.Status);
            Assert.Equal("/details", router.CurrentLocation.Value.Path);

            // AntDesignMobile theme switch invalidates and repaints cleanly.
            var admConfig = app.Services.GetRequiredService<AdmConfigContext>();
            var lightClear = session.Pipeline.ClearColorRgba;
            admConfig.UpdateTheme(AdmThemeRegistry.CreateDarkConfig());
            session.Scheduler.FlushFrame();
            Assert.True(session.Context.IsThemeInvalidated);
            _ = session.RenderFrame(forceRender: true);
            Assert.NotEqual(lightClear, session.Pipeline.ClearColorRgba);

            // Surface loss cleanly skips frame submission without crashing or destroying retained state.
            session.Platform.OnSurfaceDestroyed();
            var lostFrame = session.RenderFrame(forceRender: true);
            Assert.Equal(0, lostFrame.DrawCommands);
        }

        Assert.False(mobileServices.IsRunning);
    }

    [Fact]
    public async Task BrowserHost_UnifiedBuilder_SupportsDiAntDesignRouterFileDialogsAriaAndRafLoop()
    {
        var jsHost = new InMemoryBrowserJsHost { AutoFlushAnimationFrames = false };
        var builder = WowUIBrowserApplication.CreateBuilder();
        builder.Logging.ClearProviders();
        builder.ConfigureBrowser(b =>
        {
            b.Width = 640f;
            b.Height = 400f;
            b.DevicePixelRatio = 1f;
            b.AccessibilityTitle = "Browser Unified Test";
            b.JsHost = jsHost;
        });
        builder.Services.AddSingleton(new GreetingToken("Hello Browser"));
        builder.UseAntDesign()
            .UseRouter(routes => routes
                .Map("/", static _ => new BrowserSimplePage("Index"))
                .Map("/about", static _ => new BrowserSimplePage("About")));

        using var app = builder.Build();
        var browserServices = app.Services.GetRequiredService<IWowUIBrowserServices>();
        Assert.False(browserServices.IsRunning);

        using (var session = app.CreateSession<BrowserDiRoot>())
        {
            Assert.True(browserServices.IsRunning);
            Assert.Same(session.Context, app.Services.GetRequiredService<WowUIContext>());
            Assert.Same(session.Platform, app.Services.GetRequiredService<BrowserPlatformHost>());
            Assert.Same(session.Platform.FileDialogs, app.Services.GetRequiredService<IFileDialogService>());
            Assert.Same(session.Platform.FileDialogs, FileDialogAmbient.TryGet(session.Arena));

            var root = Assert.IsType<BrowserDiRoot>(session.RootComponent);
            Assert.Equal("Hello Browser", root.Greeting.Value);

            session.Platform.AriaBridge.SetClientActive(true);
            var first = session.RenderFrame(forceRender: true);
            Assert.False(first.Skipped);
            Assert.True(first.DrawCommands > 0);
            Assert.True(jsHost.RgbaPresentedFrameCount >= 1);
            Assert.NotEmpty(jsHost.AppliedAriaBatches);
            var lightPixels = session.SkiaBackend.PixelBufferRgba.ToArray();

            // Theme toggle on ConfigProvider (bound to session's isolated scheduler) changes rendered Skia pixels.
            var antConfig = app.Services.GetRequiredService<ConfigProvider>();
            using (session.EnterSchedulerScope())
            {
                antConfig.UpdateTheme(new ThemeConfig { Algorithms = [ThemeAlgorithm.Dark] });
            }
            var darkFrame = session.RenderFrame(forceRender: true);
            Assert.False(darkFrame.Skipped);
            var darkPixels = session.SkiaBackend.PixelBufferRgba.ToArray();
            Assert.False(lightPixels.AsSpan().SequenceEqual(darkPixels));

            // Coalesced single-threaded requestAnimationFrame loop renders cleanly on flush.
            session.StartAnimationLoop();
            Assert.Equal(1, jsHost.PendingAnimationFrameCount);
            var beforeFrames = session.RenderedFrames;
            session.RequestBrowserRender();
            _ = jsHost.FlushAnimationFrames(32.0);
            Assert.True(session.RenderedFrames > beforeFrames);
            session.StopAnimationLoop();

            // Resize updates viewport metrics and canvas configuration.
            session.Resize(800f, 500f, 2f);
            Assert.Equal(800f, session.Context.ViewportWidth, 0.5f);
            Assert.Equal(500f, session.Context.ViewportHeight, 0.5f);
            Assert.Equal(2f, session.Context.ScaleFactor, 0.01f);

            // Browser file dialog service integrates end-to-end through DI.
            jsHost.EnqueueFilePickerResult(new SelectedFileInfo("doc.pdf", "doc.pdf", 512));
            var picked = await app.Services.GetRequiredService<IFileDialogService>().ShowOpenFileDialogAsync();
            Assert.Single(picked);
            Assert.Equal("doc.pdf", picked[0].Name);

            // Router navigation works inside unified Browser host.
            var router = app.Services.GetRequiredService<WowRouter>();
            var nav = await router.NavigateAsync("/about");
            Assert.Equal(NavigationStatus.Succeeded, nav.Status);
            Assert.Equal("/about", router.CurrentLocation.Value.Path);
        }

        Assert.False(browserServices.IsRunning);
    }

    [Fact]
    public void UnifiedHostProjects_AreRegisteredFlowCompilerAndRespectDesktopSkiaIsolation()
    {
        var root = FindRepoRoot();
        var slnx = File.ReadAllText(Path.Combine(root, "WowUI.slnx"));
        Assert.Contains("src/WowUI.Mobile/WowUI.Mobile.csproj", slnx, StringComparison.Ordinal);
        Assert.Contains("src/WowUI.Browser/WowUI.Browser.csproj", slnx, StringComparison.Ordinal);

        var mobileCsproj = File.ReadAllText(Path.Combine(root, "src", "WowUI.Mobile", "WowUI.Mobile.csproj"));
        Assert.Contains("WowUI.Hosting.csproj", mobileCsproj, StringComparison.Ordinal);
        Assert.Contains("WowUI.Platform.Mobile.csproj", mobileCsproj, StringComparison.Ordinal);
        Assert.Contains("WowUI.Compiler.csproj", mobileCsproj, StringComparison.Ordinal);
        Assert.Contains("PrivateAssets=\"none\"", mobileCsproj, StringComparison.Ordinal);
        Assert.DoesNotContain("SkiaSharp", mobileCsproj, StringComparison.OrdinalIgnoreCase);

        var browserCsproj = File.ReadAllText(Path.Combine(root, "src", "WowUI.Browser", "WowUI.Browser.csproj"));
        Assert.Contains("WowUI.Hosting.csproj", browserCsproj, StringComparison.Ordinal);
        Assert.Contains("WowUI.Platform.Browser.csproj", browserCsproj, StringComparison.Ordinal);
        Assert.Contains("WowUI.Compiler.csproj", browserCsproj, StringComparison.Ordinal);
        Assert.Contains("PrivateAssets=\"none\"", browserCsproj, StringComparison.Ordinal);

        var desktopCsproj = File.ReadAllText(Path.Combine(root, "src", "WowUI.Desktop", "WowUI.Desktop.csproj"));
        Assert.DoesNotContain("SkiaSharp", desktopCsproj, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("WowUI.Rendering.Web", desktopCsproj, StringComparison.OrdinalIgnoreCase);
    }

    public sealed record GreetingToken(string Value);

    public sealed class MobileDiRoot(GreetingToken greeting) : WowComponent
    {
        public GreetingToken Greeting { get; } = greeting;

        protected override NodeId Build(ref ComponentMountContext ctx, ref DisposableBag disposables)
        {
            var root = ctx.CreateElement(ElementTag.Div, "mobile-di-root");
            var label = ctx.CreateElement(ElementTag.Text, "mobile-di-text");
            ctx.Arena.SetText(label, Greeting.Value);
            ctx.AttachChild(root, label);
            return root;
        }
    }

    public sealed class BrowserDiRoot(GreetingToken greeting) : WowComponent
    {
        public GreetingToken Greeting { get; } = greeting;

        protected override NodeId Build(ref ComponentMountContext ctx, ref DisposableBag disposables)
        {
            var root = ctx.CreateElement(ElementTag.Div, "browser-di-root");
            var btn = new AntButton { Type = AntButtonType.Primary, Text = Greeting.Value };
            ctx.MountChild(btn, root, ref disposables);
            return root;
        }
    }

    private sealed class MobileSimplePage(string title) : WowComponent
    {
        protected override NodeId Build(ref ComponentMountContext ctx, ref DisposableBag disposables)
        {
            var root = ctx.CreateElement(ElementTag.Text, "mobile-page");
            ctx.Arena.SetText(root, title);
            return root;
        }
    }

    private sealed class BrowserSimplePage(string title) : WowComponent
    {
        protected override NodeId Build(ref ComponentMountContext ctx, ref DisposableBag disposables)
        {
            var root = ctx.CreateElement(ElementTag.Text, "browser-page");
            ctx.Arena.SetText(root, title);
            return root;
        }
    }
}
