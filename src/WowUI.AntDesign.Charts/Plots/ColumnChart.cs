using WowUI.Reactive;

namespace WowUI.AntDesign.Charts;

/// <summary>
/// Ant Design Charts vertical Column plot supporting grouped, stacked (<see cref="IsStack"/>),
/// and 100%-normalized (<see cref="IsPercent"/>) multi-series vertical columns.
/// </summary>
public sealed class ColumnChart : ChartCanvasBase
{
    private readonly Signal<IReadOnlyList<ChartDatum>> _dataSig = new([]);
    private readonly Signal<bool> _isStackSig = new(false);
    private readonly Signal<bool> _isPercentSig = new(false);
    private readonly Signal<float> _columnWidthRatioSig = new(0.65f);
    private readonly Signal<float> _cornerRadiusSig = new(2f);

    /// <summary>Categorical column values across one or more series.</summary>
    public IReadOnlyList<ChartDatum> Data
    {
        get => _dataSig.Value;
        set => _dataSig.Value = value ?? [];
    }

    /// <summary>Whether multiple series stack vertically per category instead of grouping side-by-side.</summary>
    public bool IsStack
    {
        get => _isStackSig.Value;
        set => _isStackSig.Value = value;
    }

    /// <summary>Whether stacked columns are normalized to 0..100% per category.</summary>
    public bool IsPercent
    {
        get => _isPercentSig.Value;
        set => _isPercentSig.Value = value;
    }

    /// <summary>Fraction of each category band occupied by column geometry (default <c>0.65</c>).</summary>
    public float ColumnWidthRatio
    {
        get => _columnWidthRatioSig.Value;
        set => _columnWidthRatioSig.Value = float.IsFinite(value) ? Math.Clamp(value, 0.15f, 0.95f) : 0.65f;
    }

    /// <summary>Column corner radius in logical pixels (default <c>2</c>).</summary>
    public float CornerRadius
    {
        get => _cornerRadiusSig.Value;
        set => _cornerRadiusSig.Value = float.IsFinite(value) ? MathF.Max(0f, value) : 2f;
    }

    /// <inheritdoc />
    protected override void BuildChart(ChartRenderContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        var data = Data;
        var isStack = IsStack || IsPercent;
        var isPercent = IsPercent;
        var widthRatio = ColumnWidthRatio;
        var cornerRadius = CornerRadius;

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
        var xScale = new BandScale(categories, plot.Left, plot.Right, paddingInner: 0.25f, paddingOuter: 0.15f);
        var values = new double[categories.Count, visibleSeries.Count];
        var seriesMap = new Dictionary<string, int>(visibleSeries.Count, StringComparer.Ordinal);
        for (var i = 0; i < visibleSeries.Count; i++)
        {
            seriesMap[visibleSeries[i].Name] = i;
        }

        for (var i = 0; i < data.Count; i++)
        {
            var d = data[i];
            var ds = string.IsNullOrEmpty(d.Series) ? "Value" : d.Series!;
            var cIdx = xScale.IndexOf(d.Category);
            if (cIdx >= 0 && seriesMap.TryGetValue(ds, out var sIdx) && double.IsFinite(d.Value))
            {
                values[cIdx, sIdx] += d.Value;
            }
        }

        var minVal = 0.0;
        var maxVal = 0.0;
        var catTotals = new double[categories.Count];
        if (isStack)
        {
            for (var c = 0; c < categories.Count; c++)
            {
                var posSum = 0.0;
                var negSum = 0.0;
                var absSum = 0.0;
                for (var s = 0; s < visibleSeries.Count; s++)
                {
                    var v = values[c, s];
                    absSum += Math.Abs(v);
                    if (v >= 0.0) posSum += v;
                    else negSum += v;
                }

                catTotals[c] = absSum > 1e-12 ? absSum : 1.0;
                if (posSum > maxVal) maxVal = posSum;
                if (negSum < minVal) minVal = negSum;
            }
        }
        else
        {
            for (var c = 0; c < categories.Count; c++)
            {
                for (var s = 0; s < visibleSeries.Count; s++)
                {
                    var v = values[c, s];
                    if (v > maxVal) maxVal = v;
                    if (v < minVal) minVal = v;
                }
            }
        }

        var yScale = isPercent
            ? new LinearScale(0.0, 1.0, plot.Bottom, plot.Top)
            : LinearScale.CreateNice(minVal, maxVal, plot.Bottom, plot.Top, includeZero: true);

        var yTicks = yScale.GenerateTicks(5);
        for (var i = 0; i < yTicks.Length; i++)
        {
            context.AddYAxisLabel(isPercent ? FormatPercent(yTicks[i]) : LinearScale.FormatValue(yTicks[i]));
        }

        var vw = context.CanvasWidth;
        var vh = context.CanvasHeight;
        var zeroY = yScale.Map(0.0);
        var groupWidth = MathF.Max(2f, xScale.Bandwidth * widthRatio);

        for (var c = 0; c < categories.Count; c++)
        {
            var bandCenter = xScale.GetCenter(c);
            var groupLeft = bandCenter - groupWidth * 0.5f;

            if (isStack)
            {
                var posAcc = 0.0;
                var negAcc = 0.0;
                for (var s = 0; s < visibleSeries.Count; s++)
                {
                    var raw = values[c, s];
                    if (Math.Abs(raw) < 1e-12)
                    {
                        continue;
                    }

                    var scaledVal = isPercent ? Math.Abs(raw) / catTotals[c] : raw;
                    double y0Val;
                    double y1Val;
                    if (scaledVal >= 0.0)
                    {
                        y0Val = posAcc;
                        y1Val = posAcc + scaledVal;
                        posAcc = y1Val;
                    }
                    else
                    {
                        y0Val = negAcc;
                        y1Val = negAcc + scaledVal;
                        negAcc = y1Val;
                    }

                    var py0 = yScale.Map(y0Val);
                    var py1 = yScale.Map(y1Val);
                    var top = MathF.Min(py0, py1);
                    var h = MathF.Max(1f, MathF.Abs(py1 - py0));
                    var color = context.Token.GetSeriesColor(visibleSeries[s].ColorIndex);

                    context.AddLayer(ChartPathBuilder.CreateRectLayer(
                        groupLeft,
                        top,
                        groupWidth,
                        h,
                        vw,
                        vh,
                        color,
                        radius: s == visibleSeries.Count - 1 ? cornerRadius : 0f));

                    var label = isPercent
                        ? $"{LinearScale.FormatValue(raw)} ({FormatPercent(scaledVal)})"
                        : LinearScale.FormatValue(raw);
                    var tooltip = new ChartTooltipInfo(categories[c], visibleSeries[s].Name, label, bandCenter, top);
                    context.AddHitRegion(new ChartHitRegion(groupLeft, top, groupWidth, h, tooltip, visibleSeries[s].Name));
                }
            }
            else
            {
                var innerGap = visibleSeries.Count > 1 ? 2f : 0f;
                var barW = MathF.Max(2f, (groupWidth - innerGap * (visibleSeries.Count - 1)) / visibleSeries.Count);
                for (var s = 0; s < visibleSeries.Count; s++)
                {
                    var v = values[c, s];
                    var bx = groupLeft + s * (barW + innerGap);
                    var py = yScale.Map(v);
                    var top = MathF.Min(zeroY, py);
                    var h = MathF.Max(1f, MathF.Abs(zeroY - py));
                    var color = context.Token.GetSeriesColor(visibleSeries[s].ColorIndex);

                    context.AddLayer(ChartPathBuilder.CreateRectLayer(bx, top, barW, h, vw, vh, color, radius: cornerRadius));

                    var tooltip = new ChartTooltipInfo(
                        categories[c],
                        visibleSeries[s].Name,
                        LinearScale.FormatValue(v),
                        bx + barW * 0.5f,
                        top);
                    context.AddHitRegion(new ChartHitRegion(bx, top, barW, h, tooltip, visibleSeries[s].Name));
                }
            }
        }
    }
}
