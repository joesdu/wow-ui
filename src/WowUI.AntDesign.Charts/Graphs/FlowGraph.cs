using WowUI.Reactive;

namespace WowUI.AntDesign.Charts;

/// <summary>
/// Ant Design Charts FlowGraph implementing a layered Sugiyama-style DAG layout
/// (topological layer assignment with cycle protection + barycenter crossing reduction)
/// with smooth directed arrows and category-colored node cards.
/// </summary>
public sealed class FlowGraph : ChartCanvasBase
{
    private readonly Signal<IReadOnlyList<ChartGraphNode>> _nodesSig = new([]);
    private readonly Signal<IReadOnlyList<ChartGraphEdge>> _edgesSig = new([]);
    private readonly Signal<float> _nodeWidthSig = new(84f);
    private readonly Signal<float> _nodeHeightSig = new(30f);

    /// <summary>Initializes a <see cref="FlowGraph"/> with Cartesian axes and grid disabled by default.</summary>
    public FlowGraph()
    {
        ShowAxes = false;
        ShowGrid = false;
    }

    /// <summary>DAG vertices to lay out across topological columns.</summary>
    public IReadOnlyList<ChartGraphNode> Nodes
    {
        get => _nodesSig.Value;
        set => _nodesSig.Value = value ?? [];
    }

    /// <summary>Directed edges connecting source nodes to target nodes.</summary>
    public IReadOnlyList<ChartGraphEdge> Edges
    {
        get => _edgesSig.Value;
        set => _edgesSig.Value = value ?? [];
    }

    /// <summary>Maximum node card width in logical pixels (default <c>84</c>).</summary>
    public float NodeWidth
    {
        get => _nodeWidthSig.Value;
        set => _nodeWidthSig.Value = float.IsFinite(value) ? Math.Clamp(value, 28f, 180f) : 84f;
    }

    /// <summary>Maximum node card height in logical pixels (default <c>30</c>).</summary>
    public float NodeHeight
    {
        get => _nodeHeightSig.Value;
        set => _nodeHeightSig.Value = float.IsFinite(value) ? Math.Clamp(value, 16f, 64f) : 30f;
    }

    /// <inheritdoc />
    protected override (float Left, float Top, float Right, float Bottom) GetPlotPadding() => (14f, 14f, 14f, 14f);

    /// <inheritdoc />
    protected override void BuildChart(ChartRenderContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        LayeredGraphRenderer.Render(
            context,
            Nodes,
            Edges,
            ChartFlowDirection.LeftToRight,
            NodeWidth,
            NodeHeight,
            showEdgeLabels: false);
    }
}

/// <summary>
/// Shared Sugiyama-style layered DAG layout and rendering engine used by
/// <see cref="FlowGraph"/> and <see cref="FlowDirectionGraph"/>.
/// </summary>
internal static class LayeredGraphRenderer
{
    public static void Render(
        ChartRenderContext context,
        IReadOnlyList<ChartGraphNode> nodes,
        IReadOnlyList<ChartGraphEdge> edges,
        ChartFlowDirection direction,
        float maxNodeW,
        float maxNodeH,
        bool showEdgeLabels)
    {
        if (nodes.Count == 0)
        {
            return;
        }

        // Register categories in legend and filter visible nodes
        var catIndex = new Dictionary<string, int>(StringComparer.Ordinal);
        var visibleNodes = new List<(ChartGraphNode Node, int ColorIdx, string Category)>(nodes.Count);
        var nodeMap = new Dictionary<string, int>(nodes.Count, StringComparer.Ordinal);

        for (var i = 0; i < nodes.Count; i++)
        {
            var n = nodes[i];
            var cat = string.IsNullOrEmpty(n.Category) ? "Node" : n.Category!;
            if (!catIndex.TryGetValue(cat, out var cIdx))
            {
                cIdx = catIndex.Count;
                catIndex[cat] = cIdx;
                context.RegisterLegendItem(cat, cat, context.Token.GetSeriesColor(cIdx));
            }

            if (!context.IsSeriesVisible(cat) || nodeMap.ContainsKey(n.Id))
            {
                continue;
            }

            nodeMap[n.Id] = visibleNodes.Count;
            visibleNodes.Add((n, cIdx, cat));
        }

        var count = visibleNodes.Count;
        if (count == 0)
        {
            return;
        }

        var activeEdges = new List<(int Src, int Dst, ChartGraphEdge Edge)>(edges.Count);
        var predecessors = new List<int>[count];
        for (var i = 0; i < count; i++) predecessors[i] = [];

        for (var i = 0; i < edges.Count; i++)
        {
            var e = edges[i];
            if (nodeMap.TryGetValue(e.Source, out var s) && nodeMap.TryGetValue(e.Target, out var t) && s != t)
            {
                activeEdges.Add((s, t, e));
                predecessors[t].Add(s);
            }
        }

        // Cycle-safe longest-path layer assignment
        var layerOf = new int[count];
        var relaxLimit = Math.Min(count, 24);
        for (var iter = 0; iter < relaxLimit; iter++)
        {
            var changed = false;
            for (var i = 0; i < activeEdges.Count; i++)
            {
                var (s, t, _) = activeEdges[i];
                if (layerOf[t] < layerOf[s] + 1)
                {
                    layerOf[t] = Math.Min(relaxLimit, layerOf[s] + 1);
                    changed = true;
                }
            }

            if (!changed) break;
        }

        var maxLayer = 0;
        for (var i = 0; i < count; i++)
        {
            if (layerOf[i] > maxLayer) maxLayer = layerOf[i];
        }

        var layerCount = maxLayer + 1;
        var layers = new List<int>[layerCount];
        for (var l = 0; l < layerCount; l++) layers[l] = [];
        for (var i = 0; i < count; i++) layers[layerOf[i]].Add(i);

        // One-pass barycenter crossing reduction per layer
        var orderInLayer = new int[count];
        for (var l = 0; l < layerCount; l++)
        {
            if (l > 0 && layers[l].Count > 1)
            {
                layers[l].Sort((a, b) =>
                {
                    var ba = ComputeBarycenter(predecessors[a], orderInLayer);
                    var bb = ComputeBarycenter(predecessors[b], orderInLayer);
                    var cmp = ba.CompareTo(bb);
                    return cmp != 0 ? cmp : a.CompareTo(b);
                });
            }

            for (var pos = 0; pos < layers[l].Count; pos++)
            {
                orderInLayer[layers[l][pos]] = pos;
            }
        }

        var maxPerLayer = 1;
        for (var l = 0; l < layerCount; l++)
        {
            if (layers[l].Count > maxPerLayer) maxPerLayer = layers[l].Count;
        }

        var plot = context.PlotBounds;
        var vw = context.CanvasWidth;
        var vh = context.CanvasHeight;
        var isHorizontal = direction is ChartFlowDirection.LeftToRight or ChartFlowDirection.RightToLeft;
        var isReversed = direction is ChartFlowDirection.RightToLeft or ChartFlowDirection.BottomToTop;

        float cardW;
        float cardH;
        if (isHorizontal)
        {
            var colSpan = plot.Width / Math.Max(1, layerCount);
            var rowSpan = plot.Height / Math.Max(1, maxPerLayer);
            cardW = Math.Clamp(colSpan * 0.62f, 24f, maxNodeW);
            cardH = Math.Clamp(rowSpan * 0.60f, 16f, maxNodeH);
        }
        else
        {
            var colSpan = plot.Width / Math.Max(1, maxPerLayer);
            var rowSpan = plot.Height / Math.Max(1, layerCount);
            cardW = Math.Clamp(colSpan * 0.68f, 24f, maxNodeW);
            cardH = Math.Clamp(rowSpan * 0.52f, 16f, maxNodeH);
        }

        var centers = new (float Cx, float Cy)[count];
        for (var l = 0; l < layerCount; l++)
        {
            var list = layers[l];
            var layerFrac = layerCount > 1 ? l / (float)(layerCount - 1) : 0.5f;
            if (isReversed) layerFrac = 1f - layerFrac;

            for (var pos = 0; pos < list.Count; pos++)
            {
                var crossFrac = (pos + 0.5f) / Math.Max(1, list.Count);
                if (isHorizontal)
                {
                    var usableW = MathF.Max(1f, plot.Width - cardW);
                    var cx = plot.Left + (cardW * 0.5f) + (layerFrac * usableW);
                    var cy = plot.Top + (crossFrac * plot.Height);
                    centers[list[pos]] = (cx, cy);
                }
                else
                {
                    var usableH = MathF.Max(1f, plot.Height - cardH);
                    var cx = plot.Left + (crossFrac * plot.Width);
                    var cy = plot.Top + (cardH * 0.5f) + (layerFrac * usableH);
                    centers[list[pos]] = (cx, cy);
                }
            }
        }

        // Emit directed arrows first so node cards paint cleanly above edges
        for (var i = 0; i < activeEdges.Count; i++)
        {
            var (s, t, edge) = activeEdges[i];
            var sc = centers[s];
            var tc = centers[t];

            float x0;
            float y0;
            float x1;
            float y1;
            if (isHorizontal)
            {
                var sign = tc.Cx >= sc.Cx ? 1f : -1f;
                x0 = sc.Cx + (sign * (cardW * 0.5f));
                y0 = sc.Cy;
                x1 = tc.Cx - (sign * (cardW * 0.5f));
                y1 = tc.Cy;
            }
            else
            {
                var sign = tc.Cy >= sc.Cy ? 1f : -1f;
                x0 = sc.Cx;
                y0 = sc.Cy + (sign * (cardH * 0.5f));
                x1 = tc.Cx;
                y1 = tc.Cy - (sign * (cardH * 0.5f));
            }

            var safeEdgeWeight = double.IsFinite(edge.Weight) ? Math.Max(1.0, edge.Weight) : 1.0;
            var edgeW = Math.Clamp(1.2f + ((float)Math.Log10(safeEdgeWeight) * 0.8f), 1.2f, 3.2f);
            var (line, arrow) = ChartPathBuilder.CreateDirectedArrowLayers(
                x0,
                y0,
                x1,
                y1,
                vw,
                vh,
                context.Token.AxisLineColor,
                strokeWidth: edgeW,
                headSize: 7f,
                curved: true);
            context.AddLayer(line);
            context.AddLayer(arrow);

            var midX = (x0 + x1) * 0.5f;
            var midY = (y0 + y1) * 0.5f;
            if (showEdgeLabels && !string.IsNullOrEmpty(edge.Label))
            {
                var pillW = Math.Clamp((edge.Label.Length * 5.2f) + 8f, 20f, 64f);
                var pillH = 12f;
                context.AddLayer(ChartPathBuilder.CreateRectLayer(
                    midX - (pillW * 0.5f),
                    midY - (pillH * 0.5f),
                    pillW,
                    pillH,
                    vw,
                    vh,
                    context.Token.PlotBackgroundColor,
                    radius: 6f,
                    strokeColor: context.Token.GetSeriesColor(visibleNodes[s].ColorIdx),
                    strokeWidth: 1f));
                context.AddTextAnnotation(
                    midX,
                    midY,
                    edge.Label,
                    8.5f,
                    context.Token.LabelColor,
                    ChartTextAlign.Center,
                    fontWeight: 500,
                    maxWidth: MathF.Max(16f, pillW - 4f),
                    boxHeight: pillH);
            }

            var edgeTitle = $"{visibleNodes[s].Node.Label} -> {visibleNodes[t].Node.Label}";
            var edgeDetail = !string.IsNullOrEmpty(edge.Label)
                ? edge.Label!
                : LinearScale.FormatValue(edge.Weight);
            var edgeTip = new ChartTooltipInfo(edgeTitle, "Edge", edgeDetail, midX, midY);
            context.AddPointHitRegion(midX, midY, 8f, edgeTip, visibleNodes[s].Category);
        }

        // Emit node cards
        for (var i = 0; i < count; i++)
        {
            var (node, colorIdx, cat) = visibleNodes[i];
            var (cx, cy) = centers[i];
            var rx = cx - (cardW * 0.5f);
            var ry = cy - (cardH * 0.5f);
            var color = context.Token.GetSeriesColor(colorIdx);

            context.AddLayer(ChartPathBuilder.CreateRectLayer(
                rx,
                ry,
                cardW,
                cardH,
                vw,
                vh,
                color.WithAlpha(0.16f),
                radius: 5f,
                strokeColor: color,
                strokeWidth: 1.5f));

            // Left status bar accent inside node card
            context.AddLayer(ChartPathBuilder.CreateRectLayer(rx, ry, 4f, cardH, vw, vh, color, radius: 2f));

            context.AddTextAnnotation(
                cx + 2f,
                cy,
                node.Label,
                Math.Clamp(cardH * 0.38f, 9f, 11f),
                context.Token.TitleColor,
                ChartTextAlign.Center,
                fontWeight: 600,
                maxWidth: MathF.Max(16f, cardW - 8f),
                boxHeight: cardH);

            var detail = !string.IsNullOrEmpty(node.Subtitle)
                ? node.Subtitle!
                : LinearScale.FormatValue(node.Weight);
            var tip = new ChartTooltipInfo(node.Label, cat, detail, cx, cy);
            context.AddHitRegion(new ChartHitRegion(rx, ry, cardW, cardH, tip, cat));
        }
    }

    private static float ComputeBarycenter(List<int> preds, int[] orderInLayer)
    {
        if (preds.Count == 0)
        {
            return 0f;
        }

        var sum = 0f;
        for (var i = 0; i < preds.Count; i++)
        {
            sum += orderInLayer[preds[i]];
        }

        return sum / preds.Count;
    }
}
