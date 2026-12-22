using Android.App;
using WowUI.Mobile;
using WowUI.Mobile.Android;

namespace WowUIMobileApp.Android;

/// <summary>Android <c>Activity</c> entrypoint hosting <see cref="MobileHomeView"/>.</summary>
[Activity(
    Name = "com.example.wowuimobileapp.MainActivity",
    Label = "WowUIMobileApp",
    Theme = "@android:style/Theme.DeviceDefault.NoActionBar",
    MainLauncher = true,
    Exported = true,
    ConfigurationChanges = DefaultConfigurationChanges)]
public sealed class MainActivity : WowUiAndroidActivity
{
    protected override void ConfigureApplication(__WOWUI_MOBILE_APPLICATION_BUILDER__ builder)
        => MobileAppHost.Configure(builder);

    protected override WowUIMobileSession CreateSession(__WOWUI_MOBILE_APPLICATION__ app)
        => MobileAppHost.CreateSession(app);
}
