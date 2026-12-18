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

    /// <summary>
    /// Appends all currently live direct child nodes owned by this slot (including nodes dynamically materialized
    /// by nested slots) in exact sibling order to <paramref name="destination"/>.
    /// </summary>
    void CollectLiveNodes(NodeArena arena, List<NodeId> destination);
}

/// <summary>
/// Extended <see cref="ISlotAnchor"/> whose trailing successor anchor can be retargeted dynamically
/// (implemented by <see cref="AnchorSlot"/>, <see cref="ConditionalSlot"/>, and <see cref="KeyedListReconciler{TItem, TKey}"/>).
/// </summary>
public interface ISlotAnchorHost : ISlotAnchor
{
    /// <summary>Direct parent container into which this slot mounts its nodes.</summary>
    NodeId Parent { get; }

    /// <summary>Anchor identifying the sibling or slot immediately following this slot.</summary>
    SlotAnchor TrailingAnchor { get; set; }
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
/// Owns a contiguous anchored range of zero, one, or many direct child nodes (including nested dynamic slots)
/// and a scoped <see cref="DisposableBag"/> inside a parent node. Supports mounting, moving, replacing, and
/// tearing down retained subtrees with zero phantom nodes and full rollback on exception.
/// </summary>
public sealed class AnchorSlot : ISlotAnchorHost, IDisposable
{
    private readonly List<NodeId> _nodes = new(2);
    private readonly List<NodeId> _trackedNodes = new(4);
    private List<SlotSegment>? _segments;
    private List<NodeId>? _nestedScratch;
    private TrailingAnchorForwarder? _trailingForwarder;
    private ISlotAnchor? _lastRegisteredNestedSlot;
    private DisposableBag _disposables;
    private bool _isMounting;
    private NodeId _mountSegmentCursor;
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

    /// <inheritdoc />
    public SlotAnchor TrailingAnchor { get; set; }

    /// <summary>Direct static child nodes currently owned by this slot in sibling order.</summary>
    public IReadOnlyList<NodeId> ActiveNodes => _nodes;

    /// <summary>Number of direct static child nodes currently owned by this slot.</summary>
    public int ActiveNodeCount => _nodes.Count;

    /// <summary>True when one or more nested dynamic slots are registered inside this slot.</summary>
    public bool HasNestedSlots => _segments is not null;

    /// <inheritdoc />
    public NodeId FirstLiveNode
    {
        get
        {
            if (_segments is not null)
            {
                for (var i = 0; i < _segments.Count; i++)
                {
                    var seg = _segments[i];
                    if (seg.NestedSlot is not null)
                    {
                        var nestedFirst = seg.NestedSlot.FirstLiveNode;
                        if (!nestedFirst.IsNone && Arena.IsAlive(nestedFirst))
                        {
                            return nestedFirst;
                        }
                    }
                    else if (!seg.Node.IsNone && Arena.IsAlive(seg.Node))
                    {
                        return seg.Node;
                    }
                }
                return NodeId.None;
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
    /// Registers a nested child slot mounted directly inside this slot's parent so <see cref="FirstLiveNode"/>,
    /// <see cref="CollectLiveNodes"/>, <see cref="MoveBefore"/>, and dynamic trailing anchor chaining stay exact
    /// even when the nested slot starts empty and materializes later.
    /// </summary>
    public void RegisterChildAnchor(ISlotAnchor childAnchor)
    {
        ArgumentNullException.ThrowIfNull(childAnchor);
        if (!_isMounting)
        {
            return;
        }

        // Defense-in-depth: never register a slot belonging to a different parent container (e.g. a descendant element).
        if (childAnchor is ISlotAnchorHost host && host.Parent != Parent)
        {
            return;
        }

        _segments ??= new List<SlotSegment>(4);
        _nestedScratch ??= new List<NodeId>(4);
        _nestedScratch.Clear();
        childAnchor.CollectLiveNodes(Arena, _nestedScratch);

        var childFirst = _nestedScratch.Count > 0 ? _nestedScratch[0] : NodeId.None;
        var childLast = _nestedScratch.Count > 0 ? _nestedScratch[^1] : NodeId.None;
        var stopAt = !childFirst.IsNone ? childFirst : _mountInsertBefore;

        var firstStaticInGap = CollectStaticGap(stopAt, addToSegments: true);
        if (_lastRegisteredNestedSlot is ISlotAnchorHost prevHost)
        {
            prevHost.TrailingAnchor = !firstStaticInGap.IsNone
                ? SlotAnchor.BeforeNode(firstStaticInGap)
                : SlotAnchor.BeforeSlot(childAnchor);
        }

        if (!childLast.IsNone)
        {
            _mountSegmentCursor = childLast;
        }

        _segments.Add(new SlotSegment(NodeId.None, childAnchor));
        _lastRegisteredNestedSlot = childAnchor;
    }

    /// <inheritdoc />
    public NodeId ResolveInsertBefore(NodeArena arena)
    {
        var first = FirstLiveNode;
        return !first.IsNone ? first : TrailingAnchor.Resolve(arena);
    }

    /// <inheritdoc />
    public void CollectLiveNodes(NodeArena arena, List<NodeId> destination)
    {
        ArgumentNullException.ThrowIfNull(arena);
        ArgumentNullException.ThrowIfNull(destination);

        if (_segments is not null)
        {
            for (var i = 0; i < _segments.Count; i++)
            {
                var seg = _segments[i];
                if (seg.NestedSlot is not null)
                {
                    seg.NestedSlot.CollectLiveNodes(arena, destination);
                }
                else if (!seg.Node.IsNone && arena.IsAlive(seg.Node))
                {
                    destination.Add(seg.Node);
                }
            }
            return;
        }

        for (var i = 0; i < _nodes.Count; i++)
        {
            var node = _nodes[i];
            if (arena.IsAlive(node))
            {
                destination.Add(node);
            }
        }
    }

    /// <summary>
    /// Moves all currently live direct child nodes owned by this slot (including nodes dynamically materialized
    /// by nested slots) immediately before <paramref name="beforeChild"/> in exact sibling order.
    /// Returns <see langword="true"/> if at least one <see cref="NodeArena.MoveBefore"/> operation was performed.
    /// </summary>
    public bool MoveBefore(NodeId beforeChild, List<NodeId>? scratch = null)
    {
        if (_segments is null)
        {
            if (_nodes.Count == 0)
            {
                return false;
            }

            if (_nodes.Count == 1)
            {
                var single = _nodes[0];
                if (Arena.IsAlive(single)
                    && single != beforeChild
                    && Arena.GetTopology(single).NextSibling != beforeChild)
                {
                    Arena.MoveBefore(Parent, single, beforeChild);
                    return true;
                }
                return false;
            }

            return MoveNodeListBefore(_nodes, beforeChild);
        }

        var live = scratch ?? (_nestedScratch ??= new List<NodeId>(4));
        live.Clear();
        CollectLiveNodes(Arena, live);
        return MoveNodeListBefore(live, beforeChild);
    }

    /// <summary>
    /// Clears any previously mounted content and invokes <paramref name="render"/> to mount replacement content
    /// at this slot's exact anchor position. Rolls back all created nodes (attached or detached) and subscriptions
    /// if <paramref name="render"/> throws.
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
        _mountSegmentCursor = prevSibling;
        _mountInsertBefore = insertBefore;
        _lastRegisteredNestedSlot = null;
        _trackedNodes.Clear();

        var ctx = new ComponentMountContext(Arena, _trackedNodes, activeSlot: this);
        var succeeded = false;
        try
        {
            render(ref ctx, Parent, insertBefore, ref _disposables);

            if (_segments is null)
            {
                _ = CollectStaticGap(insertBefore, addToSegments: false);
            }
            else
            {
                var firstTrailingStatic = CollectStaticGap(insertBefore, addToSegments: true);
                if (_lastRegisteredNestedSlot is ISlotAnchorHost lastHost)
                {
                    if (!firstTrailingStatic.IsNone)
                    {
                        lastHost.TrailingAnchor = SlotAnchor.BeforeNode(firstTrailingStatic);
                    }
                    else
                    {
                        _trailingForwarder ??= new TrailingAnchorForwarder(this);
                        lastHost.TrailingAnchor = SlotAnchor.BeforeSlot(_trailingForwarder);
                    }
                }
            }

            succeeded = true;
        }
        finally
        {
            _isMounting = false;
            _mountSegmentCursor = NodeId.None;
            _mountInsertBefore = NodeId.None;
            _lastRegisteredNestedSlot = null;

            if (!succeeded)
            {
                try
                {
                    _disposables.Dispose();
                }
                finally
                {
                    _segments?.Clear();
                    _segments = null;
                    _nodes.Clear();
                    DestroyRangeBetween(prevSibling, insertBefore);
                    for (var i = _trackedNodes.Count - 1; i >= 0; i--)
                    {
                        var orphan = _trackedNodes[i];
                        if (Arena.IsAlive(orphan))
                        {
                            Arena.DestroySubtree(orphan);
                        }
                    }
                }
            }

            _trackedNodes.Clear();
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
            _segments?.Clear();
            _segments = null;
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

    internal ReadOnlySpan<NodeId> GetLiveNodesSpan(List<NodeId> scratch)
    {
        if (_segments is null)
        {
            return CollectionsMarshal.AsSpan(_nodes);
        }

        scratch.Clear();
        CollectLiveNodes(Arena, scratch);
        return CollectionsMarshal.AsSpan(scratch);
    }

    private NodeId CollectStaticGap(NodeId stopBefore, bool addToSegments)
    {
        if (!Arena.IsAlive(Parent))
        {
            return NodeId.None;
        }

        var cursor = _mountSegmentCursor.IsNone
            ? Arena.GetTopology(Parent).FirstChild
            : (Arena.IsAlive(_mountSegmentCursor) ? Arena.GetTopology(_mountSegmentCursor).NextSibling : NodeId.None);

        var firstStatic = NodeId.None;
        while (!cursor.IsNone && cursor != stopBefore)
        {
            if (firstStatic.IsNone)
            {
                firstStatic = cursor;
            }

            _nodes.Add(cursor);
            if (addToSegments)
            {
                _segments!.Add(new SlotSegment(cursor, null));
            }
            _mountSegmentCursor = cursor;
            cursor = Arena.GetTopology(cursor).NextSibling;
        }

        return firstStatic;
    }

    private bool MoveNodeListBefore(List<NodeId> list, NodeId beforeChild)
    {
        var movedAny = false;
        var target = beforeChild;
        for (var i = list.Count - 1; i >= 0; i--)
        {
            var node = list[i];
            if (!Arena.IsAlive(node))
            {
                continue;
            }

            if (node != target && Arena.GetTopology(node).NextSibling != target)
            {
                Arena.MoveBefore(Parent, node, target);
                movedAny = true;
            }
            target = node;
        }
        return movedAny;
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

    private readonly struct SlotSegment(NodeId node, ISlotAnchor? nestedSlot)
    {
        public readonly NodeId Node = node;
        public readonly ISlotAnchor? NestedSlot = nestedSlot;
    }

    private sealed class TrailingAnchorForwarder(AnchorSlot owner) : ISlotAnchor
    {
        public NodeId FirstLiveNode => owner.TrailingAnchor.Resolve(owner.Arena);
        public NodeId ResolveInsertBefore(NodeArena arena) => owner.TrailingAnchor.Resolve(arena);
        public void CollectLiveNodes(NodeArena arena, List<NodeId> destination) { }
    }
}

/// <summary>
/// Manages an anchored conditional template region (<c>@if</c> / <c>@else if</c> / <c>@else</c> / <c>@switch</c>).
/// Switching branches tears down the previous branch's <see cref="DisposableBag"/> and nodes before mounting the
/// next branch in the exact sibling position; re-evaluating to the same branch index is an O(1) no-op.
/// </summary>
public sealed class ConditionalSlot : ISlotAnchorHost, IDisposable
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

    /// <summary>Direct static child nodes currently owned by the active branch.</summary>
    public IReadOnlyList<NodeId> ActiveNodes => _anchor.ActiveNodes;

    /// <inheritdoc />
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

    /// <inheritdoc />
    public void CollectLiveNodes(NodeArena arena, List<NodeId> destination)
        => _anchor.CollectLiveNodes(arena, destination);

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
public sealed class KeyedListReconciler<TItem, TKey> : ISlotAnchorHost, IDisposable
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
    private readonly List<NodeId> _liveNodeScratch = new(4);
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

    /// <inheritdoc />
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

    /// <inheritdoc />
    public void CollectLiveNodes(NodeArena arena, List<NodeId> destination)
    {
        ArgumentNullException.ThrowIfNull(arena);
        ArgumentNullException.ThrowIfNull(destination);
        for (var i = 0; i < _entries.Count; i++)
        {
            _entries[i].Slot.CollectLiveNodes(arena, destination);
        }
    }

    /// <summary>Returns the first live <see cref="NodeId"/> owned by the item at <paramref name="index"/>.</summary>
    public NodeId GetItemFirstNode(int index)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(index);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(index, _entries.Count);
        return _entries[index].Slot.FirstLiveNode;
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
                SyncEntryIndices();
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
                    SyncEntryIndices(oldStart);
                    insertSucceeded = true;
                }
                finally
                {
                    if (!insertSucceeded)
                    {
                        DisposeEntriesLifo(inserted, removeKeysFromMap: true);
                    }
                }
                return;
            }

            // Fast path 6: pure contiguous removal (0 moves, 0 mounts).
            if (newStart > newEnd && oldStart <= oldEnd)
            {
                var removeCount = oldEnd - oldStart + 1;
                var removedSlice = _entries.GetRange(oldStart, removeCount);
                _entries.RemoveRange(oldStart, removeCount);
                SyncEntryIndices(oldStart);
                DisposeEntriesLifo(removedSlice, removeKeysFromMap: true);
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
    /// <see cref="INotifyCollectionChanged"/>, subscribes for updates. When <paramref name="deferToUiThread"/> is
    /// <see langword="null"/>, notifications apply incrementally; when non-<see langword="null"/>, deferred
    /// notifications are coalesced into a single snapshot <see cref="Reconcile"/> on the UI thread to prevent
    /// stale-event replay collisions (such as background <c>Clear()</c> + <c>Add(X)</c>).
    /// </summary>
    public IDisposable AttachCollection(IEnumerable<TItem> source, Action<Action>? deferToUiThread = null)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentNullException.ThrowIfNull(source);

        if (deferToUiThread is null)
        {
            return AttachCollectionCore(source, checkUiThread: null, runImmediate: null, postDeferred: null);
        }

        return AttachCollectionCore(source, checkUiThread: static () => false, runImmediate: null, postDeferred: deferToUiThread);
    }

    /// <summary>
    /// Reconciles immediately against <paramref name="source"/> and subscribes with explicit UI-thread affinity:
    /// UI-thread events execute incrementally via <paramref name="runImmediateOnUiThread"/>, while off-thread events
    /// coalesce into a single <see cref="Reconcile"/> posted to <paramref name="postDeferredToUiThread"/>.
    /// </summary>
    public IDisposable AttachCollection(
        IEnumerable<TItem> source,
        Func<bool> checkUiThread,
        Action<Action> runImmediateOnUiThread,
        Action<Action> postDeferredToUiThread)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(checkUiThread);
        ArgumentNullException.ThrowIfNull(runImmediateOnUiThread);
        ArgumentNullException.ThrowIfNull(postDeferredToUiThread);

        return AttachCollectionCore(source, checkUiThread, runImmediateOnUiThread, postDeferredToUiThread);
    }

    private IDisposable AttachCollectionCore(
        IEnumerable<TItem> source,
        Func<bool>? checkUiThread,
        Action<Action>? runImmediate,
        Action<Action>? postDeferred)
    {
        Reconcile(source);

        if (source is not INotifyCollectionChanged notifySource)
        {
            return new ActionDisposable(static () => { });
        }

        var unsubscribed = false;
        var deferredPending = 0;

        void ScheduleCoalescedReconcile()
        {
            if (Interlocked.Exchange(ref deferredPending, 1) != 0)
            {
                return;
            }

            postDeferred!(() =>
            {
                Volatile.Write(ref deferredPending, 0);
                if (!unsubscribed && !_disposed)
                {
                    Reconcile(source);
                }
            });
        }

        void OnCollectionChanged(object? sender, NotifyCollectionChangedEventArgs e)
        {
            if (unsubscribed || _disposed)
            {
                return;
            }

            if (postDeferred is null)
            {
                ApplyCollectionChanged(source, e);
                return;
            }

            if (checkUiThread is not null && checkUiThread() && Volatile.Read(ref deferredPending) == 0)
            {
                if (runImmediate is not null)
                {
                    runImmediate(() =>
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
                return;
            }

            ScheduleCoalescedReconcile();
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

    /// <summary>Unmounts and destroys all currently mounted list items in LIFO order, draining every entry even if one throws.</summary>
    public void Clear()
    {
        if (_entries.Count == 0)
        {
            _keyToEntry.Clear();
            return;
        }

        List<Exception>? exceptions = null;
        while (_entries.Count > 0)
        {
            var lastIndex = _entries.Count - 1;
            var entry = _entries[lastIndex];
            _entries.RemoveAt(lastIndex);
            _keyToEntry.Remove(entry.Key);
            TotalUnmountCount++;
            try
            {
                entry.Slot.Dispose();
            }
            catch (Exception ex)
            {
                exceptions ??= new List<Exception>(1);
                exceptions.Add(ex);
            }
        }
        _keyToEntry.Clear();

        DisposableBag.ThrowCollectedExceptions(exceptions);
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }
        _disposed = true;

        List<Exception>? exceptions = null;
        if (_attachments is not null)
        {
            while (_attachments.Count > 0)
            {
                var lastIndex = _attachments.Count - 1;
                var attachment = _attachments[lastIndex];
                _attachments.RemoveAt(lastIndex);
                try
                {
                    attachment.Dispose();
                }
                catch (Exception ex)
                {
                    exceptions ??= new List<Exception>(1);
                    exceptions.Add(ex);
                }
            }
        }

        try
        {
            Clear();
        }
        catch (Exception ex)
        {
            exceptions ??= new List<Exception>(1);
            exceptions.Add(ex);
        }

        DisposableBag.ThrowCollectedExceptions(exceptions);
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
        List<Entry>? toRemove = null;

        try
        {
            // Partition old middle items into survivors placed in _nextEntries vs removed items.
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
                    toRemove ??= new List<Entry>(4);
                    toRemove.Add(oldEntry);
                }
            }

            if (toRemove is not null)
            {
                DisposeEntriesLifo(toRemove, removeKeysFromMap: true);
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

                    var firstLive = mounted.Slot.FirstLiveNode;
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
                            if (entry.Slot.MoveBefore(nextAnchor, _liveNodeScratch))
                            {
                                TotalMoveCount++;
                            }
                        }
                    }

                    var firstLive = entry.Slot.FirstLiveNode;
                    if (!firstLive.IsNone)
                    {
                        nextAnchor = firstLive;
                    }
                }
            }

            (_entries, _nextEntries) = (_nextEntries, _entries);
            _nextEntries.Clear();
            SyncEntryIndices();
            swapped = true;

            // Run item updates only after _entries and CurrentIndex match the final physical order,
            // so nested dynamic slots resolve entry.SuccessorAnchor against the new sibling order.
            for (var j = 0; j < toBePatched; j++)
            {
                var oldIdxPlusOne = newIndexToOldIndexPlusOne[j];
                if (oldIdxPlusOne > 0)
                {
                    var newIdx = newStart + j;
                    UpdateEntryIfChanged(_entries[newIdx], _nextItems[newIdx], oldIdxPlusOne - 1, newIdx);
                }
            }
        }
        finally
        {
            if (!swapped)
            {
                // Rebuild _entries in exact physical NodeArena sibling order so a subsequent retry never
                // desynchronizes prefix/suffix trimming from the actual tree topology.
                RecoverEntriesInPhysicalArenaOrder(_nextEntries);
                _nextEntries.Clear();
            }

            ArrayPool<int>.Shared.Return(newIndexToOldIndexPlusOne);
            if (tails is not null) ArrayPool<int>.Shared.Return(tails);
            if (predecessors is not null) ArrayPool<int>.Shared.Return(predecessors);
            if (lisIndices is not null) ArrayPool<int>.Shared.Return(lisIndices);
        }
    }

    private void RecoverEntriesInPhysicalArenaOrder(List<Entry> partialNext)
    {
        var liveMap = new Dictionary<NodeId, Entry>(partialNext.Count);
        var zeroNodeEntries = new List<Entry>();

        for (var i = 0; i < partialNext.Count; i++)
        {
            var entry = partialNext[i];
            if (entry is null)
            {
                continue;
            }

            var first = entry.Slot.FirstLiveNode;
            if (!first.IsNone)
            {
                liveMap[first] = entry;
            }
            else
            {
                zeroNodeEntries.Add(entry);
            }
        }

        _entries.Clear();
        _keyToEntry.Clear();

        if (_arena.IsAlive(_parent) && liveMap.Count > 0)
        {
            for (var cur = _arena.GetTopology(_parent).FirstChild; !cur.IsNone; cur = _arena.GetTopology(cur).NextSibling)
            {
                if (liveMap.Remove(cur, out var found))
                {
                    _entries.Add(found);
                    _keyToEntry[found.Key] = found;
                }
            }
        }

        foreach (var remaining in liveMap.Values)
        {
            _entries.Add(remaining);
            _keyToEntry[remaining.Key] = remaining;
        }

        for (var i = 0; i < zeroNodeEntries.Count; i++)
        {
            var emptyEntry = zeroNodeEntries[i];
            _entries.Add(emptyEntry);
            _keyToEntry[emptyEntry.Key] = emptyEntry;
        }

        SyncEntryIndices();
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
            SyncEntryIndices(insertIndex);
            addSucceeded = true;
        }
        finally
        {
            if (!addSucceeded)
            {
                DisposeEntriesLifo(mounted, removeKeysFromMap: true);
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

        var removedSlice = _entries.GetRange(removeIndex, removeCount);
        _entries.RemoveRange(removeIndex, removeCount);
        SyncEntryIndices(removeIndex);
        IncrementalEventCount++;

        DisposeEntriesLifo(removedSlice, removeKeysFromMap: true);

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
        SyncEntryIndices(Math.Min(oldIndex, newIndex));

        var beforeAnchor = ResolveAnchorAtEntryIndex(newIndex + count);
        for (var i = 0; i < movedSlice.Count; i++)
        {
            if (movedSlice[i].Slot.MoveBefore(beforeAnchor, _liveNodeScratch))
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
        replacement.CurrentIndex = startIndex;
        TotalUnmountCount++;
        IncrementalEventCount++;
        oldEntry.Slot.Dispose();
    }

    private Entry MountEntry(TKey key, TItem item, int index, NodeId insertBefore)
    {
        var entry = new Entry(this, key, item, index, _arena, _parent, insertBefore);
        var succeeded = false;
        try
        {
            entry.Slot.Mount((ref ComponentMountContext ctx, NodeId parent, NodeId before, ref DisposableBag disp) =>
            {
                _mountItem(item, index, ref ctx, parent, before, ref disp);
            });
            // Switch the entry's slot from its initial mount-time anchor to its live successor anchor so
            // nested dynamic slots (e.g. @if inside @for) always resolve the entry's current successor across moves.
            entry.Slot.TrailingAnchor = SlotAnchor.BeforeSlot(entry.SuccessorAnchor);
            TotalMountCount++;
            succeeded = true;
            return entry;
        }
        finally
        {
            if (!succeeded)
            {
                entry.Slot.Dispose();
            }
        }
    }

    private void DisposeEntriesLifo(List<Entry> entries, bool removeKeysFromMap)
    {
        List<Exception>? exceptions = null;
        for (var i = entries.Count - 1; i >= 0; i--)
        {
            var entry = entries[i];
            if (removeKeysFromMap)
            {
                _keyToEntry.Remove(entry.Key);
            }
            TotalUnmountCount++;
            try
            {
                entry.Slot.Dispose();
            }
            catch (Exception ex)
            {
                exceptions ??= new List<Exception>(1);
                exceptions.Add(ex);
            }
        }
        DisposableBag.ThrowCollectedExceptions(exceptions);
    }

    private void SyncEntryIndices(int startIndex = 0)
    {
        for (var i = startIndex; i < _entries.Count; i++)
        {
            _entries[i].CurrentIndex = i;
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
            _updateItem(newItem, newIndex, entry.Slot.GetLiveNodesSpan(_liveNodeScratch));
        }
    }

    private void NotifyEntryIndexShifted(Entry entry, int newIndex)
    {
        _updateItem?.Invoke(entry.Item, newIndex, entry.Slot.GetLiveNodesSpan(_liveNodeScratch));
    }

    private NodeId ResolveAnchorAfterEntry(Entry entry)
        => ResolveAnchorAtEntryIndex(entry.CurrentIndex + 1);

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
            var first = entry.Slot.FirstLiveNode;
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
            var first = _entries[i].Slot.FirstLiveNode;
            if (!first.IsNone)
            {
                return first;
            }
        }
        return NodeId.None;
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

    private sealed class Entry : IDisposable
    {
        public readonly TKey Key;
        public TItem Item;
        public int CurrentIndex;
        public readonly AnchorSlot Slot;
        public readonly EntrySuccessorAnchor SuccessorAnchor;

        public Entry(
            KeyedListReconciler<TItem, TKey> owner,
            TKey key,
            TItem item,
            int initialIndex,
            NodeArena arena,
            NodeId parent,
            NodeId initialInsertBefore)
        {
            Key = key;
            Item = item;
            CurrentIndex = initialIndex;
            SuccessorAnchor = new EntrySuccessorAnchor(owner, this);
            Slot = new AnchorSlot(arena, parent, SlotAnchor.BeforeNode(initialInsertBefore));
        }

        public void Dispose() => Slot.Dispose();
    }

    private sealed class EntrySuccessorAnchor(KeyedListReconciler<TItem, TKey> owner, Entry entry) : ISlotAnchor
    {
        public NodeId FirstLiveNode => owner.ResolveAnchorAfterEntry(entry);
        public NodeId ResolveInsertBefore(NodeArena arena) => owner.ResolveAnchorAfterEntry(entry);
        public void CollectLiveNodes(NodeArena arena, List<NodeId> destination) { }
    }
}
