using WowUI.Reactive;

namespace WowUI.AntDesign.Charts;

/// <summary>
/// Ant Design Charts Violin plot evaluating Gaussian Kernel Density Estimation (KDE) over raw
/// numeric sample distributions to draw mirrored density silhouettes, IQR bars, and median markers.
/// </summary>
public sealed class ViolinChart : ChartCanvasBase
{
    private readonly Signal<IReadOnlyList<ChartViolinSeries>> _seriesDataSig = new([]);
    private readonly Signal<IReadOnlyList<ChartDatum>> _dataSig = new([]);
    private readonly Signal<int> _sampleStepsSig = new(28);
    private readonly Signal<double?> _bandwidthSig = new(null);
    private readonly Signal<bool> _showBoxSummarySig = new(true);

    /// <summary>Raw numeric sample distributions per category.</summary>
    public IReadOnlyList<ChartViolinSeries> SeriesData
    {
        get => _seriesDataSig.Value;
        set => _seriesDataSig.Value = value ?? [];
    }

    /// <summary>Optional flat <see cref="ChartDatum"/> fallback grouped by <see cref="ChartDatum.Category"/> when <see cref="SeriesData"/> is empty.</summary>
    public IReadOnlyList<ChartDatum> Data
    {
        get => _dataSig.Value;
        set => _dataSig.Value = value ?? [];
    }

    /// <summary>Vertical KDE evaluation sample resolution per violin (default <c>28</c>).</summary>
    public int SampleSteps
    {
        get => _sampleStepsSig.Value;
        set => _sampleStepsSig.Value = Math.Clamp(value, 8, 96);
    }

    /// <summary>Optional Gaussian kernel bandwidth; defaults to Silverman's rule of thumb when <see langword="null"/>.</summary>
    public double? Bandwidth
    {
        get => _bandwidthSig.Value;
        set => _bandwidthSig.Value = value.HasValue && double.IsFinite(value.Value) && value.Value > 0.0 ? value : null;
    }

    /// <summary>Whether inner IQR range bar and median dot overlay each violin (default <see langword="true"/>).</summary>
    public bool ShowBoxSummary
    {
        get => _showBoxSummarySig.Value;
        set => _showBoxSummarySig.Value = value;
    }

    /// <inheritdoc />
    protected override void BuildChart(ChartRenderContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        var groups = ResolveGroups();
        var steps = SampleSteps;
        var explicitBw = Bandwidth;
        var showSummary = ShowBoxSummary;

        ChartPathBuilder.AppendCartesianChrome(context, horizontalGridLines: 4);
        if (groups.Count == 0)
        {
            return;
        }

        var categories = new List<string>(groups.Count);
        var catSet = new HashSet<string>(StringComparer.Ordinal);
        var seriesIdxMap = new Dictionary<string, int>(StringComparer.Ordinal);
        var minVal = double.PositiveInfinity;
        var maxVal = double.NegativeInfinity;

        for (var i = 0; i < groups.Count; i++)
        {
            var g = groups[i];
            if (catSet.Add(g.Category))
            {
                categories.Add(g.Category);
                context.AddXAxisLabel(g.Category);
            }

            if (!seriesIdxMap.TryGetValue(g.Series, out var sIdx))
            {
                sIdx = seriesIdxMap.Count;
                seriesIdxMap[g.Series] = sIdx;
                context.RegisterLegendItem(g.Series, g.Series, context.Token.GetSeriesColor(sIdx));
            }

            if (!context.IsSeriesVisible(g.Series))
            {
                continue;
            }

            for (var j = 0; j < g.Sorted.Count; j++)
            {
                var v = g.Sorted[j];
                if (v < minVal) minVal = v;
                if (v > maxVal) maxVal = v;
            }
        }

        if (!double.IsFinite(minVal) || !double.IsFinite(maxVal))
        {
            return;
        }

        var plot = context.PlotBounds;
        var xScale = new BandScale(categories, plot.Left, plot.Right, paddingInner: 0.25f, paddingOuter: 0.15f);
        var yScale = LinearScale.CreateNice(minVal, maxVal, plot.Bottom, plot.Top, includeZero: false, paddingFraction: 0.08);
        var yTicks = yScale.GenerateTicks(5);
        for (var i = 0; i < yTicks.Length; i++)
        {
            context.AddYAxisLabel(LinearScale.FormatValue(yTicks[i]));
        }

        var vw = context.CanvasWidth;
        var vh = context.CanvasHeight;
        var visiblePerCat = new Dictionary<string, int>(StringComparer.Ordinal);
        for (var i = 0; i < groups.Count; i++)
        {
            if (!context.IsSeriesVisible(groups[i].Series) || groups[i].Sorted.Count == 0) continue;
            visiblePerCat[groups[i].Category] = visiblePerCat.TryGetValue(groups[i].Category, out var c) ? c + 1 : 1;
        }
        var seenInCat = new Dictionary<string, int>(StringComparer.Ordinal);
        var profile = new (float Y, float HalfWidth)[steps + 1];

        for (var i = 0; i < groups.Count; i++)
        {
            var g = groups[i];
            if (!context.IsSeriesVisible(g.Series) || g.Sorted.Count == 0)
            {
                continue;
            }

            var catCount = visiblePerCat.TryGetValue(g.Category, out var cc) ? Math.Max(1, cc) : 1;
            var slotIdx = seenInCat.TryGetValue(g.Category, out var si) ? si : 0;
            seenInCat[g.Category] = slotIdx + 1;

            var bandLeft = xScale.GetCenter(xScale.IndexOf(g.Category)) - (xScale.Bandwidth * 0.5f);
            var subSlotW = xScale.Bandwidth / catCount;
            var cx = bandLeft + ((slotIdx + 0.5f) * subSlotW);
            var maxHalfW = MathF.Max(6f, subSlotW * 0.44f);
            var color = context.Token.GetSeriesColor(seriesIdxMap[g.Series]);
            var lo = g.Sorted[0];
            var hi = g.Sorted[^1];
            var bw = explicitBw ?? ComputeSilvermanBandwidth(g.Sorted);
            var span = Math.Max(1e-6, hi - lo);
            var evalLo = lo - (bw * 0.5);
            var evalHi = hi + (bw * 0.5);
            var evalSpan = Math.Max(1e-6, evalHi - evalLo);

            var densities = new double[steps + 1];
            var peak = 0.0;
            for (var s = 0; s <= steps; s++)
            {
                var yVal = evalLo + (evalSpan * (s / (double)steps));
                var d = EvaluateGaussianKde(g.Sorted, yVal, bw);
                densities[s] = d;
                if (d > peak) peak = d;
            }

            if (peak <= 1e-12) peak = 1.0;

            for (var s = 0; s <= steps; s++)
            {
                var yVal = evalLo + (evalSpan * (s / (double)steps));
                var py = yScale.Map(yVal);
                var hw = (float)(densities[s] / peak) * maxHalfW;
                profile[s] = (py, hw);
            }

            context.AddLayer(ChartPathBuilder.CreateViolinDensityLayer(cx, profile, vw, vh, color, color, opacity: 0.55f));

            var q1 = Percentile(g.Sorted, 0.25);
            var med = Percentile(g.Sorted, 0.50);
            var q3 = Percentile(g.Sorted, 0.75);
            var yMed = yScale.Map(med);

            if (showSummary)
            {
                var yQ1 = yScale.Map(q1);
                var yQ3 = yScale.Map(q3);
                Span<(float X, float Y)> iqrLine = [(cx, yQ1), (cx, yQ3)];
                context.AddLayer(ChartPathBuilder.CreateLineLayer(iqrLine, vw, vh, context.Token.TitleColor, strokeWidth: 3f));
                context.AddLayer(ChartPathBuilder.CreateCircleLayer(
                    cx,
                    yMed,
                    3.5f,
                    vw,
                    vh,
                    context.Token.PlotBackgroundColor,
                    strokeColor: context.Token.TitleColor,
                    strokeWidth: 1.8f));
            }

            var topY = yScale.Map(hi + (span * 0.05));
            var botY = yScale.Map(lo - (span * 0.05));
            var formatted = $"Median {LinearScale.FormatValue(med)} (n={g.Sorted.Count})";
            var tip = new ChartTooltipInfo(g.Category, g.Series, formatted, cx, yMed);
            context.AddHitRegion(new ChartHitRegion(cx - maxHalfW, MathF.Min(topY, botY), maxHalfW * 2f, MathF.Max(12f, MathF.Abs(botY - topY)), tip, g.Series));
        }
    }

    private List<(string Category, string Series, List<double> Sorted)> ResolveGroups()
    {
        var result = new List<(string Category, string Series, List<double> Sorted)>();
        var seriesData = SeriesData;
        if (seriesData.Count > 0)
        {
            for (var i = 0; i < seriesData.Count; i++)
            {
                var item = seriesData[i];
                var vals = new List<double>();
                if (item.Samples is not null)
                {
                    for (var j = 0; j < item.Samples.Count; j++)
                    {
                        if (double.IsFinite(item.Samples[j])) vals.Add(item.Samples[j]);
                    }
                }

                if (vals.Count > 0)
                {
                    vals.Sort();
                    result.Add((item.Category, item.Series ?? item.Category, vals));
                }
            }

            return result;
        }

        var flat = Data;
        if (flat.Count == 0)
        {
            return result;
        }

        var map = new Dictionary<string, List<double>>(StringComparer.Ordinal);
        var order = new List<string>();
        for (var i = 0; i < flat.Count; i++)
        {
            var d = flat[i];
            if (!double.IsFinite(d.Value)) continue;
            if (!map.TryGetValue(d.Category, out var list))
            {
                list = [];
                map[d.Category] = list;
                order.Add(d.Category);
            }

            list.Add(d.Value);
        }

        for (var i = 0; i < order.Count; i++)
        {
            var cat = order[i];
            var list = map[cat];
            list.Sort();
            result.Add((cat, cat, list));
        }

        return result;
    }

    private static double ComputeSilvermanBandwidth(List<double> sorted)
    {
        var n = sorted.Count;
        if (n <= 1)
        {
            return 1.0;
        }

        var mean = 0.0;
        for (var i = 0; i < n; i++) mean += sorted[i] / n;

        var variance = 0.0;
        for (var i = 0; i < n; i++)
        {
            var d = sorted[i] - mean;
            variance += (d * d) / Math.Max(1, n - 1);
        }

        var stdDev = double.IsFinite(variance) ? Math.Sqrt(variance) : 0.0;
        if (!double.IsFinite(stdDev) || stdDev <= 1e-9)
        {
            var fallback = Math.Abs(mean) * 0.05;
            return double.IsFinite(fallback) && fallback > 0.5 ? fallback : 0.5;
        }

        var bw = 1.06 * stdDev * Math.Pow(n, -0.2);
        return double.IsFinite(bw) && bw > 1e-9 ? bw : 1.0;
    }

    private static double EvaluateGaussianKde(List<double> samples, double x, double bandwidth)
    {
        var invBw = 1.0 / Math.Max(1e-9, bandwidth);
        var sum = 0.0;
        for (var i = 0; i < samples.Count; i++)
        {
            var u = (x - samples[i]) * invBw;
            sum += Math.Exp(-0.5 * u * u);
        }

        return sum * invBw / (samples.Count * 2.5066282746310002);
    }

    private static double Percentile(List<double> sorted, double p)
    {
        var idx = p * (sorted.Count - 1);
        var lo = (int)Math.Floor(idx);
        var hi = (int)Math.Ceiling(idx);
        return lo == hi ? sorted[lo] : sorted[lo] + ((sorted[hi] - sorted[lo]) * (idx - lo));
    }
}
