using System.Globalization;
using WowUI.Controls;
using WowUI.Core;
using WowUI.Layout;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.ArcDesign;

/// <summary>
/// Hierarchical expandable enterprise tree-grid table (<c>ArcTreeTable.wowui</c> + <c>ArcTreeTable.wowui.cs</c>)
/// supporting typed inline cell editing &amp; validation, zero-reflection custom cell/editor component templates,
/// asynchronous lazy child loading across interactive/default/controlled/<c>ExpandAll</c> paths with error retry,
/// fixed &amp; variable-height viewport virtualization, tri-state parent-child cascading checkboxes, sibling-level
/// sorting &amp; ancestor-preserving search filtering, subtree rollup aggregations, and column resizing.
/// </summary>
public partial class ArcTreeTable
{
    private readonly record struct TreeCellKey(string RowKey, string ColumnKey);
    private readonly record struct TreeCellSlot(ArcDataGridCellValue Typed, string Text);

    private readonly record struct FlatNodeMeta(
        ArcTreeTableRow Row,
        int Depth,
        bool HasChildren,
        bool IsExpanded,
        float HeightPx);

    private sealed class LazyChildrenEntry : IDisposable
    {
        public bool IsLoaded;
        public bool IsLoading;
        public string? Error;
        public IReadOnlyList<ArcTreeTableRow>? Children;
        public CancellationTokenSource? Cts;
        public int Generation;

        public void CancelInFlight()
        {
            if (Cts is not null)
            {
                try
                {
                    Cts.Cancel();
                }
                catch (ObjectDisposedException)
                {
                }
                Cts.Dispose();
                Cts = null;
            }
            IsLoading = false;
        }

        public void Dispose() => CancelInFlight();
    }

    private readonly Dictionary<TreeCellKey, TreeCellSlot> _editedCells = [];
    private readonly Dictionary<TreeCellKey, string> _cellErrors = [];
    private readonly Dictionary<string, LazyChildrenEntry> _lazyChildren = new(StringComparer.Ordinal);
    private readonly Dictionary<string, float> _columnWidthOverrides = new(StringComparer.Ordinal);
    private readonly Dictionary<TreeCellKey, (int Revision, WowComponent Component)> _cellTemplateCache = [];
    private readonly HashSet<string> _checkedLeafOrNodeKeys = [with(StringComparer.Ordinal)];
    private readonly HashSet<string> _multiSelectedRowKeys = [with(StringComparer.Ordinal)];
    private readonly TextEditModel _editorModel = new(isMultiline: false);

    private readonly ArcScopedState<string[]> _localExpanded = new([]);
    private readonly ArcScopedState<string?> _localSelected = new(null);
    private readonly ArcScopedState<int> _activeColumnIndex = new(0);
    private readonly ArcScopedState<string?> _editingRowKey = new(null);
    private readonly ArcScopedState<string?> _editingColumnKey = new(null);
    private readonly ArcScopedState<string> _editDraft = new(string.Empty);
    private readonly ArcScopedState<string?> _sortColumnKey = new(null);
    private readonly ArcScopedState<ArcDataGridSortDirection> _sortDirection = new(ArcDataGridSortDirection.None);
    private readonly ArcScopedState<string> _searchQuery = new(string.Empty);
    private readonly ArcScopedState<float> _scrollY = new(0f);
    private readonly ArcScopedState<int> _revision = new(0);

    private NodeId _rootTreeNode = NodeId.None;
    private NodeId _bodyScrollNode = NodeId.None;
    private NodeId _editorInputNode = NodeId.None;
    private ReactiveScheduler? _mountedScheduler;
    private WowComponent? _activeCustomEditor;
    private IReadOnlyList<string>? _lastSyncedExpanded;
    private string? _lastSyncedSelected;
    private bool _defaultExpandedApplied;
    private bool _pendingFocusEditor;
    private int _lastTemplateCacheRevision = -1;
    private int _lastMountedCount;
    private int _lastTotalVisibleCount;
    private float _topSpacerPx;
    private float _bottomSpacerPx;
    private string? _resizingColumnKey;
    private float _resizeStartX;
    private float _resizeStartWidth;

    /// <summary>Formatting and parsing culture (defaults to <see cref="CultureInfo.InvariantCulture"/>).</summary>
    public CultureInfo Culture { get; set; } = CultureInfo.InvariantCulture;

    /// <summary>Enables inline cell editing on editable columns (default <see langword="true"/>).</summary>
    public bool Editable { get; set; } = true;

    /// <summary>When <see langword="true"/> (default), keeps the inline editor open when commit validation fails.</summary>
    public bool KeepEditorOpenOnInvalidCommit { get; set; } = true;

    /// <summary>Enables viewport virtualization so large trees only mount visible rows (default <see langword="true"/>).</summary>
    public bool VirtualizeRows { get; set; } = true;

    /// <summary>Viewport height in logical pixels used for virtual windowing (default <c>360</c>).</summary>
    public float ViewportHeightPx
    {
        get => _viewportHeightPx;
        set
        {
            var clamped = float.IsFinite(value) && value >= 80f ? value : 360f;
            if (MathF.Abs(_viewportHeightPx - clamped) > 0.5f)
            {
                _viewportHeightPx = clamped;
                _revision.Value = _revision.Peek() + 1;
            }
        }
    }
    private float _viewportHeightPx = 360f;

    /// <summary>Extra rows buffered above and below the virtual viewport (default <c>4</c>).</summary>
    public int OverscanRows
    {
        get => _overscanRows;
        set => _overscanRows = Math.Max(0, value);
    }
    private int _overscanRows = 4;

    /// <summary>Optional variable row-height selector overriding uniform row height during virtualization.</summary>
    public Func<ArcTreeTableRow, float>? RowHeightSelector { get; set; }

    /// <summary>Initial keys expanded once on initialization (triggers <see cref="LoadChildrenAsync"/> for lazy nodes).</summary>
    public IReadOnlyList<string>? DefaultExpandedKeys { get; set; }

    /// <summary>Asynchronous child-loader invoked when expanding a node with <c>HasChildren == true</c> and unloaded children.</summary>
    public Func<ArcTreeTableRow, CancellationToken, Task<IReadOnlyList<ArcTreeTableRow>>>? LoadChildrenAsync { get; set; }

    /// <summary>Shows tri-state selection checkboxes on every tree row.</summary>
    public bool Checkable { get; set; }

    /// <summary>When <see langword="false"/> (default), checking/unchecking cascades between parent and enabled descendants with half-checked states.</summary>
    public bool CheckStrictly { get; set; }

    /// <summary>Enables multi-row selection via <c>Ctrl+Click</c> or <see cref="SelectRows"/>.</summary>
    public bool MultiSelect { get; set; }

    /// <summary>When <see langword="true"/>, branch nodes display rolled-up aggregations for columns with <see cref="ArcTreeTableColumn.SubtreeAggregation"/>.</summary>
    public bool ShowSubtreeAggregations { get; set; }

    /// <summary>Invoked before opening an inline cell editor (<c>rowKey, columnKey</c>); return <see langword="false"/> to cancel.</summary>
    public Func<string, string, bool>? OnCellEditStarting { get; set; }

    /// <summary>Invoked after a cell edit passes validation and commits.</summary>
    public Action<ArcTreeTableCellEditCommit>? OnCellEditCommitted { get; set; }

    /// <summary>Invoked when inline cell editing is canceled.</summary>
    public Action<string, string>? OnCellEditCanceled { get; set; }

    /// <summary>Invoked when cell parsing or validation rejects a commit (<c>rowKey, columnKey, errorMessage</c>).</summary>
    public Action<string, string, string>? OnEditValidationFailed { get; set; }

    /// <summary>Invoked whenever checked or indeterminate node sets change (<c>checkedKeys, indeterminateKeys</c>).</summary>
    public Action<IReadOnlyList<string>, IReadOnlyList<string>>? OnCheckChanged { get; set; }

    /// <summary>Currently active expanded row keys.</summary>
    public IReadOnlyList<string> ActiveExpandedKeys => _localExpanded.Value;

    /// <summary>Currently active primary selected row key.</summary>
    public string? ActiveSelectedKey => _localSelected.Value;

    /// <summary>Currently selected row keys in multi-select mode.</summary>
    public IReadOnlyCollection<string> SelectedRowKeys => _multiSelectedRowKeys;

    /// <summary>True while an inline cell editor is open.</summary>
    public bool IsEditing => !string.IsNullOrEmpty(_editingRowKey.Value) && !string.IsNullOrEmpty(_editingColumnKey.Value);

    /// <summary>Row key currently being edited, or <see langword="null"/>.</summary>
    public string? EditingRowKey => _editingRowKey.Value;

    /// <summary>Column key currently being edited, or <see langword="null"/>.</summary>
    public string? EditingColumnKey => _editingColumnKey.Value;

    /// <summary>Active sort column key, or <see langword="null"/>.</summary>
    public string? SortColumnKey => _sortColumnKey.Value;

    /// <summary>Active sort direction.</summary>
    public ArcDataGridSortDirection SortDirection => _sortDirection.Value;

    /// <summary>Active ancestor-preserving filter/search query.</summary>
    public string SearchQuery
    {
        get => _searchQuery.Value;
        set => SetSearchQuery(value);
    }

    /// <summary>Number of visible flattened rows currently mounted inside the virtualized viewport.</summary>
    public int MountedRowCount
    {
        get
        {
            _ = MaterializedRows;
            return _lastMountedCount;
        }
    }

    /// <summary>Total number of visible flattened rows across the tree before virtual windowing.</summary>
    public int TotalVisibleRowCount
    {
        get
        {
            _ = MaterializedRows;
            return _lastTotalVisibleCount;
        }
    }

    /// <summary>Current draft inside the active inline cell editor.</summary>
    public string EditDraft
    {
        get
        {
            if (!_editorInputNode.IsNone && MountedArena is { } arena && arena.IsAlive(_editorInputNode))
            {
                if (_pendingFocusEditor)
                {
                    _pendingFocusEditor = false;
                    FocusEditorInput();
                }
                SyncEditorCaret();
            }
            return _editDraft.Value;
        }
    }

    internal IReadOnlyList<ArcTreeTableColumn> SafeColumns => Columns ?? [];
    private CssLength ViewportHeightCss => CssLength.Px(_viewportHeightPx);
    internal float TopVirtualSpacerHeight => _topSpacerPx;
    internal float BottomVirtualSpacerHeight => _bottomSpacerPx;
    private CssLength TopVirtualSpacerCss => CssLength.Px(_topSpacerPx);
    private CssLength BottomVirtualSpacerCss => CssLength.Px(_bottomSpacerPx);

    internal ArcTreeTableHeaderView[] HeaderViews
    {
        get
        {
            _ = _revision.Value;
            var cols = SafeColumns;
            if (cols.Count == 0) return [];

            var sortKey = _sortColumnKey.Value;
            var sortDir = _sortDirection.Value;
            var views = new ArcTreeTableHeaderView[cols.Count];

            for (var i = 0; i < cols.Count; i++)
            {
                var c = cols[i];
                var width = ResolveColumnWidth(c);
                var align = c.EffectiveAlign;
                var isSorted = c.Sortable && sortDir != ArcDataGridSortDirection.None && string.Equals(sortKey, c.Key, StringComparison.Ordinal);
                var indicator = !c.Sortable
                    ? string.Empty
                    : isSorted
                        ? (sortDir == ArcDataGridSortDirection.Ascending ? "▲" : "▼")
                        : "⇅";

                views[i] = new ArcTreeTableHeaderView(
                    ColIndex: i,
                    Key: c.Key,
                    Title: c.Title,
                    Width: width,
                    AlignRight: align == ArcDataGridColumnAlign.Right,
                    AlignCenter: align == ArcDataGridColumnAlign.Center,
                    Sortable: c.Sortable,
                    IsSorted: isSorted,
                    SortIndicator: indicator,
                    Resizable: c.Resizable);
            }
            return views;
        }
    }

    internal IReadOnlyList<FlatTreeTableRow> VisibleRows => MaterializedRows;

    internal FlatTreeTableRow[] MaterializedRows
    {
        get
        {
            var rev = _revision.Value;
            if (rev != _lastTemplateCacheRevision)
            {
                _cellTemplateCache.Clear();
                _lastTemplateCacheRevision = rev;
            }

            ApplyDefaultExpandedOnce();

            var cols = SafeColumns;
            var flatMeta = BuildFlattenedNodeMeta(out var prefixY, out var totalHeight);
            _lastTotalVisibleCount = flatMeta.Count;

            if (flatMeta.Count == 0)
            {
                _lastMountedCount = 0;
                _topSpacerPx = 0f;
                _bottomSpacerPx = 0f;
                return [];
            }

            int startIdx;
            int endIdx;
            var editRowKey = _editingRowKey.Value;

            if (!VirtualizeRows)
            {
                startIdx = 0;
                endIdx = flatMeta.Count - 1;
            }
            else
            {
                var scrollTop = Math.Clamp(_scrollY.Value, 0f, MathF.Max(0f, totalHeight - _viewportHeightPx));
                var scrollBottom = scrollTop + _viewportHeightPx;

                startIdx = FindIndexAtOffset(prefixY, flatMeta.Count, scrollTop);
                endIdx = FindIndexAtOffset(prefixY, flatMeta.Count, scrollBottom);
                startIdx = Math.Max(0, startIdx - _overscanRows);
                endIdx = Math.Min(flatMeta.Count - 1, endIdx + _overscanRows);

                if (!string.IsNullOrEmpty(editRowKey))
                {
                    for (var i = 0; i < flatMeta.Count; i++)
                    {
                        if (string.Equals(flatMeta[i].Row.Key, editRowKey, StringComparison.Ordinal))
                        {
                            if (i < startIdx) startIdx = i;
                            if (i > endIdx) endIdx = i;
                            break;
                        }
                    }
                }
            }

            _topSpacerPx = prefixY[startIdx];
            _bottomSpacerPx = MathF.Max(0f, totalHeight - prefixY[endIdx + 1]);

            var sliceCount = endIdx - startIdx + 1;
            _lastMountedCount = sliceCount;
            var result = new FlatTreeTableRow[sliceCount];
            var selected = _localSelected.Value;
            var editColKey = _editingColumnKey.Value;
            var basePad = Compact ? 8f : 12f;
            var indentStep = Compact ? 14f : 18f;

            for (var i = 0; i < sliceCount; i++)
            {
                var meta = flatMeta[startIdx + i];
                var r = meta.Row;
                var isSelected = string.Equals(selected, r.Key, StringComparison.Ordinal) || (MultiSelect && _multiSelectedRowKeys.Contains(r.Key));
                var checkState = Checkable ? ComputeNodeCheckState(r) : ArcTreeCheckState.Unchecked;
                _lazyChildren.TryGetValue(r.Key, out var lazy);

                var cells = new FlatTreeTableCell[cols.Count];
                for (var c = 0; c < cols.Count; c++)
                {
                    var col = cols[c];
                    var slot = ResolveNodeDisplaySlot(r, col);
                    var isTreeCol = c == 0;
                    var leftPad = isTreeCol ? basePad + (meta.Depth * indentStep) : basePad;
                    var align = col.EffectiveAlign;
                    var isCellEditing = string.Equals(editRowKey, r.Key, StringComparison.Ordinal)
                        && string.Equals(editColKey, col.Key, StringComparison.Ordinal);
                    var isReadOnly = !Editable || !col.IsColumnEditable || r.Disabled;
                    var cellCoord = new TreeCellKey(r.Key, col.Key);
                    var errMsg = _cellErrors.TryGetValue(cellCoord, out var em) ? em : null;
                    var hasErr = !string.IsNullOrEmpty(errMsg);

                    WowComponent? customCell = null;
                    if (!isCellEditing && col.CellTemplate is { } tpl)
                    {
                        if (_cellTemplateCache.TryGetValue(cellCoord, out var cached) && cached.Revision == rev)
                        {
                            customCell = cached.Component;
                        }
                        else
                        {
                            customCell = tpl(new ArcTreeTableCellRenderContext(
                                r,
                                col,
                                meta.Depth,
                                slot.Typed,
                                slot.Text,
                                isReadOnly,
                                hasErr,
                                errMsg));
                            _cellTemplateCache[cellCoord] = (rev, customCell);
                        }
                    }

                    cells[c] = new FlatTreeTableCell(
                        RowKey: r.Key,
                        ColumnKey: col.Key,
                        ColIndex: c,
                        CellKey: $"{r.Key}::{col.Key}",
                        Text: slot.Text,
                        Width: ResolveColumnWidth(col),
                        AlignRight: align == ArcDataGridColumnAlign.Right,
                        AlignCenter: align == ArcDataGridColumnAlign.Center,
                        IsTreeColumn: isTreeCol,
                        IsEditing: isCellEditing,
                        IsReadOnly: isReadOnly,
                        HasError: hasErr,
                        ErrorMessage: errMsg,
                        Padding: new EdgeInsets(0f, basePad, 0f, leftPad),
                        CustomCellComponent: customCell,
                        CustomEditorComponent: isCellEditing ? _activeCustomEditor : null);
                }

                result[i] = new FlatTreeTableRow(
                    Row: r,
                    Depth: meta.Depth,
                    HasChildren: meta.HasChildren,
                    IsExpanded: meta.IsExpanded,
                    IsLoadingChildren: lazy?.IsLoading == true,
                    LoadErrorMessage: lazy?.Error,
                    IsSelected: isSelected,
                    IsActiveFocus: string.Equals(selected, r.Key, StringComparison.Ordinal),
                    CheckState: checkState,
                    Cells: cells);
            }

            return result;
        }
    }

    // ═══════════════════════════════════════════════════════════════════════════
    // PUBLIC API: EXPANSION, LAZY LOADING, EDITING, CHECKBOXES, SORT/FILTER & VIRTUAL SCROLL
    // ═══════════════════════════════════════════════════════════════════════════

    /// <summary>Returns the current resolved cell text for (<paramref name="rowKey"/>, <paramref name="columnKey"/>).</summary>
    public string GetCellValue(string rowKey, string columnKey)
    {
        var row = FindRowAcrossTree(rowKey);
        if (row is null) return string.Empty;
        var col = FindColumn(columnKey);
        return col is not null ? ResolveNodeDisplaySlot(row, col).Text : row.GetCellText(columnKey);
    }

    /// <summary>Returns the current strongly typed cell value for (<paramref name="rowKey"/>, <paramref name="columnKey"/>).</summary>
    public ArcDataGridCellValue GetCellTypedValue(string rowKey, string columnKey)
    {
        var row = FindRowAcrossTree(rowKey);
        if (row is null) return ArcDataGridCellValue.Null;
        var col = FindColumn(columnKey);
        return col is not null ? ResolveNodeOwnSlot(row, col).Typed : ArcDataGridCellValue.FromText(row.GetCellText(columnKey));
    }

    /// <summary>Returns the active validation error message on (<paramref name="rowKey"/>, <paramref name="columnKey"/>), or <see langword="null"/>.</summary>
    public string? GetCellError(string rowKey, string columnKey)
        => _cellErrors.TryGetValue(new TreeCellKey(rowKey, columnKey), out var err) ? err : null;

    /// <summary>Returns the latest lazy-load error message for <paramref name="rowKey"/>, or <see langword="null"/>.</summary>
    public string? GetNodeLoadError(string rowKey)
        => _lazyChildren.TryGetValue(rowKey, out var entry) ? entry.Error : null;

    /// <summary>True while <paramref name="rowKey"/> is asynchronously loading child nodes.</summary>
    public bool IsNodeLoading(string rowKey)
        => _lazyChildren.TryGetValue(rowKey, out var entry) && entry.IsLoading;

    /// <summary>Toggles expansion for the row with key <paramref name="key"/> (triggering <see cref="LoadChildrenAsync"/> when needed).</summary>
    public void ToggleExpand(string key) => _ = ToggleExpandAsync(key);

    /// <summary>Asynchronously expands or collapses <paramref name="key"/>, awaiting lazy child loading when expanding.</summary>
    public async Task<bool> ToggleExpandAsync(string key)
    {
        if (string.IsNullOrEmpty(key)) return false;
        var expanded = new List<string>(_localExpanded.Peek());
        if (expanded.Remove(key))
        {
            _localExpanded.Value = expanded.ToArray();
            _revision.Value = _revision.Peek() + 1;
            OnToggleExpand?.Invoke(key, false);
            return false;
        }

        return await ExpandNodeAsync(key).ConfigureAwait(false);
    }

    /// <summary>Expands <paramref name="key"/>, awaiting <see cref="LoadChildrenAsync"/> if its children have not yet been loaded.</summary>
    public async Task<bool> ExpandNodeAsync(string key)
    {
        var row = FindRowAcrossTree(key);
        if (row is null || !DetermineNodeHasChildren(row)) return false;

        if (NeedsLazyLoad(row))
        {
            var loaded = await EnsureLazyChildrenLoadedAsync(row).ConfigureAwait(false);
            if (!loaded)
            {
                // Failed lazy load must NOT leave an empty ghost expansion!
                return false;
            }
            if (!DetermineNodeHasChildren(row))
            {
                return false;
            }
        }

        var list = new List<string>(_localExpanded.Peek());
        if (!list.Contains(key, StringComparer.Ordinal))
        {
            list.Add(key);
            MarshalTreeToUi(() =>
            {
                _localExpanded.Value = list.ToArray();
                _revision.Value = _revision.Peek() + 1;
                OnToggleExpand?.Invoke(key, true);
            });
        }
        return true;
    }

    /// <summary>Retries loading children for <paramref name="key"/> after a lazy-load failure.</summary>
    public Task<bool> RetryLoadChildrenAsync(string key)
    {
        if (_lazyChildren.TryGetValue(key, out var entry))
        {
            entry.CancelInFlight();
            entry.Error = null;
            entry.IsLoaded = false;
        }
        return ExpandNodeAsync(key);
    }

    /// <summary>Invalidates cached lazy children for <paramref name="key"/> and optionally reloads immediately if expanded.</summary>
    public Task InvalidateNodeChildrenAsync(string key, bool reloadIfExpanded = true)
    {
        if (_lazyChildren.Remove(key, out var prev))
        {
            prev.Dispose();
        }

        var isExp = _localExpanded.Peek().Contains(key, StringComparer.Ordinal);
        if (isExp && reloadIfExpanded)
        {
            var list = new List<string>(_localExpanded.Peek());
            list.Remove(key);
            _localExpanded.Value = list.ToArray();
            return ExpandNodeAsync(key);
        }

        _revision.Value = _revision.Peek() + 1;
        return Task.CompletedTask;
    }

    /// <summary>Expands every static and lazy branch row across the tree.</summary>
    public void ExpandAll() => _ = ExpandAllAsync();

    /// <summary>Asynchronously expands every static and lazy branch row across the tree.</summary>
    public async Task ExpandAllAsync()
    {
        var keys = new List<string>();
        await ExpandBranchesRecursivelyAsync(Rows ?? [], keys).ConfigureAwait(false);
        MarshalTreeToUi(() =>
        {
            _localExpanded.Value = keys.ToArray();
            _revision.Value = _revision.Peek() + 1;
        });
    }

    /// <summary>Collapses all expanded rows.</summary>
    public void CollapseAll()
    {
        CancelEdit();
        _localExpanded.Value = [];
        _revision.Value = _revision.Peek() + 1;
    }

    /// <summary>Selects the row matching <paramref name="key"/> and invokes <see cref="OnRowSelect"/>.</summary>
    public void SelectRow(string key, bool toggleMulti = false)
    {
        var found = FindRowAcrossTree(key);
        if (found is null || found.Disabled) return;

        if (MultiSelect && toggleMulti)
        {
            if (!_multiSelectedRowKeys.Remove(key))
            {
                _multiSelectedRowKeys.Add(key);
            }
        }
        else
        {
            _multiSelectedRowKeys.Clear();
            _multiSelectedRowKeys.Add(key);
        }

        _localSelected.Value = key;
        _revision.Value = _revision.Peek() + 1;
        OnRowSelect?.Invoke(found);
    }

    /// <summary>Replaces the multi-selected row keys.</summary>
    public void SelectRows(IEnumerable<string> keys)
    {
        ArgumentNullException.ThrowIfNull(keys);
        _multiSelectedRowKeys.Clear();
        string? first = null;
        foreach (var k in keys)
        {
            var found = FindRowAcrossTree(k);
            if (found is not null && !found.Disabled)
            {
                _multiSelectedRowKeys.Add(k);
                first ??= k;
            }
        }
        _localSelected.Value = first;
        _revision.Value = _revision.Peek() + 1;
    }

    /// <summary>Opens the inline cell editor for (<paramref name="rowKey"/>, <paramref name="columnKey"/>).</summary>
    public bool BeginEdit(string rowKey, string columnKey)
    {
        if (!Editable || string.IsNullOrEmpty(rowKey) || string.IsNullOrEmpty(columnKey)) return false;
        var row = FindRowAcrossTree(rowKey);
        var col = FindColumn(columnKey);
        if (row is null || row.Disabled || col is null || !col.IsColumnEditable) return false;

        if (OnCellEditStarting is not null && !OnCellEditStarting(rowKey, columnKey))
        {
            return false;
        }

        var colIdx = IndexOfColumn(columnKey);
        var slot = ResolveNodeOwnSlot(row, col);
        var adapterCol = col.ToAdapterColumn();
        var draft = ArcDataGridValueParser.FormatForEdit(adapterCol, slot.Typed, slot.Text, Culture);

        _editorModel.IsMultiline = col.DataType == ArcDataGridColumnDataType.Multiline;
        _editorModel.SetText(draft, recordUndo: false);

        _activeCustomEditor = col.EditorFactory?.Invoke(new ArcTreeTableEditorRenderContext(
            row,
            col,
            slot.Typed,
            draft,
            CommitEdit,
            CommitTypedEdit,
            CancelEdit));

        _pendingFocusEditor = _activeCustomEditor is null;
        ReactiveScheduler.Current.Batch(() =>
        {
            _localSelected.Value = rowKey;
            if (colIdx >= 0) _activeColumnIndex.Value = colIdx;
            _editDraft.Value = draft;
            _editingRowKey.Value = rowKey;
            _editingColumnKey.Value = columnKey;
            _revision.Value = _revision.Peek() + 1;
        });

        if (_pendingFocusEditor && !_editorInputNode.IsNone && MountedArena is { } arena && arena.IsAlive(_editorInputNode))
        {
            _pendingFocusEditor = false;
            FocusEditorInput();
        }
        return true;
    }

    /// <summary>Commits the active <see cref="EditDraft"/> to the currently edited cell.</summary>
    public void CommitEdit() => _ = TryCommitEdit(_editDraft.Peek(), out _);

    /// <summary>Commits <paramref name="value"/> to the currently edited cell.</summary>
    public void CommitEdit(string value) => _ = TryCommitEdit(value, out _);

    /// <summary>Attempts to parse, validate, and commit <paramref name="value"/> to the active edited cell.</summary>
    public bool TryCommitEdit(string value, out ArcValidationResult validationResult)
        => TryCommitEditCore(value, restoreFocus: true, closeOnFailure: !KeepEditorOpenOnInvalidCommit, out validationResult);

    /// <summary>Commits a strongly typed value to the active edited cell.</summary>
    public void CommitTypedEdit(ArcDataGridCellValue value)
    {
        var rKey = _editingRowKey.Peek();
        var cKey = _editingColumnKey.Peek();
        if (string.IsNullOrEmpty(rKey) || string.IsNullOrEmpty(cKey)) return;
        var col = FindColumn(cKey);
        if (col is null) return;
        var text = ArcDataGridValueParser.FormatDisplay(col.ToAdapterColumn(), in value, Culture);
        _ = TryCommitEditCore(text, restoreFocus: true, closeOnFailure: !KeepEditorOpenOnInvalidCommit, out _, preParsedTyped: value);
    }

    /// <summary>Cancels inline cell editing without modifying data and restores focus to the tree table.</summary>
    public void CancelEdit() => CancelEditCore(restoreFocus: true);

    /// <summary>Returns the tri-state checkbox status of <paramref name="key"/>.</summary>
    public ArcTreeCheckState GetCheckState(string key)
    {
        var row = FindRowAcrossTree(key);
        return row is null ? ArcTreeCheckState.Unchecked : ComputeNodeCheckState(row);
    }

    /// <summary>Returns all checked node keys.</summary>
    public IReadOnlyList<string> GetCheckedKeys()
    {
        var checkedList = new List<string>();
        var indetList = new List<string>();
        CollectCheckStatesRecursively(Rows ?? [], checkedList, indetList);
        return checkedList;
    }

    /// <summary>Returns all half-checked (indeterminate) branch node keys.</summary>
    public IReadOnlyList<string> GetIndeterminateKeys()
    {
        var checkedList = new List<string>();
        var indetList = new List<string>();
        CollectCheckStatesRecursively(Rows ?? [], checkedList, indetList);
        return indetList;
    }

    /// <summary>Toggles the checkbox state of <paramref name="key"/>, cascading to enabled descendants when <see cref="CheckStrictly"/> is <see langword="false"/>.</summary>
    public bool ToggleCheck(string key)
    {
        var row = FindRowAcrossTree(key);
        if (row is null || row.Disabled) return false;

        var current = ComputeNodeCheckState(row);
        var targetChecked = current != ArcTreeCheckState.Checked;

        if (CheckStrictly)
        {
            if (targetChecked) _checkedLeafOrNodeKeys.Add(key);
            else _checkedLeafOrNodeKeys.Remove(key);
        }
        else
        {
            SetSubtreeCheckedRecursive(row, targetChecked);
        }

        _revision.Value = _revision.Peek() + 1;
        NotifyCheckStateChanged();
        return targetChecked;
    }

    /// <summary>Sets the checked node keys explicitly.</summary>
    public void SetCheckedKeys(IEnumerable<string> keys)
    {
        ArgumentNullException.ThrowIfNull(keys);
        _checkedLeafOrNodeKeys.Clear();
        foreach (var k in keys)
        {
            var row = FindRowAcrossTree(k);
            if (row is null || row.Disabled) continue;
            if (CheckStrictly) _checkedLeafOrNodeKeys.Add(k);
            else SetSubtreeCheckedRecursive(row, true);
        }
        _revision.Value = _revision.Peek() + 1;
        NotifyCheckStateChanged();
    }

    /// <summary>Cycles 3-state sibling-level sorting on <paramref name="columnKey"/>.</summary>
    public void SortBy(string? columnKey)
    {
        if (string.IsNullOrWhiteSpace(columnKey))
        {
            _sortColumnKey.Value = null;
            _sortDirection.Value = ArcDataGridSortDirection.None;
            _revision.Value = _revision.Peek() + 1;
            return;
        }

        var col = FindColumn(columnKey);
        if (col is null || !col.Sortable) return;

        var curKey = _sortColumnKey.Peek();
        var curDir = _sortDirection.Peek();
        var nextDir = !string.Equals(curKey, columnKey, StringComparison.Ordinal)
            ? ArcDataGridSortDirection.Ascending
            : curDir switch
            {
                ArcDataGridSortDirection.None => ArcDataGridSortDirection.Ascending,
                ArcDataGridSortDirection.Ascending => ArcDataGridSortDirection.Descending,
                _ => ArcDataGridSortDirection.None
            };

        _sortColumnKey.Value = nextDir == ArcDataGridSortDirection.None ? null : columnKey;
        _sortDirection.Value = nextDir;
        _revision.Value = _revision.Peek() + 1;
    }

    /// <summary>Applies an ancestor-preserving search filter across all columns.</summary>
    public void SetSearchQuery(string? query)
    {
        var next = query?.Trim() ?? string.Empty;
        if (string.Equals(_searchQuery.Peek(), next, StringComparison.Ordinal)) return;
        _searchQuery.Value = next;
        _scrollY.Value = 0f;
        _revision.Value = _revision.Peek() + 1;
    }

    /// <summary>Programmatically sets the vertical scroll offset driving tree virtualization.</summary>
    public void SetVerticalScrollOffset(float scrollY)
    {
        var clamped = float.IsFinite(scrollY) && scrollY > 0f ? scrollY : 0f;
        if (MathF.Abs(_scrollY.Peek() - clamped) < 0.5f) return;
        _scrollY.Value = clamped;
        if (MountedArena is { } arena && !_bodyScrollNode.IsNone && arena.IsAlive(_bodyScrollNode))
        {
            LayoutStyleTable.SetScrollOffset(arena, _bodyScrollNode, 0f, clamped);
        }
    }

    /// <summary>Scrolls the virtualized viewport to bring <paramref name="rowKey"/> into view and selects it.</summary>
    public bool ScrollToNode(string rowKey)
    {
        var flat = BuildFlattenedNodeMeta(out var prefixY, out _);
        for (var i = 0; i < flat.Count; i++)
        {
            if (string.Equals(flat[i].Row.Key, rowKey, StringComparison.Ordinal))
            {
                SetVerticalScrollOffset(prefixY[i]);
                SelectRow(rowKey);
                return true;
            }
        }
        return false;
    }

    /// <summary>Resizes <paramref name="columnKey"/> to <paramref name="widthPx"/>.</summary>
    public bool ResizeColumn(string columnKey, float widthPx)
    {
        var col = FindColumn(columnKey);
        if (col is null || !col.Resizable || !float.IsFinite(widthPx)) return false;
        _columnWidthOverrides[columnKey] = Math.Clamp(widthPx, 48f, 960f);
        _revision.Value = _revision.Peek() + 1;
        return true;
    }

    /// <summary>Computes the rolled-up subtree aggregation text for (<paramref name="rowKey"/>, <paramref name="columnKey"/>).</summary>
    public string GetSubtreeSummary(string rowKey, string columnKey)
    {
        var row = FindRowAcrossTree(rowKey);
        var col = FindColumn(columnKey);
        if (row is null || col is null || col.SubtreeAggregation is not { } kind) return string.Empty;
        return ComputeSubtreeRollupFormatted(row, col, kind);
    }

    // ═══════════════════════════════════════════════════════════════════════════
    // LIFECYCLE & THEME
    // ═══════════════════════════════════════════════════════════════════════════

    partial void OnBuilding(ref ComponentMountContext ctx, ref DisposableBag disposables)
    {
        AttachArena(ctx.Arena);
        _mountedScheduler = ReactiveScheduler.Current;
        _lastSyncedExpanded = ExpandedKeys;
        if (ExpandedKeys is not null)
        {
            _localExpanded.Value = [.. ExpandedKeys];
        }
        else if (DefaultExpandedKeys is { Count: > 0 } def)
        {
            _localExpanded.Value = [.. def];
        }

        _lastSyncedSelected = SelectedKey;
        _localSelected.Value = SelectedKey;

        _localExpanded.Attach(ref disposables);
        _localSelected.Attach(ref disposables);
        _activeColumnIndex.Attach(ref disposables);
        _editingRowKey.Attach(ref disposables);
        _editingColumnKey.Attach(ref disposables);
        _editDraft.Attach(ref disposables);
        _sortColumnKey.Attach(ref disposables);
        _sortDirection.Attach(ref disposables);
        _searchQuery.Attach(ref disposables);
        _scrollY.Attach(ref disposables);
        _revision.Attach(ref disposables);
    }

    partial void OnBuilt(ref ComponentMountContext ctx, NodeId rootNode, ref DisposableBag disposables)
    {
        var arena = ctx.Arena;
        var scheduler = ReactiveScheduler.Current;
        _mountedScheduler = scheduler;

        if (!_bodyScrollNode.IsNone && arena.IsAlive(_bodyScrollNode))
        {
            LayoutStyleTable.AddScrollOffsetListener(arena, _bodyScrollNode, OnScrollOffsetChanged);
        }

        ApplyDefaultExpandedOnce();
        TriggerLazyLoadsForExpandedKeys(_localExpanded.Peek());

        disposables.Add(new ReactiveEffect(() =>
        {
            var nextExpanded = ExpandedKeys;
            if (!ReferenceEquals(nextExpanded, _lastSyncedExpanded))
            {
                _lastSyncedExpanded = nextExpanded;
                var arr = nextExpanded is not null ? [.. nextExpanded] : Array.Empty<string>();
                _localExpanded.Value = arr;
                TriggerLazyLoadsForExpandedKeys(arr);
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

        disposables.Add(new ActionDisposable(() =>
        {
            if (!_bodyScrollNode.IsNone && arena.IsAlive(_bodyScrollNode))
            {
                LayoutStyleTable.RemoveScrollOffsetListener(arena, _bodyScrollNode, OnScrollOffsetChanged);
            }
            foreach (var kv in _lazyChildren) kv.Value.Dispose();
            _lazyChildren.Clear();
            _cellTemplateCache.Clear();
            _activeCustomEditor = null;
            _mountedScheduler = null;
            ClearEditorCaretState();
        }));

        ApplyRootSemantics(arena, rootNode, role: SemanticsRole.List, name: "Tree Table");
        BindConfigThemeIfPresent(arena, rootNode, ref disposables);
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

    // ═══════════════════════════════════════════════════════════════════════════
    // INTERNAL TREE ENGINE, LAZY LOADING, EDITING, CHECKBOXES & KEYBOARD NAVIGATION
    // ═══════════════════════════════════════════════════════════════════════════

    private void ApplyDefaultExpandedOnce()
    {
        if (_defaultExpandedApplied) return;
        _defaultExpandedApplied = true;
        if (ExpandedKeys is null && DefaultExpandedKeys is { Count: > 0 } def && _localExpanded.Peek().Length == 0)
        {
            var arr = def.ToArray();
            _localExpanded.Value = arr;
            TriggerLazyLoadsForExpandedKeys(arr);
        }
    }

    private void TriggerLazyLoadsForExpandedKeys(string[] keys)
    {
        if (LoadChildrenAsync is null || keys.Length == 0) return;
        for (var i = 0; i < keys.Length; i++)
        {
            var row = FindRowAcrossTree(keys[i]);
            if (row is not null && NeedsLazyLoad(row))
            {
                _ = EnsureLazyChildrenLoadedAsync(row);
            }
        }
    }

    private bool DetermineNodeHasChildren(ArcTreeTableRow row)
    {
        if (_lazyChildren.TryGetValue(row.Key, out var entry) && entry.IsLoaded)
        {
            return entry.Children is { Count: > 0 };
        }
        if (row.Children is { Count: > 0 }) return true;
        return row.HasChildren == true && LoadChildrenAsync is not null;
    }

    private IReadOnlyList<ArcTreeTableRow> GetResolvedChildren(ArcTreeTableRow row)
    {
        if (_lazyChildren.TryGetValue(row.Key, out var entry) && entry.IsLoaded && entry.Children is not null)
        {
            return entry.Children;
        }
        return row.Children ?? [];
    }

    private bool NeedsLazyLoad(ArcTreeTableRow row)
    {
        if (LoadChildrenAsync is null) return false;
        if (_lazyChildren.TryGetValue(row.Key, out var entry) && (entry.IsLoaded || entry.IsLoading))
        {
            return false;
        }
        return row.Children is null && row.HasChildren == true;
    }

    private async Task<bool> EnsureLazyChildrenLoadedAsync(ArcTreeTableRow row)
    {
        var loader = LoadChildrenAsync;
        if (loader is null) return false;

        if (!_lazyChildren.TryGetValue(row.Key, out var entry))
        {
            entry = new LazyChildrenEntry();
            _lazyChildren[row.Key] = entry;
        }

        if (entry.IsLoaded) return true;
        if (entry.IsLoading) return false;

        entry.CancelInFlight();
        var cts = new CancellationTokenSource();
        entry.Cts = cts;
        entry.IsLoading = true;
        entry.Error = null;
        var gen = ++entry.Generation;
        MarshalTreeToUi(() => _revision.Value = _revision.Peek() + 1);

        IReadOnlyList<ArcTreeTableRow>? loaded = null;
        string? error = null;
        var canceled = false;

        try
        {
            loaded = await loader(row, cts.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            canceled = true;
        }
        catch (Exception ex)
        {
            error = string.IsNullOrWhiteSpace(ex.Message) ? "Failed to load children." : ex.Message;
        }

        var ok = !canceled && error is null;
        MarshalTreeToUi(() =>
        {
            if (!_lazyChildren.TryGetValue(row.Key, out var cur) || !ReferenceEquals(cur, entry) || entry.Generation != gen)
            {
                return;
            }

            entry.IsLoading = false;
            entry.Cts?.Dispose();
            entry.Cts = null;

            if (canceled)
            {
                _revision.Value = _revision.Peek() + 1;
                return;
            }

            if (error is not null)
            {
                entry.Error = error;
                entry.IsLoaded = false;
                // Remove from expanded set so failed nodes never render an empty ghost expansion!
                var exp = new List<string>(_localExpanded.Peek());
                if (exp.Remove(row.Key))
                {
                    _localExpanded.Value = exp.ToArray();
                }
                _revision.Value = _revision.Peek() + 1;
                return;
            }

            entry.Children = loaded ?? [];
            entry.IsLoaded = true;
            entry.Error = null;

            if (entry.Children.Count == 0)
            {
                var exp = new List<string>(_localExpanded.Peek());
                if (exp.Remove(row.Key))
                {
                    _localExpanded.Value = exp.ToArray();
                }
            }

            _revision.Value = _revision.Peek() + 1;
        });

        return ok;
    }

    private async Task ExpandBranchesRecursivelyAsync(IReadOnlyList<ArcTreeTableRow> nodes, List<string> expandedOut)
    {
        for (var i = 0; i < nodes.Count; i++)
        {
            var node = nodes[i];
            if (!DetermineNodeHasChildren(node)) continue;

            if (NeedsLazyLoad(node))
            {
                var ok = await EnsureLazyChildrenLoadedAsync(node).ConfigureAwait(false);
                if (!ok) continue;
            }

            var children = GetResolvedChildren(node);
            if (children.Count > 0)
            {
                if (!expandedOut.Contains(node.Key, StringComparer.Ordinal))
                {
                    expandedOut.Add(node.Key);
                }
                await ExpandBranchesRecursivelyAsync(children, expandedOut).ConfigureAwait(false);
            }
        }
    }

    private List<FlatNodeMeta> BuildFlattenedNodeMeta(out float[] prefixY, out float totalHeight)
    {
        var roots = Rows ?? [];
        if (roots.Count == 0)
        {
            prefixY = [0f];
            totalHeight = 0f;
            return [];
        }

        var expandedSet = new HashSet<string>(_localExpanded.Value, StringComparer.Ordinal);
        var query = _searchQuery.Value.Trim();
        var hasQuery = query.Length > 0;
        var defaultRowH = Compact ? 32f : 42f;
        var dest = new List<FlatNodeMeta>(roots.Count * 2);

        FlattenMetaRecursive(roots, depth: 0, expandedSet, hasQuery, query, defaultRowH, dest);

        prefixY = new float[dest.Count + 1];
        var acc = 0f;
        for (var i = 0; i < dest.Count; i++)
        {
            prefixY[i] = acc;
            acc += dest[i].HeightPx;
        }
        prefixY[dest.Count] = acc;
        totalHeight = acc;
        return dest;
    }

    private void FlattenMetaRecursive(
        IReadOnlyList<ArcTreeTableRow> siblings,
        int depth,
        HashSet<string> expandedSet,
        bool hasQuery,
        string query,
        float defaultRowH,
        List<FlatNodeMeta> dest)
    {
        var orderedSiblings = OrderSiblings(siblings);
        for (var i = 0; i < orderedSiblings.Count; i++)
        {
            var r = orderedSiblings[i];
            if (hasQuery && !SubtreeMatchesSearch(r, query))
            {
                continue;
            }

            var hasChildren = DetermineNodeHasChildren(r);
            var children = GetResolvedChildren(r);
            var isExpanded = hasChildren && (expandedSet.Contains(r.Key) || (hasQuery && children.Count > 0 && AnyDescendantMatchesSearch(children, query)));
            var h = RowHeightSelector is not null ? MathF.Max(20f, RowHeightSelector(r)) : defaultRowH;

            dest.Add(new FlatNodeMeta(r, depth, hasChildren, isExpanded, h));

            if (isExpanded && children.Count > 0)
            {
                FlattenMetaRecursive(children, depth + 1, expandedSet, hasQuery, query, defaultRowH, dest);
            }
        }
    }

    private IReadOnlyList<ArcTreeTableRow> OrderSiblings(IReadOnlyList<ArcTreeTableRow> siblings)
    {
        var sortKey = _sortColumnKey.Peek();
        var sortDir = _sortDirection.Peek();
        if (siblings.Count <= 1 || sortDir == ArcDataGridSortDirection.None || string.IsNullOrEmpty(sortKey))
        {
            return siblings;
        }

        var col = FindColumn(sortKey);
        var adapterCol = col?.ToAdapterColumn();
        var sign = sortDir == ArcDataGridSortDirection.Ascending ? 1 : -1;

        var copy = new List<ArcTreeTableRow>(siblings);
        copy.Sort((a, b) =>
        {
            if (col is not null && adapterCol is not null)
            {
                var sa = ResolveNodeDisplaySlot(a, col);
                var sb = ResolveNodeDisplaySlot(b, col);
                var cmp = ArcDataGridValueParser.CompareValues(adapterCol, sa.Typed, sa.Text, sb.Typed, sb.Text);
                if (cmp != 0) return cmp * sign;
            }
            else
            {
                var cmp = string.Compare(a.GetCellText(sortKey), b.GetCellText(sortKey), StringComparison.OrdinalIgnoreCase);
                if (cmp != 0) return cmp * sign;
            }
            return string.Compare(a.Key, b.Key, StringComparison.Ordinal);
        });
        return copy;
    }

    private bool SubtreeMatchesSearch(ArcTreeTableRow row, string query)
    {
        if (NodeMatchesSearch(row, query)) return true;
        var children = GetResolvedChildren(row);
        return AnyDescendantMatchesSearch(children, query);
    }

    private bool AnyDescendantMatchesSearch(IReadOnlyList<ArcTreeTableRow> children, string query)
    {
        for (var i = 0; i < children.Count; i++)
        {
            if (SubtreeMatchesSearch(children[i], query)) return true;
        }
        return false;
    }

    private bool NodeMatchesSearch(ArcTreeTableRow row, string query)
    {
        var cols = SafeColumns;
        for (var c = 0; c < cols.Count; c++)
        {
            var text = ResolveNodeDisplaySlot(row, cols[c]).Text;
            if (!string.IsNullOrEmpty(text) && text.Contains(query, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }
        return false;
    }

    private TreeCellSlot ResolveNodeOwnSlot(ArcTreeTableRow row, ArcTreeTableColumn col)
    {
        if (_editedCells.TryGetValue(new TreeCellKey(row.Key, col.Key), out var edited))
        {
            return edited;
        }

        var adapter = col.ToAdapterColumn();
        if (row.TypedCells is not null && row.TypedCells.TryGetValue(col.Key, out var tv))
        {
            if (ArcDataGridValueParser.TryCoerceTypedValue(adapter, in tv, Culture, out var norm, out var fmt, out _))
            {
                return new TreeCellSlot(norm, fmt);
            }
            return new TreeCellSlot(tv, tv.ToInvariantString());
        }

        var raw = row.GetCellText(col.Key);
        if (col.DataType != ArcDataGridColumnDataType.Text
            && raw.Length > 0
            && ArcDataGridValueParser.TryParseDisplayOrInput(adapter, raw, Culture, out var parsed, out var formatted, out _))
        {
            return new TreeCellSlot(parsed, formatted);
        }

        return new TreeCellSlot(raw.Length == 0 ? ArcDataGridCellValue.Null : ArcDataGridCellValue.FromText(raw), raw);
    }

    private TreeCellSlot ResolveNodeDisplaySlot(ArcTreeTableRow row, ArcTreeTableColumn col)
    {
        if (ShowSubtreeAggregations && col.SubtreeAggregation is { } kind)
        {
            var children = GetResolvedChildren(row);
            if (children.Count > 0 && !_editedCells.ContainsKey(new TreeCellKey(row.Key, col.Key)))
            {
                var dec = ComputeSubtreeNumeric(row, col, kind, out var leafCount);
                if (kind == ArcRecordAggregationKind.Count)
                {
                    return new TreeCellSlot(ArcDataGridCellValue.FromInt64(leafCount), leafCount.ToString(Culture));
                }
                var typed = ArcDataGridCellValue.FromDecimal(dec);
                return new TreeCellSlot(typed, ArcDataGridValueParser.FormatDisplay(col.ToAdapterColumn(), in typed, Culture));
            }
        }
        return ResolveNodeOwnSlot(row, col);
    }

    private string ComputeSubtreeRollupFormatted(ArcTreeTableRow branch, ArcTreeTableColumn col, ArcRecordAggregationKind kind)
    {
        var dec = ComputeSubtreeNumeric(branch, col, kind, out var leafCount);
        if (kind == ArcRecordAggregationKind.Count)
        {
            return leafCount.ToString(Culture);
        }
        var typed = ArcDataGridCellValue.FromDecimal(dec);
        return ArcDataGridValueParser.FormatDisplay(col.ToAdapterColumn(), in typed, Culture);
    }

    private decimal ComputeSubtreeNumeric(ArcTreeTableRow node, ArcTreeTableColumn col, ArcRecordAggregationKind kind, out int leafCount)
    {
        var leaves = new List<ArcTreeTableRow>();
        CollectLeaves(node, leaves);
        leafCount = leaves.Count;
        if (leaves.Count == 0) return 0m;

        var count = 0;
        var sum = 0m;
        var min = decimal.MaxValue;
        var max = decimal.MinValue;

        for (var i = 0; i < leaves.Count; i++)
        {
            var slot = ResolveNodeOwnSlot(leaves[i], col);
            decimal val;
            if (!slot.Typed.TryGetDecimal(out val)
                && !decimal.TryParse(slot.Text, NumberStyles.Number, Culture, out val)
                && !decimal.TryParse(slot.Text, NumberStyles.Number, CultureInfo.InvariantCulture, out val))
            {
                continue;
            }
            count++;
            sum += val;
            if (val < min) min = val;
            if (val > max) max = val;
        }

        return kind switch
        {
            ArcRecordAggregationKind.Sum => sum,
            ArcRecordAggregationKind.Average => count > 0 ? sum / count : 0m,
            ArcRecordAggregationKind.Min => count > 0 ? min : 0m,
            ArcRecordAggregationKind.Max => count > 0 ? max : 0m,
            _ => sum
        };
    }

    private void CollectLeaves(ArcTreeTableRow node, List<ArcTreeTableRow> leaves)
    {
        var children = GetResolvedChildren(node);
        if (children.Count == 0)
        {
            leaves.Add(node);
            return;
        }
        for (var i = 0; i < children.Count; i++)
        {
            CollectLeaves(children[i], leaves);
        }
    }

    private bool TryCommitEditCore(
        string rawInput,
        bool restoreFocus,
        bool closeOnFailure,
        out ArcValidationResult validationResult,
        ArcDataGridCellValue? preParsedTyped = null)
    {
        var rKey = _editingRowKey.Peek();
        var cKey = _editingColumnKey.Peek();
        if (string.IsNullOrEmpty(rKey) || string.IsNullOrEmpty(cKey))
        {
            validationResult = ArcValidationResult.Ok;
            return false;
        }

        var row = FindRowAcrossTree(rKey);
        var col = FindColumn(cKey);
        if (row is null || col is null || row.Disabled || !Editable || !col.IsColumnEditable)
        {
            CloseEditorOnly(restoreFocus);
            validationResult = ArcValidationResult.Error("Cell is not editable.");
            return false;
        }

        var adapterCol = col.ToAdapterColumn();
        ArcDataGridCellValue parsedTyped;
        string formatted;
        string? parseErr;

        if (preParsedTyped.HasValue)
        {
            if (!ArcDataGridValueParser.TryCoerceTypedValue(adapterCol, preParsedTyped.Value, Culture, out parsedTyped, out formatted, out parseErr))
            {
                return RejectTreeEdit(rKey, cKey, rawInput, parseErr ?? "Invalid value.", restoreFocus, closeOnFailure, out validationResult);
            }
        }
        else if (!ArcDataGridValueParser.TryParseDisplayOrInput(adapterCol, rawInput, Culture, out parsedTyped, out formatted, out parseErr))
        {
            return RejectTreeEdit(rKey, cKey, rawInput, parseErr ?? "Invalid value.", restoreFocus, closeOnFailure, out validationResult);
        }

        if (col.ValidationRules is { Count: > 0 } rules)
        {
            var typedMap = new Dictionary<string, ArcDataGridCellValue>(StringComparer.Ordinal);
            var textMap = new Dictionary<string, string>(StringComparer.Ordinal);
            var cols = SafeColumns;
            for (var i = 0; i < cols.Count; i++)
            {
                var s = ResolveNodeOwnSlot(row, cols[i]);
                typedMap[cols[i].Key] = s.Typed;
                textMap[cols[i].Key] = s.Text;
            }
            typedMap[cKey] = parsedTyped;
            textMap[cKey] = formatted;

            var vCtx = new ArcDataGridCellValidationContext(rKey, 0, adapterCol, parsedTyped, formatted, typedMap, textMap);
            for (var i = 0; i < rules.Count; i++)
            {
                var rRes = rules[i].Evaluate(in vCtx);
                if (!rRes.IsValid || rRes.Status == ArcStatus.Danger)
                {
                    return RejectTreeEdit(rKey, cKey, rawInput, rRes.Message ?? "Validation failed.", restoreFocus, closeOnFailure, out validationResult);
                }
            }
        }

        var coord = new TreeCellKey(rKey, cKey);
        var prevSlot = ResolveNodeOwnSlot(row, col);
        var nextSlot = new TreeCellSlot(parsedTyped, formatted);
        _editedCells[coord] = nextSlot;
        _cellErrors.Remove(coord);

        CloseEditorOnly(restoreFocus);
        OnCellEditCommitted?.Invoke(new ArcTreeTableCellEditCommit(rKey, cKey, prevSlot.Typed, nextSlot.Typed, prevSlot.Text, nextSlot.Text));
        validationResult = ArcValidationResult.Ok;
        return true;
    }

    private bool RejectTreeEdit(
        string rowKey,
        string colKey,
        string draft,
        string message,
        bool restoreFocus,
        bool closeOnFailure,
        out ArcValidationResult validationResult)
    {
        _editDraft.Value = draft;
        _cellErrors[new TreeCellKey(rowKey, colKey)] = message;
        _revision.Value = _revision.Peek() + 1;
        OnEditValidationFailed?.Invoke(rowKey, colKey, message);
        if (closeOnFailure)
        {
            CloseEditorOnly(restoreFocus);
        }
        validationResult = ArcValidationResult.Error(message);
        return false;
    }

    private void CancelEditCore(bool restoreFocus)
    {
        var rKey = _editingRowKey.Peek();
        var cKey = _editingColumnKey.Peek();
        if (string.IsNullOrEmpty(rKey) && string.IsNullOrEmpty(cKey)) return;
        CloseEditorOnly(restoreFocus);
        if (!string.IsNullOrEmpty(rKey) && !string.IsNullOrEmpty(cKey))
        {
            OnCellEditCanceled?.Invoke(rKey, cKey);
        }
    }

    private void CloseEditorOnly(bool restoreFocus)
    {
        _pendingFocusEditor = false;
        _activeCustomEditor = null;
        ClearEditorCaretState();
        _editorModel.IsMultiline = false;
        _editorModel.SetText(string.Empty, recordUndo: false);
        ReactiveScheduler.Current.Batch(() =>
        {
            _editingRowKey.Value = null;
            _editingColumnKey.Value = null;
            _editDraft.Value = string.Empty;
            _revision.Value = _revision.Peek() + 1;
        });
        if (restoreFocus)
        {
            RestoreTreeFocus();
        }
    }

    private ArcTreeCheckState ComputeNodeCheckState(ArcTreeTableRow node)
    {
        if (CheckStrictly)
        {
            return _checkedLeafOrNodeKeys.Contains(node.Key) ? ArcTreeCheckState.Checked : ArcTreeCheckState.Unchecked;
        }

        var children = GetResolvedChildren(node);
        if (children.Count == 0)
        {
            return _checkedLeafOrNodeKeys.Contains(node.Key) ? ArcTreeCheckState.Checked : ArcTreeCheckState.Unchecked;
        }

        var enabledCount = 0;
        var checkedCount = 0;
        var hasIndeterminate = false;

        for (var i = 0; i < children.Count; i++)
        {
            if (children[i].Disabled) continue;
            enabledCount++;
            var childState = ComputeNodeCheckState(children[i]);
            if (childState == ArcTreeCheckState.Checked) checkedCount++;
            else if (childState == ArcTreeCheckState.Indeterminate) hasIndeterminate = true;
        }

        if (enabledCount == 0)
        {
            return _checkedLeafOrNodeKeys.Contains(node.Key) ? ArcTreeCheckState.Checked : ArcTreeCheckState.Unchecked;
        }

        if (checkedCount == enabledCount && !hasIndeterminate) return ArcTreeCheckState.Checked;
        if (checkedCount == 0 && !hasIndeterminate) return ArcTreeCheckState.Unchecked;
        return ArcTreeCheckState.Indeterminate;
    }

    private void SetSubtreeCheckedRecursive(ArcTreeTableRow node, bool isChecked)
    {
        if (node.Disabled) return;
        if (isChecked) _checkedLeafOrNodeKeys.Add(node.Key);
        else _checkedLeafOrNodeKeys.Remove(node.Key);

        var children = GetResolvedChildren(node);
        for (var i = 0; i < children.Count; i++)
        {
            SetSubtreeCheckedRecursive(children[i], isChecked);
        }
    }

    private void CollectCheckStatesRecursively(IReadOnlyList<ArcTreeTableRow> nodes, List<string> checkedOut, List<string> indetOut)
    {
        for (var i = 0; i < nodes.Count; i++)
        {
            var n = nodes[i];
            var st = ComputeNodeCheckState(n);
            if (st == ArcTreeCheckState.Checked) checkedOut.Add(n.Key);
            else if (st == ArcTreeCheckState.Indeterminate) indetOut.Add(n.Key);

            var children = GetResolvedChildren(n);
            if (children.Count > 0)
            {
                CollectCheckStatesRecursively(children, checkedOut, indetOut);
            }
        }
    }

    private void NotifyCheckStateChanged()
    {
        if (OnCheckChanged is null) return;
        var checkedList = new List<string>();
        var indetList = new List<string>();
        CollectCheckStatesRecursively(Rows ?? [], checkedList, indetList);
        OnCheckChanged(checkedList, indetList);
    }

    private float ResolveColumnWidth(ArcTreeTableColumn col)
        => _columnWidthOverrides.TryGetValue(col.Key, out var ov) ? ov : col.Width;

    private ArcTreeTableColumn? FindColumn(string columnKey)
    {
        var cols = SafeColumns;
        for (var i = 0; i < cols.Count; i++)
        {
            if (string.Equals(cols[i].Key, columnKey, StringComparison.Ordinal)) return cols[i];
        }
        return null;
    }

    private int IndexOfColumn(string columnKey)
    {
        var cols = SafeColumns;
        for (var i = 0; i < cols.Count; i++)
        {
            if (string.Equals(cols[i].Key, columnKey, StringComparison.Ordinal)) return i;
        }
        return -1;
    }

    private ArcTreeTableRow? FindRowAcrossTree(string key)
        => FindRowRecursive(Rows ?? [], key);

    private ArcTreeTableRow? FindRowRecursive(IReadOnlyList<ArcTreeTableRow> nodes, string key)
    {
        for (var i = 0; i < nodes.Count; i++)
        {
            var r = nodes[i];
            if (string.Equals(r.Key, key, StringComparison.Ordinal)) return r;
            var children = GetResolvedChildren(r);
            if (children.Count > 0)
            {
                var found = FindRowRecursive(children, key);
                if (found is not null) return found;
            }
        }
        return null;
    }

    private string? FindParentKey(string childKey)
        => FindParentKeyRecursive(Rows ?? [], parentKey: null, childKey);

    private string? FindParentKeyRecursive(IReadOnlyList<ArcTreeTableRow> nodes, string? parentKey, string targetKey)
    {
        for (var i = 0; i < nodes.Count; i++)
        {
            var r = nodes[i];
            if (string.Equals(r.Key, targetKey, StringComparison.Ordinal)) return parentKey;
            var children = GetResolvedChildren(r);
            if (children.Count > 0)
            {
                var found = FindParentKeyRecursive(children, r.Key, targetKey);
                if (found is not null) return found;
            }
        }
        return null;
    }

    private static int FindIndexAtOffset(float[] prefixY, int count, float targetY)
    {
        if (count <= 1 || targetY <= 0f) return 0;
        var lo = 0;
        var hi = count - 1;
        while (lo <= hi)
        {
            var mid = (lo + hi) >> 1;
            if (prefixY[mid + 1] <= targetY) lo = mid + 1;
            else if (prefixY[mid] > targetY) hi = mid - 1;
            else return mid;
        }
        return Math.Clamp(lo, 0, count - 1);
    }

    private void OnScrollOffsetChanged(float scrollX, float scrollY)
    {
        _ = scrollX;
        var ny = float.IsFinite(scrollY) && scrollY > 0f ? scrollY : 0f;
        if (MathF.Abs(_scrollY.Peek() - ny) > 0.5f)
        {
            _scrollY.Value = ny;
        }
    }

    private void MarshalTreeToUi(Action callback)
    {
        if (_mountedScheduler is { } sched && !sched.CheckAccess())
        {
            sched.PostToFrame(callback);
        }
        else
        {
            callback();
        }
    }

    // ═══════════════════════════════════════════════════════════════════════════
    // UI EVENT HANDLERS
    // ═══════════════════════════════════════════════════════════════════════════

    private void HandleHeaderClick(string columnKey) => SortBy(columnKey);

    private void HandleToggleClick(RoutedEvent evt, string key, bool hasChildren)
    {
        evt.StopPropagation();
        if (!hasChildren) return;
        ToggleExpand(key);
    }

    private void HandleCheckClick(RoutedEvent evt, string key)
    {
        evt.StopPropagation();
        _ = ToggleCheck(key);
    }

    private void HandleRetryLoadClick(RoutedEvent evt, string key)
    {
        evt.StopPropagation();
        _ = RetryLoadChildrenAsync(key);
    }

    private void HandleCellClick(RoutedEvent evt, string rowKey, int colIndex)
    {
        var isCtrl = (evt.Modifiers & (KeyModifiers.Control | KeyModifiers.Meta)) != 0;
        _activeColumnIndex.Value = Math.Max(0, colIndex);
        SelectRow(rowKey, toggleMulti: isCtrl);
    }

    private void HandleTreeKeyDown(RoutedEvent evt)
    {
        if (IsEditing) return;

        var flat = BuildFlattenedNodeMeta(out _, out _);
        if (flat.Count == 0) return;

        var vk = (VirtualKey)evt.KeyCode;
        var curKey = _localSelected.Peek();
        var curIdx = -1;
        for (var i = 0; i < flat.Count; i++)
        {
            if (string.Equals(flat[i].Row.Key, curKey, StringComparison.Ordinal))
            {
                curIdx = i;
                break;
            }
        }

        switch (vk)
        {
            case VirtualKey.Down:
            {
                evt.PreventDefault();
                var nextIdx = FindNextEnabledRowIndex(flat, curIdx, +1);
                if (nextIdx >= 0) _ = ScrollToNode(flat[nextIdx].Row.Key);
                break;
            }

            case VirtualKey.Up:
            {
                evt.PreventDefault();
                var prevIdx = FindNextEnabledRowIndex(flat, curIdx < 0 ? 1 : curIdx, -1);
                if (prevIdx >= 0) _ = ScrollToNode(flat[prevIdx].Row.Key);
                break;
            }

            case VirtualKey.Right when curIdx >= 0:
            {
                var node = flat[curIdx];
                if (node.HasChildren && !node.IsExpanded)
                {
                    evt.PreventDefault();
                    ToggleExpand(node.Row.Key);
                }
                else if (SafeColumns.Count > 1)
                {
                    evt.PreventDefault();
                    _activeColumnIndex.Value = Math.Min(SafeColumns.Count - 1, _activeColumnIndex.Peek() + 1);
                }
                break;
            }

            case VirtualKey.Left when curIdx >= 0:
            {
                var node = flat[curIdx];
                if (node.IsExpanded)
                {
                    evt.PreventDefault();
                    ToggleExpand(node.Row.Key);
                }
                else if (_activeColumnIndex.Peek() > 0)
                {
                    evt.PreventDefault();
                    _activeColumnIndex.Value = _activeColumnIndex.Peek() - 1;
                }
                else if (FindParentKey(node.Row.Key) is { } parentKey)
                {
                    evt.PreventDefault();
                    _ = ScrollToNode(parentKey);
                }
                break;
            }

            case VirtualKey.Space when Checkable && curIdx >= 0:
                evt.PreventDefault();
                _ = ToggleCheck(flat[curIdx].Row.Key);
                break;

            case VirtualKey.F2 when curIdx >= 0:
            case VirtualKey.Enter when curIdx >= 0:
            {
                var cols = SafeColumns;
                if (cols.Count > 0)
                {
                    var cIdx = Math.Clamp(_activeColumnIndex.Peek(), 0, cols.Count - 1);
                    if (BeginEdit(flat[curIdx].Row.Key, cols[cIdx].Key))
                    {
                        evt.PreventDefault();
                    }
                }
                break;
            }
        }
    }

    private static int FindNextEnabledRowIndex(List<FlatNodeMeta> flat, int fromIdx, int step)
    {
        var idx = fromIdx + step;
        while (idx >= 0 && idx < flat.Count)
        {
            if (!flat[idx].Row.Disabled) return idx;
            idx += step;
        }
        return fromIdx >= 0 && fromIdx < flat.Count ? fromIdx : -1;
    }

    private static void HandleEditorClick(RoutedEvent evt) => evt.StopPropagation();

    private void HandleEditorPointerDown(RoutedEvent evt)
    {
        evt.StopPropagation();
        if (IsEditing && MountedArena is { } arena && !_editorInputNode.IsNone && arena.IsAlive(_editorInputNode))
        {
            ArcTextEditHelper.MoveCaretFromPointer(
                arena,
                _editorInputNode,
                _editorModel,
                ArcTextEditHelper.ResolveTextMeasurer(arena),
                evt,
                isShowingPlaceholder: false,
                isReadOnly: false);
        }
    }

    private void HandleEditorBlur(RoutedEvent evt)
    {
        _ = evt;
        if (IsEditing)
        {
            _ = TryCommitEditCore(_editDraft.Peek(), restoreFocus: false, closeOnFailure: true, out _);
        }
    }

    private void HandleEditorTextInput(RoutedEvent evt)
    {
        if (!IsEditing || string.IsNullOrEmpty(evt.Text)) return;
        evt.PreventDefault();
        evt.StopPropagation();
        if (!evt.IsIncrementalTextInput) _editorModel.SetText(evt.Text);
        else _ = _editorModel.HandleTextInput(evt.Text);
        _editDraft.Value = _editorModel.Text;
        SyncEditorCaret();
    }

    private void HandleEditorKeyDown(RoutedEvent evt)
    {
        if (!IsEditing) return;

        var vk = (VirtualKey)evt.KeyCode;
        var isShift = (evt.Modifiers & KeyModifiers.Shift) != 0;

        switch (vk)
        {
            case VirtualKey.Enter:
                evt.PreventDefault();
                evt.StopPropagation();
                _ = TryCommitEdit(_editDraft.Peek(), out _);
                break;

            case VirtualKey.Escape:
                evt.PreventDefault();
                evt.StopPropagation();
                CancelEdit();
                break;

            case VirtualKey.Tab:
            {
                evt.PreventDefault();
                evt.StopPropagation();
                var rKey = _editingRowKey.Peek();
                if (TryCommitEdit(_editDraft.Peek(), out _) && !string.IsNullOrEmpty(rKey))
                {
                    var cols = SafeColumns;
                    var nextCol = _activeColumnIndex.Peek() + (isShift ? -1 : 1);
                    if (nextCol >= 0 && nextCol < cols.Count)
                    {
                        _activeColumnIndex.Value = nextCol;
                        _ = BeginEdit(rKey, cols[nextCol].Key);
                    }
                }
                break;
            }

            default:
            {
                var clipboard = ArcTextEditHelper.ResolveClipboard(MountedArena);
                if (_editorModel.HandleKeyDown(vk, evt.Modifiers, clipboard))
                {
                    evt.PreventDefault();
                    evt.StopPropagation();
                    _editDraft.Value = _editorModel.Text;
                    SyncEditorCaret();
                }
                break;
            }
        }
    }

    private void SyncEditorCaret()
    {
        if (MountedArena is { } arena && !_editorInputNode.IsNone && arena.IsAlive(_editorInputNode))
        {
            ArcTextEditHelper.SyncCaretState(arena, _editorInputNode, _editorModel, isShowingPlaceholder: false, isReadOnly: false);
        }
    }

    private void ClearEditorCaretState()
    {
        if (MountedArena is { } arena && !_editorInputNode.IsNone && arena.IsAlive(_editorInputNode))
        {
            TextInputStateTable.TryGetFor(arena)?.Clear(arena, _editorInputNode);
        }
    }

    private void FocusEditorInput()
    {
        if (MountedArena is { } arena && !_editorInputNode.IsNone && arena.IsAlive(_editorInputNode))
        {
            PortalOverlayManager.TryGetForArena(arena)?.FocusManager?.Focus(_editorInputNode);
        }
    }

    private void RestoreTreeFocus()
    {
        if (MountedArena is { } arena && !_rootTreeNode.IsNone && arena.IsAlive(_rootTreeNode))
        {
            PortalOverlayManager.TryGetForArena(arena)?.FocusManager?.Focus(_rootTreeNode);
        }
    }

    private void HandleColResizePointerDown(RoutedEvent evt, string columnKey)
    {
        var col = FindColumn(columnKey);
        if (col is null || !col.Resizable || ResolveColumnWidth(col) <= 0f) return;

        evt.PreventDefault();
        evt.StopPropagation();
        _resizingColumnKey = columnKey;
        _resizeStartX = evt.PointerX;
        _resizeStartWidth = ResolveColumnWidth(col);
        if (MountedArena is { } arena && !evt.Target.IsNone && arena.IsAlive(evt.Target))
        {
            arena.SetPointerCapture(evt.Target, evt.PointerId);
        }
    }

    private void HandleColResizePointerMove(RoutedEvent evt)
    {
        if (_resizingColumnKey is null) return;
        evt.PreventDefault();
        evt.StopPropagation();
        _ = ResizeColumn(_resizingColumnKey, _resizeStartWidth + (evt.PointerX - _resizeStartX));
    }

    private void HandleColResizePointerUp(RoutedEvent evt)
    {
        if (_resizingColumnKey is null) return;
        evt.PreventDefault();
        evt.StopPropagation();
        if (MountedArena is { } arena && !evt.Target.IsNone && arena.IsAlive(evt.Target))
        {
            arena.ReleasePointerCapture(evt.Target, evt.PointerId);
        }
        _resizingColumnKey = null;
    }
}
