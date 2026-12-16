using System.Globalization;

namespace WowUI.Style;

/// <summary>
/// Zero-boxing AOT partial override primitive distinguishing "unset" from explicit values in TokenPatch types.
/// </summary>
public readonly record struct Optional<T>(bool HasValue, T Value)
{
    public static readonly Optional<T> None = new(false, default!);
    public static implicit operator Optional<T>(T value) => new(true, value);
    public T OrElse(T fallback) => HasValue ? Value : fallback;
}

public readonly record struct ColorRgba(byte R, byte G, byte B, byte A = 255)
{
    public uint Packed => ((uint)A << 24) | ((uint)R << 16) | ((uint)G << 8) | B;

    public ColorRgba WithAlpha(float alpha)
        => new(R, G, B, (byte)Math.Clamp(MathF.Round(alpha * 255f, MidpointRounding.AwayFromZero), 0, 255));

    public string ToHex() => A == 255 ? $"#{R:X2}{G:X2}{B:X2}" : $"#{R:X2}{G:X2}{B:X2}{A:X2}";

    /// <summary>
    /// Converts HSL(A) coordinates (hue in degrees, saturation/lightness in 0..100, alpha in 0..1) to <see cref="ColorRgba"/>.
    /// </summary>
    public static ColorRgba FromHsl(float hueDegrees, float saturationPercent, float lightnessPercent, float alpha = 1f)
    {
        var h = hueDegrees % 360f;
        if (h < 0f) h += 360f;

        var s = Math.Clamp(saturationPercent, 0f, 100f) * 0.01f;
        var l = Math.Clamp(lightnessPercent, 0f, 100f) * 0.01f;
        var a = Math.Clamp(alpha, 0f, 1f);

        var c = (1f - MathF.Abs(2f * l - 1f)) * s;
        var x = c * (1f - MathF.Abs((h / 60f) % 2f - 1f));
        var m = l - c * 0.5f;

        float r1, g1, b1;
        if (h < 60f) { r1 = c; g1 = x; b1 = 0f; }
        else if (h < 120f) { r1 = x; g1 = c; b1 = 0f; }
        else if (h < 180f) { r1 = 0f; g1 = c; b1 = x; }
        else if (h < 240f) { r1 = 0f; g1 = x; b1 = c; }
        else if (h < 300f) { r1 = x; g1 = 0f; b1 = c; }
        else { r1 = c; g1 = 0f; b1 = x; }

        return new ColorRgba(
            (byte)Math.Clamp(MathF.Round((r1 + m) * 255f, MidpointRounding.AwayFromZero), 0f, 255f),
            (byte)Math.Clamp(MathF.Round((g1 + m) * 255f, MidpointRounding.AwayFromZero), 0f, 255f),
            (byte)Math.Clamp(MathF.Round((b1 + m) * 255f, MidpointRounding.AwayFromZero), 0f, 255f),
            (byte)Math.Clamp(MathF.Round(a * 255f, MidpointRounding.AwayFromZero), 0f, 255f));
    }

    /// <summary>Parses a CSS hex color (<c>#RGB</c>, <c>#RGBA</c>, <c>#RRGGBB</c>, or <c>#RRGGBBAA</c>).</summary>
    public static ColorRgba FromHex(ReadOnlySpan<char> hex)
    {
        if (CssColorParser.TryParseHex(hex, out var color))
        {
            return color;
        }
        throw new FormatException($"Invalid hex color '{hex.ToString()}'.");
    }

    /// <summary>
    /// Attempts to parse any supported CSS color literal (<c>#RGB</c>, <c>#RGBA</c>, <c>#RRGGBB</c>, <c>#RRGGBBAA</c>,
    /// <c>rgb()</c>, <c>rgba()</c>, <c>hsl()</c>, <c>hsla()</c>, or standard named color) with zero heap allocation.
    /// </summary>
    public static bool TryParse(ReadOnlySpan<char> cssColor, out ColorRgba color)
        => CssColorParser.TryParse(cssColor, out color);

    /// <summary>Parses a CSS color literal, throwing <see cref="FormatException"/> on invalid syntax.</summary>
    public static ColorRgba Parse(ReadOnlySpan<char> cssColor)
    {
        if (CssColorParser.TryParse(cssColor, out var color))
        {
            return color;
        }
        throw new FormatException($"Invalid CSS color '{cssColor.ToString()}'.");
    }
}

/// <summary>
/// Single CSS <c>box-shadow</c> layer (offset-x, offset-y, blur-radius, spread-radius, color, optional inset).
/// </summary>
public readonly record struct BoxShadowLayer(
    float OffsetX,
    float OffsetY,
    float BlurRadius,
    float SpreadRadius,
    ColorRgba Color,
    bool Inset = false)
{
    /// <summary>Formats this shadow layer in standard CSS syntax.</summary>
    public string ToCss()
    {
        var inv = CultureInfo.InvariantCulture;
        var alpha = MathF.Round(Color.A / 255f, 2);
        var colorCss = Color.A == 255
            ? $"rgb({Color.R}, {Color.G}, {Color.B})"
            : string.Create(inv, $"rgba({Color.R}, {Color.G}, {Color.B}, {alpha:0.##})");
        var prefix = Inset ? "inset " : string.Empty;
        return string.Create(inv, $"{prefix}{OffsetX:0.##}px {OffsetY:0.##}px {BlurRadius:0.##}px {SpreadRadius:0.##}px {colorCss}");
    }
}

/// <summary>
/// Zero-boxing multi-layer CSS <c>box-shadow</c> token value supporting Ant Design v5 3-layer elevation shadows.
/// </summary>
public readonly record struct BoxShadowToken(
    BoxShadowLayer Layer1,
    BoxShadowLayer Layer2 = default,
    BoxShadowLayer Layer3 = default,
    byte LayerCount = 1)
{
    /// <summary>Empty shadow (<c>none</c>).</summary>
    public static readonly BoxShadowToken None = new(default, default, default, 0);

    /// <summary>Formats all active layers as a comma-separated CSS <c>box-shadow</c> value.</summary>
    public string ToCss() => LayerCount switch
    {
        0 => "none",
        1 => Layer1.ToCss(),
        2 => $"{Layer1.ToCss()}, {Layer2.ToCss()}",
        _ => $"{Layer1.ToCss()}, {Layer2.ToCss()}, {Layer3.ToCss()}"
    };
}

/// <summary>
/// 10-step Ant Design v5 semantic color ramp derived from a seed color via the HSV palette algorithm.
/// </summary>
public readonly record struct SemanticColorPalette(
    ColorRgba Bg,
    ColorRgba BgHover,
    ColorRgba Border,
    ColorRgba BorderHover,
    ColorRgba Hover,
    ColorRgba Base,
    ColorRgba Active,
    ColorRgba TextHover,
    ColorRgba Text,
    ColorRgba TextActive)
{
    /// <summary>Derives an Ant Design v5 10-step semantic color ramp for light or dark themes with zero heap allocation.</summary>
    public static SemanticColorPalette FromSeed(ColorRgba baseColor, bool isDark, ColorRgba? darkBackground = null)
    {
        Span<ColorRgba> steps = stackalloc ColorRgba[10];
        FastColor.GeneratePalette(baseColor, isDark, steps, darkBackground);

        if (isDark)
        {
            // AntD v5 themes/dark/colors.ts mapping:
            // Hover/TextHover = step 7 (lighter on dark surface), Base/Text = step 6, Active/TextActive = step 5 (darker).
            return new SemanticColorPalette(
                Bg: steps[0],
                BgHover: steps[1],
                Border: steps[2],
                BorderHover: steps[3],
                Hover: steps[6],
                Base: steps[5],
                Active: steps[4],
                TextHover: steps[6],
                Text: steps[5],
                TextActive: steps[4]);
        }

        // AntD v5 themes/default/colors.ts mapping
        return new SemanticColorPalette(
            Bg: steps[0],
            BgHover: steps[1],
            Border: steps[2],
            BorderHover: steps[3],
            Hover: steps[4],
            Base: steps[5],
            Active: steps[6],
            TextHover: steps[4],
            Text: steps[5],
            TextActive: steps[6]);
    }
}

/// <summary>
/// Zero-allocation color derivation math aligned with Ant Design v5 (<c>@ant-design/colors</c> and <c>@ant-design/fast-color</c>).
/// </summary>
public static class FastColor
{
    private const int HueStep = 2;
    private const double SaturationStepLight = 0.16;
    private const double SaturationStepDark = 0.05;
    private const double BrightnessStepLight = 0.05;
    private const double BrightnessStepDark = 0.15;
    private const int LightColorCount = 5;
    private const int DarkColorCount = 4;

    private static readonly (int Index, float Amount)[] DarkColorMap =
    [
        (7, 0.15f),
        (6, 0.25f),
        (5, 0.30f),
        (5, 0.45f),
        (5, 0.65f),
        (5, 0.85f),
        (4, 0.90f),
        (3, 0.95f),
        (2, 0.97f),
        (1, 0.98f)
    ];

    public static ColorRgba Mix(ColorRgba a, ColorRgba b, float ratio)
    {
        var t = Math.Clamp(ratio, 0f, 1f);
        var inv = 1f - t;
        return new(
            (byte)Math.Clamp(MathF.Round(a.R * inv + b.R * t, MidpointRounding.AwayFromZero), 0f, 255f),
            (byte)Math.Clamp(MathF.Round(a.G * inv + b.G * t, MidpointRounding.AwayFromZero), 0f, 255f),
            (byte)Math.Clamp(MathF.Round(a.B * inv + b.B * t, MidpointRounding.AwayFromZero), 0f, 255f),
            (byte)Math.Clamp(MathF.Round(a.A * inv + b.A * t, MidpointRounding.AwayFromZero), 0f, 255f));
    }

    public static ColorRgba Lighten(ColorRgba c, float amount) => Mix(c, new(255, 255, 255, c.A), amount);
    public static ColorRgba Darken(ColorRgba c, float amount) => Mix(c, new(0, 0, 0, c.A), amount);

    /// <summary>
    /// Computes the translucent color over <paramref name="backgroundColor"/> that visually matches
    /// <paramref name="frontColor"/> with minimal alpha (AntD v5 <c>getAlphaColor</c>).
    /// </summary>
    public static ColorRgba GetAlphaColor(ColorRgba frontColor, ColorRgba backgroundColor)
    {
        if (frontColor.A < 255) return frontColor;

        double fR = frontColor.R;
        double fG = frontColor.G;
        double fB = frontColor.B;
        double bR = backgroundColor.R;
        double bG = backgroundColor.G;
        double bB = backgroundColor.B;

        for (var step = 1; step <= 100; step++)
        {
            var fA = step * 0.01;
            var r = Math.Round((fR - bR * (1.0 - fA)) / fA, MidpointRounding.AwayFromZero);
            var g = Math.Round((fG - bG * (1.0 - fA)) / fA, MidpointRounding.AwayFromZero);
            var b = Math.Round((fB - bB * (1.0 - fA)) / fA, MidpointRounding.AwayFromZero);

            if (r >= 0.0 && r <= 255.0 && g >= 0.0 && g <= 255.0 && b >= 0.0 && b <= 255.0)
            {
                return new ColorRgba(
                    (byte)r,
                    (byte)g,
                    (byte)b,
                    (byte)Math.Clamp(Math.Round(fA * 255.0, MidpointRounding.AwayFromZero), 0.0, 255.0));
            }
        }

        return frontColor;
    }

    /// <summary>
    /// Generates an Ant Design v5 10-step HSV palette (indices 0..9, where index 5 is the base color) for light or dark themes.
    /// </summary>
    public static ColorRgba[] GeneratePalette(ColorRgba baseColor, bool isDark)
    {
        var palette = new ColorRgba[10];
        GeneratePalette(baseColor, isDark, palette, darkBackground: null);
        return palette;
    }

    /// <summary>
    /// Generates an Ant Design v5 10-step HSV palette with a custom dark-theme background surface color.
    /// </summary>
    public static ColorRgba[] GeneratePalette(ColorRgba baseColor, bool isDark, ColorRgba darkBackground)
    {
        var palette = new ColorRgba[10];
        GeneratePalette(baseColor, isDark, palette, darkBackground);
        return palette;
    }

    /// <summary>
    /// Zero-allocation span overload filling a 10-element Ant Design v5 HSV palette.
    /// </summary>
    public static void GeneratePalette(
        ColorRgba baseColor,
        bool isDark,
        Span<ColorRgba> destination,
        ColorRgba? darkBackground = null)
    {
        if (destination.Length < 10)
        {
            throw new ArgumentException("Palette destination span must have length >= 10.", nameof(destination));
        }

        RgbToHsv(baseColor, out var h, out var s, out var v);
        Span<ColorRgba> lightPatterns = stackalloc ColorRgba[10];

        // Light steps: i = 5, 4, 3, 2, 1 -> indices 0..4
        for (var i = LightColorCount; i > 0; i--)
        {
            var hh = GetHue(h, i, isLight: true);
            var ss = GetSaturation(h, s, i, isLight: true);
            var vv = GetValue(v, i, isLight: true);
            lightPatterns[LightColorCount - i] = HsvToRgb(hh, ss, vv, baseColor.A);
        }

        // Base color at index 5
        lightPatterns[5] = baseColor;

        // Dark steps: i = 1, 2, 3, 4 -> indices 6..9
        for (var i = 1; i <= DarkColorCount; i++)
        {
            var hh = GetHue(h, i, isLight: false);
            var ss = GetSaturation(h, s, i, isLight: false);
            var vv = GetValue(v, i, isLight: false);
            lightPatterns[5 + i] = HsvToRgb(hh, ss, vv, baseColor.A);
        }

        if (!isDark)
        {
            lightPatterns.CopyTo(destination);
            return;
        }

        var bg = darkBackground ?? new ColorRgba(20, 20, 20);
        for (var i = 0; i < 10; i++)
        {
            var (idx, amount) = DarkColorMap[i];
            destination[i] = Mix(bg, lightPatterns[idx], amount);
        }
    }

    private static void RgbToHsv(ColorRgba color, out double h, out double s, out double v)
    {
        var r = color.R / 255.0;
        var g = color.G / 255.0;
        var b = color.B / 255.0;

        var max = Math.Max(r, Math.Max(g, b));
        var min = Math.Min(r, Math.Min(g, b));
        var d = max - min;

        v = max;
        s = max == 0.0 ? 0.0 : d / max;

        if (d == 0.0)
        {
            h = 0.0;
        }
        else if (max == r)
        {
            h = 60.0 * (((g - b) / d) + (g < b ? 6.0 : 0.0));
        }
        else if (max == g)
        {
            h = 60.0 * (((b - r) / d) + 2.0);
        }
        else
        {
            h = 60.0 * (((r - g) / d) + 4.0);
        }
    }

    private static ColorRgba HsvToRgb(double h, double s, double v, byte alpha)
    {
        var hh = h % 360.0;
        if (hh < 0.0) hh += 360.0;

        var c = v * s;
        var x = c * (1.0 - Math.Abs(((hh / 60.0) % 2.0) - 1.0));
        var m = v - c;

        double r1, g1, b1;
        if (hh < 60.0) { r1 = c; g1 = x; b1 = 0.0; }
        else if (hh < 120.0) { r1 = x; g1 = c; b1 = 0.0; }
        else if (hh < 180.0) { r1 = 0.0; g1 = c; b1 = x; }
        else if (hh < 240.0) { r1 = 0.0; g1 = x; b1 = c; }
        else if (hh < 300.0) { r1 = x; g1 = 0.0; b1 = c; }
        else { r1 = c; g1 = 0.0; b1 = x; }

        return new ColorRgba(
            (byte)Math.Clamp(Math.Round((r1 + m) * 255.0, MidpointRounding.AwayFromZero), 0.0, 255.0),
            (byte)Math.Clamp(Math.Round((g1 + m) * 255.0, MidpointRounding.AwayFromZero), 0.0, 255.0),
            (byte)Math.Clamp(Math.Round((b1 + m) * 255.0, MidpointRounding.AwayFromZero), 0.0, 255.0),
            alpha);
    }

    private static double GetHue(double h, int i, bool isLight)
    {
        var roundedH = Math.Round(h, MidpointRounding.AwayFromZero);
        double hue;
        if (roundedH >= 60.0 && roundedH <= 240.0)
        {
            hue = isLight ? roundedH - HueStep * i : roundedH + HueStep * i;
        }
        else
        {
            hue = isLight ? roundedH + HueStep * i : roundedH - HueStep * i;
        }

        if (hue < 0.0) hue += 360.0;
        else if (hue >= 360.0) hue -= 360.0;
        return hue;
    }

    private static double GetSaturation(double h, double s, int i, bool isLight)
    {
        // Achromatic gray remains gray
        if (h == 0.0 && s == 0.0) return s;

        double saturation;
        if (isLight)
        {
            saturation = s - SaturationStepLight * i;
        }
        else if (i == DarkColorCount)
        {
            saturation = s + SaturationStepLight;
        }
        else
        {
            saturation = s + SaturationStepDark * i;
        }

        if (saturation > 1.0) saturation = 1.0;
        if (isLight && i == LightColorCount && saturation > 0.1) saturation = 0.1;
        if (saturation < 0.06) saturation = 0.06;

        return Math.Round(saturation * 100.0, MidpointRounding.AwayFromZero) / 100.0;
    }

    private static double GetValue(double v, int i, bool isLight)
    {
        var value = isLight
            ? v + BrightnessStepLight * i
            : v - BrightnessStepDark * i;
        if (value > 1.0) value = 1.0;
        if (value < 0.0) value = 0.0;
        return Math.Round(value * 100.0, MidpointRounding.AwayFromZero) / 100.0;
    }
}

/// <summary>Marks a Design Token record for AOT zero-reflection TokenPatch generation.</summary>
[AttributeUsage(AttributeTargets.Struct | AttributeTargets.Class)]
public sealed class DesignTokenAttribute : Attribute;

/// <summary>
/// Implemented by component Design Token value types that can derive defaults from an <see cref="AliasToken"/>
/// with zero runtime reflection (100% Native AOT compatible).
/// </summary>
public interface IComponentToken<TSelf> where TSelf : struct, IComponentToken<TSelf>
{
    /// <summary>Derives default component token values from the resolved theme <see cref="AliasToken"/>.</summary>
    static abstract TSelf FromAlias(in AliasToken alias);
}

/// <summary>Tier 1: Atomic design DNA (Ant Design v5 SeedToken equivalent).</summary>
[DesignToken]
public readonly record struct SeedToken(
    ColorRgba ColorPrimary,
    ColorRgba ColorSuccess,
    ColorRgba ColorWarning,
    ColorRgba ColorError,
    ColorRgba ColorInfo,
    ColorRgba ColorLink,
    ColorRgba ColorBgBase,
    ColorRgba ColorTextBase,
    float FontSize,
    float BorderRadius,
    float ControlHeight,
    float SizeUnit,
    float SizeStep,
    float LineWidth,
    float MotionUnit,
    bool Motion,
    bool Wireframe,
    float OpacityImage,
    int ZIndexBase,
    int ZIndexPopupBase)
{
    public static readonly SeedToken Default = new(
        ColorPrimary: ColorRgba.FromHex("#1677FF"),
        ColorSuccess: ColorRgba.FromHex("#52C41A"),
        ColorWarning: ColorRgba.FromHex("#FAAD14"),
        ColorError: ColorRgba.FromHex("#FF4D4F"),
        ColorInfo: ColorRgba.FromHex("#1677FF"),
        ColorLink: default,
        ColorBgBase: ColorRgba.FromHex("#FFFFFF"),
        ColorTextBase: ColorRgba.FromHex("#000000"),
        FontSize: 14f,
        BorderRadius: 6f,
        ControlHeight: 32f,
        SizeUnit: 4f,
        SizeStep: 4f,
        LineWidth: 1f,
        MotionUnit: 0.1f,
        Motion: true,
        Wireframe: false,
        OpacityImage: 1f,
        ZIndexBase: 0,
        ZIndexPopupBase: 1000);
}

/// <summary>Zero-reflection partial SeedToken override for ConfigProvider.</summary>
public struct SeedTokenPatch
{
    public Optional<ColorRgba> ColorPrimary;
    public Optional<ColorRgba> ColorSuccess;
    public Optional<ColorRgba> ColorWarning;
    public Optional<ColorRgba> ColorError;
    public Optional<ColorRgba> ColorInfo;
    public Optional<ColorRgba> ColorLink;
    public Optional<ColorRgba> ColorBgBase;
    public Optional<ColorRgba> ColorTextBase;
    public Optional<float> FontSize;
    public Optional<float> BorderRadius;
    public Optional<float> ControlHeight;
    public Optional<float> SizeUnit;
    public Optional<float> SizeStep;
    public Optional<float> LineWidth;
    public Optional<float> MotionUnit;
    public Optional<bool> Motion;
    public Optional<bool> Wireframe;
    public Optional<float> OpacityImage;
    public Optional<int> ZIndexBase;
    public Optional<int> ZIndexPopupBase;

    public SeedToken ApplyTo(in SeedToken baseToken) => new(
        ColorPrimary.OrElse(baseToken.ColorPrimary),
        ColorSuccess.OrElse(baseToken.ColorSuccess),
        ColorWarning.OrElse(baseToken.ColorWarning),
        ColorError.OrElse(baseToken.ColorError),
        ColorInfo.OrElse(baseToken.ColorInfo),
        ColorLink.OrElse(baseToken.ColorLink),
        ColorBgBase.OrElse(baseToken.ColorBgBase),
        ColorTextBase.OrElse(baseToken.ColorTextBase),
        FontSize.OrElse(baseToken.FontSize),
        BorderRadius.OrElse(baseToken.BorderRadius),
        ControlHeight.OrElse(baseToken.ControlHeight),
        SizeUnit.OrElse(baseToken.SizeUnit),
        SizeStep.OrElse(baseToken.SizeStep),
        LineWidth.OrElse(baseToken.LineWidth),
        MotionUnit.OrElse(baseToken.MotionUnit),
        Motion.OrElse(baseToken.Motion),
        Wireframe.OrElse(baseToken.Wireframe),
        OpacityImage.OrElse(baseToken.OpacityImage),
        ZIndexBase.OrElse(baseToken.ZIndexBase),
        ZIndexPopupBase.OrElse(baseToken.ZIndexPopupBase));

    public uint GetHash()
    {
        var hc = new HashCode();
        hc.Add(ColorPrimary);
        hc.Add(ColorSuccess);
        hc.Add(ColorWarning);
        hc.Add(ColorError);
        hc.Add(ColorInfo);
        hc.Add(ColorLink);
        hc.Add(ColorBgBase);
        hc.Add(ColorTextBase);
        hc.Add(FontSize);
        hc.Add(BorderRadius);
        hc.Add(ControlHeight);
        hc.Add(SizeUnit);
        hc.Add(SizeStep);
        hc.Add(LineWidth);
        hc.Add(MotionUnit);
        hc.Add(Motion);
        hc.Add(Wireframe);
        hc.Add(OpacityImage);
        hc.Add(ZIndexBase);
        hc.Add(ZIndexPopupBase);
        return unchecked((uint)hc.ToHashCode());
    }
}

/// <summary>Tier 2: Algorithm-derived map tokens (Ant Design v5 MapToken equivalent).</summary>
public readonly record struct MapToken(
    SeedToken Seed,
    bool IsDark,
    bool IsCompact,
    SemanticColorPalette PrimaryPalette,
    SemanticColorPalette SuccessPalette,
    SemanticColorPalette WarningPalette,
    SemanticColorPalette ErrorPalette,
    SemanticColorPalette InfoPalette,
    ColorRgba ColorBgBase,
    ColorRgba ColorBgContainer,
    ColorRgba ColorBgElevated,
    ColorRgba ColorBgLayout,
    ColorRgba ColorBgSpotlight,
    ColorRgba ColorBgMask,
    ColorRgba ColorBgContainerDisabled,
    ColorRgba ColorText,
    ColorRgba ColorTextSecondary,
    ColorRgba ColorTextTertiary,
    ColorRgba ColorTextQuaternary,
    ColorRgba ColorFill,
    ColorRgba ColorFillSecondary,
    ColorRgba ColorFillTertiary,
    ColorRgba ColorFillQuaternary,
    ColorRgba ColorBorder,
    ColorRgba ColorBorderSecondary,
    ColorRgba ColorWhite,
    float FontSizeSM,
    float FontSizeLG,
    float FontSizeXL,
    float FontSizeHeading1,
    float FontSizeHeading2,
    float FontSizeHeading3,
    float FontSizeHeading4,
    float FontSizeHeading5,
    float LineHeight,
    float LineHeightSM,
    float LineHeightLG,
    float LineHeightHeading1,
    float LineHeightHeading2,
    float LineHeightHeading3,
    float LineHeightHeading4,
    float LineHeightHeading5,
    float BorderRadiusXS,
    float BorderRadiusSM,
    float BorderRadiusLG,
    float BorderRadiusOuter,
    float LineWidthBold,
    float ControlHeightXS,
    float ControlHeightSM,
    float ControlHeight,
    float ControlHeightLG,
    float SizeXXS,
    float SizeXS,
    float SizeSM,
    float Size,
    float SizeMS,
    float SizeMD,
    float SizeLG,
    float SizeXL,
    float SizeXXL,
    float PaddingXXS,
    float PaddingXS,
    float PaddingSM,
    float Padding,
    float PaddingMD,
    float PaddingLG,
    float PaddingXL,
    float MarginXXS,
    float MarginXS,
    float MarginSM,
    float Margin,
    float MarginMD,
    float MarginLG,
    float MarginXL,
    float MarginXXL,
    int MotionDurationFastMs,
    int MotionDurationMidMs,
    int MotionDurationSlowMs)
{
    // Primary 10-step semantic ramp
    public ColorRgba ColorPrimary => PrimaryPalette.Base;
    public ColorRgba ColorPrimaryBg => PrimaryPalette.Bg;
    public ColorRgba ColorPrimaryBgHover => PrimaryPalette.BgHover;
    public ColorRgba ColorPrimaryBorder => PrimaryPalette.Border;
    public ColorRgba ColorPrimaryBorderHover => PrimaryPalette.BorderHover;
    public ColorRgba ColorPrimaryHover => PrimaryPalette.Hover;
    public ColorRgba ColorPrimaryActive => PrimaryPalette.Active;
    public ColorRgba ColorPrimaryTextHover => PrimaryPalette.TextHover;
    public ColorRgba ColorPrimaryText => PrimaryPalette.Text;
    public ColorRgba ColorPrimaryTextActive => PrimaryPalette.TextActive;

    // Success 10-step semantic ramp
    public ColorRgba ColorSuccess => SuccessPalette.Base;
    public ColorRgba ColorSuccessBg => SuccessPalette.Bg;
    public ColorRgba ColorSuccessBgHover => SuccessPalette.BgHover;
    public ColorRgba ColorSuccessBorder => SuccessPalette.Border;
    public ColorRgba ColorSuccessBorderHover => SuccessPalette.BorderHover;
    public ColorRgba ColorSuccessHover => SuccessPalette.Hover;
    public ColorRgba ColorSuccessActive => SuccessPalette.Active;
    public ColorRgba ColorSuccessTextHover => SuccessPalette.TextHover;
    public ColorRgba ColorSuccessText => SuccessPalette.Text;
    public ColorRgba ColorSuccessTextActive => SuccessPalette.TextActive;

    // Warning 10-step semantic ramp
    public ColorRgba ColorWarning => WarningPalette.Base;
    public ColorRgba ColorWarningBg => WarningPalette.Bg;
    public ColorRgba ColorWarningBgHover => WarningPalette.BgHover;
    public ColorRgba ColorWarningBorder => WarningPalette.Border;
    public ColorRgba ColorWarningBorderHover => WarningPalette.BorderHover;
    public ColorRgba ColorWarningHover => WarningPalette.Hover;
    public ColorRgba ColorWarningActive => WarningPalette.Active;
    public ColorRgba ColorWarningTextHover => WarningPalette.TextHover;
    public ColorRgba ColorWarningText => WarningPalette.Text;
    public ColorRgba ColorWarningTextActive => WarningPalette.TextActive;

    // Error 10-step semantic ramp
    public ColorRgba ColorError => ErrorPalette.Base;
    public ColorRgba ColorErrorBg => ErrorPalette.Bg;
    public ColorRgba ColorErrorBgHover => ErrorPalette.BgHover;
    public ColorRgba ColorErrorBorder => ErrorPalette.Border;
    public ColorRgba ColorErrorBorderHover => ErrorPalette.BorderHover;
    public ColorRgba ColorErrorHover => ErrorPalette.Hover;
    public ColorRgba ColorErrorActive => ErrorPalette.Active;
    public ColorRgba ColorErrorTextHover => ErrorPalette.TextHover;
    public ColorRgba ColorErrorText => ErrorPalette.Text;
    public ColorRgba ColorErrorTextActive => ErrorPalette.TextActive;

    // Info 10-step semantic ramp
    public ColorRgba ColorInfo => InfoPalette.Base;
    public ColorRgba ColorInfoBg => InfoPalette.Bg;
    public ColorRgba ColorInfoBgHover => InfoPalette.BgHover;
    public ColorRgba ColorInfoBorder => InfoPalette.Border;
    public ColorRgba ColorInfoBorderHover => InfoPalette.BorderHover;
    public ColorRgba ColorInfoHover => InfoPalette.Hover;
    public ColorRgba ColorInfoActive => InfoPalette.Active;
    public ColorRgba ColorInfoTextHover => InfoPalette.TextHover;
    public ColorRgba ColorInfoText => InfoPalette.Text;
    public ColorRgba ColorInfoTextActive => InfoPalette.TextActive;

    // Backward-compatible neutral alias
    public ColorRgba ColorTextDisabled => ColorTextQuaternary;
}

/// <summary>Tier 3: Semantic shortcut tokens consumed by components (Ant Design v5 AliasToken equivalent).</summary>
public readonly record struct AliasToken(
    MapToken Map,
    ColorRgba ColorLink,
    ColorRgba ColorLinkHover,
    ColorRgba ColorLinkActive,
    ColorRgba ColorSplit,
    ColorRgba ControlOutline,
    ColorRgba ColorErrorOutline,
    ColorRgba ColorWarningOutline,
    float ControlOutlineWidth,
    float LineWidthFocus,
    float PaddingContentHorizontal,
    float PaddingContentHorizontalLG,
    float PaddingContentHorizontalSM,
    float PaddingContentVertical,
    float PaddingContentVerticalLG,
    float PaddingContentVerticalSM,
    int FontWeightStrong,
    float OpacityLoading,
    BoxShadowToken BoxShadow,
    BoxShadowToken BoxShadowSecondary,
    BoxShadowToken BoxShadowTertiary)
{
    // Primary 10-step semantic ramp
    public ColorRgba ColorPrimary => Map.ColorPrimary;
    public ColorRgba ColorPrimaryBg => Map.ColorPrimaryBg;
    public ColorRgba ColorPrimaryBgHover => Map.ColorPrimaryBgHover;
    public ColorRgba ColorPrimaryBorder => Map.ColorPrimaryBorder;
    public ColorRgba ColorPrimaryBorderHover => Map.ColorPrimaryBorderHover;
    public ColorRgba ColorPrimaryHover => Map.ColorPrimaryHover;
    public ColorRgba ColorPrimaryActive => Map.ColorPrimaryActive;
    public ColorRgba ColorPrimaryTextHover => Map.ColorPrimaryTextHover;
    public ColorRgba ColorPrimaryText => Map.ColorPrimaryText;
    public ColorRgba ColorPrimaryTextActive => Map.ColorPrimaryTextActive;

    // Success 10-step semantic ramp
    public ColorRgba ColorSuccess => Map.ColorSuccess;
    public ColorRgba ColorSuccessBg => Map.ColorSuccessBg;
    public ColorRgba ColorSuccessBgHover => Map.ColorSuccessBgHover;
    public ColorRgba ColorSuccessBorder => Map.ColorSuccessBorder;
    public ColorRgba ColorSuccessBorderHover => Map.ColorSuccessBorderHover;
    public ColorRgba ColorSuccessHover => Map.ColorSuccessHover;
    public ColorRgba ColorSuccessActive => Map.ColorSuccessActive;
    public ColorRgba ColorSuccessTextHover => Map.ColorSuccessTextHover;
    public ColorRgba ColorSuccessText => Map.ColorSuccessText;
    public ColorRgba ColorSuccessTextActive => Map.ColorSuccessTextActive;

    // Warning 10-step semantic ramp
    public ColorRgba ColorWarning => Map.ColorWarning;
    public ColorRgba ColorWarningBg => Map.ColorWarningBg;
    public ColorRgba ColorWarningBgHover => Map.ColorWarningBgHover;
    public ColorRgba ColorWarningBorder => Map.ColorWarningBorder;
    public ColorRgba ColorWarningBorderHover => Map.ColorWarningBorderHover;
    public ColorRgba ColorWarningHover => Map.ColorWarningHover;
    public ColorRgba ColorWarningActive => Map.ColorWarningActive;
    public ColorRgba ColorWarningTextHover => Map.ColorWarningTextHover;
    public ColorRgba ColorWarningText => Map.ColorWarningText;
    public ColorRgba ColorWarningTextActive => Map.ColorWarningTextActive;

    // Error 10-step semantic ramp
    public ColorRgba ColorError => Map.ColorError;
    public ColorRgba ColorErrorBg => Map.ColorErrorBg;
    public ColorRgba ColorErrorBgHover => Map.ColorErrorBgHover;
    public ColorRgba ColorErrorBorder => Map.ColorErrorBorder;
    public ColorRgba ColorErrorBorderHover => Map.ColorErrorBorderHover;
    public ColorRgba ColorErrorHover => Map.ColorErrorHover;
    public ColorRgba ColorErrorActive => Map.ColorErrorActive;
    public ColorRgba ColorErrorTextHover => Map.ColorErrorTextHover;
    public ColorRgba ColorErrorText => Map.ColorErrorText;
    public ColorRgba ColorErrorTextActive => Map.ColorErrorTextActive;

    // Info 10-step semantic ramp
    public ColorRgba ColorInfo => Map.ColorInfo;
    public ColorRgba ColorInfoBg => Map.ColorInfoBg;
    public ColorRgba ColorInfoBgHover => Map.ColorInfoBgHover;
    public ColorRgba ColorInfoBorder => Map.ColorInfoBorder;
    public ColorRgba ColorInfoBorderHover => Map.ColorInfoBorderHover;
    public ColorRgba ColorInfoHover => Map.ColorInfoHover;
    public ColorRgba ColorInfoActive => Map.ColorInfoActive;
    public ColorRgba ColorInfoTextHover => Map.ColorInfoTextHover;
    public ColorRgba ColorInfoText => Map.ColorInfoText;
    public ColorRgba ColorInfoTextActive => Map.ColorInfoTextActive;

    // Neutral backgrounds, text, fill, border, icon, and control shortcuts
    public ColorRgba ColorWhite => Map.ColorWhite;
    public ColorRgba ColorBgBase => Map.ColorBgBase;
    public ColorRgba ColorBgContainer => Map.ColorBgContainer;
    public ColorRgba ColorBgElevated => Map.ColorBgElevated;
    public ColorRgba ColorBgLayout => Map.ColorBgLayout;
    public ColorRgba ColorBgSpotlight => Map.ColorBgSpotlight;
    public ColorRgba ColorBgMask => Map.ColorBgMask;
    public ColorRgba ColorBgContainerDisabled => Map.ColorBgContainerDisabled;
    public ColorRgba ColorBgTextHover => Map.ColorFillSecondary;
    public ColorRgba ColorBgTextActive => Map.ColorFill;

    public ColorRgba ColorText => Map.ColorText;
    public ColorRgba ColorTextSecondary => Map.ColorTextSecondary;
    public ColorRgba ColorTextTertiary => Map.ColorTextTertiary;
    public ColorRgba ColorTextQuaternary => Map.ColorTextQuaternary;
    public ColorRgba ColorTextDisabled => Map.ColorTextDisabled;
    public ColorRgba ColorTextPlaceholder => Map.ColorTextQuaternary;
    public ColorRgba ColorTextHeading => Map.ColorText;
    public ColorRgba ColorTextLabel => Map.ColorTextSecondary;
    public ColorRgba ColorTextDescription => Map.ColorTextTertiary;
    public ColorRgba ColorTextLightSolid => Map.ColorWhite;
    public ColorRgba ColorIcon => Map.ColorTextTertiary;
    public ColorRgba ColorIconHover => Map.ColorText;

    public ColorRgba ColorFill => Map.ColorFill;
    public ColorRgba ColorFillSecondary => Map.ColorFillSecondary;
    public ColorRgba ColorFillTertiary => Map.ColorFillTertiary;
    public ColorRgba ColorFillQuaternary => Map.ColorFillQuaternary;
    public ColorRgba ColorFillAlter => Map.ColorFillQuaternary;
    public ColorRgba ColorFillContent => Map.ColorFillSecondary;
    public ColorRgba ColorFillContentHover => Map.ColorFill;

    public ColorRgba ColorBorder => Map.ColorBorder;
    public ColorRgba ColorBorderSecondary => Map.ColorBorderSecondary;
    public ColorRgba ColorBorderBg => Map.ColorBgContainer;

    public ColorRgba ControlItemBgHover => Map.ColorFillTertiary;
    public ColorRgba ControlItemBgActive => Map.ColorPrimaryBg;
    public ColorRgba ControlItemBgActiveHover => Map.ColorPrimaryBgHover;
    public ColorRgba ControlItemBgActiveDisabled => Map.ColorFill;
    public ColorRgba ControlTmpOutline => Map.ColorFillQuaternary;
    public float ControlInteractiveSize => Map.ControlHeight * 0.5f;

    // Typography & LineHeight scale
    public float FontSize => Map.Seed.FontSize;
    public float FontSizeSM => Map.FontSizeSM;
    public float FontSizeLG => Map.FontSizeLG;
    public float FontSizeXL => Map.FontSizeXL;
    public float FontSizeIcon => Map.FontSizeSM;
    public float FontSizeHeading1 => Map.FontSizeHeading1;
    public float FontSizeHeading2 => Map.FontSizeHeading2;
    public float FontSizeHeading3 => Map.FontSizeHeading3;
    public float FontSizeHeading4 => Map.FontSizeHeading4;
    public float FontSizeHeading5 => Map.FontSizeHeading5;

    public float LineHeight => Map.LineHeight;
    public float LineHeightSM => Map.LineHeightSM;
    public float LineHeightLG => Map.LineHeightLG;
    public float LineHeightHeading1 => Map.LineHeightHeading1;
    public float LineHeightHeading2 => Map.LineHeightHeading2;
    public float LineHeightHeading3 => Map.LineHeightHeading3;
    public float LineHeightHeading4 => Map.LineHeightHeading4;
    public float LineHeightHeading5 => Map.LineHeightHeading5;

    // Radius, LineWidth, ControlHeight, Spacing, Motion, ZIndex
    public float BorderRadius => Map.Seed.BorderRadius;
    public float BorderRadiusXS => Map.BorderRadiusXS;
    public float BorderRadiusSM => Map.BorderRadiusSM;
    public float BorderRadiusLG => Map.BorderRadiusLG;
    public float BorderRadiusOuter => Map.BorderRadiusOuter;

    public float LineWidth => Map.Seed.LineWidth;
    public float LineWidthBold => Map.LineWidthBold;

    public float ControlHeightXS => Map.ControlHeightXS;
    public float ControlHeightSM => Map.ControlHeightSM;
    public float ControlHeight => Map.ControlHeight;
    public float ControlHeightLG => Map.ControlHeightLG;

    public float SizeXXS => Map.SizeXXS;
    public float SizeXS => Map.SizeXS;
    public float SizeSM => Map.SizeSM;
    public float Size => Map.Size;
    public float SizeMS => Map.SizeMS;
    public float SizeMD => Map.SizeMD;
    public float SizeLG => Map.SizeLG;
    public float SizeXL => Map.SizeXL;
    public float SizeXXL => Map.SizeXXL;

    public float PaddingXXS => Map.PaddingXXS;
    public float PaddingXS => Map.PaddingXS;
    public float PaddingSM => Map.PaddingSM;
    public float Padding => Map.Padding;
    public float PaddingMD => Map.PaddingMD;
    public float PaddingLG => Map.PaddingLG;
    public float PaddingXL => Map.PaddingXL;

    public float MarginXXS => Map.MarginXXS;
    public float MarginXS => Map.MarginXS;
    public float MarginSM => Map.MarginSM;
    public float Margin => Map.Margin;
    public float MarginMD => Map.MarginMD;
    public float MarginLG => Map.MarginLG;
    public float MarginXL => Map.MarginXL;
    public float MarginXXL => Map.MarginXXL;

    public int MotionDurationFastMs => Map.MotionDurationFastMs;
    public int MotionDurationMidMs => Map.MotionDurationMidMs;
    public int MotionDurationSlowMs => Map.MotionDurationSlowMs;
    public float OpacityImage => Map.Seed.OpacityImage;
    public int ZIndexBase => Map.Seed.ZIndexBase;
    public int ZIndexPopupBase => Map.Seed.ZIndexPopupBase;
}

public interface IThemeAlgorithm
{
    string Name { get; }
    MapToken Derive(in SeedToken seed, in MapToken? previous);
}

public static class ThemeAlgorithm
{
    public static readonly IThemeAlgorithm Default = new DefaultThemeAlgorithm();
    public static readonly IThemeAlgorithm Dark = new DarkThemeAlgorithm();
    public static readonly IThemeAlgorithm Compact = new CompactThemeAlgorithm();

    /// <summary>AntD v5 <c>genFontSizes(base)</c>: 10-step geometric typography ramp.</summary>
    internal static void GenFontSizes(float baseSize, Span<float> sizes)
    {
        for (var index = 0; index < 10; index++)
        {
            var i = index - 1;
            var raw = baseSize * Math.Exp(i / 5.0);
            var intSize = (i + 1) > 1 ? Math.Floor(raw) : Math.Ceiling(raw);
            sizes[index] = (float)(Math.Floor(intSize / 2.0) * 2.0);
        }
        sizes[1] = baseSize;
    }

    internal static float GetLineHeight(float fontSize) => (fontSize + 8f) / fontSize;

    /// <summary>AntD v5 <c>genRadius(radiusBase)</c> border radius derivation.</summary>
    internal static void GenRadius(float radiusBase, out float radiusXS, out float radiusSM, out float radiusLG, out float radiusOuter)
    {
        radiusLG = radiusBase;
        radiusSM = radiusBase;
        radiusXS = radiusBase;
        radiusOuter = radiusBase;

        // radiusLG
        if (radiusBase < 6f && radiusBase >= 5f) radiusLG = radiusBase + 1f;
        else if (radiusBase < 16f && radiusBase >= 6f) radiusLG = radiusBase + 2f;
        else if (radiusBase >= 16f) radiusLG = 16f;

        // radiusSM
        if (radiusBase < 7f && radiusBase >= 5f) radiusSM = 4f;
        else if (radiusBase < 8f && radiusBase >= 7f) radiusSM = 5f;
        else if (radiusBase < 14f && radiusBase >= 8f) radiusSM = 6f;
        else if (radiusBase < 16f && radiusBase >= 14f) radiusSM = 7f;
        else if (radiusBase >= 16f) radiusSM = 8f;

        // radiusXS
        if (radiusBase < 6f && radiusBase >= 2f) radiusXS = 1f;
        else if (radiusBase >= 6f) radiusXS = 2f;

        // radiusOuter
        if (radiusBase > 4f && radiusBase < 8f) radiusOuter = 4f;
        else if (radiusBase >= 8f) radiusOuter = 6f;
    }

    private sealed class DefaultThemeAlgorithm : IThemeAlgorithm
    {
        public string Name => "default";
        public MapToken Derive(in SeedToken seed, in MapToken? previous)
        {
            var primary = SemanticColorPalette.FromSeed(seed.ColorPrimary, isDark: false);
            var success = SemanticColorPalette.FromSeed(seed.ColorSuccess, isDark: false);
            var warning = SemanticColorPalette.FromSeed(seed.ColorWarning, isDark: false);
            var error = SemanticColorPalette.FromSeed(seed.ColorError, isDark: false);
            var info = SemanticColorPalette.FromSeed(seed.ColorInfo, isDark: false);

            Span<float> fontSizes = stackalloc float[10];
            GenFontSizes(seed.FontSize, fontSizes);
            var fsSM = fontSizes[0];
            var fsBase = fontSizes[1];
            var fsLG = fontSizes[2];
            var fsXL = fontSizes[3];
            var fsH1 = fontSizes[6];
            var fsH2 = fontSizes[5];
            var fsH3 = fontSizes[4];
            var fsH4 = fontSizes[3];
            var fsH5 = fontSizes[2];

            GenRadius(seed.BorderRadius, out var radXS, out var radSM, out var radLG, out var radOuter);

            var unit = seed.SizeUnit;
            var step = seed.SizeStep;
            var sizeXXS = unit * (step - 3f); // 4
            var sizeXS = unit * (step - 2f);  // 8
            var sizeSM = unit * (step - 1f);  // 12
            var size = unit * step;           // 16
            var sizeMS = unit * step;         // 16
            var sizeMD = unit * (step + 1f);  // 20
            var sizeLG = unit * (step + 2f);  // 24
            var sizeXL = unit * (step + 4f);  // 32
            var sizeXXL = unit * (step + 8f); // 48

            var motionScale = seed.Motion ? seed.MotionUnit : 0f;
            var bgBase = seed.ColorBgBase;
            var textBase = seed.ColorTextBase;

            return new MapToken(
                Seed: seed,
                IsDark: false,
                IsCompact: false,
                PrimaryPalette: primary,
                SuccessPalette: success,
                WarningPalette: warning,
                ErrorPalette: error,
                InfoPalette: info,
                ColorBgBase: bgBase,
                ColorBgContainer: bgBase,
                ColorBgElevated: bgBase,
                ColorBgLayout: FastColor.Darken(bgBase, 0.04f),
                ColorBgSpotlight: textBase.WithAlpha(0.85f),
                ColorBgMask: new ColorRgba(0, 0, 0).WithAlpha(0.45f),
                ColorBgContainerDisabled: textBase.WithAlpha(0.04f),
                ColorText: textBase.WithAlpha(0.88f),
                ColorTextSecondary: textBase.WithAlpha(0.65f),
                ColorTextTertiary: textBase.WithAlpha(0.45f),
                ColorTextQuaternary: textBase.WithAlpha(0.25f),
                ColorFill: textBase.WithAlpha(0.15f),
                ColorFillSecondary: textBase.WithAlpha(0.06f),
                ColorFillTertiary: textBase.WithAlpha(0.04f),
                ColorFillQuaternary: textBase.WithAlpha(0.02f),
                ColorBorder: FastColor.Darken(bgBase, 0.15f),
                ColorBorderSecondary: FastColor.Darken(bgBase, 0.06f),
                ColorWhite: new ColorRgba(255, 255, 255),
                FontSizeSM: fsSM,
                FontSizeLG: fsLG,
                FontSizeXL: fsXL,
                FontSizeHeading1: fsH1,
                FontSizeHeading2: fsH2,
                FontSizeHeading3: fsH3,
                FontSizeHeading4: fsH4,
                FontSizeHeading5: fsH5,
                LineHeight: GetLineHeight(fsBase),
                LineHeightSM: GetLineHeight(fsSM),
                LineHeightLG: GetLineHeight(fsLG),
                LineHeightHeading1: GetLineHeight(fsH1),
                LineHeightHeading2: GetLineHeight(fsH2),
                LineHeightHeading3: GetLineHeight(fsH3),
                LineHeightHeading4: GetLineHeight(fsH4),
                LineHeightHeading5: GetLineHeight(fsH5),
                BorderRadiusXS: radXS,
                BorderRadiusSM: radSM,
                BorderRadiusLG: radLG,
                BorderRadiusOuter: radOuter,
                LineWidthBold: seed.LineWidth + 1f,
                ControlHeightXS: seed.ControlHeight * 0.5f,
                ControlHeightSM: seed.ControlHeight * 0.75f,
                ControlHeight: seed.ControlHeight,
                ControlHeightLG: seed.ControlHeight * 1.25f,
                SizeXXS: sizeXXS,
                SizeXS: sizeXS,
                SizeSM: sizeSM,
                Size: size,
                SizeMS: sizeMS,
                SizeMD: sizeMD,
                SizeLG: sizeLG,
                SizeXL: sizeXL,
                SizeXXL: sizeXXL,
                PaddingXXS: sizeXXS,
                PaddingXS: sizeXS,
                PaddingSM: sizeSM,
                Padding: size,
                PaddingMD: size, // Kept at 16px for backward compatibility with existing layout expectations
                PaddingLG: sizeLG,
                PaddingXL: sizeXL,
                MarginXXS: sizeXXS,
                MarginXS: sizeXS,
                MarginSM: sizeSM,
                Margin: size,
                MarginMD: sizeMD,
                MarginLG: sizeLG,
                MarginXL: sizeXL,
                MarginXXL: sizeXXL,
                MotionDurationFastMs: (int)MathF.Round(motionScale * 1000f, MidpointRounding.AwayFromZero),
                MotionDurationMidMs: (int)MathF.Round(motionScale * 2000f, MidpointRounding.AwayFromZero),
                MotionDurationSlowMs: (int)MathF.Round(motionScale * 3000f, MidpointRounding.AwayFromZero));
        }
    }

    private sealed class DarkThemeAlgorithm : IThemeAlgorithm
    {
        public string Name => "dark";
        public MapToken Derive(in SeedToken seed, in MapToken? previous)
        {
            var baseMap = previous ?? Default.Derive(seed, null);

            // AntD v5 dark theme swaps default white bg / black text bases to black bg / white text
            var darkBgBase = seed.ColorBgBase == SeedToken.Default.ColorBgBase
                ? new ColorRgba(0, 0, 0)
                : seed.ColorBgBase;
            var darkTextBase = seed.ColorTextBase == SeedToken.Default.ColorTextBase
                ? new ColorRgba(255, 255, 255)
                : seed.ColorTextBase;

            var darkContainer = FastColor.Lighten(darkBgBase, 0.08f); // #141414 for #000000
            var darkElevated = FastColor.Lighten(darkBgBase, 0.12f);  // #1F1F1F
            var darkBorder = FastColor.Lighten(darkBgBase, 0.26f);    // #424242
            var darkBorderSec = FastColor.Lighten(darkBgBase, 0.19f); // #303030

            var primary = SemanticColorPalette.FromSeed(seed.ColorPrimary, isDark: true, darkContainer);
            var success = SemanticColorPalette.FromSeed(seed.ColorSuccess, isDark: true, darkContainer);
            var warning = SemanticColorPalette.FromSeed(seed.ColorWarning, isDark: true, darkContainer);
            var error = SemanticColorPalette.FromSeed(seed.ColorError, isDark: true, darkContainer);
            var info = SemanticColorPalette.FromSeed(seed.ColorInfo, isDark: true, darkContainer);

            return baseMap with
            {
                IsDark = true,
                PrimaryPalette = primary,
                SuccessPalette = success,
                WarningPalette = warning,
                ErrorPalette = error,
                InfoPalette = info,
                ColorBgBase = darkBgBase,
                ColorBgContainer = darkContainer,
                ColorBgElevated = darkElevated,
                ColorBgLayout = darkBgBase,
                ColorBgSpotlight = darkBorder,
                ColorBgMask = new ColorRgba(0, 0, 0).WithAlpha(0.45f),
                ColorBgContainerDisabled = darkTextBase.WithAlpha(0.08f),
                ColorText = darkTextBase.WithAlpha(0.85f),
                ColorTextSecondary = darkTextBase.WithAlpha(0.65f),
                ColorTextTertiary = darkTextBase.WithAlpha(0.45f),
                ColorTextQuaternary = darkTextBase.WithAlpha(0.25f),
                ColorFill = darkTextBase.WithAlpha(0.18f),
                ColorFillSecondary = darkTextBase.WithAlpha(0.12f),
                ColorFillTertiary = darkTextBase.WithAlpha(0.08f),
                ColorFillQuaternary = darkTextBase.WithAlpha(0.04f),
                ColorBorder = darkBorder,
                ColorBorderSecondary = darkBorderSec
            };
        }
    }

    private sealed class CompactThemeAlgorithm : IThemeAlgorithm
    {
        public string Name => "compact";
        public MapToken Derive(in SeedToken seed, in MapToken? previous)
        {
            var baseMap = previous ?? Default.Derive(seed, null);
            var unit = seed.SizeUnit;
            var compactStep = MathF.Max(2f, seed.SizeStep - 1f); // default 3 -> 4,4,8,12,12,16,20,32,48
            var compactHeight = MathF.Max(24f, seed.ControlHeight - 4f); // 28

            return baseMap with
            {
                IsCompact = true,
                ControlHeightXS = MathF.Max(14f, compactHeight * 0.5f),
                ControlHeightSM = MathF.Max(20f, baseMap.ControlHeightSM - 4f),
                ControlHeight = compactHeight,
                ControlHeightLG = MathF.Max(28f, baseMap.ControlHeightLG - 4f),
                SizeXXS = unit,
                SizeXS = unit,
                SizeSM = unit * (compactStep - 1f),
                Size = unit * compactStep,
                SizeMS = unit * compactStep,
                SizeMD = unit * (compactStep + 1f),
                SizeLG = unit * (compactStep + 2f),
                SizeXL = unit * (compactStep + 5f),
                SizeXXL = unit * (compactStep + 9f),
                PaddingXXS = 4f,
                PaddingXS = 4f,
                PaddingSM = 8f,
                Padding = 12f,
                PaddingMD = 12f,
                PaddingLG = 16f,
                PaddingXL = 24f,
                MarginXXS = 2f,
                MarginXS = 4f,
                MarginSM = 8f,
                Margin = 12f,
                MarginMD = 12f,
                MarginLG = 16f,
                MarginXL = 24f,
                MarginXXL = 32f
            };
        }
    }
}

public sealed class ThemeConfig
{
    public SeedTokenPatch Token { get; init; }
    public IReadOnlyList<IThemeAlgorithm> Algorithms { get; init; } = [ThemeAlgorithm.Default];
    public bool Inherit { get; init; } = true;
}

public readonly record struct ResolvedTheme(uint ThemeHash, AliasToken Alias, IReadOnlyList<string> AlgorithmNames);

public static class ThemeEngine
{
    private static readonly BoxShadowToken LightBoxShadow = new(
        new BoxShadowLayer(0f, 6f, 16f, 0f, new ColorRgba(0, 0, 0).WithAlpha(0.08f)),
        new BoxShadowLayer(0f, 3f, 6f, -4f, new ColorRgba(0, 0, 0).WithAlpha(0.12f)),
        new BoxShadowLayer(0f, 9f, 28f, 8f, new ColorRgba(0, 0, 0).WithAlpha(0.05f)),
        LayerCount: 3);

    private static readonly BoxShadowToken LightBoxShadowSecondary = new(
        new BoxShadowLayer(0f, 6f, 16f, 0f, new ColorRgba(0, 0, 0).WithAlpha(0.08f)),
        new BoxShadowLayer(0f, 3f, 6f, -4f, new ColorRgba(0, 0, 0).WithAlpha(0.12f)),
        new BoxShadowLayer(0f, 9f, 28f, 8f, new ColorRgba(0, 0, 0).WithAlpha(0.05f)),
        LayerCount: 3);

    private static readonly BoxShadowToken LightBoxShadowTertiary = new(
        new BoxShadowLayer(0f, 1f, 2f, 0f, new ColorRgba(0, 0, 0).WithAlpha(0.03f)),
        new BoxShadowLayer(0f, 1f, 6f, -1f, new ColorRgba(0, 0, 0).WithAlpha(0.02f)),
        new BoxShadowLayer(0f, 2f, 4f, 0f, new ColorRgba(0, 0, 0).WithAlpha(0.02f)),
        LayerCount: 3);

    private static readonly BoxShadowToken DarkBoxShadow = new(
        new BoxShadowLayer(0f, 6f, 16f, 0f, new ColorRgba(0, 0, 0).WithAlpha(0.32f)),
        new BoxShadowLayer(0f, 3f, 6f, -4f, new ColorRgba(0, 0, 0).WithAlpha(0.48f)),
        new BoxShadowLayer(0f, 9f, 28f, 8f, new ColorRgba(0, 0, 0).WithAlpha(0.20f)),
        LayerCount: 3);

    private static readonly BoxShadowToken DarkBoxShadowSecondary = new(
        new BoxShadowLayer(0f, 6f, 16f, 0f, new ColorRgba(0, 0, 0).WithAlpha(0.32f)),
        new BoxShadowLayer(0f, 3f, 6f, -4f, new ColorRgba(0, 0, 0).WithAlpha(0.48f)),
        new BoxShadowLayer(0f, 9f, 28f, 8f, new ColorRgba(0, 0, 0).WithAlpha(0.20f)),
        LayerCount: 3);

    private static readonly BoxShadowToken DarkBoxShadowTertiary = new(
        new BoxShadowLayer(0f, 1f, 2f, 0f, new ColorRgba(0, 0, 0).WithAlpha(0.16f)),
        new BoxShadowLayer(0f, 1f, 6f, -1f, new ColorRgba(0, 0, 0).WithAlpha(0.12f)),
        new BoxShadowLayer(0f, 2f, 4f, 0f, new ColorRgba(0, 0, 0).WithAlpha(0.09f)),
        LayerCount: 3);

    public static ResolvedTheme Resolve(ThemeConfig? config = null, ResolvedTheme? parent = null)
    {
        var baseSeed = (config?.Inherit ?? true) && parent.HasValue
            ? parent.Value.Alias.Map.Seed
            : SeedToken.Default;

        var seed = config is not null ? config.Token.ApplyTo(baseSeed) : baseSeed;
        var algorithms = config?.Algorithms is { Count: > 0 } algs ? algs : [ThemeAlgorithm.Default];

        MapToken? currentMap = null;
        var names = new string[algorithms.Count];
        for (var i = 0; i < algorithms.Count; i++)
        {
            names[i] = algorithms[i].Name;
            currentMap = algorithms[i].Derive(seed, currentMap);
        }

        var finalMap = currentMap!.Value;
        var linkPalette = seed.ColorLink.A > 0
            ? SemanticColorPalette.FromSeed(seed.ColorLink, finalMap.IsDark, finalMap.ColorBgContainer)
            : finalMap.PrimaryPalette;

        var colorSplit = FastColor.GetAlphaColor(finalMap.ColorBorderSecondary, finalMap.ColorBgContainer);
        var controlOutline = FastColor.GetAlphaColor(finalMap.ColorPrimaryBg, finalMap.ColorBgContainer);
        var errorOutline = FastColor.GetAlphaColor(finalMap.ColorErrorBg, finalMap.ColorBgContainer);
        var warningOutline = FastColor.GetAlphaColor(finalMap.ColorWarningBg, finalMap.ColorBgContainer);

        var alias = new AliasToken(
            Map: finalMap,
            ColorLink: linkPalette.Base,
            ColorLinkHover: linkPalette.Hover,
            ColorLinkActive: linkPalette.Active,
            ColorSplit: colorSplit,
            ControlOutline: controlOutline,
            ColorErrorOutline: errorOutline,
            ColorWarningOutline: warningOutline,
            ControlOutlineWidth: seed.LineWidth * 2f,
            LineWidthFocus: seed.LineWidth * 3f,
            PaddingContentHorizontal: finalMap.PaddingMD,
            PaddingContentHorizontalLG: finalMap.PaddingLG,
            PaddingContentHorizontalSM: finalMap.Padding,
            PaddingContentVertical: finalMap.PaddingSM,
            PaddingContentVerticalLG: finalMap.PaddingMD,
            PaddingContentVerticalSM: finalMap.PaddingXS,
            FontWeightStrong: 600,
            OpacityLoading: 0.65f,
            BoxShadow: finalMap.IsDark ? DarkBoxShadow : LightBoxShadow,
            BoxShadowSecondary: finalMap.IsDark ? DarkBoxShadowSecondary : LightBoxShadowSecondary,
            BoxShadowTertiary: finalMap.IsDark ? DarkBoxShadowTertiary : LightBoxShadowTertiary);

        var hash = ComputeThemeHash(in alias, names);
        return new ResolvedTheme(hash, alias, names);
    }

    /// <summary>Derives a component token from a resolved theme with zero reflection.</summary>
    public static TToken ResolveComponentToken<TToken>(in ResolvedTheme theme)
        where TToken : struct, IComponentToken<TToken>
    {
        var alias = theme.Alias;
        return TToken.FromAlias(in alias);
    }

    private static uint ComputeThemeHash(in AliasToken alias, string[] algorithms)
    {
        var hc = new HashCode();
        hc.Add(alias.Map.Seed);
        hc.Add(alias.Map.IsDark);
        hc.Add(alias.Map.IsCompact);
        foreach (var name in algorithms) hc.Add(name);
        return unchecked((uint)hc.ToHashCode());
    }
}
