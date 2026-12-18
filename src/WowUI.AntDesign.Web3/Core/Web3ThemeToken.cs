using WowUI.Style;

namespace WowUI.AntDesign.Web3;

/// <summary>
/// Ant Design Web3 component-level Design Token derived from <see cref="AliasToken"/>
/// for both Light and Dark theme algorithms.
/// </summary>
[DesignToken]
public readonly record struct Web3ThemeToken(
    AliasToken Alias,
    ColorRgba ConnectButtonBg,
    ColorRgba ModalSidebarBg,
    ColorRgba WalletCardBg,
    ColorRgba WalletCardHoverBg,
    ColorRgba AddressBg,
    ColorRgba PricePositiveColor,
    ColorRgba PriceNegativeColor,
    ColorRgba PayPanelBorderColor,
    ColorRgba BadgeChainBg) : IComponentToken<Web3ThemeToken>
{
    static Web3ThemeToken IComponentToken<Web3ThemeToken>.FromAlias(in AliasToken alias)
        => FromAlias(in alias, default);

    /// <summary>
    /// Derives Ant Design Web3 visual defaults from <paramref name="alias"/> (adapting automatically to Light and Dark
    /// themes) and applies optional <paramref name="patch"/> overrides.
    /// </summary>
    public static Web3ThemeToken FromAlias(in AliasToken alias, in Web3ThemeTokenPatch patch = default)
    {
        var isDark = alias.Map.IsDark;
        var defaults = new Web3ThemeToken(
            Alias: alias,
            ConnectButtonBg: isDark ? alias.ColorBgElevated : alias.ColorBgContainer,
            ModalSidebarBg: isDark ? FastColor.Lighten(alias.ColorBgBase, 0.05f) : alias.ColorBgLayout,
            WalletCardBg: isDark ? alias.ColorBgElevated : alias.ColorFillQuaternary,
            WalletCardHoverBg: isDark ? alias.ColorFillSecondary : alias.ColorPrimaryBg,
            AddressBg: isDark ? alias.ColorFillTertiary : alias.ColorFillQuaternary,
            PricePositiveColor: alias.ColorSuccess,
            PriceNegativeColor: alias.ColorError,
            PayPanelBorderColor: alias.ColorBorderSecondary,
            BadgeChainBg: isDark ? alias.ColorPrimaryBg : alias.ColorFillSecondary);
        return patch.HasAnyOverride ? patch.ApplyTo(in defaults) : defaults;
    }
}
