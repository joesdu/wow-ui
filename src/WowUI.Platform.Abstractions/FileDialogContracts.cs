using System.Runtime.CompilerServices;
using WowUI.Core;

namespace WowUI.Platform.Abstractions;

/// <summary>File type filter displayed in native OS open/save dialogs (for example <c>"Images"</c> -> <c>["png", "jpg"]</c>).</summary>
public sealed record FileDialogFilter(string Name, IReadOnlyList<string> Extensions)
{
    /// <summary>
    /// Parses an HTML <c>accept</c> attribute string (for example <c>"image/*,.pdf,.docx"</c>) into normalized
    /// <see cref="FileDialogFilter"/> entries suitable for native desktop file dialogs.
    /// </summary>
    public static IReadOnlyList<FileDialogFilter> FromAcceptString(string? accept)
    {
        if (string.IsNullOrWhiteSpace(accept))
        {
            return Array.Empty<FileDialogFilter>();
        }

        var parts = accept.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (parts.Length == 0)
        {
            return Array.Empty<FileDialogFilter>();
        }

        var exts = new List<string>(parts.Length * 2);
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        void AddExt(string ext)
        {
            var clean = ext.Trim().TrimStart('*', '.');
            if (clean.Length > 0 && seen.Add(clean))
            {
                exts.Add(clean);
            }
        }

        for (var i = 0; i < parts.Length; i++)
        {
            var token = parts[i];
            if (token.Equals("image/*", StringComparison.OrdinalIgnoreCase))
            {
                AddExt("png");
                AddExt("jpg");
                AddExt("jpeg");
                AddExt("webp");
                AddExt("gif");
                AddExt("bmp");
                AddExt("svg");
            }
            else if (token.Equals("video/*", StringComparison.OrdinalIgnoreCase))
            {
                AddExt("mp4");
                AddExt("webm");
                AddExt("mov");
                AddExt("mkv");
            }
            else if (token.Equals("audio/*", StringComparison.OrdinalIgnoreCase))
            {
                AddExt("mp3");
                AddExt("wav");
                AddExt("ogg");
                AddExt("flac");
            }
            else if (token.Equals("text/*", StringComparison.OrdinalIgnoreCase))
            {
                AddExt("txt");
                AddExt("md");
                AddExt("csv");
                AddExt("json");
            }
            else if (token.Equals("application/pdf", StringComparison.OrdinalIgnoreCase))
            {
                AddExt("pdf");
            }
            else if (token.Equals("application/json", StringComparison.OrdinalIgnoreCase))
            {
                AddExt("json");
            }
            else if (token.StartsWith('.'))
            {
                AddExt(token);
            }
            else if (token.Contains('/', StringComparison.Ordinal))
            {
                var sub = token[(token.IndexOf('/', StringComparison.Ordinal) + 1)..];
                if (sub != "*" && sub.Length > 0)
                {
                    AddExt(sub);
                }
            }
        }

        if (exts.Count == 0)
        {
            return Array.Empty<FileDialogFilter>();
        }

        return [new FileDialogFilter("Accepted Files", exts)];
    }
}

/// <summary>Options controlling native OS open-file picker dialogs.</summary>
public sealed class OpenFileDialogOptions
{
    /// <summary>Optional dialog window title.</summary>
    public string? Title { get; set; }

    /// <summary>Optional initial directory path.</summary>
    public string? InitialDirectory { get; set; }

    /// <summary>When <see langword="true"/>, allows selecting multiple files.</summary>
    public bool AllowMultiple { get; set; }

    /// <summary>Optional list of file extension filters.</summary>
    public IReadOnlyList<FileDialogFilter> Filters { get; set; } = Array.Empty<FileDialogFilter>();

    /// <summary>Optional native owner window handle (<c>HWND</c> on Windows, <c>NSWindow*</c> on macOS).</summary>
    public nint OwnerWindowHandle { get; set; }
}

/// <summary>Options controlling native OS save-file dialogs.</summary>
public sealed class SaveFileDialogOptions
{
    /// <summary>Optional dialog window title.</summary>
    public string? Title { get; set; }

    /// <summary>Optional initial directory path.</summary>
    public string? InitialDirectory { get; set; }

    /// <summary>Optional default file name pre-populated in the save box.</summary>
    public string? SuggestedFileName { get; set; }

    /// <summary>Optional default extension appended automatically when omitted (without leading dot, e.g. <c>"json"</c>).</summary>
    public string? DefaultExtension { get; set; }

    /// <summary>Optional list of file extension filters.</summary>
    public IReadOnlyList<FileDialogFilter> Filters { get; set; } = Array.Empty<FileDialogFilter>();

    /// <summary>When <see langword="true"/> (default), prompts before overwriting an existing file.</summary>
    public bool OverwritePrompt { get; set; } = true;

    /// <summary>Optional bytes to trigger a download in browser environments where local paths cannot be written directly.</summary>
    public byte[]? BrowserDownloadContent { get; set; }

    /// <summary>Optional native owner window handle.</summary>
    public nint OwnerWindowHandle { get; set; }
}

/// <summary>Options controlling native OS directory/folder picker dialogs.</summary>
public sealed class OpenFolderDialogOptions
{
    /// <summary>Optional dialog window title.</summary>
    public string? Title { get; set; }

    /// <summary>Optional initial directory path.</summary>
    public string? InitialDirectory { get; set; }

    /// <summary>When <see langword="true"/>, allows selecting multiple folders when supported by the OS.</summary>
    public bool AllowMultiple { get; set; }

    /// <summary>Optional native owner window handle.</summary>
    public nint OwnerWindowHandle { get; set; }
}

/// <summary>Immutable descriptor of a file chosen via <see cref="IFileDialogService"/> across Desktop and Browser hosts.</summary>
public sealed record SelectedFileInfo(
    string Path,
    string Name,
    long SizeBytes = 0,
    byte[]? ContentBytes = null)
{
    /// <summary>Builds a <see cref="SelectedFileInfo"/> from a local filesystem path, probing file length safely when present.</summary>
    public static SelectedFileInfo FromLocalPath(string filePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);
        var name = System.IO.Path.GetFileName(filePath);
        long size = 0;
        try
        {
            var info = new FileInfo(filePath);
            if (info.Exists) size = info.Length;
        }
        catch
        {
            // Ignore inaccessible metadata; path remains valid.
        }
        return new SelectedFileInfo(filePath, string.IsNullOrEmpty(name) ? filePath : name, size);
    }
}

/// <summary>
/// Platform-neutral asynchronous native system file and folder dialog service (Win32 <c>IFileOpenDialog</c>/<c>IFileSaveDialog</c>,
/// macOS <c>NSOpenPanel</c>/<c>NSSavePanel</c>, Linux <c>xdg-desktop-portal</c>, and Browser File Picker).
/// </summary>
public interface IFileDialogService
{
    /// <summary>True when native or simulated file dialogs are available in this runtime environment.</summary>
    bool IsSupported { get; }

    /// <summary>Displays an open-file dialog and returns selected files (empty when cancelled).</summary>
    ValueTask<IReadOnlyList<SelectedFileInfo>> ShowOpenFileDialogAsync(
        OpenFileDialogOptions? options = null,
        CancellationToken cancellationToken = default);

    /// <summary>Displays a save-file dialog and returns the selected destination (or <see langword="null"/> when cancelled).</summary>
    ValueTask<SelectedFileInfo?> ShowSaveFileDialogAsync(
        SaveFileDialogOptions? options = null,
        CancellationToken cancellationToken = default);

    /// <summary>Displays a folder picker dialog and returns selected directory paths (empty when cancelled).</summary>
    ValueTask<IReadOnlyList<string>> ShowOpenFolderDialogAsync(
        OpenFolderDialogOptions? options = null,
        CancellationToken cancellationToken = default);
}

/// <summary>Fallback <see cref="IFileDialogService"/> used when a host does not expose OS file dialogs.</summary>
public sealed class UnsupportedFileDialogService : IFileDialogService
{
    /// <summary>Shared singleton instance.</summary>
    public static UnsupportedFileDialogService Instance { get; } = new();

    private UnsupportedFileDialogService() { }

    /// <inheritdoc />
    public bool IsSupported => false;

    /// <inheritdoc />
    public ValueTask<IReadOnlyList<SelectedFileInfo>> ShowOpenFileDialogAsync(
        OpenFileDialogOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return ValueTask.FromResult<IReadOnlyList<SelectedFileInfo>>(Array.Empty<SelectedFileInfo>());
    }

    /// <inheritdoc />
    public ValueTask<SelectedFileInfo?> ShowSaveFileDialogAsync(
        SaveFileDialogOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return ValueTask.FromResult<SelectedFileInfo?>(null);
    }

    /// <inheritdoc />
    public ValueTask<IReadOnlyList<string>> ShowOpenFolderDialogAsync(
        OpenFolderDialogOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return ValueTask.FromResult<IReadOnlyList<string>>(Array.Empty<string>());
    }
}

/// <summary>Deterministic in-memory <see cref="IFileDialogService"/> for headless execution and unit tests.</summary>
public sealed class InMemoryFileDialogService : IFileDialogService
{
    private readonly Queue<IReadOnlyList<SelectedFileInfo>> _openQueue = new();
    private readonly Queue<SelectedFileInfo?> _saveQueue = new();
    private readonly Queue<IReadOnlyList<string>> _folderQueue = new();

    /// <summary>Recorded open-file dialog requests in invocation order.</summary>
    public List<OpenFileDialogOptions> OpenFileRequests { get; } = [];

    /// <summary>Recorded save-file dialog requests in invocation order.</summary>
    public List<SaveFileDialogOptions> SaveFileRequests { get; } = [];

    /// <summary>Recorded open-folder dialog requests in invocation order.</summary>
    public List<OpenFolderDialogOptions> OpenFolderRequests { get; } = [];

    /// <inheritdoc />
    public bool IsSupported { get; set; } = true;

    /// <summary>Enqueues the files returned by the next <see cref="ShowOpenFileDialogAsync"/> call.</summary>
    public void EnqueueOpenFiles(params SelectedFileInfo[] files) => _openQueue.Enqueue(files ?? Array.Empty<SelectedFileInfo>());

    /// <summary>Enqueues the result returned by the next <see cref="ShowSaveFileDialogAsync"/> call (<see langword="null"/> simulates cancel).</summary>
    public void EnqueueSaveFile(SelectedFileInfo? file) => _saveQueue.Enqueue(file);

    /// <summary>Enqueues the folder paths returned by the next <see cref="ShowOpenFolderDialogAsync"/> call.</summary>
    public void EnqueueFolders(params string[] folders) => _folderQueue.Enqueue(folders ?? Array.Empty<string>());

    /// <inheritdoc />
    public ValueTask<IReadOnlyList<SelectedFileInfo>> ShowOpenFileDialogAsync(
        OpenFileDialogOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        OpenFileRequests.Add(options ?? new OpenFileDialogOptions());
        var result = _openQueue.Count > 0 ? _openQueue.Dequeue() : Array.Empty<SelectedFileInfo>();
        return ValueTask.FromResult(result);
    }

    /// <inheritdoc />
    public ValueTask<SelectedFileInfo?> ShowSaveFileDialogAsync(
        SaveFileDialogOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        SaveFileRequests.Add(options ?? new SaveFileDialogOptions());
        var result = _saveQueue.Count > 0 ? _saveQueue.Dequeue() : null;
        return ValueTask.FromResult(result);
    }

    /// <inheritdoc />
    public ValueTask<IReadOnlyList<string>> ShowOpenFolderDialogAsync(
        OpenFolderDialogOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        OpenFolderRequests.Add(options ?? new OpenFolderDialogOptions());
        var result = _folderQueue.Count > 0 ? _folderQueue.Dequeue() : Array.Empty<string>();
        return ValueTask.FromResult(result);
    }
}

/// <summary>
/// Arena-scoped ambient <see cref="IFileDialogService"/> registry enabling UI components (such as <c>AntUpload</c> and
/// <c>ArcAvatarUpload</c>) to invoke the active window's native OS file picker without coupling to platform host packages.
/// </summary>
public static class FileDialogAmbient
{
    private static readonly ConditionalWeakTable<NodeArena, IFileDialogService> ArenaServices = new();

    /// <summary>Associates <paramref name="service"/> with <paramref name="arena"/> until the returned handle is disposed.</summary>
    public static IDisposable Register(NodeArena arena, IFileDialogService service)
    {
        ArgumentNullException.ThrowIfNull(arena);
        ArgumentNullException.ThrowIfNull(service);
        ArenaServices.AddOrUpdate(arena, service);
        return new ActionDisposable(() =>
        {
            if (ArenaServices.TryGetValue(arena, out var current) && ReferenceEquals(current, service))
            {
                ArenaServices.Remove(arena);
            }
        });
    }

    /// <summary>Returns the ambient <see cref="IFileDialogService"/> registered for <paramref name="arena"/>, or <see langword="null"/>.</summary>
    public static IFileDialogService? TryGet(NodeArena? arena)
        => arena is not null && ArenaServices.TryGetValue(arena, out var service) ? service : null;
}
