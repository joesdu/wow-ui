using System.Globalization;

namespace WowUI.AntDesign.Charts;

/// <summary>
/// Continuous linear numeric scale with Wilkinson/Heckbert nice-number domain rounding,
/// tick generation, and clamped/unclamped pixel mapping.
/// </summary>
public readonly struct LinearScale
{
    /// <summary>Initializes a <see cref="LinearScale"/> mapping [<paramref name="domainMin"/>, <paramref name="domainMax"/>] to [<paramref name="rangeStart"/>, <paramref name="rangeEnd"/>].</summary>
    public LinearScale(double domainMin, double domainMax, float rangeStart, float rangeEnd, bool clamp = false)
    {
        if (!double.IsFinite(domainMin))
        {
            domainMin = 0.0;
        }

        if (!double.IsFinite(domainMax))
        {
            domainMax = domainMin + 1.0;
        }

        if (Math.Abs(domainMax - domainMin) < 1e-12)
        {
            var pad = Math.Abs(domainMin) > 1e-6 ? Math.Abs(domainMin) * 0.1 : 1.0;
            domainMin -= pad;
            domainMax += pad;
        }

        DomainMin = domainMin;
        DomainMax = domainMax;
        RangeStart = rangeStart;
        RangeEnd = rangeEnd;
        Clamp = clamp;
    }

    /// <summary>Lower bound of the numeric data domain.</summary>
    public double DomainMin { get; }

    /// <summary>Upper bound of the numeric data domain.</summary>
    public double DomainMax { get; }

    /// <summary>Start pixel coordinate corresponding to <see cref="DomainMin"/>.</summary>
    public float RangeStart { get; }

    /// <summary>End pixel coordinate corresponding to <see cref="DomainMax"/>.</summary>
    public float RangeEnd { get; }

    /// <summary>Whether out-of-domain values are clamped to the output pixel range.</summary>
    public bool Clamp { get; }

    /// <summary>
    /// Creates a nice-rounded <see cref="LinearScale"/> covering [<paramref name="minVal"/>, <paramref name="maxVal"/>],
    /// optionally including zero and applying domain headroom padding.
    /// </summary>
    public static LinearScale CreateNice(
        double minVal,
        double maxVal,
        float rangeStart,
        float rangeEnd,
        bool includeZero = true,
        double paddingFraction = 0.05,
        int targetTickCount = 5,
        bool clamp = false)
    {
        if (!double.IsFinite(minVal) || !double.IsFinite(maxVal))
        {
            return new LinearScale(0.0, 100.0, rangeStart, rangeEnd, clamp);
        }

        var lo = Math.Min(minVal, maxVal);
        var hi = Math.Max(minVal, maxVal);
        if (includeZero)
        {
            lo = Math.Min(lo, 0.0);
            hi = Math.Max(hi, 0.0);
        }

        var span = hi - lo;
        if (span < 1e-12)
        {
            if (Math.Abs(hi) < 1e-12)
            {
                return new LinearScale(0.0, 10.0, rangeStart, rangeEnd, clamp);
            }

            var pad = Math.Abs(hi) * 0.2;
            lo = includeZero && hi > 0.0 ? 0.0 : lo - pad;
            hi = includeZero && hi < 0.0 ? 0.0 : hi + pad;
            span = hi - lo;
        }
        else if (paddingFraction > 0.0)
        {
            if (!includeZero || lo < 0.0)
            {
                lo -= span * paddingFraction;
            }

            if (!includeZero || hi > 0.0)
            {
                hi += span * paddingFraction;
            }

            span = hi - lo;
        }

        var step = NiceNumber(span / Math.Max(2, targetTickCount - 1), round: true);
        if (step <= 0.0 || !double.IsFinite(step))
        {
            step = 1.0;
        }

        var niceMin = Math.Floor(lo / step) * step;
        var niceMax = Math.Ceiling(hi / step) * step;
        if (includeZero && minVal >= 0.0 && niceMin < 0.0)
        {
            niceMin = 0.0;
        }

        if (includeZero && maxVal <= 0.0 && niceMax > 0.0)
        {
            niceMax = 0.0;
        }

        return new LinearScale(niceMin, niceMax, rangeStart, rangeEnd, clamp);
    }

    /// <summary>Maps a data value into pixel coordinates.</summary>
    public float Map(double value)
    {
        if (!double.IsFinite(value))
        {
            return RangeStart;
        }

        var t = (value - DomainMin) / (DomainMax - DomainMin);
        if (Clamp)
        {
            t = Math.Clamp(t, 0.0, 1.0);
        }

        return RangeStart + (float)t * (RangeEnd - RangeStart);
    }

    /// <summary>Maps a pixel coordinate back to the numeric data domain.</summary>
    public double Invert(float pixel)
    {
        var rangeSpan = RangeEnd - RangeStart;
        if (MathF.Abs(rangeSpan) < 1e-6f)
        {
            return DomainMin;
        }

        var t = (pixel - RangeStart) / rangeSpan;
        return DomainMin + t * (DomainMax - DomainMin);
    }

    /// <summary>Generates evenly spaced nice tick values across this scale's domain.</summary>
    public double[] GenerateTicks(int desiredCount = 5)
    {
        var count = Math.Clamp(desiredCount, 2, 20);
        var span = DomainMax - DomainMin;
        var step = NiceNumber(span / (count - 1), round: true);
        if (step <= 0.0 || !double.IsFinite(step))
        {
            return [DomainMin, DomainMax];
        }

        var first = Math.Ceiling(DomainMin / step) * step;
        var ticks = new List<double>(count + 2);
        for (var v = first; v <= DomainMax + step * 0.001; v += step)
        {
            var snapped = Math.Abs(v) < step * 1e-6 ? 0.0 : v;
            ticks.Add(snapped);
            if (ticks.Count >= 24)
            {
                break;
            }
        }

        if (ticks.Count < 2)
        {
            return [DomainMin, DomainMax];
        }

        return ticks.ToArray();
    }

    /// <summary>Formats a numeric chart value compactly using invariant culture (e.g. <c>1.2K</c>, <c>3.4M</c>).</summary>
    public static string FormatValue(double value)
    {
        if (!double.IsFinite(value))
        {
            return "0";
        }

        var abs = Math.Abs(value);
        if (abs >= 1_000_000_000.0)
        {
            return string.Create(CultureInfo.InvariantCulture, $"{value / 1_000_000_000.0:0.##}B");
        }

        if (abs >= 1_000_000.0)
        {
            return string.Create(CultureInfo.InvariantCulture, $"{value / 1_000_000.0:0.##}M");
        }

        if (abs >= 10_000.0)
        {
            return string.Create(CultureInfo.InvariantCulture, $"{value / 1_000.0:0.#}K");
        }

        if (Math.Abs(value - Math.Round(value)) < 1e-6)
        {
            return Math.Round(value).ToString("0", CultureInfo.InvariantCulture);
        }

        return string.Create(CultureInfo.InvariantCulture, $"{value:0.##}");
    }

    private static double NiceNumber(double range, bool round)
    {
        if (range <= 0.0 || !double.IsFinite(range))
        {
            return 1.0;
        }

        var exponent = Math.Floor(Math.Log10(range));
        var fraction = range / Math.Pow(10.0, exponent);
        double niceFraction;
        if (round)
        {
            if (fraction < 1.5) niceFraction = 1.0;
            else if (fraction < 3.0) niceFraction = 2.0;
            else if (fraction < 7.0) niceFraction = 5.0;
            else niceFraction = 10.0;
        }
        else
        {
            if (fraction <= 1.0) niceFraction = 1.0;
            else if (fraction <= 2.0) niceFraction = 2.0;
            else if (fraction <= 5.0) niceFraction = 5.0;
            else niceFraction = 10.0;
        }

        return niceFraction * Math.Pow(10.0, exponent);
    }
}

/// <summary>
/// Discrete categorical band scale computing uniform slot positions, centers, and bandwidths.
/// </summary>
public sealed class BandScale
{
    private readonly IReadOnlyList<string> _categories;
    private readonly Dictionary<string, int> _indexLookup;

    /// <summary>Initializes a <see cref="BandScale"/> over <paramref name="categories"/> spanning [<paramref name="rangeStart"/>, <paramref name="rangeEnd"/>].</summary>
    public BandScale(
        IReadOnlyList<string> categories,
        float rangeStart,
        float rangeEnd,
        float paddingInner = 0.25f,
        float paddingOuter = 0.15f)
    {
        ArgumentNullException.ThrowIfNull(categories);
        _categories = categories;
        _indexLookup = new Dictionary<string, int>(categories.Count, StringComparer.Ordinal);
        for (var i = 0; i < categories.Count; i++)
        {
            _indexLookup.TryAdd(categories[i], i);
        }

        RangeStart = rangeStart;
        RangeEnd = rangeEnd;
        PaddingInner = Math.Clamp(paddingInner, 0f, 0.9f);
        PaddingOuter = Math.Clamp(paddingOuter, 0f, 0.9f);

        var count = categories.Count;
        var span = rangeEnd - rangeStart;
        if (count <= 0)
        {
            Step = 0f;
            Bandwidth = 0f;
            Offset = rangeStart;
            return;
        }

        var denom = MathF.Max(1f, count - PaddingInner + PaddingOuter * 2f);
        Step = span / denom;
        Bandwidth = Step * (1f - PaddingInner);
        Offset = rangeStart + Step * PaddingOuter;
    }

    /// <summary>Ordered discrete categories.</summary>
    public IReadOnlyList<string> Categories => _categories;

    /// <summary>Number of categories in this band scale.</summary>
    public int Count => _categories.Count;

    /// <summary>Start pixel coordinate.</summary>
    public float RangeStart { get; }

    /// <summary>End pixel coordinate.</summary>
    public float RangeEnd { get; }

    /// <summary>Inner padding fraction between adjacent bands.</summary>
    public float PaddingInner { get; }

    /// <summary>Outer padding fraction at the start and end edges.</summary>
    public float PaddingOuter { get; }

    /// <summary>Distance in pixels between adjacent band starts.</summary>
    public float Step { get; }

    /// <summary>Active band width in pixels.</summary>
    public float Bandwidth { get; }

    /// <summary>Pixel coordinate of band index 0.</summary>
    public float Offset { get; }

    /// <summary>Returns the starting pixel coordinate of category <paramref name="index"/>.</summary>
    public float GetPosition(int index) => Offset + index * Step;

    /// <summary>Returns the center pixel coordinate of category <paramref name="index"/>.</summary>
    public float GetCenter(int index) => Offset + index * Step + Bandwidth * 0.5f;

    /// <summary>Looks up the index of <paramref name="category"/>, or <c>-1</c> if not present.</summary>
    public int IndexOf(string category)
        => category is not null && _indexLookup.TryGetValue(category, out var idx) ? idx : -1;
}

/// <summary>
/// Polar coordinate helper mapping (angle, radius) pairs to 2D canvas coordinates for Pie, Radar, Rose, Gauge, Sunburst, and RadialBar charts.
/// </summary>
public readonly struct PolarCoordinate
{
    /// <summary>Initializes a polar coordinate system centered at (<paramref name="centerX"/>, <paramref name="centerY"/>).</summary>
    public PolarCoordinate(
        float centerX,
        float centerY,
        float innerRadius,
        float outerRadius,
        float startAngleDeg = -90f,
        float sweepAngleDeg = 360f)
    {
        CenterX = centerX;
        CenterY = centerY;
        InnerRadius = MathF.Max(0f, innerRadius);
        OuterRadius = MathF.Max(InnerRadius + 1f, outerRadius);
        StartAngleDeg = startAngleDeg;
        SweepAngleDeg = sweepAngleDeg;
    }

    /// <summary>Polar center X coordinate.</summary>
    public float CenterX { get; }

    /// <summary>Polar center Y coordinate.</summary>
    public float CenterY { get; }

    /// <summary>Inner radius in pixels.</summary>
    public float InnerRadius { get; }

    /// <summary>Outer radius in pixels.</summary>
    public float OuterRadius { get; }

    /// <summary>Start angle in degrees (default <c>-90°</c> = 12 o'clock).</summary>
    public float StartAngleDeg { get; }

    /// <summary>Total angular sweep in degrees.</summary>
    public float SweepAngleDeg { get; }

    /// <summary>Converts an angle in degrees and radial distance into Cartesian canvas coordinates.</summary>
    public (float X, float Y) ToCartesianDegrees(float angleDeg, float radius)
    {
        var rad = angleDeg * (MathF.PI / 180f);
        return (CenterX + radius * MathF.Cos(rad), CenterY + radius * MathF.Sin(rad));
    }

    /// <summary>Converts an angle in radians and radial distance into Cartesian canvas coordinates.</summary>
    public (float X, float Y) ToCartesianRadians(float angleRad, float radius)
        => (CenterX + radius * MathF.Cos(angleRad), CenterY + radius * MathF.Sin(angleRad));

    /// <summary>Maps a normalized fraction in <c>[0, 1]</c> to a radius between <see cref="InnerRadius"/> and <see cref="OuterRadius"/>.</summary>
    public float FractionToRadius(double fraction)
    {
        var t = double.IsFinite(fraction) ? Math.Clamp(fraction, 0.0, 1.0) : 0.0;
        return InnerRadius + (float)t * (OuterRadius - InnerRadius);
    }

    /// <summary>Maps a normalized fraction in <c>[0, 1]</c> to an angle in degrees.</summary>
    public float FractionToAngleDegrees(double fraction)
    {
        var t = double.IsFinite(fraction) ? Math.Clamp(fraction, 0.0, 1.0) : 0.0;
        return StartAngleDeg + (float)t * SweepAngleDeg;
    }
}

/// <summary>
/// Equirectangular (plate carrée) map projection converting WGS84 (longitude, latitude) degrees
/// into canvas coordinates for <see cref="DotMapChart"/>.
/// </summary>
public readonly struct EquirectangularProjection
{
    /// <summary>Initializes an equirectangular projection inside <paramref name="bounds"/>.</summary>
    public EquirectangularProjection(ChartPlotBounds bounds)
    {
        Bounds = bounds;
    }

    /// <summary>Canvas viewport bounds receiving projected geographic coordinates.</summary>
    public ChartPlotBounds Bounds { get; }

    /// <summary>Projects (<paramref name="longitude"/> ∈ [-180, 180], <paramref name="latitude"/> ∈ [-90, 90]) to canvas pixels.</summary>
    public (float X, float Y) Project(double longitude, double latitude)
    {
        var lon = double.IsFinite(longitude) ? Math.Clamp(longitude, -180.0, 180.0) : 0.0;
        var lat = double.IsFinite(latitude) ? Math.Clamp(latitude, -90.0, 90.0) : 0.0;
        var u = (lon + 180.0) / 360.0;
        var v = (90.0 - lat) / 180.0;
        return (
            Bounds.Left + (float)u * Bounds.Width,
            Bounds.Top + (float)v * Bounds.Height);
    }

    /// <summary>Inverse-projects canvas coordinates back into (longitude, latitude) degrees.</summary>
    public (double Longitude, double Latitude) Unproject(float x, float y)
    {
        if (Bounds.Width <= 0f || Bounds.Height <= 0f)
        {
            return (0.0, 0.0);
        }

        var u = Math.Clamp((x - Bounds.Left) / Bounds.Width, 0f, 1f);
        var v = Math.Clamp((y - Bounds.Top) / Bounds.Height, 0f, 1f);
        return (u * 360.0 - 180.0, 90.0 - v * 180.0);
    }
}
