using System.Globalization;
using WowUI.Demo.Browser;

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

using var host = new BrowserShowcaseHost(width, height, scale);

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
