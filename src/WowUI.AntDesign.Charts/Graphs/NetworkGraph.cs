using WowUI.Reactive;

namespace WowUI.AntDesign.Charts;

/// <summary>
/// Ant Design Charts NetworkGraph running a deterministic Fruchterman-Reingold force-directed layout
/// (golden-angle spiral initialization, fixed iteration cooling, zero randomness) to render edges
/// and degree/weight-scaled category-colored nodes.
/// </summary>
public sealed class NetworkGraph : ChartCanvasBase
{
    private readonly Signal<IReadOnlyList<ChartGraphNode>> _nodesSig = new([]);
    private readonly Signal<IReadOnlyList<ChartGraphEdge>> _edgesSig = new([]);
    private readonly Signal<int> _iterationsSig = new(80);
    private readonly Signal<float> _minNodeRadiusSig = new(6f);
    private readonly Signal<float> _maxNodeRadiusSig = new(16f);

    /// <summary>Initializes a <see cref="NetworkGraph"/> with Cartesian axes and grid disabled by default.</summary>
    public NetworkGraph()
    {
        ShowAxes = false;
        ShowGrid = false;
    }

    /// <summary>Network vertices.</summary>
    public IReadOnlyList<ChartGraphNode> Nodes
    {
        get => _nodesSig.Value;
        set => _nodesSig.Value = value ?? [];
    }

    /// <summary>Undirected or weighted network links.</summary>
    public IReadOnlyList<ChartGraphEdge> Edges
    {
        get => _edgesSig.Value;
        set => _edgesSig.Value = value ?? [];
    }

    /// <summary>Fixed Fruchterman-Reingold simulation iterations (default <c>80</c>).</summary>
    public int Iterations
    {
        get => _iterationsSig.Value;
        set => _iterationsSig.Value = Math.Clamp(value, 10, 300);
    }

    /// <summary>Minimum node radius in logical pixels (default <c>6</c>).</summary>
    public float MinNodeRadius
    {
        get => _minNodeRadiusSig.Value;
        set => _minNodeRadiusSig.Value = float.IsFinite(value) ? Math.Clamp(value, 3f, 24f) : 6f;
    }

    /// <summary>Maximum degree/weight-scaled node radius in logical pixels (default <c>16</c>).</summary>
    public float MaxNodeRadius
    {
        get => _maxNodeRadiusSig.Value;
        set => _maxNodeRadiusSig.Value = float.IsFinite(value) ? Math.Clamp(value, 4f, 36f) : 16f;
    }

    /// <inheritdoc />
    protected override (float Left, float Top, float Right, float Bottom) GetPlotPadding() => (18f, 18f, 18f, 18f);

    /// <inheritdoc />
    protected override void BuildChart(ChartRenderContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        var nodes = Nodes;
        var edges = Edges;
        if (nodes.Count == 0)
        {
            return;
        }

        var iterations = Iterations;
        var minR = MinNodeRadius;
        var maxR = MathF.Max(minR, MaxNodeRadius);

        var catIndex = new Dictionary<string, int>(StringComparer.Ordinal);
        var visible = new List<(ChartGraphNode Node, int ColorIdx, string Category)>(nodes.Count);
        var nodeMap = new Dictionary<string, int>(nodes.Count, StringComparer.Ordinal);

        for (var i = 0; i < nodes.Count; i++)
        {
            var n = nodes[i];
            var cat = string.IsNullOrEmpty(n.Category) ? "Cluster" : n.Category!;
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

            nodeMap[n.Id] = visible.Count;
            visible.Add((n, cIdx, cat));
        }

        var count = visible.Count;
        if (count == 0)
        {
            return;
        }

        var degree = new int[count];
        var activeEdges = new List<(int U, int V, ChartGraphEdge Edge)>(edges.Count);
        for (var i = 0; i < edges.Count; i++)
        {
            var e = edges[i];
            if (nodeMap.TryGetValue(e.Source, out var u) && nodeMap.TryGetValue(e.Target, out var v) && u != v)
            {
                activeEdges.Add((u, v, e));
                degree[u]++;
                degree[v]++;
            }
        }

        // Deterministic phyllotaxis spiral initial placement in normalized [-1, 1] space
        var posX = new float[count];
        var posY = new float[count];
        var dispX = new float[count];
        var dispY = new float[count];
        const float goldenAngle = 2.39996323f;

        for (var i = 0; i < count; i++)
        {
            var r = MathF.Sqrt((i + 0.5f) / count);
            var theta = i * goldenAngle;
            posX[i] = r * MathF.Cos(theta);
            posY[i] = r * MathF.Sin(theta);
        }

        // Deterministic Fruchterman-Reingold simulation
        var area = 4f;
        var k = MathF.Sqrt(area / MathF.Max(1f, count));
        var kSq = k * k;
        var temp = 0.35f;
        var cool = temp / (iterations + 1f);

        for (var iter = 0; iter < iterations; iter++)
        {
            Array.Clear(dispX);
            Array.Clear(dispY);

            // Pairwise repulsive forces
            for (var i = 0; i < count; i++)
            {
                for (var j = i + 1; j < count; j++)
                {
                    var dx = posX[i] - posX[j];
                    var dy = posY[i] - posY[j];
                    var distSq = (dx * dx) + (dy * dy) + 1e-4f;
                    var dist = MathF.Sqrt(distSq);
                    var force = kSq / dist;
                    var fx = (dx / dist) * force;
                    var fy = (dy / dist) * force;
                    dispX[i] += fx;
                    dispY[i] += fy;
                    dispX[j] -= fx;
                    dispY[j] -= fy;
                }
            }

            // Spring attractive forces along edges
            for (var e = 0; e < activeEdges.Count; e++)
            {
                var (u, v, _) = activeEdges[e];
                var dx = posX[u] - posX[v];
                var dy = posY[u] - posY[v];
                var dist = MathF.Sqrt((dx * dx) + (dy * dy) + 1e-4f);
                var force = (dist * dist) / MathF.Max(0.01f, k);
                var fx = (dx / dist) * force;
                var fy = (dy / dist) * force;
                dispX[u] -= fx;
                dispY[u] -= fy;
                dispX[v] += fx;
                dispY[v] += fy;
            }

            // Gentle central gravity + temperature-clamped integration
            for (var i = 0; i < count; i++)
            {
                dispX[i] -= posX[i] * 0.15f;
                dispY[i] -= posY[i] * 0.15f;

                var mag = MathF.Sqrt((dispX[i] * dispX[i]) + (dispY[i] * dispY[i]));
                if (mag > 1e-5f)
                {
                    var step = MathF.Min(mag, temp);
                    posX[i] += (dispX[i] / mag) * step;
                    posY[i] += (dispY[i] / mag) * step;
                }
            }

            temp = MathF.Max(0.005f, temp - cool);
        }

        // Normalize simulated coordinates cleanly into PlotBounds
        var minX = float.PositiveInfinity;
        var maxX = float.NegativeInfinity;
        var minY = float.PositiveInfinity;
        var maxY = float.NegativeInfinity;
        for (var i = 0; i < count; i++)
        {
            if (posX[i] < minX) minX = posX[i];
            if (posX[i] > maxX) maxX = posX[i];
            if (posY[i] < minY) minY = posY[i];
            if (posY[i] > maxY) maxY = posY[i];
        }

        var spanX = MathF.Max(0.001f, maxX - minX);
        var spanY = MathF.Max(0.001f, maxY - minY);
        var plot = context.PlotBounds;
        var vw = context.CanvasWidth;
        var vh = context.CanvasHeight;
        var screenX = new float[count];
        var screenY = new float[count];

        for (var i = 0; i < count; i++)
        {
            screenX[i] = count == 1 ? plot.CenterX : plot.Left + (((posX[i] - minX) / spanX) * plot.Width);
            screenY[i] = count == 1 ? plot.CenterY : plot.Top + (((posY[i] - minY) / spanY) * plot.Height);
        }

        // Compute degree/weight scores for node radius scaling
        var scores = new double[count];
        var minScore = double.PositiveInfinity;
        var maxScore = double.NegativeInfinity;
        for (var i = 0; i < count; i++)
        {
            var w = double.IsFinite(visible[i].Node.Weight) ? Math.Max(0.1, visible[i].Node.Weight) : 1.0;
            var score = degree[i] + w;
            scores[i] = score;
            if (score < minScore) minScore = score;
            if (score > maxScore) maxScore = score;
        }

        var scoreSpan = Math.Max(1e-9, maxScore - minScore);

        // Emit translucent edges
        for (var i = 0; i < activeEdges.Count; i++)
        {
            var (u, v, edge) = activeEdges[i];
            Span<(float X, float Y)> pts = [(screenX[u], screenY[u]), (screenX[v], screenY[v])];
            var safeEdgeWeight = double.IsFinite(edge.Weight) ? Math.Max(1.0, edge.Weight) : 1.0;
            var strokeW = Math.Clamp(1f + ((float)Math.Log10(safeEdgeWeight) * 0.7f), 1f, 3f);
            context.AddLayer(ChartPathBuilder.CreateLineLayer(pts, vw, vh, context.Token.AxisLineColor, strokeW, opacity: 0.65f));
        }

        // Emit degree-scaled nodes
        for (var i = 0; i < count; i++)
        {
            var (node, colorIdx, cat) = visible[i];
            var t = (maxScore - minScore) > 1e-6 ? (scores[i] - minScore) / scoreSpan : 0.4;
            var r = minR + ((float)t * (maxR - minR));
            var color = context.Token.GetSeriesColor(colorIdx);

            context.AddLayer(ChartPathBuilder.CreateCircleLayer(
                screenX[i],
                screenY[i],
                r,
                vw,
                vh,
                color,
                strokeColor: context.Token.PlotBackgroundColor,
                strokeWidth: 1.8f));

            var lblY = screenY[i] + r + 8f <= vh - 6f ? screenY[i] + r + 8f : screenY[i] - r - 8f;
            context.AddTextAnnotation(
                screenX[i],
                lblY,
                node.Label,
                9.5f,
                context.Token.TitleColor,
                ChartTextAlign.Center,
                fontWeight: 500,
                maxWidth: 72f,
                boxHeight: 14f);

            var detail = !string.IsNullOrEmpty(node.Subtitle)
                ? node.Subtitle!
                : $"Degree {degree[i]} · Weight {LinearScale.FormatValue(node.Weight)}";
            var tip = new ChartTooltipInfo(node.Label, cat, detail, screenX[i], screenY[i]);
            context.AddPointHitRegion(screenX[i], screenY[i], MathF.Max(9f, r + 2f), tip, cat);
        }
    }
}
