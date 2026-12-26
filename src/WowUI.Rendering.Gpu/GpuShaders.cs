namespace WowUI.Rendering.Gpu;

/// <summary>
/// Unified <c>1x</c> analytical SDF ubershaders for Direct3D 11 (<c>SM 5.0</c> HLSL),
/// Apple Metal (<c>Metal 2.0</c> MSL), and Linux/Android OpenGL ES 3.0 (<c>#version 300 es</c> GLSL).
/// <para>
/// Evaluates rounded rectangles, 4-style borders (<c>solid</c>, <c>dashed</c>, <c>dotted</c>, <c>double</c>),
/// oriented line segments, 2-stop inline and multi-stop 1D-ramp linear/radial gradients, analytical 2D Gaussian
/// rounded-box outer/inset shadows, R8 coverage masks, and RGBA8 textures in premultiplied alpha space with
/// zero MSAA offscreen targets and zero depth/stencil buffers.
/// </para>
/// </summary>
internal static partial class GpuShaders
{
    public const string HlslVertexEntryPoint = "VSMain";
    public const string HlslPixelEntryPoint = "PSMain";
    public const string MslVertexEntryPoint = "vertex_main";
    public const string MslFragmentEntryPoint = "fragment_main";

    /// <summary>Direct3D 11 Shader Model 5.0 (<c>vs_5_0</c> / <c>ps_5_0</c>) source.</summary>
    public const string HlslSource = """
        cbuffer BatchConstants : register(b0)
        {
            float4 Viewport;
            float4 SecondaryClipRect;
            float4 SecondaryClipRadii;
            float4 Options;
            float4 TertiaryDiffRect;
        };

        struct GpuPrimitiveInstance
        {
            float4 V0;
            float4 V1;
            float4 V2;
            float4 V3;
            float4 V4;
            float4 V5;
            float4 V6;
            float4 V7;
        };

        StructuredBuffer<GpuPrimitiveInstance> Instances : register(t0);
        Texture2D<float> R8Atlas : register(t1);
        Texture2D<float4> RgbaAtlas : register(t2);
        Texture2D<float4> ActiveTex : register(t3);
        SamplerState LinearSampler : register(s0);
        SamplerState PointSampler : register(s1);

        struct VSOutput
        {
            float4 Position : SV_Position;
            float4 Coords : TEXCOORD0;
            float4 UvAndScale : TEXCOORD1;
            nointerpolation float4 V0 : TEXCOORD2;
            nointerpolation float4 V1 : TEXCOORD3;
            nointerpolation float4 V2 : TEXCOORD4;
            nointerpolation float4 V3 : TEXCOORD5;
            nointerpolation float4 V4 : TEXCOORD6;
            nointerpolation float4 V6 : TEXCOORD7;
            nointerpolation float4 V7 : TEXCOORD8;
        };

        VSOutput VSMain(uint vertexId : SV_VertexID, uint instanceId : SV_InstanceID)
        {
            // In D3D11 without IA vertex buffers, SV_InstanceID starts at 0 per DrawInstanced call; Options.z carries batch.InstanceStart.
            uint idx = instanceId + (uint)floor(Options.z + 0.5);
            GpuPrimitiveInstance inst = Instances[idx];

            float2 corner = float2((float)(vertexId & 1u), (float)((vertexId >> 1u) & 1u));
            int kind = (int)floor(inst.V6.z + 0.5);

            float sx = length(float2(inst.V5.x, inst.V5.y));
            float sy = length(float2(inst.V5.z, inst.V5.w));
            float2 invScale = float2(1.0 / max(sx, 1e-4), 1.0 / max(sy, 1e-4));
            float aaWidth = 2.0 / max(sx + sy, 1e-4);

            float2 quadMin = inst.V0.xy;
            float2 quadSize = inst.V0.zw;
            float2 quadUv = corner;

            if (kind == 6 || kind == 7)
            {
                quadUv = lerp(inst.V4.xy, inst.V4.zw, corner);
            }
            else if (kind == 5)
            {
                if (inst.V4.z > 0.5)
                {
                    float2 pad = 1.5 * invScale;
                    quadMin = inst.V0.xy - pad;
                    quadSize = inst.V0.zw + 2.0 * pad;
                }
                else
                {
                    float blurPad = 3.5 * max(inst.V4.x, 0.0);
                    float2 pad = float2(blurPad, blurPad) + 2.0 * invScale;
                    float2 spread = float2(inst.V4.y, inst.V4.y);
                    float2 sMin = inst.V0.xy + inst.V3.xy - spread - pad;
                    float2 sMax = inst.V0.xy + inst.V0.zw + inst.V3.xy + spread + pad;
                    quadMin = sMin;
                    quadSize = max(sMax - sMin, float2(0.0, 0.0));
                }
            }
            else if (kind == 2)
            {
                float halfW = 0.5 * max(inst.V4.x, 1.0);
                float2 pad = float2(halfW, halfW) + 2.0 * invScale;
                quadMin = inst.V0.xy - pad;
                quadSize = inst.V0.zw + 2.0 * pad;
            }
            else
            {
                float2 pad = 1.5 * invScale;
                quadMin = inst.V0.xy - pad;
                quadSize = inst.V0.zw + 2.0 * pad;
            }

            float2 localPos = quadMin + corner * quadSize;
            float2 physPos = float2(
                localPos.x * inst.V5.x + localPos.y * inst.V5.z + inst.V6.x,
                localPos.x * inst.V5.y + localPos.y * inst.V5.w + inst.V6.y);

            VSOutput o;
            o.Position = float4(
                physPos.x * Viewport.z - 1.0,
                1.0 + physPos.y * Viewport.w,
                0.0,
                1.0);
            o.Coords = float4(localPos, physPos);
            o.UvAndScale = float4(quadUv, aaWidth, 0.0);
            o.V0 = inst.V0;
            o.V1 = inst.V1;
            o.V2 = inst.V2;
            o.V3 = inst.V3;
            o.V4 = inst.V4;
            o.V6 = inst.V6;
            o.V7 = inst.V7;
            return o;
        }

        float selectCornerRadius(float2 p, float4 radii, float maxR)
        {
            float r = (p.y > 0.0)
                ? ((p.x > 0.0) ? radii.z : radii.w)
                : ((p.x > 0.0) ? radii.y : radii.x);
            return clamp(r, 0.0, maxR);
        }

        float sdRoundedBox(float2 p, float2 halfSize, float4 radii)
        {
            float maxR = max(0.0, min(halfSize.x, halfSize.y));
            float r = selectCornerRadius(p, radii, maxR);
            float2 q = abs(p) - halfSize + float2(r, r);
            return min(max(q.x, q.y), 0.0) + length(max(q, float2(0.0, 0.0))) - r;
        }

        float sdfCoverage(float dist, float aaWidth)
        {
            return saturate(0.5 - dist / max(aaWidth, 1e-5));
        }

        float erfApprox(float x)
        {
            float s = x < 0.0 ? -1.0 : 1.0;
            float a = min(abs(x), 12.0);
            float t = 1.0 / (1.0 + 0.3275911 * a);
            float poly = t * (0.254829592 + t * (-0.284496736 + t * (1.421413741 + t * (-1.453152027 + t * 1.061405429))));
            return s * (1.0 - poly * exp(-a * a));
        }

        float gaussInterval1D(float x, float halfExtent, float invSqrt2Sigma)
        {
            return 0.5 * (erfApprox((halfExtent - x) * invSqrt2Sigma) + erfApprox((halfExtent + x) * invSqrt2Sigma));
        }

        float evalRoundedBoxShadow(float2 q, float2 halfSize, float radius, float sigma, float aaWidth)
        {
            if (halfSize.x <= 0.0 || halfSize.y <= 0.0)
            {
                return 0.0;
            }

            float r = clamp(radius, 0.0, min(halfSize.x, halfSize.y));
            if (sigma <= 0.5 * aaWidth)
            {
                return sdfCoverage(sdRoundedBox(q, halfSize, float4(r, r, r, r)), aaWidth);
            }

            float invSqrt2Sigma = 0.70710678 / sigma;
            float y0 = max(-halfSize.y, q.y - 3.5 * sigma);
            float y1 = min(halfSize.y, q.y + 3.5 * sigma);
            if (y0 >= y1)
            {
                return 0.0;
            }

            float straightHalfY = halfSize.y - r;
            if (r <= 1e-3 || (y0 >= -straightHalfY && y1 <= straightHalfY))
            {
                return saturate(gaussInterval1D(q.x, halfSize.x, invSqrt2Sigma) * gaussInterval1D(q.y, halfSize.y, invSqrt2Sigma));
            }

            float span = y1 - y0;
            float stepY = span * 0.125;
            float invSigma = 1.0 / sigma;
            float normFactor = 0.39894228 * invSigma * stepY;
            float sum = 0.0;

            [unroll]
            for (int k = 0; k < 8; ++k)
            {
                float yk = y0 + ((float)k + 0.5) * stepY;
                float dyCorner = max(0.0, abs(yk) - straightHalfY);
                float wx = halfSize.x - r + sqrt(max(0.0, r * r - dyCorner * dyCorner));
                float zy = (yk - q.y) * invSigma;
                sum += exp(-0.5 * zy * zy) * gaussInterval1D(q.x, wx, invSqrt2Sigma);
            }

            return saturate(sum * normFactor);
        }

        float computeRRectPerimeterCoord(float2 rel, float2 midHalf, float midR, out float totalPerim)
        {
            float hx = max(0.0, midHalf.x - midR);
            float hy = max(0.0, midHalf.y - midR);
            float arcLen = 1.57079633 * midR;
            totalPerim = max(1e-3, 4.0 * hx + 4.0 * hy + 4.0 * arcLen);

            if (midR > 1e-4)
            {
                if (rel.x > hx && rel.y < -hy)
                {
                    float ang = atan2(rel.x - hx, max(-hy - rel.y, 1e-6));
                    return 2.0 * hx + ang * midR;
                }
                if (rel.x > hx && rel.y > hy)
                {
                    float ang = atan2(rel.y - hy, max(rel.x - hx, 1e-6));
                    return 2.0 * hx + arcLen + 2.0 * hy + ang * midR;
                }
                if (rel.x < -hx && rel.y > hy)
                {
                    float ang = atan2(-hx - rel.x, max(rel.y - hy, 1e-6));
                    return 4.0 * hx + 2.0 * arcLen + 2.0 * hy + ang * midR;
                }
                if (rel.x < -hx && rel.y < -hy)
                {
                    float ang = atan2(-hy - rel.y, max(-hx - rel.x, 1e-6));
                    return 4.0 * hx + 3.0 * arcLen + 4.0 * hy + ang * midR;
                }
            }

            float dTop = abs(rel.y + midHalf.y);
            float dRight = abs(rel.x - midHalf.x);
            float dBot = abs(rel.y - midHalf.y);
            float dLeft = abs(rel.x + midHalf.x);

            if (dTop <= dRight && dTop <= dBot && dTop <= dLeft)
            {
                return clamp(rel.x + hx, 0.0, 2.0 * hx);
            }
            if (dRight <= dBot && dRight <= dLeft)
            {
                return 2.0 * hx + arcLen + clamp(rel.y + hy, 0.0, 2.0 * hy);
            }
            if (dBot <= dLeft)
            {
                return 2.0 * hx + 2.0 * arcLen + 2.0 * hy + clamp(hx - rel.x, 0.0, 2.0 * hx);
            }
            return 4.0 * hx + 3.0 * arcLen + 2.0 * hy + clamp(hy - rel.y, 0.0, 2.0 * hy);
        }

        float4 PSMain(VSOutput input) : SV_Target
        {
            float2 localPos = input.Coords.xy;
            float2 physPos = input.Coords.zw;
            float2 quadUv = input.UvAndScale.xy;
            float aaWidth = input.UvAndScale.z;

            float clipX = saturate(min(physPos.x + 0.5, input.V7.z) - max(physPos.x - 0.5, input.V7.x));
            float clipY = saturate(min(physPos.y + 0.5, input.V7.w) - max(physPos.y - 0.5, input.V7.y));
            float clipCov = clipX * clipY;
            if (clipCov <= 0.0005)
            {
                return float4(0.0, 0.0, 0.0, 0.0);
            }

            if (Options.x > 0.5)
            {
                float2 secHalf = 0.5 * SecondaryClipRect.zw;
                float2 secCenter = SecondaryClipRect.xy + secHalf;
                float secDist = sdRoundedBox(physPos - secCenter, secHalf, SecondaryClipRadii);
                float secCov = saturate(0.5 - secDist);
                clipCov *= (Options.x < 1.5) ? secCov : (1.0 - secCov);

                if (TertiaryDiffRect.z > 0.0 && TertiaryDiffRect.w > 0.0)
                {
                    float tx = saturate(min(physPos.x + 0.5, TertiaryDiffRect.x + TertiaryDiffRect.z) - max(physPos.x - 0.5, TertiaryDiffRect.x));
                    float ty = saturate(min(physPos.y + 0.5, TertiaryDiffRect.y + TertiaryDiffRect.w) - max(physPos.y - 0.5, TertiaryDiffRect.y));
                    clipCov *= (1.0 - tx * ty);
                }

                if (clipCov <= 0.0005)
                {
                    return float4(0.0, 0.0, 0.0, 0.0);
                }
            }

            int kind = (int)floor(input.V6.z + 0.5);
            float4 outPremul = float4(0.0, 0.0, 0.0, 0.0);

            if (kind == 0)
            {
                float2 halfSize = 0.5 * input.V0.zw;
                float2 center = input.V0.xy + halfSize;
                float d = sdRoundedBox(localPos - center, halfSize, input.V1);
                outPremul = input.V2 * sdfCoverage(d, aaWidth);
            }
            else if (kind == 1)
            {
                float2 halfSize = 0.5 * input.V0.zw;
                float2 center = input.V0.xy + halfSize;
                float2 rel = localPos - center;
                float sw = max(input.V4.x, 0.0);
                int styleCode = (int)floor(input.V4.y + 0.5);

                float dOut = sdRoundedBox(rel, halfSize, input.V1);
                float covOut = sdfCoverage(dOut, aaWidth);
                float2 inHalf = max(halfSize - float2(sw, sw), float2(0.0, 0.0));
                float4 inRadii = max(input.V1 - float4(sw, sw, sw, sw), float4(0.0, 0.0, 0.0, 0.0));
                float covIn = (halfSize.x > sw && halfSize.y > sw) ? sdfCoverage(sdRoundedBox(rel, inHalf, inRadii), aaWidth) : 0.0;

                float cov = 0.0;
                if (styleCode == 3 && sw >= 2.5 * aaWidth)
                {
                    float bandW = max(aaWidth, sw / 3.0);
                    float2 m1Half = max(halfSize - float2(bandW, bandW), float2(0.0, 0.0));
                    float4 m1Radii = max(input.V1 - float4(bandW, bandW, bandW, bandW), float4(0.0, 0.0, 0.0, 0.0));
                    float covM1 = (halfSize.x > bandW && halfSize.y > bandW) ? sdfCoverage(sdRoundedBox(rel, m1Half, m1Radii), aaWidth) : 0.0;

                    float inOff = sw - bandW;
                    float2 m2Half = max(halfSize - float2(inOff, inOff), float2(0.0, 0.0));
                    float4 m2Radii = max(input.V1 - float4(inOff, inOff, inOff, inOff), float4(0.0, 0.0, 0.0, 0.0));
                    float covM2 = (halfSize.x > inOff && halfSize.y > inOff) ? sdfCoverage(sdRoundedBox(rel, m2Half, m2Radii), aaWidth) : 0.0;

                    cov = saturate(covOut * (1.0 - covM1) + covM2 * (1.0 - covIn));
                }
                else if (styleCode == 1 || styleCode == 2)
                {
                    float2 midHalf = max(halfSize - float2(0.5 * sw, 0.5 * sw), float2(0.0, 0.0));
                    float avgR = 0.25 * (input.V1.x + input.V1.y + input.V1.z + input.V1.w);
                    float midR = clamp(avgR - 0.5 * sw, 0.0, min(midHalf.x, midHalf.y));
                    float perim = 1.0;
                    float s = computeRRectPerimeterCoord(rel, midHalf, midR, perim);
                    float rawPeriod = max(input.V4.z, 2.0 * aaWidth);
                    float period = perim / max(1.0, floor(perim / rawPeriod + 0.5));
                    float phase = s - period * floor(s / max(period, 1e-4));

                    if (styleCode == 2)
                    {
                        float along = abs(phase - 0.5 * period);
                        float radial = dOut + 0.5 * sw;
                        cov = sdfCoverage(length(float2(along, radial)) - 0.5 * sw, aaWidth);
                    }
                    else
                    {
                        float onLen = 0.6 * period;
                        float dashDist = abs(phase - 0.5 * onLen) - 0.5 * onLen;
                        cov = (covOut * (1.0 - covIn)) * sdfCoverage(dashDist, aaWidth);
                    }
                }
                else
                {
                    cov = covOut * (1.0 - covIn);
                }

                outPremul = input.V2 * saturate(cov);
            }
            else if (kind == 2)
            {
                float2 pA = float2(input.V0.x, input.V4.w >= 0.0 ? input.V0.y : (input.V0.y + input.V0.w));
                float2 pB = float2(input.V0.x + input.V0.z, input.V4.w >= 0.0 ? (input.V0.y + input.V0.w) : input.V0.y);
                float2 ab = pB - pA;
                float lenSq = dot(ab, ab);
                float len = sqrt(max(lenSq, 1e-8));
                float2 dir = lenSq > 1e-8 ? (ab / len) : float2(1.0, 0.0);
                float2 rel = localPos - pA;
                float along = dot(rel, dir);
                float perp = abs(-rel.x * dir.y + rel.y * dir.x);
                float sw = max(input.V4.x, aaWidth);
                float halfW = 0.5 * sw;
                int styleCode = (int)floor(input.V4.y + 0.5);

                float cov = 0.0;
                if (styleCode == 2)
                {
                    float period = max(input.V4.z, sw * 2.0);
                    float nearest = clamp(floor(along / period + 0.5) * period, 0.0, len);
                    cov = sdfCoverage(length(float2(along - nearest, perp)) - halfW, aaWidth);
                }
                else
                {
                    float dAlong = max(-along, along - len);
                    float covAlong = sdfCoverage(dAlong, aaWidth);
                    if (styleCode == 3 && sw >= 2.5 * aaWidth)
                    {
                        float bandW = max(aaWidth, sw / 3.0);
                        float off = max(bandW, 0.5 * (sw - bandW));
                        cov = covAlong * sdfCoverage(abs(perp - off) - 0.5 * bandW, aaWidth);
                    }
                    else if (styleCode == 1)
                    {
                        float period = max(input.V4.z, sw * 3.0);
                        float onLen = 0.6 * period;
                        float posAlong = max(along, 0.0);
                        float phase = posAlong - period * floor(posAlong / period);
                        float dashDist = abs(phase - 0.5 * onLen) - 0.5 * onLen;
                        cov = covAlong * sdfCoverage(perp - halfW, aaWidth) * sdfCoverage(dashDist, aaWidth);
                    }
                    else
                    {
                        cov = sdfCoverage(max(dAlong, perp - halfW), aaWidth);
                    }
                }

                outPremul = input.V2 * saturate(cov);
            }
            else if (kind == 3 || kind == 4)
            {
                float2 halfSize = 0.5 * input.V0.zw;
                float2 center = input.V0.xy + halfSize;
                float cov = sdfCoverage(sdRoundedBox(localPos - center, halfSize, input.V1), aaWidth);

                float t = 0.0;
                if (kind == 3)
                {
                    float2 gVec = input.V4.zw - input.V4.xy;
                    t = dot(localPos - input.V4.xy, gVec) / max(dot(gVec, gVec), 1e-6);
                }
                else
                {
                    float2 rVec = (localPos - input.V4.xy) / max(input.V4.zw, float2(1e-4, 1e-4));
                    t = length(rVec);
                }

                float4 gradPremul;
                if (input.V6.w < 0.0)
                {
                    gradPremul = lerp(input.V2, input.V3, saturate(t));
                }
                else
                {
                    int tileMode = (int)floor(input.V3.z + 0.5);
                    float decalMask = 1.0;
                    float tSample = saturate(t);
                    if (tileMode == 1)
                    {
                        tSample = t - floor(t);
                    }
                    else if (tileMode == 2)
                    {
                        float m = t - 2.0 * floor(0.5 * t);
                        tSample = m > 1.0 ? (2.0 - m) : m;
                    }
                    else if (tileMode == 3)
                    {
                        decalMask = (t >= 0.0 && t <= 1.0) ? 1.0 : 0.0;
                    }

                    float2 rampUv = float2(lerp(input.V3.x, input.V3.y, tSample), input.V6.w);
                    gradPremul = RgbaAtlas.SampleLevel(LinearSampler, rampUv, 0.0) * input.V2 * decalMask;
                }

                outPremul = gradPremul * cov;
            }
            else if (kind == 5)
            {
                float2 elemHalf = 0.5 * input.V0.zw;
                float2 elemCenter = input.V0.xy + elemHalf;
                float elemInside = sdfCoverage(sdRoundedBox(localPos - elemCenter, elemHalf, input.V1), aaWidth);

                float sigma = max(input.V4.x, 0.0);
                float spread = input.V4.y;
                float adjR = input.V3.z;
                float cov = 0.0;

                if (input.V4.z <= 0.5)
                {
                    float2 shHalf = max(elemHalf + float2(spread, spread), float2(0.0, 0.0));
                    float2 shCenter = elemCenter + input.V3.xy;
                    float shAlpha = evalRoundedBoxShadow(localPos - shCenter, shHalf, adjR, sigma, aaWidth);
                    cov = shAlpha * (1.0 - elemInside);
                }
                else
                {
                    float holeW = input.V0.z - 2.0 * spread;
                    float holeH = input.V0.w - 2.0 * spread;
                    if (holeW <= 0.0 || holeH <= 0.0)
                    {
                        cov = elemInside;
                    }
                    else
                    {
                        float2 holeHalf = 0.5 * float2(holeW, holeH);
                        float2 holeCenter = elemCenter + input.V3.xy;
                        float holeAlpha = evalRoundedBoxShadow(localPos - holeCenter, holeHalf, adjR, sigma, aaWidth);
                        cov = (1.0 - holeAlpha) * elemInside;
                    }
                }

                outPremul = input.V2 * saturate(cov);
            }
            else if (kind == 6)
            {
                float cov = R8Atlas.SampleLevel(LinearSampler, quadUv, 0.0);
                outPremul = input.V2 * cov;
            }
            else if (kind == 7)
            {
                float4 sampled = (Options.y > 0.5)
                    ? ActiveTex.SampleLevel(LinearSampler, quadUv, 0.0)
                    : ActiveTex.SampleLevel(PointSampler, quadUv, 0.0);
                float4 tinted = sampled * input.V2;
                if (input.V6.w > 0.0)
                {
                    float2 halfSize = 0.5 * input.V0.zw;
                    float2 center = input.V0.xy + halfSize;
                    tinted *= sdfCoverage(sdRoundedBox(localPos - center, halfSize, input.V1), aaWidth);
                }
                outPremul = tinted;
            }

            return outPremul * clipCov;
        }
        """;

    /// <summary>Apple Metal Shading Language (<c>Metal 2.0</c>) source for macOS and iOS.</summary>
    public const string MslSource = """
        #include <metal_stdlib>
        using namespace metal;

        struct BatchConstants
        {
            float4 Viewport;
            float4 SecondaryClipRect;
            float4 SecondaryClipRadii;
            float4 Options;
            float4 TertiaryDiffRect;
        };

        struct GpuPrimitiveInstance
        {
            float4 V0;
            float4 V1;
            float4 V2;
            float4 V3;
            float4 V4;
            float4 V5;
            float4 V6;
            float4 V7;
        };

        struct RasterizerData
        {
            float4 position [[position]];
            float4 coords;
            float4 uvAndScale;
            float4 v0 [[flat]];
            float4 v1 [[flat]];
            float4 v2 [[flat]];
            float4 v3 [[flat]];
            float4 v4 [[flat]];
            float4 v6 [[flat]];
            float4 v7 [[flat]];
        };

        static inline float selectCornerRadius(float2 p, float4 radii, float maxR)
        {
            float r = (p.y > 0.0f)
                ? ((p.x > 0.0f) ? radii.z : radii.w)
                : ((p.x > 0.0f) ? radii.y : radii.x);
            return clamp(r, 0.0f, maxR);
        }

        static inline float sdRoundedBox(float2 p, float2 halfSize, float4 radii)
        {
            float maxR = max(0.0f, min(halfSize.x, halfSize.y));
            float r = selectCornerRadius(p, radii, maxR);
            float2 q = abs(p) - halfSize + float2(r, r);
            return min(max(q.x, q.y), 0.0f) + length(max(q, float2(0.0f, 0.0f))) - r;
        }

        static inline float sdfCoverage(float dist, float aaWidth)
        {
            return saturate(0.5f - dist / max(aaWidth, 1e-5f));
        }

        static inline float erfApprox(float x)
        {
            float s = x < 0.0f ? -1.0f : 1.0f;
            float a = min(abs(x), 12.0f);
            float t = 1.0f / (1.0f + 0.3275911f * a);
            float poly = t * (0.254829592f + t * (-0.284496736f + t * (1.421413741f + t * (-1.453152027f + t * 1.061405429f))));
            return s * (1.0f - poly * exp(-a * a));
        }

        static inline float gaussInterval1D(float x, float halfExtent, float invSqrt2Sigma)
        {
            return 0.5f * (erfApprox((halfExtent - x) * invSqrt2Sigma) + erfApprox((halfExtent + x) * invSqrt2Sigma));
        }

        static inline float evalRoundedBoxShadow(float2 q, float2 halfSize, float radius, float sigma, float aaWidth)
        {
            if (halfSize.x <= 0.0f || halfSize.y <= 0.0f)
            {
                return 0.0f;
            }

            float r = clamp(radius, 0.0f, min(halfSize.x, halfSize.y));
            if (sigma <= 0.5f * aaWidth)
            {
                return sdfCoverage(sdRoundedBox(q, halfSize, float4(r, r, r, r)), aaWidth);
            }

            float invSqrt2Sigma = 0.70710678f / sigma;
            float y0 = max(-halfSize.y, q.y - 3.5f * sigma);
            float y1 = min(halfSize.y, q.y + 3.5f * sigma);
            if (y0 >= y1)
            {
                return 0.0f;
            }

            float straightHalfY = halfSize.y - r;
            if (r <= 1e-3f || (y0 >= -straightHalfY && y1 <= straightHalfY))
            {
                return saturate(gaussInterval1D(q.x, halfSize.x, invSqrt2Sigma) * gaussInterval1D(q.y, halfSize.y, invSqrt2Sigma));
            }

            float span = y1 - y0;
            float stepY = span * 0.125f;
            float invSigma = 1.0f / sigma;
            float normFactor = 0.39894228f * invSigma * stepY;
            float sum = 0.0f;

            for (int k = 0; k < 8; ++k)
            {
                float yk = y0 + (float(k) + 0.5f) * stepY;
                float dyCorner = max(0.0f, abs(yk) - straightHalfY);
                float wx = halfSize.x - r + sqrt(max(0.0f, r * r - dyCorner * dyCorner));
                float zy = (yk - q.y) * invSigma;
                sum += exp(-0.5f * zy * zy) * gaussInterval1D(q.x, wx, invSqrt2Sigma);
            }

            return saturate(sum * normFactor);
        }

        static inline float computeRRectPerimeterCoord(float2 rel, float2 midHalf, float midR, thread float& totalPerim)
        {
            float hx = max(0.0f, midHalf.x - midR);
            float hy = max(0.0f, midHalf.y - midR);
            float arcLen = 1.57079633f * midR;
            totalPerim = max(1e-3f, 4.0f * hx + 4.0f * hy + 4.0f * arcLen);

            if (midR > 1e-4f)
            {
                if (rel.x > hx && rel.y < -hy)
                {
                    float ang = atan2(rel.x - hx, max(-hy - rel.y, 1e-6f));
                    return 2.0f * hx + ang * midR;
                }
                if (rel.x > hx && rel.y > hy)
                {
                    float ang = atan2(rel.y - hy, max(rel.x - hx, 1e-6f));
                    return 2.0f * hx + arcLen + 2.0f * hy + ang * midR;
                }
                if (rel.x < -hx && rel.y > hy)
                {
                    float ang = atan2(-hx - rel.x, max(rel.y - hy, 1e-6f));
                    return 4.0f * hx + 2.0f * arcLen + 2.0f * hy + ang * midR;
                }
                if (rel.x < -hx && rel.y < -hy)
                {
                    float ang = atan2(-hy - rel.y, max(-hx - rel.x, 1e-6f));
                    return 4.0f * hx + 3.0f * arcLen + 4.0f * hy + ang * midR;
                }
            }

            float dTop = abs(rel.y + midHalf.y);
            float dRight = abs(rel.x - midHalf.x);
            float dBot = abs(rel.y - midHalf.y);
            float dLeft = abs(rel.x + midHalf.x);

            if (dTop <= dRight && dTop <= dBot && dTop <= dLeft)
            {
                return clamp(rel.x + hx, 0.0f, 2.0f * hx);
            }
            if (dRight <= dBot && dRight <= dLeft)
            {
                return 2.0f * hx + arcLen + clamp(rel.y + hy, 0.0f, 2.0f * hy);
            }
            if (dBot <= dLeft)
            {
                return 2.0f * hx + 2.0f * arcLen + 2.0f * hy + clamp(hx - rel.x, 0.0f, 2.0f * hx);
            }
            return 4.0f * hx + 3.0f * arcLen + 2.0f * hy + clamp(hy - rel.y, 0.0f, 2.0f * hy);
        }

        vertex RasterizerData vertex_main(
            uint vertexId [[vertex_id]],
            uint instanceId [[instance_id]],
            constant BatchConstants& uniforms [[buffer(0)]],
            device const GpuPrimitiveInstance* instances [[buffer(1)]])
        {
            // Metal [[instance_id]] already includes baseInstance from drawPrimitives:...:baseInstance:.
            GpuPrimitiveInstance inst = instances[instanceId];

            float2 corner = float2(float(vertexId & 1u), float((vertexId >> 1u) & 1u));
            int kind = int(floor(inst.V6.z + 0.5f));

            float sx = length(float2(inst.V5.x, inst.V5.y));
            float sy = length(float2(inst.V5.z, inst.V5.w));
            float2 invScale = float2(1.0f / max(sx, 1e-4f), 1.0f / max(sy, 1e-4f));
            float aaWidth = 2.0f / max(sx + sy, 1e-4f);

            float2 quadMin = inst.V0.xy;
            float2 quadSize = inst.V0.zw;
            float2 quadUv = corner;

            if (kind == 6 || kind == 7)
            {
                quadUv = mix(inst.V4.xy, inst.V4.zw, corner);
            }
            else if (kind == 5)
            {
                if (inst.V4.z > 0.5f)
                {
                    float2 pad = 1.5f * invScale;
                    quadMin = inst.V0.xy - pad;
                    quadSize = inst.V0.zw + 2.0f * pad;
                }
                else
                {
                    float blurPad = 3.5f * max(inst.V4.x, 0.0f);
                    float2 pad = float2(blurPad, blurPad) + 2.0f * invScale;
                    float2 spread = float2(inst.V4.y, inst.V4.y);
                    float2 sMin = inst.V0.xy + inst.V3.xy - spread - pad;
                    float2 sMax = inst.V0.xy + inst.V0.zw + inst.V3.xy + spread + pad;
                    quadMin = sMin;
                    quadSize = max(sMax - sMin, float2(0.0f, 0.0f));
                }
            }
            else if (kind == 2)
            {
                float halfW = 0.5f * max(inst.V4.x, 1.0f);
                float2 pad = float2(halfW, halfW) + 2.0f * invScale;
                quadMin = inst.V0.xy - pad;
                quadSize = inst.V0.zw + 2.0f * pad;
            }
            else
            {
                float2 pad = 1.5f * invScale;
                quadMin = inst.V0.xy - pad;
                quadSize = inst.V0.zw + 2.0f * pad;
            }

            float2 localPos = quadMin + corner * quadSize;
            float2 physPos = float2(
                localPos.x * inst.V5.x + localPos.y * inst.V5.z + inst.V6.x,
                localPos.x * inst.V5.y + localPos.y * inst.V5.w + inst.V6.y);

            RasterizerData out;
            out.position = float4(
                physPos.x * uniforms.Viewport.z - 1.0f,
                1.0f + physPos.y * uniforms.Viewport.w,
                0.0f,
                1.0f);
            out.coords = float4(localPos, physPos);
            out.uvAndScale = float4(quadUv, aaWidth, 0.0f);
            out.v0 = inst.V0;
            out.v1 = inst.V1;
            out.v2 = inst.V2;
            out.v3 = inst.V3;
            out.v4 = inst.V4;
            out.v6 = inst.V6;
            out.v7 = inst.V7;
            return out;
        }

        fragment float4 fragment_main(
            RasterizerData in [[stage_in]],
            constant BatchConstants& uniforms [[buffer(0)]],
            device const GpuPrimitiveInstance* instances [[buffer(1)]],
            texture2d<float> r8Atlas [[texture(0)]],
            texture2d<float> rgbaAtlas [[texture(1)]],
            texture2d<float> activeTex [[texture(2)]],
            sampler linearSampler [[sampler(0)]],
            sampler pointSampler [[sampler(1)]])
        {
            (void)instances;
            float2 localPos = in.coords.xy;
            float2 physPos = in.coords.zw;
            float2 quadUv = in.uvAndScale.xy;
            float aaWidth = in.uvAndScale.z;

            float clipX = saturate(min(physPos.x + 0.5f, in.v7.z) - max(physPos.x - 0.5f, in.v7.x));
            float clipY = saturate(min(physPos.y + 0.5f, in.v7.w) - max(physPos.y - 0.5f, in.v7.y));
            float clipCov = clipX * clipY;
            if (clipCov <= 0.0005f)
            {
                return float4(0.0f);
            }

            if (uniforms.Options.x > 0.5f)
            {
                float2 secHalf = 0.5f * uniforms.SecondaryClipRect.zw;
                float2 secCenter = uniforms.SecondaryClipRect.xy + secHalf;
                float secDist = sdRoundedBox(physPos - secCenter, secHalf, uniforms.SecondaryClipRadii);
                float secCov = saturate(0.5f - secDist);
                clipCov *= (uniforms.Options.x < 1.5f) ? secCov : (1.0f - secCov);

                if (uniforms.TertiaryDiffRect.z > 0.0f && uniforms.TertiaryDiffRect.w > 0.0f)
                {
                    float tx = saturate(min(physPos.x + 0.5f, uniforms.TertiaryDiffRect.x + uniforms.TertiaryDiffRect.z) - max(physPos.x - 0.5f, uniforms.TertiaryDiffRect.x));
                    float ty = saturate(min(physPos.y + 0.5f, uniforms.TertiaryDiffRect.y + uniforms.TertiaryDiffRect.w) - max(physPos.y - 0.5f, uniforms.TertiaryDiffRect.y));
                    clipCov *= (1.0f - tx * ty);
                }

                if (clipCov <= 0.0005f)
                {
                    return float4(0.0f);
                }
            }

            int kind = int(floor(in.v6.z + 0.5f));
            float4 outPremul = float4(0.0f);

            if (kind == 0)
            {
                float2 halfSize = 0.5f * in.v0.zw;
                float2 center = in.v0.xy + halfSize;
                float d = sdRoundedBox(localPos - center, halfSize, in.v1);
                outPremul = in.v2 * sdfCoverage(d, aaWidth);
            }
            else if (kind == 1)
            {
                float2 halfSize = 0.5f * in.v0.zw;
                float2 center = in.v0.xy + halfSize;
                float2 rel = localPos - center;
                float sw = max(in.v4.x, 0.0f);
                int styleCode = int(floor(in.v4.y + 0.5f));

                float dOut = sdRoundedBox(rel, halfSize, in.v1);
                float covOut = sdfCoverage(dOut, aaWidth);
                float2 inHalf = max(halfSize - float2(sw, sw), float2(0.0f));
                float4 inRadii = max(in.v1 - float4(sw), float4(0.0f));
                float covIn = (halfSize.x > sw && halfSize.y > sw) ? sdfCoverage(sdRoundedBox(rel, inHalf, inRadii), aaWidth) : 0.0f;

                float cov = 0.0f;
                if (styleCode == 3 && sw >= 2.5f * aaWidth)
                {
                    float bandW = max(aaWidth, sw / 3.0f);
                    float2 m1Half = max(halfSize - float2(bandW), float2(0.0f));
                    float4 m1Radii = max(in.v1 - float4(bandW), float4(0.0f));
                    float covM1 = (halfSize.x > bandW && halfSize.y > bandW) ? sdfCoverage(sdRoundedBox(rel, m1Half, m1Radii), aaWidth) : 0.0f;

                    float inOff = sw - bandW;
                    float2 m2Half = max(halfSize - float2(inOff), float2(0.0f));
                    float4 m2Radii = max(in.v1 - float4(inOff), float4(0.0f));
                    float covM2 = (halfSize.x > inOff && halfSize.y > inOff) ? sdfCoverage(sdRoundedBox(rel, m2Half, m2Radii), aaWidth) : 0.0f;

                    cov = saturate(covOut * (1.0f - covM1) + covM2 * (1.0f - covIn));
                }
                else if (styleCode == 1 || styleCode == 2)
                {
                    float2 midHalf = max(halfSize - float2(0.5f * sw), float2(0.0f));
                    float avgR = 0.25f * (in.v1.x + in.v1.y + in.v1.z + in.v1.w);
                    float midR = clamp(avgR - 0.5f * sw, 0.0f, min(midHalf.x, midHalf.y));
                    float perim = 1.0f;
                    float s = computeRRectPerimeterCoord(rel, midHalf, midR, perim);
                    float rawPeriod = max(in.v4.z, 2.0f * aaWidth);
                    float period = perim / max(1.0f, floor(perim / rawPeriod + 0.5f));
                    float phase = s - period * floor(s / max(period, 1e-4f));

                    if (styleCode == 2)
                    {
                        float along = abs(phase - 0.5f * period);
                        float radial = dOut + 0.5f * sw;
                        cov = sdfCoverage(length(float2(along, radial)) - 0.5f * sw, aaWidth);
                    }
                    else
                    {
                        float onLen = 0.6f * period;
                        float dashDist = abs(phase - 0.5f * onLen) - 0.5f * onLen;
                        cov = (covOut * (1.0f - covIn)) * sdfCoverage(dashDist, aaWidth);
                    }
                }
                else
                {
                    cov = covOut * (1.0f - covIn);
                }

                outPremul = in.v2 * saturate(cov);
            }
            else if (kind == 2)
            {
                float2 pA = float2(in.v0.x, in.v4.w >= 0.0f ? in.v0.y : (in.v0.y + in.v0.w));
                float2 pB = float2(in.v0.x + in.v0.z, in.v4.w >= 0.0f ? (in.v0.y + in.v0.w) : in.v0.y);
                float2 ab = pB - pA;
                float lenSq = dot(ab, ab);
                float len = sqrt(max(lenSq, 1e-8f));
                float2 dir = lenSq > 1e-8f ? (ab / len) : float2(1.0f, 0.0f);
                float2 rel = localPos - pA;
                float along = dot(rel, dir);
                float perp = abs(-rel.x * dir.y + rel.y * dir.x);
                float sw = max(in.v4.x, aaWidth);
                float halfW = 0.5f * sw;
                int styleCode = int(floor(in.v4.y + 0.5f));

                float cov = 0.0f;
                if (styleCode == 2)
                {
                    float period = max(in.v4.z, sw * 2.0f);
                    float nearest = clamp(floor(along / period + 0.5f) * period, 0.0f, len);
                    cov = sdfCoverage(length(float2(along - nearest, perp)) - halfW, aaWidth);
                }
                else
                {
                    float dAlong = max(-along, along - len);
                    float covAlong = sdfCoverage(dAlong, aaWidth);
                    if (styleCode == 3 && sw >= 2.5f * aaWidth)
                    {
                        float bandW = max(aaWidth, sw / 3.0f);
                        float off = max(bandW, 0.5f * (sw - bandW));
                        cov = covAlong * sdfCoverage(abs(perp - off) - 0.5f * bandW, aaWidth);
                    }
                    else if (styleCode == 1)
                    {
                        float period = max(in.v4.z, sw * 3.0f);
                        float onLen = 0.6f * period;
                        float posAlong = max(along, 0.0f);
                        float phase = posAlong - period * floor(posAlong / period);
                        float dashDist = abs(phase - 0.5f * onLen) - 0.5f * onLen;
                        cov = covAlong * sdfCoverage(perp - halfW, aaWidth) * sdfCoverage(dashDist, aaWidth);
                    }
                    else
                    {
                        cov = sdfCoverage(max(dAlong, perp - halfW), aaWidth);
                    }
                }

                outPremul = in.v2 * saturate(cov);
            }
            else if (kind == 3 || kind == 4)
            {
                float2 halfSize = 0.5f * in.v0.zw;
                float2 center = in.v0.xy + halfSize;
                float cov = sdfCoverage(sdRoundedBox(localPos - center, halfSize, in.v1), aaWidth);

                float t = 0.0f;
                if (kind == 3)
                {
                    float2 gVec = in.v4.zw - in.v4.xy;
                    t = dot(localPos - in.v4.xy, gVec) / max(dot(gVec, gVec), 1e-6f);
                }
                else
                {
                    float2 rVec = (localPos - in.v4.xy) / max(in.v4.zw, float2(1e-4f));
                    t = length(rVec);
                }

                float4 gradPremul;
                if (in.v6.w < 0.0f)
                {
                    gradPremul = mix(in.v2, in.v3, saturate(t));
                }
                else
                {
                    int tileMode = int(floor(in.v3.z + 0.5f));
                    float decalMask = 1.0f;
                    float tSample = saturate(t);
                    if (tileMode == 1)
                    {
                        tSample = t - floor(t);
                    }
                    else if (tileMode == 2)
                    {
                        float m = t - 2.0f * floor(0.5f * t);
                        tSample = m > 1.0f ? (2.0f - m) : m;
                    }
                    else if (tileMode == 3)
                    {
                        decalMask = (t >= 0.0f && t <= 1.0f) ? 1.0f : 0.0f;
                    }

                    float2 rampUv = float2(mix(in.v3.x, in.v3.y, tSample), in.v6.w);
                    gradPremul = rgbaAtlas.sample(linearSampler, rampUv, level(0.0f)) * in.v2 * decalMask;
                }

                outPremul = gradPremul * cov;
            }
            else if (kind == 5)
            {
                float2 elemHalf = 0.5f * in.v0.zw;
                float2 elemCenter = in.v0.xy + elemHalf;
                float elemInside = sdfCoverage(sdRoundedBox(localPos - elemCenter, elemHalf, in.v1), aaWidth);

                float sigma = max(in.v4.x, 0.0f);
                float spread = in.v4.y;
                float adjR = in.v3.z;
                float cov = 0.0f;

                if (in.v4.z <= 0.5f)
                {
                    float2 shHalf = max(elemHalf + float2(spread), float2(0.0f));
                    float2 shCenter = elemCenter + in.v3.xy;
                    float shAlpha = evalRoundedBoxShadow(localPos - shCenter, shHalf, adjR, sigma, aaWidth);
                    cov = shAlpha * (1.0f - elemInside);
                }
                else
                {
                    float holeW = in.v0.z - 2.0f * spread;
                    float holeH = in.v0.w - 2.0f * spread;
                    if (holeW <= 0.0f || holeH <= 0.0f)
                    {
                        cov = elemInside;
                    }
                    else
                    {
                        float2 holeHalf = 0.5f * float2(holeW, holeH);
                        float2 holeCenter = elemCenter + in.v3.xy;
                        float holeAlpha = evalRoundedBoxShadow(localPos - holeCenter, holeHalf, adjR, sigma, aaWidth);
                        cov = (1.0f - holeAlpha) * elemInside;
                    }
                }

                outPremul = in.v2 * saturate(cov);
            }
            else if (kind == 6)
            {
                float cov = r8Atlas.sample(linearSampler, quadUv, level(0.0f)).r;
                outPremul = in.v2 * cov;
            }
            else if (kind == 7)
            {
                float4 sampled = (uniforms.Options.y > 0.5f)
                    ? activeTex.sample(linearSampler, quadUv, level(0.0f))
                    : activeTex.sample(pointSampler, quadUv, level(0.0f));
                float4 tinted = sampled * in.v2;
                if (in.v6.w > 0.0f)
                {
                    float2 halfSize = 0.5f * in.v0.zw;
                    float2 center = in.v0.xy + halfSize;
                    tinted *= sdfCoverage(sdRoundedBox(localPos - center, halfSize, in.v1), aaWidth);
                }
                outPremul = tinted;
            }

            return outPremul * clipCov;
        }
        """;

    /// <summary>OpenGL ES 3.0 (<c>#version 300 es</c>) vertex shader source for Linux (Wayland/X11 EGL) and Android.</summary>
    public const string GlslEs300VertexSource = """
        #version 300 es
        precision highp float;
        precision highp int;

        layout(std140) uniform BatchConstants
        {
            vec4 u_bViewport;
            vec4 u_bSecondaryClipRect;
            vec4 u_bSecondaryClipRadii;
            vec4 u_bOptions;
            vec4 u_bTertiaryDiffRect;
        };

        layout(location = 0) in vec4 a_v0;
        layout(location = 1) in vec4 a_v1;
        layout(location = 2) in vec4 a_v2;
        layout(location = 3) in vec4 a_v3;
        layout(location = 4) in vec4 a_v4;
        layout(location = 5) in vec4 a_v5;
        layout(location = 6) in vec4 a_v6;
        layout(location = 7) in vec4 a_v7;

        out vec4 v_coords;
        out vec4 v_uvAndScale;
        flat out vec4 v_0;
        flat out vec4 v_1;
        flat out vec4 v_2;
        flat out vec4 v_3;
        flat out vec4 v_4;
        flat out vec4 v_6;
        flat out vec4 v_7;

        void main()
        {
            vec2 corner = vec2(float(gl_VertexID & 1), float((gl_VertexID >> 1) & 1));
            int kind = int(floor(a_v6.z + 0.5));

            float sx = length(vec2(a_v5.x, a_v5.y));
            float sy = length(vec2(a_v5.z, a_v5.w));
            vec2 invScale = vec2(1.0 / max(sx, 1e-4), 1.0 / max(sy, 1e-4));
            float aaWidth = 2.0 / max(sx + sy, 1e-4);

            vec2 quadMin = a_v0.xy;
            vec2 quadSize = a_v0.zw;
            vec2 quadUv = corner;

            if (kind == 6 || kind == 7)
            {
                quadUv = mix(a_v4.xy, a_v4.zw, corner);
            }
            else if (kind == 5)
            {
                if (a_v4.z > 0.5)
                {
                    vec2 pad = 1.5 * invScale;
                    quadMin = a_v0.xy - pad;
                    quadSize = a_v0.zw + 2.0 * pad;
                }
                else
                {
                    float blurPad = 3.5 * max(a_v4.x, 0.0);
                    vec2 pad = vec2(blurPad) + 2.0 * invScale;
                    vec2 spread = vec2(a_v4.y);
                    vec2 sMin = a_v0.xy + a_v3.xy - spread - pad;
                    vec2 sMax = a_v0.xy + a_v0.zw + a_v3.xy + spread + pad;
                    quadMin = sMin;
                    quadSize = max(sMax - sMin, vec2(0.0));
                }
            }
            else if (kind == 2)
            {
                float halfW = 0.5 * max(a_v4.x, 1.0);
                vec2 pad = vec2(halfW) + 2.0 * invScale;
                quadMin = a_v0.xy - pad;
                quadSize = a_v0.zw + 2.0 * pad;
            }
            else
            {
                vec2 pad = 1.5 * invScale;
                quadMin = a_v0.xy - pad;
                quadSize = a_v0.zw + 2.0 * pad;
            }

            vec2 localPos = quadMin + corner * quadSize;
            vec2 physPos = vec2(
                localPos.x * a_v5.x + localPos.y * a_v5.z + a_v6.x,
                localPos.x * a_v5.y + localPos.y * a_v5.w + a_v6.y);

            gl_Position = vec4(
                physPos.x * u_bViewport.z - 1.0,
                1.0 + physPos.y * u_bViewport.w,
                0.0,
                1.0);
            v_coords = vec4(localPos, physPos);
            v_uvAndScale = vec4(quadUv, aaWidth, 0.0);
            v_0 = a_v0;
            v_1 = a_v1;
            v_2 = a_v2;
            v_3 = a_v3;
            v_4 = a_v4;
            v_6 = a_v6;
            v_7 = a_v7;
        }
        """;

    /// <summary>OpenGL ES 3.0 (<c>#version 300 es</c>) fragment shader source for Linux (Wayland/X11 EGL) and Android.</summary>
    public const string GlslEs300FragmentSource = """
        #version 300 es
        precision highp float;
        precision highp int;

        layout(std140) uniform BatchConstants
        {
            vec4 u_bViewport;
            vec4 u_bSecondaryClipRect;
            vec4 u_bSecondaryClipRadii;
            vec4 u_bOptions;
            vec4 u_bTertiaryDiffRect;
        };

        uniform sampler2D u_r8Atlas;
        uniform sampler2D u_rgbaAtlas;
        uniform sampler2D u_activeTex;

        in vec4 v_coords;
        in vec4 v_uvAndScale;
        flat in vec4 v_0;
        flat in vec4 v_1;
        flat in vec4 v_2;
        flat in vec4 v_3;
        flat in vec4 v_4;
        flat in vec4 v_6;
        flat in vec4 v_7;

        out vec4 fragColor;

        float sat(float x)
        {
            return clamp(x, 0.0, 1.0);
        }

        float selectCornerRadius(vec2 p, vec4 radii, float maxR)
        {
            float r = (p.y > 0.0)
                ? ((p.x > 0.0) ? radii.z : radii.w)
                : ((p.x > 0.0) ? radii.y : radii.x);
            return clamp(r, 0.0, maxR);
        }

        float sdRoundedBox(vec2 p, vec2 halfSize, vec4 radii)
        {
            float maxR = max(0.0, min(halfSize.x, halfSize.y));
            float r = selectCornerRadius(p, radii, maxR);
            vec2 q = abs(p) - halfSize + vec2(r);
            return min(max(q.x, q.y), 0.0) + length(max(q, vec2(0.0))) - r;
        }

        float sdfCoverage(float dist, float aaWidth)
        {
            return sat(0.5 - dist / max(aaWidth, 1e-5));
        }

        float erfApprox(float x)
        {
            float s = x < 0.0 ? -1.0 : 1.0;
            float a = min(abs(x), 12.0);
            float t = 1.0 / (1.0 + 0.3275911 * a);
            float poly = t * (0.254829592 + t * (-0.284496736 + t * (1.421413741 + t * (-1.453152027 + t * 1.061405429))));
            return s * (1.0 - poly * exp(-a * a));
        }

        float gaussInterval1D(float x, float halfExtent, float invSqrt2Sigma)
        {
            return 0.5 * (erfApprox((halfExtent - x) * invSqrt2Sigma) + erfApprox((halfExtent + x) * invSqrt2Sigma));
        }

        float evalRoundedBoxShadow(vec2 q, vec2 halfSize, float radius, float sigma, float aaWidth)
        {
            if (halfSize.x <= 0.0 || halfSize.y <= 0.0)
            {
                return 0.0;
            }

            float r = clamp(radius, 0.0, min(halfSize.x, halfSize.y));
            if (sigma <= 0.5 * aaWidth)
            {
                return sdfCoverage(sdRoundedBox(q, halfSize, vec4(r)), aaWidth);
            }

            float invSqrt2Sigma = 0.70710678 / sigma;
            float y0 = max(-halfSize.y, q.y - 3.5 * sigma);
            float y1 = min(halfSize.y, q.y + 3.5 * sigma);
            if (y0 >= y1)
            {
                return 0.0;
            }

            float straightHalfY = halfSize.y - r;
            if (r <= 1e-3 || (y0 >= -straightHalfY && y1 <= straightHalfY))
            {
                return sat(gaussInterval1D(q.x, halfSize.x, invSqrt2Sigma) * gaussInterval1D(q.y, halfSize.y, invSqrt2Sigma));
            }

            float span = y1 - y0;
            float stepY = span * 0.125;
            float invSigma = 1.0 / sigma;
            float normFactor = 0.39894228 * invSigma * stepY;
            float sum = 0.0;

            for (int k = 0; k < 8; ++k)
            {
                float yk = y0 + (float(k) + 0.5) * stepY;
                float dyCorner = max(0.0, abs(yk) - straightHalfY);
                float wx = halfSize.x - r + sqrt(max(0.0, r * r - dyCorner * dyCorner));
                float zy = (yk - q.y) * invSigma;
                sum += exp(-0.5 * zy * zy) * gaussInterval1D(q.x, wx, invSqrt2Sigma);
            }

            return sat(sum * normFactor);
        }

        float computeRRectPerimeterCoord(vec2 rel, vec2 midHalf, float midR, out float totalPerim)
        {
            float hx = max(0.0, midHalf.x - midR);
            float hy = max(0.0, midHalf.y - midR);
            float arcLen = 1.57079633 * midR;
            totalPerim = max(1e-3, 4.0 * hx + 4.0 * hy + 4.0 * arcLen);

            if (midR > 1e-4)
            {
                if (rel.x > hx && rel.y < -hy)
                {
                    float ang = atan(rel.x - hx, max(-hy - rel.y, 1e-6));
                    return 2.0 * hx + ang * midR;
                }
                if (rel.x > hx && rel.y > hy)
                {
                    float ang = atan(rel.y - hy, max(rel.x - hx, 1e-6));
                    return 2.0 * hx + arcLen + 2.0 * hy + ang * midR;
                }
                if (rel.x < -hx && rel.y > hy)
                {
                    float ang = atan(-hx - rel.x, max(rel.y - hy, 1e-6));
                    return 4.0 * hx + 2.0 * arcLen + 2.0 * hy + ang * midR;
                }
                if (rel.x < -hx && rel.y < -hy)
                {
                    float ang = atan(-hy - rel.y, max(-hx - rel.x, 1e-6));
                    return 4.0 * hx + 3.0 * arcLen + 4.0 * hy + ang * midR;
                }
            }

            float dTop = abs(rel.y + midHalf.y);
            float dRight = abs(rel.x - midHalf.x);
            float dBot = abs(rel.y - midHalf.y);
            float dLeft = abs(rel.x + midHalf.x);

            if (dTop <= dRight && dTop <= dBot && dTop <= dLeft)
            {
                return clamp(rel.x + hx, 0.0, 2.0 * hx);
            }
            if (dRight <= dBot && dRight <= dLeft)
            {
                return 2.0 * hx + arcLen + clamp(rel.y + hy, 0.0, 2.0 * hy);
            }
            if (dBot <= dLeft)
            {
                return 2.0 * hx + 2.0 * arcLen + 2.0 * hy + clamp(hx - rel.x, 0.0, 2.0 * hx);
            }
            return 4.0 * hx + 3.0 * arcLen + 2.0 * hy + clamp(hy - rel.y, 0.0, 2.0 * hy);
        }

        void main()
        {
            vec2 localPos = v_coords.xy;
            vec2 physPos = v_coords.zw;
            vec2 quadUv = v_uvAndScale.xy;
            float aaWidth = v_uvAndScale.z;

            float clipX = sat(min(physPos.x + 0.5, v_7.z) - max(physPos.x - 0.5, v_7.x));
            float clipY = sat(min(physPos.y + 0.5, v_7.w) - max(physPos.y - 0.5, v_7.y));
            float clipCov = clipX * clipY;
            if (clipCov <= 0.0005)
            {
                fragColor = vec4(0.0);
                return;
            }

            if (u_bOptions.x > 0.5)
            {
                vec2 secHalf = 0.5 * u_bSecondaryClipRect.zw;
                vec2 secCenter = u_bSecondaryClipRect.xy + secHalf;
                float secDist = sdRoundedBox(physPos - secCenter, secHalf, u_bSecondaryClipRadii);
                float secCov = sat(0.5 - secDist);
                clipCov *= (u_bOptions.x < 1.5) ? secCov : (1.0 - secCov);

                if (u_bTertiaryDiffRect.z > 0.0 && u_bTertiaryDiffRect.w > 0.0)
                {
                    float tx = sat(min(physPos.x + 0.5, u_bTertiaryDiffRect.x + u_bTertiaryDiffRect.z) - max(physPos.x - 0.5, u_bTertiaryDiffRect.x));
                    float ty = sat(min(physPos.y + 0.5, u_bTertiaryDiffRect.y + u_bTertiaryDiffRect.w) - max(physPos.y - 0.5, u_bTertiaryDiffRect.y));
                    clipCov *= (1.0 - tx * ty);
                }

                if (clipCov <= 0.0005)
                {
                    fragColor = vec4(0.0);
                    return;
                }
            }

            int kind = int(floor(v_6.z + 0.5));
            vec4 outPremul = vec4(0.0);

            if (kind == 0)
            {
                vec2 halfSize = 0.5 * v_0.zw;
                vec2 center = v_0.xy + halfSize;
                float d = sdRoundedBox(localPos - center, halfSize, v_1);
                outPremul = v_2 * sdfCoverage(d, aaWidth);
            }
            else if (kind == 1)
            {
                vec2 halfSize = 0.5 * v_0.zw;
                vec2 center = v_0.xy + halfSize;
                vec2 rel = localPos - center;
                float sw = max(v_4.x, 0.0);
                int styleCode = int(floor(v_4.y + 0.5));

                float dOut = sdRoundedBox(rel, halfSize, v_1);
                float covOut = sdfCoverage(dOut, aaWidth);
                vec2 inHalf = max(halfSize - vec2(sw), vec2(0.0));
                vec4 inRadii = max(v_1 - vec4(sw), vec4(0.0));
                float covIn = (halfSize.x > sw && halfSize.y > sw) ? sdfCoverage(sdRoundedBox(rel, inHalf, inRadii), aaWidth) : 0.0;

                float cov = 0.0;
                if (styleCode == 3 && sw >= 2.5 * aaWidth)
                {
                    float bandW = max(aaWidth, sw / 3.0);
                    vec2 m1Half = max(halfSize - vec2(bandW), vec2(0.0));
                    vec4 m1Radii = max(v_1 - vec4(bandW), vec4(0.0));
                    float covM1 = (halfSize.x > bandW && halfSize.y > bandW) ? sdfCoverage(sdRoundedBox(rel, m1Half, m1Radii), aaWidth) : 0.0;

                    float inOff = sw - bandW;
                    vec2 m2Half = max(halfSize - vec2(inOff), vec2(0.0));
                    vec4 m2Radii = max(v_1 - vec4(inOff), vec4(0.0));
                    float covM2 = (halfSize.x > inOff && halfSize.y > inOff) ? sdfCoverage(sdRoundedBox(rel, m2Half, m2Radii), aaWidth) : 0.0;

                    cov = sat(covOut * (1.0 - covM1) + covM2 * (1.0 - covIn));
                }
                else if (styleCode == 1 || styleCode == 2)
                {
                    vec2 midHalf = max(halfSize - vec2(0.5 * sw), vec2(0.0));
                    float avgR = 0.25 * (v_1.x + v_1.y + v_1.z + v_1.w);
                    float midR = clamp(avgR - 0.5 * sw, 0.0, min(midHalf.x, midHalf.y));
                    float perim = 1.0;
                    float s = computeRRectPerimeterCoord(rel, midHalf, midR, perim);
                    float rawPeriod = max(v_4.z, 2.0 * aaWidth);
                    float period = perim / max(1.0, floor(perim / rawPeriod + 0.5));
                    float phase = s - period * floor(s / max(period, 1e-4));

                    if (styleCode == 2)
                    {
                        float along = abs(phase - 0.5 * period);
                        float radial = dOut + 0.5 * sw;
                        cov = sdfCoverage(length(vec2(along, radial)) - 0.5 * sw, aaWidth);
                    }
                    else
                    {
                        float onLen = 0.6 * period;
                        float dashDist = abs(phase - 0.5 * onLen) - 0.5 * onLen;
                        cov = (covOut * (1.0 - covIn)) * sdfCoverage(dashDist, aaWidth);
                    }
                }
                else
                {
                    cov = covOut * (1.0 - covIn);
                }

                outPremul = v_2 * sat(cov);
            }
            else if (kind == 2)
            {
                vec2 pA = vec2(v_0.x, v_4.w >= 0.0 ? v_0.y : (v_0.y + v_0.w));
                vec2 pB = vec2(v_0.x + v_0.z, v_4.w >= 0.0 ? (v_0.y + v_0.w) : v_0.y);
                vec2 ab = pB - pA;
                float lenSq = dot(ab, ab);
                float len = sqrt(max(lenSq, 1e-8));
                vec2 dir = lenSq > 1e-8 ? (ab / len) : vec2(1.0, 0.0);
                vec2 rel = localPos - pA;
                float along = dot(rel, dir);
                float perp = abs(-rel.x * dir.y + rel.y * dir.x);
                float sw = max(v_4.x, aaWidth);
                float halfW = 0.5 * sw;
                int styleCode = int(floor(v_4.y + 0.5));

                float cov = 0.0;
                if (styleCode == 2)
                {
                    float period = max(v_4.z, sw * 2.0);
                    float nearest = clamp(floor(along / period + 0.5) * period, 0.0, len);
                    cov = sdfCoverage(length(vec2(along - nearest, perp)) - halfW, aaWidth);
                }
                else
                {
                    float dAlong = max(-along, along - len);
                    float covAlong = sdfCoverage(dAlong, aaWidth);
                    if (styleCode == 3 && sw >= 2.5 * aaWidth)
                    {
                        float bandW = max(aaWidth, sw / 3.0);
                        float off = max(bandW, 0.5 * (sw - bandW));
                        cov = covAlong * sdfCoverage(abs(perp - off) - 0.5 * bandW, aaWidth);
                    }
                    else if (styleCode == 1)
                    {
                        float period = max(v_4.z, sw * 3.0);
                        float onLen = 0.6 * period;
                        float posAlong = max(along, 0.0);
                        float phase = posAlong - period * floor(posAlong / period);
                        float dashDist = abs(phase - 0.5 * onLen) - 0.5 * onLen;
                        cov = covAlong * sdfCoverage(perp - halfW, aaWidth) * sdfCoverage(dashDist, aaWidth);
                    }
                    else
                    {
                        cov = sdfCoverage(max(dAlong, perp - halfW), aaWidth);
                    }
                }

                outPremul = v_2 * sat(cov);
            }
            else if (kind == 3 || kind == 4)
            {
                vec2 halfSize = 0.5 * v_0.zw;
                vec2 center = v_0.xy + halfSize;
                float cov = sdfCoverage(sdRoundedBox(localPos - center, halfSize, v_1), aaWidth);

                float t = 0.0;
                if (kind == 3)
                {
                    vec2 gVec = v_4.zw - v_4.xy;
                    t = dot(localPos - v_4.xy, gVec) / max(dot(gVec, gVec), 1e-6);
                }
                else
                {
                    vec2 rVec = (localPos - v_4.xy) / max(v_4.zw, vec2(1e-4));
                    t = length(rVec);
                }

                vec4 gradPremul;
                if (v_6.w < 0.0)
                {
                    gradPremul = mix(v_2, v_3, sat(t));
                }
                else
                {
                    int tileMode = int(floor(v_3.z + 0.5));
                    float decalMask = 1.0;
                    float tSample = sat(t);
                    if (tileMode == 1)
                    {
                        tSample = t - floor(t);
                    }
                    else if (tileMode == 2)
                    {
                        float m = t - 2.0 * floor(0.5 * t);
                        tSample = m > 1.0 ? (2.0 - m) : m;
                    }
                    else if (tileMode == 3)
                    {
                        decalMask = (t >= 0.0 && t <= 1.0) ? 1.0 : 0.0;
                    }

                    vec2 rampUv = vec2(mix(v_3.x, v_3.y, tSample), v_6.w);
                    gradPremul = textureLod(u_rgbaAtlas, rampUv, 0.0) * v_2 * decalMask;
                }

                outPremul = gradPremul * cov;
            }
            else if (kind == 5)
            {
                vec2 elemHalf = 0.5 * v_0.zw;
                vec2 elemCenter = v_0.xy + elemHalf;
                float elemInside = sdfCoverage(sdRoundedBox(localPos - elemCenter, elemHalf, v_1), aaWidth);

                float sigma = max(v_4.x, 0.0);
                float spread = v_4.y;
                float adjR = v_3.z;
                float cov = 0.0;

                if (v_4.z <= 0.5)
                {
                    vec2 shHalf = max(elemHalf + vec2(spread), vec2(0.0));
                    vec2 shCenter = elemCenter + v_3.xy;
                    float shAlpha = evalRoundedBoxShadow(localPos - shCenter, shHalf, adjR, sigma, aaWidth);
                    cov = shAlpha * (1.0 - elemInside);
                }
                else
                {
                    float holeW = v_0.z - 2.0 * spread;
                    float holeH = v_0.w - 2.0 * spread;
                    if (holeW <= 0.0 || holeH <= 0.0)
                    {
                        cov = elemInside;
                    }
                    else
                    {
                        vec2 holeHalf = 0.5 * vec2(holeW, holeH);
                        vec2 holeCenter = elemCenter + v_3.xy;
                        float holeAlpha = evalRoundedBoxShadow(localPos - holeCenter, holeHalf, adjR, sigma, aaWidth);
                        cov = (1.0 - holeAlpha) * elemInside;
                    }
                }

                outPremul = v_2 * sat(cov);
            }
            else if (kind == 6)
            {
                float cov = textureLod(u_r8Atlas, quadUv, 0.0).r;
                outPremul = v_2 * cov;
            }
            else if (kind == 7)
            {
                vec2 texUv = (u_bOptions.w > 0.5) ? vec2(quadUv.x, 1.0 - quadUv.y) : quadUv;
                vec4 tinted = textureLod(u_activeTex, texUv, 0.0) * v_2;
                if (v_6.w > 0.0)
                {
                    vec2 halfSize = 0.5 * v_0.zw;
                    vec2 center = v_0.xy + halfSize;
                    tinted *= sdfCoverage(sdRoundedBox(localPos - center, halfSize, v_1), aaWidth);
                }
                outPremul = tinted;
            }

            fragColor = outPremul * clipCov;
        }
        """;
}
