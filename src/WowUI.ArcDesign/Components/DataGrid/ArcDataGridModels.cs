namespace WowUI.ArcDesign;

/// <summary>Horizontal content alignment for a column in <see cref="ArcDataGrid"/>.</summary>
public enum ArcDataGridColumnAlign : byte
{
    Left = 0,
    Center = 1,
    Right = 2
}

/// <summary>Three-state column sort direction for <see cref="ArcDataGrid"/>.</summary>
public enum ArcDataGridSortDirection : byte
{
    None = 0,
    Ascending = 1,
    Descending = 2
}

/// <summary>
/// Declarative column definition for <see cref="ArcDataGrid"/>.
/// </summary>
public sealed record ArcDataGridColumn(
    string Key,
    string Title,
    float WidthPx = 128f,
    bool Editable = true,
    bool Sortable = true,
    bool Numeric = false,
    ArcDataGridColumnAlign Align = ArcDataGridColumnAlign.Left);

/// <summary>
/// Declarative row record for <see cref="ArcDataGrid"/> keyed by a stable <see cref="Id"/>
/// with string cell values keyed by <see cref="ArcDataGridColumn.Key"/>.
/// </summary>
public sealed record ArcDataGridRow(
    string Id,
    IReadOnlyDictionary<string, string> Cells)
{
    /// <summary>Returns the cell value for <paramref name="columnKey"/>, or <see cref="string.Empty"/> when absent.</summary>
    public string GetCellValue(string columnKey)
        => Cells is not null && !string.IsNullOrEmpty(columnKey) && Cells.TryGetValue(columnKey, out var value)
            ? (value ?? string.Empty)
            : string.Empty;
}

/// <summary>Internal keyed header view descriptor for <see cref="ArcDataGrid"/>.</summary>
internal sealed record ArcDataGridHeaderCellView(
    int ColIndex,
    string Key,
    string Title,
    string SortIndicator,
    float WidthPx,
    bool Sortable,
    bool IsSorted,
    bool AlignRight,
    bool AlignCenter);

/// <summary>Internal keyed cell view descriptor for <see cref="ArcDataGrid"/>.</summary>
internal sealed record ArcDataGridCellView(
    int RowIndex,
    int ColIndex,
    string CellKey,
    string Value,
    float WidthPx,
    bool IsActive,
    bool IsInRange,
    bool IsEditing,
    bool AlignRight,
    bool AlignCenter);

/// <summary>Internal keyed visual row descriptor (group header or data row) for <see cref="ArcDataGrid"/>.</summary>
internal sealed record ArcDataGridVisualRow(
    string Key,
    bool IsGroupHeader,
    string GroupKey,
    string GroupTitle,
    int GroupCount,
    bool IsCollapsed,
    int DataRowIndex,
    string RowNumberText,
    bool IsRowSelected,
    ArcDataGridCellView[] Cells);
