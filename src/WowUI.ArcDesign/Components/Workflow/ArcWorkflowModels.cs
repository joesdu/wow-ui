using WowUI.Style;

namespace WowUI.ArcDesign;

/// <summary>Semantic node category for visual accent differentiation inside <see cref="ArcWorkflowCanvas"/>.</summary>
public enum ArcWorkflowNodeKind : byte
{
    Default = 0,
    Trigger = 1,
    Action = 2,
    Condition = 3,
    Output = 4
}

/// <summary>Immutable descriptor for a single node card inside <see cref="ArcWorkflowCanvas"/> and <see cref="ArcWorkflowMinimap"/>.</summary>
public sealed record ArcWorkflowNode(
    string Id,
    string Title,
    float X,
    float Y,
    float Width = 176f,
    float Height = 72f,
    string? Subtitle = null,
    ArcIconName Icon = ArcIconName.Box,
    ArcWorkflowNodeKind Kind = ArcWorkflowNodeKind.Default,
    ArcStatus Status = ArcStatus.Default,
    string? Badge = null);

/// <summary>Immutable directed edge descriptor connecting two workflow nodes via a GPU cubic Bezier curve.</summary>
public sealed record ArcWorkflowEdge(
    string Id,
    string SourceNodeId,
    string TargetNodeId,
    string? Label = null,
    bool Animated = false,
    ColorRgba? Color = null);

/// <summary>
/// Zero-reflection GPU vector geometry &amp; DAG auto-layout helper shared by
/// <see cref="ArcWorkflowCanvas"/> and <see cref="ArcWorkflowMinimap"/>.
/// </summary>
internal static class ArcWorkflowVectorHelper
{
    private const float Kappa = 0.55228475f;
    private const float DefaultNodeWidth = 176f;
    private const float DefaultNodeHeight = 72f;

    public static float SanitizeDimension(float value, float fallback, float minValue = 32f)
        => float.IsFinite(value) && value >= minValue ? value : fallback;

    public static float SanitizeZoom(float zoom)
        => float.IsFinite(zoom) ? Math.Clamp(zoom, 0.25f, 2.5f) : 1.0f;

    public static float SanitizeCoordinate(float value)
        => float.IsFinite(value) ? value : 0f;

    public static float ResolveNodeWidth(ArcWorkflowNode node)
        => float.IsFinite(node.Width) && node.Width >= 60f ? node.Width : DefaultNodeWidth;

    public static float ResolveNodeHeight(ArcWorkflowNode node)
        => float.IsFinite(node.Height) && node.Height >= 36f ? node.Height : DefaultNodeHeight;

    public static ColorRgba ResolveNodeAccent(ArcWorkflowNode node, in ArcWorkflowToken token)
    {
        if (node.Status != ArcStatus.Default)
        {
            return node.Status switch
            {
                ArcStatus.Success => token.SuccessColor,
                ArcStatus.Warning => token.WarningColor,
                ArcStatus.Danger => token.DangerColor,
                ArcStatus.Info => token.InfoColor,
                _ => token.AccentColor
            };
        }

        return node.Kind switch
        {
            ArcWorkflowNodeKind.Trigger => token.SuccessColor,
            ArcWorkflowNodeKind.Action => token.InfoColor,
            ArcWorkflowNodeKind.Condition => token.WarningColor,
            ArcWorkflowNodeKind.Output => token.AccentColor,
            _ => token.BorderStrongColor
        };
    }

    public static VectorPathLayer CreateFillLayer(
        VectorPath path,
        float viewBoxWidth,
        float viewBoxHeight,
        ColorRgba fillColor,
        ColorRgba? strokeColor = null,
        float strokeWidth = 0f,
        float opacity = 1f)
        => new(
            path,
            ViewBoxWidth: viewBoxWidth,
            ViewBoxHeight: viewBoxHeight,
            FillRgba: fillColor.Packed,
            UseCurrentColorForFill: false,
            StrokeRgba: strokeColor?.Packed ?? 0u,
            UseCurrentColorForStroke: false,
            StrokeWidth: strokeColor.HasValue ? strokeWidth : 0f,
            FillRule: VectorFillRule.NonZero,
            StrokeCap: VectorStrokeCap.Round,
            StrokeJoin: VectorStrokeJoin.Round,
            Opacity: Math.Clamp(opacity, 0f, 1f));

    public static VectorPathLayer CreateStrokeLayer(
        VectorPath path,
        float viewBoxWidth,
        float viewBoxHeight,
        ColorRgba strokeColor,
        float strokeWidth,
        float opacity = 1f)
        => new(
            path,
            ViewBoxWidth: viewBoxWidth,
            ViewBoxHeight: viewBoxHeight,
            FillRgba: 0u,
            UseCurrentColorForFill: false,
            StrokeRgba: strokeColor.Packed,
            UseCurrentColorForStroke: false,
            StrokeWidth: strokeWidth,
            FillRule: VectorFillRule.NonZero,
            StrokeCap: VectorStrokeCap.Round,
            StrokeJoin: VectorStrokeJoin.Round,
            Opacity: Math.Clamp(opacity, 0f, 1f));

    public static void AppendRoundedRect(VectorPathBuilder builder, float x, float y, float width, float height, float radius)
    {
        if (width <= 0.01f || height <= 0.01f) return;

        var r = Math.Clamp(radius, 0f, MathF.Min(width, height) * 0.5f);
        var x2 = x + width;
        var y2 = y + height;
        if (r <= 0.05f)
        {
            builder.MoveTo(x, y).LineTo(x2, y).LineTo(x2, y2).LineTo(x, y2).Close();
            return;
        }

        var k = r * Kappa;
        builder.MoveTo(x + r, y)
            .LineTo(x2 - r, y)
            .CubicTo(x2 - r + k, y, x2, y + r - k, x2, y + r)
            .LineTo(x2, y2 - r)
            .CubicTo(x2, y2 - r + k, x2 - r + k, y2, x2 - r, y2)
            .LineTo(x + r, y2)
            .CubicTo(x + r - k, y2, x, y2 - r + k, x, y2 - r)
            .LineTo(x, y + r)
            .CubicTo(x, y + r - k, x + r - k, y, x + r, y)
            .Close();
    }

    public static void AppendCircle(VectorPathBuilder builder, float cx, float cy, float radius)
    {
        if (radius <= 0.01f || !float.IsFinite(radius)) return;
        var k = radius * Kappa;
        builder.MoveTo(cx + radius, cy)
            .CubicTo(cx + radius, cy + k, cx + k, cy + radius, cx, cy + radius)
            .CubicTo(cx - k, cy + radius, cx - radius, cy + k, cx - radius, cy)
            .CubicTo(cx - radius, cy - k, cx - k, cy - radius, cx, cy - radius)
            .CubicTo(cx + k, cy - radius, cx + radius, cy - k, cx + radius, cy)
            .Close();
    }

    public static void AppendArrowHead(
        VectorPathBuilder builder,
        float tipX,
        float tipY,
        float dirX,
        float dirY,
        float size)
    {
        var mag = MathF.Sqrt(dirX * dirX + dirY * dirY);
        if (mag <= 0.001f) return;
        var ux = dirX / mag;
        var uy = dirY / mag;
        var px = -uy;
        var py = ux;

        var baseX = tipX - ux * size;
        var baseY = tipY - uy * size;
        var half = size * 0.52f;
        builder.MoveTo(tipX, tipY)
            .LineTo(baseX + px * half, baseY + py * half)
            .LineTo(baseX - px * half, baseY - py * half)
            .Close();
    }

    /// <summary>
    /// Computes deterministic left-to-right layered DAG positions using Kahn topological sorting
    /// with safe fallback placement for cyclic components.
    /// </summary>
    public static ArcWorkflowNode[] AutoArrangeNodes(
        IReadOnlyList<ArcWorkflowNode> nodes,
        IReadOnlyList<ArcWorkflowEdge>? edges)
    {
        var count = nodes.Count;
        if (count == 0) return Array.Empty<ArcWorkflowNode>();

        var indexById = new Dictionary<string, int>(count, StringComparer.Ordinal);
        for (var i = 0; i < count; i++)
        {
            if (!string.IsNullOrEmpty(nodes[i].Id) && !indexById.ContainsKey(nodes[i].Id))
            {
                indexById[nodes[i].Id] = i;
            }
        }

        var inDegree = new int[count];
        var outgoing = new List<int>[count];
        for (var i = 0; i < count; i++) outgoing[i] = new List<int>(2);

        if (edges is not null)
        {
            for (var i = 0; i < edges.Count; i++)
            {
                var e = edges[i];
                if (indexById.TryGetValue(e.SourceNodeId, out var src)
                    && indexById.TryGetValue(e.TargetNodeId, out var dst)
                    && src != dst)
                {
                    outgoing[src].Add(dst);
                    inDegree[dst]++;
                }
            }
        }

        var layer = new int[count];
        var visited = new bool[count];
        var queue = new Queue<int>(count);
        for (var i = 0; i < count; i++)
        {
            if (inDegree[i] == 0)
            {
                queue.Enqueue(i);
            }
        }

        var maxLayer = 0;
        while (queue.Count > 0)
        {
            var u = queue.Dequeue();
            visited[u] = true;
            var nextLayer = layer[u] + 1;
            var outs = outgoing[u];
            for (var i = 0; i < outs.Count; i++)
            {
                var v = outs[i];
                if (nextLayer > layer[v])
                {
                    layer[v] = nextLayer;
                    if (nextLayer > maxLayer) maxLayer = nextLayer;
                }
                inDegree[v]--;
                if (inDegree[v] == 0)
                {
                    queue.Enqueue(v);
                }
            }
        }

        // Handle any cyclic nodes deterministically
        for (var i = 0; i < count; i++)
        {
            if (!visited[i])
            {
                if (layer[i] > maxLayer) maxLayer = layer[i];
            }
        }

        var buckets = new List<int>[maxLayer + 1];
        for (var i = 0; i < buckets.Length; i++) buckets[i] = new List<int>(4);
        for (var i = 0; i < count; i++)
        {
            buckets[layer[i]].Add(i);
        }

        const float startX = 40f;
        const float startY = 40f;
        const float colGap = 72f;
        const float rowGap = 36f;

        var arranged = new ArcWorkflowNode[count];
        var cursorX = startX;
        for (var col = 0; col < buckets.Length; col++)
        {
            var bucket = buckets[col];
            if (bucket.Count == 0) continue;

            var maxColWidth = DefaultNodeWidth;
            var cursorY = startY;
            for (var r = 0; r < bucket.Count; r++)
            {
                var idx = bucket[r];
                var n = nodes[idx];
                var w = ResolveNodeWidth(n);
                var h = ResolveNodeHeight(n);
                if (w > maxColWidth) maxColWidth = w;
                arranged[idx] = n with { X = cursorX, Y = cursorY };
                cursorY += h + rowGap;
            }
            cursorX += maxColWidth + colGap;
        }

        return arranged;
    }

    public static (float MinX, float MinY, float MaxX, float MaxY) ComputeWorldBounds(
        IReadOnlyList<ArcWorkflowNode>? nodes,
        float canvasWidth,
        float canvasHeight,
        float panX,
        float panY,
        float zoom)
    {
        var z = SanitizeZoom(zoom);
        var vpMinX = -panX / z;
        var vpMinY = -panY / z;
        var vpMaxX = vpMinX + canvasWidth / z;
        var vpMaxY = vpMinY + canvasHeight / z;

        var minX = vpMinX;
        var minY = vpMinY;
        var maxX = vpMaxX;
        var maxY = vpMaxY;

        if (nodes is not null)
        {
            for (var i = 0; i < nodes.Count; i++)
            {
                var n = nodes[i];
                var nx = SanitizeCoordinate(n.X);
                var ny = SanitizeCoordinate(n.Y);
                var nw = ResolveNodeWidth(n);
                var nh = ResolveNodeHeight(n);
                if (nx < minX) minX = nx;
                if (ny < minY) minY = ny;
                if (nx + nw > maxX) maxX = nx + nw;
                if (ny + nh > maxY) maxY = ny + nh;
            }
        }

        const float pad = 48f;
        return (minX - pad, minY - pad, maxX + pad, maxY + pad);
    }
}
