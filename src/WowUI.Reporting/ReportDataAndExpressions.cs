using System.Globalization;
using System.Runtime.CompilerServices;

namespace WowUI.Reporting;

/// <summary>Underlying value kind of a zero-reflection <see cref="ReportValue"/>.</summary>
public enum ReportValueKind : byte
{
    Null = 0,
    Text = 1,
    Number = 2,
    Boolean = 3,
    DateTime = 4
}

/// <summary>Zero-reflection discriminated value used by report data records, parameters, and expressions.</summary>
public readonly struct ReportValue : IEquatable<ReportValue>, IComparable<ReportValue>
{
    private readonly double _num;
    private readonly DateTime _dt;
    private readonly string? _text;
    private readonly bool _bool;

    private ReportValue(ReportValueKind kind, double num = 0d, bool b = false, DateTime dt = default, string? text = null)
    {
        Kind = kind;
        _num = num;
        _bool = b;
        _dt = dt;
        _text = text;
    }

    public static readonly ReportValue Null;

    public ReportValueKind Kind { get; }
    public bool IsNull => Kind == ReportValueKind.Null;

    public static ReportValue FromText(string? value) => value is null ? Null : new(ReportValueKind.Text, text: value);
    public static ReportValue FromNumber(double value) => double.IsFinite(value) ? new(ReportValueKind.Number, num: value == 0d ? 0d : value) : new(ReportValueKind.Number, num: 0d);
    public static ReportValue FromNumber(decimal value) => new(ReportValueKind.Number, num: (double)value);
    public static ReportValue FromNumber(long value) => new(ReportValueKind.Number, num: value);
    public static ReportValue FromBoolean(bool value) => new(ReportValueKind.Boolean, b: value);
    public static ReportValue FromDateTime(DateTime value) => new(ReportValueKind.DateTime, dt: value);

    /// <summary>Converts common BCL scalar values without reflection.</summary>
    public static ReportValue FromObject(object? raw) => raw switch
    {
        null => Null,
        ReportValue rv => rv,
        string s => FromText(s),
        bool b => FromBoolean(b),
        byte u8 => FromNumber(u8),
        sbyte i8 => FromNumber(i8),
        short i16 => FromNumber(i16),
        ushort u16 => FromNumber(u16),
        int i => FromNumber(i),
        uint u32 => FromNumber(u32),
        long l => FromNumber(l),
        ulong u64 => FromNumber((double)u64),
        float f => FromNumber(f),
        double d => FromNumber(d),
        decimal m => FromNumber(m),
        DateTime dt => FromDateTime(dt),
        DateTimeOffset dto => FromDateTime(dto.DateTime),
        DateOnly dOnly => FromDateTime(dOnly.ToDateTime(TimeOnly.MinValue)),
        TimeOnly tOnly => FromText(tOnly.ToString("HH:mm:ss", CultureInfo.InvariantCulture)),
        IFormattable formattable => FromText(formattable.ToString(null, CultureInfo.InvariantCulture)),
        _ => FromText(raw.ToString())
    };

    /// <summary>Parses a parameter string into bool, finite number (preserving leading-zero identifier codes as text), or text.</summary>
    public static ReportValue ParseLiteralOrText(string? raw)
    {
        if (raw is null) return Null;
        var trimmed = raw.AsSpan().Trim();
        if (bool.TryParse(trimmed, out var b)) return FromBoolean(b);

        // Preserve leading-zero codes (e.g. "00123", "-007") as text rather than stripping zeros.
        var digitsSpan = trimmed.Length > 0 && trimmed[0] is '+' or '-' ? trimmed[1..] : trimmed;
        var hasLeadingZeroCode = digitsSpan.Length > 1 && digitsSpan[0] == '0' && char.IsDigit(digitsSpan[1]);
        if (!hasLeadingZeroCode
            && double.TryParse(trimmed, NumberStyles.Float, CultureInfo.InvariantCulture, out var d)
            && double.IsFinite(d))
        {
            return FromNumber(d);
        }

        return FromText(raw);
    }

    public bool TryGetNumber(out double number)
    {
        if (Kind == ReportValueKind.Number)
        {
            number = _num;
            return true;
        }
        if (Kind == ReportValueKind.Text
            && double.TryParse(_text, NumberStyles.Float, CultureInfo.InvariantCulture, out var parsed)
            && double.IsFinite(parsed))
        {
            number = parsed == 0d ? 0d : parsed;
            return true;
        }
        number = 0d;
        return false;
    }

    public bool TryGetDateTime(out DateTime dateTime)
    {
        if (Kind == ReportValueKind.DateTime)
        {
            dateTime = _dt;
            return true;
        }
        if (Kind == ReportValueKind.Text
            && !string.IsNullOrWhiteSpace(_text)
            && DateTime.TryParse(_text, CultureInfo.InvariantCulture, DateTimeStyles.AllowWhiteSpaces, out var parsed))
        {
            dateTime = parsed;
            return true;
        }
        dateTime = default;
        return false;
    }

    public bool AsBoolean() => Kind switch
    {
        ReportValueKind.Boolean => _bool,
        ReportValueKind.Number => Math.Abs(_num) > 1e-12,
        ReportValueKind.Text => !string.IsNullOrEmpty(_text) && !string.Equals(_text, "false", StringComparison.OrdinalIgnoreCase) && _text != "0",
        ReportValueKind.DateTime => _dt != default,
        _ => false
    };

    public string ToFormattedString(string? format = null)
    {
        var inv = CultureInfo.InvariantCulture;
        switch (Kind)
        {
            case ReportValueKind.Null:
                return string.Empty;
            case ReportValueKind.Text:
                return _text ?? string.Empty;
            case ReportValueKind.Boolean:
                return _bool ? "True" : "False";
            case ReportValueKind.Number:
                if (string.IsNullOrWhiteSpace(format)) return _num.ToString("G", inv);
                try { return _num.ToString(format, inv); }
                catch (FormatException) { return _num.ToString("G", inv); }
            case ReportValueKind.DateTime:
            {
                var defaultFmt = _dt.TimeOfDay == TimeSpan.Zero ? "yyyy-MM-dd" : "yyyy-MM-dd HH:mm:ss";
                if (string.IsNullOrWhiteSpace(format)) return _dt.ToString(defaultFmt, inv);
                try { return _dt.ToString(format, inv); }
                catch (FormatException) { return _dt.ToString(defaultFmt, inv); }
            }
            default:
                return string.Empty;
        }
    }

    public override string ToString() => ToFormattedString();

    public int CompareTo(ReportValue other)
    {
        if (Kind != other.Kind)
        {
            return GetKindSortRank(Kind).CompareTo(GetKindSortRank(other.Kind));
        }

        return Kind switch
        {
            ReportValueKind.Null => 0,
            ReportValueKind.Boolean => _bool.CompareTo(other._bool),
            ReportValueKind.Number => _num.CompareTo(other._num),
            ReportValueKind.DateTime => _dt.CompareTo(other._dt),
            ReportValueKind.Text => StringComparer.OrdinalIgnoreCase.Compare(_text ?? string.Empty, other._text ?? string.Empty),
            _ => 0
        };
    }

    private static int GetKindSortRank(ReportValueKind kind) => kind switch
    {
        ReportValueKind.Null => 0,
        ReportValueKind.Boolean => 1,
        ReportValueKind.Number => 2,
        ReportValueKind.DateTime => 3,
        ReportValueKind.Text => 4,
        _ => 5
    };

    public bool Equals(ReportValue other) => CompareTo(other) == 0;
    public override bool Equals(object? obj) => obj is ReportValue rv && Equals(rv);
    public override int GetHashCode() => Kind switch
    {
        ReportValueKind.Null => 0,
        ReportValueKind.Boolean => HashCode.Combine(Kind, _bool),
        ReportValueKind.Number => HashCode.Combine(Kind, _num == 0d ? 0d : _num),
        ReportValueKind.DateTime => HashCode.Combine(Kind, _dt),
        ReportValueKind.Text => HashCode.Combine(Kind, StringComparer.OrdinalIgnoreCase.GetHashCode(_text ?? string.Empty)),
        _ => 0
    };
    public static bool operator ==(ReportValue left, ReportValue right) => left.Equals(right);
    public static bool operator !=(ReportValue left, ReportValue right) => !left.Equals(right);
    public static bool operator <(ReportValue left, ReportValue right) => left.CompareTo(right) < 0;
    public static bool operator <=(ReportValue left, ReportValue right) => left.CompareTo(right) <= 0;
    public static bool operator >(ReportValue left, ReportValue right) => left.CompareTo(right) > 0;
    public static bool operator >=(ReportValue left, ReportValue right) => left.CompareTo(right) >= 0;
}

/// <summary>One bound row in a report dataset, optionally carrying child relations for subreports.</summary>
public sealed class ReportRecord
{
    private readonly Dictionary<string, ReportValue> _fields = new(StringComparer.OrdinalIgnoreCase);
    private Dictionary<string, IReadOnlyList<ReportRecord>>? _relations;

    public ReportRecord()
    {
    }

    public ReportRecord(IReadOnlyDictionary<string, ReportValue> fields)
    {
        ArgumentNullException.ThrowIfNull(fields);
        foreach (var kv in fields) _fields[kv.Key] = kv.Value;
    }

    public IEnumerable<string> FieldNames => _fields.Keys;

    public ReportRecord Set(string name, ReportValue value)
    {
        _fields[name] = value;
        return this;
    }

    public ReportRecord SetRelation(string relationKey, IReadOnlyList<ReportRecord> childRows)
    {
        _relations ??= new Dictionary<string, IReadOnlyList<ReportRecord>>(StringComparer.OrdinalIgnoreCase);
        _relations[relationKey] = childRows;
        return this;
    }

    public bool TryGetField(string name, out ReportValue value) => _fields.TryGetValue(name, out value);

    public bool TryGetField(ReadOnlySpan<char> name, out ReportValue value)
        => _fields.GetAlternateLookup<ReadOnlySpan<char>>().TryGetValue(name, out value);

    public IReadOnlyList<ReportRecord> GetRelationRows(string? relationKey)
        => !string.IsNullOrWhiteSpace(relationKey) && _relations is not null && _relations.TryGetValue(relationKey, out var rows)
            ? rows
            : [];
}

/// <summary>Zero-reflection report data source abstraction.</summary>
public interface IReportDataSource
{
    IReadOnlyList<string> SchemaFields { get; }
    IReadOnlyList<ReportRecord> GetRecords();
}

/// <summary>Dictionary-backed <see cref="IReportDataSource"/> supporting <c>IDictionary&lt;string, object?&gt;</c> and string maps.</summary>
public sealed class DictionaryReportDataSource : IReportDataSource
{
    private readonly List<ReportRecord> _records = [];
    private readonly List<string> _schemaFields = [];

    public DictionaryReportDataSource(IEnumerable<IReadOnlyDictionary<string, object?>> rows)
    {
        ArgumentNullException.ThrowIfNull(rows);
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var row in rows)
        {
            var rec = new ReportRecord();
            foreach (var kv in row)
            {
                if (seen.Add(kv.Key)) _schemaFields.Add(kv.Key);
                rec.Set(kv.Key, ReportValue.FromObject(kv.Value));
            }
            _records.Add(rec);
        }
    }

    public DictionaryReportDataSource(IEnumerable<ReportRecord> records)
    {
        ArgumentNullException.ThrowIfNull(records);
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var rec in records)
        {
            foreach (var name in rec.FieldNames)
            {
                if (seen.Add(name)) _schemaFields.Add(name);
            }
            _records.Add(rec);
        }
    }

    public IReadOnlyList<string> SchemaFields => _schemaFields;
    public IReadOnlyList<ReportRecord> GetRecords() => _records;
}

/// <summary>
/// Strongly typed, zero-reflection POCO <see cref="IReportDataSource"/> binding C# models through compiled delegates
/// (100% Native AOT &amp; trimming safe).
/// </summary>
public sealed class TypedReportDataSource<TItem> : IReportDataSource
{
    private readonly IEnumerable<TItem> _items;
    private readonly List<(string Name, Func<TItem, ReportValue> Getter)> _fields = [];
    private readonly List<(string Key, Func<TItem, IReadOnlyList<ReportRecord>> Getter)> _relations = [];
    private readonly List<string> _schemaNames = [];

    public TypedReportDataSource(IEnumerable<TItem> items)
    {
        ArgumentNullException.ThrowIfNull(items);
        _items = items;
    }

    public IReadOnlyList<string> SchemaFields => _schemaNames;

    public TypedReportDataSource<TItem> Field(string name, Func<TItem, ReportValue> getter)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentNullException.ThrowIfNull(getter);
        _fields.Add((name, getter));
        if (!_schemaNames.Contains(name, StringComparer.OrdinalIgnoreCase)) _schemaNames.Add(name);
        return this;
    }

    public TypedReportDataSource<TItem> Field(string name, Func<TItem, string?> getter)
        => Field(name, item => ReportValue.FromText(getter(item)));

    public TypedReportDataSource<TItem> Field(string name, Func<TItem, double> getter)
        => Field(name, item => ReportValue.FromNumber(getter(item)));

    public TypedReportDataSource<TItem> Field(string name, Func<TItem, decimal> getter)
        => Field(name, item => ReportValue.FromNumber(getter(item)));

    public TypedReportDataSource<TItem> Field(string name, Func<TItem, int> getter)
        => Field(name, item => ReportValue.FromNumber(getter(item)));

    public TypedReportDataSource<TItem> Field(string name, Func<TItem, bool> getter)
        => Field(name, item => ReportValue.FromBoolean(getter(item)));

    public TypedReportDataSource<TItem> Subreport<TChild>(
        string relationKey,
        Func<TItem, IEnumerable<TChild>> childrenSelector,
        Action<TypedReportDataSource<TChild>> configureChild)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(relationKey);
        ArgumentNullException.ThrowIfNull(childrenSelector);
        ArgumentNullException.ThrowIfNull(configureChild);

        _relations.Add((relationKey, item =>
        {
            var childSrc = new TypedReportDataSource<TChild>(childrenSelector(item) ?? []);
            configureChild(childSrc);
            return childSrc.GetRecords();
        }));
        return this;
    }

    public IReadOnlyList<ReportRecord> GetRecords()
    {
        var list = new List<ReportRecord>();
        foreach (var item in _items)
        {
            var rec = new ReportRecord();
            for (var i = 0; i < _fields.Count; i++)
            {
                var (name, getter) = _fields[i];
                rec.Set(name, getter(item));
            }
            for (var i = 0; i < _relations.Count; i++)
            {
                var (key, relGetter) = _relations[i];
                rec.SetRelation(key, relGetter(item));
            }
            list.Add(rec);
        }
        return list;
    }
}

internal readonly struct AggregateCacheKey : IEquatable<AggregateCacheKey>
{
    public readonly object ScopeRef;
    public readonly ReportAggregateKind Kind;
    public readonly string NormalizedExpr;
    public readonly string CustomName;
    public readonly int PageNumber;
    public readonly int TotalPages;
    private readonly int _hash;

    public AggregateCacheKey(
        object scopeRef,
        ReportAggregateKind kind,
        string normalizedExpr,
        string customName,
        int pageNumber,
        int totalPages)
    {
        ScopeRef = scopeRef;
        Kind = kind;
        NormalizedExpr = normalizedExpr;
        CustomName = customName;
        PageNumber = pageNumber;
        TotalPages = totalPages;

        var hc = new HashCode();
        hc.Add(RuntimeHelpers.GetHashCode(scopeRef));
        hc.Add((int)kind);
        hc.Add(normalizedExpr, StringComparer.Ordinal);
        hc.Add(customName, StringComparer.OrdinalIgnoreCase);
        hc.Add(pageNumber);
        hc.Add(totalPages);
        _hash = hc.ToHashCode();
    }

    public bool Equals(AggregateCacheKey other)
        => ReferenceEquals(ScopeRef, other.ScopeRef)
           && Kind == other.Kind
           && PageNumber == other.PageNumber
           && TotalPages == other.TotalPages
           && string.Equals(NormalizedExpr, other.NormalizedExpr, StringComparison.Ordinal)
           && string.Equals(CustomName, other.CustomName, StringComparison.OrdinalIgnoreCase);

    public override bool Equals(object? obj) => obj is AggregateCacheKey other && Equals(other);
    public override int GetHashCode() => _hash;
}

internal readonly struct SubreportCacheKey : IEquatable<SubreportCacheKey>
{
    public readonly ReportElementDefinition Element;
    public readonly ReportRecord? Record;
    public readonly int SubreportDepth;
    public readonly int PageCapacityBucketMm;
    private readonly int _hash;

    public SubreportCacheKey(ReportElementDefinition element, ReportRecord? record, int subreportDepth, int pageCapacityBucketMm)
    {
        Element = element;
        Record = record;
        SubreportDepth = subreportDepth;
        PageCapacityBucketMm = pageCapacityBucketMm;
        _hash = HashCode.Combine(
            RuntimeHelpers.GetHashCode(element),
            record is null ? 0 : RuntimeHelpers.GetHashCode(record),
            subreportDepth,
            pageCapacityBucketMm);
    }

    public bool Equals(SubreportCacheKey other)
        => ReferenceEquals(Element, other.Element)
           && ReferenceEquals(Record, other.Record)
           && SubreportDepth == other.SubreportDepth
           && PageCapacityBucketMm == other.PageCapacityBucketMm;

    public override bool Equals(object? obj) => obj is SubreportCacheKey other && Equals(other);
    public override int GetHashCode() => _hash;
}

internal sealed class ReportRenderSession
{
    public readonly Dictionary<AggregateCacheKey, ReportValue> AggregateCache = [];
    public readonly Dictionary<SubreportCacheKey, ReportRenderedDocument> SubreportCache = [];
    public long ExpressionEvaluationCount;
    public int AggregateEvaluationCount;
    public int SubreportRenderCount;
}

/// <summary>Evaluation context supplied to <see cref="ReportExpressionEvaluator"/>.</summary>
public sealed class ReportEvaluationContext
{
    private Dictionary<AggregateCacheKey, ReportValue>? _localAggregateCache;
    private bool _hasIterationOverride;
    private ReportRecord? _iterationRecord;
    private int _iterationRowIndex;

    public ReportRecord? CurrentRecord { get; init; }
    public IReadOnlyList<ReportRecord> ScopeRecords { get; init; } = [];
    public IReadOnlyDictionary<string, ReportValue> Parameters { get; init; } = new Dictionary<string, ReportValue>();
    public IReadOnlyDictionary<string, Func<IReadOnlyList<ReportValue>, ReportValue>>? CustomAggregators { get; init; }
    public int PageNumber { get; init; } = 1;
    public int TotalPages { get; init; } = 1;
    public int RowIndex { get; init; }
    public ReportValue GroupKey { get; init; } = ReportValue.Null;

    internal ReportRenderSession? RenderSession { get; init; }
    internal ReportRecord? EffectiveRecord => _hasIterationOverride ? _iterationRecord : CurrentRecord;
    internal int EffectiveRowIndex => _hasIterationOverride ? _iterationRowIndex : RowIndex;
    internal Dictionary<AggregateCacheKey, ReportValue> GetOrCreateAggregateCache()
        => RenderSession is not null ? RenderSession.AggregateCache : (_localAggregateCache ??= []);

    internal void SetIterationRow(ReportRecord? record, int rowIndex)
    {
        _hasIterationOverride = true;
        _iterationRecord = record;
        _iterationRowIndex = rowIndex;
    }
}

/// <summary>
/// Zero-reflection recursive-descent formula &amp; condition evaluator for <see cref="WowUI.Reporting"/>.
/// Supports <c>[Field]</c>, <c>@Param</c>, <c>[PageNumber]</c>, <c>[TotalPages]</c>, <c>[RowIndex]</c>,
/// <c>[GroupKey]</c>, <c>[GroupCount]</c>, arithmetic, comparisons, boolean logic, <c>IIf</c>, string/math helpers,
/// and scoped aggregations (<c>Sum</c>, <c>Avg</c>, <c>Count</c>, <c>Min</c>, <c>Max</c>, <c>Custom</c>).
/// </summary>
public static class ReportExpressionEvaluator
{
    public static ReportValue Evaluate(string? expression, ReportEvaluationContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        if (string.IsNullOrWhiteSpace(expression)) return ReportValue.Null;

        if (context.RenderSession is { } session)
        {
            session.ExpressionEvaluationCount++;
        }

        return EvaluateSubExpression(expression, context);
    }

    private static ReportValue EvaluateSubExpression(string? expression, ReportEvaluationContext context)
    {
        if (string.IsNullOrWhiteSpace(expression)) return ReportValue.Null;

        var trimmed = expression.AsSpan().Trim();
        if (TryExtractSimpleBracketField(trimmed, out var simpleField))
        {
            return ResolveFieldOrSystemVarSpan(simpleField, context);
        }

        var parser = new Parser(trimmed, context);
        return parser.ParseOr();
    }

    public static bool EvaluateCondition(string? expression, ReportEvaluationContext context)
    {
        if (string.IsNullOrWhiteSpace(expression)) return true;
        return Evaluate(expression, context).AsBoolean();
    }

    public static ReportValue ComputeAggregate(
        ReportAggregateKind kind,
        string? fieldOrExpression,
        ReportEvaluationContext context,
        string? customName = null)
    {
        ArgumentNullException.ThrowIfNull(context);
        var rows = context.ScopeRecords;
        var trimmedExpr = fieldOrExpression?.Trim() ?? string.Empty;
        if (kind == ReportAggregateKind.Count && (trimmedExpr.Length == 0 || trimmedExpr == "*"))
        {
            return ReportValue.FromNumber(rows.Count);
        }

        var normCustom = kind == ReportAggregateKind.Custom ? (customName?.Trim() ?? string.Empty) : string.Empty;
        var pageDependent = MentionsPageVariables(trimmedExpr);
        var cache = context.GetOrCreateAggregateCache();
        var cacheKey = new AggregateCacheKey(
            rows,
            kind,
            trimmedExpr,
            normCustom,
            pageDependent ? context.PageNumber : 0,
            pageDependent ? context.TotalPages : 0);

        if (cache.TryGetValue(cacheKey, out var cachedResult))
        {
            return cachedResult;
        }

        if (context.RenderSession is { } session)
        {
            session.AggregateEvaluationCount++;
        }

        var computed = ComputeAggregateUncached(kind, trimmedExpr, normCustom, rows, context);
        cache[cacheKey] = computed;
        return computed;
    }

    private static ReportValue ComputeAggregateUncached(
        ReportAggregateKind kind,
        string trimmedExpr,
        string normCustom,
        IReadOnlyList<ReportRecord> rows,
        ReportEvaluationContext context)
    {
        if (rows.Count == 0)
        {
            return kind switch
            {
                ReportAggregateKind.Count or ReportAggregateKind.Sum or ReportAggregateKind.Average => ReportValue.FromNumber(0d),
                ReportAggregateKind.Custom when normCustom.Length > 0
                    && context.CustomAggregators is not null
                    && context.CustomAggregators.TryGetValue(normCustom, out var emptyFn) => emptyFn([]),
                _ => ReportValue.Null
            };
        }

        var isWildcard = trimmedExpr.Length == 0 || trimmedExpr == "*";
        ReadOnlySpan<char> simpleFieldSpan = default;
        var isSimpleField = !isWildcard && TryExtractSimpleBracketField(trimmedExpr.AsSpan(), out simpleFieldSpan);
        var simpleFieldName = isSimpleField ? simpleFieldSpan.ToString() : string.Empty;

        // Custom aggregator requires materializing the non-null ReportValue list once per scope.
        if (kind == ReportAggregateKind.Custom)
        {
            if (normCustom.Length == 0
                || context.CustomAggregators is null
                || !context.CustomAggregators.TryGetValue(normCustom, out var fn))
            {
                return ReportValue.Null;
            }

            var values = new List<ReportValue>(rows.Count);
            ReportEvaluationContext? iterCtx = null;
            for (var i = 0; i < rows.Count; i++)
            {
                ReportValue v;
                if (isWildcard)
                {
                    v = ReportValue.FromNumber(1);
                }
                else if (isSimpleField)
                {
                    v = ResolveSimpleFieldForAggregateRow(rows[i], i + 1, simpleFieldName, context);
                }
                else
                {
                    iterCtx ??= CreateReusableRowContext(rows, context);
                    iterCtx.SetIterationRow(rows[i], i + 1);
                    v = EvaluateWithoutSessionCounter(trimmedExpr.AsSpan(), iterCtx);
                }

                if (!v.IsNull)
                {
                    values.Add(v);
                }
            }
            return fn(values);
        }

        // Streaming zero-list-allocation accumulation for Count / Sum / Average / Min / Max
        var nonNullCount = 0;
        var numericCount = 0;
        var sum = 0d;
        var best = ReportValue.Null;
        var hasBest = false;
        ReportEvaluationContext? streamCtx = null;

        for (var i = 0; i < rows.Count; i++)
        {
            ReportValue v;
            if (isWildcard)
            {
                v = ReportValue.FromNumber(1);
            }
            else if (isSimpleField)
            {
                v = ResolveSimpleFieldForAggregateRow(rows[i], i + 1, simpleFieldName, context);
            }
            else
            {
                streamCtx ??= CreateReusableRowContext(rows, context);
                streamCtx.SetIterationRow(rows[i], i + 1);
                v = EvaluateWithoutSessionCounter(trimmedExpr.AsSpan(), streamCtx);
            }

            if (v.IsNull)
            {
                continue;
            }

            nonNullCount++;
            switch (kind)
            {
                case ReportAggregateKind.Sum:
                case ReportAggregateKind.Average:
                    if (v.TryGetNumber(out var n))
                    {
                        sum += n;
                        numericCount++;
                    }
                    break;

                case ReportAggregateKind.Min:
                    if (!hasBest || v.CompareTo(best) < 0)
                    {
                        best = v;
                        hasBest = true;
                    }
                    break;

                case ReportAggregateKind.Max:
                    if (!hasBest || v.CompareTo(best) > 0)
                    {
                        best = v;
                        hasBest = true;
                    }
                    break;

                default:
                    if (!hasBest)
                    {
                        best = v;
                        hasBest = true;
                    }
                    break;
            }
        }

        return kind switch
        {
            ReportAggregateKind.Count => ReportValue.FromNumber(nonNullCount),
            ReportAggregateKind.Sum => ReportValue.FromNumber(sum),
            ReportAggregateKind.Average => numericCount == 0 ? ReportValue.FromNumber(0d) : ReportValue.FromNumber(sum / numericCount),
            ReportAggregateKind.Min or ReportAggregateKind.Max => hasBest ? best : ReportValue.Null,
            _ => hasBest ? best : ReportValue.Null
        };
    }

    private static ReportEvaluationContext CreateReusableRowContext(
        IReadOnlyList<ReportRecord> rows,
        ReportEvaluationContext parentContext) => new()
        {
            ScopeRecords = rows,
            Parameters = parentContext.Parameters,
            CustomAggregators = parentContext.CustomAggregators,
            PageNumber = parentContext.PageNumber,
            TotalPages = parentContext.TotalPages,
            GroupKey = parentContext.GroupKey,
            RenderSession = parentContext.RenderSession
        };

    private static ReportValue EvaluateWithoutSessionCounter(ReadOnlySpan<char> trimmedExpr, ReportEvaluationContext rowContext)
    {
        var parser = new Parser(trimmedExpr, rowContext);
        return parser.ParseOr();
    }

    private static bool TryExtractSimpleBracketField(ReadOnlySpan<char> trimmed, out ReadOnlySpan<char> fieldName)
    {
        if (trimmed.Length >= 3 && trimmed[0] == '[' && trimmed[^1] == ']')
        {
            var inner = trimmed[1..^1];
            if (inner.IndexOfAny('[', ']') < 0)
            {
                fieldName = inner.Trim();
                return fieldName.Length > 0;
            }
        }

        fieldName = default;
        return false;
    }

    private static bool MentionsPageVariables(string expr)
        => expr.Length > 0
           && (expr.Contains("PageNumber", StringComparison.OrdinalIgnoreCase)
               || expr.Contains("TotalPages", StringComparison.OrdinalIgnoreCase));

    private static ReportValue ResolveSimpleFieldForAggregateRow(
        ReportRecord record,
        int oneBasedRowIndex,
        string fieldName,
        ReportEvaluationContext context)
    {
        if (record.TryGetField(fieldName, out var fv))
        {
            return fv;
        }

        if (fieldName.Equals("RowIndex", StringComparison.OrdinalIgnoreCase))
            return ReportValue.FromNumber(oneBasedRowIndex);
        if (fieldName.Equals("PageNumber", StringComparison.OrdinalIgnoreCase))
            return ReportValue.FromNumber(context.PageNumber);
        if (fieldName.Equals("TotalPages", StringComparison.OrdinalIgnoreCase))
            return ReportValue.FromNumber(context.TotalPages);
        if (fieldName.Equals("GroupKey", StringComparison.OrdinalIgnoreCase))
            return context.GroupKey;
        if (fieldName.Equals("GroupCount", StringComparison.OrdinalIgnoreCase))
            return ReportValue.FromNumber(context.ScopeRecords.Count);
        if (context.Parameters.TryGetValue(fieldName, out var pv))
            return pv;

        return ReportValue.Null;
    }

    private static ReportValue ResolveFieldOrSystemVarSpan(ReadOnlySpan<char> name, ReportEvaluationContext ctx)
    {
        if (ctx.EffectiveRecord is { } rec && rec.TryGetField(name, out var recVal))
        {
            // Check system variables first only if name could match one of the 5 reserved identifiers
            if (!IsReservedSystemVariable(name))
            {
                return recVal;
            }
        }

        if (name.Equals("PageNumber", StringComparison.OrdinalIgnoreCase))
            return ReportValue.FromNumber(ctx.PageNumber);
        if (name.Equals("TotalPages", StringComparison.OrdinalIgnoreCase))
            return ReportValue.FromNumber(ctx.TotalPages);
        if (name.Equals("RowIndex", StringComparison.OrdinalIgnoreCase))
            return ReportValue.FromNumber(ctx.EffectiveRowIndex);
        if (name.Equals("GroupKey", StringComparison.OrdinalIgnoreCase))
            return ctx.GroupKey;
        if (name.Equals("GroupCount", StringComparison.OrdinalIgnoreCase))
            return ReportValue.FromNumber(ctx.ScopeRecords.Count);

        if (ctx.EffectiveRecord is { } record && record.TryGetField(name, out var fv))
            return fv;
        if (ctx.Parameters is Dictionary<string, ReportValue> dict
            && dict.GetAlternateLookup<ReadOnlySpan<char>>().TryGetValue(name, out var pvFast))
        {
            return pvFast;
        }
        if (ctx.Parameters.Count > 0 && ctx.Parameters.TryGetValue(name.ToString(), out var pv))
            return pv;
        return ReportValue.Null;
    }

    private static bool IsReservedSystemVariable(ReadOnlySpan<char> name)
        => name.Length is >= 8 and <= 10
           && (name.Equals("PageNumber", StringComparison.OrdinalIgnoreCase)
               || name.Equals("TotalPages", StringComparison.OrdinalIgnoreCase)
               || name.Equals("RowIndex", StringComparison.OrdinalIgnoreCase)
               || name.Equals("GroupKey", StringComparison.OrdinalIgnoreCase)
               || name.Equals("GroupCount", StringComparison.OrdinalIgnoreCase));

    private ref struct Parser(ReadOnlySpan<char> src, ReportEvaluationContext ctx)
    {
        private readonly ReadOnlySpan<char> _src = src;
        private readonly ReportEvaluationContext _ctx = ctx;
        private int _pos = 0;

        public ReportValue ParseOr()
        {
            var left = ParseAnd();
            while (true)
            {
                SkipWs();
                if (MatchLiteral("||") || MatchKeyword("or"))
                {
                    var right = ParseAnd();
                    left = ReportValue.FromBoolean(left.AsBoolean() || right.AsBoolean());
                }
                else
                {
                    break;
                }
            }
            return left;
        }

        private ReportValue ParseAnd()
        {
            var left = ParseEquality();
            while (true)
            {
                SkipWs();
                if (MatchLiteral("&&") || MatchKeyword("and"))
                {
                    var right = ParseEquality();
                    left = ReportValue.FromBoolean(left.AsBoolean() && right.AsBoolean());
                }
                else
                {
                    break;
                }
            }
            return left;
        }

        private ReportValue ParseEquality()
        {
            var left = ParseRelational();
            while (true)
            {
                SkipWs();
                if (MatchLiteral("==") || MatchLiteral("="))
                {
                    left = ReportValue.FromBoolean(CompareValuesForExpression(left, ParseRelational()) == 0);
                }
                else if (MatchLiteral("!=") || MatchLiteral("<>"))
                {
                    left = ReportValue.FromBoolean(CompareValuesForExpression(left, ParseRelational()) != 0);
                }
                else
                {
                    break;
                }
            }
            return left;
        }

        private ReportValue ParseRelational()
        {
            var left = ParseAdditive();
            while (true)
            {
                SkipWs();
                if (MatchLiteral("<="))
                {
                    left = ReportValue.FromBoolean(CompareValuesForExpression(left, ParseAdditive()) <= 0);
                }
                else if (MatchLiteral(">="))
                {
                    left = ReportValue.FromBoolean(CompareValuesForExpression(left, ParseAdditive()) >= 0);
                }
                else if (MatchLiteral("<"))
                {
                    left = ReportValue.FromBoolean(CompareValuesForExpression(left, ParseAdditive()) < 0);
                }
                else if (MatchLiteral(">"))
                {
                    left = ReportValue.FromBoolean(CompareValuesForExpression(left, ParseAdditive()) > 0);
                }
                else
                {
                    break;
                }
            }
            return left;
        }

        private static int CompareValuesForExpression(ReportValue left, ReportValue right)
        {
            if (left.IsNull || right.IsNull)
            {
                return left.CompareTo(right);
            }

            if (left.Kind != right.Kind)
            {
                if ((left.Kind == ReportValueKind.Number || right.Kind == ReportValueKind.Number)
                    && left.TryGetNumber(out var ln)
                    && right.TryGetNumber(out var rn))
                {
                    return ln.CompareTo(rn);
                }

                if ((left.Kind == ReportValueKind.DateTime || right.Kind == ReportValueKind.DateTime)
                    && left.TryGetDateTime(out var ldt)
                    && right.TryGetDateTime(out var rdt))
                {
                    return ldt.CompareTo(rdt);
                }

                if ((left.Kind == ReportValueKind.Boolean && right.Kind == ReportValueKind.Text && bool.TryParse(right.ToFormattedString(), out var rb))
                    || (right.Kind == ReportValueKind.Boolean && left.Kind == ReportValueKind.Text && bool.TryParse(left.ToFormattedString(), out var lb) && (rb = right.AsBoolean() || !right.AsBoolean())))
                {
                    return left.AsBoolean().CompareTo(right.AsBoolean());
                }
            }

            return left.CompareTo(right);
        }

        private ReportValue ParseAdditive()
        {
            var left = ParseMultiplicative();
            while (true)
            {
                SkipWs();
                if (MatchLiteral("+"))
                {
                    var right = ParseMultiplicative();
                    if (left.Kind == ReportValueKind.Number && right.Kind == ReportValueKind.Number
                        && left.TryGetNumber(out var ln) && right.TryGetNumber(out var rn))
                    {
                        left = ReportValue.FromNumber(ln + rn);
                    }
                    else if (left.Kind == ReportValueKind.Number && right.IsNull)
                    {
                        // Preserve numeric kind when adding Null (e.g. [Amount] + [OptionalAdjustment])
                    }
                    else if (left.IsNull && right.Kind == ReportValueKind.Number)
                    {
                        left = right;
                    }
                    else
                    {
                        left = ReportValue.FromText(left.ToFormattedString() + right.ToFormattedString());
                    }
                }
                else if (MatchLiteral("-"))
                {
                    var right = ParseMultiplicative();
                    left.TryGetNumber(out var ln);
                    right.TryGetNumber(out var rn);
                    left = ReportValue.FromNumber(ln - rn);
                }
                else
                {
                    break;
                }
            }
            return left;
        }

        private ReportValue ParseMultiplicative()
        {
            var left = ParseUnary();
            while (true)
            {
                SkipWs();
                if (MatchLiteral("*"))
                {
                    var right = ParseUnary();
                    left.TryGetNumber(out var ln);
                    right.TryGetNumber(out var rn);
                    left = ReportValue.FromNumber(ln * rn);
                }
                else if (MatchLiteral("/"))
                {
                    var right = ParseUnary();
                    left.TryGetNumber(out var ln);
                    right.TryGetNumber(out var rn);
                    left = rn == 0d ? ReportValue.FromNumber(0d) : ReportValue.FromNumber(ln / rn);
                }
                else if (MatchLiteral("%"))
                {
                    var right = ParseUnary();
                    left.TryGetNumber(out var ln);
                    right.TryGetNumber(out var rn);
                    left = rn == 0d ? ReportValue.FromNumber(0d) : ReportValue.FromNumber(ln % rn);
                }
                else
                {
                    break;
                }
            }
            return left;
        }

        private ReportValue ParseUnary()
        {
            SkipWs();
            if (MatchLiteral("+"))
            {
                var v = ParseUnary();
                v.TryGetNumber(out var n);
                return ReportValue.FromNumber(n);
            }
            if (MatchLiteral("-"))
            {
                var v = ParseUnary();
                v.TryGetNumber(out var n);
                return ReportValue.FromNumber(-n);
            }
            if (MatchLiteral("!") || MatchKeyword("not"))
            {
                return ReportValue.FromBoolean(!ParseUnary().AsBoolean());
            }
            return ParsePrimary();
        }

        private ReportValue ParsePrimary()
        {
            SkipWs();
            if (_pos >= _src.Length) return ReportValue.Null;

            var ch = _src[_pos];
            if (ch == '(')
            {
                _pos++;
                var inner = ParseOr();
                SkipWs();
                if (_pos < _src.Length && _src[_pos] == ')') _pos++;
                return inner;
            }

            if (ch == '[')
            {
                _pos++;
                var start = _pos;
                while (_pos < _src.Length && _src[_pos] != ']') _pos++;
                var fieldSpan = _src[start.._pos].Trim();
                if (_pos < _src.Length && _src[_pos] == ']') _pos++;
                return ResolveFieldOrSystemVarSpan(fieldSpan, _ctx);
            }

            if (ch == '@')
            {
                _pos++;
                var start = _pos;
                while (_pos < _src.Length && (char.IsLetterOrDigit(_src[_pos]) || _src[_pos] == '_')) _pos++;
                var paramSpan = _src[start.._pos];
                if (_ctx.Parameters is Dictionary<string, ReportValue> dict
                    && dict.GetAlternateLookup<ReadOnlySpan<char>>().TryGetValue(paramSpan, out var pvFast))
                {
                    return pvFast;
                }
                return _ctx.Parameters.Count > 0 && _ctx.Parameters.TryGetValue(paramSpan.ToString(), out var pv)
                    ? pv
                    : ReportValue.Null;
            }

            if (ch is '\'' or '"')
            {
                return ParseStringLiteral();
            }

            if (char.IsDigit(ch) || (ch == '.' && _pos + 1 < _src.Length && char.IsDigit(_src[_pos + 1])))
            {
                var start = _pos;
                while (_pos < _src.Length && (char.IsDigit(_src[_pos]) || _src[_pos] == '.')) _pos++;
                if (_pos < _src.Length && _src[_pos] is 'e' or 'E')
                {
                    var expPos = _pos + 1;
                    if (expPos < _src.Length && _src[expPos] is '+' or '-') expPos++;
                    if (expPos < _src.Length && char.IsDigit(_src[expPos]))
                    {
                        _pos = expPos + 1;
                        while (_pos < _src.Length && char.IsDigit(_src[_pos])) _pos++;
                    }
                }
                if (double.TryParse(_src[start.._pos], NumberStyles.Float, CultureInfo.InvariantCulture, out var num))
                {
                    return ReportValue.FromNumber(num);
                }
                return ReportValue.FromNumber(0d);
            }

            if (char.IsLetter(ch) || ch == '_')
            {
                var start = _pos;
                while (_pos < _src.Length && (char.IsLetterOrDigit(_src[_pos]) || _src[_pos] == '_')) _pos++;
                var ident = _src[start.._pos].ToString();
                SkipWs();
                if (_pos < _src.Length && _src[_pos] == '(')
                {
                    return ParseFunctionCall(ident);
                }

                if (ident.Equals("true", StringComparison.OrdinalIgnoreCase)) return ReportValue.FromBoolean(true);
                if (ident.Equals("false", StringComparison.OrdinalIgnoreCase)) return ReportValue.FromBoolean(false);
                if (ident.Equals("null", StringComparison.OrdinalIgnoreCase)) return ReportValue.Null;
                return ResolveFieldOrSystemVar(ident);
            }

            _pos++;
            return ReportValue.Null;
        }

        private ReportValue ParseStringLiteral()
        {
            var quote = _src[_pos++];
            var sb = new System.Text.StringBuilder(16);
            while (_pos < _src.Length)
            {
                var c = _src[_pos++];
                if (c == '\\' && _pos < _src.Length)
                {
                    var esc = _src[_pos++];
                    sb.Append(esc switch
                    {
                        'n' => '\n',
                        'r' => '\r',
                        't' => '\t',
                        '\\' => '\\',
                        '\'' => '\'',
                        '"' => '"',
                        _ => esc
                    });
                }
                else if (c == quote)
                {
                    // Support SQL-style doubled quotes ('It''s' or "A""B")
                    if (_pos < _src.Length && _src[_pos] == quote)
                    {
                        sb.Append(quote);
                        _pos++;
                    }
                    else
                    {
                        break;
                    }
                }
                else
                {
                    sb.Append(c);
                }
            }
            return ReportValue.FromText(sb.ToString());
        }

        private ReportValue ParseFunctionCall(string funcName)
        {
            _pos++; // consume '('
            var rawArgs = new List<string>(4);
            SkipWs();
            if (_pos < _src.Length && _src[_pos] == ')')
            {
                _pos++;
            }
            else
            {
                var depth = 0;
                var argStart = _pos;
                var inQuote = '\0';
                var inBracket = false;
                while (_pos < _src.Length)
                {
                    var c = _src[_pos];
                    if (inQuote != '\0')
                    {
                        if (c == '\\' && _pos + 1 < _src.Length)
                        {
                            _pos += 2;
                            continue;
                        }
                        if (c == inQuote)
                        {
                            if (_pos + 1 < _src.Length && _src[_pos + 1] == inQuote)
                            {
                                _pos += 2;
                                continue;
                            }
                            inQuote = '\0';
                        }
                    }
                    else if (inBracket)
                    {
                        if (c == ']') inBracket = false;
                    }
                    else if (c is '\'' or '"')
                    {
                        inQuote = c;
                    }
                    else if (c == '[')
                    {
                        inBracket = true;
                    }
                    else if (c == '(')
                    {
                        depth++;
                    }
                    else if (c == ')')
                    {
                        if (depth == 0)
                        {
                            rawArgs.Add(_src[argStart.._pos].Trim().ToString());
                            _pos++;
                            break;
                        }
                        depth--;
                    }
                    else if (c == ',' && depth == 0)
                    {
                        rawArgs.Add(_src[argStart.._pos].Trim().ToString());
                        argStart = _pos + 1;
                    }
                    _pos++;
                }
            }

            if (funcName.Equals("Sum", StringComparison.OrdinalIgnoreCase))
                return ComputeAggregate(ReportAggregateKind.Sum, rawArgs.Count > 0 ? rawArgs[0] : null, _ctx);
            if (funcName.Equals("Avg", StringComparison.OrdinalIgnoreCase) || funcName.Equals("Average", StringComparison.OrdinalIgnoreCase))
                return ComputeAggregate(ReportAggregateKind.Average, rawArgs.Count > 0 ? rawArgs[0] : null, _ctx);
            if (funcName.Equals("Count", StringComparison.OrdinalIgnoreCase))
                return ComputeAggregate(ReportAggregateKind.Count, rawArgs.Count > 0 ? rawArgs[0] : null, _ctx);
            if (funcName.Equals("Min", StringComparison.OrdinalIgnoreCase))
            {
                if (rawArgs.Count == 1) return ComputeAggregate(ReportAggregateKind.Min, rawArgs[0], _ctx);
                if (rawArgs.Count >= 2)
                {
                    var best = EvaluateSubExpression(rawArgs[0], _ctx);
                    for (var i = 1; i < rawArgs.Count; i++)
                    {
                        var cur = EvaluateSubExpression(rawArgs[i], _ctx);
                        if (!cur.IsNull && (best.IsNull || CompareValuesForExpression(cur, best) < 0)) best = cur;
                    }
                    return best;
                }
            }
            if (funcName.Equals("Max", StringComparison.OrdinalIgnoreCase))
            {
                if (rawArgs.Count == 1) return ComputeAggregate(ReportAggregateKind.Max, rawArgs[0], _ctx);
                if (rawArgs.Count >= 2)
                {
                    var best = EvaluateSubExpression(rawArgs[0], _ctx);
                    for (var i = 1; i < rawArgs.Count; i++)
                    {
                        var cur = EvaluateSubExpression(rawArgs[i], _ctx);
                        if (!cur.IsNull && (best.IsNull || CompareValuesForExpression(cur, best) > 0)) best = cur;
                    }
                    return best;
                }
            }
            if (funcName.Equals("Custom", StringComparison.OrdinalIgnoreCase) && rawArgs.Count >= 1)
            {
                var customName = EvaluateSubExpression(rawArgs[0], _ctx).ToFormattedString();
                var fieldExpr = rawArgs.Count > 1 ? rawArgs[1] : null;
                return ComputeAggregate(ReportAggregateKind.Custom, fieldExpr, _ctx, customName);
            }

            if (funcName.Equals("IIf", StringComparison.OrdinalIgnoreCase) && rawArgs.Count >= 3)
            {
                var cond = EvaluateSubExpression(rawArgs[0], _ctx).AsBoolean();
                return EvaluateSubExpression(cond ? rawArgs[1] : rawArgs[2], _ctx);
            }

            if (funcName.Equals("Format", StringComparison.OrdinalIgnoreCase) && rawArgs.Count >= 1)
            {
                var val = EvaluateSubExpression(rawArgs[0], _ctx);
                var fmt = rawArgs.Count > 1 ? EvaluateSubExpression(rawArgs[1], _ctx).ToFormattedString() : null;
                return ReportValue.FromText(val.ToFormattedString(fmt));
            }

            if (funcName.Equals("Round", StringComparison.OrdinalIgnoreCase) && rawArgs.Count >= 1)
            {
                EvaluateSubExpression(rawArgs[0], _ctx).TryGetNumber(out var n);
                var digits = 0;
                if (rawArgs.Count > 1 && EvaluateSubExpression(rawArgs[1], _ctx).TryGetNumber(out var d))
                {
                    digits = Math.Clamp((int)Math.Round(d), 0, 10);
                }
                return ReportValue.FromNumber(Math.Round(n, digits));
            }

            if (funcName.Equals("Abs", StringComparison.OrdinalIgnoreCase) && rawArgs.Count >= 1)
            {
                EvaluateSubExpression(rawArgs[0], _ctx).TryGetNumber(out var n);
                return ReportValue.FromNumber(Math.Abs(n));
            }

            if (funcName.Equals("Upper", StringComparison.OrdinalIgnoreCase) && rawArgs.Count >= 1)
                return ReportValue.FromText(EvaluateSubExpression(rawArgs[0], _ctx).ToFormattedString().ToUpperInvariant());
            if (funcName.Equals("Lower", StringComparison.OrdinalIgnoreCase) && rawArgs.Count >= 1)
                return ReportValue.FromText(EvaluateSubExpression(rawArgs[0], _ctx).ToFormattedString().ToLowerInvariant());
            if (funcName.Equals("Trim", StringComparison.OrdinalIgnoreCase) && rawArgs.Count >= 1)
                return ReportValue.FromText(EvaluateSubExpression(rawArgs[0], _ctx).ToFormattedString().Trim());
            if (funcName.Equals("IsNullOrEmpty", StringComparison.OrdinalIgnoreCase) && rawArgs.Count >= 1)
                return ReportValue.FromBoolean(string.IsNullOrEmpty(EvaluateSubExpression(rawArgs[0], _ctx).ToFormattedString()));

            if (funcName.Equals("Concat", StringComparison.OrdinalIgnoreCase))
            {
                var sb = new System.Text.StringBuilder();
                for (var i = 0; i < rawArgs.Count; i++) sb.Append(EvaluateSubExpression(rawArgs[i], _ctx).ToFormattedString());
                return ReportValue.FromText(sb.ToString());
            }

            return ReportValue.Null;
        }

        private ReportValue ResolveFieldOrSystemVar(string name)
            => ResolveFieldOrSystemVarSpan(name.AsSpan(), _ctx);

        private void SkipWs()
        {
            while (_pos < _src.Length && char.IsWhiteSpace(_src[_pos])) _pos++;
        }

        private bool MatchLiteral(string token)
        {
            if (_pos + token.Length > _src.Length) return false;
            if (!_src.Slice(_pos, token.Length).Equals(token, StringComparison.Ordinal)) return false;
            // Don't match '=' prefix when next char is '=' ('==')
            if (token == "=" && _pos + 1 < _src.Length && _src[_pos + 1] == '=') return false;
            if (token == "<" && _pos + 1 < _src.Length && (_src[_pos + 1] == '=' || _src[_pos + 1] == '>')) return false;
            if (token == ">" && _pos + 1 < _src.Length && _src[_pos + 1] == '=') return false;
            if (token == "!" && _pos + 1 < _src.Length && _src[_pos + 1] == '=') return false;
            _pos += token.Length;
            return true;
        }

        private bool MatchKeyword(string keyword)
        {
            if (_pos + keyword.Length > _src.Length) return false;
            if (!_src.Slice(_pos, keyword.Length).Equals(keyword, StringComparison.OrdinalIgnoreCase)) return false;
            var after = _pos + keyword.Length;
            if (after < _src.Length && (char.IsLetterOrDigit(_src[after]) || _src[after] == '_')) return false;
            _pos = after;
            return true;
        }
    }
}
