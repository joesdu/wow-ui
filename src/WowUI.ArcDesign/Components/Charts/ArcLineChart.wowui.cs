using System.Globalization;
using WowUI.Core;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.ArcDesign;

/// <summary>
/// Multi-series GPU vector line &amp; area chart (<c>ArcLineChart.wowui</c> + <c>ArcLineChart.wowui.cs</c>)
/// rendering polylines, optional translucent area fills, horizontal gridlines, and point markers via <see cref="VectorPathTable"/>.
/// </summary>
public partial class ArcLineChart
{
    private const float PadX = 12f;
    private const float PadTop = 12f;
    private const float PadBottom = 14f;

    private readonly ArcScopedState<int> _highlightedSeries = new(-1);
    private readonly ArcScopedState<int> _hoveredIndex = new(-1);
    private readonly ArcScopedState<int> _themeRevision = new(0);
    private readonly ArcChartHoverTooltipHost _tooltip = new();
    private NodeId _canvasNode = NodeId.None;
    private uint _lastThemeHash;

    /// <summary>Mounted GPU vector canvas node.</summary>
    public NodeId CanvasNode => _canvasNode;

    /// <summary>Currently highlighted series index, or <c>-1</c> when all series are equally emphasized.</summary>
    public int HighlightedSeriesIndex => _highlightedSeries.Value;

    /// <summary>Currently hovered X sample index, or <c>-1</c>.</summary>
    public int HoveredPointIndex => _hoveredIndex.Value;

    /// <summary>Active floating hover tooltip payload, or <see langword="null"/> when hidden.</summary>
    public ArcChartTooltipInfo? HoveredTooltip => _tooltip.Current;

    private float ResolvedWidth => ArcChartVectorHelper.SanitizeDimension(WidthPx, 320f, 32f);
    private float ResolvedHeight => ArcChartVectorHelper.SanitizeDimension(HeightPx, 180f, 32f);

    internal IReadOnlyList<ArcChartLegendItem> LegendItems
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
                var latest = s.Values is { Count: > 0 } vals
                    ? ArcChartVectorHelper.FormatCompact(vals[vals.Count - 1])
                    : "0";
                items[i] = new ArcChartLegendItem(
                    Index: i,
                    Label: s.Name,
                    ValueText: latest,
                    SwatchColor: ArcChartVectorHelper.ResolveSeriesColor(s, i, in token),
                    Selected: i == highlighted);
            }
            return items;
        }
    }

    /// <summary>Toggles visual emphasis on the series at <paramref name="index"/>.</summary>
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
        _hoveredIndex.Attach(ref disposables);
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
            _ = Series;
            _ = WidthPx;
            _ = HeightPx;
            _ = ShowArea;
            _ = ShowGrid;
            _ = _highlightedSeries.Value;
            _ = _hoveredIndex.Value;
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
        var count = Series?.Count ?? 0;
        var name = string.IsNullOrWhiteSpace(Title) ? "Line chart" : Title;
        var value = string.Format(CultureInfo.InvariantCulture, "{0} series", count);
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
        var list = Series;
        if (list is null || list.Count == 0 || MountedArena is not { } arena || RootNode.IsNone || !arena.IsAlive(RootNode))
        {
            HandleCanvasPointerLeave();
            return;
        }
        if (!ArcChartHoverTooltipHost.TryGetCanvasLocalPoint(arena, _canvasNode, ResolvedWidth, ResolvedHeight, evt, out var lx, out var ly))
        {
            HandleCanvasPointerLeave();
            return;
        }

        var w = ResolvedWidth;
        var h = ResolvedHeight;
        var plotW = MathF.Max(8f, w - PadX * 2f);
        var plotH = MathF.Max(8f, h - PadTop - PadBottom);
        if (lx < PadX - 6f || lx > PadX + plotW + 6f || ly < PadTop - 6f || ly > PadTop + plotH + 6f)
        {
            HandleCanvasPointerLeave();
            return;
        }

        var maxCount = 0;
        for (var i = 0; i < list.Count; i++)
        {
            var c = list[i].Values?.Count ?? 0;
            if (c > maxCount) maxCount = c;
        }
        if (maxCount == 0)
        {
            HandleCanvasPointerLeave();
            return;
        }

        var ratio = Math.Clamp((lx - PadX) / plotW, 0f, 1f);
        var idx = maxCount == 1 ? 0 : (int)MathF.Round(ratio * (maxCount - 1));
        if (_hoveredIndex.Peek() != idx)
        {
            _hoveredIndex.Value = idx;
        }

        var token = ResolveCurrentChartToken();
        var rows = new List<ArcChartTooltipItem>(list.Count);
        for (var s = 0; s < list.Count; s++)
        {
            var series = list[s];
            if (series.Values is not { Count: > 0 } vals || idx >= vals.Count) continue;
            var color = ArcChartVectorHelper.ResolveSeriesColor(series, s, in token);
            rows.Add(new ArcChartTooltipItem(series.Name, ArcChartVectorHelper.FormatCompact(vals[idx]), color));
        }

        if (rows.Count == 0)
        {
            HandleCanvasPointerLeave();
            return;
        }

        var info = new ArcChartTooltipInfo(
            Title: string.Format(CultureInfo.InvariantCulture, "Point #{0}", idx + 1),
            Subtitle: !string.IsNullOrWhiteSpace(Title) ? Title : null,
            Items: rows,
            ViewportX: evt.PointerX,
            ViewportY: evt.PointerY);
        _tooltip.Show(arena, RootNode, in token, info);
    }

    private void HandleCanvasPointerLeave()
    {
        if (_hoveredIndex.Peek() != -1)
        {
            _hoveredIndex.Value = -1;
        }
        _tooltip.Hide();
    }

    private void SyncVector(NodeArena arena)
    {
        if (_canvasNode.IsNone || !arena.IsAlive(_canvasNode)) return;

        var w = ResolvedWidth;
        var h = ResolvedHeight;
        var token = ResolveCurrentChartToken();
        var plotX = PadX;
        var plotY = PadTop;
        var plotW = MathF.Max(8f, w - PadX * 2f);
        var plotH = MathF.Max(8f, h - PadTop - PadBottom);
        var baselineY = plotY + plotH;

        var seriesList = Series;
        var layers = new List<VectorPathLayer>((seriesList?.Count ?? 0) * 3 + 3);

        if (ShowGrid)
        {
            var gridBuilder = new VectorPathBuilder(12);
            const int rows = 4;
            for (var r = 1; r <= rows; r++)
            {
                var gy = plotY + plotH * (1f - r / (float)rows);
                gridBuilder.MoveTo(plotX, gy).LineTo(plotX + plotW, gy);
            }
            layers.Add(ArcChartVectorHelper.CreateStrokeLayer(gridBuilder.Build(), w, h, token.GridLine, 1f));
        }

        var axisBuilder = new VectorPathBuilder(4);
        axisBuilder.MoveTo(plotX, baselineY).LineTo(plotX + plotW, baselineY);
        layers.Add(ArcChartVectorHelper.CreateStrokeLayer(axisBuilder.Build(), w, h, token.AxisLine, 1.25f));

        if (seriesList is not null && seriesList.Count > 0)
        {
            var minVal = double.PositiveInfinity;
            var maxVal = double.NegativeInfinity;
            var maxCount = 0;

            for (var s = 0; s < seriesList.Count; s++)
            {
                var vals = seriesList[s].Values;
                if (vals is null || vals.Count == 0) continue;
                if (vals.Count > maxCount) maxCount = vals.Count;
                for (var i = 0; i < vals.Count; i++)
                {
                    var v = ArcChartVectorHelper.Sanitize(vals[i]);
                    if (v < minVal) minVal = v;
                    if (v > maxVal) maxVal = v;
                }
            }

            if (maxCount > 0 && double.IsFinite(minVal) && double.IsFinite(maxVal))
            {
                if (minVal > 0.0 && ShowArea) minVal = 0.0;
                var range = maxVal - minVal;
                if (range <= 1e-9)
                {
                    minVal -= 1.0;
                    maxVal += 1.0;
                    range = 2.0;
                }

                var highlighted = _highlightedSeries.Value;
                var hasHighlight = highlighted >= 0 && highlighted < seriesList.Count;
                var hoveredIdx = _hoveredIndex.Value;
                if (hoveredIdx >= 0 && hoveredIdx < maxCount)
                {
                    var gx = plotX + (maxCount == 1 ? 0.5f : hoveredIdx / (float)(maxCount - 1)) * plotW;
                    var guide = new VectorPathBuilder(4);
                    guide.MoveTo(gx, plotY).LineTo(gx, baselineY);
                    layers.Add(ArcChartVectorHelper.CreateStrokeLayer(guide.Build(), w, h, token.Accent, 1f, opacity: 0.55f));
                }

                for (var s = 0; s < seriesList.Count; s++)
                {
                    var series = seriesList[s];
                    var vals = series.Values;
                    if (vals is null || vals.Count == 0) continue;

                    var color = ArcChartVectorHelper.ResolveSeriesColor(series, s, in token);
                    var isEmphasized = !hasHighlight || s == highlighted;
                    var lineOpacity = isEmphasized ? 1f : 0.28f;
                    var strokeW = isEmphasized ? token.SeriesStrokeWidth : MathF.Max(1.25f, token.SeriesStrokeWidth - 0.5f);

                    var pts = new (float X, float Y)[vals.Count];
                    for (var i = 0; i < vals.Count; i++)
                    {
                        var tx = vals.Count == 1 ? 0.5f : i / (float)(vals.Count - 1);
                        var ty = (float)((ArcChartVectorHelper.Sanitize(vals[i]) - minVal) / range);
                        pts[i] = (plotX + tx * plotW, baselineY - ty * plotH);
                    }

                    if (ShowArea && pts.Length >= 2)
                    {
                        var areaBuilder = new VectorPathBuilder(pts.Length + 4);
                        areaBuilder.MoveTo(pts[0].X, baselineY);
                        for (var i = 0; i < pts.Length; i++)
                        {
                            areaBuilder.LineTo(pts[i].X, pts[i].Y);
                        }
                        areaBuilder.LineTo(pts[^1].X, baselineY).Close();

                        var fillColor = ArcOklch.WithAlpha(color, token.IsDark ? 0.22 : 0.14);
                        layers.Add(ArcChartVectorHelper.CreateFillLayer(
                            areaBuilder.Build(),
                            w,
                            h,
                            fillColor,
                            opacity: lineOpacity));
                    }

                    var lineBuilder = new VectorPathBuilder(pts.Length + 2);
                    if (pts.Length == 1)
                    {
                        lineBuilder.MoveTo(pts[0].X - 1f, pts[0].Y).LineTo(pts[0].X + 1f, pts[0].Y);
                    }
                    else
                    {
                        lineBuilder.MoveTo(pts[0].X, pts[0].Y);
                        for (var i = 1; i < pts.Length; i++)
                        {
                            lineBuilder.LineTo(pts[i].X, pts[i].Y);
                        }
                    }
                    layers.Add(ArcChartVectorHelper.CreateStrokeLayer(lineBuilder.Build(), w, h, color, strokeW, lineOpacity));

                    // Point markers (batched per series)
                    if (pts.Length <= 36)
                    {
                        var markerBuilder = new VectorPathBuilder(pts.Length * 6);
                        var r = token.MarkerRadius;
                        for (var i = 0; i < pts.Length; i++)
                        {
                            ArcChartVectorHelper.AppendCircle(markerBuilder, pts[i].X, pts[i].Y, i == hoveredIdx ? r + 1.8f : r);
                        }
                        layers.Add(ArcChartVectorHelper.CreateFillLayer(
                            markerBuilder.Build(),
                            w,
                            h,
                            color,
                            strokeColor: token.Surface,
                            strokeWidth: 1.5f,
                            opacity: lineOpacity));
                    }
                    else if (hoveredIdx >= 0 && hoveredIdx < pts.Length)
                    {
                        var hMarker = new VectorPathBuilder(8);
                        ArcChartVectorHelper.AppendCircle(hMarker, pts[hoveredIdx].X, pts[hoveredIdx].Y, token.MarkerRadius + 1.5f);
                        layers.Add(ArcChartVectorHelper.CreateFillLayer(
                            hMarker.Build(),
                            w,
                            h,
                            color,
                            strokeColor: token.Surface,
                            strokeWidth: 1.5f,
                            opacity: lineOpacity));
                    }
                }
            }
        }

        VectorPathTable.For(arena).Set(arena, _canvasNode, new NodeVectorPathSpec(layers.ToArray()));
    }
}
