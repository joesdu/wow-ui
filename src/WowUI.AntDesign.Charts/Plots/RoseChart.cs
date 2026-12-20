using WowUI.Reactive;

namespace WowUI.AntDesign.Charts;

/// <summary>
/// Ant Design Charts Nightingale Rose plot rendering equal-angle polar sectors whose radii scale
/// proportionally to each category's value.
/// </summary>
public sealed class RoseChart : ChartCanvasBase
{
    private readonly Signal<IReadOnlyList<ChartDatum>> _dataSig = new([]);
    private readonly Signal<float> _innerRadiusRatioSig = new(0.14f);
    private readonly Signal<float> _startAngleDegSig = new(-90f);

    /// <summary>Initializes a <see cref="RoseChart"/> with Cartesian axes disabled by default.</summary>
    public RoseChart()
    {
        ShowAxes = false;
    }

    /// <summary>Categorical sectors and positive magnitudes.</summary>
    public IReadOnlyList<ChartDatum> Data
    {
        get => _dataSig.Value;
        set => _dataSig.Value = value ?? [];
    }

    /// <summary>Inner cutout radius fraction in <c>[0, 0.7]</c> (default <c>0.14</c>).</summary>
    public float InnerRadiusRatio
    {
        get => _innerRadiusRatioSig.Value;
        set => _innerRadiusRatioSig.Value = float.IsFinite(value) ? Math.Clamp(value, 0f, 0.7f) : 0.14f;
    }

    /// <summary>Start angle in degrees (default <c>-90°</c> = 12 o'clock).</summary>
    public float StartAngleDeg
    {
        get => _startAngleDegSig.Value;
        set => _startAngleDegSig.Value = float.IsFinite(value) ? value : -90f;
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
        var startDeg = StartAngleDeg;

        var visible = new List<(string Category, double Value, int ColorIdx)>(data.Count);
        var maxVal = 0.0;
        for (var i = 0; i < data.Count; i++)
        {
            var d = data[i];
            var key = string.IsNullOrEmpty(d.Category) ? $"Petal {i + 1}" : d.Category;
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
        var maxR = MathF.Max(16f, MathF.Min(plot.Width, plot.Height) * 0.45f);
        var innerR = maxR * innerRatio;
        var polar = new PolarCoordinate(plot.CenterX, plot.CenterY, innerR, maxR, startDeg, 360f);

        if (context.ShowGrid)
        {
            for (var ring = 1; ring <= 3; ring++)
            {
                var rr = innerR + (maxR - innerR) * (ring / 3f);
                context.AddLayer(ChartPathBuilder.CreateArcStrokeLayer(
                    polar.CenterX,
                    polar.CenterY,
                    rr,
                    0f,
                    360f,
                    vw,
                    vh,
                    context.Token.GridLineColor,
                    context.Token.GridLineWidth));
            }
        }

        var stepDeg = 360f / visible.Count;
        var padDeg = visible.Count > 1 ? MathF.Min(1.5f, stepDeg * 0.06f) : 0f;

        for (var i = 0; i < visible.Count; i++)
        {
            var (cat, val, colorIdx) = visible[i];
            var angleStart = startDeg + i * stepDeg + padDeg * 0.5f;
            var sweep = MathF.Max(0.5f, stepDeg - padDeg);
            var wedgeR = innerR + (maxR - innerR) * (float)(val / maxVal);
            var color = context.Token.GetSeriesColor(colorIdx);

            context.AddLayer(ChartPathBuilder.CreateArcWedgeLayer(
                polar.CenterX,
                polar.CenterY,
                innerR,
                wedgeR,
                angleStart,
                sweep,
                vw,
                vh,
                color,
                strokeColor: context.Token.PlotBackgroundColor,
                strokeWidth: 1.2f));

            var midAngle = angleStart + sweep * 0.5f;
            var midR = innerR + (wedgeR - innerR) * 0.6f;
            var (hx, hy) = polar.ToCartesianDegrees(midAngle, midR);
            var tip = new ChartTooltipInfo(cat, cat, LinearScale.FormatValue(val), hx, hy);
            context.AddPolarHitRegion(
                polar.CenterX,
                polar.CenterY,
                innerR,
                wedgeR,
                angleStart,
                sweep,
                hx,
                hy,
                MathF.Max(10f, (wedgeR - innerR) * 0.35f),
                tip,
                cat);
        }
    }
}
