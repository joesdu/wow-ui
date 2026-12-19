using WowUI.AntDesign;
using WowUI.Core;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.AntDesign.Web3;

/// <summary>
/// Ant Design Web3 NFT artwork container (<c>Web3NftImage.wowui</c> + <c>Web3NftImage.wowui.cs</c>)
/// handling loading, ready, and deterministic fallback states via <see cref="SimulateLoadError"/> and <see cref="ResetError"/>.
/// </summary>
public partial class Web3NftImage
{
    private readonly ScopedState<bool> _hasError = new(false);
    private NodeId _imageNode = NodeId.None;
    private NodeId _fallbackNode = NodeId.None;
    private NodeId _fallbackTextNode = NodeId.None;

    /// <summary>Underlying <see cref="ElementTag.Image"/> node when artwork is active.</summary>
    public NodeId ImageNode => _imageNode;

    /// <summary>Fallback placeholder container node when showing fallback state.</summary>
    public NodeId FallbackNode => _fallbackNode;

    /// <summary>Fallback text node displaying <see cref="ResolvedFallbackText"/>.</summary>
    public NodeId FallbackTextNode => _fallbackTextNode;

    /// <summary>True when an image load error has been signaled via <see cref="SimulateLoadError"/>.</summary>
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
        disposables.Add(new ReactiveEffect(() =>
        {
            if (!arena.IsAlive(rootNode)) return;
            SyncSemantics(arena, rootNode);
        }, ReactiveScheduler.Current));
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
