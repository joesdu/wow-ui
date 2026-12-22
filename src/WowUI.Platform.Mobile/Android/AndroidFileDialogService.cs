#if ANDROID
#pragma warning disable CA1422 // Compatibility across Android API 24..37 SDKs
using Android.App;
using Android.Content;
using Android.Provider;
using Android.Util;
using WowUI.Platform.Abstractions;
using AndroidUri = Android.Net.Uri;

namespace WowUI.Platform.Mobile.Android;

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

        superseded?.TrySetResult(Array.Empty<SelectedFileInfo>());

        if (cancellationToken.CanBeCanceled)
        {
            _ = cancellationToken.Register(() => tcs.TrySetCanceled(cancellationToken));
        }

        _activity.RunOnUiThread(() =>
        {
            try
            {
                using var intent = new Intent(Intent.ActionOpenDocument);
                intent.AddCategory(Intent.CategoryOpenable);
                intent.SetType(ResolvePrimaryMimeType(options?.Filters));
                var mimeTypes = BuildMimeTypeArray(options?.Filters);
                if (mimeTypes.Length > 1)
                {
                    intent.PutExtra(Intent.ExtraMimeTypes, mimeTypes);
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
                CompleteOpenFile(Array.Empty<SelectedFileInfo>());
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
                using var intent = new Intent(Intent.ActionCreateDocument);
                intent.AddCategory(Intent.CategoryOpenable);
                intent.SetType(ResolvePrimaryMimeType(options?.Filters));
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

        superseded?.TrySetResult(Array.Empty<string>());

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
                CompleteOpenFolder(Array.Empty<string>());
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
                CompleteOpenFile(Array.Empty<SelectedFileInfo>());
                return true;
            }

            var results = new List<SelectedFileInfo>(4);
            if (data.ClipData is { ItemCount: > 0 } clip)
            {
                for (var i = 0; i < clip.ItemCount; i++)
                {
                    if (clip.GetItemAt(i)?.Uri is { } itemUri)
                    {
                        results.Add(ReadSelectedFileInfo(itemUri));
                    }
                }
            }
            else if (data.Data is { } singleUri)
            {
                results.Add(ReadSelectedFileInfo(singleUri));
            }

            CompleteOpenFile(results);
            return true;
        }

        if (requestCode == SaveFileRequestCode)
        {
            CompleteSaveFile(resultCode == Result.Ok && data?.Data is { } uri ? ReadSelectedFileInfo(uri) : null);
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

    private SelectedFileInfo ReadSelectedFileInfo(AndroidUri uri)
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

        return new SelectedFileInfo(uriStr, name, size);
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

    private static string ResolvePrimaryMimeType(IReadOnlyList<FileDialogFilter>? filters)
    {
        var mimes = BuildMimeTypeArray(filters);
        return mimes.Length == 1 ? mimes[0] : "*/*";
    }

    private static string[] BuildMimeTypeArray(IReadOnlyList<FileDialogFilter>? filters)
    {
        if (filters is null || filters.Count == 0)
        {
            return ["*/*"];
        }

        var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        for (var i = 0; i < filters.Count; i++)
        {
            var exts = filters[i].Extensions;
            for (var j = 0; j < exts.Count; j++)
            {
                var mime = MapExtensionToMimeType(exts[j]);
                if (!string.IsNullOrEmpty(mime))
                {
                    set.Add(mime);
                }
            }
        }

        return set.Count == 0 ? ["*/*"] : [.. set];
    }

    private static string MapExtensionToMimeType(string ext) => ext.Trim().TrimStart('.').ToLowerInvariant() switch
    {
        "png" => "image/png",
        "jpg" or "jpeg" => "image/jpeg",
        "webp" => "image/webp",
        "gif" => "image/gif",
        "bmp" => "image/bmp",
        "svg" => "image/svg+xml",
        "pdf" => "application/pdf",
        "json" => "application/json",
        "txt" or "md" => "text/plain",
        "csv" => "text/csv",
        "mp3" => "audio/mpeg",
        "wav" => "audio/wav",
        "mp4" => "video/mp4",
        _ => "*/*"
    };
}
#pragma warning restore CA1422
#endif
