using WowUI.Core;
using WowUI.Style;

namespace WowUI.AntDesign.Web3;

/// <summary>
/// Zero-reflection stylesheet registry for all Ant Design Web3 components (provider + 12 official UI components),
/// supporting bulk <see cref="ThemeSwitchCoordinator"/> registration and single-pass theme resolution.
/// </summary>
public static class Web3ThemeRegistry
{
    private static readonly Web3ConnectModal ConnectModalProto = new();
    private static readonly Web3Connector ConnectorProto = new();
    private static readonly Web3TokenSelect TokenSelectProto = new();
    private static readonly Web3CryptoInput CryptoInputProto = new();
    private static readonly Web3Swap SwapProto = new();
    private static readonly Web3PayPanel PayPanelProto = new();

    /// <summary>Registers all Ant Design Web3 component stylesheets with <paramref name="coordinator"/>.</summary>
    public static void RegisterAllComponents(ThemeSwitchCoordinator coordinator)
    {
        ArgumentNullException.ThrowIfNull(coordinator);

        coordinator.RegisterComponentType<Web3ThemeToken>(Web3ConfigProvider.StyleKey, Web3ConfigProvider.GenerateStyles);
        coordinator.RegisterComponentType<Web3ThemeToken>(Web3ConnectButton.StyleKey, Web3ConnectButton.GenerateStyles);
        coordinator.RegisterComponentType<Web3ThemeToken>(Web3Address.StyleKey, Web3Address.GenerateStyles);
        coordinator.RegisterComponentType<Web3ThemeToken>(Web3BrowserLink.StyleKey, Web3BrowserLink.GenerateStyles);
        coordinator.RegisterComponentType<Web3ThemeToken>(Web3CryptoPrice.StyleKey, Web3CryptoPrice.GenerateStyles);
        coordinator.RegisterComponentType<Web3ThemeToken>(Web3NftImage.StyleKey, Web3NftImage.GenerateStyles);
        coordinator.RegisterComponentType<Web3ThemeToken>(Web3NftCard.StyleKey, Web3NftCard.GenerateStyles);
        coordinator.RegisterComponentType<Web3ThemeToken>(ConnectModalProto.StyleKey, ConnectModalProto.GenerateWeb3Styles);
        coordinator.RegisterComponentType<Web3ThemeToken>(ConnectorProto.StyleKey, ConnectorProto.GenerateWeb3Styles);
        coordinator.RegisterComponentType<Web3ThemeToken>(TokenSelectProto.StyleKey, TokenSelectProto.GenerateWeb3Styles);
        coordinator.RegisterComponentType<Web3ThemeToken>(CryptoInputProto.StyleKey, CryptoInputProto.GenerateWeb3Styles);
        coordinator.RegisterComponentType<Web3ThemeToken>(SwapProto.StyleKey, SwapProto.GenerateWeb3Styles);
        coordinator.RegisterComponentType<Web3ThemeToken>(PayPanelProto.StyleKey, PayPanelProto.GenerateWeb3Styles);
    }

    /// <summary>
    /// Registers all Ant Design Web3 scoped stylesheets into <paramref name="arena"/> for <paramref name="theme"/>
    /// and resolves styles across <paramref name="root"/> in one zero-reflection pass.
    /// </summary>
    public static StyleChangeImpact ApplyWeb3Theme(
        NodeArena arena,
        NodeId root,
        in ResolvedTheme theme,
        StyleSheetCache cache)
    {
        ArgumentNullException.ThrowIfNull(arena);
        ArgumentNullException.ThrowIfNull(cache);

        var token = Web3ThemeToken.FromAlias(theme.Alias);
        Register(arena, in theme, in token, cache, Web3ConfigProvider.StyleKey, Web3ConfigProvider.GenerateStyles);
        Register(arena, in theme, in token, cache, Web3ConnectButton.StyleKey, Web3ConnectButton.GenerateStyles);
        Register(arena, in theme, in token, cache, Web3Address.StyleKey, Web3Address.GenerateStyles);
        Register(arena, in theme, in token, cache, Web3BrowserLink.StyleKey, Web3BrowserLink.GenerateStyles);
        Register(arena, in theme, in token, cache, Web3CryptoPrice.StyleKey, Web3CryptoPrice.GenerateStyles);
        Register(arena, in theme, in token, cache, Web3NftImage.StyleKey, Web3NftImage.GenerateStyles);
        Register(arena, in theme, in token, cache, Web3NftCard.StyleKey, Web3NftCard.GenerateStyles);
        Register(arena, in theme, in token, cache, ConnectModalProto.StyleKey, ConnectModalProto.GenerateWeb3Styles);
        Register(arena, in theme, in token, cache, ConnectorProto.StyleKey, ConnectorProto.GenerateWeb3Styles);
        Register(arena, in theme, in token, cache, TokenSelectProto.StyleKey, TokenSelectProto.GenerateWeb3Styles);
        Register(arena, in theme, in token, cache, CryptoInputProto.StyleKey, CryptoInputProto.GenerateWeb3Styles);
        Register(arena, in theme, in token, cache, SwapProto.StyleKey, SwapProto.GenerateWeb3Styles);
        Register(arena, in theme, in token, cache, PayPanelProto.StyleKey, PayPanelProto.GenerateWeb3Styles);

        return root.IsNone ? StyleChangeImpact.None : StyleResolver.ResolveTree(arena, root);
    }

    private static void Register(
        NodeArena arena,
        in ResolvedTheme theme,
        in Web3ThemeToken token,
        StyleSheetCache cache,
        ComponentStyleKey key,
        TokenStyleFactory<Web3ThemeToken> factory)
    {
        var handle = cache.GetOrCreate(in theme, key, in token, 0u, factory);
        if (cache.TryGetSheet(handle, out var sheet) && sheet is not null)
        {
            StyleResolver.RegisterScopedStyleSheet(arena, sheet);
        }
    }
}
