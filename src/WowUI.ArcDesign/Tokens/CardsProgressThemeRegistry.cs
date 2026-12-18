using WowUI.Core;
using WowUI.Style;

namespace WowUI.ArcDesign;

/// <summary>
/// Component Design Token for Arc Design card and KPI surface components
/// (<see cref="ArcCard"/>, <see cref="ArcEmptyState"/>, <see cref="ArcMetricCard"/>, and <see cref="ArcMetricTicker"/>),
/// derived deterministically from <see cref="ArcGlobalToken"/> with AntD-calibrated crisp panel corners and Compact mode support.
/// </summary>
[DesignToken]
public readonly record struct ArcCardToken(
    AliasToken Alias,
    [DesignTokenIgnore] ArcGlobalToken Global,
    ColorRgba SurfaceBg,
    ColorRgba SurfaceRaisedBg,
    ColorRgba SurfaceMutedBg,
    ColorRgba BorderColor,
    ColorRgba BorderSubtleColor,
    ColorRgba BorderHoverColor,
    ColorRgba Foreground,
    ColorRgba SecondaryText,
    ColorRgba MutedText,
    float Padding,
    float PaddingCompact,
    float HeaderGap,
    float RadiusPanel,
    float RadiusControl,
    float EdgeWidth,
    BoxShadowToken ShadowResting,
    BoxShadowToken ShadowRaised) : IComponentToken<ArcCardToken>
{
    static ArcCardToken IComponentToken<ArcCardToken>.FromAlias(in AliasToken alias)
        => FromAlias(in alias, default);

    /// <summary>Derives <see cref="ArcCardToken"/> defaults from <paramref name="alias"/> and applies optional <paramref name="patch"/> overrides.</summary>
    public static ArcCardToken FromAlias(in AliasToken alias, in ArcCardTokenPatch patch = default)
    {
        var global = ArcGlobalToken.FromAlias(in alias);
        return FromGlobal(in global, in patch);
    }

    /// <summary>Derives <see cref="ArcCardToken"/> from an already-resolved <paramref name="global"/> token.</summary>
    public static ArcCardToken FromGlobal(in ArcGlobalToken global, in ArcCardTokenPatch patch = default)
    {
        var defaults = new ArcCardToken(
            Alias: global.Alias,
            Global: global,
            SurfaceBg: global.Surface,
            SurfaceRaisedBg: global.SurfaceRaised,
            SurfaceMutedBg: global.SurfaceMuted,
            BorderColor: global.Border,
            BorderSubtleColor: global.BorderSubtle,
            BorderHoverColor: global.BorderStrong,
            Foreground: global.Foreground,
            SecondaryText: global.TextSecondary,
            MutedText: global.TextMuted,
            Padding: global.CardPadding,
            PaddingCompact: global.Space3,
            HeaderGap: global.Space2,
            RadiusPanel: global.RadiusPanel,
            RadiusControl: global.RadiusControl,
            EdgeWidth: global.EdgeWidth,
            ShadowResting: global.ShadowResting,
            ShadowRaised: global.ShadowRaised);

        return patch.HasAnyOverride ? patch.ApplyTo(in defaults) : defaults;
    }
}

/// <summary>
/// Component Design Token for Arc Design progress, skeleton, stepper, countdown, checklist, and usage-meter components
/// (<see cref="ArcProgress"/>, <see cref="ArcProgressRing"/>, <see cref="ArcSkeleton"/>, <see cref="ArcStepper"/>,
/// <see cref="ArcCountdown"/>, <see cref="ArcOnboardingChecklist"/>, and <see cref="ArcUsageMeter"/>).
/// </summary>
[DesignToken]
public readonly record struct ArcProgressToken(
    AliasToken Alias,
    [DesignTokenIgnore] ArcGlobalToken Global,
    ColorRgba TrackBg,
    ColorRgba FillBg,
    ColorRgba SuccessBg,
    ColorRgba WarningBg,
    ColorRgba DangerBg,
    ColorRgba InfoBg,
    ColorRgba SkeletonBg,
    ColorRgba StepCompletedBg,
    ColorRgba StepActiveBorder,
    ColorRgba StepConnectorColor,
    float TrackHeightSM,
    float TrackHeightMD,
    float TrackHeightLG,
    float RadiusTrack,
    float SkeletonRadius,
    float StepNodeSize,
    float StepNodeSizeCompact) : IComponentToken<ArcProgressToken>
{
    static ArcProgressToken IComponentToken<ArcProgressToken>.FromAlias(in AliasToken alias)
        => FromAlias(in alias, default);

    /// <summary>Derives <see cref="ArcProgressToken"/> defaults from <paramref name="alias"/> and applies optional <paramref name="patch"/> overrides.</summary>
    public static ArcProgressToken FromAlias(in AliasToken alias, in ArcProgressTokenPatch patch = default)
    {
        var global = ArcGlobalToken.FromAlias(in alias);
        return FromGlobal(in global, in patch);
    }

    /// <summary>Derives <see cref="ArcProgressToken"/> from an already-resolved <paramref name="global"/> token.</summary>
    public static ArcProgressToken FromGlobal(in ArcGlobalToken global, in ArcProgressTokenPatch patch = default)
    {
        var defaults = new ArcProgressToken(
            Alias: global.Alias,
            Global: global,
            TrackBg: global.ControlTrack,
            FillBg: global.ControlFill,
            SuccessBg: global.Success,
            WarningBg: global.Warning,
            DangerBg: global.Danger,
            InfoBg: global.Info,
            SkeletonBg: global.IsDark ? global.Neutral9 : global.Neutral3,
            StepCompletedBg: global.ControlOn,
            StepActiveBorder: global.Accent,
            StepConnectorColor: global.Border,
            TrackHeightSM: global.IsCompact ? 4f : 5f,
            TrackHeightMD: global.IsCompact ? 6f : 8f,
            TrackHeightLG: global.IsCompact ? 9f : 12f,
            RadiusTrack: global.RadiusPill,
            SkeletonRadius: global.RadiusSM,
            StepNodeSize: global.IsCompact ? 22f : 28f,
            StepNodeSizeCompact: global.IsCompact ? 18f : 22f);

        return patch.HasAnyOverride ? patch.ApplyTo(in defaults) : defaults;
    }
}

/// <summary>
/// Zero-reflection theme registry for Batch 5 Arc Design components:
/// Cards (4), Avatars (4), Activity (2), Progress (7), and Gestures (3) — 20 components total.
/// </summary>
internal static class ArcCardsProgressThemeRegistry
{
    /// <summary>Registers all 20 Batch 5 component types with <paramref name="coordinator"/>.</summary>
    public static void RegisterComponents(ThemeSwitchCoordinator coordinator)
    {
        ArgumentNullException.ThrowIfNull(coordinator);

        // Cards (4)
        coordinator.RegisterComponentType<ArcCardToken>(ArcCard.StyleKey, ArcCard.GenerateStyles);
        coordinator.RegisterComponentType<ArcCardToken>(ArcEmptyState.StyleKey, ArcEmptyState.GenerateStyles);
        coordinator.RegisterComponentType<ArcCardToken>(ArcMetricCard.StyleKey, ArcMetricCard.GenerateStyles);
        coordinator.RegisterComponentType<ArcCardToken>(ArcMetricTicker.StyleKey, ArcMetricTicker.GenerateStyles);

        // Avatars (4)
        coordinator.RegisterComponentType<ArcGlobalToken>(ArcAvatar.StyleKey, ArcAvatar.GenerateStyles);
        coordinator.RegisterComponentType<ArcGlobalToken>(ArcAvatarGroup.StyleKey, ArcAvatarGroup.GenerateStyles);
        coordinator.RegisterComponentType<ArcGlobalToken>(ArcBadge.StyleKey, ArcBadge.GenerateStyles);
        coordinator.RegisterComponentType<ArcGlobalToken>(ArcPresenceStack.StyleKey, ArcPresenceStack.GenerateStyles);

        // Activity (2)
        coordinator.RegisterComponentType<ArcGlobalToken>(ArcCommentThread.StyleKey, ArcCommentThread.GenerateStyles);
        coordinator.RegisterComponentType<ArcGlobalToken>(ArcTimeline.StyleKey, ArcTimeline.GenerateStyles);

        // Progress (7)
        coordinator.RegisterComponentType<ArcProgressToken>(ArcProgress.StyleKey, ArcProgress.GenerateStyles);
        coordinator.RegisterComponentType<ArcProgressToken>(ArcProgressRing.StyleKey, ArcProgressRing.GenerateStyles);
        coordinator.RegisterComponentType<ArcProgressToken>(ArcSkeleton.StyleKey, ArcSkeleton.GenerateStyles);
        coordinator.RegisterComponentType<ArcProgressToken>(ArcStepper.StyleKey, ArcStepper.GenerateStyles);
        coordinator.RegisterComponentType<ArcProgressToken>(ArcCountdown.StyleKey, ArcCountdown.GenerateStyles);
        coordinator.RegisterComponentType<ArcProgressToken>(ArcOnboardingChecklist.StyleKey, ArcOnboardingChecklist.GenerateStyles);
        coordinator.RegisterComponentType<ArcProgressToken>(ArcUsageMeter.StyleKey, ArcUsageMeter.GenerateStyles);

        // Gestures (3)
        coordinator.RegisterComponentType<ArcGlobalToken>(ArcHoldToConfirm.StyleKey, ArcHoldToConfirm.GenerateStyles);
        coordinator.RegisterComponentType<ArcGlobalToken>(ArcReactions.StyleKey, ArcReactions.GenerateStyles);
        coordinator.RegisterComponentType<ArcGlobalToken>(ArcSwipeActions.StyleKey, ArcSwipeActions.GenerateStyles);
    }

    /// <summary>Registers all 20 Batch 5 scoped stylesheets into <paramref name="arena"/> for <paramref name="theme"/>.</summary>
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
        var cardToken = ArcCardToken.FromGlobal(in global);
        var progressToken = ArcProgressToken.FromGlobal(in global);

        // Cards (4)
        RegisterTokenSheet(arena, in theme, cache, ArcCard.StyleKey, in cardToken, patchHash, ArcCard.GenerateStyles);
        RegisterTokenSheet(arena, in theme, cache, ArcEmptyState.StyleKey, in cardToken, patchHash, ArcEmptyState.GenerateStyles);
        RegisterTokenSheet(arena, in theme, cache, ArcMetricCard.StyleKey, in cardToken, patchHash, ArcMetricCard.GenerateStyles);
        RegisterTokenSheet(arena, in theme, cache, ArcMetricTicker.StyleKey, in cardToken, patchHash, ArcMetricTicker.GenerateStyles);

        // Avatars (4)
        ArcStyleRegistryHelper.RegisterGlobal(arena, in theme, cache, ArcAvatar.StyleKey, in global, patchHash, ArcAvatar.GenerateStyles);
        ArcStyleRegistryHelper.RegisterGlobal(arena, in theme, cache, ArcAvatarGroup.StyleKey, in global, patchHash, ArcAvatarGroup.GenerateStyles);
        ArcStyleRegistryHelper.RegisterGlobal(arena, in theme, cache, ArcBadge.StyleKey, in global, patchHash, ArcBadge.GenerateStyles);
        ArcStyleRegistryHelper.RegisterGlobal(arena, in theme, cache, ArcPresenceStack.StyleKey, in global, patchHash, ArcPresenceStack.GenerateStyles);

        // Activity (2)
        ArcStyleRegistryHelper.RegisterGlobal(arena, in theme, cache, ArcCommentThread.StyleKey, in global, patchHash, ArcCommentThread.GenerateStyles);
        ArcStyleRegistryHelper.RegisterGlobal(arena, in theme, cache, ArcTimeline.StyleKey, in global, patchHash, ArcTimeline.GenerateStyles);

        // Progress (7)
        RegisterTokenSheet(arena, in theme, cache, ArcProgress.StyleKey, in progressToken, patchHash, ArcProgress.GenerateStyles);
        RegisterTokenSheet(arena, in theme, cache, ArcProgressRing.StyleKey, in progressToken, patchHash, ArcProgressRing.GenerateStyles);
        RegisterTokenSheet(arena, in theme, cache, ArcSkeleton.StyleKey, in progressToken, patchHash, ArcSkeleton.GenerateStyles);
        RegisterTokenSheet(arena, in theme, cache, ArcStepper.StyleKey, in progressToken, patchHash, ArcStepper.GenerateStyles);
        RegisterTokenSheet(arena, in theme, cache, ArcCountdown.StyleKey, in progressToken, patchHash, ArcCountdown.GenerateStyles);
        RegisterTokenSheet(arena, in theme, cache, ArcOnboardingChecklist.StyleKey, in progressToken, patchHash, ArcOnboardingChecklist.GenerateStyles);
        RegisterTokenSheet(arena, in theme, cache, ArcUsageMeter.StyleKey, in progressToken, patchHash, ArcUsageMeter.GenerateStyles);

        // Gestures (3)
        ArcStyleRegistryHelper.RegisterGlobal(arena, in theme, cache, ArcHoldToConfirm.StyleKey, in global, patchHash, ArcHoldToConfirm.GenerateStyles);
        ArcStyleRegistryHelper.RegisterGlobal(arena, in theme, cache, ArcReactions.StyleKey, in global, patchHash, ArcReactions.GenerateStyles);
        ArcStyleRegistryHelper.RegisterGlobal(arena, in theme, cache, ArcSwipeActions.StyleKey, in global, patchHash, ArcSwipeActions.GenerateStyles);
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
        var handle = cache.GetOrCreate(theme, key, in token, patchHash, factory);
        if (cache.TryGetSheet(handle, out var sheet) && sheet is not null)
        {
            StyleResolver.RegisterScopedStyleSheet(arena, sheet);
        }
    }
}
