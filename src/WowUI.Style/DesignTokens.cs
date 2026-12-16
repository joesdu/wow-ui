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
        => new(R, G, B, (byte)Math.Clamp(MathF.Round(alpha * 255f), 0, 255));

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
/// Zero-allocation color derivation math inspired by @ant-design/fast-color and @ant-design/colors.
/// </summary>
public static class FastColor
{
    public static ColorRgba Mix(ColorRgba a, ColorRgba b, float ratio)
    {
        var t = Math.Clamp(ratio, 0f, 1f);
        var inv = 1f - t;
        return new(
            (byte)MathF.Round(a.R * inv + b.R * t),
            (byte)MathF.Round(a.G * inv + b.G * t),
            (byte)MathF.Round(a.B * inv + b.B * t),
            (byte)MathF.Round(a.A * inv + b.A * t));
    }

    public static ColorRgba Lighten(ColorRgba c, float amount) => Mix(c, new(255, 255, 255, c.A), amount);
    public static ColorRgba Darken(ColorRgba c, float amount) => Mix(c, new(0, 0, 0, c.A), amount);

    /// <summary>Generates a 10-step palette (index 0..9, where index 5 is the base color) for light or dark themes.</summary>
    public static ColorRgba[] GeneratePalette(ColorRgba baseColor, bool isDark)
    {
        var palette = new ColorRgba[10];
        var bg = isDark ? new ColorRgba(20, 20, 20) : new ColorRgba(255, 255, 255);
        for (var i = 0; i < 5; i++)
        {
            var mixRatio = 0.85f - i * 0.16f;
            palette[i] = Mix(baseColor, bg, mixRatio);
        }
        palette[5] = baseColor;
        for (var i = 6; i < 10; i++)
        {
            var step = (i - 5) * 0.14f;
            palette[i] = isDark ? Lighten(baseColor, step) : Darken(baseColor, step);
        }
        return palette;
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

/// <summary>Tier 1: Atomic design DNA (AntD SeedToken equivalent).</summary>
[DesignToken]
public readonly record struct SeedToken(
    ColorRgba ColorPrimary,
    ColorRgba ColorSuccess,
    ColorRgba ColorWarning,
    ColorRgba ColorError,
    ColorRgba ColorBgBase,
    ColorRgba ColorTextBase,
    float FontSize,
    float BorderRadius,
    float ControlHeight,
    float MotionUnit,
    bool Motion,
    bool Wireframe)
{
    public static readonly SeedToken Default = new(
        ColorPrimary: ColorRgba.FromHex("#1677FF"),
        ColorSuccess: ColorRgba.FromHex("#52C41A"),
        ColorWarning: ColorRgba.FromHex("#FAAD14"),
        ColorError: ColorRgba.FromHex("#FF4D4F"),
        ColorBgBase: ColorRgba.FromHex("#FFFFFF"),
        ColorTextBase: ColorRgba.FromHex("#000000"),
        FontSize: 14f,
        BorderRadius: 6f,
        ControlHeight: 32f,
        MotionUnit: 0.1f,
        Motion: true,
        Wireframe: false);
}

/// <summary>Zero-reflection partial SeedToken override for ConfigProvider.</summary>
public struct SeedTokenPatch
{
    public Optional<ColorRgba> ColorPrimary;
    public Optional<ColorRgba> ColorSuccess;
    public Optional<ColorRgba> ColorWarning;
    public Optional<ColorRgba> ColorError;
    public Optional<ColorRgba> ColorBgBase;
    public Optional<ColorRgba> ColorTextBase;
    public Optional<float> FontSize;
    public Optional<float> BorderRadius;
    public Optional<float> ControlHeight;
    public Optional<float> MotionUnit;
    public Optional<bool> Motion;
    public Optional<bool> Wireframe;

    public SeedToken ApplyTo(in SeedToken baseToken) => new(
        ColorPrimary.OrElse(baseToken.ColorPrimary),
        ColorSuccess.OrElse(baseToken.ColorSuccess),
        ColorWarning.OrElse(baseToken.ColorWarning),
        ColorError.OrElse(baseToken.ColorError),
        ColorBgBase.OrElse(baseToken.ColorBgBase),
        ColorTextBase.OrElse(baseToken.ColorTextBase),
        FontSize.OrElse(baseToken.FontSize),
        BorderRadius.OrElse(baseToken.BorderRadius),
        ControlHeight.OrElse(baseToken.ControlHeight),
        MotionUnit.OrElse(baseToken.MotionUnit),
        Motion.OrElse(baseToken.Motion),
        Wireframe.OrElse(baseToken.Wireframe));
}

/// <summary>Tier 2: Algorithm-derived map tokens (AntD MapToken equivalent).</summary>
public readonly record struct MapToken(
    SeedToken Seed,
    bool IsDark,
    bool IsCompact,
    ColorRgba ColorPrimaryBg,
    ColorRgba ColorPrimaryHover,
    ColorRgba ColorPrimaryActive,
    ColorRgba ColorBgContainer,
    ColorRgba ColorBgElevated,
    ColorRgba ColorBgLayout,
    ColorRgba ColorBgContainerDisabled,
    ColorRgba ColorText,
    ColorRgba ColorTextSecondary,
    ColorRgba ColorTextDisabled,
    ColorRgba ColorBorder,
    ColorRgba ColorBorderSecondary,
    float FontSizeSM,
    float FontSizeLG,
    float BorderRadiusSM,
    float BorderRadiusLG,
    float ControlHeightSM,
    float ControlHeightLG,
    float PaddingXS,
    float PaddingSM,
    float PaddingMD,
    float PaddingLG,
    float MarginXXS,
    float MarginSM,
    float MarginMD,
    int MotionDurationFastMs,
    int MotionDurationMidMs,
    int MotionDurationSlowMs);

/// <summary>Tier 3: Semantic shortcut tokens consumed by components (AntD AliasToken equivalent).</summary>
public readonly record struct AliasToken(
    MapToken Map,
    ColorRgba ColorLink,
    ColorRgba ColorLinkHover,
    ColorRgba ControlOutline,
    float PaddingContentHorizontal,
    float PaddingContentVertical,
    int FontWeightStrong)
{
    public ColorRgba ColorPrimary => Map.Seed.ColorPrimary;
    public ColorRgba ColorPrimaryBg => Map.ColorPrimaryBg;
    public ColorRgba ColorPrimaryHover => Map.ColorPrimaryHover;
    public ColorRgba ColorPrimaryActive => Map.ColorPrimaryActive;
    public ColorRgba ColorBgContainer => Map.ColorBgContainer;
    public ColorRgba ColorBgElevated => Map.ColorBgElevated;
    public ColorRgba ColorBgLayout => Map.ColorBgLayout;
    public ColorRgba ColorBgContainerDisabled => Map.ColorBgContainerDisabled;
    public ColorRgba ColorText => Map.ColorText;
    public ColorRgba ColorTextSecondary => Map.ColorTextSecondary;
    public ColorRgba ColorTextDisabled => Map.ColorTextDisabled;
    public ColorRgba ColorBorder => Map.ColorBorder;
    public ColorRgba ColorBorderSecondary => Map.ColorBorderSecondary;
    public float FontSize => Map.Seed.FontSize;
    public float FontSizeLG => Map.FontSizeLG;
    public float BorderRadius => Map.Seed.BorderRadius;
    public float BorderRadiusLG => Map.BorderRadiusLG;
    public float ControlHeight => Map.Seed.ControlHeight;
    public float PaddingSM => Map.PaddingSM;
    public float PaddingMD => Map.PaddingMD;
    public float MarginXXS => Map.MarginXXS;
    public float MarginSM => Map.MarginSM;
    public int MotionDurationFastMs => Map.MotionDurationFastMs;
    public int MotionDurationMidMs => Map.MotionDurationMidMs;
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

    private sealed class DefaultThemeAlgorithm : IThemeAlgorithm
    {
        public string Name => "default";
        public MapToken Derive(in SeedToken seed, in MapToken? previous)
        {
            var primary = FastColor.GeneratePalette(seed.ColorPrimary, isDark: false);
            var motionScale = seed.Motion ? seed.MotionUnit : 0f;
            return new MapToken(
                Seed: seed,
                IsDark: false,
                IsCompact: false,
                ColorPrimaryBg: primary[0],
                ColorPrimaryHover: primary[4],
                ColorPrimaryActive: primary[6],
                ColorBgContainer: seed.ColorBgBase,
                ColorBgElevated: seed.ColorBgBase,
                ColorBgLayout: ColorRgba.FromHex("#F5F5F5"),
                ColorBgContainerDisabled: seed.ColorTextBase.WithAlpha(0.04f),
                ColorText: seed.ColorTextBase.WithAlpha(0.88f),
                ColorTextSecondary: seed.ColorTextBase.WithAlpha(0.65f),
                ColorTextDisabled: seed.ColorTextBase.WithAlpha(0.25f),
                ColorBorder: ColorRgba.FromHex("#D9D9D9"),
                ColorBorderSecondary: ColorRgba.FromHex("#F0F0F0"),
                FontSizeSM: MathF.Max(12f, seed.FontSize - 2f),
                FontSizeLG: seed.FontSize + 2f,
                BorderRadiusSM: MathF.Max(2f, seed.BorderRadius - 2f),
                BorderRadiusLG: seed.BorderRadius + 2f,
                ControlHeightSM: seed.ControlHeight - 8f,
                ControlHeightLG: seed.ControlHeight + 8f,
                PaddingXS: 8f,
                PaddingSM: 12f,
                PaddingMD: 16f,
                PaddingLG: 24f,
                MarginXXS: 4f,
                MarginSM: 12f,
                MarginMD: 16f,
                MotionDurationFastMs: (int)MathF.Round(motionScale * 1000f),
                MotionDurationMidMs: (int)MathF.Round(motionScale * 2000f),
                MotionDurationSlowMs: (int)MathF.Round(motionScale * 3000f));
        }
    }

    private sealed class DarkThemeAlgorithm : IThemeAlgorithm
    {
        public string Name => "dark";
        public MapToken Derive(in SeedToken seed, in MapToken? previous)
        {
            var baseMap = previous ?? Default.Derive(seed, null);
            var primary = FastColor.GeneratePalette(seed.ColorPrimary, isDark: true);
            var darkBg = ColorRgba.FromHex("#141414");
            var white = new ColorRgba(255, 255, 255);
            return baseMap with
            {
                IsDark = true,
                ColorPrimaryBg = primary[0],
                ColorPrimaryHover = primary[4],
                ColorPrimaryActive = primary[6],
                ColorBgContainer = darkBg,
                ColorBgElevated = ColorRgba.FromHex("#1F1F1F"),
                ColorBgLayout = ColorRgba.FromHex("#000000"),
                ColorBgContainerDisabled = white.WithAlpha(0.08f),
                ColorText = white.WithAlpha(0.85f),
                ColorTextSecondary = white.WithAlpha(0.65f),
                ColorTextDisabled = white.WithAlpha(0.25f),
                ColorBorder = ColorRgba.FromHex("#424242"),
                ColorBorderSecondary = ColorRgba.FromHex("#303030")
            };
        }
    }

    private sealed class CompactThemeAlgorithm : IThemeAlgorithm
    {
        public string Name => "compact";
        public MapToken Derive(in SeedToken seed, in MapToken? previous)
        {
            var baseMap = previous ?? Default.Derive(seed, null);
            return baseMap with
            {
                IsCompact = true,
                ControlHeightSM = MathF.Max(20f, baseMap.ControlHeightSM - 4f),
                ControlHeightLG = MathF.Max(28f, baseMap.ControlHeightLG - 4f),
                PaddingXS = 4f,
                PaddingSM = 8f,
                PaddingMD = 12f,
                PaddingLG = 16f,
                MarginXXS = 2f,
                MarginSM = 8f,
                MarginMD = 12f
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
        var alias = new AliasToken(
            Map: finalMap,
            ColorLink: seed.ColorPrimary,
            ColorLinkHover: finalMap.ColorPrimaryHover,
            ControlOutline: seed.ColorPrimary.WithAlpha(0.15f),
            PaddingContentHorizontal: finalMap.PaddingMD,
            PaddingContentVertical: finalMap.PaddingSM,
            FontWeightStrong: 600);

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
