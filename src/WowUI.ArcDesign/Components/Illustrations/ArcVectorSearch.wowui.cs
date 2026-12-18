using System.Globalization;
using WowUI.Core;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.ArcDesign;

/// <summary>
/// Embedding vector-space nearest-neighbor retrieval illustration
/// (<c>ArcVectorSearch.wowui</c> + <c>ArcVectorSearch.wowui.cs</c>) rendering a latent coordinate grid,
/// semantic cluster hulls, corpus embedding points, a query star, search radius ring, and dashed k-NN distance rays via <see cref="VectorPathTable"/>.
/// </summary>
public partial class ArcVectorSearch
{
    private readonly record struct EmbeddingNode(float X, float Y, int Cluster);

    private const float QueryNormX = 0.48f;
    private const float QueryNormY = 0.46f;

    // Deterministic latent-space embedding corpus (18 points across 3 semantic clusters)
    private static readonly EmbeddingNode[] CorpusNodes =
    [
        // Cluster 0 (near query)
        new(0.41f, 0.36f, 0),
        new(0.56f, 0.39f, 0),
        new(0.44f, 0.58f, 0),
        new(0.58f, 0.54f, 0),
        new(0.37f, 0.49f, 0),
        new(0.51f, 0.28f, 0),
        // Cluster 1 (left-upper)
        new(0.16f, 0.26f, 1),
        new(0.24f, 0.20f, 1),
        new(0.20f, 0.37f, 1),
        new(0.13f, 0.42f, 1),
        new(0.28f, 0.32f, 1),
        new(0.19f, 0.68f, 1),
        // Cluster 2 (right-lower)
        new(0.76f, 0.24f, 2),
        new(0.84f, 0.34f, 2),
        new(0.79f, 0.54f, 2),
        new(0.86f, 0.68f, 2),
        new(0.72f, 0.75f, 2),
        new(0.64f, 0.80f, 2)
    ];

    private static readonly (float X, float Y, float RadiusScale, int SeriesSlot)[] ClusterHulls =
    [
        (0.48f, 0.45f, 0.22f, 0),
        (0.20f, 0.32f, 0.17f, 1),
        (0.78f, 0.56f, 0.21f, 2)
    ];

    private NodeId _canvasNode = NodeId.None;

    /// <summary>Mounted GPU vector canvas node.</summary>
    public NodeId CanvasNode => _canvasNode;

    /// <summary>Effective nearest-neighbor match count clamped to the corpus size.</summary>
    public int ClampedMatchCount => Math.Clamp(MatchCount, 0, CorpusNodes.Length);

    private float ResolvedWidth => ArcChartVectorHelper.SanitizeDimension(WidthPx, 360f, 120f);
    private float ResolvedHeight => ArcChartVectorHelper.SanitizeDimension(HeightPx, 190f, 84f);

    private string MatchBadgeText => string.Format(
        CultureInfo.InvariantCulture,
        "Top-{0} kNN",
        ClampedMatchCount);

    partial void OnBuilding(ref ComponentMountContext ctx, ref DisposableBag disposables)
    {
        AttachArena(ctx.Arena);
    }

    partial void OnBuilt(ref ComponentMountContext ctx, NodeId rootNode, ref DisposableBag disposables)
    {
        var arena = ctx.Arena;
        var pathNode = _canvasNode;
        var scheduler = ReactiveScheduler.Current;

        disposables.Add(new ReactiveEffect(() =>
        {
            _ = QueryLabel;
            _ = MatchCount;
            _ = WidthPx;
            _ = HeightPx;
            SyncVector(arena);
            SyncSemantics(arena, rootNode);
        }, scheduler));

        disposables.Add(SubscribeArenaTheme(arena, nextTheme =>
        {
            RecordTheme(in nextTheme);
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
        SyncVector(arena);
    }

    protected override void SyncSemantics(NodeArena arena, NodeId rootNode)
    {
        var name = string.IsNullOrWhiteSpace(QueryLabel) ? "Vector search illustration" : $"Vector search: {QueryLabel}";
        ApplyRootSemantics(arena, rootNode, role: SemanticsRole.Group, name: name, value: MatchBadgeText);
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
        var k = ClampedMatchCount;

        var layers = new List<VectorPathLayer>(12);

        // 1. Latent space canvas & coordinate grid
        var bgBuilder = new VectorPathBuilder(12);
        ArcChartVectorHelper.AppendRoundedRect(bgBuilder, 1f, 1f, w - 2f, h - 2f, token.RadiusControl);
        layers.Add(ArcChartVectorHelper.CreateFillLayer(bgBuilder.Build(), w, h, token.SurfaceMuted, token.BorderSubtle, 1f));

        const float pad = 12f;
        var plotW = MathF.Max(20f, w - pad * 2f);
        var plotH = MathF.Max(20f, h - pad * 2f);
        var minPlot = MathF.Min(plotW, plotH);

        var gridBuilder = new VectorPathBuilder(32);
        for (var c = 1; c < 8; c++)
        {
            var gx = pad + plotW * (c / 8f);
            gridBuilder.MoveTo(gx, pad).LineTo(gx, pad + plotH);
        }
        for (var r = 1; r < 5; r++)
        {
            var gy = pad + plotH * (r / 5f);
            gridBuilder.MoveTo(pad, gy).LineTo(pad + plotW, gy);
        }
        layers.Add(ArcChartVectorHelper.CreateStrokeLayer(gridBuilder.Build(), w, h, token.GridLine, 0.85f, opacity: 0.55f));

        // 2. Semantic cluster hulls
        for (var c = 0; c < ClusterHulls.Length; c++)
        {
            var hull = ClusterHulls[c];
            var hcx = pad + hull.X * plotW;
            var hcy = pad + hull.Y * plotH;
            var hr = minPlot * hull.RadiusScale;
            var col = token.ResolveSeriesColor(hull.SeriesSlot);
            var hullPath = VectorPath.CreateCircleArc(hcx, hcy, hr, 0f, 360f);
            layers.Add(ArcChartVectorHelper.CreateFillLayer(
                hullPath,
                w,
                h,
                ArcOklch.WithAlpha(col, token.IsDark ? 0.14 : 0.10),
                strokeColor: ArcOklch.WithAlpha(col, 0.30),
                strokeWidth: 1f));
        }

        // 3. Rank corpus nodes by Euclidean distance to query
        var qx = pad + QueryNormX * plotW;
        var qy = pad + QueryNormY * plotH;
        var ranked = new (int Index, float X, float Y, float Dist)[CorpusNodes.Length];
        for (var i = 0; i < CorpusNodes.Length; i++)
        {
            var px = pad + CorpusNodes[i].X * plotW;
            var py = pad + CorpusNodes[i].Y * plotH;
            var dx = px - qx;
            var dy = py - qy;
            ranked[i] = (i, px, py, MathF.Sqrt(dx * dx + dy * dy));
        }
        Array.Sort(ranked, static (a, b) => a.Dist.CompareTo(b.Dist));

        // 4. Retrieval search radius ring around top-K boundary
        if (k > 0)
        {
            var boundaryR = MathF.Max(14f, ranked[k - 1].Dist + 8f);
            var ringPath = VectorPath.CreateCircleArc(qx, qy, boundaryR, 0f, 360f);
            layers.Add(ArcChartVectorHelper.CreateStrokeLayer(
                ringPath,
                w,
                h,
                ArcOklch.WithAlpha(token.Accent, 0.55),
                1.25f));
        }

        // 5. Dashed distance rays from query to top-K nearest neighbors
        if (k > 0)
        {
            var rayBuilder = new VectorPathBuilder(k * 12);
            for (var i = 0; i < k; i++)
            {
                ArcChartVectorHelper.AppendDashedLine(rayBuilder, qx, qy, ranked[i].X, ranked[i].Y, 3.5f, 3f);
            }
            layers.Add(ArcChartVectorHelper.CreateStrokeLayer(rayBuilder.Build(), w, h, token.Accent, 1.35f, opacity: 0.85f));
        }

        // 6. Non-matching corpus nodes (muted)
        if (k < ranked.Length)
        {
            var otherBuilder = new VectorPathBuilder((ranked.Length - k) * 6);
            for (var i = k; i < ranked.Length; i++)
            {
                ArcChartVectorHelper.AppendCircle(otherBuilder, ranked[i].X, ranked[i].Y, 3.2f);
            }
            layers.Add(ArcChartVectorHelper.CreateFillLayer(otherBuilder.Build(), w, h, token.TextMuted, opacity: 0.55f));
        }

        // 7. Top-K matched neighbor nodes + soft halo
        if (k > 0)
        {
            var haloBuilder = new VectorPathBuilder(k * 6);
            var matchBuilder = new VectorPathBuilder(k * 6);
            for (var i = 0; i < k; i++)
            {
                ArcChartVectorHelper.AppendCircle(haloBuilder, ranked[i].X, ranked[i].Y, 7.5f);
                ArcChartVectorHelper.AppendCircle(matchBuilder, ranked[i].X, ranked[i].Y, 4.2f);
            }
            layers.Add(ArcChartVectorHelper.CreateFillLayer(
                haloBuilder.Build(),
                w,
                h,
                ArcOklch.WithAlpha(token.Series1, token.IsDark ? 0.28 : 0.20)));
            layers.Add(ArcChartVectorHelper.CreateFillLayer(
                matchBuilder.Build(),
                w,
                h,
                token.Series1,
                strokeColor: token.Surface,
                strokeWidth: 1.5f));
        }

        // 8. Query star vector
        var starBuilder = new VectorPathBuilder(12);
        ArcChartVectorHelper.AppendStar(starBuilder, qx, qy, outerRadius: 9f, innerRadius: 4.2f, points: 5);
        layers.Add(ArcChartVectorHelper.CreateFillLayer(
            starBuilder.Build(),
            w,
            h,
            token.AccentStrong,
            strokeColor: token.Surface,
            strokeWidth: 1.5f));

        VectorPathTable.For(arena).Set(arena, _canvasNode, new NodeVectorPathSpec(layers.ToArray()));
    }
}
