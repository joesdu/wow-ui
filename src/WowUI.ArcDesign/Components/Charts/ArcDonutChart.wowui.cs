using System.Globalization;
using WowUI.Core;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.ArcDesign;

/// <summary>
/// Native GPU donut/pie chart (<c>ArcDonutChart.wowui</c> + <c>ArcDonutChart.wowui.cs</c>)
/// constructed from smooth cubic Bezier circle arcs via <see cref="VectorPath.CreateCircleArc"/>.
/// </summary>
public partial class ArcDonutChart
{
    private readonly ArcScopedState<int> _themeRevision = new(0);
    private NodeId _canvasNode = NodeId.None;
    private uint _lastThemeHash;

    /// <summary>Mounted GPU vector canvas node.</summary>
    public NodeId CanvasNode => _canvasNode;

    /// <summary>Sum of all non-negative slice values.</summary>
    public double TotalValue
    {
        get
        {
            var list = Slices;
            if (list is null || list.Count == 0) return 0.0;
            var sum = 0.0;
            for (var i = 0; i < list.Count; i++)
            {
                sum += Math.Max(0.0, ArcChartVectorHelper.Sanitize(list[i].Value));
            }
            return sum;
        }
    }

    private float ResolvedSize => ArcChartVectorHelper.SanitizeDimension(SizePx, 180f, 48f);

    private float ClampedInnerRatio => float.IsFinite(InnerRatio) ? Math.Clamp(InnerRatio, 0f, 0.88f) : 0.62f;

    private bool ShowCenterOverlay => ClampedInnerRatio >= 0.32f
        && (!string.IsNullOrWhiteSpace(EffectiveCenterValue) || !string.IsNullOrWhiteSpace(CenterLabel));

    private string EffectiveCenterValue => !string.IsNullOrWhiteSpace(CenterValue)
        ? CenterValue
        : (TotalValue > 0.0 ? ArcChartVectorHelper.FormatCompact(TotalValue) : string.Empty);

    internal IReadOnlyList<ArcChartLegendItem> LegendItems
    {
        get
        {
            _ = _themeRevision.Value;
            var list = Slices;
            if (list is null || list.Count == 0) return Array.Empty<ArcChartLegendItem>();

            var token = ResolveCurrentChartToken();
            var total = TotalValue;
            var items = new ArcChartLegendItem[list.Count];
            for (var i = 0; i < list.Count; i++)
            {
                var pt = list[i];
                var positive = Math.Max(0.0, ArcChartVectorHelper.Sanitize(pt.Value));
                var pct = total > 1e-9 ? ArcChartVectorHelper.FormatPercent(positive / total) : "0%";
                items[i] = new ArcChartLegendItem(
                    Index: i,
                    Label: pt.Label,
                    ValueText: $"{ArcChartVectorHelper.FormatCompact(positive)} ({pct})",
                    SwatchColor: ArcChartVectorHelper.ResolvePointColor(pt, i, in token),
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
            _ = Title;
            _ = Slices;
            _ = SizePx;
            _ = InnerRatio;
            _ = CenterLabel;
            _ = CenterValue;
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
        var count = Slices?.Count ?? 0;
        var name = string.IsNullOrWhiteSpace(Title) ? "Donut chart" : Title;
        var value = string.Format(
            CultureInfo.InvariantCulture,
            "{0} slices, total {1}",
            count,
            ArcChartVectorHelper.FormatCompact(TotalValue));
        ApplyRootSemantics(arena, rootNode, role: SemanticsRole.Group, name: name, value: value);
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

        var size = ResolvedSize;
        var token = ResolveCurrentChartToken();
        var cx = size * 0.5f;
        var cy = size * 0.5f;
        var outerR = MathF.Max(12f, size * 0.45f);
        var innerR = outerR * ClampedInnerRatio;
        var thickness = MathF.Max(2f, outerR - innerR);
        var midR = innerR + thickness * 0.5f;

        var list = Slices;
        var layers = new List<VectorPathLayer>((list?.Count ?? 0) + 1);

        // Background ring track
        var trackPath = VectorPath.CreateCircleArc(cx, cy, midR, -90f, 360f);
        layers.Add(ArcChartVectorHelper.CreateStrokeLayer(trackPath, size, size, token.Track, thickness, opacity: 0.45f, cap: VectorStrokeCap.Butt));

        var total = TotalValue;
        if (list is not null && total > 1e-9)
        {
            var positiveCount = 0;
            for (var i = 0; i < list.Count; i++)
            {
                if (ArcChartVectorHelper.Sanitize(list[i].Value) > 0.0) positiveCount++;
            }

            var gapDeg = positiveCount > 1 ? 1.6f : 0f;
            var cursorDeg = -90f;

            for (var i = 0; i < list.Count; i++)
            {
                var v = Math.Max(0.0, ArcChartVectorHelper.Sanitize(list[i].Value));
                if (v <= 1e-9) continue;

                var rawSweep = (float)(v / total * 360.0);
                var effectiveGap = rawSweep > gapDeg * 2.2f ? gapDeg : 0f;
                var drawStart = cursorDeg + effectiveGap * 0.5f;
                var drawSweep = MathF.Max(0.5f, rawSweep - effectiveGap);
                cursorDeg += rawSweep;

                var color = ArcChartVectorHelper.ResolvePointColor(list[i], i, in token);
                var slicePath = VectorPath.CreateCircleArc(cx, cy, midR, drawStart, drawSweep);
                layers.Add(ArcChartVectorHelper.CreateStrokeLayer(
                    slicePath,
                    size,
                    size,
                    color,
                    thickness,
                    cap: VectorStrokeCap.Butt));
            }
        }

        VectorPathTable.For(arena).Set(arena, _canvasNode, new NodeVectorPathSpec(layers.ToArray()));
    }
}
