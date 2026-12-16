using System.Runtime.CompilerServices;
using System.Text;

namespace WowUI.Core;

/// <summary>Platform-neutral accessibility role assigned to a node in the WowUI semantic tree.</summary>
public enum SemanticsRole : byte
{
    /// <summary>Non-semantic layout/wrapper container (pruned from accessibility snapshots unless overridden).</summary>
    None = 0,
    Window = 1,
    Group = 2,
    Button = 3,
    Text = 4,
    TextBox = 5,
    CheckBox = 6,
    RadioButton = 7,
    Tab = 8,
    TabItem = 9,
    List = 10,
    ListItem = 11,
    Dialog = 12
}

/// <summary>Resolved accessibility properties for a single live node in <see cref="NodeArena"/>.</summary>
public readonly record struct SemanticsNodeData(
    SemanticsRole Role,
    string Name,
    string? Value,
    string? HelpText,
    bool IsEnabled,
    bool IsFocusable,
    bool IsFocused,
    bool? IsChecked,
    bool IsHidden);

/// <summary>Explicit per-node accessibility overrides layered on top of automatic <see cref="NodeArena"/> derivation.</summary>
public readonly record struct SemanticsOverride(
    SemanticsRole? Role = null,
    string? Name = null,
    string? Value = null,
    string? HelpText = null,
    bool? IsEnabled = null,
    bool? IsFocusable = null,
    bool? IsFocused = null,
    bool? IsChecked = null,
    bool? IsHidden = null)
{
    /// <summary>True when at least one override field has been specified.</summary>
    public bool HasAnyOverride =>
        Role.HasValue
        || Name is not null
        || Value is not null
        || HelpText is not null
        || IsEnabled.HasValue
        || IsFocusable.HasValue
        || IsFocused.HasValue
        || IsChecked.HasValue
        || IsHidden.HasValue;
}

/// <summary>Flattened tree entry inside an immutable <see cref="SemanticsSnapshot"/>.</summary>
public readonly record struct SemanticsSnapshotNode(
    NodeId NodeId,
    SemanticsNodeData Data,
    LayoutRect LocalBounds,
    int ParentIndex,
    int FirstChildIndex,
    int LastChildIndex,
    int NextSiblingIndex,
    int PrevSiblingIndex,
    int ChildCount);

/// <summary>
/// Immutable, pruned snapshot of the visible semantic tree rooted at a <see cref="NodeId"/>.
/// Wrapper containers without semantic roles are pruned so assistive technologies see a clean hierarchy.
/// </summary>
public sealed class SemanticsSnapshot
{
    private readonly SemanticsSnapshotNode[] _nodes;
    private readonly Dictionary<NodeId, int> _indexByNodeId;

    internal SemanticsSnapshot(NodeId rootNodeId, SemanticsSnapshotNode[] nodes, Dictionary<NodeId, int> indexByNodeId)
    {
        RootNodeId = rootNodeId;
        _nodes = nodes;
        _indexByNodeId = indexByNodeId;
    }

    /// <summary>Empty snapshot returned when the requested root is not alive or hidden.</summary>
    public static SemanticsSnapshot Empty { get; } = new(NodeId.None, [], new Dictionary<NodeId, int>(0));

    /// <summary>Root <see cref="NodeId"/> from which this snapshot was constructed.</summary>
    public NodeId RootNodeId { get; }

    /// <summary>Pre-order list of visible semantic nodes in this snapshot.</summary>
    public IReadOnlyList<SemanticsSnapshotNode> Nodes => _nodes;

    /// <summary>Total number of visible semantic nodes in this snapshot.</summary>
    public int Count => _nodes.Length;

    /// <summary>Indexed access to a semantic node in pre-order.</summary>
    public SemanticsSnapshotNode this[int index] => _nodes[index];

    /// <summary>Looks up the pre-order index of <paramref name="nodeId"/> in O(1) time.</summary>
    public bool TryFindIndex(NodeId nodeId, out int index)
        => _indexByNodeId.TryGetValue(nodeId, out index);

    /// <summary>Attempts to retrieve the snapshot entry for <paramref name="nodeId"/>.</summary>
    public bool TryGetNode(NodeId nodeId, out SemanticsSnapshotNode node)
    {
        if (_indexByNodeId.TryGetValue(nodeId, out var index))
        {
            node = _nodes[index];
            return true;
        }

        node = default;
        return false;
    }

    /// <summary>Returns the semantic parent of <paramref name="nodeId"/>, or <see cref="NodeId.None"/> if root/missing.</summary>
    public NodeId GetParent(NodeId nodeId)
        => _indexByNodeId.TryGetValue(nodeId, out var idx) && _nodes[idx].ParentIndex >= 0
            ? _nodes[_nodes[idx].ParentIndex].NodeId
            : NodeId.None;

    /// <summary>Returns the first semantic child of <paramref name="nodeId"/>, or <see cref="NodeId.None"/>.</summary>
    public NodeId GetFirstChild(NodeId nodeId)
        => _indexByNodeId.TryGetValue(nodeId, out var idx) && _nodes[idx].FirstChildIndex >= 0
            ? _nodes[_nodes[idx].FirstChildIndex].NodeId
            : NodeId.None;

    /// <summary>Returns the last semantic child of <paramref name="nodeId"/>, or <see cref="NodeId.None"/>.</summary>
    public NodeId GetLastChild(NodeId nodeId)
        => _indexByNodeId.TryGetValue(nodeId, out var idx) && _nodes[idx].LastChildIndex >= 0
            ? _nodes[_nodes[idx].LastChildIndex].NodeId
            : NodeId.None;

    /// <summary>Returns the next semantic sibling of <paramref name="nodeId"/>, or <see cref="NodeId.None"/>.</summary>
    public NodeId GetNextSibling(NodeId nodeId)
        => _indexByNodeId.TryGetValue(nodeId, out var idx) && _nodes[idx].NextSiblingIndex >= 0
            ? _nodes[_nodes[idx].NextSiblingIndex].NodeId
            : NodeId.None;

    /// <summary>Returns the previous semantic sibling of <paramref name="nodeId"/>, or <see cref="NodeId.None"/>.</summary>
    public NodeId GetPreviousSibling(NodeId nodeId)
        => _indexByNodeId.TryGetValue(nodeId, out var idx) && _nodes[idx].PrevSiblingIndex >= 0
            ? _nodes[_nodes[idx].PrevSiblingIndex].NodeId
            : NodeId.None;

    /// <summary>Returns the first focused semantic node in this snapshot, or <see cref="NodeId.None"/>.</summary>
    public NodeId FindFocusedNode()
    {
        for (var i = 0; i < _nodes.Length; i++)
        {
            if (_nodes[i].Data.IsFocused)
            {
                return _nodes[i].NodeId;
            }
        }
        return NodeId.None;
    }
}

/// <summary>
/// Zero-reflection, generation-validated accessibility side-table keyed by <see cref="NodeArena"/> via
/// <see cref="ConditionalWeakTable{TKey, TValue}"/>. Incurs zero per-frame overhead when no assistive client is active.
/// </summary>
public static class SemanticsTree
{
    private static readonly ConditionalWeakTable<NodeArena, ArenaSemanticsTable> s_tables = new();

    /// <summary>Sets explicit accessibility overrides for <paramref name="node"/> in <paramref name="arena"/>.</summary>
    public static void SetSemantics(NodeArena arena, NodeId node, in SemanticsOverride semanticsOverride)
    {
        ArgumentNullException.ThrowIfNull(arena);
        if (!semanticsOverride.HasAnyOverride)
        {
            ClearSemantics(arena, node);
            return;
        }

        var table = s_tables.GetOrCreateValue(arena);
        table.Set(arena, node, in semanticsOverride);
    }

    /// <summary>Convenience overload setting individual accessibility override properties for <paramref name="node"/>.</summary>
    public static void SetSemantics(
        NodeArena arena,
        NodeId node,
        SemanticsRole? role = null,
        string? name = null,
        string? value = null,
        string? helpText = null,
        bool? isEnabled = null,
        bool? isFocusable = null,
        bool? isFocused = null,
        bool? isChecked = null,
        bool? isHidden = null)
    {
        var ov = new SemanticsOverride(role, name, value, helpText, isEnabled, isFocusable, isFocused, isChecked, isHidden);
        SetSemantics(arena, node, in ov);
    }

    /// <summary>Removes any explicit accessibility overrides for <paramref name="node"/>, reverting to automatic derivation.</summary>
    public static void ClearSemantics(NodeArena arena, NodeId node)
    {
        ArgumentNullException.ThrowIfNull(arena);
        // Validate liveness even when no table exists yet.
        _ = arena.GetDirty(node);
        if (s_tables.TryGetValue(arena, out var table))
        {
            table.Clear(node);
        }
    }

    /// <summary>Returns true when <paramref name="node"/> currently has live explicit accessibility overrides.</summary>
    public static bool HasExplicitSemantics(NodeArena arena, NodeId node)
    {
        ArgumentNullException.ThrowIfNull(arena);
        return arena.IsAlive(node)
            && s_tables.TryGetValue(arena, out var table)
            && table.TryGet(node, out _);
    }

    /// <summary>Attempts to retrieve explicit accessibility overrides for <paramref name="node"/>.</summary>
    public static bool TryGetOverride(NodeArena arena, NodeId node, out SemanticsOverride semanticsOverride)
    {
        ArgumentNullException.ThrowIfNull(arena);
        if (arena.IsAlive(node) && s_tables.TryGetValue(arena, out var table) && table.TryGet(node, out semanticsOverride))
        {
            return true;
        }

        semanticsOverride = default;
        return false;
    }

    /// <summary>
    /// Resolves the effective <see cref="SemanticsNodeData"/> for <paramref name="node"/> by combining
    /// automatic <see cref="NodeArena"/> tag/text/state derivation with any explicit overrides.
    /// </summary>
    public static SemanticsNodeData ResolveNode(NodeArena arena, NodeId node, string? rootDefaultName = null)
    {
        ArgumentNullException.ThrowIfNull(arena);
        _ = arena.GetDirty(node); // Ensure alive.
        _ = s_tables.TryGetValue(arena, out var table);
        return ResolveNodeCore(arena, table, node, isRoot: false, rootDefaultName, out _);
    }

    /// <summary>
    /// Builds an immutable, pruned <see cref="SemanticsSnapshot"/> rooted at <paramref name="root"/>.
    /// Non-semantic wrapper elements (such as plain <see cref="ElementTag.Div"/> containers) are pruned while
    /// preserving the document order of their visible semantic descendants.
    /// </summary>
    public static SemanticsSnapshot BuildSnapshot(NodeArena arena, NodeId root, string? rootDefaultName = null)
    {
        ArgumentNullException.ThrowIfNull(arena);
        if (!arena.IsAlive(root))
        {
            return SemanticsSnapshot.Empty;
        }

        _ = s_tables.TryGetValue(arena, out var table);
        var rootData = ResolveNodeCore(arena, table, root, isRoot: true, rootDefaultName, out var rootAbsorbedChildText);
        if (rootData.IsHidden)
        {
            return SemanticsSnapshot.Empty;
        }

        var list = new List<MutableSnapshotNode>(16);
        var indexMap = new Dictionary<NodeId, int>(16);
        var rootIdx = AppendNode(list, indexMap, root, rootData, arena.GetBoxModel(root).BorderBox, parentIndex: -1);

        var child = arena.GetTopology(root).FirstChild;
        while (!child.IsNone)
        {
            if (arena.IsAlive(child))
            {
                TraverseAndCollect(arena, table, child, parentSemanticIndex: rootIdx, skipPlainTextChildren: rootAbsorbedChildText, list, indexMap);
            }
            child = arena.GetTopology(child).NextSibling;
        }

        var finalized = new SemanticsSnapshotNode[list.Count];
        for (var i = 0; i < list.Count; i++)
        {
            var m = list[i];
            finalized[i] = new SemanticsSnapshotNode(
                m.NodeId,
                m.Data,
                m.LocalBounds,
                m.ParentIndex,
                m.FirstChildIndex,
                m.LastChildIndex,
                m.NextSiblingIndex,
                m.PrevSiblingIndex,
                m.ChildCount);
        }

        return new SemanticsSnapshot(root, finalized, indexMap);
    }

    private static void TraverseAndCollect(
        NodeArena arena,
        ArenaSemanticsTable? table,
        NodeId node,
        int parentSemanticIndex,
        bool skipPlainTextChildren,
        List<MutableSnapshotNode> list,
        Dictionary<NodeId, int> indexMap)
    {
        SemanticsOverride ov = default;
        var hasOverride = table is not null && table.TryGet(node, out ov);
        if (hasOverride && ov.IsHidden == true)
        {
            // Hidden nodes prune their entire subtree from assistive technologies.
            return;
        }

        var data = ResolveNodeCore(arena, table, node, isRoot: false, rootDefaultName: null, out var absorbedChildText);
        if (data.IsHidden)
        {
            return;
        }

        // When an ancestor Button derived its accessible name from descendant plain Text nodes,
        // avoid emitting duplicate unannotated Text children inside that Button.
        if (skipPlainTextChildren && !hasOverride && data.Role == SemanticsRole.Text)
        {
            return;
        }

        var nextParentIndex = parentSemanticIndex;
        var nextSkipPlainText = skipPlainTextChildren;

        if (data.Role != SemanticsRole.None)
        {
            nextParentIndex = AppendNode(list, indexMap, node, data, arena.GetBoxModel(node).BorderBox, parentSemanticIndex);
            nextSkipPlainText = absorbedChildText;
        }

        var child = arena.GetTopology(node).FirstChild;
        while (!child.IsNone)
        {
            if (arena.IsAlive(child))
            {
                TraverseAndCollect(arena, table, child, nextParentIndex, nextSkipPlainText, list, indexMap);
            }
            child = arena.GetTopology(child).NextSibling;
        }
    }

    private static int AppendNode(
        List<MutableSnapshotNode> list,
        Dictionary<NodeId, int> indexMap,
        NodeId nodeId,
        SemanticsNodeData data,
        LayoutRect localBounds,
        int parentIndex)
    {
        var idx = list.Count;
        var prevSiblingIndex = -1;

        if (parentIndex >= 0)
        {
            var parent = list[parentIndex];
            prevSiblingIndex = parent.LastChildIndex;
            if (prevSiblingIndex >= 0)
            {
                var prev = list[prevSiblingIndex];
                prev.NextSiblingIndex = idx;
                list[prevSiblingIndex] = prev;
            }
            else
            {
                parent.FirstChildIndex = idx;
            }

            parent.LastChildIndex = idx;
            parent.ChildCount++;
            list[parentIndex] = parent;
        }

        list.Add(new MutableSnapshotNode
        {
            NodeId = nodeId,
            Data = data,
            LocalBounds = localBounds,
            ParentIndex = parentIndex,
            FirstChildIndex = -1,
            LastChildIndex = -1,
            NextSiblingIndex = -1,
            PrevSiblingIndex = prevSiblingIndex,
            ChildCount = 0
        });
        indexMap[nodeId] = idx;
        return idx;
    }

    private static SemanticsNodeData ResolveNodeCore(
        NodeArena arena,
        ArenaSemanticsTable? table,
        NodeId node,
        bool isRoot,
        string? rootDefaultName,
        out bool absorbedDescendantText)
    {
        absorbedDescendantText = false;

        SemanticsOverride ov = default;
        var hasOverride = table is not null && table.TryGet(node, out ov);
        var tag = arena.GetTag(node);
        var state = arena.GetState(node);

        var role = ov.Role ?? DeriveDefaultRole(tag, hasOverride, in ov, isRoot);
        var isHidden = ov.IsHidden ?? false;
        var isEnabled = ov.IsEnabled ?? ((state & ElementStateFlags.Disabled) == 0);
        var isFocusable = ov.IsFocusable ?? (isEnabled && arena.IsFocusable(node));
        var isFocused = ov.IsFocused ?? ((state & ElementStateFlags.Focus) != 0);

        bool? isChecked = ov.IsChecked;
        if (!isChecked.HasValue && role is SemanticsRole.CheckBox or SemanticsRole.RadioButton)
        {
            isChecked = (state & ElementStateFlags.Checked) != 0;
        }

        string name;
        if (ov.Name is not null)
        {
            name = ov.Name;
        }
        else if (role == SemanticsRole.Window)
        {
            name = !string.IsNullOrEmpty(rootDefaultName)
                ? rootDefaultName
                : arena.GetText(node) ?? arena.GetDebugName(node) ?? "WowUI Window";
        }
        else if (role == SemanticsRole.Button)
        {
            var directText = arena.GetText(node);
            if (!string.IsNullOrEmpty(directText))
            {
                name = directText;
            }
            else
            {
                var aggregated = AggregateDescendantText(arena, table, node);
                if (aggregated.Length > 0)
                {
                    name = aggregated;
                    absorbedDescendantText = true;
                }
                else
                {
                    name = string.Empty;
                }
            }
        }
        else if (role == SemanticsRole.TextBox)
        {
            // For TextBox, text content maps to Value by default; Name remains empty unless explicitly labeled.
            name = string.Empty;
        }
        else
        {
            name = arena.GetText(node) ?? string.Empty;
        }

        var value = ov.Value ?? (role == SemanticsRole.TextBox ? arena.GetText(node) ?? string.Empty : null);
        var helpText = ov.HelpText;

        return new SemanticsNodeData(
            role,
            name,
            value,
            helpText,
            isEnabled,
            isFocusable,
            isFocused,
            isChecked,
            isHidden);
    }

    private static SemanticsRole DeriveDefaultRole(
        ElementTag tag,
        bool hasOverride,
        in SemanticsOverride ov,
        bool isRoot)
    {
        var derived = tag switch
        {
            ElementTag.Root => SemanticsRole.Window,
            ElementTag.Button => SemanticsRole.Button,
            ElementTag.Text => SemanticsRole.Text,
            ElementTag.Input => SemanticsRole.TextBox,
            ElementTag.VirtualList => SemanticsRole.List,
            _ => SemanticsRole.None
        };

        if (derived != SemanticsRole.None)
        {
            return derived;
        }

        if (isRoot)
        {
            return SemanticsRole.Window;
        }

        // An un-roled container given an explicit accessible Name becomes a semantic Group.
        if (hasOverride && !string.IsNullOrEmpty(ov.Name))
        {
            return SemanticsRole.Group;
        }

        return SemanticsRole.None;
    }

    private static string AggregateDescendantText(NodeArena arena, ArenaSemanticsTable? table, NodeId container)
    {
        StringBuilder? sb = null;
        AppendDescendantText(arena, table, container, ref sb);
        return sb is null ? string.Empty : sb.ToString();
    }

    private static void AppendDescendantText(NodeArena arena, ArenaSemanticsTable? table, NodeId parent, ref StringBuilder? sb)
    {
        var child = arena.GetTopology(parent).FirstChild;
        while (!child.IsNone)
        {
            if (arena.IsAlive(child))
            {
                var hidden = table is not null && table.TryGet(child, out var childOv) && childOv.IsHidden == true;
                if (!hidden)
                {
                    if (arena.GetTag(child) == ElementTag.Text)
                    {
                        var text = arena.GetText(child);
                        if (!string.IsNullOrEmpty(text))
                        {
                            sb ??= new StringBuilder(32);
                            if (sb.Length > 0)
                            {
                                sb.Append(' ');
                            }
                            sb.Append(text);
                        }
                    }

                    AppendDescendantText(arena, table, child, ref sb);
                }
            }
            child = arena.GetTopology(child).NextSibling;
        }
    }

    private struct MutableSnapshotNode
    {
        public NodeId NodeId;
        public SemanticsNodeData Data;
        public LayoutRect LocalBounds;
        public int ParentIndex;
        public int FirstChildIndex;
        public int LastChildIndex;
        public int NextSiblingIndex;
        public int PrevSiblingIndex;
        public int ChildCount;
    }

    private sealed class ArenaSemanticsTable
    {
        private byte[] _generations = new byte[64];
        private bool[] _hasOverride = new bool[64];
        private SemanticsOverride[] _overrides = new SemanticsOverride[64];

        internal void Set(NodeArena arena, NodeId node, in SemanticsOverride semanticsOverride)
        {
            // Validate liveness in arena (throws if destroyed/dangling).
            _ = arena.GetDirty(node);

            var idx = node.Index;
            if (idx >= _generations.Length)
            {
                Grow(Math.Max(arena.Capacity, idx + 1));
            }

            _generations[idx] = node.Generation;
            _hasOverride[idx] = true;
            _overrides[idx] = semanticsOverride;
        }

        internal void Clear(NodeId node)
        {
            var idx = node.Index;
            if ((uint)idx < (uint)_generations.Length && _generations[idx] == node.Generation)
            {
                _hasOverride[idx] = false;
                _overrides[idx] = default;
            }
        }

        internal bool TryGet(NodeId node, out SemanticsOverride semanticsOverride)
        {
            var idx = node.Index;
            if ((uint)idx < (uint)_generations.Length
                && _generations[idx] == node.Generation
                && _hasOverride[idx])
            {
                semanticsOverride = _overrides[idx];
                return true;
            }

            semanticsOverride = default;
            return false;
        }

        private void Grow(int requiredCapacity)
        {
            var newCap = _generations.Length;
            while (newCap < requiredCapacity)
            {
                newCap *= 2;
            }

            Array.Resize(ref _generations, newCap);
            Array.Resize(ref _hasOverride, newCap);
            Array.Resize(ref _overrides, newCap);
        }
    }
}
