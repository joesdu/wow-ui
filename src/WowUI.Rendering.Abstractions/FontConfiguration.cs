namespace WowUI.Rendering.Abstractions;

/// <summary>Script categories covered by a registered font face, used for script-aware fallback routing and lazy loading.</summary>
[Flags]
public enum FontScriptCoverage : byte
{
    None = 0,
    Latin = 1 << 0,
    Cjk = 1 << 1,
    Monospace = 1 << 2,
    Symbol = 1 << 3,
    All = Latin | Cjk | Monospace | Symbol
}

/// <summary>
/// Configurable font registration descriptor supporting both disk font files and in-memory font byte buffers,
/// as well as eager or lazy/on-demand registration (e.g. deferring ~19MB CJK fonts until CJK glyphs are needed).
/// </summary>
public sealed record FontRegistration(
    string FamilyAlias,
    string? FilePath = null,
    ReadOnlyMemory<byte> FontData = default,
    bool LazyLoad = false,
    FontScriptCoverage ScriptCoverage = FontScriptCoverage.Latin,
    int Weight = 400,
    TextFontStyle Style = TextFontStyle.Normal)
{
    /// <summary>Stable deduplication key for this registration.</summary>
    public string DeduplicationKey => !string.IsNullOrWhiteSpace(FilePath)
        ? $"{FamilyAlias}|{FilePath}"
        : $"{FamilyAlias}|mem:{FontData.Length}|{Weight}|{(byte)Style}|{(byte)ScriptCoverage}";
}

/// <summary>
/// Configuration for backend font registration, fallback chain ordering, and lazy CJK loading.
/// </summary>
public sealed class FontRegistryOptions
{
    public const string DefaultSansFamily = "WowUISans";
    public const string DefaultCjkFamily = "WowUICjk";
    public const string DefaultMonoFamily = "WowUIMono";

    private static readonly string[] DefaultFallbackList = [DefaultSansFamily, DefaultCjkFamily, DefaultMonoFamily];

    /// <summary>Default configuration: eager system Latin + Mono fonts, lazy on-demand CJK font registration.</summary>
    public static FontRegistryOptions Default { get; } = new();

    /// <summary>Eager configuration: loads all system fonts including CJK during backend attach (baseline comparison for TD-15).</summary>
    public static FontRegistryOptions EagerSystemFonts { get; } = new() { LazyLoadCjkFonts = false };

    /// <summary>Primary sans-serif family alias used when no font family is specified.</summary>
    public string PrimaryFamily { get; init; } = DefaultSansFamily;

    /// <summary>Ordered default font fallback chain searched when resolving families and script coverage.</summary>
    public IReadOnlyList<string> DefaultFallbackChain { get; init; } = DefaultFallbackList;

    /// <summary>
    /// When true, large system CJK font files (e.g. Microsoft YaHei ~19 MB) are queued and registered on demand
    /// only when CJK/wide text is first measured or drawn, significantly reducing cold-start time (TD-15).
    /// </summary>
    public bool LazyLoadCjkFonts { get; init; } = true;

    /// <summary>When true, registers platform default system fonts (Segoe UI / Consolas / Microsoft YaHei on Windows).</summary>
    public bool IncludeSystemDefaultFonts { get; init; } = true;

    /// <summary>Optional application-supplied custom fonts (file paths or in-memory buffers).</summary>
    public IReadOnlyList<FontRegistration> CustomFonts { get; init; } = [];
}

/// <summary>A contiguous slice of a text string bound to a resolved font family alias from the fallback chain.</summary>
public readonly record struct ScriptFontRun(int Start, int Length, string FontFamily, bool RequiresCjk);

/// <summary>
/// Pure C#, Native-AOT-safe font fallback chain resolver and script-aware run segmenter.
/// </summary>
public static class FontFallbackResolver
{
    /// <summary>Returns true if <paramref name="ch"/> belongs to CJK, Kana, Hangul, CJK punctuation, or fullwidth forms.</summary>
    public static bool IsCjkOrWideChar(char ch)
    {
        return (ch >= '\u3000' && ch <= '\u30FF')   // CJK Symbols & Punctuation, Hiragana, Katakana
            || (ch >= '\u3100' && ch <= '\u31FF')   // Bopomofo, Hangul Compat Jamo, Kanbun, Katakana Ext
            || (ch >= '\u3200' && ch <= '\u4DBF')   // Enclosed CJK, CJK Unified Ideographs Ext A
            || (ch >= '\u4E00' && ch <= '\u9FFF')   // CJK Unified Ideographs
            || (ch >= '\uAC00' && ch <= '\uD7AF')   // Hangul Syllables
            || (ch >= '\uF900' && ch <= '\uFAFF')   // CJK Compatibility Ideographs
            || (ch >= '\uFE30' && ch <= '\uFE4F')   // CJK Compatibility Forms
            || (ch >= '\uFF00' && ch <= '\uFFEF');  // Halfwidth and Fullwidth Forms
    }

    /// <summary>Returns true if any character in <paramref name="text"/> requires a CJK/wide font.</summary>
    public static bool ContainsCjkOrWideGlyph(ReadOnlySpan<char> text)
    {
        for (var i = 0; i < text.Length; i++)
        {
            if (IsCjkOrWideChar(text[i])) return true;
        }
        return false;
    }

    /// <summary>
    /// Returns true if <paramref name="ch"/> falls in the Unicode BMP Private Use Area (<c>U+E000..U+F8FF</c>)
    /// commonly used by icon fonts such as Segoe Fluent Icons, FontAwesome, Material Icons, and Iconfont.
    /// </summary>
    public static bool IsPrivateUseOrIconGlyph(char ch) => ch >= '\uE000' && ch <= '\uF8FF';

    /// <summary>Returns true if any character in <paramref name="text"/> is a Private Use Area icon glyph.</summary>
    public static bool ContainsPrivateUseOrIconGlyph(ReadOnlySpan<char> text)
    {
        for (var i = 0; i < text.Length; i++)
        {
            if (IsPrivateUseOrIconGlyph(text[i])) return true;
        }
        return false;
    }

    /// <summary>Normalizes a CSS generic font family name or quoted family token into a WowUI family alias.</summary>
    public static string NormalizeFamilyName(string rawName, string primaryFamily = FontRegistryOptions.DefaultSansFamily)
    {
        var trimmed = rawName.Trim().Trim('"', '\'').Trim();
        if (trimmed.Length == 0) return primaryFamily;

        if (string.Equals(trimmed, "sans-serif", StringComparison.OrdinalIgnoreCase)
            || string.Equals(trimmed, "system-ui", StringComparison.OrdinalIgnoreCase)
            || string.Equals(trimmed, "ui-sans-serif", StringComparison.OrdinalIgnoreCase)
            || string.Equals(trimmed, "Segoe UI", StringComparison.OrdinalIgnoreCase))
        {
            return primaryFamily;
        }

        if (string.Equals(trimmed, "monospace", StringComparison.OrdinalIgnoreCase)
            || string.Equals(trimmed, "ui-monospace", StringComparison.OrdinalIgnoreCase)
            || string.Equals(trimmed, "Consolas", StringComparison.OrdinalIgnoreCase))
        {
            return FontRegistryOptions.DefaultMonoFamily;
        }

        if (string.Equals(trimmed, "Microsoft YaHei", StringComparison.OrdinalIgnoreCase)
            || string.Equals(trimmed, "PingFang SC", StringComparison.OrdinalIgnoreCase)
            || string.Equals(trimmed, "Noto Sans CJK SC", StringComparison.OrdinalIgnoreCase)
            || string.Equals(trimmed, "SimHei", StringComparison.OrdinalIgnoreCase))
        {
            return FontRegistryOptions.DefaultCjkFamily;
        }

        return trimmed;
    }

    /// <summary>
    /// Builds a deduplicated, ordered font fallback chain from an optional comma-separated family string,
    /// an optional explicit chain, and the registry's default fallback chain.
    /// </summary>
    public static List<string> BuildFallbackChain(
        string? requestedFamily,
        IReadOnlyList<string>? explicitFallbackChain,
        IReadOnlyList<string> defaultFallbackChain,
        string primaryFamily = FontRegistryOptions.DefaultSansFamily)
    {
        var result = new List<string>(4);

        static void AddUnique(List<string> list, string family)
        {
            if (string.IsNullOrWhiteSpace(family)) return;
            for (var i = 0; i < list.Count; i++)
            {
                if (string.Equals(list[i], family, StringComparison.OrdinalIgnoreCase))
                {
                    return;
                }
            }
            list.Add(family);
        }

        if (!string.IsNullOrWhiteSpace(requestedFamily))
        {
            var span = requestedFamily.AsSpan();
            var start = 0;
            while (start <= span.Length)
            {
                var comma = span[start..].IndexOf(',');
                ReadOnlySpan<char> part;
                if (comma < 0)
                {
                    part = span[start..];
                    start = span.Length + 1;
                }
                else
                {
                    part = span.Slice(start, comma);
                    start += comma + 1;
                }

                var partStr = part.Trim().ToString();
                if (partStr.Length > 0)
                {
                    AddUnique(result, NormalizeFamilyName(partStr, primaryFamily));
                }
            }
        }

        if (explicitFallbackChain is not null)
        {
            for (var i = 0; i < explicitFallbackChain.Count; i++)
            {
                AddUnique(result, NormalizeFamilyName(explicitFallbackChain[i], primaryFamily));
            }
        }

        for (var i = 0; i < defaultFallbackChain.Count; i++)
        {
            AddUnique(result, NormalizeFamilyName(defaultFallbackChain[i], primaryFamily));
        }

        if (result.Count == 0)
        {
            result.Add(primaryFamily);
        }

        return result;
    }

    /// <summary>
    /// Picks the best available family from <paramref name="fallbackChain"/> for the requested script coverage,
    /// consulting <paramref name="coverageLookup"/> (which returns the <see cref="FontScriptCoverage"/> of known/registered families).
    /// </summary>
    public static string ResolveFamilyForScript(
        IReadOnlyList<string> fallbackChain,
        FontScriptCoverage requiredScript,
        Func<string, FontScriptCoverage> coverageLookup,
        string fallbackDefault = FontRegistryOptions.DefaultSansFamily)
    {
        if (fallbackChain.Count == 0) return fallbackDefault;

        for (var i = 0; i < fallbackChain.Count; i++)
        {
            var candidate = fallbackChain[i];
            var coverage = coverageLookup(candidate);
            if ((coverage & requiredScript) != 0)
            {
                return candidate;
            }
        }

        // Fall back to the first known family in the chain, or the first entry if none matched metadata.
        for (var i = 0; i < fallbackChain.Count; i++)
        {
            if (coverageLookup(fallbackChain[i]) != FontScriptCoverage.None)
            {
                return fallbackChain[i];
            }
        }

        return fallbackChain[0];
    }

    /// <summary>
    /// Splits <paramref name="text"/> into minimal contiguous runs routed to the appropriate Latin, CJK, or
    /// Symbol/PUA icon family in the fallback chain so Latin glyphs keep crisp primary sans/mono faces,
    /// CJK glyphs use the CJK fallback family, and explicit custom icon fonts / PUA glyphs route to their icon face.
    /// </summary>
    public static void SegmentTextByScript(
        ReadOnlySpan<char> text,
        IReadOnlyList<string> fallbackChain,
        Func<string, FontScriptCoverage> coverageLookup,
        List<ScriptFontRun> destination,
        string defaultFamily = FontRegistryOptions.DefaultSansFamily)
    {
        if (text.Length == 0) return;

        // When the caller explicitly requests a dedicated custom Symbol-only icon font at the head of the chain
        // (e.g. font-family: 'Segoe Fluent Icons' or 'MaterialIcons' registered with FontScriptCoverage.Symbol),
        // route the entire run directly to that custom icon family (supporting both PUA codepoints and ligature names).
        if (fallbackChain.Count > 0)
        {
            var primary = fallbackChain[0];
            if (!IsBuiltInDefaultFamily(primary))
            {
                var primaryCoverage = coverageLookup(primary);
                if ((primaryCoverage & FontScriptCoverage.Symbol) != 0
                    && (primaryCoverage & (FontScriptCoverage.Latin | FontScriptCoverage.Cjk | FontScriptCoverage.Monospace)) == 0)
                {
                    destination.Add(new ScriptFontRun(0, text.Length, primary, RequiresCjk: false));
                    return;
                }
            }
        }

        var latinFamily = ResolveFamilyForScript(fallbackChain, FontScriptCoverage.Latin, coverageLookup, defaultFamily);
        var cjkFamily = ResolveFamilyForScript(fallbackChain, FontScriptCoverage.Cjk, coverageLookup, latinFamily);

        if (ContainsPrivateUseOrIconGlyph(text))
        {
            var symbolFamily = TryFindFamilyWithCoverage(fallbackChain, FontScriptCoverage.Symbol, coverageLookup) ?? latinFamily;

            if (string.Equals(latinFamily, cjkFamily, StringComparison.OrdinalIgnoreCase)
                && string.Equals(latinFamily, symbolFamily, StringComparison.OrdinalIgnoreCase))
            {
                destination.Add(new ScriptFontRun(0, text.Length, latinFamily, ContainsCjkOrWideGlyph(text)));
                return;
            }

            var iconRunStart = 0;
            ResolveCharRun(text[0], latinFamily, cjkFamily, symbolFamily, out var runFamily, out var runIsCjk);
            for (var i = 1; i < text.Length; i++)
            {
                ResolveCharRun(text[i], latinFamily, cjkFamily, symbolFamily, out var charFamily, out var charIsCjk);
                if (charIsCjk != runIsCjk || !string.Equals(charFamily, runFamily, StringComparison.OrdinalIgnoreCase))
                {
                    destination.Add(new ScriptFontRun(iconRunStart, i - iconRunStart, runFamily, runIsCjk));
                    iconRunStart = i;
                    runFamily = charFamily;
                    runIsCjk = charIsCjk;
                }
            }

            destination.Add(new ScriptFontRun(iconRunStart, text.Length - iconRunStart, runFamily, runIsCjk));
            return;
        }

        // Fast path: if the same family handles both scripts, emit a single run without scanning per-character splits.
        if (string.Equals(latinFamily, cjkFamily, StringComparison.OrdinalIgnoreCase))
        {
            destination.Add(new ScriptFontRun(0, text.Length, latinFamily, ContainsCjkOrWideGlyph(text)));
            return;
        }

        var runStart = 0;
        var runIsCjkStd = IsCjkOrWideChar(text[0]);
        for (var i = 1; i < text.Length; i++)
        {
            var charIsCjk = IsCjkOrWideChar(text[i]);
            if (charIsCjk != runIsCjkStd)
            {
                destination.Add(new ScriptFontRun(runStart, i - runStart, runIsCjkStd ? cjkFamily : latinFamily, runIsCjkStd));
                runStart = i;
                runIsCjkStd = charIsCjk;
            }
        }

        destination.Add(new ScriptFontRun(runStart, text.Length - runStart, runIsCjkStd ? cjkFamily : latinFamily, runIsCjkStd));
    }

    private static bool IsBuiltInDefaultFamily(string family)
        => string.Equals(family, FontRegistryOptions.DefaultSansFamily, StringComparison.OrdinalIgnoreCase)
            || string.Equals(family, FontRegistryOptions.DefaultCjkFamily, StringComparison.OrdinalIgnoreCase)
            || string.Equals(family, FontRegistryOptions.DefaultMonoFamily, StringComparison.OrdinalIgnoreCase);

    private static string? TryFindFamilyWithCoverage(
        IReadOnlyList<string> fallbackChain,
        FontScriptCoverage requiredScript,
        Func<string, FontScriptCoverage> coverageLookup)
    {
        for (var i = 0; i < fallbackChain.Count; i++)
        {
            var candidate = fallbackChain[i];
            if ((coverageLookup(candidate) & requiredScript) != 0)
            {
                return candidate;
            }
        }

        return null;
    }

    private static void ResolveCharRun(
        char ch,
        string latinFamily,
        string cjkFamily,
        string symbolFamily,
        out string family,
        out bool requiresCjk)
    {
        if (IsPrivateUseOrIconGlyph(ch))
        {
            family = symbolFamily;
            requiresCjk = false;
        }
        else if (IsCjkOrWideChar(ch))
        {
            family = cjkFamily;
            requiresCjk = true;
        }
        else
        {
            family = latinFamily;
            requiresCjk = false;
        }
    }
}
