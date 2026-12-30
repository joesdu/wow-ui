using WowUI.Core;
using WowUI.Platform.Abstractions;
using WowUI.Reactive;
using WowUI.Rendering.Abstractions;
using WowUI.Style;

namespace WowUI.ArcDesign;

/// <summary>
/// Circular or rounded avatar upload control (<c>ArcAvatarUpload.wowui</c> + <c>ArcAvatarUpload.wowui.cs</c>)
/// displaying an image preview, uppercase initials, or user icon with pick/change, uploading spinner, and remove actions.
/// </summary>
public partial class ArcAvatarUpload
{
    private readonly ArcScopedState<bool> _imageLoaded = new(false);
    private ReactiveScheduler? _mountedScheduler;
    private NodeId _boundImageNode = NodeId.None;
    private string? _boundImageUrl;

    /// <summary>Underlying <see cref="ElementTag.Image"/> node when <see cref="ImageUrl"/> is set.</summary>
    public NodeId ImageNode { get; private set; } = NodeId.None;

    /// <summary>True when <see cref="ImageUrl"/> has finished loading and decoding into <see cref="ImageNode"/>.</summary>
    public bool IsImageLoaded => _imageLoaded.Value;

    /// <summary>
    /// Optional native or mock <see cref="IFileDialogService"/> used when <see cref="OnPickFile"/> is not set.
    /// Defaults to the host's ambient service registered via <see cref="FileDialogAmbient"/> for the active window.
    /// </summary>
    public IFileDialogService? FileDialogService { get; set; }

    /// <summary>Optional title displayed in the native system file picker dialog.</summary>
    public string? DialogTitle { get; set; }

    /// <summary>True when <see cref="ImageUrl"/> is non-empty.</summary>
    public bool HasImage => !string.IsNullOrWhiteSpace(ImageUrl);

    internal float EffectiveSizePx => float.IsFinite(SizePx) && SizePx >= 24f ? SizePx : 72f;

    internal float InitialsFontSize => MathF.Max(12f, MathF.Round(EffectiveSizePx * 0.34f));

    internal string FormattedInitials
    {
        get
        {
            var raw = Initials?.Trim();
            if (string.IsNullOrEmpty(raw)) return string.Empty;
            var upper = raw.ToUpperInvariant();
            return upper.Length > 2 ? upper[..2] : upper;
        }
    }

    internal string PrimaryActionLabel => Uploading
        ? "Uploading..."
        : (HasImage ? "Change" : "Upload");

    /// <summary>Triggers <see cref="OnPickFile"/> or opens the active <see cref="IFileDialogService"/> if interactive.</summary>
    public void PickFile()
    {
        if (Disabled || Uploading) return;
        if (OnPickFile is not null)
        {
            OnPickFile.Invoke();
            return;
        }

        var service = ResolveFileDialogService();
        if (service is { IsSupported: true })
        {
            UiAsyncRuntime.ObserveTask(PickFileAsync());
        }
    }

    /// <summary>
    /// Opens the configured or ambient <see cref="IFileDialogService"/> to pick a single avatar image,
    /// updates <see cref="ImageUrl"/> to the chosen path (or in-memory payload URI), and invokes <see cref="OnFileSelected"/>.
    /// </summary>
    public async Task<SelectedFileInfo?> PickFileAsync(CancellationToken cancellationToken = default)
    {
        if (Disabled || Uploading) return null;

        var service = ResolveFileDialogService();
        if (service is not { IsSupported: true })
        {
            return null;
        }

        var picked = await service.ShowOpenFileDialogAsync(
            new OpenFileDialogOptions
            {
                Title = DialogTitle,
                AllowMultiple = false,
                Filters = FileDialogFilter.FromAcceptString(Accept)
            },
            cancellationToken).ConfigureAwait(false);
        if (picked.Count == 0)
        {
            return null;
        }

        var selected = picked[0];
        var resolvedUrl = selected.Path;
        if (selected.ContentBytes is { Length: > 0 } contentBytes
            && (string.IsNullOrWhiteSpace(resolvedUrl) || !File.Exists(resolvedUrl))
            && MountedArena is { } arena
            && NodeImageBinding.TryGetPipeline(arena) is { } pipeline)
        {
            var syntheticUri = $"arc-avatar-upload://{Guid.NewGuid():N}/{selected.Name}";
            try
            {
                var decoded = SimdCodecsImageDecoder.Default.Decode(contentBytes, premultiplyAlpha: true);
                pipeline.Images.Register(ImageKey.FromUri(syntheticUri), decoded);
                resolvedUrl = syntheticUri;
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                // Fall back to selected.Path so callers still observe the selection attempt.
            }
        }

        void CommitToUi()
        {
            ImageUrl = resolvedUrl;
            OnFileSelected?.Invoke(selected);
        }

        if (_mountedScheduler is { } sched && !sched.CheckAccess())
        {
            sched.PostToFrame(CommitToUi);
        }
        else
        {
            CommitToUi();
        }

        return selected;
    }

    private IFileDialogService? ResolveFileDialogService()
        => FileDialogService ?? FileDialogAmbient.TryGet(MountedArena);

    /// <summary>Clears the active avatar image and triggers <see cref="OnRemove"/> if interactive and an image is present.</summary>
    public void Remove()
    {
        if (Disabled || Uploading || !HasImage) return;
        ImageUrl = null;
        OnRemove?.Invoke();
    }

    partial void OnBuilding(ref ComponentMountContext ctx, ref DisposableBag disposables)
    {
        AttachArena(ctx.Arena);
        _imageLoaded.Attach(ref disposables);
    }

    partial void OnBuilt(ref ComponentMountContext ctx, NodeId rootNode, ref DisposableBag disposables)
    {
        var arena = ctx.Arena;
        var scheduler = ReactiveScheduler.Current;
        _mountedScheduler = scheduler;
        disposables.Add(new ActionDisposable(() =>
        {
            _mountedScheduler = null;
            UnbindTrackedImage(arena);
            _imageLoaded.Value = false;
        }));
        disposables.Add(new ReactiveEffect(() =>
        {
            var url = ImageUrl;
            if (!ImageNode.IsNone && arena.IsAlive(ImageNode))
            {
                arena.SetText(ImageNode, url ?? string.Empty);
            }
            SyncImageSource(arena);
        }, scheduler));
        ApplyRootSemantics(arena, rootNode, role: SemanticsRole.Group, name: "Avatar Upload", isEnabled: !Disabled);
        BindConfigThemeIfPresent(arena, rootNode, ref disposables);
    }

    private void SyncImageSource(NodeArena arena)
    {
        var src = ImageUrl;
        if (string.IsNullOrWhiteSpace(src) || ImageNode.IsNone || !arena.IsAlive(ImageNode))
        {
            UnbindTrackedImage(arena);
            _imageLoaded.Value = false;
            return;
        }

        var imageNode = ImageNode;
        if (!_boundImageNode.IsNone && _boundImageNode != imageNode)
        {
            NodeImageBinding.Unbind(arena, _boundImageNode);
            _boundImageNode = NodeId.None;
            _boundImageUrl = null;
        }

        var urlChanged = !string.Equals(_boundImageUrl, src, StringComparison.Ordinal);
        _boundImageNode = imageNode;
        _boundImageUrl = src;

        var syncLoaded = false;
        NodeImageBinding.BindSource(
            arena,
            imageNode,
            src,
            ImageFit.Cover,
            onLoaded: (_, _) =>
            {
                if (_boundImageNode != imageNode || !string.Equals(_boundImageUrl, src, StringComparison.Ordinal) || !arena.IsAlive(imageNode))
                {
                    return;
                }
                syncLoaded = true;
                _imageLoaded.Value = true;
            },
            onError: () =>
            {
                if (_boundImageNode != imageNode || !string.Equals(_boundImageUrl, src, StringComparison.Ordinal) || !arena.IsAlive(imageNode))
                {
                    return;
                }
                _imageLoaded.Value = false;
            });

        if (!syncLoaded)
        {
            if (urlChanged)
            {
                NodeImageBinding.TryGetPipeline(arena)?.ClearNodeImage(imageNode);
            }
            _imageLoaded.Value = false;
        }
    }

    private void UnbindTrackedImage(NodeArena arena)
    {
        if (!_boundImageNode.IsNone)
        {
            NodeImageBinding.Unbind(arena, _boundImageNode);
            _boundImageNode = NodeId.None;
        }
        _boundImageUrl = null;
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
}
