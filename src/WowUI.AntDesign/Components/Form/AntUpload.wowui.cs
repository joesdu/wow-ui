using WowUI.Core;
using WowUI.Platform.Abstractions;
using WowUI.Style;

namespace WowUI.AntDesign;

/// <summary>Presentation mode for <see cref="AntUpload"/> file list.</summary>
public enum AntUploadListType : byte
{
    Text = 0,
    Picture = 1,
    PictureCard = 2
}

/// <summary>Lifecycle status of an <see cref="AntUploadFile"/>.</summary>
public enum AntUploadFileStatus : byte
{
    Uploading = 0,
    Done = 1,
    Error = 2,
    Removed = 3
}

/// <summary>Immutable descriptor representing an uploaded or uploading file.</summary>
public sealed record AntUploadFile(
    string Uid,
    string Name,
    long SizeBytes = 0,
    AntUploadFileStatus Status = AntUploadFileStatus.Done,
    float Percent = 100f,
    string? Url = null,
    string? ErrorMessage = null);

/// <summary>Context passed to <see cref="AntUpload.CustomRequest"/> so callers can report progress, success, or error.</summary>
public sealed class AntUploadRequestContext
{
    public AntUploadFile File { get; }
    public Action<float> OnProgress { get; }
    public Action<string?> OnSuccess { get; }
    public Action<string> OnError { get; }

    internal AntUploadRequestContext(
        AntUploadFile file,
        Action<float> onProgress,
        Action<string?> onSuccess,
        Action<string> onError)
    {
        File = file;
        OnProgress = onProgress;
        OnSuccess = onSuccess;
        OnError = onError;
    }
}

/// <summary>Ant Design v5 Upload (<c>AntUpload.wowui</c> + <c>AntUpload.wowui.cs</c>).</summary>
public partial class AntUpload
{
    private static long s_nextPickedUid;
    private readonly ScopedState<AntUploadFile[]> _files = new(Array.Empty<AntUploadFile>());
    private WowUI.Reactive.ReactiveScheduler? _mountedScheduler;

    /// <summary>Optional callback invoked when the upload trigger area is clicked (e.g. open OS file picker).</summary>
    public Action? OnTriggerClick { get; set; }

    /// <summary>Optional file picker provider invoked on trigger click; returned files are automatically passed to <see cref="AddFile"/>.</summary>
    public Func<IReadOnlyList<AntUploadFile>?>? FileSelector { get; set; }

    /// <summary>
    /// Optional native or mock <see cref="IFileDialogService"/> invoked when <see cref="FileSelector"/> is not set.
    /// Defaults to the host's ambient service registered via <see cref="FileDialogAmbient"/> for the active window.
    /// </summary>
    public IFileDialogService? FileDialogService { get; set; }

    /// <summary>When <see langword="true"/>, opens a directory/folder picker instead of a file picker.</summary>
    public bool Directory { get; set; }

    /// <summary>Optional title displayed in the native system file/folder picker dialog.</summary>
    public string? DialogTitle { get; set; }

    /// <summary>Current managed file list.</summary>
    public IReadOnlyList<AntUploadFile> FileList
    {
        get => _files.Value;
        set => _files.Value = value is null ? Array.Empty<AntUploadFile>() : [.. value];
    }

    /// <summary>Enqueues a file, runs <see cref="BeforeUpload"/>, enforces <see cref="MaxCount"/>, and starts <see cref="CustomRequest"/>.</summary>
    public bool AddFile(AntUploadFile file)
    {
        ArgumentNullException.ThrowIfNull(file);
        if (Disabled) return false;
        if (BeforeUpload is not null && !BeforeUpload(file)) return false;

        var initial = CustomRequest is not null
            ? file with { Status = AntUploadFileStatus.Uploading, Percent = 0f }
            : file with { Status = AntUploadFileStatus.Done, Percent = 100f };

        var list = new List<AntUploadFile>(_files.Peek());
        if (MaxCount.HasValue && MaxCount.Value > 0)
        {
            while (list.Count >= MaxCount.Value) list.RemoveAt(0);
        }
        list.Add(initial);
        var next = list.ToArray();
        _files.Value = next;
        OnChange?.Invoke(initial, next);

        if (CustomRequest is not null)
        {
            var uid = initial.Uid;
            void DispatchToUi(Action work)
            {
                if (_mountedScheduler is { } sched && !sched.CheckAccess())
                {
                    sched.PostToFrame(work);
                }
                else
                {
                    work();
                }
            }

            CustomRequest.Invoke(new AntUploadRequestContext(
                initial,
                pct => DispatchToUi(() => UpdateFile(uid, f => f with { Status = AntUploadFileStatus.Uploading, Percent = Math.Clamp(pct, 0f, 100f) })),
                url => DispatchToUi(() => UpdateFile(uid, f => f with { Status = AntUploadFileStatus.Done, Percent = 100f, Url = url ?? f.Url })),
                err => DispatchToUi(() => UpdateFile(uid, f => f with { Status = AntUploadFileStatus.Error, ErrorMessage = err }))));
        }

        return true;
    }

    /// <summary>
    /// Handles clicking the upload trigger area, invoking <see cref="OnTriggerClick"/>, then
    /// <see cref="FileSelector"/> (if provided) or the active <see cref="IFileDialogService"/>.
    /// </summary>
    public void TriggerSelect()
    {
        if (Disabled) return;
        OnTriggerClick?.Invoke();
        if (FileSelector is not null)
        {
            var picked = FileSelector();
            if (picked is not null)
            {
                var limit = Multiple ? picked.Count : Math.Min(1, picked.Count);
                for (var i = 0; i < limit; i++)
                {
                    _ = AddFile(picked[i]);
                }
            }
            return;
        }

        var dialogService = ResolveFileDialogService();
        if (dialogService is { IsSupported: true })
        {
            UiAsyncRuntime.ObserveTask(PickFilesAsync());
        }
    }

    /// <summary>
    /// Opens the configured or ambient <see cref="IFileDialogService"/> (respecting <see cref="Accept"/>,
    /// <see cref="Multiple"/>, and <see cref="Directory"/>) and adds all accepted selections via <see cref="AddFile"/>.
    /// </summary>
    public async Task<IReadOnlyList<AntUploadFile>> PickFilesAsync(CancellationToken cancellationToken = default)
    {
        if (Disabled) return Array.Empty<AntUploadFile>();

        var service = ResolveFileDialogService();
        if (service is not { IsSupported: true })
        {
            return Array.Empty<AntUploadFile>();
        }

        List<AntUploadFile> candidates;
        if (Directory)
        {
            var folders = await service.ShowOpenFolderDialogAsync(
                new OpenFolderDialogOptions
                {
                    Title = DialogTitle,
                    AllowMultiple = Multiple
                },
                cancellationToken).ConfigureAwait(false);
            if (folders.Count == 0) return Array.Empty<AntUploadFile>();

            var limit = Multiple ? folders.Count : Math.Min(1, folders.Count);
            candidates = new List<AntUploadFile>(limit);
            for (var i = 0; i < limit; i++)
            {
                var folderPath = folders[i];
                var trimmed = folderPath.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                var name = Path.GetFileName(trimmed);
                if (string.IsNullOrEmpty(name)) name = folderPath;
                candidates.Add(new AntUploadFile(
                    Uid: $"wowui-folder-{Interlocked.Increment(ref s_nextPickedUid)}",
                    Name: name,
                    SizeBytes: 0,
                    Url: folderPath));
            }
        }
        else
        {
            var filters = FileDialogFilter.FromAcceptString(Accept);
            var picked = await service.ShowOpenFileDialogAsync(
                new OpenFileDialogOptions
                {
                    Title = DialogTitle,
                    AllowMultiple = Multiple,
                    Filters = filters
                },
                cancellationToken).ConfigureAwait(false);
            if (picked.Count == 0) return Array.Empty<AntUploadFile>();

            var limit = Multiple ? picked.Count : Math.Min(1, picked.Count);
            candidates = new List<AntUploadFile>(limit);
            for (var i = 0; i < limit; i++)
            {
                var item = picked[i];
                candidates.Add(new AntUploadFile(
                    Uid: $"wowui-file-{Interlocked.Increment(ref s_nextPickedUid)}",
                    Name: item.Name,
                    SizeBytes: item.SizeBytes,
                    Url: item.Path));
            }
        }

        var added = new List<AntUploadFile>(candidates.Count);
        void CommitToUi()
        {
            for (var i = 0; i < candidates.Count; i++)
            {
                if (AddFile(candidates[i]))
                {
                    added.Add(candidates[i]);
                }
            }
        }

        if (_mountedScheduler is { } sched && !sched.CheckAccess())
        {
            var tcs = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            sched.PostToFrame(() =>
            {
                try
                {
                    CommitToUi();
                    tcs.TrySetResult();
                }
                catch (Exception ex)
                {
                    tcs.TrySetException(ex);
                }
            });
            await tcs.Task.ConfigureAwait(false);
        }
        else
        {
            CommitToUi();
        }

        return added;
    }

    private IFileDialogService? ResolveFileDialogService()
        => FileDialogService ?? FileDialogAmbient.TryGet(MountedArena);

    private void HandleSelectClick() => TriggerSelect();

    /// <summary>Removes the file with <paramref name="uid"/> if permitted by <see cref="OnRemove"/>.</summary>
    public bool RemoveFile(string uid)
    {
        if (Disabled) return false;
        var current = _files.Peek();
        var idx = -1;
        for (var i = 0; i < current.Length; i++)
        {
            if (string.Equals(current[i].Uid, uid, StringComparison.Ordinal)) { idx = i; break; }
        }
        if (idx < 0) return false;

        var target = current[idx];
        if (OnRemove is not null && !OnRemove(target)) return false;

        var list = new List<AntUploadFile>(current);
        list.RemoveAt(idx);
        var next = list.ToArray();
        _files.Value = next;
        OnChange?.Invoke(target with { Status = AntUploadFileStatus.Removed }, next);
        return true;
    }

    partial void OnBuilding(ref ComponentMountContext ctx, ref DisposableBag disposables)
    {
        AttachArena(ctx.Arena);
        _files.Attach(ref disposables);
    }

    partial void OnBuilt(ref ComponentMountContext ctx, NodeId rootNode, ref DisposableBag disposables)
    {
        _mountedScheduler = WowUI.Reactive.ReactiveScheduler.Current;
        disposables.Add(new ActionDisposable(() => _mountedScheduler = null));
        BindConfigThemeIfPresent(ctx.Arena, rootNode, ref disposables);
    }

    protected override void RegisterOwnStyleSheet(NodeArena arena, in ResolvedTheme theme, StyleSheetCache cache, ConfigProvider? config)
    {
        var token = UploadToken.FromAlias(theme.Alias);
        ActiveStyleSheet = RegisterGeneratedStyleSheet(arena, in theme, in token, cache, 0u);
    }

    private void UpdateFile(string uid, Func<AntUploadFile, AntUploadFile> transform)
    {
        var current = _files.Peek();
        for (var i = 0; i < current.Length; i++)
        {
            if (string.Equals(current[i].Uid, uid, StringComparison.Ordinal))
            {
                var copy = (AntUploadFile[])current.Clone();
                copy[i] = transform(copy[i]);
                _files.Value = copy;
                OnChange?.Invoke(copy[i], copy);
                return;
            }
        }
    }

    private void HandlePreview(AntUploadFile file) => OnPreview?.Invoke(file);
}
