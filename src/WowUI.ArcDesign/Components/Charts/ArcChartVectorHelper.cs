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

    /// <summary>
    /// Appends a smooth circular arc specified in radians (max 90 deg per cubic Bezier segment),
    /// supporting both clockwise (<paramref name="sweepRad"/> &gt; 0) and counter-clockwise (<paramref name="sweepRad"/> &lt; 0) winding.
    /// </summary>
    public static void AppendArcRadians(
        VectorPathBuilder builder,
        float cx,
        float cy,
        float radius,
        float startRad,
        float sweepRad,
        bool moveToFirst)
    {
        if (radius <= 0.001f || !float.IsFinite(radius))
        {
            return;
        }

        var x0 = cx + (radius * MathF.Cos(startRad));
        var y0 = cy + (radius * MathF.Sin(startRad));
        if (moveToFirst)
        {
            builder.MoveTo(x0, y0);
        }

        if (MathF.Abs(sweepRad) < 1e-4f)
        {
            return;
        }

        const float halfPi = MathF.PI * 0.5f;
        var segments = Math.Max(1, (int)MathF.Ceiling(MathF.Abs(sweepRad) / halfPi));
        var delta = sweepRad / segments;
        var k = (4f / 3f) * MathF.Tan(delta * 0.25f);

        for (var i = 0; i < segments; i++)
        {
            var theta1 = startRad + (i * delta);
            var theta2 = theta1 + delta;
            var cos1 = MathF.Cos(theta1);
            var sin1 = MathF.Sin(theta1);
            var cos2 = MathF.Cos(theta2);
            var sin2 = MathF.Sin(theta2);

            var p1x = cx + (radius * cos1);
            var p1y = cy + (radius * sin1);
            var p2x = cx + (radius * cos2);
            var p2y = cy + (radius * sin2);

            var c1x = p1x - (k * radius * sin1);
            var c1y = p1y + (k * radius * cos1);
            var c2x = p2x + (k * radius * sin2);
            var c2y = p2y - (k * radius * cos2);

            builder.CubicTo(c1x, c1y, c2x, c2y, p2x, p2y);
        }
    }

    /// <summary>
    /// Appends a closed annular ring sector (or solid pie wedge when <paramref name="innerRadius"/> &lt;= 0.5)
    /// featuring constant-pixel parallel divider walls (<paramref name="gapPx"/>) and G1 tangent-continuous
    /// rounded corner fillets (<paramref name="cornerRadiusPx"/>) in Arc Design style.
    /// </summary>
    public static void AppendAnnularSector(
        VectorPathBuilder builder,
        float cx,
        float cy,
        float innerRadius,
        float outerRadius,
        float startAngleDeg,
        float sweepAngleDeg,
        float gapPx = 0f,
        float cornerRadiusPx = 0f)
    {
        if (outerRadius <= 0.1f
            || !float.IsFinite(cx)
            || !float.IsFinite(cy)
            || !float.IsFinite(outerRadius)
            || !float.IsFinite(startAngleDeg)
            || !float.IsFinite(sweepAngleDeg)
            || MathF.Abs(sweepAngleDeg) < 0.05f)
        {
            return;
        }

        var inner = float.IsFinite(innerRadius) ? Math.Clamp(innerRadius, 0f, outerRadius - 0.5f) : 0f;

        // Full 360-degree seamless disc or hollow ring (zero 12-o'clock seam).
        if (MathF.Abs(sweepAngleDeg) >= 359.95f)
        {
            AppendCircle(builder, cx, cy, outerRadius);
            if (inner > 0.5f)
            {
                AppendArcRadians(builder, cx, cy, inner, -MathF.PI * 0.5f, -MathF.PI * 2f, moveToFirst: true);
                builder.Close();
            }
            return;
        }

        var normStartDeg = sweepAngleDeg >= 0f ? startAngleDeg : startAngleDeg + sweepAngleDeg;
        var normSweepDeg = Math.Clamp(MathF.Abs(sweepAngleDeg), 0.05f, 359.95f);
        const float degToRad = MathF.PI / 180f;
        var theta0 = normStartDeg * degToRad;
        var sweepRad = normSweepDeg * degToRad;
        var theta1 = theta0 + sweepRad;

        var cos0 = MathF.Cos(theta0);
        var sin0 = MathF.Sin(theta0);
        var cos1 = MathF.Cos(theta1);
        var sin1 = MathF.Sin(theta1);

        // Unit clockwise tangent vectors t(theta) = (-sin(theta), cos(theta)).
        var t0x = -sin0;
        var t0y = cos0;
        var t1x = -sin1;
        var t1y = cos1;

        var h = float.IsFinite(gapPx) ? MathF.Max(0f, gapPx * 0.5f) : 0f;
        var targetCorner = float.IsFinite(cornerRadiusPx) ? MathF.Max(0f, cornerRadiusPx) : 0f;

        // Solid pie wedge when innerRadius <= 0.5 px.
        if (inner <= 0.5f)
        {
            h = MathF.Min(h, outerRadius * 0.25f);
            if (sweepRad < MathF.PI)
            {
                h = MathF.Min(h, outerRadius * 0.35f * MathF.Sin(sweepRad * 0.5f));
            }
            else if (sweepRad > (MathF.PI * 2f) - 0.25f)
            {
                h = MathF.Min(h, outerRadius * 0.25f * MathF.Sin(((MathF.PI * 2f) - sweepRad) * 0.5f));
            }

            var rOutPie = MathF.Min(targetCorner, outerRadius * 0.22f);
            rOutPie = MathF.Min(rOutPie, MathF.Max(0f, (outerRadius - h) * 0.45f));
            if (sweepRad < MathF.PI)
            {
                var sLim = MathF.Sin(sweepRad * 0.42f);
                rOutPie = MathF.Min(rOutPie, MathF.Max(0f, ((sLim * outerRadius) - h) / (1f + sLim)));
            }

            var apexDist = h > 1e-4f ? (h / MathF.Max(0.05f, MathF.Sin(sweepRad * 0.5f))) : 0f;
            var dOutPie = ComputeRadialWallDistance(outerRadius - rOutPie, h + rOutPie);
            if (dOutPie <= apexDist + 0.5f)
            {
                rOutPie = 0f;
                dOutPie = ComputeRadialWallDistance(outerRadius, h);
            }

            var midRad = theta0 + (sweepRad * 0.5f);
            var apexX = cx + (apexDist * MathF.Cos(midRad));
            var apexY = cy + (apexDist * MathF.Sin(midRad));
            var w0x = cx + (dOutPie * cos0) + (h * t0x);
            var w0y = cy + (dOutPie * sin0) + (h * t0y);
            var w1x = cx + (dOutPie * cos1) - (h * t1x);
            var w1y = cy + (dOutPie * sin1) - (h * t1y);

            var betaOutPie = MathF.Asin(Math.Clamp((h + rOutPie) / MathF.Max(1e-4f, outerRadius - rOutPie), 0f, 0.9999f));
            builder.MoveTo(apexX, apexY).LineTo(w0x, w0y);

            if (rOutPie > 0.05f)
            {
                var f0x = cx + (dOutPie * cos0) + ((h + rOutPie) * t0x);
                var f0y = cy + (dOutPie * sin0) + ((h + rOutPie) * t0y);
                AppendArcRadians(builder, f0x, f0y, rOutPie, theta0 - (MathF.PI * 0.5f), (MathF.PI * 0.5f) + betaOutPie, moveToFirst: false);
            }

            var outerSweepPie = MathF.Max(0f, sweepRad - (2f * betaOutPie));
            AppendArcRadians(builder, cx, cy, outerRadius, theta0 + betaOutPie, outerSweepPie, moveToFirst: false);

            if (rOutPie > 0.05f)
            {
                var f1x = cx + (dOutPie * cos1) - ((h + rOutPie) * t1x);
                var f1y = cy + (dOutPie * sin1) - ((h + rOutPie) * t1y);
                AppendArcRadians(builder, f1x, f1y, rOutPie, theta1 - betaOutPie, (MathF.PI * 0.5f) + betaOutPie, moveToFirst: false);
            }
            else
            {
                builder.LineTo(w1x, w1y);
            }

            builder.Close();
            return;
        }

        // True hollow annular sector with constant-width parallel walls and 4 G1-continuous corner fillets.
        var thickness = outerRadius - inner;
        h = MathF.Min(h, inner * 0.42f);
        if (sweepRad < MathF.PI)
        {
            h = MathF.Min(h, inner * 0.36f * MathF.Sin(sweepRad * 0.5f));
        }

        var rOut = Math.Clamp(targetCorner, 0f, MathF.Min(thickness * 0.28f, MathF.Max(0f, (outerRadius - h) * 0.45f)));
        var rIn = Math.Clamp(targetCorner * 0.82f, 0f, thickness * 0.22f);
        if (sweepRad < MathF.PI)
        {
            var sLim = MathF.Sin(sweepRad * 0.42f);
            rOut = MathF.Min(rOut, MathF.Max(0f, ((sLim * outerRadius) - h) / (1f + sLim)));
            if (sLim < 0.98f)
            {
                rIn = MathF.Min(rIn, MathF.Max(0f, ((sLim * inner) - h) / (1f - sLim)));
            }
        }

        var dOut = ComputeRadialWallDistance(outerRadius - rOut, h + rOut);
        var dIn = ComputeRadialWallDistance(inner + rIn, h + rIn);
        if (dOut < dIn + 0.1f)
        {
            var scale = Math.Clamp((thickness * 0.35f) / MathF.Max(0.1f, rOut + rIn), 0f, 1f);
            rOut *= scale;
            rIn *= scale;
            dOut = ComputeRadialWallDistance(outerRadius - rOut, h + rOut);
            dIn = ComputeRadialWallDistance(inner + rIn, h + rIn);
            if (dOut < dIn)
            {
                rOut = 0f;
                rIn = 0f;
                dOut = ComputeRadialWallDistance(outerRadius, h);
                dIn = ComputeRadialWallDistance(inner, h);
            }
        }

        var betaOut = MathF.Asin(Math.Clamp((h + rOut) / MathF.Max(1e-4f, outerRadius - rOut), 0f, 0.9999f));
        var betaIn = MathF.Asin(Math.Clamp((h + rIn) / MathF.Max(1e-4f, inner + rIn), 0f, 0.9999f));

        var w0InX = cx + (dIn * cos0) + (h * t0x);
        var w0InY = cy + (dIn * sin0) + (h * t0y);
        var w0OutX = cx + (dOut * cos0) + (h * t0x);
        var w0OutY = cy + (dOut * sin0) + (h * t0y);

        var w1OutX = cx + (dOut * cos1) - (h * t1x);
        var w1OutY = cy + (dOut * sin1) - (h * t1y);
        var w1InX = cx + (dIn * cos1) - (h * t1x);
        var w1InY = cy + (dIn * sin1) - (h * t1y);

        // 1. Start straight parallel wall (inner -> outer)
        builder.MoveTo(w0InX, w0InY);
        builder.LineTo(w0OutX, w0OutY);

        // 2. Outer-start corner fillet
        if (rOut > 0.05f)
        {
            var f0OutX = cx + (dOut * cos0) + ((h + rOut) * t0x);
            var f0OutY = cy + (dOut * sin0) + ((h + rOut) * t0y);
            AppendArcRadians(builder, f0OutX, f0OutY, rOut, theta0 - (MathF.PI * 0.5f), (MathF.PI * 0.5f) + betaOut, moveToFirst: false);
        }

        // 3. Outer circular arc (clockwise)
        var outerSweep = MathF.Max(0f, sweepRad - (2f * betaOut));
        AppendArcRadians(builder, cx, cy, outerRadius, theta0 + betaOut, outerSweep, moveToFirst: false);

        // 4. Outer-end corner fillet
        if (rOut > 0.05f)
        {
            var f1OutX = cx + (dOut * cos1) - ((h + rOut) * t1x);
            var f1OutY = cy + (dOut * sin1) - ((h + rOut) * t1y);
            AppendArcRadians(builder, f1OutX, f1OutY, rOut, theta1 - betaOut, (MathF.PI * 0.5f) + betaOut, moveToFirst: false);
        }
        else
        {
            builder.LineTo(w1OutX, w1OutY);
        }

        // 5. End straight parallel wall (outer -> inner)
        builder.LineTo(w1InX, w1InY);

        // 6. Inner-end corner fillet
        if (rIn > 0.05f)
        {
            var f1InX = cx + (dIn * cos1) - ((h + rIn) * t1x);
            var f1InY = cy + (dIn * sin1) - ((h + rIn) * t1y);
            AppendArcRadians(builder, f1InX, f1InY, rIn, theta1 + (MathF.PI * 0.5f), (MathF.PI * 0.5f) - betaIn, moveToFirst: false);
        }

        // 7. Inner circular arc (counter-clockwise)
        var innerSweep = MathF.Max(0f, sweepRad - (2f * betaIn));
        AppendArcRadians(builder, cx, cy, inner, theta1 - betaIn, -innerSweep, moveToFirst: false);

        // 8. Inner-start corner fillet closing back to w0In
        if (rIn > 0.05f)
        {
            var f0InX = cx + (dIn * cos0) + ((h + rIn) * t0x);
            var f0InY = cy + (dIn * sin0) + ((h + rIn) * t0y);
            AppendArcRadians(builder, f0InX, f0InY, rIn, theta0 + betaIn - MathF.PI, (MathF.PI * 0.5f) - betaIn, moveToFirst: false);
        }

        builder.Close();
    }

    public static VectorPathLayer CreateAnnularSectorLayer(
        float cx,
        float cy,
        float innerRadius,
        float outerRadius,
        float startAngleDeg,
        float sweepAngleDeg,
        float viewBoxWidth,
        float viewBoxHeight,
        ColorRgba fillColor,
        float gapPx = 0f,
        float cornerRadiusPx = 0f,
        float opacity = 1f,
        ColorRgba? strokeColor = null,
        float strokeWidth = 0f)
    {
        var builder = new VectorPathBuilder(20);
        AppendAnnularSector(builder, cx, cy, innerRadius, outerRadius, startAngleDeg, sweepAngleDeg, gapPx, cornerRadiusPx);
        return CreateFillLayer(builder.Build(), viewBoxWidth, viewBoxHeight, fillColor, strokeColor, strokeWidth, opacity);
    }

    private static float ComputeRadialWallDistance(float radius, float offset)
    {
        var diffSq = (radius * radius) - (offset * offset);
        return diffSq > 0f ? MathF.Sqrt(diffSq) : 0f;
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
            var angle = start + (i * step);
            var px = cx + (MathF.Cos(angle) * r);
            var py = cy + (MathF.Sin(angle) * r);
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
        var dist = MathF.Sqrt((dx * dx) + (dy * dy));
        if (dist <= 0.01f || !float.IsFinite(dist)) return;

        var ux = dx / dist;
        var uy = dy / dist;
        var step = MathF.Max(1.5f, dashLength + gapLength);
        var dash = MathF.Max(0.5f, dashLength);
        for (var d = 0f; d < dist; d += step)
        {
            var end = MathF.Min(dist, d + dash);
            builder.MoveTo(x1 + (ux * d), y1 + (uy * d))
                .LineTo(x1 + (ux * end), y1 + (uy * end));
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
        var mag = MathF.Sqrt((dirX * dirX) + (dirY * dirY));
        if (mag <= 0.001f) return;
        var ux = dirX / mag;
        var uy = dirY / mag;
        var px = -uy;
        var py = ux;

        var baseX = tipX - (ux * size);
        var baseY = tipY - (uy * size);
        var half = size * 0.52f;
        builder.MoveTo(tipX, tipY)
            .LineTo(baseX + (px * half), baseY + (py * half))
            .LineTo(baseX - (px * half), baseY - (py * half))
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

            var c1x = p1.X + ((p2.X - p0.X) * tension);
            var c1y = p1.Y + ((p2.Y - p0.Y) * tension);
            var c2x = p2.X - ((p3.X - p1.X) * tension);
            var c2y = p2.Y - ((p3.Y - p1.Y) * tension);
            builder.CubicTo(c1x, c1y, c2x, c2y, p2.X, p2.Y);
        }
    }
}
