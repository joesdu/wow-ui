using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.AntDesign.Charts;

/// <summary>
/// Ant Design Charts Radar plot rendering concentric polygonal (or circular) polar spider webs,
/// radial spokes, translucent multi-series polygons, and circular vertex markers.
/// </summary>
public sealed class RadarChart : ChartCanvasBase
{
    private readonly Signal<IReadOnlyList<ChartDatum>> _dataSig = new([]);
    private readonly Signal<int> _gridLevelsSig = new(4);
    private readonly Signal<bool> _circularGridSig = new(false);
    private readonly Signal<float> _fillOpacitySig = new(0.26f);
    private readonly Signal<bool> _showPointsSig = new(true);

    /// <summary>Initializes a <see cref="RadarChart"/> with linear Cartesian axes disabled by default.</summary>
    public RadarChart()
    {
        ShowAxes = false;
    }

    /// <summary>Multi-axis categorical radar values across one or more series.</summary>
    public IReadOnlyList<ChartDatum> Data
    {
        get => _dataSig.Value;
        set => _dataSig.Value = value ?? [];
    }

    /// <summary>Number of concentric radar web rings (default <c>4</c>).</summary>
    public int GridLevels
    {
        get => _gridLevelsSig.Value;
        set => _gridLevelsSig.Value = Math.Clamp(value, 2, 10);
    }

    /// <summary>When <see langword="true"/>, renders circular rings instead of polygonal spider rings.</summary>
    public bool CircularGrid
    {
        get => _circularGridSig.Value;
        set => _circularGridSig.Value = value;
    }

    /// <summary>Interior fill opacity of each series polygon in <c>[0, 1]</c> (default <c>0.26</c>).</summary>
    public float FillOpacity
    {
        get => _fillOpacitySig.Value;
        set => _fillOpacitySig.Value = float.IsFinite(value) ? Math.Clamp(value, 0f, 0.9f) : 0.26f;
    }

    /// <summary>Whether vertex marker dots are rendered at every axis intersection.</summary>
    public bool ShowPoints
    {
        get => _showPointsSig.Value;
        set => _showPointsSig.Value = value;
    }

    /// <inheritdoc />
    protected override (float Left, float Top, float Right, float Bottom) GetPlotPadding() => (16f, 16f, 16f, 16f);

    /// <inheritdoc />
    protected override ChartHoverSnapMode HoverSnapMode => ChartHoverSnapMode.NearestPointInPlot;

    /// <inheritdoc />
    protected override void BuildChart(ChartRenderContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        var data = Data;
        if (data.Count == 0)
        {
            return;
        }

        var (categories, seriesNames) = ExtractCategoriesAndSeries(data);
        if (categories.Count < 3)
        {
            return;
        }

        var levels = GridLevels;
        var circular = CircularGrid;
        var opacity = FillOpacity;
        var showPoints = ShowPoints;

        var visibleSeries = new List<(string Name, int ColorIdx)>(seriesNames.Count);
        for (var i = 0; i < seriesNames.Count; i++)
        {
            var s = seriesNames[i];
            context.RegisterLegendItem(s, s, context.Token.GetSeriesColor(i));
            if (context.IsSeriesVisible(s))
            {
                visibleSeries.Add((s, i));
            }
        }

        var catCount = categories.Count;
        var catIndex = new Dictionary<string, int>(catCount, StringComparer.Ordinal);
        for (var c = 0; c < catCount; c++)
        {
            catIndex[categories[c]] = c;
            context.AddXAxisLabel(categories[c]);
        }

        var matrix = new double[catCount, visibleSeries.Count];
        var sIndex = new Dictionary<string, int>(visibleSeries.Count, StringComparer.Ordinal);
        for (var s = 0; s < visibleSeries.Count; s++) sIndex[visibleSeries[s].Name] = s;

        var maxVal = 0.0;
        for (var i = 0; i < data.Count; i++)
        {
            var d = data[i];
            var ds = string.IsNullOrEmpty(d.Series) ? "Value" : d.Series!;
            if (catIndex.TryGetValue(d.Category, out var cIdx) &&
                sIndex.TryGetValue(ds, out var sIdx) &&
                double.IsFinite(d.Value))
            {
                var v = Math.Max(0.0, d.Value);
                matrix[cIdx, sIdx] = v;
                if (v > maxVal) maxVal = v;
            }
        }

        if (maxVal <= 1e-12)
        {
            maxVal = 1.0;
        }

        var plot = context.PlotBounds;
        var vw = context.CanvasWidth;
        var vh = context.CanvasHeight;
        var outerR = MathF.Max(16f, MathF.Min(plot.Width, plot.Height) * 0.45f);
        var polar = new PolarCoordinate(plot.CenterX, plot.CenterY, 0f, outerR, startAngleDeg: -90f, sweepAngleDeg: 360f);
        var angleStep = 360f / catCount;

        // Concentric radar web grid + radial spokes
        if (context.ShowGrid)
        {
            for (var lvl = 1; lvl <= levels; lvl++)
            {
                var r = outerR * (lvl / (float)levels);
                if (circular)
                {
                    context.AddLayer(ChartPathBuilder.CreateArcStrokeLayer(
                        polar.CenterX,
                        polar.CenterY,
                        r,
                        0f,
                        360f,
                        vw,
                        vh,
                        context.Token.GridLineColor,
                        context.Token.GridLineWidth));
                }
                else
                {
                    var ringPts = new (float X, float Y)[catCount];
                    for (var c = 0; c < catCount; c++)
                    {
                        ringPts[c] = polar.ToCartesianDegrees(-90f + c * angleStep, r);
                    }

                    context.AddLayer(ChartPathBuilder.CreatePolygonLayer(
                        ringPts,
                        vw,
                        vh,
                        new Style.ColorRgba(0, 0, 0, 0),
                        strokeColor: context.Token.GridLineColor,
                        strokeWidth: context.Token.GridLineWidth));
                }
            }

            var spokes = new VectorPathBuilder(catCount * 2);
            for (var c = 0; c < catCount; c++)
            {
                var (ex, ey) = polar.ToCartesianDegrees(-90f + c * angleStep, outerR);
                spokes.MoveTo(polar.CenterX, polar.CenterY);
                spokes.LineTo(ex, ey);
            }

            context.AddLayer(ChartPathBuilder.MakeStrokedLayer(spokes.Build(), vw, vh, context.Token.AxisLineColor, 1f));
        }

        // Series polygons and vertices
        for (var s = 0; s < visibleSeries.Count; s++)
        {
            var color = context.Token.GetSeriesColor(visibleSeries[s].ColorIdx);
            var polyPts = new (float X, float Y)[catCount];
            for (var c = 0; c < catCount; c++)
            {
                var r = outerR * (float)(matrix[c, s] / maxVal);
                polyPts[c] = polar.ToCartesianDegrees(-90f + c * angleStep, r);
            }

            context.AddLayer(ChartPathBuilder.CreatePolygonLayer(
                polyPts,
                vw,
                vh,
                color.WithAlpha(opacity),
                strokeColor: color,
                strokeWidth: 2f));

            for (var c = 0; c < catCount; c++)
            {
                var (px, py) = polyPts[c];
                if (showPoints)
                {
                    context.AddLayer(ChartPathBuilder.CreateCircleLayer(
                        px,
                        py,
                        3.2f,
                        vw,
                        vh,
                        color,
                        strokeColor: context.Token.PlotBackgroundColor,
                        strokeWidth: 1.4f));
                }

                var tip = new ChartTooltipInfo(categories[c], visibleSeries[s].Name, LinearScale.FormatValue(matrix[c, s]), px, py);
                context.AddPointHitRegion(px, py, 12f, tip, visibleSeries[s].Name);
            }
        }
    }
}
