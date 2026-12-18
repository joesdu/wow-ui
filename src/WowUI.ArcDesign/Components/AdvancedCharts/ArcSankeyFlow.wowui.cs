using System.Globalization;
using WowUI.Core;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.ArcDesign;

/// <summary>
/// Multi-column Sankey flow diagram (<c>ArcSankeyFlow.wowui</c> + <c>ArcSankeyFlow.wowui.cs</c>)
/// rendering proportional column node blocks and smooth cubic Bezier flow ribbons via <see cref="VectorPathTable"/>.
/// </summary>
public partial class ArcSankeyFlow
{
    private const float PadX = 12f;
    private const float PadY = 12f;
    private const float NodeWidth = 14f;
    private const float NodeGap = 8f;

    private readonly ArcScopedState<string?> _selectedNodeId = new(null);
    private readonly ArcScopedState<int> _themeRevision = new(0);
    private NodeId _canvasNode = NodeId.None;
    private uint _lastThemeHash;

    /// <summary>Mounted GPU vector canvas node.</summary>
    public NodeId CanvasNode => _canvasNode;

    /// <summary>Currently focused node identifier, or <see langword="null"/> when none is focused.</summary>
    public string? SelectedNodeId => _selectedNodeId.Value;

    /// <summary>Sum of all valid positive link flow values.</summary>
    public double TotalFlow
    {
        get
        {
            var links = Links;
            if (links is null || links.Count == 0) return 0.0;
            var sum = 0.0;
            for (var i = 0; i < links.Count; i++)
            {
                sum += Math.Max(0.0, ArcChartVectorHelper.Sanitize(links[i].Value));
            }
            return sum;
        }
    }

    private float ResolvedWidth => ArcChartVectorHelper.SanitizeDimension(WidthPx, 400f, 80f);
    private float ResolvedHeight => ArcChartVectorHelper.SanitizeDimension(HeightPx, 220f, 60f);
    private string TotalFlowText => $"Flow {ArcChartVectorHelper.FormatCompact(TotalFlow)}";

    internal ArcAdvancedChartChip[] NodeChips
    {
        get
        {
            _ = _themeRevision.Value;
            var nodes = Nodes;
            if (nodes is null || nodes.Count == 0) return Array.Empty<ArcAdvancedChartChip>();

            var token = ResolveCurrentChartToken();
            var selectedId = _selectedNodeId.Value;
            var volumes = ComputeNodeVolumes(nodes, Links);
            var chips = new ArcAdvancedChartChip[nodes.Count];

            for (var i = 0; i < nodes.Count; i++)
            {
                var node = nodes[i];
                var color = node.Color ?? token.ResolveSeriesColor(i);
                chips[i] = new ArcAdvancedChartChip(
                    Index: i,
                    Key: node.Id,
                    Label: string.IsNullOrWhiteSpace(node.Label) ? node.Id : node.Label,
                    ValueText: ArcChartVectorHelper.FormatCompact(volumes[i]),
                    SwatchColor: color,
                    Selected: string.Equals(selectedId, node.Id, StringComparison.Ordinal));
            }
            return chips;
        }
    }

    /// <summary>Toggles highlight focus on the node matching <paramref name="nodeId"/> and its incident flows.</summary>
    public void SelectNode(string? nodeId)
    {
        if (string.IsNullOrEmpty(nodeId))
        {
            _selectedNodeId.Value = null;
            return;
        }
        var current = _selectedNodeId.Peek();
        _selectedNodeId.Value = string.Equals(current, nodeId, StringComparison.Ordinal) ? null : nodeId;
    }

    partial void OnBuilding(ref ComponentMountContext ctx, ref DisposableBag disposables)
    {
        AttachArena(ctx.Arena);
        _selectedNodeId.Attach(ref disposables);
        _themeRevision.Attach(ref disposables);
    }

    partial void OnBuilt(ref ComponentMountContext ctx, NodeId rootNode, ref DisposableBag disposables)
    {
        var arena = ctx.Arena;
        var pathNode = _canvasNode;
        var scheduler = ReactiveScheduler.Current;

        disposables.Add(new ReactiveEffect(() =>
        {
            _ = Title;
            _ = Nodes;
            _ = Links;
            _ = WidthPx;
            _ = HeightPx;
            _ = _selectedNodeId.Value;
            _ = _themeRevision.Value;
            SyncVector(arena);
            SyncSemantics(arena, rootNode);
        }, scheduler));

        disposables.Add(SubscribeArenaTheme(arena, nextTheme =>
        {
            RecordTheme(in nextTheme);
            BumpThemeRevision(nextTheme.ThemeHash);
            SyncVector(arena);
        }));

        disposables.Add(new ActionDisposable(() =>
        {
            if (!pathNode.IsNone && arena.IsAlive(pathNode))
            {
                VectorPathTable.TryGetFor(arena)?.Clear(arena, pathNode);
            }
        }));

        BindConfigThemeIfPresent(arena, rootNode, ref disposables);
    }

    protected override void RegisterOwnStyleSheet(
        NodeArena arena,
        in ResolvedTheme theme,
        StyleSheetCache cache,
        ArcConfigProvider? config)
    {
        var token = ArcChartToken.FromTheme(in theme, config, out var patchHash);
        ActiveStyleSheet = RegisterGeneratedStyleSheet(arena, in theme, in token, cache, patchHash);
        BumpThemeRevision(theme.ThemeHash);
        SyncVector(arena);
    }

    protected override void SyncSemantics(NodeArena arena, NodeId rootNode)
    {
        var nodeCount = Nodes?.Count ?? 0;
        var linkCount = Links?.Count ?? 0;
        var name = string.IsNullOrWhiteSpace(Title) ? "Sankey flow diagram" : Title;
        var value = string.Format(CultureInfo.InvariantCulture, "{0} nodes, {1} links", nodeCount, linkCount);
        ApplyRootSemantics(arena, rootNode, role: SemanticsRole.Group, name: name, value: value);
    }

    private void BumpThemeRevision(uint themeHash)
    {
        if (_lastThemeHash != themeHash)
        {
            _lastThemeHash = themeHash;
            _themeRevision.Value = _themeRevision.Peek() + 1;
        }
    }

    private ArcChartToken ResolveCurrentChartToken()
    {
        var theme = CurrentTheme;
        var cfg = Config ?? ResolveAmbientThemeContext()?.Provider;
        return ArcChartToken.FromTheme(in theme, cfg, out _);
    }

    private void SyncVector(NodeArena arena)
    {
        if (_canvasNode.IsNone || !arena.IsAlive(_canvasNode)) return;

        var w = ResolvedWidth;
        var h = ResolvedHeight;
        var token = ResolveCurrentChartToken();
        var nodes = Nodes;
        var links = Links;
        var nodeCount = nodes?.Count ?? 0;
        var linkCount = links?.Count ?? 0;

        var layers = new List<VectorPathLayer>(nodeCount + linkCount + 2);

        if (nodes is not null && nodeCount > 0)
        {
            var idToIndex = new Dictionary<string, int>(nodeCount, StringComparer.Ordinal);
            for (var i = 0; i < nodeCount; i++)
            {
                if (!string.IsNullOrEmpty(nodes[i].Id) && !idToIndex.ContainsKey(nodes[i].Id))
                {
                    idToIndex[nodes[i].Id] = i;
                }
            }

            var columns = ResolveColumnIndices(nodes, links, idToIndex, out var colCount);
            var volumes = ComputeNodeVolumes(nodes, links);

            // Group node indices per column
            var colBuckets = new List<int>[colCount];
            for (var c = 0; c < colCount; c++) colBuckets[c] = new List<int>(4);
            for (var i = 0; i < nodeCount; i++)
            {
                colBuckets[columns[i]].Add(i);
            }

            var plotX = PadX;
            var plotY = PadY;
            var plotW = MathF.Max(NodeWidth * 2f, w - PadX * 2f);
            var plotH = MathF.Max(24f, h - PadY * 2f);

            // Uniform flow-to-pixel vertical scale across all columns
            var scale = double.PositiveInfinity;
            for (var c = 0; c < colCount; c++)
            {
                var bucket = colBuckets[c];
                if (bucket.Count == 0) continue;
                var colTotal = 0.0;
                for (var b = 0; b < bucket.Count; b++)
                {
                    colTotal += Math.Max(0.001, volumes[bucket[b]]);
                }
                var availH = MathF.Max(8f, plotH - NodeGap * Math.Max(0, bucket.Count - 1));
                var candidateScale = availH / colTotal;
                if (candidateScale < scale) scale = candidateScale;
            }
            if (!double.IsFinite(scale) || scale <= 0.0) scale = 1.0;

            var nodeX = new float[nodeCount];
            var nodeY = new float[nodeCount];
            var nodeH = new float[nodeCount];
            var nodeColors = new ColorRgba[nodeCount];

            for (var c = 0; c < colCount; c++)
            {
                var bucket = colBuckets[c];
                if (bucket.Count == 0) continue;

                var colX = colCount == 1
                    ? plotX + (plotW - NodeWidth) * 0.5f
                    : plotX + (plotW - NodeWidth) * (c / (float)(colCount - 1));

                var totalUsedH = NodeGap * Math.Max(0, bucket.Count - 1);
                for (var b = 0; b < bucket.Count; b++)
                {
                    var idx = bucket[b];
                    nodeH[idx] = MathF.Max(6f, (float)(Math.Max(0.001, volumes[idx]) * scale));
                    totalUsedH += nodeH[idx];
                }

                var cursorY = plotY + MathF.Max(0f, (plotH - totalUsedH) * 0.5f);
                for (var b = 0; b < bucket.Count; b++)
                {
                    var idx = bucket[b];
                    nodeX[idx] = colX;
                    nodeY[idx] = cursorY;
                    nodeColors[idx] = nodes[idx].Color ?? token.ResolveSeriesColor(idx);
                    cursorY += nodeH[idx] + NodeGap;
                }
            }

            var selectedId = _selectedNodeId.Value;
            var hasSelection = !string.IsNullOrEmpty(selectedId) && idToIndex.ContainsKey(selectedId);

            // 1. Draw cubic Bezier flow ribbons beneath node blocks
            if (links is not null && linkCount > 0)
            {
                var outCursor = new float[nodeCount];
                var inCursor = new float[nodeCount];

                for (var i = 0; i < linkCount; i++)
                {
                    var link = links[i];
                    var val = Math.Max(0.0, ArcChartVectorHelper.Sanitize(link.Value));
                    if (val <= 1e-9) continue;
                    if (!idToIndex.TryGetValue(link.SourceId, out var srcIdx)
                        || !idToIndex.TryGetValue(link.TargetId, out var dstIdx)
                        || srcIdx == dstIdx)
                    {
                        continue;
                    }

                    var rawThick = MathF.Max(1.5f, (float)(val * scale));
                    var thickSrc = MathF.Min(rawThick, MathF.Max(1.5f, nodeH[srcIdx] - outCursor[srcIdx]));
                    var thickDst = MathF.Min(rawThick, MathF.Max(1.5f, nodeH[dstIdx] - inCursor[dstIdx]));

                    var x0 = nodeX[srcIdx] + NodeWidth;
                    var y0Top = nodeY[srcIdx] + outCursor[srcIdx];
                    var y0Bot = y0Top + thickSrc;
                    outCursor[srcIdx] += thickSrc;

                    var x1 = nodeX[dstIdx];
                    var y1Top = nodeY[dstIdx] + inCursor[dstIdx];
                    var y1Bot = y1Top + thickDst;
                    inCursor[dstIdx] += thickDst;

                    var mx = (x0 + x1) * 0.5f;
                    var ribbonBuilder = new VectorPathBuilder(8);
                    ribbonBuilder.MoveTo(x0, y0Top)
                        .CubicTo(mx, y0Top, mx, y1Top, x1, y1Top)
                        .LineTo(x1, y1Bot)
                        .CubicTo(mx, y1Bot, mx, y0Bot, x0, y0Bot)
                        .Close();

                    var linkColor = link.Color ?? nodeColors[srcIdx];
                    var isIncident = !hasSelection
                        || string.Equals(link.SourceId, selectedId, StringComparison.Ordinal)
                        || string.Equals(link.TargetId, selectedId, StringComparison.Ordinal);
                    var alpha = isIncident ? (token.IsDark ? 0.48 : 0.36) : 0.10;

                    layers.Add(ArcChartVectorHelper.CreateFillLayer(
                        ribbonBuilder.Build(),
                        w,
                        h,
                        ArcOklch.WithAlpha(linkColor, alpha)));
                }
            }

            // 2. Draw crisp column node blocks on top
            var nodeRadius = MathF.Min(token.RadiusXS, 3f);
            for (var i = 0; i < nodeCount; i++)
            {
                var isSelected = hasSelection && string.Equals(nodes[i].Id, selectedId, StringComparison.Ordinal);
                var opacity = !hasSelection || isSelected ? 1f : 0.45f;
                var blockBuilder = new VectorPathBuilder(10);
                ArcChartVectorHelper.AppendRoundedRect(blockBuilder, nodeX[i], nodeY[i], NodeWidth, nodeH[i], nodeRadius);
                layers.Add(ArcChartVectorHelper.CreateFillLayer(
                    blockBuilder.Build(),
                    w,
                    h,
                    nodeColors[i],
                    strokeColor: isSelected ? token.Foreground : token.Surface,
                    strokeWidth: isSelected ? 1.5f : 0.75f,
                    opacity: opacity));
            }
        }

        VectorPathTable.For(arena).Set(arena, _canvasNode, new NodeVectorPathSpec(layers.ToArray()));
    }

    private static double[] ComputeNodeVolumes(IReadOnlyList<ArcSankeyNode> nodes, IReadOnlyList<ArcSankeyLink>? links)
    {
        var count = nodes.Count;
        var inSum = new double[count];
        var outSum = new double[count];

        if (links is not null && links.Count > 0)
        {
            var map = new Dictionary<string, int>(count, StringComparer.Ordinal);
            for (var i = 0; i < count; i++)
            {
                if (!string.IsNullOrEmpty(nodes[i].Id) && !map.ContainsKey(nodes[i].Id))
                {
                    map[nodes[i].Id] = i;
                }
            }

            for (var i = 0; i < links.Count; i++)
            {
                var v = Math.Max(0.0, ArcChartVectorHelper.Sanitize(links[i].Value));
                if (v <= 0.0) continue;
                if (map.TryGetValue(links[i].SourceId, out var s)) outSum[s] += v;
                if (map.TryGetValue(links[i].TargetId, out var t)) inSum[t] += v;
            }
        }

        var result = new double[count];
        for (var i = 0; i < count; i++)
        {
            result[i] = Math.Max(inSum[i], outSum[i]);
        }
        return result;
    }

    private static int[] ResolveColumnIndices(
        IReadOnlyList<ArcSankeyNode> nodes,
        IReadOnlyList<ArcSankeyLink>? links,
        Dictionary<string, int> idToIndex,
        out int columnCount)
    {
        var n = nodes.Count;
        var rawCols = new int[n];
        var allSame = true;
        var firstCol = nodes[0].Column;

        for (var i = 0; i < n; i++)
        {
            rawCols[i] = nodes[i].Column;
            if (rawCols[i] != firstCol) allSame = false;
        }

        if (allSame && links is { Count: > 0 })
        {
            Array.Clear(rawCols);
            var maxDepth = Math.Max(0, n - 1);
            for (var pass = 0; pass < n; pass++)
            {
                var changed = false;
                for (var i = 0; i < links.Count; i++)
                {
                    if (!idToIndex.TryGetValue(links[i].SourceId, out var s)
                        || !idToIndex.TryGetValue(links[i].TargetId, out var t)
                        || s == t)
                    {
                        continue;
                    }
                    var nextCol = Math.Min(maxDepth, rawCols[s] + 1);
                    if (nextCol > rawCols[t])
                    {
                        rawCols[t] = nextCol;
                        changed = true;
                    }
                }
                if (!changed) break;
            }
        }

        // Compress distinct column values into 0..columnCount-1
        var distinct = new List<int>(4);
        for (var i = 0; i < n; i++)
        {
            if (!distinct.Contains(rawCols[i])) distinct.Add(rawCols[i]);
        }
        distinct.Sort();
        columnCount = Math.Max(1, distinct.Count);

        var mapped = new int[n];
        for (var i = 0; i < n; i++)
        {
            var idx = distinct.IndexOf(rawCols[i]);
            mapped[i] = idx >= 0 ? idx : 0;
        }
        return mapped;
    }
}
