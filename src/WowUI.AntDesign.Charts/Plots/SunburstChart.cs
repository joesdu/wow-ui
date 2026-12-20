using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.AntDesign.Charts;

/// <summary>
/// Ant Design Charts Sunburst plot rendering multi-ring concentric hierarchical annular wedges
/// partitioned angularly by recursive subtree value.
/// </summary>
public sealed class SunburstChart : ChartCanvasBase
{
    private readonly Signal<ChartHierarchyNode?> _rootSig = new(null);
    private readonly Signal<float> _innerRadiusRatioSig = new(0.16f);
    private readonly Signal<float> _padAngleDegSig = new(0.8f);

    /// <summary>Initializes a <see cref="SunburstChart"/> with Cartesian axes and grid disabled by default.</summary>
    public SunburstChart()
    {
        ShowAxes = false;
        ShowGrid = false;
    }

    /// <summary>Hierarchical root node whose descendants form concentric sunburst rings.</summary>
    public ChartHierarchyNode? Root
    {
        get => _rootSig.Value;
        set => _rootSig.Value = value;
    }

    /// <summary>Inner center hole radius fraction in <c>[0, 0.5]</c> (default <c>0.16</c>).</summary>
    public float InnerRadiusRatio
    {
        get => _innerRadiusRatioSig.Value;
        set => _innerRadiusRatioSig.Value = float.IsFinite(value) ? Math.Clamp(value, 0f, 0.5f) : 0.16f;
    }

    /// <summary>Angular separator padding in degrees between sibling arcs (default <c>0.8</c>).</summary>
    public float PadAngleDeg
    {
        get => _padAngleDegSig.Value;
        set => _padAngleDegSig.Value = float.IsFinite(value) ? Math.Clamp(value, 0f, 4f) : 0.8f;
    }

    /// <inheritdoc />
    protected override (float Left, float Top, float Right, float Bottom) GetPlotPadding() => (12f, 12f, 12f, 12f);

    /// <inheritdoc />
    protected override void BuildChart(ChartRenderContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        var root = Root;
        if (root is null)
        {
            return;
        }

        var innerRatio = InnerRadiusRatio;
        var padDeg = PadAngleDeg;
        var maxDepth = Math.Max(1, ComputeMaxDepth(root));

        var plot = context.PlotBounds;
        var outerR = MathF.Max(18f, MathF.Min(plot.Width, plot.Height) * 0.46f);
        var innerR = outerR * innerRatio;
        var ringWidth = (outerR - innerR) / maxDepth;

        if (root.Children is null || root.Children.Count == 0)
        {
            var col = context.Token.GetSeriesColor(0);
            context.RegisterLegendItem(root.Id, root.Label, col);
            if (context.IsSeriesVisible(root.Id))
            {
                context.AddLayer(ChartPathBuilder.CreateArcWedgeLayer(
                    plot.CenterX,
                    plot.CenterY,
                    innerR,
                    outerR,
                    -90f,
                    359.5f,
                    context.CanvasWidth,
                    context.CanvasHeight,
                    col));
                var tip = new ChartTooltipInfo(root.Label, root.Tag ?? "Root", LinearScale.FormatValue(root.Value), plot.CenterX, plot.CenterY);
                context.AddPolarHitRegion(plot.CenterX, plot.CenterY, innerR, outerR, -90f, 360f, plot.CenterX, plot.CenterY, outerR * 0.5f, tip, root.Id);
            }

            return;
        }

        var visibleTop = new List<(ChartHierarchyNode Node, double Value, int ColorIdx)>(root.Children.Count);
        var total = 0.0;
        for (var i = 0; i < root.Children.Count; i++)
        {
            var ch = root.Children[i];
            context.RegisterLegendItem(ch.Id, ch.Label, context.Token.GetSeriesColor(i));
            if (!context.IsSeriesVisible(ch.Id))
            {
                continue;
            }

            var v = ComputeSubtreeValue(ch);
            if (v > 0.0)
            {
                visibleTop.Add((ch, v, i));
                total += v;
            }
        }

        if (visibleTop.Count == 0 || total <= 1e-12)
        {
            return;
        }

        var angle = -90f;
        for (var i = 0; i < visibleTop.Count; i++)
        {
            var (node, val, colorIdx) = visibleTop[i];
            var sweep = (float)((val / total) * 360.0);
            EmitRingNode(
                context,
                node,
                val,
                depth: 0,
                plot.CenterX,
                plot.CenterY,
                innerR,
                ringWidth,
                angle,
                sweep,
                padDeg,
                context.Token.GetSeriesColor(colorIdx),
                node.Id);
            angle += sweep;
        }
    }

    private static void EmitRingNode(
        ChartRenderContext context,
        ChartHierarchyNode node,
        double nodeVal,
        int depth,
        float cx,
        float cy,
        float baseInnerR,
        float ringWidth,
        float startDeg,
        float sweepDeg,
        float padDeg,
        ColorRgba baseColor,
        string topSeriesKey)
    {
        if (sweepDeg < 0.25f)
        {
            return;
        }

        var r0 = baseInnerR + depth * ringWidth + 0.6f;
        var r1 = baseInnerR + (depth + 1) * ringWidth - 0.6f;
        var effectivePad = MathF.Min(padDeg, sweepDeg * 0.2f);
        var color = depth == 0
            ? baseColor
            : (context.Token.IsDark
                ? FastColor.Darken(baseColor, Math.Clamp(depth * 0.12f, 0f, 0.45f))
                : FastColor.Lighten(baseColor, Math.Clamp(depth * 0.14f, 0f, 0.5f)));

        context.AddLayer(ChartPathBuilder.CreateArcWedgeLayer(
            cx,
            cy,
            r0,
            r1,
            startDeg + effectivePad * 0.5f,
            MathF.Max(0.2f, sweepDeg - effectivePad),
            context.CanvasWidth,
            context.CanvasHeight,
            color,
            strokeColor: context.Token.PlotBackgroundColor,
            strokeWidth: 1f));

        var midAngle = (startDeg + sweepDeg * 0.5f) * (MathF.PI / 180f);
        var midR = (r0 + r1) * 0.5f;
        var hx = cx + midR * MathF.Cos(midAngle);
        var hy = cy + midR * MathF.Sin(midAngle);
        var tip = new ChartTooltipInfo(node.Label, node.Tag ?? topSeriesKey, LinearScale.FormatValue(nodeVal), hx, hy);
        context.AddPolarHitRegion(
            cx,
            cy,
            r0,
            r1,
            startDeg + effectivePad * 0.5f,
            MathF.Max(0.2f, sweepDeg - effectivePad),
            hx,
            hy,
            MathF.Max(7f, ringWidth * 0.4f),
            tip,
            topSeriesKey);

        if (node.Children is null || node.Children.Count == 0 || nodeVal <= 1e-12)
        {
            return;
        }

        var childTotal = 0.0;
        for (var i = 0; i < node.Children.Count; i++)
        {
            childTotal += ComputeSubtreeValue(node.Children[i]);
        }

        if (childTotal <= 1e-12)
        {
            return;
        }

        var cursor = startDeg;
        for (var i = 0; i < node.Children.Count; i++)
        {
            var child = node.Children[i];
            var cv = ComputeSubtreeValue(child);
            var childSweep = (float)((cv / childTotal) * sweepDeg);
            EmitRingNode(context, child, cv, depth + 1, cx, cy, baseInnerR, ringWidth, cursor, childSweep, padDeg, baseColor, topSeriesKey);
            cursor += childSweep;
        }
    }

    private static int ComputeMaxDepth(ChartHierarchyNode node)
    {
        if (node.Children is null || node.Children.Count == 0)
        {
            return 0;
        }

        var maxChild = 0;
        for (var i = 0; i < node.Children.Count; i++)
        {
            var d = ComputeMaxDepth(node.Children[i]);
            if (d > maxChild) maxChild = d;
        }

        return maxChild + 1;
    }

    private static double ComputeSubtreeValue(ChartHierarchyNode node)
    {
        if (node.Children is null || node.Children.Count == 0)
        {
            return double.IsFinite(node.Value) && node.Value > 0.0 ? node.Value : 1.0;
        }

        var sum = 0.0;
        for (var i = 0; i < node.Children.Count; i++)
        {
            sum += ComputeSubtreeValue(node.Children[i]);
        }

        return sum > 0.0 ? sum : Math.Max(1.0, node.Value);
    }
}
