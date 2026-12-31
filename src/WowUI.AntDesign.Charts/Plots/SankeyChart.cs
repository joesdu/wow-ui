using WowUI.Reactive;

namespace WowUI.AntDesign.Charts;

/// <summary>
/// Ant Design Charts Sankey flow diagram computing topological column depths, proportional vertical
/// node bars, and smooth cubic Bezier flow ribbons between source and target nodes.
/// </summary>
public sealed class SankeyChart : ChartCanvasBase
{
    private readonly Signal<IReadOnlyList<ChartSankeyLink>> _linksSig = new([]);
    private readonly Signal<float> _nodeWidthSig = new(14f);
    private readonly Signal<float> _nodePaddingSig = new(10f);
    private readonly Signal<float> _linkOpacitySig = new(0.42f);

    /// <summary>Initializes a <see cref="SankeyChart"/> with Cartesian axes and grid disabled by default.</summary>
    public SankeyChart()
    {
        ShowAxes = false;
        ShowGrid = false;
    }

    /// <summary>Weighted directed flow links between source and target node identifiers.</summary>
    public IReadOnlyList<ChartSankeyLink> Links
    {
        get => _linksSig.Value;
        set => _linksSig.Value = value ?? [];
    }

    /// <summary>Vertical node bar width in logical pixels (default <c>14</c>).</summary>
    public float NodeWidth
    {
        get => _nodeWidthSig.Value;
        set => _nodeWidthSig.Value = float.IsFinite(value) ? Math.Clamp(value, 6f, 36f) : 14f;
    }

    /// <summary>Minimum vertical gap between nodes in the same column (default <c>10</c>).</summary>
    public float NodePadding
    {
        get => _nodePaddingSig.Value;
        set => _nodePaddingSig.Value = float.IsFinite(value) ? Math.Clamp(value, 2f, 32f) : 10f;
    }

    /// <summary>Opacity of cubic Bezier flow ribbons in <c>[0.1, 0.95]</c> (default <c>0.42</c>).</summary>
    public float LinkOpacity
    {
        get => _linkOpacitySig.Value;
        set => _linkOpacitySig.Value = float.IsFinite(value) ? Math.Clamp(value, 0.1f, 0.95f) : 0.42f;
    }

    /// <inheritdoc />
    protected override (float Left, float Top, float Right, float Bottom) GetPlotPadding() => (12f, 12f, 12f, 12f);

    /// <inheritdoc />
    protected override void BuildChart(ChartRenderContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        var links = Links;
        if (links.Count == 0)
        {
            return;
        }

        var nodeW = NodeWidth;
        var nodePad = NodePadding;
        var linkOpacity = LinkOpacity;

        // Collect unique nodes and positive links
        var nodeNames = new List<string>();
        var nodeIndex = new Dictionary<string, int>(StringComparer.Ordinal);
        var validLinks = new List<(int Src, int Dst, double Value)>(links.Count);

        for (var i = 0; i < links.Count; i++)
        {
            var l = links[i];
            if (string.IsNullOrEmpty(l.Source) || string.IsNullOrEmpty(l.Target) || !double.IsFinite(l.Value) || l.Value <= 0.0)
            {
                continue;
            }

            if (!nodeIndex.TryGetValue(l.Source, out var sIdx))
            {
                sIdx = nodeNames.Count;
                nodeIndex[l.Source] = sIdx;
                nodeNames.Add(l.Source);
            }

            if (!nodeIndex.TryGetValue(l.Target, out var dIdx))
            {
                dIdx = nodeNames.Count;
                nodeIndex[l.Target] = dIdx;
                nodeNames.Add(l.Target);
            }

            if (sIdx != dIdx)
            {
                validLinks.Add((sIdx, dIdx, l.Value));
            }
        }

        var n = nodeNames.Count;
        if (n == 0 || validLinks.Count == 0)
        {
            return;
        }

        for (var i = 0; i < n; i++)
        {
            context.RegisterLegendItem(nodeNames[i], nodeNames[i], context.Token.GetSeriesColor(i));
        }

        // Filter links involving hidden nodes
        var activeLinks = new List<(int Src, int Dst, double Value)>(validLinks.Count);
        for (var i = 0; i < validLinks.Count; i++)
        {
            var lk = validLinks[i];
            if (context.IsSeriesVisible(nodeNames[lk.Src]) && context.IsSeriesVisible(nodeNames[lk.Dst]))
            {
                activeLinks.Add(lk);
            }
        }

        if (activeLinks.Count == 0)
        {
            return;
        }

        // Compute in/out flow and longest-path column depth (bounded to avoid cycle infinite loops)
        var inFlow = new double[n];
        var outFlow = new double[n];
        var depth = new int[n];
        for (var i = 0; i < activeLinks.Count; i++)
        {
            outFlow[activeLinks[i].Src] += activeLinks[i].Value;
            inFlow[activeLinks[i].Dst] += activeLinks[i].Value;
        }

        var maxRelax = Math.Min(n, 32);
        for (var iter = 0; iter < maxRelax; iter++)
        {
            var changed = false;
            for (var i = 0; i < activeLinks.Count; i++)
            {
                var (src, dst, _) = activeLinks[i];
                if (depth[dst] < depth[src] + 1)
                {
                    depth[dst] = Math.Min(maxRelax, depth[src] + 1);
                    changed = true;
                }
            }

            if (!changed)
            {
                break;
            }
        }

        var maxDepth = 0;
        for (var i = 0; i < n; i++)
        {
            if (inFlow[i] + outFlow[i] > 0.0 && depth[i] > maxDepth)
            {
                maxDepth = depth[i];
            }
        }

        var colCount = maxDepth + 1;
        var columns = new List<int>[colCount];
        for (var c = 0; c < colCount; c++) columns[c] = [];
        for (var i = 0; i < n; i++)
        {
            if (inFlow[i] + outFlow[i] > 0.0)
            {
                columns[depth[i]].Add(i);
            }
        }

        // Compute shared pixels-per-unit vertical scale so all columns fit inside plot height
        var plot = context.PlotBounds;
        var vw = context.CanvasWidth;
        var vh = context.CanvasHeight;
        var ky = double.PositiveInfinity;
        var nodeFlow = new double[n];
        for (var i = 0; i < n; i++) nodeFlow[i] = Math.Max(inFlow[i], outFlow[i]);

        for (var c = 0; c < colCount; c++)
        {
            var col = columns[c];
            if (col.Count == 0) continue;
            var colSum = 0.0;
            for (var j = 0; j < col.Count; j++) colSum += nodeFlow[col[j]];
            var availH = Math.Max(12.0, plot.Height - (nodePad * Math.Max(0, col.Count - 1)));
            if (colSum > 1e-12)
            {
                var candidate = availH / colSum;
                if (candidate < ky) ky = candidate;
            }
        }

        if (!double.IsFinite(ky) || ky <= 0.0) ky = 1.0;

        var nodeRect = new (float X, float Y, float H)[n];
        var colStep = colCount > 1 ? MathF.Max(nodeW + 8f, (plot.Width - nodeW) / (colCount - 1)) : 0f;

        for (var c = 0; c < colCount; c++)
        {
            var col = columns[c];
            var totalH = 0f;
            for (var j = 0; j < col.Count; j++) totalH += MathF.Max(4f, (float)(nodeFlow[col[j]] * ky));
            totalH += nodePad * Math.Max(0, col.Count - 1);

            var yCursor = plot.Top + MathF.Max(0f, (plot.Height - totalH) * 0.5f);
            var xPos = plot.Left + (c * colStep);
            for (var j = 0; j < col.Count; j++)
            {
                var idx = col[j];
                var h = MathF.Max(4f, (float)(nodeFlow[idx] * ky));
                nodeRect[idx] = (xPos, yCursor, h);
                yCursor += h + nodePad;
            }
        }

        // Emit flow ribbons first so node bars paint crisply on top
        var srcOffset = new float[n];
        var dstOffset = new float[n];
        for (var i = 0; i < activeLinks.Count; i++)
        {
            var (src, dst, val) = activeLinks[i];
            var ribbonH = MathF.Max(1.5f, (float)(val * ky));
            var sr = nodeRect[src];
            var dr = nodeRect[dst];

            var y0Top = MathF.Min(sr.Y + sr.H, sr.Y + srcOffset[src]);
            var y0Bot = MathF.Max(y0Top, MathF.Min(sr.Y + sr.H, y0Top + ribbonH));
            srcOffset[src] += ribbonH;

            var y1Top = MathF.Min(dr.Y + dr.H, dr.Y + dstOffset[dst]);
            var y1Bot = MathF.Max(y1Top, MathF.Min(dr.Y + dr.H, y1Top + ribbonH));
            dstOffset[dst] += ribbonH;

            var x0 = sr.X + nodeW;
            var x1 = dr.X;
            var color = context.Token.GetSeriesColor(src);

            context.AddLayer(ChartPathBuilder.CreateSankeyRibbonLayer(x0, y0Top, y0Bot, x1, y1Top, y1Bot, vw, vh, color, linkOpacity));

            var midX = (x0 + x1) * 0.5f;
            var midY = (y0Top + y0Bot + y1Top + y1Bot) * 0.25f;
            var tip = new ChartTooltipInfo($"{nodeNames[src]} -> {nodeNames[dst]}", "Flow", LinearScale.FormatValue(val), midX, midY);
            context.AddSankeyRibbonHitRegion(x0, y0Top, y0Bot, x1, y1Top, y1Bot, midX, midY, MathF.Max(8f, ribbonH * 0.5f), tip, nodeNames[src]);
        }

        // Emit vertical node bars
        for (var i = 0; i < n; i++)
        {
            if (nodeFlow[i] <= 0.0) continue;
            var (nx, ny, nh) = nodeRect[i];
            var color = context.Token.GetSeriesColor(i);
            context.AddLayer(ChartPathBuilder.CreateRectLayer(nx, ny, nodeW, nh, vw, vh, color, radius: 2f));

            var tip = new ChartTooltipInfo(nodeNames[i], "Node", LinearScale.FormatValue(nodeFlow[i]), nx + (nodeW * 0.5f), ny + (nh * 0.5f));
            context.AddHitRegion(new ChartHitRegion(nx, ny, nodeW, nh, tip, nodeNames[i]));
        }
    }
}
