using WowUI.Style;

namespace WowUI.AntDesign;

/// <summary>Ant Design v5 Component Token for <see cref="AntAvatar"/> and <see cref="AntAvatarGroup"/>.</summary>
[DesignToken]
public readonly record struct AvatarToken(
    AliasToken Alias,
    float ContainerSize,
    float ContainerSizeLG,
    float ContainerSizeSM,
    ColorRgba Bg,
    ColorRgba Color,
    ColorRgba GroupBorderColor) : IComponentToken<AvatarToken>
{
    static AvatarToken IComponentToken<AvatarToken>.FromAlias(in AliasToken alias) => FromAlias(in alias, default);

    public static AvatarToken FromAlias(in AliasToken alias, in AvatarTokenPatch patch = default)
    {
        var defaults = new AvatarToken(
            Alias: alias,
            ContainerSize: 32f,
            ContainerSizeLG: 40f,
            ContainerSizeSM: 24f,
            Bg: alias.ColorTextPlaceholder,
            Color: alias.ColorTextLightSolid,
            GroupBorderColor: alias.ColorBgContainer);
        return patch.HasAnyOverride ? patch.ApplyTo(in defaults) : defaults;
    }
}

/// <summary>Ant Design v5 Component Token for <see cref="AntDescriptions"/>.</summary>
[DesignToken]
public readonly record struct DescriptionsToken(
    AliasToken Alias,
    ColorRgba LabelBg,
    ColorRgba TitleColor,
    ColorRgba ContentColor,
    float CellPaddingVertical,
    float CellPaddingHorizontal,
    float CellPaddingSMVertical,
    float CellPaddingSMHorizontal) : IComponentToken<DescriptionsToken>
{
    static DescriptionsToken IComponentToken<DescriptionsToken>.FromAlias(in AliasToken alias) => FromAlias(in alias, default);

    public static DescriptionsToken FromAlias(in AliasToken alias, in DescriptionsTokenPatch patch = default)
    {
        var defaults = new DescriptionsToken(
            Alias: alias,
            LabelBg: alias.ColorFillAlter,
            TitleColor: alias.ColorTextHeading,
            ContentColor: alias.ColorText,
            CellPaddingVertical: alias.Padding,
            CellPaddingHorizontal: alias.PaddingLG,
            CellPaddingSMVertical: alias.PaddingXS,
            CellPaddingSMHorizontal: alias.Padding);
        return patch.HasAnyOverride ? patch.ApplyTo(in defaults) : defaults;
    }
}

/// <summary>Ant Design v5 Component Token for <see cref="AntStatistic"/> and <see cref="AntStatisticCountdown"/>.</summary>
[DesignToken]
public readonly record struct StatisticToken(
    AliasToken Alias,
    float TitleFontSize,
    float ContentFontSize,
    ColorRgba TitleColor,
    ColorRgba ContentColor) : IComponentToken<StatisticToken>
{
    static StatisticToken IComponentToken<StatisticToken>.FromAlias(in AliasToken alias) => FromAlias(in alias, default);

    public static StatisticToken FromAlias(in AliasToken alias, in StatisticTokenPatch patch = default)
    {
        var defaults = new StatisticToken(
            Alias: alias,
            TitleFontSize: alias.FontSize,
            ContentFontSize: alias.FontSizeHeading3,
            TitleColor: alias.ColorTextDescription,
            ContentColor: alias.ColorTextHeading);
        return patch.HasAnyOverride ? patch.ApplyTo(in defaults) : defaults;
    }
}

/// <summary>Ant Design v5 Component Token for <see cref="AntSegmented"/>.</summary>
[DesignToken]
public readonly record struct SegmentedToken(
    AliasToken Alias,
    ColorRgba TrackBg,
    float TrackPadding,
    ColorRgba ItemColor,
    ColorRgba ItemHoverColor,
    ColorRgba ItemHoverBg,
    ColorRgba ItemSelectedBg,
    ColorRgba ItemSelectedColor,
    BoxShadowToken ItemSelectedShadow) : IComponentToken<SegmentedToken>
{
    static SegmentedToken IComponentToken<SegmentedToken>.FromAlias(in AliasToken alias) => FromAlias(in alias, default);

    public static SegmentedToken FromAlias(in AliasToken alias, in SegmentedTokenPatch patch = default)
    {
        var defaults = new SegmentedToken(
            Alias: alias,
            TrackBg: alias.ColorBgLayout,
            TrackPadding: 2f,
            ItemColor: alias.ColorTextSecondary,
            ItemHoverColor: alias.ColorText,
            ItemHoverBg: alias.ColorFillTertiary,
            ItemSelectedBg: alias.ColorBgElevated,
            ItemSelectedColor: alias.ColorText,
            ItemSelectedShadow: alias.BoxShadowTertiary);
        return patch.HasAnyOverride ? patch.ApplyTo(in defaults) : defaults;
    }
}

/// <summary>Ant Design v5 Component Token for <see cref="AntTimeline"/>.</summary>
[DesignToken]
public readonly record struct TimelineToken(
    AliasToken Alias,
    ColorRgba TailColor,
    float TailWidth,
    ColorRgba DotBg,
    float DotBorderWidth,
    float ItemPaddingBottom) : IComponentToken<TimelineToken>
{
    static TimelineToken IComponentToken<TimelineToken>.FromAlias(in AliasToken alias) => FromAlias(in alias, default);

    public static TimelineToken FromAlias(in AliasToken alias, in TimelineTokenPatch patch = default)
    {
        var defaults = new TimelineToken(
            Alias: alias,
            TailColor: alias.ColorSplit,
            TailWidth: 2f,
            DotBg: alias.ColorBgContainer,
            DotBorderWidth: 2f,
            ItemPaddingBottom: 20f);
        return patch.HasAnyOverride ? patch.ApplyTo(in defaults) : defaults;
    }
}

/// <summary>Ant Design v5 Component Token for <see cref="AntCollapse"/>.</summary>
[DesignToken]
public readonly record struct CollapseToken(
    AliasToken Alias,
    ColorRgba HeaderBg,
    float HeaderPaddingVertical,
    float HeaderPaddingHorizontal,
    ColorRgba ContentBg,
    float ContentPadding,
    ColorRgba BorderColor,
    float BorderRadius) : IComponentToken<CollapseToken>
{
    static CollapseToken IComponentToken<CollapseToken>.FromAlias(in AliasToken alias) => FromAlias(in alias, default);

    public static CollapseToken FromAlias(in AliasToken alias, in CollapseTokenPatch patch = default)
    {
        var defaults = new CollapseToken(
            Alias: alias,
            HeaderBg: alias.ColorFillAlter,
            HeaderPaddingVertical: alias.PaddingSM,
            HeaderPaddingHorizontal: alias.Padding,
            ContentBg: alias.ColorBgContainer,
            ContentPadding: alias.Padding,
            BorderColor: alias.ColorBorder,
            BorderRadius: alias.BorderRadiusLG);
        return patch.HasAnyOverride ? patch.ApplyTo(in defaults) : defaults;
    }
}

/// <summary>Ant Design v5 Component Token for <see cref="AntCarousel"/>.</summary>
[DesignToken]
public readonly record struct CarouselToken(
    AliasToken Alias,
    float DotWidth,
    float DotHeight,
    float DotActiveWidth,
    ColorRgba DotBg,
    ColorRgba DotActiveBg) : IComponentToken<CarouselToken>
{
    static CarouselToken IComponentToken<CarouselToken>.FromAlias(in AliasToken alias) => FromAlias(in alias, default);

    public static CarouselToken FromAlias(in AliasToken alias, in CarouselTokenPatch patch = default)
    {
        var defaults = new CarouselToken(
            Alias: alias,
            DotWidth: 16f,
            DotHeight: 3f,
            DotActiveWidth: 24f,
            DotBg: ColorRgba.FromHex("#FFFFFF").WithAlpha(0.35f),
            DotActiveBg: ColorRgba.FromHex("#FFFFFF"));
        return patch.HasAnyOverride ? patch.ApplyTo(in defaults) : defaults;
    }
}
