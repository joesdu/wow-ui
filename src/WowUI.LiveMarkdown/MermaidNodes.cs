using System.Collections.Immutable;
using System.Globalization;
using System.Text;
using System.Windows.Input;
using WowUI.Core;
using WowUI.Layout;
using WowUI.Platform.Abstractions;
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
    Pie = 4,
    /// <summary>Class relationship diagram (<c>classDiagram</c>).</summary>
    Class = 5,
    /// <summary>Entity-relationship diagram (<c>erDiagram</c>).</summary>
    Er = 6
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
    /// <summary>Rectangle (<c>A[Label]</c> or <c>A[[Subroutine]]</c>).</summary>
    Rect = 0,
    /// <summary>Rounded / stadium box (<c>A(Label)</c> or <c>A([Label])</c>).</summary>
    Round = 1,
    /// <summary>Decision diamond / hexagon (<c>A{Label}</c> or <c>A{{Label}}</c>).</summary>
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
public sealed record MermaidNode(string Id, string Label, MermaidNodeShape Shape = MermaidNodeShape.Rect)
{
    /// <summary>Optional class members or entity attributes rendered below the node label.</summary>
    public IReadOnlyList<string> Details { get; init; } = ImmutableArray<string>.Empty;

    /// <summary>Optional fill/stroke override from Mermaid flowchart directives.</summary>
    public MermaidNodeStyle? Style { get; init; }
}

/// <summary>Optional Mermaid style overrides parsed from <c>style</c> and <c>classDef</c> directives.</summary>
public sealed record MermaidNodeStyle(
    uint? FillRgba = null,
    uint? StrokeRgba = null,
    float? StrokeWidth = null)
{
    /// <summary>True when at least one paint override is present.</summary>
    public bool HasOverrides => FillRgba.HasValue || StrokeRgba.HasValue || StrokeWidth.HasValue;
}

/// <summary>Optional Mermaid edge paint overrides parsed from <c>linkStyle</c> directives.</summary>
public sealed record MermaidEdgeStyle(uint? StrokeRgba = null, float? StrokeWidth = null);

/// <summary>Parsed directed edge or sequence message inside a <see cref="MermaidDiagram"/>.</summary>
public sealed record MermaidEdge(
    string FromId,
    string ToId,
    string? Label = null,
    bool Dashed = false,
    bool Thick = false)
{
    /// <summary>Optional paint override from a flowchart <c>linkStyle</c> directive.</summary>
    public MermaidEdgeStyle? Style { get; init; }
}

/// <summary>Parsed flowchart subgraph and the node IDs it encloses.</summary>
public sealed record MermaidSubgraph(string Id, string Label, IReadOnlyList<string> NodeIds);

/// <summary>Parsed slice inside a Mermaid <c>pie</c> chart.</summary>
public sealed record MermaidPieSlice(string Label, float Value);

/// <summary>Structured Mermaid diagram AST produced by <see cref="MermaidParser.Parse"/>.</summary>
public sealed record MermaidDiagram(
    MermaidDiagramKind Kind,
    MermaidDirection Direction,
    IReadOnlyList<MermaidNode> Nodes,
    IReadOnlyList<MermaidEdge> Edges,
    string? Title = null,
    IReadOnlyList<MermaidPieSlice>? PieSlices = null)
{
    /// <summary>Flowchart subgraph groups parsed from <c>subgraph</c>/<c>end</c>.</summary>
    public IReadOnlyList<MermaidSubgraph> Subgraphs { get; init; } = ImmutableArray<MermaidSubgraph>.Empty;
}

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
/// Pure C#, zero-reflection Mermaid DSL parser supporting <c>flowchart</c>/<c>graph</c> (TD/TB/LR/RL/BT, nested subgraphs, <c>&amp;</c> chains),
/// <c>sequenceDiagram</c>, <c>stateDiagram</c>/<c>stateDiagram-v2</c>, <c>classDiagram</c>, <c>erDiagram</c>,
/// and <c>pie</c> charts.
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

        var normalized = content.Contains('\r')
            ? content.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n')
            : content;
        var lines = normalized.Split('\n');
        var kind = MermaidDiagramKind.Unknown;
        var direction = MermaidDirection.TopDown;
        string? title = null;
        var nodes = new List<MermaidNode>(8);
        var nodeIndex = new Dictionary<string, int>(StringComparer.Ordinal);
        var edges = new List<MermaidEdge>(8);
        var pieSlices = new List<MermaidPieSlice>(4);
        var directNodeStyles = new Dictionary<string, MermaidNodeStyle>(StringComparer.Ordinal);
        var classDefinitions = new Dictionary<string, MermaidNodeStyle>(StringComparer.Ordinal);
        var nodeClasses = new Dictionary<string, string>(StringComparer.Ordinal);
        var edgeStyles = new Dictionary<int, MermaidEdgeStyle>();
        var subgraphIds = new List<string>(2);
        var subgraphLabels = new List<string>(2);
        var subgraphNodes = new List<List<string>>(2);
        var activeSubgraphStack = new Stack<int>();
        string? activeStructuredNodeId = null;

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
                if (raw.Equals("classDiagram", StringComparison.OrdinalIgnoreCase)
                    || raw.StartsWith("classDiagram ", StringComparison.OrdinalIgnoreCase))
                {
                    kind = MermaidDiagramKind.Class;
                    continue;
                }
                if (raw.Equals("erDiagram", StringComparison.OrdinalIgnoreCase)
                    || raw.StartsWith("erDiagram ", StringComparison.OrdinalIgnoreCase))
                {
                    kind = MermaidDiagramKind.Er;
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
                case MermaidDiagramKind.Class:
                    ParseClassLine(raw, ref direction, ref activeStructuredNodeId, nodes, nodeIndex, edges);
                    break;
                case MermaidDiagramKind.Er:
                    ParseErLine(raw, ref direction, ref activeStructuredNodeId, nodes, nodeIndex, edges);
                    break;
                default:
                    if (TryParseFlowchartDirective(
                        raw,
                        ref direction,
                        activeSubgraphStack,
                        subgraphIds,
                        subgraphLabels,
                        subgraphNodes,
                        directNodeStyles,
                        classDefinitions,
                        nodeClasses,
                        edgeStyles))
                    {
                        break;
                    }

                    var discovered = ParseFlowchartLine(raw, nodes, nodeIndex, edges);
                    if (activeSubgraphStack.Count > 0 && discovered.Count > 0)
                    {
                        foreach (var sgIdx in activeSubgraphStack)
                        {
                            var sgList = subgraphNodes[sgIdx];
                            for (var d = 0; d < discovered.Count; d++)
                            {
                                if (!ContainsOrdinal(sgList, discovered[d])) sgList.Add(discovered[d]);
                            }
                        }
                    }
                    break;
            }
        }

        ApplyFlowchartDirectives(nodes, nodeIndex, directNodeStyles, classDefinitions, nodeClasses);
        for (var edgeIndex = 0; edgeIndex < edges.Count; edgeIndex++)
        {
            if (edgeStyles.TryGetValue(edgeIndex, out var edgeStyle))
            {
                edges[edgeIndex] = edges[edgeIndex] with { Style = edgeStyle };
            }
        }

        var parsedSubgraphs = ImmutableArray.CreateBuilder<MermaidSubgraph>(subgraphIds.Count);
        for (var subgraphIndex = 0; subgraphIndex < subgraphIds.Count; subgraphIndex++)
        {
            parsedSubgraphs.Add(new MermaidSubgraph(
                subgraphIds[subgraphIndex],
                subgraphLabels[subgraphIndex],
                subgraphNodes[subgraphIndex].ToImmutableArray()));
        }

        return new MermaidDiagram(
            kind,
            direction,
            nodes.ToImmutableArray(),
            edges.ToImmutableArray(),
            title,
            pieSlices.Count > 0 ? pieSlices.ToImmutableArray() : ImmutableArray<MermaidPieSlice>.Empty)
        {
            Subgraphs = parsedSubgraphs.MoveToImmutable()
        };
    }

    private static bool TryParseFlowchartDirective(
        string line,
        ref MermaidDirection direction,
        Stack<int> activeSubgraphStack,
        List<string> subgraphIds,
        List<string> subgraphLabels,
        List<List<string>> subgraphNodes,
        Dictionary<string, MermaidNodeStyle> directNodeStyles,
        Dictionary<string, MermaidNodeStyle> classDefinitions,
        Dictionary<string, string> nodeClasses,
        Dictionary<int, MermaidEdgeStyle> edgeStyles)
    {
        if (line.StartsWith("direction ", StringComparison.OrdinalIgnoreCase))
        {
            direction = ParseFlowDirection(line);
            return true;
        }

        if (line.Equals("subgraph", StringComparison.OrdinalIgnoreCase)
            || line.StartsWith("subgraph ", StringComparison.OrdinalIgnoreCase))
        {
            var rest = line.Length > 8 ? line[8..].Trim() : string.Empty;
            var id = rest;
            var label = rest;
            var bracket = rest.IndexOf('[');
            if (bracket >= 0)
            {
                var close = rest.LastIndexOf(']');
                id = rest[..bracket].Trim();
                label = close > bracket ? TrimQuotes(rest[(bracket + 1)..close]) : id;
            }
            else
            {
                var space = rest.IndexOf(' ');
                if (space > 0)
                {
                    id = rest[..space].Trim();
                    label = TrimQuotes(rest[(space + 1)..]);
                }
                else
                {
                    id = TrimQuotes(rest);
                    label = id;
                }
            }
            if (id.Length == 0) id = $"subgraph-{subgraphIds.Count + 1}";
            if (label.Length == 0) label = id;
            var newIndex = subgraphIds.Count;
            subgraphIds.Add(id);
            subgraphLabels.Add(label);
            subgraphNodes.Add(new List<string>(4));
            activeSubgraphStack.Push(newIndex);
            return true;
        }

        if (line.Equals("end", StringComparison.OrdinalIgnoreCase))
        {
            if (activeSubgraphStack.Count > 0) activeSubgraphStack.Pop();
            return true;
        }

        if (line.StartsWith("style ", StringComparison.OrdinalIgnoreCase))
        {
            var rest = line[6..].Trim();
            var separator = rest.IndexOf(' ');
            if (separator > 0)
            {
                directNodeStyles[rest[..separator].Trim()] = ParseMermaidNodeStyle(rest[(separator + 1)..]);
            }
            return true;
        }

        if (line.StartsWith("classDef ", StringComparison.OrdinalIgnoreCase))
        {
            var rest = line[9..].Trim();
            var separator = rest.IndexOf(' ');
            if (separator > 0)
            {
                classDefinitions[rest[..separator].Trim()] = ParseMermaidNodeStyle(rest[(separator + 1)..]);
            }
            return true;
        }

        if (line.StartsWith("class ", StringComparison.OrdinalIgnoreCase))
        {
            var parts = line[6..].Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length >= 2)
            {
                var className = parts[^1];
                var ids = parts[0].Split(',', StringSplitOptions.RemoveEmptyEntries);
                for (var i = 0; i < ids.Length; i++)
                {
                    nodeClasses[ids[i].Trim()] = className;
                }
            }
            return true;
        }

        if (line.StartsWith("linkStyle ", StringComparison.OrdinalIgnoreCase))
        {
            var rest = line[10..].Trim();
            var separator = rest.IndexOf(' ');
            if (separator > 0)
            {
                var style = ParseMermaidEdgeStyle(rest[(separator + 1)..]);
                var indexes = rest[..separator].Split(',', StringSplitOptions.RemoveEmptyEntries);
                for (var i = 0; i < indexes.Length; i++)
                {
                    if (int.TryParse(indexes[i], NumberStyles.Integer, CultureInfo.InvariantCulture, out var index) && index >= 0)
                    {
                        edgeStyles[index] = style;
                    }
                }
            }
            return true;
        }

        return false;
    }

    private static bool ContainsOrdinal(List<string> values, string value)
    {
        for (var i = 0; i < values.Count; i++)
        {
            if (string.Equals(values[i], value, StringComparison.Ordinal)) return true;
        }
        return false;
    }

    private static void ApplyFlowchartDirectives(
        List<MermaidNode> nodes,
        Dictionary<string, int> nodeIndex,
        Dictionary<string, MermaidNodeStyle> directNodeStyles,
        Dictionary<string, MermaidNodeStyle> classDefinitions,
        Dictionary<string, string> nodeClasses)
    {
        for (var i = 0; i < nodes.Count; i++)
        {
            var node = nodes[i];
            MermaidNodeStyle? style = null;
            if (nodeClasses.TryGetValue(node.Id, out var className)
                && classDefinitions.TryGetValue(className, out var classStyle))
            {
                style = classStyle;
            }
            if (directNodeStyles.TryGetValue(node.Id, out var directStyle))
            {
                style = MergeNodeStyles(style, directStyle);
            }
            if (style is { HasOverrides: true }) nodes[i] = node with { Style = style };
        }

        _ = nodeIndex;
    }

    private static MermaidNodeStyle MergeNodeStyles(MermaidNodeStyle? baseline, MermaidNodeStyle overrideStyle)
        => new(
            overrideStyle.FillRgba ?? baseline?.FillRgba,
            overrideStyle.StrokeRgba ?? baseline?.StrokeRgba,
            overrideStyle.StrokeWidth ?? baseline?.StrokeWidth);

    private static MermaidNodeStyle ParseMermaidNodeStyle(string value)
    {
        uint? fill = null;
        uint? stroke = null;
        float? strokeWidth = null;
        var declarations = value.Split(',', StringSplitOptions.RemoveEmptyEntries);
        for (var i = 0; i < declarations.Length; i++)
        {
            var pair = declarations[i].Split(':', 2, StringSplitOptions.TrimEntries);
            if (pair.Length != 2) continue;
            var key = pair[0].ToLowerInvariant();
            var raw = pair[1].Trim();
            if (key == "fill" && TryParseMermaidColor(raw, out var fillValue)) fill = fillValue;
            else if (key == "stroke" && TryParseMermaidColor(raw, out var strokeValue)) stroke = strokeValue;
            else if (key == "stroke-width")
            {
                var numeric = raw.EndsWith("px", StringComparison.OrdinalIgnoreCase) ? raw[..^2] : raw;
                if (float.TryParse(numeric, NumberStyles.Float, CultureInfo.InvariantCulture, out var width) && float.IsFinite(width))
                {
                    strokeWidth = MathF.Max(0.1f, width);
                }
            }
        }
        return new MermaidNodeStyle(fill, stroke, strokeWidth);
    }

    private static MermaidEdgeStyle ParseMermaidEdgeStyle(string value)
    {
        var style = ParseMermaidNodeStyle(value);
        return new MermaidEdgeStyle(style.StrokeRgba, style.StrokeWidth);
    }

    private static bool TryParseMermaidColor(string value, out uint color)
    {
        color = 0u;
        var raw = value.Trim();
        if (raw.StartsWith('#'))
        {
            raw = raw[1..];
            if (raw.Length == 3)
            {
                raw = string.Create(CultureInfo.InvariantCulture, $"{raw[0]}{raw[0]}{raw[1]}{raw[1]}{raw[2]}{raw[2]}");
            }
            if (uint.TryParse(raw, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var parsed))
            {
                color = raw.Length <= 6 ? 0xFF00_0000u | parsed : parsed;
                return true;
            }
        }

        color = raw.ToLowerInvariant() switch
        {
            "red" => 0xFFF5222Du,
            "orange" => 0xFFFA8C16u,
            "yellow" => 0xFFFADB14u,
            "green" => 0xFF52C41Au,
            "blue" => 0xFF1677FFu,
            "purple" => 0xFF722ED1u,
            "cyan" or "teal" => 0xFF13C2C2u,
            "gray" or "grey" => 0xFF8C8C8Cu,
            "white" => 0xFFFFFFFFu,
            "black" => 0xFF000000u,
            _ => 0u
        };
        return color != 0u;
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
                var id = rest[(asIdx + 4)..].Trim().TrimEnd('{').Trim();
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
                var label = TrimQuotes(rest[(asIdx + 4)..]);
                RegisterNode(id, label, MermaidNodeShape.Participant, true, nodes, nodeIndex);
            }
            else if (rest.Length > 0)
            {
                RegisterNode(rest, TrimQuotes(rest), MermaidNodeShape.Participant, false, nodes, nodeIndex);
            }
            return;
        }

        if (line.StartsWith("Note ", StringComparison.OrdinalIgnoreCase)
            || line.StartsWith("loop", StringComparison.OrdinalIgnoreCase)
            || line.StartsWith("alt", StringComparison.OrdinalIgnoreCase)
            || line.StartsWith("else", StringComparison.OrdinalIgnoreCase)
            || line.StartsWith("opt", StringComparison.OrdinalIgnoreCase)
            || line.StartsWith("par", StringComparison.OrdinalIgnoreCase)
            || line.Equals("end", StringComparison.OrdinalIgnoreCase)
            || line.StartsWith("activate ", StringComparison.OrdinalIgnoreCase)
            || line.StartsWith("deactivate ", StringComparison.OrdinalIgnoreCase)
            || line.StartsWith("autonumber", StringComparison.OrdinalIgnoreCase))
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

    private static void ParseClassLine(
        string line,
        ref MermaidDirection direction,
        ref string? activeNodeId,
        List<MermaidNode> nodes,
        Dictionary<string, int> nodeIndex,
        List<MermaidEdge> edges)
    {
        if (line.StartsWith("direction ", StringComparison.OrdinalIgnoreCase))
        {
            direction = ParseFlowDirection(line);
            return;
        }

        if (activeNodeId is not null)
        {
            var currentNodeId = activeNodeId;
            if (line.Equals("}", StringComparison.Ordinal))
            {
                activeNodeId = null;
                return;
            }

            var detail = line;
            if (detail.EndsWith('}'))
            {
                detail = detail[..^1].Trim();
                activeNodeId = null;
            }
            AppendStructuredDetail(currentNodeId, detail, nodes, nodeIndex);
            return;
        }

        if (line.StartsWith("class ", StringComparison.OrdinalIgnoreCase))
        {
            ParseClassDeclaration(line[6..].Trim(), ref activeNodeId, nodes, nodeIndex);
            return;
        }

        if (TryParseRelationship(line, out var fromId, out var toId, out var edgeLabel, out var dashed, out var thick))
        {
            RegisterNode(fromId, fromId, MermaidNodeShape.Rect, false, nodes, nodeIndex);
            RegisterNode(toId, toId, MermaidNodeShape.Rect, false, nodes, nodeIndex);
            edges.Add(new MermaidEdge(fromId, toId, edgeLabel, dashed, thick));
            return;
        }

        var colon = line.IndexOf(':');
        if (colon > 0)
        {
            var id = line[..colon].Trim();
            if (id.Length > 0)
            {
                RegisterNode(id, id, MermaidNodeShape.Rect, false, nodes, nodeIndex);
                AppendStructuredDetail(id, line[(colon + 1)..], nodes, nodeIndex);
            }
        }
    }

    private static void ParseClassDeclaration(
        string declaration,
        ref string? activeNodeId,
        List<MermaidNode> nodes,
        Dictionary<string, int> nodeIndex)
    {
        var open = declaration.IndexOf('{');
        var head = open >= 0 ? declaration[..open].Trim() : declaration.Trim();
        if (head.Length == 0) return;

        var idEnd = head.IndexOfAny([' ', '[']);
        var id = idEnd >= 0 ? head[..idEnd].Trim() : head;
        if (id.Length == 0) return;

        var label = id;
        var labelStart = head.IndexOf('[');
        if (labelStart >= 0)
        {
            var labelEnd = head.LastIndexOf(']');
            if (labelEnd > labelStart)
            {
                label = TrimQuotes(head[(labelStart + 1)..labelEnd]);
            }
        }

        RegisterNode(id, label, MermaidNodeShape.Rect, true, nodes, nodeIndex);
        if (open < 0) return;

        var body = declaration[(open + 1)..].Trim();
        var close = body.IndexOf('}');
        if (close >= 0)
        {
            AppendStructuredDetail(id, body[..close], nodes, nodeIndex);
            return;
        }

        if (body.Length > 0)
        {
            AppendStructuredDetail(id, body, nodes, nodeIndex);
        }
        activeNodeId = id;
    }

    private static void ParseErLine(
        string line,
        ref MermaidDirection direction,
        ref string? activeNodeId,
        List<MermaidNode> nodes,
        Dictionary<string, int> nodeIndex,
        List<MermaidEdge> edges)
    {
        if (line.StartsWith("direction ", StringComparison.OrdinalIgnoreCase))
        {
            direction = ParseFlowDirection(line);
            return;
        }

        if (activeNodeId is not null)
        {
            var currentNodeId = activeNodeId;
            if (line.Equals("}", StringComparison.Ordinal))
            {
                activeNodeId = null;
                return;
            }

            var detail = line;
            if (detail.EndsWith('}'))
            {
                detail = detail[..^1].Trim();
                activeNodeId = null;
            }
            AppendStructuredDetail(currentNodeId, detail, nodes, nodeIndex);
            return;
        }

        if (line.EndsWith('{'))
        {
            var id = line[..^1].Trim();
            if (id.Length > 0)
            {
                RegisterNode(id, id, MermaidNodeShape.Rect, false, nodes, nodeIndex);
                activeNodeId = id;
            }
            return;
        }

        if (TryParseErRelationship(line, out var fromId, out var toId, out var edgeLabel, out var dashed))
        {
            RegisterNode(fromId, fromId, MermaidNodeShape.Rect, false, nodes, nodeIndex);
            RegisterNode(toId, toId, MermaidNodeShape.Rect, false, nodes, nodeIndex);
            edges.Add(new MermaidEdge(fromId, toId, edgeLabel, dashed));
        }
    }

    private static bool TryParseErRelationship(
        string line,
        out string fromId,
        out string toId,
        out string? edgeLabel,
        out bool dashed)
    {
        fromId = string.Empty;
        toId = string.Empty;
        edgeLabel = null;
        dashed = false;

        var operatorIndex = line.IndexOf("--", StringComparison.Ordinal);
        var operatorLength = 2;
        if (operatorIndex < 0)
        {
            operatorIndex = line.IndexOf("..", StringComparison.Ordinal);
            operatorLength = 2;
            dashed = operatorIndex >= 0;
        }
        if (operatorIndex <= 0) return false;

        var left = line[..operatorIndex];
        var right = line[(operatorIndex + operatorLength)..];
        var colon = right.IndexOf(':');
        if (colon >= 0)
        {
            edgeLabel = TrimQuotes(right[(colon + 1)..]);
            right = right[..colon];
        }

        fromId = ExtractEntityEndpoint(left, fromSide: true);
        toId = ExtractEntityEndpoint(right, fromSide: false);
        return fromId.Length > 0 && toId.Length > 0;
    }

    private static string ExtractEntityEndpoint(string raw, bool fromSide)
    {
        var parts = raw.Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 0) return string.Empty;
        var candidate = fromSide ? parts[0] : parts[^1];
        candidate = candidate.Trim('|', '{', '}');
        if (candidate.StartsWith("o{", StringComparison.OrdinalIgnoreCase)
            || candidate.StartsWith("o|", StringComparison.OrdinalIgnoreCase))
        {
            candidate = candidate[2..];
        }
        else if (candidate.StartsWith('o') && candidate.Length > 1 && !char.IsLetter(candidate[1]))
        {
            candidate = candidate[1..].Trim('|', '{', '}');
        }
        return candidate;
    }

    private static bool TryParseRelationship(
        string line,
        out string fromId,
        out string toId,
        out string? edgeLabel,
        out bool dashed,
        out bool thick)
    {
        fromId = string.Empty;
        toId = string.Empty;
        edgeLabel = null;
        dashed = false;
        thick = false;

        ReadOnlySpan<string> operators = ["<|--", "--|>", "<|..", "..|>", "*--", "o--", "-->", "..>", "==>", "--", ".."];
        var operatorIndex = -1;
        var operatorLength = 0;
        var operatorText = string.Empty;
        for (var i = 0; i < operators.Length; i++)
        {
            var idx = line.IndexOf(operators[i], StringComparison.Ordinal);
            if (idx > 0 && (operatorIndex < 0 || idx < operatorIndex))
            {
                operatorIndex = idx;
                operatorLength = operators[i].Length;
                operatorText = operators[i];
            }
        }
        if (operatorIndex <= 0) return false;

        var left = line[..operatorIndex].Trim();
        var right = line[(operatorIndex + operatorLength)..].Trim();
        var colon = right.IndexOf(':');
        if (colon >= 0)
        {
            edgeLabel = right[(colon + 1)..].Trim();
            right = right[..colon].Trim();
        }

        fromId = left.Trim('<', '|', '.', '*', 'o', 'O');
        toId = right.Trim('<', '|', '.', '*', '>', 'o', 'O');
        dashed = operatorText.Contains("..", StringComparison.Ordinal);
        thick = operatorText.Contains("==", StringComparison.Ordinal);
        return fromId.Length > 0 && toId.Length > 0;
    }

    private static void AppendStructuredDetail(
        string id,
        string detail,
        List<MermaidNode> nodes,
        Dictionary<string, int> nodeIndex)
    {
        var normalized = detail.Trim().Trim(';');
        if (normalized.Length == 0 || !nodeIndex.TryGetValue(id, out var nodeIndexValue)) return;

        var node = nodes[nodeIndexValue];
        var details = new List<string>(node.Details.Count + 1);
        for (var i = 0; i < node.Details.Count; i++)
        {
            details.Add(node.Details[i]);
        }
        foreach (var part in normalized.Split(';', StringSplitOptions.RemoveEmptyEntries))
        {
            var value = part.Trim();
            if (value.Length > 0) details.Add(value);
        }
        nodes[nodeIndexValue] = node with { Details = details.ToImmutableArray() };
    }

    private static List<string> ParseFlowchartLine(
        string line,
        List<MermaidNode> nodes,
        Dictionary<string, int> nodeIndex,
        List<MermaidEdge> edges)
    {
        var discovered = new List<string>(4);
        var statements = line.Split(';', StringSplitOptions.RemoveEmptyEntries);
        for (var s = 0; s < statements.Length; s++)
        {
            ParseFlowchartChain(statements[s].Trim(), nodes, nodeIndex, edges, discovered);
        }
        return discovered;
    }

    private static void ParseFlowchartChain(
        string stmt,
        List<MermaidNode> nodes,
        Dictionary<string, int> nodeIndex,
        List<MermaidEdge> edges,
        List<string> discoveredIds)
    {
        if (stmt.Length == 0) return;

        var pos = 0;
        var prevGroup = ReadFlowNodeGroup(stmt, ref pos, nodes, nodeIndex, discoveredIds);
        if (prevGroup.Count == 0)
        {
            return;
        }

        while (pos < stmt.Length)
        {
            SkipSpaces(stmt, ref pos);
            if (pos >= stmt.Length) break;

            if (!TryReadFlowArrow(stmt, ref pos, out var edgeLabel, out var dashed, out var thick))
            {
                break;
            }

            SkipSpaces(stmt, ref pos);
            var nextGroup = ReadFlowNodeGroup(stmt, ref pos, nodes, nodeIndex, discoveredIds);
            if (nextGroup.Count == 0)
            {
                break;
            }

            for (var p = 0; p < prevGroup.Count; p++)
            {
                for (var n = 0; n < nextGroup.Count; n++)
                {
                    edges.Add(new MermaidEdge(prevGroup[p], nextGroup[n], edgeLabel, dashed, thick));
                }
            }
            prevGroup = nextGroup;
        }
    }

    private static List<string> ReadFlowNodeGroup(
        string stmt,
        ref int pos,
        List<MermaidNode> nodes,
        Dictionary<string, int> nodeIndex,
        List<string> discoveredIds)
    {
        var group = new List<string>(2);
        while (TryReadFlowNode(stmt, ref pos, out var id, out var label, out var shape, out var hasExplicit, out var inlineClass))
        {
            RegisterNode(id, label, shape, hasExplicit, nodes, nodeIndex);
            if (!ContainsOrdinal(discoveredIds, id)) discoveredIds.Add(id);
            group.Add(id);
            _ = inlineClass;

            SkipSpaces(stmt, ref pos);
            if (pos < stmt.Length && stmt[pos] == '&')
            {
                pos++;
                SkipSpaces(stmt, ref pos);
                continue;
            }
            break;
        }
        return group;
    }

    private static bool TryReadFlowNode(
        string text,
        ref int pos,
        out string id,
        out string label,
        out MermaidNodeShape shape,
        out bool hasExplicitLabel,
        out string? inlineClass)
    {
        inlineClass = null;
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
        else if (text[pos] == '[' && pos + 1 < text.Length && text[pos + 1] == '[')
        {
            var end = text.IndexOf("]]", pos + 2, StringComparison.Ordinal);
            if (end >= 0)
            {
                label = TrimQuotes(text[(pos + 2)..end]);
                shape = MermaidNodeShape.Rect;
                hasExplicitLabel = true;
                pos = end + 2;
            }
        }
        else if (text[pos] == '{' && pos + 1 < text.Length && text[pos + 1] == '{')
        {
            var end = text.IndexOf("}}", pos + 2, StringComparison.Ordinal);
            if (end >= 0)
            {
                label = TrimQuotes(text[(pos + 2)..end]);
                shape = MermaidNodeShape.Diamond;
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

        // Optional inline class shorthand :::className
        if (pos + 3 < text.Length && text.AsSpan(pos).StartsWith(":::", StringComparison.Ordinal))
        {
            pos += 3;
            var clsStart = pos;
            while (pos < text.Length && IsNodeIdChar(text[pos])) pos++;
            if (pos > clsStart) inlineClass = text[clsStart..pos];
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

        if (rem.StartsWith("-.->", StringComparison.Ordinal) || rem.StartsWith("<-->", StringComparison.Ordinal))
        {
            arrowLen = 4;
            dashed = rem[1] == '.';
        }
        else if (rem.StartsWith("-.-", StringComparison.Ordinal))
        {
            arrowLen = 3;
            dashed = true;
        }
        else if (rem.StartsWith("==>", StringComparison.Ordinal) || rem.StartsWith("===", StringComparison.Ordinal))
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
        else if (rem.StartsWith("-. ", StringComparison.Ordinal))
        {
            var endArrow = text.IndexOf(".->", pos + 3, StringComparison.Ordinal);
            if (endArrow > pos + 3)
            {
                label = text[(pos + 3)..endArrow].Trim();
                dashed = true;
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
        var normalizedLabel = NormalizeHtmlLineBreaks(label);
        if (nodeIndex.TryGetValue(id, out var existingIdx))
        {
            if (hasExplicitLabel)
            {
                var existing = nodes[existingIdx];
                nodes[existingIdx] = existing with { Label = normalizedLabel, Shape = shape };
            }
            return;
        }

        nodeIndex[id] = nodes.Count;
        nodes.Add(new MermaidNode(id, normalizedLabel, shape));
    }

    private static string NormalizeHtmlLineBreaks(string label)
    {
        if (!label.Contains("<br", StringComparison.OrdinalIgnoreCase))
        {
            return label;
        }
        return label
            .Replace("<br/>", "\n", StringComparison.OrdinalIgnoreCase)
            .Replace("<br />", "\n", StringComparison.OrdinalIgnoreCase)
            .Replace("<br>", "\n", StringComparison.OrdinalIgnoreCase);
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
        => Build(diagram, theme, zoom, null);

    /// <summary>
    /// Builds vector geometry using the supplied platform text measurer when available; the pure C# estimated
    /// measurer remains the deterministic fallback for headless and Native AOT callers.
    /// </summary>
    public static MermaidDiagramInfo Build(
        MermaidDiagram diagram,
        MarkdownTheme theme,
        float zoom,
        ITextMeasurer? textMeasurer)
    {
        ArgumentNullException.ThrowIfNull(diagram);
        ArgumentNullException.ThrowIfNull(theme);
        var clampedZoom = Math.Clamp(float.IsFinite(zoom) ? zoom : 1f, 0.25f, 3f);
        var measurer = textMeasurer ?? EstimatedTextMeasurer.Instance;

        return diagram.Kind switch
        {
            MermaidDiagramKind.Pie => BuildPie(diagram, theme, clampedZoom),
            MermaidDiagramKind.Sequence => BuildSequence(diagram, theme, clampedZoom, measurer),
            MermaidDiagramKind.Class or MermaidDiagramKind.Er => BuildStructuredDiagram(diagram, theme, clampedZoom, measurer),
            _ => BuildFlowchart(diagram, theme, clampedZoom, measurer)
        };
    }

    private static MermaidDiagramInfo BuildFlowchart(MermaidDiagram diagram, MarkdownTheme theme, float zoom, ITextMeasurer textMeasurer)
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
        var nodeWidth = NodeWidth;
        var nodeHeight = NodeHeight;
        for (var i = 0; i < count; i++)
        {
            idToIndex[nodes[i].Id] = i;
            nodeIds.Add(nodes[i].Id);
            var measured = textMeasurer.Measure(new TextMeasureRequest(
                nodes[i].Label,
                MathF.Max(11f, theme.BaseFontSize * 0.85f),
                float.PositiveInfinity,
                LineHeight: 1.3f));
            var shapeExtraW = nodes[i].Shape == MermaidNodeShape.Diamond ? 44f : 28f;
            var shapeExtraH = nodes[i].Shape == MermaidNodeShape.Diamond ? 24f : 16f;
            nodeWidth = MathF.Max(nodeWidth, Math.Clamp(measured.Width + shapeExtraW, NodeWidth, 280f));
            nodeHeight = MathF.Max(nodeHeight, MathF.Max(NodeHeight, measured.Height + shapeExtraH));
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
            ? Padding * 2f + (maxLayer + 1) * nodeWidth + maxLayer * HorizontalGap
            : Padding * 2f + maxPerLayer * nodeWidth + Math.Max(0, maxPerLayer - 1) * HorizontalGap;

        var viewH = isHorizontal
            ? Padding * 2f + maxPerLayer * nodeHeight + Math.Max(0, maxPerLayer - 1) * VerticalGap
            : Padding * 2f + (maxLayer + 1) * nodeHeight + maxLayer * VerticalGap;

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
                    var groupSpan = bucket.Count * nodeHeight + (bucket.Count - 1) * VerticalGap;
                    var startY = (viewH - groupSpan) * 0.5f;
                    cx = Padding + effectiveLayer * (nodeWidth + HorizontalGap) + nodeWidth * 0.5f;
                    cy = startY + slot * (nodeHeight + VerticalGap) + nodeHeight * 0.5f;
                }
                else
                {
                    var groupSpan = bucket.Count * nodeWidth + (bucket.Count - 1) * HorizontalGap;
                    var startX = (viewW - groupSpan) * 0.5f;
                    cx = startX + slot * (nodeWidth + HorizontalGap) + nodeWidth * 0.5f;
                    cy = Padding + effectiveLayer * (nodeHeight + VerticalGap) + nodeHeight * 0.5f;
                }
                centers[idx] = (cx, cy);
                labels.Add(new MermaidLabelOverlay(nodes[idx].Label, cx * zoom, cy * zoom, IsEdgeLabel: false));
            }
        }

        var shapeBuilder = VectorPath.CreateBuilder(count * 8);
        var styledShapeLayers = new List<VectorPathLayer>(2);
        var subgraphLayers = new List<VectorPathLayer>(diagram.Subgraphs.Count);
        var edgeBuilder = VectorPath.CreateBuilder(Math.Max(8, edges.Count * 4));
        var thickEdgeBuilder = VectorPath.CreateBuilder(4);
        var arrowBuilder = VectorPath.CreateBuilder(Math.Max(8, edges.Count * 4));
        var styledEdgeLayers = new List<VectorPathLayer>(2);
        var styledArrowLayers = new List<VectorPathLayer>(2);
        var defaultNodeFill = theme.IsDark ? new ColorRgba(33, 41, 54, 255).Packed : new ColorRgba(239, 246, 255, 255).Packed;
        var defaultNodeStroke = theme.LinkColor.Packed;

        for (var i = 0; i < count; i++)
        {
            if (nodes[i].Style is { HasOverrides: true } style)
            {
                var styledBuilder = VectorPath.CreateBuilder(8);
                AppendNodeShape(styledBuilder, nodes[i].Shape, centers[i].X, centers[i].Y, nodeWidth, nodeHeight);
                styledShapeLayers.Add(new VectorPathLayer(
                    styledBuilder.Build(),
                    viewW,
                    viewH,
                    style.FillRgba ?? defaultNodeFill,
                    false,
                    style.StrokeRgba ?? defaultNodeStroke,
                    false,
                    style.StrokeWidth ?? 1.6f,
                    StrokeCap: VectorStrokeCap.Round,
                    StrokeJoin: VectorStrokeJoin.Round));
            }
            else
            {
                AppendNodeShape(shapeBuilder, nodes[i].Shape, centers[i].X, centers[i].Y, nodeWidth, nodeHeight);
            }
        }

        for (var subgraphIndex = 0; subgraphIndex < diagram.Subgraphs.Count; subgraphIndex++)
        {
            var subgraph = diagram.Subgraphs[subgraphIndex];
            var found = false;
            var minX = float.PositiveInfinity;
            var minY = float.PositiveInfinity;
            var maxX = float.NegativeInfinity;
            var maxY = float.NegativeInfinity;
            for (var nodeIndex = 0; nodeIndex < subgraph.NodeIds.Count; nodeIndex++)
            {
                if (!idToIndex.TryGetValue(subgraph.NodeIds[nodeIndex], out var idx)) continue;
                found = true;
                minX = MathF.Min(minX, centers[idx].X - nodeWidth * 0.5f);
                minY = MathF.Min(minY, centers[idx].Y - nodeHeight * 0.5f);
                maxX = MathF.Max(maxX, centers[idx].X + nodeWidth * 0.5f);
                maxY = MathF.Max(maxY, centers[idx].Y + nodeHeight * 0.5f);
            }
            if (!found) continue;
            var subgraphPadding = MathF.Max(10f, 16f - subgraphIndex * 2f);
            var subgraphPath = VectorPath.CreateBuilder(8);
            AppendRoundedRect(subgraphPath, minX - subgraphPadding, minY - subgraphPadding, maxX - minX + subgraphPadding * 2f, maxY - minY + subgraphPadding * 2f, 8f);
            subgraphLayers.Add(new VectorPathLayer(
                subgraphPath.Build(),
                viewW,
                viewH,
                theme.QuoteBackground.Packed,
                false,
                theme.TableBorderColor.Packed,
                false,
                1f,
                StrokeCap: VectorStrokeCap.Round,
                StrokeJoin: VectorStrokeJoin.Round));
            labels.Add(new MermaidLabelOverlay(subgraph.Label, ((minX + maxX) * 0.5f) * zoom, MathF.Max(8f, minY - subgraphPadding + 9f) * zoom, IsEdgeLabel: false));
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
            var padStart = ComputeShapeEdgePadding(nodes[fi].Shape, ux, uy, nodeWidth, nodeHeight);
            var padEnd = ComputeShapeEdgePadding(nodes[ti].Shape, ux, uy, nodeWidth, nodeHeight) + 2f;

            var sx = x1 + ux * padStart;
            var sy = y1 + uy * padStart;
            var ex = x2 - ux * padEnd;
            var ey = y2 - uy * padEnd;

            var styledThick = edge.Thick || edge.Style is { StrokeWidth: >= 2.5f };
            if (edge.Style is { } customStyle
                && (customStyle.StrokeRgba.HasValue || customStyle.StrokeWidth.HasValue))
            {
                var customEdgeBuilder = VectorPath.CreateBuilder(4);
                if (edge.Dashed)
                {
                    AppendDashedLine(customEdgeBuilder, sx, sy, ex, ey, 6f, 4f);
                }
                else
                {
                    customEdgeBuilder.MoveTo(sx, sy).LineTo(ex, ey);
                }

                var customArrowBuilder = VectorPath.CreateBuilder(4);
                AppendArrowHead(customArrowBuilder, ex, ey, ux, uy, styledThick ? 8.5f : 7f);
                var customColor = customStyle.StrokeRgba ?? theme.MutedForeground.Packed;
                var customWidth = customStyle.StrokeWidth ?? (styledThick ? 2.8f : 1.6f);
                styledEdgeLayers.Add(new VectorPathLayer(
                    customEdgeBuilder.Build(),
                    viewW,
                    viewH,
                    FillRgba: 0u,
                    UseCurrentColorForFill: false,
                    StrokeRgba: customColor,
                    UseCurrentColorForStroke: false,
                    StrokeWidth: customWidth,
                    StrokeCap: VectorStrokeCap.Round,
                    StrokeJoin: VectorStrokeJoin.Round));
                styledArrowLayers.Add(new VectorPathLayer(
                    customArrowBuilder.Build(),
                    viewW,
                    viewH,
                    FillRgba: customColor,
                    UseCurrentColorForFill: false));
            }
            else
            {
                var targetEdgeBuilder = styledThick ? thickEdgeBuilder : edgeBuilder;
                if (edge.Dashed)
                {
                    AppendDashedLine(targetEdgeBuilder, sx, sy, ex, ey, 6f, 4f);
                }
                else
                {
                    targetEdgeBuilder.MoveTo(sx, sy).LineTo(ex, ey);
                }

                AppendArrowHead(arrowBuilder, ex, ey, ux, uy, styledThick ? 8.5f : 7f);
            }

            if (!string.IsNullOrEmpty(edge.Label))
            {
                labels.Add(new MermaidLabelOverlay(edge.Label!, ((sx + ex) * 0.5f) * zoom, ((sy + ey) * 0.5f) * zoom, IsEdgeLabel: true));
            }
        }

        var spec = ComposeLayers(
            shapeBuilder.Build(),
            edgeBuilder.Build(),
            thickEdgeBuilder.Build(),
            arrowBuilder.Build(),
            viewW,
            viewH,
            theme,
            subgraphLayers,
            styledShapeLayers,
            styledEdgeLayers,
            styledArrowLayers);
        return new MermaidDiagramInfo(kindName, nodeIds.ToImmutable(), edges.Count, spec, viewW * zoom, viewH * zoom)
        {
            ParsedDiagram = diagram,
            Labels = labels.ToImmutableArray()
        };
    }

    private readonly record struct MermaidNodeMetrics(float Width, float Height);

    private static MermaidDiagramInfo BuildStructuredDiagram(
        MermaidDiagram diagram,
        MarkdownTheme theme,
        float zoom,
        ITextMeasurer textMeasurer)
    {
        var nodes = diagram.Nodes;
        var edges = diagram.Edges;
        var kindName = diagram.Kind == MermaidDiagramKind.Class ? "classDiagram" : "erDiagram";
        var count = nodes.Count;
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
        var labelsText = new string[count];
        var metrics = new MermaidNodeMetrics[count];
        for (var i = 0; i < count; i++)
        {
            idToIndex[nodes[i].Id] = i;
            nodeIds.Add(nodes[i].Id);
            labelsText[i] = BuildStructuredNodeLabel(nodes[i]);
            var measured = textMeasurer.Measure(new TextMeasureRequest(
                labelsText[i],
                MathF.Max(11f, theme.BaseFontSize * 0.85f),
                float.PositiveInfinity,
                LineHeight: 1.3f));
            metrics[i] = new MermaidNodeMetrics(
                Math.Clamp(measured.Width + 28f, 112f, 280f),
                MathF.Max(40f, measured.Height + 18f));
        }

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
        for (var i = 0; i < count; i++) maxLayer = Math.Max(maxLayer, layer[i]);
        var buckets = new List<int>[maxLayer + 1];
        for (var i = 0; i <= maxLayer; i++) buckets[i] = new List<int>(2);
        for (var i = 0; i < count; i++) buckets[layer[i]].Add(i);

        var axisSizes = new float[maxLayer + 1];
        var crossSizes = new float[maxLayer + 1];
        var isHorizontal = diagram.Direction is MermaidDirection.LeftRight or MermaidDirection.RightLeft;
        for (var l = 0; l <= maxLayer; l++)
        {
            var bucket = buckets[l];
            var axis = 0f;
            var cross = 0f;
            for (var i = 0; i < bucket.Count; i++)
            {
                var size = metrics[bucket[i]];
                if (isHorizontal)
                {
                    axis = MathF.Max(axis, size.Width);
                    cross += size.Height;
                }
                else
                {
                    axis = MathF.Max(axis, size.Height);
                    cross += size.Width;
                }
            }
            axisSizes[l] = axis;
            crossSizes[l] = cross + Math.Max(0, bucket.Count - 1) * (isHorizontal ? VerticalGap : HorizontalGap);
        }

        var axisOffsets = new float[maxLayer + 1];
        var totalAxis = Padding;
        for (var l = 0; l <= maxLayer; l++)
        {
            axisOffsets[l] = totalAxis;
            totalAxis += axisSizes[l] + (isHorizontal ? HorizontalGap : VerticalGap);
        }
        totalAxis -= isHorizontal ? HorizontalGap : VerticalGap;

        var crossExtent = Padding * 2f;
        for (var l = 0; l <= maxLayer; l++) crossExtent = MathF.Max(crossExtent, Padding * 2f + crossSizes[l]);
        var viewW = isHorizontal ? Padding + totalAxis : crossExtent;
        var viewH = isHorizontal ? crossExtent : Padding + totalAxis;

        var centers = new (float X, float Y)[count];
        var labels = new List<MermaidLabelOverlay>(count + edges.Count);
        var reverseAxis = diagram.Direction is MermaidDirection.RightLeft or MermaidDirection.BottomTop;
        for (var l = 0; l <= maxLayer; l++)
        {
            var bucket = buckets[l];
            var effectiveLayer = reverseAxis ? maxLayer - l : l;
            var crossStart = isHorizontal
                ? (viewH - crossSizes[effectiveLayer]) * 0.5f
                : (viewW - crossSizes[effectiveLayer]) * 0.5f;
            var cursor = crossStart;
            for (var slot = 0; slot < bucket.Count; slot++)
            {
                var idx = bucket[slot];
                var size = metrics[idx];
                float cx;
                float cy;
                if (isHorizontal)
                {
                    cx = axisOffsets[effectiveLayer] + axisSizes[effectiveLayer] * 0.5f;
                    cy = cursor + size.Height * 0.5f;
                    cursor += size.Height + VerticalGap;
                }
                else
                {
                    cx = cursor + size.Width * 0.5f;
                    cy = axisOffsets[effectiveLayer] + axisSizes[effectiveLayer] * 0.5f;
                    cursor += size.Width + HorizontalGap;
                }
                centers[idx] = (cx, cy);
                labels.Add(new MermaidLabelOverlay(labelsText[idx], cx * zoom, cy * zoom, IsEdgeLabel: false));
            }
        }

        var shapeBuilder = VectorPath.CreateBuilder(count * 10);
        var edgeBuilder = VectorPath.CreateBuilder(Math.Max(8, edges.Count * 4));
        var thickEdgeBuilder = VectorPath.CreateBuilder(4);
        var arrowBuilder = VectorPath.CreateBuilder(Math.Max(8, edges.Count * 4));
        for (var i = 0; i < count; i++)
        {
            AppendNodeShape(shapeBuilder, nodes[i].Shape, centers[i].X, centers[i].Y, metrics[i].Width, metrics[i].Height);
        }

        for (var e = 0; e < edges.Count; e++)
        {
            var edge = edges[e];
            if (!idToIndex.TryGetValue(edge.FromId, out var fi) || !idToIndex.TryGetValue(edge.ToId, out var ti)) continue;
            var (x1, y1) = centers[fi];
            var (x2, y2) = centers[ti];
            var dx = x2 - x1;
            var dy = y2 - y1;
            var dist = MathF.Sqrt(dx * dx + dy * dy);
            if (dist < 1f) continue;
            var ux = dx / dist;
            var uy = dy / dist;
            var sx = x1 + ux * ComputeShapeEdgePadding(nodes[fi].Shape, ux, uy, metrics[fi].Width, metrics[fi].Height);
            var sy = y1 + uy * ComputeShapeEdgePadding(nodes[fi].Shape, ux, uy, metrics[fi].Width, metrics[fi].Height);
            var endPadding = ComputeShapeEdgePadding(nodes[ti].Shape, ux, uy, metrics[ti].Width, metrics[ti].Height) + 2f;
            var ex = x2 - ux * endPadding;
            var ey = y2 - uy * endPadding;
            var target = edge.Thick ? thickEdgeBuilder : edgeBuilder;
            if (edge.Dashed) AppendDashedLine(target, sx, sy, ex, ey, 6f, 4f);
            else target.MoveTo(sx, sy).LineTo(ex, ey);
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

    private static string BuildStructuredNodeLabel(MermaidNode node)
    {
        if (node.Details.Count == 0) return node.Label;
        var builder = new StringBuilder(node.Label.Length + node.Details.Count * 12);
        builder.Append(node.Label);
        for (var i = 0; i < node.Details.Count; i++)
        {
            builder.Append('\n').Append(node.Details[i]);
        }
        return builder.ToString();
    }

    private static MermaidDiagramInfo BuildSequence(MermaidDiagram diagram, MarkdownTheme theme, float zoom, ITextMeasurer textMeasurer)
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

        var boxWidth = 96f;
        var labelFontSize = MathF.Max(11f, theme.BaseFontSize * 0.85f);
        for (var i = 0; i < pCount; i++)
        {
            var measured = textMeasurer.Measure(new TextMeasureRequest(participants[i].Label, labelFontSize, float.PositiveInfinity, LineHeight: 1.3f));
            boxWidth = MathF.Max(boxWidth, Math.Clamp(measured.Width + 24f, 96f, 220f));
        }

        var colWidth = MathF.Max(128f, boxWidth + 32f);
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
            AppendRoundedRect(shapeBuilder, cx - boxWidth * 0.5f, boxTop, boxWidth, headerHeight, 6f);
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
        MarkdownTheme theme,
        List<VectorPathLayer>? backgroundLayers = null,
        List<VectorPathLayer>? customShapeLayers = null,
        List<VectorPathLayer>? customEdgeLayers = null,
        List<VectorPathLayer>? customArrowLayers = null)
    {
        var layers = new List<VectorPathLayer>(
            4
            + (backgroundLayers?.Count ?? 0)
            + (customShapeLayers?.Count ?? 0)
            + (customEdgeLayers?.Count ?? 0)
            + (customArrowLayers?.Count ?? 0));
        if (backgroundLayers is not null)
        {
            for (var i = 0; i < backgroundLayers.Count; i++) layers.Add(backgroundLayers[i]);
        }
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

        if (customShapeLayers is not null)
        {
            for (var i = 0; i < customShapeLayers.Count; i++) layers.Add(customShapeLayers[i]);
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

        if (customEdgeLayers is not null)
        {
            for (var i = 0; i < customEdgeLayers.Count; i++) layers.Add(customEdgeLayers[i]);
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

        if (customArrowLayers is not null)
        {
            for (var i = 0; i < customArrowLayers.Count; i++) layers.Add(customArrowLayers[i]);
        }

        return new NodeVectorPathSpec(layers.ToArray());
    }

    private static float ComputeShapeEdgePadding(MermaidNodeShape shape, float ux, float uy, float width, float height)
    {
        var halfW = width * 0.5f;
        var halfH = height * 0.5f;
        return shape switch
        {
            MermaidNodeShape.Circle => MathF.Min(width, height) * 0.52f,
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
/// for <c>flowchart</c>/<c>graph</c>, <c>sequenceDiagram</c>, <c>stateDiagram</c>, <c>classDiagram</c>,
/// <c>erDiagram</c>, and <c>pie</c> charts, complete with accurately measured text overlays, Diagram/Code toggle,
/// zoom controls, streaming-source fallback, and clipboard copy.
/// </summary>
public sealed class MermaidBlockNode : BlockNode<MarkdownMermaidBlock>
{
    private readonly MarkdownTextBlock _sourceBlock;
    private string _code = string.Empty;
    private string? _lastRenderedCode;
    private bool _isClosed = true;
    private float _zoom = 1f;
    private MermaidViewMode _viewMode = MermaidViewMode.Diagram;
    private MarkdownTheme _lastTheme = MarkdownTheme.Light;
    private ITextMeasurer? _lastMeasurer;
    private MarkdownNodeUpdateContext? _lastContext;

    private NodeId _headerBarNode = NodeId.None;
    private NodeId _headerTitleNode = NodeId.None;
    private NodeId _toggleBtnNode = NodeId.None;
    private NodeId _toggleBtnTextNode = NodeId.None;
    private NodeId _zoomOutBtnNode = NodeId.None;
    private NodeId _zoomInBtnNode = NodeId.None;
    private NodeId _copyBtnNode = NodeId.None;
    private NodeId _copyBtnTextNode = NodeId.None;
    private NodeId _stageViewportNode = NodeId.None;
    private NodeId _stageNode = NodeId.None;
    private NodeId _canvasNode = NodeId.None;
    private NodeId _labelLayerNode = NodeId.None;
    private NodeId _sourceWrapNode = NodeId.None;

    /// <summary>Creates a new <see cref="MermaidBlockNode"/>.</summary>
    public MermaidBlockNode()
        : base(new MarkdownVisualControl(ElementTag.Div, "MermaidBlock"))
    {
        Control.Classes.Add("md-mermaid");
        _sourceBlock = new MarkdownTextBlock("MermaidSource")
        {
            SuppressDisplayCollapse = true
        };
        _sourceBlock.Classes.Add("md-mermaid-source");
    }

    /// <summary>Raw Mermaid DSL source text.</summary>
    public string Code => _code;

    /// <summary>True when the Mermaid fence is closed and the native diagram is eligible for display.</summary>
    public bool IsClosed => _isClosed;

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
            _sourceBlock.IsVisible = _viewMode == MermaidViewMode.Code || !_isClosed || Diagram?.VectorSpec is null;
            if (_lastContext is not null)
            {
                SyncArena(_lastContext);
                _lastContext.Renderer.NotifyMarkdownVisualContentChanged();
            }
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
            RebuildDiagram(_lastTheme, ResolveTextMeasurer(_lastContext));
            if (_lastContext is not null) SyncArena(_lastContext);
        }
    }

    /// <summary>True immediately after a successful copy operation (resets when <see cref="Code"/> changes).</summary>
    public bool IsCopied { get; private set; }

    /// <summary>Optional clipboard implementation (falls back to <see cref="InputServicesAmbient"/>).</summary>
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
            SyncCopyLabel();
            return true;
        }
        if (CopyCommand is not null && CopyCommand.CanExecute(args))
        {
            CopyCommand.Execute(args);
            IsCopied = true;
            SyncCopyLabel();
            return true;
        }
        var target = clipboardOverride ?? Clipboard ?? InputServicesAmbient.TryGetClipboard(Control.AttachedArena);
        if (target is not null && target.SetText(_code))
        {
            IsCopied = true;
            SyncCopyLabel();
            return true;
        }
        return false;
    }

    /// <inheritdoc />
    public override IEnumerable<MarkdownTextBlock> EnumerateTextBlocks()
    {
        if (!Control.IsVisible) yield break;
        if (_sourceBlock.IsVisible) yield return _sourceBlock;
    }

    /// <inheritdoc />
    internal override void CollectTextBlocks(List<MarkdownTextBlock> destination, bool includeHidden = false)
    {
        if ((includeHidden || Control.IsVisible) && (includeHidden || _sourceBlock.IsVisible))
        {
            destination.Add(_sourceBlock);
        }
    }

    /// <inheritdoc />
    protected override NodeUpdateResult UpdateCore(MarkdownMermaidBlock syntax, MarkdownNodeUpdateContext context)
    {
        _lastContext = context;
        _lastTheme = context.Theme;
        Clipboard = context.Renderer.Clipboard;
        CopyCommand = context.Renderer.CodeBlockCopyCommand;
        context.Renderer.WireMermaidBlockEvents(this);

        var closedChanged = _isClosed != syntax.IsClosed;
        _isClosed = syntax.IsClosed;
        _sourceBlock.IsVisible = _viewMode == MermaidViewMode.Code || !_isClosed || Diagram?.VectorSpec is null;
        if (string.Equals(_lastRenderedCode, syntax.Code, StringComparison.Ordinal)
            && !closedChanged
            && !context.ForceVisualSync)
        {
            return NodeUpdateResult.Unchanged;
        }

        if (!string.Equals(_code, syntax.Code, StringComparison.Ordinal))
        {
            IsCopied = false;
        }
        _code = syntax.Code;
        _lastRenderedCode = syntax.Code;
        _sourceBlock.HighlightStyles = context.HighlightStyles;
        _sourceBlock.SetPlainText(syntax.Code, syntax.Span);
        var measurer = ResolveTextMeasurer(context);
        _lastMeasurer = measurer;
        RebuildDiagram(context.Theme, measurer);
        _sourceBlock.IsVisible = _viewMode == MermaidViewMode.Code || !_isClosed || Diagram?.VectorSpec is null;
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

        _lastContext = context;
        var activeMeasurer = ResolveTextMeasurer(context);
        if (Diagram is null || _lastTheme != context.Theme || !ReferenceEquals(_lastMeasurer, activeMeasurer))
        {
            _lastTheme = context.Theme;
            _lastMeasurer = activeMeasurer;
            RebuildDiagram(context.Theme, activeMeasurer);
        }

        StyleResolver.SetInlineStyle(arena, Control.NodeId, new StyleDeclaration
        {
            IsFlexRow = false,
            Gap = 8f,
            WidthLength = CssLength.Percent(100f),
            Padding = EdgeInsets.All(10f),
            Border = EdgeInsets.All(1f),
            BorderColor = context.Theme.TableBorderColor,
            Background = context.Theme.QuoteBackground,
            BorderRadius = 8f
        });
        LayoutStyleTable.Edit(arena, Control.NodeId).SetOverflow(OverflowMode.Hidden);
        Control.ApplyArenaVisibility(arena);

        EnsureChrome(arena);

        var titleText = Diagram?.ParsedDiagram?.Title is { Length: > 0 } t
            ? $"mermaid · {Diagram.Kind} · {t}"
            : Diagram is not null
                ? $"mermaid · {Diagram.Kind} ({Diagram.NodeIds.Count})"
                : "mermaid";
        arena.SetText(_headerTitleNode, titleText);
        StyleResolver.SetInlineStyle(arena, _headerTitleNode, new StyleDeclaration
        {
            FontSize = 12f,
            Color = context.Theme.MutedForeground
        });

        arena.SetText(_toggleBtnTextNode, _viewMode == MermaidViewMode.Diagram ? "Code" : "Diagram");
        SemanticsTree.SetSemantics(arena, _toggleBtnNode, role: SemanticsRole.Button, name: _viewMode == MermaidViewMode.Diagram ? "Show Mermaid code" : "Show Mermaid diagram");
        SemanticsTree.SetSemantics(arena, _zoomOutBtnNode, role: SemanticsRole.Button, name: "Zoom out Mermaid diagram");
        SemanticsTree.SetSemantics(arena, _zoomInBtnNode, role: SemanticsRole.Button, name: "Zoom in Mermaid diagram");
        SyncCopyLabel();

        StyleActionButton(arena, _toggleBtnNode, _toggleBtnTextNode, context.Theme);
        StyleActionButton(arena, _zoomOutBtnNode, NodeId.None, context.Theme);
        StyleActionButton(arena, _zoomInBtnNode, NodeId.None, context.Theme);
        StyleActionButton(arena, _copyBtnNode, _copyBtnTextNode, context.Theme);

        // Keep the source as a real fallback while streaming or when the user selects Code.
        var showSource = _viewMode == MermaidViewMode.Code || !_isClosed || Diagram?.VectorSpec is null;
        _sourceBlock.IsVisible = showSource;
        LayoutStyleTable.Edit(arena, _stageViewportNode).Display = showSource ? LayoutDisplayMode.None : LayoutDisplayMode.Flex;
        LayoutStyleTable.Edit(arena, _stageNode).Display = showSource ? LayoutDisplayMode.None : LayoutDisplayMode.Flex;
        LayoutStyleTable.Edit(arena, _sourceWrapNode).Display = showSource ? LayoutDisplayMode.Flex : LayoutDisplayMode.None;
        SemanticsTree.SetSemantics(arena, _stageViewportNode, isHidden: showSource);
        SemanticsTree.SetSemantics(arena, _sourceWrapNode, isHidden: !showSource);

        if (showSource)
        {
            DestroyChildren(arena, _labelLayerNode);
            VectorPathTable.TryGetFor(arena)?.Clear(arena, _canvasNode);
            StyleResolver.SetInlineStyle(arena, _stageViewportNode, new StyleDeclaration { Width = 0f, Height = 0f });
            StyleResolver.SetInlineStyle(arena, _stageNode, new StyleDeclaration { Width = 0f, Height = 0f });
            StyleResolver.SetInlineStyle(arena, _sourceWrapNode, new StyleDeclaration
            {
                WidthLength = CssLength.Percent(100f),
                Padding = EdgeInsets.All(8f)
            });
            _sourceBlock.SyncToArena(arena, context.Pipeline, context.Theme);
        }
        else if (Diagram is { } info)
        {
            StyleResolver.SetInlineStyle(arena, _sourceWrapNode, new StyleDeclaration
            {
                Height = 0f,
                Padding = EdgeInsets.Zero
            });
            StyleResolver.SetInlineStyle(arena, _stageViewportNode, new StyleDeclaration
            {
                IsFlexRow = false,
                WidthLength = CssLength.Percent(100f)
            });
            ref var vpExt = ref LayoutStyleTable.Edit(arena, _stageViewportNode);
            vpExt.OverflowX = OverflowMode.Scroll;
            vpExt.OverflowY = OverflowMode.Hidden;

            StyleResolver.SetInlineStyle(arena, _stageNode, new StyleDeclaration
            {
                Width = info.DiagramWidth,
                Height = info.DiagramHeight
            });
            ref var stageExt = ref LayoutStyleTable.Edit(arena, _stageNode);
            stageExt.Position = PositionType.Relative;
            stageExt.HasFlexShrink = true;
            stageExt.FlexShrink = 0f;

            StyleResolver.SetInlineStyle(arena, _canvasNode, new StyleDeclaration
            {
                Width = info.DiagramWidth,
                Height = info.DiagramHeight
            });
            SemanticsTree.SetSemantics(arena, _canvasNode, role: SemanticsRole.Group, name: titleText);

            if (info.VectorSpec is not null)
            {
                VectorPathTable.For(arena).Set(arena, _canvasNode, info.VectorSpec);
            }

            SyncLabelOverlays(arena, info, context.Theme, ResolveTextMeasurer(context) ?? EstimatedTextMeasurer.Instance);
        }
    }

    private static ITextMeasurer? ResolveTextMeasurer(MarkdownNodeUpdateContext? context)
        => context?.Pipeline?.TextMeasurer ?? InputServicesAmbient.TryGetTextMeasurer(context?.Arena);

    private void RebuildDiagram(MarkdownTheme theme, ITextMeasurer? textMeasurer = null)
    {
        var parsed = MermaidParser.Parse(_code);
        Diagram = MermaidVectorBuilder.Build(parsed, theme, _zoom, textMeasurer);
    }

    private void SyncCopyLabel()
    {
        var arena = Control.AttachedArena;
        if (arena is null) return;
        if (!_copyBtnTextNode.IsNone && arena.IsAlive(_copyBtnTextNode))
        {
            arena.SetText(_copyBtnTextNode, IsCopied ? "Copied" : "Copy");
        }
        if (!_copyBtnNode.IsNone && arena.IsAlive(_copyBtnNode))
        {
            SemanticsTree.SetSemantics(arena, _copyBtnNode, role: SemanticsRole.Button, name: IsCopied ? "Copied Mermaid source" : "Copy Mermaid source");
        }
    }

    private void EnsureChrome(NodeArena arena)
    {
        if (!_headerBarNode.IsNone && arena.IsAlive(_headerBarNode)) return;

        _headerBarNode = arena.CreateNode(ElementTag.Div, "MermaidHeader");
        arena.AppendChild(Control.NodeId, _headerBarNode);
        StyleResolver.SetInlineStyle(arena, _headerBarNode, new StyleDeclaration
        {
            IsFlexRow = true,
            JustifyContent = (byte)JustifyContent.SpaceBetween,
            AlignItems = (byte)AlignItems.Center,
            WidthLength = CssLength.Percent(100f)
        });

        _headerTitleNode = arena.CreateNode(ElementTag.Text, "MermaidTitle");
        arena.AppendChild(_headerBarNode, _headerTitleNode);

        var actionsNode = arena.CreateNode(ElementTag.Div, "MermaidActions");
        arena.AppendChild(_headerBarNode, actionsNode);
        StyleResolver.SetInlineStyle(arena, actionsNode, new StyleDeclaration
        {
            IsFlexRow = true,
            Gap = 6f
        });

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
        arena.BindEvent(_copyBtnNode, EventKind.Click, () => _ = Copy());

        _stageViewportNode = arena.CreateNode(ElementTag.Div, "MermaidStageViewport");
        arena.AppendChild(Control.NodeId, _stageViewportNode);

        _stageNode = arena.CreateNode(ElementTag.Div, "MermaidStage");
        arena.AppendChild(_stageViewportNode, _stageNode);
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

    private void SyncLabelOverlays(NodeArena arena, MermaidDiagramInfo info, MarkdownTheme theme, ITextMeasurer textMeasurer)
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

            var clampedFontSize = Math.Clamp(overlay.IsEdgeLabel ? 11f * _zoom : 12f * _zoom, 9f, 24f);
            var isMultiline = overlay.Text.Contains('\n');
            var measured = textMeasurer.Measure(new TextMeasureRequest(
                overlay.Text,
                clampedFontSize,
                float.PositiveInfinity,
                LineHeight: 1.3f));
            var padX = overlay.IsEdgeLabel ? 5f : 0f;
            var padY = overlay.IsEdgeLabel ? 1f : 0f;
            var boxWidth = MathF.Max(20f, MathF.Ceiling(measured.Width) + 6f + padX * 2f);
            var boxHeight = MathF.Max(clampedFontSize * 1.25f, MathF.Ceiling(measured.Height) + padY * 2f);

            var labelDecl = new StyleDeclaration
            {
                Width = boxWidth,
                FontSize = clampedFontSize,
                LineHeight = 1.3f,
                WhiteSpace = isMultiline ? CssWhiteSpace.PreWrap : CssWhiteSpace.NoWrap,
                TextAlign = isMultiline ? CssTextAlign.Left : CssTextAlign.Center,
                Color = overlay.IsEdgeLabel ? theme.MutedForeground : theme.Foreground
            };
            if (overlay.IsEdgeLabel)
            {
                labelDecl.Background = theme.QuoteBackground;
                labelDecl.Padding = EdgeInsets.Symmetric(padY, padX);
                labelDecl.BorderRadius = 4f;
            }
            StyleResolver.SetInlineStyle(arena, labelNode, labelDecl);

            ref var ext = ref LayoutStyleTable.Edit(arena, labelNode);
            ext.Position = PositionType.Absolute;
            ext.InsetLeft = LayoutLength.Px(MathF.Max(0f, overlay.X - boxWidth * 0.5f));
            ext.InsetTop = LayoutLength.Px(MathF.Max(0f, overlay.Y - boxHeight * 0.5f));
        }
    }

    private static void StyleActionButton(NodeArena arena, NodeId btnNode, NodeId textNode, MarkdownTheme theme)
    {
        if (btnNode.IsNone || !arena.IsAlive(btnNode)) return;
        StyleResolver.SetInlineStyle(arena, btnNode, new StyleDeclaration
        {
            Padding = EdgeInsets.Symmetric(2f, 8f),
            Background = theme.TableBorderColor,
            BorderRadius = 4f,
            Cursor = CssCursor.Pointer
        });

        if (!textNode.IsNone && arena.IsAlive(textNode))
        {
            StyleResolver.SetInlineStyle(arena, textNode, new StyleDeclaration
            {
                FontSize = 11f,
                Color = theme.Foreground
            });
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

    /// <inheritdoc />
    protected override void CleanupCore(MarkdownRenderer? renderer)
    {
        renderer?.UnwireMermaidBlockEvents(this);
        renderer?.UnwireTextBlockEvents(_sourceBlock);
        _lastContext = null;
        _headerBarNode = NodeId.None;
        _headerTitleNode = NodeId.None;
        _toggleBtnNode = NodeId.None;
        _toggleBtnTextNode = NodeId.None;
        _zoomOutBtnNode = NodeId.None;
        _zoomInBtnNode = NodeId.None;
        _copyBtnNode = NodeId.None;
        _copyBtnTextNode = NodeId.None;
        _stageViewportNode = NodeId.None;
        _stageNode = NodeId.None;
        _canvasNode = NodeId.None;
        _labelLayerNode = NodeId.None;
        _sourceWrapNode = NodeId.None;
        base.CleanupCore(renderer);
    }
}
