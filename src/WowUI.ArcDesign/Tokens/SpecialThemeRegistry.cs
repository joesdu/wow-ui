using WowUI.Core;
using WowUI.Style;

namespace WowUI.ArcDesign;

/// <summary>
/// Component Design Token for all 28 flagship Special Interactive &amp; Glass components in
/// <see cref="WowUI.ArcDesign"/> (Glass &amp; Surfaces, Navigation &amp; Docks, Interactive &amp; Playful,
/// Data &amp; Loaders, and Media &amp; Voice). Deterministically derived from <see cref="ArcGlobalToken"/>
/// with frosted translucent backgrounds, specular sheen borders, holographic glow accents,
/// AntD-calibrated crisp radii, and Compact density awareness.
/// </summary>
[DesignToken]
public readonly record struct ArcSpecialToken(
    AliasToken Alias,
    [DesignTokenIgnore] ArcGlobalToken Global,
    bool IsDark,
    bool IsCompact,
    // Frosted glass & holographic surfaces
    ColorRgba GlassBg,
    ColorRgba GlassBgStrong,
    ColorRgba GlassBgSubtle,
    ColorRgba GlassBorder,
    ColorRgba GlassSheen,
    ColorRgba GlassHoverBg,
    ColorRgba GlassActiveBg,
    ColorRgba GlassTrackBg,
    ColorRgba GlowAccent,
    ColorRgba GlowAccentSoft,
    ColorRgba HoloSheenA,
    ColorRgba HoloSheenB,
    ColorRgba HoloSheenC,
    // Semantic surfaces & ink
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
    ColorRgba Accent,
    ColorRgba AccentStrong,
    ColorRgba AccentSubtle,
    ColorRgba AccentForeground,
    ColorRgba Success,
    ColorRgba Warning,
    ColorRgba Danger,
    ColorRgba Info,
    ColorRgba SuccessSubtle,
    ColorRgba WarningSubtle,
    ColorRgba DangerSubtle,
    ColorRgba InfoSubtle,
    ColorRgba DangerForeground,
    ColorRgba ControlTrack,
    ColorRgba ControlThumb,
    ColorRgba Series1,
    ColorRgba Series2,
    ColorRgba Series3,
    ColorRgba Series4,
    ColorRgba FocusRing,
    // Shadows
    BoxShadowToken ShadowResting,
    BoxShadowToken ShadowRaised,
    BoxShadowToken ShadowFloating,
    BoxShadowToken GlassShadow,
    BoxShadowToken FocusShadow,
    BoxShadowToken GlowShadow,
    // Calibrated crisp AntD radii & metrics
    float EdgeWidth,
    float RadiusXS,
    float RadiusSM,
    float RadiusControl,
    float RadiusPanel,
    float RadiusSurface,
    float RadiusPill,
    float Space1,
    float Space2,
    float Space3,
    float Space4,
    float Space5,
    float Space6,
    float CardPadding,
    float ControlSizeSM,
    float ControlSizeMD,
    float ControlSizeLG,
    float TypeXS,
    float TypeSM,
    float TypeBase,
    float TypeLG,
    float TypeXL,
    float Type2XL,
    int WeightRegular,
    int WeightMedium,
    int WeightSemibold,
    float LeadingDisplay,
    float LeadingBody,
    float DisabledOpacity) : IComponentToken<ArcSpecialToken>
{
    private static readonly ColorRgba PureWhite = ColorRgba.FromHex("#FFFFFF");
    private static readonly ColorRgba DarkDangerInk = ColorRgba.FromHex("#1A0808");

    static ArcSpecialToken IComponentToken<ArcSpecialToken>.FromAlias(in AliasToken alias)
        => FromAlias(in alias);

    /// <summary>Derives an <see cref="ArcSpecialToken"/> from <paramref name="alias"/> and optional <paramref name="globalPatch"/>.</summary>
    public static ArcSpecialToken FromAlias(in AliasToken alias, in ArcGlobalTokenPatch globalPatch = default)
    {
        var global = ArcGlobalToken.FromAlias(in alias, in globalPatch);
        return FromGlobal(in global);
    }

    /// <summary>Derives an <see cref="ArcSpecialToken"/> directly from a resolved <see cref="ArcGlobalToken"/>.</summary>
    public static ArcSpecialToken FromGlobal(in ArcGlobalToken g)
    {
        var glassBase = g.IsDark ? g.SurfaceRaised : PureWhite;
        var glassBg = ArcOklch.WithAlpha(glassBase, g.IsDark ? 0.72 : 0.76);
        var glassBgStrong = ArcOklch.WithAlpha(glassBase, g.IsDark ? 0.86 : 0.88);
        var glassBgSubtle = ArcOklch.WithAlpha(glassBase, g.IsDark ? 0.50 : 0.56);
        var glassBorder = g.IsDark
            ? ArcOklch.WithAlpha(PureWhite, 0.16)
            : ArcOklch.WithAlpha(g.Foreground, 0.12);
        var glassSheen = g.IsDark
            ? ArcOklch.WithAlpha(PureWhite, 0.14)
            : ArcOklch.WithAlpha(PureWhite, 0.72);
        var glassHover = g.IsDark
            ? ArcOklch.WithAlpha(PureWhite, 0.10)
            : ArcOklch.WithAlpha(g.Foreground, 0.06);
        var glassActive = g.IsDark
            ? ArcOklch.WithAlpha(PureWhite, 0.16)
            : ArcOklch.WithAlpha(PureWhite, 0.94);
        var glassTrack = g.IsDark
            ? ArcOklch.WithAlpha(g.Neutral10, 0.72)
            : ArcOklch.WithAlpha(g.Neutral10, 0.07);
        var glowAccent = ArcOklch.WithAlpha(g.Accent, g.IsDark ? 0.42 : 0.28);
        var glowAccentSoft = ArcOklch.WithAlpha(g.Accent, g.IsDark ? 0.18 : 0.12);
        var holoA = ArcOklch.WithAlpha(g.Series1, g.IsDark ? 0.28 : 0.20);
        var holoB = ArcOklch.WithAlpha(g.Series2, g.IsDark ? 0.26 : 0.18);
        var holoC = ArcOklch.WithAlpha(g.Series3, g.IsDark ? 0.24 : 0.16);
        var dangerFg = ArcOklch.Contrast(PureWhite, g.Danger) >= 4.5 ? PureWhite : DarkDangerInk;

        var glassShadow = g.IsDark
            ? new BoxShadowToken(
                new BoxShadowLayer(0f, 10f, 28f, 0f, new ColorRgba(0, 0, 0, 0x4E)),
                new BoxShadowLayer(0f, 1f, 0f, 0f, ArcOklch.WithAlpha(PureWhite, 0.10), Inset: true),
                LayerCount: 2)
            : new BoxShadowToken(
                new BoxShadowLayer(0f, 8f, 24f, 0f, new ColorRgba(0, 0, 0, 0x12)),
                new BoxShadowLayer(0f, 1f, 0f, 0f, ArcOklch.WithAlpha(PureWhite, 0.75), Inset: true),
                LayerCount: 2);

        var focusShadow = new BoxShadowToken(
            new BoxShadowLayer(0f, 0f, 0f, g.FocusRingWidth, g.FocusRing),
            LayerCount: 1);

        var glowShadow = new BoxShadowToken(
            new BoxShadowLayer(0f, 0f, 18f, 0f, glowAccent),
            LayerCount: 1);

        return new ArcSpecialToken(
            Alias: g.Alias,
            Global: g,
            IsDark: g.IsDark,
            IsCompact: g.IsCompact,
            GlassBg: glassBg,
            GlassBgStrong: glassBgStrong,
            GlassBgSubtle: glassBgSubtle,
            GlassBorder: glassBorder,
            GlassSheen: glassSheen,
            GlassHoverBg: glassHover,
            GlassActiveBg: glassActive,
            GlassTrackBg: glassTrack,
            GlowAccent: glowAccent,
            GlowAccentSoft: glowAccentSoft,
            HoloSheenA: holoA,
            HoloSheenB: holoB,
            HoloSheenC: holoC,
            Background: g.Background,
            Surface: g.Surface,
            SurfaceRaised: g.SurfaceRaised,
            SurfaceMuted: g.SurfaceMuted,
            Scrim: g.Scrim,
            Foreground: g.Foreground,
            TextSecondary: g.TextSecondary,
            TextMuted: g.TextMuted,
            Border: g.Border,
            BorderSubtle: g.BorderSubtle,
            BorderStrong: g.BorderStrong,
            Accent: g.Accent,
            AccentStrong: g.AccentStrong,
            AccentSubtle: g.AccentSubtle,
            AccentForeground: g.AccentForeground,
            Success: g.Success,
            Warning: g.Warning,
            Danger: g.Danger,
            Info: g.Info,
            SuccessSubtle: g.SuccessSubtle,
            WarningSubtle: g.WarningSubtle,
            DangerSubtle: g.DangerSubtle,
            InfoSubtle: g.InfoSubtle,
            DangerForeground: dangerFg,
            ControlTrack: g.ControlTrack,
            ControlThumb: g.ControlThumb,
            Series1: g.Series1,
            Series2: g.Series2,
            Series3: g.Series3,
            Series4: g.Series4,
            FocusRing: g.FocusRing,
            ShadowResting: g.ShadowResting,
            ShadowRaised: g.ShadowRaised,
            ShadowFloating: g.ShadowFloating,
            GlassShadow: glassShadow,
            FocusShadow: focusShadow,
            GlowShadow: glowShadow,
            EdgeWidth: g.EdgeWidth,
            RadiusXS: g.RadiusXS,
            RadiusSM: g.RadiusSM,
            RadiusControl: g.RadiusControl,
            RadiusPanel: g.RadiusPanel,
            RadiusSurface: g.RadiusSurface,
            RadiusPill: g.RadiusPill,
            Space1: g.Space1,
            Space2: g.Space2,
            Space3: g.Space3,
            Space4: g.Space4,
            Space5: g.Space5,
            Space6: g.Space6,
            CardPadding: g.CardPadding,
            ControlSizeSM: g.ControlSizeSM,
            ControlSizeMD: g.ControlSizeMD,
            ControlSizeLG: g.ControlSizeLG,
            TypeXS: g.TypeXS,
            TypeSM: g.TypeSM,
            TypeBase: g.TypeBase,
            TypeLG: g.TypeLG,
            TypeXL: g.TypeXL,
            Type2XL: g.Type2XL,
            WeightRegular: g.WeightRegular,
            WeightMedium: g.WeightMedium,
            WeightSemibold: g.WeightSemibold,
            LeadingDisplay: g.LeadingDisplay,
            LeadingBody: g.LeadingBody,
            DisabledOpacity: 0.45f);
    }

    /// <summary>Resolves <see cref="ArcSpecialToken"/> and patch cache hash from <paramref name="theme"/> and optional <paramref name="config"/>.</summary>
    public static ArcSpecialToken FromTheme(in ResolvedTheme theme, ArcConfigProvider? config, out uint patchHash)
    {
        var alias = theme.Alias;
        var patch = config?.GlobalTokenOverride ?? default;
        patchHash = patch.GetHash();
        return FromAlias(in alias, in patch);
    }

    /// <summary>Returns a harmonious OKLCH accent/series color for zero-based <paramref name="index"/>.</summary>
    public ColorRgba ResolveSeriesColor(int index)
    {
        var slot = ((index % 8) + 8) % 8;
        return slot switch
        {
            0 => Series1,
            1 => Series2,
            2 => Series3,
            3 => Series4,
            4 => Info,
            5 => Success,
            6 => Warning,
            _ => Danger
        };
    }

    /// <summary>Returns semantic color for <paramref name="status"/>.</summary>
    public ColorRgba ResolveStatusColor(ArcStatus status) => status switch
    {
        ArcStatus.Info => Info,
        ArcStatus.Success => Success,
        ArcStatus.Warning => Warning,
        ArcStatus.Danger => Danger,
        _ => Accent
    };
}

/// <summary>
/// Zero-reflection theme registry covering Wave 2 Batch D of <see cref="WowUI.ArcDesign"/>:
/// 28 Special Interactive &amp; Glass C+D components across Glass &amp; Surfaces (5), Navigation &amp; Docks (5),
/// Interactive &amp; Playful (8), Data &amp; Loaders (6), and Media &amp; Voice (4).
/// </summary>
internal static class ArcSpecialThemeRegistry
{
    /// <summary>Registers all 28 Special Interactive &amp; Glass components with <paramref name="coordinator"/>.</summary>
    public static void RegisterComponents(ThemeSwitchCoordinator coordinator)
    {
        ArgumentNullException.ThrowIfNull(coordinator);

        // Glass & Surfaces (5)
        coordinator.RegisterComponentType<ArcSpecialToken>(ArcGlassCard.StyleKey, ArcGlassCard.GenerateStyles);
        coordinator.RegisterComponentType<ArcSpecialToken>(ArcGlassMenu.StyleKey, ArcGlassMenu.GenerateStyles);
        coordinator.RegisterComponentType<ArcSpecialToken>(ArcGlassSegmented.StyleKey, ArcGlassSegmented.GenerateStyles);
        coordinator.RegisterComponentType<ArcSpecialToken>(ArcGlassTabBar.StyleKey, ArcGlassTabBar.GenerateStyles);
        coordinator.RegisterComponentType<ArcSpecialToken>(ArcHoloCard.StyleKey, ArcHoloCard.GenerateStyles);

        // Navigation & Docks (5)
        coordinator.RegisterComponentType<ArcSpecialToken>(ArcMagnifyDock.StyleKey, ArcMagnifyDock.GenerateStyles);
        coordinator.RegisterComponentType<ArcSpecialToken>(ArcLiquidTabBar.StyleKey, ArcLiquidTabBar.GenerateStyles);
        coordinator.RegisterComponentType<ArcSpecialToken>(ArcToolDock.StyleKey, ArcToolDock.GenerateStyles);
        coordinator.RegisterComponentType<ArcSpecialToken>(ArcMorphNav.StyleKey, ArcMorphNav.GenerateStyles);
        coordinator.RegisterComponentType<ArcSpecialToken>(ArcTocProgress.StyleKey, ArcTocProgress.GenerateStyles);

        // Interactive & Playful (8)
        coordinator.RegisterComponentType<ArcSpecialToken>(ArcActionMorph.StyleKey, ArcActionMorph.GenerateStyles);
        coordinator.RegisterComponentType<ArcSpecialToken>(ArcArmingSwitch.StyleKey, ArcArmingSwitch.GenerateStyles);
        coordinator.RegisterComponentType<ArcSpecialToken>(ArcCelebrateButton.StyleKey, ArcCelebrateButton.GenerateStyles);
        coordinator.RegisterComponentType<ArcSpecialToken>(ArcPadlockToggle.StyleKey, ArcPadlockToggle.GenerateStyles);
        coordinator.RegisterComponentType<ArcSpecialToken>(ArcSlideToConfirm.StyleKey, ArcSlideToConfirm.GenerateStyles);
        coordinator.RegisterComponentType<ArcSpecialToken>(ArcEmojiPicker.StyleKey, ArcEmojiPicker.GenerateStyles);
        coordinator.RegisterComponentType<ArcSpecialToken>(ArcUndoToast.StyleKey, ArcUndoToast.GenerateStyles);
        coordinator.RegisterComponentType<ArcSpecialToken>(ArcKeycapKeyboard.StyleKey, ArcKeycapKeyboard.GenerateStyles);

        // Data & Loaders (6)
        coordinator.RegisterComponentType<ArcSpecialToken>(ArcActivityRings.StyleKey, ArcActivityRings.GenerateStyles);
        coordinator.RegisterComponentType<ArcSpecialToken>(ArcBranchGraph.StyleKey, ArcBranchGraph.GenerateStyles);
        coordinator.RegisterComponentType<ArcSpecialToken>(ArcServerRack.StyleKey, ArcServerRack.GenerateStyles);
        coordinator.RegisterComponentType<ArcSpecialToken>(ArcDotMatrixLoader.StyleKey, ArcDotMatrixLoader.GenerateStyles);
        coordinator.RegisterComponentType<ArcSpecialToken>(ArcMorphLoader.StyleKey, ArcMorphLoader.GenerateStyles);
        coordinator.RegisterComponentType<ArcSpecialToken>(ArcTimeDial.StyleKey, ArcTimeDial.GenerateStyles);

        // Media & Voice (4)
        coordinator.RegisterComponentType<ArcSpecialToken>(ArcLightboxGallery.StyleKey, ArcLightboxGallery.GenerateStyles);
        coordinator.RegisterComponentType<ArcSpecialToken>(ArcLinkUnfurl.StyleKey, ArcLinkUnfurl.GenerateStyles);
        coordinator.RegisterComponentType<ArcSpecialToken>(ArcVoiceOrb.StyleKey, ArcVoiceOrb.GenerateStyles);
        coordinator.RegisterComponentType<ArcSpecialToken>(ArcVoiceRecorder.StyleKey, ArcVoiceRecorder.GenerateStyles);
    }

    /// <summary>Registers all 28 scoped stylesheets into <paramref name="arena"/> for <paramref name="theme"/>.</summary>
    public static void RegisterSheets(
        NodeArena arena,
        in ResolvedTheme theme,
        StyleSheetCache cache,
        ArcConfigProvider? config = null)
    {
        ArgumentNullException.ThrowIfNull(arena);
        ArgumentNullException.ThrowIfNull(cache);

        var token = ArcSpecialToken.FromTheme(in theme, config, out var patchHash);

        // Glass & Surfaces (5)
        RegisterSheet(arena, in theme, cache, ArcGlassCard.StyleKey, in token, patchHash, ArcGlassCard.GenerateStyles);
        RegisterSheet(arena, in theme, cache, ArcGlassMenu.StyleKey, in token, patchHash, ArcGlassMenu.GenerateStyles);
        RegisterSheet(arena, in theme, cache, ArcGlassSegmented.StyleKey, in token, patchHash, ArcGlassSegmented.GenerateStyles);
        RegisterSheet(arena, in theme, cache, ArcGlassTabBar.StyleKey, in token, patchHash, ArcGlassTabBar.GenerateStyles);
        RegisterSheet(arena, in theme, cache, ArcHoloCard.StyleKey, in token, patchHash, ArcHoloCard.GenerateStyles);

        // Navigation & Docks (5)
        RegisterSheet(arena, in theme, cache, ArcMagnifyDock.StyleKey, in token, patchHash, ArcMagnifyDock.GenerateStyles);
        RegisterSheet(arena, in theme, cache, ArcLiquidTabBar.StyleKey, in token, patchHash, ArcLiquidTabBar.GenerateStyles);
        RegisterSheet(arena, in theme, cache, ArcToolDock.StyleKey, in token, patchHash, ArcToolDock.GenerateStyles);
        RegisterSheet(arena, in theme, cache, ArcMorphNav.StyleKey, in token, patchHash, ArcMorphNav.GenerateStyles);
        RegisterSheet(arena, in theme, cache, ArcTocProgress.StyleKey, in token, patchHash, ArcTocProgress.GenerateStyles);

        // Interactive & Playful (8)
        RegisterSheet(arena, in theme, cache, ArcActionMorph.StyleKey, in token, patchHash, ArcActionMorph.GenerateStyles);
        RegisterSheet(arena, in theme, cache, ArcArmingSwitch.StyleKey, in token, patchHash, ArcArmingSwitch.GenerateStyles);
        RegisterSheet(arena, in theme, cache, ArcCelebrateButton.StyleKey, in token, patchHash, ArcCelebrateButton.GenerateStyles);
        RegisterSheet(arena, in theme, cache, ArcPadlockToggle.StyleKey, in token, patchHash, ArcPadlockToggle.GenerateStyles);
        RegisterSheet(arena, in theme, cache, ArcSlideToConfirm.StyleKey, in token, patchHash, ArcSlideToConfirm.GenerateStyles);
        RegisterSheet(arena, in theme, cache, ArcEmojiPicker.StyleKey, in token, patchHash, ArcEmojiPicker.GenerateStyles);
        RegisterSheet(arena, in theme, cache, ArcUndoToast.StyleKey, in token, patchHash, ArcUndoToast.GenerateStyles);
        RegisterSheet(arena, in theme, cache, ArcKeycapKeyboard.StyleKey, in token, patchHash, ArcKeycapKeyboard.GenerateStyles);

        // Data & Loaders (6)
        RegisterSheet(arena, in theme, cache, ArcActivityRings.StyleKey, in token, patchHash, ArcActivityRings.GenerateStyles);
        RegisterSheet(arena, in theme, cache, ArcBranchGraph.StyleKey, in token, patchHash, ArcBranchGraph.GenerateStyles);
        RegisterSheet(arena, in theme, cache, ArcServerRack.StyleKey, in token, patchHash, ArcServerRack.GenerateStyles);
        RegisterSheet(arena, in theme, cache, ArcDotMatrixLoader.StyleKey, in token, patchHash, ArcDotMatrixLoader.GenerateStyles);
        RegisterSheet(arena, in theme, cache, ArcMorphLoader.StyleKey, in token, patchHash, ArcMorphLoader.GenerateStyles);
        RegisterSheet(arena, in theme, cache, ArcTimeDial.StyleKey, in token, patchHash, ArcTimeDial.GenerateStyles);

        // Media & Voice (4)
        RegisterSheet(arena, in theme, cache, ArcLightboxGallery.StyleKey, in token, patchHash, ArcLightboxGallery.GenerateStyles);
        RegisterSheet(arena, in theme, cache, ArcLinkUnfurl.StyleKey, in token, patchHash, ArcLinkUnfurl.GenerateStyles);
        RegisterSheet(arena, in theme, cache, ArcVoiceOrb.StyleKey, in token, patchHash, ArcVoiceOrb.GenerateStyles);
        RegisterSheet(arena, in theme, cache, ArcVoiceRecorder.StyleKey, in token, patchHash, ArcVoiceRecorder.GenerateStyles);
    }

    private static void RegisterSheet(
        NodeArena arena,
        in ResolvedTheme theme,
        StyleSheetCache cache,
        ComponentStyleKey key,
        in ArcSpecialToken token,
        uint patchHash,
        TokenStyleFactory<ArcSpecialToken> factory)
    {
        var handle = cache.GetOrCreate(theme, key, in token, patchHash, factory);
        if (cache.TryGetSheet(handle, out var sheet) && sheet is not null)
        {
            StyleResolver.RegisterScopedStyleSheet(arena, sheet);
        }
    }
}
