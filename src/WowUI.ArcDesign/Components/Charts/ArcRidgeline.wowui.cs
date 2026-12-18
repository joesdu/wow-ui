using System.Globalization;
using WowUI.Core;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.ArcDesign;

/// <summary>
/// Stacked overlapping ridgeline distribution chart (<c>ArcRidgeline.wowui</c> + <c>ArcRidgeline.wowui.cs</c>)
/// drawing smooth cubic Bezier density profiles with back-to-front occlusion via <see cref="VectorPathTable"/>.
/// </summary>
public partial class ArcRidgeline
{
    private readonly ArcScopedState<int> _themeRevision = new(0);
    private NodeId _canvasNode = NodeId.None;
    private uint _lastThemeHash;

    /// <summary>Mounted GPU vector canvas node.</summary>
    public NodeId CanvasNode => _canvasNode;

    private float ResolvedWidth => ArcChartVectorHelper.SanitizeDimension(WidthPx, 320f, 48f);
    private float ResolvedHeight => ArcChartVectorHelper.SanitizeDimension(HeightPx, 200f, 48f);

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
            _ = Series;
            _ = WidthPx;
            _ = HeightPx;
            _ = OverlapRatio;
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
        ApplyRootSemantics(
            arena,
            rootNode,
            role: SemanticsRole.Group,
            name: "Ridgeline chart",
            value: string.Format(CultureInfo.InvariantCulture, "{0} distributions", count));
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
        var list = Series;
        if (list is null || list.Count == 0)
        {
            var baseBuilder = new VectorPathBuilder(4);
            baseBuilder.MoveTo(10f, h - 12f).LineTo(w - 10f, h - 12f);
            var emptyLayer = ArcChartVectorHelper.CreateStrokeLayer(baseBuilder.Build(), w, h, token.AxisLine, 1f);
            VectorPathTable.For(arena).SetLayer(arena, _canvasNode, in emptyLayer);
            return;
        }

        const float padX = 10f;
        const float padTop = 14f;
        const float padBottom = 10f;
        var plotW = MathF.Max(12f, w - padX * 2f);
        var plotH = MathF.Max(16f, h - padTop - padBottom);
        var overlap = float.IsFinite(OverlapRatio) ? Math.Clamp(OverlapRatio, 0f, 0.75f) : 0.35f;

        var globalMax = 0.0;
        for (var s = 0; s < list.Count; s++)
        {
            var vals = list[s].Values;
            if (vals is null) continue;
            for (var i = 0; i < vals.Count; i++)
            {
                var v = Math.Max(0.0, ArcChartVectorHelper.Sanitize(vals[i]));
                if (v > globalMax) globalMax = v;
            }
        }
        if (globalMax <= 1e-9) globalMax = 1.0;

        var count = list.Count;
        var denom = count + overlap;
        var rowStep = plotH / MathF.Max(1f, denom);
        var ridgeMaxH = rowStep * (1f + overlap);

        var layers = new List<VectorPathLayer>(count * 3);

        // Draw back-to-front (top ridge first, bottom ridge last for crisp occlusion)
        for (var s = 0; s < count; s++)
        {
            var baselineY = padTop + ridgeMaxH + s * rowStep;
            if (baselineY > h - padBottom) baselineY = h - padBottom;

            var color = ArcChartVectorHelper.ResolveSeriesColor(list[s], s, in token);
            var fillColor = ArcOklch.MixOklab(token.Surface, color, token.IsDark ? 0.34 : 0.24);
            var vals = list[s].Values;

            var baseLine = new VectorPathBuilder(4);
            baseLine.MoveTo(padX, baselineY).LineTo(padX + plotW, baselineY);
            layers.Add(ArcChartVectorHelper.CreateStrokeLayer(baseLine.Build(), w, h, token.GridLine, 1f));

            if (vals is null || vals.Count < 2) continue;

            var pts = new (float X, float Y)[vals.Count];
            for (var i = 0; i < vals.Count; i++)
            {
                var tx = i / (float)(vals.Count - 1);
                var norm = Math.Max(0.0, ArcChartVectorHelper.Sanitize(vals[i])) / globalMax;
                pts[i] = (padX + tx * plotW, baselineY - (float)norm * ridgeMaxH);
            }

            var fillBuilder = new VectorPathBuilder(pts.Length + 6);
            fillBuilder.MoveTo(pts[0].X, baselineY);
            ArcChartVectorHelper.AppendSmoothSpline(fillBuilder, pts, moveToFirst: false, tension: 0.18f);
            fillBuilder.LineTo(pts[^1].X, baselineY).Close();
            layers.Add(ArcChartVectorHelper.CreateFillLayer(fillBuilder.Build(), w, h, fillColor));

            var strokeBuilder = new VectorPathBuilder(pts.Length + 4);
            ArcChartVectorHelper.AppendSmoothSpline(strokeBuilder, pts, moveToFirst: true, tension: 0.18f);
            layers.Add(ArcChartVectorHelper.CreateStrokeLayer(strokeBuilder.Build(), w, h, color, token.SeriesStrokeWidth));
        }

        VectorPathTable.For(arena).Set(arena, _canvasNode, new NodeVectorPathSpec(layers.ToArray()));
    }
}
