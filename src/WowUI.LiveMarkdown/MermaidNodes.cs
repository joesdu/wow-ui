using System.Collections.Immutable;
using System.Globalization;
using System.Windows.Input;
using WowUI.Core;
using WowUI.Layout;
using WowUI.Platform.Abstractions;
using WowUI.Rendering.Abstractions;
using WowUI.Style;

namespace WowUI.LiveMarkdown;

/// <summary>Mermaid diagram family recognized by <see cref="MermaidParser"/>.</summary>
public enum MermaidDiagramKind : byte
{
    /// <summary>Unrecognized or empty Mermaid diagram.</summary>
    Unknown = 0,
    /// <summary>Flowchart or directed graph (<c>flowchart TD/LR/BT/RL</c>, <c>graph TD/LR/BT/RL</c>).</summary>
    Flowchart = 1,
    /// <summary>Sequence interaction diagram (<c>sequenceDiagram</c>).</summary>
    Sequence = 2,
    /// <summary>State machine diagram (<c>stateDiagram</c>, <c>stateDiagram-v2</c>).</summary>
    State = 3,
    /// <summary>Pie chart (<c>pie</c>, <c>pie title ...</c>).</summary>
    Pie = 4
}

/// <summary>Flow direction for Mermaid flowcharts and state diagrams.</summary>
public enum MermaidDirection : byte
{
    /// <summary>Top-to-bottom (<c>TD</c> / <c>TB</c>).</summary>
    TopDown = 0,
    /// <summary>Left-to-right (<c>LR</c>).</summary>
    LeftRight = 1,
    /// <summary>Bottom-to-top (<c>BT</c>).</summary>
    BottomTop = 2,
    /// <summary>Right-to-left (<c>RL</c>).</summary>
    RightLeft = 3
}

/// <summary>Geometric node shape parsed from Mermaid syntax.</summary>
public enum MermaidNodeShape : byte
{
    /// <summary>Rectangle (<c>A[Label]</c>).</summary>
    Rect = 0,
    /// <summary>Rounded / stadium box (<c>A(Label)</c> or <c>A([Label])</c>).</summary>
    Round = 1,
    /// <summary>Decision diamond (<c>A{Label}</c>).</summary>
    Diamond = 2,
    /// <summary>Circle (<c>A((Label))</c> or state <c>[*]</c>).</summary>
    Circle = 3,
    /// <summary>Database / cylinder (<c>A[(Label)]</c>).</summary>
    Cylinder = 4,
    /// <summary>Sequence diagram participant box.</summary>
    Participant = 5
}

/// <summary>Display mode for <see cref="MermaidBlockNode"/>.</summary>
public enum MermaidViewMode : byte
{
    /// <summary>Render native GPU vector diagram with positioned text overlays.</summary>
    Diagram = 0,
    /// <summary>Render raw Mermaid DSL source.</summary>
    Code = 1
}

/// <summary>Parsed node inside a <see cref="MermaidDiagram"/>.</summary>
public sealed record MermaidNode(string Id, string Label, MermaidNodeShape Shape = MermaidNodeShape.Rect);

/// <summary>Parsed directed edge or sequence message inside a <see cref="MermaidDiagram"/>.</summary>
public sealed record MermaidEdge(
    string FromId,
    string ToId,
    string? Label = null,
    bool Dashed = false,
    bool Thick = false);

/// <summary>Parsed slice inside a Mermaid <c>pie</c> chart.</summary>
public sealed record MermaidPieSlice(string Label, float Value);

/// <summary>Structured Mermaid diagram AST produced by <see cref="MermaidParser.Parse"/>.</summary>
public sealed record MermaidDiagram(
    MermaidDiagramKind Kind,
    MermaidDirection Direction,
    IReadOnlyList<MermaidNode> Nodes,
    IReadOnlyList<MermaidEdge> Edges,
    string? Title = null,
    IReadOnlyList<MermaidPieSlice>? PieSlices = null);

/// <summary>Positioned text overlay label rendered over a Mermaid vector canvas.</summary>
public readonly record struct MermaidLabelOverlay(string Text, float X, float Y, bool IsEdgeLabel);

/// <summary>Complete native GPU vector output and metadata produced for a <see cref="MermaidBlockNode"/>.</summary>
public sealed record MermaidDiagramInfo(
    string Kind,
    IReadOnlyList<string> NodeIds,
    int EdgeCount,
    NodeVectorPathSpec? VectorSpec,
    float DiagramWidth,
    float DiagramHeight)
{
    /// <summary>Structured parsed diagram AST.</summary>
    public MermaidDiagram? ParsedDiagram { get; init; }

    /// <summary>Positioned node, edge, and legend text overlays matching <see cref="VectorSpec"/>.</summary>
    public IReadOnlyList<MermaidLabelOverlay> Labels { get; init; } = ImmutableArray<MermaidLabelOverlay>.Empty;
}

/// <summary>
/// Pure C#, zero-reflection Mermaid DSL parser supporting <c>flowchart</c>/<c>graph</c> (TD/TB/LR/RL/BT),
/// <c>sequenceDiagram</c>, <c>stateDiagram</c>/<c>stateDiagram-v2</c>, and <c>pie</c> charts.
/// </summary>
public static class MermaidParser
{
    private static readonly string[] SequenceArrows = ["-->>", "->>", "-->", "->", "--x", "-x", "--)", "-)"];

    /// <summary>Parses Mermaid DSL text into a structured <see cref="MermaidDiagram"/>.</summary>
    public static MermaidDiagram Parse(string? content)
    {
        if (string.IsNullOrWhiteSpace(content))
        {
            return new MermaidDiagram(
                MermaidDiagramKind.Unknown,
                MermaidDirection.TopDown,
                ImmutableArray<MermaidNode>.Empty,
                ImmutableArray<MermaidEdge>.Empty);
        }

        var lines = content.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n').Split('\n');
        var kind = MermaidDiagramKind.Unknown;
        var direction = MermaidDirection.TopDown;
        string? title = null;
        var nodes = new List<MermaidNode>(8);
        var nodeIndex = new Dictionary<string, int>(StringComparer.Ordinal);
        var edges = new List<MermaidEdge>(8);
        var pieSlices = new List<MermaidPieSlice>(4);

        for (var i = 0; i < lines.Length; i++)
        {
            var raw = lines[i].Trim();
            if (raw.Length == 0 || raw.StartsWith("%%", StringComparison.Ordinal))
            {
                continue;
            }

            if (kind == MermaidDiagramKind.Unknown)
            {
                if (raw.StartsWith("sequenceDiagram", StringComparison.OrdinalIgnoreCase))
                {
                    kind = MermaidDiagramKind.Sequence;
                    continue;
                }
                if (raw.StartsWith("stateDiagram", StringComparison.OrdinalIgnoreCase))
                {
                    kind = MermaidDiagramKind.State;
                    continue;
                }
                if (raw.Equals("pie", StringComparison.OrdinalIgnoreCase)
                    || raw.StartsWith("pie ", StringComparison.OrdinalIgnoreCase))
                {
                    kind = MermaidDiagramKind.Pie;
                    var titleIdx = raw.IndexOf("title ", StringComparison.OrdinalIgnoreCase);
                    if (titleIdx > 0)
                    {
                        title = raw[(titleIdx + 6)..].Trim().Trim('"');
                    }
                    continue;
                }
                if (raw.StartsWith("flowchart", StringComparison.OrdinalIgnoreCase)
                    || raw.StartsWith("graph", StringComparison.OrdinalIgnoreCase))
                {
                    kind = MermaidDiagramKind.Flowchart;
                    direction = ParseFlowDirection(raw);
                    continue;
                }

                kind = MermaidDiagramKind.Flowchart;
            }

            switch (kind)
            {
                case MermaidDiagramKind.Sequence:
                    ParseSequenceLine(raw, nodes, nodeIndex, edges);
                    break;
                case MermaidDiagramKind.State:
                    ParseStateLine(raw, ref direction, nodes, nodeIndex, edges);
                    break;
                case MermaidDiagramKind.Pie:
                    ParsePieLine(raw, ref title, pieSlices);
                    break;
                default:
                    ParseFlowchartLine(raw, nodes, nodeIndex, edges);
                    break;
            }
        }

        return new MermaidDiagram(
            kind,
            direction,
            nodes.ToImmutableArray(),
            edges.ToImmutableArray(),
            title,
            pieSlices.Count > 0 ? pieSlices.ToImmutableArray() : ImmutableArray<MermaidPieSlice>.Empty);
    }

    private static MermaidDirection ParseFlowDirection(string header)
    {
        var parts = header.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length < 2) return MermaidDirection.TopDown;
        return parts[1].Trim().ToUpperInvariant() switch
        {
            "LR" => MermaidDirection.LeftRight,
            "RL" => MermaidDirection.RightLeft,
            "BT" => MermaidDirection.BottomTop,
            _ => MermaidDirection.TopDown
        };
    }

    private static void ParsePieLine(string line, ref string? title, List<MermaidPieSlice> slices)
    {
        if (line.StartsWith("title ", StringComparison.OrdinalIgnoreCase))
        {
            title = line[6..].Trim().Trim('"');
            return;
        }
        var colon = line.LastIndexOf(':');
        if (colon <= 0 || colon + 1 >= line.Length) return;
        var label = TrimQuotes(line[..colon]);
        var numStr = line[(colon + 1)..].Trim();
        if (label.Length > 0
            && float.TryParse(numStr, NumberStyles.Float, CultureInfo.InvariantCulture, out var value)
            && float.IsFinite(value)
            && value > 0f)
        {
            slices.Add(new MermaidPieSlice(label, value));
        }
    }

    private static void ParseStateLine(
        string line,
        ref MermaidDirection direction,
        List<MermaidNode> nodes,
        Dictionary<string, int> nodeIndex,
        List<MermaidEdge> edges)
    {
        if (line.StartsWith("direction ", StringComparison.OrdinalIgnoreCase))
        {
            direction = ParseFlowDirection(line);
            return;
        }
        if (line.StartsWith("state ", StringComparison.OrdinalIgnoreCase))
        {
            var rest = line[6..].Trim();
            var asIdx = rest.IndexOf(" as ", StringComparison.OrdinalIgnoreCase);
            if (asIdx > 0)
            {
                var label = TrimQuotes(rest[..asIdx]);
                var id = rest[(asIdx + 4)..].Trim();
                if (id.Length > 0)
                {
                    RegisterNode(id, label, MermaidNodeShape.Round, true, nodes, nodeIndex);
                }
            }
            return;
        }
        if (line.StartsWith("note ", StringComparison.OrdinalIgnoreCase) || line.Equals("end note", StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        var arrowIdx = line.IndexOf("-->", StringComparison.Ordinal);
        if (arrowIdx <= 0) return;

        var leftRaw = line[..arrowIdx].Trim();
        var rightPart = line[(arrowIdx + 3)..].Trim();
        string? edgeLabel = null;
        var colon = rightPart.IndexOf(':');
        string rightRaw;
        if (colon >= 0)
        {
            rightRaw = rightPart[..colon].Trim();
            edgeLabel = rightPart[(colon + 1)..].Trim();
        }
        else
        {
            rightRaw = rightPart;
        }

        var fromId = leftRaw == "[*]" ? "__start__" : leftRaw;
        var toId = rightRaw == "[*]" ? "__end__" : rightRaw;

        if (fromId.Length == 0 || toId.Length == 0) return;

        RegisterNode(
            fromId,
            leftRaw == "[*]" ? "●" : leftRaw,
            leftRaw == "[*]" ? MermaidNodeShape.Circle : MermaidNodeShape.Round,
            hasExplicitLabel: leftRaw == "[*]",
            nodes,
            nodeIndex);
        RegisterNode(
            toId,
            rightRaw == "[*]" ? "◎" : rightRaw,
            rightRaw == "[*]" ? MermaidNodeShape.Circle : MermaidNodeShape.Round,
            hasExplicitLabel: rightRaw == "[*]",
            nodes,
            nodeIndex);
        edges.Add(new MermaidEdge(fromId, toId, edgeLabel));
    }

    private static void ParseSequenceLine(
        string line,
        List<MermaidNode> nodes,
        Dictionary<string, int> nodeIndex,
        List<MermaidEdge> edges)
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
                RegisterNode(id, label, MermaidNodeShape.Participant, true, nodes, nodeIndex);
            }
            else if (rest.Length > 0)
            {
                RegisterNode(rest, rest, MermaidNodeShape.Participant, false, nodes, nodeIndex);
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
            if (arrowIdx <= 0) continue;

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
                toId = afterArrow;
            }

            if (fromId.Length > 0 && toId.Length > 0)
            {
                RegisterNode(fromId, fromId, MermaidNodeShape.Participant, false, nodes, nodeIndex);
                RegisterNode(toId, toId, MermaidNodeShape.Participant, false, nodes, nodeIndex);
                edges.Add(new MermaidEdge(fromId, toId, label, Dashed: arrow.StartsWith("--", StringComparison.Ordinal)));
            }
            return;
        }
    }

    private static void ParseFlowchartLine(
        string line,
        List<MermaidNode> nodes,
        Dictionary<string, int> nodeIndex,
        List<MermaidEdge> edges)
    {
        if (line.StartsWith("subgraph", StringComparison.OrdinalIgnoreCase)
            || line.Equals("end", StringComparison.OrdinalIgnoreCase)
            || line.StartsWith("style ", StringComparison.OrdinalIgnoreCase)
            || line.StartsWith("classDef ", StringComparison.OrdinalIgnoreCase)
            || line.StartsWith("class ", StringComparison.OrdinalIgnoreCase)
            || line.StartsWith("linkStyle ", StringComparison.OrdinalIgnoreCase))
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
        List<MermaidNode> nodes,
        Dictionary<string, int> nodeIndex,
        List<MermaidEdge> edges)
    {
        if (stmt.Length == 0) return;

        var pos = 0;
        if (!TryReadFlowNode(stmt, ref pos, out var prevId, out var prevLabel, out var prevShape, out var prevExplicit))
        {
            return;
        }
        RegisterNode(prevId, prevLabel, prevShape, prevExplicit, nodes, nodeIndex);

        while (pos < stmt.Length)
        {
            SkipSpaces(stmt, ref pos);
            if (pos >= stmt.Length) break;

            if (!TryReadFlowArrow(stmt, ref pos, out var edgeLabel, out var dashed, out var thick))
            {
                break;
            }

            SkipSpaces(stmt, ref pos);
            if (!TryReadFlowNode(stmt, ref pos, out var nextId, out var nextLabel, out var nextShape, out var nextExplicit))
            {
                break;
            }

            RegisterNode(nextId, nextLabel, nextShape, nextExplicit, nodes, nodeIndex);
            edges.Add(new MermaidEdge(prevId, nextId, edgeLabel, dashed, thick));
            prevId = nextId;
        }
    }

    private static bool TryReadFlowNode(
        string text,
        ref int pos,
        out string id,
        out string label,
        out MermaidNodeShape shape,
        out bool hasExplicitLabel)
    {
        SkipSpaces(text, ref pos);
        var idStart = pos;
        while (pos < text.Length && IsNodeIdChar(text[pos])) pos++;

        if (pos == idStart)
        {
            id = string.Empty;
            label = string.Empty;
            shape = MermaidNodeShape.Rect;
            hasExplicitLabel = false;
            return false;
        }

        id = text[idStart..pos];
        label = id;
        shape = MermaidNodeShape.Rect;
        hasExplicitLabel = false;

        if (pos >= text.Length) return true;

        if (text[pos] == '(' && pos + 1 < text.Length && text[pos + 1] == '(')
        {
            var end = text.IndexOf("))", pos + 2, StringComparison.Ordinal);
            if (end >= 0)
            {
                label = TrimQuotes(text[(pos + 2)..end]);
                shape = MermaidNodeShape.Circle;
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
                shape = MermaidNodeShape.Round;
                hasExplicitLabel = true;
                pos = end + 2;
            }
        }
        else if (text[pos] == '[' && pos + 1 < text.Length && text[pos + 1] == '(')
        {
            var end = text.IndexOf(")]", pos + 2, StringComparison.Ordinal);
            if (end >= 0)
            {
                label = TrimQuotes(text[(pos + 2)..end]);
                shape = MermaidNodeShape.Cylinder;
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
                shape = MermaidNodeShape.Rect;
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
                shape = MermaidNodeShape.Round;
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
                shape = MermaidNodeShape.Diamond;
                hasExplicitLabel = true;
                pos = end + 1;
            }
        }

        return true;
    }

    private static bool TryReadFlowArrow(string text, ref int pos, out string? label, out bool dashed, out bool thick)
    {
        label = null;
        dashed = false;
        thick = false;
        SkipSpaces(text, ref pos);
        if (pos >= text.Length) return false;

        var rem = text.AsSpan(pos);
        int arrowLen;

        if (rem.StartsWith("-.->", StringComparison.Ordinal))
        {
            arrowLen = 4;
            dashed = true;
        }
        else if (rem.StartsWith("==>", StringComparison.Ordinal))
        {
            arrowLen = 3;
            thick = true;
        }
        else if (rem.StartsWith("-->", StringComparison.Ordinal) || rem.StartsWith("---", StringComparison.Ordinal))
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
        MermaidNodeShape shape,
        bool hasExplicitLabel,
        List<MermaidNode> nodes,
        Dictionary<string, int> nodeIndex)
    {
        if (nodeIndex.TryGetValue(id, out var existingIdx))
        {
            if (hasExplicitLabel)
            {
                nodes[existingIdx] = new MermaidNode(id, label, shape);
            }
            return;
        }

        nodeIndex[id] = nodes.Count;
        nodes.Add(new MermaidNode(id, label, shape));
    }

    private static void SkipSpaces(string s, ref int pos)
    {
        while (pos < s.Length && (s[pos] == ' ' || s[pos] == '\t')) pos++;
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
/// Converts a parsed <see cref="MermaidDiagram"/> into native GPU <see cref="NodeVectorPathSpec"/> layers
/// (node shapes, edges, dashed lines, arrowheads, lifelines, pie wedges) and positioned text overlays.
/// </summary>
public static class MermaidVectorBuilder
{
    private const float NodeWidth = 112f;
    private const float NodeHeight = 40f;
    private const float HorizontalGap = 54f;
    private const float VerticalGap = 50f;
    private const float Padding = 24f;

    private static readonly uint[] PiePalette =
    [
        0xFF1677FFu, 0xFF52C41Au, 0xFFFAAD14u, 0xFF722ED1u, 0xFFEB2F96u, 0xFF13C2C2u, 0xFFFA541Cu, 0xFF2F54EBu
    ];

    /// <summary>Builds vector geometry and label overlays for <paramref name="diagram"/>.</summary>
    public static MermaidDiagramInfo Build(MermaidDiagram diagram, MarkdownTheme theme, float zoom = 1f)
    {
        ArgumentNullException.ThrowIfNull(diagram);
        ArgumentNullException.ThrowIfNull(theme);
        var clampedZoom = Math.Clamp(float.IsFinite(zoom) ? zoom : 1f, 0.25f, 3f);

        return diagram.Kind switch
        {
            MermaidDiagramKind.Pie => BuildPie(diagram, theme, clampedZoom),
            MermaidDiagramKind.Sequence => BuildSequence(diagram, theme, clampedZoom),
            _ => BuildFlowchart(diagram, theme, clampedZoom)
        };
    }

    private static MermaidDiagramInfo BuildFlowchart(MermaidDiagram diagram, MarkdownTheme theme, float zoom)
    {
        var nodes = diagram.Nodes;
        var edges = diagram.Edges;
        var count = nodes.Count;
        var kindName = diagram.Kind == MermaidDiagramKind.State ? "stateDiagram" : "flowchart";

        if (count == 0)
        {
            return new MermaidDiagramInfo(kindName, ImmutableArray<string>.Empty, 0, null, 220f * zoom, 90f * zoom)
            {
                ParsedDiagram = diagram,
                Labels = ImmutableArray<MermaidLabelOverlay>.Empty
            };
        }

        var idToIndex = new Dictionary<string, int>(count, StringComparer.Ordinal);
        var nodeIds = ImmutableArray.CreateBuilder<string>(count);
        for (var i = 0; i < count; i++)
        {
            idToIndex[nodes[i].Id] = i;
            nodeIds.Add(nodes[i].Id);
        }

        // Cycle-safe topological layering
        var layer = new int[count];
        for (var iter = 0; iter < count; iter++)
        {
            var changed = false;
            for (var e = 0; e < edges.Count; e++)
            {
                if (idToIndex.TryGetValue(edges[e].FromId, out var fi)
                    && idToIndex.TryGetValue(edges[e].ToId, out var ti)
                    && fi != ti
                    && layer[ti] <= layer[fi])
                {
                    layer[ti] = Math.Min(count - 1, layer[fi] + 1);
                    changed = true;
                }
            }
            if (!changed) break;
        }

        var maxLayer = 0;
        for (var i = 0; i < count; i++)
        {
            if (layer[i] > maxLayer) maxLayer = layer[i];
        }

        var buckets = new List<int>[maxLayer + 1];
        for (var l = 0; l <= maxLayer; l++) buckets[l] = new List<int>(2);
        for (var i = 0; i < count; i++) buckets[layer[i]].Add(i);

        var maxPerLayer = 1;
        for (var l = 0; l <= maxLayer; l++)
        {
            if (buckets[l].Count > maxPerLayer) maxPerLayer = buckets[l].Count;
        }

        var isHorizontal = diagram.Direction is MermaidDirection.LeftRight or MermaidDirection.RightLeft;
        var reverseAxis = diagram.Direction is MermaidDirection.RightLeft or MermaidDirection.BottomTop;

        var viewW = isHorizontal
            ? Padding * 2f + (maxLayer + 1) * NodeWidth + maxLayer * HorizontalGap
            : Padding * 2f + maxPerLayer * NodeWidth + Math.Max(0, maxPerLayer - 1) * HorizontalGap;

        var viewH = isHorizontal
            ? Padding * 2f + maxPerLayer * NodeHeight + Math.Max(0, maxPerLayer - 1) * VerticalGap
            : Padding * 2f + (maxLayer + 1) * NodeHeight + maxLayer * VerticalGap;

        var centers = new (float X, float Y)[count];
        var labels = new List<MermaidLabelOverlay>(count + edges.Count);

        for (var l = 0; l <= maxLayer; l++)
        {
            var bucket = buckets[l];
            var effectiveLayer = reverseAxis ? (maxLayer - l) : l;
            for (var slot = 0; slot < bucket.Count; slot++)
            {
                var idx = bucket[slot];
                float cx, cy;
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
                labels.Add(new MermaidLabelOverlay(nodes[idx].Label, cx * zoom, cy * zoom, IsEdgeLabel: false));
            }
        }

        var shapeBuilder = VectorPath.CreateBuilder(count * 8);
        var edgeBuilder = VectorPath.CreateBuilder(Math.Max(8, edges.Count * 4));
        var thickEdgeBuilder = VectorPath.CreateBuilder(4);
        var arrowBuilder = VectorPath.CreateBuilder(Math.Max(8, edges.Count * 4));

        for (var i = 0; i < count; i++)
        {
            AppendNodeShape(shapeBuilder, nodes[i].Shape, centers[i].X, centers[i].Y, NodeWidth, NodeHeight);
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
            if (dist < 1f) continue;

            var ux = dx / dist;
            var uy = dy / dist;
            var padStart = ComputeShapeEdgePadding(nodes[fi].Shape, ux, uy);
            var padEnd = ComputeShapeEdgePadding(nodes[ti].Shape, ux, uy) + 2f;

            var sx = x1 + ux * padStart;
            var sy = y1 + uy * padStart;
            var ex = x2 - ux * padEnd;
            var ey = y2 - uy * padEnd;

            var targetEdgeBuilder = edge.Thick ? thickEdgeBuilder : edgeBuilder;
            if (edge.Dashed)
            {
                AppendDashedLine(targetEdgeBuilder, sx, sy, ex, ey, 6f, 4f);
            }
            else
            {
                targetEdgeBuilder.MoveTo(sx, sy).LineTo(ex, ey);
            }

            AppendArrowHead(arrowBuilder, ex, ey, ux, uy, edge.Thick ? 8.5f : 7f);

            if (!string.IsNullOrEmpty(edge.Label))
            {
                labels.Add(new MermaidLabelOverlay(edge.Label!, ((sx + ex) * 0.5f) * zoom, ((sy + ey) * 0.5f) * zoom, IsEdgeLabel: true));
            }
        }

        var spec = ComposeLayers(shapeBuilder.Build(), edgeBuilder.Build(), thickEdgeBuilder.Build(), arrowBuilder.Build(), viewW, viewH, theme);
        return new MermaidDiagramInfo(kindName, nodeIds.ToImmutable(), edges.Count, spec, viewW * zoom, viewH * zoom)
        {
            ParsedDiagram = diagram,
            Labels = labels.ToImmutableArray()
        };
    }

    private static MermaidDiagramInfo BuildSequence(MermaidDiagram diagram, MarkdownTheme theme, float zoom)
    {
        var participants = diagram.Nodes;
        var messages = diagram.Edges;
        var pCount = participants.Count;

        if (pCount == 0)
        {
            return new MermaidDiagramInfo("sequenceDiagram", ImmutableArray<string>.Empty, 0, null, 220f * zoom, 90f * zoom)
            {
                ParsedDiagram = diagram,
                Labels = ImmutableArray<MermaidLabelOverlay>.Empty
            };
        }

        const float colWidth = 128f;
        const float headerHeight = 36f;
        const float rowHeight = 42f;
        var viewW = Padding * 2f + pCount * colWidth;
        var viewH = Padding * 2f + headerHeight + Math.Max(1, messages.Count) * rowHeight + 22f;

        var idToCol = new Dictionary<string, int>(pCount, StringComparer.Ordinal);
        var nodeIds = ImmutableArray.CreateBuilder<string>(pCount);
        var colCenters = new float[pCount];
        var labels = new List<MermaidLabelOverlay>(pCount + messages.Count);

        var shapeBuilder = VectorPath.CreateBuilder(pCount * 8);
        var edgeBuilder = VectorPath.CreateBuilder(pCount * 8 + messages.Count * 4);
        var arrowBuilder = VectorPath.CreateBuilder(Math.Max(4, messages.Count * 4));

        var boxTop = Padding;
        var lifelineTop = boxTop + headerHeight;
        var lifelineBottom = viewH - Padding;

        for (var i = 0; i < pCount; i++)
        {
            idToCol[participants[i].Id] = i;
            nodeIds.Add(participants[i].Id);
            var cx = Padding + i * colWidth + colWidth * 0.5f;
            colCenters[i] = cx;
            AppendRoundedRect(shapeBuilder, cx - 48f, boxTop, 96f, headerHeight, 6f);
            AppendDashedLine(edgeBuilder, cx, lifelineTop, cx, lifelineBottom, 5f, 4f);
            labels.Add(new MermaidLabelOverlay(participants[i].Label, cx * zoom, (boxTop + headerHeight * 0.5f) * zoom, IsEdgeLabel: false));
        }

        for (var m = 0; m < messages.Count; m++)
        {
            var msg = messages[m];
            if (!idToCol.TryGetValue(msg.FromId, out var fi) || !idToCol.TryGetValue(msg.ToId, out var ti)) continue;

            var y = lifelineTop + (m + 0.65f) * rowHeight;
            var sx = colCenters[fi];
            var ex = colCenters[ti];
            if (MathF.Abs(ex - sx) < 1f)
            {
                edgeBuilder.MoveTo(sx, y).LineTo(sx + 32f, y).LineTo(sx + 32f, y + 16f).LineTo(sx + 2f, y + 16f);
                AppendArrowHead(arrowBuilder, sx + 2f, y + 16f, -1f, 0f, 6f);
                if (!string.IsNullOrEmpty(msg.Label))
                {
                    labels.Add(new MermaidLabelOverlay(msg.Label!, (sx + 36f) * zoom, (y + 8f) * zoom, IsEdgeLabel: true));
                }
            }
            else
            {
                var dir = ex > sx ? 1f : -1f;
                var targetX = ex - dir * 3f;
                if (msg.Dashed)
                {
                    AppendDashedLine(edgeBuilder, sx, y, targetX, y, 6f, 4f);
                }
                else
                {
                    edgeBuilder.MoveTo(sx, y).LineTo(targetX, y);
                }
                AppendArrowHead(arrowBuilder, targetX, y, dir, 0f, 7f);
                if (!string.IsNullOrEmpty(msg.Label))
                {
                    labels.Add(new MermaidLabelOverlay(msg.Label!, ((sx + ex) * 0.5f) * zoom, (y - 10f) * zoom, IsEdgeLabel: true));
                }
            }
        }

        var spec = ComposeLayers(shapeBuilder.Build(), edgeBuilder.Build(), VectorPath.Empty, arrowBuilder.Build(), viewW, viewH, theme);
        return new MermaidDiagramInfo("sequenceDiagram", nodeIds.ToImmutable(), messages.Count, spec, viewW * zoom, viewH * zoom)
        {
            ParsedDiagram = diagram,
            Labels = labels.ToImmutableArray()
        };
    }

    private static MermaidDiagramInfo BuildPie(MermaidDiagram diagram, MarkdownTheme theme, float zoom)
    {
        var slices = diagram.PieSlices ?? ImmutableArray<MermaidPieSlice>.Empty;
        if (slices.Count == 0)
        {
            return new MermaidDiagramInfo("pie", ImmutableArray<string>.Empty, 0, null, 220f * zoom, 90f * zoom)
            {
                ParsedDiagram = diagram,
                Labels = ImmutableArray<MermaidLabelOverlay>.Empty
            };
        }

        var total = 0f;
        var ids = ImmutableArray.CreateBuilder<string>(slices.Count);
        for (var i = 0; i < slices.Count; i++)
        {
            total += slices[i].Value;
            ids.Add(slices[i].Label);
        }

        const float radius = 64f;
        const float cx = Padding + radius + 8f;
        const float cy = Padding + radius + 8f;
        const float viewW = Padding * 2f + radius * 2f + 168f;
        var viewH = MathF.Max(Padding * 2f + radius * 2f + 16f, Padding * 2f + slices.Count * 24f);

        var layers = new List<VectorPathLayer>(slices.Count);
        var labels = new List<MermaidLabelOverlay>(slices.Count);
        var startAngle = -MathF.PI * 0.5f;

        for (var i = 0; i < slices.Count; i++)
        {
            var fraction = total > 0f ? slices[i].Value / total : 0f;
            var sweep = fraction * MathF.PI * 2f;
            var wedge = BuildPieWedge(cx, cy, radius, startAngle, sweep);
            var color = PiePalette[i % PiePalette.Length];

            layers.Add(new VectorPathLayer(
                Path: wedge,
                ViewBoxWidth: viewW,
                ViewBoxHeight: viewH,
                FillRgba: color,
                UseCurrentColorForFill: false,
                StrokeRgba: theme.QuoteBackground.Packed,
                UseCurrentColorForStroke: false,
                StrokeWidth: 1.5f));

            var pct = MathF.Round(fraction * 100f, 1);
            var legendText = string.Create(CultureInfo.InvariantCulture, $"{slices[i].Label} ({pct:0.#}%)");
            labels.Add(new MermaidLabelOverlay(legendText, (cx + radius + 72f) * zoom, (Padding + 14f + i * 24f) * zoom, IsEdgeLabel: false));
            startAngle += sweep;
        }

        return new MermaidDiagramInfo("pie", ids.ToImmutable(), 0, new NodeVectorPathSpec(layers.ToArray()), viewW * zoom, viewH * zoom)
        {
            ParsedDiagram = diagram,
            Labels = labels.ToImmutableArray()
        };
    }

    private static VectorPath BuildPieWedge(float cx, float cy, float r, float startAngle, float sweepAngle)
    {
        var b = VectorPath.CreateBuilder(16);
        var steps = Math.Max(4, (int)MathF.Ceiling(MathF.Abs(sweepAngle) / (MathF.PI / 12f)));
        b.MoveTo(cx, cy);
        for (var i = 0; i <= steps; i++)
        {
            var a = startAngle + sweepAngle * (i / (float)steps);
            b.LineTo(cx + MathF.Cos(a) * r, cy + MathF.Sin(a) * r);
        }
        b.Close();
        return b.Build();
    }

    private static NodeVectorPathSpec ComposeLayers(
        VectorPath shapes,
        VectorPath edges,
        VectorPath thickEdges,
        VectorPath arrows,
        float viewW,
        float viewH,
        MarkdownTheme theme)
    {
        var layers = new List<VectorPathLayer>(4);
        var nodeFill = theme.IsDark ? new ColorRgba(33, 41, 54, 255).Packed : new ColorRgba(239, 246, 255, 255).Packed;
        var stroke = theme.LinkColor.Packed;
        var edgeStroke = theme.MutedForeground.Packed;

        if (shapes.VerbCount > 0)
        {
            layers.Add(new VectorPathLayer(
                Path: shapes,
                ViewBoxWidth: viewW,
                ViewBoxHeight: viewH,
                FillRgba: nodeFill,
                UseCurrentColorForFill: false,
                StrokeRgba: stroke,
                UseCurrentColorForStroke: false,
                StrokeWidth: 1.6f,
                StrokeCap: VectorStrokeCap.Round,
                StrokeJoin: VectorStrokeJoin.Round));
        }

        if (edges.VerbCount > 0)
        {
            layers.Add(new VectorPathLayer(
                Path: edges,
                ViewBoxWidth: viewW,
                ViewBoxHeight: viewH,
                FillRgba: 0u,
                UseCurrentColorForFill: false,
                StrokeRgba: edgeStroke,
                UseCurrentColorForStroke: false,
                StrokeWidth: 1.6f,
                StrokeCap: VectorStrokeCap.Round,
                StrokeJoin: VectorStrokeJoin.Round));
        }

        if (thickEdges.VerbCount > 0)
        {
            layers.Add(new VectorPathLayer(
                Path: thickEdges,
                ViewBoxWidth: viewW,
                ViewBoxHeight: viewH,
                FillRgba: 0u,
                UseCurrentColorForFill: false,
                StrokeRgba: stroke,
                UseCurrentColorForStroke: false,
                StrokeWidth: 2.8f,
                StrokeCap: VectorStrokeCap.Round,
                StrokeJoin: VectorStrokeJoin.Round));
        }

        if (arrows.VerbCount > 0)
        {
            layers.Add(new VectorPathLayer(
                Path: arrows,
                ViewBoxWidth: viewW,
                ViewBoxHeight: viewH,
                FillRgba: edgeStroke,
                UseCurrentColorForFill: false));
        }

        return new NodeVectorPathSpec(layers.ToArray());
    }

    private static float ComputeShapeEdgePadding(MermaidNodeShape shape, float ux, float uy)
    {
        var halfW = NodeWidth * 0.5f;
        var halfH = NodeHeight * 0.5f;
        return shape switch
        {
            MermaidNodeShape.Circle => MathF.Min(NodeWidth, NodeHeight) * 0.52f,
            MermaidNodeShape.Diamond => 1f / MathF.Max(0.001f, (MathF.Abs(ux) / halfW) + (MathF.Abs(uy) / halfH)),
            _ => MathF.Abs(ux) > MathF.Abs(uy) ? halfW : halfH
        };
    }

    private static void AppendNodeShape(VectorPathBuilder builder, MermaidNodeShape shape, float cx, float cy, float width, float height)
    {
        var left = cx - width * 0.5f;
        var top = cy - height * 0.5f;
        switch (shape)
        {
            case MermaidNodeShape.Diamond:
                builder.MoveTo(cx, top)
                    .LineTo(left + width, cy)
                    .LineTo(cx, top + height)
                    .LineTo(left, cy)
                    .Close();
                break;

            case MermaidNodeShape.Circle:
                var r = MathF.Min(width, height) * 0.52f;
                var k = r * 0.55228475f;
                builder.MoveTo(cx, cy - r)
                    .CubicTo(cx + k, cy - r, cx + r, cy - k, cx + r, cy)
                    .CubicTo(cx + r, cy + k, cx + k, cy + r, cx, cy + r)
                    .CubicTo(cx - k, cy + r, cx - r, cy + k, cx - r, cy)
                    .CubicTo(cx - r, cy - k, cx - k, cy - r, cx, cy - r)
                    .Close();
                break;

            case MermaidNodeShape.Cylinder:
                AppendRoundedRect(builder, left, top, width, height, 10f);
                builder.MoveTo(left + 4f, top + 8f).QuadTo(cx, top + 14f, left + width - 4f, top + 8f);
                break;

            case MermaidNodeShape.Round:
                AppendRoundedRect(builder, left, top, width, height, MathF.Min(18f, height * 0.48f));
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

    private static void AppendDashedLine(VectorPathBuilder builder, float x1, float y1, float x2, float y2, float dashLen, float gapLen)
    {
        var dx = x2 - x1;
        var dy = y2 - y1;
        var total = MathF.Sqrt(dx * dx + dy * dy);
        if (total < 0.5f) return;

        var ux = dx / total;
        var uy = dy / total;
        var step = dashLen + gapLen;
        for (var d = 0f; d < total; d += step)
        {
            var segEnd = MathF.Min(total, d + dashLen);
            builder.MoveTo(x1 + ux * d, y1 + uy * d).LineTo(x1 + ux * segEnd, y1 + uy * segEnd);
        }
    }

    private static void AppendArrowHead(VectorPathBuilder builder, float tipX, float tipY, float ux, float uy, float size)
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
/// Production-grade Mermaid diagram block node (<c>```mermaid</c>) supporting native GPU vector rendering
/// for <c>flowchart</c>/<c>graph</c>, <c>sequenceDiagram</c>, <c>stateDiagram</c>, and <c>pie</c> charts,
/// complete with positioned text overlays, Diagram/Code toggle, zoom controls, and clipboard copy.
/// </summary>
public sealed class MermaidBlockNode : BlockNode<MarkdownMermaidBlock>
{
    private readonly MarkdownTextBlock _sourceBlock;
    private string _code = string.Empty;
    private string? _lastRenderedCode;
    private float _zoom = 1f;
    private MermaidViewMode _viewMode = MermaidViewMode.Diagram;
    private MarkdownTheme _lastTheme = MarkdownTheme.Light;
    private MarkdownNodeUpdateContext? _lastContext;

    private NodeId _headerBarNode = NodeId.None;
    private NodeId _headerTitleNode = NodeId.None;
    private NodeId _toggleBtnNode = NodeId.None;
    private NodeId _toggleBtnTextNode = NodeId.None;
    private NodeId _zoomOutBtnNode = NodeId.None;
    private NodeId _zoomInBtnNode = NodeId.None;
    private NodeId _copyBtnNode = NodeId.None;
    private NodeId _copyBtnTextNode = NodeId.None;
    private NodeId _stageNode = NodeId.None;
    private NodeId _canvasNode = NodeId.None;
    private NodeId _labelLayerNode = NodeId.None;
    private NodeId _sourceWrapNode = NodeId.None;

    /// <summary>Creates a new <see cref="MermaidBlockNode"/>.</summary>
    public MermaidBlockNode()
        : base(new MarkdownVisualControl(ElementTag.Div, "MermaidBlock"))
    {
        Control.Classes.Add("md-mermaid");
        _sourceBlock = new MarkdownTextBlock("MermaidSource");
        _sourceBlock.Classes.Add("md-mermaid-source");
    }

    /// <summary>Raw Mermaid DSL source text.</summary>
    public string Code => _code;

    /// <summary>Parsed diagram metadata, native GPU vector spec, and positioned text overlays.</summary>
    public MermaidDiagramInfo? Diagram { get; private set; }

    /// <summary>Active display mode (<see cref="MermaidViewMode.Diagram"/> or <see cref="MermaidViewMode.Code"/>).</summary>
    public MermaidViewMode ViewMode
    {
        get => _viewMode;
        set
        {
            if (_viewMode == value) return;
            _viewMode = value;
            if (_lastContext is not null) SyncArena(_lastContext);
        }
    }

    /// <summary>Diagram zoom multiplier clamped to <c>[0.25, 3.0]</c>.</summary>
    public float Zoom
    {
        get => _zoom;
        set
        {
            var clamped = Math.Clamp(float.IsFinite(value) ? value : 1f, 0.25f, 3f);
            if (MathF.Abs(_zoom - clamped) < 0.0001f) return;
            _zoom = clamped;
            RebuildDiagram(_lastTheme);
            if (_lastContext is not null) SyncArena(_lastContext);
        }
    }

    /// <summary>True immediately after a successful copy operation.</summary>
    public bool IsCopied { get; private set; }

    /// <summary>Optional clipboard implementation.</summary>
    public IClipboard? Clipboard { get; set; }

    /// <summary>Optional copy command.</summary>
    public ICommand? CopyCommand { get; set; }

    /// <summary>Raised before copying Mermaid source to the clipboard.</summary>
    public event EventHandler<CodeBlockCopyEventArgs>? CopyingToClipboard;

    /// <summary>Toggles between <see cref="MermaidViewMode.Diagram"/> and <see cref="MermaidViewMode.Code"/>.</summary>
    public void ToggleViewMode() => ViewMode = _viewMode == MermaidViewMode.Diagram ? MermaidViewMode.Code : MermaidViewMode.Diagram;

    /// <summary>Increases <see cref="Zoom"/> by <paramref name="step"/>.</summary>
    public void ZoomIn(float step = 0.25f) => Zoom = _zoom + MathF.Abs(step);

    /// <summary>Decreases <see cref="Zoom"/> by <paramref name="step"/>.</summary>
    public void ZoomOut(float step = 0.25f) => Zoom = _zoom - MathF.Abs(step);

    /// <summary>Copies the raw Mermaid DSL source to the clipboard.</summary>
    public bool Copy(IClipboard? clipboardOverride = null)
    {
        var args = new CodeBlockCopyEventArgs(_code, "mermaid");
        CopyingToClipboard?.Invoke(this, args);
        if (args.Handled)
        {
            IsCopied = true;
            return true;
        }
        if (CopyCommand is not null && CopyCommand.CanExecute(args))
        {
            CopyCommand.Execute(args);
            IsCopied = true;
            return true;
        }
        var target = clipboardOverride ?? Clipboard;
        if (target is not null && target.SetText(_code))
        {
            IsCopied = true;
            return true;
        }
        return false;
    }

    /// <inheritdoc />
    public override IEnumerable<MarkdownTextBlock> EnumerateTextBlocks()
    {
        if (!Control.IsVisible) yield break;
        yield return _sourceBlock;
    }

    /// <inheritdoc />
    protected override NodeUpdateResult UpdateCore(MarkdownMermaidBlock syntax, MarkdownNodeUpdateContext context)
    {
        _lastContext = context;
        _lastTheme = context.Theme;
        Clipboard = context.Renderer.Clipboard;
        CopyCommand = context.Renderer.CodeBlockCopyCommand;
        context.Renderer.WireMermaidBlockEvents(this);

        if (string.Equals(_lastRenderedCode, syntax.Code, StringComparison.Ordinal) && !context.ForceVisualSync)
        {
            return NodeUpdateResult.Unchanged;
        }

        _code = syntax.Code;
        _lastRenderedCode = syntax.Code;
        _sourceBlock.HighlightStyles = context.HighlightStyles;
        _sourceBlock.SetPlainText(syntax.Code, syntax.Span);
        RebuildDiagram(context.Theme);
        SyncArena(context);
        return NodeUpdateResult.Applied;
    }

    /// <inheritdoc />
    protected override void SyncArenaCore(MarkdownNodeUpdateContext context)
    {
        var arena = context.Arena;
        if (arena is null || Control.NodeId.IsNone || !arena.IsAlive(Control.NodeId))
        {
            return;
        }

        ref var rootLayout = ref arena.GetLayoutSpec(Control.NodeId);
        rootLayout.IsFlexRow = false;
        rootLayout.Gap = 8f;
        rootLayout.Padding = EdgeInsets.All(10f);
        rootLayout.Border = EdgeInsets.All(1f);

        ref var rootVisual = ref arena.GetVisualStyle(Control.NodeId);
        rootVisual.BackgroundRgba = context.Theme.QuoteBackground.Packed;
        rootVisual.BorderColorRgba = context.Theme.TableBorderColor.Packed;
        rootVisual.BorderRadius = 8f;

        EnsureChrome(arena);

        var titleText = Diagram?.ParsedDiagram?.Title is { Length: > 0 } t
            ? $"mermaid · {Diagram.Kind} · {t}"
            : Diagram is not null
                ? $"mermaid · {Diagram.Kind} ({Diagram.NodeIds.Count})"
                : "mermaid";
        arena.SetText(_headerTitleNode, titleText);
        ref var titleVisual = ref arena.GetVisualStyle(_headerTitleNode);
        titleVisual.FontSize = 12f;
        titleVisual.TextColorRgba = context.Theme.MutedForeground.Packed;

        arena.SetText(_toggleBtnTextNode, _viewMode == MermaidViewMode.Diagram ? "Code" : "Diagram");
        arena.SetText(_copyBtnTextNode, IsCopied ? "Copied" : "Copy");

        StyleActionButton(arena, _toggleBtnNode, _toggleBtnTextNode, context.Theme);
        StyleActionButton(arena, _zoomOutBtnNode, NodeId.None, context.Theme);
        StyleActionButton(arena, _zoomInBtnNode, NodeId.None, context.Theme);
        StyleActionButton(arena, _copyBtnNode, _copyBtnTextNode, context.Theme);

        // Toggle visibility between Diagram canvas and raw source code view
        if (_viewMode == MermaidViewMode.Code)
        {
            DestroyChildren(arena, _labelLayerNode);
            VectorPathTable.TryGetFor(arena)?.Clear(arena, _canvasNode);
            ref var stageLayout = ref arena.GetLayoutSpec(_stageNode);
            stageLayout.HasExplicitWidth = true;
            stageLayout.HasExplicitHeight = true;
            stageLayout.Width = 0f;
            stageLayout.Height = 0f;

            ref var srcLayout = ref arena.GetLayoutSpec(_sourceWrapNode);
            srcLayout.HasExplicitHeight = false;
            srcLayout.Padding = EdgeInsets.All(8f);
            _sourceBlock.SyncToArena(arena, context.Pipeline, context.Theme);
        }
        else
        {
            ref var srcLayout = ref arena.GetLayoutSpec(_sourceWrapNode);
            srcLayout.HasExplicitHeight = true;
            srcLayout.Height = 0f;
            srcLayout.Padding = EdgeInsets.Zero;
            arena.SetText(_sourceBlock.NodeId, string.Empty);

            if (Diagram is { } info)
            {
                ref var stageLayout = ref arena.GetLayoutSpec(_stageNode);
                stageLayout.HasExplicitWidth = true;
                stageLayout.HasExplicitHeight = true;
                stageLayout.Width = info.DiagramWidth;
                stageLayout.Height = info.DiagramHeight;
                LayoutStyleTable.Edit(arena, _stageNode).Position = PositionType.Relative;

                ref var canvasLayout = ref arena.GetLayoutSpec(_canvasNode);
                canvasLayout.HasExplicitWidth = true;
                canvasLayout.HasExplicitHeight = true;
                canvasLayout.Width = info.DiagramWidth;
                canvasLayout.Height = info.DiagramHeight;

                if (info.VectorSpec is not null)
                {
                    VectorPathTable.For(arena).Set(arena, _canvasNode, info.VectorSpec);
                }

                SyncLabelOverlays(arena, info, context.Theme);
            }
        }
    }

    private void RebuildDiagram(MarkdownTheme theme)
    {
        var parsed = MermaidParser.Parse(_code);
        Diagram = MermaidVectorBuilder.Build(parsed, theme, _zoom);
    }

    private void EnsureChrome(NodeArena arena)
    {
        if (!_headerBarNode.IsNone && arena.IsAlive(_headerBarNode)) return;

        _headerBarNode = arena.CreateNode(ElementTag.Div, "MermaidHeader");
        arena.AppendChild(Control.NodeId, _headerBarNode);
        ref var hdrLayout = ref arena.GetLayoutSpec(_headerBarNode);
        hdrLayout.IsFlexRow = true;
        hdrLayout.JustifyContent = 3; // SpaceBetween
        hdrLayout.AlignItems = 2; // Center

        _headerTitleNode = arena.CreateNode(ElementTag.Text, "MermaidTitle");
        arena.AppendChild(_headerBarNode, _headerTitleNode);

        var actionsNode = arena.CreateNode(ElementTag.Div, "MermaidActions");
        arena.AppendChild(_headerBarNode, actionsNode);
        ref var actLayout = ref arena.GetLayoutSpec(actionsNode);
        actLayout.IsFlexRow = true;
        actLayout.Gap = 6f;

        _toggleBtnNode = arena.CreateNode(ElementTag.Button, "MermaidToggleBtn");
        arena.AppendChild(actionsNode, _toggleBtnNode);
        _toggleBtnTextNode = arena.CreateNode(ElementTag.Text, "MermaidToggleLabel");
        arena.AppendChild(_toggleBtnNode, _toggleBtnTextNode);
        arena.BindEvent(_toggleBtnNode, EventKind.Click, ToggleViewMode);

        _zoomOutBtnNode = arena.CreateNode(ElementTag.Button, "MermaidZoomOutBtn");
        arena.AppendChild(actionsNode, _zoomOutBtnNode);
        var zoomOutText = arena.CreateNode(ElementTag.Text, "MermaidZoomOutLabel");
        arena.SetText(zoomOutText, "-");
        arena.AppendChild(_zoomOutBtnNode, zoomOutText);
        arena.BindEvent(_zoomOutBtnNode, EventKind.Click, () => ZoomOut());

        _zoomInBtnNode = arena.CreateNode(ElementTag.Button, "MermaidZoomInBtn");
        arena.AppendChild(actionsNode, _zoomInBtnNode);
        var zoomInText = arena.CreateNode(ElementTag.Text, "MermaidZoomInLabel");
        arena.SetText(zoomInText, "+");
        arena.AppendChild(_zoomInBtnNode, zoomInText);
        arena.BindEvent(_zoomInBtnNode, EventKind.Click, () => ZoomIn());

        _copyBtnNode = arena.CreateNode(ElementTag.Button, "MermaidCopyBtn");
        arena.AppendChild(actionsNode, _copyBtnNode);
        _copyBtnTextNode = arena.CreateNode(ElementTag.Text, "MermaidCopyLabel");
        arena.AppendChild(_copyBtnNode, _copyBtnTextNode);
        arena.BindEvent(_copyBtnNode, EventKind.Click, () =>
        {
            _ = Copy();
            if (arena.IsAlive(_copyBtnTextNode))
            {
                arena.SetText(_copyBtnTextNode, IsCopied ? "Copied" : "Copy");
            }
        });

        _stageNode = arena.CreateNode(ElementTag.Div, "MermaidStage");
        arena.AppendChild(Control.NodeId, _stageNode);
        LayoutStyleTable.Edit(arena, _stageNode).Position = PositionType.Relative;

        _canvasNode = arena.CreateNode(ElementTag.Path, "MermaidCanvas");
        arena.AppendChild(_stageNode, _canvasNode);

        _labelLayerNode = arena.CreateNode(ElementTag.Div, "MermaidLabelLayer");
        arena.SetBoundaries(_labelLayerNode, NodeBoundaryFlags.IgnoreHitTest);
        arena.AppendChild(_stageNode, _labelLayerNode);
        ref var labelLayerExt = ref LayoutStyleTable.Edit(arena, _labelLayerNode);
        labelLayerExt.Position = PositionType.Absolute;
        labelLayerExt.SetInset(LayoutLength.Px(0f));

        _sourceWrapNode = arena.CreateNode(ElementTag.Div, "MermaidSourceWrap");
        arena.AppendChild(Control.NodeId, _sourceWrapNode);
        var srcTextNode = arena.CreateNode(ElementTag.Text, "MermaidSourceText");
        arena.AppendChild(_sourceWrapNode, srcTextNode);
        _sourceBlock.AttachNode(arena, srcTextNode);
    }

    private void SyncLabelOverlays(NodeArena arena, MermaidDiagramInfo info, MarkdownTheme theme)
    {
        DestroyChildren(arena, _labelLayerNode);
        for (var i = 0; i < info.Labels.Count; i++)
        {
            var overlay = info.Labels[i];
            if (string.IsNullOrEmpty(overlay.Text)) continue;

            var labelNode = arena.CreateNode(ElementTag.Text, "MermaidLabel");
            arena.SetBoundaries(labelNode, NodeBoundaryFlags.IgnoreHitTest);
            arena.SetText(labelNode, overlay.Text);
            arena.AppendChild(_labelLayerNode, labelNode);

            var fontSize = overlay.IsEdgeLabel ? 11f * _zoom : 12f * _zoom;
            var estWidth = MathF.Max(20f, overlay.Text.Length * fontSize * 0.58f);
            ref var visual = ref arena.GetVisualStyle(labelNode);
            visual.FontSize = Math.Clamp(fontSize, 9f, 24f);
            visual.TextColorRgba = (overlay.IsEdgeLabel ? theme.MutedForeground : theme.Foreground).Packed;

            ref var ext = ref LayoutStyleTable.Edit(arena, labelNode);
            ext.Position = PositionType.Absolute;
            ext.InsetLeft = LayoutLength.Px(MathF.Max(0f, overlay.X - estWidth * 0.5f));
            ext.InsetTop = LayoutLength.Px(MathF.Max(0f, overlay.Y - fontSize * 0.65f));
        }
    }

    private static void StyleActionButton(NodeArena arena, NodeId btnNode, NodeId textNode, MarkdownTheme theme)
    {
        if (btnNode.IsNone || !arena.IsAlive(btnNode)) return;
        ref var layout = ref arena.GetLayoutSpec(btnNode);
        layout.Padding = EdgeInsets.Symmetric(2f, 8f);
        ref var visual = ref arena.GetVisualStyle(btnNode);
        visual.BackgroundRgba = theme.TableBorderColor.Packed;
        visual.BorderRadius = 4f;

        if (!textNode.IsNone && arena.IsAlive(textNode))
        {
            ref var tVisual = ref arena.GetVisualStyle(textNode);
            tVisual.FontSize = 11f;
            tVisual.TextColorRgba = theme.Foreground.Packed;
        }
    }

    private static void DestroyChildren(NodeArena arena, NodeId parent)
    {
        if (parent.IsNone || !arena.IsAlive(parent)) return;
        var child = arena.GetTopology(parent).FirstChild;
        while (!child.IsNone)
        {
            var next = arena.GetTopology(child).NextSibling;
            arena.DestroySubtree(child);
            child = next;
        }
    }
}
