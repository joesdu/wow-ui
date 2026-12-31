using WowUI.Core;
using WowUI.Style;

namespace WowUI.ArcDesign;

/// <summary>
/// Component-group Design Token for <see cref="ArcDataGrid"/> deterministically derived from
/// <see cref="ArcGlobalToken"/> with zero reflection. Preserves AntD-calibrated crisp corners
/// (<see cref="RadiusPanel"/> / <see cref="RadiusControl"/>), Compact-aware row &amp; header heights
/// (<c>42px</c> default / <c>32px</c> compact), and high-contrast spreadsheet selection accents.
/// </summary>
[DesignToken]
public readonly record struct ArcDataGridToken(
    AliasToken Alias,
    ColorRgba Surface,
    ColorRgba SurfaceMuted,
    ColorRgba SurfaceRaised,
    ColorRgba Foreground,
    ColorRgba TextSecondary,
    ColorRgba TextMuted,
    ColorRgba Border,
    ColorRgba BorderSubtle,
    ColorRgba BorderStrong,
    ColorRgba Accent,
    ColorRgba AccentStrong,
    ColorRgba SelectionRingColor,
    ColorRgba SelectionRangeBg,
    ColorRgba ActiveCellBg,
    ColorRgba HeaderBg,
    ColorRgba HeaderHoverBg,
    ColorRgba GroupHeaderBg,
    ColorRgba RowHoverBg,
    float EdgeWidth,
    float RadiusXS,
    float RadiusSM,
    float RadiusControl,
    float RadiusPanel,
    float RowHeight,
    float RowHeightCompact,
    float HeaderHeight,
    float GroupHeaderHeight,
    float ToolbarHeight,
    float RowNumberWidth,
    float Space1,
    float Space2,
    float Space3,
    float Space4,
    float TypeXS,
    float TypeSM,
    float TypeBase,
    int WeightRegular,
    int WeightMedium,
    int WeightSemibold,
    BoxShadowToken ShadowResting,
    ColorRgba Success = default,
    ColorRgba Warning = default,
    ColorRgba Danger = default,
    ColorRgba SuccessSubtle = default,
    ColorRgba WarningSubtle = default,
    ColorRgba DangerSubtle = default) : IComponentToken<ArcDataGridToken>
{
    static ArcDataGridToken IComponentToken<ArcDataGridToken>.FromAlias(in AliasToken alias)
        => FromAlias(in alias, default);

    /// <summary>Derives an <see cref="ArcDataGridToken"/> from <paramref name="alias"/> with optional overrides.</summary>
    public static ArcDataGridToken FromAlias(in AliasToken alias, in ArcDataGridTokenPatch patch = default)
    {
        var global = ArcGlobalToken.FromAlias(in alias);
        return FromGlobal(in global, in patch);
    }

    /// <summary>Derives an <see cref="ArcDataGridToken"/> from a resolved <see cref="ArcGlobalToken"/>.</summary>
    public static ArcDataGridToken FromGlobal(in ArcGlobalToken g, in ArcDataGridTokenPatch patch = default)
    {
        var headerBg = g.SurfaceMuted;
        var headerHoverBg = g.IsDark
            ? FastColor.Lighten(g.SurfaceMuted, 0.06f)
            : FastColor.Darken(g.SurfaceMuted, 0.04f);
        var groupHeaderBg = g.IsDark
            ? FastColor.Lighten(g.Surface, 0.04f)
            : FastColor.Darken(g.SurfaceMuted, 0.02f);
        var rowHoverBg = g.IsDark
            ? FastColor.Lighten(g.Surface, 0.04f)
            : FastColor.Darken(g.Surface, 0.02f);
        var activeCellBg = ArcOklch.WithAlpha(g.Accent, g.IsDark ? 0.22 : 0.12);

        var defaults = new ArcDataGridToken(
            Alias: g.Alias,
            Surface: g.Surface,
            SurfaceMuted: g.SurfaceMuted,
            SurfaceRaised: g.SurfaceRaised,
            Foreground: g.Foreground,
            TextSecondary: g.TextSecondary,
            TextMuted: g.TextMuted,
            Border: g.Border,
            BorderSubtle: g.BorderSubtle,
            BorderStrong: g.BorderStrong,
            Accent: g.Accent,
            AccentStrong: g.AccentStrong,
            SelectionRingColor: g.Accent,
            SelectionRangeBg: g.AccentSubtle,
            ActiveCellBg: activeCellBg,
            HeaderBg: headerBg,
            HeaderHoverBg: headerHoverBg,
            GroupHeaderBg: groupHeaderBg,
            RowHoverBg: rowHoverBg,
            EdgeWidth: g.EdgeWidth,
            RadiusXS: g.RadiusXS,
            RadiusSM: g.RadiusSM,
            RadiusControl: g.RadiusControl,
            RadiusPanel: g.RadiusPanel,
            RowHeight: g.TableRowHeight,
            RowHeightCompact: MathF.Min(32f, g.TableRowHeight),
            HeaderHeight: g.IsCompact ? 32f : 38f,
            GroupHeaderHeight: g.IsCompact ? 28f : 34f,
            ToolbarHeight: g.IsCompact ? 30f : 36f,
            RowNumberWidth: g.IsCompact ? 36f : 44f,
            Space1: g.Space1,
            Space2: g.Space2,
            Space3: g.Space3,
            Space4: g.Space4,
            TypeXS: g.TypeXS,
            TypeSM: g.TypeSM,
            TypeBase: g.TypeBase,
            WeightRegular: g.WeightRegular,
            WeightMedium: g.WeightMedium,
            WeightSemibold: g.WeightSemibold,
            ShadowResting: g.ShadowResting,
            Success: g.Success,
            Warning: g.Warning,
            Danger: g.Danger,
            SuccessSubtle: g.SuccessSubtle,
            WarningSubtle: g.WarningSubtle,
            DangerSubtle: g.DangerSubtle);

        return patch.HasAnyOverride ? patch.ApplyTo(in defaults) : defaults;
    }
}

/// <summary>
/// Zero-reflection theme registry for Wave 2 Batch A:
/// Arc Design AdvancedCharts (9 native GPU vector charts) and DataGrid (1 spreadsheet-style grid) = 10 components.
/// </summary>
internal static class ArcAdvancedChartsDataGridThemeRegistry
{
    /// <summary>Registers all 10 Wave 2 Batch A component style factories into <paramref name="coordinator"/>.</summary>
    public static void RegisterComponents(ThemeSwitchCoordinator coordinator)
    {
        ArgumentNullException.ThrowIfNull(coordinator);

        // AdvancedCharts (9)
        coordinator.RegisterComponentType<ArcChartToken>(ArcBeeswarm.StyleKey, ArcBeeswarm.GenerateStyles);
        coordinator.RegisterComponentType<ArcChartToken>(ArcChordDiagram.StyleKey, ArcChordDiagram.GenerateStyles);
        coordinator.RegisterComponentType<ArcChartToken>(ArcFunnelChart.StyleKey, ArcFunnelChart.GenerateStyles);
        coordinator.RegisterComponentType<ArcChartToken>(ArcRaceBarChart.StyleKey, ArcRaceBarChart.GenerateStyles);
        coordinator.RegisterComponentType<ArcChartToken>(ArcRadarChart.StyleKey, ArcRadarChart.GenerateStyles);
        coordinator.RegisterComponentType<ArcChartToken>(ArcRealtimeStream.StyleKey, ArcRealtimeStream.GenerateStyles);
        coordinator.RegisterComponentType<ArcChartToken>(ArcSankeyFlow.StyleKey, ArcSankeyFlow.GenerateStyles);
        coordinator.RegisterComponentType<ArcChartToken>(ArcSunburst.StyleKey, ArcSunburst.GenerateStyles);
        coordinator.RegisterComponentType<ArcChartToken>(ArcWindRoseChart.StyleKey, ArcWindRoseChart.GenerateStyles);

        // DataGrid (1)
        coordinator.RegisterComponentType<ArcDataGridToken>(ArcDataGrid.StyleKey, ArcDataGrid.GenerateStyles);
    }

    /// <summary>Registers all 10 Wave 2 Batch A scoped stylesheets into <paramref name="arena"/>.</summary>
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
        var chartToken = ArcChartToken.FromGlobal(in global);
        var gridToken = ArcDataGridToken.FromGlobal(in global);

        // AdvancedCharts (9)
        RegisterChartSheet(arena, in theme, cache, ArcBeeswarm.StyleKey, in chartToken, patchHash, ArcBeeswarm.GenerateStyles);
        RegisterChartSheet(arena, in theme, cache, ArcChordDiagram.StyleKey, in chartToken, patchHash, ArcChordDiagram.GenerateStyles);
        RegisterChartSheet(arena, in theme, cache, ArcFunnelChart.StyleKey, in chartToken, patchHash, ArcFunnelChart.GenerateStyles);
        RegisterChartSheet(arena, in theme, cache, ArcRaceBarChart.StyleKey, in chartToken, patchHash, ArcRaceBarChart.GenerateStyles);
        RegisterChartSheet(arena, in theme, cache, ArcRadarChart.StyleKey, in chartToken, patchHash, ArcRadarChart.GenerateStyles);
        RegisterChartSheet(arena, in theme, cache, ArcRealtimeStream.StyleKey, in chartToken, patchHash, ArcRealtimeStream.GenerateStyles);
        RegisterChartSheet(arena, in theme, cache, ArcSankeyFlow.StyleKey, in chartToken, patchHash, ArcSankeyFlow.GenerateStyles);
        RegisterChartSheet(arena, in theme, cache, ArcSunburst.StyleKey, in chartToken, patchHash, ArcSunburst.GenerateStyles);
        RegisterChartSheet(arena, in theme, cache, ArcWindRoseChart.StyleKey, in chartToken, patchHash, ArcWindRoseChart.GenerateStyles);

        // DataGrid (1)
        RegisterDataGridSheet(arena, in theme, cache, ArcDataGrid.StyleKey, in gridToken, patchHash, ArcDataGrid.GenerateStyles);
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

    private static void RegisterDataGridSheet(
        NodeArena arena,
        in ResolvedTheme theme,
        StyleSheetCache cache,
        ComponentStyleKey key,
        in ArcDataGridToken token,
        uint patchHash,
        TokenStyleFactory<ArcDataGridToken> factory)
    {
        var handle = cache.GetOrCreate(theme, key, in token, patchHash, factory);
        if (cache.TryGetSheet(handle, out var sheet) && sheet is not null)
        {
            StyleResolver.RegisterScopedStyleSheet(arena, sheet);
        }
    }
}
