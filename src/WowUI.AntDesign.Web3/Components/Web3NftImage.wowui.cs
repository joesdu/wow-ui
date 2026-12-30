using WowUI.Core;
using WowUI.Reactive;
using WowUI.Rendering.Abstractions;
using WowUI.Style;

namespace WowUI.AntDesign.Web3;

/// <summary>
/// Ant Design Web3 NFT artwork container (<c>Web3NftImage.wowui</c> + <c>Web3NftImage.wowui.cs</c>)
/// handling loading, ready, and deterministic fallback states via <see cref="SimulateLoadError"/> and <see cref="ResetError"/>.
/// </summary>
public partial class Web3NftImage
{
    private readonly ScopedState<bool> _hasError = new(false);
    private NodeId _boundImageNode = NodeId.None;
    private string? _failedUrl;

    /// <summary>Optional explicit <see cref="RenderFramePipeline"/> override (auto-resolved from the mounted <see cref="NodeArena"/> when null).</summary>
    public RenderFramePipeline? Pipeline { get; set; }

    /// <summary>Optional explicit <see cref="AsyncImageLoader"/> override (defaults to the active pipeline's <see cref="RenderFramePipeline.ImageLoader"/>).</summary>
    public AsyncImageLoader? ImageLoader { get; set; }

    /// <summary>Currently bound decoded <see cref="ImageKey"/>, or <see cref="ImageKey.None"/> when unloaded or showing fallback.</summary>
    public ImageKey LoadedImageKey { get; private set; } = ImageKey.None;

    /// <summary>Underlying <see cref="ElementTag.Image"/> node when artwork is active.</summary>
    public NodeId ImageNode { get; private set; } = NodeId.None;

    /// <summary>Fallback placeholder container node when showing fallback state.</summary>
    public NodeId FallbackNode { get; private set; } = NodeId.None;

    /// <summary>Fallback text node displaying <see cref="ResolvedFallbackText"/>.</summary>
    public NodeId FallbackTextNode { get; private set; } = NodeId.None;

    /// <summary>True when loading <see cref="ImageUrl"/> failed or an error was signaled via <see cref="SimulateLoadError"/>.</summary>
    public bool HasError => _hasError.Value;

    /// <summary>True when rendering the safe fallback placeholder (either <see cref="HasError"/> or missing <see cref="ImageUrl"/>).</summary>
    public bool IsShowingFallback => !Loading && (HasError || string.IsNullOrWhiteSpace(ImageUrl));

    /// <summary>Resolved caption shown in fallback mode.</summary>
    public string ResolvedFallbackText
    {
        get
        {
            if (!string.IsNullOrWhiteSpace(FallbackText))
            {
                return FallbackText;
            }
            if (!string.IsNullOrWhiteSpace(Name))
            {
                return Name;
            }
            return Web3Context.GetLocale(MountedArena, RootNode).NftFallback;
        }
    }

    private string StatusAttribute => Loading
        ? "loading"
        : (IsShowingFallback ? "error" : "ready");

    /// <summary>Deterministically enters the image error fallback state and invokes <see cref="OnError"/>.</summary>
    public void SimulateLoadError()
    {
        _hasError.Value = true;
        OnError?.Invoke();
    }

    /// <summary>Clears <see cref="HasError"/> so the image container can retry rendering <see cref="ImageUrl"/>.</summary>
    public void ResetError()
    {
        _failedUrl = null;
        _hasError.Value = false;
    }

    /// <summary>Clears loading and error states and invokes <see cref="OnLoad"/>.</summary>
    public void NotifyLoaded()
    {
        _hasError.Value = false;
        Loading = false;
        OnLoad?.Invoke();
    }

    partial void OnBuilding(ref ComponentMountContext ctx, ref DisposableBag disposables)
    {
        AttachArena(ctx.Arena);
        _hasError.Attach(ref disposables);
    }

    partial void OnBuilt(ref ComponentMountContext ctx, NodeId rootNode, ref DisposableBag disposables)
    {
        var arena = ctx.Arena;
        var scheduler = ReactiveScheduler.Current;

        disposables.Add(new ActionDisposable(() =>
        {
            if (!_boundImageNode.IsNone)
            {
                NodeImageBinding.Unbind(arena, _boundImageNode);
                _boundImageNode = NodeId.None;
            }
            if (!ImageNode.IsNone)
            {
                NodeImageBinding.Unbind(arena, ImageNode);
            }
            LoadedImageKey = ImageKey.None;
        }));

        disposables.Add(new ReactiveEffect(() =>
        {
            var url = ImageUrl;
            var isLoading = Loading;
            var isFallback = IsShowingFallback;

            if (isLoading || isFallback || string.IsNullOrWhiteSpace(url) || ImageNode.IsNone || !arena.IsAlive(ImageNode))
            {
                if (!_boundImageNode.IsNone)
                {
                    NodeImageBinding.Unbind(arena, _boundImageNode);
                    _boundImageNode = NodeId.None;
                }
                LoadedImageKey = ImageKey.None;
                return;
            }

            if (!_boundImageNode.IsNone && _boundImageNode != ImageNode)
            {
                NodeImageBinding.Unbind(arena, _boundImageNode);
            }
            _boundImageNode = ImageNode;

            NodeImageBinding.BindSource(
                arena,
                ImageNode,
                url,
                ImageFit.Cover,
                fallback: null,
                onLoaded: (key, _) =>
                {
                    LoadedImageKey = key;
                    OnLoad?.Invoke();
                },
                onError: () =>
                {
                    _failedUrl = url;
                    SimulateLoadError();
                },
                loaderOverride: ImageLoader,
                pipelineOverride: Pipeline);
        }, scheduler));

        // A failed URL must not block the next one: leave the error state as soon as ImageUrl points elsewhere.
        disposables.Add(new ReactiveEffect(() =>
        {
            var url = ImageUrl;
            if (_failedUrl is not null && !string.Equals(url, _failedUrl, StringComparison.Ordinal))
            {
                ResetError();
            }
        }, scheduler));

        disposables.Add(new ReactiveEffect(() =>
        {
            if (!arena.IsAlive(rootNode)) return;
            SyncSemantics(arena, rootNode);
        }, scheduler));
        BindConfigThemeIfPresent(arena, rootNode, ref disposables);
    }

    /// <inheritdoc />
    protected override void SyncSemantics(NodeArena arena, NodeId rootNode)
    {
        if (rootNode.IsNone || !arena.IsAlive(rootNode)) return;

        var isLoading = Loading;
        var isFallback = IsShowingFallback;
        var fallback = !string.IsNullOrWhiteSpace(FallbackText)
            ? FallbackText!
            : (!string.IsNullOrWhiteSpace(Name) ? Name! : Web3Context.GetLocale(arena, rootNode).NftFallback);
        var label = !string.IsNullOrWhiteSpace(Name) ? Name! : fallback;
        var status = isLoading ? "loading" : (isFallback ? "error" : "ready");

        ApplyRootSemantics(
            arena,
            rootNode,
            role: SemanticsRole.Group,
            name: label,
            value: status,
            helpText: isFallback ? fallback : null);
    }

    /// <inheritdoc />
    protected override void RegisterOwnStyleSheet(
        NodeArena arena,
        in ResolvedTheme theme,
        StyleSheetCache cache,
        ConfigProvider? config)
    {
        var token = Web3ThemeToken.FromAlias(theme.Alias);
        ActiveStyleSheet = RegisterGeneratedStyleSheet(arena, in theme, in token, cache, 0u);
    }
}
