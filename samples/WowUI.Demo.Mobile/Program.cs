#if !ANDROID && !IOS
using WowUI.Platform.Abstractions;
using WowUI.Demo.Mobile;

var runIosOnly = args.Contains("--ios", StringComparer.OrdinalIgnoreCase);
var runAndroidOnly = args.Contains("--android", StringComparer.OrdinalIgnoreCase);

Console.WriteLine("=== WowUI Mobile Showcase Host (Headless net11.0 Verification) ===");

if (!runIosOnly)
{
    using var androidShowcase = new MobileShowcaseHost(TargetPlatformKind.Android);
    androidShowcase.PlatformHost.OnAppLifecycleChanged(MobileAppLifecycleState.Resumed);
    androidShowcase.PlatformHost.OnSurfaceCreated(0x1001, physicalWidth: 1236, physicalHeight: 2745, scaleFactor: 3f);
    var frame = androidShowcase.RenderFrame(forceRender: true);
    var summary = androidShowcase.GetSummary();
    Console.WriteLine(
        $"[Mobile Headless Android] Backend={summary.BackendName} | DrawCmds={frame.DrawCommands} | ActiveNodes={summary.ActiveNodeCount} | SafeAreaTop={summary.ActiveSafeArea.Top:F0}");
}

if (!runAndroidOnly)
{
    using var iosShowcase = new MobileShowcaseHost(TargetPlatformKind.IOS);
    iosShowcase.PlatformHost.OnAppLifecycleChanged(MobileAppLifecycleState.Resumed);
    iosShowcase.PlatformHost.OnSurfaceCreated(0x2001, physicalWidth: 1179, physicalHeight: 2556, scaleFactor: 3f);
    var frame = iosShowcase.RenderFrame(forceRender: true);
    var summary = iosShowcase.GetSummary();
    Console.WriteLine(
        $"[Mobile Headless iOS] Backend={summary.BackendName} | DrawCmds={frame.DrawCommands} | ActiveNodes={summary.ActiveNodeCount} | SafeAreaTop={summary.ActiveSafeArea.Top:F0}");
}
#elif IOS
UIKit.UIApplication.Main(args, null, typeof(WowUI.Demo.Mobile.Ios.AppDelegate));
#endif
