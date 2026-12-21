using System.Globalization;
using WowUI.Demo.Browser;
using WowUI.Rendering.Abstractions;
#if BROWSER
using WowUI.Core;
using WowUI.Platform.Browser;
#endif

#if BROWSER
if (OperatingSystem.IsBrowser())
{
    return await RunBrowserInteractiveAsync().ConfigureAwait(false);
}
#endif

var snapshotIdx = Array.FindIndex(args, a => string.Equals(a, "--render-skia-snapshot", StringComparison.OrdinalIgnoreCase));
var snapshotPath = snapshotIdx >= 0 && snapshotIdx + 1 < args.Length ? args[snapshotIdx + 1] : null;

var darkSnapshotIdx = Array.FindIndex(args, a => string.Equals(a, "--dark-snapshot", StringComparison.OrdinalIgnoreCase));
var darkSnapshotPath = darkSnapshotIdx >= 0 && darkSnapshotIdx + 1 < args.Length ? args[darkSnapshotIdx + 1] : null;

var themeIdx = Array.FindIndex(args, a => string.Equals(a, "--theme", StringComparison.OrdinalIgnoreCase));
var requestedDark = themeIdx >= 0 && themeIdx + 1 < args.Length
    && string.Equals(args[themeIdx + 1], "dark", StringComparison.OrdinalIgnoreCase);

var width = ParseFloatArg(args, "--width", 960f);
var height = ParseFloatArg(args, "--height", 540f);
var scale = ParseFloatArg(args, "--scale", 1.5f);
var clicks = ParseIntArg(args, "--clicks", 3);
var deterministic = Array.Exists(args, static a => string.Equals(a, "--deterministic", StringComparison.OrdinalIgnoreCase));
var playground = Array.Exists(args, static a => string.Equals(a, "--playground", StringComparison.OrdinalIgnoreCase));
var workspace = Array.Exists(args, static a => string.Equals(a, "--workspace", StringComparison.OrdinalIgnoreCase));
var cultureIdx = Array.FindIndex(args, static a => string.Equals(a, "--culture", StringComparison.OrdinalIgnoreCase));
var requestedCulture = cultureIdx >= 0 && cultureIdx + 1 < args.Length ? args[cultureIdx + 1] : null;
var enablePlayground = playground && !deterministic;

if (workspace && !deterministic)
{
    var tabIdx = ParseIntArg(args, "--tab", 0);
    using var wsHost = new ResponsiveWorkspaceHost(width, height, scale);
    wsHost.App.SelectTab(tabIdx);
    wsHost.ApplyTheme(dark: requestedDark);
    var wsFrame = wsHost.RenderFrameWithLiveTelemetry();
    if (!string.IsNullOrWhiteSpace(snapshotPath))
    {
        var saved = snapshotPath.EndsWith(".bmp", StringComparison.OrdinalIgnoreCase)
            ? wsHost.SaveSnapshotBmp(snapshotPath)
            : wsHost.SaveSnapshotPng(snapshotPath);
        if (!saved)
        {
            Console.Error.WriteLine($"[WorkspaceSnapshot FAIL] Failed to save snapshot to {snapshotPath}.");
            return 1;
        }
    }
    Console.WriteLine(string.Format(
        CultureInfo.InvariantCulture,
        "[Demo.Browser.Workspace] PASS | Breakpoint={0} | Size={1:F0}x{2:F0} | Theme={3} | Tab={4} | Cmds={5}",
        wsHost.App.CurrentBreakpoint,
        width,
        height,
        requestedDark ? "Dark" : "Light",
        tabIdx,
        wsFrame.DrawCommands));
    return 0;
}

FontRegistryOptions? fontOptions = null;
if (deterministic)
{
    var bundledFont = Path.Combine(AppContext.BaseDirectory, "wwwroot", "fonts", "CascadiaCode.ttf");
    if (!File.Exists(bundledFont))
    {
        Console.Error.WriteLine($"[SkiaSnapshot FAIL] Bundled deterministic font not found at {bundledFont}.");
        return 1;
    }
    var fontBytes = File.ReadAllBytes(bundledFont);
    fontOptions = new FontRegistryOptions
    {
        IncludeSystemDefaultFonts = false,
        LazyLoadCjkFonts = false,
        CustomFonts =
        [
            new FontRegistration(FontRegistryOptions.DefaultSansFamily, FontData: fontBytes, ScriptCoverage: FontScriptCoverage.All, Weight: 400),
            new FontRegistration(FontRegistryOptions.DefaultMonoFamily, FontData: fontBytes, ScriptCoverage: FontScriptCoverage.All, Weight: 400)
        ]
    };
}

using var host = new BrowserShowcaseHost(
    width,
    height,
    scale,
    fontOptions: fontOptions,
    deterministicTelemetry: deterministic,
    enablePlayground: enablePlayground);

if (enablePlayground && !string.IsNullOrWhiteSpace(requestedCulture))
{
    host.SetCulture(requestedCulture);
}

for (var i = 0; i < clicks; i++)
{
    host.IncrementCounter();
}

// Always verify BOTH Light and Dark themes render rich, distinct non-blank Skia frames.
host.ApplyTheme(dark: false);
var lightFrame = host.RenderFrameWithLiveTelemetry();
var lightStats = host.AnalyzeCurrentFramePixels();
var lightBytesCopy = host.SkiaBackend.PixelBufferRgba.ToArray();

host.ApplyTheme(dark: true);
var darkFrame = host.RenderFrameWithLiveTelemetry();
var darkStats = host.AnalyzeCurrentFramePixels();
var darkBytesCopy = host.SkiaBackend.PixelBufferRgba.ToArray();

if (!string.IsNullOrWhiteSpace(darkSnapshotPath))
{
    if (!SaveByExtension(host, darkSnapshotPath))
    {
        Console.Error.WriteLine($"[SkiaSnapshot FAIL] Could not write dark snapshot to {darkSnapshotPath}.");
        return 1;
    }
}

var themesDiffer = !lightBytesCopy.AsSpan().SequenceEqual(darkBytesCopy);
if (!themesDiffer || lightStats.NonBackgroundPixels < lightStats.TotalPixels / 20 || lightStats.DistinctColors < 16
    || darkStats.NonBackgroundPixels < darkStats.TotalPixels / 20 || darkStats.DistinctColors < 16)
{
    Console.Error.WriteLine(
        $"[SkiaSnapshot FAIL] Blank or identical Light/Dark Skia render (themesDiffer={themesDiffer}, lightNonBg={lightStats.NonBackgroundPixels}/{lightStats.TotalPixels}, lightColors={lightStats.DistinctColors}, darkNonBg={darkStats.NonBackgroundPixels}/{darkStats.TotalPixels}, darkColors={darkStats.DistinctColors}).");
    return 1;
}

// Render requested theme for the final output snapshot.
host.ApplyTheme(dark: requestedDark);
var finalFrame = host.RenderFrameWithLiveTelemetry();
var finalStats = host.AnalyzeCurrentFramePixels();

if (!string.IsNullOrWhiteSpace(snapshotPath))
{
    if (!SaveByExtension(host, snapshotPath))
    {
        Console.Error.WriteLine($"[SkiaSnapshot FAIL] Failed to save snapshot to {snapshotPath}.");
        return 1;
    }

    var fullPath = Path.GetFullPath(snapshotPath);
    var fileSize = new FileInfo(fullPath).Length;
    Console.WriteLine(string.Format(
        CultureInfo.InvariantCulture,
        "[SkiaSnapshot] PASS | Theme={0} | Size={1}x{2} | NonBgPixels={3}/{4} ({5:F1}%) | DistinctColors={6} | Cmds={7} | RasterMs={8:F2} | Bytes={9} | Saved={10}",
        requestedDark ? "Dark" : "Light",
        finalStats.PhysicalWidth,
        finalStats.PhysicalHeight,
        finalStats.NonBackgroundPixels,
        finalStats.TotalPixels,
        finalStats.TotalPixels > 0 ? (finalStats.NonBackgroundPixels * 100.0 / finalStats.TotalPixels) : 0.0,
        finalStats.DistinctColors,
        finalFrame.DrawCommands,
        host.SkiaBackend.LastRasterMs,
        fileSize,
        fullPath));
    return 0;
}

if (enablePlayground)
{
    Console.WriteLine(string.Format(
        CultureInfo.InvariantCulture,
        "[Demo.Browser] PASS | Backend={0} | LightNonBg={1}/{2} (Colors={3}) | DarkNonBg={4}/{5} (Colors={6}) | LightFrameCmds={7} | DarkFrameCmds={8} | Clicks={9} | Playground=True | Culture={10} | Direction={11}",
        host.SkiaBackend.BackendName,
        lightStats.NonBackgroundPixels,
        lightStats.TotalPixels,
        lightStats.DistinctColors,
        darkStats.NonBackgroundPixels,
        darkStats.TotalPixels,
        darkStats.DistinctColors,
        lightFrame.DrawCommands,
        darkFrame.DrawCommands,
        host.App.ClickCount.Peek(),
        host.CurrentCulture,
        host.CurrentDirection));
    return 0;
}

Console.WriteLine(string.Format(
    CultureInfo.InvariantCulture,
    "[Demo.Browser] PASS | Backend={0} | LightNonBg={1}/{2} (Colors={3}) | DarkNonBg={4}/{5} (Colors={6}) | LightFrameCmds={7} | DarkFrameCmds={8} | Clicks={9}",
    host.SkiaBackend.BackendName,
    lightStats.NonBackgroundPixels,
    lightStats.TotalPixels,
    lightStats.DistinctColors,
    darkStats.NonBackgroundPixels,
    darkStats.TotalPixels,
    darkStats.DistinctColors,
    lightFrame.DrawCommands,
    darkFrame.DrawCommands,
    host.App.ClickCount.Peek()));
return 0;

static bool SaveByExtension(BrowserShowcaseHost host, string path)
    => path.EndsWith(".bmp", StringComparison.OrdinalIgnoreCase)
        ? host.SaveSnapshotBmp(path)
        : host.SaveSnapshotPng(path);

static float ParseFloatArg(string[] argv, string flag, float fallback)
{
    var idx = Array.FindIndex(argv, a => string.Equals(a, flag, StringComparison.OrdinalIgnoreCase));
    return idx >= 0 && idx + 1 < argv.Length
        && float.TryParse(argv[idx + 1], NumberStyles.Float, CultureInfo.InvariantCulture, out var parsed)
        && float.IsFinite(parsed) && parsed > 0f
        ? parsed
        : fallback;
}

static int ParseIntArg(string[] argv, string flag, int fallback)
{
    var idx = Array.FindIndex(argv, a => string.Equals(a, flag, StringComparison.OrdinalIgnoreCase));
    return idx >= 0 && idx + 1 < argv.Length
        && int.TryParse(argv[idx + 1], NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed)
        && parsed >= 0
        ? parsed
        : fallback;
}

#if BROWSER
[System.Runtime.Versioning.SupportedOSPlatform("browser")]
static async Task<int> RunBrowserInteractiveAsync()
{
    var (initW, initH, initDpr) = WasmBrowserJsHost.ReadInitialViewport();
    var host = new ResponsiveWorkspaceHost(initW, initH, initDpr);
    var rafPending = false;
    var fontLoaded = false;

    [System.Runtime.Versioning.SupportedOSPlatform("browser")]
    void PublishStatus()
    {
        var themeName = host.IsDarkTheme ? "Dark" : "Light";
        var builds = host.App.BuildRuns.Peek();
        var inspector = host.App.IsInspectorOn.Peek() ? "On" : "Off";
        var dirLabel = host.IsRtl ? "RTL" : "LTR";
        var bp = host.App.CurrentBreakpoint.ToString();
        var mode = host.SkiaBackend.IsWebGl2Active
            ? "WebGL2 GPU"
            : (host.PlatformHost.JsHost.SupportsWebGl2 ? "Skia WASM -> WebGL2 Blit" : "Skia WASM -> 2D Blit");
        var status = string.Format(
            CultureInfo.InvariantCulture,
            "WowUI Skwasm ({0}) | {1} | Theme: {2} ({3}) | Builds: {4} | Overlay: {5} | Font: {6} | Frames: {7} ({8:F2}ms)",
            mode,
            bp,
            themeName,
            dirLabel,
            builds,
            inspector,
            fontLoaded ? "CascadiaCode" : "Default",
            host.SkiaBackend.SubmittedFrames,
            host.SkiaBackend.LastRasterMs);
        if (OperatingSystem.IsBrowser())
        {
            WasmBrowserJsHost.SetHostStatusText(status);
        }
    }

    [System.Runtime.Versioning.SupportedOSPlatform("browser")]
    void ScheduleFrame()
    {
        if (rafPending) return;
        rafPending = true;
        _ = host.PlatformHost.RequestAnimationFrame(ts =>
        {
            _ = ts;
            rafPending = false;
            _ = host.RenderFrameWithLiveTelemetry();
            PublishStatus();
        });
    }

    host.RenderRequested += ScheduleFrame;

    // Load bundled SIL OFL web font into SkiaSharp WASM so all UI text renders crisply without OS fonts.
    try
    {
        fontLoaded = await host.PlatformHost.FontLoader
            .LoadFontFromUrlAsync("Segoe UI", "./fonts/CascadiaCode.ttf")
            .ConfigureAwait(false);
    }
    catch (Exception ex)
    {
        Console.Error.WriteLine($"[WowUI.Demo.Browser] Font fetch failed: {ex.Message}");
    }

    _ = host.RenderFrameWithLiveTelemetry();
    PublishStatus();

    // Keep ResponsiveWorkspaceHost rooted for the lifetime of the browser tab; dotnet.runMain() keeps the runtime alive for [JSExport] callbacks.
    BrowserLiveRoot.ActiveHost = host;
    return 0;
}

internal static class BrowserLiveRoot
{
    internal static ResponsiveWorkspaceHost? ActiveHost { get; set; }
}
#endif
