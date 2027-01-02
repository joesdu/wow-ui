using System.Buffers;

namespace WowUI.Core;

public struct TreeTopology
{
    public NodeId Parent;
    public NodeId FirstChild;
    public NodeId LastChild;
    public NodeId PrevSibling;
    public NodeId NextSibling;
    public int ChildCount;
}

public struct NodeBoxModel
{
    public LayoutRect BorderBox;
    public EdgeInsets Margin;
    public EdgeInsets Border;
    public EdgeInsets Padding;

    public LayoutRect ContentBox => new(
        BorderBox.X + Border.Left + Padding.Left,
        BorderBox.Y + Border.Top + Padding.Top,
        MathF.Max(0, BorderBox.Width - Border.Horizontal - Padding.Horizontal),
        MathF.Max(0, BorderBox.Height - Border.Vertical - Padding.Vertical));
}

public struct NodeLayoutSpec
{
    public bool IsFlexRow;
    public bool HasExplicitWidth;
    public bool HasExplicitHeight;
    public float Width;
    public float Height;
    public float MinWidth;
    public float MinHeight;
    public float Gap;
    public float FlexGrow;
    public float FlexShrink;
    public EdgeInsets Margin;
    public EdgeInsets Border;
    public EdgeInsets Padding;
    public byte JustifyContent; // 0=Start,1=Center,2=End,3=SpaceBetween,4=SpaceAround
    public byte AlignItems;     // 0=Stretch,1=Start,2=Center,3=End
    public LayoutDirection Direction; // 0=Ltr,1=Rtl
}

public struct NodeVisualStyle
{
    public uint BackgroundRgba;
    public uint BorderColorRgba;
    public uint TextColorRgba;
    public float BorderRadius;
    public float FontSize;
    public float Opacity;
    public float TranslateX;
    public float TranslateY;
    public uint StyleSheetHandle;
    public uint ThemeHash;
    public ushort FontFamilyAtom;

    public static NodeVisualStyle Default => new()
    {
        BackgroundRgba = 0x00000000u,
        BorderColorRgba = 0x00000000u,
        TextColorRgba = 0xFF1F1F1Fu,
        BorderRadius = 0f,
        FontSize = 14f,
        Opacity = 1f
    };
}

/// <summary>
/// Data-oriented Structure-of-Arrays (SoA) arena storing hot UI tree data contiguously for cache locality and low GC pressure.
/// </summary>
public sealed class NodeArena
{
    private struct SmallClassAtomSet
    {
        public ulong PackedAtoms;
        public ulong ClassMask;
        public byte InlineCount;
        public HashSet<ushort>? Overflow;

        public readonly int Count => Overflow is not null ? Overflow.Count : InlineCount;

        public readonly bool Contains(ushort atom)
        {
            if (Overflow is not null) return Overflow.Contains(atom);
            var n = InlineCount;
            if (n == 0 || atom == 0) return false;
            var packed = PackedAtoms;
            for (var i = 0; i < n; i++)
            {
                if ((ushort)((packed >> (i * 16)) & 0xFFFFUL) == atom) return true;
            }
            return false;
        }

        public bool Add(ushort atom)
        {
            if (Overflow is not null)
            {
                if (!Overflow.Add(atom)) return false;
                ClassMask |= 1UL << (atom & 63);
                return true;
            }

            if (atom == 0)
            {
                PromoteToOverflow();
                if (!Overflow!.Add(0)) return false;
                ClassMask |= 1UL;
                return true;
            }

            var n = InlineCount;
            var packed = PackedAtoms;
            for (var i = 0; i < n; i++)
            {
                if ((ushort)((packed >> (i * 16)) & 0xFFFFUL) == atom) return false;
            }

            if (n < 4)
            {
                PackedAtoms = packed | ((ulong)atom << (n * 16));
                InlineCount = (byte)(n + 1);
                ClassMask |= 1UL << (atom & 63);
                return true;
            }

            PromoteToOverflow();
            Overflow!.Add(atom);
            ClassMask |= 1UL << (atom & 63);
            return true;
        }

        public bool Remove(ushort atom)
        {
            if (Overflow is not null)
            {
                if (!Overflow.Remove(atom)) return false;
                ulong mask = 0UL;
                foreach (var a in Overflow) mask |= 1UL << (a & 63);
                ClassMask = mask;
                return true;
            }

            var n = InlineCount;
            if (n == 0 || atom == 0) return false;
            var packed = PackedAtoms;
            var foundIdx = -1;
            for (var i = 0; i < n; i++)
            {
                if ((ushort)((packed >> (i * 16)) & 0xFFFFUL) == atom)
                {
                    foundIdx = i;
                    break;
                }
            }
            if (foundIdx < 0) return false;

            ulong nextPacked = 0UL;
            ulong nextMask = 0UL;
            var dst = 0;
            for (var i = 0; i < n; i++)
            {
                if (i == foundIdx) continue;
                var a = (ushort)((packed >> (i * 16)) & 0xFFFFUL);
                nextPacked |= (ulong)a << (dst * 16);
                nextMask |= 1UL << (a & 63);
                dst++;
            }
            PackedAtoms = nextPacked;
            ClassMask = nextMask;
            InlineCount = (byte)(n - 1);
            return true;
        }

        public readonly ulong ComputeFingerprint()
        {
            ulong sum = 0UL;
            ulong xor = 0UL;
            ulong count = 0UL;
            if (Overflow is not null)
            {
                foreach (var atom in Overflow)
                {
                    var h = MixAtom(atom);
                    sum += h;
                    xor ^= h;
                    count++;
                }
            }
            else
            {
                var n = InlineCount;
                var packed = PackedAtoms;
                for (var i = 0; i < n; i++)
                {
                    var h = MixAtom((ushort)((packed >> (i * 16)) & 0xFFFFUL));
                    sum += h;
                    xor ^= h;
                    count++;
                }
            }
            return sum ^ (xor * 0xBF58476D1CE4E5B9UL) ^ (count << 48);
        }

        public readonly IReadOnlyCollection<ushort> ToReadOnlyCollection()
        {
            if (Overflow is not null) return Overflow;
            var n = InlineCount;
            if (n == 0) return [];
            var arr = new ushort[n];
            var packed = PackedAtoms;
            for (var i = 0; i < n; i++)
            {
                arr[i] = (ushort)((packed >> (i * 16)) & 0xFFFFUL);
            }
            return arr;
        }

        private void PromoteToOverflow()
        {
            var set = new HashSet<ushort>(InlineCount + 2);
            var packed = PackedAtoms;
            for (var i = 0; i < InlineCount; i++)
            {
                set.Add((ushort)((packed >> (i * 16)) & 0xFFFFUL));
            }
            Overflow = set;
            PackedAtoms = 0UL;
            InlineCount = 0;
        }

        private static ulong MixAtom(ushort atom)
        {
            var h = (ulong)atom * 0x9E3779B97F4A7C15UL;
            h ^= h >> 30;
            h *= 0xBF58476D1CE4E5B9UL;
            h ^= h >> 27;
            h *= 0x94D049BB133111EBUL;
            return h ^ (h >> 31);
        }
    }

    private struct SmallLegacyEventSlot
    {
        public EventKind Kind0;
        public Action? Handler0;
        public Dictionary<EventKind, Action>? Overflow;

        public void Set(EventKind kind, Action handler)
        {
            if (Overflow is not null)
            {
                Overflow[kind] = handler;
                return;
            }
            if (Handler0 is null || Kind0 == kind)
            {
                Kind0 = kind;
                Handler0 = handler;
                return;
            }
            var map = new Dictionary<EventKind, Action>(2)
            {
                [Kind0] = Handler0,
                [kind] = handler
            };
            Overflow = map;
            Handler0 = null;
        }

        public readonly bool TryGet(EventKind kind, out Action? handler)
        {
            if (Overflow is not null) return Overflow.TryGetValue(kind, out handler);
            if (Handler0 is not null && Kind0 == kind)
            {
                handler = Handler0;
                return true;
            }
            handler = null;
            return false;
        }

        public readonly bool Contains(EventKind kind)
            => Overflow is not null ? Overflow.ContainsKey(kind) : (Handler0 is not null && Kind0 == kind);
    }

    private readonly record struct RoutedListenerEntry(EventKind Kind, RoutedEventListener Listener);

    private struct SmallRoutedListenerSlot
    {
        public EventKind Kind0;
        public RoutedEventListener Listener0;
        public bool HasInline;
        public List<RoutedListenerEntry>? Overflow;

        public void Add(EventKind kind, RoutedEventListener listener)
        {
            if (Overflow is not null)
            {
                Overflow.Add(new RoutedListenerEntry(kind, listener));
                return;
            }
            if (!HasInline)
            {
                Kind0 = kind;
                Listener0 = listener;
                HasInline = true;
                return;
            }
            var list = new List<RoutedListenerEntry>(3)
            {
                new(Kind0, Listener0),
                new(kind, listener)
            };
            Overflow = list;
            HasInline = false;
            Listener0 = default;
        }

        public bool Remove(EventKind kind, RoutedEventListener target)
        {
            if (Overflow is not null)
            {
                for (var i = 0; i < Overflow.Count; i++)
                {
                    if (Overflow[i].Kind == kind && Overflow[i].Listener.Equals(target))
                    {
                        Overflow.RemoveAt(i);
                        return true;
                    }
                }
                return false;
            }
            if (HasInline && Kind0 == kind && Listener0.Equals(target))
            {
                HasInline = false;
                Listener0 = default;
                return true;
            }
            return false;
        }

        public readonly bool HasKind(EventKind kind)
        {
            if (Overflow is not null)
            {
                for (var i = 0; i < Overflow.Count; i++)
                {
                    if (Overflow[i].Kind == kind) return true;
                }
                return false;
            }
            return HasInline && Kind0 == kind;
        }

        public readonly bool Contains(EventKind kind, RoutedEventListener target)
        {
            if (Overflow is not null)
            {
                for (var i = 0; i < Overflow.Count; i++)
                {
                    if (Overflow[i].Kind == kind && Overflow[i].Listener.Equals(target)) return true;
                }
                return false;
            }
            return HasInline && Kind0 == kind && Listener0.Equals(target);
        }

        public readonly int CountForKind(EventKind kind)
        {
            if (Overflow is not null)
            {
                var count = 0;
                for (var i = 0; i < Overflow.Count; i++)
                {
                    if (Overflow[i].Kind == kind) count++;
                }
                return count;
            }
            return HasInline && Kind0 == kind ? 1 : 0;
        }

        public readonly int CopyForKind(EventKind kind, RoutedEventListener[] destination)
        {
            var written = 0;
            if (Overflow is not null)
            {
                for (var i = 0; i < Overflow.Count; i++)
                {
                    if (Overflow[i].Kind == kind) destination[written++] = Overflow[i].Listener;
                }
            }
            else if (HasInline && Kind0 == kind)
            {
                destination[written++] = Listener0;
            }
            return written;
        }
    }

    private byte[] _generations;
    private bool[] _alive;
    private ElementTag[] _tags;
    private TreeTopology[] _topology;
    private NodeLayoutSpec[] _layoutSpecs;
    private NodeBoxModel[] _boxes;
    private NodeVisualStyle[] _visuals;
    private DirtyFlags[] _dirty;
    private ElementStateFlags[] _states;
    private NodeBoundaryFlags[] _boundaries;
    private string?[] _debugNames;
    private string?[] _textContents;
    private SmallClassAtomSet[] _classAtoms;
    private int?[] _tabIndices;
    private SmallLegacyEventSlot[] _eventHandlers;
    private SmallRoutedListenerSlot[] _routedListeners;
    private Dictionary<int, NodeId>? _pointerCaptures;
    private Dictionary<int, NodeId>? _hoveredNodes;
    private NodeId _focusedInputNode = NodeId.None;
    private int _listenerMutationVersion;
    private int _hoverTransitionVersion;
    private uint _layoutDirtyVersion;
    private uint _destroyedNodesVersion;
    private List<WowComponent>? _mountedComponents;

    /// <summary>
    /// Monotonically increasing counter incremented whenever <see cref="MarkDirty"/> marks a node with <see cref="DirtyFlags.Layout"/>.
    /// </summary>
    public uint LayoutDirtyVersion => _layoutDirtyVersion;

    /// <summary>
    /// Monotonically increasing counter incremented whenever a live node is destroyed via <see cref="DestroySubtree"/>,
    /// allowing consumers to detect 1:1 equal-count node replacements where <see cref="ActiveCount"/> stays unchanged.
    /// </summary>
    public uint DestroyedNodesVersion => _destroyedNodesVersion;

    /// <summary>
    /// Lightweight hook notified whenever a live node is destroyed via <see cref="DestroySubtree"/>,
    /// allowing Arena-bound services (such as <see cref="FocusManager"/> and <c>StyleResolver</c>) to release per-node state immediately.
    /// </summary>
    public event Action<NodeId>? NodeDestroyed;

    /// <summary>
    /// Raised immediately after a <see cref="WowComponent"/> attaches its <see cref="WowComponent.RootNode"/>
    /// to this arena (before <see cref="WowComponent.OnMounted"/> runs), allowing ambient services such as
    /// theme propagation to initialize both static and dynamically mounted child components automatically.
    /// </summary>
    public event Action<NodeArena, WowComponent>? ComponentMounted;

    /// <summary>
    /// Raised when a <see cref="WowComponent"/> unmounts from this arena.
    /// </summary>
    public event Action<NodeArena, WowComponent>? ComponentUnmounting;

    /// <summary>Live <see cref="WowComponent"/> instances currently mounted in this arena.</summary>
    public IReadOnlyList<WowComponent> MountedComponents
        => _mountedComponents is not null ? _mountedComponents : Array.Empty<WowComponent>();

    private readonly Stack<int> _freeSlots = new();
    private int _nextSlot = 1; // slot 0 reserved for NodeId.None

    public NodeArena(int initialCapacity = 256)
    {
        var cap = Math.Max(16, initialCapacity);
        _generations = new byte[cap];
        _alive = new bool[cap];
        _tags = new ElementTag[cap];
        _topology = new TreeTopology[cap];
        _layoutSpecs = new NodeLayoutSpec[cap];
        _boxes = new NodeBoxModel[cap];
        _visuals = new NodeVisualStyle[cap];
        _dirty = new DirtyFlags[cap];
        _states = new ElementStateFlags[cap];
        _boundaries = new NodeBoundaryFlags[cap];
        _debugNames = new string?[cap];
        _textContents = new string?[cap];
        _classAtoms = new SmallClassAtomSet[cap];
        _tabIndices = new int?[cap];
        _eventHandlers = new SmallLegacyEventSlot[cap];
        _routedListeners = new SmallRoutedListenerSlot[cap];
    }

    public int ActiveCount { get; private set; }
    public int Capacity => _alive.Length;
    public int FreeSlotCount => _freeSlots.Count;

    public NodeId CreateNode(ElementTag tag, string? debugName = null)
    {
        int slot;
        if (_freeSlots.Count > 0)
        {
            slot = _freeSlots.Pop();
        }
        else
        {
            slot = _nextSlot++;
            if (slot >= _alive.Length)
            {
                Grow();
            }
        }

        var gen = (byte)(_generations[slot] + 1);
        if (gen == 0) gen = 1;
        _generations[slot] = gen;
        _alive[slot] = true;
        _tags[slot] = tag;
        _topology[slot] = default;
        _layoutSpecs[slot] = new NodeLayoutSpec { FlexShrink = 1f };
        _boxes[slot] = default;
        _visuals[slot] = NodeVisualStyle.Default;
        _dirty[slot] = DirtyFlags.All;
        _states[slot] = ElementStateFlags.None;
        _boundaries[slot] = NodeBoundaryFlags.None;
        _debugNames[slot] = debugName;
        _textContents[slot] = null;
        _classAtoms[slot] = default;
        _tabIndices[slot] = null;
        _eventHandlers[slot] = default;
        _routedListeners[slot] = default;
        ActiveCount++;

        return new NodeId(slot, gen);
    }

    public bool IsAlive(NodeId id)
        => !id.IsNone && id.Index < _alive.Length && _alive[id.Index] && _generations[id.Index] == id.Generation;

    public void AppendChild(NodeId parent, NodeId child)
    {
        EnsureAlive(parent);
        EnsureAlive(child);
        if (child == parent)
        {
            throw new InvalidOperationException($"Cannot append node {child} as a child of itself.");
        }

        ref var cTop = ref _topology[child.Index];
        if (!cTop.Parent.IsNone)
        {
            throw new InvalidOperationException($"Node {child} is already attached to parent {cTop.Parent}. Use MoveBefore to reorder within a parent.");
        }

        if (IsAncestorOrSelf(child, parent))
        {
            throw new InvalidOperationException($"Cannot append ancestor node {child} under descendant {parent} (would create a cycle).");
        }

        ref var pTop = ref _topology[parent.Index];
        cTop.Parent = parent;
        cTop.PrevSibling = pTop.LastChild;
        cTop.NextSibling = NodeId.None;

        if (pTop.LastChild.IsNone)
        {
            pTop.FirstChild = child;
        }
        else
        {
            _topology[pTop.LastChild.Index].NextSibling = child;
        }

        pTop.LastChild = child;
        pTop.ChildCount++;
        MarkDirty(parent, DirtyFlags.Layout | DirtyFlags.Paint);
    }

    /// <summary>
    /// Inserts a detached <paramref name="child"/> under <paramref name="parent"/> immediately before
    /// <paramref name="beforeChild"/> (or at the end when <paramref name="beforeChild"/> is <see cref="NodeId.None"/>).
    /// </summary>
    public void InsertBefore(NodeId parent, NodeId child, NodeId beforeChild)
    {
        if (beforeChild.IsNone)
        {
            AppendChild(parent, child);
            return;
        }

        EnsureAlive(parent);
        EnsureAlive(child);
        EnsureAlive(beforeChild);

        if (child == parent)
        {
            throw new InvalidOperationException($"Cannot insert node {child} as a child of itself.");
        }
        if (child == beforeChild)
        {
            throw new InvalidOperationException($"Cannot insert node {child} before itself.");
        }

        ref var bTop = ref _topology[beforeChild.Index];
        if (bTop.Parent != parent)
        {
            throw new InvalidOperationException($"Reference node {beforeChild} is not a direct child of {parent}.");
        }

        ref var cTop = ref _topology[child.Index];
        if (!cTop.Parent.IsNone)
        {
            throw new InvalidOperationException($"Node {child} is already attached to parent {cTop.Parent}. Use MoveBefore to reorder within a parent.");
        }

        if (IsAncestorOrSelf(child, parent))
        {
            throw new InvalidOperationException($"Cannot insert ancestor node {child} under descendant {parent} (would create a cycle).");
        }

        ref var pTop = ref _topology[parent.Index];
        var prev = bTop.PrevSibling;

        cTop.Parent = parent;
        cTop.PrevSibling = prev;
        cTop.NextSibling = beforeChild;
        bTop.PrevSibling = child;

        if (prev.IsNone)
        {
            pTop.FirstChild = child;
        }
        else
        {
            _topology[prev.Index].NextSibling = child;
        }

        pTop.ChildCount++;
        MarkDirty(parent, DirtyFlags.Layout | DirtyFlags.Paint);
    }

    /// <summary>
    /// Detaches <paramref name="child"/> from its current parent without destroying the subtree.
    /// Returns true if <paramref name="child"/> was attached to a parent.
    /// </summary>
    public bool DetachFromParent(NodeId child)
    {
        EnsureAlive(child);
        ref var cTop = ref _topology[child.Index];
        var parent = cTop.Parent;
        if (parent.IsNone)
        {
            return false;
        }

        if (IsAlive(parent))
        {
            ref var pTop = ref _topology[parent.Index];
            if (!cTop.PrevSibling.IsNone)
                _topology[cTop.PrevSibling.Index].NextSibling = cTop.NextSibling;
            else
                pTop.FirstChild = cTop.NextSibling;

            if (!cTop.NextSibling.IsNone)
                _topology[cTop.NextSibling.Index].PrevSibling = cTop.PrevSibling;
            else
                pTop.LastChild = cTop.PrevSibling;

            pTop.ChildCount = Math.Max(0, pTop.ChildCount - 1);
            MarkDirty(parent, DirtyFlags.Layout | DirtyFlags.Paint);
        }

        cTop.Parent = NodeId.None;
        cTop.PrevSibling = NodeId.None;
        cTop.NextSibling = NodeId.None;
        return true;
    }

    /// <summary>
    /// Moves an existing direct child <paramref name="node"/> of <paramref name="parent"/> immediately before
    /// <paramref name="beforeChild"/> (or to the end when <paramref name="beforeChild"/> is <see cref="NodeId.None"/>)
    /// in O(1) time without destroying or recreating <paramref name="node"/> or its subtree.
    /// </summary>
    public void MoveBefore(NodeId parent, NodeId node, NodeId beforeChild)
    {
        EnsureAlive(parent);
        EnsureAlive(node);

        ref var nTop = ref _topology[node.Index];
        if (nTop.Parent != parent)
        {
            throw new InvalidOperationException($"Node {node} is not a direct child of {parent}.");
        }

        if (!beforeChild.IsNone)
        {
            EnsureAlive(beforeChild);
            if (_topology[beforeChild.Index].Parent != parent)
            {
                throw new InvalidOperationException($"Reference node {beforeChild} is not a direct child of {parent}.");
            }
        }

        // No-op when already positioned immediately before beforeChild (or already at tail when beforeChild is None).
        if (node == beforeChild || nTop.NextSibling == beforeChild)
        {
            return;
        }

        ref var pTop = ref _topology[parent.Index];

        // Unlink node from its current sibling neighbors without modifying ChildCount or its descendant subtree.
        var oldPrev = nTop.PrevSibling;
        var oldNext = nTop.NextSibling;
        if (!oldPrev.IsNone)
        {
            _topology[oldPrev.Index].NextSibling = oldNext;
        }
        else
        {
            pTop.FirstChild = oldNext;
        }

        if (!oldNext.IsNone)
        {
            _topology[oldNext.Index].PrevSibling = oldPrev;
        }
        else
        {
            pTop.LastChild = oldPrev;
        }

        // Re-link node before beforeChild (or at tail when beforeChild is NodeId.None).
        if (beforeChild.IsNone)
        {
            var last = pTop.LastChild;
            nTop.PrevSibling = last;
            nTop.NextSibling = NodeId.None;
            if (last.IsNone)
            {
                pTop.FirstChild = node;
            }
            else
            {
                _topology[last.Index].NextSibling = node;
            }
            pTop.LastChild = node;
        }
        else
        {
            ref var bTop = ref _topology[beforeChild.Index];
            var prev = bTop.PrevSibling;
            nTop.PrevSibling = prev;
            nTop.NextSibling = beforeChild;
            bTop.PrevSibling = node;
            if (prev.IsNone)
            {
                pTop.FirstChild = node;
            }
            else
            {
                _topology[prev.Index].NextSibling = node;
            }
        }

        MarkDirty(parent, DirtyFlags.Layout | DirtyFlags.Paint);
    }

    public void DestroySubtree(NodeId root) => DestroySubtreeCore(root, notifyParent: true);

    private void DestroySubtreeCore(NodeId root, bool notifyParent)
    {
        if (!IsAlive(root)) return;
        var child = _topology[root.Index].FirstChild;
        while (!child.IsNone)
        {
            var next = _topology[child.Index].NextSibling;
            DestroySubtreeCore(child, notifyParent: false);
            child = next;
        }

        var parent = _topology[root.Index].Parent;
        if (!parent.IsNone && IsAlive(parent))
        {
            DetachFromParent(parent, root);
            if (notifyParent)
            {
                MarkDirty(parent, DirtyFlags.Layout | DirtyFlags.Paint);
            }
        }

        CleanupPointerTrackingOnDestroy(root, parent);
        if (_focusedInputNode == root)
        {
            _focusedInputNode = NodeId.None;
        }

        _alive[root.Index] = false;
        _debugNames[root.Index] = null;
        _textContents[root.Index] = null;
        _classAtoms[root.Index] = default;
        _tabIndices[root.Index] = null;
        _eventHandlers[root.Index] = default;
        _routedListeners[root.Index] = default;
        _freeSlots.Push(root.Index);
        ActiveCount--;
        _destroyedNodesVersion++;
        NodeDestroyed?.Invoke(root);
    }

    private bool IsAncestorOrSelf(NodeId potentialAncestor, NodeId node)
    {
        var current = node;
        var maxSteps = _alive.Length;
        while (!current.IsNone && IsAlive(current) && maxSteps-- > 0)
        {
            if (current == potentialAncestor)
            {
                return true;
            }
            current = _topology[current.Index].Parent;
        }
        return false;
    }

    public ElementTag GetTag(NodeId id) { EnsureAlive(id); return _tags[id.Index]; }
    public ref TreeTopology GetTopology(NodeId id) { EnsureAlive(id); return ref _topology[id.Index]; }
    public ref NodeLayoutSpec GetLayoutSpec(NodeId id) { EnsureAlive(id); return ref _layoutSpecs[id.Index]; }
    public ref NodeBoxModel GetBoxModel(NodeId id) { EnsureAlive(id); return ref _boxes[id.Index]; }
    public ref NodeVisualStyle GetVisualStyle(NodeId id) { EnsureAlive(id); return ref _visuals[id.Index]; }
    public DirtyFlags GetDirty(NodeId id) { EnsureAlive(id); return _dirty[id.Index]; }
    public ElementStateFlags GetState(NodeId id) { EnsureAlive(id); return _states[id.Index]; }
    public NodeBoundaryFlags GetBoundaries(NodeId id) { EnsureAlive(id); return _boundaries[id.Index]; }
    public string? GetDebugName(NodeId id) { EnsureAlive(id); return _debugNames[id.Index] ?? GetDefaultTagName(_tags[id.Index]); }

    /// <summary>Updates the diagnostic debug name displayed for <paramref name="id"/> in DevTools and accessibility fallbacks.</summary>
    public void SetDebugName(NodeId id, string? debugName)
    {
        EnsureAlive(id);
        _debugNames[id.Index] = string.IsNullOrWhiteSpace(debugName) ? null : debugName.Trim();
    }

    private static string GetDefaultTagName(ElementTag tag) => tag switch
    {
        ElementTag.Root => nameof(ElementTag.Root),
        ElementTag.Div => nameof(ElementTag.Div),
        ElementTag.Span => nameof(ElementTag.Span),
        ElementTag.Text => nameof(ElementTag.Text),
        ElementTag.Button => nameof(ElementTag.Button),
        ElementTag.Input => nameof(ElementTag.Input),
        ElementTag.Image => nameof(ElementTag.Image),
        ElementTag.ScrollView => nameof(ElementTag.ScrollView),
        ElementTag.VirtualList => nameof(ElementTag.VirtualList),
        ElementTag.Portal => nameof(ElementTag.Portal),
        ElementTag.Overlay => nameof(ElementTag.Overlay),
        ElementTag.Path => nameof(ElementTag.Path),
        ElementTag.Custom => nameof(ElementTag.Custom),
        _ => tag.ToString()
    };

    public string? GetText(NodeId id) { EnsureAlive(id); return _textContents[id.Index]; }

    /// <summary>Gets the explicit HTML-style <c>tabindex</c> assigned to <paramref name="id"/>, or <see langword="null"/> if unset.</summary>
    public int? GetTabIndex(NodeId id) { EnsureAlive(id); return _tabIndices[id.Index]; }

    /// <summary>
    /// Sets the HTML-style <c>tabindex</c> for <paramref name="id"/>:
    /// positive values participate first in ascending order, <c>0</c> participates in document order,
    /// negative values (e.g. <c>-1</c>) allow programmatic/pointer focus but exclude sequential Tab traversal,
    /// and <see langword="null"/> restores tag defaults.
    /// </summary>
    public void SetTabIndex(NodeId id, int? tabIndex)
    {
        EnsureAlive(id);
        _tabIndices[id.Index] = tabIndex;
    }

    /// <summary>Returns true if <paramref name="id"/> is alive, not disabled, and can receive focus.</summary>
    public bool IsFocusable(NodeId id)
    {
        if (!IsAlive(id)) return false;
        if ((_states[id.Index] & ElementStateFlags.Disabled) != 0) return false;
        if (_tabIndices[id.Index].HasValue) return true;
        return IsNaturallyFocusable(_tags[id.Index]);
    }

    /// <summary>Returns true if <paramref name="id"/> participates in sequential Tab / Shift+Tab focus navigation.</summary>
    public bool IsTabbable(NodeId id)
    {
        if (!IsFocusable(id)) return false;
        return _tabIndices[id.Index] is not int explicitIndex || explicitIndex >= 0;
    }

    private static bool IsNaturallyFocusable(ElementTag tag) => tag is ElementTag.Button or ElementTag.Input;

    public void SetBoundaries(NodeId id, NodeBoundaryFlags flags)
    {
        EnsureAlive(id);
        _boundaries[id.Index] = flags;
    }

    /// <summary>Enables or disables pointer-initiated drag-and-drop on <paramref name="id"/>.</summary>
    public void SetDraggable(NodeId id, bool draggable)
    {
        EnsureAlive(id);
        if (draggable)
        {
            _boundaries[id.Index] |= NodeBoundaryFlags.Draggable;
        }
        else
        {
            _boundaries[id.Index] &= ~NodeBoundaryFlags.Draggable;
        }
    }

    /// <summary>Returns <see langword="true"/> when <paramref name="id"/> is explicitly marked draggable.</summary>
    public bool IsDraggable(NodeId id)
    {
        EnsureAlive(id);
        return (_boundaries[id.Index] & NodeBoundaryFlags.Draggable) != 0;
    }

    public void SetText(NodeId id, string? text)
    {
        EnsureAlive(id);
        if (string.Equals(_textContents[id.Index], text, StringComparison.Ordinal)) return;
        _textContents[id.Index] = text;
        MarkDirty(id, DirtyFlags.Layout | DirtyFlags.Paint);
    }

    public void ToggleClass(NodeId id, ushort classAtom, bool enabled)
    {
        EnsureAlive(id);
        var changed = enabled ? _classAtoms[id.Index].Add(classAtom) : _classAtoms[id.Index].Remove(classAtom);
        if (changed)
        {
            MarkDirty(id, DirtyFlags.Style | DirtyFlags.Paint);
        }
    }

    /// <summary>Zero-allocation membership test for <paramref name="classAtom"/> on <paramref name="id"/>.</summary>
    public bool HasClassAtom(NodeId id, ushort classAtom)
    {
        EnsureAlive(id);
        return _classAtoms[id.Index].Contains(classAtom);
    }

    /// <summary>O(1) zero-allocation 64-bit class Bloom bitmask for <paramref name="id"/>.</summary>
    public ulong ComputeClassBitmask(NodeId id)
    {
        EnsureAlive(id);
        return _classAtoms[id.Index].ClassMask;
    }

    /// <summary>O(1) zero-allocation class count for <paramref name="id"/>.</summary>
    public int GetClassAtomCount(NodeId id)
    {
        EnsureAlive(id);
        return _classAtoms[id.Index].Count;
    }

    /// <summary>O(1) zero-allocation packed class metadata snapshot for style matching and invalidation.</summary>
    public ulong GetPackedClassInfo(NodeId id, out ulong packedClasses, out bool classesExact, out int classCount)
    {
        EnsureAlive(id);
        ref readonly var slot = ref _classAtoms[id.Index];
        if (slot.Overflow is null)
        {
            packedClasses = slot.PackedAtoms;
            classesExact = true;
            classCount = slot.InlineCount;
            return slot.ClassMask;
        }
        packedClasses = 0UL;
        classesExact = false;
        classCount = slot.Overflow.Count;
        return slot.ClassMask;
    }

    /// <summary>Zero-allocation commutative 64-bit class set fingerprint for overflow (&gt;4 classes) invalidation checks.</summary>
    public ulong ComputeClassFingerprint(NodeId id)
    {
        EnsureAlive(id);
        return _classAtoms[id.Index].ComputeFingerprint();
    }

    public IReadOnlyCollection<ushort> GetClassAtoms(NodeId id)
    {
        EnsureAlive(id);
        return _classAtoms[id.Index].ToReadOnlyCollection();
    }

    public NodeId FocusedInputNode
    {
        get
        {
            if (_focusedInputNode.IsNone) return NodeId.None;
            if (!IsAlive(_focusedInputNode)
                || _tags[_focusedInputNode.Index] != ElementTag.Input
                || (_states[_focusedInputNode.Index] & (ElementStateFlags.Focus | ElementStateFlags.Disabled)) != ElementStateFlags.Focus)
            {
                _focusedInputNode = NodeId.None;
                return NodeId.None;
            }
            return _focusedInputNode;
        }
    }

    public void SetStateFlag(NodeId id, ElementStateFlags flag, bool enabled)
    {
        EnsureAlive(id);
        var oldState = _states[id.Index];
        var nextState = enabled ? (oldState | flag) : (oldState & ~flag);
        if (oldState != nextState)
        {
            _states[id.Index] = nextState;
            if (_tags[id.Index] == ElementTag.Input)
            {
                if ((nextState & (ElementStateFlags.Focus | ElementStateFlags.Disabled)) == ElementStateFlags.Focus)
                {
                    _focusedInputNode = id;
                }
                else if (_focusedInputNode == id)
                {
                    _focusedInputNode = NodeId.None;
                }
            }
            MarkDirty(id, DirtyFlags.Style | DirtyFlags.Paint);
        }
    }

    public void BindEvent(NodeId id, EventKind kind, Action handler)
    {
        ArgumentNullException.ThrowIfNull(handler);
        EnsureAlive(id);
        _eventHandlers[id.Index].Set(kind, handler);
    }

    /// <summary>
    /// Registers a 3-phase event listener on <paramref name="id"/> for <paramref name="kind"/>.
    /// Set <paramref name="useCapture"/> to <see langword="true"/> to listen during the Capture phase
    /// (top-down from root to parent), or <see langword="false"/> for the Bubble phase (bottom-up).
    /// Both capture and bubble listeners on the target node execute in registration order during the Target phase.
    /// </summary>
    public void AddEventListener(NodeId id, EventKind kind, Action<RoutedEvent> handler, bool useCapture = false)
    {
        ArgumentNullException.ThrowIfNull(handler);
        EnsureAlive(id);
        _routedListeners[id.Index].Add(kind, new RoutedEventListener(handler, useCapture));
        _listenerMutationVersion++;
    }

    /// <summary>
    /// Unregisters a previously added 3-phase event listener matching <paramref name="kind"/>,
    /// <paramref name="handler"/>, and <paramref name="useCapture"/>.
    /// </summary>
    public bool RemoveEventListener(NodeId id, EventKind kind, Action<RoutedEvent> handler, bool useCapture = false)
    {
        ArgumentNullException.ThrowIfNull(handler);
        EnsureAlive(id);
        var removed = _routedListeners[id.Index].Remove(kind, new RoutedEventListener(handler, useCapture));
        if (removed)
        {
            _listenerMutationVersion++;
        }
        return removed;
    }

    /// <summary>Returns <see langword="true"/> if <paramref name="id"/> has at least one routed or legacy listener for <paramref name="kind"/>.</summary>
    public bool HasEventListener(NodeId id, EventKind kind)
    {
        if (!IsAlive(id)) return false;
        return _eventHandlers[id.Index].Contains(kind) || _routedListeners[id.Index].HasKind(kind);
    }

    /// <summary>
    /// Backward-compatible event dispatch helper. Preserves legacy single-handler bubble semantics for
    /// <see cref="BindEvent"/> while executing any 3-phase listeners registered via <see cref="AddEventListener"/>.
    /// </summary>
    public bool DispatchEvent(NodeId id, EventKind kind)
    {
        EnsureAlive(id);

        // Fast zero-allocation path when no routed listeners or pointer capture apply along the path.
        if (!HasRoutedListenersOnPath(id, kind) && !HasActivePointerCaptureForEvent(kind, pointerId: 0))
        {
            var current = id;
            while (!current.IsNone && IsAlive(current))
            {
                if (_eventHandlers[current.Index].TryGet(kind, out var handler) && handler is not null)
                {
                    handler();
                    return true;
                }
                if (!RoutedEvent.DefaultBubbles(kind))
                {
                    break;
                }
                current = _topology[current.Index].Parent;
            }
            return false;
        }

        var evt = new RoutedEvent(kind, id);
        return DispatchEventCore(evt, stopAtFirstLegacyHandler: true);
    }

    /// <summary>
    /// Dispatches a <see cref="RoutedEvent"/> through the full 3-phase pipeline:
    /// Capture (root -&gt; parent) -&gt; Target -&gt; Bubble (parent -&gt; root when <see cref="RoutedEvent.Bubbles"/> is true).
    /// Pointer events are automatically retargeted to the active pointer-capture owner for <see cref="RoutedEvent.PointerId"/>.
    /// </summary>
    public bool DispatchEvent(RoutedEvent routedEvent)
    {
        ArgumentNullException.ThrowIfNull(routedEvent);
        return DispatchEventCore(routedEvent, stopAtFirstLegacyHandler: false);
    }

    /// <summary>
    /// Assigns pointer capture for <paramref name="pointerId"/> to <paramref name="id"/>, retargeting subsequent
    /// pointer events to <paramref name="id"/> until released or destroyed. Dispatches <see cref="EventKind.LostPointerCapture"/>
    /// on any previous owner and <see cref="EventKind.GotPointerCapture"/> on <paramref name="id"/>.
    /// </summary>
    public void SetPointerCapture(NodeId id, int pointerId = 0)
    {
        EnsureAlive(id);
        _pointerCaptures ??= [];

        if (_pointerCaptures.TryGetValue(pointerId, out var previous))
        {
            if (previous == id)
            {
                return;
            }

            _pointerCaptures[pointerId] = id;
            if (IsAlive(previous))
            {
                var lost = new RoutedEvent(EventKind.LostPointerCapture, previous, bubbles: true, cancelable: false)
                {
                    PointerId = pointerId,
                    RelatedTarget = id
                };
                _ = DispatchEventCore(lost, stopAtFirstLegacyHandler: false, allowCaptureRedirect: false);
            }
        }
        else
        {
            _pointerCaptures[pointerId] = id;
        }

        if (HasPointerCapture(id, pointerId))
        {
            var got = new RoutedEvent(EventKind.GotPointerCapture, id, bubbles: true, cancelable: false)
            {
                PointerId = pointerId
            };
            _ = DispatchEventCore(got, stopAtFirstLegacyHandler: false, allowCaptureRedirect: false);
        }
    }

    /// <summary>
    /// Releases pointer capture for <paramref name="pointerId"/> if currently held by <paramref name="id"/>,
    /// dispatching <see cref="EventKind.LostPointerCapture"/> on <paramref name="id"/>.
    /// </summary>
    public bool ReleasePointerCapture(NodeId id, int pointerId = 0)
    {
        EnsureAlive(id);
        if (_pointerCaptures is null || !_pointerCaptures.TryGetValue(pointerId, out var current) || current != id)
        {
            return false;
        }

        _pointerCaptures.Remove(pointerId);
        var lost = new RoutedEvent(EventKind.LostPointerCapture, id, bubbles: true, cancelable: false)
        {
            PointerId = pointerId
        };
        _ = DispatchEventCore(lost, stopAtFirstLegacyHandler: false, allowCaptureRedirect: false);
        return true;
    }

    /// <summary>Returns true if <paramref name="id"/> is alive and currently holds pointer capture for <paramref name="pointerId"/>.</summary>
    public bool HasPointerCapture(NodeId id, int pointerId = 0)
        => IsAlive(id) && _pointerCaptures is not null && _pointerCaptures.TryGetValue(pointerId, out var current) && current == id;

    /// <summary>Returns the alive node currently holding pointer capture for <paramref name="pointerId"/>, or <see cref="NodeId.None"/>.</summary>
    public NodeId GetPointerCapture(int pointerId = 0)
    {
        if (_pointerCaptures is not null && _pointerCaptures.TryGetValue(pointerId, out var captured))
        {
            if (IsAlive(captured))
            {
                return captured;
            }
            _pointerCaptures.Remove(pointerId);
        }
        return NodeId.None;
    }

    /// <summary>Resolves the effective pointer target, preferring an active pointer-capture owner over <paramref name="hitNode"/>.</summary>
    public NodeId ResolvePointerTarget(NodeId hitNode, int pointerId = 0)
    {
        var captured = GetPointerCapture(pointerId);
        if (!captured.IsNone)
        {
            return captured;
        }
        return IsAlive(hitNode) ? hitNode : NodeId.None;
    }

    /// <summary>Returns the currently hovered node for <paramref name="pointerId"/>, or <see cref="NodeId.None"/>.</summary>
    public NodeId GetHoveredNode(int pointerId = 0)
    {
        if (_hoveredNodes is not null && _hoveredNodes.TryGetValue(pointerId, out var hovered))
        {
            if (IsAlive(hovered))
            {
                return hovered;
            }
            _hoveredNodes.Remove(pointerId);
        }
        return NodeId.None;
    }

    /// <summary>
    /// Updates pointer hover state from the previous hovered node to <paramref name="hitNode"/> (respecting active pointer capture),
    /// updating <see cref="ElementStateFlags.Hover"/> and dispatching non-bubbling <see cref="EventKind.PointerLeave"/> (innermost-first)
    /// followed by non-bubbling <see cref="EventKind.PointerEnter"/> (outermost-first) across the LCA boundary.
    /// </summary>
    public void UpdatePointerHover(
        NodeId hitNode,
        float pointerX = 0f,
        float pointerY = 0f,
        int pointerId = 0,
        bool updateHoverStateFlag = true)
    {
        var next = ResolvePointerTarget(hitNode, pointerId);
        var prev = GetHoveredNode(pointerId);
        if (prev == next)
        {
            return;
        }

        Span<NodeId> prevStack = stackalloc NodeId[64];
        Span<NodeId> nextStack = stackalloc NodeId[64];
        NodeId[]? prevRented = null;
        NodeId[]? nextRented = null;
        try
        {
            var prevLen = CollectAncestorChain(prev, prevStack, out prevRented);
            var nextLen = CollectAncestorChain(next, nextStack, out nextRented);
            var prevSpan = prevRented is not null ? prevRented.AsSpan(0, prevLen) : prevStack[..prevLen];
            var nextSpan = nextRented is not null ? nextRented.AsSpan(0, nextLen) : nextStack[..nextLen];

            var pIdx = prevLen - 1;
            var nIdx = nextLen - 1;
            while (pIdx >= 0 && nIdx >= 0 && prevSpan[pIdx] == nextSpan[nIdx])
            {
                pIdx--;
                nIdx--;
            }

            var transitionVersion = ++_hoverTransitionVersion;
            var lca = (pIdx + 1 < prevLen) ? prevSpan[pIdx + 1] : NodeId.None;

            // Update pointer tracking to LCA before dispatching PointerLeave so any re-entrant
            // UpdatePointerHover call cannot see the not-yet-entered 'next' node or emit phantom leaves.
            if (lca.IsNone)
            {
                _hoveredNodes?.Remove(pointerId);
            }
            else
            {
                _hoveredNodes ??= [];
                _hoveredNodes[pointerId] = lca;
            }

            // Leave innermost -> outermost below LCA (non-bubbling).
            for (var i = 0; i <= pIdx; i++)
            {
                var leaving = prevSpan[i];
                if (!IsAlive(leaving)) continue;
                if (updateHoverStateFlag && !IsNodeHoveredByOtherPointer(leaving, pointerId))
                {
                    SetStateFlag(leaving, ElementStateFlags.Hover, false);
                }

                var leaveEvt = new RoutedEvent(EventKind.PointerLeave, leaving, bubbles: false, cancelable: false)
                {
                    RelatedTarget = next,
                    PointerId = pointerId,
                    PointerX = pointerX,
                    PointerY = pointerY
                };
                _ = DispatchEventCore(leaveEvt, stopAtFirstLegacyHandler: false, allowCaptureRedirect: false);

                if (_hoverTransitionVersion != transitionVersion)
                {
                    return;
                }
            }

            // Re-resolve the deepest still-alive target along nextSpan in case a PointerLeave handler destroyed 'next'.
            var effectiveNext = NodeId.None;
            for (var i = 0; i < nextLen; i++)
            {
                if (IsAlive(nextSpan[i]))
                {
                    effectiveNext = nextSpan[i];
                    break;
                }
            }

            if (effectiveNext.IsNone)
            {
                _hoveredNodes?.Remove(pointerId);
            }
            else
            {
                _hoveredNodes ??= [];
                _hoveredNodes[pointerId] = effectiveNext;
            }

            // Enter outermost below LCA -> innermost (non-bubbling).
            for (var i = nIdx; i >= 0; i--)
            {
                var entering = nextSpan[i];
                if (!IsAlive(entering)) continue;
                if (updateHoverStateFlag)
                {
                    SetStateFlag(entering, ElementStateFlags.Hover, true);
                }

                var enterEvt = new RoutedEvent(EventKind.PointerEnter, entering, bubbles: false, cancelable: false)
                {
                    RelatedTarget = prev,
                    PointerId = pointerId,
                    PointerX = pointerX,
                    PointerY = pointerY
                };
                _ = DispatchEventCore(enterEvt, stopAtFirstLegacyHandler: false, allowCaptureRedirect: false);

                if (_hoverTransitionVersion != transitionVersion)
                {
                    return;
                }
            }
        }
        finally
        {
            if (prevRented is not null) ArrayPool<NodeId>.Shared.Return(prevRented);
            if (nextRented is not null) ArrayPool<NodeId>.Shared.Return(nextRented);
        }
    }

    public void MarkDirty(NodeId id, DirtyFlags flags)
    {
        EnsureAlive(id);
        if ((flags & DirtyFlags.Layout) != 0)
        {
            _layoutDirtyVersion++;
        }
        _dirty[id.Index] |= flags;

        // Propagate SubtreeDirty upward, stopping Layout propagation at RelayoutBoundary
        var current = _topology[id.Index].Parent;
        var propagateLayout = (flags & DirtyFlags.Layout) != 0 && (_boundaries[id.Index] & NodeBoundaryFlags.RelayoutBoundary) == 0;
        while (!current.IsNone && IsAlive(current))
        {
            _dirty[current.Index] |= DirtyFlags.SubtreeDirty;
            if (propagateLayout)
            {
                _dirty[current.Index] |= DirtyFlags.Layout;
                if ((_boundaries[current.Index] & NodeBoundaryFlags.RelayoutBoundary) != 0)
                {
                    propagateLayout = false;
                }
            }
            current = _topology[current.Index].Parent;
        }
    }

    public void ClearDirty(NodeId id, DirtyFlags flags)
    {
        if (IsAlive(id))
        {
            _dirty[id.Index] &= ~flags;
        }
    }

    public NodeId HitTest(NodeId root, float x, float y)
    {
        if (!IsAlive(root)) return NodeId.None;
        if ((_boundaries[root.Index] & NodeBoundaryFlags.IgnoreHitTest) != 0) return NodeId.None;
        var localX = x - _visuals[root.Index].TranslateX;
        var localY = y - _visuals[root.Index].TranslateY;
        if (!_boxes[root.Index].BorderBox.Contains(localX, localY)) return NodeId.None;

        // Reverse order (topmost painted sibling first)
        var child = _topology[root.Index].LastChild;
        while (!child.IsNone)
        {
            var hit = HitTest(child, localX, localY);
            if (!hit.IsNone) return hit;
            child = _topology[child.Index].PrevSibling;
        }
        return root;
    }

    private void DetachFromParent(NodeId parent, NodeId child)
    {
        ref var pTop = ref _topology[parent.Index];
        ref var cTop = ref _topology[child.Index];
        if (!cTop.PrevSibling.IsNone) _topology[cTop.PrevSibling.Index].NextSibling = cTop.NextSibling;
        else pTop.FirstChild = cTop.NextSibling;

        if (!cTop.NextSibling.IsNone) _topology[cTop.NextSibling.Index].PrevSibling = cTop.PrevSibling;
        else pTop.LastChild = cTop.PrevSibling;

        pTop.ChildCount = Math.Max(0, pTop.ChildCount - 1);
    }

    private void EnsureAlive(NodeId id)
    {
        if (!IsAlive(id))
            throw new InvalidOperationException($"Node {id} is not alive in NodeArena.");
    }

    private void Grow()
    {
        var newCap = _alive.Length * 2;
        Array.Resize(ref _generations, newCap);
        Array.Resize(ref _alive, newCap);
        Array.Resize(ref _tags, newCap);
        Array.Resize(ref _topology, newCap);
        Array.Resize(ref _layoutSpecs, newCap);
        Array.Resize(ref _boxes, newCap);
        Array.Resize(ref _visuals, newCap);
        Array.Resize(ref _dirty, newCap);
        Array.Resize(ref _states, newCap);
        Array.Resize(ref _boundaries, newCap);
        Array.Resize(ref _debugNames, newCap);
        Array.Resize(ref _textContents, newCap);
        Array.Resize(ref _classAtoms, newCap);
        Array.Resize(ref _tabIndices, newCap);
        Array.Resize(ref _eventHandlers, newCap);
        Array.Resize(ref _routedListeners, newCap);
    }

    private bool HasRoutedListenersOnPath(NodeId id, EventKind kind)
    {
        var current = id;
        while (!current.IsNone && IsAlive(current))
        {
            if (_routedListeners[current.Index].HasKind(kind))
            {
                return true;
            }
            current = _topology[current.Index].Parent;
        }
        return false;
    }

    private bool HasActivePointerCaptureForEvent(EventKind kind, int pointerId)
        => RoutedEvent.IsCaptureRedirectedPointerEvent(kind) && !GetPointerCapture(pointerId).IsNone;

    private bool DispatchEventCore(RoutedEvent routedEvent, bool stopAtFirstLegacyHandler, bool allowCaptureRedirect = true)
    {
        var target = routedEvent.Target;
        if (allowCaptureRedirect && RoutedEvent.IsCaptureRedirectedPointerEvent(routedEvent.Kind))
        {
            var captured = GetPointerCapture(routedEvent.PointerId);
            if (!captured.IsNone)
            {
                target = captured;
                routedEvent.Target = captured;
            }
        }

        EnsureAlive(target);

        Span<NodeId> stackPath = stackalloc NodeId[64];
        NodeId[]? rentedPath = null;
        try
        {
            var pathLen = CollectAncestorChain(target, stackPath, out rentedPath);
            var path = rentedPath is not null ? rentedPath.AsSpan(0, pathLen) : stackPath[..pathLen];

            // Phase 1: Capture (root -> parent)
            routedEvent.Phase = EventPhase.Capture;
            for (var i = pathLen - 1; i >= 1; i--)
            {
                if (routedEvent.IsPropagationStopped) break;
                var current = path[i];
                if (!IsAlive(current)) continue;
                routedEvent.CurrentTarget = current;
                InvokeNodeListeners(current, routedEvent, phaseFilterCapture: true, includeAllPhases: false, invokeLegacy: false, stopAtFirstLegacyHandler: false);
            }

            // Phase 2: Target
            if (!routedEvent.IsPropagationStopped && IsAlive(target))
            {
                routedEvent.Phase = EventPhase.Target;
                routedEvent.CurrentTarget = target;
                InvokeNodeListeners(target, routedEvent, phaseFilterCapture: false, includeAllPhases: true, invokeLegacy: true, stopAtFirstLegacyHandler: stopAtFirstLegacyHandler);
            }

            // Phase 3: Bubble (parent -> root)
            if (routedEvent.Bubbles && !routedEvent.IsPropagationStopped)
            {
                routedEvent.Phase = EventPhase.Bubble;
                for (var i = 1; i < pathLen; i++)
                {
                    if (routedEvent.IsPropagationStopped) break;
                    var current = path[i];
                    if (!IsAlive(current)) continue;
                    routedEvent.CurrentTarget = current;
                    InvokeNodeListeners(current, routedEvent, phaseFilterCapture: false, includeAllPhases: false, invokeLegacy: true, stopAtFirstLegacyHandler: stopAtFirstLegacyHandler);
                }
            }

            return routedEvent.Handled;
        }
        finally
        {
            routedEvent.Phase = EventPhase.None;
            routedEvent.CurrentTarget = NodeId.None;
            if (rentedPath is not null)
            {
                ArrayPool<NodeId>.Shared.Return(rentedPath);
            }
        }
    }

    private void InvokeNodeListeners(
        NodeId node,
        RoutedEvent routedEvent,
        bool phaseFilterCapture,
        bool includeAllPhases,
        bool invokeLegacy,
        bool stopAtFirstLegacyHandler)
    {
        ref readonly var slot = ref _routedListeners[node.Index];
        if (slot.Overflow is null)
        {
            if (slot.HasInline && slot.Kind0 == routedEvent.Kind)
            {
                var listener = slot.Listener0;
                if (!routedEvent.IsImmediatePropagationStopped
                    && (includeAllPhases || listener.UseCapture == phaseFilterCapture))
                {
                    routedEvent.Handled = true;
                    listener.Handler(routedEvent);
                }
            }
        }
        else
        {
            var count = slot.CountForKind(routedEvent.Kind);
            if (count > 0)
            {
                var rented = ArrayPool<RoutedEventListener>.Shared.Rent(count);
                var copied = slot.CopyForKind(routedEvent.Kind, rented);
                var startVersion = _listenerMutationVersion;
                try
                {
                    for (var i = 0; i < copied; i++)
                    {
                        if (routedEvent.IsImmediatePropagationStopped) break;
                        var listener = rented[i];
                        if (!includeAllPhases && listener.UseCapture != phaseFilterCapture) continue;

                        if (_listenerMutationVersion != startVersion)
                        {
                            if (!IsAlive(node)) break;
                            if (!_routedListeners[node.Index].Contains(routedEvent.Kind, listener))
                            {
                                continue;
                            }
                        }

                        routedEvent.Handled = true;
                        listener.Handler(routedEvent);
                    }
                }
                finally
                {
                    Array.Clear(rented, 0, copied);
                    ArrayPool<RoutedEventListener>.Shared.Return(rented);
                }
            }
        }

        if (invokeLegacy
            && !routedEvent.IsImmediatePropagationStopped
            && IsAlive(node)
            && _eventHandlers[node.Index].TryGet(routedEvent.Kind, out var legacyHandler)
            && legacyHandler is not null)
        {
            routedEvent.Handled = true;
            legacyHandler();
            if (stopAtFirstLegacyHandler)
            {
                routedEvent.StopPropagation();
            }
        }
    }

    private int CollectAncestorChain(NodeId leaf, Span<NodeId> stackBuffer, out NodeId[]? rented)
    {
        rented = null;
        if (leaf.IsNone || !IsAlive(leaf))
        {
            return 0;
        }

        var count = 0;
        var current = leaf;
        var maxNodes = _alive.Length;
        while (!current.IsNone && IsAlive(current) && count < maxNodes)
        {
            if (rented is null)
            {
                if (count < stackBuffer.Length)
                {
                    stackBuffer[count++] = current;
                }
                else
                {
                    rented = ArrayPool<NodeId>.Shared.Rent(stackBuffer.Length * 2);
                    stackBuffer.CopyTo(rented);
                    rented[count++] = current;
                }
            }
            else
            {
                if (count >= rented.Length)
                {
                    var larger = ArrayPool<NodeId>.Shared.Rent(rented.Length * 2);
                    Array.Copy(rented, larger, count);
                    ArrayPool<NodeId>.Shared.Return(rented);
                    rented = larger;
                }
                rented[count++] = current;
            }

            current = _topology[current.Index].Parent;
        }

        return count;
    }

    private bool IsNodeHoveredByOtherPointer(NodeId node, int excludingPointerId)
    {
        if (_hoveredNodes is null || _hoveredNodes.Count == 0)
        {
            return false;
        }

        foreach (var kv in _hoveredNodes)
        {
            if (kv.Key == excludingPointerId)
            {
                continue;
            }

            if (IsAncestorOrSelf(node, kv.Value))
            {
                return true;
            }
        }

        return false;
    }

    internal void NotifyComponentMounted(WowComponent component)
    {
        _mountedComponents ??= [with(16)];
        _mountedComponents.Add(component);
        ComponentMounted?.Invoke(this, component);
    }

    internal void NotifyComponentUnmounting(WowComponent component)
    {
        if (_mountedComponents is not null)
        {
            for (var i = _mountedComponents.Count - 1; i >= 0; i--)
            {
                if (ReferenceEquals(_mountedComponents[i], component))
                {
                    var last = _mountedComponents.Count - 1;
                    if (i != last)
                    {
                        _mountedComponents[i] = _mountedComponents[last];
                    }
                    _mountedComponents.RemoveAt(last);
                    break;
                }
            }
        }
        ComponentUnmounting?.Invoke(this, component);
    }

    private void CleanupPointerTrackingOnDestroy(NodeId destroyed, NodeId parent)
    {
        if (_pointerCaptures is { Count: > 0 })
        {
            List<int>? toRemove = null;
            foreach (var kv in _pointerCaptures)
            {
                if (kv.Value == destroyed)
                {
                    toRemove ??= [with(2)];
                    toRemove.Add(kv.Key);
                }
            }
            if (toRemove is not null)
            {
                for (var i = 0; i < toRemove.Count; i++)
                {
                    _pointerCaptures.Remove(toRemove[i]);
                }
            }
        }

        if (_hoveredNodes is { Count: > 0 })
        {
            List<int>? toUpdate = null;
            foreach (var kv in _hoveredNodes)
            {
                if (kv.Value == destroyed)
                {
                    toUpdate ??= [with(2)];
                    toUpdate.Add(kv.Key);
                }
            }
            if (toUpdate is not null)
            {
                var replacement = !parent.IsNone && IsAlive(parent) ? parent : NodeId.None;
                for (var i = 0; i < toUpdate.Count; i++)
                {
                    if (replacement.IsNone)
                    {
                        _hoveredNodes.Remove(toUpdate[i]);
                    }
                    else
                    {
                        _hoveredNodes[toUpdate[i]] = replacement;
                    }
                }
            }
        }
    }
}
