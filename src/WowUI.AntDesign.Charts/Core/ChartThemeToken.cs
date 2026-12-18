using WowUI.Style;

namespace WowUI.AntDesign.Charts;

/// <summary>
/// Ant Design Charts / AntV Design Token value type deriving Light and Dark chart surfaces,
/// axes, gridlines, typography, tooltip chrome, financial semantic colors, and the official
/// AntV 10-color qualitative palette from <see cref="AliasToken"/> with zero reflection.
/// </summary>
[DesignToken]
public readonly record struct ChartThemeToken(
    AliasToken Alias,
    ColorRgba BackgroundColor,
    ColorRgba PlotBackgroundColor,
    ColorRgba AxisLineColor,
    ColorRgba GridLineColor,
    ColorRgba LabelColor,
    ColorRgba TitleColor,
    ColorRgba LegendTextColor,
    ColorRgba TooltipBackgroundColor,
    ColorRgba TooltipBorderColor,
    ColorRgba TooltipTextColor,
    ColorRgba RisingColor,
    ColorRgba FallingColor,
    ColorRgba NeutralColor,
    ColorRgba SeriesColor0,
    ColorRgba SeriesColor1,
    ColorRgba SeriesColor2,
    ColorRgba SeriesColor3,
    ColorRgba SeriesColor4,
    ColorRgba SeriesColor5,
    ColorRgba SeriesColor6,
    ColorRgba SeriesColor7,
    ColorRgba SeriesColor8,
    ColorRgba SeriesColor9,
    float AxisLineWidth,
    float GridLineWidth,
    float DefaultStrokeWidth,
    float PointRadius,
    float BorderRadius,
    float Padding) : IComponentToken<ChartThemeToken>
{
    /// <summary>Official AntV 10-color qualitative palette.</summary>
    public static readonly ColorRgba AntVBlue = ColorRgba.FromHex("#5B8FF9");

    /// <summary>Official AntV Mint Green palette color.</summary>
    public static readonly ColorRgba AntVMint = ColorRgba.FromHex("#5AD8A6");

    /// <summary>Official AntV Slate palette color.</summary>
    public static readonly ColorRgba AntVSlate = ColorRgba.FromHex("#5D7092");

    /// <summary>Official AntV Amber palette color.</summary>
    public static readonly ColorRgba AntVAmber = ColorRgba.FromHex("#F6BD16");

    /// <summary>Official AntV Coral Red palette color.</summary>
    public static readonly ColorRgba AntVCoral = ColorRgba.FromHex("#E86452");

    /// <summary>Official AntV Cyan palette color.</summary>
    public static readonly ColorRgba AntVCyan = ColorRgba.FromHex("#6DC8EC");

    /// <summary>Official AntV Purple palette color.</summary>
    public static readonly ColorRgba AntVPurple = ColorRgba.FromHex("#945FB9");

    /// <summary>Official AntV Orange palette color.</summary>
    public static readonly ColorRgba AntVOrange = ColorRgba.FromHex("#FF9845");

    /// <summary>Official AntV Teal palette color.</summary>
    public static readonly ColorRgba AntVTeal = ColorRgba.FromHex("#1E9493");

    /// <summary>Official AntV Pink palette color.</summary>
    public static readonly ColorRgba AntVPink = ColorRgba.FromHex("#FF99C3");

    private static readonly ColorRgba[] SequentialLightStops =
    [
        ColorRgba.FromHex("#E8F3FF"),
        ColorRgba.FromHex("#BEDAFF"),
        ColorRgba.FromHex("#6AA1FF"),
        ColorRgba.FromHex("#3478F6"),
        ColorRgba.FromHex("#1D4ED8")
    ];

    private static readonly ColorRgba[] SequentialDarkStops =
    [
        ColorRgba.FromHex("#16233B"),
        ColorRgba.FromHex("#1D396B"),
        ColorRgba.FromHex("#2E5FA8"),
        ColorRgba.FromHex("#5B8FF9"),
        ColorRgba.FromHex("#9DC2FF")
    ];

    private static readonly ColorRgba[] DivergingStops =
    [
        ColorRgba.FromHex("#E86452"),
        ColorRgba.FromHex("#F6A494"),
        ColorRgba.FromHex("#F4F6FA"),
        ColorRgba.FromHex("#7BC6F5"),
        ColorRgba.FromHex("#1D6FE2")
    ];

    static ChartThemeToken IComponentToken<ChartThemeToken>.FromAlias(in AliasToken alias)
        => FromAlias(in alias, default);

    /// <summary>
    /// Derives Ant Design Charts Light or Dark tokens from <paramref name="alias"/> and applies optional overrides.
    /// </summary>
    public static ChartThemeToken FromAlias(in AliasToken alias, in ChartThemeTokenPatch patch = default)
    {
        var isDark = alias.Map.IsDark;
        var bg = alias.ColorBgContainer;
        var plotBg = isDark
            ? FastColor.Lighten(alias.ColorBgContainer, 0.03f)
            : alias.ColorBgContainer;
        var axisLine = isDark
            ? new ColorRgba(255, 255, 255).WithAlpha(0.28f)
            : new ColorRgba(65, 97, 128).WithAlpha(0.32f);
        var gridLine = isDark
            ? new ColorRgba(255, 255, 255).WithAlpha(0.12f)
            : new ColorRgba(65, 97, 128).WithAlpha(0.14f);
        var tooltipBg = isDark
            ? alias.ColorBgElevated
            : new ColorRgba(255, 255, 255).WithAlpha(0.96f);
        var tooltipBorder = isDark
            ? alias.ColorBorder
            : alias.ColorBorderSecondary;

        var defaults = new ChartThemeToken(
            Alias: alias,
            BackgroundColor: bg,
            PlotBackgroundColor: plotBg,
            AxisLineColor: axisLine,
            GridLineColor: gridLine,
            LabelColor: alias.ColorTextSecondary,
            TitleColor: alias.ColorTextHeading,
            LegendTextColor: alias.ColorTextSecondary,
            TooltipBackgroundColor: tooltipBg,
            TooltipBorderColor: tooltipBorder,
            TooltipTextColor: alias.ColorText,
            RisingColor: isDark ? ColorRgba.FromHex("#49AA19") : ColorRgba.FromHex("#26A69A"),
            FallingColor: isDark ? ColorRgba.FromHex("#D32029") : ColorRgba.FromHex("#EF5350"),
            NeutralColor: isDark ? ColorRgba.FromHex("#8C8C8C") : AntVSlate,
            SeriesColor0: AntVBlue,
            SeriesColor1: AntVMint,
            SeriesColor2: isDark ? ColorRgba.FromHex("#7D94B8") : AntVSlate,
            SeriesColor3: AntVAmber,
            SeriesColor4: AntVCoral,
            SeriesColor5: AntVCyan,
            SeriesColor6: AntVPurple,
            SeriesColor7: AntVOrange,
            SeriesColor8: AntVTeal,
            SeriesColor9: AntVPink,
            AxisLineWidth: 1f,
            GridLineWidth: 1f,
            DefaultStrokeWidth: 2f,
            PointRadius: 3.5f,
            BorderRadius: alias.BorderRadiusLG,
            Padding: alias.PaddingMD);

        return patch.HasAnyOverride ? patch.ApplyTo(in defaults) : defaults;
    }

    /// <summary>Whether the underlying resolved theme is dark.</summary>
    public bool IsDark => Alias.Map.IsDark;

    /// <summary>Returns the qualitative series color at <paramref name="index"/> (wrapping modulo 10).</summary>
    public ColorRgba GetSeriesColor(int index)
    {
        var mod = index % 10;
        if (mod < 0)
        {
            mod += 10;
        }

        return mod switch
        {
            0 => SeriesColor0,
            1 => SeriesColor1,
            2 => SeriesColor2,
            3 => SeriesColor3,
            4 => SeriesColor4,
            5 => SeriesColor5,
            6 => SeriesColor6,
            7 => SeriesColor7,
            8 => SeriesColor8,
            _ => SeriesColor9
        };
    }

    /// <summary>Samples the theme-aware AntV sequential color ramp for normalized <paramref name="t"/> in <c>[0, 1]</c>.</summary>
    public ColorRgba SampleSequential(double t) => SampleSequential(t, IsDark);

    /// <summary>Samples the AntV sequential color ramp for normalized <paramref name="t"/> in <c>[0, 1]</c>.</summary>
    public static ColorRgba SampleSequential(double t, bool isDark = false)
        => SampleRamp(isDark ? SequentialDarkStops : SequentialLightStops, t);

    /// <summary>Samples the AntV diverging color ramp for normalized <paramref name="t"/> in <c>[0, 1]</c>.</summary>
    public static ColorRgba SampleDiverging(double t) => SampleRamp(DivergingStops, t);

    /// <summary>Linearly interpolates across an arbitrary color stop sequence for <paramref name="t"/> in <c>[0, 1]</c>.</summary>
    public static ColorRgba SampleRamp(ReadOnlySpan<ColorRgba> stops, double t)
    {
        if (stops.IsEmpty)
        {
            return AntVBlue;
        }

        if (stops.Length == 1)
        {
            return stops[0];
        }

        var clamped = double.IsFinite(t) ? Math.Clamp(t, 0.0, 1.0) : 0.0;
        var scaled = clamped * (stops.Length - 1);
        var lower = (int)Math.Floor(scaled);
        if (lower >= stops.Length - 1)
        {
            return stops[^1];
        }

        var frac = (float)(scaled - lower);
        return FastColor.Mix(stops[lower], stops[lower + 1], frac);
    }
}
