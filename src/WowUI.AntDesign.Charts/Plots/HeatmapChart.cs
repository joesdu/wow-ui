using WowUI.Reactive;

namespace WowUI.AntDesign.Charts;

/// <summary>
/// Ant Design Charts 2D Heatmap plot mapping an X×Y categorical matrix onto rounded tiles
/// colored via sequential or diverging AntV color ramps.
/// </summary>
public sealed class HeatmapChart : ChartCanvasBase
{
    private readonly Signal<IReadOnlyList<ChartHeatmapCell>> _dataSig = new([]);
    private readonly Signal<float> _cellGapSig = new(2f);
    private readonly Signal<float> _cellRadiusSig = new(2f);
    private readonly Signal<bool> _useDivergingPaletteSig = new(false);

    /// <summary>2D matrix cells with categorical X, Y keys and numeric intensity values.</summary>
    public IReadOnlyList<ChartHeatmapCell> Data
    {
        get => _dataSig.Value;
        set => _dataSig.Value = value ?? [];
    }

    /// <summary>Gap between adjacent heatmap cells in logical pixels (default <c>2</c>).</summary>
    public float CellGap
    {
        get => _cellGapSig.Value;
        set => _cellGapSig.Value = float.IsFinite(value) ? Math.Clamp(value, 0f, 12f) : 2f;
    }

    /// <summary>Corner radius of each heatmap cell in logical pixels (default <c>2</c>).</summary>
    public float CellRadius
    {
        get => _cellRadiusSig.Value;
        set => _cellRadiusSig.Value = float.IsFinite(value) ? Math.Clamp(value, 0f, 12f) : 2f;
    }

    /// <summary>When <see langword="true"/>, samples the diverging ramp instead of the theme-aware sequential ramp.</summary>
    public bool UseDivergingPalette
    {
        get => _useDivergingPaletteSig.Value;
        set => _useDivergingPaletteSig.Value = value;
    }

    /// <inheritdoc />
    protected override void BuildChart(ChartRenderContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        var data = Data;
        var gap = CellGap;
        var radius = CellRadius;
        var diverging = UseDivergingPalette;

        if (data.Count == 0)
        {
            ChartPathBuilder.AppendCartesianChrome(context, horizontalGridLines: 0);
            return;
        }

        var xCats = new List<string>();
        var xSet = new HashSet<string>(StringComparer.Ordinal);
        var yCats = new List<string>();
        var ySet = new HashSet<string>(StringComparer.Ordinal);
        var minVal = double.PositiveInfinity;
        var maxVal = double.NegativeInfinity;

        for (var i = 0; i < data.Count; i++)
        {
            var c = data[i];
            if (xSet.Add(c.X)) xCats.Add(c.X);
            if (ySet.Add(c.Y)) yCats.Add(c.Y);
            if (double.IsFinite(c.Value))
            {
                if (c.Value < minVal) minVal = c.Value;
                if (c.Value > maxVal) maxVal = c.Value;
            }
        }

        if (xCats.Count == 0 || yCats.Count == 0 || !double.IsFinite(minVal))
        {
            return;
        }

        context.YAxisIsCategorical = true;
        for (var i = 0; i < xCats.Count; i++) context.AddXAxisLabel(xCats[i]);
        for (var i = 0; i < yCats.Count; i++) context.AddYAxisLabel(yCats[i]);

        context.RegisterLegendItem("Low", $"Low ({LinearScale.FormatValue(minVal)})", diverging ? ChartThemeToken.SampleDiverging(0.0) : context.Token.SampleSequential(0.0));
        context.RegisterLegendItem("Mid", "Mid", diverging ? ChartThemeToken.SampleDiverging(0.5) : context.Token.SampleSequential(0.5));
        context.RegisterLegendItem("High", $"High ({LinearScale.FormatValue(maxVal)})", diverging ? ChartThemeToken.SampleDiverging(1.0) : context.Token.SampleSequential(1.0));

        var plot = context.PlotBounds;
        var xScale = new BandScale(xCats, plot.Left, plot.Right, paddingInner: 0f, paddingOuter: 0f);
        var yScale = new BandScale(yCats, plot.Top, plot.Bottom, paddingInner: 0f, paddingOuter: 0f);
        var cellW = MathF.Max(2f, xScale.Bandwidth - gap);
        var cellH = MathF.Max(2f, yScale.Bandwidth - gap);
        var span = Math.Max(1e-9, maxVal - minVal);
        var vw = context.CanvasWidth;
        var vh = context.CanvasHeight;

        for (var i = 0; i < data.Count; i++)
        {
            var cell = data[i];
            if (!double.IsFinite(cell.Value))
            {
                continue;
            }

            var xi = xScale.IndexOf(cell.X);
            var yi = yScale.IndexOf(cell.Y);
            if (xi < 0 || yi < 0)
            {
                continue;
            }

            var t = (maxVal - minVal) > 1e-9 ? (cell.Value - minVal) / span : 0.5;
            var bandKey = t < 0.33 ? "Low" : (t < 0.67 ? "Mid" : "High");
            if (!context.IsSeriesVisible(bandKey))
            {
                continue;
            }

            var color = diverging ? ChartThemeToken.SampleDiverging(t) : context.Token.SampleSequential(t);
            var rx = xScale.GetPosition(xi) + gap * 0.5f;
            var ry = yScale.GetPosition(yi) + gap * 0.5f;

            context.AddLayer(ChartPathBuilder.CreateRectLayer(rx, ry, cellW, cellH, vw, vh, color, radius));

            var tip = new ChartTooltipInfo(
                $"{cell.X} / {cell.Y}",
                "Value",
                LinearScale.FormatValue(cell.Value),
                rx + cellW * 0.5f,
                ry + cellH * 0.5f);
            context.AddHitRegion(new ChartHitRegion(rx, ry, cellW, cellH, tip, bandKey));
        }
    }
}
