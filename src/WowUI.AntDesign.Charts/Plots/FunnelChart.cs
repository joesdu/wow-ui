using WowUI.Reactive;

namespace WowUI.AntDesign.Charts;

/// <summary>
/// Ant Design Charts Funnel plot rendering centered conversion trapezoid stages
/// (vertical or transposed horizontal) with stage-over-top percentage tooltips.
/// </summary>
public sealed class FunnelChart : ChartCanvasBase
{
    private readonly Signal<IReadOnlyList<ChartDatum>> _dataSig = new([]);
    private readonly Signal<bool> _isTransposedSig = new(false);
    private readonly Signal<float> _stageGapSig = new(3f);
    private readonly Signal<bool> _dynamicHeightSig = new(false);

    /// <summary>Initializes a <see cref="FunnelChart"/> with axes and grid disabled by default.</summary>
    public FunnelChart()
    {
        ShowAxes = false;
        ShowGrid = false;
    }

    /// <summary>Ordered conversion funnel stages and positive numeric counts.</summary>
    public IReadOnlyList<ChartDatum> Data
    {
        get => _dataSig.Value;
        set => _dataSig.Value = value ?? [];
    }

    /// <summary>When <see langword="true"/>, renders funnel stages horizontally left-to-right.</summary>
    public bool IsTransposed
    {
        get => _isTransposedSig.Value;
        set => _isTransposedSig.Value = value;
    }

    /// <summary>Pixel gap between consecutive funnel stages (default <c>3</c>).</summary>
    public float StageGap
    {
        get => _stageGapSig.Value;
        set => _stageGapSig.Value = float.IsFinite(value) ? Math.Clamp(value, 0f, 16f) : 3f;
    }

    /// <summary>When <see langword="true"/>, stage height scales proportionally to each stage's value.</summary>
    public bool DynamicHeight
    {
        get => _dynamicHeightSig.Value;
        set => _dynamicHeightSig.Value = value;
    }

    /// <inheritdoc />
    protected override (float Left, float Top, float Right, float Bottom) GetPlotPadding() => (14f, 12f, 14f, 12f);

    /// <inheritdoc />
    protected override void BuildChart(ChartRenderContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        var data = Data;
        if (data.Count == 0)
        {
            return;
        }

        var transposed = IsTransposed;
        var gap = StageGap;
        var dynamicH = DynamicHeight;

        var visible = new List<(string Category, double Value, int ColorIndex)>(data.Count);
        var maxVal = 0.0;
        var sumVal = 0.0;

        for (var i = 0; i < data.Count; i++)
        {
            var d = data[i];
            var key = string.IsNullOrEmpty(d.Category) ? $"Stage {i + 1}" : d.Category;
            context.RegisterLegendItem(key, key, context.Token.GetSeriesColor(i));
            if (!context.IsSeriesVisible(key))
            {
                continue;
            }

            var val = double.IsFinite(d.Value) ? Math.Max(0.0, d.Value) : 0.0;
            visible.Add((key, val, i));
            if (val > maxVal) maxVal = val;
            sumVal += val;
        }

        if (visible.Count == 0 || maxVal <= 1e-12)
        {
            return;
        }

        var baseVal = visible[0].Value > 1e-12 ? visible[0].Value : maxVal;
        var plot = context.PlotBounds;
        var vw = context.CanvasWidth;
        var vh = context.CanvasHeight;
        var totalGap = gap * Math.Max(0, visible.Count - 1);
        var availableMain = MathF.Max(10f, (transposed ? plot.Width : plot.Height) - totalGap);
        var cursor = transposed ? plot.Left : plot.Top;

        for (var i = 0; i < visible.Count; i++)
        {
            var (cat, val, colorIdx) = visible[i];
            var nextVal = i + 1 < visible.Count ? visible[i + 1].Value : val * 0.65;
            var stageLen = dynamicH && sumVal > 1e-12
                ? availableMain * (float)(val / sumVal)
                : availableMain / visible.Count;
            stageLen = MathF.Max(4f, stageLen);

            var topFrac = (float)(val / maxVal);
            var botFrac = (float)(nextVal / maxVal);
            var color = context.Token.GetSeriesColor(colorIdx);
            var ratio = val / baseVal;
            var formatted = $"{LinearScale.FormatValue(val)} ({FormatPercent(ratio)})";

            if (!transposed)
            {
                var topW = MathF.Max(8f, plot.Width * topFrac);
                var botW = MathF.Max(6f, plot.Width * botFrac);
                var y0 = cursor;
                var y1 = cursor + stageLen;
                Span<(float X, float Y)> quad =
                [
                    (plot.CenterX - topW * 0.5f, y0),
                    (plot.CenterX + topW * 0.5f, y0),
                    (plot.CenterX + botW * 0.5f, y1),
                    (plot.CenterX - botW * 0.5f, y1)
                ];
                context.AddLayer(ChartPathBuilder.CreatePolygonLayer(quad, vw, vh, color));
                var maxW = MathF.Max(topW, botW);
                var midW = (topW + botW) * 0.5f;
                if (stageLen >= 14f && midW >= 34f)
                {
                    var stageLabel = midW >= 82f ? $"{cat} {FormatPercent(ratio)}" : FormatPercent(ratio);
                    context.AddTextAnnotation(
                        plot.CenterX,
                        y0 + stageLen * 0.5f,
                        stageLabel,
                        10.5f,
                        new WowUI.Style.ColorRgba(255, 255, 255, 255),
                        ChartTextAlign.Center,
                        fontWeight: 600,
                        maxWidth: MathF.Max(28f, midW - 8f),
                        boxHeight: stageLen);
                }
                var tip = new ChartTooltipInfo(cat, "Conversion", formatted, plot.CenterX, y0 + stageLen * 0.5f);
                context.AddHitRegion(new ChartHitRegion(plot.CenterX - maxW * 0.5f, y0, maxW, stageLen, tip, cat));
            }
            else
            {
                var leftH = MathF.Max(8f, plot.Height * topFrac);
                var rightH = MathF.Max(6f, plot.Height * botFrac);
                var x0 = cursor;
                var x1 = cursor + stageLen;
                Span<(float X, float Y)> quad =
                [
                    (x0, plot.CenterY - leftH * 0.5f),
                    (x1, plot.CenterY - rightH * 0.5f),
                    (x1, plot.CenterY + rightH * 0.5f),
                    (x0, plot.CenterY + leftH * 0.5f)
                ];
                context.AddLayer(ChartPathBuilder.CreatePolygonLayer(quad, vw, vh, color));
                var maxH = MathF.Max(leftH, rightH);
                var tip = new ChartTooltipInfo(cat, "Conversion", formatted, x0 + stageLen * 0.5f, plot.CenterY);
                context.AddHitRegion(new ChartHitRegion(x0, plot.CenterY - maxH * 0.5f, stageLen, maxH, tip, cat));
            }

            cursor += stageLen + gap;
        }
    }
}
