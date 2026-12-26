using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using WowUI.AntDesign;
using WowUI.AntDesign.Mobile;
using WowUI.Browser;
using WowUI.Controls;
using WowUI.Core;
using WowUI.Hosting;
using WowUI.Mobile;
using WowUI.Platform.Abstractions;
using WowUI.Platform.Browser;
using WowUI.Platform.Mobile;
using WowUI.Platform.Mobile.Android;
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
    public void MobileHost_DiResolvesDeviceFeaturesAndClipboard_ForDefaultAndInjectedServices()
    {
        // 1. Default DI resolves HeadlessMobileDeviceFeatureService and AndroidClipboard once session starts.
        var defaultBuilder = WowUIMobileApplication.CreateBuilder();
        defaultBuilder.Logging.ClearProviders();
        defaultBuilder.ConfigureMobile(m => m.Platform = TargetPlatformKind.Android);
        using (var defaultApp = defaultBuilder.Build())
        {
            Assert.Throws<InvalidOperationException>(() => defaultApp.Services.GetRequiredService<IMobileDeviceFeatureService>());
            Assert.Throws<InvalidOperationException>(() => defaultApp.Services.GetRequiredService<IClipboard>());

            using var defaultSession = defaultApp.CreateSession();
            var mobileServices = defaultApp.Services.GetRequiredService<IWowUIMobileServices>();
            var resolvedDevice = defaultApp.Services.GetRequiredService<IMobileDeviceFeatureService>();
            var resolvedClipboard = defaultApp.Services.GetRequiredService<IClipboard>();

            Assert.IsType<HeadlessMobileDeviceFeatureService>(resolvedDevice);
            Assert.Same(defaultSession.Platform.DeviceFeatures, resolvedDevice);
            Assert.Same(mobileServices.DeviceFeatures, resolvedDevice);
            Assert.Same(defaultSession.Platform.Clipboard, resolvedClipboard);
            Assert.Same(mobileServices.Clipboard, resolvedClipboard);
            Assert.True(resolvedClipboard.SetText("default-clipboard"));
            Assert.True(resolvedClipboard.TryGetText(out var defaultText));
            Assert.Equal("default-clipboard", defaultText);
        }

        // 2. Injected IMobileDeviceFeatureService via ConfigureMobile(m => m.DeviceService = ...) resolves through DI & constructor injection.
        var customIosDevice = new TestMobileDeviceFeatureService();
        var iosBuilder = WowUIMobileApplication.CreateBuilder();
        iosBuilder.Logging.ClearProviders();
        iosBuilder.ConfigureMobile(m =>
        {
            m.Platform = TargetPlatformKind.IOS;
            m.DeviceService = customIosDevice;
        });
        using (var iosApp = iosBuilder.Build())
        using (var iosSession = iosApp.CreateSession<MobileDeviceAndClipboardDiRoot>())
        {
            var root = Assert.IsType<MobileDeviceAndClipboardDiRoot>(iosSession.RootComponent);
            Assert.Same(customIosDevice, iosApp.Services.GetRequiredService<IMobileDeviceFeatureService>());
            Assert.Same(customIosDevice, iosSession.Platform.DeviceFeatures);
            Assert.Same(customIosDevice, root.DeviceFeatures);
            Assert.Same(iosSession.Platform.Clipboard, root.Clipboard);
            Assert.Same(iosSession.Platform.Clipboard, iosApp.Services.GetRequiredService<IClipboard>());
        }

        // 3. Custom AndroidClipboard adapter + custom IMobileDeviceFeatureService via ExistingPlatformHost resolve identically through DI & InputServicesAmbient.
        var customClipboardAdapter = new TestAndroidClipboardAdapter();
        var customAndroidDevice = new TestMobileDeviceFeatureService();
        using var androidSurfaceHost = new AndroidSurfaceHost(new AndroidSurfaceHostOptions
        {
            ClipboardAdapter = customClipboardAdapter,
            DeviceService = customAndroidDevice
        });
        using var androidPlatform = new MobilePlatformHost(androidSurfaceHost);
        var androidBuilder = WowUIMobileApplication.CreateBuilder();
        androidBuilder.Logging.ClearProviders();
        androidBuilder.ConfigureMobile(m =>
        {
            m.ExistingPlatformHost = androidPlatform;
            m.OwnsPlatformHost = false;
        });
        using (var androidApp = androidBuilder.Build())
        using (var androidSession = androidApp.CreateSession<MobileDeviceAndClipboardDiRoot>())
        {
            var root = Assert.IsType<MobileDeviceAndClipboardDiRoot>(androidSession.RootComponent);
            var diClipboard = androidApp.Services.GetRequiredService<IClipboard>();
            var diDevice = androidApp.Services.GetRequiredService<IMobileDeviceFeatureService>();

            Assert.Same(customAndroidDevice, diDevice);
            Assert.Same(customAndroidDevice, root.DeviceFeatures);
            Assert.Same(androidPlatform.Clipboard, diClipboard);
            Assert.Same(androidPlatform.Clipboard, root.Clipboard);
            Assert.Same(androidPlatform.Clipboard, InputServicesAmbient.TryGetClipboard(androidSession.Arena));

            Assert.True(diClipboard.SetText("injected-adapter-payload"));
            Assert.True(root.Clipboard.TryGetText(out var pasted));
            Assert.Equal("injected-adapter-payload", pasted);
            Assert.Equal(1, customClipboardAdapter.SetCalls);
            Assert.Equal(1, customClipboardAdapter.GetCalls);
        }
    }

    [Fact]
    public async Task MobileHost_UseRouter_WiresBackNavigationAutomatically_AndAnimatesRouterOutletTransitionsZeroLeak()
    {
        var builder = WowUIMobileApplication.CreateBuilder();
        builder.Logging.ClearProviders();
        builder.ConfigureMobile(m =>
        {
            m.Platform = TargetPlatformKind.Android;
            m.InitialSafeArea = new SafeAreaInsets(0f, 0f, 0f, 0f);
        });
        builder.UseRouter(routes => routes
            .Map("/", static _ => new MobileSimplePage("Root"))
            .Map("/step1", static _ => new MobileSimplePage("Step 1"))
            .Map("/step2", static _ => new MobileSimplePage("Step 2")));

        using var app = builder.Build();
        using var session = app.CreateSession();
        var router = app.Services.GetRequiredService<WowRouter>();

        // Verify ZERO manual OnBackRequested / CanHandleAppBack wiring is required.
        Assert.Null(session.OnBackRequested);
        Assert.Null(session.CanHandleAppBack);

        var backStates = new List<bool>();
        session.BackStateChanged += backStates.Add;

        var baselineBeforeMount = session.Arena.ActiveCount;
        var root = new MobileRouterOutletRoot(transitionDurationMs: 200f);
        session.Mount(root, ownsComponent: false);

        session.Platform.OnAppLifecycleChanged(MobileAppLifecycleState.Resumed);
        session.Platform.OnSurfaceCreated(0x2201, physicalWidth: 800, physicalHeight: 1200, scaleFactor: 2f);
        var initialFrame = session.RenderFrame(forceRender: true);
        Assert.False(initialFrame.Skipped);

        Assert.Equal("/", router.CurrentLocation.Value.Path);
        Assert.False(session.CanHandleBack);
        Assert.False(session.HandleBackNavigation());
        Assert.Empty(backStates);
        // Initial mount skips enter transition (instant mount).
        Assert.Equal(0, session.Context.Animations.ActiveTransitionCount);
        var nodesAtRoot = session.Arena.ActiveCount;

        // 1. Navigate / -> /step1: automatically enables CanHandleBack, fires BackStateChanged(true),
        //    and starts Opacity + TranslateX enter transitions on RouterOutlet's active child.
        var nav1 = await router.NavigateAsync("/step1");
        Assert.Equal(NavigationStatus.Succeeded, nav1.Status);
        session.Scheduler.FlushFrame();

        Assert.Equal("/step1", router.CurrentLocation.Value.Path);
        Assert.True(session.CanHandleBack);
        Assert.Equal([true], backStates);

        var step1Node = root.Outlet.ActiveChild!.RootNode;
        Assert.False(step1Node.IsNone);
        Assert.True(session.Context.Animations.HasActiveTransition(step1Node, AnimatableProperty.Opacity));
        Assert.True(session.Context.Animations.HasActiveTransition(step1Node, AnimatableProperty.TranslateX));
        Assert.True(session.NeedsContinuousFrames);

        // Step mid-transition (100ms of 200ms): verify compositor opacity & translateX interpolate cleanly.
        _ = session.RenderFrame(forceRender: false, deltaMs: 50.0);
        _ = session.RenderFrame(forceRender: false, deltaMs: 50.0);
        var midVisual = session.Arena.GetVisualStyle(step1Node);
        Assert.InRange(midVisual.Opacity, 0.25f, 1f);
        Assert.InRange(midVisual.TranslateX, 0f, 18f);

        // Finish forward transition (> 200ms total).
        for (var i = 0; i < 3; i++)
        {
            _ = session.RenderFrame(forceRender: false, deltaMs: 50.0);
        }
        Assert.Equal(0, session.Context.Animations.ActiveTransitionCount);
        Assert.False(session.Context.Animations.HasActiveAnimations);
        Assert.False(session.NeedsContinuousFrames);
        Assert.Equal(1f, session.Arena.GetVisualStyle(step1Node).Opacity, precision: 2);
        Assert.Equal(0f, session.Arena.GetVisualStyle(step1Node).TranslateX, precision: 2);

        // 2. Navigate /step1 -> /step2: CanHandleBack stays true (no duplicate event) and transitions finish cleanly.
        var nav2 = await router.NavigateAsync("/step2");
        Assert.Equal(NavigationStatus.Succeeded, nav2.Status);
        session.Scheduler.FlushFrame();

        Assert.Equal("/step2", router.CurrentLocation.Value.Path);
        Assert.True(session.CanHandleBack);
        Assert.Equal([true], backStates);

        var step2Node = root.Outlet.ActiveChild!.RootNode;
        Assert.True(session.Context.Animations.HasActiveTransition(step2Node, AnimatableProperty.Opacity));
        Assert.True(session.Context.Animations.HasActiveTransition(step2Node, AnimatableProperty.TranslateX));
        for (var i = 0; i < 5; i++)
        {
            _ = session.RenderFrame(forceRender: false, deltaMs: 50.0);
        }
        Assert.Equal(0, session.Context.Animations.ActiveTransitionCount);

        // 3. Unwind /step2 -> /step1 via session.HandleBackNavigation() with ZERO manual OnBackRequested wiring.
        Assert.True(session.HandleBackNavigation());
        session.Scheduler.FlushFrame();
        Assert.Equal("/step1", router.CurrentLocation.Value.Path);
        Assert.True(session.CanHandleBack);
        Assert.Equal([true], backStates);

        var backStep1Node = root.Outlet.ActiveChild!.RootNode;
        Assert.True(session.Context.Animations.HasActiveTransition(backStep1Node, AnimatableProperty.Opacity));
        Assert.True(session.Context.Animations.HasActiveTransition(backStep1Node, AnimatableProperty.TranslateX));
        _ = session.RenderFrame(forceRender: false, deltaMs: 16.0);
        Assert.True(
            session.Arena.GetVisualStyle(backStep1Node).TranslateX < 0f,
            $"Expected back transition to enter from negative TranslateX, got {session.Arena.GetVisualStyle(backStep1Node).TranslateX:F2}.");
        for (var i = 0; i < 5; i++)
        {
            _ = session.RenderFrame(forceRender: false, deltaMs: 50.0);
        }
        Assert.Equal(0, session.Context.Animations.ActiveTransitionCount);

        // 4. Unwind /step1 -> /: CanHandleBack transitions to false and fires BackStateChanged(false).
        Assert.True(session.HandleBackNavigation());
        session.Scheduler.FlushFrame();
        Assert.Equal("/", router.CurrentLocation.Value.Path);
        Assert.False(session.CanHandleBack);
        Assert.Equal([true, false], backStates);
        for (var i = 0; i < 5; i++)
        {
            _ = session.RenderFrame(forceRender: false, deltaMs: 50.0);
        }
        Assert.Equal(0, session.Context.Animations.ActiveTransitionCount);
        Assert.False(session.NeedsContinuousFrames);

        // 5. At history root (/): HandleBackNavigation() yields false to OS.
        Assert.False(session.HandleBackNavigation());
        Assert.Equal("/", router.CurrentLocation.Value.Path);
        Assert.Equal([true, false], backStates);
        Assert.Equal(nodesAtRoot, session.Arena.ActiveCount);

        // 6. Unmounting root + RouterOutlet leaves zero leaked nodes and zero active transitions.
        root.Unmount(session.Arena);
        root.Dispose();
        session.Scheduler.FlushFrame();
        Assert.Equal(baselineBeforeMount, session.Arena.ActiveCount);
        Assert.Equal(0, session.Context.Animations.ActiveTransitionCount);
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
            var lightCapture = session.CaptureRenderedFrame();
            Assert.True(lightCapture.Succeeded);
            var lightPixels = lightCapture.Frame.Pixels.ToArray();

            // Theme toggle on ConfigProvider (bound to session's isolated scheduler) changes rendered GPU pixels.
            var antConfig = app.Services.GetRequiredService<ConfigProvider>();
            using (session.EnterSchedulerScope())
            {
                antConfig.UpdateTheme(new ThemeConfig { Algorithms = [ThemeAlgorithm.Dark] });
            }
            var darkFrame = session.RenderFrame(forceRender: true);
            Assert.False(darkFrame.Skipped);
            var darkCapture = session.CaptureRenderedFrame();
            Assert.True(darkCapture.Succeeded);
            var darkPixels = darkCapture.Frame.Pixels.ToArray();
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
        Assert.Contains("WowUI.Rendering.Gpu.csproj", browserCsproj, StringComparison.Ordinal);
        Assert.Contains("WowUI.Compiler.csproj", browserCsproj, StringComparison.Ordinal);
        Assert.Contains("PrivateAssets=\"none\"", browserCsproj, StringComparison.Ordinal);
        Assert.DoesNotContain("SkiaSharp", browserCsproj, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("WowUI.Rendering.Web", browserCsproj, StringComparison.OrdinalIgnoreCase);

        Assert.Contains("WowUI.Rendering.Gpu.csproj", mobileCsproj, StringComparison.Ordinal);
        Assert.DoesNotContain("WowUI.Rendering.Impeller", mobileCsproj, StringComparison.OrdinalIgnoreCase);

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

    private sealed class MobileRouterOutletRoot(float transitionDurationMs) : WowComponent
    {
        public RouterOutlet Outlet { get; } = new() { TransitionDurationMs = transitionDurationMs };

        protected override NodeId Build(ref ComponentMountContext ctx, ref DisposableBag disposables)
        {
            var root = ctx.CreateElement(ElementTag.Div, "mobile-router-root");
            ctx.MountChild(Outlet, root, ref disposables);
            return root;
        }
    }

    private sealed class TestAndroidClipboardAdapter : IAndroidClipboardAdapter
    {
        private string? _text;
        public int GetCalls { get; private set; }
        public int SetCalls { get; private set; }
        public int ClearCalls { get; private set; }

        public bool TryGetPrimaryPlainText(out string text)
        {
            GetCalls++;
            if (_text is null)
            {
                text = string.Empty;
                return false;
            }
            text = _text;
            return true;
        }

        public bool SetPrimaryPlainText(string text)
        {
            SetCalls++;
            _text = text;
            return true;
        }

        public bool ClearPrimaryClip()
        {
            ClearCalls++;
            _text = null;
            return true;
        }
    }

    private sealed class TestMobileDeviceFeatureService : IMobileDeviceFeatureService
    {
        public bool IsNativeRuntime => true;
        public bool IsAudioPlaying { get; private set; }
        public MobileLauncherIconPreset ActiveIcon { get; private set; } = MobileLauncherIconPreset.Blue;

        public event Action<MobileBackgroundServiceSnapshot>? BackgroundServiceChanged { add { } remove { } }
        public event Action<bool, string>? AudioStateChanged { add { } remove { } }
        public event Action<MobileCameraCaptureResult>? CameraCaptureCompleted { add { } remove { } }

        public string SendNotification(string title, string body, bool urgent, int? badgeCount = null) => title;
        public void ClearNotifications() { }
        public MobileBackgroundServiceSnapshot GetBackgroundServiceSnapshot() => new(false, 0, "Test");
        public string StartBackgroundService() => "Started";
        public string StopBackgroundService() => "Stopped";
        public string StartAudio(MobileAudioPreset preset, float volume01)
        {
            IsAudioPlaying = true;
            return preset.ToString();
        }
        public string StopAudio()
        {
            IsAudioPlaying = false;
            return "Stopped";
        }
        public void SetAudioVolume(float volume01) { }
        public string GetCameraHardwareSummary() => "Test Camera";
        public string LaunchCameraCapture() => "Test Capture";
        public MobileLauncherIconPreset GetActiveLauncherIcon() => ActiveIcon;
        public string SwitchLauncherIcon(MobileLauncherIconPreset preset)
        {
            ActiveIcon = preset;
            return preset.ToString();
        }
        public void Dispose() { }
    }

    public sealed class MobileDeviceAndClipboardDiRoot(
        IMobileDeviceFeatureService deviceFeatures,
        IClipboard clipboard) : WowComponent
    {
        public IMobileDeviceFeatureService DeviceFeatures { get; } = deviceFeatures;
        public IClipboard Clipboard { get; } = clipboard;

        protected override NodeId Build(ref ComponentMountContext ctx, ref DisposableBag disposables)
        {
            var root = ctx.CreateElement(ElementTag.Div, "mobile-device-di-root");
            var label = ctx.CreateElement(ElementTag.Text, "mobile-device-di-label");
            ctx.Arena.SetText(label, DeviceFeatures.GetCameraHardwareSummary());
            ctx.AttachChild(root, label);
            return root;
        }
    }
}
