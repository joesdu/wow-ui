using System.Globalization;
using WowUI.Controls;
using WowUI.Core;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.ArcDesign;

/// <summary>
/// Interactive visual form schema designer (<c>ArcFormDesigner.wowui</c> + <c>ArcFormDesigner.wowui.cs</c>)
/// providing a draggable field palette, multi-column grid canvas with drag-and-drop reordering and column-span
/// resizing, property &amp; conditional-rule inspector, atomic Undo/Redo history, live <see cref="ArcFormSchemaRenderer"/>
/// preview toggle, and Native-AOT-safe JSON serialization round-trip.
/// </summary>
public partial class ArcFormDesigner
{
    public const string PaletteDragFormat = "application/x-wowui-formdesigner-palette";
    public const string CanvasFieldDragFormat = "application/x-wowui-formdesigner-field";

    internal readonly record struct PaletteEntry(string Key, string Label, ArcFormSchemaFieldType FieldType);
    internal sealed record CanvasCardView(
        int Index,
        string Key,
        string TitleText,
        string TypeBadge,
        string MetaText,
        int ClampedSpan,
        bool IsSelected);

    private sealed record DesignerDragToken(bool FromPalette, ArcFormSchemaFieldType FieldType, int SourceIndex);

    private static readonly PaletteEntry[] StaticPalette =
    [
        new("text", "Text Input", ArcFormSchemaFieldType.Text),
        new("multiline", "Multiline", ArcFormSchemaFieldType.Multiline),
        new("wholenumber", "Whole Number", ArcFormSchemaFieldType.WholeNumber),
        new("number", "Decimal", ArcFormSchemaFieldType.Number),
        new("money", "Money", ArcFormSchemaFieldType.Money),
        new("boolean", "Checkbox", ArcFormSchemaFieldType.Boolean),
        new("enum", "Enum Select", ArcFormSchemaFieldType.Enum),
        new("date", "Date Picker", ArcFormSchemaFieldType.Date),
        new("lookup", "Lookup (F7)", ArcFormSchemaFieldType.Lookup)
    ];

    private readonly List<ArcFormSchema> _undoStack = [];
    private readonly List<ArcFormSchema> _redoStack = [];
    private readonly ArcScopedState<string?> _selectedFieldKey = new(null);
    private readonly ArcScopedState<int> _revision = new(0);

    private ArcFormSchema _workingSchema = new() { Title = "Untitled Form", Columns = 2 };
    private ArcFormSchema? _lastSyncedExternalSchema;
    private bool _initialized;
    private int _nextFieldSeq;

    /// <summary>Maximum Undo history depth (default <c>64</c>).</summary>
    public int MaxUndoDepth
    {
        get => _maxUndoDepth;
        set => _maxUndoDepth = Math.Max(1, value);
    }
    private int _maxUndoDepth = 64;

    /// <summary>Current working <see cref="ArcFormSchema"/> edited by this designer.</summary>
    public ArcFormSchema WorkingSchema
    {
        get
        {
            _ = _revision.Value;
            EnsureInitialized();
            return _workingSchema;
        }
    }

    /// <summary>Currently selected field key on the canvas, or <see langword="null"/>.</summary>
    public string? SelectedFieldKey => _selectedFieldKey.Value;

    /// <summary>Currently selected <see cref="ArcFormFieldSchema"/>, or <see langword="null"/>.</summary>
    public ArcFormFieldSchema? SelectedField
    {
        get
        {
            _ = _revision.Value;
            EnsureInitialized();
            var key = _selectedFieldKey.Value;
            if (string.IsNullOrEmpty(key)) return null;
            for (var i = 0; i < _workingSchema.Fields.Count; i++)
            {
                if (string.Equals(_workingSchema.Fields[i].Key, key, StringComparison.Ordinal))
                {
                    return _workingSchema.Fields[i];
                }
            }
            return null;
        }
    }

    /// <summary>True when at least one design action can be undone.</summary>
    public bool CanUndo
    {
        get
        {
            _ = _revision.Value;
            return _undoStack.Count > 0;
        }
    }

    /// <summary>True when at least one undone design action can be redone.</summary>
    public bool CanRedo
    {
        get
        {
            _ = _revision.Value;
            return _redoStack.Count > 0;
        }
    }

    /// <summary>Active number of grid columns (<c>1..4</c>).</summary>
    public int GridColumns => Math.Clamp(WorkingSchema.Columns, 1, 4);

    internal static PaletteEntry[] PaletteEntries => StaticPalette;

    private string EffectiveFormTitle
        => string.IsNullOrWhiteSpace(WorkingSchema.Title) ? "Form Designer" : WorkingSchema.Title;

    private string ToolbarStatsText
    {
        get
        {
            var analysis = ArcFormSchemaEngine.Analyze(WorkingSchema);
            return analysis.Diagnostics.Count > 0
                ? string.Format(CultureInfo.InvariantCulture, "{0} fields · {1} warning(s)", WorkingSchema.Fields.Count, analysis.Diagnostics.Count)
                : string.Format(CultureInfo.InvariantCulture, "{0} fields", WorkingSchema.Fields.Count);
        }
    }

    private string ColumnsButtonText
        => string.Format(CultureInfo.InvariantCulture, "{0} Cols", GridColumns);

    internal CanvasCardView[] CanvasItems
    {
        get
        {
            _ = _revision.Value;
            EnsureInitialized();
            var fields = _workingSchema.Fields;
            if (fields.Count == 0) return [];

            var maxCols = Math.Clamp(_workingSchema.Columns, 1, 4);
            var selKey = _selectedFieldKey.Value;
            var views = new CanvasCardView[fields.Count];

            for (var i = 0; i < fields.Count; i++)
            {
                var f = fields[i];
                var span = Math.Clamp(f.ColSpan <= 0 ? 1 : f.ColSpan, 1, maxCols);
                var reqPrefix = f.Required ? "* " : string.Empty;
                var condCount = f.Conditions?.Length ?? 0;
                var meta = condCount > 0
                    ? string.Format(CultureInfo.InvariantCulture, "{0} · span {1}/{2} · {3} rule(s)", f.Key, span, maxCols, condCount)
                    : string.Format(CultureInfo.InvariantCulture, "{0} · span {1}/{2}", f.Key, span, maxCols);

                views[i] = new CanvasCardView(
                    Index: i,
                    Key: f.Key,
                    TitleText: $"{reqPrefix}{f.Label}",
                    TypeBadge: f.FieldType.ToString(),
                    MetaText: meta,
                    ClampedSpan: span,
                    IsSelected: string.Equals(f.Key, selKey, StringComparison.Ordinal));
            }

            return views;
        }
    }

    private string SelectedLabel => SelectedField?.Label ?? string.Empty;
    private string SelectedDefaultValue => SelectedField?.DefaultValue ?? string.Empty;
    private bool SelectedRequired => SelectedField?.Required ?? false;
    private bool SelectedReadOnly => SelectedField?.ReadOnly ?? false;
    private bool SelectedClearOnHide => SelectedField?.ClearValueWhenHidden ?? false;

    private string SelectedVisibleWhenExpr
    {
        get
        {
            var f = SelectedField;
            if (f?.Conditions is not { Length: > 0 } conds) return string.Empty;
            for (var i = 0; i < conds.Length; i++)
            {
                if (conds[i].Action == ArcFormConditionAction.Visible
                    && conds[i].Condition.Clauses is { Length: > 0 } clauses)
                {
                    var c = clauses[0];
                    return string.IsNullOrEmpty(c.SourceFieldKey) ? string.Empty : $"{c.SourceFieldKey}={c.CompareValue}";
                }
            }
            return string.Empty;
        }
    }

    // ═══════════════════════════════════════════════════════════════════════════
    // PUBLIC DESIGNER OPERATIONS (PALETTE, DRAG/REORDER, SPAN, PROPS, UNDO/REDO, JSON)
    // ═══════════════════════════════════════════════════════════════════════════

    /// <summary>Serializes the current <see cref="WorkingSchema"/> to Native-AOT-safe JSON.</summary>
    public string ExportJson(bool indented = true)
    {
        EnsureInitialized();
        return _workingSchema.ToJson(indented);
    }

    /// <summary>Loads an <see cref="ArcFormSchema"/> from JSON while recording an Undo snapshot.</summary>
    public bool LoadJson(string json, out string? errorMessage, bool recordUndo = true)
    {
        if (!ArcFormSchema.TryFromJson(json, out var parsed, out errorMessage) || parsed is null)
        {
            return false;
        }

        EnsureInitialized();
        if (recordUndo)
        {
            PushUndoSnapshot();
        }
        else
        {
            _undoStack.Clear();
            _redoStack.Clear();
        }

        _workingSchema = parsed.Clone();
        NormalizeOrders();
        _selectedFieldKey.Value = _workingSchema.Fields.Count > 0 ? _workingSchema.Fields[0].Key : null;
        CommitWorkingSchema();
        return true;
    }

    /// <summary>Selects the field identified by <paramref name="fieldKey"/> for inspection.</summary>
    public void SelectField(string? fieldKey)
    {
        EnsureInitialized();
        _selectedFieldKey.Value = fieldKey;
    }

    /// <summary>Sets the total grid column count (<c>1..4</c>) and records an Undo entry.</summary>
    public void SetGridColumns(int columns)
    {
        EnsureInitialized();
        var clamped = Math.Clamp(columns, 1, 4);
        if (_workingSchema.Columns == clamped) return;

        PushUndoSnapshot();
        _workingSchema.Columns = clamped;
        for (var i = 0; i < _workingSchema.Fields.Count; i++)
        {
            if (_workingSchema.Fields[i].ColSpan > clamped)
            {
                _workingSchema.Fields[i].ColSpan = clamped;
            }
        }
        CommitWorkingSchema();
    }

    /// <summary>Adds a new field of <paramref name="fieldType"/> onto the canvas and selects it.</summary>
    public ArcFormFieldSchema AddFieldOfType(ArcFormSchemaFieldType fieldType, string? key = null, string? label = null)
    {
        EnsureInitialized();
        PushUndoSnapshot();

        var fieldKey = string.IsNullOrWhiteSpace(key) ? GenerateFieldKey(fieldType) : EnsureUniqueFieldKey(key.Trim());
        var fieldLabel = string.IsNullOrWhiteSpace(label) ? $"{fieldType} {_workingSchema.Fields.Count + 1}" : label.Trim();

        var created = new ArcFormFieldSchema
        {
            Key = fieldKey,
            Label = fieldLabel,
            FieldType = fieldType,
            ColSpan = fieldType == ArcFormSchemaFieldType.Multiline ? Math.Min(2, Math.Max(1, _workingSchema.Columns)) : 1,
            Order = _workingSchema.Fields.Count,
            Options = fieldType == ArcFormSchemaFieldType.Enum
                ? [new ArcFormOptionSchema("opt1", "Option 1"), new ArcFormOptionSchema("opt2", "Option 2")]
                : null
        };

        _workingSchema.Fields.Add(created);
        NormalizeOrders();
        _selectedFieldKey.Value = created.Key;
        CommitWorkingSchema();
        return created;
    }

    /// <summary>Removes the field identified by <paramref name="fieldKey"/> and records an Undo entry.</summary>
    public bool RemoveField(string fieldKey)
    {
        if (string.IsNullOrEmpty(fieldKey)) return false;
        EnsureInitialized();

        var idx = FindFieldIndex(fieldKey);
        if (idx < 0) return false;

        PushUndoSnapshot();
        _workingSchema.Fields.RemoveAt(idx);
        NormalizeOrders();

        if (string.Equals(_selectedFieldKey.Peek(), fieldKey, StringComparison.Ordinal))
        {
            _selectedFieldKey.Value = _workingSchema.Fields.Count > 0
                ? _workingSchema.Fields[Math.Min(idx, _workingSchema.Fields.Count - 1)].Key
                : null;
        }

        CommitWorkingSchema();
        return true;
    }

    /// <summary>Moves the field at <paramref name="fromIndex"/> to <paramref name="toIndex"/> on the canvas grid.</summary>
    public bool MoveField(int fromIndex, int toIndex)
    {
        EnsureInitialized();
        var count = _workingSchema.Fields.Count;
        if (count < 2) return false;

        var src = Math.Clamp(fromIndex, 0, count - 1);
        var dst = Math.Clamp(toIndex, 0, count - 1);
        if (src == dst) return false;

        PushUndoSnapshot();
        var item = _workingSchema.Fields[src];
        _workingSchema.Fields.RemoveAt(src);
        _workingSchema.Fields.Insert(dst, item);
        NormalizeOrders();
        _selectedFieldKey.Value = item.Key;
        CommitWorkingSchema();
        return true;
    }

    /// <summary>Adjusts the column span of <paramref name="fieldKey"/> within [<c>1..GridColumns</c>].</summary>
    public bool SetFieldColSpan(string fieldKey, int colSpan)
    {
        EnsureInitialized();
        var idx = FindFieldIndex(fieldKey);
        if (idx < 0) return false;

        var maxCols = Math.Clamp(_workingSchema.Columns, 1, 4);
        var nextSpan = Math.Clamp(colSpan, 1, maxCols);
        if (_workingSchema.Fields[idx].ColSpan == nextSpan) return false;

        PushUndoSnapshot();
        _workingSchema.Fields[idx].ColSpan = nextSpan;
        CommitWorkingSchema();
        return true;
    }

    /// <summary>Mutates a field via <paramref name="mutator"/> as one atomic Undo step.</summary>
    public bool UpdateField(string fieldKey, Action<ArcFormFieldSchema> mutator)
    {
        ArgumentNullException.ThrowIfNull(mutator);
        EnsureInitialized();
        var idx = FindFieldIndex(fieldKey);
        if (idx < 0) return false;

        PushUndoSnapshot();
        mutator(_workingSchema.Fields[idx]);
        CommitWorkingSchema();
        return true;
    }

    /// <summary>Toggles between visual design mode and live <see cref="ArcFormSchemaRenderer"/> preview.</summary>
    public void TogglePreviewMode()
    {
        PreviewMode = !PreviewMode;
        _revision.Value = _revision.Peek() + 1;
    }

    /// <summary>Undoes the most recent schema edit.</summary>
    public bool Undo()
    {
        EnsureInitialized();
        if (_undoStack.Count == 0) return false;

        _redoStack.Add(_workingSchema.Clone());
        var lastIdx = _undoStack.Count - 1;
        _workingSchema = _undoStack[lastIdx];
        _undoStack.RemoveAt(lastIdx);
        EnsureSelectionValid();
        CommitWorkingSchema();
        return true;
    }

    /// <summary>Redoes the most recently undone schema edit.</summary>
    public bool Redo()
    {
        EnsureInitialized();
        if (_redoStack.Count == 0) return false;

        _undoStack.Add(_workingSchema.Clone());
        var lastIdx = _redoStack.Count - 1;
        _workingSchema = _redoStack[lastIdx];
        _redoStack.RemoveAt(lastIdx);
        EnsureSelectionValid();
        CommitWorkingSchema();
        return true;
    }

    // ═══════════════════════════════════════════════════════════════════════════
    // LIFECYCLE & THEME
    // ═══════════════════════════════════════════════════════════════════════════

    partial void OnBuilding(ref ComponentMountContext ctx, ref DisposableBag disposables)
    {
        AttachArena(ctx.Arena);
        EnsureInitialized();
        _selectedFieldKey.Attach(ref disposables);
        _revision.Attach(ref disposables);
    }

    partial void OnBuilt(ref ComponentMountContext ctx, NodeId rootNode, ref DisposableBag disposables)
    {
        var arena = ctx.Arena;
        var scheduler = ReactiveScheduler.Current;

        disposables.Add(new ReactiveEffect(() =>
        {
            var ext = Schema;
            if (!ReferenceEquals(ext, _lastSyncedExternalSchema))
            {
                _lastSyncedExternalSchema = ext;
                _workingSchema = ext?.Clone() ?? CreateDefaultStarterSchema();
                NormalizeOrders();
                _undoStack.Clear();
                _redoStack.Clear();
                EnsureSelectionValid();
                _revision.Value = _revision.Peek() + 1;
            }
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
        ActiveStyleSheet = RegisterGeneratedStyleSheet(arena, in theme, in global, cache, patchHash);
    }

    // ═══════════════════════════════════════════════════════════════════════════
    // INTERNAL HELPERS & UI HANDLERS
    // ═══════════════════════════════════════════════════════════════════════════

    private void EnsureInitialized()
    {
        if (_initialized) return;
        _initialized = true;
        _lastSyncedExternalSchema = Schema;
        _workingSchema = Schema?.Clone() ?? CreateDefaultStarterSchema();
        NormalizeOrders();
        EnsureSelectionValid();
    }

    private static ArcFormSchema CreateDefaultStarterSchema()
        => new()
        {
            Id = "starter-schema",
            Title = "Customer Onboarding Form",
            Columns = 2,
            Fields =
            [
                new ArcFormFieldSchema { Key = "customerName", Label = "Customer Name", FieldType = ArcFormSchemaFieldType.Text, Required = true, ColSpan = 1, Order = 0 },
                new ArcFormFieldSchema
                {
                    Key = "accountType",
                    Label = "Account Type",
                    FieldType = ArcFormSchemaFieldType.Enum,
                    DefaultValue = "Standard",
                    ColSpan = 1,
                    Order = 1,
                    Options = [new("Standard", "Standard"), new("Enterprise", "Enterprise")]
                },
                new ArcFormFieldSchema
                {
                    Key = "creditLimit",
                    Label = "Credit Limit",
                    FieldType = ArcFormSchemaFieldType.Money,
                    DefaultValue = "50000",
                    ColSpan = 2,
                    Order = 2,
                    Conditions =
                    [
                        new ArcFormConditionRuleSchema
                        {
                            Action = ArcFormConditionAction.Visible,
                            ValueWhenMatched = true,
                            Condition = new ArcFormConditionGroupSchema
                            {
                                Logic = ArcFormConditionLogic.And,
                                Clauses = [new ArcFormConditionClauseSchema { SourceFieldKey = "accountType", Operator = ArcFormConditionOperator.Equals, CompareValue = "Enterprise" }]
                            }
                        }
                    ]
                }
            ]
        };

    private void PushUndoSnapshot()
    {
        _redoStack.Clear();
        if (_undoStack.Count >= _maxUndoDepth)
        {
            _undoStack.RemoveAt(0);
        }
        _undoStack.Add(_workingSchema.Clone());
    }

    private void CommitWorkingSchema()
    {
        var exported = _workingSchema.Clone();
        _lastSyncedExternalSchema = exported;
        Schema = exported;
        _revision.Value = _revision.Peek() + 1;
        OnSchemaChanged?.Invoke(exported);
    }

    private void NormalizeOrders()
    {
        for (var i = 0; i < _workingSchema.Fields.Count; i++)
        {
            _workingSchema.Fields[i].Order = i;
        }
    }

    private void EnsureSelectionValid()
    {
        var cur = _selectedFieldKey.Peek();
        if (!string.IsNullOrEmpty(cur) && FindFieldIndex(cur) >= 0) return;
        _selectedFieldKey.Value = _workingSchema.Fields.Count > 0 ? _workingSchema.Fields[0].Key : null;
    }

    private int FindFieldIndex(string key)
    {
        for (var i = 0; i < _workingSchema.Fields.Count; i++)
        {
            if (string.Equals(_workingSchema.Fields[i].Key, key, StringComparison.Ordinal))
            {
                return i;
            }
        }
        return -1;
    }

    private string GenerateFieldKey(ArcFormSchemaFieldType type)
    {
        var prefix = type.ToString().ToLowerInvariant();
        string candidate;
        do
        {
            candidate = string.Format(CultureInfo.InvariantCulture, "{0}_{1}", prefix, ++_nextFieldSeq);
        }
        while (FindFieldIndex(candidate) >= 0);
        return candidate;
    }

    private string EnsureUniqueFieldKey(string desired)
    {
        if (FindFieldIndex(desired) < 0) return desired;
        string candidate;
        do
        {
            candidate = string.Format(CultureInfo.InvariantCulture, "{0}_{1}", desired, ++_nextFieldSeq);
        }
        while (FindFieldIndex(candidate) >= 0);
        return candidate;
    }

    private void HandleUndoClick() => _ = Undo();

    private void HandleRedoClick() => _ = Redo();

    private void HandleTogglePreviewClick() => TogglePreviewMode();

    private void HandleCycleColumnsClick()
    {
        var next = (GridColumns % 4) + 1;
        SetGridColumns(next);
    }

    private void HandleSpanDeltaClick(RoutedEvent evt, string key, int delta)
    {
        evt.StopPropagation();
        var idx = FindFieldIndex(key);
        if (idx < 0) return;
        _ = SetFieldColSpan(key, _workingSchema.Fields[idx].ColSpan + delta);
    }

    private void HandleDeleteFieldClick(RoutedEvent evt, string key)
    {
        evt.StopPropagation();
        _ = RemoveField(key);
    }

    private static void HandlePaletteDragStart(RoutedEvent evt, ArcFormSchemaFieldType fieldType)
    {
        if (evt.DataTransfer is not { } dt) return;
        dt.AllowedEffects = DragDropEffect.Copy;
        dt.SetData(PaletteDragFormat, fieldType.ToString());
        dt.LocalPayload = new DesignerDragToken(FromPalette: true, FieldType: fieldType, SourceIndex: -1);
        evt.StopPropagation();
    }

    private static void HandleFieldDragStart(RoutedEvent evt, int index)
    {
        if (evt.DataTransfer is not { } dt) return;
        dt.AllowedEffects = DragDropEffect.Move;
        dt.SetData(CanvasFieldDragFormat, index.ToString(CultureInfo.InvariantCulture));
        dt.LocalPayload = new DesignerDragToken(FromPalette: false, FieldType: ArcFormSchemaFieldType.Text, SourceIndex: index);
        evt.StopPropagation();
    }

    private static void HandleCanvasDragOver(RoutedEvent evt)
    {
        if (evt.DataTransfer?.LocalPayload is not DesignerDragToken { FromPalette: true }) return;
        evt.DataTransfer.DropEffect = DragDropEffect.Copy;
        evt.PreventDefault();
    }

    private void HandleCanvasDrop(RoutedEvent evt)
    {
        if (evt.DataTransfer?.LocalPayload is not DesignerDragToken { FromPalette: true } token) return;
        _ = AddFieldOfType(token.FieldType);
        evt.DataTransfer.DropEffect = DragDropEffect.Copy;
        evt.PreventDefault();
        evt.StopPropagation();
    }

    private static void HandleFieldDragOver(RoutedEvent evt, int targetIndex)
    {
        if (evt.DataTransfer?.LocalPayload is not DesignerDragToken token) return;
        if (!token.FromPalette && token.SourceIndex == targetIndex) return;
        evt.DataTransfer.DropEffect = token.FromPalette ? DragDropEffect.Copy : DragDropEffect.Move;
        evt.PreventDefault();
        evt.StopPropagation();
    }

    private void HandleFieldDrop(RoutedEvent evt, int targetIndex)
    {
        if (evt.DataTransfer?.LocalPayload is not DesignerDragToken token) return;
        if (token.FromPalette)
        {
            var added = AddFieldOfType(token.FieldType);
            var lastIdx = FindFieldIndex(added.Key);
            if (lastIdx >= 0 && lastIdx != targetIndex)
            {
                _ = MoveField(lastIdx, targetIndex);
            }
            evt.DataTransfer.DropEffect = DragDropEffect.Copy;
        }
        else if (token.SourceIndex != targetIndex)
        {
            _ = MoveField(token.SourceIndex, targetIndex);
            evt.DataTransfer.DropEffect = DragDropEffect.Move;
        }
        evt.PreventDefault();
        evt.StopPropagation();
    }

    private void UpdateSelectedLabel(string next)
    {
        var key = _selectedFieldKey.Peek();
        if (!string.IsNullOrEmpty(key)) _ = UpdateField(key, f => f.Label = next);
    }

    private void UpdateSelectedDefaultValue(string next)
    {
        var key = _selectedFieldKey.Peek();
        if (!string.IsNullOrEmpty(key)) _ = UpdateField(key, f => f.DefaultValue = next);
    }

    private void UpdateSelectedRequired(bool req)
    {
        var key = _selectedFieldKey.Peek();
        if (!string.IsNullOrEmpty(key)) _ = UpdateField(key, f => f.Required = req);
    }

    private void UpdateSelectedReadOnly(bool ro)
    {
        var key = _selectedFieldKey.Peek();
        if (!string.IsNullOrEmpty(key)) _ = UpdateField(key, f => f.ReadOnly = ro);
    }

    private void UpdateSelectedClearOnHide(bool clear)
    {
        var key = _selectedFieldKey.Peek();
        if (!string.IsNullOrEmpty(key)) _ = UpdateField(key, f => f.ClearValueWhenHidden = clear);
    }

    private void UpdateSelectedVisibleWhenExpr(string expr)
    {
        var key = _selectedFieldKey.Peek();
        if (string.IsNullOrEmpty(key)) return;

        _ = UpdateField(key, f =>
        {
            var trimmed = expr.Trim();
            if (trimmed.Length == 0)
            {
                f.Conditions = null;
                return;
            }

            var eqIdx = trimmed.IndexOf('=');
            var srcKey = eqIdx > 0 ? trimmed[..eqIdx].Trim() : trimmed;
            var cmpVal = eqIdx > 0 ? trimmed[(eqIdx + 1)..].Trim() : string.Empty;
            var op = eqIdx > 0 ? ArcFormConditionOperator.Equals : ArcFormConditionOperator.IsNotEmpty;

            f.Conditions =
            [
                new ArcFormConditionRuleSchema
                {
                    Action = ArcFormConditionAction.Visible,
                    ValueWhenMatched = true,
                    Condition = new ArcFormConditionGroupSchema
                    {
                        Logic = ArcFormConditionLogic.And,
                        Clauses = [new ArcFormConditionClauseSchema { SourceFieldKey = srcKey, Operator = op, CompareValue = cmpVal }]
                    }
                }
            ];
        });
    }
}
