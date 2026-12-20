using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.AntDesign.Charts;

/// <summary>
/// Ant Design Charts RadialBar plot rendering concentric partial circular bar arcs from inner
/// to outer radius with faint track rings and rounded active value sweeps.
/// </summary>
public sealed class RadialBarChart : ChartCanvasBase
{
    private readonly Signal<IReadOnlyList<ChartDatum>> _dataSig = new([]);
    private readonly Signal<float> _innerRadiusRatioSig = new(0.22f);
    private readonly Signal<float> _maxAngleDegSig = new(270f);
    private readonly Signal<float> _startAngleDegSig = new(-90f);
    private readonly Signal<float> _barGapRatioSig = new(0.30f);

    /// <summary>Initializes a <see cref="RadialBarChart"/> with Cartesian axes and grid disabled by default.</summary>
    public RadialBarChart()
    {
        ShowAxes = false;
        ShowGrid = false;
    }

    /// <summary>Categorical items mapped onto concentric circular bar rings.</summary>
    public IReadOnlyList<ChartDatum> Data
    {
        get => _dataSig.Value;
        set => _dataSig.Value = value ?? [];
    }

    /// <summary>Inner empty center radius ratio in <c>[0.1, 0.7]</c> (default <c>0.22</c>).</summary>
    public float InnerRadiusRatio
    {
        get => _innerRadiusRatioSig.Value;
        set => _innerRadiusRatioSig.Value = float.IsFinite(value) ? Math.Clamp(value, 0.1f, 0.7f) : 0.22f;
    }

    /// <summary>Maximum angular sweep in degrees for the largest value (default <c>270°</c>).</summary>
    public float MaxAngleDeg
    {
        get => _maxAngleDegSig.Value;
        set => _maxAngleDegSig.Value = float.IsFinite(value) ? Math.Clamp(value, 60f, 355f) : 270f;
    }

    /// <summary>Starting angle in degrees (default <c>-90°</c> = 12 o'clock).</summary>
    public float StartAngleDeg
    {
        get => _startAngleDegSig.Value;
        set => _startAngleDegSig.Value = float.IsFinite(value) ? value : -90f;
    }

    /// <summary>Fraction of each radial ring reserved for spacing gap (default <c>0.30</c>).</summary>
    public float BarGapRatio
    {
        get => _barGapRatioSig.Value;
        set => _barGapRatioSig.Value = float.IsFinite(value) ? Math.Clamp(value, 0.1f, 0.7f) : 0.30f;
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

        var innerRatio = InnerRadiusRatio;
        var maxAngle = MaxAngleDeg;
        var startDeg = StartAngleDeg;
        var gapRatio = BarGapRatio;

        var visible = new List<(string Category, double Value, int ColorIdx)>(data.Count);
        var maxVal = 0.0;
        for (var i = 0; i < data.Count; i++)
        {
            var d = data[i];
            var key = string.IsNullOrEmpty(d.Category) ? $"Ring {i + 1}" : d.Category;
            context.RegisterLegendItem(key, key, context.Token.GetSeriesColor(i));
            if (!context.IsSeriesVisible(key))
            {
                continue;
            }

            var v = double.IsFinite(d.Value) ? Math.Max(0.0, d.Value) : 0.0;
            visible.Add((key, v, i));
            if (v > maxVal) maxVal = v;
        }

        if (visible.Count == 0 || maxVal <= 1e-12)
        {
            return;
        }

        var plot = context.PlotBounds;
        var vw = context.CanvasWidth;
        var vh = context.CanvasHeight;
        var outerR = MathF.Max(18f, MathF.Min(plot.Width, plot.Height) * 0.46f);
        var innerR = outerR * innerRatio;
        var stepR = (outerR - innerR) / visible.Count;
        var strokeW = MathF.Max(3f, stepR * (1f - gapRatio));
        var polar = new PolarCoordinate(plot.CenterX, plot.CenterY, innerR, outerR, startDeg, maxAngle);

        for (var i = 0; i < visible.Count; i++)
        {
            var (cat, val, colorIdx) = visible[i];
            var r = innerR + (i + 0.5f) * stepR;
            var color = context.Token.GetSeriesColor(colorIdx);

            // Background faint guide track
            context.AddLayer(ChartPathBuilder.CreateArcStrokeLayer(
                polar.CenterX,
                polar.CenterY,
                r,
                startDeg,
                maxAngle,
                vw,
                vh,
                context.Token.GridLineColor,
                strokeW,
                VectorStrokeCap.Round));

            var sweep = (float)((val / maxVal) * maxAngle);
            if (sweep > 0.3f)
            {
                context.AddLayer(ChartPathBuilder.CreateArcStrokeLayer(
                    polar.CenterX,
                    polar.CenterY,
                    r,
                    startDeg,
                    sweep,
                    vw,
                    vh,
                    color,
                    strokeW,
                    VectorStrokeCap.Round));
            }

            var midAngle = startDeg + sweep * 0.5f;
            var (hx, hy) = polar.ToCartesianDegrees(midAngle, r);
            var tip = new ChartTooltipInfo(cat, cat, LinearScale.FormatValue(val), hx, hy);
            var halfBand = MathF.Max(5f, strokeW * 0.65f);
            context.AddPolarHitRegion(
                polar.CenterX,
                polar.CenterY,
                MathF.Max(0f, r - halfBand),
                r + halfBand,
                startDeg,
                MathF.Max(6f, sweep),
                hx,
                hy,
                MathF.Max(8f, strokeW * 0.8f),
                tip,
                cat);
        }
    }
}
