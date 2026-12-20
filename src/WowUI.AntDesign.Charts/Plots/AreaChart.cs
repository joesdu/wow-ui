using WowUI.Reactive;

namespace WowUI.AntDesign.Charts;

/// <summary>
/// Ant Design Charts Area plot rendering translucent filled area polygons with crisp top strokes,
/// supporting Catmull-Rom smooth curves (<see cref="Smooth"/>) and stacked areas (<see cref="IsStack"/>).
/// </summary>
public sealed class AreaChart : ChartCanvasBase
{
    private readonly Signal<IReadOnlyList<ChartDatum>> _dataSig = new([]);
    private readonly Signal<bool> _smoothSig = new(false);
    private readonly Signal<bool> _isStackSig = new(false);
    private readonly Signal<float> _fillOpacitySig = new(0.32f);
    private readonly Signal<float> _lineWidthSig = new(2f);
    private readonly Signal<bool> _showPointsSig = new(false);

    /// <summary>Categorical time-series or multi-series area data.</summary>
    public IReadOnlyList<ChartDatum> Data
    {
        get => _dataSig.Value;
        set => _dataSig.Value = value ?? [];
    }

    /// <summary>Whether area boundaries interpolate smoothly via Catmull-Rom cubic splines.</summary>
    public bool Smooth
    {
        get => _smoothSig.Value;
        set => _smoothSig.Value = value;
    }

    /// <summary>Whether multiple series stack cumulatively above previous series.</summary>
    public bool IsStack
    {
        get => _isStackSig.Value;
        set => _isStackSig.Value = value;
    }

    /// <summary>Area polygon fill opacity in <c>[0, 1]</c> (default <c>0.32</c>).</summary>
    public float FillOpacity
    {
        get => _fillOpacitySig.Value;
        set => _fillOpacitySig.Value = float.IsFinite(value) ? Math.Clamp(value, 0.05f, 1f) : 0.32f;
    }

    /// <summary>Top stroke line width in logical pixels (default <c>2</c>).</summary>
    public float LineWidth
    {
        get => _lineWidthSig.Value;
        set => _lineWidthSig.Value = float.IsFinite(value) && value > 0f ? value : 2f;
    }

    /// <summary>Whether circular point markers are drawn at every sample.</summary>
    public bool ShowPoints
    {
        get => _showPointsSig.Value;
        set => _showPointsSig.Value = value;
    }

    /// <inheritdoc />
    protected override ChartHoverSnapMode HoverSnapMode => ChartHoverSnapMode.NearestXInPlot;

    /// <inheritdoc />
    protected override void BuildChart(ChartRenderContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        var data = Data;
        var smooth = Smooth;
        var isStack = IsStack;
        var fillOpacity = FillOpacity;
        var lineWidth = LineWidth;
        var showPoints = ShowPoints;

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

        var visibleSeries = new List<(string Name, int ColorIndex)>(seriesNames.Count);
        for (var i = 0; i < seriesNames.Count; i++)
        {
            var s = seriesNames[i];
            context.RegisterLegendItem(s, s, context.Token.GetSeriesColor(i));
            if (context.IsSeriesVisible(s))
            {
                visibleSeries.Add((s, i));
            }
        }

        if (visibleSeries.Count == 0)
        {
            return;
        }

        var plot = context.PlotBounds;
        var xScale = new BandScale(categories, plot.Left, plot.Right, paddingInner: 0.05f, paddingOuter: 0.05f);
        var matrix = new double[categories.Count, visibleSeries.Count];
        var sMap = new Dictionary<string, int>(visibleSeries.Count, StringComparer.Ordinal);
        for (var i = 0; i < visibleSeries.Count; i++)
        {
            sMap[visibleSeries[i].Name] = i;
        }

        for (var i = 0; i < data.Count; i++)
        {
            var d = data[i];
            var ds = string.IsNullOrEmpty(d.Series) ? "Value" : d.Series!;
            var cIdx = xScale.IndexOf(d.Category);
            if (cIdx >= 0 && sMap.TryGetValue(ds, out var sIdx) && double.IsFinite(d.Value))
            {
                matrix[cIdx, sIdx] = d.Value;
            }
        }

        var minVal = 0.0;
        var maxVal = 0.0;
        for (var c = 0; c < categories.Count; c++)
        {
            var acc = 0.0;
            for (var s = 0; s < visibleSeries.Count; s++)
            {
                var v = matrix[c, s];
                if (isStack)
                {
                    acc += Math.Max(0.0, v);
                    if (acc > maxVal) maxVal = acc;
                }
                else
                {
                    if (v > maxVal) maxVal = v;
                    if (v < minVal) minVal = v;
                }
            }
        }

        var yScale = LinearScale.CreateNice(minVal, maxVal, plot.Bottom, plot.Top, includeZero: true);
        var yTicks = yScale.GenerateTicks(5);
        for (var i = 0; i < yTicks.Length; i++)
        {
            context.AddYAxisLabel(LinearScale.FormatValue(yTicks[i]));
        }

        var vw = context.CanvasWidth;
        var vh = context.CanvasHeight;
        var baseline = new double[categories.Count];

        for (var s = 0; s < visibleSeries.Count; s++)
        {
            var color = context.Token.GetSeriesColor(visibleSeries[s].ColorIndex);
            var topPts = new (float X, float Y)[categories.Count];
            var botPts = new (float X, float Y)[categories.Count];

            for (var c = 0; c < categories.Count; c++)
            {
                var raw = matrix[c, s];
                var loVal = isStack ? baseline[c] : 0.0;
                var hiVal = isStack ? baseline[c] + Math.Max(0.0, raw) : raw;
                if (isStack)
                {
                    baseline[c] = hiVal;
                }

                var px = xScale.GetCenter(c);
                var pyTop = yScale.Map(hiVal);
                var pyBot = yScale.Map(loVal);
                topPts[c] = (px, pyTop);
                botPts[c] = (px, pyBot);
            }

            if (categories.Count >= 2)
            {
                context.AddLayer(ChartPathBuilder.CreateAreaLayer(topPts, botPts, vw, vh, color, fillOpacity, smooth));
                context.AddLayer(ChartPathBuilder.CreateLineLayer(topPts, vw, vh, color, lineWidth, smooth));
            }

            for (var c = 0; c < categories.Count; c++)
            {
                var (px, py) = topPts[c];
                if (showPoints || categories.Count == 1)
                {
                    context.AddLayer(ChartPathBuilder.CreateCircleLayer(
                        px,
                        py,
                        3f,
                        vw,
                        vh,
                        color,
                        strokeColor: context.Token.PlotBackgroundColor,
                        strokeWidth: 1.5f));
                }

                var tooltip = new ChartTooltipInfo(
                    categories[c],
                    visibleSeries[s].Name,
                    LinearScale.FormatValue(matrix[c, s]),
                    px,
                    py);
                context.AddPointHitRegion(px, py, 12f, tooltip, visibleSeries[s].Name);
            }
        }
    }
}
