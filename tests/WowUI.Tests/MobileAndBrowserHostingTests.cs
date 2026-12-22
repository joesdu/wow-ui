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
    public void MobileHost_DiPermissionsAndNotifications_AdmConfigAutoSync_AndSessionEvents_WorkEndToEnd()
    {
        // 1. Default DI resolves HeadlessMobilePermissionService and INotificationCenter once session starts.
        var defaultBuilder = WowUIMobileApplication.CreateBuilder();
        defaultBuilder.Logging.ClearProviders();
        defaultBuilder.ConfigureMobile(m => m.Platform = TargetPlatformKind.Android);
        using (var defaultApp = defaultBuilder.Build())
        {
            Assert.Throws<InvalidOperationException>(() => defaultApp.Services.GetRequiredService<IMobilePermissionService>());
            Assert.Throws<InvalidOperationException>(() => defaultApp.Services.GetRequiredService<INotificationCenter>());

            using var defaultSession = defaultApp.CreateSession();
            var resolvedPerms = defaultApp.Services.GetRequiredService<IMobilePermissionService>();
            var resolvedNotifs = defaultApp.Services.GetRequiredService<INotificationCenter>();
            Assert.IsType<HeadlessMobilePermissionService>(resolvedPerms);
            Assert.Same(defaultSession.Platform.Permissions, resolvedPerms);
            Assert.Same(defaultSession.Platform.Notifications, resolvedNotifs);
        }

        // 2. Custom injected PermissionService + UseAntDesignMobile() SafeArea/Keyboard auto-sync + session events.
        var customPermissions = new TestMobilePermissionService();
        var builder = WowUIMobileApplication.CreateBuilder();
        builder.Logging.ClearProviders();
        builder.ConfigureMobile(m =>
        {
            m.Platform = TargetPlatformKind.IOS;
            m.InitialSafeArea = new SafeAreaInsets(Top: 59f, Right: 0f, Bottom: 34f, Left: 0f, KeyboardHeight: 0f);
            m.PermissionService = customPermissions;
        });
        // Intentionally omit SafeArea overrides on AntDesignMobileOptions to prove auto-sync from WowUIContext.SafeArea.
        builder.UseAntDesignMobile(opts => opts.Locale = AdmLocale.EnUS);

        using var app = builder.Build();
        var mobileServices = app.Services.GetRequiredService<IWowUIMobileServices>();

        var darkThemeEvents = new List<bool>();
        var backStateEvents = new List<bool>();
        var renderRequests = 0;

        using (var session = app.CreateSession<MobileServicesDiRoot>())
        {
            var root = Assert.IsType<MobileServicesDiRoot>(session.RootComponent);
            var admConfig = app.Services.GetRequiredService<AdmConfigContext>();

            // DI resolves custom IMobilePermissionService and INotificationCenter identically via container & constructor injection.
            Assert.Same(customPermissions, app.Services.GetRequiredService<IMobilePermissionService>());
            Assert.Same(customPermissions, mobileServices.Permissions);
            Assert.Same(customPermissions, session.Platform.Permissions);
            Assert.Same(customPermissions, root.Permissions);
            Assert.Same(session.Platform.Notifications, app.Services.GetRequiredService<INotificationCenter>());
            Assert.Same(session.Platform.Notifications, mobileServices.Notifications);
            Assert.Same(session.Platform.Notifications, root.Notifications);
            Assert.Same(admConfig, root.AdmConfig);

            // Initial attach auto-syncs hardware SafeArea + KeyboardHeight into AdmConfigContext.
            Assert.True(session.Context.HasSafeArea);
            Assert.Equal(59f, admConfig.SafeAreaTop, 0.01f);
            Assert.Equal(0f, admConfig.SafeAreaRight, 0.01f);
            Assert.Equal(34f, admConfig.SafeAreaBottom, 0.01f);
            Assert.Equal(0f, admConfig.SafeAreaLeft, 0.01f);
            Assert.Equal(0f, admConfig.KeyboardHeight, 0.01f);
            Assert.False(admConfig.IsKeyboardVisible);
            Assert.False(session.IsKeyboardVisible);
            Assert.Equal(new SafeAreaInsets(59f, 0f, 34f, 0f, 0f), session.SafeArea);

            session.DarkThemeChanged += darkThemeEvents.Add;
            session.BackStateChanged += backStateEvents.Add;
            session.RenderRequested += () => renderRequests++;

            session.Platform.OnAppLifecycleChanged(MobileAppLifecycleState.Resumed);
            session.Platform.OnSurfaceCreated(0x2101, physicalWidth: 1179, physicalHeight: 2556, scaleFactor: 3f);
            _ = session.RenderFrame(forceRender: true);

            // Live OnSafeAreaChanged updates hardware SafeArea separately from KeyboardHeight and raises RenderRequested.
            var rendersBeforeSafeArea = renderRequests;
            session.Platform.OnSafeAreaChanged(new SafeAreaInsets(Top: 47f, Right: 12f, Bottom: 34f, Left: 12f, KeyboardHeight: 302f));
            session.Scheduler.FlushFrame();

            Assert.Equal(47f, admConfig.SafeAreaTop, 0.01f);
            Assert.Equal(12f, admConfig.SafeAreaRight, 0.01f);
            Assert.Equal(34f, admConfig.SafeAreaBottom, 0.01f); // hardware-only, NOT 34 + 302!
            Assert.Equal(12f, admConfig.SafeAreaLeft, 0.01f);
            Assert.Equal(302f, admConfig.KeyboardHeight, 0.01f);
            Assert.True(admConfig.IsKeyboardVisible);
            Assert.True(session.IsKeyboardVisible);
            Assert.Equal(302f, session.SafeArea.KeyboardHeight, 0.01f);
            Assert.Equal(336f, session.RootPadding.Bottom, 0.01f);
            Assert.True(renderRequests > rendersBeforeSafeArea);

            // Keyboard dismiss clears KeyboardHeight and IsKeyboardVisible while preserving hardware SafeAreaBottom.
            session.Platform.IosHost!.SafeAreaObserver.OnKeyboardWillHide();
            session.Scheduler.FlushFrame();
            Assert.Equal(34f, admConfig.SafeAreaBottom, 0.01f);
            Assert.Equal(0f, admConfig.KeyboardHeight, 0.01f);
            Assert.False(admConfig.IsKeyboardVisible);
            Assert.False(session.IsKeyboardVisible);
            Assert.Equal(34f, session.RootPadding.Bottom, 0.01f);

            // DarkThemeChanged fires strictly on Light <-> Dark transitions.
            Assert.False(session.IsDarkTheme);
            admConfig.UpdateTheme(AdmThemeRegistry.CreateDarkConfig());
            session.Scheduler.FlushFrame();
            _ = session.RenderFrame(forceRender: true);
            Assert.True(session.IsDarkTheme);
            Assert.Equal([true], darkThemeEvents);

            session.ApplyTheme(); // same dark palette -> no duplicate notification
            Assert.Equal([true], darkThemeEvents);

            admConfig.UpdateTheme(AdmThemeRegistry.CreateLightConfig());
            session.Scheduler.FlushFrame();
            _ = session.RenderFrame(forceRender: true);
            Assert.False(session.IsDarkTheme);
            Assert.Equal([true, false], darkThemeEvents);

            // BackStateChanged fires when CanHandleBack transitions true <-> false.
            var hasAppBack = false;
            session.CanHandleAppBack = () => hasAppBack;
            session.OnBackRequested = () =>
            {
                if (!hasAppBack) return false;
                hasAppBack = false;
                return true;
            };
            Assert.False(session.CanHandleBack);

            hasAppBack = true;
            session.NotifyBackStateChanged();
            Assert.True(session.CanHandleBack);
            Assert.Equal([true], backStateEvents);

            session.NotifyBackStateChanged(); // unchanged -> no duplicate notification
            Assert.Equal([true], backStateEvents);

            Assert.True(session.HandleBackNavigation());
            Assert.False(session.CanHandleBack);
            Assert.Equal([true, false], backStateEvents);

            // RenderRequested fires on explicit RequestRender() and touch dispatch.
            var rendersBeforeManual = renderRequests;
            session.RequestRender();
            Assert.Equal(rendersBeforeManual + 1, renderRequests);

            session.DispatchTouch(new TouchPoint(1, 50f, 50f, 1f, TouchPhase.Began), timestampMs: 10);
            Assert.True(renderRequests >= rendersBeforeManual + 2);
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

    private sealed class TestMobilePermissionService : IMobilePermissionService
    {
        public bool IsNativeRuntime => true;
        public string RuntimeLabel => "Test Injected Permissions";

        public MobilePermissionStatus CheckStatus(MobilePermissionKind permission)
            => MobilePermissionStatus.Granted;

        public void RequestPermission(MobilePermissionKind permission, Action<MobilePermissionKind, MobilePermissionStatus> onCompleted)
            => onCompleted(permission, MobilePermissionStatus.Granted);

        public bool OpenAppSettings() => true;
    }

    public sealed class MobileServicesDiRoot(
        IMobilePermissionService permissions,
        INotificationCenter notifications,
        AdmConfigContext admConfig) : WowComponent
    {
        public IMobilePermissionService Permissions { get; } = permissions;
        public INotificationCenter Notifications { get; } = notifications;
        public AdmConfigContext AdmConfig { get; } = admConfig;

        protected override NodeId Build(ref ComponentMountContext ctx, ref DisposableBag disposables)
        {
            var root = ctx.CreateElement(ElementTag.Div, "mobile-services-root");
            var label = ctx.CreateElement(ElementTag.Text, "mobile-services-label");
            ctx.Arena.SetText(label, Permissions.RuntimeLabel);
            ctx.AttachChild(root, label);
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
