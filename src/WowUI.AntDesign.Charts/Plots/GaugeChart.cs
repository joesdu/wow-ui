using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.AntDesign.Charts;

/// <summary>
/// Ant Design Charts Gauge plot rendering a 240° (or custom semicircular) segmented color track,
/// radial tick marks, active progress sweep, and a tapered vector needle pointing to <see cref="Percent"/>.
/// </summary>
public sealed class GaugeChart : ChartCanvasBase
{
    private readonly Signal<double> _percentSig = new(0.65);
    private readonly Signal<float> _startAngleDegSig = new(150f);
    private readonly Signal<float> _sweepAngleDegSig = new(240f);
    private readonly Signal<float> _arcThicknessSig = new(16f);
    private readonly Signal<IReadOnlyList<double>?> _rangeStopsSig = new(null);

    /// <summary>Initializes a <see cref="GaugeChart"/> with axes, grid, and legend disabled by default.</summary>
    public GaugeChart()
    {
        ShowAxes = false;
        ShowGrid = false;
        ShowLegend = false;
    }

    /// <summary>Normalized gauge reading in <c>[0, 1]</c> (default <c>0.65</c>).</summary>
    public double Percent
    {
        get => _percentSig.Value;
        set => _percentSig.Value = double.IsFinite(value) ? Math.Clamp(value, 0.0, 1.0) : 0.0;
    }

    /// <summary>Gauge track start angle in degrees (default <c>150°</c> = lower-left).</summary>
    public float StartAngleDeg
    {
        get => _startAngleDegSig.Value;
        set => _startAngleDegSig.Value = float.IsFinite(value) ? value : 150f;
    }

    /// <summary>Total angular sweep in degrees (default <c>240°</c>; set <c>180°</c> with <c>StartAngleDeg = 180</c> for semicircular).</summary>
    public float SweepAngleDeg
    {
        get => _sweepAngleDegSig.Value;
        set => _sweepAngleDegSig.Value = float.IsFinite(value) ? Math.Clamp(value, 60f, 350f) : 240f;
    }

    /// <summary>Gauge arc track thickness in logical pixels (default <c>16</c>).</summary>
    public float ArcThickness
    {
        get => _arcThicknessSig.Value;
        set => _arcThicknessSig.Value = float.IsFinite(value) ? Math.Clamp(value, 4f, 40f) : 16f;
    }

    /// <summary>Optional ascending normalized stop thresholds in <c>(0, 1]</c> coloring track segments (defaults to <c>[0.33, 0.67, 1.0]</c>).</summary>
    public IReadOnlyList<double>? RangeStops
    {
        get => _rangeStopsSig.Value;
        set => _rangeStopsSig.Value = value;
    }

    /// <inheritdoc />
    protected override (float Left, float Top, float Right, float Bottom) GetPlotPadding() => (14f, 14f, 14f, 14f);

    /// <inheritdoc />
    protected override void BuildChart(ChartRenderContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        var percent = Math.Clamp(Percent, 0.0, 1.0);
        var startDeg = StartAngleDeg;
        var sweepDeg = SweepAngleDeg;
        var thickness = ArcThickness;
        var stops = RangeStops;

        var plot = context.PlotBounds;
        var vw = context.CanvasWidth;
        var vh = context.CanvasHeight;
        var radius = MathF.Max(20f, MathF.Min(plot.Width, plot.Height) * 0.45f - thickness * 0.5f);
        var cx = plot.CenterX;
        var cy = plot.CenterY + radius * 0.12f;
        var polar = new PolarCoordinate(cx, cy, MathF.Max(4f, radius - thickness), radius, startDeg, sweepDeg);

        // Background neutral track
        context.AddLayer(ChartPathBuilder.CreateArcStrokeLayer(
            cx,
            cy,
            radius,
            startDeg,
            sweepDeg,
            vw,
            vh,
            context.Token.GridLineColor,
            thickness,
            VectorStrokeCap.Butt));

        // Colored range segments
        double[] resolvedStops = stops is { Count: > 0 } ? CopyStops(stops) : [0.33, 0.67, 1.0];
        ColorRgba[] segmentColors =
        [
            context.Token.FallingColor,
            context.Token.GetSeriesColor(3),
            context.Token.RisingColor,
            context.Token.GetSeriesColor(0),
            context.Token.GetSeriesColor(1)
        ];

        var prevStop = 0.0;
        for (var i = 0; i < resolvedStops.Length; i++)
        {
            var nextStop = Math.Clamp(resolvedStops[i], prevStop, 1.0);
            if (nextStop - prevStop > 0.005)
            {
                var segStart = startDeg + (float)(prevStop * sweepDeg);
                var segSweep = (float)((nextStop - prevStop) * sweepDeg);
                var segColor = segmentColors[i % segmentColors.Length];
                context.AddLayer(ChartPathBuilder.CreateArcStrokeLayer(
                    cx,
                    cy,
                    radius,
                    segStart,
                    segSweep,
                    vw,
                    vh,
                    segColor,
                    thickness,
                    VectorStrokeCap.Butt,
                    opacity: 0.88f));
            }

            prevStop = nextStop;
        }

        // Inner tick marks (10 intervals)
        var tickBuilder = new VectorPathBuilder(24);
        var tickOuter = radius - thickness * 0.5f - 3f;
        var tickInnerMajor = MathF.Max(4f, tickOuter - 8f);
        var tickInnerMinor = MathF.Max(4f, tickOuter - 4f);
        for (var t = 0; t <= 10; t++)
        {
            var ang = startDeg + sweepDeg * (t / 10f);
            var (ox, oy) = polar.ToCartesianDegrees(ang, tickOuter);
            var (ix, iy) = polar.ToCartesianDegrees(ang, t % 2 == 0 ? tickInnerMajor : tickInnerMinor);
            tickBuilder.MoveTo(ox, oy);
            tickBuilder.LineTo(ix, iy);
        }

        context.AddLayer(ChartPathBuilder.MakeStrokedLayer(
            tickBuilder.Build(),
            vw,
            vh,
            context.Token.AxisLineColor,
            strokeWidth: 1.4f));

        // Tapered pointer needle pointing to Percent
        var needleAngleDeg = startDeg + (float)(percent * sweepDeg);
        var needleRad = needleAngleDeg * (MathF.PI / 180f);
        var cosN = MathF.Cos(needleRad);
        var sinN = MathF.Sin(needleRad);
        var perpX = -sinN;
        var perpY = cosN;
        var tipLen = radius - thickness * 0.55f;
        var tailLen = MathF.Min(14f, radius * 0.22f);
        var halfBase = 3.5f;

        Span<(float X, float Y)> needlePts =
        [
            (cx + cosN * tipLen, cy + sinN * tipLen),
            (cx + perpX * halfBase - cosN * tailLen * 0.3f, cy + perpY * halfBase - sinN * tailLen * 0.3f),
            (cx - cosN * tailLen, cy - sinN * tailLen),
            (cx - perpX * halfBase - cosN * tailLen * 0.3f, cy - perpY * halfBase - sinN * tailLen * 0.3f)
        ];

        var needleColor = context.Token.TitleColor;
        context.AddLayer(ChartPathBuilder.CreatePolygonLayer(needlePts, vw, vh, needleColor));

        // Pivot hub circle
        context.AddLayer(ChartPathBuilder.CreateCircleLayer(
            cx,
            cy,
            6.5f,
            vw,
            vh,
            context.Token.PlotBackgroundColor,
            strokeColor: needleColor,
            strokeWidth: 2.5f));

        var formatted = FormatPercent(percent);
        context.SetSummaryText(formatted);
        context.SuppressBottomSummary = true;
        context.AddTextAnnotation(
            cx,
            MathF.Min(vh - 12f, cy + MathF.Max(20f, radius * 0.46f)),
            formatted,
            Math.Clamp(radius * 0.28f, 13f, 20f),
            context.Token.TitleColor,
            ChartTextAlign.Center,
            fontWeight: 700,
            maxWidth: radius * 1.4f);
        var tip = new ChartTooltipInfo("Gauge", "Value", formatted, cx + cosN * tipLen * 0.5f, cy + sinN * tipLen * 0.5f);
        context.AddHitRegion(new ChartHitRegion(cx - radius, cy - radius, radius * 2f, radius * 2f, tip, "Gauge"));
    }

    private static double[] CopyStops(IReadOnlyList<double> stops)
    {
        var arr = new double[stops.Count];
        for (var i = 0; i < stops.Count; i++)
        {
            arr[i] = double.IsFinite(stops[i]) ? Math.Clamp(stops[i], 0.0, 1.0) : 1.0;
        }

        Array.Sort(arr);
        return arr;
    }
}
