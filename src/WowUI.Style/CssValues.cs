using System.Globalization;
using WowUI.Core;

namespace WowUI.Style;

/// <summary>
/// Unit discriminator for strongly-typed zero-boxing <see cref="CssLength"/> values.
/// </summary>
public enum CssLengthUnit : byte
{
    /// <summary>Absolute CSS pixels (<c>px</c>).</summary>
    Px = 0,
    /// <summary>Percentage of containing block size (or parent font-size for <c>font-size</c>).</summary>
    Percent = 1,
    /// <summary>Relative to element font-size (or parent font-size for <c>font-size</c>).</summary>
    Em = 2,
    /// <summary>Relative to root element font-size (<c>rem</c>).</summary>
    Rem = 3,
    /// <summary>Automatic / intrinsic sizing (<c>auto</c>).</summary>
    Auto = 4,
    /// <summary>Linear combination <c>Px + Percent% + Em*em + Rem*rem</c> produced by <c>calc()</c>.</summary>
    Calc = 5
}

/// <summary>
/// Context providing containing block and font-size reference values for resolving relative CSS lengths.
/// </summary>
public readonly record struct CssLengthContext(
    float ContainingBlockSize,
    float ElementFontSize,
    float ParentFontSize,
    float RootFontSize)
{
    /// <summary>Default resolution context with zero containing block and default 14px font sizes.</summary>
    public static CssLengthContext Default => new(
        ContainingBlockSize: 0f,
        ElementFontSize: NodeVisualStyle.Default.FontSize,
        ParentFontSize: NodeVisualStyle.Default.FontSize,
        RootFontSize: NodeVisualStyle.Default.FontSize);
}

/// <summary>
/// Strongly-typed zero-boxing CSS length supporting <c>px</c>, <c>%</c>, <c>em</c>, <c>rem</c>, <c>auto</c>,
/// and linear <c>calc(a*px + b*% + c*em + d*rem)</c> expressions.
/// </summary>
public readonly record struct CssLength
{
    /// <summary>Zero length (<c>0px</c>).</summary>
    public static readonly CssLength Zero = Px(0f);

    /// <summary>CSS <c>auto</c> keyword.</summary>
    public static readonly CssLength Auto = new(CssLengthUnit.Auto, 0f, 0f, 0f, 0f);

    private CssLength(CssLengthUnit unit, float px, float percent, float em, float rem)
    {
        Unit = unit;
        PxValue = px;
        PercentValue = percent;
        EmValue = em;
        RemValue = rem;
    }

    /// <summary>Primary unit classification.</summary>
    public CssLengthUnit Unit { get; }

    /// <summary>Absolute pixel term (in <c>px</c>).</summary>
    public float PxValue { get; }

    /// <summary>Percentage term (e.g. <c>50</c> for <c>50%</c>).</summary>
    public float PercentValue { get; }

    /// <summary>Element-relative font-size multiplier (<c>em</c>).</summary>
    public float EmValue { get; }

    /// <summary>Root-relative font-size multiplier (<c>rem</c>).</summary>
    public float RemValue { get; }

    /// <summary>Scalar value for single-unit lengths (<c>0</c> for <c>auto</c> and <c>calc()</c>).</summary>
    public float Value => Unit switch
    {
        CssLengthUnit.Px => PxValue,
        CssLengthUnit.Percent => PercentValue,
        CssLengthUnit.Em => EmValue,
        CssLengthUnit.Rem => RemValue,
        _ => 0f
    };

    /// <summary>True when this length is <c>auto</c>.</summary>
    public bool IsAuto => Unit == CssLengthUnit.Auto;

    /// <summary>True when resolution depends only on fixed pixel values (no %, em, rem, or auto).</summary>
    public bool IsAbsolutePx => Unit == CssLengthUnit.Px
        || (Unit == CssLengthUnit.Calc && PercentValue == 0f && EmValue == 0f && RemValue == 0f);

    /// <summary>True when resolution depends on containing block / parent percentage basis.</summary>
    public bool UsesPercent => Unit == CssLengthUnit.Percent || (Unit == CssLengthUnit.Calc && PercentValue != 0f);

    /// <summary>True when resolution depends on <c>em</c>.</summary>
    public bool UsesEm => Unit == CssLengthUnit.Em || (Unit == CssLengthUnit.Calc && EmValue != 0f);

    /// <summary>True when resolution depends on <c>rem</c>.</summary>
    public bool UsesRem => Unit == CssLengthUnit.Rem || (Unit == CssLengthUnit.Calc && RemValue != 0f);

    /// <summary>Creates an absolute pixel length.</summary>
    public static CssLength Px(float value) => new(CssLengthUnit.Px, value, 0f, 0f, 0f);

    /// <summary>Creates a percentage length (e.g. <c>50f</c> for <c>50%</c>).</summary>
    public static CssLength Percent(float value) => new(CssLengthUnit.Percent, 0f, value, 0f, 0f);

    /// <summary>Creates an <c>em</c> length relative to font size.</summary>
    public static CssLength Em(float value) => new(CssLengthUnit.Em, 0f, 0f, value, 0f);

    /// <summary>Creates a <c>rem</c> length relative to root font size.</summary>
    public static CssLength Rem(float value) => new(CssLengthUnit.Rem, 0f, 0f, 0f, value);

    /// <summary>Creates a linear <c>calc()</c> length <c>px + percent% + em*em + rem*rem</c>.</summary>
    public static CssLength Calc(float px = 0f, float percent = 0f, float em = 0f, float rem = 0f)
        => new(CssLengthUnit.Calc, px, percent, em, rem);

    /// <summary>Implicitly converts a pixel float into a <see cref="CssLength"/>.</summary>
    public static implicit operator CssLength(float px) => Px(px);

    /// <summary>
    /// Resolves this length into pixels against <paramref name="ctx"/>.
    /// Returns <see langword="false"/> when this length is <see cref="Auto"/>.
    /// </summary>
    public bool TryResolve(in CssLengthContext ctx, out float pixels, bool forFontSize = false)
    {
        if (Unit == CssLengthUnit.Auto)
        {
            pixels = 0f;
            return false;
        }

        var emBasis = forFontSize ? ctx.ParentFontSize : ctx.ElementFontSize;
        var percentBasis = forFontSize ? ctx.ParentFontSize : ctx.ContainingBlockSize;

        pixels = Unit switch
        {
            CssLengthUnit.Px => PxValue,
            CssLengthUnit.Percent => (PercentValue * percentBasis) / 100f,
            CssLengthUnit.Em => EmValue * emBasis,
            CssLengthUnit.Rem => RemValue * ctx.RootFontSize,
            CssLengthUnit.Calc => PxValue
                + (PercentValue * percentBasis) / 100f
                + EmValue * emBasis
                + RemValue * ctx.RootFontSize,
            _ => 0f
        };
        return true;
    }

    /// <summary>Resolves this length into pixels, returning <paramref name="autoFallback"/> for <c>auto</c>.</summary>
    public float Resolve(in CssLengthContext ctx, float autoFallback = 0f, bool forFontSize = false)
        => TryResolve(in ctx, out var px, forFontSize) ? px : autoFallback;

    /// <summary>Convenience resolver taking containing block size, element/parent font size, and root font size.</summary>
    public float Resolve(float containingBlockSize = 0f, float fontSize = 14f, float rootFontSize = 14f, float autoFallback = 0f)
        => Resolve(new CssLengthContext(containingBlockSize, fontSize, fontSize, rootFontSize), autoFallback);

    /// <summary>Parses a CSS length string (<c>px</c>, <c>%</c>, <c>em</c>, <c>rem</c>, <c>auto</c>, or <c>calc(...)</c>).</summary>
    public static CssLength Parse(ReadOnlySpan<char> input)
    {
        if (!TryParse(input, out var length))
        {
            throw new FormatException($"Invalid CSS length '{input.ToString()}'.");
        }
        return length;
    }

    /// <summary>Attempts to parse a CSS length without throwing or allocating on the heap.</summary>
    public static bool TryParse(ReadOnlySpan<char> input, out CssLength length)
    {
        length = default;
        var span = input.Trim();
        if (span.IsEmpty) return false;

        if (span.Equals("auto", StringComparison.OrdinalIgnoreCase))
        {
            length = Auto;
            return true;
        }

        if (span.Length >= 6 &&
            span.StartsWith("calc(", StringComparison.OrdinalIgnoreCase) &&
            span[^1] == ')')
        {
            var inner = span.Slice(5, span.Length - 6);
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
                length = Calc(0f, 0f, 0f, 0f);
                return true;
            }

            if (!IsFinite(calcVal.Px) || !IsFinite(calcVal.Percent) || !IsFinite(calcVal.Em) || !IsFinite(calcVal.Rem))
            {
                return false;
            }

            length = Calc(calcVal.Px, calcVal.Percent, calcVal.Em, calcVal.Rem);
            return true;
        }

        var idx = 0;
        if (!TryReadNumber(span, ref idx, out var num))
        {
            return false;
        }

        var unitSpan = span.Slice(idx);
        if (unitSpan.IsEmpty)
        {
            // CSS allows unitless 0 as a length; also treat plain numeric tokens as px for convenience only if 0
            if (num == 0f)
            {
                length = Zero;
                return true;
            }
            return false;
        }

        if (unitSpan.Equals("px", StringComparison.OrdinalIgnoreCase))
        {
            length = Px(num);
            return true;
        }
        if (unitSpan.Equals("%", StringComparison.Ordinal))
        {
            length = Percent(num);
            return true;
        }
        if (unitSpan.Equals("em", StringComparison.OrdinalIgnoreCase))
        {
            length = Em(num);
            return true;
        }
        if (unitSpan.Equals("rem", StringComparison.OrdinalIgnoreCase))
        {
            length = Rem(num);
            return true;
        }

        return false;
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

    private const int MaxCalcRecursionDepth = 32;

    private static bool TryParseCalcExpr(ReadOnlySpan<char> s, ref int pos, out CalcValue value, int depth = 0)
    {
        if (depth > MaxCalcRecursionDepth)
        {
            value = default;
            return false;
        }
        if (!TryParseCalcTerm(s, ref pos, out value, depth))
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

            // Per CSS Values & Units, binary '+' and '-' inside calc() require whitespace on both sides.
            if (!hadLeadingWs || pos + 1 >= s.Length || !char.IsWhiteSpace(s[pos + 1]))
            {
                return false;
            }

            pos++;
            SkipWs(s, ref pos);

            if (!TryParseCalcTerm(s, ref pos, out var rhs, depth))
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

    private static bool TryParseCalcTerm(ReadOnlySpan<char> s, ref int pos, out CalcValue value, int depth)
    {
        if (!TryParseCalcFactor(s, ref pos, out value, depth))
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

            if (!TryParseCalcFactor(s, ref pos, out var rhs, depth))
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
                    // Non-linear length * length is invalid in CSS calc()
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

    private static bool TryParseCalcFactor(ReadOnlySpan<char> s, ref int pos, out CalcValue value, int depth)
    {
        value = default;
        if (depth > MaxCalcRecursionDepth) return false;
        SkipWs(s, ref pos);
        if (pos >= s.Length) return false;

        var sign = 1f;
        if (s[pos] == '+' || s[pos] == '-')
        {
            // Distinguish unary sign before '(' or 'calc(' from signed number literal
            if (pos + 1 < s.Length && (s[pos + 1] == '(' || s[pos + 1] == 'c' || s[pos + 1] == 'C'))
            {
                if (s[pos] == '-') sign = -1f;
                pos++;
            }
        }

        if (pos < s.Length && s[pos] == '(')
        {
            pos++;
            if (!TryParseCalcExpr(s, ref pos, out value, depth + 1)) return false;
            SkipWs(s, ref pos);
            if (pos >= s.Length || s[pos] != ')') return false;
            pos++;
            if (sign < 0f) value = value.Negate();
            return true;
        }

        if (pos + 5 <= s.Length && s.Slice(pos, 5).Equals("calc(", StringComparison.OrdinalIgnoreCase))
        {
            pos += 5;
            if (!TryParseCalcExpr(s, ref pos, out value, depth + 1)) return false;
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

        var unit = s.Slice(unitStart, pos - unitStart);
        if (unit.Equals("px", StringComparison.OrdinalIgnoreCase))
        {
            value = CalcValue.FromLength(num, 0f, 0f, 0f);
            return true;
        }
        if (unit.Equals("em", StringComparison.OrdinalIgnoreCase))
        {
            value = CalcValue.FromLength(0f, 0f, num, 0f);
            return true;
        }
        if (unit.Equals("rem", StringComparison.OrdinalIgnoreCase))
        {
            value = CalcValue.FromLength(0f, 0f, 0f, num);
            return true;
        }

        return false;
    }

    internal static bool TryReadNumber(ReadOnlySpan<char> s, ref int pos, out float value)
    {
        value = 0f;
        var start = pos;
        if (pos < s.Length && (s[pos] == '+' || s[pos] == '-'))
        {
            pos++;
        }

        var hasDigits = false;
        while (pos < s.Length && char.IsAsciiDigit(s[pos]))
        {
            hasDigits = true;
            pos++;
        }

        if (pos < s.Length && s[pos] == '.')
        {
            var dotPos = pos;
            pos++;
            var hasFracDigits = false;
            while (pos < s.Length && char.IsAsciiDigit(s[pos]))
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

        // Optional scientific notation exponent (e.g. 1e2, 2.5e-1)
        if (pos < s.Length && (s[pos] == 'e' || s[pos] == 'E'))
        {
            var expSave = pos;
            pos++;
            if (pos < s.Length && (s[pos] == '+' || s[pos] == '-')) pos++;
            var hasExpDigits = false;
            while (pos < s.Length && char.IsAsciiDigit(s[pos]))
            {
                hasExpDigits = true;
                pos++;
            }
            if (!hasExpDigits)
            {
                pos = expSave;
            }
        }

        var slice = s.Slice(start, pos - start);
        if (!float.TryParse(slice, NumberStyles.Float, CultureInfo.InvariantCulture, out value) || !IsFinite(value))
        {
            pos = start;
            return false;
        }

        return true;
    }

    internal static bool SkipWs(ReadOnlySpan<char> s, ref int pos)
    {
        var start = pos;
        while (pos < s.Length && char.IsWhiteSpace(s[pos])) pos++;
        return pos > start;
    }

    private static bool IsFinite(float f) => !float.IsNaN(f) && !float.IsInfinity(f);
}

/// <summary>
/// Four-sided CSS box spacing (padding, margin, border-width) expressed in strongly-typed <see cref="CssLength"/> values.
/// </summary>
public readonly record struct CssEdgeInsets(CssLength Top, CssLength Right, CssLength Bottom, CssLength Left)
{
    /// <summary>Zero insets on all four sides.</summary>
    public static readonly CssEdgeInsets Zero = All(CssLength.Zero);

    /// <summary>Uniform insets on all four sides.</summary>
    public static CssEdgeInsets All(CssLength value) => new(value, value, value, value);

    /// <summary>Symmetric vertical (top/bottom) and horizontal (left/right) insets.</summary>
    public static CssEdgeInsets Symmetric(CssLength vertical, CssLength horizontal) => new(vertical, horizontal, vertical, horizontal);

    /// <summary>Implicitly converts absolute pixel <see cref="EdgeInsets"/> into <see cref="CssEdgeInsets"/>.</summary>
    public static implicit operator CssEdgeInsets(EdgeInsets px) => new(
        CssLength.Px(px.Top),
        CssLength.Px(px.Right),
        CssLength.Px(px.Bottom),
        CssLength.Px(px.Left));

    /// <summary>True when any side uses percentages.</summary>
    public bool UsesPercent => Top.UsesPercent || Right.UsesPercent || Bottom.UsesPercent || Left.UsesPercent;

    /// <summary>True when any side uses <c>em</c>.</summary>
    public bool UsesEm => Top.UsesEm || Right.UsesEm || Bottom.UsesEm || Left.UsesEm;

    /// <summary>True when any side uses <c>rem</c>.</summary>
    public bool UsesRem => Top.UsesRem || Right.UsesRem || Bottom.UsesRem || Left.UsesRem;

    /// <summary>
    /// Resolves CSS padding/margin box spacing where percentages on all four sides resolve against
    /// the containing block's inline (width) dimension per CSS Box Model specification.
    /// </summary>
    public EdgeInsets ResolveBoxSpacing(in CssLengthContext widthContext) => new(
        Top.Resolve(in widthContext),
        Right.Resolve(in widthContext),
        Bottom.Resolve(in widthContext),
        Left.Resolve(in widthContext));

    /// <summary>Parses a 1-, 2-, 3-, or 4-value CSS shorthand into <see cref="CssEdgeInsets"/>.</summary>
    public static bool TryParse(ReadOnlySpan<char> input, out CssEdgeInsets insets)
    {
        insets = default;
        var span = input.Trim();
        if (span.IsEmpty) return false;

        Span<CssLength> parts = stackalloc CssLength[4];
        var count = 0;
        var pos = 0;

        while (pos < span.Length)
        {
            CssLength.SkipWs(span, ref pos);
            if (pos >= span.Length) break;
            if (count == 4) return false;

            var tokenStart = pos;
            var parenDepth = 0;
            while (pos < span.Length)
            {
                var c = span[pos];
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
            if (!CssLength.TryParse(span.Slice(tokenStart, pos - tokenStart), out parts[count]))
            {
                return false;
            }
            count++;
        }

        switch (count)
        {
            case 1:
                insets = All(parts[0]);
                return true;
            case 2:
                insets = Symmetric(parts[0], parts[1]);
                return true;
            case 3:
                insets = new CssEdgeInsets(parts[0], parts[1], parts[2], parts[1]);
                return true;
            case 4:
                insets = new CssEdgeInsets(parts[0], parts[1], parts[2], parts[3]);
                return true;
            default:
                return false;
        }
    }
}

/// <summary>
/// Zero-allocation CSS Color parser supporting hex (<c>#RGB</c>, <c>#RGBA</c>, <c>#RRGGBB</c>, <c>#RRGGBBAA</c>),
/// <c>rgb()</c>, <c>rgba()</c>, <c>hsl()</c>, <c>hsla()</c> (both CSS Color 3 comma and CSS Color 4 space/slash forms),
/// and standard CSS named colors.
/// </summary>
internal static class CssColorParser
{
    public static bool TryParse(ReadOnlySpan<char> input, out ColorRgba color)
    {
        color = default;
        var span = input.Trim();
        if (span.IsEmpty) return false;

        if (span[0] == '#')
        {
            return TryParseHex(span, out color);
        }

        var parenIdx = span.IndexOf('(');
        if (parenIdx > 0)
        {
            if (span[^1] != ')') return false;
            var fn = span.Slice(0, parenIdx).Trim();
            var args = span.Slice(parenIdx + 1, span.Length - parenIdx - 2).Trim();

            if (fn.Equals("rgb", StringComparison.OrdinalIgnoreCase) ||
                fn.Equals("rgba", StringComparison.OrdinalIgnoreCase))
            {
                return TryParseRgbFunction(args, out color);
            }

            if (fn.Equals("hsl", StringComparison.OrdinalIgnoreCase) ||
                fn.Equals("hsla", StringComparison.OrdinalIgnoreCase))
            {
                return TryParseHslFunction(args, out color);
            }

            return false;
        }

        return TryParseNamed(span, out color);
    }

    public static bool TryParseHex(ReadOnlySpan<char> hex, out ColorRgba color)
    {
        color = default;
        if (hex.StartsWith("#")) hex = hex[1..];

        if (hex.Length == 3 || hex.Length == 4)
        {
            if (!TryHexNibble(hex[0], out var r) ||
                !TryHexNibble(hex[1], out var g) ||
                !TryHexNibble(hex[2], out var b))
            {
                return false;
            }

            byte a = 255;
            if (hex.Length == 4)
            {
                if (!TryHexNibble(hex[3], out var aNibble)) return false;
                a = (byte)((aNibble << 4) | aNibble);
            }

            color = new ColorRgba((byte)((r << 4) | r), (byte)((g << 4) | g), (byte)((b << 4) | b), a);
            return true;
        }

        if (hex.Length == 6 || hex.Length == 8)
        {
            if (!TryHexByte(hex[0], hex[1], out var r) ||
                !TryHexByte(hex[2], hex[3], out var g) ||
                !TryHexByte(hex[4], hex[5], out var b))
            {
                return false;
            }

            byte a = 255;
            if (hex.Length == 8 && !TryHexByte(hex[6], hex[7], out a))
            {
                return false;
            }

            color = new ColorRgba(r, g, b, a);
            return true;
        }

        return false;
    }

    private static bool TryParseRgbFunction(ReadOnlySpan<char> args, out ColorRgba color)
    {
        color = default;
        if (args.IsEmpty) return false;

        var pos = 0;
        if (!TryReadRgbChannel(args, ref pos, out var r)) return false;

        var commaMode = ConsumeDelimiter(args, ref pos, allowComma: true, out var usedComma);
        if (!commaMode) return false;

        if (!TryReadRgbChannel(args, ref pos, out var g)) return false;
        if (!ConsumeExactSeparator(args, ref pos, usedComma)) return false;

        if (!TryReadRgbChannel(args, ref pos, out var b)) return false;

        byte a = 255;
        CssLength.SkipWs(args, ref pos);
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

            CssLength.SkipWs(args, ref pos);
            if (!TryReadAlphaChannel(args, ref pos, out a)) return false;
            CssLength.SkipWs(args, ref pos);
            if (pos != args.Length) return false;
        }

        color = new ColorRgba(r, g, b, a);
        return true;
    }

    private static bool TryParseHslFunction(ReadOnlySpan<char> args, out ColorRgba color)
    {
        color = default;
        if (args.IsEmpty) return false;

        var pos = 0;
        if (!TryReadHueAngleDegrees(args, ref pos, out var h)) return false;

        if (!ConsumeDelimiter(args, ref pos, allowComma: true, out var usedComma)) return false;

        if (!TryReadPercentage(args, ref pos, out var s)) return false;
        if (!ConsumeExactSeparator(args, ref pos, usedComma)) return false;

        if (!TryReadPercentage(args, ref pos, out var l)) return false;

        var alpha = 1f;
        CssLength.SkipWs(args, ref pos);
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

            CssLength.SkipWs(args, ref pos);
            if (!TryReadAlphaFloat(args, ref pos, out alpha)) return false;
            CssLength.SkipWs(args, ref pos);
            if (pos != args.Length) return false;
        }

        color = ColorRgba.FromHsl(h, s, l, alpha);
        return true;
    }

    private static bool TryReadRgbChannel(ReadOnlySpan<char> s, ref int pos, out byte channel)
    {
        channel = 0;
        CssLength.SkipWs(s, ref pos);
        if (!CssLength.TryReadNumber(s, ref pos, out var num)) return false;

        if (pos < s.Length && s[pos] == '%')
        {
            pos++;
            var scaled = Math.Clamp(num, 0f, 100f) * 0.01f * 255f;
            channel = (byte)Math.Clamp(MathF.Round(scaled, MidpointRounding.AwayFromZero), 0f, 255f);
            return true;
        }

        channel = (byte)Math.Clamp(MathF.Round(num, MidpointRounding.AwayFromZero), 0f, 255f);
        return true;
    }

    private static bool TryReadAlphaChannel(ReadOnlySpan<char> s, ref int pos, out byte alphaByte)
    {
        alphaByte = 255;
        if (!TryReadAlphaFloat(s, ref pos, out var alpha)) return false;
        alphaByte = (byte)Math.Clamp(MathF.Round(alpha * 255f, MidpointRounding.AwayFromZero), 0f, 255f);
        return true;
    }

    private static bool TryReadAlphaFloat(ReadOnlySpan<char> s, ref int pos, out float alpha)
    {
        alpha = 1f;
        CssLength.SkipWs(s, ref pos);
        if (!CssLength.TryReadNumber(s, ref pos, out var num)) return false;

        if (pos < s.Length && s[pos] == '%')
        {
            pos++;
            alpha = Math.Clamp(num * 0.01f, 0f, 1f);
            return true;
        }

        alpha = Math.Clamp(num, 0f, 1f);
        return true;
    }

    private static bool TryReadHueAngleDegrees(ReadOnlySpan<char> s, ref int pos, out float degrees)
    {
        degrees = 0f;
        CssLength.SkipWs(s, ref pos);
        if (!CssLength.TryReadNumber(s, ref pos, out var num) || !float.IsFinite(num)) return false;

        var unitStart = pos;
        while (pos < s.Length && char.IsLetter(s[pos])) pos++;

        double degDouble;
        if (pos == unitStart)
        {
            degDouble = num;
        }
        else
        {
            var unit = s.Slice(unitStart, pos - unitStart);
            if (unit.Equals("deg", StringComparison.OrdinalIgnoreCase))
            {
                degDouble = num;
            }
            else if (unit.Equals("rad", StringComparison.OrdinalIgnoreCase))
            {
                degDouble = (double)num * (180.0 / Math.PI);
            }
            else if (unit.Equals("grad", StringComparison.OrdinalIgnoreCase))
            {
                degDouble = (double)num * 0.9;
            }
            else if (unit.Equals("turn", StringComparison.OrdinalIgnoreCase))
            {
                degDouble = (double)num * 360.0;
            }
            else
            {
                return false;
            }
        }

        if (!double.IsFinite(degDouble)) return false;
        var wrapped = degDouble % 360.0;
        if (wrapped < 0.0) wrapped += 360.0;
        degrees = (float)wrapped;
        return true;
    }

    private static bool TryReadPercentage(ReadOnlySpan<char> s, ref int pos, out float percent)
    {
        percent = 0f;
        CssLength.SkipWs(s, ref pos);
        if (!CssLength.TryReadNumber(s, ref pos, out var num)) return false;
        if (pos >= s.Length || s[pos] != '%') return false;
        pos++;
        percent = num;
        return true;
    }

    private static bool ConsumeDelimiter(ReadOnlySpan<char> s, ref int pos, bool allowComma, out bool usedComma)
    {
        usedComma = false;
        var hadWs = CssLength.SkipWs(s, ref pos);
        if (pos >= s.Length) return false;

        if (allowComma && s[pos] == ',')
        {
            pos++;
            CssLength.SkipWs(s, ref pos);
            usedComma = true;
            return pos < s.Length;
        }

        return hadWs;
    }

    private static bool ConsumeExactSeparator(ReadOnlySpan<char> s, ref int pos, bool requireComma)
    {
        var hadWs = CssLength.SkipWs(s, ref pos);
        if (pos >= s.Length) return false;

        if (requireComma)
        {
            if (s[pos] != ',') return false;
            pos++;
            CssLength.SkipWs(s, ref pos);
            return pos < s.Length;
        }

        if (s[pos] == ',') return false;
        return hadWs;
    }

    private static bool TryParseNamed(ReadOnlySpan<char> name, out ColorRgba color)
    {
        if (name.Equals("transparent", StringComparison.OrdinalIgnoreCase)) { color = new(0, 0, 0, 0); return true; }
        if (name.Equals("black", StringComparison.OrdinalIgnoreCase)) { color = new(0, 0, 0, 255); return true; }
        if (name.Equals("white", StringComparison.OrdinalIgnoreCase)) { color = new(255, 255, 255, 255); return true; }
        if (name.Equals("red", StringComparison.OrdinalIgnoreCase)) { color = new(255, 0, 0, 255); return true; }
        if (name.Equals("green", StringComparison.OrdinalIgnoreCase)) { color = new(0, 128, 0, 255); return true; }
        if (name.Equals("lime", StringComparison.OrdinalIgnoreCase)) { color = new(0, 255, 0, 255); return true; }
        if (name.Equals("blue", StringComparison.OrdinalIgnoreCase)) { color = new(0, 0, 255, 255); return true; }
        if (name.Equals("yellow", StringComparison.OrdinalIgnoreCase)) { color = new(255, 255, 0, 255); return true; }
        if (name.Equals("cyan", StringComparison.OrdinalIgnoreCase) || name.Equals("aqua", StringComparison.OrdinalIgnoreCase)) { color = new(0, 255, 255, 255); return true; }
        if (name.Equals("magenta", StringComparison.OrdinalIgnoreCase) || name.Equals("fuchsia", StringComparison.OrdinalIgnoreCase)) { color = new(255, 0, 255, 255); return true; }
        if (name.Equals("gray", StringComparison.OrdinalIgnoreCase) || name.Equals("grey", StringComparison.OrdinalIgnoreCase)) { color = new(128, 128, 128, 255); return true; }
        if (name.Equals("silver", StringComparison.OrdinalIgnoreCase)) { color = new(192, 192, 192, 255); return true; }
        if (name.Equals("maroon", StringComparison.OrdinalIgnoreCase)) { color = new(128, 0, 0, 255); return true; }
        if (name.Equals("olive", StringComparison.OrdinalIgnoreCase)) { color = new(128, 128, 0, 255); return true; }
        if (name.Equals("teal", StringComparison.OrdinalIgnoreCase)) { color = new(0, 128, 128, 255); return true; }
        if (name.Equals("navy", StringComparison.OrdinalIgnoreCase)) { color = new(0, 0, 128, 255); return true; }
        if (name.Equals("purple", StringComparison.OrdinalIgnoreCase)) { color = new(128, 0, 128, 255); return true; }
        if (name.Equals("orange", StringComparison.OrdinalIgnoreCase)) { color = new(255, 165, 0, 255); return true; }

        color = default;
        return false;
    }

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
