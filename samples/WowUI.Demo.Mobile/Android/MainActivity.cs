#if ANDROID
#pragma warning disable CA1422 // Compatibility across Android API 24..37 SDKs
using Android.App;
using Android.Content;
using Android.Content.PM;
using Android.Content.Res;
using Android.Graphics;
using Android.OS;
using Android.Provider;
using Android.Runtime;
using Android.Util;
using Android.Views;
using Android.Window;
using WowUI.Platform.Abstractions;
using WowUI.Platform.Mobile;
using WowUI.Platform.Mobile.Android;
using AndroidOrientation = Android.Content.Res.Orientation;
using AndroidUri = Android.Net.Uri;

namespace WowUI.Demo.Mobile.Android;

/// <summary>
/// Android <c>Activity</c> entrypoint hosting <see cref="MobileShowcaseHost"/> inside an edge-to-edge
/// <see cref="SurfaceView"/> with live adaptive <see cref="WindowInsets"/>, theme-synced status/navigation bar
/// icon contrast, multi-touch routing, real Android runtime permissions, notifications, foreground service,
/// real-time PCM AudioTrack synthesis, camera capture preview, and dynamic <c>&lt;activity-alias&gt;</c> icon switching.
/// Note: <c>MainLauncher = false</c> because launcher entries are provided by the 3 <c>&lt;activity-alias&gt;</c>
/// declarations in <c>Platforms/Android/AndroidManifest.xml</c> (preventing duplicate home-screen icons while keeping
/// <c>Exported = true</c> for direct ADB / VS F5 launch).
/// </summary>
[Activity(
    Name = "dev.wowui.demo.mobile.MainActivity",
    Label = "WowUI Mobile Showcase",
    Theme = "@android:style/Theme.DeviceDefault.NoActionBar",
    MainLauncher = false,
    Exported = true,
    ConfigurationChanges = ConfigChanges.Orientation | ConfigChanges.ScreenSize | ConfigChanges.ScreenLayout | ConfigChanges.SmallestScreenSize | ConfigChanges.Keyboard | ConfigChanges.KeyboardHidden | ConfigChanges.Density | ConfigChanges.UiMode)]
public sealed class MainActivity : Activity, ISurfaceHolderCallback, View.IOnApplyWindowInsetsListener
{
    private const string LogTag = "WowUI";

    private WowUiAndroidSurfaceView? _surfaceView;
    private AndroidSurfaceHost? _androidHost;
    private MobilePlatformHost? _platformHost;
    private MobileShowcaseHost? _showcase;
    private AndroidPermissionService? _permissionService;
    private AndroidDeviceFeatureService? _deviceService;
    private IOnBackInvokedCallback? _backInvokedCallback;
    private bool _backCallbackRegistered;
    private float _density = 1f;
    private int _surfaceCreatedCount;
    private int _surfaceDestroyedCount;
    private bool _surfaceAttached;
    private SafeAreaInsets _lastReportedInsets;
    private bool _hasReportedInsets;

    protected override void OnCreate(Bundle? savedInstanceState)
    {
        base.OnCreate(savedInstanceState);

        ConfigureEdgeToEdgeWindow();

        _density = MathF.Max(1f, Resources?.DisplayMetrics?.Density ?? 1f);
        var explicitPreferGles = Intent?.HasExtra("prefer_gles") == true && Intent.GetBooleanExtra("prefer_gles", false);
        var explicitPreferVulkan = Intent?.HasExtra("prefer_vulkan") == true && Intent.GetBooleanExtra("prefer_vulkan", false);
        var preferGles = explicitPreferGles || (!explicitPreferVulkan && IsAndroidEmulator());
        var initialTopDp = ReadStatusBarHeightDp();

        // Start with Bottom=0dp before the first OnApplyWindowInsets pass; once attached, Android delivers
        // exact live navigationBars + displayCutout + IME insets (0dp when hidden, exact bar height when shown).
        var initialSafeArea = new SafeAreaInsets(Top: initialTopDp, Right: 0f, Bottom: 0f, Left: 0f);
        _lastReportedInsets = initialSafeArea;

        _androidHost = new AndroidSurfaceHost(new AndroidSurfaceHostOptions
        {
            InitialDensity = _density,
            PreferOpenGles = preferGles,
            InitialSafeArea = initialSafeArea,
            NotificationAdapter = new AndroidPlatformNotificationAdapter(this)
        });

        _permissionService = new AndroidPermissionService(this);
        _platformHost = new MobilePlatformHost(_androidHost);
        _deviceService = new AndroidDeviceFeatureService(this, _platformHost.Notifications, _permissionService);
        _showcase = new MobileShowcaseHost(
            _platformHost,
            ownsPlatformHost: true,
            permissionService: _permissionService,
            deviceService: _deviceService)
        {
            OnThemeChanged = SyncSystemBarsAppearance,
            OnBackStateChanged = SyncBackCallbackRegistration
        };
        _showcase.OnRenderRequested = () => RunOnUiThread(() =>
        {
            if (_surfaceAttached && _showcase is not null)
            {
                _ = _showcase.RenderFrame(forceRender: true);
                _showcase.Backend.Flush();
            }
        });

        _surfaceView = new WowUiAndroidSurfaceView(
            this,
            _androidHost.ImeBridge,
            onInputDelivered: () => RunOnUiThread(() =>
            {
                if (_surfaceAttached && _showcase is not null)
                {
                    RenderAndLog("ImeInput", forceRender: true);
                }
            }),
            density: _density);
        _surfaceView.Holder?.AddCallback(this);
        _surfaceView.SetOnApplyWindowInsetsListener(this);
        SetContentView(_surfaceView);
        SyncSystemBarsAppearance(_showcase.IsDarkTheme);
        SyncOrientationFromConfig(Resources?.Configuration);
        SyncBackCallbackRegistration(_showcase.CanHandleBack);
        Window?.DecorView?.RequestApplyInsets();

        _platformHost.OnAppLifecycleChanged(MobileAppLifecycleState.Created);
        Log.Info(LogTag, $"OnCreate | Density={_density:F2} | PreferGles={preferGles} | InitialTopInsetDp={initialTopDp:F0}");
    }

    protected override void OnStart()
    {
        base.OnStart();
        _platformHost?.OnAppLifecycleChanged(MobileAppLifecycleState.Started);
    }

    protected override void OnResume()
    {
        base.OnResume();
        _platformHost?.OnAppLifecycleChanged(MobileAppLifecycleState.Resumed);
        _showcase?.App.RefreshPermissions();
        _showcase?.App.RefreshDeviceState();
        if (Window?.DecorView?.RootWindowInsets is { } rootInsets)
        {
            ApplyWindowInsets(rootInsets);
        }
        else
        {
            Window?.DecorView?.RequestApplyInsets();
        }
        RenderAndLog("OnResume", forceRender: true);
    }

    protected override void OnPause()
    {
        _platformHost?.OnAppLifecycleChanged(MobileAppLifecycleState.Paused);
        Log.Info(LogTag, $"OnPause | Clicks={_showcase?.App.ClickCount.Peek() ?? 0} | Dark={_showcase?.IsDarkTheme ?? false}");
        base.OnPause();
    }

    protected override void OnStop()
    {
        _platformHost?.OnAppLifecycleChanged(MobileAppLifecycleState.Stopped);
        base.OnStop();
    }

    protected override void OnDestroy()
    {
        SyncBackCallbackRegistration(canHandleBack: false);
        _backInvokedCallback = null;
        _platformHost?.OnAppLifecycleChanged(MobileAppLifecycleState.Destroyed);
        _showcase?.Dispose();
        _showcase = null;
        _deviceService?.Dispose();
        _deviceService = null;
        _surfaceView?.Dispose();
        _surfaceView = null;
        _platformHost = null;
        _androidHost = null;
        _permissionService = null;
        Log.Info(LogTag, "OnDestroy | Clean disposal complete");
        base.OnDestroy();
    }

    public override void OnConfigurationChanged(Configuration newConfig)
    {
        base.OnConfigurationChanged(newConfig);
        _density = MathF.Max(1f, Resources?.DisplayMetrics?.Density ?? _density);
        _surfaceView?.UpdateDensity(_density);
        SyncOrientationFromConfig(newConfig);
        if (_showcase is not null)
        {
            SyncSystemBarsAppearance(_showcase.IsDarkTheme);
        }
        _hasReportedInsets = false;
        Window?.DecorView?.RequestApplyInsets();
        Log.Info(LogTag, $"OnConfigurationChanged | Orientation={newConfig.Orientation} | Density={_density:F2} | PreservedClicks={_showcase?.App.ClickCount.Peek() ?? 0}");
        if (_surfaceAttached)
        {
            RenderAndLog("ConfigChanged", forceRender: true);
        }
    }

    public override void OnBackPressed()
    {
        if (_showcase is not null && _showcase.HandleBackNavigation())
        {
            if (_surfaceAttached)
            {
                RenderAndLog("BackPressed", forceRender: true);
            }
            return;
        }

        base.OnBackPressed();
    }

    public WindowInsets OnApplyWindowInsets(View v, WindowInsets insets)
    {
        ApplyWindowInsets(insets);
        return v.OnApplyWindowInsets(insets) ?? insets;
    }

    public override void OnRequestPermissionsResult(int requestCode, string[] permissions, [GeneratedEnum] Permission[] grantResults)
    {
        base.OnRequestPermissionsResult(requestCode, permissions, grantResults);
        _permissionService?.HandleRequestResult(requestCode, permissions, grantResults);
        _showcase?.App.RefreshPermissions();
        RenderAndLog("PermissionResult", forceRender: true);
    }

    protected override void OnActivityResult(int requestCode, [GeneratedEnum] Result resultCode, Intent? data)
    {
        base.OnActivityResult(requestCode, resultCode, data);
        _deviceService?.HandleActivityResult(requestCode, resultCode, data);
        if (_surfaceAttached)
        {
            RenderAndLog("ActivityResult", forceRender: true);
        }
    }

    public void SurfaceCreated(ISurfaceHolder holder)
    {
        // Defer surface attachment until SurfaceChanged delivers the finalized SurfaceView format and pixel dimensions.
    }

    public void SurfaceChanged(ISurfaceHolder holder, [GeneratedEnum] Format format, int width, int height)
    {
        if (_platformHost is null || width <= 0 || height <= 0)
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

            try
            {
                _surfaceCreatedCount++;
                _surfaceAttached = true;
                _platformHost.OnSurfaceCreated(nativeWindow, width, height, _density);
                if (Window?.DecorView?.RootWindowInsets is { } rootInsets)
                {
                    ApplyWindowInsets(rootInsets);
                }
                RenderAndLog(_surfaceCreatedCount > 1 ? "SurfaceRecreated" : "SurfaceCreated", forceRender: true);
            }
            finally
            {
                AndroidNativeWindowInterop.Release(nativeWindow);
            }
            return;
        }

        _platformHost.OnSurfaceChanged(width, height, _density);
        if (Window?.DecorView?.RootWindowInsets is { } updatedInsets)
        {
            ApplyWindowInsets(updatedInsets);
        }
        RenderAndLog("SurfaceChanged", forceRender: true);
    }

    public void SurfaceDestroyed(ISurfaceHolder holder)
    {
        _surfaceAttached = false;
        _surfaceDestroyedCount++;
        _platformHost?.OnSurfaceDestroyed();
        Log.Info(LogTag, $"SurfaceDestroyed #{_surfaceDestroyedCount} | State={_platformHost?.SurfaceState} | PreservedClicks={_showcase?.App.ClickCount.Peek() ?? 0} | PreservedDark={_showcase?.IsDarkTheme ?? false}");
    }

    public override bool OnTouchEvent(MotionEvent? e)
    {
        if (e is null || _showcase is null)
        {
            return base.OnTouchEvent(e);
        }

        var action = e.ActionMasked;
        var count = e.PointerCount;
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

        _showcase.DispatchTouches(batch, e.EventTime);
        SyncBackCallbackRegistration(_showcase.CanHandleBack);
        if (action == MotionEventActions.Move)
        {
            _ = _showcase.RenderFrame(forceRender: false);
            _showcase.Backend.Flush();
        }
        else
        {
            RenderAndLog(action == MotionEventActions.Up ? "TouchUp" : "Touch", forceRender: true);
        }
        return true;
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

    private void ApplyWindowInsets(WindowInsets insets)
    {
        if (_platformHost is null)
        {
            return;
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
            return;
        }

        _hasReportedInsets = true;
        _lastReportedInsets = next;
        _androidHost?.ImeBridge.OnWindowInsetsKeyboardHeightChanged(next.KeyboardHeight);
        _platformHost.OnSafeAreaChanged(next);
        Log.Info(
            LogTag,
            $"WindowInsets | Top={next.Top:F1}dp | Bottom={next.Bottom:F1}dp | Left={next.Left:F1}dp | Right={next.Right:F1}dp | IME={next.KeyboardHeight:F1}dp");

        if (_surfaceAttached)
        {
            RenderAndLog("WindowInsets", forceRender: true);
        }
    }

    private void RenderAndLog(string reason, bool forceRender)
    {
        if (_showcase is null || _androidHost is null)
        {
            return;
        }

        var frame = _showcase.RenderFrame(forceRender);
        _showcase.Backend.Flush();
        var summary = _showcase.GetSummary();
        Log.Info(
            LogTag,
            $"{reason} | GpuApi={_androidHost.ActiveBackendKind} | NativeGpu={_showcase.Backend.IsNativeGpuActive} | Backend={summary.BackendName} | Presented={_showcase.Backend.GpuPresentedFrames} | Fonts={_showcase.Backend.RegisteredFontCount} | DrawCmds={frame.DrawCommands} | Clicks={summary.ClickCount} | Theme={(summary.IsDarkTheme ? "Dark" : "Light")} | SafeArea=({summary.ActiveSafeArea.Top:F0},{summary.ActiveSafeArea.Bottom:F0},{summary.ActiveSafeArea.Left:F0},{summary.ActiveSafeArea.Right:F0}) | SurfaceCreated={_surfaceCreatedCount} | SurfaceDestroyed={_surfaceDestroyedCount} | VkDiag={LiveAndroidNativeDriver.LastVulkanSwapchainDiagnostics}");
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

    private static bool IsAndroidEmulator()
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

    private sealed class PredictiveBackCallback(MainActivity activity) : Java.Lang.Object, IOnBackInvokedCallback
    {
        public void OnBackInvoked()
        {
            if (activity._showcase is not null && activity._showcase.HandleBackNavigation())
            {
                activity.SyncBackCallbackRegistration(activity._showcase.CanHandleBack);
                if (activity._surfaceAttached)
                {
                    activity.RenderAndLog("BackInvoked", forceRender: true);
                }
            }
        }
    }

    private sealed class AndroidPermissionService(Activity activity) : IMobilePermissionService
    {
        private const int BaseRequestCode = 9100;

        private readonly Dictionary<int, (MobilePermissionKind Kind, Action<MobilePermissionKind, MobilePermissionStatus> Callback)> _pending = new();
        private readonly HashSet<MobilePermissionKind> _requestedBefore = [];

        public bool IsNativeRuntime => true;

        public string RuntimeLabel => $"Android {Build.VERSION.Release ?? "?"} (API {(int)Build.VERSION.SdkInt})";

        public MobilePermissionStatus CheckStatus(MobilePermissionKind permission)
        {
            switch (permission)
            {
                case MobilePermissionKind.Network:
                    return activity.CheckSelfPermission("android.permission.INTERNET") == Permission.Granted
                        ? MobilePermissionStatus.Granted
                        : MobilePermissionStatus.Denied;

                case MobilePermissionKind.Notifications:
                    if (OperatingSystem.IsAndroidVersionAtLeast(33))
                    {
                        return ResolveDangerousStatus(permission, "android.permission.POST_NOTIFICATIONS");
                    }
                    var manager = activity.GetSystemService(NotificationService) as NotificationManager;
                    return manager?.AreNotificationsEnabled() == true
                        ? MobilePermissionStatus.Granted
                        : MobilePermissionStatus.Denied;

                case MobilePermissionKind.Location:
                    if (activity.CheckSelfPermission("android.permission.ACCESS_FINE_LOCATION") == Permission.Granted)
                    {
                        return MobilePermissionStatus.Granted;
                    }
                    if (activity.CheckSelfPermission("android.permission.ACCESS_COARSE_LOCATION") == Permission.Granted)
                    {
                        return MobilePermissionStatus.Limited;
                    }
                    return ResolveDeniedOrBlocked(permission, "android.permission.ACCESS_FINE_LOCATION", "android.permission.ACCESS_COARSE_LOCATION");

                case MobilePermissionKind.MediaFiles:
                    if (OperatingSystem.IsAndroidVersionAtLeast(33))
                    {
                        if (activity.CheckSelfPermission("android.permission.READ_MEDIA_IMAGES") == Permission.Granted)
                        {
                            return MobilePermissionStatus.Granted;
                        }
                        if (OperatingSystem.IsAndroidVersionAtLeast(34)
                            && activity.CheckSelfPermission("android.permission.READ_MEDIA_VISUAL_USER_SELECTED") == Permission.Granted)
                        {
                            return MobilePermissionStatus.Limited;
                        }
                        return ResolveDeniedOrBlocked(permission, "android.permission.READ_MEDIA_IMAGES");
                    }
                    return ResolveDangerousStatus(permission, "android.permission.READ_EXTERNAL_STORAGE");

                case MobilePermissionKind.Camera:
                    return ResolveDangerousStatus(permission, "android.permission.CAMERA");

                default:
                    return MobilePermissionStatus.Unsupported;
            }
        }

        public void RequestPermission(MobilePermissionKind permission, Action<MobilePermissionKind, MobilePermissionStatus> onCompleted)
        {
            ArgumentNullException.ThrowIfNull(onCompleted);
            var current = CheckStatus(permission);
            if (current == MobilePermissionStatus.Granted)
            {
                onCompleted(permission, current);
                return;
            }

            if (current == MobilePermissionStatus.PermanentlyDenied)
            {
                _ = OpenAppSettings();
                onCompleted(permission, current);
                return;
            }

            var androidPerms = GetAndroidPermissions(permission);
            if (androidPerms.Length == 0)
            {
                onCompleted(permission, CheckStatus(permission));
                return;
            }

            var reqCode = BaseRequestCode + (int)permission;
            _requestedBefore.Add(permission);
            _pending[reqCode] = (permission, onCompleted);
            activity.RequestPermissions(androidPerms, reqCode);
        }

        public void HandleRequestResult(int requestCode, string[] permissions, Permission[] grantResults)
        {
            if (!_pending.Remove(requestCode, out var entry))
            {
                return;
            }

            var resolved = CheckStatus(entry.Kind);
            Log.Info(LogTag, $"Permission | Kind={entry.Kind} | Result={resolved} | Perms=[{string.Join(',', permissions)}]");
            entry.Callback(entry.Kind, resolved);
        }

        public bool OpenAppSettings()
        {
            try
            {
                using var intent = new Intent(Settings.ActionApplicationDetailsSettings);
                intent.SetData(AndroidUri.FromParts("package", activity.PackageName, null));
                intent.AddFlags(ActivityFlags.NewTask);
                activity.StartActivity(intent);
                return true;
            }
            catch (Exception ex)
            {
                Log.Warn(LogTag, $"OpenAppSettings failed: {ex.Message}");
                return false;
            }
        }

        private MobilePermissionStatus ResolveDangerousStatus(MobilePermissionKind kind, string androidPerm)
        {
            if (activity.CheckSelfPermission(androidPerm) == Permission.Granted)
            {
                return MobilePermissionStatus.Granted;
            }

            return ResolveDeniedOrBlocked(kind, androidPerm);
        }

        private MobilePermissionStatus ResolveDeniedOrBlocked(MobilePermissionKind kind, params string[] androidPerms)
        {
            if (!_requestedBefore.Contains(kind))
            {
                return MobilePermissionStatus.NotRequested;
            }

            for (var i = 0; i < androidPerms.Length; i++)
            {
                if (activity.ShouldShowRequestPermissionRationale(androidPerms[i]))
                {
                    return MobilePermissionStatus.Denied;
                }
            }

            return MobilePermissionStatus.PermanentlyDenied;
        }

        private static string[] GetAndroidPermissions(MobilePermissionKind permission) => permission switch
        {
            MobilePermissionKind.Network => ["android.permission.INTERNET"],
            MobilePermissionKind.Notifications => OperatingSystem.IsAndroidVersionAtLeast(33)
                ? ["android.permission.POST_NOTIFICATIONS"]
                : [],
            MobilePermissionKind.Location => ["android.permission.ACCESS_COARSE_LOCATION", "android.permission.ACCESS_FINE_LOCATION"],
            MobilePermissionKind.MediaFiles => OperatingSystem.IsAndroidVersionAtLeast(34)
                ? ["android.permission.READ_MEDIA_IMAGES", "android.permission.READ_MEDIA_VISUAL_USER_SELECTED"]
                : OperatingSystem.IsAndroidVersionAtLeast(33)
                    ? ["android.permission.READ_MEDIA_IMAGES"]
                    : ["android.permission.READ_EXTERNAL_STORAGE"],
            MobilePermissionKind.Camera => ["android.permission.CAMERA"],
            _ => []
        };
    }

    private sealed class AndroidPlatformNotificationAdapter(Activity activity) : IAndroidNotificationAdapter
    {
        private readonly NotificationManager? _manager = activity.GetSystemService(NotificationService) as NotificationManager;

        public NotificationPermissionStatus CheckPermission()
        {
            if (_manager is null) return NotificationPermissionStatus.Unsupported;
            if (OperatingSystem.IsAndroidVersionAtLeast(33))
            {
                return activity.CheckSelfPermission("android.permission.POST_NOTIFICATIONS") == Permission.Granted
                    ? NotificationPermissionStatus.Granted
                    : NotificationPermissionStatus.NotDetermined;
            }
            return _manager.AreNotificationsEnabled()
                ? NotificationPermissionStatus.Granted
                : NotificationPermissionStatus.Denied;
        }

        public ValueTask<NotificationPermissionStatus> RequestPermissionAsync(CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (OperatingSystem.IsAndroidVersionAtLeast(33)
                && activity.CheckSelfPermission("android.permission.POST_NOTIFICATIONS") != Permission.Granted)
            {
                activity.RequestPermissions(["android.permission.POST_NOTIFICATIONS"], requestCode: 9001);
            }
            return ValueTask.FromResult(CheckPermission());
        }

        public void EnsureChannel(AndroidNotificationChannel channel)
        {
            if (_manager is null || !OperatingSystem.IsAndroidVersionAtLeast(26)) return;
            var importance = channel.Importance switch
            {
                NotificationUrgency.Low => NotificationImportance.Low,
                NotificationUrgency.Critical => NotificationImportance.High,
                _ => NotificationImportance.Default
            };
            using var nativeChannel = new NotificationChannel(channel.Id, channel.Name, importance);
            if (!string.IsNullOrEmpty(channel.Description)) nativeChannel.Description = channel.Description;
            nativeChannel.EnableVibration(channel.EnableVibration);
            nativeChannel.SetShowBadge(channel.ShowBadge);
            _manager.CreateNotificationChannel(nativeChannel);
        }

        public bool Notify(string tag, int id, AndroidNotificationChannel channel, NotificationRequest request)
        {
            if (_manager is null) return false;
            EnsureChannel(channel);
            using var launchIntent = new Intent(activity, typeof(MainActivity));
            launchIntent.AddFlags(ActivityFlags.SingleTop | ActivityFlags.ClearTop);
            var piFlags = OperatingSystem.IsAndroidVersionAtLeast(23)
                ? PendingIntentFlags.Immutable | PendingIntentFlags.UpdateCurrent
                : PendingIntentFlags.UpdateCurrent;
            using var pendingIntent = PendingIntent.GetActivity(activity, id, launchIntent, piFlags);

            using var builder = OperatingSystem.IsAndroidVersionAtLeast(26)
                ? new Notification.Builder(activity, channel.Id)
                : new Notification.Builder(activity);
            builder.SetContentTitle(request.Title)
                   .SetContentText(request.Body)
                   .SetSmallIcon(global::Android.Resource.Drawable.IcDialogInfo)
                   .SetAutoCancel(true);
            if (pendingIntent is not null) builder.SetContentIntent(pendingIntent);
            if (!string.IsNullOrWhiteSpace(request.Subtitle)) builder.SetSubText(request.Subtitle);
            if (request.BadgeCount.HasValue) builder.SetNumber(Math.Max(0, request.BadgeCount.Value));
            _manager.Notify(tag, id, builder.Build());
            return true;
        }

        public bool Cancel(string tag, int id)
        {
            if (_manager is null) return false;
            _manager.Cancel(tag, id);
            return true;
        }

        public void CancelAll() => _manager?.CancelAll();
        public bool SetBadgeCount(int count) => count >= 0;
    }
}
#pragma warning restore CA1422
#endif
