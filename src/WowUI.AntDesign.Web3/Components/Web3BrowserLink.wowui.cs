using WowUI.AntDesign;
using WowUI.Core;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.AntDesign.Web3;

/// <summary>
/// Ant Design Web3 block explorer link component (<c>Web3BrowserLink.wowui</c> + <c>Web3BrowserLink.wowui.cs</c>)
/// resolving multi-chain explorer URLs for addresses, transactions, and tokens across EVM, Solana, Bitcoin, TON, Sui, and TRON.
/// </summary>
public partial class Web3BrowserLink
{
    private readonly ScopedState<Web3Context?> _ambientContext = new();
    private NodeId _linkNode = NodeId.None;
    private NodeId _labelNode = NodeId.None;

    /// <summary>Interactive button/link node.</summary>
    public NodeId LinkNode => _linkNode;

    /// <summary>Display text node.</summary>
    public NodeId LabelNode => _labelNode;

    /// <summary>Effective blockchain network (explicit <see cref="Chain"/> prop, ambient context chain, or <see cref="Web3Chains.Ethereum"/>).</summary>
    public Web3Chain EffectiveChain => Chain ?? _ambientContext.Value?.Chain.Value ?? Web3Chains.Ethereum;

    /// <summary>Effective resource identifier (<see cref="TransactionHash"/> for transactions, <see cref="Address"/> for addresses/tokens).</summary>
    public string EffectiveTargetValue => Type == Web3BrowserLinkType.Transaction
        ? (TransactionHash ?? Address ?? string.Empty)
        : (Address ?? TransactionHash ?? string.Empty);

    /// <summary>Fully resolved block explorer URL for <see cref="EffectiveChain"/>, <see cref="EffectiveTargetValue"/>, and <see cref="Type"/>.</summary>
    public string ResolvedUrl
    {
        get
        {
            var target = EffectiveTargetValue;
            return string.IsNullOrWhiteSpace(target)
                ? string.Empty
                : Web3Formatting.BuildExplorerUrl(EffectiveChain, target, Type);
        }
    }

    /// <summary>Rendered link caption honoring explicit <see cref="Name"/> or <see cref="Ellipsis"/> truncation.</summary>
    public string DisplayText
    {
        get
        {
            if (!string.IsNullOrWhiteSpace(Name))
            {
                return Name;
            }
            var target = EffectiveTargetValue;
            return Ellipsis
                ? Web3Formatting.FormatAddress(target, HeadChars, TailChars)
                : target;
        }
    }

    /// <summary>Invokes <see cref="OnNavigate"/> with <see cref="ResolvedUrl"/> when non-empty.</summary>
    public void Navigate()
    {
        var url = ResolvedUrl;
        if (!string.IsNullOrEmpty(url))
        {
            OnNavigate?.Invoke(url);
        }
    }

    partial void OnBuilding(ref ComponentMountContext ctx, ref DisposableBag disposables)
    {
        AttachArena(ctx.Arena);
        _ambientContext.Attach(ref disposables);
        _ambientContext.Value = Web3Context.TryGetCurrent(ctx.Arena);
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

        var display = DisplayText;
        var url = ResolvedUrl;
        var chain = EffectiveChain;
        var locale = Web3Context.GetLocale(arena, rootNode);
        var label = !string.IsNullOrWhiteSpace(display) ? display : locale.ViewOnExplorer;
        var hasUrl = !string.IsNullOrEmpty(url);

        ApplyRootSemantics(
            arena,
            rootNode,
            role: SemanticsRole.Button,
            name: label,
            value: hasUrl ? url : null,
            helpText: $"{locale.ViewOnExplorer} ({chain.Name})",
            isEnabled: hasUrl,
            isFocusable: hasUrl);
    }

    /// <inheritdoc />
    protected override void OnMounted()
    {
        base.OnMounted();
        if (MountedArena is { } arena && !RootNode.IsNone && arena.IsAlive(RootNode))
        {
            var scoped = Web3Context.TryGetForNode(arena, RootNode);
            if (scoped is not null && !ReferenceEquals(_ambientContext.Peek(), scoped))
            {
                _ambientContext.Value = scoped;
            }
            SyncSemantics(arena, RootNode);
        }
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

    private void HandleNavigateClick() => Navigate();
}
