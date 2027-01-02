using System.Globalization;

namespace WowUI.Style;

/// <summary>CSS <c>text-align</c> horizontal alignment values supported by <see cref="StyleDeclaration"/> and <see cref="ComputedStyle"/>.</summary>
public enum CssTextAlign : byte
{
    /// <summary>Inherits parent alignment or defaults to layout start/left.</summary>
    Unset = 0,
    Left = 1,
    Center = 2,
    Right = 3,
    Start = 4,
    End = 5,
    Justify = 6
}

/// <summary>CSS <c>white-space</c> line-wrapping modes supported by <see cref="StyleDeclaration"/> and <see cref="ComputedStyle"/>.</summary>
public enum CssWhiteSpace : byte
{
    Normal = 0,
    NoWrap = 1,
    Pre = 2,
    PreWrap = 3,
    PreLine = 4
}

/// <summary>CSS <c>text-overflow</c> truncation behavior supported by <see cref="StyleDeclaration"/> and <see cref="ComputedStyle"/>.</summary>
public enum CssTextOverflow : byte
{
    Clip = 0,
    Ellipsis = 1
}

/// <summary>CSS <c>border-style</c> line styles supported by <see cref="StyleDeclaration"/>, <see cref="ComputedStyle"/>, and GPU/Skia renderers.</summary>
public enum CssBorderStyle : byte
{
    Solid = 0,
    Dashed = 1,
    Dotted = 2,
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Naming", "CA1720:Identifier contains type name", Justification = "Matches the standard W3C CSS border-style: double keyword.")]
    Double = 3,
    None = 4
}

/// <summary>
/// Compact per-side border style overrides (top/right/bottom/left) stored on <see cref="ComputedStyle"/>.
/// Sides whose bit in <see cref="OverrideMask"/> is clear fall back to the node's unified <c>BorderStyle</c>.
/// </summary>
public readonly record struct SideBorderStyles(
    CssBorderStyle Top,
    CssBorderStyle Right,
    CssBorderStyle Bottom,
    CssBorderStyle Left,
    byte OverrideMask)
{
    private const byte TopBit = 1 << 0;
    private const byte RightBit = 1 << 1;
    private const byte BottomBit = 1 << 2;
    private const byte LeftBit = 1 << 3;

    /// <summary>True when at least one side has an explicit per-side border style override.</summary>
    public bool HasAnyOverride => OverrideMask != 0;

    /// <summary>Resolves the effective top border style, falling back to <paramref name="fallbackStyle"/>.</summary>
    public CssBorderStyle ResolveTop(CssBorderStyle fallbackStyle) => (OverrideMask & TopBit) != 0 ? Top : fallbackStyle;

    /// <summary>Resolves the effective right border style, falling back to <paramref name="fallbackStyle"/>.</summary>
    public CssBorderStyle ResolveRight(CssBorderStyle fallbackStyle) => (OverrideMask & RightBit) != 0 ? Right : fallbackStyle;

    /// <summary>Resolves the effective bottom border style, falling back to <paramref name="fallbackStyle"/>.</summary>
    public CssBorderStyle ResolveBottom(CssBorderStyle fallbackStyle) => (OverrideMask & BottomBit) != 0 ? Bottom : fallbackStyle;

    /// <summary>Resolves the effective left border style, falling back to <paramref name="fallbackStyle"/>.</summary>
    public CssBorderStyle ResolveLeft(CssBorderStyle fallbackStyle) => (OverrideMask & LeftBit) != 0 ? Left : fallbackStyle;

    public SideBorderStyles WithTop(CssBorderStyle style) => new(style, Right, Bottom, Left, (byte)(OverrideMask | TopBit));
    public SideBorderStyles WithRight(CssBorderStyle style) => new(Top, style, Bottom, Left, (byte)(OverrideMask | RightBit));
    public SideBorderStyles WithBottom(CssBorderStyle style) => new(Top, Right, style, Left, (byte)(OverrideMask | BottomBit));
    public SideBorderStyles WithLeft(CssBorderStyle style) => new(Top, Right, Bottom, style, (byte)(OverrideMask | LeftBit));
}

/// <summary>CSS <c>font-style</c> slant mode (inherited).</summary>
public enum CssFontStyle : byte
{
    Normal = 0,
    Italic = 1
}

/// <summary>CSS <c>text-decoration-line</c> bitmask.</summary>
[Flags]
public enum CssTextDecorationLine : byte
{
    None = 0,
    Underline = 1 << 0,
    Overline = 1 << 1,
    LineThrough = 1 << 2
}

/// <summary>CSS <c>text-transform</c> capitalization mode (inherited).</summary>
public enum CssTextTransform : byte
{
    None = 0,
    Uppercase = 1,
    Lowercase = 2,
    Capitalize = 3
}

/// <summary>CSS <c>word-break</c> line-breaking mode (inherited).</summary>
public enum CssWordBreak : byte
{
    Normal = 0,
    BreakAll = 1,
    KeepAll = 2
}

/// <summary>CSS <c>overflow-wrap</c> / <c>word-wrap</c> mode (inherited).</summary>
public enum CssOverflowWrap : byte
{
    Normal = 0,
    BreakWord = 1,
    Anywhere = 2
}

/// <summary>CSS <c>visibility</c> mode (inherited; <see cref="Hidden"/> preserves layout box while skipping paint/hit-test).</summary>
public enum CssVisibility : byte
{
    Visible = 0,
    Hidden = 1
}

/// <summary>CSS <c>pointer-events</c> hit-testing mode (inherited).</summary>
public enum CssPointerEvents : byte
{
    Auto = 0,
    None = 1
}

/// <summary>CSS <c>cursor</c> hint (inherited).</summary>
public enum CssCursor : byte
{
    Auto = 0,
    Default = 1,
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Naming", "CA1720:Identifier contains type name", Justification = "Matches standard W3C CSS cursor: pointer keyword.")]
    Pointer = 2,
    Text = 3,
    Move = 4,
    NotAllowed = 5,
    Grab = 6,
    Grabbing = 7,
    Crosshair = 8,
    Help = 9,
    Wait = 10,
    Progress = 11,
    EwResize = 12,
    NsResize = 13,
    NwseResize = 14,
    NeswResize = 15,
    ColResize = 16,
    RowResize = 17,
    ZoomIn = 18,
    ZoomOut = 19,
    None = 20
}

/// <summary>Single CSS <c>text-shadow</c> specification.</summary>
public readonly record struct TextShadowToken(
    float OffsetX,
    float OffsetY,
    float BlurRadius,
    ColorRgba Color,
    bool HasShadow = true)
{
    public static readonly TextShadowToken None = new(0f, 0f, 0f, default, false);

    /// <summary>Zero-reflection parser for CSS <c>text-shadow</c> (<c>none</c> or <c>&lt;x&gt; &lt;y&gt; [&lt;blur&gt;] [&lt;color&gt;]</c>).</summary>
    public static bool TryParse(string raw, out TextShadowToken token)
    {
        token = None;
        if (string.IsNullOrWhiteSpace(raw)) return false;
        var s = raw.Trim();
        if (s.Equals("none", StringComparison.OrdinalIgnoreCase)) return true;

        // Take first layer if comma-separated
        var commaDepth = 0;
        for (var i = 0; i < s.Length; i++)
        {
            if (s[i] == '(') commaDepth++;
            else if (s[i] == ')' && commaDepth > 0) commaDepth--;
            else if (s[i] == ',' && commaDepth == 0) { s = s[..i].Trim(); break; }
        }

        // Tokenize top-level whitespace preserving functional color args like rgba(0, 0, 0, 0.5)
        Span<float> nums = stackalloc float[3];
        var numCount = 0;
        var color = new ColorRgba(0, 0, 0, 128);
        var hasColor = false;
        var pos = 0;
        while (pos < s.Length)
        {
            while (pos < s.Length && char.IsWhiteSpace(s[pos])) pos++;
            if (pos >= s.Length) break;
            var start = pos;
            var pDepth = 0;
            while (pos < s.Length && (!char.IsWhiteSpace(s[pos]) || pDepth > 0))
            {
                if (s[pos] == '(') pDepth++;
                else if (s[pos] == ')' && pDepth > 0) pDepth--;
                pos++;
            }
            var part = s[start..pos];
            if (CssLength.TryParse(part, out var len) && len.Unit == CssLengthUnit.Px)
            {
                if (numCount >= 3) return false;
                nums[numCount++] = len.PxValue;
            }
            else if (ColorRgba.TryParse(part, out var parsedColor))
            {
                if (hasColor) return false;
                color = parsedColor;
                hasColor = true;
            }
            else
            {
                return false;
            }
        }

        if (numCount < 2) return false;
        var blur = numCount >= 3 ? MathF.Max(0f, nums[2]) : 0f;
        token = new TextShadowToken(nums[0], nums[1], blur, color, HasShadow: true);
        return true;
    }
}

/// <summary>CSS <c>outline</c> specification rendered outside <c>BorderBox</c> without affecting layout.</summary>
public readonly record struct OutlineStyleToken(
    float Width,
    CssBorderStyle Style,
    uint ColorRgba,
    float Offset = 0f)
{
    public bool IsVisible => Width > 0f && Style != CssBorderStyle.None && (ColorRgba >> 24) != 0;
}

/// <summary>Compact per-corner CSS <c>border-radius</c> overrides (top-left, top-right, bottom-right, bottom-left).</summary>
public readonly record struct CornerRadii(
    float TopLeft,
    float TopRight,
    float BottomRight,
    float BottomLeft,
    byte OverrideMask)
{
    private const byte TopLeftBit = 1 << 0;
    private const byte TopRightBit = 1 << 1;
    private const byte BottomRightBit = 1 << 2;
    private const byte BottomLeftBit = 1 << 3;

    public bool HasAnyOverride => OverrideMask != 0;

    public float ResolveTopLeft(float fallback) => (OverrideMask & TopLeftBit) != 0 ? TopLeft : fallback;
    public float ResolveTopRight(float fallback) => (OverrideMask & TopRightBit) != 0 ? TopRight : fallback;
    public float ResolveBottomRight(float fallback) => (OverrideMask & BottomRightBit) != 0 ? BottomRight : fallback;
    public float ResolveBottomLeft(float fallback) => (OverrideMask & BottomLeftBit) != 0 ? BottomLeft : fallback;

    public CornerRadii WithTopLeft(float r) => new(r, TopRight, BottomRight, BottomLeft, (byte)(OverrideMask | TopLeftBit));
    public CornerRadii WithTopRight(float r) => new(TopLeft, r, BottomRight, BottomLeft, (byte)(OverrideMask | TopRightBit));
    public CornerRadii WithBottomRight(float r) => new(TopLeft, TopRight, r, BottomLeft, (byte)(OverrideMask | BottomRightBit));
    public CornerRadii WithBottomLeft(float r) => new(TopLeft, TopRight, BottomRight, r, (byte)(OverrideMask | BottomLeftBit));

    public static CornerRadii AllFour(float tl, float tr, float br, float bl)
        => new(tl, tr, br, bl, TopLeftBit | TopRightBit | BottomRightBit | BottomLeftBit);
}

/// <summary>
/// Compact per-side border color overrides (top/right/bottom/left) stored on <see cref="ComputedStyle"/>.
/// Sides whose bit in <see cref="OverrideMask"/> is clear fall back to the node's unified <c>BorderColorRgba</c>.
/// </summary>
public readonly record struct SideBorderColors(
    uint TopRgba,
    uint RightRgba,
    uint BottomRgba,
    uint LeftRgba,
    byte OverrideMask)
{
    private const byte TopBit = 1 << 0;
    private const byte RightBit = 1 << 1;
    private const byte BottomBit = 1 << 2;
    private const byte LeftBit = 1 << 3;

    /// <summary>True when at least one side has an explicit per-side color override.</summary>
    public bool HasAnyOverride => OverrideMask != 0;

    /// <summary>Resolves the effective top border color, falling back to <paramref name="fallbackRgba"/>.</summary>
    public uint ResolveTop(uint fallbackRgba) => (OverrideMask & TopBit) != 0 ? TopRgba : fallbackRgba;

    /// <summary>Resolves the effective right border color, falling back to <paramref name="fallbackRgba"/>.</summary>
    public uint ResolveRight(uint fallbackRgba) => (OverrideMask & RightBit) != 0 ? RightRgba : fallbackRgba;

    /// <summary>Resolves the effective bottom border color, falling back to <paramref name="fallbackRgba"/>.</summary>
    public uint ResolveBottom(uint fallbackRgba) => (OverrideMask & BottomBit) != 0 ? BottomRgba : fallbackRgba;

    /// <summary>Resolves the effective left border color, falling back to <paramref name="fallbackRgba"/>.</summary>
    public uint ResolveLeft(uint fallbackRgba) => (OverrideMask & LeftBit) != 0 ? LeftRgba : fallbackRgba;

    public SideBorderColors WithTop(uint rgba) => new(rgba, RightRgba, BottomRgba, LeftRgba, (byte)(OverrideMask | TopBit));
    public SideBorderColors WithRight(uint rgba) => new(TopRgba, rgba, BottomRgba, LeftRgba, (byte)(OverrideMask | RightBit));
    public SideBorderColors WithBottom(uint rgba) => new(TopRgba, RightRgba, rgba, LeftRgba, (byte)(OverrideMask | BottomBit));
    public SideBorderColors WithLeft(uint rgba) => new(TopRgba, RightRgba, BottomRgba, rgba, (byte)(OverrideMask | LeftBit));
}

/// <summary>
/// Zero-reflection formatting helpers invoked by compiler-generated stylesheet factories when interpolating
/// Design Tokens inside CSS string expressions (such as <c>linear-gradient(135deg, {token.ColorPrimary}, ...)</c>).
/// </summary>
public static class CssValueFormatter
{
    /// <summary>Formats <paramref name="color"/> as a canonical CSS hex or <c>rgba()</c> color string.</summary>
    public static string FormatColor(ColorRgba color)
    {
        if (color.A == 255)
        {
            return string.Format(CultureInfo.InvariantCulture, "#{0:X2}{1:X2}{2:X2}", color.R, color.G, color.B);
        }
        return string.Format(
            CultureInfo.InvariantCulture,
            "rgba({0},{1},{2},{3:0.###})",
            color.R,
            color.G,
            color.B,
            color.A / 255f);
    }

    /// <summary>Formats a pre-formatted CSS color string (or falls back to <c>transparent</c> when null/empty).</summary>
    public static string FormatColor(string? color) => string.IsNullOrWhiteSpace(color) ? "transparent" : color.Trim();
}

/// <summary>
/// Zero-reflection CSS <c>backdrop-filter</c> / <c>-webkit-backdrop-filter</c> parser supporting
/// <c>none</c> and <c>blur(&lt;non-negative-length&gt;)</c> (in <c>px</c>, <c>rem</c>, <c>em</c>, or unitless <c>0</c>).
/// </summary>
public static class CssBackdropFilterParser
{
    /// <summary>Parses a CSS <c>backdrop-filter</c> value into a non-negative logical blur radius in pixels (<c>0</c> for <c>none</c>).</summary>
    public static bool TryParseBlurPx(
        ReadOnlySpan<char> raw,
        out float blurRadiusPx)
        => TryParseBlurPx(raw, elementFontSize: 14f, rootFontSize: 16f, viewportWidth: 0f, viewportHeight: 0f, out blurRadiusPx);

    /// <summary>Parses a CSS <c>backdrop-filter</c> string into a non-negative logical blur radius in pixels (<c>0</c> for <c>none</c>).</summary>
    public static bool TryParseBlurPx(
        string? raw,
        out float blurRadiusPx)
        => TryParseBlurPx(raw is not null ? raw.AsSpan() : ReadOnlySpan<char>.Empty, out blurRadiusPx);

    /// <summary>Parses a CSS <c>backdrop-filter</c> value against active font/viewport dimensions.</summary>
    public static bool TryParseBlurPx(
        ReadOnlySpan<char> raw,
        float elementFontSize,
        float rootFontSize,
        float viewportWidth,
        float viewportHeight,
        out float blurRadiusPx)
    {
        blurRadiusPx = 0f;
        var s = raw.Trim();
        if (s.IsEmpty)
        {
            return false;
        }

        if (s.Equals("none", StringComparison.OrdinalIgnoreCase))
        {
            blurRadiusPx = 0f;
            return true;
        }

        if (s.Length < 6 || !s.StartsWith("blur(", StringComparison.OrdinalIgnoreCase) || s[^1] != ')')
        {
            return false;
        }

        // Verify the opening '(' of blur( closes at the final character (no trailing extra filter tokens).
        var depth = 0;
        for (var i = 4; i < s.Length; i++)
        {
            if (s[i] == '(') depth++;
            else if (s[i] == ')')
            {
                depth--;
                if (depth == 0 && i != s.Length - 1)
                {
                    return false;
                }
            }
        }
        if (depth != 0)
        {
            return false;
        }

        var inner = s[5..^1].Trim();
        if (inner.IsEmpty)
        {
            return false;
        }

        if (!CssLength.TryParse(inner, out var len) || len.IsAuto || len.UsesPercent)
        {
            return false;
        }

        var fs = elementFontSize > 0f ? elementFontSize : 14f;
        var rfs = rootFontSize > 0f ? rootFontSize : 16f;
        var ctx = new CssLengthContext(0f, fs, fs, rfs, viewportWidth, viewportHeight);
        if (!len.TryResolve(in ctx, out var px) || !float.IsFinite(px) || px < 0f)
        {
            return false;
        }

        blurRadiusPx = px;
        return true;
    }
}

/// <summary>
/// Zero-allocation steady-state cache and no-op fast path for CSS <c>text-transform</c> string conversions
/// shared by <c>FlexLayoutEngine</c> and <c>RenderFramePipeline</c>.
/// </summary>
public static class CssTextTransformCache
{
    private const int MaxEntries = 512;
    private static readonly Lock s_lock = new();
    private static readonly Dictionary<(string Source, CssTextTransform Transform), string> s_cache = new(64);

    [ThreadStatic] private static string? t_lastSource;
    [ThreadStatic] private static CssTextTransform t_lastTransform;
    [ThreadStatic] private static string? t_lastResult;

    /// <summary>Applies <paramref name="transform"/> to <paramref name="text"/> with zero steady-state allocations.</summary>
    public static string Apply(string text, CssTextTransform transform)
    {
        if (string.IsNullOrEmpty(text) || transform == CssTextTransform.None)
        {
            return text;
        }

        if (ReferenceEquals(t_lastSource, text) && t_lastTransform == transform && t_lastResult is not null)
        {
            return t_lastResult;
        }

        if (IsAlreadyTransformed(text.AsSpan(), transform))
        {
            t_lastSource = text;
            t_lastTransform = transform;
            t_lastResult = text;
            return text;
        }

        string transformed;
        lock (s_lock)
        {
            if (!s_cache.TryGetValue((text, transform), out transformed!))
            {
                transformed = transform switch
                {
                    CssTextTransform.Uppercase => text.ToUpperInvariant(),
                    CssTextTransform.Lowercase => text.ToLowerInvariant(),
                    CssTextTransform.Capitalize => CapitalizeWords(text),
                    _ => text
                };
                if (s_cache.Count >= MaxEntries)
                {
                    s_cache.Clear();
                }
                s_cache[(text, transform)] = transformed;
            }
        }

        t_lastSource = text;
        t_lastTransform = transform;
        t_lastResult = transformed;
        return transformed;
    }

    /// <summary>Clears cached transformed strings when trimming idle memory.</summary>
    public static void Trim()
    {
        t_lastSource = null;
        t_lastResult = null;
        lock (s_lock)
        {
            s_cache.Clear();
        }
    }

    private static bool IsAlreadyTransformed(ReadOnlySpan<char> span, CssTextTransform transform)
    {
        switch (transform)
        {
            case CssTextTransform.Uppercase:
                for (var i = 0; i < span.Length; i++)
                {
                    var c = span[i];
                    if (char.ToUpperInvariant(c) != c) return false;
                }
                return true;

            case CssTextTransform.Lowercase:
                for (var i = 0; i < span.Length; i++)
                {
                    var c = span[i];
                    if (char.ToLowerInvariant(c) != c) return false;
                }
                return true;

            case CssTextTransform.Capitalize:
            {
                var atWordStart = true;
                for (var i = 0; i < span.Length; i++)
                {
                    var c = span[i];
                    if (char.IsWhiteSpace(c))
                    {
                        atWordStart = true;
                    }
                    else if (atWordStart)
                    {
                        if (char.ToUpperInvariant(c) != c) return false;
                        atWordStart = false;
                    }
                }
                return true;
            }

            default:
                return true;
        }
    }

    private static string CapitalizeWords(string text)
        => string.Create(text.Length, text, static (dst, src) =>
        {
            var atWordStart = true;
            for (var i = 0; i < src.Length; i++)
            {
                var c = src[i];
                if (char.IsWhiteSpace(c))
                {
                    dst[i] = c;
                    atWordStart = true;
                }
                else if (atWordStart)
                {
                    dst[i] = char.ToUpperInvariant(c);
                    atWordStart = false;
                }
                else
                {
                    dst[i] = c;
                }
            }
        });
}
