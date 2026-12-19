using WowUI.Reactive;

namespace WowUI.AntDesign.Charts;

/// <summary>
/// Ant Design Charts IndentedTree relation graph laying out hierarchical nodes in a pre-order
/// indented file-tree structure connected by orthogonal L-shaped bus lines.
/// </summary>
public sealed class IndentedTreeGraph : ChartCanvasBase
{
    private readonly Signal<ChartHierarchyNode?> _rootSig = new(null);
    private readonly Signal<float> _indentStepSig = new(28f);
    private readonly Signal<float> _nodeWidthSig = new(104f);

    /// <summary>Initializes an <see cref="IndentedTreeGraph"/> with Cartesian axes and grid disabled by default.</summary>
    public IndentedTreeGraph()
    {
        ShowAxes = false;
        ShowGrid = false;
    }

    /// <summary>Root node of the indented hierarchy.</summary>
    public ChartHierarchyNode? Root
    {
        get => _rootSig.Value;
        set => _rootSig.Value = value;
    }

    /// <summary>Horizontal indentation per tree depth level in logical pixels (default <c>28</c>).</summary>
    public float IndentStep
    {
        get => _indentStepSig.Value;
        set => _indentStepSig.Value = float.IsFinite(value) ? Math.Clamp(value, 12f, 64f) : 28f;
    }

    /// <summary>Node badge width in logical pixels (default <c>104</c>).</summary>
    public float NodeWidth
    {
        get => _nodeWidthSig.Value;
        set => _nodeWidthSig.Value = float.IsFinite(value) ? Math.Clamp(value, 40f, 220f) : 104f;
    }

    /// <inheritdoc />
    protected override (float Left, float Top, float Right, float Bottom) GetPlotPadding() => (14f, 12f, 14f, 12f);

    /// <inheritdoc />
    protected override void BuildChart(ChartRenderContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        var root = Root;
        if (root is null)
        {
            return;
        }

        // Register top-level branches in legend
        if (root.Children is { Count: > 0 })
        {
            for (var i = 0; i < root.Children.Count; i++)
            {
                var ch = root.Children[i];
                context.RegisterLegendItem(ch.Id, ch.Label, context.Token.GetSeriesColor(i + 1));
            }
        }

        var rows = new List<(ChartHierarchyNode Node, int Depth, int ParentRow, int ColorIdx, string SeriesKey)>();
        CollectPreOrder(root, depth: 0, parentRow: -1, colorIdx: 0, seriesKey: root.Id, context, rows);
        if (rows.Count == 0)
        {
            return;
        }

        var maxDepth = 0;
        for (var i = 0; i < rows.Count; i++)
        {
            if (rows[i].Depth > maxDepth) maxDepth = rows[i].Depth;
        }

        var plot = context.PlotBounds;
        var vw = context.CanvasWidth;
        var vh = context.CanvasHeight;

        var rowStep = plot.Height / Math.Max(1, rows.Count);
        var boxH = Math.Clamp(rowStep * 0.68f, 12f, 26f);
        var effIndent = maxDepth > 0
            ? MathF.Min(IndentStep, MathF.Max(12f, (plot.Width - 60f) / maxDepth))
            : IndentStep;
        var baseNodeW = MathF.Min(NodeWidth, MathF.Max(42f, plot.Width - maxDepth * effIndent - 8f));

        var positions = new (float X, float Y, float W, float H)[rows.Count];
        for (var i = 0; i < rows.Count; i++)
        {
            var r = rows[i];
            var x = plot.Left + r.Depth * effIndent;
            var cy = plot.Top + (i + 0.5f) * rowStep;
            var w = MathF.Min(baseNodeW, MathF.Max(28f, plot.Right - x));
            positions[i] = (x, cy - boxH * 0.5f, w, boxH);
        }

        // Draw orthogonal L-connectors from parent bottom-left stem to each child's left edge
        for (var i = 1; i < rows.Count; i++)
        {
            var parentIdx = rows[i].ParentRow;
            if (parentIdx < 0) continue;
            var p = positions[parentIdx];
            var c = positions[i];
            var stemX = p.X + MathF.Min(10f, effIndent * 0.4f);
            var startY = p.Y + p.H;
            var childMidY = c.Y + c.H * 0.5f;

            Span<(float X, float Y)> elbow =
            [
                (stemX, startY),
                (stemX, childMidY),
                (c.X, childMidY)
            ];
            context.AddLayer(ChartPathBuilder.CreateLineLayer(elbow, vw, vh, context.Token.AxisLineColor, strokeWidth: 1.4f));
        }

        // Draw indented node cards
        for (var i = 0; i < rows.Count; i++)
        {
            var (node, depth, _, colorIdx, seriesKey) = rows[i];
            var (x, y, w, h) = positions[i];
            var color = context.Token.GetSeriesColor(colorIdx);

            context.AddLayer(ChartPathBuilder.CreateRectLayer(
                x,
                y,
                w,
                h,
                vw,
                vh,
                color.WithAlpha(depth == 0 ? 0.28f : 0.14f),
                radius: 4f,
                strokeColor: color,
                strokeWidth: 1.2f));

            // Leading tree bullet / expand dot
            context.AddLayer(ChartPathBuilder.CreateCircleLayer(x + 7f, y + h * 0.5f, 2.8f, vw, vh, color));

            if (w >= 26f && h >= 10f)
            {
                context.AddTextAnnotation(
                    x + 14f,
                    y + h * 0.5f,
                    node.Label,
                    Math.Clamp(h * 0.58f, 8.5f, 10.5f),
                    context.Token.TitleColor,
                    ChartTextAlign.Left,
                    fontWeight: depth == 0 ? 600 : 400,
                    maxWidth: MathF.Max(14f, w - 18f),
                    boxHeight: h);
            }

            var tip = new ChartTooltipInfo(
                node.Label,
                node.Tag ?? $"Depth {depth}",
                node.Subtitle ?? LinearScale.FormatValue(node.Value),
                x + w * 0.5f,
                y + h * 0.5f);
            context.AddHitRegion(new ChartHitRegion(x, y, w, h, tip, seriesKey));
        }
    }

    private static void CollectPreOrder(
        ChartHierarchyNode node,
        int depth,
        int parentRow,
        int colorIdx,
        string seriesKey,
        ChartRenderContext context,
        List<(ChartHierarchyNode Node, int Depth, int ParentRow, int ColorIdx, string SeriesKey)> rows)
    {
        var myRow = rows.Count;
        rows.Add((node, depth, parentRow, colorIdx, seriesKey));

        if (node.Children is null || node.Children.Count == 0)
        {
            return;
        }

        for (var i = 0; i < node.Children.Count; i++)
        {
            var child = node.Children[i];
            var childColor = depth == 0 ? i + 1 : colorIdx;
            var childKey = depth == 0 ? child.Id : seriesKey;
            if (depth == 0 && !context.IsSeriesVisible(child.Id))
            {
                continue;
            }

            CollectPreOrder(child, depth + 1, myRow, childColor, childKey, context, rows);
        }
    }
}
