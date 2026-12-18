using WowUI.Core;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.ArcDesign;

/// <summary>
/// Native GPU vector data pipeline illustration (<c>ArcDataFlow.wowui</c> + <c>ArcDataFlow.wowui.cs</c>)
/// depicting multi-source ingestion, central transformation hub, curved Bezier pipes, and accent packets via <see cref="VectorPathTable"/>.
/// </summary>
public partial class ArcDataFlow
{
    private static readonly KeyframeAnimation PulseKeyframes = new(
        "arc-data-flow-pulse",
        [
            new KeyframeStop(0f) { Opacity = 0.88f },
            new KeyframeStop(0.5f) { Opacity = 1.0f },
            new KeyframeStop(1f) { Opacity = 0.88f }
        ]);

    private readonly ArcScopedState<float> _packetPhase = new(0.35f);
    private NodeId _canvasNode = NodeId.None;

    /// <summary>Optional <see cref="AnimationController"/> driving subtle live pipeline pulse.</summary>
    public AnimationController? Animations { get; set; }

    /// <summary>Mounted GPU vector canvas node.</summary>
    public NodeId CanvasNode => _canvasNode;

    /// <summary>Normalized packet position phase along the pipeline splines in <c>[0, 1)</c>.</summary>
    public float PacketPhase => _packetPhase.Value;

    private float ResolvedWidth => ArcChartVectorHelper.SanitizeDimension(WidthPx, 360f, 120f);
    private float ResolvedHeight => ArcChartVectorHelper.SanitizeDimension(HeightPx, 160f, 72f);

    /// <summary>Advances packet positions along the connecting Bezier pipes by <paramref name="delta"/>.</summary>
    public float AdvancePhase(float delta)
    {
        if (!float.IsFinite(delta)) return _packetPhase.Peek();
        var next = (_packetPhase.Peek() + delta) % 1f;
        if (next < 0f) next += 1f;
        _packetPhase.Value = next;
        return next;
    }

    partial void OnBuilding(ref ComponentMountContext ctx, ref DisposableBag disposables)
    {
        AttachArena(ctx.Arena);
        _packetPhase.Attach(ref disposables);
    }

    partial void OnBuilt(ref ComponentMountContext ctx, NodeId rootNode, ref DisposableBag disposables)
    {
        var arena = ctx.Arena;
        var pathNode = _canvasNode;
        var scheduler = ReactiveScheduler.Current;

        disposables.Add(new ReactiveEffect(() =>
        {
            _ = Title;
            _ = Subtitle;
            _ = WidthPx;
            _ = HeightPx;
            _ = Animated;
            _ = _packetPhase.Value;
            SyncVector(arena);
            SyncPulseAnimation(arena, pathNode);
            SyncSemantics(arena, rootNode);
        }, scheduler));

        disposables.Add(SubscribeArenaTheme(arena, nextTheme =>
        {
            RecordTheme(in nextTheme);
            SyncVector(arena);
            SyncPulseAnimation(arena, pathNode);
        }));

        disposables.Add(new ActionDisposable(() =>
        {
            var controller = Animations ?? StyleResolver.GetAnimationController(arena);
            if (!pathNode.IsNone)
            {
                controller?.CancelAnimation(pathNode, PulseKeyframes.Name);
            }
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
        SyncPulseAnimation(arena, _canvasNode);
    }

    protected override void SyncSemantics(NodeArena arena, NodeId rootNode)
    {
        var name = string.IsNullOrWhiteSpace(Title) ? "Data flow illustration" : Title;
        var value = Animated ? "Live data pipeline" : "Paused data pipeline";
        ApplyRootSemantics(arena, rootNode, role: SemanticsRole.Group, name: name, value: value);
    }

    private ArcChartToken ResolveCurrentChartToken()
    {
        var theme = CurrentTheme;
        var cfg = Config ?? ResolveAmbientThemeContext()?.Provider;
        return ArcChartToken.FromTheme(in theme, cfg, out _);
    }

    private void SyncPulseAnimation(NodeArena arena, NodeId node)
    {
        var controller = Animations ?? StyleResolver.GetAnimationController(arena);
        if (controller is null || node.IsNone || !arena.IsAlive(node)) return;

        if (Animated && CurrentTheme.Alias.Map.Seed.Motion)
        {
            var spec = new AnimationSpec(
                PulseKeyframes.Name,
                durationMs: 2200f,
                delayMs: 0f,
                easing: CssEasing.EaseInOut,
                iterationCount: float.PositiveInfinity);
            controller.StartAnimation(arena, node, PulseKeyframes, spec);
        }
        else
        {
            controller.CancelAnimation(node, PulseKeyframes.Name);
        }
    }

    private void SyncVector(NodeArena arena)
    {
        if (_canvasNode.IsNone || !arena.IsAlive(_canvasNode)) return;

        var w = ResolvedWidth;
        var h = ResolvedHeight;
        var token = ResolveCurrentChartToken();
        var phase = _packetPhase.Peek();

        var layers = new List<VectorPathLayer>(10);

        // 1. Subtle blueprint backdrop
        var bgBuilder = new VectorPathBuilder(12);
        ArcChartVectorHelper.AppendRoundedRect(bgBuilder, 1f, 1f, w - 2f, h - 2f, token.RadiusControl);
        layers.Add(ArcChartVectorHelper.CreateFillLayer(bgBuilder.Build(), w, h, token.SurfaceMuted, token.BorderSubtle, 1f));

        var gridBuilder = new VectorPathBuilder(24);
        for (var i = 1; i <= 5; i++)
        {
            var gx = w * (i / 6f);
            gridBuilder.MoveTo(gx, 6f).LineTo(gx, h - 6f);
        }
        for (var j = 1; j <= 2; j++)
        {
            var gy = h * (j / 3f);
            gridBuilder.MoveTo(6f, gy).LineTo(w - 6f, gy);
        }
        layers.Add(ArcChartVectorHelper.CreateStrokeLayer(gridBuilder.Build(), w, h, token.GridLine, 0.75f, opacity: 0.45f));

        // Layout coordinates
        var nodeW = Math.Clamp(w * 0.17f, 44f, 68f);
        var nodeH = Math.Clamp(h * 0.28f, 28f, 44f);
        var hubW = Math.Clamp(w * 0.21f, 54f, 82f);
        var hubH = Math.Clamp(h * 0.40f, 40f, 64f);

        var leftX = w * 0.06f;
        var rightX = w - w * 0.06f - nodeW;
        var hubX = (w - hubW) * 0.5f;
        var topY = h * 0.14f;
        var botY = h - h * 0.14f - nodeH;
        var midY = h * 0.5f;
        var hubY = midY - hubH * 0.5f;

        var srcOutX = leftX + nodeW;
        var srcTopY = topY + nodeH * 0.5f;
        var srcBotY = botY + nodeH * 0.5f;
        var hubInX = hubX;
        var hubOutX = hubX + hubW;
        var sinkInX = rightX;

        // 2. Curved connecting pipes (cubic Beziers)
        var pipeBuilder = new VectorPathBuilder(24);
        var ctrlIn1X = srcOutX + (hubInX - srcOutX) * 0.52f;
        var ctrlIn2X = hubInX - (hubInX - srcOutX) * 0.35f;
        pipeBuilder.MoveTo(srcOutX, srcTopY).CubicTo(ctrlIn1X, srcTopY, ctrlIn2X, midY - 6f, hubInX, midY - 6f);
        pipeBuilder.MoveTo(srcOutX, srcBotY).CubicTo(ctrlIn1X, srcBotY, ctrlIn2X, midY + 6f, hubInX, midY + 6f);

        var ctrlOut1X = hubOutX + (sinkInX - hubOutX) * 0.35f;
        var ctrlOut2X = sinkInX - (sinkInX - hubOutX) * 0.52f;
        pipeBuilder.MoveTo(hubOutX, midY - 6f).CubicTo(ctrlOut1X, midY - 6f, ctrlOut2X, srcTopY, sinkInX, srcTopY);
        pipeBuilder.MoveTo(hubOutX, midY + 6f).CubicTo(ctrlOut1X, midY + 6f, ctrlOut2X, srcBotY, sinkInX, srcBotY);
        layers.Add(ArcChartVectorHelper.CreateStrokeLayer(pipeBuilder.Build(), w, h, token.BorderStrong, 2f));

        // 3. Directional arrowheads
        var arrowBuilder = new VectorPathBuilder(16);
        ArcChartVectorHelper.AppendArrowHead(arrowBuilder, hubInX - 1f, midY - 6f, 1f, 0f, 5.5f);
        ArcChartVectorHelper.AppendArrowHead(arrowBuilder, hubInX - 1f, midY + 6f, 1f, 0f, 5.5f);
        ArcChartVectorHelper.AppendArrowHead(arrowBuilder, sinkInX - 1f, srcTopY, 1f, 0f, 5.5f);
        ArcChartVectorHelper.AppendArrowHead(arrowBuilder, sinkInX - 1f, srcBotY, 1f, 0f, 5.5f);
        layers.Add(ArcChartVectorHelper.CreateFillLayer(arrowBuilder.Build(), w, h, token.AxisLine));

        // 4. Source & Sink cards
        var cardsBuilder = new VectorPathBuilder(48);
        ArcChartVectorHelper.AppendRoundedRect(cardsBuilder, leftX, topY, nodeW, nodeH, token.RadiusControl);
        ArcChartVectorHelper.AppendRoundedRect(cardsBuilder, leftX, botY, nodeW, nodeH, token.RadiusControl);
        ArcChartVectorHelper.AppendRoundedRect(cardsBuilder, rightX, topY, nodeW, nodeH, token.RadiusControl);
        ArcChartVectorHelper.AppendRoundedRect(cardsBuilder, rightX, botY, nodeW, nodeH, token.RadiusControl);
        layers.Add(ArcChartVectorHelper.CreateFillLayer(cardsBuilder.Build(), w, h, token.Surface, token.BorderStrong, 1.25f));

        // Miniature inner schema bars on source/sink nodes
        var detailBuilder = new VectorPathBuilder(32);
        AppendMiniBars(detailBuilder, leftX, topY, nodeW, nodeH);
        AppendMiniBars(detailBuilder, leftX, botY, nodeW, nodeH);
        AppendMiniBars(detailBuilder, rightX, topY, nodeW, nodeH);
        AppendMiniBars(detailBuilder, rightX, botY, nodeW, nodeH);
        layers.Add(ArcChartVectorHelper.CreateStrokeLayer(detailBuilder.Build(), w, h, token.TextMuted, 1.75f));

        // 5. Central transform hub card + inner diamond emblem
        var hubBuilder = new VectorPathBuilder(12);
        ArcChartVectorHelper.AppendRoundedRect(hubBuilder, hubX, hubY, hubW, hubH, token.RadiusPanel);
        layers.Add(ArcChartVectorHelper.CreateFillLayer(hubBuilder.Build(), w, h, token.AccentSubtle, token.Accent, 1.75f));

        var hubGlyph = new VectorPathBuilder(12);
        var hubCx = hubX + hubW * 0.5f;
        var hubCy = midY;
        var glyphR = MathF.Min(hubW, hubH) * 0.24f;
        ArcChartVectorHelper.AppendDiamond(hubGlyph, hubCx, hubCy, glyphR);
        layers.Add(ArcChartVectorHelper.CreateFillLayer(hubGlyph.Build(), w, h, token.Accent));

        // 6. Accent data packets traveling along all 4 splines
        var tA = phase;
        var tB = (phase + 0.45f) % 1f;
        var p1 = EvalCubic(srcOutX, srcTopY, ctrlIn1X, srcTopY, ctrlIn2X, midY - 6f, hubInX, midY - 6f, tA);
        var p2 = EvalCubic(srcOutX, srcBotY, ctrlIn1X, srcBotY, ctrlIn2X, midY + 6f, hubInX, midY + 6f, tB);
        var p3 = EvalCubic(hubOutX, midY - 6f, ctrlOut1X, midY - 6f, ctrlOut2X, srcTopY, sinkInX, srcTopY, tB);
        var p4 = EvalCubic(hubOutX, midY + 6f, ctrlOut1X, midY + 6f, ctrlOut2X, srcBotY, sinkInX, srcBotY, tA);

        var haloBuilder = new VectorPathBuilder(32);
        ArcChartVectorHelper.AppendCircle(haloBuilder, p1.X, p1.Y, 6.5f);
        ArcChartVectorHelper.AppendCircle(haloBuilder, p2.X, p2.Y, 6.5f);
        ArcChartVectorHelper.AppendCircle(haloBuilder, p3.X, p3.Y, 6.5f);
        ArcChartVectorHelper.AppendCircle(haloBuilder, p4.X, p4.Y, 6.5f);
        layers.Add(ArcChartVectorHelper.CreateFillLayer(
            haloBuilder.Build(),
            w,
            h,
            ArcOklch.WithAlpha(token.Series1, Animated ? 0.28 : 0.14)));

        var packetBuilder = new VectorPathBuilder(32);
        ArcChartVectorHelper.AppendCircle(packetBuilder, p1.X, p1.Y, 3.4f);
        ArcChartVectorHelper.AppendCircle(packetBuilder, p2.X, p2.Y, 3.4f);
        ArcChartVectorHelper.AppendCircle(packetBuilder, p3.X, p3.Y, 3.4f);
        ArcChartVectorHelper.AppendCircle(packetBuilder, p4.X, p4.Y, 3.4f);
        layers.Add(ArcChartVectorHelper.CreateFillLayer(
            packetBuilder.Build(),
            w,
            h,
            Animated ? token.Series1 : token.TextMuted,
            strokeColor: token.Surface,
            strokeWidth: 1.25f));

        VectorPathTable.For(arena).Set(arena, _canvasNode, new NodeVectorPathSpec(layers.ToArray()));
    }

    private static void AppendMiniBars(VectorPathBuilder builder, float x, float y, float w, float h)
    {
        var padX = w * 0.22f;
        var y1 = y + h * 0.38f;
        var y2 = y + h * 0.62f;
        builder.MoveTo(x + padX, y1).LineTo(x + w - padX, y1)
            .MoveTo(x + padX, y2).LineTo(x + w - padX * 1.4f, y2);
    }

    private static (float X, float Y) EvalCubic(
        float x0, float y0,
        float x1, float y1,
        float x2, float y2,
        float x3, float y3,
        float t)
    {
        var u = 1f - t;
        var tt = t * t;
        var uu = u * u;
        var uuu = uu * u;
        var ttt = tt * t;
        var x = uuu * x0 + 3f * uu * t * x1 + 3f * u * tt * x2 + ttt * x3;
        var y = uuu * y0 + 3f * uu * t * y1 + 3f * u * tt * y2 + ttt * y3;
        return (x, y);
    }
}
