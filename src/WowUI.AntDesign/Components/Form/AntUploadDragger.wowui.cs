using WowUI.Core;
using WowUI.Platform.Abstractions;
using WowUI.Style;

namespace WowUI.AntDesign;

/// <summary>Ant Design v5 Upload.Dragger drop-zone component (<c>AntUploadDragger.wowui</c> + <c>AntUploadDragger.wowui.cs</c>).</summary>
public partial class AntUploadDragger
{
    private static long s_nextDroppedUid;
    private readonly ScopedState<bool> _isDragOver = new(false);
    private AntUpload? _uploadRef;

    /// <summary>Underlying <see cref="AntUpload"/> instance.</summary>
    public AntUpload? UploadRef => _uploadRef;

    /// <summary>True while an OS or Browser file drag is hovering over this drop zone.</summary>
    public bool IsDragOver => _isDragOver.Value;

    /// <summary>Optional callback invoked with all accepted OS/Browser <see cref="DroppedFile"/> descriptors on drop.</summary>
    public Action<IReadOnlyList<DroppedFile>>? OnFilesDropped { get; set; }

    /// <summary>Optional callback invoked when the dragger zone is clicked.</summary>
    public Action? OnTriggerClick
    {
        get => _onTriggerClick;
        set { _onTriggerClick = value; if (_uploadRef is not null) _uploadRef.OnTriggerClick = value; }
    }
    private Action? _onTriggerClick;

    /// <summary>Optional file picker provider invoked when the dragger zone is clicked.</summary>
    public Func<IReadOnlyList<AntUploadFile>?>? FileSelector
    {
        get => _fileSelector;
        set { _fileSelector = value; if (_uploadRef is not null) _uploadRef.FileSelector = value; }
    }
    private Func<IReadOnlyList<AntUploadFile>?>? _fileSelector;

    /// <summary>Optional native or mock <see cref="IFileDialogService"/> forwarded to the inner <see cref="AntUpload"/>.</summary>
    public IFileDialogService? FileDialogService
    {
        get => _fileDialogService;
        set { _fileDialogService = value; if (_uploadRef is not null) _uploadRef.FileDialogService = value; }
    }
    private IFileDialogService? _fileDialogService;

    /// <summary>Optional accept filter string forwarded to the inner <see cref="AntUpload"/>.</summary>
    public string? Accept
    {
        get => _accept;
        set { _accept = value; if (_uploadRef is not null) _uploadRef.Accept = value; }
    }
    private string? _accept;

    /// <summary>When <see langword="true"/>, selects directories instead of files.</summary>
    public bool Directory
    {
        get => _directory;
        set { _directory = value; if (_uploadRef is not null) _uploadRef.Directory = value; }
    }
    private bool _directory;

    /// <summary>Accepts dropped files into the underlying <see cref="AntUpload"/>.</summary>
    public int DropFiles(IReadOnlyList<AntUploadFile> files)
    {
        ArgumentNullException.ThrowIfNull(files);
        if (Disabled || _uploadRef is null) return 0;
        var added = 0;
        var limit = Multiple ? files.Count : Math.Min(1, files.Count);
        for (var i = 0; i < limit; i++)
        {
            if (_uploadRef.AddFile(files[i])) added++;
        }
        return added;
    }

    private string EffectiveTitle => !string.IsNullOrEmpty(Title)
        ? Title!
        : AntConfigContext.GetLocale(MountedArena).UploadText;

    partial void OnBuilding(ref ComponentMountContext ctx, ref DisposableBag disposables)
    {
        AttachArena(ctx.Arena);
        _isDragOver.Attach(ref disposables);
    }

    private void HandleDragEnter(RoutedEvent evt)
    {
        if (Disabled || evt.DataTransfer is not { HasFiles: true } dt) return;
        _isDragOver.Value = true;
        dt.DropEffect = DragDropEffect.Copy;
        evt.PreventDefault();
    }

    private void HandleDragOver(RoutedEvent evt)
    {
        if (Disabled || evt.DataTransfer is not { HasFiles: true } dt)
        {
            _isDragOver.Value = false;
            return;
        }
        _isDragOver.Value = true;
        dt.DropEffect = DragDropEffect.Copy;
        evt.PreventDefault();
        evt.StopPropagation();
    }

    private void HandleDragLeave(RoutedEvent _)
    {
        _isDragOver.Value = false;
    }

    private void HandleDrop(RoutedEvent evt)
    {
        _isDragOver.Value = false;
        if (Disabled || evt.DataTransfer is not { HasFiles: true } dt) return;

        var filtered = FilterDroppedFiles(dt.Files, _accept);
        if (filtered.Count == 0)
        {
            dt.DropEffect = DragDropEffect.None;
            return;
        }

        var uploadFiles = new AntUploadFile[filtered.Count];
        for (var i = 0; i < filtered.Count; i++)
        {
            var f = filtered[i];
            var displayName = !string.IsNullOrWhiteSpace(f.Name) ? f.Name : f.Path;
            uploadFiles[i] = new AntUploadFile(
                Uid: $"wowui-drop-{Interlocked.Increment(ref s_nextDroppedUid)}",
                Name: displayName,
                SizeBytes: f.SizeBytes,
                Url: f.Path);
        }

        _ = DropFiles(uploadFiles);
        OnFilesDropped?.Invoke(filtered);
        dt.DropEffect = DragDropEffect.Copy;
        evt.PreventDefault();
        evt.StopPropagation();
    }

    private static IReadOnlyList<DroppedFile> FilterDroppedFiles(IReadOnlyList<DroppedFile> files, string? accept)
    {
        if (string.IsNullOrWhiteSpace(accept)) return files;
        var filters = FileDialogFilter.FromAcceptString(accept);
        if (filters.Count == 0) return files;

        var allowed = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        for (var i = 0; i < filters.Count; i++)
        {
            var exts = filters[i].Extensions;
            for (var j = 0; j < exts.Count; j++)
            {
                allowed.Add(exts[j]);
            }
        }
        if (allowed.Count == 0) return files;

        var result = new List<DroppedFile>(files.Count);
        for (var i = 0; i < files.Count; i++)
        {
            var f = files[i];
            var candidate = !string.IsNullOrWhiteSpace(f.Name) ? f.Name : f.Path;
            var ext = Path.GetExtension(candidate).TrimStart('.');
            if (ext.Length > 0 && allowed.Contains(ext))
            {
                result.Add(f);
            }
        }
        return result;
    }

    partial void OnBuilt(ref ComponentMountContext ctx, NodeId rootNode, ref DisposableBag disposables)
    {
        if (_uploadRef is not null)
        {
            _uploadRef.OnTriggerClick = _onTriggerClick;
            _uploadRef.FileSelector = _fileSelector;
            _uploadRef.FileDialogService = _fileDialogService;
            if (_accept is not null) _uploadRef.Accept = _accept;
            _uploadRef.Directory = _directory;
        }
        BindConfigThemeIfPresent(ctx.Arena, rootNode, ref disposables);
    }

    protected override void RegisterOwnStyleSheet(NodeArena arena, in ResolvedTheme theme, StyleSheetCache cache, ConfigProvider? config)
    {
        var token = UploadToken.FromAlias(theme.Alias);
        ActiveStyleSheet = RegisterGeneratedStyleSheet(arena, in theme, in token, cache, 0u);
    }
}
