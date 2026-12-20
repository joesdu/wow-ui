using WowUI.Reactive;

namespace WowUI.AntDesign.Charts;

/// <summary>
/// Ant Design Charts Line plot supporting multi-series categorical polylines, optional Catmull-Rom
/// smooth cubic splines (<see cref="Smooth"/>), point markers, and interactive series legend filtering.
/// </summary>
public sealed class LineChart : ChartCanvasBase
{
    private readonly Signal<IReadOnlyList<ChartDatum>> _dataSig = new([]);
    private readonly Signal<bool> _smoothSig = new(false);
    private readonly Signal<bool> _showPointsSig = new(true);
    private readonly Signal<float> _lineWidthSig = new(2f);
    private readonly Signal<float> _pointRadiusSig = new(3.5f);

    /// <summary>Categorical time-series or multi-series data points.</summary>
    public IReadOnlyList<ChartDatum> Data
    {
        get => _dataSig.Value;
        set => _dataSig.Value = value ?? [];
    }

    /// <summary>Whether line segments are interpolated as Catmull-Rom smooth cubic splines.</summary>
    public bool Smooth
    {
        get => _smoothSig.Value;
        set => _smoothSig.Value = value;
    }

    /// <summary>Whether circular data point markers are rendered along each series.</summary>
    public bool ShowPoints
    {
        get => _showPointsSig.Value;
        set => _showPointsSig.Value = value;
    }

    /// <summary>Series stroke width in logical pixels (default <c>2</c>).</summary>
    public float LineWidth
    {
        get => _lineWidthSig.Value;
        set => _lineWidthSig.Value = float.IsFinite(value) && value > 0f ? value : 2f;
    }

    /// <summary>Point marker radius in logical pixels (default <c>3.5</c>).</summary>
    public float PointRadius
    {
        get => _pointRadiusSig.Value;
        set => _pointRadiusSig.Value = float.IsFinite(value) && value > 0f ? value : 3.5f;
    }

    /// <inheritdoc />
    protected override ChartHoverSnapMode HoverSnapMode => ChartHoverSnapMode.NearestXInPlot;

    /// <inheritdoc />
    protected override void BuildChart(ChartRenderContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        var data = Data;
        var smooth = Smooth;
        var showPoints = ShowPoints;
        var lineWidth = LineWidth;
        var pointRadius = PointRadius;

        ChartPathBuilder.AppendCartesianChrome(context, horizontalGridLines: 4);
        if (data.Count == 0)
        {
            return;
        }

        var (categories, seriesNames) = ExtractCategoriesAndSeries(data);
        if (categories.Count == 0)
        {
            return;
        }

        for (var c = 0; c < categories.Count; c++)
        {
            context.AddXAxisLabel(categories[c]);
        }

        var minVal = double.PositiveInfinity;
        var maxVal = double.NegativeInfinity;
        for (var i = 0; i < data.Count; i++)
        {
            var s = string.IsNullOrEmpty(data[i].Series) ? "Value" : data[i].Series!;
            if (!context.IsSeriesVisible(s))
            {
                continue;
            }

            var v = data[i].Value;
            if (!double.IsFinite(v))
            {
                continue;
            }

            if (v < minVal) minVal = v;
            if (v > maxVal) maxVal = v;
        }

        var plot = context.PlotBounds;
        var xScale = new BandScale(categories, plot.Left, plot.Right, paddingInner: 0.1f, paddingOuter: 0.15f);
        var yScale = double.IsFinite(minVal)
            ? LinearScale.CreateNice(minVal, maxVal, plot.Bottom, plot.Top, includeZero: minVal >= 0.0)
            : new LinearScale(0.0, 100.0, plot.Bottom, plot.Top);

        var yTicks = yScale.GenerateTicks(5);
        for (var i = 0; i < yTicks.Length; i++)
        {
            context.AddYAxisLabel(LinearScale.FormatValue(yTicks[i]));
        }

        var vw = context.CanvasWidth;
        var vh = context.CanvasHeight;

        for (var sIdx = 0; sIdx < seriesNames.Count; sIdx++)
        {
            var series = seriesNames[sIdx];
            var color = context.Token.GetSeriesColor(sIdx);
            context.RegisterLegendItem(series, series, color);
            if (!context.IsSeriesVisible(series))
            {
                continue;
            }

            var points = new List<(float X, float Y)>(categories.Count);
            var pointMeta = new List<(string Category, double Value, float X, float Y)>(categories.Count);

            for (var i = 0; i < data.Count; i++)
            {
                var d = data[i];
                var ds = string.IsNullOrEmpty(d.Series) ? "Value" : d.Series!;
                if (!string.Equals(ds, series, StringComparison.Ordinal) || !double.IsFinite(d.Value))
                {
                    continue;
                }

                var catIdx = xScale.IndexOf(d.Category);
                if (catIdx < 0)
                {
                    continue;
                }

                var px = xScale.GetCenter(catIdx);
                var py = yScale.Map(d.Value);
                points.Add((px, py));
                pointMeta.Add((d.Category, d.Value, px, py));
            }

            if (points.Count == 0)
            {
                continue;
            }

            var ptArr = points.ToArray();
            context.AddLayer(ChartPathBuilder.CreateLineLayer(ptArr, vw, vh, color, lineWidth, smooth));

            for (var i = 0; i < pointMeta.Count; i++)
            {
                var (cat, val, px, py) = pointMeta[i];
                if (showPoints)
                {
                    context.AddLayer(ChartPathBuilder.CreateCircleLayer(
                        px,
                        py,
                        pointRadius,
                        vw,
                        vh,
                        color,
                        strokeColor: context.Token.PlotBackgroundColor,
                        strokeWidth: 1.5f));
                }

                var tooltip = new ChartTooltipInfo(cat, series, LinearScale.FormatValue(val), px, py);
                context.AddPointHitRegion(px, py, MathF.Max(12f, pointRadius + 8f), tooltip, series);
            }
        }
    }
}
