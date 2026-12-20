using System.Globalization;
using System.Runtime.CompilerServices;
using WowUI.Core;

namespace WowUI.Style;

/// <summary>Primitive drawing verb inside an immutable <see cref="VectorPath"/>.</summary>
public enum VectorPathVerb : byte
{
    MoveTo = 0,
    LineTo = 1,
    QuadTo = 2,
    CubicTo = 3,
    Close = 4
}

/// <summary>Winding fill rule used when filling a <see cref="VectorPath"/>.</summary>
public enum VectorFillRule : byte
{
    NonZero = 0,
    EvenOdd = 1
}

/// <summary>Line cap geometry applied to stroked <see cref="VectorPath"/> endpoints.</summary>
public enum VectorStrokeCap : byte
{
    Butt = 0,
    Round = 1,
    Square = 2
}

/// <summary>Corner join geometry applied between stroked <see cref="VectorPath"/> segments.</summary>
public enum VectorStrokeJoin : byte
{
    Miter = 0,
    Round = 1,
    Bevel = 2
}

/// <summary>
/// Immutable, thread-safe, zero-reflection vector path IR parsed from SVG path data (<c>d="..."</c>)
/// or built programmatically (e.g. circular/dashboard progress arcs). Carries a unique monotonic
/// <see cref="PathId"/> so GPU backends (NImpeller / Skwasm) cache native path handles with zero per-frame allocations.
/// </summary>
public sealed class VectorPath
{
    private static int _nextPathId;

    private readonly VectorPathVerb[] _verbs;
    private readonly float[] _points;

    /// <summary>Empty vector path with no verbs or points.</summary>
    public static readonly VectorPath Empty = new([], []);

    internal VectorPath(VectorPathVerb[] verbs, float[] points)
    {
        PathId = unchecked((uint)Interlocked.Increment(ref _nextPathId));
        _verbs = verbs;
        _points = points;
    }

    /// <summary>Process-unique monotonic identifier used by GPU render backends to key native path caches.</summary>
    public uint PathId { get; }

    /// <summary>Sequence of path verbs (<c>MoveTo</c>=2 floats, <c>LineTo</c>=2, <c>QuadTo</c>=4, <c>CubicTo</c>=6, <c>Close</c>=0).</summary>
    public ReadOnlySpan<VectorPathVerb> Verbs => _verbs;

    /// <summary>Packed <c>(x, y)</c> coordinate array corresponding to <see cref="Verbs"/>.</summary>
    public ReadOnlySpan<float> Points => _points;

    /// <summary>Number of verbs in this path.</summary>
    public int VerbCount => _verbs.Length;

    /// <summary>Number of float coordinates in <see cref="Points"/>.</summary>
    public int PointCount => _points.Length;

    /// <summary>Parses W3C SVG path data (<c>M/m L/l H/h V/v C/c S/s Q/q T/t A/a Z/z</c>) into an immutable <see cref="VectorPath"/>.</summary>
    public static VectorPath ParseSvg(string? svgPathData) => SvgPathParser.Parse(svgPathData);

    /// <summary>Creates a mutable builder for constructing a custom <see cref="VectorPath"/>.</summary>
    public static VectorPathBuilder CreateBuilder(int initialVerbCapacity = 16) => new(initialVerbCapacity);

    /// <summary>
    /// Builds a smooth circular arc using cubic Bezier segments (max 90 deg per segment) for crisp
    /// Ant Design circle/dashboard progress rings without polygon faceting.
    /// </summary>
    public static VectorPath CreateCircleArc(
        float cx,
        float cy,
        float radius,
        float startAngleDeg,
        float sweepAngleDeg)
    {
        if (radius <= 0f
            || !float.IsFinite(radius)
            || !float.IsFinite(cx)
            || !float.IsFinite(cy)
            || !float.IsFinite(startAngleDeg)
            || !float.IsFinite(sweepAngleDeg)
            || MathF.Abs(sweepAngleDeg) < 0.001f)
        {
            return Empty;
        }

        var clampedSweep = Math.Clamp(sweepAngleDeg, -360f, 360f);
        var fullCircle = MathF.Abs(clampedSweep) >= 359.999f;
        var totalRad = clampedSweep * (MathF.PI / 180f);
        var segments = Math.Max(1, (int)MathF.Ceiling(MathF.Abs(clampedSweep) / 90f));
        var delta = totalRad / segments;
        var k = (4f / 3f) * MathF.Tan(delta * 0.25f);

        var builder = new VectorPathBuilder(segments + 2);
        var a0 = startAngleDeg * (MathF.PI / 180f);
        var x0 = cx + radius * MathF.Cos(a0);
        var y0 = cy + radius * MathF.Sin(a0);
        builder.MoveTo(x0, y0);

        for (var i = 0; i < segments; i++)
        {
            var theta1 = a0 + i * delta;
            var theta2 = theta1 + delta;
            var cos1 = MathF.Cos(theta1);
            var sin1 = MathF.Sin(theta1);
            var cos2 = MathF.Cos(theta2);
            var sin2 = MathF.Sin(theta2);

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

        if (fullCircle)
        {
            builder.Close();
        }

        return builder.Build();
    }

    /// <summary>Creates an immutable <see cref="VectorPath"/> from raw verb and coordinate arrays (used by binary decoders).</summary>
    public static VectorPath FromRaw(VectorPathVerb[] verbs, float[] points)
    {
        ArgumentNullException.ThrowIfNull(verbs);
        ArgumentNullException.ThrowIfNull(points);

        var expectedPoints = 0;
        for (var i = 0; i < verbs.Length; i++)
        {
            expectedPoints += PointsPerVerb(verbs[i]);
        }

        if (expectedPoints != points.Length)
        {
            throw new ArgumentException(
                $"VectorPath point count mismatch: expected {expectedPoints} floats for {verbs.Length} verbs, got {points.Length}.",
                nameof(points));
        }

        return verbs.Length == 0 ? Empty : new VectorPath(verbs, points);
    }

    /// <summary>Returns the number of float coordinates consumed by <paramref name="verb"/>.</summary>
    public static int PointsPerVerb(VectorPathVerb verb) => verb switch
    {
        VectorPathVerb.MoveTo => 2,
        VectorPathVerb.LineTo => 2,
        VectorPathVerb.QuadTo => 4,
        VectorPathVerb.CubicTo => 6,
        _ => 0
    };
}

/// <summary>Mutable builder producing an immutable <see cref="VectorPath"/>.</summary>
public sealed class VectorPathBuilder
{
    private readonly List<VectorPathVerb> _verbs;
    private readonly List<float> _points;

    public VectorPathBuilder(int initialVerbCapacity = 16)
    {
        var cap = Math.Max(4, initialVerbCapacity);
        _verbs = new List<VectorPathVerb>(cap);
        _points = new List<float>(cap * 3);
    }

    public VectorPathBuilder MoveTo(float x, float y)
    {
        _verbs.Add(VectorPathVerb.MoveTo);
        _points.Add(x);
        _points.Add(y);
        return this;
    }

    public VectorPathBuilder LineTo(float x, float y)
    {
        _verbs.Add(VectorPathVerb.LineTo);
        _points.Add(x);
        _points.Add(y);
        return this;
    }

    public VectorPathBuilder QuadTo(float cx, float cy, float x, float y)
    {
        _verbs.Add(VectorPathVerb.QuadTo);
        _points.Add(cx);
        _points.Add(cy);
        _points.Add(x);
        _points.Add(y);
        return this;
    }

    public VectorPathBuilder CubicTo(float c1x, float c1y, float c2x, float c2y, float x, float y)
    {
        _verbs.Add(VectorPathVerb.CubicTo);
        _points.Add(c1x);
        _points.Add(c1y);
        _points.Add(c2x);
        _points.Add(c2y);
        _points.Add(x);
        _points.Add(y);
        return this;
    }

    public VectorPathBuilder Close()
    {
        _verbs.Add(VectorPathVerb.Close);
        return this;
    }

    public VectorPath Build()
        => _verbs.Count == 0
            ? VectorPath.Empty
            : new VectorPath(_verbs.ToArray(), _points.ToArray());
}

/// <summary>
/// Zero-dependency W3C SVG path data (<c>d="..."</c>) parser supporting all 20 commands
/// (<c>M/m L/l H/h V/v C/c S/s Q/q T/t A/a Z/z</c>), compact number/sign/decimal syntax,
/// adjacent arc flag digits (<c>01</c>/<c>10</c>/<c>11</c>), and exact W3C F.6.5 elliptical arc conversion.
/// </summary>
public static class SvgPathParser
{
    /// <summary>Parses <paramref name="data"/> into an immutable <see cref="VectorPath"/>.</summary>
    public static VectorPath Parse(string? data)
    {
        if (string.IsNullOrWhiteSpace(data))
        {
            return VectorPath.Empty;
        }

        var builder = new VectorPathBuilder(Math.Max(16, data.Length / 8));
        var span = data.AsSpan();
        var pos = 0;
        var len = span.Length;

        var curX = 0f;
        var curY = 0f;
        var startX = 0f;
        var startY = 0f;
        var lastCtrlX = 0f;
        var lastCtrlY = 0f;
        var lastCmd = '\0';
        var cmd = '\0';

        while (true)
        {
            SkipWsAndCommas(span, ref pos);
            if (pos >= len) break;

            var ch = span[pos];
            if (IsCommandChar(ch))
            {
                cmd = ch;
                pos++;
            }
            else if (cmd == '\0')
            {
                break;
            }
            else if (cmd == 'M')
            {
                cmd = 'L';
            }
            else if (cmd == 'm')
            {
                cmd = 'l';
            }

            switch (cmd)
            {
                case 'M':
                case 'm':
                {
                    if (!TryReadNumber(span, ref pos, out var x) || !TryReadNumber(span, ref pos, out var y))
                    {
                        return builder.Build();
                    }
                    if (cmd == 'm') { x += curX; y += curY; }
                    builder.MoveTo(x, y);
                    curX = startX = x;
                    curY = startY = y;
                    lastCtrlX = curX;
                    lastCtrlY = curY;
                    lastCmd = cmd;
                    break;
                }

                case 'L':
                case 'l':
                {
                    if (!TryReadNumber(span, ref pos, out var x) || !TryReadNumber(span, ref pos, out var y))
                    {
                        return builder.Build();
                    }
                    if (cmd == 'l') { x += curX; y += curY; }
                    builder.LineTo(x, y);
                    curX = x;
                    curY = y;
                    lastCtrlX = curX;
                    lastCtrlY = curY;
                    lastCmd = cmd;
                    break;
                }

                case 'H':
                case 'h':
                {
                    if (!TryReadNumber(span, ref pos, out var x))
                    {
                        return builder.Build();
                    }
                    if (cmd == 'h') x += curX;
                    builder.LineTo(x, curY);
                    curX = x;
                    lastCtrlX = curX;
                    lastCtrlY = curY;
                    lastCmd = cmd;
                    break;
                }

                case 'V':
                case 'v':
                {
                    if (!TryReadNumber(span, ref pos, out var y))
                    {
                        return builder.Build();
                    }
                    if (cmd == 'v') y += curY;
                    builder.LineTo(curX, y);
                    curY = y;
                    lastCtrlX = curX;
                    lastCtrlY = curY;
                    lastCmd = cmd;
                    break;
                }

                case 'C':
                case 'c':
                {
                    if (!TryReadNumber(span, ref pos, out var x1) || !TryReadNumber(span, ref pos, out var y1) ||
                        !TryReadNumber(span, ref pos, out var x2) || !TryReadNumber(span, ref pos, out var y2) ||
                        !TryReadNumber(span, ref pos, out var x) || !TryReadNumber(span, ref pos, out var y))
                    {
                        return builder.Build();
                    }
                    if (cmd == 'c')
                    {
                        x1 += curX; y1 += curY;
                        x2 += curX; y2 += curY;
                        x += curX; y += curY;
                    }
                    builder.CubicTo(x1, y1, x2, y2, x, y);
                    lastCtrlX = x2;
                    lastCtrlY = y2;
                    curX = x;
                    curY = y;
                    lastCmd = cmd;
                    break;
                }

                case 'S':
                case 's':
                {
                    if (!TryReadNumber(span, ref pos, out var x2) || !TryReadNumber(span, ref pos, out var y2) ||
                        !TryReadNumber(span, ref pos, out var x) || !TryReadNumber(span, ref pos, out var y))
                    {
                        return builder.Build();
                    }
                    var x1 = lastCmd is 'C' or 'c' or 'S' or 's' ? 2f * curX - lastCtrlX : curX;
                    var y1 = lastCmd is 'C' or 'c' or 'S' or 's' ? 2f * curY - lastCtrlY : curY;
                    if (cmd == 's')
                    {
                        x2 += curX; y2 += curY;
                        x += curX; y += curY;
                    }
                    builder.CubicTo(x1, y1, x2, y2, x, y);
                    lastCtrlX = x2;
                    lastCtrlY = y2;
                    curX = x;
                    curY = y;
                    lastCmd = cmd;
                    break;
                }

                case 'Q':
                case 'q':
                {
                    if (!TryReadNumber(span, ref pos, out var x1) || !TryReadNumber(span, ref pos, out var y1) ||
                        !TryReadNumber(span, ref pos, out var x) || !TryReadNumber(span, ref pos, out var y))
                    {
                        return builder.Build();
                    }
                    if (cmd == 'q')
                    {
                        x1 += curX; y1 += curY;
                        x += curX; y += curY;
                    }
                    builder.QuadTo(x1, y1, x, y);
                    lastCtrlX = x1;
                    lastCtrlY = y1;
                    curX = x;
                    curY = y;
                    lastCmd = cmd;
                    break;
                }

                case 'T':
                case 't':
                {
                    if (!TryReadNumber(span, ref pos, out var x) || !TryReadNumber(span, ref pos, out var y))
                    {
                        return builder.Build();
                    }
                    var x1 = lastCmd is 'Q' or 'q' or 'T' or 't' ? 2f * curX - lastCtrlX : curX;
                    var y1 = lastCmd is 'Q' or 'q' or 'T' or 't' ? 2f * curY - lastCtrlY : curY;
                    if (cmd == 't')
                    {
                        x += curX; y += curY;
                    }
                    builder.QuadTo(x1, y1, x, y);
                    lastCtrlX = x1;
                    lastCtrlY = y1;
                    curX = x;
                    curY = y;
                    lastCmd = cmd;
                    break;
                }

                case 'A':
                case 'a':
                {
                    if (!TryReadNumber(span, ref pos, out var rx) || !TryReadNumber(span, ref pos, out var ry) ||
                        !TryReadNumber(span, ref pos, out var xRot) ||
                        !TryReadFlag(span, ref pos, out var largeArc) || !TryReadFlag(span, ref pos, out var sweep) ||
                        !TryReadNumber(span, ref pos, out var x) || !TryReadNumber(span, ref pos, out var y))
                    {
                        return builder.Build();
                    }
                    if (cmd == 'a') { x += curX; y += curY; }
                    AppendEllipticalArc(builder, curX, curY, rx, ry, xRot, largeArc, sweep, x, y);
                    curX = x;
                    curY = y;
                    lastCtrlX = curX;
                    lastCtrlY = curY;
                    lastCmd = cmd;
                    break;
                }

                case 'Z':
                case 'z':
                {
                    builder.Close();
                    curX = startX;
                    curY = startY;
                    lastCtrlX = curX;
                    lastCtrlY = curY;
                    lastCmd = cmd;
                    cmd = '\0';
                    break;
                }

                default:
                    return builder.Build();
            }
        }

        return builder.Build();
    }

    private static bool IsCommandChar(char c) => c is
        'M' or 'm' or 'L' or 'l' or 'H' or 'h' or 'V' or 'v' or
        'C' or 'c' or 'S' or 's' or 'Q' or 'q' or 'T' or 't' or
        'A' or 'a' or 'Z' or 'z';

    private static void SkipWsAndCommas(ReadOnlySpan<char> span, ref int pos)
    {
        while (pos < span.Length)
        {
            var c = span[pos];
            if (c == ',' || c == ' ' || c == '\t' || c == '\r' || c == '\n')
            {
                pos++;
            }
            else
            {
                break;
            }
        }
    }

    private static bool TryReadFlag(ReadOnlySpan<char> span, ref int pos, out bool flag)
    {
        SkipWsAndCommas(span, ref pos);
        if (pos < span.Length && (span[pos] == '0' || span[pos] == '1'))
        {
            flag = span[pos] == '1';
            pos++;
            return true;
        }
        flag = false;
        return false;
    }

    private static bool TryReadNumber(ReadOnlySpan<char> span, ref int pos, out float value)
    {
        SkipWsAndCommas(span, ref pos);
        var start = pos;
        var len = span.Length;
        if (pos >= len)
        {
            value = 0f;
            return false;
        }

        if (span[pos] is '+' or '-') pos++;

        var hasDigits = false;
        while (pos < len && span[pos] >= '0' && span[pos] <= '9')
        {
            hasDigits = true;
            pos++;
        }

        if (pos < len && span[pos] == '.')
        {
            pos++;
            while (pos < len && span[pos] >= '0' && span[pos] <= '9')
            {
                hasDigits = true;
                pos++;
            }
        }

        if (!hasDigits)
        {
            pos = start;
            value = 0f;
            return false;
        }

        if (pos < len && span[pos] is 'e' or 'E')
        {
            var expPos = pos + 1;
            if (expPos < len && span[expPos] is '+' or '-') expPos++;
            var expDigits = expPos;
            while (expDigits < len && span[expDigits] >= '0' && span[expDigits] <= '9') expDigits++;
            if (expDigits > expPos)
            {
                pos = expDigits;
            }
        }

        return float.TryParse(span.Slice(start, pos - start), NumberStyles.Float, CultureInfo.InvariantCulture, out value)
            && float.IsFinite(value);
    }

    /// <summary>
    /// Converts a W3C SVG elliptical arc into <= 90 deg cubic Bezier segments per SVG 1.1 Implementation Notes F.6.5/F.6.6.
    /// </summary>
    private static void AppendEllipticalArc(
        VectorPathBuilder builder,
        double x1,
        double y1,
        double rxIn,
        double ryIn,
        double angleDeg,
        bool largeArc,
        bool sweep,
        double x2,
        double y2)
    {
        if (Math.Abs(x1 - x2) < 1e-6 && Math.Abs(y1 - y2) < 1e-6) return;

        var rx = Math.Abs(rxIn);
        var ry = Math.Abs(ryIn);
        if (rx < 1e-6 || ry < 1e-6)
        {
            builder.LineTo((float)x2, (float)y2);
            return;
        }

        var phi = angleDeg * (Math.PI / 180.0);
        var cosPhi = Math.Cos(phi);
        var sinPhi = Math.Sin(phi);

        var dx2 = (x1 - x2) * 0.5;
        var dy2 = (y1 - y2) * 0.5;
        var x1p = cosPhi * dx2 + sinPhi * dy2;
        var y1p = -sinPhi * dx2 + cosPhi * dy2;

        // Scale radii up if too small
        var lambda = (x1p * x1p) / (rx * rx) + (y1p * y1p) / (ry * ry);
        if (lambda > 1.0)
        {
            var scale = Math.Sqrt(lambda);
            rx *= scale;
            ry *= scale;
        }

        var rx2 = rx * rx;
        var ry2 = ry * ry;
        var x1p2 = x1p * x1p;
        var y1p2 = y1p * y1p;

        var num = Math.Max(0.0, rx2 * ry2 - rx2 * y1p2 - ry2 * x1p2);
        var den = rx2 * y1p2 + ry2 * x1p2;
        var factor = den > 1e-12 ? Math.Sqrt(num / den) : 0.0;
        if (largeArc == sweep) factor = -factor;

        var cxp = factor * ((rx * y1p) / ry);
        var cyp = factor * (-(ry * x1p) / rx);

        var cx = cosPhi * cxp - sinPhi * cyp + (x1 + x2) * 0.5;
        var cy = sinPhi * cxp + cosPhi * cyp + (y1 + y2) * 0.5;

        static double VecAngle(double ux, double uy, double vx, double vy)
        {
            var dot = ux * vx + uy * vy;
            var mag = Math.Sqrt((ux * ux + uy * uy) * (vx * vx + vy * vy));
            var cos = mag > 1e-12 ? Math.Clamp(dot / mag, -1.0, 1.0) : 1.0;
            var ang = Math.Acos(cos);
            return ux * vy - uy * vx < 0.0 ? -ang : ang;
        }

        var vx1 = (x1p - cxp) / rx;
        var vy1 = (y1p - cyp) / ry;
        var vx2 = (-x1p - cxp) / rx;
        var vy2 = (-y1p - cyp) / ry;

        var theta1 = VecAngle(1.0, 0.0, vx1, vy1);
        var dTheta = VecAngle(vx1, vy1, vx2, vy2);
        if (!sweep && dTheta > 0.0) dTheta -= 2.0 * Math.PI;
        else if (sweep && dTheta < 0.0) dTheta += 2.0 * Math.PI;

        var segments = Math.Max(1, (int)Math.Ceiling(Math.Abs(dTheta) / (Math.PI * 0.5)));
        var delta = dTheta / segments;
        var alpha = (4.0 / 3.0) * Math.Tan(delta * 0.25);

        for (var i = 0; i < segments; i++)
        {
            var t1 = theta1 + i * delta;
            var t2 = t1 + delta;
            var cos1 = Math.Cos(t1);
            var sin1 = Math.Sin(t1);
            var cos2 = Math.Cos(t2);
            var sin2 = Math.Sin(t2);

            var e1x = cos1;
            var e1y = sin1;
            var e2x = cos2;
            var e2y = sin2;

            var c1x = e1x - alpha * sin1;
            var c1y = e1y + alpha * cos1;
            var c2x = e2x + alpha * sin2;
            var c2y = e2y - alpha * cos2;

            var ac1x = cosPhi * (rx * c1x) - sinPhi * (ry * c1y) + cx;
            var ac1y = sinPhi * (rx * c1x) + cosPhi * (ry * c1y) + cy;
            var ac2x = cosPhi * (rx * c2x) - sinPhi * (ry * c2y) + cx;
            var ac2y = sinPhi * (rx * c2x) + cosPhi * (ry * c2y) + cy;
            var ax = cosPhi * (rx * e2x) - sinPhi * (ry * e2y) + cx;
            var ay = sinPhi * (rx * e2x) + cosPhi * (ry * e2y) + cy;

            builder.CubicTo((float)ac1x, (float)ac1y, (float)ac2x, (float)ac2y, (float)ax, (float)ay);
        }
    }
}

/// <summary>
/// Single vector drawing layer with viewBox scaling, optional fill and/or stroke styling,
/// and <c>currentColor</c> inheritance from the owning node's CSS <c>color</c>.
/// </summary>
public readonly record struct VectorPathLayer(
    VectorPath Path,
    float ViewBoxWidth = 1024f,
    float ViewBoxHeight = 1024f,
    uint FillRgba = 0u,
    bool UseCurrentColorForFill = true,
    uint StrokeRgba = 0u,
    bool UseCurrentColorForStroke = false,
    float StrokeWidth = 0f,
    VectorFillRule FillRule = VectorFillRule.NonZero,
    VectorStrokeCap StrokeCap = VectorStrokeCap.Butt,
    VectorStrokeJoin StrokeJoin = VectorStrokeJoin.Miter,
    float Opacity = 1f,
    float ViewBoxX = 0f,
    float ViewBoxY = 0f)
{
    /// <summary>Creates a filled icon layer inheriting CSS <c>color</c> in an Ant Design 1024x1024 viewBox.</summary>
    public static VectorPathLayer FilledIcon(VectorPath path, float viewBoxSize = 1024f, VectorFillRule fillRule = VectorFillRule.NonZero)
        => new(path, ViewBoxWidth: viewBoxSize, ViewBoxHeight: viewBoxSize, UseCurrentColorForFill: true, FillRule: fillRule);

    /// <summary>Creates a stroked vector layer (e.g. circular progress ring or outlined stroke glyph).</summary>
    public static VectorPathLayer Stroked(
        VectorPath path,
        float viewBoxSize,
        uint strokeRgba,
        float strokeWidth,
        VectorStrokeCap strokeCap = VectorStrokeCap.Round,
        VectorStrokeJoin strokeJoin = VectorStrokeJoin.Round,
        bool useCurrentColor = false,
        float opacity = 1f)
        => new(
            path,
            ViewBoxWidth: viewBoxSize,
            ViewBoxHeight: viewBoxSize,
            FillRgba: 0u,
            UseCurrentColorForFill: false,
            StrokeRgba: strokeRgba,
            UseCurrentColorForStroke: useCurrentColor,
            StrokeWidth: strokeWidth,
            StrokeCap: strokeCap,
            StrokeJoin: strokeJoin,
            Opacity: opacity);

    /// <summary>Resolves <c>currentColor</c> against <paramref name="currentColorRgba"/> for DisplayList emission.</summary>
    public VectorPathLayer ResolveColors(uint currentColorRgba)
    {
        var fill = UseCurrentColorForFill ? currentColorRgba : FillRgba;
        var stroke = UseCurrentColorForStroke ? currentColorRgba : StrokeRgba;
        return this with
        {
            FillRgba = fill,
            UseCurrentColorForFill = false,
            StrokeRgba = stroke,
            UseCurrentColorForStroke = false
        };
    }
}

/// <summary>Immutable collection of vector path layers attached to a single <see cref="NodeArena"/> node.</summary>
public sealed class NodeVectorPathSpec
{
    public VectorPathLayer[] Layers { get; }

    public NodeVectorPathSpec(params VectorPathLayer[] layers)
    {
        ArgumentNullException.ThrowIfNull(layers);
        Layers = layers;
    }

    public static NodeVectorPathSpec FromLayer(in VectorPathLayer layer) => new(layer);
}

/// <summary>
/// Arena-attached generational vector path store allowing components (such as <c>AntIcon</c>, <c>AntProgress</c>,
/// <c>AntEmpty</c>, and <c>AntResult</c>) to bind native GPU vector geometry directly to <see cref="NodeArena"/>
/// nodes without holding a reference to <c>RenderFramePipeline</c>.
/// </summary>
public sealed class VectorPathTable
{
    private static readonly ConditionalWeakTable<NodeArena, VectorPathTable> Tables = new();

    private readonly Dictionary<int, (byte Generation, NodeVectorPathSpec Spec)> _entries = new();

    /// <summary>Gets or creates the <see cref="VectorPathTable"/> associated with <paramref name="arena"/>.</summary>
    public static VectorPathTable For(NodeArena arena)
    {
        ArgumentNullException.ThrowIfNull(arena);
        return Tables.GetValue(arena, static _ => new VectorPathTable());
    }

    /// <summary>Returns the existing <see cref="VectorPathTable"/> for <paramref name="arena"/> without allocating if none was created.</summary>
    public static VectorPathTable? TryGetFor(NodeArena arena)
        => Tables.TryGetValue(arena, out var table) ? table : null;

    /// <summary>Number of stored slot entries.</summary>
    public int Count => _entries.Count;

    /// <summary>Attaches or clears vector path geometry for <paramref name="node"/> and marks the node paint-dirty.</summary>
    public void Set(NodeArena arena, NodeId node, NodeVectorPathSpec? spec)
    {
        ArgumentNullException.ThrowIfNull(arena);
        if (node.IsNone) return;

        if (spec is null || spec.Layers.Length == 0)
        {
            if (_entries.TryGetValue(node.Index, out var existing)
                && existing.Generation == node.Generation
                && _entries.Remove(node.Index)
                && arena.IsAlive(node))
            {
                arena.MarkDirty(node, DirtyFlags.Paint);
            }
            return;
        }

        if (!arena.IsAlive(node)) return;

        _entries[node.Index] = (node.Generation, spec);
        arena.MarkDirty(node, DirtyFlags.Paint);
    }

    /// <summary>Convenience overload attaching a single <see cref="VectorPathLayer"/>.</summary>
    public void SetLayer(NodeArena arena, NodeId node, in VectorPathLayer layer)
        => Set(arena, node, NodeVectorPathSpec.FromLayer(in layer));

    /// <summary>Removes any vector path entry associated with <paramref name="node"/>.</summary>
    public void Clear(NodeArena arena, NodeId node) => Set(arena, node, spec: null);

    /// <summary>Zero-allocation lookup returning live vector path geometry for <paramref name="node"/>.</summary>
    public bool TryGet(NodeArena arena, NodeId node, out NodeVectorPathSpec? spec)
    {
        ArgumentNullException.ThrowIfNull(arena);
        if (!node.IsNone
            && arena.IsAlive(node)
            && _entries.TryGetValue(node.Index, out var entry)
            && entry.Generation == node.Generation)
        {
            spec = entry.Spec;
            return true;
        }
        spec = null;
        return false;
    }
}
