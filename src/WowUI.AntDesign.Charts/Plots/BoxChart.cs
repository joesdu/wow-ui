using WowUI.Reactive;

namespace WowUI.AntDesign.Charts;

/// <summary>
/// Ant Design Charts Box-and-Whisker plot rendering Min/Max whisker stems and caps,
/// Q1–Q3 interquartile range boxes, and median horizontal bars.
/// </summary>
public sealed class BoxChart : ChartCanvasBase
{
    private readonly Signal<IReadOnlyList<ChartBoxDatum>> _dataSig = new([]);
    private readonly Signal<float> _boxWidthRatioSig = new(0.46f);

    /// <summary>Five-number distribution summaries per category.</summary>
    public IReadOnlyList<ChartBoxDatum> Data
    {
        get => _dataSig.Value;
        set => _dataSig.Value = value ?? [];
    }

    /// <summary>Fraction of each category band occupied by the IQR box (default <c>0.46</c>).</summary>
    public float BoxWidthRatio
    {
        get => _boxWidthRatioSig.Value;
        set => _boxWidthRatioSig.Value = float.IsFinite(value) ? Math.Clamp(value, 0.15f, 0.85f) : 0.46f;
    }

    /// <inheritdoc />
    protected override void BuildChart(ChartRenderContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        var data = Data;
        var boxRatio = BoxWidthRatio;

        ChartPathBuilder.AppendCartesianChrome(context, horizontalGridLines: 4);
        if (data.Count == 0)
        {
            return;
        }

        var categories = new List<string>();
        var catSet = new HashSet<string>(StringComparer.Ordinal);
        var seriesIdxMap = new Dictionary<string, int>(StringComparer.Ordinal);
        var minVal = double.PositiveInfinity;
        var maxVal = double.NegativeInfinity;

        for (var i = 0; i < data.Count; i++)
        {
            var d = data[i];
            if (catSet.Add(d.Category)) categories.Add(d.Category);
            var series = string.IsNullOrEmpty(d.Series) ? "Distribution" : d.Series!;
            if (!seriesIdxMap.TryGetValue(series, out var sIdx))
            {
                sIdx = seriesIdxMap.Count;
                seriesIdxMap[series] = sIdx;
                context.RegisterLegendItem(series, series, context.Token.GetSeriesColor(sIdx));
            }

            if (!context.IsSeriesVisible(series))
            {
                continue;
            }

            if (double.IsFinite(d.Min) && d.Min < minVal) minVal = d.Min;
            if (double.IsFinite(d.Max) && d.Max > maxVal) maxVal = d.Max;
        }

        for (var i = 0; i < categories.Count; i++)
        {
            context.AddXAxisLabel(categories[i]);
        }

        if (!double.IsFinite(minVal) || !double.IsFinite(maxVal))
        {
            return;
        }

        var plot = context.PlotBounds;
        var xScale = new BandScale(categories, plot.Left, plot.Right, paddingInner: 0.25f, paddingOuter: 0.15f);
        var yScale = LinearScale.CreateNice(minVal, maxVal, plot.Bottom, plot.Top, includeZero: false);
        var yTicks = yScale.GenerateTicks(5);
        for (var i = 0; i < yTicks.Length; i++)
        {
            context.AddYAxisLabel(LinearScale.FormatValue(yTicks[i]));
        }

        var vw = context.CanvasWidth;
        var vh = context.CanvasHeight;
        var visiblePerCat = new Dictionary<string, int>(StringComparer.Ordinal);
        for (var i = 0; i < data.Count; i++)
        {
            var d = data[i];
            var series = string.IsNullOrEmpty(d.Series) ? "Distribution" : d.Series!;
            if (!context.IsSeriesVisible(series)
                || !double.IsFinite(d.Min)
                || !double.IsFinite(d.Q1)
                || !double.IsFinite(d.Median)
                || !double.IsFinite(d.Q3)
                || !double.IsFinite(d.Max))
            {
                continue;
            }
            visiblePerCat[d.Category] = visiblePerCat.TryGetValue(d.Category, out var cnt) ? cnt + 1 : 1;
        }

        var seenInCat = new Dictionary<string, int>(StringComparer.Ordinal);
        for (var i = 0; i < data.Count; i++)
        {
            var d = data[i];
            var series = string.IsNullOrEmpty(d.Series) ? "Distribution" : d.Series!;
            if (!context.IsSeriesVisible(series)
                || !double.IsFinite(d.Min)
                || !double.IsFinite(d.Q1)
                || !double.IsFinite(d.Median)
                || !double.IsFinite(d.Q3)
                || !double.IsFinite(d.Max))
            {
                continue;
            }

            var catCount = visiblePerCat.TryGetValue(d.Category, out var cc) ? Math.Max(1, cc) : 1;
            var slotIdx = seenInCat.TryGetValue(d.Category, out var si) ? si : 0;
            seenInCat[d.Category] = slotIdx + 1;

            var bandLeft = xScale.GetCenter(xScale.IndexOf(d.Category)) - (xScale.Bandwidth * 0.5f);
            var subSlotW = xScale.Bandwidth / catCount;
            var cx = bandLeft + ((slotIdx + 0.5f) * subSlotW);
            var boxW = MathF.Max(6f, subSlotW * boxRatio);
            var capW = boxW * 0.55f;
            var yMin = yScale.Map(d.Min);
            var yQ1 = yScale.Map(d.Q1);
            var yMed = yScale.Map(d.Median);
            var yQ3 = yScale.Map(d.Q3);
            var yMax = yScale.Map(d.Max);
            var color = context.Token.GetSeriesColor(seriesIdxMap[series]);

            // Whisker stems and horizontal caps
            Span<(float X, float Y)> lowerWhisker = [(cx, yMin), (cx, yQ1)];
            Span<(float X, float Y)> upperWhisker = [(cx, yQ3), (cx, yMax)];
            Span<(float X, float Y)> minCap = [(cx - (capW * 0.5f), yMin), (cx + (capW * 0.5f), yMin)];
            Span<(float X, float Y)> maxCap = [(cx - (capW * 0.5f), yMax), (cx + (capW * 0.5f), yMax)];

            context.AddLayer(ChartPathBuilder.CreateLineLayer(lowerWhisker, vw, vh, color, 1.5f));
            context.AddLayer(ChartPathBuilder.CreateLineLayer(upperWhisker, vw, vh, color, 1.5f));
            context.AddLayer(ChartPathBuilder.CreateLineLayer(minCap, vw, vh, color, 1.5f));
            context.AddLayer(ChartPathBuilder.CreateLineLayer(maxCap, vw, vh, color, 1.5f));

            // IQR box
            var boxTop = MathF.Min(yQ1, yQ3);
            var boxH = MathF.Max(2f, MathF.Abs(yQ1 - yQ3));
            context.AddLayer(ChartPathBuilder.CreateRectLayer(
                cx - (boxW * 0.5f),
                boxTop,
                boxW,
                boxH,
                vw,
                vh,
                color.WithAlpha(0.32f),
                radius: 2f,
                strokeColor: color,
                strokeWidth: 1.8f));

            // Bold median line
            Span<(float X, float Y)> medLine = [(cx - (boxW * 0.5f), yMed), (cx + (boxW * 0.5f), yMed)];
            context.AddLayer(ChartPathBuilder.CreateLineLayer(medLine, vw, vh, color, 2.5f));

            var topY = MathF.Min(yMax, yMin);
            var totalH = MathF.Max(10f, MathF.Abs(yMin - yMax));
            var formatted = $"Med {LinearScale.FormatValue(d.Median)} (Q1 {LinearScale.FormatValue(d.Q1)} – Q3 {LinearScale.FormatValue(d.Q3)})";
            var tip = new ChartTooltipInfo(d.Category, series, formatted, cx, yMed);
            context.AddHitRegion(new ChartHitRegion(cx - (boxW * 0.5f), topY, boxW, totalH, tip, series));
        }
    }
}
