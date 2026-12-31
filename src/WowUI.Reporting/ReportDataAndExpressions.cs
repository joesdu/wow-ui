using System.Globalization;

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
    public static ReportValue FromNumber(double value) => double.IsFinite(value) ? new(ReportValueKind.Number, num: value) : new(ReportValueKind.Number, num: 0d);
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
        int i => FromNumber(i),
        long l => FromNumber(l),
        float f => FromNumber(f),
        double d => FromNumber(d),
        decimal m => FromNumber(m),
        DateTime dt => FromDateTime(dt),
        DateOnly dOnly => FromDateTime(dOnly.ToDateTime(TimeOnly.MinValue)),
        _ => FromText(raw.ToString())
    };

    /// <summary>Parses a parameter string into bool, number, or text.</summary>
    public static ReportValue ParseLiteralOrText(string? raw)
    {
        if (raw is null) return Null;
        if (bool.TryParse(raw, out var b)) return FromBoolean(b);
        if (double.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out var d)) return FromNumber(d);
        return FromText(raw);
    }

    public bool TryGetNumber(out double number)
    {
        if (Kind == ReportValueKind.Number)
        {
            number = _num;
            return true;
        }
        if (Kind == ReportValueKind.Text && double.TryParse(_text, NumberStyles.Float, CultureInfo.InvariantCulture, out var parsed))
        {
            number = parsed;
            return true;
        }
        number = 0d;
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
        return Kind switch
        {
            ReportValueKind.Null => string.Empty,
            ReportValueKind.Text => _text ?? string.Empty,
            ReportValueKind.Boolean => _bool ? "True" : "False",
            ReportValueKind.Number => string.IsNullOrWhiteSpace(format) ? _num.ToString("G", inv) : _num.ToString(format, inv),
            ReportValueKind.DateTime => string.IsNullOrWhiteSpace(format) ? _dt.ToString("yyyy-MM-dd", inv) : _dt.ToString(format, inv),
            _ => string.Empty
        };
    }

    public override string ToString() => ToFormattedString();

    public int CompareTo(ReportValue other)
    {
        if (IsNull && other.IsNull) return 0;
        if (IsNull) return -1;
        if (other.IsNull) return 1;

        if (TryGetNumber(out var aNum) && other.TryGetNumber(out var bNum))
        {
            return aNum.CompareTo(bNum);
        }

        if (Kind == ReportValueKind.DateTime && other.Kind == ReportValueKind.DateTime)
        {
            return _dt.CompareTo(other._dt);
        }

        if (Kind == ReportValueKind.Boolean && other.Kind == ReportValueKind.Boolean)
        {
            return _bool.CompareTo(other._bool);
        }

        return string.Compare(ToFormattedString(), other.ToFormattedString(), StringComparison.OrdinalIgnoreCase);
    }

    public bool Equals(ReportValue other) => CompareTo(other) == 0;
    public override bool Equals(object? obj) => obj is ReportValue rv && Equals(rv);
    public override int GetHashCode() => HashCode.Combine(Kind, ToFormattedString());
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

/// <summary>Evaluation context supplied to <see cref="ReportExpressionEvaluator"/>.</summary>
public sealed class ReportEvaluationContext
{
    public ReportRecord? CurrentRecord { get; init; }
    public IReadOnlyList<ReportRecord> ScopeRecords { get; init; } = [];
    public IReadOnlyDictionary<string, ReportValue> Parameters { get; init; } = new Dictionary<string, ReportValue>();
    public IReadOnlyDictionary<string, Func<IReadOnlyList<ReportValue>, ReportValue>>? CustomAggregators { get; init; }
    public int PageNumber { get; init; } = 1;
    public int TotalPages { get; init; } = 1;
    public int RowIndex { get; init; }
    public ReportValue GroupKey { get; init; } = ReportValue.Null;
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
        var parser = new Parser(expression.AsSpan().Trim(), context);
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
        if (kind == ReportAggregateKind.Count && string.IsNullOrWhiteSpace(fieldOrExpression))
        {
            return ReportValue.FromNumber(rows.Count);
        }

        var values = new List<ReportValue>(rows.Count);
        for (var i = 0; i < rows.Count; i++)
        {
            var rowCtx = new ReportEvaluationContext
            {
                CurrentRecord = rows[i],
                ScopeRecords = rows,
                Parameters = context.Parameters,
                CustomAggregators = context.CustomAggregators,
                PageNumber = context.PageNumber,
                TotalPages = context.TotalPages,
                RowIndex = i + 1,
                GroupKey = context.GroupKey
            };
            var v = string.IsNullOrWhiteSpace(fieldOrExpression)
                ? ReportValue.FromNumber(1)
                : Evaluate(fieldOrExpression, rowCtx);
            if (!v.IsNull) values.Add(v);
        }

        switch (kind)
        {
            case ReportAggregateKind.Count:
                return ReportValue.FromNumber(values.Count);

            case ReportAggregateKind.Sum:
            {
                var sum = 0d;
                for (var i = 0; i < values.Count; i++)
                {
                    if (values[i].TryGetNumber(out var n)) sum += n;
                }
                return ReportValue.FromNumber(sum);
            }

            case ReportAggregateKind.Average:
            {
                var sum = 0d;
                var cnt = 0;
                for (var i = 0; i < values.Count; i++)
                {
                    if (values[i].TryGetNumber(out var n)) { sum += n; cnt++; }
                }
                return cnt == 0 ? ReportValue.FromNumber(0d) : ReportValue.FromNumber(sum / cnt);
            }

            case ReportAggregateKind.Min:
            {
                if (values.Count == 0) return ReportValue.Null;
                var min = values[0];
                for (var i = 1; i < values.Count; i++)
                {
                    if (values[i].CompareTo(min) < 0) min = values[i];
                }
                return min;
            }

            case ReportAggregateKind.Max:
            {
                if (values.Count == 0) return ReportValue.Null;
                var max = values[0];
                for (var i = 1; i < values.Count; i++)
                {
                    if (values[i].CompareTo(max) > 0) max = values[i];
                }
                return max;
            }

            case ReportAggregateKind.Custom:
            {
                if (!string.IsNullOrWhiteSpace(customName)
                    && context.CustomAggregators is not null
                    && context.CustomAggregators.TryGetValue(customName, out var fn))
                {
                    return fn(values);
                }
                return ReportValue.Null;
            }

            default:
                return values.Count > 0 ? values[0] : ReportValue.Null;
        }
    }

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
            var left = ParseComparison();
            while (true)
            {
                SkipWs();
                if (MatchLiteral("&&") || MatchKeyword("and"))
                {
                    var right = ParseComparison();
                    left = ReportValue.FromBoolean(left.AsBoolean() && right.AsBoolean());
                }
                else
                {
                    break;
                }
            }
            return left;
        }

        private ReportValue ParseComparison()
        {
            var left = ParseAdditive();
            SkipWs();
            if (MatchLiteral("==") || MatchLiteral("="))
                return ReportValue.FromBoolean(left.CompareTo(ParseAdditive()) == 0);
            if (MatchLiteral("!=") || MatchLiteral("<>"))
                return ReportValue.FromBoolean(left.CompareTo(ParseAdditive()) != 0);
            if (MatchLiteral("<="))
                return ReportValue.FromBoolean(left.CompareTo(ParseAdditive()) <= 0);
            if (MatchLiteral(">="))
                return ReportValue.FromBoolean(left.CompareTo(ParseAdditive()) >= 0);
            if (MatchLiteral("<"))
                return ReportValue.FromBoolean(left.CompareTo(ParseAdditive()) < 0);
            if (MatchLiteral(">"))
                return ReportValue.FromBoolean(left.CompareTo(ParseAdditive()) > 0);
            return left;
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
                    left = Math.Abs(rn) < 1e-12 ? ReportValue.FromNumber(0d) : ReportValue.FromNumber(ln / rn);
                }
                else if (MatchLiteral("%"))
                {
                    var right = ParseUnary();
                    left.TryGetNumber(out var ln);
                    right.TryGetNumber(out var rn);
                    left = Math.Abs(rn) < 1e-12 ? ReportValue.FromNumber(0d) : ReportValue.FromNumber(ln % rn);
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
                var fieldName = _src[start.._pos].Trim().ToString();
                if (_pos < _src.Length && _src[_pos] == ']') _pos++;
                return ResolveFieldOrSystemVar(fieldName);
            }

            if (ch == '@')
            {
                _pos++;
                var start = _pos;
                while (_pos < _src.Length && (char.IsLetterOrDigit(_src[_pos]) || _src[_pos] == '_')) _pos++;
                var paramName = _src[start.._pos].ToString();
                return _ctx.Parameters.TryGetValue(paramName, out var pv) ? pv : ReportValue.Null;
            }

            if (ch is '\'' or '"')
            {
                var quote = ch;
                _pos++;
                var start = _pos;
                while (_pos < _src.Length && _src[_pos] != quote) _pos++;
                var str = _src[start.._pos].ToString();
                if (_pos < _src.Length && _src[_pos] == quote) _pos++;
                return ReportValue.FromText(str);
            }

            if (char.IsDigit(ch) || (ch == '.' && _pos + 1 < _src.Length && char.IsDigit(_src[_pos + 1])))
            {
                var start = _pos;
                while (_pos < _src.Length && (char.IsDigit(_src[_pos]) || _src[_pos] == '.')) _pos++;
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
                while (_pos < _src.Length)
                {
                    var c = _src[_pos];
                    if (inQuote != '\0')
                    {
                        if (c == inQuote) inQuote = '\0';
                    }
                    else if (c is '\'' or '"')
                    {
                        inQuote = c;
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
            if (funcName.Equals("Min", StringComparison.OrdinalIgnoreCase) && rawArgs.Count == 1)
                return ComputeAggregate(ReportAggregateKind.Min, rawArgs[0], _ctx);
            if (funcName.Equals("Max", StringComparison.OrdinalIgnoreCase) && rawArgs.Count == 1)
                return ComputeAggregate(ReportAggregateKind.Max, rawArgs[0], _ctx);
            if (funcName.Equals("Custom", StringComparison.OrdinalIgnoreCase) && rawArgs.Count >= 1)
            {
                var customName = Evaluate(rawArgs[0], _ctx).ToFormattedString();
                var fieldExpr = rawArgs.Count > 1 ? rawArgs[1] : null;
                return ComputeAggregate(ReportAggregateKind.Custom, fieldExpr, _ctx, customName);
            }

            if (funcName.Equals("IIf", StringComparison.OrdinalIgnoreCase) && rawArgs.Count >= 3)
            {
                var cond = Evaluate(rawArgs[0], _ctx).AsBoolean();
                return Evaluate(cond ? rawArgs[1] : rawArgs[2], _ctx);
            }

            if (funcName.Equals("Round", StringComparison.OrdinalIgnoreCase) && rawArgs.Count >= 1)
            {
                Evaluate(rawArgs[0], _ctx).TryGetNumber(out var n);
                var digits = 0;
                if (rawArgs.Count > 1 && Evaluate(rawArgs[1], _ctx).TryGetNumber(out var d))
                {
                    digits = Math.Clamp((int)Math.Round(d), 0, 10);
                }
                return ReportValue.FromNumber(Math.Round(n, digits));
            }

            if (funcName.Equals("Abs", StringComparison.OrdinalIgnoreCase) && rawArgs.Count >= 1)
            {
                Evaluate(rawArgs[0], _ctx).TryGetNumber(out var n);
                return ReportValue.FromNumber(Math.Abs(n));
            }

            if (funcName.Equals("Upper", StringComparison.OrdinalIgnoreCase) && rawArgs.Count >= 1)
                return ReportValue.FromText(Evaluate(rawArgs[0], _ctx).ToFormattedString().ToUpperInvariant());
            if (funcName.Equals("Lower", StringComparison.OrdinalIgnoreCase) && rawArgs.Count >= 1)
                return ReportValue.FromText(Evaluate(rawArgs[0], _ctx).ToFormattedString().ToLowerInvariant());
            if (funcName.Equals("Trim", StringComparison.OrdinalIgnoreCase) && rawArgs.Count >= 1)
                return ReportValue.FromText(Evaluate(rawArgs[0], _ctx).ToFormattedString().Trim());
            if (funcName.Equals("IsNullOrEmpty", StringComparison.OrdinalIgnoreCase) && rawArgs.Count >= 1)
                return ReportValue.FromBoolean(string.IsNullOrEmpty(Evaluate(rawArgs[0], _ctx).ToFormattedString()));

            if (funcName.Equals("Concat", StringComparison.OrdinalIgnoreCase))
            {
                var sb = new System.Text.StringBuilder();
                for (var i = 0; i < rawArgs.Count; i++) sb.Append(Evaluate(rawArgs[i], _ctx).ToFormattedString());
                return ReportValue.FromText(sb.ToString());
            }

            return ReportValue.Null;
        }

        private ReportValue ResolveFieldOrSystemVar(string name)
        {
            if (name.Equals("PageNumber", StringComparison.OrdinalIgnoreCase))
                return ReportValue.FromNumber(_ctx.PageNumber);
            if (name.Equals("TotalPages", StringComparison.OrdinalIgnoreCase))
                return ReportValue.FromNumber(_ctx.TotalPages);
            if (name.Equals("RowIndex", StringComparison.OrdinalIgnoreCase))
                return ReportValue.FromNumber(_ctx.RowIndex);
            if (name.Equals("GroupKey", StringComparison.OrdinalIgnoreCase))
                return _ctx.GroupKey;
            if (name.Equals("GroupCount", StringComparison.OrdinalIgnoreCase))
                return ReportValue.FromNumber(_ctx.ScopeRecords.Count);

            if (_ctx.CurrentRecord is not null && _ctx.CurrentRecord.TryGetField(name, out var fv))
                return fv;
            if (_ctx.Parameters.TryGetValue(name, out var pv))
                return pv;
            return ReportValue.Null;
        }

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
