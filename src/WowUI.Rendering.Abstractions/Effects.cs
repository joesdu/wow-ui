using System.Globalization;
using WowUI.Core;
using WowUI.Style;

namespace WowUI.Rendering.Abstractions;

/// <summary>Tiling behavior outside a gradient's defined start/end bounds (1:1 with ImpellerTileMode and WebGPU shaders).</summary>
public enum GradientTileMode : byte
{
    Clamp = 0,
    Repeat = 1,
    Mirror = 2,
    Decal = 3
}

/// <summary>Single color stop along a normalized gradient line (<see cref="Offset"/> in <c>[0, 1]</c>).</summary>
public readonly record struct GradientStop(float Offset, uint ColorRgba)
{
    /// <summary>Creates a gradient stop from a normalized offset and a <see cref="Style.ColorRgba"/>.</summary>
    public GradientStop(float offset, ColorRgba color)
        : this(offset, color.Packed)
    {
    }
}

/// <summary>
/// Platform-agnostic immutable gradient brush base class shared by <see cref="DisplayList"/>, NImpeller, and WebGPU backends.
/// Stops are defensively copied and normalized at construction time so snapshots are thread-safe for <c>DualThreadPipelined</c>
/// without per-frame allocations.
/// </summary>
public abstract class GradientBrush : IEquatable<GradientBrush>
{
    private readonly GradientStop[] _stops;

    private protected GradientBrush(IReadOnlyList<GradientStop> stops, GradientTileMode tileMode)
    {
        ArgumentNullException.ThrowIfNull(stops);
        if (stops.Count < 2)
        {
            throw new ArgumentException("A gradient brush requires at least 2 color stops.", nameof(stops));
        }

        _stops = NormalizeAndFreezeStops(stops);
        TileMode = tileMode;
    }

    private protected GradientBrush(ReadOnlySpan<GradientStop> stops, GradientTileMode tileMode)
    {
        if (stops.Length < 2)
        {
            throw new ArgumentException("A gradient brush requires at least 2 color stops.", nameof(stops));
        }

        _stops = NormalizeAndFreezeStops(stops);
        TileMode = tileMode;
    }

    /// <summary>Out-of-range tiling behavior.</summary>
    public GradientTileMode TileMode { get; }

    /// <summary>Frozen, monotonically non-decreasing gradient stops in <c>[0, 1]</c>.</summary>
    public IReadOnlyList<GradientStop> Stops => _stops;

    /// <summary>Zero-allocation span view over the frozen gradient stops.</summary>
    public ReadOnlySpan<GradientStop> StopsSpan => _stops;

    /// <summary>Returns an immutable snapshot safe to pass across UI and Raster threads (zero-allocation because brushes are frozen at creation).</summary>
    public GradientBrush CreateImmutableSnapshot() => this;

    /// <summary>Parses a CSS <c>linear-gradient(...)</c>, <c>repeating-linear-gradient(...)</c>, <c>radial-gradient(...)</c>, or <c>repeating-radial-gradient(...)</c> expression.</summary>
    public static bool TryParse(ReadOnlySpan<char> css, out GradientBrush? brush)
        => CssGradientParser.TryParse(css, out brush);

    /// <summary>Parses a CSS gradient expression, throwing <see cref="FormatException"/> on invalid syntax.</summary>
    public static GradientBrush Parse(ReadOnlySpan<char> css)
        => CssGradientParser.Parse(css);

    public abstract bool Equals(GradientBrush? other);

    public override bool Equals(object? obj) => obj is GradientBrush other && Equals(other);

    public abstract override int GetHashCode();

    protected bool StopsEqual(GradientBrush other)
    {
        if (TileMode != other.TileMode || _stops.Length != other._stops.Length)
        {
            return false;
        }

        for (var i = 0; i < _stops.Length; i++)
        {
            if (_stops[i] != other._stops[i])
            {
                return false;
            }
        }

        return true;
    }

    protected void AddStopsToHash(ref HashCode hc)
    {
        hc.Add(TileMode);
        for (var i = 0; i < _stops.Length; i++)
        {
            hc.Add(_stops[i]);
        }
    }

    private static GradientStop[] NormalizeAndFreezeStops(IReadOnlyList<GradientStop> stops)
    {
        var copy = new GradientStop[stops.Count];
        var prev = 0f;
        for (var i = 0; i < stops.Count; i++)
        {
            var s = stops[i];
            var off = float.IsFinite(s.Offset) ? Math.Clamp(s.Offset, 0f, 1f) : prev;
            if (off < prev) off = prev;
            prev = off;
            copy[i] = new GradientStop(off, s.ColorRgba);
        }
        return copy;
    }

    private static GradientStop[] NormalizeAndFreezeStops(ReadOnlySpan<GradientStop> stops)
    {
        var copy = new GradientStop[stops.Length];
        var prev = 0f;
        for (var i = 0; i < stops.Length; i++)
        {
            var s = stops[i];
            var off = float.IsFinite(s.Offset) ? Math.Clamp(s.Offset, 0f, 1f) : prev;
            if (off < prev) off = prev;
            prev = off;
            copy[i] = new GradientStop(off, s.ColorRgba);
        }
        return copy;
    }
}

/// <summary>
/// Immutable linear gradient brush supporting either CSS bearing angles (0deg = up, 90deg = right, 180deg = down)
/// or explicit normalized start/end points in <c>[0, 1] x [0, 1]</c>.
/// </summary>
public sealed class LinearGradientBrush : GradientBrush
{
    /// <summary>Creates a linear gradient defined by explicit normalized start and end points.</summary>
    public LinearGradientBrush(
        float startX,
        float startY,
        float endX,
        float endY,
        IReadOnlyList<GradientStop> stops,
        GradientTileMode tileMode = GradientTileMode.Clamp)
        : base(stops, tileMode)
    {
        UseAngle = false;
        AngleDegrees = 0f;
        StartX = startX;
        StartY = startY;
        EndX = endX;
        EndY = endY;
    }

    /// <summary>Creates a linear gradient defined by a CSS angle in degrees (0deg = to top, 90deg = to right, 180deg = to bottom).</summary>
    public LinearGradientBrush(
        float angleDegrees,
        IReadOnlyList<GradientStop> stops,
        GradientTileMode tileMode = GradientTileMode.Clamp)
        : base(stops, tileMode)
    {
        UseAngle = true;
        AngleDegrees = NormalizeAngle(angleDegrees);
        ComputeUnitBoxEndpoints(AngleDegrees, out var sx, out var sy, out var ex, out var ey);
        StartX = sx;
        StartY = sy;
        EndX = ex;
        EndY = ey;
    }

    internal LinearGradientBrush(
        bool useAngle,
        float angleDegrees,
        float startX,
        float startY,
        float endX,
        float endY,
        ReadOnlySpan<GradientStop> stops,
        GradientTileMode tileMode)
        : base(stops, tileMode)
    {
        UseAngle = useAngle;
        AngleDegrees = useAngle ? NormalizeAngle(angleDegrees) : angleDegrees;
        StartX = startX;
        StartY = startY;
        EndX = endX;
        EndY = endY;
    }

    /// <summary>True when gradient endpoints should be computed from <see cref="AngleDegrees"/> using CSS Images L3 box-aspect geometry.</summary>
    public bool UseAngle { get; }

    /// <summary>CSS bearing angle in degrees (<c>0deg</c> = up, <c>90deg</c> = right, <c>180deg</c> = down) when <see cref="UseAngle"/> is true.</summary>
    public float AngleDegrees { get; }

    /// <summary>Normalized start X coordinate (0 = left edge, 1 = right edge).</summary>
    public float StartX { get; }

    /// <summary>Normalized start Y coordinate (0 = top edge, 1 = bottom edge).</summary>
    public float StartY { get; }

    /// <summary>Normalized end X coordinate (0 = left edge, 1 = right edge).</summary>
    public float EndX { get; }

    /// <summary>Normalized end Y coordinate (0 = top edge, 1 = bottom edge).</summary>
    public float EndY { get; }

    /// <summary>Creates a linear gradient defined by a CSS angle in degrees.</summary>
    public static LinearGradientBrush FromAngle(
        float angleDegrees,
        IReadOnlyList<GradientStop> stops,
        GradientTileMode tileMode = GradientTileMode.Clamp)
        => new(angleDegrees, stops, tileMode);

    /// <summary>Creates a linear gradient defined by normalized start and end points.</summary>
    public static LinearGradientBrush FromPoints(
        float startX,
        float startY,
        float endX,
        float endY,
        IReadOnlyList<GradientStop> stops,
        GradientTileMode tileMode = GradientTileMode.Clamp)
        => new(startX, startY, endX, endY, stops, tileMode);

    /// <summary>Parses a CSS <c>linear-gradient(...)</c> or <c>repeating-linear-gradient(...)</c> string.</summary>
    public static bool TryParse(ReadOnlySpan<char> css, out LinearGradientBrush? brush)
        => CssGradientParser.TryParseLinear(css, out brush);

    /// <summary>Parses a CSS linear gradient expression, throwing <see cref="FormatException"/> on invalid syntax.</summary>
    public static new LinearGradientBrush Parse(ReadOnlySpan<char> css)
    {
        if (CssGradientParser.TryParseLinear(css, out var brush) && brush is not null)
        {
            return brush;
        }
        throw new FormatException($"Invalid CSS linear-gradient '{css.ToString()}'.");
    }

    /// <summary>Resolves concrete start and end points in logical pixels for the target <paramref name="rect"/>.</summary>
    public void ResolvePoints(LayoutRect rect, out float startX, out float startY, out float endX, out float endY)
    {
        if (UseAngle)
        {
            var cx = rect.X + rect.Width * 0.5f;
            var cy = rect.Y + rect.Height * 0.5f;
            // Exact cardinal fast paths avoid IEEE-754 cos(pi/2)/sin(pi)/cos(3pi/2) trig drift (e.g. ~4.37e-8 at 90deg),
            // ensuring bit-exact horizontal/vertical endpoints across all coordinates and sizes.
            if (AngleDegrees == 0f)
            {
                startX = cx;
                startY = rect.Y + rect.Height;
                endX = cx;
                endY = rect.Y;
                return;
            }
            if (AngleDegrees == 90f)
            {
                startX = rect.X;
                startY = cy;
                endX = rect.X + rect.Width;
                endY = cy;
                return;
            }
            if (AngleDegrees == 180f)
            {
                startX = cx;
                startY = rect.Y;
                endX = cx;
                endY = rect.Y + rect.Height;
                return;
            }
            if (AngleDegrees == 270f)
            {
                startX = rect.X + rect.Width;
                startY = cy;
                endX = rect.X;
                endY = cy;
                return;
            }

            var rad = AngleDegrees * (MathF.PI / 180f);
            var (dx, cosRad) = MathF.SinCos(rad);
            var dy = -cosRad;
            // W3C CSS Images L3 §3.2.1: gradient line length L = |W * sin(A)| + |H * cos(A)|
            var halfLen = (MathF.Abs(rect.Width * dx) + MathF.Abs(rect.Height * dy)) * 0.5f;
            startX = cx - dx * halfLen;
            startY = cy - dy * halfLen;
            endX = cx + dx * halfLen;
            endY = cy + dy * halfLen;
            return;
        }

        startX = rect.X + StartX * rect.Width;
        startY = rect.Y + StartY * rect.Height;
        endX = rect.X + EndX * rect.Width;
        endY = rect.Y + EndY * rect.Height;
    }

    public override bool Equals(GradientBrush? other)
    {
        if (ReferenceEquals(this, other)) return true;
        if (other is not LinearGradientBrush lg) return false;
        return UseAngle == lg.UseAngle
            && AngleDegrees == lg.AngleDegrees
            && StartX == lg.StartX
            && StartY == lg.StartY
            && EndX == lg.EndX
            && EndY == lg.EndY
            && StopsEqual(lg);
    }

    public override int GetHashCode()
    {
        var hc = new HashCode();
        hc.Add(1);
        hc.Add(UseAngle);
        hc.Add(AngleDegrees);
        hc.Add(StartX);
        hc.Add(StartY);
        hc.Add(EndX);
        hc.Add(EndY);
        AddStopsToHash(ref hc);
        return hc.ToHashCode();
    }

    private static float NormalizeAngle(float degrees)
    {
        if (!float.IsFinite(degrees)) return 180f;
        var norm = degrees % 360f;
        if (norm < 0f) norm += 360f;
        return norm;
    }

    private static void ComputeUnitBoxEndpoints(float degrees, out float sx, out float sy, out float ex, out float ey)
    {
        if (degrees == 0f) { sx = 0.5f; sy = 1f; ex = 0.5f; ey = 0f; return; }
        if (degrees == 90f) { sx = 0f; sy = 0.5f; ex = 1f; ey = 0.5f; return; }
        if (degrees == 180f) { sx = 0.5f; sy = 0f; ex = 0.5f; ey = 1f; return; }
        if (degrees == 270f) { sx = 1f; sy = 0.5f; ex = 0f; ey = 0.5f; return; }

        var rad = degrees * (MathF.PI / 180f);
        var (dx, cosRad) = MathF.SinCos(rad);
        var dy = -cosRad;
        var halfLen = (MathF.Abs(dx) + MathF.Abs(dy)) * 0.5f;
        sx = 0.5f - dx * halfLen;
        sy = 0.5f - dy * halfLen;
        ex = 0.5f + dx * halfLen;
        ey = 0.5f + dy * halfLen;
    }
}

/// <summary>
/// Immutable radial gradient brush defined by a normalized center point (<see cref="CenterX"/>, <see cref="CenterY"/>)
/// and a <see cref="RadiusRatio"/> relative to <c>max(rect.Width, rect.Height)</c>.
/// </summary>
public sealed class RadialGradientBrush : GradientBrush
{
    /// <summary>Creates a radial gradient brush with frozen stops.</summary>
    public RadialGradientBrush(
        float centerX,
        float centerY,
        float radiusRatio,
        IReadOnlyList<GradientStop> stops,
        GradientTileMode tileMode = GradientTileMode.Clamp)
        : base(stops, tileMode)
    {
        CenterX = float.IsFinite(centerX) ? centerX : 0.5f;
        CenterY = float.IsFinite(centerY) ? centerY : 0.5f;
        RadiusRatio = float.IsFinite(radiusRatio) && radiusRatio > 0f ? radiusRatio : 0.5f;
    }

    internal RadialGradientBrush(
        float centerX,
        float centerY,
        float radiusRatio,
        ReadOnlySpan<GradientStop> stops,
        GradientTileMode tileMode)
        : base(stops, tileMode)
    {
        CenterX = float.IsFinite(centerX) ? centerX : 0.5f;
        CenterY = float.IsFinite(centerY) ? centerY : 0.5f;
        RadiusRatio = float.IsFinite(radiusRatio) && radiusRatio > 0f ? radiusRatio : 0.5f;
    }

    /// <summary>Normalized horizontal center (0 = left edge, 0.5 = center, 1 = right edge).</summary>
    public float CenterX { get; }

    /// <summary>Normalized vertical center (0 = top edge, 0.5 = center, 1 = bottom edge).</summary>
    public float CenterY { get; }

    /// <summary>Gradient radius expressed as a ratio of <c>max(rect.Width, rect.Height)</c>.</summary>
    public float RadiusRatio { get; }

    /// <summary>Parses a CSS <c>radial-gradient(...)</c> or <c>repeating-radial-gradient(...)</c> string.</summary>
    public static bool TryParse(ReadOnlySpan<char> css, out RadialGradientBrush? brush)
        => CssGradientParser.TryParseRadial(css, out brush);

    /// <summary>Parses a CSS radial gradient expression, throwing <see cref="FormatException"/> on invalid syntax.</summary>
    public static new RadialGradientBrush Parse(ReadOnlySpan<char> css)
    {
        if (CssGradientParser.TryParseRadial(css, out var brush) && brush is not null)
        {
            return brush;
        }
        throw new FormatException($"Invalid CSS radial-gradient '{css.ToString()}'.");
    }

    /// <summary>Resolves concrete center and radius in logical pixels for the target <paramref name="rect"/>.</summary>
    public void ResolveGeometry(LayoutRect rect, out float centerX, out float centerY, out float radius)
    {
        centerX = rect.X + CenterX * rect.Width;
        centerY = rect.Y + CenterY * rect.Height;
        radius = MathF.Max(0.001f, RadiusRatio * MathF.Max(rect.Width, rect.Height));
    }

    public override bool Equals(GradientBrush? other)
    {
        if (ReferenceEquals(this, other)) return true;
        if (other is not RadialGradientBrush rg) return false;
        return CenterX == rg.CenterX
            && CenterY == rg.CenterY
            && RadiusRatio == rg.RadiusRatio
            && StopsEqual(rg);
    }

    public override int GetHashCode()
    {
        var hc = new HashCode();
        hc.Add(2);
        hc.Add(CenterX);
        hc.Add(CenterY);
        hc.Add(RadiusRatio);
        AddStopsToHash(ref hc);
        return hc.ToHashCode();
    }
}

/// <summary>
/// Platform-agnostic, zero-allocation single <c>box-shadow</c> layer carried by <see cref="DisplayListCommand"/>.
/// Interoperates cleanly with <see cref="BoxShadowLayer"/> and <see cref="BoxShadowToken"/> from <c>WowUI.Style</c>.
/// </summary>
public readonly record struct BoxShadowEffect(
    float OffsetX,
    float OffsetY,
    float BlurRadius,
    float SpreadRadius,
    uint ColorRgba,
    bool Inset = false)
{
    /// <summary>No shadow.</summary>
    public static BoxShadowEffect None => default;

    /// <summary>Creates a shadow effect using a <see cref="Style.ColorRgba"/> value.</summary>
    public BoxShadowEffect(
        float offsetX,
        float offsetY,
        float blurRadius,
        float spreadRadius,
        ColorRgba color,
        bool inset = false)
        : this(offsetX, offsetY, MathF.Max(0f, blurRadius), spreadRadius, color.Packed, inset)
    {
    }

    /// <summary>True when this shadow has non-zero alpha and produces visible output.</summary>
    public bool IsVisible => (ColorRgba >> 24) != 0
        && (BlurRadius > 0f || SpreadRadius != 0f || OffsetX != 0f || OffsetY != 0f || Inset);

    /// <summary>Converts a <see cref="BoxShadowLayer"/> from <c>WowUI.Style</c> into a render-layer <see cref="BoxShadowEffect"/>.</summary>
    public static BoxShadowEffect FromLayer(in BoxShadowLayer layer)
        => new(layer.OffsetX, layer.OffsetY, MathF.Max(0f, layer.BlurRadius), layer.SpreadRadius, layer.Color.Packed, layer.Inset);

    /// <summary>Converts this render effect back into a <see cref="BoxShadowLayer"/>.</summary>
    public BoxShadowLayer ToLayer()
        => new(
            OffsetX,
            OffsetY,
            MathF.Max(0f, BlurRadius),
            SpreadRadius,
            new ColorRgba(
                (byte)(ColorRgba >> 16),
                (byte)(ColorRgba >> 8),
                (byte)ColorRgba,
                (byte)(ColorRgba >> 24)),
            Inset);

    /// <summary>Converts a multi-layer <see cref="BoxShadowToken"/> into a frozen array of <see cref="BoxShadowEffect"/> layers.</summary>
    public static BoxShadowEffect[] FromToken(in BoxShadowToken token)
    {
        var count = Math.Min((int)token.LayerCount, 3);
        if (count == 0) return [];

        var result = new BoxShadowEffect[count];
        _ = CopyFromToken(in token, result);
        return result;
    }

    /// <summary>
    /// Zero-allocation stack helper copying active layers from <paramref name="token"/> into <paramref name="destination"/>
    /// (requires length &gt;= 3 for full AntD tokens) and returning the number of copied layers.
    /// </summary>
    public static int CopyFromToken(in BoxShadowToken token, Span<BoxShadowEffect> destination)
    {
        var count = Math.Min(Math.Min((int)token.LayerCount, 3), destination.Length);
        if (count >= 1) destination[0] = FromLayer(token.Layer1);
        if (count >= 2) destination[1] = FromLayer(token.Layer2);
        if (count >= 3) destination[2] = FromLayer(token.Layer3);
        return count;
    }

    /// <summary>
    /// Computes the adjusted corner radius for a box-shadow with <paramref name="spread"/> per W3C CSS Backgrounds &amp; Borders L3 §7.1.4.
    /// Sharp corners (<c>borderRadius == 0</c>) remain sharp regardless of spread.
    /// </summary>
    public static float ComputeSpreadCornerRadius(float borderRadius, float spread)
    {
        if (borderRadius <= 0f) return 0f;
        if (spread == 0f) return borderRadius;
        if (spread > 0f)
        {
            if (borderRadius >= spread)
            {
                return borderRadius + spread;
            }
            var ratio = (borderRadius / spread) - 1f;
            return borderRadius + spread * (1f + ratio * ratio * ratio);
        }

        return MathF.Max(0f, borderRadius + spread);
    }

    /// <summary>Parses a CSS <c>box-shadow</c> declaration (including multi-layer comma-separated shadows and <c>none</c>).</summary>
    public static bool TryParseCss(ReadOnlySpan<char> css, out BoxShadowEffect[] shadows)
        => CssBoxShadowParser.TryParse(css, out shadows);

    /// <summary>Parses a CSS <c>box-shadow</c> declaration, throwing <see cref="FormatException"/> on invalid syntax.</summary>
    public static BoxShadowEffect[] ParseCss(ReadOnlySpan<char> css)
        => CssBoxShadowParser.Parse(css);
}

/// <summary>
/// Zero-reflection Native AOT CSS gradient parser supporting <c>linear-gradient()</c>, <c>repeating-linear-gradient()</c>,
/// <c>radial-gradient()</c>, and <c>repeating-radial-gradient()</c>.
/// </summary>
public static class CssGradientParser
{
    private readonly struct RawStop(uint colorRgba, float? offset)
    {
        public readonly uint ColorRgba = colorRgba;
        public readonly float? Offset = offset;
    }

    /// <summary>Attempts to parse a CSS linear or radial gradient expression.</summary>
    public static bool TryParse(ReadOnlySpan<char> css, out GradientBrush? brush)
    {
        var trimmed = css.Trim();
        if (trimmed.StartsWith("linear-gradient(", StringComparison.OrdinalIgnoreCase)
            || trimmed.StartsWith("repeating-linear-gradient(", StringComparison.OrdinalIgnoreCase))
        {
            if (TryParseLinear(trimmed, out var lg))
            {
                brush = lg;
                return true;
            }
            brush = null;
            return false;
        }

        if (trimmed.StartsWith("radial-gradient(", StringComparison.OrdinalIgnoreCase)
            || trimmed.StartsWith("repeating-radial-gradient(", StringComparison.OrdinalIgnoreCase))
        {
            if (TryParseRadial(trimmed, out var rg))
            {
                brush = rg;
                return true;
            }
            brush = null;
            return false;
        }

        brush = null;
        return false;
    }

    /// <summary>Parses a CSS gradient expression, throwing <see cref="FormatException"/> if invalid.</summary>
    public static GradientBrush Parse(ReadOnlySpan<char> css)
    {
        if (TryParse(css, out var brush) && brush is not null)
        {
            return brush;
        }
        throw new FormatException($"Invalid CSS gradient '{css.ToString()}'.");
    }

    /// <summary>Attempts to parse a CSS <c>linear-gradient(...)</c> or <c>repeating-linear-gradient(...)</c> expression.</summary>
    public static bool TryParseLinear(ReadOnlySpan<char> css, out LinearGradientBrush? brush)
    {
        brush = null;
        var span = css.Trim();
        var tileMode = GradientTileMode.Clamp;
        ReadOnlySpan<char> inner;

        if (TryExtractFunctionBody(span, "linear-gradient", out inner))
        {
            tileMode = GradientTileMode.Clamp;
        }
        else if (TryExtractFunctionBody(span, "repeating-linear-gradient", out inner))
        {
            tileMode = GradientTileMode.Repeat;
        }
        else
        {
            return false;
        }

        var parts = SplitTopLevelCommas(inner);
        if (parts.Count < 2) return false;

        var useAngle = true;
        var angleDeg = 180f; // CSS default: to bottom
        var sx = 0.5f;
        var sy = 0f;
        var ex = 0.5f;
        var ey = 1f;
        var firstStopIndex = 0;

        var firstArg = inner.Slice(parts[0].Start, parts[0].Length).Trim();
        if (firstArg.StartsWith("to ", StringComparison.OrdinalIgnoreCase))
        {
            if (!TryParseLinearDirection(firstArg, out useAngle, out angleDeg, out sx, out sy, out ex, out ey))
            {
                return false;
            }
            firstStopIndex = 1;
        }
        else if (TryParseAngleDegrees(firstArg, out var parsedAngle))
        {
            useAngle = true;
            angleDeg = parsedAngle;
            firstStopIndex = 1;
        }

        if (!TryParseStops(inner, parts, firstStopIndex, out var stops))
        {
            return false;
        }

        brush = useAngle
            ? LinearGradientBrush.FromAngle(angleDeg, stops, tileMode)
            : LinearGradientBrush.FromPoints(sx, sy, ex, ey, stops, tileMode);
        return true;
    }

    /// <summary>Attempts to parse a CSS <c>radial-gradient(...)</c> or <c>repeating-radial-gradient(...)</c> expression.</summary>
    public static bool TryParseRadial(ReadOnlySpan<char> css, out RadialGradientBrush? brush)
    {
        brush = null;
        var span = css.Trim();
        var tileMode = GradientTileMode.Clamp;
        ReadOnlySpan<char> inner;

        if (TryExtractFunctionBody(span, "radial-gradient", out inner))
        {
            tileMode = GradientTileMode.Clamp;
        }
        else if (TryExtractFunctionBody(span, "repeating-radial-gradient", out inner))
        {
            tileMode = GradientTileMode.Repeat;
        }
        else
        {
            return false;
        }

        var parts = SplitTopLevelCommas(inner);
        if (parts.Count < 2) return false;

        var centerX = 0.5f;
        var centerY = 0.5f;
        var radiusRatio = MathF.Sqrt(0.5f * 0.5f + 0.5f * 0.5f); // farthest-corner from center
        var firstStopIndex = 0;

        var firstArg = inner.Slice(parts[0].Start, parts[0].Length).Trim();
        var probeStops = new List<RawStop>(2);
        if (!TryParseColorStopArg(firstArg, probeStops))
        {
            if (!TryParseRadialPrelude(firstArg, out centerX, out centerY, out radiusRatio))
            {
                return false;
            }
            firstStopIndex = 1;
        }

        if (!TryParseStops(inner, parts, firstStopIndex, out var stops))
        {
            return false;
        }

        brush = new RadialGradientBrush(centerX, centerY, radiusRatio, stops, tileMode);
        return true;
    }

    private static bool TryExtractFunctionBody(ReadOnlySpan<char> input, string funcName, out ReadOnlySpan<char> body)
    {
        body = default;
        if (input.Length < funcName.Length + 2) return false;
        if (!input.StartsWith(funcName, StringComparison.OrdinalIgnoreCase)) return false;
        if (input[funcName.Length] != '(' || input[^1] != ')') return false;

        // Verify the opening '(' closes at the very last character (no trailing syntax or unbalanced parens).
        var depth = 0;
        for (var i = funcName.Length; i < input.Length; i++)
        {
            var c = input[i];
            if (c == '(') depth++;
            else if (c == ')')
            {
                depth--;
                if (depth < 0) return false;
                if (depth == 0 && i != input.Length - 1) return false;
            }
        }

        if (depth != 0) return false;
        body = input.Slice(funcName.Length + 1, input.Length - funcName.Length - 2);
        return true;
    }

    private static bool TryParseLinearDirection(
        ReadOnlySpan<char> arg,
        out bool useAngle,
        out float angleDeg,
        out float sx,
        out float sy,
        out float ex,
        out float ey)
    {
        useAngle = true;
        angleDeg = 180f;
        sx = 0.5f; sy = 0f; ex = 0.5f; ey = 1f;

        var tokens = SplitTopLevelWhitespace(arg);
        if (tokens.Count < 2 || tokens.Count > 3) return false;
        if (!arg.Slice(tokens[0].Start, tokens[0].Length).Equals("to", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        var horiz = 0; // -1 = left, +1 = right
        var vert = 0;  // -1 = top, +1 = bottom
        for (var i = 1; i < tokens.Count; i++)
        {
            var tok = arg.Slice(tokens[i].Start, tokens[i].Length);
            if (tok.Equals("top", StringComparison.OrdinalIgnoreCase))
            {
                if (vert != 0) return false;
                vert = -1;
            }
            else if (tok.Equals("bottom", StringComparison.OrdinalIgnoreCase))
            {
                if (vert != 0) return false;
                vert = 1;
            }
            else if (tok.Equals("left", StringComparison.OrdinalIgnoreCase))
            {
                if (horiz != 0) return false;
                horiz = -1;
            }
            else if (tok.Equals("right", StringComparison.OrdinalIgnoreCase))
            {
                if (horiz != 0) return false;
                horiz = 1;
            }
            else
            {
                return false;
            }
        }

        if (horiz == 0 && vert == -1) { useAngle = true; angleDeg = 0f; return true; }
        if (horiz == 1 && vert == 0) { useAngle = true; angleDeg = 90f; return true; }
        if (horiz == 0 && vert == 1) { useAngle = true; angleDeg = 180f; return true; }
        if (horiz == -1 && vert == 0) { useAngle = true; angleDeg = 270f; return true; }

        // Diagonal corner keywords map cleanly to box corners so aspect-ratio cards span corner-to-corner.
        useAngle = false;
        sx = horiz > 0 ? 0f : 1f;
        ex = horiz > 0 ? 1f : 0f;
        sy = vert > 0 ? 0f : 1f;
        ey = vert > 0 ? 1f : 0f;
        return true;
    }

    private static bool TryParseAngleDegrees(ReadOnlySpan<char> token, out float degrees)
    {
        degrees = 0f;
        var span = token.Trim();
        if (span.IsEmpty) return false;

        if (span.EndsWith("deg", StringComparison.OrdinalIgnoreCase))
        {
            return float.TryParse(span[..^3], NumberStyles.Float, CultureInfo.InvariantCulture, out degrees) && float.IsFinite(degrees);
        }
        if (span.EndsWith("turn", StringComparison.OrdinalIgnoreCase))
        {
            if (float.TryParse(span[..^4], NumberStyles.Float, CultureInfo.InvariantCulture, out var turns) && float.IsFinite(turns))
            {
                degrees = turns * 360f;
                return true;
            }
            return false;
        }
        if (span.EndsWith("grad", StringComparison.OrdinalIgnoreCase))
        {
            if (float.TryParse(span[..^4], NumberStyles.Float, CultureInfo.InvariantCulture, out var grads) && float.IsFinite(grads))
            {
                degrees = grads * 0.9f;
                return true;
            }
            return false;
        }
        if (span.EndsWith("rad", StringComparison.OrdinalIgnoreCase))
        {
            if (float.TryParse(span[..^3], NumberStyles.Float, CultureInfo.InvariantCulture, out var rad) && float.IsFinite(rad))
            {
                degrees = rad * (180f / MathF.PI);
                return true;
            }
            return false;
        }

        // Unitless 0 is a valid CSS angle
        if (float.TryParse(span, NumberStyles.Float, CultureInfo.InvariantCulture, out var zero) && zero == 0f)
        {
            degrees = 0f;
            return true;
        }

        return false;
    }

    private static bool TryParseRadialPrelude(ReadOnlySpan<char> arg, out float centerX, out float centerY, out float radiusRatio)
    {
        centerX = 0.5f;
        centerY = 0.5f;
        radiusRatio = MathF.Sqrt(0.5f);

        var tokens = SplitTopLevelWhitespace(arg);
        if (tokens.Count == 0) return false;

        var atIndex = -1;
        for (var i = 0; i < tokens.Count; i++)
        {
            if (arg.Slice(tokens[i].Start, tokens[i].Length).Equals("at", StringComparison.OrdinalIgnoreCase))
            {
                if (atIndex >= 0) return false;
                atIndex = i;
            }
        }

        var shapeExtentEnd = atIndex >= 0 ? atIndex : tokens.Count;
        var extentKind = 3; // 0=closest-side, 1=farthest-side, 2=closest-corner, 3=farthest-corner
        float? explicitRadiusRatio = null;
        var hasShape = false;
        var hasExtent = false;

        for (var i = 0; i < shapeExtentEnd; i++)
        {
            var tok = arg.Slice(tokens[i].Start, tokens[i].Length);
            if (tok.Equals("circle", StringComparison.OrdinalIgnoreCase)
                || tok.Equals("ellipse", StringComparison.OrdinalIgnoreCase))
            {
                if (hasShape) return false;
                hasShape = true;
            }
            else if (tok.Equals("closest-side", StringComparison.OrdinalIgnoreCase))
            {
                if (hasExtent) return false;
                extentKind = 0;
                hasExtent = true;
            }
            else if (tok.Equals("farthest-side", StringComparison.OrdinalIgnoreCase))
            {
                if (hasExtent) return false;
                extentKind = 1;
                hasExtent = true;
            }
            else if (tok.Equals("closest-corner", StringComparison.OrdinalIgnoreCase))
            {
                if (hasExtent) return false;
                extentKind = 2;
                hasExtent = true;
            }
            else if (tok.Equals("farthest-corner", StringComparison.OrdinalIgnoreCase))
            {
                if (hasExtent) return false;
                extentKind = 3;
                hasExtent = true;
            }
            else if (TryParsePercentageFraction(tok, out var pctRadius) && pctRadius > 0f)
            {
                if (hasExtent) return false;
                explicitRadiusRatio = pctRadius;
                hasExtent = true;
            }
            else
            {
                return false;
            }
        }

        if (atIndex >= 0)
        {
            var posCount = tokens.Count - atIndex - 1;
            if (posCount < 1 || posCount > 2) return false;

            if (posCount == 1)
            {
                var p0 = arg.Slice(tokens[atIndex + 1].Start, tokens[atIndex + 1].Length);
                if (!TryParseSinglePosition(p0, out centerX, out centerY)) return false;
            }
            else
            {
                var p0 = arg.Slice(tokens[atIndex + 1].Start, tokens[atIndex + 1].Length);
                var p1 = arg.Slice(tokens[atIndex + 2].Start, tokens[atIndex + 2].Length);
                if (!TryParseTwoPositions(p0, p1, out centerX, out centerY)) return false;
            }
        }

        if (explicitRadiusRatio.HasValue)
        {
            radiusRatio = explicitRadiusRatio.Value;
        }
        else
        {
            var dxMin = MathF.Min(MathF.Abs(centerX), MathF.Abs(1f - centerX));
            var dyMin = MathF.Min(MathF.Abs(centerY), MathF.Abs(1f - centerY));
            var dxMax = MathF.Max(MathF.Abs(centerX), MathF.Abs(1f - centerX));
            var dyMax = MathF.Max(MathF.Abs(centerY), MathF.Abs(1f - centerY));

            radiusRatio = extentKind switch
            {
                0 => MathF.Max(0.001f, MathF.Min(dxMin, dyMin)),
                1 => MathF.Max(0.001f, MathF.Max(dxMax, dyMax)),
                2 => MathF.Max(0.001f, MathF.Sqrt(dxMin * dxMin + dyMin * dyMin)),
                _ => MathF.Max(0.001f, MathF.Sqrt(dxMax * dxMax + dyMax * dyMax))
            };
        }

        return true;
    }

    private static bool TryParseSinglePosition(ReadOnlySpan<char> tok, out float x, out float y)
    {
        x = 0.5f;
        y = 0.5f;
        if (tok.Equals("center", StringComparison.OrdinalIgnoreCase)) return true;
        if (tok.Equals("left", StringComparison.OrdinalIgnoreCase)) { x = 0f; return true; }
        if (tok.Equals("right", StringComparison.OrdinalIgnoreCase)) { x = 1f; return true; }
        if (tok.Equals("top", StringComparison.OrdinalIgnoreCase)) { y = 0f; return true; }
        if (tok.Equals("bottom", StringComparison.OrdinalIgnoreCase)) { y = 1f; return true; }
        if (TryParsePercentageFraction(tok, out var pct)) { x = pct; return true; }
        return false;
    }

    private static bool TryParseTwoPositions(ReadOnlySpan<char> t0, ReadOnlySpan<char> t1, out float x, out float y)
    {
        x = 0.5f;
        y = 0.5f;

        // Handle swapped keyword pairs such as "top right" or "bottom left".
        var t0IsVert = t0.Equals("top", StringComparison.OrdinalIgnoreCase) || t0.Equals("bottom", StringComparison.OrdinalIgnoreCase);
        var t1IsHoriz = t1.Equals("left", StringComparison.OrdinalIgnoreCase) || t1.Equals("right", StringComparison.OrdinalIgnoreCase);
        if (t0IsVert && (t1IsHoriz || t1.Equals("center", StringComparison.OrdinalIgnoreCase)))
        {
            return TryParseAxisPos(t1, isHorizontal: true, out x)
                && TryParseAxisPos(t0, isHorizontal: false, out y);
        }

        return TryParseAxisPos(t0, isHorizontal: true, out x)
            && TryParseAxisPos(t1, isHorizontal: false, out y);
    }

    private static bool TryParseAxisPos(ReadOnlySpan<char> tok, bool isHorizontal, out float value)
    {
        value = 0.5f;
        if (tok.Equals("center", StringComparison.OrdinalIgnoreCase)) { value = 0.5f; return true; }
        if (isHorizontal)
        {
            if (tok.Equals("left", StringComparison.OrdinalIgnoreCase)) { value = 0f; return true; }
            if (tok.Equals("right", StringComparison.OrdinalIgnoreCase)) { value = 1f; return true; }
        }
        else
        {
            if (tok.Equals("top", StringComparison.OrdinalIgnoreCase)) { value = 0f; return true; }
            if (tok.Equals("bottom", StringComparison.OrdinalIgnoreCase)) { value = 1f; return true; }
        }
        return TryParsePercentageFraction(tok, out value);
    }

    private static bool TryParseStops(
        ReadOnlySpan<char> inner,
        List<(int Start, int Length)> parts,
        int firstStopIndex,
        out GradientStop[] stops)
    {
        stops = [];
        var rawStops = new List<RawStop>(parts.Count - firstStopIndex);
        for (var i = firstStopIndex; i < parts.Count; i++)
        {
            var arg = inner.Slice(parts[i].Start, parts[i].Length).Trim();
            if (!TryParseColorStopArg(arg, rawStops))
            {
                return false;
            }
        }

        if (rawStops.Count < 2) return false;

        // W3C CSS Images L3 §3.4.3 color-stop fixup
        var offsets = new float[rawStops.Count];
        var hasOffset = new bool[rawStops.Count];
        for (var i = 0; i < rawStops.Count; i++)
        {
            if (rawStops[i].Offset is { } off)
            {
                offsets[i] = Math.Clamp(off, 0f, 1f);
                hasOffset[i] = true;
            }
        }

        if (!hasOffset[0])
        {
            offsets[0] = 0f;
            hasOffset[0] = true;
        }
        if (!hasOffset[^1])
        {
            offsets[^1] = 1f;
            hasOffset[^1] = true;
        }

        // Enforce monotonically non-decreasing specified offsets
        var maxSoFar = offsets[0];
        for (var i = 1; i < offsets.Length; i++)
        {
            if (hasOffset[i])
            {
                if (offsets[i] < maxSoFar) offsets[i] = maxSoFar;
                else maxSoFar = offsets[i];
            }
        }

        // Linearly distribute missing offsets between consecutive specified stops
        var anchor = 0;
        for (var i = 1; i < offsets.Length; i++)
        {
            if (!hasOffset[i]) continue;
            var gap = i - anchor;
            if (gap > 1)
            {
                var startVal = offsets[anchor];
                var endVal = offsets[i];
                for (var k = 1; k < gap; k++)
                {
                    offsets[anchor + k] = startVal + (endVal - startVal) * ((float)k / gap);
                }
            }
            anchor = i;
        }

        stops = new GradientStop[rawStops.Count];
        for (var i = 0; i < rawStops.Count; i++)
        {
            stops[i] = new GradientStop(offsets[i], rawStops[i].ColorRgba);
        }
        return true;
    }

    private static bool TryParseColorStopArg(ReadOnlySpan<char> arg, List<RawStop> output)
    {
        if (arg.IsEmpty) return false;
        var tokens = SplitTopLevelWhitespace(arg);
        if (tokens.Count < 1 || tokens.Count > 3) return false;

        var colorSpan = arg.Slice(tokens[0].Start, tokens[0].Length);
        if (!ColorRgba.TryParse(colorSpan, out var color))
        {
            return false;
        }

        if (tokens.Count == 1)
        {
            output.Add(new RawStop(color.Packed, null));
            return true;
        }

        if (!TryParsePercentageFraction(arg.Slice(tokens[1].Start, tokens[1].Length), out var p1))
        {
            return false;
        }
        output.Add(new RawStop(color.Packed, p1));

        if (tokens.Count == 3)
        {
            if (!TryParsePercentageFraction(arg.Slice(tokens[2].Start, tokens[2].Length), out var p2))
            {
                return false;
            }
            output.Add(new RawStop(color.Packed, p2));
        }

        return true;
    }

    private static bool TryParsePercentageFraction(ReadOnlySpan<char> token, out float fraction)
    {
        fraction = 0f;
        var s = token.Trim();
        if (s.IsEmpty) return false;

        if (s[^1] == '%')
        {
            if (float.TryParse(s[..^1], NumberStyles.Float, CultureInfo.InvariantCulture, out var pct) && float.IsFinite(pct))
            {
                fraction = pct * 0.01f;
                return true;
            }
            return false;
        }

        // CSS allows unitless 0 as 0%
        if (float.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var zero) && zero == 0f)
        {
            fraction = 0f;
            return true;
        }

        return false;
    }

    internal static List<(int Start, int Length)> SplitTopLevelCommas(ReadOnlySpan<char> span)
    {
        var list = new List<(int, int)>(4);
        var depth = 0;
        var start = 0;
        for (var i = 0; i < span.Length; i++)
        {
            var c = span[i];
            if (c == '(') depth++;
            else if (c == ')') depth--;
            else if (c == ',' && depth == 0)
            {
                list.Add((start, i - start));
                start = i + 1;
            }
        }
        list.Add((start, span.Length - start));
        return list;
    }

    internal static List<(int Start, int Length)> SplitTopLevelWhitespace(ReadOnlySpan<char> span)
    {
        var list = new List<(int, int)>(4);
        var depth = 0;
        var i = 0;
        while (i < span.Length)
        {
            while (i < span.Length && char.IsWhiteSpace(span[i])) i++;
            if (i >= span.Length) break;

            var start = i;
            while (i < span.Length)
            {
                var c = span[i];
                if (c == '(') depth++;
                else if (c == ')') depth--;
                else if (char.IsWhiteSpace(c) && depth == 0) break;
                i++;
            }
            list.Add((start, i - start));
        }
        return list;
    }
}

/// <summary>
/// Zero-reflection Native AOT CSS <c>box-shadow</c> parser supporting multi-layer outer and <c>inset</c> shadows.
/// </summary>
public static class CssBoxShadowParser
{
    /// <summary>Attempts to parse a CSS <c>box-shadow</c> declaration into one or more <see cref="BoxShadowEffect"/> layers.</summary>
    public static bool TryParse(ReadOnlySpan<char> css, out BoxShadowEffect[] shadows)
    {
        shadows = [];
        var trimmed = css.Trim();
        if (trimmed.IsEmpty) return false;
        if (trimmed.Equals("none", StringComparison.OrdinalIgnoreCase))
        {
            shadows = [];
            return true;
        }

        var layers = CssGradientParser.SplitTopLevelCommas(trimmed);
        if (layers.Count == 0) return false;

        var result = new BoxShadowEffect[layers.Count];
        for (var i = 0; i < layers.Count; i++)
        {
            var layerSpan = trimmed.Slice(layers[i].Start, layers[i].Length).Trim();
            if (!TryParseSingleLayer(layerSpan, out result[i]))
            {
                return false;
            }
        }

        shadows = result;
        return true;
    }

    /// <summary>Parses a CSS <c>box-shadow</c> declaration, throwing <see cref="FormatException"/> on invalid syntax.</summary>
    public static BoxShadowEffect[] Parse(ReadOnlySpan<char> css)
    {
        if (TryParse(css, out var shadows))
        {
            return shadows;
        }
        throw new FormatException($"Invalid CSS box-shadow '{css.ToString()}'.");
    }

    private static bool TryParseSingleLayer(ReadOnlySpan<char> layer, out BoxShadowEffect effect)
    {
        effect = default;
        if (layer.IsEmpty) return false;

        var tokens = CssGradientParser.SplitTopLevelWhitespace(layer);
        if (tokens.Count < 2) return false;

        var inset = false;
        var hasInset = false;
        var hasColor = false;
        var color = new ColorRgba(0, 0, 0, 255);
        Span<float> lengths = stackalloc float[4];
        var lengthCount = 0;
        var readingLengths = false;
        var finishedLengths = false;

        for (var i = 0; i < tokens.Count; i++)
        {
            var tok = layer.Slice(tokens[i].Start, tokens[i].Length);
            if (tok.Equals("inset", StringComparison.OrdinalIgnoreCase))
            {
                if (hasInset) return false;
                if (readingLengths) finishedLengths = true;
                inset = true;
                hasInset = true;
                continue;
            }

            if (TryParsePxLength(tok, out var px))
            {
                if (finishedLengths || lengthCount >= 4) return false;
                readingLengths = true;
                lengths[lengthCount++] = px;
                continue;
            }

            if (ColorRgba.TryParse(tok, out var parsedColor))
            {
                if (hasColor) return false;
                if (readingLengths) finishedLengths = true;
                color = parsedColor;
                hasColor = true;
                continue;
            }

            return false;
        }

        if (lengthCount < 2) return false;
        var offsetX = lengths[0];
        var offsetY = lengths[1];
        var blur = lengthCount >= 3 ? lengths[2] : 0f;
        var spread = lengthCount >= 4 ? lengths[3] : 0f;

        // Per CSS Backgrounds & Borders L3 §7.1, negative blur radius is invalid.
        if (blur < 0f) return false;

        effect = new BoxShadowEffect(offsetX, offsetY, blur, spread, color.Packed, inset);
        return true;
    }

    private static bool TryParsePxLength(ReadOnlySpan<char> token, out float px)
    {
        px = 0f;
        if (token.IsEmpty) return false;

        if (token.EndsWith("px", StringComparison.OrdinalIgnoreCase))
        {
            return float.TryParse(token[..^2], NumberStyles.Float, CultureInfo.InvariantCulture, out px) && float.IsFinite(px);
        }

        // Unitless 0 is valid in CSS
        if (float.TryParse(token, NumberStyles.Float, CultureInfo.InvariantCulture, out var zero) && zero == 0f)
        {
            px = 0f;
            return true;
        }

        return false;
    }
}
