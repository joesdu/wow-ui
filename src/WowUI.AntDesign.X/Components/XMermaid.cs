using System.Globalization;
using WowUI.Controls;
using WowUI.Core;
using WowUI.Layout;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.AntDesign.X;

/// <summary>Mermaid diagram family recognized by <see cref="XMermaidParser"/>.</summary>
public enum XMermaidDiagramKind : byte
{
    /// <summary>Unrecognized or empty Mermaid source.</summary>
    Unknown = 0,
    /// <summary>Flowchart / directed graph (<c>graph TD/LR</c>, <c>flowchart TD/LR</c>).</summary>
    Flowchart = 1,
    /// <summary>Sequence interaction diagram (<c>sequenceDiagram</c>).</summary>
    Sequence = 2
}

/// <summary>Layout orientation for Mermaid flowcharts.</summary>
public enum XMermaidDirection : byte
{
    /// <summary>Top-to-bottom flow (<c>TD</c> / <c>TB</c>).</summary>
    TopDown = 0,
    /// <summary>Left-to-right flow (<c>LR</c>).</summary>
    LeftRight = 1,
    /// <summary>Bottom-to-top flow (<c>BT</c>).</summary>
    BottomTop = 2,
    /// <summary>Right-to-left flow (<c>RL</c>).</summary>
    RightLeft = 3
}

/// <summary>Geometric shape parsed for a Mermaid node.</summary>
public enum XMermaidNodeShape : byte
{
    /// <summary>Sharp-cornered rectangle (<c>A[Label]</c>).</summary>
    Rect = 0,
    /// <summary>Rounded rectangle (<c>A(Label)</c>).</summary>
    Round = 1,
    /// <summary>Decision diamond (<c>A{Label}</c>).</summary>
    Diamond = 2,
    /// <summary>Circular node (<c>A((Label))</c>).</summary>
    Circle = 3,
    /// <summary>Sequence diagram participant actor/box.</summary>
    Participant = 4
}

/// <summary>Parsed node inside an <see cref="XMermaidDiagram"/>.</summary>
public sealed record XMermaidNode(string Id, string Label, XMermaidNodeShape Shape = XMermaidNodeShape.Rect);

/// <summary>Parsed directed edge or sequence message inside an <see cref="XMermaidDiagram"/>.</summary>
public sealed record XMermaidEdge(string FromId, string ToId, string? Label = null, bool Dashed = false);

/// <summary>Parsed abstract graph produced by <see cref="XMermaidParser.Parse"/>.</summary>
public sealed record XMermaidDiagram(
    XMermaidDiagramKind Kind,
    XMermaidDirection Direction,
    IReadOnlyList<XMermaidNode> Nodes,
    IReadOnlyList<XMermaidEdge> Edges);

/// <summary>Positioned text annotation emitted alongside native GPU <see cref="VectorPath"/> geometry.</summary>
public readonly record struct XMermaidLabelOverlay(string Text, float X, float Y, bool IsEdgeLabel);

/// <summary>Complete native GPU vector output produced by <see cref="XMermaidVectorBuilder.Build"/>.</summary>
public sealed record XMermaidRenderOutput(
    NodeVectorPathSpec Spec,
    float Width,
    float Height,
    IReadOnlyList<XMermaidLabelOverlay> Labels);

/// <summary>
/// Zero-reflection pure C# Mermaid diagram parser supporting <c>graph TD/LR/TB/RL/BT</c>,
/// <c>flowchart TD/LR/TB/RL/BT</c>, and <c>sequenceDiagram</c>.
/// </summary>
public static class XMermaidParser
{
    private static readonly string[] SequenceArrows =
    [
        "-->>", "->>", "-->", "->", "--x", "-x", "--)", "-)"
    ];

    /// <summary>Parses Mermaid diagram source text into a structured <see cref="XMermaidDiagram"/>.</summary>
    public static XMermaidDiagram Parse(string? content)
    {
        if (string.IsNullOrWhiteSpace(content))
        {
            return new XMermaidDiagram(
                XMermaidDiagramKind.Unknown,
                XMermaidDirection.TopDown,
                Array.Empty<XMermaidNode>(),
                Array.Empty<XMermaidEdge>());
        }

        var lines = content.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n').Split('\n');
        var kind = XMermaidDiagramKind.Unknown;
        var direction = XMermaidDirection.TopDown;
        var nodes = new List<XMermaidNode>(8);
        var nodeIndex = new Dictionary<string, int>(StringComparer.Ordinal);
        var edges = new List<XMermaidEdge>(8);

        for (var i = 0; i < lines.Length; i++)
        {
            var raw = lines[i].Trim();
            if (raw.Length == 0 || raw.StartsWith("%%", StringComparison.Ordinal))
            {
                continue;
            }

            if (kind == XMermaidDiagramKind.Unknown)
            {
                if (raw.StartsWith("sequenceDiagram", StringComparison.OrdinalIgnoreCase))
                {
                    kind = XMermaidDiagramKind.Sequence;
                    continue;
                }

                if (raw.StartsWith("graph", StringComparison.OrdinalIgnoreCase)
                    || raw.StartsWith("flowchart", StringComparison.OrdinalIgnoreCase))
                {
                    kind = XMermaidDiagramKind.Flowchart;
                    direction = ParseFlowDirection(raw);
                    continue;
                }

                // Default to flowchart when user omits header and starts directly with A --> B
                kind = XMermaidDiagramKind.Flowchart;
            }

            if (kind == XMermaidDiagramKind.Sequence)
            {
                ParseSequenceLine(raw, nodes, nodeIndex, edges);
            }
            else
            {
                ParseFlowchartLine(raw, nodes, nodeIndex, edges);
            }
        }

        return new XMermaidDiagram(kind, direction, nodes, edges);
    }

    private static XMermaidDirection ParseFlowDirection(string header)
    {
        var parts = header.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length < 2)
        {
            return XMermaidDirection.TopDown;
        }
        return parts[1].Trim().ToUpperInvariant() switch
        {
            "LR" => XMermaidDirection.LeftRight,
            "RL" => XMermaidDirection.RightLeft,
            "BT" => XMermaidDirection.BottomTop,
            _ => XMermaidDirection.TopDown
        };
    }

    private static void ParseSequenceLine(
        string line,
        List<XMermaidNode> nodes,
        Dictionary<string, int> nodeIndex,
        List<XMermaidEdge> edges)
    {
        if (line.StartsWith("participant ", StringComparison.OrdinalIgnoreCase)
            || line.StartsWith("actor ", StringComparison.OrdinalIgnoreCase))
        {
            var rest = line[(line.IndexOf(' ') + 1)..].Trim();
            var asIdx = rest.IndexOf(" as ", StringComparison.OrdinalIgnoreCase);
            if (asIdx > 0)
            {
                var id = rest[..asIdx].Trim();
                var label = rest[(asIdx + 4)..].Trim();
                RegisterNode(id, label, XMermaidNodeShape.Participant, hasExplicitLabel: true, nodes, nodeIndex);
            }
            else if (rest.Length > 0)
            {
                RegisterNode(rest, rest, XMermaidNodeShape.Participant, hasExplicitLabel: false, nodes, nodeIndex);
            }
            return;
        }

        if (line.StartsWith("Note ", StringComparison.OrdinalIgnoreCase)
            || line.StartsWith("loop", StringComparison.OrdinalIgnoreCase)
            || line.StartsWith("alt", StringComparison.OrdinalIgnoreCase)
            || line.StartsWith("else", StringComparison.OrdinalIgnoreCase)
            || line.Equals("end", StringComparison.OrdinalIgnoreCase)
            || line.StartsWith("activate ", StringComparison.OrdinalIgnoreCase)
            || line.StartsWith("deactivate ", StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        for (var a = 0; a < SequenceArrows.Length; a++)
        {
            var arrow = SequenceArrows[a];
            var arrowIdx = line.IndexOf(arrow, StringComparison.Ordinal);
            if (arrowIdx <= 0)
            {
                continue;
            }

            var fromId = line[..arrowIdx].Trim();
            var afterArrow = line[(arrowIdx + arrow.Length)..].Trim();
            if (afterArrow.StartsWith('+') || afterArrow.StartsWith('-'))
            {
                afterArrow = afterArrow[1..].Trim();
            }

            string toId;
            string? label = null;
            var colonIdx = afterArrow.IndexOf(':');
            if (colonIdx >= 0)
            {
                toId = afterArrow[..colonIdx].Trim();
                label = afterArrow[(colonIdx + 1)..].Trim();
            }
            else
            {
                toId = afterArrow.Trim();
            }

            if (fromId.Length > 0 && toId.Length > 0)
            {
                RegisterNode(fromId, fromId, XMermaidNodeShape.Participant, hasExplicitLabel: false, nodes, nodeIndex);
                RegisterNode(toId, toId, XMermaidNodeShape.Participant, hasExplicitLabel: false, nodes, nodeIndex);
                edges.Add(new XMermaidEdge(fromId, toId, label, Dashed: arrow.StartsWith("--", StringComparison.Ordinal)));
            }
            return;
        }
    }

    private static void ParseFlowchartLine(
        string line,
        List<XMermaidNode> nodes,
        Dictionary<string, int> nodeIndex,
        List<XMermaidEdge> edges)
    {
        if (line.StartsWith("subgraph", StringComparison.OrdinalIgnoreCase)
            || line.Equals("end", StringComparison.OrdinalIgnoreCase)
            || line.StartsWith("style ", StringComparison.OrdinalIgnoreCase)
            || line.StartsWith("classDef ", StringComparison.OrdinalIgnoreCase)
            || line.StartsWith("class ", StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        var statements = line.Split(';', StringSplitOptions.RemoveEmptyEntries);
        for (var s = 0; s < statements.Length; s++)
        {
            ParseFlowchartChain(statements[s].Trim(), nodes, nodeIndex, edges);
        }
    }

    private static void ParseFlowchartChain(
        string stmt,
        List<XMermaidNode> nodes,
        Dictionary<string, int> nodeIndex,
        List<XMermaidEdge> edges)
    {
        if (stmt.Length == 0)
        {
            return;
        }

        var pos = 0;
        if (!TryReadFlowNode(stmt, ref pos, out var prevId, out var prevLabel, out var prevShape, out var prevExplicit))
        {
            return;
        }
        RegisterNode(prevId, prevLabel, prevShape, prevExplicit, nodes, nodeIndex);

        while (pos < stmt.Length)
        {
            SkipSpaces(stmt, ref pos);
            if (pos >= stmt.Length)
            {
                break;
            }

            if (!TryReadFlowArrow(stmt, ref pos, out var edgeLabel, out var dashed))
            {
                break;
            }

            SkipSpaces(stmt, ref pos);
            if (!TryReadFlowNode(stmt, ref pos, out var nextId, out var nextLabel, out var nextShape, out var nextExplicit))
            {
                break;
            }

            RegisterNode(nextId, nextLabel, nextShape, nextExplicit, nodes, nodeIndex);
            edges.Add(new XMermaidEdge(prevId, nextId, edgeLabel, dashed));
            prevId = nextId;
        }
    }

    private static bool TryReadFlowNode(
        string text,
        ref int pos,
        out string id,
        out string label,
        out XMermaidNodeShape shape,
        out bool hasExplicitLabel)
    {
        SkipSpaces(text, ref pos);
        var idStart = pos;
        while (pos < text.Length && IsNodeIdChar(text[pos]))
        {
            pos++;
        }

        if (pos == idStart)
        {
            id = string.Empty;
            label = string.Empty;
            shape = XMermaidNodeShape.Rect;
            hasExplicitLabel = false;
            return false;
        }

        id = text[idStart..pos];
        label = id;
        shape = XMermaidNodeShape.Rect;
        hasExplicitLabel = false;

        if (pos >= text.Length)
        {
            return true;
        }

        if (text[pos] == '(' && pos + 1 < text.Length && text[pos + 1] == '(')
        {
            var end = text.IndexOf("))", pos + 2, StringComparison.Ordinal);
            if (end >= 0)
            {
                label = TrimQuotes(text[(pos + 2)..end]);
                shape = XMermaidNodeShape.Circle;
                hasExplicitLabel = true;
                pos = end + 2;
            }
        }
        else if (text[pos] == '(' && pos + 1 < text.Length && text[pos + 1] == '[')
        {
            var end = text.IndexOf("])", pos + 2, StringComparison.Ordinal);
            if (end >= 0)
            {
                label = TrimQuotes(text[(pos + 2)..end]);
                shape = XMermaidNodeShape.Round;
                hasExplicitLabel = true;
                pos = end + 2;
            }
        }
        else if (text[pos] == '[')
        {
            var end = text.IndexOf(']', pos + 1);
            if (end >= 0)
            {
                label = TrimQuotes(text[(pos + 1)..end]);
                shape = XMermaidNodeShape.Rect;
                hasExplicitLabel = true;
                pos = end + 1;
            }
        }
        else if (text[pos] == '(')
        {
            var end = text.IndexOf(')', pos + 1);
            if (end >= 0)
            {
                label = TrimQuotes(text[(pos + 1)..end]);
                shape = XMermaidNodeShape.Round;
                hasExplicitLabel = true;
                pos = end + 1;
            }
        }
        else if (text[pos] == '{')
        {
            var end = text.IndexOf('}', pos + 1);
            if (end >= 0)
            {
                label = TrimQuotes(text[(pos + 1)..end]);
                shape = XMermaidNodeShape.Diamond;
                hasExplicitLabel = true;
                pos = end + 1;
            }
        }

        return true;
    }

    private static bool TryReadFlowArrow(string text, ref int pos, out string? label, out bool dashed)
    {
        label = null;
        dashed = false;
        SkipSpaces(text, ref pos);
        if (pos >= text.Length)
        {
            return false;
        }

        var rem = text.AsSpan(pos);
        int arrowLen;

        if (rem.StartsWith("-.->", StringComparison.Ordinal))
        {
            arrowLen = 4;
            dashed = true;
        }
        else if (rem.StartsWith("-->", StringComparison.Ordinal) || rem.StartsWith("==>", StringComparison.Ordinal) || rem.StartsWith("---", StringComparison.Ordinal))
        {
            arrowLen = 3;
        }
        else if (rem.StartsWith("->", StringComparison.Ordinal))
        {
            arrowLen = 2;
        }
        else if (rem.StartsWith("-- ", StringComparison.Ordinal))
        {
            var endArrow = text.IndexOf("-->", pos + 3, StringComparison.Ordinal);
            if (endArrow > pos + 3)
            {
                label = text[(pos + 3)..endArrow].Trim();
                pos = endArrow + 3;
                return true;
            }
            return false;
        }
        else
        {
            return false;
        }

        pos += arrowLen;
        SkipSpaces(text, ref pos);

        // Optional |Label| syntax immediately after arrow
        if (pos < text.Length && text[pos] == '|')
        {
            var closePipe = text.IndexOf('|', pos + 1);
            if (closePipe > pos)
            {
                label = text[(pos + 1)..closePipe].Trim();
                pos = closePipe + 1;
            }
        }

        return true;
    }

    private static void RegisterNode(
        string id,
        string label,
        XMermaidNodeShape shape,
        bool hasExplicitLabel,
        List<XMermaidNode> nodes,
        Dictionary<string, int> nodeIndex)
    {
        if (nodeIndex.TryGetValue(id, out var existingIdx))
        {
            if (hasExplicitLabel)
            {
                nodes[existingIdx] = new XMermaidNode(id, label, shape);
            }
            return;
        }

        nodeIndex[id] = nodes.Count;
        nodes.Add(new XMermaidNode(id, label, shape));
    }

    private static void SkipSpaces(string s, ref int pos)
    {
        while (pos < s.Length && (s[pos] == ' ' || s[pos] == '\t'))
        {
            pos++;
        }
    }

    private static string TrimQuotes(string raw)
    {
        var trimmed = raw.Trim();
        if (trimmed.Length >= 2 && ((trimmed[0] == '"' && trimmed[^1] == '"') || (trimmed[0] == '\'' && trimmed[^1] == '\'')))
        {
            return trimmed[1..^1];
        }
        return trimmed;
    }

    private static bool IsNodeIdChar(char c)
        => c is (>= 'a' and <= 'z') or (>= 'A' and <= 'Z') or (>= '0' and <= '9') or '_' or '-';
}

/// <summary>
/// Converts a parsed <see cref="XMermaidDiagram"/> into native GPU <see cref="NodeVectorPathSpec"/> layers
/// (node shapes, edges, sequence lifelines, and arrowheads) rendered via <see cref="VectorPathTable"/>.
/// </summary>
public static class XMermaidVectorBuilder
{
    private const float NodeWidth = 112f;
    private const float NodeHeight = 42f;
    private const float HorizontalGap = 56f;
    private const float VerticalGap = 54f;
    private const float Padding = 28f;

    /// <summary>Builds a multi-layer <see cref="NodeVectorPathSpec"/> and layout metrics for <paramref name="diagram"/>.</summary>
    public static XMermaidRenderOutput Build(XMermaidDiagram diagram, in XThemeToken token, float zoom = 1f)
    {
        ArgumentNullException.ThrowIfNull(diagram);
        var clampedZoom = Math.Clamp(float.IsFinite(zoom) ? zoom : 1f, 0.25f, 3f);

        if (diagram.Nodes.Count == 0)
        {
            return new XMermaidRenderOutput(
                new NodeVectorPathSpec(),
                Width: 240f * clampedZoom,
                Height: 120f * clampedZoom,
                Labels: Array.Empty<XMermaidLabelOverlay>());
        }

        return diagram.Kind == XMermaidDiagramKind.Sequence
            ? BuildSequence(diagram, in token, clampedZoom)
            : BuildFlowchart(diagram, in token, clampedZoom);
    }

    private static XMermaidRenderOutput BuildFlowchart(XMermaidDiagram diagram, in XThemeToken token, float zoom)
    {
        var nodes = diagram.Nodes;
        var edges = diagram.Edges;
        var count = nodes.Count;
        var idToIndex = new Dictionary<string, int>(count, StringComparer.Ordinal);
        for (var i = 0; i < count; i++)
        {
            idToIndex[nodes[i].Id] = i;
        }

        // Compute deterministic topological layer per node (bounded to avoid cycles looping forever).
        var layer = new int[count];
        for (var iter = 0; iter < count; iter++)
        {
            var changed = false;
            for (var e = 0; e < edges.Count; e++)
            {
                if (idToIndex.TryGetValue(edges[e].FromId, out var fromIdx)
                    && idToIndex.TryGetValue(edges[e].ToId, out var toIdx)
                    && fromIdx != toIdx
                    && layer[toIdx] <= layer[fromIdx])
                {
                    layer[toIdx] = Math.Min(count - 1, layer[fromIdx] + 1);
                    changed = true;
                }
            }
            if (!changed)
            {
                break;
            }
        }

        var maxLayer = 0;
        for (var i = 0; i < count; i++)
        {
            if (layer[i] > maxLayer)
            {
                maxLayer = layer[i];
            }
        }

        var layerBuckets = new List<int>[maxLayer + 1];
        for (var l = 0; l <= maxLayer; l++)
        {
            layerBuckets[l] = new List<int>(2);
        }
        for (var i = 0; i < count; i++)
        {
            layerBuckets[layer[i]].Add(i);
        }

        var maxPerLayer = 1;
        for (var l = 0; l <= maxLayer; l++)
        {
            if (layerBuckets[l].Count > maxPerLayer)
            {
                maxPerLayer = layerBuckets[l].Count;
            }
        }

        var isHorizontal = diagram.Direction is XMermaidDirection.LeftRight or XMermaidDirection.RightLeft;
        var reverseAxis = diagram.Direction is XMermaidDirection.RightLeft or XMermaidDirection.BottomTop;

        var viewW = isHorizontal
            ? Padding * 2f + (maxLayer + 1) * NodeWidth + maxLayer * HorizontalGap
            : Padding * 2f + maxPerLayer * NodeWidth + Math.Max(0, maxPerLayer - 1) * HorizontalGap;

        var viewH = isHorizontal
            ? Padding * 2f + maxPerLayer * NodeHeight + Math.Max(0, maxPerLayer - 1) * VerticalGap
            : Padding * 2f + (maxLayer + 1) * NodeHeight + maxLayer * VerticalGap;

        var centers = new (float X, float Y)[count];
        var labels = new List<XMermaidLabelOverlay>(count + edges.Count);

        for (var l = 0; l <= maxLayer; l++)
        {
            var bucket = layerBuckets[l];
            var effectiveLayer = reverseAxis ? (maxLayer - l) : l;
            for (var slot = 0; slot < bucket.Count; slot++)
            {
                var idx = bucket[slot];
                float cx;
                float cy;
                if (isHorizontal)
                {
                    var groupSpan = bucket.Count * NodeHeight + (bucket.Count - 1) * VerticalGap;
                    var startY = (viewH - groupSpan) * 0.5f;
                    cx = Padding + effectiveLayer * (NodeWidth + HorizontalGap) + NodeWidth * 0.5f;
                    cy = startY + slot * (NodeHeight + VerticalGap) + NodeHeight * 0.5f;
                }
                else
                {
                    var groupSpan = bucket.Count * NodeWidth + (bucket.Count - 1) * HorizontalGap;
                    var startX = (viewW - groupSpan) * 0.5f;
                    cx = startX + slot * (NodeWidth + HorizontalGap) + NodeWidth * 0.5f;
                    cy = Padding + effectiveLayer * (NodeHeight + VerticalGap) + NodeHeight * 0.5f;
                }

                centers[idx] = (cx, cy);
                labels.Add(new XMermaidLabelOverlay(nodes[idx].Label, cx * zoom, cy * zoom, IsEdgeLabel: false));
            }
        }

        var fillBuilder = VectorPath.CreateBuilder(count * 8);
        var edgeBuilder = VectorPath.CreateBuilder(Math.Max(8, edges.Count * 4));
        var arrowBuilder = VectorPath.CreateBuilder(Math.Max(8, edges.Count * 4));

        for (var i = 0; i < count; i++)
        {
            var (cx, cy) = centers[i];
            AppendNodeShape(fillBuilder, nodes[i].Shape, cx, cy, NodeWidth, NodeHeight);
        }

        for (var e = 0; e < edges.Count; e++)
        {
            var edge = edges[e];
            if (!idToIndex.TryGetValue(edge.FromId, out var fi) || !idToIndex.TryGetValue(edge.ToId, out var ti))
            {
                continue;
            }

            var (x1, y1) = centers[fi];
            var (x2, y2) = centers[ti];
            var dx = x2 - x1;
            var dy = y2 - y1;
            var dist = MathF.Sqrt(dx * dx + dy * dy);
            if (dist < 1f)
            {
                continue;
            }

            var ux = dx / dist;
            var uy = dy / dist;
            var padStart = ComputeShapeEdgePadding(nodes[fi].Shape, ux, uy);
            var padEnd = ComputeShapeEdgePadding(nodes[ti].Shape, ux, uy) + 2f;

            var sx = x1 + ux * padStart;
            var sy = y1 + uy * padStart;
            var ex = x2 - ux * padEnd;
            var ey = y2 - uy * padEnd;

            if (edge.Dashed)
            {
                AppendDashedLine(edgeBuilder, sx, sy, ex, ey, dashLen: 6f, gapLen: 4f);
            }
            else
            {
                edgeBuilder.MoveTo(sx, sy).LineTo(ex, ey);
            }

            AppendArrowHead(arrowBuilder, ex, ey, ux, uy, size: 7f);

            if (!string.IsNullOrEmpty(edge.Label))
            {
                labels.Add(new XMermaidLabelOverlay(edge.Label!, ((sx + ex) * 0.5f) * zoom, ((sy + ey) * 0.5f) * zoom, IsEdgeLabel: true));
            }
        }

        var spec = ComposeLayers(fillBuilder.Build(), edgeBuilder.Build(), arrowBuilder.Build(), viewW, viewH, in token);
        return new XMermaidRenderOutput(spec, viewW * zoom, viewH * zoom, labels);
    }

    private static float ComputeShapeEdgePadding(XMermaidNodeShape shape, float ux, float uy)
    {
        var halfW = NodeWidth * 0.5f;
        var halfH = NodeHeight * 0.5f;
        return shape switch
        {
            XMermaidNodeShape.Circle => MathF.Min(NodeWidth, NodeHeight) * 0.52f,
            XMermaidNodeShape.Diamond => 1f / MathF.Max(0.001f, (MathF.Abs(ux) / halfW) + (MathF.Abs(uy) / halfH)),
            _ => MathF.Abs(ux) > MathF.Abs(uy) ? halfW : halfH
        };
    }

    private static XMermaidRenderOutput BuildSequence(XMermaidDiagram diagram, in XThemeToken token, float zoom)
    {
        var participants = diagram.Nodes;
        var messages = diagram.Edges;
        var pCount = participants.Count;
        var colWidth = 132f;
        var headerHeight = 36f;
        var rowHeight = 44f;

        var viewW = Padding * 2f + pCount * colWidth;
        var viewH = Padding * 2f + headerHeight + Math.Max(1, messages.Count) * rowHeight + 24f;

        var idToCol = new Dictionary<string, int>(pCount, StringComparer.Ordinal);
        var colCenters = new float[pCount];
        var labels = new List<XMermaidLabelOverlay>(pCount + messages.Count);

        var fillBuilder = VectorPath.CreateBuilder(pCount * 6);
        var edgeBuilder = VectorPath.CreateBuilder(pCount * 8 + messages.Count * 4);
        var arrowBuilder = VectorPath.CreateBuilder(Math.Max(4, messages.Count * 4));

        var boxTop = Padding;
        var lifelineTop = boxTop + headerHeight;
        var lifelineBottom = viewH - Padding;

        for (var i = 0; i < pCount; i++)
        {
            idToCol[participants[i].Id] = i;
            var cx = Padding + i * colWidth + colWidth * 0.5f;
            colCenters[i] = cx;
            AppendRoundedRect(fillBuilder, cx - 48f, boxTop, 96f, headerHeight, 6f);
            AppendDashedLine(edgeBuilder, cx, lifelineTop, cx, lifelineBottom, dashLen: 5f, gapLen: 4f);
            labels.Add(new XMermaidLabelOverlay(participants[i].Label, cx * zoom, (boxTop + headerHeight * 0.5f) * zoom, IsEdgeLabel: false));
        }

        for (var m = 0; m < messages.Count; m++)
        {
            var msg = messages[m];
            if (!idToCol.TryGetValue(msg.FromId, out var fi) || !idToCol.TryGetValue(msg.ToId, out var ti))
            {
                continue;
            }

            var y = lifelineTop + (m + 0.65f) * rowHeight;
            var sx = colCenters[fi];
            var ex = colCenters[ti];
            if (MathF.Abs(ex - sx) < 1f)
            {
                // Self-call loop
                edgeBuilder.MoveTo(sx, y).LineTo(sx + 32f, y).LineTo(sx + 32f, y + 16f).LineTo(sx + 2f, y + 16f);
                AppendArrowHead(arrowBuilder, sx + 2f, y + 16f, -1f, 0f, size: 6f);
                if (!string.IsNullOrEmpty(msg.Label))
                {
                    labels.Add(new XMermaidLabelOverlay(msg.Label!, (sx + 36f) * zoom, (y + 8f) * zoom, IsEdgeLabel: true));
                }
            }
            else
            {
                var dir = ex > sx ? 1f : -1f;
                var targetX = ex - dir * 3f;
                if (msg.Dashed)
                {
                    AppendDashedLine(edgeBuilder, sx, y, targetX, y, dashLen: 6f, gapLen: 4f);
                }
                else
                {
                    edgeBuilder.MoveTo(sx, y).LineTo(targetX, y);
                }
                AppendArrowHead(arrowBuilder, targetX, y, dir, 0f, size: 7f);
                if (!string.IsNullOrEmpty(msg.Label))
                {
                    labels.Add(new XMermaidLabelOverlay(msg.Label!, ((sx + ex) * 0.5f) * zoom, (y - 10f) * zoom, IsEdgeLabel: true));
                }
            }
        }

        var spec = ComposeLayers(fillBuilder.Build(), edgeBuilder.Build(), arrowBuilder.Build(), viewW, viewH, in token);
        return new XMermaidRenderOutput(spec, viewW * zoom, viewH * zoom, labels);
    }

    private static NodeVectorPathSpec ComposeLayers(
        VectorPath nodeShapes,
        VectorPath edgeLines,
        VectorPath arrowHeads,
        float viewW,
        float viewH,
        in XThemeToken token)
    {
        var layers = new List<VectorPathLayer>(4);
        if (nodeShapes.VerbCount > 0)
        {
            layers.Add(new VectorPathLayer(
                Path: nodeShapes,
                ViewBoxWidth: viewW,
                ViewBoxHeight: viewH,
                FillRgba: token.MermaidNodeBg.Packed,
                UseCurrentColorForFill: false,
                StrokeRgba: token.MermaidEdgeColor.Packed,
                UseCurrentColorForStroke: false,
                StrokeWidth: 1.75f,
                StrokeCap: VectorStrokeCap.Round,
                StrokeJoin: VectorStrokeJoin.Round));
        }

        if (edgeLines.VerbCount > 0)
        {
            layers.Add(new VectorPathLayer(
                Path: edgeLines,
                ViewBoxWidth: viewW,
                ViewBoxHeight: viewH,
                FillRgba: 0u,
                UseCurrentColorForFill: false,
                StrokeRgba: token.MermaidEdgeColor.Packed,
                UseCurrentColorForStroke: false,
                StrokeWidth: 1.75f,
                StrokeCap: VectorStrokeCap.Round,
                StrokeJoin: VectorStrokeJoin.Round));
        }

        if (arrowHeads.VerbCount > 0)
        {
            layers.Add(new VectorPathLayer(
                Path: arrowHeads,
                ViewBoxWidth: viewW,
                ViewBoxHeight: viewH,
                FillRgba: token.MermaidEdgeColor.Packed,
                UseCurrentColorForFill: false));
        }

        return new NodeVectorPathSpec(layers.ToArray());
    }

    private static void AppendNodeShape(
        VectorPathBuilder builder,
        XMermaidNodeShape shape,
        float cx,
        float cy,
        float width,
        float height)
    {
        var left = cx - width * 0.5f;
        var top = cy - height * 0.5f;

        switch (shape)
        {
            case XMermaidNodeShape.Diamond:
                builder.MoveTo(cx, top)
                    .LineTo(left + width, cy)
                    .LineTo(cx, top + height)
                    .LineTo(left, cy)
                    .Close();
                break;

            case XMermaidNodeShape.Circle:
                var r = MathF.Min(width, height) * 0.52f;
                var k = r * 0.55228475f;
                builder.MoveTo(cx, cy - r)
                    .CubicTo(cx + k, cy - r, cx + r, cy - k, cx + r, cy)
                    .CubicTo(cx + r, cy + k, cx + k, cy + r, cx, cy + r)
                    .CubicTo(cx - k, cy + r, cx - r, cy + k, cx - r, cy)
                    .CubicTo(cx - r, cy - k, cx - k, cy - r, cx, cy - r)
                    .Close();
                break;

            case XMermaidNodeShape.Round:
                AppendRoundedRect(builder, left, top, width, height, MathF.Min(16f, height * 0.45f));
                break;

            default:
                AppendRoundedRect(builder, left, top, width, height, 6f);
                break;
        }
    }

    private static void AppendRoundedRect(VectorPathBuilder builder, float x, float y, float w, float h, float r)
    {
        var radius = MathF.Min(r, MathF.Min(w, h) * 0.5f);
        var right = x + w;
        var bottom = y + h;

        builder.MoveTo(x + radius, y)
            .LineTo(right - radius, y)
            .QuadTo(right, y, right, y + radius)
            .LineTo(right, bottom - radius)
            .QuadTo(right, bottom, right - radius, bottom)
            .LineTo(x + radius, bottom)
            .QuadTo(x, bottom, x, bottom - radius)
            .LineTo(x, y + radius)
            .QuadTo(x, y, x + radius, y)
            .Close();
    }

    private static void AppendDashedLine(
        VectorPathBuilder builder,
        float x1,
        float y1,
        float x2,
        float y2,
        float dashLen,
        float gapLen)
    {
        var dx = x2 - x1;
        var dy = y2 - y1;
        var total = MathF.Sqrt(dx * dx + dy * dy);
        if (total < 0.5f)
        {
            return;
        }

        var ux = dx / total;
        var uy = dy / total;
        var step = dashLen + gapLen;
        for (var d = 0f; d < total; d += step)
        {
            var segEnd = MathF.Min(total, d + dashLen);
            builder.MoveTo(x1 + ux * d, y1 + uy * d)
                .LineTo(x1 + ux * segEnd, y1 + uy * segEnd);
        }
    }

    private static void AppendArrowHead(
        VectorPathBuilder builder,
        float tipX,
        float tipY,
        float ux,
        float uy,
        float size)
    {
        var px = -uy;
        var py = ux;
        var baseX = tipX - ux * size;
        var baseY = tipY - uy * size;
        var halfW = size * 0.52f;

        builder.MoveTo(tipX, tipY)
            .LineTo(baseX + px * halfW, baseY + py * halfW)
            .LineTo(baseX - px * halfW, baseY - py * halfW)
            .Close();
    }
}

/// <summary>
/// Pure C# <see cref="DeclarativeComponent"/> Mermaid diagram renderer mirroring Ant Design X's <c>Mermaid</c>,
/// parsing flowcharts (<c>graph TD/LR</c>, <c>flowchart TD/LR</c>) and <c>sequenceDiagram</c> into real native GPU
/// <see cref="NodeVectorPathSpec"/> layers registered in <see cref="VectorPathTable"/>, complete with
/// Diagram/Code toggle and interactive zoom controls.
/// </summary>
public sealed class XMermaid : XDeclarativeComponentBase
{
    private static readonly ComponentStyleKey MermaidStyleKey = ComponentStyleKey.Register("XMermaid");
    private static readonly ushort ClassRoot = CssAtomRegistry.Intern("x-mermaid");
    private static readonly ushort ClassHeader = CssAtomRegistry.Intern("x-mermaid-header");
    private static readonly ushort ClassTitle = CssAtomRegistry.Intern("x-mermaid-title");
    private static readonly ushort ClassControls = CssAtomRegistry.Intern("x-mermaid-controls");
    private static readonly ushort ClassBtn = CssAtomRegistry.Intern("x-mermaid-btn");
    private static readonly ushort ClassBtnActive = CssAtomRegistry.Intern("x-mermaid-btn-active");
    private static readonly ushort ClassZoomLabel = CssAtomRegistry.Intern("x-mermaid-zoom-label");
    private static readonly ushort ClassStage = CssAtomRegistry.Intern("x-mermaid-stage");
    private static readonly ushort ClassCanvas = CssAtomRegistry.Intern("x-mermaid-canvas");
    private static readonly ushort ClassLabels = CssAtomRegistry.Intern("x-mermaid-labels");
    private static readonly ushort ClassLabelChip = CssAtomRegistry.Intern("x-mermaid-label-chip");

    private readonly Signal<string> _content;
    private readonly Signal<XMermaidViewMode> _viewMode;
    private readonly Signal<float> _zoom;
    private readonly Signal<string?> _headerTitle;
    private readonly NodeRef _canvasWrapRef = new();
    private readonly NodeRef _canvasRef = new();
    private readonly NodeRef _labelOverlayRef = new();
    private readonly NodeRef _diagramBtnRef = new();
    private readonly NodeRef _codeBtnRef = new();
    private readonly NodeRef _zoomInBtnRef = new();
    private readonly NodeRef _zoomOutBtnRef = new();
    private XMermaidRenderOutput? _lastOutput;
    private ReactiveEffect? _vectorSyncEffect;

    /// <summary>Creates a new <see cref="XMermaid"/> component.</summary>
    public XMermaid(ReactiveScheduler? scheduler = null)
    {
        var sched = scheduler ?? ReactiveScheduler.Current;
        _content = new Signal<string>(string.Empty, sched);
        _viewMode = new Signal<XMermaidViewMode>(XMermaidViewMode.Diagram, sched);
        _zoom = new Signal<float>(1f, sched);
        _headerTitle = new Signal<string?>(null, sched);
    }

    /// <inheritdoc />
    public override ComponentStyleKey StyleKey => MermaidStyleKey;

    /// <summary>Raw Mermaid diagram DSL text.</summary>
    public string Content
    {
        get => _content.Value;
        set => _content.Value = value ?? string.Empty;
    }

    /// <summary>Active display mode (<see cref="XMermaidViewMode.Diagram"/> or <see cref="XMermaidViewMode.Code"/>).</summary>
    public XMermaidViewMode ViewMode
    {
        get => _viewMode.Value;
        set => SetViewMode(value);
    }

    /// <summary>Canvas zoom multiplier clamped between <c>0.25</c> and <c>3.0</c>.</summary>
    public float Zoom
    {
        get => _zoom.Value;
        set => SetZoom(value);
    }

    /// <summary>Optional header toolbar title (defaults to <c>"Mermaid"</c>).</summary>
    public string? HeaderTitle
    {
        get => _headerTitle.Value;
        set => _headerTitle.Value = value;
    }

    /// <summary>Callback invoked when <see cref="ViewMode"/> changes.</summary>
    public Action<XMermaidViewMode>? OnViewModeChange { get; set; }

    /// <summary>Callback invoked when <see cref="Zoom"/> changes.</summary>
    public Action<float>? OnZoomChange { get; set; }

    /// <summary>Most recently parsed <see cref="XMermaidDiagram"/>.</summary>
    public XMermaidDiagram ParsedDiagram => XMermaidParser.Parse(_content.Value);

    /// <summary>Most recently generated <see cref="NodeVectorPathSpec"/> attached to <see cref="CanvasNode"/>.</summary>
    public NodeVectorPathSpec? LastVectorSpec => _lastOutput?.Spec;

    /// <summary>Current scaled canvas width in logical pixels.</summary>
    public float CanvasWidth => _lastOutput?.Width ?? 0f;

    /// <summary>Current scaled canvas height in logical pixels.</summary>
    public float CanvasHeight => _lastOutput?.Height ?? 0f;

    /// <summary>Mounted native GPU <see cref="ElementTag.Path"/> canvas node when in <see cref="XMermaidViewMode.Diagram"/> mode.</summary>
    public NodeId CanvasNode => _canvasRef.Current;

    /// <summary>Toolbar button switching to Diagram mode.</summary>
    public NodeId DiagramModeButtonNode => _diagramBtnRef.Current;

    /// <summary>Toolbar button switching to Code mode.</summary>
    public NodeId CodeModeButtonNode => _codeBtnRef.Current;

    /// <summary>Toolbar button increasing zoom.</summary>
    public NodeId ZoomInButtonNode => _zoomInBtnRef.Current;

    /// <summary>Toolbar button decreasing zoom.</summary>
    public NodeId ZoomOutButtonNode => _zoomOutBtnRef.Current;

    /// <summary>Switches between <see cref="XMermaidViewMode.Diagram"/> and <see cref="XMermaidViewMode.Code"/>.</summary>
    public void ToggleViewMode()
        => SetViewMode(_viewMode.Peek() == XMermaidViewMode.Diagram ? XMermaidViewMode.Code : XMermaidViewMode.Diagram);

    /// <summary>Sets the active display mode and notifies <see cref="OnViewModeChange"/>.</summary>
    public void SetViewMode(XMermaidViewMode mode)
    {
        if (_viewMode.Peek() == mode)
        {
            return;
        }
        _viewMode.Value = mode;
        OnViewModeChange?.Invoke(mode);
    }

    /// <summary>Sets the zoom factor clamped to <c>[0.25, 3.0]</c> and notifies <see cref="OnZoomChange"/>.</summary>
    public void SetZoom(float nextZoom)
    {
        var clamped = Math.Clamp(float.IsFinite(nextZoom) ? nextZoom : 1f, 0.25f, 3f);
        if (MathF.Abs(_zoom.Peek() - clamped) < 0.0001f)
        {
            return;
        }
        _zoom.Value = clamped;
        OnZoomChange?.Invoke(clamped);
    }

    /// <summary>Increases <see cref="Zoom"/> by <paramref name="step"/>.</summary>
    public void ZoomIn(float step = 0.25f) => SetZoom(_zoom.Peek() + MathF.Abs(step));

    /// <summary>Decreases <see cref="Zoom"/> by <paramref name="step"/>.</summary>
    public void ZoomOut(float step = 0.25f) => SetZoom(_zoom.Peek() - MathF.Abs(step));

    /// <summary>Resets <see cref="Zoom"/> back to <c>1.0</c>.</summary>
    public void ResetZoom() => SetZoom(1f);

    /// <inheritdoc />
    protected override UiNode Render()
    {
        var root = Ui.Div("x-mermaid", b =>
        {
            b.Div("x-mermaid-header", hdr =>
            {
                hdr.Text(() => _headerTitle.Value ?? "Mermaid").Class("x-mermaid-title");

                hdr.Div("x-mermaid-controls", ctrl =>
                {
                    ctrl.Button(() => AmbientLocale.DiagramModeText)
                        .Class("x-mermaid-btn")
                        .ClassWhen("x-mermaid-btn-active", () => _viewMode.Value == XMermaidViewMode.Diagram)
                        .Data("action", "mode-diagram")
                        .TabIndex(0)
                        .Ref(_diagramBtnRef)
                        .OnClick(() => SetViewMode(XMermaidViewMode.Diagram));

                    ctrl.Button(() => AmbientLocale.CodeModeText)
                        .Class("x-mermaid-btn")
                        .ClassWhen("x-mermaid-btn-active", () => _viewMode.Value == XMermaidViewMode.Code)
                        .Data("action", "mode-code")
                        .TabIndex(0)
                        .Ref(_codeBtnRef)
                        .OnClick(() => SetViewMode(XMermaidViewMode.Code));

                    ctrl.Button("-")
                        .Class("x-mermaid-btn")
                        .Data("action", "zoom-out")
                        .TabIndex(0)
                        .Ref(_zoomOutBtnRef)
                        .OnClick(() => ZoomOut());

                    ctrl.Button(() => string.Create(CultureInfo.InvariantCulture, $"{MathF.Round(_zoom.Value * 100f):0}%"))
                        .Class("x-mermaid-btn x-mermaid-zoom-label")
                        .Data("action", "zoom-reset")
                        .TabIndex(0)
                        .OnClick(ResetZoom);

                    ctrl.Button("+")
                        .Class("x-mermaid-btn")
                        .Data("action", "zoom-in")
                        .TabIndex(0)
                        .Ref(_zoomInBtnRef)
                        .OnClick(() => ZoomIn());
                });
            });

            b.Switch(
                _viewMode,
                mode => mode == XMermaidViewMode.Code
                    ? Ui.Component(() => new XCodeHighlighter())
                        .Bind(hl =>
                        {
                            hl.Language = "mermaid";
                            hl.Code = _content.Value;
                            hl.ShowLineNumbers = true;
                        })
                    : Ui.Div("x-mermaid-stage", stage =>
                    {
                        stage.Div("x-mermaid-canvas-wrap", wrap =>
                        {
                            wrap.Element(ElementTag.Path, "x-mermaid-canvas")
                                .Class("x-mermaid-canvas")
                                .Ref(_canvasRef)
                                .Ref(SyncCanvasVectorPath)
                                .StyleWhen(s =>
                                {
                                    var diagram = XMermaidParser.Parse(_content.Value);
                                    var token = CurrentXToken;
                                    var output = XMermaidVectorBuilder.Build(diagram, in token, _zoom.Value);
                                    _lastOutput = output;
                                    s.Width(output.Width).Height(output.Height);
                                });

                            wrap.Div("x-mermaid-label-overlay")
                                .Boundary(NodeBoundaryFlags.IgnoreHitTest)
                                .Ref(_labelOverlayRef)
                                .Ref(SyncLabelOverlay);
                        })
                        .Ref(_canvasWrapRef)
                        .StyleWhen(s =>
                        {
                            var diagram = XMermaidParser.Parse(_content.Value);
                            var token = CurrentXToken;
                            var output = XMermaidVectorBuilder.Build(diagram, in token, _zoom.Value);
                            _lastOutput = output;
                            s.Width(output.Width).Height(output.Height);
                        });
                    }));
        })
        .Data("view-mode", () => _viewMode.Value == XMermaidViewMode.Code ? "code" : "diagram")
        .Data("zoom", () => _zoom.Value.ToString("0.##", CultureInfo.InvariantCulture));

        return BindRoot(root);
    }

    private void SyncCanvasVectorPath(NodeId canvasNode)
    {
        if (MountedArena is not { } arena || canvasNode.IsNone || !arena.IsAlive(canvasNode))
        {
            return;
        }
        var token = CurrentXToken;
        var diagram = XMermaidParser.Parse(_content.Peek());
        var output = XMermaidVectorBuilder.Build(diagram, in token, _zoom.Peek());
        _lastOutput = output;
        VectorPathTable.For(arena).Set(arena, canvasNode, output.Spec);
        RenderOverlayLabels(arena, in token, output);
    }

    private void SyncLabelOverlay(NodeId overlayNode)
    {
        if (MountedArena is not { } arena || overlayNode.IsNone || !arena.IsAlive(overlayNode))
        {
            return;
        }
        var token = CurrentXToken;
        var output = _lastOutput ?? XMermaidVectorBuilder.Build(XMermaidParser.Parse(_content.Peek()), in token, _zoom.Peek());
        _lastOutput = output;
        RenderOverlayLabels(arena, in token, output);
    }

    private void RenderOverlayLabels(NodeArena arena, in XThemeToken token, XMermaidRenderOutput output)
    {
        var wrapNode = _canvasWrapRef.Current;
        if (!wrapNode.IsNone && arena.IsAlive(wrapNode))
        {
            LayoutStyleTable.Edit(arena, wrapNode).Position = PositionType.Relative;
        }

        var overlay = _labelOverlayRef.Current;
        if (overlay.IsNone || !arena.IsAlive(overlay))
        {
            return;
        }

        ref var ovExt = ref LayoutStyleTable.Edit(arena, overlay);
        ovExt.Position = PositionType.Absolute;
        ovExt.SetInset(LayoutLength.Px(0f));
        ovExt.SetOverflow(OverflowMode.Hidden);
        ovExt.SetZIndex(5);

        var child = arena.GetTopology(overlay).FirstChild;
        while (!child.IsNone)
        {
            var next = arena.GetTopology(child).NextSibling;
            arena.DestroySubtree(child);
            child = next;
        }

        var w = MathF.Max(1f, output.Width);
        var h = MathF.Max(1f, output.Height);
        var zoom = MathF.Max(0.25f, _zoom.Peek());
        var labels = output.Labels;

        for (var i = 0; i < labels.Count; i++)
        {
            var lbl = labels[i];
            if (string.IsNullOrWhiteSpace(lbl.Text))
            {
                continue;
            }

            var fontSize = Math.Clamp((lbl.IsEdgeLabel ? 10.5f : 11.5f) * zoom, 8.5f, 18f);
            var boxH = lbl.IsEdgeLabel ? MathF.Max(16f, fontSize + 5f) : MathF.Max(18f, fontSize + 6f);
            var estW = lbl.IsEdgeLabel
                ? MathF.Min(w * 0.65f, MathF.Max(28f, lbl.Text.Length * fontSize * 0.62f + 12f))
                : MathF.Min(w * 0.8f, MathF.Max(40f, MathF.Min(110f * zoom, lbl.Text.Length * fontSize * 0.62f + 10f)));

            var leftPct = Math.Clamp((lbl.X - estW * 0.5f) / w * 100f, 0f, MathF.Max(0f, 100f - (estW / w * 100f)));
            var widthPct = Math.Clamp(estW / w * 100f, 4f, 100f - leftPct);
            var topPct = Math.Clamp(lbl.Y / h * 100f, 0f, 100f);

            var item = arena.CreateNode(ElementTag.Div, lbl.IsEdgeLabel ? "x-mermaid-edge-label" : "x-mermaid-node-label");
            arena.SetBoundaries(item, NodeBoundaryFlags.IgnoreHitTest);
            ref var iExt = ref LayoutStyleTable.Edit(arena, item);
            iExt.Position = PositionType.Absolute;
            iExt.InsetLeft = LayoutLength.Percent(leftPct);
            iExt.InsetTop = LayoutLength.Percent(topPct);
            iExt.Width = LayoutLength.Percent(widthPct);
            iExt.HasJustifyContent = true;
            iExt.JustifyContent = JustifyContent.Center;
            iExt.HasAlignItems = true;
            iExt.AlignItems = AlignItems.Center;
            iExt.SetOverflow(OverflowMode.Hidden);

            if (lbl.IsEdgeLabel)
            {
                StyleResolver.SetInlineStyle(arena, item, new StyleDeclaration
                {
                    IsFlexRow = true,
                    Height = boxH,
                    Padding = new EdgeInsets(0f, 4f, 0f, 4f),
                    Margin = new EdgeInsets(-boxH * 0.5f, 0f, 0f, 0f),
                    BorderRadius = 4f,
                    Background = token.Alias.ColorBgContainer
                });
            }
            else
            {
                StyleResolver.SetInlineStyle(arena, item, new StyleDeclaration
                {
                    IsFlexRow = true,
                    Height = boxH,
                    Margin = new EdgeInsets(-boxH * 0.5f, 0f, 0f, 0f)
                });
            }
            arena.AppendChild(overlay, item);

            var txt = arena.CreateNode(ElementTag.Text, "x-mermaid-label-text");
            arena.SetBoundaries(txt, NodeBoundaryFlags.IgnoreHitTest);
            arena.SetText(txt, lbl.Text);
            StyleResolver.SetInlineStyle(arena, txt, new StyleDeclaration
            {
                FontSize = fontSize,
                FontWeight = lbl.IsEdgeLabel ? 500 : 600,
                Color = lbl.IsEdgeLabel ? token.Alias.ColorTextSecondary : token.Alias.ColorTextHeading
            });
            arena.AppendChild(item, txt);
        }

        StyleResolver.ResolveTree(arena, overlay);
        arena.MarkDirty(overlay, DirtyFlags.Layout | DirtyFlags.Paint);
    }

    /// <inheritdoc />
    protected override void OnMounted()
    {
        base.OnMounted();
        var arena = MountedArena;
        if (arena is null)
        {
            return;
        }

        _vectorSyncEffect?.Dispose();
        _vectorSyncEffect = new ReactiveEffect(() =>
        {
            var mode = _viewMode.Value;
            var content = _content.Value;
            var zoom = _zoom.Value;

            if (mode != XMermaidViewMode.Diagram)
            {
                return;
            }

            var canvas = _canvasRef.Current;
            if (canvas.IsNone || !arena.IsAlive(canvas))
            {
                return;
            }

            var token = CurrentXToken;
            var diagram = XMermaidParser.Parse(content);
            var output = XMermaidVectorBuilder.Build(diagram, in token, zoom);
            _lastOutput = output;
            VectorPathTable.For(arena).Set(arena, canvas, output.Spec);
            RenderOverlayLabels(arena, in token, output);
        }, ReactiveScheduler.Current);
    }

    /// <inheritdoc />
    protected override void OnThemeApplied(NodeArena arena, in ResolvedTheme theme, in XThemeToken token)
    {
        base.OnThemeApplied(arena, in theme, in token);
        if (_viewMode.Peek() != XMermaidViewMode.Diagram)
        {
            return;
        }
        var canvas = _canvasRef.Current;
        if (canvas.IsNone || !arena.IsAlive(canvas))
        {
            return;
        }
        var diagram = XMermaidParser.Parse(_content.Peek());
        var output = XMermaidVectorBuilder.Build(diagram, in token, _zoom.Peek());
        _lastOutput = output;
        VectorPathTable.For(arena).Set(arena, canvas, output.Spec);
        RenderOverlayLabels(arena, in token, output);
    }

    /// <inheritdoc />
    protected override void OnUnmounting()
    {
        _vectorSyncEffect?.Dispose();
        _vectorSyncEffect = null;
        if (MountedArena is { } arena && !_canvasRef.Current.IsNone && arena.IsAlive(_canvasRef.Current))
        {
            VectorPathTable.TryGetFor(arena)?.Clear(arena, _canvasRef.Current);
        }
        base.OnUnmounting();
    }

    /// <inheritdoc />
    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _vectorSyncEffect?.Dispose();
            _vectorSyncEffect = null;
        }
        base.Dispose(disposing);
    }

    /// <inheritdoc />
    protected override void SyncSemantics(NodeArena arena, NodeId rootNode)
    {
        var title = !string.IsNullOrWhiteSpace(_headerTitle.Value) ? _headerTitle.Value! : "Mermaid";
        var mode = _viewMode.Value;
        var zoom = _zoom.Value;
        var diagram = XMermaidParser.Parse(_content.Value);
        var modeText = mode == XMermaidViewMode.Code ? "code" : "diagram";
        var summary = string.Create(
            CultureInfo.InvariantCulture,
            $"{diagram.Kind} ({diagram.Nodes.Count} nodes, {MathF.Round(zoom * 100f):0}%)");

        ApplyRootSemantics(
            arena,
            rootNode,
            role: SemanticsRole.Group,
            name: title,
            value: modeText,
            helpText: summary);
    }

    /// <inheritdoc />
    protected override void BuildXStyles(StyleSheetBuilder css, in XThemeToken token)
    {
        var t = token;
        css.Rule(ClassRoot)
            .FlexColumn()
            .BorderRadius(t.Alias.BorderRadiusLG)
            .Border(1f, t.BubbleBorderColor)
            .Background(t.Alias.ColorBgContainer);

        css.Rule(ClassHeader)
            .FlexRow()
            .AlignCenter()
            .Gap(8f)
            .Padding(6f, 12f)
            .Border(1f, t.Alias.ColorSplit)
            .Background(t.SourceChipBg);

        css.Rule(ClassTitle)
            .FlexGrow(1f)
            .FontSize(t.Alias.FontSizeSM)
            .FontWeight(600)
            .Color(t.Alias.ColorTextHeading);

        css.Rule(ClassControls)
            .FlexRow()
            .AlignCenter()
            .Gap(4f);

        css.Rule(ClassBtn)
            .Padding(2f, 8f)
            .BorderRadius(4f)
            .Border(1f, t.BubbleBorderColor)
            .Background(t.Alias.ColorBgContainer)
            .Color(t.Alias.ColorTextSecondary)
            .FontSize(t.Alias.FontSizeSM);

        css.Rule(ClassBtn, ClassBtnActive)
            .BorderColor(t.Alias.ColorPrimary)
            .Background(t.Alias.ColorPrimaryBg)
            .Color(t.Alias.ColorPrimary)
            .FontWeight(600);

        css.Rule(ClassZoomLabel)
            .Color(t.Alias.ColorText);

        css.Rule(ClassStage)
            .FlexColumn()
            .AlignCenter()
            .Gap(8f)
            .Padding(12f)
            .Background(t.Alias.ColorBgContainer);

        css.Rule(ClassCanvas)
            .Background(t.Alias.ColorBgContainer);

        css.Rule(ClassLabels)
            .FlexRow()
            .Gap(6f);

        css.Rule(ClassLabelChip)
            .Padding(2f, 6f)
            .BorderRadius(4f)
            .Background(t.SourceChipBg)
            .Color(t.Alias.ColorTextSecondary)
            .FontSize(t.Alias.FontSizeSM);
    }
}
