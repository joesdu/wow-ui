using WowUI.Core;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.ArcDesign;

/// <summary>Column definition for <see cref="ArcTreeTable"/>.</summary>
public sealed record ArcTreeTableColumn(
    string Key,
    string Title,
    float Width = 0f,
    bool AlignRight = false);

/// <summary>Hierarchical row entry for <see cref="ArcTreeTable"/>.</summary>
public sealed record ArcTreeTableRow(
    string Key,
    IReadOnlyDictionary<string, string> Cells,
    IReadOnlyList<ArcTreeTableRow>? Children = null,
    bool Disabled = false,
    ArcIconName Icon = ArcIconName.None);

/// <summary>
/// Hierarchical expandable tree-grid table (<c>ArcTreeTable.wowui</c> + <c>ArcTreeTable.wowui.cs</c>)
/// with depth indentation, expand/collapse controls, row selection, and compact density support.
/// </summary>
public partial class ArcTreeTable
{
    internal sealed record FlatTreeTableCell(
        string CellKey,
        string Text,
        float Width,
        bool AlignRight,
        bool IsTreeColumn,
        EdgeInsets Padding);

    internal sealed record FlatTreeTableRow(
        ArcTreeTableRow Row,
        int Depth,
        bool HasChildren,
        bool IsExpanded,
        bool IsSelected,
        IReadOnlyList<FlatTreeTableCell> Cells);

    private readonly ArcScopedState<string[]> _localExpanded = new(Array.Empty<string>());
    private readonly ArcScopedState<string?> _localSelected = new(null);
    private IReadOnlyList<string>? _lastSyncedExpanded;
    private string? _lastSyncedSelected;

    internal IReadOnlyList<ArcTreeTableColumn> SafeColumns => Columns ?? Array.Empty<ArcTreeTableColumn>();

    /// <summary>Currently active expanded row keys.</summary>
    public IReadOnlyList<string> ActiveExpandedKeys => _localExpanded.Value;

    /// <summary>Currently active selected row key.</summary>
    public string? ActiveSelectedKey => _localSelected.Value;

    internal IReadOnlyList<FlatTreeTableRow> VisibleRows
    {
        get
        {
            var cols = SafeColumns;
            var rows = Rows ?? Array.Empty<ArcTreeTableRow>();
            var expandedSet = new HashSet<string>(_localExpanded.Value, StringComparer.Ordinal);
            var selected = _localSelected.Value;
            var list = new List<FlatTreeTableRow>(rows.Count * 2);
            Flatten(rows, cols, 0, expandedSet, selected, Compact, list);
            return list;
        }
    }

    /// <summary>Toggles expansion for the row with key <paramref name="key"/>.</summary>
    public void ToggleExpand(string key)
    {
        if (string.IsNullOrEmpty(key)) return;
        var list = new List<string>(_localExpanded.Peek());
        bool nowExpanded;
        if (list.Remove(key))
        {
            nowExpanded = false;
        }
        else
        {
            list.Add(key);
            nowExpanded = true;
        }
        _localExpanded.Value = list.ToArray();
        OnToggleExpand?.Invoke(key, nowExpanded);
    }

    /// <summary>Expands every branch row in <see cref="Rows"/>.</summary>
    public void ExpandAll()
    {
        var keys = new List<string>();
        CollectBranchKeys(Rows ?? Array.Empty<ArcTreeTableRow>(), keys);
        _localExpanded.Value = keys.ToArray();
    }

    /// <summary>Collapses all expanded rows.</summary>
    public void CollapseAll()
    {
        _localExpanded.Value = Array.Empty<string>();
    }

    /// <summary>Selects the row matching <paramref name="key"/> and invokes <see cref="OnRowSelect"/>.</summary>
    public void SelectRow(string key)
    {
        var found = FindRow(Rows ?? Array.Empty<ArcTreeTableRow>(), key);
        if (found is null || found.Disabled) return;
        _localSelected.Value = key;
        OnRowSelect?.Invoke(found);
    }

    partial void OnBuilding(ref ComponentMountContext ctx, ref DisposableBag disposables)
    {
        AttachArena(ctx.Arena);
        _lastSyncedExpanded = ExpandedKeys;
        _localExpanded.Value = ExpandedKeys is not null ? [.. ExpandedKeys] : Array.Empty<string>();
        _lastSyncedSelected = SelectedKey;
        _localSelected.Value = SelectedKey;
        _localExpanded.Attach(ref disposables);
        _localSelected.Attach(ref disposables);
    }

    partial void OnBuilt(ref ComponentMountContext ctx, NodeId rootNode, ref DisposableBag disposables)
    {
        var scheduler = ReactiveScheduler.Current;
        disposables.Add(new ReactiveEffect(() =>
        {
            var nextExpanded = ExpandedKeys;
            if (!ReferenceEquals(nextExpanded, _lastSyncedExpanded))
            {
                _lastSyncedExpanded = nextExpanded;
                _localExpanded.Value = nextExpanded is not null ? [.. nextExpanded] : Array.Empty<string>();
            }
        }, scheduler));

        disposables.Add(new ReactiveEffect(() =>
        {
            var nextSelected = SelectedKey;
            if (!string.Equals(nextSelected, _lastSyncedSelected, StringComparison.Ordinal))
            {
                _lastSyncedSelected = nextSelected;
                _localSelected.Value = nextSelected;
            }
        }, scheduler));

        ApplyRootSemantics(ctx.Arena, rootNode, role: SemanticsRole.List, name: "Tree Table");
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

    private void HandleToggleClick(RoutedEvent evt, string key, bool hasChildren)
    {
        evt.StopPropagation();
        if (!hasChildren) return;
        ToggleExpand(key);
    }

    private static void Flatten(
        IReadOnlyList<ArcTreeTableRow> rows,
        IReadOnlyList<ArcTreeTableColumn> cols,
        int depth,
        HashSet<string> expanded,
        string? selectedKey,
        bool compact,
        List<FlatTreeTableRow> dest)
    {
        var basePad = compact ? 8f : 12f;
        var indentStep = compact ? 14f : 18f;

        for (var i = 0; i < rows.Count; i++)
        {
            var r = rows[i];
            var hasChildren = r.Children is { Count: > 0 };
            var isExpanded = hasChildren && expanded.Contains(r.Key);
            var isSelected = string.Equals(selectedKey, r.Key, StringComparison.Ordinal);

            var cells = new FlatTreeTableCell[cols.Count];
            for (var c = 0; c < cols.Count; c++)
            {
                var col = cols[c];
                var text = r.Cells is not null && r.Cells.TryGetValue(col.Key, out var val) ? val : string.Empty;
                var isTreeCol = c == 0;
                var leftPad = isTreeCol ? basePad + depth * indentStep : basePad;
                cells[c] = new FlatTreeTableCell(
                    CellKey: $"{r.Key}::{col.Key}",
                    Text: text,
                    Width: col.Width,
                    AlignRight: col.AlignRight,
                    IsTreeColumn: isTreeCol,
                    Padding: new EdgeInsets(0f, basePad, 0f, leftPad));
            }

            dest.Add(new FlatTreeTableRow(r, depth, hasChildren, isExpanded, isSelected, cells));

            if (isExpanded && r.Children is not null)
            {
                Flatten(r.Children, cols, depth + 1, expanded, selectedKey, compact, dest);
            }
        }
    }

    private static void CollectBranchKeys(IReadOnlyList<ArcTreeTableRow> rows, List<string> dest)
    {
        for (var i = 0; i < rows.Count; i++)
        {
            var r = rows[i];
            if (r.Children is { Count: > 0 })
            {
                dest.Add(r.Key);
                CollectBranchKeys(r.Children, dest);
            }
        }
    }

    private static ArcTreeTableRow? FindRow(IReadOnlyList<ArcTreeTableRow> rows, string key)
    {
        for (var i = 0; i < rows.Count; i++)
        {
            var r = rows[i];
            if (string.Equals(r.Key, key, StringComparison.Ordinal)) return r;
            if (r.Children is { Count: > 0 })
            {
                var found = FindRow(r.Children, key);
                if (found is not null) return found;
            }
        }
        return null;
    }
}
