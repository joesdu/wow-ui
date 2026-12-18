using WowUI.Core;
using WowUI.Style;

namespace WowUI.ArcDesign;

/// <summary>
/// Component Design Token for the Arc Design AI &amp; Agent UI suite (22 components),
/// derived deterministically from <see cref="ArcGlobalToken"/> with reasoning surface tinting,
/// tool-call accents, citation chip surfaces, PII redaction colors, context-window segment series,
/// AntD-calibrated crisp corners, and Compact density support.
/// </summary>
[DesignToken]
public readonly record struct ArcAiToken(
    AliasToken Alias,
    [DesignTokenIgnore] ArcGlobalToken Global,
    ColorRgba SurfaceBg,
    ColorRgba SurfaceRaisedBg,
    ColorRgba SurfaceMutedBg,
    ColorRgba ReasoningSurfaceBg,
    ColorRgba ReasoningBorderColor,
    ColorRgba ToolCallSurfaceBg,
    ColorRgba ToolCallAccent,
    ColorRgba ToolCallAccentSubtle,
    ColorRgba CodeSurfaceBg,
    ColorRgba CitationChipBg,
    ColorRgba CitationChipBorder,
    ColorRgba CitationChipText,
    ColorRgba PiiMaskBg,
    ColorRgba PiiMaskText,
    ColorRgba PiiRevealBg,
    ColorRgba PiiRevealText,
    ColorRgba PaletteScrimBg,
    ColorRgba SegmentSystem,
    ColorRgba SegmentHistory,
    ColorRgba SegmentTools,
    ColorRgba SegmentResponse,
    ColorRgba SegmentTrack,
    ColorRgba Foreground,
    ColorRgba TextSecondary,
    ColorRgba TextMuted,
    ColorRgba BorderColor,
    ColorRgba BorderSubtleColor,
    ColorRgba BorderStrongColor,
    ColorRgba AccentColor,
    ColorRgba AccentStrongColor,
    ColorRgba AccentSubtleColor,
    ColorRgba AccentForegroundColor,
    ColorRgba SuccessColor,
    ColorRgba SuccessSubtleColor,
    ColorRgba WarningColor,
    ColorRgba WarningSubtleColor,
    ColorRgba DangerColor,
    ColorRgba DangerSubtleColor,
    ColorRgba InfoColor,
    ColorRgba InfoSubtleColor,
    BoxShadowToken ShadowResting,
    BoxShadowToken ShadowRaised,
    BoxShadowToken ShadowFloating,
    float RadiusXS,
    float RadiusSM,
    float RadiusControl,
    float RadiusPanel,
    float RadiusSurface,
    float RadiusPill,
    float CardPadding,
    float CompactPadding,
    float GapSM,
    float GapMD,
    float ControlHeightSM,
    float ControlHeightMD,
    float EdgeWidth) : IComponentToken<ArcAiToken>
{
    static ArcAiToken IComponentToken<ArcAiToken>.FromAlias(in AliasToken alias)
        => FromAlias(in alias, default);

    /// <summary>Derives <see cref="ArcAiToken"/> defaults from <paramref name="alias"/> and applies optional <paramref name="patch"/> overrides.</summary>
    public static ArcAiToken FromAlias(in AliasToken alias, in ArcAiTokenPatch patch = default)
    {
        var global = ArcGlobalToken.FromAlias(in alias);
        return FromGlobal(in global, in patch);
    }

    /// <summary>Derives <see cref="ArcAiToken"/> directly from a resolved <see cref="ArcGlobalToken"/>.</summary>
    public static ArcAiToken FromGlobal(in ArcGlobalToken global, in ArcAiTokenPatch patch = default)
    {
        var reasoningBg = ArcOklch.MixOklab(global.SurfaceMuted, global.Info, global.IsDark ? 0.10 : 0.05);
        var reasoningBorder = ArcOklch.MixOklab(global.Border, global.Info, global.IsDark ? 0.30 : 0.22);
        var toolAccent = global.Info;
        var toolAccentSubtle = ArcOklch.WithAlpha(toolAccent, global.IsDark ? 0.18 : 0.11);
        var toolSurface = ArcOklch.MixOklab(global.Surface, global.SurfaceMuted, global.IsDark ? 0.45 : 0.35);
        var codeSurface = global.IsDark ? global.Background : global.SurfaceMuted;
        var citationBorder = ArcOklch.WithAlpha(global.Accent, global.IsDark ? 0.38 : 0.26);

        var defaults = new ArcAiToken(
            Alias: global.Alias,
            Global: global,
            SurfaceBg: global.Surface,
            SurfaceRaisedBg: global.SurfaceRaised,
            SurfaceMutedBg: global.SurfaceMuted,
            ReasoningSurfaceBg: reasoningBg,
            ReasoningBorderColor: reasoningBorder,
            ToolCallSurfaceBg: toolSurface,
            ToolCallAccent: toolAccent,
            ToolCallAccentSubtle: toolAccentSubtle,
            CodeSurfaceBg: codeSurface,
            CitationChipBg: global.AccentSubtle,
            CitationChipBorder: citationBorder,
            CitationChipText: global.Accent,
            PiiMaskBg: global.WarningSubtle,
            PiiMaskText: global.Warning,
            PiiRevealBg: global.DangerSubtle,
            PiiRevealText: global.Danger,
            PaletteScrimBg: global.Scrim,
            SegmentSystem: global.Series1,
            SegmentHistory: global.Series2,
            SegmentTools: global.Series3,
            SegmentResponse: global.Series4,
            SegmentTrack: global.ControlTrack,
            Foreground: global.Foreground,
            TextSecondary: global.TextSecondary,
            TextMuted: global.TextMuted,
            BorderColor: global.Border,
            BorderSubtleColor: global.BorderSubtle,
            BorderStrongColor: global.BorderStrong,
            AccentColor: global.Accent,
            AccentStrongColor: global.AccentStrong,
            AccentSubtleColor: global.AccentSubtle,
            AccentForegroundColor: global.AccentForeground,
            SuccessColor: global.Success,
            SuccessSubtleColor: global.SuccessSubtle,
            WarningColor: global.Warning,
            WarningSubtleColor: global.WarningSubtle,
            DangerColor: global.Danger,
            DangerSubtleColor: global.DangerSubtle,
            InfoColor: global.Info,
            InfoSubtleColor: global.InfoSubtle,
            ShadowResting: global.ShadowResting,
            ShadowRaised: global.ShadowRaised,
            ShadowFloating: global.ShadowFloating,
            RadiusXS: global.RadiusXS,
            RadiusSM: global.RadiusSM,
            RadiusControl: global.RadiusControl,
            RadiusPanel: global.RadiusPanel,
            RadiusSurface: global.RadiusSurface,
            RadiusPill: global.RadiusPill,
            CardPadding: global.CardPadding,
            CompactPadding: global.Space3,
            GapSM: global.Space2,
            GapMD: global.Space3,
            ControlHeightSM: global.ControlSizeSM,
            ControlHeightMD: global.ControlSizeMD,
            EdgeWidth: global.EdgeWidth);

        return patch.HasAnyOverride ? patch.ApplyTo(in defaults) : defaults;
    }

    /// <summary>Resolves <see cref="ArcAiToken"/> and global override patch hash from <paramref name="theme"/> and optional <paramref name="config"/>.</summary>
    public static ArcAiToken FromTheme(in ResolvedTheme theme, ArcConfigProvider? config, out uint patchHash)
    {
        var alias = theme.Alias;
        var patch = config?.GlobalTokenOverride ?? default;
        patchHash = patch.GetHash();
        var global = ArcGlobalToken.FromAlias(in alias, in patch);
        return FromGlobal(in global);
    }
}

/// <summary>
/// Zero-reflection theme registry covering Wave 2 Batch E of <see cref="WowUI.ArcDesign"/>:
/// Special.Ai (AI &amp; Agent UI Suite) — 22 flagship C+D components.
/// </summary>
internal static class ArcAiThemeRegistry
{
    /// <summary>Registers all 22 AI &amp; Agent component stylesheet factories with <paramref name="coordinator"/>.</summary>
    public static void RegisterComponents(ThemeSwitchCoordinator coordinator)
    {
        ArgumentNullException.ThrowIfNull(coordinator);

        coordinator.RegisterComponentType<ArcAiToken>(ArcAiCommandPalette.StyleKey, ArcAiCommandPalette.GenerateStyles);
        coordinator.RegisterComponentType<ArcAiToken>(ArcAgentPlan.StyleKey, ArcAgentPlan.GenerateStyles);
        coordinator.RegisterComponentType<ArcAiToken>(ArcAgentStatus.StyleKey, ArcAgentStatus.GenerateStyles);
        coordinator.RegisterComponentType<ArcAiToken>(ArcAgentTimeline.StyleKey, ArcAgentTimeline.GenerateStyles);
        coordinator.RegisterComponentType<ArcAiToken>(ArcAgentHandoff.StyleKey, ArcAgentHandoff.GenerateStyles);
        coordinator.RegisterComponentType<ArcAiToken>(ArcReasoningBlock.StyleKey, ArcReasoningBlock.GenerateStyles);
        coordinator.RegisterComponentType<ArcAiToken>(ArcToolCall.StyleKey, ArcToolCall.GenerateStyles);
        coordinator.RegisterComponentType<ArcAiToken>(ArcContextWindow.StyleKey, ArcContextWindow.GenerateStyles);
        coordinator.RegisterComponentType<ArcAiToken>(ArcModelCard.StyleKey, ArcModelCard.GenerateStyles);
        coordinator.RegisterComponentType<ArcAiToken>(ArcSourceCards.StyleKey, ArcSourceCards.GenerateStyles);
        coordinator.RegisterComponentType<ArcAiToken>(ArcStarterPrompts.StyleKey, ArcStarterPrompts.GenerateStyles);
        coordinator.RegisterComponentType<ArcAiToken>(ArcResponseFeedback.StyleKey, ArcResponseFeedback.GenerateStyles);
        coordinator.RegisterComponentType<ArcAiToken>(ArcGenerationStats.StyleKey, ArcGenerationStats.GenerateStyles);
        coordinator.RegisterComponentType<ArcAiToken>(ArcLlmCostCalculator.StyleKey, ArcLlmCostCalculator.GenerateStyles);
        coordinator.RegisterComponentType<ArcAiToken>(ArcPromptCache.StyleKey, ArcPromptCache.GenerateStyles);
        coordinator.RegisterComponentType<ArcAiToken>(ArcPiiRedaction.StyleKey, ArcPiiRedaction.GenerateStyles);
        coordinator.RegisterComponentType<ArcAiToken>(ArcProviderKeys.StyleKey, ArcProviderKeys.GenerateStyles);
        coordinator.RegisterComponentType<ArcAiToken>(ArcProviderStatus.StyleKey, ArcProviderStatus.GenerateStyles);
        coordinator.RegisterComponentType<ArcAiToken>(ArcMeetingSummary.StyleKey, ArcMeetingSummary.GenerateStyles);
        coordinator.RegisterComponentType<ArcAiToken>(ArcToneTuner.StyleKey, ArcToneTuner.GenerateStyles);
        coordinator.RegisterComponentType<ArcAiToken>(ArcAiWorkflow.StyleKey, ArcAiWorkflow.GenerateStyles);
        coordinator.RegisterComponentType<ArcAiToken>(ArcDictationButton.StyleKey, ArcDictationButton.GenerateStyles);
    }

    /// <summary>Registers all 22 AI &amp; Agent scoped stylesheets into <paramref name="arena"/> for <paramref name="theme"/>.</summary>
    public static void RegisterSheets(
        NodeArena arena,
        in ResolvedTheme theme,
        StyleSheetCache cache,
        ArcConfigProvider? config = null)
    {
        ArgumentNullException.ThrowIfNull(arena);
        ArgumentNullException.ThrowIfNull(cache);

        var token = ArcAiToken.FromTheme(in theme, config, out var patchHash);

        RegisterSheet(arena, in theme, cache, ArcAiCommandPalette.StyleKey, in token, patchHash, ArcAiCommandPalette.GenerateStyles);
        RegisterSheet(arena, in theme, cache, ArcAgentPlan.StyleKey, in token, patchHash, ArcAgentPlan.GenerateStyles);
        RegisterSheet(arena, in theme, cache, ArcAgentStatus.StyleKey, in token, patchHash, ArcAgentStatus.GenerateStyles);
        RegisterSheet(arena, in theme, cache, ArcAgentTimeline.StyleKey, in token, patchHash, ArcAgentTimeline.GenerateStyles);
        RegisterSheet(arena, in theme, cache, ArcAgentHandoff.StyleKey, in token, patchHash, ArcAgentHandoff.GenerateStyles);
        RegisterSheet(arena, in theme, cache, ArcReasoningBlock.StyleKey, in token, patchHash, ArcReasoningBlock.GenerateStyles);
        RegisterSheet(arena, in theme, cache, ArcToolCall.StyleKey, in token, patchHash, ArcToolCall.GenerateStyles);
        RegisterSheet(arena, in theme, cache, ArcContextWindow.StyleKey, in token, patchHash, ArcContextWindow.GenerateStyles);
        RegisterSheet(arena, in theme, cache, ArcModelCard.StyleKey, in token, patchHash, ArcModelCard.GenerateStyles);
        RegisterSheet(arena, in theme, cache, ArcSourceCards.StyleKey, in token, patchHash, ArcSourceCards.GenerateStyles);
        RegisterSheet(arena, in theme, cache, ArcStarterPrompts.StyleKey, in token, patchHash, ArcStarterPrompts.GenerateStyles);
        RegisterSheet(arena, in theme, cache, ArcResponseFeedback.StyleKey, in token, patchHash, ArcResponseFeedback.GenerateStyles);
        RegisterSheet(arena, in theme, cache, ArcGenerationStats.StyleKey, in token, patchHash, ArcGenerationStats.GenerateStyles);
        RegisterSheet(arena, in theme, cache, ArcLlmCostCalculator.StyleKey, in token, patchHash, ArcLlmCostCalculator.GenerateStyles);
        RegisterSheet(arena, in theme, cache, ArcPromptCache.StyleKey, in token, patchHash, ArcPromptCache.GenerateStyles);
        RegisterSheet(arena, in theme, cache, ArcPiiRedaction.StyleKey, in token, patchHash, ArcPiiRedaction.GenerateStyles);
        RegisterSheet(arena, in theme, cache, ArcProviderKeys.StyleKey, in token, patchHash, ArcProviderKeys.GenerateStyles);
        RegisterSheet(arena, in theme, cache, ArcProviderStatus.StyleKey, in token, patchHash, ArcProviderStatus.GenerateStyles);
        RegisterSheet(arena, in theme, cache, ArcMeetingSummary.StyleKey, in token, patchHash, ArcMeetingSummary.GenerateStyles);
        RegisterSheet(arena, in theme, cache, ArcToneTuner.StyleKey, in token, patchHash, ArcToneTuner.GenerateStyles);
        RegisterSheet(arena, in theme, cache, ArcAiWorkflow.StyleKey, in token, patchHash, ArcAiWorkflow.GenerateStyles);
        RegisterSheet(arena, in theme, cache, ArcDictationButton.StyleKey, in token, patchHash, ArcDictationButton.GenerateStyles);
    }

    private static void RegisterSheet(
        NodeArena arena,
        in ResolvedTheme theme,
        StyleSheetCache cache,
        ComponentStyleKey key,
        in ArcAiToken token,
        uint patchHash,
        TokenStyleFactory<ArcAiToken> factory)
    {
        var handle = cache.GetOrCreate(in theme, key, in token, patchHash, factory);
        if (cache.TryGetSheet(handle, out var sheet) && sheet is not null)
        {
            StyleResolver.RegisterScopedStyleSheet(arena, sheet);
        }
    }
}
