using WowUI.Style;

namespace WowUI.AntDesign;

/// <summary>Ant Design v5 Component Token for <see cref="AntAlert"/>.</summary>
[DesignToken]
public readonly record struct AlertToken(
    AliasToken Alias,
    float PaddingVertical,
    float PaddingHorizontal,
    float WithDescriptionPadding,
    float IconSize,
    float WithDescriptionIconSize,
    float BorderRadius) : IComponentToken<AlertToken>
{
    static AlertToken IComponentToken<AlertToken>.FromAlias(in AliasToken alias) => FromAlias(in alias, default);

    public static AlertToken FromAlias(in AliasToken alias, in AlertTokenPatch patch = default)
    {
        var defaults = new AlertToken(
            Alias: alias,
            PaddingVertical: 8f,
            PaddingHorizontal: 12f,
            WithDescriptionPadding: 20f,
            IconSize: 16f,
            WithDescriptionIconSize: 24f,
            BorderRadius: alias.BorderRadiusLG);
        return patch.HasAnyOverride ? patch.ApplyTo(in defaults) : defaults;
    }
}

/// <summary>Ant Design v5 Component Token for <see cref="AntDrawer"/>.</summary>
[DesignToken]
public readonly record struct DrawerToken(
    AliasToken Alias,
    float DefaultWidth,
    float LargeWidth,
    float HeaderPaddingVertical,
    float HeaderPaddingHorizontal,
    float BodyPadding,
    float FooterPaddingBlock,
    float FooterPaddingInline,
    ColorRgba Bg,
    ColorRgba MaskBg,
    BoxShadowToken Shadow,
    int ZIndexPopup) : IComponentToken<DrawerToken>
{
    static DrawerToken IComponentToken<DrawerToken>.FromAlias(in AliasToken alias) => FromAlias(in alias, default);

    public static DrawerToken FromAlias(in AliasToken alias, in DrawerTokenPatch patch = default)
    {
        var defaults = new DrawerToken(
            Alias: alias,
            DefaultWidth: 378f,
            LargeWidth: 736f,
            HeaderPaddingVertical: alias.Padding,
            HeaderPaddingHorizontal: alias.PaddingLG,
            BodyPadding: alias.PaddingLG,
            FooterPaddingBlock: alias.PaddingXS,
            FooterPaddingInline: alias.Padding,
            Bg: alias.ColorBgElevated,
            MaskBg: alias.ColorBgMask,
            Shadow: alias.BoxShadow,
            ZIndexPopup: alias.ZIndexPopupBase);
        return patch.HasAnyOverride ? patch.ApplyTo(in defaults) : defaults;
    }
}

/// <summary>Ant Design v5 Component Token for <see cref="AntPopconfirm"/>.</summary>
[DesignToken]
public readonly record struct PopconfirmToken(
    AliasToken Alias,
    float MinWidth,
    float Padding,
    ColorRgba Bg,
    float BorderRadius,
    BoxShadowToken Shadow,
    ColorRgba IconColor,
    int ZIndexPopup) : IComponentToken<PopconfirmToken>
{
    static PopconfirmToken IComponentToken<PopconfirmToken>.FromAlias(in AliasToken alias) => FromAlias(in alias, default);

    public static PopconfirmToken FromAlias(in AliasToken alias, in PopconfirmTokenPatch patch = default)
    {
        var defaults = new PopconfirmToken(
            Alias: alias,
            MinWidth: 200f,
            Padding: alias.PaddingSM,
            Bg: alias.ColorBgElevated,
            BorderRadius: alias.BorderRadiusLG,
            Shadow: alias.BoxShadowSecondary,
            IconColor: alias.ColorWarning,
            ZIndexPopup: alias.ZIndexPopupBase + 60);
        return patch.HasAnyOverride ? patch.ApplyTo(in defaults) : defaults;
    }
}

/// <summary>Ant Design v5 Component Token for <see cref="AntProgress"/>.</summary>
[DesignToken]
public readonly record struct ProgressToken(
    AliasToken Alias,
    ColorRgba DefaultColor,
    ColorRgba RemainingColor,
    ColorRgba CircleTextColor,
    float LineBorderRadius,
    float CircleSize,
    float DefaultStrokeWidth) : IComponentToken<ProgressToken>
{
    static ProgressToken IComponentToken<ProgressToken>.FromAlias(in AliasToken alias) => FromAlias(in alias, default);

    public static ProgressToken FromAlias(in AliasToken alias, in ProgressTokenPatch patch = default)
    {
        var defaults = new ProgressToken(
            Alias: alias,
            DefaultColor: alias.ColorInfo,
            RemainingColor: alias.ColorFillSecondary,
            CircleTextColor: alias.ColorText,
            LineBorderRadius: 100f,
            CircleSize: 120f,
            DefaultStrokeWidth: 8f);
        return patch.HasAnyOverride ? patch.ApplyTo(in defaults) : defaults;
    }
}

/// <summary>Ant Design v5 Component Token for <see cref="AntResult"/>.</summary>
[DesignToken]
public readonly record struct ResultToken(
    AliasToken Alias,
    float TitleFontSize,
    float SubtitleFontSize,
    float IconFontSize,
    float ExtraMarginTop) : IComponentToken<ResultToken>
{
    static ResultToken IComponentToken<ResultToken>.FromAlias(in AliasToken alias) => FromAlias(in alias, default);

    public static ResultToken FromAlias(in AliasToken alias, in ResultTokenPatch patch = default)
    {
        var defaults = new ResultToken(
            Alias: alias,
            TitleFontSize: alias.FontSizeHeading3,
            SubtitleFontSize: alias.FontSize,
            IconFontSize: 72f,
            ExtraMarginTop: alias.MarginLG);
        return patch.HasAnyOverride ? patch.ApplyTo(in defaults) : defaults;
    }
}

/// <summary>Ant Design v5 Component Token for <see cref="AntSkeleton"/>.</summary>
[DesignToken]
public readonly record struct SkeletonToken(
    AliasToken Alias,
    ColorRgba GradientFromColor,
    ColorRgba GradientToColor,
    float TitleHeight,
    float BlockRadius,
    float ParagraphLiHeight) : IComponentToken<SkeletonToken>
{
    static SkeletonToken IComponentToken<SkeletonToken>.FromAlias(in AliasToken alias) => FromAlias(in alias, default);

    public static SkeletonToken FromAlias(in AliasToken alias, in SkeletonTokenPatch patch = default)
    {
        var defaults = new SkeletonToken(
            Alias: alias,
            GradientFromColor: alias.ColorFill,
            GradientToColor: alias.ColorFillContent,
            TitleHeight: 16f,
            BlockRadius: alias.BorderRadiusSM,
            ParagraphLiHeight: 16f);
        return patch.HasAnyOverride ? patch.ApplyTo(in defaults) : defaults;
    }
}
