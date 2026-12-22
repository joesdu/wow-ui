#if ANDROID
using Android.App;
using Android.Content;
using Android.Content.PM;
using Android.Util;
using WowUI.Mobile;
using WowUI.Mobile.Android;
using WowUI.Platform.Abstractions;
using WowUI.Platform.Mobile;
using WowUI.Platform.Mobile.Android;
using WowUI.Rendering.Abstractions;

namespace WowUI.Demo.Mobile.Android;

/// <summary>
/// Android <c>Activity</c> entrypoint hosting <see cref="MobileShowcaseHost"/> on top of
/// <see cref="WowUiAndroidActivity"/>. <c>MainLauncher = false</c> because launcher entries are
/// declared as 3 <c>&lt;activity-alias&gt;</c> components in <c>Platforms/Android/AndroidManifest.xml</c>.
/// </summary>
[Activity(
    Name = "dev.wowui.demo.mobile.MainActivity",
    Label = "WowUI Mobile Showcase",
    Theme = "@android:style/Theme.DeviceDefault.NoActionBar",
    MainLauncher = false,
    Exported = true,
    LaunchMode = LaunchMode.SingleTask,
    ConfigurationChanges = DefaultConfigurationChanges)]
[IntentFilter(
    [Intent.ActionView],
    Categories = [Intent.CategoryDefault, Intent.CategoryBrowsable],
    DataScheme = "wowui")]
public sealed class MainActivity : WowUiAndroidActivity
{
    private const string LogTag = "WowUI";

    private MobileShowcaseHost? _showcase;
    private int _vsyncLogCounter;

    protected override bool OwnsSession => false;

    protected override bool ResolvePreferOpenGles()
    {
        var explicitPreferGles = Intent?.HasExtra("prefer_gles") == true && Intent.GetBooleanExtra("prefer_gles", false);
        var explicitPreferVulkan = Intent?.HasExtra("prefer_vulkan") == true && Intent.GetBooleanExtra("prefer_vulkan", false);
        return explicitPreferGles || (!explicitPreferVulkan && base.ResolvePreferOpenGles());
    }

    protected override AndroidMobileDeviceServiceOptions CreateDeviceServiceOptions() => new()
    {
        ForegroundServiceController = new TelemetryForegroundServiceController(),
        LauncherIconAliases = new Dictionary<MobileLauncherIconPreset, string>
        {
            [MobileLauncherIconPreset.Blue] = "dev.wowui.demo.mobile.LauncherBlue",
            [MobileLauncherIconPreset.Dark] = "dev.wowui.demo.mobile.LauncherDark",
            [MobileLauncherIconPreset.Emerald] = "dev.wowui.demo.mobile.LauncherGreen"
        },
        DefaultLauncherIcon = MobileLauncherIconPreset.Blue,
        PhotoFilePrefix = "wowui_camera_",
        NotificationIdPrefix = "wowui_demo_"
    };

    protected override WowUIMobileSession CreateCustomSession(
        MobilePlatformHost platformHost,
        AndroidMobilePermissionService permissions)
    {
        _showcase = new MobileShowcaseHost(
            platformHost,
            ownsPlatformHost: true,
            permissionService: permissions,
            deviceService: platformHost.DeviceFeatures);
        return _showcase.Session;
    }

    protected override void OnResume()
    {
        _showcase?.App.RefreshPermissions();
        _showcase?.App.RefreshDeviceState();
        base.OnResume();
    }

    protected override void OnPermissionsResultHandled(int requestCode, string[] permissions, Permission[] grantResults)
        => _showcase?.App.RefreshPermissions();

    protected override void OnFrameRendered(string reason, FrameMetrics frame)
    {
        if (_showcase is null || AndroidHost is null)
        {
            return;
        }

        // Throttle 120Hz VSync diagnostic logcat prints so JNI string formatting never introduces UI-thread scroll jitter.
        if ((reason == "Vsync" || reason == "TouchMoveVsync") && (++_vsyncLogCounter % 10 != 1))
        {
            return;
        }

        var summary = _showcase.GetSummary();
        Log.Info(
            LogTag,
            $"{reason} | GpuApi={AndroidHost.ActiveBackendKind} | NativeGpu={_showcase.Backend.IsNativeGpuActive} | Backend={summary.BackendName} | Presented={_showcase.Backend.GpuPresentedFrames} | Fonts={_showcase.Backend.RegisteredFontCount} | DrawCmds={frame.DrawCommands} | Clicks={summary.ClickCount} | Theme={(summary.IsDarkTheme ? "Dark" : "Light")} | SafeArea=({summary.ActiveSafeArea.Top:F0},{summary.ActiveSafeArea.Bottom:F0},{summary.ActiveSafeArea.Left:F0},{summary.ActiveSafeArea.Right:F0}) | SurfaceCreated={SurfaceCreatedCount} | SurfaceDestroyed={SurfaceDestroyedCount} | VkDiag={LiveAndroidNativeDriver.LastVulkanSwapchainDiagnostics}");
    }

    protected override void OnDestroy()
    {
        PlatformHost?.OnAppLifecycleChanged(MobileAppLifecycleState.Destroyed);
        _showcase?.Dispose();
        _showcase = null;
        base.OnDestroy();
    }
}
#endif
