using WowUI.Core;
using WowUI.Style;

namespace WowUI.AntDesign;

/// <summary>Hierarchical node descriptor for <see cref="AntTree"/> and <see cref="AntTreeSelect"/>.</summary>
public sealed record AntTreeNode(
    string Key,
    string Title,
    IReadOnlyList<AntTreeNode>? Children = null,
    bool Disabled = false,
    bool DisableCheckbox = false,
    bool Selectable = true,
    bool IsLeaf = false,
    AntIconName Icon = AntIconName.None);

/// <summary>
/// Ant Design v5 Tree (<c>AntTree.wowui</c> + <c>AntTree.wowui.cs</c>) supporting hierarchical expansion,
/// cascading checked + half-checked (indeterminate) state reconciliation, strict mode, selection, and search filtering.
/// </summary>
public partial class AntTree
{
    internal sealed record FlatTreeRow(
        AntTreeNode Node,
        int Depth,
        bool HasChildren,
        bool IsExpanded,
        bool IsSelected,
        bool IsChecked,
        bool IsHalfChecked)
    {
        public EdgeInsets IndentPadding => new(0f, 4f, 0f, Depth * 20f);
    }

    private readonly ScopedState<IReadOnlyList<AntTreeNode>> _treeData = new([]);
    private readonly ScopedState<string[]> _expandedKeys = new([]);
    private readonly ScopedState<string[]> _selectedKeys = new([]);
    private readonly ScopedState<string[]> _checkedKeys = new([]);
    private readonly ScopedState<string[]> _halfCheckedKeys = new([]);
    private bool _hasExplicitExpandedKeys;
    private bool _defaultExpandApplied;

    /// <summary>Root tree nodes.</summary>
    public IReadOnlyList<AntTreeNode> TreeData
    {
        get => _treeData.Value;
        set
        {
            var next = value ?? [];
            _treeData.Value = next;
            if (IsMountedAlive && DefaultExpandAll && !_hasExplicitExpandedKeys && !_defaultExpandApplied && next.Count > 0)
            {
                var allBranches = new List<string>();
                CollectBranchKeys(next, allBranches);
                _expandedKeys.Value = allBranches.ToArray();
                _defaultExpandApplied = true;
            }
            if (Checkable && !CheckStrictly && _checkedKeys.Peek().Length > 0 && next.Count > 0)
            {
                var (reconciled, half) = ReconcileCheckedKeysTopDown(next, _checkedKeys.Peek());
                _checkedKeys.Value = reconciled;
                _halfCheckedKeys.Value = half;
            }
        }
    }

    /// <summary>Currently expanded branch keys.</summary>
    public IReadOnlyList<string> ExpandedKeys
    {
        get => _expandedKeys.Value;
        set
        {
            _hasExplicitExpandedKeys = true;
            _expandedKeys.Value = value is null ? [] : [.. value];
        }
    }

    /// <summary>Currently selected node keys.</summary>
    public IReadOnlyList<string> SelectedKeys
    {
        get => _selectedKeys.Value;
        set => _selectedKeys.Value = value is null ? [] : [.. value];
    }

    /// <summary>Currently fully checked node keys.</summary>
    public IReadOnlyList<string> CheckedKeys
    {
        get => _checkedKeys.Value;
        set
        {
            var raw = value is null ? Array.Empty<string>() : [.. value];
            if (Checkable && !CheckStrictly && _treeData.Peek().Count > 0)
            {
                var (reconciled, half) = ReconcileCheckedKeysTopDown(_treeData.Peek(), raw);
                _checkedKeys.Value = reconciled;
                _halfCheckedKeys.Value = half;
            }
            else
            {
                _checkedKeys.Value = raw;
                _halfCheckedKeys.Value = [];
            }
        }
    }

    /// <summary>Parent keys in indeterminate (half-checked) state when <see cref="CheckStrictly"/> is <see langword="false"/>.</summary>
    public IReadOnlyList<string> HalfCheckedKeys => _halfCheckedKeys.Value;

    /// <summary>When <see langword="true"/> and <see cref="Checkable"/> is enabled, clicking a node's label also toggles its check state (used by <see cref="AntTreeSelect"/>).</summary>
    public bool ToggleCheckOnNodeClick { get; set; }

    internal IReadOnlyList<FlatTreeRow> VisibleRows
    {
        get
        {
            var src = _treeData.Value;
            var expanded = new HashSet<string>(_expandedKeys.Value, StringComparer.Ordinal);
            var selected = new HashSet<string>(_selectedKeys.Value, StringComparer.Ordinal);
            var checkedSet = new HashSet<string>(_checkedKeys.Value, StringComparer.Ordinal);
            var halfSet = new HashSet<string>(_halfCheckedKeys.Value, StringComparer.Ordinal);
            var filter = SearchValue?.Trim();
            var rows = new List<FlatTreeRow>(src.Count * 2);
            Flatten(src, 0, expanded, selected, checkedSet, halfSet, filter, rows);
            return rows;
        }
    }

    /// <summary>Expands or collapses the branch node with key <paramref name="key"/>.</summary>
    public void ToggleExpand(string key)
    {
        var node = FindNode(_treeData.Peek(), key);
        if (node is not null && (node.IsLeaf || node.Children is not { Count: > 0 }))
        {
            return;
        }
        var list = new List<string>(_expandedKeys.Peek());
        if (!list.Remove(key)) list.Add(key);
        var next = list.ToArray();
        _expandedKeys.Value = next;
        OnExpand?.Invoke(next);
    }

    /// <summary>Toggles check state for <paramref name="key"/> with full cascading parent/child reconciliation.</summary>
    public void ToggleCheck(string key)
    {
        var node = FindNode(_treeData.Peek(), key);
        if (node is null || node.Disabled || node.DisableCheckbox) return;

        var checkedSet = new HashSet<string>(_checkedKeys.Peek(), StringComparer.Ordinal);
        var targetChecked = !checkedSet.Contains(key);

        if (CheckStrictly)
        {
            if (targetChecked) checkedSet.Add(key);
            else checkedSet.Remove(key);
            var nextStrict = checkedSet.ToArray();
            _checkedKeys.Value = nextStrict;
            _halfCheckedKeys.Value = [];
            OnCheck?.Invoke(nextStrict, []);
            return;
        }

        ApplySubtreeCheck(node, targetChecked, checkedSet);

        // Reconcile ancestor checked / half-checked status bottom-up
        var halfSet = new HashSet<string>(StringComparer.Ordinal);
        ReconcileTree(_treeData.Peek(), checkedSet, halfSet);

        var nextChecked = checkedSet.ToArray();
        var nextHalf = halfSet.ToArray();
        _checkedKeys.Value = nextChecked;
        _halfCheckedKeys.Value = nextHalf;
        OnCheck?.Invoke(nextChecked, nextHalf);
    }

    /// <summary>Selects or toggles selection of <paramref name="key"/>.</summary>
    public void SelectKey(string key)
    {
        if (!Selectable) return;
        var node = FindNode(_treeData.Peek(), key);
        if (node is null || node.Disabled || !node.Selectable) return;

        string[] next;
        if (Multiple)
        {
            var list = new List<string>(_selectedKeys.Peek());
            if (!list.Remove(key)) list.Add(key);
            next = list.ToArray();
        }
        else
        {
            next = [key];
        }

        _selectedKeys.Value = next;
        OnSelect?.Invoke(next);
    }

    partial void OnBuilding(ref ComponentMountContext ctx, ref DisposableBag disposables)
    {
        AttachArena(ctx.Arena);
        if (DefaultExpandAll && !_hasExplicitExpandedKeys && _expandedKeys.Peek().Length == 0 && _treeData.Peek().Count > 0)
        {
            var allBranches = new List<string>();
            CollectBranchKeys(_treeData.Peek(), allBranches);
            _expandedKeys.Value = allBranches.ToArray();
            _defaultExpandApplied = true;
        }
        if (Checkable && !CheckStrictly && _checkedKeys.Peek().Length > 0)
        {
            var (reconciled, half) = ReconcileCheckedKeysTopDown(_treeData.Peek(), _checkedKeys.Peek());
            _checkedKeys.Value = reconciled;
            _halfCheckedKeys.Value = half;
        }
        _treeData.Attach(ref disposables);
        _expandedKeys.Attach(ref disposables);
        _selectedKeys.Attach(ref disposables);
        _checkedKeys.Attach(ref disposables);
        _halfCheckedKeys.Attach(ref disposables);
    }

    partial void OnBuilt(ref ComponentMountContext ctx, NodeId rootNode, ref DisposableBag disposables)
    {
        ApplyRootSemantics(ctx.Arena, rootNode, role: SemanticsRole.List, name: "Tree");
        BindConfigThemeIfPresent(ctx.Arena, rootNode, ref disposables);
    }

    protected override void RegisterOwnStyleSheet(NodeArena arena, in ResolvedTheme theme, StyleSheetCache cache, ConfigProvider? config)
    {
        var token = TreeToken.FromAlias(theme.Alias);
        ActiveStyleSheet = RegisterGeneratedStyleSheet(arena, in theme, in token, cache, 0u);
    }

    private void HandleNodeClick(FlatTreeRow row)
    {
        if (row.Node.Disabled) return;
        if (DirectoryStyle && row.HasChildren)
        {
            ToggleExpand(row.Node.Key);
        }
        if (Checkable && ToggleCheckOnNodeClick && !row.Node.DisableCheckbox)
        {
            ToggleCheck(row.Node.Key);
            return;
        }
        SelectKey(row.Node.Key);
    }

    private static AntIconName ResolveNodeIcon(FlatTreeRow row)
    {
        if (row.Node.Icon != AntIconName.None) return row.Node.Icon;
        if (row.HasChildren) return row.IsExpanded ? AntIconName.FolderOpen : AntIconName.Folder;
        return AntIconName.File;
    }

    private static AntTreeNode? FindNode(IReadOnlyList<AntTreeNode> nodes, string key)
    {
        for (var i = 0; i < nodes.Count; i++)
        {
            var n = nodes[i];
            if (string.Equals(n.Key, key, StringComparison.Ordinal)) return n;
            if (n.Children is { Count: > 0 })
            {
                var found = FindNode(n.Children, key);
                if (found is not null) return found;
            }
        }
        return null;
    }

    private static (string[] Checked, string[] HalfChecked) ReconcileCheckedKeysTopDown(
        IReadOnlyList<AntTreeNode> treeData,
        string[] initialKeys)
    {
        var checkedSet = new HashSet<string>(initialKeys, StringComparer.Ordinal);
        // Expand any initially checked branch node top-down to its checkable descendants before bottom-up reconciliation.
        for (var i = 0; i < initialKeys.Length; i++)
        {
            var found = FindNode(treeData, initialKeys[i]);
            if (found is { Children.Count: > 0 })
            {
                ApplySubtreeCheck(found, isChecked: true, checkedSet);
            }
        }
        var halfSet = new HashSet<string>(StringComparer.Ordinal);
        ReconcileTree(treeData, checkedSet, halfSet);
        return (checkedSet.ToArray(), halfSet.ToArray());
    }

    private static void ApplySubtreeCheck(AntTreeNode node, bool isChecked, HashSet<string> checkedSet)
    {
        if (node.Disabled || node.DisableCheckbox) return;
        if (isChecked) checkedSet.Add(node.Key);
        else checkedSet.Remove(node.Key);
        if (node.Children is { Count: > 0 })
        {
            for (var i = 0; i < node.Children.Count; i++)
            {
                ApplySubtreeCheck(node.Children[i], isChecked, checkedSet);
            }
        }
    }

    private static void ReconcileTree(IReadOnlyList<AntTreeNode> nodes, HashSet<string> checkedSet, HashSet<string> halfSet)
    {
        for (var i = 0; i < nodes.Count; i++)
        {
            var n = nodes[i];
            if (n.Children is not { Count: > 0 }) continue;
            ReconcileTree(n.Children, checkedSet, halfSet);

            var checkableChildren = 0;
            var checkedChildren = 0;
            var anyHalf = false;
            for (var c = 0; c < n.Children.Count; c++)
            {
                var child = n.Children[c];
                if (child.Disabled || child.DisableCheckbox) continue;
                checkableChildren++;
                if (checkedSet.Contains(child.Key)) checkedChildren++;
                else if (halfSet.Contains(child.Key)) anyHalf = true;
            }

            if (checkableChildren == 0) continue;

            if (checkedChildren == checkableChildren)
            {
                checkedSet.Add(n.Key);
                halfSet.Remove(n.Key);
            }
            else if (checkedChildren > 0 || anyHalf)
            {
                checkedSet.Remove(n.Key);
                halfSet.Add(n.Key);
            }
            else
            {
                checkedSet.Remove(n.Key);
                halfSet.Remove(n.Key);
            }
        }
    }

    private static void CollectBranchKeys(IReadOnlyList<AntTreeNode> nodes, List<string> dest)
    {
        for (var i = 0; i < nodes.Count; i++)
        {
            var n = nodes[i];
            if (n.Children is { Count: > 0 })
            {
                dest.Add(n.Key);
                CollectBranchKeys(n.Children, dest);
            }
        }
    }

    private static bool SubtreeMatchesFilter(AntTreeNode node, string filter)
    {
        if (node.Title.Contains(filter, StringComparison.OrdinalIgnoreCase)) return true;
        if (node.Children is { Count: > 0 })
        {
            for (var i = 0; i < node.Children.Count; i++)
            {
                if (SubtreeMatchesFilter(node.Children[i], filter)) return true;
            }
        }
        return false;
    }

    private static void Flatten(
        IReadOnlyList<AntTreeNode> nodes,
        int depth,
        HashSet<string> expanded,
        HashSet<string> selected,
        HashSet<string> checkedSet,
        HashSet<string> halfSet,
        string? filter,
        List<FlatTreeRow> dest)
    {
        var hasFilter = !string.IsNullOrEmpty(filter);
        for (var i = 0; i < nodes.Count; i++)
        {
            var n = nodes[i];
            if (hasFilter && !SubtreeMatchesFilter(n, filter!)) continue;

            var hasChildren = !n.IsLeaf && n.Children is { Count: > 0 };
            var isExp = hasChildren && (hasFilter || expanded.Contains(n.Key));
            dest.Add(new FlatTreeRow(
                n,
                depth,
                hasChildren,
                isExp,
                selected.Contains(n.Key),
                checkedSet.Contains(n.Key),
                halfSet.Contains(n.Key)));

            if (isExp && n.Children is not null)
            {
                Flatten(n.Children, depth + 1, expanded, selected, checkedSet, halfSet, filter, dest);
            }
        }
    }
}
