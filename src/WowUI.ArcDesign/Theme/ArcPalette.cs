using System.Collections.Frozen;
using WowUI.Style;

namespace WowUI.ArcDesign;

/// <summary>The eight curated accent presets from Arc Design (<c>TKCode.Arc</c>).</summary>
public enum ArcAccentPreset : byte
{
    Neutral = 0,
    Violet = 1,
    Blue = 2,
    Green = 3,
    Amber = 4,
    Orange = 5,
    Coral = 6,
    Rose = 7
}

/// <summary>Resolved accent, selection-control, and chart series colors for one appearance.</summary>
public readonly record struct ArcAccentColors(
    ColorRgba Accent,
    ColorRgba AccentStrong,
    ColorRgba AccentSubtle,
    ColorRgba AccentForeground,
    ColorRgba ControlOn,
    ColorRgba ControlThumbOn,
    ColorRgba ControlGlyph,
    ColorRgba ControlFill,
    ColorRgba Series1,
    ColorRgba Series2,
    ColorRgba Series3,
    ColorRgba Series4,
    string PresetName);

/// <summary>Accent-independent Arc semantic neutral colors for Light or Dark appearance.</summary>
public readonly record struct ArcNeutralColors(
    ColorRgba Background,
    ColorRgba Surface,
    ColorRgba SurfaceRaised,
    ColorRgba SurfaceMuted,
    ColorRgba Foreground,
    ColorRgba TextSecondary,
    ColorRgba TextMuted,
    ColorRgba Border,
    ColorRgba BorderSubtle,
    ColorRgba BorderStrong,
    ColorRgba ControlTrack,
    ColorRgba ControlTrackHover,
    ColorRgba ControlThumb,
    ColorRgba Success,
    ColorRgba Warning,
    ColorRgba Danger,
    ColorRgba Info,
    ColorRgba Scrim)
{
    /// <summary>Arc Light appearance semantic neutrals.</summary>
    public static readonly ArcNeutralColors Light = new(
        Background: ColorRgba.FromHex("#FFFFFF"),
        Surface: ColorRgba.FromHex("#FFFFFF"),
        SurfaceRaised: ColorRgba.FromHex("#FFFFFF"),
        SurfaceMuted: ColorRgba.FromHex("#F8F8F8"),
        Foreground: ColorRgba.FromHex("#0B0B0B"),
        TextSecondary: ColorRgba.FromHex("#585858"),
        TextMuted: ColorRgba.FromHex("#7D7D7D"),
        Border: ColorRgba.FromHex("#E9E9E9"),
        BorderSubtle: ColorRgba.FromHex("#F3F3F3"),
        BorderStrong: ColorRgba.FromHex("#C4C4C4"),
        ControlTrack: ColorRgba.FromHex("#DCDCDC"),
        ControlTrackHover: ColorRgba.FromHex("#D1D1D1"),
        ControlThumb: ColorRgba.FromHex("#FFFFFF"),
        Success: ColorRgba.FromHex("#007824"),
        Warning: ColorRgba.FromHex("#AA6B00"),
        Danger: ColorRgba.FromHex("#CD1526"),
        Info: ColorRgba.FromHex("#0562EF"),
        Scrim: new ColorRgba(0, 0, 0, 0x52));

    /// <summary>Arc Dark appearance semantic neutrals.</summary>
    public static readonly ArcNeutralColors Dark = new(
        Background: ColorRgba.FromHex("#141414"),
        Surface: ColorRgba.FromHex("#191919"),
        SurfaceRaised: ColorRgba.FromHex("#1F1F1F"),
        SurfaceMuted: ColorRgba.FromHex("#242424"),
        Foreground: ColorRgba.FromHex("#F2F2F2"),
        TextSecondary: ColorRgba.FromHex("#B4B4B4"),
        TextMuted: ColorRgba.FromHex("#8C8C8C"),
        Border: ColorRgba.FromHex("#2B2B2B"),
        BorderSubtle: ColorRgba.FromHex("#222222"),
        BorderStrong: ColorRgba.FromHex("#484848"),
        ControlTrack: ColorRgba.FromHex("#353535"),
        ControlTrackHover: ColorRgba.FromHex("#404040"),
        ControlThumb: ColorRgba.FromHex("#F5F5F5"),
        Success: ColorRgba.FromHex("#4CD676"),
        Warning: ColorRgba.FromHex("#FFB90F"),
        Danger: ColorRgba.FromHex("#FF817A"),
        Info: ColorRgba.FromHex("#6BA3FF"),
        Scrim: new ColorRgba(0, 0, 0, 0x8C));
}

/// <summary>
/// Resolves Arc Design accent palettes (8 hand-tuned presets plus arbitrary OKLCH custom seeds),
/// 12-step neutral ramps, and 4-series data visualization colors with zero runtime reflection.
/// </summary>
public static class ArcPalette
{
    private readonly record struct PresetRow(
        ColorRgba Accent,
        ColorRgba Strong,
        ColorRgba Subtle,
        ColorRgba Foreground,
        ColorRgba ControlOn,
        ColorRgba ThumbOn,
        ColorRgba Glyph,
        ColorRgba Fill);

    private sealed record Preset(ArcAccentPreset Kind, ColorRgba Seed, PresetRow Light, PresetRow Dark);

    private static ColorRgba Argb(byte a, byte r, byte g, byte b) => new(r, g, b, a);

    private static PresetRow Row(
        string accent,
        string strong,
        ColorRgba subtle,
        string foreground,
        string controlOn,
        string thumbOn,
        string glyph,
        string fill)
        => new(
            ColorRgba.FromHex(accent),
            ColorRgba.FromHex(strong),
            subtle,
            ColorRgba.FromHex(foreground),
            ColorRgba.FromHex(controlOn),
            ColorRgba.FromHex(thumbOn),
            ColorRgba.FromHex(glyph),
            ColorRgba.FromHex(fill));

    /// <summary>12-step neutral ramp from <c>#FFFFFF</c> (<c>Neutral0</c>) to <c>#0B0B0B</c> (<c>Neutral11</c>).</summary>
    public static ReadOnlySpan<ColorRgba> NeutralRamp => NeutralRampArray;

    private static readonly ColorRgba[] NeutralRampArray =
    [
        ColorRgba.FromHex("#FFFFFF"),
        ColorRgba.FromHex("#FCFCFC"),
        ColorRgba.FromHex("#F8F8F8"),
        ColorRgba.FromHex("#F1F1F1"),
        ColorRgba.FromHex("#E3E3E3"),
        ColorRgba.FromHex("#CACACA"),
        ColorRgba.FromHex("#A4A4A4"),
        ColorRgba.FromHex("#7D7D7D"),
        ColorRgba.FromHex("#585858"),
        ColorRgba.FromHex("#383838"),
        ColorRgba.FromHex("#1D1D1D"),
        ColorRgba.FromHex("#0B0B0B")
    ];

    private static readonly Preset[] Presets =
    [
        new(ArcAccentPreset.Neutral, ColorRgba.FromHex("#353535"),
            Row("#353535", "#1F1F1F", Argb(0x1A, 0x35, 0x35, 0x35), "#FFFFFF", "#1D1D1D", "#FFFFFF", "#FFFFFF", "#1D1D1D"),
            Row("#BEBEBE", "#E1E1E1", Argb(0x21, 0xBE, 0xBE, 0xBE), "#141414", "#E8E8E8", "#141414", "#141414", "#868686")),
        new(ArcAccentPreset.Violet, ColorRgba.FromHex("#7747FF"),
            Row("#7747FF", "#5528CE", Argb(0x21, 0x77, 0x47, 0xFF), "#FFFFFF", "#7747FF", "#FFFFFF", "#FFFFFF", "#7747FF"),
            Row("#A78BFF", "#C7B7FF", Argb(0x38, 0x77, 0x47, 0xFF), "#141414", "#8A66FF", "#FFFFFF", "#FFFFFF", "#8A66FF")),
        new(ArcAccentPreset.Blue, ColorRgba.FromHex("#0562EF"),
            Row("#0562EF", "#074DB7", Argb(0x1F, 0x05, 0x62, 0xEF), "#FFFFFF", "#0562EF", "#FFFFFF", "#FFFFFF", "#0562EF"),
            Row("#6BA3FF", "#A4C7FF", Argb(0x38, 0x05, 0x62, 0xEF), "#141414", "#3B82F6", "#FFFFFF", "#FFFFFF", "#3B82F6")),
        new(ArcAccentPreset.Green, ColorRgba.FromHex("#0DB879"),
            Row("#0DB879", "#087C54", Argb(0x21, 0x0D, 0xB8, 0x79), "#102016", "#10A870", "#FFFFFF", "#FFFFFF", "#10A870"),
            Row("#53DCA6", "#93EFD0", Argb(0x33, 0x0D, 0xB8, 0x79), "#102016", "#1FAE78", "#FFFFFF", "#FFFFFF", "#1FAE78")),
        new(ArcAccentPreset.Amber, ColorRgba.FromHex("#F3AD20"),
            Row("#F3AD20", "#9C6300", Argb(0x29, 0xF3, 0xAD, 0x20), "#20190D", "#EDA11A", "#FFFFFF", "#2A1C03", "#EDA11A"),
            Row("#FFCB62", "#FFE0A1", Argb(0x33, 0xF3, 0xAD, 0x20), "#20190D", "#E8A52A", "#FFFFFF", "#241803", "#E8A52A")),
        new(ArcAccentPreset.Orange, ColorRgba.FromHex("#F48120"),
            Row("#F48120", "#AA4700", Argb(0x21, 0xF4, 0x81, 0x20), "#17130F", "#F07818", "#FFFFFF", "#FFFFFF", "#F07818"),
            Row("#FFAD5E", "#FFD0A0", Argb(0x33, 0xF4, 0x81, 0x20), "#17130F", "#EF873A", "#FFFFFF", "#FFFFFF", "#EF873A")),
        new(ArcAccentPreset.Coral, ColorRgba.FromHex("#F15F55"),
            Row("#F15F55", "#B92C27", Argb(0x24, 0xF1, 0x5F, 0x55), "#21110F", "#EC564B", "#FFFFFF", "#FFFFFF", "#EC564B"),
            Row("#FF9386", "#FFC1BA", Argb(0x33, 0xF1, 0x5F, 0x55), "#21110F", "#EC6A60", "#FFFFFF", "#FFFFFF", "#EC6A60")),
        new(ArcAccentPreset.Rose, ColorRgba.FromHex("#ED4E9D"),
            Row("#ED4E9D", "#AE2570", Argb(0x24, 0xED, 0x4E, 0x9D), "#250F1B", "#E64494", "#FFFFFF", "#FFFFFF", "#E64494"),
            Row("#FF8BC5", "#FFC0DF", Argb(0x33, 0xED, 0x4E, 0x9D), "#250F1B", "#E457A0", "#FFFFFF", "#FFFFFF", "#E457A0"))
    ];

    private static readonly ColorRgba[] NeutralSeriesLight =
    [
        ColorRgba.FromHex("#1F7DCF"),
        ColorRgba.FromHex("#7128A5"),
        ColorRgba.FromHex("#E58F00"),
        ColorRgba.FromHex("#009E84")
    ];

    private static readonly ColorRgba[] NeutralSeriesDark =
    [
        ColorRgba.FromHex("#55ADFF"),
        ColorRgba.FromHex("#9C37BE"),
        ColorRgba.FromHex("#E66E00"),
        ColorRgba.FromHex("#00A861")
    ];

    private static readonly string[] PresetNames =
    [
        "neutral", "violet", "blue", "green", "amber", "orange", "coral", "rose"
    ];

    private static readonly ColorRgba AntDefaultPrimary = ColorRgba.FromHex("#1677FF");
    private static readonly ColorRgba DarkDerivedForeground = ColorRgba.FromHex("#141414");
    private static readonly FrozenDictionary<uint, Preset> SeedLookup = BuildSeedLookup();

    private static FrozenDictionary<uint, Preset> BuildSeedLookup()
    {
        var map = new Dictionary<uint, Preset>(Presets.Length + 1);
        foreach (var preset in Presets)
        {
            map.TryAdd(RgbKey(preset.Seed), preset);
        }
        // WowUI default SeedToken.ColorPrimary (#1677FF) maps cleanly to Arc Neutral preset by default.
        map.TryAdd(RgbKey(AntDefaultPrimary), Presets[0]);
        return map.ToFrozenDictionary();
    }

    private static uint RgbKey(ColorRgba c) => ((uint)c.R << 16) | ((uint)c.G << 8) | c.B;

    /// <summary>Returns the canonical seed color for an <see cref="ArcAccentPreset"/>.</summary>
    public static ColorRgba GetSeed(ArcAccentPreset preset)
    {
        var idx = (int)preset;
        return (uint)idx < (uint)Presets.Length ? Presets[idx].Seed : Presets[0].Seed;
    }

    /// <summary>Resolves the hand-tuned <see cref="ArcAccentColors"/> for a named <see cref="ArcAccentPreset"/>.</summary>
    public static ArcAccentColors Resolve(ArcAccentPreset preset, bool isDark)
    {
        var idx = (int)preset;
        var entry = (uint)idx < (uint)Presets.Length ? Presets[idx] : Presets[0];
        return FromPreset(entry, isDark);
    }

    /// <summary>Resolves <see cref="ArcAccentColors"/> from an arbitrary seed color (matching presets or deriving in OKLCH).</summary>
    public static ArcAccentColors Resolve(ColorRgba seed, bool isDark)
    {
        if (SeedLookup.TryGetValue(RgbKey(seed), out var preset))
        {
            return FromPreset(preset, isDark);
        }
        return Derive(new ColorRgba(seed.R, seed.G, seed.B), isDark);
    }

    /// <summary>Returns accent-independent semantic neutrals for <paramref name="isDark"/>.</summary>
    public static ArcNeutralColors Neutrals(bool isDark) => isDark ? ArcNeutralColors.Dark : ArcNeutralColors.Light;

    /// <summary>Computes Arc's 4-color harmonious chart series in OKLCH space.</summary>
    public static void ComputeSeries(
        ColorRgba accent,
        bool isDark,
        out ColorRgba s1,
        out ColorRgba s2,
        out ColorRgba s3,
        out ColorRgba s4)
    {
        var (l, c, h) = ArcOklch.FromColor(accent);
        var hasChroma = c > 0.02;
        var bl = hasChroma ? l : (isDark ? 0.73 : 0.58);
        var bc = hasChroma ? c : 0.15;
        var bh = hasChroma ? h : 250.0;
        if (!isDark)
        {
            s1 = ArcOklch.ToColor(bl, bc, bh);
            s2 = ArcOklch.ToColor(Math.Clamp(bl - 0.25, 0.45, 0.76), 0.19, (bh + 57.0) % 360.0);
            s3 = ArcOklch.ToColor(Math.Clamp(bl + 0.14, 0.45, 0.76), 0.18, (bh + 184.0) % 360.0);
            s4 = ArcOklch.ToColor(Math.Clamp(bl, 0.45, 0.76), 0.21, (bh + 292.0) % 360.0);
        }
        else
        {
            s1 = ArcOklch.ToColor(bl, bc, bh);
            s2 = ArcOklch.ToColor(Math.Clamp(bl - 0.19, 0.485, 0.665), 0.21, (bh + 66.0) % 360.0);
            s3 = ArcOklch.ToColor(Math.Clamp(bl + 0.02, 0.485, 0.665), 0.21, (bh + 175.0) % 360.0);
            s4 = ArcOklch.ToColor(Math.Clamp(bl - 0.10, 0.485, 0.665), 0.18, (bh + 270.0) % 360.0);
        }
    }

    private static ArcAccentColors FromPreset(Preset preset, bool isDark)
    {
        var row = isDark ? preset.Dark : preset.Light;
        ColorRgba s1, s2, s3, s4;
        if (preset.Kind == ArcAccentPreset.Neutral)
        {
            var src = isDark ? NeutralSeriesDark : NeutralSeriesLight;
            s1 = src[0];
            s2 = src[1];
            s3 = src[2];
            s4 = src[3];
        }
        else
        {
            ComputeSeries(row.Accent, isDark, out s1, out s2, out s3, out s4);
        }

        return new ArcAccentColors(
            row.Accent,
            row.Strong,
            row.Subtle,
            row.Foreground,
            row.ControlOn,
            row.ThumbOn,
            row.Glyph,
            row.Fill,
            s1,
            s2,
            s3,
            s4,
            PresetNames[(int)preset.Kind]);
    }

    private static ArcAccentColors Derive(ColorRgba seed, bool isDark)
    {
        var (l, c, h) = ArcOklch.FromColor(seed);
        if (c <= 0.02)
        {
            c = 0.0;
        }

        ColorRgba accent, strong, subtle, controlOn;
        if (!isDark)
        {
            accent = seed;
            strong = ArcOklch.ToColor(0.243 + 0.385 * l, 0.85 * c, h);
            subtle = ArcOklch.WithAlpha(seed, 0.13);
            controlOn = l > 0.6 ? ArcOklch.ToColor(l - 0.025, c, h) : seed;
        }
        else
        {
            var ld = 0.39 + 0.6 * l;
            var cd = 0.75 * c;
            accent = ArcOklch.ToColor(ld, cd, h);
            strong = ArcOklch.ToColor(Math.Min(ld + 0.09, 0.93), 0.6 * cd, h);
            subtle = ArcOklch.WithAlpha(seed, 0.21);
            controlOn = ArcOklch.ToColor(Math.Clamp(l, 0.62, 0.77), 0.88 * c, h);
        }

        var white = new ColorRgba(255, 255, 255);
        var foreground = ArcOklch.Contrast(white, accent) >= 4.5
            ? white
            : (isDark ? DarkDerivedForeground : ArcOklch.ToColor(0.2, Math.Min(c, 0.02), h));
        var controlOnL = ArcOklch.FromColor(controlOn).L;
        var glyph = controlOnL >= 0.75 ? ArcOklch.ToColor(0.2, Math.Min(c, 0.04), h) : white;
        ComputeSeries(accent, isDark, out var s1, out var s2, out var s3, out var s4);

        return new ArcAccentColors(
            accent,
            strong,
            subtle,
            foreground,
            controlOn,
            white,
            glyph,
            controlOn,
            s1,
            s2,
            s3,
            s4,
            "custom");
    }
}
