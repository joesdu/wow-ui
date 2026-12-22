using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace WowUI.Compiler.Core;

public static partial class LessCompiler
{
    private static bool TryEvaluateExtendedLessFunction(
        string lowerFn,
        List<LessEvalValue> args,
        LessScope scope,
        WowSourceSpan span,
        EvalContext ctx,
        out LessEvalValue result)
    {
        result = default;

        switch (lowerFn)
        {
            // -----------------------------------------------------------------
            // 1. LESS 2-arg rgba(#color, alpha) shorthand
            // -----------------------------------------------------------------
            case "rgba" when args.Count == 2:
                if (TryExtractColorArg(args[0], out var isDynC, out var cExpr, out var r, out var g, out var b, out _) &&
                    TryExtractRatioArg(args[1], out var isDynA, out var aExpr, out var ratio))
                {
                    if (!isDynC && !isDynA)
                    {
                        var na = ClampByte(Math.Round(Clamp01(ratio) * 255.0, MidpointRounding.AwayFromZero));
                        result = LessEvalValue.FromColor(r, g, b, na);
                        return true;
                    }
                    var cc = isDynC ? cExpr : FormatColorCtor(r, g, b, 255);
                    var ac = isDynA ? aExpr : FormatFloatLiteral(Clamp01(ratio));
                    result = LessEvalValue.FromCSharp($"({cc}).WithAlpha({ac})");
                    return true;
                }
                return false;

            // -----------------------------------------------------------------
            // 2. Color creation: hsv / hsva / color
            // -----------------------------------------------------------------
            case "hsv" when args.Count == 3:
            case "hsva" when args.Count == 4:
                if (TryExtractNumericArg(args[0], out var hVal) &&
                    TryExtractRatioArg(args[1], out var sDyn, out _, out var sVal) && !sDyn &&
                    TryExtractRatioArg(args[2], out var vDyn, out _, out var vVal) && !vDyn)
                {
                    var aVal = 1.0;
                    if (args.Count == 4 && (!TryExtractRatioArg(args[3], out var aDyn, out _, out aVal) || aDyn))
                    {
                        return false;
                    }
                    HsvToRgb(hVal, Clamp01(sVal), Clamp01(vVal), out var hr, out var hg, out var hb);
                    result = LessEvalValue.FromColor(hr, hg, hb, ClampByte(Math.Round(Clamp01(aVal) * 255.0, MidpointRounding.AwayFromZero)));
                    return true;
                }
                return false;

            case "color" when args.Count == 1:
                {
                    var raw = UnquoteForInterpolation(args[0].ToCssString()).Trim();
                    if (CssValueParser.TryParseColor(raw, out var cr, out var cg, out var cb, out var ca))
                    {
                        result = LessEvalValue.FromColor(cr, cg, cb, ca);
                        return true;
                    }
                    return false;
                }

            // -----------------------------------------------------------------
            // 3. Color operations: saturate, desaturate, fadein, fadeout, spin,
            //    tint, shade, greyscale, grayscale, contrast
            // -----------------------------------------------------------------
            case "saturate":
            case "desaturate":
                if (args.Count == 2 &&
                    TryExtractStaticColor(args[0], out r, out g, out b, out var a) &&
                    TryExtractRatioArg(args[1], out var satDyn, out _, out var satAmt) && !satDyn)
                {
                    RgbToHsl(r, g, b, out var h, out var s, out var l);
                    s = lowerFn == "saturate" ? Clamp01(s + satAmt) : Clamp01(s - satAmt);
                    HslToRgb(h, s, l, out var or, out var og, out var ob);
                    result = LessEvalValue.FromColor(or, og, ob, a);
                    return true;
                }
                return false;

            case "fadein":
            case "fadeout":
                if (args.Count == 2 &&
                    TryExtractStaticColor(args[0], out r, out g, out b, out a) &&
                    TryExtractRatioArg(args[1], out var faDyn, out _, out var faAmt) && !faDyn)
                {
                    var curA = a / 255.0;
                    var nextA = lowerFn == "fadein" ? Clamp01(curA + faAmt) : Clamp01(curA - faAmt);
                    result = LessEvalValue.FromColor(r, g, b, ClampByte(Math.Round(nextA * 255.0, MidpointRounding.AwayFromZero)));
                    return true;
                }
                return false;

            case "spin":
                if (args.Count == 2 &&
                    TryExtractStaticColor(args[0], out r, out g, out b, out a) &&
                    TryExtractNumericArg(args[1], out var spinDeg))
                {
                    RgbToHsl(r, g, b, out var h, out var s, out var l);
                    h = ((h + spinDeg) % 360.0 + 360.0) % 360.0;
                    HslToRgb(h, s, l, out var or, out var og, out var ob);
                    result = LessEvalValue.FromColor(or, og, ob, a);
                    return true;
                }
                return false;

            case "tint":
                if (args.Count == 2 &&
                    TryExtractColorArg(args[0], out var tDynC, out var tExpr, out r, out g, out b, out a) &&
                    TryExtractRatioArg(args[1], out var tDynW, out var tWExpr, out var tWeight))
                {
                    if (!tDynC && !tDynW)
                    {
                        MixRgba(r, g, b, a, 255, 255, 255, 255, tWeight, out var or, out var og, out var ob, out var oa);
                        result = LessEvalValue.FromColor(or, og, ob, oa);
                        return true;
                    }
                    var cc = tDynC ? tExpr : FormatColorCtor(r, g, b, a);
                    var wc = tDynW ? tWExpr : FormatFloatLiteral(Clamp01(tWeight));
                    result = LessEvalValue.FromCSharp($"FastColor.Mix({cc}, new ColorRgba(255, 255, 255, 255), {wc})");
                    return true;
                }
                return false;

            case "shade":
                if (args.Count == 2 &&
                    TryExtractColorArg(args[0], out var shDynC, out var shExpr, out r, out g, out b, out a) &&
                    TryExtractRatioArg(args[1], out var shDynW, out var shWExpr, out var shWeight))
                {
                    if (!shDynC && !shDynW)
                    {
                        MixRgba(r, g, b, a, 0, 0, 0, 255, shWeight, out var or, out var og, out var ob, out var oa);
                        result = LessEvalValue.FromColor(or, og, ob, oa);
                        return true;
                    }
                    var cc = shDynC ? shExpr : FormatColorCtor(r, g, b, a);
                    var wc = shDynW ? shWExpr : FormatFloatLiteral(Clamp01(shWeight));
                    result = LessEvalValue.FromCSharp($"FastColor.Mix({cc}, new ColorRgba(0, 0, 0, 255), {wc})");
                    return true;
                }
                return false;

            case "greyscale":
            case "grayscale":
                if (args.Count == 1 && TryExtractStaticColor(args[0], out r, out g, out b, out a))
                {
                    RgbToHsl(r, g, b, out var h, out _, out var l);
                    HslToRgb(h, 0.0, l, out var or, out var og, out var ob);
                    result = LessEvalValue.FromColor(or, og, ob, a);
                    return true;
                }
                return false;

            case "contrast":
                if (args.Count >= 1 && args.Count <= 4 && TryExtractStaticColor(args[0], out r, out g, out b, out a))
                {
                    byte dr = 0, dg = 0, db = 0, da = 255;
                    byte lr = 255, lg = 255, lb = 255, la = 255;
                    var threshold = 0.43;
                    if (args.Count >= 2 && TryExtractStaticColor(args[1], out var d1r, out var d1g, out var d1b, out var d1a))
                    {
                        dr = d1r; dg = d1g; db = d1b; da = d1a;
                    }
                    if (args.Count >= 3 && TryExtractStaticColor(args[2], out var l1r, out var l1g, out var l1b, out var l1a))
                    {
                        lr = l1r; lg = l1g; lb = l1b; la = l1a;
                    }
                    if (args.Count == 4 && TryExtractRatioArg(args[3], out var thDyn, out _, out var thVal) && !thDyn)
                    {
                        threshold = Clamp01(thVal);
                    }
                    // Ensure dark is actually darker than light per standard LESS spec
                    if (ComputeLuma(dr, dg, db) > ComputeLuma(lr, lg, lb))
                    {
                        (dr, lr) = (lr, dr); (dg, lg) = (lg, dg); (db, lb) = (lb, db); (da, la) = (la, da);
                    }
                    var luma = ComputeLuma(r, g, b);
                    result = luma < threshold
                        ? LessEvalValue.FromColor(lr, lg, lb, la)
                        : LessEvalValue.FromColor(dr, dg, db, da);
                    return true;
                }
                return false;

            // -----------------------------------------------------------------
            // 4. Color channels: red, green, blue, alpha, hue, saturation,
            //    lightness, luma, luminance
            // -----------------------------------------------------------------
            case "red":
                if (args.Count == 1 && TryExtractStaticColor(args[0], out r, out _, out _, out _))
                {
                    result = LessEvalValue.FromDimension(r, string.Empty);
                    return true;
                }
                return false;
            case "green":
                if (args.Count == 1 && TryExtractStaticColor(args[0], out _, out g, out _, out _))
                {
                    result = LessEvalValue.FromDimension(g, string.Empty);
                    return true;
                }
                return false;
            case "blue":
                if (args.Count == 1 && TryExtractStaticColor(args[0], out _, out _, out b, out _))
                {
                    result = LessEvalValue.FromDimension(b, string.Empty);
                    return true;
                }
                return false;
            case "alpha":
                if (args.Count == 1 && TryExtractStaticColor(args[0], out _, out _, out _, out a))
                {
                    result = LessEvalValue.FromDimension(Math.Round(a / 255.0, 4), string.Empty);
                    return true;
                }
                return false;
            case "hue":
                if (args.Count == 1 && TryExtractStaticColor(args[0], out r, out g, out b, out _))
                {
                    RgbToHsl(r, g, b, out var h, out _, out _);
                    result = LessEvalValue.FromDimension(Math.Round(h, 4), string.Empty);
                    return true;
                }
                return false;
            case "saturation":
                if (args.Count == 1 && TryExtractStaticColor(args[0], out r, out g, out b, out _))
                {
                    RgbToHsl(r, g, b, out _, out var s, out _);
                    result = LessEvalValue.FromDimension(Math.Round(s * 100.0, 4), "%");
                    return true;
                }
                return false;
            case "lightness":
                if (args.Count == 1 && TryExtractStaticColor(args[0], out r, out g, out b, out _))
                {
                    RgbToHsl(r, g, b, out _, out _, out var l);
                    result = LessEvalValue.FromDimension(Math.Round(l * 100.0, 4), "%");
                    return true;
                }
                return false;
            case "luma":
                if (args.Count == 1 && TryExtractStaticColor(args[0], out r, out g, out b, out _))
                {
                    result = LessEvalValue.FromDimension(Math.Round(ComputeLuma(r, g, b) * 100.0, 4), "%");
                    return true;
                }
                return false;
            case "luminance":
                if (args.Count == 1 && TryExtractStaticColor(args[0], out r, out g, out b, out _))
                {
                    var lum = (0.2126 * r + 0.7152 * g + 0.0722 * b) / 255.0;
                    result = LessEvalValue.FromDimension(Math.Round(lum * 100.0, 4), "%");
                    return true;
                }
                return false;

            // -----------------------------------------------------------------
            // 5. Color blending functions
            // -----------------------------------------------------------------
            case "multiply":
            case "screen":
            case "overlay":
            case "softlight":
            case "hardlight":
            case "difference":
            case "exclusion":
            case "average":
            case "negation":
                if (args.Count == 2 &&
                    TryExtractStaticColor(args[0], out var r1, out var g1, out var b1, out var a1) &&
                    TryExtractStaticColor(args[1], out var r2, out var g2, out var b2, out var a2))
                {
                    BlendColors(lowerFn, r1, g1, b1, a1, r2, g2, b2, a2, out var br, out var bg, out var bb, out var ba);
                    result = LessEvalValue.FromColor(br, bg, bb, ba);
                    return true;
                }
                return false;

            // -----------------------------------------------------------------
            // 6. Math functions
            // -----------------------------------------------------------------
            case "ceil" when args.Count == 1 && args[0].Kind == LessEvalKind.Dimension:
                result = LessEvalValue.FromDimension(Math.Ceiling(args[0].Number), args[0].Unit);
                return true;

            case "floor" when args.Count == 1 && args[0].Kind == LessEvalKind.Dimension:
                result = LessEvalValue.FromDimension(Math.Floor(args[0].Number), args[0].Unit);
                return true;

            case "round" when args.Count >= 1 && args.Count <= 2 && args[0].Kind == LessEvalKind.Dimension:
                {
                    var places = 0;
                    if (args.Count == 2 && args[1].Kind == LessEvalKind.Dimension)
                    {
                        places = Math.Max(0, Math.Min(10, (int)Math.Round(args[1].Number)));
                    }
                    result = LessEvalValue.FromDimension(Math.Round(args[0].Number, places, MidpointRounding.AwayFromZero), args[0].Unit);
                    return true;
                }

            case "abs" when args.Count == 1 && args[0].Kind == LessEvalKind.Dimension:
                result = LessEvalValue.FromDimension(Math.Abs(args[0].Number), args[0].Unit);
                return true;

            case "sqrt" when args.Count == 1 && args[0].Kind == LessEvalKind.Dimension && args[0].Number >= 0:
                result = LessEvalValue.FromDimension(Math.Sqrt(args[0].Number), args[0].Unit);
                return true;

            case "pow" when args.Count == 2 && args[0].Kind == LessEvalKind.Dimension && args[1].Kind == LessEvalKind.Dimension:
                result = LessEvalValue.FromDimension(Math.Pow(args[0].Number, args[1].Number), args[0].Unit);
                return true;

            case "mod" when args.Count == 2 && args[0].Kind == LessEvalKind.Dimension && args[1].Kind == LessEvalKind.Dimension && Math.Abs(args[1].Number) > 1e-12:
                result = LessEvalValue.FromDimension(args[0].Number % args[1].Number, args[0].Unit);
                return true;

            case "percentage" when args.Count == 1 && args[0].Kind == LessEvalKind.Dimension:
                result = LessEvalValue.FromDimension(args[0].Number * 100.0, "%");
                return true;

            case "pi" when args.Count == 0:
                result = LessEvalValue.FromDimension(Math.PI, string.Empty);
                return true;

            case "sin" when args.Count == 1 && args[0].Kind == LessEvalKind.Dimension:
                result = LessEvalValue.FromDimension(Math.Sin(ToRadians(args[0].Number, args[0].Unit)), string.Empty);
                return true;

            case "cos" when args.Count == 1 && args[0].Kind == LessEvalKind.Dimension:
                result = LessEvalValue.FromDimension(Math.Cos(ToRadians(args[0].Number, args[0].Unit)), string.Empty);
                return true;

            case "tan" when args.Count == 1 && args[0].Kind == LessEvalKind.Dimension:
                result = LessEvalValue.FromDimension(Math.Tan(ToRadians(args[0].Number, args[0].Unit)), string.Empty);
                return true;

            case "asin" when args.Count == 1 && args[0].Kind == LessEvalKind.Dimension && args[0].Number >= -1 && args[0].Number <= 1:
                result = LessEvalValue.FromDimension(Math.Asin(args[0].Number), "rad");
                return true;

            case "acos" when args.Count == 1 && args[0].Kind == LessEvalKind.Dimension && args[0].Number >= -1 && args[0].Number <= 1:
                result = LessEvalValue.FromDimension(Math.Acos(args[0].Number), "rad");
                return true;

            case "atan" when args.Count == 1 && args[0].Kind == LessEvalKind.Dimension:
                result = LessEvalValue.FromDimension(Math.Atan(args[0].Number), "rad");
                return true;

            case "unit" when args.Count >= 1 && args.Count <= 2 && args[0].Kind == LessEvalKind.Dimension:
                {
                    var nextUnit = args.Count == 2 ? UnquoteForInterpolation(args[1].ToCssString()).Trim() : string.Empty;
                    result = LessEvalValue.FromDimension(args[0].Number, nextUnit);
                    return true;
                }

            case "convert" when args.Count == 2 && args[0].Kind == LessEvalKind.Dimension:
                {
                    var targetUnit = UnquoteForInterpolation(args[1].ToCssString()).Trim().ToLowerInvariant();
                    if (TryConvertUnit(args[0].Number, args[0].Unit.ToLowerInvariant(), targetUnit, out var converted))
                    {
                        result = LessEvalValue.FromDimension(converted, targetUnit);
                        return true;
                    }
                    return false;
                }

            // min() / max(): fold ONLY when every arg is a static Dimension with identical (or unitless) unit;
            // preserve runtime CSS min()/max() for mixed units like min(40vh, 300px)!
            case "min" when args.Count >= 1:
            case "max" when args.Count >= 1:
                if (TryFoldSameUnitMinMax(lowerFn == "min", args, out result))
                {
                    return true;
                }
                return false;

            // -----------------------------------------------------------------
            // 7. Logical, String, List & Type functions
            // -----------------------------------------------------------------
            case "boolean" when args.Count == 1:
                result = LessEvalValue.FromRaw(IsTruthyLessCondition(args[0], scope, span, ctx) ? "true" : "false");
                return true;

            case "if" when args.Count >= 2 && args.Count <= 3:
                {
                    var cond = IsTruthyLessCondition(args[0], scope, span, ctx);
                    result = cond
                        ? args[1]
                        : (args.Count == 3 ? args[2] : LessEvalValue.FromRaw(string.Empty));
                    return true;
                }

            case "e" when args.Count == 1:
                result = LessEvalValue.FromRaw(UnquoteForInterpolation(args[0].ToCssString()));
                return true;

            case "escape" when args.Count == 1:
                result = LessEvalValue.FromRaw(Uri.EscapeDataString(UnquoteForInterpolation(args[0].ToCssString())));
                return true;

            case "replace" when args.Count >= 3 && args.Count <= 4:
                {
                    var srcRaw = args[0].ToCssString();
                    var quote = srcRaw.Length >= 2 && (srcRaw[0] == '"' || srcRaw[0] == '\'') && srcRaw[srcRaw.Length - 1] == srcRaw[0]
                        ? srcRaw[0]
                        : '\0';
                    var input = UnquoteForInterpolation(srcRaw);
                    var pattern = UnquoteForInterpolation(args[1].ToCssString());
                    var replacement = UnquoteForInterpolation(args[2].ToCssString());
                    var flags = args.Count == 4 ? UnquoteForInterpolation(args[3].ToCssString()) : string.Empty;
                    var ignoreCase = ContainsCharIgnoreCase(flags, 'i');
                    var isGlobal = ContainsCharIgnoreCase(flags, 'g');
                    var replaced = ReplaceLightweightPattern(input, pattern, replacement, ignoreCase, isGlobal);
                    result = LessEvalValue.FromRaw(quote != '\0' ? quote + replaced + quote : replaced);
                    return true;
                }

            case "length" when args.Count == 1:
                {
                    var items = SplitLessList(args[0].ToCssString());
                    result = LessEvalValue.FromDimension(items.Count, string.Empty);
                    return true;
                }

            case "extract" when args.Count == 2 && args[1].Kind == LessEvalKind.Dimension:
                {
                    var items = SplitLessList(args[0].ToCssString());
                    var index = (int)Math.Round(args[1].Number) - 1;
                    if (index >= 0 && index < items.Count)
                    {
                        result = EvaluateValueExpression(items[index], string.Empty, scope, span, ctx);
                        return true;
                    }
                    result = LessEvalValue.FromRaw(string.Empty);
                    return true;
                }

            case "range" when args.Count >= 1 && args.Count <= 3 && args[0].Kind == LessEvalKind.Dimension:
                {
                    double startVal, endVal, stepVal;
                    string rUnit;
                    if (args.Count == 1)
                    {
                        startVal = 1.0;
                        endVal = args[0].Number;
                        stepVal = 1.0;
                        rUnit = args[0].Unit;
                    }
                    else
                    {
                        if (args[1].Kind != LessEvalKind.Dimension) return false;
                        startVal = args[0].Number;
                        endVal = args[1].Number;
                        stepVal = args.Count == 3 && args[2].Kind == LessEvalKind.Dimension ? args[2].Number : 1.0;
                        rUnit = args[0].Unit.Length > 0 ? args[0].Unit : args[1].Unit;
                    }
                    if (stepVal <= 0.0) return false;
                    var sb = new StringBuilder();
                    var count = 0;
                    for (var cur = startVal; cur <= endVal + 1e-9 && count < 256; cur += stepVal, count++)
                    {
                        if (count > 0) sb.Append(' ');
                        sb.Append(FormatNumber(cur)).Append(rUnit);
                    }
                    result = LessEvalValue.FromRaw(sb.ToString());
                    return true;
                }

            // Type inspection predicates
            case "iscolor" when args.Count == 1:
                result = LessEvalValue.FromRaw(TryExtractStaticColor(args[0], out _, out _, out _, out _) ? "true" : "false");
                return true;

            case "isnumber" when args.Count == 1:
                result = LessEvalValue.FromRaw(args[0].Kind == LessEvalKind.Dimension ? "true" : "false");
                return true;

            case "isstring" when args.Count == 1:
                {
                    var txt = args[0].ToCssString().Trim();
                    var isStr = txt.Length >= 2 && ((txt[0] == '"' && txt[txt.Length - 1] == '"') || (txt[0] == '\'' && txt[txt.Length - 1] == '\''));
                    result = LessEvalValue.FromRaw(isStr ? "true" : "false");
                    return true;
                }

            case "iskeyword" when args.Count == 1:
                {
                    var txt = args[0].ToCssString().Trim();
                    var isKw = args[0].Kind == LessEvalKind.RawText && txt.Length > 0 && IsValidLessIdent(txt);
                    result = LessEvalValue.FromRaw(isKw ? "true" : "false");
                    return true;
                }

            case "isurl" when args.Count == 1:
                {
                    var txt = args[0].ToCssString().Trim();
                    result = LessEvalValue.FromRaw(txt.StartsWith("url(", StringComparison.OrdinalIgnoreCase) ? "true" : "false");
                    return true;
                }

            case "ispixel" when args.Count == 1:
                result = LessEvalValue.FromRaw(args[0].Kind == LessEvalKind.Dimension && string.Equals(args[0].Unit, "px", StringComparison.OrdinalIgnoreCase) ? "true" : "false");
                return true;

            case "isem" when args.Count == 1:
                result = LessEvalValue.FromRaw(args[0].Kind == LessEvalKind.Dimension && string.Equals(args[0].Unit, "em", StringComparison.OrdinalIgnoreCase) ? "true" : "false");
                return true;

            case "ispercentage" when args.Count == 1:
                result = LessEvalValue.FromRaw(args[0].Kind == LessEvalKind.Dimension && string.Equals(args[0].Unit, "%", StringComparison.Ordinal) ? "true" : "false");
                return true;

            case "isunit" when args.Count == 2:
                {
                    var expectedUnit = UnquoteForInterpolation(args[1].ToCssString()).Trim();
                    var matched = args[0].Kind == LessEvalKind.Dimension && string.Equals(args[0].Unit, expectedUnit, StringComparison.OrdinalIgnoreCase);
                    result = LessEvalValue.FromRaw(matched ? "true" : "false");
                    return true;
                }

            case "isdefined" when args.Count == 1:
                {
                    var rawName = args[0].ToCssString().Trim();
                    var defined = args[0].Kind != LessEvalKind.RawText || rawName.Length == 0 || rawName[0] != '@';
                    result = LessEvalValue.FromRaw(defined ? "true" : "false");
                    return true;
                }

            default:
                return false;
        }
    }

    private static bool TryExtractStaticColor(LessEvalValue val, out byte r, out byte g, out byte b, out byte a)
    {
        if (TryExtractColorArg(val, out var isDyn, out _, out r, out g, out b, out a) && !isDyn)
        {
            return true;
        }
        r = g = b = a = 0;
        return false;
    }

    private static bool TryExtractNumericArg(LessEvalValue val, out double number)
    {
        if (val.Kind == LessEvalKind.Dimension)
        {
            number = val.Number;
            return true;
        }
        number = 0.0;
        return false;
    }

    private static bool TryFoldSameUnitMinMax(bool isMin, List<LessEvalValue> args, out LessEvalValue folded)
    {
        folded = default;
        if (args.Count == 0 || args[0].Kind != LessEvalKind.Dimension) return false;

        var commonUnit = args[0].Unit;
        var best = args[0].Number;

        for (var i = 1; i < args.Count; i++)
        {
            if (args[i].Kind != LessEvalKind.Dimension) return false;
            var u = args[i].Unit;
            if (commonUnit.Length == 0)
            {
                commonUnit = u;
            }
            else if (u.Length > 0 && !string.Equals(commonUnit, u, StringComparison.OrdinalIgnoreCase))
            {
                // Mixed units (e.g. min(40vh, 300px)) -> keep as runtime CSS min()/max()!
                return false;
            }
            best = isMin ? Math.Min(best, args[i].Number) : Math.Max(best, args[i].Number);
        }

        folded = LessEvalValue.FromDimension(best, commonUnit);
        return true;
    }

    private static List<string> SplitLessList(string text)
    {
        var trimmed = text.Trim();
        if (trimmed.Length == 0) return new List<string>(0);

        if (ContainsTopLevelChar(trimmed, ','))
        {
            var raw = SplitTopLevelChar(trimmed, ',');
            var cleaned = new List<string>(raw.Count);
            for (var i = 0; i < raw.Count; i++)
            {
                var p = raw[i].Trim();
                if (p.Length > 0) cleaned.Add(p);
            }
            return cleaned;
        }

        // Space-separated list
        var result = new List<string>();
        var quote = '\0';
        var paren = 0;
        var start = -1;
        for (var i = 0; i < trimmed.Length; i++)
        {
            var c = trimmed[i];
            if (quote != '\0')
            {
                if (c == '\\' && i + 1 < trimmed.Length) { i++; continue; }
                if (c == quote) quote = '\0';
                continue;
            }
            if (c == '"' || c == '\'')
            {
                if (start < 0) start = i;
                quote = c;
            }
            else if (c == '(')
            {
                if (start < 0) start = i;
                paren++;
            }
            else if (c == ')' && paren > 0)
            {
                paren--;
            }
            else if (char.IsWhiteSpace(c) && paren == 0)
            {
                if (start >= 0)
                {
                    result.Add(trimmed.Substring(start, i - start));
                    start = -1;
                }
            }
            else if (start < 0)
            {
                start = i;
            }
        }
        if (start >= 0) result.Add(trimmed.Substring(start));
        return result;
    }

    private static bool IsTruthyLessCondition(LessEvalValue val, LessScope scope, WowSourceSpan span, EvalContext ctx)
    {
        var txt = val.ToCssString().Trim();
        if (string.Equals(txt, "true", StringComparison.OrdinalIgnoreCase)) return true;
        if (string.Equals(txt, "false", StringComparison.OrdinalIgnoreCase) || txt.Length == 0) return false;
        // Support inline comparison expressions inside if(a > b, ...) / boolean(a = b)
        if (ContainsChar(txt, '=') || ContainsChar(txt, '<') || ContainsChar(txt, '>'))
        {
            return EvaluateGuardExpression(txt, scope, span, ctx, anyNonDefaultMatched: false);
        }
        return false;
    }

    private static string ReplaceLightweightPattern(string input, string pattern, string replacement, bool ignoreCase, bool global)
    {
        if (string.IsNullOrEmpty(pattern)) return input;
        var cmp = ignoreCase ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;

        // Fast path for common ^prefix / suffix$ anchored literals and plain literals without dragging System.Text.RegularExpressions into Native AOT.
        var anchorStart = pattern[0] == '^';
        var anchorEnd = pattern[pattern.Length - 1] == '$' && (pattern.Length < 2 || pattern[pattern.Length - 2] != '\\');
        var core = pattern.Substring(anchorStart ? 1 : 0, pattern.Length - (anchorStart ? 1 : 0) - (anchorEnd ? 1 : 0));

        // Unescape simple backslash escapes (\., \-, \/, \+) when no regex quantifiers are present
        var isSimpleLiteral = true;
        var litSb = new StringBuilder(core.Length);
        for (var i = 0; i < core.Length; i++)
        {
            var c = core[i];
            if (c == '\\' && i + 1 < core.Length)
            {
                var next = core[i + 1];
                if (next == 'd' || next == 'w' || next == 's' || next == 'D' || next == 'W' || next == 'S' || next == 'b')
                {
                    isSimpleLiteral = false;
                    break;
                }
                litSb.Append(next);
                i++;
                continue;
            }
            if (c == '.' || c == '*' || c == '+' || c == '?' || c == '[' || c == '(' || c == '|' || c == '{')
            {
                isSimpleLiteral = false;
                break;
            }
            litSb.Append(c);
        }

        if (isSimpleLiteral)
        {
            var lit = litSb.ToString();
            if (lit.Length == 0) return input;
            if (anchorStart && anchorEnd)
            {
                return string.Equals(input, lit, cmp) ? ExpandSimpleReplacement(replacement, input) : input;
            }
            if (anchorStart)
            {
                if (!input.StartsWith(lit, cmp)) return input;
                var startSb = new StringBuilder(input.Length);
                startSb.Append(ExpandSimpleReplacement(replacement, input.Substring(0, lit.Length)));
                startSb.Append(input, lit.Length, input.Length - lit.Length);
                return startSb.ToString();
            }
            if (anchorEnd)
            {
                if (!input.EndsWith(lit, cmp)) return input;
                var endSb = new StringBuilder(input.Length);
                var tailStart = input.Length - lit.Length;
                endSb.Append(input, 0, tailStart);
                endSb.Append(ExpandSimpleReplacement(replacement, input.Substring(tailStart)));
                return endSb.ToString();
            }

            var sb = new StringBuilder(input.Length);
            var pos = 0;
            while (pos <= input.Length)
            {
                var found = input.IndexOf(lit, pos, cmp);
                if (found < 0)
                {
                    sb.Append(input, pos, input.Length - pos);
                    break;
                }
                sb.Append(input, pos, found - pos);
                sb.Append(ExpandSimpleReplacement(replacement, input.Substring(found, lit.Length)));
                pos = found + lit.Length;
                if (!global)
                {
                    sb.Append(input, pos, input.Length - pos);
                    break;
                }
            }
            return sb.ToString();
        }

        // Lightweight character-class / wildcard matcher for patterns like [0-9]+, \s+, \d+, foo|bar
        var sbOut = new StringBuilder(input.Length);
        var idx = 0;
        var replacedAny = false;
        while (idx < input.Length)
        {
            if (anchorStart && idx > 0)
            {
                sbOut.Append(input, idx, input.Length - idx);
                break;
            }
            if (TryMatchSimplePatternAt(input, idx, core, ignoreCase, anchorEnd, out var matchLen) && matchLen > 0)
            {
                sbOut.Append(ExpandSimpleReplacement(replacement, input.Substring(idx, matchLen)));
                idx += matchLen;
                replacedAny = true;
                if (!global)
                {
                    sbOut.Append(input, idx, input.Length - idx);
                    break;
                }
                continue;
            }
            sbOut.Append(input[idx++]);
        }
        return replacedAny ? sbOut.ToString() : input;
    }

    private static string ExpandSimpleReplacement(string replacement, string matched)
        => replacement.Contains("$&", StringComparison.Ordinal) ? replacement.Replace("$&", matched) : replacement;

    private static bool TryMatchSimplePatternAt(string input, int startIdx, string pattern, bool ignoreCase, bool mustEnd, out int matchLen)
    {
        matchLen = 0;
        if (TryMatchAtomChain(input, startIdx, pattern, 0, ignoreCase, mustEnd, out var endIdx))
        {
            matchLen = endIdx - startIdx;
            return true;
        }
        return false;
    }

    private static bool TryMatchAtomChain(string input, int sPos, string pat, int pPos, bool ignoreCase, bool mustEnd, out int endPos)
    {
        while (pPos < pat.Length)
        {
            var atomStart = pPos;
            var atomEnd = AdvancePatternAtom(pat, pPos);
            var quant = atomEnd < pat.Length && (pat[atomEnd] == '*' || pat[atomEnd] == '+' || pat[atomEnd] == '?') ? pat[atomEnd] : '\0';
            var nextP = quant != '\0' ? atomEnd + 1 : atomEnd;

            if (quant == '\0')
            {
                if (sPos >= input.Length || !MatchesPatternAtom(input[sPos], pat, atomStart, atomEnd, ignoreCase))
                {
                    endPos = sPos;
                    return false;
                }
                sPos++;
                pPos = nextP;
                continue;
            }

            var minCount = quant == '+' ? 1 : 0;
            var maxCount = quant == '?' ? 1 : input.Length - sPos;
            var matched = 0;
            while (matched < maxCount && sPos + matched < input.Length && MatchesPatternAtom(input[sPos + matched], pat, atomStart, atomEnd, ignoreCase))
            {
                matched++;
            }
            for (var take = matched; take >= minCount; take--)
            {
                if (TryMatchAtomChain(input, sPos + take, pat, nextP, ignoreCase, mustEnd, out endPos))
                {
                    return true;
                }
            }
            endPos = sPos;
            return false;
        }

        endPos = sPos;
        return !mustEnd || sPos == input.Length;
    }

    private static int AdvancePatternAtom(string pat, int pos)
    {
        if (pat[pos] == '\\' && pos + 1 < pat.Length) return pos + 2;
        if (pat[pos] == '[')
        {
            var i = pos + 1;
            if (i < pat.Length && pat[i] == '^') i++;
            while (i < pat.Length && pat[i] != ']')
            {
                if (pat[i] == '\\' && i + 1 < pat.Length) i += 2;
                else i++;
            }
            return i < pat.Length ? i + 1 : pat.Length;
        }
        return pos + 1;
    }

    private static bool MatchesPatternAtom(char ch, string pat, int start, int end, bool ignoreCase)
    {
        var len = end - start;
        if (len == 1 && pat[start] == '.') return ch != '\r' && ch != '\n';
        if (len == 2 && pat[start] == '\\')
        {
            var esc = pat[start + 1];
            return esc switch
            {
                'd' => char.IsDigit(ch),
                'D' => !char.IsDigit(ch),
                's' => char.IsWhiteSpace(ch),
                'S' => !char.IsWhiteSpace(ch),
                'w' => char.IsLetterOrDigit(ch) || ch == '_',
                'W' => !(char.IsLetterOrDigit(ch) || ch == '_'),
                _ => ignoreCase ? char.ToUpperInvariant(ch) == char.ToUpperInvariant(esc) : ch == esc
            };
        }
        if (len >= 2 && pat[start] == '[' && pat[end - 1] == ']')
        {
            var i = start + 1;
            var negate = i < end - 1 && pat[i] == '^';
            if (negate) i++;
            var matched = false;
            var cmpCh = ignoreCase ? char.ToUpperInvariant(ch) : ch;
            while (i < end - 1)
            {
                var lo = pat[i];
                if (lo == '\\' && i + 1 < end - 1) { lo = pat[++i]; }
                if (i + 2 < end - 1 && pat[i + 1] == '-')
                {
                    var hi = pat[i + 2];
                    var loC = ignoreCase ? char.ToUpperInvariant(lo) : lo;
                    var hiC = ignoreCase ? char.ToUpperInvariant(hi) : hi;
                    if (cmpCh >= loC && cmpCh <= hiC) matched = true;
                    i += 3;
                }
                else
                {
                    var loC = ignoreCase ? char.ToUpperInvariant(lo) : lo;
                    if (cmpCh == loC) matched = true;
                    i++;
                }
            }
            return negate ? !matched : matched;
        }
        return ignoreCase ? char.ToUpperInvariant(ch) == char.ToUpperInvariant(pat[start]) : ch == pat[start];
    }

    private static bool ContainsChar(string s, char ch)
    {
        for (var i = 0; i < s.Length; i++)
        {
            if (s[i] == ch) return true;
        }
        return false;
    }

    private static bool ContainsCharIgnoreCase(string s, char lowerCh)
    {
        var upperCh = char.ToUpperInvariant(lowerCh);
        for (var i = 0; i < s.Length; i++)
        {
            if (s[i] == lowerCh || s[i] == upperCh) return true;
        }
        return false;
    }

    private static double ToRadians(double value, string unit)
    {
        if (string.Equals(unit, "deg", StringComparison.OrdinalIgnoreCase)) return value * Math.PI / 180.0;
        if (string.Equals(unit, "grad", StringComparison.OrdinalIgnoreCase)) return value * Math.PI / 200.0;
        if (string.Equals(unit, "turn", StringComparison.OrdinalIgnoreCase)) return value * Math.PI * 2.0;
        return value; // rad or unitless
    }

    private static bool TryConvertUnit(double value, string fromUnit, string toUnit, out double result)
    {
        result = value;
        if (string.Equals(fromUnit, toUnit, StringComparison.OrdinalIgnoreCase)) return true;

        // Time conversions
        if (TryTimeToSeconds(fromUnit, out var fromSec) && TryTimeToSeconds(toUnit, out var toSec))
        {
            result = value * fromSec / toSec;
            return true;
        }
        // Angle conversions
        if (TryAngleToDeg(fromUnit, out var fromDeg) && TryAngleToDeg(toUnit, out var toDeg))
        {
            result = value * fromDeg / toDeg;
            return true;
        }
        // Absolute length conversions
        if (TryLengthToPx(fromUnit, out var fromPx) && TryLengthToPx(toUnit, out var toPx))
        {
            result = value * fromPx / toPx;
            return true;
        }
        return false;
    }

    private static bool TryTimeToSeconds(string unit, out double factor)
    {
        switch (unit)
        {
            case "s": factor = 1.0; return true;
            case "ms": factor = 0.001; return true;
            default: factor = 0; return false;
        }
    }

    private static bool TryAngleToDeg(string unit, out double factor)
    {
        switch (unit)
        {
            case "deg": factor = 1.0; return true;
            case "rad": factor = 180.0 / Math.PI; return true;
            case "grad": factor = 0.9; return true;
            case "turn": factor = 360.0; return true;
            default: factor = 0; return false;
        }
    }

    private static bool TryLengthToPx(string unit, out double factor)
    {
        switch (unit)
        {
            case "px": factor = 1.0; return true;
            case "in": factor = 96.0; return true;
            case "cm": factor = 96.0 / 2.54; return true;
            case "mm": factor = 96.0 / 25.4; return true;
            case "pt": factor = 96.0 / 72.0; return true;
            case "pc": factor = 16.0; return true;
            default: factor = 0; return false;
        }
    }

    private static double ComputeLuma(byte r, byte g, byte b)
    {
        var rl = LinearizeSrgb(r / 255.0);
        var gl = LinearizeSrgb(g / 255.0);
        var bl = LinearizeSrgb(b / 255.0);
        return 0.2126 * rl + 0.7152 * gl + 0.0722 * bl;
    }

    private static double LinearizeSrgb(double c)
        => c <= 0.03928 ? c / 12.92 : Math.Pow((c + 0.055) / 1.055, 2.4);

    private static void RgbToHsl(byte r, byte g, byte b, out double h, out double s, out double l)
    {
        var rf = r / 255.0;
        var gf = g / 255.0;
        var bf = b / 255.0;
        var max = Math.Max(rf, Math.Max(gf, bf));
        var min = Math.Min(rf, Math.Min(gf, bf));
        l = (max + min) * 0.5;
        var d = max - min;
        if (d < 1e-12)
        {
            h = 0.0;
            s = 0.0;
            return;
        }
        s = l > 0.5 ? d / (2.0 - max - min) : d / (max + min);
        if (Math.Abs(max - rf) < 1e-12) h = ((gf - bf) / d + (gf < bf ? 6.0 : 0.0)) * 60.0;
        else if (Math.Abs(max - gf) < 1e-12) h = ((bf - rf) / d + 2.0) * 60.0;
        else h = ((rf - gf) / d + 4.0) * 60.0;
    }

    private static void HslToRgb(double h, double s, double l, out byte r, out byte g, out byte b)
    {
        h = ((h % 360.0) + 360.0) % 360.0;
        s = Clamp01(s);
        l = Clamp01(l);
        if (s < 1e-12)
        {
            var gray = ClampByte(Math.Round(l * 255.0, MidpointRounding.AwayFromZero));
            r = g = b = gray;
            return;
        }
        var q = l < 0.5 ? l * (1.0 + s) : l + s - l * s;
        var p = 2.0 * l - q;
        var hk = h / 360.0;
        r = ClampByte(Math.Round(HueToChannel(p, q, hk + 1.0 / 3.0) * 255.0, MidpointRounding.AwayFromZero));
        g = ClampByte(Math.Round(HueToChannel(p, q, hk) * 255.0, MidpointRounding.AwayFromZero));
        b = ClampByte(Math.Round(HueToChannel(p, q, hk - 1.0 / 3.0) * 255.0, MidpointRounding.AwayFromZero));
    }

    private static double HueToChannel(double p, double q, double t)
    {
        if (t < 0.0) t += 1.0;
        if (t > 1.0) t -= 1.0;
        if (t < 1.0 / 6.0) return p + (q - p) * 6.0 * t;
        if (t < 0.5) return q;
        if (t < 2.0 / 3.0) return p + (q - p) * (2.0 / 3.0 - t) * 6.0;
        return p;
    }

    private static void HsvToRgb(double h, double s, double v, out byte r, out byte g, out byte b)
    {
        h = ((h % 360.0) + 360.0) % 360.0;
        var c = v * s;
        var x = c * (1.0 - Math.Abs((h / 60.0) % 2.0 - 1.0));
        var m = v - c;
        double rf, gf, bf;
        if (h < 60.0) { rf = c; gf = x; bf = 0; }
        else if (h < 120.0) { rf = x; gf = c; bf = 0; }
        else if (h < 180.0) { rf = 0; gf = c; bf = x; }
        else if (h < 240.0) { rf = 0; gf = x; bf = c; }
        else if (h < 300.0) { rf = x; gf = 0; bf = c; }
        else { rf = c; gf = 0; bf = x; }
        r = ClampByte(Math.Round((rf + m) * 255.0, MidpointRounding.AwayFromZero));
        g = ClampByte(Math.Round((gf + m) * 255.0, MidpointRounding.AwayFromZero));
        b = ClampByte(Math.Round((bf + m) * 255.0, MidpointRounding.AwayFromZero));
    }

    private static void BlendColors(
        string mode,
        byte r1, byte g1, byte b1, byte a1,
        byte r2, byte g2, byte b2, byte a2,
        out byte r, out byte g, out byte b, out byte a)
    {
        var ab = a1 / 255.0;
        var @as = a2 / 255.0;
        var ar = @as + ab * (1.0 - @as);
        a = ClampByte(Math.Round(ar * 255.0, MidpointRounding.AwayFromZero));
        r = BlendChannel(mode, r1 / 255.0, r2 / 255.0, ab, @as, ar);
        g = BlendChannel(mode, g1 / 255.0, g2 / 255.0, ab, @as, ar);
        b = BlendChannel(mode, b1 / 255.0, b2 / 255.0, ab, @as, ar);
    }

    private static byte BlendChannel(string mode, double cb, double cs, double ab, double @as, double ar)
    {
        double cr;
        switch (mode)
        {
            case "multiply": cr = cb * cs; break;
            case "screen": cr = cb + cs - cb * cs; break;
            case "overlay": cr = cb <= 0.5 ? 2.0 * cb * cs : 1.0 - 2.0 * (1.0 - cb) * (1.0 - cs); break;
            case "hardlight": cr = cs <= 0.5 ? 2.0 * cb * cs : 1.0 - 2.0 * (1.0 - cb) * (1.0 - cs); break;
            case "softlight":
                var e = cb <= 0.25 ? ((16.0 * cb - 12.0) * cb + 4.0) * cb : Math.Sqrt(cb);
                cr = cs <= 0.5 ? cb - (1.0 - 2.0 * cs) * cb * (1.0 - cb) : cb + (2.0 * cs - 1.0) * (e - cb);
                break;
            case "difference": cr = Math.Abs(cb - cs); break;
            case "exclusion": cr = cb + cs - 2.0 * cb * cs; break;
            case "average": cr = (cb + cs) * 0.5; break;
            case "negation": cr = 1.0 - Math.Abs(cb + cs - 1.0); break;
            default: cr = cs; break;
        }
        if (ar > 1e-12)
        {
            cr = (@as * cs + ab * (cb - @as * (cb + cs - cr))) / ar;
        }
        return ClampByte(Math.Round(Clamp01(cr) * 255.0, MidpointRounding.AwayFromZero));
    }

    // =========================================================================
    // Guard Expression Evaluator (when (...) / and / not / , / default())
    // =========================================================================

    private static bool EvaluateGuardExpression(
        string guardExpr,
        LessScope scope,
        WowSourceSpan span,
        EvalContext ctx,
        bool anyNonDefaultMatched)
    {
        // Comma is logical OR
        var orClauses = SplitTopLevelChar(guardExpr, ',');
        for (var i = 0; i < orClauses.Count; i++)
        {
            if (EvaluateGuardAndClause(orClauses[i].Trim(), scope, span, ctx, anyNonDefaultMatched))
            {
                return true;
            }
        }
        return false;
    }

    private static bool EvaluateGuardAndClause(
        string clause,
        LessScope scope,
        WowSourceSpan span,
        EvalContext ctx,
        bool anyNonDefaultMatched)
    {
        var andParts = SplitGuardKeyword(clause, "and");
        for (var i = 0; i < andParts.Count; i++)
        {
            if (!EvaluateGuardTerm(andParts[i].Trim(), scope, span, ctx, anyNonDefaultMatched))
            {
                return false;
            }
        }
        return andParts.Count > 0;
    }

    private static bool EvaluateGuardTerm(
        string term,
        LessScope scope,
        WowSourceSpan span,
        EvalContext ctx,
        bool anyNonDefaultMatched)
    {
        var t = term.Trim();
        if (t.Length == 0) return false;

        // Leading 'not'
        if (t.StartsWith("not", StringComparison.OrdinalIgnoreCase) &&
            t.Length > 3 &&
            (char.IsWhiteSpace(t[3]) || t[3] == '('))
        {
            return !EvaluateGuardTerm(t.Substring(3).Trim(), scope, span, ctx, anyNonDefaultMatched);
        }

        // Strip balanced outer parentheses
        while (t.Length >= 2 && t[0] == '(' && t[t.Length - 1] == ')')
        {
            var p = 0;
            if (WowUiLexer.TrySkipBalancedParens(t, ref p, t.Length) && p == t.Length)
            {
                t = t.Substring(1, t.Length - 2).Trim();
            }
            else
            {
                break;
            }
        }

        if (string.Equals(t, "default()", StringComparison.OrdinalIgnoreCase))
        {
            return !anyNonDefaultMatched;
        }

        // Check if inner contains top-level ',' or 'and' after unwrapping parens
        if (ContainsTopLevelChar(t, ','))
        {
            return EvaluateGuardExpression(t, scope, span, ctx, anyNonDefaultMatched);
        }
        var subAnd = SplitGuardKeyword(t, "and");
        if (subAnd.Count > 1)
        {
            for (var i = 0; i < subAnd.Count; i++)
            {
                if (!EvaluateGuardTerm(subAnd[i], scope, span, ctx, anyNonDefaultMatched)) return false;
            }
            return true;
        }

        // Binary comparison operator: >=, <=, !=, =<, =>, =, >, <
        if (TrySplitGuardComparison(t, out var lhsRaw, out var op, out var rhsRaw))
        {
            var lhs = EvaluateValueExpression(lhsRaw, string.Empty, scope, span, ctx);
            var rhs = EvaluateValueExpression(rhsRaw, string.Empty, scope, span, ctx);
            return CompareLessValues(lhs, op, rhs);
        }

        // Bare predicate / expression: truthy iff it evaluates to keyword 'true'
        var val = EvaluateValueExpression(t, string.Empty, scope, span, ctx);
        return string.Equals(val.ToCssString().Trim(), "true", StringComparison.OrdinalIgnoreCase);
    }

    private static List<string> SplitGuardKeyword(string text, string keyword)
    {
        var result = new List<string>();
        var paren = 0;
        var quote = '\0';
        var start = 0;
        var kwLen = keyword.Length;

        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];
            if (quote != '\0')
            {
                if (c == '\\' && i + 1 < text.Length) { i++; continue; }
                if (c == quote) quote = '\0';
                continue;
            }
            if (c == '"' || c == '\'') quote = c;
            else if (c == '(') paren++;
            else if (c == ')' && paren > 0) paren--;
            else if (paren == 0 &&
                     i + kwLen <= text.Length &&
                     string.Compare(text, i, keyword, 0, kwLen, StringComparison.OrdinalIgnoreCase) == 0)
            {
                var leftOk = i > 0 && (char.IsWhiteSpace(text[i - 1]) || text[i - 1] == ')');
                var rightOk = i + kwLen < text.Length && (char.IsWhiteSpace(text[i + kwLen]) || text[i + kwLen] == '(');
                if (leftOk && rightOk)
                {
                    result.Add(text.Substring(start, i - start));
                    start = i + kwLen;
                    i += kwLen - 1;
                }
            }
        }
        result.Add(text.Substring(start));
        return result;
    }

    private static bool TrySplitGuardComparison(string text, out string lhs, out string op, out string rhs)
    {
        lhs = op = rhs = string.Empty;
        var paren = 0;
        var quote = '\0';
        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];
            if (quote != '\0')
            {
                if (c == '\\' && i + 1 < text.Length) { i++; continue; }
                if (c == quote) quote = '\0';
                continue;
            }
            if (c == '"' || c == '\'') quote = c;
            else if (c == '(') paren++;
            else if (c == ')' && paren > 0) paren--;
            else if (paren == 0)
            {
                if ((c == '>' || c == '<' || c == '!') && i + 1 < text.Length && text[i + 1] == '=')
                {
                    lhs = text.Substring(0, i).Trim();
                    op = text.Substring(i, 2);
                    rhs = text.Substring(i + 2).Trim();
                    return lhs.Length > 0 && rhs.Length > 0;
                }
                if (c == '=' && i + 1 < text.Length && (text[i + 1] == '<' || text[i + 1] == '>'))
                {
                    lhs = text.Substring(0, i).Trim();
                    op = text[i + 1] == '<' ? "<=" : ">=";
                    rhs = text.Substring(i + 2).Trim();
                    return lhs.Length > 0 && rhs.Length > 0;
                }
                if (c == '=' || c == '>' || c == '<')
                {
                    lhs = text.Substring(0, i).Trim();
                    op = c.ToString();
                    rhs = text.Substring(i + 1).Trim();
                    return lhs.Length > 0 && rhs.Length > 0;
                }
            }
        }
        return false;
    }

    private static bool CompareLessValues(LessEvalValue lhs, string op, LessEvalValue rhs)
    {
        if (lhs.Kind == LessEvalKind.Dimension && rhs.Kind == LessEvalKind.Dimension)
        {
            var a = lhs.Number;
            var b = rhs.Number;
            if (lhs.Unit.Length > 0 && rhs.Unit.Length > 0 &&
                !string.Equals(lhs.Unit, rhs.Unit, StringComparison.OrdinalIgnoreCase) &&
                TryConvertUnit(b, rhs.Unit.ToLowerInvariant(), lhs.Unit.ToLowerInvariant(), out var bConv))
            {
                b = bConv;
            }
            return op switch
            {
                "=" => Math.Abs(a - b) < 1e-9,
                "!=" => Math.Abs(a - b) >= 1e-9,
                ">" => a > b,
                ">=" => a >= b - 1e-9,
                "<" => a < b,
                "<=" => a <= b + 1e-9,
                _ => false
            };
        }

        if (TryExtractStaticColor(lhs, out var r1, out var g1, out var b1, out var a1) &&
            TryExtractStaticColor(rhs, out var r2, out var g2, out var b2, out var a2))
        {
            var eq = r1 == r2 && g1 == g2 && b1 == b2 && a1 == a2;
            return op == "=" ? eq : (op == "!=" && !eq);
        }

        var ls = UnquoteForInterpolation(lhs.ToCssString()).Trim();
        var rs = UnquoteForInterpolation(rhs.ToCssString()).Trim();
        var cmp = string.Compare(ls, rs, StringComparison.OrdinalIgnoreCase);
        return op switch
        {
            "=" => cmp == 0,
            "!=" => cmp != 0,
            ">" => cmp > 0,
            ">=" => cmp >= 0,
            "<" => cmp < 0,
            "<=" => cmp <= 0,
            _ => false
        };
    }
}
