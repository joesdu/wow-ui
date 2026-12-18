using System.Globalization;
using System.Text.Json;

namespace WowUI.PreviewHost;

/// <summary>
/// Entry point for <c>wowui-preview-host</c>:
/// <list type="bullet">
///   <item><c>--stdio</c>: JSON-RPC 2.0 interactive preview host shared by VS Code and Visual Studio VSIX.</item>
///   <item><c>--snapshot &lt;file.wowui&gt; --out &lt;out.png&gt; [--theme light|dark|compact|dark-compact] [--primary #hex] [--width N] [--height N] [--mode auto|live|static] [--scenario id] [--build]</c>: deterministic one-shot PNG export.</item>
/// </list>
/// </summary>
public static class Program
{
    public static async Task<int> Main(string[] args)
    {
        if (args.Length == 0 || Array.Exists(args, static a => string.Equals(a, "--stdio", StringComparison.OrdinalIgnoreCase)))
        {
            using var stdin = Console.OpenStandardInput();
            using var stdout = Console.OpenStandardOutput();
            return await PreviewStdioServer.RunAsync(stdin, stdout).ConfigureAwait(false);
        }

        var snapshotIdx = Array.FindIndex(args, static a => string.Equals(a, "--snapshot", StringComparison.OrdinalIgnoreCase));
        if (snapshotIdx >= 0 && snapshotIdx + 1 < args.Length)
        {
            return await RunSnapshotCliAsync(args, args[snapshotIdx + 1]).ConfigureAwait(false);
        }

        Console.Error.WriteLine("Usage: wowui-preview-host --stdio | --snapshot <file.wowui> --out <out.png> [--theme light|dark|compact|dark-compact] [--width 960] [--height 640] [--mode auto|live|static] [--build]");
        return 2;
    }

    private static async Task<int> RunSnapshotCliAsync(string[] args, string filePath)
    {
        var outPath = GetArgValue(args, "--out");
        var theme = GetArgValue(args, "--theme") ?? "light";
        var primary = GetArgValue(args, "--primary");
        var mode = GetArgValue(args, "--mode") ?? "auto";
        var scenario = GetArgValue(args, "--scenario");
        var forceBuild = Array.Exists(args, static a => string.Equals(a, "--build", StringComparison.OrdinalIgnoreCase));
        var width = int.TryParse(GetArgValue(args, "--width"), NumberStyles.Integer, CultureInfo.InvariantCulture, out var w) ? w : 960;
        var height = int.TryParse(GetArgValue(args, "--height"), NumberStyles.Integer, CultureInfo.InvariantCulture, out var h) ? h : 640;
        var scale = float.TryParse(GetArgValue(args, "--scale"), NumberStyles.Float, CultureInfo.InvariantCulture, out var s) ? s : 1f;

        if (!File.Exists(filePath))
        {
            Console.Error.WriteLine($"Snapshot source file not found: {filePath}");
            return 1;
        }

        using var manager = new PreviewSessionManager();
        var options = new PreviewOptions(
            Theme: theme,
            PrimaryColor: primary,
            Width: width,
            Height: height,
            Scale: scale,
            ScenarioId: scenario,
            Mode: mode);

        var frame = await manager.OpenAsync(
            new PreviewOpenParams("snapshot", Path.GetFullPath(filePath), Options: options),
            allowBackgroundBuild: false).ConfigureAwait(false);

        if ((forceBuild || string.Equals(frame.Mode, "static-ast", StringComparison.Ordinal)) &&
            !string.Equals(mode, "static", StringComparison.OrdinalIgnoreCase))
        {
            var rebuilt = await manager.RebuildAsync(new PreviewRebuildParams("snapshot", ForceRebuild: true)).ConfigureAwait(false);
            if (rebuilt is not null)
            {
                frame = rebuilt;
            }
        }

        if (!string.IsNullOrWhiteSpace(outPath))
        {
            var bytes = Convert.FromBase64String(frame.PngBase64);
            var fullOut = Path.GetFullPath(outPath);
            var dir = Path.GetDirectoryName(fullOut);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            await File.WriteAllBytesAsync(fullOut, bytes).ConfigureAwait(false);
        }

        var summary = JsonSerializer.Serialize(
            frame with { PngBase64 = $"<{frame.PngBase64.Length} base64 chars>" },
            PreviewJsonContext.Default.PreviewFrameNotification);
        Console.WriteLine(summary);
        return 0;
    }

    private static string? GetArgValue(string[] args, string flag)
    {
        for (var i = 0; i < args.Length - 1; i++)
        {
            if (string.Equals(args[i], flag, StringComparison.OrdinalIgnoreCase))
            {
                return args[i + 1];
            }
        }
        return null;
    }
}
