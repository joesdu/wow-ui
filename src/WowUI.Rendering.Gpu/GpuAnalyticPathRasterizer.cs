using System.Buffers;
using System.Numerics;
using System.Runtime.CompilerServices;
using WowUI.Style;

namespace WowUI.Rendering.Gpu;

/// <summary>
/// Zero-LINQ, <see cref="ArrayPool{T}"/>-backed exact 256-level analytical scanline coverage vector rasterizer
/// supporting <see cref="VectorPathVerb.MoveTo"/>, <see cref="VectorPathVerb.LineTo"/>, <see cref="VectorPathVerb.QuadTo"/>,
/// <see cref="VectorPathVerb.CubicTo"/>, <see cref="VectorPathVerb.Close"/>, <see cref="VectorFillRule.NonZero"/>,
/// <see cref="VectorFillRule.EvenOdd"/>, and stroked outlines with <see cref="VectorStrokeCap"/> and <see cref="VectorStrokeJoin"/>.
/// </summary>
internal static class GpuAnalyticPathRasterizer
{
    private const float CurveFlatnessTolerancePx = 0.22f;
    private const float DefaultMiterLimit = 4.0f;
    private const int MaxBezierSubdivisionDepth = 10;

    private struct QuadSeg(float x0, float y0, float cx, float cy, float x1, float y1, int depth)
    {
        public float X0 = x0, Y0 = y0, Cx = cx, Cy = cy, X1 = x1, Y1 = y1;
        public int Depth = depth;
    }

    private struct CubicSeg(float x0, float y0, float c1x, float c1y, float c2x, float c2y, float x1, float y1, int depth)
    {
        public float X0 = x0, Y0 = y0, C1X = c1x, C1Y = c1y, C2X = c2x, C2Y = c2y, X1 = x1, Y1 = y1;
        public int Depth = depth;
    }

    private struct EdgeAccumulator
    {
        public float[] Delta;
        public int Width;
        public int Height;
        public int Stride;
        public int MinRow;
        public int MaxRow;

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public void AddDirectedEdge(float x0, float y0, float x1, float y1)
        {
            if (!float.IsFinite(x0) || !float.IsFinite(y0) || !float.IsFinite(x1) || !float.IsFinite(y1))
            {
                return;
            }

            if (MathF.Abs(y1 - y0) <= 1e-6f)
            {
                return;
            }

            float dir;
            float ax, ay, bx, by;
            if (y1 > y0)
            {
                dir = 1f;
                ax = x0; ay = y0;
                bx = x1; by = y1;
            }
            else
            {
                dir = -1f;
                ax = x1; ay = y1;
                bx = x0; by = y0;
            }

            var hFloat = (float)Height;
            if (by <= 0f || ay >= hFloat)
            {
                return;
            }

            var dxdy = (bx - ax) / (by - ay);
            if (ay < 0f)
            {
                ax += (0f - ay) * dxdy;
                ay = 0f;
            }
            if (by > hFloat)
            {
                bx -= (by - hFloat) * dxdy;
                by = hFloat;
            }
            if (by <= ay)
            {
                return;
            }

            var firstRow = Math.Clamp((int)MathF.Floor(ay), 0, Height - 1);
            var lastRow = Math.Clamp((int)MathF.Floor(by - 1e-6f), firstRow, Height - 1);
            if (firstRow < MinRow) MinRow = firstRow;
            if (lastRow > MaxRow) MaxRow = lastRow;

            var wFloat = (float)Width;
            for (var row = firstRow; row <= lastRow; row++)
            {
                var sy0 = MathF.Max(ay, row);
                var sy1 = MathF.Min(by, row + 1f);
                var dy = sy1 - sy0;
                if (dy <= 1e-7f) continue;

                var sx0 = ax + (sy0 - ay) * dxdy;
                var sx1 = ax + (sy1 - ay) * dxdy;
                var xLeft = MathF.Min(sx0, sx1);
                var xRight = MathF.Max(sx0, sx1);

                if (xLeft >= wFloat)
                {
                    continue;
                }

                var signedDy = dir * dy;
                var rowBase = row * Stride;
                if (xRight <= 0f)
                {
                    Delta[rowBase] += signedDy;
                    continue;
                }

                var spanX = xRight - xLeft;
                if (spanX <= 1e-6f)
                {
                    var col = (int)MathF.Floor(xLeft);
                    if ((uint)col < (uint)Width)
                    {
                        var cov = signedDy * ((col + 1f) - xLeft);
                        Delta[rowBase + col] += cov;
                        Delta[rowBase + col + 1] += signedDy - cov;
                    }
                    else if (col < 0)
                    {
                        Delta[rowBase] += signedDy;
                    }
                    continue;
                }

                var firstCol = xLeft >= 0f ? (int)MathF.Floor(xLeft) : -1;
                if (firstCol >= 0 && firstCol < Width && xRight <= firstCol + 1f)
                {
                    var cov = signedDy * ((firstCol + 1f) - 0.5f * (xLeft + xRight));
                    Delta[rowBase + firstCol] += cov;
                    Delta[rowBase + firstCol + 1] += signedDy - cov;
                    continue;
                }

                var dydx = signedDy / spanX;
                var curX = xLeft;
                if (curX < 0f)
                {
                    Delta[rowBase] += (0f - curX) * dydx;
                    curX = 0f;
                }

                var endX = MathF.Min(xRight, wFloat);
                var c = Math.Clamp((int)MathF.Floor(curX), 0, Width - 1);
                while (c < Width && curX < endX)
                {
                    var nextX = MathF.Min(endX, c + 1f);
                    var segDx = nextX - curX;
                    if (segDx > 0f)
                    {
                        var segSignedDy = segDx * dydx;
                        var cov = segSignedDy * ((c + 1f) - 0.5f * (curX + nextX));
                        Delta[rowBase + c] += cov;
                        Delta[rowBase + c + 1] += segSignedDy - cov;
                    }
                    curX = nextX;
                    c++;
                }
            }
        }
    }

    /// <summary>
    /// Rasterizes the filled interior of <paramref name="path"/> into an 8-bit coverage mask (<c>maskWidth * maskHeight</c> bytes)
    /// using exact analytical scanline area integration (equivalent to 256x supersampling with zero MSAA).
    /// </summary>
    public static bool RasterizeFill(
        VectorPath path,
        int maskWidth,
        int maskHeight,
        float scaleX,
        float scaleY,
        float offsetX,
        float offsetY,
        VectorFillRule fillRule,
        Span<byte> destinationAlpha)
    {
        if (maskWidth <= 0 || maskHeight <= 0 || destinationAlpha.Length < maskWidth * maskHeight)
        {
            return false;
        }

        destinationAlpha.Slice(0, maskWidth * maskHeight).Clear();
        var verbs = path.Verbs;
        var points = path.Points;
        if (verbs.IsEmpty) return false;

        var stride = maskWidth + 1;
        var totalFloats = stride * maskHeight;
        var rented = ArrayPool<float>.Shared.Rent(totalFloats);
        rented.AsSpan(0, totalFloats).Clear();

        try
        {
            var acc = new EdgeAccumulator
            {
                Delta = rented,
                Width = maskWidth,
                Height = maskHeight,
                Stride = stride,
                MinRow = maskHeight,
                MaxRow = -1
            };

            var curX = 0f;
            var curY = 0f;
            var startX = 0f;
            var startY = 0f;
            var hasSubpath = false;
            var pi = 0;

            for (var i = 0; i < verbs.Length; i++)
            {
                switch (verbs[i])
                {
                    case VectorPathVerb.MoveTo:
                    {
                        if (hasSubpath && (curX != startX || curY != startY))
                        {
                            acc.AddDirectedEdge(curX, curY, startX, startY);
                        }
                        curX = startX = offsetX + points[pi] * scaleX;
                        curY = startY = offsetY + points[pi + 1] * scaleY;
                        pi += 2;
                        hasSubpath = true;
                        break;
                    }

                    case VectorPathVerb.LineTo:
                    {
                        var nx = offsetX + points[pi] * scaleX;
                        var ny = offsetY + points[pi + 1] * scaleY;
                        pi += 2;
                        if (!hasSubpath)
                        {
                            startX = curX = nx;
                            startY = curY = ny;
                            hasSubpath = true;
                        }
                        else
                        {
                            acc.AddDirectedEdge(curX, curY, nx, ny);
                            curX = nx;
                            curY = ny;
                        }
                        break;
                    }

                    case VectorPathVerb.QuadTo:
                    {
                        var cx = offsetX + points[pi] * scaleX;
                        var cy = offsetY + points[pi + 1] * scaleY;
                        var nx = offsetX + points[pi + 2] * scaleX;
                        var ny = offsetY + points[pi + 3] * scaleY;
                        pi += 4;
                        if (!hasSubpath)
                        {
                            startX = curX;
                            startY = curY;
                            hasSubpath = true;
                        }
                        FlattenQuadToEdges(ref acc, curX, curY, cx, cy, nx, ny);
                        curX = nx;
                        curY = ny;
                        break;
                    }

                    case VectorPathVerb.CubicTo:
                    {
                        var c1x = offsetX + points[pi] * scaleX;
                        var c1y = offsetY + points[pi + 1] * scaleY;
                        var c2x = offsetX + points[pi + 2] * scaleX;
                        var c2y = offsetY + points[pi + 3] * scaleY;
                        var nx = offsetX + points[pi + 4] * scaleX;
                        var ny = offsetY + points[pi + 5] * scaleY;
                        pi += 6;
                        if (!hasSubpath)
                        {
                            startX = curX;
                            startY = curY;
                            hasSubpath = true;
                        }
                        FlattenCubicToEdges(ref acc, curX, curY, c1x, c1y, c2x, c2y, nx, ny);
                        curX = nx;
                        curY = ny;
                        break;
                    }

                    case VectorPathVerb.Close:
                    {
                        if (hasSubpath)
                        {
                            if (curX != startX || curY != startY)
                            {
                                acc.AddDirectedEdge(curX, curY, startX, startY);
                            }
                            curX = startX;
                            curY = startY;
                            hasSubpath = false;
                        }
                        break;
                    }
                }
            }

            if (hasSubpath && (curX != startX || curY != startY))
            {
                acc.AddDirectedEdge(curX, curY, startX, startY);
            }

            return ResolveCoverageRows(in acc, fillRule, destinationAlpha);
        }
        finally
        {
            ArrayPool<float>.Shared.Return(rented);
        }
    }

    /// <summary>
    /// Expands <paramref name="path"/> into stroked geometry in ViewBox space (honoring <paramref name="strokeCap"/>,
    /// <paramref name="strokeJoin"/>, and <paramref name="miterLimit"/>), transforms into physical mask space, and
    /// rasterizes exact 256-level <see cref="VectorFillRule.NonZero"/> coverage into <paramref name="destinationAlpha"/>.
    /// </summary>
    public static bool RasterizeStroke(
        VectorPath path,
        int maskWidth,
        int maskHeight,
        float scaleX,
        float scaleY,
        float offsetX,
        float offsetY,
        float strokeWidthViewBox,
        VectorStrokeCap strokeCap,
        VectorStrokeJoin strokeJoin,
        Span<byte> destinationAlpha,
        float miterLimit = DefaultMiterLimit)
    {
        if (maskWidth <= 0
            || maskHeight <= 0
            || strokeWidthViewBox <= 0f
            || destinationAlpha.Length < maskWidth * maskHeight)
        {
            return false;
        }

        destinationAlpha.Slice(0, maskWidth * maskHeight).Clear();
        var verbs = path.Verbs;
        var points = path.Points;
        if (verbs.IsEmpty) return false;

        var maxScale = MathF.Max(MathF.Max(MathF.Abs(scaleX), MathF.Abs(scaleY)), 1e-3f);
        var tolViewBox = CurveFlatnessTolerancePx / maxScale;
        var halfW = strokeWidthViewBox * 0.5f;
        var effectiveMiterLimit = miterLimit >= 1f ? miterLimit : 1f;

        var stride = maskWidth + 1;
        var totalFloats = stride * maskHeight;
        var rentedDelta = ArrayPool<float>.Shared.Rent(totalFloats);
        rentedDelta.AsSpan(0, totalFloats).Clear();

        var polyBuf = ArrayPool<Vector2>.Shared.Rent(256);
        var polyCount = 0;

        try
        {
            var acc = new EdgeAccumulator
            {
                Delta = rentedDelta,
                Width = maskWidth,
                Height = maskHeight,
                Stride = stride,
                MinRow = maskHeight,
                MaxRow = -1
            };

            // Flip CCW orientation sign when transform determinant is negative so NonZero winding remains consistent.
            var orientSign = (scaleX * scaleY) < 0f ? -1f : 1f;
            var hasSubpath = false;
            var subStart = Vector2.Zero;
            var cur = Vector2.Zero;
            var pi = 0;

            for (var i = 0; i < verbs.Length; i++)
            {
                switch (verbs[i])
                {
                    case VectorPathVerb.MoveTo:
                    {
                        if (hasSubpath && polyCount > 0)
                        {
                            EmitStrokedSubpath(
                                ref acc,
                                polyBuf.AsSpan(0, polyCount),
                                isClosed: false,
                                halfW,
                                strokeCap,
                                strokeJoin,
                                effectiveMiterLimit,
                                maxScale,
                                scaleX,
                                scaleY,
                                offsetX,
                                offsetY,
                                orientSign);
                            polyCount = 0;
                        }

                        cur = subStart = new Vector2(points[pi], points[pi + 1]);
                        pi += 2;
                        AppendSubpathPoint(ref polyBuf, ref polyCount, cur);
                        hasSubpath = true;
                        break;
                    }

                    case VectorPathVerb.LineTo:
                    {
                        var next = new Vector2(points[pi], points[pi + 1]);
                        pi += 2;
                        if (!hasSubpath)
                        {
                            subStart = next;
                            hasSubpath = true;
                        }
                        AppendSubpathPoint(ref polyBuf, ref polyCount, next);
                        cur = next;
                        break;
                    }

                    case VectorPathVerb.QuadTo:
                    {
                        var ctrl = new Vector2(points[pi], points[pi + 1]);
                        var next = new Vector2(points[pi + 2], points[pi + 3]);
                        pi += 4;
                        if (!hasSubpath)
                        {
                            subStart = cur;
                            AppendSubpathPoint(ref polyBuf, ref polyCount, cur);
                            hasSubpath = true;
                        }
                        FlattenQuadToPoints(ref polyBuf, ref polyCount, cur, ctrl, next, tolViewBox);
                        cur = next;
                        break;
                    }

                    case VectorPathVerb.CubicTo:
                    {
                        var c1 = new Vector2(points[pi], points[pi + 1]);
                        var c2 = new Vector2(points[pi + 2], points[pi + 3]);
                        var next = new Vector2(points[pi + 4], points[pi + 5]);
                        pi += 6;
                        if (!hasSubpath)
                        {
                            subStart = cur;
                            AppendSubpathPoint(ref polyBuf, ref polyCount, cur);
                            hasSubpath = true;
                        }
                        FlattenCubicToPoints(ref polyBuf, ref polyCount, cur, c1, c2, next, tolViewBox);
                        cur = next;
                        break;
                    }

                    case VectorPathVerb.Close:
                    {
                        if (hasSubpath && polyCount > 0)
                        {
                            EmitStrokedSubpath(
                                ref acc,
                                polyBuf.AsSpan(0, polyCount),
                                isClosed: true,
                                halfW,
                                strokeCap,
                                strokeJoin,
                                effectiveMiterLimit,
                                maxScale,
                                scaleX,
                                scaleY,
                                offsetX,
                                offsetY,
                                orientSign);
                            polyCount = 0;
                            cur = subStart;
                            hasSubpath = false;
                        }
                        break;
                    }
                }
            }

            if (hasSubpath && polyCount > 0)
            {
                EmitStrokedSubpath(
                    ref acc,
                    polyBuf.AsSpan(0, polyCount),
                    isClosed: false,
                    halfW,
                    strokeCap,
                    strokeJoin,
                    effectiveMiterLimit,
                    maxScale,
                    scaleX,
                    scaleY,
                    offsetX,
                    offsetY,
                    orientSign);
            }

            return ResolveCoverageRows(in acc, VectorFillRule.NonZero, destinationAlpha);
        }
        finally
        {
            ArrayPool<Vector2>.Shared.Return(polyBuf);
            ArrayPool<float>.Shared.Return(rentedDelta);
        }
    }

    private static bool ResolveCoverageRows(
        in EdgeAccumulator acc,
        VectorFillRule fillRule,
        Span<byte> destinationAlpha)
    {
        if (acc.MaxRow < acc.MinRow)
        {
            return false;
        }

        var hasAnyNonZero = false;
        var width = acc.Width;
        var stride = acc.Stride;
        var delta = acc.Delta;

        for (var row = acc.MinRow; row <= acc.MaxRow; row++)
        {
            var srcBase = row * stride;
            var dstBase = row * width;
            var winding = 0f;

            if (fillRule == VectorFillRule.NonZero)
            {
                for (var x = 0; x < width; x++)
                {
                    winding += delta[srcBase + x];
                    var cov = MathF.Min(1f, MathF.Abs(winding));
                    if (cov > (0.5f / 255f))
                    {
                        var alpha = (byte)Math.Clamp((int)(cov * 255f + 0.5f), 0, 255);
                        if (alpha != 0)
                        {
                            destinationAlpha[dstBase + x] = alpha;
                            hasAnyNonZero = true;
                        }
                    }
                }
            }
            else
            {
                for (var x = 0; x < width; x++)
                {
                    winding += delta[srcBase + x];
                    var mod2 = winding - 2f * MathF.Floor(winding * 0.5f);
                    var cov = mod2 > 1f ? 2f - mod2 : mod2;
                    if (cov > (0.5f / 255f))
                    {
                        var alpha = (byte)Math.Clamp((int)(cov * 255f + 0.5f), 0, 255);
                        if (alpha != 0)
                        {
                            destinationAlpha[dstBase + x] = alpha;
                            hasAnyNonZero = true;
                        }
                    }
                }
            }
        }

        return hasAnyNonZero;
    }

    private static void EmitStrokedSubpath(
        ref EdgeAccumulator acc,
        ReadOnlySpan<Vector2> rawPts,
        bool isClosed,
        float halfW,
        VectorStrokeCap cap,
        VectorStrokeJoin join,
        float miterLimit,
        float maxScale,
        float scaleX,
        float scaleY,
        float offsetX,
        float offsetY,
        float orientSign)
    {
        var count = rawPts.Length;
        if (isClosed && count >= 2 && Vector2.DistanceSquared(rawPts[0], rawPts[count - 1]) <= 1e-8f)
        {
            count--;
        }

        if (count <= 1)
        {
            if (count == 1)
            {
                EmitZeroLengthCap(ref acc, rawPts[0], halfW, cap, maxScale, scaleX, scaleY, offsetX, offsetY, orientSign);
            }
            return;
        }

        var segCount = isClosed ? count : (count - 1);
        var physHalfRadius = halfW * maxScale;
        var arcStepsHalfPi = Math.Clamp((int)MathF.Ceiling(physHalfRadius * 0.75f), 3, 24);

        // Emit each stroke ribbon segment as a consistently oriented (+1 winding) closed quad.
        for (var i = 0; i < segCount; i++)
        {
            var p0 = rawPts[i];
            var p1 = rawPts[(i + 1) % count];
            var diff = p1 - p0;
            var len = diff.Length();
            if (len <= 1e-5f) continue;

            var dir = diff / len;
            var n = new Vector2(-dir.Y, dir.X) * (halfW * orientSign);

            var a = p0 - n;
            var b = p1 - n;
            var c = p1 + n;
            var d = p0 + n;

            EmitTransformedQuad(ref acc, a, b, c, d, scaleX, scaleY, offsetX, offsetY);
        }

        // Emit vertex joins at interior corners (and all corners when closed).
        for (var i = 0; i < count; i++)
        {
            if (!isClosed && (i == 0 || i == count - 1))
            {
                continue;
            }

            var prevIdx = (i - 1 + count) % count;
            var nextIdx = (i + 1) % count;
            var pPrev = rawPts[prevIdx];
            var pCur = rawPts[i];
            var pNext = rawPts[nextIdx];

            var v0 = pCur - pPrev;
            var v1 = pNext - pCur;
            var l0 = v0.Length();
            var l1 = v1.Length();
            if (l0 <= 1e-5f || l1 <= 1e-5f) continue;

            var d0 = v0 / l0;
            var d1 = v1 / l1;
            var cross = (d0.X * d1.Y - d0.Y * d1.X) * orientSign;
            if (MathF.Abs(cross) <= 1e-5f && Vector2.Dot(d0, d1) > 0f)
            {
                continue;
            }

            // Outer turn normal vectors pointing toward the exposed wedge at pCur.
            Vector2 n0;
            Vector2 n1;
            var turnSign = cross < 0f ? 1f : -1f;
            n0 = new Vector2(-d0.Y, d0.X) * (orientSign * turnSign);
            n1 = new Vector2(-d1.Y, d1.X) * (orientSign * turnSign);

            EmitCornerJoinWedge(
                ref acc,
                pCur,
                n0,
                n1,
                turnSign,
                halfW,
                join,
                miterLimit,
                arcStepsHalfPi,
                scaleX,
                scaleY,
                offsetX,
                offsetY);
        }

        if (!isClosed && cap != VectorStrokeCap.Butt)
        {
            // Start cap at rawPts[0]
            var startIdx1 = 1;
            while (startIdx1 < count && Vector2.DistanceSquared(rawPts[0], rawPts[startIdx1]) <= 1e-10f) startIdx1++;
            if (startIdx1 < count)
            {
                var dStart = Vector2.Normalize(rawPts[startIdx1] - rawPts[0]);
                EmitEndpointCap(ref acc, rawPts[0], -dStart, halfW, cap, arcStepsHalfPi, scaleX, scaleY, offsetX, offsetY, orientSign);
            }

            // End cap at rawPts[count - 1]
            var endPrev = count - 2;
            while (endPrev >= 0 && Vector2.DistanceSquared(rawPts[count - 1], rawPts[endPrev]) <= 1e-10f) endPrev--;
            if (endPrev >= 0)
            {
                var dEnd = Vector2.Normalize(rawPts[count - 1] - rawPts[endPrev]);
                EmitEndpointCap(ref acc, rawPts[count - 1], dEnd, halfW, cap, arcStepsHalfPi, scaleX, scaleY, offsetX, offsetY, orientSign);
            }
        }
    }

    private static void EmitCornerJoinWedge(
        ref EdgeAccumulator acc,
        Vector2 center,
        Vector2 n0,
        Vector2 n1,
        float turnSign,
        float halfW,
        VectorStrokeJoin join,
        float miterLimit,
        int arcStepsHalfPi,
        float scaleX,
        float scaleY,
        float offsetX,
        float offsetY)
    {
        var b0 = center + n0 * halfW;
        var b1 = center + n1 * halfW;

        if (join == VectorStrokeJoin.Round)
        {
            var a0 = MathF.Atan2(n0.Y, n0.X);
            var a1 = MathF.Atan2(n1.Y, n1.X);
            var delta = a1 - a0;
            while (delta <= -MathF.PI) delta += 2f * MathF.PI;
            while (delta > MathF.PI) delta -= 2f * MathF.PI;

            var steps = Math.Max(2, (int)MathF.Ceiling(MathF.Abs(delta) / (MathF.PI * 0.5f) * arcStepsHalfPi));
            var prev = b0;
            for (var s = 1; s <= steps; s++)
            {
                var ang = a0 + delta * (s / (float)steps);
                var (sinA, cosA) = MathF.SinCos(ang);
                var cur = s == steps ? b1 : center + new Vector2(cosA, sinA) * halfW;
                if (delta >= 0f)
                {
                    EmitTransformedTriangle(ref acc, center, prev, cur, scaleX, scaleY, offsetX, offsetY);
                }
                else
                {
                    EmitTransformedTriangle(ref acc, center, cur, prev, scaleX, scaleY, offsetX, offsetY);
                }
                prev = cur;
            }
            return;
        }

        if (join == VectorStrokeJoin.Miter)
        {
            var denom = 1f + Vector2.Dot(n0, n1);
            if (denom > 1e-5f && (2f / denom) <= (miterLimit * miterLimit))
            {
                var miterPt = center + (n0 + n1) * (halfW / denom);
                if (turnSign > 0f)
                {
                    // n0 -> n1 sweeps clockwise in screen space (+X right, +Y down) when turnSign < 0; verify winding via signed area!
                    EmitPositiveWindingQuad(ref acc, center, b0, miterPt, b1, scaleX, scaleY, offsetX, offsetY);
                }
                else
                {
                    EmitPositiveWindingQuad(ref acc, center, b0, miterPt, b1, scaleX, scaleY, offsetX, offsetY);
                }
                return;
            }
        }

        // Bevel join (or miter-limit fallback)
        EmitPositiveWindingTriangle(ref acc, center, b0, b1, scaleX, scaleY, offsetX, offsetY);
    }

    private static void EmitEndpointCap(
        ref EdgeAccumulator acc,
        Vector2 endpoint,
        Vector2 outwardDir,
        float halfW,
        VectorStrokeCap cap,
        int arcStepsHalfPi,
        float scaleX,
        float scaleY,
        float offsetX,
        float offsetY,
        float orientSign)
    {
        var n = new Vector2(-outwardDir.Y, outwardDir.X) * (halfW * orientSign);
        var ext = outwardDir * halfW;

        if (cap == VectorStrokeCap.Square)
        {
            var a = endpoint - n;
            var b = endpoint - n + ext;
            var c = endpoint + n + ext;
            var d = endpoint + n;
            EmitTransformedQuad(ref acc, a, b, c, d, scaleX, scaleY, offsetX, offsetY);
            return;
        }

        if (cap == VectorStrokeCap.Round)
        {
            var startN = -n;
            var a0 = MathF.Atan2(startN.Y, startN.X);
            var sweep = MathF.PI * orientSign;
            // Verify midpoint of sweep points along +outwardDir; flip sweep direction if needed.
            var (midSin, midCos) = MathF.SinCos(a0 + sweep * 0.5f);
            if (Vector2.Dot(new Vector2(midCos, midSin), outwardDir) < 0f)
            {
                sweep = -sweep;
            }

            var steps = Math.Max(4, arcStepsHalfPi * 2);
            var prev = endpoint + startN;
            for (var s = 1; s <= steps; s++)
            {
                var ang = a0 + sweep * (s / (float)steps);
                var (sinA, cosA) = MathF.SinCos(ang);
                var cur = s == steps ? (endpoint + n) : (endpoint + new Vector2(cosA, sinA) * halfW);
                EmitPositiveWindingTriangle(ref acc, endpoint, prev, cur, scaleX, scaleY, offsetX, offsetY);
                prev = cur;
            }
        }
    }

    private static void EmitZeroLengthCap(
        ref EdgeAccumulator acc,
        Vector2 pt,
        float halfW,
        VectorStrokeCap cap,
        float maxScale,
        float scaleX,
        float scaleY,
        float offsetX,
        float offsetY,
        float orientSign)
    {
        if (cap == VectorStrokeCap.Butt) return;

        if (cap == VectorStrokeCap.Square)
        {
            var dx = new Vector2(halfW, 0f);
            var dy = new Vector2(0f, halfW * orientSign);
            EmitTransformedQuad(ref acc, pt - dx - dy, pt + dx - dy, pt + dx + dy, pt - dx + dy, scaleX, scaleY, offsetX, offsetY);
            return;
        }

        var steps = Math.Clamp((int)MathF.Ceiling(halfW * maxScale * 3f), 12, 64);
        var prev = pt + new Vector2(halfW, 0f);
        for (var s = 1; s <= steps; s++)
        {
            var ang = (2f * MathF.PI * s) / steps;
            var (sinA, cosA) = MathF.SinCos(ang);
            var cur = pt + new Vector2(cosA, sinA) * halfW;
            EmitPositiveWindingTriangle(ref acc, pt, prev, cur, scaleX, scaleY, offsetX, offsetY);
            prev = cur;
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void EmitTransformedQuad(
        ref EdgeAccumulator acc,
        Vector2 a,
        Vector2 b,
        Vector2 c,
        Vector2 d,
        float scaleX,
        float scaleY,
        float offsetX,
        float offsetY)
    {
        var ax = offsetX + a.X * scaleX; var ay = offsetY + a.Y * scaleY;
        var bx = offsetX + b.X * scaleX; var by = offsetY + b.Y * scaleY;
        var cx = offsetX + c.X * scaleX; var cy = offsetY + c.Y * scaleY;
        var dx = offsetX + d.X * scaleX; var dy = offsetY + d.Y * scaleY;

        var signedArea2 = (bx - ax) * (cy - ay) - (by - ay) * (cx - ax);
        if (signedArea2 >= 0f)
        {
            acc.AddDirectedEdge(ax, ay, bx, by);
            acc.AddDirectedEdge(bx, by, cx, cy);
            acc.AddDirectedEdge(cx, cy, dx, dy);
            acc.AddDirectedEdge(dx, dy, ax, ay);
        }
        else
        {
            acc.AddDirectedEdge(ax, ay, dx, dy);
            acc.AddDirectedEdge(dx, dy, cx, cy);
            acc.AddDirectedEdge(cx, cy, bx, by);
            acc.AddDirectedEdge(bx, by, ax, ay);
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void EmitPositiveWindingQuad(
        ref EdgeAccumulator acc,
        Vector2 a,
        Vector2 b,
        Vector2 c,
        Vector2 d,
        float scaleX,
        float scaleY,
        float offsetX,
        float offsetY)
    {
        EmitPositiveWindingTriangle(ref acc, a, b, c, scaleX, scaleY, offsetX, offsetY);
        EmitPositiveWindingTriangle(ref acc, a, c, d, scaleX, scaleY, offsetX, offsetY);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void EmitTransformedTriangle(
        ref EdgeAccumulator acc,
        Vector2 a,
        Vector2 b,
        Vector2 c,
        float scaleX,
        float scaleY,
        float offsetX,
        float offsetY)
        => EmitPositiveWindingTriangle(ref acc, a, b, c, scaleX, scaleY, offsetX, offsetY);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void EmitPositiveWindingTriangle(
        ref EdgeAccumulator acc,
        Vector2 a,
        Vector2 b,
        Vector2 c,
        float scaleX,
        float scaleY,
        float offsetX,
        float offsetY)
    {
        var ax = offsetX + a.X * scaleX; var ay = offsetY + a.Y * scaleY;
        var bx = offsetX + b.X * scaleX; var by = offsetY + b.Y * scaleY;
        var cx = offsetX + c.X * scaleX; var cy = offsetY + c.Y * scaleY;

        var cross = (bx - ax) * (cy - ay) - (by - ay) * (cx - ax);
        if (MathF.Abs(cross) <= 1e-7f) return;

        if (cross > 0f)
        {
            acc.AddDirectedEdge(ax, ay, bx, by);
            acc.AddDirectedEdge(bx, by, cx, cy);
            acc.AddDirectedEdge(cx, cy, ax, ay);
        }
        else
        {
            acc.AddDirectedEdge(ax, ay, cx, cy);
            acc.AddDirectedEdge(cx, cy, bx, by);
            acc.AddDirectedEdge(bx, by, ax, ay);
        }
    }

    private static void AppendSubpathPoint(ref Vector2[] buf, ref int count, Vector2 pt)
    {
        if (count > 0 && Vector2.DistanceSquared(buf[count - 1], pt) <= 1e-10f)
        {
            return;
        }

        if (count == buf.Length)
        {
            var next = ArrayPool<Vector2>.Shared.Rent(buf.Length * 2);
            buf.AsSpan(0, count).CopyTo(next);
            ArrayPool<Vector2>.Shared.Return(buf);
            buf = next;
        }

        buf[count++] = pt;
    }

    private static void FlattenQuadToEdges(
        ref EdgeAccumulator acc,
        float x0,
        float y0,
        float cx,
        float cy,
        float x1,
        float y1)
    {
        Span<QuadSeg> stack = stackalloc QuadSeg[MaxBezierSubdivisionDepth + 1];
        var sp = 0;
        stack[sp++] = new QuadSeg(x0, y0, cx, cy, x1, y1, 0);
        var tolSq = CurveFlatnessTolerancePx * CurveFlatnessTolerancePx * 16f;

        while (sp > 0)
        {
            var s = stack[--sp];
            // Distance of midpoint from chord is 0.25 * |P0 - 2*C + P1|
            var dx = s.X0 - 2f * s.Cx + s.X1;
            var dy = s.Y0 - 2f * s.Cy + s.Y1;
            if (s.Depth >= MaxBezierSubdivisionDepth || (dx * dx + dy * dy) <= tolSq)
            {
                acc.AddDirectedEdge(s.X0, s.Y0, s.X1, s.Y1);
                continue;
            }

            var m01x = (s.X0 + s.Cx) * 0.5f;
            var m01y = (s.Y0 + s.Cy) * 0.5f;
            var m12x = (s.Cx + s.X1) * 0.5f;
            var m12y = (s.Cy + s.Y1) * 0.5f;
            var midX = (m01x + m12x) * 0.5f;
            var midY = (m01y + m12y) * 0.5f;

            stack[sp++] = new QuadSeg(midX, midY, m12x, m12y, s.X1, s.Y1, s.Depth + 1);
            stack[sp++] = new QuadSeg(s.X0, s.Y0, m01x, m01y, midX, midY, s.Depth + 1);
        }
    }

    private static void FlattenCubicToEdges(
        ref EdgeAccumulator acc,
        float x0,
        float y0,
        float c1x,
        float c1y,
        float c2x,
        float c2y,
        float x1,
        float y1)
    {
        Span<CubicSeg> stack = stackalloc CubicSeg[MaxBezierSubdivisionDepth + 1];
        var sp = 0;
        stack[sp++] = new CubicSeg(x0, y0, c1x, c1y, c2x, c2y, x1, y1, 0);
        var tolSq = CurveFlatnessTolerancePx * CurveFlatnessTolerancePx * (16f / 9f);

        while (sp > 0)
        {
            var s = stack[--sp];
            // Hain-Ahmad cubic flatness bound: max deviation <= (3/4) * max(|2*C1 - P0 - C2|, |2*C2 - C1 - P1|) / 3
            var ux = 3f * s.C1X - 2f * s.X0 - s.X1;
            var uy = 3f * s.C1Y - 2f * s.Y0 - s.Y1;
            var vx = 3f * s.C2X - s.X0 - 2f * s.X1;
            var vy = 3f * s.C2Y - s.Y0 - 2f * s.Y1;
            var errSq = MathF.Max(ux * ux, vx * vx) + MathF.Max(uy * uy, vy * vy);
            if (s.Depth >= MaxBezierSubdivisionDepth || errSq <= tolSq * 9f)
            {
                acc.AddDirectedEdge(s.X0, s.Y0, s.X1, s.Y1);
                continue;
            }

            var p01x = (s.X0 + s.C1X) * 0.5f;
            var p01y = (s.Y0 + s.C1Y) * 0.5f;
            var p12x = (s.C1X + s.C2X) * 0.5f;
            var p12y = (s.C1Y + s.C2Y) * 0.5f;
            var p23x = (s.C2X + s.X1) * 0.5f;
            var p23y = (s.C2Y + s.Y1) * 0.5f;
            var p012x = (p01x + p12x) * 0.5f;
            var p012y = (p01y + p12y) * 0.5f;
            var p123x = (p12x + p23x) * 0.5f;
            var p123y = (p12y + p23y) * 0.5f;
            var midX = (p012x + p123x) * 0.5f;
            var midY = (p012y + p123y) * 0.5f;

            stack[sp++] = new CubicSeg(midX, midY, p123x, p123y, p23x, p23y, s.X1, s.Y1, s.Depth + 1);
            stack[sp++] = new CubicSeg(s.X0, s.Y0, p01x, p01y, p012x, p012y, midX, midY, s.Depth + 1);
        }
    }

    private static void FlattenQuadToPoints(
        ref Vector2[] polyBuf,
        ref int polyCount,
        Vector2 p0,
        Vector2 c,
        Vector2 p1,
        float tol)
    {
        Span<QuadSeg> stack = stackalloc QuadSeg[MaxBezierSubdivisionDepth + 1];
        var sp = 0;
        stack[sp++] = new QuadSeg(p0.X, p0.Y, c.X, c.Y, p1.X, p1.Y, 0);
        var tolSq = tol * tol * 16f;

        while (sp > 0)
        {
            var s = stack[--sp];
            var dx = s.X0 - 2f * s.Cx + s.X1;
            var dy = s.Y0 - 2f * s.Cy + s.Y1;
            if (s.Depth >= MaxBezierSubdivisionDepth || (dx * dx + dy * dy) <= tolSq)
            {
                AppendSubpathPoint(ref polyBuf, ref polyCount, new Vector2(s.X1, s.Y1));
                continue;
            }

            var m01x = (s.X0 + s.Cx) * 0.5f;
            var m01y = (s.Y0 + s.Cy) * 0.5f;
            var m12x = (s.Cx + s.X1) * 0.5f;
            var m12y = (s.Cy + s.Y1) * 0.5f;
            var midX = (m01x + m12x) * 0.5f;
            var midY = (m01y + m12y) * 0.5f;

            stack[sp++] = new QuadSeg(midX, midY, m12x, m12y, s.X1, s.Y1, s.Depth + 1);
            stack[sp++] = new QuadSeg(s.X0, s.Y0, m01x, m01y, midX, midY, s.Depth + 1);
        }
    }

    private static void FlattenCubicToPoints(
        ref Vector2[] polyBuf,
        ref int polyCount,
        Vector2 p0,
        Vector2 c1,
        Vector2 c2,
        Vector2 p1,
        float tol)
    {
        Span<CubicSeg> stack = stackalloc CubicSeg[MaxBezierSubdivisionDepth + 1];
        var sp = 0;
        stack[sp++] = new CubicSeg(p0.X, p0.Y, c1.X, c1.Y, c2.X, c2.Y, p1.X, p1.Y, 0);
        var tolSq16 = tol * tol * 16f;

        while (sp > 0)
        {
            var s = stack[--sp];
            var ux = 3f * s.C1X - 2f * s.X0 - s.X1;
            var uy = 3f * s.C1Y - 2f * s.Y0 - s.Y1;
            var vx = 3f * s.C2X - s.X0 - 2f * s.X1;
            var vy = 3f * s.C2Y - s.Y0 - 2f * s.Y1;
            var errSq = MathF.Max(ux * ux, vx * vx) + MathF.Max(uy * uy, vy * vy);
            if (s.Depth >= MaxBezierSubdivisionDepth || errSq <= tolSq16)
            {
                AppendSubpathPoint(ref polyBuf, ref polyCount, new Vector2(s.X1, s.Y1));
                continue;
            }

            var p01x = (s.X0 + s.C1X) * 0.5f;
            var p01y = (s.Y0 + s.C1Y) * 0.5f;
            var p12x = (s.C1X + s.C2X) * 0.5f;
            var p12y = (s.C1Y + s.C2Y) * 0.5f;
            var p23x = (s.C2X + s.X1) * 0.5f;
            var p23y = (s.C2Y + s.Y1) * 0.5f;
            var p012x = (p01x + p12x) * 0.5f;
            var p012y = (p01y + p12y) * 0.5f;
            var p123x = (p12x + p23x) * 0.5f;
            var p123y = (p12y + p23y) * 0.5f;
            var midX = (p012x + p123x) * 0.5f;
            var midY = (p012y + p123y) * 0.5f;

            stack[sp++] = new CubicSeg(midX, midY, p123x, p123y, p23x, p23y, s.X1, s.Y1, s.Depth + 1);
            stack[sp++] = new CubicSeg(s.X0, s.Y0, p01x, p01y, p012x, p012y, midX, midY, s.Depth + 1);
        }
    }
}
