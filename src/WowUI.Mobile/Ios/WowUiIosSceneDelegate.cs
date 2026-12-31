#if IOS
#pragma warning disable CA1422 // Compatibility across iOS 15..27 SDKs
#pragma warning disable CA1711 // Standard UIKit UISceneDelegate naming convention
using Foundation;
using UIKit;
using WowUI.Platform.Abstractions;
using WowUI.Platform.Mobile;
using WowUI.Platform.Mobile.Ios;
using WowUI.Rendering.Abstractions;

namespace WowUI.Mobile.Ios;

/// <summary>
/// Non-generic base <see cref="UIWindowSceneDelegate"/> for WowUI iOS applications. Encapsulates
/// <see cref="IosSurfaceHost"/>, <see cref="IosPlatformNotificationAdapter"/>, <see cref="IosMobilePermissionService"/>,
/// <see cref="MobilePlatformHost"/>, <see cref="UIWindow"/>, <see cref="WowUiIosViewController"/>,
/// <see cref="IosDisplayLinkPacer"/> native <c>CADisplayLink</c> startup, and foreground/background Metal suspension.
/// Provides virtual hooks symmetric with <c>WowUiAndroidActivity</c>.
/// </summary>
public abstract class WowUiIosSceneDelegate : UIWindowSceneDelegate
{
    private DeferredNotificationCenter? _deferredNotifications;
    private IMobileDeviceFeatureService? _ownedDeviceService;
    private IMobileSensorService? _ownedSensorService;
    private IMobileLocationService? _ownedLocationService;
    private IMobileCameraPreviewService? _ownedCameraPreviewService;
    private IMobileLiveActivityService? _ownedLiveActivityService;

    /// <inheritdoc />
    public override UIWindow? Window { get; set; }

    /// <summary>Root <see cref="WowUiIosViewController"/> hosting the <see cref="WowUiIosMetalView"/>.</summary>
    protected WowUiIosViewController? RootController { get; private set; }

    /// <summary>Active <see cref="WowUiIosMetalView"/> once loaded by <see cref="RootController"/>.</summary>
    protected WowUiIosMetalView? MetalView => RootController?.MetalView;

    /// <summary>Active iOS <c>CAMetalLayer</c> surface host.</summary>
    protected IosSurfaceHost? IosHost { get; private set; }

    /// <summary>Unified mobile platform host wrapping <see cref="IosHost"/>.</summary>
    protected MobilePlatformHost? PlatformHost { get; private set; }

    /// <summary>Built <see cref="WowUIMobileApplication"/> when using the default <see cref="CreateCustomSession"/> pipeline.</summary>
    protected WowUIMobileApplication? MobileApplication { get; private set; }

    /// <summary>Active <see cref="WowUIMobileSession"/> running in this scene.</summary>
    protected WowUIMobileSession? Session { get; private set; }

    /// <summary>Active iOS notification adapter connected to <see cref="IosSurfaceHost.Notifications"/>.</summary>
    protected IIosNotificationAdapter? NotificationAdapter { get; private set; }

    /// <summary>Active native iOS runtime permission service.</summary>
    protected IosMobilePermissionService? PermissionService { get; private set; }

    /// <summary>Active mobile device feature service wired into <see cref="IosHost"/>.</summary>
    protected IMobileDeviceFeatureService? DeviceService { get; private set; }

    /// <summary>Initial Retina display scale resolved for this <see cref="UIWindowScene"/>.</summary>
    protected float DisplayScale { get; private set; } = 3f;

    /// <summary>True once <see cref="RootController"/> has attached the Metal layer with non-zero bounds.</summary>
    protected bool IsSurfaceAttached => RootController?.IsSurfaceAttached ?? false;

    /// <summary>Controls whether 120Hz ProMotion frame pacing is enabled on <see cref="IosDisplayLinkPacer"/> (default <see langword="true"/>).</summary>
    protected virtual bool EnableProMotion => true;

    /// <summary>
    /// When <see langword="true"/> (default), <see cref="DidDisconnect"/> disposes <see cref="Session"/>
    /// (which also disposes <see cref="PlatformHost"/>). Override to <see langword="false"/> when a subclass
    /// wraps and owns the session lifecycle externally.
    /// </summary>
    protected virtual bool OwnsSession => true;

    /// <summary>Creates the iOS notification adapter for <see cref="IosSurfaceHostOptions.NotificationAdapter"/>.</summary>
    protected virtual IIosNotificationAdapter CreateNotificationAdapter()
        => new IosPlatformNotificationAdapter();

    /// <summary>Creates the iOS clipboard adapter for <see cref="IosSurfaceHostOptions.ClipboardAdapter"/>.</summary>
    protected virtual IIosClipboardAdapter? CreateClipboardAdapter()
        => new IosPlatformClipboardAdapter();

    /// <summary>Creates the live iOS Taptic Engine haptics service for <see cref="IosSurfaceHostOptions.HapticsService"/>.</summary>
    protected virtual IMobileHapticsService CreateHapticsService()
        => new IosMobileHapticsService();

    /// <summary>Creates the live iOS <c>UIDocumentPickerViewController</c> file dialog service.</summary>
    protected virtual IFileDialogService CreateFileDialogService()
        => new IosFileDialogService();

    /// <summary>Creates the live iOS <c>UIActivityViewController</c> share sheet service.</summary>
    protected virtual IMobileShareService CreateShareService()
        => new IosMobileShareService();

    /// <summary>Creates the live iOS <c>CoreMotion</c> and barometer sensor service.</summary>
    protected virtual IMobileSensorService CreateSensorService()
        => new IosMobileSensorService();

    /// <summary>Creates the live iOS Face ID / Touch ID biometric authentication service.</summary>
    protected virtual IMobileBiometricService CreateBiometricService()
        => new IosMobileBiometricService();

    /// <summary>Creates the live iOS <c>CLLocationManager</c> geolocation service.</summary>
    protected virtual IMobileLocationService CreateLocationService(IosMobilePermissionService permissions)
        => new IosMobileLocationService(permissions);

    /// <summary>Creates the live iOS <c>AVCaptureSession</c> in-app camera viewfinder streaming service.</summary>
    protected virtual IMobileCameraPreviewService CreateCameraPreviewService(IosMobilePermissionService permissions)
        => new IosMobileCameraPreviewService(permissions);

    /// <summary>Creates the live iOS 16.2+ Dynamic Island / ActivityKit bridge service.</summary>
    protected virtual IMobileLiveActivityService CreateLiveActivityService(INotificationCenter notifications)
        => new IosMobileLiveActivityService(fallbackNotifications: notifications);

    /// <summary>Creates the native iOS permission service for <see cref="IosSurfaceHostOptions.PermissionService"/>.</summary>
    protected virtual IosMobilePermissionService CreatePermissionService()
        => new IosMobilePermissionService();

    /// <summary>Creates optional configuration for <see cref="IosMobileDeviceService"/> (such as <c>CFBundleAlternateIcons</c> mappings).</summary>
    protected virtual IosMobileDeviceServiceOptions? CreateDeviceServiceOptions() => null;

    /// <summary>Creates the live iOS device feature service injected into <see cref="IosSurfaceHostOptions.DeviceService"/>.</summary>
    /// <param name="notifications">Shared host notification center.</param>
    /// <param name="permissions">Live iOS runtime permission service.</param>
    protected virtual IMobileDeviceFeatureService? CreateDeviceService(
        INotificationCenter notifications,
        IosMobilePermissionService permissions)
        => new IosMobileDeviceService(notifications, permissions, CreateDeviceServiceOptions());

    /// <summary>Configures DI services, design systems (e.g. <c>UseAntDesignMobile</c>), and mobile options on <paramref name="builder"/>.</summary>
    protected virtual void ConfigureApplication(WowUIMobileApplicationBuilder builder) { }

    /// <summary>Creates the <see cref="WowUIMobileSession"/> from the built <paramref name="app"/> (typically <c>app.CreateSession&lt;TView&gt;()</c>).</summary>
    protected virtual WowUIMobileSession CreateSession(WowUIMobileApplication app)
        => throw new NotImplementedException(
            "Override CreateSession(WowUIMobileApplication) or CreateCustomSession(MobilePlatformHost, IosMobilePermissionService).");

    /// <summary>
    /// Creates the <see cref="WowUIMobileSession"/> bound to <paramref name="platformHost"/> and <paramref name="permissions"/>.
    /// The default implementation builds a <see cref="WowUIMobileApplication"/> via <see cref="ConfigureApplication"/> and invokes <see cref="CreateSession"/>.
    /// </summary>
    protected virtual WowUIMobileSession CreateCustomSession(
        MobilePlatformHost platformHost,
        IosMobilePermissionService permissions)
    {
        ArgumentNullException.ThrowIfNull(platformHost);
        ArgumentNullException.ThrowIfNull(permissions);

        var builder = WowUIMobileApplication.CreateBuilder();
        builder.ConfigureMobile(m =>
        {
            m.Platform = TargetPlatformKind.IOS;
            m.ExistingPlatformHost = platformHost;
            m.OwnsPlatformHost = true;
            m.PermissionService = permissions;
            m.DeviceService = DeviceService;
        });
        ConfigureApplication(builder);
        MobileApplication = builder.Build();
        return CreateSession(MobileApplication);
    }

    /// <summary>Invoked immediately after <see cref="Session"/> is created and before the window is presented.</summary>
    protected virtual void OnSessionCreated(WowUIMobileSession session) { }

    /// <summary>Invoked when <see cref="RootController"/> completes <c>ViewDidAppear</c> (after surface attachment when bounds are valid).</summary>
    protected virtual void OnViewDidAppear() { }

    /// <summary>Invoked after each non-skipped frame rendered and flushed by <see cref="RootController"/>.</summary>
    protected virtual void OnFrameRendered(string reason, FrameMetrics frame) { }

    /// <summary>Renders one WowUI frame and flushes the Impeller Metal backend if the surface is attached and foregrounded.</summary>
    protected FrameMetrics RenderAndFlush(string reason, bool forceRender = false)
        => RootController is { } controller
            ? controller.RenderAndFlush(reason, forceRender)
            : default;

    /// <inheritdoc />
    public override void WillConnect(UIScene scene, UISceneSession session, UISceneConnectionOptions connectionOptions)
    {
        if (scene is not UIWindowScene windowScene)
        {
            return;
        }

        var bounds = windowScene.CoordinateSpace.Bounds;
        var scale = ResolveWindowSceneScale(windowScene);
        DisplayScale = scale;

        var notificationAdapter = CreateNotificationAdapter();
        var clipboardAdapter = CreateClipboardAdapter();
        var hapticsService = CreateHapticsService();
        var fileDialogService = CreateFileDialogService();
        var shareService = CreateShareService();
        var permissionService = CreatePermissionService();
        var sensorService = CreateSensorService();
        var biometricService = CreateBiometricService();
        var locationService = CreateLocationService(permissionService);
        var cameraPreviewService = CreateCameraPreviewService(permissionService);
        var deferredNotifications = new DeferredNotificationCenter();
        var liveActivityService = CreateLiveActivityService(deferredNotifications);
        var deviceService = CreateDeviceService(deferredNotifications, permissionService);
        NotificationAdapter = notificationAdapter;
        PermissionService = permissionService;
        _deferredNotifications = deferredNotifications;
        _ownedDeviceService = deviceService;
        _ownedSensorService = sensorService;
        _ownedLocationService = locationService;
        _ownedCameraPreviewService = cameraPreviewService;
        _ownedLiveActivityService = liveActivityService;

        var iosHost = new IosSurfaceHost(new IosSurfaceHostOptions
        {
            InitialLogicalWidth = bounds.Width > 0 ? (float)bounds.Width : 393f,
            InitialLogicalHeight = bounds.Height > 0 ? (float)bounds.Height : 852f,
            InitialScaleFactor = scale,
            EnableProMotion = EnableProMotion,
            NotificationAdapter = notificationAdapter,
            ClipboardAdapter = clipboardAdapter,
            PermissionService = permissionService,
            DeviceService = deviceService,
            HapticsService = hapticsService,
            FileDialogService = fileDialogService,
            ShareService = shareService,
            SensorService = sensorService,
            BiometricService = biometricService,
            LocationService = locationService,
            CameraPreviewService = cameraPreviewService,
            LiveActivityService = liveActivityService
        });
        deferredNotifications.Attach(iosHost.Notifications);
        DeviceService = iosHost.DeviceFeatures;

        if (notificationAdapter is IosPlatformNotificationAdapter platformNotifications)
        {
            platformNotifications.AttachNotificationCenter(iosHost.Notifications);
        }

        var platformHost = new MobilePlatformHost(iosHost);
        IosHost = iosHost;
        PlatformHost = platformHost;

        var mobileSession = CreateCustomSession(platformHost, permissionService);
        Session = mobileSession;
        OnSessionCreated(mobileSession);

        var controller = new WowUiIosViewController(
            platformHost,
            iosHost,
            mobileSession,
            scale,
            OnFrameRendered,
            OnViewDidAppear);
        RootController = controller;

        if (deviceService is IosMobileDeviceService iosDeviceService)
        {
            iosDeviceService.AttachPresenter(() => RootController);
        }

        if (fileDialogService is IosFileDialogService iosFileDialogs)
        {
            iosFileDialogs.AttachPresenter(() => RootController);
        }

        if (shareService is IosMobileShareService iosShareService)
        {
            iosShareService.AttachPresenter(() => RootController);
        }

        if (connectionOptions?.UrlContexts is { Count: > 0 } launchUrls)
        {
            DispatchUrlContexts(launchUrls, renderImmediately: false);
        }

        platformHost.OnAppLifecycleChanged(MobileAppLifecycleState.Started);

        Window = new UIWindow(windowScene)
        {
            RootViewController = controller
        };
        Window.MakeKeyAndVisible();

        if (controller.MetalView is { } metalView)
        {
            iosHost.ImeBridge.AttachResponderAdapter(metalView);
        }

        iosHost.DisplayLink.StartNativeDisplayLink();
    }

    /// <inheritdoc />
    public override void WillEnterForeground(UIScene scene)
        => PlatformHost?.OnAppLifecycleChanged(MobileAppLifecycleState.Started);

    /// <inheritdoc />
    public override void DidBecomeActive(UIScene scene)
    {
        PermissionService?.RefreshNotificationStatus();
        PlatformHost?.OnAppLifecycleChanged(MobileAppLifecycleState.Resumed);
        if (IsSurfaceAttached)
        {
            _ = RenderAndFlush("DidBecomeActive", forceRender: true);
        }
    }

    /// <inheritdoc />
    public override void WillResignActive(UIScene scene)
        => PlatformHost?.OnAppLifecycleChanged(MobileAppLifecycleState.Paused);

    /// <inheritdoc />
    public override void DidEnterBackground(UIScene scene)
        => PlatformHost?.OnAppLifecycleChanged(MobileAppLifecycleState.Stopped);

    /// <inheritdoc />
    public override void OpenUrlContexts(UIScene scene, NSSet<UIOpenUrlContext> urlContexts)
    {
        if (urlContexts is { Count: > 0 })
        {
            DispatchUrlContexts(urlContexts, renderImmediately: IsSurfaceAttached);
        }
    }

    private void DispatchUrlContexts(NSSet<UIOpenUrlContext> urlContexts, bool renderImmediately)
    {
        if (Session is not { } activeSession)
        {
            return;
        }

        var handledAny = false;
        foreach (var ctx in urlContexts)
        {
            var raw = ctx.Url?.AbsoluteString;
            if (!string.IsNullOrWhiteSpace(raw) && activeSession.HandleDeepLink(raw))
            {
                handledAny = true;
            }
        }

        if (handledAny && renderImmediately)
        {
            _ = RenderAndFlush("DeepLink", forceRender: true);
        }
    }

    /// <inheritdoc />
    public override void DidDisconnect(UIScene scene)
    {
        PlatformHost?.OnAppLifecycleChanged(MobileAppLifecycleState.Destroyed);
        IosHost?.DisplayLink.StopNativeDisplayLink();

        if (_ownedDeviceService is IosMobileDeviceService iosDeviceService)
        {
            iosDeviceService.AttachPresenter(null);
        }

        if (IosHost?.FileDialogs is IosFileDialogService iosFileDialogs)
        {
            iosFileDialogs.AttachPresenter(null);
        }

        if (IosHost?.Share is IosMobileShareService iosShareService)
        {
            iosShareService.AttachPresenter(null);
        }

        RootController?.Dispose();
        RootController = null;

        if (OwnsSession)
        {
            Session?.Dispose();
        }
        Session = null;

        MobileApplication?.Dispose();
        MobileApplication = null;

        PlatformHost = null;
        IosHost = null;

        _ownedDeviceService?.Dispose();
        _ownedDeviceService = null;
        DeviceService = null;

        _ownedSensorService?.Dispose();
        _ownedSensorService = null;

        _ownedLocationService?.Dispose();
        _ownedLocationService = null;

        _ownedCameraPreviewService?.Dispose();
        _ownedCameraPreviewService = null;

        _ownedLiveActivityService?.Dispose();
        _ownedLiveActivityService = null;

        _deferredNotifications?.Dispose();
        _deferredNotifications = null;

        if (NotificationAdapter is IDisposable disposableNotifications)
        {
            disposableNotifications.Dispose();
        }
        NotificationAdapter = null;

        PermissionService?.Dispose();
        PermissionService = null;

        Window?.Dispose();
        Window = null;
    }

    private static float ResolveWindowSceneScale(UIWindowScene windowScene)
    {
        var scale = (float)windowScene.TraitCollection.DisplayScale;
        if (scale <= 0f)
        {
            scale = (float)windowScene.Screen.Scale;
        }

        return scale > 0f ? scale : 3f;
    }
}
#pragma warning restore CA1711
#pragma warning restore CA1422
#endif
