using System.Diagnostics.CodeAnalysis;
using WowUI.Style;

namespace WowUI.AntDesign.Charts;

/// <summary>
/// Universal categorical/series datum consumed by Line, Column, Bar, Area, Pie, DualAxes,
/// Funnel, BidirectionalBar, Radar, Rose, Waterfall, RadialBar, and fallback Violin charts.
/// </summary>
public sealed record ChartDatum(
    string Category,
    double Value,
    string? Series = null,
    double? SecondaryValue = null,
    double? Size = null,
    string? Group = null);

/// <summary>2D Cartesian point datum consumed by <see cref="ScatterChart"/>.</summary>
public sealed record ChartScatterPoint(
    double X,
    double Y,
    double Size = 4.0,
    string? Series = null,
    string? Label = null);

/// <summary>Five-number summary datum (min, Q1, median, Q3, max) consumed by <see cref="BoxChart"/>.</summary>
public sealed record ChartBoxDatum(
    string Category,
    double Min,
    double Q1,
    double Median,
    double Q3,
    double Max,
    string? Series = null);

/// <summary>OHLC financial trading datum consumed by <see cref="StockChart"/>.</summary>
public sealed record ChartStockDatum(
    string Date,
    double Open,
    double Close,
    double High,
    double Low);

/// <summary>2D categorical matrix cell datum consumed by <see cref="HeatmapChart"/>.</summary>
public sealed record ChartHeatmapCell(
    string X,
    string Y,
    double Value);

/// <summary>Qualitative ranges, quantitative measures, and target marker consumed by <see cref="BulletChart"/>.</summary>
[SuppressMessage("Performance", "CA1819:Properties should not return arrays", Justification = "Matches the official zero-reflection AOT ChartBulletDatum record contract.")]
public sealed record ChartBulletDatum(
    string Title,
    double[] Ranges,
    double[] Measures,
    double Target);

/// <summary>Directed weighted flow link consumed by <see cref="SankeyChart"/>.</summary>
public sealed record ChartSankeyLink(
    string Source,
    string Target,
    double Value);

/// <summary>
/// Hierarchical tree node consumed by Treemap, Sunburst, CirclePacking, MindMap,
/// Fishbone, IndentedTree, Dendrogram, and OrganizationChart visualizations.
/// </summary>
public sealed record ChartHierarchyNode(
    string Id,
    string Label,
    double Value = 1.0,
    IReadOnlyList<ChartHierarchyNode>? Children = null,
    string? Subtitle = null,
    string? Tag = null);

/// <summary>Graph vertex datum consumed by <see cref="FlowGraph"/>, <see cref="FlowDirectionGraph"/>, and <see cref="NetworkGraph"/>.</summary>
public sealed record ChartGraphNode(
    string Id,
    string Label,
    string? Category = null,
    string? Subtitle = null,
    double Weight = 1.0);

/// <summary>Directed or undirected graph edge consumed by <see cref="FlowGraph"/>, <see cref="FlowDirectionGraph"/>, and <see cref="NetworkGraph"/>.</summary>
public sealed record ChartGraphEdge(
    string Source,
    string Target,
    string? Label = null,
    double Weight = 1.0);

/// <summary>Set or intersection cardinality entry consumed by <see cref="VennChart"/>.</summary>
[SuppressMessage("Performance", "CA1819:Properties should not return arrays", Justification = "Matches the official zero-reflection AOT ChartVennSet record contract.")]
public sealed record ChartVennSet(
    string[] Sets,
    double Size,
    string? Label = null);

/// <summary>Weighted text entry consumed by <see cref="WordCloudChart"/>.</summary>
public sealed record ChartWordDatum(
    string Text,
    double Weight,
    string? Category = null);

/// <summary>Geographic point (WGS84 longitude/latitude degrees) consumed by <see cref="DotMapChart"/>.</summary>
public sealed record ChartGeoPoint(
    double Longitude,
    double Latitude,
    double Value = 1.0,
    string? Label = null,
    string? Category = null);

/// <summary>Raw numeric sample distribution grouped by category for <see cref="ViolinChart"/>.</summary>
public sealed record ChartViolinSeries(
    string Category,
    IReadOnlyList<double> Samples,
    string? Series = null);

/// <summary>Computed histogram bucket summary produced by <see cref="HistogramChart"/>.</summary>
public readonly record struct ChartHistogramBin(double Start, double End, int Count);

/// <summary>Interactive tooltip payload displayed on chart hover or click selection.</summary>
public sealed record ChartTooltipInfo(
    string Title,
    string Series,
    string FormattedValue,
    float AnchorX,
    float AnchorY);

/// <summary>Deterministic canvas hit-test bounding box paired with tooltip metadata and series key.</summary>
public readonly record struct ChartHitRegion(
    float X,
    float Y,
    float Width,
    float Height,
    ChartTooltipInfo Tooltip,
    string SeriesKey)
{
    /// <summary>Returns <see langword="true"/> when (<paramref name="px"/>, <paramref name="py"/>) falls inside this hit region.</summary>
    public bool Contains(float px, float py)
        => px >= X && px <= X + Width && py >= Y && py <= Y + Height;
}

/// <summary>Legend chip entry displayed in the interactive chart legend bar.</summary>
public readonly record struct ChartLegendItem(
    string Key,
    string Label,
    ColorRgba Color,
    bool IsHidden);

/// <summary>Inner rectangular plot area inside a chart canvas after reserving axis padding.</summary>
public readonly record struct ChartPlotBounds(float Left, float Top, float Width, float Height)
{
    /// <summary>Right X coordinate of the plot bounds.</summary>
    public float Right => Left + Width;

    /// <summary>Bottom Y coordinate of the plot bounds.</summary>
    public float Bottom => Top + Height;

    /// <summary>Horizontal center X coordinate.</summary>
    public float CenterX => Left + Width * 0.5f;

    /// <summary>Vertical center Y coordinate.</summary>
    public float CenterY => Top + Height * 0.5f;
}

/// <summary>Primary layout direction for <see cref="FlowDirectionGraph"/>.</summary>
public enum ChartFlowDirection : byte
{
    /// <summary>Flows left to right (LR).</summary>
    LeftToRight = 0,

    /// <summary>Flows top to bottom (TB).</summary>
    TopToBottom = 1,

    /// <summary>Flows right to left (RL).</summary>
    RightToLeft = 2,

    /// <summary>Flows bottom to top (BT).</summary>
    BottomToTop = 3
}

/// <summary>Compact visualization variant rendered by <see cref="TinyChart"/>.</summary>
public enum TinyChartKind : byte
{
    /// <summary>Compact sparkline (<see cref="TinyLineChart"/>).</summary>
    Line = 0,

    /// <summary>Compact filled area sparkline (<see cref="TinyAreaChart"/>).</summary>
    Area = 1,

    /// <summary>Compact vertical bar sparkline (<see cref="TinyColumnChart"/>).</summary>
    Column = 2,

    /// <summary>Compact horizontal progress bar (<see cref="TinyProgressChart"/>).</summary>
    Progress = 3,

    /// <summary>Compact circular progress ring (<see cref="TinyRingChart"/>).</summary>
    Ring = 4
}

/// <summary>Horizontal alignment anchor for positioned canvas text annotations.</summary>
public enum ChartTextAlign : byte
{
    /// <summary>Left edge anchored at <see cref="ChartTextAnnotation.X"/>.</summary>
    Left = 0,

    /// <summary>Horizontally centered around <see cref="ChartTextAnnotation.X"/>.</summary>
    Center = 1,

    /// <summary>Right edge anchored at <see cref="ChartTextAnnotation.X"/>.</summary>
    Right = 2
}

/// <summary>
/// Positioned GPU text annotation overlaid cleanly on top of a chart's vector canvas
/// (used by WordCloud, Relation Graphs, Liquid/Gauge KPI readouts, Funnel, Treemap, and Venn charts).
/// </summary>
public readonly record struct ChartTextAnnotation(
    float X,
    float Y,
    string Text,
    float FontSize,
    ColorRgba Color,
    ChartTextAlign Align = ChartTextAlign.Center,
    int FontWeight = 400,
    float MaxWidth = 0f,
    float BoxHeight = 0f);
