using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.AntDesign.Charts;

/// <summary>
/// Ant Design Charts Treemap plot performing recursive squarified rectangle partitioning
/// over hierarchical data with branch-coded colors and tile hit regions.
/// </summary>
public sealed class TreemapChart : ChartCanvasBase
{
    private readonly Signal<ChartHierarchyNode?> _rootSig = new(null);
    private readonly Signal<float> _tileGapSig = new(2f);
    private readonly Signal<float> _tileRadiusSig = new(2f);

    /// <summary>Initializes a <see cref="TreemapChart"/> with Cartesian axes and grid disabled by default.</summary>
    public TreemapChart()
    {
        ShowAxes = false;
        ShowGrid = false;
    }

    /// <summary>Hierarchical root node partitioned into proportional rectangular tiles.</summary>
    public ChartHierarchyNode? Root
    {
        get => _rootSig.Value;
        set => _rootSig.Value = value;
    }

    /// <summary>Gap between adjacent treemap tiles in logical pixels (default <c>2</c>).</summary>
    public float TileGap
    {
        get => _tileGapSig.Value;
        set => _tileGapSig.Value = float.IsFinite(value) ? Math.Clamp(value, 0f, 10f) : 2f;
    }

    /// <summary>Corner radius of each treemap tile in logical pixels (default <c>2</c>).</summary>
    public float TileRadius
    {
        get => _tileRadiusSig.Value;
        set => _tileRadiusSig.Value = float.IsFinite(value) ? Math.Clamp(value, 0f, 10f) : 2f;
    }

    /// <inheritdoc />
    protected override (float Left, float Top, float Right, float Bottom) GetPlotPadding() => (8f, 8f, 8f, 8f);

    /// <inheritdoc />
    protected override void BuildChart(ChartRenderContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        var root = Root;
        if (root is null)
        {
            return;
        }

        var gap = TileGap;
        var radius = TileRadius;
        var plot = context.PlotBounds;

        if (root.Children is null || root.Children.Count == 0)
        {
            var color = context.Token.GetSeriesColor(0);
            context.RegisterLegendItem(root.Id, root.Label, color);
            if (context.IsSeriesVisible(root.Id))
            {
                EmitLeafTile(context, root, root.Value, plot.Left, plot.Top, plot.Width, plot.Height, color, root.Id, radius);
            }

            return;
        }

        var topItems = new List<(ChartHierarchyNode Node, double Value, int ColorIdx)>(root.Children.Count);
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
                topItems.Add((ch, v, i));
            }
        }

        if (topItems.Count == 0)
        {
            return;
        }

        topItems.Sort(static (a, b) => b.Value.CompareTo(a.Value));
        LayoutSquarified(
            context,
            topItems,
            plot.Left,
            plot.Top,
            plot.Width,
            plot.Height,
            depth: 0,
            inheritedColor: null,
            inheritedKey: null,
            gap,
            radius);
    }

    private static void LayoutSquarified(
        ChartRenderContext context,
        List<(ChartHierarchyNode Node, double Value, int ColorIdx)> items,
        float x,
        float y,
        float width,
        float height,
        int depth,
        ColorRgba? inheritedColor,
        string? inheritedKey,
        float gap,
        float radius)
    {
        if (items.Count == 0 || width <= 1f || height <= 1f)
        {
            return;
        }

        var totalValue = 0.0;
        for (var i = 0; i < items.Count; i++) totalValue += items[i].Value;
        if (totalValue <= 1e-12)
        {
            return;
        }

        var rx = x;
        var ry = y;
        var rw = width;
        var rh = height;
        var startIdx = 0;
        var remainingVal = totalValue;

        while (startIdx < items.Count && rw > 1f && rh > 1f)
        {
            var horizontalStrip = rw >= rh;
            var shortSide = horizontalStrip ? rh : rw;
            var totalArea = (double)rw * rh;
            var scale = totalArea / Math.Max(1e-12, remainingVal);

            var rowEnd = startIdx + 1;
            var rowSum = items[startIdx].Value;
            var bestWorst = WorstAspectRatio(items, startIdx, rowEnd, rowSum * scale, shortSide);

            while (rowEnd < items.Count)
            {
                var nextSum = rowSum + items[rowEnd].Value;
                var candidateWorst = WorstAspectRatio(items, startIdx, rowEnd + 1, nextSum * scale, shortSide);
                if (candidateWorst <= bestWorst)
                {
                    rowSum = nextSum;
                    bestWorst = candidateWorst;
                    rowEnd++;
                }
                else
                {
                    break;
                }
            }

            var stripArea = rowSum * scale;
            var stripThickness = shortSide > 0.001f ? (float)(stripArea / shortSide) : 0f;
            var cursor = horizontalStrip ? ry : rx;

            for (var i = startIdx; i < rowEnd; i++)
            {
                var item = items[i];
                var frac = rowSum > 1e-12 ? (float)(item.Value / rowSum) : 1f / (rowEnd - startIdx);
                var len = shortSide * frac;

                float tx;
                float ty;
                float tw;
                float th;
                if (horizontalStrip)
                {
                    tx = rx;
                    ty = cursor;
                    tw = stripThickness;
                    th = len;
                }
                else
                {
                    tx = cursor;
                    ty = ry;
                    tw = len;
                    th = stripThickness;
                }

                var tileColor = inheritedColor ?? context.Token.GetSeriesColor(item.ColorIdx);
                if (depth > 0)
                {
                    var tint = ((i % 4) * 0.07f);
                    tileColor = context.Token.IsDark
                        ? FastColor.Lighten(tileColor, tint)
                        : FastColor.Mix(tileColor, context.Token.PlotBackgroundColor, tint);
                }

                var seriesKey = inheritedKey ?? item.Node.Id;
                var inset = MathF.Min(gap * 0.5f, MathF.Min(tw, th) * 0.2f);
                var ix = tx + inset;
                var iy = ty + inset;
                var iw = MathF.Max(1f, tw - inset * 2f);
                var ih = MathF.Max(1f, th - inset * 2f);

                if (item.Node.Children is { Count: > 0 })
                {
                    var children = new List<(ChartHierarchyNode Node, double Value, int ColorIdx)>(item.Node.Children.Count);
                    for (var c = 0; c < item.Node.Children.Count; c++)
                    {
                        var ch = item.Node.Children[c];
                        var cv = ComputeSubtreeValue(ch);
                        if (cv > 0.0) children.Add((ch, cv, item.ColorIdx));
                    }

                    children.Sort(static (a, b) => b.Value.CompareTo(a.Value));
                    LayoutSquarified(context, children, ix, iy, iw, ih, depth + 1, tileColor, seriesKey, MathF.Max(1f, gap * 0.75f), radius);
                }
                else
                {
                    EmitLeafTile(context, item.Node, item.Value, ix, iy, iw, ih, tileColor, seriesKey, radius);
                }

                cursor += len;
            }

            if (horizontalStrip)
            {
                rx += stripThickness;
                rw -= stripThickness;
            }
            else
            {
                ry += stripThickness;
                rh -= stripThickness;
            }

            remainingVal -= rowSum;
            startIdx = rowEnd;
        }
    }

    private static void EmitLeafTile(
        ChartRenderContext context,
        ChartHierarchyNode node,
        double value,
        float x,
        float y,
        float w,
        float h,
        ColorRgba color,
        string seriesKey,
        float radius)
    {
        context.AddLayer(ChartPathBuilder.CreateRectLayer(
            x,
            y,
            w,
            h,
            context.CanvasWidth,
            context.CanvasHeight,
            color,
            radius: radius,
            strokeColor: context.Token.PlotBackgroundColor,
            strokeWidth: 1f));

        if (w >= 38f && h >= 18f)
        {
            var labelText = h >= 34f && w >= 66f ? $"{node.Label} ({LinearScale.FormatValue(value)})" : node.Label;
            context.AddTextAnnotation(
                x + w * 0.5f,
                y + h * 0.5f,
                labelText,
                10.5f,
                new ColorRgba(255, 255, 255, 255),
                ChartTextAlign.Center,
                fontWeight: 600,
                maxWidth: MathF.Max(24f, w - 6f),
                boxHeight: MathF.Max(14f, h - 4f));
        }

        var tip = new ChartTooltipInfo(node.Label, node.Tag ?? seriesKey, LinearScale.FormatValue(value), x + w * 0.5f, y + h * 0.5f);
        context.AddHitRegion(new ChartHitRegion(x, y, w, h, tip, seriesKey));
    }

    private static double WorstAspectRatio(
        List<(ChartHierarchyNode Node, double Value, int ColorIdx)> items,
        int start,
        int end,
        double rowArea,
        float shortSide)
    {
        if (rowArea <= 1e-12 || shortSide <= 0.001f)
        {
            return double.PositiveInfinity;
        }

        var rowSum = 0.0;
        var minV = double.PositiveInfinity;
        var maxV = double.NegativeInfinity;
        for (var i = start; i < end; i++)
        {
            var v = items[i].Value;
            rowSum += v;
            if (v < minV) minV = v;
            if (v > maxV) maxV = v;
        }

        if (minV <= 1e-12)
        {
            return double.PositiveInfinity;
        }

        var w2 = shortSide * shortSide;
        var areaScale = rowArea / Math.Max(1e-12, rowSum);
        var maxA = maxV * areaScale;
        var minA = minV * areaScale;
        var r2 = rowArea * rowArea;
        return Math.Max((w2 * maxA) / r2, r2 / (w2 * minA));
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
