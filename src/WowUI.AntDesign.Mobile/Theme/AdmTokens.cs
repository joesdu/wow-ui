using WowUI.Style;

namespace WowUI.AntDesign.Mobile;

/// <summary>
/// Ant Design Mobile v5 design token bundle derived from <see cref="AliasToken"/> with touch-first metrics
/// (44dp minimum touch target, mobile typography ramp, hairline borders, and light/dark palettes).
/// Annotated with <see cref="DesignTokenAttribute"/> so <c>AdmThemeTokenPatch</c> is generated at compile time
/// with zero runtime reflection.
/// </summary>
[DesignToken]
public readonly record struct AdmThemeToken(
    AliasToken Alias,
    ColorRgba ColorPrimary,
    ColorRgba ColorSuccess,
    ColorRgba ColorWarning,
    ColorRgba ColorDanger,
    ColorRgba ColorText,
    ColorRgba ColorTextSecondary,
    ColorRgba ColorWeak,
    ColorRgba ColorLight,
    ColorRgba ColorWhite,
    ColorRgba ColorBackground,
    ColorRgba ColorBox,
    ColorRgba ColorFillContent,
    ColorRgba ColorBorder,
    ColorRgba ColorMask,
    ColorRgba ColorPrimaryLight,
    ColorRgba ColorSuccessLight,
    ColorRgba ColorWarningLight,
    ColorRgba ColorDangerLight,
    float RadiusS,
    float RadiusM,
    float RadiusL,
    float RadiusPill,
    float ButtonHeightMini,
    float ButtonHeightSmall,
    float ButtonHeightMiddle,
    float ButtonHeightLarge,
    float NavBarHeight,
    float TabBarHeight,
    float TouchTargetMin,
    float FontSizeXS,
    float FontSizeSM,
    float FontSizeMD,
    float FontSizeBase,
    float FontSizeLG,
    float FontSizeXL,
    float FontSizeXXL,
    float HairlineWidth) : IComponentToken<AdmThemeToken>
{
    /// <summary>Default Ant Design Mobile v5 light primary brand color (<c>#1677FF</c>).</summary>
    public static readonly ColorRgba DefaultPrimary = ColorRgba.FromHex("#1677FF");

    /// <summary>Default Ant Design Mobile v5 success color (<c>#00B578</c>).</summary>
    public static readonly ColorRgba DefaultSuccess = ColorRgba.FromHex("#00B578");

    /// <summary>Default Ant Design Mobile v5 warning color (<c>#FF8F1F</c>).</summary>
    public static readonly ColorRgba DefaultWarning = ColorRgba.FromHex("#FF8F1F");

    /// <summary>Default Ant Design Mobile v5 danger color (<c>#FF3141</c>).</summary>
    public static readonly ColorRgba DefaultDanger = ColorRgba.FromHex("#FF3141");

    /// <summary>Pre-derived default light mobile theme token snapshot.</summary>
    public static readonly AdmThemeToken DefaultLight = FromAlias(ThemeEngine.Resolve(AdmThemeRegistry.CreateLightConfig()).Alias);

    /// <summary>Pre-derived default dark mobile theme token snapshot.</summary>
    public static readonly AdmThemeToken DefaultDark = FromAlias(ThemeEngine.Resolve(AdmThemeRegistry.CreateDarkConfig()).Alias);

    /// <summary>True when derived from a dark <see cref="AliasToken"/>.</summary>
    public bool IsDark => Alias.Map.IsDark;

    static AdmThemeToken IComponentToken<AdmThemeToken>.FromAlias(in AliasToken alias)
        => FromAlias(in alias, default);

    /// <summary>
    /// Derives an Ant Design Mobile v5 <see cref="AdmThemeToken"/> from <paramref name="alias"/> and applies
    /// optional strongly-typed <paramref name="patch"/> overrides with zero reflection.
    /// </summary>
    public static AdmThemeToken FromAlias(in AliasToken alias, in AdmThemeTokenPatch patch = default)
    {
        var isDark = alias.Map.IsDark;
        var seed = alias.Map.Seed;

        var primary = seed.ColorPrimary == SeedToken.Default.ColorPrimary
            ? (isDark ? ColorRgba.FromHex("#3086FF") : DefaultPrimary)
            : alias.ColorPrimary;

        var success = seed.ColorSuccess == SeedToken.Default.ColorSuccess
            ? (isDark ? ColorRgba.FromHex("#34B368") : DefaultSuccess)
            : alias.ColorSuccess;

        var warning = seed.ColorWarning == SeedToken.Default.ColorWarning
            ? (isDark ? ColorRgba.FromHex("#FFA930") : DefaultWarning)
            : alias.ColorWarning;

        var danger = seed.ColorError == SeedToken.Default.ColorError
            ? (isDark ? ColorRgba.FromHex("#FF4A58") : DefaultDanger)
            : alias.ColorError;

        var colorBg = isDark ? ColorRgba.FromHex("#1A1A1A") : ColorRgba.FromHex("#FFFFFF");
        var colorBox = isDark ? ColorRgba.FromHex("#0A0A0A") : ColorRgba.FromHex("#F5F5F5");
        var colorFillContent = isDark ? ColorRgba.FromHex("#262626") : ColorRgba.FromHex("#F5F5F5");
        var colorText = isDark ? ColorRgba.FromHex("#E6E6E6") : ColorRgba.FromHex("#333333");
        var colorTextSecondary = isDark ? ColorRgba.FromHex("#B3B3B3") : ColorRgba.FromHex("#666666");
        var colorWeak = isDark ? ColorRgba.FromHex("#808080") : ColorRgba.FromHex("#999999");
        var colorLight = isDark ? ColorRgba.FromHex("#4D4D4D") : ColorRgba.FromHex("#CCCCCC");
        var colorBorder = isDark ? ColorRgba.FromHex("#333333") : ColorRgba.FromHex("#EEEEEE");
        var colorMask = isDark ? new ColorRgba(0, 0, 0, 179) : new ColorRgba(0, 0, 0, 140);

        var primaryLight = isDark ? FastColor.Mix(colorBg, primary, 0.22f) : FastColor.Mix(colorBg, primary, 0.10f);
        var successLight = isDark ? FastColor.Mix(colorBg, success, 0.22f) : FastColor.Mix(colorBg, success, 0.12f);
        var warningLight = isDark ? FastColor.Mix(colorBg, warning, 0.22f) : FastColor.Mix(colorBg, warning, 0.14f);
        var dangerLight = isDark ? FastColor.Mix(colorBg, danger, 0.22f) : FastColor.Mix(colorBg, danger, 0.12f);

        var hairline = seed.LineWidth > 0f && float.IsFinite(seed.LineWidth) ? seed.LineWidth : 1f;

        var defaults = new AdmThemeToken(
            Alias: alias,
            ColorPrimary: primary,
            ColorSuccess: success,
            ColorWarning: warning,
            ColorDanger: danger,
            ColorText: colorText,
            ColorTextSecondary: colorTextSecondary,
            ColorWeak: colorWeak,
            ColorLight: colorLight,
            ColorWhite: ColorRgba.FromHex("#FFFFFF"),
            ColorBackground: colorBg,
            ColorBox: colorBox,
            ColorFillContent: colorFillContent,
            ColorBorder: colorBorder,
            ColorMask: colorMask,
            ColorPrimaryLight: primaryLight,
            ColorSuccessLight: successLight,
            ColorWarningLight: warningLight,
            ColorDangerLight: dangerLight,
            RadiusS: 4f,
            RadiusM: 8f,
            RadiusL: 12f,
            RadiusPill: 999f,
            ButtonHeightMini: 28f,
            ButtonHeightSmall: 32f,
            ButtonHeightMiddle: 44f,
            ButtonHeightLarge: 52f,
            NavBarHeight: 45f,
            TabBarHeight: 50f,
            TouchTargetMin: 44f,
            FontSizeXS: 10f,
            FontSizeSM: 12f,
            FontSizeMD: 14f,
            FontSizeBase: 15f,
            FontSizeLG: 17f,
            FontSizeXL: 20f,
            FontSizeXXL: 24f,
            HairlineWidth: hairline);

        return patch.HasAnyOverride ? patch.ApplyTo(in defaults) : defaults;
    }
}
