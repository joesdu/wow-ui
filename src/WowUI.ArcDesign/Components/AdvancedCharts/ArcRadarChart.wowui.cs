using System.Globalization;
using WowUI.Core;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.ArcDesign;

/// <summary>
/// Multi-axis spider/radar chart (<c>ArcRadarChart.wowui</c> + <c>ArcRadarChart.wowui.cs</c>)
/// rendering concentric web polygons, radial spokes, translucent series polygons, and vertex dots
/// via <see cref="VectorPathTable"/>.
/// </summary>
public partial class ArcRadarChart
{
    private readonly ArcScopedState<int> _highlightedSeries = new(-1);
    private readonly ArcScopedState<int> _hoveredAxis = new(-1);
    private readonly ArcScopedState<int> _themeRevision = new(0);
    private readonly ArcChartHoverTooltipHost _tooltip = new();
    private NodeId _canvasNode = NodeId.None;
    private uint _lastThemeHash;

    /// <summary>Mounted GPU vector canvas node.</summary>
    public NodeId CanvasNode => _canvasNode;

    /// <summary>Highlighted series index, or <c>-1</c> when all series are equally emphasized.</summary>
    public int HighlightedSeriesIndex => _highlightedSeries.Value;

    /// <summary>Hovered axis index, or <c>-1</c>.</summary>
    public int HoveredAxisIndex => _hoveredAxis.Value;

    /// <summary>Active floating hover tooltip payload, or <see langword="null"/> when hidden.</summary>
    public ArcChartTooltipInfo? HoveredTooltip => _tooltip.Current;

    private float ResolvedSize => ArcChartVectorHelper.SanitizeDimension(SizePx, 220f, 64f);
    private int EffectiveLevels => Math.Clamp(Levels, 1, 10);

    internal ArcChartLegendItem[] LegendItems
    {
        get
        {
            _ = _themeRevision.Value;
            var list = Series;
            if (list is null || list.Count == 0) return Array.Empty<ArcChartLegendItem>();

            var token = ResolveCurrentChartToken();
            var highlighted = _highlightedSeries.Value;
            var items = new ArcChartLegendItem[list.Count];

            for (var i = 0; i < list.Count; i++)
            {
                var s = list[i];
                var avg = 0.0;
                if (s.Values is { Count: > 0 } vals)
                {
                    var sum = 0.0;
                    for (var k = 0; k < vals.Count; k++) sum += Math.Max(0.0, ArcChartVectorHelper.Sanitize(vals[k]));
                    avg = sum / vals.Count;
                }

                items[i] = new ArcChartLegendItem(
                    Index: i,
                    Label: s.Name,
                    ValueText: $"avg {ArcChartVectorHelper.FormatCompact(avg)}",
                    SwatchColor: ArcChartVectorHelper.ResolveSeriesColor(s, i, in token),
                    Selected: i == highlighted);
            }
            return items;
        }
    }

    internal ArcAdvancedChartChip[] AxisChips
    {
        get
        {
            var axes = Axes;
            if (axes is null || axes.Count == 0) return Array.Empty<ArcAdvancedChartChip>();

            var chips = new ArcAdvancedChartChip[axes.Count];
            for (var i = 0; i < axes.Count; i++)
            {
                chips[i] = new ArcAdvancedChartChip(
                    Index: i,
                    Key: $"axis:{i}:{axes[i]}",
                    Label: axes[i],
                    ValueText: string.Empty,
                    SwatchColor: default,
                    Selected: false);
            }
            return chips;
        }
    }

    /// <summary>Toggles visual emphasis on the radar series at <paramref name="index"/>.</summary>
    public void ToggleHighlightSeries(int index)
    {
        var count = Series?.Count ?? 0;
        if (index < 0 || index >= count)
        {
            _highlightedSeries.Value = -1;
            return;
        }
        _highlightedSeries.Value = _highlightedSeries.Peek() == index ? -1 : index;
    }

    partial void OnBuilding(ref ComponentMountContext ctx, ref DisposableBag disposables)
    {
        AttachArena(ctx.Arena);
        _highlightedSeries.Attach(ref disposables);
        _hoveredAxis.Attach(ref disposables);
        _themeRevision.Attach(ref disposables);
    }

    partial void OnBuilt(ref ComponentMountContext ctx, NodeId rootNode, ref DisposableBag disposables)
    {
        var arena = ctx.Arena;
        var pathNode = _canvasNode;
        var scheduler = ReactiveScheduler.Current;

        disposables.Add(new ReactiveEffect(() =>
        {
            _ = Title;
            _ = Axes;
            _ = Series;
            _ = SizePx;
            _ = Levels;
            _ = _highlightedSeries.Value;
            _ = _hoveredAxis.Value;
            _ = _themeRevision.Value;
            SyncVector(arena);
            SyncSemantics(arena, rootNode);
        }, scheduler));

        disposables.Add(SubscribeArenaTheme(arena, nextTheme =>
        {
            RecordTheme(in nextTheme);
            BumpThemeRevision(nextTheme.ThemeHash);
            SyncVector(arena);
        }));

        disposables.Add(new ActionDisposable(() =>
        {
            _tooltip.Dispose();
            if (!pathNode.IsNone && arena.IsAlive(pathNode))
            {
                VectorPathTable.TryGetFor(arena)?.Clear(arena, pathNode);
            }
        }));

        BindConfigThemeIfPresent(arena, rootNode, ref disposables);
    }

    protected override void RegisterOwnStyleSheet(
        NodeArena arena,
        in ResolvedTheme theme,
        StyleSheetCache cache,
        ArcConfigProvider? config)
    {
        var token = ArcChartToken.FromTheme(in theme, config, out var patchHash);
        ActiveStyleSheet = RegisterGeneratedStyleSheet(arena, in theme, in token, cache, patchHash);
        BumpThemeRevision(theme.ThemeHash);
        SyncVector(arena);
    }

    protected override void SyncSemantics(NodeArena arena, NodeId rootNode)
    {
        var axisCount = ResolveAxisCount(Axes, Series);
        var seriesCount = Series?.Count ?? 0;
        var name = string.IsNullOrWhiteSpace(Title) ? "Radar chart" : Title;
        var value = string.Format(CultureInfo.InvariantCulture, "{0} axes, {1} series", axisCount, seriesCount);
        ApplyRootSemantics(arena, rootNode, role: SemanticsRole.Group, name: name, value: value);
    }

    private void BumpThemeRevision(uint themeHash)
    {
        if (_lastThemeHash != themeHash)
        {
            _lastThemeHash = themeHash;
            _themeRevision.Value = _themeRevision.Peek() + 1;
        }
    }

    private ArcChartToken ResolveCurrentChartToken()
    {
        var theme = CurrentTheme;
        var cfg = Config ?? ResolveAmbientThemeContext()?.Provider;
        return ArcChartToken.FromTheme(in theme, cfg, out _);
    }

    private void HandleCanvasPointerMove(RoutedEvent evt)
    {
        var axisCount = ResolveAxisCount(Axes, Series);
        var seriesList = Series;
        if (axisCount < 3 || seriesList is null || seriesList.Count == 0 || MountedArena is not { } arena || RootNode.IsNone || !arena.IsAlive(RootNode))
        {
            HandleCanvasPointerLeave();
            return;
        }
        if (!ArcChartHoverTooltipHost.TryGetCanvasLocalPoint(arena, _canvasNode, ResolvedSize, ResolvedSize, evt, out var lx, out var ly))
        {
            HandleCanvasPointerLeave();
            return;
        }

        var size = ResolvedSize;
        var cx = size * 0.5f;
        var cy = size * 0.5f;
        var radius = MathF.Max(18f, size * 0.42f);
        var dx = lx - cx;
        var dy = ly - cy;
        var dist = MathF.Sqrt(dx * dx + dy * dy);
        if (dist > radius + 12f)
        {
            HandleCanvasPointerLeave();
            return;
        }

        var degFromTop = ArcChartHoverTooltipHost.NormalizePolarDegreesFromTop(dx, dy) + 90f; // [0, 360)
        var stepDeg = 360f / axisCount;
        var axisIdx = ((int)MathF.Round(degFromTop / stepDeg)) % axisCount;
        if (axisIdx < 0) axisIdx += axisCount;

        if (_hoveredAxis.Peek() != axisIdx)
        {
            _hoveredAxis.Value = axisIdx;
        }

        var token = ResolveCurrentChartToken();
        var axisName = Axes is not null && axisIdx < Axes.Count && !string.IsNullOrWhiteSpace(Axes[axisIdx])
            ? Axes[axisIdx]
            : string.Format(CultureInfo.InvariantCulture, "Axis {0}", axisIdx + 1);

        var rows = new List<ArcChartTooltipItem>(seriesList.Count);
        for (var s = 0; s < seriesList.Count; s++)
        {
            var ser = seriesList[s];
            var v = ser.Values is not null && axisIdx < ser.Values.Count
                ? Math.Max(0.0, ArcChartVectorHelper.Sanitize(ser.Values[axisIdx]))
                : 0.0;
            rows.Add(new ArcChartTooltipItem(ser.Name, ArcChartVectorHelper.FormatCompact(v), ArcChartVectorHelper.ResolveSeriesColor(ser, s, in token)));
        }

        var info = new ArcChartTooltipInfo(
            Title: axisName,
            Subtitle: !string.IsNullOrWhiteSpace(Title) ? Title : "Radar Axis",
            Items: rows,
            ViewportX: evt.PointerX,
            ViewportY: evt.PointerY);
        _tooltip.Show(arena, RootNode, in token, info);
    }

    private void HandleCanvasPointerLeave()
    {
        if (_hoveredAxis.Peek() != -1)
        {
            _hoveredAxis.Value = -1;
        }
        _tooltip.Hide();
    }

    private void SyncVector(NodeArena arena)
    {
        if (_canvasNode.IsNone || !arena.IsAlive(_canvasNode)) return;

        var size = ResolvedSize;
        var token = ResolveCurrentChartToken();
        var cx = size * 0.5f;
        var cy = size * 0.5f;
        var radius = MathF.Max(18f, size * 0.42f);
        var axisCount = ResolveAxisCount(Axes, Series);
        var levels = EffectiveLevels;

        var seriesList = Series;
        var layers = new List<VectorPathLayer>((seriesList?.Count ?? 0) * 3 + 4);

        if (axisCount >= 3)
        {
            var angleStep = (MathF.PI * 2f) / axisCount;
            const float startAngle = -MathF.PI * 0.5f;

            // 1. Concentric polygon web levels
            var webBuilder = new VectorPathBuilder(levels * (axisCount + 2));
            for (var lvl = 1; lvl <= levels; lvl++)
            {
                var r = radius * (lvl / (float)levels);
                for (var k = 0; k < axisCount; k++)
                {
                    var ang = startAngle + k * angleStep;
                    var px = cx + r * MathF.Cos(ang);
                    var py = cy + r * MathF.Sin(ang);
                    if (k == 0) webBuilder.MoveTo(px, py);
                    else webBuilder.LineTo(px, py);
                }
                webBuilder.Close();
            }
            layers.Add(ArcChartVectorHelper.CreateStrokeLayer(webBuilder.Build(), size, size, token.GridLine, 1f));

            // 2. Radial spokes
            var hoveredAxis = _hoveredAxis.Value;
            var spokeBuilder = new VectorPathBuilder(axisCount * 2);
            for (var k = 0; k < axisCount; k++)
            {
                var ang = startAngle + k * angleStep;
                spokeBuilder.MoveTo(cx, cy).LineTo(cx + radius * MathF.Cos(ang), cy + radius * MathF.Sin(ang));
            }
            layers.Add(ArcChartVectorHelper.CreateStrokeLayer(spokeBuilder.Build(), size, size, token.AxisLine, 1f, opacity: 0.65f));
            if (hoveredAxis >= 0 && hoveredAxis < axisCount)
            {
                var hAng = startAngle + hoveredAxis * angleStep;
                var hSpoke = new VectorPathBuilder(4);
                hSpoke.MoveTo(cx, cy).LineTo(cx + radius * MathF.Cos(hAng), cy + radius * MathF.Sin(hAng));
                layers.Add(ArcChartVectorHelper.CreateStrokeLayer(hSpoke.Build(), size, size, token.Accent, 2f, opacity: 0.9f));
            }

            // 3. Series polygons + markers
            if (seriesList is not null && seriesList.Count > 0)
            {
                var maxVal = 0.0;
                for (var s = 0; s < seriesList.Count; s++)
                {
                    var vals = seriesList[s].Values;
                    if (vals is null) continue;
                    var lim = Math.Min(axisCount, vals.Count);
                    for (var k = 0; k < lim; k++)
                    {
                        var v = Math.Max(0.0, ArcChartVectorHelper.Sanitize(vals[k]));
                        if (v > maxVal) maxVal = v;
                    }
                }
                if (maxVal <= 1e-9) maxVal = 1.0;

                var highlighted = _highlightedSeries.Value;
                var hasHighlight = highlighted >= 0 && highlighted < seriesList.Count;

                for (var s = 0; s < seriesList.Count; s++)
                {
                    var series = seriesList[s];
                    var vals = series.Values;
                    if (vals is null || vals.Count == 0) continue;

                    var color = ArcChartVectorHelper.ResolveSeriesColor(series, s, in token);
                    var isEmphasized = !hasHighlight || s == highlighted;
                    var opacity = isEmphasized ? 1f : 0.22f;

                    var polyBuilder = new VectorPathBuilder(axisCount + 2);
                    var markerBuilder = new VectorPathBuilder(axisCount * 6);

                    for (var k = 0; k < axisCount; k++)
                    {
                        var v = k < vals.Count ? Math.Max(0.0, ArcChartVectorHelper.Sanitize(vals[k])) : 0.0;
                        var ratio = (float)Math.Clamp(v / maxVal, 0.0, 1.0);
                        var r = radius * ratio;
                        var ang = startAngle + k * angleStep;
                        var px = cx + r * MathF.Cos(ang);
                        var py = cy + r * MathF.Sin(ang);

                        if (k == 0) polyBuilder.MoveTo(px, py);
                        else polyBuilder.LineTo(px, py);

                        ArcChartVectorHelper.AppendCircle(markerBuilder, px, py, token.MarkerRadius);
                    }
                    polyBuilder.Close();

                    var polyPath = polyBuilder.Build();
                    var fillColor = ArcOklch.WithAlpha(color, token.IsDark ? 0.28 : 0.18);
                    layers.Add(ArcChartVectorHelper.CreateFillLayer(
                        polyPath,
                        size,
                        size,
                        fillColor,
                        strokeColor: color,
                        strokeWidth: isEmphasized ? token.SeriesStrokeWidth : 1.25f,
                        opacity: opacity));

                    layers.Add(ArcChartVectorHelper.CreateFillLayer(
                        markerBuilder.Build(),
                        size,
                        size,
                        color,
                        strokeColor: token.Surface,
                        strokeWidth: 1.25f,
                        opacity: opacity));
                }
            }
        }
        else
        {
            // Minimal fallback rings when fewer than 3 axes are provided
            var ring = VectorPath.CreateCircleArc(cx, cy, radius, -90f, 360f);
            layers.Add(ArcChartVectorHelper.CreateStrokeLayer(ring, size, size, token.GridLine, 1f));
        }

        VectorPathTable.For(arena).Set(arena, _canvasNode, new NodeVectorPathSpec(layers.ToArray()));
    }

    private static int ResolveAxisCount(IReadOnlyList<string>? axes, IReadOnlyList<ArcChartSeries>? series)
    {
        if (axes is { Count: > 0 }) return axes.Count;
        if (series is null || series.Count == 0) return 0;
        var max = 0;
        for (var i = 0; i < series.Count; i++)
        {
            var cnt = series[i].Values?.Count ?? 0;
            if (cnt > max) max = cnt;
        }
        return max;
    }
}
