using System.Globalization;
using System.Text;
using WowUI.Controls;
using WowUI.Core;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.ArcDesign;

/// <summary>
/// Production spreadsheet-style data grid (<c>ArcDataGrid.wowui</c> + <c>ArcDataGrid.wowui.cs</c>)
/// supporting cell and rectangular range selection, inline cell editing, Fill Down propagation,
/// three-state column sorting, collapsible column grouping, RFC 4180 CSV &amp; TSV export,
/// keyboard navigation, and AntD-calibrated Compact-aware row heights (<c>42px</c> default / <c>32px</c> compact).
/// </summary>
public partial class ArcDataGrid
{
    /// <summary>MIME format key used when dragging <see cref="ArcDataGrid"/> column headers to reorder columns.</summary>
    public const string ColumnDragFormat = "application/x-wowui-datagrid-column";

    /// <summary>MIME format key used when dragging <see cref="ArcDataGrid"/> row handles to reorder rows.</summary>
    public const string RowDragFormat = "application/x-wowui-datagrid-row";

    private readonly record struct CellCoordKey(string RowId, string ColumnKey);

    private readonly Dictionary<CellCoordKey, string> _cellOverrides = [];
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

    private IReadOnlyList<ArcDataGridRow>? _lastSyncedRows;
    private string? _lastGroupByColumnKey;
    private NodeId _gridNode = NodeId.None;
    private NodeId _editorInputNode = NodeId.None;
    private bool _pendingFocusEditor;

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

    /// <summary>Total number of ordered data rows in the current view.</summary>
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
            var cols = Columns;
            if (cols is null || cols.Count == 0) return [];

            var sortKey = _sortColumnKey.Value;
            var sortDir = _sortDirection.Value;
            var result = new ArcDataGridHeaderCellView[cols.Count];

            for (var c = 0; c < cols.Count; c++)
            {
                var col = cols[c];
                var isSorted = col.Sortable
                    && sortDir != ArcDataGridSortDirection.None
                    && string.Equals(sortKey, col.Key, StringComparison.Ordinal);

                var indicator = !col.Sortable
                    ? string.Empty
                    : isSorted
                        ? (sortDir == ArcDataGridSortDirection.Ascending ? "▲" : "▼")
                        : "⇅";

                var width = float.IsFinite(col.WidthPx) && col.WidthPx >= 40f ? col.WidthPx : 128f;
                var alignRight = col.Align == ArcDataGridColumnAlign.Right || (col.Numeric && col.Align == ArcDataGridColumnAlign.Left);
                var alignCenter = col.Align == ArcDataGridColumnAlign.Center;

                result[c] = new ArcDataGridHeaderCellView(
                    ColIndex: c,
                    Key: col.Key,
                    Title: col.Title,
                    SortIndicator: indicator,
                    WidthPx: width,
                    Sortable: col.Sortable,
                    IsSorted: isSorted,
                    AlignRight: alignRight,
                    AlignCenter: alignCenter);
            }
            return result;
        }
    }

    internal ArcDataGridVisualRow[] VisualRows
    {
        get
        {
            _ = _revision.Value;
            var cols = Columns;
            var ordered = BuildOrderedRows();
            if (ordered.Count == 0) return [];

            var colCount = cols?.Count ?? 0;
            var selR = _selectedRow.Value;
            var selC = _selectedCol.Value;
            var endR = _selectionEndRow.Value;
            var endC = _selectionEndCol.Value;
            var hasRange = selR >= 0 && selC >= 0 && endR >= 0 && endC >= 0;
            var minR = hasRange ? Math.Min(selR, endR) : -1;
            var maxR = hasRange ? Math.Max(selR, endR) : -1;
            var minC = hasRange ? Math.Min(selC, endC) : -1;
            var maxC = hasRange ? Math.Max(selC, endC) : -1;
            var editR = _editingRow.Value;
            var editC = _editingCol.Value;

            var groupKeyCol = ResolveValidGroupColumnKey();
            var visual = new List<ArcDataGridVisualRow>(ordered.Count + 8);

            if (groupKeyCol is not null)
            {
                var groupCounts = new Dictionary<string, int>(StringComparer.Ordinal);
                for (var r = 0; r < ordered.Count; r++)
                {
                    var g = NormalizeGroupLabel(ResolveCellValue(ordered[r], groupKeyCol));
                    groupCounts[g] = groupCounts.TryGetValue(g, out var cnt) ? cnt + 1 : 1;
                }

                string? lastGroup = null;
                for (var r = 0; r < ordered.Count; r++)
                {
                    var row = ordered[r];
                    var g = NormalizeGroupLabel(ResolveCellValue(row, groupKeyCol));
                    var isCollapsed = _collapsedGroups.Contains(g);

                    if (!string.Equals(lastGroup, g, StringComparison.Ordinal))
                    {
                        lastGroup = g;
                        visual.Add(new ArcDataGridVisualRow(
                            Key: $"grp::{g}",
                            IsGroupHeader: true,
                            GroupKey: g,
                            GroupTitle: g,
                            GroupCount: groupCounts[g],
                            IsCollapsed: isCollapsed,
                            DataRowIndex: -1,
                            RowNumberText: string.Empty,
                            IsRowSelected: false,
                            Cells: []));
                    }

                    if (!isCollapsed)
                    {
                        visual.Add(BuildDataVisualRow(row, r, cols, colCount, selR, selC, hasRange, minR, maxR, minC, maxC, editR, editC));
                    }
                }
            }
            else
            {
                for (var r = 0; r < ordered.Count; r++)
                {
                    visual.Add(BuildDataVisualRow(ordered[r], r, cols, colCount, selR, selC, hasRange, minR, maxR, minC, maxC, editR, editC));
                }
            }

            return visual.ToArray();
        }
    }

    /// <summary>Returns the resolved cell value (including unsaved/committed edits) at ordered view coordinates.</summary>
    public string GetCellValue(int rowIndex, int colIndex)
    {
        var cols = Columns;
        var ordered = BuildOrderedRows();
        if (cols is null || rowIndex < 0 || rowIndex >= ordered.Count || colIndex < 0 || colIndex >= cols.Count)
        {
            return string.Empty;
        }
        return ResolveCellValue(ordered[rowIndex], cols[colIndex].Key);
    }

    /// <summary>Returns the resolved cell value for a specific <paramref name="rowId"/> and <paramref name="columnKey"/>.</summary>
    public string GetCellValue(string rowId, string columnKey)
    {
        if (string.IsNullOrEmpty(rowId) || string.IsNullOrEmpty(columnKey)) return string.Empty;
        if (_cellOverrides.TryGetValue(new CellCoordKey(rowId, columnKey), out var edited))
        {
            return edited;
        }

        var rows = Rows;
        if (rows is null) return string.Empty;
        for (var i = 0; i < rows.Count; i++)
        {
            if (string.Equals(rows[i].Id, rowId, StringComparison.Ordinal))
            {
                return rows[i].GetCellValue(columnKey);
            }
        }
        return string.Empty;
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

    /// <summary>Opens the inline cell editor for (<paramref name="row"/>, <paramref name="col"/>) when editable.</summary>
    public void BeginEdit(int row, int col)
    {
        if (!Editable) return;
        var cols = Columns;
        var ordered = BuildOrderedRows();
        if (cols is null || row < 0 || row >= ordered.Count || col < 0 || col >= cols.Count) return;
        if (!cols[col].Editable) return;

        var current = ResolveCellValue(ordered[row], cols[col].Key);
        _editorModel.SetText(current, recordUndo: false);
        var selectionChanged = _selectedRow.Peek() != row
            || _selectedCol.Peek() != col
            || _selectionEndRow.Peek() != row
            || _selectionEndCol.Peek() != col;

        _pendingFocusEditor = true;
        ReactiveScheduler.Current.Batch(() =>
        {
            _selectedRow.Value = row;
            _selectedCol.Value = col;
            _selectionEndRow.Value = row;
            _selectionEndCol.Value = col;
            _editDraft.Value = current;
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

    /// <summary>Commits <paramref name="value"/> to the currently edited cell and closes the editor.</summary>
    public void CommitEdit(string value) => CommitEditCore(value, restoreFocus: true);

    private void CommitEditCore(string value, bool restoreFocus)
    {
        var editRow = _editingRow.Peek();
        var editCol = _editingCol.Peek();
        if (editRow < 0 || editCol < 0) return;

        var cols = Columns;
        var ordered = BuildOrderedRows();
        if (cols is null || editRow >= ordered.Count || editCol >= cols.Count || !Editable || !cols[editCol].Editable)
        {
            CancelEditCore(restoreFocus);
            return;
        }

        var nextValue = value ?? string.Empty;
        var targetRow = ordered[editRow];
        var targetCol = cols[editCol];
        _lastSyncedRows = Rows;
        _cellOverrides[new CellCoordKey(targetRow.Id, targetCol.Key)] = nextValue;

        _pendingFocusEditor = false;
        ClearEditorCaretState();
        _editorModel.SetText(string.Empty, recordUndo: false);
        ReactiveScheduler.Current.Batch(() =>
        {
            _editingRow.Value = -1;
            _editingCol.Value = -1;
            _editDraft.Value = string.Empty;
            _revision.Value = _revision.Peek() + 1;
        });

        OnCellEdited?.Invoke(editRow, editCol, nextValue);
        if (restoreFocus)
        {
            RestoreGridFocus();
        }
    }

    /// <summary>Commits the active <see cref="EditDraft"/> to the currently edited cell.</summary>
    public void CommitEdit() => CommitEdit(_editDraft.Peek());

    /// <summary>Cancels inline editing without modifying the cell value.</summary>
    public void CancelEdit() => CancelEditCore(restoreFocus: true);

    private void CancelEditCore(bool restoreFocus)
    {
        if (_editingRow.Peek() < 0 && _editingCol.Peek() < 0) return;
        _pendingFocusEditor = false;
        ClearEditorCaretState();
        _editorModel.SetText(string.Empty, recordUndo: false);
        ReactiveScheduler.Current.Batch(() =>
        {
            _editingRow.Value = -1;
            _editingCol.Value = -1;
            _editDraft.Value = string.Empty;
        });
        if (restoreFocus)
        {
            RestoreGridFocus();
        }
    }

    /// <summary>
    /// Copies the top row values of the active selection range down into every subsequent row in the range,
    /// skipping read-only columns and firing <see cref="OnCellEdited"/> for each updated cell.
    /// </summary>
    public void FillDown()
    {
        if (!Editable) return;
        var cols = Columns;
        var ordered = BuildOrderedRows();
        if (cols is null || cols.Count == 0 || ordered.Count == 0) return;

        var r1 = _selectedRow.Peek();
        var r2 = _selectionEndRow.Peek();
        var c1 = _selectedCol.Peek();
        var c2 = _selectionEndCol.Peek();
        if (r1 < 0 || r2 < 0 || c1 < 0 || c2 < 0) return;

        var minR = Math.Clamp(Math.Min(r1, r2), 0, ordered.Count - 1);
        var maxR = Math.Clamp(Math.Max(r1, r2), 0, ordered.Count - 1);
        var minC = Math.Clamp(Math.Min(c1, c2), 0, cols.Count - 1);
        var maxC = Math.Clamp(Math.Max(c1, c2), 0, cols.Count - 1);
        if (maxR <= minR) return;

        CancelEdit();
        _lastSyncedRows = Rows;

        var edits = new List<(int Row, int Col, string Value)>((maxR - minR) * (maxC - minC + 1));
        for (var c = minC; c <= maxC; c++)
        {
            var col = cols[c];
            if (!col.Editable) continue;

            var sourceValue = ResolveCellValue(ordered[minR], col.Key);
            for (var r = minR + 1; r <= maxR; r++)
            {
                _cellOverrides[new CellCoordKey(ordered[r].Id, col.Key)] = sourceValue;
                edits.Add((r, c, sourceValue));
            }
        }

        if (edits.Count == 0) return;

        _revision.Value = _revision.Peek() + 1;
        if (OnCellEdited is { } handler)
        {
            for (var i = 0; i < edits.Count; i++)
            {
                var (row, col, val) = edits[i];
                handler(row, col, val);
            }
        }
    }

    /// <summary>
    /// Cycles sorting for <paramref name="columnKey"/> (<c>None -&gt; Ascending -&gt; Descending -&gt; None</c>),
    /// or clears sorting when <paramref name="columnKey"/> is null or empty.
    /// </summary>
    public void SortBy(string? columnKey)
    {
        if (string.IsNullOrWhiteSpace(columnKey))
        {
            CancelEdit();
            ReactiveScheduler.Current.Batch(() =>
            {
                _sortColumnKey.Value = null;
                _sortDirection.Value = ArcDataGridSortDirection.None;
                _revision.Value = _revision.Peek() + 1;
            });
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
        var nextDir = !string.Equals(curKey, columnKey, StringComparison.Ordinal)
            ? ArcDataGridSortDirection.Ascending
            : curDir switch
            {
                ArcDataGridSortDirection.None => ArcDataGridSortDirection.Ascending,
                ArcDataGridSortDirection.Ascending => ArcDataGridSortDirection.Descending,
                _ => ArcDataGridSortDirection.None
            };

        CancelEdit();
        ReactiveScheduler.Current.Batch(() =>
        {
            _sortColumnKey.Value = nextDir == ArcDataGridSortDirection.None ? null : columnKey;
            _sortDirection.Value = nextDir;
            _revision.Value = _revision.Peek() + 1;
        });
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
        var reordered = DragDropReorder.MoveItem(ordered, src, dst);
        _lastSyncedRows = reordered;
        ReactiveScheduler.Current.Batch(() =>
        {
            _sortColumnKey.Value = null;
            _sortDirection.Value = ArcDataGridSortDirection.None;
            Rows = reordered;
            _revision.Value = _revision.Peek() + 1;
        });
        OnRowsReordered?.Invoke(reordered);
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
            var createdCols = new ArcDataGridColumn[header.Count];
            for (var c = 0; c < header.Count; c++)
            {
                var title = string.IsNullOrWhiteSpace(header[c]) ? $"Col{c + 1}" : header[c].Trim();
                createdCols[c] = new ArcDataGridColumn(title, title);
            }
            targetCols = createdCols;
            Columns = createdCols;
            dataStart = 1;
        }
        else
        {
            targetCols = existingCols;
            // Skip header row if it matches existing column titles/keys.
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
                AppendCsvField(sb, ResolveCellValue(row, cols[c].Key));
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
                AppendTsvField(sb, ResolveCellValue(row, cols[c].Key));
            }
        }

        return sb.ToString();
    }

    partial void OnBuilding(ref ComponentMountContext ctx, ref DisposableBag disposables)
    {
        AttachArena(ctx.Arena);
        _lastSyncedRows = Rows;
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
    }

    partial void OnBuilt(ref ComponentMountContext ctx, NodeId rootNode, ref DisposableBag disposables)
    {
        var arena = ctx.Arena;
        var scheduler = ReactiveScheduler.Current;

        disposables.Add(new ReactiveEffect(() =>
        {
            var nextGroupKey = GroupByColumnKey;
            var groupChanged = !string.Equals(nextGroupKey, _lastGroupByColumnKey, StringComparison.Ordinal);
            if (groupChanged)
            {
                _lastGroupByColumnKey = nextGroupKey;
                _collapsedGroups.Clear();
            }

            var nextRows = Rows;
            if (!ReferenceEquals(nextRows, _lastSyncedRows))
            {
                _lastSyncedRows = nextRows;
                _cellOverrides.Clear();
                PruneCollapsedGroups(nextRows);
                CancelEdit();
                _revision.Value = _revision.Peek() + 1;
            }
            else if (groupChanged)
            {
                _revision.Value = _revision.Peek() + 1;
            }
        }, scheduler));

        disposables.Add(new ActionDisposable(ClearEditorCaretState));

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

    private void HandleGridKeyDown(RoutedEvent evt)
    {
        if (IsEditing) return;

        var ordered = BuildOrderedRows();
        var colCount = Columns?.Count ?? 0;
        if (ordered.Count == 0 || colCount == 0) return;

        var vk = (VirtualKey)evt.KeyCode;
        var isShift = (evt.Modifiers & KeyModifiers.Shift) != 0;
        var isCtrl = (evt.Modifiers & KeyModifiers.Control) != 0;

        if (isCtrl && vk == VirtualKey.D)
        {
            evt.PreventDefault();
            FillDown();
            return;
        }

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

    private void HandleEditorBlur(RoutedEvent _)
    {
        if (IsEditing)
        {
            // The user already moved focus elsewhere; pulling it back to the grid would make the next control unreachable by click.
            CommitEditCore(_editDraft.Peek(), restoreFocus: false);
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
        switch (vk)
        {
            case VirtualKey.Enter:
            {
                evt.PreventDefault();
                evt.StopPropagation();
                var r = _editingRow.Peek();
                var c = _editingCol.Peek();
                CommitEdit();
                var ordered = BuildOrderedRows();
                var nextR = StepVisibleRow(ordered, r, +1);
                if (nextR > r && nextR < ordered.Count)
                {
                    SelectCell(nextR, c);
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
                var delta = (evt.Modifiers & KeyModifiers.Shift) != 0 ? -1 : 1;
                CommitEdit();
                var rows = BuildOrderedRows().Count;
                var cols = Columns?.Count ?? 0;
                MoveSelectionHorizontal(delta, rows, cols);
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

    private ArcDataGridVisualRow BuildDataVisualRow(
        ArcDataGridRow row,
        int dataRowIndex,
        IReadOnlyList<ArcDataGridColumn>? cols,
        int colCount,
        int selR,
        int selC,
        bool hasRange,
        int minR,
        int maxR,
        int minC,
        int maxC,
        int editR,
        int editC)
    {
        var cells = new ArcDataGridCellView[colCount];
        for (var c = 0; c < colCount; c++)
        {
            var col = cols![c];
            var width = float.IsFinite(col.WidthPx) && col.WidthPx >= 40f ? col.WidthPx : 128f;
            var isActive = dataRowIndex == selR && c == selC;
            var isInRange = hasRange && dataRowIndex >= minR && dataRowIndex <= maxR && c >= minC && c <= maxC;
            var isEditing = dataRowIndex == editR && c == editC;
            var alignRight = col.Align == ArcDataGridColumnAlign.Right || (col.Numeric && col.Align == ArcDataGridColumnAlign.Left);
            var alignCenter = col.Align == ArcDataGridColumnAlign.Center;

            cells[c] = new ArcDataGridCellView(
                RowIndex: dataRowIndex,
                ColIndex: c,
                CellKey: $"{row.Id}::{col.Key}",
                Value: ResolveCellValue(row, col.Key),
                WidthPx: width,
                IsActive: isActive,
                IsInRange: isInRange,
                IsEditing: isEditing,
                AlignRight: alignRight,
                AlignCenter: alignCenter);
        }

        return new ArcDataGridVisualRow(
            Key: $"row::{row.Id}::{dataRowIndex}",
            IsGroupHeader: false,
            GroupKey: string.Empty,
            GroupTitle: string.Empty,
            GroupCount: 0,
            IsCollapsed: false,
            DataRowIndex: dataRowIndex,
            RowNumberText: (dataRowIndex + 1).ToString(CultureInfo.InvariantCulture),
            IsRowSelected: hasRange && dataRowIndex >= minR && dataRowIndex <= maxR,
            Cells: cells);
    }

    private string ResolveCellValue(ArcDataGridRow row, string columnKey)
    {
        if (_cellOverrides.TryGetValue(new CellCoordKey(row.Id, columnKey), out var edited))
        {
            return edited;
        }
        return row.GetCellValue(columnKey);
    }

    private string? ResolveValidGroupColumnKey()
    {
        var key = GroupByColumnKey;
        if (string.IsNullOrWhiteSpace(key)) return null;
        var cols = Columns;
        if (cols is null) return null;
        for (var i = 0; i < cols.Count; i++)
        {
            if (string.Equals(cols[i].Key, key, StringComparison.Ordinal))
            {
                return cols[i].Key;
            }
        }
        return null;
    }

    private List<ArcDataGridRow> BuildOrderedRows()
    {
        var src = Rows;
        if (src is null || src.Count == 0) return [];

        var list = new List<ArcDataGridRow>(src.Count);
        for (var i = 0; i < src.Count; i++) list.Add(src[i]);

        var sortKey = _sortColumnKey.Peek();
        var sortDir = _sortDirection.Peek();
        if (sortDir != ArcDataGridSortDirection.None && !string.IsNullOrEmpty(sortKey) && list.Count > 1)
        {
            var isNumericCol = false;
            var cols = Columns;
            if (cols is not null)
            {
                for (var c = 0; c < cols.Count; c++)
                {
                    if (string.Equals(cols[c].Key, sortKey, StringComparison.Ordinal))
                    {
                        isNumericCol = cols[c].Numeric;
                        break;
                    }
                }
            }

            var sign = sortDir == ArcDataGridSortDirection.Ascending ? 1 : -1;
            list.Sort((a, b) =>
            {
                var va = ResolveCellValue(a, sortKey);
                var vb = ResolveCellValue(b, sortKey);
                var cmp = CompareCellValues(va, vb, isNumericCol);
                return cmp != 0 ? cmp * sign : string.Compare(a.Id, b.Id, StringComparison.Ordinal);
            });
        }

        var groupKeyCol = ResolveValidGroupColumnKey();
        if (groupKeyCol is not null && list.Count > 1)
        {
            var groupOrder = new List<string>(8);
            var buckets = new Dictionary<string, List<ArcDataGridRow>>(StringComparer.Ordinal);
            for (var i = 0; i < list.Count; i++)
            {
                var g = NormalizeGroupLabel(ResolveCellValue(list[i], groupKeyCol));
                if (!buckets.TryGetValue(g, out var bucket))
                {
                    bucket = [with(4)];
                    buckets[g] = bucket;
                    groupOrder.Add(g);
                }
                bucket.Add(list[i]);
            }

            var grouped = new List<ArcDataGridRow>(list.Count);
            for (var gIdx = 0; gIdx < groupOrder.Count; gIdx++)
            {
                var bucket = buckets[groupOrder[gIdx]];
                for (var b = 0; b < bucket.Count; b++)
                {
                    grouped.Add(bucket[b]);
                }
            }
            return grouped;
        }

        return list;
    }

    private void PruneCollapsedGroups(IReadOnlyList<ArcDataGridRow>? rows)
    {
        if (_collapsedGroups.Count == 0) return;
        var groupKeyCol = ResolveValidGroupColumnKey();
        if (groupKeyCol is null || rows is null || rows.Count == 0)
        {
            _collapsedGroups.Clear();
            return;
        }

        var present = new HashSet<string>(StringComparer.Ordinal);
        for (var i = 0; i < rows.Count; i++)
        {
            present.Add(NormalizeGroupLabel(rows[i].GetCellValue(groupKeyCol)));
        }
        _collapsedGroups.IntersectWith(present);
    }

    private int FindFirstVisibleRow(List<ArcDataGridRow> ordered)
    {
        if (ordered.Count == 0) return -1;
        var groupKeyCol = ResolveValidGroupColumnKey();
        if (groupKeyCol is null || _collapsedGroups.Count == 0) return 0;

        for (var r = 0; r < ordered.Count; r++)
        {
            var g = NormalizeGroupLabel(ResolveCellValue(ordered[r], groupKeyCol));
            if (!_collapsedGroups.Contains(g))
            {
                return r;
            }
        }
        return -1;
    }

    private int StepVisibleRow(List<ArcDataGridRow> ordered, int fromRow, int delta)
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
            var g = NormalizeGroupLabel(ResolveCellValue(ordered[idx], groupKeyCol));
            if (!_collapsedGroups.Contains(g))
            {
                return idx;
            }
            idx += step;
        }
        return clamped;
    }

    private static int CompareCellValues(string a, string b, bool preferNumeric)
    {
        if (preferNumeric
            && double.TryParse(a, NumberStyles.Float, CultureInfo.InvariantCulture, out var da)
            && double.TryParse(b, NumberStyles.Float, CultureInfo.InvariantCulture, out var db)
            && double.IsFinite(da)
            && double.IsFinite(db))
        {
            return da.CompareTo(db);
        }

        return string.Compare(a, b, StringComparison.OrdinalIgnoreCase);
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

    private void HandleGridDragLeave(RoutedEvent _) => _isFileDragOver.Value = false;

    private void HandleGridDragEnd(RoutedEvent _) => _isFileDragOver.Value = false;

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
