using BenchmarkDotNet.Attributes;
using WowUI.Controls;
using WowUI.Core;
using WowUI.Layout;
using WowUI.Reactive;

namespace WowUI.Benchmarks;

/// <summary>
/// Benchmarks for M10-01 100,000-item virtualized list scrolling:
/// <see cref="ScrollViewController.ScrollBy"/> + <see cref="KeyedListReconciler{TItem, TKey}"/> window update +
/// <see cref="FlexLayoutEngine.ComputeLayout"/> + <see cref="VirtualListHost{TItem, TKey}.SyncWithLayout"/>
/// for both fixed-height O(1) and variable-height O(log N) Fenwick-tree indices.
/// </summary>
[MemoryDiagnoser]
public class VirtualListScrollBenchmarks : IDisposable
{
    private const int TotalItems = 100_000;
    private const float ViewportWidth = 400f;
    private const float ViewportHeight = 600f;
    private const float FixedItemHeight = 40f;
    private const float ScrollStepPx = 120f;

    private readonly record struct BenchListItem(int Id, string Title);

    private ReactiveScheduler _scheduler = null!;

    private NodeArena _fixedArena = null!;
    private FlexLayoutEngine _fixedLayout = null!;
    private NodeId _fixedRoot;
    private VirtualListHost<BenchListItem, int>? _fixedHost;
    private float _fixedDirection = 1f;

    private NodeArena _varArena = null!;
    private FlexLayoutEngine _varLayout = null!;
    private NodeId _varRoot;
    private VirtualListHost<BenchListItem, int>? _varHost;
    private float _varDirection = 1f;
    private bool _disposed;

    /// <summary>Populates 100,000 items into fixed-height and variable-height <see cref="VirtualListHost{TItem, TKey}"/> instances.</summary>
    [GlobalSetup]
    public void Setup()
    {
        _scheduler = new ReactiveScheduler();
        using var scope = _scheduler.EnterScope();

        var items = new BenchListItem[TotalItems];
        var variableHeights = new float[TotalItems];
        for (var i = 0; i < TotalItems; i++)
        {
            items[i] = new BenchListItem(i, $"Row #{i}");
            variableHeights[i] = 28f + (i % 5) * 12f; // 28, 40, 52, 64, 76 px
        }

        // 1. Fixed-height 100,000-item virtual list (4,000,000 px logical height)
        _fixedArena = new NodeArena(initialCapacity: 256);
        _fixedLayout = new FlexLayoutEngine();
        _fixedRoot = _fixedArena.CreateNode(ElementTag.Root, "FixedListRoot");
        var fixedScroller = _fixedArena.CreateNode(ElementTag.ScrollView, "FixedScroller");
        _fixedArena.GetLayoutSpec(fixedScroller) = new NodeLayoutSpec
        {
            HasExplicitWidth = true,
            HasExplicitHeight = true,
            Width = ViewportWidth,
            Height = ViewportHeight
        };
        _fixedArena.AppendChild(_fixedRoot, fixedScroller);

        _fixedHost = new VirtualListHost<BenchListItem, int>(
            _fixedArena,
            fixedScroller,
            keySelector: static item => item.Id,
            mountItem: static (BenchListItem item, int _, ref ComponentMountContext ctx, NodeId parent, NodeId insertBefore, ref DisposableBag _) =>
            {
                var row = ctx.CreateElement(ElementTag.Div);
                ref var spec = ref ctx.Arena.GetLayoutSpec(row);
                spec.HasExplicitHeight = true;
                spec.Height = FixedItemHeight;
                ctx.AttachChild(parent, row, insertBefore);
                ctx.CreateText(row, item.Title);
            },
            options: new VirtualListOptions
            {
                FixedItemHeight = FixedItemHeight,
                Overscan = 3
            },
            scheduler: _scheduler);

        _fixedHost.SetItems(items);
        _fixedLayout.ComputeLayout(_fixedArena, _fixedRoot, ViewportWidth, ViewportHeight);
        _fixedHost.SyncWithLayout();

        // 2. Variable-height 100,000-item virtual list backed by O(log N) Fenwick tree
        _varArena = new NodeArena(initialCapacity: 256);
        _varLayout = new FlexLayoutEngine();
        _varRoot = _varArena.CreateNode(ElementTag.Root, "VarListRoot");
        var varScroller = _varArena.CreateNode(ElementTag.ScrollView, "VarScroller");
        _varArena.GetLayoutSpec(varScroller) = new NodeLayoutSpec
        {
            HasExplicitWidth = true,
            HasExplicitHeight = true,
            Width = ViewportWidth,
            Height = ViewportHeight
        };
        _varArena.AppendChild(_varRoot, varScroller);

        _varHost = new VirtualListHost<BenchListItem, int>(
            _varArena,
            varScroller,
            keySelector: static item => item.Id,
            mountItem: (BenchListItem item, int globalIndex, ref ComponentMountContext ctx, NodeId parent, NodeId insertBefore, ref DisposableBag _) =>
            {
                var row = ctx.CreateElement(ElementTag.Div);
                ref var spec = ref ctx.Arena.GetLayoutSpec(row);
                spec.HasExplicitHeight = true;
                spec.Height = variableHeights[globalIndex];
                ctx.AttachChild(parent, row, insertBefore);
                ctx.CreateText(row, item.Title);
            },
            options: new VirtualListOptions
            {
                ItemHeightProvider = index => variableHeights[index],
                Overscan = 3
            },
            scheduler: _scheduler);

        _varHost.SetItems(items);
        _varLayout.ComputeLayout(_varArena, _varRoot, ViewportWidth, ViewportHeight);
        _varHost.SyncWithLayout();

        if (_fixedHost.ItemCount != TotalItems
            || _varHost.ItemCount != TotalItems
            || !_varHost.UsesVariableHeights
            || _fixedArena.ActiveCount > 64
            || _varArena.ActiveCount > 64)
        {
            throw new InvalidOperationException(
                $"VirtualList invariant failed: fixedItems={_fixedHost.ItemCount}, varItems={_varHost.ItemCount}, fixedNodes={_fixedArena.ActiveCount}, varNodes={_varArena.ActiveCount}.");
        }
    }

    /// <summary>Incremental 120 px scroll step across a 100,000-item fixed-height virtual list (window reconcile + layout + sync).</summary>
    [Benchmark(Description = "VirtualList Scroll Step Fixed-Height (100,000 items)")]
    public int ScrollStepFixedHeight100k()
    {
        var host = _fixedHost!;
        var scroller = host.ScrollController;
        var currentY = scroller.ScrollOffsetY;
        var maxY = scroller.Bounds.MaxScrollY;

        if (_fixedDirection > 0f && currentY + ScrollStepPx >= maxY)
        {
            _fixedDirection = -1f;
        }
        else if (_fixedDirection < 0f && currentY - ScrollStepPx <= 0f)
        {
            _fixedDirection = 1f;
        }

        _ = scroller.ScrollBy(0f, _fixedDirection * ScrollStepPx);
        _ = _fixedLayout.ComputeLayout(_fixedArena, _fixedRoot, ViewportWidth, ViewportHeight);
        host.SyncWithLayout();
        return host.MountedItemCount;
    }

    /// <summary>Incremental 120 px scroll step across a 100,000-item variable-height Fenwick-tree virtual list.</summary>
    [Benchmark(Description = "VirtualList Scroll Step Variable-Height Fenwick (100,000 items)")]
    public int ScrollStepVariableHeightFenwick100k()
    {
        var host = _varHost!;
        var scroller = host.ScrollController;
        var currentY = scroller.ScrollOffsetY;
        var maxY = scroller.Bounds.MaxScrollY;

        if (_varDirection > 0f && currentY + ScrollStepPx >= maxY)
        {
            _varDirection = -1f;
        }
        else if (_varDirection < 0f && currentY - ScrollStepPx <= 0f)
        {
            _varDirection = 1f;
        }

        _ = scroller.ScrollBy(0f, _varDirection * ScrollStepPx);
        _ = _varLayout.ComputeLayout(_varArena, _varRoot, ViewportWidth, ViewportHeight);
        host.SyncWithLayout();
        return host.MountedItemCount;
    }

    /// <summary>Disposes virtual list hosts and scheduler scope after BenchmarkDotNet execution.</summary>
    [GlobalCleanup]
    public void Cleanup() => Dispose();

    /// <inheritdoc />
    public void Dispose()
    {
        Dispose(disposing: true);
        GC.SuppressFinalize(this);
    }

    /// <summary>Releases managed benchmark resources.</summary>
    protected virtual void Dispose(bool disposing)
    {
        if (_disposed)
        {
            return;
        }

        if (disposing)
        {
            _fixedHost?.Dispose();
            _fixedHost = null;
            _varHost?.Dispose();
            _varHost = null;
        }

        _disposed = true;
    }
}
