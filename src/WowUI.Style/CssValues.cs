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
    Calc = 5,
    /// <summary>1% of viewport width (<c>vw</c>).</summary>
    Vw = 6,
    /// <summary>1% of viewport height (<c>vh</c>).</summary>
    Vh = 7,
    /// <summary>1% of the smaller viewport dimension (<c>vmin</c>).</summary>
    Vmin = 8,
    /// <summary>1% of the larger viewport dimension (<c>vmax</c>).</summary>
    Vmax = 9,
    /// <summary>General CSS math expression (<c>min()</c>, <c>max()</c>, <c>clamp()</c>, or viewport-mixed <c>calc()</c>).</summary>
    MathExpr = 10
}

/// <summary>
/// Context providing containing block, font-size, and viewport reference values for resolving relative CSS lengths.
/// </summary>
public readonly record struct CssLengthContext(
    float ContainingBlockSize,
    float ElementFontSize,
    float ParentFontSize,
    float RootFontSize,
    float ViewportWidth = 0f,
    float ViewportHeight = 0f)
{
    /// <summary>Default resolution context with zero containing block and default 14px font sizes.</summary>
    public static CssLengthContext Default => new(
        ContainingBlockSize: 0f,
        ElementFontSize: NodeVisualStyle.Default.FontSize,
        ParentFontSize: NodeVisualStyle.Default.FontSize,
        RootFontSize: NodeVisualStyle.Default.FontSize);
}

/// <summary>
/// Thread-safe static registry of immutable <see cref="CssMathExpression"/> ASTs indexed by integer handle
/// so <see cref="CssLength"/> remains an <c>unmanaged</c> zero-GC-barrier struct.
/// </summary>
internal static class CssMathExpressionRegistry
{
    private static readonly Lock s_lock = new();
    private static CssMathExpression[] s_entries = new CssMathExpression[32];
    private static int s_count;

    public static int Register(CssMathExpression expr)
    {
        lock (s_lock)
        {
            var id = ++s_count; // 1-based; 0 = none
            if (id >= s_entries.Length)
            {
                var next = new CssMathExpression[s_entries.Length * 2];
                Array.Copy(s_entries, next, s_entries.Length);
                s_entries = next;
            }
            s_entries[id] = expr;
            return id;
        }
    }

    public static CssMathExpression? Resolve(int id)
    {
        var arr = s_entries;
        return (uint)id < (uint)arr.Length ? arr[id] : null;
    }
}

/// <summary>
/// Immutable, zero-allocation-at-evaluation-time AST node for CSS <c>min()</c>, <c>max()</c>, <c>clamp()</c>,
/// and viewport-unit <c>calc()</c> expressions.
/// </summary>
internal sealed class CssMathExpression
{
    internal enum NodeKind : byte
    {
        Linear = 0,
        Min = 1,
        Max = 2,
        Clamp = 3,
        Add = 4,
        Sub = 5,
        Mul = 6,
        Div = 7
    }

    public readonly NodeKind Kind;
    public readonly float Px, Percent, Em, Rem, Vw, Vh, Vmin, Vmax;
    public readonly float Scalar;
    public readonly bool IsScalar;
    public readonly CssMathExpression? Left;
    public readonly CssMathExpression? Right;
    public readonly CssMathExpression? Third;
    public readonly CssMathExpression[]? Args;
    public readonly bool UsesPercent;
    public readonly bool UsesEm;
    public readonly bool UsesRem;
    public readonly bool UsesViewport;

    public CssMathExpression(float px, float percent, float em, float rem, float vw, float vh, float vmin, float vmax, bool isScalar = false, float scalar = 0f)
    {
        Kind = NodeKind.Linear;
        Px = px; Percent = percent; Em = em; Rem = rem;
        Vw = vw; Vh = vh; Vmin = vmin; Vmax = vmax;
        IsScalar = isScalar; Scalar = scalar;
        UsesPercent = percent != 0f;
        UsesEm = em != 0f;
        UsesRem = rem != 0f;
        UsesViewport = vw != 0f || vh != 0f || vmin != 0f || vmax != 0f;
    }

    public CssMathExpression(NodeKind kind, CssMathExpression[] args)
    {
        Kind = kind;
        Args = args;
        for (var i = 0; i < args.Length; i++)
        {
            UsesPercent |= args[i].UsesPercent;
            UsesEm |= args[i].UsesEm;
            UsesRem |= args[i].UsesRem;
            UsesViewport |= args[i].UsesViewport;
        }
    }

    public CssMathExpression(CssMathExpression minExpr, CssMathExpression prefExpr, CssMathExpression maxExpr)
    {
        Kind = NodeKind.Clamp;
        Left = minExpr;
        Right = prefExpr;
        Third = maxExpr;
        UsesPercent = minExpr.UsesPercent | prefExpr.UsesPercent | maxExpr.UsesPercent;
        UsesEm = minExpr.UsesEm | prefExpr.UsesEm | maxExpr.UsesEm;
        UsesRem = minExpr.UsesRem | prefExpr.UsesRem | maxExpr.UsesRem;
        UsesViewport = minExpr.UsesViewport | prefExpr.UsesViewport | maxExpr.UsesViewport;
    }

    public CssMathExpression(NodeKind kind, CssMathExpression left, CssMathExpression right)
    {
        Kind = kind;
        Left = left;
        Right = right;
        IsScalar = left.IsScalar && right.IsScalar;
        UsesPercent = left.UsesPercent | right.UsesPercent;
        UsesEm = left.UsesEm | right.UsesEm;
        UsesRem = left.UsesRem | right.UsesRem;
        UsesViewport = left.UsesViewport | right.UsesViewport;
    }

    public float Evaluate(in CssLengthContext ctx, bool forFontSize)
    {
        switch (Kind)
        {
            case NodeKind.Linear:
            {
                if (IsScalar) return Scalar;
                var emBasis = forFontSize ? ctx.ParentFontSize : ctx.ElementFontSize;
                var pctBasis = forFontSize ? ctx.ParentFontSize : ctx.ContainingBlockSize;
                var result = Px
                    + (Percent * pctBasis) * 0.01f
                    + Em * emBasis
                    + Rem * ctx.RootFontSize;
                if (UsesViewport)
                {
                    result += (Vw * ctx.ViewportWidth) * 0.01f
                        + (Vh * ctx.ViewportHeight) * 0.01f
                        + (Vmin * MathF.Min(ctx.ViewportWidth, ctx.ViewportHeight)) * 0.01f
                        + (Vmax * MathF.Max(ctx.ViewportWidth, ctx.ViewportHeight)) * 0.01f;
                }
                return result;
            }
            case NodeKind.Min:
            {
                var best = Args![0].Evaluate(in ctx, forFontSize);
                for (var i = 1; i < Args.Length; i++)
                {
                    var v = Args[i].Evaluate(in ctx, forFontSize);
                    if (v < best) best = v;
                }
                return best;
            }
            case NodeKind.Max:
            {
                var best = Args![0].Evaluate(in ctx, forFontSize);
                for (var i = 1; i < Args.Length; i++)
                {
                    var v = Args[i].Evaluate(in ctx, forFontSize);
                    if (v > best) best = v;
                }
                return best;
            }
            case NodeKind.Clamp:
            {
                var minV = Left!.Evaluate(in ctx, forFontSize);
                var prefV = Right!.Evaluate(in ctx, forFontSize);
                var maxV = Third!.Evaluate(in ctx, forFontSize);
                return MathF.Max(minV, MathF.Min(prefV, maxV));
            }
            case NodeKind.Add:
                return Left!.Evaluate(in ctx, forFontSize) + Right!.Evaluate(in ctx, forFontSize);
            case NodeKind.Sub:
                return Left!.Evaluate(in ctx, forFontSize) - Right!.Evaluate(in ctx, forFontSize);
            case NodeKind.Mul:
                return Left!.Evaluate(in ctx, forFontSize) * Right!.Evaluate(in ctx, forFontSize);
            case NodeKind.Div:
            {
                var denom = Right!.Evaluate(in ctx, forFontSize);
                return denom == 0f ? 0f : Left!.Evaluate(in ctx, forFontSize) / denom;
            }
            default:
                return 0f;
        }
    }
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

    private readonly int _exprId;

    private CssLength(CssLengthUnit unit, float px, float percent, float em, float rem, int exprId = 0)
    {
        Unit = unit;
        PxValue = px;
        PercentValue = percent;
        EmValue = em;
        RemValue = rem;
        _exprId = exprId;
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

    /// <summary>Scalar value for single-unit lengths (<c>0</c> for <c>auto</c>, <c>calc()</c>, and math expressions).</summary>
    public float Value => Unit switch
    {
        CssLengthUnit.Px => PxValue,
        CssLengthUnit.Percent => PercentValue,
        CssLengthUnit.Em => EmValue,
        CssLengthUnit.Rem => RemValue,
        CssLengthUnit.Vw or CssLengthUnit.Vh or CssLengthUnit.Vmin or CssLengthUnit.Vmax => PxValue,
        _ => 0f
    };

    /// <summary>True when this length is <c>auto</c>.</summary>
    public bool IsAuto => Unit == CssLengthUnit.Auto;

    /// <summary>True when resolution depends only on fixed pixel values (no %, em, rem, viewport, or auto).</summary>
    public bool IsAbsolutePx => Unit == CssLengthUnit.Px
        || (Unit == CssLengthUnit.Calc && PercentValue == 0f && EmValue == 0f && RemValue == 0f)
        || (Unit == CssLengthUnit.MathExpr && CssMathExpressionRegistry.Resolve(_exprId) is { UsesPercent: false, UsesEm: false, UsesRem: false, UsesViewport: false });

    /// <summary>True when resolution depends on containing block / parent percentage basis.</summary>
    public bool UsesPercent => Unit == CssLengthUnit.Percent
        || (Unit == CssLengthUnit.Calc && PercentValue != 0f)
        || (Unit == CssLengthUnit.MathExpr && (CssMathExpressionRegistry.Resolve(_exprId)?.UsesPercent ?? false));

    /// <summary>True when resolution depends on <c>em</c>.</summary>
    public bool UsesEm => Unit == CssLengthUnit.Em
        || (Unit == CssLengthUnit.Calc && EmValue != 0f)
        || (Unit == CssLengthUnit.MathExpr && (CssMathExpressionRegistry.Resolve(_exprId)?.UsesEm ?? false));

    /// <summary>True when resolution depends on <c>rem</c>.</summary>
    public bool UsesRem => Unit == CssLengthUnit.Rem
        || (Unit == CssLengthUnit.Calc && RemValue != 0f)
        || (Unit == CssLengthUnit.MathExpr && (CssMathExpressionRegistry.Resolve(_exprId)?.UsesRem ?? false));

    /// <summary>True when resolution depends on viewport dimensions (<c>vw</c>/<c>vh</c>/<c>vmin</c>/<c>vmax</c>).</summary>
    public bool UsesViewport => Unit is CssLengthUnit.Vw or CssLengthUnit.Vh or CssLengthUnit.Vmin or CssLengthUnit.Vmax
        || (Unit == CssLengthUnit.MathExpr && (CssMathExpressionRegistry.Resolve(_exprId)?.UsesViewport ?? false));

    /// <summary>Creates an absolute pixel length.</summary>
    public static CssLength Px(float value) => new(CssLengthUnit.Px, value, 0f, 0f, 0f);

    /// <summary>Creates a percentage length (e.g. <c>50f</c> for <c>50%</c>).</summary>
    public static CssLength Percent(float value) => new(CssLengthUnit.Percent, 0f, value, 0f, 0f);

    /// <summary>Creates an <c>em</c> length relative to font size.</summary>
    public static CssLength Em(float value) => new(CssLengthUnit.Em, 0f, 0f, value, 0f);

    /// <summary>Creates a <c>rem</c> length relative to root font size.</summary>
    public static CssLength Rem(float value) => new(CssLengthUnit.Rem, 0f, 0f, 0f, value);

    /// <summary>Creates a viewport-width length (<c>1vw</c> = 1% of viewport width).</summary>
    public static CssLength Vw(float value) => new(CssLengthUnit.Vw, value, 0f, 0f, 0f);

    /// <summary>Creates a viewport-height length (<c>1vh</c> = 1% of viewport height).</summary>
    public static CssLength Vh(float value) => new(CssLengthUnit.Vh, value, 0f, 0f, 0f);

    /// <summary>Creates a <c>vmin</c> length (1% of smaller viewport dimension).</summary>
    public static CssLength Vmin(float value) => new(CssLengthUnit.Vmin, value, 0f, 0f, 0f);

    /// <summary>Creates a <c>vmax</c> length (1% of larger viewport dimension).</summary>
    public static CssLength Vmax(float value) => new(CssLengthUnit.Vmax, value, 0f, 0f, 0f);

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
            CssLengthUnit.Vw => (PxValue * ctx.ViewportWidth) * 0.01f,
            CssLengthUnit.Vh => (PxValue * ctx.ViewportHeight) * 0.01f,
            CssLengthUnit.Vmin => (PxValue * MathF.Min(ctx.ViewportWidth, ctx.ViewportHeight)) * 0.01f,
            CssLengthUnit.Vmax => (PxValue * MathF.Max(ctx.ViewportWidth, ctx.ViewportHeight)) * 0.01f,
            CssLengthUnit.Calc => PxValue
                + (PercentValue * percentBasis) / 100f
                + EmValue * emBasis
                + RemValue * ctx.RootFontSize,
            CssLengthUnit.MathExpr => CssMathExpressionRegistry.Resolve(_exprId) is { } expr ? expr.Evaluate(in ctx, forFontSize) : 0f,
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

        if (span.Length >= 5 && span[^1] == ')' &&
            (span.StartsWith("calc(", StringComparison.OrdinalIgnoreCase) ||
             span.StartsWith("min(", StringComparison.OrdinalIgnoreCase) ||
             span.StartsWith("max(", StringComparison.OrdinalIgnoreCase) ||
             span.StartsWith("clamp(", StringComparison.OrdinalIgnoreCase)))
        {
            if (span.StartsWith("calc(", StringComparison.OrdinalIgnoreCase))
            {
                var inner = span.Slice(5, span.Length - 6);
                var pos = 0;
                if (TryParseCalcExpr(inner, ref pos, out var calcVal))
                {
                    SkipWs(inner, ref pos);
                    if (pos == inner.Length)
                    {
                        if (calcVal.IsScalar)
                        {
                            if (calcVal.Scalar != 0f) return false;
                            length = Calc(0f, 0f, 0f, 0f);
                            return true;
                        }
                        if (IsFinite(calcVal.Px) && IsFinite(calcVal.Percent) && IsFinite(calcVal.Em) && IsFinite(calcVal.Rem))
                        {
                            length = Calc(calcVal.Px, calcVal.Percent, calcVal.Em, calcVal.Rem);
                            return true;
                        }
                    }
                }
            }

            // General CSS math expression AST supporting min(), max(), clamp(), and viewport-unit calc()
            var mPos = 0;
            if (TryParseMathExpr(span, ref mPos, out var ast, depth: 0) && ast is not null && !ast.IsScalar)
            {
                SkipWs(span, ref mPos);
                if (mPos == span.Length)
                {
                    length = new CssLength(CssLengthUnit.MathExpr, 0f, 0f, 0f, 0f, CssMathExpressionRegistry.Register(ast));
                    return true;
                }
            }
            return false;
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

        if (unitSpan.Equals("px", StringComparison.OrdinalIgnoreCase)) { length = Px(num); return true; }
        if (unitSpan.Equals("%", StringComparison.Ordinal)) { length = Percent(num); return true; }
        if (unitSpan.Equals("em", StringComparison.OrdinalIgnoreCase)) { length = Em(num); return true; }
        if (unitSpan.Equals("rem", StringComparison.OrdinalIgnoreCase)) { length = Rem(num); return true; }
        if (unitSpan.Equals("vw", StringComparison.OrdinalIgnoreCase)) { length = Vw(num); return true; }
        if (unitSpan.Equals("vh", StringComparison.OrdinalIgnoreCase)) { length = Vh(num); return true; }
        if (unitSpan.Equals("vmin", StringComparison.OrdinalIgnoreCase)) { length = Vmin(num); return true; }
        if (unitSpan.Equals("vmax", StringComparison.OrdinalIgnoreCase)) { length = Vmax(num); return true; }

        return false;
    }

    private static bool TryParseMathExpr(ReadOnlySpan<char> s, ref int pos, out CssMathExpression? node, int depth)
    {
        node = null;
        if (depth > MaxCalcRecursionDepth) return false;
        if (!TryParseMathTerm(s, ref pos, out node, depth) || node is null) return false;

        while (true)
        {
            var beforeWs = pos;
            var hadLeadingWs = SkipWs(s, ref pos);
            if (pos >= s.Length) break;

            var op = s[pos];
            if (op != '+' && op != '-') { pos = beforeWs; break; }
            if (!hadLeadingWs || pos + 1 >= s.Length || !char.IsWhiteSpace(s[pos + 1])) return false;

            pos++;
            SkipWs(s, ref pos);
            if (!TryParseMathTerm(s, ref pos, out var rhs, depth) || rhs is null) return false;
            if (node.IsScalar != rhs.IsScalar) return false;
            node = new CssMathExpression(op == '+' ? CssMathExpression.NodeKind.Add : CssMathExpression.NodeKind.Sub, node, rhs);
        }

        return true;
    }

    private static bool TryParseMathTerm(ReadOnlySpan<char> s, ref int pos, out CssMathExpression? node, int depth)
    {
        node = null;
        if (!TryParseMathFactor(s, ref pos, out node, depth) || node is null) return false;

        while (true)
        {
            var saved = pos;
            SkipWs(s, ref pos);
            if (pos >= s.Length) { pos = saved; break; }
            var op = s[pos];
            if (op != '*' && op != '/') { pos = saved; break; }

            pos++;
            SkipWs(s, ref pos);
            if (!TryParseMathFactor(s, ref pos, out var rhs, depth) || rhs is null) return false;

            if (op == '*')
            {
                if (!node.IsScalar && !rhs.IsScalar) return false;
                node = new CssMathExpression(CssMathExpression.NodeKind.Mul, node, rhs);
            }
            else
            {
                if (!rhs.IsScalar || (rhs.Kind == CssMathExpression.NodeKind.Linear && rhs.Scalar == 0f)) return false;
                node = new CssMathExpression(CssMathExpression.NodeKind.Div, node, rhs);
            }
        }

        return true;
    }

    private static bool TryParseMathFactor(ReadOnlySpan<char> s, ref int pos, out CssMathExpression? node, int depth)
    {
        node = null;
        if (depth > MaxCalcRecursionDepth) return false;
        SkipWs(s, ref pos);
        if (pos >= s.Length) return false;

        var negate = false;
        if ((s[pos] == '+' || s[pos] == '-') && pos + 1 < s.Length && (s[pos + 1] == '(' || char.IsLetter(s[pos + 1])))
        {
            negate = s[pos] == '-';
            pos++;
        }

        if (pos < s.Length && s[pos] == '(')
        {
            pos++;
            if (!TryParseMathExpr(s, ref pos, out node, depth + 1) || node is null) return false;
            SkipWs(s, ref pos);
            if (pos >= s.Length || s[pos] != ')') return false;
            pos++;
            if (negate) node = new CssMathExpression(CssMathExpression.NodeKind.Mul, new CssMathExpression(0, 0, 0, 0, 0, 0, 0, 0, isScalar: true, scalar: -1f), node);
            return true;
        }

        if (StartsWithIgnoreCase(s, pos, "calc("))
        {
            pos += 5;
            if (!TryParseMathExpr(s, ref pos, out node, depth + 1) || node is null) return false;
            SkipWs(s, ref pos);
            if (pos >= s.Length || s[pos] != ')') return false;
            pos++;
            if (negate) node = new CssMathExpression(CssMathExpression.NodeKind.Mul, new CssMathExpression(0, 0, 0, 0, 0, 0, 0, 0, isScalar: true, scalar: -1f), node);
            return true;
        }

        if (StartsWithIgnoreCase(s, pos, "min(") || StartsWithIgnoreCase(s, pos, "max("))
        {
            var isMin = s[pos + 1] is 'i' or 'I';
            pos += 4;
            if (!TryParseMathArgList(s, ref pos, out var args, depth + 1) || args.Count < 1) return false;
            node = new CssMathExpression(isMin ? CssMathExpression.NodeKind.Min : CssMathExpression.NodeKind.Max, args.ToArray());
            if (negate) node = new CssMathExpression(CssMathExpression.NodeKind.Mul, new CssMathExpression(0, 0, 0, 0, 0, 0, 0, 0, isScalar: true, scalar: -1f), node);
            return true;
        }

        if (StartsWithIgnoreCase(s, pos, "clamp("))
        {
            pos += 6;
            if (!TryParseMathArgList(s, ref pos, out var args, depth + 1) || args.Count != 3) return false;
            node = new CssMathExpression(args[0], args[1], args[2]);
            if (negate) node = new CssMathExpression(CssMathExpression.NodeKind.Mul, new CssMathExpression(0, 0, 0, 0, 0, 0, 0, 0, isScalar: true, scalar: -1f), node);
            return true;
        }

        if (!TryReadNumber(s, ref pos, out var num)) return false;
        if (negate) num = -num;

        var unitStart = pos;
        if (pos < s.Length && s[pos] == '%') { pos++; }
        else { while (pos < s.Length && char.IsLetter(s[pos])) pos++; }
        var u = s.Slice(unitStart, pos - unitStart);
        if (u.IsEmpty)
        {
            node = new CssMathExpression(0, 0, 0, 0, 0, 0, 0, 0, isScalar: true, scalar: num);
            return true;
        }
        if (u.Equals("px", StringComparison.OrdinalIgnoreCase)) { node = new CssMathExpression(num, 0, 0, 0, 0, 0, 0, 0); return true; }
        if (u.Equals("%", StringComparison.Ordinal)) { node = new CssMathExpression(0, num, 0, 0, 0, 0, 0, 0); return true; }
        if (u.Equals("em", StringComparison.OrdinalIgnoreCase)) { node = new CssMathExpression(0, 0, num, 0, 0, 0, 0, 0); return true; }
        if (u.Equals("rem", StringComparison.OrdinalIgnoreCase)) { node = new CssMathExpression(0, 0, 0, num, 0, 0, 0, 0); return true; }
        if (u.Equals("vw", StringComparison.OrdinalIgnoreCase)) { node = new CssMathExpression(0, 0, 0, 0, num, 0, 0, 0); return true; }
        if (u.Equals("vh", StringComparison.OrdinalIgnoreCase)) { node = new CssMathExpression(0, 0, 0, 0, 0, num, 0, 0); return true; }
        if (u.Equals("vmin", StringComparison.OrdinalIgnoreCase)) { node = new CssMathExpression(0, 0, 0, 0, 0, 0, num, 0); return true; }
        if (u.Equals("vmax", StringComparison.OrdinalIgnoreCase)) { node = new CssMathExpression(0, 0, 0, 0, 0, 0, 0, num); return true; }
        return false;
    }

    private static bool TryParseMathArgList(ReadOnlySpan<char> s, ref int pos, out List<CssMathExpression> args, int depth)
    {
        args = new List<CssMathExpression>(3);
        while (true)
        {
            SkipWs(s, ref pos);
            if (!TryParseMathExpr(s, ref pos, out var arg, depth) || arg is null) return false;
            if (arg.IsScalar && arg.Kind == CssMathExpression.NodeKind.Linear && arg.Scalar == 0f)
            {
                arg = new CssMathExpression(0, 0, 0, 0, 0, 0, 0, 0);
            }
            else if (arg.IsScalar)
            {
                return false;
            }
            args.Add(arg);
            SkipWs(s, ref pos);
            if (pos >= s.Length) return false;
            if (s[pos] == ')') { pos++; return true; }
            if (s[pos] == ',') { pos++; continue; }
            return false;
        }
    }

    private static bool StartsWithIgnoreCase(ReadOnlySpan<char> s, int pos, string literal)
        => pos + literal.Length <= s.Length && s.Slice(pos, literal.Length).Equals(literal.AsSpan(), StringComparison.OrdinalIgnoreCase);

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
    public bool UsesViewport => Top.UsesViewport || Right.UsesViewport || Bottom.UsesViewport || Left.UsesViewport;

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

    /// <summary>Returns true when <paramref name="input"/> is the CSS <c>currentColor</c> keyword.</summary>
    public static bool IsCurrentColor(ReadOnlySpan<char> input)
        => input.Trim().Equals("currentColor", StringComparison.OrdinalIgnoreCase);

    private static readonly Dictionary<string, uint> s_namedColors = BuildNamedColors();

    private static Dictionary<string, uint> BuildNamedColors()
    {
        // W3C CSS Color Module Level 4: transparent + all 148 standard named colors (packed 0xAARRGGBB).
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

    private static bool TryParseNamed(ReadOnlySpan<char> name, out ColorRgba color)
    {
        var lookup = s_namedColors.GetAlternateLookup<ReadOnlySpan<char>>();
        if (lookup.TryGetValue(name, out var argb))
        {
            color = new ColorRgba(
                (byte)((argb >> 16) & 0xFF),
                (byte)((argb >> 8) & 0xFF),
                (byte)(argb & 0xFF),
                (byte)((argb >> 24) & 0xFF));
            return true;
        }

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
