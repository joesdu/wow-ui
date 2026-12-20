using WowUI.Core;
using WowUI.Platform.Abstractions;
using WowUI.Style;

namespace WowUI.ArcDesign;

/// <summary>
/// Circular or rounded avatar upload control (<c>ArcAvatarUpload.wowui</c> + <c>ArcAvatarUpload.wowui.cs</c>)
/// displaying an image preview, uppercase initials, or user icon with pick/change, uploading spinner, and remove actions.
/// </summary>
public partial class ArcAvatarUpload
{
    private NodeId _imageNode = NodeId.None;
    private WowUI.Reactive.ReactiveScheduler? _mountedScheduler;

    /// <summary>Underlying <see cref="ElementTag.Image"/> node when <see cref="ImageUrl"/> is set.</summary>
    public NodeId ImageNode => _imageNode;

    /// <summary>
    /// Optional native or mock <see cref="IFileDialogService"/> used when <see cref="OnPickFile"/> is not set.
    /// Defaults to the host's ambient service registered via <see cref="FileDialogAmbient"/> for the active window.
    /// </summary>
    public IFileDialogService? FileDialogService { get; set; }

    /// <summary>Accepted image file filter string (defaults to common image extensions).</summary>
    public string? Accept { get; set; } = ".png,.jpg,.jpeg,.webp,.gif,.bmp";

    /// <summary>Optional title displayed in the native system file picker dialog.</summary>
    public string? DialogTitle { get; set; }

    /// <summary>Optional callback invoked after the user picks an image file via <see cref="IFileDialogService"/>.</summary>
    public Action<SelectedFileInfo>? OnFileSelected { get; set; }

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
    /// updates <see cref="ImageUrl"/> to the chosen path, and invokes <see cref="OnFileSelected"/>.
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
        void CommitToUi()
        {
            ImageUrl = selected.Path;
            OnFileSelected?.Invoke(selected);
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

        return selected;
    }

    private IFileDialogService? ResolveFileDialogService()
        => FileDialogService ?? FileDialogAmbient.TryGet(MountedArena);

    /// <summary>Triggers the avatar removal callback if interactive and an image is present.</summary>
    public void Remove()
    {
        if (Disabled || Uploading || !HasImage) return;
        if (OnRemove is null)
        {
            ImageUrl = null;
        }
        OnRemove?.Invoke();
    }

    partial void OnBuilding(ref ComponentMountContext ctx, ref DisposableBag disposables)
    {
        AttachArena(ctx.Arena);
    }

    partial void OnBuilt(ref ComponentMountContext ctx, NodeId rootNode, ref DisposableBag disposables)
    {
        var arena = ctx.Arena;
        var scheduler = WowUI.Reactive.ReactiveScheduler.Current;
        _mountedScheduler = scheduler;
        disposables.Add(new ActionDisposable(() => _mountedScheduler = null));
        disposables.Add(new WowUI.Reactive.ReactiveEffect(() =>
        {
            var url = ImageUrl;
            if (!_imageNode.IsNone && arena.IsAlive(_imageNode))
            {
                arena.SetText(_imageNode, url ?? string.Empty);
                arena.MarkDirty(_imageNode, DirtyFlags.Paint);
            }
        }, scheduler));
        ApplyRootSemantics(arena, rootNode, role: SemanticsRole.Group, name: "Avatar Upload", isEnabled: !Disabled);
        BindConfigThemeIfPresent(arena, rootNode, ref disposables);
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
