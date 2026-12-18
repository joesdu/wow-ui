using WowUI.Core;
using WowUI.Style;

namespace WowUI.ArcDesign;

/// <summary>
/// Component Design Token for Arc Design Charts (14) and Illustrations (4),
/// deterministically derived from <see cref="ArcGlobalToken"/> with zero reflection.
/// Preserves OKLCH 8-preset series palettes, AntD-calibrated crisp radii, and Compact density mode.
/// </summary>
[DesignToken]
public readonly record struct ArcChartToken(
    AliasToken Alias,
    bool IsDark,
    bool IsCompact,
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
    ColorRgba Accent,
    ColorRgba AccentStrong,
    ColorRgba AccentSubtle,
    ColorRgba AccentForeground,
    ColorRgba GridLine,
    ColorRgba AxisLine,
    ColorRgba Track,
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
    BoxShadowToken ShadowResting,
    BoxShadowToken ShadowRaised,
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
    float CardPadding,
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
    float ControlSizeSM,
    float SeriesStrokeWidth,
    float MarkerRadius) : IComponentToken<ArcChartToken>
{
    static ArcChartToken IComponentToken<ArcChartToken>.FromAlias(in AliasToken alias)
        => FromAlias(in alias);

    /// <summary>Derives an <see cref="ArcChartToken"/> from <paramref name="alias"/> and optional <paramref name="globalPatch"/>.</summary>
    public static ArcChartToken FromAlias(in AliasToken alias, in ArcGlobalTokenPatch globalPatch = default)
    {
        var global = ArcGlobalToken.FromAlias(in alias, in globalPatch);
        return FromGlobal(in global);
    }

    /// <summary>Derives an <see cref="ArcChartToken"/> directly from a resolved <see cref="ArcGlobalToken"/>.</summary>
    public static ArcChartToken FromGlobal(in ArcGlobalToken global) => new(
        Alias: global.Alias,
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
        GridLine: ArcOklch.WithAlpha(global.BorderStrong, global.IsDark ? 0.36 : 0.45),
        AxisLine: global.BorderStrong,
        Track: global.ControlTrack,
        Success: global.Success,
        Warning: global.Warning,
        Danger: global.Danger,
        Info: global.Info,
        SuccessSubtle: global.SuccessSubtle,
        WarningSubtle: global.WarningSubtle,
        DangerSubtle: global.DangerSubtle,
        InfoSubtle: global.InfoSubtle,
        Series1: global.Series1,
        Series2: global.Series2,
        Series3: global.Series3,
        Series4: global.Series4,
        ShadowResting: global.ShadowResting,
        ShadowRaised: global.ShadowRaised,
        EdgeWidth: global.EdgeWidth,
        RadiusXS: global.RadiusXS,
        RadiusSM: global.RadiusSM,
        RadiusControl: global.RadiusControl,
        RadiusPanel: global.RadiusPanel,
        RadiusSurface: global.RadiusSurface,
        RadiusPill: global.RadiusPill,
        Space1: global.Space1,
        Space2: global.Space2,
        Space3: global.Space3,
        Space4: global.Space4,
        CardPadding: global.CardPadding,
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
        ControlSizeSM: global.ControlSizeSM,
        SeriesStrokeWidth: global.IsCompact ? 1.75f : 2.25f,
        MarkerRadius: global.IsCompact ? 3f : 3.75f);

    /// <summary>Resolves <see cref="ArcChartToken"/> and cache hash from <paramref name="theme"/> and optional <paramref name="config"/>.</summary>
    public static ArcChartToken FromTheme(in ResolvedTheme theme, ArcConfigProvider? config, out uint patchHash)
    {
        var alias = theme.Alias;
        var patch = config?.GlobalTokenOverride ?? default;
        patchHash = patch.GetHash();
        return FromAlias(in alias, in patch);
    }

    /// <summary>Returns a harmonious OKLCH series color for zero-based <paramref name="index"/>.</summary>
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
/// Zero-reflection theme registry for Batch 8: Arc Design Charts (14) and Illustrations (4).
/// </summary>
internal static class ArcChartsIllustrationsThemeRegistry
{
    public static void RegisterComponents(ThemeSwitchCoordinator coordinator)
    {
        ArgumentNullException.ThrowIfNull(coordinator);

        // Charts (14)
        coordinator.RegisterComponentType<ArcChartToken>(ArcBarChart.StyleKey, ArcBarChart.GenerateStyles);
        coordinator.RegisterComponentType<ArcChartToken>(ArcLineChart.StyleKey, ArcLineChart.GenerateStyles);
        coordinator.RegisterComponentType<ArcChartToken>(ArcDonutChart.StyleKey, ArcDonutChart.GenerateStyles);
        coordinator.RegisterComponentType<ArcChartToken>(ArcGauge.StyleKey, ArcGauge.GenerateStyles);
        coordinator.RegisterComponentType<ArcChartToken>(ArcSparkline.StyleKey, ArcSparkline.GenerateStyles);
        coordinator.RegisterComponentType<ArcChartToken>(ArcActivityHeatmap.StyleKey, ArcActivityHeatmap.GenerateStyles);
        coordinator.RegisterComponentType<ArcChartToken>(ArcAnimatedCounter.StyleKey, ArcAnimatedCounter.GenerateStyles);
        coordinator.RegisterComponentType<ArcChartToken>(ArcBrushChart.StyleKey, ArcBrushChart.GenerateStyles);
        coordinator.RegisterComponentType<ArcChartToken>(ArcRidgeline.StyleKey, ArcRidgeline.GenerateStyles);
        coordinator.RegisterComponentType<ArcChartToken>(ArcSlopeChart.StyleKey, ArcSlopeChart.GenerateStyles);
        coordinator.RegisterComponentType<ArcChartToken>(ArcSplitBar.StyleKey, ArcSplitBar.GenerateStyles);
        coordinator.RegisterComponentType<ArcChartToken>(ArcStreamgraph.StyleKey, ArcStreamgraph.GenerateStyles);
        coordinator.RegisterComponentType<ArcChartToken>(ArcTreemap.StyleKey, ArcTreemap.GenerateStyles);
        coordinator.RegisterComponentType<ArcChartToken>(ArcWaffleChart.StyleKey, ArcWaffleChart.GenerateStyles);

        // Illustrations (4)
        coordinator.RegisterComponentType<ArcChartToken>(ArcDataFlow.StyleKey, ArcDataFlow.GenerateStyles);
        coordinator.RegisterComponentType<ArcChartToken>(ArcMultiRegionFailover.StyleKey, ArcMultiRegionFailover.GenerateStyles);
        coordinator.RegisterComponentType<ArcChartToken>(ArcPaymentFlow.StyleKey, ArcPaymentFlow.GenerateStyles);
        coordinator.RegisterComponentType<ArcChartToken>(ArcVectorSearch.StyleKey, ArcVectorSearch.GenerateStyles);
    }

    public static void RegisterSheets(
        NodeArena arena,
        in ResolvedTheme theme,
        StyleSheetCache cache,
        ArcConfigProvider? config = null)
    {
        ArgumentNullException.ThrowIfNull(arena);
        ArgumentNullException.ThrowIfNull(cache);

        var token = ArcChartToken.FromTheme(in theme, config, out var patchHash);

        // Charts (14)
        RegisterChartSheet(arena, in theme, cache, ArcBarChart.StyleKey, in token, patchHash, ArcBarChart.GenerateStyles);
        RegisterChartSheet(arena, in theme, cache, ArcLineChart.StyleKey, in token, patchHash, ArcLineChart.GenerateStyles);
        RegisterChartSheet(arena, in theme, cache, ArcDonutChart.StyleKey, in token, patchHash, ArcDonutChart.GenerateStyles);
        RegisterChartSheet(arena, in theme, cache, ArcGauge.StyleKey, in token, patchHash, ArcGauge.GenerateStyles);
        RegisterChartSheet(arena, in theme, cache, ArcSparkline.StyleKey, in token, patchHash, ArcSparkline.GenerateStyles);
        RegisterChartSheet(arena, in theme, cache, ArcActivityHeatmap.StyleKey, in token, patchHash, ArcActivityHeatmap.GenerateStyles);
        RegisterChartSheet(arena, in theme, cache, ArcAnimatedCounter.StyleKey, in token, patchHash, ArcAnimatedCounter.GenerateStyles);
        RegisterChartSheet(arena, in theme, cache, ArcBrushChart.StyleKey, in token, patchHash, ArcBrushChart.GenerateStyles);
        RegisterChartSheet(arena, in theme, cache, ArcRidgeline.StyleKey, in token, patchHash, ArcRidgeline.GenerateStyles);
        RegisterChartSheet(arena, in theme, cache, ArcSlopeChart.StyleKey, in token, patchHash, ArcSlopeChart.GenerateStyles);
        RegisterChartSheet(arena, in theme, cache, ArcSplitBar.StyleKey, in token, patchHash, ArcSplitBar.GenerateStyles);
        RegisterChartSheet(arena, in theme, cache, ArcStreamgraph.StyleKey, in token, patchHash, ArcStreamgraph.GenerateStyles);
        RegisterChartSheet(arena, in theme, cache, ArcTreemap.StyleKey, in token, patchHash, ArcTreemap.GenerateStyles);
        RegisterChartSheet(arena, in theme, cache, ArcWaffleChart.StyleKey, in token, patchHash, ArcWaffleChart.GenerateStyles);

        // Illustrations (4)
        RegisterChartSheet(arena, in theme, cache, ArcDataFlow.StyleKey, in token, patchHash, ArcDataFlow.GenerateStyles);
        RegisterChartSheet(arena, in theme, cache, ArcMultiRegionFailover.StyleKey, in token, patchHash, ArcMultiRegionFailover.GenerateStyles);
        RegisterChartSheet(arena, in theme, cache, ArcPaymentFlow.StyleKey, in token, patchHash, ArcPaymentFlow.GenerateStyles);
        RegisterChartSheet(arena, in theme, cache, ArcVectorSearch.StyleKey, in token, patchHash, ArcVectorSearch.GenerateStyles);
    }

    private static void RegisterChartSheet(
        NodeArena arena,
        in ResolvedTheme theme,
        StyleSheetCache cache,
        ComponentStyleKey key,
        in ArcChartToken token,
        uint patchHash,
        TokenStyleFactory<ArcChartToken> factory)
    {
        var handle = cache.GetOrCreate(theme, key, in token, patchHash, factory);
        if (cache.TryGetSheet(handle, out var sheet) && sheet is not null)
        {
            StyleResolver.RegisterScopedStyleSheet(arena, sheet);
        }
    }
}
