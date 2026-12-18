using WowUI.Core;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.ArcDesign;

/// <summary>Hierarchical node descriptor for <see cref="ArcTreeView"/>.</summary>
public sealed record ArcTreeNode(
    string Key,
    string Label,
    IReadOnlyList<ArcTreeNode>? Children = null,
    ArcIconName Icon = ArcIconName.None,
    bool Disabled = false,
    bool DisableCheckbox = false,
    bool IsLeaf = false);

/// <summary>
/// Interactive hierarchical tree view (<c>ArcTreeView.wowui</c> + <c>ArcTreeView.wowui.cs</c>)
/// supporting expand/collapse, selection, cascading tri-state checkboxes, icons, and keyboard navigation.
/// </summary>
public partial class ArcTreeView
{
    internal sealed record FlatTreeViewRow(
        ArcTreeNode Node,
        int Depth,
        bool HasChildren,
        bool IsExpanded,
        bool IsSelected,
        bool IsChecked,
        bool IsHalfChecked,
        EdgeInsets IndentPadding);

    private readonly ArcScopedState<string[]> _localExpanded = new(Array.Empty<string>());
    private readonly ArcScopedState<string?> _localSelected = new(null);
    private readonly ArcScopedState<string[]> _localChecked = new(Array.Empty<string>());
    private readonly ArcScopedState<string[]> _localHalfChecked = new(Array.Empty<string>());

    private IReadOnlyList<string>? _lastSyncedExpanded;
    private string? _lastSyncedSelected;
    private IReadOnlyList<string>? _lastSyncedChecked;

    /// <summary>Currently expanded branch keys.</summary>
    public IReadOnlyList<string> ActiveExpandedKeys => _localExpanded.Value;

    /// <summary>Currently selected node key.</summary>
    public string? ActiveSelectedKey => _localSelected.Value;

    /// <summary>Currently checked node keys.</summary>
    public IReadOnlyList<string> ActiveCheckedKeys => _localChecked.Value;

    /// <summary>Currently half-checked (indeterminate) ancestor keys.</summary>
    public IReadOnlyList<string> HalfCheckedKeys => _localHalfChecked.Value;

    internal IReadOnlyList<FlatTreeViewRow> VisibleRows
    {
        get
        {
            var src = Nodes ?? Array.Empty<ArcTreeNode>();
            var expanded = new HashSet<string>(_localExpanded.Value, StringComparer.Ordinal);
            var selected = _localSelected.Value;
            var checkedSet = new HashSet<string>(_localChecked.Value, StringComparer.Ordinal);
            var halfSet = new HashSet<string>(_localHalfChecked.Value, StringComparer.Ordinal);
            var rows = new List<FlatTreeViewRow>(src.Count * 2);
            Flatten(src, 0, expanded, selected, checkedSet, halfSet, Compact, rows);
            return rows;
        }
    }

    /// <summary>Expands or collapses the branch with key <paramref name="key"/>.</summary>
    public void ToggleExpand(string key)
    {
        if (string.IsNullOrEmpty(key)) return;
        var list = new List<string>(_localExpanded.Peek());
        bool expanded;
        if (list.Remove(key))
        {
            expanded = false;
        }
        else
        {
            list.Add(key);
            expanded = true;
        }
        _localExpanded.Value = list.ToArray();
        OnToggleExpand?.Invoke(key, expanded);
    }

    /// <summary>Expands every branch node in <see cref="Nodes"/>.</summary>
    public void ExpandAll()
    {
        var keys = new List<string>();
        CollectBranchKeys(Nodes ?? Array.Empty<ArcTreeNode>(), keys);
        _localExpanded.Value = keys.ToArray();
    }

    /// <summary>Collapses all branch nodes.</summary>
    public void CollapseAll()
    {
        _localExpanded.Value = Array.Empty<string>();
    }

    /// <summary>Selects the node matching <paramref name="key"/>.</summary>
    public void SelectNode(string key)
    {
        var found = FindNode(Nodes ?? Array.Empty<ArcTreeNode>(), key);
        if (found is null || found.Disabled) return;
        _localSelected.Value = key;
        OnSelect?.Invoke(found);
    }

    /// <summary>Toggles check state for <paramref name="key"/> with full parent/child cascading reconciliation.</summary>
    public void ToggleCheck(string key)
    {
        var roots = Nodes ?? Array.Empty<ArcTreeNode>();
        var node = FindNode(roots, key);
        if (node is null || node.Disabled || node.DisableCheckbox) return;

        var checkedSet = new HashSet<string>(_localChecked.Peek(), StringComparer.Ordinal);
        var nextState = !checkedSet.Contains(key);
        ApplySubtreeCheck(node, nextState, checkedSet);

        var halfSet = new HashSet<string>(StringComparer.Ordinal);
        ReconcileAncestors(roots, checkedSet, halfSet);

        var nextChecked = checkedSet.ToArray();
        _localChecked.Value = nextChecked;
        _localHalfChecked.Value = halfSet.ToArray();
        OnCheckChange?.Invoke(nextChecked);
    }

    partial void OnBuilding(ref ComponentMountContext ctx, ref DisposableBag disposables)
    {
        AttachArena(ctx.Arena);
        _lastSyncedExpanded = ExpandedKeys;
        _localExpanded.Value = ExpandedKeys is not null ? [.. ExpandedKeys] : Array.Empty<string>();
        _lastSyncedSelected = SelectedKey;
        _localSelected.Value = SelectedKey;
        _lastSyncedChecked = CheckedKeys;
        SyncCheckedFromProp(CheckedKeys);

        _localExpanded.Attach(ref disposables);
        _localSelected.Attach(ref disposables);
        _localChecked.Attach(ref disposables);
        _localHalfChecked.Attach(ref disposables);
    }

    partial void OnBuilt(ref ComponentMountContext ctx, NodeId rootNode, ref DisposableBag disposables)
    {
        var scheduler = ReactiveScheduler.Current;

        disposables.Add(new ReactiveEffect(() =>
        {
            var next = ExpandedKeys;
            if (!ReferenceEquals(next, _lastSyncedExpanded))
            {
                _lastSyncedExpanded = next;
                _localExpanded.Value = next is not null ? [.. next] : Array.Empty<string>();
            }
        }, scheduler));

        disposables.Add(new ReactiveEffect(() =>
        {
            var next = SelectedKey;
            if (!string.Equals(next, _lastSyncedSelected, StringComparison.Ordinal))
            {
                _lastSyncedSelected = next;
                _localSelected.Value = next;
            }
        }, scheduler));

        disposables.Add(new ReactiveEffect(() =>
        {
            var next = CheckedKeys;
            if (!ReferenceEquals(next, _lastSyncedChecked))
            {
                _lastSyncedChecked = next;
                SyncCheckedFromProp(next);
            }
        }, scheduler));

        ApplyRootSemantics(ctx.Arena, rootNode, role: SemanticsRole.List, name: "Tree View");
        BindConfigThemeIfPresent(ctx.Arena, rootNode, ref disposables);
    }

    protected override void RegisterOwnStyleSheet(
        NodeArena arena,
        in ResolvedTheme theme,
        StyleSheetCache cache,
        ArcConfigProvider? config)
    {
        var global = ResolveArcToken(in theme, config, out var patchHash);
        var token = ArcTableToken.FromGlobal(in global);
        ActiveStyleSheet = RegisterGeneratedStyleSheet(arena, in theme, in token, cache, patchHash);
    }

    private void SyncCheckedFromProp(IReadOnlyList<string>? keys)
    {
        var roots = Nodes ?? Array.Empty<ArcTreeNode>();
        if (keys is null || keys.Count == 0)
        {
            _localChecked.Value = Array.Empty<string>();
            _localHalfChecked.Value = Array.Empty<string>();
            return;
        }

        var checkedSet = new HashSet<string>(keys, StringComparer.Ordinal);
        for (var i = 0; i < keys.Count; i++)
        {
            var n = FindNode(roots, keys[i]);
            if (n is { Children.Count: > 0 })
            {
                ApplySubtreeCheck(n, true, checkedSet);
            }
        }

        var halfSet = new HashSet<string>(StringComparer.Ordinal);
        ReconcileAncestors(roots, checkedSet, halfSet);
        _localChecked.Value = checkedSet.ToArray();
        _localHalfChecked.Value = halfSet.ToArray();
    }

    private void HandleToggle(string key, bool hasChildren)
    {
        if (hasChildren)
        {
            ToggleExpand(key);
        }
    }

    private void HandleNodeKeyDown(RoutedEvent evt, FlatTreeViewRow row)
    {
        var key = (VirtualKey)evt.KeyCode;
        if (key == VirtualKey.Right && row.HasChildren && !row.IsExpanded)
        {
            evt.PreventDefault();
            ToggleExpand(row.Node.Key);
        }
        else if (key == VirtualKey.Left && row.HasChildren && row.IsExpanded)
        {
            evt.PreventDefault();
            ToggleExpand(row.Node.Key);
        }
        else if (key == VirtualKey.Space && Checkable)
        {
            evt.PreventDefault();
            ToggleCheck(row.Node.Key);
        }
    }

    private static ArcIconName ResolveIcon(FlatTreeViewRow row)
    {
        if (row.Node.Icon != ArcIconName.None) return row.Node.Icon;
        if (row.HasChildren) return row.IsExpanded ? ArcIconName.FolderOpen : ArcIconName.Folder;
        return ArcIconName.File;
    }

    private static ArcTreeNode? FindNode(IReadOnlyList<ArcTreeNode> nodes, string key)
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

    private static void ApplySubtreeCheck(ArcTreeNode node, bool isChecked, HashSet<string> checkedSet)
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

    private static void ReconcileAncestors(IReadOnlyList<ArcTreeNode> nodes, HashSet<string> checkedSet, HashSet<string> halfSet)
    {
        for (var i = 0; i < nodes.Count; i++)
        {
            var n = nodes[i];
            if (n.Children is not { Count: > 0 }) continue;
            ReconcileAncestors(n.Children, checkedSet, halfSet);

            var checkableCount = 0;
            var checkedCount = 0;
            var anyHalf = false;
            for (var c = 0; c < n.Children.Count; c++)
            {
                var child = n.Children[c];
                if (child.Disabled || child.DisableCheckbox) continue;
                checkableCount++;
                if (checkedSet.Contains(child.Key)) checkedCount++;
                else if (halfSet.Contains(child.Key)) anyHalf = true;
            }

            if (checkableCount == 0) continue;

            if (checkedCount == checkableCount)
            {
                checkedSet.Add(n.Key);
                halfSet.Remove(n.Key);
            }
            else if (checkedCount > 0 || anyHalf)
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

    private static void CollectBranchKeys(IReadOnlyList<ArcTreeNode> nodes, List<string> dest)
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

    private static void Flatten(
        IReadOnlyList<ArcTreeNode> nodes,
        int depth,
        HashSet<string> expanded,
        string? selectedKey,
        HashSet<string> checkedSet,
        HashSet<string> halfSet,
        bool compact,
        List<FlatTreeViewRow> dest)
    {
        var indent = compact ? 14f : 18f;
        for (var i = 0; i < nodes.Count; i++)
        {
            var n = nodes[i];
            var hasChildren = !n.IsLeaf && n.Children is { Count: > 0 };
            var isExp = hasChildren && expanded.Contains(n.Key);
            dest.Add(new FlatTreeViewRow(
                n,
                depth,
                hasChildren,
                isExp,
                string.Equals(selectedKey, n.Key, StringComparison.Ordinal),
                checkedSet.Contains(n.Key),
                halfSet.Contains(n.Key),
                new EdgeInsets(0f, 4f, 0f, 4f + depth * indent)));

            if (isExp && n.Children is not null)
            {
                Flatten(n.Children, depth + 1, expanded, selectedKey, checkedSet, halfSet, compact, dest);
            }
        }
    }
}
