using System.Globalization;
using WowUI.Core;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.ArcDesign;

/// <summary>
/// Compact inline GPU trend sparkline (<c>ArcSparkline.wowui</c> + <c>ArcSparkline.wowui.cs</c>)
/// rendering a trend polyline, optional translucent area fill, and terminal dot marker via <see cref="VectorPathTable"/>.
/// </summary>
public partial class ArcSparkline
{
    private readonly ArcScopedState<int> _hoveredIndex = new(-1);
    private readonly ArcChartHoverTooltipHost _tooltip = new();
    private NodeId _canvasNode = NodeId.None;

    /// <summary>Mounted GPU vector canvas node.</summary>
    public NodeId CanvasNode => _canvasNode;

    /// <summary>Currently hovered point index, or <c>-1</c>.</summary>
    public int HoveredIndex => _hoveredIndex.Value;

    /// <summary>Active floating hover tooltip payload, or <see langword="null"/> when hidden.</summary>
    public ArcChartTooltipInfo? HoveredTooltip => _tooltip.Current;

    /// <summary>Most recent finite value in <see cref="Values"/>, or <c>0</c> when empty.</summary>
    public double LatestValue
    {
        get
        {
            var list = Values;
            return list is { Count: > 0 } ? ArcChartVectorHelper.Sanitize(list[list.Count - 1]) : 0.0;
        }
    }

    private float ResolvedWidth => ArcChartVectorHelper.SanitizeDimension(WidthPx, 120f, 24f);
    private float ResolvedHeight => ArcChartVectorHelper.SanitizeDimension(HeightPx, 32f, 12f);

    partial void OnBuilding(ref ComponentMountContext ctx, ref DisposableBag disposables)
    {
        AttachArena(ctx.Arena);
        _hoveredIndex.Attach(ref disposables);
    }

    partial void OnBuilt(ref ComponentMountContext ctx, NodeId rootNode, ref DisposableBag disposables)
    {
        var arena = ctx.Arena;
        var pathNode = _canvasNode;
        var scheduler = ReactiveScheduler.Current;

        disposables.Add(new ReactiveEffect(() =>
        {
            _ = Values;
            _ = WidthPx;
            _ = HeightPx;
            _ = ShowArea;
            _ = Status;
            _ = _hoveredIndex.Value;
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
        var count = Values?.Count ?? 0;
        var val = count > 0
            ? string.Format(CultureInfo.InvariantCulture, "Latest {0} ({1} points)", ArcChartVectorHelper.FormatCompact(LatestValue), count)
            : "No data";
        ApplyRootSemantics(arena, rootNode, role: SemanticsRole.Group, name: "Sparkline", value: val);
    }

    private ArcChartToken ResolveCurrentChartToken()
    {
        var theme = CurrentTheme;
        var cfg = Config ?? ResolveAmbientThemeContext()?.Provider;
        return ArcChartToken.FromTheme(in theme, cfg, out _);
    }

    private void HandleCanvasPointerMove(RoutedEvent evt)
    {
        var vals = Values;
        if (vals is null || vals.Count == 0 || MountedArena is not { } arena || RootNode.IsNone || !arena.IsAlive(RootNode))
        {
            HandleCanvasPointerLeave();
            return;
        }
        if (!ArcChartHoverTooltipHost.TryGetCanvasLocalPoint(arena, _canvasNode, ResolvedWidth, ResolvedHeight, evt, out var lx, out _))
        {
            HandleCanvasPointerLeave();
            return;
        }
        var plotW = MathF.Max(4f, ResolvedWidth - 8f);
        var ratio = Math.Clamp((lx - 4f) / plotW, 0f, 1f);
        var idx = vals.Count == 1 ? 0 : (int)MathF.Round(ratio * (vals.Count - 1));
        if (_hoveredIndex.Peek() != idx)
        {
            _hoveredIndex.Value = idx;
        }

        var token = ResolveCurrentChartToken();
        var color = token.ResolveStatusColor(Status);
        var v = ArcChartVectorHelper.Sanitize(vals[idx]);
        var info = new ArcChartTooltipInfo(
            Title: string.Format(CultureInfo.InvariantCulture, "Point #{0}", idx + 1),
            Subtitle: $"Sparkline ({vals.Count} pts)",
            Items: [new ArcChartTooltipItem("Value", ArcChartVectorHelper.FormatCompact(v), color)],
            ViewportX: evt.PointerX,
            ViewportY: evt.PointerY);
        _tooltip.Show(arena, RootNode, in token, info);
    }

    private void HandleCanvasPointerLeave()
    {
        if (_hoveredIndex.Peek() != -1)
        {
            _hoveredIndex.Value = -1;
        }
        _tooltip.Hide();
    }

    private void SyncVector(NodeArena arena)
    {
        if (_canvasNode.IsNone || !arena.IsAlive(_canvasNode)) return;

        var w = ResolvedWidth;
        var h = ResolvedHeight;
        var token = ResolveCurrentChartToken();
        var color = token.ResolveStatusColor(Status);
        var vals = Values;

        if (vals is null || vals.Count == 0)
        {
            var flat = new VectorPathBuilder(4);
            flat.MoveTo(3f, h * 0.5f).LineTo(w - 3f, h * 0.5f);
            var emptyLayer = ArcChartVectorHelper.CreateStrokeLayer(flat.Build(), w, h, token.BorderStrong, 1.25f, opacity: 0.5f);
            VectorPathTable.For(arena).SetLayer(arena, _canvasNode, in emptyLayer);
            return;
        }

        const float padX = 4f;
        const float padY = 4f;
        var plotW = MathF.Max(4f, w - padX * 2f);
        var plotH = MathF.Max(4f, h - padY * 2f);
        var bottomY = padY + plotH;

        var minVal = double.PositiveInfinity;
        var maxVal = double.NegativeInfinity;
        for (var i = 0; i < vals.Count; i++)
        {
            var v = ArcChartVectorHelper.Sanitize(vals[i]);
            if (v < minVal) minVal = v;
            if (v > maxVal) maxVal = v;
        }

        var span = maxVal - minVal;
        if (span <= 1e-9)
        {
            minVal -= 1.0;
            span = 2.0;
        }

        var pts = new (float X, float Y)[vals.Count];
        for (var i = 0; i < vals.Count; i++)
        {
            var tx = vals.Count == 1 ? 0.5f : i / (float)(vals.Count - 1);
            var ty = (float)((ArcChartVectorHelper.Sanitize(vals[i]) - minVal) / span);
            pts[i] = (padX + tx * plotW, bottomY - ty * plotH);
        }

        var layers = new List<VectorPathLayer>(3);

        if (ShowArea && pts.Length >= 2)
        {
            var areaBuilder = new VectorPathBuilder(pts.Length + 4);
            areaBuilder.MoveTo(pts[0].X, bottomY);
            for (var i = 0; i < pts.Length; i++)
            {
                areaBuilder.LineTo(pts[i].X, pts[i].Y);
            }
            areaBuilder.LineTo(pts[^1].X, bottomY).Close();
            var areaColor = ArcOklch.WithAlpha(color, token.IsDark ? 0.24 : 0.16);
            layers.Add(ArcChartVectorHelper.CreateFillLayer(areaBuilder.Build(), w, h, areaColor));
        }

        var lineBuilder = new VectorPathBuilder(pts.Length + 2);
        if (pts.Length == 1)
        {
            lineBuilder.MoveTo(padX, pts[0].Y).LineTo(padX + plotW, pts[0].Y);
        }
        else
        {
            lineBuilder.MoveTo(pts[0].X, pts[0].Y);
            for (var i = 1; i < pts.Length; i++)
            {
                lineBuilder.LineTo(pts[i].X, pts[i].Y);
            }
        }
        layers.Add(ArcChartVectorHelper.CreateStrokeLayer(lineBuilder.Build(), w, h, color, 1.75f));

        // Terminal or hovered indicator dot
        var hi = _hoveredIndex.Value;
        var focusPt = hi >= 0 && hi < pts.Length ? pts[hi] : pts[^1];
        var dotBuilder = new VectorPathBuilder(8);
        ArcChartVectorHelper.AppendCircle(dotBuilder, focusPt.X, focusPt.Y, hi >= 0 ? 3.2f : 2.5f);
        layers.Add(ArcChartVectorHelper.CreateFillLayer(dotBuilder.Build(), w, h, color, strokeColor: token.Surface, strokeWidth: 1f));

        VectorPathTable.For(arena).Set(arena, _canvasNode, new NodeVectorPathSpec(layers.ToArray()));
    }
}
