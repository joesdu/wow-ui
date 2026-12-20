using System.Globalization;
using WowUI.Core;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.ArcDesign;

/// <summary>
/// 240-degree native GPU arc gauge (<c>ArcGauge.wowui</c> + <c>ArcGauge.wowui.cs</c>) rendered with
/// smooth cubic Bezier arcs via <see cref="VectorPath.CreateCircleArc"/>, radial tick markers,
/// and semantic status coloring.
/// </summary>
public partial class ArcGauge
{
    private const float StartAngleDeg = 150f;
    private const float TotalSweepDeg = 240f;

    private readonly ArcChartHoverTooltipHost _tooltip = new();
    private NodeId _canvasNode = NodeId.None;

    /// <summary>Mounted GPU vector canvas node.</summary>
    public NodeId CanvasNode => _canvasNode;

    /// <summary>Active floating hover tooltip payload, or <see langword="null"/> when hidden.</summary>
    public ArcChartTooltipInfo? HoveredTooltip => _tooltip.Current;

    /// <summary>Normalized gauge progress ratio clamped to <c>[0, 1]</c>.</summary>
    public double NormalizedRatio
    {
        get
        {
            var lo = ArcChartVectorHelper.Sanitize(Min);
            var hi = ArcChartVectorHelper.Sanitize(Max);
            if (hi <= lo) return 0.0;
            var v = ArcChartVectorHelper.Sanitize(Value);
            return Math.Clamp((v - lo) / (hi - lo), 0.0, 1.0);
        }
    }

    private float ResolvedSize => ArcChartVectorHelper.SanitizeDimension(SizePx, 160f, 64f);

    private string FormattedValue => ArcChartVectorHelper.FormatCompact(Value);

    private string StatusName => Status switch
    {
        ArcStatus.Info => "info",
        ArcStatus.Success => "success",
        ArcStatus.Warning => "warning",
        ArcStatus.Danger => "danger",
        _ => "default"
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
            _ = Value;
            _ = Min;
            _ = Max;
            _ = Label;
            _ = Unit;
            _ = SizePx;
            _ = Status;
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
        SyncVector(arena);
    }

    protected override void SyncSemantics(NodeArena arena, NodeId rootNode)
    {
        var name = string.IsNullOrWhiteSpace(Label) ? "Gauge" : Label;
        var value = string.IsNullOrEmpty(Unit)
            ? FormattedValue
            : string.Format(CultureInfo.InvariantCulture, "{0}{1}", FormattedValue, Unit);
        ApplyRootSemantics(arena, rootNode, role: SemanticsRole.Group, name: name, value: value);
    }

    private ArcChartToken ResolveCurrentChartToken()
    {
        var theme = CurrentTheme;
        var cfg = Config ?? ResolveAmbientThemeContext()?.Provider;
        return ArcChartToken.FromTheme(in theme, cfg, out _);
    }

    private void HandleStagePointerMove(RoutedEvent evt)
    {
        if (MountedArena is not { } arena || RootNode.IsNone || !arena.IsAlive(RootNode)) return;
        var token = ResolveCurrentChartToken();
        var activeColor = token.ResolveStatusColor(Status);
        var valText = string.IsNullOrEmpty(Unit) ? FormattedValue : $"{FormattedValue}{Unit}";
        var pctText = ArcChartVectorHelper.FormatPercent(NormalizedRatio);
        var rangeText = string.Format(
            CultureInfo.InvariantCulture,
            "{0} – {1}{2}",
            ArcChartVectorHelper.FormatCompact(Min),
            ArcChartVectorHelper.FormatCompact(Max),
            Unit ?? string.Empty);
        var info = new ArcChartTooltipInfo(
            Title: string.IsNullOrWhiteSpace(Label) ? "Gauge" : Label,
            Subtitle: $"Range {rangeText}",
            Items: [new ArcChartTooltipItem("Current", $"{valText} ({pctText})", activeColor)],
            ViewportX: evt.PointerX,
            ViewportY: evt.PointerY);
        _tooltip.Show(arena, RootNode, in token, info);
    }

    private void HandleStagePointerLeave() => _tooltip.Hide();

    private void SyncVector(NodeArena arena)
    {
        if (_canvasNode.IsNone || !arena.IsAlive(_canvasNode)) return;

        var size = ResolvedSize;
        var token = ResolveCurrentChartToken();
        var cx = size * 0.5f;
        var cy = size * 0.52f;
        var strokeW = Math.Clamp(size * 0.085f, 6f, 16f);
        var radius = MathF.Max(16f, size * 0.42f - strokeW * 0.5f);
        var ratio = (float)NormalizedRatio;
        var activeSweep = TotalSweepDeg * ratio;
        var activeColor = token.ResolveStatusColor(Status);

        var layers = new List<VectorPathLayer>(4);

        // Outer radial scale ticks (0%, 25%, 50%, 75%, 100%)
        var tickBuilder = new VectorPathBuilder(12);
        var tickInner = radius + strokeW * 0.55f + 2f;
        var tickOuter = tickInner + 4f;
        for (var t = 0; t <= 4; t++)
        {
            var deg = StartAngleDeg + TotalSweepDeg * (t * 0.25f);
            var rad = deg * (MathF.PI / 180f);
            var cos = MathF.Cos(rad);
            var sin = MathF.Sin(rad);
            tickBuilder.MoveTo(cx + cos * tickInner, cy + sin * tickInner)
                .LineTo(cx + cos * tickOuter, cy + sin * tickOuter);
        }
        layers.Add(ArcChartVectorHelper.CreateStrokeLayer(tickBuilder.Build(), size, size, token.BorderStrong, 1.25f, opacity: 0.7f));

        // Background 240-deg arc track
        var trackPath = VectorPath.CreateCircleArc(cx, cy, radius, StartAngleDeg, TotalSweepDeg);
        layers.Add(ArcChartVectorHelper.CreateStrokeLayer(trackPath, size, size, token.Track, strokeW, cap: VectorStrokeCap.Round));

        // Active value arc
        if (activeSweep >= 0.5f)
        {
            var activePath = VectorPath.CreateCircleArc(cx, cy, radius, StartAngleDeg, activeSweep);
            layers.Add(ArcChartVectorHelper.CreateStrokeLayer(activePath, size, size, activeColor, strokeW, cap: VectorStrokeCap.Round));
        }

        // Crisp tip knob indicator
        var tipRad = (StartAngleDeg + activeSweep) * (MathF.PI / 180f);
        var tipX = cx + MathF.Cos(tipRad) * radius;
        var tipY = cy + MathF.Sin(tipRad) * radius;
        var knobBuilder = new VectorPathBuilder(8);
        ArcChartVectorHelper.AppendCircle(knobBuilder, tipX, tipY, strokeW * 0.44f);
        layers.Add(ArcChartVectorHelper.CreateFillLayer(
            knobBuilder.Build(),
            size,
            size,
            token.Surface,
            strokeColor: activeColor,
            strokeWidth: 2f));

        VectorPathTable.For(arena).Set(arena, _canvasNode, new NodeVectorPathSpec(layers.ToArray()));
    }
}
