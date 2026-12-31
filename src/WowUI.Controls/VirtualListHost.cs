using System.Collections.ObjectModel;
using System.Collections.Specialized;
using WowUI.Core;
using WowUI.Layout;
using WowUI.Reactive;

namespace WowUI.Controls;

/// <summary>
/// Configuration options for <see cref="VirtualListHost{TItem, TKey}"/>.
/// </summary>
public sealed class VirtualListOptions
{
    /// <summary>Fixed height (in logical pixels) per item when <see cref="ItemHeightProvider"/> is null (default <c>40</c>).</summary>
    public float FixedItemHeight { get; init; } = 40f;

    /// <summary>
    /// Optional variable item height provider returning the logical height of the item at a 0-based global index.
    /// When set, <see cref="VirtualListHost{TItem, TKey}"/> maintains an O(N) build / O(log N) query Fenwick tree
    /// for exact prefix-sum offsets and viewport range lookup instead of fixed-height O(1) math.
    /// </summary>
    public Func<int, float>? ItemHeightProvider { get; init; }

    /// <summary>Number of extra buffer items mounted above and below the visible viewport (default <c>3</c>).</summary>
    public int Overscan { get; init; } = 3;

    /// <summary>
    /// Optional fallback viewport height (in logical pixels) used before the first <see cref="FlexLayoutEngine"/> pass
    /// if the scroll container has no explicit height set yet.
    /// </summary>
    public float FallbackViewportHeight { get; init; }

    /// <summary>Horizontal overflow mode applied when creating an internal <see cref="ScrollViewController"/> (default <see cref="OverflowMode.Hidden"/>).</summary>
    public OverflowMode OverflowX { get; init; } = OverflowMode.Hidden;

    /// <summary>Scrolling physics profile applied when creating an internal <see cref="ScrollViewController"/>.</summary>
    public ScrollPhysicsProfile PhysicsProfile { get; init; } = ScrollPhysicsProfile.DesktopSmooth;
}

/// <summary>
/// Layout-wired virtualized list host connecting <see cref="VirtualListEngine"/> (and an O(log N) Fenwick tree for
/// variable item heights) to <see cref="NodeArena"/>, <see cref="FlexLayoutEngine"/>/<see cref="LayoutStyleTable"/>,
/// <see cref="ScrollViewController"/>, and <see cref="KeyedListReconciler{TItem, TKey}"/>.
/// Keeps active arena node count and reactive subscriptions O(visible + overscan) even across 100,000+ items.
/// </summary>
public sealed class VirtualListHost<TItem, TKey> : IDisposable
    where TKey : notnull
{
    private const float HeightEpsilon = 0.001f;
    private readonly bool _ownsScrollController;
    private readonly ReactiveScheduler _scheduler;
    private readonly Func<TItem, TKey> _keySelector;
    private readonly KeyedItemMount<TItem> _userMountItem;
    private readonly KeyedItemUpdate<TItem>? _userUpdateItem;
    private readonly KeyedListReconciler<IndexedVirtualItem, TKey> _reconciler;
    // Reuse the untracked callback because every materialized window shift reaches reconciliation.
    private readonly Func<byte> _reconcileUntracked;

    private float _fixedItemHeight;
    private readonly Func<int, float>? _itemHeightProvider;
    private readonly int _overscan;
    private readonly float _fallbackViewportHeight;
    private readonly VariableHeightIndex? _variableHeights;

    private readonly List<IndexedVirtualItem> _windowBuffer = [with(32)];
    private Dictionary<TKey, MountedItemState> _mountedState;
    private Dictionary<TKey, MountedItemState> _nextMountedState;

    private IReadOnlyList<TItem>? _items;
    private INotifyCollectionChanged? _notifySource;
    private NotifyCollectionChangedEventHandler? _collectionChangedHandler;
    private readonly record struct PendingAnimatedScroll(int Index, ScrollAlignment Alignment);

    private int _pendingDeferredRefresh;
    private float _explicitViewportHeight;
    private float? _pendingScrollOffsetY;
    private PendingAnimatedScroll? _pendingInstantScroll;
    private PendingAnimatedScroll? _pendingAnimatedScroll;
    private bool _hasMountedOnce;
    private bool _disposed;

    /// <summary>
    /// Creates a new <see cref="VirtualListHost{TItem, TKey}"/> inside <paramref name="scrollContainerNode"/>.
    /// Automatically creates the non-shrinking content wrapper, <see cref="TopSpacerNode"/>, keyed visible window,
    /// and <see cref="BottomSpacerNode"/>, and wires scroll events from <paramref name="scrollController"/>
    /// (creating one if null).
    /// </summary>
    public VirtualListHost(
        NodeArena arena,
        NodeId scrollContainerNode,
        Func<TItem, TKey> keySelector,
        KeyedItemMount<TItem> mountItem,
        VirtualListOptions? options = null,
        KeyedItemUpdate<TItem>? updateItem = null,
        ScrollViewController? scrollController = null,
        ReactiveScheduler? scheduler = null,
        IEqualityComparer<TKey>? keyComparer = null)
    {
        ArgumentNullException.ThrowIfNull(arena);
        ArgumentNullException.ThrowIfNull(keySelector);
        ArgumentNullException.ThrowIfNull(mountItem);
        _ = arena.GetDirty(scrollContainerNode);

        var opts = options ?? new VirtualListOptions();
        var fixedHeight = float.IsFinite(opts.FixedItemHeight) && opts.FixedItemHeight > 0f
            ? opts.FixedItemHeight
            : 40f;

        Arena = arena;
        ScrollContainerNode = scrollContainerNode;
        _keySelector = keySelector;
        _userMountItem = mountItem;
        _userUpdateItem = updateItem;
        _scheduler = scheduler ?? ReactiveScheduler.Current;
        _fixedItemHeight = fixedHeight;
        _itemHeightProvider = opts.ItemHeightProvider;
        _overscan = Math.Max(0, opts.Overscan);
        _fallbackViewportHeight = float.IsFinite(opts.FallbackViewportHeight) ? MathF.Max(0f, opts.FallbackViewportHeight) : 0f;

        if (_itemHeightProvider is not null)
        {
            _variableHeights = new VariableHeightIndex();
        }

        var comparer = keyComparer ?? EqualityComparer<TKey>.Default;
        _mountedState = new Dictionary<TKey, MountedItemState>(32, comparer);
        _nextMountedState = new Dictionary<TKey, MountedItemState>(32, comparer);

        // Create non-shrinking vertical content host so item heights are never compressed by the scrollport height.
        ContentNode = arena.CreateNode(ElementTag.Div, "VirtualListContent");
        ref var contentSpec = ref arena.GetLayoutSpec(ContentNode);
        contentSpec.IsFlexRow = false;
        contentSpec.FlexShrink = 0f;
        contentSpec.AlignItems = (byte)AlignItems.Stretch;
        arena.AppendChild(scrollContainerNode, ContentNode);

        TopSpacerNode = arena.CreateNode(ElementTag.Div, "VirtualListTopSpacer");
        ref var topSpec = ref arena.GetLayoutSpec(TopSpacerNode);
        topSpec.HasExplicitHeight = true;
        topSpec.Height = 0f;
        topSpec.FlexShrink = 0f;
        arena.AppendChild(ContentNode, TopSpacerNode);

        BottomSpacerNode = arena.CreateNode(ElementTag.Div, "VirtualListBottomSpacer");
        ref var bottomSpec = ref arena.GetLayoutSpec(BottomSpacerNode);
        bottomSpec.HasExplicitHeight = true;
        bottomSpec.Height = 0f;
        bottomSpec.FlexShrink = 0f;
        arena.AppendChild(ContentNode, BottomSpacerNode);

        if (scrollController is not null)
        {
            if (!ReferenceEquals(scrollController.Arena, arena) || scrollController.ScrollNode != scrollContainerNode)
            {
                throw new ArgumentException("ScrollViewController must belong to the same NodeArena and ScrollContainerNode.", nameof(scrollController));
            }
            ScrollController = scrollController;
            _ownsScrollController = false;
        }
        else
        {
            ScrollController = new ScrollViewController(
                arena,
                scrollContainerNode,
                profile: opts.PhysicsProfile,
                overflowX: opts.OverflowX,
                overflowY: OverflowMode.Scroll,
                attachWheelListener: true,
                overscrollVisualNode: ContentNode);
            _ownsScrollController = true;
        }

        _reconciler = new KeyedListReconciler<IndexedVirtualItem, TKey>(
            arena,
            ContentNode,
            entry => _keySelector(entry.Item),
            MountIndexedItem,
            UpdateIndexedItem,
            trailingAnchor: SlotAnchor.BeforeNode(BottomSpacerNode),
            keyComparer: comparer);
        _reconcileUntracked = ReconcileWindowUntracked;

        ScrollController.Scrolled += OnScrolled;
        ScrollController.BoundsChanged += OnScrollBoundsChanged;
    }

    /// <summary>Arena owning the virtualized list nodes.</summary>
    public NodeArena Arena { get; }

    /// <summary>Scroll container node hosting this virtualized list.</summary>
    public NodeId ScrollContainerNode { get; }

    /// <summary>Non-shrinking inner flex-column wrapper holding <see cref="TopSpacerNode"/>, visible items, and <see cref="BottomSpacerNode"/>.</summary>
    public NodeId ContentNode { get; }

    /// <summary>Spacer node representing the cumulative height of items scrolled above the visible window.</summary>
    public NodeId TopSpacerNode { get; }

    /// <summary>Spacer node representing the cumulative height of items below the visible window.</summary>
    public NodeId BottomSpacerNode { get; }

    /// <summary>Associated <see cref="ScrollViewController"/> driving inertial scroll offsets.</summary>
    public ScrollViewController ScrollController { get; }

    /// <summary>Currently materialized virtual window range and spacer heights.</summary>
    public VirtualRange CurrentRange { get; private set; }

    /// <summary>Total number of logical items in the bound data source.</summary>
    public int ItemCount => _items?.Count ?? 0;

    /// <summary>Number of items currently mounted in the <see cref="NodeArena"/>.</summary>
    public int MountedItemCount => _reconciler.Count;

    /// <summary>True when variable item heights are active via <see cref="VirtualListOptions.ItemHeightProvider"/>.</summary>
    public bool UsesVariableHeights => _variableHeights is not null;

    /// <summary>Total logical content height of all items in the bound data source.</summary>
    public float TotalContentHeight
    {
        get
        {
            var count = ItemCount;
            if (count <= 0)
            {
                return 0f;
            }
            EnsureVariableHeightsSynced(count);
            return _variableHeights is not null
                ? (float)_variableHeights.TotalHeightDouble
                : count * _fixedItemHeight;
        }
    }

    /// <summary>Cumulative items mounted by the underlying <see cref="KeyedListReconciler{TItem, TKey}"/>.</summary>
    public long TotalMountCount => _reconciler.TotalMountCount;

    /// <summary>Cumulative items unmounted/recycled by the underlying <see cref="KeyedListReconciler{TItem, TKey}"/>.</summary>
    public long TotalUnmountCount => _reconciler.TotalUnmountCount;

    /// <summary>Raised whenever the materialized <see cref="VirtualRange"/> changes.</summary>
    public event Action<VirtualRange>? RangeChanged;

    /// <summary>
    /// Binds a data source (<see cref="IReadOnlyList{T}"/>, including <see cref="ObservableCollection{T}"/> or
    /// <see cref="ReadOnlyObservableCollection{T}"/>). Automatically subscribes to <see cref="INotifyCollectionChanged"/>
    /// when implemented and immediately mounts the visible window.
    /// </summary>
    public void SetItems(IReadOnlyList<TItem>? items)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        DetachCollectionChanged();
        _items = items;
        _pendingScrollOffsetY = null;
        _pendingAnimatedScroll = null;

        if (_variableHeights is not null)
        {
            var count = items?.Count ?? 0;
            _variableHeights.Rebuild(count, _itemHeightProvider!);
        }

        if (items is INotifyCollectionChanged notify)
        {
            _notifySource = notify;
            _collectionChangedHandler = OnCollectionChanged;
            notify.CollectionChanged += _collectionChangedHandler;
        }

        RefreshWindow(forceReconcile: true);
    }

    /// <summary>
    /// Updates the fixed item height (in logical pixels) when variable item heights are not active,
    /// refreshing spacers and the visible window if changed.
    /// </summary>
    public void UpdateFixedItemHeight(float fixedItemHeight)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (!float.IsFinite(fixedItemHeight) || fixedItemHeight <= 0f)
        {
            return;
        }
        if (MathF.Abs(fixedItemHeight - _fixedItemHeight) > HeightEpsilon)
        {
            _fixedItemHeight = fixedItemHeight;
            RefreshWindow(forceReconcile: false);
        }
    }

    /// <summary>
    /// Overrides the viewport height explicitly (pass <c>0</c> to return to automatic layout-driven detection).
    /// </summary>
    public void UpdateViewportHeight(float viewportHeight)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        var next = float.IsFinite(viewportHeight) ? MathF.Max(0f, viewportHeight) : 0f;
        if (MathF.Abs(next - _explicitViewportHeight) > HeightEpsilon)
        {
            _explicitViewportHeight = next;
            RefreshWindow(forceReconcile: false);
        }
    }

    /// <summary>
    /// Synchronizes the virtual window with the latest <see cref="FlexLayoutEngine"/> viewport bounds and flushes
    /// any pending pre-layout <see cref="ScrollToIndex"/> target once scroll bounds become available.
    /// </summary>
    public void SyncWithLayout()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (!Arena.IsAlive(ScrollContainerNode))
        {
            return;
        }

        FlushPendingScrollTargets();
        RefreshWindow(forceReconcile: false);
    }

    private void OnScrollBoundsChanged(ScrollBounds _)
    {
        if (_disposed || !Arena.IsAlive(ScrollContainerNode))
        {
            return;
        }

        FlushPendingScrollTargets();
        RefreshWindow(forceReconcile: false);
    }

    private void FlushPendingScrollTargets()
    {
        var state = LayoutStyleTable.GetScrollState(Arena, ScrollContainerNode);
        if (!state.HasComputedBounds)
        {
            return;
        }

        var expectedMaxScrollY = MathF.Max(0f, TotalContentHeight - ResolveViewportHeight());
        var layoutCaughtUp = state.MaxScrollY + 0.5f >= expectedMaxScrollY || MathF.Abs(state.MaxScrollY - expectedMaxScrollY) <= 0.5f;

        if (_pendingAnimatedScroll is { } pendingAnim && layoutCaughtUp)
        {
            _pendingAnimatedScroll = null;
            var count = ItemCount;
            if (count > 0)
            {
                var clampedIdx = Math.Clamp(pendingAnim.Index, 0, count - 1);
                var targetY = ComputeAlignedTargetY(clampedIdx, pendingAnim.Alignment);
                _ = ScrollController.ScrollTo(ScrollController.ScrollOffsetX, targetY, animated: true);
            }
        }

        if (_pendingInstantScroll is { } pendingInst)
        {
            var count = ItemCount;
            var desiredY = count > 0
                ? ComputeAlignedTargetY(Math.Clamp(pendingInst.Index, 0, count - 1), pendingInst.Alignment)
                : (_pendingScrollOffsetY ?? 0f);
            if (state.MaxScrollY + 0.5f >= desiredY || layoutCaughtUp)
            {
                _pendingInstantScroll = null;
                _pendingScrollOffsetY = null;
                _ = ScrollController.ScrollTo(ScrollController.ScrollOffsetX, desiredY, animated: false);
            }
        }
        else if (_pendingScrollOffsetY is { } pendingY && (state.MaxScrollY + 0.5f >= pendingY || layoutCaughtUp))
        {
            _pendingScrollOffsetY = null;
            _ = ScrollController.ScrollTo(ScrollController.ScrollOffsetX, pendingY, animated: false);
        }
    }

    /// <summary>Re-evaluates the visible window and optionally forces item reconciliation.</summary>
    public void Refresh(bool forceReconcile = false)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        RefreshWindow(forceReconcile);
    }

    /// <summary>
    /// Updates the cached variable height for a single item at <paramref name="index"/> in O(log N) time
    /// and refreshes spacers and the visible window.
    /// </summary>
    public void NotifyItemHeightChanged(int index)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_variableHeights is null || _itemHeightProvider is null)
        {
            return;
        }

        var count = ItemCount;
        if ((uint)index >= (uint)count)
        {
            throw new ArgumentOutOfRangeException(nameof(index));
        }

        EnsureVariableHeightsSynced(count);
        _variableHeights.UpdateHeight(index, _itemHeightProvider(index));
        RefreshWindow(forceReconcile: false);
    }

    /// <summary>
    /// Rebuilds the entire variable-height prefix-sum index from <see cref="VirtualListOptions.ItemHeightProvider"/>
    /// and refreshes spacers and the visible window.
    /// </summary>
    public void InvalidateItemHeights()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_variableHeights is null || _itemHeightProvider is null)
        {
            return;
        }

        _variableHeights.Rebuild(ItemCount, _itemHeightProvider);
        RefreshWindow(forceReconcile: false);
    }

    /// <summary>Returns the logical Y offset (top edge in scroll-content coordinates) of the item at <paramref name="index"/>.</summary>
    public float GetItemOffset(int index)
    {
        var count = ItemCount;
        ArgumentOutOfRangeException.ThrowIfNegative(index);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(index, count);

        EnsureVariableHeightsSynced(count);
        return _variableHeights is not null
            ? (float)_variableHeights.GetOffsetDouble(index)
            : index * _fixedItemHeight;
    }

    /// <summary>Returns the logical height of the item at <paramref name="index"/>.</summary>
    public float GetItemHeight(int index)
    {
        var count = ItemCount;
        ArgumentOutOfRangeException.ThrowIfNegative(index);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(index, count);

        EnsureVariableHeightsSynced(count);
        return _variableHeights is not null
            ? _variableHeights.GetHeight(index)
            : _fixedItemHeight;
    }

    private void EnsureVariableHeightsSynced(int count)
    {
        if (_variableHeights is not null && _itemHeightProvider is not null && _variableHeights.Count != count)
        {
            _variableHeights.Rebuild(count, _itemHeightProvider);
        }
    }

    /// <summary>
    /// Looks up the first live <see cref="NodeId"/> currently mounted for the item at <paramref name="globalIndex"/>,
    /// returning <see langword="false"/> if the item is currently virtualized out of the visible window.
    /// </summary>
    public bool TryGetMountedItemNode(int globalIndex, out NodeId node)
    {
        if (globalIndex < CurrentRange.StartIndex || globalIndex >= CurrentRange.EndIndexExclusive)
        {
            node = NodeId.None;
            return false;
        }

        var localIndex = globalIndex - CurrentRange.StartIndex;
        if ((uint)localIndex >= (uint)_reconciler.Count)
        {
            node = NodeId.None;
            return false;
        }

        node = _reconciler.GetItemFirstNode(localIndex);
        return !node.IsNone;
    }

    /// <summary>
    /// Scrolls the list so that the item at <paramref name="index"/> is positioned according to <paramref name="alignment"/>,
    /// updating spacers and mounted visible items immediately.
    /// </summary>
    public bool ScrollToIndex(int index, ScrollAlignment alignment = ScrollAlignment.Start, bool animated = false)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        var count = ItemCount;
        if (count <= 0 || !Arena.IsAlive(ScrollContainerNode))
        {
            return false;
        }

        var clampedIndex = Math.Clamp(index, 0, count - 1);
        var viewportHeight = ResolveViewportHeight();
        var totalHeight = TotalContentHeight;
        var maxScrollY = MathF.Max(0f, totalHeight - viewportHeight);
        var targetY = ComputeAlignedTargetY(clampedIndex, alignment);

        _pendingScrollOffsetY = null;
        _pendingInstantScroll = null;
        _pendingAnimatedScroll = null;

        var state = LayoutStyleTable.GetScrollState(Arena, ScrollContainerNode);
        if (animated)
        {
            if (!state.HasComputedBounds || MathF.Abs(state.MaxScrollY - maxScrollY) > 0.5f)
            {
                if (MathF.Abs(targetY - state.ScrollOffsetY) <= 0.5f)
                {
                    return false;
                }
                _pendingAnimatedScroll = new PendingAnimatedScroll(clampedIndex, alignment);
                return ScrollController.SchedulePendingAnimatedTargetY(targetY);
            }
        }
        else
        {
            var needsLayoutViewport = !state.HasComputedBounds && viewportHeight <= 0f && alignment != ScrollAlignment.Start;
            var exceedsCurrentBounds = state.HasComputedBounds && targetY > state.MaxScrollY + 0.5f;
            if (needsLayoutViewport || exceedsCurrentBounds)
            {
                _pendingScrollOffsetY = targetY;
                _pendingInstantScroll = new PendingAnimatedScroll(clampedIndex, alignment);
                RefreshWindow(forceReconcile: false);
                return true;
            }
        }

        var moved = ScrollController.ScrollTo(ScrollController.ScrollOffsetX, targetY, animated);
        if (!animated)
        {
            var actualY = ScrollController.ScrollOffsetY;
            if (MathF.Abs(actualY - targetY) > 0.5f)
            {
                // Layout has not yet recomputed expanded MaxScrollY after data growth; materialize window at targetY immediately
                // and apply the scroll offset once SyncWithLayout() / OnScrollBoundsChanged runs after the next FlexLayoutEngine pass.
                _pendingScrollOffsetY = targetY;
                _pendingInstantScroll = new PendingAnimatedScroll(clampedIndex, alignment);
                RefreshWindow(forceReconcile: false);
                return true;
            }
        }

        return moved;
    }

    private float ComputeAlignedTargetY(int clampedIndex, ScrollAlignment alignment)
    {
        var itemTop = GetItemOffset(clampedIndex);
        var itemHeight = GetItemHeight(clampedIndex);
        var viewportHeight = ResolveViewportHeight();
        var totalHeight = TotalContentHeight;
        var maxScrollY = MathF.Max(0f, totalHeight - viewportHeight);
        var currentY = _pendingScrollOffsetY ?? ScrollController.ScrollOffsetY;

        float desiredY;
        switch (alignment)
        {
            case ScrollAlignment.Start:
                desiredY = itemTop;
                break;
            case ScrollAlignment.Center:
                desiredY = itemTop + ((itemHeight - viewportHeight) * 0.5f);
                break;
            case ScrollAlignment.End:
                desiredY = itemTop + itemHeight - viewportHeight;
                break;
            default: // Nearest
                if (itemTop >= currentY && itemTop + itemHeight <= currentY + viewportHeight)
                {
                    desiredY = currentY;
                }
                else if (itemTop < currentY)
                {
                    desiredY = itemTop;
                }
                else
                {
                    desiredY = itemTop + itemHeight - viewportHeight;
                }
                break;
        }

        return Math.Clamp(desiredY, 0f, maxScrollY);
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }
        _disposed = true;

        ScrollController.Scrolled -= OnScrolled;
        ScrollController.BoundsChanged -= OnScrollBoundsChanged;
        DetachCollectionChanged();

        try
        {
            _reconciler.Dispose();
        }
        finally
        {
            _mountedState.Clear();
            _nextMountedState.Clear();
            _windowBuffer.Clear();
            _items = null;
            CurrentRange = default;
            _pendingScrollOffsetY = null;
            _pendingAnimatedScroll = null;

            if (_ownsScrollController)
            {
                ScrollController.Dispose();
            }

            if (Arena.IsAlive(ContentNode))
            {
                Arena.DestroySubtree(ContentNode);
            }
        }
    }

    private void OnScrolled(float offsetX, float offsetY)
    {
        if (_disposed)
        {
            return;
        }

        _pendingScrollOffsetY = null;
        if (!ScrollController.IsAnimating)
        {
            _pendingAnimatedScroll = null;
        }
        RefreshWindow(forceReconcile: false);
    }

    private void OnCollectionChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        if (_disposed)
        {
            return;
        }

        if (_scheduler.CheckAccess())
        {
            ApplyCollectionChanged(e);
            return;
        }

        if (Interlocked.Exchange(ref _pendingDeferredRefresh, 1) == 0)
        {
            _scheduler.PostToFrame(() =>
            {
                Interlocked.Exchange(ref _pendingDeferredRefresh, 0);
                if (_disposed)
                {
                    return;
                }
                if (_variableHeights is not null && _itemHeightProvider is not null)
                {
                    _variableHeights.Rebuild(ItemCount, _itemHeightProvider);
                }
                RefreshWindow(forceReconcile: true);
            });
        }
    }

    private void ApplyCollectionChanged(NotifyCollectionChangedEventArgs e)
    {
        if (_variableHeights is not null && _itemHeightProvider is not null)
        {
            var count = ItemCount;
            if (e.Action == NotifyCollectionChangedAction.Add
                && e.NewItems is { Count: > 0 } added
                && e.NewStartingIndex == _variableHeights.Count
                && _variableHeights.Count + added.Count == count)
            {
                for (var i = 0; i < added.Count; i++)
                {
                    _variableHeights.AppendHeight(_itemHeightProvider(e.NewStartingIndex + i));
                }
            }
            else if (e.Action == NotifyCollectionChangedAction.Replace
                && e.NewItems is { Count: > 0 } replaced
                && e.NewStartingIndex >= 0
                && e.NewStartingIndex + replaced.Count <= _variableHeights.Count
                && _variableHeights.Count == count)
            {
                for (var i = 0; i < replaced.Count; i++)
                {
                    var idx = e.NewStartingIndex + i;
                    _variableHeights.UpdateHeight(idx, _itemHeightProvider(idx));
                }
            }
            else
            {
                _variableHeights.Rebuild(count, _itemHeightProvider);
            }
        }

        RefreshWindow(forceReconcile: true);
    }

    private void RefreshWindow(bool forceReconcile)
    {
        if (_disposed || !Arena.IsAlive(ScrollContainerNode) || !Arena.IsAlive(ContentNode))
        {
            return;
        }

        var items = _items;
        var count = items?.Count ?? 0;
        EnsureVariableHeightsSynced(count);
        var viewportHeight = ResolveViewportHeight();
        var totalHeight = TotalContentHeight;
        var maxScrollY = MathF.Max(0f, totalHeight - viewportHeight);

        var rawScrollY = _pendingScrollOffsetY ?? ScrollController.ScrollOffsetY;
        var effectiveScrollY = Math.Clamp(rawScrollY, 0f, maxScrollY);

        if (!_pendingScrollOffsetY.HasValue && rawScrollY > maxScrollY + HeightEpsilon)
        {
            // List shrunk below current scroll offset; clamp scroll offset so the visible window stays valid.
            _ = LayoutStyleTable.SetScrollOffset(Arena, ScrollContainerNode, ScrollController.ScrollOffsetX, effectiveScrollY);
        }

        var nextRange = count <= 0
            ? new VirtualRange(0, 0, 0f, 0f)
            : _variableHeights is not null
                ? _variableHeights.ComputeRange(effectiveScrollY, viewportHeight, _overscan)
                : VirtualListEngine.ComputeRange(count, _fixedItemHeight, effectiveScrollY, viewportHeight, _overscan);

        var rangeChanged = !_hasMountedOnce
            || nextRange.StartIndex != CurrentRange.StartIndex
            || nextRange.EndIndexExclusive != CurrentRange.EndIndexExclusive
            || MathF.Abs(nextRange.TopSpacerHeight - CurrentRange.TopSpacerHeight) > HeightEpsilon
            || MathF.Abs(nextRange.BottomSpacerHeight - CurrentRange.BottomSpacerHeight) > HeightEpsilon;

        if (!rangeChanged && !forceReconcile)
        {
            return;
        }

        UpdateSpacerHeight(TopSpacerNode, nextRange.TopSpacerHeight);
        UpdateSpacerHeight(BottomSpacerNode, nextRange.BottomSpacerHeight);

        _windowBuffer.Clear();
        if (items is not null && nextRange.EndIndexExclusive > nextRange.StartIndex)
        {
            var safeEnd = Math.Min(nextRange.EndIndexExclusive, count);
            for (var i = nextRange.StartIndex; i < safeEnd; i++)
            {
                _windowBuffer.Add(new IndexedVirtualItem(items[i], i));
            }
        }

        using (var scope = _scheduler.EnterScope())
        {
            _ = ReactiveScheduler.RunUntracked(_reconcileUntracked);
        }

        _nextMountedState.Clear();
        for (var i = 0; i < _windowBuffer.Count; i++)
        {
            var entry = _windowBuffer[i];
            _nextMountedState[_keySelector(entry.Item)] = new MountedItemState(entry.Item, entry.GlobalIndex);
        }
        (_mountedState, _nextMountedState) = (_nextMountedState, _mountedState);
        _nextMountedState.Clear();

        CurrentRange = nextRange;
        _hasMountedOnce = true;

        if (rangeChanged)
        {
            RangeChanged?.Invoke(nextRange);
        }
    }

    private void MountIndexedItem(
        IndexedVirtualItem wrapped,
        int localIndex,
        ref ComponentMountContext ctx,
        NodeId parent,
        NodeId insertBefore,
        ref DisposableBag disposables)
    {
        _userMountItem(wrapped.Item, wrapped.GlobalIndex, ref ctx, parent, insertBefore, ref disposables);
    }

    private void UpdateIndexedItem(
        IndexedVirtualItem wrapped,
        int localIndex,
        ReadOnlySpan<NodeId> itemNodes)
    {
        if (_userUpdateItem is null)
        {
            return;
        }

        var key = _keySelector(wrapped.Item);
        if (_mountedState.TryGetValue(key, out var previous)
            && previous.GlobalIndex == wrapped.GlobalIndex
            && EqualityComparer<TItem>.Default.Equals(previous.Item, wrapped.Item))
        {
            return;
        }

        _userUpdateItem(wrapped.Item, wrapped.GlobalIndex, itemNodes);
    }

    private void UpdateSpacerHeight(NodeId spacerNode, float height)
    {
        var safeHeight = float.IsFinite(height) ? MathF.Max(0f, height) : 0f;
        ref var spec = ref Arena.GetLayoutSpec(spacerNode);
        if (!spec.HasExplicitHeight || MathF.Abs(spec.Height - safeHeight) > HeightEpsilon || spec.FlexShrink != 0f)
        {
            spec.HasExplicitHeight = true;
            spec.Height = safeHeight;
            spec.FlexShrink = 0f;
            Arena.MarkDirty(spacerNode, DirtyFlags.Layout);
        }
    }

    private float ResolveViewportHeight()
    {
        if (_explicitViewportHeight > 0f)
        {
            return _explicitViewportHeight;
        }

        var scrollState = LayoutStyleTable.GetScrollState(Arena, ScrollContainerNode);
        if (scrollState.HasComputedBounds && scrollState.ViewportHeight > 0f)
        {
            return scrollState.ViewportHeight;
        }

        ref var spec = ref Arena.GetLayoutSpec(ScrollContainerNode);
        if (spec.HasExplicitHeight && spec.Height > 0f)
        {
            return MathF.Max(0f, spec.Height - spec.Border.Vertical);
        }

        var ext = LayoutStyleTable.GetStyle(Arena, ScrollContainerNode);
        if (ext.Height.IsPixels && ext.Height.Value > 0f)
        {
            return MathF.Max(0f, ext.Height.Value - spec.Border.Vertical);
        }

        return _fallbackViewportHeight;
    }

    private void DetachCollectionChanged()
    {
        if (_notifySource is not null && _collectionChangedHandler is not null)
        {
            _notifySource.CollectionChanged -= _collectionChangedHandler;
        }
        _notifySource = null;
        _collectionChangedHandler = null;
    }

    private byte ReconcileWindowUntracked()
    {
        _reconciler.Reconcile(_windowBuffer);
        return 0;
    }

    private readonly record struct IndexedVirtualItem(TItem Item, int GlobalIndex);

    private readonly record struct MountedItemState(TItem Item, int GlobalIndex);

    /// <summary>
    /// Fenwick-tree (Binary Indexed Tree) variable item height store providing O(N) build, O(1) height lookup,
    /// O(log N) prefix-sum offset, O(log N) point update/append, and O(log N) binary-lifting offset search.
    /// </summary>
    private sealed class VariableHeightIndex
    {
        private float[] _heights = [];
        private double[] _bit = [];
        private int _highestPowerOfTwo;

        public int Count { get; private set; }
        public double TotalHeightDouble { get; private set; }

        public void Rebuild(int count, Func<int, float> provider)
        {
            Count = Math.Max(0, count);
            TotalHeightDouble = 0.0;
            _highestPowerOfTwo = ComputeHighestPowerOfTwo(Count);

            if (Count == 0)
            {
                return;
            }

            EnsureCapacity(Count);
            Array.Clear(_bit, 0, Count + 1);

            for (var i = 0; i < Count; i++)
            {
                var h = SanitizeHeight(provider(i));
                _heights[i] = h;
                TotalHeightDouble += h;
            }

            // O(N) linear-time Fenwick tree construction.
            for (var i = 1; i <= Count; i++)
            {
                _bit[i] += _heights[i - 1];
                var parent = i + (i & -i);
                if (parent <= Count)
                {
                    _bit[parent] += _bit[i];
                }
            }
        }

        public float GetHeight(int index) => _heights[index];

        public double GetOffsetDouble(int index)
        {
            if (index <= 0)
            {
                return 0.0;
            }
            if (index >= Count)
            {
                return TotalHeightDouble;
            }

            var sum = 0.0;
            for (var i = index; i > 0; i -= i & -i)
            {
                sum += _bit[i];
            }
            return sum;
        }

        public void UpdateHeight(int index, float rawHeight)
        {
            var nextHeight = SanitizeHeight(rawHeight);
            var delta = (double)nextHeight - _heights[index];
            if (delta == 0.0)
            {
                return;
            }

            _heights[index] = nextHeight;
            TotalHeightDouble += delta;

            for (var i = index + 1; i <= Count; i += i & -i)
            {
                _bit[i] += delta;
            }
        }

        public void AppendHeight(float rawHeight)
        {
            var h = SanitizeHeight(rawHeight);
            var nextCount = Count + 1;
            EnsureCapacity(nextCount);

            _heights[Count] = h;
            Count = nextCount;
            TotalHeightDouble += h;
            _highestPowerOfTwo = ComputeHighestPowerOfTwo(Count);

            // Compute _bit[nextCount] in O(log N) by summing disjoint preceding Fenwick buckets.
            var lowbit = nextCount & -nextCount;
            var sum = (double)h;
            for (var step = 1; step < lowbit; step <<= 1)
            {
                sum += _bit[nextCount - step];
            }
            _bit[nextCount] = sum;
        }

        public VirtualRange ComputeRange(float scrollOffsetY, float viewportHeight, int overscan)
        {
            if (Count <= 0)
            {
                return new VirtualRange(0, 0, 0f, 0f);
            }

            var clampedScroll = Math.Clamp((double)scrollOffsetY, 0.0, TotalHeightDouble);
            var firstIndex = FindIndexAtOffset(clampedScroll, out _);
            if (firstIndex >= Count)
            {
                firstIndex = Count - 1;
            }

            var startIndex = Math.Max(0, firstIndex - overscan);

            var viewportBottom = clampedScroll + Math.Max(0.0, viewportHeight);
            int visibleEndExclusive;
            if (viewportBottom >= TotalHeightDouble)
            {
                visibleEndExclusive = Count;
            }
            else
            {
                var endPos = FindIndexAtOffset(viewportBottom, out var prefixAtEnd);
                visibleEndExclusive = endPos < Count && prefixAtEnd < viewportBottom
                    ? endPos + 1
                    : endPos;
                if (visibleEndExclusive <= firstIndex)
                {
                    visibleEndExclusive = Math.Min(Count, firstIndex + 1);
                }
            }

            var endExclusive = Math.Min(Count, visibleEndExclusive + overscan);
            var topSpacer = (float)GetOffsetDouble(startIndex);
            var bottomSpacer = (float)Math.Max(0.0, TotalHeightDouble - GetOffsetDouble(endExclusive));
            return new VirtualRange(startIndex, endExclusive, topSpacer, bottomSpacer);
        }

        private int FindIndexAtOffset(double y, out double prefixAtResult)
        {
            if (y <= 0.0)
            {
                prefixAtResult = 0.0;
                return 0;
            }

            var pos = 0;
            var sum = 0.0;
            var bitMask = _highestPowerOfTwo;
            while (bitMask > 0)
            {
                var next = pos + bitMask;
                if (next <= Count && sum + _bit[next] <= y)
                {
                    sum += _bit[next];
                    pos = next;
                }
                bitMask >>= 1;
            }

            prefixAtResult = sum;
            return pos;
        }

        private void EnsureCapacity(int requiredCount)
        {
            if (requiredCount <= _heights.Length)
            {
                return;
            }

            var newCap = Math.Max(16, _heights.Length);
            while (newCap < requiredCount)
            {
                newCap *= 2;
            }

            Array.Resize(ref _heights, newCap);
            Array.Resize(ref _bit, newCap + 1);
        }

        private static float SanitizeHeight(float raw)
            => float.IsFinite(raw) && raw > 0f ? raw : 0f;

        private static int ComputeHighestPowerOfTwo(int n)
        {
            if (n <= 0)
            {
                return 0;
            }
            var p = 1;
            while ((p << 1) <= n)
            {
                p <<= 1;
            }
            return p;
        }
    }
}
