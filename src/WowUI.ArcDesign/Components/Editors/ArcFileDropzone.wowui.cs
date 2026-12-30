using System.Globalization;
using WowUI.Core;
using WowUI.Platform.Abstractions;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.ArcDesign;

/// <summary>Uploaded or queued file entry managed by <see cref="ArcFileDropzone"/>.</summary>
public sealed record ArcUploadedFile(
    string Id,
    string Name,
    long SizeBytes,
    string? ContentType = null,
    string? Error = null);

/// <summary>
/// File drop and browse zone (<c>ArcFileDropzone.wowui</c> + <c>ArcFileDropzone.wowui.cs</c>)
/// with extension filtering, file-size validation, multi-file management, and removable file list.
/// </summary>
public partial class ArcFileDropzone
{
    private readonly ArcScopedState<ArcUploadedFile[]> _localFiles = new([]);
    private readonly ArcScopedState<bool> _dragActive = new(false);
    private readonly ArcScopedState<string?> _validationError = new(null);
    private IReadOnlyList<ArcUploadedFile>? _lastSyncedFiles;
    private ReactiveScheduler? _mountedScheduler;

    /// <summary>Optional file dialog service used when clicking browse with no <see cref="OnBrowseRequest"/> handler.</summary>
    public IFileDialogService? FileDialogService { get; set; }

    /// <summary>Optional title displayed in the native system file picker dialog.</summary>
    public string? DialogTitle { get; set; }

    /// <summary>Currently managed files in the dropzone.</summary>
    public IReadOnlyList<ArcUploadedFile> CurrentFiles => _localFiles.Value;

    /// <summary>True while a file drag gesture is active over the dropzone.</summary>
    public bool IsDragActive => _dragActive.Value;

    /// <summary>Latest validation error message produced by <see cref="AddFiles"/>, if any.</summary>
    public string? ValidationError => _validationError.Value;

    internal string EffectiveHint
    {
        get
        {
            if (!string.IsNullOrEmpty(Hint)) return Hint;
            var parts = new List<string>(2);
            if (AcceptExtensions is { Count: > 0 } exts)
            {
                parts.Add("Accepts " + string.Join(", ", exts));
            }
            if (MaxFileSizeBytes > 0)
            {
                parts.Add("Max " + FormatByteSize(MaxFileSizeBytes));
            }
            return parts.Count > 0 ? string.Join(" · ", parts) : string.Empty;
        }
    }

    /// <summary>Updates the visual drag-over active state (e.g. from host OS drag/drop hooks).</summary>
    public void SetDragActive(bool active)
    {
        if (!Disabled)
        {
            _dragActive.Value = active;
        }
    }

    /// <summary>
    /// Validates and adds <paramref name="incoming"/> files against <see cref="AcceptExtensions"/>,
    /// <see cref="MaxFileSizeBytes"/>, and <see cref="Multiple"/>. Returns the accepted files.
    /// </summary>
    public IReadOnlyList<ArcUploadedFile> AddFiles(IReadOnlyList<ArcUploadedFile> incoming)
    {
        ArgumentNullException.ThrowIfNull(incoming);
        if (Disabled || incoming.Count == 0)
        {
            return [];
        }

        var accepted = new List<ArcUploadedFile>(incoming.Count);
        string? firstError = null;

        for (var i = 0; i < incoming.Count; i++)
        {
            var file = incoming[i];
            if (!IsExtensionAllowed(file.Name, AcceptExtensions))
            {
                firstError ??= $"File '{file.Name}' has an unsupported extension.";
                continue;
            }
            if (MaxFileSizeBytes > 0 && file.SizeBytes > MaxFileSizeBytes)
            {
                firstError ??= $"File '{file.Name}' exceeds maximum size of {FormatByteSize(MaxFileSizeBytes)}.";
                continue;
            }

            accepted.Add(file);
            if (!Multiple)
            {
                break;
            }
        }

        _validationError.Value = firstError;

        if (accepted.Count == 0)
        {
            return [];
        }

        ArcUploadedFile[] nextList;
        if (Multiple)
        {
            var prev = _localFiles.Peek();
            nextList = new ArcUploadedFile[prev.Length + accepted.Count];
            Array.Copy(prev, nextList, prev.Length);
            for (var i = 0; i < accepted.Count; i++)
            {
                nextList[prev.Length + i] = accepted[i];
            }
        }
        else
        {
            nextList = [accepted[0]];
        }

        _localFiles.Value = nextList;
        OnFilesAdded?.Invoke(accepted);
        return accepted;
    }

    /// <summary>Removes the file with identifier <paramref name="id"/> and invokes <see cref="OnFileRemoved"/>.</summary>
    public bool RemoveFile(string id)
    {
        if (Disabled || string.IsNullOrEmpty(id)) return false;
        var current = _localFiles.Peek();
        var index = -1;
        for (var i = 0; i < current.Length; i++)
        {
            if (string.Equals(current[i].Id, id, StringComparison.Ordinal))
            {
                index = i;
                break;
            }
        }
        if (index < 0) return false;

        var removed = current[index];
        var next = new ArcUploadedFile[current.Length - 1];
        if (index > 0) Array.Copy(current, 0, next, 0, index);
        if (index + 1 < current.Length) Array.Copy(current, index + 1, next, index, current.Length - index - 1);

        _localFiles.Value = next;
        OnFileRemoved?.Invoke(removed);
        return true;
    }

    /// <summary>Clears all files and validation error messages.</summary>
    public void ClearFiles()
    {
        _localFiles.Value = [];
        _validationError.Value = null;
    }

    partial void OnBuilding(ref ComponentMountContext ctx, ref DisposableBag disposables)
    {
        AttachArena(ctx.Arena);
        _lastSyncedFiles = Files;
        _localFiles.Value = Files is not null ? [.. Files] : [];
        _localFiles.Attach(ref disposables);
        _dragActive.Attach(ref disposables);
        _validationError.Attach(ref disposables);
    }

    partial void OnBuilt(ref ComponentMountContext ctx, NodeId rootNode, ref DisposableBag disposables)
    {
        var scheduler = ReactiveScheduler.Current;
        _mountedScheduler = scheduler;
        disposables.Add(new ActionDisposable(() => _mountedScheduler = null));
        disposables.Add(new ReactiveEffect(() =>
        {
            var next = Files;
            if (!ReferenceEquals(next, _lastSyncedFiles))
            {
                _lastSyncedFiles = next;
                _localFiles.Value = next is not null ? [.. next] : [];
            }
        }, scheduler));

        ApplyRootSemantics(ctx.Arena, rootNode, role: SemanticsRole.Group, name: "File Dropzone", isEnabled: !Disabled);
        BindConfigThemeIfPresent(ctx.Arena, rootNode, ref disposables);
    }

    protected override void RegisterOwnStyleSheet(
        NodeArena arena,
        in ResolvedTheme theme,
        StyleSheetCache cache,
        ArcConfigProvider? config)
    {
        var global = ResolveArcToken(in theme, config, out var patchHash);
        var token = ArcEditorToken.FromGlobal(in global);
        ActiveStyleSheet = RegisterGeneratedStyleSheet(arena, in theme, in token, cache, patchHash);
    }

    private void HandleBrowseClick()
    {
        if (Disabled) return;
        if (OnBrowseRequest is not null)
        {
            OnBrowseRequest.Invoke();
            return;
        }
        var svc = ResolveFileDialogService();
        if (svc is { IsSupported: true })
        {
            UiAsyncRuntime.ObserveTask(BrowseFilesAsync());
        }
    }

    /// <summary>
    /// Opens the configured or ambient <see cref="IFileDialogService"/> (honoring <see cref="AcceptExtensions"/>
    /// and <see cref="Multiple"/>) and adds all accepted selections via <see cref="AddFiles"/>.
    /// </summary>
    public async Task<IReadOnlyList<ArcUploadedFile>> BrowseFilesAsync(CancellationToken cancellationToken = default)
    {
        if (Disabled) return [];

        var service = ResolveFileDialogService();
        if (service is not { IsSupported: true })
        {
            return [];
        }

        var acceptStr = AcceptExtensions is { Count: > 0 } exts ? string.Join(",", exts) : null;
        var picked = await service.ShowOpenFileDialogAsync(
            new OpenFileDialogOptions
            {
                Title = DialogTitle,
                AllowMultiple = Multiple,
                Filters = FileDialogFilter.FromAcceptString(acceptStr)
            },
            cancellationToken).ConfigureAwait(false);
        if (picked.Count == 0) return [];

        var incoming = new ArcUploadedFile[picked.Count];
        for (var i = 0; i < picked.Count; i++)
        {
            var f = picked[i];
            var name = !string.IsNullOrWhiteSpace(f.Name) ? f.Name : Path.GetFileName(f.Path);
            incoming[i] = new ArcUploadedFile($"file-{Guid.NewGuid():N}", name, f.SizeBytes, null);
        }

        if (_mountedScheduler is { } sched && !sched.CheckAccess())
        {
            var previewAccepted = new List<ArcUploadedFile>(incoming.Length);
            for (var i = 0; i < incoming.Length; i++)
            {
                var candidate = incoming[i];
                if (!IsExtensionAllowed(candidate.Name, AcceptExtensions)) continue;
                if (MaxFileSizeBytes > 0 && candidate.SizeBytes > MaxFileSizeBytes) continue;
                previewAccepted.Add(candidate);
                if (!Multiple) break;
            }
            sched.PostToFrame(() => _ = AddFiles(incoming));
            return previewAccepted;
        }

        return AddFiles(incoming);
    }

    private IFileDialogService? ResolveFileDialogService()
        => FileDialogService ?? FileDialogAmbient.TryGet(MountedArena);

    private void HandleDragEnter(RoutedEvent evt)
    {
        if (Disabled || evt.DataTransfer is not { HasFiles: true } dt) return;
        _dragActive.Value = true;
        dt.DropEffect = DragDropEffect.Copy;
        evt.PreventDefault();
    }

    private void HandleDragOver(RoutedEvent evt)
    {
        if (Disabled || evt.DataTransfer is not { HasFiles: true } dt)
        {
            _dragActive.Value = false;
            return;
        }
        _dragActive.Value = true;
        dt.DropEffect = DragDropEffect.Copy;
        evt.PreventDefault();
        evt.StopPropagation();
    }

    private void HandleDrop(RoutedEvent evt)
    {
        _dragActive.Value = false;
        if (Disabled || evt.DataTransfer is not { HasFiles: true } dt) return;
        var incoming = new ArcUploadedFile[dt.Files.Count];
        for (var i = 0; i < dt.Files.Count; i++)
        {
            var f = dt.Files[i];
            var name = !string.IsNullOrWhiteSpace(f.Name) ? f.Name : Path.GetFileName(f.Path);
            incoming[i] = new ArcUploadedFile($"drop-{Guid.NewGuid():N}", name, f.SizeBytes, f.ContentType);
        }
        _ = AddFiles(incoming);
        dt.DropEffect = DragDropEffect.Copy;
        evt.PreventDefault();
        evt.StopPropagation();
    }

    private void HandleZoneLeave() => _dragActive.Value = false;

    private static bool IsExtensionAllowed(string fileName, IReadOnlyList<string>? allowed)
    {
        if (allowed is null || allowed.Count == 0) return true;
        var ext = Path.GetExtension(fileName);
        if (string.IsNullOrEmpty(ext)) return false;

        for (var i = 0; i < allowed.Count; i++)
        {
            var candidate = allowed[i]?.Trim();
            if (string.IsNullOrEmpty(candidate)) continue;
            if (string.Equals(candidate, "*", StringComparison.Ordinal) || string.Equals(candidate, ".*", StringComparison.Ordinal))
            {
                return true;
            }
            var clean = candidate.TrimStart('*', '.');
            if (clean.Length == 0)
            {
                return true;
            }
            var normalized = "." + clean;
            if (string.Equals(ext, normalized, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }
        return false;
    }

    private static string FormatFileMeta(ArcUploadedFile file)
        => string.IsNullOrEmpty(file.Error) ? FormatByteSize(file.SizeBytes) : file.Error;

    /// <summary>Formats a byte count into a compact human-readable label (e.g. <c>1.4 MB</c>).</summary>
    public static string FormatByteSize(long bytes)
    {
        var inv = CultureInfo.InvariantCulture;
        if (bytes < 1024L) return string.Create(inv, $"{Math.Max(0L, bytes)} B");
        if (bytes < 1024L * 1024L) return string.Create(inv, $"{bytes / 1024.0:0.#} KB");
        if (bytes < 1024L * 1024L * 1024L) return string.Create(inv, $"{bytes / (1024.0 * 1024.0):0.##} MB");
        return string.Create(inv, $"{bytes / (1024.0 * 1024.0 * 1024.0):0.##} GB");
    }
}
