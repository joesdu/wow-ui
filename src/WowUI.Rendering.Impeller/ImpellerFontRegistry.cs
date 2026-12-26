using System.Buffers;
using System.Diagnostics;
using System.IO.MemoryMappedFiles;
using Avalonia.NImpeller;
using WowUI.Rendering.Abstractions;

namespace WowUI.Rendering.Impeller;

/// <summary>Target operating system family used by <see cref="ImpellerFontRegistry"/> system font discovery.</summary>
internal enum SystemFontPlatform : byte
{
    Windows = 1,
    MacOS = 2,
    Linux = 3,
    Android = 4,
    IOS = 5,
    Other = 6
}

/// <summary>Snapshot of startup and lazy on-demand font registration metrics.</summary>
public readonly record struct FontRegistryMetrics(
    double StartupReadMs,
    double StartupRegisterMs,
    long StartupBytesLoaded,
    int StartupFontsLoaded,
    double LazyLoadMs,
    long LazyBytesLoaded,
    int LazyFontsLoaded,
    int DeferredFontsPending,
    bool IsCjkLoaded,
    bool IsEmojiLoaded = false);

/// <summary>
/// Manages configurable eager and lazy/on-demand font registrations and script coverage metadata.
/// Wraps the process-shared <see cref="ImpellerTypographyContext"/> singleton (which is never disposed per AGENTS.md §4.5)
/// in live GPU mode, and maintains an isolated logical registry per backend in headless mode for deterministic unit tests.
/// </summary>
internal sealed class ImpellerFontRegistry
{
    // Process-shared native typography singleton (Avalonia.NImpeller 3.50.0.7 workaround; intentionally never disposed).
    // Note: Avalonia.NImpeller.ImpellerTypographyContext.RegisterFont copies source bytes into its own native allocation
    // managed by FreeFontData, so source buffers must be disposed immediately instead of retained in a duplicate static list.
    private static readonly Lock s_nativeLock = new();
    internal static Lock NativeTypographyLock => s_nativeLock;
    private static ImpellerTypographyContext? s_sharedTypography;
    private static int s_nativeRegisteredFontCount;
    private static readonly HashSet<string> s_nativeRegisteredKeys = new(StringComparer.OrdinalIgnoreCase);
    private static readonly HashSet<string> s_nativeLoadedFamilies = new(StringComparer.OrdinalIgnoreCase);
    private static readonly HashSet<string> s_nativeAssetFamilies = new(StringComparer.OrdinalIgnoreCase);
    private static readonly Dictionary<string, string> s_nativeDirectWriteAliases = new(StringComparer.OrdinalIgnoreCase);
    private static readonly Dictionary<string, FontScriptCoverage> s_nativeFamilyCoverage = new(StringComparer.OrdinalIgnoreCase);
    private static readonly List<FontRegistration> s_nativeDeferred = new();
    private static string s_sharedPrimaryFamily = FontRegistryOptions.DefaultSansFamily;
    private static long s_nativeStartupBytes;
    private static int s_nativeStartupFonts;
    private static bool s_nativeCjkLoaded;
    private static bool s_nativeEmojiLoaded;

    // Per-instance headless / configured state
    private readonly Lock _instanceLock = new();
    private readonly FontRegistryOptions _options;
    private readonly HashSet<string> _headlessRegisteredKeys = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _headlessLoadedFamilies = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, FontScriptCoverage> _headlessFamilyCoverage = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<FontRegistration> _headlessDeferred = new();
    private bool _headlessCjkLoaded;
    private bool _headlessEmojiLoaded;
    private int _headlessLoadedCount;
    private long _headlessBytesLoaded;

    private bool _isNativeAttached;
    private double _lazyLoadMs;
    private long _lazyBytesLoaded;
    private int _lazyFontsLoaded;

    public ImpellerFontRegistry(FontRegistryOptions? options)
    {
        _options = options ?? FontRegistryOptions.Default;
        InitializeHeadlessCatalog();
    }

    public FontRegistryOptions Options => _options;

    public string PrimaryFamily => _isNativeAttached ? s_sharedPrimaryFamily : _options.PrimaryFamily;

    public bool IsCjkLoaded
    {
        get
        {
            if (_isNativeAttached)
            {
                lock (s_nativeLock) { return s_nativeCjkLoaded; }
            }

            lock (_instanceLock) { return _headlessCjkLoaded; }
        }
    }

    public bool IsEmojiLoaded
    {
        get
        {
            if (_isNativeAttached)
            {
                lock (s_nativeLock) { return s_nativeEmojiLoaded; }
            }

            lock (_instanceLock) { return _headlessEmojiLoaded; }
        }
    }

    public int RegisteredFontCount
    {
        get
        {
            if (_isNativeAttached)
            {
                lock (s_nativeLock) { return s_nativeRegisteredFontCount; }
            }

            lock (_instanceLock) { return _headlessLoadedCount; }
        }
    }

    /// <summary>
    /// Resolves a logical WowUI font family alias (e.g. <c>WowUISans</c>, <c>WowUIMono</c>, <c>WowUICjk</c>, <c>WowUIEmoji</c>)
    /// to its Windows DirectWrite system family name when served directly by the OS font manager.
    /// Caller must hold <see cref="NativeTypographyLock"/>.
    /// </summary>
    public string ResolveNativeFontFamilyLocked(string family)
    {
        if (_isNativeAttached
            && !string.IsNullOrEmpty(family)
            && !s_nativeAssetFamilies.Contains(family)
            && s_nativeDirectWriteAliases.TryGetValue(family, out var systemFamily))
        {
            return systemFamily;
        }

        return family;
    }

    public int DeferredFontCount
    {
        get
        {
            if (_isNativeAttached)
            {
                lock (s_nativeLock) { return s_nativeDeferred.Count; }
            }

            lock (_instanceLock) { return _headlessDeferred.Count; }
        }
    }

    public double LazyFontLoadMs
    {
        get { lock (_instanceLock) { return _lazyLoadMs; } }
    }

    public long LazyFontBytesLoaded
    {
        get { lock (_instanceLock) { return _lazyBytesLoaded; } }
    }

    public int LazyFontsLoadedCount
    {
        get { lock (_instanceLock) { return _lazyFontsLoaded; } }
    }

    public IReadOnlyList<string> GetRegisteredFamilies()
    {
        if (_isNativeAttached)
        {
            lock (s_nativeLock)
            {
                return s_nativeLoadedFamilies.ToArray();
            }
        }

        lock (_instanceLock)
        {
            return _headlessLoadedFamilies.ToArray();
        }
    }

    public FontScriptCoverage GetFamilyCoverage(string family)
    {
        if (string.IsNullOrWhiteSpace(family)) return FontScriptCoverage.None;

        if (_isNativeAttached)
        {
            lock (s_nativeLock)
            {
                return s_nativeFamilyCoverage.TryGetValue(family, out var cov) ? cov : FontScriptCoverage.None;
            }
        }

        lock (_instanceLock)
        {
            return _headlessFamilyCoverage.TryGetValue(family, out var cov) ? cov : FontScriptCoverage.None;
        }
    }

    public (ImpellerTypographyContext Typography, string PrimaryFamily, double FontReadMs, double FontRegisterMs, long FontBytes, int FontsLoaded) AttachNative()
    {
        lock (s_nativeLock)
        {
            double readMs = 0.0;
            double regMs = 0.0;
            long bytesAdded = 0;
            int fontsAdded = 0;

            if (s_sharedTypography is null)
            {
                var tNew0 = Stopwatch.GetTimestamp();
                s_sharedTypography = ImpellerTypographyContext.New()
                    ?? throw new InvalidOperationException("ImpellerTypographyContext.New() returned null.");
                regMs += ElapsedMs(tNew0, Stopwatch.GetTimestamp());
                s_sharedPrimaryFamily = _options.PrimaryFamily;
            }

            var registrations = CollectConfiguredRegistrations();
            for (var i = 0; i < registrations.Count; i++)
            {
                var reg = registrations[i];
                AddFamilyCoverage(s_nativeFamilyCoverage, reg.FamilyAlias, reg.ScriptCoverage);

                if (s_nativeRegisteredKeys.Contains(reg.DeduplicationKey))
                {
                    continue;
                }

                if (reg.LazyLoad)
                {
                    QueueDeferredIfAbsent(s_nativeDeferred, reg);
                }
                else
                {
                    RemoveDeferredByKey(s_nativeDeferred, reg.DeduplicationKey);
                    if (TryLoadNativeRegistrationLocked(s_sharedTypography, reg, ref readMs, ref regMs, ref bytesAdded))
                    {
                        fontsAdded++;
                    }
                }
            }

            if (s_nativeStartupFonts == 0 && fontsAdded > 0)
            {
                s_nativeStartupFonts = fontsAdded;
                s_nativeStartupBytes = bytesAdded;
            }

            _isNativeAttached = true;
            return (s_sharedTypography, s_sharedPrimaryFamily, readMs, regMs, bytesAdded > 0 ? bytesAdded : s_nativeStartupBytes, s_nativeRegisteredFontCount);
        }
    }

    public void DetachNative()
    {
        _isNativeAttached = false;
    }

    /// <summary>Registers a font at runtime (either immediately or queued for lazy on-demand loading).</summary>
    public bool RegisterFont(FontRegistration registration)
    {
        ArgumentNullException.ThrowIfNull(registration);
        if (string.IsNullOrWhiteSpace(registration.FamilyAlias))
            throw new ArgumentException("Font family alias cannot be empty.", nameof(registration));

        if (_isNativeAttached)
        {
            lock (s_nativeLock)
            {
                if (s_sharedTypography is null) return false;
                AddFamilyCoverage(s_nativeFamilyCoverage, registration.FamilyAlias, registration.ScriptCoverage);
                if (s_nativeRegisteredKeys.Contains(registration.DeduplicationKey)) return true;

                if (registration.LazyLoad)
                {
                    QueueDeferredIfAbsent(s_nativeDeferred, registration);
                    return true;
                }

                RemoveDeferredByKey(s_nativeDeferred, registration.DeduplicationKey);
                double readMs = 0.0;
                double regMs = 0.0;
                long bytes = 0;
                return TryLoadNativeRegistrationLocked(s_sharedTypography, registration, ref readMs, ref regMs, ref bytes);
            }
        }

        lock (_instanceLock)
        {
            AddFamilyCoverage(_headlessFamilyCoverage, registration.FamilyAlias, registration.ScriptCoverage);
            if (_headlessRegisteredKeys.Contains(registration.DeduplicationKey)) return true;

            if (registration.LazyLoad)
            {
                QueueDeferredIfAbsent(_headlessDeferred, registration);
                return true;
            }

            RemoveDeferredByKey(_headlessDeferred, registration.DeduplicationKey);
            return LoadHeadlessRegistrationLocked(registration, out _);
        }
    }

    /// <summary>
    /// Ensures any deferred fonts needed by <paramref name="text"/> (e.g. CJK or color emoji glyphs) or explicitly named in
    /// <paramref name="fallbackChain"/> are loaded before paragraph shaping. Returns true if at least one font was newly materialized.
    /// </summary>
    public bool EnsureFontsLoadedFor(
        ReadOnlySpan<char> text,
        IReadOnlyList<string>? fallbackChain = null,
        bool forceCjk = false,
        bool forceEmoji = false)
    {
        var needsCjk = forceCjk || FontFallbackResolver.ContainsCjkOrWideGlyph(text);
        var needsEmoji = forceEmoji || FontFallbackResolver.ContainsEmojiGlyph(text);
        if (!needsCjk && !needsEmoji && (fallbackChain is null || fallbackChain.Count == 0))
        {
            return false;
        }

        if (_isNativeAttached)
        {
            double addedMs = 0.0;
            long addedBytes = 0;
            int addedCount = 0;

            lock (s_nativeLock)
            {
                if (s_sharedTypography is null || s_nativeDeferred.Count == 0)
                {
                    return false;
                }

                for (var i = s_nativeDeferred.Count - 1; i >= 0; i--)
                {
                    var reg = s_nativeDeferred[i];
                    if (!ShouldMaterialize(reg, needsCjk, needsEmoji, fallbackChain))
                    {
                        continue;
                    }

                    s_nativeDeferred.RemoveAt(i);
                    if (s_nativeRegisteredKeys.Contains(reg.DeduplicationKey))
                    {
                        continue;
                    }

                    double readMs = 0.0;
                    double regMs = 0.0;
                    long bytes = 0;
                    if (TryLoadNativeRegistrationLocked(s_sharedTypography, reg, ref readMs, ref regMs, ref bytes))
                    {
                        addedMs += readMs + regMs;
                        addedBytes += bytes;
                        addedCount++;
                    }
                }
            }

            if (addedCount > 0)
            {
                lock (_instanceLock)
                {
                    _lazyLoadMs += addedMs;
                    _lazyBytesLoaded += addedBytes;
                    _lazyFontsLoaded += addedCount;
                }
                return true;
            }

            return false;
        }

        lock (_instanceLock)
        {
            if (_headlessDeferred.Count == 0) return false;
            var materialized = false;
            for (var i = _headlessDeferred.Count - 1; i >= 0; i--)
            {
                var reg = _headlessDeferred[i];
                if (!ShouldMaterialize(reg, needsCjk, needsEmoji, fallbackChain))
                {
                    continue;
                }

                _headlessDeferred.RemoveAt(i);
                var t0 = Stopwatch.GetTimestamp();
                if (LoadHeadlessRegistrationLocked(reg, out var bytes))
                {
                    _lazyLoadMs += ElapsedMs(t0, Stopwatch.GetTimestamp());
                    _lazyBytesLoaded += bytes;
                    _lazyFontsLoaded++;
                    materialized = true;
                }
            }
            return materialized;
        }
    }

    public bool EnsureCjkFontsLoaded()
        => EnsureFontsLoadedFor(ReadOnlySpan<char>.Empty, fallbackChain: null, forceCjk: true, forceEmoji: false) || IsCjkLoaded;

    public bool EnsureEmojiFontsLoaded()
        => EnsureFontsLoadedFor(ReadOnlySpan<char>.Empty, fallbackChain: null, forceCjk: false, forceEmoji: true) || IsEmojiLoaded;

    private void InitializeHeadlessCatalog()
    {
        lock (_instanceLock)
        {
            var registrations = CollectConfiguredRegistrations();
            for (var i = 0; i < registrations.Count; i++)
            {
                var reg = registrations[i];
                AddFamilyCoverage(_headlessFamilyCoverage, reg.FamilyAlias, reg.ScriptCoverage);
                if (reg.LazyLoad)
                {
                    QueueDeferredIfAbsent(_headlessDeferred, reg);
                }
                else
                {
                    LoadHeadlessRegistrationLocked(reg, out _);
                }
            }
        }
    }

    private static readonly string[] s_macOsSansPrimaryCandidates =
    [
        "/System/Library/Fonts/SFNS.ttf",
        "/System/Library/Fonts/SFNSDisplay.ttf",
        "/System/Library/Fonts/HelveticaNeue.ttc",
        "/System/Library/Fonts/Helvetica.ttc",
        "/Library/Fonts/Arial.ttf",
        "/System/Library/Fonts/Supplemental/Arial.ttf"
    ];

    private static readonly string[] s_macOsSansBoldCandidates =
    [
        "/System/Library/Fonts/Supplemental/Arial Bold.ttf",
        "/Library/Fonts/Arial Bold.ttf"
    ];

    private static readonly string[] s_macOsSansItalicCandidates =
    [
        "/System/Library/Fonts/SFNSItalic.ttf",
        "/System/Library/Fonts/Supplemental/Arial Italic.ttf"
    ];

    private static readonly string[] s_macOsMonoCandidates =
    [
        "/System/Library/Fonts/SFNSMono.ttf",
        "/System/Library/Fonts/Menlo.ttc",
        "/System/Library/Fonts/Monaco.ttf",
        "/Library/Fonts/Courier New.ttf"
    ];

    private static readonly string[] s_macOsCjkCandidates =
    [
        "/System/Library/Fonts/PingFang.ttc",
        "/System/Library/Fonts/STHeiti Medium.ttc",
        "/System/Library/Fonts/Hiragino Sans GB.ttc",
        "/System/Library/Fonts/Supplemental/Songti.ttc",
        "/Library/Fonts/PingFang.ttc"
    ];

    private static readonly string[] s_macOsEmojiCandidates =
    [
        "/System/Library/Fonts/Apple Color Emoji.ttc"
    ];

    private static readonly string[] s_linuxSansPrimaryCandidates =
    [
        "/usr/share/fonts/truetype/noto/NotoSans-Regular.ttf",
        "/usr/share/fonts/noto/NotoSans-Regular.ttf",
        "/usr/share/fonts/truetype/dejavu/DejaVuSans.ttf",
        "/usr/share/fonts/TTF/DejaVuSans.ttf",
        "/usr/share/fonts/dejavu/DejaVuSans.ttf",
        "/usr/share/fonts/truetype/liberation/LiberationSans-Regular.ttf",
        "/usr/share/fonts/liberation/LiberationSans-Regular.ttf"
    ];

    private static readonly string[] s_linuxSansBoldCandidates =
    [
        "/usr/share/fonts/truetype/noto/NotoSans-Bold.ttf",
        "/usr/share/fonts/noto/NotoSans-Bold.ttf",
        "/usr/share/fonts/truetype/dejavu/DejaVuSans-Bold.ttf",
        "/usr/share/fonts/TTF/DejaVuSans-Bold.ttf",
        "/usr/share/fonts/truetype/liberation/LiberationSans-Bold.ttf"
    ];

    private static readonly string[] s_linuxSansItalicCandidates =
    [
        "/usr/share/fonts/truetype/noto/NotoSans-Italic.ttf",
        "/usr/share/fonts/truetype/dejavu/DejaVuSans-Oblique.ttf",
        "/usr/share/fonts/TTF/DejaVuSans-Oblique.ttf"
    ];

    private static readonly string[] s_linuxMonoCandidates =
    [
        "/usr/share/fonts/truetype/dejavu/DejaVuSansMono.ttf",
        "/usr/share/fonts/TTF/DejaVuSansMono.ttf",
        "/usr/share/fonts/truetype/noto/NotoSansMono-Regular.ttf",
        "/usr/share/fonts/truetype/liberation/LiberationMono-Regular.ttf"
    ];

    private static readonly string[] s_linuxCjkCandidates =
    [
        "/usr/share/fonts/opentype/noto/NotoSansCJK-Regular.ttc",
        "/usr/share/fonts/noto-cjk/NotoSansCJK-Regular.ttc",
        "/usr/share/fonts/truetype/noto/NotoSansCJK-Regular.ttc",
        "/usr/share/fonts/TTF/NotoSansCJK-Regular.ttc",
        "/usr/share/fonts/google-noto-cjk/NotoSansCJK-Regular.ttc",
        "/usr/share/fonts/truetype/wqy/wqy-zenhei.ttc",
        "/usr/share/fonts/truetype/droid/DroidSansFallbackFull.ttf"
    ];

    private static readonly string[] s_linuxEmojiCandidates =
    [
        "/usr/share/fonts/truetype/noto/NotoColorEmoji.ttf",
        "/usr/share/fonts/noto/NotoColorEmoji.ttf",
        "/usr/share/fonts/google-noto-emoji-fonts/NotoColorEmoji.ttf",
        "/usr/share/fonts/noto-emoji/NotoColorEmoji.ttf",
        "/usr/share/fonts/truetype/emoji/NotoColorEmoji.ttf",
        "/usr/share/fonts/TTF/NotoColorEmoji.ttf",
        "/usr/share/fonts/truetype/twemoji/TwemojiMozilla.ttf"
    ];

    private static readonly string[] s_androidSansPrimaryCandidates =
    [
        "/system/fonts/Roboto-Regular.ttf",
        "/system/fonts/RobotoStatic-Regular.ttf",
        "/system/fonts/DroidSans.ttf",
        "/system/fonts/NotoSans-Regular.ttf"
    ];

    private static readonly string[] s_androidSansBoldCandidates =
    [
        "/system/fonts/Roboto-Bold.ttf",
        "/system/fonts/RobotoStatic-Bold.ttf",
        "/system/fonts/DroidSans-Bold.ttf"
    ];

    private static readonly string[] s_androidSansItalicCandidates =
    [
        "/system/fonts/Roboto-Italic.ttf",
        "/system/fonts/RobotoStatic-Italic.ttf"
    ];

    private static readonly string[] s_androidMonoCandidates =
    [
        "/system/fonts/DroidSansMono.ttf",
        "/system/fonts/RobotoMono-Regular.ttf",
        "/system/fonts/CutiveMono.ttf"
    ];

    private static readonly string[] s_androidCjkCandidates =
    [
        "/system/fonts/NotoSansCJK-Regular.ttc",
        "/system/fonts/NotoSansSC-Regular.otf",
        "/system/fonts/DroidSansFallback.ttf"
    ];

    private static readonly string[] s_androidEmojiCandidates =
    [
        "/system/fonts/NotoColorEmoji.ttf",
        "/system/fonts/NotoColorEmojiFlags.ttf",
        "/system/fonts/SamsungColorEmoji.ttf"
    ];

    private static readonly string[] s_iosSansPrimaryCandidates =
    [
        "/System/Library/Fonts/CoreUI/SFUI.ttf",
        "/System/Library/Fonts/Core/SFUI.ttf",
        "/System/Library/Fonts/Core/SFNS.ttf",
        "/System/Library/Fonts/Core/HelveticaNeue.ttc",
        "/System/Library/Fonts/Core/Helvetica.ttc",
        "/System/Library/Fonts/Core/Avenir.ttc",
        // iOS Simulator shares the macOS host filesystem root for /System/Library/Fonts.
        "/System/Library/Fonts/SFNS.ttf",
        "/System/Library/Fonts/HelveticaNeue.ttc",
        "/System/Library/Fonts/Helvetica.ttc",
        "/System/Library/Fonts/Supplemental/Arial.ttf"
    ];

    private static readonly string[] s_iosSansBoldCandidates =
    [
        "/System/Library/Fonts/CoreUI/SFUI.ttf",
        "/System/Library/Fonts/Core/HelveticaNeue.ttc",
        "/System/Library/Fonts/Core/Helvetica.ttc",
        "/System/Library/Fonts/Supplemental/Arial Bold.ttf"
    ];

    private static readonly string[] s_iosSansItalicCandidates =
    [
        "/System/Library/Fonts/CoreUI/SFUIItalic.ttf",
        "/System/Library/Fonts/Core/HelveticaNeue.ttc",
        "/System/Library/Fonts/SFNSItalic.ttf",
        "/System/Library/Fonts/Supplemental/Arial Italic.ttf"
    ];

    private static readonly string[] s_iosMonoCandidates =
    [
        "/System/Library/Fonts/Core/Menlo.ttc",
        "/System/Library/Fonts/Core/Courier.ttc",
        "/System/Library/Fonts/CoreAddition/CourierNew.ttf",
        "/System/Library/Fonts/SFNSMono.ttf",
        "/System/Library/Fonts/Menlo.ttc"
    ];

    private static readonly string[] s_iosCjkCandidates =
    [
        "/System/Library/Fonts/LanguageSupport/PingFang.ttc",
        "/System/Library/Fonts/Core/PingFang.ttc",
        "/System/Library/Fonts/LanguageSupport/STHeiti-Medium.ttc",
        "/System/Library/Fonts/PingFang.ttc",
        "/System/Library/Fonts/STHeiti Medium.ttc"
    ];

    private static readonly string[] s_iosEmojiCandidates =
    [
        "/System/Library/Fonts/Core/AppleColorEmoji@2x.ttc",
        "/System/Library/Fonts/Core/AppleColorEmoji-160px.ttc",
        "/System/Library/Fonts/Core/AppleColorEmoji.ttc",
        "/System/Library/Fonts/Apple Color Emoji.ttc"
    ];

    private List<FontRegistration> CollectConfiguredRegistrations()
    {
        var platform = OperatingSystem.IsWindows() ? SystemFontPlatform.Windows :
            OperatingSystem.IsIOS() ? SystemFontPlatform.IOS :
            OperatingSystem.IsMacOS() ? SystemFontPlatform.MacOS :
            OperatingSystem.IsAndroid() ? SystemFontPlatform.Android :
            OperatingSystem.IsLinux() ? SystemFontPlatform.Linux :
            SystemFontPlatform.Other;

        var windowsFontsDir = platform == SystemFontPlatform.Windows
            ? Environment.GetFolderPath(Environment.SpecialFolder.Fonts)
            : null;

        return DiscoverSystemFonts(platform, _options, File.Exists, Directory.Exists, windowsFontsDir);
    }

    internal static List<FontRegistration> DiscoverSystemFonts(
        SystemFontPlatform platform,
        FontRegistryOptions options,
        Func<string, bool> fileExists,
        Func<string, bool>? directoryExists = null,
        string? windowsFontsDirectory = null)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(fileExists);

        var list = new List<FontRegistration>(10);

        if (options.IncludeSystemDefaultFonts)
        {
            if (platform == SystemFontPlatform.Windows)
            {
                var dirExists = directoryExists ?? Directory.Exists;
                if (!string.IsNullOrEmpty(windowsFontsDirectory) && dirExists(windowsFontsDirectory))
                {
                    var primary = options.PrimaryFamily;
                    var hasSegoe = TryAddSystemFont(list, windowsFontsDirectory, "segoeui.ttf", primary, lazyLoad: false, FontScriptCoverage.Latin, weight: 400, TextFontStyle.Normal, fileExists);
                    TryAddSystemFont(list, windowsFontsDirectory, "segoeuib.ttf", primary, lazyLoad: false, FontScriptCoverage.Latin, weight: 700, TextFontStyle.Normal, fileExists);
                    TryAddSystemFont(list, windowsFontsDirectory, "segoeuii.ttf", primary, lazyLoad: false, FontScriptCoverage.Latin, weight: 400, TextFontStyle.Italic, fileExists);
                    TryAddSystemFont(list, windowsFontsDirectory, "segoeuiz.ttf", primary, lazyLoad: false, FontScriptCoverage.Latin, weight: 700, TextFontStyle.Italic, fileExists);
                    if (!hasSegoe)
                    {
                        TryAddSystemFont(list, windowsFontsDirectory, "arial.ttf", primary, lazyLoad: false, FontScriptCoverage.Latin, weight: 400, TextFontStyle.Normal, fileExists);
                    }

                    TryAddSystemFont(list, windowsFontsDirectory, "consola.ttf", FontRegistryOptions.DefaultMonoFamily, lazyLoad: false, FontScriptCoverage.Monospace | FontScriptCoverage.Latin, weight: 400, TextFontStyle.Normal, fileExists);

                    // Large CJK font (~19 MB Microsoft YaHei): deferred when LazyLoadCjkFonts is enabled (TD-15 optimization).
                    if (!TryAddSystemFont(list, windowsFontsDirectory, "msyh.ttc", FontRegistryOptions.DefaultCjkFamily, lazyLoad: options.LazyLoadCjkFonts, FontScriptCoverage.Cjk | FontScriptCoverage.Latin, weight: 400, TextFontStyle.Normal, fileExists))
                    {
                        TryAddSystemFont(list, windowsFontsDirectory, "simhei.ttf", FontRegistryOptions.DefaultCjkFamily, lazyLoad: options.LazyLoadCjkFonts, FontScriptCoverage.Cjk | FontScriptCoverage.Latin, weight: 400, TextFontStyle.Normal, fileExists);
                    }

                    // Large color emoji font (~12.3 MB Segoe UI Emoji): deferred when LazyLoadEmojiFonts is enabled (TD-15 optimization).
                    if (!TryAddSystemFont(list, windowsFontsDirectory, "seguiemj.ttf", FontRegistryOptions.DefaultEmojiFamily, lazyLoad: options.LazyLoadEmojiFonts, FontScriptCoverage.Emoji, weight: 400, TextFontStyle.Normal, fileExists))
                    {
                        list.Add(new FontRegistration(FontRegistryOptions.DefaultEmojiFamily, FilePath: null, LazyLoad: options.LazyLoadEmojiFonts, ScriptCoverage: FontScriptCoverage.Emoji));
                    }
                }
                else
                {
                    AddMetadataFallbackFonts(list, options);
                }
            }
            else if (platform == SystemFontPlatform.MacOS)
            {
                DiscoverUnixPlatformFonts(
                    list,
                    options,
                    s_macOsSansPrimaryCandidates,
                    s_macOsSansBoldCandidates,
                    s_macOsSansItalicCandidates,
                    s_macOsMonoCandidates,
                    s_macOsCjkCandidates,
                    s_macOsEmojiCandidates,
                    fileExists);
            }
            else if (platform == SystemFontPlatform.Linux)
            {
                DiscoverUnixPlatformFonts(
                    list,
                    options,
                    s_linuxSansPrimaryCandidates,
                    s_linuxSansBoldCandidates,
                    s_linuxSansItalicCandidates,
                    s_linuxMonoCandidates,
                    s_linuxCjkCandidates,
                    s_linuxEmojiCandidates,
                    fileExists);
            }
            else if (platform == SystemFontPlatform.Android)
            {
                DiscoverUnixPlatformFonts(
                    list,
                    options,
                    s_androidSansPrimaryCandidates,
                    s_androidSansBoldCandidates,
                    s_androidSansItalicCandidates,
                    s_androidMonoCandidates,
                    s_androidCjkCandidates,
                    s_androidEmojiCandidates,
                    fileExists);
            }
            else if (platform == SystemFontPlatform.IOS)
            {
                DiscoverUnixPlatformFonts(
                    list,
                    options,
                    s_iosSansPrimaryCandidates,
                    s_iosSansBoldCandidates,
                    s_iosSansItalicCandidates,
                    s_iosMonoCandidates,
                    s_iosCjkCandidates,
                    s_iosEmojiCandidates,
                    fileExists);
            }
            else
            {
                AddMetadataFallbackFonts(list, options);
            }
        }

        if (options.CustomFonts is { Count: > 0 } custom)
        {
            for (var i = 0; i < custom.Count; i++)
            {
                list.Add(custom[i]);
            }
        }

        return list;
    }

    private static void DiscoverUnixPlatformFonts(
        List<FontRegistration> list,
        FontRegistryOptions options,
        string[] sansPrimaryCandidates,
        string[] sansBoldCandidates,
        string[] sansItalicCandidates,
        string[] monoCandidates,
        string[] cjkCandidates,
        string[] emojiCandidates,
        Func<string, bool> fileExists)
    {
        var primary = options.PrimaryFamily;
        var hasSans = TryAddFirstExistingFont(list, sansPrimaryCandidates, primary, lazyLoad: false, FontScriptCoverage.Latin, weight: 400, TextFontStyle.Normal, fileExists);
        _ = TryAddFirstExistingFont(list, sansBoldCandidates, primary, lazyLoad: false, FontScriptCoverage.Latin, weight: 700, TextFontStyle.Normal, fileExists);
        _ = TryAddFirstExistingFont(list, sansItalicCandidates, primary, lazyLoad: false, FontScriptCoverage.Latin, weight: 400, TextFontStyle.Italic, fileExists);
        if (!hasSans)
        {
            list.Add(new FontRegistration(primary, FilePath: null, LazyLoad: false, ScriptCoverage: FontScriptCoverage.Latin));
        }

        var hasMono = TryAddFirstExistingFont(
            list,
            monoCandidates,
            FontRegistryOptions.DefaultMonoFamily,
            lazyLoad: false,
            FontScriptCoverage.Monospace | FontScriptCoverage.Latin,
            weight: 400,
            TextFontStyle.Normal,
            fileExists);
        if (!hasMono)
        {
            list.Add(new FontRegistration(FontRegistryOptions.DefaultMonoFamily, FilePath: null, LazyLoad: false, ScriptCoverage: FontScriptCoverage.Monospace | FontScriptCoverage.Latin));
        }

        var hasCjk = TryAddFirstExistingFont(
            list,
            cjkCandidates,
            FontRegistryOptions.DefaultCjkFamily,
            lazyLoad: options.LazyLoadCjkFonts,
            FontScriptCoverage.Cjk | FontScriptCoverage.Latin,
            weight: 400,
            TextFontStyle.Normal,
            fileExists);
        if (!hasCjk)
        {
            list.Add(new FontRegistration(FontRegistryOptions.DefaultCjkFamily, FilePath: null, LazyLoad: options.LazyLoadCjkFonts, ScriptCoverage: FontScriptCoverage.Cjk | FontScriptCoverage.Latin));
        }

        var hasEmoji = TryAddFirstExistingFont(
            list,
            emojiCandidates,
            FontRegistryOptions.DefaultEmojiFamily,
            lazyLoad: options.LazyLoadEmojiFonts,
            FontScriptCoverage.Emoji,
            weight: 400,
            TextFontStyle.Normal,
            fileExists);
        if (!hasEmoji)
        {
            list.Add(new FontRegistration(FontRegistryOptions.DefaultEmojiFamily, FilePath: null, LazyLoad: options.LazyLoadEmojiFonts, ScriptCoverage: FontScriptCoverage.Emoji));
        }
    }

    private static void AddMetadataFallbackFonts(List<FontRegistration> list, FontRegistryOptions options)
    {
        // Headless / minimal container fallback metadata so fallback chain and lazy CJK/emoji behavior remain deterministic.
        list.Add(new FontRegistration(options.PrimaryFamily, FilePath: null, LazyLoad: false, ScriptCoverage: FontScriptCoverage.Latin));
        list.Add(new FontRegistration(FontRegistryOptions.DefaultMonoFamily, FilePath: null, LazyLoad: false, ScriptCoverage: FontScriptCoverage.Monospace | FontScriptCoverage.Latin));
        list.Add(new FontRegistration(FontRegistryOptions.DefaultCjkFamily, FilePath: null, LazyLoad: options.LazyLoadCjkFonts, ScriptCoverage: FontScriptCoverage.Cjk | FontScriptCoverage.Latin));
        list.Add(new FontRegistration(FontRegistryOptions.DefaultEmojiFamily, FilePath: null, LazyLoad: options.LazyLoadEmojiFonts, ScriptCoverage: FontScriptCoverage.Emoji));
    }

    private static bool TryAddFirstExistingFont(
        List<FontRegistration> list,
        string[] candidatePaths,
        string familyAlias,
        bool lazyLoad,
        FontScriptCoverage coverage,
        int weight,
        TextFontStyle style,
        Func<string, bool> fileExists)
    {
        for (var i = 0; i < candidatePaths.Length; i++)
        {
            var path = candidatePaths[i];
            if (!fileExists(path)) continue;
            list.Add(new FontRegistration(familyAlias, path, default, lazyLoad, coverage, weight, style));
            return true;
        }

        return false;
    }

    private static bool TryAddSystemFont(
        List<FontRegistration> list,
        string fontsDir,
        string fileName,
        string familyAlias,
        bool lazyLoad,
        FontScriptCoverage coverage,
        int weight,
        TextFontStyle style,
        Func<string, bool> fileExists)
    {
        var path = Path.Combine(fontsDir, fileName);
        if (!fileExists(path)) return false;
        list.Add(new FontRegistration(familyAlias, path, default, lazyLoad, coverage, weight, style));
        return true;
    }

    internal static bool TryResolveWindowsDirectWriteSystemFamily(FontRegistration reg, string? windowsFontsDir, out string directWriteFamily)
    {
        directWriteFamily = string.Empty;
        if (!reg.FontData.IsEmpty || reg.StreamFactory is not null || string.IsNullOrWhiteSpace(reg.FilePath) || string.IsNullOrWhiteSpace(windowsFontsDir))
        {
            return false;
        }

        // Only delegate standard Windows system fonts living under %WINDIR%\Fonts to DirectWrite;
        // user-supplied custom fonts (even with matching filenames outside %WINDIR%\Fonts) still register as asset fonts.
        var dir = Path.GetDirectoryName(reg.FilePath);
        if (string.IsNullOrEmpty(dir)
            || !string.Equals(
                dir.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar),
                windowsFontsDir.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar),
                StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        var fileName = Path.GetFileName(reg.FilePath);
        if (string.Equals(fileName, "segoeui.ttf", StringComparison.OrdinalIgnoreCase)
            || string.Equals(fileName, "segoeuib.ttf", StringComparison.OrdinalIgnoreCase)
            || string.Equals(fileName, "segoeuii.ttf", StringComparison.OrdinalIgnoreCase)
            || string.Equals(fileName, "segoeuiz.ttf", StringComparison.OrdinalIgnoreCase))
        {
            directWriteFamily = "Segoe UI";
            return true;
        }
        if (string.Equals(fileName, "arial.ttf", StringComparison.OrdinalIgnoreCase))
        {
            directWriteFamily = "Arial";
            return true;
        }
        if (string.Equals(fileName, "consola.ttf", StringComparison.OrdinalIgnoreCase))
        {
            directWriteFamily = "Consolas";
            return true;
        }
        if (string.Equals(fileName, "msyh.ttc", StringComparison.OrdinalIgnoreCase))
        {
            directWriteFamily = "Microsoft YaHei";
            return true;
        }
        if (string.Equals(fileName, "simhei.ttf", StringComparison.OrdinalIgnoreCase))
        {
            directWriteFamily = "SimHei";
            return true;
        }
        if (string.Equals(fileName, "seguiemj.ttf", StringComparison.OrdinalIgnoreCase))
        {
            directWriteFamily = "Segoe UI Emoji";
            return true;
        }

        return false;
    }

    private static bool TryLoadNativeRegistrationLocked(
        ImpellerTypographyContext typo,
        FontRegistration reg,
        ref double readMs,
        ref double regMs,
        ref long totalBytes)
    {
        try
        {
            // On Windows, ImpellerTypographyContext already mounts DirectWrite's default system font manager,
            // which maps %WINDIR%\Fonts via OS-shared read-only pages (~0 PrivateBytes, 0 ms I/O) instead of copying
            // multi-megabyte font files (msyh.ttc ~19 MB, seguiemj.ttf ~12 MB) into private unmanaged heap memory.
            if (OperatingSystem.IsWindows()
                && !s_nativeAssetFamilies.Contains(reg.FamilyAlias)
                && TryResolveWindowsDirectWriteSystemFamily(
                    reg,
                    Environment.GetFolderPath(Environment.SpecialFolder.Fonts),
                    out var directWriteFamily))
            {
                s_nativeDirectWriteAliases[reg.FamilyAlias] = directWriteFamily;
                s_nativeRegisteredKeys.Add(reg.DeduplicationKey);
                s_nativeLoadedFamilies.Add(reg.FamilyAlias);
                s_nativeRegisteredFontCount++;
                if ((reg.ScriptCoverage & FontScriptCoverage.Cjk) != 0)
                {
                    s_nativeCjkLoaded = true;
                }
                if ((reg.ScriptCoverage & FontScriptCoverage.Emoji) != 0)
                {
                    s_nativeEmojiLoaded = true;
                }
                return true;
            }

            if (!reg.FontData.IsEmpty)
            {
                var tReg0 = Stopwatch.GetTimestamp();
                using var mem = new ImpellerUnmanagedMemory(reg.FontData.Span);
                var registered = typo.RegisterFont(mem, reg.FamilyAlias);
                regMs += ElapsedMs(tReg0, Stopwatch.GetTimestamp());
                if (!registered) return false;

                RecordNativeAssetRegistrationLocked(reg, reg.FontData.Length, ref totalBytes);
                return true;
            }

            if (!string.IsNullOrWhiteSpace(reg.FilePath) && File.Exists(reg.FilePath))
            {
                // Prefer read-only MemoryMappedFile view over File.ReadAllBytes to avoid transient multi-MB managed LOH
                // allocations when registering custom or non-Windows disk fonts.
                var tRead0 = Stopwatch.GetTimestamp();
                using var mapped = MappedImpellerFontMemory.TryOpen(reg.FilePath);
                if (mapped is not null)
                {
                    readMs += ElapsedMs(tRead0, Stopwatch.GetTimestamp());
                    var tReg0 = Stopwatch.GetTimestamp();
                    var registered = typo.RegisterFont(mapped, reg.FamilyAlias);
                    regMs += ElapsedMs(tReg0, Stopwatch.GetTimestamp());
                    if (!registered) return false;

                    RecordNativeAssetRegistrationLocked(reg, (long)mapped.Length, ref totalBytes);
                    return true;
                }

                var diskBytes = File.ReadAllBytes(reg.FilePath);
                readMs += ElapsedMs(tRead0, Stopwatch.GetTimestamp());
                if (diskBytes.Length == 0) return false;

                var tRegFallback0 = Stopwatch.GetTimestamp();
                using var fallbackMem = new ImpellerUnmanagedMemory(diskBytes);
                var fallbackRegistered = typo.RegisterFont(fallbackMem, reg.FamilyAlias);
                regMs += ElapsedMs(tRegFallback0, Stopwatch.GetTimestamp());
                if (!fallbackRegistered) return false;

                RecordNativeAssetRegistrationLocked(reg, diskBytes.Length, ref totalBytes);
                return true;
            }

            if (reg.StreamFactory is not null)
            {
                return TryLoadNativeStreamRegistrationLocked(typo, reg, ref readMs, ref regMs, ref totalBytes);
            }

            return false;
        }
        catch
        {
            return false;
        }
    }

    private static unsafe bool TryLoadNativeStreamRegistrationLocked(
        ImpellerTypographyContext typo,
        FontRegistration reg,
        ref double readMs,
        ref double regMs,
        ref long totalBytes)
    {
        var tRead0 = Stopwatch.GetTimestamp();
        using var stream = reg.StreamFactory!();
        if (stream is null || !stream.CanRead)
        {
            return false;
        }

        // Fast zero-copy path for embedded PE resources (UnmanagedMemoryStream backed by a direct unmanaged pointer).
        if (stream is UnmanagedMemoryStream ums)
        {
            var remaining = ums.Length - ums.Position;
            if (remaining <= 0)
            {
                return false;
            }

            byte* directPtr = null;
            try
            {
                directPtr = ums.PositionPointer;
            }
            catch (NotSupportedException)
            {
                directPtr = null;
            }

            if (directPtr != null)
            {
                readMs += ElapsedMs(tRead0, Stopwatch.GetTimestamp());
                var tRegDirect0 = Stopwatch.GetTimestamp();
                var directMem = new UnmanagedPointerImpellerFontMemory(directPtr, (ulong)remaining);
                var directRegistered = typo.RegisterFont(directMem, reg.FamilyAlias);
                regMs += ElapsedMs(tRegDirect0, Stopwatch.GetTimestamp());
                if (!directRegistered)
                {
                    return false;
                }

                RecordNativeAssetRegistrationLocked(reg, remaining, ref totalBytes);
                return true;
            }
        }

        byte[]? rented = null;
        try
        {
            int byteLength;
            if (stream.CanSeek)
            {
                var remaining = stream.Length - stream.Position;
                if (remaining <= 0 || remaining > int.MaxValue)
                {
                    return false;
                }

                byteLength = (int)remaining;
                rented = ArrayPool<byte>.Shared.Rent(byteLength);
                stream.ReadExactly(rented.AsSpan(0, byteLength));
            }
            else
            {
                rented = ArrayPool<byte>.Shared.Rent(64 * 1024);
                byteLength = 0;
                while (true)
                {
                    if (byteLength == rented.Length)
                    {
                        var nextCapacity = rented.Length <= int.MaxValue / 2 ? rented.Length * 2 : int.MaxValue;
                        if (nextCapacity <= rented.Length)
                        {
                            return false;
                        }

                        var expanded = ArrayPool<byte>.Shared.Rent(nextCapacity);
                        rented.AsSpan(0, byteLength).CopyTo(expanded);
                        ArrayPool<byte>.Shared.Return(rented);
                        rented = expanded;
                    }

                    var read = stream.Read(rented.AsSpan(byteLength, rented.Length - byteLength));
                    if (read <= 0)
                    {
                        break;
                    }
                    byteLength += read;
                }

                if (byteLength <= 0)
                {
                    return false;
                }
            }

            readMs += ElapsedMs(tRead0, Stopwatch.GetTimestamp());

            var tReg0 = Stopwatch.GetTimestamp();
            using var mem = new ImpellerUnmanagedMemory(rented.AsSpan(0, byteLength));
            var registered = typo.RegisterFont(mem, reg.FamilyAlias);
            regMs += ElapsedMs(tReg0, Stopwatch.GetTimestamp());
            if (!registered)
            {
                return false;
            }

            RecordNativeAssetRegistrationLocked(reg, byteLength, ref totalBytes);
            return true;
        }
        finally
        {
            if (rented is not null)
            {
                ArrayPool<byte>.Shared.Return(rented);
            }
        }
    }

    private sealed unsafe class UnmanagedPointerImpellerFontMemory(byte* ptr, ulong length) : IImpellerUnmanagedMemory
    {
        public byte* Data => ptr;
        public ulong Length => length;
    }

    private static void RecordNativeAssetRegistrationLocked(FontRegistration reg, long byteLength, ref long totalBytes)
    {
        s_nativeAssetFamilies.Add(reg.FamilyAlias);
        s_nativeDirectWriteAliases.Remove(reg.FamilyAlias);
        s_nativeRegisteredKeys.Add(reg.DeduplicationKey);
        s_nativeLoadedFamilies.Add(reg.FamilyAlias);
        s_nativeRegisteredFontCount++;
        if ((reg.ScriptCoverage & FontScriptCoverage.Cjk) != 0)
        {
            s_nativeCjkLoaded = true;
        }
        if ((reg.ScriptCoverage & FontScriptCoverage.Emoji) != 0)
        {
            s_nativeEmojiLoaded = true;
        }
        totalBytes += byteLength;
    }

    private sealed unsafe class MappedImpellerFontMemory : IImpellerUnmanagedMemory, IDisposable
    {
        private readonly MemoryMappedFile _mmf;
        private readonly MemoryMappedViewAccessor _view;
        private byte* _ptr;
        private readonly ulong _length;
        private bool _disposed;

        private MappedImpellerFontMemory(MemoryMappedFile mmf, MemoryMappedViewAccessor view, byte* ptr, ulong length)
        {
            _mmf = mmf;
            _view = view;
            _ptr = ptr;
            _length = length;
        }

        public byte* Data => _ptr;
        public ulong Length => _length;

        public static MappedImpellerFontMemory? TryOpen(string filePath)
        {
            FileStream? fs = null;
            MemoryMappedFile? mmf = null;
            MemoryMappedViewAccessor? view = null;
            byte* ptr = null;
            try
            {
                fs = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                var len = fs.Length;
                if (len <= 0)
                {
                    fs.Dispose();
                    return null;
                }

                mmf = MemoryMappedFile.CreateFromFile(
                    fs,
                    mapName: null,
                    capacity: 0,
                    MemoryMappedFileAccess.Read,
                    HandleInheritability.None,
                    leaveOpen: false);
                fs = null; // owned by mmf
                view = mmf.CreateViewAccessor(0, len, MemoryMappedFileAccess.Read);
                view.SafeMemoryMappedViewHandle.AcquirePointer(ref ptr);
                if (ptr == null)
                {
                    view.Dispose();
                    mmf.Dispose();
                    return null;
                }

                return new MappedImpellerFontMemory(mmf, view, ptr, (ulong)len);
            }
            catch
            {
                if (ptr != null && view is not null)
                {
                    view.SafeMemoryMappedViewHandle.ReleasePointer();
                }
                view?.Dispose();
                mmf?.Dispose();
                fs?.Dispose();
                return null;
            }
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            if (_ptr != null)
            {
                _view.SafeMemoryMappedViewHandle.ReleasePointer();
                _ptr = null;
            }
            _view.Dispose();
            _mmf.Dispose();
        }
    }

    private bool LoadHeadlessRegistrationLocked(FontRegistration reg, out long byteCount)
    {
        byteCount = 0;
        if (_headlessRegisteredKeys.Contains(reg.DeduplicationKey)) return false;

        if (!reg.FontData.IsEmpty)
        {
            byteCount = reg.FontData.Length;
        }
        else if (!string.IsNullOrWhiteSpace(reg.FilePath) && File.Exists(reg.FilePath))
        {
            byteCount = TryGetFileLength(reg.FilePath);
        }
        else if (reg.StreamFactory is not null)
        {
            if (!TryGetStreamLength(reg.StreamFactory, out byteCount))
            {
                return false;
            }
        }

        _headlessRegisteredKeys.Add(reg.DeduplicationKey);
        _headlessLoadedFamilies.Add(reg.FamilyAlias);
        _headlessLoadedCount++;
        _headlessBytesLoaded += byteCount;
        if ((reg.ScriptCoverage & FontScriptCoverage.Cjk) != 0)
        {
            _headlessCjkLoaded = true;
        }
        if ((reg.ScriptCoverage & FontScriptCoverage.Emoji) != 0)
        {
            _headlessEmojiLoaded = true;
        }
        return true;
    }

    private static bool TryGetStreamLength(Func<Stream?> streamFactory, out long byteCount)
    {
        byteCount = 0;
        byte[]? scratch = null;
        try
        {
            using var stream = streamFactory();
            if (stream is null || !stream.CanRead)
            {
                return false;
            }

            if (stream.CanSeek)
            {
                var remaining = stream.Length - stream.Position;
                if (remaining <= 0)
                {
                    return false;
                }

                byteCount = remaining;
                return true;
            }

            scratch = ArrayPool<byte>.Shared.Rent(16 * 1024);
            int read;
            while ((read = stream.Read(scratch.AsSpan())) > 0)
            {
                byteCount += read;
            }

            return byteCount > 0;
        }
        catch
        {
            byteCount = 0;
            return false;
        }
        finally
        {
            if (scratch is not null)
            {
                ArrayPool<byte>.Shared.Return(scratch);
            }
        }
    }

    private static long TryGetFileLength(string filePath)
    {
        try
        {
            // Use SafeFileHandle + RandomAccess.GetLength (direct fstat) instead of FileInfo.Length,
            // which calls FileStatus.IsModeReadOnlyCore -> Interop.Sys.IsMemberOfGroup and can throw
            // OverflowException inside the iOS Simulator sandbox.
            using var handle = File.OpenHandle(filePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            return RandomAccess.GetLength(handle);
        }
        catch
        {
            return 0;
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
            // Only explicitly requested families (before the default fallback tail, or when matching a non-CJK/non-Emoji deferred font)
            // trigger eager loading; CJK and emoji deferred fonts wait for matching glyphs unless explicitly requested as the primary family.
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

    private static void AddFamilyCoverage(Dictionary<string, FontScriptCoverage> map, string family, FontScriptCoverage coverage)
    {
        if (map.TryGetValue(family, out var existing))
        {
            map[family] = existing | coverage;
        }
        else
        {
            map[family] = coverage;
        }
    }

    private static void QueueDeferredIfAbsent(List<FontRegistration> list, FontRegistration reg)
    {
        for (var i = 0; i < list.Count; i++)
        {
            if (string.Equals(list[i].DeduplicationKey, reg.DeduplicationKey, StringComparison.OrdinalIgnoreCase))
            {
                return;
            }
        }
        list.Add(reg);
    }

    private static void RemoveDeferredByKey(List<FontRegistration> list, string key)
    {
        for (var i = list.Count - 1; i >= 0; i--)
        {
            if (string.Equals(list[i].DeduplicationKey, key, StringComparison.OrdinalIgnoreCase))
            {
                list.RemoveAt(i);
            }
        }
    }

    private static double ElapsedMs(long start, long end)
        => (end - start) * 1000.0 / Stopwatch.Frequency;
}
