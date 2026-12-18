using WowUI.Reactive;

namespace WowUI.AntDesign.Charts;

/// <summary>
/// Ant Design Charts WordCloud visualization placing weighted words along a deterministic
/// Archimedean spiral with collision-free bounding boxes, pill badges, and vector underlines.
/// </summary>
public sealed class WordCloudChart : ChartCanvasBase
{
    private readonly Signal<IReadOnlyList<ChartWordDatum>> _dataSig = new([]);
    private readonly Signal<float> _minFontSizeSig = new(10f);
    private readonly Signal<float> _maxFontSizeSig = new(28f);
    private readonly Signal<int> _spiralStepsSig = new(360);

    /// <summary>Initializes a <see cref="WordCloudChart"/> with axes and grid disabled by default.</summary>
    public WordCloudChart()
    {
        ShowAxes = false;
        ShowGrid = false;
    }

    /// <summary>Weighted word items to lay out inside the cloud.</summary>
    public IReadOnlyList<ChartWordDatum> Data
    {
        get => _dataSig.Value;
        set => _dataSig.Value = value ?? [];
    }

    /// <summary>Minimum logical glyph scale in pixels (default <c>10</c>).</summary>
    public float MinFontSize
    {
        get => _minFontSizeSig.Value;
        set => _minFontSizeSig.Value = float.IsFinite(value) ? Math.Clamp(value, 6f, 48f) : 10f;
    }

    /// <summary>Maximum logical glyph scale in pixels (default <c>28</c>).</summary>
    public float MaxFontSize
    {
        get => _maxFontSizeSig.Value;
        set => _maxFontSizeSig.Value = float.IsFinite(value) ? Math.Clamp(value, 8f, 72f) : 28f;
    }

    /// <summary>Maximum Archimedean spiral search iterations per word (default <c>360</c>).</summary>
    public int SpiralSteps
    {
        get => _spiralStepsSig.Value;
        set => _spiralStepsSig.Value = Math.Clamp(value, 32, 1200);
    }

    /// <inheritdoc />
    protected override (float Left, float Top, float Right, float Bottom) GetPlotPadding() => (10f, 10f, 10f, 10f);

    /// <inheritdoc />
    protected override void BuildChart(ChartRenderContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        var data = Data;
        if (data.Count == 0)
        {
            return;
        }

        var minSize = MinFontSize;
        var maxSize = MathF.Max(minSize, MaxFontSize);
        var steps = SpiralSteps;

        var categoryIndex = new Dictionary<string, int>(StringComparer.Ordinal);
        var items = new List<(ChartWordDatum Item, int ColorIndex)>(data.Count);
        var minW = double.PositiveInfinity;
        var maxW = double.NegativeInfinity;

        for (var i = 0; i < data.Count; i++)
        {
            var item = data[i];
            if (string.IsNullOrWhiteSpace(item.Text))
            {
                continue;
            }

            var cat = string.IsNullOrEmpty(item.Category) ? "Words" : item.Category!;
            if (!categoryIndex.TryGetValue(cat, out var idx))
            {
                idx = categoryIndex.Count;
                categoryIndex[cat] = idx;
                context.RegisterLegendItem(cat, cat, context.Token.GetSeriesColor(idx));
            }

            if (!context.IsSeriesVisible(cat))
            {
                continue;
            }

            var weight = double.IsFinite(item.Weight) ? Math.Max(0.01, item.Weight) : 1.0;
            if (weight < minW) minW = weight;
            if (weight > maxW) maxW = weight;
            items.Add((item, idx));
        }

        if (items.Count == 0)
        {
            return;
        }

        items.Sort(static (a, b) => b.Item.Weight.CompareTo(a.Item.Weight));

        var plot = context.PlotBounds;
        var vw = context.CanvasWidth;
        var vh = context.CanvasHeight;
        var aspect = plot.Width / MathF.Max(1f, plot.Height);
        var placed = new List<(float X, float Y, float W, float H)>(items.Count);
        var weightSpan = Math.Max(1e-9, maxW - minW);

        for (var i = 0; i < items.Count; i++)
        {
            var (datum, colorIdx) = items[i];
            var t = (maxW - minW) > 1e-9
                ? (Math.Max(0.01, datum.Weight) - minW) / weightSpan
                : 0.6;
            var fontPx = minSize + (float)t * (maxSize - minSize);
            var boxW = Math.Clamp(datum.Text.Length * fontPx * 0.54f + 10f, 24f, plot.Width * 0.65f);
            var boxH = Math.Clamp(fontPx * 1.15f + 4f, 14f, plot.Height * 0.35f);

            var placedOk = false;
            var bestX = plot.CenterX - boxW * 0.5f;
            var bestY = plot.CenterY - boxH * 0.5f;

            for (var s = 0; s < steps; s++)
            {
                var angle = s * 0.35f;
                var radius = 2.4f * angle;
                var cx = plot.CenterX + radius * MathF.Cos(angle) * aspect;
                var cy = plot.CenterY + radius * MathF.Sin(angle);
                var x = cx - boxW * 0.5f;
                var y = cy - boxH * 0.5f;

                if (x < plot.Left || y < plot.Top || x + boxW > plot.Right || y + boxH > plot.Bottom)
                {
                    continue;
                }

                if (!OverlapsAny(placed, x, y, boxW, boxH, padding: 3f))
                {
                    bestX = x;
                    bestY = y;
                    placedOk = true;
                    break;
                }
            }

            if (!placedOk)
            {
                continue;
            }

            placed.Add((bestX, bestY, boxW, boxH));
            var baseColor = items.Count > 1 && categoryIndex.Count == 1
                ? context.Token.GetSeriesColor(i)
                : context.Token.GetSeriesColor(colorIdx);

            // Soft word bounding pill
            context.AddLayer(ChartPathBuilder.CreateRectLayer(
                bestX,
                bestY,
                boxW,
                boxH,
                vw,
                vh,
                baseColor.WithAlpha(0.18f),
                radius: boxH * 0.35f,
                strokeColor: baseColor,
                strokeWidth: 1.2f));

            // Stylized proportional glyph-bar silhouette + underline inside the word pill
            var innerPad = 5f;
            var innerW = MathF.Max(6f, boxW - innerPad * 2f);
            var underlineY = bestY + boxH - 4f;
            Span<(float X, float Y)> underlinePts = [(bestX + innerPad, underlineY), (bestX + innerPad + innerW, underlineY)];
            context.AddLayer(ChartPathBuilder.CreateLineLayer(underlinePts, vw, vh, baseColor, strokeWidth: Math.Clamp(fontPx * 0.12f, 1.4f, 3.2f)));

            var glyphCount = Math.Clamp(datum.Text.Length, 2, 10);
            var segW = innerW / glyphCount;
            var barH = MathF.Max(3f, boxH * 0.34f);
            var barY = bestY + (boxH - barH) * 0.42f;
            for (var g = 0; g < glyphCount; g++)
            {
                var hScale = 0.6f + 0.4f * (((datum.Text[g % datum.Text.Length] + g * 7) % 5) / 4f);
                var gh = barH * hScale;
                context.AddLayer(ChartPathBuilder.CreateRectLayer(
                    bestX + innerPad + g * segW + 1f,
                    barY + (barH - gh) * 0.5f,
                    MathF.Max(2f, segW - 2f),
                    gh,
                    vw,
                    vh,
                    baseColor,
                    radius: 1f,
                    opacity: 0.85f));
            }

            var seriesKey = string.IsNullOrEmpty(datum.Category) ? "Words" : datum.Category!;
            var tip = new ChartTooltipInfo(datum.Text, seriesKey, LinearScale.FormatValue(datum.Weight), bestX + boxW * 0.5f, bestY);
            context.AddHitRegion(new ChartHitRegion(bestX, bestY, boxW, boxH, tip, seriesKey));
        }
    }

    private static bool OverlapsAny(List<(float X, float Y, float W, float H)> placed, float x, float y, float w, float h, float padding)
    {
        for (var i = 0; i < placed.Count; i++)
        {
            var p = placed[i];
            if (x - padding < p.X + p.W &&
                x + w + padding > p.X &&
                y - padding < p.Y + p.H &&
                y + h + padding > p.Y)
            {
                return true;
            }
        }

        return false;
    }
}
