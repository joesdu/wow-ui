using WowUI.Core;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.ArcDesign;

/// <summary>
/// Concentric multi-ring KPI/fitness indicator (<c>ArcActivityRings.wowui</c> + <c>ArcActivityRings.wowui.cs</c>)
/// rendered with smooth cubic Bezier GPU arcs via <see cref="VectorPath.CreateCircleArc"/>,
/// OKLCH series colors, center completion readout, and optional legend.
/// </summary>
public partial class ArcActivityRings
{
    internal readonly record struct RingLegendView(int Index, string Label, string ValueText, ColorRgba Color);

    private readonly ArcScopedState<int> _themeRev = new(0);
    private NodeId _canvasNode = NodeId.None;

    /// <summary>Mounted GPU vector canvas node.</summary>
    public NodeId CanvasNode => _canvasNode;

    /// <summary>Average clamped progress across all configured <see cref="Rings"/> in <c>[0, 1]</c>.</summary>
    public double AverageProgress
    {
        get
        {
            var rings = Rings;
            if (rings is null || rings.Count == 0) return 0.0;
            var sum = 0.0;
            for (var i = 0; i < rings.Count; i++)
            {
                sum += ArcSpecialVectorHelper.Clamp01(rings[i].Progress);
            }
            return sum / rings.Count;
        }
    }

    private float ResolvedSize => ArcSpecialVectorHelper.SanitizeDimension(SizePx, 168f, 72f);

    private string AverageLabel => ArcSpecialVectorHelper.FormatPercent(AverageProgress);

    internal RingLegendView[] LegendViews
    {
        get
        {
            _ = _themeRev.Value;
            var rings = Rings;
            if (rings is null || rings.Count == 0) return Array.Empty<RingLegendView>();

            var token = ResolveCurrentSpecialToken();
            var arr = new RingLegendView[rings.Count];
            for (var i = 0; i < rings.Count; i++)
            {
                var r = rings[i];
                var color = r.Color ?? token.ResolveSeriesColor(i);
                var valText = !string.IsNullOrEmpty(r.ValueText)
                    ? r.ValueText
                    : ArcSpecialVectorHelper.FormatPercent(r.Progress);
                arr[i] = new RingLegendView(i, r.Label, valText, color);
            }
            return arr;
        }
    }

    partial void OnBuilding(ref ComponentMountContext ctx, ref DisposableBag disposables)
    {
        AttachArena(ctx.Arena);
        _themeRev.Attach(ref disposables);
    }

    partial void OnBuilt(ref ComponentMountContext ctx, NodeId rootNode, ref DisposableBag disposables)
    {
        var arena = ctx.Arena;
        var canvas = _canvasNode;
        var scheduler = ReactiveScheduler.Current;

        disposables.Add(new ReactiveEffect(() =>
        {
            _ = Rings;
            _ = SizePx;
            _ = ShowLegend;
            SyncVector(arena);
            SyncSemantics(arena, rootNode);
        }, scheduler));

        disposables.Add(SubscribeArenaTheme(arena, nextTheme =>
        {
            RecordTheme(in nextTheme);
            SyncVector(arena);
            if (IsMountedAlive)
            {
                _themeRev.Value = _themeRev.Peek() + 1;
            }
        }));

        disposables.Add(new ActionDisposable(() =>
        {
            if (!canvas.IsNone && arena.IsAlive(canvas))
            {
                VectorPathTable.TryGetFor(arena)?.Clear(arena, canvas);
            }
            _canvasNode = NodeId.None;
        }));

        BindConfigThemeIfPresent(arena, rootNode, ref disposables);
    }

    protected override void RegisterOwnStyleSheet(
        NodeArena arena,
        in ResolvedTheme theme,
        StyleSheetCache cache,
        ArcConfigProvider? config)
    {
        var token = ArcSpecialToken.FromTheme(in theme, config, out var patchHash);
        ActiveStyleSheet = RegisterGeneratedStyleSheet(arena, in theme, in token, cache, patchHash);
        SyncVector(arena);
        if (IsMountedAlive)
        {
            _themeRev.Value = _themeRev.Peek() + 1;
        }
    }

    protected override void SyncSemantics(NodeArena arena, NodeId rootNode)
    {
        ApplyRootSemantics(
            arena,
            rootNode,
            role: SemanticsRole.Group,
            name: "Activity Rings",
            value: AverageLabel,
            isEnabled: true);
    }

    private ArcSpecialToken ResolveCurrentSpecialToken()
    {
        var theme = CurrentTheme;
        var cfg = Config ?? ResolveAmbientThemeContext()?.Provider;
        return ArcSpecialToken.FromTheme(in theme, cfg, out _);
    }

    private void SyncVector(NodeArena arena)
    {
        if (_canvasNode.IsNone || !arena.IsAlive(_canvasNode)) return;

        var size = ResolvedSize;
        var token = ResolveCurrentSpecialToken();
        var cx = size * 0.5f;
        var cy = size * 0.5f;
        var rings = Rings;
        var count = rings is null ? 0 : Math.Min(rings.Count, 6);

        if (count == 0)
        {
            var emptyTrack = VectorPath.CreateCircleArc(cx, cy, size * 0.38f, -90f, 360f);
            VectorPathTable.For(arena).Set(
                arena,
                _canvasNode,
                new NodeVectorPathSpec(ArcSpecialVectorHelper.CreateStrokeLayer(emptyTrack, size, size, token.ControlTrack, 8f)));
            return;
        }

        var strokeW = Math.Clamp((size * 0.28f) / Math.Max(1, count), 5f, 13f);
        var gap = Math.Clamp(strokeW * 0.38f, 2.5f, 5f);
        var outerR = MathF.Max(14f, size * 0.45f - strokeW * 0.5f);

        var layers = new List<VectorPathLayer>(count * 3);
        for (var i = 0; i < count; i++)
        {
            var radius = outerR - i * (strokeW + gap);
            if (radius < 10f) break;

            var metric = rings![i];
            var color = metric.Color ?? token.ResolveSeriesColor(i);
            var ratio = (float)ArcSpecialVectorHelper.Clamp01(metric.Progress);

            // Translucent full background ring track
            var trackArc = VectorPath.CreateCircleArc(cx, cy, radius, -90f, 360f);
            layers.Add(ArcSpecialVectorHelper.CreateStrokeLayer(
                trackArc,
                size,
                size,
                ArcOklch.WithAlpha(color, token.IsDark ? 0.22 : 0.16),
                strokeW,
                cap: VectorStrokeCap.Round));

            // Active progress arc
            var sweep = ratio * 360f;
            if (sweep >= 0.5f)
            {
                var progressArc = VectorPath.CreateCircleArc(cx, cy, radius, -90f, sweep);
                layers.Add(ArcSpecialVectorHelper.CreateStrokeLayer(
                    progressArc,
                    size,
                    size,
                    color,
                    strokeW,
                    cap: VectorStrokeCap.Round));

                // Subtle specular end-cap dot
                var tipRad = (-90f + sweep) * (MathF.PI / 180f);
                var tipX = cx + MathF.Cos(tipRad) * radius;
                var tipY = cy + MathF.Sin(tipRad) * radius;
                var dot = new VectorPathBuilder(8);
                ArcSpecialVectorHelper.AppendCircle(dot, tipX, tipY, strokeW * 0.22f);
                layers.Add(ArcSpecialVectorHelper.CreateFillLayer(dot.Build(), size, size, token.SurfaceRaised, opacity: 0.85f));
            }
        }

        VectorPathTable.For(arena).Set(arena, _canvasNode, new NodeVectorPathSpec(layers.ToArray()));
    }
}
