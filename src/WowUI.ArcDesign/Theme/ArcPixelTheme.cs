using WowUI.Style;

namespace WowUI.ArcDesign;

/// <summary>
/// Retro high-contrast Pixel theme algorithm and factory (<see cref="IThemeAlgorithm"/>)
/// forcing strictly square corners (<c>0 px</c> via <see cref="ArcCornerStyle.Square"/>),
/// crisp <c>2 px</c> structural edges (<see cref="ArcGlobalToken.EdgeWidth"/>), high-contrast surfaces,
/// and flat crisp hard-offset shadows (<c>2px 2px 0px</c>) with zero reflection.
/// </summary>
public sealed class ArcPixelTheme : IThemeAlgorithm
{
    /// <summary>Pixel light algorithm instance.</summary>
    public static readonly IThemeAlgorithm Light = new ArcPixelTheme(isDark: false, isCompact: false);

    /// <summary>Pixel dark algorithm instance.</summary>
    public static readonly IThemeAlgorithm Dark = new ArcPixelTheme(isDark: true, isCompact: false);

    /// <summary>Pixel light compact algorithm instance.</summary>
    public static readonly IThemeAlgorithm LightCompact = new ArcPixelTheme(isDark: false, isCompact: true);

    /// <summary>Pixel dark compact algorithm instance.</summary>
    public static readonly IThemeAlgorithm DarkCompact = new ArcPixelTheme(isDark: true, isCompact: true);

    /// <summary>Crisp pixel border width in logical pixels.</summary>
    public const float PixelEdgeWidth = 2f;

    /// <summary>Flat crisp hard-offset resting shadow for Light Pixel surfaces (<c>2px 2px 0px</c>).</summary>
    public static readonly BoxShadowToken LightShadowResting = new(
        new BoxShadowLayer(2f, 2f, 0f, 0f, ColorRgba.FromHex("#111111")),
        LayerCount: 1);

    /// <summary>Flat crisp hard-offset raised shadow for Light Pixel surfaces (<c>3px 3px 0px</c>).</summary>
    public static readonly BoxShadowToken LightShadowRaised = new(
        new BoxShadowLayer(3f, 3f, 0f, 0f, ColorRgba.FromHex("#111111")),
        LayerCount: 1);

    /// <summary>Flat crisp hard-offset floating shadow for Light Pixel popups (<c>4px 4px 0px</c>).</summary>
    public static readonly BoxShadowToken LightShadowFloating = new(
        new BoxShadowLayer(4f, 4f, 0f, 0f, ColorRgba.FromHex("#111111")),
        LayerCount: 1);

    /// <summary>Flat crisp hard-offset control thumb shadow for Light Pixel controls (<c>2px 2px 0px</c>).</summary>
    public static readonly BoxShadowToken LightThumbShadow = new(
        new BoxShadowLayer(2f, 2f, 0f, 0f, ColorRgba.FromHex("#111111")),
        LayerCount: 1);

    /// <summary>Flat crisp hard-offset resting shadow for Dark Pixel surfaces (<c>2px 2px 0px</c>).</summary>
    public static readonly BoxShadowToken DarkShadowResting = new(
        new BoxShadowLayer(2f, 2f, 0f, 0f, ColorRgba.FromHex("#000000")),
        LayerCount: 1);

    /// <summary>Flat crisp hard-offset raised shadow for Dark Pixel surfaces (<c>3px 3px 0px</c>).</summary>
    public static readonly BoxShadowToken DarkShadowRaised = new(
        new BoxShadowLayer(3f, 3f, 0f, 0f, ColorRgba.FromHex("#000000")),
        LayerCount: 1);

    /// <summary>Flat crisp hard-offset floating shadow for Dark Pixel popups (<c>4px 4px 0px</c>).</summary>
    public static readonly BoxShadowToken DarkShadowFloating = new(
        new BoxShadowLayer(4f, 4f, 0f, 0f, ColorRgba.FromHex("#000000")),
        LayerCount: 1);

    /// <summary>Flat crisp hard-offset control thumb shadow for Dark Pixel controls (<c>2px 2px 0px</c>).</summary>
    public static readonly BoxShadowToken DarkThumbShadow = new(
        new BoxShadowLayer(2f, 2f, 0f, 0f, ColorRgba.FromHex("#000000")),
        LayerCount: 1);

    private static readonly ColorRgba LightBackground = ColorRgba.FromHex("#F4F3EE");
    private static readonly ColorRgba LightSurface = ColorRgba.FromHex("#FFFFFF");
    private static readonly ColorRgba LightSurfaceRaised = ColorRgba.FromHex("#FFFDF7");
    private static readonly ColorRgba LightSurfaceMuted = ColorRgba.FromHex("#EAE8DF");
    private static readonly ColorRgba LightForeground = ColorRgba.FromHex("#09090B");
    private static readonly ColorRgba LightTextSecondary = ColorRgba.FromHex("#27272A");
    private static readonly ColorRgba LightTextMuted = ColorRgba.FromHex("#52525B");
    private static readonly ColorRgba LightBorder = ColorRgba.FromHex("#111111");
    private static readonly ColorRgba LightBorderSubtle = ColorRgba.FromHex("#3F3F46");
    private static readonly ColorRgba LightBorderStrong = ColorRgba.FromHex("#000000");

    private static readonly ColorRgba DarkBackground = ColorRgba.FromHex("#090A0F");
    private static readonly ColorRgba DarkSurface = ColorRgba.FromHex("#12131B");
    private static readonly ColorRgba DarkSurfaceRaised = ColorRgba.FromHex("#1B1D29");
    private static readonly ColorRgba DarkSurfaceMuted = ColorRgba.FromHex("#222534");
    private static readonly ColorRgba DarkForeground = ColorRgba.FromHex("#F8FAFC");
    private static readonly ColorRgba DarkTextSecondary = ColorRgba.FromHex("#D4D7E2");
    private static readonly ColorRgba DarkTextMuted = ColorRgba.FromHex("#9BA1B4");
    private static readonly ColorRgba DarkBorder = ColorRgba.FromHex("#E2E8F0");
    private static readonly ColorRgba DarkBorderSubtle = ColorRgba.FromHex("#64748B");
    private static readonly ColorRgba DarkBorderStrong = ColorRgba.FromHex("#FFFFFF");

    private readonly bool _isDark;
    private readonly bool _isCompact;

    /// <summary>Initializes a new <see cref="ArcPixelTheme"/> algorithm instance.</summary>
    public ArcPixelTheme(bool isDark = false, bool isCompact = false)
    {
        _isDark = isDark;
        _isCompact = isCompact;
    }

    /// <inheritdoc />
    public string Name => (_isDark, _isCompact) switch
    {
        (false, false) => "arc-pixel-light",
        (true, false) => "arc-pixel-dark",
        (false, true) => "arc-pixel-light-compact",
        (true, true) => "arc-pixel-dark-compact"
    };

    /// <inheritdoc />
    public MapToken Derive(in SeedToken seed, in MapToken? previous)
    {
        var dark = _isDark || (previous?.IsDark ?? false);
        var compact = _isCompact || (previous?.IsCompact ?? false);

        var pixelSeed = seed with
        {
            BorderRadius = 0f,
            LineWidth = PixelEdgeWidth,
            Motion = false
        };

        var baseMap = dark
            ? ArcThemeAlgorithm.Dark.Derive(in pixelSeed, previous)
            : ArcThemeAlgorithm.Light.Derive(in pixelSeed, previous);

        if (compact)
        {
            baseMap = ArcThemeAlgorithm.Compact.Derive(in pixelSeed, baseMap);
        }

        return baseMap with
        {
            Seed = pixelSeed,
            IsDark = dark,
            IsCompact = compact,
            ColorBgBase = dark ? DarkBackground : LightBackground,
            ColorBgContainer = dark ? DarkSurface : LightSurface,
            ColorBgElevated = dark ? DarkSurfaceRaised : LightSurfaceRaised,
            ColorBgLayout = dark ? DarkSurfaceMuted : LightSurfaceMuted,
            ColorText = dark ? DarkForeground : LightForeground,
            ColorTextSecondary = dark ? DarkTextSecondary : LightTextSecondary,
            ColorTextTertiary = dark ? DarkTextMuted : LightTextMuted,
            ColorBorder = dark ? DarkBorder : LightBorder,
            ColorBorderSecondary = dark ? DarkBorderSubtle : LightBorderSubtle,
            BorderRadiusXS = 0f,
            BorderRadiusSM = 0f,
            BorderRadiusLG = 0f,
            BorderRadiusOuter = 0f,
            LineWidthBold = PixelEdgeWidth + 1f,
            MotionDurationFastMs = 0,
            MotionDurationMidMs = 0,
            MotionDurationSlowMs = 0
        };
    }

    /// <summary>
    /// Creates an <see cref="ArcThemeConfig"/> pre-configured for the Pixel aesthetic
    /// (<see cref="ArcCornerStyle.Square"/> <c>0 px</c> corners and crisp step-free motion).
    /// </summary>
    public static ArcThemeConfig CreateConfig(
        ArcAppearance appearance = ArcAppearance.Light,
        ArcAccentPreset accent = ArcAccentPreset.Neutral,
        ArcDensity density = ArcDensity.Default)
        => new()
        {
            Appearance = appearance,
            Accent = accent,
            Density = density,
            CornerStyle = ArcCornerStyle.Square,
            MotionLevel = ArcMotionLevel.Off
        };

    /// <summary>
    /// Creates a full WowUI <see cref="ThemeConfig"/> wired with <see cref="ArcPixelTheme"/> algorithms,
    /// <c>0 px</c> border radius, and <c>2 px</c> structural borders.
    /// </summary>
    public static ThemeConfig CreateThemeConfig(
        ArcAppearance appearance = ArcAppearance.Light,
        ArcAccentPreset accent = ArcAccentPreset.Neutral,
        ArcDensity density = ArcDensity.Default,
        ColorRgba? customAccentSeed = null)
    {
        var isDark = appearance == ArcAppearance.Dark;
        var isCompact = density == ArcDensity.Compact;
        var algorithm = (isDark, isCompact) switch
        {
            (false, false) => Light,
            (true, false) => Dark,
            (false, true) => LightCompact,
            (true, true) => DarkCompact
        };

        return new ThemeConfig
        {
            Token = new SeedTokenPatch
            {
                ColorPrimary = customAccentSeed ?? ArcPalette.GetSeed(accent),
                BorderRadius = 0f,
                LineWidth = PixelEdgeWidth,
                Motion = false
            },
            Algorithms = [algorithm],
            Inherit = false
        };
    }

    /// <summary>
    /// Builds an <see cref="ArcGlobalTokenPatch"/> enforcing <c>0 px</c> square corners,
    /// <c>EdgeWidth = 2f</c>, high-contrast surfaces, and flat crisp <c>2px 2px 0px</c> offset shadows.
    /// </summary>
    public static ArcGlobalTokenPatch CreateTokenPatch(bool isDark = false) => new()
    {
        Background = isDark ? DarkBackground : LightBackground,
        Surface = isDark ? DarkSurface : LightSurface,
        SurfaceRaised = isDark ? DarkSurfaceRaised : LightSurfaceRaised,
        SurfaceMuted = isDark ? DarkSurfaceMuted : LightSurfaceMuted,
        Foreground = isDark ? DarkForeground : LightForeground,
        TextSecondary = isDark ? DarkTextSecondary : LightTextSecondary,
        TextMuted = isDark ? DarkTextMuted : LightTextMuted,
        Border = isDark ? DarkBorder : LightBorder,
        BorderSubtle = isDark ? DarkBorderSubtle : LightBorderSubtle,
        BorderStrong = isDark ? DarkBorderStrong : LightBorderStrong,
        EdgeWidth = PixelEdgeWidth,
        FocusRingWidth = PixelEdgeWidth,
        ShadowResting = isDark ? DarkShadowResting : LightShadowResting,
        ShadowRaised = isDark ? DarkShadowRaised : LightShadowRaised,
        ShadowFloating = isDark ? DarkShadowFloating : LightShadowFloating,
        ControlThumbShadow = isDark ? DarkThumbShadow : LightThumbShadow,
        RadiusXS = 0f,
        RadiusSM = 0f,
        RadiusControl = 0f,
        RadiusPanel = 0f,
        RadiusSurface = 0f,
        RadiusOuter = 0f,
        RadiusPill = 0f
    };

    /// <summary>Resolves a complete Pixel <see cref="ArcGlobalToken"/> directly from the requested presets.</summary>
    public static ArcGlobalToken ResolveArcToken(
        ArcAppearance appearance = ArcAppearance.Light,
        ArcAccentPreset accent = ArcAccentPreset.Neutral,
        ArcDensity density = ArcDensity.Default)
    {
        var isDark = appearance == ArcAppearance.Dark;
        var resolved = ThemeEngine.Resolve(CreateThemeConfig(appearance, accent, density));
        var alias = resolved.Alias;
        var patch = CreateTokenPatch(isDark);
        return ArcGlobalToken.FromAlias(in alias, in patch);
    }

    /// <summary>Creates a ready-to-bind <see cref="ArcConfigProvider"/> pre-configured with the Pixel theme.</summary>
    public static ArcConfigProvider CreateProvider(
        ArcAppearance appearance = ArcAppearance.Light,
        ArcAccentPreset accent = ArcAccentPreset.Neutral,
        ArcDensity density = ArcDensity.Default)
    {
        var isDark = appearance == ArcAppearance.Dark;
        var themeConfig = CreateThemeConfig(appearance, accent, density);
        var provider = new ArcConfigProvider(themeConfig);
        provider.UpdateTheme(themeConfig, CreateTokenPatch(isDark));
        return provider;
    }
}
