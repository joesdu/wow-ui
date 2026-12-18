using WowUI.Style;

namespace WowUI.ArcDesign;

/// <summary>
/// Global semantic Design Token for <see cref="WowUI.ArcDesign"/> derived deterministically from
/// <see cref="AliasToken"/> with zero reflection. Combines Arc Design's OKLCH 8-preset color palette,
/// 12-step neutral ramp, layered shadows, and spring motion with AntD-calibrated crisp border radii
/// (<c>2/4/6/8/10px</c> default, <c>2/4/4/6/8px</c> compact) and first-class desktop Compact density mode.
/// </summary>
[DesignToken]
public readonly record struct ArcGlobalToken(
    AliasToken Alias,
    bool IsDark,
    bool IsCompact,
    // Neutral ramp (0..11)
    ColorRgba Neutral0,
    ColorRgba Neutral1,
    ColorRgba Neutral2,
    ColorRgba Neutral3,
    ColorRgba Neutral4,
    ColorRgba Neutral5,
    ColorRgba Neutral6,
    ColorRgba Neutral7,
    ColorRgba Neutral8,
    ColorRgba Neutral9,
    ColorRgba Neutral10,
    ColorRgba Neutral11,
    // Surfaces, text, borders
    ColorRgba Background,
    ColorRgba Surface,
    ColorRgba SurfaceRaised,
    ColorRgba SurfaceMuted,
    ColorRgba Scrim,
    ColorRgba Foreground,
    ColorRgba TextSecondary,
    ColorRgba TextMuted,
    ColorRgba Border,
    ColorRgba BorderSubtle,
    ColorRgba BorderStrong,
    // Accent & controls
    ColorRgba Accent,
    ColorRgba AccentStrong,
    ColorRgba AccentSubtle,
    ColorRgba AccentForeground,
    ColorRgba ControlOn,
    ColorRgba ControlOnSubtle,
    ColorRgba ControlGlyph,
    ColorRgba ControlTrack,
    ColorRgba ControlTrackHover,
    ColorRgba ControlThumb,
    ColorRgba ControlThumbOn,
    ColorRgba ControlFill,
    // Status & chart series
    ColorRgba Success,
    ColorRgba Warning,
    ColorRgba Danger,
    ColorRgba Info,
    ColorRgba SuccessSubtle,
    ColorRgba WarningSubtle,
    ColorRgba DangerSubtle,
    ColorRgba InfoSubtle,
    ColorRgba Series1,
    ColorRgba Series2,
    ColorRgba Series3,
    ColorRgba Series4,
    // Focus & shadows
    ColorRgba FocusRing,
    float FocusRingWidth,
    float EdgeWidth,
    BoxShadowToken ShadowResting,
    BoxShadowToken ShadowRaised,
    BoxShadowToken ShadowFloating,
    BoxShadowToken ControlThumbShadow,
    // Calibrated radii (AntD-style defaults: 2/4/6/8/10; Compact: 2/4/4/6/8)
    float RadiusXS,
    float RadiusSM,
    float RadiusControl,
    float RadiusPanel,
    float RadiusSurface,
    float RadiusOuter,
    float RadiusPill,
    // Control & glyph sizing
    float ControlSizeSM,
    float ControlSizeMD,
    float ControlSizeLG,
    float GlyphSizeSM,
    float GlyphSizeMD,
    float GlyphSizeLG,
    float IconStrokeWidth,
    // Spacing scale
    float Space1,
    float Space2,
    float Space3,
    float Space4,
    float Space5,
    float Space6,
    float Space8,
    float Space10,
    float Space12,
    // Typography scale
    float TypeXS,
    float TypeSM,
    float TypeBase,
    float TypeLG,
    float TypeXL,
    float Type2XL,
    float Type3XL,
    float Type4XL,
    float Type5XL,
    int WeightRegular,
    int WeightMedium,
    int WeightSemibold,
    float LeadingDisplay,
    float LeadingBody,
    // Motion durations (ms)
    int DurationInstantMs,
    int DurationFastMs,
    int DurationExitMs,
    int DurationStandardMs,
    int DurationConsideredMs,
    int DurationSpringMs,
    // Density-calibrated component metrics
    float TableRowHeight,
    float CardPadding,
    float ListItemPaddingY,
    float ListItemPaddingX,
    float FormItemGap) : IComponentToken<ArcGlobalToken>
{
    private static readonly BoxShadowToken LightShadowResting = new(
        new BoxShadowLayer(0f, 1f, 2f, 0f, new ColorRgba(0, 0, 0, 0x09)),
        LayerCount: 1);

    private static readonly BoxShadowToken LightShadowRaised = new(
        new BoxShadowLayer(0f, 4f, 14f, 0f, new ColorRgba(0, 0, 0, 0x10)),
        new BoxShadowLayer(0f, 1f, 3f, 0f, new ColorRgba(0, 0, 0, 0x09)),
        LayerCount: 2);

    private static readonly BoxShadowToken LightShadowFloating = new(
        new BoxShadowLayer(0f, 12f, 32f, 0f, new ColorRgba(0, 0, 0, 0x16)),
        new BoxShadowLayer(0f, 3f, 10f, 0f, new ColorRgba(0, 0, 0, 0x0B)),
        LayerCount: 2);

    private static readonly BoxShadowToken LightThumbShadow = new(
        new BoxShadowLayer(0f, 1f, 2f, 0f, new ColorRgba(0, 0, 0, 0x24)),
        new BoxShadowLayer(0f, 2f, 5f, 0f, new ColorRgba(0, 0, 0, 0x0F)),
        LayerCount: 2);

    private static readonly BoxShadowToken DarkShadowResting = new(
        new BoxShadowLayer(0f, 1f, 2f, 0f, new ColorRgba(0, 0, 0, 0x2E)),
        LayerCount: 1);

    private static readonly BoxShadowToken DarkShadowRaised = new(
        new BoxShadowLayer(0f, 6f, 18f, 0f, new ColorRgba(0, 0, 0, 0x38)),
        LayerCount: 1);

    private static readonly BoxShadowToken DarkShadowFloating = new(
        new BoxShadowLayer(0f, 16f, 42f, 0f, new ColorRgba(0, 0, 0, 0x57)),
        LayerCount: 1);

    private static readonly BoxShadowToken DarkThumbShadow = new(
        new BoxShadowLayer(0f, 1f, 2f, 0f, new ColorRgba(0, 0, 0, 0x59)),
        new BoxShadowLayer(0f, 2f, 6f, 0f, new ColorRgba(0, 0, 0, 0x33)),
        LayerCount: 2);

    static ArcGlobalToken IComponentToken<ArcGlobalToken>.FromAlias(in AliasToken alias)
        => FromAlias(in alias, default);

    /// <summary>Derives a full <see cref="ArcGlobalToken"/> from <paramref name="alias"/> and applies optional <paramref name="patch"/> overrides.</summary>
    public static ArcGlobalToken FromAlias(in AliasToken alias, in ArcGlobalTokenPatch patch = default)
    {
        var isDark = alias.Map.IsDark;
        var isCompact = alias.Map.IsCompact;
        var neutrals = ArcPalette.Neutrals(isDark);
        var accent = ArcPalette.Resolve(alias.Map.Seed.ColorPrimary, isDark);
        var ramp = ArcPalette.NeutralRamp;

        ArcCornerStyle.ComputeLadder(
            alias.Map.Seed.BorderRadius,
            isCompact,
            out var radXS,
            out var radSM,
            out var radControl,
            out var radPanel,
            out var radSurface,
            out var radOuter,
            out var radPill);

        var motionLevel = alias.Map.Seed.Motion ? ArcMotionLevel.Full : ArcMotionLevel.Off;

        var defaults = new ArcGlobalToken(
            Alias: alias,
            IsDark: isDark,
            IsCompact: isCompact,
            Neutral0: ramp[0],
            Neutral1: ramp[1],
            Neutral2: ramp[2],
            Neutral3: ramp[3],
            Neutral4: ramp[4],
            Neutral5: ramp[5],
            Neutral6: ramp[6],
            Neutral7: ramp[7],
            Neutral8: ramp[8],
            Neutral9: ramp[9],
            Neutral10: ramp[10],
            Neutral11: ramp[11],
            Background: neutrals.Background,
            Surface: neutrals.Surface,
            SurfaceRaised: neutrals.SurfaceRaised,
            SurfaceMuted: neutrals.SurfaceMuted,
            Scrim: neutrals.Scrim,
            Foreground: neutrals.Foreground,
            TextSecondary: neutrals.TextSecondary,
            TextMuted: neutrals.TextMuted,
            Border: neutrals.Border,
            BorderSubtle: neutrals.BorderSubtle,
            BorderStrong: neutrals.BorderStrong,
            Accent: accent.Accent,
            AccentStrong: accent.AccentStrong,
            AccentSubtle: accent.AccentSubtle,
            AccentForeground: accent.AccentForeground,
            ControlOn: accent.ControlOn,
            ControlOnSubtle: ArcOklch.WithAlpha(accent.ControlOn, isDark ? 0.16 : 0.10),
            ControlGlyph: accent.ControlGlyph,
            ControlTrack: neutrals.ControlTrack,
            ControlTrackHover: neutrals.ControlTrackHover,
            ControlThumb: neutrals.ControlThumb,
            ControlThumbOn: accent.ControlThumbOn,
            ControlFill: accent.ControlFill,
            Success: neutrals.Success,
            Warning: neutrals.Warning,
            Danger: neutrals.Danger,
            Info: neutrals.Info,
            SuccessSubtle: ArcOklch.WithAlpha(neutrals.Success, isDark ? 0.16 : 0.12),
            WarningSubtle: ArcOklch.WithAlpha(neutrals.Warning, isDark ? 0.16 : 0.12),
            DangerSubtle: ArcOklch.WithAlpha(neutrals.Danger, isDark ? 0.16 : 0.12),
            InfoSubtle: ArcOklch.WithAlpha(neutrals.Info, isDark ? 0.16 : 0.12),
            Series1: accent.Series1,
            Series2: accent.Series2,
            Series3: accent.Series3,
            Series4: accent.Series4,
            FocusRing: ArcOklch.WithAlpha(accent.AccentStrong, 0.72),
            FocusRingWidth: 2f,
            EdgeWidth: MathF.Max(1f, alias.LineWidth),
            ShadowResting: isDark ? DarkShadowResting : LightShadowResting,
            ShadowRaised: isDark ? DarkShadowRaised : LightShadowRaised,
            ShadowFloating: isDark ? DarkShadowFloating : LightShadowFloating,
            ControlThumbShadow: isDark ? DarkThumbShadow : LightThumbShadow,
            RadiusXS: radXS,
            RadiusSM: radSM,
            RadiusControl: radControl,
            RadiusPanel: radPanel,
            RadiusSurface: radSurface,
            RadiusOuter: radOuter,
            RadiusPill: radPill,
            ControlSizeSM: isCompact ? 22f : 28f,
            ControlSizeMD: isCompact ? 28f : 36f,
            ControlSizeLG: isCompact ? 34f : 42f,
            GlyphSizeSM: isCompact ? 13f : 15f,
            GlyphSizeMD: isCompact ? 15f : 18f,
            GlyphSizeLG: isCompact ? 18f : 22f,
            IconStrokeWidth: 1.75f,
            Space1: isCompact ? 2f : 4f,
            Space2: isCompact ? 4f : 8f,
            Space3: isCompact ? 8f : 12f,
            Space4: isCompact ? 12f : 16f,
            Space5: isCompact ? 14f : 20f,
            Space6: isCompact ? 16f : 24f,
            Space8: isCompact ? 20f : 32f,
            Space10: isCompact ? 24f : 40f,
            Space12: isCompact ? 32f : 48f,
            TypeXS: isCompact ? 11f : 12f,
            TypeSM: isCompact ? 12f : 13f,
            TypeBase: isCompact ? 13f : 14f,
            TypeLG: isCompact ? 15f : 16f,
            TypeXL: isCompact ? 18f : 20f,
            Type2XL: isCompact ? 22f : 24f,
            Type3XL: isCompact ? 28f : 30f,
            Type4XL: isCompact ? 34f : 38f,
            Type5XL: isCompact ? 42f : 48f,
            WeightRegular: 400,
            WeightMedium: 500,
            WeightSemibold: 600,
            LeadingDisplay: 1.15f,
            LeadingBody: 1.45f,
            DurationInstantMs: ArcMotionPresets.ScaleDuration(ArcMotionPresets.DurationInstantMs, motionLevel),
            DurationFastMs: ArcMotionPresets.ScaleDuration(ArcMotionPresets.DurationFastMs, motionLevel),
            DurationExitMs: ArcMotionPresets.ScaleDuration(ArcMotionPresets.DurationExitMs, motionLevel),
            DurationStandardMs: ArcMotionPresets.ScaleDuration(ArcMotionPresets.DurationStandardMs, motionLevel),
            DurationConsideredMs: ArcMotionPresets.ScaleDuration(ArcMotionPresets.DurationConsideredMs, motionLevel),
            DurationSpringMs: ArcMotionPresets.ScaleDuration(ArcMotionPresets.DurationSpringMs, motionLevel),
            TableRowHeight: isCompact ? 32f : 42f,
            CardPadding: isCompact ? 12f : 16f,
            ListItemPaddingY: isCompact ? 6f : 10f,
            ListItemPaddingX: isCompact ? 10f : 14f,
            FormItemGap: isCompact ? 8f : 14f);

        return patch.HasAnyOverride ? patch.ApplyTo(in defaults) : defaults;
    }

    /// <summary>Returns control height for <paramref name="size"/>.</summary>
    public float ResolveControlHeight(ArcControlSize size) => size switch
    {
        ArcControlSize.Small => ControlSizeSM,
        ArcControlSize.Large => ControlSizeLG,
        _ => ControlSizeMD
    };

    /// <summary>Returns semantic color for <paramref name="status"/>.</summary>
    public ColorRgba ResolveStatusColor(ArcStatus status) => status switch
    {
        ArcStatus.Info => Info,
        ArcStatus.Success => Success,
        ArcStatus.Warning => Warning,
        ArcStatus.Danger => Danger,
        _ => Accent
    };

    /// <summary>Returns subtle semantic background color for <paramref name="status"/>.</summary>
    public ColorRgba ResolveStatusSubtle(ArcStatus status) => status switch
    {
        ArcStatus.Info => InfoSubtle,
        ArcStatus.Success => SuccessSubtle,
        ArcStatus.Warning => WarningSubtle,
        ArcStatus.Danger => DangerSubtle,
        _ => AccentSubtle
    };
}

/// <summary>
/// Arc Design theme algorithms compatible with <see cref="ThemeEngine"/> and <see cref="ThemeSwitchCoordinator"/>.
/// Synchronizes <see cref="MapToken"/> surfaces, borders, text, AntD-style radii, and compact density with Arc Design tokens.
/// </summary>
public static class ArcThemeAlgorithm
{
    public static readonly IThemeAlgorithm Light = new ArcLightAlgorithm();
    public static readonly IThemeAlgorithm Dark = new ArcDarkAlgorithm();
    public static readonly IThemeAlgorithm Compact = new ArcCompactAlgorithm();

    private sealed class ArcLightAlgorithm : IThemeAlgorithm
    {
        public string Name => "arc-light";

        public MapToken Derive(in SeedToken seed, in MapToken? previous)
        {
            var baseMap = ThemeAlgorithm.Default.Derive(in seed, previous);
            var n = ArcPalette.Neutrals(isDark: false);
            var accent = ArcPalette.Resolve(seed.ColorPrimary, isDark: false);
            ArcCornerStyle.ComputeLadder(
                seed.BorderRadius,
                isCompact: false,
                out var radXS,
                out var radSM,
                out _,
                out var radPanel,
                out _,
                out var radOuter,
                out _);

            return baseMap with
            {
                IsDark = false,
                ColorBgBase = n.Background,
                ColorBgContainer = n.Surface,
                ColorBgElevated = n.SurfaceRaised,
                ColorBgLayout = n.SurfaceMuted,
                ColorBgMask = n.Scrim,
                ColorText = n.Foreground,
                ColorTextSecondary = n.TextSecondary,
                ColorTextTertiary = n.TextMuted,
                ColorBorder = n.Border,
                ColorBorderSecondary = n.BorderSubtle,
                PrimaryPalette = baseMap.PrimaryPalette with
                {
                    Base = accent.Accent,
                    Hover = accent.AccentStrong,
                    Active = accent.AccentStrong,
                    Bg = accent.AccentSubtle,
                    BgHover = accent.AccentSubtle
                },
                BorderRadiusXS = radXS,
                BorderRadiusSM = radSM,
                BorderRadiusLG = radPanel,
                BorderRadiusOuter = radOuter,
                ControlHeightSM = 28f,
                ControlHeight = 36f,
                ControlHeightLG = 42f
            };
        }
    }

    private sealed class ArcDarkAlgorithm : IThemeAlgorithm
    {
        public string Name => "arc-dark";

        public MapToken Derive(in SeedToken seed, in MapToken? previous)
        {
            var baseMap = ThemeAlgorithm.Dark.Derive(in seed, previous);
            var n = ArcPalette.Neutrals(isDark: true);
            var accent = ArcPalette.Resolve(seed.ColorPrimary, isDark: true);
            ArcCornerStyle.ComputeLadder(
                seed.BorderRadius,
                isCompact: false,
                out var radXS,
                out var radSM,
                out _,
                out var radPanel,
                out _,
                out var radOuter,
                out _);

            return baseMap with
            {
                IsDark = true,
                ColorBgBase = n.Background,
                ColorBgContainer = n.Surface,
                ColorBgElevated = n.SurfaceRaised,
                ColorBgLayout = n.Background,
                ColorBgMask = n.Scrim,
                ColorText = n.Foreground,
                ColorTextSecondary = n.TextSecondary,
                ColorTextTertiary = n.TextMuted,
                ColorBorder = n.Border,
                ColorBorderSecondary = n.BorderSubtle,
                PrimaryPalette = baseMap.PrimaryPalette with
                {
                    Base = accent.Accent,
                    Hover = accent.AccentStrong,
                    Active = accent.AccentStrong,
                    Bg = accent.AccentSubtle,
                    BgHover = accent.AccentSubtle
                },
                BorderRadiusXS = radXS,
                BorderRadiusSM = radSM,
                BorderRadiusLG = radPanel,
                BorderRadiusOuter = radOuter,
                ControlHeightSM = 28f,
                ControlHeight = 36f,
                ControlHeightLG = 42f
            };
        }
    }

    private sealed class ArcCompactAlgorithm : IThemeAlgorithm
    {
        public string Name => "arc-compact";

        public MapToken Derive(in SeedToken seed, in MapToken? previous)
        {
            var baseMap = previous ?? Light.Derive(in seed, null);
            var compactMap = ThemeAlgorithm.Compact.Derive(in seed, baseMap);
            ArcCornerStyle.ComputeLadder(
                seed.BorderRadius,
                isCompact: true,
                out var radXS,
                out var radSM,
                out _,
                out var radPanel,
                out _,
                out var radOuter,
                out _);

            return compactMap with
            {
                IsCompact = true,
                BorderRadiusXS = radXS,
                BorderRadiusSM = radSM,
                BorderRadiusLG = radPanel,
                BorderRadiusOuter = radOuter,
                ControlHeightXS = 18f,
                ControlHeightSM = 22f,
                ControlHeight = 28f,
                ControlHeightLG = 34f
            };
        }
    }
}

/// <summary>High-level Arc Design theme configuration builder compatible with <see cref="ThemeConfig"/>.</summary>
public sealed record ArcThemeConfig
{
    public ArcAppearance Appearance { get; init; } = ArcAppearance.Light;
    public ArcAccentPreset Accent { get; init; } = ArcAccentPreset.Neutral;
    public ColorRgba? CustomAccentSeed { get; init; }
    public ArcDensity Density { get; init; } = ArcDensity.Default;
    public ArcCornerStyle CornerStyle { get; init; } = ArcCornerStyle.AntD;
    public ArcMotionLevel MotionLevel { get; init; } = ArcMotionLevel.Full;
    public float? FontSize { get; init; }

    /// <summary>Converts this Arc configuration into a standard WowUI <see cref="ThemeConfig"/>.</summary>
    public ThemeConfig ToThemeConfig()
    {
        var isDark = Appearance == ArcAppearance.Dark;
        var seedColor = CustomAccentSeed ?? ArcPalette.GetSeed(Accent);
        var algorithms = Density == ArcDensity.Compact
            ? new IThemeAlgorithm[] { isDark ? ArcThemeAlgorithm.Dark : ArcThemeAlgorithm.Light, ArcThemeAlgorithm.Compact }
            : new IThemeAlgorithm[] { isDark ? ArcThemeAlgorithm.Dark : ArcThemeAlgorithm.Light };

        var patch = new SeedTokenPatch
        {
            ColorPrimary = seedColor,
            BorderRadius = CornerStyle.BaseControlRadius,
            Motion = MotionLevel != ArcMotionLevel.Off
        };
        if (FontSize.HasValue)
        {
            patch.FontSize = FontSize.Value;
        }

        return new ThemeConfig
        {
            Token = patch,
            Algorithms = algorithms,
            Inherit = false
        };
    }

    /// <summary>Resolves this configuration directly to a <see cref="ResolvedTheme"/>.</summary>
    public ResolvedTheme Resolve() => ThemeEngine.Resolve(ToThemeConfig());

    /// <summary>Resolves this configuration directly to an <see cref="ArcGlobalToken"/>.</summary>
    public ArcGlobalToken ResolveArcToken(in ArcGlobalTokenPatch patch = default)
    {
        var theme = Resolve();
        var alias = theme.Alias;
        return ArcGlobalToken.FromAlias(in alias, in patch);
    }

    /// <summary>Default Light theme with crisp AntD-style corners (<c>6/8/10px</c>).</summary>
    public static ArcThemeConfig LightDefault { get; } = new();

    /// <summary>Dark theme with crisp AntD-style corners (<c>6/8/10px</c>).</summary>
    public static ArcThemeConfig DarkDefault { get; } = new() { Appearance = ArcAppearance.Dark };

    /// <summary>Light Compact theme (<c>28px</c> medium controls, <c>4/6/8px</c> corners).</summary>
    public static ArcThemeConfig LightCompact { get; } = new() { Density = ArcDensity.Compact };

    /// <summary>Dark Compact theme (<c>28px</c> medium controls, <c>4/6/8px</c> corners).</summary>
    public static ArcThemeConfig DarkCompact { get; } = new()
    {
        Appearance = ArcAppearance.Dark,
        Density = ArcDensity.Compact
    };
}
