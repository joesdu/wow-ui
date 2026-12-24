using System.Diagnostics;
using System.Text;
using WowUI.Platform.Abstractions;

namespace WowUI.Platform.Desktop.Linux;

/// <summary>Resolved Linux system clipboard backend tool for Wayland (<c>wl-clipboard</c>) or X11 (<c>xclip</c>/<c>xsel</c>).</summary>
public enum LinuxClipboardBackend : byte
{
    None = 0,
    WaylandWlClipboard = 1,
    X11Xclip = 2,
    X11Xsel = 3
}

/// <summary>Resolved external clipboard CLI invocation descriptor (unit-testable on any OS).</summary>
public readonly record struct LinuxClipboardCommand(string FileName, string[] Arguments);

/// <summary>
/// Native AOT-safe Linux clipboard implementing <see cref="IClipboard"/> for Wayland (<c>wl-copy</c>/<c>wl-paste</c>
/// with <c>wl_data_device</c> integration) and X11 (<c>CLIPBOARD</c> selection via <c>xclip</c>/<c>xsel</c> fallback),
/// including binary image read/write for Wayland (<c>wl-clipboard</c>) and X11 (<c>xclip</c>).
/// </summary>
public sealed class LinuxClipboard : IClipboard
{
    private const int ProcessTimeoutMs = 1500;
    private const int MaxClipboardReadBytes = 64 * 1024 * 1024; // 64 MiB safety cap for binary pipes

    private readonly LinuxDisplayServer _displayServer;
    private string? _cachedSelection;
    private ClipboardImage? _cachedImage;

    public LinuxClipboard(LinuxDisplayServer displayServer = LinuxDisplayServer.Unknown)
    {
        _displayServer = displayServer == LinuxDisplayServer.Unknown
            ? LinuxSessionDetector.Detect().Backend
            : displayServer;
    }

    /// <summary>Active display server protocol this clipboard instance targets.</summary>
    public LinuxDisplayServer DisplayServer => _displayServer;

    /// <inheritdoc />
    public bool IsImageSupported
        => OperatingSystem.IsLinux() && SupportsImage(ResolveBackend(_displayServer, CommandExistsInPath));

    /// <summary>Returns <see langword="true"/> when <paramref name="backend"/> supports binary image MIME targets.</summary>
    public static bool SupportsImage(LinuxClipboardBackend backend)
        => backend is LinuxClipboardBackend.WaylandWlClipboard or LinuxClipboardBackend.X11Xclip;

    /// <summary>
    /// Selects the preferred clipboard integration helper for <paramref name="displayServer"/>
    /// based on available command-line tools (unit-testable on any OS).
    /// </summary>
    public static LinuxClipboardBackend ResolveBackend(
        LinuxDisplayServer displayServer,
        Func<string, bool> commandExists)
    {
        ArgumentNullException.ThrowIfNull(commandExists);

        if (displayServer == LinuxDisplayServer.Wayland)
        {
            if (commandExists("wl-copy") && commandExists("wl-paste"))
            {
                return LinuxClipboardBackend.WaylandWlClipboard;
            }
            if (commandExists("xclip")) return LinuxClipboardBackend.X11Xclip;
            if (commandExists("xsel")) return LinuxClipboardBackend.X11Xsel;
            return LinuxClipboardBackend.None;
        }

        if (commandExists("xclip")) return LinuxClipboardBackend.X11Xclip;
        if (commandExists("xsel")) return LinuxClipboardBackend.X11Xsel;
        if (commandExists("wl-copy") && commandExists("wl-paste"))
        {
            return LinuxClipboardBackend.WaylandWlClipboard;
        }

        return LinuxClipboardBackend.None;
    }

    /// <summary>Builds the CLI command used to list offered clipboard MIME types/targets (unit-testable on any OS).</summary>
    public static bool TryBuildListTypesCommand(LinuxClipboardBackend backend, out LinuxClipboardCommand command)
    {
        switch (backend)
        {
            case LinuxClipboardBackend.WaylandWlClipboard:
                command = new LinuxClipboardCommand("wl-paste", ["--list-types"]);
                return true;

            case LinuxClipboardBackend.X11Xclip:
                command = new LinuxClipboardCommand("xclip", ["-selection", "clipboard", "-t", "TARGETS", "-o"]);
                return true;

            default:
                command = default;
                return false;
        }
    }

    /// <summary>Builds the CLI command used to read raw binary image bytes for <paramref name="mimeType"/> (unit-testable on any OS).</summary>
    public static bool TryBuildReadImageCommand(LinuxClipboardBackend backend, string mimeType, out LinuxClipboardCommand command)
    {
        if (string.IsNullOrWhiteSpace(mimeType))
        {
            command = default;
            return false;
        }

        var normalized = mimeType.Trim();
        switch (backend)
        {
            case LinuxClipboardBackend.WaylandWlClipboard:
                command = new LinuxClipboardCommand("wl-paste", ["--no-newline", "--type", normalized]);
                return true;

            case LinuxClipboardBackend.X11Xclip:
                command = new LinuxClipboardCommand("xclip", ["-selection", "clipboard", "-t", normalized, "-o"]);
                return true;

            default:
                command = default;
                return false;
        }
    }

    /// <summary>Builds the CLI command used to write raw binary image bytes for <paramref name="mimeType"/> (unit-testable on any OS).</summary>
    public static bool TryBuildWriteImageCommand(LinuxClipboardBackend backend, string mimeType, out LinuxClipboardCommand command)
    {
        if (string.IsNullOrWhiteSpace(mimeType))
        {
            command = default;
            return false;
        }

        var normalized = mimeType.Trim();
        switch (backend)
        {
            case LinuxClipboardBackend.WaylandWlClipboard:
                command = new LinuxClipboardCommand("wl-copy", ["--type", normalized]);
                return true;

            case LinuxClipboardBackend.X11Xclip:
                command = new LinuxClipboardCommand("xclip", ["-selection", "clipboard", "-t", normalized, "-i"]);
                return true;

            default:
                command = default;
                return false;
        }
    }

    /// <summary>Parses newline-delimited MIME types emitted by <c>wl-paste --list-types</c> or <c>xclip -t TARGETS -o</c>.</summary>
    public static IReadOnlyList<string> ParseOfferedMimeTypes(string? rawOutput)
    {
        if (string.IsNullOrWhiteSpace(rawOutput))
        {
            return Array.Empty<string>();
        }

        var result = new List<string>(8);
        var span = rawOutput.AsSpan();
        var start = 0;
        while (start < span.Length)
        {
            var nl = span[start..].IndexOfAny('\r', '\n');
            ReadOnlySpan<char> line;
            if (nl < 0)
            {
                line = span[start..];
                start = span.Length;
            }
            else
            {
                line = span.Slice(start, nl);
                start += nl + 1;
            }

            line = line.Trim();
            if (!line.IsEmpty)
            {
                result.Add(line.ToString());
            }
        }

        return result;
    }

    /// <summary>
    /// Selects the highest-priority supported image MIME target offered by the clipboard
    /// (<c>image/png</c> preferred, then <c>image/bmp</c> / <c>image/x-bmp</c> / <c>image/x-MS-bmp</c>),
    /// preserving the exact offered target casing for X11 atoms.
    /// </summary>
    public static string? SelectPreferredImageMimeTarget(string? offeredTypesOutput)
    {
        var offered = ParseOfferedMimeTypes(offeredTypesOutput);
        if (offered.Count == 0)
        {
            return null;
        }

        string? bmpFallback = null;
        string? xBmpFallback = null;
        string? xMsBmpFallback = null;

        for (var i = 0; i < offered.Count; i++)
        {
            var target = offered[i];
            if (target.Equals("image/png", StringComparison.OrdinalIgnoreCase))
            {
                return target;
            }
            if (bmpFallback is null && target.Equals("image/bmp", StringComparison.OrdinalIgnoreCase))
            {
                bmpFallback = target;
            }
            else if (xBmpFallback is null && target.Equals("image/x-bmp", StringComparison.OrdinalIgnoreCase))
            {
                xBmpFallback = target;
            }
            else if (xMsBmpFallback is null && target.Equals("image/x-MS-bmp", StringComparison.OrdinalIgnoreCase))
            {
                xMsBmpFallback = target;
            }
        }

        return bmpFallback ?? xBmpFallback ?? xMsBmpFallback;
    }

    /// <summary>
    /// Classifies a non-zero exit from <c>wl-paste --list-types</c> or <c>xclip -t TARGETS -o</c>:
    /// returns <see langword="true"/> when the stderr indicates an empty clipboard or unavailable target (<see cref="ClipboardImageStatus.NoImage"/>)
    /// rather than a display/session failure (<see cref="ClipboardImageStatus.Failed"/>).
    /// </summary>
    public static bool IsNoImageListTypesResult(int exitCode, string? stderr)
    {
        if (exitCode == 0)
        {
            return false;
        }

        if (string.IsNullOrWhiteSpace(stderr))
        {
            return false;
        }

        return stderr.Contains("Nothing is copied", StringComparison.OrdinalIgnoreCase)
            || stderr.Contains("No selection", StringComparison.OrdinalIgnoreCase)
            || stderr.Contains("not available", StringComparison.OrdinalIgnoreCase)
            || stderr.Contains("No suitable type", StringComparison.OrdinalIgnoreCase);
    }

    public bool TryGetText(out string text)
    {
        text = string.Empty;
        if (!OperatingSystem.IsLinux())
        {
            return false;
        }

        var backend = ResolveBackend(_displayServer, CommandExistsInPath);
        if (backend == LinuxClipboardBackend.WaylandWlClipboard
            && TryRunRead("wl-paste", ["--no-newline", "--type", "text/plain;charset=utf-8"], out text))
        {
            return true;
        }

        if (backend == LinuxClipboardBackend.X11Xclip
            && TryRunRead("xclip", ["-selection", "clipboard", "-o"], out text))
        {
            return true;
        }

        if (backend == LinuxClipboardBackend.X11Xsel
            && TryRunRead("xsel", ["--clipboard", "--output"], out text))
        {
            return true;
        }

        if (_cachedSelection is not null)
        {
            text = _cachedSelection;
            return true;
        }

        return false;
    }

    public bool SetText(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        if (!OperatingSystem.IsLinux())
        {
            return false;
        }

        _cachedSelection = text;
        _cachedImage = null;
        var backend = ResolveBackend(_displayServer, CommandExistsInPath);
        return backend switch
        {
            LinuxClipboardBackend.WaylandWlClipboard => TryRunWrite("wl-copy", ["--type", "text/plain;charset=utf-8"], text),
            LinuxClipboardBackend.X11Xclip => TryRunWrite("xclip", ["-selection", "clipboard", "-i"], text),
            LinuxClipboardBackend.X11Xsel => TryRunWrite("xsel", ["--clipboard", "--input"], text),
            _ => true
        };
    }

    public bool Clear()
    {
        if (!OperatingSystem.IsLinux())
        {
            return false;
        }

        _cachedSelection = null;
        _cachedImage = null;
        var backend = ResolveBackend(_displayServer, CommandExistsInPath);
        return backend switch
        {
            LinuxClipboardBackend.WaylandWlClipboard => TryRunWrite("wl-copy", ["--clear"], string.Empty),
            LinuxClipboardBackend.X11Xclip => TryRunWrite("xclip", ["-selection", "clipboard", "-i"], string.Empty),
            LinuxClipboardBackend.X11Xsel => TryRunWrite("xsel", ["--clipboard", "--clear"], string.Empty),
            _ => true
        };
    }

    public async ValueTask<string?> GetTextAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!OperatingSystem.IsLinux()) return null;

        var backend = ResolveBackend(_displayServer, CommandExistsInPath);
        var (ok, text) = backend switch
        {
            LinuxClipboardBackend.WaylandWlClipboard => await TryRunReadAsync("wl-paste", ["--no-newline", "--type", "text/plain;charset=utf-8"], cancellationToken).ConfigureAwait(false),
            LinuxClipboardBackend.X11Xclip => await TryRunReadAsync("xclip", ["-selection", "clipboard", "-o"], cancellationToken).ConfigureAwait(false),
            LinuxClipboardBackend.X11Xsel => await TryRunReadAsync("xsel", ["--clipboard", "--output"], cancellationToken).ConfigureAwait(false),
            _ => (false, string.Empty)
        };
        return ok ? text : _cachedSelection;
    }

    public async ValueTask<bool> SetTextAsync(string text, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(text);
        cancellationToken.ThrowIfCancellationRequested();
        if (!OperatingSystem.IsLinux()) return false;

        _cachedSelection = text;
        _cachedImage = null;
        var backend = ResolveBackend(_displayServer, CommandExistsInPath);
        return backend switch
        {
            LinuxClipboardBackend.WaylandWlClipboard => await TryRunWriteAsync("wl-copy", ["--type", "text/plain;charset=utf-8"], text, cancellationToken).ConfigureAwait(false),
            LinuxClipboardBackend.X11Xclip => await TryRunWriteAsync("xclip", ["-selection", "clipboard", "-i"], text, cancellationToken).ConfigureAwait(false),
            LinuxClipboardBackend.X11Xsel => await TryRunWriteAsync("xsel", ["--clipboard", "--input"], text, cancellationToken).ConfigureAwait(false),
            _ => true
        };
    }

    public async ValueTask<bool> ClearAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!OperatingSystem.IsLinux()) return false;

        _cachedSelection = null;
        _cachedImage = null;
        var backend = ResolveBackend(_displayServer, CommandExistsInPath);
        return backend switch
        {
            LinuxClipboardBackend.WaylandWlClipboard => await TryRunWriteAsync("wl-copy", ["--clear"], string.Empty, cancellationToken).ConfigureAwait(false),
            LinuxClipboardBackend.X11Xclip => await TryRunWriteAsync("xclip", ["-selection", "clipboard", "-i"], string.Empty, cancellationToken).ConfigureAwait(false),
            LinuxClipboardBackend.X11Xsel => await TryRunWriteAsync("xsel", ["--clipboard", "--clear"], string.Empty, cancellationToken).ConfigureAwait(false),
            _ => true
        };
    }

    /// <inheritdoc />
    public async ValueTask<bool> HasImageAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!OperatingSystem.IsLinux())
        {
            return false;
        }

        var backend = ResolveBackend(_displayServer, CommandExistsInPath);
        if (!TryBuildListTypesCommand(backend, out var listCmd))
        {
            return false;
        }

        var probe = await TryRunReadTextWithDetailAsync(listCmd.FileName, listCmd.Arguments, cancellationToken).ConfigureAwait(false);
        if (probe.Cancelled)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return false;
        }

        return probe.ExitCode == 0 && SelectPreferredImageMimeTarget(probe.Stdout) is not null;
    }

    /// <inheritdoc />
    public async ValueTask<ClipboardImageReadResult> GetImageAsync(CancellationToken cancellationToken = default)
    {
        if (cancellationToken.IsCancellationRequested)
        {
            return ClipboardImageReadResult.Cancelled();
        }

        if (!OperatingSystem.IsLinux())
        {
            return ClipboardImageReadResult.Unsupported("Linux clipboard requires Linux.");
        }

        var backend = ResolveBackend(_displayServer, CommandExistsInPath);
        if (!TryBuildListTypesCommand(backend, out var listCmd))
        {
            var reason = backend == LinuxClipboardBackend.X11Xsel
                ? "xsel does not support binary image MIME clipboard targets; install xclip or wl-clipboard."
                : "No Linux image clipboard tool (wl-clipboard or xclip) was found in PATH.";
            return ClipboardImageReadResult.Unsupported(reason);
        }

        var listResult = await TryRunReadTextWithDetailAsync(listCmd.FileName, listCmd.Arguments, cancellationToken).ConfigureAwait(false);
        if (listResult.Cancelled)
        {
            return ClipboardImageReadResult.Cancelled();
        }

        if (listResult.ExitCode != 0)
        {
            if (IsNoImageListTypesResult(listResult.ExitCode, listResult.Stderr))
            {
                return ClipboardImageReadResult.NoImage();
            }

            return ClipboardImageReadResult.Failed(
                string.IsNullOrWhiteSpace(listResult.Stderr)
                    ? $"{listCmd.FileName} failed to query clipboard MIME targets (exit code {listResult.ExitCode})."
                    : listResult.Stderr.Trim());
        }

        var selectedMime = SelectPreferredImageMimeTarget(listResult.Stdout);
        if (selectedMime is null)
        {
            return ClipboardImageReadResult.NoImage();
        }

        if (!TryBuildReadImageCommand(backend, selectedMime, out var readCmd))
        {
            return ClipboardImageReadResult.Unsupported("Selected Linux clipboard backend does not support binary image reading.");
        }

        var readResult = await TryRunReadBytesAsync(readCmd.FileName, readCmd.Arguments, cancellationToken).ConfigureAwait(false);
        if (readResult.Cancelled)
        {
            return ClipboardImageReadResult.Cancelled();
        }

        if (!readResult.Ok || readResult.Bytes.Length == 0)
        {
            return ClipboardImageReadResult.Failed(
                string.IsNullOrWhiteSpace(readResult.Error)
                    ? $"{readCmd.FileName} failed to read '{selectedMime}' clipboard payload."
                    : readResult.Error);
        }

        if (selectedMime.Equals("image/png", StringComparison.OrdinalIgnoreCase))
        {
            if (ClipboardPngCodec.TryValidatePngHeader(readResult.Bytes, out var pngW, out var pngH))
            {
                var trimmed = ClipboardPngCodec.TrimTrailingBytesAfterIend(readResult.Bytes);
                return ClipboardImageReadResult.Ok(
                    ClipboardImage.FromOwned(trimmed, ClipboardImageFormat.Png, pngW, pngH, "image/png"));
            }

            return ClipboardImageReadResult.Failed("Clipboard returned invalid PNG bytes.");
        }

        // BMP fallback (image/bmp, image/x-bmp, image/x-MS-bmp) -> normalize to PNG.
        if (Win32DibCodec.TryDecodeBmpToPng(readResult.Bytes, out var convertedPng, out var bmpW, out var bmpH))
        {
            return ClipboardImageReadResult.Ok(
                ClipboardImage.FromOwned(convertedPng, ClipboardImageFormat.Png, bmpW, bmpH, "image/png"));
        }

        return ClipboardImageReadResult.Failed($"Failed to decode '{selectedMime}' clipboard payload.");
    }

    /// <inheritdoc />
    public async ValueTask<ClipboardImageWriteResult> SetImageAsync(ClipboardImage image, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(image);
        if (cancellationToken.IsCancellationRequested)
        {
            return ClipboardImageWriteResult.Cancelled();
        }

        if (!OperatingSystem.IsLinux())
        {
            return ClipboardImageWriteResult.Unsupported("Linux clipboard requires Linux.");
        }

        var backend = ResolveBackend(_displayServer, CommandExistsInPath);
        if (!TryBuildWriteImageCommand(backend, "image/png", out var writeCmd))
        {
            var reason = backend == LinuxClipboardBackend.X11Xsel
                ? "xsel does not support binary image MIME clipboard targets; install xclip or wl-clipboard."
                : "No Linux image clipboard tool (wl-clipboard or xclip) was found in PATH.";
            return ClipboardImageWriteResult.Unsupported(reason);
        }

        if (!ClipboardPngCodec.TryEnsurePngBytes(image, out var pngBytes, out var w, out var h, out var codecError))
        {
            return ClipboardImageWriteResult.Failed(codecError);
        }

        if (cancellationToken.IsCancellationRequested)
        {
            return ClipboardImageWriteResult.Cancelled();
        }

        // Clear cached text mutually before writing an image so stale text never leaks back.
        _cachedSelection = null;

        var writeResult = await TryRunWriteBytesAsync(writeCmd.FileName, writeCmd.Arguments, pngBytes, cancellationToken).ConfigureAwait(false);
        if (writeResult.Cancelled)
        {
            return ClipboardImageWriteResult.Cancelled();
        }

        if (!writeResult.Ok)
        {
            return ClipboardImageWriteResult.Failed(
                string.IsNullOrWhiteSpace(writeResult.Error)
                    ? $"{writeCmd.FileName} failed to write 'image/png' to the clipboard."
                    : writeResult.Error);
        }

        _cachedImage = ClipboardImage.FromOwned(pngBytes, ClipboardImageFormat.Png, w, h, "image/png");
        return ClipboardImageWriteResult.Ok();
    }

    /// <summary>Cached image from the most recent successful <see cref="SetImageAsync"/> (cleared on text write/clear).</summary>
    internal ClipboardImage? CachedImage => _cachedImage;

    private static async Task<(bool Ok, string Output)> TryRunReadAsync(string fileName, string[] args, CancellationToken cancellationToken)
    {
        var result = await TryRunReadTextWithDetailAsync(fileName, args, cancellationToken).ConfigureAwait(false);
        return result.ExitCode == 0 && !result.Cancelled ? (true, result.Stdout) : (false, string.Empty);
    }

    private static async Task<(int ExitCode, string Stdout, string Stderr, bool Cancelled)> TryRunReadTextWithDetailAsync(
        string fileName,
        string[] args,
        CancellationToken cancellationToken)
    {
        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = fileName,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true,
                StandardOutputEncoding = Encoding.UTF8,
                StandardErrorEncoding = Encoding.UTF8
            };
            for (var i = 0; i < args.Length; i++) psi.ArgumentList.Add(args[i]);

            using var proc = Process.Start(psi);
            if (proc is null) return (-1, string.Empty, $"Failed to start {fileName}.", false);

            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeoutCts.CancelAfter(ProcessTimeoutMs);
            var stdoutTask = proc.StandardOutput.ReadToEndAsync(timeoutCts.Token);
            var stderrTask = proc.StandardError.ReadToEndAsync(timeoutCts.Token);
            try
            {
                await proc.WaitForExitAsync(timeoutCts.Token).ConfigureAwait(false);
                var stdout = await stdoutTask.ConfigureAwait(false);
                var stderr = await stderrTask.ConfigureAwait(false);
                return (proc.ExitCode, stdout, stderr, false);
            }
            catch (OperationCanceledException)
            {
                try { proc.Kill(); } catch { /* best effort */ }
                return (-1, string.Empty, cancellationToken.IsCancellationRequested ? "Cancelled." : $"{fileName} timed out.", cancellationToken.IsCancellationRequested);
            }
            catch (Exception ex)
            {
                try { proc.Kill(); } catch { /* best effort */ }
                return (-1, string.Empty, ex.Message, false);
            }
        }
        catch (Exception ex)
        {
            return (-1, string.Empty, ex.Message, false);
        }
    }

    private static async Task<(bool Ok, byte[] Bytes, string? Error, bool Cancelled)> TryRunReadBytesAsync(
        string fileName,
        string[] args,
        CancellationToken cancellationToken)
    {
        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = fileName,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true
            };
            for (var i = 0; i < args.Length; i++) psi.ArgumentList.Add(args[i]);

            using var proc = Process.Start(psi);
            if (proc is null) return (false, Array.Empty<byte>(), $"Failed to start {fileName}.", false);

            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeoutCts.CancelAfter(ProcessTimeoutMs);
            var stderrTask = proc.StandardError.ReadToEndAsync(timeoutCts.Token);
            using var ms = new MemoryStream(4096);
            try
            {
                var buffer = new byte[16384];
                var baseStream = proc.StandardOutput.BaseStream;
                while (true)
                {
                    var read = await baseStream.ReadAsync(buffer.AsMemory(), timeoutCts.Token).ConfigureAwait(false);
                    if (read == 0) break;
                    if (ms.Length + read > MaxClipboardReadBytes)
                    {
                        try { proc.Kill(); } catch { /* best effort */ }
                        return (false, Array.Empty<byte>(), "Clipboard image payload exceeded maximum allowed size.", false);
                    }
                    ms.Write(buffer, 0, read);
                }

                await proc.WaitForExitAsync(timeoutCts.Token).ConfigureAwait(false);
                var stderr = await stderrTask.ConfigureAwait(false);
                if (proc.ExitCode != 0)
                {
                    return (false, Array.Empty<byte>(), string.IsNullOrWhiteSpace(stderr) ? $"{fileName} exited with code {proc.ExitCode}." : stderr.Trim(), false);
                }

                return (true, ms.ToArray(), null, false);
            }
            catch (OperationCanceledException)
            {
                try { proc.Kill(); } catch { /* best effort */ }
                var cancelled = cancellationToken.IsCancellationRequested;
                return (false, Array.Empty<byte>(), cancelled ? null : $"{fileName} timed out.", cancelled);
            }
            catch (Exception ex)
            {
                try { proc.Kill(); } catch { /* best effort */ }
                return (false, Array.Empty<byte>(), ex.Message, false);
            }
        }
        catch (Exception ex)
        {
            return (false, Array.Empty<byte>(), ex.Message, false);
        }
    }

    private static async Task<(bool Ok, string? Error, bool Cancelled)> TryRunWriteBytesAsync(
        string fileName,
        string[] args,
        byte[] payload,
        CancellationToken cancellationToken)
    {
        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = fileName,
                RedirectStandardInput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true
            };
            for (var i = 0; i < args.Length; i++) psi.ArgumentList.Add(args[i]);

            using var proc = Process.Start(psi);
            if (proc is null) return (false, $"Failed to start {fileName}.", false);

            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeoutCts.CancelAfter(ProcessTimeoutMs);
            try
            {
                if (payload.Length > 0)
                {
                    await proc.StandardInput.BaseStream.WriteAsync(payload.AsMemory(), timeoutCts.Token).ConfigureAwait(false);
                    await proc.StandardInput.BaseStream.FlushAsync(timeoutCts.Token).ConfigureAwait(false);
                }
                proc.StandardInput.Close();
                await proc.WaitForExitAsync(timeoutCts.Token).ConfigureAwait(false);
                if (proc.ExitCode == 0)
                {
                    // Do not read stderr to EOF on success: xclip/wl-copy fork a background selection holder that inherits descriptors.
                    return (true, null, false);
                }

                string? err = null;
                try
                {
                    using var errCts = new CancellationTokenSource(100);
                    err = (await proc.StandardError.ReadToEndAsync(errCts.Token).ConfigureAwait(false)).Trim();
                }
                catch
                {
                    // Best-effort stderr diagnostic only.
                }

                return (false, string.IsNullOrEmpty(err) ? $"{fileName} exited with code {proc.ExitCode}." : err, false);
            }
            catch (OperationCanceledException)
            {
                try { proc.Kill(); } catch { /* best effort */ }
                var cancelled = cancellationToken.IsCancellationRequested;
                return (false, cancelled ? null : $"{fileName} timed out.", cancelled);
            }
            catch (Exception ex)
            {
                try { proc.Kill(); } catch { /* best effort */ }
                return (false, ex.Message, false);
            }
        }
        catch (Exception ex)
        {
            return (false, ex.Message, false);
        }
    }

    private static async Task<bool> TryRunWriteAsync(string fileName, string[] args, string input, CancellationToken cancellationToken)
    {
        var bytes = input.Length > 0 ? Encoding.UTF8.GetBytes(input) : Array.Empty<byte>();
        var result = await TryRunWriteBytesAsync(fileName, args, bytes, cancellationToken).ConfigureAwait(false);
        return result.Ok;
    }

    private static bool CommandExistsInPath(string toolName)
    {
        var pathEnv = Environment.GetEnvironmentVariable("PATH");
        if (string.IsNullOrEmpty(pathEnv)) return false;

        var start = 0;
        while (start <= pathEnv.Length)
        {
            var sep = pathEnv.IndexOf(Path.PathSeparator, start);
            var dir = sep < 0 ? pathEnv[start..] : pathEnv[start..sep];
            start = sep < 0 ? pathEnv.Length + 1 : sep + 1;
            if (string.IsNullOrEmpty(dir)) continue;

            var candidate = Path.Combine(dir, toolName);
            if (File.Exists(candidate))
            {
                return true;
            }
        }

        return false;
    }

    private static bool TryRunRead(string fileName, string[] args, out string output)
    {
        output = string.Empty;
        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = fileName,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true,
                StandardOutputEncoding = Encoding.UTF8
            };
            for (var i = 0; i < args.Length; i++)
            {
                psi.ArgumentList.Add(args[i]);
            }

            using var proc = Process.Start(psi);
            if (proc is null) return false;

            // Drain stdout & stderr concurrently while bounding wait time so unresponsive clipboard owners cannot hang UI.
            var stdoutTask = proc.StandardOutput.ReadToEndAsync();
            var stderrTask = proc.StandardError.ReadToEndAsync();
            if (!proc.WaitForExit(ProcessTimeoutMs))
            {
                try { proc.Kill(); } catch { /* best effort */ }
                return false;
            }

            var text = stdoutTask.Wait(250) ? stdoutTask.Result : string.Empty;
            _ = stderrTask.Wait(100);
            if (proc.ExitCode != 0) return false;
            output = text;
            return true;
        }
        catch
        {
            return false;
        }
    }

    private static bool TryRunWrite(string fileName, string[] args, string input)
    {
        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = fileName,
                RedirectStandardInput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true,
                StandardInputEncoding = Encoding.UTF8
            };
            for (var i = 0; i < args.Length; i++)
            {
                psi.ArgumentList.Add(args[i]);
            }

            using var proc = Process.Start(psi);
            if (proc is null) return false;

            if (input.Length > 0)
            {
                proc.StandardInput.Write(input);
            }
            proc.StandardInput.Close();

            if (!proc.WaitForExit(ProcessTimeoutMs))
            {
                try { proc.Kill(); } catch { /* best effort */ }
                return false;
            }

            return proc.ExitCode == 0;
        }
        catch
        {
            return false;
        }
    }
}
