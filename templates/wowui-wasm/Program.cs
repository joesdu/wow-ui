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
    WasmBrowserJsHost.SetHostStatusText("WowUI WebAssembly App ready");
    BrowserLiveRoot.Active = liveHost;
    return 0;
}
#endif

using var host = new BrowserAppHost(width: 960f, height: 540f, scaleFactor: 1f);
host.ApplyTheme(dark: false);
var lightFrame = host.RenderFrame();
var lightBytes = host.SkiaBackend.PixelBufferRgba.ToArray();

host.ApplyTheme(dark: true);
var darkFrame = host.RenderFrame();
var darkBytes = host.SkiaBackend.PixelBufferRgba.ToArray();

var themesDiffer = !lightBytes.AsSpan().SequenceEqual(darkBytes);
if (!themesDiffer || lightFrame.DrawCommands == 0 || darkFrame.DrawCommands == 0)
{
    Console.Error.WriteLine("[WowUIWasmApp] FAIL: Skia frames were empty or Light/Dark did not differ.");
    return 1;
}

Console.WriteLine(
    $"[WowUIWasmApp] PASS | Backend={host.SkiaBackend.BackendName} | LightCmds={lightFrame.DrawCommands} | DarkCmds={darkFrame.DrawCommands} | Bytes={darkBytes.Length}");
return 0;

#if BROWSER
internal static class BrowserLiveRoot
{
    internal static BrowserAppHost? Active { get; set; }
}
#endif
