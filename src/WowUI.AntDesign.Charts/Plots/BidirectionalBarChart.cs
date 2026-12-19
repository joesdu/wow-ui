using WowUI.Reactive;

namespace WowUI.AntDesign.Charts;

/// <summary>
/// Ant Design Charts BidirectionalBar plot rendering mirrored horizontal bars extending
/// leftward and rightward from a shared central vertical axis.
/// </summary>
public sealed class BidirectionalBarChart : ChartCanvasBase
{
    private readonly Signal<IReadOnlyList<ChartDatum>> _dataSig = new([]);
    private readonly Signal<string> _leftLabelSig = new("Left");
    private readonly Signal<string> _rightLabelSig = new("Right");
    private readonly Signal<float> _centerGapSig = new(14f);
    private readonly Signal<float> _cornerRadiusSig = new(2f);

    /// <summary>
    /// Paired bidirectional data: uses <see cref="ChartDatum.Value"/> for the left bar and
    /// <see cref="ChartDatum.SecondaryValue"/> for the right bar, or pairs two distinct series per category.
    /// </summary>
    public IReadOnlyList<ChartDatum> Data
    {
        get => _dataSig.Value;
        set => _dataSig.Value = value ?? [];
    }

    /// <summary>Legend label for the left-extending bars (default <c>"Left"</c>).</summary>
    public string LeftLabel
    {
        get => _leftLabelSig.Value;
        set => _leftLabelSig.Value = string.IsNullOrWhiteSpace(value) ? "Left" : value;
    }

    /// <summary>Legend label for the right-extending bars (default <c>"Right"</c>).</summary>
    public string RightLabel
    {
        get => _rightLabelSig.Value;
        set => _rightLabelSig.Value = string.IsNullOrWhiteSpace(value) ? "Right" : value;
    }

    /// <summary>Horizontal separation across the central axis spine (default <c>14</c>).</summary>
    public float CenterGap
    {
        get => _centerGapSig.Value;
        set => _centerGapSig.Value = float.IsFinite(value) ? Math.Clamp(value, 2f, 48f) : 14f;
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
        if (data.Count == 0)
        {
            return;
        }

        var leftLabel = LeftLabel;
        var rightLabel = RightLabel;
        var centerGap = CenterGap;
        var cornerRadius = CornerRadius;

        var categories = new List<string>();
        var catMap = new Dictionary<string, int>(StringComparer.Ordinal);
        var leftVals = new List<double>();
        var rightVals = new List<double>();

        // Detect whether data provides SecondaryValue or two distinct series names.
        var hasSecondary = false;
        string? firstSeries = null;
        string? secondSeries = null;
        for (var i = 0; i < data.Count; i++)
        {
            if (data[i].SecondaryValue.HasValue)
            {
                hasSecondary = true;
                break;
            }

            if (!string.IsNullOrEmpty(data[i].Series))
            {
                if (firstSeries is null) firstSeries = data[i].Series;
                else if (secondSeries is null && !string.Equals(firstSeries, data[i].Series, StringComparison.Ordinal))
                {
                    secondSeries = data[i].Series;
                }
            }
        }

        var effLeftLabel = !hasSecondary && firstSeries is not null ? firstSeries : leftLabel;
        var effRightLabel = !hasSecondary && secondSeries is not null ? secondSeries : rightLabel;

        for (var i = 0; i < data.Count; i++)
        {
            var d = data[i];
            if (!catMap.TryGetValue(d.Category, out var idx))
            {
                idx = categories.Count;
                catMap[d.Category] = idx;
                categories.Add(d.Category);
                leftVals.Add(0.0);
                rightVals.Add(0.0);
            }

            if (hasSecondary || secondSeries is null)
            {
                if (double.IsFinite(d.Value)) leftVals[idx] = Math.Abs(d.Value);
                if (d.SecondaryValue.HasValue && double.IsFinite(d.SecondaryValue.Value))
                {
                    rightVals[idx] = Math.Abs(d.SecondaryValue.Value);
                }
            }
            else
            {
                var v = double.IsFinite(d.Value) ? Math.Abs(d.Value) : 0.0;
                if (string.Equals(d.Series, effLeftLabel, StringComparison.Ordinal))
                {
                    leftVals[idx] = v;
                }
                else
                {
                    rightVals[idx] = v;
                }
            }
        }

        context.YAxisIsCategorical = true;
        for (var i = 0; i < categories.Count; i++)
        {
            context.AddYAxisLabel(categories[i]);
        }

        var leftColor = context.Token.GetSeriesColor(0);
        var rightColor = context.Token.GetSeriesColor(1);
        context.RegisterLegendItem(effLeftLabel, effLeftLabel, leftColor);
        context.RegisterLegendItem(effRightLabel, effRightLabel, rightColor);

        var maxVal = 0.0;
        for (var i = 0; i < categories.Count; i++)
        {
            if (context.IsSeriesVisible(effLeftLabel) && leftVals[i] > maxVal) maxVal = leftVals[i];
            if (context.IsSeriesVisible(effRightLabel) && rightVals[i] > maxVal) maxVal = rightVals[i];
        }

        if (maxVal <= 1e-12)
        {
            maxVal = 1.0;
        }

        var plot = context.PlotBounds;
        var vw = context.CanvasWidth;
        var vh = context.CanvasHeight;
        var halfWidth = MathF.Max(8f, (plot.Width - centerGap) * 0.5f);
        var leftSpine = plot.CenterX - centerGap * 0.5f;
        var rightSpine = plot.CenterX + centerGap * 0.5f;
        var yScale = new BandScale(categories, plot.Top, plot.Bottom, paddingInner: 0.25f, paddingOuter: 0.15f);
        var barH = MathF.Max(3f, yScale.Bandwidth * 0.72f);

        // Draw center axis spines & symmetric gridlines
        if (context.ShowGrid)
        {
            for (var step = 1; step <= 3; step++)
            {
                var dx = halfWidth * (step / 3f);
                Span<(float X, float Y)> lGrid = [(leftSpine - dx, plot.Top), (leftSpine - dx, plot.Bottom)];
                Span<(float X, float Y)> rGrid = [(rightSpine + dx, plot.Top), (rightSpine + dx, plot.Bottom)];
                context.AddLayer(ChartPathBuilder.CreateLineLayer(lGrid, vw, vh, context.Token.GridLineColor, context.Token.GridLineWidth));
                context.AddLayer(ChartPathBuilder.CreateLineLayer(rGrid, vw, vh, context.Token.GridLineColor, context.Token.GridLineWidth));
            }
        }

        if (context.ShowAxes)
        {
            Span<(float X, float Y)> spinePts = [(plot.CenterX, plot.Top), (plot.CenterX, plot.Bottom)];
            context.AddLayer(ChartPathBuilder.CreateLineLayer(spinePts, vw, vh, context.Token.AxisLineColor, context.Token.AxisLineWidth));
            context.AddXAxisLabel(LinearScale.FormatValue(maxVal));
            context.AddXAxisLabel("0");
            context.AddXAxisLabel(LinearScale.FormatValue(maxVal));
        }

        for (var i = 0; i < categories.Count; i++)
        {
            var cy = yScale.GetCenter(i);
            var by = cy - barH * 0.5f;

            if (context.IsSeriesVisible(effLeftLabel) && leftVals[i] > 0.0)
            {
                var w = MathF.Max(2f, (float)(leftVals[i] / maxVal) * halfWidth);
                var bx = leftSpine - w;
                context.AddLayer(ChartPathBuilder.CreateRectLayer(bx, by, w, barH, vw, vh, leftColor, cornerRadius));
                var tip = new ChartTooltipInfo(categories[i], effLeftLabel, LinearScale.FormatValue(leftVals[i]), bx, cy);
                context.AddHitRegion(new ChartHitRegion(bx, by, w, barH, tip, effLeftLabel));
            }

            if (context.IsSeriesVisible(effRightLabel) && rightVals[i] > 0.0)
            {
                var w = MathF.Max(2f, (float)(rightVals[i] / maxVal) * halfWidth);
                var bx = rightSpine;
                context.AddLayer(ChartPathBuilder.CreateRectLayer(bx, by, w, barH, vw, vh, rightColor, cornerRadius));
                var tip = new ChartTooltipInfo(categories[i], effRightLabel, LinearScale.FormatValue(rightVals[i]), bx + w, cy);
                context.AddHitRegion(new ChartHitRegion(bx, by, w, barH, tip, effRightLabel));
            }
        }
    }
}
