#if ANDROID
#pragma warning disable CA1422 // Compatibility across Android API 24..37 SDKs
using Android.App;
using Android.Content;
using Android.Content.PM;
using Android.Content.Res;
using Android.Graphics;
using Android.Hardware;
using Android.OS;
using Android.Runtime;
using Android.Util;
using Android.Views;
using Android.Window;
using WowUI.Core;
using WowUI.Platform.Abstractions;
using WowUI.Platform.Mobile;
using WowUI.Platform.Mobile.Android;
using AndroidOrientation = Android.Content.Res.Orientation;
using WowUiFrameMetrics = WowUI.Rendering.Abstractions.FrameMetrics;

namespace WowUI.Mobile.Android;

/// <summary>
/// Framework-level Android <see cref="Activity"/> base class that encapsulates edge-to-edge system bars,
/// live adaptive <see cref="WindowInsets"/> (status bar, display cutout, navigation bar, and soft keyboard IME),
/// theme-synchronized light/dark system bar icon contrast, <see cref="WowUiAndroidSurfaceView"/> soft-keyboard IME,
/// <see cref="ISurfaceHolderCallback"/> + <c>ANativeWindow</c> lifecycle management, batched multi-touch routing,
/// Android 13+ predictive back (<see cref="IOnBackInvokedCallback"/>) with legacy <c>OnBackPressed</c> fallback,
/// configuration/orientation tracking, and runtime permission / notification adapters.
/// </summary>
public abstract class WowUiAndroidActivity : Activity, ISurfaceHolderCallback, View.IOnApplyWindowInsetsListener
{
    private const string LogTag = "WowUI";
    private const string SavedRouteStateKey = "wowui.saved_route_path";

    /// <summary>
    /// Recommended <see cref="ConfigChanges"/> bitmask for <see cref="ActivityAttribute.ConfigurationChanges"/> so
    /// orientation, screen resize, keyboard, density, and UI-mode transitions preserve the live WowUI session
    /// without tearing down the <see cref="Activity"/>.
    /// </summary>
    public const ConfigChanges DefaultConfigurationChanges =
        ConfigChanges.Orientation
        | ConfigChanges.ScreenSize
        | ConfigChanges.ScreenLayout
        | ConfigChanges.SmallestScreenSize
        | ConfigChanges.Keyboard
        | ConfigChanges.KeyboardHidden
        | ConfigChanges.Density
        | ConfigChanges.UiMode
        | ConfigChanges.FontScale;

    private readonly Action _coalescedRenderAction;
    private readonly Action<long> _vsyncCallback;
    private Handler? _mainHandler;
    private global::Java.Lang.Runnable? _caretBlinkRunnable;
    private global::Java.Lang.Runnable? _longPressRunnable;
    private DeferredNotificationCenter? _deferredNotifications;
    private IMobileDeviceFeatureService? _ownedDeviceService;
    private IMobileSensorService? _ownedSensorService;
    private IMobileLocationService? _ownedLocationService;
    private IMobileCameraPreviewService? _ownedCameraPreviewService;
    private IMobileLiveActivityService? _ownedLiveActivityService;
    private ImeInsetsAnimationCallback? _insetsAnimationCallback;
    private global::Java.Lang.Object? _backCallbackOwner;
    private IOnBackInvokedCallback? _backInvokedCallback;
    private SensorManager? _sensorManager;
    private Sensor? _hingeSensor;
    private HingeAngleSensorListener? _hingeSensorListener;
    private float _lastHingeAngleDegrees = 180f;
    private bool _hasHingeAngle;
    private bool _hingeListenerRegistered;
    private bool _backCallbackRegistered;
    private SafeAreaInsets _lastReportedInsets;
    private bool _hasReportedInsets;
    private readonly MobileRenderRequestGate _renderGate = new();
    private bool _suppressCoalescedSchedule;
    private int _coalescedRenderPending;
    private int _coalescedRenderForce;
    private string? _coalescedRenderReason;
    private int _vsyncFrameScheduled;
    private int _touchMoveVsyncPending;
    private long _lastVsyncNanos;
    private bool _destroying;

    /// <summary>Initializes a new <see cref="WowUiAndroidActivity"/> instance.</summary>
    protected WowUiAndroidActivity()
    {
        _coalescedRenderAction = ExecuteCoalescedRender;
        _vsyncCallback = OnChoreographerVsync;
    }

    /// <summary>IME-enabled <see cref="WowUiAndroidSurfaceView"/> hosted as this activity's content view.</summary>
    protected WowUiAndroidSurfaceView? SurfaceView { get; private set; }

    /// <summary>Underlying Android surface host managing Vulkan/OpenGL ES attachment, IME, clipboard, notifications, and permissions.</summary>
    protected AndroidSurfaceHost? AndroidHost { get; private set; }

    /// <summary>Platform-neutral mobile host facade wrapping <see cref="AndroidHost"/>.</summary>
    protected MobilePlatformHost? PlatformHost { get; private set; }

    /// <summary>Unified <see cref="WowUIMobileApplication"/> built by the default <see cref="CreateCustomSession"/> pipeline, if used.</summary>
    protected WowUIMobileApplication? MobileApplication { get; private set; }

    /// <summary>Active WowUI mobile rendering and input session hosted by this activity.</summary>
    protected WowUIMobileSession? Session { get; private set; }

    /// <summary>Live Android runtime permission service wired into <see cref="AndroidHost"/> and <see cref="OnRequestPermissionsResult"/>.</summary>
    protected AndroidMobilePermissionService? PermissionService { get; private set; }

    /// <summary>Active mobile device feature service wired into <see cref="AndroidHost"/> and <see cref="OnActivityResult"/>.</summary>
    protected IMobileDeviceFeatureService? DeviceService => AndroidHost?.DeviceFeatures ?? _ownedDeviceService;

    /// <summary>Current Android display density scale factor (clamped to at least <c>1.0</c>).</summary>
    protected float DisplayDensity { get; private set; } = 1f;

    /// <summary>True while a native <c>ANativeWindow</c> surface is attached and ready for GPU presentation.</summary>
    protected bool IsSurfaceAttached { get; private set; }

    /// <summary>Total number of times a native Android surface has been attached (values &gt; 1 indicate recreation after backgrounding).</summary>
    protected int SurfaceCreatedCount { get; private set; }

    /// <summary>Total number of times the native Android surface has been destroyed.</summary>
    protected int SurfaceDestroyedCount { get; private set; }

    /// <summary>
    /// Controls whether <see cref="OnDestroy"/> disposes <see cref="Session"/> and <see cref="MobileApplication"/>.
    /// Override to return <see langword="false"/> when a custom host wrapper created in <see cref="CreateCustomSession"/>
    /// owns session disposal itself.
    /// </summary>
    protected virtual bool OwnsSession => true;

    /// <summary>
    /// Determines whether Impeller should initialize OpenGL ES 3.0 directly instead of probing Vulkan first.
    /// Defaults to <see cref="IsAndroidEmulator"/>.
    /// </summary>
    protected virtual bool ResolvePreferOpenGles() => IsAndroidEmulator();

    /// <summary>Creates the live Android notification adapter injected into <see cref="AndroidSurfaceHost"/>.</summary>
    protected virtual IAndroidNotificationAdapter CreateNotificationAdapter()
        => new AndroidPlatformNotificationAdapter(this);

    /// <summary>Creates the live Android clipboard adapter injected into <see cref="AndroidSurfaceHost"/>.</summary>
    protected virtual IAndroidClipboardAdapter CreateClipboardAdapter()
        => new AndroidPlatformClipboardAdapter(this);

    /// <summary>Creates the live Android haptic feedback service injected into <see cref="AndroidSurfaceHost"/>.</summary>
    protected virtual IMobileHapticsService CreateHapticsService()
        => new AndroidMobileHapticsService(this);

    /// <summary>Creates the live Android Storage Access Framework file/folder picker service injected into <see cref="AndroidSurfaceHost"/>.</summary>
    protected virtual IFileDialogService CreateFileDialogService()
        => new AndroidFileDialogService(this);

    /// <summary>Creates the live Android share sheet service injected into <see cref="AndroidSurfaceHost"/>.</summary>
    protected virtual IMobileShareService CreateShareService()
        => new AndroidMobileShareService(this);

    /// <summary>Creates the live Android motion and environmental sensor service injected into <see cref="AndroidSurfaceHost"/>.</summary>
    protected virtual IMobileSensorService CreateSensorService()
        => new AndroidMobileSensorService(this);

    /// <summary>Creates the live Android biometric authentication service injected into <see cref="AndroidSurfaceHost"/>.</summary>
    protected virtual IMobileBiometricService CreateBiometricService()
        => new AndroidMobileBiometricService(this);

    /// <summary>Creates the live Android GNSS/GPS and network geolocation service injected into <see cref="AndroidSurfaceHost"/>.</summary>
    protected virtual IMobileLocationService CreateLocationService(AndroidMobilePermissionService permissions)
        => new AndroidMobileLocationService(this, permissions);

    /// <summary>Creates the live Android Camera2 in-app viewfinder streaming service injected into <see cref="AndroidSurfaceHost"/>.</summary>
    protected virtual IMobileCameraPreviewService CreateCameraPreviewService(AndroidMobilePermissionService permissions)
        => new AndroidMobileCameraPreviewService(this, permissions);

    /// <summary>Creates the live Android Live Updates / promoted ongoing capsule service injected into <see cref="AndroidSurfaceHost"/>.</summary>
    protected virtual IMobileLiveActivityService CreateLiveActivityService(AndroidMobilePermissionService permissions)
        => new AndroidMobileLiveActivityService(this, permissions);

    /// <summary>Optional hook allowing subclasses to persist additional state during <see cref="OnSaveInstanceState(Bundle)"/>.</summary>
    protected virtual void OnSaveCustomInstanceState(Bundle outState)
    {
    }

    /// <summary>Optional hook allowing subclasses to restore additional state during <see cref="OnCreate(Bundle?)"/>.</summary>
    protected virtual void OnRestoreCustomInstanceState(Bundle savedInstanceState)
    {
    }

    /// <summary>Creates the live Android runtime permission service injected into <see cref="AndroidSurfaceHost"/>.</summary>
    protected virtual AndroidMobilePermissionService CreatePermissionService()
        => new(this);

    /// <summary>Creates optional configuration for <see cref="AndroidMobileDeviceService"/> (such as foreground service hooks or launcher icon aliases).</summary>
    protected virtual AndroidMobileDeviceServiceOptions? CreateDeviceServiceOptions() => null;

    /// <summary>Creates the live Android device feature service injected into <see cref="AndroidSurfaceHost"/>.</summary>
    /// <param name="notifications">Shared host notification center.</param>
    /// <param name="permissions">Live Android runtime permission service.</param>
    protected virtual IMobileDeviceFeatureService? CreateDeviceService(
        INotificationCenter notifications,
        AndroidMobilePermissionService permissions)
        => new AndroidMobileDeviceService(this, notifications, permissions, CreateDeviceServiceOptions());

    /// <summary>
    /// Configures services, design systems (e.g. <c>UseAntDesignMobile()</c>), and options on the
    /// <see cref="WowUIMobileApplicationBuilder"/> used by the default <see cref="CreateCustomSession"/> pipeline.
    /// </summary>
    /// <param name="builder">Mobile application builder preconfigured with the live Android <see cref="MobilePlatformHost"/>.</param>
    protected virtual void ConfigureApplication(WowUIMobileApplicationBuilder builder)
    {
    }

    /// <summary>
    /// Creates and mounts the <see cref="WowUIMobileSession"/> from the built <see cref="WowUIMobileApplication"/>
    /// (for example <c>app.CreateSession&lt;MyRootView&gt;()</c>).
    /// </summary>
    /// <param name="app">Built <see cref="WowUIMobileApplication"/> configured via <see cref="ConfigureApplication"/>.</param>
    protected virtual WowUIMobileSession CreateSession(WowUIMobileApplication app)
        => throw new NotImplementedException(
            $"Override either {nameof(CreateSession)}({nameof(WowUIMobileApplication)}) or {nameof(CreateCustomSession)}({nameof(MobilePlatformHost)}, {nameof(AndroidMobilePermissionService)}) on {GetType().Name}.");

    /// <summary>
    /// Creates the <see cref="WowUIMobileSession"/> bound to <paramref name="platformHost"/> and <paramref name="permissions"/>.
    /// The default implementation builds a <see cref="WowUIMobileApplication"/> via <see cref="ConfigureApplication"/>
    /// and delegates to <see cref="CreateSession"/>; override to supply a custom host facade.
    /// </summary>
    /// <param name="platformHost">Live Android <see cref="MobilePlatformHost"/> created during <see cref="OnCreate"/>.</param>
    /// <param name="permissions">Live <see cref="AndroidMobilePermissionService"/> created during <see cref="OnCreate"/>.</param>
    protected virtual WowUIMobileSession CreateCustomSession(
        MobilePlatformHost platformHost,
        AndroidMobilePermissionService permissions)
    {
        ArgumentNullException.ThrowIfNull(platformHost);
        ArgumentNullException.ThrowIfNull(permissions);

        var builder = WowUIMobileApplication.CreateBuilder();
        builder.ConfigureMobile(m =>
        {
            m.ExistingPlatformHost = platformHost;
            m.OwnsPlatformHost = true;
            m.PermissionService = permissions;
            m.DeviceService = DeviceService;
        });
        ConfigureApplication(builder);

        var app = builder.Build();
        MobileApplication = app;
        try
        {
            return CreateSession(app);
        }
        catch
        {
            MobileApplication = null;
            app.Dispose();
            throw;
        }
    }

    /// <summary>Invoked right after <see cref="Session"/> is created and wired to activity events, before attaching the surface view.</summary>
    /// <param name="session">The newly created <see cref="WowUIMobileSession"/>.</param>
    protected virtual void OnSessionCreated(WowUIMobileSession session)
    {
    }

    /// <summary>Invoked after each non-skipped frame is rendered and flushed by <see cref="RenderAndFlush"/>.</summary>
    /// <param name="reason">Diagnostic reason describing what triggered the frame (e.g. <c>SurfaceCreated</c>, <c>TouchUp</c>, <c>WindowInsets</c>).</param>
    /// <param name="frame">Metrics produced by the completed frame.</param>
    protected virtual void OnFrameRendered(string reason, WowUiFrameMetrics frame)
    {
    }

    /// <summary>
    /// Invoked from <see cref="OnRequestPermissionsResult"/> after <see cref="PermissionService"/> has dispatched its
    /// callback and before the activity renders an updated frame.
    /// </summary>
    /// <param name="requestCode">Request code passed to <see cref="Activity.RequestPermissions(string[], int)"/>.</param>
    /// <param name="permissions">Android permission names returned by the platform.</param>
    /// <param name="grantResults">Corresponding grant outcomes returned by the platform.</param>
    protected virtual void OnPermissionsResultHandled(int requestCode, string[] permissions, Permission[] grantResults)
    {
    }

    /// <summary>
    /// Synchronously renders one frame on the UI thread, flushes the GPU backend, and invokes <see cref="OnFrameRendered"/>
    /// when a native surface is attached and the frame is not skipped.
    /// </summary>
    /// <param name="reason">Diagnostic label forwarded to <see cref="OnFrameRendered"/>.</param>
    /// <param name="forceRender">When <see langword="true"/>, forces a frame even if no dirty flag was pending.</param>
    protected void RenderAndFlush(string reason, bool forceRender)
        => RenderAndFlushWithDelta(reason, forceRender, deltaMs: 16.0, waitForGpuFlush: true);

    private void RenderAndFlushWithDelta(string reason, bool forceRender, double deltaMs, bool waitForGpuFlush = true)
    {
        if (_destroying || !IsSurfaceAttached || Session is null || !_renderGate.TryEnter())
        {
            return;
        }

        bool deferredRequest;
        try
        {
            var frame = deltaMs < 0.0
                ? Session.RenderCaretBlinkFrame()
                : Session.RenderFrame(forceRender, deltaMs);
            if (!frame.Skipped && frame.FrameNumber > 0)
            {
                if (waitForGpuFlush)
                {
                    Session.Backend.Flush();
                }

                if (AndroidHost is { AccessibilityBridge.IsClientActive: true } activeA11yHost)
                {
                    activeA11yHost.AccessibilityBridge.NotifyTreeChanged();
                }

                OnFrameRendered(reason, frame);
            }
        }
        finally
        {
            deferredRequest = _renderGate.ExitAndConsumeDeferred();
        }

        if (!_destroying && IsSurfaceAttached && Session is not null)
        {
            if (deferredRequest)
            {
                // RequestRender() raised during this pass (e.g. from OnFrameRendered) would otherwise be lost until the next input.
                // Pace it to the next VSync; RunOnUiThread would re-enter synchronously on the UI thread.
                ScheduleDeferredRender();
            }
            else if (Session.Scheduler.HasPendingFrameActions)
            {
                ScheduleCoalescedRender("PendingFrameActions", forceRender: false);
            }
        }

        EnsureContinuousVsyncIfNeeded();
        ScheduleCaretBlinkIfNeeded();
    }

    /// <summary>Returns <see langword="true"/> when running on an Android emulator image (goldfish / ranchu / generic build).</summary>
    protected static bool IsAndroidEmulator()
    {
        var fingerprint = Build.Fingerprint ?? string.Empty;
        var hardware = Build.Hardware ?? string.Empty;
        var model = Build.Model ?? string.Empty;
        return fingerprint.StartsWith("generic", StringComparison.OrdinalIgnoreCase)
            || fingerprint.Contains("emulator", StringComparison.OrdinalIgnoreCase)
            || hardware.Contains("ranchu", StringComparison.OrdinalIgnoreCase)
            || hardware.Contains("goldfish", StringComparison.OrdinalIgnoreCase)
            || model.Contains("Emulator", StringComparison.OrdinalIgnoreCase)
            || model.Contains("Android SDK built for", StringComparison.OrdinalIgnoreCase);
    }

    /// <inheritdoc />
    protected override void OnCreate(Bundle? savedInstanceState)
    {
        base.OnCreate(savedInstanceState);
        _destroying = false;
        _mainHandler = Looper.MainLooper is { } mainLooper ? new Handler(mainLooper) : null;
        _caretBlinkRunnable = new global::Java.Lang.Runnable(ExecuteCaretBlink);
        _longPressRunnable = new global::Java.Lang.Runnable(ExecuteLongPressCheck);

        ConfigureEdgeToEdgeWindow();

        DisplayDensity = MathF.Max(1f, Resources?.DisplayMetrics?.Density ?? 1f);
        var preferGles = ResolvePreferOpenGles();
        var initialTopDp = ReadStatusBarHeightDp();

        // Start with Bottom=0dp before the first OnApplyWindowInsets pass; once attached, Android delivers
        // exact live navigationBars + displayCutout + IME insets (0dp when hidden, exact bar height when shown).
        var initialSafeArea = new SafeAreaInsets(Top: initialTopDp, Right: 0f, Bottom: 0f, Left: 0f);
        _lastReportedInsets = initialSafeArea;

        PermissionService = CreatePermissionService();
        var notificationAdapter = CreateNotificationAdapter();
        var clipboardAdapter = CreateClipboardAdapter();
        var hapticsService = CreateHapticsService();
        var fileDialogService = CreateFileDialogService();
        var shareService = CreateShareService();
        var sensorService = CreateSensorService();
        var biometricService = CreateBiometricService();
        var locationService = CreateLocationService(PermissionService);
        var cameraPreviewService = CreateCameraPreviewService(PermissionService);
        var liveActivityService = CreateLiveActivityService(PermissionService);
        var deferredNotifications = new DeferredNotificationCenter();
        _deferredNotifications = deferredNotifications;
        _ownedDeviceService = CreateDeviceService(deferredNotifications, PermissionService);
        _ownedSensorService = sensorService;
        _ownedLocationService = locationService;
        _ownedCameraPreviewService = cameraPreviewService;
        _ownedLiveActivityService = liveActivityService;

        AndroidHost = new AndroidSurfaceHost(new AndroidSurfaceHostOptions
        {
            InitialDensity = DisplayDensity,
            PreferOpenGles = preferGles,
            InitialSafeArea = initialSafeArea,
            NotificationAdapter = notificationAdapter,
            ClipboardAdapter = clipboardAdapter,
            PermissionService = PermissionService,
            DeviceService = _ownedDeviceService,
            HapticsService = hapticsService,
            FileDialogService = fileDialogService,
            ShareService = shareService,
            SensorService = sensorService,
            BiometricService = biometricService,
            LocationService = locationService,
            CameraPreviewService = cameraPreviewService,
            LiveActivityService = liveActivityService
        });
        deferredNotifications.Attach(AndroidHost.Notifications);

        PlatformHost = new MobilePlatformHost(AndroidHost);
        Session = CreateCustomSession(PlatformHost, PermissionService)
            ?? throw new InvalidOperationException($"{nameof(CreateCustomSession)} returned null.");

        Session.DarkThemeChanged += OnSessionDarkThemeChanged;
        Session.SystemBarsAppearanceChanged += OnSessionSystemBarsAppearanceChanged;
        Session.BackStateChanged += OnSessionBackStateChanged;
        Session.RenderRequested += OnSessionRenderRequested;
        OnSessionCreated(Session);

        // Dispatch incoming deep link URI (highest priority), otherwise restore route saved across process death.
        var launchDeepLink = Intent?.DataString;
        if (!string.IsNullOrWhiteSpace(launchDeepLink))
        {
            _ = Session.HandleDeepLink(launchDeepLink);
        }
        else if (savedInstanceState is not null)
        {
            var restoredRoute = savedInstanceState.GetString(SavedRouteStateKey);
            if (!string.IsNullOrWhiteSpace(restoredRoute))
            {
                _ = Session.HandleDeepLink(restoredRoute);
            }

            OnRestoreCustomInstanceState(savedInstanceState);
        }

        SurfaceView = new WowUiAndroidSurfaceView(
            this,
            AndroidHost.ImeBridge,
            onInputDelivered: OnImeInputDelivered,
            density: DisplayDensity,
            accessibilityBridge: AndroidHost.AccessibilityBridge);
        SurfaceView.Holder?.AddCallback(this);
        SurfaceView.SetOnApplyWindowInsetsListener(this);
        if (OperatingSystem.IsAndroidVersionAtLeast(30))
        {
            _insetsAnimationCallback = new ImeInsetsAnimationCallback(this);
            SurfaceView.SetWindowInsetsAnimationCallback(_insetsAnimationCallback);
            InitializeFoldableHingeProbeIfSupported();
        }
        SetContentView(SurfaceView);

        // Apply system-bar icon contrast, orientation, and accessibility font scale after SetContentView.
        SyncSystemBarsAppearance(Session.ResolvedSystemBars);
        SyncOrientationFromConfig(Resources?.Configuration);
        SyncDisplayPostureAndFontScale(Resources?.Configuration);
        SyncBackCallbackRegistration(Session.CanHandleBack);
        Window?.DecorView?.RequestApplyInsets();

        PlatformHost.OnAppLifecycleChanged(MobileAppLifecycleState.Created);
    }

    /// <inheritdoc />
    protected override void OnStart()
    {
        base.OnStart();
        PlatformHost?.OnAppLifecycleChanged(MobileAppLifecycleState.Started);
    }

    /// <inheritdoc />
    protected override void OnResume()
    {
        base.OnResume();
        PlatformHost?.OnAppLifecycleChanged(MobileAppLifecycleState.Resumed);
        RegisterHingeSensorListenerIfNeeded();
        SyncDisplayPostureAndFontScale(Resources?.Configuration);
        if (Window?.DecorView?.RootWindowInsets is { } rootInsets)
        {
            _ = ApplyWindowInsetsCore(rootInsets);
        }
        else
        {
            Window?.DecorView?.RequestApplyInsets();
        }

        if (IsSurfaceAttached)
        {
            RenderAndFlush("OnResume", forceRender: true);
        }
    }

    /// <inheritdoc />
    protected override void OnPause()
    {
        CancelCaretBlink();
        CancelLongPressCheck();
        UnregisterHingeSensorListenerIfNeeded();
        _lastVsyncNanos = 0;
        Volatile.Write(ref _touchMoveVsyncPending, 0);
        Session?.Backend.Flush();
        PlatformHost?.OnAppLifecycleChanged(MobileAppLifecycleState.Paused);
        base.OnPause();
    }

    /// <inheritdoc />
    protected override void OnStop()
    {
        PlatformHost?.OnAppLifecycleChanged(MobileAppLifecycleState.Stopped);
        base.OnStop();
    }

    /// <inheritdoc />
    protected override void OnDestroy()
    {
        _destroying = true;
        CancelCaretBlink();
        CancelLongPressCheck();
        _mainHandler?.Dispose();
        _mainHandler = null;
        _caretBlinkRunnable?.Dispose();
        _caretBlinkRunnable = null;
        _longPressRunnable?.Dispose();
        _longPressRunnable = null;
        SyncBackCallbackRegistration(canHandleBack: false);
        _backInvokedCallback = null;
        _backCallbackOwner?.Dispose();
        _backCallbackOwner = null;
        UnregisterHingeSensorListenerIfNeeded();
        _hingeSensorListener?.Dispose();
        _hingeSensorListener = null;
        _hingeSensor = null;
        _sensorManager = null;

        if (Session is { } session)
        {
            session.DarkThemeChanged -= OnSessionDarkThemeChanged;
            session.SystemBarsAppearanceChanged -= OnSessionSystemBarsAppearanceChanged;
            session.BackStateChanged -= OnSessionBackStateChanged;
            session.RenderRequested -= OnSessionRenderRequested;
        }

        PlatformHost?.OnAppLifecycleChanged(MobileAppLifecycleState.Destroyed);

        if (OwnsSession)
        {
            Session?.Dispose();
            MobileApplication?.Dispose();
        }

        Session = null;
        MobileApplication = null;

        if (SurfaceView is { } surfaceView)
        {
            surfaceView.Holder?.RemoveCallback(this);
            surfaceView.SetOnApplyWindowInsetsListener(null);
            if (OperatingSystem.IsAndroidVersionAtLeast(30))
            {
                surfaceView.SetWindowInsetsAnimationCallback(null);
            }
            surfaceView.Dispose();
            SurfaceView = null;
        }
        _insetsAnimationCallback?.Dispose();
        _insetsAnimationCallback = null;

        IsSurfaceAttached = false;
        _lastVsyncNanos = 0;
        Volatile.Write(ref _vsyncFrameScheduled, 0);
        Volatile.Write(ref _touchMoveVsyncPending, 0);
        PlatformHost = null;
        AndroidHost = null;
        _ownedDeviceService?.Dispose();
        _ownedDeviceService = null;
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
        PermissionService = null;
        base.OnDestroy();
    }

    /// <inheritdoc />
    public override void OnConfigurationChanged(Configuration newConfig)
    {
        base.OnConfigurationChanged(newConfig);
        DisplayDensity = MathF.Max(1f, Resources?.DisplayMetrics?.Density ?? DisplayDensity);
        SurfaceView?.UpdateDensity(DisplayDensity);
        SyncOrientationFromConfig(newConfig);
        SyncDisplayPostureAndFontScale(newConfig);
        if (Session is not null)
        {
            SyncSystemBarsAppearance(Session.ResolvedSystemBars);
        }

        _hasReportedInsets = false;
        Window?.DecorView?.RequestApplyInsets();
        if (IsSurfaceAttached)
        {
            RenderAndFlush("ConfigChanged", forceRender: true);
        }
    }

    /// <inheritdoc />
    public override void OnBackPressed()
    {
        if (Session is not null && !_destroying)
        {
            bool handled;
            _suppressCoalescedSchedule = true;
            try
            {
                handled = Session.HandleBackNavigation();
            }
            finally
            {
                _suppressCoalescedSchedule = false;
            }

            SyncBackCallbackRegistration(Session.CanHandleBack);
            if (handled)
            {
                if (IsSurfaceAttached)
                {
                    RenderAndFlush("BackPressed", forceRender: true);
                }

                return;
            }
        }

        base.OnBackPressed();
    }

    /// <inheritdoc />
    public WindowInsets OnApplyWindowInsets(View v, WindowInsets insets)
    {
        if (ApplyWindowInsetsCore(insets) && IsSurfaceAttached)
        {
            RenderAndFlush("WindowInsets", forceRender: true);
        }

        return v.OnApplyWindowInsets(insets) ?? insets;
    }

    /// <inheritdoc />
    public override void OnRequestPermissionsResult(int requestCode, string[] permissions, [GeneratedEnum] Permission[] grantResults)
    {
        base.OnRequestPermissionsResult(requestCode, permissions, grantResults);
        _suppressCoalescedSchedule = true;
        try
        {
            PermissionService?.HandleRequestResult(requestCode, permissions, grantResults);
            OnPermissionsResultHandled(requestCode, permissions, grantResults);
        }
        finally
        {
            _suppressCoalescedSchedule = false;
        }

        if (IsSurfaceAttached)
        {
            RenderAndFlush("PermissionResult", forceRender: true);
        }
    }

    /// <inheritdoc />
    protected override void OnNewIntent(Intent? intent)
    {
        base.OnNewIntent(intent);
        Intent = intent;
        var deepLink = intent?.DataString;
        if (_destroying || Session is null || string.IsNullOrWhiteSpace(deepLink))
        {
            return;
        }

        bool handled;
        _suppressCoalescedSchedule = true;
        try
        {
            handled = Session.HandleDeepLink(deepLink);
        }
        finally
        {
            _suppressCoalescedSchedule = false;
        }

        SyncBackCallbackRegistration(Session.CanHandleBack);
        if (handled && IsSurfaceAttached)
        {
            RenderAndFlush("DeepLink", forceRender: true);
        }
    }

    /// <inheritdoc />
    protected override void OnSaveInstanceState(Bundle outState)
    {
        base.OnSaveInstanceState(outState);
        if (Session is not null && !_destroying)
        {
            var route = Session.CaptureRestorationRoutePath();
            if (!string.IsNullOrWhiteSpace(route))
            {
                outState.PutString(SavedRouteStateKey, route);
            }
        }

        OnSaveCustomInstanceState(outState);
    }

    /// <inheritdoc />
    protected override void OnActivityResult(int requestCode, [GeneratedEnum] Result resultCode, Intent? data)
    {
        base.OnActivityResult(requestCode, resultCode, data);
        if (_destroying)
        {
            return;
        }

        var handled = false;
        _suppressCoalescedSchedule = true;
        try
        {
            if (AndroidHost?.DeviceFeatures is AndroidMobileDeviceService deviceService
                && deviceService.HandleActivityResult(requestCode, resultCode, data))
            {
                handled = true;
            }
            else if (AndroidHost?.FileDialogs is AndroidFileDialogService fileDialogService
                && fileDialogService.HandleActivityResult(requestCode, resultCode, data))
            {
                handled = true;
            }
        }
        finally
        {
            _suppressCoalescedSchedule = false;
        }

        if (handled && IsSurfaceAttached)
        {
            RenderAndFlush("ActivityResult", forceRender: true);
        }
    }

    /// <inheritdoc />
    public void SurfaceCreated(ISurfaceHolder holder)
    {
        // Defer surface attachment until SurfaceChanged delivers the finalized SurfaceView format and pixel dimensions.
    }

    /// <inheritdoc />
    public void SurfaceChanged(ISurfaceHolder holder, [GeneratedEnum] Format format, int width, int height)
    {
        if (_destroying || PlatformHost is null || width <= 0 || height <= 0)
        {
            return;
        }

        if (!IsSurfaceAttached)
        {
            var surface = holder.Surface;
            if (surface is null)
            {
                return;
            }

            var nativeWindow = AndroidNativeWindowInterop.FromJavaSurface(JNIEnv.Handle, surface.Handle);
            if (nativeWindow == 0)
            {
                Log.Error(LogTag, "SurfaceChanged | ANativeWindow_fromSurface returned 0");
                return;
            }

            _suppressCoalescedSchedule = true;
            try
            {
                SurfaceCreatedCount++;
                IsSurfaceAttached = true;
                PlatformHost.OnSurfaceCreated(nativeWindow, width, height, DisplayDensity);
                if (Window?.DecorView?.RootWindowInsets is { } rootInsets)
                {
                    _ = ApplyWindowInsetsCore(rootInsets);
                }
            }
            catch
            {
                IsSurfaceAttached = false;
                throw;
            }
            finally
            {
                _suppressCoalescedSchedule = false;
                AndroidNativeWindowInterop.Release(nativeWindow);
            }

            RenderAndFlush(SurfaceCreatedCount > 1 ? "SurfaceRecreated" : "SurfaceCreated", forceRender: true);
            return;
        }

        _suppressCoalescedSchedule = true;
        try
        {
            PlatformHost.OnSurfaceChanged(width, height, DisplayDensity);
            if (Window?.DecorView?.RootWindowInsets is { } updatedInsets)
            {
                _ = ApplyWindowInsetsCore(updatedInsets);
            }
        }
        finally
        {
            _suppressCoalescedSchedule = false;
        }

        RenderAndFlush("SurfaceChanged", forceRender: true);
    }

    /// <inheritdoc />
    public void SurfaceDestroyed(ISurfaceHolder holder)
    {
        IsSurfaceAttached = false;
        CancelCaretBlink();
        _lastVsyncNanos = 0;
        Volatile.Write(ref _touchMoveVsyncPending, 0);
        SurfaceDestroyedCount++;
        PlatformHost?.OnSurfaceDestroyed();
    }

    /// <inheritdoc />
    public override bool OnTouchEvent(MotionEvent? e)
    {
        if (e is null || Session is null || _destroying)
        {
            return base.OnTouchEvent(e);
        }

        var action = e.ActionMasked;
        var count = e.PointerCount;
        if (count <= 0)
        {
            return true;
        }

        Span<TouchPoint> batch = count <= 16 ? stackalloc TouchPoint[count] : new TouchPoint[count];
        for (var i = 0; i < count; i++)
        {
            var phase = MapTouchPhase(action, i == e.ActionIndex);
            batch[i] = new TouchPoint(
                PointerId: e.GetPointerId(i),
                LogicalX: e.GetX(i) / DisplayDensity,
                LogicalY: e.GetY(i) / DisplayDensity,
                Pressure: e.GetPressure(i),
                Phase: phase,
                RadiusX: e.GetTouchMajor(i) * 0.5f / DisplayDensity,
                RadiusY: e.GetTouchMinor(i) * 0.5f / DisplayDensity);
        }

        _suppressCoalescedSchedule = true;
        try
        {
            Session.DispatchTouches(batch, e.EventTime);
        }
        finally
        {
            _suppressCoalescedSchedule = false;
        }

        SyncBackCallbackRegistration(Session.CanHandleBack);
        if (action == MotionEventActions.Move)
        {
            // Coalesce high-frequency MotionEvent.Move batches onto AChoreographer VSync so every
            // display refresh presents strictly once with smooth DualThread GPU pipelining (zero double-present judder).
            Interlocked.Exchange(ref _touchMoveVsyncPending, 1);
            if (!ScheduleVsyncFrameIfAvailable())
            {
                Interlocked.Exchange(ref _touchMoveVsyncPending, 0);
                ScheduleCoalescedRender("TouchMove", forceRender: false);
            }
        }
        else if (action == MotionEventActions.Up && Session.IsFlingActive && ScheduleVsyncFrameIfAvailable())
        {
            // Fling momentum just engaged on lift: keep VSync cadence unbroken with zero synchronous Flush stall.
            Interlocked.Exchange(ref _touchMoveVsyncPending, 0);
        }
        else
        {
            Interlocked.Exchange(ref _touchMoveVsyncPending, 0);
            RenderAndFlush(action == MotionEventActions.Up ? "TouchUp" : "Touch", forceRender: true);
        }

        ScheduleLongPressCheckIfNeeded();
        EnsureContinuousVsyncIfNeeded();
        return true;
    }

    private void OnSessionDarkThemeChanged(bool isDark)
    {
        if (!_destroying && Session is not null)
        {
            SyncSystemBarsAppearance(Session.ResolvedSystemBars);
        }
    }

    private void OnSessionSystemBarsAppearanceChanged(ResolvedMobileSystemBars bars)
    {
        if (!_destroying)
        {
            if (Looper.MyLooper() == Looper.MainLooper)
            {
                SyncSystemBarsAppearance(bars);
            }
            else
            {
                RunOnUiThread(() =>
                {
                    if (!_destroying)
                    {
                        SyncSystemBarsAppearance(bars);
                    }
                });
            }
        }
    }

    private void OnSessionBackStateChanged(bool canHandleBack)
    {
        if (!_destroying)
        {
            SyncBackCallbackRegistration(canHandleBack);
        }
    }

    private void OnSessionRenderRequested()
    {
        if (_renderGate.OnRenderRequested())
        {
            ScheduleCoalescedRender("RenderRequested", forceRender: false);
        }
    }

    private void OnImeInputDelivered()
        => ScheduleCoalescedRender("ImeInput", forceRender: true);

    private void ScheduleCoalescedRender(string reason, bool forceRender)
    {
        if (_destroying || !IsSurfaceAttached || _renderGate.IsRendering || _suppressCoalescedSchedule)
        {
            return;
        }

        if (forceRender)
        {
            Interlocked.Exchange(ref _coalescedRenderForce, 1);
        }

        Volatile.Write(ref _coalescedRenderReason, reason);

        // Pace non-forced render requests onto AChoreographer VSync when already on MainLooper.
        // Never invoke Activity.RunOnUiThread inline on MainLooper: it executes synchronously and
        // starves Android InputEventReceiver MotionEvent touch delivery under high-frequency updates.
        var isMainThread = Looper.MyLooper() == Looper.MainLooper;
        if (isMainThread && !forceRender && Volatile.Read(ref _coalescedRenderForce) == 0 && ScheduleVsyncFrameIfAvailable())
        {
            return;
        }

        if (Interlocked.CompareExchange(ref _coalescedRenderPending, 1, 0) == 0)
        {
            if (_mainHandler is { } handler)
            {
                _ = handler.Post(_coalescedRenderAction);
            }
            else if (!isMainThread)
            {
                RunOnUiThread(_coalescedRenderAction);
            }
        }
    }

    private void ExecuteCoalescedRender()
    {
        Interlocked.Exchange(ref _coalescedRenderPending, 0);
        var force = Interlocked.Exchange(ref _coalescedRenderForce, 0) != 0;
        var reason = Interlocked.Exchange(ref _coalescedRenderReason, null) ?? "RenderRequested";
        if (_destroying || !IsSurfaceAttached)
        {
            return;
        }

        if (!force && ScheduleVsyncFrameIfAvailable())
        {
            return;
        }

        RenderAndFlush(reason, forceRender: force);
    }

    private void ScheduleDeferredRender()
    {
        if (ScheduleVsyncFrameIfAvailable())
        {
            return;
        }

        if (_mainHandler is { } handler
            && Interlocked.CompareExchange(ref _coalescedRenderPending, 1, 0) == 0)
        {
            Volatile.Write(ref _coalescedRenderReason, "DeferredRenderRequested");
            _ = handler.Post(_coalescedRenderAction);
        }
    }

    private void EnsureContinuousVsyncIfNeeded()
    {
        if (Session is { NeedsContinuousFrames: true }
            || Volatile.Read(ref _touchMoveVsyncPending) != 0)
        {
            _ = ScheduleVsyncFrameIfAvailable();
        }
    }

    private void ScheduleCaretBlinkIfNeeded()
    {
        var handler = _mainHandler;
        var runnable = _caretBlinkRunnable;
        if (handler is null || runnable is null)
        {
            return;
        }

        handler.RemoveCallbacks(runnable);
        if (_destroying
            || !IsSurfaceAttached
            || Session is null
            || Session.NeedsContinuousFrames
            || Volatile.Read(ref _touchMoveVsyncPending) != 0)
        {
            return;
        }

        var delayMs = Session.NextCaretBlinkDelayMs;
        if (delayMs is null)
        {
            return;
        }

        var clampedMs = Math.Clamp((long)Math.Ceiling(delayMs.Value), 16L, 2000L);
        _ = handler.PostDelayed(runnable, clampedMs);
    }

    private void CancelCaretBlink()
    {
        if (_mainHandler is { } handler && _caretBlinkRunnable is { } runnable)
        {
            handler.RemoveCallbacks(runnable);
        }
    }

    private void ExecuteCaretBlink()
    {
        if (_destroying || !IsSurfaceAttached || _renderGate.IsRendering || Session is null)
        {
            return;
        }

        RenderAndFlushWithDelta("CaretBlink", forceRender: false, deltaMs: -1.0, waitForGpuFlush: true);
    }

    private void ScheduleLongPressCheckIfNeeded()
    {
        var handler = _mainHandler;
        var runnable = _longPressRunnable;
        if (handler is null || runnable is null)
        {
            return;
        }

        handler.RemoveCallbacks(runnable);
        if (_destroying || !IsSurfaceAttached || Session is null)
        {
            return;
        }

        var delayMs = Session.NextLongPressDelayMs;
        if (delayMs is null)
        {
            return;
        }

        var clampedMs = Math.Clamp((long)Math.Ceiling(delayMs.Value), 16L, 2000L);
        _ = handler.PostDelayed(runnable, clampedMs);
    }

    private void CancelLongPressCheck()
    {
        if (_mainHandler is { } handler && _longPressRunnable is { } runnable)
        {
            handler.RemoveCallbacks(runnable);
        }
    }

    private void ExecuteLongPressCheck()
    {
        if (_destroying || !IsSurfaceAttached || Session is null)
        {
            return;
        }

        if (Session.CheckPendingLongPress())
        {
            SyncBackCallbackRegistration(Session.CanHandleBack);
            RenderAndFlush("LongPress", forceRender: true);
        }
    }

    private bool ScheduleVsyncFrameIfAvailable()
    {
        if (_destroying
            || !IsSurfaceAttached
            || AndroidHost is not { Choreographer.IsPaused: false } androidHost)
        {
            return false;
        }

        if (Interlocked.CompareExchange(ref _vsyncFrameScheduled, 1, 0) != 0)
        {
            return true;
        }

        try
        {
            androidHost.Choreographer.RequestNextFrame(_vsyncCallback);
            return true;
        }
        catch
        {
            Volatile.Write(ref _vsyncFrameScheduled, 0);
            throw;
        }
    }

    private void OnChoreographerVsync(long frameTimeNanos)
    {
        Volatile.Write(ref _vsyncFrameScheduled, 0);
        if (_destroying || !IsSurfaceAttached || Session is null)
        {
            _lastVsyncNanos = 0;
            Volatile.Write(ref _touchMoveVsyncPending, 0);
            return;
        }

        var hadTouchMove = Interlocked.Exchange(ref _touchMoveVsyncPending, 0) != 0;
        var rawDeltaMs = _lastVsyncNanos > 0 && frameTimeNanos > _lastVsyncNanos
            ? (frameTimeNanos - _lastVsyncNanos) / 1_000_000.0
            : 0.0;
        var deltaMs = rawDeltaMs is > 0.0 and <= 250.0
            ? Math.Clamp(rawDeltaMs, 4.0, 50.0)
            : 16.667;
        _lastVsyncNanos = frameTimeNanos;

        RenderAndFlushWithDelta(
            hadTouchMove ? "TouchMoveVsync" : "Vsync",
            forceRender: false,
            deltaMs,
            waitForGpuFlush: false);

        if (Session is { NeedsContinuousFrames: true }
            || Volatile.Read(ref _touchMoveVsyncPending) != 0
            || Volatile.Read(ref _vsyncFrameScheduled) != 0)
        {
            EnsureContinuousVsyncIfNeeded();
        }
        else
        {
            _lastVsyncNanos = 0;
        }
    }

    private void ConfigureEdgeToEdgeWindow()
    {
        var window = Window;
        if (window is null)
        {
            return;
        }

        if (OperatingSystem.IsAndroidVersionAtLeast(30))
        {
            window.SetDecorFitsSystemWindows(false);
        }
        else if (window.DecorView is { } decor)
        {
            decor.SystemUiFlags = SystemUiFlags.LayoutStable
                | SystemUiFlags.LayoutFullscreen
                | SystemUiFlags.LayoutHideNavigation;
        }

        if (!OperatingSystem.IsAndroidVersionAtLeast(35))
        {
            window.AddFlags(WindowManagerFlags.DrawsSystemBarBackgrounds);
            window.SetStatusBarColor(Color.Transparent);
            window.SetNavigationBarColor(Color.Transparent);
        }

        // Disable Android 10+ forced translucent contrast scrim behind transparent system/gesture bars
        // so app edge backdrops and full-bleed immersive scroll content render without a washed-out white/gray strip.
        if (OperatingSystem.IsAndroidVersionAtLeast(29))
        {
            window.NavigationBarContrastEnforced = false;
            window.StatusBarContrastEnforced = false;
        }

        if (OperatingSystem.IsAndroidVersionAtLeast(28) && window.Attributes is { } attrs)
        {
            attrs.LayoutInDisplayCutoutMode = OperatingSystem.IsAndroidVersionAtLeast(30)
                ? LayoutInDisplayCutoutMode.Always
                : LayoutInDisplayCutoutMode.ShortEdges;
            window.Attributes = attrs;
        }
    }

    private void SyncSystemBarsAppearance(ResolvedMobileSystemBars bars)
    {
        var window = Window;
        if (window is null || window.DecorView is null)
        {
            return;
        }

        if (OperatingSystem.IsAndroidVersionAtLeast(30))
        {
            var controller = window.InsetsController;
            if (controller is not null)
            {
                const int mask = (int)WindowInsetsControllerAppearance.LightStatusBars
                    | (int)WindowInsetsControllerAppearance.LightNavigationBars;
                var appearance = 0;
                if (!bars.UseLightStatusBarIcons)
                {
                    appearance |= (int)WindowInsetsControllerAppearance.LightStatusBars;
                }
                if (!bars.UseLightNavigationBarIcons)
                {
                    appearance |= (int)WindowInsetsControllerAppearance.LightNavigationBars;
                }
                controller.SetSystemBarsAppearance(appearance, mask);
            }
        }
        else if (window.DecorView is { } decor)
        {
            var flags = decor.SystemUiFlags;
            flags = bars.UseLightStatusBarIcons
                ? (flags & ~SystemUiFlags.LightStatusBar)
                : (flags | SystemUiFlags.LightStatusBar);
            if (OperatingSystem.IsAndroidVersionAtLeast(26))
            {
                flags = bars.UseLightNavigationBarIcons
                    ? (flags & ~SystemUiFlags.LightNavigationBar)
                    : (flags | SystemUiFlags.LightNavigationBar);
            }

            decor.SystemUiFlags = flags;
        }
    }

    private bool ApplyWindowInsetsCore(WindowInsets insets)
    {
        if (_destroying || PlatformHost is null)
        {
            return false;
        }

        float topDp;
        float rightDp;
        float bottomDp;
        float leftDp;
        float keyboardDp = 0f;

        if (OperatingSystem.IsAndroidVersionAtLeast(30))
        {
            var bars = insets.GetInsets(WindowInsets.Type.SystemBars() | WindowInsets.Type.DisplayCutout());
            var ime = insets.GetInsets(WindowInsets.Type.Ime());
            topDp = bars.Top / DisplayDensity;
            rightDp = bars.Right / DisplayDensity;
            bottomDp = bars.Bottom / DisplayDensity;
            leftDp = bars.Left / DisplayDensity;
            var imeExtraPx = Math.Max(0, ime.Bottom - bars.Bottom);
            keyboardDp = imeExtraPx / DisplayDensity;
        }
        else
        {
            var topPx = insets.SystemWindowInsetTop;
            var rightPx = insets.SystemWindowInsetRight;
            var bottomPx = insets.SystemWindowInsetBottom;
            var leftPx = insets.SystemWindowInsetLeft;
            if (OperatingSystem.IsAndroidVersionAtLeast(28) && insets.DisplayCutout is { } cutout)
            {
                topPx = Math.Max(topPx, cutout.SafeInsetTop);
                rightPx = Math.Max(rightPx, cutout.SafeInsetRight);
                bottomPx = Math.Max(bottomPx, cutout.SafeInsetBottom);
                leftPx = Math.Max(leftPx, cutout.SafeInsetLeft);
            }

            topDp = topPx / DisplayDensity;
            rightDp = rightPx / DisplayDensity;
            bottomDp = bottomPx / DisplayDensity;
            leftDp = leftPx / DisplayDensity;
        }

        var next = new SafeAreaInsets(
            Top: MathF.Round(MathF.Max(0f, topDp), 1),
            Right: MathF.Round(MathF.Max(0f, rightDp), 1),
            Bottom: MathF.Round(MathF.Max(0f, bottomDp), 1),
            Left: MathF.Round(MathF.Max(0f, leftDp), 1),
            KeyboardHeight: MathF.Round(MathF.Max(0f, keyboardDp), 1));

        if (_hasReportedInsets && next == _lastReportedInsets)
        {
            return false;
        }

        _hasReportedInsets = true;
        _lastReportedInsets = next;

        var prevSuppress = _suppressCoalescedSchedule;
        _suppressCoalescedSchedule = true;
        try
        {
            AndroidHost?.ImeBridge.OnWindowInsetsKeyboardHeightChanged(next.KeyboardHeight);
            PlatformHost.OnSafeAreaChanged(next);
        }
        finally
        {
            _suppressCoalescedSchedule = prevSuppress;
        }

        return true;
    }

    private float ReadStatusBarHeightDp()
    {
        try
        {
            var resId = Resources?.GetIdentifier("status_bar_height", "dimen", "android") ?? 0;
            if (resId > 0)
            {
                var px = Resources!.GetDimensionPixelSize(resId);
                if (px > 0)
                {
                    return px / DisplayDensity;
                }
            }
        }
        catch
        {
            // Fall back to standard Android status bar inset.
        }

        return 36f;
    }

    private void SyncOrientationFromConfig(Configuration? config)
    {
        if (config is null || AndroidHost is null)
        {
            return;
        }

        var rotation = OperatingSystem.IsAndroidVersionAtLeast(30)
            ? Display?.Rotation
            : WindowManager?.DefaultDisplay?.Rotation;
        var orientation = rotation switch
        {
            SurfaceOrientation.Rotation90 => MobileOrientation.LandscapeLeft,
            SurfaceOrientation.Rotation180 => MobileOrientation.PortraitUpsideDown,
            SurfaceOrientation.Rotation270 => MobileOrientation.LandscapeRight,
            _ => config.Orientation == AndroidOrientation.Landscape
                ? MobileOrientation.LandscapeLeft
                : MobileOrientation.Portrait
        };
        AndroidHost.SetOrientation(orientation);
    }

    /// <summary>
    /// Resolves foldable posture and crease bounds for the current configuration and hinge sensor state.
    /// Subclasses integrating Jetpack WindowManager <c>FoldingFeature</c> can override this method to report exact pixel hinge bounds.
    /// </summary>
    protected virtual MobileDisplayPosture ResolveDisplayPosture(Configuration? config, float fontScale)
    {
        var postureKind = MobilePostureKind.Flat;
        var foldOrientation = MobileFoldOrientation.None;
        LayoutRect foldBounds = default;

        if (_hasHingeAngle && _lastHingeAngleDegrees is >= 30f and <= 155f)
        {
            var metrics = PlatformHost?.CurrentMetrics ?? default;
            var logicalW = metrics.LogicalWidth > 0f ? metrics.LogicalWidth : (config?.ScreenWidthDp ?? 0);
            var logicalH = metrics.LogicalHeight > 0f ? metrics.LogicalHeight : (config?.ScreenHeightDp ?? 0);
            if (logicalW >= logicalH)
            {
                postureKind = MobilePostureKind.HalfOpenedBook;
                foldOrientation = MobileFoldOrientation.Vertical;
                foldBounds = new LayoutRect(logicalW * 0.5f, 0f, 0f, MathF.Max(0f, logicalH));
            }
            else
            {
                postureKind = MobilePostureKind.HalfOpenedTabletop;
                foldOrientation = MobileFoldOrientation.Horizontal;
                foldBounds = new LayoutRect(0f, logicalH * 0.5f, MathF.Max(0f, logicalW), 0f);
            }
        }

        return new MobileDisplayPosture(postureKind, foldOrientation, foldBounds, fontScale);
    }

    private void SyncDisplayPostureAndFontScale(Configuration? config)
    {
        if (_destroying || PlatformHost is null)
        {
            return;
        }

        var rawFontScale = config is { FontScale: > 0f } && float.IsFinite(config.FontScale)
            ? config.FontScale
            : 1f;
        var posture = ResolveDisplayPosture(config, rawFontScale);
        PlatformHost.SetDisplayPosture(posture);
    }

    private void InitializeFoldableHingeProbeIfSupported()
    {
        if (!OperatingSystem.IsAndroidVersionAtLeast(30))
        {
            return;
        }

        try
        {
            if (PackageManager?.HasSystemFeature(PackageManager.FeatureSensorHingeAngle) != true)
            {
                return;
            }

            _sensorManager = GetSystemService(SensorService) as SensorManager;
            _hingeSensor = _sensorManager?.GetDefaultSensor(SensorType.HingeAngle);
            if (_hingeSensor is not null)
            {
                _hingeSensorListener = new HingeAngleSensorListener(this);
            }
        }
        catch
        {
            // Device does not expose hinge-angle sensor service; keep flat slab posture.
        }
    }

    private void RegisterHingeSensorListenerIfNeeded()
    {
        if (_hingeListenerRegistered || _sensorManager is null || _hingeSensor is null || _hingeSensorListener is null)
        {
            return;
        }

        try
        {
            _hingeListenerRegistered = _sensorManager.RegisterListener(_hingeSensorListener, _hingeSensor, SensorDelay.Ui);
        }
        catch
        {
            _hingeListenerRegistered = false;
        }
    }

    private void UnregisterHingeSensorListenerIfNeeded()
    {
        if (!_hingeListenerRegistered || _sensorManager is null || _hingeSensorListener is null)
        {
            return;
        }

        try
        {
            _sensorManager.UnregisterListener(_hingeSensorListener);
        }
        catch
        {
            // Ignore benign teardown race.
        }
        finally
        {
            _hingeListenerRegistered = false;
        }
    }

    private void OnHingeAngleChanged(float hingeDegrees)
    {
        if (_destroying || !float.IsFinite(hingeDegrees))
        {
            return;
        }

        if (_hasHingeAngle && MathF.Abs(_lastHingeAngleDegrees - hingeDegrees) < 2f)
        {
            return;
        }

        _hasHingeAngle = true;
        _lastHingeAngleDegrees = hingeDegrees;
        SyncDisplayPostureAndFontScale(Resources?.Configuration);
        if (IsSurfaceAttached)
        {
            ScheduleCoalescedRender("HingePostureChanged", forceRender: false);
        }
    }

    private void SyncBackCallbackRegistration(bool canHandleBack)
    {
        if (!OperatingSystem.IsAndroidVersionAtLeast(33))
        {
            return;
        }

        var dispatcher = OnBackInvokedDispatcher;
        if (dispatcher is null)
        {
            return;
        }

        if (canHandleBack)
        {
            if (!_backCallbackRegistered)
            {
                if (_backInvokedCallback is null)
                {
                    if (OperatingSystem.IsAndroidVersionAtLeast(34))
                    {
                        var animCb = new PredictiveBackAnimationCallback(this);
                        _backCallbackOwner = animCb;
                        _backInvokedCallback = animCb;
                    }
                    else
                    {
                        var discreteCb = new PredictiveBackCallback(this);
                        _backCallbackOwner = discreteCb;
                        _backInvokedCallback = discreteCb;
                    }
                }
                dispatcher.RegisterOnBackInvokedCallback(IOnBackInvokedDispatcher.PriorityDefault, _backInvokedCallback);
                _backCallbackRegistered = true;
            }
        }
        else if (_backCallbackRegistered && _backInvokedCallback is not null)
        {
            dispatcher.UnregisterOnBackInvokedCallback(_backInvokedCallback);
            _backCallbackRegistered = false;
        }
    }

    private static TouchPhase MapTouchPhase(MotionEventActions action, bool isActionPointer) => action switch
    {
        MotionEventActions.Down => TouchPhase.Began,
        MotionEventActions.PointerDown => isActionPointer ? TouchPhase.Began : TouchPhase.Stationary,
        MotionEventActions.Move => TouchPhase.Moved,
        MotionEventActions.Up => TouchPhase.Ended,
        MotionEventActions.PointerUp => isActionPointer ? TouchPhase.Ended : TouchPhase.Stationary,
        MotionEventActions.Cancel => TouchPhase.Cancelled,
        _ => TouchPhase.Stationary
    };

    [System.Runtime.Versioning.SupportedOSPlatform("android30.0")]
    private sealed class ImeInsetsAnimationCallback(WowUiAndroidActivity activity)
        : WindowInsetsAnimation.Callback((int)WindowInsetsAnimationDispatchMode.Stop)
    {
        public override WindowInsets OnProgress(
            WindowInsets insets,
            IList<WindowInsetsAnimation> runningAnimations)
        {
            _ = runningAnimations;
            if (!activity._destroying && activity.ApplyWindowInsetsCore(insets) && activity.IsSurfaceAttached)
            {
                Interlocked.Exchange(ref activity._touchMoveVsyncPending, 1);
                if (!activity.ScheduleVsyncFrameIfAvailable())
                {
                    Interlocked.Exchange(ref activity._touchMoveVsyncPending, 0);
                    activity.ScheduleCoalescedRender("ImeInsetsProgress", forceRender: false);
                }
            }

            return insets;
        }

        public override void OnEnd(WindowInsetsAnimation animation)
        {
            base.OnEnd(animation);
            if (!activity._destroying)
            {
                if (activity.Window?.DecorView?.RootWindowInsets is { } rootInsets)
                {
                    _ = activity.ApplyWindowInsetsCore(rootInsets);
                }

                if (activity.IsSurfaceAttached)
                {
                    activity.RenderAndFlush("ImeInsetsEnd", forceRender: true);
                }
            }
        }
    }

    private sealed class HingeAngleSensorListener(WowUiAndroidActivity activity)
        : global::Java.Lang.Object, ISensorEventListener
    {
        public void OnAccuracyChanged(Sensor? sensor, [GeneratedEnum] SensorStatus accuracy)
        {
        }

        public void OnSensorChanged(SensorEvent? e)
        {
            if (e?.Values is { Count: > 0 } values)
            {
                activity.OnHingeAngleChanged(values[0]);
            }
        }
    }

    [System.Runtime.Versioning.SupportedOSPlatform("android34.0")]
    private sealed class PredictiveBackAnimationCallback(WowUiAndroidActivity activity)
        : global::Java.Lang.Object, IOnBackAnimationCallback
    {
        public void OnBackStarted(BackEvent backEvent)
        {
            if (activity._destroying || activity.Session is not { } session)
            {
                return;
            }

            var fromRightEdge = backEvent.SwipeEdge == BackEventEdge.Right;
            activity._suppressCoalescedSchedule = true;
            try
            {
                _ = session.BeginInteractiveBack(fromRightEdge);
                if (backEvent.Progress > 0f)
                {
                    session.UpdateInteractiveBack(backEvent.Progress);
                }
            }
            finally
            {
                activity._suppressCoalescedSchedule = false;
            }

            if (activity.IsSurfaceAttached)
            {
                Interlocked.Exchange(ref activity._touchMoveVsyncPending, 1);
                if (!activity.ScheduleVsyncFrameIfAvailable())
                {
                    Interlocked.Exchange(ref activity._touchMoveVsyncPending, 0);
                    activity.ScheduleCoalescedRender("BackStarted", forceRender: false);
                }
            }
        }

        public void OnBackProgressed(BackEvent backEvent)
        {
            if (activity._destroying || activity.Session is not { } session)
            {
                return;
            }

            activity._suppressCoalescedSchedule = true;
            try
            {
                session.UpdateInteractiveBack(backEvent.Progress);
            }
            finally
            {
                activity._suppressCoalescedSchedule = false;
            }

            if (activity.IsSurfaceAttached)
            {
                Interlocked.Exchange(ref activity._touchMoveVsyncPending, 1);
                if (!activity.ScheduleVsyncFrameIfAvailable())
                {
                    Interlocked.Exchange(ref activity._touchMoveVsyncPending, 0);
                    activity.ScheduleCoalescedRender("BackProgressed", forceRender: false);
                }
            }
        }

        public void OnBackInvoked()
        {
            if (activity._destroying || activity.Session is not { } session)
            {
                return;
            }

            bool handled;
            activity._suppressCoalescedSchedule = true;
            try
            {
                handled = session.CommitInteractiveBack();
            }
            finally
            {
                activity._suppressCoalescedSchedule = false;
            }

            activity.SyncBackCallbackRegistration(session.CanHandleBack);
            if (handled && activity.IsSurfaceAttached)
            {
                activity.RenderAndFlush("BackInvoked", forceRender: true);
            }
        }

        public void OnBackCancelled()
        {
            if (activity._destroying || activity.Session is not { } session)
            {
                return;
            }

            activity._suppressCoalescedSchedule = true;
            try
            {
                session.CancelInteractiveBack();
            }
            finally
            {
                activity._suppressCoalescedSchedule = false;
            }

            if (activity.IsSurfaceAttached)
            {
                activity.RenderAndFlush("BackCancelled", forceRender: true);
            }
        }
    }

    private sealed class PredictiveBackCallback(WowUiAndroidActivity activity) : Java.Lang.Object, IOnBackInvokedCallback
    {
        public void OnBackInvoked()
        {
            if (activity._destroying || activity.Session is not { } session)
            {
                return;
            }

            bool handled;
            activity._suppressCoalescedSchedule = true;
            try
            {
                handled = session.HandleBackNavigation();
            }
            finally
            {
                activity._suppressCoalescedSchedule = false;
            }

            activity.SyncBackCallbackRegistration(session.CanHandleBack);
            if (handled && activity.IsSurfaceAttached)
            {
                activity.RenderAndFlush("BackInvoked", forceRender: true);
            }
        }
    }
}
#pragma warning restore CA1422
#endif
