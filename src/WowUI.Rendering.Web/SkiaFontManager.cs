using System.Diagnostics;
using SkiaSharp;
using WowUI.Rendering.Abstractions;

namespace WowUI.Rendering.Web;

/// <summary>
/// Manages Skia <see cref="SKTypeface"/> instances, web font byte buffers, system font discovery,
/// script-aware CJK and color emoji fallback, and lazy on-demand font loading for <see cref="SkiaWasmRenderBackend"/>.
/// </summary>
public sealed class SkiaFontManager : IDisposable
{
    private readonly record struct FaceEntry(
        string FamilyAlias,
        int Weight,
        TextFontStyle Style,
        FontScriptCoverage Coverage,
        SKTypeface Typeface,
        bool OwnsTypeface);

    private readonly Lock _lock = new();
    private readonly FontRegistryOptions _options;
    private readonly List<FaceEntry> _faces = new();
    private readonly HashSet<string> _registeredKeys = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _loadedFamilies = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, FontScriptCoverage> _familyCoverage = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<FontRegistration> _deferred = new();
    private readonly Dictionary<(string Family, int Weight, TextFontStyle Style, bool PreferCjk, bool PreferEmoji), SKTypeface> _resolveCache = new();

    private long _fontEpoch = 1;
    private bool _cjkLoaded;
    private bool _emojiLoaded;
    private double _lazyLoadMs;
    private long _lazyBytesLoaded;
    private int _lazyFontsLoaded;
    private bool _disposed;

    /// <summary>Creates a new Skia font manager using <paramref name="options"/> (defaults to <see cref="FontRegistryOptions.Default"/>).</summary>
    public SkiaFontManager(FontRegistryOptions? options = null)
    {
        _options = options ?? FontRegistryOptions.Default;
        InitializeCatalog();
    }

    /// <summary>Active font registry options and fallback chain.</summary>
    public FontRegistryOptions Options => _options;

    /// <summary>Primary sans-serif family alias.</summary>
    public string PrimaryFamily => _options.PrimaryFamily;

    /// <summary>Monotonic epoch incremented whenever fonts are loaded or registered (used to invalidate text caches).</summary>
    public long FontEpoch => Volatile.Read(ref _fontEpoch);

    /// <summary>Number of materialized <see cref="SKTypeface"/> registrations currently loaded.</summary>
    public int RegisteredFontCount
    {
        get { lock (_lock) { return _faces.Count; } }
    }

    /// <summary>Number of lazy/deferred font registrations waiting for on-demand materialization.</summary>
    public int DeferredFontCount
    {
        get { lock (_lock) { return _deferred.Count; } }
    }

    /// <summary>True once at least one CJK-capable font face has been loaded.</summary>
    public bool IsCjkLoaded
    {
        get { lock (_lock) { return _cjkLoaded; } }
    }

    /// <summary>True once at least one color emoji-capable font face has been loaded.</summary>
    public bool IsEmojiLoaded
    {
        get { lock (_lock) { return _emojiLoaded; } }
    }

    /// <summary>Cumulative milliseconds spent loading deferred fonts on demand.</summary>
    public double LazyFontLoadMs
    {
        get { lock (_lock) { return _lazyLoadMs; } }
    }

    /// <summary>Cumulative bytes loaded by deferred font materializations.</summary>
    public long LazyFontBytesLoaded
    {
        get { lock (_lock) { return _lazyBytesLoaded; } }
    }

    /// <summary>Number of deferred font registrations materialized on demand.</summary>
    public int LazyFontsLoadedCount
    {
        get { lock (_lock) { return _lazyFontsLoaded; } }
    }

    /// <summary>Snapshot of all loaded font family aliases.</summary>
    public IReadOnlyList<string> GetRegisteredFamilies()
    {
        lock (_lock)
        {
            return [.. _loadedFamilies];
        }
    }

    /// <summary>Returns the declared script coverage bitmask for <paramref name="family"/>.</summary>
    public FontScriptCoverage GetFamilyCoverage(string family)
    {
        if (string.IsNullOrWhiteSpace(family)) return FontScriptCoverage.None;
        lock (_lock)
        {
            return _familyCoverage.TryGetValue(family, out var cov) ? cov : FontScriptCoverage.None;
        }
    }

    /// <summary>
    /// Registers an in-memory web font buffer (TTF/OTF/TTC bytes fetched in browser or embedded) under <paramref name="familyAlias"/>
    /// using <see cref="SKTypeface.FromData(SKData, int)"/>.
    /// </summary>
    public bool RegisterFontBytes(
        string familyAlias,
        ReadOnlySpan<byte> fontBytes,
        int weight = 400,
        TextFontStyle style = TextFontStyle.Normal,
        FontScriptCoverage coverage = FontScriptCoverage.All)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (string.IsNullOrWhiteSpace(familyAlias))
            throw new ArgumentException("Font family alias cannot be empty.", nameof(familyAlias));
        if (fontBytes.IsEmpty)
            return false;

        var copy = fontBytes.ToArray();
        var registration = new FontRegistration(
            FamilyAlias: familyAlias,
            FilePath: null,
            FontData: copy,
            LazyLoad: false,
            ScriptCoverage: coverage,
            Weight: weight,
            Style: style);
        return RegisterFont(registration);
    }

    /// <summary>Registers a <see cref="FontRegistration"/> (eagerly or deferred for lazy on-demand loading).</summary>
    public bool RegisterFont(FontRegistration registration)
    {
        ArgumentNullException.ThrowIfNull(registration);
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (string.IsNullOrWhiteSpace(registration.FamilyAlias))
            throw new ArgumentException("Font family alias cannot be empty.", nameof(registration));

        lock (_lock)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            AddFamilyCoverageLocked(registration.FamilyAlias, registration.ScriptCoverage);
            if (_registeredKeys.Contains(registration.DeduplicationKey))
            {
                return true;
            }

            if (registration.LazyLoad)
            {
                QueueDeferredIfAbsentLocked(registration);
                return true;
            }

            RemoveDeferredByKeyLocked(registration.DeduplicationKey);
            if (TryMaterializeLocked(registration, out _))
            {
                InvalidateResolveCacheLocked();
                return true;
            }

            return false;
        }
    }

    /// <summary>
    /// Materializes any deferred fonts needed by <paramref name="text"/> or explicitly named in <paramref name="fallbackChain"/>.
    /// Returns true when at least one new face was loaded.
    /// </summary>
    public bool EnsureFontsLoadedFor(
        ReadOnlySpan<char> text,
        IReadOnlyList<string>? fallbackChain = null,
        bool forceCjk = false,
        bool forceEmoji = false)
    {
        if (_disposed) return false;
        var needsCjk = forceCjk || FontFallbackResolver.ContainsCjkOrWideGlyph(text);
        var needsEmoji = forceEmoji || FontFallbackResolver.ContainsEmojiGlyph(text);
        if (!needsCjk && !needsEmoji && (fallbackChain is null || fallbackChain.Count == 0))
        {
            return false;
        }

        lock (_lock)
        {
            if (_disposed || _deferred.Count == 0) return false;

            var loadedAny = false;
            for (var i = _deferred.Count - 1; i >= 0; i--)
            {
                var reg = _deferred[i];
                if (!ShouldMaterialize(reg, needsCjk, needsEmoji, fallbackChain))
                {
                    continue;
                }

                _deferred.RemoveAt(i);
                var t0 = Stopwatch.GetTimestamp();
                if (TryMaterializeLocked(reg, out var bytes))
                {
                    _lazyLoadMs += (Stopwatch.GetTimestamp() - t0) * 1000.0 / Stopwatch.Frequency;
                    _lazyBytesLoaded += bytes;
                    _lazyFontsLoaded++;
                    loadedAny = true;
                }
            }

            if (loadedAny)
            {
                InvalidateResolveCacheLocked();
            }

            return loadedAny;
        }
    }

    /// <summary>Forces loading of any deferred CJK fonts immediately.</summary>
    public bool EnsureCjkFontsLoaded()
        => EnsureFontsLoadedFor(ReadOnlySpan<char>.Empty, fallbackChain: null, forceCjk: true, forceEmoji: false) || IsCjkLoaded;

    /// <summary>Forces loading of any deferred color emoji fonts immediately.</summary>
    public bool EnsureEmojiFontsLoaded()
        => EnsureFontsLoadedFor(ReadOnlySpan<char>.Empty, fallbackChain: null, forceCjk: false, forceEmoji: true) || IsEmojiLoaded;

    /// <summary>
    /// Resolves the closest matching <see cref="SKTypeface"/> for <paramref name="family"/>, <paramref name="fontWeight"/>,
    /// and <paramref name="fontStyle"/>, falling back cleanly to registered faces, system families, or <see cref="SKTypeface.Default"/>.
    /// </summary>
    public SKTypeface ResolveTypeface(
        string? family,
        int fontWeight = 400,
        TextFontStyle fontStyle = TextFontStyle.Normal,
        bool preferCjk = false,
        bool preferEmoji = false)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        var normalizedFamily = string.IsNullOrWhiteSpace(family)
            ? _options.PrimaryFamily
            : FontFallbackResolver.NormalizeFamilyName(family, _options.PrimaryFamily);
        var clampedWeight = fontWeight > 0 ? Math.Clamp(fontWeight, 100, 900) : 400;
        var cacheKey = (normalizedFamily, clampedWeight, fontStyle, preferCjk, preferEmoji);

        lock (_lock)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (_resolveCache.TryGetValue(cacheKey, out var cached))
            {
                return cached;
            }

            var resolved = ResolveTypefaceCoreLocked(normalizedFamily, clampedWeight, fontStyle, preferCjk, preferEmoji);
            if (_resolveCache.Count > 256)
            {
                _resolveCache.Clear();
            }
            _resolveCache[cacheKey] = resolved;
            return resolved;
        }
    }

    /// <summary>Resolves a fallback <see cref="SKTypeface"/> containing a glyph for <paramref name="codepoint"/> when the primary face lacks it.</summary>
    public SKTypeface? MatchCharacterTypeface(string? preferredFamily, int fontWeight, TextFontStyle fontStyle, int codepoint)
    {
        if (_disposed) return null;
        var skStyle = ToSkFontStyle(fontWeight, fontStyle);

        lock (_lock)
        {
            // First check registered custom/system faces for glyph presence
            for (var i = 0; i < _faces.Count; i++)
            {
                var candidate = _faces[i].Typeface;
                using var probeFont = new SKFont(candidate);
                if (probeFont.GetGlyph(codepoint) != 0)
                {
                    return candidate;
                }
            }
        }

        // Fall back to Skia's OS font manager when running on desktop hosts (no-op returning null in pure WASM without OS fonts)
        try
        {
            var matched = SKFontManager.Default.MatchCharacter(preferredFamily, skStyle, null, codepoint);
            if (matched is not null)
            {
                lock (_lock)
                {
                    if (!_disposed)
                    {
                        var alias = matched.FamilyName ?? preferredFamily ?? _options.PrimaryFamily;
                        _faces.Add(new FaceEntry(alias, fontWeight, fontStyle, FontScriptCoverage.All, matched, OwnsTypeface: true));
                        return matched;
                    }
                }
                matched.Dispose();
            }
        }
        catch
        {
            // Browser WASM has no OS font manager; callers gracefully keep primary typeface.
        }

        return null;
    }

    /// <summary>Disposes all owned <see cref="SKTypeface"/> handles.</summary>
    public void Dispose()
    {
        lock (_lock)
        {
            if (_disposed) return;
            _disposed = true;
            _resolveCache.Clear();
            for (var i = 0; i < _faces.Count; i++)
            {
                if (_faces[i].OwnsTypeface)
                {
                    _faces[i].Typeface.Dispose();
                }
            }
            _faces.Clear();
            _deferred.Clear();
            _registeredKeys.Clear();
            _loadedFamilies.Clear();
            _familyCoverage.Clear();
        }
    }

    private void InitializeCatalog()
    {
        var registrations = CollectConfiguredRegistrations();
        lock (_lock)
        {
            for (var i = 0; i < registrations.Count; i++)
            {
                var reg = registrations[i];
                AddFamilyCoverageLocked(reg.FamilyAlias, reg.ScriptCoverage);
                if (reg.LazyLoad)
                {
                    QueueDeferredIfAbsentLocked(reg);
                }
                else
                {
                    _ = TryMaterializeLocked(reg, out _);
                }
            }
        }
    }

    private List<FontRegistration> CollectConfiguredRegistrations()
    {
        var list = new List<FontRegistration>(12);

        if (_options.IncludeSystemDefaultFonts && !OperatingSystem.IsBrowser())
        {
            var primary = _options.PrimaryFamily;
            if (OperatingSystem.IsWindows())
            {
                var fontsDir = Environment.GetFolderPath(Environment.SpecialFolder.Fonts);
                if (!string.IsNullOrEmpty(fontsDir) && Directory.Exists(fontsDir))
                {
                    var hasSegoe = TryAddSystemFont(list, fontsDir, "segoeui.ttf", primary, false, FontScriptCoverage.Latin, 400, TextFontStyle.Normal);
                    TryAddSystemFont(list, fontsDir, "segoeuib.ttf", primary, false, FontScriptCoverage.Latin, 700, TextFontStyle.Normal);
                    TryAddSystemFont(list, fontsDir, "segoeuii.ttf", primary, false, FontScriptCoverage.Latin, 400, TextFontStyle.Italic);
                    TryAddSystemFont(list, fontsDir, "segoeuiz.ttf", primary, false, FontScriptCoverage.Latin, 700, TextFontStyle.Italic);
                    if (!hasSegoe)
                    {
                        TryAddSystemFont(list, fontsDir, "arial.ttf", primary, false, FontScriptCoverage.Latin, 400, TextFontStyle.Normal);
                    }

                    TryAddSystemFont(list, fontsDir, "consola.ttf", FontRegistryOptions.DefaultMonoFamily, false, FontScriptCoverage.Monospace | FontScriptCoverage.Latin, 400, TextFontStyle.Normal);

                    if (!TryAddSystemFont(list, fontsDir, "msyh.ttc", FontRegistryOptions.DefaultCjkFamily, _options.LazyLoadCjkFonts, FontScriptCoverage.Cjk | FontScriptCoverage.Latin, 400, TextFontStyle.Normal))
                    {
                        TryAddSystemFont(list, fontsDir, "simhei.ttf", FontRegistryOptions.DefaultCjkFamily, _options.LazyLoadCjkFonts, FontScriptCoverage.Cjk | FontScriptCoverage.Latin, 400, TextFontStyle.Normal);
                    }

                    TryAddSystemFont(list, fontsDir, "seguiemj.ttf", FontRegistryOptions.DefaultEmojiFamily, _options.LazyLoadEmojiFonts, FontScriptCoverage.Emoji, 400, TextFontStyle.Normal);
                }
            }
            else if (OperatingSystem.IsMacOS())
            {
                TryAddFirstExisting(list, ["/System/Library/Fonts/SFNS.ttf", "/System/Library/Fonts/HelveticaNeue.ttc", "/Library/Fonts/Arial.ttf"], primary, false, FontScriptCoverage.Latin, 400, TextFontStyle.Normal);
                TryAddFirstExisting(list, ["/System/Library/Fonts/Menlo.ttc", "/System/Library/Fonts/SFNSMono.ttf"], FontRegistryOptions.DefaultMonoFamily, false, FontScriptCoverage.Monospace | FontScriptCoverage.Latin, 400, TextFontStyle.Normal);
                TryAddFirstExisting(list, ["/System/Library/Fonts/PingFang.ttc", "/System/Library/Fonts/STHeiti Medium.ttc"], FontRegistryOptions.DefaultCjkFamily, _options.LazyLoadCjkFonts, FontScriptCoverage.Cjk | FontScriptCoverage.Latin, 400, TextFontStyle.Normal);
                TryAddFirstExisting(list, ["/System/Library/Fonts/Apple Color Emoji.ttc"], FontRegistryOptions.DefaultEmojiFamily, _options.LazyLoadEmojiFonts, FontScriptCoverage.Emoji, 400, TextFontStyle.Normal);
            }
            else if (OperatingSystem.IsLinux())
            {
                TryAddFirstExisting(list, ["/usr/share/fonts/truetype/dejavu/DejaVuSans.ttf", "/usr/share/fonts/truetype/noto/NotoSans-Regular.ttf", "/usr/share/fonts/TTF/DejaVuSans.ttf"], primary, false, FontScriptCoverage.Latin, 400, TextFontStyle.Normal);
                TryAddFirstExisting(list, ["/usr/share/fonts/truetype/dejavu/DejaVuSans-Bold.ttf", "/usr/share/fonts/truetype/noto/NotoSans-Bold.ttf"], primary, false, FontScriptCoverage.Latin, 700, TextFontStyle.Normal);
                TryAddFirstExisting(list, ["/usr/share/fonts/truetype/dejavu/DejaVuSansMono.ttf", "/usr/share/fonts/TTF/DejaVuSansMono.ttf"], FontRegistryOptions.DefaultMonoFamily, false, FontScriptCoverage.Monospace | FontScriptCoverage.Latin, 400, TextFontStyle.Normal);
                TryAddFirstExisting(list, ["/usr/share/fonts/opentype/noto/NotoSansCJK-Regular.ttc", "/usr/share/fonts/noto-cjk/NotoSansCJK-Regular.ttc"], FontRegistryOptions.DefaultCjkFamily, _options.LazyLoadCjkFonts, FontScriptCoverage.Cjk | FontScriptCoverage.Latin, 400, TextFontStyle.Normal);
                TryAddFirstExisting(
                    list,
                    [
                        "/usr/share/fonts/truetype/noto/NotoColorEmoji.ttf",
                        "/usr/share/fonts/noto/NotoColorEmoji.ttf",
                        "/usr/share/fonts/google-noto-emoji-fonts/NotoColorEmoji.ttf",
                        "/usr/share/fonts/noto-emoji/NotoColorEmoji.ttf",
                        "/usr/share/fonts/truetype/emoji/NotoColorEmoji.ttf",
                        "/usr/share/fonts/TTF/NotoColorEmoji.ttf",
                        "/usr/share/fonts/truetype/twemoji/TwemojiMozilla.ttf"
                    ],
                    FontRegistryOptions.DefaultEmojiFamily,
                    _options.LazyLoadEmojiFonts,
                    FontScriptCoverage.Emoji,
                    400,
                    TextFontStyle.Normal);
            }
        }

        if (_options.CustomFonts is { Count: > 0 } custom)
        {
            for (var i = 0; i < custom.Count; i++)
            {
                list.Add(custom[i]);
            }
        }

        return list;
    }

    private SKTypeface ResolveTypefaceCoreLocked(string family, int weight, TextFontStyle style, bool preferCjk, bool preferEmoji)
    {
        if (preferEmoji)
        {
            if (_familyCoverage.TryGetValue(family, out var cov) && (cov & FontScriptCoverage.Emoji) != 0)
            {
                var emojiBest = FindBestRegisteredFaceLocked(family, weight, style);
                if (emojiBest is not null) return emojiBest;
            }

            var defaultEmojiFace = FindBestRegisteredFaceLocked(FontRegistryOptions.DefaultEmojiFamily, weight, style);
            if (defaultEmojiFace is not null) return defaultEmojiFace;

            for (var i = 0; i < _faces.Count; i++)
            {
                if ((_faces[i].Coverage & FontScriptCoverage.Emoji) != 0)
                {
                    return _faces[i].Typeface;
                }
            }

            if (!OperatingSystem.IsBrowser())
            {
                var emojiMatched = TryMatchSystemFamilyLocked(FontRegistryOptions.DefaultEmojiFamily, ToSkFontStyle(weight, style));
                if (emojiMatched is not null) return emojiMatched;
            }
        }

        var best = FindBestRegisteredFaceLocked(family, weight, style);
        if (best is not null)
        {
            return best;
        }

        if (preferCjk)
        {
            var cjkFace = FindBestRegisteredFaceLocked(FontRegistryOptions.DefaultCjkFamily, weight, style);
            if (cjkFace is not null) return cjkFace;
        }

        // Try direct OS family match when running on desktop hosts (e.g., "Arial", "Segoe UI", "DejaVu Sans")
        if (!OperatingSystem.IsBrowser())
        {
            var skStyle = ToSkFontStyle(weight, style);
            var matched = TryMatchSystemFamilyLocked(family, skStyle);
            if (matched is not null)
            {
                return matched;
            }
        }

        // Fall back to configured primary family
        if (!string.Equals(family, _options.PrimaryFamily, StringComparison.OrdinalIgnoreCase))
        {
            var primaryFace = FindBestRegisteredFaceLocked(_options.PrimaryFamily, weight, style);
            if (primaryFace is not null)
            {
                return primaryFace;
            }
        }

        // Fall back to any registered face (critical in browser WASM where SKTypeface.Default may have no glyphs)
        if (_faces.Count > 0)
        {
            return _faces[0].Typeface;
        }

        return SKTypeface.Default;
    }

    private SKTypeface? FindBestRegisteredFaceLocked(string family, int weight, TextFontStyle style)
    {
        FaceEntry? best = null;
        var bestScore = int.MaxValue;

        for (var i = 0; i < _faces.Count; i++)
        {
            var face = _faces[i];
            if (!string.Equals(face.FamilyAlias, family, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var stylePenalty = face.Style == style ? 0 : 1000;
            var weightPenalty = Math.Abs(face.Weight - weight);
            var score = stylePenalty + weightPenalty;
            if (score < bestScore)
            {
                bestScore = score;
                best = face;
            }
        }

        return best?.Typeface;
    }

    private SKTypeface? TryMatchSystemFamilyLocked(string family, SKFontStyle skStyle)
    {
        // Avoid querying generic WowUI aliases directly from OS font manager unless mapped
        var queryName = family switch
        {
            FontRegistryOptions.DefaultSansFamily => OperatingSystem.IsWindows() ? "Segoe UI" : OperatingSystem.IsMacOS() ? "Helvetica Neue" : "DejaVu Sans",
            FontRegistryOptions.DefaultMonoFamily => OperatingSystem.IsWindows() ? "Consolas" : OperatingSystem.IsMacOS() ? "Menlo" : "DejaVu Sans Mono",
            FontRegistryOptions.DefaultCjkFamily => OperatingSystem.IsWindows() ? "Microsoft YaHei" : OperatingSystem.IsMacOS() ? "PingFang SC" : "Noto Sans CJK SC",
            FontRegistryOptions.DefaultEmojiFamily => OperatingSystem.IsWindows() ? "Segoe UI Emoji" : OperatingSystem.IsMacOS() ? "Apple Color Emoji" : "Noto Color Emoji",
            _ => family
        };

        try
        {
            var tf = SKTypeface.FromFamilyName(queryName, skStyle);
            if (tf is null) return null;

            // Ensure OS returned a matching family rather than silently returning default when looking for an unknown alias
            if (!string.Equals(family, _options.PrimaryFamily, StringComparison.OrdinalIgnoreCase)
                && !string.Equals(family, FontRegistryOptions.DefaultMonoFamily, StringComparison.OrdinalIgnoreCase)
                && !string.Equals(family, FontRegistryOptions.DefaultCjkFamily, StringComparison.OrdinalIgnoreCase)
                && !string.Equals(family, FontRegistryOptions.DefaultEmojiFamily, StringComparison.OrdinalIgnoreCase)
                && !string.Equals(tf.FamilyName, queryName, StringComparison.OrdinalIgnoreCase))
            {
                tf.Dispose();
                return null;
            }

            var weight = skStyle.Weight;
            var style = skStyle.Slant == SKFontStyleSlant.Italic ? TextFontStyle.Italic : TextFontStyle.Normal;
            var coverage = string.Equals(family, FontRegistryOptions.DefaultEmojiFamily, StringComparison.OrdinalIgnoreCase)
                ? FontScriptCoverage.Emoji
                : FontScriptCoverage.All;
            _faces.Add(new FaceEntry(family, weight, style, coverage, tf, OwnsTypeface: true));
            return tf;
        }
        catch
        {
            return null;
        }
    }

    private bool TryMaterializeLocked(FontRegistration reg, out long bytesLoaded)
    {
        bytesLoaded = 0L;
        if (_registeredKeys.Contains(reg.DeduplicationKey)) return false;

        SKTypeface? typeface = null;
        try
        {
            if (!reg.FontData.IsEmpty)
            {
                bytesLoaded = reg.FontData.Length;
                using var data = SKData.CreateCopy(reg.FontData.Span);
                typeface = SKTypeface.FromData(data);
            }
            else if (!string.IsNullOrWhiteSpace(reg.FilePath) && File.Exists(reg.FilePath))
            {
                bytesLoaded = new FileInfo(reg.FilePath).Length;
                typeface = SKTypeface.FromFile(reg.FilePath);
            }
        }
        catch
        {
            typeface?.Dispose();
            typeface = null;
        }

        if (typeface is null)
        {
            return false;
        }

        _faces.Add(new FaceEntry(reg.FamilyAlias, reg.Weight > 0 ? reg.Weight : 400, reg.Style, reg.ScriptCoverage, typeface, OwnsTypeface: true));
        _registeredKeys.Add(reg.DeduplicationKey);
        _loadedFamilies.Add(reg.FamilyAlias);
        if ((reg.ScriptCoverage & FontScriptCoverage.Cjk) != 0)
        {
            _cjkLoaded = true;
        }
        if ((reg.ScriptCoverage & FontScriptCoverage.Emoji) != 0)
        {
            _emojiLoaded = true;
        }

        return true;
    }

    private void InvalidateResolveCacheLocked()
    {
        _resolveCache.Clear();
        Interlocked.Increment(ref _fontEpoch);
    }

    private void AddFamilyCoverageLocked(string family, FontScriptCoverage coverage)
    {
        if (_familyCoverage.TryGetValue(family, out var existing))
        {
            _familyCoverage[family] = existing | coverage;
        }
        else
        {
            _familyCoverage[family] = coverage;
        }
    }

    private void QueueDeferredIfAbsentLocked(FontRegistration reg)
    {
        for (var i = 0; i < _deferred.Count; i++)
        {
            if (string.Equals(_deferred[i].DeduplicationKey, reg.DeduplicationKey, StringComparison.OrdinalIgnoreCase))
            {
                return;
            }
        }
        _deferred.Add(reg);
    }

    private void RemoveDeferredByKeyLocked(string key)
    {
        for (var i = _deferred.Count - 1; i >= 0; i--)
        {
            if (string.Equals(_deferred[i].DeduplicationKey, key, StringComparison.OrdinalIgnoreCase))
            {
                _deferred.RemoveAt(i);
            }
        }
    }

    private static bool TryAddSystemFont(
        List<FontRegistration> list,
        string fontsDir,
        string fileName,
        string familyAlias,
        bool lazyLoad,
        FontScriptCoverage coverage,
        int weight,
        TextFontStyle style)
    {
        var path = Path.Combine(fontsDir, fileName);
        if (!File.Exists(path)) return false;
        list.Add(new FontRegistration(familyAlias, path, default, lazyLoad, coverage, weight, style));
        return true;
    }

    private static void TryAddFirstExisting(
        List<FontRegistration> list,
        ReadOnlySpan<string> paths,
        string familyAlias,
        bool lazyLoad,
        FontScriptCoverage coverage,
        int weight,
        TextFontStyle style)
    {
        for (var i = 0; i < paths.Length; i++)
        {
            if (File.Exists(paths[i]))
            {
                list.Add(new FontRegistration(familyAlias, paths[i], default, lazyLoad, coverage, weight, style));
                return;
            }
        }
    }

    private static bool ShouldMaterialize(FontRegistration reg, bool needsCjk, bool needsEmoji, IReadOnlyList<string>? fallbackChain)
    {
        if (needsCjk && (reg.ScriptCoverage & FontScriptCoverage.Cjk) != 0)
        {
            return true;
        }

        if (needsEmoji && (reg.ScriptCoverage & FontScriptCoverage.Emoji) != 0)
        {
            return true;
        }

        if (fallbackChain is not null)
        {
            for (var i = 0; i < fallbackChain.Count; i++)
            {
                if (!string.Equals(fallbackChain[i], reg.FamilyAlias, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                if ((reg.ScriptCoverage & (FontScriptCoverage.Cjk | FontScriptCoverage.Emoji)) == 0 || i == 0)
                {
                    return true;
                }
            }
        }

        return false;
    }

    internal static SKFontStyle ToSkFontStyle(int weight, TextFontStyle style)
    {
        var skWeight = weight switch
        {
            <= 150 => SKFontStyleWeight.Thin,
            <= 250 => SKFontStyleWeight.ExtraLight,
            <= 350 => SKFontStyleWeight.Light,
            <= 450 => SKFontStyleWeight.Normal,
            <= 550 => SKFontStyleWeight.Medium,
            <= 650 => SKFontStyleWeight.SemiBold,
            <= 750 => SKFontStyleWeight.Bold,
            <= 850 => SKFontStyleWeight.ExtraBold,
            _ => SKFontStyleWeight.Black
        };
        var skSlant = style == TextFontStyle.Italic ? SKFontStyleSlant.Italic : SKFontStyleSlant.Upright;
        return new SKFontStyle(skWeight, SKFontStyleWidth.Normal, skSlant);
    }
}
