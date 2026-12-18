using WowUI.Core;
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
    private readonly ScopedState<AntUploadFile[]> _files = new(Array.Empty<AntUploadFile>());
    private WowUI.Reactive.ReactiveScheduler? _mountedScheduler;

    /// <summary>Optional callback invoked when the upload trigger area is clicked (e.g. open OS file picker).</summary>
    public Action? OnTriggerClick { get; set; }

    /// <summary>Optional file picker provider invoked on trigger click; returned files are automatically passed to <see cref="AddFile"/>.</summary>
    public Func<IReadOnlyList<AntUploadFile>?>? FileSelector { get; set; }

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

    /// <summary>Handles clicking the upload trigger area, invoking <see cref="OnTriggerClick"/> and optional <see cref="FileSelector"/>.</summary>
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
        }
    }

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
