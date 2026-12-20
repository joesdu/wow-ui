using System.Globalization;
using WowUI.Core;
using WowUI.Layout;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.ArcDesign;

/// <summary>Projected virtualized tile entry inside <see cref="ArcVirtualizingUniformWrapPanel"/>.</summary>
public readonly record struct ArcVirtualizedWrapItem(int Index, string Label);

/// <summary>
/// Virtualized uniform wrap-grid container (<c>ArcVirtualizingUniformWrapPanel.wowui</c> +
/// <c>ArcVirtualizingUniformWrapPanel.wowui.cs</c>) materializing only the visible viewport slice
/// (plus <see cref="OverscanRows"/>) from arbitrarily large <see cref="TotalCount"/> collections.
/// </summary>
public partial class ArcVirtualizingUniformWrapPanel
{
    private NodeId _viewportNode = NodeId.None;
    private NodeId _gridNode = NodeId.None;

    /// <summary>Viewport container <see cref="NodeId"/>.</summary>
    public NodeId ViewportNode => _viewportNode;

    /// <summary>Inner virtualized grid <see cref="NodeId"/>.</summary>
    public NodeId GridNode => _gridNode;

    private float SafeItemWidth => float.IsFinite(ItemWidth) && ItemWidth > 1f ? ItemWidth : 120f;
    private float SafeItemHeight => float.IsFinite(ItemHeight) && ItemHeight > 1f ? ItemHeight : 80f;
    private float SafeViewportWidth => float.IsFinite(ViewportWidth) && ViewportWidth > 1f ? ViewportWidth : 480f;
    private float SafeViewportHeight => float.IsFinite(ViewportHeight) && ViewportHeight > 1f ? ViewportHeight : 320f;
    private float SafeGapPx => float.IsFinite(GapPx) && GapPx >= 0f ? GapPx : 0f;
    private float SafeScrollY => float.IsFinite(ScrollOffsetY) && ScrollOffsetY > 0f ? ScrollOffsetY : 0f;
    private int SafeTotalCount => Math.Max(0, TotalCount);

    /// <summary>Number of uniform columns fitting in the current <see cref="ViewportWidth"/>.</summary>
    public int ColumnsPerRow
    {
        get
        {
            var gap = SafeGapPx;
            return Math.Max(1, (int)MathF.Floor((SafeViewportWidth + gap) / (SafeItemWidth + gap)));
        }
    }

    /// <summary>Total number of logical rows required for <see cref="TotalCount"/> items.</summary>
    public int TotalRows
    {
        get
        {
            var count = SafeTotalCount;
            if (count == 0) return 0;
            var cols = ColumnsPerRow;
            return (count + cols - 1) / cols;
        }
    }

    /// <summary>Total scrollable height of all virtual rows in logical pixels.</summary>
    public float TotalContentHeight
    {
        get
        {
            var rows = TotalRows;
            if (rows == 0) return 0f;
            return rows * SafeItemHeight + (rows - 1) * SafeGapPx;
        }
    }

    /// <summary>First materialized zero-based item index in the active viewport window.</summary>
    public int VisibleStartIndex
    {
        get
        {
            var count = SafeTotalCount;
            if (count == 0) return 0;
            ComputeVisibleRowRange(out var firstRow, out _);
            return Math.Clamp(firstRow * ColumnsPerRow, 0, count - 1);
        }
    }

    /// <summary>Last materialized zero-based item index (inclusive) in the active viewport window, or <c>-1</c> when empty.</summary>
    public int VisibleEndIndex
    {
        get
        {
            var count = SafeTotalCount;
            if (count == 0) return -1;
            ComputeVisibleRowRange(out var firstRow, out var lastRow);
            var cols = ColumnsPerRow;
            var start = Math.Clamp(firstRow * cols, 0, count - 1);
            return Math.Clamp((lastRow + 1) * cols - 1, start, count - 1);
        }
    }

    /// <summary>Number of currently materialized items in the active viewport window.</summary>
    public int VisibleItemCount
    {
        get
        {
            var count = SafeTotalCount;
            if (count == 0) return 0;
            return Math.Max(0, VisibleEndIndex - VisibleStartIndex + 1);
        }
    }

    /// <summary>Height in pixels of the top virtualization spacer preceding the visible rows.</summary>
    public float TopSpacerHeight
    {
        get
        {
            if (SafeTotalCount == 0) return 0f;
            ComputeVisibleRowRange(out var firstRow, out _);
            return firstRow * (SafeItemHeight + SafeGapPx);
        }
    }

    /// <summary>Height in pixels of the bottom virtualization spacer following the visible rows.</summary>
    public float BottomSpacerHeight
    {
        get
        {
            var rows = TotalRows;
            if (rows == 0) return 0f;
            ComputeVisibleRowRange(out _, out var lastRow);
            var remainingRows = Math.Max(0, rows - 1 - lastRow);
            return remainingRows * (SafeItemHeight + SafeGapPx);
        }
    }

    /// <summary>Materialized slice of items strictly within <c>[VisibleStartIndex..VisibleEndIndex]</c>.</summary>
    public IReadOnlyList<ArcVirtualizedWrapItem> VisibleItems
    {
        get
        {
            var count = SafeTotalCount;
            if (count == 0) return Array.Empty<ArcVirtualizedWrapItem>();

            var start = VisibleStartIndex;
            var end = VisibleEndIndex;
            if (end < start) return Array.Empty<ArcVirtualizedWrapItem>();

            var len = end - start + 1;
            var result = new ArcVirtualizedWrapItem[len];
            var provider = ItemLabelProvider;
            for (var i = 0; i < len; i++)
            {
                var idx = start + i;
                var label = provider is not null
                    ? (provider(idx) ?? string.Empty)
                    : string.Create(CultureInfo.InvariantCulture, $"Item {idx + 1}");
                result[i] = new ArcVirtualizedWrapItem(idx, label);
            }
            return result;
        }
    }

    /// <summary>Scrolls the virtualized viewport so item <paramref name="index"/> is positioned near the top.</summary>
    public void ScrollToIndex(int index)
    {
        var count = SafeTotalCount;
        if (count == 0)
        {
            ScrollOffsetY = 0f;
            return;
        }
        var clamped = Math.Clamp(index, 0, count - 1);
        var row = clamped / ColumnsPerRow;
        var maxScroll = MathF.Max(0f, TotalContentHeight - SafeViewportHeight);
        ScrollOffsetY = Math.Clamp(row * (SafeItemHeight + SafeGapPx), 0f, maxScroll);
    }

    private void ComputeVisibleRowRange(out int firstRow, out int lastRow)
    {
        var rows = TotalRows;
        if (rows <= 0)
        {
            firstRow = 0;
            lastRow = -1;
            return;
        }

        var stride = MathF.Max(1f, SafeItemHeight + SafeGapPx);
        var overscan = Math.Max(0, OverscanRows);
        var scrollY = SafeScrollY;
        var rawFirst = (int)MathF.Floor(scrollY / stride) - overscan;
        var rawLast = (int)MathF.Ceiling((scrollY + SafeViewportHeight) / stride) - 1 + overscan;
        firstRow = Math.Clamp(rawFirst, 0, rows - 1);
        lastRow = Math.Clamp(rawLast, firstRow, rows - 1);
    }

    private void HandleScroll(RoutedEvent e)
    {
        var maxScroll = MathF.Max(0f, TotalContentHeight - SafeViewportHeight);
        var prev = SafeScrollY;
        var next = Math.Clamp(prev + e.DeltaY, 0f, maxScroll);
        ScrollOffsetY = next;
        if (MountedArena is { } arena && !_viewportNode.IsNone && arena.IsAlive(_viewportNode))
        {
            _ = LayoutStyleTable.SetScrollOffset(arena, _viewportNode, 0f, next);
        }
        if (MathF.Abs(next - prev) > 0.01f)
        {
            e.PreventDefault();
            e.StopPropagation();
        }
    }

    private void HandleItemClick(int index) => OnItemClick?.Invoke(index);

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
            _ = TotalCount;
            _ = ItemWidth;
            _ = ItemHeight;
            _ = ViewportWidth;
            _ = ViewportHeight;
            var scrollY = SafeScrollY;
            _ = GapPx;
            SyncGridTracks(arena);
            if (!_viewportNode.IsNone && arena.IsAlive(_viewportNode))
            {
                _ = LayoutStyleTable.SetScrollOffset(arena, _viewportNode, 0f, scrollY);
            }
            SyncSemantics(arena, rootNode);
        }, scheduler));

        BindConfigThemeIfPresent(arena, rootNode, ref disposables);
    }

    private void SyncGridTracks(NodeArena arena)
    {
        if (_gridNode.IsNone || !arena.IsAlive(_gridNode)) return;
        ref var ext = ref LayoutStyleTable.For(arena).GetMut(arena, _gridNode);
        ext.Display = LayoutDisplayMode.Grid;
        ext.GridAutoFlow = GridAutoFlow.Row;
        ext.GridTemplateColumns = GridTemplateTracks.Repeat(ColumnsPerRow, GridTrackSize.Px(SafeItemWidth));
        ext.SetGap(SafeGapPx);
        arena.MarkDirty(_gridNode, DirtyFlags.Layout);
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
        SyncGridTracks(arena);
    }

    protected override void SyncSemantics(NodeArena arena, NodeId rootNode)
    {
        if (rootNode.IsNone || !arena.IsAlive(rootNode)) return;
        ApplyRootSemantics(
            arena,
            rootNode,
            role: SemanticsRole.List,
            name: "Virtualized Wrap Panel",
            value: string.Create(CultureInfo.InvariantCulture, $"{VisibleItemCount} / {SafeTotalCount} items"));
    }
}
