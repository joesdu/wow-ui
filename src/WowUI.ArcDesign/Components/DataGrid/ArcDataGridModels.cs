using System.Globalization;
using WowUI.Core;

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
/// Declarative column definition for <see cref="ArcDataGrid"/> supporting typed values, formatting,
/// masks, enumerations, conditional editability, custom cell/editor factories, and sync/async validation.
/// </summary>
public sealed record ArcDataGridColumn(
    string Key,
    string Title,
    float WidthPx = 128f,
    bool Editable = true,
    bool Sortable = true,
    bool Numeric = false,
    ArcDataGridColumnAlign Align = ArcDataGridColumnAlign.Left)
{
    /// <summary>Typed data kind used for parsing, formatting, sorting, and inline editing (defaults to <see cref="ArcDataGridColumnDataType.Text"/>).</summary>
    public ArcDataGridColumnDataType DataType { get; init; } = ArcDataGridColumnDataType.Text;

    /// <summary>True when empty / <see cref="ArcDataGridCellValue.Null"/> values are permitted (default <see langword="true"/>).</summary>
    public bool Nullable { get; init; } = true;

    /// <summary>Default typed value populated when inserting a new row without an explicit value for this column.</summary>
    public ArcDataGridCellValue? DefaultValue { get; init; }

    /// <summary>ExplicitRead-only flag overriding <see cref="Editable"/> when <see langword="true"/>.</summary>
    public bool ReadOnly { get; init; }

    /// <summary>Horizontal column pinning zone (<see cref="ArcDataGridColumnPin.None"/>, <see cref="ArcDataGridColumnPin.Left"/>, or <see cref="ArcDataGridColumnPin.Right"/>).</summary>
    public ArcDataGridColumnPin Pin { get; init; } = ArcDataGridColumnPin.None;

    /// <summary>Whether this column is currently visible in the rendered grid (default <see langword="true"/>).</summary>
    public bool Visible { get; init; } = true;

    /// <summary>Whether this column's width can be resized interactively or programmatically (default <see langword="true"/>).</summary>
    public bool Resizable { get; init; } = true;

    /// <summary>Whether header/row filtering is enabled for this column (default <see langword="true"/>).</summary>
    public bool Filterable { get; init; } = true;

    /// <summary>Minimum allowed width in logical pixels when resizing (default <c>48</c>).</summary>
    public float MinWidthPx { get; init; } = 48f;

    /// <summary>Maximum allowed width in logical pixels when resizing (default <c>960</c>).</summary>
    public float MaxWidthPx { get; init; } = 960f;

    /// <summary>Optional format string applied to numeric, currency, percent, date, or date-time values.</summary>
    public string? FormatString { get; init; }

    /// <summary>Optional fixed decimal precision for <see cref="ArcDataGridColumnDataType.Number"/>, <see cref="ArcDataGridColumnDataType.Currency"/>, and <see cref="ArcDataGridColumnDataType.Percent"/>.</summary>
    public int? DecimalPlaces { get; init; }

    /// <summary>Currency prefix rendered when <see cref="DataType"/> is <see cref="ArcDataGridColumnDataType.Currency"/> (default <c>"$"</c>).</summary>
    public string CurrencySymbol { get; init; } = "$";

    /// <summary>When <see langword="true"/>, <see cref="ArcDataGridColumnDataType.Percent"/> stores <c>0.25m</c> for <c>25%</c>; when <see langword="false"/> (default), stores <c>25m</c>.</summary>
    public bool PercentStoredAsRatio { get; init; }

    /// <summary>Display label for boolean <see langword="true"/> values (default <c>"True"</c>).</summary>
    public string BooleanTrueText { get; init; } = "True";

    /// <summary>Display label for boolean <see langword="false"/> values (default <c>"False"</c>).</summary>
    public string BooleanFalseText { get; init; } = "False";

    /// <summary>Pattern mask for <see cref="ArcDataGridColumnDataType.Mask"/> (<c>0</c>=digit, <c>A</c>=uppercase letter, <c>a</c>=letter, <c>*</c>=alphanumeric, <c>\</c>=escape).</summary>
    public string? MaskPattern { get; init; }

    /// <summary>Allowed options when <see cref="DataType"/> is <see cref="ArcDataGridColumnDataType.Enum"/>.</summary>
    public IReadOnlyList<ArcDataGridEnumOption>? EnumOptions { get; init; }

    /// <summary>Optional maximum character length enforced inside the inline text editor.</summary>
    public int? MaxInputLength { get; init; }

    /// <summary>Optional zero-reflection predicate controlling dynamic per-row / per-cell editability.</summary>
    public Func<ArcDataGridEditContext, bool>? CanEditPredicate { get; init; }

    /// <summary>Custom zero-reflection value codec used when <see cref="DataType"/> is <see cref="ArcDataGridColumnDataType.Custom"/>.</summary>
    public IArcDataGridValueCodec? ValueCodec { get; init; }

    /// <summary>Optional custom display formatter overriding built-in formatting.</summary>
    public Func<ArcDataGridCellValue, string>? CustomFormatter { get; init; }

    /// <summary>Optional zero-reflection custom cell component template rendered when not editing.</summary>
    public Func<ArcDataGridCellRenderContext, WowComponent>? CellTemplate { get; init; }

    /// <summary>Optional zero-reflection custom inline editor component factory rendered while editing.</summary>
    public Func<ArcDataGridEditorRenderContext, WowComponent>? EditorFactory { get; init; }

    /// <summary>Declarative synchronous validation rules evaluated before committing an edit.</summary>
    public IReadOnlyList<ArcDataGridCellRule>? ValidationRules { get; init; }

    /// <summary>Optional non-blocking asynchronous validator evaluated after synchronous rules pass.</summary>
    public Func<ArcDataGridCellValidationContext, CancellationToken, Task<ArcValidationResult>>? AsyncValidator { get; init; }

    /// <summary>True when this column is numeric by explicit <see cref="Numeric"/> flag or numeric <see cref="DataType"/>.</summary>
    internal bool IsEffectivelyNumeric
        => Numeric || DataType is ArcDataGridColumnDataType.WholeNumber
            or ArcDataGridColumnDataType.Number
            or ArcDataGridColumnDataType.Currency
            or ArcDataGridColumnDataType.Percent;

    /// <summary>True when this column itself allows editing prior to per-row <see cref="CanEditPredicate"/> checks.</summary>
    internal bool IsColumnEditable => Editable && !ReadOnly;
}

/// <summary>
/// Declarative row record for <see cref="ArcDataGrid"/> keyed by a stable <see cref="Id"/>
/// with string cell values and optional zero-reflection <see cref="TypedCells"/> keyed by <see cref="ArcDataGridColumn.Key"/>.
/// </summary>
public sealed record ArcDataGridRow(
    string Id,
    IReadOnlyDictionary<string, string> Cells)
{
    /// <summary>Optional typed cell payload dictionary avoiding initial string round-tripping.</summary>
    public IReadOnlyDictionary<string, ArcDataGridCellValue>? TypedCells { get; init; }

    /// <summary>Creates a row directly from strongly typed <see cref="ArcDataGridCellValue"/> entries.</summary>
    public static ArcDataGridRow FromTyped(
        string id,
        IReadOnlyDictionary<string, ArcDataGridCellValue> typedCells,
        IReadOnlyList<ArcDataGridColumn>? columns = null,
        CultureInfo? culture = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);
        ArgumentNullException.ThrowIfNull(typedCells);

        var fmtCulture = culture ?? CultureInfo.InvariantCulture;
        var colMap = new Dictionary<string, ArcDataGridColumn>(StringComparer.Ordinal);
        if (columns is not null)
        {
            for (var i = 0; i < columns.Count; i++)
            {
                colMap[columns[i].Key] = columns[i];
            }
        }

        var textMap = new Dictionary<string, string>(typedCells.Count, StringComparer.Ordinal);
        var copyTyped = new Dictionary<string, ArcDataGridCellValue>(typedCells.Count, StringComparer.Ordinal);
        foreach (var kv in typedCells)
        {
            copyTyped[kv.Key] = kv.Value;
            textMap[kv.Key] = colMap.TryGetValue(kv.Key, out var col)
                ? ArcDataGridValueParser.FormatDisplay(col, kv.Value, fmtCulture)
                : kv.Value.ToInvariantString();
        }

        return new ArcDataGridRow(id, textMap) { TypedCells = copyTyped };
    }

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
    bool Filterable,
    bool IsFiltered,
    bool Resizable,
    ArcDataGridColumnPin Pin,
    bool AlignRight,
    bool AlignCenter);

/// <summary>Internal footer summary cell descriptor for <see cref="ArcDataGrid"/>.</summary>
internal sealed record ArcDataGridSummaryCellView(
    string Key,
    string Text,
    float WidthPx,
    ArcDataGridColumnPin Pin,
    bool AlignRight,
    bool AlignCenter);

/// <summary>Internal keyed cell view descriptor for <see cref="ArcDataGrid"/>.</summary>
internal sealed record ArcDataGridCellView(
    int RowIndex,
    int ColIndex,
    string CellKey,
    string Value,
    float WidthPx,
    ArcDataGridColumnPin Pin,
    bool IsActive,
    bool IsInRange,
    bool IsEditing,
    bool AlignRight,
    bool AlignCenter,
    bool IsReadOnly,
    bool IsDirty,
    bool HasError,
    bool IsValidating,
    string? ErrorMessage,
    bool IsBoolean,
    bool BooleanChecked,
    bool IsMultiline,
    bool HasEnumOptions,
    WowComponent? CustomCellComponent,
    WowComponent? CustomEditorComponent);

/// <summary>Internal keyed visual row descriptor (group header or data row) for <see cref="ArcDataGrid"/>.</summary>
internal sealed record ArcDataGridVisualRow(
    string Key,
    string RowId,
    bool IsGroupHeader,
    string GroupKey,
    string GroupTitle,
    string GroupSummaryText,
    int GroupDepth,
    int GroupCount,
    bool IsCollapsed,
    int DataRowIndex,
    string RowNumberText,
    bool IsRowSelected,
    bool IsPinnedTop,
    bool CanExpandDetail,
    bool IsDetailExpanded,
    bool IsDetailLoading,
    string? DetailErrorText,
    WowComponent? DetailComponent,
    ArcDataGridRowState RowState,
    ArcDataGridCellView[] Cells)
{
    public ArcDataGridCellView[] LeftPinnedCells => FilterCellsByPin(Cells, ArcDataGridColumnPin.Left);
    public ArcDataGridCellView[] CenterScrollCells => FilterCellsByPin(Cells, ArcDataGridColumnPin.None);
    public ArcDataGridCellView[] RightPinnedCells => FilterCellsByPin(Cells, ArcDataGridColumnPin.Right);

    private static ArcDataGridCellView[] FilterCellsByPin(ArcDataGridCellView[] source, ArcDataGridColumnPin pin)
    {
        if (source.Length == 0) return [];
        var count = 0;
        for (var i = 0; i < source.Length; i++)
        {
            if (source[i].Pin == pin) count++;
        }
        if (count == 0) return [];
        if (count == source.Length) return source;

        var slice = new ArcDataGridCellView[count];
        var idx = 0;
        for (var i = 0; i < source.Length; i++)
        {
            if (source[i].Pin == pin) slice[idx++] = source[i];
        }
        return slice;
    }
}
