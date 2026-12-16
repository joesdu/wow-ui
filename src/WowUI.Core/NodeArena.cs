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
    private HashSet<ushort>?[] _classAtoms;
    private Dictionary<EventKind, Action>?[] _eventHandlers;

    private readonly Stack<int> _freeSlots = new();
    private int _nextSlot = 1; // slot 0 reserved for NodeId.None
    private int _activeCount;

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
        _classAtoms = new HashSet<ushort>?[cap];
        _eventHandlers = new Dictionary<EventKind, Action>?[cap];
    }

    public int ActiveCount => _activeCount;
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
        _debugNames[slot] = debugName ?? tag.ToString();
        _textContents[slot] = null;
        _classAtoms[slot] = null;
        _eventHandlers[slot] = null;
        _activeCount++;

        return new NodeId(slot, gen);
    }

    public bool IsAlive(NodeId id)
        => !id.IsNone && id.Index < _alive.Length && _alive[id.Index] && _generations[id.Index] == id.Generation;

    public void AppendChild(NodeId parent, NodeId child)
    {
        EnsureAlive(parent);
        EnsureAlive(child);
        ref var pTop = ref _topology[parent.Index];
        ref var cTop = ref _topology[child.Index];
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

        ref var bTop = ref _topology[beforeChild.Index];
        if (bTop.Parent != parent)
        {
            throw new InvalidOperationException($"Reference node {beforeChild} is not a direct child of {parent}.");
        }

        ref var pTop = ref _topology[parent.Index];
        ref var cTop = ref _topology[child.Index];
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

    public void DestroySubtree(NodeId root)
    {
        if (!IsAlive(root)) return;
        var child = _topology[root.Index].FirstChild;
        while (!child.IsNone)
        {
            var next = _topology[child.Index].NextSibling;
            DestroySubtree(child);
            child = next;
        }

        var parent = _topology[root.Index].Parent;
        if (!parent.IsNone && IsAlive(parent))
        {
            DetachFromParent(parent, root);
        }

        _alive[root.Index] = false;
        _debugNames[root.Index] = null;
        _textContents[root.Index] = null;
        _classAtoms[root.Index] = null;
        _eventHandlers[root.Index] = null;
        _freeSlots.Push(root.Index);
        _activeCount--;
    }

    public ElementTag GetTag(NodeId id) { EnsureAlive(id); return _tags[id.Index]; }
    public ref TreeTopology GetTopology(NodeId id) { EnsureAlive(id); return ref _topology[id.Index]; }
    public ref NodeLayoutSpec GetLayoutSpec(NodeId id) { EnsureAlive(id); return ref _layoutSpecs[id.Index]; }
    public ref NodeBoxModel GetBoxModel(NodeId id) { EnsureAlive(id); return ref _boxes[id.Index]; }
    public ref NodeVisualStyle GetVisualStyle(NodeId id) { EnsureAlive(id); return ref _visuals[id.Index]; }
    public DirtyFlags GetDirty(NodeId id) { EnsureAlive(id); return _dirty[id.Index]; }
    public ElementStateFlags GetState(NodeId id) { EnsureAlive(id); return _states[id.Index]; }
    public NodeBoundaryFlags GetBoundaries(NodeId id) { EnsureAlive(id); return _boundaries[id.Index]; }
    public string? GetDebugName(NodeId id) { EnsureAlive(id); return _debugNames[id.Index]; }
    public string? GetText(NodeId id) { EnsureAlive(id); return _textContents[id.Index]; }

    public void SetBoundaries(NodeId id, NodeBoundaryFlags flags)
    {
        EnsureAlive(id);
        _boundaries[id.Index] = flags;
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
        var set = _classAtoms[id.Index] ??= new HashSet<ushort>();
        var changed = enabled ? set.Add(classAtom) : set.Remove(classAtom);
        if (changed)
        {
            MarkDirty(id, DirtyFlags.Style | DirtyFlags.Paint);
        }
    }

    public IReadOnlyCollection<ushort> GetClassAtoms(NodeId id)
    {
        EnsureAlive(id);
        return _classAtoms[id.Index] is { } set ? set : Array.Empty<ushort>();
    }

    public void SetStateFlag(NodeId id, ElementStateFlags flag, bool enabled)
    {
        EnsureAlive(id);
        var oldState = _states[id.Index];
        var nextState = enabled ? (oldState | flag) : (oldState & ~flag);
        if (oldState != nextState)
        {
            _states[id.Index] = nextState;
            MarkDirty(id, DirtyFlags.Style | DirtyFlags.Paint);
        }
    }

    public void BindEvent(NodeId id, EventKind kind, Action handler)
    {
        EnsureAlive(id);
        var map = _eventHandlers[id.Index] ??= new Dictionary<EventKind, Action>();
        map[kind] = handler;
    }

    public bool DispatchEvent(NodeId id, EventKind kind)
    {
        EnsureAlive(id);
        var current = id;
        while (!current.IsNone && IsAlive(current))
        {
            if (_eventHandlers[current.Index] is { } map && map.TryGetValue(kind, out var handler))
            {
                handler();
                return true;
            }
            current = _topology[current.Index].Parent;
        }
        return false;
    }

    public void MarkDirty(NodeId id, DirtyFlags flags)
    {
        EnsureAlive(id);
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
        if (!_boxes[root.Index].BorderBox.Contains(x, y)) return NodeId.None;

        // Reverse order (topmost painted sibling first)
        var child = _topology[root.Index].LastChild;
        while (!child.IsNone)
        {
            var hit = HitTest(child, x, y);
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
        Array.Resize(ref _eventHandlers, newCap);
    }
}
