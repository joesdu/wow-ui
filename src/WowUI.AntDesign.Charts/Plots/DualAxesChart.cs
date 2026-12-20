using WowUI.Reactive;

namespace WowUI.AntDesign.Charts;

/// <summary>
/// Ant Design Charts DualAxes plot combining an independent left Y-axis series (column or line)
/// and an independent right Y-axis line series over a shared categorical X axis.
/// </summary>
public sealed class DualAxesChart : ChartCanvasBase
{
    private readonly Signal<IReadOnlyList<ChartDatum>> _leftDataSig = new([]);
    private readonly Signal<IReadOnlyList<ChartDatum>> _rightDataSig = new([]);
    private readonly Signal<IReadOnlyList<ChartDatum>> _dataSig = new([]);
    private readonly Signal<bool> _leftAsLineSig = new(false);
    private readonly Signal<bool> _smoothRightSig = new(true);
    private readonly Signal<string> _leftSeriesNameSig = new("Primary");
    private readonly Signal<string> _rightSeriesNameSig = new("Secondary");

    /// <summary>Primary (left Y-axis) data points.</summary>
    public IReadOnlyList<ChartDatum> LeftData
    {
        get => _leftDataSig.Value;
        set => _leftDataSig.Value = value ?? [];
    }

    /// <summary>Secondary (right Y-axis) data points.</summary>
    public IReadOnlyList<ChartDatum> RightData
    {
        get => _rightDataSig.Value;
        set => _rightDataSig.Value = value ?? [];
    }

    /// <summary>
    /// Optional combined data fallback where <see cref="ChartDatum.Value"/> feeds the left axis
    /// and <see cref="ChartDatum.SecondaryValue"/> feeds the right axis when <see cref="LeftData"/>/<see cref="RightData"/> are empty.
    /// </summary>
    public IReadOnlyList<ChartDatum> Data
    {
        get => _dataSig.Value;
        set => _dataSig.Value = value ?? [];
    }

    /// <summary>When <see langword="true"/>, renders the left axis series as a line instead of columns.</summary>
    public bool LeftAsLine
    {
        get => _leftAsLineSig.Value;
        set => _leftAsLineSig.Value = value;
    }

    /// <summary>Whether the right axis line uses Catmull-Rom smooth spline interpolation (default <see langword="true"/>).</summary>
    public bool SmoothRight
    {
        get => _smoothRightSig.Value;
        set => _smoothRightSig.Value = value;
    }

    /// <summary>Legend label for the left axis series.</summary>
    public string LeftSeriesName
    {
        get => _leftSeriesNameSig.Value;
        set => _leftSeriesNameSig.Value = string.IsNullOrWhiteSpace(value) ? "Primary" : value;
    }

    /// <summary>Legend label for the right axis series.</summary>
    public string RightSeriesName
    {
        get => _rightSeriesNameSig.Value;
        set => _rightSeriesNameSig.Value = string.IsNullOrWhiteSpace(value) ? "Secondary" : value;
    }

    /// <inheritdoc />
    protected override (float Left, float Top, float Right, float Bottom) GetPlotPadding()
        => ShowAxes ? (32f, 16f, 32f, 22f) : (10f, 10f, 10f, 10f);

    /// <inheritdoc />
    protected override ChartHoverSnapMode HoverSnapMode => ChartHoverSnapMode.NearestXInPlot;

    /// <inheritdoc />
    protected override void BuildChart(ChartRenderContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        var leftData = LeftData;
        var rightData = RightData;
        var combined = Data;
        var leftAsLine = LeftAsLine;
        var smoothRight = SmoothRight;
        var leftName = LeftSeriesName;
        var rightName = RightSeriesName;

        ChartPathBuilder.AppendCartesianChrome(context, horizontalGridLines: 4);

        var plot = context.PlotBounds;
        var vw = context.CanvasWidth;
        var vh = context.CanvasHeight;

        // Draw right-side Y axis spine when axes are visible.
        if (context.ShowAxes)
        {
            Span<(float X, float Y)> rightAxisPts = [(plot.Right, plot.Top), (plot.Right, plot.Bottom)];
            context.AddLayer(ChartPathBuilder.CreateLineLayer(
                rightAxisPts,
                vw,
                vh,
                context.Token.AxisLineColor,
                context.Token.AxisLineWidth));
        }

        // Resolve left/right sequences from explicit LeftData/RightData or unified Data fallback.
        var leftPts = new List<(string Category, double Value)>();
        var rightPts = new List<(string Category, double Value)>();
        var categories = new List<string>();
        var catSet = new HashSet<string>(StringComparer.Ordinal);

        if (leftData.Count > 0 || rightData.Count > 0)
        {
            for (var i = 0; i < leftData.Count; i++)
            {
                var d = leftData[i];
                if (catSet.Add(d.Category)) categories.Add(d.Category);
                if (double.IsFinite(d.Value)) leftPts.Add((d.Category, d.Value));
            }

            for (var i = 0; i < rightData.Count; i++)
            {
                var d = rightData[i];
                if (catSet.Add(d.Category)) categories.Add(d.Category);
                if (double.IsFinite(d.Value)) rightPts.Add((d.Category, d.Value));
            }
        }
        else if (combined.Count > 0)
        {
            for (var i = 0; i < combined.Count; i++)
            {
                var d = combined[i];
                if (catSet.Add(d.Category)) categories.Add(d.Category);
                if (double.IsFinite(d.Value)) leftPts.Add((d.Category, d.Value));
                if (d.SecondaryValue.HasValue && double.IsFinite(d.SecondaryValue.Value))
                {
                    rightPts.Add((d.Category, d.SecondaryValue.Value));
                }
            }
        }

        if (categories.Count == 0)
        {
            return;
        }

        for (var i = 0; i < categories.Count; i++)
        {
            context.AddXAxisLabel(categories[i]);
        }

        var leftColor = context.Token.GetSeriesColor(0);
        var rightColor = context.Token.GetSeriesColor(1);
        context.RegisterLegendItem(leftName, leftName, leftColor);
        context.RegisterLegendItem(rightName, rightName, rightColor);

        var xScale = new BandScale(categories, plot.Left, plot.Right, paddingInner: 0.25f, paddingOuter: 0.15f);

        // Independent left Y scale
        if (leftPts.Count > 0 && context.IsSeriesVisible(leftName))
        {
            var lMin = double.PositiveInfinity;
            var lMax = double.NegativeInfinity;
            for (var i = 0; i < leftPts.Count; i++)
            {
                if (leftPts[i].Value < lMin) lMin = leftPts[i].Value;
                if (leftPts[i].Value > lMax) lMax = leftPts[i].Value;
            }

            var leftScale = LinearScale.CreateNice(lMin, lMax, plot.Bottom, plot.Top, includeZero: true);
            var ticks = leftScale.GenerateTicks(5);
            for (var i = 0; i < ticks.Length; i++)
            {
                context.AddYAxisLabel(LinearScale.FormatValue(ticks[i]));
            }

            if (leftAsLine)
            {
                var lineCoords = new (float X, float Y)[leftPts.Count];
                for (var i = 0; i < leftPts.Count; i++)
                {
                    var cx = xScale.GetCenter(xScale.IndexOf(leftPts[i].Category));
                    var cy = leftScale.Map(leftPts[i].Value);
                    lineCoords[i] = (cx, cy);
                }

                context.AddLayer(ChartPathBuilder.CreateLineLayer(lineCoords, vw, vh, leftColor, 2f));
                for (var i = 0; i < leftPts.Count; i++)
                {
                    var (cx, cy) = lineCoords[i];
                    context.AddLayer(ChartPathBuilder.CreateCircleLayer(cx, cy, 3.5f, vw, vh, leftColor, context.Token.PlotBackgroundColor, 1.5f));
                    var tip = new ChartTooltipInfo(leftPts[i].Category, leftName, LinearScale.FormatValue(leftPts[i].Value), cx, cy);
                    context.AddPointHitRegion(cx, cy, 12f, tip, leftName);
                }
            }
            else
            {
                var zeroY = leftScale.Map(0.0);
                var barW = MathF.Max(4f, xScale.Bandwidth * 0.56f);
                for (var i = 0; i < leftPts.Count; i++)
                {
                    var cx = xScale.GetCenter(xScale.IndexOf(leftPts[i].Category));
                    var py = leftScale.Map(leftPts[i].Value);
                    var top = MathF.Min(zeroY, py);
                    var h = MathF.Max(1f, MathF.Abs(zeroY - py));
                    var bx = cx - barW * 0.5f;
                    context.AddLayer(ChartPathBuilder.CreateRectLayer(bx, top, barW, h, vw, vh, leftColor, radius: 2f));
                    var tip = new ChartTooltipInfo(leftPts[i].Category, leftName, LinearScale.FormatValue(leftPts[i].Value), cx, top);
                    context.AddHitRegion(new ChartHitRegion(bx, top, barW, h, tip, leftName));
                }
            }
        }

        // Independent right Y scale
        if (rightPts.Count > 0 && context.IsSeriesVisible(rightName))
        {
            var rMin = double.PositiveInfinity;
            var rMax = double.NegativeInfinity;
            for (var i = 0; i < rightPts.Count; i++)
            {
                if (rightPts[i].Value < rMin) rMin = rightPts[i].Value;
                if (rightPts[i].Value > rMax) rMax = rightPts[i].Value;
            }

            var rightScale = LinearScale.CreateNice(rMin, rMax, plot.Bottom, plot.Top, includeZero: false);
            var coords = new (float X, float Y)[rightPts.Count];
            for (var i = 0; i < rightPts.Count; i++)
            {
                var cx = xScale.GetCenter(xScale.IndexOf(rightPts[i].Category));
                var cy = rightScale.Map(rightPts[i].Value);
                coords[i] = (cx, cy);
            }

            context.AddLayer(ChartPathBuilder.CreateLineLayer(coords, vw, vh, rightColor, 2.2f, smooth: smoothRight));
            for (var i = 0; i < rightPts.Count; i++)
            {
                var (cx, cy) = coords[i];
                context.AddLayer(ChartPathBuilder.CreateCircleLayer(cx, cy, 3.8f, vw, vh, rightColor, context.Token.PlotBackgroundColor, 1.5f));
                var tip = new ChartTooltipInfo(rightPts[i].Category, rightName, LinearScale.FormatValue(rightPts[i].Value), cx, cy);
                context.AddPointHitRegion(cx, cy, 12f, tip, rightName);
            }
        }
    }
}
