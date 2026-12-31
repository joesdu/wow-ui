using WowUI.Core;
using WowUI.Style;

namespace WowUI.ArcDesign;

/// <summary>Tri-state checkbox selection state for a node in <see cref="ArcTreeTable"/>.</summary>
public enum ArcTreeCheckState : byte
{
    /// <summary>Neither this node nor any enabled descendant is checked.</summary>
    Unchecked = 0,

    /// <summary>Some (but not all) enabled descendants are checked.</summary>
    Indeterminate = 1,

    /// <summary>This node (and all enabled descendants in cascade mode) is checked.</summary>
    Checked = 2
}

/// <summary>Context passed to <see cref="ArcTreeTableColumn.CellTemplate"/> for custom cell rendering.</summary>
public readonly record struct ArcTreeTableCellRenderContext(
    ArcTreeTableRow Row,
    ArcTreeTableColumn Column,
    int Depth,
    ArcDataGridCellValue TypedValue,
    string DisplayText,
    bool IsReadOnly,
    bool HasError,
    string? ErrorMessage);

/// <summary>Context passed to <see cref="ArcTreeTableColumn.EditorFactory"/> for custom inline cell editors.</summary>
public readonly record struct ArcTreeTableEditorRenderContext(
    ArcTreeTableRow Row,
    ArcTreeTableColumn Column,
    ArcDataGridCellValue CurrentTypedValue,
    string InitialDraft,
    Action<string> CommitText,
    Action<ArcDataGridCellValue> CommitTyped,
    Action Cancel);

/// <summary>Payload raised when a tree-table cell edit is committed.</summary>
public readonly record struct ArcTreeTableCellEditCommit(
    string RowKey,
    string ColumnKey,
    ArcDataGridCellValue OldTypedValue,
    ArcDataGridCellValue NewTypedValue,
    string OldText,
    string NewText);

/// <summary>
/// Column definition for <see cref="ArcTreeTable"/> supporting typed formatting, validation,
/// custom cell/editor factories, sorting, resizing, and subtree aggregations.
/// </summary>
public sealed record ArcTreeTableColumn(
    string Key,
    string Title,
    float Width = 0f,
    bool AlignRight = false)
{
    /// <summary>Typed data kind used for parsing, formatting, validation, and sorting (default <see cref="ArcDataGridColumnDataType.Text"/>).</summary>
    public ArcDataGridColumnDataType DataType { get; init; } = ArcDataGridColumnDataType.Text;

    /// <summary>Optional explicit horizontal alignment overriding <see cref="AlignRight"/>.</summary>
    public ArcDataGridColumnAlign? Align { get; init; }

    /// <summary>When <see langword="true"/>, cells in this column cannot be edited.</summary>
    public bool ReadOnly { get; init; }

    /// <summary>When <see langword="false"/>, cells in this column cannot be edited (default <see langword="true"/>).</summary>
    public bool Editable { get; init; } = true;

    /// <summary>True when empty / null values are permitted (default <see langword="true"/>).</summary>
    public bool Nullable { get; init; } = true;

    /// <summary>Whether clicking the column header cycles sibling-level sorting.</summary>
    public bool Sortable { get; init; }

    /// <summary>Whether this column's width can be resized interactively or via <see cref="ArcTreeTable.ResizeColumn"/>.</summary>
    public bool Resizable { get; init; } = true;

    /// <summary>Optional format string applied to typed numeric or date values.</summary>
    public string? FormatString { get; init; }

    /// <summary>Optional fixed decimal precision for numeric values.</summary>
    public int? DecimalPlaces { get; init; }

    /// <summary>Currency symbol when <see cref="DataType"/> is <see cref="ArcDataGridColumnDataType.Currency"/>.</summary>
    public string CurrencySymbol { get; init; } = "$";

    /// <summary>Allowed options when <see cref="DataType"/> is <see cref="ArcDataGridColumnDataType.Enum"/>.</summary>
    public IReadOnlyList<ArcDataGridEnumOption>? EnumOptions { get; init; }

    /// <summary>Mask pattern when <see cref="DataType"/> is <see cref="ArcDataGridColumnDataType.Mask"/>.</summary>
    public string? MaskPattern { get; init; }

    /// <summary>Optional custom value codec for <see cref="ArcDataGridColumnDataType.Custom"/>.</summary>
    public IArcDataGridValueCodec? ValueCodec { get; init; }

    /// <summary>Optional custom display formatter.</summary>
    public Func<ArcDataGridCellValue, string>? CustomFormatter { get; init; }

    /// <summary>Declarative synchronous validation rules evaluated before committing cell edits.</summary>
    public IReadOnlyList<ArcDataGridCellRule>? ValidationRules { get; init; }

    /// <summary>Optional custom cell renderer mounted when not editing.</summary>
    public Func<ArcTreeTableCellRenderContext, WowComponent>? CellTemplate { get; init; }

    /// <summary>Optional custom inline editor factory mounted while editing.</summary>
    public Func<ArcTreeTableEditorRenderContext, WowComponent>? EditorFactory { get; init; }

    /// <summary>Optional subtree rollup aggregation computed on branch nodes when <see cref="ArcTreeTable.ShowSubtreeAggregations"/> is enabled.</summary>
    public ArcRecordAggregationKind? SubtreeAggregation { get; init; }

    internal ArcDataGridColumnAlign EffectiveAlign
        => Align ?? (AlignRight ? ArcDataGridColumnAlign.Right : ArcDataGridColumnAlign.Left);

    internal bool IsColumnEditable => Editable && !ReadOnly;

    internal ArcDataGridColumn ToAdapterColumn()
        => new(
            Key: Key,
            Title: Title,
            WidthPx: Width > 0f ? Width : 140f,
            Editable: IsColumnEditable,
            Sortable: Sortable,
            Numeric: DataType is ArcDataGridColumnDataType.WholeNumber or ArcDataGridColumnDataType.Number or ArcDataGridColumnDataType.Currency or ArcDataGridColumnDataType.Percent,
            Align: EffectiveAlign)
        {
            DataType = DataType,
            Nullable = Nullable,
            ReadOnly = ReadOnly,
            FormatString = FormatString,
            DecimalPlaces = DecimalPlaces,
            CurrencySymbol = CurrencySymbol,
            EnumOptions = EnumOptions,
            MaskPattern = MaskPattern,
            ValueCodec = ValueCodec,
            CustomFormatter = CustomFormatter,
            ValidationRules = ValidationRules
        };
}

/// <summary>
/// Hierarchical row entry for <see cref="ArcTreeTable"/> supporting static children, asynchronous lazy-loading
/// (<see cref="HasChildren"/>), typed cell values, and zero-reflection strongly typed domain models.
/// </summary>
public sealed record ArcTreeTableRow(
    string Key,
    IReadOnlyDictionary<string, string> Cells,
    IReadOnlyList<ArcTreeTableRow>? Children = null,
    bool Disabled = false,
    ArcIconName Icon = ArcIconName.None)
{
    private IArcDataGridCustomBox? _modelBox;

    /// <summary>
    /// Explicit child-indicator flag for asynchronous lazy loading. When <see langword="true"/> and <see cref="Children"/>
    /// is <see langword="null"/>, expanding this node invokes <see cref="ArcTreeTable.LoadChildrenAsync"/>.
    /// </summary>
    public bool? HasChildren { get; init; }

    /// <summary>Optional strongly typed cell values keyed by column key.</summary>
    public IReadOnlyDictionary<string, ArcDataGridCellValue>? TypedCells { get; init; }

    /// <summary>Creates a tree row carrying a zero-reflection strongly typed domain model <typeparamref name="TModel"/>.</summary>
    public static ArcTreeTableRow FromModel<TModel>(
        string key,
        TModel model,
        IReadOnlyDictionary<string, string> cells,
        IReadOnlyList<ArcTreeTableRow>? children = null,
        bool? hasChildren = null,
        bool disabled = false,
        ArcIconName icon = ArcIconName.None,
        IReadOnlyDictionary<string, ArcDataGridCellValue>? typedCells = null)
        => new(key, cells, children, disabled, icon)
        {
            HasChildren = hasChildren,
            TypedCells = typedCells,
            _modelBox = model is null ? null : new ArcDataGridCustomBox<TModel>(model)
        };

    /// <summary>Extracts the strongly typed domain model attached via <see cref="FromModel{TModel}"/> without reflection.</summary>
    public bool TryGetModel<TModel>(out TModel model)
    {
        if (_modelBox is ArcDataGridCustomBox<TModel> box)
        {
            model = box.Value;
            return true;
        }
        model = default!;
        return false;
    }

    /// <summary>Returns the raw string cell value for <paramref name="columnKey"/>, or <see cref="string.Empty"/>.</summary>
    public string GetCellText(string columnKey)
        => Cells is not null && !string.IsNullOrEmpty(columnKey) && Cells.TryGetValue(columnKey, out var val)
            ? (val ?? string.Empty)
            : string.Empty;
}

internal sealed record ArcTreeTableHeaderView(
    int ColIndex,
    string Key,
    string Title,
    float Width,
    bool AlignRight,
    bool AlignCenter,
    bool Sortable,
    bool IsSorted,
    string SortIndicator,
    bool Resizable);

internal sealed record FlatTreeTableCell(
    string RowKey,
    string ColumnKey,
    int ColIndex,
    string CellKey,
    string Text,
    float Width,
    bool AlignRight,
    bool AlignCenter,
    bool IsTreeColumn,
    bool IsEditing,
    bool IsReadOnly,
    bool HasError,
    string? ErrorMessage,
    EdgeInsets Padding,
    WowComponent? CustomCellComponent,
    WowComponent? CustomEditorComponent);

internal sealed record FlatTreeTableRow(
    ArcTreeTableRow Row,
    int Depth,
    bool HasChildren,
    bool IsExpanded,
    bool IsLoadingChildren,
    string? LoadErrorMessage,
    bool IsSelected,
    bool IsActiveFocus,
    ArcTreeCheckState CheckState,
    IReadOnlyList<FlatTreeTableCell> Cells);
