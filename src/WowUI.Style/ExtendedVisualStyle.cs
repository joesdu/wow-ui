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
