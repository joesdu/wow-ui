using System.Globalization;
using WowUI.Style;

namespace WowUI.ArcDesign;

/// <summary>
/// Zero-reflection GPU vector geometry helper shared across Special Interactive &amp; Glass components
/// (<see cref="ArcHoloCard"/>, <see cref="ArcCelebrateButton"/>, <see cref="ArcPadlockToggle"/>,
/// <see cref="ArcActivityRings"/>, <see cref="ArcBranchGraph"/>, <see cref="ArcTimeDial"/>,
/// <see cref="ArcVoiceOrb"/>, and <see cref="ArcVoiceRecorder"/>).
/// </summary>
internal static class ArcSpecialVectorHelper
{
    private const float Kappa = 0.55228475f;

    public static double Sanitize(double value) => double.IsFinite(value) ? value : 0.0;

    public static float SanitizeFloat(float value, float fallback = 0f)
        => float.IsFinite(value) ? value : fallback;

    public static float SanitizeDimension(float value, float fallback, float minValue = 24f)
        => float.IsFinite(value) && value >= minValue ? value : fallback;

    public static double Clamp01(double value) => Math.Clamp(Sanitize(value), 0.0, 1.0);

    public static float Clamp01(float value) => Math.Clamp(SanitizeFloat(value, 0f), 0f, 1f);

    public static string FormatPercent(double ratio)
    {
        var pct = Math.Clamp(Sanitize(ratio) * 100.0, 0.0, 100.0);
        return pct.ToString("0", CultureInfo.InvariantCulture) + "%";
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

    public static void AppendRoundedRect(
        VectorPathBuilder builder,
        float x,
        float y,
        float width,
        float height,
        float radius)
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

    public static void AppendDiamond(VectorPathBuilder builder, float cx, float cy, float radius)
    {
        if (radius <= 0.01f || !float.IsFinite(radius)) return;
        builder.MoveTo(cx, cy - radius)
            .LineTo(cx + radius, cy)
            .LineTo(cx, cy + radius)
            .LineTo(cx - radius, cy)
            .Close();
    }

    public static void AppendStar(
        VectorPathBuilder builder,
        float cx,
        float cy,
        float outerRadius,
        float innerRadius,
        int points = 5)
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
}
