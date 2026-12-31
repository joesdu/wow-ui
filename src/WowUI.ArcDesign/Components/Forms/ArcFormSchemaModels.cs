using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace WowUI.ArcDesign;

/// <summary>Supported field widget kinds in <see cref="ArcFormSchema"/>.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<ArcFormSchemaFieldType>))]
public enum ArcFormSchemaFieldType : byte
{
    Text = 0,
    Multiline = 1,
    WholeNumber = 2,
    Number = 3,
    Money = 4,
    Boolean = 5,
    Enum = 6,
    Date = 7,
    Lookup = 8
}

/// <summary>Target field state controlled by an <see cref="ArcFormConditionRuleSchema"/>.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<ArcFormConditionAction>))]
public enum ArcFormConditionAction : byte
{
    Visible = 0,
    Enabled = 1,
    Required = 2,
    ReadOnly = 3
}

/// <summary>Boolean combinator for <see cref="ArcFormConditionGroupSchema"/>.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<ArcFormConditionLogic>))]
public enum ArcFormConditionLogic : byte
{
    And = 0,
    Or = 1
}

/// <summary>Comparison operator for <see cref="ArcFormConditionClauseSchema"/>.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<ArcFormConditionOperator>))]
public enum ArcFormConditionOperator : byte
{
    Equals = 0,
    NotEquals = 1,
    GreaterThan = 2,
    GreaterOrEqual = 3,
    LessThan = 4,
    LessOrEqual = 5,
    Contains = 6,
    In = 7,
    IsEmpty = 8,
    IsNotEmpty = 9
}

/// <summary>Built-in declarative validation rule kinds inside <see cref="ArcFormValidationRuleSchema"/>.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<ArcFormValidationRuleKind>))]
public enum ArcFormValidationRuleKind : byte
{
    Required = 0,
    MinLength = 1,
    MaxLength = 2,
    NumberRange = 3,
    Regex = 4,
    Email = 5
}

/// <summary>Serializable option item for <see cref="ArcFormSchemaFieldType.Enum"/> fields.</summary>
public sealed record ArcFormOptionSchema(string Value, string Label);

/// <summary>Serializable column definition for <see cref="ArcFormSchemaFieldType.Lookup"/> fields.</summary>
public sealed record ArcFormLookupColumnSchema(string Key, string Title, float WidthPx = 120f);

/// <summary>Serializable static record for <see cref="ArcFormSchemaFieldType.Lookup"/> fields.</summary>
public sealed record ArcFormLookupItemSchema(
    string Key,
    string Code,
    string Name,
    string? ShortCode = null,
    string? Description = null,
    Dictionary<string, string>? Fields = null);

/// <summary>Serializable configuration for a Lookup field inside <see cref="ArcFormFieldSchema"/>.</summary>
public sealed class ArcFormLookupConfigSchema
{
    public ArcLookupPresentationMode Mode { get; set; } = ArcLookupPresentationMode.Dropdown;
    public bool Multiple { get; set; }
    public int PageSize { get; set; } = 8;
    public ArcFormLookupColumnSchema[]? Columns { get; set; }
    public ArcFormLookupItemSchema[]? Items { get; set; }

    /// <summary>Maps form field keys (<c>parentFieldKey -&gt; lookupContextKey</c>) for automatic cascading Lookup filtering.</summary>
    public Dictionary<string, string>? ContextFieldMappings { get; set; }
}

/// <summary>Serializable declarative validation rule attached to an <see cref="ArcFormFieldSchema"/>.</summary>
public sealed class ArcFormValidationRuleSchema
{
    public ArcFormValidationRuleKind Kind { get; set; }
    public int? MinLength { get; set; }
    public int? MaxLength { get; set; }
    public decimal? MinValue { get; set; }
    public decimal? MaxValue { get; set; }
    public string? Pattern { get; set; }
    public string? Message { get; set; }
}

/// <summary>Atomic comparison clause referencing another field's current value.</summary>
public sealed class ArcFormConditionClauseSchema
{
    public string SourceFieldKey { get; set; } = string.Empty;
    public ArcFormConditionOperator Operator { get; set; } = ArcFormConditionOperator.Equals;
    public string? CompareValue { get; set; }
    public string[]? CompareValues { get; set; }
}

/// <summary>Recursive AND / OR condition group combining clauses and nested sub-groups.</summary>
public sealed class ArcFormConditionGroupSchema
{
    public ArcFormConditionLogic Logic { get; set; } = ArcFormConditionLogic.And;
    public ArcFormConditionClauseSchema[]? Clauses { get; set; }
    public ArcFormConditionGroupSchema[]? Groups { get; set; }
}

/// <summary>
/// Conditional field rule computing <see cref="ArcFormConditionAction.Visible"/>,
/// <see cref="ArcFormConditionAction.Enabled"/>, <see cref="ArcFormConditionAction.Required"/>,
/// or <see cref="ArcFormConditionAction.ReadOnly"/> from an AND/OR condition tree.
/// </summary>
public sealed class ArcFormConditionRuleSchema
{
    public ArcFormConditionAction Action { get; set; } = ArcFormConditionAction.Visible;

    /// <summary>Boolean state applied when <see cref="Condition"/> evaluates to <see langword="true"/> (its inverse applies when <see langword="false"/>).</summary>
    public bool ValueWhenMatched { get; set; } = true;

    public ArcFormConditionGroupSchema Condition { get; set; } = new();
}

/// <summary>Serializable metadata describing a single field inside an <see cref="ArcFormSchema"/>.</summary>
public sealed class ArcFormFieldSchema
{
    public string Key { get; set; } = string.Empty;
    public string Label { get; set; } = string.Empty;
    public ArcFormSchemaFieldType FieldType { get; set; } = ArcFormSchemaFieldType.Text;
    public string? Placeholder { get; set; }
    public string? HelpText { get; set; }
    public string? DefaultValue { get; set; }
    public int ColSpan { get; set; } = 1;
    public int Order { get; set; }
    public bool Visible { get; set; } = true;
    public bool Enabled { get; set; } = true;
    public bool Required { get; set; }
    public bool ReadOnly { get; set; }

    /// <summary>When <see langword="true"/>, hiding this field via a condition rule also resets its stored value to empty.</summary>
    public bool ClearValueWhenHidden { get; set; }

    public string CurrencyCode { get; set; } = "USD";
    public string CurrencySymbol { get; set; } = "$";
    public int? Precision { get; set; }
    public decimal Step { get; set; } = 1m;
    public int Rows { get; set; } = 3;

    public ArcFormOptionSchema[]? Options { get; set; }
    public ArcFormLookupConfigSchema? Lookup { get; set; }
    public ArcFormValidationRuleSchema[]? ValidationRules { get; set; }
    public ArcFormConditionRuleSchema[]? Conditions { get; set; }

    /// <summary>Creates a deep clone of this field schema for immutable Undo/Redo snapshots inside <see cref="ArcFormDesigner"/>.</summary>
    public ArcFormFieldSchema Clone()
    {
        var json = JsonSerializer.Serialize(this, ArcFormSchemaJsonContext.Default.ArcFormFieldSchema);
        return JsonSerializer.Deserialize(json, ArcFormSchemaJsonContext.Default.ArcFormFieldSchema) ?? new ArcFormFieldSchema();
    }
}

/// <summary>
/// Root Native-AOT-friendly serializable form schema driving <see cref="ArcFormSchemaRenderer"/> and edited by <see cref="ArcFormDesigner"/>.
/// </summary>
public sealed class ArcFormSchema
{
    public string Id { get; set; } = "form-default";
    public string Title { get; set; } = string.Empty;
    public string? Description { get; set; }
    public int Columns { get; set; } = 2;
    public ArcFormLayout Layout { get; set; } = ArcFormLayout.Vertical;
    public float LabelWidth { get; set; } = 120f;
    public bool Colon { get; set; }
    public List<ArcFormFieldSchema> Fields { get; set; } = [];

    /// <summary>Serializes this schema to UTF-16 JSON using source-generated metadata (zero reflection).</summary>
    public string ToJson(bool indented = true)
        => JsonSerializer.Serialize(
            this,
            indented ? ArcFormSchemaJsonContextIndented.Default.ArcFormSchema : ArcFormSchemaJsonContext.Default.ArcFormSchema);

    /// <summary>Deserializes an <see cref="ArcFormSchema"/> from JSON using source-generated metadata (zero reflection).</summary>
    public static ArcFormSchema FromJson(string json)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(json);
        return JsonSerializer.Deserialize(json, ArcFormSchemaJsonContext.Default.ArcFormSchema)
            ?? throw new JsonException("Deserialized ArcFormSchema was null.");
    }

    /// <summary>Attempts to deserialize an <see cref="ArcFormSchema"/> without throwing on malformed JSON.</summary>
    public static bool TryFromJson(string? json, out ArcFormSchema? schema, out string? errorMessage)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            schema = null;
            errorMessage = "JSON input is empty.";
            return false;
        }

        try
        {
            schema = JsonSerializer.Deserialize(json, ArcFormSchemaJsonContext.Default.ArcFormSchema);
            if (schema is null)
            {
                errorMessage = "JSON produced a null schema.";
                return false;
            }
            errorMessage = null;
            return true;
        }
        catch (Exception ex)
        {
            schema = null;
            errorMessage = ex.Message;
            return false;
        }
    }

    /// <summary>Creates a deep clone of this schema for designer Undo/Redo snapshots.</summary>
    public ArcFormSchema Clone()
    {
        var json = ToJson(indented: false);
        return FromJson(json);
    }
}

[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    PropertyNameCaseInsensitive = true,
    UseStringEnumConverter = true,
    WriteIndented = false,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull)]
[JsonSerializable(typeof(ArcFormSchema))]
[JsonSerializable(typeof(ArcFormFieldSchema))]
[JsonSerializable(typeof(List<ArcFormFieldSchema>))]
[JsonSerializable(typeof(ArcFormOptionSchema[]))]
[JsonSerializable(typeof(ArcFormLookupConfigSchema))]
[JsonSerializable(typeof(ArcFormLookupColumnSchema[]))]
[JsonSerializable(typeof(ArcFormLookupItemSchema[]))]
[JsonSerializable(typeof(ArcFormValidationRuleSchema[]))]
[JsonSerializable(typeof(ArcFormConditionRuleSchema[]))]
[JsonSerializable(typeof(ArcFormConditionGroupSchema))]
[JsonSerializable(typeof(ArcFormConditionGroupSchema[]))]
[JsonSerializable(typeof(ArcFormConditionClauseSchema[]))]
[JsonSerializable(typeof(Dictionary<string, string>))]
[JsonSerializable(typeof(string[]))]
public partial class ArcFormSchemaJsonContext : JsonSerializerContext;

[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    PropertyNameCaseInsensitive = true,
    UseStringEnumConverter = true,
    WriteIndented = true,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull)]
[JsonSerializable(typeof(ArcFormSchema))]
public partial class ArcFormSchemaJsonContextIndented : JsonSerializerContext;

/// <summary>Effective computed state for a schema field after evaluating all conditional rules and host predicates.</summary>
public readonly record struct ArcFormFieldComputedState(
    bool Visible,
    bool Enabled,
    bool Required,
    bool ReadOnly);

/// <summary>Structured diagnostic emitted when analyzing an <see cref="ArcFormSchema"/> for invalid references or dependency cycles.</summary>
public readonly record struct ArcFormSchemaDiagnostic(
    string Code,
    string FieldKey,
    string? ReferencedFieldKey,
    string Message,
    bool IsError = true);

/// <summary>
/// Precomputed dependency graph, topological evaluation order, and schema diagnostics produced by <see cref="ArcFormSchemaEngine.Analyze"/>.
/// </summary>
public sealed class ArcFormSchemaAnalysis
{
    internal ArcFormSchemaAnalysis(
        IReadOnlyList<ArcFormFieldSchema> orderedFields,
        IReadOnlyList<string> evaluationOrder,
        Dictionary<string, ArcFormFieldSchema> fieldByKey,
        Dictionary<string, List<string>> dependentsBySource,
        HashSet<string> cyclicFields,
        IReadOnlyList<ArcFormSchemaDiagnostic> diagnostics)
    {
        OrderedFields = orderedFields;
        EvaluationOrder = evaluationOrder;
        FieldByKey = fieldByKey;
        DependentsBySource = dependentsBySource;
        CyclicFields = cyclicFields;
        Diagnostics = diagnostics;
    }

    /// <summary>Fields sorted by visual <see cref="ArcFormFieldSchema.Order"/> then declaration index.</summary>
    public IReadOnlyList<ArcFormFieldSchema> OrderedFields { get; }

    /// <summary>Cycle-safe topological order in which conditional states should be evaluated.</summary>
    public IReadOnlyList<string> EvaluationOrder { get; }

    /// <summary>Diagnostics reporting duplicate keys (<c>ARCFS001</c>), unknown field references (<c>ARCFS002</c>), or dependency cycles (<c>ARCFS003</c>).</summary>
    public IReadOnlyList<ArcFormSchemaDiagnostic> Diagnostics { get; }

    /// <summary>True when no structural error diagnostics exist.</summary>
    public bool IsValid
    {
        get
        {
            for (var i = 0; i < Diagnostics.Count; i++)
            {
                if (Diagnostics[i].IsError) return false;
            }
            return true;
        }
    }

    internal Dictionary<string, ArcFormFieldSchema> FieldByKey { get; }
    internal Dictionary<string, List<string>> DependentsBySource { get; }
    internal HashSet<string> CyclicFields { get; }
}

/// <summary>
/// Zero-reflection dependency graph analyzer, cycle detector, condition evaluator, and validation engine for <see cref="ArcFormSchema"/>.
/// </summary>
public static class ArcFormSchemaEngine
{
    private static readonly TimeSpan RegexTimeout = TimeSpan.FromMilliseconds(250);

    /// <summary>
    /// Analyzes <paramref name="schema"/> for duplicate keys, missing references, and dependency cycles,
    /// returning a safe topological evaluation order that never deadlocks or crashes.
    /// </summary>
    public static ArcFormSchemaAnalysis Analyze(ArcFormSchema? schema)
    {
        if (schema is null || schema.Fields.Count == 0)
        {
            return new ArcFormSchemaAnalysis([], [], new(StringComparer.Ordinal), new(StringComparer.Ordinal), [with(StringComparer.Ordinal)], []);
        }

        var diagnostics = new List<ArcFormSchemaDiagnostic>();
        var fieldByKey = new Dictionary<string, ArcFormFieldSchema>(schema.Fields.Count, StringComparer.Ordinal);
        var indexed = new List<(ArcFormFieldSchema Field, int DeclIndex)>(schema.Fields.Count);

        for (var i = 0; i < schema.Fields.Count; i++)
        {
            var f = schema.Fields[i];
            var key = f.Key?.Trim() ?? string.Empty;
            if (key.Length == 0)
            {
                diagnostics.Add(new ArcFormSchemaDiagnostic("ARCFS001", $"<index:{i}>", null, $"Field at index {i} has an empty key."));
                continue;
            }
            if (!fieldByKey.TryAdd(key, f))
            {
                diagnostics.Add(new ArcFormSchemaDiagnostic("ARCFS001", key, null, $"Duplicate field key '{key}'."));
                continue;
            }
            indexed.Add((f, i));
        }

        indexed.Sort(static (a, b) =>
        {
            var c = a.Field.Order.CompareTo(b.Field.Order);
            return c != 0 ? c : a.DeclIndex.CompareTo(b.DeclIndex);
        });

        var orderedFields = new ArcFormFieldSchema[indexed.Count];
        for (var i = 0; i < indexed.Count; i++)
        {
            orderedFields[i] = indexed[i].Field;
        }

        // Build dependency edges: sourceField -> dependentField
        var dependenciesOf = new Dictionary<string, HashSet<string>>(orderedFields.Length, StringComparer.Ordinal);
        var dependentsBySource = new Dictionary<string, List<string>>(orderedFields.Length, StringComparer.Ordinal);

        for (var i = 0; i < orderedFields.Length; i++)
        {
            var f = orderedFields[i];
            var key = f.Key.Trim();
            dependenciesOf[key] = [with(StringComparer.Ordinal)];
            dependentsBySource[key] = [];
        }

        for (var i = 0; i < orderedFields.Length; i++)
        {
            var f = orderedFields[i];
            var targetKey = f.Key.Trim();
            var rawRefs = new HashSet<string>(StringComparer.Ordinal);

            if (f.Conditions is { Length: > 0 } conds)
            {
                for (var c = 0; c < conds.Length; c++)
                {
                    CollectGroupSources(conds[c].Condition, rawRefs);
                }
            }

            if (f.Lookup?.ContextFieldMappings is { Count: > 0 } ctxMap)
            {
                foreach (var srcFieldKey in ctxMap.Keys)
                {
                    if (!string.IsNullOrWhiteSpace(srcFieldKey))
                    {
                        rawRefs.Add(srcFieldKey.Trim());
                    }
                }
            }

            foreach (var src in rawRefs)
            {
                if (string.Equals(src, targetKey, StringComparison.Ordinal))
                {
                    diagnostics.Add(new ArcFormSchemaDiagnostic(
                        "ARCFS003",
                        targetKey,
                        src,
                        $"Field '{targetKey}' depends on itself (self-cycle)."));
                    continue;
                }

                if (!fieldByKey.ContainsKey(src))
                {
                    diagnostics.Add(new ArcFormSchemaDiagnostic(
                        "ARCFS002",
                        targetKey,
                        src,
                        $"Field '{targetKey}' references unknown field '{src}'."));
                    continue;
                }

                if (dependenciesOf[targetKey].Add(src))
                {
                    dependentsBySource[src].Add(targetKey);
                }
            }
        }

        // Kahn's topological sort + cycle extraction
        var inDegree = new Dictionary<string, int>(orderedFields.Length, StringComparer.Ordinal);
        var queue = new Queue<string>(orderedFields.Length);

        for (var i = 0; i < orderedFields.Length; i++)
        {
            var key = orderedFields[i].Key.Trim();
            var deg = dependenciesOf[key].Count;
            inDegree[key] = deg;
            if (deg == 0)
            {
                queue.Enqueue(key);
            }
        }

        var evalOrder = new List<string>(orderedFields.Length);
        while (queue.Count > 0)
        {
            var cur = queue.Dequeue();
            evalOrder.Add(cur);
            var deps = dependentsBySource[cur];
            for (var i = 0; i < deps.Count; i++)
            {
                var dep = deps[i];
                var nextDeg = inDegree[dep] - 1;
                inDegree[dep] = nextDeg;
                if (nextDeg == 0)
                {
                    queue.Enqueue(dep);
                }
            }
        }

        var cyclicFields = new HashSet<string>(StringComparer.Ordinal);
        if (evalOrder.Count < orderedFields.Length)
        {
            for (var i = 0; i < orderedFields.Length; i++)
            {
                var key = orderedFields[i].Key.Trim();
                if (inDegree[key] > 0)
                {
                    cyclicFields.Add(key);
                    evalOrder.Add(key); // Append once in declaration order so single-pass evaluation stays finite!
                }
            }

            foreach (var cyc in cyclicFields)
            {
                diagnostics.Add(new ArcFormSchemaDiagnostic(
                    "ARCFS003",
                    cyc,
                    null,
                    $"Field '{cyc}' participates in a circular condition dependency; cyclic edges are evaluated once without recursion."));
            }
        }

        return new ArcFormSchemaAnalysis(orderedFields, evalOrder, fieldByKey, dependentsBySource, cyclicFields, diagnostics);
    }

    /// <summary>Computes the effective <see cref="ArcFormFieldComputedState"/> for <paramref name="field"/> given current field values and states.</summary>
    public static ArcFormFieldComputedState EvaluateFieldState(
        ArcFormFieldSchema field,
        IReadOnlyDictionary<string, string> values,
        IReadOnlyDictionary<string, ArcFormFieldComputedState> states,
        IReadOnlySet<string> knownKeys,
        Func<string, IReadOnlyDictionary<string, string>, ArcFormFieldComputedState, ArcFormFieldComputedState>? hostPredicate = null)
    {
        var visible = field.Visible;
        var enabled = field.Enabled;
        var required = field.Required;
        var readOnly = field.ReadOnly;

        if (field.ValidationRules is { Length: > 0 } vRules)
        {
            for (var i = 0; i < vRules.Length; i++)
            {
                if (vRules[i].Kind == ArcFormValidationRuleKind.Required)
                {
                    required = true;
                    break;
                }
            }
        }

        if (field.Conditions is { Length: > 0 } conds)
        {
            for (var i = 0; i < conds.Length; i++)
            {
                var rule = conds[i];
                var matched = EvaluateGroup(rule.Condition, field.Key, values, states, knownKeys);
                var outcome = matched ? rule.ValueWhenMatched : !rule.ValueWhenMatched;

                switch (rule.Action)
                {
                    case ArcFormConditionAction.Visible: visible = outcome; break;
                    case ArcFormConditionAction.Enabled: enabled = outcome; break;
                    case ArcFormConditionAction.Required: required = outcome; break;
                    case ArcFormConditionAction.ReadOnly: readOnly = outcome; break;
                }
            }
        }

        var computed = new ArcFormFieldComputedState(visible, enabled, required, readOnly);
        return hostPredicate is not null ? hostPredicate(field.Key, values, computed) : computed;
    }

    /// <summary>Validates a single visible field against its type and declarative <see cref="ArcFormFieldSchema.ValidationRules"/>.</summary>
    public static ArcValidationResult ValidateFieldValue(
        ArcFormFieldSchema field,
        in ArcFormFieldComputedState state,
        string? rawValue)
    {
        if (!state.Visible)
        {
            return ArcValidationResult.Ok;
        }

        var val = rawValue ?? string.Empty;
        var trimmed = val.Trim();

        string? requiredMsg = null;
        if (field.ValidationRules is { Length: > 0 } rulesForReq)
        {
            for (var i = 0; i < rulesForReq.Length; i++)
            {
                if (rulesForReq[i].Kind == ArcFormValidationRuleKind.Required)
                {
                    requiredMsg = rulesForReq[i].Message;
                    break;
                }
            }
        }

        if (state.Required)
        {
            var isMissing = field.FieldType == ArcFormSchemaFieldType.Boolean
                ? !string.Equals(trimmed, "true", StringComparison.OrdinalIgnoreCase) && !string.Equals(trimmed, "1", StringComparison.Ordinal)
                : trimmed.Length == 0;
            if (isMissing)
            {
                return ArcValidationResult.Error(requiredMsg ?? $"{field.Label} is required.");
            }
        }

        if (trimmed.Length == 0)
        {
            return ArcValidationResult.Ok;
        }

        // Type-level syntax checks
        switch (field.FieldType)
        {
            case ArcFormSchemaFieldType.WholeNumber:
                if (!long.TryParse(trimmed, NumberStyles.Integer, CultureInfo.InvariantCulture, out _))
                {
                    return ArcValidationResult.Error($"{field.Label} must be a whole number.");
                }
                break;

            case ArcFormSchemaFieldType.Number:
            case ArcFormSchemaFieldType.Money:
                if (!decimal.TryParse(trimmed, NumberStyles.Number, CultureInfo.InvariantCulture, out _))
                {
                    return ArcValidationResult.Error($"{field.Label} must be a valid number.");
                }
                break;

            case ArcFormSchemaFieldType.Date:
                if (!DateOnly.TryParse(trimmed, CultureInfo.InvariantCulture, DateTimeStyles.AllowWhiteSpaces, out _))
                {
                    return ArcValidationResult.Error($"{field.Label} must be a valid date (YYYY-MM-DD).");
                }
                break;
        }

        if (field.ValidationRules is not { Length: > 0 } rules)
        {
            return ArcValidationResult.Ok;
        }

        for (var i = 0; i < rules.Length; i++)
        {
            var r = rules[i];
            switch (r.Kind)
            {
                case ArcFormValidationRuleKind.MinLength when r.MinLength is { } minL:
                    if (val.Length < minL)
                    {
                        return ArcValidationResult.Error(r.Message ?? $"{field.Label} must be at least {minL} characters.");
                    }
                    break;

                case ArcFormValidationRuleKind.MaxLength when r.MaxLength is { } maxL:
                    if (val.Length > maxL)
                    {
                        return ArcValidationResult.Error(r.Message ?? $"{field.Label} must be at most {maxL} characters.");
                    }
                    break;

                case ArcFormValidationRuleKind.NumberRange:
                    if (decimal.TryParse(trimmed, NumberStyles.Number, CultureInfo.InvariantCulture, out var num))
                    {
                        if (r.MinValue is { } minV && num < minV)
                        {
                            return ArcValidationResult.Error(r.Message ?? $"{field.Label} must be >= {minV}.");
                        }
                        if (r.MaxValue is { } maxV && num > maxV)
                        {
                            return ArcValidationResult.Error(r.Message ?? $"{field.Label} must be <= {maxV}.");
                        }
                    }
                    break;

                case ArcFormValidationRuleKind.Email:
                {
                    var emailCheck = ArcFormRules.Email(r.Message).Evaluate(trimmed);
                    if (!emailCheck.IsValid) return emailCheck;
                    break;
                }

                case ArcFormValidationRuleKind.Regex when !string.IsNullOrEmpty(r.Pattern):
                    try
                    {
                        if (!Regex.IsMatch(val, r.Pattern, RegexOptions.CultureInvariant, RegexTimeout))
                        {
                            return ArcValidationResult.Error(r.Message ?? $"{field.Label} format is invalid.");
                        }
                    }
                    catch (Exception)
                    {
                        return ArcValidationResult.Error(r.Message ?? $"{field.Label} pattern validation failed.");
                    }
                    break;
            }
        }

        return ArcValidationResult.Ok;
    }

    private static void CollectGroupSources(ArcFormConditionGroupSchema? group, HashSet<string> target)
    {
        if (group is null) return;
        if (group.Clauses is { Length: > 0 } clauses)
        {
            for (var i = 0; i < clauses.Length; i++)
            {
                var src = clauses[i].SourceFieldKey?.Trim();
                if (!string.IsNullOrEmpty(src))
                {
                    target.Add(src);
                }
            }
        }
        if (group.Groups is { Length: > 0 } nested)
        {
            for (var i = 0; i < nested.Length; i++)
            {
                CollectGroupSources(nested[i], target);
            }
        }
    }

    private static bool EvaluateGroup(
        ArcFormConditionGroupSchema? group,
        string selfFieldKey,
        IReadOnlyDictionary<string, string> values,
        IReadOnlyDictionary<string, ArcFormFieldComputedState> states,
        IReadOnlySet<string> knownKeys)
    {
        if (group is null) return true;

        var isAnd = group.Logic == ArcFormConditionLogic.And;
        var hasAnyTerm = false;

        if (group.Clauses is { Length: > 0 } clauses)
        {
            for (var i = 0; i < clauses.Length; i++)
            {
                hasAnyTerm = true;
                var ok = EvaluateClause(clauses[i], selfFieldKey, values, states, knownKeys);
                if (isAnd && !ok) return false;
                if (!isAnd && ok) return true;
            }
        }

        if (group.Groups is { Length: > 0 } subGroups)
        {
            for (var i = 0; i < subGroups.Length; i++)
            {
                hasAnyTerm = true;
                var ok = EvaluateGroup(subGroups[i], selfFieldKey, values, states, knownKeys);
                if (isAnd && !ok) return false;
                if (!isAnd && ok) return true;
            }
        }

        return !hasAnyTerm || isAnd;
    }

    private static bool EvaluateClause(
        ArcFormConditionClauseSchema clause,
        string selfFieldKey,
        IReadOnlyDictionary<string, string> values,
        IReadOnlyDictionary<string, ArcFormFieldComputedState> states,
        IReadOnlySet<string> knownKeys)
    {
        var srcKey = clause.SourceFieldKey?.Trim() ?? string.Empty;
        if (srcKey.Length == 0 || string.Equals(srcKey, selfFieldKey, StringComparison.Ordinal) || !knownKeys.Contains(srcKey))
        {
            // Invalid or self-referencing clause evaluates deterministically to false (diagnostics already reported).
            return false;
        }

        // Hidden source field is treated as empty whenClear-like or uses its stored value consistently; if source is hidden and operator checks IsEmpty, treat hidden inactive value cleanly.
        _ = states;
        var actual = values.TryGetValue(srcKey, out var v) ? (v ?? string.Empty) : string.Empty;
        var expected = clause.CompareValue ?? string.Empty;

        switch (clause.Operator)
        {
            case ArcFormConditionOperator.IsEmpty:
                return string.IsNullOrWhiteSpace(actual);

            case ArcFormConditionOperator.IsNotEmpty:
                return !string.IsNullOrWhiteSpace(actual);

            case ArcFormConditionOperator.Equals:
                if (TryCompareNumeric(actual, expected, out var eqNum)) return eqNum == 0;
                return string.Equals(actual.Trim(), expected.Trim(), StringComparison.OrdinalIgnoreCase);

            case ArcFormConditionOperator.NotEquals:
                if (TryCompareNumeric(actual, expected, out var neqNum)) return neqNum != 0;
                return !string.Equals(actual.Trim(), expected.Trim(), StringComparison.OrdinalIgnoreCase);

            case ArcFormConditionOperator.GreaterThan:
                return TryCompareOrdered(actual, expected, out var gt) && gt > 0;

            case ArcFormConditionOperator.GreaterOrEqual:
                return TryCompareOrdered(actual, expected, out var ge) && ge >= 0;

            case ArcFormConditionOperator.LessThan:
                return TryCompareOrdered(actual, expected, out var lt) && lt < 0;

            case ArcFormConditionOperator.LessOrEqual:
                return TryCompareOrdered(actual, expected, out var le) && le <= 0;

            case ArcFormConditionOperator.Contains:
                return expected.Length > 0 && actual.Contains(expected, StringComparison.OrdinalIgnoreCase);

            case ArcFormConditionOperator.In:
                if (clause.CompareValues is { Length: > 0 } set)
                {
                    for (var i = 0; i < set.Length; i++)
                    {
                        if (string.Equals(actual.Trim(), set[i]?.Trim(), StringComparison.OrdinalIgnoreCase))
                        {
                            return true;
                        }
                    }
                    return false;
                }
                if (expected.Length > 0)
                {
                    var parts = expected.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
                    for (var i = 0; i < parts.Length; i++)
                    {
                        if (string.Equals(actual.Trim(), parts[i], StringComparison.OrdinalIgnoreCase))
                        {
                            return true;
                        }
                    }
                }
                return false;

            default:
                return false;
        }
    }

    private static bool TryCompareNumeric(string a, string b, out int cmp)
    {
        if (decimal.TryParse(a.Trim(), NumberStyles.Number, CultureInfo.InvariantCulture, out var da)
            && decimal.TryParse(b.Trim(), NumberStyles.Number, CultureInfo.InvariantCulture, out var db))
        {
            cmp = da.CompareTo(db);
            return true;
        }
        cmp = 0;
        return false;
    }

    private static bool TryCompareOrdered(string a, string b, out int cmp)
    {
        if (TryCompareNumeric(a, b, out cmp)) return true;
        if (DateOnly.TryParse(a.Trim(), CultureInfo.InvariantCulture, DateTimeStyles.AllowWhiteSpaces, out var dta)
            && DateOnly.TryParse(b.Trim(), CultureInfo.InvariantCulture, DateTimeStyles.AllowWhiteSpaces, out var dtb))
        {
            cmp = dta.CompareTo(dtb);
            return true;
        }
        cmp = string.Compare(a.Trim(), b.Trim(), StringComparison.OrdinalIgnoreCase);
        return a.Trim().Length > 0 && b.Trim().Length > 0;
    }
}
