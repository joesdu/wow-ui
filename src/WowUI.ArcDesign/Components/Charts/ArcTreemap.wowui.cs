using System.Globalization;
using WowUI.Core;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.ArcDesign;

/// <summary>
/// Hierarchical proportional rectangle treemap (<c>ArcTreemap.wowui</c> + <c>ArcTreemap.wowui.cs</c>)
/// computing balanced low-aspect-ratio partitions and rendering crisp tiles via <see cref="VectorPathTable"/>.
/// </summary>
public partial class ArcTreemap
{
    private readonly record struct IndexedEntry(int OriginalIndex, ArcChartPoint Point, double Value);

    private readonly ArcScopedState<int> _themeRevision = new(0);
    private NodeId _canvasNode = NodeId.None;
    private uint _lastThemeHash;
    private (string Label, double Value, LayoutRect Rect)[] _computedTiles = Array.Empty<(string, double, LayoutRect)>();

    /// <summary>Mounted GPU vector canvas node.</summary>
    public NodeId CanvasNode => _canvasNode;

    /// <summary>Most recently computed proportional tile rectangles in canvas coordinates.</summary>
    public IReadOnlyList<(string Label, double Value, LayoutRect Rect)> ComputedTiles => _computedTiles;

    private float ResolvedWidth => ArcChartVectorHelper.SanitizeDimension(WidthPx, 320f, 48f);
    private float ResolvedHeight => ArcChartVectorHelper.SanitizeDimension(HeightPx, 200f, 48f);

    internal IReadOnlyList<ArcChartLegendItem> LegendItems
    {
        get
        {
            _ = _themeRevision.Value;
            var list = Items;
            if (list is null || list.Count == 0) return Array.Empty<ArcChartLegendItem>();

            var total = 0.0;
            for (var i = 0; i < list.Count; i++)
            {
                total += Math.Max(0.0, ArcChartVectorHelper.Sanitize(list[i].Value));
            }

            var token = ResolveCurrentChartToken();
            var entries = new ArcChartLegendItem[list.Count];
            for (var i = 0; i < list.Count; i++)
            {
                var pt = list[i];
                var v = Math.Max(0.0, ArcChartVectorHelper.Sanitize(pt.Value));
                var share = total > 1e-9 ? ArcChartVectorHelper.FormatPercent(v / total) : "0%";
                entries[i] = new ArcChartLegendItem(
                    Index: i,
                    Label: pt.Label,
                    ValueText: share,
                    SwatchColor: ArcChartVectorHelper.ResolvePointColor(pt, i, in token),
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
            _ = Title;
            _ = Items;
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
        var name = string.IsNullOrWhiteSpace(Title) ? "Treemap" : Title;
        ApplyRootSemantics(
            arena,
            rootNode,
            role: SemanticsRole.Group,
            name: name,
            value: string.Format(CultureInfo.InvariantCulture, "{0} tiles", count));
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
        var list = Items;

        if (list is null || list.Count == 0)
        {
            _computedTiles = Array.Empty<(string, double, LayoutRect)>();
            var emptyBuilder = new VectorPathBuilder(12);
            ArcChartVectorHelper.AppendRoundedRect(emptyBuilder, 1f, 1f, w - 2f, h - 2f, token.RadiusSM);
            var emptyLayer = ArcChartVectorHelper.CreateFillLayer(emptyBuilder.Build(), w, h, token.SurfaceMuted, token.Border, 1f);
            VectorPathTable.For(arena).SetLayer(arena, _canvasNode, in emptyLayer);
            return;
        }

        var sorted = new List<IndexedEntry>(list.Count);
        var total = 0.0;
        for (var i = 0; i < list.Count; i++)
        {
            var v = Math.Max(0.0, ArcChartVectorHelper.Sanitize(list[i].Value));
            if (v > 1e-9)
            {
                sorted.Add(new IndexedEntry(i, list[i], v));
                total += v;
            }
        }

        if (sorted.Count == 0 || total <= 1e-9)
        {
            _computedTiles = Array.Empty<(string, double, LayoutRect)>();
            var emptyBuilder = new VectorPathBuilder(12);
            ArcChartVectorHelper.AppendRoundedRect(emptyBuilder, 1f, 1f, w - 2f, h - 2f, token.RadiusSM);
            var emptyLayer = ArcChartVectorHelper.CreateFillLayer(emptyBuilder.Build(), w, h, token.SurfaceMuted, token.Border, 1f);
            VectorPathTable.For(arena).SetLayer(arena, _canvasNode, in emptyLayer);
            return;
        }

        sorted.Sort(static (a, b) => b.Value.CompareTo(a.Value));

        var tiles = new List<(IndexedEntry Entry, LayoutRect Rect)>(sorted.Count);
        PartitionTreemap(sorted, 0, sorted.Count, total, new LayoutRect(0f, 0f, w, h), tiles);

        var computed = new (string Label, double Value, LayoutRect Rect)[tiles.Count];
        var layers = new VectorPathLayer[tiles.Count];
        const float gutter = 2f;
        var radius = MathF.Min(token.RadiusSM, 4f);

        for (var i = 0; i < tiles.Count; i++)
        {
            var (entry, rawRect) = tiles[i];
            var inset = MathF.Min(gutter * 0.5f, MathF.Min(rawRect.Width, rawRect.Height) * 0.2f);
            var rx = rawRect.X + inset;
            var ry = rawRect.Y + inset;
            var rw = MathF.Max(1f, rawRect.Width - inset * 2f);
            var rh = MathF.Max(1f, rawRect.Height - inset * 2f);
            var finalRect = new LayoutRect(rx, ry, rw, rh);
            computed[i] = (entry.Point.Label, entry.Value, finalRect);

            var color = ArcChartVectorHelper.ResolvePointColor(entry.Point, entry.OriginalIndex, in token);
            var tileBuilder = new VectorPathBuilder(12);
            ArcChartVectorHelper.AppendRoundedRect(tileBuilder, rx, ry, rw, rh, radius);
            layers[i] = ArcChartVectorHelper.CreateFillLayer(
                tileBuilder.Build(),
                w,
                h,
                color,
                strokeColor: token.Surface,
                strokeWidth: 1f,
                opacity: 0.92f);
        }

        _computedTiles = computed;
        VectorPathTable.For(arena).Set(arena, _canvasNode, new NodeVectorPathSpec(layers));
    }

    private static void PartitionTreemap(
        List<IndexedEntry> items,
        int start,
        int count,
        double totalValue,
        LayoutRect bounds,
        List<(IndexedEntry Entry, LayoutRect Rect)> output)
    {
        if (count <= 0 || bounds.Width <= 0.1f || bounds.Height <= 0.1f) return;

        if (count == 1)
        {
            output.Add((items[start], bounds));
            return;
        }

        // Balanced binary split closest to half of totalValue
        var half = totalValue * 0.5;
        var leftSum = items[start].Value;
        var splitCount = 1;
        while (splitCount < count - 1 && leftSum + items[start + splitCount].Value <= half)
        {
            leftSum += items[start + splitCount].Value;
            splitCount++;
        }

        // Choose whichever side of half is closer
        if (splitCount < count - 1)
        {
            var nextSum = leftSum + items[start + splitCount].Value;
            if (Math.Abs(nextSum - half) < Math.Abs(leftSum - half))
            {
                leftSum = nextSum;
                splitCount++;
            }
        }

        var rightSum = Math.Max(0.0, totalValue - leftSum);
        var ratio = totalValue > 1e-9 ? (float)Math.Clamp(leftSum / totalValue, 0.05, 0.95) : 0.5f;

        LayoutRect firstRect;
        LayoutRect secondRect;
        if (bounds.Width >= bounds.Height)
        {
            var w1 = bounds.Width * ratio;
            firstRect = new LayoutRect(bounds.X, bounds.Y, w1, bounds.Height);
            secondRect = new LayoutRect(bounds.X + w1, bounds.Y, bounds.Width - w1, bounds.Height);
        }
        else
        {
            var h1 = bounds.Height * ratio;
            firstRect = new LayoutRect(bounds.X, bounds.Y, bounds.Width, h1);
            secondRect = new LayoutRect(bounds.X, bounds.Y + h1, bounds.Width, bounds.Height - h1);
        }

        PartitionTreemap(items, start, splitCount, leftSum, firstRect, output);
        PartitionTreemap(items, start + splitCount, count - splitCount, rightSum, secondRect, output);
    }
}
