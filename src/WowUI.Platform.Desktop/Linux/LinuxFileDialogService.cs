using System.Diagnostics;
using System.Runtime.Versioning;
using WowUI.Platform.Abstractions;

namespace WowUI.Platform.Desktop.Linux;

/// <summary>
/// Pure Native AOT Linux file and folder dialog service targeting <c>xdg-desktop-portal</c> (via <c>zenity</c> /
/// <c>kdialog</c> / portal CLI helpers with strict <see cref="ProcessStartInfo.ArgumentList"/> escaping — zero shell
/// interpolation and zero extra native shared library link dependencies).
/// </summary>
public sealed class LinuxFileDialogService : IFileDialogService
{
    /// <inheritdoc />
    public bool IsSupported => OperatingSystem.IsLinux();

    /// <inheritdoc />
    public async ValueTask<IReadOnlyList<SelectedFileInfo>> ShowOpenFileDialogAsync(
        OpenFileDialogOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!OperatingSystem.IsLinux())
        {
            return Array.Empty<SelectedFileInfo>();
        }

        var opts = options ?? new OpenFileDialogOptions();
        var lines = await InvokeDesktopChooserAsync(
            BuildZenityOpenArgs(opts.Title, opts.InitialDirectory, opts.AllowMultiple, pickFolders: false, opts.Filters),
            BuildKdialogOpenArgs(opts.Title, opts.InitialDirectory, opts.AllowMultiple, pickFolders: false, opts.Filters),
            cancellationToken).ConfigureAwait(false);

        if (lines.Count == 0) return Array.Empty<SelectedFileInfo>();
        var list = new List<SelectedFileInfo>(lines.Count);
        for (var i = 0; i < lines.Count; i++)
        {
            var path = NormalizePortalOrLocalPath(lines[i]);
            if (!string.IsNullOrEmpty(path))
            {
                list.Add(SelectedFileInfo.FromLocalPath(path));
            }
        }
        return list;
    }

    /// <inheritdoc />
    public async ValueTask<SelectedFileInfo?> ShowSaveFileDialogAsync(
        SaveFileDialogOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!OperatingSystem.IsLinux())
        {
            return null;
        }

        var opts = options ?? new SaveFileDialogOptions();
        var lines = await InvokeDesktopChooserAsync(
            BuildZenitySaveArgs(opts),
            BuildKdialogSaveArgs(opts),
            cancellationToken).ConfigureAwait(false);

        if (lines.Count == 0) return null;
        var path = NormalizePortalOrLocalPath(lines[0]);
        return string.IsNullOrEmpty(path) ? null : SelectedFileInfo.FromLocalPath(path);
    }

    /// <inheritdoc />
    public async ValueTask<IReadOnlyList<string>> ShowOpenFolderDialogAsync(
        OpenFolderDialogOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!OperatingSystem.IsLinux())
        {
            return Array.Empty<string>();
        }

        var opts = options ?? new OpenFolderDialogOptions();
        var lines = await InvokeDesktopChooserAsync(
            BuildZenityOpenArgs(opts.Title, opts.InitialDirectory, opts.AllowMultiple, pickFolders: true, Array.Empty<FileDialogFilter>()),
            BuildKdialogOpenArgs(opts.Title, opts.InitialDirectory, opts.AllowMultiple, pickFolders: true, Array.Empty<FileDialogFilter>()),
            cancellationToken).ConfigureAwait(false);

        if (lines.Count == 0) return Array.Empty<string>();
        var result = new List<string>(lines.Count);
        for (var i = 0; i < lines.Count; i++)
        {
            var path = NormalizePortalOrLocalPath(lines[i]);
            if (!string.IsNullOrEmpty(path)) result.Add(path);
        }
        return result;
    }

    /// <summary>Constructs safe <c>zenity</c> argument list without shell interpolation.</summary>
    public static IReadOnlyList<string> BuildZenityOpenArgs(
        string? title,
        string? initialDir,
        bool allowMultiple,
        bool pickFolders,
        IReadOnlyList<FileDialogFilter> filters)
    {
        var args = new List<string>(10) { "--file-selection", "--separator=\n" };
        if (pickFolders) args.Add("--directory");
        if (allowMultiple) args.Add("--multiple");
        if (!string.IsNullOrWhiteSpace(title))
        {
            args.Add("--title");
            args.Add(title);
        }
        if (!string.IsNullOrWhiteSpace(initialDir))
        {
            args.Add("--filename");
            args.Add(initialDir.EndsWith('/') ? initialDir : initialDir + "/");
        }
        AppendZenityFilters(args, filters);
        return args;
    }

    /// <summary>Constructs safe <c>zenity --save</c> argument list without shell interpolation.</summary>
    public static IReadOnlyList<string> BuildZenitySaveArgs(SaveFileDialogOptions opts)
    {
        ArgumentNullException.ThrowIfNull(opts);
        var args = new List<string>(10) { "--file-selection", "--save" };
        if (opts.OverwritePrompt) args.Add("--confirm-overwrite");
        if (!string.IsNullOrWhiteSpace(opts.Title))
        {
            args.Add("--title");
            args.Add(opts.Title);
        }

        var combined = CombineInitialPath(opts.InitialDirectory, opts.SuggestedFileName);
        if (!string.IsNullOrEmpty(combined))
        {
            args.Add("--filename");
            args.Add(combined);
        }
        AppendZenityFilters(args, opts.Filters);
        return args;
    }

    /// <summary>Constructs safe <c>kdialog</c> argument list for KDE / Qt desktops.</summary>
    public static IReadOnlyList<string> BuildKdialogOpenArgs(
        string? title,
        string? initialDir,
        bool allowMultiple,
        bool pickFolders,
        IReadOnlyList<FileDialogFilter> filters)
    {
        var args = new List<string>(8);
        if (pickFolders)
        {
            args.Add("--getexistingdirectory");
        }
        else
        {
            args.Add("--getopenfilename");
            if (allowMultiple)
            {
                args.Add("--multiple");
                args.Add("--separate-output");
            }
        }

        if (!string.IsNullOrWhiteSpace(title))
        {
            args.Add("--title");
            args.Add(title);
        }

        args.Add(string.IsNullOrWhiteSpace(initialDir) ? "." : initialDir);

        if (!pickFolders && filters is { Count: > 0 })
        {
            var kFilters = new List<string>(filters.Count);
            for (var i = 0; i < filters.Count; i++)
            {
                var spec = BuildSpaceGlobList(filters[i].Extensions);
                kFilters.Add($"{filters[i].Name} ({spec})");
            }
            args.Add(string.Join(";;", kFilters));
        }

        return args;
    }

    /// <summary>Constructs safe <c>kdialog --getsavefilename</c> argument list.</summary>
    public static IReadOnlyList<string> BuildKdialogSaveArgs(SaveFileDialogOptions opts)
    {
        ArgumentNullException.ThrowIfNull(opts);
        var args = new List<string>(6) { "--getsavefilename" };
        if (!string.IsNullOrWhiteSpace(opts.Title))
        {
            args.Add("--title");
            args.Add(opts.Title);
        }

        var combined = CombineInitialPath(opts.InitialDirectory, opts.SuggestedFileName);
        args.Add(string.IsNullOrEmpty(combined) ? "." : combined);
        return args;
    }

    /// <summary>Normalizes a <c>file://</c> portal URI or plain POSIX filesystem path.</summary>
    public static string NormalizePortalOrLocalPath(string raw)
    {
        var trimmed = raw?.Trim() ?? string.Empty;
        if (trimmed.StartsWith("file://", StringComparison.OrdinalIgnoreCase)
            && Uri.TryCreate(trimmed, UriKind.Absolute, out var uri))
        {
            return uri.LocalPath;
        }
        return trimmed;
    }

    private static void AppendZenityFilters(List<string> args, IReadOnlyList<FileDialogFilter> filters)
    {
        if (filters is null || filters.Count == 0) return;
        for (var i = 0; i < filters.Count; i++)
        {
            var spec = BuildSpaceGlobList(filters[i].Extensions);
            var label = string.IsNullOrWhiteSpace(filters[i].Name) ? "Files" : filters[i].Name;
            args.Add($"--file-filter={label} | {spec}");
        }
    }

    private static string BuildSpaceGlobList(IReadOnlyList<string> extensions)
    {
        if (extensions is null || extensions.Count == 0) return "*";
        var parts = new List<string>(extensions.Count);
        for (var i = 0; i < extensions.Count; i++)
        {
            var clean = extensions[i]?.Trim().TrimStart('*', '.');
            if (!string.IsNullOrEmpty(clean)) parts.Add("*." + clean);
        }
        return parts.Count > 0 ? string.Join(' ', parts) : "*";
    }

    private static string CombineInitialPath(string? dir, string? fileName)
    {
        if (!string.IsNullOrWhiteSpace(dir) && !string.IsNullOrWhiteSpace(fileName))
        {
            return Path.Combine(dir, fileName);
        }
        if (!string.IsNullOrWhiteSpace(dir)) return dir.EndsWith('/') ? dir : dir + "/";
        return fileName ?? string.Empty;
    }

    [SupportedOSPlatform("linux")]
    private static async Task<IReadOnlyList<string>> InvokeDesktopChooserAsync(
        IReadOnlyList<string> zenityArgs,
        IReadOnlyList<string> kdialogArgs,
        CancellationToken ct)
    {
        var zenity = await TryRunToolAsync("zenity", zenityArgs, ct).ConfigureAwait(false);
        if (zenity.Executed) return zenity.Lines;

        var kdialog = await TryRunToolAsync("kdialog", kdialogArgs, ct).ConfigureAwait(false);
        if (kdialog.Executed) return kdialog.Lines;

        return Array.Empty<string>();
    }

    [SupportedOSPlatform("linux")]
    private static async Task<(bool Executed, IReadOnlyList<string> Lines)> TryRunToolAsync(
        string toolName,
        IReadOnlyList<string> args,
        CancellationToken ct)
    {
        var psi = new ProcessStartInfo(toolName)
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };
        for (var i = 0; i < args.Count; i++)
        {
            psi.ArgumentList.Add(args[i]);
        }

        Process? proc;
        try
        {
            proc = Process.Start(psi);
        }
        catch
        {
            return (false, Array.Empty<string>());
        }

        if (proc is null) return (false, Array.Empty<string>());

        using (proc)
        {
            var stdoutTask = proc.StandardOutput.ReadToEndAsync(ct);
            var stderrTask = proc.StandardError.ReadToEndAsync(ct);
            try
            {
                await proc.WaitForExitAsync(ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                try { if (!proc.HasExited) proc.Kill(entireProcessTree: true); } catch { }
                throw;
            }

            var output = await stdoutTask.ConfigureAwait(false);
            _ = await stderrTask.ConfigureAwait(false);
            if (proc.ExitCode != 0 || string.IsNullOrWhiteSpace(output))
            {
                return (true, Array.Empty<string>());
            }

            var lines = output.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            return (true, lines);
        }
    }
}
