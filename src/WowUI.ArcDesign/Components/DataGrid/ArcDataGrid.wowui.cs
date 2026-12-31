using System.Globalization;
using System.Text;
using WowUI.Controls;
using WowUI.Core;
using WowUI.Layout;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.ArcDesign;

/// <summary>
/// Production spreadsheet-style ERP data grid (<c>ArcDataGrid.wowui</c> + <c>ArcDataGrid.wowui.cs</c>)
/// supporting zero-reflection typed columns (Text, Integer, Decimal, Currency, Percent, Boolean, Date,
/// DateTime, Enum, Mask, Multiline, Custom codec), sync/async cell &amp; cross-field row validation,
/// row-level transactional change tracking (<c>Unchanged</c>/<c>Added</c>/<c>Modified</c>/<c>Deleted</c>,
/// <see cref="GetChanges"/>, <see cref="AcceptChanges"/>, <see cref="RejectChanges"/>), atomic multi-cell
/// clipboard &amp; range fill Undo/Redo, three-state sorting, collapsible grouping, and CSV/TSV I/O.
/// </summary>
public partial class ArcDataGrid
{
    /// <summary>MIME format key used when dragging <see cref="ArcDataGrid"/> column headers to reorder columns.</summary>
    public const string ColumnDragFormat = "application/x-wowui-datagrid-column";

    /// <summary>MIME format key used when dragging <see cref="ArcDataGrid"/> row handles to reorder rows.</summary>
    public const string RowDragFormat = "application/x-wowui-datagrid-row";

    private readonly record struct CellCoordKey(string RowId, string ColumnKey);
    private readonly record struct CellValueSlot(ArcDataGridCellValue Typed, string Text);
    private readonly record struct CellUndoDelta(string RowId, string ColumnKey, CellValueSlot Before, CellValueSlot After);

    private sealed class TrackedRow(
        string id,
        bool isAdded,
        bool isDeleted,
        Dictionary<string, CellValueSlot> original,
        Dictionary<string, CellValueSlot> current)
    {
        public string Id { get; } = id;
        public bool IsAdded { get; set; } = isAdded;
        public bool IsDeleted { get; set; } = isDeleted;
        public Dictionary<string, CellValueSlot> Original { get; } = original;
        public Dictionary<string, CellValueSlot> Current { get; } = current;

        public TrackedRow Clone()
            => new(
                Id,
                IsAdded,
                IsDeleted,
                new Dictionary<string, CellValueSlot>(Original, StringComparer.Ordinal),
                new Dictionary<string, CellValueSlot>(Current, StringComparer.Ordinal));
    }

    private interface IGridHistoryAction
    {
        void Undo(ArcDataGrid grid);
        void Redo(ArcDataGrid grid);
    }

    private sealed class CellBatchHistoryAction(IReadOnlyList<CellUndoDelta> deltas) : IGridHistoryAction
    {
        public void Undo(ArcDataGrid grid) => grid.ApplyHistoryCellDeltas(deltas, useAfter: false);
        public void Redo(ArcDataGrid grid) => grid.ApplyHistoryCellDeltas(deltas, useAfter: true);
    }

    private sealed class RowSnapshotHistoryAction(
        List<TrackedRow> beforeRows,
        List<TrackedRow> afterRows) : IGridHistoryAction
    {
        public void Undo(ArcDataGrid grid) => grid.RestoreTrackedRowsSnapshot(beforeRows);
        public void Redo(ArcDataGrid grid) => grid.RestoreTrackedRowsSnapshot(afterRows);
    }

    private sealed class PendingAsyncValidation(CancellationTokenSource cts, int generation) : IDisposable
    {
        public CancellationTokenSource Cts { get; } = cts;
        public int Generation { get; } = generation;

        public void CancelAndDispose()
        {
            try
            {
                Cts.Cancel();
            }
            catch (ObjectDisposedException)
            {
            }
            Cts.Dispose();
        }

        public void Dispose() => CancelAndDispose();
    }

    private readonly List<TrackedRow> _trackedRows = [];
    private readonly Dictionary<string, TrackedRow> _trackedRowById = new(StringComparer.Ordinal);
    private readonly Dictionary<CellCoordKey, string> _cellErrors = [];
    private readonly Dictionary<CellCoordKey, string> _rowErrors = [];
    private readonly Dictionary<CellCoordKey, PendingAsyncValidation> _asyncValidations = [];
    private readonly Dictionary<CellCoordKey, (int Revision, WowComponent Component)> _cellTemplateCache = [];
    private readonly List<IGridHistoryAction> _undoStack = [];
    private readonly List<IGridHistoryAction> _redoStack = [];
    private readonly HashSet<string> _collapsedGroups = [with(StringComparer.Ordinal)];
    private readonly TextEditModel _editorModel = new(isMultiline: false);

    private readonly ArcScopedState<int> _selectedRow = new(-1);
    private readonly ArcScopedState<int> _selectedCol = new(-1);
    private readonly ArcScopedState<int> _selectionEndRow = new(-1);
    private readonly ArcScopedState<int> _selectionEndCol = new(-1);
    private readonly ArcScopedState<int> _editingRow = new(-1);
    private readonly ArcScopedState<int> _editingCol = new(-1);
    private readonly ArcScopedState<string> _editDraft = new(string.Empty);
    private readonly ArcScopedState<string?> _sortColumnKey = new(null);
    private readonly ArcScopedState<ArcDataGridSortDirection> _sortDirection = new(ArcDataGridSortDirection.None);
    private readonly ArcScopedState<int> _revision = new(0);
    private readonly ArcScopedState<bool> _isFileDragOver = new(false);

    private IReadOnlyList<ArcDataGridRow>? _syncedRowsSource;
    private IReadOnlyList<ArcDataGridColumn>? _syncedColumnsSource;
    private bool _baselineInitialized;
    private string? _lastGroupByColumnKey;
    private string? _editingRowId;
    private string? _editingColumnKey;
    private WowComponent? _activeCustomEditor;
    private ReactiveScheduler? _mountedScheduler;
    private int _nextRowIdSeq;
    private int _asyncGenerationCounter;
    private int _lastTemplateCacheRevision = -1;
    private NodeId _gridNode = NodeId.None;
    private NodeId _editorInputNode = NodeId.None;
    private bool _pendingFocusEditor;

    /// <summary>Culture used when parsing and formatting typed cell values (defaults to <see cref="CultureInfo.InvariantCulture"/>).</summary>
    public CultureInfo Culture { get; set; } = CultureInfo.InvariantCulture;

    /// <summary>Maximum number of atomic Undo history steps retained (default <c>128</c>).</summary>
    public int MaxUndoDepth
    {
        get => _maxUndoDepth;
        set => _maxUndoDepth = Math.Max(1, value);
    }
    private int _maxUndoDepth = 128;

    /// <summary>When <see langword="true"/> (default), interactive <c>CommitEdit</c>/<c>Enter</c>/<c>Tab</c> keeps the inline editor open when parsing or validation fails.</summary>
    public bool KeepEditorOpenOnInvalidCommit { get; set; } = true;

    /// <summary>When <see langword="true"/> (default), failing a cross-field <see cref="RowValidators"/> rule blocks committing the invalid cell edit.</summary>
    public bool PreventCommitOnRowValidationError { get; set; } = true;

    /// <summary>Declarative row-level and cross-field validation rules evaluated on edits and <see cref="ValidateAll"/>.</summary>
    public IReadOnlyList<ArcDataGridRowRule>? RowValidators { get; set; }

    /// <summary>Enables drag-and-drop column header reordering (default <see langword="true"/>).</summary>
    public bool AllowColumnReorder { get; set; } = true;

    /// <summary>Enables drag-and-drop row handle reordering (default <see langword="true"/>).</summary>
    public bool AllowRowReorder { get; set; } = true;

    /// <summary>True while external OS/Browser files are being dragged over this grid.</summary>
    public bool IsFileDragOver => _isFileDragOver.Value;

    /// <summary>Optional callback invoked after columns are reordered via drag-and-drop or <see cref="MoveColumn"/>.</summary>
    public Action<IReadOnlyList<ArcDataGridColumn>>? OnColumnsReordered { get; set; }

    /// <summary>Optional callback invoked after rows are reordered via drag-and-drop or <see cref="MoveRow"/>.</summary>
    public Action<IReadOnlyList<ArcDataGridRow>>? OnRowsReordered { get; set; }

    /// <summary>Optional callback invoked when external files are dropped onto this data grid.</summary>
    public Action<IReadOnlyList<DroppedFile>>? OnFilesDropped { get; set; }

    /// <summary>Optional strongly typed callback invoked whenever a cell value changes.</summary>
    public Action<ArcDataGridCellValueChange>? OnCellValueChanged { get; set; }

    /// <summary>Optional callback invoked when a row's transactional <see cref="ArcDataGridRowState"/> transitions.</summary>
    public Action<string, ArcDataGridRowState>? OnRowStateChanged { get; set; }

    /// <summary>Optional callback invoked whenever the uncommitted <see cref="ArcDataGridChangeSet"/> updates.</summary>
    public Action<ArcDataGridChangeSet>? OnChangesUpdated { get; set; }

    /// <summary>Optional callback invoked whenever cell or row validation rejects an edit.</summary>
    public Action<ArcDataGridValidationError>? OnValidationFailed { get; set; }

    /// <summary>Zero-based anchor selected row index, or <c>-1</c> when nothing is selected.</summary>
    public int SelectedRow => _selectedRow.Value;

    /// <summary>Zero-based anchor selected column index, or <c>-1</c> when nothing is selected.</summary>
    public int SelectedCol => _selectedCol.Value;

    /// <summary>Zero-based inclusive selection range end row index, or <c>-1</c> when nothing is selected.</summary>
    public int SelectionEndRow => _selectionEndRow.Value;

    /// <summary>Zero-based inclusive selection range end column index, or <c>-1</c> when nothing is selected.</summary>
    public int SelectionEndCol => _selectionEndCol.Value;

    /// <summary>True while an inline cell editor is open.</summary>
    public bool IsEditing => _editingRow.Value >= 0 && _editingCol.Value >= 0;

    /// <summary>Row index currently being edited, or <c>-1</c>.</summary>
    public int EditingRow => _editingRow.Value;

    /// <summary>Column index currently being edited, or <c>-1</c>.</summary>
    public int EditingCol => _editingCol.Value;

    /// <summary>True when at least one atomic mutation can be undone via <see cref="Undo"/>.</summary>
    public bool CanUndo
    {
        get
        {
            _ = _revision.Value;
            return _undoStack.Count > 0;
        }
    }

    /// <summary>True when at least one undone mutation can be reapplied via <see cref="Redo"/>.</summary>
    public bool CanRedo
    {
        get
        {
            _ = _revision.Value;
            return _redoStack.Count > 0;
        }
    }

    /// <summary>Number of atomic entries currently on the Undo stack.</summary>
    public int UndoCount => _undoStack.Count;

    /// <summary>Number of atomic entries currently on the Redo stack.</summary>
    public int RedoCount => _redoStack.Count;

    /// <summary>True when any row is currently <see cref="ArcDataGridRowState.Added"/>, <see cref="ArcDataGridRowState.Modified"/>, or <see cref="ArcDataGridRowState.Deleted"/>.</summary>
    public bool HasChanges
    {
        get
        {
            _ = _revision.Value;
            EnsureBaselineSynced();
            for (var i = 0; i < _trackedRows.Count; i++)
            {
                if (ComputeRowState(_trackedRows[i]) != ArcDataGridRowState.Unchanged)
                {
                    return true;
                }
            }
            return false;
        }
    }

    /// <summary>True when any cell or row currently carries a validation error.</summary>
    public bool HasValidationErrors
    {
        get
        {
            _ = _revision.Value;
            return _cellErrors.Count > 0 || _rowErrors.Count > 0;
        }
    }

    /// <summary>Total number of cells currently undergoing asynchronous validation.</summary>
    public int ValidatingCellCount
    {
        get
        {
            _ = _revision.Value;
            return _asyncValidations.Count;
        }
    }

    /// <summary>Current draft string inside the active inline cell editor.</summary>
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

    /// <summary>Currently active sort column key, or <see langword="null"/> when unsorted.</summary>
    public string? SortColumnKey => _sortColumnKey.Value;

    /// <summary>Current 3-state sort direction.</summary>
    public ArcDataGridSortDirection SortDirection => _sortDirection.Value;

    /// <summary>Total number of columns configured on this grid.</summary>
    public int ColumnCount => Columns?.Count ?? 0;

    /// <summary>Total number of active (non-deleted) ordered data rows in the current view.</summary>
    public int VisibleRowCount => BuildOrderedRows().Count;

    private bool CanFillDown
    {
        get
        {
            if (!Editable) return false;
            var r1 = _selectedRow.Value;
            var r2 = _selectionEndRow.Value;
            var c1 = _selectedCol.Value;
            var c2 = _selectionEndCol.Value;
            return r1 >= 0 && r2 >= 0 && c1 >= 0 && c2 >= 0 && Math.Abs(r2 - r1) >= 1;
        }
    }

    private string SelectionBadgeText
    {
        get
        {
            var r1 = _selectedRow.Value;
            var c1 = _selectedCol.Value;
            var r2 = _selectionEndRow.Value;
            var c2 = _selectionEndCol.Value;
            if (r1 < 0 || c1 < 0) return "No selection";
            if (r1 == r2 && c1 == c2)
            {
                return string.Format(CultureInfo.InvariantCulture, "R{0}C{1}", r1 + 1, c1 + 1);
            }
            var minR = Math.Min(r1, r2) + 1;
            var maxR = Math.Max(r1, r2) + 1;
            var minC = Math.Min(c1, c2) + 1;
            var maxC = Math.Max(c1, c2) + 1;
            return string.Format(CultureInfo.InvariantCulture, "R{0}C{1}:R{2}C{3}", minR, minC, maxR, maxC);
        }
    }

    private string ActiveErrorBannerText
    {
        get
        {
            _ = _revision.Value;
            if (_cellErrors.Count == 0 && _rowErrors.Count == 0) return string.Empty;

            var r = _selectedRow.Value;
            var c = _selectedCol.Value;
            var cols = Columns;
            var ordered = BuildOrderedRows();
            if (cols is not null && r >= 0 && r < ordered.Count && c >= 0 && c < cols.Count)
            {
                var activeErr = ResolveCellError(ordered[r].Id, cols[c].Key);
                if (!string.IsNullOrEmpty(activeErr))
                {
                    return activeErr;
                }
            }

            var summary = GetValidationSummary();
            return summary.ErrorCount > 0
                ? string.Format(CultureInfo.InvariantCulture, "{0} error(s) — click to locate", summary.ErrorCount)
                : string.Empty;
        }
    }

    private string ChangesBadgeText
    {
        get
        {
            _ = _revision.Value;
            EnsureBaselineSynced();
            var added = 0;
            var modified = 0;
            var deleted = 0;
            for (var i = 0; i < _trackedRows.Count; i++)
            {
                switch (ComputeRowState(_trackedRows[i]))
                {
                    case ArcDataGridRowState.Added: added++; break;
                    case ArcDataGridRowState.Modified: modified++; break;
                    case ArcDataGridRowState.Deleted: deleted++; break;
                }
            }

            if (added == 0 && modified == 0 && deleted == 0) return string.Empty;
            return string.Format(CultureInfo.InvariantCulture, "+{0} ~{1} -{2}", added, modified, deleted);
        }
    }

    private string ActiveCellPreview
    {
        get
        {
            _ = _revision.Value;
            var r = _selectedRow.Value;
            var c = _selectedCol.Value;
            if (r < 0 || c < 0) return string.Empty;
            return GetCellValue(r, c);
        }
    }

    private string GridSummaryText
    {
        get
        {
            _ = _revision.Value;
            var rows = BuildOrderedRows();
            var cols = Columns?.Count ?? 0;
            return string.Format(CultureInfo.InvariantCulture, "{0} rows × {1} cols", rows.Count, cols);
        }
    }

    internal ArcDataGridHeaderCellView[] HeaderCells
    {
        get
        {
            _ = _revision.Value;
            _ = _sortColumnKey.Value;
            _ = _sortDirection.Value;
            var visCols = GetEffectiveVisibleColumns(out _);
            if (visCols.Count == 0) return [];

            var sorts = GetEffectiveSortDescriptors();
            var result = new ArcDataGridHeaderCellView[visCols.Count];

            for (var i = 0; i < visCols.Count; i++)
            {
                var (col, rawIndex, pin, width) = visCols[i];
                var sortPriority = -1;
                var colSortDir = ArcDataGridSortDirection.None;
                for (var s = 0; s < sorts.Length; s++)
                {
                    if (string.Equals(sorts[s].ColumnKey, col.Key, StringComparison.Ordinal))
                    {
                        sortPriority = s + 1;
                        colSortDir = sorts[s].Direction;
                        break;
                    }
                }

                var isSorted = col.Sortable && colSortDir != ArcDataGridSortDirection.None;
                var arrow = colSortDir == ArcDataGridSortDirection.Ascending ? "▲" : "▼";
                var indicator = !col.Sortable
                    ? string.Empty
                    : isSorted
                        ? (sorts.Length > 1 ? $"{arrow}{sortPriority}" : arrow)
                        : "⇅";

                var isFiltered = false;
                for (var f = 0; f < _filters.Count; f++)
                {
                    if (string.Equals(_filters[f].ColumnKey, col.Key, StringComparison.Ordinal))
                    {
                        isFiltered = true;
                        break;
                    }
                }
                if (!isFiltered && _quickRowFilterTexts.TryGetValue(col.Key, out var qf) && !string.IsNullOrWhiteSpace(qf))
                {
                    isFiltered = true;
                }

                var alignRight = col.Align == ArcDataGridColumnAlign.Right || (col.IsEffectivelyNumeric && col.Align == ArcDataGridColumnAlign.Left);
                var alignCenter = col.Align == ArcDataGridColumnAlign.Center;

                result[i] = new ArcDataGridHeaderCellView(
                    ColIndex: rawIndex,
                    Key: col.Key,
                    Title: col.Title,
                    SortIndicator: indicator,
                    WidthPx: width,
                    Sortable: col.Sortable,
                    IsSorted: isSorted,
                    Filterable: col.Filterable,
                    IsFiltered: isFiltered,
                    Resizable: col.Resizable,
                    Pin: pin,
                    AlignRight: alignRight,
                    AlignCenter: alignCenter);
            }
            return result;
        }
    }

    internal ArcDataGridVisualRow[] VisualRows => VirtualizedBodyRows;

    /// <summary>Returns the resolved formatted cell text at ordered view coordinates.</summary>
    public string GetCellValue(int rowIndex, int colIndex)
    {
        var cols = Columns;
        var ordered = BuildOrderedRows();
        if (cols is null || rowIndex < 0 || rowIndex >= ordered.Count || colIndex < 0 || colIndex >= cols.Count)
        {
            return string.Empty;
        }
        return ResolveCellText(ordered[rowIndex], cols[colIndex].Key);
    }

    /// <summary>Returns the resolved formatted cell text for a specific <paramref name="rowId"/> and <paramref name="columnKey"/>.</summary>
    public string GetCellValue(string rowId, string columnKey)
    {
        if (string.IsNullOrEmpty(rowId) || string.IsNullOrEmpty(columnKey)) return string.Empty;
        EnsureBaselineSynced();
        if (_trackedRowById.TryGetValue(rowId, out var row) && !row.IsDeleted)
        {
            return ResolveCellText(row, columnKey);
        }
        return string.Empty;
    }

    /// <summary>Returns the resolved strongly typed <see cref="ArcDataGridCellValue"/> at ordered view coordinates.</summary>
    public ArcDataGridCellValue GetCellTypedValue(int rowIndex, int colIndex)
    {
        var cols = Columns;
        var ordered = BuildOrderedRows();
        if (cols is null || rowIndex < 0 || rowIndex >= ordered.Count || colIndex < 0 || colIndex >= cols.Count)
        {
            return ArcDataGridCellValue.Null;
        }
        return ResolveCellSlot(ordered[rowIndex], cols[colIndex].Key).Typed;
    }

    /// <summary>Returns the resolved strongly typed <see cref="ArcDataGridCellValue"/> for <paramref name="rowId"/> and <paramref name="columnKey"/>.</summary>
    public ArcDataGridCellValue GetCellTypedValue(string rowId, string columnKey)
    {
        if (string.IsNullOrEmpty(rowId) || string.IsNullOrEmpty(columnKey)) return ArcDataGridCellValue.Null;
        EnsureBaselineSynced();
        if (_trackedRowById.TryGetValue(rowId, out var row) && !row.IsDeleted)
        {
            return ResolveCellSlot(row, columnKey).Typed;
        }
        return ArcDataGridCellValue.Null;
    }

    /// <summary>Returns the active validation error message at ordered view coordinates, or <see langword="null"/> when valid.</summary>
    public string? GetCellError(int rowIndex, int colIndex)
    {
        var cols = Columns;
        var ordered = BuildOrderedRows();
        if (cols is null || rowIndex < 0 || rowIndex >= ordered.Count || colIndex < 0 || colIndex >= cols.Count)
        {
            return null;
        }
        return ResolveCellError(ordered[rowIndex].Id, cols[colIndex].Key);
    }

    /// <summary>Returns the active validation error message for <paramref name="rowId"/> and <paramref name="columnKey"/>, or <see langword="null"/>.</summary>
    public string? GetCellError(string rowId, string columnKey)
        => string.IsNullOrEmpty(rowId) || string.IsNullOrEmpty(columnKey) ? null : ResolveCellError(rowId, columnKey);

    /// <summary>True while an asynchronous validator is running for (<paramref name="rowId"/>, <paramref name="columnKey"/>).</summary>
    public bool IsCellValidating(string rowId, string columnKey)
        => !string.IsNullOrEmpty(rowId) && !string.IsNullOrEmpty(columnKey) && _asyncValidations.ContainsKey(new CellCoordKey(rowId, columnKey));

    /// <summary>Returns the row ID at <paramref name="rowIndex"/> in the currently ordered view, or <see langword="null"/>.</summary>
    public string? GetRowIdAt(int rowIndex)
    {
        var ordered = BuildOrderedRows();
        return rowIndex >= 0 && rowIndex < ordered.Count ? ordered[rowIndex].Id : null;
    }

    /// <summary>Returns the transactional <see cref="ArcDataGridRowState"/> for <paramref name="rowId"/>.</summary>
    public ArcDataGridRowState GetRowState(string rowId)
    {
        if (string.IsNullOrEmpty(rowId)) return ArcDataGridRowState.Unchanged;
        EnsureBaselineSynced();
        return _trackedRowById.TryGetValue(rowId, out var row)
            ? ComputeRowState(row)
            : ArcDataGridRowState.Unchanged;
    }

    /// <summary>Returns the transactional <see cref="ArcDataGridRowState"/> at ordered view <paramref name="rowIndex"/>.</summary>
    public ArcDataGridRowState GetRowStateAt(int rowIndex)
    {
        var ordered = BuildOrderedRows();
        return rowIndex >= 0 && rowIndex < ordered.Count
            ? ComputeRowState(ordered[rowIndex])
            : ArcDataGridRowState.Unchanged;
    }

    /// <summary>Evaluates whether the cell at (<paramref name="rowIndex"/>, <paramref name="colIndex"/>) is currently editable.</summary>
    public bool CanEditCell(int rowIndex, int colIndex)
    {
        if (!Editable) return false;
        var cols = Columns;
        var ordered = BuildOrderedRows();
        if (cols is null || rowIndex < 0 || rowIndex >= ordered.Count || colIndex < 0 || colIndex >= cols.Count)
        {
            return false;
        }
        return CanEditTrackedCell(ordered[rowIndex], rowIndex, cols[colIndex]);
    }

    /// <summary>Selects a single cell at <paramref name="row"/>, <paramref name="col"/>.</summary>
    public void SelectCell(int row, int col)
        => SelectRange(row, col, row, col);

    /// <summary>Selects a rectangular cell range from (<paramref name="startRow"/>, <paramref name="startCol"/>) to (<paramref name="endRow"/>, <paramref name="endCol"/>).</summary>
    public void SelectRange(int startRow, int startCol, int endRow, int endCol)
    {
        var ordered = BuildOrderedRows();
        var colCount = Columns?.Count ?? 0;

        if (ordered.Count == 0 || colCount == 0 || startRow < 0 || startCol < 0 || endRow < 0 || endCol < 0)
        {
            ClearSelection();
            return;
        }

        var r1 = Math.Clamp(startRow, 0, ordered.Count - 1);
        var c1 = Math.Clamp(startCol, 0, colCount - 1);
        var r2 = Math.Clamp(endRow, 0, ordered.Count - 1);
        var c2 = Math.Clamp(endCol, 0, colCount - 1);

        if (_editingRow.Peek() != r1 || _editingCol.Peek() != c1 || r1 != r2 || c1 != c2)
        {
            CancelEdit();
        }

        ReactiveScheduler.Current.Batch(() =>
        {
            _selectedRow.Value = r1;
            _selectedCol.Value = c1;
            _selectionEndRow.Value = r2;
            _selectionEndCol.Value = c2;
        });

        OnSelectionChanged?.Invoke(r1, c1, r2, c2);
    }

    /// <summary>Clears any active cell/range selection and cancels inline editing.</summary>
    public void ClearSelection()
    {
        CancelEdit();
        ReactiveScheduler.Current.Batch(() =>
        {
            _selectedRow.Value = -1;
            _selectedCol.Value = -1;
            _selectionEndRow.Value = -1;
            _selectionEndCol.Value = -1;
        });
        OnSelectionChanged?.Invoke(-1, -1, -1, -1);
    }

    /// <summary>Opens the inline cell editor for (<paramref name="rowId"/>, <paramref name="columnKey"/>) in the current ordered view.</summary>
    public bool BeginEditByKey(string rowId, string columnKey)
    {
        var cols = Columns;
        var ordered = BuildOrderedRows();
        if (cols is null || string.IsNullOrEmpty(rowId) || string.IsNullOrEmpty(columnKey)) return false;

        var rIdx = -1;
        for (var r = 0; r < ordered.Count; r++)
        {
            if (string.Equals(ordered[r].Id, rowId, StringComparison.Ordinal))
            {
                rIdx = r;
                break;
            }
        }

        var cIdx = FindColumnIndex(cols, columnKey);
        if (rIdx < 0 || cIdx < 0) return false;
        BeginEdit(rIdx, cIdx);
        return IsEditing && _editingRow.Peek() == rIdx && _editingCol.Peek() == cIdx;
    }

    /// <summary>Opens the inline cell editor for (<paramref name="row"/>, <paramref name="col"/>) when editable.</summary>
    public void BeginEdit(int row, int col)
    {
        if (!Editable) return;
        var cols = Columns;
        var ordered = BuildOrderedRows();
        if (cols is null || row < 0 || row >= ordered.Count || col < 0 || col >= cols.Count) return;

        var targetRow = ordered[row];
        var targetCol = cols[col];
        if (!CanEditTrackedCell(targetRow, row, targetCol)) return;

        if (targetCol.DataType == ArcDataGridColumnDataType.Boolean && targetCol.EditorFactory is null)
        {
            _ = ToggleBooleanCell(row, col);
            return;
        }

        var slot = ResolveCellSlot(targetRow, targetCol.Key);
        var initialDraft = ArcDataGridValueParser.FormatForEdit(targetCol, slot.Typed, slot.Text, Culture);

        _editorModel.IsMultiline = targetCol.DataType == ArcDataGridColumnDataType.Multiline;
        _editorModel.MaxLength = targetCol.MaxInputLength;
        _editorModel.SetText(initialDraft, recordUndo: false);

        _editingRowId = targetRow.Id;
        _editingColumnKey = targetCol.Key;
        _activeCustomEditor = targetCol.EditorFactory?.Invoke(new ArcDataGridEditorRenderContext(
            RowId: targetRow.Id,
            RowIndex: row,
            ColumnIndex: col,
            Column: targetCol,
            CurrentTypedValue: slot.Typed,
            InitialDraft: initialDraft,
            CommitText: CommitEdit,
            CommitTyped: CommitTypedEdit,
            Cancel: CancelEdit));

        var selectionChanged = _selectedRow.Peek() != row
            || _selectedCol.Peek() != col
            || _selectionEndRow.Peek() != row
            || _selectionEndCol.Peek() != col;

        _pendingFocusEditor = _activeCustomEditor is null;
        ReactiveScheduler.Current.Batch(() =>
        {
            _selectedRow.Value = row;
            _selectedCol.Value = col;
            _selectionEndRow.Value = row;
            _selectionEndCol.Value = col;
            _editDraft.Value = initialDraft;
            _editingRow.Value = row;
            _editingCol.Value = col;
        });

        if (selectionChanged)
        {
            OnSelectionChanged?.Invoke(row, col, row, col);
        }

        if (_pendingFocusEditor && !_editorInputNode.IsNone && MountedArena is { } arena && arena.IsAlive(_editorInputNode))
        {
            _pendingFocusEditor = false;
            FocusEditorInput();
        }
    }

    /// <summary>Commits <paramref name="value"/> to the currently edited cell, validating before write.</summary>
    public void CommitEdit(string value)
        => _ = TryCommitEditCore(value, restoreFocus: true, closeOnValidationFailure: !KeepEditorOpenOnInvalidCommit);

    /// <summary>Commits the active <see cref="EditDraft"/> to the currently edited cell.</summary>
    public void CommitEdit() => CommitEdit(_editDraft.Peek());

    /// <summary>Attempts to parse, validate, and commit <paramref name="value"/> to the active edited cell.</summary>
    public bool TryCommitEdit(string value, out ArcValidationResult validationResult)
        => TryCommitEditCore(value, restoreFocus: true, closeOnValidationFailure: !KeepEditorOpenOnInvalidCommit, out validationResult);

    /// <summary>Commits a strongly typed <see cref="ArcDataGridCellValue"/> to the active edited cell.</summary>
    public void CommitTypedEdit(ArcDataGridCellValue value)
        => _ = TryCommitTypedEdit(value, out _);

    /// <summary>Attempts to validate and commit a strongly typed <see cref="ArcDataGridCellValue"/> to the active edited cell.</summary>
    public bool TryCommitTypedEdit(ArcDataGridCellValue value, out ArcValidationResult validationResult)
        => TryCommitTypedEditCore(value, restoreFocus: true, closeOnValidationFailure: !KeepEditorOpenOnInvalidCommit, out validationResult);

    /// <summary>
    /// Programmatically sets and validates a strongly typed cell value on (<paramref name="rowId"/>, <paramref name="columnKey"/>),
    /// recording an Undo entry when <paramref name="recordUndo"/> is <see langword="true"/>.
    /// </summary>
    public bool SetCellTypedValue(
        string rowId,
        string columnKey,
        ArcDataGridCellValue value,
        out ArcValidationResult validationResult,
        bool recordUndo = true)
    {
        EnsureBaselineSynced();
        var cols = Columns;
        if (cols is null || string.IsNullOrEmpty(rowId) || !_trackedRowById.TryGetValue(rowId, out var row) || row.IsDeleted)
        {
            validationResult = ArcValidationResult.Error("Target row does not exist.");
            return false;
        }

        var colIndex = FindColumnIndex(cols, columnKey);
        if (colIndex < 0)
        {
            validationResult = ArcValidationResult.Error($"Column '{columnKey}' does not exist.");
            return false;
        }

        var ordered = BuildOrderedRows();
        var rowIndex = ordered.IndexOf(row);
        var col = cols[colIndex];
        if (!CanEditTrackedCell(row, Math.Max(0, rowIndex), col))
        {
            validationResult = ArcValidationResult.Error($"Cell '{col.Title}' is read-only.");
            return false;
        }

        if (!ArcDataGridValueParser.TryCoerceTypedValue(col, in value, Culture, out var normalized, out var formatted, out var parseErr))
        {
            RecordValidationFailure(row, Math.Max(0, rowIndex), col, colIndex, parseErr ?? "Invalid value.");
            validationResult = ArcValidationResult.Error(parseErr ?? "Invalid value.");
            return false;
        }

        return ApplyValidatedSingleCellCommit(
            row,
            Math.Max(0, rowIndex),
            col,
            colIndex,
            normalized,
            formatted,
            recordUndo,
            out validationResult);
    }

    /// <summary>Cancels inline editing without modifying the cell value.</summary>
    public void CancelEdit() => CancelEditCore(restoreFocus: true);

    private bool TryCommitEditCore(string value, bool restoreFocus, bool closeOnValidationFailure)
        => TryCommitEditCore(value, restoreFocus, closeOnValidationFailure, out _);

    private bool TryCommitEditCore(
        string value,
        bool restoreFocus,
        bool closeOnValidationFailure,
        out ArcValidationResult validationResult)
    {
        var editRow = _editingRow.Peek();
        var editCol = _editingCol.Peek();
        if (editRow < 0 || editCol < 0)
        {
            validationResult = ArcValidationResult.Ok;
            return false;
        }

        var cols = Columns;
        var ordered = BuildOrderedRows();
        if (cols is null || editRow >= ordered.Count || editCol >= cols.Count)
        {
            CancelEditCore(restoreFocus);
            validationResult = ArcValidationResult.Error("Editing coordinates out of bounds.");
            return false;
        }

        var targetRow = !string.IsNullOrEmpty(_editingRowId) && _trackedRowById.TryGetValue(_editingRowId, out var byId) && !byId.IsDeleted
            ? byId
            : ordered[editRow];
        var targetCol = !string.IsNullOrEmpty(_editingColumnKey) && FindColumnIndex(cols, _editingColumnKey) is >= 0 and var byKeyIdx
            ? cols[byKeyIdx]
            : cols[editCol];

        var actualRowIndex = ordered.IndexOf(targetRow);
        if (actualRowIndex < 0) actualRowIndex = editRow;
        var actualColIndex = FindColumnIndex(cols, targetCol.Key);
        if (actualColIndex < 0) actualColIndex = editCol;

        if (!CanEditTrackedCell(targetRow, actualRowIndex, targetCol))
        {
            CancelEditCore(restoreFocus);
            validationResult = ArcValidationResult.Error($"Column '{targetCol.Title}' is read-only.");
            return false;
        }

        var nextRaw = value ?? string.Empty;
        if (!ArcDataGridValueParser.TryParseDisplayOrInput(targetCol, nextRaw, Culture, out var parsedTyped, out var formattedText, out var parseError))
        {
            _editDraft.Value = nextRaw;
            RecordValidationFailure(targetRow, actualRowIndex, targetCol, actualColIndex, parseError ?? "Invalid value.");
            if (closeOnValidationFailure)
            {
                CloseEditorStateOnly(restoreFocus);
            }
            validationResult = ArcValidationResult.Error(parseError ?? "Invalid value.");
            return false;
        }

        var committed = ApplyValidatedSingleCellCommit(
            targetRow,
            actualRowIndex,
            targetCol,
            actualColIndex,
            parsedTyped,
            formattedText,
            recordUndo: true,
            out validationResult);

        if (!committed)
        {
            _editDraft.Value = nextRaw;
            if (closeOnValidationFailure)
            {
                CloseEditorStateOnly(restoreFocus);
            }
            return false;
        }

        CloseEditorStateOnly(restoreFocus);
        return true;
    }

    private bool TryCommitTypedEditCore(
        ArcDataGridCellValue value,
        bool restoreFocus,
        bool closeOnValidationFailure,
        out ArcValidationResult validationResult)
    {
        var editRow = _editingRow.Peek();
        var editCol = _editingCol.Peek();
        var cols = Columns;
        var ordered = BuildOrderedRows();
        if (editRow < 0 || editCol < 0 || cols is null || editRow >= ordered.Count || editCol >= cols.Count)
        {
            validationResult = ArcValidationResult.Error("No active cell edit session.");
            return false;
        }

        var targetRow = !string.IsNullOrEmpty(_editingRowId) && _trackedRowById.TryGetValue(_editingRowId, out var byId) && !byId.IsDeleted
            ? byId
            : ordered[editRow];
        var targetCol = cols[editCol];
        var actualRowIndex = Math.Max(0, ordered.IndexOf(targetRow));

        if (!CanEditTrackedCell(targetRow, actualRowIndex, targetCol))
        {
            CancelEditCore(restoreFocus);
            validationResult = ArcValidationResult.Error($"Column '{targetCol.Title}' is read-only.");
            return false;
        }

        if (!ArcDataGridValueParser.TryCoerceTypedValue(targetCol, in value, Culture, out var parsedTyped, out var formattedText, out var parseError))
        {
            RecordValidationFailure(targetRow, actualRowIndex, targetCol, editCol, parseError ?? "Invalid value.");
            if (closeOnValidationFailure)
            {
                CloseEditorStateOnly(restoreFocus);
            }
            validationResult = ArcValidationResult.Error(parseError ?? "Invalid value.");
            return false;
        }

        var committed = ApplyValidatedSingleCellCommit(
            targetRow,
            actualRowIndex,
            targetCol,
            editCol,
            parsedTyped,
            formattedText,
            recordUndo: true,
            out validationResult);

        if (!committed)
        {
            if (closeOnValidationFailure)
            {
                CloseEditorStateOnly(restoreFocus);
            }
            return false;
        }

        CloseEditorStateOnly(restoreFocus);
        return true;
    }

    private void CloseEditorStateOnly(bool restoreFocus)
    {
        _pendingFocusEditor = false;
        _editingRowId = null;
        _editingColumnKey = null;
        _activeCustomEditor = null;
        ClearEditorCaretState();
        _editorModel.IsMultiline = false;
        _editorModel.MaxLength = null;
        _editorModel.SetText(string.Empty, recordUndo: false);
        ReactiveScheduler.Current.Batch(() =>
        {
            _editingRow.Value = -1;
            _editingCol.Value = -1;
            _editDraft.Value = string.Empty;
            _revision.Value = _revision.Peek() + 1;
        });
        if (restoreFocus)
        {
            RestoreGridFocus();
        }
    }

    private void CancelEditCore(bool restoreFocus)
    {
        if (_editingRow.Peek() < 0 && _editingCol.Peek() < 0) return;
        CloseEditorStateOnly(restoreFocus);
    }

    // ═══════════════════════════════════════════════════════════════════════════
    // TRANSACTIONAL ROW CRUD, SNAPSHOTS, ACCEPT / REJECT & UNDO / REDO
    // ═══════════════════════════════════════════════════════════════════════════

    /// <summary>Appends a new row initialized with column default values (or <paramref name="typedValues"/>) and marks it <see cref="ArcDataGridRowState.Added"/>.</summary>
    public ArcDataGridRow AddRow(string? id = null, IReadOnlyDictionary<string, ArcDataGridCellValue>? typedValues = null)
        => InsertRow(VisibleRowCount, id, typedValues);

    /// <summary>Appends an explicit <see cref="ArcDataGridRow"/> and marks it <see cref="ArcDataGridRowState.Added"/>.</summary>
    public ArcDataGridRow AddRow(ArcDataGridRow row)
        => InsertRow(VisibleRowCount, row);

    /// <summary>Inserts a new row at <paramref name="index"/> in the active row list and marks it <see cref="ArcDataGridRowState.Added"/>.</summary>
    public ArcDataGridRow InsertRow(int index, string? id = null, IReadOnlyDictionary<string, ArcDataGridCellValue>? typedValues = null)
    {
        EnsureBaselineSynced();
        var rowId = string.IsNullOrWhiteSpace(id) ? GenerateUniqueRowId() : EnsureUniqueRowId(id.Trim());
        var cols = Columns;
        var currentSlots = new Dictionary<string, CellValueSlot>(cols?.Count ?? 4, StringComparer.Ordinal);

        if (cols is not null)
        {
            for (var c = 0; c < cols.Count; c++)
            {
                var col = cols[c];
                ArcDataGridCellValue seed = ArcDataGridCellValue.Null;
                if (typedValues is not null && typedValues.TryGetValue(col.Key, out var supplied))
                {
                    seed = supplied;
                }
                else if (col.DefaultValue is { } def)
                {
                    seed = def;
                }

                if (!seed.IsNull && ArcDataGridValueParser.TryCoerceTypedValue(col, in seed, Culture, out var norm, out var fmt, out _))
                {
                    currentSlots[col.Key] = new CellValueSlot(norm, fmt);
                }
                else
                {
                    currentSlots[col.Key] = new CellValueSlot(ArcDataGridCellValue.Null, string.Empty);
                }
            }
        }
        else if (typedValues is not null)
        {
            foreach (var kv in typedValues)
            {
                currentSlots[kv.Key] = new CellValueSlot(kv.Value, kv.Value.ToInvariantString());
            }
        }

        var tracked = new TrackedRow(
            rowId,
            isAdded: true,
            isDeleted: false,
            original: new Dictionary<string, CellValueSlot>(StringComparer.Ordinal),
            current: currentSlots);

        InsertTrackedRowWithUndo(index, tracked);
        return ExportRowSnapshot(tracked);
    }

    /// <summary>Inserts an explicit <see cref="ArcDataGridRow"/> at <paramref name="index"/> and marks it <see cref="ArcDataGridRowState.Added"/>.</summary>
    public ArcDataGridRow InsertRow(int index, ArcDataGridRow row)
    {
        ArgumentNullException.ThrowIfNull(row);
        EnsureBaselineSynced();
        var rowId = string.IsNullOrWhiteSpace(row.Id) ? GenerateUniqueRowId() : EnsureUniqueRowId(row.Id);
        var current = BuildRowSlotsFromSource(row);
        var tracked = new TrackedRow(
            rowId,
            isAdded: true,
            isDeleted: false,
            original: new Dictionary<string, CellValueSlot>(StringComparer.Ordinal),
            current: current);

        InsertTrackedRowWithUndo(index, tracked);
        return ExportRowSnapshot(tracked);
    }

    /// <summary>Duplicates the row at ordered view <paramref name="rowIndex"/> immediately below it as an <see cref="ArcDataGridRowState.Added"/> row.</summary>
    public ArcDataGridRow? DuplicateRow(int rowIndex, string? newId = null)
    {
        var ordered = BuildOrderedRows();
        if (rowIndex < 0 || rowIndex >= ordered.Count) return null;
        return DuplicateTrackedRow(ordered[rowIndex], newId);
    }

    /// <summary>Duplicates the row identified by <paramref name="rowId"/> immediately after it as an <see cref="ArcDataGridRowState.Added"/> row.</summary>
    public ArcDataGridRow? DuplicateRowById(string rowId, string? newId = null)
    {
        if (string.IsNullOrEmpty(rowId)) return null;
        EnsureBaselineSynced();
        return _trackedRowById.TryGetValue(rowId, out var src) && !src.IsDeleted
            ? DuplicateTrackedRow(src, newId)
            : null;
    }

    /// <summary>
    /// Removes the row at ordered view <paramref name="rowIndex"/>. Existing baseline rows transition to
    /// <see cref="ArcDataGridRowState.Deleted"/>; uncommitted <see cref="ArcDataGridRowState.Added"/> rows are removed cleanly.
    /// </summary>
    public bool RemoveRow(int rowIndex)
    {
        var ordered = BuildOrderedRows();
        if (rowIndex < 0 || rowIndex >= ordered.Count) return false;
        return RemoveRowById(ordered[rowIndex].Id);
    }

    /// <summary>Removes the row identified by <paramref name="rowId"/> with full Undo/Redo and transactional snapshot support.</summary>
    public bool RemoveRowById(string rowId)
    {
        if (string.IsNullOrEmpty(rowId)) return false;
        EnsureBaselineSynced();
        if (!_trackedRowById.TryGetValue(rowId, out var target) || target.IsDeleted)
        {
            return false;
        }

        CancelEdit();
        CancelRowAsyncValidations(rowId);
        var before = SnapshotTrackedRows();

        var wasAdded = target.IsAdded;
        if (wasAdded)
        {
            _trackedRows.Remove(target);
            _trackedRowById.Remove(rowId);
        }
        else
        {
            target.IsDeleted = true;
        }

        ClearRowValidationErrors(rowId);
        var after = SnapshotTrackedRows();
        PushHistory(new RowSnapshotHistoryAction(before, after));

        SyncExternalRowsAndClampSelection();
        if (!wasAdded)
        {
            OnRowStateChanged?.Invoke(rowId, ArcDataGridRowState.Deleted);
        }
        NotifyChangesUpdated();
        return true;
    }

    /// <summary>Removes all rows spanned by the active selection range as a single atomic Undo step.</summary>
    public int RemoveSelectedRows()
    {
        if (!Editable) return 0;
        var ordered = BuildOrderedRows();
        var r1 = _selectedRow.Peek();
        var r2 = _selectionEndRow.Peek();
        if (ordered.Count == 0 || r1 < 0 || r2 < 0) return 0;

        var minR = Math.Clamp(Math.Min(r1, r2), 0, ordered.Count - 1);
        var maxR = Math.Clamp(Math.Max(r1, r2), 0, ordered.Count - 1);

        CancelEdit();
        var before = SnapshotTrackedRows();
        var removedIds = new List<(string Id, bool WasAdded)>(maxR - minR + 1);

        for (var r = minR; r <= maxR; r++)
        {
            var row = ordered[r];
            CancelRowAsyncValidations(row.Id);
            ClearRowValidationErrors(row.Id);
            if (row.IsAdded)
            {
                _trackedRows.Remove(row);
                _trackedRowById.Remove(row.Id);
                removedIds.Add((row.Id, true));
            }
            else if (!row.IsDeleted)
            {
                row.IsDeleted = true;
                removedIds.Add((row.Id, false));
            }
        }

        if (removedIds.Count == 0) return 0;

        var after = SnapshotTrackedRows();
        PushHistory(new RowSnapshotHistoryAction(before, after));
        SyncExternalRowsAndClampSelection();

        for (var i = 0; i < removedIds.Count; i++)
        {
            if (!removedIds[i].WasAdded)
            {
                OnRowStateChanged?.Invoke(removedIds[i].Id, ArcDataGridRowState.Deleted);
            }
        }
        NotifyChangesUpdated();
        return removedIds.Count;
    }

    /// <summary>Returns an immutable snapshot of all Added, Modified, and Deleted rows with original and current values.</summary>
    public ArcDataGridChangeSet GetChanges()
    {
        EnsureBaselineSynced();
        var all = new List<ArcDataGridRowChange>();
        var added = new List<ArcDataGridRowChange>();
        var modified = new List<ArcDataGridRowChange>();
        var deleted = new List<ArcDataGridRowChange>();
        var cols = Columns;

        for (var i = 0; i < _trackedRows.Count; i++)
        {
            var row = _trackedRows[i];
            var state = ComputeRowState(row);
            if (state == ArcDataGridRowState.Unchanged) continue;

            var origText = new Dictionary<string, string>(row.Original.Count, StringComparer.Ordinal);
            var origTyped = new Dictionary<string, ArcDataGridCellValue>(row.Original.Count, StringComparer.Ordinal);
            foreach (var kv in row.Original)
            {
                origText[kv.Key] = kv.Value.Text;
                origTyped[kv.Key] = kv.Value.Typed;
            }

            var curText = new Dictionary<string, string>(row.Current.Count, StringComparer.Ordinal);
            var curTyped = new Dictionary<string, ArcDataGridCellValue>(row.Current.Count, StringComparer.Ordinal);
            foreach (var kv in row.Current)
            {
                curText[kv.Key] = kv.Value.Text;
                curTyped[kv.Key] = kv.Value.Typed;
            }

            var diffCols = ComputeModifiedColumns(row, cols);
            var change = new ArcDataGridRowChange(
                RowId: row.Id,
                State: state,
                OriginalCells: origText,
                CurrentCells: curText,
                OriginalTypedCells: origTyped,
                CurrentTypedCells: curTyped,
                ModifiedColumns: diffCols);

            all.Add(change);
            switch (state)
            {
                case ArcDataGridRowState.Added: added.Add(change); break;
                case ArcDataGridRowState.Modified: modified.Add(change); break;
                case ArcDataGridRowState.Deleted: deleted.Add(change); break;
            }
        }

        return new ArcDataGridChangeSet(all, added, modified, deleted);
    }

    /// <summary>
    /// Commits all pending Added, Modified, and Deleted row changes as the new baseline snapshot,
    /// purging deleted rows and clearing Undo/Redo history.
    /// </summary>
    public void AcceptChanges()
    {
        EnsureBaselineSynced();
        CancelEdit();
        CancelAllAsyncValidations();

        for (var i = _trackedRows.Count - 1; i >= 0; i--)
        {
            var row = _trackedRows[i];
            if (row.IsDeleted)
            {
                _trackedRows.RemoveAt(i);
                _trackedRowById.Remove(row.Id);
                continue;
            }

            var prevState = ComputeRowState(row);
            row.IsAdded = false;
            row.Original.Clear();
            foreach (var kv in row.Current)
            {
                row.Original[kv.Key] = kv.Value;
            }

            if (prevState != ArcDataGridRowState.Unchanged)
            {
                OnRowStateChanged?.Invoke(row.Id, ArcDataGridRowState.Unchanged);
            }
        }

        _cellErrors.Clear();
        _rowErrors.Clear();
        ClearHistory();
        SyncExternalRowsAndClampSelection();
        NotifyChangesUpdated();
    }

    /// <summary>
    /// Rolls back all uncommitted Added, Modified, and Deleted changes to the last accepted baseline,
    /// clearing validation errors and Undo/Redo history.
    /// </summary>
    public void RejectChanges()
    {
        EnsureBaselineSynced();
        CancelEdit();
        CancelAllAsyncValidations();

        for (var i = _trackedRows.Count - 1; i >= 0; i--)
        {
            var row = _trackedRows[i];
            var prevState = ComputeRowState(row);
            if (row.IsAdded)
            {
                _trackedRows.RemoveAt(i);
                _trackedRowById.Remove(row.Id);
                continue;
            }

            row.IsDeleted = false;
            row.Current.Clear();
            foreach (var kv in row.Original)
            {
                row.Current[kv.Key] = kv.Value;
            }

            if (prevState != ArcDataGridRowState.Unchanged)
            {
                OnRowStateChanged?.Invoke(row.Id, ArcDataGridRowState.Unchanged);
            }
        }

        _cellErrors.Clear();
        _rowErrors.Clear();
        ClearHistory();
        SyncExternalRowsAndClampSelection();
        NotifyChangesUpdated();
    }

    /// <summary>Rolls back uncommitted changes on a single row identified by <paramref name="rowId"/>.</summary>
    public bool RejectRowChanges(string rowId)
    {
        if (string.IsNullOrEmpty(rowId)) return false;
        EnsureBaselineSynced();
        if (!_trackedRowById.TryGetValue(rowId, out var row)) return false;

        var prevState = ComputeRowState(row);
        if (prevState == ArcDataGridRowState.Unchanged) return false;

        CancelEdit();
        CancelRowAsyncValidations(rowId);
        ClearRowValidationErrors(rowId);

        if (row.IsAdded)
        {
            _trackedRows.Remove(row);
            _trackedRowById.Remove(rowId);
        }
        else
        {
            row.IsDeleted = false;
            row.Current.Clear();
            foreach (var kv in row.Original)
            {
                row.Current[kv.Key] = kv.Value;
            }
            OnRowStateChanged?.Invoke(rowId, ArcDataGridRowState.Unchanged);
        }

        SyncExternalRowsAndClampSelection();
        NotifyChangesUpdated();
        return true;
    }

    /// <summary>Undoes the most recent atomic cell edit, range fill, multi-cell paste, or row CRUD mutation.</summary>
    public bool Undo()
    {
        EnsureBaselineSynced();
        if (_undoStack.Count == 0) return false;
        CancelEdit();

        var lastIdx = _undoStack.Count - 1;
        var action = _undoStack[lastIdx];
        _undoStack.RemoveAt(lastIdx);
        action.Undo(this);
        _redoStack.Add(action);

        SyncExternalRowsAndClampSelection();
        NotifyChangesUpdated();
        return true;
    }

    /// <summary>Reapplies the most recently undone atomic mutation.</summary>
    public bool Redo()
    {
        EnsureBaselineSynced();
        if (_redoStack.Count == 0) return false;
        CancelEdit();

        var lastIdx = _redoStack.Count - 1;
        var action = _redoStack[lastIdx];
        _redoStack.RemoveAt(lastIdx);
        action.Redo(this);
        _undoStack.Add(action);

        SyncExternalRowsAndClampSelection();
        NotifyChangesUpdated();
        return true;
    }

    /// <summary>Clears both Undo and Redo stacks without modifying data.</summary>
    public void ClearHistory()
    {
        if (_undoStack.Count == 0 && _redoStack.Count == 0) return;
        _undoStack.Clear();
        _redoStack.Clear();
        _revision.Value = _revision.Peek() + 1;
    }

    // ═══════════════════════════════════════════════════════════════════════════
    // FULL-GRID VALIDATION SUMMARY & FIRST-ERROR NAVIGATION
    // ═══════════════════════════════════════════════════════════════════════════

    /// <summary>Clears all active validation errors across the grid.</summary>
    public void ClearValidationErrors()
    {
        if (_cellErrors.Count == 0 && _rowErrors.Count == 0) return;
        _cellErrors.Clear();
        _rowErrors.Clear();
        _revision.Value = _revision.Peek() + 1;
    }

    /// <summary>
    /// Validates every non-deleted row across all columns and <see cref="RowValidators"/>,
    /// updating cell error states and returning a complete pre-save <see cref="ArcDataGridValidationSummary"/>.
    /// </summary>
    public ArcDataGridValidationSummary ValidateAll()
    {
        EnsureBaselineSynced();
        _cellErrors.Clear();
        _rowErrors.Clear();

        var cols = Columns;
        var ordered = BuildOrderedRows();
        if (cols is null || cols.Count == 0 || ordered.Count == 0)
        {
            _revision.Value = _revision.Peek() + 1;
            return new ArcDataGridValidationSummary(true, []);
        }

        for (var r = 0; r < ordered.Count; r++)
        {
            var row = ordered[r];
            BuildRowMaps(row, cols, out var typedMap, out var textMap);

            for (var c = 0; c < cols.Count; c++)
            {
                var col = cols[c];
                var slot = ResolveCellSlot(row, col.Key);

                if (!col.Nullable && (slot.Typed.IsNull || (col.DataType is ArcDataGridColumnDataType.Text or ArcDataGridColumnDataType.Multiline && string.IsNullOrWhiteSpace(slot.Text))))
                {
                    _cellErrors[new CellCoordKey(row.Id, col.Key)] = $"{col.Title} is required.";
                    continue;
                }

                if (col.ValidationRules is { Count: > 0 } rules)
                {
                    var ctx = new ArcDataGridCellValidationContext(row.Id, r, col, slot.Typed, slot.Text, typedMap, textMap);
                    for (var i = 0; i < rules.Count; i++)
                    {
                        var res = rules[i].Evaluate(in ctx);
                        if (!res.IsValid || res.Status == ArcStatus.Danger)
                        {
                            _cellErrors[new CellCoordKey(row.Id, col.Key)] = res.Message ?? $"{col.Title} is invalid.";
                            break;
                        }
                    }
                }
            }

            EvaluateRowRulesIntoStore(row.Id, r, cols, typedMap, textMap);
        }

        _revision.Value = _revision.Peek() + 1;
        return GetValidationSummary();
    }

    /// <summary>Runs <see cref="ValidateAll"/> plus all column <see cref="ArcDataGridColumn.AsyncValidator"/> delegates.</summary>
    public async Task<ArcDataGridValidationSummary> ValidateAllAsync(CancellationToken cancellationToken = default)
    {
        var syncSummary = ValidateAll();
        var cols = Columns;
        var ordered = BuildOrderedRows();
        if (cols is null || cols.Count == 0 || ordered.Count == 0)
        {
            return syncSummary;
        }

        var changed = false;
        for (var r = 0; r < ordered.Count; r++)
        {
            var row = ordered[r];
            BuildRowMaps(row, cols, out var typedMap, out var textMap);
            for (var c = 0; c < cols.Count; c++)
            {
                var col = cols[c];
                if (col.AsyncValidator is null) continue;
                var coord = new CellCoordKey(row.Id, col.Key);
                if (_cellErrors.ContainsKey(coord)) continue;

                var slot = ResolveCellSlot(row, col.Key);
                var ctx = new ArcDataGridCellValidationContext(row.Id, r, col, slot.Typed, slot.Text, typedMap, textMap);
                var res = await col.AsyncValidator(ctx, cancellationToken).ConfigureAwait(false);
                if (!res.IsValid || res.Status == ArcStatus.Danger)
                {
                    _cellErrors[coord] = res.Message ?? $"{col.Title} failed async validation.";
                    changed = true;
                }
            }
        }

        if (changed)
        {
            BumpRevisionThreadSafe();
        }
        return GetValidationSummary();
    }

    /// <summary>Returns a structured summary of all currently active validation errors ordered by visual row and column.</summary>
    public ArcDataGridValidationSummary GetValidationSummary()
    {
        EnsureBaselineSynced();
        if (_cellErrors.Count == 0 && _rowErrors.Count == 0)
        {
            return new ArcDataGridValidationSummary(true, []);
        }

        var cols = Columns;
        var ordered = BuildOrderedRows();
        var errors = new List<ArcDataGridValidationError>(_cellErrors.Count + _rowErrors.Count);

        if (cols is not null)
        {
            for (var r = 0; r < ordered.Count; r++)
            {
                var row = ordered[r];
                for (var c = 0; c < cols.Count; c++)
                {
                    var col = cols[c];
                    var msg = ResolveCellError(row.Id, col.Key);
                    if (!string.IsNullOrEmpty(msg))
                    {
                        errors.Add(new ArcDataGridValidationError(
                            RowId: row.Id,
                            RowIndex: r,
                            ColumnKey: col.Key,
                            ColumnIndex: c,
                            ColumnTitle: col.Title,
                            Message: msg,
                            Status: ArcStatus.Danger));
                    }
                }
            }
        }

        return new ArcDataGridValidationSummary(errors.Count == 0, errors);
    }

    /// <summary>
    /// Selects (and optionally opens inline editing on) the first cell currently carrying a validation error,
    /// automatically expanding its group if collapsed.
    /// </summary>
    public bool FocusFirstError(bool beginEdit = false)
    {
        var summary = GetValidationSummary();
        if (summary.Errors.Count == 0) return false;

        var first = summary.Errors[0];
        var groupKeyCol = ResolveValidGroupColumnKey();
        if (groupKeyCol is not null && _trackedRowById.TryGetValue(first.RowId, out var row))
        {
            var grp = NormalizeGroupLabel(ResolveCellText(row, groupKeyCol));
            _collapsedGroups.Remove(grp);
        }

        SelectCell(first.RowIndex, first.ColumnIndex);
        if (beginEdit && CanEditCell(first.RowIndex, first.ColumnIndex))
        {
            BeginEdit(first.RowIndex, first.ColumnIndex);
        }
        else
        {
            RestoreGridFocus();
        }
        return true;
    }

    // ═══════════════════════════════════════════════════════════════════════════
    // MULTI-CELL CLIPBOARD (TSV / CSV MATRIX COPY & PASTE) & RANGE FILL
    // ═══════════════════════════════════════════════════════════════════════════

    /// <summary>Formats the currently selected cell or rectangular range as TSV (empty string when nothing is selected).</summary>
    public string CopySelectionTsv() => FormatSelectionMatrix(asCsv: false);

    /// <summary>Formats the currently selected cell or rectangular range as RFC 4180 CSV.</summary>
    public string CopySelectionCsv() => FormatSelectionMatrix(asCsv: true);

    /// <summary>Copies the selected cell range to the ambient platform clipboard as TSV.</summary>
    public bool CopySelectionToClipboard()
    {
        var tsv = CopySelectionTsv();
        if (tsv.Length == 0) return false;
        var clipboard = ArcTextEditHelper.ResolveClipboard(MountedArena);
        if (clipboard is null) return false;
        ForgetValueTask(clipboard.SetTextAsync(tsv));
        return true;
    }

    private static void ForgetValueTask(ValueTask<bool> task)
    {
        if (!task.IsCompletedSuccessfully)
        {
            _ = ObserveValueTaskAsync(task);
        }
    }

    private static async Task ObserveValueTaskAsync(ValueTask<bool> task)
    {
        try
        {
            _ = await task.ConfigureAwait(false);
        }
        catch
        {
            // Ignore asynchronous clipboard failures in fire-and-forget shortcut path.
        }
    }

    /// <summary>Pastes TSV matrix text from the ambient platform clipboard starting at the active cell as one atomic Undo step.</summary>
    public async Task<ArcDataGridBatchEditResult> PasteFromClipboardAsync()
    {
        var clipboard = ArcTextEditHelper.ResolveClipboard(MountedArena);
        if (clipboard is null)
        {
            return new ArcDataGridBatchEditResult(0, 0, 0, []);
        }
        var text = await clipboard.GetTextAsync().ConfigureAwait(true);
        return string.IsNullOrEmpty(text)
            ? new ArcDataGridBatchEditResult(0, 0, 0, [])
            : PasteText(text);
    }

    /// <summary>
    /// Pastes a TSV or CSV matrix starting at (<paramref name="startRow"/>, <paramref name="startCol"/>) (or the active selection anchor),
    /// automatically skipping read-only cells, rejecting invalid values without writing them, and committing all valid updates
    /// as a single atomic Undo step.
    /// </summary>
    public ArcDataGridBatchEditResult PasteText(
        string delimitedText,
        int? startRow = null,
        int? startCol = null,
        char delimiter = '\t')
    {
        if (!Editable || string.IsNullOrEmpty(delimitedText))
        {
            return new ArcDataGridBatchEditResult(0, 0, 0, []);
        }

        var cols = Columns;
        var ordered = BuildOrderedRows();
        if (cols is null || cols.Count == 0 || ordered.Count == 0)
        {
            return new ArcDataGridBatchEditResult(0, 0, 0, []);
        }

        var anchorR = startRow ?? Math.Max(0, Math.Min(_selectedRow.Peek(), _selectionEndRow.Peek() >= 0 ? _selectionEndRow.Peek() : _selectedRow.Peek()));
        var anchorC = startCol ?? Math.Max(0, Math.Min(_selectedCol.Peek(), _selectionEndCol.Peek() >= 0 ? _selectionEndCol.Peek() : _selectedCol.Peek()));
        if (anchorR < 0 || anchorC < 0 || anchorR >= ordered.Count || anchorC >= cols.Count)
        {
            return new ArcDataGridBatchEditResult(0, 0, 0, []);
        }

        var matrix = ParseMatrixPreservingEmptyCells(delimitedText, delimiter);
        if (matrix.Count == 0)
        {
            return new ArcDataGridBatchEditResult(0, 0, 0, []);
        }

        CancelEdit();
        return ApplyMatrixBatchCore(ordered, cols, anchorR, anchorC, matrix);
    }

    /// <summary>
    /// Copies the top row values of the active selection range down into every subsequent row in the range,
    /// skipping read-only columns, validating values, and recording a single atomic Undo step.
    /// </summary>
    public void FillDown() => _ = FillRange(ArcDataGridFillDirection.Down);

    /// <summary>
    /// Propagates edge cells across the active rectangular selection in <paramref name="direction"/>,
    /// skipping read-only targets and committing all valid updates as one atomic Undo step.
    /// </summary>
    public ArcDataGridBatchEditResult FillRange(ArcDataGridFillDirection direction)
    {
        if (!Editable) return new ArcDataGridBatchEditResult(0, 0, 0, []);
        var cols = Columns;
        var ordered = BuildOrderedRows();
        if (cols is null || cols.Count == 0 || ordered.Count == 0)
        {
            return new ArcDataGridBatchEditResult(0, 0, 0, []);
        }

        var r1 = _selectedRow.Peek();
        var r2 = _selectionEndRow.Peek();
        var c1 = _selectedCol.Peek();
        var c2 = _selectionEndCol.Peek();
        if (r1 < 0 || r2 < 0 || c1 < 0 || c2 < 0)
        {
            return new ArcDataGridBatchEditResult(0, 0, 0, []);
        }

        var minR = Math.Clamp(Math.Min(r1, r2), 0, ordered.Count - 1);
        var maxR = Math.Clamp(Math.Max(r1, r2), 0, ordered.Count - 1);
        var minC = Math.Clamp(Math.Min(c1, c2), 0, cols.Count - 1);
        var maxC = Math.Clamp(Math.Max(c1, c2), 0, cols.Count - 1);

        if ((direction is ArcDataGridFillDirection.Down or ArcDataGridFillDirection.Up && maxR <= minR)
            || (direction is ArcDataGridFillDirection.Right or ArcDataGridFillDirection.Left && maxC <= minC))
        {
            return new ArcDataGridBatchEditResult(0, 0, 0, []);
        }

        CancelEdit();
        var height = maxR - minR + 1;
        var width = maxC - minC + 1;
        var matrix = new List<List<string>>(height);

        for (var dr = 0; dr < height; dr++)
        {
            var rowCells = new List<string>(width);
            for (var dc = 0; dc < width; dc++)
            {
                var srcR = direction switch
                {
                    ArcDataGridFillDirection.Down => minR,
                    ArcDataGridFillDirection.Up => maxR,
                    _ => minR + dr
                };
                var srcC = direction switch
                {
                    ArcDataGridFillDirection.Right => minC,
                    ArcDataGridFillDirection.Left => maxC,
                    _ => minC + dc
                };
                rowCells.Add(ResolveCellText(ordered[srcR], cols[srcC].Key));
            }
            matrix.Add(rowCells);
        }

        return ApplyMatrixBatchCore(ordered, cols, minR, minC, matrix, skipSourceEdge: direction);
    }

    // ═══════════════════════════════════════════════════════════════════════════
    // SORTING, GROUPING, REORDERING & CSV/TSV IMPORT / EXPORT
    // ═══════════════════════════════════════════════════════════════════════════

    /// <summary>
    /// Cycles sorting for <paramref name="columnKey"/> (<c>None -&gt; Ascending -&gt; Descending -&gt; None</c>),
    /// or clears sorting when <paramref name="columnKey"/> is null or empty.
    /// </summary>
    public void SortBy(string? columnKey)
    {
        if (string.IsNullOrWhiteSpace(columnKey))
        {
            CancelEdit();
            _multiSorts.Clear();
            ReactiveScheduler.Current.Batch(() =>
            {
                _sortColumnKey.Value = null;
                _sortDirection.Value = ArcDataGridSortDirection.None;
            });
            OnQueryStructureChanged();
            return;
        }

        var cols = Columns;
        if (cols is null) return;
        ArcDataGridColumn? target = null;
        for (var i = 0; i < cols.Count; i++)
        {
            if (string.Equals(cols[i].Key, columnKey, StringComparison.Ordinal))
            {
                target = cols[i];
                break;
            }
        }
        if (target is null || !target.Sortable) return;

        var curKey = _sortColumnKey.Peek();
        var curDir = _sortDirection.Peek();
        var nextDir = (_multiSorts.Count > 1 || !string.Equals(curKey, columnKey, StringComparison.Ordinal))
            ? ArcDataGridSortDirection.Ascending
            : curDir switch
            {
                ArcDataGridSortDirection.None => ArcDataGridSortDirection.Ascending,
                ArcDataGridSortDirection.Ascending => ArcDataGridSortDirection.Descending,
                _ => ArcDataGridSortDirection.None
            };

        CancelEdit();
        _multiSorts.Clear();
        if (nextDir != ArcDataGridSortDirection.None)
        {
            _multiSorts.Add(new ArcDataGridSortDescriptor(columnKey, nextDir));
        }

        ReactiveScheduler.Current.Batch(() =>
        {
            _sortColumnKey.Value = nextDir == ArcDataGridSortDirection.None ? null : columnKey;
            _sortDirection.Value = nextDir;
        });
        OnQueryStructureChanged();
    }

    /// <summary>Expands or collapses a row group when <see cref="GroupByColumnKey"/> is active.</summary>
    public void ToggleGroup(string groupKey)
    {
        if (string.IsNullOrEmpty(groupKey)) return;
        if (!_collapsedGroups.Remove(groupKey))
        {
            _collapsedGroups.Add(groupKey);
        }
        _revision.Value = _revision.Peek() + 1;
    }

    /// <summary>Reorders the column at <paramref name="fromIndex"/> to <paramref name="toIndex"/> and notifies <see cref="OnColumnsReordered"/>.</summary>
    public bool MoveColumn(int fromIndex, int toIndex)
    {
        var cols = Columns;
        if (cols is null || cols.Count < 2) return false;

        var src = Math.Clamp(fromIndex, 0, cols.Count - 1);
        var dst = Math.Clamp(toIndex, 0, cols.Count - 1);
        if (src == dst) return false;

        CancelEdit();
        var reordered = DragDropReorder.MoveItem(cols, src, dst);
        _syncedColumnsSource = reordered;
        Columns = reordered;
        _revision.Value = _revision.Peek() + 1;
        OnColumnsReordered?.Invoke(reordered);
        return true;
    }

    /// <summary>Reorders the row at <paramref name="fromIndex"/> to <paramref name="toIndex"/> (clearing active sort so manual order takes effect) and notifies <see cref="OnRowsReordered"/>.</summary>
    public bool MoveRow(int fromIndex, int toIndex)
    {
        var ordered = BuildOrderedRows();
        if (ordered.Count < 2) return false;

        var src = Math.Clamp(fromIndex, 0, ordered.Count - 1);
        var dst = Math.Clamp(toIndex, 0, ordered.Count - 1);
        if (src == dst) return false;

        CancelEdit();
        var reorderedActive = DragDropReorder.MoveItem(ordered, src, dst);

        // Rebuild _trackedRows preserving soft-deleted rows while placing active rows in the new manual order.
        var nextTracked = new List<TrackedRow>(_trackedRows.Count);
        for (var i = 0; i < reorderedActive.Length; i++)
        {
            nextTracked.Add(reorderedActive[i]);
        }
        for (var i = 0; i < _trackedRows.Count; i++)
        {
            if (_trackedRows[i].IsDeleted)
            {
                nextTracked.Add(_trackedRows[i]);
            }
        }

        _trackedRows.Clear();
        _trackedRows.AddRange(nextTracked);

        var exported = ExportActiveRowsSnapshot();
        _syncedRowsSource = exported;
        ReactiveScheduler.Current.Batch(() =>
        {
            _sortColumnKey.Value = null;
            _sortDirection.Value = ArcDataGridSortDirection.None;
            Rows = exported;
            _revision.Value = _revision.Peek() + 1;
        });
        OnRowsReordered?.Invoke(exported);
        return true;
    }

    /// <summary>
    /// Parses RFC 4180 CSV or TSV text into <see cref="Columns"/> (first row as headers when grid has no columns)
    /// and replaces/populates <see cref="Rows"/>. Returns the number of imported data rows.
    /// </summary>
    public int ImportDelimitedText(string content, char delimiter = ',')
    {
        if (string.IsNullOrWhiteSpace(content)) return 0;

        var parsedRows = ParseDelimitedLines(content, delimiter);
        if (parsedRows.Count == 0) return 0;

        var existingCols = Columns;
        IReadOnlyList<ArcDataGridColumn> targetCols;
        var dataStart = 0;

        if (existingCols is null || existingCols.Count == 0)
        {
            var header = parsedRows[0];
            var maxCols = header.Count;
            for (var r = 1; r < parsedRows.Count; r++)
            {
                if (parsedRows[r].Count > maxCols)
                {
                    maxCols = parsedRows[r].Count;
                }
            }

            var usedKeys = new HashSet<string>(maxCols, StringComparer.Ordinal);
            var createdCols = new ArcDataGridColumn[maxCols];
            for (var c = 0; c < maxCols; c++)
            {
                var rawHeader = c < header.Count ? header[c] : null;
                var title = string.IsNullOrWhiteSpace(rawHeader)
                    ? string.Create(CultureInfo.InvariantCulture, $"Col{c + 1}")
                    : rawHeader.Trim();
                var uniqueKey = AllocateUniqueColumnKey(title, usedKeys);
                createdCols[c] = new ArcDataGridColumn(uniqueKey, title);
            }
            targetCols = createdCols;
            _syncedColumnsSource = createdCols;
            Columns = createdCols;
            dataStart = 1;
        }
        else
        {
            targetCols = existingCols;
            if (parsedRows.Count > 1 && MatchesExistingHeader(parsedRows[0], existingCols))
            {
                dataStart = 1;
            }
        }

        var imported = new List<ArcDataGridRow>(Math.Max(0, parsedRows.Count - dataStart));
        for (var r = dataStart; r < parsedRows.Count; r++)
        {
            var fields = parsedRows[r];
            var cells = new Dictionary<string, string>(targetCols.Count, StringComparer.Ordinal);
            for (var c = 0; c < targetCols.Count; c++)
            {
                cells[targetCols[c].Key] = c < fields.Count ? fields[c] : string.Empty;
            }
            imported.Add(new ArcDataGridRow($"import-{r - dataStart + 1}", cells));
        }

        var nextRows = imported.ToArray();
        ResetBaselineFromSource(nextRows);
        _syncedRowsSource = nextRows;
        Rows = nextRows;
        _revision.Value = _revision.Peek() + 1;
        return nextRows.Length;
    }

    /// <summary>Exports headers and currently ordered/edited rows as RFC 4180 CSV.</summary>
    public string ExportCsv()
    {
        var cols = Columns;
        if (cols is null || cols.Count == 0) return string.Empty;

        var ordered = BuildOrderedRows();
        var sb = new StringBuilder(Math.Max(64, (ordered.Count + 1) * cols.Count * 16));

        for (var c = 0; c < cols.Count; c++)
        {
            if (c > 0) sb.Append(',');
            AppendCsvField(sb, cols[c].Title);
        }

        for (var r = 0; r < ordered.Count; r++)
        {
            sb.Append('\n');
            var row = ordered[r];
            for (var c = 0; c < cols.Count; c++)
            {
                if (c > 0) sb.Append(',');
                AppendCsvField(sb, ResolveCellText(row, cols[c].Key));
            }
        }

        return sb.ToString();
    }

    /// <summary>Exports headers and currently ordered/edited rows as tab-separated values (TSV).</summary>
    public string ExportTsv()
    {
        var cols = Columns;
        if (cols is null || cols.Count == 0) return string.Empty;

        var ordered = BuildOrderedRows();
        var sb = new StringBuilder(Math.Max(64, (ordered.Count + 1) * cols.Count * 16));

        for (var c = 0; c < cols.Count; c++)
        {
            if (c > 0) sb.Append('\t');
            AppendTsvField(sb, cols[c].Title);
        }

        for (var r = 0; r < ordered.Count; r++)
        {
            sb.Append('\n');
            var row = ordered[r];
            for (var c = 0; c < cols.Count; c++)
            {
                if (c > 0) sb.Append('\t');
                AppendTsvField(sb, ResolveCellText(row, cols[c].Key));
            }
        }

        return sb.ToString();
    }

    // ═══════════════════════════════════════════════════════════════════════════
    // LIFECYCLE, THEME & SEMANTICS
    // ═══════════════════════════════════════════════════════════════════════════

    partial void OnBuilding(ref ComponentMountContext ctx, ref DisposableBag disposables)
    {
        AttachArena(ctx.Arena);
        _mountedScheduler = ReactiveScheduler.Current;
        EnsureBaselineSynced();
        _lastGroupByColumnKey = GroupByColumnKey;
        _selectedRow.Attach(ref disposables);
        _selectedCol.Attach(ref disposables);
        _selectionEndRow.Attach(ref disposables);
        _selectionEndCol.Attach(ref disposables);
        _editingRow.Attach(ref disposables);
        _editingCol.Attach(ref disposables);
        _editDraft.Attach(ref disposables);
        _sortColumnKey.Attach(ref disposables);
        _sortDirection.Attach(ref disposables);
        _revision.Attach(ref disposables);
        _isFileDragOver.Attach(ref disposables);
        _scrollY.Attach(ref disposables);
        _scrollX.Attach(ref disposables);
        _openFilterColumnKey.Attach(ref disposables);
        _filterPopupSearch.Attach(ref disposables);
        _filterPopupValue.Attach(ref disposables);
        _filterPopupOperator.Attach(ref disposables);
        _remotePage.Attach(ref disposables);
        _remoteTotalCount.Attach(ref disposables);
        _isRemoteLoading.Attach(ref disposables);
        _remoteError.Attach(ref disposables);
    }

    partial void OnBuilt(ref ComponentMountContext ctx, NodeId rootNode, ref DisposableBag disposables)
    {
        var arena = ctx.Arena;
        var scheduler = ReactiveScheduler.Current;
        _mountedScheduler = scheduler;

        if (!_bodyScrollNode.IsNone && arena.IsAlive(_bodyScrollNode))
        {
            LayoutStyleTable.AddScrollOffsetListener(arena, _bodyScrollNode, OnBodyScrollChanged);
        }

        disposables.Add(new ReactiveEffect(() =>
        {
            _filterPopupHost.ExplicitManager = OverlayManager;
        }, scheduler));

        _filterPopupHost.Attach(
            arena,
            rootNode,
            ref disposables,
            isOpen: () => !string.IsNullOrEmpty(_openFilterColumnKey.Value),
            getPopupNode: () => _filterPopupNode,
            getAnchorNode: () => !_activeFilterAnchorNode.IsNone && arena.IsAlive(_activeFilterAnchorNode) ? _activeFilterAnchorNode : _gridNode,
            getViewportRect: () => ResolveViewportRect(default),
            refreshPopup: ApplyFilterPopupStyles,
            onDismissed: () => _openFilterColumnKey.Value = null);

        if (IsRemoteMode && _trackedRows.Count == 0)
        {
            _ = TriggerRemoteLoadCoreAsync(_remotePage.Peek());
        }

        disposables.Add(new ReactiveEffect(() =>
        {
            var nextGroupKey = GroupByColumnKey;
            var groupChanged = !string.Equals(nextGroupKey, _lastGroupByColumnKey, StringComparison.Ordinal);
            if (groupChanged)
            {
                _lastGroupByColumnKey = nextGroupKey;
                _collapsedGroups.Clear();
            }

            var nextCols = Columns;
            var colsChanged = !ReferenceEquals(nextCols, _syncedColumnsSource);
            var nextRows = Rows;
            if (!ReferenceEquals(nextRows, _syncedRowsSource))
            {
                ResetBaselineFromSource(nextRows);
                _syncedRowsSource = nextRows;
                _syncedColumnsSource = nextCols;
                PruneCollapsedGroups();
                CancelEdit();
                _revision.Value = _revision.Peek() + 1;
            }
            else if (colsChanged)
            {
                _syncedColumnsSource = nextCols;
                ReformatTrackedRowsForColumns(nextCols);
                _revision.Value = _revision.Peek() + 1;
            }
            else if (groupChanged)
            {
                _revision.Value = _revision.Peek() + 1;
            }
        }, scheduler));

        disposables.Add(new ActionDisposable(() =>
        {
            if (!_bodyScrollNode.IsNone && arena.IsAlive(_bodyScrollNode))
            {
                LayoutStyleTable.RemoveScrollOffsetListener(arena, _bodyScrollNode, OnBodyScrollChanged);
            }
            CancelRemoteLoad(incrementVersion: true);
            ClearAllLazyDetails();
            CancelAllAsyncValidations();
            _cellTemplateCache.Clear();
            _headerNodesByKey.Clear();
            _activeCustomEditor = null;
            _mountedScheduler = null;
            ClearEditorCaretState();
        }));

        disposables.Add(new ReactiveEffect(() =>
        {
            _ = Columns;
            _ = Rows;
            _ = GroupByColumnKey;
            _ = Compact;
            _ = _selectedRow.Value;
            _ = _selectedCol.Value;
            _ = _selectionEndRow.Value;
            _ = _selectionEndCol.Value;
            _ = _revision.Value;
            SyncSemantics(arena, rootNode);
        }, scheduler));

        BindConfigThemeIfPresent(arena, rootNode, ref disposables);
    }

    protected override void RegisterOwnStyleSheet(
        NodeArena arena,
        in ResolvedTheme theme,
        StyleSheetCache cache,
        ArcConfigProvider? config)
    {
        var global = ResolveArcToken(in theme, config, out var patchHash);
        var token = ArcDataGridToken.FromGlobal(in global);
        ActiveStyleSheet = RegisterGeneratedStyleSheet(arena, in theme, in token, cache, patchHash);
        _filterPopupHost.RefreshTheme(arena, (a, popup) =>
        {
            ApplyExtendedLayoutTree(a, popup, in token);
            StyleResolver.ResolveTree(a, popup);
        });
    }

    protected override void SyncSemantics(NodeArena arena, NodeId rootNode)
    {
        var rowCount = BuildOrderedRows().Count;
        var colCount = Columns?.Count ?? 0;
        var value = string.Format(
            CultureInfo.InvariantCulture,
            "{0} rows, {1} columns, {2}",
            rowCount,
            colCount,
            SelectionBadgeText);
        ApplyRootSemantics(arena, rootNode, role: SemanticsRole.List, name: "Data Grid", value: value, isFocusable: true);
    }

    // ═══════════════════════════════════════════════════════════════════════════
    // INTERACTION HANDLERS
    // ═══════════════════════════════════════════════════════════════════════════

    private void HandleUndoClick() => _ = Undo();

    private void HandleRedoClick() => _ = Redo();

    private void HandleFocusFirstErrorClick() => _ = FocusFirstError();

    private void HandleCellClick(RoutedEvent evt, int rowIndex, int colIndex)
    {
        var isShift = (evt.Modifiers & KeyModifiers.Shift) != 0;
        if (isShift && _selectedRow.Peek() >= 0 && _selectedCol.Peek() >= 0)
        {
            SelectRange(_selectedRow.Peek(), _selectedCol.Peek(), rowIndex, colIndex);
        }
        else
        {
            SelectCell(rowIndex, colIndex);
        }
    }

    private void HandleBooleanToggleClick(RoutedEvent evt, int rowIndex, int colIndex)
    {
        evt.StopPropagation();
        SelectCell(rowIndex, colIndex);
        _ = ToggleBooleanCell(rowIndex, colIndex);
    }

    private bool ToggleBooleanCell(int rowIndex, int colIndex)
    {
        var cols = Columns;
        var ordered = BuildOrderedRows();
        if (cols is null || rowIndex < 0 || rowIndex >= ordered.Count || colIndex < 0 || colIndex >= cols.Count)
        {
            return false;
        }

        var row = ordered[rowIndex];
        var col = cols[colIndex];
        if (col.DataType != ArcDataGridColumnDataType.Boolean || !CanEditTrackedCell(row, rowIndex, col))
        {
            return false;
        }

        var cur = ResolveCellSlot(row, col.Key).Typed;
        var nextBool = !(cur.TryGetBoolean(out var b) && b);
        var nextVal = ArcDataGridCellValue.FromBoolean(nextBool);
        var formatted = ArcDataGridValueParser.FormatDisplay(col, in nextVal, Culture);
        return ApplyValidatedSingleCellCommit(row, rowIndex, col, colIndex, nextVal, formatted, recordUndo: true, out _);
    }

    private static void HandleEnumCyclePointerDown(RoutedEvent evt)
    {
        evt.PreventDefault();
        evt.StopPropagation();
    }

    private void HandleEnumCycleClick(RoutedEvent evt)
    {
        evt.PreventDefault();
        evt.StopPropagation();
        CycleEnumDraft(+1);
    }

    private void CycleEnumDraft(int step)
    {
        var cols = Columns;
        var editCol = _editingCol.Peek();
        if (cols is null || editCol < 0 || editCol >= cols.Count) return;
        var options = cols[editCol].EnumOptions;
        if (options is null || options.Count == 0) return;

        var cur = _editDraft.Peek().Trim();
        var idx = -1;
        for (var i = 0; i < options.Count; i++)
        {
            if (string.Equals(options[i].Value, cur, StringComparison.OrdinalIgnoreCase)
                || string.Equals(options[i].Label, cur, StringComparison.OrdinalIgnoreCase))
            {
                idx = i;
                break;
            }
        }

        var nextIdx = idx < 0
            ? 0
            : (idx + step + options.Count) % options.Count;
        var nextCode = options[nextIdx].Value;
        _editorModel.SetText(nextCode);
        _editDraft.Value = nextCode;
        SyncEditorCaret();
    }

    private void HandleGridKeyDown(RoutedEvent evt)
    {
        if (IsEditing) return;

        var vk = (VirtualKey)evt.KeyCode;
        var isShift = (evt.Modifiers & KeyModifiers.Shift) != 0;
        var isCtrl = (evt.Modifiers & (KeyModifiers.Control | KeyModifiers.Meta)) != 0;

        if (isCtrl)
        {
            switch (vk)
            {
                case VirtualKey.Z when !isShift:
                    if (Undo()) evt.PreventDefault();
                    return;

                case VirtualKey.Y:
                case VirtualKey.Z when isShift:
                    if (Redo()) evt.PreventDefault();
                    return;

                case VirtualKey.C:
                    if (CopySelectionToClipboard()) evt.PreventDefault();
                    return;

                case VirtualKey.V:
                    evt.PreventDefault();
                    _ = PasteFromClipboardAsync();
                    return;

                case VirtualKey.D:
                    evt.PreventDefault();
                    FillDown();
                    return;
            }
        }

        var ordered = BuildOrderedRows();
        var colCount = Columns?.Count ?? 0;
        if (ordered.Count == 0 || colCount == 0) return;

        var curR = _selectedRow.Peek();
        var curC = _selectedCol.Peek();
        var endR = _selectionEndRow.Peek();
        var endC = _selectionEndCol.Peek();

        if (curR < 0 || curC < 0)
        {
            if (vk is VirtualKey.Up or VirtualKey.Down or VirtualKey.Left or VirtualKey.Right or VirtualKey.Enter or VirtualKey.F2)
            {
                var firstVisible = FindFirstVisibleRow(ordered);
                if (firstVisible >= 0)
                {
                    evt.PreventDefault();
                    SelectCell(firstVisible, 0);
                }
            }
            return;
        }

        switch (vk)
        {
            case VirtualKey.Up:
                evt.PreventDefault();
                if (isShift) SelectRange(curR, curC, StepVisibleRow(ordered, endR, -1), endC);
                else SelectCell(StepVisibleRow(ordered, curR, -1), curC);
                break;

            case VirtualKey.Down:
                evt.PreventDefault();
                if (isShift) SelectRange(curR, curC, StepVisibleRow(ordered, endR, +1), endC);
                else SelectCell(StepVisibleRow(ordered, curR, +1), curC);
                break;

            case VirtualKey.Left:
                evt.PreventDefault();
                if (isShift) SelectRange(curR, curC, endR, Math.Max(0, endC - 1));
                else SelectCell(curR, Math.Max(0, curC - 1));
                break;

            case VirtualKey.Right:
                evt.PreventDefault();
                if (isShift) SelectRange(curR, curC, endR, Math.Min(colCount - 1, endC + 1));
                else SelectCell(curR, Math.Min(colCount - 1, curC + 1));
                break;

            case VirtualKey.Tab:
                evt.PreventDefault();
                MoveSelectionHorizontal(isShift ? -1 : 1, ordered.Count, colCount);
                break;

            case VirtualKey.Space:
                if (Columns is { } cols && curC < cols.Count && cols[curC].DataType == ArcDataGridColumnDataType.Boolean)
                {
                    evt.PreventDefault();
                    _ = ToggleBooleanCell(curR, curC);
                }
                break;

            case VirtualKey.Enter:
            case VirtualKey.F2:
                evt.PreventDefault();
                BeginEdit(curR, curC);
                break;
        }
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
            // Focus already moved elsewhere; close inline editor without pulling focus back, while rejecting invalid writes.
            _ = TryCommitEditCore(_editDraft.Peek(), restoreFocus: false, closeOnValidationFailure: true);
        }
    }

    private void SyncEditorCaret()
    {
        if (MountedArena is { } arena && !_editorInputNode.IsNone && arena.IsAlive(_editorInputNode))
        {
            ArcTextEditHelper.SyncCaretState(
                arena,
                _editorInputNode,
                _editorModel,
                isShowingPlaceholder: false,
                isReadOnly: false);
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

    private void RestoreGridFocus()
    {
        if (MountedArena is { } arena && !_gridNode.IsNone && arena.IsAlive(_gridNode))
        {
            PortalOverlayManager.TryGetForArena(arena)?.FocusManager?.Focus(_gridNode);
        }
    }

    private void HandleEditorTextInput(RoutedEvent evt)
    {
        if (!IsEditing || string.IsNullOrEmpty(evt.Text)) return;
        evt.PreventDefault();
        evt.StopPropagation();
        if (!evt.IsIncrementalTextInput)
        {
            _editorModel.SetText(evt.Text);
        }
        else
        {
            _ = _editorModel.HandleTextInput(evt.Text);
        }
        _editDraft.Value = _editorModel.Text;
        SyncEditorCaret();
    }

    private void HandleEditorKeyDown(RoutedEvent evt)
    {
        if (!IsEditing) return;

        var vk = (VirtualKey)evt.KeyCode;
        var isShift = (evt.Modifiers & KeyModifiers.Shift) != 0;
        var isAlt = (evt.Modifiers & KeyModifiers.Alt) != 0;
        var isCtrl = (evt.Modifiers & (KeyModifiers.Control | KeyModifiers.Meta)) != 0;

        if (_editorModel.IsMultiline && vk == VirtualKey.Enter && (isShift || isAlt) && !isCtrl)
        {
            evt.PreventDefault();
            evt.StopPropagation();
            _ = _editorModel.HandleTextInput("\n");
            _editDraft.Value = _editorModel.Text;
            SyncEditorCaret();
            return;
        }

        if (!_editorModel.IsMultiline && Columns is { } enumCols && _editingCol.Peek() is >= 0 and var ec && ec < enumCols.Count && enumCols[ec].DataType == ArcDataGridColumnDataType.Enum)
        {
            if (vk == VirtualKey.Down)
            {
                evt.PreventDefault();
                evt.StopPropagation();
                CycleEnumDraft(+1);
                return;
            }
            if (vk == VirtualKey.Up)
            {
                evt.PreventDefault();
                evt.StopPropagation();
                CycleEnumDraft(-1);
                return;
            }
        }

        switch (vk)
        {
            case VirtualKey.Enter:
            {
                evt.PreventDefault();
                evt.StopPropagation();
                var r = _editingRow.Peek();
                var c = _editingCol.Peek();
                if (TryCommitEdit(_editDraft.Peek(), out _))
                {
                    var ordered = BuildOrderedRows();
                    var nextR = StepVisibleRow(ordered, r, +1);
                    if (nextR > r && nextR < ordered.Count)
                    {
                        SelectCell(nextR, c);
                    }
                }
                break;
            }

            case VirtualKey.Escape:
                evt.PreventDefault();
                evt.StopPropagation();
                CancelEdit();
                break;

            case VirtualKey.Tab:
            {
                evt.PreventDefault();
                evt.StopPropagation();
                var delta = isShift ? -1 : 1;
                if (TryCommitEdit(_editDraft.Peek(), out _))
                {
                    var rows = BuildOrderedRows().Count;
                    var cols = Columns?.Count ?? 0;
                    MoveSelectionHorizontal(delta, rows, cols);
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

    private void MoveSelectionHorizontal(int delta, int rowCount, int colCount)
    {
        if (rowCount <= 0 || colCount <= 0) return;
        var r = Math.Max(0, _selectedRow.Peek());
        var c = Math.Max(0, _selectedCol.Peek()) + delta;
        if (c >= colCount)
        {
            c = 0;
            r = Math.Min(rowCount - 1, r + 1);
        }
        else if (c < 0)
        {
            c = colCount - 1;
            r = Math.Max(0, r - 1);
        }
        SelectCell(r, c);
    }

    // ═══════════════════════════════════════════════════════════════════════════
    // INTERNAL COMMIT, VALIDATION, MATRIX & SNAPSHOT ENGINE
    // ═══════════════════════════════════════════════════════════════════════════

    private void EnsureBaselineSynced()
    {
        var currentRows = Rows;
        if (!_baselineInitialized || !ReferenceEquals(currentRows, _syncedRowsSource))
        {
            ResetBaselineFromSource(currentRows);
            _syncedRowsSource = currentRows;
            _syncedColumnsSource = Columns;
            _baselineInitialized = true;
        }
    }

    private void ResetBaselineFromSource(IReadOnlyList<ArcDataGridRow>? sourceRows)
    {
        CancelAllAsyncValidations();
        _trackedRows.Clear();
        _trackedRowById.Clear();
        _cellErrors.Clear();
        _rowErrors.Clear();
        _undoStack.Clear();
        _redoStack.Clear();
        _cellTemplateCache.Clear();
        _baselineInitialized = true;

        if (sourceRows is null || sourceRows.Count == 0) return;

        for (var i = 0; i < sourceRows.Count; i++)
        {
            var src = sourceRows[i];
            var id = string.IsNullOrWhiteSpace(src.Id) ? GenerateUniqueRowId() : EnsureUniqueRowId(src.Id);
            var slots = BuildRowSlotsFromSource(src);
            var origCopy = new Dictionary<string, CellValueSlot>(slots, StringComparer.Ordinal);
            var curCopy = new Dictionary<string, CellValueSlot>(slots, StringComparer.Ordinal);
            var tracked = new TrackedRow(id, isAdded: false, isDeleted: false, original: origCopy, current: curCopy);
            _trackedRows.Add(tracked);
            _trackedRowById[id] = tracked;
        }
    }

    private Dictionary<string, CellValueSlot> BuildRowSlotsFromSource(ArcDataGridRow src)
    {
        var cols = Columns;
        var slots = new Dictionary<string, CellValueSlot>(Math.Max(cols?.Count ?? 0, src.Cells?.Count ?? 0), StringComparer.Ordinal);
        var colMap = new Dictionary<string, ArcDataGridColumn>(StringComparer.Ordinal);
        if (cols is not null)
        {
            for (var c = 0; c < cols.Count; c++)
            {
                colMap[cols[c].Key] = cols[c];
            }
        }

        if (src.TypedCells is not null)
        {
            foreach (var kv in src.TypedCells)
            {
                if (colMap.TryGetValue(kv.Key, out var col)
                    && ArcDataGridValueParser.TryCoerceTypedValue(col, kv.Value, Culture, out var norm, out var fmt, out _))
                {
                    slots[kv.Key] = new CellValueSlot(norm, fmt);
                }
                else
                {
                    slots[kv.Key] = new CellValueSlot(kv.Value, kv.Value.ToInvariantString());
                }
            }
        }

        if (src.Cells is not null)
        {
            foreach (var kv in src.Cells)
            {
                if (slots.ContainsKey(kv.Key)) continue;
                var raw = kv.Value ?? string.Empty;
                if (colMap.TryGetValue(kv.Key, out var col))
                {
                    if (ArcDataGridValueParser.TryParseDisplayOrInput(col, raw, Culture, out var norm, out var fmt, out _))
                    {
                        slots[kv.Key] = new CellValueSlot(norm, col.DataType == ArcDataGridColumnDataType.Text && col.CustomFormatter is null ? raw : fmt);
                    }
                    else
                    {
                        slots[kv.Key] = new CellValueSlot(ArcDataGridCellValue.FromText(raw), raw);
                    }
                }
                else
                {
                    slots[kv.Key] = new CellValueSlot(raw.Length == 0 ? ArcDataGridCellValue.Null : ArcDataGridCellValue.FromText(raw), raw);
                }
            }
        }

        if (cols is not null)
        {
            for (var c = 0; c < cols.Count; c++)
            {
                var col = cols[c];
                if (!slots.ContainsKey(col.Key))
                {
                    slots[col.Key] = new CellValueSlot(ArcDataGridCellValue.Null, string.Empty);
                }
            }
        }

        return slots;
    }

    private void ReformatTrackedRowsForColumns(IReadOnlyList<ArcDataGridColumn>? cols)
    {
        if (cols is null) return;
        for (var r = 0; r < _trackedRows.Count; r++)
        {
            var row = _trackedRows[r];
            for (var c = 0; c < cols.Count; c++)
            {
                var col = cols[c];
                if (row.Current.TryGetValue(col.Key, out var cur))
                {
                    if (ArcDataGridValueParser.TryCoerceTypedValue(col, cur.Typed.IsNull && cur.Text.Length > 0 ? ArcDataGridCellValue.FromText(cur.Text) : cur.Typed, Culture, out var norm, out var fmt, out _))
                    {
                        row.Current[col.Key] = new CellValueSlot(norm, col.DataType == ArcDataGridColumnDataType.Text && col.CustomFormatter is null ? cur.Text : fmt);
                    }
                }
                else
                {
                    row.Current[col.Key] = new CellValueSlot(ArcDataGridCellValue.Null, string.Empty);
                }

                if (!row.IsAdded)
                {
                    if (row.Original.TryGetValue(col.Key, out var orig))
                    {
                        if (ArcDataGridValueParser.TryCoerceTypedValue(col, orig.Typed.IsNull && orig.Text.Length > 0 ? ArcDataGridCellValue.FromText(orig.Text) : orig.Typed, Culture, out var normO, out var fmtO, out _))
                        {
                            row.Original[col.Key] = new CellValueSlot(normO, col.DataType == ArcDataGridColumnDataType.Text && col.CustomFormatter is null ? orig.Text : fmtO);
                        }
                    }
                    else
                    {
                        row.Original[col.Key] = new CellValueSlot(ArcDataGridCellValue.Null, string.Empty);
                    }
                }
            }
        }
    }

    private bool ApplyValidatedSingleCellCommit(
        TrackedRow row,
        int rowIndex,
        ArcDataGridColumn col,
        int colIndex,
        ArcDataGridCellValue candidateTyped,
        string formattedText,
        bool recordUndo,
        out ArcValidationResult validationResult)
    {
        var cols = Columns;
        BuildCandidateRowMaps(row, cols, col.Key, candidateTyped, formattedText, out var typedMap, out var textMap);

        if (col.ValidationRules is { Count: > 0 } rules)
        {
            var cellCtx = new ArcDataGridCellValidationContext(row.Id, rowIndex, col, candidateTyped, formattedText, typedMap, textMap);
            for (var i = 0; i < rules.Count; i++)
            {
                var rRes = rules[i].Evaluate(in cellCtx);
                if (!rRes.IsValid || rRes.Status == ArcStatus.Danger)
                {
                    var err = rRes.Message ?? $"{col.Title} failed validation.";
                    RecordValidationFailure(row, rowIndex, col, colIndex, err);
                    validationResult = ArcValidationResult.Error(err);
                    return false;
                }
            }
        }

        var rowIssues = EvaluateRowRulesCandidate(row.Id, rowIndex, typedMap, textMap);
        if (rowIssues.Count > 0 && PreventCommitOnRowValidationError)
        {
            ClearRowRuleErrorsOnly(row.Id);
            string? firstMsg = null;
            for (var i = 0; i < rowIssues.Count; i++)
            {
                var issue = rowIssues[i];
                var targetKey = string.IsNullOrEmpty(issue.ColumnKey) ? col.Key : issue.ColumnKey!;
                _rowErrors[new CellCoordKey(row.Id, targetKey)] = issue.Message;
                firstMsg ??= issue.Message;
            }
            _revision.Value = _revision.Peek() + 1;
            var errMsg = firstMsg ?? "Row validation failed.";
            OnValidationFailed?.Invoke(new ArcDataGridValidationError(row.Id, rowIndex, col.Key, colIndex, col.Title, errMsg));
            validationResult = ArcValidationResult.Error(errMsg);
            return false;
        }

        if (col.AsyncValidator is { } asyncValidator)
        {
            StartAsyncCellValidation(row, rowIndex, col, colIndex, candidateTyped, formattedText, typedMap, textMap, asyncValidator, recordUndo);
            validationResult = ArcValidationResult.Ok;
            return true;
        }

        CommitFinalCellSlot(row, rowIndex, col, colIndex, new CellValueSlot(candidateTyped, formattedText), rowIssues, recordUndo);
        validationResult = ArcValidationResult.Ok;
        return true;
    }

    private void StartAsyncCellValidation(
        TrackedRow row,
        int rowIndex,
        ArcDataGridColumn col,
        int colIndex,
        ArcDataGridCellValue candidateTyped,
        string formattedText,
        IReadOnlyDictionary<string, ArcDataGridCellValue> typedMap,
        IReadOnlyDictionary<string, string> textMap,
        Func<ArcDataGridCellValidationContext, CancellationToken, Task<ArcValidationResult>> asyncValidator,
        bool recordUndo)
    {
        var coord = new CellCoordKey(row.Id, col.Key);
        if (_asyncValidations.Remove(coord, out var prev))
        {
            prev.CancelAndDispose();
        }

        _cellErrors.Remove(coord);
        var cts = new CancellationTokenSource();
        var gen = ++_asyncGenerationCounter;
        _asyncValidations[coord] = new PendingAsyncValidation(cts, gen);
        _revision.Value = _revision.Peek() + 1;

        var cellCtx = new ArcDataGridCellValidationContext(row.Id, rowIndex, col, candidateTyped, formattedText, typedMap, textMap);
        _ = RunAsyncValidationPipeline(coord, gen, row, col, candidateTyped, formattedText, cellCtx, asyncValidator, recordUndo, cts.Token);
    }

    private async Task RunAsyncValidationPipeline(
        CellCoordKey coord,
        int generation,
        TrackedRow row,
        ArcDataGridColumn col,
        ArcDataGridCellValue candidateTyped,
        string formattedText,
        ArcDataGridCellValidationContext cellCtx,
        Func<ArcDataGridCellValidationContext, CancellationToken, Task<ArcValidationResult>> asyncValidator,
        bool recordUndo,
        CancellationToken token)
    {
        ArcValidationResult result;
        try
        {
            result = await asyncValidator(cellCtx, token).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            return;
        }
        catch (Exception ex)
        {
            result = ArcValidationResult.Error(ex.Message);
        }

        void CompleteOnScheduler()
        {
            if (!_asyncValidations.TryGetValue(coord, out var active) || active.Generation != generation)
            {
                return;
            }
            _asyncValidations.Remove(coord);
            active.Dispose();

            if (row.IsDeleted || !_trackedRowById.ContainsKey(row.Id))
            {
                _revision.Value = _revision.Peek() + 1;
                return;
            }

            var cols = Columns;
            var ordered = BuildOrderedRows();
            var rIdx = Math.Max(0, ordered.IndexOf(row));
            var cIdx = cols is not null ? Math.Max(0, FindColumnIndex(cols, col.Key)) : 0;

            if (!result.IsValid || result.Status == ArcStatus.Danger)
            {
                RecordValidationFailure(row, rIdx, col, cIdx, result.Message ?? $"{col.Title} failed validation.");
                return;
            }

            BuildCandidateRowMaps(row, cols, col.Key, candidateTyped, formattedText, out var tMap, out var sMap);
            var rowIssues = EvaluateRowRulesCandidate(row.Id, rIdx, tMap, sMap);
            if (rowIssues.Count > 0 && PreventCommitOnRowValidationError)
            {
                ClearRowRuleErrorsOnly(row.Id);
                for (var i = 0; i < rowIssues.Count; i++)
                {
                    var issue = rowIssues[i];
                    var targetKey = string.IsNullOrEmpty(issue.ColumnKey) ? col.Key : issue.ColumnKey!;
                    _rowErrors[new CellCoordKey(row.Id, targetKey)] = issue.Message;
                }
                _revision.Value = _revision.Peek() + 1;
                OnValidationFailed?.Invoke(new ArcDataGridValidationError(row.Id, rIdx, col.Key, cIdx, col.Title, rowIssues[0].Message));
                return;
            }

            CommitFinalCellSlot(row, rIdx, col, cIdx, new CellValueSlot(candidateTyped, formattedText), rowIssues, recordUndo);
        }

        if (_mountedScheduler is { } sched && !sched.CheckAccess())
        {
            sched.PostToFrame(CompleteOnScheduler);
        }
        else
        {
            CompleteOnScheduler();
        }
    }

    private void CommitFinalCellSlot(
        TrackedRow row,
        int rowIndex,
        ArcDataGridColumn col,
        int colIndex,
        CellValueSlot nextSlot,
        List<ArcDataGridRowValidationIssue> rowIssues,
        bool recordUndo)
    {
        var coord = new CellCoordKey(row.Id, col.Key);
        if (_asyncValidations.Remove(coord, out var pending))
        {
            pending.CancelAndDispose();
        }

        _cellErrors.Remove(coord);
        ClearRowRuleErrorsOnly(row.Id);
        for (var i = 0; i < rowIssues.Count; i++)
        {
            var issue = rowIssues[i];
            var targetKey = string.IsNullOrEmpty(issue.ColumnKey) ? col.Key : issue.ColumnKey!;
            _rowErrors[new CellCoordKey(row.Id, targetKey)] = issue.Message;
        }

        var prevState = ComputeRowState(row);
        var prevSlot = ResolveCellSlot(row, col.Key);
        var valueChanged = !SlotsEqual(col, prevSlot, nextSlot);

        row.Current[col.Key] = nextSlot;
        var newState = ComputeRowState(row);

        if (valueChanged && recordUndo)
        {
            PushHistory(new CellBatchHistoryAction([new CellUndoDelta(row.Id, col.Key, prevSlot, nextSlot)]));
        }

        SyncExternalRowsSnapshotOnly();
        _revision.Value = _revision.Peek() + 1;

        OnCellEdited?.Invoke(rowIndex, colIndex, nextSlot.Text);
        if (valueChanged)
        {
            OnCellValueChanged?.Invoke(new ArcDataGridCellValueChange(
                row.Id,
                rowIndex,
                col.Key,
                colIndex,
                prevSlot.Typed,
                nextSlot.Typed,
                prevSlot.Text,
                nextSlot.Text));
        }

        if (prevState != newState)
        {
            OnRowStateChanged?.Invoke(row.Id, newState);
        }

        if (valueChanged)
        {
            NotifyChangesUpdated();
        }
    }

    private ArcDataGridBatchEditResult ApplyMatrixBatchCore(
        List<TrackedRow> ordered,
        IReadOnlyList<ArcDataGridColumn> cols,
        int anchorR,
        int anchorC,
        List<List<string>> matrix,
        ArcDataGridFillDirection? skipSourceEdge = null)
    {
        var deltas = new List<CellUndoDelta>();
        var editedCallbacks = new List<(int Row, int Col, string Text, ArcDataGridCellValueChange Args)>();
        var errors = new List<ArcDataGridValidationError>();
        var stateTransitions = new List<(string RowId, ArcDataGridRowState NewState)>();
        var skippedReadOnly = 0;
        var rejectedInvalid = 0;

        for (var dr = 0; dr < matrix.Count; dr++)
        {
            var rIdx = anchorR + dr;
            if (rIdx >= ordered.Count) break;

            var row = ordered[rIdx];
            var prevRowState = ComputeRowState(row);
            var rowCells = matrix[dr];
            var rowMutated = false;

            for (var dc = 0; dc < rowCells.Count; dc++)
            {
                var cIdx = anchorC + dc;
                if (cIdx >= cols.Count) break;

                if (skipSourceEdge is { } dir)
                {
                    if ((dir == ArcDataGridFillDirection.Down && dr == 0)
                        || (dir == ArcDataGridFillDirection.Up && dr == matrix.Count - 1)
                        || (dir == ArcDataGridFillDirection.Right && dc == 0)
                        || (dir == ArcDataGridFillDirection.Left && dc == rowCells.Count - 1))
                    {
                        continue;
                    }
                }

                var col = cols[cIdx];
                if (!CanEditTrackedCell(row, rIdx, col))
                {
                    skippedReadOnly++;
                    continue;
                }

                var raw = rowCells[dc];
                if (!ArcDataGridValueParser.TryParseDisplayOrInput(col, raw, Culture, out var parsedTyped, out var formatted, out var parseErr))
                {
                    var msg = parseErr ?? "Invalid value.";
                    _cellErrors[new CellCoordKey(row.Id, col.Key)] = msg;
                    var vErr = new ArcDataGridValidationError(row.Id, rIdx, col.Key, cIdx, col.Title, msg);
                    errors.Add(vErr);
                    OnValidationFailed?.Invoke(vErr);
                    rejectedInvalid++;
                    continue;
                }

                BuildCandidateRowMaps(row, cols, col.Key, parsedTyped, formatted, out var typedMap, out var textMap);
                string? ruleErr = null;
                if (col.ValidationRules is { Count: > 0 } rules)
                {
                    var cellCtx = new ArcDataGridCellValidationContext(row.Id, rIdx, col, parsedTyped, formatted, typedMap, textMap);
                    for (var i = 0; i < rules.Count; i++)
                    {
                        var rRes = rules[i].Evaluate(in cellCtx);
                        if (!rRes.IsValid || rRes.Status == ArcStatus.Danger)
                        {
                            ruleErr = rRes.Message ?? $"{col.Title} failed validation.";
                            break;
                        }
                    }
                }

                if (ruleErr is not null)
                {
                    _cellErrors[new CellCoordKey(row.Id, col.Key)] = ruleErr;
                    var vErr = new ArcDataGridValidationError(row.Id, rIdx, col.Key, cIdx, col.Title, ruleErr);
                    errors.Add(vErr);
                    OnValidationFailed?.Invoke(vErr);
                    rejectedInvalid++;
                    continue;
                }

                var rowIssues = EvaluateRowRulesCandidate(row.Id, rIdx, typedMap, textMap);
                if (rowIssues.Count > 0 && PreventCommitOnRowValidationError)
                {
                    var msg = rowIssues[0].Message;
                    var targetKey = string.IsNullOrEmpty(rowIssues[0].ColumnKey) ? col.Key : rowIssues[0].ColumnKey!;
                    _rowErrors[new CellCoordKey(row.Id, targetKey)] = msg;
                    var vErr = new ArcDataGridValidationError(row.Id, rIdx, col.Key, cIdx, col.Title, msg);
                    errors.Add(vErr);
                    OnValidationFailed?.Invoke(vErr);
                    rejectedInvalid++;
                    continue;
                }

                var coord = new CellCoordKey(row.Id, col.Key);
                _cellErrors.Remove(coord);
                ClearRowRuleErrorsOnly(row.Id);

                var prevSlot = ResolveCellSlot(row, col.Key);
                var nextSlot = new CellValueSlot(parsedTyped, formatted);
                row.Current[col.Key] = nextSlot;
                rowMutated = true;

                if (!SlotsEqual(col, prevSlot, nextSlot))
                {
                    deltas.Add(new CellUndoDelta(row.Id, col.Key, prevSlot, nextSlot));
                }

                editedCallbacks.Add((
                    rIdx,
                    cIdx,
                    formatted,
                    new ArcDataGridCellValueChange(row.Id, rIdx, col.Key, cIdx, prevSlot.Typed, nextSlot.Typed, prevSlot.Text, formatted)));
            }

            if (rowMutated)
            {
                var nextRowState = ComputeRowState(row);
                if (nextRowState != prevRowState)
                {
                    stateTransitions.Add((row.Id, nextRowState));
                }
            }
        }

        if (deltas.Count > 0)
        {
            PushHistory(new CellBatchHistoryAction(deltas));
            SyncExternalRowsSnapshotOnly();
        }

        if (editedCallbacks.Count > 0 || errors.Count > 0)
        {
            _revision.Value = _revision.Peek() + 1;
        }

        for (var i = 0; i < editedCallbacks.Count; i++)
        {
            var item = editedCallbacks[i];
            OnCellEdited?.Invoke(item.Row, item.Col, item.Text);
            OnCellValueChanged?.Invoke(item.Args);
        }

        for (var i = 0; i < stateTransitions.Count; i++)
        {
            OnRowStateChanged?.Invoke(stateTransitions[i].RowId, stateTransitions[i].NewState);
        }

        if (deltas.Count > 0)
        {
            NotifyChangesUpdated();
        }

        return new ArcDataGridBatchEditResult(
            AppliedCount: editedCallbacks.Count,
            SkippedReadOnlyCount: skippedReadOnly,
            RejectedInvalidCount: rejectedInvalid,
            Errors: errors);
    }

    private void RecordValidationFailure(TrackedRow row, int rowIndex, ArcDataGridColumn col, int colIndex, string message)
    {
        _cellErrors[new CellCoordKey(row.Id, col.Key)] = message;
        _revision.Value = _revision.Peek() + 1;
        OnValidationFailed?.Invoke(new ArcDataGridValidationError(row.Id, rowIndex, col.Key, colIndex, col.Title, message));
    }

    private ArcDataGridRow DuplicateTrackedRow(TrackedRow src, string? newId)
    {
        var rowId = string.IsNullOrWhiteSpace(newId) ? GenerateUniqueRowId() : EnsureUniqueRowId(newId.Trim());
        var copyCurrent = new Dictionary<string, CellValueSlot>(src.Current, StringComparer.Ordinal);
        var cloned = new TrackedRow(
            rowId,
            isAdded: true,
            isDeleted: false,
            original: new Dictionary<string, CellValueSlot>(StringComparer.Ordinal),
            current: copyCurrent);

        var ordered = BuildOrderedRows();
        var activePos = ordered.IndexOf(src);
        InsertTrackedRowWithUndo(activePos >= 0 ? activePos + 1 : ordered.Count, cloned);
        return ExportRowSnapshot(cloned);
    }

    private void InsertTrackedRowWithUndo(int activeIndex, TrackedRow row)
    {
        CancelEdit();
        var before = SnapshotTrackedRows();

        var activeCount = 0;
        var insertTrackedPos = _trackedRows.Count;
        var clampedActive = Math.Max(0, activeIndex);

        for (var i = 0; i < _trackedRows.Count; i++)
        {
            if (_trackedRows[i].IsDeleted) continue;
            if (activeCount == clampedActive)
            {
                insertTrackedPos = i;
                break;
            }
            activeCount++;
        }

        _trackedRows.Insert(insertTrackedPos, row);
        _trackedRowById[row.Id] = row;

        var after = SnapshotTrackedRows();
        PushHistory(new RowSnapshotHistoryAction(before, after));

        SyncExternalRowsAndClampSelection();
        OnRowStateChanged?.Invoke(row.Id, ArcDataGridRowState.Added);
        NotifyChangesUpdated();
    }

    private List<TrackedRow> SnapshotTrackedRows()
    {
        var snap = new List<TrackedRow>(_trackedRows.Count);
        for (var i = 0; i < _trackedRows.Count; i++)
        {
            snap.Add(_trackedRows[i].Clone());
        }
        return snap;
    }

    private void RestoreTrackedRowsSnapshot(List<TrackedRow> snapshot)
    {
        CancelAllAsyncValidations();
        _trackedRows.Clear();
        _trackedRowById.Clear();
        _cellErrors.Clear();
        _rowErrors.Clear();

        for (var i = 0; i < snapshot.Count; i++)
        {
            var cloned = snapshot[i].Clone();
            _trackedRows.Add(cloned);
            _trackedRowById[cloned.Id] = cloned;
        }
    }

    private void ApplyHistoryCellDeltas(IReadOnlyList<CellUndoDelta> deltas, bool useAfter)
    {
        var start = useAfter ? 0 : deltas.Count - 1;
        var end = useAfter ? deltas.Count : -1;
        var step = useAfter ? 1 : -1;

        for (var i = start; i != end; i += step)
        {
            var d = deltas[i];
            if (!_trackedRowById.TryGetValue(d.RowId, out var row)) continue;
            var prevState = ComputeRowState(row);
            row.Current[d.ColumnKey] = useAfter ? d.After : d.Before;
            _cellErrors.Remove(new CellCoordKey(d.RowId, d.ColumnKey));
            ClearRowRuleErrorsOnly(d.RowId);
            var nextState = ComputeRowState(row);
            if (prevState != nextState)
            {
                OnRowStateChanged?.Invoke(row.Id, nextState);
            }
        }
    }

    private void PushHistory(IGridHistoryAction action)
    {
        _redoStack.Clear();
        if (_undoStack.Count >= _maxUndoDepth)
        {
            _undoStack.RemoveAt(0);
        }
        _undoStack.Add(action);
    }

    private void SyncExternalRowsAndClampSelection()
    {
        SyncExternalRowsSnapshotOnly();
        var orderedCount = BuildOrderedRows().Count;
        var colCount = Columns?.Count ?? 0;

        ReactiveScheduler.Current.Batch(() =>
        {
            if (orderedCount == 0 || colCount == 0)
            {
                _selectedRow.Value = -1;
                _selectedCol.Value = -1;
                _selectionEndRow.Value = -1;
                _selectionEndCol.Value = -1;
            }
            else
            {
                if (_selectedRow.Peek() >= orderedCount) _selectedRow.Value = orderedCount - 1;
                if (_selectionEndRow.Peek() >= orderedCount) _selectionEndRow.Value = orderedCount - 1;
                if (_selectedCol.Peek() >= colCount) _selectedCol.Value = colCount - 1;
                if (_selectionEndCol.Peek() >= colCount) _selectionEndCol.Value = colCount - 1;
            }
            _revision.Value = _revision.Peek() + 1;
        });
    }

    private void SyncExternalRowsSnapshotOnly()
    {
        var exported = ExportActiveRowsSnapshot();
        _syncedRowsSource = exported;
        Rows = exported;
    }

    private ArcDataGridRow[] ExportActiveRowsSnapshot()
    {
        var list = new List<ArcDataGridRow>(_trackedRows.Count);
        for (var i = 0; i < _trackedRows.Count; i++)
        {
            if (!_trackedRows[i].IsDeleted)
            {
                list.Add(ExportRowSnapshot(_trackedRows[i]));
            }
        }
        return list.ToArray();
    }

    private static ArcDataGridRow ExportRowSnapshot(TrackedRow row)
    {
        var textMap = new Dictionary<string, string>(row.Current.Count, StringComparer.Ordinal);
        var typedMap = new Dictionary<string, ArcDataGridCellValue>(row.Current.Count, StringComparer.Ordinal);
        foreach (var kv in row.Current)
        {
            textMap[kv.Key] = kv.Value.Text;
            typedMap[kv.Key] = kv.Value.Typed;
        }
        return new ArcDataGridRow(row.Id, textMap) { TypedCells = typedMap };
    }

    private void NotifyChangesUpdated()
    {
        if (OnChangesUpdated is { } handler)
        {
            handler(GetChanges());
        }
    }

    private void BumpRevisionThreadSafe()
    {
        if (_mountedScheduler is { } sched && !sched.CheckAccess())
        {
            sched.PostToFrame(() => _revision.Value = _revision.Peek() + 1);
        }
        else
        {
            _revision.Value = _revision.Peek() + 1;
        }
    }

    private ArcDataGridRowState ComputeRowState(TrackedRow row)
    {
        if (row.IsDeleted) return ArcDataGridRowState.Deleted;
        if (row.IsAdded) return ArcDataGridRowState.Added;

        var cols = Columns;
        if (cols is not null)
        {
            for (var c = 0; c < cols.Count; c++)
            {
                var col = cols[c];
                var orig = row.Original.TryGetValue(col.Key, out var o) ? o : new CellValueSlot(ArcDataGridCellValue.Null, string.Empty);
                var cur = row.Current.TryGetValue(col.Key, out var v) ? v : new CellValueSlot(ArcDataGridCellValue.Null, string.Empty);
                if (!SlotsEqual(col, orig, cur))
                {
                    return ArcDataGridRowState.Modified;
                }
            }
        }

        foreach (var kv in row.Current)
        {
            var orig = row.Original.TryGetValue(kv.Key, out var o) ? o : new CellValueSlot(ArcDataGridCellValue.Null, string.Empty);
            if (!string.Equals(orig.Text, kv.Value.Text, StringComparison.Ordinal) || orig.Typed != kv.Value.Typed)
            {
                return ArcDataGridRowState.Modified;
            }
        }

        return ArcDataGridRowState.Unchanged;
    }

    private static List<string> ComputeModifiedColumns(TrackedRow row, IReadOnlyList<ArcDataGridColumn>? cols)
    {
        var modified = new List<string>();
        if (row.IsDeleted) return modified;

        if (row.IsAdded)
        {
            foreach (var kv in row.Current)
            {
                if (!kv.Value.Typed.IsNull || kv.Value.Text.Length > 0)
                {
                    modified.Add(kv.Key);
                }
            }
            return modified;
        }

        var colMap = new Dictionary<string, ArcDataGridColumn>(StringComparer.Ordinal);
        if (cols is not null)
        {
            for (var i = 0; i < cols.Count; i++) colMap[cols[i].Key] = cols[i];
        }

        foreach (var kv in row.Current)
        {
            var orig = row.Original.TryGetValue(kv.Key, out var o) ? o : new CellValueSlot(ArcDataGridCellValue.Null, string.Empty);
            var equal = colMap.TryGetValue(kv.Key, out var col)
                ? SlotsEqual(col, orig, kv.Value)
                : (orig.Typed == kv.Value.Typed && string.Equals(orig.Text, kv.Value.Text, StringComparison.Ordinal));
            if (!equal)
            {
                modified.Add(kv.Key);
            }
        }
        return modified;
    }

    private static bool SlotsEqual(ArcDataGridColumn col, in CellValueSlot a, in CellValueSlot b)
    {
        if (col.DataType is ArcDataGridColumnDataType.Text or ArcDataGridColumnDataType.Multiline)
        {
            return string.Equals(a.Text, b.Text, StringComparison.Ordinal);
        }
        return a.Typed == b.Typed;
    }

    private static bool IsCellModified(TrackedRow row, ArcDataGridColumn col)
    {
        if (row.IsAdded || row.IsDeleted) return false;
        var orig = row.Original.TryGetValue(col.Key, out var o) ? o : new CellValueSlot(ArcDataGridCellValue.Null, string.Empty);
        var cur = ResolveCellSlot(row, col.Key);
        return !SlotsEqual(col, orig, cur);
    }

    private bool CanEditTrackedCell(TrackedRow row, int rowIndex, ArcDataGridColumn col)
    {
        if (!Editable || !col.IsColumnEditable || row.IsDeleted)
        {
            return false;
        }

        if (col.CanEditPredicate is { } predicate)
        {
            BuildRowMaps(row, Columns, out var typedMap, out var textMap);
            var slot = ResolveCellSlot(row, col.Key);
            return predicate(new ArcDataGridEditContext(row.Id, rowIndex, col, slot.Typed, slot.Text, typedMap, textMap));
        }

        return true;
    }

    private static void BuildRowMaps(
        TrackedRow row,
        IReadOnlyList<ArcDataGridColumn>? cols,
        out Dictionary<string, ArcDataGridCellValue> typedMap,
        out Dictionary<string, string> textMap)
    {
        var cap = Math.Max(row.Current.Count, cols?.Count ?? 0);
        typedMap = new Dictionary<string, ArcDataGridCellValue>(cap, StringComparer.Ordinal);
        textMap = new Dictionary<string, string>(cap, StringComparer.Ordinal);
        foreach (var kv in row.Current)
        {
            typedMap[kv.Key] = kv.Value.Typed;
            textMap[kv.Key] = kv.Value.Text;
        }
        if (cols is not null)
        {
            for (var c = 0; c < cols.Count; c++)
            {
                var key = cols[c].Key;
                if (!typedMap.ContainsKey(key))
                {
                    typedMap[key] = ArcDataGridCellValue.Null;
                    textMap[key] = string.Empty;
                }
            }
        }
    }

    private static void BuildCandidateRowMaps(
        TrackedRow row,
        IReadOnlyList<ArcDataGridColumn>? cols,
        string candidateKey,
        ArcDataGridCellValue candidateTyped,
        string candidateText,
        out Dictionary<string, ArcDataGridCellValue> typedMap,
        out Dictionary<string, string> textMap)
    {
        BuildRowMaps(row, cols, out typedMap, out textMap);
        typedMap[candidateKey] = candidateTyped;
        textMap[candidateKey] = candidateText;
    }

    private List<ArcDataGridRowValidationIssue> EvaluateRowRulesCandidate(
        string rowId,
        int rowIndex,
        IReadOnlyDictionary<string, ArcDataGridCellValue> typedMap,
        IReadOnlyDictionary<string, string> textMap)
    {
        var rules = RowValidators;
        if (rules is null || rules.Count == 0) return [];

        var ctx = new ArcDataGridRowValidationContext(rowId, rowIndex, typedMap, textMap);
        var issues = new List<ArcDataGridRowValidationIssue>();
        for (var i = 0; i < rules.Count; i++)
        {
            var res = rules[i].Evaluate(in ctx);
            for (var j = 0; j < res.Count; j++)
            {
                if (!string.IsNullOrWhiteSpace(res[j].Message))
                {
                    issues.Add(res[j]);
                }
            }
        }
        return issues;
    }

    private void EvaluateRowRulesIntoStore(
        string rowId,
        int rowIndex,
        IReadOnlyList<ArcDataGridColumn> cols,
        IReadOnlyDictionary<string, ArcDataGridCellValue> typedMap,
        IReadOnlyDictionary<string, string> textMap)
    {
        var issues = EvaluateRowRulesCandidate(rowId, rowIndex, typedMap, textMap);
        if (issues.Count == 0 || cols.Count == 0) return;

        var fallbackKey = cols[0].Key;
        for (var i = 0; i < issues.Count; i++)
        {
            var targetKey = string.IsNullOrEmpty(issues[i].ColumnKey) ? fallbackKey : issues[i].ColumnKey!;
            _rowErrors[new CellCoordKey(rowId, targetKey)] = issues[i].Message;
        }
    }

    private string? ResolveCellError(string rowId, string columnKey)
    {
        var coord = new CellCoordKey(rowId, columnKey);
        if (_cellErrors.TryGetValue(coord, out var cellMsg)) return cellMsg;
        if (_rowErrors.TryGetValue(coord, out var rowMsg)) return rowMsg;
        return null;
    }

    private void ClearRowValidationErrors(string rowId)
    {
        RemoveCoordKeysByRow(_cellErrors, rowId);
        RemoveCoordKeysByRow(_rowErrors, rowId);
    }

    private void ClearRowRuleErrorsOnly(string rowId)
        => RemoveCoordKeysByRow(_rowErrors, rowId);

    private static void RemoveCoordKeysByRow<TValue>(Dictionary<CellCoordKey, TValue> dict, string rowId)
    {
        if (dict.Count == 0) return;
        List<CellCoordKey>? toRemove = null;
        foreach (var key in dict.Keys)
        {
            if (string.Equals(key.RowId, rowId, StringComparison.Ordinal))
            {
                toRemove ??= [];
                toRemove.Add(key);
            }
        }
        if (toRemove is not null)
        {
            for (var i = 0; i < toRemove.Count; i++) dict.Remove(toRemove[i]);
        }
    }

    private void CancelRowAsyncValidations(string rowId)
    {
        if (_asyncValidations.Count == 0) return;
        List<CellCoordKey>? keys = null;
        foreach (var key in _asyncValidations.Keys)
        {
            if (string.Equals(key.RowId, rowId, StringComparison.Ordinal))
            {
                keys ??= [];
                keys.Add(key);
            }
        }
        if (keys is not null)
        {
            for (var i = 0; i < keys.Count; i++)
            {
                if (_asyncValidations.Remove(keys[i], out var pending))
                {
                    pending.CancelAndDispose();
                }
            }
        }
    }

    private void CancelAllAsyncValidations()
    {
        if (_asyncValidations.Count == 0) return;
        foreach (var kv in _asyncValidations)
        {
            kv.Value.CancelAndDispose();
        }
        _asyncValidations.Clear();
    }

    private string GenerateUniqueRowId()
    {
        string candidate;
        do
        {
            candidate = string.Format(CultureInfo.InvariantCulture, "row-{0}", ++_nextRowIdSeq);
        }
        while (_trackedRowById.ContainsKey(candidate));
        return candidate;
    }

    private string EnsureUniqueRowId(string desired)
    {
        if (!_trackedRowById.ContainsKey(desired)) return desired;
        string candidate;
        do
        {
            candidate = string.Format(CultureInfo.InvariantCulture, "{0}-{1}", desired, ++_nextRowIdSeq);
        }
        while (_trackedRowById.ContainsKey(candidate));
        return candidate;
    }

    private static int FindColumnIndex(IReadOnlyList<ArcDataGridColumn> cols, string columnKey)
    {
        for (var i = 0; i < cols.Count; i++)
        {
            if (string.Equals(cols[i].Key, columnKey, StringComparison.Ordinal))
            {
                return i;
            }
        }
        return -1;
    }

    private ArcDataGridVisualRow BuildDataVisualRow(
        TrackedRow row,
        int dataRowIndex,
        List<(ArcDataGridColumn Col, int RawIndex, ArcDataGridColumnPin Pin, float WidthPx)> visCols,
        int selR,
        int selC,
        bool hasRange,
        int minR,
        int maxR,
        int minC,
        int maxC,
        int editR,
        int editC,
        int revision,
        bool isPinnedTop)
    {
        var cells = new ArcDataGridCellView[visCols.Count];
        var rowState = ComputeRowState(row);

        for (var i = 0; i < visCols.Count; i++)
        {
            var (col, c, pin, width) = visCols[i];
            var isActive = dataRowIndex == selR && c == selC;
            var isInRange = hasRange && dataRowIndex >= minR && dataRowIndex <= maxR && c >= minC && c <= maxC;
            var isEditing = dataRowIndex == editR && c == editC;
            var alignRight = col.Align == ArcDataGridColumnAlign.Right || (col.IsEffectivelyNumeric && col.Align == ArcDataGridColumnAlign.Left);
            var alignCenter = col.Align == ArcDataGridColumnAlign.Center;

            var slot = ResolveCellSlot(row, col.Key);
            var isReadOnly = !CanEditTrackedCell(row, dataRowIndex, col);
            var isDirty = IsCellModified(row, col);
            var errorMsg = ResolveCellError(row.Id, col.Key);
            var hasError = !string.IsNullOrEmpty(errorMsg);
            var isValidating = _asyncValidations.ContainsKey(new CellCoordKey(row.Id, col.Key));
            var isBool = col.DataType == ArcDataGridColumnDataType.Boolean && col.CellTemplate is null;
            var boolChecked = isBool && slot.Typed.TryGetBoolean(out var bv) && bv;
            var isMultiline = col.DataType == ArcDataGridColumnDataType.Multiline;
            var hasEnumOptions = col.DataType == ArcDataGridColumnDataType.Enum && col.EnumOptions is { Count: > 0 };

            WowComponent? customCell = null;
            if (!isEditing && col.CellTemplate is { } cellFactory)
            {
                var coord = new CellCoordKey(row.Id, col.Key);
                if (_cellTemplateCache.TryGetValue(coord, out var cached) && cached.Revision == revision)
                {
                    customCell = cached.Component;
                }
                else
                {
                    customCell = cellFactory(new ArcDataGridCellRenderContext(
                        row.Id,
                        dataRowIndex,
                        c,
                        col,
                        slot.Typed,
                        slot.Text,
                        isReadOnly,
                        isDirty,
                        hasError,
                        errorMsg));
                    _cellTemplateCache[coord] = (revision, customCell);
                }
            }

            cells[i] = new ArcDataGridCellView(
                RowIndex: dataRowIndex,
                ColIndex: c,
                CellKey: $"{row.Id}::{col.Key}",
                Value: slot.Text,
                WidthPx: width,
                Pin: pin,
                IsActive: isActive,
                IsInRange: isInRange,
                IsEditing: isEditing,
                AlignRight: alignRight,
                AlignCenter: alignCenter,
                IsReadOnly: isReadOnly,
                IsDirty: isDirty,
                HasError: hasError,
                IsValidating: isValidating,
                ErrorMessage: errorMsg,
                IsBoolean: isBool,
                BooleanChecked: boolChecked,
                IsMultiline: isMultiline,
                HasEnumOptions: hasEnumOptions,
                CustomCellComponent: customCell,
                CustomEditorComponent: isEditing ? _activeCustomEditor : null);
        }

        var canExpand = HasRowDetails;
        var isExpanded = canExpand && _expandedDetailRowIds.Contains(row.Id);
        var isDetailLoading = false;
        string? detailErr = null;
        WowComponent? detailComp = null;

        if (isExpanded)
        {
            EnsureRowDetailLoaded(row);
            if (_lazyDetails.TryGetValue(row.Id, out var dSlot))
            {
                isDetailLoading = dSlot.IsLoading;
                detailErr = dSlot.Error;
                detailComp = dSlot.Component;
            }
        }

        var keyPrefix = isPinnedTop ? "pinrow" : "row";
        return new ArcDataGridVisualRow(
            Key: $"{keyPrefix}::{row.Id}",
            RowId: row.Id,
            IsGroupHeader: false,
            GroupKey: string.Empty,
            GroupTitle: string.Empty,
            GroupSummaryText: string.Empty,
            GroupDepth: 0,
            GroupCount: 0,
            IsCollapsed: false,
            DataRowIndex: dataRowIndex,
            RowNumberText: (dataRowIndex + 1).ToString(CultureInfo.InvariantCulture),
            IsRowSelected: hasRange && dataRowIndex >= minR && dataRowIndex <= maxR,
            IsPinnedTop: isPinnedTop,
            CanExpandDetail: canExpand,
            IsDetailExpanded: isExpanded,
            IsDetailLoading: isDetailLoading,
            DetailErrorText: detailErr,
            DetailComponent: detailComp,
            RowState: rowState,
            Cells: cells);
    }

    private static CellValueSlot ResolveCellSlot(TrackedRow row, string columnKey)
        => row.Current.TryGetValue(columnKey, out var slot) ? slot : new CellValueSlot(ArcDataGridCellValue.Null, string.Empty);

    private static string ResolveCellText(TrackedRow row, string columnKey)
        => row.Current.TryGetValue(columnKey, out var slot) ? slot.Text : string.Empty;

    private string? ResolveValidGroupColumnKey()
    {
        var keys = ResolveEffectiveGroupKeys();
        return keys.Count > 0 ? keys[0] : null;
    }

    private List<TrackedRow> BuildOrderedRows()
    {
        EnsureBaselineSynced();
        if (_trackedRows.Count == 0) return [];

        var list = new List<TrackedRow>(_trackedRows.Count);
        for (var i = 0; i < _trackedRows.Count; i++)
        {
            var r = _trackedRows[i];
            if (!r.IsDeleted && RowMatchesAllActiveFilters(r))
            {
                list.Add(r);
            }
        }
        if (list.Count == 0) return list;

        if (!IsRemoteMode && list.Count > 1)
        {
            var sorts = GetEffectiveSortDescriptors();
            if (sorts.Length > 0)
            {
                var sortCols = new (string Key, ArcDataGridColumn? Col, int Sign)[sorts.Length];
                for (var s = 0; s < sorts.Length; s++)
                {
                    sortCols[s] = (
                        sorts[s].ColumnKey,
                        FindRawColumn(sorts[s].ColumnKey),
                        sorts[s].Direction == ArcDataGridSortDirection.Ascending ? 1 : -1);
                }

                list.Sort((a, b) =>
                {
                    for (var s = 0; s < sortCols.Length; s++)
                    {
                        var (key, col, sign) = sortCols[s];
                        var sa = ResolveCellSlot(a, key);
                        var sb = ResolveCellSlot(b, key);
                        var cmp = col is not null
                            ? ArcDataGridValueParser.CompareValues(col, sa.Typed, sa.Text, sb.Typed, sb.Text)
                            : string.Compare(sa.Text, sb.Text, StringComparison.OrdinalIgnoreCase);
                        if (cmp != 0) return cmp * sign;
                    }
                    return string.Compare(a.Id, b.Id, StringComparison.Ordinal);
                });
            }
        }

        var groupKeys = ResolveEffectiveGroupKeys();
        if (groupKeys.Count > 0 && list.Count > 1)
        {
            return OrderRowsByGroupHierarchy(list, groupKeys, depth: 0);
        }

        return list;
    }

    private static List<TrackedRow> OrderRowsByGroupHierarchy(List<TrackedRow> input, List<string> groupKeys, int depth)
    {
        if (depth >= groupKeys.Count || input.Count <= 1) return input;

        var keyCol = groupKeys[depth];
        var groupOrder = new List<string>(8);
        var buckets = new Dictionary<string, List<TrackedRow>>(StringComparer.Ordinal);
        for (var i = 0; i < input.Count; i++)
        {
            var g = NormalizeGroupLabel(ResolveCellText(input[i], keyCol));
            if (!buckets.TryGetValue(g, out var bucket))
            {
                bucket = [with(4)];
                buckets[g] = bucket;
                groupOrder.Add(g);
            }
            bucket.Add(input[i]);
        }

        var grouped = new List<TrackedRow>(input.Count);
        for (var gIdx = 0; gIdx < groupOrder.Count; gIdx++)
        {
            var sub = OrderRowsByGroupHierarchy(buckets[groupOrder[gIdx]], groupKeys, depth + 1);
            for (var b = 0; b < sub.Count; b++)
            {
                grouped.Add(sub[b]);
            }
        }
        return grouped;
    }

    private void PruneCollapsedGroups()
    {
        if (_collapsedGroups.Count == 0) return;
        var groupKeyCol = ResolveValidGroupColumnKey();
        if (groupKeyCol is null || _trackedRows.Count == 0)
        {
            _collapsedGroups.Clear();
            return;
        }

        var present = new HashSet<string>(StringComparer.Ordinal);
        for (var i = 0; i < _trackedRows.Count; i++)
        {
            if (!_trackedRows[i].IsDeleted)
            {
                present.Add(NormalizeGroupLabel(ResolveCellText(_trackedRows[i], groupKeyCol)));
            }
        }
        _collapsedGroups.IntersectWith(present);
    }

    private int FindFirstVisibleRow(List<TrackedRow> ordered)
    {
        if (ordered.Count == 0) return -1;
        var groupKeyCol = ResolveValidGroupColumnKey();
        if (groupKeyCol is null || _collapsedGroups.Count == 0) return 0;

        for (var r = 0; r < ordered.Count; r++)
        {
            var g = NormalizeGroupLabel(ResolveCellText(ordered[r], groupKeyCol));
            if (!_collapsedGroups.Contains(g))
            {
                return r;
            }
        }
        return -1;
    }

    private int StepVisibleRow(List<TrackedRow> ordered, int fromRow, int delta)
    {
        if (ordered.Count == 0) return -1;
        var clamped = Math.Clamp(fromRow, 0, ordered.Count - 1);
        var groupKeyCol = ResolveValidGroupColumnKey();
        if (groupKeyCol is null || _collapsedGroups.Count == 0)
        {
            return Math.Clamp(clamped + delta, 0, ordered.Count - 1);
        }

        var step = delta >= 0 ? 1 : -1;
        var idx = clamped + step;
        while (idx >= 0 && idx < ordered.Count)
        {
            var g = NormalizeGroupLabel(ResolveCellText(ordered[idx], groupKeyCol));
            if (!_collapsedGroups.Contains(g))
            {
                return idx;
            }
            idx += step;
        }
        return clamped;
    }

    private string FormatSelectionMatrix(bool asCsv)
    {
        var cols = Columns;
        var ordered = BuildOrderedRows();
        var r1 = _selectedRow.Peek();
        var r2 = _selectionEndRow.Peek();
        var c1 = _selectedCol.Peek();
        var c2 = _selectionEndCol.Peek();

        if (cols is null || cols.Count == 0 || ordered.Count == 0 || r1 < 0 || c1 < 0)
        {
            return string.Empty;
        }

        var endR = r2 >= 0 ? r2 : r1;
        var endC = c2 >= 0 ? c2 : c1;
        var minR = Math.Clamp(Math.Min(r1, endR), 0, ordered.Count - 1);
        var maxR = Math.Clamp(Math.Max(r1, endR), 0, ordered.Count - 1);
        var minC = Math.Clamp(Math.Min(c1, endC), 0, cols.Count - 1);
        var maxC = Math.Clamp(Math.Max(c1, endC), 0, cols.Count - 1);

        var sb = new StringBuilder((maxR - minR + 1) * (maxC - minC + 1) * 16);
        for (var r = minR; r <= maxR; r++)
        {
            if (r > minR) sb.Append('\n');
            var row = ordered[r];
            for (var c = minC; c <= maxC; c++)
            {
                if (c > minC) sb.Append(asCsv ? ',' : '\t');
                var text = ResolveCellText(row, cols[c].Key);
                if (asCsv) AppendCsvField(sb, text);
                else AppendTsvField(sb, text);
            }
        }
        return sb.ToString();
    }

    private static string NormalizeGroupLabel(string raw)
        => string.IsNullOrWhiteSpace(raw) ? "(Empty)" : raw;

    private static void AppendCsvField(StringBuilder sb, string? value)
    {
        if (string.IsNullOrEmpty(value)) return;

        var needsQuotes = false;
        for (var i = 0; i < value.Length; i++)
        {
            var ch = value[i];
            if (ch is ',' or '"' or '\r' or '\n')
            {
                needsQuotes = true;
                break;
            }
        }

        if (!needsQuotes)
        {
            sb.Append(value);
            return;
        }

        sb.Append('"');
        for (var i = 0; i < value.Length; i++)
        {
            var ch = value[i];
            if (ch == '"')
            {
                sb.Append('"');
            }
            sb.Append(ch);
        }
        sb.Append('"');
    }

    private void HandleColumnDragStart(RoutedEvent evt, int colIndex)
    {
        if (!AllowColumnReorder || evt.DataTransfer is not { } dt) return;
        dt.AllowedEffects = DragDropEffect.Move;
        dt.SetData(ColumnDragFormat, colIndex.ToString(CultureInfo.InvariantCulture));
        dt.LocalPayload = new GridDragToken(IsColumn: true, SourceIndex: colIndex);
        evt.StopPropagation();
    }

    private void HandleColumnDragOver(RoutedEvent evt, int targetColIndex)
    {
        if (!AllowColumnReorder || evt.DataTransfer?.LocalPayload is not GridDragToken { IsColumn: true } token || token.SourceIndex == targetColIndex)
        {
            return;
        }
        evt.DataTransfer.DropEffect = DragDropEffect.Move;
        evt.PreventDefault();
        evt.StopPropagation();
    }

    private void HandleColumnDrop(RoutedEvent evt, int targetColIndex)
    {
        if (!AllowColumnReorder || evt.DataTransfer?.LocalPayload is not GridDragToken { IsColumn: true } token || token.SourceIndex == targetColIndex)
        {
            return;
        }
        _ = MoveColumn(token.SourceIndex, targetColIndex);
        evt.DataTransfer.DropEffect = DragDropEffect.Move;
        evt.PreventDefault();
        evt.StopPropagation();
    }

    private void HandleRowDragStart(RoutedEvent evt, int rowIndex)
    {
        if (!AllowRowReorder || evt.DataTransfer is not { } dt) return;
        dt.AllowedEffects = DragDropEffect.Move;
        dt.SetData(RowDragFormat, rowIndex.ToString(CultureInfo.InvariantCulture));
        dt.LocalPayload = new GridDragToken(IsColumn: false, SourceIndex: rowIndex);
        evt.StopPropagation();
    }

    private void HandleRowDragOver(RoutedEvent evt, int targetRowIndex)
    {
        if (!AllowRowReorder || evt.DataTransfer?.LocalPayload is not GridDragToken { IsColumn: false } token || token.SourceIndex == targetRowIndex)
        {
            return;
        }
        evt.DataTransfer.DropEffect = DragDropEffect.Move;
        evt.PreventDefault();
        evt.StopPropagation();
    }

    private void HandleRowDrop(RoutedEvent evt, int targetRowIndex)
    {
        if (!AllowRowReorder || evt.DataTransfer?.LocalPayload is not GridDragToken { IsColumn: false } token || token.SourceIndex == targetRowIndex)
        {
            return;
        }
        _ = MoveRow(token.SourceIndex, targetRowIndex);
        evt.DataTransfer.DropEffect = DragDropEffect.Move;
        evt.PreventDefault();
        evt.StopPropagation();
    }

    private void HandleGridDragOver(RoutedEvent evt)
    {
        if (evt.DataTransfer is not { HasFiles: true } dt)
        {
            _isFileDragOver.Value = false;
            return;
        }
        _isFileDragOver.Value = true;
        dt.DropEffect = DragDropEffect.Copy;
        evt.PreventDefault();
        evt.StopPropagation();
    }

    private void HandleGridDragLeave(RoutedEvent evt)
    {
        _ = evt;
        _isFileDragOver.Value = false;
    }

    private void HandleGridDragEnd(RoutedEvent evt)
    {
        _ = evt;
        _isFileDragOver.Value = false;
    }

    private void HandleGridDrop(RoutedEvent evt)
    {
        _isFileDragOver.Value = false;
        if (evt.DataTransfer is not { HasFiles: true } dt) return;

        OnFilesDropped?.Invoke(dt.Files);
        for (var i = 0; i < dt.Files.Count; i++)
        {
            var file = dt.Files[i];
            var ext = Path.GetExtension(!string.IsNullOrWhiteSpace(file.Name) ? file.Name : file.Path);
            if (!ext.Equals(".csv", StringComparison.OrdinalIgnoreCase)
                && !ext.Equals(".tsv", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            string? text = null;
            if (file.ContentBytes is { Length: > 0 } raw)
            {
                text = Encoding.UTF8.GetString(raw);
            }
            else if (!string.IsNullOrWhiteSpace(file.Path) && File.Exists(file.Path))
            {
                try
                {
                    text = File.ReadAllText(file.Path, Encoding.UTF8);
                }
                catch
                {
                    // Ignore unreadable local paths.
                }
            }

            if (!string.IsNullOrWhiteSpace(text))
            {
                _ = ImportDelimitedText(text, ext.Equals(".tsv", StringComparison.OrdinalIgnoreCase) ? '\t' : ',');
                break;
            }
        }

        dt.DropEffect = DragDropEffect.Copy;
        evt.PreventDefault();
        evt.StopPropagation();
    }

    private sealed record GridDragToken(bool IsColumn, int SourceIndex);

    private static string AllocateUniqueColumnKey(string baseKey, HashSet<string> usedKeys)
    {
        if (usedKeys.Add(baseKey))
        {
            return baseKey;
        }

        var suffix = 2;
        while (true)
        {
            var candidate = string.Create(CultureInfo.InvariantCulture, $"{baseKey}_{suffix}");
            if (usedKeys.Add(candidate))
            {
                return candidate;
            }
            suffix++;
        }
    }

    private static bool MatchesExistingHeader(List<string> row, IReadOnlyList<ArcDataGridColumn> cols)
    {
        if (row.Count == 0 || cols.Count == 0) return false;
        var limit = Math.Min(row.Count, cols.Count);
        for (var i = 0; i < limit; i++)
        {
            var token = row[i].Trim();
            if (!string.Equals(token, cols[i].Title, StringComparison.OrdinalIgnoreCase)
                && !string.Equals(token, cols[i].Key, StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }
        }
        return true;
    }

    /// <summary>
    /// Parses TSV/CSV matrix text preserving single empty cells (e.g. a lone blank line or empty tab cell)
    /// while trimming only a single trailing newline emitted by spreadsheet clipboard copies.
    /// </summary>
    private static List<List<string>> ParseMatrixPreservingEmptyCells(string content, char delimiter)
    {
        var trimmedEnd = content;
        if (trimmedEnd.EndsWith("\r\n", StringComparison.Ordinal))
        {
            trimmedEnd = trimmedEnd[..^2];
        }
        else if (trimmedEnd.EndsWith('\n') || trimmedEnd.EndsWith('\r'))
        {
            trimmedEnd = trimmedEnd[..^1];
        }

        var rows = new List<List<string>>(16);
        var currentRow = new List<string>(8);
        var field = new StringBuilder(32);
        var inQuotes = false;

        for (var i = 0; i < trimmedEnd.Length; i++)
        {
            var ch = trimmedEnd[i];
            if (inQuotes)
            {
                if (ch == '"')
                {
                    if (i + 1 < trimmedEnd.Length && trimmedEnd[i + 1] == '"')
                    {
                        field.Append('"');
                        i++;
                    }
                    else
                    {
                        inQuotes = false;
                    }
                }
                else
                {
                    field.Append(ch);
                }
            }
            else if (ch == '"' && field.Length == 0)
            {
                inQuotes = true;
            }
            else if (ch == delimiter)
            {
                currentRow.Add(field.ToString());
                field.Clear();
            }
            else if (ch is '\r' or '\n')
            {
                if (ch == '\r' && i + 1 < trimmedEnd.Length && trimmedEnd[i + 1] == '\n') i++;
                currentRow.Add(field.ToString());
                field.Clear();
                rows.Add(currentRow);
                currentRow = [with(8)];
            }
            else
            {
                field.Append(ch);
            }
        }

        currentRow.Add(field.ToString());
        rows.Add(currentRow);
        return rows;
    }

    private static List<List<string>> ParseDelimitedLines(string content, char delimiter)
    {
        var rows = new List<List<string>>(16);
        var currentRow = new List<string>(8);
        var field = new StringBuilder(32);
        var inQuotes = false;

        for (var i = 0; i < content.Length; i++)
        {
            var ch = content[i];
            if (inQuotes)
            {
                if (ch == '"')
                {
                    if (i + 1 < content.Length && content[i + 1] == '"')
                    {
                        field.Append('"');
                        i++;
                    }
                    else
                    {
                        inQuotes = false;
                    }
                }
                else
                {
                    field.Append(ch);
                }
            }
            else if (ch == '"' && field.Length == 0)
            {
                inQuotes = true;
            }
            else if (ch == delimiter)
            {
                currentRow.Add(field.ToString());
                field.Clear();
            }
            else if (ch is '\r' or '\n')
            {
                if (ch == '\r' && i + 1 < content.Length && content[i + 1] == '\n') i++;
                currentRow.Add(field.ToString());
                field.Clear();
                if (currentRow.Count > 1 || (currentRow.Count == 1 && currentRow[0].Length > 0))
                {
                    rows.Add(currentRow);
                    currentRow = [with(8)];
                }
                else
                {
                    currentRow.Clear();
                }
            }
            else
            {
                field.Append(ch);
            }
        }

        if (field.Length > 0 || currentRow.Count > 0)
        {
            currentRow.Add(field.ToString());
            if (currentRow.Count > 1 || (currentRow.Count == 1 && currentRow[0].Length > 0))
            {
                rows.Add(currentRow);
            }
        }

        return rows;
    }

    private static void AppendTsvField(StringBuilder sb, string? value)
    {
        if (string.IsNullOrEmpty(value)) return;
        for (var i = 0; i < value.Length; i++)
        {
            var ch = value[i];
            sb.Append(ch is '\t' or '\r' or '\n' ? ' ' : ch);
        }
    }
}
