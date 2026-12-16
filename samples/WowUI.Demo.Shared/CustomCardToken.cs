using WowUI.Style;

namespace WowUI.Demo.Shared;

/// <summary>
/// Custom component-specific Design Token used to verify &lt;style token="CustomCardToken"&gt; code generation.
/// </summary>
[DesignToken]
public readonly record struct CustomCardToken(
    ColorRgba SurfaceBg,
    ColorRgba AccentBorder,
    ColorRgba HeadingColor,
    float CardPadding,
    float CardRadius,
    float HeadingSize) : IComponentToken<CustomCardToken>
{
    public static CustomCardToken FromAlias(in AliasToken alias) => new(
        SurfaceBg: alias.ColorBgContainer,
        AccentBorder: alias.ColorPrimary,
        HeadingColor: alias.ColorText,
        CardPadding: alias.PaddingMD,
        CardRadius: alias.BorderRadiusLG,
        HeadingSize: alias.FontSizeLG);

    public uint GetHash() => unchecked((uint)HashCode.Combine(
        SurfaceBg, AccentBorder, HeadingColor, CardPadding, CardRadius, HeadingSize));
}
