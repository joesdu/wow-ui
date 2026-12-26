using WowUIWasmApp;
#if BROWSER
using WowUI.Platform.Browser;
#endif

#if BROWSER
if (OperatingSystem.IsBrowser())
{
    var (w, h, dpr) = WasmBrowserJsHost.ReadInitialViewport();
    var liveHost = new BrowserAppHost(w, h, dpr);
    _ = liveHost.RenderFrame();
    liveHost.Session.StartAnimationLoop();
    WasmBrowserJsHost.SetHostStatusText("WowUI WebAssembly App ready (WebGL 2.0 SDF)");
    BrowserLiveRoot.Active = liveHost;
    return 0;
}
#endif

using var host = new BrowserAppHost(width: 960f, height: 540f, scaleFactor: 1f);
host.ApplyTheme(dark: false);
var lightFrame = host.RenderFrame();
var lightCapture = host.CaptureRenderedFrame();

host.ApplyTheme(dark: true);
var darkFrame = host.RenderFrame();
var darkCapture = host.CaptureRenderedFrame();

if (!lightCapture.Succeeded || !darkCapture.Succeeded)
{
    Console.Error.WriteLine(
        $"[WowUIWasmApp] FAIL: Frame capture failed (light={lightCapture.FailureReason}, dark={darkCapture.FailureReason}).");
    return 1;
}

var lightBytes = lightCapture.Frame.Pixels;
var darkBytes = darkCapture.Frame.Pixels;
var themesDiffer = !lightBytes.AsSpan().SequenceEqual(darkBytes);
if (!themesDiffer || lightFrame.DrawCommands == 0 || darkFrame.DrawCommands == 0)
{
    Console.Error.WriteLine("[WowUIWasmApp] FAIL: Rendered frames were empty or Light/Dark did not differ.");
    return 1;
}

Console.WriteLine(
    $"[WowUIWasmApp] PASS | Backend={host.Backend.BackendName} | LightCmds={lightFrame.DrawCommands} | DarkCmds={darkFrame.DrawCommands} | Bytes={darkBytes.Length}");
return 0;

#if BROWSER
internal static class BrowserLiveRoot
{
    internal static BrowserAppHost? Active { get; set; }
}
#endif
