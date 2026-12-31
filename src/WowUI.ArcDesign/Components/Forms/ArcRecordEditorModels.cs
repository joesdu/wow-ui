using System.Globalization;

namespace WowUI.ArcDesign;

/// <summary>Editing lifecycle mode of <see cref="ArcRecordEditor"/>.</summary>
public enum ArcRecordEditMode : byte
{
    /// <summary>Creating a new master-detail record.</summary>
    Add = 0,

    /// <summary>Editing an existing master-detail record.</summary>
    Edit = 1,

    /// <summary>Read-only inspection mode disabling header and detail mutations.</summary>
    View = 2
}

/// <summary>Asynchronous persistence state machine states for <see cref="ArcRecordEditor"/>.</summary>
public enum ArcRecordSaveState : byte
{
    /// <summary>No save operation has run yet for the current draft state.</summary>
    Idle = 0,

    /// <summary>Asynchronous save request is currently in flight (conflicting mutations disabled).</summary>
    Saving = 1,

    /// <summary>Last save completed cleanly and committed the new baseline snapshot.</summary>
    Succeeded = 2,

    /// <summary>Last save failed; draft remains intact and ready for retry.</summary>
    Failed = 3,

    /// <summary>In-flight save was canceled; draft remains intact.</summary>
    Canceled = 4
}

/// <summary>Policy governing record switching or closing when <see cref="ArcRecordEditor.IsDirty"/> is <see langword="true"/>.</summary>
public enum ArcRecordLeavePolicy : byte
{
    /// <summary>Invokes <see cref="ArcRecordEditor.OnConfirmLeaveAsync"/> when configured, otherwise blocks switching until confirmed or reverted.</summary>
    ConfirmWhenDirty = 0,

    /// <summary>Always blocks switching or closing while unsaved changes exist.</summary>
    BlockWhenDirty = 1,

    /// <summary>Discards unsaved changes without confirmation when switching records.</summary>
    DiscardAutomatically = 2
}

/// <summary>User or host decision returned from <see cref="ArcRecordEditor.OnConfirmLeaveAsync"/>.</summary>
public enum ArcRecordLeaveDecision : byte
{
    /// <summary>Abort navigation and stay on the current dirty draft.</summary>
    Stay = 0,

    /// <summary>Discard unsaved changes and proceed with switching/closing.</summary>
    DiscardAndProceed = 1,

    /// <summary>Save the current draft first and proceed only if saving succeeds.</summary>
    SaveAndProceed = 2
}

/// <summary>Built-in summary aggregation kinds for detail columns in <see cref="ArcRecordEditor"/>.</summary>
public enum ArcRecordAggregationKind : byte
{
    Sum = 0,
    Average = 1,
    Count = 2,
    Min = 3,
    Max = 4,
    Custom = 5
}

/// <summary>Declarative detail-column summary descriptor rendered in the totals bar of <see cref="ArcRecordEditor"/>.</summary>
public sealed record ArcRecordDetailAggregation(
    string ColumnKey,
    string Label,
    ArcRecordAggregationKind Kind = ArcRecordAggregationKind.Sum,
    int DecimalPlaces = 2,
    string Prefix = "",
    string Suffix = "",
    Func<IReadOnlyList<ArcDataGridRow>, string>? CustomAggregator = null)
{
    /// <summary>Computes the formatted summary value over active <paramref name="rows"/>.</summary>
    public string ComputeFormatted(IReadOnlyList<ArcDataGridRow> rows, CultureInfo culture)
    {
        if (Kind == ArcRecordAggregationKind.Custom && CustomAggregator is not null)
        {
            return CustomAggregator(rows) ?? string.Empty;
        }

        if (Kind == ArcRecordAggregationKind.Count)
        {
            return $"{Prefix}{rows.Count.ToString(culture)}{Suffix}";
        }

        var count = 0;
        var sum = 0m;
        var min = decimal.MaxValue;
        var max = decimal.MinValue;

        for (var i = 0; i < rows.Count; i++)
        {
            var raw = rows[i].GetCellValue(ColumnKey).Trim();
            if (raw.Length > 0 && raw[0] is '$' or '¥' or '€' or '£')
            {
                raw = raw[1..].Trim();
            }
            if (decimal.TryParse(raw, NumberStyles.Number, culture, out var val)
                || decimal.TryParse(raw, NumberStyles.Number, CultureInfo.InvariantCulture, out val))
            {
                count++;
                sum += val;
                if (val < min) min = val;
                if (val > max) max = val;
            }
        }

        var num = Kind switch
        {
            ArcRecordAggregationKind.Sum => sum,
            ArcRecordAggregationKind.Average => count > 0 ? sum / count : 0m,
            ArcRecordAggregationKind.Min => count > 0 ? min : 0m,
            ArcRecordAggregationKind.Max => count > 0 ? max : 0m,
            _ => 0m
        };

        var dp = Math.Clamp(DecimalPlaces, 0, 8);
        return $"{Prefix}{num.ToString($"N{dp}", culture)}{Suffix}";
    }
}

/// <summary>Custom toolbar action button descriptor for <see cref="ArcRecordEditor"/>.</summary>
public sealed record ArcRecordEditorAction(
    string Key,
    string Label,
    Action OnInvoke,
    ArcButtonVariant Variant = ArcButtonVariant.Secondary,
    bool DisabledInViewMode = false,
    bool DisabledWhileSaving = true);

/// <summary>Unified validation issue representing either a master-header error or a detail-row cell error.</summary>
public readonly record struct ArcRecordValidationIssue(
    bool IsDetailError,
    string FieldOrColumnKey,
    string Label,
    string Message,
    string? DetailRowId = null,
    int DetailRowIndex = -1,
    int DetailColumnIndex = -1);

/// <summary>
/// Immutable master-detail document snapshot holding record identity, header field dictionary, and detail rows.
/// </summary>
public sealed class ArcRecordDocument
{
    public string RecordId { get; init; } = string.Empty;
    public IReadOnlyDictionary<string, string> HeaderFields { get; init; } = new Dictionary<string, string>(StringComparer.Ordinal);
    public IReadOnlyList<ArcDataGridRow> DetailRows { get; init; } = [];

    /// <summary>Creates a deep structural clone of this document for dirty-tracking snapshots.</summary>
    public ArcRecordDocument Clone()
    {
        var copyHeader = new Dictionary<string, string>(HeaderFields.Count, StringComparer.Ordinal);
        foreach (var kv in HeaderFields)
        {
            copyHeader[kv.Key] = kv.Value ?? string.Empty;
        }

        var copyRows = new ArcDataGridRow[DetailRows.Count];
        for (var i = 0; i < DetailRows.Count; i++)
        {
            var r = DetailRows[i];
            var cells = new Dictionary<string, string>(r.Cells.Count, StringComparer.Ordinal);
            foreach (var kv in r.Cells)
            {
                cells[kv.Key] = kv.Value ?? string.Empty;
            }
            copyRows[i] = new ArcDataGridRow(r.Id, cells)
            {
                TypedCells = r.TypedCells is not null
                    ? new Dictionary<string, ArcDataGridCellValue>(r.TypedCells, StringComparer.Ordinal)
                    : null
            };
        }

        return new ArcRecordDocument
        {
            RecordId = RecordId,
            HeaderFields = copyHeader,
            DetailRows = copyRows
        };
    }

    /// <summary>Performs an exact structural comparison between two master-detail snapshots.</summary>
    public bool StructurallyEquals(ArcRecordDocument? other)
    {
        if (other is null) return false;
        if (!string.Equals(RecordId, other.RecordId, StringComparison.Ordinal)) return false;
        if (HeaderFields.Count != other.HeaderFields.Count) return false;
        if (DetailRows.Count != other.DetailRows.Count) return false;

        foreach (var kv in HeaderFields)
        {
            if (!other.HeaderFields.TryGetValue(kv.Key, out var ov)
                || !string.Equals(kv.Value ?? string.Empty, ov ?? string.Empty, StringComparison.Ordinal))
            {
                return false;
            }
        }

        for (var i = 0; i < DetailRows.Count; i++)
        {
            var a = DetailRows[i];
            var b = other.DetailRows[i];
            if (!string.Equals(a.Id, b.Id, StringComparison.Ordinal)) return false;
            if (a.Cells.Count != b.Cells.Count) return false;
            foreach (var kv in a.Cells)
            {
                if (!b.Cells.TryGetValue(kv.Key, out var bv)
                    || !string.Equals(kv.Value ?? string.Empty, bv ?? string.Empty, StringComparison.Ordinal))
                {
                    return false;
                }
            }
        }

        return true;
    }
}

/// <summary>
/// Zero-reflection strongly typed adapter binding arbitrary domain POCO master/detail models to <see cref="ArcRecordDocument"/>
/// without ORM coupling or runtime reflection.
/// </summary>
public sealed class ArcRecordModelAdapter<THeader, TLine>
{
    private readonly Func<THeader, string> _recordIdGetter;
    private readonly Func<THeader, Dictionary<string, string>> _headerExtractor;
    private readonly Action<THeader, IReadOnlyDictionary<string, string>> _headerApplier;
    private readonly Func<TLine, int, ArcDataGridRow> _lineExtractor;
    private readonly Func<ArcDataGridRow, TLine> _lineFactory;

    public ArcRecordModelAdapter(
        Func<THeader, string> recordIdGetter,
        Func<THeader, Dictionary<string, string>> headerExtractor,
        Action<THeader, IReadOnlyDictionary<string, string>> headerApplier,
        Func<TLine, int, ArcDataGridRow> lineExtractor,
        Func<ArcDataGridRow, TLine> lineFactory)
    {
        ArgumentNullException.ThrowIfNull(recordIdGetter);
        ArgumentNullException.ThrowIfNull(headerExtractor);
        ArgumentNullException.ThrowIfNull(headerApplier);
        ArgumentNullException.ThrowIfNull(lineExtractor);
        ArgumentNullException.ThrowIfNull(lineFactory);
        _recordIdGetter = recordIdGetter;
        _headerExtractor = headerExtractor;
        _headerApplier = headerApplier;
        _lineExtractor = lineExtractor;
        _lineFactory = lineFactory;
    }

    /// <summary>Converts domain models into an <see cref="ArcRecordDocument"/> without reflection.</summary>
    public ArcRecordDocument ToDocument(THeader header, IReadOnlyList<TLine> lines)
    {
        ArgumentNullException.ThrowIfNull(lines);
        var rows = new ArcDataGridRow[lines.Count];
        for (var i = 0; i < lines.Count; i++)
        {
            rows[i] = _lineExtractor(lines[i], i);
        }

        return new ArcRecordDocument
        {
            RecordId = _recordIdGetter(header) ?? string.Empty,
            HeaderFields = _headerExtractor(header),
            DetailRows = rows
        };
    }

    /// <summary>Projects an <see cref="ArcRecordDocument"/> back onto strongly typed domain models without reflection.</summary>
    public (THeader Header, TLine[] Lines) FromDocument(ArcRecordDocument document, Func<THeader> headerFactory)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(headerFactory);

        var header = headerFactory();
        _headerApplier(header, document.HeaderFields);

        var lines = new TLine[document.DetailRows.Count];
        for (var i = 0; i < document.DetailRows.Count; i++)
        {
            lines[i] = _lineFactory(document.DetailRows[i]);
        }
        return (header, lines);
    }
}

/// <summary>Context passed to <see cref="ArcRecordEditor.OnConfirmLeaveAsync"/> when leaving a dirty record.</summary>
public sealed record ArcRecordLeaveContext(
    ArcRecordDocument CurrentDraft,
    ArcRecordDocument Baseline,
    ArcRecordDocument? TargetRecord,
    bool IsClosing);

/// <summary>Payload passed to <see cref="ArcRecordEditor.OnSaveAsync"/>.</summary>
public sealed record ArcRecordSaveRequest(
    ArcRecordEditMode Mode,
    ArcRecordDocument Document,
    ArcDataGridChangeSet DetailChanges);

/// <summary>Result returned by <see cref="ArcRecordEditor.OnSaveAsync"/>.</summary>
public sealed record ArcRecordSaveResult(
    bool Succeeded,
    string? ErrorMessage = null,
    ArcRecordDocument? UpdatedDocument = null)
{
    /// <summary>Creates a successful save outcome (optionally returning server-canonicalized fields/IDs).</summary>
    public static ArcRecordSaveResult Ok(ArcRecordDocument? updatedDocument = null)
        => new(true, null, updatedDocument);

    /// <summary>Creates a failed save outcome preserving the user's draft and displaying <paramref name="errorMessage"/>.</summary>
    public static ArcRecordSaveResult Fail(string errorMessage)
        => new(false, string.IsNullOrWhiteSpace(errorMessage) ? "Failed to save record." : errorMessage, null);
}
