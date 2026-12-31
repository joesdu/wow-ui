using WowUI.Core;
using WowUI.Style;

namespace WowUI.ArcDesign;

/// <summary>
/// Component-group Design Token for Arc Design Layout components (<see cref="ArcBackToTop"/>,
/// <see cref="ArcCyclicPanel"/>, <see cref="ArcFullScreenPanel"/>, <see cref="ArcSticky"/>,
/// <see cref="ArcTilePanel"/>, <see cref="ArcVirtualizingUniformWrapPanel"/>, and <see cref="ArcWaterfallPanel"/>).
/// Derived deterministically from <see cref="ArcGlobalToken"/> so Light/Dark, OKLCH accents, AntD-calibrated corners,
/// and Compact desktop density automatically propagate with zero runtime reflection.
/// </summary>
[DesignToken]
public readonly record struct ArcLayoutToken(
    AliasToken Alias,
    [DesignTokenIgnore] ArcGlobalToken Global,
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
    ColorRgba ControlFill,
    ColorRgba FocusRing,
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
    float ControlSizeSM,
    float ControlSizeMD,
    float BackToTopSize,
    float DefaultGap,
    float PanelPadding,
    float FontSizeXS,
    float FontSizeSM,
    float FontSizeBase,
    float FontSizeLG,
    int WeightMedium,
    int WeightSemibold,
    float LeadingBody,
    BoxShadowToken ShadowResting,
    BoxShadowToken ShadowRaised,
    BoxShadowToken ShadowFloating) : IComponentToken<ArcLayoutToken>
{
    static ArcLayoutToken IComponentToken<ArcLayoutToken>.FromAlias(in AliasToken alias)
        => FromAlias(in alias, default, default);

    /// <summary>Derives an <see cref="ArcLayoutToken"/> from <paramref name="alias"/> with optional global and component patches.</summary>
    public static ArcLayoutToken FromAlias(
        in AliasToken alias,
        in ArcGlobalTokenPatch globalPatch = default,
        in ArcLayoutTokenPatch patch = default)
    {
        var g = ArcGlobalToken.FromAlias(in alias, in globalPatch);
        var defaults = new ArcLayoutToken(
            Alias: alias,
            Global: g,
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
            ControlFill: g.ControlFill,
            FocusRing: g.FocusRing,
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
            ControlSizeSM: g.ControlSizeSM,
            ControlSizeMD: g.ControlSizeMD,
            BackToTopSize: g.IsCompact ? 34f : 40f,
            DefaultGap: g.Space3,
            PanelPadding: g.CardPadding,
            FontSizeXS: g.TypeXS,
            FontSizeSM: g.TypeSM,
            FontSizeBase: g.TypeBase,
            FontSizeLG: g.TypeLG,
            WeightMedium: g.WeightMedium,
            WeightSemibold: g.WeightSemibold,
            LeadingBody: g.LeadingBody,
            ShadowResting: g.ShadowResting,
            ShadowRaised: g.ShadowRaised,
            ShadowFloating: g.ShadowFloating);

        return patch.HasAnyOverride ? patch.ApplyTo(in defaults) : defaults;
    }
}

/// <summary>
/// Component-group Design Token for Arc Design Media components (<see cref="ArcCardStack"/>,
/// <see cref="ArcCarousel"/>, <see cref="ArcImageCompare"/>, and <see cref="ArcPageViewer"/>).
/// Derived deterministically from <see cref="ArcGlobalToken"/> with Compact density and AntD-calibrated radii.
/// </summary>
[DesignToken]
public readonly record struct ArcMediaToken(
    AliasToken Alias,
    [DesignTokenIgnore] ArcGlobalToken Global,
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
    ColorRgba ControlBg,
    ColorRgba ControlBgHover,
    ColorRgba DotBg,
    ColorRgba DotActiveBg,
    ColorRgba DividerHandleBg,
    ColorRgba DividerLineColor,
    ColorRgba BadgeBg,
    ColorRgba FocusRing,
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
    float ControlSizeSM,
    float ControlSizeMD,
    float DotWidth,
    float DotActiveWidth,
    float DotHeight,
    float ArrowButtonSize,
    float DividerWidth,
    float DividerHandleSize,
    float CardPadding,
    float FontSizeXS,
    float FontSizeSM,
    float FontSizeBase,
    float FontSizeLG,
    float FontSizeXL,
    int WeightMedium,
    int WeightSemibold,
    float LeadingDisplay,
    float LeadingBody,
    BoxShadowToken ShadowResting,
    BoxShadowToken ShadowRaised,
    BoxShadowToken ShadowFloating) : IComponentToken<ArcMediaToken>
{
    static ArcMediaToken IComponentToken<ArcMediaToken>.FromAlias(in AliasToken alias)
        => FromAlias(in alias, default, default);

    /// <summary>Derives an <see cref="ArcMediaToken"/> from <paramref name="alias"/> with optional global and component patches.</summary>
    public static ArcMediaToken FromAlias(
        in AliasToken alias,
        in ArcGlobalTokenPatch globalPatch = default,
        in ArcMediaTokenPatch patch = default)
    {
        var g = ArcGlobalToken.FromAlias(in alias, in globalPatch);
        var defaults = new ArcMediaToken(
            Alias: alias,
            Global: g,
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
            ControlBg: ArcOklch.WithAlpha(g.SurfaceRaised, g.IsDark ? 0.88 : 0.92),
            ControlBgHover: g.SurfaceRaised,
            DotBg: ArcOklch.WithAlpha(g.Foreground, g.IsDark ? 0.30 : 0.24),
            DotActiveBg: g.Accent,
            DividerHandleBg: g.SurfaceRaised,
            DividerLineColor: g.SurfaceRaised,
            BadgeBg: ArcOklch.WithAlpha(g.IsDark ? g.Neutral1 : g.Neutral11, 0.78),
            FocusRing: g.FocusRing,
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
            ControlSizeSM: g.ControlSizeSM,
            ControlSizeMD: g.ControlSizeMD,
            DotWidth: g.IsCompact ? 12f : 16f,
            DotActiveWidth: g.IsCompact ? 20f : 26f,
            DotHeight: 4f,
            ArrowButtonSize: g.IsCompact ? 28f : 32f,
            DividerWidth: 2f,
            DividerHandleSize: g.IsCompact ? 26f : 32f,
            CardPadding: g.CardPadding,
            FontSizeXS: g.TypeXS,
            FontSizeSM: g.TypeSM,
            FontSizeBase: g.TypeBase,
            FontSizeLG: g.TypeLG,
            FontSizeXL: g.TypeXL,
            WeightMedium: g.WeightMedium,
            WeightSemibold: g.WeightSemibold,
            LeadingDisplay: g.LeadingDisplay,
            LeadingBody: g.LeadingBody,
            ShadowResting: g.ShadowResting,
            ShadowRaised: g.ShadowRaised,
            ShadowFloating: g.ShadowFloating);

        return patch.HasAnyOverride ? patch.ApplyTo(in defaults) : defaults;
    }
}

/// <summary>
/// Zero-reflection theme registry for Batch 7 Arc Design components:
/// Layout (7), Media (4), TextEffects (6), and QrCode (1) — 18 components total.
/// </summary>
internal static class ArcLayoutMediaThemeRegistry
{
    /// <summary>Registers all 18 Layout, Media, TextEffects, and QrCode component stylesheets with <paramref name="coordinator"/>.</summary>
    public static void RegisterComponents(ThemeSwitchCoordinator coordinator)
    {
        ArgumentNullException.ThrowIfNull(coordinator);

        // Layout (7)
        coordinator.RegisterComponentType<ArcLayoutToken>(ArcBackToTop.StyleKey, ArcBackToTop.GenerateStyles);
        coordinator.RegisterComponentType<ArcLayoutToken>(ArcCyclicPanel.StyleKey, ArcCyclicPanel.GenerateStyles);
        coordinator.RegisterComponentType<ArcLayoutToken>(ArcFullScreenPanel.StyleKey, ArcFullScreenPanel.GenerateStyles);
        coordinator.RegisterComponentType<ArcLayoutToken>(ArcSticky.StyleKey, ArcSticky.GenerateStyles);
        coordinator.RegisterComponentType<ArcLayoutToken>(ArcTilePanel.StyleKey, ArcTilePanel.GenerateStyles);
        coordinator.RegisterComponentType<ArcLayoutToken>(ArcVirtualizingUniformWrapPanel.StyleKey, ArcVirtualizingUniformWrapPanel.GenerateStyles);
        coordinator.RegisterComponentType<ArcLayoutToken>(ArcWaterfallPanel.StyleKey, ArcWaterfallPanel.GenerateStyles);

        // Media (4)
        coordinator.RegisterComponentType<ArcMediaToken>(ArcCardStack.StyleKey, ArcCardStack.GenerateStyles);
        coordinator.RegisterComponentType<ArcMediaToken>(ArcCarousel.StyleKey, ArcCarousel.GenerateStyles);
        coordinator.RegisterComponentType<ArcMediaToken>(ArcImageCompare.StyleKey, ArcImageCompare.GenerateStyles);
        coordinator.RegisterComponentType<ArcMediaToken>(ArcPageViewer.StyleKey, ArcPageViewer.GenerateStyles);

        // TextEffects (6)
        coordinator.RegisterComponentType<ArcGlobalToken>(ArcInViewTitle.StyleKey, ArcInViewTitle.GenerateStyles);
        coordinator.RegisterComponentType<ArcGlobalToken>(ArcSlotText.StyleKey, ArcSlotText.GenerateStyles);
        coordinator.RegisterComponentType<ArcGlobalToken>(ArcTextMorph.StyleKey, ArcTextMorph.GenerateStyles);
        coordinator.RegisterComponentType<ArcGlobalToken>(ArcTextReveal.StyleKey, ArcTextReveal.GenerateStyles);
        coordinator.RegisterComponentType<ArcGlobalToken>(ArcTextShimmer.StyleKey, ArcTextShimmer.GenerateStyles);
        coordinator.RegisterComponentType<ArcGlobalToken>(ArcWaveText.StyleKey, ArcWaveText.GenerateStyles);

        // QrCode & Barcode (2)
        coordinator.RegisterComponentType<ArcGlobalToken>(ArcQrCode.StyleKey, ArcQrCode.GenerateStyles);
        coordinator.RegisterComponentType<ArcGlobalToken>(ArcBarcode.StyleKey, ArcBarcode.GenerateStyles);
    }

    /// <summary>Registers scoped stylesheets for all 18 Layout, Media, TextEffects, and QrCode components into <paramref name="arena"/>.</summary>
    public static void RegisterSheets(
        NodeArena arena,
        in ResolvedTheme theme,
        StyleSheetCache cache,
        ArcConfigProvider? config = null)
    {
        ArgumentNullException.ThrowIfNull(arena);
        ArgumentNullException.ThrowIfNull(cache);

        var alias = theme.Alias;
        var globalPatch = config?.GlobalTokenOverride ?? default;
        var patchHash = globalPatch.GetHash();
        var layoutToken = ArcLayoutToken.FromAlias(in alias, in globalPatch);
        var mediaToken = ArcMediaToken.FromAlias(in alias, in globalPatch);
        var globalToken = ArcGlobalToken.FromAlias(in alias, in globalPatch);

        // Layout (7)
        RegisterTokenSheet(arena, in theme, cache, ArcBackToTop.StyleKey, in layoutToken, patchHash, ArcBackToTop.GenerateStyles);
        RegisterTokenSheet(arena, in theme, cache, ArcCyclicPanel.StyleKey, in layoutToken, patchHash, ArcCyclicPanel.GenerateStyles);
        RegisterTokenSheet(arena, in theme, cache, ArcFullScreenPanel.StyleKey, in layoutToken, patchHash, ArcFullScreenPanel.GenerateStyles);
        RegisterTokenSheet(arena, in theme, cache, ArcSticky.StyleKey, in layoutToken, patchHash, ArcSticky.GenerateStyles);
        RegisterTokenSheet(arena, in theme, cache, ArcTilePanel.StyleKey, in layoutToken, patchHash, ArcTilePanel.GenerateStyles);
        RegisterTokenSheet(arena, in theme, cache, ArcVirtualizingUniformWrapPanel.StyleKey, in layoutToken, patchHash, ArcVirtualizingUniformWrapPanel.GenerateStyles);
        RegisterTokenSheet(arena, in theme, cache, ArcWaterfallPanel.StyleKey, in layoutToken, patchHash, ArcWaterfallPanel.GenerateStyles);

        // Media (4)
        RegisterTokenSheet(arena, in theme, cache, ArcCardStack.StyleKey, in mediaToken, patchHash, ArcCardStack.GenerateStyles);
        RegisterTokenSheet(arena, in theme, cache, ArcCarousel.StyleKey, in mediaToken, patchHash, ArcCarousel.GenerateStyles);
        RegisterTokenSheet(arena, in theme, cache, ArcImageCompare.StyleKey, in mediaToken, patchHash, ArcImageCompare.GenerateStyles);
        RegisterTokenSheet(arena, in theme, cache, ArcPageViewer.StyleKey, in mediaToken, patchHash, ArcPageViewer.GenerateStyles);

        // TextEffects (6)
        ArcStyleRegistryHelper.RegisterGlobal(arena, in theme, cache, ArcInViewTitle.StyleKey, in globalToken, patchHash, ArcInViewTitle.GenerateStyles);
        ArcStyleRegistryHelper.RegisterGlobal(arena, in theme, cache, ArcSlotText.StyleKey, in globalToken, patchHash, ArcSlotText.GenerateStyles);
        ArcStyleRegistryHelper.RegisterGlobal(arena, in theme, cache, ArcTextMorph.StyleKey, in globalToken, patchHash, ArcTextMorph.GenerateStyles);
        ArcStyleRegistryHelper.RegisterGlobal(arena, in theme, cache, ArcTextReveal.StyleKey, in globalToken, patchHash, ArcTextReveal.GenerateStyles);
        ArcStyleRegistryHelper.RegisterGlobal(arena, in theme, cache, ArcTextShimmer.StyleKey, in globalToken, patchHash, ArcTextShimmer.GenerateStyles);
        ArcStyleRegistryHelper.RegisterGlobal(arena, in theme, cache, ArcWaveText.StyleKey, in globalToken, patchHash, ArcWaveText.GenerateStyles);

        // QrCode & Barcode (2)
        ArcStyleRegistryHelper.RegisterGlobal(arena, in theme, cache, ArcQrCode.StyleKey, in globalToken, patchHash, ArcQrCode.GenerateStyles);
        ArcStyleRegistryHelper.RegisterGlobal(arena, in theme, cache, ArcBarcode.StyleKey, in globalToken, patchHash, ArcBarcode.GenerateStyles);
    }

    private static void RegisterTokenSheet<TToken>(
        NodeArena arena,
        in ResolvedTheme theme,
        StyleSheetCache cache,
        ComponentStyleKey key,
        in TToken token,
        uint patchHash,
        TokenStyleFactory<TToken> factory)
        where TToken : struct
    {
        var handle = cache.GetOrCreate(in theme, key, in token, patchHash, factory);
        if (cache.TryGetSheet(handle, out var sheet) && sheet is not null)
        {
            StyleResolver.RegisterScopedStyleSheet(arena, sheet);
        }
    }
}
