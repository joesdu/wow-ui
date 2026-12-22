using System.Globalization;
using System.Numerics;
using WowUI.Core;

namespace WowUI.Style;

/// <summary>
/// Backing curve representation for a zero-boxing <see cref="CssEasing"/> timing function.
/// </summary>
public enum CssEasingKind : byte
{
    /// <summary>Constant rate <c>f(t) = t</c>.</summary>
    Linear = 0,
    /// <summary>Cubic Bezier curve <c>cubic-bezier(x1, y1, x2, y2)</c> with <c>x1, x2 in [0, 1]</c>.</summary>
    CubicBezier = 1,
    /// <summary>Discontinuous step function <c>steps(count, position)</c>.</summary>
    Steps = 2
}

/// <summary>
/// Jump behavior for <see cref="CssEasingKind.Steps"/> aligned with W3C CSS Easing Functions Level 1.
/// </summary>
public enum CssStepPosition : byte
{
    /// <summary>Holds the starting value until the first interval completes (<c>end</c> / <c>jump-end</c>).</summary>
    JumpEnd = 0,
    /// <summary>Jumps at the start of the first interval (<c>start</c> / <c>jump-start</c>).</summary>
    JumpStart = 1,
    /// <summary>Neither start nor end jumps; requires <c>StepCount &gt;= 2</c> (<c>jump-none</c>).</summary>
    JumpNone = 2,
    /// <summary>Jumps at both the start and end (<c>jump-both</c>).</summary>
    JumpBoth = 3
}

/// <summary>
/// Zero-boxing CSS easing / timing function supporting linear, standard CSS keywords, Ant Design v5 motion presets,
/// arbitrary <c>cubic-bezier(x1, y1, x2, y2)</c> (including overshoot <c>y &lt; 0</c> or <c>y &gt; 1</c>),
/// and <c>steps(n, ...)</c> functions.
/// </summary>
public readonly record struct CssEasing
{
    /// <summary>CSS <c>linear</c> easing (<c>f(t) = t</c>).</summary>
    public static readonly CssEasing Linear = new(CssEasingKind.Linear, 0f, 0f, 1f, 1f, 0, CssStepPosition.JumpEnd);

    /// <summary>CSS <c>ease</c> (<c>cubic-bezier(0.25, 0.1, 0.25, 1.0)</c>).</summary>
    public static readonly CssEasing Ease = new(CssEasingKind.CubicBezier, 0.25f, 0.1f, 0.25f, 1.0f, 0, CssStepPosition.JumpEnd);

    /// <summary>CSS <c>ease-in</c> (<c>cubic-bezier(0.42, 0.0, 1.0, 1.0)</c>).</summary>
    public static readonly CssEasing EaseIn = new(CssEasingKind.CubicBezier, 0.42f, 0.0f, 1.0f, 1.0f, 0, CssStepPosition.JumpEnd);

    /// <summary>CSS <c>ease-out</c> (<c>cubic-bezier(0.0, 0.0, 0.58, 1.0)</c>).</summary>
    public static readonly CssEasing EaseOut = new(CssEasingKind.CubicBezier, 0.0f, 0.0f, 0.58f, 1.0f, 0, CssStepPosition.JumpEnd);

    /// <summary>CSS <c>ease-in-out</c> (<c>cubic-bezier(0.42, 0.0, 0.58, 1.0)</c>).</summary>
    public static readonly CssEasing EaseInOut = new(CssEasingKind.CubicBezier, 0.42f, 0.0f, 0.58f, 1.0f, 0, CssStepPosition.JumpEnd);

    /// <summary>Ant Design v5 <c>motionEaseInOut</c> (<c>cubic-bezier(0.645, 0.045, 0.355, 1.0)</c>).</summary>
    public static readonly CssEasing MotionEaseInOut = new(CssEasingKind.CubicBezier, 0.645f, 0.045f, 0.355f, 1.0f, 0, CssStepPosition.JumpEnd);

    /// <summary>Ant Design v5 <c>motionEaseOut</c> (<c>cubic-bezier(0.215, 0.61, 0.355, 1.0)</c>).</summary>
    public static readonly CssEasing MotionEaseOut = new(CssEasingKind.CubicBezier, 0.215f, 0.61f, 0.355f, 1.0f, 0, CssStepPosition.JumpEnd);

    /// <summary>Ant Design v5 <c>motionEaseOutBack</c> (<c>cubic-bezier(0.12, 0.4, 0.29, 1.46)</c>, overshoots above 1.0).</summary>
    public static readonly CssEasing MotionEaseOutBack = new(CssEasingKind.CubicBezier, 0.12f, 0.4f, 0.29f, 1.46f, 0, CssStepPosition.JumpEnd);

    /// <summary>Ant Design v5 <c>motionEaseInBack</c> (<c>cubic-bezier(0.71, -0.46, 0.88, 0.6)</c>, anticipates below 0.0).</summary>
    public static readonly CssEasing MotionEaseInBack = new(CssEasingKind.CubicBezier, 0.71f, -0.46f, 0.88f, 0.6f, 0, CssStepPosition.JumpEnd);

    /// <summary>Ant Design v5 <c>motionEaseInOutCirc</c> (<c>cubic-bezier(0.78, 0.14, 0.15, 0.86)</c>).</summary>
    public static readonly CssEasing MotionEaseInOutCirc = new(CssEasingKind.CubicBezier, 0.78f, 0.14f, 0.15f, 0.86f, 0, CssStepPosition.JumpEnd);

    /// <summary>Ant Design v5 <c>motionEaseOutCirc</c> (<c>cubic-bezier(0.08, 0.82, 0.17, 1.0)</c>).</summary>
    public static readonly CssEasing MotionEaseOutCirc = new(CssEasingKind.CubicBezier, 0.08f, 0.82f, 0.17f, 1.0f, 0, CssStepPosition.JumpEnd);

    /// <summary>CSS <c>step-start</c> (<c>steps(1, jump-start)</c>).</summary>
    public static readonly CssEasing StepStart = new(CssEasingKind.Steps, 0f, 0f, 0f, 0f, 1, CssStepPosition.JumpStart);

    /// <summary>CSS <c>step-end</c> (<c>steps(1, jump-end)</c>).</summary>
    public static readonly CssEasing StepEnd = new(CssEasingKind.Steps, 0f, 0f, 0f, 0f, 1, CssStepPosition.JumpEnd);

    private CssEasing(
        CssEasingKind kind,
        float x1,
        float y1,
        float x2,
        float y2,
        int stepCount,
        CssStepPosition stepPosition)
    {
        Kind = kind;
        X1 = x1;
        Y1 = y1;
        X2 = x2;
        Y2 = y2;
        StepCount = stepCount;
        StepPosition = stepPosition;
    }

    /// <summary>Timing function category.</summary>
    public CssEasingKind Kind { get; }

    /// <summary>First control point X coordinate in <c>[0, 1]</c> (for <see cref="CssEasingKind.CubicBezier"/>).</summary>
    public float X1 { get; }

    /// <summary>First control point Y coordinate (may be outside <c>[0, 1]</c> for anticipation/overshoot).</summary>
    public float Y1 { get; }

    /// <summary>Second control point X coordinate in <c>[0, 1]</c> (for <see cref="CssEasingKind.CubicBezier"/>).</summary>
    public float X2 { get; }

    /// <summary>Second control point Y coordinate (may be outside <c>[0, 1]</c> for anticipation/overshoot).</summary>
    public float Y2 { get; }

    /// <summary>Discrete step interval count (for <see cref="CssEasingKind.Steps"/>).</summary>
    public int StepCount { get; }

    /// <summary>Jump boundary mode (for <see cref="CssEasingKind.Steps"/>).</summary>
    public CssStepPosition StepPosition { get; }

    /// <summary>Creates an arbitrary CSS <c>cubic-bezier(x1, y1, x2, y2)</c> easing curve.</summary>
    public static CssEasing CubicBezier(float x1, float y1, float x2, float y2)
    {
        if (!float.IsFinite(x1) || x1 < 0f || x1 > 1f)
        {
            throw new ArgumentOutOfRangeException(nameof(x1), x1, "Cubic Bezier x1 must be a finite value in [0, 1].");
        }
        if (!float.IsFinite(x2) || x2 < 0f || x2 > 1f)
        {
            throw new ArgumentOutOfRangeException(nameof(x2), x2, "Cubic Bezier x2 must be a finite value in [0, 1].");
        }
        if (!float.IsFinite(y1))
        {
            throw new ArgumentOutOfRangeException(nameof(y1), y1, "Cubic Bezier y1 must be finite.");
        }
        if (!float.IsFinite(y2))
        {
            throw new ArgumentOutOfRangeException(nameof(y2), y2, "Cubic Bezier y2 must be finite.");
        }

        if (x1 == y1 && x2 == y2)
        {
            return Linear;
        }

        return new CssEasing(CssEasingKind.CubicBezier, x1, y1, x2, y2, 0, CssStepPosition.JumpEnd);
    }

    /// <summary>Creates a discrete CSS <c>steps(count, jumpStart)</c> easing function.</summary>
    public static CssEasing Steps(int count, bool jumpStart = false)
        => Steps(count, jumpStart ? CssStepPosition.JumpStart : CssStepPosition.JumpEnd);

    /// <summary>Creates a discrete CSS <c>steps(count, position)</c> easing function.</summary>
    public static CssEasing Steps(int count, CssStepPosition position)
    {
        if (count < 1)
        {
            throw new ArgumentOutOfRangeException(nameof(count), count, "Steps count must be >= 1.");
        }
        if (position == CssStepPosition.JumpNone && count < 2)
        {
            throw new ArgumentOutOfRangeException(nameof(count), count, "Steps count must be >= 2 when using jump-none.");
        }

        return new CssEasing(CssEasingKind.Steps, 0f, 0f, 0f, 0f, count, position);
    }

    /// <summary>
    /// Evaluates the easing function at normalized progress <paramref name="t"/> in <c>[0, 1]</c>.
    /// Cubic Bezier curves with <c>y &lt; 0</c> or <c>y &gt; 1</c> intentionally preserve overshoot/undershoot.
    /// </summary>
    public float Evaluate(float t) => Evaluate(t, beforeFlag: false);

    /// <summary>
    /// Evaluates the easing function at normalized progress <paramref name="t"/> with CSS Easing Level 1
    /// <paramref name="beforeFlag"/> semantics (used for step functions during backwards fill).
    /// </summary>
    public float Evaluate(float t, bool beforeFlag)
    {
        if (float.IsNaN(t))
        {
            return 0f;
        }

        return Kind switch
        {
            CssEasingKind.Linear => Math.Clamp(t, 0f, 1f),
            CssEasingKind.CubicBezier => EvaluateCubicBezier(t),
            CssEasingKind.Steps => EvaluateSteps(t, beforeFlag),
            _ => Math.Clamp(t, 0f, 1f)
        };
    }

    private float EvaluateCubicBezier(float t)
    {
        if (t <= 0f) return 0f;
        if (t >= 1f) return 1f;
        if (X1 == Y1 && X2 == Y2) return t;

        var cx = 3.0 * X1;
        var bx = 3.0 * (X2 - X1) - cx;
        var ax = 1.0 - cx - bx;

        var cy = 3.0 * Y1;
        var by = 3.0 * (Y2 - Y1) - cy;
        var ay = 1.0 - cy - by;

        // Solve Bx(u) = targetX using safeguarded Newton-Raphson with guaranteed bisection fallback.
        double targetX = t;
        var lo = 0.0;
        var hi = 1.0;
        var u = targetX;
        const double tolerance = 1e-7;

        for (var iter = 0; iter < 12; iter++)
        {
            var x = ((ax * u + bx) * u + cx) * u;
            var err = x - targetX;
            if (Math.Abs(err) <= tolerance)
            {
                return (float)(((ay * u + by) * u + cy) * u);
            }

            if (err < 0.0) lo = u;
            else hi = u;

            var dx = (3.0 * ax * u + 2.0 * bx) * u + cx;
            if (Math.Abs(dx) > 1e-6)
            {
                var next = u - err / dx;
                u = next > lo && next < hi ? next : 0.5 * (lo + hi);
            }
            else
            {
                u = 0.5 * (lo + hi);
            }
        }

        // Bisection refinement guarantees <= 1e-7 accuracy even when slope vanishes near endpoints.
        for (var iter = 0; iter < 24 && (hi - lo) > tolerance; iter++)
        {
            var x = ((ax * u + bx) * u + cx) * u;
            var err = x - targetX;
            if (Math.Abs(err) <= tolerance) break;
            if (err < 0.0) lo = u;
            else hi = u;
            u = 0.5 * (lo + hi);
        }

        return (float)(((ay * u + by) * u + cy) * u);
    }

    private float EvaluateSteps(float t, bool beforeFlag)
    {
        if (float.IsNegativeInfinity(t)) return 0f;
        if (float.IsPositiveInfinity(t)) return 1f;

        var steps = (long)Math.Max(1, StepCount);
        var scaled = (double)t * steps;
        var currentStep = (long)Math.Floor(scaled);

        if (StepPosition is CssStepPosition.JumpStart or CssStepPosition.JumpBoth)
        {
            currentStep += 1L;
        }

        if (beforeFlag && Math.Abs(scaled - Math.Floor(scaled)) <= 1e-9)
        {
            currentStep -= 1L;
        }

        if (t >= 0f && currentStep < 0L)
        {
            currentStep = 0L;
        }

        var jumps = StepPosition switch
        {
            CssStepPosition.JumpNone => Math.Max(1L, steps - 1L),
            CssStepPosition.JumpBoth => steps + 1L,
            _ => steps
        };

        if (t <= 1f && currentStep > jumps)
        {
            currentStep = jumps;
        }

        return (float)((double)currentStep / jumps);
    }

    /// <summary>Attempts to parse a CSS easing expression with zero heap allocation.</summary>
    public static bool TryParse(string? input, out CssEasing easing)
    {
        if (string.IsNullOrWhiteSpace(input))
        {
            easing = default;
            return false;
        }
        return TryParse(input.AsSpan(), out easing);
    }

    /// <summary>Attempts to parse a CSS easing expression from a character span with zero heap allocation.</summary>
    public static bool TryParse(ReadOnlySpan<char> input, out CssEasing easing)
    {
        easing = default;
        var span = input.Trim();
        if (span.IsEmpty) return false;

        if (span.Equals("linear", StringComparison.OrdinalIgnoreCase)) { easing = Linear; return true; }
        if (span.Equals("ease", StringComparison.OrdinalIgnoreCase)) { easing = Ease; return true; }
        if (span.Equals("ease-in", StringComparison.OrdinalIgnoreCase)) { easing = EaseIn; return true; }
        if (span.Equals("ease-out", StringComparison.OrdinalIgnoreCase)) { easing = EaseOut; return true; }
        if (span.Equals("ease-in-out", StringComparison.OrdinalIgnoreCase)) { easing = EaseInOut; return true; }
        if (span.Equals("step-start", StringComparison.OrdinalIgnoreCase)) { easing = StepStart; return true; }
        if (span.Equals("step-end", StringComparison.OrdinalIgnoreCase)) { easing = StepEnd; return true; }

        var parenIdx = span.IndexOf('(');
        if (parenIdx <= 0 || span[^1] != ')')
        {
            return false;
        }

        var fn = span.Slice(0, parenIdx).Trim();
        var args = span.Slice(parenIdx + 1, span.Length - parenIdx - 2).Trim();

        if (fn.Equals("cubic-bezier", StringComparison.OrdinalIgnoreCase))
        {
            return TryParseCubicBezierArgs(args, out easing);
        }

        if (fn.Equals("steps", StringComparison.OrdinalIgnoreCase))
        {
            return TryParseStepsArgs(args, out easing);
        }

        return false;
    }

    /// <summary>Parses a CSS easing expression, throwing <see cref="FormatException"/> on invalid syntax.</summary>
    public static CssEasing Parse(ReadOnlySpan<char> input)
    {
        if (!TryParse(input, out var easing))
        {
            throw new FormatException($"Invalid CSS easing '{input.ToString()}'.");
        }
        return easing;
    }

    private static bool TryParseCubicBezierArgs(ReadOnlySpan<char> args, out CssEasing easing)
    {
        easing = default;
        var pos = 0;
        if (!TryReadCubicArg(args, ref pos, out var x1)) return false;
        if (!ConsumeComma(args, ref pos)) return false;
        if (!TryReadCubicArg(args, ref pos, out var y1)) return false;
        if (!ConsumeComma(args, ref pos)) return false;
        if (!TryReadCubicArg(args, ref pos, out var x2)) return false;
        if (!ConsumeComma(args, ref pos)) return false;
        if (!TryReadCubicArg(args, ref pos, out var y2)) return false;

        CssLength.SkipWs(args, ref pos);
        if (pos != args.Length) return false;
        if (x1 < 0f || x1 > 1f || x2 < 0f || x2 > 1f) return false;

        easing = CubicBezier(x1, y1, x2, y2);
        return true;
    }

    private static bool TryReadCubicArg(ReadOnlySpan<char> s, ref int pos, out float value)
    {
        CssLength.SkipWs(s, ref pos);
        return CssLength.TryReadNumber(s, ref pos, out value);
    }

    private static bool ConsumeComma(ReadOnlySpan<char> s, ref int pos)
    {
        CssLength.SkipWs(s, ref pos);
        if (pos >= s.Length || s[pos] != ',') return false;
        pos++;
        return true;
    }

    private static bool TryParseStepsArgs(ReadOnlySpan<char> args, out CssEasing easing)
    {
        easing = default;
        if (args.IsEmpty) return false;

        var commaIdx = args.IndexOf(',');
        ReadOnlySpan<char> countSpan;
        var position = CssStepPosition.JumpEnd;

        if (commaIdx < 0)
        {
            countSpan = args.Trim();
        }
        else
        {
            countSpan = args.Slice(0, commaIdx).Trim();
            var posSpan = args.Slice(commaIdx + 1).Trim();
            if (posSpan.IndexOf(',') >= 0) return false;

            if (posSpan.Equals("end", StringComparison.OrdinalIgnoreCase)
                || posSpan.Equals("jump-end", StringComparison.OrdinalIgnoreCase))
            {
                position = CssStepPosition.JumpEnd;
            }
            else if (posSpan.Equals("start", StringComparison.OrdinalIgnoreCase)
                || posSpan.Equals("jump-start", StringComparison.OrdinalIgnoreCase))
            {
                position = CssStepPosition.JumpStart;
            }
            else if (posSpan.Equals("jump-none", StringComparison.OrdinalIgnoreCase))
            {
                position = CssStepPosition.JumpNone;
            }
            else if (posSpan.Equals("jump-both", StringComparison.OrdinalIgnoreCase))
            {
                position = CssStepPosition.JumpBoth;
            }
            else
            {
                return false;
            }
        }

        if (!int.TryParse(countSpan, NumberStyles.Integer, CultureInfo.InvariantCulture, out var count) || count < 1)
        {
            return false;
        }
        if (position == CssStepPosition.JumpNone && count < 2)
        {
            return false;
        }

        easing = Steps(count, position);
        return true;
    }
}

/// <summary>
/// Animatable CSS property bitmask classified by rendering pipeline impact:
/// <see cref="CompositorOnly"/> skips Layout and cached <c>RepaintBoundary</c> DisplayList re-recording;
/// <see cref="PaintOnly"/> skips Layout completely; <see cref="LayoutAffecting"/> triggers incremental relayout.
/// </summary>
[Flags]
public enum AnimatableProperty : uint
{
    None = 0,

    // ---- CompositorOnly (ZERO layout, ZERO RepaintBoundary DisplayList re-record) ----
    Opacity = 1u << 0,
    TranslateX = 1u << 1,
    TranslateY = 1u << 2,
    ScaleX = 1u << 3,
    ScaleY = 1u << 4,
    RotationDeg = 1u << 5,

    // ---- PaintOnly (ZERO layout) ----
    Background = 1u << 6,
    Color = 1u << 7,
    BorderColor = 1u << 8,
    BorderRadius = 1u << 9,

    // ---- LayoutAffecting ----
    Width = 1u << 10,
    Height = 1u << 11,
    FontSize = 1u << 12,
    Padding = 1u << 13,
    Margin = 1u << 14,

    /// <summary>Shorthand bitmask covering all 2D compositor transform channels (<c>transform</c>).</summary>
    Transform = TranslateX | TranslateY | ScaleX | ScaleY | RotationDeg,

    /// <summary>All properties that execute strictly on the compositor fast path.</summary>
    CompositorOnly = Opacity | Transform,

    /// <summary>All properties that repaint without triggering layout.</summary>
    PaintOnly = Background | Color | BorderColor | BorderRadius,

    /// <summary>All properties that affect box layout geometry.</summary>
    LayoutAffecting = Width | Height | FontSize | Padding | Margin,

    /// <summary>All supported animatable properties (<c>all</c>).</summary>
    All = CompositorOnly | PaintOnly | LayoutAffecting
}

/// <summary>
/// Pipeline impact classification and CSS property name helpers for <see cref="AnimatableProperty"/>.
/// </summary>
public static class AnimatableProperties
{
    internal const int PropertyBitCount = 15;

    /// <summary>Returns the <see cref="StyleChangeImpact"/> mask for the specified animatable properties.</summary>
    public static StyleChangeImpact GetStyleImpact(AnimatableProperty properties)
    {
        var impact = StyleChangeImpact.None;
        if ((properties & AnimatableProperty.CompositorOnly) != 0) impact |= StyleChangeImpact.CompositorOnly;
        if ((properties & AnimatableProperty.PaintOnly) != 0) impact |= StyleChangeImpact.PaintOnly;
        if ((properties & AnimatableProperty.LayoutAffecting) != 0) impact |= StyleChangeImpact.LayoutAffecting;
        return impact;
    }

    /// <summary>Returns the minimal <see cref="DirtyFlags"/> required when mutating <paramref name="properties"/>.</summary>
    public static DirtyFlags GetDirtyFlags(AnimatableProperty properties)
    {
        var dirty = DirtyFlags.None;
        if ((properties & AnimatableProperty.LayoutAffecting) != 0)
        {
            dirty |= DirtyFlags.Layout | DirtyFlags.Paint;
        }
        if ((properties & AnimatableProperty.PaintOnly) != 0)
        {
            dirty |= DirtyFlags.Paint;
        }
        if ((properties & AnimatableProperty.CompositorOnly) != 0)
        {
            dirty |= DirtyFlags.Compositor;
        }
        return dirty;
    }

    /// <summary>True when <paramref name="properties"/> is non-empty and strictly compositor-only.</summary>
    public static bool IsCompositorOnly(AnimatableProperty properties)
        => properties != AnimatableProperty.None && (properties & ~AnimatableProperty.CompositorOnly) == 0;

    /// <summary>True when <paramref name="properties"/> repaints without affecting layout.</summary>
    public static bool IsPaintOnly(AnimatableProperty properties)
        => properties != AnimatableProperty.None
        && (properties & AnimatableProperty.LayoutAffecting) == 0
        && (properties & AnimatableProperty.PaintOnly) != 0;

    /// <summary>True when <paramref name="properties"/> affects layout geometry.</summary>
    public static bool AffectsLayout(AnimatableProperty properties)
        => (properties & AnimatableProperty.LayoutAffecting) != 0;

    /// <summary>Parses a CSS transition property identifier (e.g. <c>background</c>, <c>transform</c>, <c>opacity</c>).</summary>
    public static bool TryParse(ReadOnlySpan<char> name, out AnimatableProperty property)
    {
        var s = name.Trim();
        if (s.IsEmpty)
        {
            property = AnimatableProperty.None;
            return false;
        }

        if (s.Equals("none", StringComparison.OrdinalIgnoreCase)) { property = AnimatableProperty.None; return true; }
        if (s.Equals("all", StringComparison.OrdinalIgnoreCase)) { property = AnimatableProperty.All; return true; }
        if (s.Equals("opacity", StringComparison.OrdinalIgnoreCase)) { property = AnimatableProperty.Opacity; return true; }
        if (s.Equals("transform", StringComparison.OrdinalIgnoreCase)) { property = AnimatableProperty.Transform; return true; }
        if (s.Equals("translate-x", StringComparison.OrdinalIgnoreCase) || s.Equals("translatex", StringComparison.OrdinalIgnoreCase))
        {
            property = AnimatableProperty.TranslateX;
            return true;
        }
        if (s.Equals("translate-y", StringComparison.OrdinalIgnoreCase) || s.Equals("translatey", StringComparison.OrdinalIgnoreCase))
        {
            property = AnimatableProperty.TranslateY;
            return true;
        }
        if (s.Equals("scale", StringComparison.OrdinalIgnoreCase))
        {
            property = AnimatableProperty.ScaleX | AnimatableProperty.ScaleY;
            return true;
        }
        if (s.Equals("scale-x", StringComparison.OrdinalIgnoreCase) || s.Equals("scalex", StringComparison.OrdinalIgnoreCase))
        {
            property = AnimatableProperty.ScaleX;
            return true;
        }
        if (s.Equals("scale-y", StringComparison.OrdinalIgnoreCase) || s.Equals("scaley", StringComparison.OrdinalIgnoreCase))
        {
            property = AnimatableProperty.ScaleY;
            return true;
        }
        if (s.Equals("rotate", StringComparison.OrdinalIgnoreCase)
            || s.Equals("rotation", StringComparison.OrdinalIgnoreCase)
            || s.Equals("rotation-deg", StringComparison.OrdinalIgnoreCase))
        {
            property = AnimatableProperty.RotationDeg;
            return true;
        }
        if (s.Equals("background", StringComparison.OrdinalIgnoreCase) || s.Equals("background-color", StringComparison.OrdinalIgnoreCase))
        {
            property = AnimatableProperty.Background;
            return true;
        }
        if (s.Equals("color", StringComparison.OrdinalIgnoreCase)) { property = AnimatableProperty.Color; return true; }
        if (s.Equals("border-color", StringComparison.OrdinalIgnoreCase)) { property = AnimatableProperty.BorderColor; return true; }
        if (s.Equals("border-radius", StringComparison.OrdinalIgnoreCase)) { property = AnimatableProperty.BorderRadius; return true; }
        if (s.Equals("width", StringComparison.OrdinalIgnoreCase)) { property = AnimatableProperty.Width; return true; }
        if (s.Equals("height", StringComparison.OrdinalIgnoreCase)) { property = AnimatableProperty.Height; return true; }
        if (s.Equals("font-size", StringComparison.OrdinalIgnoreCase)) { property = AnimatableProperty.FontSize; return true; }
        if (s.Equals("padding", StringComparison.OrdinalIgnoreCase)) { property = AnimatableProperty.Padding; return true; }
        if (s.Equals("margin", StringComparison.OrdinalIgnoreCase)) { property = AnimatableProperty.Margin; return true; }

        property = AnimatableProperty.None;
        return false;
    }
}

/// <summary>
/// Zero-boxing per-node 2D compositor transform channels (<c>ScaleX</c>, <c>ScaleY</c>, <c>RotationDeg</c>, <c>SkewXDeg</c>, <c>SkewYDeg</c>)
/// plus optional order-preserving 2×2 linear matrix (<c>M11..M22</c>) synchronized onto <c>RenderFramePipeline.SetNodeTransform</c>
/// without re-recording cached <c>RepaintBoundary</c> layers.
/// </summary>
public readonly record struct NodeCompositorTransform(
    float ScaleX,
    float ScaleY,
    float RotationDeg,
    float OriginXRatio = 0.5f,
    float OriginYRatio = 0.5f,
    float SkewXDeg = 0f,
    float SkewYDeg = 0f,
    float M11 = 1f,
    float M12 = 0f,
    float M21 = 0f,
    float M22 = 1f,
    bool HasCustomMatrix = false)
{
    /// <summary>Identity scale/rotation/skew transform (<c>Scale=(1,1), Rotation=0deg, Skew=(0,0)</c>).</summary>
    public static readonly NodeCompositorTransform Identity = new(1f, 1f, 0f, 0.5f, 0.5f, 0f, 0f);

    /// <summary>True when this transform represents the 2×2 identity linear matrix.</summary>
    public bool IsIdentity => HasCustomMatrix
        ? (M11 == 1f && M12 == 0f && M21 == 0f && M22 == 1f)
        : (ScaleX == 1f && ScaleY == 1f && RotationDeg == 0f && SkewXDeg == 0f && SkewYDeg == 0f);

    /// <summary>Builds the row-vector <see cref="Matrix3x2"/> representing the exact composed 2×2 linear transform.</summary>
    public Matrix3x2 ToMatrix3x2()
    {
        if (IsIdentity) return Matrix3x2.Identity;
        if (HasCustomMatrix)
        {
            return new Matrix3x2(M11, M12, M21, M22, 0f, 0f);
        }
        var hasScale = ScaleX != 1f || ScaleY != 1f;
        var hasSkew = SkewXDeg != 0f || SkewYDeg != 0f;
        var hasRot = RotationDeg != 0f;
        var m = hasScale ? Matrix3x2.CreateScale(ScaleX, ScaleY) : Matrix3x2.Identity;
        if (hasSkew)
        {
            var sx = SkewXDeg * (MathF.PI / 180f);
            var sy = SkewYDeg * (MathF.PI / 180f);
            m *= Matrix3x2.CreateSkew(sx, sy);
        }
        if (hasRot)
        {
            m *= Matrix3x2.CreateRotation(RotationDeg * (MathF.PI / 180f));
        }
        return m;
    }
}

/// <summary>
/// Parsed 2D CSS <c>transform</c> composed in strict W3C CSS declaration order into a 2D affine matrix
/// (preserving non-commutative function ordering such as <c>rotate(90deg) translateX(100px)</c> vs
/// <c>translateX(100px) rotate(90deg)</c>) along with decomposed animation channels.
/// </summary>
public readonly record struct CssTransformValue(
    float TranslateX,
    float TranslateY,
    float ScaleX,
    float ScaleY,
    float RotationDeg,
    float SkewXDeg,
    float SkewYDeg,
    float M11 = 1f,
    float M12 = 0f,
    float M21 = 0f,
    float M22 = 1f,
    bool HasCustomMatrix = false)
{
    public static readonly CssTransformValue Identity = new(0f, 0f, 1f, 1f, 0f, 0f, 0f);
}

/// <summary>
/// Zero-reflection parser for CSS <c>transform</c> lists (<c>none</c>, <c>translate*</c>, <c>scale*</c>,
/// <c>rotate</c>, <c>skew*</c>, <c>matrix</c>) and <c>transform-origin</c>.
/// Composes transform functions via row-vector 2D affine matrix pre-multiplication (<c>M_fn * M_accum</c>)
/// so W3C CSS right-to-left point transformation order is preserved exactly.
/// </summary>
public static class CssTransformParser
{
    /// <summary>Parses a CSS <c>transform</c> declaration into order-preserving 2D affine matrix &amp; compositor channels.</summary>
    public static bool TryParse(ReadOnlySpan<char> input, out CssTransformValue result)
    {
        result = CssTransformValue.Identity;
        var span = input.Trim();
        if (span.IsEmpty) return false;
        if (span.Equals("none", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        // Row-vector Matrix3x2: point p' = p * M. For CSS "T1 T2", T2 applies first then T1: p' = (p * M2) * M1 = p * (M2 * M1).
        // Therefore iterating left-to-right pre-multiplies: accum = fnMatrix * accum.
        var accum = Matrix3x2.Identity;
        var any = false;
        var pos = 0;
        Span<float> matrixBuf = stackalloc float[6];

        while (pos < span.Length)
        {
            while (pos < span.Length && char.IsWhiteSpace(span[pos])) pos++;
            if (pos >= span.Length) break;

            var nameStart = pos;
            while (pos < span.Length && span[pos] != '(' && !char.IsWhiteSpace(span[pos])) pos++;
            var fnName = span.Slice(nameStart, pos - nameStart);
            while (pos < span.Length && char.IsWhiteSpace(span[pos])) pos++;
            if (pos >= span.Length || span[pos] != '(') return false;
            pos++; // '('

            var argsStart = pos;
            var depth = 1;
            while (pos < span.Length && depth > 0)
            {
                if (span[pos] == '(') depth++;
                else if (span[pos] == ')') depth--;
                if (depth > 0) pos++;
            }
            if (depth != 0) return false;
            var args = span.Slice(argsStart, pos - argsStart).Trim();
            pos++; // ')'

            Matrix3x2 fnMatrix;
            if (fnName.Equals("translateX", StringComparison.OrdinalIgnoreCase))
            {
                if (!TryParsePxOrZero(args, out var v)) return false;
                fnMatrix = Matrix3x2.CreateTranslation(v, 0f);
            }
            else if (fnName.Equals("translateY", StringComparison.OrdinalIgnoreCase))
            {
                if (!TryParsePxOrZero(args, out var v)) return false;
                fnMatrix = Matrix3x2.CreateTranslation(0f, v);
            }
            else if (fnName.Equals("translate", StringComparison.OrdinalIgnoreCase) ||
                     fnName.Equals("translate3d", StringComparison.OrdinalIgnoreCase))
            {
                var comma = args.IndexOf(',');
                if (comma < 0)
                {
                    if (!TryParsePxOrZero(args, out var vx)) return false;
                    fnMatrix = Matrix3x2.CreateTranslation(vx, 0f);
                }
                else
                {
                    if (!TryParsePxOrZero(args[..comma], out var vx)) return false;
                    var rest = args[(comma + 1)..];
                    var comma2 = rest.IndexOf(',');
                    var yPart = comma2 >= 0 ? rest[..comma2] : rest;
                    if (!TryParsePxOrZero(yPart, out var vy)) return false;
                    if (comma2 >= 0 && !TryParsePxOrZero(rest[(comma2 + 1)..], out _)) return false;
                    fnMatrix = Matrix3x2.CreateTranslation(vx, vy);
                }
            }
            else if (fnName.Equals("scaleX", StringComparison.OrdinalIgnoreCase))
            {
                if (!TryParseScaleFactor(args, out var v)) return false;
                fnMatrix = Matrix3x2.CreateScale(v, 1f);
            }
            else if (fnName.Equals("scaleY", StringComparison.OrdinalIgnoreCase))
            {
                if (!TryParseScaleFactor(args, out var v)) return false;
                fnMatrix = Matrix3x2.CreateScale(1f, v);
            }
            else if (fnName.Equals("scale", StringComparison.OrdinalIgnoreCase))
            {
                var comma = args.IndexOf(',');
                if (comma < 0)
                {
                    if (!TryParseScaleFactor(args, out var v)) return false;
                    fnMatrix = Matrix3x2.CreateScale(v, v);
                }
                else
                {
                    if (!TryParseScaleFactor(args[..comma], out var vx) || !TryParseScaleFactor(args[(comma + 1)..], out var vy)) return false;
                    fnMatrix = Matrix3x2.CreateScale(vx, vy);
                }
            }
            else if (fnName.Equals("rotate", StringComparison.OrdinalIgnoreCase) ||
                     fnName.Equals("rotateZ", StringComparison.OrdinalIgnoreCase))
            {
                if (!TryParseAngleDeg(args, out var deg)) return false;
                fnMatrix = Matrix3x2.CreateRotation(deg * (MathF.PI / 180f));
            }
            else if (fnName.Equals("skewX", StringComparison.OrdinalIgnoreCase))
            {
                if (!TryParseAngleDeg(args, out var deg)) return false;
                fnMatrix = Matrix3x2.CreateSkew(deg * (MathF.PI / 180f), 0f);
            }
            else if (fnName.Equals("skewY", StringComparison.OrdinalIgnoreCase))
            {
                if (!TryParseAngleDeg(args, out var deg)) return false;
                fnMatrix = Matrix3x2.CreateSkew(0f, deg * (MathF.PI / 180f));
            }
            else if (fnName.Equals("skew", StringComparison.OrdinalIgnoreCase))
            {
                var comma = args.IndexOf(',');
                if (comma < 0)
                {
                    if (!TryParseAngleDeg(args, out var degX)) return false;
                    fnMatrix = Matrix3x2.CreateSkew(degX * (MathF.PI / 180f), 0f);
                }
                else
                {
                    if (!TryParseAngleDeg(args[..comma], out var degX) || !TryParseAngleDeg(args[(comma + 1)..], out var degY)) return false;
                    fnMatrix = Matrix3x2.CreateSkew(degX * (MathF.PI / 180f), degY * (MathF.PI / 180f));
                }
            }
            else if (fnName.Equals("matrix", StringComparison.OrdinalIgnoreCase))
            {
                if (!TryParseFloatList(args, matrixBuf)) return false;
                // CSS matrix(a, b, c, d, tx, ty): x' = a*x + c*y + tx, y' = b*x + d*y + ty -> Matrix3x2(a, b, c, d, tx, ty)
                fnMatrix = new Matrix3x2(matrixBuf[0], matrixBuf[1], matrixBuf[2], matrixBuf[3], matrixBuf[4], matrixBuf[5]);
            }
            else
            {
                return false;
            }

            accum = fnMatrix * accum;
            any = true;
        }

        if (!any) return false;

        // Decompose 2x2 linear part for animation channels (W3C CSS Transforms L1 QR decomposition)
        var a = accum.M11;
        var b = accum.M12;
        var c = accum.M21;
        var d = accum.M22;
        var tx = SnapNearZero(accum.M31);
        var ty = SnapNearZero(accum.M32);

        var sx = MathF.Sqrt(a * a + b * b);
        var det = a * d - b * c;
        var rotRad = sx > 1e-6f ? MathF.Atan2(b, a) : 0f;
        var rotDeg = SnapNearZero(rotRad * (180f / MathF.PI));
        var sy = sx > 1e-6f ? det / sx : MathF.Sqrt(c * c + d * d);
        var skxDeg = 0f;
        var skyDeg = 0f;
        if (sx > 1e-6f && MathF.Abs(sy) > 1e-6f)
        {
            var dot = (a * c + b * d) / (sx * sy);
            skxDeg = SnapNearZero(MathF.Atan(dot) * (180f / MathF.PI));
        }

        // Check if Scale * Skew * Rotate reconstructs the exact linear 2x2 matrix; if not, preserve exact matrix!
        var recon = new NodeCompositorTransform(sx, sy, rotDeg, 0.5f, 0.5f, skxDeg, skyDeg).ToMatrix3x2();
        var needsMatrix = MathF.Abs(recon.M11 - a) > 1e-4f
            || MathF.Abs(recon.M12 - b) > 1e-4f
            || MathF.Abs(recon.M21 - c) > 1e-4f
            || MathF.Abs(recon.M22 - d) > 1e-4f;

        result = new CssTransformValue(
            tx, ty,
            SnapNearZero(sx), SnapNearZero(sy),
            rotDeg, skxDeg, skyDeg,
            SnapNearZero(a), SnapNearZero(b), SnapNearZero(c), SnapNearZero(d),
            HasCustomMatrix: needsMatrix);
        return true;
    }

    private static float SnapNearZero(float v) => MathF.Abs(v) < 1e-6f ? 0f : v;

    /// <summary>Parses CSS <c>transform-origin</c> (1 or 2 keywords/percentages) into normalized <c>[0, 1]</c> box ratios.</summary>
    public static bool TryParseOrigin(ReadOnlySpan<char> input, out float originXRatio, out float originYRatio)
    {
        originXRatio = 0.5f;
        originYRatio = 0.5f;
        var span = input.Trim();
        if (span.IsEmpty) return false;

        var firstEnd = 0;
        while (firstEnd < span.Length && !char.IsWhiteSpace(span[firstEnd])) firstEnd++;
        var tok1 = span[..firstEnd];
        var rest = span[firstEnd..].Trim();

        if (rest.IsEmpty)
        {
            if (tok1.Equals("center", StringComparison.OrdinalIgnoreCase)) { originXRatio = 0.5f; originYRatio = 0.5f; return true; }
            if (tok1.Equals("left", StringComparison.OrdinalIgnoreCase)) { originXRatio = 0f; originYRatio = 0.5f; return true; }
            if (tok1.Equals("right", StringComparison.OrdinalIgnoreCase)) { originXRatio = 1f; originYRatio = 0.5f; return true; }
            if (tok1.Equals("top", StringComparison.OrdinalIgnoreCase)) { originXRatio = 0.5f; originYRatio = 0f; return true; }
            if (tok1.Equals("bottom", StringComparison.OrdinalIgnoreCase)) { originXRatio = 0.5f; originYRatio = 1f; return true; }
            if (TryParseOriginRatio(tok1, out var rx)) { originXRatio = rx; originYRatio = 0.5f; return true; }
            return false;
        }

        // Ignore optional 3rd Z-offset token if 0/0px
        var secondEnd = 0;
        while (secondEnd < rest.Length && !char.IsWhiteSpace(rest[secondEnd])) secondEnd++;
        var tok2 = rest[..secondEnd];
        var tail = rest[secondEnd..].Trim();
        if (!tail.IsEmpty && !TryParsePxOrZero(tail, out _)) return false;

        // Swap if written as "top left" or "bottom right"
        var tok1IsY = tok1.Equals("top", StringComparison.OrdinalIgnoreCase) || tok1.Equals("bottom", StringComparison.OrdinalIgnoreCase);
        var tok2IsX = tok2.Equals("left", StringComparison.OrdinalIgnoreCase) || tok2.Equals("right", StringComparison.OrdinalIgnoreCase);
        if (tok1IsY || tok2IsX)
        {
            var tmp = tok1; tok1 = tok2; tok2 = tmp;
        }

        if (!TryParseOriginAxis(tok1, isY: false, out originXRatio) ||
            !TryParseOriginAxis(tok2, isY: true, out originYRatio))
        {
            return false;
        }
        return true;
    }

    private static bool TryParseOriginAxis(ReadOnlySpan<char> tok, bool isY, out float ratio)
    {
        if (tok.Equals("center", StringComparison.OrdinalIgnoreCase)) { ratio = 0.5f; return true; }
        if (!isY && tok.Equals("left", StringComparison.OrdinalIgnoreCase)) { ratio = 0f; return true; }
        if (!isY && tok.Equals("right", StringComparison.OrdinalIgnoreCase)) { ratio = 1f; return true; }
        if (isY && tok.Equals("top", StringComparison.OrdinalIgnoreCase)) { ratio = 0f; return true; }
        if (isY && tok.Equals("bottom", StringComparison.OrdinalIgnoreCase)) { ratio = 1f; return true; }
        return TryParseOriginRatio(tok, out ratio);
    }

    private static bool TryParseOriginRatio(ReadOnlySpan<char> tok, out float ratio)
    {
        ratio = 0.5f;
        if (tok.EndsWith("%", StringComparison.Ordinal))
        {
            if (float.TryParse(tok[..^1].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var pct) && float.IsFinite(pct))
            {
                ratio = pct * 0.01f;
                return true;
            }
            return false;
        }
        if (tok.Equals("0", StringComparison.Ordinal) || tok.Equals("0px", StringComparison.OrdinalIgnoreCase))
        {
            ratio = 0f;
            return true;
        }
        return false;
    }

    private static bool TryParsePxOrZero(ReadOnlySpan<char> tok, out float px)
    {
        px = 0f;
        tok = tok.Trim();
        if (tok.IsEmpty) return false;
        if (tok.EndsWith("px", StringComparison.OrdinalIgnoreCase))
        {
            return float.TryParse(tok[..^2].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out px) && float.IsFinite(px);
        }
        if (float.TryParse(tok, NumberStyles.Float, CultureInfo.InvariantCulture, out var num) && num == 0f)
        {
            px = 0f;
            return true;
        }
        return false;
    }

    private static bool TryParseScaleFactor(ReadOnlySpan<char> tok, out float scale)
    {
        scale = 1f;
        tok = tok.Trim();
        if (tok.IsEmpty) return false;
        if (tok.EndsWith("%", StringComparison.Ordinal))
        {
            if (float.TryParse(tok[..^1].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var pct) && float.IsFinite(pct))
            {
                scale = pct * 0.01f;
                return true;
            }
            return false;
        }
        return float.TryParse(tok, NumberStyles.Float, CultureInfo.InvariantCulture, out scale) && float.IsFinite(scale);
    }

    /// <summary>Parses a CSS angle (<c>deg</c>, <c>rad</c>, <c>grad</c>, <c>turn</c>, or unitless <c>0</c>) into degrees.</summary>
    public static bool TryParseAngleDeg(ReadOnlySpan<char> tok, out float deg)
    {
        deg = 0f;
        tok = tok.Trim();
        if (tok.IsEmpty) return false;
        if (tok.EndsWith("deg", StringComparison.OrdinalIgnoreCase))
        {
            return float.TryParse(tok[..^3].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out deg) && float.IsFinite(deg);
        }
        if (tok.EndsWith("rad", StringComparison.OrdinalIgnoreCase))
        {
            if (float.TryParse(tok[..^3].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var rad) && float.IsFinite(rad))
            {
                deg = rad * (180f / MathF.PI);
                return true;
            }
            return false;
        }
        if (tok.EndsWith("grad", StringComparison.OrdinalIgnoreCase))
        {
            if (float.TryParse(tok[..^4].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var grad) && float.IsFinite(grad))
            {
                deg = grad * 0.9f;
                return true;
            }
            return false;
        }
        if (tok.EndsWith("turn", StringComparison.OrdinalIgnoreCase))
        {
            if (float.TryParse(tok[..^4].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var turn) && float.IsFinite(turn))
            {
                deg = turn * 360f;
                return true;
            }
            return false;
        }
        if (float.TryParse(tok, NumberStyles.Float, CultureInfo.InvariantCulture, out var zero) && zero == 0f)
        {
            deg = 0f;
            return true;
        }
        return false;
    }

    private static bool TryParseFloatList(ReadOnlySpan<char> args, Span<float> dst)
    {
        var idx = 0;
        var pos = 0;
        while (pos < args.Length && idx < dst.Length)
        {
            var comma = args[pos..].IndexOf(',');
            var slice = comma < 0 ? args[pos..] : args.Slice(pos, comma);
            if (!float.TryParse(slice.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out dst[idx]) || !float.IsFinite(dst[idx]))
            {
                return false;
            }
            idx++;
            if (comma < 0) break;
            pos += comma + 1;
        }
        return idx == dst.Length;
    }
}

/// <summary>
/// Zero-allocation sink notified by <see cref="AnimationController"/> when animated compositor scale/rotation changes.
/// </summary>
public interface IAnimationTransformSink
{
    /// <summary>Applies or clears <paramref name="node"/>'s animated 2D scale/rotation transform.</summary>
    void OnCompositorTransformChanged(NodeId node, in NodeCompositorTransform transform);
}

/// <summary>
/// Declarative CSS <c>transition</c> specification targeting one or more <see cref="AnimatableProperty"/> channels.
/// </summary>
public readonly record struct TransitionSpec
{
    /// <summary>Creates a transition specification with explicit property, duration, delay, and easing.</summary>
    public TransitionSpec(
        AnimatableProperty property,
        float durationMs,
        float delayMs = 0f,
        CssEasing? easing = null)
    {
        if (!float.IsFinite(durationMs) || durationMs < 0f)
        {
            throw new ArgumentOutOfRangeException(nameof(durationMs), durationMs, "Transition duration must be finite and >= 0.");
        }
        if (!float.IsFinite(delayMs))
        {
            throw new ArgumentOutOfRangeException(nameof(delayMs), delayMs, "Transition delay must be finite.");
        }

        Property = property;
        DurationMs = durationMs;
        DelayMs = delayMs;
        Easing = easing ?? CssEasing.Ease;
    }

    /// <summary>Animatable property bitmask covered by this transition.</summary>
    public AnimatableProperty Property { get; init; }

    /// <summary>Transition duration in milliseconds.</summary>
    public float DurationMs { get; init; }

    /// <summary>Optional transition delay in milliseconds (negative values begin partway through).</summary>
    public float DelayMs { get; init; }

    /// <summary>Timing function curve.</summary>
    public CssEasing Easing { get; init; }
}

/// <summary>
/// Zero-reflection parser for CSS <c>transition</c> shorthand lists
/// (e.g. <c>"background 150ms ease, transform 180ms cubic-bezier(0.2, 0, 0, 1), opacity 200ms 50ms linear"</c>).
/// </summary>
public static class CssTransitionParser
{
    /// <summary>Attempts to parse a comma-separated CSS <c>transition</c> list.</summary>
    public static bool TryParseList(string? input, out TransitionSpec[] transitions)
    {
        if (string.IsNullOrWhiteSpace(input))
        {
            transitions = Array.Empty<TransitionSpec>();
            return false;
        }
        return TryParseList(input.AsSpan(), out transitions);
    }

    /// <summary>Attempts to parse a comma-separated CSS <c>transition</c> list from a character span.</summary>
    public static bool TryParseList(ReadOnlySpan<char> input, out TransitionSpec[] transitions)
    {
        transitions = Array.Empty<TransitionSpec>();
        var span = input.Trim();
        if (span.IsEmpty) return false;

        if (span.Equals("none", StringComparison.OrdinalIgnoreCase))
        {
            transitions = Array.Empty<TransitionSpec>();
            return true;
        }

        List<TransitionSpec>? list = null;
        var pos = 0;
        while (pos < span.Length)
        {
            var itemStart = pos;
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
                else if (c == ',' && parenDepth == 0)
                {
                    break;
                }
                pos++;
            }

            if (parenDepth != 0) return false;

            var item = span.Slice(itemStart, pos - itemStart).Trim();
            if (item.IsEmpty) return false;

            if (!TryParse(item, out var spec))
            {
                return false;
            }

            if (spec.Property != AnimatableProperty.None)
            {
                list ??= new List<TransitionSpec>(4);
                list.Add(spec);
            }

            if (pos < span.Length && span[pos] == ',')
            {
                pos++;
                // Reject trailing comma
                if (span.Slice(pos).Trim().IsEmpty) return false;
            }
        }

        transitions = list is null ? Array.Empty<TransitionSpec>() : list.ToArray();
        return true;
    }

    /// <summary>Parses a comma-separated CSS <c>transition</c> list, throwing <see cref="FormatException"/> on invalid syntax.</summary>
    public static TransitionSpec[] ParseList(string input)
    {
        if (!TryParseList(input, out var list))
        {
            throw new FormatException($"Invalid CSS transition list '{input}'.");
        }
        return list;
    }

    /// <summary>Attempts to parse a single CSS <c>transition</c> item with zero heap allocation.</summary>
    public static bool TryParse(ReadOnlySpan<char> input, out TransitionSpec spec)
    {
        spec = default;
        var span = input.Trim();
        if (span.IsEmpty) return false;

        var hasProperty = false;
        var property = AnimatableProperty.All;
        var hasDuration = false;
        var durationMs = 0f;
        var hasDelay = false;
        var delayMs = 0f;
        var hasEasing = false;
        var easing = CssEasing.Ease;
        var tokenCount = 0;

        var pos = 0;
        while (pos < span.Length)
        {
            CssLength.SkipWs(span, ref pos);
            if (pos >= span.Length) break;

            var tokStart = pos;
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
                else if (char.IsWhiteSpace(c) && parenDepth == 0)
                {
                    break;
                }
                pos++;
            }

            if (parenDepth != 0) return false;

            var token = span.Slice(tokStart, pos - tokStart);
            tokenCount++;

            if (TryParseTimeMs(token, out var ms))
            {
                if (!hasDuration)
                {
                    if (ms < 0f) return false;
                    durationMs = ms;
                    hasDuration = true;
                }
                else if (!hasDelay)
                {
                    delayMs = ms;
                    hasDelay = true;
                }
                else
                {
                    return false;
                }
            }
            else if (CssEasing.TryParse(token, out var parsedEasing))
            {
                if (hasEasing) return false;
                easing = parsedEasing;
                hasEasing = true;
            }
            else if (AnimatableProperties.TryParse(token, out var parsedProp))
            {
                if (hasProperty) return false;
                property = parsedProp;
                hasProperty = true;
            }
            else
            {
                return false;
            }
        }

        if (tokenCount == 0) return false;
        spec = new TransitionSpec(property, durationMs, delayMs, easing);
        return true;
    }

    /// <summary>Parses a CSS time literal (<c>ms</c>, <c>s</c>, or unitless <c>0</c>) into milliseconds.</summary>
    public static bool TryParseTimeMs(ReadOnlySpan<char> token, out float milliseconds)
    {
        milliseconds = 0f;
        var span = token.Trim();
        if (span.IsEmpty) return false;

        var pos = 0;
        if (!CssLength.TryReadNumber(span, ref pos, out var num))
        {
            return false;
        }

        var unit = span.Slice(pos);
        if (unit.Equals("ms", StringComparison.OrdinalIgnoreCase))
        {
            milliseconds = num;
            return true;
        }
        if (unit.Equals("s", StringComparison.OrdinalIgnoreCase))
        {
            milliseconds = num * 1000f;
            return true;
        }
        if (unit.IsEmpty && num == 0f)
        {
            milliseconds = 0f;
            return true;
        }

        return false;
    }
}

/// <summary>Playback direction for CSS <c>@keyframes</c> animations.</summary>
public enum AnimationDirection : byte
{
    Normal = 0,
    Reverse = 1,
    Alternate = 2,
    AlternateReverse = 3
}

/// <summary>Fill behavior before delay and after completion for CSS <c>@keyframes</c> animations.</summary>
public enum AnimationFillMode : byte
{
    None = 0,
    Forwards = 1,
    Backwards = 2,
    Both = 3
}

/// <summary>Playback state for CSS <c>animation-play-state</c>.</summary>
public enum AnimationPlayState : byte
{
    Running = 0,
    Paused = 1
}

/// <summary>
/// Typed, zero-boxing stop in a CSS <c>@keyframes</c> sequence at normalized <see cref="Offset"/> in <c>[0, 1]</c>.
/// </summary>
public readonly record struct KeyframeStop
{
    /// <summary>Creates a keyframe stop at the specified normalized <paramref name="offset"/> (<c>0.0</c> = 0%, <c>1.0</c> = 100%).</summary>
    public KeyframeStop(float offset)
    {
        if (!float.IsFinite(offset) || offset < 0f || offset > 1f)
        {
            throw new ArgumentOutOfRangeException(nameof(offset), offset, "Keyframe stop offset must be finite and within [0, 1].");
        }
        Offset = offset;
    }

    /// <summary>Normalized timeline offset in <c>[0, 1]</c>.</summary>
    public float Offset { get; init; }

    public Optional<float> Opacity { get; init; }
    public Optional<float> TranslateX { get; init; }
    public Optional<float> TranslateY { get; init; }
    public Optional<float> ScaleX { get; init; }
    public Optional<float> ScaleY { get; init; }
    public Optional<float> RotationDeg { get; init; }
    public Optional<ColorRgba> Background { get; init; }
    public Optional<ColorRgba> Color { get; init; }
    public Optional<ColorRgba> BorderColor { get; init; }
    public Optional<float> BorderRadius { get; init; }
    public Optional<float> Width { get; init; }
    public Optional<float> Height { get; init; }
    public Optional<float> FontSize { get; init; }
    public Optional<EdgeInsets> Padding { get; init; }
    public Optional<EdgeInsets> Margin { get; init; }

    /// <summary>Optional per-keyframe timing function overriding <see cref="AnimationSpec.Easing"/> for the outgoing segment.</summary>
    public Optional<CssEasing> Easing { get; init; }

    /// <summary>Returns a copy of this stop with uniform <see cref="ScaleX"/> and <see cref="ScaleY"/> set to <paramref name="scale"/>.</summary>
    public KeyframeStop WithScale(float scale) => this with { ScaleX = scale, ScaleY = scale };

    /// <summary>Bitmask of all animatable properties explicitly specified on this stop.</summary>
    public AnimatableProperty DefinedProperties
    {
        get
        {
            var mask = AnimatableProperty.None;
            if (Opacity.HasValue) mask |= AnimatableProperty.Opacity;
            if (TranslateX.HasValue) mask |= AnimatableProperty.TranslateX;
            if (TranslateY.HasValue) mask |= AnimatableProperty.TranslateY;
            if (ScaleX.HasValue) mask |= AnimatableProperty.ScaleX;
            if (ScaleY.HasValue) mask |= AnimatableProperty.ScaleY;
            if (RotationDeg.HasValue) mask |= AnimatableProperty.RotationDeg;
            if (Background.HasValue) mask |= AnimatableProperty.Background;
            if (Color.HasValue) mask |= AnimatableProperty.Color;
            if (BorderColor.HasValue) mask |= AnimatableProperty.BorderColor;
            if (BorderRadius.HasValue) mask |= AnimatableProperty.BorderRadius;
            if (Width.HasValue) mask |= AnimatableProperty.Width;
            if (Height.HasValue) mask |= AnimatableProperty.Height;
            if (FontSize.HasValue) mask |= AnimatableProperty.FontSize;
            if (Padding.HasValue) mask |= AnimatableProperty.Padding;
            if (Margin.HasValue) mask |= AnimatableProperty.Margin;
            return mask;
        }
    }

    internal bool TryGetValue(AnimatableProperty singleProperty, out AnimatableValue value)
    {
        switch (singleProperty)
        {
            case AnimatableProperty.Opacity when Opacity.HasValue:
                value = AnimatableValue.FromFloat(Opacity.Value); return true;
            case AnimatableProperty.TranslateX when TranslateX.HasValue:
                value = AnimatableValue.FromFloat(TranslateX.Value); return true;
            case AnimatableProperty.TranslateY when TranslateY.HasValue:
                value = AnimatableValue.FromFloat(TranslateY.Value); return true;
            case AnimatableProperty.ScaleX when ScaleX.HasValue:
                value = AnimatableValue.FromFloat(ScaleX.Value); return true;
            case AnimatableProperty.ScaleY when ScaleY.HasValue:
                value = AnimatableValue.FromFloat(ScaleY.Value); return true;
            case AnimatableProperty.RotationDeg when RotationDeg.HasValue:
                value = AnimatableValue.FromFloat(RotationDeg.Value); return true;
            case AnimatableProperty.Background when Background.HasValue:
                value = AnimatableValue.FromColor(Background.Value); return true;
            case AnimatableProperty.Color when Color.HasValue:
                value = AnimatableValue.FromColor(Color.Value); return true;
            case AnimatableProperty.BorderColor when BorderColor.HasValue:
                value = AnimatableValue.FromColor(BorderColor.Value); return true;
            case AnimatableProperty.BorderRadius when BorderRadius.HasValue:
                value = AnimatableValue.FromFloat(BorderRadius.Value); return true;
            case AnimatableProperty.Width when Width.HasValue:
                value = AnimatableValue.FromFloat(Width.Value); return true;
            case AnimatableProperty.Height when Height.HasValue:
                value = AnimatableValue.FromFloat(Height.Value); return true;
            case AnimatableProperty.FontSize when FontSize.HasValue:
                value = AnimatableValue.FromFloat(FontSize.Value); return true;
            case AnimatableProperty.Padding when Padding.HasValue:
                value = AnimatableValue.FromEdgeInsets(Padding.Value); return true;
            case AnimatableProperty.Margin when Margin.HasValue:
                value = AnimatableValue.FromEdgeInsets(Margin.Value); return true;
            default:
                value = default;
                return false;
        }
    }
}

/// <summary>
/// Immutable, sorted CSS <c>@keyframes</c> definition with precomputed pipeline impact classification.
/// </summary>
public sealed class KeyframeAnimation
{
    private readonly KeyframeStop[] _stops;

    /// <summary>Creates a new immutable keyframe animation from <paramref name="stops"/>.</summary>
    public KeyframeAnimation(string name, IReadOnlyList<KeyframeStop> stops)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentNullException.ThrowIfNull(stops);
        if (stops.Count == 0)
        {
            throw new ArgumentException("KeyframeAnimation requires at least one KeyframeStop.", nameof(stops));
        }

        var copy = new KeyframeStop[stops.Count];
        for (var i = 0; i < stops.Count; i++)
        {
            var stop = stops[i];
            ValidateStop(in stop);
            copy[i] = stop;
        }

        Name = name;
        _stops = SortStops(copy);
        AffectedProperties = ComputeAffectedProperties(_stops);
        Impact = AnimatableProperties.GetStyleImpact(AffectedProperties);
    }

    /// <summary>Creates a new immutable keyframe animation from a span of stops.</summary>
    public KeyframeAnimation(string name, ReadOnlySpan<KeyframeStop> stops)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        if (stops.IsEmpty)
        {
            throw new ArgumentException("KeyframeAnimation requires at least one KeyframeStop.", nameof(stops));
        }

        var copy = new KeyframeStop[stops.Length];
        for (var i = 0; i < stops.Length; i++)
        {
            ValidateStop(in stops[i]);
            copy[i] = stops[i];
        }

        Name = name;
        _stops = SortStops(copy);
        AffectedProperties = ComputeAffectedProperties(_stops);
        Impact = AnimatableProperties.GetStyleImpact(AffectedProperties);
    }

    /// <summary>Registered <c>@keyframes</c> identifier.</summary>
    public string Name { get; }

    /// <summary>Stops sorted in ascending order of <see cref="KeyframeStop.Offset"/>.</summary>
    public IReadOnlyList<KeyframeStop> Stops => _stops;

    /// <summary>Union of all animatable properties targeted across all stops.</summary>
    public AnimatableProperty AffectedProperties { get; }

    /// <summary>Precomputed rendering pipeline impact (<c>CompositorOnly</c> / <c>PaintOnly</c> / <c>LayoutAffecting</c>).</summary>
    public StyleChangeImpact Impact { get; }

    internal ReadOnlySpan<KeyframeStop> StopsSpan => _stops;

    private static void ValidateStop(in KeyframeStop stop)
    {
        if (!float.IsFinite(stop.Offset) || stop.Offset < 0f || stop.Offset > 1f)
        {
            throw new ArgumentOutOfRangeException(nameof(stop), stop.Offset, "KeyframeStop.Offset must be finite and in [0, 1].");
        }
    }

    private static KeyframeStop[] SortStops(KeyframeStop[] stops)
    {
        // Insertion sort is stable and fast for typical keyframe counts (2..16 stops).
        for (var i = 1; i < stops.Length; i++)
        {
            var current = stops[i];
            var j = i - 1;
            while (j >= 0 && stops[j].Offset > current.Offset)
            {
                stops[j + 1] = stops[j];
                j--;
            }
            stops[j + 1] = current;
        }
        return stops;
    }

    private static AnimatableProperty ComputeAffectedProperties(KeyframeStop[] stops)
    {
        var mask = AnimatableProperty.None;
        for (var i = 0; i < stops.Length; i++)
        {
            mask |= stops[i].DefinedProperties;
        }
        return mask;
    }
}

/// <summary>
/// Declarative CSS <c>animation</c> playback specification referencing a named <see cref="KeyframeAnimation"/>.
/// </summary>
public readonly record struct AnimationSpec
{
    /// <summary>Creates a keyframe animation playback specification.</summary>
    public AnimationSpec(
        string name,
        float durationMs,
        float delayMs = 0f,
        CssEasing? easing = null,
        float iterationCount = 1f,
        AnimationDirection direction = AnimationDirection.Normal,
        AnimationFillMode fillMode = AnimationFillMode.None,
        AnimationPlayState playState = AnimationPlayState.Running)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        if (!float.IsFinite(durationMs) || durationMs < 0f)
        {
            throw new ArgumentOutOfRangeException(nameof(durationMs), durationMs, "Animation duration must be finite and >= 0.");
        }
        if (!float.IsFinite(delayMs))
        {
            throw new ArgumentOutOfRangeException(nameof(delayMs), delayMs, "Animation delay must be finite.");
        }
        if (float.IsNaN(iterationCount) || iterationCount < 0f)
        {
            throw new ArgumentOutOfRangeException(nameof(iterationCount), iterationCount, "IterationCount must be >= 0 or PositiveInfinity.");
        }

        Name = name;
        DurationMs = durationMs;
        DelayMs = delayMs;
        Easing = easing ?? CssEasing.Ease;
        IterationCount = iterationCount;
        Direction = direction;
        FillMode = fillMode;
        PlayState = playState;
    }

    /// <summary>Name of the <see cref="KeyframeAnimation"/> registered in <see cref="AnimationRegistry"/>.</summary>
    public string Name { get; init; }

    /// <summary>Single-iteration duration in milliseconds.</summary>
    public float DurationMs { get; init; }

    /// <summary>Start delay in milliseconds (negative values begin partway through).</summary>
    public float DelayMs { get; init; }

    /// <summary>Default timing function applied across keyframe segments.</summary>
    public CssEasing Easing { get; init; }

    /// <summary>Iteration count (<see cref="float.PositiveInfinity"/> repeats forever until cancelled or node destroyed).</summary>
    public float IterationCount { get; init; }

    /// <summary>Iteration playback direction (<c>normal</c>, <c>reverse</c>, <c>alternate</c>, <c>alternate-reverse</c>).</summary>
    public AnimationDirection Direction { get; init; }

    /// <summary>Fill behavior before delay and after completion.</summary>
    public AnimationFillMode FillMode { get; init; }

    /// <summary>Whether playback is running or paused (<c>animation-play-state</c>).</summary>
    public AnimationPlayState PlayState { get; init; }
}

/// <summary>
/// Zero-reflection parser for CSS <c>animation</c> shorthand strings
/// (e.g. <c>"spin 1s linear infinite"</c>, <c>"fadeIn 250ms ease-out 50ms 1 normal forwards"</c>, or <c>"none"</c>).
/// </summary>
public static class CssAnimationParser
{
    public static bool TryParse(ReadOnlySpan<char> input, out Optional<AnimationSpec> spec)
    {
        spec = Optional<AnimationSpec>.None;
        var span = input.Trim();
        if (span.IsEmpty) return false;
        if (span.Equals("none", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        // Take first comma-separated animation layer when multiple are supplied
        var comma = IndexOfTopLevelComma(span);
        if (comma >= 0) span = span[..comma].Trim();
        if (span.IsEmpty) return false;

        var hasDuration = false;
        var hasDelay = false;
        var durationMs = 0f;
        var delayMs = 0f;
        var hasEasing = false;
        var easing = CssEasing.Ease;
        var hasIteration = false;
        var iterationCount = 1f;
        var hasDirection = false;
        var direction = AnimationDirection.Normal;
        var hasFillMode = false;
        var fillMode = AnimationFillMode.None;
        var hasPlayState = false;
        var playState = AnimationPlayState.Running;
        string? name = null;

        var pos = 0;
        while (pos < span.Length)
        {
            while (pos < span.Length && char.IsWhiteSpace(span[pos])) pos++;
            if (pos >= span.Length) break;

            var start = pos;
            var paren = 0;
            while (pos < span.Length)
            {
                var ch = span[pos];
                if (ch == '(') paren++;
                else if (ch == ')' && paren > 0) paren--;
                else if (char.IsWhiteSpace(ch) && paren == 0) break;
                pos++;
            }
            var tok = span.Slice(start, pos - start);

            if (CssTransitionParser.TryParseTimeMs(tok, out var ms))
            {
                if (!hasDuration)
                {
                    if (ms < 0f) return false;
                    durationMs = ms;
                    hasDuration = true;
                }
                else if (!hasDelay)
                {
                    delayMs = ms;
                    hasDelay = true;
                }
                else
                {
                    return false;
                }
                continue;
            }

            if (!hasEasing && CssEasing.TryParse(tok, out var parsedEasing))
            {
                easing = parsedEasing;
                hasEasing = true;
                continue;
            }

            if (!hasIteration && TryParseIterationCount(tok, out var iter))
            {
                iterationCount = iter;
                hasIteration = true;
                continue;
            }

            if (!hasDirection && TryParseDirection(tok, out var dir))
            {
                direction = dir;
                hasDirection = true;
                continue;
            }

            if (!hasFillMode && TryParseFillMode(tok, out var fm))
            {
                fillMode = fm;
                hasFillMode = true;
                continue;
            }

            if (!hasPlayState && TryParsePlayState(tok, out var ps))
            {
                playState = ps;
                hasPlayState = true;
                continue;
            }

            if (name is null)
            {
                if (tok.Equals("none", StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
                name = tok.ToString();
                continue;
            }

            return false;
        }

        if (string.IsNullOrWhiteSpace(name))
        {
            return false;
        }

        spec = new AnimationSpec(name, durationMs, delayMs, easing, iterationCount, direction, fillMode, playState);
        return true;
    }

    public static bool TryParseIterationCount(ReadOnlySpan<char> tok, out float count)
    {
        count = 1f;
        tok = tok.Trim();
        if (tok.Equals("infinite", StringComparison.OrdinalIgnoreCase))
        {
            count = float.PositiveInfinity;
            return true;
        }
        if (float.TryParse(tok, NumberStyles.Float, CultureInfo.InvariantCulture, out var val) && float.IsFinite(val) && val >= 0f)
        {
            count = val;
            return true;
        }
        return false;
    }

    public static bool TryParseDirection(ReadOnlySpan<char> tok, out AnimationDirection direction)
    {
        tok = tok.Trim();
        if (tok.Equals("normal", StringComparison.OrdinalIgnoreCase)) { direction = AnimationDirection.Normal; return true; }
        if (tok.Equals("reverse", StringComparison.OrdinalIgnoreCase)) { direction = AnimationDirection.Reverse; return true; }
        if (tok.Equals("alternate", StringComparison.OrdinalIgnoreCase)) { direction = AnimationDirection.Alternate; return true; }
        if (tok.Equals("alternate-reverse", StringComparison.OrdinalIgnoreCase)) { direction = AnimationDirection.AlternateReverse; return true; }
        direction = AnimationDirection.Normal;
        return false;
    }

    public static bool TryParseFillMode(ReadOnlySpan<char> tok, out AnimationFillMode fillMode)
    {
        tok = tok.Trim();
        if (tok.Equals("none", StringComparison.OrdinalIgnoreCase)) { fillMode = AnimationFillMode.None; return true; }
        if (tok.Equals("forwards", StringComparison.OrdinalIgnoreCase)) { fillMode = AnimationFillMode.Forwards; return true; }
        if (tok.Equals("backwards", StringComparison.OrdinalIgnoreCase)) { fillMode = AnimationFillMode.Backwards; return true; }
        if (tok.Equals("both", StringComparison.OrdinalIgnoreCase)) { fillMode = AnimationFillMode.Both; return true; }
        fillMode = AnimationFillMode.None;
        return false;
    }

    public static bool TryParsePlayState(ReadOnlySpan<char> tok, out AnimationPlayState playState)
    {
        tok = tok.Trim();
        if (tok.Equals("running", StringComparison.OrdinalIgnoreCase)) { playState = AnimationPlayState.Running; return true; }
        if (tok.Equals("paused", StringComparison.OrdinalIgnoreCase)) { playState = AnimationPlayState.Paused; return true; }
        playState = AnimationPlayState.Running;
        return false;
    }

    private static int IndexOfTopLevelComma(ReadOnlySpan<char> span)
    {
        var depth = 0;
        for (var i = 0; i < span.Length; i++)
        {
            var c = span[i];
            if (c == '(') depth++;
            else if (c == ')' && depth > 0) depth--;
            else if (c == ',' && depth == 0) return i;
        }
        return -1;
    }
}

/// <summary>
/// Registry storing named <see cref="KeyframeAnimation"/> definitions for lookup by <see cref="AnimationController"/>.
/// </summary>
public sealed class AnimationRegistry
{
    private readonly Dictionary<string, KeyframeAnimation> _animations = new(StringComparer.Ordinal);

    /// <summary>Number of registered keyframe animations.</summary>
    public int Count => _animations.Count;

    /// <summary>Registers (or replaces) a named <see cref="KeyframeAnimation"/>.</summary>
    public AnimationRegistry Register(KeyframeAnimation animation)
    {
        ArgumentNullException.ThrowIfNull(animation);
        _animations[animation.Name] = animation;
        return this;
    }

    /// <summary>Attempts to retrieve a registered <see cref="KeyframeAnimation"/> by name.</summary>
    public bool TryGet(string name, out KeyframeAnimation? animation)
    {
        if (string.IsNullOrEmpty(name))
        {
            animation = null;
            return false;
        }
        return _animations.TryGetValue(name, out animation);
    }

    /// <summary>Removes a registered keyframe animation by name.</summary>
    public bool Unregister(string name) => !string.IsNullOrEmpty(name) && _animations.Remove(name);

    /// <summary>Removes all registered keyframe animations.</summary>
    public void Clear() => _animations.Clear();
}

/// <summary>
/// Opt-in smooth color transition options for <see cref="ThemeSwitchCoordinator.SwitchTheme(NodeArena, NodeId, in ResolvedTheme, StyleSheetCache, AnimationController?, ThemeTransitionOptions)"/>
/// (decision <c>D-04</c>: theme switches default to instant 0-overhead single-frame switches).
/// </summary>
public readonly record struct ThemeTransitionOptions
{
    /// <summary>Initializes default disabled options (<c>Enabled = false, DurationMs = 200, Easing = Ease, RespectSeedMotion = true</c>).</summary>
    public ThemeTransitionOptions()
        : this(enabled: false, durationMs: 200f, easing: CssEasing.Ease, respectSeedMotion: true)
    {
    }

    /// <summary>Creates opt-in theme transition options.</summary>
    public ThemeTransitionOptions(
        bool enabled,
        float durationMs = 200f,
        CssEasing? easing = null,
        bool respectSeedMotion = true)
    {
        if (!float.IsFinite(durationMs) || durationMs < 0f)
        {
            throw new ArgumentOutOfRangeException(nameof(durationMs), durationMs, "Theme transition duration must be finite and >= 0.");
        }

        Enabled = enabled;
        DurationMs = durationMs;
        Easing = easing ?? CssEasing.Ease;
        RespectSeedMotion = respectSeedMotion;
    }

    /// <summary>When <see langword="true"/>, live nodes smoothly transition <c>Background</c>, <c>Color</c>, and <c>BorderColor</c> without relayout.</summary>
    public bool Enabled { get; init; }

    /// <summary>Duration of the opt-in color transition in milliseconds (default 200 ms).</summary>
    public float DurationMs { get; init; }

    /// <summary>Timing curve applied to theme color interpolation (default <see cref="CssEasing.Ease"/>).</summary>
    public CssEasing Easing { get; init; }

    /// <summary>When <see langword="true"/> (default), <c>SeedToken.Motion == false</c> snaps immediately in 0 frames.</summary>
    public bool RespectSeedMotion { get; init; }

    /// <summary>Disabled theme transition (instant single-frame switch).</summary>
    public static ThemeTransitionOptions Disabled => new(enabled: false);

    /// <summary>Enabled smooth <c>PaintOnly</c> theme color transition preset.</summary>
    public static ThemeTransitionOptions Smooth(
        float durationMs = 200f,
        CssEasing? easing = null,
        bool respectSeedMotion = true)
        => new(enabled: true, durationMs: durationMs, easing: easing, respectSeedMotion: respectSeedMotion);
}

/// <summary>
/// Telemetry returned by <see cref="AnimationController.Advance(NodeArena, double)"/>.
/// </summary>
public readonly record struct AnimationTickStats(
    int ActiveTransitions,
    int ActiveKeyframes,
    int CompletedCount,
    int PrunedDeadNodes,
    StyleChangeImpact Impact)
{
    /// <summary>Total active animations remaining after this tick.</summary>
    public int TotalActive => ActiveTransitions + ActiveKeyframes;
}

/// <summary>
/// Compact 16-byte value container storing any animatable property value (scalar float, RGBA color, or EdgeInsets) without boxing.
/// </summary>
internal readonly record struct AnimatableValue(float F0, float F1, float F2, float F3)
{
    public static AnimatableValue FromFloat(float value) => new(value, 0f, 0f, 0f);

    public static AnimatableValue FromColor(ColorRgba color) => new(color.R, color.G, color.B, color.A);

    public static AnimatableValue FromPackedColor(uint packed)
        => new((packed >> 16) & 0xFFu, (packed >> 8) & 0xFFu, packed & 0xFFu, (packed >> 24) & 0xFFu);

    public static AnimatableValue FromEdgeInsets(EdgeInsets insets)
        => new(insets.Top, insets.Right, insets.Bottom, insets.Left);

    public float AsFloat() => F0;

    public ColorRgba AsColor() => new(
        (byte)Math.Clamp(MathF.Round(F0, MidpointRounding.AwayFromZero), 0f, 255f),
        (byte)Math.Clamp(MathF.Round(F1, MidpointRounding.AwayFromZero), 0f, 255f),
        (byte)Math.Clamp(MathF.Round(F2, MidpointRounding.AwayFromZero), 0f, 255f),
        (byte)Math.Clamp(MathF.Round(F3, MidpointRounding.AwayFromZero), 0f, 255f));

    public uint AsPackedColor() => AsColor().Packed;

    public EdgeInsets AsEdgeInsets(bool clampNonNegative = false) => clampNonNegative
        ? new(MathF.Max(0f, F0), MathF.Max(0f, F1), MathF.Max(0f, F2), MathF.Max(0f, F3))
        : new(F0, F1, F2, F3);

    public static AnimatableValue Lerp(AnimatableProperty property, in AnimatableValue from, in AnimatableValue to, float easedT)
    {
        if (easedT == 0f) return from;
        if (easedT == 1f) return to;

        return property switch
        {
            AnimatableProperty.Background or AnimatableProperty.Color or AnimatableProperty.BorderColor => new(
                Math.Clamp(from.F0 + (to.F0 - from.F0) * easedT, 0f, 255f),
                Math.Clamp(from.F1 + (to.F1 - from.F1) * easedT, 0f, 255f),
                Math.Clamp(from.F2 + (to.F2 - from.F2) * easedT, 0f, 255f),
                Math.Clamp(from.F3 + (to.F3 - from.F3) * easedT, 0f, 255f)),
            AnimatableProperty.Padding or AnimatableProperty.Margin => new(
                from.F0 + (to.F0 - from.F0) * easedT,
                from.F1 + (to.F1 - from.F1) * easedT,
                from.F2 + (to.F2 - from.F2) * easedT,
                from.F3 + (to.F3 - from.F3) * easedT),
            _ => new(from.F0 + (to.F0 - from.F0) * easedT, 0f, 0f, 0f)
        };
    }
}

/// <summary>
/// Unmanaged snapshot of a node's pre-animation values used as implicit 0%/100% stops and <c>FillMode.None</c> restoration.
/// </summary>
internal struct NodePropertySnapshot
{
    public float Opacity;
    public float TranslateX;
    public float TranslateY;
    public float ScaleX;
    public float ScaleY;
    public float RotationDeg;
    public uint BackgroundRgba;
    public uint TextColorRgba;
    public uint BorderColorRgba;
    public float BorderRadius;
    public bool HasExplicitWidth;
    public float Width;
    public bool HasExplicitHeight;
    public float Height;
    public float FontSize;
    public EdgeInsets Padding;
    public EdgeInsets Margin;

    public static NodePropertySnapshot Capture(NodeArena arena, NodeId node)
    {
        ref var visual = ref arena.GetVisualStyle(node);
        ref var layout = ref arena.GetLayoutSpec(node);
        var transform = StyleResolver.GetCompositorTransform(arena, node);
        return new NodePropertySnapshot
        {
            Opacity = visual.Opacity,
            TranslateX = visual.TranslateX,
            TranslateY = visual.TranslateY,
            ScaleX = transform.ScaleX,
            ScaleY = transform.ScaleY,
            RotationDeg = transform.RotationDeg,
            BackgroundRgba = visual.BackgroundRgba,
            TextColorRgba = visual.TextColorRgba,
            BorderColorRgba = visual.BorderColorRgba,
            BorderRadius = visual.BorderRadius,
            HasExplicitWidth = layout.HasExplicitWidth,
            Width = layout.Width,
            HasExplicitHeight = layout.HasExplicitHeight,
            Height = layout.Height,
            FontSize = visual.FontSize,
            Padding = layout.Padding,
            Margin = layout.Margin
        };
    }

    public readonly AnimatableValue GetValue(AnimatableProperty singleProperty) => singleProperty switch
    {
        AnimatableProperty.Opacity => AnimatableValue.FromFloat(Opacity),
        AnimatableProperty.TranslateX => AnimatableValue.FromFloat(TranslateX),
        AnimatableProperty.TranslateY => AnimatableValue.FromFloat(TranslateY),
        AnimatableProperty.ScaleX => AnimatableValue.FromFloat(ScaleX),
        AnimatableProperty.ScaleY => AnimatableValue.FromFloat(ScaleY),
        AnimatableProperty.RotationDeg => AnimatableValue.FromFloat(RotationDeg),
        AnimatableProperty.Background => AnimatableValue.FromPackedColor(BackgroundRgba),
        AnimatableProperty.Color => AnimatableValue.FromPackedColor(TextColorRgba),
        AnimatableProperty.BorderColor => AnimatableValue.FromPackedColor(BorderColorRgba),
        AnimatableProperty.BorderRadius => AnimatableValue.FromFloat(BorderRadius),
        AnimatableProperty.Width => AnimatableValue.FromFloat(Width),
        AnimatableProperty.Height => AnimatableValue.FromFloat(Height),
        AnimatableProperty.FontSize => AnimatableValue.FromFloat(FontSize),
        AnimatableProperty.Padding => AnimatableValue.FromEdgeInsets(Padding),
        AnimatableProperty.Margin => AnimatableValue.FromEdgeInsets(Margin),
        _ => default
    };
}

/// <summary>
/// Frame-driven, zero-allocation steady-state animation controller executing CSS transitions and <c>@keyframes</c>
/// animations against a <see cref="NodeArena"/> with a controllable frame clock (<see cref="Advance(NodeArena, double)"/>).
/// </summary>
public sealed class AnimationController
{
    private struct ActiveTransition
    {
        public ulong Key;
        public NodeId Node;
        public AnimatableProperty Property;
        public AnimatableValue From;
        public AnimatableValue To;
        public AnimatableValue Current;
        public double ElapsedMs;
        public float DurationMs;
        public float DelayMs;
        public CssEasing Easing;
        public bool HasAppliedCurrent;
    }

    private struct ActiveKeyframeAnimation
    {
        public ulong Key;
        public NodeId Node;
        public KeyframeAnimation Animation;
        public AnimationSpec Spec;
        public NodePropertySnapshot BaseValues;
        public double ElapsedMs;
        public bool HasAppliedAny;
    }

    private ActiveTransition[] _transitions;
    private int _transitionCount;
    private readonly Dictionary<ulong, int> _transitionIndex;
    private readonly Dictionary<NodeId, AnimatableProperty> _nodeTransitionMasks;

    private ActiveKeyframeAnimation[] _keyframes;
    private int _keyframeCount;
    private readonly Dictionary<ulong, int> _keyframeIndex;
    private readonly Dictionary<NodeId, AnimatableProperty> _nodeKeyframeMasks;

    private bool _motionEnabled = true;

    /// <summary>Creates a new <see cref="AnimationController"/> with an optional shared <see cref="AnimationRegistry"/>.</summary>
    public AnimationController(AnimationRegistry? registry = null, int initialCapacity = 16)
    {
        var cap = Math.Max(4, initialCapacity);
        Registry = registry ?? new AnimationRegistry();
        _transitions = new ActiveTransition[cap];
        _transitionIndex = new Dictionary<ulong, int>(cap);
        _nodeTransitionMasks = new Dictionary<NodeId, AnimatableProperty>(cap);
        _keyframes = new ActiveKeyframeAnimation[Math.Max(4, cap / 2)];
        _keyframeIndex = new Dictionary<ulong, int>(Math.Max(4, cap / 2));
        _nodeKeyframeMasks = new Dictionary<NodeId, AnimatableProperty>(Math.Max(4, cap / 2));
    }

    /// <summary>Registry of named <see cref="KeyframeAnimation"/> definitions.</summary>
    public AnimationRegistry Registry { get; }

    /// <summary>Optional zero-allocation sink receiving 2D compositor transform updates (<c>ScaleX</c>, <c>ScaleY</c>, <c>RotationDeg</c>).</summary>
    public IAnimationTransformSink? TransformSink { get; set; }

    /// <summary>
    /// Global motion toggle (aligned with AntD <c>SeedToken.Motion</c> and OS reduced-motion preferences).
    /// When <see langword="false"/>, transitions and animations snap immediately to their target in 0 frames.
    /// </summary>
    public bool MotionEnabled
    {
        get => _motionEnabled;
        set => _motionEnabled = value;
    }

    /// <summary>True while at least one transition or keyframe animation is active.</summary>
    public bool HasActiveAnimations => _transitionCount > 0 || _keyframeCount > 0;

    /// <summary>Number of currently active property transitions.</summary>
    public int ActiveTransitionCount => _transitionCount;

    /// <summary>Number of currently active <c>@keyframes</c> animations.</summary>
    public int ActiveKeyframeCount => _keyframeCount;

    /// <summary>Synchronizes <see cref="MotionEnabled"/> from a resolved theme's <c>SeedToken.Motion</c>.</summary>
    public void ApplyThemeMotion(in ResolvedTheme theme) => _motionEnabled = theme.Alias.Map.Seed.Motion;

    /// <summary>Attaches this controller to <paramref name="arena"/> so CSS rules declaring <c>transition</c>/<c>animation</c> drive automatically.</summary>
    public void AttachToArena(NodeArena arena) => StyleResolver.AttachAnimationController(arena, this);

    /// <summary>Starts or mid-flight retargets a scalar float transition on <paramref name="node"/>.</summary>
    public bool StartTransition(
        NodeArena arena,
        NodeId node,
        AnimatableProperty property,
        float from,
        float to,
        float durationMs,
        CssEasing? easing = null,
        float delayMs = 0f)
    {
        ValidateSingleFloatProperty(property);
        return StartTransitionCore(
            arena, node, property,
            AnimatableValue.FromFloat(from),
            AnimatableValue.FromFloat(to),
            durationMs, delayMs, easing ?? CssEasing.Ease);
    }

    /// <summary>Starts or retargets a scalar float transition from the node's current value to <paramref name="to"/>.</summary>
    public bool StartTransition(
        NodeArena arena,
        NodeId node,
        AnimatableProperty property,
        float to,
        float durationMs,
        CssEasing? easing = null,
        float delayMs = 0f)
    {
        ArgumentNullException.ThrowIfNull(arena);
        if (!arena.IsAlive(node)) return false;
        ValidateSingleFloatProperty(property);
        var from = ReadCurrentPropertyValue(arena, node, property);
        return StartTransitionCore(
            arena, node, property, from, AnimatableValue.FromFloat(to),
            durationMs, delayMs, easing ?? CssEasing.Ease);
    }

    /// <summary>Starts or mid-flight retargets a color transition (<c>Background</c>, <c>Color</c>, or <c>BorderColor</c>).</summary>
    public bool StartTransition(
        NodeArena arena,
        NodeId node,
        AnimatableProperty property,
        ColorRgba from,
        ColorRgba to,
        float durationMs,
        CssEasing? easing = null,
        float delayMs = 0f)
    {
        ValidateSingleColorProperty(property);
        return StartTransitionCore(
            arena, node, property,
            AnimatableValue.FromColor(from),
            AnimatableValue.FromColor(to),
            durationMs, delayMs, easing ?? CssEasing.Ease);
    }

    /// <summary>Starts or retargets a color transition from the node's current color to <paramref name="to"/>.</summary>
    public bool StartTransition(
        NodeArena arena,
        NodeId node,
        AnimatableProperty property,
        ColorRgba to,
        float durationMs,
        CssEasing? easing = null,
        float delayMs = 0f)
    {
        ArgumentNullException.ThrowIfNull(arena);
        if (!arena.IsAlive(node)) return false;
        ValidateSingleColorProperty(property);
        var from = ReadCurrentPropertyValue(arena, node, property);
        return StartTransitionCore(
            arena, node, property, from, AnimatableValue.FromColor(to),
            durationMs, delayMs, easing ?? CssEasing.Ease);
    }

    /// <summary>Starts or mid-flight retargets a box spacing transition (<c>Padding</c> or <c>Margin</c>).</summary>
    public bool StartTransition(
        NodeArena arena,
        NodeId node,
        AnimatableProperty property,
        EdgeInsets from,
        EdgeInsets to,
        float durationMs,
        CssEasing? easing = null,
        float delayMs = 0f)
    {
        ValidateSingleEdgeProperty(property);
        return StartTransitionCore(
            arena, node, property,
            AnimatableValue.FromEdgeInsets(from),
            AnimatableValue.FromEdgeInsets(to),
            durationMs, delayMs, easing ?? CssEasing.Ease);
    }

    /// <summary>Starts a registered <c>@keyframes</c> animation on <paramref name="node"/> by looking up <c>spec.Name</c> in <see cref="Registry"/>.</summary>
    public bool StartAnimation(NodeArena arena, NodeId node, AnimationSpec spec)
    {
        ArgumentNullException.ThrowIfNull(arena);
        if (!arena.IsAlive(node)) return false;
        if (!Registry.TryGet(spec.Name, out var animation) || animation is null)
        {
            return false;
        }
        return StartAnimation(arena, node, animation, spec);
    }

    /// <summary>Starts an explicit <see cref="KeyframeAnimation"/> on <paramref name="node"/> with <paramref name="spec"/>.</summary>
    public bool StartAnimation(NodeArena arena, NodeId node, KeyframeAnimation animation, AnimationSpec spec)
    {
        ArgumentNullException.ThrowIfNull(arena);
        ArgumentNullException.ThrowIfNull(animation);
        if (!arena.IsAlive(node)) return false;

        var nameAtom = CssAtomRegistry.Intern(spec.Name);
        var key = MakeKey(node, nameAtom);

        NodePropertySnapshot baseValues;
        var existingIdx = -1;
        if (_keyframeIndex.TryGetValue(key, out var idx))
        {
            existingIdx = idx;
            baseValues = _keyframes[idx].BaseValues;
        }
        else
        {
            baseValues = NodePropertySnapshot.Capture(arena, node);
        }

        // Global motion-off or zero iterations/duration: snap immediately without leaving an active animation.
        if (!_motionEnabled || spec.IterationCount <= 0f || (spec.DurationMs <= 0f && spec.DelayMs <= 0f))
        {
            if (existingIdx >= 0)
            {
                RemoveKeyframeAt(existingIdx);
            }

            if (spec.IterationCount > 0f && !float.IsPositiveInfinity(spec.IterationCount)
                && spec.FillMode is AnimationFillMode.Forwards or AnimationFillMode.Both)
            {
                var finalProgress = ComputeFinalDirectedProgress(spec.IterationCount, spec.Direction);
                ApplyKeyframeAtProgress(arena, node, animation, in spec, in baseValues, finalProgress, beforeFlag: false, TransformSink);
            }
            else if (float.IsPositiveInfinity(spec.IterationCount)
                && spec.FillMode is AnimationFillMode.Backwards or AnimationFillMode.Both)
            {
                var startReversed = spec.Direction is AnimationDirection.Reverse or AnimationDirection.AlternateReverse;
                ApplyKeyframeAtProgress(arena, node, animation, in spec, in baseValues, startReversed ? 1f : 0f, beforeFlag: true, TransformSink);
            }
            else
            {
                RestoreBaseValues(arena, node, animation.AffectedProperties, in baseValues, TransformSink);
            }
            return false;
        }

        // Negative delay already past total duration -> snap immediately!
        var initialActiveTime = -spec.DelayMs;
        if (!float.IsPositiveInfinity(spec.IterationCount) && initialActiveTime >= (double)spec.DurationMs * spec.IterationCount)
        {
            if (existingIdx >= 0)
            {
                RemoveKeyframeAt(existingIdx);
            }

            if (spec.FillMode is AnimationFillMode.Forwards or AnimationFillMode.Both)
            {
                var finalProgress = ComputeFinalDirectedProgress(spec.IterationCount, spec.Direction);
                ApplyKeyframeAtProgress(arena, node, animation, in spec, in baseValues, finalProgress, beforeFlag: false, TransformSink);
            }
            else
            {
                RestoreBaseValues(arena, node, animation.AffectedProperties, in baseValues, TransformSink);
            }
            return false;
        }

        var entry = new ActiveKeyframeAnimation
        {
            Key = key,
            Node = node,
            Animation = animation,
            Spec = spec,
            BaseValues = baseValues,
            ElapsedMs = 0.0,
            HasAppliedAny = false
        };

        // Apply initial visual state right away (for delay <= 0 or Backwards/Both fill mode).
        if (initialActiveTime >= 0.0)
        {
            var iterPos = spec.DurationMs > 0f ? initialActiveTime / spec.DurationMs : 0.0;
            var iterIndex = (long)Math.Floor(iterPos);
            var rawProgress = (float)(iterPos - iterIndex);
            var directed = IsIterationReversed(spec.Direction, iterIndex) ? (1f - rawProgress) : rawProgress;
            ApplyKeyframeAtProgress(arena, node, animation, in spec, in baseValues, directed, beforeFlag: false, TransformSink);
            entry.HasAppliedAny = true;
        }
        else if (spec.FillMode is AnimationFillMode.Backwards or AnimationFillMode.Both)
        {
            var startReversed = spec.Direction is AnimationDirection.Reverse or AnimationDirection.AlternateReverse;
            ApplyKeyframeAtProgress(arena, node, animation, in spec, in baseValues, startReversed ? 1f : 0f, beforeFlag: true, TransformSink);
            entry.HasAppliedAny = true;
        }

        if (existingIdx >= 0)
        {
            _keyframes[existingIdx] = entry;
            RebuildNodeKeyframeMask(node);
        }
        else
        {
            EnsureKeyframeCapacity(_keyframeCount + 1);
            var newIdx = _keyframeCount++;
            _keyframes[newIdx] = entry;
            _keyframeIndex[key] = newIdx;
            _nodeKeyframeMasks[node] = (_nodeKeyframeMasks.TryGetValue(node, out var prevMask) ? prevMask : AnimatableProperty.None)
                | animation.AffectedProperties;
        }

        return true;
    }

    /// <summary>Returns whether <paramref name="node"/> currently has an active transition matching any flag in <paramref name="properties"/>.</summary>
    public bool HasActiveTransition(NodeId node, AnimatableProperty properties = AnimatableProperty.All)
    {
        return _nodeTransitionMasks.TryGetValue(node, out var mask) && (mask & properties) != 0;
    }

    /// <summary>Returns whether <paramref name="node"/> currently has an active <c>@keyframes</c> animation (optionally filtered by name).</summary>
    public bool HasActiveKeyframeAnimation(NodeId node, string? name = null)
    {
        if (!string.IsNullOrEmpty(name))
        {
            if (!CssAtomRegistry.TryGetId(name, out var nameAtom))
            {
                return false;
            }
            var key = MakeKey(node, nameAtom);
            return _keyframeIndex.ContainsKey(key);
        }

        return _nodeKeyframeMasks.ContainsKey(node);
    }

    /// <summary>Cancels active transitions on <paramref name="node"/> matching <paramref name="properties"/>.</summary>
    public int CancelTransitions(NodeId node, AnimatableProperty properties = AnimatableProperty.All)
    {
        if (!_nodeTransitionMasks.TryGetValue(node, out var mask) || (mask & properties) == 0)
        {
            return 0;
        }

        var removed = 0;
        var toRemove = (uint)(mask & properties);
        while (toRemove != 0)
        {
            var bit = BitOperations.TrailingZeroCount(toRemove);
            var singleProp = (AnimatableProperty)(1u << bit);
            var key = MakeTransitionKey(node, singleProp);
            if (_transitionIndex.TryGetValue(key, out var idx))
            {
                RemoveTransitionAt(idx);
                removed++;
            }
            toRemove &= toRemove - 1u;
        }
        return removed;
    }

    /// <summary>Cancels active <c>@keyframes</c> animations on <paramref name="node"/> (optionally filtered by name).</summary>
    public int CancelAnimation(NodeId node, string? name = null)
    {
        if (!string.IsNullOrEmpty(name))
        {
            if (!CssAtomRegistry.TryGetId(name, out var nameAtom))
            {
                return 0;
            }
            var key = MakeKey(node, nameAtom);
            if (_keyframeIndex.TryGetValue(key, out var idx))
            {
                RemoveKeyframeAt(idx);
                return 1;
            }
            return 0;
        }

        if (!_nodeKeyframeMasks.ContainsKey(node))
        {
            return 0;
        }

        var removed = 0;
        var i = 0;
        while (i < _keyframeCount)
        {
            if (_keyframes[i].Node == node)
            {
                RemoveKeyframeAt(i);
                removed++;
            }
            else
            {
                i++;
            }
        }
        return removed;
    }

    /// <summary>Cancels all transitions and keyframe animations on <paramref name="node"/>.</summary>
    public void CancelAll(NodeId node)
    {
        CancelTransitions(node);
        CancelAnimation(node);
    }

    /// <summary>Cancels all active transitions and keyframe animations across all nodes.</summary>
    public void Clear()
    {
        if (_transitionCount > 0)
        {
            Array.Clear(_transitions, 0, _transitionCount);
            _transitionCount = 0;
            _transitionIndex.Clear();
            _nodeTransitionMasks.Clear();
        }
        if (_keyframeCount > 0)
        {
            Array.Clear(_keyframes, 0, _keyframeCount);
            _keyframeCount = 0;
            _keyframeIndex.Clear();
            _nodeKeyframeMasks.Clear();
        }
    }

    /// <summary>
    /// Advances all active transitions and <c>@keyframes</c> animations by <paramref name="deltaMs"/> milliseconds
    /// using zero steady-state heap allocations, automatically pruning destroyed nodes.
    /// </summary>
    public AnimationTickStats Advance(NodeArena arena, double deltaMs)
        => Advance(arena, deltaMs, TransformSink);

    /// <summary>
    /// Advances all active transitions and <c>@keyframes</c> animations by <paramref name="deltaMs"/> milliseconds,
    /// forwarding animated compositor transform updates to <paramref name="transformSink"/>.
    /// </summary>
    public AnimationTickStats Advance(NodeArena arena, double deltaMs, IAnimationTransformSink? transformSink)
    {
        ArgumentNullException.ThrowIfNull(arena);
        if (!double.IsFinite(deltaMs) || deltaMs < 0.0)
        {
            throw new ArgumentOutOfRangeException(nameof(deltaMs), deltaMs, "Animation deltaMs must be finite and >= 0.");
        }

        if (_transitionCount == 0 && _keyframeCount == 0)
        {
            return new AnimationTickStats(0, 0, 0, 0, StyleChangeImpact.None);
        }

        var completed = 0;
        var pruned = 0;
        var impact = StyleChangeImpact.None;
        const AnimatableProperty matrixTransformMask =
            AnimatableProperty.ScaleX | AnimatableProperty.ScaleY | AnimatableProperty.RotationDeg;

        // 1. Advance active property transitions
        var i = 0;
        while (i < _transitionCount)
        {
            ref var tr = ref _transitions[i];
            if (!arena.IsAlive(tr.Node))
            {
                var deadNode = tr.Node;
                var deadProp = tr.Property;
                RemoveTransitionAt(i);
                if ((deadProp & matrixTransformMask) != 0)
                {
                    transformSink?.OnCompositorTransformChanged(deadNode, in NodeCompositorTransform.Identity);
                }
                pruned++;
                continue;
            }

            if (!_motionEnabled)
            {
                ApplySinglePropertyValue(arena, tr.Node, tr.Property, in tr.To, transformSink);
                impact |= AnimatableProperties.GetStyleImpact(tr.Property);
                RemoveTransitionAt(i);
                completed++;
                continue;
            }

            tr.ElapsedMs += deltaMs;
            var activeTime = tr.ElapsedMs - tr.DelayMs;

            if (activeTime < 0.0)
            {
                if (!tr.HasAppliedCurrent)
                {
                    ApplySinglePropertyValue(arena, tr.Node, tr.Property, in tr.From, transformSink);
                    tr.Current = tr.From;
                    tr.HasAppliedCurrent = true;
                    impact |= AnimatableProperties.GetStyleImpact(tr.Property);
                }
                i++;
                continue;
            }

            if (tr.DurationMs <= 0f || activeTime >= tr.DurationMs)
            {
                ApplySinglePropertyValue(arena, tr.Node, tr.Property, in tr.To, transformSink);
                impact |= AnimatableProperties.GetStyleImpact(tr.Property);
                RemoveTransitionAt(i);
                completed++;
                continue;
            }

            var rawT = (float)(activeTime / tr.DurationMs);
            var easedT = tr.Easing.Evaluate(rawT);
            var nextVal = AnimatableValue.Lerp(tr.Property, in tr.From, in tr.To, easedT);
            if (!tr.HasAppliedCurrent || nextVal != tr.Current)
            {
                ApplySinglePropertyValue(arena, tr.Node, tr.Property, in nextVal, transformSink);
                tr.Current = nextVal;
                tr.HasAppliedCurrent = true;
                impact |= AnimatableProperties.GetStyleImpact(tr.Property);
            }
            i++;
        }

        // 2. Advance active @keyframes animations
        var k = 0;
        while (k < _keyframeCount)
        {
            ref var kf = ref _keyframes[k];
            if (!arena.IsAlive(kf.Node))
            {
                var deadNode = kf.Node;
                var deadAffected = kf.Animation.AffectedProperties;
                RemoveKeyframeAt(k);
                if ((deadAffected & matrixTransformMask) != 0)
                {
                    transformSink?.OnCompositorTransformChanged(deadNode, in NodeCompositorTransform.Identity);
                }
                pruned++;
                continue;
            }

            if (!_motionEnabled)
            {
                if (!float.IsPositiveInfinity(kf.Spec.IterationCount) && kf.Spec.IterationCount > 0f
                    && kf.Spec.FillMode is AnimationFillMode.Forwards or AnimationFillMode.Both)
                {
                    var finalProgress = ComputeFinalDirectedProgress(kf.Spec.IterationCount, kf.Spec.Direction);
                    ApplyKeyframeAtProgress(arena, kf.Node, kf.Animation, in kf.Spec, in kf.BaseValues, finalProgress, beforeFlag: false, transformSink);
                }
                else if (kf.HasAppliedAny)
                {
                    RestoreBaseValues(arena, kf.Node, kf.Animation.AffectedProperties, in kf.BaseValues, transformSink);
                }
                impact |= kf.Animation.Impact;
                RemoveKeyframeAt(k);
                completed++;
                continue;
            }

            if (kf.Spec.PlayState == AnimationPlayState.Paused)
            {
                k++;
                continue;
            }

            kf.ElapsedMs += deltaMs;
            var activeTime = kf.ElapsedMs - kf.Spec.DelayMs;

            if (activeTime < 0.0)
            {
                if (kf.Spec.FillMode is AnimationFillMode.Backwards or AnimationFillMode.Both)
                {
                    var startReversed = kf.Spec.Direction is AnimationDirection.Reverse or AnimationDirection.AlternateReverse;
                    ApplyKeyframeAtProgress(arena, kf.Node, kf.Animation, in kf.Spec, in kf.BaseValues, startReversed ? 1f : 0f, beforeFlag: true, transformSink);
                    kf.HasAppliedAny = true;
                    impact |= kf.Animation.Impact;
                }
                k++;
                continue;
            }

            var isInfinite = float.IsPositiveInfinity(kf.Spec.IterationCount);
            var totalActiveMs = isInfinite ? double.PositiveInfinity : (double)kf.Spec.DurationMs * kf.Spec.IterationCount;

            if (kf.Spec.IterationCount <= 0f || kf.Spec.DurationMs <= 0f || (!isInfinite && activeTime >= totalActiveMs))
            {
                if (kf.Spec.IterationCount > 0f && !isInfinite
                    && kf.Spec.FillMode is AnimationFillMode.Forwards or AnimationFillMode.Both)
                {
                    var finalProgress = ComputeFinalDirectedProgress(kf.Spec.IterationCount, kf.Spec.Direction);
                    ApplyKeyframeAtProgress(arena, kf.Node, kf.Animation, in kf.Spec, in kf.BaseValues, finalProgress, beforeFlag: false, transformSink);
                }
                else if (isInfinite && kf.Spec.FillMode is AnimationFillMode.Forwards or AnimationFillMode.Both)
                {
                    var finalProgress = IsIterationReversed(kf.Spec.Direction, 0L) ? 0f : 1f;
                    ApplyKeyframeAtProgress(arena, kf.Node, kf.Animation, in kf.Spec, in kf.BaseValues, finalProgress, beforeFlag: false, transformSink);
                }
                else
                {
                    RestoreBaseValues(arena, kf.Node, kf.Animation.AffectedProperties, in kf.BaseValues, transformSink);
                }
                impact |= kf.Animation.Impact;
                RemoveKeyframeAt(k);
                completed++;
                continue;
            }

            var iterPos = activeTime / kf.Spec.DurationMs;
            var iterIndex = (long)Math.Floor(iterPos);
            var rawProgress = (float)(iterPos - iterIndex);
            var directed = IsIterationReversed(kf.Spec.Direction, iterIndex) ? (1f - rawProgress) : rawProgress;
            ApplyKeyframeAtProgress(arena, kf.Node, kf.Animation, in kf.Spec, in kf.BaseValues, directed, beforeFlag: false, transformSink);
            kf.HasAppliedAny = true;
            impact |= kf.Animation.Impact;
            k++;
        }

        return new AnimationTickStats(_transitionCount, _keyframeCount, completed, pruned, impact);
    }

    internal bool StartTransitionFromPackedColor(
        NodeArena arena,
        NodeId node,
        AnimatableProperty property,
        uint fromPacked,
        uint toPacked,
        float durationMs,
        CssEasing easing)
    {
        return StartTransitionCore(
            arena, node, property,
            AnimatableValue.FromPackedColor(fromPacked),
            AnimatableValue.FromPackedColor(toPacked),
            durationMs, 0f, easing);
    }

    internal void CancelSingleTransition(NodeId node, AnimatableProperty singleProperty)
    {
        if (_transitionCount == 0) return;
        var key = MakeTransitionKey(node, singleProperty);
        if (_transitionIndex.TryGetValue(key, out var idx))
        {
            RemoveTransitionAt(idx);
        }
    }

    internal void CancelThemeColorTransitionsInSubtree(NodeArena arena, NodeId root)
    {
        if (_transitionCount == 0 || !arena.IsAlive(root)) return;

        CancelSingleTransition(root, AnimatableProperty.Background);
        CancelSingleTransition(root, AnimatableProperty.Color);
        CancelSingleTransition(root, AnimatableProperty.BorderColor);

        var child = arena.GetTopology(root).FirstChild;
        while (!child.IsNone)
        {
            if (arena.IsAlive(child))
            {
                CancelThemeColorTransitionsInSubtree(arena, child);
            }
            child = arena.GetTopology(child).NextSibling;
        }
    }

    internal AnimatableProperty SyncDeclaredStyleTransitions(
        NodeArena arena,
        NodeId node,
        in ComputedStyle previous,
        in ComputedStyle next,
        ReadOnlySpan<TransitionSpec> transitions,
        bool hadPreviousComputed,
        AnimatableProperty suppressedProperties = AnimatableProperty.None)
    {
        var intercepted = AnimatableProperty.None;
        if (!hadPreviousComputed)
        {
            return intercepted;
        }

        // Preserve any already-in-flight transitions on unchanged properties so an unrelated style recalc
        // (e.g. toggling a different attribute) never clobbers the interpolated visual value mid-flight.
        var activeMask = GetActiveTransitionMask(node);
        if (transitions.IsEmpty && activeMask == AnimatableProperty.None)
        {
            return intercepted;
        }

        // Check each animatable property against the last matching transition rule (CSS cascade precedence).
        if ((suppressedProperties & AnimatableProperty.Opacity) == 0) TrySyncFloatTransition(arena, node, AnimatableProperty.Opacity, previous.Opacity, next.Opacity, transitions, activeMask, ref intercepted);
        if ((suppressedProperties & AnimatableProperty.TranslateX) == 0) TrySyncFloatTransition(arena, node, AnimatableProperty.TranslateX, previous.TranslateX, next.TranslateX, transitions, activeMask, ref intercepted);
        if ((suppressedProperties & AnimatableProperty.TranslateY) == 0) TrySyncFloatTransition(arena, node, AnimatableProperty.TranslateY, previous.TranslateY, next.TranslateY, transitions, activeMask, ref intercepted);
        if ((suppressedProperties & AnimatableProperty.ScaleX) == 0) TrySyncFloatTransition(arena, node, AnimatableProperty.ScaleX, previous.ScaleX, next.ScaleX, transitions, activeMask, ref intercepted);
        if ((suppressedProperties & AnimatableProperty.ScaleY) == 0) TrySyncFloatTransition(arena, node, AnimatableProperty.ScaleY, previous.ScaleY, next.ScaleY, transitions, activeMask, ref intercepted);
        if ((suppressedProperties & AnimatableProperty.RotationDeg) == 0) TrySyncFloatTransition(arena, node, AnimatableProperty.RotationDeg, previous.RotationDeg, next.RotationDeg, transitions, activeMask, ref intercepted);
        if ((suppressedProperties & AnimatableProperty.Background) == 0) TrySyncColorTransition(arena, node, AnimatableProperty.Background, previous.BackgroundRgba, next.BackgroundRgba, transitions, activeMask, ref intercepted);
        if ((suppressedProperties & AnimatableProperty.Color) == 0) TrySyncColorTransition(arena, node, AnimatableProperty.Color, previous.TextColorRgba, next.TextColorRgba, transitions, activeMask, ref intercepted);
        if ((suppressedProperties & AnimatableProperty.BorderColor) == 0) TrySyncColorTransition(arena, node, AnimatableProperty.BorderColor, previous.BorderColorRgba, next.BorderColorRgba, transitions, activeMask, ref intercepted);
        if ((suppressedProperties & AnimatableProperty.BorderRadius) == 0) TrySyncFloatTransition(arena, node, AnimatableProperty.BorderRadius, previous.BorderRadius, next.BorderRadius, transitions, activeMask, ref intercepted);
        if ((suppressedProperties & AnimatableProperty.Width) == 0)
        {
            if (previous.HasExplicitWidth && next.HasExplicitWidth)
            {
                TrySyncFloatTransition(arena, node, AnimatableProperty.Width, previous.Width, next.Width, transitions, activeMask, ref intercepted);
            }
            else if ((activeMask & AnimatableProperty.Width) != 0)
            {
                CancelSingleTransition(node, AnimatableProperty.Width);
            }
        }
        if ((suppressedProperties & AnimatableProperty.Height) == 0)
        {
            if (previous.HasExplicitHeight && next.HasExplicitHeight)
            {
                TrySyncFloatTransition(arena, node, AnimatableProperty.Height, previous.Height, next.Height, transitions, activeMask, ref intercepted);
            }
            else if ((activeMask & AnimatableProperty.Height) != 0)
            {
                CancelSingleTransition(node, AnimatableProperty.Height);
            }
        }
        if ((suppressedProperties & AnimatableProperty.FontSize) == 0) TrySyncFloatTransition(arena, node, AnimatableProperty.FontSize, previous.FontSize, next.FontSize, transitions, activeMask, ref intercepted);
        if ((suppressedProperties & AnimatableProperty.Padding) == 0) TrySyncEdgeTransition(arena, node, AnimatableProperty.Padding, previous.Padding, next.Padding, transitions, activeMask, ref intercepted);
        if ((suppressedProperties & AnimatableProperty.Margin) == 0) TrySyncEdgeTransition(arena, node, AnimatableProperty.Margin, previous.Margin, next.Margin, transitions, activeMask, ref intercepted);

        return intercepted;
    }

    internal void RefreshActiveKeyframeBaseValues(NodeId node, in ComputedStyle latest)
    {
        if (!_nodeKeyframeMasks.ContainsKey(node))
        {
            return;
        }

        var updatedBase = new NodePropertySnapshot
        {
            Opacity = latest.Opacity,
            TranslateX = latest.TranslateX,
            TranslateY = latest.TranslateY,
            ScaleX = latest.ScaleX,
            ScaleY = latest.ScaleY,
            RotationDeg = latest.RotationDeg,
            BackgroundRgba = latest.BackgroundRgba,
            TextColorRgba = latest.TextColorRgba,
            BorderColorRgba = latest.BorderColorRgba,
            BorderRadius = latest.BorderRadius,
            HasExplicitWidth = latest.HasExplicitWidth,
            Width = latest.Width,
            HasExplicitHeight = latest.HasExplicitHeight,
            Height = latest.Height,
            FontSize = latest.FontSize,
            Padding = latest.Padding,
            Margin = latest.Margin
        };

        for (var i = 0; i < _keyframeCount; i++)
        {
            if (_keyframes[i].Node == node)
            {
                _keyframes[i].BaseValues = updatedBase;
            }
        }
    }

    private AnimatableProperty GetActiveTransitionMask(NodeId node)
        => _nodeTransitionMasks.TryGetValue(node, out var mask) ? mask : AnimatableProperty.None;

    internal AnimatableProperty GetActiveKeyframePropertyMask(NodeId node)
        => _nodeKeyframeMasks.TryGetValue(node, out var mask) ? mask : AnimatableProperty.None;

    internal void CancelRemovedStyleAnimation(
        NodeId node,
        in Optional<AnimationSpec> previousAnimation,
        in Optional<AnimationSpec> nextAnimation)
    {
        if (!previousAnimation.HasValue || previousAnimation == nextAnimation)
        {
            return;
        }
        // In-place play-state toggle (Running <-> Paused) preserves ElapsedMs without cancelling/restarting.
        if (nextAnimation.HasValue &&
            (previousAnimation.Value with { PlayState = nextAnimation.Value.PlayState }) == nextAnimation.Value)
        {
            if (CssAtomRegistry.TryGetId(nextAnimation.Value.Name, out var nameAtom) &&
                _keyframeIndex.TryGetValue(MakeKey(node, nameAtom), out var idx))
            {
                _keyframes[idx].Spec = nextAnimation.Value;
                return;
            }
        }
        CancelAnimation(node, previousAnimation.Value.Name);
    }

    internal void StartAddedStyleAnimation(
        NodeArena arena,
        NodeId node,
        in Optional<AnimationSpec> previousAnimation,
        in Optional<AnimationSpec> nextAnimation)
    {
        if (!nextAnimation.HasValue || previousAnimation == nextAnimation)
        {
            return;
        }
        if (previousAnimation.HasValue &&
            (previousAnimation.Value with { PlayState = nextAnimation.Value.PlayState }) == nextAnimation.Value &&
            HasActiveKeyframeAnimation(node, nextAnimation.Value.Name))
        {
            return;
        }
        _ = StartAnimation(arena, node, nextAnimation.Value);
    }

    private void TrySyncFloatTransition(
        NodeArena arena,
        NodeId node,
        AnimatableProperty prop,
        float prev,
        float next,
        ReadOnlySpan<TransitionSpec> transitions,
        AnimatableProperty activeMask,
        ref AnimatableProperty intercepted)
    {
        if (prev == next)
        {
            if ((activeMask & prop) != 0) intercepted |= prop;
            return;
        }
        if (!TryFindTransitionSpec(transitions, prop, out var spec))
        {
            if ((activeMask & prop) != 0) CancelTransitions(node, prop);
            return;
        }

        if (StartTransitionCore(
                arena, node, prop,
                AnimatableValue.FromFloat(prev),
                AnimatableValue.FromFloat(next),
                spec.DurationMs, spec.DelayMs, spec.Easing))
        {
            intercepted |= prop;
        }
    }

    private void TrySyncColorTransition(
        NodeArena arena,
        NodeId node,
        AnimatableProperty prop,
        uint prevPacked,
        uint nextPacked,
        ReadOnlySpan<TransitionSpec> transitions,
        AnimatableProperty activeMask,
        ref AnimatableProperty intercepted)
    {
        if (prevPacked == nextPacked)
        {
            if ((activeMask & prop) != 0) intercepted |= prop;
            return;
        }
        if (!TryFindTransitionSpec(transitions, prop, out var spec))
        {
            if ((activeMask & prop) != 0) CancelTransitions(node, prop);
            return;
        }

        if (StartTransitionCore(
                arena, node, prop,
                AnimatableValue.FromPackedColor(prevPacked),
                AnimatableValue.FromPackedColor(nextPacked),
                spec.DurationMs, spec.DelayMs, spec.Easing))
        {
            intercepted |= prop;
        }
    }

    private void TrySyncEdgeTransition(
        NodeArena arena,
        NodeId node,
        AnimatableProperty prop,
        EdgeInsets prev,
        EdgeInsets next,
        ReadOnlySpan<TransitionSpec> transitions,
        AnimatableProperty activeMask,
        ref AnimatableProperty intercepted)
    {
        if (prev == next)
        {
            if ((activeMask & prop) != 0) intercepted |= prop;
            return;
        }
        if (!TryFindTransitionSpec(transitions, prop, out var spec))
        {
            if ((activeMask & prop) != 0) CancelTransitions(node, prop);
            return;
        }

        if (StartTransitionCore(
                arena, node, prop,
                AnimatableValue.FromEdgeInsets(prev),
                AnimatableValue.FromEdgeInsets(next),
                spec.DurationMs, spec.DelayMs, spec.Easing))
        {
            intercepted |= prop;
        }
    }

    private static bool TryFindTransitionSpec(
        ReadOnlySpan<TransitionSpec> transitions,
        AnimatableProperty singleProp,
        out TransitionSpec spec)
    {
        for (var i = transitions.Length - 1; i >= 0; i--)
        {
            if ((transitions[i].Property & singleProp) != 0)
            {
                spec = transitions[i];
                return true;
            }
        }
        spec = default;
        return false;
    }

    private bool StartTransitionCore(
        NodeArena arena,
        NodeId node,
        AnimatableProperty singleProperty,
        AnimatableValue requestedFrom,
        AnimatableValue to,
        float durationMs,
        float delayMs,
        CssEasing easing)
    {
        ArgumentNullException.ThrowIfNull(arena);
        if (!arena.IsAlive(node)) return false;

        if (!float.IsFinite(durationMs) || durationMs < 0f)
        {
            throw new ArgumentOutOfRangeException(nameof(durationMs), durationMs, "Duration must be finite and >= 0.");
        }
        if (!float.IsFinite(delayMs))
        {
            throw new ArgumentOutOfRangeException(nameof(delayMs), delayMs, "Delay must be finite.");
        }

        var key = MakeTransitionKey(node, singleProperty);
        var hasExisting = _transitionIndex.TryGetValue(key, out var existingIdx);

        // Global motion-off or zero effective duration: snap immediately in 0 frames.
        if (!_motionEnabled || (durationMs <= 0f && delayMs <= 0f) || (delayMs < 0f && -delayMs >= durationMs))
        {
            if (hasExisting)
            {
                RemoveTransitionAt(existingIdx);
            }
            ApplySinglePropertyValue(arena, node, singleProperty, in to, TransformSink);
            return false;
        }

        var effectiveFrom = requestedFrom;
        if (hasExisting)
        {
            ref var existing = ref _transitions[existingIdx];
            if (existing.To == to)
            {
                // Already transitioning toward the identical target — restore live interpolated value
                // in case a style commit just overwrote the node with the final static color.
                ApplySinglePropertyValue(arena, node, singleProperty, in existing.Current, TransformSink);
                return true;
            }

            // Mid-flight retargeting: start smoothly from the live interpolated value!
            effectiveFrom = EvaluateTransitionValue(in existing);
        }

        if (effectiveFrom == to)
        {
            if (hasExisting)
            {
                RemoveTransitionAt(existingIdx);
            }
            ApplySinglePropertyValue(arena, node, singleProperty, in to, TransformSink);
            return false;
        }

        var initialCurrent = effectiveFrom;
        if (delayMs < 0f && durationMs > 0f)
        {
            var rawT = Math.Clamp(-delayMs / durationMs, 0f, 1f);
            initialCurrent = AnimatableValue.Lerp(singleProperty, in effectiveFrom, in to, easing.Evaluate(rawT));
        }

        var entry = new ActiveTransition
        {
            Key = key,
            Node = node,
            Property = singleProperty,
            From = effectiveFrom,
            To = to,
            Current = initialCurrent,
            ElapsedMs = 0.0,
            DurationMs = durationMs,
            DelayMs = delayMs,
            Easing = easing,
            HasAppliedCurrent = true
        };

        ApplySinglePropertyValue(arena, node, singleProperty, in initialCurrent, TransformSink);

        if (hasExisting)
        {
            _transitions[existingIdx] = entry;
        }
        else
        {
            EnsureTransitionCapacity(_transitionCount + 1);
            var newIdx = _transitionCount++;
            _transitions[newIdx] = entry;
            _transitionIndex[key] = newIdx;
            _nodeTransitionMasks[node] = (_nodeTransitionMasks.TryGetValue(node, out var prevMask) ? prevMask : AnimatableProperty.None)
                | singleProperty;
        }

        return true;
    }

    private static AnimatableValue EvaluateTransitionValue(in ActiveTransition tr)
    {
        var activeTime = tr.ElapsedMs - tr.DelayMs;
        if (activeTime <= 0.0) return tr.From;
        if (tr.DurationMs <= 0f || activeTime >= tr.DurationMs) return tr.To;
        var rawT = (float)(activeTime / tr.DurationMs);
        return AnimatableValue.Lerp(tr.Property, in tr.From, in tr.To, tr.Easing.Evaluate(rawT));
    }

    private static AnimatableValue ReadCurrentPropertyValue(NodeArena arena, NodeId node, AnimatableProperty singleProperty)
    {
        ref var visual = ref arena.GetVisualStyle(node);
        ref var layout = ref arena.GetLayoutSpec(node);
        return singleProperty switch
        {
            AnimatableProperty.Opacity => AnimatableValue.FromFloat(visual.Opacity),
            AnimatableProperty.TranslateX => AnimatableValue.FromFloat(visual.TranslateX),
            AnimatableProperty.TranslateY => AnimatableValue.FromFloat(visual.TranslateY),
            AnimatableProperty.ScaleX => AnimatableValue.FromFloat(StyleResolver.GetCompositorTransform(arena, node).ScaleX),
            AnimatableProperty.ScaleY => AnimatableValue.FromFloat(StyleResolver.GetCompositorTransform(arena, node).ScaleY),
            AnimatableProperty.RotationDeg => AnimatableValue.FromFloat(StyleResolver.GetCompositorTransform(arena, node).RotationDeg),
            AnimatableProperty.Background => AnimatableValue.FromPackedColor(visual.BackgroundRgba),
            AnimatableProperty.Color => AnimatableValue.FromPackedColor(visual.TextColorRgba),
            AnimatableProperty.BorderColor => AnimatableValue.FromPackedColor(visual.BorderColorRgba),
            AnimatableProperty.BorderRadius => AnimatableValue.FromFloat(visual.BorderRadius),
            AnimatableProperty.Width => AnimatableValue.FromFloat(layout.HasExplicitWidth ? layout.Width : arena.GetBoxModel(node).BorderBox.Width),
            AnimatableProperty.Height => AnimatableValue.FromFloat(layout.HasExplicitHeight ? layout.Height : arena.GetBoxModel(node).BorderBox.Height),
            AnimatableProperty.FontSize => AnimatableValue.FromFloat(visual.FontSize),
            AnimatableProperty.Padding => AnimatableValue.FromEdgeInsets(layout.Padding),
            AnimatableProperty.Margin => AnimatableValue.FromEdgeInsets(layout.Margin),
            _ => default
        };
    }

    private static void ApplySinglePropertyValue(
        NodeArena arena,
        NodeId node,
        AnimatableProperty singleProperty,
        in AnimatableValue value,
        IAnimationTransformSink? sink)
    {
        switch (singleProperty)
        {
            case AnimatableProperty.Opacity:
                arena.GetVisualStyle(node).Opacity = Math.Clamp(value.AsFloat(), 0f, 1f);
                arena.MarkDirty(node, DirtyFlags.Compositor);
                break;

            case AnimatableProperty.TranslateX:
                arena.GetVisualStyle(node).TranslateX = value.AsFloat();
                arena.MarkDirty(node, DirtyFlags.Compositor);
                break;

            case AnimatableProperty.TranslateY:
                arena.GetVisualStyle(node).TranslateY = value.AsFloat();
                arena.MarkDirty(node, DirtyFlags.Compositor);
                break;

            case AnimatableProperty.ScaleX:
            {
                var tr = StyleResolver.GetCompositorTransform(arena, node) with { ScaleX = value.AsFloat() };
                StyleResolver.SetCompositorTransform(arena, node, in tr);
                sink?.OnCompositorTransformChanged(node, in tr);
                break;
            }

            case AnimatableProperty.ScaleY:
            {
                var tr = StyleResolver.GetCompositorTransform(arena, node) with { ScaleY = value.AsFloat() };
                StyleResolver.SetCompositorTransform(arena, node, in tr);
                sink?.OnCompositorTransformChanged(node, in tr);
                break;
            }

            case AnimatableProperty.RotationDeg:
            {
                var tr = StyleResolver.GetCompositorTransform(arena, node) with { RotationDeg = value.AsFloat() };
                StyleResolver.SetCompositorTransform(arena, node, in tr);
                sink?.OnCompositorTransformChanged(node, in tr);
                break;
            }

            case AnimatableProperty.Background:
                arena.GetVisualStyle(node).BackgroundRgba = value.AsPackedColor();
                arena.MarkDirty(node, DirtyFlags.Paint);
                break;

            case AnimatableProperty.Color:
                arena.GetVisualStyle(node).TextColorRgba = value.AsPackedColor();
                arena.MarkDirty(node, DirtyFlags.Paint);
                break;

            case AnimatableProperty.BorderColor:
                arena.GetVisualStyle(node).BorderColorRgba = value.AsPackedColor();
                arena.MarkDirty(node, DirtyFlags.Paint);
                break;

            case AnimatableProperty.BorderRadius:
                arena.GetVisualStyle(node).BorderRadius = MathF.Max(0f, value.AsFloat());
                arena.MarkDirty(node, DirtyFlags.Paint);
                break;

            case AnimatableProperty.Width:
            {
                ref var layout = ref arena.GetLayoutSpec(node);
                layout.HasExplicitWidth = true;
                layout.Width = MathF.Max(0f, value.AsFloat());
                arena.MarkDirty(node, DirtyFlags.Layout | DirtyFlags.Paint);
                break;
            }

            case AnimatableProperty.Height:
            {
                ref var layout = ref arena.GetLayoutSpec(node);
                layout.HasExplicitHeight = true;
                layout.Height = MathF.Max(0f, value.AsFloat());
                arena.MarkDirty(node, DirtyFlags.Layout | DirtyFlags.Paint);
                break;
            }

            case AnimatableProperty.FontSize:
                arena.GetVisualStyle(node).FontSize = MathF.Max(1f, value.AsFloat());
                arena.MarkDirty(node, DirtyFlags.Layout | DirtyFlags.Paint);
                break;

            case AnimatableProperty.Padding:
            {
                var insets = value.AsEdgeInsets(clampNonNegative: true);
                arena.GetLayoutSpec(node).Padding = insets;
                arena.GetBoxModel(node).Padding = insets;
                arena.MarkDirty(node, DirtyFlags.Layout | DirtyFlags.Paint);
                break;
            }

            case AnimatableProperty.Margin:
            {
                var insets = value.AsEdgeInsets(clampNonNegative: false);
                arena.GetLayoutSpec(node).Margin = insets;
                arena.GetBoxModel(node).Margin = insets;
                arena.MarkDirty(node, DirtyFlags.Layout | DirtyFlags.Paint);
                break;
            }
        }
    }

    private static void ApplyKeyframeAtProgress(
        NodeArena arena,
        NodeId node,
        KeyframeAnimation animation,
        in AnimationSpec spec,
        in NodePropertySnapshot baseValues,
        float directedProgress,
        bool beforeFlag,
        IAnimationTransformSink? sink)
    {
        var affected = animation.AffectedProperties;
        if (affected == AnimatableProperty.None) return;

        var stops = animation.StopsSpan;
        ref var visual = ref arena.GetVisualStyle(node);
        ref var layout = ref arena.GetLayoutSpec(node);
        ref var box = ref arena.GetBoxModel(node);

        var hasTransformChannels = (affected & (AnimatableProperty.ScaleX | AnimatableProperty.ScaleY | AnimatableProperty.RotationDeg)) != 0;
        var transform = hasTransformChannels ? StyleResolver.GetCompositorTransform(arena, node) : NodeCompositorTransform.Identity;
        var dirty = DirtyFlags.None;

        var bits = (uint)affected;
        while (bits != 0u)
        {
            var bitIndex = BitOperations.TrailingZeroCount(bits);
            bits &= bits - 1u;
            var prop = (AnimatableProperty)(1u << bitIndex);

            var val = EvaluateKeyframeProperty(stops, prop, in baseValues, directedProgress, spec.Easing, beforeFlag);
            switch (prop)
            {
                case AnimatableProperty.Opacity:
                    visual.Opacity = Math.Clamp(val.AsFloat(), 0f, 1f);
                    dirty |= DirtyFlags.Compositor;
                    break;
                case AnimatableProperty.TranslateX:
                    visual.TranslateX = val.AsFloat();
                    dirty |= DirtyFlags.Compositor;
                    break;
                case AnimatableProperty.TranslateY:
                    visual.TranslateY = val.AsFloat();
                    dirty |= DirtyFlags.Compositor;
                    break;
                case AnimatableProperty.ScaleX:
                    transform = transform with { ScaleX = val.AsFloat() };
                    dirty |= DirtyFlags.Compositor;
                    break;
                case AnimatableProperty.ScaleY:
                    transform = transform with { ScaleY = val.AsFloat() };
                    dirty |= DirtyFlags.Compositor;
                    break;
                case AnimatableProperty.RotationDeg:
                    transform = transform with { RotationDeg = val.AsFloat() };
                    dirty |= DirtyFlags.Compositor;
                    break;
                case AnimatableProperty.Background:
                    visual.BackgroundRgba = val.AsPackedColor();
                    dirty |= DirtyFlags.Paint;
                    break;
                case AnimatableProperty.Color:
                    visual.TextColorRgba = val.AsPackedColor();
                    dirty |= DirtyFlags.Paint;
                    break;
                case AnimatableProperty.BorderColor:
                    visual.BorderColorRgba = val.AsPackedColor();
                    dirty |= DirtyFlags.Paint;
                    break;
                case AnimatableProperty.BorderRadius:
                    visual.BorderRadius = MathF.Max(0f, val.AsFloat());
                    dirty |= DirtyFlags.Paint;
                    break;
                case AnimatableProperty.Width:
                    layout.HasExplicitWidth = true;
                    layout.Width = MathF.Max(0f, val.AsFloat());
                    dirty |= DirtyFlags.Layout | DirtyFlags.Paint;
                    break;
                case AnimatableProperty.Height:
                    layout.HasExplicitHeight = true;
                    layout.Height = MathF.Max(0f, val.AsFloat());
                    dirty |= DirtyFlags.Layout | DirtyFlags.Paint;
                    break;
                case AnimatableProperty.FontSize:
                    visual.FontSize = MathF.Max(1f, val.AsFloat());
                    dirty |= DirtyFlags.Layout | DirtyFlags.Paint;
                    break;
                case AnimatableProperty.Padding:
                {
                    var insets = val.AsEdgeInsets(clampNonNegative: true);
                    layout.Padding = insets;
                    box.Padding = insets;
                    dirty |= DirtyFlags.Layout | DirtyFlags.Paint;
                    break;
                }
                case AnimatableProperty.Margin:
                {
                    var insets = val.AsEdgeInsets(clampNonNegative: false);
                    layout.Margin = insets;
                    box.Margin = insets;
                    dirty |= DirtyFlags.Layout | DirtyFlags.Paint;
                    break;
                }
            }
        }

        if (hasTransformChannels)
        {
            StyleResolver.SetCompositorTransformUnmarked(arena, node, in transform);
            sink?.OnCompositorTransformChanged(node, in transform);
        }

        if (dirty != DirtyFlags.None)
        {
            arena.MarkDirty(node, dirty);
        }
    }

    private static AnimatableValue EvaluateKeyframeProperty(
        ReadOnlySpan<KeyframeStop> stops,
        AnimatableProperty prop,
        in NodePropertySnapshot baseValues,
        float directedProgress,
        CssEasing defaultEasing,
        bool beforeFlag)
    {
        var hasPrev = false;
        var prevOffset = 0f;
        var prevVal = baseValues.GetValue(prop);
        var segmentEasing = defaultEasing;

        var hasNext = false;
        var nextOffset = 1f;
        var nextVal = baseValues.GetValue(prop);

        // Pass 1: find the last stop at or before directedProgress (CSS cascade: last duplicate offset wins),
        // and the first stop strictly after directedProgress (so directedProgress == 0f with a 0% stop still
        // evaluates segment [0%, nextStop] with segmentEasing & beforeFlag, preserving steps(jump-start/jump-both)).
        for (var i = 0; i < stops.Length; i++)
        {
            ref readonly var stop = ref stops[i];
            if (!stop.TryGetValue(prop, out var stopVal))
            {
                continue;
            }

            if (stop.Offset <= directedProgress)
            {
                hasPrev = true;
                prevOffset = stop.Offset;
                prevVal = stopVal;
                segmentEasing = stop.Easing.HasValue ? stop.Easing.Value : defaultEasing;
            }
            else if (!hasNext)
            {
                hasNext = true;
                nextOffset = stop.Offset;
                nextVal = stopVal;
                break;
            }
        }

        if (!hasPrev && !hasNext)
        {
            return baseValues.GetValue(prop);
        }

        // If directedProgress is at or past the last explicit stop (e.g. 100%), check if there is an earlier
        // stop so segmentEasing/beforeFlag still apply cleanly at localT == 1f; otherwise return the terminal value.
        if (hasPrev && !hasNext && prevOffset >= 1f - 1e-6f)
        {
            if (beforeFlag)
            {
                var foundEarlier = false;
                var earlierOffset = 0f;
                var earlierVal = baseValues.GetValue(prop);
                var earlierEasing = defaultEasing;
                for (var i = 0; i < stops.Length; i++)
                {
                    ref readonly var stop = ref stops[i];
                    if (!stop.TryGetValue(prop, out var stopVal)) continue;
                    if (stop.Offset < prevOffset - 1e-6f)
                    {
                        foundEarlier = true;
                        earlierOffset = stop.Offset;
                        earlierVal = stopVal;
                        earlierEasing = stop.Easing.HasValue ? stop.Easing.Value : defaultEasing;
                    }
                }
                if (foundEarlier)
                {
                    var spanBefore = prevOffset - earlierOffset;
                    if (spanBefore > 1e-6f)
                    {
                        var easedBefore = earlierEasing.Evaluate(1f, beforeFlag: true);
                        return AnimatableValue.Lerp(prop, in earlierVal, in prevVal, easedBefore);
                    }
                }
            }
            return prevVal;
        }

        var span = nextOffset - prevOffset;
        if (span <= 1e-6f)
        {
            return hasPrev ? prevVal : nextVal;
        }

        var localT = Math.Clamp((directedProgress - prevOffset) / span, 0f, 1f);
        var easedT = segmentEasing.Evaluate(localT, beforeFlag);
        return AnimatableValue.Lerp(prop, in prevVal, in nextVal, easedT);
    }

    private static void RestoreBaseValues(
        NodeArena arena,
        NodeId node,
        AnimatableProperty affected,
        in NodePropertySnapshot baseValues,
        IAnimationTransformSink? sink)
    {
        if (affected == AnimatableProperty.None) return;

        ref var visual = ref arena.GetVisualStyle(node);
        ref var layout = ref arena.GetLayoutSpec(node);
        ref var box = ref arena.GetBoxModel(node);

        var hasTransformChannels = (affected & (AnimatableProperty.ScaleX | AnimatableProperty.ScaleY | AnimatableProperty.RotationDeg)) != 0;
        var transform = hasTransformChannels ? StyleResolver.GetCompositorTransform(arena, node) : NodeCompositorTransform.Identity;
        var dirty = DirtyFlags.None;

        if ((affected & AnimatableProperty.Opacity) != 0) { visual.Opacity = baseValues.Opacity; dirty |= DirtyFlags.Compositor; }
        if ((affected & AnimatableProperty.TranslateX) != 0) { visual.TranslateX = baseValues.TranslateX; dirty |= DirtyFlags.Compositor; }
        if ((affected & AnimatableProperty.TranslateY) != 0) { visual.TranslateY = baseValues.TranslateY; dirty |= DirtyFlags.Compositor; }
        if ((affected & AnimatableProperty.ScaleX) != 0) { transform = transform with { ScaleX = baseValues.ScaleX }; dirty |= DirtyFlags.Compositor; }
        if ((affected & AnimatableProperty.ScaleY) != 0) { transform = transform with { ScaleY = baseValues.ScaleY }; dirty |= DirtyFlags.Compositor; }
        if ((affected & AnimatableProperty.RotationDeg) != 0) { transform = transform with { RotationDeg = baseValues.RotationDeg }; dirty |= DirtyFlags.Compositor; }
        if ((affected & AnimatableProperty.Background) != 0) { visual.BackgroundRgba = baseValues.BackgroundRgba; dirty |= DirtyFlags.Paint; }
        if ((affected & AnimatableProperty.Color) != 0) { visual.TextColorRgba = baseValues.TextColorRgba; dirty |= DirtyFlags.Paint; }
        if ((affected & AnimatableProperty.BorderColor) != 0) { visual.BorderColorRgba = baseValues.BorderColorRgba; dirty |= DirtyFlags.Paint; }
        if ((affected & AnimatableProperty.BorderRadius) != 0) { visual.BorderRadius = baseValues.BorderRadius; dirty |= DirtyFlags.Paint; }
        if ((affected & AnimatableProperty.Width) != 0)
        {
            layout.HasExplicitWidth = baseValues.HasExplicitWidth;
            layout.Width = baseValues.Width;
            dirty |= DirtyFlags.Layout | DirtyFlags.Paint;
        }
        if ((affected & AnimatableProperty.Height) != 0)
        {
            layout.HasExplicitHeight = baseValues.HasExplicitHeight;
            layout.Height = baseValues.Height;
            dirty |= DirtyFlags.Layout | DirtyFlags.Paint;
        }
        if ((affected & AnimatableProperty.FontSize) != 0) { visual.FontSize = baseValues.FontSize; dirty |= DirtyFlags.Layout | DirtyFlags.Paint; }
        if ((affected & AnimatableProperty.Padding) != 0)
        {
            layout.Padding = baseValues.Padding;
            box.Padding = baseValues.Padding;
            dirty |= DirtyFlags.Layout | DirtyFlags.Paint;
        }
        if ((affected & AnimatableProperty.Margin) != 0)
        {
            layout.Margin = baseValues.Margin;
            box.Margin = baseValues.Margin;
            dirty |= DirtyFlags.Layout | DirtyFlags.Paint;
        }

        if (hasTransformChannels)
        {
            StyleResolver.SetCompositorTransformUnmarked(arena, node, in transform);
            sink?.OnCompositorTransformChanged(node, in transform);
        }

        if (dirty != DirtyFlags.None)
        {
            arena.MarkDirty(node, dirty);
        }
    }

    private static bool IsIterationReversed(AnimationDirection direction, long iterationIndex) => direction switch
    {
        AnimationDirection.Normal => false,
        AnimationDirection.Reverse => true,
        AnimationDirection.Alternate => (iterationIndex & 1L) == 1L,
        AnimationDirection.AlternateReverse => (iterationIndex & 1L) == 0L,
        _ => false
    };

    private static float ComputeFinalDirectedProgress(float iterationCount, AnimationDirection direction)
    {
        if (float.IsNaN(iterationCount) || iterationCount <= 0f)
        {
            return IsIterationReversed(direction, 0L) ? 1f : 0f;
        }

        if (float.IsPositiveInfinity(iterationCount))
        {
            return IsIterationReversed(direction, 0L) ? 0f : 1f;
        }

        var floored = Math.Floor(iterationCount);
        var frac = (float)(iterationCount - floored);
        long iterIndex;
        float rawProgress;
        if (frac <= 1e-6f)
        {
            var oddCheck = floored >= long.MaxValue ? 0L : Math.Max(0L, (long)floored - 1L);
            iterIndex = oddCheck;
            rawProgress = 1f;
        }
        else
        {
            iterIndex = floored >= long.MaxValue ? 0L : (long)floored;
            rawProgress = Math.Clamp(frac, 0f, 1f);
        }

        return IsIterationReversed(direction, iterIndex) ? (1f - rawProgress) : rawProgress;
    }

    private void RemoveTransitionAt(int index)
    {
        var removedNode = _transitions[index].Node;
        var removedProp = _transitions[index].Property;
        var removedKey = _transitions[index].Key;
        var lastIdx = --_transitionCount;
        if (index != lastIdx)
        {
            var moved = _transitions[lastIdx];
            _transitions[index] = moved;
            _transitionIndex[moved.Key] = index;
        }
        _transitions[lastIdx] = default;
        _transitionIndex.Remove(removedKey);

        if (_nodeTransitionMasks.TryGetValue(removedNode, out var mask))
        {
            var nextMask = mask & ~removedProp;
            if (nextMask == AnimatableProperty.None)
            {
                _nodeTransitionMasks.Remove(removedNode);
            }
            else
            {
                _nodeTransitionMasks[removedNode] = nextMask;
            }
        }
    }

    private void RemoveKeyframeAt(int index)
    {
        var removedNode = _keyframes[index].Node;
        var removedKey = _keyframes[index].Key;
        var lastIdx = --_keyframeCount;
        if (index != lastIdx)
        {
            var moved = _keyframes[lastIdx];
            _keyframes[index] = moved;
            _keyframeIndex[moved.Key] = index;
        }
        _keyframes[lastIdx] = default;
        _keyframeIndex.Remove(removedKey);
        RebuildNodeKeyframeMask(removedNode);
    }

    private void RebuildNodeKeyframeMask(NodeId node)
    {
        var mask = AnimatableProperty.None;
        for (var i = 0; i < _keyframeCount; i++)
        {
            if (_keyframes[i].Node == node)
            {
                mask |= _keyframes[i].Animation.AffectedProperties;
            }
        }
        if (mask == AnimatableProperty.None)
        {
            _nodeKeyframeMasks.Remove(node);
        }
        else
        {
            _nodeKeyframeMasks[node] = mask;
        }
    }

    private void EnsureTransitionCapacity(int required)
    {
        if (required <= _transitions.Length) return;
        Array.Resize(ref _transitions, Math.Max(required, _transitions.Length * 2));
    }

    private void EnsureKeyframeCapacity(int required)
    {
        if (required <= _keyframes.Length) return;
        Array.Resize(ref _keyframes, Math.Max(required, _keyframes.Length * 2));
    }

    private static ulong MakeTransitionKey(NodeId node, AnimatableProperty singleProperty)
        => ((ulong)node.RawValue << 16) | (uint)BitOperations.TrailingZeroCount((uint)singleProperty);

    private static ulong MakeKey(NodeId node, ushort atom)
        => ((ulong)node.RawValue << 16) | atom;

    private static void ValidateSingleFloatProperty(AnimatableProperty property)
    {
        if (property is not (AnimatableProperty.Opacity
            or AnimatableProperty.TranslateX
            or AnimatableProperty.TranslateY
            or AnimatableProperty.ScaleX
            or AnimatableProperty.ScaleY
            or AnimatableProperty.RotationDeg
            or AnimatableProperty.BorderRadius
            or AnimatableProperty.Width
            or AnimatableProperty.Height
            or AnimatableProperty.FontSize))
        {
            throw new ArgumentException($"Property '{property}' is not a single scalar float AnimatableProperty.", nameof(property));
        }
    }

    private static void ValidateSingleColorProperty(AnimatableProperty property)
    {
        if (property is not (AnimatableProperty.Background
            or AnimatableProperty.Color
            or AnimatableProperty.BorderColor))
        {
            throw new ArgumentException($"Property '{property}' is not a single color AnimatableProperty.", nameof(property));
        }
    }

    private static void ValidateSingleEdgeProperty(AnimatableProperty property)
    {
        if (property is not (AnimatableProperty.Padding or AnimatableProperty.Margin))
        {
            throw new ArgumentException($"Property '{property}' is not a single EdgeInsets AnimatableProperty.", nameof(property));
        }
    }
}
