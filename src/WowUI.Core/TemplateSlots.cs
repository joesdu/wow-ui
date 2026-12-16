using System.Buffers;
using System.Collections.Specialized;
using System.Runtime.InteropServices;

namespace WowUI.Core;

/// <summary>
/// Represents a dynamic sibling anchor inside a parent node that resolves to the first live <see cref="NodeId"/>
/// owned by a slot (or falls through to its trailing anchor) without inserting phantom layout/DOM nodes.
/// </summary>
public interface ISlotAnchor
{
    /// <summary>The first live <see cref="NodeId"/> currently owned by this slot, or <see cref="NodeId.None"/> if empty.</summary>
    NodeId FirstLiveNode { get; }

    /// <summary>
    /// Resolves the <see cref="NodeId"/> immediately following any preceding sibling slot,
    /// or <see cref="NodeId.None"/> to insert at the end of the parent.
    /// </summary>
    NodeId ResolveInsertBefore(NodeArena arena);
}

/// <summary>
/// Zero-allocation value-type anchor specifying where a dynamic slot inserts new nodes within its parent.
/// Can point to the end of the parent (<see cref="End"/>), a static sibling <see cref="NodeId"/>,
/// or a subsequent dynamic <see cref="ISlotAnchor"/>.
/// </summary>
public readonly struct SlotAnchor : IEquatable<SlotAnchor>
{
    private readonly NodeId _node;
    private readonly ISlotAnchor? _dynamicAnchor;

    /// <summary>Anchor targeting the end of the parent's child list (<see cref="NodeId.None"/>).</summary>
    public static readonly SlotAnchor End;

    private SlotAnchor(NodeId node, ISlotAnchor? dynamicAnchor)
    {
        _node = node;
        _dynamicAnchor = dynamicAnchor;
    }

    /// <summary>Creates an anchor inserting immediately before a static sibling <paramref name="node"/>.</summary>
    public static SlotAnchor BeforeNode(NodeId node) => new(node, null);

    /// <summary>Creates an anchor inserting immediately before a dynamic sibling <paramref name="slot"/>.</summary>
    public static SlotAnchor BeforeSlot(ISlotAnchor? slot) => new(NodeId.None, slot);

    /// <summary>Implicitly converts a static sibling <see cref="NodeId"/> into a <see cref="SlotAnchor"/>.</summary>
    public static implicit operator SlotAnchor(NodeId node) => BeforeNode(node);

    /// <summary>Resolves the current concrete <see cref="NodeId"/> to pass to <see cref="NodeArena.InsertBefore"/> or <see cref="NodeArena.MoveBefore"/>.</summary>
    public NodeId Resolve(NodeArena arena)
    {
        ArgumentNullException.ThrowIfNull(arena);
        if (_dynamicAnchor is not null)
        {
            return _dynamicAnchor.ResolveInsertBefore(arena);
        }

        return !_node.IsNone && arena.IsAlive(_node) ? _node : NodeId.None;
    }

    public bool Equals(SlotAnchor other)
        => _node == other._node && ReferenceEquals(_dynamicAnchor, other._dynamicAnchor);

    public override bool Equals(object? obj) => obj is SlotAnchor other && Equals(other);

    public override int GetHashCode() => HashCode.Combine(_node, _dynamicAnchor);

    public static bool operator ==(SlotAnchor left, SlotAnchor right) => left.Equals(right);

    public static bool operator !=(SlotAnchor left, SlotAnchor right) => !left.Equals(right);
}

/// <summary>
/// Owns a contiguous anchored range of zero, one, or many direct child nodes and a scoped <see cref="DisposableBag"/>
/// inside a parent node. Supports mounting, replacing, and tearing down retained subtrees with zero phantom nodes.
/// </summary>
public sealed class AnchorSlot : ISlotAnchor, IDisposable
{
    private readonly List<NodeId> _nodes = new(2);
    private List<ISlotAnchor>? _leadingChildAnchors;
    private DisposableBag _disposables;
    private bool _isMounting;
    private NodeId _mountPrevSibling;
    private NodeId _mountInsertBefore;
    private bool _disposed;

    public AnchorSlot(NodeArena arena, NodeId parent, SlotAnchor trailingAnchor = default)
    {
        ArgumentNullException.ThrowIfNull(arena);
        _ = arena.GetDirty(parent);
        Arena = arena;
        Parent = parent;
        TrailingAnchor = trailingAnchor;
    }

    /// <summary>Arena owning the parent and slotted nodes.</summary>
    public NodeArena Arena { get; }

    /// <summary>Direct parent container into which this slot mounts its nodes.</summary>
    public NodeId Parent { get; }

    /// <summary>Anchor identifying the sibling or slot immediately following this slot.</summary>
    public SlotAnchor TrailingAnchor { get; set; }

    /// <summary>Direct child nodes currently owned by this slot in sibling order.</summary>
    public IReadOnlyList<NodeId> ActiveNodes => _nodes;

    /// <summary>Number of direct child nodes currently owned by this slot.</summary>
    public int ActiveNodeCount => _nodes.Count;

    /// <inheritdoc />
    public NodeId FirstLiveNode
    {
        get
        {
            if (_leadingChildAnchors is not null)
            {
                for (var i = 0; i < _leadingChildAnchors.Count; i++)
                {
                    var nestedFirst = _leadingChildAnchors[i].FirstLiveNode;
                    if (!nestedFirst.IsNone && Arena.IsAlive(nestedFirst))
                    {
                        return nestedFirst;
                    }
                }
            }

            for (var i = 0; i < _nodes.Count; i++)
            {
                var node = _nodes[i];
                if (Arena.IsAlive(node))
                {
                    return node;
                }
            }

            return NodeId.None;
        }
    }

    /// <summary>Updates <see cref="TrailingAnchor"/> to insert immediately before a static sibling <paramref name="node"/>.</summary>
    public void SetTrailingNode(NodeId node) => TrailingAnchor = SlotAnchor.BeforeNode(node);

    /// <summary>Updates <see cref="TrailingAnchor"/> to insert immediately before a subsequent dynamic <paramref name="slot"/>.</summary>
    public void SetTrailingSlot(ISlotAnchor? slot) => TrailingAnchor = SlotAnchor.BeforeSlot(slot);

    /// <summary>
    /// Registers a nested child slot mounted directly inside this slot's parent so <see cref="FirstLiveNode"/>
    /// remains accurate even when the nested slot starts empty and populates later.
    /// </summary>
    public void RegisterChildAnchor(ISlotAnchor childAnchor)
    {
        ArgumentNullException.ThrowIfNull(childAnchor);
        if (_isMounting && !HasDirectNodeInsertedSince(_mountPrevSibling, _mountInsertBefore))
        {
            _leadingChildAnchors ??= new List<ISlotAnchor>(2);
            _leadingChildAnchors.Add(childAnchor);
        }
    }

    /// <inheritdoc />
    public NodeId ResolveInsertBefore(NodeArena arena)
    {
        var first = FirstLiveNode;
        return !first.IsNone ? first : TrailingAnchor.Resolve(arena);
    }

    /// <summary>
    /// Clears any previously mounted content and invokes <paramref name="render"/> to mount replacement content
    /// at this slot's exact anchor position. Rolls back partial allocations if <paramref name="render"/> throws.
    /// </summary>
    public void Mount(WowSlot render)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentNullException.ThrowIfNull(render);

        Clear();

        var insertBefore = TrailingAnchor.Resolve(Arena);
        var prevSibling = insertBefore.IsNone
            ? Arena.GetTopology(Parent).LastChild
            : Arena.GetTopology(insertBefore).PrevSibling;

        _isMounting = true;
        _mountPrevSibling = prevSibling;
        _mountInsertBefore = insertBefore;

        var ctx = new ComponentMountContext(Arena, trackedNodes: null, activeSlot: this);
        var succeeded = false;
        try
        {
            render(ref ctx, Parent, insertBefore, ref _disposables);
            CollectRangeBetween(prevSibling, insertBefore, _nodes);
            succeeded = true;
        }
        finally
        {
            _isMounting = false;
            _mountPrevSibling = NodeId.None;
            _mountInsertBefore = NodeId.None;

            if (!succeeded)
            {
                try
                {
                    _disposables.Dispose();
                }
                finally
                {
                    _leadingChildAnchors?.Clear();
                    _nodes.Clear();
                    DestroyRangeBetween(prevSibling, insertBefore);
                }
            }
        }
    }

    /// <summary>
    /// Disposes all subscriptions, effects, and scoped child components owned by the current content
    /// and destroys all retained nodes belonging to this slot.
    /// </summary>
    public void Clear()
    {
        try
        {
            _disposables.Dispose();
        }
        finally
        {
            _leadingChildAnchors?.Clear();
            for (var i = _nodes.Count - 1; i >= 0; i--)
            {
                var node = _nodes[i];
                if (Arena.IsAlive(node))
                {
                    Arena.DestroySubtree(node);
                }
            }
            _nodes.Clear();
        }
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }
        _disposed = true;
        Clear();
    }

    private bool HasDirectNodeInsertedSince(NodeId prevSibling, NodeId insertBefore)
    {
        if (!Arena.IsAlive(Parent))
        {
            return false;
        }

        var first = prevSibling.IsNone
            ? Arena.GetTopology(Parent).FirstChild
            : (Arena.IsAlive(prevSibling) ? Arena.GetTopology(prevSibling).NextSibling : NodeId.None);
        return !first.IsNone && first != insertBefore;
    }

    private void CollectRangeBetween(NodeId prevSibling, NodeId insertBefore, List<NodeId> destination)
    {
        if (!Arena.IsAlive(Parent))
        {
            return;
        }

        var cursor = prevSibling.IsNone
            ? Arena.GetTopology(Parent).FirstChild
            : (Arena.IsAlive(prevSibling) ? Arena.GetTopology(prevSibling).NextSibling : NodeId.None);

        while (!cursor.IsNone && cursor != insertBefore)
        {
            destination.Add(cursor);
            cursor = Arena.GetTopology(cursor).NextSibling;
        }
    }

    private void DestroyRangeBetween(NodeId prevSibling, NodeId insertBefore)
    {
        if (!Arena.IsAlive(Parent))
        {
            return;
        }

        var cursor = prevSibling.IsNone
            ? Arena.GetTopology(Parent).FirstChild
            : (Arena.IsAlive(prevSibling) ? Arena.GetTopology(prevSibling).NextSibling : NodeId.None);

        while (!cursor.IsNone && cursor != insertBefore)
        {
            var next = Arena.GetTopology(cursor).NextSibling;
            if (Arena.IsAlive(cursor))
            {
                Arena.DestroySubtree(cursor);
            }
            cursor = next;
        }
    }
}

/// <summary>
/// Manages an anchored conditional template region (<c>@if</c> / <c>@else if</c> / <c>@else</c> / <c>@switch</c>).
/// Switching branches tears down the previous branch's <see cref="DisposableBag"/> and nodes before mounting the
/// next branch in the exact sibling position; re-evaluating to the same branch index is an O(1) no-op.
/// </summary>
public sealed class ConditionalSlot : ISlotAnchor, IDisposable
{
    /// <summary>Sentinel branch index indicating no branch is currently active.</summary>
    public const int NoBranch = -1;

    private readonly AnchorSlot _anchor;
    private int _activeBranch = NoBranch;
    private bool _disposed;

    public ConditionalSlot(NodeArena arena, NodeId parent, SlotAnchor trailingAnchor = default)
    {
        _anchor = new AnchorSlot(arena, parent, trailingAnchor);
    }

    /// <summary>Arena owning the parent and branch nodes.</summary>
    public NodeArena Arena => _anchor.Arena;

    /// <summary>Direct parent container into which active branches mount.</summary>
    public NodeId Parent => _anchor.Parent;

    /// <summary>Index of the currently mounted branch, or <see cref="NoBranch"/> when empty.</summary>
    public int ActiveBranch => _activeBranch;

    /// <inheritdoc />
    public NodeId FirstLiveNode => _anchor.FirstLiveNode;

    /// <summary>Direct child nodes currently owned by the active branch.</summary>
    public IReadOnlyList<NodeId> ActiveNodes => _anchor.ActiveNodes;

    /// <summary>Anchor identifying the sibling or slot immediately following this conditional region.</summary>
    public SlotAnchor TrailingAnchor
    {
        get => _anchor.TrailingAnchor;
        set => _anchor.TrailingAnchor = value;
    }

    /// <summary>Updates <see cref="TrailingAnchor"/> to insert before a static sibling <paramref name="node"/>.</summary>
    public void SetTrailingNode(NodeId node) => _anchor.SetTrailingNode(node);

    /// <summary>Updates <see cref="TrailingAnchor"/> to insert before a subsequent dynamic <paramref name="slot"/>.</summary>
    public void SetTrailingSlot(ISlotAnchor? slot) => _anchor.SetTrailingSlot(slot);

    /// <inheritdoc />
    public NodeId ResolveInsertBefore(NodeArena arena) => _anchor.ResolveInsertBefore(arena);

    /// <summary>
    /// Switches the active branch to <paramref name="branchIndex"/>. Returns <see langword="false"/> without
    /// modifying the tree when <paramref name="branchIndex"/> matches <see cref="ActiveBranch"/>.
    /// </summary>
    public bool Update(int branchIndex, WowSlot? renderBranch)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (branchIndex == _activeBranch)
        {
            return false;
        }

        _anchor.Clear();
        _activeBranch = NoBranch;

        if (branchIndex != NoBranch && renderBranch is not null)
        {
            _anchor.Mount(renderBranch);
        }

        _activeBranch = branchIndex;
        return true;
    }

    /// <summary>Convenience boolean update for <c>@if (condition) { whenTrue } @else { whenFalse }</c>.</summary>
    public bool Update(bool condition, WowSlot? whenTrue, WowSlot? whenFalse = null)
    {
        if (condition)
        {
            return Update(0, whenTrue);
        }

        return whenFalse is not null
            ? Update(1, whenFalse)
            : Update(NoBranch, null);
    }

    /// <summary>Clears the currently mounted branch and resets <see cref="ActiveBranch"/> to <see cref="NoBranch"/>.</summary>
    public void Clear()
    {
        _anchor.Clear();
        _activeBranch = NoBranch;
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }
        _disposed = true;
        _activeBranch = NoBranch;
        _anchor.Dispose();
    }
}

/// <summary>
/// Mounts the retained nodes for a single keyed list item immediately before <paramref name="insertBefore"/>.
/// </summary>
public delegate void KeyedItemMount<in TItem>(
    TItem item,
    int index,
    ref ComponentMountContext ctx,
    NodeId parent,
    NodeId insertBefore,
    ref DisposableBag disposables);

/// <summary>
/// Optional callback invoked when a retained keyed list item receives an updated value or shifted index.
/// </summary>
public delegate void KeyedItemUpdate<in TItem>(TItem item, int index, ReadOnlySpan<NodeId> itemNodes);

/// <summary>
/// Zero-reflection, Native AOT compatible keyed list reconciler implementing O(N log N) Longest Increasing
/// Subsequence (LIS) minimal DOM moves for arbitrary <see cref="IEnumerable{T}"/> snapshots and O(1)/O(k)
/// incremental updates for <see cref="INotifyCollectionChanged"/> sources (<see cref="System.Collections.ObjectModel.ObservableCollection{T}"/>).
/// </summary>
public sealed class KeyedListReconciler<TItem, TKey> : ISlotAnchor, IDisposable
    where TKey : notnull
{
    private readonly NodeArena _arena;
    private readonly NodeId _parent;
    private readonly Func<TItem, TKey> _keySelector;
    private readonly KeyedItemMount<TItem> _mountItem;
    private readonly KeyedItemUpdate<TItem>? _updateItem;
    private readonly IEqualityComparer<TKey> _keyComparer;

    private List<Entry> _entries = new(8);
    private List<Entry> _nextEntries = new(8);
    private readonly Dictionary<TKey, Entry> _keyToEntry;
    private readonly List<TItem> _nextItems = new(8);
    private readonly List<TKey> _nextKeys = new(8);
    private readonly Dictionary<TKey, int> _newKeyToIndex;
    private List<IDisposable>? _attachments;
    private bool _disposed;

    public KeyedListReconciler(
        NodeArena arena,
        NodeId parent,
        Func<TItem, TKey> keySelector,
        KeyedItemMount<TItem> mountItem,
        KeyedItemUpdate<TItem>? updateItem = null,
        SlotAnchor trailingAnchor = default,
        IEqualityComparer<TKey>? keyComparer = null)
    {
        ArgumentNullException.ThrowIfNull(arena);
        ArgumentNullException.ThrowIfNull(keySelector);
        ArgumentNullException.ThrowIfNull(mountItem);
        _ = arena.GetDirty(parent);

        _arena = arena;
        _parent = parent;
        _keySelector = keySelector;
        _mountItem = mountItem;
        _updateItem = updateItem;
        TrailingAnchor = trailingAnchor;
        _keyComparer = keyComparer ?? EqualityComparer<TKey>.Default;
        _keyToEntry = new Dictionary<TKey, Entry>(_keyComparer);
        _newKeyToIndex = new Dictionary<TKey, int>(_keyComparer);
    }

    /// <summary>Arena owning the parent and list item nodes.</summary>
    public NodeArena Arena => _arena;

    /// <summary>Direct parent container into which list items mount.</summary>
    public NodeId Parent => _parent;

    /// <summary>Number of currently mounted keyed items.</summary>
    public int Count => _entries.Count;

    /// <summary>Anchor identifying the sibling or slot immediately following this list.</summary>
    public SlotAnchor TrailingAnchor { get; set; }

    /// <summary>Cumulative number of <see cref="NodeArena.MoveBefore"/> operations performed by this reconciler.</summary>
    public long TotalMoveCount { get; private set; }

    /// <summary>Cumulative number of items mounted by this reconciler.</summary>
    public long TotalMountCount { get; private set; }

    /// <summary>Cumulative number of items unmounted by this reconciler.</summary>
    public long TotalUnmountCount { get; private set; }

    /// <summary>Cumulative number of incremental <see cref="INotifyCollectionChanged"/> events applied without full reconciliation.</summary>
    public long IncrementalEventCount { get; private set; }

    /// <inheritdoc />
    public NodeId FirstLiveNode => ResolveLiveNodeFromEntryIndex(0);

    /// <summary>Updates <see cref="TrailingAnchor"/> to insert before a static sibling <paramref name="node"/>.</summary>
    public void SetTrailingNode(NodeId node) => TrailingAnchor = SlotAnchor.BeforeNode(node);

    /// <summary>Updates <see cref="TrailingAnchor"/> to insert before a subsequent dynamic <paramref name="slot"/>.</summary>
    public void SetTrailingSlot(ISlotAnchor? slot) => TrailingAnchor = SlotAnchor.BeforeSlot(slot);

    /// <inheritdoc />
    public NodeId ResolveInsertBefore(NodeArena arena)
    {
        var first = FirstLiveNode;
        return !first.IsNone ? first : TrailingAnchor.Resolve(arena);
    }

    /// <summary>Returns the first live <see cref="NodeId"/> owned by the item at <paramref name="index"/>.</summary>
    public NodeId GetItemFirstNode(int index)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(index);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(index, _entries.Count);
        return _entries[index].FirstLiveNode(_arena);
    }

    /// <summary>Returns the key of the currently mounted item at <paramref name="index"/>.</summary>
    public TKey GetKeyAt(int index)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(index);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(index, _entries.Count);
        return _entries[index].Key;
    }

    /// <summary>
    /// Reconciles the rendered list against <paramref name="items"/> using prefix/suffix trimming and O(N log N)
    /// Longest Increasing Subsequence (LIS) minimal sibling moves while keeping all surviving keyed nodes alive.
    /// Throws <see cref="InvalidOperationException"/> without mutating the arena if duplicate keys are present.
    /// </summary>
    public void Reconcile(IEnumerable<TItem>? items)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        _nextItems.Clear();
        _nextKeys.Clear();
        _newKeyToIndex.Clear();

        try
        {
            if (items is not null)
            {
                var idx = 0;
                foreach (var item in items)
                {
                    var key = _keySelector(item);
                    if (!_newKeyToIndex.TryAdd(key, idx))
                    {
                        throw new InvalidOperationException(
                            $"Duplicate key '{key}' encountered in KeyedListReconciler at index {idx}.");
                    }
                    _nextItems.Add(item);
                    _nextKeys.Add(key);
                    idx++;
                }
            }

            var newLen = _nextItems.Count;
            var oldLen = _entries.Count;

            // Fast path 1: target list is empty -> tear down everything in LIFO order.
            if (newLen == 0)
            {
                Clear();
                return;
            }

            // Fast path 2: existing list is empty -> mount all items before trailing anchor.
            if (oldLen == 0)
            {
                var tailAnchor = TrailingAnchor.Resolve(_arena);
                for (var i = 0; i < newLen; i++)
                {
                    var key = _nextKeys[i];
                    var entry = MountEntry(key, _nextItems[i], i, tailAnchor);
                    _entries.Add(entry);
                    _keyToEntry[key] = entry;
                }
                return;
            }

            // Fast path 3: trim matching prefix and suffix in O(k).
            var oldStart = 0;
            var oldEnd = oldLen - 1;
            var newStart = 0;
            var newEnd = newLen - 1;

            while (oldStart <= oldEnd && newStart <= newEnd && _keyComparer.Equals(_entries[oldStart].Key, _nextKeys[newStart]))
            {
                UpdateEntryIfChanged(_entries[oldStart], _nextItems[newStart], oldStart, newStart);
                oldStart++;
                newStart++;
            }

            while (oldStart <= oldEnd && newStart <= newEnd && _keyComparer.Equals(_entries[oldEnd].Key, _nextKeys[newEnd]))
            {
                UpdateEntryIfChanged(_entries[oldEnd], _nextItems[newEnd], oldEnd, newEnd);
                oldEnd--;
                newEnd--;
            }

            // Fast path 4: exact key match across the entire list (0 structural changes).
            if (oldStart > oldEnd && newStart > newEnd)
            {
                return;
            }

            // Fast path 5: pure contiguous insertion (0 moves, 0 unmounts).
            if (oldStart > oldEnd && newStart <= newEnd)
            {
                var insertBefore = ResolveAnchorAtEntryIndex(oldEnd + 1);
                var insertCount = newEnd - newStart + 1;
                var inserted = new List<Entry>(insertCount);
                var insertSucceeded = false;
                try
                {
                    for (var i = newStart; i <= newEnd; i++)
                    {
                        var key = _nextKeys[i];
                        var entry = MountEntry(key, _nextItems[i], i, insertBefore);
                        inserted.Add(entry);
                        _keyToEntry[key] = entry;
                    }
                    _entries.InsertRange(oldStart, inserted);
                    insertSucceeded = true;
                }
                finally
                {
                    if (!insertSucceeded)
                    {
                        for (var i = inserted.Count - 1; i >= 0; i--)
                        {
                            _keyToEntry.Remove(inserted[i].Key);
                            inserted[i].DisposeAndDestroy(_arena);
                            TotalUnmountCount++;
                        }
                    }
                }
                return;
            }

            // Fast path 6: pure contiguous removal (0 moves, 0 mounts).
            if (newStart > newEnd && oldStart <= oldEnd)
            {
                for (var i = oldEnd; i >= oldStart; i--)
                {
                    var removed = _entries[i];
                    _keyToEntry.Remove(removed.Key);
                    removed.DisposeAndDestroy(_arena);
                    TotalUnmountCount++;
                }
                _entries.RemoveRange(oldStart, oldEnd - oldStart + 1);
                return;
            }

            // General middle diff with O(M log M) Longest Increasing Subsequence minimal moves.
            ReconcileMiddleWithLis(oldStart, oldEnd, newStart, newEnd, newLen);
        }
        finally
        {
            _nextItems.Clear();
            _nextKeys.Clear();
            _newKeyToIndex.Clear();
        }
    }

    /// <summary>
    /// Reconciles immediately against <paramref name="source"/> and, if <paramref name="source"/> implements
    /// <see cref="INotifyCollectionChanged"/>, subscribes for incremental <c>Add</c>/<c>Remove</c>/<c>Move</c>/
    /// <c>Replace</c>/<c>Reset</c> updates. Dispose the returned handle (or this reconciler) to unsubscribe.
    /// </summary>
    public IDisposable AttachCollection(IEnumerable<TItem> source, Action<Action>? marshalToUiThread = null)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentNullException.ThrowIfNull(source);

        Reconcile(source);

        if (source is not INotifyCollectionChanged notifySource)
        {
            return new ActionDisposable(static () => { });
        }

        var unsubscribed = false;

        void OnCollectionChanged(object? sender, NotifyCollectionChangedEventArgs e)
        {
            if (unsubscribed || _disposed)
            {
                return;
            }

            if (marshalToUiThread is not null)
            {
                marshalToUiThread(() =>
                {
                    if (!unsubscribed && !_disposed)
                    {
                        ApplyCollectionChanged(source, e);
                    }
                });
            }
            else
            {
                ApplyCollectionChanged(source, e);
            }
        }

        notifySource.CollectionChanged += OnCollectionChanged;

        IDisposable? subscription = null;
        subscription = new ActionDisposable(() =>
        {
            if (unsubscribed)
            {
                return;
            }
            unsubscribed = true;
            notifySource.CollectionChanged -= OnCollectionChanged;
            if (subscription is not null)
            {
                _attachments?.Remove(subscription);
            }
        });

        _attachments ??= new List<IDisposable>(1);
        _attachments.Add(subscription);
        return subscription;
    }

    /// <summary>
    /// Applies a single <see cref="NotifyCollectionChangedEventArgs"/> incrementally without touching unaffected
    /// items. Falls back cleanly to full <see cref="Reconcile"/> for <see cref="NotifyCollectionChangedAction.Reset"/>
    /// or events lacking valid indices.
    /// </summary>
    public void ApplyCollectionChanged(IEnumerable<TItem> source, NotifyCollectionChangedEventArgs e)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(e);

        switch (e.Action)
        {
            case NotifyCollectionChangedAction.Add:
                ApplyIncrementalAdd(source, e);
                break;
            case NotifyCollectionChangedAction.Remove:
                ApplyIncrementalRemove(source, e);
                break;
            case NotifyCollectionChangedAction.Move:
                ApplyIncrementalMove(source, e);
                break;
            case NotifyCollectionChangedAction.Replace:
                ApplyIncrementalReplace(source, e);
                break;
            case NotifyCollectionChangedAction.Reset:
            default:
                Reconcile(source);
                break;
        }
    }

    /// <summary>Unmounts and destroys all currently mounted list items in LIFO order.</summary>
    public void Clear()
    {
        for (var i = _entries.Count - 1; i >= 0; i--)
        {
            _entries[i].DisposeAndDestroy(_arena);
            TotalUnmountCount++;
        }
        _entries.Clear();
        _keyToEntry.Clear();
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }
        _disposed = true;

        try
        {
            if (_attachments is not null)
            {
                while (_attachments.Count > 0)
                {
                    var last = _attachments[_attachments.Count - 1];
                    _attachments.RemoveAt(_attachments.Count - 1);
                    last.Dispose();
                }
            }
        }
        finally
        {
            Clear();
        }
    }

    private void ReconcileMiddleWithLis(int oldStart, int oldEnd, int newStart, int newEnd, int newLen)
    {
        var toBePatched = newEnd - newStart + 1;
        var newIndexToOldIndexPlusOne = ArrayPool<int>.Shared.Rent(toBePatched);
        Array.Clear(newIndexToOldIndexPlusOne, 0, toBePatched);

        int[]? tails = null;
        int[]? predecessors = null;
        int[]? lisIndices = null;

        _nextEntries.Clear();
        if (_nextEntries.Capacity < newLen)
        {
            _nextEntries.Capacity = newLen;
        }
        for (var i = 0; i < newLen; i++)
        {
            _nextEntries.Add(null!);
        }

        // Copy already-matched prefix and suffix entries into their final positions.
        for (var i = 0; i < newStart; i++)
        {
            _nextEntries[i] = _entries[i];
        }
        var suffixLen = newLen - 1 - newEnd;
        for (var i = 0; i < suffixLen; i++)
        {
            _nextEntries[newEnd + 1 + i] = _entries[oldEnd + 1 + i];
        }

        var moved = false;
        var maxNewIndexSoFar = -1;
        var swapped = false;

        try
        {
            // Remove disappeared old middle items and place surviving ones into _nextEntries.
            for (var i = oldStart; i <= oldEnd; i++)
            {
                var oldEntry = _entries[i];
                if (_newKeyToIndex.TryGetValue(oldEntry.Key, out var newIdx) && newIdx >= newStart && newIdx <= newEnd)
                {
                    newIndexToOldIndexPlusOne[newIdx - newStart] = i + 1;
                    _nextEntries[newIdx] = oldEntry;

                    if (newIdx >= maxNewIndexSoFar)
                    {
                        maxNewIndexSoFar = newIdx;
                    }
                    else
                    {
                        moved = true;
                    }
                }
                else
                {
                    _keyToEntry.Remove(oldEntry.Key);
                    oldEntry.DisposeAndDestroy(_arena);
                    TotalUnmountCount++;
                }
            }

            // Compute Longest Increasing Subsequence only when surviving nodes actually reordered.
            var lisLen = 0;
            if (moved)
            {
                tails = ArrayPool<int>.Shared.Rent(toBePatched);
                predecessors = ArrayPool<int>.Shared.Rent(toBePatched);
                lisIndices = ArrayPool<int>.Shared.Rent(toBePatched);

                lisLen = ComputeLisIndices(
                    newIndexToOldIndexPlusOne.AsSpan(0, toBePatched),
                    tails.AsSpan(0, toBePatched),
                    predecessors.AsSpan(0, toBePatched),
                    lisIndices.AsSpan(0, toBePatched));
            }

            // Walk backward so each newly mounted or moved node can anchor directly before its already-settled successor.
            var nextAnchor = ResolveAnchorFromList(_nextEntries, newEnd + 1);
            var lisPtr = lisLen - 1;

            for (var j = toBePatched - 1; j >= 0; j--)
            {
                var newIdx = newStart + j;
                var oldIdxPlusOne = newIndexToOldIndexPlusOne[j];

                if (oldIdxPlusOne == 0)
                {
                    var key = _nextKeys[newIdx];
                    var mounted = MountEntry(key, _nextItems[newIdx], newIdx, nextAnchor);
                    _nextEntries[newIdx] = mounted;
                    _keyToEntry[key] = mounted;

                    var firstLive = mounted.FirstLiveNode(_arena);
                    if (!firstLive.IsNone)
                    {
                        nextAnchor = firstLive;
                    }
                }
                else
                {
                    var entry = _nextEntries[newIdx];
                    if (moved)
                    {
                        if (lisPtr >= 0 && j == lisIndices![lisPtr])
                        {
                            lisPtr--;
                        }
                        else
                        {
                            if (entry.MoveBefore(_arena, _parent, nextAnchor))
                            {
                                TotalMoveCount++;
                            }
                        }
                    }

                    UpdateEntryIfChanged(entry, _nextItems[newIdx], oldIdxPlusOne - 1, newIdx);

                    var firstLive = entry.FirstLiveNode(_arena);
                    if (!firstLive.IsNone)
                    {
                        nextAnchor = firstLive;
                    }
                }
            }

            (_entries, _nextEntries) = (_nextEntries, _entries);
            _nextEntries.Clear();
            swapped = true;
        }
        finally
        {
            if (!swapped)
            {
                // Preserve ownership of every still-live entry so Dispose() cannot leak if mountItem threw mid-pass.
                _entries.Clear();
                _keyToEntry.Clear();
                for (var i = 0; i < _nextEntries.Count; i++)
                {
                    var survivor = _nextEntries[i];
                    if (survivor is not null)
                    {
                        _entries.Add(survivor);
                        _keyToEntry[survivor.Key] = survivor;
                    }
                }
                _nextEntries.Clear();
            }

            ArrayPool<int>.Shared.Return(newIndexToOldIndexPlusOne);
            if (tails is not null) ArrayPool<int>.Shared.Return(tails);
            if (predecessors is not null) ArrayPool<int>.Shared.Return(predecessors);
            if (lisIndices is not null) ArrayPool<int>.Shared.Return(lisIndices);
        }
    }

    private void ApplyIncrementalAdd(IEnumerable<TItem> source, NotifyCollectionChangedEventArgs e)
    {
        if (e.NewItems is null || e.NewItems.Count == 0)
        {
            return;
        }

        var insertIndex = e.NewStartingIndex;
        if (insertIndex < 0 || insertIndex > _entries.Count)
        {
            Reconcile(source);
            return;
        }

        var addCount = e.NewItems.Count;
        var pendingItems = new TItem[addCount];
        var pendingKeys = new TKey[addCount];
        var batchKeys = addCount > 1 ? new HashSet<TKey>(_keyComparer) : null;

        for (var i = 0; i < addCount; i++)
        {
            var item = (TItem)e.NewItems[i]!;
            var key = _keySelector(item);
            if (_keyToEntry.ContainsKey(key) || (batchKeys is not null && !batchKeys.Add(key)))
            {
                throw new InvalidOperationException(
                    $"Duplicate key '{key}' encountered during incremental Add at index {insertIndex + i}.");
            }
            pendingItems[i] = item;
            pendingKeys[i] = key;
        }

        var insertBefore = ResolveAnchorAtEntryIndex(insertIndex);
        var mounted = new List<Entry>(addCount);
        var addSucceeded = false;
        try
        {
            for (var i = 0; i < addCount; i++)
            {
                var entry = MountEntry(pendingKeys[i], pendingItems[i], insertIndex + i, insertBefore);
                mounted.Add(entry);
                _keyToEntry[pendingKeys[i]] = entry;
            }

            _entries.InsertRange(insertIndex, mounted);
            addSucceeded = true;
        }
        finally
        {
            if (!addSucceeded)
            {
                for (var i = mounted.Count - 1; i >= 0; i--)
                {
                    _keyToEntry.Remove(mounted[i].Key);
                    mounted[i].DisposeAndDestroy(_arena);
                    TotalUnmountCount++;
                }
            }
        }
        IncrementalEventCount++;

        if (_updateItem is not null)
        {
            for (var i = insertIndex + addCount; i < _entries.Count; i++)
            {
                NotifyEntryIndexShifted(_entries[i], i);
            }
        }
    }

    private void ApplyIncrementalRemove(IEnumerable<TItem> source, NotifyCollectionChangedEventArgs e)
    {
        if (e.OldItems is null || e.OldItems.Count == 0)
        {
            return;
        }

        var removeIndex = e.OldStartingIndex;
        var removeCount = e.OldItems.Count;
        if (removeIndex < 0 || removeIndex + removeCount > _entries.Count)
        {
            Reconcile(source);
            return;
        }

        for (var i = removeIndex + removeCount - 1; i >= removeIndex; i--)
        {
            var entry = _entries[i];
            _keyToEntry.Remove(entry.Key);
            entry.DisposeAndDestroy(_arena);
            TotalUnmountCount++;
        }

        _entries.RemoveRange(removeIndex, removeCount);
        IncrementalEventCount++;

        if (_updateItem is not null)
        {
            for (var i = removeIndex; i < _entries.Count; i++)
            {
                NotifyEntryIndexShifted(_entries[i], i);
            }
        }
    }

    private void ApplyIncrementalMove(IEnumerable<TItem> source, NotifyCollectionChangedEventArgs e)
    {
        var oldIndex = e.OldStartingIndex;
        var newIndex = e.NewStartingIndex;
        var count = e.OldItems?.Count ?? e.NewItems?.Count ?? 1;

        if (count <= 0 || oldIndex < 0 || newIndex < 0
            || oldIndex + count > _entries.Count
            || newIndex + count > _entries.Count)
        {
            Reconcile(source);
            return;
        }

        if (oldIndex == newIndex)
        {
            IncrementalEventCount++;
            return;
        }

        var movedSlice = _entries.GetRange(oldIndex, count);
        _entries.RemoveRange(oldIndex, count);
        _entries.InsertRange(newIndex, movedSlice);

        var beforeAnchor = ResolveAnchorAtEntryIndex(newIndex + count);
        for (var i = 0; i < movedSlice.Count; i++)
        {
            if (movedSlice[i].MoveBefore(_arena, _parent, beforeAnchor))
            {
                TotalMoveCount++;
            }
        }

        IncrementalEventCount++;

        if (_updateItem is not null)
        {
            var start = Math.Min(oldIndex, newIndex);
            var end = Math.Max(oldIndex, newIndex) + count - 1;
            for (var i = start; i <= end && i < _entries.Count; i++)
            {
                NotifyEntryIndexShifted(_entries[i], i);
            }
        }
    }

    private void ApplyIncrementalReplace(IEnumerable<TItem> source, NotifyCollectionChangedEventArgs e)
    {
        if (e.NewItems is null || e.OldItems is null || e.NewItems.Count != e.OldItems.Count)
        {
            Reconcile(source);
            return;
        }

        var startIndex = e.NewStartingIndex >= 0 ? e.NewStartingIndex : e.OldStartingIndex;
        var count = e.NewItems.Count;
        if (startIndex < 0 || startIndex + count > _entries.Count)
        {
            Reconcile(source);
            return;
        }

        if (count > 1)
        {
            Reconcile(source);
            return;
        }

        var oldEntry = _entries[startIndex];
        var newItem = (TItem)e.NewItems[0]!;
        var newKey = _keySelector(newItem);

        if (_keyComparer.Equals(oldEntry.Key, newKey))
        {
            UpdateEntryIfChanged(oldEntry, newItem, startIndex, startIndex);
            IncrementalEventCount++;
            return;
        }

        if (_keyToEntry.ContainsKey(newKey))
        {
            throw new InvalidOperationException(
                $"Duplicate key '{newKey}' encountered during incremental Replace at index {startIndex}.");
        }

        // Mount replacement before destroying oldEntry so a failing mount leaves the previous item intact.
        var beforeAnchor = ResolveAnchorAtEntryIndex(startIndex + 1);
        var replacement = MountEntry(newKey, newItem, startIndex, beforeAnchor);

        _keyToEntry.Remove(oldEntry.Key);
        _entries[startIndex] = replacement;
        _keyToEntry[newKey] = replacement;
        oldEntry.DisposeAndDestroy(_arena);
        TotalUnmountCount++;
        IncrementalEventCount++;
    }

    private Entry MountEntry(TKey key, TItem item, int index, NodeId insertBefore)
    {
        var prevSibling = insertBefore.IsNone
            ? _arena.GetTopology(_parent).LastChild
            : _arena.GetTopology(insertBefore).PrevSibling;

        var entry = new Entry(key, item);
        var ctx = new ComponentMountContext(_arena);
        var succeeded = false;
        try
        {
            _mountItem(item, index, ref ctx, _parent, insertBefore, ref entry.Disposables);
            CollectInsertedNodes(prevSibling, insertBefore, entry);
            TotalMountCount++;
            succeeded = true;
            return entry;
        }
        finally
        {
            if (!succeeded)
            {
                try
                {
                    entry.Disposables.Dispose();
                }
                finally
                {
                    DestroyRangeBetween(prevSibling, insertBefore);
                }
            }
        }
    }

    private void UpdateEntryIfChanged(Entry entry, TItem newItem, int oldIndex, int newIndex)
    {
        var previousItem = entry.Item;
        entry.Item = newItem;

        if (_updateItem is null)
        {
            return;
        }

        if (oldIndex != newIndex || !EqualityComparer<TItem>.Default.Equals(previousItem, newItem))
        {
            _updateItem(newItem, newIndex, entry.GetNodesSpan());
        }
    }

    private void NotifyEntryIndexShifted(Entry entry, int newIndex)
    {
        _updateItem?.Invoke(entry.Item, newIndex, entry.GetNodesSpan());
    }

    private NodeId ResolveAnchorAtEntryIndex(int startIndex)
        => ResolveAnchorFromList(_entries, startIndex);

    private NodeId ResolveAnchorFromList(List<Entry> list, int startIndex)
    {
        for (var i = startIndex; i < list.Count; i++)
        {
            var entry = list[i];
            if (entry is null)
            {
                continue;
            }
            var first = entry.FirstLiveNode(_arena);
            if (!first.IsNone)
            {
                return first;
            }
        }
        return TrailingAnchor.Resolve(_arena);
    }

    private NodeId ResolveLiveNodeFromEntryIndex(int startIndex)
    {
        for (var i = startIndex; i < _entries.Count; i++)
        {
            var first = _entries[i].FirstLiveNode(_arena);
            if (!first.IsNone)
            {
                return first;
            }
        }
        return NodeId.None;
    }

    private void CollectInsertedNodes(NodeId prevSibling, NodeId insertBefore, Entry entry)
    {
        var cursor = prevSibling.IsNone
            ? _arena.GetTopology(_parent).FirstChild
            : (_arena.IsAlive(prevSibling) ? _arena.GetTopology(prevSibling).NextSibling : NodeId.None);

        while (!cursor.IsNone && cursor != insertBefore)
        {
            entry.AddNode(cursor);
            cursor = _arena.GetTopology(cursor).NextSibling;
        }
    }

    private void DestroyRangeBetween(NodeId prevSibling, NodeId insertBefore)
    {
        if (!_arena.IsAlive(_parent))
        {
            return;
        }

        var cursor = prevSibling.IsNone
            ? _arena.GetTopology(_parent).FirstChild
            : (_arena.IsAlive(prevSibling) ? _arena.GetTopology(prevSibling).NextSibling : NodeId.None);

        while (!cursor.IsNone && cursor != insertBefore)
        {
            var next = _arena.GetTopology(cursor).NextSibling;
            if (_arena.IsAlive(cursor))
            {
                _arena.DestroySubtree(cursor);
            }
            cursor = next;
        }
    }

    /// <summary>
    /// Patience-sorting O(N log N) Longest Increasing Subsequence over positive entries of <paramref name="values"/>
    /// (zero entries represent brand-new items and are skipped). Writes ascending indices into <paramref name="output"/>
    /// and returns the LIS length.
    /// </summary>
    private static int ComputeLisIndices(
        ReadOnlySpan<int> values,
        Span<int> tails,
        Span<int> predecessors,
        Span<int> output)
    {
        var lisLen = 0;
        for (var j = 0; j < values.Length; j++)
        {
            var val = values[j];
            if (val == 0)
            {
                continue;
            }

            if (lisLen == 0 || values[tails[lisLen - 1]] < val)
            {
                predecessors[j] = lisLen > 0 ? tails[lisLen - 1] : -1;
                tails[lisLen++] = j;
                continue;
            }

            var lo = 0;
            var hi = lisLen - 1;
            while (lo < hi)
            {
                var mid = (lo + hi) >> 1;
                if (values[tails[mid]] < val)
                {
                    lo = mid + 1;
                }
                else
                {
                    hi = mid;
                }
            }

            predecessors[j] = lo > 0 ? tails[lo - 1] : -1;
            tails[lo] = j;
        }

        var k = lisLen;
        var cur = lisLen > 0 ? tails[lisLen - 1] : -1;
        while (k > 0)
        {
            output[--k] = cur;
            cur = predecessors[cur];
        }

        return lisLen;
    }

    private sealed class Entry(TKey key, TItem item)
    {
        public readonly TKey Key = key;
        public TItem Item = item;
        public NodeId SingleNode;
        public List<NodeId>? MultiNodes;
        public DisposableBag Disposables;

        public void AddNode(NodeId node)
        {
            if (MultiNodes is not null)
            {
                MultiNodes.Add(node);
            }
            else if (SingleNode.IsNone)
            {
                SingleNode = node;
            }
            else
            {
                MultiNodes = new List<NodeId>(4) { SingleNode, node };
                SingleNode = NodeId.None;
            }
        }

        public ReadOnlySpan<NodeId> GetNodesSpan()
        {
            if (MultiNodes is not null)
            {
                return CollectionsMarshal.AsSpan(MultiNodes);
            }
            return SingleNode.IsNone
                ? ReadOnlySpan<NodeId>.Empty
                : MemoryMarshal.CreateReadOnlySpan(ref SingleNode, 1);
        }

        public NodeId FirstLiveNode(NodeArena arena)
        {
            if (MultiNodes is not null)
            {
                for (var i = 0; i < MultiNodes.Count; i++)
                {
                    var node = MultiNodes[i];
                    if (arena.IsAlive(node))
                    {
                        return node;
                    }
                }
                return NodeId.None;
            }

            return !SingleNode.IsNone && arena.IsAlive(SingleNode) ? SingleNode : NodeId.None;
        }

        public bool MoveBefore(NodeArena arena, NodeId parent, NodeId beforeChild)
        {
            if (MultiNodes is not null)
            {
                var movedAny = false;
                var target = beforeChild;
                for (var i = MultiNodes.Count - 1; i >= 0; i--)
                {
                    var node = MultiNodes[i];
                    if (!arena.IsAlive(node))
                    {
                        continue;
                    }

                    if (node != target && arena.GetTopology(node).NextSibling != target)
                    {
                        arena.MoveBefore(parent, node, target);
                        movedAny = true;
                    }
                    target = node;
                }
                return movedAny;
            }

            if (!SingleNode.IsNone && arena.IsAlive(SingleNode)
                && SingleNode != beforeChild
                && arena.GetTopology(SingleNode).NextSibling != beforeChild)
            {
                arena.MoveBefore(parent, SingleNode, beforeChild);
                return true;
            }

            return false;
        }

        public void DisposeAndDestroy(NodeArena arena)
        {
            try
            {
                Disposables.Dispose();
            }
            finally
            {
                if (MultiNodes is not null)
                {
                    for (var i = MultiNodes.Count - 1; i >= 0; i--)
                    {
                        var node = MultiNodes[i];
                        if (arena.IsAlive(node))
                        {
                            arena.DestroySubtree(node);
                        }
                    }
                    MultiNodes.Clear();
                }
                else if (!SingleNode.IsNone)
                {
                    var node = SingleNode;
                    SingleNode = NodeId.None;
                    if (arena.IsAlive(node))
                    {
                        arena.DestroySubtree(node);
                    }
                }
            }
        }
    }
}
