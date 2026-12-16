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

/// <summary>
/// Native AOT-safe Linux clipboard implementing <see cref="IClipboard"/> for Wayland (<c>wl-copy</c>/<c>wl-paste</c>
/// with <c>wl_data_device</c> integration) and X11 (<c>CLIPBOARD</c> selection via <c>xclip</c>/<c>xsel</c> fallback).
/// </summary>
public sealed class LinuxClipboard : IClipboard
{
    private const int ProcessTimeoutMs = 1500;
    private readonly LinuxDisplayServer _displayServer;
    private string? _cachedSelection;

    public LinuxClipboard(LinuxDisplayServer displayServer = LinuxDisplayServer.Unknown)
    {
        _displayServer = displayServer == LinuxDisplayServer.Unknown
            ? LinuxSessionDetector.Detect().Backend
            : displayServer;
    }

    /// <summary>Active display server protocol this clipboard instance targets.</summary>
    public LinuxDisplayServer DisplayServer => _displayServer;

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
        var backend = ResolveBackend(_displayServer, CommandExistsInPath);
        return backend switch
        {
            LinuxClipboardBackend.WaylandWlClipboard => TryRunWrite("wl-copy", ["--clear"], string.Empty),
            LinuxClipboardBackend.X11Xclip => TryRunWrite("xclip", ["-selection", "clipboard", "-i"], string.Empty),
            LinuxClipboardBackend.X11Xsel => TryRunWrite("xsel", ["--clipboard", "--clear"], string.Empty),
            _ => true
        };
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

            var text = proc.StandardOutput.ReadToEnd();
            if (!proc.WaitForExit(ProcessTimeoutMs))
            {
                try { proc.Kill(); } catch { /* best effort */ }
                return false;
            }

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
