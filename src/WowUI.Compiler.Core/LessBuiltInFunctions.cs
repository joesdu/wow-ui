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
                    h = (((h + spinDeg) % 360.0) + 360.0) % 360.0;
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
                if (args.Count >= 1 && args.Count <= 4 && TryExtractStaticColor(args[0], out r, out g, out b, out _))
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
                    var lum = ((0.2126 * r) + (0.7152 * g) + (0.0722 * b)) / 255.0;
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

            case "if" when args.Count is >= 2 and <= 3:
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

            case "replace" when args.Count is >= 3 and <= 4:
                {
                    var srcRaw = args[0].ToCssString();
                    var quote = srcRaw.Length >= 2 && (srcRaw[0] == '"' || srcRaw[0] == '\'') && srcRaw[^1] == srcRaw[0]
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
                    var isStr = txt.Length >= 2 && ((txt[0] == '"' && txt[^1] == '"') || (txt[0] == '\'' && txt[^1] == '\''));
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
        if (trimmed.Length == 0) return [];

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
            if (c is '"' or '\'')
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
                    result.Add(trimmed[start..i]);
                    start = -1;
                }
            }
            else if (start < 0)
            {
                start = i;
            }
        }
        if (start >= 0) result.Add(trimmed[start..]);
        return result;
    }

    private static bool IsTruthyLessCondition(LessEvalValue val, LessScope scope, WowSourceSpan span, EvalContext ctx)
    {
        var txt = val.ToCssString().Trim();
        if (string.Equals(txt, "true", StringComparison.OrdinalIgnoreCase)) return true;
        if (string.Equals(txt, "false", StringComparison.OrdinalIgnoreCase) || txt.Length == 0) return false;
        // Support inline comparison expressions inside if(a > b, ...) / boolean(a = b)
        return (ContainsChar(txt, '=') || ContainsChar(txt, '<') || ContainsChar(txt, '>')) && EvaluateGuardExpression(txt, scope, span, ctx, anyNonDefaultMatched: false);
    }

    private static string ReplaceLightweightPattern(string input, string pattern, string replacement, bool ignoreCase, bool global)
    {
        if (string.IsNullOrEmpty(pattern)) return input;
        var cmp = ignoreCase ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;

        // Fast path for common ^prefix / suffix$ anchored literals and plain literals without dragging System.Text.RegularExpressions into Native AOT.
        var anchorStart = pattern[0] == '^';
        var anchorEnd = pattern[^1] == '$' && (pattern.Length < 2 || pattern[^2] != '\\');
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
                if (next is 'd' or 'w' or 's' or 'D' or 'W' or 'S' or 'b')
                {
                    isSimpleLiteral = false;
                    break;
                }
                litSb.Append(next);
                i++;
                continue;
            }
            if (c is '.' or '*' or '+' or '?' or '[' or '(' or '|' or '{')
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
                startSb.Append(ExpandSimpleReplacement(replacement, input[..lit.Length]));
                startSb.Append(input, lit.Length, input.Length - lit.Length);
                return startSb.ToString();
            }
            if (anchorEnd)
            {
                if (!input.EndsWith(lit, cmp)) return input;
                var endSb = new StringBuilder(input.Length);
                var tailStart = input.Length - lit.Length;
                endSb.Append(input, 0, tailStart);
                endSb.Append(ExpandSimpleReplacement(replacement, input[tailStart..]));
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

        // Linear-time memoized Thompson-NFA matcher supporting alternation (foo|bar), capturing/non-capturing groups,
        // character classes, quantifiers (*, +, ?, {m,n}, lazy *?/+?/??), anchors (^, $, \b), and $& / $1..$9 replacements
        // with strict O(|NFA| * |input|) worst-case complexity (immune to catastrophic backtracking).
        if (!LightweightRegexProgram.TryCompile(pattern, out var prog) || prog is null)
        {
            return input;
        }

        return prog.Replace(input, replacement, ignoreCase, global);
    }

    private static string ExpandSimpleReplacement(string replacement, string matched)
        => replacement.Contains("$&", StringComparison.Ordinal) ? replacement.Replace("$&", matched) : replacement;

    private sealed class LightweightRegexProgram
    {
        private const int MaxInstructions = 1024;
        private const int MaxQuantifierRepeat = 64;
        private const int MaxCaptureGroup = 9;

        private enum OpKind : byte
        {
            Accept = 0,
            Jump = 1,
            Split = 2,
            Save = 3,
            AssertStart = 4,
            AssertEnd = 5,
            AssertWordBoundary = 6,
            AssertNonWordBoundary = 7,
            MatchAtom = 8
        }

        private readonly struct Instruction(OpKind kind, int a, int b)
        {
            public readonly OpKind Kind = kind;
            public readonly int A = a;
            public readonly int B = b;
        }

        private enum AtomKind : byte
        {
            Literal = 0,
            AnyExceptNewline = 1,
            Digit = 2,
            NonDigit = 3,
            Word = 4,
            NonWord = 5,
            Whitespace = 6,
            NonWhitespace = 7,
            CharClass = 8
        }

        private readonly struct CharRange(char low, char high)
        {
            public readonly char Low = low;
            public readonly char High = high;
        }

        private sealed class CompiledAtom
        {
            public AtomKind Kind;
            public char Literal;
            public bool Negate;
            public bool ClassDigit;
            public bool ClassNonDigit;
            public bool ClassWord;
            public bool ClassNonWord;
            public bool ClassWhitespace;
            public bool ClassNonWhitespace;
            public CharRange[]? Ranges;
        }

        private abstract class AstNode;

        private sealed class EmptyAstNode : AstNode
        {
            public static readonly EmptyAstNode Instance = new();
        }

        private sealed class AnchorAstNode(OpKind anchorOp) : AstNode
        {
            public readonly OpKind AnchorOp = anchorOp;
        }

        private sealed class AtomAstNode(int atomIndex) : AstNode
        {
            public readonly int AtomIndex = atomIndex;
        }

        private sealed class SequenceAstNode(List<AstNode> items) : AstNode
        {
            public readonly List<AstNode> Items = items;
        }

        private sealed class AlternationAstNode(List<AstNode> branches) : AstNode
        {
            public readonly List<AstNode> Branches = branches;
        }

        private sealed class GroupAstNode(AstNode inner, int captureIndex) : AstNode
        {
            public readonly AstNode Inner = inner;
            public readonly int CaptureIndex = captureIndex;
        }

        private sealed class QuantifierAstNode(AstNode inner, int min, int max, bool greedy) : AstNode
        {
            public readonly AstNode Inner = inner;
            public readonly int Min = min;
            public readonly int Max = max; // -1 means unbounded
            public readonly bool Greedy = greedy;
        }

        private readonly Instruction[] _instructions;
        private readonly CompiledAtom[] _atoms;
        private readonly int _captureSlotCount;
        private readonly bool _startsWithStartAnchor;

        private LightweightRegexProgram(
            Instruction[] instructions,
            CompiledAtom[] atoms,
            int captureGroupCount,
            bool startsWithStartAnchor)
        {
            _instructions = instructions;
            _atoms = atoms;
            _captureSlotCount = (captureGroupCount + 1) * 2;
            _startsWithStartAnchor = startsWithStartAnchor;
        }

        public static bool TryCompile(string pattern, out LightweightRegexProgram? program)
        {
            program = null;
            var parser = new Parser(pattern);
            if (!parser.TryParseRoot(out var root) || root is null)
            {
                return false;
            }

            var compiler = new Compiler(parser.Atoms);
            var entry = compiler.EmitSave(0);
            if (!compiler.TryEmitNode(root))
            {
                return false;
            }
            compiler.EmitSave(1);
            compiler.Emit(OpKind.Accept, 0, 0);

            if (entry != 0 || compiler.Instructions.Count > MaxInstructions)
            {
                return false;
            }

            program = new LightweightRegexProgram(
                compiler.Instructions.ToArray(),
                parser.Atoms.ToArray(),
                parser.CaptureGroupCount,
                IsStrictStartAnchored(root));
            return true;
        }

        private static bool IsStrictStartAnchored(AstNode node)
        {
            if (node is AnchorAstNode anchor)
            {
                return anchor.AnchorOp == OpKind.AssertStart;
            }
            if (node is SequenceAstNode seq && seq.Items.Count > 0)
            {
                return IsStrictStartAnchored(seq.Items[0]);
            }
            if (node is GroupAstNode grp)
            {
                return IsStrictStartAnchored(grp.Inner);
            }
            if (node is AlternationAstNode alt && alt.Branches.Count > 0)
            {
                for (var i = 0; i < alt.Branches.Count; i++)
                {
                    if (!IsStrictStartAnchored(alt.Branches[i])) return false;
                }
                return true;
            }
            return false;
        }

        public string Replace(string input, string replacement, bool ignoreCase, bool global)
        {
            var instrCount = _instructions.Length;
            var stride = input.Length + 1;
            var memoLen = (long)instrCount * stride;
            if (memoLen <= 0 || memoLen > 4_194_304L)
            {
                return input;
            }

            var seenStamp = new int[(int)memoLen];
            var currentStamp = 1;
            var caps = new int[_captureSlotCount];
            var sbOut = new StringBuilder(input.Length);
            var idx = 0;
            var copiedThrough = 0;
            var replacedAny = false;

            while (idx <= input.Length)
            {
                if (_startsWithStartAnchor && idx > 0)
                {
                    break;
                }

                for (var c = 0; c < caps.Length; c++)
                {
                    caps[c] = -1;
                }

                if (Execute(0, idx, input, ignoreCase, caps, seenStamp, currentStamp, stride))
                {
                    var matchStart = caps[0];
                    var matchEnd = caps[1];
                    var matchLen = matchEnd - matchStart;

                    if (matchStart > copiedThrough)
                    {
                        sbOut.Append(input, copiedThrough, matchStart - copiedThrough);
                    }
                    ExpandReplacement(sbOut, replacement, input, caps);
                    replacedAny = true;

                    if (!global)
                    {
                        copiedThrough = matchEnd;
                        break;
                    }

                    if (matchLen > 0)
                    {
                        idx = matchEnd;
                        copiedThrough = matchEnd;
                    }
                    else
                    {
                        if (matchEnd < input.Length)
                        {
                            sbOut.Append(input[matchEnd]);
                            copiedThrough = matchEnd + 1;
                        }
                        else
                        {
                            copiedThrough = matchEnd;
                        }
                        idx = matchEnd + 1;
                    }

                    currentStamp++;
                    continue;
                }

                // Do NOT increment currentStamp on failure: any (pc, pos) proven unable to reach Accept
                // remains invalid for all subsequent start positions too, bounding the entire scan to O(|NFA| * |input|).
                idx++;
            }

            if (!replacedAny)
            {
                return input;
            }

            if (copiedThrough < input.Length)
            {
                sbOut.Append(input, copiedThrough, input.Length - copiedThrough);
            }
            return sbOut.ToString();
        }

        private bool Execute(
            int pc,
            int sPos,
            string input,
            bool ignoreCase,
            int[] caps,
            int[] seenStamp,
            int currentStamp,
            int stride)
        {
            while (true)
            {
                var memoIdx = (pc * stride) + sPos;
                if (seenStamp[memoIdx] == currentStamp)
                {
                    return false;
                }
                seenStamp[memoIdx] = currentStamp;

                var inst = _instructions[pc];
                switch (inst.Kind)
                {
                    case OpKind.Accept:
                        return true;

                    case OpKind.Jump:
                        pc = inst.A;
                        continue;

                    case OpKind.Split:
                        if (Execute(inst.A, sPos, input, ignoreCase, caps, seenStamp, currentStamp, stride))
                        {
                            return true;
                        }
                        pc = inst.B;
                        continue;

                    case OpKind.Save:
                    {
                        var slot = inst.A;
                        var prev = caps[slot];
                        caps[slot] = sPos;
                        if (Execute(inst.B, sPos, input, ignoreCase, caps, seenStamp, currentStamp, stride))
                        {
                            return true;
                        }
                        caps[slot] = prev;
                        return false;
                    }

                    case OpKind.AssertStart:
                        if (sPos != 0) return false;
                        pc = inst.A;
                        continue;

                    case OpKind.AssertEnd:
                        if (sPos != input.Length) return false;
                        pc = inst.A;
                        continue;

                    case OpKind.AssertWordBoundary:
                        if (IsWordCharAt(input, sPos - 1) == IsWordCharAt(input, sPos)) return false;
                        pc = inst.A;
                        continue;

                    case OpKind.AssertNonWordBoundary:
                        if (IsWordCharAt(input, sPos - 1) != IsWordCharAt(input, sPos)) return false;
                        pc = inst.A;
                        continue;

                    case OpKind.MatchAtom:
                        if (sPos >= input.Length || !MatchesAtom(_atoms[inst.A], input[sPos], ignoreCase))
                        {
                            return false;
                        }
                        sPos++;
                        pc = inst.B;
                        continue;

                    default:
                        return false;
                }
            }
        }

        private static bool IsWordCharAt(string s, int idx)
            => (uint)idx < (uint)s.Length && (char.IsLetterOrDigit(s[idx]) || s[idx] == '_');

        private static bool MatchesAtom(CompiledAtom atom, char ch, bool ignoreCase)
        {
            switch (atom.Kind)
            {
                case AtomKind.Literal:
                    return ignoreCase
                        ? char.ToUpperInvariant(ch) == char.ToUpperInvariant(atom.Literal)
                        : ch == atom.Literal;
                case AtomKind.AnyExceptNewline:
                    return ch != '\r' && ch != '\n';
                case AtomKind.Digit:
                    return char.IsDigit(ch);
                case AtomKind.NonDigit:
                    return !char.IsDigit(ch);
                case AtomKind.Word:
                    return char.IsLetterOrDigit(ch) || ch == '_';
                case AtomKind.NonWord:
                    return !(char.IsLetterOrDigit(ch) || ch == '_');
                case AtomKind.Whitespace:
                    return char.IsWhiteSpace(ch);
                case AtomKind.NonWhitespace:
                    return !char.IsWhiteSpace(ch);
                case AtomKind.CharClass:
                {
                    var matched = false;
                    if (atom.ClassDigit && char.IsDigit(ch)) matched = true;
                    else if (atom.ClassNonDigit && !char.IsDigit(ch)) matched = true;
                    else if (atom.ClassWord && (char.IsLetterOrDigit(ch) || ch == '_')) matched = true;
                    else if (atom.ClassNonWord && !(char.IsLetterOrDigit(ch) || ch == '_')) matched = true;
                    else if (atom.ClassWhitespace && char.IsWhiteSpace(ch)) matched = true;
                    else if (atom.ClassNonWhitespace && !char.IsWhiteSpace(ch)) matched = true;
                    else if (atom.Ranges is { } ranges)
                    {
                        var cmpCh = ignoreCase ? char.ToUpperInvariant(ch) : ch;
                        for (var i = 0; i < ranges.Length; i++)
                        {
                            var lo = ignoreCase ? char.ToUpperInvariant(ranges[i].Low) : ranges[i].Low;
                            var hi = ignoreCase ? char.ToUpperInvariant(ranges[i].High) : ranges[i].High;
                            if (cmpCh >= lo && cmpCh <= hi)
                            {
                                matched = true;
                                break;
                            }
                        }
                    }
                    return atom.Negate ? !matched : matched;
                }
                default:
                    return false;
            }
        }

        private static void ExpandReplacement(StringBuilder sb, string replacement, string input, int[] caps)
        {
            var i = 0;
            while (i < replacement.Length)
            {
                if (replacement[i] == '$' && i + 1 < replacement.Length)
                {
                    var next = replacement[i + 1];
                    if (next == '$')
                    {
                        sb.Append('$');
                        i += 2;
                        continue;
                    }
                    if (next == '&')
                    {
                        var s = caps[0];
                        var e = caps[1];
                        if (s >= 0 && e >= s) sb.Append(input, s, e - s);
                        i += 2;
                        continue;
                    }
                    if (next >= '1' && next <= '9')
                    {
                        var group = next - '0';
                        var slot = group * 2;
                        if (slot + 1 < caps.Length)
                        {
                            var s = caps[slot];
                            var e = caps[slot + 1];
                            if (s >= 0 && e >= s) sb.Append(input, s, e - s);
                        }
                        i += 2;
                        continue;
                    }
                }
                sb.Append(replacement[i++]);
            }
        }

        private sealed class Parser(string pattern)
        {
            private readonly string _pat = pattern;
            private int _pos;
            private int _depth;

            public List<CompiledAtom> Atoms { get; } = new();
            public int CaptureGroupCount { get; private set; }

            public bool TryParseRoot(out AstNode? node)
            {
                if (!TryParseAlternation(stopOnCloseParen: false, out node))
                {
                    return false;
                }
                return _pos == _pat.Length;
            }

            private bool TryParseAlternation(bool stopOnCloseParen, out AstNode? node)
            {
                node = null;
                if (_depth > 32) return false;

                List<AstNode>? branches = null;
                if (!TryParseSequence(stopOnCloseParen, out var first) || first is null)
                {
                    return false;
                }

                while (_pos < _pat.Length && _pat[_pos] == '|')
                {
                    _pos++;
                    branches ??= new List<AstNode>(4) { first };
                    if (!TryParseSequence(stopOnCloseParen, out var next) || next is null)
                    {
                        return false;
                    }
                    branches.Add(next);
                }

                node = branches is null ? first : new AlternationAstNode(branches);
                return true;
            }

            private bool TryParseSequence(bool stopOnCloseParen, out AstNode? node)
            {
                node = null;
                List<AstNode>? items = null;

                while (_pos < _pat.Length)
                {
                    var ch = _pat[_pos];
                    if (ch == '|' || (stopOnCloseParen && ch == ')'))
                    {
                        break;
                    }
                    if (!stopOnCloseParen && ch == ')')
                    {
                        return false;
                    }

                    if (!TryParseTerm(out var term) || term is null)
                    {
                        return false;
                    }

                    items ??= new List<AstNode>(4);
                    items.Add(term);
                }

                if (items is null || items.Count == 0)
                {
                    node = EmptyAstNode.Instance;
                }
                else if (items.Count == 1)
                {
                    node = items[0];
                }
                else
                {
                    node = new SequenceAstNode(items);
                }
                return true;
            }

            private bool TryParseTerm(out AstNode? node)
            {
                node = null;
                var ch = _pat[_pos];

                AstNode primary;
                var allowQuantifier = true;
                if (ch == '^')
                {
                    _pos++;
                    primary = new AnchorAstNode(OpKind.AssertStart);
                    allowQuantifier = false;
                }
                else if (ch == '$')
                {
                    _pos++;
                    primary = new AnchorAstNode(OpKind.AssertEnd);
                    allowQuantifier = false;
                }
                else if (ch == '.')
                {
                    _pos++;
                    primary = AddAtom(new CompiledAtom { Kind = AtomKind.AnyExceptNewline });
                }
                else if (ch == '(')
                {
                    _pos++;
                    _depth++;
                    var captureIdx = 0;
                    if (_pos + 1 < _pat.Length && _pat[_pos] == '?' && _pat[_pos + 1] == ':')
                    {
                        _pos += 2;
                    }
                    else if (CaptureGroupCount < MaxCaptureGroup)
                    {
                        captureIdx = ++CaptureGroupCount;
                    }

                    if (!TryParseAlternation(stopOnCloseParen: true, out var inner) || inner is null)
                    {
                        return false;
                    }
                    if (_pos >= _pat.Length || _pat[_pos] != ')')
                    {
                        return false;
                    }
                    _pos++;
                    _depth--;
                    primary = captureIdx > 0 ? new GroupAstNode(inner, captureIdx) : inner;
                }
                else if (ch == '[')
                {
                    if (!TryParseCharClass(out var ccAtom) || ccAtom is null)
                    {
                        return false;
                    }
                    primary = AddAtom(ccAtom);
                }
                else if (ch == '\\')
                {
                    _pos++;
                    if (_pos >= _pat.Length)
                    {
                        primary = AddAtom(new CompiledAtom { Kind = AtomKind.Literal, Literal = '\\' });
                    }
                    else
                    {
                        var esc = _pat[_pos++];
                        switch (esc)
                        {
                            case 'd': primary = AddAtom(new CompiledAtom { Kind = AtomKind.Digit }); break;
                            case 'D': primary = AddAtom(new CompiledAtom { Kind = AtomKind.NonDigit }); break;
                            case 'w': primary = AddAtom(new CompiledAtom { Kind = AtomKind.Word }); break;
                            case 'W': primary = AddAtom(new CompiledAtom { Kind = AtomKind.NonWord }); break;
                            case 's': primary = AddAtom(new CompiledAtom { Kind = AtomKind.Whitespace }); break;
                            case 'S': primary = AddAtom(new CompiledAtom { Kind = AtomKind.NonWhitespace }); break;
                            case 'b':
                                primary = new AnchorAstNode(OpKind.AssertWordBoundary);
                                allowQuantifier = false;
                                break;
                            case 'B':
                                primary = new AnchorAstNode(OpKind.AssertNonWordBoundary);
                                allowQuantifier = false;
                                break;
                            case 'n': primary = AddAtom(new CompiledAtom { Kind = AtomKind.Literal, Literal = '\n' }); break;
                            case 'r': primary = AddAtom(new CompiledAtom { Kind = AtomKind.Literal, Literal = '\r' }); break;
                            case 't': primary = AddAtom(new CompiledAtom { Kind = AtomKind.Literal, Literal = '\t' }); break;
                            default: primary = AddAtom(new CompiledAtom { Kind = AtomKind.Literal, Literal = esc }); break;
                        }
                    }
                }
                else if (ch is '*' or '+' or '?')
                {
                    return false;
                }
                else
                {
                    _pos++;
                    primary = AddAtom(new CompiledAtom { Kind = AtomKind.Literal, Literal = ch });
                }

                if (allowQuantifier && _pos < _pat.Length)
                {
                    var q = _pat[_pos];
                    if (q is '*' or '+' or '?')
                    {
                        _pos++;
                        var greedy = true;
                        if (_pos < _pat.Length && _pat[_pos] == '?')
                        {
                            greedy = false;
                            _pos++;
                        }
                        var min = q == '+' ? 1 : 0;
                        var max = q == '?' ? 1 : -1;
                        node = new QuantifierAstNode(primary, min, max, greedy);
                        return true;
                    }
                    if (q == '{' && TryParseBoundedQuantifier(out var qMin, out var qMax, out var qGreedy))
                    {
                        node = new QuantifierAstNode(primary, qMin, qMax, qGreedy);
                        return true;
                    }
                }

                node = primary;
                return true;
            }

            private bool TryParseBoundedQuantifier(out int min, out int max, out bool greedy)
            {
                min = 0;
                max = 0;
                greedy = true;
                var saved = _pos;
                _pos++; // '{'

                if (!TryReadDecimalInt(out min) || min > MaxQuantifierRepeat)
                {
                    _pos = saved;
                    return false;
                }

                if (_pos < _pat.Length && _pat[_pos] == '}')
                {
                    _pos++;
                    max = min;
                }
                else if (_pos < _pat.Length && _pat[_pos] == ',')
                {
                    _pos++;
                    if (_pos < _pat.Length && _pat[_pos] == '}')
                    {
                        _pos++;
                        max = -1;
                    }
                    else if (TryReadDecimalInt(out max) && max >= min && max <= MaxQuantifierRepeat && _pos < _pat.Length && _pat[_pos] == '}')
                    {
                        _pos++;
                    }
                    else
                    {
                        _pos = saved;
                        return false;
                    }
                }
                else
                {
                    _pos = saved;
                    return false;
                }

                if (_pos < _pat.Length && _pat[_pos] == '?')
                {
                    greedy = false;
                    _pos++;
                }
                return true;
            }

            private bool TryReadDecimalInt(out int value)
            {
                value = 0;
                var start = _pos;
                while (_pos < _pat.Length && _pat[_pos] >= '0' && _pat[_pos] <= '9')
                {
                    var digit = _pat[_pos++] - '0';
                    if (value > 10_000) return false;
                    value = (value * 10) + digit;
                }
                return _pos > start;
            }

            private bool TryParseCharClass(out CompiledAtom? atom)
            {
                atom = null;
                _pos++; // '['
                if (_pos >= _pat.Length) return false;

                var cc = new CompiledAtom { Kind = AtomKind.CharClass };
                if (_pat[_pos] == '^')
                {
                    cc.Negate = true;
                    _pos++;
                }

                var ranges = new List<CharRange>(4);
                var first = true;
                while (_pos < _pat.Length)
                {
                    if (_pat[_pos] == ']' && !first)
                    {
                        _pos++;
                        cc.Ranges = ranges.Count > 0 ? ranges.ToArray() : null;
                        atom = cc;
                        return true;
                    }
                    first = false;

                    if (!TryReadClassCharOrShorthand(cc, out var hasSingleChar, out var ch))
                    {
                        return false;
                    }

                    if (hasSingleChar && _pos + 1 < _pat.Length && _pat[_pos] == '-' && _pat[_pos + 1] != ']')
                    {
                        var dashSaved = _pos;
                        _pos++; // '-'
                        if (TryReadClassCharOrShorthand(cc, out var hasHigh, out var highCh) && hasHigh)
                        {
                            var lo = ch <= highCh ? ch : highCh;
                            var hi = ch <= highCh ? highCh : ch;
                            ranges.Add(new CharRange(lo, hi));
                            continue;
                        }
                        _pos = dashSaved;
                    }

                    if (hasSingleChar)
                    {
                        ranges.Add(new CharRange(ch, ch));
                    }
                }

                return false;
            }

            private bool TryReadClassCharOrShorthand(CompiledAtom cc, out bool hasSingleChar, out char ch)
            {
                hasSingleChar = false;
                ch = '\0';
                if (_pos >= _pat.Length) return false;

                var cur = _pat[_pos++];
                if (cur != '\\')
                {
                    hasSingleChar = true;
                    ch = cur;
                    return true;
                }

                if (_pos >= _pat.Length)
                {
                    hasSingleChar = true;
                    ch = '\\';
                    return true;
                }

                var esc = _pat[_pos++];
                switch (esc)
                {
                    case 'd': cc.ClassDigit = true; return true;
                    case 'D': cc.ClassNonDigit = true; return true;
                    case 'w': cc.ClassWord = true; return true;
                    case 'W': cc.ClassNonWord = true; return true;
                    case 's': cc.ClassWhitespace = true; return true;
                    case 'S': cc.ClassNonWhitespace = true; return true;
                    case 'n': hasSingleChar = true; ch = '\n'; return true;
                    case 'r': hasSingleChar = true; ch = '\r'; return true;
                    case 't': hasSingleChar = true; ch = '\t'; return true;
                    default: hasSingleChar = true; ch = esc; return true;
                }
            }

            private AtomAstNode AddAtom(CompiledAtom atom)
            {
                var idx = Atoms.Count;
                Atoms.Add(atom);
                return new AtomAstNode(idx);
            }
        }

        private sealed class Compiler(List<CompiledAtom> atoms)
        {
            private readonly List<CompiledAtom> _atoms = atoms;
            public List<Instruction> Instructions { get; } = new(32);

            public int Emit(OpKind kind, int a, int b)
            {
                var pc = Instructions.Count;
                Instructions.Add(new Instruction(kind, a, b));
                return pc;
            }

            public int EmitSave(int slot)
            {
                var pc = Instructions.Count;
                Instructions.Add(new Instruction(OpKind.Save, slot, pc + 1));
                return pc;
            }

            private void Patch(int pc, OpKind kind, int a, int b)
                => Instructions[pc] = new Instruction(kind, a, b);

            public bool TryEmitNode(AstNode node)
            {
                if (Instructions.Count > MaxInstructions)
                {
                    return false;
                }

                switch (node)
                {
                    case EmptyAstNode:
                        return true;

                    case AnchorAstNode anchor:
                    {
                        var pc = Instructions.Count;
                        Instructions.Add(new Instruction(anchor.AnchorOp, pc + 1, 0));
                        return true;
                    }

                    case AtomAstNode atom:
                    {
                        if ((uint)atom.AtomIndex >= (uint)_atoms.Count) return false;
                        var pc = Instructions.Count;
                        Instructions.Add(new Instruction(OpKind.MatchAtom, atom.AtomIndex, pc + 1));
                        return true;
                    }

                    case SequenceAstNode seq:
                        for (var i = 0; i < seq.Items.Count; i++)
                        {
                            if (!TryEmitNode(seq.Items[i])) return false;
                        }
                        return true;

                    case GroupAstNode grp:
                        EmitSave(grp.CaptureIndex * 2);
                        if (!TryEmitNode(grp.Inner)) return false;
                        EmitSave((grp.CaptureIndex * 2) + 1);
                        return true;

                    case AlternationAstNode alt:
                    {
                        var endJumps = new List<int>(alt.Branches.Count - 1);
                        for (var i = 0; i < alt.Branches.Count; i++)
                        {
                            if (i < alt.Branches.Count - 1)
                            {
                                var splitPc = Emit(OpKind.Split, 0, 0);
                                var branchStart = Instructions.Count;
                                if (!TryEmitNode(alt.Branches[i])) return false;
                                var jumpEndPc = Emit(OpKind.Jump, 0, 0);
                                endJumps.Add(jumpEndPc);
                                var nextBranch = Instructions.Count;
                                Patch(splitPc, OpKind.Split, branchStart, nextBranch);
                            }
                            else
                            {
                                if (!TryEmitNode(alt.Branches[i])) return false;
                            }
                        }

                        var afterAlt = Instructions.Count;
                        for (var i = 0; i < endJumps.Count; i++)
                        {
                            Patch(endJumps[i], OpKind.Jump, afterAlt, 0);
                        }
                        return true;
                    }

                    case QuantifierAstNode q:
                    {
                        for (var r = 0; r < q.Min; r++)
                        {
                            if (!TryEmitNode(q.Inner)) return false;
                        }

                        if (q.Max == q.Min)
                        {
                            return true;
                        }

                        if (q.Max < 0)
                        {
                            // Unbounded tail: 0 or more repetitions
                            var splitPc = Emit(OpKind.Split, 0, 0);
                            var bodyStart = Instructions.Count;
                            if (!TryEmitNode(q.Inner)) return false;
                            Emit(OpKind.Jump, splitPc, 0);
                            var afterLoop = Instructions.Count;
                            Patch(splitPc, OpKind.Split, q.Greedy ? bodyStart : afterLoop, q.Greedy ? afterLoop : bodyStart);
                            return true;
                        }

                        var optionalCount = q.Max - q.Min;
                        var exitSplits = new List<int>(optionalCount);
                        for (var r = 0; r < optionalCount; r++)
                        {
                            var splitPc = Emit(OpKind.Split, 0, 0);
                            var bodyStart = Instructions.Count;
                            if (!TryEmitNode(q.Inner)) return false;
                            exitSplits.Add(splitPc);
                            // Patch bodyStart now; exit target patched once after all optional copies
                            Patch(splitPc, OpKind.Split, bodyStart, -1);
                        }
                        var afterAll = Instructions.Count;
                        for (var r = 0; r < exitSplits.Count; r++)
                        {
                            var sp = exitSplits[r];
                            var bodyStart = Instructions[sp].A;
                            Patch(sp, OpKind.Split, q.Greedy ? bodyStart : afterAll, q.Greedy ? afterAll : bodyStart);
                        }
                        return true;
                    }

                    default:
                        return false;
                }
            }
        }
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
        return (0.2126 * rl) + (0.7152 * gl) + (0.0722 * bl);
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
        if (Math.Abs(max - rf) < 1e-12) h = (((gf - bf) / d) + (gf < bf ? 6.0 : 0.0)) * 60.0;
        else if (Math.Abs(max - gf) < 1e-12) h = (((bf - rf) / d) + 2.0) * 60.0;
        else h = (((rf - gf) / d) + 4.0) * 60.0;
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
        var q = l < 0.5 ? l * (1.0 + s) : l + s - (l * s);
        var p = (2.0 * l) - q;
        var hk = h / 360.0;
        r = ClampByte(Math.Round(HueToChannel(p, q, hk + (1.0 / 3.0)) * 255.0, MidpointRounding.AwayFromZero));
        g = ClampByte(Math.Round(HueToChannel(p, q, hk) * 255.0, MidpointRounding.AwayFromZero));
        b = ClampByte(Math.Round(HueToChannel(p, q, hk - (1.0 / 3.0)) * 255.0, MidpointRounding.AwayFromZero));
    }

    private static double HueToChannel(double p, double q, double t)
    {
        if (t < 0.0) t += 1.0;
        if (t > 1.0) t -= 1.0;
        if (t < 1.0 / 6.0) return p + ((q - p) * 6.0 * t);
        if (t < 0.5) return q;
        if (t < 2.0 / 3.0) return p + ((q - p) * ((2.0 / 3.0) - t) * 6.0);
        return p;
    }

    private static void HsvToRgb(double h, double s, double v, out byte r, out byte g, out byte b)
    {
        h = ((h % 360.0) + 360.0) % 360.0;
        var c = v * s;
        var x = c * (1.0 - Math.Abs(((h / 60.0) % 2.0) - 1.0));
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
        var ar = @as + (ab * (1.0 - @as));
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
            case "screen": cr = cb + cs - (cb * cs); break;
            case "overlay": cr = cb <= 0.5 ? 2.0 * cb * cs : 1.0 - (2.0 * (1.0 - cb) * (1.0 - cs)); break;
            case "hardlight": cr = cs <= 0.5 ? 2.0 * cb * cs : 1.0 - (2.0 * (1.0 - cb) * (1.0 - cs)); break;
            case "softlight":
                var e = cb <= 0.25 ? ((((16.0 * cb) - 12.0) * cb) + 4.0) * cb : Math.Sqrt(cb);
                cr = cs <= 0.5 ? cb - ((1.0 - (2.0 * cs)) * cb * (1.0 - cb)) : cb + (((2.0 * cs) - 1.0) * (e - cb));
                break;
            case "difference": cr = Math.Abs(cb - cs); break;
            case "exclusion": cr = cb + cs - (2.0 * cb * cs); break;
            case "average": cr = (cb + cs) * 0.5; break;
            case "negation": cr = 1.0 - Math.Abs(cb + cs - 1.0); break;
            default: cr = cs; break;
        }
        if (ar > 1e-12)
        {
            cr = ((@as * cs) + (ab * (cb - (@as * (cb + cs - cr))))) / ar;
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
            return !EvaluateGuardTerm(t[3..].Trim(), scope, span, ctx, anyNonDefaultMatched);
        }

        // Strip balanced outer parentheses
        while (t.Length >= 2 && t[0] == '(' && t[^1] == ')')
        {
            var p = 0;
            if (WowUiLexer.TrySkipBalancedParens(t, ref p, t.Length) && p == t.Length)
            {
                t = t[1..^1].Trim();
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
            if (c is '"' or '\'') quote = c;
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
                    result.Add(text[start..i]);
                    start = i + kwLen;
                    i += kwLen - 1;
                }
            }
        }
        result.Add(text[start..]);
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
            if (c is '"' or '\'') quote = c;
            else if (c == '(') paren++;
            else if (c == ')' && paren > 0) paren--;
            else if (paren == 0)
            {
                if ((c == '>' || c == '<' || c == '!') && i + 1 < text.Length && text[i + 1] == '=')
                {
                    lhs = text[..i].Trim();
                    op = text.Substring(i, 2);
                    rhs = text[(i + 2)..].Trim();
                    return lhs.Length > 0 && rhs.Length > 0;
                }
                if (c == '=' && i + 1 < text.Length && (text[i + 1] == '<' || text[i + 1] == '>'))
                {
                    lhs = text[..i].Trim();
                    op = text[i + 1] == '<' ? "<=" : ">=";
                    rhs = text[(i + 2)..].Trim();
                    return lhs.Length > 0 && rhs.Length > 0;
                }
                if (c is '=' or '>' or '<')
                {
                    lhs = text[..i].Trim();
                    op = c.ToString();
                    rhs = text[(i + 1)..].Trim();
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
