using System.Globalization;
using WowUI.Core;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.ArcDesign;

/// <summary>
/// Proportional <c>GridSize × GridSize</c> waffle cell grid (<c>ArcWaffleChart.wowui</c> + <c>ArcWaffleChart.wowui.cs</c>)
/// using Hamilton largest-remainder cell allocation and batched per-category GPU <see cref="VectorPath"/> layers.
/// </summary>
public partial class ArcWaffleChart
{
    private readonly ArcScopedState<int> _themeRevision = new(0);
    private NodeId _canvasNode = NodeId.None;
    private uint _lastThemeHash;

    /// <summary>Mounted GPU vector canvas node.</summary>
    public NodeId CanvasNode => _canvasNode;

    private float ResolvedSize => ArcChartVectorHelper.SanitizeDimension(SizePx, 180f, 48f);
    private int EffectiveGridSize => Math.Clamp(GridSize, 2, 24);

    internal IReadOnlyList<ArcChartLegendItem> LegendItems
    {
        get
        {
            _ = _themeRevision.Value;
            var list = Items;
            if (list is null || list.Count == 0) return Array.Empty<ArcChartLegendItem>();

            var totalCells = EffectiveGridSize * EffectiveGridSize;
            var counts = AllocateCells(list, totalCells);
            var token = ResolveCurrentChartToken();
            var items = new ArcChartLegendItem[list.Count];
            for (var i = 0; i < list.Count; i++)
            {
                var share = totalCells > 0 ? ArcChartVectorHelper.FormatPercent(counts[i] / (double)totalCells) : "0%";
                items[i] = new ArcChartLegendItem(
                    Index: i,
                    Label: list[i].Label,
                    ValueText: share,
                    SwatchColor: ArcChartVectorHelper.ResolvePointColor(list[i], i, in token),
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
            _ = Items;
            _ = GridSize;
            _ = SizePx;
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
        var grid = EffectiveGridSize;
        var count = Items?.Count ?? 0;
        ApplyRootSemantics(
            arena,
            rootNode,
            role: SemanticsRole.Group,
            name: "Waffle chart",
            value: string.Format(CultureInfo.InvariantCulture, "{0}x{0} grid, {1} categories", grid, count));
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

    private static int[] AllocateCells(IReadOnlyList<ArcChartPoint> items, int totalCells)
    {
        var result = new int[items.Count];
        var sum = 0.0;
        for (var i = 0; i < items.Count; i++)
        {
            sum += Math.Max(0.0, ArcChartVectorHelper.Sanitize(items[i].Value));
        }
        if (sum <= 1e-9 || totalCells <= 0) return result;

        var remainders = new (int Index, double Rem)[items.Count];
        var assigned = 0;
        for (var i = 0; i < items.Count; i++)
        {
            var exact = Math.Max(0.0, ArcChartVectorHelper.Sanitize(items[i].Value)) / sum * totalCells;
            var floored = (int)Math.Floor(exact);
            result[i] = floored;
            assigned += floored;
            remainders[i] = (i, exact - floored);
        }

        var leftover = totalCells - assigned;
        if (leftover > 0)
        {
            Array.Sort(remainders, static (a, b) => b.Rem.CompareTo(a.Rem));
            for (var i = 0; i < leftover && i < remainders.Length; i++)
            {
                result[remainders[i].Index]++;
            }
        }

        return result;
    }

    private void SyncVector(NodeArena arena)
    {
        if (_canvasNode.IsNone || !arena.IsAlive(_canvasNode)) return;

        var size = ResolvedSize;
        var grid = EffectiveGridSize;
        var totalCells = grid * grid;
        var token = ResolveCurrentChartToken();
        var gap = token.IsCompact ? 2.5f : 3f;
        var cellSize = MathF.Max(2f, (size - gap * (grid - 1)) / grid);
        var radius = MathF.Min(token.RadiusXS, cellSize * 0.28f);

        var list = Items;
        var counts = list is { Count: > 0 } ? AllocateCells(list, totalCells) : Array.Empty<int>();
        var hasAllocated = false;
        for (var i = 0; i < counts.Length; i++)
        {
            if (counts[i] > 0) { hasAllocated = true; break; }
        }

        if (!hasAllocated || list is null)
        {
            var emptyBuilder = new VectorPathBuilder(totalCells * 6);
            for (var cellIdx = 0; cellIdx < totalCells; cellIdx++)
            {
                AppendWaffleCell(emptyBuilder, cellIdx, grid, cellSize, gap, radius);
            }
            var emptyLayer = ArcChartVectorHelper.CreateFillLayer(
                emptyBuilder.Build(),
                size,
                size,
                token.IsDark ? token.SurfaceMuted : token.BorderSubtle,
                token.Border,
                0.5f);
            VectorPathTable.For(arena).SetLayer(arena, _canvasNode, in emptyLayer);
            return;
        }

        var layers = new List<VectorPathLayer>(list.Count);
        var cellCursor = 0;
        for (var i = 0; i < list.Count; i++)
        {
            var n = counts[i];
            if (n <= 0) continue;

            var builder = new VectorPathBuilder(n * 8);
            for (var c = 0; c < n && cellCursor < totalCells; c++, cellCursor++)
            {
                AppendWaffleCell(builder, cellCursor, grid, cellSize, gap, radius);
            }
            var color = ArcChartVectorHelper.ResolvePointColor(list[i], i, in token);
            layers.Add(ArcChartVectorHelper.CreateFillLayer(builder.Build(), size, size, color));
        }

        VectorPathTable.For(arena).Set(arena, _canvasNode, new NodeVectorPathSpec(layers.ToArray()));
    }

    private static void AppendWaffleCell(
        VectorPathBuilder builder,
        int linearIndex,
        int gridSize,
        float cellSize,
        float gap,
        float radius)
    {
        // Fill bottom-to-top, left-to-right
        var rowFromBottom = linearIndex / gridSize;
        var col = linearIndex % gridSize;
        var row = (gridSize - 1) - rowFromBottom;
        var x = col * (cellSize + gap);
        var y = row * (cellSize + gap);
        ArcChartVectorHelper.AppendRoundedRect(builder, x, y, cellSize, cellSize, radius);
    }
}
