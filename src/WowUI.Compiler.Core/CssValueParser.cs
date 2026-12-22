using System;
using System.Collections.Generic;
using System.Globalization;

namespace WowUI.Compiler.Core;

/// <summary>
/// Unit kind for compile-time parsed CSS lengths in <c>WowUI.Compiler.Core</c>.
/// </summary>
public enum ParsedCssLengthKind : byte
{
    Px = 0,
    Percent = 1,
    Em = 2,
    Rem = 3,
    Auto = 4,
    Calc = 5,
    Vw = 6,
    Vh = 7,
    Vmin = 8,
    Vmax = 9,
    MathFunc = 10
}

/// <summary>
/// Compile-time parsed CSS length value (netstandard2.0 compatible).
/// </summary>
public readonly struct ParsedCssLength
{
    public ParsedCssLengthKind Kind { get; }
    public float Px { get; }
    public float Percent { get; }
    public float Em { get; }
    public float Rem { get; }
    public string? RawMathExpr { get; }

    public ParsedCssLength(ParsedCssLengthKind kind, float px, float percent, float em, float rem, string? rawMathExpr = null)
    {
        Kind = kind;
        Px = px;
        Percent = percent;
        Em = em;
        Rem = rem;
        RawMathExpr = rawMathExpr;
    }

    public static ParsedCssLength FromPx(float v) => new(ParsedCssLengthKind.Px, v, 0f, 0f, 0f);
    public static ParsedCssLength FromPercent(float v) => new(ParsedCssLengthKind.Percent, 0f, v, 0f, 0f);
    public static ParsedCssLength FromEm(float v) => new(ParsedCssLengthKind.Em, 0f, 0f, v, 0f);
    public static ParsedCssLength FromRem(float v) => new(ParsedCssLengthKind.Rem, 0f, 0f, 0f, v);
    public static ParsedCssLength FromVw(float v) => new(ParsedCssLengthKind.Vw, v, 0f, 0f, 0f);
    public static ParsedCssLength FromVh(float v) => new(ParsedCssLengthKind.Vh, v, 0f, 0f, 0f);
    public static ParsedCssLength FromVmin(float v) => new(ParsedCssLengthKind.Vmin, v, 0f, 0f, 0f);
    public static ParsedCssLength FromVmax(float v) => new(ParsedCssLengthKind.Vmax, v, 0f, 0f, 0f);
    public static ParsedCssLength Auto => new(ParsedCssLengthKind.Auto, 0f, 0f, 0f, 0f);
    public static ParsedCssLength FromCalc(float px, float percent, float em, float rem) => new(ParsedCssLengthKind.Calc, px, percent, em, rem);
    public static ParsedCssLength FromMathFunc(string rawExpr) => new(ParsedCssLengthKind.MathFunc, 0f, 0f, 0f, 0f, rawExpr);
}

/// <summary>
/// Compile-time CSS value and color parser shared by <c>WowUiCodeEmitter</c> and <c>WowUI.LanguageServer</c>.
/// Supports <c>px</c>, <c>%</c>, <c>em</c>, <c>rem</c>, <c>auto</c>, linear <c>calc()</c>,
/// <c>#RGB</c>/<c>#RGBA</c>/<c>#RRGGBB</c>/<c>#RRGGBBAA</c>, <c>rgb()</c>/<c>rgba()</c>, <c>hsl()</c>/<c>hsla()</c>,
/// and standard CSS named colors (netstandard2.0 compatible).
/// </summary>
public static class CssValueParser
{
    public static bool TryParseLength(string? input, out ParsedCssLength length)
    {
        length = default;
        if (string.IsNullOrWhiteSpace(input)) return false;

        var s = input!.Trim();
        if (string.Equals(s, "auto", StringComparison.OrdinalIgnoreCase))
        {
            length = ParsedCssLength.Auto;
            return true;
        }

        if (s.Length >= 5 && s[s.Length - 1] == ')' &&
            (s.StartsWith("calc(", StringComparison.OrdinalIgnoreCase) ||
             s.StartsWith("min(", StringComparison.OrdinalIgnoreCase) ||
             s.StartsWith("max(", StringComparison.OrdinalIgnoreCase) ||
             s.StartsWith("clamp(", StringComparison.OrdinalIgnoreCase)))
        {
            if (s.StartsWith("calc(", StringComparison.OrdinalIgnoreCase))
            {
                var inner = s.Substring(5, s.Length - 6);
                var pos = 0;
                if (TryParseCalcExpr(inner, ref pos, out var calcVal))
                {
                    SkipWs(inner, ref pos);
                    if (pos == inner.Length)
                    {
                        if (calcVal.IsScalar)
                        {
                            if (calcVal.Scalar != 0f) return false;
                            length = ParsedCssLength.FromCalc(0f, 0f, 0f, 0f);
                            return true;
                        }
                        if (IsFinite(calcVal.Px) && IsFinite(calcVal.Percent) && IsFinite(calcVal.Em) && IsFinite(calcVal.Rem))
                        {
                            length = ParsedCssLength.FromCalc(calcVal.Px, calcVal.Percent, calcVal.Em, calcVal.Rem);
                            return true;
                        }
                    }
                }
            }

            var mPos = 0;
            if (ValidateMathExpr(s, ref mPos, out var isScalar, depth: 0) && !isScalar)
            {
                SkipWs(s, ref mPos);
                if (mPos == s.Length)
                {
                    length = ParsedCssLength.FromMathFunc(s);
                    return true;
                }
            }
            return false;
        }

        var idx = 0;
        if (!TryReadNumber(s, ref idx, out var num))
        {
            return false;
        }

        var unit = s.Substring(idx);
        if (unit.Length == 0)
        {
            if (num == 0f)
            {
                length = ParsedCssLength.FromPx(0f);
                return true;
            }
            return false;
        }

        if (string.Equals(unit, "px", StringComparison.OrdinalIgnoreCase)) { length = ParsedCssLength.FromPx(num); return true; }
        if (string.Equals(unit, "%", StringComparison.Ordinal)) { length = ParsedCssLength.FromPercent(num); return true; }
        if (string.Equals(unit, "em", StringComparison.OrdinalIgnoreCase)) { length = ParsedCssLength.FromEm(num); return true; }
        if (string.Equals(unit, "rem", StringComparison.OrdinalIgnoreCase)) { length = ParsedCssLength.FromRem(num); return true; }
        if (string.Equals(unit, "vw", StringComparison.OrdinalIgnoreCase)) { length = ParsedCssLength.FromVw(num); return true; }
        if (string.Equals(unit, "vh", StringComparison.OrdinalIgnoreCase)) { length = ParsedCssLength.FromVh(num); return true; }
        if (string.Equals(unit, "vmin", StringComparison.OrdinalIgnoreCase)) { length = ParsedCssLength.FromVmin(num); return true; }
        if (string.Equals(unit, "vmax", StringComparison.OrdinalIgnoreCase)) { length = ParsedCssLength.FromVmax(num); return true; }

        return false;
    }

    private static bool ValidateMathExpr(string s, ref int pos, out bool isScalar, int depth)
    {
        isScalar = false;
        if (depth > 32) return false;
        if (!ValidateMathTerm(s, ref pos, out isScalar, depth)) return false;

        while (true)
        {
            var beforeWs = pos;
            var hadWs = SkipWs(s, ref pos);
            if (pos >= s.Length) break;
            var op = s[pos];
            if (op != '+' && op != '-') { pos = beforeWs; break; }
            if (!hadWs || pos + 1 >= s.Length || !char.IsWhiteSpace(s[pos + 1])) return false;
            pos++;
            SkipWs(s, ref pos);
            if (!ValidateMathTerm(s, ref pos, out var rhsScalar, depth)) return false;
            if (isScalar != rhsScalar) return false;
        }
        return true;
    }

    private static bool ValidateMathTerm(string s, ref int pos, out bool isScalar, int depth)
    {
        isScalar = false;
        if (!ValidateMathFactor(s, ref pos, out isScalar, depth)) return false;

        while (true)
        {
            var saved = pos;
            SkipWs(s, ref pos);
            if (pos >= s.Length) { pos = saved; break; }
            var op = s[pos];
            if (op != '*' && op != '/') { pos = saved; break; }
            pos++;
            SkipWs(s, ref pos);
            var rhsStart = pos;
            if (!ValidateMathFactor(s, ref pos, out var rhsScalar, depth)) return false;
            if (op == '*')
            {
                if (!isScalar && !rhsScalar) return false;
                isScalar = isScalar && rhsScalar;
            }
            else
            {
                if (!rhsScalar) return false;
                var rhsText = s.Substring(rhsStart, pos - rhsStart).Trim();
                if (TryParseNumber(rhsText, out var denom) && denom == 0f) return false;
            }
        }
        return true;
    }

    private static bool ValidateMathFactor(string s, ref int pos, out bool isScalar, int depth)
    {
        isScalar = false;
        if (depth > 32) return false;
        SkipWs(s, ref pos);
        if (pos >= s.Length) return false;

        if ((s[pos] == '+' || s[pos] == '-') && pos + 1 < s.Length && (s[pos + 1] == '(' || char.IsLetter(s[pos + 1])))
        {
            pos++;
        }

        if (pos < s.Length && s[pos] == '(')
        {
            pos++;
            if (!ValidateMathExpr(s, ref pos, out isScalar, depth + 1)) return false;
            SkipWs(s, ref pos);
            if (pos >= s.Length || s[pos] != ')') return false;
            pos++;
            return true;
        }

        if (StartsWithOrdinalIgnoreCase(s, pos, "calc("))
        {
            pos += 5;
            if (!ValidateMathExpr(s, ref pos, out isScalar, depth + 1)) return false;
            SkipWs(s, ref pos);
            if (pos >= s.Length || s[pos] != ')') return false;
            pos++;
            return true;
        }

        if (StartsWithOrdinalIgnoreCase(s, pos, "min(") || StartsWithOrdinalIgnoreCase(s, pos, "max("))
        {
            pos += 4;
            return ValidateMathArgList(s, ref pos, minArgs: 1, maxArgs: 64, depth + 1);
        }

        if (StartsWithOrdinalIgnoreCase(s, pos, "clamp("))
        {
            pos += 6;
            return ValidateMathArgList(s, ref pos, minArgs: 3, maxArgs: 3, depth + 1);
        }

        if (!TryReadNumber(s, ref pos, out var num)) return false;
        var unitStart = pos;
        if (pos < s.Length && s[pos] == '%') pos++;
        else while (pos < s.Length && char.IsLetter(s[pos])) pos++;
        var u = s.Substring(unitStart, pos - unitStart);
        if (u.Length == 0)
        {
            isScalar = true;
            return true;
        }
        if (string.Equals(u, "px", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(u, "%", StringComparison.Ordinal) ||
            string.Equals(u, "em", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(u, "rem", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(u, "vw", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(u, "vh", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(u, "vmin", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(u, "vmax", StringComparison.OrdinalIgnoreCase))
        {
            isScalar = false;
            return IsFinite(num);
        }
        return false;
    }

    private static bool ValidateMathArgList(string s, ref int pos, int minArgs, int maxArgs, int depth)
    {
        var count = 0;
        while (true)
        {
            SkipWs(s, ref pos);
            var argStart = pos;
            if (!ValidateMathExpr(s, ref pos, out var argScalar, depth)) return false;
            if (argScalar)
            {
                var rawArg = s.Substring(argStart, pos - argStart).Trim();
                if (!TryParseNumber(rawArg, out var z) || z != 0f) return false;
            }
            count++;
            SkipWs(s, ref pos);
            if (pos >= s.Length) return false;
            if (s[pos] == ')') { pos++; return count >= minArgs && count <= maxArgs; }
            if (s[pos] == ',') { pos++; continue; }
            return false;
        }
    }

    private static bool StartsWithOrdinalIgnoreCase(string s, int pos, string literal)
        => pos + literal.Length <= s.Length && string.Compare(s, pos, literal, 0, literal.Length, StringComparison.OrdinalIgnoreCase) == 0;

    /// <summary>Splits a CSS box shorthand (1..4 whitespace-separated values, keeping <c>calc(...)</c> intact).</summary>
    public static bool TrySplitLengthTokens(string? input, out List<ParsedCssLength> tokens)
    {
        tokens = new List<ParsedCssLength>(4);
        if (string.IsNullOrWhiteSpace(input)) return false;

        var s = input!.Trim();
        var pos = 0;
        while (pos < s.Length)
        {
            SkipWs(s, ref pos);
            if (pos >= s.Length) break;
            if (tokens.Count == 4) return false;

            var start = pos;
            var parenDepth = 0;
            while (pos < s.Length)
            {
                var c = s[pos];
                if (c == '(') parenDepth++;
                else if (c == ')')
                {
                    if (parenDepth == 0) return false;
                    parenDepth--;
                }
                else if (parenDepth == 0 && char.IsWhiteSpace(c))
                {
                    break;
                }
                pos++;
            }

            if (parenDepth != 0) return false;
            var part = s.Substring(start, pos - start);
            if (!TryParseLength(part, out var parsed))
            {
                return false;
            }
            tokens.Add(parsed);
        }

        return tokens.Count >= 1 && tokens.Count <= 4;
    }

    public static bool TryParseColor(string? input, out byte r, out byte g, out byte b, out byte a)
    {
        r = g = b = a = 0;
        if (string.IsNullOrWhiteSpace(input)) return false;

        var s = input!.Trim();
        if (s[0] == '#')
        {
            return TryParseHex(s, out r, out g, out b, out a);
        }

        var parenIdx = s.IndexOf('(');
        if (parenIdx > 0)
        {
            if (s[s.Length - 1] != ')') return false;
            var fn = s.Substring(0, parenIdx).Trim();
            var args = s.Substring(parenIdx + 1, s.Length - parenIdx - 2).Trim();

            if (string.Equals(fn, "rgb", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(fn, "rgba", StringComparison.OrdinalIgnoreCase))
            {
                return TryParseRgbFunction(args, out r, out g, out b, out a);
            }

            if (string.Equals(fn, "hsl", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(fn, "hsla", StringComparison.OrdinalIgnoreCase))
            {
                return TryParseHslFunction(args, out r, out g, out b, out a);
            }

            return false;
        }

        return TryParseNamed(s, out r, out g, out b, out a);
    }

    private readonly struct CalcValue
    {
        public readonly bool IsScalar;
        public readonly float Scalar;
        public readonly float Px;
        public readonly float Percent;
        public readonly float Em;
        public readonly float Rem;

        private CalcValue(bool isScalar, float scalar, float px, float percent, float em, float rem)
        {
            IsScalar = isScalar;
            Scalar = scalar;
            Px = px;
            Percent = percent;
            Em = em;
            Rem = rem;
        }

        public static CalcValue FromScalar(float v) => new(true, v, 0f, 0f, 0f, 0f);
        public static CalcValue FromLength(float px, float percent, float em, float rem) => new(false, 0f, px, percent, em, rem);

        public CalcValue Negate() => IsScalar
            ? FromScalar(-Scalar)
            : FromLength(-Px, -Percent, -Em, -Rem);

        public CalcValue Scale(float factor) => IsScalar
            ? FromScalar(Scalar * factor)
            : FromLength(Px * factor, Percent * factor, Em * factor, Rem * factor);
    }

    private static bool TryParseCalcExpr(string s, ref int pos, out CalcValue value)
    {
        if (!TryParseCalcTerm(s, ref pos, out value))
        {
            return false;
        }

        while (true)
        {
            var beforeWs = pos;
            var hadLeadingWs = SkipWs(s, ref pos);
            if (pos >= s.Length) break;

            var op = s[pos];
            if (op != '+' && op != '-')
            {
                pos = beforeWs;
                break;
            }

            if (!hadLeadingWs || pos + 1 >= s.Length || !char.IsWhiteSpace(s[pos + 1]))
            {
                return false;
            }

            pos++;
            SkipWs(s, ref pos);

            if (!TryParseCalcTerm(s, ref pos, out var rhs))
            {
                return false;
            }

            if (value.IsScalar != rhs.IsScalar)
            {
                return false;
            }

            if (value.IsScalar)
            {
                value = CalcValue.FromScalar(op == '+' ? value.Scalar + rhs.Scalar : value.Scalar - rhs.Scalar);
            }
            else
            {
                value = op == '+'
                    ? CalcValue.FromLength(value.Px + rhs.Px, value.Percent + rhs.Percent, value.Em + rhs.Em, value.Rem + rhs.Rem)
                    : CalcValue.FromLength(value.Px - rhs.Px, value.Percent - rhs.Percent, value.Em - rhs.Em, value.Rem - rhs.Rem);
            }
        }

        return true;
    }

    private static bool TryParseCalcTerm(string s, ref int pos, out CalcValue value)
    {
        if (!TryParseCalcFactor(s, ref pos, out value))
        {
            return false;
        }

        while (true)
        {
            var saved = pos;
            SkipWs(s, ref pos);
            if (pos >= s.Length)
            {
                pos = saved;
                break;
            }

            var op = s[pos];
            if (op != '*' && op != '/')
            {
                pos = saved;
                break;
            }

            pos++;
            SkipWs(s, ref pos);

            if (!TryParseCalcFactor(s, ref pos, out var rhs))
            {
                return false;
            }

            if (op == '*')
            {
                if (value.IsScalar && rhs.IsScalar)
                {
                    value = CalcValue.FromScalar(value.Scalar * rhs.Scalar);
                }
                else if (value.IsScalar)
                {
                    value = rhs.Scale(value.Scalar);
                }
                else if (rhs.IsScalar)
                {
                    value = value.Scale(rhs.Scalar);
                }
                else
                {
                    return false;
                }
            }
            else
            {
                if (!rhs.IsScalar || rhs.Scalar == 0f || !IsFinite(rhs.Scalar))
                {
                    return false;
                }
                value = value.Scale(1f / rhs.Scalar);
            }
        }

        return true;
    }

    private static bool TryParseCalcFactor(string s, ref int pos, out CalcValue value)
    {
        value = default;
        SkipWs(s, ref pos);
        if (pos >= s.Length) return false;

        var sign = 1f;
        if ((s[pos] == '+' || s[pos] == '-') &&
            pos + 1 < s.Length &&
            (s[pos + 1] == '(' || s[pos + 1] == 'c' || s[pos + 1] == 'C'))
        {
            if (s[pos] == '-') sign = -1f;
            pos++;
        }

        if (pos < s.Length && s[pos] == '(')
        {
            pos++;
            if (!TryParseCalcExpr(s, ref pos, out value)) return false;
            SkipWs(s, ref pos);
            if (pos >= s.Length || s[pos] != ')') return false;
            pos++;
            if (sign < 0f) value = value.Negate();
            return true;
        }

        if (pos + 5 <= s.Length &&
            string.Compare(s, pos, "calc(", 0, 5, StringComparison.OrdinalIgnoreCase) == 0)
        {
            pos += 5;
            if (!TryParseCalcExpr(s, ref pos, out value)) return false;
            SkipWs(s, ref pos);
            if (pos >= s.Length || s[pos] != ')') return false;
            pos++;
            if (sign < 0f) value = value.Negate();
            return true;
        }

        if (!TryReadNumber(s, ref pos, out var num))
        {
            return false;
        }

        var unitStart = pos;
        if (pos < s.Length && s[pos] == '%')
        {
            pos++;
            value = CalcValue.FromLength(0f, num, 0f, 0f);
            return true;
        }

        while (pos < s.Length && char.IsLetter(s[pos]))
        {
            pos++;
        }

        if (pos == unitStart)
        {
            value = CalcValue.FromScalar(num);
            return true;
        }

        var unit = s.Substring(unitStart, pos - unitStart);
        if (string.Equals(unit, "px", StringComparison.OrdinalIgnoreCase))
        {
            value = CalcValue.FromLength(num, 0f, 0f, 0f);
            return true;
        }
        if (string.Equals(unit, "em", StringComparison.OrdinalIgnoreCase))
        {
            value = CalcValue.FromLength(0f, 0f, num, 0f);
            return true;
        }
        if (string.Equals(unit, "rem", StringComparison.OrdinalIgnoreCase))
        {
            value = CalcValue.FromLength(0f, 0f, 0f, num);
            return true;
        }

        return false;
    }

    private static bool TryParseHex(string s, out byte r, out byte g, out byte b, out byte a)
    {
        r = g = b = 0;
        a = 255;
        var start = s[0] == '#' ? 1 : 0;
        var len = s.Length - start;

        if (len == 3 || len == 4)
        {
            if (!TryHexNibble(s[start], out var rn) ||
                !TryHexNibble(s[start + 1], out var gn) ||
                !TryHexNibble(s[start + 2], out var bn))
            {
                return false;
            }
            if (len == 4)
            {
                if (!TryHexNibble(s[start + 3], out var an)) return false;
                a = (byte)((an << 4) | an);
            }
            r = (byte)((rn << 4) | rn);
            g = (byte)((gn << 4) | gn);
            b = (byte)((bn << 4) | bn);
            return true;
        }

        if (len == 6 || len == 8)
        {
            if (!TryHexByte(s[start], s[start + 1], out r) ||
                !TryHexByte(s[start + 2], s[start + 3], out g) ||
                !TryHexByte(s[start + 4], s[start + 5], out b))
            {
                return false;
            }
            if (len == 8 && !TryHexByte(s[start + 6], s[start + 7], out a))
            {
                return false;
            }
            return true;
        }

        return false;
    }

    private static bool TryParseRgbFunction(string args, out byte r, out byte g, out byte b, out byte a)
    {
        r = g = b = 0;
        a = 255;
        if (args.Length == 0) return false;

        var pos = 0;
        if (!TryReadRgbChannel(args, ref pos, out r)) return false;
        if (!ConsumeDelimiter(args, ref pos, out var usedComma)) return false;
        if (!TryReadRgbChannel(args, ref pos, out g)) return false;
        if (!ConsumeExactSeparator(args, ref pos, usedComma)) return false;
        if (!TryReadRgbChannel(args, ref pos, out b)) return false;

        SkipWs(args, ref pos);
        if (pos < args.Length)
        {
            if (usedComma)
            {
                if (args[pos] != ',') return false;
                pos++;
            }
            else
            {
                if (args[pos] != '/') return false;
                pos++;
            }

            SkipWs(args, ref pos);
            if (!TryReadAlphaFloat(args, ref pos, out var af)) return false;
            SkipWs(args, ref pos);
            if (pos != args.Length) return false;
            a = RoundToByte(af * 255.0);
        }

        return true;
    }

    private static bool TryParseHslFunction(string args, out byte r, out byte g, out byte b, out byte a)
    {
        r = g = b = 0;
        a = 255;
        if (args.Length == 0) return false;

        var pos = 0;
        if (!TryReadHueAngleDegrees(args, ref pos, out var h)) return false;
        if (!ConsumeDelimiter(args, ref pos, out var usedComma)) return false;
        if (!TryReadPercentage(args, ref pos, out var sat)) return false;
        if (!ConsumeExactSeparator(args, ref pos, usedComma)) return false;
        if (!TryReadPercentage(args, ref pos, out var light)) return false;

        var alpha = 1.0;
        SkipWs(args, ref pos);
        if (pos < args.Length)
        {
            if (usedComma)
            {
                if (args[pos] != ',') return false;
                pos++;
            }
            else
            {
                if (args[pos] != '/') return false;
                pos++;
            }

            SkipWs(args, ref pos);
            if (!TryReadAlphaFloat(args, ref pos, out var af)) return false;
            SkipWs(args, ref pos);
            if (pos != args.Length) return false;
            alpha = af;
        }

        HslToRgba(h, sat, light, alpha, out r, out g, out b, out a);
        return true;
    }

    private static void HslToRgba(
        double hueDegrees,
        double saturationPercent,
        double lightnessPercent,
        double alpha,
        out byte r,
        out byte g,
        out byte b,
        out byte a)
    {
        var h = hueDegrees % 360.0;
        if (h < 0.0) h += 360.0;

        var s = ClampDouble(saturationPercent, 0.0, 100.0) * 0.01;
        var l = ClampDouble(lightnessPercent, 0.0, 100.0) * 0.01;
        var clAlpha = ClampDouble(alpha, 0.0, 1.0);

        var c = (1.0 - Math.Abs(2.0 * l - 1.0)) * s;
        var x = c * (1.0 - Math.Abs((h / 60.0) % 2.0 - 1.0));
        var m = l - c * 0.5;

        double r1, g1, b1;
        if (h < 60.0) { r1 = c; g1 = x; b1 = 0.0; }
        else if (h < 120.0) { r1 = x; g1 = c; b1 = 0.0; }
        else if (h < 180.0) { r1 = 0.0; g1 = c; b1 = x; }
        else if (h < 240.0) { r1 = 0.0; g1 = x; b1 = c; }
        else if (h < 300.0) { r1 = x; g1 = 0.0; b1 = c; }
        else { r1 = c; g1 = 0.0; b1 = x; }

        r = RoundToByte((r1 + m) * 255.0);
        g = RoundToByte((g1 + m) * 255.0);
        b = RoundToByte((b1 + m) * 255.0);
        a = RoundToByte(clAlpha * 255.0);
    }

    private static bool TryReadRgbChannel(string s, ref int pos, out byte channel)
    {
        channel = 0;
        SkipWs(s, ref pos);
        if (!TryReadNumber(s, ref pos, out var num)) return false;

        if (pos < s.Length && s[pos] == '%')
        {
            pos++;
            channel = RoundToByte(ClampDouble(num, 0.0, 100.0) * 0.01 * 255.0);
            return true;
        }

        channel = RoundToByte(num);
        return true;
    }

    private static bool TryReadAlphaFloat(string s, ref int pos, out double alpha)
    {
        alpha = 1.0;
        SkipWs(s, ref pos);
        if (!TryReadNumber(s, ref pos, out var num)) return false;

        if (pos < s.Length && s[pos] == '%')
        {
            pos++;
            alpha = ClampDouble(num * 0.01, 0.0, 1.0);
            return true;
        }

        alpha = ClampDouble(num, 0.0, 1.0);
        return true;
    }

    private static bool TryReadHueAngleDegrees(string s, ref int pos, out double degrees)
    {
        degrees = 0.0;
        SkipWs(s, ref pos);
        if (!TryReadNumber(s, ref pos, out var num)) return false;

        var unitStart = pos;
        while (pos < s.Length && char.IsLetter(s[pos])) pos++;
        if (pos == unitStart)
        {
            degrees = num;
            return true;
        }

        var unit = s.Substring(unitStart, pos - unitStart);
        if (string.Equals(unit, "deg", StringComparison.OrdinalIgnoreCase))
        {
            degrees = num;
            return true;
        }
        if (string.Equals(unit, "rad", StringComparison.OrdinalIgnoreCase))
        {
            degrees = num * (180.0 / Math.PI);
            return true;
        }
        if (string.Equals(unit, "grad", StringComparison.OrdinalIgnoreCase))
        {
            degrees = num * 0.9;
            return true;
        }
        if (string.Equals(unit, "turn", StringComparison.OrdinalIgnoreCase))
        {
            degrees = num * 360.0;
            return true;
        }

        return false;
    }

    private static bool TryReadPercentage(string s, ref int pos, out double percent)
    {
        percent = 0.0;
        SkipWs(s, ref pos);
        if (!TryReadNumber(s, ref pos, out var num)) return false;
        if (pos >= s.Length || s[pos] != '%') return false;
        pos++;
        percent = num;
        return true;
    }

    private static bool ConsumeDelimiter(string s, ref int pos, out bool usedComma)
    {
        usedComma = false;
        var hadWs = SkipWs(s, ref pos);
        if (pos >= s.Length) return false;

        if (s[pos] == ',')
        {
            pos++;
            SkipWs(s, ref pos);
            usedComma = true;
            return pos < s.Length;
        }

        return hadWs;
    }

    private static bool ConsumeExactSeparator(string s, ref int pos, bool requireComma)
    {
        var hadWs = SkipWs(s, ref pos);
        if (pos >= s.Length) return false;

        if (requireComma)
        {
            if (s[pos] != ',') return false;
            pos++;
            SkipWs(s, ref pos);
            return pos < s.Length;
        }

        if (s[pos] == ',') return false;
        return hadWs;
    }

    /// <summary>Returns true when <paramref name="input"/> is the CSS <c>currentColor</c> keyword.</summary>
    public static bool IsCurrentColor(string? input)
        => !string.IsNullOrWhiteSpace(input)
        && string.Equals(input!.Trim(), "currentColor", StringComparison.OrdinalIgnoreCase);

    /// <summary>Parses a finite CSS unitless number (e.g. for <c>flex-grow</c>, <c>opacity</c>, <c>line-height</c>).</summary>
    public static bool TryParseNumber(string? input, out float value)
    {
        value = 0f;
        if (string.IsNullOrWhiteSpace(input)) return false;
        var s = input!.Trim();
        var pos = 0;
        if (!TryReadNumber(s, ref pos, out value)) return false;
        SkipWs(s, ref pos);
        return pos == s.Length;
    }

    /// <summary>Parses a CSS <c>font-weight</c> value (<c>normal</c>, <c>bold</c>, <c>bolder</c>, <c>lighter</c>, or 1..1000).</summary>
    public static bool TryParseFontWeight(string? input, out int weight)
    {
        weight = 400;
        if (string.IsNullOrWhiteSpace(input)) return false;
        var s = input!.Trim();
        if (string.Equals(s, "normal", StringComparison.OrdinalIgnoreCase)) { weight = 400; return true; }
        if (string.Equals(s, "bold", StringComparison.OrdinalIgnoreCase)) { weight = 700; return true; }
        if (string.Equals(s, "bolder", StringComparison.OrdinalIgnoreCase)) { weight = 700; return true; }
        if (string.Equals(s, "lighter", StringComparison.OrdinalIgnoreCase)) { weight = 300; return true; }
        if (TryParseNumber(s, out var numeric) && numeric >= 1f && numeric <= 1000f)
        {
            weight = (int)Math.Round(numeric, MidpointRounding.AwayFromZero);
            return true;
        }
        return false;
    }

    /// <summary>
    /// Parses a CSS <c>line-height</c> value (<c>normal</c>, non-negative unitless multiplier, <c>%</c>, <c>em</c>, <c>rem</c>, or <c>px</c>).
    /// For <c>normal</c>, sets <paramref name="isNormal"/> = true and <paramref name="multiplierOrPx"/> = 0f.
    /// </summary>
    public static bool TryParseLineHeight(string? input, out float multiplierOrPx, out bool isNormal)
    {
        multiplierOrPx = 0f;
        isNormal = false;
        if (string.IsNullOrWhiteSpace(input)) return false;
        var s = input!.Trim();
        if (string.Equals(s, "normal", StringComparison.OrdinalIgnoreCase))
        {
            isNormal = true;
            multiplierOrPx = 0f;
            return true;
        }

        if (s.Length > 1 && s[s.Length - 1] == '%' &&
            float.TryParse(s.Substring(0, s.Length - 1).Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var pct) &&
            IsFinite(pct) && pct >= 0f)
        {
            multiplierOrPx = pct / 100f;
            return true;
        }

        if (s.EndsWith("rem", StringComparison.OrdinalIgnoreCase) &&
            float.TryParse(s.Substring(0, s.Length - 3).Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var rem) &&
            IsFinite(rem) && rem >= 0f)
        {
            multiplierOrPx = rem;
            return true;
        }

        if (s.EndsWith("em", StringComparison.OrdinalIgnoreCase) &&
            float.TryParse(s.Substring(0, s.Length - 2).Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var em) &&
            IsFinite(em) && em >= 0f)
        {
            multiplierOrPx = em;
            return true;
        }

        if (s.EndsWith("px", StringComparison.OrdinalIgnoreCase) &&
            float.TryParse(s.Substring(0, s.Length - 2).Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var px) &&
            IsFinite(px) && px >= 0f)
        {
            multiplierOrPx = px;
            return true;
        }

        if (TryParseNumber(s, out var unitless) && unitless >= 0f)
        {
            multiplierOrPx = unitless;
            return true;
        }

        return false;
    }

    private static readonly Dictionary<string, uint> s_namedColors = BuildNamedColors();

    private static Dictionary<string, uint> BuildNamedColors()
    {
        return new Dictionary<string, uint>(160, StringComparer.OrdinalIgnoreCase)
        {
            ["transparent"] = 0x00000000u,
            ["aliceblue"] = 0xFFF0F8FFu,
            ["antiquewhite"] = 0xFFFAEBD7u,
            ["aqua"] = 0xFF00FFFFu,
            ["aquamarine"] = 0xFF7FFFD4u,
            ["azure"] = 0xFFF0FFFFu,
            ["beige"] = 0xFFF5F5DCu,
            ["bisque"] = 0xFFFFE4C4u,
            ["black"] = 0xFF000000u,
            ["blanchedalmond"] = 0xFFFFEBCDu,
            ["blue"] = 0xFF0000FFu,
            ["blueviolet"] = 0xFF8A2BE2u,
            ["brown"] = 0xFFA52A2Au,
            ["burlywood"] = 0xFFDEB887u,
            ["cadetblue"] = 0xFF5F9EA0u,
            ["chartreuse"] = 0xFF7FFF00u,
            ["chocolate"] = 0xFFD2691Eu,
            ["coral"] = 0xFFFF7F50u,
            ["cornflowerblue"] = 0xFF6495EDu,
            ["cornsilk"] = 0xFFFFF8DCu,
            ["crimson"] = 0xFFDC143Cu,
            ["cyan"] = 0xFF00FFFFu,
            ["darkblue"] = 0xFF00008Bu,
            ["darkcyan"] = 0xFF008B8Bu,
            ["darkgoldenrod"] = 0xFFB8860Bu,
            ["darkgray"] = 0xFFA9A9A9u,
            ["darkgreen"] = 0xFF006400u,
            ["darkgrey"] = 0xFFA9A9A9u,
            ["darkkhaki"] = 0xFFBDB76Bu,
            ["darkmagenta"] = 0xFF8B008Bu,
            ["darkolivegreen"] = 0xFF556B2Fu,
            ["darkorange"] = 0xFFFF8C00u,
            ["darkorchid"] = 0xFF9932CCu,
            ["darkred"] = 0xFF8B0000u,
            ["darksalmon"] = 0xFFE9967Au,
            ["darkseagreen"] = 0xFF8FBC8Fu,
            ["darkslateblue"] = 0xFF483D8Bu,
            ["darkslategray"] = 0xFF2F4F4Fu,
            ["darkslategrey"] = 0xFF2F4F4Fu,
            ["darkturquoise"] = 0xFF00CED1u,
            ["darkviolet"] = 0xFF9400D3u,
            ["deeppink"] = 0xFFFF1493u,
            ["deepskyblue"] = 0xFF00BFFFu,
            ["dimgray"] = 0xFF696969u,
            ["dimgrey"] = 0xFF696969u,
            ["dodgerblue"] = 0xFF1E90FFu,
            ["firebrick"] = 0xFFB22222u,
            ["floralwhite"] = 0xFFFFFAF0u,
            ["forestgreen"] = 0xFF228B22u,
            ["fuchsia"] = 0xFFFF00FFu,
            ["gainsboro"] = 0xFFDCDCDCu,
            ["ghostwhite"] = 0xFFF8F8FFu,
            ["gold"] = 0xFFFFD700u,
            ["goldenrod"] = 0xFFDAA520u,
            ["gray"] = 0xFF808080u,
            ["green"] = 0xFF008000u,
            ["greenyellow"] = 0xFFADFF2Fu,
            ["grey"] = 0xFF808080u,
            ["honeydew"] = 0xFFF0FFF0u,
            ["hotpink"] = 0xFFFF69B4u,
            ["indianred"] = 0xFFCD5C5Cu,
            ["indigo"] = 0xFF4B0082u,
            ["ivory"] = 0xFFFFFFF0u,
            ["khaki"] = 0xFFF0E68Cu,
            ["lavender"] = 0xFFE6E6FAu,
            ["lavenderblush"] = 0xFFFFF0F5u,
            ["lawngreen"] = 0xFF7CFC00u,
            ["lemonchiffon"] = 0xFFFFFACDu,
            ["lightblue"] = 0xFFADD8E6u,
            ["lightcoral"] = 0xFFF08080u,
            ["lightcyan"] = 0xFFE0FFFFu,
            ["lightgoldenrodyellow"] = 0xFFFAFAD2u,
            ["lightgray"] = 0xFFD3D3D3u,
            ["lightgreen"] = 0xFF90EE90u,
            ["lightgrey"] = 0xFFD3D3D3u,
            ["lightpink"] = 0xFFFFB6C1u,
            ["lightsalmon"] = 0xFFFFA07Au,
            ["lightseagreen"] = 0xFF20B2AAu,
            ["lightskyblue"] = 0xFF87CEFAu,
            ["lightslategray"] = 0xFF778899u,
            ["lightslategrey"] = 0xFF778899u,
            ["lightsteelblue"] = 0xFFB0C4DEu,
            ["lightyellow"] = 0xFFFFFFE0u,
            ["lime"] = 0xFF00FF00u,
            ["limegreen"] = 0xFF32CD32u,
            ["linen"] = 0xFFFAF0E6u,
            ["magenta"] = 0xFFFF00FFu,
            ["maroon"] = 0xFF800000u,
            ["mediumaquamarine"] = 0xFF66CDAAu,
            ["mediumblue"] = 0xFF0000CDu,
            ["mediumorchid"] = 0xFFBA55D3u,
            ["mediumpurple"] = 0xFF9370DBu,
            ["mediumseagreen"] = 0xFF3CB371u,
            ["mediumslateblue"] = 0xFF7B68EEu,
            ["mediumspringgreen"] = 0xFF00FA9Au,
            ["mediumturquoise"] = 0xFF48D1CCu,
            ["mediumvioletred"] = 0xFFC71585u,
            ["midnightblue"] = 0xFF191970u,
            ["mintcream"] = 0xFFF5FFFAu,
            ["mistyrose"] = 0xFFFFE4E1u,
            ["moccasin"] = 0xFFFFE4B5u,
            ["navajowhite"] = 0xFFFFDEADu,
            ["navy"] = 0xFF000080u,
            ["oldlace"] = 0xFFFDF5E6u,
            ["olive"] = 0xFF808000u,
            ["olivedrab"] = 0xFF6B8E23u,
            ["orange"] = 0xFFFFA500u,
            ["orangered"] = 0xFFFF4500u,
            ["orchid"] = 0xFFDA70D6u,
            ["palegoldenrod"] = 0xFFEEE8AAu,
            ["palegreen"] = 0xFF98FB98u,
            ["paleturquoise"] = 0xFFAFEEEEu,
            ["palevioletred"] = 0xFFDB7093u,
            ["papayawhip"] = 0xFFFFEFD5u,
            ["peachpuff"] = 0xFFFFDAB9u,
            ["peru"] = 0xFFCD853Fu,
            ["pink"] = 0xFFFFC0CBu,
            ["plum"] = 0xFFDDA0DDu,
            ["powderblue"] = 0xFFB0E0E6u,
            ["purple"] = 0xFF800080u,
            ["rebeccapurple"] = 0xFF663399u,
            ["red"] = 0xFFFF0000u,
            ["rosybrown"] = 0xFFBC8F8Fu,
            ["royalblue"] = 0xFF4169E1u,
            ["saddlebrown"] = 0xFF8B4513u,
            ["salmon"] = 0xFFFA8072u,
            ["sandybrown"] = 0xFFF4A460u,
            ["seagreen"] = 0xFF2E8B57u,
            ["seashell"] = 0xFFFFF5EEu,
            ["sienna"] = 0xFFA0522Du,
            ["silver"] = 0xFFC0C0C0u,
            ["skyblue"] = 0xFF87CEEBu,
            ["slateblue"] = 0xFF6A5ACDu,
            ["slategray"] = 0xFF708090u,
            ["slategrey"] = 0xFF708090u,
            ["snow"] = 0xFFFFFAFAu,
            ["springgreen"] = 0xFF00FF7Fu,
            ["steelblue"] = 0xFF4682B4u,
            ["tan"] = 0xFFD2B48Cu,
            ["teal"] = 0xFF008080u,
            ["thistle"] = 0xFFD8BFD8u,
            ["tomato"] = 0xFFFF6347u,
            ["turquoise"] = 0xFF40E0D0u,
            ["violet"] = 0xFFEE82EEu,
            ["wheat"] = 0xFFF5DEB3u,
            ["white"] = 0xFFFFFFFFu,
            ["whitesmoke"] = 0xFFF5F5F5u,
            ["yellow"] = 0xFFFFFF00u,
            ["yellowgreen"] = 0xFF9ACD32u
        };
    }

    private static bool TryParseNamed(string name, out byte r, out byte g, out byte b, out byte a)
    {
        if (s_namedColors.TryGetValue(name, out var argb))
        {
            a = (byte)((argb >> 24) & 0xFF);
            r = (byte)((argb >> 16) & 0xFF);
            g = (byte)((argb >> 8) & 0xFF);
            b = (byte)(argb & 0xFF);
            return true;
        }
        r = g = b = a = 0;
        return false;
    }

    private static bool TryReadNumber(string s, ref int pos, out float value)
    {
        value = 0f;
        var start = pos;
        if (pos < s.Length && (s[pos] == '+' || s[pos] == '-'))
        {
            pos++;
        }

        var hasDigits = false;
        while (pos < s.Length && IsAsciiDigit(s[pos]))
        {
            hasDigits = true;
            pos++;
        }

        if (pos < s.Length && s[pos] == '.')
        {
            var dotPos = pos;
            pos++;
            var hasFracDigits = false;
            while (pos < s.Length && IsAsciiDigit(s[pos]))
            {
                hasFracDigits = true;
                pos++;
            }
            if (!hasDigits && !hasFracDigits)
            {
                pos = start;
                return false;
            }
            if (!hasFracDigits)
            {
                pos = dotPos;
            }
            hasDigits = true;
        }

        if (!hasDigits)
        {
            pos = start;
            return false;
        }

        if (pos < s.Length && (s[pos] == 'e' || s[pos] == 'E'))
        {
            var expSave = pos;
            pos++;
            if (pos < s.Length && (s[pos] == '+' || s[pos] == '-')) pos++;
            var hasExpDigits = false;
            while (pos < s.Length && IsAsciiDigit(s[pos]))
            {
                hasExpDigits = true;
                pos++;
            }
            if (!hasExpDigits)
            {
                pos = expSave;
            }
        }

        var slice = s.Substring(start, pos - start);
        if (!float.TryParse(slice, NumberStyles.Float, CultureInfo.InvariantCulture, out value) || !IsFinite(value))
        {
            pos = start;
            return false;
        }

        return true;
    }

    private static bool SkipWs(string s, ref int pos)
    {
        var start = pos;
        while (pos < s.Length && char.IsWhiteSpace(s[pos])) pos++;
        return pos > start;
    }

    private static bool IsAsciiDigit(char c) => c >= '0' && c <= '9';
    private static bool IsFinite(float f) => !float.IsNaN(f) && !float.IsInfinity(f);

    private static double ClampDouble(double v, double min, double max)
        => v < min ? min : (v > max ? max : v);

    private static byte RoundToByte(double v)
        => (byte)ClampDouble(Math.Round(v, MidpointRounding.AwayFromZero), 0.0, 255.0);

    private static bool TryHexNibble(char c, out byte value)
    {
        if (c >= '0' && c <= '9') { value = (byte)(c - '0'); return true; }
        if (c >= 'a' && c <= 'f') { value = (byte)(c - 'a' + 10); return true; }
        if (c >= 'A' && c <= 'F') { value = (byte)(c - 'A' + 10); return true; }
        value = 0;
        return false;
    }

    private static bool TryHexByte(char hi, char lo, out byte value)
    {
        if (TryHexNibble(hi, out var h) && TryHexNibble(lo, out var l))
        {
            value = (byte)((h << 4) | l);
            return true;
        }
        value = 0;
        return false;
    }
}
