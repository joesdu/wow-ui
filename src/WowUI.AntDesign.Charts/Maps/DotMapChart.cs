using System.Globalization;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.AntDesign.Charts;

/// <summary>
/// Ant Design Charts DotMap (Geographic Preview Map) projecting simplified vector world continent
/// outlines, optional latitude/longitude graticules, and weighted/categorized WGS84 geo points
/// through <see cref="EquirectangularProjection"/> onto GPU vector layers.
/// </summary>
public sealed class DotMapChart : ChartCanvasBase
{
    private readonly Signal<IReadOnlyList<ChartGeoPoint>> _pointsSig = new([]);
    private readonly Signal<bool> _showGraticuleSig = new(true);
    private readonly Signal<bool> _showWorldMapSig = new(true);
    private readonly Signal<float> _minDotRadiusSig = new(3.5f);
    private readonly Signal<float> _maxDotRadiusSig = new(13f);

    // Simplified vector continent silhouettes in (Longitude, Latitude) degrees for crisp GPU backdrop rendering.
    private static readonly (double Lon, double Lat)[][] WorldContinents =
    [
        // North America
        [
            (-168, 66), (-140, 70), (-95, 72), (-62, 62), (-54, 48),
            (-70, 42), (-81, 25), (-90, 21), (-84, 10), (-92, 14),
            (-105, 20), (-117, 32), (-125, 48), (-140, 59), (-165, 60)
        ],
        // Greenland
        [
            (-52, 60), (-42, 60), (-22, 72), (-20, 81), (-50, 82), (-68, 76)
        ],
        // South America
        [
            (-78, 9), (-62, 10), (-48, 0), (-35, -8), (-40, -22),
            (-54, -34), (-66, -54), (-74, -50), (-72, -18), (-81, -4)
        ],
        // Europe
        [
            (-9, 37), (3, 43), (12, 44), (24, 38), (40, 46),
            (55, 62), (32, 70), (14, 68), (5, 59), (-5, 48)
        ],
        // Africa
        [
            (-17, 15), (-6, 35), (11, 37), (32, 31), (43, 12),
            (51, 11), (40, -10), (32, -26), (20, -34), (12, -16),
            (8, 4), (-8, 5)
        ],
        // Asia
        [
            (36, 42), (60, 68), (105, 74), (142, 70), (170, 64),
            (158, 52), (138, 42), (122, 32), (108, 14), (102, 2),
            (92, 21), (78, 8), (68, 24), (56, 25), (44, 13), (36, 30)
        ],
        // Japan
        [
            (130, 32), (137, 35), (142, 43), (145, 44), (140, 36), (132, 31)
        ],
        // Australia
        [
            (114, -22), (130, -12), (143, -12), (153, -28),
            (148, -38), (136, -35), (115, -34)
        ],
        // New Zealand
        [
            (167, -46), (174, -41), (178, -37), (173, -35), (169, -44)
        ]
    ];

    /// <summary>Initializes a <see cref="DotMapChart"/> with Cartesian axes disabled by default.</summary>
    public DotMapChart()
    {
        ShowAxes = false;
    }

    /// <summary>Geographic data points in WGS84 (Longitude ∈ [-180, 180], Latitude ∈ [-90, 90]).</summary>
    public IReadOnlyList<ChartGeoPoint> Points
    {
        get => _pointsSig.Value;
        set => _pointsSig.Value = value ?? [];
    }

    /// <summary>Whether latitude/longitude graticule guide lines are rendered (default <see langword="true"/>).</summary>
    public bool ShowGraticule
    {
        get => _showGraticuleSig.Value;
        set => _showGraticuleSig.Value = value;
    }

    /// <summary>Whether the simplified vector world continent silhouette backdrop is rendered (default <see langword="true"/>).</summary>
    public bool ShowWorldMap
    {
        get => _showWorldMapSig.Value;
        set => _showWorldMapSig.Value = value;
    }

    /// <summary>Minimum data dot radius in logical pixels (default <c>3.5</c>).</summary>
    public float MinDotRadius
    {
        get => _minDotRadiusSig.Value;
        set => _minDotRadiusSig.Value = float.IsFinite(value) ? Math.Clamp(value, 1.5f, 20f) : 3.5f;
    }

    /// <summary>Maximum weighted data dot radius in logical pixels (default <c>13</c>).</summary>
    public float MaxDotRadius
    {
        get => _maxDotRadiusSig.Value;
        set => _maxDotRadiusSig.Value = float.IsFinite(value) ? Math.Clamp(value, 2f, 36f) : 13f;
    }

    /// <inheritdoc />
    protected override ChartHoverSnapMode HoverSnapMode => ChartHoverSnapMode.NearestPointInPlot;

    /// <inheritdoc />
    protected override float HoverSnapRadius => 28f;

    /// <inheritdoc />
    protected override (float Left, float Top, float Right, float Bottom) GetPlotPadding() => (10f, 10f, 10f, 10f);

    /// <inheritdoc />
    protected override void BuildChart(ChartRenderContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        var points = Points;
        var showGraticule = ShowGraticule && context.ShowGrid;
        var showMap = ShowWorldMap;
        var minR = MinDotRadius;
        var maxR = MathF.Max(minR, MaxDotRadius);

        var plot = context.PlotBounds;
        var vw = context.CanvasWidth;
        var vh = context.CanvasHeight;
        var proj = new EquirectangularProjection(plot);

        // Subtle ocean background rectangle
        var oceanColor = context.Token.IsDark
            ? ColorRgba.FromHex("#111B2E")
            : ColorRgba.FromHex("#F0F5FF");
        context.AddLayer(ChartPathBuilder.CreateRectLayer(
            plot.Left,
            plot.Top,
            plot.Width,
            plot.Height,
            vw,
            vh,
            oceanColor,
            radius: 4f,
            strokeColor: context.Token.GridLineColor,
            strokeWidth: 1f));

        // Optional latitude / longitude graticule lines
        if (showGraticule)
        {
            var gratBuilder = new VectorPathBuilder(24);
            for (var lat = -60; lat <= 60; lat += 30)
            {
                var (x0, y0) = proj.Project(-180.0, lat);
                var (x1, y1) = proj.Project(180.0, lat);
                gratBuilder.MoveTo(x0, y0);
                gratBuilder.LineTo(x1, y1);
            }

            for (var lon = -120; lon <= 120; lon += 60)
            {
                var (x0, y0) = proj.Project(lon, 90.0);
                var (x1, y1) = proj.Project(lon, -90.0);
                gratBuilder.MoveTo(x0, y0);
                gratBuilder.LineTo(x1, y1);
            }

            context.AddLayer(ChartPathBuilder.MakeStrokedLayer(
                gratBuilder.Build(),
                vw,
                vh,
                context.Token.GridLineColor,
                strokeWidth: 0.8f));
        }

        // Vector world continent silhouettes
        if (showMap)
        {
            var landFill = context.Token.IsDark
                ? ColorRgba.FromHex("#24344D")
                : ColorRgba.FromHex("#D6E4FF");
            var landStroke = context.Token.IsDark
                ? ColorRgba.FromHex("#3A5278")
                : ColorRgba.FromHex("#ADC6FF");

            for (var c = 0; c < WorldContinents.Length; c++)
            {
                var poly = WorldContinents[c];
                var projected = new (float X, float Y)[poly.Length];
                for (var p = 0; p < poly.Length; p++)
                {
                    projected[p] = proj.Project(poly[p].Lon, poly[p].Lat);
                }

                context.AddLayer(ChartPathBuilder.CreatePolygonLayer(
                    projected,
                    vw,
                    vh,
                    landFill,
                    strokeColor: landStroke,
                    strokeWidth: 1f));
            }
        }

        if (points.Count == 0)
        {
            return;
        }

        var catIndex = new Dictionary<string, int>(StringComparer.Ordinal);
        var minVal = double.PositiveInfinity;
        var maxVal = double.NegativeInfinity;
        for (var i = 0; i < points.Count; i++)
        {
            var pt = points[i];
            var cat = string.IsNullOrEmpty(pt.Category) ? "Locations" : pt.Category!;
            if (!catIndex.TryGetValue(cat, out var idx))
            {
                idx = catIndex.Count;
                catIndex[cat] = idx;
                context.RegisterLegendItem(cat, cat, context.Token.GetSeriesColor(idx));
            }

            if (!context.IsSeriesVisible(cat)) continue;
            var val = double.IsFinite(pt.Value) ? Math.Max(0.0, pt.Value) : 1.0;
            if (val < minVal) minVal = val;
            if (val > maxVal) maxVal = val;
        }

        if (!double.IsFinite(minVal))
        {
            return;
        }

        var span = Math.Max(1e-9, maxVal - minVal);
        var varyValue = (maxVal - minVal) > 1e-6;

        for (var i = 0; i < points.Count; i++)
        {
            var pt = points[i];
            var cat = string.IsNullOrEmpty(pt.Category) ? "Locations" : pt.Category!;
            if (!context.IsSeriesVisible(cat))
            {
                continue;
            }

            var (sx, sy) = proj.Project(pt.Longitude, pt.Latitude);
            var val = double.IsFinite(pt.Value) ? Math.Max(0.0, pt.Value) : 1.0;
            var norm = varyValue ? (val - minVal) / span : 0.5;
            var r = minR + (float)norm * (maxR - minR);
            var color = catIndex.Count > 1
                ? context.Token.GetSeriesColor(catIndex[cat])
                : context.Token.SampleSequential(0.35 + norm * 0.65);

            // Translucent pulsing halo ring + crisp core dot
            context.AddLayer(ChartPathBuilder.CreateCircleLayer(sx, sy, r * 1.45f, vw, vh, color.WithAlpha(0.24f)));
            context.AddLayer(ChartPathBuilder.CreateCircleLayer(
                sx,
                sy,
                r,
                vw,
                vh,
                color,
                strokeColor: context.Token.PlotBackgroundColor,
                strokeWidth: 1.2f));

            var title = string.IsNullOrEmpty(pt.Label)
                ? string.Create(CultureInfo.InvariantCulture, $"({pt.Latitude:0.#}°, {pt.Longitude:0.#}°)")
                : pt.Label!;
            var detail = string.Create(CultureInfo.InvariantCulture, $"{LinearScale.FormatValue(val)} ({pt.Latitude:0.#}°, {pt.Longitude:0.#}°)");
            var tip = new ChartTooltipInfo(title, cat, detail, sx, sy);
            context.AddPointHitRegion(sx, sy, MathF.Max(12f, r + 4f), tip, cat);
        }
    }
}
