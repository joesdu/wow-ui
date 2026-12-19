using WowUI.AntDesign;
using WowUI.Core;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.AntDesign.Web3;

/// <summary>
/// Ant Design Web3 NFT display card (<c>Web3NftCard.wowui</c> + <c>Web3NftCard.wowui.cs</c>)
/// composing <see cref="Web3NftImage"/>, <see cref="Web3CryptoPrice"/>, optional <see cref="FooterSlot"/>,
/// and a primary call-to-action button.
/// </summary>
public partial class Web3NftCard
{
    private NodeId _collectionNode = NodeId.None;
    private NodeId _titleNode = NodeId.None;
    private NodeId _actionButtonNode = NodeId.None;

    /// <summary>Optional custom footer slot projected above the card action button (maps to named slot <c>"footer"</c>).</summary>
    public WowSlot? FooterSlot
    {
        get => GetSlot("footer");
        set => SetSlot("footer", value);
    }

    /// <summary>Collection label node when visible.</summary>
    public NodeId CollectionNode => _collectionNode;

    /// <summary>NFT title text node.</summary>
    public NodeId TitleNode => _titleNode;

    /// <summary>Card call-to-action button node when <see cref="ShowAction"/> is enabled.</summary>
    public NodeId ActionButtonNode => _actionButtonNode;

    /// <summary>Resolved NFT title (<see cref="Name"/> override or <see cref="Web3NftMetadata.Name"/>).</summary>
    public string EffectiveName => !string.IsNullOrEmpty(Name) ? Name : (Metadata?.Name ?? string.Empty);

    /// <summary>Resolved collection title.</summary>
    public string EffectiveCollectionName => !string.IsNullOrEmpty(CollectionName)
        ? CollectionName
        : (Metadata?.CollectionName ?? string.Empty);

    /// <summary>Resolved token identifier.</summary>
    public string EffectiveTokenId => !string.IsNullOrEmpty(TokenId)
        ? TokenId
        : (Metadata?.TokenId ?? string.Empty);

    /// <summary>Resolved NFT price balance.</summary>
    public Web3Balance? EffectivePrice => Price ?? Metadata?.Price;

    /// <summary>Resolved NFT description.</summary>
    public string EffectiveDescription => !string.IsNullOrEmpty(Description)
        ? Description
        : (Metadata?.Description ?? string.Empty);

    /// <summary>Resolved NFT artwork URL.</summary>
    public string? EffectiveImageUrl => !string.IsNullOrWhiteSpace(ImageUrl)
        ? ImageUrl
        : Metadata?.ImageUrl;

    private string FormattedTokenId => string.IsNullOrEmpty(EffectiveTokenId) ? string.Empty : $"#{EffectiveTokenId}";

    /// <summary>Programmatically invokes the card action callback with the effective <see cref="Web3NftMetadata"/>.</summary>
    public void TriggerAction()
    {
        OnActionClick?.Invoke(BuildEffectiveMetadata());
    }

    partial void OnBuilding(ref ComponentMountContext ctx, ref DisposableBag disposables) => AttachArena(ctx.Arena);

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

        var name = EffectiveName;
        var collection = EffectiveCollectionName;
        var tokenId = EffectiveTokenId;
        var description = EffectiveDescription;
        var price = EffectivePrice;

        var title = !string.IsNullOrWhiteSpace(name)
            ? name
            : (!string.IsNullOrWhiteSpace(tokenId) ? $"NFT #{tokenId}" : "NFT");
        var help = !string.IsNullOrWhiteSpace(description)
            ? description
            : (!string.IsNullOrWhiteSpace(collection) ? collection : null);

        ApplyRootSemantics(
            arena,
            rootNode,
            role: SemanticsRole.Group,
            name: title,
            value: price?.FormatWithSymbol(),
            helpText: help);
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

    private void HandleActionClick() => TriggerAction();

    private Web3NftMetadata? BuildEffectiveMetadata()
    {
        if (Metadata is not null)
        {
            return Metadata with
            {
                Name = EffectiveName,
                CollectionName = EffectiveCollectionName,
                TokenId = EffectiveTokenId,
                Description = EffectiveDescription,
                ImageUrl = EffectiveImageUrl,
                Price = EffectivePrice
            };
        }

        if (string.IsNullOrEmpty(EffectiveName) && string.IsNullOrEmpty(EffectiveTokenId))
        {
            return null;
        }

        return new Web3NftMetadata(
            Name: EffectiveName,
            CollectionName: EffectiveCollectionName,
            TokenId: EffectiveTokenId,
            Description: EffectiveDescription,
            ImageUrl: EffectiveImageUrl,
            Price: EffectivePrice);
    }
}
