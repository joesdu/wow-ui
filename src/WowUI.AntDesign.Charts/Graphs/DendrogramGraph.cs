using WowUI.Reactive;

namespace WowUI.AntDesign.Charts;

/// <summary>
/// Ant Design Charts Dendrogram relation graph aligning all leaf nodes uniformly along the outer
/// boundary with internal cluster nodes joined via crisp orthogonal elbow connectors.
/// </summary>
public sealed class DendrogramGraph : ChartCanvasBase
{
    private readonly Signal<ChartHierarchyNode?> _rootSig = new(null);
    private readonly Signal<bool> _horizontalSig = new(true);
    private readonly Signal<float> _nodeRadiusSig = new(4.2f);

    /// <summary>Initializes a <see cref="DendrogramGraph"/> with Cartesian axes and grid disabled by default.</summary>
    public DendrogramGraph()
    {
        ShowAxes = false;
        ShowGrid = false;
    }

    /// <summary>Hierarchical cluster tree root.</summary>
    public ChartHierarchyNode? Root
    {
        get => _rootSig.Value;
        set => _rootSig.Value = value;
    }

    /// <summary>When <see langword="true"/>, lays out root-to-leaves left-to-right; when <see langword="false"/>, top-to-bottom (default <see langword="true"/>).</summary>
    public bool Horizontal
    {
        get => _horizontalSig.Value;
        set => _horizontalSig.Value = value;
    }

    /// <summary>Cluster and leaf node marker radius in logical pixels (default <c>4.2</c>).</summary>
    public float NodeRadius
    {
        get => _nodeRadiusSig.Value;
        set => _nodeRadiusSig.Value = float.IsFinite(value) ? Math.Clamp(value, 2f, 12f) : 4.2f;
    }

    /// <inheritdoc />
    protected override (float Left, float Top, float Right, float Bottom) GetPlotPadding() => (18f, 16f, 18f, 16f);

    /// <inheritdoc />
    protected override void BuildChart(ChartRenderContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        var root = Root;
        if (root is null)
        {
            return;
        }

        if (root.Children is { Count: > 0 })
        {
            for (var i = 0; i < root.Children.Count; i++)
            {
                var ch = root.Children[i];
                context.RegisterLegendItem(ch.Id, ch.Label, context.Token.GetSeriesColor(i + 1));
            }
        }

        var horizontal = Horizontal;
        var nodeR = NodeRadius;
        var plot = context.PlotBounds;

        var totalLeaves = Math.Max(1, CountVisibleLeaves(root, depth: 0, context));
        var maxDepth = Math.Max(1, ComputeMaxDepth(root, depth: 0, context));
        var leafCursor = 0;

        _ = EmitCluster(
            context,
            root,
            depth: 0,
            maxDepth,
            totalLeaves,
            ref leafCursor,
            horizontal,
            nodeR,
            plot,
            colorIdx: 0,
            seriesKey: root.Id);
    }

    private static (float X, float Y) EmitCluster(
        ChartRenderContext context,
        ChartHierarchyNode node,
        int depth,
        int maxDepth,
        int totalLeaves,
        ref int leafCursor,
        bool horizontal,
        float nodeR,
        ChartPlotBounds plot,
        int colorIdx,
        string seriesKey)
    {
        var vw = context.CanvasWidth;
        var vh = context.CanvasHeight;

        var visibleChildren = new List<(ChartHierarchyNode Child, int ChildColor, string ChildKey)>();
        if (node.Children is { Count: > 0 })
        {
            for (var i = 0; i < node.Children.Count; i++)
            {
                var ch = node.Children[i];
                if (depth == 0 && !context.IsSeriesVisible(ch.Id))
                {
                    continue;
                }

                visibleChildren.Add((ch, depth == 0 ? i + 1 : colorIdx, depth == 0 ? ch.Id : seriesKey));
            }
        }

        float x;
        float y;
        var isLeaf = visibleChildren.Count == 0;
        var color = context.Token.GetSeriesColor(colorIdx);

        if (isLeaf)
        {
            // All leaves align strictly on the outer axis boundary
            var frac = totalLeaves > 1 ? leafCursor / (float)(totalLeaves - 1) : 0.5f;
            leafCursor++;
            if (horizontal)
            {
                x = plot.Right;
                y = plot.Top + frac * plot.Height;
            }
            else
            {
                x = plot.Left + frac * plot.Width;
                y = plot.Bottom;
            }
        }
        else
        {
            var childCoords = new (float X, float Y)[visibleChildren.Count];
            var minCross = float.PositiveInfinity;
            var maxCross = float.NegativeInfinity;

            for (var i = 0; i < visibleChildren.Count; i++)
            {
                var (ch, cCol, cKey) = visibleChildren[i];
                var pt = EmitCluster(context, ch, depth + 1, maxDepth, totalLeaves, ref leafCursor, horizontal, nodeR, plot, cCol, cKey);
                childCoords[i] = pt;
                var cross = horizontal ? pt.Y : pt.X;
                if (cross < minCross) minCross = cross;
                if (cross > maxCross) maxCross = cross;
            }

            var depthFrac = depth / (float)maxDepth;
            if (horizontal)
            {
                x = plot.Left + depthFrac * plot.Width;
                y = (minCross + maxCross) * 0.5f;
            }
            else
            {
                x = (minCross + maxCross) * 0.5f;
                y = plot.Top + depthFrac * plot.Height;
            }

            // Orthogonal dendrogram elbow connectors from this cluster to each child
            for (var i = 0; i < childCoords.Length; i++)
            {
                var (cx, cy) = childCoords[i];
                var edgeColor = context.Token.GetSeriesColor(visibleChildren[i].ChildColor);
                if (horizontal)
                {
                    var midX = x + (cx - x) * 0.5f;
                    Span<(float X, float Y)> elbow = [(x, y), (midX, y), (midX, cy), (cx, cy)];
                    context.AddLayer(ChartPathBuilder.CreateLineLayer(elbow, vw, vh, edgeColor, strokeWidth: 1.5f));
                }
                else
                {
                    var midY = y + (cy - y) * 0.5f;
                    Span<(float X, float Y)> elbow = [(x, y), (x, midY), (cx, midY), (cx, cy)];
                    context.AddLayer(ChartPathBuilder.CreateLineLayer(elbow, vw, vh, edgeColor, strokeWidth: 1.5f));
                }
            }
        }

        context.AddLayer(ChartPathBuilder.CreateCircleLayer(
            x,
            y,
            isLeaf ? nodeR : nodeR * 1.15f,
            vw,
            vh,
            isLeaf ? color : context.Token.PlotBackgroundColor,
            strokeColor: color,
            strokeWidth: 1.8f));

        if (isLeaf)
        {
            if (horizontal)
            {
                context.AddTextAnnotation(
                    x - nodeR - 4f,
                    y,
                    node.Label,
                    9f,
                    context.Token.TitleColor,
                    ChartTextAlign.Right,
                    fontWeight: 500,
                    maxWidth: 68f,
                    boxHeight: 14f);
            }
            else
            {
                context.AddTextAnnotation(
                    x,
                    y + nodeR + 8f,
                    node.Label,
                    9f,
                    context.Token.TitleColor,
                    ChartTextAlign.Center,
                    fontWeight: 500,
                    maxWidth: 58f,
                    boxHeight: 14f);
            }
        }
        else if (depth > 0)
        {
            context.AddTextAnnotation(
                x,
                y - nodeR - 7f,
                node.Label,
                8.5f,
                context.Token.LabelColor,
                ChartTextAlign.Center,
                fontWeight: 500,
                maxWidth: 66f,
                boxHeight: 12f);
        }

        var tip = new ChartTooltipInfo(
            node.Label,
            isLeaf ? "Leaf" : $"Cluster L{depth}",
            node.Subtitle ?? LinearScale.FormatValue(node.Value),
            x,
            y);
        context.AddPointHitRegion(x, y, MathF.Max(8f, nodeR + 4f), tip, seriesKey);
        return (x, y);
    }

    private static int CountVisibleLeaves(ChartHierarchyNode node, int depth, ChartRenderContext context)
    {
        if (node.Children is null || node.Children.Count == 0) return 1;
        var sum = 0;
        for (var i = 0; i < node.Children.Count; i++)
        {
            if (depth == 0 && !context.IsSeriesVisible(node.Children[i].Id)) continue;
            sum += CountVisibleLeaves(node.Children[i], depth + 1, context);
        }

        return Math.Max(1, sum);
    }

    private static int ComputeMaxDepth(ChartHierarchyNode node, int depth, ChartRenderContext context)
    {
        if (node.Children is null || node.Children.Count == 0) return depth;
        var maxD = depth;
        for (var i = 0; i < node.Children.Count; i++)
        {
            if (depth == 0 && !context.IsSeriesVisible(node.Children[i].Id)) continue;
            var d = ComputeMaxDepth(node.Children[i], depth + 1, context);
            if (d > maxD) maxD = d;
        }

        return maxD;
    }
}
