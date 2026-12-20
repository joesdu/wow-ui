using WowUI.Reactive;

namespace WowUI.AntDesign.Charts;

/// <summary>
/// Ant Design Charts Pie and Donut plot rendering smooth cubic-Bezier angular wedges
/// controlled by <see cref="InnerRadius"/> (<c>0</c> = Pie, <c>0 &lt; r &lt;= 0.9</c> = Donut).
/// </summary>
public sealed class PieChart : ChartCanvasBase
{
    private readonly Signal<IReadOnlyList<ChartDatum>> _dataSig = new([]);
    private readonly Signal<float> _innerRadiusSig = new(0f);
    private readonly Signal<float> _radiusSig = new(0.84f);
    private readonly Signal<float> _startAngleDegSig = new(-90f);
    private readonly Signal<float> _padAngleDegSig = new(0.8f);

    /// <summary>Initializes a <see cref="PieChart"/> with axes and grid disabled by default.</summary>
    public PieChart()
    {
        ShowAxes = false;
        ShowGrid = false;
    }

    /// <summary>Slice categories and positive numeric magnitudes.</summary>
    public IReadOnlyList<ChartDatum> Data
    {
        get => _dataSig.Value;
        set => _dataSig.Value = value ?? [];
    }

    /// <summary>Inner cutout radius ratio in <c>[0, 0.9]</c> (<c>0</c> = solid pie, &gt;<c>0</c> = donut).</summary>
    public float InnerRadius
    {
        get => _innerRadiusSig.Value;
        set => _innerRadiusSig.Value = float.IsFinite(value) ? Math.Clamp(value, 0f, 0.9f) : 0f;
    }

    /// <summary>Outer radius fraction of the available plot half-extent in <c>[0.2, 0.98]</c> (default <c>0.84</c>).</summary>
    public float Radius
    {
        get => _radiusSig.Value;
        set => _radiusSig.Value = float.IsFinite(value) ? Math.Clamp(value, 0.2f, 0.98f) : 0.84f;
    }

    /// <summary>Start angle in degrees (default <c>-90</c> = 12 o'clock).</summary>
    public float StartAngleDeg
    {
        get => _startAngleDegSig.Value;
        set => _startAngleDegSig.Value = float.IsFinite(value) ? value : -90f;
    }

    /// <summary>Angular padding gap in degrees between adjacent slices (default <c>0.8</c>).</summary>
    public float PadAngleDeg
    {
        get => _padAngleDegSig.Value;
        set => _padAngleDegSig.Value = float.IsFinite(value) ? Math.Clamp(value, 0f, 8f) : 0.8f;
    }

    /// <inheritdoc />
    protected override (float Left, float Top, float Right, float Bottom) GetPlotPadding() => (12f, 12f, 12f, 12f);

    /// <inheritdoc />
    protected override void BuildChart(ChartRenderContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        var data = Data;
        if (data.Count == 0)
        {
            return;
        }

        var innerRatio = InnerRadius;
        var radiusRatio = Radius;
        var startDeg = StartAngleDeg;
        var padDeg = PadAngleDeg;

        var visibleSlices = new List<(string Category, double Value, int ColorIndex)>(data.Count);
        var total = 0.0;
        for (var i = 0; i < data.Count; i++)
        {
            var d = data[i];
            var key = string.IsNullOrEmpty(d.Category) ? $"Slice {i + 1}" : d.Category;
            var color = context.Token.GetSeriesColor(i);
            context.RegisterLegendItem(key, key, color);
            if (!context.IsSeriesVisible(key))
            {
                continue;
            }

            var val = double.IsFinite(d.Value) ? Math.Max(0.0, d.Value) : 0.0;
            if (val <= 0.0)
            {
                continue;
            }

            visibleSlices.Add((key, val, i));
            total += val;
        }

        if (visibleSlices.Count == 0 || total <= 1e-12)
        {
            return;
        }

        var plot = context.PlotBounds;
        var outerR = MathF.Min(plot.Width, plot.Height) * 0.5f * radiusRatio;
        var innerR = outerR * innerRatio;
        var polar = new PolarCoordinate(plot.CenterX, plot.CenterY, innerR, outerR, startDeg, 360f);
        var vw = context.CanvasWidth;
        var vh = context.CanvasHeight;

        var effectivePad = visibleSlices.Count > 1 ? padDeg : 0f;
        var currentAngle = startDeg;

        for (var i = 0; i < visibleSlices.Count; i++)
        {
            var (category, value, colorIdx) = visibleSlices[i];
            var fraction = value / total;
            var rawSweep = (float)(fraction * 360.0);
            var sweep = MathF.Max(0.2f, rawSweep - effectivePad);
            var color = context.Token.GetSeriesColor(colorIdx);

            context.AddLayer(ChartPathBuilder.CreateArcWedgeLayer(
                polar.CenterX,
                polar.CenterY,
                innerR,
                outerR,
                currentAngle + effectivePad * 0.5f,
                sweep,
                vw,
                vh,
                color,
                strokeColor: context.Token.PlotBackgroundColor,
                strokeWidth: visibleSlices.Count > 1 ? 1.2f : 0f));

            var midAngle = currentAngle + rawSweep * 0.5f;
            var midR = innerR + (outerR - innerR) * 0.6f;
            var (hx, hy) = polar.ToCartesianDegrees(midAngle, midR);
            var hitR = MathF.Max(10f, MathF.Min((outerR - innerR) * 0.45f, outerR * (float)(fraction * Math.PI)));
            var formatted = $"{LinearScale.FormatValue(value)} ({FormatPercent(fraction)})";
            var tooltip = new ChartTooltipInfo(category, category, formatted, hx, hy);
            context.AddPolarHitRegion(
                polar.CenterX,
                polar.CenterY,
                innerR,
                outerR,
                currentAngle + effectivePad * 0.5f,
                sweep,
                hx,
                hy,
                hitR,
                tooltip,
                category);

            currentAngle += rawSweep;
        }
    }
}
