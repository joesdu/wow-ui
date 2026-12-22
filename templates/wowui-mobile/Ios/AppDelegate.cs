#pragma warning disable CA1711 // Standard UIKit delegate naming convention
using Foundation;
using UIKit;
using WowUI.Mobile;
using WowUI.Mobile.Ios;

namespace WowUIMobileApp.Ios;

internal static class IosEntryPoint
{
    private static void Main(string[] args)
        => UIApplication.Main(args, null, typeof(AppDelegate));
}

[Register("AppDelegate")]
public sealed class AppDelegate : WowUiIosApplicationDelegate
{
    protected override Type SceneDelegateType => typeof(SceneDelegate);
}

[Register("SceneDelegate")]
public sealed class SceneDelegate : WowUiIosSceneDelegate
{
    protected override void ConfigureApplication(__WOWUI_MOBILE_APPLICATION_BUILDER__ builder)
        => MobileAppHost.Configure(builder);

    protected override WowUIMobileSession CreateSession(__WOWUI_MOBILE_APPLICATION__ app)
        => MobileAppHost.CreateSession(app);
}
#pragma warning restore CA1711
