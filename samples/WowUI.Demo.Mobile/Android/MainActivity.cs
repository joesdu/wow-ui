#if ANDROID
#pragma warning disable CA1422 // Compatibility across Android API 24..37 SDKs (OnActivityResult)
using Android.App;
using Android.Content;
using Android.Content.PM;
using Android.Runtime;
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
    ConfigurationChanges = DefaultConfigurationChanges)]
public sealed class MainActivity : WowUiAndroidActivity
{
    private const string LogTag = "WowUI";

    private MobileShowcaseHost? _showcase;
    private AndroidDeviceFeatureService? _deviceService;

    protected override bool OwnsSession => false;

    protected override bool ResolvePreferOpenGles()
    {
        var explicitPreferGles = Intent?.HasExtra("prefer_gles") == true && Intent.GetBooleanExtra("prefer_gles", false);
        var explicitPreferVulkan = Intent?.HasExtra("prefer_vulkan") == true && Intent.GetBooleanExtra("prefer_vulkan", false);
        return explicitPreferGles || (!explicitPreferVulkan && base.ResolvePreferOpenGles());
    }

    protected override WowUIMobileSession CreateCustomSession(
        MobilePlatformHost platformHost,
        AndroidMobilePermissionService permissions)
    {
        _deviceService = new AndroidDeviceFeatureService(this, platformHost.Notifications, permissions);
        _showcase = new MobileShowcaseHost(
            platformHost,
            ownsPlatformHost: true,
            permissionService: permissions,
            deviceService: _deviceService);
        return _showcase.Session;
    }

    protected override void OnResume()
    {
        _showcase?.App.RefreshPermissions();
        _showcase?.App.RefreshDeviceState();
        base.OnResume();
    }

    protected override void OnActivityResult(int requestCode, [GeneratedEnum] Result resultCode, Intent? data)
    {
        base.OnActivityResult(requestCode, resultCode, data);
        _deviceService?.HandleActivityResult(requestCode, resultCode, data);
        if (IsSurfaceAttached)
        {
            RenderAndFlush("ActivityResult", forceRender: true);
        }
    }

    protected override void OnPermissionsResultHandled(int requestCode, string[] permissions, Permission[] grantResults)
        => _showcase?.App.RefreshPermissions();

    protected override void OnFrameRendered(string reason, FrameMetrics frame)
    {
        if (_showcase is null || AndroidHost is null)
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
        _deviceService?.Dispose();
        _deviceService = null;
        base.OnDestroy();
    }
}
#pragma warning restore CA1422
#endif
