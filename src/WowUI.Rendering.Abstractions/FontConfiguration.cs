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
    Emoji = 1 << 4,
    All = Latin | Cjk | Monospace | Symbol | Emoji
}

/// <summary>
/// Configurable font registration descriptor supporting disk font files, stream factories, and in-memory font byte buffers,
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
    /// <summary>
    /// Optional stream factory opening font bytes on demand without retaining a permanent managed <c>byte[]</c> on the LOH.
    /// The returned <see cref="Stream"/> is disposed immediately after the backend copies the font face into native memory.
    /// </summary>
    public Func<Stream?>? StreamFactory { get; init; }

    /// <summary>Optional caller-supplied stable identifier disambiguating <see cref="StreamFactory"/> registrations in <see cref="DeduplicationKey"/>.</summary>
    public string? DeduplicationId { get; init; }

    /// <summary>Stable deterministic deduplication key for this registration.</summary>
    public string DeduplicationKey
    {
        get
        {
            if (!string.IsNullOrWhiteSpace(FilePath))
            {
                return $"{FamilyAlias}|{FilePath}";
            }

            if (FontData.IsEmpty && StreamFactory is not null)
            {
                return !string.IsNullOrWhiteSpace(DeduplicationId)
                    ? $"{FamilyAlias}|stream:{DeduplicationId}|{Weight}|{(byte)Style}|{(byte)ScriptCoverage}"
                    : $"{FamilyAlias}|stream|{Weight}|{(byte)Style}|{(byte)ScriptCoverage}";
            }

            return $"{FamilyAlias}|mem:{FontData.Length}|{Weight}|{(byte)Style}|{(byte)ScriptCoverage}";
        }
    }

    /// <summary>
    /// Creates a stream-backed font registration whose bytes are copied through pooled memory into native typography storage
    /// and released immediately so zero font bytes remain on the managed Large Object Heap.
    /// </summary>
    public static FontRegistration FromStream(
        string familyAlias,
        Func<Stream?> streamFactory,
        bool lazyLoad = false,
        FontScriptCoverage scriptCoverage = FontScriptCoverage.Latin,
        int weight = 400,
        TextFontStyle style = TextFontStyle.Normal,
        string? deduplicationId = null)
    {
        if (string.IsNullOrWhiteSpace(familyAlias))
        {
            throw new ArgumentException("Font family alias cannot be empty.", nameof(familyAlias));
        }
        ArgumentNullException.ThrowIfNull(streamFactory);

        return new FontRegistration(
            FamilyAlias: familyAlias,
            FilePath: null,
            FontData: default,
            LazyLoad: lazyLoad,
            ScriptCoverage: scriptCoverage,
            Weight: weight,
            Style: style)
        {
            StreamFactory = streamFactory,
            DeduplicationId = deduplicationId
        };
    }
}

/// <summary>
/// Configuration for backend font registration, fallback chain ordering, and lazy CJK/emoji loading.
/// </summary>
public sealed class FontRegistryOptions
{
    public const string DefaultSansFamily = "WowUISans";
    public const string DefaultCjkFamily = "WowUICjk";
    public const string DefaultMonoFamily = "WowUIMono";
    public const string DefaultEmojiFamily = "WowUIEmoji";

    private static readonly string[] DefaultFallbackList = [DefaultSansFamily, DefaultCjkFamily, DefaultMonoFamily, DefaultEmojiFamily];

    /// <summary>Default configuration: eager system Latin + Mono fonts, lazy on-demand CJK and color emoji font registration.</summary>
    public static FontRegistryOptions Default { get; } = new();

    /// <summary>Eager configuration: loads all system fonts including CJK and color emoji during backend attach (baseline comparison for TD-15).</summary>
    public static FontRegistryOptions EagerSystemFonts { get; } = new() { LazyLoadCjkFonts = false, LazyLoadEmojiFonts = false };

    /// <summary>Primary sans-serif family alias used when no font family is specified.</summary>
    public string PrimaryFamily { get; init; } = DefaultSansFamily;

    /// <summary>Ordered default font fallback chain searched when resolving families and script coverage.</summary>
    public IReadOnlyList<string> DefaultFallbackChain { get; init; } = DefaultFallbackList;

    /// <summary>
    /// When true, large system CJK font files (e.g. Microsoft YaHei ~19 MB) are queued and registered on demand
    /// only when CJK/wide text is first measured or drawn, significantly reducing cold-start time (TD-15).
    /// </summary>
    public bool LazyLoadCjkFonts { get; init; } = true;

    /// <summary>
    /// When true, large system color emoji font files (e.g. Segoe UI Emoji ~12.3 MB) are queued and registered on demand
    /// only when emoji glyphs are first measured or drawn, keeping cold-start and non-emoji runs zero-I/O (TD-15).
    /// </summary>
    public bool LazyLoadEmojiFonts { get; init; } = true;

    /// <summary>When true, registers platform default system fonts (Segoe UI / Consolas / Microsoft YaHei / Segoe UI Emoji on Windows).</summary>
    public bool IncludeSystemDefaultFonts { get; init; } = true;

    /// <summary>Optional application-supplied custom fonts (file paths or in-memory buffers).</summary>
    public IReadOnlyList<FontRegistration> CustomFonts { get; init; } = [];
}

/// <summary>A contiguous slice of a text string bound to a resolved font family alias from the fallback chain.</summary>
public readonly record struct ScriptFontRun(int Start, int Length, string FontFamily, bool RequiresCjk, bool RequiresEmoji = false);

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

    /// <summary>
    /// Returns true if <paramref name="codepoint"/> is a Unicode emoji code point across supplementary emoji blocks
    /// (<c>U+1F000..U+1FAFF</c>, including regional indicators <c>U+1F1E6..U+1F1FF</c>), BMP emoji symbols
    /// (<c>U+2600..U+27BF</c>, technical emoji in <c>U+231A..U+23FA</c>, <c>U+2B50</c>, <c>U+2B55</c>, etc.).
    /// Excludes CJK symbols (<c>U+3030</c>, <c>U+303D</c>, <c>U+3297</c>, <c>U+3299</c>) unless promoted by VS16,
    /// text presentation selector VS15 (<c>U+FE0E</c>), and Latin punctuation (e.g. em-dash <c>U+2014</c>).
    /// </summary>
    public static bool IsEmojiCodePoint(int codepoint)
    {
        if ((uint)(codepoint - 0x1F000) <= (0x1FAFF - 0x1F000))
        {
            return true;
        }

        if ((uint)(codepoint - 0x2600) <= (0x27BF - 0x2600))
        {
            return true;
        }

        if ((uint)(codepoint - 0x231A) <= (0x23FA - 0x231A))
        {
            return codepoint <= 0x231B
                || codepoint == 0x2328
                || codepoint == 0x23CF
                || (codepoint >= 0x23E9 && codepoint <= 0x23F3)
                || codepoint >= 0x23F8;
        }

        return codepoint is 0x2B50 or 0x2B55 or 0x2B1B or 0x2B1C or 0x25FD or 0x25FE;
    }

    /// <summary>
    /// Zero-allocation UTF-16 emoji grapheme cluster scanner. Returns the UTF-16 code unit length of the emoji cluster
    /// starting at <paramref name="index"/>, or <c>0</c> if <paramref name="index"/> does not start an emoji sequence.
    /// Handles surrogate pairs, keycap sequences (<c>[0-9#*]</c> + optional <c>U+FE0F</c> + <c>U+20E3</c>), regional
    /// indicator flag pairs, VS16 (<c>U+FE0F</c>), Fitzpatrick skin tones (<c>U+1F3FB..U+1F3FF</c>), ZWJ (<c>U+200D</c>)
    /// chains, and Unicode tag sequences (<c>U+E0020..U+E007F</c>), while excluding VS15 (<c>U+FE0E</c>) text presentation.
    /// </summary>
    public static int TryReadEmojiClusterLength(ReadOnlySpan<char> text, int index)
    {
        if (!TryDecodeCodePoint(text, index, out var firstCp, out var firstLen))
        {
            return 0;
        }

        // Keycap sequence: [0-9#*] + optional VS16 (U+FE0F) + Combining Enclosing Keycap (U+20E3)
        if (IsKeycapBase(firstCp))
        {
            var keycapPos = index + firstLen;
            if (keycapPos < text.Length && text[keycapPos] == '\uFE0F')
            {
                keycapPos++;
            }
            if (keycapPos < text.Length && text[keycapPos] == '\u20E3')
            {
                return (keycapPos + 1) - index;
            }
            return 0;
        }

        // Regional indicator flag pair (e.g. U+1F1FA U+1F1F8 -> US flag)
        if (IsRegionalIndicator(firstCp))
        {
            var nextPos = index + firstLen;
            if (TryDecodeCodePoint(text, nextPos, out var secondCp, out var secondLen) && IsRegionalIndicator(secondCp))
            {
                return (nextPos + secondLen) - index;
            }
            return firstLen;
        }

        var pos = index + firstLen;
        if (IsEmojiCodePoint(firstCp))
        {
            // Explicit text presentation selector (VS15 U+FE0E) keeps the glyph in the text/Latin font.
            if (pos < text.Length && text[pos] == '\uFE0E')
            {
                return 0;
            }
        }
        else if (IsVs16PromotedEmojiBase(firstCp))
        {
            // Default-text symbols (e.g. U+3030, U+303D, U+3297, U+3299, ©, ®, ™) only route to emoji with VS16 (U+FE0F).
            if (pos >= text.Length || text[pos] != '\uFE0F')
            {
                return 0;
            }
        }
        else
        {
            return 0;
        }

        ConsumeEmojiExtenders(text, ref pos);

        // Zero-Width Joiner (U+200D) chains (family, profession, rainbow flag, heart on fire, etc.)
        while (pos < text.Length && text[pos] == '\u200D')
        {
            var afterZwj = pos + 1;
            if (!TryDecodeCodePoint(text, afterZwj, out var joinedCp, out var joinedLen))
            {
                break;
            }

            var afterJoined = afterZwj + joinedLen;
            var isValidJoinedEmoji = false;
            if (IsEmojiCodePoint(joinedCp))
            {
                isValidJoinedEmoji = afterJoined >= text.Length || text[afterJoined] != '\uFE0E';
            }
            else if (IsVs16PromotedEmojiBase(joinedCp))
            {
                isValidJoinedEmoji = afterJoined < text.Length && text[afterJoined] == '\uFE0F';
            }

            if (!isValidJoinedEmoji)
            {
                break;
            }

            pos = afterJoined;
            ConsumeEmojiExtenders(text, ref pos);
        }

        return pos - index;
    }

    /// <summary>Returns true if <paramref name="text"/> contains at least one emoji glyph or emoji sequence.</summary>
    public static bool ContainsEmojiGlyph(ReadOnlySpan<char> text)
    {
        for (var i = 0; i < text.Length;)
        {
            var c = text[i];
            if (c < 0x80)
            {
                // Fast ASCII skip: only digits '0'..'9', '#', '*' can begin a keycap emoji sequence.
                if (IsKeycapBase(c) && i + 1 < text.Length && TryReadEmojiClusterLength(text, i) > 0)
                {
                    return true;
                }
                i++;
                continue;
            }

            if (TryReadEmojiClusterLength(text, i) > 0)
            {
                return true;
            }

            i += char.IsHighSurrogate(c) && i + 1 < text.Length && char.IsLowSurrogate(text[i + 1]) ? 2 : 1;
        }
        return false;
    }

    /// <summary>Normalizes a CSS generic font family name or quoted family token into a WowUI family alias.</summary>
    public static string NormalizeFamilyName(string rawName, string primaryFamily = FontRegistryOptions.DefaultSansFamily)
    {
        var span = rawName.AsSpan().Trim();
        while (span.Length > 0 && (span[0] == '"' || span[0] == '\'')) span = span[1..];
        while (span.Length > 0 && (span[^1] == '"' || span[^1] == '\'')) span = span[..^1];
        span = span.Trim();
        if (span.IsEmpty) return primaryFamily;

        if (span.Equals("sans-serif", StringComparison.OrdinalIgnoreCase)
            || span.Equals("system-ui", StringComparison.OrdinalIgnoreCase)
            || span.Equals("ui-sans-serif", StringComparison.OrdinalIgnoreCase)
            || span.Equals("Segoe UI", StringComparison.OrdinalIgnoreCase))
        {
            return primaryFamily;
        }

        if (span.Equals("monospace", StringComparison.OrdinalIgnoreCase)
            || span.Equals("ui-monospace", StringComparison.OrdinalIgnoreCase)
            || span.Equals("Consolas", StringComparison.OrdinalIgnoreCase))
        {
            return FontRegistryOptions.DefaultMonoFamily;
        }

        if (span.Equals("Microsoft YaHei", StringComparison.OrdinalIgnoreCase)
            || span.Equals("PingFang SC", StringComparison.OrdinalIgnoreCase)
            || span.Equals("Noto Sans CJK SC", StringComparison.OrdinalIgnoreCase)
            || span.Equals("SimHei", StringComparison.OrdinalIgnoreCase))
        {
            return FontRegistryOptions.DefaultCjkFamily;
        }

        if (span.Equals("emoji", StringComparison.OrdinalIgnoreCase)
            || span.Equals("Segoe UI Emoji", StringComparison.OrdinalIgnoreCase)
            || span.Equals("Apple Color Emoji", StringComparison.OrdinalIgnoreCase)
            || span.Equals("Noto Color Emoji", StringComparison.OrdinalIgnoreCase)
            || span.Equals("Twemoji Mozilla", StringComparison.OrdinalIgnoreCase))
        {
            return FontRegistryOptions.DefaultEmojiFamily;
        }

        return span.Length == rawName.Length ? rawName : span.ToString();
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
        BuildFallbackChain(requestedFamily, explicitFallbackChain, defaultFallbackChain, result, primaryFamily);
        return result;
    }

    /// <summary>
    /// Zero-allocation overload populating a caller-owned <paramref name="destination"/> list with a deduplicated,
    /// ordered font fallback chain.
    /// </summary>
    public static void BuildFallbackChain(
        string? requestedFamily,
        IReadOnlyList<string>? explicitFallbackChain,
        IReadOnlyList<string> defaultFallbackChain,
        List<string> destination,
        string primaryFamily = FontRegistryOptions.DefaultSansFamily)
    {
        ArgumentNullException.ThrowIfNull(destination);
        destination.Clear();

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
            if (!span.Contains(','))
            {
                var trimmed = span.Trim();
                if (!trimmed.IsEmpty)
                {
                    var token = trimmed.Length == requestedFamily.Length ? requestedFamily : trimmed.ToString();
                    AddUnique(destination, NormalizeFamilyName(token, primaryFamily));
                }
            }
            else
            {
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

                    var trimmed = part.Trim();
                    if (!trimmed.IsEmpty)
                    {
                        AddUnique(destination, NormalizeFamilyName(trimmed.ToString(), primaryFamily));
                    }
                }
            }
        }

        if (explicitFallbackChain is not null)
        {
            for (var i = 0; i < explicitFallbackChain.Count; i++)
            {
                AddUnique(destination, NormalizeFamilyName(explicitFallbackChain[i], primaryFamily));
            }
        }

        for (var i = 0; i < defaultFallbackChain.Count; i++)
        {
            AddUnique(destination, NormalizeFamilyName(defaultFallbackChain[i], primaryFamily));
        }

        if (destination.Count == 0)
        {
            destination.Add(primaryFamily);
        }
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
    /// Splits <paramref name="text"/> into minimal contiguous runs routed to the appropriate Latin, CJK, Color Emoji, or
    /// Symbol/PUA icon family in the fallback chain so Latin glyphs keep crisp primary sans/mono faces,
    /// CJK glyphs use the CJK fallback family, emoji clusters stay intact in the emoji fallback family,
    /// and explicit custom icon fonts / PUA glyphs route to their icon face.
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
                    && (primaryCoverage & (FontScriptCoverage.Latin | FontScriptCoverage.Cjk | FontScriptCoverage.Monospace | FontScriptCoverage.Emoji)) == 0)
                {
                    destination.Add(new ScriptFontRun(0, text.Length, primary, RequiresCjk: false));
                    return;
                }
            }
        }

        var latinFamily = ResolveFamilyForScript(fallbackChain, FontScriptCoverage.Latin, coverageLookup, defaultFamily);
        var cjkFamily = ResolveFamilyForScript(fallbackChain, FontScriptCoverage.Cjk, coverageLookup, latinFamily);

        var hasIconGlyph = ContainsPrivateUseOrIconGlyph(text);
        var hasEmojiGlyph = ContainsEmojiGlyph(text);

        if (hasIconGlyph || hasEmojiGlyph)
        {
            var symbolFamily = hasIconGlyph
                ? (TryFindFamilyWithCoverage(fallbackChain, FontScriptCoverage.Symbol, coverageLookup) ?? latinFamily)
                : latinFamily;
            var emojiFamily = hasEmojiGlyph
                ? (TryFindFamilyWithCoverage(fallbackChain, FontScriptCoverage.Emoji, coverageLookup) ?? latinFamily)
                : latinFamily;

            if (!hasEmojiGlyph
                && string.Equals(latinFamily, cjkFamily, StringComparison.OrdinalIgnoreCase)
                && string.Equals(latinFamily, symbolFamily, StringComparison.OrdinalIgnoreCase))
            {
                destination.Add(new ScriptFontRun(0, text.Length, latinFamily, ContainsCjkOrWideGlyph(text)));
                return;
            }

            var clusterRunStart = 0;
            ResolveClusterRun(
                text,
                0,
                latinFamily,
                cjkFamily,
                symbolFamily,
                emojiFamily,
                hasIconGlyph,
                hasEmojiGlyph,
                out var runFamily,
                out var runIsCjk,
                out var runIsEmoji,
                out var step);

            var i = step;
            while (i < text.Length)
            {
                ResolveClusterRun(
                    text,
                    i,
                    latinFamily,
                    cjkFamily,
                    symbolFamily,
                    emojiFamily,
                    hasIconGlyph,
                    hasEmojiGlyph,
                    out var charFamily,
                    out var charIsCjk,
                    out var charIsEmoji,
                    out step);

                if (charIsCjk != runIsCjk
                    || charIsEmoji != runIsEmoji
                    || !string.Equals(charFamily, runFamily, StringComparison.OrdinalIgnoreCase))
                {
                    destination.Add(new ScriptFontRun(clusterRunStart, i - clusterRunStart, runFamily, runIsCjk, runIsEmoji));
                    clusterRunStart = i;
                    runFamily = charFamily;
                    runIsCjk = charIsCjk;
                    runIsEmoji = charIsEmoji;
                }

                i += step;
            }

            destination.Add(new ScriptFontRun(clusterRunStart, text.Length - clusterRunStart, runFamily, runIsCjk, runIsEmoji));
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
            || string.Equals(family, FontRegistryOptions.DefaultMonoFamily, StringComparison.OrdinalIgnoreCase)
            || string.Equals(family, FontRegistryOptions.DefaultEmojiFamily, StringComparison.OrdinalIgnoreCase);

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

    private static void ResolveClusterRun(
        ReadOnlySpan<char> text,
        int index,
        string latinFamily,
        string cjkFamily,
        string symbolFamily,
        string emojiFamily,
        bool hasIconGlyph,
        bool hasEmojiGlyph,
        out string family,
        out bool requiresCjk,
        out bool requiresEmoji,
        out int length)
    {
        if (hasEmojiGlyph)
        {
            var emojiLen = TryReadEmojiClusterLength(text, index);
            if (emojiLen > 0)
            {
                family = emojiFamily;
                requiresCjk = false;
                requiresEmoji = true;
                length = emojiLen;
                return;
            }
        }

        var ch = text[index];
        length = char.IsHighSurrogate(ch) && index + 1 < text.Length && char.IsLowSurrogate(text[index + 1]) ? 2 : 1;

        if (hasIconGlyph && IsPrivateUseOrIconGlyph(ch))
        {
            family = symbolFamily;
            requiresCjk = false;
            requiresEmoji = false;
        }
        else if (IsCjkOrWideChar(ch))
        {
            family = cjkFamily;
            requiresCjk = true;
            requiresEmoji = false;
        }
        else
        {
            family = latinFamily;
            requiresCjk = false;
            requiresEmoji = false;
        }
    }

    private static bool TryDecodeCodePoint(ReadOnlySpan<char> text, int index, out int codepoint, out int charLen)
    {
        if ((uint)index >= (uint)text.Length)
        {
            codepoint = 0;
            charLen = 0;
            return false;
        }

        var c0 = text[index];
        if (char.IsHighSurrogate(c0))
        {
            if (index + 1 < text.Length && char.IsLowSurrogate(text[index + 1]))
            {
                codepoint = char.ConvertToUtf32(c0, text[index + 1]);
                charLen = 2;
                return true;
            }

            codepoint = 0;
            charLen = 0;
            return false;
        }

        if (char.IsLowSurrogate(c0))
        {
            codepoint = 0;
            charLen = 0;
            return false;
        }

        codepoint = c0;
        charLen = 1;
        return true;
    }

    private static bool IsKeycapBase(int cp) => (cp >= '0' && cp <= '9') || cp == '#' || cp == '*';

    private static bool IsRegionalIndicator(int cp) => (uint)(cp - 0x1F1E6) <= (0x1F1FF - 0x1F1E6);

    private static bool IsSkinToneModifier(int cp) => (uint)(cp - 0x1F3FB) <= (0x1F3FF - 0x1F3FB);

    private static bool IsVs16PromotedEmojiBase(int cp)
        => cp is 0x00A9 or 0x00AE or 0x203C or 0x2049 or 0x2122 or 0x2139 or 0x24C2
            or 0x25AA or 0x25AB or 0x25B6 or 0x25C0 or 0x25FB or 0x25FC
            or 0x2934 or 0x2935 or 0x3030 or 0x303D or 0x3297 or 0x3299
            || (cp >= 0x2194 && cp <= 0x2199)
            || cp is 0x21A9 or 0x21AA
            || (cp >= 0x2B05 && cp <= 0x2B07);

    private static void ConsumeEmojiExtenders(ReadOnlySpan<char> text, ref int pos)
    {
        while (pos < text.Length)
        {
            if (text[pos] == '\uFE0F')
            {
                pos++;
                continue;
            }

            if (TryDecodeCodePoint(text, pos, out var modCp, out var modLen))
            {
                if (IsSkinToneModifier(modCp))
                {
                    pos += modLen;
                    continue;
                }

                // Unicode tag sequences (e.g. England/Scotland/Wales subdivision flags: U+E0020..U+E007E terminated by U+E007F)
                if ((uint)(modCp - 0xE0020) <= (0xE007F - 0xE0020))
                {
                    pos += modLen;
                    if (modCp == 0xE007F)
                    {
                        break;
                    }
                    continue;
                }
            }

            break;
        }
    }
}
