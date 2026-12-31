using System.Globalization;
using WowUI.Core;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.ArcDesign;

/// <summary>
/// Enterprise master-detail record editor container (<c>ArcRecordEditor.wowui</c> + <c>ArcRecordEditor.wowui.cs</c>)
/// combining <see cref="ArcFormSchemaRenderer"/> master fields, <see cref="ArcDataGrid"/> detail lines, live column
/// aggregations, Add / Edit / View mode enforcement, snapshot-based dirty tracking, guarded record switching and
/// close confirmation, unified header + detail validation summary with click-to-focus error navigation, zero-reflection
/// POCO/dictionary adapters, and a re-entrancy-safe asynchronous save state machine.
/// </summary>
public partial class ArcRecordEditor
{
    internal readonly record struct SummaryItemView(string Key, string Label, string ValueText);
    internal readonly record struct ValidationIssueView(int Index, string Key, string DisplayText);
    internal readonly record struct CustomActionView(ArcRecordEditorAction Action, bool IsDisabled);

    private readonly ArcFormSchemaRenderer _headerRenderer = new() { ShowHeader = false, ShowActions = false };
    private readonly ArcDataGrid _detailGrid = new();

    private readonly ArcScopedState<ArcRecordSaveState> _saveState = new(ArcRecordSaveState.Idle);
    private readonly ArcScopedState<string?> _saveError = new(null);
    private readonly ArcScopedState<string> _detailSearchQuery = new(string.Empty);
    private readonly ArcScopedState<ArcRecordValidationIssue[]> _validationIssues = new([]);
    private readonly ArcScopedState<int> _revision = new(0);

    private ArcRecordDocument _baseline = new();
    private string _currentRecordId = string.Empty;
    private bool _lastReportedDirty;
    private bool _initialized;
    private int _detailSearchCursor = -1;
    private CancellationTokenSource? _saveCts;
    private ReactiveScheduler? _mountedScheduler;
    private ArcFormSchema? _lastObservedSchema;
    private IReadOnlyList<ArcDataGridColumn>? _lastObservedDetailCols;
    private ArcRecordEditMode _lastObservedMode;

    public ArcRecordEditor()
    {
        _headerRenderer.OnFieldValueChanged = (_, _) => HandleDraftMutated();
        _detailGrid.OnCellValueChanged = _ => HandleDraftMutated();
        _detailGrid.OnChangesUpdated = _ => HandleDraftMutated();
        _detailGrid.OnRowsReordered = _ => HandleDraftMutated();
    }

    /// <summary>Formatting culture used for detail summary aggregations (defaults to <see cref="CultureInfo.InvariantCulture"/>).</summary>
    public CultureInfo Culture { get; set; } = CultureInfo.InvariantCulture;

    /// <summary>Policy applied when switching records or closing while <see cref="IsDirty"/> is <see langword="true"/>.</summary>
    public ArcRecordLeavePolicy LeavePolicy { get; set; } = ArcRecordLeavePolicy.ConfirmWhenDirty;

    /// <summary>When <see langword="true"/> (default), saving in <see cref="ArcRecordEditMode.Add"/> mode automatically transitions to <see cref="ArcRecordEditMode.Edit"/>.</summary>
    public bool SwitchToEditModeAfterAddSave { get; set; } = true;

    /// <summary>Optional custom header slot component overriding the built-in <see cref="ArcFormSchemaRenderer"/>.</summary>
    public WowComponent? HeaderContent { get; set; }

    /// <summary>Optional extra top-bar toolbar component.</summary>
    public WowComponent? HeaderExtraContent { get; set; }

    /// <summary>Optional custom detail body component overriding the built-in <see cref="ArcDataGrid"/>.</summary>
    public WowComponent? DetailContent { get; set; }

    /// <summary>Optional custom footer action buttons.</summary>
    public IReadOnlyList<ArcRecordEditorAction>? CustomActions { get; set; }

    /// <summary>Optional row-level cross-field validation rules forwarded to the detail <see cref="ArcDataGrid"/>.</summary>
    public IReadOnlyList<ArcDataGridRowRule>? DetailRowValidators
    {
        get => _detailGrid.RowValidators;
        set => _detailGrid.RowValidators = value;
    }

    /// <summary>Optional custom master-level validator returning header validation errors (<c>fieldKey, errorMessage</c>).</summary>
    public Func<ArcRecordDocument, IReadOnlyList<(string FieldKey, string Message)>>? CustomDocumentValidator { get; set; }

    /// <summary>Asynchronous persistence handler invoked by <see cref="SaveAsync"/>.</summary>
    public Func<ArcRecordSaveRequest, CancellationToken, Task<ArcRecordSaveResult>>? OnSaveAsync { get; set; }

    /// <summary>Asynchronous confirmation callback invoked when leaving a dirty record under <see cref="ArcRecordLeavePolicy.ConfirmWhenDirty"/>.</summary>
    public Func<ArcRecordLeaveContext, Task<ArcRecordLeaveDecision>>? OnConfirmLeaveAsync { get; set; }

    /// <summary>Raised whenever any header field or detail line mutates.</summary>
    public Action<ArcRecordDocument>? OnValueChanged { get; set; }

    /// <summary>Raised whenever <see cref="IsDirty"/> transitions between clean and dirty.</summary>
    public Action<bool>? OnDirtyChanged { get; set; }

    /// <summary>Raised whenever <see cref="SaveState"/> transitions.</summary>
    public Action<ArcRecordSaveState>? OnSaveStateChanged { get; set; }

    /// <summary>Underlying master <see cref="ArcFormSchemaRenderer"/> instance.</summary>
    public ArcFormSchemaRenderer HeaderForm => _headerRenderer;

    /// <summary>Underlying detail <see cref="ArcDataGrid"/> instance.</summary>
    public ArcDataGrid DetailGrid => _detailGrid;

    /// <summary>Active record identifier.</summary>
    public string RecordId => _currentRecordId;

    /// <summary>Current asynchronous save state.</summary>
    public ArcRecordSaveState SaveState => _saveState.Value;

    /// <summary>True while an asynchronous save operation is executing.</summary>
    public bool IsSaving => _saveState.Value == ArcRecordSaveState.Saving;

    /// <summary>Error message from the last failed save attempt, or <see langword="null"/>.</summary>
    public string? SaveErrorMessage => _saveError.Value;

    /// <summary>True when <see cref="Mode"/> is <see cref="ArcRecordEditMode.View"/>.</summary>
    public bool IsReadOnlyMode => Mode == ArcRecordEditMode.View;

    /// <summary>Active detail search query text.</summary>
    public string DetailSearchQuery => _detailSearchQuery.Value;

    /// <summary>Active combined header and detail validation issues.</summary>
    public ArcRecordValidationIssue[] ValidationIssues => _validationIssues.Value;

    /// <summary>True when the current header fields or detail rows differ structurally from the baseline snapshot.</summary>
    public bool IsDirty
    {
        get
        {
            _ = _revision.Value;
            EnsureInitialized();
            if (IsReadOnlyMode) return false;
            var current = ExportCurrentDocument();
            return !current.StructurallyEquals(_baseline);
        }
    }

    /// <summary>True when the detail grid has at least one Undo entry.</summary>
    public bool CanUndoDetail => _detailGrid.CanUndo;

    /// <summary>True when the detail grid has at least one Redo entry.</summary>
    public bool CanRedoDetail => _detailGrid.CanRedo;

    private string RecordIdBadge
        => string.IsNullOrWhiteSpace(_currentRecordId) ? string.Empty : $"#{_currentRecordId}";

    private string ModeBadgeText
        => Mode switch
        {
            ArcRecordEditMode.Add => "Add",
            ArcRecordEditMode.Edit => "Edit",
            _ => "View"
        };

    private ArcStatus ModeBadgeStatus
        => Mode switch
        {
            ArcRecordEditMode.Add => ArcStatus.Success,
            ArcRecordEditMode.Edit => ArcStatus.Info,
            _ => ArcStatus.Default
        };

    private string SaveStatusText
        => SaveState switch
        {
            ArcRecordSaveState.Saving => "Saving...",
            ArcRecordSaveState.Succeeded => "Saved",
            ArcRecordSaveState.Failed => "Save Failed",
            ArcRecordSaveState.Canceled => "Save Canceled",
            _ => string.Empty
        };

    private ArcStatus SaveBadgeStatus
        => SaveState switch
        {
            ArcRecordSaveState.Saving => ArcStatus.Info,
            ArcRecordSaveState.Succeeded => ArcStatus.Success,
            ArcRecordSaveState.Failed => ArcStatus.Danger,
            ArcRecordSaveState.Canceled => ArcStatus.Warning,
            _ => ArcStatus.Default
        };

    private string ValidationHeadingText
        => string.Format(CultureInfo.InvariantCulture, "{0} validation error(s) — click an error to jump to the field/cell:", ValidationIssues.Length);

    internal ValidationIssueView[] ValidationIssueViews
    {
        get
        {
            var issues = ValidationIssues;
            if (issues.Length == 0) return [];
            var views = new ValidationIssueView[issues.Length];
            for (var i = 0; i < issues.Length; i++)
            {
                var it = issues[i];
                var loc = it.IsDetailError
                    ? $"Row {it.DetailRowIndex + 1} · {it.Label}"
                    : $"Header · {it.Label}";
                views[i] = new ValidationIssueView(i, $"err-{i}", $"{loc}: {it.Message}");
            }
            return views;
        }
    }

    internal SummaryItemView[] SummaryItems
    {
        get
        {
            _ = _revision.Value;
            var aggs = DetailAggregations;
            if (aggs is null || aggs.Count == 0) return [];

            var activeRows = _detailGrid.Rows ?? [];
            var items = new SummaryItemView[aggs.Count];
            for (var i = 0; i < aggs.Count; i++)
            {
                var agg = aggs[i];
                items[i] = new SummaryItemView(
                    Key: $"{agg.ColumnKey}::{agg.Kind}::{i}",
                    Label: $"{agg.Label}:",
                    ValueText: agg.ComputeFormatted(activeRows, Culture));
            }
            return items;
        }
    }

    internal CustomActionView[] CustomActionViews
    {
        get
        {
            var acts = CustomActions;
            if (acts is null || acts.Count == 0) return [];
            var views = new CustomActionView[acts.Count];
            for (var i = 0; i < acts.Count; i++)
            {
                var a = acts[i];
                var disabled = (a.DisabledWhileSaving && IsSaving) || (a.DisabledInViewMode && IsReadOnlyMode);
                views[i] = new CustomActionView(a, disabled);
            }
            return views;
        }
    }

    // ═══════════════════════════════════════════════════════════════════════════
    // RECORD LOADING, POCO ADAPTERS, MODES & GUARDED NAVIGATION
    // ═══════════════════════════════════════════════════════════════════════════

    /// <summary>Switches between <see cref="ArcRecordEditMode.Add"/>, <see cref="ArcRecordEditMode.Edit"/>, and <see cref="ArcRecordEditMode.View"/>.</summary>
    public void SetMode(ArcRecordEditMode mode)
    {
        if (IsSaving) return;
        Mode = mode;
        SyncChildControlPermissions();
        _revision.Value = _revision.Peek() + 1;
        CheckAndNotifyDirtyTransition();
    }

    /// <summary>Immediately loads <paramref name="document"/> as the new clean baseline snapshot.</summary>
    public void LoadDocument(ArcRecordDocument document, ArcRecordEditMode? mode = null)
    {
        ArgumentNullException.ThrowIfNull(document);
        CancelSave();
        EnsureChildSchemasBound();

        if (mode.HasValue)
        {
            Mode = mode.Value;
        }

        ApplyDocumentSnapshot(document);
        _baseline = ExportCurrentDocument();
        _validationIssues.Value = [];
        _saveError.Value = null;
        SetSaveState(ArcRecordSaveState.Idle);
        SyncChildControlPermissions();
        _revision.Value = _revision.Peek() + 1;
        CheckAndNotifyDirtyTransition();
    }

    /// <summary>Initializes a fresh blank record in <see cref="ArcRecordEditMode.Add"/> mode using schema &amp; column defaults.</summary>
    public void BeginNewRecord(string recordId = "")
    {
        EnsureChildSchemasBound();
        _headerRenderer.Reset();
        var defaultHeader = _headerRenderer.GetSubmitValues();
        LoadDocument(
            new ArcRecordDocument
            {
                RecordId = recordId,
                HeaderFields = defaultHeader,
                DetailRows = []
            },
            ArcRecordEditMode.Add);
    }

    /// <summary>Loads strongly typed master/detail domain POCOs into the editor with zero reflection.</summary>
    public void LoadModel<THeader, TLine>(
        THeader header,
        IReadOnlyList<TLine> lines,
        ArcRecordModelAdapter<THeader, TLine> adapter,
        ArcRecordEditMode mode = ArcRecordEditMode.Edit)
    {
        ArgumentNullException.ThrowIfNull(adapter);
        LoadDocument(adapter.ToDocument(header, lines), mode);
    }

    /// <summary>Exports the live master/detail state back into strongly typed domain POCOs with zero reflection.</summary>
    public (THeader Header, TLine[] Lines) ExportModel<THeader, TLine>(
        Func<THeader> headerFactory,
        ArcRecordModelAdapter<THeader, TLine> adapter)
    {
        ArgumentNullException.ThrowIfNull(adapter);
        return adapter.FromDocument(ExportCurrentDocument(), headerFactory);
    }

    /// <summary>Exports an immutable <see cref="ArcRecordDocument"/> snapshot of the live draft.</summary>
    public ArcRecordDocument ExportCurrentDocument()
    {
        EnsureInitialized();
        var headerValues = new Dictionary<string, string>(StringComparer.Ordinal);
        if (HeaderSchema is { } schema)
        {
            for (var i = 0; i < schema.Fields.Count; i++)
            {
                var key = schema.Fields[i].Key.Trim();
                if (key.Length > 0)
                {
                    headerValues[key] = _headerRenderer.GetFieldValue(key);
                }
            }
        }

        var rows = _detailGrid.Rows ?? [];
        var clonedRows = new ArcDataGridRow[rows.Count];
        for (var i = 0; i < rows.Count; i++)
        {
            var r = rows[i];
            clonedRows[i] = new ArcDataGridRow(r.Id, new Dictionary<string, string>(r.Cells, StringComparer.Ordinal))
            {
                TypedCells = r.TypedCells is not null
                    ? new Dictionary<string, ArcDataGridCellValue>(r.TypedCells, StringComparer.Ordinal)
                    : null
            };
        }

        return new ArcRecordDocument
        {
            RecordId = _currentRecordId,
            HeaderFields = headerValues,
            DetailRows = clonedRows
        };
    }

    /// <summary>
    /// Attempts to switch to <paramref name="nextDocument"/>, enforcing <see cref="LeavePolicy"/> and
    /// <see cref="OnConfirmLeaveAsync"/> when unsaved changes exist.
    /// </summary>
    public async Task<bool> TrySwitchRecordAsync(ArcRecordDocument nextDocument, ArcRecordEditMode? nextMode = null)
    {
        ArgumentNullException.ThrowIfNull(nextDocument);
        if (IsSaving) return false;

        if (IsDirty)
        {
            var allowed = await EvaluateLeavePermissionAsync(targetRecord: nextDocument, isClosing: false).ConfigureAwait(false);
            if (!allowed) return false;
        }

        MarshalToUi(() => LoadDocument(nextDocument, nextMode));
        return true;
    }

    /// <summary>Evaluates whether the editor can close right now according to <see cref="LeavePolicy"/>.</summary>
    public async Task<bool> CanCloseAsync()
    {
        if (IsSaving) return false;
        if (!IsDirty) return true;
        return await EvaluateLeavePermissionAsync(targetRecord: null, isClosing: true).ConfigureAwait(false);
    }

    /// <summary>Reverts all unsaved header and detail edits back to the baseline snapshot.</summary>
    public void RevertChanges()
    {
        if (IsSaving) return;
        EnsureInitialized();
        ApplyDocumentSnapshot(_baseline);
        _validationIssues.Value = [];
        _saveError.Value = null;
        SetSaveState(ArcRecordSaveState.Idle);
        _revision.Value = _revision.Peek() + 1;
        CheckAndNotifyDirtyTransition();
        OnValueChanged?.Invoke(ExportCurrentDocument());
    }

    // ═══════════════════════════════════════════════════════════════════════════
    // HEADER & DETAIL MUTATIONS, SEARCH, UNIFIED VALIDATION & ASYNC SAVE
    // ═══════════════════════════════════════════════════════════════════════════

    /// <summary>Sets a master header field value when editable.</summary>
    public bool SetHeaderValue(string fieldKey, string? value)
    {
        if (IsReadOnlyMode || IsSaving) return false;
        EnsureInitialized();
        _headerRenderer.SetFieldValue(fieldKey, value);
        HandleDraftMutated();
        return true;
    }

    /// <summary>Reads a master header field value.</summary>
    public string GetHeaderValue(string fieldKey)
    {
        EnsureInitialized();
        return _headerRenderer.GetFieldValue(fieldKey);
    }

    /// <summary>Appends a new detail row initialized with column defaults.</summary>
    public ArcDataGridRow? AddDetailRow(string? id = null, IReadOnlyDictionary<string, ArcDataGridCellValue>? typedValues = null)
    {
        if (IsReadOnlyMode || IsSaving) return null;
        EnsureInitialized();
        var added = _detailGrid.AddRow(id, typedValues);
        HandleDraftMutated();
        return added;
    }

    /// <summary>Inserts a detail row at <paramref name="index"/> (or above the selected row).</summary>
    public ArcDataGridRow? InsertDetailRow(int? index = null, string? id = null, IReadOnlyDictionary<string, ArcDataGridCellValue>? typedValues = null)
    {
        if (IsReadOnlyMode || IsSaving) return null;
        EnsureInitialized();
        var targetIdx = index ?? Math.Max(0, _detailGrid.SelectedRow);
        var inserted = _detailGrid.InsertRow(targetIdx, id, typedValues);
        HandleDraftMutated();
        return inserted;
    }

    /// <summary>Duplicates the detail row at <paramref name="rowIndex"/> (or active selected row).</summary>
    public ArcDataGridRow? DuplicateDetailRow(int? rowIndex = null)
    {
        if (IsReadOnlyMode || IsSaving) return null;
        EnsureInitialized();
        var targetIdx = rowIndex ?? _detailGrid.SelectedRow;
        if (targetIdx < 0) return null;
        var dup = _detailGrid.DuplicateRow(targetIdx);
        if (dup is not null) HandleDraftMutated();
        return dup;
    }

    /// <summary>Deletes the detail row at <paramref name="rowIndex"/> (or active selection).</summary>
    public bool DeleteDetailRow(int? rowIndex = null)
    {
        if (IsReadOnlyMode || IsSaving) return false;
        EnsureInitialized();
        bool removed;
        if (rowIndex.HasValue)
        {
            removed = _detailGrid.RemoveRow(rowIndex.Value);
        }
        else if (_detailGrid.SelectedRow >= 0)
        {
            removed = _detailGrid.RemoveSelectedRows() > 0;
        }
        else
        {
            removed = false;
        }

        if (removed) HandleDraftMutated();
        return removed;
    }

    /// <summary>Finds and selects the next detail cell matching <paramref name="query"/>.</summary>
    public bool FindNextDetail(string? query = null)
    {
        var q = (query ?? _detailSearchQuery.Peek()).Trim();
        _detailSearchQuery.Value = q;
        if (q.Length == 0) return false;

        var cols = _detailGrid.Columns;
        var rowCount = _detailGrid.VisibleRowCount;
        if (cols is null || cols.Count == 0 || rowCount == 0) return false;

        var totalCells = rowCount * cols.Count;
        for (var step = 1; step <= totalCells; step++)
        {
            var flat = (_detailSearchCursor + step) % totalCells;
            var r = flat / cols.Count;
            var c = flat % cols.Count;
            var text = _detailGrid.GetCellValue(r, c);
            if (!string.IsNullOrEmpty(text) && text.Contains(q, StringComparison.OrdinalIgnoreCase))
            {
                _detailSearchCursor = flat;
                _detailGrid.SelectCell(r, c);
                return true;
            }
        }
        return false;
    }

    /// <summary>Validates all visible header fields, custom document rules, and detail rows, populating <see cref="ValidationIssues"/>.</summary>
    public bool ValidateAll()
    {
        EnsureInitialized();
        var issues = new List<ArcRecordValidationIssue>();

        _ = _headerRenderer.Validate();
        var headerErrors = _headerRenderer.GetErrors();
        if (HeaderSchema is { } schema)
        {
            for (var i = 0; i < schema.Fields.Count; i++)
            {
                var f = schema.Fields[i];
                if (headerErrors.TryGetValue(f.Key, out var msg))
                {
                    issues.Add(new ArcRecordValidationIssue(
                        IsDetailError: false,
                        FieldOrColumnKey: f.Key,
                        Label: f.Label,
                        Message: msg));
                }
            }
        }

        if (CustomDocumentValidator is not null)
        {
            var docErrors = CustomDocumentValidator(ExportCurrentDocument());
            for (var i = 0; i < docErrors.Count; i++)
            {
                issues.Add(new ArcRecordValidationIssue(
                    IsDetailError: false,
                    FieldOrColumnKey: docErrors[i].FieldKey,
                    Label: docErrors[i].FieldKey,
                    Message: docErrors[i].Message));
            }
        }

        var detailSummary = _detailGrid.ValidateAll();
        for (var i = 0; i < detailSummary.Errors.Count; i++)
        {
            var de = detailSummary.Errors[i];
            issues.Add(new ArcRecordValidationIssue(
                IsDetailError: true,
                FieldOrColumnKey: de.ColumnKey,
                Label: de.ColumnTitle,
                Message: de.Message,
                DetailRowId: de.RowId,
                DetailRowIndex: de.RowIndex,
                DetailColumnIndex: de.ColumnIndex));
        }

        _validationIssues.Value = issues.ToArray();
        _revision.Value = _revision.Peek() + 1;
        return issues.Count == 0;
    }

    /// <summary>Jumps selection/focus directly to the validation issue at <paramref name="issueIndex"/>.</summary>
    public bool FocusValidationIssue(int issueIndex)
    {
        var issues = ValidationIssues;
        if (issueIndex < 0 || issueIndex >= issues.Length) return false;

        var target = issues[issueIndex];
        if (target.IsDetailError && target.DetailRowIndex >= 0 && target.DetailColumnIndex >= 0)
        {
            _detailGrid.SelectCell(target.DetailRowIndex, target.DetailColumnIndex);
            return true;
        }
        return !target.IsDetailError;
    }

    /// <summary>Cancels an in-flight <see cref="SaveAsync"/> operation while preserving the unsaved draft.</summary>
    public void CancelSave()
    {
        if (_saveCts is null) return;
        try
        {
            _saveCts.Cancel();
        }
        catch (ObjectDisposedException)
        {
        }
    }

    /// <summary>
    /// Validates and asynchronously saves the master-detail record. Blocks duplicate submissions while saving,
    /// clears dirty state on success, and preserves the user's draft with retry support on failure.
    /// </summary>
    public async Task<bool> SaveAsync(CancellationToken externalCancellationToken = default)
    {
        if (IsReadOnlyMode || IsSaving)
        {
            return false;
        }

        EnsureInitialized();
        if (!ValidateAll())
        {
            _ = FocusValidationIssue(0);
            return false;
        }

        var cts = CancellationTokenSource.CreateLinkedTokenSource(externalCancellationToken);
        _saveCts = cts;
        _saveError.Value = null;
        SetSaveState(ArcRecordSaveState.Saving);
        SyncChildControlPermissions();
        _revision.Value = _revision.Peek() + 1;

        var docSnap = ExportCurrentDocument();
        var detailChanges = _detailGrid.GetChanges();

        ArcRecordSaveResult outcome;
        var wasCanceled = false;
        try
        {
            if (OnSaveAsync is not null)
            {
                outcome = await OnSaveAsync(new ArcRecordSaveRequest(Mode, docSnap, detailChanges), cts.Token).ConfigureAwait(false);
            }
            else
            {
                outcome = ArcRecordSaveResult.Ok();
            }
        }
        catch (OperationCanceledException)
        {
            wasCanceled = true;
            outcome = ArcRecordSaveResult.Fail("Save canceled.");
        }
        catch (Exception ex)
        {
            outcome = ArcRecordSaveResult.Fail(ex.Message);
        }

        var succeeded = !wasCanceled && outcome.Succeeded;
        void CompleteSaveOnUi()
        {
            if (ReferenceEquals(_saveCts, cts))
            {
                _saveCts = null;
                cts.Dispose();
            }

            if (wasCanceled)
            {
                _saveError.Value = null;
                SetSaveState(ArcRecordSaveState.Canceled);
                SyncChildControlPermissions();
                _revision.Value = _revision.Peek() + 1;
                return;
            }

            if (!outcome.Succeeded)
            {
                _saveError.Value = outcome.ErrorMessage ?? "Failed to save record.";
                SetSaveState(ArcRecordSaveState.Failed);
                SyncChildControlPermissions();
                _revision.Value = _revision.Peek() + 1;
                return;
            }

            if (outcome.UpdatedDocument is { } serverDoc)
            {
                ApplyDocumentSnapshot(serverDoc);
            }
            else
            {
                _detailGrid.AcceptChanges();
            }

            if (Mode == ArcRecordEditMode.Add && SwitchToEditModeAfterAddSave)
            {
                Mode = ArcRecordEditMode.Edit;
            }

            _baseline = ExportCurrentDocument();
            _validationIssues.Value = [];
            _saveError.Value = null;
            SetSaveState(ArcRecordSaveState.Succeeded);
            SyncChildControlPermissions();
            _revision.Value = _revision.Peek() + 1;
            CheckAndNotifyDirtyTransition();
        }

        MarshalToUi(CompleteSaveOnUi);
        return succeeded;
    }

    // ═══════════════════════════════════════════════════════════════════════════
    // LIFECYCLE & THEME
    // ═══════════════════════════════════════════════════════════════════════════

    partial void OnBuilding(ref ComponentMountContext ctx, ref DisposableBag disposables)
    {
        AttachArena(ctx.Arena);
        _mountedScheduler = ReactiveScheduler.Current;
        EnsureInitialized();
        _saveState.Attach(ref disposables);
        _saveError.Attach(ref disposables);
        _detailSearchQuery.Attach(ref disposables);
        _validationIssues.Attach(ref disposables);
        _revision.Attach(ref disposables);
    }

    partial void OnBuilt(ref ComponentMountContext ctx, NodeId rootNode, ref DisposableBag disposables)
    {
        var arena = ctx.Arena;
        var scheduler = ReactiveScheduler.Current;
        _mountedScheduler = scheduler;

        disposables.Add(new ReactiveEffect(() =>
        {
            var nextSchema = HeaderSchema;
            var nextCols = DetailColumns;
            var nextMode = Mode;
            var nextCompact = Compact;
            var nextOverlays = OverlayManager;

            _headerRenderer.OverlayManager = nextOverlays;
            _detailGrid.Compact = nextCompact;

            if (!ReferenceEquals(nextSchema, _lastObservedSchema))
            {
                _lastObservedSchema = nextSchema;
                _headerRenderer.ReloadSchema(nextSchema);
            }

            if (!ReferenceEquals(nextCols, _lastObservedDetailCols))
            {
                _lastObservedDetailCols = nextCols;
                _detailGrid.Columns = nextCols;
            }

            if (nextMode != _lastObservedMode)
            {
                _lastObservedMode = nextMode;
                SyncChildControlPermissions();
            }
        }, scheduler));

        disposables.Add(new ActionDisposable(() =>
        {
            CancelSave();
            _mountedScheduler = null;
        }));

        BindConfigThemeIfPresent(arena, rootNode, ref disposables);
    }

    protected override void RegisterOwnStyleSheet(
        NodeArena arena,
        in ResolvedTheme theme,
        StyleSheetCache cache,
        ArcConfigProvider? config)
    {
        var global = ResolveArcToken(in theme, config, out var patchHash);
        ActiveStyleSheet = RegisterGeneratedStyleSheet(arena, in theme, in global, cache, patchHash);
    }

    // ═══════════════════════════════════════════════════════════════════════════
    // INTERNAL HELPERS & HANDLERS
    // ═══════════════════════════════════════════════════════════════════════════

    private void EnsureInitialized()
    {
        if (_initialized) return;
        _initialized = true;
        EnsureChildSchemasBound();
        SyncChildControlPermissions();
        _baseline = ExportCurrentDocument();
    }

    private void EnsureChildSchemasBound()
    {
        if (!ReferenceEquals(HeaderSchema, _lastObservedSchema))
        {
            _lastObservedSchema = HeaderSchema;
            _headerRenderer.ReloadSchema(HeaderSchema);
        }
        if (!ReferenceEquals(DetailColumns, _lastObservedDetailCols))
        {
            _lastObservedDetailCols = DetailColumns;
            _detailGrid.Columns = DetailColumns;
        }
        _lastObservedMode = Mode;
    }

    private void SyncChildControlPermissions()
    {
        var ro = IsReadOnlyMode;
        var saving = IsSaving;
        _headerRenderer.ReadOnly = ro;
        _headerRenderer.Disabled = saving;
        _detailGrid.Editable = !ro && !saving;
    }

    private void ApplyDocumentSnapshot(ArcRecordDocument doc)
    {
        _currentRecordId = doc.RecordId ?? string.Empty;
        _headerRenderer.Reset();
        _headerRenderer.SetValues(doc.HeaderFields);

        var clonedRows = new ArcDataGridRow[doc.DetailRows.Count];
        for (var i = 0; i < doc.DetailRows.Count; i++)
        {
            var r = doc.DetailRows[i];
            clonedRows[i] = new ArcDataGridRow(r.Id, new Dictionary<string, string>(r.Cells, StringComparer.Ordinal))
            {
                TypedCells = r.TypedCells is not null
                    ? new Dictionary<string, ArcDataGridCellValue>(r.TypedCells, StringComparer.Ordinal)
                    : null
            };
        }
        _detailGrid.Rows = clonedRows;
        _detailGrid.AcceptChanges();
    }

    private async Task<bool> EvaluateLeavePermissionAsync(ArcRecordDocument? targetRecord, bool isClosing)
    {
        switch (LeavePolicy)
        {
            case ArcRecordLeavePolicy.DiscardAutomatically:
                return true;

            case ArcRecordLeavePolicy.BlockWhenDirty:
                return false;

            default:
            {
                if (OnConfirmLeaveAsync is null)
                {
                    return false;
                }

                var decision = await OnConfirmLeaveAsync(
                    new ArcRecordLeaveContext(ExportCurrentDocument(), _baseline.Clone(), targetRecord, isClosing)).ConfigureAwait(false);

                return decision switch
                {
                    ArcRecordLeaveDecision.DiscardAndProceed => true,
                    ArcRecordLeaveDecision.SaveAndProceed => await SaveAsync().ConfigureAwait(false),
                    _ => false
                };
            }
        }
    }

    private void MarshalToUi(Action callback)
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

    private void HandleDraftMutated()
    {
        if (!_initialized) return;
        if (_saveState.Peek() is ArcRecordSaveState.Succeeded or ArcRecordSaveState.Canceled)
        {
            SetSaveState(ArcRecordSaveState.Idle);
        }
        _revision.Value = _revision.Peek() + 1;
        CheckAndNotifyDirtyTransition();
        OnValueChanged?.Invoke(ExportCurrentDocument());
    }

    private void CheckAndNotifyDirtyTransition()
    {
        var nowDirty = IsDirty;
        if (nowDirty != _lastReportedDirty)
        {
            _lastReportedDirty = nowDirty;
            OnDirtyChanged?.Invoke(nowDirty);
        }
    }

    private void SetSaveState(ArcRecordSaveState next)
    {
        if (_saveState.Peek() == next) return;
        _saveState.Value = next;
        OnSaveStateChanged?.Invoke(next);
    }

    private void HandleAddDetailClick() => _ = AddDetailRow();

    private void HandleInsertDetailClick() => _ = InsertDetailRow();

    private void HandleDuplicateDetailClick() => _ = DuplicateDetailRow();

    private void HandleDeleteDetailClick() => _ = DeleteDetailRow();

    private void HandleUndoDetailClick()
    {
        if (_detailGrid.Undo()) HandleDraftMutated();
    }

    private void HandleRedoDetailClick()
    {
        if (_detailGrid.Redo()) HandleDraftMutated();
    }

    private void HandleDetailSearchChange(string query) => _ = FindNextDetail(query);

    private void HandleRevertClick() => RevertChanges();

    private void HandleSaveClick() => _ = SaveAsync();

    private void HandleRetrySaveClick() => _ = SaveAsync();

    private void HandleCancelSaveClick() => CancelSave();
}
