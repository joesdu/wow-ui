#if ANDROID
#pragma warning disable CA1422 // Compatibility across Android API 24..36 SDKs
using Android.App;
using Android.Content.PM;
using Android.Graphics;
using Android.OS;
using Android.Runtime;
using Android.Util;
using Android.Views;
using WowUI.Platform.Abstractions;
using WowUI.Platform.Mobile;
using WowUI.Platform.Mobile.Android;

namespace WowUI.Demo.Mobile.Android;

/// <summary>
/// Android <c>Activity</c> entrypoint hosting <see cref="MobileShowcaseHost"/> inside a full-screen
/// <see cref="SurfaceView"/> and forwarding Android surface, lifecycle, insets, and multi-touch callbacks.
/// Compiled when building with <c>-p:EnableAndroidTarget=true -f net11.0-android</c>.
/// </summary>
[Activity(
    Name = "dev.wowui.demo.mobile.MainActivity",
    Label = "WowUI Mobile Showcase",
    Theme = "@android:style/Theme.DeviceDefault.NoActionBar",
    MainLauncher = true,
    Exported = true,
    ConfigurationChanges = ConfigChanges.Orientation | ConfigChanges.ScreenSize | ConfigChanges.SmallestScreenSize | ConfigChanges.Density)]
public sealed class MainActivity : Activity, ISurfaceHolderCallback
{
    private const string LogTag = "WowUI";

    private SurfaceView? _surfaceView;
    private AndroidSurfaceHost? _androidHost;
    private MobilePlatformHost? _platformHost;
    private MobileShowcaseHost? _showcase;
    private float _density = 1f;
    private int _surfaceCreatedCount;
    private int _surfaceDestroyedCount;

    protected override void OnCreate(Bundle? savedInstanceState)
    {
        base.OnCreate(savedInstanceState);

        _density = MathF.Max(1f, Resources?.DisplayMetrics?.Density ?? 1f);
        var explicitPreferGles = Intent?.HasExtra("prefer_gles") == true && Intent.GetBooleanExtra("prefer_gles", false);
        var explicitPreferVulkan = Intent?.HasExtra("prefer_vulkan") == true && Intent.GetBooleanExtra("prefer_vulkan", false);
        var preferGles = explicitPreferGles || (!explicitPreferVulkan && IsAndroidEmulator());
        var initialTopDp = ReadStatusBarHeightDp();

        _androidHost = new AndroidSurfaceHost(new AndroidSurfaceHostOptions
        {
            InitialDensity = _density,
            PreferOpenGles = preferGles,
            InitialSafeArea = new SafeAreaInsets(Top: initialTopDp, Right: 0f, Bottom: 24f, Left: 0f),
            NotificationAdapter = new AndroidPlatformNotificationAdapter(this)
        });

        _platformHost = new MobilePlatformHost(_androidHost);
        _showcase = new MobileShowcaseHost(_platformHost, ownsPlatformHost: true);

        _surfaceView = new SurfaceView(this);
        _surfaceView.Holder?.AddCallback(this);
        SetContentView(_surfaceView);

        _platformHost.OnAppLifecycleChanged(MobileAppLifecycleState.Created);
        Log.Info(LogTag, $"OnCreate | Density={_density:F2} | PreferGles={preferGles} | TopInsetDp={initialTopDp:F0}");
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
        _platformHost?.OnAppLifecycleChanged(MobileAppLifecycleState.Destroyed);
        _showcase?.Dispose();
        _showcase = null;
        _platformHost = null;
        _androidHost = null;
        Log.Info(LogTag, "OnDestroy | Clean disposal complete");
        base.OnDestroy();
    }

    public void SurfaceCreated(ISurfaceHolder holder)
    {
        var surface = holder.Surface;
        if (surface is null || _platformHost is null)
        {
            return;
        }

        // Convert Java android.view.Surface jobject handle into native ANativeWindow* via ANativeWindow_fromSurface.
        var nativeWindow = AndroidNativeWindowInterop.FromJavaSurface(JNIEnv.Handle, surface.Handle);
        if (nativeWindow == 0)
        {
            Log.Error(LogTag, "SurfaceCreated | ANativeWindow_fromSurface returned 0");
            return;
        }

        try
        {
            var frame = holder.SurfaceFrame;
            var width = frame?.Width() ?? (_surfaceView?.Width ?? 0);
            var height = frame?.Height() ?? (_surfaceView?.Height ?? 0);
            _surfaceCreatedCount++;
            _platformHost.OnSurfaceCreated(nativeWindow, width, height, _density);
            RenderAndLog(_surfaceCreatedCount > 1 ? "SurfaceRecreated" : "SurfaceCreated", forceRender: true);
        }
        finally
        {
            // AndroidSurfaceHost.OnSurfaceCreated acquires its own lease via ANativeWindow_acquire;
            // balance the reference returned by ANativeWindow_fromSurface here.
            AndroidNativeWindowInterop.Release(nativeWindow);
        }
    }

    public void SurfaceChanged(ISurfaceHolder holder, [GeneratedEnum] Format format, int width, int height)
    {
        _platformHost?.OnSurfaceChanged(width, height, _density);
        RenderAndLog("SurfaceChanged", forceRender: true);
    }

    public void SurfaceDestroyed(ISurfaceHolder holder)
    {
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
        RenderAndLog(action == MotionEventActions.Up ? "TouchUp" : "Touch", forceRender: true);
        return true;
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
            $"{reason} | GpuApi={_androidHost.ActiveBackendKind} | NativeGpu={_showcase.Backend.IsNativeGpuActive} | Backend={summary.BackendName} | Presented={_showcase.Backend.GpuPresentedFrames} | Fonts={_showcase.Backend.RegisteredFontCount} | DrawCmds={frame.DrawCommands} | Clicks={summary.ClickCount} | Theme={(summary.IsDarkTheme ? "Dark" : "Light")} | SurfaceCreated={_surfaceCreatedCount} | SurfaceDestroyed={_surfaceDestroyedCount}");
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
            using var builder = OperatingSystem.IsAndroidVersionAtLeast(26)
                ? new Notification.Builder(activity, channel.Id)
                : new Notification.Builder(activity);
            builder.SetContentTitle(request.Title)
                   .SetContentText(request.Body)
                   .SetSmallIcon(global::Android.Resource.Drawable.IcDialogInfo)
                   .SetAutoCancel(true);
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
