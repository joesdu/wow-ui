using WowUI.Reactive;

namespace WowUI.AntDesign.Charts;

/// <summary>
/// Ant Design Charts Waterfall plot rendering cumulative floating step columns with positive,
/// negative, and optional final Total semantic colors connected by horizontal dashed guide lines.
/// </summary>
public sealed class WaterfallChart : ChartCanvasBase
{
    private readonly Signal<IReadOnlyList<ChartDatum>> _dataSig = new([]);
    private readonly Signal<bool> _showTotalSig = new(true);
    private readonly Signal<string> _totalLabelSig = new("Total");
    private readonly Signal<float> _columnWidthRatioSig = new(0.58f);
    private readonly Signal<bool> _showConnectorsSig = new(true);

    /// <summary>Sequential delta entries accumulating left to right.</summary>
    public IReadOnlyList<ChartDatum> Data
    {
        get => _dataSig.Value;
        set => _dataSig.Value = value ?? [];
    }

    /// <summary>Whether a summary total bar is appended at the right edge (default <see langword="true"/>).</summary>
    public bool ShowTotal
    {
        get => _showTotalSig.Value;
        set => _showTotalSig.Value = value;
    }

    /// <summary>Category label for the summary total bar (default <c>"Total"</c>).</summary>
    public string TotalLabel
    {
        get => _totalLabelSig.Value;
        set => _totalLabelSig.Value = string.IsNullOrWhiteSpace(value) ? "Total" : value;
    }

    /// <summary>Fraction of each band occupied by waterfall bar width (default <c>0.58</c>).</summary>
    public float ColumnWidthRatio
    {
        get => _columnWidthRatioSig.Value;
        set => _columnWidthRatioSig.Value = float.IsFinite(value) ? Math.Clamp(value, 0.2f, 0.9f) : 0.58f;
    }

    /// <summary>Whether dashed connector lines link successive floating bars (default <see langword="true"/>).</summary>
    public bool ShowConnectors
    {
        get => _showConnectorsSig.Value;
        set => _showConnectorsSig.Value = value;
    }

    /// <inheritdoc />
    protected override void BuildChart(ChartRenderContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        var data = Data;
        var showTotal = ShowTotal;
        var totalLabel = TotalLabel;
        var widthRatio = ColumnWidthRatio;
        var showConnectors = ShowConnectors;

        ChartPathBuilder.AppendCartesianChrome(context, horizontalGridLines: 4);
        context.RegisterLegendItem("Increase", "Increase", context.Token.RisingColor);
        context.RegisterLegendItem("Decrease", "Decrease", context.Token.FallingColor);
        if (showTotal)
        {
            context.RegisterLegendItem("Total", totalLabel, context.Token.NeutralColor);
        }

        if (data.Count == 0)
        {
            return;
        }

        var steps = new List<(string Label, double Start, double End, double Delta, string Kind)>(data.Count + 1);
        var categories = new List<string>(data.Count + 1);
        var running = 0.0;
        var minVal = 0.0;
        var maxVal = 0.0;

        for (var i = 0; i < data.Count; i++)
        {
            var d = data[i];
            var delta = double.IsFinite(d.Value) ? d.Value : 0.0;
            var start = running;
            var end = running + delta;
            running = end;
            var kind = delta >= 0.0 ? "Increase" : "Decrease";
            steps.Add((d.Category, start, end, delta, kind));
            categories.Add(d.Category);
            context.AddXAxisLabel(d.Category);

            minVal = Math.Min(minVal, Math.Min(start, end));
            maxVal = Math.Max(maxVal, Math.Max(start, end));
        }

        if (showTotal)
        {
            steps.Add((totalLabel, 0.0, running, running, "Total"));
            categories.Add(totalLabel);
            context.AddXAxisLabel(totalLabel);
            minVal = Math.Min(minVal, running);
            maxVal = Math.Max(maxVal, running);
        }

        var plot = context.PlotBounds;
        var xScale = new BandScale(categories, plot.Left, plot.Right, paddingInner: 0.25f, paddingOuter: 0.15f);
        var yScale = LinearScale.CreateNice(minVal, maxVal, plot.Bottom, plot.Top, includeZero: true);
        var yTicks = yScale.GenerateTicks(5);
        for (var i = 0; i < yTicks.Length; i++)
        {
            context.AddYAxisLabel(LinearScale.FormatValue(yTicks[i]));
        }

        var vw = context.CanvasWidth;
        var vh = context.CanvasHeight;
        var barW = MathF.Max(4f, xScale.Bandwidth * widthRatio);

        for (var i = 0; i < steps.Count; i++)
        {
            var (label, start, end, delta, kind) = steps[i];
            if (!context.IsSeriesVisible(kind))
            {
                continue;
            }

            var cx = xScale.GetCenter(i);
            var bx = cx - barW * 0.5f;
            var pyStart = yScale.Map(start);
            var pyEnd = yScale.Map(end);
            var top = MathF.Min(pyStart, pyEnd);
            var h = MathF.Max(2f, MathF.Abs(pyEnd - pyStart));
            var color = kind switch
            {
                "Increase" => context.Token.RisingColor,
                "Decrease" => context.Token.FallingColor,
                _ => context.Token.NeutralColor
            };

            context.AddLayer(ChartPathBuilder.CreateRectLayer(bx, top, barW, h, vw, vh, color, radius: 2f));

            if (showConnectors && i + 1 < steps.Count)
            {
                var nextCx = xScale.GetCenter(i + 1);
                var nextBx = nextCx - barW * 0.5f;
                context.AddLayer(ChartPathBuilder.CreateDashedLineLayer(
                    bx + barW,
                    pyEnd,
                    nextBx,
                    pyEnd,
                    vw,
                    vh,
                    context.Token.AxisLineColor,
                    strokeWidth: 1f,
                    dashLength: 3f,
                    gapLength: 2f));
            }

            var sign = delta > 0.0 && !string.Equals(kind, "Total", StringComparison.Ordinal) ? "+" : string.Empty;
            var formatted = string.Equals(kind, "Total", StringComparison.Ordinal)
                ? LinearScale.FormatValue(end)
                : $"{sign}{LinearScale.FormatValue(delta)} (Total {LinearScale.FormatValue(end)})";
            var tip = new ChartTooltipInfo(label, kind, formatted, cx, top);
            context.AddHitRegion(new ChartHitRegion(bx, top, barW, h, tip, kind));
        }
    }
}
