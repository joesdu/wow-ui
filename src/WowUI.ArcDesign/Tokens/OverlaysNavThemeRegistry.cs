using WowUI.Core;
using WowUI.Style;

namespace WowUI.ArcDesign;

/// <summary>
/// Component Design Token for Arc Design overlay surfaces (<see cref="ArcDialog"/>, <see cref="ArcDrawer"/>,
/// <see cref="ArcBottomSheet"/>, <see cref="ArcPopover"/>, <see cref="ArcTooltip"/>, <see cref="ArcHoverCard"/>,
/// and <see cref="ArcSplashScreen"/>).
/// </summary>
[DesignToken]
public readonly record struct ArcOverlayToken(
    AliasToken Alias,
    [DesignTokenIgnore] ArcGlobalToken Global,
    ColorRgba SurfaceBg,
    ColorRgba SurfaceRaisedBg,
    ColorRgba SurfaceMutedBg,
    ColorRgba ScrimBg,
    ColorRgba BorderColor,
    ColorRgba BorderSubtleColor,
    ColorRgba ForegroundColor,
    ColorRgba TextSecondaryColor,
    ColorRgba TextMutedColor,
    ColorRgba AccentColor,
    ColorRgba AccentStrongColor,
    ColorRgba AccentSubtleColor,
    ColorRgba AccentForegroundColor,
    ColorRgba DangerColor,
    ColorRgba DangerForegroundColor,
    ColorRgba TooltipBg,
    ColorRgba TooltipForeground,
    ColorRgba HandleColor,
    BoxShadowToken FloatingShadow,
    BoxShadowToken RaisedShadow,
    float DialogRadius,
    float PanelRadius,
    float TooltipRadius,
    float ControlRadius,
    float PillRadius,
    float Padding,
    float CompactPadding,
    float Gap,
    float HeaderFontSize,
    float BodyFontSize,
    float SmallFontSize,
    float ControlHeightSM,
    float ControlHeightMD,
    float BorderWidth) : IComponentToken<ArcOverlayToken>
{
    static ArcOverlayToken IComponentToken<ArcOverlayToken>.FromAlias(in AliasToken alias)
        => FromAlias(in alias, default);

    /// <summary>Derives default overlay token values from <paramref name="alias"/> with optional overrides.</summary>
    public static ArcOverlayToken FromAlias(in AliasToken alias, in ArcOverlayTokenPatch patch = default)
    {
        var global = ArcGlobalToken.FromAlias(in alias);
        return FromGlobal(in global, in patch);
    }

    /// <summary>Derives overlay token values directly from a resolved <see cref="ArcGlobalToken"/>.</summary>
    public static ArcOverlayToken FromGlobal(in ArcGlobalToken global, in ArcOverlayTokenPatch patch = default)
    {
        var tooltipBg = global.IsDark ? global.SurfaceRaised : global.Neutral10;
        var tooltipFg = global.IsDark ? global.Foreground : global.Neutral0;
        var dangerFg = ArcOklch.Contrast(global.Neutral0, global.Danger) >= 4.5
            ? global.Neutral0
            : global.Neutral11;

        var defaults = new ArcOverlayToken(
            Alias: global.Alias,
            Global: global,
            SurfaceBg: global.Surface,
            SurfaceRaisedBg: global.SurfaceRaised,
            SurfaceMutedBg: global.SurfaceMuted,
            ScrimBg: global.Scrim,
            BorderColor: global.Border,
            BorderSubtleColor: global.BorderSubtle,
            ForegroundColor: global.Foreground,
            TextSecondaryColor: global.TextSecondary,
            TextMutedColor: global.TextMuted,
            AccentColor: global.Accent,
            AccentStrongColor: global.AccentStrong,
            AccentSubtleColor: global.AccentSubtle,
            AccentForegroundColor: global.AccentForeground,
            DangerColor: global.Danger,
            DangerForegroundColor: dangerFg,
            TooltipBg: tooltipBg,
            TooltipForeground: tooltipFg,
            HandleColor: global.BorderStrong,
            FloatingShadow: global.ShadowFloating,
            RaisedShadow: global.ShadowRaised,
            DialogRadius: global.RadiusSurface,
            PanelRadius: global.RadiusPanel,
            TooltipRadius: global.RadiusSM,
            ControlRadius: global.RadiusControl,
            PillRadius: global.RadiusPill,
            Padding: global.CardPadding,
            CompactPadding: global.Space3,
            Gap: global.Space3,
            HeaderFontSize: global.TypeLG,
            BodyFontSize: global.TypeBase,
            SmallFontSize: global.TypeSM,
            ControlHeightSM: global.ControlSizeSM,
            ControlHeightMD: global.ControlSizeMD,
            BorderWidth: global.EdgeWidth);

        return patch.HasAnyOverride ? patch.ApplyTo(in defaults) : defaults;
    }
}

/// <summary>
/// Component Design Token for Arc Design menu surfaces (<see cref="ArcContextMenu"/>, <see cref="ArcDropdownMenu"/>,
/// <see cref="ArcRadialMenu"/>, and <see cref="ArcUserMenu"/>).
/// </summary>
[DesignToken]
public readonly record struct ArcMenuToken(
    AliasToken Alias,
    [DesignTokenIgnore] ArcGlobalToken Global,
    ColorRgba SurfaceBg,
    ColorRgba SurfaceMutedBg,
    ColorRgba ItemHoverBg,
    ColorRgba ItemActiveBg,
    ColorRgba BorderColor,
    ColorRgba SeparatorColor,
    ColorRgba ForegroundColor,
    ColorRgba TextSecondaryColor,
    ColorRgba TextMutedColor,
    ColorRgba AccentColor,
    ColorRgba AccentSubtleColor,
    ColorRgba AccentForegroundColor,
    ColorRgba DangerColor,
    ColorRgba DangerSubtleColor,
    ColorRgba RingTrackColor,
    ColorRgba RingActiveColor,
    BoxShadowToken FloatingShadow,
    BoxShadowToken RaisedShadow,
    float PanelRadius,
    float ItemRadius,
    float ControlRadius,
    float PillRadius,
    float ItemHeight,
    float ItemPaddingX,
    float ItemPaddingY,
    float FontSize,
    float SmallFontSize,
    float BorderWidth) : IComponentToken<ArcMenuToken>
{
    static ArcMenuToken IComponentToken<ArcMenuToken>.FromAlias(in AliasToken alias)
        => FromAlias(in alias, default);

    /// <summary>Derives default menu token values from <paramref name="alias"/> with optional overrides.</summary>
    public static ArcMenuToken FromAlias(in AliasToken alias, in ArcMenuTokenPatch patch = default)
    {
        var global = ArcGlobalToken.FromAlias(in alias);
        return FromGlobal(in global, in patch);
    }

    /// <summary>Derives menu token values directly from a resolved <see cref="ArcGlobalToken"/>.</summary>
    public static ArcMenuToken FromGlobal(in ArcGlobalToken global, in ArcMenuTokenPatch patch = default)
    {
        var defaults = new ArcMenuToken(
            Alias: global.Alias,
            Global: global,
            SurfaceBg: global.SurfaceRaised,
            SurfaceMutedBg: global.SurfaceMuted,
            ItemHoverBg: global.SurfaceMuted,
            ItemActiveBg: global.AccentSubtle,
            BorderColor: global.Border,
            SeparatorColor: global.BorderSubtle,
            ForegroundColor: global.Foreground,
            TextSecondaryColor: global.TextSecondary,
            TextMutedColor: global.TextMuted,
            AccentColor: global.Accent,
            AccentSubtleColor: global.AccentSubtle,
            AccentForegroundColor: global.AccentForeground,
            DangerColor: global.Danger,
            DangerSubtleColor: global.DangerSubtle,
            RingTrackColor: global.Border,
            RingActiveColor: global.Accent,
            FloatingShadow: global.ShadowFloating,
            RaisedShadow: global.ShadowRaised,
            PanelRadius: global.RadiusPanel,
            ItemRadius: global.RadiusSM,
            ControlRadius: global.RadiusControl,
            PillRadius: global.RadiusPill,
            ItemHeight: global.ControlSizeMD,
            ItemPaddingX: global.ListItemPaddingX,
            ItemPaddingY: global.ListItemPaddingY,
            FontSize: global.TypeBase,
            SmallFontSize: global.TypeSM,
            BorderWidth: global.EdgeWidth);

        return patch.HasAnyOverride ? patch.ApplyTo(in defaults) : defaults;
    }
}

/// <summary>
/// Component Design Token for Arc Design inline and floating messages (<see cref="ArcAlert"/>,
/// <see cref="ArcAnnouncementBar"/>, <see cref="ArcCookieConsent"/>, <see cref="ArcToast"/>,
/// and <see cref="ArcToastStack"/>).
/// </summary>
[DesignToken]
public readonly record struct ArcMessageToken(
    AliasToken Alias,
    [DesignTokenIgnore] ArcGlobalToken Global,
    ColorRgba SurfaceBg,
    ColorRgba SurfaceRaisedBg,
    ColorRgba SurfaceMutedBg,
    ColorRgba BorderColor,
    ColorRgba ForegroundColor,
    ColorRgba TextSecondaryColor,
    ColorRgba TextMutedColor,
    ColorRgba AccentColor,
    ColorRgba AccentStrongColor,
    ColorRgba AccentSubtleColor,
    ColorRgba AccentForegroundColor,
    ColorRgba InfoColor,
    ColorRgba InfoBg,
    ColorRgba SuccessColor,
    ColorRgba SuccessBg,
    ColorRgba WarningColor,
    ColorRgba WarningBg,
    ColorRgba DangerColor,
    ColorRgba DangerBg,
    ColorRgba SwitchTrackBg,
    ColorRgba SwitchOnBg,
    ColorRgba SwitchThumbBg,
    BoxShadowToken FloatingShadow,
    BoxShadowToken RaisedShadow,
    float PanelRadius,
    float ControlRadius,
    float PillRadius,
    float PaddingX,
    float PaddingY,
    float Gap,
    float FontSize,
    float SmallFontSize,
    float ControlHeightSM,
    float BorderWidth) : IComponentToken<ArcMessageToken>
{
    static ArcMessageToken IComponentToken<ArcMessageToken>.FromAlias(in AliasToken alias)
        => FromAlias(in alias, default);

    /// <summary>Derives default message token values from <paramref name="alias"/> with optional overrides.</summary>
    public static ArcMessageToken FromAlias(in AliasToken alias, in ArcMessageTokenPatch patch = default)
    {
        var global = ArcGlobalToken.FromAlias(in alias);
        return FromGlobal(in global, in patch);
    }

    /// <summary>Derives message token values directly from a resolved <see cref="ArcGlobalToken"/>.</summary>
    public static ArcMessageToken FromGlobal(in ArcGlobalToken global, in ArcMessageTokenPatch patch = default)
    {
        var defaults = new ArcMessageToken(
            Alias: global.Alias,
            Global: global,
            SurfaceBg: global.Surface,
            SurfaceRaisedBg: global.SurfaceRaised,
            SurfaceMutedBg: global.SurfaceMuted,
            BorderColor: global.Border,
            ForegroundColor: global.Foreground,
            TextSecondaryColor: global.TextSecondary,
            TextMutedColor: global.TextMuted,
            AccentColor: global.Accent,
            AccentStrongColor: global.AccentStrong,
            AccentSubtleColor: global.AccentSubtle,
            AccentForegroundColor: global.AccentForeground,
            InfoColor: global.Info,
            InfoBg: global.InfoSubtle,
            SuccessColor: global.Success,
            SuccessBg: global.SuccessSubtle,
            WarningColor: global.Warning,
            WarningBg: global.WarningSubtle,
            DangerColor: global.Danger,
            DangerBg: global.DangerSubtle,
            SwitchTrackBg: global.ControlTrack,
            SwitchOnBg: global.ControlOn,
            SwitchThumbBg: global.ControlThumb,
            FloatingShadow: global.ShadowFloating,
            RaisedShadow: global.ShadowRaised,
            PanelRadius: global.RadiusPanel,
            ControlRadius: global.RadiusControl,
            PillRadius: global.RadiusPill,
            PaddingX: global.Space4,
            PaddingY: global.Space3,
            Gap: global.Space3,
            FontSize: global.TypeBase,
            SmallFontSize: global.TypeSM,
            ControlHeightSM: global.ControlSizeSM,
            BorderWidth: global.EdgeWidth);

        return patch.HasAnyOverride ? patch.ApplyTo(in defaults) : defaults;
    }
}

/// <summary>
/// Component Design Token for Arc Design navigation controls (<see cref="ArcBreadcrumb"/>,
/// <see cref="ArcTabs"/>, <see cref="ArcFluidTabControl"/>, and <see cref="ArcPagination"/>).
/// </summary>
[DesignToken]
public readonly record struct ArcNavigationToken(
    AliasToken Alias,
    [DesignTokenIgnore] ArcGlobalToken Global,
    ColorRgba SurfaceBg,
    ColorRgba SurfaceMutedBg,
    ColorRgba TrackBg,
    ColorRgba IndicatorBg,
    ColorRgba BorderColor,
    ColorRgba BorderSubtleColor,
    ColorRgba ForegroundColor,
    ColorRgba TextSecondaryColor,
    ColorRgba TextMutedColor,
    ColorRgba AccentColor,
    ColorRgba AccentSubtleColor,
    ColorRgba AccentForegroundColor,
    ColorRgba ItemHoverBg,
    BoxShadowToken IndicatorShadow,
    float ControlRadius,
    float PanelRadius,
    float SmallRadius,
    float PillRadius,
    float ItemHeightSM,
    float ItemHeightMD,
    float ItemHeightLG,
    float PaddingX,
    float Gap,
    float FontSizeSM,
    float FontSizeMD,
    float FontSizeLG,
    float IndicatorHeight,
    float BorderWidth) : IComponentToken<ArcNavigationToken>
{
    static ArcNavigationToken IComponentToken<ArcNavigationToken>.FromAlias(in AliasToken alias)
        => FromAlias(in alias, default);

    /// <summary>Derives default navigation token values from <paramref name="alias"/> with optional overrides.</summary>
    public static ArcNavigationToken FromAlias(in AliasToken alias, in ArcNavigationTokenPatch patch = default)
    {
        var global = ArcGlobalToken.FromAlias(in alias);
        return FromGlobal(in global, in patch);
    }

    /// <summary>Derives navigation token values directly from a resolved <see cref="ArcGlobalToken"/>.</summary>
    public static ArcNavigationToken FromGlobal(in ArcGlobalToken global, in ArcNavigationTokenPatch patch = default)
    {
        var defaults = new ArcNavigationToken(
            Alias: global.Alias,
            Global: global,
            SurfaceBg: global.Surface,
            SurfaceMutedBg: global.SurfaceMuted,
            TrackBg: global.SurfaceMuted,
            IndicatorBg: global.SurfaceRaised,
            BorderColor: global.Border,
            BorderSubtleColor: global.BorderSubtle,
            ForegroundColor: global.Foreground,
            TextSecondaryColor: global.TextSecondary,
            TextMutedColor: global.TextMuted,
            AccentColor: global.Accent,
            AccentSubtleColor: global.AccentSubtle,
            AccentForegroundColor: global.AccentForeground,
            ItemHoverBg: global.SurfaceMuted,
            IndicatorShadow: global.ShadowResting,
            ControlRadius: global.RadiusControl,
            PanelRadius: global.RadiusPanel,
            SmallRadius: global.RadiusSM,
            PillRadius: global.RadiusPill,
            ItemHeightSM: global.ControlSizeSM,
            ItemHeightMD: global.ControlSizeMD,
            ItemHeightLG: global.ControlSizeLG,
            PaddingX: global.Space3,
            Gap: global.Space2,
            FontSizeSM: global.TypeSM,
            FontSizeMD: global.TypeBase,
            FontSizeLG: global.TypeLG,
            IndicatorHeight: 2f,
            BorderWidth: global.EdgeWidth);

        return patch.HasAnyOverride ? patch.ApplyTo(in defaults) : defaults;
    }
}

/// <summary>
/// Zero-reflection theme registry covering Batch 4 of <see cref="WowUI.ArcDesign"/>:
/// Overlays (7), Menus (4), Messages (5), and Navigation (4) = 20 components.
/// </summary>
internal static class ArcOverlaysNavThemeRegistry
{
    /// <summary>Registers all 20 Overlays, Menus, Messages, and Navigation components with <paramref name="coordinator"/>.</summary>
    public static void RegisterComponents(ThemeSwitchCoordinator coordinator)
    {
        ArgumentNullException.ThrowIfNull(coordinator);

        // Overlays (7)
        coordinator.RegisterComponentType<ArcOverlayToken>(ArcDialog.StyleKey, ArcDialog.GenerateStyles);
        coordinator.RegisterComponentType<ArcOverlayToken>(ArcDrawer.StyleKey, ArcDrawer.GenerateStyles);
        coordinator.RegisterComponentType<ArcOverlayToken>(ArcBottomSheet.StyleKey, ArcBottomSheet.GenerateStyles);
        coordinator.RegisterComponentType<ArcOverlayToken>(ArcPopover.StyleKey, ArcPopover.GenerateStyles);
        coordinator.RegisterComponentType<ArcOverlayToken>(ArcTooltip.StyleKey, ArcTooltip.GenerateStyles);
        coordinator.RegisterComponentType<ArcOverlayToken>(ArcHoverCard.StyleKey, ArcHoverCard.GenerateStyles);
        coordinator.RegisterComponentType<ArcOverlayToken>(ArcSplashScreen.StyleKey, ArcSplashScreen.GenerateStyles);

        // Menus (4)
        coordinator.RegisterComponentType<ArcMenuToken>(ArcContextMenu.StyleKey, ArcContextMenu.GenerateStyles);
        coordinator.RegisterComponentType<ArcMenuToken>(ArcDropdownMenu.StyleKey, ArcDropdownMenu.GenerateStyles);
        coordinator.RegisterComponentType<ArcMenuToken>(ArcRadialMenu.StyleKey, ArcRadialMenu.GenerateStyles);
        coordinator.RegisterComponentType<ArcMenuToken>(ArcUserMenu.StyleKey, ArcUserMenu.GenerateStyles);

        // Messages (5)
        coordinator.RegisterComponentType<ArcMessageToken>(ArcAlert.StyleKey, ArcAlert.GenerateStyles);
        coordinator.RegisterComponentType<ArcMessageToken>(ArcAnnouncementBar.StyleKey, ArcAnnouncementBar.GenerateStyles);
        coordinator.RegisterComponentType<ArcMessageToken>(ArcCookieConsent.StyleKey, ArcCookieConsent.GenerateStyles);
        coordinator.RegisterComponentType<ArcMessageToken>(ArcToast.StyleKey, ArcToast.GenerateStyles);
        coordinator.RegisterComponentType<ArcMessageToken>(ArcToastStack.StyleKey, ArcToastStack.GenerateStyles);

        // Navigation (4)
        coordinator.RegisterComponentType<ArcNavigationToken>(ArcBreadcrumb.StyleKey, ArcBreadcrumb.GenerateStyles);
        coordinator.RegisterComponentType<ArcNavigationToken>(ArcTabs.StyleKey, ArcTabs.GenerateStyles);
        coordinator.RegisterComponentType<ArcNavigationToken>(ArcFluidTabControl.StyleKey, ArcFluidTabControl.GenerateStyles);
        coordinator.RegisterComponentType<ArcNavigationToken>(ArcPagination.StyleKey, ArcPagination.GenerateStyles);
    }

    /// <summary>Registers all 20 scoped stylesheets into <paramref name="arena"/> for <paramref name="theme"/>.</summary>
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

        var overlayToken = ArcOverlayToken.FromGlobal(in global);
        var menuToken = ArcMenuToken.FromGlobal(in global);
        var messageToken = ArcMessageToken.FromGlobal(in global);
        var navToken = ArcNavigationToken.FromGlobal(in global);

        // Overlays (7)
        RegisterSheet(arena, in theme, cache, ArcDialog.StyleKey, in overlayToken, patchHash, ArcDialog.GenerateStyles);
        RegisterSheet(arena, in theme, cache, ArcDrawer.StyleKey, in overlayToken, patchHash, ArcDrawer.GenerateStyles);
        RegisterSheet(arena, in theme, cache, ArcBottomSheet.StyleKey, in overlayToken, patchHash, ArcBottomSheet.GenerateStyles);
        RegisterSheet(arena, in theme, cache, ArcPopover.StyleKey, in overlayToken, patchHash, ArcPopover.GenerateStyles);
        RegisterSheet(arena, in theme, cache, ArcTooltip.StyleKey, in overlayToken, patchHash, ArcTooltip.GenerateStyles);
        RegisterSheet(arena, in theme, cache, ArcHoverCard.StyleKey, in overlayToken, patchHash, ArcHoverCard.GenerateStyles);
        RegisterSheet(arena, in theme, cache, ArcSplashScreen.StyleKey, in overlayToken, patchHash, ArcSplashScreen.GenerateStyles);

        // Menus (4)
        RegisterSheet(arena, in theme, cache, ArcContextMenu.StyleKey, in menuToken, patchHash, ArcContextMenu.GenerateStyles);
        RegisterSheet(arena, in theme, cache, ArcDropdownMenu.StyleKey, in menuToken, patchHash, ArcDropdownMenu.GenerateStyles);
        RegisterSheet(arena, in theme, cache, ArcRadialMenu.StyleKey, in menuToken, patchHash, ArcRadialMenu.GenerateStyles);
        RegisterSheet(arena, in theme, cache, ArcUserMenu.StyleKey, in menuToken, patchHash, ArcUserMenu.GenerateStyles);

        // Messages (5)
        RegisterSheet(arena, in theme, cache, ArcAlert.StyleKey, in messageToken, patchHash, ArcAlert.GenerateStyles);
        RegisterSheet(arena, in theme, cache, ArcAnnouncementBar.StyleKey, in messageToken, patchHash, ArcAnnouncementBar.GenerateStyles);
        RegisterSheet(arena, in theme, cache, ArcCookieConsent.StyleKey, in messageToken, patchHash, ArcCookieConsent.GenerateStyles);
        RegisterSheet(arena, in theme, cache, ArcToast.StyleKey, in messageToken, patchHash, ArcToast.GenerateStyles);
        RegisterSheet(arena, in theme, cache, ArcToastStack.StyleKey, in messageToken, patchHash, ArcToastStack.GenerateStyles);

        // Navigation (4)
        RegisterSheet(arena, in theme, cache, ArcBreadcrumb.StyleKey, in navToken, patchHash, ArcBreadcrumb.GenerateStyles);
        RegisterSheet(arena, in theme, cache, ArcTabs.StyleKey, in navToken, patchHash, ArcTabs.GenerateStyles);
        RegisterSheet(arena, in theme, cache, ArcFluidTabControl.StyleKey, in navToken, patchHash, ArcFluidTabControl.GenerateStyles);
        RegisterSheet(arena, in theme, cache, ArcPagination.StyleKey, in navToken, patchHash, ArcPagination.GenerateStyles);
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
