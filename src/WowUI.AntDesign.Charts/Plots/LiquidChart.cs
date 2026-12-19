using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.AntDesign.Charts;

/// <summary>
/// Ant Design Charts Liquid fill gauge rendering a circular vessel, dual sinusoidal liquid wave layers
/// strictly clipped inside the circular vessel geometry, and an outer progress ring.
/// </summary>
public sealed class LiquidChart : ChartCanvasBase
{
    private readonly Signal<double> _percentSig = new(0.5);
    private readonly Signal<float> _waveAmplitudeSig = new(5.5f);
    private readonly Signal<float> _wavePhaseSig = new(0f);
    private readonly Signal<int> _waveCountSig = new(2);
    private readonly Signal<ColorRgba?> _fillColorSig = new(null);
    private readonly Signal<float> _outlineWidthSig = new(3f);

    /// <summary>Initializes a <see cref="LiquidChart"/> with axes, grid, and legend disabled by default.</summary>
    public LiquidChart()
    {
        ShowAxes = false;
        ShowGrid = false;
        ShowLegend = false;
    }

    /// <summary>Liquid fill ratio in <c>[0, 1]</c> (default <c>0.5</c>).</summary>
    public double Percent
    {
        get => _percentSig.Value;
        set => _percentSig.Value = double.IsFinite(value) ? Math.Clamp(value, 0.0, 1.0) : 0.0;
    }

    /// <summary>Sinusoidal wave vertical amplitude in logical pixels (default <c>5.5</c>).</summary>
    public float WaveAmplitude
    {
        get => _waveAmplitudeSig.Value;
        set => _waveAmplitudeSig.Value = float.IsFinite(value) ? Math.Clamp(value, 0f, 20f) : 5.5f;
    }

    /// <summary>Wave phase offset in radians (animatable for live ripple motion).</summary>
    public float WavePhase
    {
        get => _wavePhaseSig.Value;
        set => _wavePhaseSig.Value = float.IsFinite(value) ? value : 0f;
    }

    /// <summary>Number of wave cycles spanning the vessel diameter (default <c>2</c>).</summary>
    public int WaveCount
    {
        get => _waveCountSig.Value;
        set => _waveCountSig.Value = Math.Clamp(value, 1, 5);
    }

    /// <summary>Optional liquid fill color override (defaults to AntV Blue).</summary>
    public ColorRgba? FillColor
    {
        get => _fillColorSig.Value;
        set => _fillColorSig.Value = value;
    }

    /// <summary>Outer vessel border thickness in logical pixels (default <c>3</c>).</summary>
    public float OutlineWidth
    {
        get => _outlineWidthSig.Value;
        set => _outlineWidthSig.Value = float.IsFinite(value) ? Math.Clamp(value, 1f, 12f) : 3f;
    }

    /// <inheritdoc />
    protected override (float Left, float Top, float Right, float Bottom) GetPlotPadding() => (12f, 12f, 12f, 12f);

    /// <inheritdoc />
    protected override void BuildChart(ChartRenderContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        var percent = Math.Clamp(Percent, 0.0, 1.0);
        var amp = WaveAmplitude;
        var phase = WavePhase;
        var waveCount = WaveCount;
        var color = FillColor ?? context.Token.GetSeriesColor(0);
        var outlineW = OutlineWidth;

        var plot = context.PlotBounds;
        var vw = context.CanvasWidth;
        var vh = context.CanvasHeight;
        var cx = plot.CenterX;
        var cy = plot.CenterY;
        var outerR = MathF.Max(12f, MathF.Min(plot.Width, plot.Height) * 0.5f - outlineW);
        var innerR = MathF.Max(8f, outerR - outlineW - 3f);

        // Subtle inner vessel fill background
        context.AddLayer(ChartPathBuilder.CreateCircleLayer(
            cx,
            cy,
            innerR,
            vw,
            vh,
            color.WithAlpha(0.08f)));

        if (percent > 0.005)
        {
            // Back wave (lighter, phase-shifted)
            var backWave = BuildClippedWavePath(cx, cy, innerR, (float)percent, amp * 0.85f, phase + MathF.PI * 0.7f, waveCount);
            context.AddLayer(ChartPathBuilder.MakeFilledLayer(backWave, vw, vh, color, opacity: 0.45f));

            // Front wave
            var frontWave = BuildClippedWavePath(cx, cy, innerR, (float)percent, amp, phase, waveCount);
            context.AddLayer(ChartPathBuilder.MakeFilledLayer(frontWave, vw, vh, color, opacity: 0.85f));
        }

        // Crisp circular vessel ring
        context.AddLayer(ChartPathBuilder.CreateArcStrokeLayer(
            cx,
            cy,
            outerR,
            startAngleDeg: -90f,
            sweepAngleDeg: 360f,
            vw,
            vh,
            color,
            outlineW));

        var formatted = FormatPercent(percent);
        context.SetSummaryText(formatted);
        context.SuppressBottomSummary = true;
        var readoutColor = percent >= 0.52 ? new ColorRgba(255, 255, 255, 255) : context.Token.TitleColor;
        context.AddTextAnnotation(
            cx,
            cy,
            formatted,
            Math.Clamp(innerR * 0.42f, 14f, 26f),
            readoutColor,
            ChartTextAlign.Center,
            fontWeight: 700,
            maxWidth: innerR * 1.85f);
        var tip = new ChartTooltipInfo("Liquid", "Fill", formatted, cx, cy);
        context.AddHitRegion(new ChartHitRegion(cx - outerR, cy - outerR, outerR * 2f, outerR * 2f, tip, "Liquid"));
    }

    private static VectorPath BuildClippedWavePath(
        float cx,
        float cy,
        float radius,
        float percent,
        float amplitude,
        float phase,
        int waveCount)
    {
        if (percent >= 0.995f)
        {
            var full = new VectorPathBuilder(8);
            ChartPathBuilder.AppendCircle(full, cx, cy, radius);
            return full.Build();
        }

        // Base water line Y inside the circle (percent 0 = bottom, 1 = top)
        var baseY = cy + radius - percent * (2f * radius);
        var effectiveAmp = amplitude * MathF.Min(1f, MathF.Min(percent, 1f - percent) * 4f);
        var dyCenter = Math.Clamp(baseY - cy, -radius + 0.5f, radius - 0.5f);
        var halfChord = MathF.Sqrt(MathF.Max(0.25f, radius * radius - dyCenter * dyCenter));

        var leftX = cx - halfChord;
        var rightX = cx + halfChord;
        var samples = 24;
        var builder = new VectorPathBuilder(samples + 16);

        // Evaluate wave strictly clamped to the interior of the circle
        var firstY = ClampInsideCircleY(cx, cy, radius, leftX, baseY);
        builder.MoveTo(leftX, firstY);

        for (var i = 1; i <= samples; i++)
        {
            var t = i / (float)samples;
            var x = leftX + (rightX - leftX) * t;
            var envelope = MathF.Sin(t * MathF.PI); // Smoothly tapers to 0 at circle wall intersection
            var waveY = baseY + MathF.Sin(t * waveCount * 2f * MathF.PI + phase) * effectiveAmp * envelope;
            builder.LineTo(x, ClampInsideCircleY(cx, cy, radius, x, waveY));
        }

        // Follow lower circular arc from right intersection back to left intersection
        var rightAngleDeg = MathF.Atan2(dyCenter, halfChord) * (180f / MathF.PI);
        var leftAngleDeg = MathF.Atan2(dyCenter, -halfChord) * (180f / MathF.PI);
        var sweep = leftAngleDeg - rightAngleDeg;
        if (sweep <= 0f)
        {
            sweep += 360f;
        }

        ChartPathBuilder.AppendArcSegments(builder, cx, cy, radius, rightAngleDeg, sweep, moveToFirst: false);
        builder.Close();
        return builder.Build();
    }

    private static float ClampInsideCircleY(float cx, float cy, float radius, float x, float y)
    {
        var dx = x - cx;
        var maxDy = MathF.Sqrt(MathF.Max(0f, radius * radius - dx * dx));
        return Math.Clamp(y, cy - maxDy, cy + maxDy);
    }
}
