using WowUI.Core;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.ArcDesign;

/// <summary>Directional trend indicator for KPI metrics (<see cref="ArcMetricCard"/> and <see cref="ArcMetricTicker"/>).</summary>
public enum ArcMetricTrend : byte
{
    Flat = 0,
    Up = 1,
    Down = 2
}

/// <summary>
/// KPI metric card (<c>ArcMetricCard.wowui</c> + <c>ArcMetricCard.wowui.cs</c>) displaying a label,
/// formatted headline value, trend delta badge, optional caption, and optional GPU <see cref="VectorPath"/> sparkline.
/// </summary>
public partial class ArcMetricCard
{
    private readonly ArcScopedState<IReadOnlyList<float>?> _sparklineValues = new(null);
    private NodeId _sparklineNode = NodeId.None;

    /// <summary>Optional numeric data points rendered as a GPU vector sparkline below the value.</summary>
    public IReadOnlyList<float>? SparklineValues
    {
        get => _sparklineValues.Value;
        set => _sparklineValues.Value = value;
    }

    /// <summary>Underlying GPU vector path node rendering the optional sparkline, or <see cref="NodeId.None"/>.</summary>
    public NodeId SparklineNode => _sparklineNode;

    private bool HasSparkline => _sparklineValues.Value is { Count: >= 2 };

    private ArcIconName TrendIconName => Trend switch
    {
        ArcMetricTrend.Up => ArcIconName.TrendingUp,
        ArcMetricTrend.Down => ArcIconName.TrendingDown,
        _ => ArcIconName.Minus
    };

    partial void OnBuilding(ref ComponentMountContext ctx, ref DisposableBag disposables)
    {
        AttachArena(ctx.Arena);
        _sparklineValues.Attach(ref disposables);
    }

    partial void OnBuilt(ref ComponentMountContext ctx, NodeId rootNode, ref DisposableBag disposables)
    {
        var arena = ctx.Arena;
        var scheduler = ReactiveScheduler.Current;

        disposables.Add(new ReactiveEffect(() =>
        {
            _ = Label;
            _ = Value;
            _ = Delta;
            _ = Trend;
            _ = Caption;
            _ = _sparklineValues.Value;
            SyncSparkline(arena);
            SyncSemantics(arena, rootNode);
        }, scheduler));

        disposables.Add(SubscribeArenaTheme(arena, nextTheme =>
        {
            RecordTheme(in nextTheme);
            SyncSparkline(arena);
        }));

        disposables.Add(new ActionDisposable(() =>
        {
            if (!_sparklineNode.IsNone && arena.IsAlive(_sparklineNode))
            {
                VectorPathTable.TryGetFor(arena)?.Clear(arena, _sparklineNode);
            }
            _sparklineNode = NodeId.None;
        }));

        BindConfigThemeIfPresent(arena, rootNode, ref disposables);
    }

    protected override void RegisterOwnStyleSheet(
        NodeArena arena,
        in ResolvedTheme theme,
        StyleSheetCache cache,
        ArcConfigProvider? config)
    {
        var global = ResolveArcToken(in theme, config, out var patchHash);
        var token = ArcCardToken.FromGlobal(in global);
        ActiveStyleSheet = RegisterGeneratedStyleSheet(arena, in theme, in token, cache, patchHash);
        SyncSparkline(arena);
    }

    protected override void SyncSemantics(NodeArena arena, NodeId rootNode)
    {
        var val = string.IsNullOrEmpty(Delta) ? Value : $"{Value} ({Delta})";
        ApplyRootSemantics(
            arena,
            rootNode,
            role: SemanticsRole.Group,
            name: !string.IsNullOrEmpty(Label) ? Label : "Metric",
            value: val,
            helpText: Caption);
    }

    private void SyncSparkline(NodeArena arena)
    {
        if (_sparklineNode.IsNone || !arena.IsAlive(_sparklineNode)) return;

        var pts = _sparklineValues.Peek();
        if (pts is null || pts.Count < 2)
        {
            VectorPathTable.TryGetFor(arena)?.Clear(arena, _sparklineNode);
            return;
        }

        const float vbW = 120f;
        const float vbH = 30f;
        const float padY = 3f;

        var min = float.PositiveInfinity;
        var max = float.NegativeInfinity;
        for (var i = 0; i < pts.Count; i++)
        {
            var v = pts[i];
            if (!float.IsFinite(v)) continue;
            if (v < min) min = v;
            if (v > max) max = v;
        }

        if (!float.IsFinite(min) || !float.IsFinite(max))
        {
            VectorPathTable.TryGetFor(arena)?.Clear(arena, _sparklineNode);
            return;
        }

        var span = max - min;
        var builder = VectorPath.CreateBuilder(pts.Count + 1);
        var stepX = vbW / (pts.Count - 1);
        for (var i = 0; i < pts.Count; i++)
        {
            var v = float.IsFinite(pts[i]) ? pts[i] : min;
            var norm = span > 1e-6f ? (v - min) / span : 0.5f;
            var x = i * stepX;
            var y = vbH - padY - norm * (vbH - padY * 2f);
            if (i == 0) builder.MoveTo(x, y);
            else builder.LineTo(x, y);
        }

        var arcToken = CurrentArcToken;
        var strokeColor = Trend switch
        {
            ArcMetricTrend.Up => arcToken.Success,
            ArcMetricTrend.Down => arcToken.Danger,
            _ => arcToken.Accent
        };

        var layer = new VectorPathLayer(
            builder.Build(),
            ViewBoxWidth: vbW,
            ViewBoxHeight: vbH,
            FillRgba: 0u,
            UseCurrentColorForFill: false,
            StrokeRgba: strokeColor.Packed,
            UseCurrentColorForStroke: false,
            StrokeWidth: 2f,
            StrokeCap: VectorStrokeCap.Round,
            StrokeJoin: VectorStrokeJoin.Round);

        VectorPathTable.For(arena).SetLayer(arena, _sparklineNode, in layer);
    }
}
