using WowUI.Core;
using WowUI.Style;

namespace WowUI.ArcDesign;

/// <summary>
/// Component Design Token for all 16 touch-first mobile Arc Design controls
/// (<see cref="ArcMobilePage"/>, <see cref="ArcMobileNavbar"/>, <see cref="ArcMobileTabbar"/>,
/// <see cref="ArcMobileActionSheet"/>, <see cref="ArcMobileSheet"/>, <see cref="ArcMobileSideDrawer"/>,
/// <see cref="ArcMobileListGroup"/>, <see cref="ArcMobileListItem"/>, <see cref="ArcMobileSwipeableRow"/>,
/// <see cref="ArcMobilePullToRefresh"/>, <see cref="ArcMobilePinInput"/>, <see cref="ArcMobileWheelPicker"/>,
/// <see cref="ArcMobileSearchbar"/>, <see cref="ArcMobileNumberStepper"/>, <see cref="ArcMobileToolbar"/>,
/// and <see cref="ArcMobileBannerNotification"/>).
/// Calibrates 44px touch targets in Default mode and 36px touch targets in Compact mode with crisp AntD radii.
/// </summary>
[DesignToken]
public readonly record struct ArcMobileToken(
    AliasToken Alias,
    [DesignTokenIgnore] ArcGlobalToken Global,
    // Touch & chrome metrics (44px Default / 36px Compact touch ergonomics)
    float TouchTargetHeight,
    float NavbarHeight,
    float TabbarHeight,
    float ToolbarHeight,
    float ListRowMinHeight,
    float PinBoxSize,
    float WheelRowHeight,
    float SearchbarHeight,
    float StepperHeight,
    // Crisp AntD-calibrated radii
    float RadiusXS,
    float RadiusSM,
    float RadiusControl,
    float RadiusPanel,
    float RadiusSurface,
    float RadiusPill,
    // Spacing & border metrics
    float PaddingX,
    float PaddingY,
    float CompactPadding,
    float Gap,
    float SectionGap,
    float BorderWidth,
    // Typography metrics
    float FontSizeXS,
    float FontSizeSM,
    float FontSizeBase,
    float FontSizeLG,
    float FontSizeXL,
    int WeightRegular,
    int WeightMedium,
    int WeightSemibold,
    float LeadingDisplay,
    float LeadingBody,
    // Surfaces & borders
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
    // Accent & semantic tones
    ColorRgba Accent,
    ColorRgba AccentStrong,
    ColorRgba AccentSubtle,
    ColorRgba AccentForeground,
    ColorRgba Info,
    ColorRgba InfoSubtle,
    ColorRgba Success,
    ColorRgba SuccessSubtle,
    ColorRgba Warning,
    ColorRgba WarningSubtle,
    ColorRgba Danger,
    ColorRgba DangerSubtle,
    ColorRgba DangerForeground,
    ColorRgba HandleColor,
    ColorRgba BadgeBg,
    ColorRgba BadgeForeground,
    // Elevation & states
    BoxShadowToken ShadowResting,
    BoxShadowToken ShadowRaised,
    BoxShadowToken ShadowFloating,
    BoxShadowToken FocusShadow,
    float DisabledOpacity) : IComponentToken<ArcMobileToken>
{
    static ArcMobileToken IComponentToken<ArcMobileToken>.FromAlias(in AliasToken alias)
        => FromAlias(in alias, default);

    /// <summary>Derives default mobile token values from <paramref name="alias"/> with optional overrides.</summary>
    public static ArcMobileToken FromAlias(in AliasToken alias, in ArcMobileTokenPatch patch = default)
    {
        var global = ArcGlobalToken.FromAlias(in alias);
        return FromGlobal(in global, in patch);
    }

    /// <summary>Derives mobile token values directly from a resolved <see cref="ArcGlobalToken"/>.</summary>
    public static ArcMobileToken FromGlobal(in ArcGlobalToken global, in ArcMobileTokenPatch patch = default)
    {
        var isCompact = global.IsCompact;
        var dangerFg = ArcOklch.Contrast(global.Neutral0, global.Danger) >= 4.5
            ? global.Neutral0
            : global.Neutral11;
        var focusShadow = new BoxShadowToken(
            new BoxShadowLayer(0f, 0f, 0f, global.FocusRingWidth, global.FocusRing),
            LayerCount: 1);

        var defaults = new ArcMobileToken(
            Alias: global.Alias,
            Global: global,
            TouchTargetHeight: isCompact ? 36f : 44f,
            NavbarHeight: isCompact ? 40f : 48f,
            TabbarHeight: isCompact ? 46f : 56f,
            ToolbarHeight: isCompact ? 40f : 48f,
            ListRowMinHeight: isCompact ? 36f : 44f,
            PinBoxSize: isCompact ? 36f : 44f,
            WheelRowHeight: isCompact ? 34f : 40f,
            SearchbarHeight: isCompact ? 34f : 40f,
            StepperHeight: isCompact ? 36f : 44f,
            RadiusXS: global.RadiusXS,
            RadiusSM: global.RadiusSM,
            RadiusControl: global.RadiusControl,
            RadiusPanel: global.RadiusPanel,
            RadiusSurface: global.RadiusSurface,
            RadiusPill: global.RadiusPill,
            PaddingX: global.Space4,
            PaddingY: global.Space3,
            CompactPadding: global.Space2,
            Gap: global.Space2,
            SectionGap: global.Space4,
            BorderWidth: global.EdgeWidth,
            FontSizeXS: global.TypeXS,
            FontSizeSM: global.TypeSM,
            FontSizeBase: global.TypeBase,
            FontSizeLG: global.TypeLG,
            FontSizeXL: global.TypeXL,
            WeightRegular: global.WeightRegular,
            WeightMedium: global.WeightMedium,
            WeightSemibold: global.WeightSemibold,
            LeadingDisplay: global.LeadingDisplay,
            LeadingBody: global.LeadingBody,
            Background: global.Background,
            Surface: global.Surface,
            SurfaceRaised: global.SurfaceRaised,
            SurfaceMuted: global.SurfaceMuted,
            Scrim: global.Scrim,
            Foreground: global.Foreground,
            TextSecondary: global.TextSecondary,
            TextMuted: global.TextMuted,
            Border: global.Border,
            BorderSubtle: global.BorderSubtle,
            BorderStrong: global.BorderStrong,
            Accent: global.Accent,
            AccentStrong: global.AccentStrong,
            AccentSubtle: global.AccentSubtle,
            AccentForeground: global.AccentForeground,
            Info: global.Info,
            InfoSubtle: global.InfoSubtle,
            Success: global.Success,
            SuccessSubtle: global.SuccessSubtle,
            Warning: global.Warning,
            WarningSubtle: global.WarningSubtle,
            Danger: global.Danger,
            DangerSubtle: global.DangerSubtle,
            DangerForeground: dangerFg,
            HandleColor: global.BorderStrong,
            BadgeBg: global.Danger,
            BadgeForeground: dangerFg,
            ShadowResting: global.ShadowResting,
            ShadowRaised: global.ShadowRaised,
            ShadowFloating: global.ShadowFloating,
            FocusShadow: focusShadow,
            DisabledOpacity: 0.45f);

        return patch.HasAnyOverride ? patch.ApplyTo(in defaults) : defaults;
    }
}

/// <summary>
/// Zero-reflection theme registry covering Wave 2 Batch G of <see cref="WowUI.ArcDesign"/>:
/// all 16 Touch-First Mobile Arc Controls.
/// </summary>
internal static class ArcMobileThemeRegistry
{
    /// <summary>Registers all 16 mobile component stylesheet factories with <paramref name="coordinator"/>.</summary>
    public static void RegisterComponents(ThemeSwitchCoordinator coordinator)
    {
        ArgumentNullException.ThrowIfNull(coordinator);

        coordinator.RegisterComponentType<ArcMobileToken>(ArcMobilePage.StyleKey, ArcMobilePage.GenerateStyles);
        coordinator.RegisterComponentType<ArcMobileToken>(ArcMobileNavbar.StyleKey, ArcMobileNavbar.GenerateStyles);
        coordinator.RegisterComponentType<ArcMobileToken>(ArcMobileTabbar.StyleKey, ArcMobileTabbar.GenerateStyles);
        coordinator.RegisterComponentType<ArcMobileToken>(ArcMobileActionSheet.StyleKey, ArcMobileActionSheet.GenerateStyles);
        coordinator.RegisterComponentType<ArcMobileToken>(ArcMobileSheet.StyleKey, ArcMobileSheet.GenerateStyles);
        coordinator.RegisterComponentType<ArcMobileToken>(ArcMobileSideDrawer.StyleKey, ArcMobileSideDrawer.GenerateStyles);
        coordinator.RegisterComponentType<ArcMobileToken>(ArcMobileListGroup.StyleKey, ArcMobileListGroup.GenerateStyles);
        coordinator.RegisterComponentType<ArcMobileToken>(ArcMobileListItem.StyleKey, ArcMobileListItem.GenerateStyles);
        coordinator.RegisterComponentType<ArcMobileToken>(ArcMobileSwipeableRow.StyleKey, ArcMobileSwipeableRow.GenerateStyles);
        coordinator.RegisterComponentType<ArcMobileToken>(ArcMobilePullToRefresh.StyleKey, ArcMobilePullToRefresh.GenerateStyles);
        coordinator.RegisterComponentType<ArcMobileToken>(ArcMobilePinInput.StyleKey, ArcMobilePinInput.GenerateStyles);
        coordinator.RegisterComponentType<ArcMobileToken>(ArcMobileWheelPicker.StyleKey, ArcMobileWheelPicker.GenerateStyles);
        coordinator.RegisterComponentType<ArcMobileToken>(ArcMobileSearchbar.StyleKey, ArcMobileSearchbar.GenerateStyles);
        coordinator.RegisterComponentType<ArcMobileToken>(ArcMobileNumberStepper.StyleKey, ArcMobileNumberStepper.GenerateStyles);
        coordinator.RegisterComponentType<ArcMobileToken>(ArcMobileToolbar.StyleKey, ArcMobileToolbar.GenerateStyles);
        coordinator.RegisterComponentType<ArcMobileToken>(ArcMobileBannerNotification.StyleKey, ArcMobileBannerNotification.GenerateStyles);
    }

    /// <summary>Registers all 16 mobile component scoped stylesheets into <paramref name="arena"/> for <paramref name="theme"/>.</summary>
    public static void RegisterSheets(
        NodeArena arena,
        in ResolvedTheme theme,
        StyleSheetCache cache,
        ArcConfigProvider? config = null)
    {
        ArgumentNullException.ThrowIfNull(arena);
        ArgumentNullException.ThrowIfNull(cache);

        var alias = theme.Alias;
        var patch = config?.GlobalTokenOverride ?? default;
        var patchHash = patch.GetHash();
        var global = ArcGlobalToken.FromAlias(in alias, in patch);
        var mobileToken = ArcMobileToken.FromGlobal(in global);

        RegisterSheet(arena, in theme, cache, ArcMobilePage.StyleKey, in mobileToken, patchHash, ArcMobilePage.GenerateStyles);
        RegisterSheet(arena, in theme, cache, ArcMobileNavbar.StyleKey, in mobileToken, patchHash, ArcMobileNavbar.GenerateStyles);
        RegisterSheet(arena, in theme, cache, ArcMobileTabbar.StyleKey, in mobileToken, patchHash, ArcMobileTabbar.GenerateStyles);
        RegisterSheet(arena, in theme, cache, ArcMobileActionSheet.StyleKey, in mobileToken, patchHash, ArcMobileActionSheet.GenerateStyles);
        RegisterSheet(arena, in theme, cache, ArcMobileSheet.StyleKey, in mobileToken, patchHash, ArcMobileSheet.GenerateStyles);
        RegisterSheet(arena, in theme, cache, ArcMobileSideDrawer.StyleKey, in mobileToken, patchHash, ArcMobileSideDrawer.GenerateStyles);
        RegisterSheet(arena, in theme, cache, ArcMobileListGroup.StyleKey, in mobileToken, patchHash, ArcMobileListGroup.GenerateStyles);
        RegisterSheet(arena, in theme, cache, ArcMobileListItem.StyleKey, in mobileToken, patchHash, ArcMobileListItem.GenerateStyles);
        RegisterSheet(arena, in theme, cache, ArcMobileSwipeableRow.StyleKey, in mobileToken, patchHash, ArcMobileSwipeableRow.GenerateStyles);
        RegisterSheet(arena, in theme, cache, ArcMobilePullToRefresh.StyleKey, in mobileToken, patchHash, ArcMobilePullToRefresh.GenerateStyles);
        RegisterSheet(arena, in theme, cache, ArcMobilePinInput.StyleKey, in mobileToken, patchHash, ArcMobilePinInput.GenerateStyles);
        RegisterSheet(arena, in theme, cache, ArcMobileWheelPicker.StyleKey, in mobileToken, patchHash, ArcMobileWheelPicker.GenerateStyles);
        RegisterSheet(arena, in theme, cache, ArcMobileSearchbar.StyleKey, in mobileToken, patchHash, ArcMobileSearchbar.GenerateStyles);
        RegisterSheet(arena, in theme, cache, ArcMobileNumberStepper.StyleKey, in mobileToken, patchHash, ArcMobileNumberStepper.GenerateStyles);
        RegisterSheet(arena, in theme, cache, ArcMobileToolbar.StyleKey, in mobileToken, patchHash, ArcMobileToolbar.GenerateStyles);
        RegisterSheet(arena, in theme, cache, ArcMobileBannerNotification.StyleKey, in mobileToken, patchHash, ArcMobileBannerNotification.GenerateStyles);
    }

    private static void RegisterSheet<TToken>(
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
