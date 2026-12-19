using System.Collections.ObjectModel;
using System.Globalization;
using System.Text;

namespace WowUI.Router;

/// <summary>
/// Immutable, case-insensitive lookup of extracted route path parameters (e.g. <c>:id</c>, <c>*slug</c>)
/// with zero-reflection typed parsing helpers safe for Native AOT.
/// </summary>
public sealed class RouteParameters
{
    /// <summary>Shared empty parameter collection.</summary>
    public static RouteParameters Empty { get; } = new(new Dictionary<string, string>(0, StringComparer.OrdinalIgnoreCase));

    private readonly Dictionary<string, string> _values;

    /// <summary>Creates a new immutable <see cref="RouteParameters"/> snapshot from <paramref name="values"/>.</summary>
    public RouteParameters(IReadOnlyDictionary<string, string>? values)
    {
        if (values is null || values.Count == 0)
        {
            _values = new Dictionary<string, string>(0, StringComparer.OrdinalIgnoreCase);
            return;
        }

        _values = new Dictionary<string, string>(values.Count, StringComparer.OrdinalIgnoreCase);
        foreach (var kv in values)
        {
            _values[kv.Key] = kv.Value;
        }
    }

    internal RouteParameters(Dictionary<string, string> ownedValues)
    {
        _values = ownedValues;
    }

    /// <summary>Number of extracted parameters.</summary>
    public int Count => _values.Count;

    /// <summary>All parameter names present in this snapshot.</summary>
    public IReadOnlyCollection<string> Keys => _values.Keys;

    /// <summary>Gets the raw string value for <paramref name="name"/>, or <see langword="null"/> when absent.</summary>
    public string? this[string name]
        => !string.IsNullOrEmpty(name) && _values.TryGetValue(name, out var value) ? value : null;

    /// <summary>Returns <see langword="true"/> when <paramref name="name"/> exists.</summary>
    public bool ContainsKey(string name) => !string.IsNullOrEmpty(name) && _values.ContainsKey(name);

    /// <summary>Attempts to retrieve the string value for <paramref name="name"/>.</summary>
    public bool TryGetString(string name, out string value)
    {
        if (!string.IsNullOrEmpty(name) && _values.TryGetValue(name, out var found))
        {
            value = found;
            return true;
        }

        value = string.Empty;
        return false;
    }

    /// <summary>Returns the string value for <paramref name="name"/>, or <paramref name="defaultValue"/> when absent.</summary>
    public string GetString(string name, string defaultValue = "")
        => TryGetString(name, out var value) ? value : defaultValue;

    /// <summary>Attempts to parse <paramref name="name"/> as an invariant <see cref="int"/>.</summary>
    public bool TryGetInt32(string name, out int value)
    {
        if (TryGetString(name, out var raw) && int.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out value))
        {
            return true;
        }

        value = 0;
        return false;
    }

    /// <summary>Returns the parsed <see cref="int"/> for <paramref name="name"/>, or <paramref name="defaultValue"/> when absent or invalid.</summary>
    public int GetInt32(string name, int defaultValue = 0)
        => TryGetInt32(name, out var value) ? value : defaultValue;

    /// <summary>Attempts to parse <paramref name="name"/> as an invariant <see cref="long"/>.</summary>
    public bool TryGetInt64(string name, out long value)
    {
        if (TryGetString(name, out var raw) && long.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out value))
        {
            return true;
        }

        value = 0;
        return false;
    }

    /// <summary>Attempts to parse <paramref name="name"/> as a <see cref="Guid"/>.</summary>
    public bool TryGetGuid(string name, out Guid value)
    {
        if (TryGetString(name, out var raw) && Guid.TryParse(raw, out value))
        {
            return true;
        }

        value = Guid.Empty;
        return false;
    }

    /// <summary>Attempts to parse <paramref name="name"/> as a <see cref="bool"/>.</summary>
    public bool TryGetBool(string name, out bool value)
    {
        if (TryGetString(name, out var raw) && bool.TryParse(raw, out value))
        {
            return true;
        }

        value = false;
        return false;
    }

    /// <summary>Attempts to parse <paramref name="name"/> as an enum of type <typeparamref name="TEnum"/> without reflection.</summary>
    public bool TryGetEnum<TEnum>(string name, out TEnum value, bool ignoreCase = true)
        where TEnum : struct, Enum
    {
        if (TryGetString(name, out var raw) && Enum.TryParse(raw, ignoreCase, out value))
        {
            return true;
        }

        value = default;
        return false;
    }

    /// <summary>Returns a read-only dictionary view of all extracted parameters.</summary>
    public IReadOnlyDictionary<string, string> AsDictionary() => new ReadOnlyDictionary<string, string>(_values);

    /// <summary>Compares two parameter collections for value equality (case-insensitive keys, ordinal values).</summary>
    public bool ValuesEqual(RouteParameters? other)
    {
        if (ReferenceEquals(this, other)) return true;
        if (other is null || _values.Count != other._values.Count) return false;
        foreach (var kv in _values)
        {
            if (!other._values.TryGetValue(kv.Key, out var otherVal)
                || !string.Equals(kv.Value, otherVal, StringComparison.Ordinal))
            {
                return false;
            }
        }
        return true;
    }
}

/// <summary>
/// Immutable, case-insensitive lookup of decoded URL query parameters supporting both single and repeated keys
/// (for example <c>?page=2&amp;tag=ui&amp;tag=aot</c>).
/// </summary>
public sealed class RouteQuery
{
    /// <summary>Shared empty query parameter collection.</summary>
    public static RouteQuery Empty { get; } = new(new Dictionary<string, string[]>(0, StringComparer.OrdinalIgnoreCase));

    private readonly Dictionary<string, string[]> _values;

    private RouteQuery(Dictionary<string, string[]> values)
    {
        _values = values;
    }

    /// <summary>Number of distinct query keys.</summary>
    public int Count => _values.Count;

    /// <summary>All query keys present in this snapshot.</summary>
    public IReadOnlyCollection<string> Keys => _values.Keys;

    /// <summary>Gets the first decoded value for <paramref name="key"/>, or <see langword="null"/> when absent.</summary>
    public string? this[string key]
        => !string.IsNullOrEmpty(key) && _values.TryGetValue(key, out var list) && list.Length > 0 ? list[0] : null;

    /// <summary>Returns <see langword="true"/> when <paramref name="key"/> exists in the query string.</summary>
    public bool ContainsKey(string key) => !string.IsNullOrEmpty(key) && _values.ContainsKey(key);

    /// <summary>Attempts to retrieve the first decoded value for <paramref name="key"/>.</summary>
    public bool TryGet(string key, out string value)
    {
        if (!string.IsNullOrEmpty(key) && _values.TryGetValue(key, out var list) && list.Length > 0)
        {
            value = list[0];
            return true;
        }

        value = string.Empty;
        return false;
    }

    /// <summary>Returns the first decoded value for <paramref name="key"/>, or <paramref name="defaultValue"/> when absent.</summary>
    public string GetString(string key, string defaultValue = "")
        => TryGet(key, out var value) ? value : defaultValue;

    /// <summary>Returns all decoded values associated with <paramref name="key"/> (empty when absent).</summary>
    public IReadOnlyList<string> GetValues(string key)
        => !string.IsNullOrEmpty(key) && _values.TryGetValue(key, out var list) ? list : Array.Empty<string>();

    /// <summary>Attempts to parse the first value of <paramref name="key"/> as an invariant <see cref="int"/>.</summary>
    public bool TryGetInt32(string key, out int value)
    {
        if (TryGet(key, out var raw) && int.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out value))
        {
            return true;
        }

        value = 0;
        return false;
    }

    /// <summary>Attempts to parse the first value of <paramref name="key"/> as a <see cref="bool"/>.</summary>
    public bool TryGetBool(string key, out bool value)
    {
        if (TryGet(key, out var raw) && bool.TryParse(raw, out value))
        {
            return true;
        }

        value = false;
        return false;
    }

    /// <summary>Parses a query string (with or without leading <c>?</c>) into an immutable <see cref="RouteQuery"/>.</summary>
    public static RouteQuery Parse(string? queryString)
    {
        if (string.IsNullOrWhiteSpace(queryString))
        {
            return Empty;
        }

        var span = queryString.AsSpan().Trim();
        if (span.Length > 0 && span[0] == '?')
        {
            span = span[1..];
        }
        if (span.IsEmpty)
        {
            return Empty;
        }

        var temp = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
        var start = 0;
        while (start <= span.Length)
        {
            var amp = span[start..].IndexOf('&');
            var part = amp >= 0 ? span.Slice(start, amp) : span[start..];
            if (!part.IsEmpty)
            {
                var eq = part.IndexOf('=');
                var rawKey = eq >= 0 ? part[..eq] : part;
                var rawVal = eq >= 0 ? part[(eq + 1)..] : ReadOnlySpan<char>.Empty;
                var key = DecodeQueryComponent(rawKey);
                if (key.Length > 0)
                {
                    var val = DecodeQueryComponent(rawVal);
                    if (!temp.TryGetValue(key, out var list))
                    {
                        list = new List<string>(2);
                        temp[key] = list;
                    }
                    list.Add(val);
                }
            }

            if (amp < 0)
            {
                break;
            }
            start += amp + 1;
        }

        if (temp.Count == 0)
        {
            return Empty;
        }

        var finalized = new Dictionary<string, string[]>(temp.Count, StringComparer.OrdinalIgnoreCase);
        foreach (var kv in temp)
        {
            finalized[kv.Key] = kv.Value.ToArray();
        }
        return new RouteQuery(finalized);
    }

    /// <summary>Formats a dictionary of query key-value pairs into an encoded query string (without leading <c>?</c>).</summary>
    public static string Format(IReadOnlyDictionary<string, string>? query)
    {
        if (query is null || query.Count == 0)
        {
            return string.Empty;
        }

        var sb = new StringBuilder();
        var first = true;
        foreach (var kv in query)
        {
            if (string.IsNullOrEmpty(kv.Key)) continue;
            if (!first) sb.Append('&');
            first = false;
            sb.Append(Uri.EscapeDataString(kv.Key));
            sb.Append('=');
            sb.Append(Uri.EscapeDataString(kv.Value ?? string.Empty));
        }
        return sb.ToString();
    }

    private static string DecodeQueryComponent(ReadOnlySpan<char> raw)
    {
        if (raw.IsEmpty)
        {
            return string.Empty;
        }

        var str = raw.ToString().Replace('+', ' ');
        try
        {
            return Uri.UnescapeDataString(str);
        }
        catch (UriFormatException)
        {
            return str;
        }
    }
}

/// <summary>
/// Normalized immutable application route location consisting of <see cref="Path"/>, decoded <see cref="Query"/>,
/// and optional <see cref="Hash"/> fragment.
/// </summary>
public sealed record RouteLocation
{
    /// <summary>Root application location (<c>"/"</c>).</summary>
    public static RouteLocation Root { get; } = new("/", string.Empty, string.Empty, RouteQuery.Empty);

    private RouteLocation(string path, string queryString, string hash, RouteQuery query)
    {
        Path = path;
        QueryString = queryString;
        Hash = hash;
        Query = query;
    }

    /// <summary>Normalized path starting with <c>'/'</c> (trailing slash removed except for root <c>"/"</c>).</summary>
    public string Path { get; }

    /// <summary>Raw query string without leading <c>'?'</c>.</summary>
    public string QueryString { get; }

    /// <summary>Fragment identifier without leading <c>'#'</c>.</summary>
    public string Hash { get; }

    /// <summary>Decoded query parameter collection.</summary>
    public RouteQuery Query { get; }

    /// <summary>Canonical full URL string (<c>Path[?QueryString][#Hash]</c>).</summary>
    public string FullPath
    {
        get
        {
            if (QueryString.Length == 0 && Hash.Length == 0)
            {
                return Path;
            }

            var sb = new StringBuilder(Path.Length + QueryString.Length + Hash.Length + 2);
            sb.Append(Path);
            if (QueryString.Length > 0)
            {
                sb.Append('?').Append(QueryString);
            }
            if (Hash.Length > 0)
            {
                sb.Append('#').Append(Hash);
            }
            return sb.ToString();
        }
    }

    /// <summary>Parses a relative or absolute-path route URL into a normalized <see cref="RouteLocation"/>.</summary>
    public static RouteLocation Parse(string? rawUrl)
    {
        if (string.IsNullOrWhiteSpace(rawUrl))
        {
            return Root;
        }

        var trimmed = rawUrl.Trim();
        var hashIndex = trimmed.IndexOf('#', StringComparison.Ordinal);
        var hash = string.Empty;
        if (hashIndex >= 0)
        {
            hash = trimmed[(hashIndex + 1)..];
            trimmed = trimmed[..hashIndex];
        }

        var queryIndex = trimmed.IndexOf('?', StringComparison.Ordinal);
        var queryString = string.Empty;
        if (queryIndex >= 0)
        {
            queryString = trimmed[(queryIndex + 1)..];
            trimmed = trimmed[..queryIndex];
        }

        var normalizedPath = NormalizePath(trimmed);
        var query = RouteQuery.Parse(queryString);
        return new RouteLocation(normalizedPath, queryString, hash, query);
    }

    /// <summary>Normalizes a route path so it always starts with <c>'/'</c>, collapses duplicate slashes, and strips trailing slashes (except <c>"/"</c>).</summary>
    public static string NormalizePath(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return "/";
        }

        var trimmed = path.Trim();
        var sb = new StringBuilder(trimmed.Length + 1);
        var prevSlash = false;
        for (var i = 0; i < trimmed.Length; i++)
        {
            var ch = trimmed[i];
            if (ch == '\\') ch = '/';
            if (ch == '/')
            {
                if (!prevSlash)
                {
                    sb.Append('/');
                    prevSlash = true;
                }
            }
            else
            {
                if (sb.Length == 0)
                {
                    sb.Append('/');
                }
                sb.Append(ch);
                prevSlash = false;
            }
        }

        if (sb.Length == 0)
        {
            return "/";
        }

        if (sb.Length > 1 && sb[^1] == '/')
        {
            sb.Length--;
        }

        return sb.ToString();
    }

    /// <summary>Combines a parent route pattern and a child relative pattern into a normalized pattern string.</summary>
    public static string CombinePatterns(string parentPattern, string childPattern)
    {
        var p = NormalizePath(parentPattern);
        var c = childPattern?.Trim() ?? string.Empty;
        if (c.Length == 0 || c == "/")
        {
            return p;
        }

        if (c[0] == '/')
        {
            return NormalizePath(c);
        }

        return p == "/" ? NormalizePath("/" + c) : NormalizePath(p + "/" + c);
    }

    /// <inheritdoc />
    public bool Equals(RouteLocation? other)
        => other is not null
        && string.Equals(Path, other.Path, StringComparison.Ordinal)
        && string.Equals(QueryString, other.QueryString, StringComparison.Ordinal)
        && string.Equals(Hash, other.Hash, StringComparison.Ordinal);

    /// <inheritdoc />
    public override int GetHashCode()
        => HashCode.Combine(
            StringComparer.Ordinal.GetHashCode(Path),
            StringComparer.Ordinal.GetHashCode(QueryString),
            StringComparer.Ordinal.GetHashCode(Hash));

    /// <inheritdoc />
    public override string ToString() => FullPath;
}

/// <summary>One matched route segment in a nested layout hierarchy (outermost layout at index 0, leaf page last).</summary>
public sealed record MatchedRouteSegment(
    RouteDefinition Route,
    string MatchedPath,
    RouteParameters Params);

/// <summary>Complete match result produced by <see cref="RouteTable.Match(RouteLocation)"/>.</summary>
public sealed record RouteMatch(
    RouteLocation Location,
    IReadOnlyList<MatchedRouteSegment> MatchedChain,
    RouteParameters Params,
    bool IsNotFound,
    string? RedirectTo = null)
{
    /// <summary>Leaf matched segment (deepest route in <see cref="MatchedChain"/>), or <see langword="null"/> when unmatched.</summary>
    public MatchedRouteSegment? Leaf => MatchedChain.Count > 0 ? MatchedChain[^1] : null;
}
