#if ANDROID
#pragma warning disable CA1422 // Compatibility across Android API 24..37 SDKs
using Android.App;
using Android.Content;
using Android.Content.PM;
using Android.Content.Res;
using Android.Graphics;
using Android.OS;
using Android.Runtime;
using Android.Util;
using Android.Views;
using Android.Window;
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
        | ConfigChanges.UiMode;

    private readonly Action _coalescedRenderAction;
    private readonly Action<long> _vsyncCallback;
    private Handler? _mainHandler;
    private global::Java.Lang.Runnable? _caretBlinkRunnable;
    private WowUiAndroidSurfaceView? _surfaceView;
    private AndroidSurfaceHost? _androidHost;
    private MobilePlatformHost? _platformHost;
    private WowUIMobileApplication? _mobileApplication;
    private WowUIMobileSession? _session;
    private AndroidMobilePermissionService? _permissionService;
    private DeferredNotificationCenter? _deferredNotifications;
    private IMobileDeviceFeatureService? _ownedDeviceService;
    private PredictiveBackCallback? _backInvokedCallback;
    private bool _backCallbackRegistered;
    private float _density = 1f;
    private int _surfaceCreatedCount;
    private int _surfaceDestroyedCount;
    private bool _surfaceAttached;
    private SafeAreaInsets _lastReportedInsets;
    private bool _hasReportedInsets;
    private bool _isRendering;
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
    protected WowUiAndroidSurfaceView? SurfaceView => _surfaceView;

    /// <summary>Underlying Android surface host managing Vulkan/OpenGL ES attachment, IME, clipboard, notifications, and permissions.</summary>
    protected AndroidSurfaceHost? AndroidHost => _androidHost;

    /// <summary>Platform-neutral mobile host facade wrapping <see cref="AndroidHost"/>.</summary>
    protected MobilePlatformHost? PlatformHost => _platformHost;

    /// <summary>Unified <see cref="WowUIMobileApplication"/> built by the default <see cref="CreateCustomSession"/> pipeline, if used.</summary>
    protected WowUIMobileApplication? MobileApplication => _mobileApplication;

    /// <summary>Active WowUI mobile rendering and input session hosted by this activity.</summary>
    protected WowUIMobileSession? Session => _session;

    /// <summary>Live Android runtime permission service wired into <see cref="AndroidHost"/> and <see cref="OnRequestPermissionsResult"/>.</summary>
    protected AndroidMobilePermissionService? PermissionService => _permissionService;

    /// <summary>Active mobile device feature service wired into <see cref="AndroidHost"/> and <see cref="OnActivityResult"/>.</summary>
    protected IMobileDeviceFeatureService? DeviceService => _androidHost?.DeviceFeatures ?? _ownedDeviceService;

    /// <summary>Current Android display density scale factor (clamped to at least <c>1.0</c>).</summary>
    protected float DisplayDensity => _density;

    /// <summary>True while a native <c>ANativeWindow</c> surface is attached and ready for GPU presentation.</summary>
    protected bool IsSurfaceAttached => _surfaceAttached;

    /// <summary>Total number of times a native Android surface has been attached (values &gt; 1 indicate recreation after backgrounding).</summary>
    protected int SurfaceCreatedCount => _surfaceCreatedCount;

    /// <summary>Total number of times the native Android surface has been destroyed.</summary>
    protected int SurfaceDestroyedCount => _surfaceDestroyedCount;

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
        => new AndroidMobilePermissionService(this);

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
        _mobileApplication = app;
        try
        {
            return CreateSession(app);
        }
        catch
        {
            _mobileApplication = null;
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
        if (_destroying || _isRendering || !_surfaceAttached || _session is null)
        {
            return;
        }

        _isRendering = true;
        try
        {
            var frame = deltaMs < 0.0
                ? _session.RenderCaretBlinkFrame()
                : _session.RenderFrame(forceRender, deltaMs);
            if (!frame.Skipped && frame.FrameNumber > 0)
            {
                if (waitForGpuFlush)
                {
                    _session.Backend.Flush();
                }

                if (_androidHost is { AccessibilityBridge.IsClientActive: true } activeA11yHost)
                {
                    activeA11yHost.AccessibilityBridge.NotifyTreeChanged();
                }

                OnFrameRendered(reason, frame);
            }
        }
        finally
        {
            _isRendering = false;
        }

        if (!_destroying && _surfaceAttached && _session.Scheduler.HasPendingFrameActions)
        {
            ScheduleCoalescedRender("PendingFrameActions", forceRender: false);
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

        ConfigureEdgeToEdgeWindow();

        _density = MathF.Max(1f, Resources?.DisplayMetrics?.Density ?? 1f);
        var preferGles = ResolvePreferOpenGles();
        var initialTopDp = ReadStatusBarHeightDp();

        // Start with Bottom=0dp before the first OnApplyWindowInsets pass; once attached, Android delivers
        // exact live navigationBars + displayCutout + IME insets (0dp when hidden, exact bar height when shown).
        var initialSafeArea = new SafeAreaInsets(Top: initialTopDp, Right: 0f, Bottom: 0f, Left: 0f);
        _lastReportedInsets = initialSafeArea;

        _permissionService = CreatePermissionService();
        var notificationAdapter = CreateNotificationAdapter();
        var clipboardAdapter = CreateClipboardAdapter();
        var hapticsService = CreateHapticsService();
        var fileDialogService = CreateFileDialogService();
        var shareService = CreateShareService();
        var deferredNotifications = new DeferredNotificationCenter();
        _deferredNotifications = deferredNotifications;
        _ownedDeviceService = CreateDeviceService(deferredNotifications, _permissionService);

        _androidHost = new AndroidSurfaceHost(new AndroidSurfaceHostOptions
        {
            InitialDensity = _density,
            PreferOpenGles = preferGles,
            InitialSafeArea = initialSafeArea,
            NotificationAdapter = notificationAdapter,
            ClipboardAdapter = clipboardAdapter,
            PermissionService = _permissionService,
            DeviceService = _ownedDeviceService,
            HapticsService = hapticsService,
            FileDialogService = fileDialogService,
            ShareService = shareService
        });
        deferredNotifications.Attach(_androidHost.Notifications);

        _platformHost = new MobilePlatformHost(_androidHost);
        _session = CreateCustomSession(_platformHost, _permissionService)
            ?? throw new InvalidOperationException($"{nameof(CreateCustomSession)} returned null.");

        _session.DarkThemeChanged += OnSessionDarkThemeChanged;
        _session.BackStateChanged += OnSessionBackStateChanged;
        _session.RenderRequested += OnSessionRenderRequested;
        OnSessionCreated(_session);

        // Dispatch incoming deep link URI (highest priority), otherwise restore route saved across process death.
        var launchDeepLink = Intent?.DataString;
        if (!string.IsNullOrWhiteSpace(launchDeepLink))
        {
            _ = _session.HandleDeepLink(launchDeepLink);
        }
        else if (savedInstanceState is not null)
        {
            var restoredRoute = savedInstanceState.GetString(SavedRouteStateKey);
            if (!string.IsNullOrWhiteSpace(restoredRoute))
            {
                _ = _session.HandleDeepLink(restoredRoute);
            }

            OnRestoreCustomInstanceState(savedInstanceState);
        }

        _surfaceView = new WowUiAndroidSurfaceView(
            this,
            _androidHost.ImeBridge,
            onInputDelivered: OnImeInputDelivered,
            density: _density,
            accessibilityBridge: _androidHost.AccessibilityBridge);
        _surfaceView.Holder?.AddCallback(this);
        _surfaceView.SetOnApplyWindowInsetsListener(this);
        SetContentView(_surfaceView);

        // Apply system-bar icon contrast after SetContentView so Window.DecorView is guaranteed to exist.
        SyncSystemBarsAppearance(_session.IsDarkTheme);
        SyncOrientationFromConfig(Resources?.Configuration);
        SyncBackCallbackRegistration(_session.CanHandleBack);
        Window?.DecorView?.RequestApplyInsets();

        _platformHost.OnAppLifecycleChanged(MobileAppLifecycleState.Created);
    }

    /// <inheritdoc />
    protected override void OnStart()
    {
        base.OnStart();
        _platformHost?.OnAppLifecycleChanged(MobileAppLifecycleState.Started);
    }

    /// <inheritdoc />
    protected override void OnResume()
    {
        base.OnResume();
        _platformHost?.OnAppLifecycleChanged(MobileAppLifecycleState.Resumed);
        if (Window?.DecorView?.RootWindowInsets is { } rootInsets)
        {
            _ = ApplyWindowInsetsCore(rootInsets);
        }
        else
        {
            Window?.DecorView?.RequestApplyInsets();
        }

        if (_surfaceAttached)
        {
            RenderAndFlush("OnResume", forceRender: true);
        }
    }

    /// <inheritdoc />
    protected override void OnPause()
    {
        CancelCaretBlink();
        _lastVsyncNanos = 0;
        Volatile.Write(ref _touchMoveVsyncPending, 0);
        _session?.Backend.Flush();
        _platformHost?.OnAppLifecycleChanged(MobileAppLifecycleState.Paused);
        base.OnPause();
    }

    /// <inheritdoc />
    protected override void OnStop()
    {
        _platformHost?.OnAppLifecycleChanged(MobileAppLifecycleState.Stopped);
        base.OnStop();
    }

    /// <inheritdoc />
    protected override void OnDestroy()
    {
        _destroying = true;
        CancelCaretBlink();
        _mainHandler?.Dispose();
        _mainHandler = null;
        _caretBlinkRunnable?.Dispose();
        _caretBlinkRunnable = null;
        SyncBackCallbackRegistration(canHandleBack: false);
        _backInvokedCallback?.Dispose();
        _backInvokedCallback = null;

        if (_session is { } session)
        {
            session.DarkThemeChanged -= OnSessionDarkThemeChanged;
            session.BackStateChanged -= OnSessionBackStateChanged;
            session.RenderRequested -= OnSessionRenderRequested;
        }

        _platformHost?.OnAppLifecycleChanged(MobileAppLifecycleState.Destroyed);

        if (OwnsSession)
        {
            _session?.Dispose();
            _mobileApplication?.Dispose();
        }

        _session = null;
        _mobileApplication = null;

        if (_surfaceView is { } surfaceView)
        {
            surfaceView.Holder?.RemoveCallback(this);
            surfaceView.SetOnApplyWindowInsetsListener(null);
            surfaceView.Dispose();
            _surfaceView = null;
        }

        _surfaceAttached = false;
        _lastVsyncNanos = 0;
        Volatile.Write(ref _vsyncFrameScheduled, 0);
        Volatile.Write(ref _touchMoveVsyncPending, 0);
        _platformHost = null;
        _androidHost = null;
        _ownedDeviceService?.Dispose();
        _ownedDeviceService = null;
        _deferredNotifications?.Dispose();
        _deferredNotifications = null;
        _permissionService = null;
        base.OnDestroy();
    }

    /// <inheritdoc />
    public override void OnConfigurationChanged(Configuration newConfig)
    {
        base.OnConfigurationChanged(newConfig);
        _density = MathF.Max(1f, Resources?.DisplayMetrics?.Density ?? _density);
        _surfaceView?.UpdateDensity(_density);
        SyncOrientationFromConfig(newConfig);
        if (_session is not null)
        {
            SyncSystemBarsAppearance(_session.IsDarkTheme);
        }

        _hasReportedInsets = false;
        Window?.DecorView?.RequestApplyInsets();
        if (_surfaceAttached)
        {
            RenderAndFlush("ConfigChanged", forceRender: true);
        }
    }

    /// <inheritdoc />
    public override void OnBackPressed()
    {
        if (_session is not null && !_destroying)
        {
            bool handled;
            _suppressCoalescedSchedule = true;
            try
            {
                handled = _session.HandleBackNavigation();
            }
            finally
            {
                _suppressCoalescedSchedule = false;
            }

            SyncBackCallbackRegistration(_session.CanHandleBack);
            if (handled)
            {
                if (_surfaceAttached)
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
        if (ApplyWindowInsetsCore(insets) && _surfaceAttached)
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
            _permissionService?.HandleRequestResult(requestCode, permissions, grantResults);
            OnPermissionsResultHandled(requestCode, permissions, grantResults);
        }
        finally
        {
            _suppressCoalescedSchedule = false;
        }

        if (_surfaceAttached)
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
        if (_destroying || _session is null || string.IsNullOrWhiteSpace(deepLink))
        {
            return;
        }

        bool handled;
        _suppressCoalescedSchedule = true;
        try
        {
            handled = _session.HandleDeepLink(deepLink);
        }
        finally
        {
            _suppressCoalescedSchedule = false;
        }

        SyncBackCallbackRegistration(_session.CanHandleBack);
        if (handled && _surfaceAttached)
        {
            RenderAndFlush("DeepLink", forceRender: true);
        }
    }

    /// <inheritdoc />
    protected override void OnSaveInstanceState(Bundle outState)
    {
        base.OnSaveInstanceState(outState);
        if (_session is not null && !_destroying)
        {
            var route = _session.CaptureRestorationRoutePath();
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
            if (_androidHost?.DeviceFeatures is AndroidMobileDeviceService deviceService
                && deviceService.HandleActivityResult(requestCode, resultCode, data))
            {
                handled = true;
            }
            else if (_androidHost?.FileDialogs is AndroidFileDialogService fileDialogService
                && fileDialogService.HandleActivityResult(requestCode, resultCode, data))
            {
                handled = true;
            }
        }
        finally
        {
            _suppressCoalescedSchedule = false;
        }

        if (handled && _surfaceAttached)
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
        if (_destroying || _platformHost is null || width <= 0 || height <= 0)
        {
            return;
        }

        if (!_surfaceAttached)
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
                _surfaceCreatedCount++;
                _surfaceAttached = true;
                _platformHost.OnSurfaceCreated(nativeWindow, width, height, _density);
                if (Window?.DecorView?.RootWindowInsets is { } rootInsets)
                {
                    _ = ApplyWindowInsetsCore(rootInsets);
                }
            }
            catch
            {
                _surfaceAttached = false;
                throw;
            }
            finally
            {
                _suppressCoalescedSchedule = false;
                AndroidNativeWindowInterop.Release(nativeWindow);
            }

            RenderAndFlush(_surfaceCreatedCount > 1 ? "SurfaceRecreated" : "SurfaceCreated", forceRender: true);
            return;
        }

        _suppressCoalescedSchedule = true;
        try
        {
            _platformHost.OnSurfaceChanged(width, height, _density);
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
        _surfaceAttached = false;
        CancelCaretBlink();
        _lastVsyncNanos = 0;
        Volatile.Write(ref _touchMoveVsyncPending, 0);
        _surfaceDestroyedCount++;
        _platformHost?.OnSurfaceDestroyed();
    }

    /// <inheritdoc />
    public override bool OnTouchEvent(MotionEvent? e)
    {
        if (e is null || _session is null || _destroying)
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
                LogicalX: e.GetX(i) / _density,
                LogicalY: e.GetY(i) / _density,
                Pressure: e.GetPressure(i),
                Phase: phase,
                RadiusX: e.GetTouchMajor(i) * 0.5f / _density,
                RadiusY: e.GetTouchMinor(i) * 0.5f / _density);
        }

        _suppressCoalescedSchedule = true;
        try
        {
            _session.DispatchTouches(batch, e.EventTime);
        }
        finally
        {
            _suppressCoalescedSchedule = false;
        }

        SyncBackCallbackRegistration(_session.CanHandleBack);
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
        else if (action == MotionEventActions.Up && _session.IsFlingActive && ScheduleVsyncFrameIfAvailable())
        {
            // Fling momentum just engaged on lift: keep VSync cadence unbroken with zero synchronous Flush stall.
            Interlocked.Exchange(ref _touchMoveVsyncPending, 0);
        }
        else
        {
            Interlocked.Exchange(ref _touchMoveVsyncPending, 0);
            RenderAndFlush(action == MotionEventActions.Up ? "TouchUp" : "Touch", forceRender: true);
        }

        EnsureContinuousVsyncIfNeeded();
        return true;
    }

    private void OnSessionDarkThemeChanged(bool isDark)
    {
        if (!_destroying)
        {
            SyncSystemBarsAppearance(isDark);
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
        => ScheduleCoalescedRender("RenderRequested", forceRender: false);

    private void OnImeInputDelivered()
        => ScheduleCoalescedRender("ImeInput", forceRender: true);

    private void ScheduleCoalescedRender(string reason, bool forceRender)
    {
        if (_destroying || !_surfaceAttached || _isRendering || _suppressCoalescedSchedule)
        {
            return;
        }

        if (forceRender)
        {
            Interlocked.Exchange(ref _coalescedRenderForce, 1);
        }

        Volatile.Write(ref _coalescedRenderReason, reason);
        if (Interlocked.CompareExchange(ref _coalescedRenderPending, 1, 0) == 0)
        {
            RunOnUiThread(_coalescedRenderAction);
        }
    }

    private void ExecuteCoalescedRender()
    {
        Interlocked.Exchange(ref _coalescedRenderPending, 0);
        var force = Interlocked.Exchange(ref _coalescedRenderForce, 0) != 0;
        var reason = Interlocked.Exchange(ref _coalescedRenderReason, null) ?? "RenderRequested";
        if (_destroying || !_surfaceAttached)
        {
            return;
        }

        RenderAndFlush(reason, forceRender: force);
    }

    private void EnsureContinuousVsyncIfNeeded()
    {
        if (_session is { NeedsContinuousFrames: true }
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
            || !_surfaceAttached
            || _session is null
            || _session.NeedsContinuousFrames
            || Volatile.Read(ref _touchMoveVsyncPending) != 0)
        {
            return;
        }

        var delayMs = _session.NextCaretBlinkDelayMs;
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
        if (_destroying || !_surfaceAttached || _isRendering || _session is null)
        {
            return;
        }

        RenderAndFlushWithDelta("CaretBlink", forceRender: false, deltaMs: -1.0, waitForGpuFlush: true);
    }

    private bool ScheduleVsyncFrameIfAvailable()
    {
        if (_destroying
            || !_surfaceAttached
            || _androidHost is not { Choreographer.IsPaused: false } androidHost)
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
        if (_destroying || !_surfaceAttached || _session is null)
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

        if (_session is { NeedsContinuousFrames: true }
            || Volatile.Read(ref _touchMoveVsyncPending) != 0)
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

        if (OperatingSystem.IsAndroidVersionAtLeast(28) && window.Attributes is { } attrs)
        {
            attrs.LayoutInDisplayCutoutMode = OperatingSystem.IsAndroidVersionAtLeast(30)
                ? LayoutInDisplayCutoutMode.Always
                : LayoutInDisplayCutoutMode.ShortEdges;
            window.Attributes = attrs;
        }
    }

    private void SyncSystemBarsAppearance(bool isDark)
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
                var appearance = isDark ? 0 : mask;
                controller.SetSystemBarsAppearance(appearance, mask);
            }
        }
        else if (window.DecorView is { } decor)
        {
            var flags = decor.SystemUiFlags;
            var lightMask = SystemUiFlags.LightStatusBar;
            if (OperatingSystem.IsAndroidVersionAtLeast(26))
            {
                lightMask |= SystemUiFlags.LightNavigationBar;
            }

            decor.SystemUiFlags = isDark ? (flags & ~lightMask) : (flags | lightMask);
        }
    }

    private bool ApplyWindowInsetsCore(WindowInsets insets)
    {
        if (_destroying || _platformHost is null)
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
            topDp = bars.Top / _density;
            rightDp = bars.Right / _density;
            bottomDp = bars.Bottom / _density;
            leftDp = bars.Left / _density;
            var imeExtraPx = Math.Max(0, ime.Bottom - bars.Bottom);
            keyboardDp = imeExtraPx / _density;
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

            topDp = topPx / _density;
            rightDp = rightPx / _density;
            bottomDp = bottomPx / _density;
            leftDp = leftPx / _density;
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
            _androidHost?.ImeBridge.OnWindowInsetsKeyboardHeightChanged(next.KeyboardHeight);
            _platformHost.OnSafeAreaChanged(next);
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
                    return px / _density;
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
        if (config is null || _androidHost is null)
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
        _androidHost.SetOrientation(orientation);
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
                _backInvokedCallback ??= new PredictiveBackCallback(this);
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

    private sealed class PredictiveBackCallback(WowUiAndroidActivity activity) : Java.Lang.Object, IOnBackInvokedCallback
    {
        public void OnBackInvoked()
        {
            if (activity._destroying || activity._session is not { } session)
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
            if (handled && activity._surfaceAttached)
            {
                activity.RenderAndFlush("BackInvoked", forceRender: true);
            }
        }
    }
}
#pragma warning restore CA1422
#endif
