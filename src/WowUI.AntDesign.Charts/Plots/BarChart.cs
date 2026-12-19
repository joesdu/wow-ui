using WowUI.Reactive;

namespace WowUI.AntDesign.Charts;

/// <summary>
/// Ant Design Charts horizontal Bar plot supporting grouped, stacked (<see cref="IsStack"/>),
/// and 100%-normalized (<see cref="IsPercent"/>) horizontal bars.
/// </summary>
public sealed class BarChart : ChartCanvasBase
{
    private readonly Signal<IReadOnlyList<ChartDatum>> _dataSig = new([]);
    private readonly Signal<bool> _isStackSig = new(false);
    private readonly Signal<bool> _isPercentSig = new(false);
    private readonly Signal<float> _barWidthRatioSig = new(0.65f);
    private readonly Signal<float> _cornerRadiusSig = new(2f);

    /// <summary>Categorical bar values across one or more series.</summary>
    public IReadOnlyList<ChartDatum> Data
    {
        get => _dataSig.Value;
        set => _dataSig.Value = value ?? [];
    }

    /// <summary>Whether multiple series stack horizontally per category.</summary>
    public bool IsStack
    {
        get => _isStackSig.Value;
        set => _isStackSig.Value = value;
    }

    /// <summary>Whether stacked horizontal bars normalize to 0..100%.</summary>
    public bool IsPercent
    {
        get => _isPercentSig.Value;
        set => _isPercentSig.Value = value;
    }

    /// <summary>Fraction of each category band occupied by bars (default <c>0.65</c>).</summary>
    public float BarWidthRatio
    {
        get => _barWidthRatioSig.Value;
        set => _barWidthRatioSig.Value = float.IsFinite(value) ? Math.Clamp(value, 0.15f, 0.95f) : 0.65f;
    }

    /// <summary>Bar corner radius in logical pixels (default <c>2</c>).</summary>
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
        var widthRatio = BarWidthRatio;
        var cornerRadius = CornerRadius;

        ChartPathBuilder.AppendCartesianChrome(context, horizontalGridLines: 0, verticalGridLines: 4);
        if (data.Count == 0)
        {
            return;
        }

        var (categories, seriesNames) = ExtractCategoriesAndSeries(data);
        if (categories.Count == 0)
        {
            return;
        }

        context.YAxisIsCategorical = true;
        for (var c = 0; c < categories.Count; c++)
        {
            context.AddYAxisLabel(categories[c]);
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
        var yScale = new BandScale(categories, plot.Top, plot.Bottom, paddingInner: 0.25f, paddingOuter: 0.15f);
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
            var cIdx = yScale.IndexOf(d.Category);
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

        var xScale = isPercent
            ? new LinearScale(0.0, 1.0, plot.Left, plot.Right)
            : LinearScale.CreateNice(minVal, maxVal, plot.Left, plot.Right, includeZero: true);

        var xTicks = xScale.GenerateTicks(5);
        for (var i = 0; i < xTicks.Length; i++)
        {
            context.AddXAxisLabel(isPercent ? FormatPercent(xTicks[i]) : LinearScale.FormatValue(xTicks[i]));
        }

        var vw = context.CanvasWidth;
        var vh = context.CanvasHeight;
        var zeroX = xScale.Map(0.0);
        var groupH = MathF.Max(2f, yScale.Bandwidth * widthRatio);

        for (var c = 0; c < categories.Count; c++)
        {
            var bandCenter = yScale.GetCenter(c);
            var groupTop = bandCenter - groupH * 0.5f;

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

                    var scaled = isPercent ? Math.Abs(raw) / catTotals[c] : raw;
                    double x0Val;
                    double x1Val;
                    if (scaled >= 0.0)
                    {
                        x0Val = posAcc;
                        x1Val = posAcc + scaled;
                        posAcc = x1Val;
                    }
                    else
                    {
                        x0Val = negAcc;
                        x1Val = negAcc + scaled;
                        negAcc = x1Val;
                    }

                    var px0 = xScale.Map(x0Val);
                    var px1 = xScale.Map(x1Val);
                    var left = MathF.Min(px0, px1);
                    var w = MathF.Max(1f, MathF.Abs(px1 - px0));
                    var color = context.Token.GetSeriesColor(visibleSeries[s].ColorIndex);

                    context.AddLayer(ChartPathBuilder.CreateRectLayer(
                        left,
                        groupTop,
                        w,
                        groupH,
                        vw,
                        vh,
                        color,
                        radius: s == visibleSeries.Count - 1 ? cornerRadius : 0f));

                    var label = isPercent
                        ? $"{LinearScale.FormatValue(raw)} ({FormatPercent(scaled)})"
                        : LinearScale.FormatValue(raw);
                    var tooltip = new ChartTooltipInfo(categories[c], visibleSeries[s].Name, label, left + w, bandCenter);
                    context.AddHitRegion(new ChartHitRegion(left, groupTop, w, groupH, tooltip, visibleSeries[s].Name));
                }
            }
            else
            {
                var innerGap = visibleSeries.Count > 1 ? 2f : 0f;
                var barH = MathF.Max(2f, (groupH - innerGap * (visibleSeries.Count - 1)) / visibleSeries.Count);
                for (var s = 0; s < visibleSeries.Count; s++)
                {
                    var v = values[c, s];
                    var by = groupTop + s * (barH + innerGap);
                    var px = xScale.Map(v);
                    var left = MathF.Min(zeroX, px);
                    var w = MathF.Max(1f, MathF.Abs(px - zeroX));
                    var color = context.Token.GetSeriesColor(visibleSeries[s].ColorIndex);

                    context.AddLayer(ChartPathBuilder.CreateRectLayer(left, by, w, barH, vw, vh, color, radius: cornerRadius));

                    var tooltip = new ChartTooltipInfo(
                        categories[c],
                        visibleSeries[s].Name,
                        LinearScale.FormatValue(v),
                        left + w,
                        by + barH * 0.5f);
                    context.AddHitRegion(new ChartHitRegion(left, by, w, barH, tooltip, visibleSeries[s].Name));
                }
            }
        }
    }
}
