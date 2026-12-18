using WowUI.Style;

namespace WowUI.ArcDesign;

/// <summary>
/// Single labeled 1D distribution point rendered by <see cref="ArcBeeswarm"/>.
/// </summary>
public sealed record ArcBeeswarmPoint(
    string Label,
    double Value,
    string? Group = null,
    ColorRgba? Color = null);

/// <summary>
/// Computed collision-free screen-space circle position produced by <see cref="ArcBeeswarm"/>.
/// </summary>
public readonly record struct ArcBeeswarmLayoutDot(
    int Index,
    float X,
    float Y,
    float Radius);

/// <summary>
/// Single time-slice snapshot of ranked values rendered by <see cref="ArcRaceBarChart"/>.
/// </summary>
public sealed record ArcRaceFrame(
    string Label,
    IReadOnlyList<ArcChartPoint> Entries);

/// <summary>
/// Node block definition for <see cref="ArcSankeyFlow"/>.
/// </summary>
public sealed record ArcSankeyNode(
    string Id,
    string Label,
    int Column = 0,
    ColorRgba? Color = null);

/// <summary>
/// Directed weighted flow ribbon connecting two nodes in <see cref="ArcSankeyFlow"/>.
/// </summary>
public sealed record ArcSankeyLink(
    string SourceId,
    string TargetId,
    double Value,
    ColorRgba? Color = null);

/// <summary>
/// Recursive hierarchical tree node rendered as concentric rings in <see cref="ArcSunburst"/>.
/// </summary>
public sealed record ArcSunburstNode(
    string Label,
    double Value = 0.0,
    IReadOnlyList<ArcSunburstNode>? Children = null,
    ColorRgba? Color = null);

/// <summary>Internal keyed ranked-entry view item for <see cref="ArcRaceBarChart"/>.</summary>
internal readonly record struct ArcRaceBarLegendItem(
    int Rank,
    string Key,
    string Label,
    string ValueText,
    ColorRgba SwatchColor);

/// <summary>Internal keyed axis/node chip item for advanced chart legends and readouts.</summary>
internal readonly record struct ArcAdvancedChartChip(
    int Index,
    string Key,
    string Label,
    string ValueText,
    ColorRgba SwatchColor,
    bool Selected);

/// <summary>
/// Zero-reflection polar &amp; hashing geometry primitives complementing <see cref="ArcChartVectorHelper"/>
/// for <see cref="WowUI.ArcDesign"/> AdvancedCharts.
/// </summary>
internal static class ArcAdvancedChartGeometry
{
    public const float DegToRad = MathF.PI / 180f;
    public const float RadToDeg = 180f / MathF.PI;

    /// <summary>
    /// Appends a smooth cubic Bezier circular arc (max 90 deg per segment) from <paramref name="startRad"/>
    /// to <paramref name="endRad"/> in either clockwise or counterclockwise direction.
    /// </summary>
    public static void AppendCircularArc(
        VectorPathBuilder builder,
        float cx,
        float cy,
        float radius,
        float startRad,
        float endRad,
        bool moveToStart)
    {
        if (radius <= 0.01f || !float.IsFinite(radius) || !float.IsFinite(startRad) || !float.IsFinite(endRad))
        {
            return;
        }

        var x0 = cx + radius * MathF.Cos(startRad);
        var y0 = cy + radius * MathF.Sin(startRad);
        if (moveToStart)
        {
            builder.MoveTo(x0, y0);
        }
        else
        {
            builder.LineTo(x0, y0);
        }

        var sweep = endRad - startRad;
        if (MathF.Abs(sweep) < 1e-4f)
        {
            return;
        }

        var segments = Math.Max(1, (int)MathF.Ceiling(MathF.Abs(sweep) / (MathF.PI * 0.5f)));
        var delta = sweep / segments;
        var k = (4f / 3f) * MathF.Tan(delta * 0.25f);

        for (var i = 0; i < segments; i++)
        {
            var t1 = startRad + i * delta;
            var t2 = t1 + delta;
            var cos1 = MathF.Cos(t1);
            var sin1 = MathF.Sin(t1);
            var cos2 = MathF.Cos(t2);
            var sin2 = MathF.Sin(t2);

            var p1x = cx + radius * cos1;
            var p1y = cy + radius * sin1;
            var p2x = cx + radius * cos2;
            var p2y = cy + radius * sin2;

            var c1x = p1x - k * radius * sin1;
            var c1y = p1y + k * radius * cos1;
            var c2x = p2x + k * radius * sin2;
            var c2y = p2y - k * radius * cos2;

            builder.CubicTo(c1x, c1y, c2x, c2y, p2x, p2y);
        }
    }

    /// <summary>
    /// Appends a closed annular wedge sector between <paramref name="innerRadius"/> and <paramref name="outerRadius"/>
    /// spanning <paramref name="startRad"/> to <paramref name="endRad"/>.
    /// </summary>
    public static void AppendAnnularSector(
        VectorPathBuilder builder,
        float cx,
        float cy,
        float innerRadius,
        float outerRadius,
        float startRad,
        float endRad)
    {
        if (outerRadius <= 0.05f || outerRadius <= innerRadius || MathF.Abs(endRad - startRad) < 1e-4f)
        {
            return;
        }

        if (innerRadius <= 0.1f)
        {
            builder.MoveTo(cx, cy);
            AppendCircularArc(builder, cx, cy, outerRadius, startRad, endRad, moveToStart: false);
            builder.Close();
            return;
        }

        AppendCircularArc(builder, cx, cy, outerRadius, startRad, endRad, moveToStart: true);
        AppendCircularArc(builder, cx, cy, innerRadius, endRad, startRad, moveToStart: false);
        builder.Close();
    }

    /// <summary>Deterministic FNV-1a non-negative hash for stable palette color mapping.</summary>
    public static int StableHashIndex(string? text)
    {
        if (string.IsNullOrEmpty(text)) return 0;
        unchecked
        {
            var hash = 2166136261u;
            for (var i = 0; i < text.Length; i++)
            {
                hash ^= text[i];
                hash *= 16777619u;
            }
            return (int)(hash & 0x7FFFFFFFu);
        }
    }
}
