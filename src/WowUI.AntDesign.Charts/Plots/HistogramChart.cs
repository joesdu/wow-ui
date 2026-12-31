using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.AntDesign.Charts;

/// <summary>
/// Ant Design Charts Histogram plot automatically binning raw numeric samples via the
/// Freedman-Diaconis rule (falling back to Sturges' rule) or an explicit <see cref="BinCount"/>.
/// </summary>
public sealed class HistogramChart : ChartCanvasBase
{
    private readonly Signal<IReadOnlyList<double>> _valuesSig = new([]);
    private readonly Signal<int?> _binCountSig = new(null);
    private readonly Signal<float> _binGapSig = new(1.5f);
    private readonly Signal<ColorRgba?> _barColorSig = new(null);
    private ChartHistogramBin[] _computedBins = [];

    /// <summary>Raw numeric observations to bin into contiguous frequency intervals.</summary>
    public IReadOnlyList<double> Values
    {
        get => _valuesSig.Value;
        set => _valuesSig.Value = value ?? [];
    }

    /// <summary>Optional fixed bin count; when <see langword="null"/>, uses Freedman-Diaconis automatic binning.</summary>
    public int? BinCount
    {
        get => _binCountSig.Value;
        set => _binCountSig.Value = value.HasValue ? Math.Clamp(value.Value, 1, 100) : null;
    }

    /// <summary>Pixel separation between adjacent histogram bars (default <c>1.5</c>).</summary>
    public float BinGap
    {
        get => _binGapSig.Value;
        set => _binGapSig.Value = float.IsFinite(value) ? Math.Clamp(value, 0f, 8f) : 1.5f;
    }

    /// <summary>Optional override fill color for histogram columns.</summary>
    public ColorRgba? BarColor
    {
        get => _barColorSig.Value;
        set => _barColorSig.Value = value;
    }

    /// <summary>Most recently computed histogram buckets.</summary>
    public IReadOnlyList<ChartHistogramBin> Bins => _computedBins;

    /// <inheritdoc />
    protected override void BuildChart(ChartRenderContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        var raw = Values;
        var explicitBins = BinCount;
        var gap = BinGap;
        var barColor = BarColor ?? context.Token.GetSeriesColor(0);

        ChartPathBuilder.AppendCartesianChrome(context, horizontalGridLines: 4);
        context.RegisterLegendItem("Frequency", "Frequency", barColor);

        if (raw.Count == 0 || !context.IsSeriesVisible("Frequency"))
        {
            _computedBins = [];
            return;
        }

        var sorted = new List<double>(raw.Count);
        for (var i = 0; i < raw.Count; i++)
        {
            if (double.IsFinite(raw[i]))
            {
                sorted.Add(raw[i]);
            }
        }

        if (sorted.Count == 0)
        {
            _computedBins = [];
            return;
        }

        sorted.Sort();
        var minVal = sorted[0];
        var maxVal = sorted[^1];
        var n = sorted.Count;
        var binCount = explicitBins ?? ComputeFreedmanDiaconisBins(sorted);
        var span = maxVal - minVal;
        if (span < 1e-12)
        {
            minVal -= 0.5;
            maxVal += 0.5;
            span = 1.0;
            binCount = 1;
        }

        var binWidth = span / binCount;
        var counts = new int[binCount];
        for (var i = 0; i < n; i++)
        {
            var idx = (int)Math.Floor((sorted[i] - minVal) / binWidth);
            if (idx < 0) idx = 0;
            if (idx >= binCount) idx = binCount - 1;
            counts[idx]++;
        }

        var bins = new ChartHistogramBin[binCount];
        var maxCount = 0;
        for (var i = 0; i < binCount; i++)
        {
            var start = minVal + (i * binWidth);
            var end = i == binCount - 1 ? maxVal : start + binWidth;
            bins[i] = new ChartHistogramBin(start, end, counts[i]);
            if (counts[i] > maxCount) maxCount = counts[i];
            context.AddXAxisLabel(LinearScale.FormatValue(start));
        }

        _computedBins = bins;
        var plot = context.PlotBounds;
        var yScale = LinearScale.CreateNice(0.0, Math.Max(1, maxCount), plot.Bottom, plot.Top, includeZero: true);
        var yTicks = yScale.GenerateTicks(5);
        for (var i = 0; i < yTicks.Length; i++)
        {
            context.AddYAxisLabel(LinearScale.FormatValue(yTicks[i]));
        }

        var vw = context.CanvasWidth;
        var vh = context.CanvasHeight;
        var slotW = plot.Width / binCount;
        var barW = MathF.Max(2f, slotW - gap);

        for (var i = 0; i < binCount; i++)
        {
            var bin = bins[i];
            if (bin.Count <= 0)
            {
                continue;
            }

            var bx = plot.Left + (i * slotW) + (gap * 0.5f);
            var py = yScale.Map(bin.Count);
            var h = MathF.Max(1f, plot.Bottom - py);
            context.AddLayer(ChartPathBuilder.CreateRectLayer(bx, py, barW, h, vw, vh, barColor, radius: 1.5f));

            var title = $"[{LinearScale.FormatValue(bin.Start)}, {LinearScale.FormatValue(bin.End)}]";
            var tip = new ChartTooltipInfo(title, "Frequency", LinearScale.FormatValue(bin.Count), bx + (barW * 0.5f), py);
            context.AddHitRegion(new ChartHitRegion(bx, py, barW, h, tip, "Frequency"));
        }
    }

    /// <summary>Computes an automatic Freedman-Diaconis bin count clamped to <c>[5, 30]</c>.</summary>
    internal static int ComputeFreedmanDiaconisBins(List<double> sorted)
    {
        var n = sorted.Count;
        if (n <= 1)
        {
            return 1;
        }

        var q1 = Percentile(sorted, 0.25);
        var q3 = Percentile(sorted, 0.75);
        var iqr = q3 - q1;
        var range = sorted[^1] - sorted[0];
        if (range <= 1e-12)
        {
            return 1;
        }

        if (iqr > 1e-12)
        {
            var h = 2.0 * iqr / Math.Cbrt(n);
            if (h > 1e-12)
            {
                return (int)Math.Clamp(Math.Ceiling(range / h), 5.0, 30.0);
            }
        }

        // Sturges' rule fallback when IQR collapses to zero
        return (int)Math.Clamp(Math.Ceiling(Math.Log2(n) + 1.0), 5.0, 30.0);
    }

    private static double Percentile(List<double> sorted, double p)
    {
        var idx = p * (sorted.Count - 1);
        var lo = (int)Math.Floor(idx);
        var hi = (int)Math.Ceiling(idx);
        if (lo == hi)
        {
            return sorted[lo];
        }

        return sorted[lo] + ((sorted[hi] - sorted[lo]) * (idx - lo));
    }
}
