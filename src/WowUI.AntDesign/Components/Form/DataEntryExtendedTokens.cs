using WowUI.Style;

namespace WowUI.AntDesign;

/// <summary>Ant Design v5 Component Token for <see cref="AntRate"/>.</summary>
[DesignToken]
public readonly record struct RateToken(
    AliasToken Alias,
    ColorRgba StarColor,
    ColorRgba StarBg,
    float StarSize) : IComponentToken<RateToken>
{
    static RateToken IComponentToken<RateToken>.FromAlias(in AliasToken alias) => FromAlias(in alias, default);

    public static RateToken FromAlias(in AliasToken alias, in RateTokenPatch patch = default)
    {
        var defaults = new RateToken(
            Alias: alias,
            StarColor: ColorRgba.FromHex("#FADB14"),
            StarBg: alias.ColorFillContent,
            StarSize: 20f);
        return patch.HasAnyOverride ? patch.ApplyTo(in defaults) : defaults;
    }
}

/// <summary>Ant Design v5 Component Token for <see cref="AntSlider"/>.</summary>
[DesignToken]
public readonly record struct SliderToken(
    AliasToken Alias,
    float RailSize,
    float HandleSize,
    float HandleLineWidth,
    ColorRgba RailBg,
    ColorRgba RailHoverBg,
    ColorRgba TrackBg,
    ColorRgba TrackHoverBg,
    ColorRgba HandleColor,
    ColorRgba HandleActiveColor,
    ColorRgba HandleBg) : IComponentToken<SliderToken>
{
    static SliderToken IComponentToken<SliderToken>.FromAlias(in AliasToken alias) => FromAlias(in alias, default);

    public static SliderToken FromAlias(in AliasToken alias, in SliderTokenPatch patch = default)
    {
        var defaults = new SliderToken(
            Alias: alias,
            RailSize: 4f,
            HandleSize: 12f,
            HandleLineWidth: 2f,
            RailBg: alias.ColorFillTertiary,
            RailHoverBg: alias.ColorFillSecondary,
            TrackBg: alias.ColorPrimaryBorder,
            TrackHoverBg: alias.ColorPrimaryBorderHover,
            HandleColor: alias.ColorPrimaryBorder,
            HandleActiveColor: alias.ColorPrimary,
            HandleBg: alias.ColorBgElevated);
        return patch.HasAnyOverride ? patch.ApplyTo(in defaults) : defaults;
    }
}

/// <summary>Ant Design v5 Component Token for <see cref="AntColorPicker"/>.</summary>
[DesignToken]
public readonly record struct ColorPickerToken(
    AliasToken Alias,
    float TriggerHeight,
    float SwatchSize,
    float PanelWidth,
    ColorRgba Bg,
    float BorderRadius,
    BoxShadowToken Shadow) : IComponentToken<ColorPickerToken>
{
    static ColorPickerToken IComponentToken<ColorPickerToken>.FromAlias(in AliasToken alias) => FromAlias(in alias, default);

    public static ColorPickerToken FromAlias(in AliasToken alias, in ColorPickerTokenPatch patch = default)
    {
        var defaults = new ColorPickerToken(
            Alias: alias,
            TriggerHeight: alias.ControlHeight,
            SwatchSize: 22f,
            PanelWidth: 258f,
            Bg: alias.ColorBgElevated,
            BorderRadius: alias.BorderRadiusLG,
            Shadow: alias.BoxShadowSecondary);
        return patch.HasAnyOverride ? patch.ApplyTo(in defaults) : defaults;
    }
}

/// <summary>Ant Design v5 Component Token for <see cref="AntUpload"/> and <see cref="AntUploadDragger"/>.</summary>
[DesignToken]
public readonly record struct UploadToken(
    AliasToken Alias,
    ColorRgba DraggerBg,
    ColorRgba DraggerBorderColor,
    ColorRgba DraggerHoverBorderColor,
    float PictureCardSize) : IComponentToken<UploadToken>
{
    static UploadToken IComponentToken<UploadToken>.FromAlias(in AliasToken alias) => FromAlias(in alias, default);

    public static UploadToken FromAlias(in AliasToken alias, in UploadTokenPatch patch = default)
    {
        var defaults = new UploadToken(
            Alias: alias,
            DraggerBg: alias.ColorFillAlter,
            DraggerBorderColor: alias.ColorBorder,
            DraggerHoverBorderColor: alias.ColorPrimaryHover,
            PictureCardSize: 102f);
        return patch.HasAnyOverride ? patch.ApplyTo(in defaults) : defaults;
    }
}
