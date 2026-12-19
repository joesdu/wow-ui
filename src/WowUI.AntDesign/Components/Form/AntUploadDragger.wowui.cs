using WowUI.Core;
using WowUI.Platform.Abstractions;
using WowUI.Style;

namespace WowUI.AntDesign;

/// <summary>Ant Design v5 Upload.Dragger drop-zone component (<c>AntUploadDragger.wowui</c> + <c>AntUploadDragger.wowui.cs</c>).</summary>
public partial class AntUploadDragger
{
    private AntUpload? _uploadRef;

    /// <summary>Underlying <see cref="AntUpload"/> instance.</summary>
    public AntUpload? UploadRef => _uploadRef;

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

    partial void OnBuilding(ref ComponentMountContext ctx, ref DisposableBag disposables) => AttachArena(ctx.Arena);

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
