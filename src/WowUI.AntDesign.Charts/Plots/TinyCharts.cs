using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.AntDesign.Charts;

/// <summary>Compact zero-chrome sparkline <see cref="TinyLineChart"/> (Ant Design Charts Tiny.Line).</summary>
public sealed class TinyLineChart : ChartCanvasBase
{
    private readonly Signal<IReadOnlyList<double>> _dataSig = new([]);
    private readonly Signal<bool> _smoothSig = new(true);
    private readonly Signal<ColorRgba?> _colorSig = new(null);
    private readonly Signal<float> _lineWidthSig = new(2f);

    /// <summary>Initializes a compact <see cref="TinyLineChart"/> with axes, grid, and legend disabled.</summary>
    public TinyLineChart()
    {
        Width = 180f;
        Height = 60f;
        ShowAxes = false;
        ShowGrid = false;
        ShowLegend = false;
    }

    /// <summary>Numeric sparkline values.</summary>
    public IReadOnlyList<double> Data
    {
        get => _dataSig.Value;
        set => _dataSig.Value = value ?? [];
    }

    /// <summary>Whether the sparkline uses Catmull-Rom smooth spline interpolation (default <see langword="true"/>).</summary>
    public bool Smooth
    {
        get => _smoothSig.Value;
        set => _smoothSig.Value = value;
    }

    /// <summary>Optional stroke color override.</summary>
    public ColorRgba? LineColor
    {
        get => _colorSig.Value;
        set => _colorSig.Value = value;
    }

    /// <summary>Stroke width in logical pixels (default <c>2</c>).</summary>
    public float LineWidth
    {
        get => _lineWidthSig.Value;
        set => _lineWidthSig.Value = float.IsFinite(value) && value > 0f ? value : 2f;
    }

    /// <inheritdoc />
    protected override ChartHoverSnapMode HoverSnapMode => ChartHoverSnapMode.NearestXInPlot;

    /// <inheritdoc />
    protected override (float Left, float Top, float Right, float Bottom) GetPlotPadding() => (4f, 4f, 4f, 4f);

    /// <inheritdoc />
    protected override void BuildChart(ChartRenderContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        TinyChartRenderer.RenderLineOrArea(context, Data, Smooth, LineColor ?? context.Token.GetSeriesColor(0), LineWidth, fillArea: false, fillOpacity: 0f);
    }
}

/// <summary>Compact zero-chrome filled sparkline <see cref="TinyAreaChart"/> (Ant Design Charts Tiny.Area).</summary>
public sealed class TinyAreaChart : ChartCanvasBase
{
    private readonly Signal<IReadOnlyList<double>> _dataSig = new([]);
    private readonly Signal<bool> _smoothSig = new(true);
    private readonly Signal<ColorRgba?> _colorSig = new(null);
    private readonly Signal<float> _fillOpacitySig = new(0.28f);

    /// <summary>Initializes a compact <see cref="TinyAreaChart"/> with axes, grid, and legend disabled.</summary>
    public TinyAreaChart()
    {
        Width = 180f;
        Height = 60f;
        ShowAxes = false;
        ShowGrid = false;
        ShowLegend = false;
    }

    /// <summary>Numeric sparkline values.</summary>
    public IReadOnlyList<double> Data
    {
        get => _dataSig.Value;
        set => _dataSig.Value = value ?? [];
    }

    /// <summary>Whether the area top curve uses smooth spline interpolation (default <see langword="true"/>).</summary>
    public bool Smooth
    {
        get => _smoothSig.Value;
        set => _smoothSig.Value = value;
    }

    /// <summary>Optional fill and stroke color override.</summary>
    public ColorRgba? FillColor
    {
        get => _colorSig.Value;
        set => _colorSig.Value = value;
    }

    /// <summary>Area interior opacity in <c>[0.05, 1]</c> (default <c>0.28</c>).</summary>
    public float FillOpacity
    {
        get => _fillOpacitySig.Value;
        set => _fillOpacitySig.Value = float.IsFinite(value) ? Math.Clamp(value, 0.05f, 1f) : 0.28f;
    }

    /// <inheritdoc />
    protected override ChartHoverSnapMode HoverSnapMode => ChartHoverSnapMode.NearestXInPlot;

    /// <inheritdoc />
    protected override (float Left, float Top, float Right, float Bottom) GetPlotPadding() => (4f, 4f, 4f, 4f);

    /// <inheritdoc />
    protected override void BuildChart(ChartRenderContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        TinyChartRenderer.RenderLineOrArea(context, Data, Smooth, FillColor ?? context.Token.GetSeriesColor(0), strokeWidth: 1.8f, fillArea: true, fillOpacity: FillOpacity);
    }
}

/// <summary>Compact zero-chrome column sparkline <see cref="TinyColumnChart"/> (Ant Design Charts Tiny.Column).</summary>
public sealed class TinyColumnChart : ChartCanvasBase
{
    private readonly Signal<IReadOnlyList<double>> _dataSig = new([]);
    private readonly Signal<ColorRgba?> _colorSig = new(null);
    private readonly Signal<float> _columnWidthRatioSig = new(0.72f);

    /// <summary>Initializes a compact <see cref="TinyColumnChart"/> with axes, grid, and legend disabled.</summary>
    public TinyColumnChart()
    {
        Width = 180f;
        Height = 60f;
        ShowAxes = false;
        ShowGrid = false;
        ShowLegend = false;
    }

    /// <summary>Numeric bar sparkline values.</summary>
    public IReadOnlyList<double> Data
    {
        get => _dataSig.Value;
        set => _dataSig.Value = value ?? [];
    }

    /// <summary>Optional bar fill color override.</summary>
    public ColorRgba? ColumnColor
    {
        get => _colorSig.Value;
        set => _colorSig.Value = value;
    }

    /// <summary>Fraction of each slot occupied by bar geometry (default <c>0.72</c>).</summary>
    public float ColumnWidthRatio
    {
        get => _columnWidthRatioSig.Value;
        set => _columnWidthRatioSig.Value = float.IsFinite(value) ? Math.Clamp(value, 0.2f, 0.95f) : 0.72f;
    }

    /// <inheritdoc />
    protected override (float Left, float Top, float Right, float Bottom) GetPlotPadding() => (4f, 4f, 4f, 4f);

    /// <inheritdoc />
    protected override void BuildChart(ChartRenderContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        TinyChartRenderer.RenderColumn(context, Data, ColumnColor ?? context.Token.GetSeriesColor(0), ColumnWidthRatio);
    }
}

/// <summary>Compact zero-chrome horizontal progress bar <see cref="TinyProgressChart"/> (Ant Design Charts Tiny.Progress).</summary>
public sealed class TinyProgressChart : ChartCanvasBase
{
    private readonly Signal<double> _percentSig = new(0.6);
    private readonly Signal<ColorRgba?> _colorSig = new(null);
    private readonly Signal<float> _barHeightRatioSig = new(0.55f);

    /// <summary>Initializes a compact <see cref="TinyProgressChart"/> with axes, grid, and legend disabled.</summary>
    public TinyProgressChart()
    {
        Width = 180f;
        Height = 28f;
        ShowAxes = false;
        ShowGrid = false;
        ShowLegend = false;
    }

    /// <summary>Progress fraction in <c>[0, 1]</c> (default <c>0.6</c>).</summary>
    public double Percent
    {
        get => _percentSig.Value;
        set => _percentSig.Value = double.IsFinite(value) ? Math.Clamp(value, 0.0, 1.0) : 0.0;
    }

    /// <summary>Optional progress bar fill color override.</summary>
    public ColorRgba? ProgressColor
    {
        get => _colorSig.Value;
        set => _colorSig.Value = value;
    }

    /// <summary>Vertical height fraction of the progress bar inside the canvas (default <c>0.55</c>).</summary>
    public float BarHeightRatio
    {
        get => _barHeightRatioSig.Value;
        set => _barHeightRatioSig.Value = float.IsFinite(value) ? Math.Clamp(value, 0.2f, 1f) : 0.55f;
    }

    /// <inheritdoc />
    protected override (float Left, float Top, float Right, float Bottom) GetPlotPadding() => (4f, 4f, 4f, 4f);

    /// <inheritdoc />
    protected override void BuildChart(ChartRenderContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        TinyChartRenderer.RenderProgress(context, Percent, ProgressColor ?? context.Token.GetSeriesColor(0), BarHeightRatio);
    }
}

/// <summary>Compact zero-chrome circular progress ring <see cref="TinyRingChart"/> (Ant Design Charts Tiny.Ring).</summary>
public sealed class TinyRingChart : ChartCanvasBase
{
    private readonly Signal<double> _percentSig = new(0.68);
    private readonly Signal<ColorRgba?> _colorSig = new(null);
    private readonly Signal<float> _strokeWidthSig = new(6f);

    /// <summary>Initializes a compact <see cref="TinyRingChart"/> with axes, grid, and legend disabled.</summary>
    public TinyRingChart()
    {
        Width = 84f;
        Height = 84f;
        ShowAxes = false;
        ShowGrid = false;
        ShowLegend = false;
    }

    /// <summary>Progress fraction in <c>[0, 1]</c> (default <c>0.68</c>).</summary>
    public double Percent
    {
        get => _percentSig.Value;
        set => _percentSig.Value = double.IsFinite(value) ? Math.Clamp(value, 0.0, 1.0) : 0.0;
    }

    /// <summary>Optional progress arc stroke color override.</summary>
    public ColorRgba? ProgressColor
    {
        get => _colorSig.Value;
        set => _colorSig.Value = value;
    }

    /// <summary>Ring stroke thickness in logical pixels (default <c>6</c>).</summary>
    public float StrokeWidth
    {
        get => _strokeWidthSig.Value;
        set => _strokeWidthSig.Value = float.IsFinite(value) ? Math.Clamp(value, 2f, 20f) : 6f;
    }

    /// <inheritdoc />
    protected override (float Left, float Top, float Right, float Bottom) GetPlotPadding() => (4f, 4f, 4f, 4f);

    /// <inheritdoc />
    protected override void BuildChart(ChartRenderContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        TinyChartRenderer.RenderRing(context, Percent, ProgressColor ?? context.Token.GetSeriesColor(0), StrokeWidth);
    }
}

/// <summary>
/// Unified compact Ant Design Charts Tiny component and factory helper supporting
/// Line, Area, Column, Progress, and Ring sparklines via <see cref="Kind"/>.
/// </summary>
public sealed class TinyChart : ChartCanvasBase
{
    private readonly Signal<TinyChartKind> _kindSig = new(TinyChartKind.Line);
    private readonly Signal<IReadOnlyList<double>> _dataSig = new([]);
    private readonly Signal<double> _percentSig = new(0.65);
    private readonly Signal<bool> _smoothSig = new(true);
    private readonly Signal<ColorRgba?> _colorSig = new(null);

    /// <summary>Initializes a unified <see cref="TinyChart"/> with axes, grid, and legend disabled.</summary>
    public TinyChart()
    {
        Width = 180f;
        Height = 60f;
        ShowAxes = false;
        ShowGrid = false;
        ShowLegend = false;
    }

    /// <summary>Compact chart variant rendered by this component.</summary>
    public TinyChartKind Kind
    {
        get => _kindSig.Value;
        set => _kindSig.Value = value;
    }

    /// <summary>Numeric values used for Line, Area, and Column variants.</summary>
    public IReadOnlyList<double> Data
    {
        get => _dataSig.Value;
        set => _dataSig.Value = value ?? [];
    }

    /// <summary>Normalized completion ratio in <c>[0, 1]</c> used for Progress and Ring variants.</summary>
    public double Percent
    {
        get => _percentSig.Value;
        set => _percentSig.Value = double.IsFinite(value) ? Math.Clamp(value, 0.0, 1.0) : 0.0;
    }

    /// <summary>Whether Line and Area variants use smooth spline interpolation.</summary>
    public bool Smooth
    {
        get => _smoothSig.Value;
        set => _smoothSig.Value = value;
    }

    /// <summary>Optional accent color override.</summary>
    public ColorRgba? AccentColor
    {
        get => _colorSig.Value;
        set => _colorSig.Value = value;
    }

    /// <summary>Factory helper creating a <see cref="TinyLineChart"/>.</summary>
    public static TinyLineChart Line(IReadOnlyList<double> data, bool smooth = true) => new() { Data = data, Smooth = smooth };

    /// <summary>Factory helper creating a <see cref="TinyAreaChart"/>.</summary>
    public static TinyAreaChart Area(IReadOnlyList<double> data, bool smooth = true) => new() { Data = data, Smooth = smooth };

    /// <summary>Factory helper creating a <see cref="TinyColumnChart"/>.</summary>
    public static TinyColumnChart Column(IReadOnlyList<double> data) => new() { Data = data };

    /// <summary>Factory helper creating a <see cref="TinyProgressChart"/>.</summary>
    public static TinyProgressChart Progress(double percent) => new() { Percent = percent };

    /// <summary>Factory helper creating a <see cref="TinyRingChart"/>.</summary>
    public static TinyRingChart Ring(double percent) => new() { Percent = percent };

    /// <inheritdoc />
    protected override ChartHoverSnapMode HoverSnapMode => Kind is TinyChartKind.Line or TinyChartKind.Area
        ? ChartHoverSnapMode.NearestXInPlot
        : ChartHoverSnapMode.ExactOnly;

    /// <inheritdoc />
    protected override (float Left, float Top, float Right, float Bottom) GetPlotPadding() => (4f, 4f, 4f, 4f);

    /// <inheritdoc />
    protected override void BuildChart(ChartRenderContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        var color = AccentColor ?? context.Token.GetSeriesColor(0);
        switch (Kind)
        {
            case TinyChartKind.Area:
                TinyChartRenderer.RenderLineOrArea(context, Data, Smooth, color, strokeWidth: 1.8f, fillArea: true, fillOpacity: 0.28f);
                break;
            case TinyChartKind.Column:
                TinyChartRenderer.RenderColumn(context, Data, color, 0.72f);
                break;
            case TinyChartKind.Progress:
                TinyChartRenderer.RenderProgress(context, Percent, color, 0.55f);
                break;
            case TinyChartKind.Ring:
                TinyChartRenderer.RenderRing(context, Percent, color, 6f);
                break;
            default:
                TinyChartRenderer.RenderLineOrArea(context, Data, Smooth, color, strokeWidth: 2f, fillArea: false, fillOpacity: 0f);
                break;
        }
    }
}

internal static class TinyChartRenderer
{
    public static void RenderLineOrArea(
        ChartRenderContext context,
        IReadOnlyList<double> data,
        bool smooth,
        ColorRgba color,
        float strokeWidth,
        bool fillArea,
        float fillOpacity)
    {
        if (data.Count == 0)
        {
            return;
        }

        var minVal = double.PositiveInfinity;
        var maxVal = double.NegativeInfinity;
        for (var i = 0; i < data.Count; i++)
        {
            if (double.IsFinite(data[i]))
            {
                if (data[i] < minVal) minVal = data[i];
                if (data[i] > maxVal) maxVal = data[i];
            }
        }

        if (!double.IsFinite(minVal))
        {
            return;
        }

        var plot = context.PlotBounds;
        var vw = context.CanvasWidth;
        var vh = context.CanvasHeight;
        var yScale = new LinearScale(minVal, maxVal, plot.Bottom, plot.Top);
        var pts = new (float X, float Y)[data.Count];
        var bots = new (float X, float Y)[data.Count];
        var stepX = data.Count > 1 ? plot.Width / (data.Count - 1) : 0f;

        for (var i = 0; i < data.Count; i++)
        {
            var x = data.Count > 1 ? plot.Left + i * stepX : plot.CenterX;
            var v = double.IsFinite(data[i]) ? data[i] : minVal;
            var y = yScale.Map(v);
            pts[i] = (x, y);
            bots[i] = (x, plot.Bottom);
        }

        if (fillArea && pts.Length >= 2)
        {
            context.AddLayer(ChartPathBuilder.CreateAreaLayer(pts, bots, vw, vh, color, fillOpacity, smooth));
        }

        context.AddLayer(ChartPathBuilder.CreateLineLayer(pts, vw, vh, color, strokeWidth, smooth));

        for (var i = 0; i < pts.Length; i++)
        {
            var (px, py) = pts[i];
            var tip = new ChartTooltipInfo($"#{i + 1}", fillArea ? "Area" : "Line", LinearScale.FormatValue(data[i]), px, py);
            context.AddPointHitRegion(px, py, 10f, tip, "Tiny");
        }
    }

    public static void RenderColumn(ChartRenderContext context, IReadOnlyList<double> data, ColorRgba color, float widthRatio)
    {
        if (data.Count == 0)
        {
            return;
        }

        var minVal = 0.0;
        var maxVal = 0.0;
        for (var i = 0; i < data.Count; i++)
        {
            if (double.IsFinite(data[i]))
            {
                if (data[i] < minVal) minVal = data[i];
                if (data[i] > maxVal) maxVal = data[i];
            }
        }

        var plot = context.PlotBounds;
        var vw = context.CanvasWidth;
        var vh = context.CanvasHeight;
        var yScale = new LinearScale(minVal, Math.Max(maxVal, minVal + 1e-6), plot.Bottom, plot.Top);
        var zeroY = yScale.Map(0.0);
        var slotW = plot.Width / data.Count;
        var barW = MathF.Max(2f, slotW * widthRatio);

        for (var i = 0; i < data.Count; i++)
        {
            var v = double.IsFinite(data[i]) ? data[i] : 0.0;
            var bx = plot.Left + i * slotW + (slotW - barW) * 0.5f;
            var py = yScale.Map(v);
            var top = MathF.Min(zeroY, py);
            var h = MathF.Max(1.5f, MathF.Abs(zeroY - py));
            context.AddLayer(ChartPathBuilder.CreateRectLayer(bx, top, barW, h, vw, vh, color, radius: 1.5f));
            var tip = new ChartTooltipInfo($"#{i + 1}", "Column", LinearScale.FormatValue(v), bx + barW * 0.5f, top);
            context.AddHitRegion(new ChartHitRegion(bx, top, barW, h, tip, "Tiny"));
        }
    }

    public static void RenderProgress(ChartRenderContext context, double percent, ColorRgba color, float heightRatio)
    {
        var p = Math.Clamp(percent, 0.0, 1.0);
        var plot = context.PlotBounds;
        var vw = context.CanvasWidth;
        var vh = context.CanvasHeight;
        var barH = MathF.Max(4f, plot.Height * heightRatio);
        var y = plot.CenterY - barH * 0.5f;
        var radius = barH * 0.5f;

        context.AddLayer(ChartPathBuilder.CreateRectLayer(plot.Left, y, plot.Width, barH, vw, vh, context.Token.GridLineColor, radius));
        var fillW = plot.Width * (float)p;
        if (fillW > 0.5f)
        {
            context.AddLayer(ChartPathBuilder.CreateRectLayer(plot.Left, y, fillW, barH, vw, vh, color, radius));
        }

        var formatted = ChartCanvasBase.FormatPercent(p);
        var tip = new ChartTooltipInfo("Progress", "Completion", formatted, plot.Left + fillW, plot.CenterY);
        context.AddHitRegion(new ChartHitRegion(plot.Left, y, plot.Width, barH, tip, "Progress"));
    }

    public static void RenderRing(ChartRenderContext context, double percent, ColorRgba color, float strokeWidth)
    {
        var p = Math.Clamp(percent, 0.0, 1.0);
        var plot = context.PlotBounds;
        var vw = context.CanvasWidth;
        var vh = context.CanvasHeight;
        var r = MathF.Max(6f, MathF.Min(plot.Width, plot.Height) * 0.5f - strokeWidth * 0.5f);

        context.AddLayer(ChartPathBuilder.CreateArcStrokeLayer(
            plot.CenterX,
            plot.CenterY,
            r,
            -90f,
            360f,
            vw,
            vh,
            context.Token.GridLineColor,
            strokeWidth,
            VectorStrokeCap.Butt));

        var sweep = (float)(p * 360.0);
        if (sweep > 0.2f)
        {
            context.AddLayer(ChartPathBuilder.CreateArcStrokeLayer(
                plot.CenterX,
                plot.CenterY,
                r,
                -90f,
                sweep,
                vw,
                vh,
                color,
                strokeWidth,
                VectorStrokeCap.Round));
        }

        var formatted = ChartCanvasBase.FormatPercent(p);
        var tip = new ChartTooltipInfo("Ring", "Completion", formatted, plot.CenterX, plot.CenterY);
        context.AddPointHitRegion(plot.CenterX, plot.CenterY, r + strokeWidth * 0.5f, tip, "Ring");
    }
}
