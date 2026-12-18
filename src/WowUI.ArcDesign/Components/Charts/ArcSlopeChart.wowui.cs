using System.Globalization;
using WowUI.Core;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.ArcDesign;

/// <summary>
/// Before-vs-after slope comparison chart (<c>ArcSlopeChart.wowui</c> + <c>ArcSlopeChart.wowui.cs</c>)
/// drawing paired vertical axes, connecting slope lines, and anchored endpoint nodes via <see cref="VectorPathTable"/>.
/// </summary>
public partial class ArcSlopeChart
{
    private readonly ArcScopedState<int> _themeRevision = new(0);
    private NodeId _canvasNode = NodeId.None;
    private uint _lastThemeHash;

    /// <summary>Mounted GPU vector canvas node.</summary>
    public NodeId CanvasNode => _canvasNode;

    private float ResolvedWidth => ArcChartVectorHelper.SanitizeDimension(WidthPx, 300f, 64f);
    private float ResolvedHeight => ArcChartVectorHelper.SanitizeDimension(HeightPx, 200f, 48f);

    internal IReadOnlyList<ArcChartLegendItem> LegendItems
    {
        get
        {
            _ = _themeRevision.Value;
            var list = Items;
            if (list is null || list.Count == 0) return Array.Empty<ArcChartLegendItem>();

            var token = ResolveCurrentChartToken();
            var entries = new ArcChartLegendItem[list.Count];
            for (var i = 0; i < list.Count; i++)
            {
                var item = list[i];
                var start = ArcChartVectorHelper.Sanitize(item.StartValue);
                var end = ArcChartVectorHelper.Sanitize(item.EndValue);
                var delta = end - start;
                var sign = delta > 0.0 ? "+" : string.Empty;
                entries[i] = new ArcChartLegendItem(
                    Index: i,
                    Label: item.Label,
                    ValueText: $"{ArcChartVectorHelper.FormatCompact(start)} -> {ArcChartVectorHelper.FormatCompact(end)} ({sign}{ArcChartVectorHelper.FormatCompact(delta)})",
                    SwatchColor: ArcChartVectorHelper.ResolveSlopeColor(item, i, in token),
                    Selected: false);
            }
            return entries;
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
            _ = Items;
            _ = LeftTitle;
            _ = RightTitle;
            _ = WidthPx;
            _ = HeightPx;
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
        var count = Items?.Count ?? 0;
        var name = $"{LeftTitle} vs {RightTitle}";
        ApplyRootSemantics(
            arena,
            rootNode,
            role: SemanticsRole.Group,
            name: name,
            value: string.Format(CultureInfo.InvariantCulture, "{0} comparisons", count));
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

        var w = ResolvedWidth;
        var h = ResolvedHeight;
        var token = ResolveCurrentChartToken();

        var padX = MathF.Max(20f, w * 0.14f);
        const float padY = 14f;
        var leftX = padX;
        var rightX = w - padX;
        var topY = padY;
        var bottomY = h - padY;
        var plotH = MathF.Max(12f, bottomY - topY);

        var list = Items;
        var layers = new List<VectorPathLayer>((list?.Count ?? 0) * 2 + 2);

        // Left & right vertical rails
        var railsBuilder = new VectorPathBuilder(8);
        railsBuilder.MoveTo(leftX, topY).LineTo(leftX, bottomY)
            .MoveTo(rightX, topY).LineTo(rightX, bottomY);
        layers.Add(ArcChartVectorHelper.CreateStrokeLayer(railsBuilder.Build(), w, h, token.AxisLine, 1.25f));

        // Subtle horizontal midpoint guide
        var midY = topY + plotH * 0.5f;
        var guideBuilder = new VectorPathBuilder(16);
        ArcChartVectorHelper.AppendDashedLine(guideBuilder, leftX, midY, rightX, midY, 4f, 4f);
        layers.Add(ArcChartVectorHelper.CreateStrokeLayer(guideBuilder.Build(), w, h, token.GridLine, 1f));

        if (list is not null && list.Count > 0)
        {
            var minVal = double.PositiveInfinity;
            var maxVal = double.NegativeInfinity;
            for (var i = 0; i < list.Count; i++)
            {
                var a = ArcChartVectorHelper.Sanitize(list[i].StartValue);
                var b = ArcChartVectorHelper.Sanitize(list[i].EndValue);
                if (a < minVal) minVal = a;
                if (b < minVal) minVal = b;
                if (a > maxVal) maxVal = a;
                if (b > maxVal) maxVal = b;
            }

            var span = maxVal - minVal;
            if (span <= 1e-9)
            {
                minVal -= 1.0;
                span = 2.0;
            }

            var dotR = token.MarkerRadius + 0.75f;
            for (var i = 0; i < list.Count; i++)
            {
                var item = list[i];
                var a = ArcChartVectorHelper.Sanitize(item.StartValue);
                var b = ArcChartVectorHelper.Sanitize(item.EndValue);
                var y1 = bottomY - (float)((a - minVal) / span) * plotH;
                var y2 = bottomY - (float)((b - minVal) / span) * plotH;
                var color = ArcChartVectorHelper.ResolveSlopeColor(item, i, in token);

                var lineBuilder = new VectorPathBuilder(4);
                lineBuilder.MoveTo(leftX, y1).LineTo(rightX, y2);
                layers.Add(ArcChartVectorHelper.CreateStrokeLayer(lineBuilder.Build(), w, h, color, token.SeriesStrokeWidth));

                var dotsBuilder = new VectorPathBuilder(16);
                ArcChartVectorHelper.AppendCircle(dotsBuilder, leftX, y1, dotR);
                ArcChartVectorHelper.AppendCircle(dotsBuilder, rightX, y2, dotR);
                layers.Add(ArcChartVectorHelper.CreateFillLayer(
                    dotsBuilder.Build(),
                    w,
                    h,
                    color,
                    strokeColor: token.Surface,
                    strokeWidth: 1.5f));
            }
        }

        VectorPathTable.For(arena).Set(arena, _canvasNode, new NodeVectorPathSpec(layers.ToArray()));
    }
}
