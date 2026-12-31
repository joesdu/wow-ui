using WowUI.Style;

namespace WowUI.AntDesign.Charts;

/// <summary>
/// Zero-reflection GPU vector geometry helper producing immutable <see cref="VectorPath"/> and
/// <see cref="VectorPathLayer"/> primitives (lines, Catmull-Rom smooth cubic splines, filled areas,
/// rounded rectangles, polygons, markers, annular arcs, Sankey Bezier ribbons, candlesticks,
/// violin density curves, and directed arrows) mapped 1:1 to canvas pixels.
/// </summary>
public static class ChartPathBuilder
{
    private const float Kappa = 0.55228475f; // 4/3 * tan(pi/8) for quarter-circle cubic approximation

    /// <summary>Creates a stroked polyline or Catmull-Rom smooth cubic spline layer.</summary>
    public static VectorPathLayer CreateLineLayer(
        ReadOnlySpan<(float X, float Y)> points,
        float viewBoxWidth,
        float viewBoxHeight,
        ColorRgba strokeColor,
        float strokeWidth = 2f,
        bool smooth = false,
        float opacity = 1f,
        VectorStrokeCap cap = VectorStrokeCap.Round,
        VectorStrokeJoin join = VectorStrokeJoin.Round)
    {
        var builder = new VectorPathBuilder(Math.Max(8, points.Length + 2));
        if (points.Length >= 2)
        {
            if (smooth && points.Length >= 3)
            {
                AppendSmoothSpline(builder, points, moveToFirst: true);
            }
            else
            {
                builder.MoveTo(points[0].X, points[0].Y);
                for (var i = 1; i < points.Length; i++)
                {
                    builder.LineTo(points[i].X, points[i].Y);
                }
            }
        }
        else if (points.Length == 1)
        {
            builder.MoveTo(points[0].X - 0.5f, points[0].Y);
            builder.LineTo(points[0].X + 0.5f, points[0].Y);
        }

        return MakeStrokedLayer(builder.Build(), viewBoxWidth, viewBoxHeight, strokeColor, strokeWidth, opacity, cap, join);
    }

    /// <summary>Creates a dashed straight line segment layer between two points.</summary>
    public static VectorPathLayer CreateDashedLineLayer(
        float x1,
        float y1,
        float x2,
        float y2,
        float viewBoxWidth,
        float viewBoxHeight,
        ColorRgba strokeColor,
        float strokeWidth = 1f,
        float dashLength = 4f,
        float gapLength = 3f,
        float opacity = 1f)
    {
        if (!float.IsFinite(x1) || !float.IsFinite(y1) || !float.IsFinite(x2) || !float.IsFinite(y2))
        {
            return MakeStrokedLayer(VectorPath.Empty, viewBoxWidth, viewBoxHeight, strokeColor, strokeWidth, opacity);
        }

        var dx = x2 - x1;
        var dy = y2 - y1;
        var dist = MathF.Sqrt((dx * dx) + (dy * dy));
        var builder = new VectorPathBuilder(16);
        if (!float.IsFinite(dist) || dist <= 0.001f)
        {
            return MakeStrokedLayer(VectorPath.Empty, viewBoxWidth, viewBoxHeight, strokeColor, strokeWidth, opacity);
        }

        var ux = dx / dist;
        var uy = dy / dist;
        var step = MathF.Max(1f, dashLength + gapLength);
        var dash = MathF.Max(0.5f, dashLength);
        var maxSegments = 4096;
        var segCount = 0;
        for (var pos = 0f; pos < dist && segCount < maxSegments; pos += step, segCount++)
        {
            var end = MathF.Min(dist, pos + dash);
            builder.MoveTo(x1 + (ux * pos), y1 + (uy * pos));
            builder.LineTo(x1 + (ux * end), y1 + (uy * end));
        }

        return MakeStrokedLayer(builder.Build(), viewBoxWidth, viewBoxHeight, strokeColor, strokeWidth, opacity, VectorStrokeCap.Butt);
    }

    /// <summary>Creates a closed filled area layer bounded between <paramref name="topPoints"/> and <paramref name="bottomPoints"/>.</summary>
    public static VectorPathLayer CreateAreaLayer(
        ReadOnlySpan<(float X, float Y)> topPoints,
        ReadOnlySpan<(float X, float Y)> bottomPoints,
        float viewBoxWidth,
        float viewBoxHeight,
        ColorRgba fillColor,
        float opacity = 0.35f,
        bool smooth = false)
    {
        if (topPoints.Length < 2 || bottomPoints.Length != topPoints.Length)
        {
            return MakeFilledLayer(VectorPath.Empty, viewBoxWidth, viewBoxHeight, fillColor, opacity: opacity);
        }

        var builder = new VectorPathBuilder((topPoints.Length * 2) + 4);
        if (smooth && topPoints.Length >= 3)
        {
            AppendSmoothSpline(builder, topPoints, moveToFirst: true);
        }
        else
        {
            builder.MoveTo(topPoints[0].X, topPoints[0].Y);
            for (var i = 1; i < topPoints.Length; i++)
            {
                builder.LineTo(topPoints[i].X, topPoints[i].Y);
            }
        }

        builder.LineTo(bottomPoints[^1].X, bottomPoints[^1].Y);
        if (smooth && bottomPoints.Length >= 3)
        {
            Span<(float X, float Y)> reversedBottom = bottomPoints.Length <= 128
                ? stackalloc (float X, float Y)[bottomPoints.Length]
                : new (float X, float Y)[bottomPoints.Length];
            for (var i = 0; i < bottomPoints.Length; i++)
            {
                reversedBottom[i] = bottomPoints[bottomPoints.Length - 1 - i];
            }

            AppendSmoothSpline(builder, reversedBottom, moveToFirst: false);
        }
        else
        {
            for (var i = bottomPoints.Length - 2; i >= 0; i--)
            {
                builder.LineTo(bottomPoints[i].X, bottomPoints[i].Y);
            }
        }

        builder.Close();
        return MakeFilledLayer(builder.Build(), viewBoxWidth, viewBoxHeight, fillColor, opacity: opacity);
    }

    /// <summary>Creates a sharp or rounded rectangle layer with fill and optional stroke.</summary>
    public static VectorPathLayer CreateRectLayer(
        float x,
        float y,
        float width,
        float height,
        float viewBoxWidth,
        float viewBoxHeight,
        ColorRgba fillColor,
        float radius = 0f,
        ColorRgba? strokeColor = null,
        float strokeWidth = 0f,
        float opacity = 1f)
    {
        if (!float.IsFinite(x) || !float.IsFinite(y) || !float.IsFinite(width) || !float.IsFinite(height))
        {
            return MakeFilledLayer(VectorPath.Empty, viewBoxWidth, viewBoxHeight, fillColor, strokeColor, strokeWidth, opacity);
        }

        var w = MathF.Max(0f, width);
        var h = MathF.Max(0f, height);
        if (w <= 0.001f || h <= 0.001f)
        {
            return MakeFilledLayer(VectorPath.Empty, viewBoxWidth, viewBoxHeight, fillColor, strokeColor, strokeWidth, opacity);
        }

        var builder = new VectorPathBuilder(12);
        AppendRoundedRect(builder, x, y, w, h, radius);
        return MakeFilledLayer(builder.Build(), viewBoxWidth, viewBoxHeight, fillColor, strokeColor, strokeWidth, opacity);
    }

    /// <summary>Creates a closed or open polygon layer with fill and optional stroke.</summary>
    public static VectorPathLayer CreatePolygonLayer(
        ReadOnlySpan<(float X, float Y)> points,
        float viewBoxWidth,
        float viewBoxHeight,
        ColorRgba fillColor,
        ColorRgba? strokeColor = null,
        float strokeWidth = 0f,
        float opacity = 1f,
        bool close = true)
    {
        if (points.Length < 2)
        {
            return MakeFilledLayer(VectorPath.Empty, viewBoxWidth, viewBoxHeight, fillColor, strokeColor, strokeWidth, opacity);
        }

        var builder = new VectorPathBuilder(points.Length + 2);
        builder.MoveTo(points[0].X, points[0].Y);
        for (var i = 1; i < points.Length; i++)
        {
            builder.LineTo(points[i].X, points[i].Y);
        }

        if (close)
        {
            builder.Close();
        }

        return MakeFilledLayer(builder.Build(), viewBoxWidth, viewBoxHeight, fillColor, strokeColor, strokeWidth, opacity);
    }

    /// <summary>Creates a smooth cubic-Bezier circle layer with fill and optional stroke.</summary>
    public static VectorPathLayer CreateCircleLayer(
        float cx,
        float cy,
        float radius,
        float viewBoxWidth,
        float viewBoxHeight,
        ColorRgba fillColor,
        ColorRgba? strokeColor = null,
        float strokeWidth = 0f,
        float opacity = 1f)
    {
        if (radius <= 0.001f || !float.IsFinite(radius))
        {
            return MakeFilledLayer(VectorPath.Empty, viewBoxWidth, viewBoxHeight, fillColor, strokeColor, strokeWidth, opacity);
        }

        var builder = new VectorPathBuilder(8);
        AppendCircle(builder, cx, cy, radius);
        return MakeFilledLayer(builder.Build(), viewBoxWidth, viewBoxHeight, fillColor, strokeColor, strokeWidth, opacity);
    }

    /// <summary>Creates a diamond marker layer centered at (<paramref name="cx"/>, <paramref name="cy"/>).</summary>
    public static VectorPathLayer CreateDiamondLayer(
        float cx,
        float cy,
        float radius,
        float viewBoxWidth,
        float viewBoxHeight,
        ColorRgba fillColor,
        ColorRgba? strokeColor = null,
        float strokeWidth = 0f,
        float opacity = 1f)
    {
        var r = MathF.Max(0.5f, radius);
        var builder = new VectorPathBuilder(6);
        builder.MoveTo(cx, cy - r);
        builder.LineTo(cx + r, cy);
        builder.LineTo(cx, cy + r);
        builder.LineTo(cx - r, cy);
        builder.Close();
        return MakeFilledLayer(builder.Build(), viewBoxWidth, viewBoxHeight, fillColor, strokeColor, strokeWidth, opacity);
    }

    /// <summary>Creates an equilateral triangle marker layer centered at (<paramref name="cx"/>, <paramref name="cy"/>).</summary>
    public static VectorPathLayer CreateTriangleLayer(
        float cx,
        float cy,
        float radius,
        float viewBoxWidth,
        float viewBoxHeight,
        ColorRgba fillColor,
        ColorRgba? strokeColor = null,
        float strokeWidth = 0f,
        float opacity = 1f)
    {
        var r = MathF.Max(0.5f, radius);
        var builder = new VectorPathBuilder(5);
        builder.MoveTo(cx, cy - r);
        builder.LineTo(cx + (r * 0.8660254f), cy + (r * 0.5f));
        builder.LineTo(cx - (r * 0.8660254f), cy + (r * 0.5f));
        builder.Close();
        return MakeFilledLayer(builder.Build(), viewBoxWidth, viewBoxHeight, fillColor, strokeColor, strokeWidth, opacity);
    }

    /// <summary>
    /// Creates a circular pie wedge (<paramref name="innerRadius"/> == 0) or annular ring wedge
    /// (<paramref name="innerRadius"/> &gt; 0) using exact cubic Bezier arc segments.
    /// </summary>
    public static VectorPathLayer CreateArcWedgeLayer(
        float cx,
        float cy,
        float innerRadius,
        float outerRadius,
        float startAngleDeg,
        float sweepAngleDeg,
        float viewBoxWidth,
        float viewBoxHeight,
        ColorRgba fillColor,
        ColorRgba? strokeColor = null,
        float strokeWidth = 0f,
        float opacity = 1f)
    {
        if (!float.IsFinite(cx)
            || !float.IsFinite(cy)
            || !float.IsFinite(innerRadius)
            || !float.IsFinite(outerRadius)
            || !float.IsFinite(startAngleDeg)
            || !float.IsFinite(sweepAngleDeg)
            || outerRadius <= 0.1f
            || MathF.Abs(sweepAngleDeg) < 0.05f)
        {
            return MakeFilledLayer(VectorPath.Empty, viewBoxWidth, viewBoxHeight, fillColor, strokeColor, strokeWidth, opacity);
        }

        var clampedSweep = Math.Clamp(sweepAngleDeg, -359.95f, 359.95f);
        var inner = Math.Clamp(innerRadius, 0f, outerRadius - 0.5f);
        var builder = new VectorPathBuilder(16);

        if (MathF.Abs(sweepAngleDeg) >= 359.95f && inner <= 0.01f)
        {
            AppendCircle(builder, cx, cy, outerRadius);
            return MakeFilledLayer(builder.Build(), viewBoxWidth, viewBoxHeight, fillColor, strokeColor, strokeWidth, opacity);
        }

        AppendArcSegments(builder, cx, cy, outerRadius, startAngleDeg, clampedSweep, moveToFirst: true);

        if (inner > 0.01f)
        {
            var endAngle = startAngleDeg + clampedSweep;
            var endRad = endAngle * (MathF.PI / 180f);
            builder.LineTo(cx + (inner * MathF.Cos(endRad)), cy + (inner * MathF.Sin(endRad)));
            AppendArcSegments(builder, cx, cy, inner, endAngle, -clampedSweep, moveToFirst: false);
            builder.Close();
        }
        else
        {
            builder.LineTo(cx, cy);
            builder.Close();
        }

        return MakeFilledLayer(builder.Build(), viewBoxWidth, viewBoxHeight, fillColor, strokeColor, strokeWidth, opacity);
    }

    /// <summary>Creates a stroked circular arc layer (used by Gauge, RadialBar, Liquid ring, and TinyRing).</summary>
    public static VectorPathLayer CreateArcStrokeLayer(
        float cx,
        float cy,
        float radius,
        float startAngleDeg,
        float sweepAngleDeg,
        float viewBoxWidth,
        float viewBoxHeight,
        ColorRgba strokeColor,
        float strokeWidth,
        VectorStrokeCap cap = VectorStrokeCap.Round,
        float opacity = 1f)
    {
        var path = VectorPath.CreateCircleArc(cx, cy, radius, startAngleDeg, sweepAngleDeg);
        return MakeStrokedLayer(path, viewBoxWidth, viewBoxHeight, strokeColor, strokeWidth, opacity, cap, VectorStrokeJoin.Round);
    }

    /// <summary>Creates a smooth cubic Bezier Sankey ribbon connecting two vertical node port intervals.</summary>
    public static VectorPathLayer CreateSankeyRibbonLayer(
        float x0,
        float y0Top,
        float y0Bottom,
        float x1,
        float y1Top,
        float y1Bottom,
        float viewBoxWidth,
        float viewBoxHeight,
        ColorRgba fillColor,
        float opacity = 0.42f)
    {
        var midX = (x0 + x1) * 0.5f;
        var builder = new VectorPathBuilder(8);
        builder.MoveTo(x0, y0Top);
        builder.CubicTo(midX, y0Top, midX, y1Top, x1, y1Top);
        builder.LineTo(x1, y1Bottom);
        builder.CubicTo(midX, y1Bottom, midX, y0Bottom, x0, y0Bottom);
        builder.Close();
        return MakeFilledLayer(builder.Build(), viewBoxWidth, viewBoxHeight, fillColor, opacity: opacity);
    }

    /// <summary>Creates a single cubic Bezier curve edge layer (used by MindMap, FlowGraph, and curved connectors).</summary>
    public static VectorPathLayer CreateCubicEdgeLayer(
        float x0,
        float y0,
        float c1x,
        float c1y,
        float c2x,
        float c2y,
        float x1,
        float y1,
        float viewBoxWidth,
        float viewBoxHeight,
        ColorRgba strokeColor,
        float strokeWidth = 1.5f,
        float opacity = 1f)
    {
        var builder = new VectorPathBuilder(4);
        builder.MoveTo(x0, y0);
        builder.CubicTo(c1x, c1y, c2x, c2y, x1, y1);
        return MakeStrokedLayer(builder.Build(), viewBoxWidth, viewBoxHeight, strokeColor, strokeWidth, opacity);
    }

    /// <summary>Creates a directed edge line (optionally smooth S-curved) plus a filled arrowhead triangle layer.</summary>
    public static (VectorPathLayer Edge, VectorPathLayer ArrowHead) CreateDirectedArrowLayers(
        float x0,
        float y0,
        float x1,
        float y1,
        float viewBoxWidth,
        float viewBoxHeight,
        ColorRgba color,
        float strokeWidth = 1.5f,
        float headSize = 7f,
        bool curved = false,
        float opacity = 1f)
    {
        var dx = x1 - x0;
        var dy = y1 - y0;
        var dist = MathF.Sqrt((dx * dx) + (dy * dy));
        if (dist < 0.001f)
        {
            var empty = MakeStrokedLayer(VectorPath.Empty, viewBoxWidth, viewBoxHeight, color, strokeWidth, opacity);
            return (empty, empty);
        }

        VectorPathLayer edgeLayer;
        float tx;
        float ty;
        if (curved)
        {
            if (MathF.Abs(dx) >= MathF.Abs(dy))
            {
                var midX = (x0 + x1) * 0.5f;
                edgeLayer = CreateCubicEdgeLayer(x0, y0, midX, y0, midX, y1, x1, y1, viewBoxWidth, viewBoxHeight, color, strokeWidth, opacity);
                tx = x1 - midX;
                ty = 0f;
            }
            else
            {
                var midY = (y0 + y1) * 0.5f;
                edgeLayer = CreateCubicEdgeLayer(x0, y0, x0, midY, x1, midY, x1, y1, viewBoxWidth, viewBoxHeight, color, strokeWidth, opacity);
                tx = 0f;
                ty = y1 - midY;
            }

            var tLen = MathF.Sqrt((tx * tx) + (ty * ty));
            if (tLen < 0.001f)
            {
                tx = dx / dist;
                ty = dy / dist;
            }
            else
            {
                tx /= tLen;
                ty /= tLen;
            }
        }
        else
        {
            Span<(float X, float Y)> pts = [(x0, y0), (x1, y1)];
            edgeLayer = CreateLineLayer(pts, viewBoxWidth, viewBoxHeight, color, strokeWidth, smooth: false, opacity: opacity);
            tx = dx / dist;
            ty = dy / dist;
        }

        var px = -ty;
        var py = tx;
        var baseX = x1 - (tx * headSize);
        var baseY = y1 - (ty * headSize);
        var halfW = headSize * 0.45f;

        Span<(float X, float Y)> headPts =
        [
            (x1, y1),
            (baseX + (px * halfW), baseY + (py * halfW)),
            (baseX - (px * halfW), baseY - (py * halfW))
        ];
        var headLayer = CreatePolygonLayer(headPts, viewBoxWidth, viewBoxHeight, color, opacity: opacity);
        return (edgeLayer, headLayer);
    }

    /// <summary>Creates the high-low wick stroke layer and open-close body rectangle layer for a candlestick.</summary>
    public static (VectorPathLayer Wick, VectorPathLayer Body) CreateCandlestickLayers(
        float cx,
        float openY,
        float closeY,
        float highY,
        float lowY,
        float bodyWidth,
        float viewBoxWidth,
        float viewBoxHeight,
        ColorRgba color)
    {
        Span<(float X, float Y)> wickPts = [(cx, highY), (cx, lowY)];
        var wick = CreateLineLayer(wickPts, viewBoxWidth, viewBoxHeight, color, strokeWidth: 1.5f);
        var top = MathF.Min(openY, closeY);
        var height = MathF.Max(1.5f, MathF.Abs(closeY - openY));
        var body = CreateRectLayer(
            cx - (bodyWidth * 0.5f),
            top,
            bodyWidth,
            height,
            viewBoxWidth,
            viewBoxHeight,
            color,
            radius: 1f);
        return (wick, body);
    }

    /// <summary>Creates a mirrored vertical violin kernel-density silhouette layer.</summary>
    public static VectorPathLayer CreateViolinDensityLayer(
        float cx,
        ReadOnlySpan<(float Y, float HalfWidth)> profile,
        float viewBoxWidth,
        float viewBoxHeight,
        ColorRgba fillColor,
        ColorRgba strokeColor,
        float opacity = 0.65f)
    {
        if (profile.Length < 2)
        {
            return MakeFilledLayer(VectorPath.Empty, viewBoxWidth, viewBoxHeight, fillColor, strokeColor, 1.5f, opacity);
        }

        var builder = new VectorPathBuilder((profile.Length * 2) + 4);
        builder.MoveTo(cx + profile[0].HalfWidth, profile[0].Y);
        for (var i = 1; i < profile.Length; i++)
        {
            builder.LineTo(cx + profile[i].HalfWidth, profile[i].Y);
        }

        for (var i = profile.Length - 1; i >= 0; i--)
        {
            builder.LineTo(cx - profile[i].HalfWidth, profile[i].Y);
        }

        builder.Close();
        return MakeFilledLayer(builder.Build(), viewBoxWidth, viewBoxHeight, fillColor, strokeColor, strokeWidth: 1.5f, opacity: opacity);
    }

    /// <summary>Appends standard Cartesian gridlines and X/Y axis lines to <paramref name="context"/>.</summary>
    public static void AppendCartesianChrome(
        ChartRenderContext context,
        int horizontalGridLines = 4,
        int verticalGridLines = 0,
        bool drawYAxis = true,
        bool drawXAxis = true)
    {
        ArgumentNullException.ThrowIfNull(context);
        var plot = context.PlotBounds;
        var vw = context.CanvasWidth;
        var vh = context.CanvasHeight;
        var token = context.Token;

        if (context.ShowGrid)
        {
            if (horizontalGridLines > 0)
            {
                var gridBuilder = new VectorPathBuilder((horizontalGridLines + 1) * 2);
                for (var i = 0; i <= horizontalGridLines; i++)
                {
                    var y = plot.Top + (plot.Height * (i / (float)horizontalGridLines));
                    gridBuilder.MoveTo(plot.Left, y);
                    gridBuilder.LineTo(plot.Right, y);
                }

                context.AddLayer(MakeStrokedLayer(
                    gridBuilder.Build(),
                    vw,
                    vh,
                    token.GridLineColor,
                    token.GridLineWidth,
                    opacity: 1f,
                    cap: VectorStrokeCap.Butt));
            }

            if (verticalGridLines > 0)
            {
                var vGridBuilder = new VectorPathBuilder((verticalGridLines + 1) * 2);
                for (var i = 0; i <= verticalGridLines; i++)
                {
                    var x = plot.Left + (plot.Width * (i / (float)verticalGridLines));
                    vGridBuilder.MoveTo(x, plot.Top);
                    vGridBuilder.LineTo(x, plot.Bottom);
                }

                context.AddLayer(MakeStrokedLayer(
                    vGridBuilder.Build(),
                    vw,
                    vh,
                    token.GridLineColor,
                    token.GridLineWidth,
                    opacity: 1f,
                    cap: VectorStrokeCap.Butt));
            }
        }

        if (context.ShowAxes && (drawXAxis || drawYAxis))
        {
            var axisBuilder = new VectorPathBuilder(6);
            if (drawYAxis)
            {
                axisBuilder.MoveTo(plot.Left, plot.Top);
                axisBuilder.LineTo(plot.Left, plot.Bottom);
            }

            if (drawXAxis)
            {
                axisBuilder.MoveTo(plot.Left, plot.Bottom);
                axisBuilder.LineTo(plot.Right, plot.Bottom);
            }

            context.AddLayer(MakeStrokedLayer(
                axisBuilder.Build(),
                vw,
                vh,
                token.AxisLineColor,
                token.AxisLineWidth,
                opacity: 1f,
                cap: VectorStrokeCap.Square));
        }
    }

    /// <summary>Appends a Catmull-Rom smooth cubic Bezier spline through <paramref name="points"/>.</summary>
    public static void AppendSmoothSpline(
        VectorPathBuilder builder,
        ReadOnlySpan<(float X, float Y)> points,
        bool moveToFirst = true)
    {
        ArgumentNullException.ThrowIfNull(builder);
        if (points.Length == 0)
        {
            return;
        }

        if (moveToFirst)
        {
            builder.MoveTo(points[0].X, points[0].Y);
        }

        if (points.Length == 1)
        {
            return;
        }

        if (points.Length == 2)
        {
            builder.LineTo(points[1].X, points[1].Y);
            return;
        }

        for (var i = 0; i < points.Length - 1; i++)
        {
            var p0 = points[Math.Max(0, i - 1)];
            var p1 = points[i];
            var p2 = points[i + 1];
            var p3 = points[Math.Min(points.Length - 1, i + 2)];

            var c1x = p1.X + ((p2.X - p0.X) / 6f);
            var c1y = p1.Y + ((p2.Y - p0.Y) / 6f);
            var c2x = p2.X - ((p3.X - p1.X) / 6f);
            var c2y = p2.Y - ((p3.Y - p1.Y) / 6f);

            builder.CubicTo(c1x, c1y, c2x, c2y, p2.X, p2.Y);
        }
    }

    /// <summary>Appends cubic Bezier arc segments (at most 90° per segment) to <paramref name="builder"/>.</summary>
    public static void AppendArcSegments(
        VectorPathBuilder builder,
        float cx,
        float cy,
        float radius,
        float startAngleDeg,
        float sweepAngleDeg,
        bool moveToFirst)
    {
        ArgumentNullException.ThrowIfNull(builder);
        if (radius <= 0.001f || MathF.Abs(sweepAngleDeg) < 0.001f)
        {
            return;
        }

        var clamped = Math.Clamp(sweepAngleDeg, -360f, 360f);
        var totalRad = clamped * (MathF.PI / 180f);
        var segments = Math.Max(1, (int)MathF.Ceiling(MathF.Abs(clamped) / 90f));
        var delta = totalRad / segments;
        var k = (4f / 3f) * MathF.Tan(delta * 0.25f);
        var a0 = startAngleDeg * (MathF.PI / 180f);

        if (moveToFirst)
        {
            builder.MoveTo(cx + (radius * MathF.Cos(a0)), cy + (radius * MathF.Sin(a0)));
        }

        for (var i = 0; i < segments; i++)
        {
            var theta1 = a0 + (i * delta);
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

    /// <summary>Appends a closed rounded rectangle subpath to <paramref name="builder"/>.</summary>
    public static void AppendRoundedRect(
        VectorPathBuilder builder,
        float x,
        float y,
        float width,
        float height,
        float radius)
    {
        ArgumentNullException.ThrowIfNull(builder);
        var r = Math.Clamp(radius, 0f, MathF.Min(width, height) * 0.5f);
        if (r <= 0.05f)
        {
            builder.MoveTo(x, y);
            builder.LineTo(x + width, y);
            builder.LineTo(x + width, y + height);
            builder.LineTo(x, y + height);
            builder.Close();
            return;
        }

        var c = r * Kappa;
        var right = x + width;
        var bottom = y + height;

        builder.MoveTo(x + r, y);
        builder.LineTo(right - r, y);
        builder.CubicTo(right - r + c, y, right, y + r - c, right, y + r);
        builder.LineTo(right, bottom - r);
        builder.CubicTo(right, bottom - r + c, right - r + c, bottom, right - r, bottom);
        builder.LineTo(x + r, bottom);
        builder.CubicTo(x + r - c, bottom, x, bottom - r + c, x, bottom - r);
        builder.LineTo(x, y + r);
        builder.CubicTo(x, y + r - c, x + r - c, y, x + r, y);
        builder.Close();
    }

    /// <summary>Appends a closed 4-segment cubic Bezier circle subpath to <paramref name="builder"/>.</summary>
    public static void AppendCircle(VectorPathBuilder builder, float cx, float cy, float radius)
    {
        ArgumentNullException.ThrowIfNull(builder);
        var k = radius * Kappa;
        builder.MoveTo(cx + radius, cy);
        builder.CubicTo(cx + radius, cy + k, cx + k, cy + radius, cx, cy + radius);
        builder.CubicTo(cx - k, cy + radius, cx - radius, cy + k, cx - radius, cy);
        builder.CubicTo(cx - radius, cy - k, cx - k, cy - radius, cx, cy - radius);
        builder.CubicTo(cx + k, cy - radius, cx + radius, cy - k, cx + radius, cy);
        builder.Close();
    }

    /// <summary>Creates an explicit filled (and optionally stroked) <see cref="VectorPathLayer"/> without currentColor leakage.</summary>
    public static VectorPathLayer MakeFilledLayer(
        VectorPath path,
        float viewBoxWidth,
        float viewBoxHeight,
        ColorRgba fillColor,
        ColorRgba? strokeColor = null,
        float strokeWidth = 0f,
        float opacity = 1f,
        VectorFillRule fillRule = VectorFillRule.NonZero)
        => new(
            Path: path,
            ViewBoxWidth: MathF.Max(1f, viewBoxWidth),
            ViewBoxHeight: MathF.Max(1f, viewBoxHeight),
            FillRgba: fillColor.Packed,
            UseCurrentColorForFill: false,
            StrokeRgba: strokeColor?.Packed ?? 0u,
            UseCurrentColorForStroke: false,
            StrokeWidth: strokeColor.HasValue ? strokeWidth : 0f,
            FillRule: fillRule,
            StrokeCap: VectorStrokeCap.Round,
            StrokeJoin: VectorStrokeJoin.Round,
            Opacity: Math.Clamp(opacity, 0f, 1f));

    /// <summary>Creates an explicit stroked-only <see cref="VectorPathLayer"/> without currentColor fill leakage.</summary>
    public static VectorPathLayer MakeStrokedLayer(
        VectorPath path,
        float viewBoxWidth,
        float viewBoxHeight,
        ColorRgba strokeColor,
        float strokeWidth = 2f,
        float opacity = 1f,
        VectorStrokeCap cap = VectorStrokeCap.Round,
        VectorStrokeJoin join = VectorStrokeJoin.Round)
        => new(
            Path: path,
            ViewBoxWidth: MathF.Max(1f, viewBoxWidth),
            ViewBoxHeight: MathF.Max(1f, viewBoxHeight),
            FillRgba: 0u,
            UseCurrentColorForFill: false,
            StrokeRgba: strokeColor.Packed,
            UseCurrentColorForStroke: false,
            StrokeWidth: strokeWidth,
            FillRule: VectorFillRule.NonZero,
            StrokeCap: cap,
            StrokeJoin: join,
            Opacity: Math.Clamp(opacity, 0f, 1f));
}
