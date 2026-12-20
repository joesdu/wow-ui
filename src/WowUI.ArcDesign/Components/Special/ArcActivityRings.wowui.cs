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

    private readonly record struct RingGeometry(int Index, float Radius, float HalfStroke);

    private readonly ArcScopedState<int> _hoveredRing = new(-1);
    private readonly ArcScopedState<int> _themeRev = new(0);
    private readonly ArcChartHoverTooltipHost _tooltip = new();
    private readonly List<RingGeometry> _ringGeom = new(6);
    private NodeId _canvasNode = NodeId.None;

    /// <summary>Mounted GPU vector canvas node.</summary>
    public NodeId CanvasNode => _canvasNode;

    /// <summary>Currently hovered ring index, or <c>-1</c>.</summary>
    public int HoveredRingIndex => _hoveredRing.Value;

    /// <summary>Active floating hover tooltip payload, or <see langword="null"/> when hidden.</summary>
    public ArcChartTooltipInfo? HoveredTooltip => _tooltip.Current;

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

    private string CenterPrimaryLabel
    {
        get
        {
            var idx = _hoveredRing.Value;
            var rings = Rings;
            if (rings is not null && (uint)idx < (uint)rings.Count)
            {
                return !string.IsNullOrEmpty(rings[idx].ValueText)
                    ? rings[idx].ValueText!
                    : ArcSpecialVectorHelper.FormatPercent(rings[idx].Progress);
            }
            return AverageLabel;
        }
    }

    private string CenterSubLabel
    {
        get
        {
            var idx = _hoveredRing.Value;
            var rings = Rings;
            if (rings is not null && (uint)idx < (uint)rings.Count)
            {
                return rings[idx].Label;
            }
            return "AVG";
        }
    }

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
        _hoveredRing.Attach(ref disposables);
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
            _ = _hoveredRing.Value;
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
            _tooltip.Dispose();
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

    private void HandleStagePointerMove(RoutedEvent evt)
    {
        var rings = Rings;
        if (rings is null || rings.Count == 0 || _ringGeom.Count == 0 || MountedArena is not { } arena || RootNode.IsNone || !arena.IsAlive(RootNode))
        {
            HandleStagePointerLeave();
            return;
        }
        if (!ArcChartHoverTooltipHost.TryGetCanvasLocalPoint(arena, _canvasNode, ResolvedSize, ResolvedSize, evt, out var lx, out var ly))
        {
            HandleStagePointerLeave();
            return;
        }

        var size = ResolvedSize;
        var dx = lx - size * 0.5f;
        var dy = ly - size * 0.5f;
        var dist = MathF.Sqrt(dx * dx + dy * dy);
        var hit = -1;
        for (var i = 0; i < _ringGeom.Count; i++)
        {
            var g = _ringGeom[i];
            if (MathF.Abs(dist - g.Radius) <= g.HalfStroke + 2f)
            {
                hit = g.Index;
                break;
            }
        }
        if (hit < 0 || hit >= rings.Count)
        {
            HandleStagePointerLeave();
            return;
        }
        if (_hoveredRing.Peek() != hit) _hoveredRing.Value = hit;

        var metric = rings[hit];
        var theme = CurrentTheme;
        var cfg = Config ?? ResolveAmbientThemeContext()?.Provider;
        var chartToken = ArcChartToken.FromTheme(in theme, cfg, out _);
        var specialToken = ResolveCurrentSpecialToken();
        var color = metric.Color ?? specialToken.ResolveSeriesColor(hit);
        var pct = ArcSpecialVectorHelper.FormatPercent(metric.Progress);
        var valText = !string.IsNullOrEmpty(metric.ValueText) ? $"{metric.ValueText} ({pct})" : pct;
        var info = new ArcChartTooltipInfo(
            Title: metric.Label,
            Subtitle: "Activity Ring",
            Items: [new ArcChartTooltipItem("Progress", valText, color)],
            ViewportX: evt.PointerX,
            ViewportY: evt.PointerY);
        _tooltip.Show(arena, RootNode, in chartToken, info);
    }

    private void HandleStagePointerLeave()
    {
        if (_hoveredRing.Peek() != -1) _hoveredRing.Value = -1;
        _tooltip.Hide();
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
        _ringGeom.Clear();

        if (count == 0)
        {
            var emptyTrack = VectorPath.CreateCircleArc(cx, cy, size * 0.38f, -90f, 360f);
            VectorPathTable.For(arena).Set(
                arena,
                _canvasNode,
                new NodeVectorPathSpec(ArcSpecialVectorHelper.CreateStrokeLayer(emptyTrack, size, size, token.ControlTrack, 8f)));
            return;
        }

        // Reserve inner hole so rings never collide with center text readout
        var minInnerR = MathF.Max(24f, size * 0.22f);
        var maxOuterEdge = size * 0.46f;
        var availBand = MathF.Max(10f, maxOuterEdge - minInnerR);
        var rawStep = availBand / Math.Max(1, count);
        var strokeW = Math.Clamp(rawStep * 0.72f, 4f, 12f);
        var gap = Math.Clamp(rawStep - strokeW, 2f, 5f);
        var outerR = maxOuterEdge - strokeW * 0.5f;
        var hovered = _hoveredRing.Value;
        var hasHover = hovered >= 0 && hovered < count;

        var layers = new List<VectorPathLayer>(count * 3);
        for (var i = 0; i < count; i++)
        {
            var radius = outerR - i * (strokeW + gap);
            if (radius < minInnerR) break;
            _ringGeom.Add(new RingGeometry(i, radius, strokeW * 0.5f));

            var metric = rings![i];
            var color = metric.Color ?? token.ResolveSeriesColor(i);
            var ratio = (float)ArcSpecialVectorHelper.Clamp01(metric.Progress);
            var ringOpacity = !hasHover || i == hovered ? 1f : 0.38f;

            // Translucent full background ring track
            var trackArc = VectorPath.CreateCircleArc(cx, cy, radius, -90f, 360f);
            layers.Add(ArcSpecialVectorHelper.CreateStrokeLayer(
                trackArc,
                size,
                size,
                ArcOklch.WithAlpha(color, token.IsDark ? 0.22 : 0.16),
                strokeW,
                opacity: ringOpacity,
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
                    i == hovered ? strokeW + 1.5f : strokeW,
                    opacity: ringOpacity,
                    cap: VectorStrokeCap.Round));

                // Subtle specular end-cap dot
                var tipRad = (-90f + sweep) * (MathF.PI / 180f);
                var tipX = cx + MathF.Cos(tipRad) * radius;
                var tipY = cy + MathF.Sin(tipRad) * radius;
                var dot = new VectorPathBuilder(8);
                ArcSpecialVectorHelper.AppendCircle(dot, tipX, tipY, strokeW * 0.22f);
                layers.Add(ArcSpecialVectorHelper.CreateFillLayer(dot.Build(), size, size, token.SurfaceRaised, opacity: 0.85f * ringOpacity));
            }
        }

        VectorPathTable.For(arena).Set(arena, _canvasNode, new NodeVectorPathSpec(layers.ToArray()));
    }
}
