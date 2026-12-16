using WowUI.Style;

namespace WowUI.AntDesign;

/// <summary>
/// Ant Design v5 Component Token for Typography (<see cref="AntTitle"/>, <see cref="AntText"/>, <see cref="AntParagraph"/>).
/// </summary>
[DesignToken]
public readonly record struct TypographyToken(
    AliasToken Alias,
    float TitleMarginTopEm,
    float TitleMarginBottomEm,
    int TitleFontWeight,
    ColorRgba TitleColor,
    ColorRgba TextColor,
    ColorRgba SecondaryColor,
    ColorRgba SuccessColor,
    ColorRgba WarningColor,
    ColorRgba DangerColor,
    ColorRgba DisabledColor,
    ColorRgba CodeBg,
    ColorRgba CodeBorderColor,
    float CodeBorderRadius,
    float ParagraphMarginBottom) : IComponentToken<TypographyToken>
{
    static TypographyToken IComponentToken<TypographyToken>.FromAlias(in AliasToken alias)
        => FromAlias(in alias, default);

    /// <summary>Derives Ant Design v5 Typography defaults from <paramref name="alias"/> and applies optional overrides.</summary>
    public static TypographyToken FromAlias(in AliasToken alias, in TypographyTokenPatch patch = default)
    {
        var defaults = new TypographyToken(
            Alias: alias,
            TitleMarginTopEm: 1.2f,
            TitleMarginBottomEm: 0.5f,
            TitleFontWeight: alias.FontWeightStrong,
            TitleColor: alias.ColorTextHeading,
            TextColor: alias.ColorText,
            SecondaryColor: alias.ColorTextDescription,
            SuccessColor: alias.ColorSuccess,
            WarningColor: alias.ColorWarning,
            DangerColor: alias.ColorError,
            DisabledColor: alias.ColorTextDisabled,
            CodeBg: alias.ColorFillTertiary,
            CodeBorderColor: alias.ColorBorderSecondary,
            CodeBorderRadius: alias.BorderRadiusXS,
            ParagraphMarginBottom: alias.FontSize);
        return patch.HasAnyOverride ? patch.ApplyTo(in defaults) : defaults;
    }
}

/// <summary>
/// Ant Design v5 Component Token for Divider (<see cref="AntDivider"/>).
/// </summary>
[DesignToken]
public readonly record struct DividerToken(
    AliasToken Alias,
    float TextPaddingInlineEm,
    float OrientationMarginPercent,
    float VerticalMarginInline,
    float HorizontalMarginBlock,
    float HorizontalWithTextMarginBlock,
    float LineWidth,
    ColorRgba ColorSplit,
    ColorRgba TextColor,
    float FontSize,
    int FontWeight) : IComponentToken<DividerToken>
{
    static DividerToken IComponentToken<DividerToken>.FromAlias(in AliasToken alias)
        => FromAlias(in alias, default);

    /// <summary>Derives Ant Design v5 Divider defaults from <paramref name="alias"/> and applies optional overrides.</summary>
    public static DividerToken FromAlias(in AliasToken alias, in DividerTokenPatch patch = default)
    {
        var defaults = new DividerToken(
            Alias: alias,
            TextPaddingInlineEm: 1.0f,
            OrientationMarginPercent: 0.05f,
            VerticalMarginInline: alias.MarginXS,
            HorizontalMarginBlock: alias.MarginLG,
            HorizontalWithTextMarginBlock: alias.Margin,
            LineWidth: alias.LineWidth,
            ColorSplit: alias.ColorSplit,
            TextColor: alias.ColorTextHeading,
            FontSize: alias.FontSizeLG,
            FontWeight: 500);
        return patch.HasAnyOverride ? patch.ApplyTo(in defaults) : defaults;
    }
}

/// <summary>
/// Ant Design v5 Component Token for Space and Flex gap presets (<see cref="AntSpace"/>, <see cref="AntFlex"/>).
/// </summary>
[DesignToken]
public readonly record struct SpaceToken(
    AliasToken Alias,
    float GapSmall,
    float GapMiddle,
    float GapLarge) : IComponentToken<SpaceToken>
{
    static SpaceToken IComponentToken<SpaceToken>.FromAlias(in AliasToken alias)
        => FromAlias(in alias, default);

    /// <summary>Derives Ant Design v5 Space defaults (<c>Small=8</c>, <c>Middle=16</c>, <c>Large=24</c> in default theme) and applies optional overrides.</summary>
    public static SpaceToken FromAlias(in AliasToken alias, in SpaceTokenPatch patch = default)
    {
        var defaults = new SpaceToken(
            Alias: alias,
            GapSmall: alias.SizeXS,
            GapMiddle: alias.Size,
            GapLarge: alias.SizeLG);
        return patch.HasAnyOverride ? patch.ApplyTo(in defaults) : defaults;
    }
}
