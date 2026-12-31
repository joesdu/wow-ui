using System.Text.RegularExpressions;
using WowUI.Core;

namespace WowUI.ArcDesign;

/// <summary>Row-level transactional lifecycle state tracked by <see cref="ArcDataGrid"/>.</summary>
public enum ArcDataGridRowState : byte
{
    /// <summary>Row matches the original baseline snapshot.</summary>
    Unchanged = 0,

    /// <summary>Row was added after the baseline snapshot and has not yet been accepted.</summary>
    Added = 1,

    /// <summary>One or more cells in this existing row differ from the baseline snapshot.</summary>
    Modified = 2,

    /// <summary>Existing row was deleted after the baseline snapshot and awaits <see cref="ArcDataGrid.AcceptChanges"/> or <see cref="ArcDataGrid.RejectChanges"/>.</summary>
    Deleted = 3
}

/// <summary>Fill propagation direction for <see cref="ArcDataGrid.FillRange"/>.</summary>
public enum ArcDataGridFillDirection : byte
{
    /// <summary>Copies the top row of the selection range down into subsequent rows.</summary>
    Down = 0,

    /// <summary>Copies the bottom row of the selection range up into preceding rows.</summary>
    Up = 1,

    /// <summary>Copies the leftmost column of the selection range right into subsequent columns.</summary>
    Right = 2,

    /// <summary>Copies the rightmost column of the selection range left into preceding columns.</summary>
    Left = 3
}

/// <summary>Context passed to <see cref="ArcDataGridColumn.CanEditPredicate"/> to evaluate conditional cell editability.</summary>
public readonly record struct ArcDataGridEditContext(
    string RowId,
    int RowIndex,
    ArcDataGridColumn Column,
    ArcDataGridCellValue CurrentTypedValue,
    string CurrentDisplayText,
    IReadOnlyDictionary<string, ArcDataGridCellValue> RowTypedCells,
    IReadOnlyDictionary<string, string> RowDisplayCells);

/// <summary>Context passed to <see cref="ArcDataGridColumn.CellTemplate"/> for custom zero-reflection cell rendering.</summary>
public readonly record struct ArcDataGridCellRenderContext(
    string RowId,
    int RowIndex,
    int ColumnIndex,
    ArcDataGridColumn Column,
    ArcDataGridCellValue TypedValue,
    string DisplayText,
    bool IsReadOnly,
    bool IsDirty,
    bool HasError,
    string? ErrorMessage);

/// <summary>Context passed to <see cref="ArcDataGridColumn.EditorFactory"/> for custom zero-reflection cell editors.</summary>
public readonly record struct ArcDataGridEditorRenderContext(
    string RowId,
    int RowIndex,
    int ColumnIndex,
    ArcDataGridColumn Column,
    ArcDataGridCellValue CurrentTypedValue,
    string InitialDraft,
    Action<string> CommitText,
    Action<ArcDataGridCellValue> CommitTyped,
    Action Cancel);

/// <summary>Context passed to synchronous and asynchronous cell validation rules on <see cref="ArcDataGridColumn"/>.</summary>
public readonly record struct ArcDataGridCellValidationContext(
    string RowId,
    int RowIndex,
    ArcDataGridColumn Column,
    ArcDataGridCellValue CandidateValue,
    string FormattedText,
    IReadOnlyDictionary<string, ArcDataGridCellValue> RowTypedCells,
    IReadOnlyDictionary<string, string> RowDisplayCells);

/// <summary>
/// Zero-reflection declarative validation rule evaluated on an <see cref="ArcDataGridColumn"/> before committing edits.
/// </summary>
public sealed class ArcDataGridCellRule
{
    private readonly Func<ArcDataGridCellValidationContext, ArcValidationResult> _evaluator;

    public ArcDataGridCellRule(Func<ArcDataGridCellValidationContext, ArcValidationResult> evaluator, bool isRequired = false)
    {
        ArgumentNullException.ThrowIfNull(evaluator);
        _evaluator = evaluator;
        IsRequired = isRequired;
    }

    /// <summary>True when this rule requires a non-null / non-whitespace cell value.</summary>
    public bool IsRequired { get; }

    /// <summary>Evaluates this rule against <paramref name="context"/>.</summary>
    public ArcValidationResult Evaluate(in ArcDataGridCellValidationContext context) => _evaluator(context);
}

/// <summary>
/// Built-in zero-reflection validation rule factories for <see cref="ArcDataGridColumn.ValidationRules"/>.
/// </summary>
public static class ArcDataGridRules
{
    private static readonly TimeSpan RegexTimeout = TimeSpan.FromMilliseconds(250);

    /// <summary>Requires a non-null value and (for text columns) at least one non-whitespace character.</summary>
    public static ArcDataGridCellRule Required(string? message = null)
        => new(ctx =>
        {
            if (ctx.CandidateValue.IsNull)
            {
                return ArcValidationResult.Error(message ?? $"{ctx.Column.Title} is required.");
            }
            if (ctx.CandidateValue.TryGetText(out var s) && string.IsNullOrWhiteSpace(s))
            {
                return ArcValidationResult.Error(message ?? $"{ctx.Column.Title} is required.");
            }
            return ArcValidationResult.Ok;
        }, isRequired: true);

    /// <summary>Requires numeric cell values (<see cref="long"/> / <see cref="decimal"/>) to lie within [<paramref name="min"/>, <paramref name="max"/>].</summary>
    public static ArcDataGridCellRule NumberRange(decimal min, decimal max, string? message = null)
        => new(ctx =>
        {
            if (ctx.CandidateValue.IsNull) return ArcValidationResult.Ok;
            if (!ctx.CandidateValue.TryGetDecimal(out var dec))
            {
                return ArcValidationResult.Error(message ?? $"{ctx.Column.Title} must be between {min} and {max}.");
            }
            return dec >= min && dec <= max
                ? ArcValidationResult.Ok
                : ArcValidationResult.Error(message ?? $"{ctx.Column.Title} must be between {min} and {max}.");
        });

    /// <summary>Requires <see cref="DateOnly"/> values to lie within [<paramref name="min"/>, <paramref name="max"/>].</summary>
    public static ArcDataGridCellRule DateRange(DateOnly min, DateOnly max, string? message = null)
        => new(ctx =>
        {
            if (ctx.CandidateValue.IsNull) return ArcValidationResult.Ok;
            if (!ctx.CandidateValue.TryGetDate(out var d))
            {
                return ArcValidationResult.Error(message ?? $"{ctx.Column.Title} must be between {min:yyyy-MM-dd} and {max:yyyy-MM-dd}.");
            }
            return d >= min && d <= max
                ? ArcValidationResult.Ok
                : ArcValidationResult.Error(message ?? $"{ctx.Column.Title} must be between {min:yyyy-MM-dd} and {max:yyyy-MM-dd}.");
        });

    /// <summary>Requires <see cref="DateTime"/> values to lie within [<paramref name="min"/>, <paramref name="max"/>].</summary>
    public static ArcDataGridCellRule DateTimeRange(DateTime min, DateTime max, string? message = null)
        => new(ctx =>
        {
            if (ctx.CandidateValue.IsNull) return ArcValidationResult.Ok;
            if (!ctx.CandidateValue.TryGetDateTime(out var dt))
            {
                return ArcValidationResult.Error(message ?? $"{ctx.Column.Title} is outside the allowed date/time range.");
            }
            return dt >= min && dt <= max
                ? ArcValidationResult.Ok
                : ArcValidationResult.Error(message ?? $"{ctx.Column.Title} must be between {min:yyyy-MM-dd HH:mm} and {max:yyyy-MM-dd HH:mm}.");
        });

    /// <summary>Requires text length to fall within [<paramref name="minLength"/>, <paramref name="maxLength"/>].</summary>
    public static ArcDataGridCellRule Length(int minLength, int maxLength, string? message = null)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(minLength);
        ArgumentOutOfRangeException.ThrowIfLessThan(maxLength, minLength);
        return new ArcDataGridCellRule(ctx =>
        {
            if (ctx.CandidateValue.IsNull) return ArcValidationResult.Ok;
            var s = ctx.CandidateValue.ToInvariantString();
            return s.Length >= minLength && s.Length <= maxLength
                ? ArcValidationResult.Ok
                : ArcValidationResult.Error(message ?? $"{ctx.Column.Title} length must be between {minLength} and {maxLength}.");
        });
    }

    /// <summary>Requires non-null text values to contain at least <paramref name="minLength"/> characters.</summary>
    public static ArcDataGridCellRule MinLength(int minLength, string? message = null)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(minLength);
        return new ArcDataGridCellRule(ctx =>
        {
            if (ctx.CandidateValue.IsNull) return ArcValidationResult.Ok;
            var s = ctx.CandidateValue.ToInvariantString();
            return s.Length >= minLength
                ? ArcValidationResult.Ok
                : ArcValidationResult.Error(message ?? $"{ctx.Column.Title} must be at least {minLength} characters.");
        });
    }

    /// <summary>Requires non-null text values to contain at most <paramref name="maxLength"/> characters.</summary>
    public static ArcDataGridCellRule MaxLength(int maxLength, string? message = null)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(maxLength);
        return new ArcDataGridCellRule(ctx =>
        {
            if (ctx.CandidateValue.IsNull) return ArcValidationResult.Ok;
            var s = ctx.CandidateValue.ToInvariantString();
            return s.Length <= maxLength
                ? ArcValidationResult.Ok
                : ArcValidationResult.Error(message ?? $"{ctx.Column.Title} must be at most {maxLength} characters.");
        });
    }

    /// <summary>Validates non-empty values against a regular expression with a 250ms ReDoS safety timeout.</summary>
    public static ArcDataGridCellRule RegexPattern(string pattern, string? message = null)
    {
        ArgumentException.ThrowIfNullOrEmpty(pattern);
        var regex = new Regex(pattern, RegexOptions.CultureInvariant, RegexTimeout);
        return new ArcDataGridCellRule(ctx =>
        {
            if (ctx.CandidateValue.IsNull) return ArcValidationResult.Ok;
            var s = ctx.CandidateValue.ToInvariantString();
            if (s.Length == 0) return ArcValidationResult.Ok;
            try
            {
                return regex.IsMatch(s)
                    ? ArcValidationResult.Ok
                    : ArcValidationResult.Error(message ?? $"{ctx.Column.Title} format is invalid.");
            }
            catch (RegexMatchTimeoutException)
            {
                return ArcValidationResult.Error(message ?? $"{ctx.Column.Title} validation timed out.");
            }
        });
    }

    /// <summary>Constrains non-empty values to an explicit set of allowed string codes.</summary>
    public static ArcDataGridCellRule AllowedValues(IEnumerable<string> allowedValues, bool ignoreCase = false, string? message = null)
    {
        ArgumentNullException.ThrowIfNull(allowedValues);
        var set = new HashSet<string>(allowedValues, ignoreCase ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);
        return new ArcDataGridCellRule(ctx =>
        {
            if (ctx.CandidateValue.IsNull) return ArcValidationResult.Ok;
            var s = ctx.CandidateValue.ToInvariantString();
            return set.Contains(s)
                ? ArcValidationResult.Ok
                : ArcValidationResult.Error(message ?? $"'{s}' is not an allowed value for {ctx.Column.Title}.");
        });
    }

    /// <summary>Creates a custom synchronous cell rule.</summary>
    public static ArcDataGridCellRule Custom(Func<ArcDataGridCellValidationContext, ArcValidationResult> validator, bool isRequired = false)
        => new(validator, isRequired);

    /// <summary>Bridges an existing <see cref="ArcFormRule{TValue}"/> directly into <see cref="ArcDataGrid"/> without reflection.</summary>
    public static ArcDataGridCellRule FromFormRule<TValue>(
        ArcFormRule<TValue> formRule,
        Func<ArcDataGridCellValue, (bool Ok, TValue Value)> extractor,
        string? conversionErrorMessage = null)
    {
        ArgumentNullException.ThrowIfNull(formRule);
        ArgumentNullException.ThrowIfNull(extractor);
        return new ArcDataGridCellRule(ctx =>
        {
            if (ctx.CandidateValue.IsNull && !formRule.IsRequired)
            {
                return ArcValidationResult.Ok;
            }
            var (ok, extracted) = extractor(ctx.CandidateValue);
            if (!ok)
            {
                return ArcValidationResult.Error(conversionErrorMessage ?? $"{ctx.Column.Title} value type mismatch.");
            }
            return formRule.Evaluate(extracted);
        }, formRule.IsRequired);
    }
}

/// <summary>Single cell or cross-field validation error reported by <see cref="ArcDataGrid"/>.</summary>
public readonly record struct ArcDataGridValidationError(
    string RowId,
    int RowIndex,
    string ColumnKey,
    int ColumnIndex,
    string ColumnTitle,
    string Message,
    ArcStatus Status = ArcStatus.Danger);

/// <summary>Row-wide context inspected by cross-field <see cref="ArcDataGridRowRule"/> validators.</summary>
public readonly record struct ArcDataGridRowValidationContext(
    string RowId,
    int RowIndex,
    IReadOnlyDictionary<string, ArcDataGridCellValue> TypedCells,
    IReadOnlyDictionary<string, string> DisplayCells)
{
    /// <summary>Returns the typed value for <paramref name="columnKey"/>, or <see cref="ArcDataGridCellValue.Null"/> if absent.</summary>
    public ArcDataGridCellValue GetTyped(string columnKey)
        => TypedCells.TryGetValue(columnKey, out var v) ? v : ArcDataGridCellValue.Null;

    /// <summary>Returns the display text for <paramref name="columnKey"/>, or <see cref="string.Empty"/> if absent.</summary>
    public string GetText(string columnKey)
        => DisplayCells.TryGetValue(columnKey, out var s) ? s : string.Empty;
}

/// <summary>Row-level / cross-field validation issue binding an error message to a target column (or row).</summary>
public readonly record struct ArcDataGridRowValidationIssue(string? ColumnKey, string Message);

/// <summary>
/// Declarative row-level / cross-field validator evaluated whenever a row is edited or <see cref="ArcDataGrid.ValidateAll"/> runs.
/// </summary>
public sealed class ArcDataGridRowRule
{
    private readonly Func<ArcDataGridRowValidationContext, IReadOnlyList<ArcDataGridRowValidationIssue>> _evaluator;

    public ArcDataGridRowRule(string name, Func<ArcDataGridRowValidationContext, IReadOnlyList<ArcDataGridRowValidationIssue>> evaluator)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentNullException.ThrowIfNull(evaluator);
        Name = name;
        _evaluator = evaluator;
    }

    /// <summary>Unique rule identifier used to replace stale errors from this rule when re-evaluating a row.</summary>
    public string Name { get; }

    /// <summary>Evaluates cross-field invariants on <paramref name="context"/>.</summary>
    public IReadOnlyList<ArcDataGridRowValidationIssue> Evaluate(in ArcDataGridRowValidationContext context)
        => _evaluator(context) ?? [];

    /// <summary>Convenience factory for a single cross-field predicate targeting <paramref name="targetColumnKey"/>.</summary>
    public static ArcDataGridRowRule Predicate(
        string name,
        string? targetColumnKey,
        Func<ArcDataGridRowValidationContext, bool> predicate,
        string errorMessage)
    {
        ArgumentNullException.ThrowIfNull(predicate);
        ArgumentException.ThrowIfNullOrWhiteSpace(errorMessage);
        return new ArcDataGridRowRule(name, ctx =>
            predicate(ctx) ? [] : [new ArcDataGridRowValidationIssue(targetColumnKey, errorMessage)]);
    }
}

/// <summary>Complete validation summary returned by <see cref="ArcDataGrid.ValidateAll"/> and <see cref="ArcDataGrid.GetValidationSummary"/>.</summary>
public sealed record ArcDataGridValidationSummary(
    bool IsValid,
    IReadOnlyList<ArcDataGridValidationError> Errors)
{
    /// <summary>Total number of active validation errors.</summary>
    public int ErrorCount => Errors.Count;
}

/// <summary>Immutable row-level transaction delta capturing original and current cell snapshots.</summary>
public sealed record ArcDataGridRowChange(
    string RowId,
    ArcDataGridRowState State,
    IReadOnlyDictionary<string, string> OriginalCells,
    IReadOnlyDictionary<string, string> CurrentCells,
    IReadOnlyDictionary<string, ArcDataGridCellValue> OriginalTypedCells,
    IReadOnlyDictionary<string, ArcDataGridCellValue> CurrentTypedCells,
    IReadOnlyList<string> ModifiedColumns);

/// <summary>Aggregate transactional change set returned by <see cref="ArcDataGrid.GetChanges"/>.</summary>
public sealed record ArcDataGridChangeSet(
    IReadOnlyList<ArcDataGridRowChange> AllChanges,
    IReadOnlyList<ArcDataGridRowChange> AddedRows,
    IReadOnlyList<ArcDataGridRowChange> ModifiedRows,
    IReadOnlyList<ArcDataGridRowChange> DeletedRows)
{
    /// <summary>True when at least one row has been added, modified, or deleted since the baseline.</summary>
    public bool HasChanges => AllChanges.Count > 0;

    /// <summary>Total count of uncommitted row changes.</summary>
    public int TotalCount => AllChanges.Count;
}

/// <summary>Outcome of an atomic multi-cell paste or range fill operation.</summary>
public sealed record ArcDataGridBatchEditResult(
    int AppliedCount,
    int SkippedReadOnlyCount,
    int RejectedInvalidCount,
    IReadOnlyList<ArcDataGridValidationError> Errors);

/// <summary>Strongly typed cell edit notification payload.</summary>
public readonly record struct ArcDataGridCellValueChange(
    string RowId,
    int RowIndex,
    string ColumnKey,
    int ColumnIndex,
    ArcDataGridCellValue OldTypedValue,
    ArcDataGridCellValue NewTypedValue,
    string OldText,
    string NewText);
