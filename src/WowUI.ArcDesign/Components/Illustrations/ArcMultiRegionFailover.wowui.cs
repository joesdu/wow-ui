using WowUI.Core;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.ArcDesign;

/// <summary>
/// Interactive multi-region active/failover topology vector illustration
/// (<c>ArcMultiRegionFailover.wowui</c> + <c>ArcMultiRegionFailover.wowui.cs</c>)
/// rendering global edge routing, primary/secondary region clusters, replication links, and dynamic fault rerouting via <see cref="VectorPathTable"/>.
/// </summary>
public partial class ArcMultiRegionFailover
{
    private NodeId _canvasNode = NodeId.None;

    /// <summary>Mounted GPU vector canvas node.</summary>
    public NodeId CanvasNode => _canvasNode;

    private float ResolvedWidth => ArcChartVectorHelper.SanitizeDimension(WidthPx, 360f, 140f);
    private float ResolvedHeight => ArcChartVectorHelper.SanitizeDimension(HeightPx, 170f, 84f);

    private string ActiveRouteSummary => FailedOver
        ? $"Failed over -> {SecondaryRegion}"
        : $"Routing -> {PrimaryRegion}";

    /// <summary>Toggles <see cref="FailedOver"/> state between primary active and secondary failover, returning the updated state.</summary>
    public bool ToggleFailover()
    {
        var next = !FailedOver;
        FailedOver = next;
        return next;
    }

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
            _ = PrimaryRegion;
            _ = SecondaryRegion;
            _ = FailedOver;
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
        ApplyRootSemantics(
            arena,
            rootNode,
            role: SemanticsRole.Group,
            name: "Multi-region failover topology",
            value: ActiveRouteSummary);
    }

    private void HandleToggleClick() => _ = ToggleFailover();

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
        var failed = FailedOver;

        var layers = new List<VectorPathLayer>(12);

        // Backdrop
        var bgBuilder = new VectorPathBuilder(12);
        ArcChartVectorHelper.AppendRoundedRect(bgBuilder, 1f, 1f, w - 2f, h - 2f, token.RadiusControl);
        layers.Add(ArcChartVectorHelper.CreateFillLayer(bgBuilder.Build(), w, h, token.SurfaceMuted, token.BorderSubtle, 1f));

        // Coordinates
        var edgeCx = w * 0.5f;
        var edgeCy = h * 0.21f;
        var edgeR = Math.Clamp(MathF.Min(w, h) * 0.11f, 13f, 20f);

        var cardW = Math.Clamp(w * 0.30f, 84f, 122f);
        var cardH = Math.Clamp(h * 0.34f, 44f, 62f);
        var cardY = h - cardH - h * 0.12f;
        var priX = w * 0.09f;
        var secX = w - w * 0.09f - cardW;
        var priCx = priX + cardW * 0.5f;
        var secCx = secX + cardW * 0.5f;

        // Replication dashed link between Primary and Secondary
        var replY = cardY + cardH * 0.5f;
        var replBuilder = new VectorPathBuilder(20);
        ArcChartVectorHelper.AppendDashedLine(replBuilder, priX + cardW + 6f, replY, secX - 6f, replY, 4f, 3.5f);
        layers.Add(ArcChartVectorHelper.CreateStrokeLayer(
            replBuilder.Build(),
            w,
            h,
            failed ? token.BorderStrong : token.Info,
            1.5f,
            opacity: failed ? 0.55f : 0.85f));

        // Edge -> Primary route
        var priRouteStartX = edgeCx - edgeR * 0.72f;
        var priRouteStartY = edgeCy + edgeR * 0.65f;
        var priRouteEndY = cardY - 3f;

        if (!failed)
        {
            var activeRoute = new VectorPathBuilder(8);
            activeRoute.MoveTo(priRouteStartX, priRouteStartY)
                .QuadTo(priCx, edgeCy + (cardY - edgeCy) * 0.42f, priCx, priRouteEndY);
            layers.Add(ArcChartVectorHelper.CreateStrokeLayer(activeRoute.Build(), w, h, token.Success, 2.5f));

            var arrow = new VectorPathBuilder(6);
            ArcChartVectorHelper.AppendArrowHead(arrow, priCx, priRouteEndY + 1f, 0f, 1f, 6f);
            layers.Add(ArcChartVectorHelper.CreateFillLayer(arrow.Build(), w, h, token.Success));

            // Standby route Edge -> Secondary
            var secRoute = new VectorPathBuilder(16);
            ArcChartVectorHelper.AppendDashedLine(secRoute, edgeCx + edgeR * 0.72f, priRouteStartY, secCx, priRouteEndY, 4f, 4f);
            layers.Add(ArcChartVectorHelper.CreateStrokeLayer(secRoute.Build(), w, h, token.BorderStrong, 1.5f, opacity: 0.7f));
        }
        else
        {
            // Faulted Edge -> Primary route + red X fault badge
            var brokenRoute = new VectorPathBuilder(16);
            ArcChartVectorHelper.AppendDashedLine(brokenRoute, priRouteStartX, priRouteStartY, priCx, priRouteEndY, 4f, 4f);
            layers.Add(ArcChartVectorHelper.CreateStrokeLayer(brokenRoute.Build(), w, h, token.Danger, 1.75f, opacity: 0.8f));

            var faultX = (priRouteStartX + priCx) * 0.5f;
            var faultY = (priRouteStartY + priRouteEndY) * 0.5f;
            var crossBuilder = new VectorPathBuilder(8);
            crossBuilder.MoveTo(faultX - 5f, faultY - 5f).LineTo(faultX + 5f, faultY + 5f)
                .MoveTo(faultX + 5f, faultY - 5f).LineTo(faultX - 5f, faultY + 5f);
            layers.Add(ArcChartVectorHelper.CreateStrokeLayer(crossBuilder.Build(), w, h, token.Danger, 2.25f));

            // Promoted Edge -> Secondary route
            var failoverRoute = new VectorPathBuilder(8);
            failoverRoute.MoveTo(edgeCx + edgeR * 0.72f, priRouteStartY)
                .QuadTo(secCx, edgeCy + (cardY - edgeCy) * 0.42f, secCx, priRouteEndY);
            layers.Add(ArcChartVectorHelper.CreateStrokeLayer(failoverRoute.Build(), w, h, token.Success, 2.75f));

            var arrow = new VectorPathBuilder(6);
            ArcChartVectorHelper.AppendArrowHead(arrow, secCx, priRouteEndY + 1f, 0f, 1f, 6f);
            layers.Add(ArcChartVectorHelper.CreateFillLayer(arrow.Build(), w, h, token.Success));
        }

        // Global edge router node
        var edgeOuter = new VectorPathBuilder(12);
        ArcChartVectorHelper.AppendCircle(edgeOuter, edgeCx, edgeCy, edgeR);
        layers.Add(ArcChartVectorHelper.CreateFillLayer(edgeOuter.Build(), w, h, token.Surface, token.Accent, 1.75f));

        var edgeInner = new VectorPathBuilder(12);
        ArcChartVectorHelper.AppendCircle(edgeInner, edgeCx, edgeCy, edgeR * 0.42f);
        layers.Add(ArcChartVectorHelper.CreateFillLayer(edgeInner.Build(), w, h, token.Accent));

        // Primary region cluster card
        var priColor = failed ? token.Danger : token.Success;
        var priBg = failed ? token.DangerSubtle : token.Surface;
        var priCard = new VectorPathBuilder(12);
        ArcChartVectorHelper.AppendRoundedRect(priCard, priX, cardY, cardW, cardH, token.RadiusPanel);
        layers.Add(ArcChartVectorHelper.CreateFillLayer(priCard.Build(), w, h, priBg, priColor, 1.75f));
        AppendRegionRackDetail(layers, priX, cardY, cardW, cardH, w, h, priColor, token.TextMuted);

        // Secondary region cluster card
        var secColor = failed ? token.Success : token.Info;
        var secBg = failed ? token.SuccessSubtle : token.Surface;
        var secCard = new VectorPathBuilder(12);
        ArcChartVectorHelper.AppendRoundedRect(secCard, secX, cardY, cardW, cardH, token.RadiusPanel);
        layers.Add(ArcChartVectorHelper.CreateFillLayer(secCard.Build(), w, h, secBg, secColor, failed ? 2f : 1.25f));
        AppendRegionRackDetail(layers, secX, cardY, cardW, cardH, w, h, secColor, token.TextMuted);

        VectorPathTable.For(arena).Set(arena, _canvasNode, new NodeVectorPathSpec(layers.ToArray()));
    }

    private static void AppendRegionRackDetail(
        List<VectorPathLayer> layers,
        float x,
        float y,
        float cardW,
        float cardH,
        float vbW,
        float vbH,
        ColorRgba statusColor,
        ColorRgba barColor)
    {
        var dot = new VectorPathBuilder(8);
        ArcChartVectorHelper.AppendCircle(dot, x + 13f, y + cardH * 0.5f, 4.5f);
        layers.Add(ArcChartVectorHelper.CreateFillLayer(dot.Build(), vbW, vbH, statusColor));

        var bars = new VectorPathBuilder(12);
        var bx1 = x + 25f;
        var bx2 = x + cardW - 12f;
        if (bx2 > bx1 + 4f)
        {
            bars.MoveTo(bx1, y + cardH * 0.32f).LineTo(bx2, y + cardH * 0.32f)
                .MoveTo(bx1, y + cardH * 0.50f).LineTo(bx2 - 8f, y + cardH * 0.50f)
                .MoveTo(bx1, y + cardH * 0.68f).LineTo(bx2 - 4f, y + cardH * 0.68f);
            layers.Add(ArcChartVectorHelper.CreateStrokeLayer(bars.Build(), vbW, vbH, barColor, 2f));
        }
    }
}
