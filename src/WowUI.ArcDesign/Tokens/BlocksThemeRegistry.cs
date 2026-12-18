using WowUI.Core;
using WowUI.Style;

namespace WowUI.ArcDesign;

/// <summary>
/// Component Design Token for Arc Design production page-level blocks and whole-screen templates (16 components),
/// deterministically derived from <see cref="ArcGlobalToken"/> with zero reflection.
/// Provides AntD-calibrated crisp radii (<c>2/4/6/8/10px</c> default, <c>2/4/4/6/8px</c> compact),
/// Compact-aware section gaps, block paddings, sidebar dimensions, and hero typography scaling.
/// </summary>
[DesignToken]
public readonly record struct ArcBlockToken(
    AliasToken Alias,
    [DesignTokenIgnore] ArcGlobalToken Global,
    bool IsDark,
    bool IsCompact,
    // Surfaces & typography colors
    ColorRgba Background,
    ColorRgba Surface,
    ColorRgba SurfaceRaised,
    ColorRgba SurfaceMuted,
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
    ColorRgba Success,
    ColorRgba SuccessSubtle,
    ColorRgba Warning,
    ColorRgba WarningSubtle,
    ColorRgba Danger,
    ColorRgba DangerSubtle,
    ColorRgba Info,
    ColorRgba InfoSubtle,
    // Shadows & edges
    BoxShadowToken ShadowResting,
    BoxShadowToken ShadowRaised,
    float EdgeWidth,
    // AntD-calibrated crisp corners
    float RadiusXS,
    float RadiusSM,
    float RadiusControl,
    float RadiusPanel,
    float RadiusSurface,
    float RadiusPill,
    // Block & screen layout metrics (Compact-tightened)
    float SectionGap,
    float SectionGapCompact,
    float BlockPadding,
    float BlockPaddingCompact,
    float CardGap,
    float CardGapCompact,
    float SidebarWidth,
    float SidebarCollapsedWidth,
    float HeaderHeight,
    float HeaderHeightCompact,
    float HeroPaddingY,
    float HeroPaddingX,
    float HeroHeadlineSize,
    float HeroSubtitleSize,
    float AuthCardMaxWidth,
    float KanbanColumnWidth,
    float PaneListWidth,
    // Typography scale
    float TypeXS,
    float TypeSM,
    float TypeBase,
    float TypeLG,
    float TypeXL,
    float Type2XL,
    float Type3XL,
    int WeightRegular,
    int WeightMedium,
    int WeightSemibold,
    float LeadingDisplay,
    float LeadingBody,
    // Spacing & control heights
    float Space1,
    float Space2,
    float Space3,
    float Space4,
    float Space5,
    float Space6,
    float ControlSizeSM,
    float ControlSizeMD,
    float ControlSizeLG) : IComponentToken<ArcBlockToken>
{
    static ArcBlockToken IComponentToken<ArcBlockToken>.FromAlias(in AliasToken alias)
        => FromAlias(in alias);

    /// <summary>Derives an <see cref="ArcBlockToken"/> from <paramref name="alias"/> and optional <paramref name="globalPatch"/>.</summary>
    public static ArcBlockToken FromAlias(in AliasToken alias, in ArcGlobalTokenPatch globalPatch = default)
    {
        var global = ArcGlobalToken.FromAlias(in alias, in globalPatch);
        return FromGlobal(in global);
    }

    /// <summary>Derives an <see cref="ArcBlockToken"/> directly from a resolved <see cref="ArcGlobalToken"/>.</summary>
    public static ArcBlockToken FromGlobal(in ArcGlobalToken global) => new(
        Alias: global.Alias,
        Global: global,
        IsDark: global.IsDark,
        IsCompact: global.IsCompact,
        Background: global.Background,
        Surface: global.Surface,
        SurfaceRaised: global.SurfaceRaised,
        SurfaceMuted: global.SurfaceMuted,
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
        Success: global.Success,
        SuccessSubtle: global.SuccessSubtle,
        Warning: global.Warning,
        WarningSubtle: global.WarningSubtle,
        Danger: global.Danger,
        DangerSubtle: global.DangerSubtle,
        Info: global.Info,
        InfoSubtle: global.InfoSubtle,
        ShadowResting: global.ShadowResting,
        ShadowRaised: global.ShadowRaised,
        EdgeWidth: global.EdgeWidth,
        RadiusXS: global.RadiusXS,
        RadiusSM: global.RadiusSM,
        RadiusControl: global.RadiusControl,
        RadiusPanel: global.RadiusPanel,
        RadiusSurface: global.RadiusSurface,
        RadiusPill: global.RadiusPill,
        SectionGap: global.IsCompact ? 14f : 20f,
        SectionGapCompact: global.IsCompact ? 10f : 12f,
        BlockPadding: global.IsCompact ? 14f : 20f,
        BlockPaddingCompact: global.IsCompact ? 10f : 12f,
        CardGap: global.IsCompact ? 10f : 16f,
        CardGapCompact: global.IsCompact ? 8f : 10f,
        SidebarWidth: global.IsCompact ? 216f : 248f,
        SidebarCollapsedWidth: global.IsCompact ? 56f : 64f,
        HeaderHeight: global.IsCompact ? 46f : 56f,
        HeaderHeightCompact: global.IsCompact ? 40f : 46f,
        HeroPaddingY: global.IsCompact ? 28f : 44f,
        HeroPaddingX: global.IsCompact ? 20f : 32f,
        HeroHeadlineSize: global.IsCompact ? 32f : 40f,
        HeroSubtitleSize: global.IsCompact ? 14f : 16f,
        AuthCardMaxWidth: global.IsCompact ? 380f : 420f,
        KanbanColumnWidth: global.IsCompact ? 240f : 276f,
        PaneListWidth: global.IsCompact ? 264f : 304f,
        TypeXS: global.TypeXS,
        TypeSM: global.TypeSM,
        TypeBase: global.TypeBase,
        TypeLG: global.TypeLG,
        TypeXL: global.TypeXL,
        Type2XL: global.Type2XL,
        Type3XL: global.Type3XL,
        WeightRegular: global.WeightRegular,
        WeightMedium: global.WeightMedium,
        WeightSemibold: global.WeightSemibold,
        LeadingDisplay: global.LeadingDisplay,
        LeadingBody: global.LeadingBody,
        Space1: global.Space1,
        Space2: global.Space2,
        Space3: global.Space3,
        Space4: global.Space4,
        Space5: global.Space5,
        Space6: global.Space6,
        ControlSizeSM: global.ControlSizeSM,
        ControlSizeMD: global.ControlSizeMD,
        ControlSizeLG: global.ControlSizeLG);

    /// <summary>Resolves <see cref="ArcBlockToken"/> and patch hash from <paramref name="theme"/> and optional <paramref name="config"/>.</summary>
    public static ArcBlockToken FromTheme(in ResolvedTheme theme, ArcConfigProvider? config, out uint patchHash)
    {
        var alias = theme.Alias;
        var patch = config?.GlobalTokenOverride ?? default;
        patchHash = patch.GetHash();
        return FromAlias(in alias, in patch);
    }
}

/// <summary>
/// Zero-reflection theme registry for Wave 2 Batch F: 16 production page-level blocks and whole-screen templates.
/// </summary>
internal static class ArcBlocksThemeRegistry
{
    /// <summary>Registers all 16 page-block and screen component types with <paramref name="coordinator"/>.</summary>
    public static void RegisterComponents(ThemeSwitchCoordinator coordinator)
    {
        ArgumentNullException.ThrowIfNull(coordinator);

        // Auth & Settings (3)
        coordinator.RegisterComponentType<ArcBlockToken>(ArcSignInBlock.StyleKey, ArcSignInBlock.GenerateStyles);
        coordinator.RegisterComponentType<ArcBlockToken>(ArcSignUpBlock.StyleKey, ArcSignUpBlock.GenerateStyles);
        coordinator.RegisterComponentType<ArcBlockToken>(ArcAccountSettingsBlock.StyleKey, ArcAccountSettingsBlock.GenerateStyles);

        // AI & Agents Screens (3)
        coordinator.RegisterComponentType<ArcBlockToken>(ArcAiChatScreen.StyleKey, ArcAiChatScreen.GenerateStyles);
        coordinator.RegisterComponentType<ArcBlockToken>(ArcAgentWorkspaceScreen.StyleKey, ArcAgentWorkspaceScreen.GenerateStyles);
        coordinator.RegisterComponentType<ArcBlockToken>(ArcModelComparisonBlock.StyleKey, ArcModelComparisonBlock.GenerateStyles);

        // Analytics & Finance (3)
        coordinator.RegisterComponentType<ArcBlockToken>(ArcAnalyticsDashboardScreen.StyleKey, ArcAnalyticsDashboardScreen.GenerateStyles);
        coordinator.RegisterComponentType<ArcBlockToken>(ArcKpiOverviewBlock.StyleKey, ArcKpiOverviewBlock.GenerateStyles);
        coordinator.RegisterComponentType<ArcBlockToken>(ArcBillingCheckoutBlock.StyleKey, ArcBillingCheckoutBlock.GenerateStyles);

        // App & Productivity (4)
        coordinator.RegisterComponentType<ArcBlockToken>(ArcAppShellBlock.StyleKey, ArcAppShellBlock.GenerateStyles);
        coordinator.RegisterComponentType<ArcBlockToken>(ArcProjectBoardScreen.StyleKey, ArcProjectBoardScreen.GenerateStyles);
        coordinator.RegisterComponentType<ArcBlockToken>(ArcInboxSupportScreen.StyleKey, ArcInboxSupportScreen.GenerateStyles);
        coordinator.RegisterComponentType<ArcBlockToken>(ArcTeamMembersBlock.StyleKey, ArcTeamMembersBlock.GenerateStyles);

        // Marketing & Commerce (3)
        coordinator.RegisterComponentType<ArcBlockToken>(ArcHeroSectionBlock.StyleKey, ArcHeroSectionBlock.GenerateStyles);
        coordinator.RegisterComponentType<ArcBlockToken>(ArcPricingTableBlock.StyleKey, ArcPricingTableBlock.GenerateStyles);
        coordinator.RegisterComponentType<ArcBlockToken>(ArcPageHeaderBlock.StyleKey, ArcPageHeaderBlock.GenerateStyles);
    }

    /// <summary>Registers all 16 page-block and screen scoped stylesheets into <paramref name="arena"/> for <paramref name="theme"/>.</summary>
    public static void RegisterSheets(
        NodeArena arena,
        in ResolvedTheme theme,
        StyleSheetCache cache,
        ArcConfigProvider? config = null)
    {
        ArgumentNullException.ThrowIfNull(arena);
        ArgumentNullException.ThrowIfNull(cache);

        var token = ArcBlockToken.FromTheme(in theme, config, out var patchHash);

        // Auth & Settings (3)
        RegisterBlockSheet(arena, in theme, cache, ArcSignInBlock.StyleKey, in token, patchHash, ArcSignInBlock.GenerateStyles);
        RegisterBlockSheet(arena, in theme, cache, ArcSignUpBlock.StyleKey, in token, patchHash, ArcSignUpBlock.GenerateStyles);
        RegisterBlockSheet(arena, in theme, cache, ArcAccountSettingsBlock.StyleKey, in token, patchHash, ArcAccountSettingsBlock.GenerateStyles);

        // AI & Agents Screens (3)
        RegisterBlockSheet(arena, in theme, cache, ArcAiChatScreen.StyleKey, in token, patchHash, ArcAiChatScreen.GenerateStyles);
        RegisterBlockSheet(arena, in theme, cache, ArcAgentWorkspaceScreen.StyleKey, in token, patchHash, ArcAgentWorkspaceScreen.GenerateStyles);
        RegisterBlockSheet(arena, in theme, cache, ArcModelComparisonBlock.StyleKey, in token, patchHash, ArcModelComparisonBlock.GenerateStyles);

        // Analytics & Finance (3)
        RegisterBlockSheet(arena, in theme, cache, ArcAnalyticsDashboardScreen.StyleKey, in token, patchHash, ArcAnalyticsDashboardScreen.GenerateStyles);
        RegisterBlockSheet(arena, in theme, cache, ArcKpiOverviewBlock.StyleKey, in token, patchHash, ArcKpiOverviewBlock.GenerateStyles);
        RegisterBlockSheet(arena, in theme, cache, ArcBillingCheckoutBlock.StyleKey, in token, patchHash, ArcBillingCheckoutBlock.GenerateStyles);

        // App & Productivity (4)
        RegisterBlockSheet(arena, in theme, cache, ArcAppShellBlock.StyleKey, in token, patchHash, ArcAppShellBlock.GenerateStyles);
        RegisterBlockSheet(arena, in theme, cache, ArcProjectBoardScreen.StyleKey, in token, patchHash, ArcProjectBoardScreen.GenerateStyles);
        RegisterBlockSheet(arena, in theme, cache, ArcInboxSupportScreen.StyleKey, in token, patchHash, ArcInboxSupportScreen.GenerateStyles);
        RegisterBlockSheet(arena, in theme, cache, ArcTeamMembersBlock.StyleKey, in token, patchHash, ArcTeamMembersBlock.GenerateStyles);

        // Marketing & Commerce (3)
        RegisterBlockSheet(arena, in theme, cache, ArcHeroSectionBlock.StyleKey, in token, patchHash, ArcHeroSectionBlock.GenerateStyles);
        RegisterBlockSheet(arena, in theme, cache, ArcPricingTableBlock.StyleKey, in token, patchHash, ArcPricingTableBlock.GenerateStyles);
        RegisterBlockSheet(arena, in theme, cache, ArcPageHeaderBlock.StyleKey, in token, patchHash, ArcPageHeaderBlock.GenerateStyles);
    }

    private static void RegisterBlockSheet(
        NodeArena arena,
        in ResolvedTheme theme,
        StyleSheetCache cache,
        ComponentStyleKey key,
        in ArcBlockToken token,
        uint patchHash,
        TokenStyleFactory<ArcBlockToken> factory)
    {
        var handle = cache.GetOrCreate(theme, key, in token, patchHash, factory);
        if (cache.TryGetSheet(handle, out var sheet) && sheet is not null)
        {
            StyleResolver.RegisterScopedStyleSheet(arena, sheet);
        }
    }
}
