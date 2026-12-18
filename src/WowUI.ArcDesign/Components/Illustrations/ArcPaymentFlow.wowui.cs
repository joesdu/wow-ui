using WowUI.Core;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.ArcDesign;

/// <summary>Lifecycle stage displayed by <see cref="ArcPaymentFlow"/>.</summary>
public enum ArcPaymentStage : byte
{
    Idle = 0,
    Authorizing = 1,
    Settled = 2,
    Failed = 3
}

/// <summary>
/// Checkout and settlement flow vector illustration (<c>ArcPaymentFlow.wowui</c> + <c>ArcPaymentFlow.wowui.cs</c>)
/// rendering payment card, authorization shield gateway, ledger vault, and stage-aware directional connectors via <see cref="VectorPathTable"/>.
/// </summary>
public partial class ArcPaymentFlow
{
    private NodeId _canvasNode = NodeId.None;

    /// <summary>Mounted GPU vector canvas node.</summary>
    public NodeId CanvasNode => _canvasNode;

    private float ResolvedWidth => ArcChartVectorHelper.SanitizeDimension(WidthPx, 360f, 140f);
    private float ResolvedHeight => ArcChartVectorHelper.SanitizeDimension(HeightPx, 156f, 72f);

    private string StageKey => Stage switch
    {
        ArcPaymentStage.Authorizing => "authorizing",
        ArcPaymentStage.Settled => "settled",
        ArcPaymentStage.Failed => "failed",
        _ => "idle"
    };

    private string StageLabel => Stage switch
    {
        ArcPaymentStage.Authorizing => "Authorizing",
        ArcPaymentStage.Settled => "Settled",
        ArcPaymentStage.Failed => "Failed",
        _ => "Idle"
    };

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
            _ = Stage;
            _ = WidthPx;
            _ = HeightPx;
            _ = AmountText;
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
            name: "Payment settlement flow",
            value: $"{AmountText} ({StageLabel})");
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
        var stage = Stage;

        var layers = new List<VectorPathLayer>(14);

        // Backdrop
        var bgBuilder = new VectorPathBuilder(12);
        ArcChartVectorHelper.AppendRoundedRect(bgBuilder, 1f, 1f, w - 2f, h - 2f, token.RadiusControl);
        layers.Add(ArcChartVectorHelper.CreateFillLayer(bgBuilder.Build(), w, h, token.SurfaceMuted, token.BorderSubtle, 1f));

        var midY = h * 0.5f;
        var cardW = Math.Clamp(w * 0.22f, 56f, 84f);
        var cardH = Math.Clamp(h * 0.42f, 40f, 64f);
        var leftX = w * 0.06f;
        var rightX = w - w * 0.06f - cardW;
        var centerCx = w * 0.5f;
        var shieldR = Math.Clamp(MathF.Min(w, h) * 0.22f, 20f, 32f);

        var leftPipeX1 = leftX + cardW + 4f;
        var leftPipeX2 = centerCx - shieldR - 6f;
        var rightPipeX1 = centerCx + shieldR + 6f;
        var rightPipeX2 = rightX - 4f;

        // Left pipe (Checkout -> Gateway)
        var leftActive = stage != ArcPaymentStage.Idle;
        var leftColor = stage switch
        {
            ArcPaymentStage.Settled => token.Success,
            ArcPaymentStage.Failed => token.Danger,
            ArcPaymentStage.Authorizing => token.Info,
            _ => token.BorderStrong
        };

        var lpBuilder = new VectorPathBuilder(12);
        if (leftActive)
        {
            lpBuilder.MoveTo(leftPipeX1, midY).LineTo(leftPipeX2, midY);
        }
        else
        {
            ArcChartVectorHelper.AppendDashedLine(lpBuilder, leftPipeX1, midY, leftPipeX2, midY, 4f, 3.5f);
        }
        layers.Add(ArcChartVectorHelper.CreateStrokeLayer(lpBuilder.Build(), w, h, leftColor, leftActive ? 2.25f : 1.5f));

        var laBuilder = new VectorPathBuilder(6);
        ArcChartVectorHelper.AppendArrowHead(laBuilder, leftPipeX2 + 2f, midY, 1f, 0f, 5.5f);
        layers.Add(ArcChartVectorHelper.CreateFillLayer(laBuilder.Build(), w, h, leftColor));

        // Right pipe (Gateway -> Settlement Vault)
        var rightSolid = stage == ArcPaymentStage.Settled;
        var rightColor = stage switch
        {
            ArcPaymentStage.Settled => token.Success,
            ArcPaymentStage.Failed => token.Danger,
            _ => token.BorderStrong
        };

        var rpBuilder = new VectorPathBuilder(12);
        if (rightSolid)
        {
            rpBuilder.MoveTo(rightPipeX1, midY).LineTo(rightPipeX2, midY);
        }
        else
        {
            ArcChartVectorHelper.AppendDashedLine(rpBuilder, rightPipeX1, midY, rightPipeX2, midY, 4f, 3.5f);
        }
        layers.Add(ArcChartVectorHelper.CreateStrokeLayer(rpBuilder.Build(), w, h, rightColor, rightSolid ? 2.25f : 1.5f));

        var raBuilder = new VectorPathBuilder(6);
        ArcChartVectorHelper.AppendArrowHead(raBuilder, rightPipeX2 + 2f, midY, 1f, 0f, 5.5f);
        layers.Add(ArcChartVectorHelper.CreateFillLayer(raBuilder.Build(), w, h, rightColor));

        // Node 1: Payment Card
        var cardY = midY - cardH * 0.5f;
        var cardBuilder = new VectorPathBuilder(12);
        ArcChartVectorHelper.AppendRoundedRect(cardBuilder, leftX, cardY, cardW, cardH, token.RadiusPanel);
        layers.Add(ArcChartVectorHelper.CreateFillLayer(
            cardBuilder.Build(),
            w,
            h,
            token.Surface,
            leftActive ? token.Accent : token.BorderStrong,
            1.5f));

        // Card magnetic stripe + chip
        var stripeBuilder = new VectorPathBuilder(6);
        ArcChartVectorHelper.AppendRoundedRect(stripeBuilder, leftX + 2f, cardY + cardH * 0.22f, cardW - 4f, cardH * 0.16f, 0f);
        layers.Add(ArcChartVectorHelper.CreateFillLayer(stripeBuilder.Build(), w, h, token.BorderStrong, opacity: 0.55f));

        var chipBuilder = new VectorPathBuilder(10);
        ArcChartVectorHelper.AppendRoundedRect(chipBuilder, leftX + 9f, cardY + cardH * 0.52f, 12f, 9f, 2f);
        layers.Add(ArcChartVectorHelper.CreateFillLayer(chipBuilder.Build(), w, h, token.Warning, opacity: 0.85f));

        // Node 2: Authorization Shield Gateway
        var shieldFill = stage switch
        {
            ArcPaymentStage.Authorizing => token.InfoSubtle,
            ArcPaymentStage.Settled => token.SuccessSubtle,
            ArcPaymentStage.Failed => token.DangerSubtle,
            _ => token.Surface
        };
        var shieldStroke = stage switch
        {
            ArcPaymentStage.Authorizing => token.Info,
            ArcPaymentStage.Settled => token.Success,
            ArcPaymentStage.Failed => token.Danger,
            _ => token.BorderStrong
        };

        var shieldBuilder = new VectorPathBuilder(8);
        shieldBuilder.MoveTo(centerCx, midY - shieldR)
            .LineTo(centerCx + shieldR * 0.86f, midY - shieldR * 0.52f)
            .LineTo(centerCx + shieldR * 0.72f, midY + shieldR * 0.34f)
            .LineTo(centerCx, midY + shieldR)
            .LineTo(centerCx - shieldR * 0.72f, midY + shieldR * 0.34f)
            .LineTo(centerCx - shieldR * 0.86f, midY - shieldR * 0.52f)
            .Close();
        layers.Add(ArcChartVectorHelper.CreateFillLayer(shieldBuilder.Build(), w, h, shieldFill, shieldStroke, 1.85f));

        // Stage emblem inside shield
        switch (stage)
        {
            case ArcPaymentStage.Authorizing:
            {
                var spinArc = VectorPath.CreateCircleArc(centerCx, midY, shieldR * 0.40f, -90f, 230f);
                layers.Add(ArcChartVectorHelper.CreateStrokeLayer(spinArc, w, h, token.Info, 2.5f));
                break;
            }
            case ArcPaymentStage.Settled:
            {
                var check = new VectorPathBuilder(4);
                check.MoveTo(centerCx - 7f, midY + 1f)
                    .LineTo(centerCx - 2f, midY + 6f)
                    .LineTo(centerCx + 8f, midY - 5f);
                layers.Add(ArcChartVectorHelper.CreateStrokeLayer(check.Build(), w, h, token.Success, 2.5f));
                break;
            }
            case ArcPaymentStage.Failed:
            {
                var cross = new VectorPathBuilder(6);
                cross.MoveTo(centerCx - 6f, midY - 6f).LineTo(centerCx + 6f, midY + 6f)
                    .MoveTo(centerCx + 6f, midY - 6f).LineTo(centerCx - 6f, midY + 6f);
                layers.Add(ArcChartVectorHelper.CreateStrokeLayer(cross.Build(), w, h, token.Danger, 2.5f));
                break;
            }
            default:
            {
                var dots = new VectorPathBuilder(18);
                ArcChartVectorHelper.AppendCircle(dots, centerCx - 6f, midY, 2f);
                ArcChartVectorHelper.AppendCircle(dots, centerCx, midY, 2f);
                ArcChartVectorHelper.AppendCircle(dots, centerCx + 6f, midY, 2f);
                layers.Add(ArcChartVectorHelper.CreateFillLayer(dots.Build(), w, h, token.TextMuted));
                break;
            }
        }

        // Node 3: Settlement Vault / Ledger
        var vaultBuilder = new VectorPathBuilder(12);
        ArcChartVectorHelper.AppendRoundedRect(vaultBuilder, rightX, cardY, cardW, cardH, token.RadiusPanel);
        layers.Add(ArcChartVectorHelper.CreateFillLayer(
            vaultBuilder.Build(),
            w,
            h,
            rightSolid ? token.SuccessSubtle : token.Surface,
            rightSolid ? token.Success : token.BorderStrong,
            1.5f));

        var ledgerLines = new VectorPathBuilder(10);
        var lx1 = rightX + 12f;
        var lx2 = rightX + cardW - 12f;
        ledgerLines.MoveTo(lx1, cardY + cardH * 0.30f).LineTo(lx2, cardY + cardH * 0.30f)
            .MoveTo(lx1, cardY + cardH * 0.50f).LineTo(lx2 - 10f, cardY + cardH * 0.50f)
            .MoveTo(lx1, cardY + cardH * 0.70f).LineTo(lx2 - 5f, cardY + cardH * 0.70f);
        layers.Add(ArcChartVectorHelper.CreateStrokeLayer(
            ledgerLines.Build(),
            w,
            h,
            rightSolid ? token.Success : token.TextMuted,
            2f));

        VectorPathTable.For(arena).Set(arena, _canvasNode, new NodeVectorPathSpec(layers.ToArray()));
    }
}
