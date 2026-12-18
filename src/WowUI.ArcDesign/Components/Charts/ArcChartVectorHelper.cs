using System.Globalization;
using WowUI.Style;

namespace WowUI.ArcDesign;

/// <summary>
/// Zero-reflection GPU vector geometry helper shared by Arc Design Charts and Illustrations.
/// Builds immutable <see cref="VectorPath"/> and <see cref="VectorPathLayer"/> primitives mapped cleanly
/// to each canvas viewBox.
/// </summary>
internal static class ArcChartVectorHelper
{
    private const float Kappa = 0.55228475f; // 4/3 * tan(pi/8)

    public static double Sanitize(double value) => double.IsFinite(value) ? value : 0.0;

    public static float SanitizeDimension(float value, float fallback, float minValue = 16f)
        => float.IsFinite(value) && value >= minValue ? value : fallback;

    public static ColorRgba ResolvePointColor(ArcChartPoint point, int index, in ArcChartToken token)
        => point.Color ?? token.ResolveSeriesColor(index);

    public static ColorRgba ResolveSeriesColor(ArcChartSeries series, int index, in ArcChartToken token)
        => series.Color ?? token.ResolveSeriesColor(index);

    public static ColorRgba ResolveSlopeColor(ArcSlopeItem item, int index, in ArcChartToken token)
        => item.Color ?? token.ResolveSeriesColor(index);

    public static string FormatCompact(double value)
    {
        var v = Sanitize(value);
        var abs = Math.Abs(v);
        if (abs >= 1_000_000_000.0)
        {
            return (v / 1_000_000_000.0).ToString("0.#", CultureInfo.InvariantCulture) + "B";
        }
        if (abs >= 1_000_000.0)
        {
            return (v / 1_000_000.0).ToString("0.#", CultureInfo.InvariantCulture) + "M";
        }
        if (abs >= 10_000.0)
        {
            return (v / 1_000.0).ToString("0.#", CultureInfo.InvariantCulture) + "K";
        }
        if (Math.Abs(v - Math.Round(v)) < 0.005)
        {
            return Math.Round(v).ToString("0", CultureInfo.InvariantCulture);
        }
        return v.ToString("0.##", CultureInfo.InvariantCulture);
    }

    public static string FormatPercent(double ratio)
    {
        var pct = Math.Clamp(Sanitize(ratio) * 100.0, 0.0, 100.0);
        return pct.ToString("0.#", CultureInfo.InvariantCulture) + "%";
    }

    public static VectorPathLayer CreateFillLayer(
        VectorPath path,
        float viewBoxWidth,
        float viewBoxHeight,
        ColorRgba fillColor,
        ColorRgba? strokeColor = null,
        float strokeWidth = 0f,
        float opacity = 1f,
        VectorFillRule fillRule = VectorFillRule.NonZero)
        => new(
            path,
            ViewBoxWidth: viewBoxWidth,
            ViewBoxHeight: viewBoxHeight,
            FillRgba: fillColor.Packed,
            UseCurrentColorForFill: false,
            StrokeRgba: strokeColor?.Packed ?? 0u,
            UseCurrentColorForStroke: false,
            StrokeWidth: strokeColor.HasValue ? strokeWidth : 0f,
            FillRule: fillRule,
            StrokeCap: VectorStrokeCap.Round,
            StrokeJoin: VectorStrokeJoin.Round,
            Opacity: Math.Clamp(opacity, 0f, 1f));

    public static VectorPathLayer CreateStrokeLayer(
        VectorPath path,
        float viewBoxWidth,
        float viewBoxHeight,
        ColorRgba strokeColor,
        float strokeWidth,
        float opacity = 1f,
        VectorStrokeCap cap = VectorStrokeCap.Round,
        VectorStrokeJoin join = VectorStrokeJoin.Round)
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
            StrokeCap: cap,
            StrokeJoin: join,
            Opacity: Math.Clamp(opacity, 0f, 1f));

    public static void AppendRoundedRect(VectorPathBuilder builder, float x, float y, float width, float height, float radius)
    {
        if (width <= 0.01f || height <= 0.01f) return;

        var r = Math.Clamp(radius, 0f, MathF.Min(width, height) * 0.5f);
        var x2 = x + width;
        var y2 = y + height;
        if (r <= 0.05f)
        {
            builder.MoveTo(x, y)
                .LineTo(x2, y)
                .LineTo(x2, y2)
                .LineTo(x, y2)
                .Close();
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

    public static void AppendTopRoundedRect(VectorPathBuilder builder, float x, float y, float width, float height, float radius)
    {
        if (width <= 0.01f || height <= 0.01f) return;

        var r = Math.Clamp(radius, 0f, MathF.Min(width * 0.5f, height));
        var x2 = x + width;
        var y2 = y + height;
        if (r <= 0.05f)
        {
            builder.MoveTo(x, y)
                .LineTo(x2, y)
                .LineTo(x2, y2)
                .LineTo(x, y2)
                .Close();
            return;
        }

        var k = r * Kappa;
        builder.MoveTo(x + r, y)
            .LineTo(x2 - r, y)
            .CubicTo(x2 - r + k, y, x2, y + r - k, x2, y + r)
            .LineTo(x2, y2)
            .LineTo(x, y2)
            .LineTo(x, y + r)
            .CubicTo(x, y + r - k, x + r - k, y, x + r, y)
            .Close();
    }

    public static void AppendRightRoundedRect(VectorPathBuilder builder, float x, float y, float width, float height, float radius)
    {
        if (width <= 0.01f || height <= 0.01f) return;

        var r = Math.Clamp(radius, 0f, MathF.Min(width, height * 0.5f));
        var x2 = x + width;
        var y2 = y + height;
        if (r <= 0.05f)
        {
            builder.MoveTo(x, y)
                .LineTo(x2, y)
                .LineTo(x2, y2)
                .LineTo(x, y2)
                .Close();
            return;
        }

        var k = r * Kappa;
        builder.MoveTo(x, y)
            .LineTo(x2 - r, y)
            .CubicTo(x2 - r + k, y, x2, y + r - k, x2, y + r)
            .LineTo(x2, y2 - r)
            .CubicTo(x2, y2 - r + k, x2 - r + k, y2, x2 - r, y2)
            .LineTo(x, y2)
            .Close();
    }

    public static void AppendSelectiveRoundedRect(
        VectorPathBuilder builder,
        float x,
        float y,
        float width,
        float height,
        float leftRadius,
        float rightRadius)
    {
        if (width <= 0.01f || height <= 0.01f) return;

        var maxR = MathF.Min(width * 0.5f, height * 0.5f);
        var rl = Math.Clamp(leftRadius, 0f, maxR);
        var rr = Math.Clamp(rightRadius, 0f, maxR);
        var x2 = x + width;
        var y2 = y + height;

        if (rl <= 0.05f && rr <= 0.05f)
        {
            builder.MoveTo(x, y).LineTo(x2, y).LineTo(x2, y2).LineTo(x, y2).Close();
            return;
        }

        var kl = rl * Kappa;
        var kr = rr * Kappa;

        builder.MoveTo(x + rl, y);
        builder.LineTo(x2 - rr, y);
        if (rr > 0.05f)
        {
            builder.CubicTo(x2 - rr + kr, y, x2, y + rr - kr, x2, y + rr);
            builder.LineTo(x2, y2 - rr);
            builder.CubicTo(x2, y2 - rr + kr, x2 - rr + kr, y2, x2 - rr, y2);
        }
        else
        {
            builder.LineTo(x2, y2);
        }

        builder.LineTo(x + rl, y2);
        if (rl > 0.05f)
        {
            builder.CubicTo(x + rl - kl, y2, x, y2 - rl + kl, x, y2 - rl);
            builder.LineTo(x, y + rl);
            builder.CubicTo(x, y + rl - kl, x + rl - kl, y, x + rl, y);
        }
        else
        {
            builder.LineTo(x, y);
        }

        builder.Close();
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

    public static void AppendDiamond(VectorPathBuilder builder, float cx, float cy, float radius)
    {
        if (radius <= 0.01f || !float.IsFinite(radius)) return;
        builder.MoveTo(cx, cy - radius)
            .LineTo(cx + radius, cy)
            .LineTo(cx, cy + radius)
            .LineTo(cx - radius, cy)
            .Close();
    }

    public static void AppendStar(VectorPathBuilder builder, float cx, float cy, float outerRadius, float innerRadius, int points = 5)
    {
        var count = Math.Max(3, points);
        var step = MathF.PI / count;
        var start = -MathF.PI * 0.5f;
        for (var i = 0; i < count * 2; i++)
        {
            var r = (i & 1) == 0 ? outerRadius : innerRadius;
            var angle = start + i * step;
            var px = cx + MathF.Cos(angle) * r;
            var py = cy + MathF.Sin(angle) * r;
            if (i == 0) builder.MoveTo(px, py);
            else builder.LineTo(px, py);
        }
        builder.Close();
    }

    public static void AppendDashedLine(
        VectorPathBuilder builder,
        float x1,
        float y1,
        float x2,
        float y2,
        float dashLength = 4f,
        float gapLength = 3f)
    {
        var dx = x2 - x1;
        var dy = y2 - y1;
        var dist = MathF.Sqrt(dx * dx + dy * dy);
        if (dist <= 0.01f || !float.IsFinite(dist)) return;

        var ux = dx / dist;
        var uy = dy / dist;
        var step = MathF.Max(1.5f, dashLength + gapLength);
        var dash = MathF.Max(0.5f, dashLength);
        for (var d = 0f; d < dist; d += step)
        {
            var end = MathF.Min(dist, d + dash);
            builder.MoveTo(x1 + ux * d, y1 + uy * d)
                .LineTo(x1 + ux * end, y1 + uy * end);
        }
    }

    public static void AppendArrowHead(
        VectorPathBuilder builder,
        float tipX,
        float tipY,
        float dirX,
        float dirY,
        float size = 6f)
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

    /// <summary>Appends a smooth Catmull-Rom cubic Bezier spline through <paramref name="points"/>.</summary>
    public static void AppendSmoothSpline(
        VectorPathBuilder builder,
        ReadOnlySpan<(float X, float Y)> points,
        bool moveToFirst = true,
        float tension = 0.2f)
    {
        if (points.Length == 0) return;
        if (moveToFirst)
        {
            builder.MoveTo(points[0].X, points[0].Y);
        }
        else
        {
            builder.LineTo(points[0].X, points[0].Y);
        }

        if (points.Length == 1) return;
        if (points.Length == 2)
        {
            builder.LineTo(points[1].X, points[1].Y);
            return;
        }

        for (var i = 0; i < points.Length - 1; i++)
        {
            var p0 = points[i > 0 ? i - 1 : i];
            var p1 = points[i];
            var p2 = points[i + 1];
            var p3 = points[i + 2 < points.Length ? i + 2 : i + 1];

            var c1x = p1.X + (p2.X - p0.X) * tension;
            var c1y = p1.Y + (p2.Y - p0.Y) * tension;
            var c2x = p2.X - (p3.X - p1.X) * tension;
            var c2y = p2.Y - (p3.Y - p1.Y) * tension;
            builder.CubicTo(c1x, c1y, c2x, c2y, p2.X, p2.Y);
        }
    }
}
