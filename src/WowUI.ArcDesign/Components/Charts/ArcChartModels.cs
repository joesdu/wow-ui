using WowUI.Style;

namespace WowUI.ArcDesign;

/// <summary>
/// Single labeled numeric data point shared by <see cref="ArcBarChart"/>, <see cref="ArcDonutChart"/>,
/// <see cref="ArcSplitBar"/>, <see cref="ArcTreemap"/>, and <see cref="ArcWaffleChart"/>.
/// </summary>
public sealed record ArcChartPoint(string Label, double Value, ColorRgba? Color = null);

/// <summary>
/// Named numeric data series shared by <see cref="ArcLineChart"/>, <see cref="ArcRidgeline"/>,
/// and <see cref="ArcStreamgraph"/>.
/// </summary>
public sealed record ArcChartSeries(string Name, IReadOnlyList<double> Values, ColorRgba? Color = null);

/// <summary>
/// Before-and-after paired comparison entry rendered by <see cref="ArcSlopeChart"/>.
/// </summary>
public sealed record ArcSlopeItem(string Label, double StartValue, double EndValue, ColorRgba? Color = null);

/// <summary>
/// Internal keyed legend item model used across Arc Design chart legends for zero-collision <c>@for</c> reconciliation.
/// </summary>
internal readonly record struct ArcChartLegendItem(
    int Index,
    string Label,
    string ValueText,
    ColorRgba SwatchColor,
    bool Selected);
