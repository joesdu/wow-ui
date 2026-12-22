using System.Globalization;
using WowUI.AntDesign.Mobile;
using WowUI.Core;
using WowUI.Style;

namespace WowUI.Demo.Mobile.Pages;

/// <summary>GPU Vector Charts page showcasing Area, Column, Donut Pie, and Gauge charts with live dataset updates.</summary>
public partial class MobileChartsPage : IThemeableComponent
{
    private static readonly AdmSegmentedOption[] s_chartViewOptions =
    [
        new("all", "All"),
        new("trend", "Trend"),
        new("compare", "Compare"),
        new("radial", "Radial")
    ];

    private MobileShowcaseApp Host => App ?? throw new InvalidOperationException("MobileChartsPage requires App host.");

    public IReadOnlyList<AdmSegmentedOption> ChartViewOptions => s_chartViewOptions;

    /// <inheritdoc />
    public void ApplyTheme(NodeArena arena, in ResolvedTheme theme, StyleSheetCache cache)
    {
        ArgumentNullException.ThrowIfNull(arena);
        ArgumentNullException.ThrowIfNull(cache);

        var alias = theme.Alias;
        var token = AdmThemeToken.FromAlias(in alias);
        ApplyTheme(arena, in theme, in token, cache, 0u);
        var children = MountedChildren;
        for (var i = 0; i < children.Count; i++)
        {
            AdmThemeRegistry.ApplyThemeTree(children[i], arena, in theme, cache);
        }
    }

    private string ChartEpochBadgeText()
        => string.Create(CultureInfo.InvariantCulture, $"Batch #{Host.ChartEpoch.Value}");

    private string GaugeSummaryText()
        => string.Create(CultureInfo.InvariantCulture, $"GPU Thermal Headroom: {Host.GaugeLoadValue.Value * 100.0:F0}% • Impeller Vulkan 1.3");

    private void HandleChartViewChange(string mode) => Host.ChartViewMode.Value = mode;
    private void HandleShuffleChartData() => Host.ShuffleChartData();

    private Task HandlePullRefreshAsync(CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        Host.ShuffleChartData();
        return Task.CompletedTask;
    }
}
