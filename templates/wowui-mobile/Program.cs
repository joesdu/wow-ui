using WowUI.Platform.Abstractions;
using WowUIMobileApp;

using var androidHost = new MobileAppHost(TargetPlatformKind.Android);
androidHost.PlatformHost.OnAppLifecycleChanged(MobileAppLifecycleState.Resumed);
androidHost.PlatformHost.OnSurfaceCreated(0x1001, physicalWidth: 1170, physicalHeight: 2532, scaleFactor: 3f);
var androidFrame = androidHost.RenderFrame(forceRender: true);

using var iosHost = new MobileAppHost(TargetPlatformKind.IOS);
iosHost.PlatformHost.OnAppLifecycleChanged(MobileAppLifecycleState.Resumed);
iosHost.PlatformHost.OnSurfaceCreated(0x2001, physicalWidth: 1179, physicalHeight: 2556, scaleFactor: 3f);
var iosFrame = iosHost.RenderFrame(forceRender: true);

Console.WriteLine(
    $"[WowUIMobileApp] PASS | AndroidCmds={androidFrame.DrawCommands} | iOSCmds={iosFrame.DrawCommands} | Nodes={iosHost.Arena.ActiveCount}");
return 0;
