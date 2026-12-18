using System.Globalization;
using WowUI.Core;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.ArcDesign;

/// <summary>Data item laid out by <see cref="ArcWaterfallPanel"/> using shortest-column greedy balancing.</summary>
public sealed record ArcWaterfallItem(
    string Key,
    string Title,
    float EstimatedHeight = 120f,
    string? Subtitle = null,
    ColorRgba AccentColor = default);

/// <summary>Positioned item entry inside a column bucket of <see cref="ArcWaterfallPanel"/>.</summary>
public readonly record struct ArcWaterfallColumnEntry(
    string UniqueKey,
    int ItemIndex,
    ArcWaterfallItem Item,
    float HeightPx,
    bool HasAccent);

/// <summary>Balanced column bucket produced by <see cref="ArcWaterfallPanel"/>.</summary>
public sealed record ArcWaterfallColumnBucket(
    int ColumnIndex,
    float TotalHeight,
    IReadOnlyList<ArcWaterfallColumnEntry> Entries);

/// <summary>
/// Shortest-column balanced masonry waterfall container (<c>ArcWaterfallPanel.wowui</c> +
/// <c>ArcWaterfallPanel.wowui.cs</c>) distributing variable-height <see cref="ArcWaterfallItem"/> cards
/// evenly across <see cref="Columns"/> columns while preserving deterministic ordering and supporting <c>&lt;slot /&gt;</c>.
/// </summary>
public partial class ArcWaterfallPanel
{
    /// <summary>Number of configured waterfall items.</summary>
    public int ItemCount => Items?.Count ?? 0;

    /// <summary>Effective non-negative column and row gap in logical pixels.</summary>
    public float SafeGapPx => float.IsFinite(GapPx) && GapPx >= 0f ? GapPx : 0f;

    /// <summary>Effective column count (at least 1).</summary>
    public int EffectiveColumns => Math.Max(1, Columns);

    /// <summary>
    /// Shortest-column greedy column assignments (<c>assignment[itemIndex] = columnIndex</c>)
    /// for the current <see cref="Items"/> and <see cref="Columns"/>.
    /// </summary>
    public IReadOnlyList<int> ColumnAssignments
    {
        get
        {
            var src = Items;
            if (src is null || src.Count == 0)
            {
                return Array.Empty<int>();
            }

            var cols = EffectiveColumns;
            var gap = SafeGapPx;
            var heights = new float[cols];
            var assignments = new int[src.Count];

            for (var i = 0; i < src.Count; i++)
            {
                var shortest = FindShortestColumn(heights);
                assignments[i] = shortest;
                heights[shortest] += SanitizeItemHeight(src[i].EstimatedHeight) + gap;
            }
            return assignments;
        }
    }

    /// <summary>Column buckets balanced by cumulative estimated height.</summary>
    public IReadOnlyList<ArcWaterfallColumnBucket> ColumnBuckets
    {
        get
        {
            var src = Items;
            var cols = EffectiveColumns;
            if (src is null || src.Count == 0)
            {
                return Array.Empty<ArcWaterfallColumnBucket>();
            }

            var gap = SafeGapPx;
            var heights = new float[cols];
            var lists = new List<ArcWaterfallColumnEntry>[cols];
            for (var c = 0; c < cols; c++)
            {
                lists[c] = new List<ArcWaterfallColumnEntry>();
            }

            for (var i = 0; i < src.Count; i++)
            {
                var item = src[i];
                var shortest = FindShortestColumn(heights);
                var height = SanitizeItemHeight(item.EstimatedHeight);
                var uniqueKey = string.Create(CultureInfo.InvariantCulture, $"{i}:{item.Key}");
                lists[shortest].Add(new ArcWaterfallColumnEntry(
                    UniqueKey: uniqueKey,
                    ItemIndex: i,
                    Item: item,
                    HeightPx: height,
                    HasAccent: item.AccentColor.A > 0));
                heights[shortest] += (lists[shortest].Count > 1 ? gap : 0f) + height;
            }

            var result = new ArcWaterfallColumnBucket[cols];
            for (var c = 0; c < cols; c++)
            {
                result[c] = new ArcWaterfallColumnBucket(c, heights[c], lists[c]);
            }
            return result;
        }
    }

    private static int FindShortestColumn(float[] heights)
    {
        var shortest = 0;
        for (var c = 1; c < heights.Length; c++)
        {
            if (heights[c] < heights[shortest])
            {
                shortest = c;
            }
        }
        return shortest;
    }

    private static float SanitizeItemHeight(float estimatedHeight)
        => float.IsFinite(estimatedHeight) && estimatedHeight >= 24f ? estimatedHeight : 120f;

    private void HandleItemClick(ArcWaterfallItem item, int index) => OnItemClick?.Invoke(item, index);

    partial void OnBuilding(ref ComponentMountContext ctx, ref DisposableBag disposables)
    {
        AttachArena(ctx.Arena);
    }

    partial void OnBuilt(ref ComponentMountContext ctx, NodeId rootNode, ref DisposableBag disposables)
    {
        var arena = ctx.Arena;
        var scheduler = ReactiveScheduler.Current;
        disposables.Add(new ReactiveEffect(() =>
        {
            _ = Items;
            _ = Columns;
            SyncSemantics(arena, rootNode);
        }, scheduler));

        BindConfigThemeIfPresent(arena, rootNode, ref disposables);
    }

    protected override void RegisterOwnStyleSheet(
        NodeArena arena,
        in ResolvedTheme theme,
        StyleSheetCache cache,
        ArcConfigProvider? config)
    {
        var alias = theme.Alias;
        var globalPatch = config?.GlobalTokenOverride ?? default;
        var token = ArcLayoutToken.FromAlias(in alias, in globalPatch);
        ActiveStyleSheet = RegisterGeneratedStyleSheet(arena, in theme, in token, cache, globalPatch.GetHash());
    }

    protected override void SyncSemantics(NodeArena arena, NodeId rootNode)
    {
        if (rootNode.IsNone || !arena.IsAlive(rootNode)) return;
        ApplyRootSemantics(
            arena,
            rootNode,
            role: SemanticsRole.List,
            name: "Waterfall Panel",
            value: string.Create(CultureInfo.InvariantCulture, $"{ItemCount} items in {EffectiveColumns} columns"));
    }
}
