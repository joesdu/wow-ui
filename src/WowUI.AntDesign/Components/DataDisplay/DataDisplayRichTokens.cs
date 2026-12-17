using WowUI.Style;

namespace WowUI.AntDesign;

/// <summary>Ant Design v5 Component Token for <see cref="AntCalendar"/>.</summary>
[DesignToken]
public readonly record struct CalendarToken(
    AliasToken Alias,
    ColorRgba FullBg,
    ColorRgba ItemActiveBg,
    ColorRgba CellHoverBg,
    ColorRgba TodayBorderColor,
    float CellHeight,
    float MiniCellHeight) : IComponentToken<CalendarToken>
{
    static CalendarToken IComponentToken<CalendarToken>.FromAlias(in AliasToken alias) => FromAlias(in alias, default);

    public static CalendarToken FromAlias(in AliasToken alias, in CalendarTokenPatch patch = default)
    {
        var defaults = new CalendarToken(
            Alias: alias,
            FullBg: alias.ColorBgContainer,
            ItemActiveBg: alias.ControlItemBgActive,
            CellHoverBg: alias.ControlItemBgHover,
            TodayBorderColor: alias.ColorPrimary,
            CellHeight: 64f,
            MiniCellHeight: 28f);
        return patch.HasAnyOverride ? patch.ApplyTo(in defaults) : defaults;
    }
}

/// <summary>Ant Design v5 Component Token for <see cref="AntTree"/> and <see cref="AntDirectoryTree"/>.</summary>
[DesignToken]
public readonly record struct TreeToken(
    AliasToken Alias,
    ColorRgba NodeHoverBg,
    ColorRgba NodeSelectedBg,
    ColorRgba DirectorySelectedBg,
    ColorRgba DirectorySelectedColor,
    float TitleHeight,
    float IndentSize) : IComponentToken<TreeToken>
{
    static TreeToken IComponentToken<TreeToken>.FromAlias(in AliasToken alias) => FromAlias(in alias, default);

    public static TreeToken FromAlias(in AliasToken alias, in TreeTokenPatch patch = default)
    {
        var defaults = new TreeToken(
            Alias: alias,
            NodeHoverBg: alias.ControlItemBgHover,
            NodeSelectedBg: alias.ControlItemBgActive,
            DirectorySelectedBg: alias.ColorPrimary,
            DirectorySelectedColor: alias.ColorTextLightSolid,
            TitleHeight: 28f,
            IndentSize: 24f);
        return patch.HasAnyOverride ? patch.ApplyTo(in defaults) : defaults;
    }
}

/// <summary>Ant Design v5 Component Token for <see cref="AntTour"/>.</summary>
[DesignToken]
public readonly record struct TourToken(
    AliasToken Alias,
    float Width,
    ColorRgba Bg,
    float BorderRadius,
    BoxShadowToken Shadow,
    ColorRgba MaskBg,
    int ZIndexPopup) : IComponentToken<TourToken>
{
    static TourToken IComponentToken<TourToken>.FromAlias(in AliasToken alias) => FromAlias(in alias, default);

    public static TourToken FromAlias(in AliasToken alias, in TourTokenPatch patch = default)
    {
        var defaults = new TourToken(
            Alias: alias,
            Width: 360f,
            Bg: alias.ColorBgElevated,
            BorderRadius: alias.BorderRadiusLG,
            Shadow: alias.BoxShadow,
            MaskBg: alias.ColorBgMask,
            ZIndexPopup: alias.ZIndexPopupBase + 70);
        return patch.HasAnyOverride ? patch.ApplyTo(in defaults) : defaults;
    }
}

/// <summary>Ant Design v5 Component Token for <see cref="AntQRCode"/>.</summary>
[DesignToken]
public readonly record struct QRCodeToken(
    AliasToken Alias,
    float Padding,
    float BorderRadius,
    ColorRgba BorderColor,
    ColorRgba Bg) : IComponentToken<QRCodeToken>
{
    static QRCodeToken IComponentToken<QRCodeToken>.FromAlias(in AliasToken alias) => FromAlias(in alias, default);

    public static QRCodeToken FromAlias(in AliasToken alias, in QRCodeTokenPatch patch = default)
    {
        var defaults = new QRCodeToken(
            Alias: alias,
            Padding: alias.PaddingSM,
            BorderRadius: alias.BorderRadiusLG,
            BorderColor: alias.ColorSplit,
            Bg: alias.ColorBgContainer);
        return patch.HasAnyOverride ? patch.ApplyTo(in defaults) : defaults;
    }
}

/// <summary>Ant Design v5 Component Token for <see cref="AntImage"/> and <see cref="AntImagePreviewGroup"/>.</summary>
[DesignToken]
public readonly record struct ImageToken(
    AliasToken Alias,
    ColorRgba PreviewMaskBg,
    ColorRgba PreviewToolbarBg,
    ColorRgba PreviewColor) : IComponentToken<ImageToken>
{
    static ImageToken IComponentToken<ImageToken>.FromAlias(in AliasToken alias) => FromAlias(in alias, default);

    public static ImageToken FromAlias(in AliasToken alias, in ImageTokenPatch patch = default)
    {
        var defaults = new ImageToken(
            Alias: alias,
            PreviewMaskBg: ColorRgba.FromHex("#000000").WithAlpha(0.55f),
            PreviewToolbarBg: ColorRgba.FromHex("#000000").WithAlpha(0.25f),
            PreviewColor: ColorRgba.FromHex("#FFFFFF").WithAlpha(0.85f));
        return patch.HasAnyOverride ? patch.ApplyTo(in defaults) : defaults;
    }
}
