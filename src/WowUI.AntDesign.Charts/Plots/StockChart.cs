using WowUI.Reactive;

namespace WowUI.AntDesign.Charts;

/// <summary>
/// Ant Design Charts Stock (OHLC candlestick) plot rendering high/low wicks and open/close bodies
/// colored semantically via <see cref="ChartThemeToken.RisingColor"/> and <see cref="ChartThemeToken.FallingColor"/>.
/// </summary>
public sealed class StockChart : ChartCanvasBase
{
    private readonly Signal<IReadOnlyList<ChartStockDatum>> _dataSig = new([]);
    private readonly Signal<float> _bodyWidthRatioSig = new(0.62f);

    /// <summary>Ordered OHLC trading sessions.</summary>
    public IReadOnlyList<ChartStockDatum> Data
    {
        get => _dataSig.Value;
        set => _dataSig.Value = value ?? [];
    }

    /// <summary>Fraction of each date band occupied by the candlestick body (default <c>0.62</c>).</summary>
    public float BodyWidthRatio
    {
        get => _bodyWidthRatioSig.Value;
        set => _bodyWidthRatioSig.Value = float.IsFinite(value) ? Math.Clamp(value, 0.2f, 0.9f) : 0.62f;
    }

    /// <inheritdoc />
    protected override void BuildChart(ChartRenderContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        var data = Data;
        var bodyRatio = BodyWidthRatio;

        ChartPathBuilder.AppendCartesianChrome(context, horizontalGridLines: 4);
        context.RegisterLegendItem("Rising", "Rising", context.Token.RisingColor);
        context.RegisterLegendItem("Falling", "Falling", context.Token.FallingColor);

        if (data.Count == 0)
        {
            return;
        }

        var dates = new List<string>(data.Count);
        var minPrice = double.PositiveInfinity;
        var maxPrice = double.NegativeInfinity;
        for (var i = 0; i < data.Count; i++)
        {
            var d = data[i];
            dates.Add(d.Date);
            context.AddXAxisLabel(d.Date);
            var lo = Math.Min(d.Low, Math.Min(d.Open, d.Close));
            var hi = Math.Max(d.High, Math.Max(d.Open, d.Close));
            if (double.IsFinite(lo) && lo < minPrice) minPrice = lo;
            if (double.IsFinite(hi) && hi > maxPrice) maxPrice = hi;
        }

        if (!double.IsFinite(minPrice) || !double.IsFinite(maxPrice))
        {
            return;
        }

        var plot = context.PlotBounds;
        var xScale = new BandScale(dates, plot.Left, plot.Right, paddingInner: 0.22f, paddingOuter: 0.12f);
        var yScale = LinearScale.CreateNice(minPrice, maxPrice, plot.Bottom, plot.Top, includeZero: false);
        var yTicks = yScale.GenerateTicks(5);
        for (var i = 0; i < yTicks.Length; i++)
        {
            context.AddYAxisLabel(LinearScale.FormatValue(yTicks[i]));
        }

        var vw = context.CanvasWidth;
        var vh = context.CanvasHeight;
        var bodyW = MathF.Max(3f, xScale.Bandwidth * bodyRatio);

        for (var i = 0; i < data.Count; i++)
        {
            var d = data[i];
            var isRising = d.Close >= d.Open;
            var seriesKey = isRising ? "Rising" : "Falling";
            if (!context.IsSeriesVisible(seriesKey))
            {
                continue;
            }

            var cx = xScale.GetCenter(i);
            var openY = yScale.Map(d.Open);
            var closeY = yScale.Map(d.Close);
            var highY = yScale.Map(d.High);
            var lowY = yScale.Map(d.Low);
            var color = isRising ? context.Token.RisingColor : context.Token.FallingColor;

            var (wick, body) = ChartPathBuilder.CreateCandlestickLayers(cx, openY, closeY, highY, lowY, bodyW, vw, vh, color);
            context.AddLayer(wick);
            context.AddLayer(body);

            var topY = MathF.Min(highY, MathF.Min(openY, closeY));
            var botY = MathF.Max(lowY, MathF.Max(openY, closeY));
            var formatted = $"O:{LinearScale.FormatValue(d.Open)} H:{LinearScale.FormatValue(d.High)} L:{LinearScale.FormatValue(d.Low)} C:{LinearScale.FormatValue(d.Close)}";
            var tip = new ChartTooltipInfo(d.Date, seriesKey, formatted, cx, closeY);
            context.AddHitRegion(new ChartHitRegion(cx - bodyW * 0.5f, topY, bodyW, MathF.Max(8f, botY - topY), tip, seriesKey));
        }
    }
}
