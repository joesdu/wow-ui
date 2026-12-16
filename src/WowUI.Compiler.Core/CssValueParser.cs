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
    Calc = 5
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

    public ParsedCssLength(ParsedCssLengthKind kind, float px, float percent, float em, float rem)
    {
        Kind = kind;
        Px = px;
        Percent = percent;
        Em = em;
        Rem = rem;
    }

    public static ParsedCssLength FromPx(float v) => new(ParsedCssLengthKind.Px, v, 0f, 0f, 0f);
    public static ParsedCssLength FromPercent(float v) => new(ParsedCssLengthKind.Percent, 0f, v, 0f, 0f);
    public static ParsedCssLength FromEm(float v) => new(ParsedCssLengthKind.Em, 0f, 0f, v, 0f);
    public static ParsedCssLength FromRem(float v) => new(ParsedCssLengthKind.Rem, 0f, 0f, 0f, v);
    public static ParsedCssLength Auto => new(ParsedCssLengthKind.Auto, 0f, 0f, 0f, 0f);
    public static ParsedCssLength FromCalc(float px, float percent, float em, float rem) => new(ParsedCssLengthKind.Calc, px, percent, em, rem);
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

        if (s.Length >= 6 &&
            s.StartsWith("calc(", StringComparison.OrdinalIgnoreCase) &&
            s[s.Length - 1] == ')')
        {
            var inner = s.Substring(5, s.Length - 6);
            var pos = 0;
            if (!TryParseCalcExpr(inner, ref pos, out var calcVal))
            {
                return false;
            }
            SkipWs(inner, ref pos);
            if (pos != inner.Length) return false;

            if (calcVal.IsScalar)
            {
                if (calcVal.Scalar != 0f) return false;
                length = ParsedCssLength.FromCalc(0f, 0f, 0f, 0f);
                return true;
            }

            if (!IsFinite(calcVal.Px) || !IsFinite(calcVal.Percent) || !IsFinite(calcVal.Em) || !IsFinite(calcVal.Rem))
            {
                return false;
            }

            length = ParsedCssLength.FromCalc(calcVal.Px, calcVal.Percent, calcVal.Em, calcVal.Rem);
            return true;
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

        if (string.Equals(unit, "px", StringComparison.OrdinalIgnoreCase))
        {
            length = ParsedCssLength.FromPx(num);
            return true;
        }
        if (string.Equals(unit, "%", StringComparison.Ordinal))
        {
            length = ParsedCssLength.FromPercent(num);
            return true;
        }
        if (string.Equals(unit, "em", StringComparison.OrdinalIgnoreCase))
        {
            length = ParsedCssLength.FromEm(num);
            return true;
        }
        if (string.Equals(unit, "rem", StringComparison.OrdinalIgnoreCase))
        {
            length = ParsedCssLength.FromRem(num);
            return true;
        }

        return false;
    }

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

    private static bool TryParseNamed(string name, out byte r, out byte g, out byte b, out byte a)
    {
        switch (name.ToLowerInvariant())
        {
            case "transparent": r = 0; g = 0; b = 0; a = 0; return true;
            case "black": r = 0; g = 0; b = 0; a = 255; return true;
            case "white": r = 255; g = 255; b = 255; a = 255; return true;
            case "red": r = 255; g = 0; b = 0; a = 255; return true;
            case "green": r = 0; g = 128; b = 0; a = 255; return true;
            case "lime": r = 0; g = 255; b = 0; a = 255; return true;
            case "blue": r = 0; g = 0; b = 255; a = 255; return true;
            case "yellow": r = 255; g = 255; b = 0; a = 255; return true;
            case "cyan":
            case "aqua": r = 0; g = 255; b = 255; a = 255; return true;
            case "magenta":
            case "fuchsia": r = 255; g = 0; b = 255; a = 255; return true;
            case "gray":
            case "grey": r = 128; g = 128; b = 128; a = 255; return true;
            case "silver": r = 192; g = 192; b = 192; a = 255; return true;
            case "maroon": r = 128; g = 0; b = 0; a = 255; return true;
            case "olive": r = 128; g = 128; b = 0; a = 255; return true;
            case "teal": r = 0; g = 128; b = 128; a = 255; return true;
            case "navy": r = 0; g = 0; b = 128; a = 255; return true;
            case "purple": r = 128; g = 0; b = 128; a = 255; return true;
            case "orange": r = 255; g = 165; b = 0; a = 255; return true;
            default: r = g = b = a = 0; return false;
        }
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
