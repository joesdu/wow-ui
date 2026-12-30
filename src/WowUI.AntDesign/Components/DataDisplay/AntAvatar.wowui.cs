using WowUI.Controls;
using WowUI.Core;
using WowUI.Reactive;
using WowUI.Rendering.Abstractions;
using WowUI.Style;

namespace WowUI.AntDesign;

/// <summary>Size preset for <see cref="AntAvatar"/>.</summary>
public enum AntAvatarSize : byte
{
    Default = 0,
    Small = 1,
    Large = 2
}

/// <summary>Shape preset for <see cref="AntAvatar"/>.</summary>
public enum AntAvatarShape : byte
{
    Circle = 0,
    Square = 1
}

/// <summary>Ant Design v5 Avatar (<c>AntAvatar.wowui</c> + <c>AntAvatar.wowui.cs</c>).</summary>
public partial class AntAvatar
{
    private readonly ScopedState<bool> _isImageLoaded = new(false);
    private NodeId _avatarNode = NodeId.None;

    /// <summary>Optional explicit <see cref="RenderFramePipeline"/> override (auto-resolved from the mounted <see cref="NodeArena"/> when null).</summary>
    public RenderFramePipeline? Pipeline { get; set; }

    /// <summary>Optional explicit <see cref="AsyncImageLoader"/> override (defaults to the active pipeline's <see cref="RenderFramePipeline.ImageLoader"/>).</summary>
    public AsyncImageLoader? ImageLoader { get; set; }

    /// <summary>Underlying <see cref="ElementTag.Image"/> node for binding decoded GPU avatar textures.</summary>
    public NodeId ImageNode { get; private set; } = NodeId.None;

    /// <summary>True once <see cref="Src"/> has decoded and bound its texture to <see cref="ImageNode"/>.</summary>
    public bool IsImageLoaded => _isImageLoaded.Value;

    /// <summary>Currently bound decoded <see cref="ImageKey"/>, or <see cref="ImageKey.None"/> while loading or using fallback icon/text.</summary>
    public ImageKey LoadedImageKey { get; private set; } = ImageKey.None;

    /// <summary>Computed avatar diameter/side length in logical pixels.</summary>
    public float EffectiveSizePx => CustomSize ?? Size switch
    {
        AntAvatarSize.Small => 24f,
        AntAvatarSize.Large => 40f,
        _ => 32f
    };

    private float EffectiveFontSize => MathF.Max(10f, EffectiveSizePx * 0.44f);

    partial void OnBuilding(ref ComponentMountContext ctx, ref DisposableBag disposables)
    {
        AttachArena(ctx.Arena);
        _isImageLoaded.Attach(ref disposables);
    }

    partial void OnBuilt(ref ComponentMountContext ctx, NodeId rootNode, ref DisposableBag disposables)
    {
        var arena = ctx.Arena;
        var scheduler = ReactiveScheduler.Current;

        disposables.Add(new ReactiveEffect(() =>
        {
            var sizePx = EffectiveSizePx;
            var bg = BackgroundColor;
            var fg = Color;
            var imgLoaded = IsImageLoaded;
            if (!_avatarNode.IsNone && arena.IsAlive(_avatarNode))
            {
                var decl = new StyleDeclaration { Width = sizePx, Height = sizePx };
                if (!imgLoaded && bg.HasValue) decl.Background = bg.Value;
                if (fg.HasValue) decl.Color = fg.Value;
                StyleResolver.SetInlineStyle(arena, _avatarNode, decl);
            }
            if (!ImageNode.IsNone && arena.IsAlive(ImageNode))
            {
                StyleResolver.SetInlineStyle(arena, ImageNode, new StyleDeclaration { Width = sizePx, Height = sizePx });
            }
        }, scheduler));

        disposables.Add(new ActionDisposable(() =>
        {
            if (!ImageNode.IsNone)
            {
                NodeImageBinding.Unbind(arena, ImageNode);
            }
            LoadedImageKey = ImageKey.None;
            _isImageLoaded.Value = false;
        }));

        disposables.Add(new ReactiveEffect(() =>
        {
            var currentSrc = Src;
            var currentFit = Fit;
            if (ImageNode.IsNone || !arena.IsAlive(ImageNode))
            {
                return;
            }

            var syncLoaded = false;
            NodeImageBinding.BindSource(
                arena,
                ImageNode,
                currentSrc,
                currentFit,
                fallback: null,
                onLoaded: (key, _) =>
                {
                    syncLoaded = true;
                    LoadedImageKey = key;
                    _isImageLoaded.Value = true;
                },
                onError: () =>
                {
                    LoadedImageKey = ImageKey.None;
                    _isImageLoaded.Value = false;
                    OnError?.Invoke();
                },
                loaderOverride: ImageLoader,
                pipelineOverride: Pipeline);

            if (!syncLoaded)
            {
                var activePipeline = Pipeline ?? NodeImageBinding.TryGetPipeline(arena);
                var existing = activePipeline?.GetNodeImage(ImageNode);
                if (string.IsNullOrWhiteSpace(currentSrc) && existing is { Key: var manualKey } && !manualKey.IsNone)
                {
                    LoadedImageKey = manualKey;
                    _isImageLoaded.Value = true;
                }
                else
                {
                    LoadedImageKey = ImageKey.None;
                    _isImageLoaded.Value = false;
                }
            }
        }, scheduler));

        if (!string.IsNullOrEmpty(Alt))
        {
            ApplyRootSemantics(arena, rootNode, role: SemanticsRole.Group, name: Alt);
        }

        BindConfigThemeIfPresent(arena, rootNode, ref disposables);
    }

    protected override void RegisterOwnStyleSheet(NodeArena arena, in ResolvedTheme theme, StyleSheetCache cache, ConfigProvider? config)
    {
        var token = AvatarToken.FromAlias(theme.Alias);
        ActiveStyleSheet = RegisterGeneratedStyleSheet(arena, in theme, in token, cache, 0u);
    }

    private void HandleClick() => OnClick?.Invoke();
}
