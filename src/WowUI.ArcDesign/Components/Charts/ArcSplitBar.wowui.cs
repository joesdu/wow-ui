using System.Globalization;
using WowUI.Core;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.ArcDesign;

/// <summary>
/// 100% proportional segmented horizontal bar (<c>ArcSplitBar.wowui</c> + <c>ArcSplitBar.wowui.cs</c>)
/// rendered via <see cref="VectorPathTable"/> with AntD-calibrated outer rounding and crisp segment dividers.
/// </summary>
public partial class ArcSplitBar
{
    private readonly ArcScopedState<int> _themeRevision = new(0);
    private NodeId _canvasNode = NodeId.None;
    private uint _lastThemeHash;

    /// <summary>Mounted GPU vector canvas node.</summary>
    public NodeId CanvasNode => _canvasNode;

    /// <summary>Sum of all non-negative segment values.</summary>
    public double TotalValue
    {
        get
        {
            var list = Segments;
            if (list is null || list.Count == 0) return 0.0;
            var sum = 0.0;
            for (var i = 0; i < list.Count; i++)
            {
                sum += Math.Max(0.0, ArcChartVectorHelper.Sanitize(list[i].Value));
            }
            return sum;
        }
    }

    private float ResolvedWidth => ArcChartVectorHelper.SanitizeDimension(WidthPx, 320f, 32f);
    private float ResolvedBarHeight => ArcChartVectorHelper.SanitizeDimension(BarHeightPx, 16f, 6f);

    internal IReadOnlyList<ArcChartLegendItem> LegendItems
    {
        get
        {
            _ = _themeRevision.Value;
            var list = Segments;
            if (list is null || list.Count == 0) return Array.Empty<ArcChartLegendItem>();

            var token = ResolveCurrentChartToken();
            var total = TotalValue;
            var items = new ArcChartLegendItem[list.Count];
            for (var i = 0; i < list.Count; i++)
            {
                var seg = list[i];
                var v = Math.Max(0.0, ArcChartVectorHelper.Sanitize(seg.Value));
                var pct = total > 1e-9 ? ArcChartVectorHelper.FormatPercent(v / total) : "0%";
                items[i] = new ArcChartLegendItem(
                    Index: i,
                    Label: seg.Label,
                    ValueText: pct,
                    SwatchColor: ArcChartVectorHelper.ResolvePointColor(seg, i, in token),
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
            _ = Segments;
            _ = WidthPx;
            _ = BarHeightPx;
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
        var count = Segments?.Count ?? 0;
        ApplyRootSemantics(
            arena,
            rootNode,
            role: SemanticsRole.Group,
            name: "Split bar",
            value: string.Format(CultureInfo.InvariantCulture, "{0} segments", count));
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
        var h = ResolvedBarHeight;
        var token = ResolveCurrentChartToken();
        var outerR = MathF.Min(token.RadiusControl, h * 0.5f);

        var layers = new List<VectorPathLayer>((Segments?.Count ?? 0) + 1);

        var trackBuilder = new VectorPathBuilder(12);
        ArcChartVectorHelper.AppendRoundedRect(trackBuilder, 0f, 0f, w, h, outerR);
        layers.Add(ArcChartVectorHelper.CreateFillLayer(trackBuilder.Build(), w, h, token.Track, opacity: 0.45f));

        var list = Segments;
        var total = TotalValue;
        if (list is not null && total > 1e-9)
        {
            var activeIndices = new List<int>(list.Count);
            for (var i = 0; i < list.Count; i++)
            {
                if (ArcChartVectorHelper.Sanitize(list[i].Value) > 1e-9)
                {
                    activeIndices.Add(i);
                }
            }

            if (activeIndices.Count > 0)
            {
                const float gap = 2f;
                var totalGaps = MathF.Max(0f, (activeIndices.Count - 1) * gap);
                var usableW = MathF.Max(4f, w - totalGaps);
                var cursorX = 0f;

                for (var k = 0; k < activeIndices.Count; k++)
                {
                    var idx = activeIndices[k];
                    var seg = list[idx];
                    var ratio = Math.Max(0.0, ArcChartVectorHelper.Sanitize(seg.Value)) / total;
                    var segW = k == activeIndices.Count - 1
                        ? MathF.Max(1f, w - cursorX)
                        : MathF.Max(1f, (float)ratio * usableW);

                    var leftR = k == 0 ? outerR : 1.5f;
                    var rightR = k == activeIndices.Count - 1 ? outerR : 1.5f;
                    var color = ArcChartVectorHelper.ResolvePointColor(seg, idx, in token);

                    var segBuilder = new VectorPathBuilder(14);
                    ArcChartVectorHelper.AppendSelectiveRoundedRect(segBuilder, cursorX, 0f, segW, h, leftR, rightR);
                    layers.Add(ArcChartVectorHelper.CreateFillLayer(segBuilder.Build(), w, h, color));

                    cursorX += segW + gap;
                }
            }
        }

        VectorPathTable.For(arena).Set(arena, _canvasNode, new NodeVectorPathSpec(layers.ToArray()));
    }
}
