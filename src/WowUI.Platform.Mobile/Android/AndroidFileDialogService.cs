using WowUI.Platform.Abstractions;
#if ANDROID
#pragma warning disable CA1422 // Compatibility across Android API 24..37 SDKs
using Android.App;
using Android.Content;
using Android.Provider;
using Android.Util;
using AndroidUri = Android.Net.Uri;
#endif

namespace WowUI.Platform.Mobile.Android;

/// <summary>
/// Pure C# MIME-type normalizer for Android Storage Access Framework (<c>Intent.ActionOpenDocument</c> and
/// <c>Intent.ActionCreateDocument</c>). Ensures custom or unknown extensions (e.g. <c>.wowui</c>) fall back cleanly
/// to <c>*/*</c> without injecting invalid <c>*/*</c> entries into <c>Intent.ExtraMimeTypes</c>.
/// </summary>
public static class AndroidFileDialogMimeHelper
{
    /// <summary>
    /// Resolves the primary <c>Intent.SetType</c> MIME string and optional <c>Intent.ExtraMimeTypes</c> array
    /// for <paramref name="filters"/>.
    /// </summary>
    public static (string PrimaryMimeType, string[] ExtraMimeTypes) ResolveOpenDocumentMimeTypes(IReadOnlyList<FileDialogFilter>? filters)
    {
        if (filters is null || filters.Count == 0)
        {
            return ("*/*", []);
        }

        var list = new List<string>(6);
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var anyExtensions = false;

        for (var i = 0; i < filters.Count; i++)
        {
            var exts = filters[i].Extensions;
            if (exts is null) continue;

            for (var j = 0; j < exts.Count; j++)
            {
                var raw = exts[j]?.Trim();
                if (string.IsNullOrEmpty(raw)) continue;
                anyExtensions = true;

                var mime = MapExtensionToMimeType(raw);
                if (string.Equals(mime, "*/*", StringComparison.Ordinal))
                {
                    // Unknown/custom extensions (such as .wowui) or wildcards must not set a partial ExtraMimeTypes
                    // filter; otherwise Android DocumentsUI grays out the custom extension.
                    return ("*/*", []);
                }

                if (seen.Add(mime))
                {
                    list.Add(mime);
                }
            }
        }

        if (!anyExtensions || list.Count == 0)
        {
            return ("*/*", []);
        }

        if (list.Count == 1)
        {
            return (list[0], []);
        }

        var sharedFamily = TryGetSharedTopLevelFamily(list);
        return (sharedFamily is not null ? $"{sharedFamily}/*" : "*/*", [.. list]);
    }

    /// <summary>Maps a file extension or MIME token to an Android MIME string (or <c>"*/*"</c> when unconstrained/unknown).</summary>
    public static string MapExtensionToMimeType(string ext)
    {
        if (string.IsNullOrWhiteSpace(ext)) return "*/*";
        var trimmed = ext.Trim();
        if (trimmed is "*" or "*.*" or "*/*") return "*/*";
        if (trimmed.Contains('/', StringComparison.Ordinal))
        {
            return trimmed.ToLowerInvariant();
        }

        return trimmed.TrimStart('*', '.').ToLowerInvariant() switch
        {
            "png" => "image/png",
            "jpg" or "jpeg" => "image/jpeg",
            "webp" => "image/webp",
            "gif" => "image/gif",
            "bmp" => "image/bmp",
            "svg" => "image/svg+xml",
            "heic" => "image/heic",
            "heif" => "image/heif",
            "avif" => "image/avif",
            "ico" => "image/x-icon",
            "pdf" => "application/pdf",
            "json" => "application/json",
            "xml" => "application/xml",
            "zip" => "application/zip",
            "gz" => "application/gzip",
            "txt" or "md" or "log" => "text/plain",
            "csv" => "text/csv",
            "html" or "htm" => "text/html",
            "css" => "text/css",
            "mp3" => "audio/mpeg",
            "wav" => "audio/wav",
            "ogg" => "audio/ogg",
            "flac" => "audio/flac",
            "m4a" => "audio/mp4",
            "mp4" => "video/mp4",
            "webm" => "video/webm",
            "mov" => "video/quicktime",
            "mkv" => "video/x-matroska",
            _ => "*/*"
        };
    }

    private static string? TryGetSharedTopLevelFamily(List<string> mimes)
    {
        string? family = null;
        for (var i = 0; i < mimes.Count; i++)
        {
            var slash = mimes[i].IndexOf('/');
            if (slash <= 0) return null;
            var cur = mimes[i][..slash];
            if (family is null)
            {
                family = cur;
            }
            else if (!string.Equals(family, cur, StringComparison.OrdinalIgnoreCase))
            {
                return null;
            }
        }
        return family;
    }
}

#if ANDROID
/// <summary>
/// Native Android <see cref="IFileDialogService"/> backed by the Storage Access Framework
/// (<see cref="Intent.ActionOpenDocument"/>, <see cref="Intent.ActionCreateDocument"/>, and
/// <see cref="Intent.ActionOpenDocumentTree"/>). Forward <c>Activity.OnActivityResult</c>
/// into <see cref="HandleActivityResult"/> (wired automatically by <c>WowUiAndroidActivity</c>).
/// </summary>
public sealed class AndroidFileDialogService : IFileDialogService
{
    public const int OpenFileRequestCode = 9301;
    public const int SaveFileRequestCode = 9302;
    public const int OpenFolderRequestCode = 9303;

    private const string LogTag = "WowUI.FileDialog";
    private const long MaxStagedCopyBytes = 64L * 1024L * 1024L;

    private readonly Activity _activity;
    private readonly Lock _gate = new();
    private TaskCompletionSource<IReadOnlyList<SelectedFileInfo>>? _openFileTcs;
    private TaskCompletionSource<SelectedFileInfo?>? _saveFileTcs;
    private TaskCompletionSource<IReadOnlyList<string>>? _openFolderTcs;

    public AndroidFileDialogService(Activity activity)
    {
        ArgumentNullException.ThrowIfNull(activity);
        _activity = activity;
    }

    /// <inheritdoc />
    public bool IsSupported => true;

    /// <inheritdoc />
    public ValueTask<IReadOnlyList<SelectedFileInfo>> ShowOpenFileDialogAsync(
        OpenFileDialogOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        if (cancellationToken.IsCancellationRequested)
        {
            return ValueTask.FromCanceled<IReadOnlyList<SelectedFileInfo>>(cancellationToken);
        }

        var tcs = new TaskCompletionSource<IReadOnlyList<SelectedFileInfo>>(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource<IReadOnlyList<SelectedFileInfo>>? superseded;
        lock (_gate)
        {
            superseded = _openFileTcs;
            _openFileTcs = tcs;
        }

        superseded?.TrySetResult([]);

        if (cancellationToken.CanBeCanceled)
        {
            _ = cancellationToken.Register(() => tcs.TrySetCanceled(cancellationToken));
        }

        _activity.RunOnUiThread(() =>
        {
            try
            {
                var (primaryMime, extraMimes) = AndroidFileDialogMimeHelper.ResolveOpenDocumentMimeTypes(options?.Filters);
                using var intent = new Intent(Intent.ActionOpenDocument);
                intent.AddCategory(Intent.CategoryOpenable);
                intent.SetType(primaryMime);
                if (extraMimes.Length > 1)
                {
                    intent.PutExtra(Intent.ExtraMimeTypes, extraMimes);
                }

                if (options?.AllowMultiple == true)
                {
                    intent.PutExtra(Intent.ExtraAllowMultiple, true);
                }

                _activity.StartActivityForResult(intent, OpenFileRequestCode);
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                Log.Warn(LogTag, $"ActionOpenDocument failed: {ex.Message}");
                CompleteOpenFile([]);
            }
        });

        return new ValueTask<IReadOnlyList<SelectedFileInfo>>(tcs.Task);
    }

    /// <inheritdoc />
    public ValueTask<SelectedFileInfo?> ShowSaveFileDialogAsync(
        SaveFileDialogOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        if (cancellationToken.IsCancellationRequested)
        {
            return ValueTask.FromCanceled<SelectedFileInfo?>(cancellationToken);
        }

        var tcs = new TaskCompletionSource<SelectedFileInfo?>(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource<SelectedFileInfo?>? superseded;
        lock (_gate)
        {
            superseded = _saveFileTcs;
            _saveFileTcs = tcs;
        }

        superseded?.TrySetResult(null);

        if (cancellationToken.CanBeCanceled)
        {
            _ = cancellationToken.Register(() => tcs.TrySetCanceled(cancellationToken));
        }

        _activity.RunOnUiThread(() =>
        {
            try
            {
                var (primaryMime, _) = AndroidFileDialogMimeHelper.ResolveOpenDocumentMimeTypes(options?.Filters);
                using var intent = new Intent(Intent.ActionCreateDocument);
                intent.AddCategory(Intent.CategoryOpenable);
                intent.SetType(primaryMime);
                if (!string.IsNullOrWhiteSpace(options?.SuggestedFileName))
                {
                    intent.PutExtra(Intent.ExtraTitle, options.SuggestedFileName);
                }

                _activity.StartActivityForResult(intent, SaveFileRequestCode);
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                Log.Warn(LogTag, $"ActionCreateDocument failed: {ex.Message}");
                CompleteSaveFile(null);
            }
        });

        return new ValueTask<SelectedFileInfo?>(tcs.Task);
    }

    /// <inheritdoc />
    public ValueTask<IReadOnlyList<string>> ShowOpenFolderDialogAsync(
        OpenFolderDialogOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        if (cancellationToken.IsCancellationRequested)
        {
            return ValueTask.FromCanceled<IReadOnlyList<string>>(cancellationToken);
        }

        var tcs = new TaskCompletionSource<IReadOnlyList<string>>(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource<IReadOnlyList<string>>? superseded;
        lock (_gate)
        {
            superseded = _openFolderTcs;
            _openFolderTcs = tcs;
        }

        superseded?.TrySetResult([]);

        if (cancellationToken.CanBeCanceled)
        {
            _ = cancellationToken.Register(() => tcs.TrySetCanceled(cancellationToken));
        }

        _activity.RunOnUiThread(() =>
        {
            try
            {
                using var intent = new Intent(Intent.ActionOpenDocumentTree);
                _activity.StartActivityForResult(intent, OpenFolderRequestCode);
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                Log.Warn(LogTag, $"ActionOpenDocumentTree failed: {ex.Message}");
                CompleteOpenFolder([]);
            }
        });

        return new ValueTask<IReadOnlyList<string>>(tcs.Task);
    }

    /// <summary>Processes an Android <c>OnActivityResult</c> callback and returns <see langword="true"/> if consumed.</summary>
    public bool HandleActivityResult(int requestCode, Result resultCode, Intent? data)
    {
        if (requestCode == OpenFileRequestCode)
        {
            if (resultCode != Result.Ok || data is null)
            {
                CompleteOpenFile([]);
                return true;
            }

            var results = new List<SelectedFileInfo>(4);
            if (data.ClipData is { ItemCount: > 0 } clip)
            {
                for (var i = 0; i < clip.ItemCount; i++)
                {
                    if (clip.GetItemAt(i)?.Uri is { } itemUri)
                    {
                        results.Add(ReadSelectedFileInfo(itemUri, stageReadableCopy: true));
                    }
                }
            }
            else if (data.Data is { } singleUri)
            {
                results.Add(ReadSelectedFileInfo(singleUri, stageReadableCopy: true));
            }

            CompleteOpenFile(results);
            return true;
        }

        if (requestCode == SaveFileRequestCode)
        {
            CompleteSaveFile(resultCode == Result.Ok && data?.Data is { } uri ? ReadSelectedFileInfo(uri, stageReadableCopy: false) : null);
            return true;
        }

        if (requestCode == OpenFolderRequestCode)
        {
            var treeUri = resultCode == Result.Ok ? data?.Data?.ToString() : null;
            CompleteOpenFolder(string.IsNullOrEmpty(treeUri) ? Array.Empty<string>() : [treeUri]);
            return true;
        }

        return false;
    }

    private SelectedFileInfo ReadSelectedFileInfo(AndroidUri uri, bool stageReadableCopy)
    {
        var uriStr = uri.ToString() ?? string.Empty;
        var name = uri.LastPathSegment ?? uriStr;
        long size = 0;

        try
        {
            using var cursor = _activity.ContentResolver?.Query(
                uri,
                [IOpenableColumns.DisplayName, IOpenableColumns.Size],
                null,
                null,
                null);
            if (cursor is not null && cursor.MoveToFirst())
            {
                var nameIdx = cursor.GetColumnIndex(IOpenableColumns.DisplayName);
                if (nameIdx >= 0 && !cursor.IsNull(nameIdx))
                {
                    var displayName = cursor.GetString(nameIdx);
                    if (!string.IsNullOrWhiteSpace(displayName))
                    {
                        name = displayName;
                    }
                }

                var sizeIdx = cursor.GetColumnIndex(IOpenableColumns.Size);
                if (sizeIdx >= 0 && !cursor.IsNull(sizeIdx))
                {
                    size = Math.Max(0L, cursor.GetLong(sizeIdx));
                }
            }
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            Log.Warn(LogTag, $"ContentResolver metadata query failed: {ex.Message}");
        }

        if (stageReadableCopy && size <= MaxStagedCopyBytes)
        {
            var localPath = TryStageContentUriToCache(uri, name, out var copiedBytes);
            if (!string.IsNullOrEmpty(localPath))
            {
                return new SelectedFileInfo(localPath, name, copiedBytes > 0 ? copiedBytes : size);
            }
        }

        return new SelectedFileInfo(uriStr, name, size);
    }

    private string? TryStageContentUriToCache(AndroidUri uri, string displayName, out long copiedBytes)
    {
        copiedBytes = 0;
        try
        {
            using var input = _activity.ContentResolver?.OpenInputStream(uri);
            if (input is null)
            {
                return null;
            }

            var baseCacheDir = _activity.CacheDir?.AbsolutePath ?? Path.GetTempPath();
            var stagingDir = Path.Combine(baseCacheDir, "wowui-file-picker");
            Directory.CreateDirectory(stagingDir);

            var safeName = SanitizeFileName(displayName);
            var destPath = Path.Combine(stagingDir, $"{Guid.NewGuid():N}_{safeName}");
            using (var output = new FileStream(destPath, FileMode.Create, FileAccess.Write, FileShare.Read))
            {
                Span<byte> buffer = stackalloc byte[16384];
                int read;
                while ((read = input.Read(buffer)) > 0)
                {
                    copiedBytes += read;
                    if (copiedBytes > MaxStagedCopyBytes)
                    {
                        output.Close();
                        try { File.Delete(destPath); } catch { }
                        copiedBytes = 0;
                        return null;
                    }
                    output.Write(buffer[..read]);
                }
            }

            return destPath;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            Log.Warn(LogTag, $"Staging content URI to local cache failed: {ex.Message}");
            copiedBytes = 0;
            return null;
        }
    }

    private static string SanitizeFileName(string rawName)
    {
        if (string.IsNullOrWhiteSpace(rawName))
        {
            return "picked.bin";
        }

        var leaf = Path.GetFileName(rawName.Trim());
        if (string.IsNullOrWhiteSpace(leaf))
        {
            return "picked.bin";
        }

        var invalid = Path.GetInvalidFileNameChars();
        var chars = leaf.ToCharArray();
        for (var i = 0; i < chars.Length; i++)
        {
            if (Array.IndexOf(invalid, chars[i]) >= 0 || chars[i] is ':' or '/' or '\\')
            {
                chars[i] = '_';
            }
        }
        return new string(chars);
    }

    private void CompleteOpenFile(IReadOnlyList<SelectedFileInfo> files)
    {
        TaskCompletionSource<IReadOnlyList<SelectedFileInfo>>? tcs;
        lock (_gate)
        {
            tcs = _openFileTcs;
            _openFileTcs = null;
        }

        tcs?.TrySetResult(files);
    }

    private void CompleteSaveFile(SelectedFileInfo? file)
    {
        TaskCompletionSource<SelectedFileInfo?>? tcs;
        lock (_gate)
        {
            tcs = _saveFileTcs;
            _saveFileTcs = null;
        }

        tcs?.TrySetResult(file);
    }

    private void CompleteOpenFolder(IReadOnlyList<string> folders)
    {
        TaskCompletionSource<IReadOnlyList<string>>? tcs;
        lock (_gate)
        {
            tcs = _openFolderTcs;
            _openFolderTcs = null;
        }

        tcs?.TrySetResult(folders);
    }
}
#pragma warning restore CA1422
#endif
