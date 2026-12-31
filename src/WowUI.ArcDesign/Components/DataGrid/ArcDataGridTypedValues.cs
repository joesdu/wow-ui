using System.Globalization;
using System.Text;

namespace WowUI.ArcDesign;

/// <summary>Built-in zero-reflection column data types supported by <see cref="ArcDataGrid"/>.</summary>
public enum ArcDataGridColumnDataType : byte
{
    /// <summary>Single-line plain text string (default backward-compatible mode).</summary>
    Text = 0,

    /// <summary>64-bit signed whole number (<see cref="long"/>).</summary>
    WholeNumber = 1,

    /// <summary>Exact fixed-point decimal number (<see cref="decimal"/>).</summary>
    Number = 2,

    /// <summary>Currency decimal formatted with <see cref="ArcDataGridColumn.CurrencySymbol"/>.</summary>
    Currency = 3,

    /// <summary>Percentage decimal formatted with a trailing <c>%</c> sign.</summary>
    Percent = 4,

    /// <summary>Boolean toggle (<see cref="bool"/>).</summary>
    Boolean = 5,

    /// <summary>Calendar date without time-of-day (<see cref="DateOnly"/>).</summary>
    Date = 6,

    /// <summary>Calendar date and time (<see cref="System.DateTime"/>).</summary>
    DateTime = 7,

    /// <summary>Enumerated option constrained to <see cref="ArcDataGridColumn.EnumOptions"/>.</summary>
    Enum = 8,

    /// <summary>Pattern-masked text constrained by <see cref="ArcDataGridColumn.MaskPattern"/> (<c>0</c>=digit, <c>A</c>=letter, <c>*</c>=alphanumeric).</summary>
    Mask = 9,

    /// <summary>Multi-line text preserving line breaks.</summary>
    Multiline = 10,

    /// <summary>Custom strongly typed value converted via <see cref="ArcDataGridColumn.ValueCodec"/>.</summary>
    Custom = 11
}

/// <summary>Underlying storage discriminator for <see cref="ArcDataGridCellValue"/>.</summary>
public enum ArcDataGridValueKind : byte
{
    /// <summary>Null / empty value.</summary>
    Null = 0,

    /// <summary>UTF-16 string payload.</summary>
    Text = 1,

    /// <summary>64-bit signed whole number payload.</summary>
    WholeNumber = 2,

    /// <summary>Exact 128-bit fixed-point number payload.</summary>
    Number = 3,

    /// <summary>Boolean payload.</summary>
    Boolean = 4,

    /// <summary><see cref="DateOnly"/> payload.</summary>
    Date = 5,

    /// <summary><see cref="System.DateTime"/> payload.</summary>
    DateTime = 6,

    /// <summary>Strongly typed custom payload stored without reflection.</summary>
    Custom = 7
}

/// <summary>Allowed option entry for an <see cref="ArcDataGridColumnDataType.Enum"/> column.</summary>
public readonly record struct ArcDataGridEnumOption(string Value, string Label)
{
    /// <summary>Creates an option whose stored code and display label are identical.</summary>
    public static ArcDataGridEnumOption Of(string value) => new(value, value);
}

internal interface IArcDataGridCustomBox
{
    Type ValueType { get; }
    bool BoxEquals(IArcDataGridCustomBox other);
    int BoxHashCode();
    string ToDisplayString();
}

internal sealed class ArcDataGridCustomBox<T>(T value) : IArcDataGridCustomBox
{
    public T Value { get; } = value;

    public Type ValueType => typeof(T);

    public bool BoxEquals(IArcDataGridCustomBox other)
        => other is ArcDataGridCustomBox<T> typed && EqualityComparer<T>.Default.Equals(Value, typed.Value);

    public int BoxHashCode()
        => Value is null ? 0 : EqualityComparer<T>.Default.GetHashCode(Value);

    public string ToDisplayString()
        => Value?.ToString() ?? string.Empty;
}

/// <summary>
/// Zero-reflection discriminated union holding a typed cell value inside <see cref="ArcDataGrid"/>.
/// Avoids boxing for all primitive ERP types (<see cref="long"/>, <see cref="decimal"/>, <see cref="bool"/>,
/// <see cref="DateOnly"/>, <see cref="DateTime"/>, and <see cref="string"/>).
/// </summary>
public readonly struct ArcDataGridCellValue : IEquatable<ArcDataGridCellValue>
{
    private readonly long _intValue;
    private readonly decimal _decValue;
    private readonly DateTime _dtValue;
    private readonly object? _refValue;

    private ArcDataGridCellValue(
        ArcDataGridValueKind kind,
        long intValue = 0L,
        decimal decValue = 0m,
        DateTime dtValue = default,
        object? refValue = null)
    {
        Kind = kind;
        _intValue = intValue;
        _decValue = decValue;
        _dtValue = dtValue;
        _refValue = refValue;
    }

    /// <summary>Represents a null / unset cell value.</summary>
    public static readonly ArcDataGridCellValue Null;

    /// <summary>Discriminator describing the active payload stored in this value.</summary>
    public ArcDataGridValueKind Kind { get; }

    /// <summary>True when <see cref="Kind"/> is <see cref="ArcDataGridValueKind.Null"/>.</summary>
    public bool IsNull => Kind == ArcDataGridValueKind.Null;

    /// <summary>Creates a text cell value (or <see cref="Null"/> when <paramref name="value"/> is <see langword="null"/>).</summary>
    public static ArcDataGridCellValue FromText(string? value)
        => value is null ? Null : new ArcDataGridCellValue(ArcDataGridValueKind.Text, refValue: value);

    /// <summary>Creates a 32-bit integer cell value.</summary>
    public static ArcDataGridCellValue FromInt32(int value)
        => new(ArcDataGridValueKind.WholeNumber, intValue: value);

    /// <summary>Creates a 64-bit integer cell value.</summary>
    public static ArcDataGridCellValue FromInt64(long value)
        => new(ArcDataGridValueKind.WholeNumber, intValue: value);

    /// <summary>Creates an exact decimal cell value.</summary>
    public static ArcDataGridCellValue FromDecimal(decimal value)
        => new(ArcDataGridValueKind.Number, decValue: value);

    /// <summary>Creates a boolean cell value.</summary>
    public static ArcDataGridCellValue FromBoolean(bool value)
        => new(ArcDataGridValueKind.Boolean, intValue: value ? 1L : 0L);

    /// <summary>Creates a <see cref="DateOnly"/> cell value.</summary>
    public static ArcDataGridCellValue FromDate(DateOnly value)
        => new(ArcDataGridValueKind.Date, intValue: value.DayNumber);

    /// <summary>Creates a <see cref="DateTime"/> cell value.</summary>
    public static ArcDataGridCellValue FromDateTime(DateTime value)
        => new(ArcDataGridValueKind.DateTime, dtValue: value);

    /// <summary>Creates a zero-reflection strongly typed custom cell value.</summary>
    public static ArcDataGridCellValue FromCustom<T>(T value)
        => value is null ? Null : new ArcDataGridCellValue(ArcDataGridValueKind.Custom, refValue: new ArcDataGridCustomBox<T>(value));

    /// <summary>Attempts to extract a <see cref="string"/> value.</summary>
    public bool TryGetText(out string value)
    {
        if (Kind == ArcDataGridValueKind.Text && _refValue is string s)
        {
            value = s;
            return true;
        }
        value = string.Empty;
        return false;
    }

    /// <summary>Attempts to extract a 64-bit integer value.</summary>
    public bool TryGetInt64(out long value)
    {
        if (Kind == ArcDataGridValueKind.WholeNumber)
        {
            value = _intValue;
            return true;
        }
        value = 0L;
        return false;
    }

    /// <summary>Attempts to extract a <see cref="decimal"/> value (converting <see cref="ArcDataGridValueKind.WholeNumber"/> automatically).</summary>
    public bool TryGetDecimal(out decimal value)
    {
        switch (Kind)
        {
            case ArcDataGridValueKind.Number:
                value = _decValue;
                return true;
            case ArcDataGridValueKind.WholeNumber:
                value = _intValue;
                return true;
            default:
                value = 0m;
                return false;
        }
    }

    /// <summary>Attempts to extract a <see cref="bool"/> value.</summary>
    public bool TryGetBoolean(out bool value)
    {
        if (Kind == ArcDataGridValueKind.Boolean)
        {
            value = _intValue != 0L;
            return true;
        }
        value = false;
        return false;
    }

    /// <summary>Attempts to extract a <see cref="DateOnly"/> value.</summary>
    public bool TryGetDate(out DateOnly value)
    {
        if (Kind == ArcDataGridValueKind.Date)
        {
            value = DateOnly.FromDayNumber((int)_intValue);
            return true;
        }
        if (Kind == ArcDataGridValueKind.DateTime)
        {
            value = DateOnly.FromDateTime(_dtValue);
            return true;
        }
        value = default;
        return false;
    }

    /// <summary>Attempts to extract a <see cref="DateTime"/> value.</summary>
    public bool TryGetDateTime(out DateTime value)
    {
        if (Kind == ArcDataGridValueKind.DateTime)
        {
            value = _dtValue;
            return true;
        }
        if (Kind == ArcDataGridValueKind.Date)
        {
            value = DateOnly.FromDayNumber((int)_intValue).ToDateTime(TimeOnly.MinValue);
            return true;
        }
        value = default;
        return false;
    }

    /// <summary>Attempts to extract a strongly typed custom value stored via <see cref="FromCustom{T}"/>.</summary>
    public bool TryGetCustom<T>(out T value)
    {
        if (Kind == ArcDataGridValueKind.Custom && _refValue is ArcDataGridCustomBox<T> box)
        {
            value = box.Value;
            return true;
        }
        value = default!;
        return false;
    }

    /// <summary>Formats this value into a canonical invariant string representation.</summary>
    public string ToInvariantString()
        => Kind switch
        {
            ArcDataGridValueKind.Null => string.Empty,
            ArcDataGridValueKind.Text => _refValue as string ?? string.Empty,
            ArcDataGridValueKind.WholeNumber => _intValue.ToString(CultureInfo.InvariantCulture),
            ArcDataGridValueKind.Number => _decValue.ToString(CultureInfo.InvariantCulture),
            ArcDataGridValueKind.Boolean => _intValue != 0L ? "True" : "False",
            ArcDataGridValueKind.Date => DateOnly.FromDayNumber((int)_intValue).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            ArcDataGridValueKind.DateTime => _dtValue.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture),
            ArcDataGridValueKind.Custom => (_refValue as IArcDataGridCustomBox)?.ToDisplayString() ?? string.Empty,
            _ => string.Empty
        };

    /// <inheritdoc />
    public override string ToString() => ToInvariantString();

    /// <inheritdoc />
    public bool Equals(ArcDataGridCellValue other)
    {
        if (Kind != other.Kind) return false;
        return Kind switch
        {
            ArcDataGridValueKind.Null => true,
            ArcDataGridValueKind.Text => string.Equals(_refValue as string, other._refValue as string, StringComparison.Ordinal),
            ArcDataGridValueKind.WholeNumber => _intValue == other._intValue,
            ArcDataGridValueKind.Number => _decValue == other._decValue,
            ArcDataGridValueKind.Boolean => (_intValue != 0L) == (other._intValue != 0L),
            ArcDataGridValueKind.Date => _intValue == other._intValue,
            ArcDataGridValueKind.DateTime => _dtValue.Equals(other._dtValue),
            ArcDataGridValueKind.Custom => _refValue is IArcDataGridCustomBox a && other._refValue is IArcDataGridCustomBox b && a.BoxEquals(b),
            _ => false
        };
    }

    /// <inheritdoc />
    public override bool Equals(object? obj) => obj is ArcDataGridCellValue other && Equals(other);

    /// <inheritdoc />
    public override int GetHashCode()
        => Kind switch
        {
            ArcDataGridValueKind.Null => 0,
            ArcDataGridValueKind.Text => HashCode.Combine(Kind, _refValue is string s ? StringComparer.Ordinal.GetHashCode(s) : 0),
            ArcDataGridValueKind.WholeNumber => HashCode.Combine(Kind, _intValue),
            ArcDataGridValueKind.Number => HashCode.Combine(Kind, _decValue),
            ArcDataGridValueKind.Boolean => HashCode.Combine(Kind, _intValue != 0L),
            ArcDataGridValueKind.Date => HashCode.Combine(Kind, _intValue),
            ArcDataGridValueKind.DateTime => HashCode.Combine(Kind, _dtValue),
            ArcDataGridValueKind.Custom => HashCode.Combine(Kind, (_refValue as IArcDataGridCustomBox)?.BoxHashCode() ?? 0),
            _ => 0
        };

    public static bool operator ==(ArcDataGridCellValue left, ArcDataGridCellValue right) => left.Equals(right);
    public static bool operator !=(ArcDataGridCellValue left, ArcDataGridCellValue right) => !left.Equals(right);

    public static implicit operator ArcDataGridCellValue(string? value) => FromText(value);
    public static implicit operator ArcDataGridCellValue(int value) => FromInt32(value);
    public static implicit operator ArcDataGridCellValue(long value) => FromInt64(value);
    public static implicit operator ArcDataGridCellValue(decimal value) => FromDecimal(value);
    public static implicit operator ArcDataGridCellValue(bool value) => FromBoolean(value);
    public static implicit operator ArcDataGridCellValue(DateOnly value) => FromDate(value);
    public static implicit operator ArcDataGridCellValue(DateTime value) => FromDateTime(value);
}

/// <summary>
/// Zero-reflection value converter interface for <see cref="ArcDataGridColumnDataType.Custom"/> columns.
/// </summary>
public interface IArcDataGridValueCodec
{
    /// <summary>Parses user input into an <see cref="ArcDataGridCellValue"/> without reflection.</summary>
    bool TryParse(string rawText, CultureInfo culture, out ArcDataGridCellValue value, out string? errorMessage);

    /// <summary>Formats a typed cell value for display in the grid.</summary>
    string FormatDisplay(in ArcDataGridCellValue value, CultureInfo culture, string? formatString);

    /// <summary>Formats a typed cell value for inline text editing.</summary>
    string FormatEdit(in ArcDataGridCellValue value, CultureInfo culture);

    /// <summary>Compares two typed cell values for column sorting.</summary>
    int Compare(in ArcDataGridCellValue left, in ArcDataGridCellValue right);
}

/// <summary>
/// Strongly typed zero-reflection implementation of <see cref="IArcDataGridValueCodec"/> for custom value types <typeparamref name="T"/>.
/// </summary>
public sealed class ArcDataGridValueCodec<T> : IArcDataGridValueCodec
{
    public delegate bool ValueTryParser(string rawText, CultureInfo culture, out T value, out string? errorMessage);

    private readonly ValueTryParser _parser;
    private readonly Func<T, CultureInfo, string?, string> _displayFormatter;
    private readonly Func<T, CultureInfo, string>? _editFormatter;
    private readonly IComparer<T> _comparer;

    public ArcDataGridValueCodec(
        ValueTryParser parser,
        Func<T, CultureInfo, string?, string> displayFormatter,
        Func<T, CultureInfo, string>? editFormatter = null,
        IComparer<T>? comparer = null)
    {
        ArgumentNullException.ThrowIfNull(parser);
        ArgumentNullException.ThrowIfNull(displayFormatter);
        _parser = parser;
        _displayFormatter = displayFormatter;
        _editFormatter = editFormatter;
        _comparer = comparer ?? Comparer<T>.Default;
    }

    /// <inheritdoc />
    public bool TryParse(string rawText, CultureInfo culture, out ArcDataGridCellValue value, out string? errorMessage)
    {
        if (_parser(rawText, culture, out var parsed, out errorMessage))
        {
            value = ArcDataGridCellValue.FromCustom(parsed);
            return true;
        }
        value = ArcDataGridCellValue.Null;
        return false;
    }

    /// <inheritdoc />
    public string FormatDisplay(in ArcDataGridCellValue value, CultureInfo culture, string? formatString)
    {
        if (value.IsNull) return string.Empty;
        return value.TryGetCustom<T>(out var typed)
            ? _displayFormatter(typed, culture, formatString)
            : value.ToInvariantString();
    }

    /// <inheritdoc />
    public string FormatEdit(in ArcDataGridCellValue value, CultureInfo culture)
    {
        if (value.IsNull) return string.Empty;
        if (value.TryGetCustom<T>(out var typed))
        {
            return _editFormatter is not null
                ? _editFormatter(typed, culture)
                : _displayFormatter(typed, culture, null);
        }
        return value.ToInvariantString();
    }

    /// <inheritdoc />
    public int Compare(in ArcDataGridCellValue left, in ArcDataGridCellValue right)
    {
        if (left.IsNull && right.IsNull) return 0;
        if (left.IsNull) return -1;
        if (right.IsNull) return 1;
        if (left.TryGetCustom<T>(out var a) && right.TryGetCustom<T>(out var b))
        {
            return _comparer.Compare(a, b);
        }
        return string.Compare(left.ToInvariantString(), right.ToInvariantString(), StringComparison.OrdinalIgnoreCase);
    }
}

/// <summary>
/// Internal zero-reflection parser, formatter, mask engine, and typed comparer for <see cref="ArcDataGrid"/>.
/// </summary>
internal static class ArcDataGridValueParser
{
    public static bool TryCoerceTypedValue(
        ArcDataGridColumn col,
        in ArcDataGridCellValue input,
        CultureInfo culture,
        out ArcDataGridCellValue normalized,
        out string formattedText,
        out string? errorMessage)
    {
        if (input.IsNull)
        {
            if (!col.Nullable)
            {
                normalized = ArcDataGridCellValue.Null;
                formattedText = string.Empty;
                errorMessage = $"{col.Title} cannot be empty.";
                return false;
            }
            normalized = ArcDataGridCellValue.Null;
            formattedText = string.Empty;
            errorMessage = null;
            return true;
        }

        if (input.Kind == ArcDataGridValueKind.Text && col.DataType != ArcDataGridColumnDataType.Text && col.DataType != ArcDataGridColumnDataType.Multiline)
        {
            return TryParseDisplayOrInput(col, input.ToInvariantString(), culture, out normalized, out formattedText, out errorMessage);
        }

        switch (col.DataType)
        {
            case ArcDataGridColumnDataType.Text:
            case ArcDataGridColumnDataType.Multiline:
            {
                var s = input.ToInvariantString();
                if (!col.Nullable && string.IsNullOrWhiteSpace(s))
                {
                    normalized = ArcDataGridCellValue.Null;
                    formattedText = string.Empty;
                    errorMessage = $"{col.Title} cannot be empty.";
                    return false;
                }
                if (col.DataType == ArcDataGridColumnDataType.Text)
                {
                    s = SanitizeSingleLine(s);
                }
                normalized = ArcDataGridCellValue.FromText(s);
                formattedText = FormatDisplay(col, in normalized, culture);
                errorMessage = null;
                return true;
            }

            case ArcDataGridColumnDataType.WholeNumber:
                if (input.TryGetInt64(out var i64))
                {
                    normalized = ArcDataGridCellValue.FromInt64(i64);
                    formattedText = FormatDisplay(col, in normalized, culture);
                    errorMessage = null;
                    return true;
                }
                break;

            case ArcDataGridColumnDataType.Number:
            case ArcDataGridColumnDataType.Currency:
            case ArcDataGridColumnDataType.Percent:
                if (input.TryGetDecimal(out var dec))
                {
                    normalized = ArcDataGridCellValue.FromDecimal(dec);
                    formattedText = FormatDisplay(col, in normalized, culture);
                    errorMessage = null;
                    return true;
                }
                break;

            case ArcDataGridColumnDataType.Boolean:
                if (input.TryGetBoolean(out var b))
                {
                    normalized = ArcDataGridCellValue.FromBoolean(b);
                    formattedText = FormatDisplay(col, in normalized, culture);
                    errorMessage = null;
                    return true;
                }
                break;

            case ArcDataGridColumnDataType.Date:
                if (input.TryGetDate(out var d))
                {
                    normalized = ArcDataGridCellValue.FromDate(d);
                    formattedText = FormatDisplay(col, in normalized, culture);
                    errorMessage = null;
                    return true;
                }
                break;

            case ArcDataGridColumnDataType.DateTime:
                if (input.TryGetDateTime(out var dt))
                {
                    normalized = ArcDataGridCellValue.FromDateTime(dt);
                    formattedText = FormatDisplay(col, in normalized, culture);
                    errorMessage = null;
                    return true;
                }
                break;

            case ArcDataGridColumnDataType.Custom:
                if (input.Kind == ArcDataGridValueKind.Custom)
                {
                    normalized = input;
                    formattedText = FormatDisplay(col, in normalized, culture);
                    errorMessage = null;
                    return true;
                }
                break;
        }

        return TryParseDisplayOrInput(col, input.ToInvariantString(), culture, out normalized, out formattedText, out errorMessage);
    }

    public static bool TryParseDisplayOrInput(
        ArcDataGridColumn col,
        string? rawInput,
        CultureInfo culture,
        out ArcDataGridCellValue typedValue,
        out string formattedText,
        out string? errorMessage)
    {
        var text = rawInput ?? string.Empty;

        if (col.DataType is ArcDataGridColumnDataType.Text or ArcDataGridColumnDataType.Multiline)
        {
            if (text.Length == 0 || string.IsNullOrWhiteSpace(text))
            {
                if (!col.Nullable)
                {
                    typedValue = ArcDataGridCellValue.Null;
                    formattedText = string.Empty;
                    errorMessage = $"{col.Title} cannot be empty.";
                    return false;
                }
                var preserved = text.Length == 0 ? string.Empty : (col.DataType == ArcDataGridColumnDataType.Text ? SanitizeSingleLine(text) : text);
                typedValue = text.Length == 0 ? ArcDataGridCellValue.Null : ArcDataGridCellValue.FromText(preserved);
                formattedText = FormatDisplay(col, in typedValue, culture);
                errorMessage = null;
                return true;
            }

            var cleaned = col.DataType == ArcDataGridColumnDataType.Text ? SanitizeSingleLine(text) : text;
            typedValue = ArcDataGridCellValue.FromText(cleaned);
            formattedText = FormatDisplay(col, in typedValue, culture);
            errorMessage = null;
            return true;
        }

        var trimmed = text.Trim();
        if (trimmed.Length == 0)
        {
            if (!col.Nullable)
            {
                typedValue = ArcDataGridCellValue.Null;
                formattedText = string.Empty;
                errorMessage = $"{col.Title} is required.";
                return false;
            }
            typedValue = ArcDataGridCellValue.Null;
            formattedText = string.Empty;
            errorMessage = null;
            return true;
        }

        switch (col.DataType)
        {
            case ArcDataGridColumnDataType.WholeNumber:
            {
                const NumberStyles styles = NumberStyles.Integer | NumberStyles.AllowThousands;
                if (long.TryParse(trimmed, styles, culture, out var parsed)
                    || long.TryParse(trimmed, styles, CultureInfo.InvariantCulture, out parsed))
                {
                    typedValue = ArcDataGridCellValue.FromInt64(parsed);
                    formattedText = FormatDisplay(col, in typedValue, culture);
                    errorMessage = null;
                    return true;
                }
                typedValue = ArcDataGridCellValue.Null;
                formattedText = string.Empty;
                errorMessage = $"'{trimmed}' is not a valid integer for {col.Title}.";
                return false;
            }

            case ArcDataGridColumnDataType.Number:
            {
                const NumberStyles styles = NumberStyles.Number;
                if (decimal.TryParse(trimmed, styles, culture, out var parsed)
                    || decimal.TryParse(trimmed, styles, CultureInfo.InvariantCulture, out parsed))
                {
                    if (col.DecimalPlaces is { } dp && dp >= 0 && dp <= 28)
                    {
                        parsed = Math.Round(parsed, dp, MidpointRounding.AwayFromZero);
                    }
                    typedValue = ArcDataGridCellValue.FromDecimal(parsed);
                    formattedText = FormatDisplay(col, in typedValue, culture);
                    errorMessage = null;
                    return true;
                }
                typedValue = ArcDataGridCellValue.Null;
                formattedText = string.Empty;
                errorMessage = $"'{trimmed}' is not a valid decimal number for {col.Title}.";
                return false;
            }

            case ArcDataGridColumnDataType.Currency:
            {
                var candidate = StripCurrencyDecorations(trimmed, col.CurrencySymbol, out var accountingNegative);
                const NumberStyles styles = NumberStyles.Number;
                if (decimal.TryParse(candidate, styles, culture, out var parsed)
                    || decimal.TryParse(candidate, styles, CultureInfo.InvariantCulture, out parsed))
                {
                    if (accountingNegative && parsed > 0m) parsed = -parsed;
                    var dp = col.DecimalPlaces ?? 2;
                    if (dp >= 0 && dp <= 28)
                    {
                        parsed = Math.Round(parsed, dp, MidpointRounding.AwayFromZero);
                    }
                    typedValue = ArcDataGridCellValue.FromDecimal(parsed);
                    formattedText = FormatDisplay(col, in typedValue, culture);
                    errorMessage = null;
                    return true;
                }
                typedValue = ArcDataGridCellValue.Null;
                formattedText = string.Empty;
                errorMessage = $"'{trimmed}' is not a valid currency amount for {col.Title}.";
                return false;
            }

            case ArcDataGridColumnDataType.Percent:
            {
                var hasPercentSign = trimmed.EndsWith('%');
                var candidate = hasPercentSign ? trimmed[..^1].Trim() : trimmed;
                const NumberStyles styles = NumberStyles.Number;
                if (decimal.TryParse(candidate, styles, culture, out var parsed)
                    || decimal.TryParse(candidate, styles, CultureInfo.InvariantCulture, out parsed))
                {
                    if (col.PercentStoredAsRatio && hasPercentSign)
                    {
                        parsed /= 100m;
                    }
                    typedValue = ArcDataGridCellValue.FromDecimal(parsed);
                    formattedText = FormatDisplay(col, in typedValue, culture);
                    errorMessage = null;
                    return true;
                }
                typedValue = ArcDataGridCellValue.Null;
                formattedText = string.Empty;
                errorMessage = $"'{trimmed}' is not a valid percentage for {col.Title}.";
                return false;
            }

            case ArcDataGridColumnDataType.Boolean:
            {
                if (TryParseBoolean(trimmed, col.BooleanTrueText, col.BooleanFalseText, out var b))
                {
                    typedValue = ArcDataGridCellValue.FromBoolean(b);
                    formattedText = FormatDisplay(col, in typedValue, culture);
                    errorMessage = null;
                    return true;
                }
                typedValue = ArcDataGridCellValue.Null;
                formattedText = string.Empty;
                errorMessage = $"'{trimmed}' is not a valid boolean value for {col.Title}.";
                return false;
            }

            case ArcDataGridColumnDataType.Date:
            {
                if ((!string.IsNullOrEmpty(col.FormatString)
                        && DateOnly.TryParseExact(trimmed, col.FormatString, culture, DateTimeStyles.AllowWhiteSpaces, out var d))
                    || DateOnly.TryParse(trimmed, culture, DateTimeStyles.AllowWhiteSpaces, out d)
                    || DateOnly.TryParse(trimmed, CultureInfo.InvariantCulture, DateTimeStyles.AllowWhiteSpaces, out d))
                {
                    typedValue = ArcDataGridCellValue.FromDate(d);
                    formattedText = FormatDisplay(col, in typedValue, culture);
                    errorMessage = null;
                    return true;
                }
                typedValue = ArcDataGridCellValue.Null;
                formattedText = string.Empty;
                errorMessage = $"'{trimmed}' is not a valid date for {col.Title}.";
                return false;
            }

            case ArcDataGridColumnDataType.DateTime:
            {
                if ((!string.IsNullOrEmpty(col.FormatString)
                        && DateTime.TryParseExact(trimmed, col.FormatString, culture, DateTimeStyles.AllowWhiteSpaces, out var dt))
                    || DateTime.TryParse(trimmed, culture, DateTimeStyles.AllowWhiteSpaces, out dt)
                    || DateTime.TryParse(trimmed, CultureInfo.InvariantCulture, DateTimeStyles.AllowWhiteSpaces, out dt))
                {
                    typedValue = ArcDataGridCellValue.FromDateTime(dt);
                    formattedText = FormatDisplay(col, in typedValue, culture);
                    errorMessage = null;
                    return true;
                }
                typedValue = ArcDataGridCellValue.Null;
                formattedText = string.Empty;
                errorMessage = $"'{trimmed}' is not a valid date/time for {col.Title}.";
                return false;
            }

            case ArcDataGridColumnDataType.Enum:
            {
                var options = col.EnumOptions;
                if (options is null || options.Count == 0)
                {
                    typedValue = ArcDataGridCellValue.FromText(trimmed);
                    formattedText = FormatDisplay(col, in typedValue, culture);
                    errorMessage = null;
                    return true;
                }

                for (var i = 0; i < options.Count; i++)
                {
                    var opt = options[i];
                    if (string.Equals(trimmed, opt.Value, StringComparison.OrdinalIgnoreCase)
                        || string.Equals(trimmed, opt.Label, StringComparison.OrdinalIgnoreCase))
                    {
                        typedValue = ArcDataGridCellValue.FromText(opt.Value);
                        formattedText = FormatDisplay(col, in typedValue, culture);
                        errorMessage = null;
                        return true;
                    }
                }

                typedValue = ArcDataGridCellValue.Null;
                formattedText = string.Empty;
                errorMessage = $"'{trimmed}' is not an allowed option for {col.Title}.";
                return false;
            }

            case ArcDataGridColumnDataType.Mask:
            {
                var mask = col.MaskPattern;
                if (string.IsNullOrEmpty(mask))
                {
                    typedValue = ArcDataGridCellValue.FromText(SanitizeSingleLine(trimmed));
                    formattedText = FormatDisplay(col, in typedValue, culture);
                    errorMessage = null;
                    return true;
                }

                if (TryApplyMask(mask, trimmed, out var masked))
                {
                    typedValue = ArcDataGridCellValue.FromText(masked);
                    formattedText = FormatDisplay(col, in typedValue, culture);
                    errorMessage = null;
                    return true;
                }

                typedValue = ArcDataGridCellValue.Null;
                formattedText = string.Empty;
                errorMessage = $"'{trimmed}' does not match required mask '{mask}' for {col.Title}.";
                return false;
            }

            case ArcDataGridColumnDataType.Custom:
            {
                if (col.ValueCodec is { } codec)
                {
                    if (codec.TryParse(trimmed, culture, out typedValue, out errorMessage))
                    {
                        formattedText = FormatDisplay(col, in typedValue, culture);
                        return true;
                    }
                    formattedText = string.Empty;
                    errorMessage ??= $"'{trimmed}' is invalid for {col.Title}.";
                    return false;
                }
                typedValue = ArcDataGridCellValue.FromText(trimmed);
                formattedText = FormatDisplay(col, in typedValue, culture);
                errorMessage = null;
                return true;
            }

            default:
                typedValue = ArcDataGridCellValue.FromText(trimmed);
                formattedText = FormatDisplay(col, in typedValue, culture);
                errorMessage = null;
                return true;
        }
    }

    public static string FormatDisplay(ArcDataGridColumn col, in ArcDataGridCellValue value, CultureInfo culture)
    {
        if (col.CustomFormatter is { } custom)
        {
            return custom(value) ?? string.Empty;
        }

        if (value.IsNull)
        {
            return string.Empty;
        }

        switch (col.DataType)
        {
            case ArcDataGridColumnDataType.WholeNumber:
                if (value.TryGetInt64(out var i64))
                {
                    return !string.IsNullOrEmpty(col.FormatString)
                        ? i64.ToString(col.FormatString, culture)
                        : i64.ToString(culture);
                }
                return value.ToInvariantString();

            case ArcDataGridColumnDataType.Number:
                if (value.TryGetDecimal(out var dec))
                {
                    if (!string.IsNullOrEmpty(col.FormatString))
                    {
                        return dec.ToString(col.FormatString, culture);
                    }
                    if (col.DecimalPlaces is { } dp && dp >= 0)
                    {
                        return dec.ToString($"F{dp}", culture);
                    }
                    return dec.ToString(culture);
                }
                return value.ToInvariantString();

            case ArcDataGridColumnDataType.Currency:
                if (value.TryGetDecimal(out var cur))
                {
                    if (!string.IsNullOrEmpty(col.FormatString))
                    {
                        return cur.ToString(col.FormatString, culture);
                    }
                    var dp = Math.Clamp(col.DecimalPlaces ?? 2, 0, 10);
                    var symbol = col.CurrencySymbol ?? "$";
                    var absFormatted = Math.Abs(cur).ToString($"N{dp}", culture);
                    return cur < 0m ? $"-{symbol}{absFormatted}" : $"{symbol}{absFormatted}";
                }
                return value.ToInvariantString();

            case ArcDataGridColumnDataType.Percent:
                if (value.TryGetDecimal(out var pct))
                {
                    var displayPct = col.PercentStoredAsRatio ? pct * 100m : pct;
                    if (!string.IsNullOrEmpty(col.FormatString))
                    {
                        return displayPct.ToString(col.FormatString, culture);
                    }
                    var dp = Math.Clamp(col.DecimalPlaces ?? 2, 0, 10);
                    return $"{displayPct.ToString($"F{dp}", culture)}%";
                }
                return value.ToInvariantString();

            case ArcDataGridColumnDataType.Boolean:
                if (value.TryGetBoolean(out var b))
                {
                    return b ? (col.BooleanTrueText ?? "True") : (col.BooleanFalseText ?? "False");
                }
                return value.ToInvariantString();

            case ArcDataGridColumnDataType.Date:
                if (value.TryGetDate(out var d))
                {
                    return d.ToString(string.IsNullOrEmpty(col.FormatString) ? "yyyy-MM-dd" : col.FormatString, culture);
                }
                return value.ToInvariantString();

            case ArcDataGridColumnDataType.DateTime:
                if (value.TryGetDateTime(out var dt))
                {
                    return dt.ToString(string.IsNullOrEmpty(col.FormatString) ? "yyyy-MM-dd HH:mm" : col.FormatString, culture);
                }
                return value.ToInvariantString();

            case ArcDataGridColumnDataType.Enum:
                if (value.TryGetText(out var code) && col.EnumOptions is { Count: > 0 } options)
                {
                    for (var i = 0; i < options.Count; i++)
                    {
                        if (string.Equals(options[i].Value, code, StringComparison.OrdinalIgnoreCase))
                        {
                            return options[i].Label;
                        }
                    }
                }
                return value.ToInvariantString();

            case ArcDataGridColumnDataType.Custom:
                if (col.ValueCodec is { } codec)
                {
                    return codec.FormatDisplay(in value, culture, col.FormatString);
                }
                return value.ToInvariantString();

            default:
                return value.ToInvariantString();
        }
    }

    public static string FormatForEdit(ArcDataGridColumn col, in ArcDataGridCellValue value, string fallbackText, CultureInfo culture)
    {
        if (value.IsNull)
        {
            return fallbackText;
        }

        switch (col.DataType)
        {
            case ArcDataGridColumnDataType.WholeNumber:
                return value.TryGetInt64(out var i64) ? i64.ToString(culture) : fallbackText;

            case ArcDataGridColumnDataType.Number:
                return value.TryGetDecimal(out var dec)
                    ? (col.DecimalPlaces is { } dp && dp >= 0 ? dec.ToString($"F{dp}", culture) : dec.ToString(culture))
                    : fallbackText;

            case ArcDataGridColumnDataType.Currency:
                return value.TryGetDecimal(out var cur)
                    ? cur.ToString($"F{Math.Clamp(col.DecimalPlaces ?? 2, 0, 10)}", culture)
                    : fallbackText;

            case ArcDataGridColumnDataType.Percent:
                if (value.TryGetDecimal(out var pct))
                {
                    var editPct = col.PercentStoredAsRatio ? pct * 100m : pct;
                    return editPct.ToString(culture);
                }
                return fallbackText;

            case ArcDataGridColumnDataType.Date:
                return value.TryGetDate(out var d)
                    ? d.ToString(string.IsNullOrEmpty(col.FormatString) ? "yyyy-MM-dd" : col.FormatString, culture)
                    : fallbackText;

            case ArcDataGridColumnDataType.DateTime:
                return value.TryGetDateTime(out var dt)
                    ? dt.ToString(string.IsNullOrEmpty(col.FormatString) ? "yyyy-MM-dd HH:mm" : col.FormatString, culture)
                    : fallbackText;

            case ArcDataGridColumnDataType.Enum:
                return value.TryGetText(out var code) ? code : fallbackText;

            case ArcDataGridColumnDataType.Custom:
                return col.ValueCodec is { } codec ? codec.FormatEdit(in value, culture) : fallbackText;

            default:
                return value.ToInvariantString();
        }
    }

    public static int CompareValues(
        ArcDataGridColumn col,
        in ArcDataGridCellValue leftTyped,
        string leftText,
        in ArcDataGridCellValue rightTyped,
        string rightText)
    {
        if (col.DataType is ArcDataGridColumnDataType.Text or ArcDataGridColumnDataType.Multiline)
        {
            if (col.Numeric
                && double.TryParse(leftText, NumberStyles.Float, CultureInfo.InvariantCulture, out var da)
                && double.TryParse(rightText, NumberStyles.Float, CultureInfo.InvariantCulture, out var db)
                && double.IsFinite(da)
                && double.IsFinite(db))
            {
                return da.CompareTo(db);
            }
            return string.Compare(leftText, rightText, StringComparison.OrdinalIgnoreCase);
        }

        if (leftTyped.IsNull && rightTyped.IsNull) return 0;
        if (leftTyped.IsNull) return -1;
        if (rightTyped.IsNull) return 1;

        switch (col.DataType)
        {
            case ArcDataGridColumnDataType.WholeNumber:
                if (leftTyped.TryGetInt64(out var ia) && rightTyped.TryGetInt64(out var ib))
                {
                    return ia.CompareTo(ib);
                }
                break;

            case ArcDataGridColumnDataType.Number:
            case ArcDataGridColumnDataType.Currency:
            case ArcDataGridColumnDataType.Percent:
                if (leftTyped.TryGetDecimal(out var ma) && rightTyped.TryGetDecimal(out var mb))
                {
                    return ma.CompareTo(mb);
                }
                break;

            case ArcDataGridColumnDataType.Boolean:
                if (leftTyped.TryGetBoolean(out var ba) && rightTyped.TryGetBoolean(out var bb))
                {
                    return ba.CompareTo(bb);
                }
                break;

            case ArcDataGridColumnDataType.Date:
                if (leftTyped.TryGetDate(out var dta) && rightTyped.TryGetDate(out var dtb))
                {
                    return dta.CompareTo(dtb);
                }
                break;

            case ArcDataGridColumnDataType.DateTime:
                if (leftTyped.TryGetDateTime(out var ta) && rightTyped.TryGetDateTime(out var tb))
                {
                    return ta.CompareTo(tb);
                }
                break;

            case ArcDataGridColumnDataType.Custom:
                if (col.ValueCodec is { } codec)
                {
                    return codec.Compare(in leftTyped, in rightTyped);
                }
                break;
        }

        return string.Compare(leftText, rightText, StringComparison.OrdinalIgnoreCase);
    }

    public static bool TryApplyMask(string mask, string input, out string formatted)
    {
        var sb = new StringBuilder(mask.Length);
        var inIdx = 0;

        for (var mIdx = 0; mIdx < mask.Length; mIdx++)
        {
            var token = mask[mIdx];
            if (token == '\\' && mIdx + 1 < mask.Length)
            {
                mIdx++;
                var escaped = mask[mIdx];
                if (inIdx < input.Length && input[inIdx] == escaped)
                {
                    inIdx++;
                }
                sb.Append(escaped);
                continue;
            }

            if (token is '0' or 'A' or 'a' or '*')
            {
                if (inIdx >= input.Length)
                {
                    formatted = string.Empty;
                    return false;
                }

                var ch = input[inIdx++];
                var matches = token switch
                {
                    '0' => char.IsAsciiDigit(ch),
                    'A' => char.IsLetter(ch),
                    'a' => char.IsLetter(ch),
                    '*' => char.IsLetterOrDigit(ch),
                    _ => false
                };

                if (!matches)
                {
                    formatted = string.Empty;
                    return false;
                }

                sb.Append(token == 'A' ? char.ToUpperInvariant(ch) : ch);
            }
            else
            {
                if (inIdx < input.Length && input[inIdx] == token)
                {
                    inIdx++;
                }
                sb.Append(token);
            }
        }

        if (inIdx != input.Length)
        {
            formatted = string.Empty;
            return false;
        }

        formatted = sb.ToString();
        return true;
    }

    private static string SanitizeSingleLine(string value)
    {
        var hasNewline = false;
        for (var i = 0; i < value.Length; i++)
        {
            if (value[i] is '\r' or '\n')
            {
                hasNewline = true;
                break;
            }
        }
        if (!hasNewline) return value;

        var sb = new StringBuilder(value.Length);
        for (var i = 0; i < value.Length; i++)
        {
            var ch = value[i];
            if (ch == '\r')
            {
                if (i + 1 < value.Length && value[i + 1] == '\n') i++;
                sb.Append(' ');
            }
            else if (ch == '\n')
            {
                sb.Append(' ');
            }
            else
            {
                sb.Append(ch);
            }
        }
        return sb.ToString();
    }

    private static string StripCurrencyDecorations(string raw, string? currencySymbol, out bool accountingNegative)
    {
        var s = raw.Trim();
        accountingNegative = false;
        if (s.Length >= 2 && s[0] == '(' && s[^1] == ')')
        {
            accountingNegative = true;
            s = s[1..^1].Trim();
        }

        if (!string.IsNullOrEmpty(currencySymbol))
        {
            s = s.Replace(currencySymbol, string.Empty, StringComparison.OrdinalIgnoreCase).Trim();
        }

        if (s.Length > 0 && s[0] is '$' or '¥' or '€' or '£')
        {
            s = s[1..].Trim();
        }
        else if (s.Length > 1 && s[0] is '-' or '+' && s[1] is '$' or '¥' or '€' or '£')
        {
            s = string.Concat(s.AsSpan(0, 1), s.AsSpan(2).Trim());
        }

        return s;
    }

    private static bool TryParseBoolean(string trimmed, string? trueText, string? falseText, out bool result)
    {
        if (!string.IsNullOrEmpty(trueText) && string.Equals(trimmed, trueText, StringComparison.OrdinalIgnoreCase))
        {
            result = true;
            return true;
        }
        if (!string.IsNullOrEmpty(falseText) && string.Equals(trimmed, falseText, StringComparison.OrdinalIgnoreCase))
        {
            result = false;
            return true;
        }

        if (trimmed.Equals("true", StringComparison.OrdinalIgnoreCase)
            || trimmed.Equals("1", StringComparison.Ordinal)
            || trimmed.Equals("yes", StringComparison.OrdinalIgnoreCase)
            || trimmed.Equals("y", StringComparison.OrdinalIgnoreCase)
            || trimmed.Equals("on", StringComparison.OrdinalIgnoreCase)
            || trimmed.Equals("☑", StringComparison.Ordinal))
        {
            result = true;
            return true;
        }

        if (trimmed.Equals("false", StringComparison.OrdinalIgnoreCase)
            || trimmed.Equals("0", StringComparison.Ordinal)
            || trimmed.Equals("no", StringComparison.OrdinalIgnoreCase)
            || trimmed.Equals("n", StringComparison.OrdinalIgnoreCase)
            || trimmed.Equals("off", StringComparison.OrdinalIgnoreCase)
            || trimmed.Equals("☐", StringComparison.Ordinal))
        {
            result = false;
            return true;
        }

        result = false;
        return false;
    }
}
