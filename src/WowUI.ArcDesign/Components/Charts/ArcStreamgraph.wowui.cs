using System.Globalization;
using WowUI.Core;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.ArcDesign;

/// <summary>
/// Centered stacked area streamgraph (<c>ArcStreamgraph.wowui</c> + <c>ArcStreamgraph.wowui.cs</c>)
/// rendering flowing symmetric silhouette ribbons via smooth cubic Bezier splines on <see cref="VectorPathTable"/>.
/// </summary>
public partial class ArcStreamgraph
{
    private readonly ArcScopedState<int> _hoveredSeries = new(-1);
    private readonly ArcScopedState<int> _themeRevision = new(0);
    private readonly ArcChartHoverTooltipHost _tooltip = new();
    private NodeId _canvasNode = NodeId.None;
    private uint _lastThemeHash;

    /// <summary>Mounted GPU vector canvas node.</summary>
    public NodeId CanvasNode => _canvasNode;

    /// <summary>Currently hovered stream series index, or <c>-1</c>.</summary>
    public int HoveredSeriesIndex => _hoveredSeries.Value;

    /// <summary>Active floating hover tooltip payload, or <see langword="null"/> when hidden.</summary>
    public ArcChartTooltipInfo? HoveredTooltip => _tooltip.Current;

    private float ResolvedWidth => ArcChartVectorHelper.SanitizeDimension(WidthPx, 320f, 48f);
    private float ResolvedHeight => ArcChartVectorHelper.SanitizeDimension(HeightPx, 180f, 48f);

    internal IReadOnlyList<ArcChartLegendItem> LegendItems
    {
        get
        {
            _ = _themeRevision.Value;
            var list = Series;
            if (list is null || list.Count == 0) return Array.Empty<ArcChartLegendItem>();

            var token = ResolveCurrentChartToken();
            var items = new ArcChartLegendItem[list.Count];
            for (var i = 0; i < list.Count; i++)
            {
                items[i] = new ArcChartLegendItem(
                    Index: i,
                    Label: list[i].Name,
                    ValueText: string.Empty,
                    SwatchColor: ArcChartVectorHelper.ResolveSeriesColor(list[i], i, in token),
                    Selected: false);
            }
            return items;
        }
    }

    partial void OnBuilding(ref ComponentMountContext ctx, ref DisposableBag disposables)
    {
        AttachArena(ctx.Arena);
        _hoveredSeries.Attach(ref disposables);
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
            _ = _hoveredSeries.Value;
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
        var name = string.IsNullOrWhiteSpace(Title) ? "Streamgraph" : Title;
        ApplyRootSemantics(
            arena,
            rootNode,
            role: SemanticsRole.Group,
            name: name,
            value: string.Format(CultureInfo.InvariantCulture, "{0} streams", count));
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

        const float padX = 8f;
        const float padY = 10f;
        var w = ResolvedWidth;
        var h = ResolvedHeight;
        var plotW = MathF.Max(12f, w - padX * 2f);
        var plotH = MathF.Max(12f, h - padY * 2f);
        if (lx < padX || lx > padX + plotW || ly < padY || ly > padY + plotH)
        {
            HandleCanvasPointerLeave();
            return;
        }

        var maxPoints = 0;
        for (var s = 0; s < list.Count; s++)
        {
            var c = list[s].Values?.Count ?? 0;
            if (c > maxPoints) maxPoints = c;
        }
        if (maxPoints == 0)
        {
            HandleCanvasPointerLeave();
            return;
        }

        var sampleCount = Math.Max(2, maxPoints);
        var maxTotal = 0.0;
        for (var j = 0; j < sampleCount; j++)
        {
            var colSum = 0.0;
            for (var s = 0; s < list.Count; s++) colSum += SampleSeries(list[s].Values, j);
            if (colSum > maxTotal) maxTotal = colSum;
        }
        if (maxTotal <= 1e-9) maxTotal = 1.0;

        var u = Math.Clamp((lx - padX) / plotW, 0f, 1f) * (sampleCount - 1);
        var j0 = Math.Clamp((int)MathF.Floor(u), 0, sampleCount - 1);
        var j1 = Math.Clamp(j0 + 1, 0, sampleCount - 1);
        var frac = u - j0;
        var colIdx = (int)MathF.Round(u);

        var totalAtX = 0.0;
        var seriesVals = new double[list.Count];
        for (var s = 0; s < list.Count; s++)
        {
            var v0 = SampleSeries(list[s].Values, j0);
            var v1 = SampleSeries(list[s].Values, j1);
            seriesVals[s] = v0 + (v1 - v0) * frac;
            totalAtX += seriesVals[s];
        }

        var midY = padY + plotH * 0.5f;
        var yScale = (plotH * 0.90f) / (float)maxTotal;
        var cursorY = midY - (float)totalAtX * yScale * 0.5f;
        var hitSeries = -1;
        for (var s = 0; s < list.Count; s++)
        {
            var yNext = cursorY + (float)seriesVals[s] * yScale;
            if (ly >= cursorY && ly <= yNext)
            {
                hitSeries = s;
                break;
            }
            cursorY = yNext;
        }

        if (_hoveredSeries.Peek() != hitSeries)
        {
            _hoveredSeries.Value = hitSeries;
        }

        var token = ResolveCurrentChartToken();
        var rows = new List<ArcChartTooltipItem>(list.Count);
        for (var s = 0; s < list.Count; s++)
        {
            var v = SampleSeries(list[s].Values, colIdx);
            var color = ArcChartVectorHelper.ResolveSeriesColor(list[s], s, in token);
            rows.Add(new ArcChartTooltipItem(list[s].Name, ArcChartVectorHelper.FormatCompact(v), color));
        }

        var title = hitSeries >= 0 ? list[hitSeries].Name : (!string.IsNullOrWhiteSpace(Title) ? Title : "Stream");
        var info = new ArcChartTooltipInfo(
            Title: title,
            Subtitle: string.Format(CultureInfo.InvariantCulture, "Slice #{0} · Total {1}", colIdx + 1, ArcChartVectorHelper.FormatCompact(totalAtX)),
            Items: rows,
            ViewportX: evt.PointerX,
            ViewportY: evt.PointerY);
        _tooltip.Show(arena, RootNode, in token, info);
    }

    private void HandleCanvasPointerLeave()
    {
        if (_hoveredSeries.Peek() != -1)
        {
            _hoveredSeries.Value = -1;
        }
        _tooltip.Hide();
    }

    private void SyncVector(NodeArena arena)
    {
        if (_canvasNode.IsNone || !arena.IsAlive(_canvasNode)) return;

        var w = ResolvedWidth;
        var h = ResolvedHeight;
        var token = ResolveCurrentChartToken();
        const float padX = 8f;
        const float padY = 10f;
        var plotW = MathF.Max(12f, w - padX * 2f);
        var plotH = MathF.Max(12f, h - padY * 2f);
        var midY = padY + plotH * 0.5f;

        var list = Series;
        if (list is null || list.Count == 0)
        {
            var centerLine = new VectorPathBuilder(4);
            centerLine.MoveTo(padX, midY).LineTo(padX + plotW, midY);
            var emptyLayer = ArcChartVectorHelper.CreateStrokeLayer(centerLine.Build(), w, h, token.GridLine, 1f);
            VectorPathTable.For(arena).SetLayer(arena, _canvasNode, in emptyLayer);
            return;
        }

        var maxPoints = 0;
        for (var s = 0; s < list.Count; s++)
        {
            var c = list[s].Values?.Count ?? 0;
            if (c > maxPoints) maxPoints = c;
        }

        if (maxPoints == 0)
        {
            var centerLine = new VectorPathBuilder(4);
            centerLine.MoveTo(padX, midY).LineTo(padX + plotW, midY);
            var emptyLayer = ArcChartVectorHelper.CreateStrokeLayer(centerLine.Build(), w, h, token.GridLine, 1f);
            VectorPathTable.For(arena).SetLayer(arena, _canvasNode, in emptyLayer);
            return;
        }

        var sampleCount = Math.Max(2, maxPoints);
        var totals = new double[sampleCount];
        var maxTotal = 0.0;

        for (var j = 0; j < sampleCount; j++)
        {
            var colSum = 0.0;
            for (var s = 0; s < list.Count; s++)
            {
                colSum += SampleSeries(list[s].Values, j);
            }
            totals[j] = colSum;
            if (colSum > maxTotal) maxTotal = colSum;
        }

        if (maxTotal <= 1e-9) maxTotal = 1.0;
        var yScale = (plotH * 0.90f) / (float)maxTotal;

        var runningY = new float[sampleCount];
        for (var j = 0; j < sampleCount; j++)
        {
            runningY[j] = midY - (float)totals[j] * yScale * 0.5f;
        }

        var layers = new List<VectorPathLayer>(list.Count + 1);

        // Subtle centerline reference
        var refBuilder = new VectorPathBuilder(12);
        ArcChartVectorHelper.AppendDashedLine(refBuilder, padX, midY, padX + plotW, midY, 4f, 4f);
        layers.Add(ArcChartVectorHelper.CreateStrokeLayer(refBuilder.Build(), w, h, token.GridLine, 1f, opacity: 0.55f));

        var upper = new (float X, float Y)[sampleCount];
        var lowerRev = new (float X, float Y)[sampleCount];

        var hoveredSeries = _hoveredSeries.Value;
        var hasHover = hoveredSeries >= 0 && hoveredSeries < list.Count;

        for (var s = 0; s < list.Count; s++)
        {
            for (var j = 0; j < sampleCount; j++)
            {
                var x = padX + (j / (float)(sampleCount - 1)) * plotW;
                var y0 = runningY[j];
                var thickness = (float)SampleSeries(list[s].Values, j) * yScale;
                var y1 = y0 + thickness;
                runningY[j] = y1;

                upper[j] = (x, y0);
                lowerRev[sampleCount - 1 - j] = (x, y1);
            }

            var color = ArcChartVectorHelper.ResolveSeriesColor(list[s], s, in token);
            var builder = new VectorPathBuilder(sampleCount * 2 + 6);
            ArcChartVectorHelper.AppendSmoothSpline(builder, upper, moveToFirst: true, tension: 0.18f);
            builder.LineTo(lowerRev[0].X, lowerRev[0].Y);
            ArcChartVectorHelper.AppendSmoothSpline(builder, lowerRev, moveToFirst: false, tension: 0.18f);
            builder.Close();

            var isEmphasized = !hasHover || s == hoveredSeries;
            layers.Add(ArcChartVectorHelper.CreateFillLayer(
                builder.Build(),
                w,
                h,
                color,
                strokeColor: s == hoveredSeries ? token.Foreground : ArcOklch.WithAlpha(token.Surface, 0.55),
                strokeWidth: s == hoveredSeries ? 1.25f : 0.75f,
                opacity: isEmphasized ? 0.94f : 0.36f));
        }

        VectorPathTable.For(arena).Set(arena, _canvasNode, new NodeVectorPathSpec(layers.ToArray()));
    }

    private static double SampleSeries(IReadOnlyList<double>? values, int index)
    {
        if (values is null || values.Count == 0) return 0.0;
        var clamped = index < values.Count ? index : values.Count - 1;
        return Math.Max(0.0, ArcChartVectorHelper.Sanitize(values[clamped]));
    }
}
