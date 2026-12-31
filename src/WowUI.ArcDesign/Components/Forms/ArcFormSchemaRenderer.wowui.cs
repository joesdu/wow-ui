using System.Globalization;
using WowUI.Core;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.ArcDesign;

/// <summary>Context supplied to custom field templates in <see cref="ArcFormSchemaRenderer.CustomFieldTemplates"/>.</summary>
public readonly record struct ArcFormSchemaFieldTemplateContext(
    ArcFormFieldSchema Field,
    string CurrentValue,
    ArcFormFieldComputedState State,
    ArcStatus ValidationStatus,
    string? ErrorText,
    Action<string> SetValue);

/// <summary>
/// Metadata-driven dynamic form renderer (<c>ArcFormSchemaRenderer.wowui</c> + <c>ArcFormSchemaRenderer.wowui.cs</c>)
/// consuming an <see cref="ArcFormSchema"/> (or JSON string) to build a multi-column <see cref="WowUI.ArcDesign"/>
/// form with topological conditional field evaluation (<c>Visible</c>, <c>Enabled</c>, <c>Required</c>, <c>ReadOnly</c>),
/// cycle &amp; invalid-reference diagnostics, hidden-field validation skip, automatic stale-error cleanup, and custom templates.
/// </summary>
public partial class ArcFormSchemaRenderer
{
    internal sealed record SchemaFieldView(
        string Key,
        ArcFormFieldSchema Field,
        string FormattedLabel,
        int ClampedColSpan,
        string Value,
        string? NullableValue,
        IReadOnlyList<string> MultiValues,
        decimal DecimalValue,
        bool BoolValue,
        DateOnly? DateValue,
        ArcFormFieldComputedState State,
        bool IsDisabled,
        bool IsReadOnly,
        ArcStatus Status,
        string? ErrorText,
        IReadOnlyList<ArcSelectOption<string>> SelectOptions,
        IReadOnlyList<ArcLookupColumn>? LookupColumns,
        IReadOnlyList<ArcLookupItem>? LookupItems,
        ArcLookupPresentationMode LookupMode,
        bool LookupMultiple,
        int LookupPageSize,
        IReadOnlyDictionary<string, string>? LookupContextFilters,
        WowComponent? CustomControl);

    private readonly Dictionary<string, string> _values = new(StringComparer.Ordinal);
    private readonly Dictionary<string, ArcFormFieldComputedState> _computedStates = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string> _errors = new(StringComparer.Ordinal);
    private readonly Dictionary<string, int> _stateEvalCountByField = new(StringComparer.Ordinal);
    private readonly Dictionary<string, (string Value, ArcFormFieldComputedState State, string? Error, WowComponent Comp)> _customTemplateCache = new(StringComparer.Ordinal);

    private readonly ArcScopedState<int> _revision = new(0);
    private ArcFormSchema? _lastSyncedSchema;
    private ArcFormSchemaAnalysis _analysis = ArcFormSchemaEngine.Analyze(null);
    private bool _initialized;

    /// <summary>When <see langword="true"/>, hidden fields are still included in <see cref="GetSubmitValues"/> (default <see langword="false"/>).</summary>
    public bool IncludeHiddenInSubmit { get; set; }

    /// <summary>Optional initial values applied on top of <see cref="ArcFormFieldSchema.DefaultValue"/> when initializing or resetting.</summary>
    public IReadOnlyDictionary<string, string>? InitialValues { get; set; }

    /// <summary>Optional custom host condition evaluator layered on top of declarative JSON rules.</summary>
    public Func<string, IReadOnlyDictionary<string, string>, ArcFormFieldComputedState, ArcFormFieldComputedState>? CustomConditionEvaluator { get; set; }

    /// <summary>Optional custom zero-reflection field template factories keyed by <see cref="ArcFormFieldSchema.Key"/>.</summary>
    public Dictionary<string, Func<ArcFormSchemaFieldTemplateContext, WowComponent>>? CustomFieldTemplates { get; set; }

    /// <summary>Callback invoked whenever a field value changes (<c>fieldKey, newValue</c>).</summary>
    public Action<string, string>? OnFieldValueChanged { get; set; }

    /// <summary>Structural diagnostics detected on the current <see cref="Schema"/> (unknown references or dependency cycles).</summary>
    public IReadOnlyList<ArcFormSchemaDiagnostic> Diagnostics
    {
        get
        {
            _ = _revision.Value;
            EnsureSchemaInitialized();
            return _analysis.Diagnostics;
        }
    }

    /// <summary>True when at least one visible field currently has a validation error.</summary>
    public bool HasValidationErrors
    {
        get
        {
            _ = _revision.Value;
            return _errors.Count > 0;
        }
    }

    internal int EffectiveColumns => Math.Clamp(Schema?.Columns ?? 2, 1, 4);
    internal ArcFormLayout EffectiveLayout => Schema?.Layout ?? ArcFormLayout.Vertical;
    private string EffectiveTitle => Schema?.Title ?? string.Empty;
    private string? EffectiveDescription => Schema?.Description;
    private bool HasHeaderText => !string.IsNullOrWhiteSpace(EffectiveTitle) || !string.IsNullOrWhiteSpace(EffectiveDescription);

    internal readonly record struct IndexedDiagnostic(int Index, string Message);

    internal IndexedDiagnostic[] DiagnosticMessages
    {
        get
        {
            var diags = Diagnostics;
            if (diags.Count == 0) return [];
            var arr = new IndexedDiagnostic[diags.Count];
            for (var i = 0; i < diags.Count; i++)
            {
                arr[i] = new IndexedDiagnostic(i, $"[{diags[i].Code}] {diags[i].Message}");
            }
            return arr;
        }
    }

    internal SchemaFieldView[] VisibleFieldViews
    {
        get
        {
            _ = _revision.Value;
            EnsureSchemaInitialized();
            var ordered = _analysis.OrderedFields;
            if (ordered.Count == 0) return [];

            var maxCols = EffectiveColumns;
            var colon = Schema?.Colon ?? false;
            var list = new List<SchemaFieldView>(ordered.Count);

            for (var i = 0; i < ordered.Count; i++)
            {
                var fieldDef = ordered[i];
                var key = fieldDef.Key.Trim();
                var state = _computedStates.TryGetValue(key, out var st)
                    ? st
                    : new ArcFormFieldComputedState(fieldDef.Visible, fieldDef.Enabled, fieldDef.Required, fieldDef.ReadOnly);

                if (!state.Visible)
                {
                    continue;
                }

                var val = _values.TryGetValue(key, out var v) ? v : string.Empty;
                var err = _errors.TryGetValue(key, out var e) ? e : null;
                var status = !string.IsNullOrEmpty(err) ? ArcStatus.Danger : ArcStatus.Default;
                var isDisabled = Disabled || !state.Enabled;
                var isReadOnly = ReadOnly || state.ReadOnly;
                var colSpan = Math.Clamp(fieldDef.ColSpan <= 0 ? 1 : fieldDef.ColSpan, 1, maxCols);
                var label = colon && EffectiveLayout == ArcFormLayout.Horizontal && fieldDef.Label.Length > 0
                    ? $"{fieldDef.Label}:"
                    : fieldDef.Label;

                _ = decimal.TryParse(val, NumberStyles.Number, CultureInfo.InvariantCulture, out var decVal);
                var boolVal = string.Equals(val, "true", StringComparison.OrdinalIgnoreCase) || string.Equals(val, "1", StringComparison.Ordinal);
                DateOnly? dateVal = DateOnly.TryParse(val, CultureInfo.InvariantCulture, DateTimeStyles.AllowWhiteSpaces, out var dv) ? dv : null;

                IReadOnlyList<ArcSelectOption<string>> selectOpts = [];
                if (fieldDef.FieldType == ArcFormSchemaFieldType.Enum && fieldDef.Options is { Length: > 0 } rawOpts)
                {
                    var mapped = new ArcSelectOption<string>[rawOpts.Length];
                    for (var o = 0; o < rawOpts.Length; o++)
                    {
                        mapped[o] = new ArcSelectOption<string>(rawOpts[o].Value, rawOpts[o].Label);
                    }
                    selectOpts = mapped;
                }

                IReadOnlyList<ArcLookupColumn>? lookupCols = null;
                IReadOnlyList<ArcLookupItem>? lookupItems = null;
                Dictionary<string, string>? lookupCtx = null;
                var lookupMode = ArcLookupPresentationMode.Dropdown;
                var lookupMulti = false;
                var lookupPageSize = 8;

                if (fieldDef.FieldType == ArcFormSchemaFieldType.Lookup && fieldDef.Lookup is { } lkp)
                {
                    lookupMode = lkp.Mode;
                    lookupMulti = lkp.Multiple;
                    lookupPageSize = Math.Max(1, lkp.PageSize);

                    if (lkp.Columns is { Length: > 0 } lCols)
                    {
                        var mappedCols = new ArcLookupColumn[lCols.Length];
                        for (var lc = 0; lc < lCols.Length; lc++)
                        {
                            mappedCols[lc] = new ArcLookupColumn(lCols[lc].Key, lCols[lc].Title, lCols[lc].WidthPx);
                        }
                        lookupCols = mappedCols;
                    }

                    if (lkp.Items is { Length: > 0 } lItems)
                    {
                        var mappedItems = new ArcLookupItem[lItems.Length];
                        for (var li = 0; li < lItems.Length; li++)
                        {
                            var src = lItems[li];
                            mappedItems[li] = new ArcLookupItem(src.Key, src.Code, src.Name, src.ShortCode, src.Description, src.Fields);
                        }
                        lookupItems = mappedItems;
                    }

                    if (lkp.ContextFieldMappings is { Count: > 0 } mappings)
                    {
                        lookupCtx = new Dictionary<string, string>(mappings.Count, StringComparer.Ordinal);
                        foreach (var map in mappings)
                        {
                            var parentVal = _values.TryGetValue(map.Key, out var pv) ? pv : string.Empty;
                            lookupCtx[map.Value] = parentVal;
                        }
                    }
                }

                IReadOnlyList<string> multiVals = lookupMulti && !string.IsNullOrEmpty(val)
                    ? val.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
                    : [];

                WowComponent? customComp = null;
                if (CustomFieldTemplates is not null && CustomFieldTemplates.TryGetValue(key, out var factory))
                {
                    if (_customTemplateCache.TryGetValue(key, out var cached)
                        && string.Equals(cached.Value, val, StringComparison.Ordinal)
                        && cached.State == state
                        && string.Equals(cached.Error, err, StringComparison.Ordinal))
                    {
                        customComp = cached.Comp;
                    }
                    else
                    {
                        var capturedKey = key;
                        customComp = factory(new ArcFormSchemaFieldTemplateContext(
                            fieldDef,
                            val,
                            state,
                            status,
                            err,
                            next => SetFieldValue(capturedKey, next)));
                        _customTemplateCache[key] = (val, state, err, customComp);
                    }
                }

                list.Add(new SchemaFieldView(
                    Key: key,
                    Field: fieldDef,
                    FormattedLabel: label,
                    ClampedColSpan: colSpan,
                    Value: val,
                    NullableValue: val.Length == 0 ? null : val,
                    MultiValues: multiVals,
                    DecimalValue: decVal,
                    BoolValue: boolVal,
                    DateValue: dateVal,
                    State: state,
                    IsDisabled: isDisabled,
                    IsReadOnly: isReadOnly,
                    Status: status,
                    ErrorText: err,
                    SelectOptions: selectOpts,
                    LookupColumns: lookupCols,
                    LookupItems: lookupItems,
                    LookupMode: lookupMode,
                    LookupMultiple: lookupMulti,
                    LookupPageSize: lookupPageSize,
                    LookupContextFilters: lookupCtx,
                    CustomControl: customComp));
            }

            return list.ToArray();
        }
    }

    /// <summary>Loads a schema directly from JSON and resets field defaults.</summary>
    public bool LoadSchemaJson(string json, out string? errorMessage)
    {
        if (!ArcFormSchema.TryFromJson(json, out var parsed, out errorMessage) || parsed is null)
        {
            return false;
        }
        ReloadSchema(parsed);
        return true;
    }

    /// <summary>Rebuilds the runtime model from <paramref name="schema"/> (or current <see cref="Schema"/>).</summary>
    public void ReloadSchema(ArcFormSchema? schema = null)
    {
        if (schema is not null)
        {
            Schema = schema;
        }
        _lastSyncedSchema = Schema;
        _initialized = true;
        InitializeFromSchema(Schema);
        _revision.Value = _revision.Peek() + 1;
    }

    /// <summary>Returns the current string value stored for <paramref name="fieldKey"/>.</summary>
    public string GetFieldValue(string fieldKey)
    {
        EnsureSchemaInitialized();
        return !string.IsNullOrEmpty(fieldKey) && _values.TryGetValue(fieldKey, out var val) ? val : string.Empty;
    }

    /// <summary>Returns the effective computed state (<c>Visible</c>, <c>Enabled</c>, <c>Required</c>, <c>ReadOnly</c>) for <paramref name="fieldKey"/>.</summary>
    public ArcFormFieldComputedState GetComputedState(string fieldKey)
    {
        EnsureSchemaInitialized();
        return !string.IsNullOrEmpty(fieldKey) && _computedStates.TryGetValue(fieldKey, out var state)
            ? state
            : new ArcFormFieldComputedState(false, false, false, true);
    }

    /// <summary>Returns the active validation error message on <paramref name="fieldKey"/>, or <see langword="null"/> when clean.</summary>
    public string? GetFieldError(string fieldKey)
    {
        EnsureSchemaInitialized();
        return !string.IsNullOrEmpty(fieldKey) && _errors.TryGetValue(fieldKey, out var err) ? err : null;
    }

    /// <summary>Returns how many times <paramref name="fieldKey"/>'s conditional state has been evaluated (for incremental evaluation verification).</summary>
    public int GetFieldStateEvaluationCount(string fieldKey)
        => !string.IsNullOrEmpty(fieldKey) && _stateEvalCountByField.TryGetValue(fieldKey, out var c) ? c : 0;

    /// <summary>
    /// Updates <paramref name="fieldKey"/> to <paramref name="value"/>, re-evaluating ONLY reachable dependent fields
    /// in topological order and clearing stale validation errors on fields whose conditions relaxed.
    /// </summary>
    public void SetFieldValue(string fieldKey, string? value, bool validateTouched = true)
    {
        if (string.IsNullOrEmpty(fieldKey)) return;
        EnsureSchemaInitialized();
        if (!_analysis.FieldByKey.TryGetValue(fieldKey, out var field)) return;

        var next = value ?? string.Empty;
        if (_values.TryGetValue(fieldKey, out var cur) && string.Equals(cur, next, StringComparison.Ordinal))
        {
            return;
        }

        _values[fieldKey] = next;

        if (validateTouched && _computedStates.TryGetValue(fieldKey, out var selfState))
        {
            var res = ArcFormSchemaEngine.ValidateFieldValue(field, in selfState, next);
            if (!res.IsValid) _errors[fieldKey] = res.Message ?? "Invalid value.";
            else _errors.Remove(fieldKey);
        }

        ReevaluateReachableDependents(fieldKey);
        _revision.Value = _revision.Peek() + 1;
        OnFieldValueChanged?.Invoke(fieldKey, next);
    }

    /// <summary>Bulk-loads field values while re-evaluating all conditional states in one topological pass.</summary>
    public void SetValues(IReadOnlyDictionary<string, string> values)
    {
        ArgumentNullException.ThrowIfNull(values);
        EnsureSchemaInitialized();
        foreach (var kv in values)
        {
            if (_analysis.FieldByKey.ContainsKey(kv.Key))
            {
                _values[kv.Key] = kv.Value ?? string.Empty;
            }
        }
        _errors.Clear();
        EvaluateAllConditionsFullPass();
        _revision.Value = _revision.Peek() + 1;
    }

    /// <summary>Validates all currently visible fields (skipping hidden fields) and returns <see langword="true"/> when valid.</summary>
    public bool Validate()
    {
        EnsureSchemaInitialized();
        _errors.Clear();

        var ordered = _analysis.OrderedFields;
        for (var i = 0; i < ordered.Count; i++)
        {
            var f = ordered[i];
            var key = f.Key.Trim();
            var state = _computedStates.TryGetValue(key, out var st)
                ? st
                : new ArcFormFieldComputedState(f.Visible, f.Enabled, f.Required, f.ReadOnly);

            if (!state.Visible)
            {
                // Hidden fields strictly skip validation and never produce errors.
                continue;
            }

            var val = _values.TryGetValue(key, out var v) ? v : string.Empty;
            var res = ArcFormSchemaEngine.ValidateFieldValue(f, in state, val);
            if (!res.IsValid || res.Status == ArcStatus.Danger)
            {
                _errors[key] = res.Message ?? $"{f.Label} is invalid.";
            }
        }

        _revision.Value = _revision.Peek() + 1;
        return _errors.Count == 0;
    }

    /// <summary>Returns a snapshot of active errors keyed by field key.</summary>
    public Dictionary<string, string> GetErrors()
        => new(_errors, StringComparer.Ordinal);

    /// <summary>Returns a dictionary of field values ready for submission (excluding hidden fields unless <see cref="IncludeHiddenInSubmit"/> is <see langword="true"/>).</summary>
    public Dictionary<string, string> GetSubmitValues()
    {
        EnsureSchemaInitialized();
        var result = new Dictionary<string, string>(_values.Count, StringComparer.Ordinal);
        var ordered = _analysis.OrderedFields;
        for (var i = 0; i < ordered.Count; i++)
        {
            var key = ordered[i].Key.Trim();
            var visible = !_computedStates.TryGetValue(key, out var st) || st.Visible;
            if (!visible && !IncludeHiddenInSubmit)
            {
                continue;
            }
            result[key] = _values.TryGetValue(key, out var v) ? v : string.Empty;
        }
        return result;
    }

    /// <summary>Validates visible fields and invokes <see cref="OnSubmitValues"/> or <see cref="OnValidationFailed"/>.</summary>
    public bool Submit()
    {
        if (Disabled || ReadOnly) return false;
        if (Validate())
        {
            OnSubmitValues?.Invoke(GetSubmitValues());
            return true;
        }

        OnValidationFailed?.Invoke(GetErrors());
        return false;
    }

    /// <summary>Resets all fields back to <see cref="InitialValues"/> / <see cref="ArcFormFieldSchema.DefaultValue"/> and clears all errors.</summary>
    public void Reset()
    {
        EnsureSchemaInitialized();
        InitializeFromSchema(Schema);
        _revision.Value = _revision.Peek() + 1;
    }

    partial void OnBuilding(ref ComponentMountContext ctx, ref DisposableBag disposables)
    {
        AttachArena(ctx.Arena);
        EnsureSchemaInitialized();
        _revision.Attach(ref disposables);
    }

    partial void OnBuilt(ref ComponentMountContext ctx, NodeId rootNode, ref DisposableBag disposables)
    {
        var arena = ctx.Arena;
        var scheduler = ReactiveScheduler.Current;

        disposables.Add(new ReactiveEffect(() =>
        {
            var next = Schema;
            if (!ReferenceEquals(next, _lastSyncedSchema))
            {
                _lastSyncedSchema = next;
                _initialized = true;
                InitializeFromSchema(next);
                _revision.Value = _revision.Peek() + 1;
            }
        }, scheduler));

        disposables.Add(new ActionDisposable(() => _customTemplateCache.Clear()));
        BindConfigThemeIfPresent(arena, rootNode, ref disposables);
    }

    protected override void RegisterOwnStyleSheet(
        NodeArena arena,
        in ResolvedTheme theme,
        StyleSheetCache cache,
        ArcConfigProvider? config)
    {
        var global = ResolveArcToken(in theme, config, out var patchHash);
        var token = ArcFormToken.FromGlobal(in global);
        ActiveStyleSheet = RegisterGeneratedStyleSheet(arena, in theme, in token, cache, patchHash);
    }

    private void EnsureSchemaInitialized()
    {
        if (!_initialized || !ReferenceEquals(Schema, _lastSyncedSchema))
        {
            _lastSyncedSchema = Schema;
            _initialized = true;
            InitializeFromSchema(Schema);
        }
    }

    private void InitializeFromSchema(ArcFormSchema? schema)
    {
        _values.Clear();
        _computedStates.Clear();
        _errors.Clear();
        _stateEvalCountByField.Clear();
        _customTemplateCache.Clear();

        _analysis = ArcFormSchemaEngine.Analyze(schema);
        var ordered = _analysis.OrderedFields;
        var initOverrides = InitialValues;

        for (var i = 0; i < ordered.Count; i++)
        {
            var f = ordered[i];
            var key = f.Key.Trim();
            var seed = initOverrides is not null && initOverrides.TryGetValue(key, out var ov)
                ? (ov ?? string.Empty)
                : (f.DefaultValue ?? string.Empty);
            _values[key] = seed;
        }

        EvaluateAllConditionsFullPass();
    }

    private void EvaluateAllConditionsFullPass()
    {
        var evalOrder = _analysis.EvaluationOrder;
        var knownKeys = _analysis.FieldByKey.Keys.ToHashSet(StringComparer.Ordinal);

        for (var i = 0; i < evalOrder.Count; i++)
        {
            var key = evalOrder[i];
            if (!_analysis.FieldByKey.TryGetValue(key, out var field)) continue;

            var nextState = ArcFormSchemaEngine.EvaluateFieldState(field, _values, _computedStates, knownKeys, CustomConditionEvaluator);
            _computedStates[key] = nextState;
            _stateEvalCountByField[key] = _stateEvalCountByField.TryGetValue(key, out var cnt) ? cnt + 1 : 1;

            if (!nextState.Visible)
            {
                _errors.Remove(key);
                if (field.ClearValueWhenHidden)
                {
                    _values[key] = string.Empty;
                }
            }
        }
    }

    private void ReevaluateReachableDependents(string changedSourceKey)
    {
        if (!_analysis.DependentsBySource.TryGetValue(changedSourceKey, out var directDeps) || directDeps.Count == 0)
        {
            return;
        }

        // Collect transitive reachable set, then visit strictly in precomputed topological EvaluationOrder!
        var reachable = new HashSet<string>(StringComparer.Ordinal);
        var bfs = new Queue<string>();
        for (var i = 0; i < directDeps.Count; i++)
        {
            if (reachable.Add(directDeps[i]))
            {
                bfs.Enqueue(directDeps[i]);
            }
        }

        while (bfs.Count > 0)
        {
            var cur = bfs.Dequeue();
            if (_analysis.DependentsBySource.TryGetValue(cur, out var nextDeps))
            {
                for (var i = 0; i < nextDeps.Count; i++)
                {
                    if (reachable.Add(nextDeps[i]))
                    {
                        bfs.Enqueue(nextDeps[i]);
                    }
                }
            }
        }

        var evalOrder = _analysis.EvaluationOrder;
        var knownKeys = _analysis.FieldByKey.Keys.ToHashSet(StringComparer.Ordinal);

        for (var i = 0; i < evalOrder.Count; i++)
        {
            var key = evalOrder[i];
            if (!reachable.Contains(key) || !_analysis.FieldByKey.TryGetValue(key, out var field))
            {
                continue;
            }

            var prevState = _computedStates.TryGetValue(key, out var ps)
                ? ps
                : new ArcFormFieldComputedState(field.Visible, field.Enabled, field.Required, field.ReadOnly);

            var nextState = ArcFormSchemaEngine.EvaluateFieldState(field, _values, _computedStates, knownKeys, CustomConditionEvaluator);
            _computedStates[key] = nextState;
            _stateEvalCountByField[key] = _stateEvalCountByField.TryGetValue(key, out var cnt) ? cnt + 1 : 1;

            // Clean up stale errors & optionally clear hidden value whenever visibility, enablement, or requiredness relaxes!
            if (!nextState.Visible)
            {
                _errors.Remove(key);
                if (field.ClearValueWhenHidden && _values.TryGetValue(key, out var hv) && hv.Length > 0)
                {
                    _values[key] = string.Empty;
                }
            }
            else if (!nextState.Enabled || (prevState.Required && !nextState.Required))
            {
                _errors.Remove(key);
            }
        }
    }

    private void HandleFieldInput(string key, string value)
    {
        if (Disabled || ReadOnly) return;
        if (_computedStates.TryGetValue(key, out var st) && (!st.Enabled || st.ReadOnly)) return;
        SetFieldValue(key, value);
    }

    private void HandleMultiFieldInput(string key, IReadOnlyList<string> values)
        => HandleFieldInput(key, values.Count == 0 ? string.Empty : string.Join(',', values));

    private void HandleDecimalFieldInput(string key, decimal value, bool isWhole, int? precision)
    {
        string formatted;
        if (isWhole)
        {
            formatted = ((long)Math.Truncate(value)).ToString(CultureInfo.InvariantCulture);
        }
        else if (precision is { } p && p >= 0)
        {
            formatted = Math.Round(value, p, MidpointRounding.AwayFromZero).ToString($"F{p}", CultureInfo.InvariantCulture);
        }
        else
        {
            formatted = value.ToString(CultureInfo.InvariantCulture);
        }
        HandleFieldInput(key, formatted);
    }

    private void HandleBoolFieldInput(string key, bool value)
        => HandleFieldInput(key, value ? "true" : "false");

    private void HandleDateFieldInput(string key, DateOnly? value)
        => HandleFieldInput(key, value.HasValue ? value.Value.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) : string.Empty);

    private void HandleSubmitClick() => _ = Submit();

    private void HandleResetClick() => Reset();
}
