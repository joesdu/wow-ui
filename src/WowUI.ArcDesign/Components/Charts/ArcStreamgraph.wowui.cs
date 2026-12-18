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
    private readonly ArcScopedState<int> _themeRevision = new(0);
    private NodeId _canvasNode = NodeId.None;
    private uint _lastThemeHash;

    /// <summary>Mounted GPU vector canvas node.</summary>
    public NodeId CanvasNode => _canvasNode;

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

            layers.Add(ArcChartVectorHelper.CreateFillLayer(
                builder.Build(),
                w,
                h,
                color,
                strokeColor: ArcOklch.WithAlpha(token.Surface, 0.55),
                strokeWidth: 0.75f,
                opacity: 0.90f));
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
