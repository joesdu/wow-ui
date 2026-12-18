using WowUI.Style;

namespace WowUI.ArcDesign;

/// <summary>
/// Physical damped harmonic oscillator parameters (<c>stiffness</c>, <c>damping</c>, <c>mass</c>),
/// matching Arc's <c>physical(visualDuration, bounce)</c> spring motion system.
/// </summary>
public readonly record struct ArcSpringSpec(double Stiffness, double Damping, double Mass = 1.0)
{
    /// <summary>Derives spring constants from perceptual <paramref name="visualDurationSeconds"/> and <paramref name="bounce"/> (<c>0..0.95</c>).</summary>
    public static ArcSpringSpec FromVisual(double visualDurationSeconds, double bounce)
    {
        if (visualDurationSeconds <= 0.0 || !double.IsFinite(visualDurationSeconds))
        {
            throw new ArgumentOutOfRangeException(nameof(visualDurationSeconds), "Visual duration must be positive.");
        }
        var root = 2.0 * Math.PI / (1.2 * visualDurationSeconds);
        var stiffness = root * root;
        var zeta = Math.Clamp(1.0 - bounce, 0.05, 1.0);
        return new ArcSpringSpec(stiffness, 2.0 * zeta * Math.Sqrt(stiffness), 1.0);
    }

    /// <summary>Creates a spring directly from physical stiffness, damping, and mass constants.</summary>
    public static ArcSpringSpec FromPhysical(double stiffness, double damping, double mass = 1.0)
    {
        if (stiffness <= 0.0 || damping <= 0.0 || mass <= 0.0
            || !double.IsFinite(stiffness) || !double.IsFinite(damping) || !double.IsFinite(mass))
        {
            throw new ArgumentOutOfRangeException(nameof(stiffness), "Spring physical parameters must be finite and positive.");
        }
        return new ArcSpringSpec(stiffness, damping, mass);
    }

    /// <summary>Undamped natural angular frequency <c>w0 = sqrt(k / m)</c>.</summary>
    public double NaturalFrequency => Math.Sqrt(Stiffness / Mass);

    /// <summary>Damping ratio <c>zeta = c / (2 * sqrt(k * m))</c>.</summary>
    public double DampingRatio => Damping / (2.0 * Math.Sqrt(Stiffness * Mass));

    /// <summary>Estimates total settle duration in milliseconds from a unit displacement at rest.</summary>
    public int EstimateSettleMs(double restDelta = 0.005, double restSpeed = 0.01)
    {
        const double dt = 1.0 / 240.0;
        double t = 0.0;
        double lastOutside = 0.0;
        while (t < 10.0)
        {
            var (x, v) = ArcSpringSolver.Evaluate(in this, -1.0, 0.0, t);
            if (Math.Abs(x) > restDelta || Math.Abs(v) > restSpeed)
            {
                lastOutside = t;
            }
            else if (t - lastOutside > 0.25)
            {
                break;
            }
            t += dt;
        }
        return (int)Math.Round(Math.Max(lastOutside, dt) * 1000.0);
    }
}

/// <summary>Closed-form zero-allocation analytical solver for damped harmonic oscillators.</summary>
public static class ArcSpringSolver
{
    /// <summary>
    /// Evaluates displacement from target and velocity at time <paramref name="tSeconds"/> given initial
    /// displacement <paramref name="x0"/> and initial velocity <paramref name="v0"/>.
    /// </summary>
    public static (double Displacement, double Velocity) Evaluate(
        in ArcSpringSpec spec,
        double x0,
        double v0,
        double tSeconds)
    {
        if (tSeconds <= 0.0 || !double.IsFinite(tSeconds))
        {
            return (x0, v0);
        }

        var w0 = spec.NaturalFrequency;
        var zeta = spec.DampingRatio;
        if (Math.Abs(zeta - 1.0) < 1e-6)
        {
            var e = Math.Exp(-w0 * tSeconds);
            var bCoef = v0 + w0 * x0;
            var x = e * (x0 + bCoef * tSeconds);
            var v = e * (bCoef - w0 * (x0 + bCoef * tSeconds));
            return (x, v);
        }
        if (zeta < 1.0)
        {
            var wd = w0 * Math.Sqrt(1.0 - zeta * zeta);
            var e = Math.Exp(-zeta * w0 * tSeconds);
            var bCoef = (v0 + zeta * w0 * x0) / wd;
            var cos = Math.Cos(wd * tSeconds);
            var sin = Math.Sin(wd * tSeconds);
            var x = e * (x0 * cos + bCoef * sin);
            var v = e * ((bCoef * wd - zeta * w0 * x0) * cos - (x0 * wd + zeta * w0 * bCoef) * sin);
            return (x, v);
        }
        {
            var wh = w0 * Math.Sqrt(zeta * zeta - 1.0);
            var e = Math.Exp(-zeta * w0 * tSeconds);
            var bCoef = (v0 + zeta * w0 * x0) / wh;
            var cosh = Math.Cosh(wh * tSeconds);
            var sinh = Math.Sinh(wh * tSeconds);
            var x = e * (x0 * cosh + bCoef * sinh);
            var v = e * ((bCoef * wh - zeta * w0 * x0) * cosh + (x0 * wh - zeta * w0 * bCoef) * sinh);
            return (x, v);
        }
    }

    /// <summary>Evaluates normalized progress <c>0 -> 1</c> (may overshoot slightly when underdamped) at <paramref name="tSeconds"/>.</summary>
    public static double EvaluateProgress(in ArcSpringSpec spec, double tSeconds)
    {
        var (disp, _) = Evaluate(in spec, -1.0, 0.0, tSeconds);
        return 1.0 + disp;
    }
}

/// <summary>Named spring presets ported from <c>TKCode.Arc</c>.</summary>
public enum ArcSpring : byte
{
    Smooth = 0,
    Snappy = 1,
    Morph = 2,
    Responsive = 3,
    Gentle = 4,
    Quick = 5,
    Settle = 6
}

/// <summary>Arc Design spring and duration presets harmonized with WowUI's <see cref="CssEasing"/> and <see cref="AnimationController"/>.</summary>
public static class ArcMotionPresets
{
    public static readonly ArcSpringSpec Smooth = ArcSpringSpec.FromVisual(0.40, 0.0);
    public static readonly ArcSpringSpec Snappy = ArcSpringSpec.FromVisual(0.26, 0.12);
    public static readonly ArcSpringSpec Morph = ArcSpringSpec.FromVisual(0.42, 0.16);
    public static readonly ArcSpringSpec Responsive = ArcSpringSpec.FromPhysical(520.0, 38.0);
    public static readonly ArcSpringSpec Gentle = ArcSpringSpec.FromPhysical(340.0, 34.0);
    public static readonly ArcSpringSpec Quick = ArcSpringSpec.FromVisual(0.25, 0.0);
    public static readonly ArcSpringSpec Settle = ArcSpringSpec.FromVisual(0.33, 0.0);

    public const int DurationInstantMs = 120;
    public const int DurationFastMs = 160;
    public const int DurationExitMs = 180;
    public const int DurationStandardMs = 240;
    public const int DurationConsideredMs = 480;
    public const int DurationSpringMs = 580;

    public const int StaggerCharMs = 16;
    public const int StaggerWordMs = 40;
    public const int StaggerLineMs = 80;
    public const int StaggerItemMs = 35;

    /// <summary>Returns the <see cref="ArcSpringSpec"/> corresponding to <paramref name="preset"/>.</summary>
    public static ArcSpringSpec Get(ArcSpring preset) => preset switch
    {
        ArcSpring.Smooth => Smooth,
        ArcSpring.Snappy => Snappy,
        ArcSpring.Morph => Morph,
        ArcSpring.Responsive => Responsive,
        ArcSpring.Gentle => Gentle,
        ArcSpring.Quick => Quick,
        ArcSpring.Settle => Settle,
        _ => Smooth
    };

    /// <summary>Scales a duration according to <paramref name="level"/> (<c>Off</c> = 0ms, <c>Reduced</c> = 40%).</summary>
    public static int ScaleDuration(int baseMs, ArcMotionLevel level) => level switch
    {
        ArcMotionLevel.Off => 0,
        ArcMotionLevel.Reduced => Math.Max(0, (int)MathF.Round(baseMs * 0.4f)),
        _ => Math.Max(0, baseMs)
    };
}

/// <summary>Arc Design cubic-bezier easing presets built on zero-allocation <see cref="CssEasing"/>.</summary>
public static class ArcEasings
{
    public static readonly CssEasing Enter = CssEasing.CubicBezier(0.16f, 1.0f, 0.30f, 1.0f);
    public static readonly CssEasing Exit = CssEasing.CubicBezier(0.70f, 0.0f, 0.84f, 0.0f);
    public static readonly CssEasing Standard = CssEasing.CubicBezier(0.22f, 1.0f, 0.36f, 1.0f);
    public static readonly CssEasing InOut = CssEasing.CubicBezier(0.65f, 0.0f, 0.35f, 1.0f);
    public static readonly CssEasing SpringSnappy = CssEasing.CubicBezier(0.20f, 1.15f, 0.32f, 1.0f);
    public static readonly CssEasing SpringMorph = CssEasing.CubicBezier(0.22f, 1.22f, 0.36f, 1.0f);
}
