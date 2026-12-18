using WowUI.Core;
using WowUI.Style;

namespace WowUI.ArcDesign;

/// <summary>
/// Component Design Token for Arc Design IDE Docking controls (<see cref="ArcDockLayout"/>,
/// <see cref="ArcDockGroupView"/>, <see cref="ArcDockPane"/>, <see cref="ArcDockTab"/>,
/// <see cref="ArcDockAutoHide"/>, and <see cref="ArcDockPaneSwitcher"/>).
/// Deterministically derived from <see cref="ArcGlobalToken"/> with AntD-calibrated crisp corners and Compact density support.
/// </summary>
[DesignToken]
public readonly record struct ArcDockToken(
    AliasToken Alias,
    [DesignTokenIgnore] ArcGlobalToken Global,
    ColorRgba WorkspaceBg,
    ColorRgba SurfaceBg,
    ColorRgba SurfaceRaisedBg,
    ColorRgba SurfaceMutedBg,
    ColorRgba TabStripBg,
    ColorRgba TabActiveBg,
    ColorRgba TabHoverBg,
    ColorRgba HeaderBg,
    ColorRgba HeaderFocusedBg,
    ColorRgba AutoHideBg,
    ColorRgba AutoHideActiveBg,
    ColorRgba ScrimBg,
    ColorRgba BorderColor,
    ColorRgba BorderSubtleColor,
    ColorRgba BorderStrongColor,
    ColorRgba SplitterColor,
    ColorRgba SplitterHoverColor,
    ColorRgba ForegroundColor,
    ColorRgba TextSecondaryColor,
    ColorRgba TextMutedColor,
    ColorRgba AccentColor,
    ColorRgba AccentStrongColor,
    ColorRgba AccentSubtleColor,
    ColorRgba AccentForegroundColor,
    ColorRgba ModifiedDotColor,
    ColorRgba DangerColor,
    BoxShadowToken RestingShadow,
    BoxShadowToken RaisedShadow,
    BoxShadowToken FloatingShadow,
    float RadiusXS,
    float RadiusSM,
    float RadiusControl,
    float RadiusPanel,
    float RadiusSurface,
    float RadiusPill,
    float TabStripHeight,
    float PaneHeaderHeight,
    float AutoHideStripSize,
    float SplitterThickness,
    float TabPaddingX,
    float PanePadding,
    float Gap,
    float SmallGap,
    float FontSizeXS,
    float FontSizeSM,
    float FontSizeBase,
    float BorderWidth) : IComponentToken<ArcDockToken>
{
    static ArcDockToken IComponentToken<ArcDockToken>.FromAlias(in AliasToken alias)
        => FromAlias(in alias, default);

    /// <summary>Derives an <see cref="ArcDockToken"/> from <paramref name="alias"/> with optional overrides.</summary>
    public static ArcDockToken FromAlias(in AliasToken alias, in ArcDockTokenPatch patch = default)
    {
        var global = ArcGlobalToken.FromAlias(in alias);
        return FromGlobal(in global, in patch);
    }

    /// <summary>Derives an <see cref="ArcDockToken"/> directly from a resolved <see cref="ArcGlobalToken"/>.</summary>
    public static ArcDockToken FromGlobal(in ArcGlobalToken global, in ArcDockTokenPatch patch = default)
    {
        var isDark = global.IsDark;
        var isCompact = global.IsCompact;
        var defaults = new ArcDockToken(
            Alias: global.Alias,
            Global: global,
            WorkspaceBg: isDark ? global.Background : global.SurfaceMuted,
            SurfaceBg: global.Surface,
            SurfaceRaisedBg: global.SurfaceRaised,
            SurfaceMutedBg: global.SurfaceMuted,
            TabStripBg: global.SurfaceMuted,
            TabActiveBg: global.Surface,
            TabHoverBg: ArcOklch.WithAlpha(global.Foreground, isDark ? 0.06 : 0.04),
            HeaderBg: global.SurfaceMuted,
            HeaderFocusedBg: global.AccentSubtle,
            AutoHideBg: global.SurfaceMuted,
            AutoHideActiveBg: global.AccentSubtle,
            ScrimBg: global.Scrim,
            BorderColor: global.Border,
            BorderSubtleColor: global.BorderSubtle,
            BorderStrongColor: global.BorderStrong,
            SplitterColor: global.BorderSubtle,
            SplitterHoverColor: global.Accent,
            ForegroundColor: global.Foreground,
            TextSecondaryColor: global.TextSecondary,
            TextMutedColor: global.TextMuted,
            AccentColor: global.Accent,
            AccentStrongColor: global.AccentStrong,
            AccentSubtleColor: global.AccentSubtle,
            AccentForegroundColor: global.AccentForeground,
            ModifiedDotColor: global.Warning,
            DangerColor: global.Danger,
            RestingShadow: global.ShadowResting,
            RaisedShadow: global.ShadowRaised,
            FloatingShadow: global.ShadowFloating,
            RadiusXS: global.RadiusXS,
            RadiusSM: global.RadiusSM,
            RadiusControl: global.RadiusControl,
            RadiusPanel: global.RadiusPanel,
            RadiusSurface: global.RadiusSurface,
            RadiusPill: global.RadiusPill,
            TabStripHeight: isCompact ? 26f : 32f,
            PaneHeaderHeight: isCompact ? 26f : 32f,
            AutoHideStripSize: isCompact ? 28f : 34f,
            SplitterThickness: isCompact ? 4f : 5f,
            TabPaddingX: isCompact ? 8f : 12f,
            PanePadding: isCompact ? 8f : 12f,
            Gap: global.Space2,
            SmallGap: global.Space1,
            FontSizeXS: global.TypeXS,
            FontSizeSM: global.TypeSM,
            FontSizeBase: global.TypeBase,
            BorderWidth: global.EdgeWidth);

        return patch.HasAnyOverride ? patch.ApplyTo(in defaults) : defaults;
    }

    /// <summary>Resolves <see cref="ArcDockToken"/> and patch hash from <paramref name="theme"/> and optional <paramref name="config"/>.</summary>
    public static ArcDockToken FromTheme(in ResolvedTheme theme, ArcConfigProvider? config, out uint patchHash)
    {
        var alias = theme.Alias;
        var patch = config?.GlobalTokenOverride ?? default;
        patchHash = patch.GetHash();
        var global = ArcGlobalToken.FromAlias(in alias, in patch);
        return FromGlobal(in global);
    }
}

/// <summary>
/// Component Design Token for Arc Design Workflow Canvas controls (<see cref="ArcWorkflowCanvas"/>,
/// <see cref="ArcWorkflowMinimap"/>, and <see cref="ArcWorkflowZoomControls"/>).
/// </summary>
[DesignToken]
public readonly record struct ArcWorkflowToken(
    AliasToken Alias,
    [DesignTokenIgnore] ArcGlobalToken Global,
    ColorRgba CanvasBg,
    ColorRgba GridDotColor,
    ColorRgba NodeBg,
    ColorRgba NodeSelectedBg,
    ColorRgba NodeHeaderBg,
    ColorRgba NodeBorderColor,
    ColorRgba NodeSelectedBorderColor,
    ColorRgba PortFillColor,
    ColorRgba PortStrokeColor,
    ColorRgba EdgeColor,
    ColorRgba EdgeSelectedColor,
    ColorRgba MinimapBg,
    ColorRgba MinimapNodeFill,
    ColorRgba MinimapNodeSelectedFill,
    ColorRgba MinimapViewportFill,
    ColorRgba MinimapViewportStroke,
    ColorRgba ToolbarBg,
    ColorRgba ToolbarHoverBg,
    ColorRgba BorderColor,
    ColorRgba BorderSubtleColor,
    ColorRgba BorderStrongColor,
    ColorRgba ForegroundColor,
    ColorRgba TextSecondaryColor,
    ColorRgba TextMutedColor,
    ColorRgba AccentColor,
    ColorRgba AccentStrongColor,
    ColorRgba AccentSubtleColor,
    ColorRgba AccentForegroundColor,
    ColorRgba SuccessColor,
    ColorRgba WarningColor,
    ColorRgba DangerColor,
    ColorRgba InfoColor,
    BoxShadowToken NodeShadow,
    BoxShadowToken NodeSelectedShadow,
    BoxShadowToken ToolbarShadow,
    float RadiusXS,
    float RadiusSM,
    float RadiusControl,
    float RadiusPanel,
    float RadiusSurface,
    float RadiusPill,
    float NodePaddingX,
    float NodePaddingY,
    float ToolbarButtonSize,
    float EdgeStrokeWidth,
    float GridSpacing,
    float Gap,
    float SmallGap,
    float FontSizeXS,
    float FontSizeSM,
    float FontSizeBase,
    float BorderWidth) : IComponentToken<ArcWorkflowToken>
{
    static ArcWorkflowToken IComponentToken<ArcWorkflowToken>.FromAlias(in AliasToken alias)
        => FromAlias(in alias, default);

    /// <summary>Derives an <see cref="ArcWorkflowToken"/> from <paramref name="alias"/> with optional overrides.</summary>
    public static ArcWorkflowToken FromAlias(in AliasToken alias, in ArcWorkflowTokenPatch patch = default)
    {
        var global = ArcGlobalToken.FromAlias(in alias);
        return FromGlobal(in global, in patch);
    }

    /// <summary>Derives an <see cref="ArcWorkflowToken"/> directly from a resolved <see cref="ArcGlobalToken"/>.</summary>
    public static ArcWorkflowToken FromGlobal(in ArcGlobalToken global, in ArcWorkflowTokenPatch patch = default)
    {
        var isDark = global.IsDark;
        var isCompact = global.IsCompact;
        var defaults = new ArcWorkflowToken(
            Alias: global.Alias,
            Global: global,
            CanvasBg: isDark ? global.Background : global.SurfaceMuted,
            GridDotColor: ArcOklch.WithAlpha(global.BorderStrong, isDark ? 0.48 : 0.65),
            NodeBg: global.Surface,
            NodeSelectedBg: global.SurfaceRaised,
            NodeHeaderBg: global.SurfaceMuted,
            NodeBorderColor: global.Border,
            NodeSelectedBorderColor: global.Accent,
            PortFillColor: global.Surface,
            PortStrokeColor: global.Accent,
            EdgeColor: global.BorderStrong,
            EdgeSelectedColor: global.Accent,
            MinimapBg: ArcOklch.WithAlpha(global.SurfaceRaised, isDark ? 0.94 : 0.96),
            MinimapNodeFill: ArcOklch.WithAlpha(global.TextMuted, isDark ? 0.55 : 0.45),
            MinimapNodeSelectedFill: global.Accent,
            MinimapViewportFill: ArcOklch.WithAlpha(global.Accent, isDark ? 0.16 : 0.12),
            MinimapViewportStroke: global.Accent,
            ToolbarBg: global.SurfaceRaised,
            ToolbarHoverBg: global.SurfaceMuted,
            BorderColor: global.Border,
            BorderSubtleColor: global.BorderSubtle,
            BorderStrongColor: global.BorderStrong,
            ForegroundColor: global.Foreground,
            TextSecondaryColor: global.TextSecondary,
            TextMutedColor: global.TextMuted,
            AccentColor: global.Accent,
            AccentStrongColor: global.AccentStrong,
            AccentSubtleColor: global.AccentSubtle,
            AccentForegroundColor: global.AccentForeground,
            SuccessColor: global.Success,
            WarningColor: global.Warning,
            DangerColor: global.Danger,
            InfoColor: global.Info,
            NodeShadow: global.ShadowResting,
            NodeSelectedShadow: global.ShadowRaised,
            ToolbarShadow: global.ShadowRaised,
            RadiusXS: global.RadiusXS,
            RadiusSM: global.RadiusSM,
            RadiusControl: global.RadiusControl,
            RadiusPanel: global.RadiusPanel,
            RadiusSurface: global.RadiusSurface,
            RadiusPill: global.RadiusPill,
            NodePaddingX: isCompact ? 8f : 12f,
            NodePaddingY: isCompact ? 6f : 8f,
            ToolbarButtonSize: isCompact ? 22f : 28f,
            EdgeStrokeWidth: isCompact ? 1.75f : 2f,
            GridSpacing: isCompact ? 18f : 24f,
            Gap: global.Space2,
            SmallGap: global.Space1,
            FontSizeXS: global.TypeXS,
            FontSizeSM: global.TypeSM,
            FontSizeBase: global.TypeBase,
            BorderWidth: global.EdgeWidth);

        return patch.HasAnyOverride ? patch.ApplyTo(in defaults) : defaults;
    }

    /// <summary>Resolves <see cref="ArcWorkflowToken"/> and patch hash from <paramref name="theme"/> and optional <paramref name="config"/>.</summary>
    public static ArcWorkflowToken FromTheme(in ResolvedTheme theme, ArcConfigProvider? config, out uint patchHash)
    {
        var alias = theme.Alias;
        var patch = config?.GlobalTokenOverride ?? default;
        patchHash = patch.GetHash();
        var global = ArcGlobalToken.FromAlias(in alias, in patch);
        return FromGlobal(in global);
    }
}

/// <summary>
/// Component Design Token for Arc Design Office Ribbon controls (<see cref="ArcRibbon"/>,
/// <see cref="ArcRibbonTab"/>, <see cref="ArcRibbonGroup"/>, <see cref="ArcRibbonButton"/>,
/// <see cref="ArcRibbonSeparator"/>, and <see cref="ArcQuickAccessToolBar"/>).
/// </summary>
[DesignToken]
public readonly record struct ArcRibbonToken(
    AliasToken Alias,
    [DesignTokenIgnore] ArcGlobalToken Global,
    ColorRgba RibbonBg,
    ColorRgba TabBarBg,
    ColorRgba BodyBg,
    ColorRgba GroupBg,
    ColorRgba QuickAccessBg,
    ColorRgba ButtonHoverBg,
    ColorRgba ButtonActiveBg,
    ColorRgba ButtonSelectedBg,
    ColorRgba ButtonSelectedBorderColor,
    ColorRgba BorderColor,
    ColorRgba BorderSubtleColor,
    ColorRgba SeparatorColor,
    ColorRgba ForegroundColor,
    ColorRgba TextSecondaryColor,
    ColorRgba TextMutedColor,
    ColorRgba AccentColor,
    ColorRgba AccentStrongColor,
    ColorRgba AccentSubtleColor,
    ColorRgba AccentForegroundColor,
    BoxShadowToken RestingShadow,
    BoxShadowToken RaisedShadow,
    float RadiusXS,
    float RadiusSM,
    float RadiusControl,
    float RadiusPanel,
    float RadiusPill,
    float QuickAccessHeight,
    float TabBarHeight,
    float BodyMinHeight,
    float LargeButtonHeight,
    float LargeButtonMinWidth,
    float SmallButtonHeight,
    float GroupPaddingX,
    float GroupPaddingY,
    float Gap,
    float SmallGap,
    float FontSizeXS,
    float FontSizeSM,
    float FontSizeBase,
    float BorderWidth) : IComponentToken<ArcRibbonToken>
{
    static ArcRibbonToken IComponentToken<ArcRibbonToken>.FromAlias(in AliasToken alias)
        => FromAlias(in alias, default);

    /// <summary>Derives an <see cref="ArcRibbonToken"/> from <paramref name="alias"/> with optional overrides.</summary>
    public static ArcRibbonToken FromAlias(in AliasToken alias, in ArcRibbonTokenPatch patch = default)
    {
        var global = ArcGlobalToken.FromAlias(in alias);
        return FromGlobal(in global, in patch);
    }

    /// <summary>Derives an <see cref="ArcRibbonToken"/> directly from a resolved <see cref="ArcGlobalToken"/>.</summary>
    public static ArcRibbonToken FromGlobal(in ArcGlobalToken global, in ArcRibbonTokenPatch patch = default)
    {
        var isDark = global.IsDark;
        var isCompact = global.IsCompact;
        var defaults = new ArcRibbonToken(
            Alias: global.Alias,
            Global: global,
            RibbonBg: global.Surface,
            TabBarBg: global.SurfaceMuted,
            BodyBg: global.Surface,
            GroupBg: global.Surface,
            QuickAccessBg: global.SurfaceMuted,
            ButtonHoverBg: ArcOklch.WithAlpha(global.Foreground, isDark ? 0.08 : 0.05),
            ButtonActiveBg: ArcOklch.WithAlpha(global.Foreground, isDark ? 0.14 : 0.09),
            ButtonSelectedBg: global.AccentSubtle,
            ButtonSelectedBorderColor: global.Accent,
            BorderColor: global.Border,
            BorderSubtleColor: global.BorderSubtle,
            SeparatorColor: global.Border,
            ForegroundColor: global.Foreground,
            TextSecondaryColor: global.TextSecondary,
            TextMutedColor: global.TextMuted,
            AccentColor: global.Accent,
            AccentStrongColor: global.AccentStrong,
            AccentSubtleColor: global.AccentSubtle,
            AccentForegroundColor: global.AccentForeground,
            RestingShadow: global.ShadowResting,
            RaisedShadow: global.ShadowRaised,
            RadiusXS: global.RadiusXS,
            RadiusSM: global.RadiusSM,
            RadiusControl: global.RadiusControl,
            RadiusPanel: global.RadiusPanel,
            RadiusPill: global.RadiusPill,
            QuickAccessHeight: isCompact ? 24f : 28f,
            TabBarHeight: isCompact ? 26f : 32f,
            BodyMinHeight: isCompact ? 68f : 86f,
            LargeButtonHeight: isCompact ? 50f : 62f,
            LargeButtonMinWidth: isCompact ? 44f : 54f,
            SmallButtonHeight: isCompact ? 22f : 26f,
            GroupPaddingX: isCompact ? 6f : 10f,
            GroupPaddingY: isCompact ? 4f : 6f,
            Gap: global.Space2,
            SmallGap: global.Space1,
            FontSizeXS: global.TypeXS,
            FontSizeSM: global.TypeSM,
            FontSizeBase: global.TypeBase,
            BorderWidth: global.EdgeWidth);

        return patch.HasAnyOverride ? patch.ApplyTo(in defaults) : defaults;
    }

    /// <summary>Resolves <see cref="ArcRibbonToken"/> and patch hash from <paramref name="theme"/> and optional <paramref name="config"/>.</summary>
    public static ArcRibbonToken FromTheme(in ResolvedTheme theme, ArcConfigProvider? config, out uint patchHash)
    {
        var alias = theme.Alias;
        var patch = config?.GlobalTokenOverride ?? default;
        patchHash = patch.GetHash();
        var global = ArcGlobalToken.FromAlias(in alias, in patch);
        return FromGlobal(in global);
    }
}

/// <summary>
/// Zero-reflection theme &amp; stylesheet registry for Wave 2 Batch B of <see cref="WowUI.ArcDesign"/>:
/// IDE Docking (6), Workflow Canvas (3), and Office Ribbon (6) = 15 C+D components.
/// </summary>
internal static class ArcDockWorkflowRibbonThemeRegistry
{
    /// <summary>Registers all 15 IDE Docking, Workflow Canvas, and Office Ribbon components with <paramref name="coordinator"/>.</summary>
    public static void RegisterComponents(ThemeSwitchCoordinator coordinator)
    {
        ArgumentNullException.ThrowIfNull(coordinator);

        // IDE Docking (6)
        coordinator.RegisterComponentType<ArcDockToken>(ArcDockLayout.StyleKey, ArcDockLayout.GenerateStyles);
        coordinator.RegisterComponentType<ArcDockToken>(ArcDockGroupView.StyleKey, ArcDockGroupView.GenerateStyles);
        coordinator.RegisterComponentType<ArcDockToken>(ArcDockPane.StyleKey, ArcDockPane.GenerateStyles);
        coordinator.RegisterComponentType<ArcDockToken>(ArcDockTab.StyleKey, ArcDockTab.GenerateStyles);
        coordinator.RegisterComponentType<ArcDockToken>(ArcDockAutoHide.StyleKey, ArcDockAutoHide.GenerateStyles);
        coordinator.RegisterComponentType<ArcDockToken>(ArcDockPaneSwitcher.StyleKey, ArcDockPaneSwitcher.GenerateStyles);

        // Workflow Canvas (3)
        coordinator.RegisterComponentType<ArcWorkflowToken>(ArcWorkflowCanvas.StyleKey, ArcWorkflowCanvas.GenerateStyles);
        coordinator.RegisterComponentType<ArcWorkflowToken>(ArcWorkflowMinimap.StyleKey, ArcWorkflowMinimap.GenerateStyles);
        coordinator.RegisterComponentType<ArcWorkflowToken>(ArcWorkflowZoomControls.StyleKey, ArcWorkflowZoomControls.GenerateStyles);

        // Office Ribbon (6)
        coordinator.RegisterComponentType<ArcRibbonToken>(ArcRibbon.StyleKey, ArcRibbon.GenerateStyles);
        coordinator.RegisterComponentType<ArcRibbonToken>(ArcRibbonTab.StyleKey, ArcRibbonTab.GenerateStyles);
        coordinator.RegisterComponentType<ArcRibbonToken>(ArcRibbonGroup.StyleKey, ArcRibbonGroup.GenerateStyles);
        coordinator.RegisterComponentType<ArcRibbonToken>(ArcRibbonButton.StyleKey, ArcRibbonButton.GenerateStyles);
        coordinator.RegisterComponentType<ArcRibbonToken>(ArcRibbonSeparator.StyleKey, ArcRibbonSeparator.GenerateStyles);
        coordinator.RegisterComponentType<ArcRibbonToken>(ArcQuickAccessToolBar.StyleKey, ArcQuickAccessToolBar.GenerateStyles);
    }

    /// <summary>Registers all 15 scoped stylesheets into <paramref name="arena"/> for <paramref name="theme"/>.</summary>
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

        var dockToken = ArcDockToken.FromGlobal(in global);
        var workflowToken = ArcWorkflowToken.FromGlobal(in global);
        var ribbonToken = ArcRibbonToken.FromGlobal(in global);

        // IDE Docking (6)
        RegisterSheet(arena, in theme, cache, ArcDockLayout.StyleKey, in dockToken, patchHash, ArcDockLayout.GenerateStyles);
        RegisterSheet(arena, in theme, cache, ArcDockGroupView.StyleKey, in dockToken, patchHash, ArcDockGroupView.GenerateStyles);
        RegisterSheet(arena, in theme, cache, ArcDockPane.StyleKey, in dockToken, patchHash, ArcDockPane.GenerateStyles);
        RegisterSheet(arena, in theme, cache, ArcDockTab.StyleKey, in dockToken, patchHash, ArcDockTab.GenerateStyles);
        RegisterSheet(arena, in theme, cache, ArcDockAutoHide.StyleKey, in dockToken, patchHash, ArcDockAutoHide.GenerateStyles);
        RegisterSheet(arena, in theme, cache, ArcDockPaneSwitcher.StyleKey, in dockToken, patchHash, ArcDockPaneSwitcher.GenerateStyles);

        // Workflow Canvas (3)
        RegisterSheet(arena, in theme, cache, ArcWorkflowCanvas.StyleKey, in workflowToken, patchHash, ArcWorkflowCanvas.GenerateStyles);
        RegisterSheet(arena, in theme, cache, ArcWorkflowMinimap.StyleKey, in workflowToken, patchHash, ArcWorkflowMinimap.GenerateStyles);
        RegisterSheet(arena, in theme, cache, ArcWorkflowZoomControls.StyleKey, in workflowToken, patchHash, ArcWorkflowZoomControls.GenerateStyles);

        // Office Ribbon (6)
        RegisterSheet(arena, in theme, cache, ArcRibbon.StyleKey, in ribbonToken, patchHash, ArcRibbon.GenerateStyles);
        RegisterSheet(arena, in theme, cache, ArcRibbonTab.StyleKey, in ribbonToken, patchHash, ArcRibbonTab.GenerateStyles);
        RegisterSheet(arena, in theme, cache, ArcRibbonGroup.StyleKey, in ribbonToken, patchHash, ArcRibbonGroup.GenerateStyles);
        RegisterSheet(arena, in theme, cache, ArcRibbonButton.StyleKey, in ribbonToken, patchHash, ArcRibbonButton.GenerateStyles);
        RegisterSheet(arena, in theme, cache, ArcRibbonSeparator.StyleKey, in ribbonToken, patchHash, ArcRibbonSeparator.GenerateStyles);
        RegisterSheet(arena, in theme, cache, ArcQuickAccessToolBar.StyleKey, in ribbonToken, patchHash, ArcQuickAccessToolBar.GenerateStyles);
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
