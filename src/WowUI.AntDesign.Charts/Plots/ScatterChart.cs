using WowUI.Reactive;

namespace WowUI.AntDesign.Charts;

/// <summary>
/// Ant Design Charts 2D Scatter and Bubble plot supporting continuous X/Y numeric scales,
/// series coloring, proportional bubble radii (<see cref="ChartScatterPoint.Size"/>), and optional quadrant guides.
/// </summary>
public sealed class ScatterChart : ChartCanvasBase
{
    private readonly Signal<IReadOnlyList<ChartScatterPoint>> _dataSig = new([]);
    private readonly Signal<float> _minRadiusSig = new(4f);
    private readonly Signal<float> _maxRadiusSig = new(16f);
    private readonly Signal<float> _fillOpacitySig = new(0.72f);
    private readonly Signal<bool> _showQuadrantLinesSig = new(false);

    /// <summary>2D scatter/bubble points.</summary>
    public IReadOnlyList<ChartScatterPoint> Data
    {
        get => _dataSig.Value;
        set => _dataSig.Value = value ?? [];
    }

    /// <summary>Minimum point radius in logical pixels (default <c>4</c>).</summary>
    public float MinRadius
    {
        get => _minRadiusSig.Value;
        set => _minRadiusSig.Value = float.IsFinite(value) ? Math.Clamp(value, 1.5f, 32f) : 4f;
    }

    /// <summary>Maximum bubble radius in logical pixels (default <c>16</c>).</summary>
    public float MaxRadius
    {
        get => _maxRadiusSig.Value;
        set => _maxRadiusSig.Value = float.IsFinite(value) ? Math.Clamp(value, 2f, 48f) : 16f;
    }

    /// <summary>Bubble interior fill opacity in <c>[0.1, 1]</c> (default <c>0.72</c>).</summary>
    public float FillOpacity
    {
        get => _fillOpacitySig.Value;
        set => _fillOpacitySig.Value = float.IsFinite(value) ? Math.Clamp(value, 0.1f, 1f) : 0.72f;
    }

    /// <summary>Whether dashed quadrant crosshairs are drawn through the data centroid.</summary>
    public bool ShowQuadrantLines
    {
        get => _showQuadrantLinesSig.Value;
        set => _showQuadrantLinesSig.Value = value;
    }

    /// <summary>
    /// Arithmetic mean <c>(X, Y)</c> in data coordinates of the visible finite points through which
    /// quadrant crosshairs were drawn on the most recent render, or <see langword="null"/> when
    /// <see cref="ShowQuadrantLines"/> is <see langword="false"/> or no visible finite points exist.
    /// </summary>
    public (double X, double Y)? LastQuadrantCentroid { get; private set; }

    /// <inheritdoc />
    protected override ChartHoverSnapMode HoverSnapMode => ChartHoverSnapMode.NearestPointInPlot;

    /// <inheritdoc />
    protected override void BuildChart(ChartRenderContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        var data = Data;
        var minR = MinRadius;
        var maxR = MathF.Max(minR, MaxRadius);
        var opacity = FillOpacity;
        var showQuadrants = ShowQuadrantLines;
        LastQuadrantCentroid = null;

        ChartPathBuilder.AppendCartesianChrome(context, horizontalGridLines: 4, verticalGridLines: 4);
        if (data.Count == 0)
        {
            return;
        }

        var seriesIndex = new Dictionary<string, int>(StringComparer.Ordinal);
        var xMin = double.PositiveInfinity;
        var xMax = double.NegativeInfinity;
        var yMin = double.PositiveInfinity;
        var yMax = double.NegativeInfinity;
        var sizeMin = double.PositiveInfinity;
        var sizeMax = double.NegativeInfinity;
        var sumX = 0.0;
        var sumY = 0.0;
        var visibleCount = 0;

        for (var i = 0; i < data.Count; i++)
        {
            var p = data[i];
            var series = string.IsNullOrEmpty(p.Series) ? "Points" : p.Series!;
            if (!seriesIndex.TryGetValue(series, out var idx))
            {
                idx = seriesIndex.Count;
                seriesIndex[series] = idx;
                context.RegisterLegendItem(series, series, context.Token.GetSeriesColor(idx));
            }

            if (!context.IsSeriesVisible(series) || !double.IsFinite(p.X) || !double.IsFinite(p.Y))
            {
                continue;
            }

            if (p.X < xMin) xMin = p.X;
            if (p.X > xMax) xMax = p.X;
            if (p.Y < yMin) yMin = p.Y;
            if (p.Y > yMax) yMax = p.Y;
            sumX += p.X;
            sumY += p.Y;
            visibleCount++;

            var sz = double.IsFinite(p.Size) ? Math.Max(0.1, p.Size) : 4.0;
            if (sz < sizeMin) sizeMin = sz;
            if (sz > sizeMax) sizeMax = sz;
        }

        if (visibleCount == 0 || !double.IsFinite(xMin) || !double.IsFinite(yMin))
        {
            return;
        }

        var plot = context.PlotBounds;
        var xScale = LinearScale.CreateNice(xMin, xMax, plot.Left, plot.Right, includeZero: false, paddingFraction: 0.08);
        var yScale = LinearScale.CreateNice(yMin, yMax, plot.Bottom, plot.Top, includeZero: false, paddingFraction: 0.08);

        var xTicks = xScale.GenerateTicks(5);
        for (var i = 0; i < xTicks.Length; i++)
        {
            context.AddXAxisLabel(LinearScale.FormatValue(xTicks[i]));
        }

        var yTicks = yScale.GenerateTicks(5);
        for (var i = 0; i < yTicks.Length; i++)
        {
            context.AddYAxisLabel(LinearScale.FormatValue(yTicks[i]));
        }

        var vw = context.CanvasWidth;
        var vh = context.CanvasHeight;

        if (showQuadrants)
        {
            var centroidX = sumX / visibleCount;
            var centroidY = sumY / visibleCount;
            if (!double.IsFinite(centroidX) || !double.IsFinite(centroidY))
            {
                centroidX = 0.0;
                centroidY = 0.0;
                for (var i = 0; i < data.Count; i++)
                {
                    var p = data[i];
                    var series = string.IsNullOrEmpty(p.Series) ? "Points" : p.Series!;
                    if (!context.IsSeriesVisible(series) || !double.IsFinite(p.X) || !double.IsFinite(p.Y))
                    {
                        continue;
                    }

                    centroidX += p.X / visibleCount;
                    centroidY += p.Y / visibleCount;
                }
            }

            LastQuadrantCentroid = (centroidX, centroidY);
            var midX = xScale.Map(centroidX);
            var midY = yScale.Map(centroidY);
            context.AddLayer(ChartPathBuilder.CreateDashedLineLayer(midX, plot.Top, midX, plot.Bottom, vw, vh, context.Token.AxisLineColor));
            context.AddLayer(ChartPathBuilder.CreateDashedLineLayer(plot.Left, midY, plot.Right, midY, vw, vh, context.Token.AxisLineColor));
        }

        var varySize = (sizeMax - sizeMin) > 1e-6;
        for (var i = 0; i < data.Count; i++)
        {
            var p = data[i];
            var series = string.IsNullOrEmpty(p.Series) ? "Points" : p.Series!;
            if (!context.IsSeriesVisible(series) || !double.IsFinite(p.X) || !double.IsFinite(p.Y))
            {
                continue;
            }

            var cx = xScale.Map(p.X);
            var cy = yScale.Map(p.Y);
            var sz = double.IsFinite(p.Size) ? Math.Max(0.1, p.Size) : 4.0;
            var r = varySize
                ? minR + ((float)((sz - sizeMin) / (sizeMax - sizeMin)) * (maxR - minR))
                : Math.Clamp((float)sz, minR, maxR);

            var color = context.Token.GetSeriesColor(seriesIndex[series]);
            context.AddLayer(ChartPathBuilder.CreateCircleLayer(
                cx,
                cy,
                r,
                vw,
                vh,
                color.WithAlpha(opacity),
                strokeColor: color,
                strokeWidth: 1.5f));

            var title = string.IsNullOrEmpty(p.Label) ? series : p.Label!;
            var formatted = $"({LinearScale.FormatValue(p.X)}, {LinearScale.FormatValue(p.Y)})";
            var tip = new ChartTooltipInfo(title, series, formatted, cx, cy);
            context.AddPointHitRegion(cx, cy, MathF.Max(12f, r + 4f), tip, series);
        }
    }
}
