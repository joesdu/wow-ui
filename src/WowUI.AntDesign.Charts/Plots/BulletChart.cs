using WowUI.Reactive;

namespace WowUI.AntDesign.Charts;

/// <summary>
/// Ant Design Charts Bullet plot rendering qualitative background range bands,
/// quantitative foreground measure bars, and crisp vertical target markers.
/// </summary>
public sealed class BulletChart : ChartCanvasBase
{
    private readonly Signal<IReadOnlyList<ChartBulletDatum>> _dataSig = new([]);
    private readonly Signal<float> _rangeHeightRatioSig = new(0.62f);
    private readonly Signal<float> _measureHeightRatioSig = new(0.30f);
    private readonly Signal<float> _targetMarkerWidthSig = new(3f);

    /// <summary>Bullet chart lanes containing qualitative ranges, measure bars, and target values.</summary>
    public IReadOnlyList<ChartBulletDatum> Data
    {
        get => _dataSig.Value;
        set => _dataSig.Value = value ?? [];
    }

    /// <summary>Fraction of each band height occupied by qualitative range bars (default <c>0.62</c>).</summary>
    public float RangeHeightRatio
    {
        get => _rangeHeightRatioSig.Value;
        set => _rangeHeightRatioSig.Value = float.IsFinite(value) ? Math.Clamp(value, 0.25f, 0.9f) : 0.62f;
    }

    /// <summary>Fraction of each band height occupied by foreground measure bars (default <c>0.30</c>).</summary>
    public float MeasureHeightRatio
    {
        get => _measureHeightRatioSig.Value;
        set => _measureHeightRatioSig.Value = float.IsFinite(value) ? Math.Clamp(value, 0.12f, 0.7f) : 0.30f;
    }

    /// <summary>Width of the vertical target marker in logical pixels (default <c>3</c>).</summary>
    public float TargetMarkerWidth
    {
        get => _targetMarkerWidthSig.Value;
        set => _targetMarkerWidthSig.Value = float.IsFinite(value) ? Math.Clamp(value, 1.5f, 8f) : 3f;
    }

    /// <inheritdoc />
    protected override (float Left, float Top, float Right, float Bottom) GetPlotPadding()
        => ShowAxes ? (54f, 16f, 16f, 18f) : (8f, 8f, 8f, 8f);

    /// <inheritdoc />
    protected override void BuildChart(ChartRenderContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        var data = Data;
        var rangeRatio = RangeHeightRatio;
        var measureRatio = MeasureHeightRatio;
        var targetW = TargetMarkerWidth;

        ChartPathBuilder.AppendCartesianChrome(context, horizontalGridLines: 0, verticalGridLines: 4);
        if (data.Count == 0)
        {
            return;
        }

        var measureColor = context.Token.GetSeriesColor(0);
        var targetColor = context.Token.GetSeriesColor(4);
        var rangeBase = context.Token.GetSeriesColor(2);
        context.RegisterLegendItem("Ranges", "Ranges", rangeBase.WithAlpha(0.35f));
        context.RegisterLegendItem("Measure", "Measure", measureColor);
        context.RegisterLegendItem("Target", "Target", targetColor);

        var rangesVisible = context.IsSeriesVisible("Ranges");
        var measureVisible = context.IsSeriesVisible("Measure");
        var targetVisible = context.IsSeriesVisible("Target");

        var titles = new List<string>(data.Count);
        var maxVal = 0.0;
        context.YAxisIsCategorical = true;
        for (var i = 0; i < data.Count; i++)
        {
            var d = data[i];
            titles.Add(d.Title);
            context.AddYAxisLabel(d.Title);
            if (rangesVisible && d.Ranges is not null)
            {
                for (var r = 0; r < d.Ranges.Length; r++)
                {
                    if (double.IsFinite(d.Ranges[r]) && d.Ranges[r] > maxVal) maxVal = d.Ranges[r];
                }
            }

            if (measureVisible && d.Measures is not null)
            {
                for (var m = 0; m < d.Measures.Length; m++)
                {
                    if (double.IsFinite(d.Measures[m]) && d.Measures[m] > maxVal) maxVal = d.Measures[m];
                }
            }

            if (targetVisible && double.IsFinite(d.Target) && d.Target > maxVal) maxVal = d.Target;
        }

        var plot = context.PlotBounds;
        var xScale = LinearScale.CreateNice(0.0, Math.Max(1.0, maxVal), plot.Left, plot.Right, includeZero: true);
        var xTicks = xScale.GenerateTicks(5);
        for (var i = 0; i < xTicks.Length; i++)
        {
            context.AddXAxisLabel(LinearScale.FormatValue(xTicks[i]));
        }

        var yScale = new BandScale(titles, plot.Top, plot.Bottom, paddingInner: 0.25f, paddingOuter: 0.15f);
        var rangeH = MathF.Max(8f, yScale.Bandwidth * rangeRatio);
        var measureH = MathF.Max(4f, yScale.Bandwidth * measureRatio);
        var vw = context.CanvasWidth;
        var vh = context.CanvasHeight;

        for (var i = 0; i < data.Count; i++)
        {
            var d = data[i];
            var cy = yScale.GetCenter(i);

            // Qualitative background ranges (drawn largest-to-smallest so darker inner bands stack cleanly)
            if (rangesVisible && d.Ranges is { Length: > 0 })
            {
                var finiteRanges = new List<double>(d.Ranges.Length);
                for (var r = 0; r < d.Ranges.Length; r++)
                {
                    if (double.IsFinite(d.Ranges[r])) finiteRanges.Add(d.Ranges[r]);
                }
                finiteRanges.Sort();
                for (var r = finiteRanges.Count - 1; r >= 0; r--)
                {
                    var rv = Math.Max(0.0, finiteRanges[r]);
                    var rx = xScale.Map(rv);
                    var w = MathF.Max(1f, rx - plot.Left);
                    var alpha = 0.14f + (0.12f * (finiteRanges.Count - 1 - r));
                    context.AddLayer(ChartPathBuilder.CreateRectLayer(
                        plot.Left,
                        cy - (rangeH * 0.5f),
                        w,
                        rangeH,
                        vw,
                        vh,
                        rangeBase.WithAlpha(Math.Clamp(alpha, 0.12f, 0.55f)),
                        radius: 2f));
                }
            }

            // Foreground measure bars
            if (measureVisible && d.Measures is { Length: > 0 })
            {
                var subH = MathF.Max(3f, measureH / d.Measures.Length);
                var startY = cy - (measureH * 0.5f);
                for (var m = 0; m < d.Measures.Length; m++)
                {
                    if (!double.IsFinite(d.Measures[m])) continue;
                    var mv = Math.Max(0.0, d.Measures[m]);
                    var mx = xScale.Map(mv);
                    var w = MathF.Max(2f, mx - plot.Left);
                    var my = startY + (m * subH);
                    var col = m == 0 ? measureColor : context.Token.GetSeriesColor(m);
                    context.AddLayer(ChartPathBuilder.CreateRectLayer(plot.Left, my, w, subH, vw, vh, col, radius: 1.5f));

                    var tip = new ChartTooltipInfo(
                        d.Title,
                        d.Measures.Length > 1 ? $"Measure {m + 1}" : "Measure",
                        $"{LinearScale.FormatValue(mv)} / Target {LinearScale.FormatValue(d.Target)}",
                        plot.Left + w,
                        my + (subH * 0.5f));
                    context.AddHitRegion(new ChartHitRegion(plot.Left, my, w, subH, tip, "Measure"));
                }
            }

            // Vertical target marker bar
            if (context.IsSeriesVisible("Target") && double.IsFinite(d.Target))
            {
                var tx = xScale.Map(d.Target);
                var markerH = rangeH * 0.86f;
                var ty = cy - (markerH * 0.5f);
                context.AddLayer(ChartPathBuilder.CreateRectLayer(tx - (targetW * 0.5f), ty, targetW, markerH, vw, vh, targetColor, radius: 1f));

                var tip = new ChartTooltipInfo(d.Title, "Target", LinearScale.FormatValue(d.Target), tx, cy);
                context.AddHitRegion(new ChartHitRegion(tx - 6f, ty, 12f, markerH, tip, "Target"));
            }
        }
    }
}
