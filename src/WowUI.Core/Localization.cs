using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace WowUI.Core;

/// <summary>
/// Read-only lookup source for localized message templates keyed by BCP-47 culture tag and message key.
/// Implementations must be Native AOT safe (zero runtime reflection).
/// </summary>
public interface ILocalizationCatalog
{
    /// <summary>
    /// Attempts to look up a localized message template for the exact <paramref name="culture"/> tag and <paramref name="key"/>.
    /// Fallback culture traversal is performed by the caller (see <see cref="CultureDirectionHelper.EnumerateFallbackCultures"/>).
    /// </summary>
    bool TryGetString(string culture, string key, out string value);
}

/// <summary>
/// Source-generated <see cref="JsonSerializerContext"/> for Native AOT safe deserialization of JSON localization catalogs.
/// </summary>
[JsonSourceGenerationOptions(ReadCommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true)]
[JsonSerializable(typeof(Dictionary<string, Dictionary<string, string>>), TypeInfoPropertyName = "CultureCatalogMap")]
[JsonSerializable(typeof(Dictionary<string, string>), TypeInfoPropertyName = "StringCatalog")]
public sealed partial class LocalizationJsonContext : JsonSerializerContext;

/// <summary>
/// Thread-safe, zero-reflection in-memory <see cref="ILocalizationCatalog"/> supporting fluent key registration
/// and Native AOT safe JSON catalog loading via <see cref="LocalizationJsonContext"/>.
/// </summary>
public sealed class DictionaryLocalizationCatalog : ILocalizationCatalog
{
    private readonly Lock _sync = new();
    private readonly Dictionary<string, Dictionary<string, string>> _cultures = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Snapshot of normalized culture tags currently populated in this catalog.</summary>
    public IReadOnlyList<string> Cultures
    {
        get
        {
            lock (_sync)
            {
                if (_cultures.Count == 0)
                {
                    return Array.Empty<string>();
                }

                var result = new string[_cultures.Count];
                _cultures.Keys.CopyTo(result, 0);
                return result;
            }
        }
    }

    /// <summary>Registers or overwrites a single localized message template for <paramref name="culture"/> and <paramref name="key"/>.</summary>
    public DictionaryLocalizationCatalog Add(string culture, string key, string value)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(culture);
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        ArgumentNullException.ThrowIfNull(value);

        var normalized = CultureDirectionHelper.NormalizeCultureTag(culture);
        lock (_sync)
        {
            var table = GetOrCreateCultureTableLocked(normalized);
            table[key] = value;
        }
        return this;
    }

    /// <summary>Registers or overwrites a batch of message templates for <paramref name="culture"/>.</summary>
    public DictionaryLocalizationCatalog AddCulture(string culture, IReadOnlyDictionary<string, string> entries)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(culture);
        ArgumentNullException.ThrowIfNull(entries);

        var normalized = CultureDirectionHelper.NormalizeCultureTag(culture);
        lock (_sync)
        {
            var table = GetOrCreateCultureTableLocked(normalized);
            foreach (var entry in entries)
            {
                if (!string.IsNullOrWhiteSpace(entry.Key) && entry.Value is not null)
                {
                    table[entry.Key] = entry.Value;
                }
            }
        }
        return this;
    }

    /// <summary>
    /// Deserializes a multi-culture JSON object (<c>{ "en-US": { "key": "value" }, "ar-SA": { ... } }</c>)
    /// using source-generated <see cref="LocalizationJsonContext"/> and merges all entries into this catalog.
    /// </summary>
    public DictionaryLocalizationCatalog AddFromJson(string json)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(json);

        var parsed = JsonSerializer.Deserialize(json, LocalizationJsonContext.Default.CultureCatalogMap);
        if (parsed is null || parsed.Count == 0)
        {
            return this;
        }

        lock (_sync)
        {
            foreach (var cultureEntry in parsed)
            {
                if (string.IsNullOrWhiteSpace(cultureEntry.Key) || cultureEntry.Value is null)
                {
                    continue;
                }

                var normalized = CultureDirectionHelper.NormalizeCultureTag(cultureEntry.Key);
                var table = GetOrCreateCultureTableLocked(normalized);
                foreach (var kv in cultureEntry.Value)
                {
                    if (!string.IsNullOrWhiteSpace(kv.Key) && kv.Value is not null)
                    {
                        table[kv.Key] = kv.Value;
                    }
                }
            }
        }
        return this;
    }

    /// <summary>
    /// Deserializes a single-culture JSON string map (<c>{ "key": "value" }</c>) using source-generated
    /// <see cref="LocalizationJsonContext"/> and merges all entries under <paramref name="culture"/>.
    /// </summary>
    public DictionaryLocalizationCatalog AddCultureFromJson(string culture, string json)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(culture);
        ArgumentException.ThrowIfNullOrWhiteSpace(json);

        var parsed = JsonSerializer.Deserialize(json, LocalizationJsonContext.Default.StringCatalog);
        if (parsed is null || parsed.Count == 0)
        {
            return this;
        }

        return AddCulture(culture, parsed);
    }

    /// <inheritdoc />
    public bool TryGetString(string culture, string key, out string value)
    {
        if (string.IsNullOrWhiteSpace(culture) || string.IsNullOrEmpty(key))
        {
            value = string.Empty;
            return false;
        }

        var normalized = CultureDirectionHelper.NormalizeCultureTag(culture);
        lock (_sync)
        {
            if (_cultures.TryGetValue(normalized, out var table) && table.TryGetValue(key, out var found))
            {
                value = found;
                return true;
            }
        }

        value = string.Empty;
        return false;
    }

    private Dictionary<string, string> GetOrCreateCultureTableLocked(string normalizedCulture)
    {
        if (!_cultures.TryGetValue(normalizedCulture, out var table))
        {
            table = new Dictionary<string, string>(StringComparer.Ordinal);
            _cultures[normalizedCulture] = table;
        }
        return table;
    }
}

/// <summary>
/// Zero-reflection BCP-47 culture helpers for RTL layout direction detection and fallback chain resolution.
/// </summary>
public static class CultureDirectionHelper
{
    /// <summary>
    /// Returns <see langword="true"/> when <paramref name="bcp47"/> designates a right-to-left language
    /// (<c>ar</c>, <c>he</c>, <c>iw</c>, <c>fa</c>, <c>ur</c>, <c>ps</c>, <c>sd</c>, <c>ug</c>, <c>yi</c>,
    /// <c>dv</c>, <c>ckb</c>, <c>syr</c>) or carries an <c>-Arab</c> / <c>-Hebr</c> script subtag.
    /// Allocates zero heap memory.
    /// </summary>
    public static bool IsRtlCulture(ReadOnlySpan<char> bcp47)
    {
        var span = bcp47.Trim();
        if (span.IsEmpty)
        {
            return false;
        }

        var sep = span.IndexOfAny('-', '_');
        var primary = sep >= 0 ? span[..sep] : span;

        if (IsRtlPrimaryLanguage(primary))
        {
            return true;
        }

        if (sep < 0)
        {
            return false;
        }

        var remaining = span[(sep + 1)..];
        while (!remaining.IsEmpty)
        {
            var nextSep = remaining.IndexOfAny('-', '_');
            var subtag = nextSep >= 0 ? remaining[..nextSep] : remaining;
            if (subtag.Length == 4
                && (subtag.Equals("Arab", StringComparison.OrdinalIgnoreCase)
                    || subtag.Equals("Hebr", StringComparison.OrdinalIgnoreCase)))
            {
                return true;
            }

            if (nextSep < 0)
            {
                break;
            }

            remaining = remaining[(nextSep + 1)..];
        }

        return false;
    }

    /// <summary>Resolves <see cref="LayoutDirection.Rtl"/> or <see cref="LayoutDirection.Ltr"/> for a BCP-47 <paramref name="culture"/> tag.</summary>
    public static LayoutDirection GetDirection(string? culture)
        => culture is not null && IsRtlCulture(culture.AsSpan())
            ? LayoutDirection.Rtl
            : LayoutDirection.Ltr;

    /// <summary>
    /// Normalizes a BCP-47 or POSIX culture tag by trimming surrounding whitespace and converting <c>'_'</c> separators to <c>'-'</c>.
    /// Returns <see cref="string.Empty"/> for <see langword="null"/> or whitespace input.
    /// </summary>
    public static string NormalizeCultureTag(string? culture)
    {
        if (string.IsNullOrWhiteSpace(culture))
        {
            return string.Empty;
        }

        var span = culture.AsSpan().Trim();
        if (span.Length == culture.Length && !span.Contains('_'))
        {
            return culture;
        }

        return string.Create(span.Length, culture, static (dst, src) =>
        {
            var trimmed = src.AsSpan().Trim();
            for (var i = 0; i < trimmed.Length; i++)
            {
                dst[i] = trimmed[i] == '_' ? '-' : trimmed[i];
            }
        });
    }

    /// <summary>
    /// Enumerates distinct BCP-47 fallback culture tags from most specific to most general
    /// (for example <c>"zh-Hans-CN"</c> -> <c>"zh-Hans"</c> -> <c>"zh"</c> -> <paramref name="fallbackCulture"/> chain).
    /// </summary>
    public static IEnumerable<string> EnumerateFallbackCultures(string? culture, string? fallbackCulture = null)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var candidate in EnumerateChain(culture))
        {
            if (seen.Add(candidate))
            {
                yield return candidate;
            }
        }

        foreach (var candidate in EnumerateChain(fallbackCulture))
        {
            if (seen.Add(candidate))
            {
                yield return candidate;
            }
        }
    }

    private static IEnumerable<string> EnumerateChain(string? culture)
    {
        var current = NormalizeCultureTag(culture);
        while (current.Length > 0)
        {
            if (current[^1] != '-')
            {
                yield return current;
            }

            var lastDash = current.LastIndexOf('-');
            if (lastDash <= 0)
            {
                break;
            }

            current = current[..lastDash];
        }
    }

    private static bool IsRtlPrimaryLanguage(ReadOnlySpan<char> primary)
    {
        if (primary.Length == 2)
        {
            return primary.Equals("ar", StringComparison.OrdinalIgnoreCase)
                || primary.Equals("he", StringComparison.OrdinalIgnoreCase)
                || primary.Equals("iw", StringComparison.OrdinalIgnoreCase)
                || primary.Equals("fa", StringComparison.OrdinalIgnoreCase)
                || primary.Equals("ur", StringComparison.OrdinalIgnoreCase)
                || primary.Equals("ps", StringComparison.OrdinalIgnoreCase)
                || primary.Equals("sd", StringComparison.OrdinalIgnoreCase)
                || primary.Equals("ug", StringComparison.OrdinalIgnoreCase)
                || primary.Equals("yi", StringComparison.OrdinalIgnoreCase)
                || primary.Equals("dv", StringComparison.OrdinalIgnoreCase);
        }

        if (primary.Length == 3)
        {
            return primary.Equals("ckb", StringComparison.OrdinalIgnoreCase)
                || primary.Equals("syr", StringComparison.OrdinalIgnoreCase);
        }

        return false;
    }
}

/// <summary>
/// Zero-reflection message template formatter supporting named (<c>{name}</c>), positional (<c>{0}</c>),
/// escaped braces (<c>{{</c>/<c>}}</c>), and pipe-delimited cardinal plural forms (<c>"zero|one|other"</c> or <c>"one|other"</c>).
/// </summary>
public static class LocalizationFormatter
{
    /// <summary>Replaces named (<c>{name}</c>) and positional (<c>{0}</c>) placeholders in <paramref name="template"/> using <paramref name="args"/>.</summary>
    public static string Format(string template, params ReadOnlySpan<(string Name, string Value)> args)
    {
        ArgumentNullException.ThrowIfNull(template);
        if (template.Length == 0 || template.AsSpan().IndexOfAny('{', '}') < 0)
        {
            return template;
        }

        return FormatSpan(template.AsSpan(), args);
    }

    /// <summary>Replaces a single named string placeholder in <paramref name="template"/>.</summary>
    public static string Format(string template, string name, string value)
    {
        ArgumentNullException.ThrowIfNull(template);
        ArgumentNullException.ThrowIfNull(name);
        if (template.Length == 0 || template.AsSpan().IndexOfAny('{', '}') < 0)
        {
            return template;
        }

        ReadOnlySpan<(string Name, string Value)> singleArg = [(name, value ?? string.Empty)];
        return FormatSpan(template.AsSpan(), singleArg);
    }

    /// <summary>Replaces a single named integer placeholder in <paramref name="template"/> using invariant formatting.</summary>
    public static string Format(string template, string name, int value)
        => Format(template, name, value.ToString(CultureInfo.InvariantCulture));

    /// <summary>Replaces a single named 64-bit integer placeholder in <paramref name="template"/> using invariant formatting.</summary>
    public static string Format(string template, string name, long value)
        => Format(template, name, value.ToString(CultureInfo.InvariantCulture));

    /// <summary>
    /// Selects a cardinal plural form from a pipe-delimited <paramref name="template"/> (<c>"zero|one|other"</c>,
    /// <c>"one|other"</c>, or a single invariant form) and substitutes <c>{count}</c> / <c>{0}</c>.
    /// </summary>
    public static string FormatPlural(string template, long count)
    {
        ArgumentNullException.ThrowIfNull(template);
        var form = SelectPluralForm(template.AsSpan(), count);
        if (form.IndexOfAny('{', '}') < 0)
        {
            return form.Length == template.Length ? template : form.ToString();
        }

        var countText = count.ToString(CultureInfo.InvariantCulture);
        ReadOnlySpan<(string Name, string Value)> singleArg = [("count", countText)];
        return FormatSpan(form, singleArg);
    }

    /// <summary>
    /// Selects a cardinal plural form from a pipe-delimited <paramref name="template"/> and substitutes
    /// <c>{count}</c> alongside any additional named or positional <paramref name="args"/>.
    /// </summary>
    public static string FormatPlural(string template, long count, params ReadOnlySpan<(string Name, string Value)> args)
    {
        ArgumentNullException.ThrowIfNull(template);
        if (args.IsEmpty)
        {
            return FormatPlural(template, count);
        }

        var form = SelectPluralForm(template.AsSpan(), count);
        if (form.IndexOfAny('{', '}') < 0)
        {
            return form.Length == template.Length ? template : form.ToString();
        }

        var hasCount = false;
        for (var i = 0; i < args.Length; i++)
        {
            if (string.Equals(args[i].Name, "count", StringComparison.Ordinal))
            {
                hasCount = true;
                break;
            }
        }

        if (hasCount)
        {
            return FormatSpan(form, args);
        }

        var combined = new (string Name, string Value)[args.Length + 1];
        args.CopyTo(combined);
        combined[args.Length] = ("count", count.ToString(CultureInfo.InvariantCulture));
        return FormatSpan(form, combined);
    }

    private static ReadOnlySpan<char> SelectPluralForm(ReadOnlySpan<char> template, long count)
    {
        var firstPipe = template.IndexOf('|');
        if (firstPipe < 0)
        {
            return template;
        }

        var afterFirst = template[(firstPipe + 1)..];
        var secondPipe = afterFirst.IndexOf('|');
        if (secondPipe < 0)
        {
            // Two-form shorthand: "one|other"
            return count == 1 ? template[..firstPipe] : afterFirst;
        }

        // Three-form cardinal: "zero|one|other"
        if (count == 0)
        {
            return template[..firstPipe];
        }
        if (count == 1)
        {
            return afterFirst[..secondPipe];
        }
        return afterFirst[(secondPipe + 1)..];
    }

    private static string FormatSpan(ReadOnlySpan<char> span, ReadOnlySpan<(string Name, string Value)> args)
    {
        var sb = new StringBuilder(span.Length + 16);
        var i = 0;
        while (i < span.Length)
        {
            var ch = span[i];
            if (ch == '{')
            {
                if (i + 1 < span.Length && span[i + 1] == '{')
                {
                    sb.Append('{');
                    i += 2;
                    continue;
                }

                var close = span[(i + 1)..].IndexOf('}');
                if (close < 0)
                {
                    sb.Append(span[i..]);
                    break;
                }

                var token = span.Slice(i + 1, close);
                if (token.Length > 0 && TryResolveArgument(token, args, out var resolved))
                {
                    sb.Append(resolved);
                }
                else
                {
                    sb.Append(span.Slice(i, close + 2));
                }

                i += close + 2;
            }
            else if (ch == '}')
            {
                if (i + 1 < span.Length && span[i + 1] == '}')
                {
                    sb.Append('}');
                    i += 2;
                }
                else
                {
                    sb.Append('}');
                    i++;
                }
            }
            else
            {
                var nextBrace = span[i..].IndexOfAny('{', '}');
                if (nextBrace < 0)
                {
                    sb.Append(span[i..]);
                    break;
                }

                sb.Append(span.Slice(i, nextBrace));
                i += nextBrace;
            }
        }

        return sb.ToString();
    }

    private static bool TryResolveArgument(
        ReadOnlySpan<char> token,
        ReadOnlySpan<(string Name, string Value)> args,
        out string value)
    {
        for (var i = 0; i < args.Length; i++)
        {
            if (args[i].Name is { } name && name.AsSpan().Equals(token, StringComparison.Ordinal))
            {
                value = args[i].Value ?? string.Empty;
                return true;
            }
        }

        if (int.TryParse(token, NumberStyles.None, CultureInfo.InvariantCulture, out var index)
            && (uint)index < (uint)args.Length)
        {
            value = args[index].Value ?? string.Empty;
            return true;
        }

        value = string.Empty;
        return false;
    }
}
