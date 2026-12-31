using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using WowUI.Core;

namespace WowUI.ArcDesign;

/// <summary>Horizontal column pinning zone inside <see cref="ArcDataGrid"/>.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<ArcDataGridColumnPin>))]
public enum ArcDataGridColumnPin : byte
{
    /// <summary>Scrollable center column zone (default).</summary>
    None = 0,

    /// <summary>Frozen to the leading (left) edge during horizontal scrolling.</summary>
    Left = 1,

    /// <summary>Frozen to the trailing (right) edge during horizontal scrolling.</summary>
    Right = 2
}

/// <summary>Comparison operator for column and condition filtering in <see cref="ArcDataGrid"/>.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<ArcDataGridFilterOperator>))]
public enum ArcDataGridFilterOperator : byte
{
    Contains = 0,
    Equals = 1,
    NotEquals = 2,
    StartsWith = 3,
    EndsWith = 4,
    GreaterThan = 5,
    GreaterOrEqual = 6,
    LessThan = 7,
    LessOrEqual = 8,
    Between = 9,
    InValues = 10,
    IsEmpty = 11,
    IsNotEmpty = 12
}

/// <summary>Logical combinator joining active <see cref="ArcDataGridFilterClause"/> predicates.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<ArcDataGridFilterLogic>))]
public enum ArcDataGridFilterLogic : byte
{
    And = 0,
    Or = 1
}

/// <summary>Built-in summary aggregation kinds for group headers and footer totals in <see cref="ArcDataGrid"/>.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<ArcDataGridAggregationKind>))]
public enum ArcDataGridAggregationKind : byte
{
    Sum = 0,
    Average = 1,
    Min = 2,
    Max = 3,
    Count = 4,
    Custom = 5
}

/// <summary>Multi-column sort descriptor pairing a column key with an explicit sort direction.</summary>
public readonly record struct ArcDataGridSortDescriptor(
    string ColumnKey,
    ArcDataGridSortDirection Direction);

/// <summary>Declarative filter predicate targeting a single column in <see cref="ArcDataGrid"/>.</summary>
public sealed record ArcDataGridFilterClause(
    string ColumnKey,
    ArcDataGridFilterOperator Operator,
    string? Value = null,
    string? SecondValue = null,
    IReadOnlyList<string>? SelectedValues = null);

/// <summary>
/// Declarative column aggregation definition computing group-level and bottom-footer totals
/// (<c>Sum</c>, <c>Average</c>, <c>Min</c>, <c>Max</c>, <c>Count</c>, or zero-reflection <c>Custom</c>).
/// </summary>
public sealed record ArcDataGridAggregation(
    string ColumnKey,
    ArcDataGridAggregationKind Kind = ArcDataGridAggregationKind.Sum,
    string? Label = null,
    int DecimalPlaces = 2,
    string Prefix = "",
    string Suffix = "",
    Func<IReadOnlyList<ArcDataGridCellValue>, IReadOnlyList<string>, string>? CustomEvaluator = null)
{
    /// <summary>Computes the formatted summary string over typed and display values.</summary>
    public string EvaluateFormatted(
        IReadOnlyList<ArcDataGridCellValue> typedValues,
        IReadOnlyList<string> textValues,
        CultureInfo culture)
    {
        if (Kind == ArcDataGridAggregationKind.Custom && CustomEvaluator is not null)
        {
            return CustomEvaluator(typedValues, textValues) ?? string.Empty;
        }

        var tag = Label is { Length: > 0 } lbl ? $"{lbl}: " : string.Empty;
        if (Kind == ArcDataGridAggregationKind.Count)
        {
            return $"{tag}{Prefix}{textValues.Count.ToString(culture)}{Suffix}";
        }

        var count = 0;
        var sum = 0m;
        var min = decimal.MaxValue;
        var max = decimal.MinValue;

        for (var i = 0; i < typedValues.Count; i++)
        {
            decimal num;
            if (typedValues[i].TryGetDecimal(out var td))
            {
                num = td;
            }
            else
            {
                var raw = i < textValues.Count ? textValues[i].Trim() : string.Empty;
                if (raw.Length > 0 && raw[0] is '$' or '¥' or '€' or '£')
                {
                    raw = raw[1..].Trim();
                }
                if (raw.EndsWith('%'))
                {
                    raw = raw[..^1].Trim();
                }
                if (!decimal.TryParse(raw, NumberStyles.Number, culture, out num)
                    && !decimal.TryParse(raw, NumberStyles.Number, CultureInfo.InvariantCulture, out num))
                {
                    continue;
                }
            }

            count++;
            sum += num;
            if (num < min) min = num;
            if (num > max) max = num;
        }

        var result = Kind switch
        {
            ArcDataGridAggregationKind.Sum => sum,
            ArcDataGridAggregationKind.Average => count > 0 ? sum / count : 0m,
            ArcDataGridAggregationKind.Min => count > 0 ? min : 0m,
            ArcDataGridAggregationKind.Max => count > 0 ? max : 0m,
            _ => 0m
        };

        var dp = Math.Clamp(DecimalPlaces, 0, 8);
        return $"{tag}{Prefix}{result.ToString($"N{dp}", culture)}{Suffix}";
    }
}

/// <summary>Request payload passed to <see cref="IArcDataGridRemoteSource"/> / <see cref="ArcDataGrid.RemoteLoadAsync"/>.</summary>
public sealed record ArcDataGridRemoteQuery(
    int Page,
    int PageSize,
    IReadOnlyList<ArcDataGridSortDescriptor> Sorts,
    IReadOnlyList<ArcDataGridFilterClause> Filters,
    ArcDataGridFilterLogic FilterLogic,
    IReadOnlyList<string> GroupByColumnKeys,
    IReadOnlyList<ArcDataGridAggregation> Aggregations);

/// <summary>Single-page response returned by <see cref="IArcDataGridRemoteSource"/> / <see cref="ArcDataGrid.RemoteLoadAsync"/>.</summary>
public sealed record ArcDataGridRemoteResult(
    IReadOnlyList<ArcDataGridRow> Rows,
    int TotalCount,
    IReadOnlyDictionary<string, string>? ServerSummaryTotals = null);

/// <summary>Zero-reflection server-side pagination, sorting, filtering, and aggregation data source for <see cref="ArcDataGrid"/>.</summary>
public interface IArcDataGridRemoteSource
{
    /// <summary>Asynchronously fetches a page of rows and total record count matching <paramref name="query"/>.</summary>
    Task<ArcDataGridRemoteResult> LoadPageAsync(ArcDataGridRemoteQuery query, CancellationToken cancellationToken);
}

/// <summary>Context passed to synchronous <see cref="ArcDataGrid.RowDetailTemplate"/> and asynchronous <see cref="ArcDataGrid.LoadRowDetailAsync"/>.</summary>
public readonly record struct ArcDataGridRowDetailContext(
    string RowId,
    int RowIndex,
    ArcDataGridRow Row);

/// <summary>Serializable per-column layout state inside <see cref="ArcDataGridLayoutSnapshot"/>.</summary>
public sealed class ArcDataGridColumnLayoutState
{
    public string Key { get; set; } = string.Empty;
    public float WidthPx { get; set; } = 128f;
    public bool Visible { get; set; } = true;
    public ArcDataGridColumnPin Pin { get; set; } = ArcDataGridColumnPin.None;
}

/// <summary>Serializable sort entry inside <see cref="ArcDataGridLayoutSnapshot"/>.</summary>
public sealed class ArcDataGridSortLayoutState
{
    public string ColumnKey { get; set; } = string.Empty;
    public ArcDataGridSortDirection Direction { get; set; } = ArcDataGridSortDirection.Ascending;
}

/// <summary>
/// Native-AOT-safe layout persistence payload capturing column order, widths, visibility, pin zones,
/// multi-sort state, and multi-column grouping for <see cref="ArcDataGrid.SaveLayoutJson"/> / <see cref="ArcDataGrid.LoadLayoutJson"/>.
/// </summary>
public sealed class ArcDataGridLayoutSnapshot
{
    public int Version { get; set; } = 1;
    public ArcDataGridColumnLayoutState[] Columns { get; set; } = [];
    public ArcDataGridSortLayoutState[]? Sorts { get; set; }
    public string[]? GroupByKeys { get; set; }

    public string ToJson()
        => JsonSerializer.Serialize(this, ArcDataGridLayoutJsonContext.Default.ArcDataGridLayoutSnapshot);

    public static bool TryFromJson(string? json, out ArcDataGridLayoutSnapshot? snapshot)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            snapshot = null;
            return false;
        }
        try
        {
            snapshot = JsonSerializer.Deserialize(json, ArcDataGridLayoutJsonContext.Default.ArcDataGridLayoutSnapshot);
            return snapshot is not null;
        }
        catch
        {
            snapshot = null;
            return false;
        }
    }
}

[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    PropertyNameCaseInsensitive = true,
    UseStringEnumConverter = true,
    WriteIndented = false,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull)]
[JsonSerializable(typeof(ArcDataGridLayoutSnapshot))]
[JsonSerializable(typeof(ArcDataGridColumnLayoutState))]
[JsonSerializable(typeof(ArcDataGridColumnLayoutState[]))]
[JsonSerializable(typeof(ArcDataGridSortLayoutState))]
[JsonSerializable(typeof(ArcDataGridSortLayoutState[]))]
[JsonSerializable(typeof(string[]))]
public partial class ArcDataGridLayoutJsonContext : JsonSerializerContext;
