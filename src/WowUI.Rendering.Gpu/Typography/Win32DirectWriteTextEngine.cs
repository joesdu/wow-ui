using System.Buffers;
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using WowUI.Layout;
using WowUI.Rendering.Abstractions;
using WowUI.Style;

namespace WowUI.Rendering.Gpu;

/// <summary>
/// Zero-dependency Native AOT Windows DirectWrite (<c>dwrite.dll</c>) text shaping, paragraph measurement,
/// caret/selection hit-testing, <c>COLR</c> color emoji layer decomposition, and <c>R8</c> grayscale glyph
/// rasterizer using raw COM vtables and <see cref="UnmanagedCallersOnlyAttribute"/> callbacks.
/// </summary>
internal sealed unsafe partial class Win32DirectWriteTextEngine : IGpuTextEngine
{
    // ---- Verified DirectWrite constants (Windows SDK 10.0.28000.0 dwrite.h / dwrite_1.h / dwrite_2.h / dwrite_3.h) ----
    private const int DWRITE_FACTORY_TYPE_SHARED = 0;

    private const int DWRITE_FONT_STYLE_NORMAL = 0;
    private const int DWRITE_FONT_STYLE_ITALIC = 2;
    private const int DWRITE_FONT_STRETCH_NORMAL = 5;

    private const int DWRITE_TEXT_ALIGNMENT_LEADING = 0;
    private const int DWRITE_TEXT_ALIGNMENT_TRAILING = 1;
    private const int DWRITE_TEXT_ALIGNMENT_CENTER = 2;
    private const int DWRITE_TEXT_ALIGNMENT_JUSTIFIED = 3;

    private const int DWRITE_WORD_WRAPPING_WRAP = 0;
    private const int DWRITE_WORD_WRAPPING_NO_WRAP = 1;
    private const int DWRITE_WORD_WRAPPING_EMERGENCY_BREAK = 2;
    private const int DWRITE_WORD_WRAPPING_CHARACTER = 4;

    private const int DWRITE_TRIMMING_GRANULARITY_CHARACTER = 1;
    private const int DWRITE_LINE_SPACING_METHOD_DEFAULT = 0;
    private const int DWRITE_LINE_SPACING_METHOD_UNIFORM = 1;

    private const int DWRITE_MEASURING_MODE_NATURAL = 0;
    private const int DWRITE_RENDERING_MODE_ALIASED = 1;
    private const int DWRITE_RENDERING_MODE_NATURAL_SYMMETRIC = 5;

    private const int DWRITE_TEXTURE_ALIASED_1x1 = 0;
    private const int DWRITE_TEXTURE_CLEARTYPE_3x1 = 1;

    private const ushort DWRITE_NO_PALETTE_INDEX = 0xFFFF;
    private const int S_OK = 0;
    private const int E_NOINTERFACE = unchecked((int)0x80004002);
    private const int E_POINTER = unchecked((int)0x80004003);

    private const float UnconstrainedLayoutDimension = 1_000_000f;
    private const int MaxMeasureCacheEntries = 2048;
    private const int MaxTextFormatCacheEntries = 128;
    private const int MaxGlyphBearingCacheEntries = 16384;
    private const int MaxShapedParagraphCacheEntries = 512;

    // ---- Verified Windows SDK COM Interface IIDs ----
    private static readonly Guid IidIUnknown = new("00000000-0000-0000-C000-000000000046");
    private static readonly Guid IidIDWriteFactory = new("b859ee5a-d838-4b5b-a2e8-1adc7d93db48");
    private static readonly Guid IidIDWriteFactory2 = new("0439fc60-ca44-4994-8dee-3a9af7b732ec");
    private static readonly Guid IidIDWriteFactory5 = new("958DB99A-BE2A-4F09-AF7D-65189803D1D3");
    private static readonly Guid IidIDWriteTextLayout1 = new("9064D822-80A7-465C-A986-DF65F78B8FEB");
    private static readonly Guid IidIDWritePixelSnapping = new("eaf3a2da-ecf4-4d24-b644-b34f6842024b");
    private static readonly Guid IidIDWriteTextRenderer = new("ef8a8135-5cc6-45fe-8825-c5a0724eb819");

    // Process-lifetime unmanaged COM vtables for IDWriteTextRenderer (10 slots) and SpanEffectComObject (3 slots)
    private static readonly nint* s_textRendererVtbl = CreateTextRendererVtbl();
    private static readonly nint* s_spanEffectVtbl = CreateSpanEffectVtbl();
    private static readonly nint s_textRendererInstance = CreateTextRendererComInstance();

    private readonly Lock _lock = new();
    private readonly ManagedFallbackTextEngine _fallbackParserEngine;
    private readonly HashSet<string> _registeredKeys = [with(StringComparer.OrdinalIgnoreCase)];
    private readonly HashSet<string> _loadedFamilies = [with(StringComparer.OrdinalIgnoreCase)];
    private readonly Dictionary<string, FontScriptCoverage> _familyCoverage = [with(StringComparer.OrdinalIgnoreCase)];
    private readonly Dictionary<string, string> _familyToDirectWriteName = [with(StringComparer.OrdinalIgnoreCase)];
    private readonly Dictionary<string, string> _resolvedFontStackCache = [with(StringComparer.OrdinalIgnoreCase)];
    private readonly List<FontRegistration> _deferred = [];
    private readonly List<nint> _customFontFiles = [];
    private readonly List<ScriptFontRun> _scriptRuns = [];
    private readonly List<string> _fallbackChainScratch = [with(8)];
    private readonly Func<string, FontScriptCoverage> _coverageLookup;

    private readonly Dictionary<TextFormatKey, nint> _textFormatCache = [];
    private readonly Dictionary<MeasureCacheKey, TextMetrics> _measureCache = [];
    private readonly Dictionary<RichMeasureCacheKey, RichTextMetrics> _richMeasureCache = [];
    private readonly Dictionary<ShapedParagraphCacheKey, ShapedParagraphEntry> _shapedParagraphCache = [];
    private readonly Dictionary<nint, ulong> _fontFaceIdentityCache = [];
    private readonly Dictionary<ulong, CachedGlyphBearing> _glyphBearings = [];
    private readonly List<ShapedDecoration> _recordedDecorations = [];
    private readonly List<ShapedGlyph> _recordedGlyphs = [];
    private readonly List<nint> _recordedFaces = [];
    private long _shapedParagraphCacheHits;
    private long _shapedParagraphCacheMisses;

    private readonly ActiveDrawSession _drawSession = new();
    private GCHandle _drawSessionHandle;
    private SpanEffectComObject* _spanEffectPool;
    private int _spanEffectPoolCapacity;
    private byte[] _rgbScratch = new byte[4096];
    private byte[] _alphaScratch = new byte[2048];

    private nint _dwriteFactory;
    private nint _dwriteFactory2;
    private nint _dwriteFactory5;
    private nint _inMemoryFontLoader;
    private bool _inMemoryLoaderRegistered;
    private nint _systemFontCollection;
    private nint _mergedCustomFontCollection;
    private bool _customCollectionDirty;
    private uint _glyphCacheGeneration = 1u;

    private double _startupReadMs;
    private double _startupRegisterMs;
    private long _startupBytesLoaded;
    private int _startupFontsLoaded;
    private double _lazyLoadMs;
    private long _lazyBytesLoaded;
    private int _lazyFontsLoaded;
    private int _registeredFontCount;
    private bool _isCjkLoaded;
    private bool _isEmojiLoaded;
    private bool _disposed;

    private readonly record struct CachedGlyphBearing(short LeftPx, short TopPx, bool IsEmpty);

    private readonly record struct TextFormatKey(
        string DirectWriteFamily,
        int FontSizeMilli,
        int Weight,
        int Style,
        nint FontCollection);

    private readonly record struct MeasureCacheKey(
        string Text,
        int FontSizeQuarterPx,
        int MaxWidthQuarterPx,
        int FontWeight,
        int LineHeightMilli,
        string Family,
        int LetterSpacingQuarterPx,
        CssWordBreak WordBreak,
        CssOverflowWrap OverflowWrap,
        CssFontStyle FontStyle);

    private readonly record struct RichMeasureCacheKey(
        string Text,
        int FontSizeQuarterPx,
        int MaxWidthQuarterPx,
        int FontWeight,
        TextFontStyle FontStyle,
        int LineHeightMilli,
        uint MaxLines,
        string Ellipsis,
        string Family,
        TextAlignment Alignment,
        int LetterSpacingQuarterPx,
        CssWordBreak WordBreak,
        CssOverflowWrap OverflowWrap);

    private readonly struct ShapedParagraphCacheKey(
        string text,
        int scaleMilli,
        int fontSizeQuarterPx,
        int maxWidthQuarterPx,
        int fontWeight,
        TextFontStyle fontStyle,
        int lineHeightMilli,
        uint maxLines,
        string ellipsis,
        string family,
        TextAlignment alignment,
        TextDecorations decorations,
        int letterSpacingQuarterPx,
        CssWordBreak wordBreak,
        CssOverflowWrap overflowWrap,
        TextParagraphStyle? complexStyleRef,
        uint spanDefaultColorRgba) : IEquatable<ShapedParagraphCacheKey>
    {
        public readonly string Text = text;
        public readonly int ScaleMilli = scaleMilli;
        public readonly int FontSizeQuarterPx = fontSizeQuarterPx;
        public readonly int MaxWidthQuarterPx = maxWidthQuarterPx;
        public readonly int FontWeight = fontWeight;
        public readonly TextFontStyle FontStyle = fontStyle;
        public readonly int LineHeightMilli = lineHeightMilli;
        public readonly uint MaxLines = maxLines;
        public readonly string Ellipsis = ellipsis;
        public readonly string Family = family;
        public readonly TextAlignment Alignment = alignment;
        public readonly TextDecorations Decorations = decorations;
        public readonly int LetterSpacingQuarterPx = letterSpacingQuarterPx;
        public readonly CssWordBreak WordBreak = wordBreak;
        public readonly CssOverflowWrap OverflowWrap = overflowWrap;
        public readonly TextParagraphStyle? ComplexStyleRef = complexStyleRef;
        public readonly uint SpanDefaultColorRgba = spanDefaultColorRgba;

        public bool Equals(ShapedParagraphCacheKey other)
            => ScaleMilli == other.ScaleMilli
               && FontSizeQuarterPx == other.FontSizeQuarterPx
               && MaxWidthQuarterPx == other.MaxWidthQuarterPx
               && FontWeight == other.FontWeight
               && FontStyle == other.FontStyle
               && LineHeightMilli == other.LineHeightMilli
               && MaxLines == other.MaxLines
               && Alignment == other.Alignment
               && Decorations == other.Decorations
               && LetterSpacingQuarterPx == other.LetterSpacingQuarterPx
               && WordBreak == other.WordBreak
               && OverflowWrap == other.OverflowWrap
               && SpanDefaultColorRgba == other.SpanDefaultColorRgba
               && ReferenceEquals(ComplexStyleRef, other.ComplexStyleRef)
               && string.Equals(Text, other.Text, StringComparison.Ordinal)
               && string.Equals(Family, other.Family, StringComparison.Ordinal)
               && string.Equals(Ellipsis, other.Ellipsis, StringComparison.Ordinal);

        public override bool Equals(object? obj) => obj is ShapedParagraphCacheKey other && Equals(other);

        public override int GetHashCode()
        {
            var hash = new HashCode();
            hash.Add(Text, StringComparer.Ordinal);
            hash.Add(ScaleMilli);
            hash.Add(FontSizeQuarterPx);
            hash.Add(MaxWidthQuarterPx);
            hash.Add(FontWeight);
            hash.Add(FontStyle);
            hash.Add(LineHeightMilli);
            hash.Add(MaxLines);
            hash.Add(Ellipsis, StringComparer.Ordinal);
            hash.Add(Family, StringComparer.Ordinal);
            hash.Add(Alignment);
            hash.Add(Decorations);
            hash.Add(LetterSpacingQuarterPx);
            hash.Add(WordBreak);
            hash.Add(OverflowWrap);
            hash.Add(ComplexStyleRef is null ? 0 : RuntimeHelpers.GetHashCode(ComplexStyleRef));
            hash.Add(SpanDefaultColorRgba);
            return hash.ToHashCode();
        }
    }

    private const byte ShapedColorDefaultForeground = 0;
    private const byte ShapedColorExplicitRgba = 1;
    private const byte ShapedColorPaletteScaleDefaultAlpha = 2;

    private readonly record struct ShapedDecoration(
        float LocalPhysX,
        float LocalPhysY,
        float WidthPhys,
        float HeightPhys,
        uint ColorRgba,
        bool UsesDefaultDecorationColor);

    private readonly record struct ShapedGlyph(
        nint FontFace,
        ulong FaceIdentity,
        ushort GlyphIndex,
        float FontSizePhys,
        uint SizeQuarterPx,
        float LocalOriginPhysX,
        float LocalOriginPhysY,
        uint ColorRgba,
        byte ColorMode);

    private sealed class ShapedParagraphEntry(
        float paraHeightLogical,
        float alphaBaselineLogical,
        float ideoBaselineLogical,
        ShapedDecoration[] decorations,
        ShapedGlyph[] glyphs,
        nint[] retainedFontFaces)
    {
        public readonly float ParaHeightLogical = paraHeightLogical;
        public readonly float AlphaBaselineLogical = alphaBaselineLogical;
        public readonly float IdeoBaselineLogical = ideoBaselineLogical;
        public readonly ShapedDecoration[] Decorations = decorations;
        public readonly ShapedGlyph[] Glyphs = glyphs;
        private nint[]? _retainedFontFaces = retainedFontFaces;

        public void ReleaseNativeFaces()
        {
            var faces = _retainedFontFaces;
            if (faces is null) return;
            _retainedFontFaces = null;
            for (var i = 0; i < faces.Length; i++)
            {
                var f = faces[i];
                ComRelease(ref f);
            }
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct SpanEffectComObject
    {
        public nint* Vtbl;
        public uint ForegroundColorRgba;
        public uint DecorationColorRgba;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct TextRendererComObject
    {
        public nint* Vtbl;
    }

    private sealed class ActiveDrawSession
    {
        public Win32DirectWriteTextEngine? Engine;
        public List<ShapedGlyph>? RecordedGlyphs;
        public List<ShapedDecoration>? RecordedDecorations;
        public List<nint>? RecordedFaces;
        public float ScaleFactor;
        public float MaxVisibleLocalY;
        public uint DefaultColorRgba;
        public uint DefaultDecorationColorRgba;
        public bool RecordingPlainTemplate;
    }

    private Win32DirectWriteTextEngine(
        FontRegistryOptions options,
        nint factory,
        nint factory2,
        nint factory5,
        nint systemFontCollection)
    {
        FontOptions = options;
        _dwriteFactory = factory;
        _dwriteFactory2 = factory2;
        _dwriteFactory5 = factory5;
        _systemFontCollection = systemFontCollection;
        _coverageLookup = LookupFamilyCoverageLocked;
        _fallbackParserEngine = new ManagedFallbackTextEngine(new FontRegistryOptions { IncludeSystemDefaultFonts = false }, isHeadless: true);
        _drawSessionHandle = GCHandle.Alloc(_drawSession, GCHandleType.Normal);

        InitializeFontCatalogLocked();
    }

    private FontScriptCoverage LookupFamilyCoverageLocked(string family)
        => _familyCoverage.TryGetValue(family, out var coverage) ? coverage : FontScriptCoverage.None;

    internal long ShapedParagraphCacheHits
    {
        get { lock (_lock) { return _shapedParagraphCacheHits; } }
    }

    internal long ShapedParagraphCacheMisses
    {
        get { lock (_lock) { return _shapedParagraphCacheMisses; } }
    }

    public FontRegistryOptions FontOptions { get; }

    public int RegisteredFontCount
    {
        get { lock (_lock) { return _registeredFontCount; } }
    }

    public int DeferredFontCount
    {
        get { lock (_lock) { return _deferred.Count; } }
    }

    public bool IsCjkLoaded
    {
        get { lock (_lock) { return _isCjkLoaded; } }
    }

    public bool IsEmojiLoaded
    {
        get { lock (_lock) { return _isEmojiLoaded; } }
    }

    public static bool TryCreate(
        FontRegistryOptions? options,
        [NotNullWhen(true)] out Win32DirectWriteTextEngine? engine)
    {
        engine = null;
        if (!OperatingSystem.IsWindows())
        {
            return false;
        }

        nint factory = 0;
        nint factory2 = 0;
        nint factory5 = 0;
        nint sysCollection = 0;

        try
        {
            var iidFactory = IidIDWriteFactory;
            var hr = DWriteCreateFactory(DWRITE_FACTORY_TYPE_SHARED, &iidFactory, &factory);
            if (hr < 0 || factory == 0)
            {
                return false;
            }

            if (FactoryGetSystemFontCollection(factory, &sysCollection, 0) < 0 || sysCollection == 0)
            {
                ComRelease(ref factory);
                return false;
            }

            var iidFactory2 = IidIDWriteFactory2;
            _ = ComQueryInterface(factory, &iidFactory2, &factory2);

            var iidFactory5 = IidIDWriteFactory5;
            _ = ComQueryInterface(factory, &iidFactory5, &factory5);

            engine = new Win32DirectWriteTextEngine(
                options ?? FontRegistryOptions.Default,
                factory,
                factory2,
                factory5,
                sysCollection);
            return true;
        }
        catch
        {
            ComRelease(ref sysCollection);
            ComRelease(ref factory5);
            ComRelease(ref factory2);
            ComRelease(ref factory);
            return false;
        }
    }

    public IReadOnlyList<string> GetRegisteredFamilies()
    {
        lock (_lock)
        {
            return _loadedFamilies.ToArray();
        }
    }

    public FontRegistryMetrics GetFontMetrics()
    {
        lock (_lock)
        {
            return new FontRegistryMetrics(
                _startupReadMs,
                _startupRegisterMs,
                _startupBytesLoaded,
                _startupFontsLoaded,
                _lazyLoadMs,
                _lazyBytesLoaded,
                _lazyFontsLoaded,
                _deferred.Count,
                _isCjkLoaded,
                _isEmojiLoaded);
        }
    }

    public bool RegisterFont(FontRegistration registration)
    {
        ArgumentNullException.ThrowIfNull(registration);
        if (string.IsNullOrWhiteSpace(registration.FamilyAlias))
        {
            throw new ArgumentException("Font family alias cannot be empty.", nameof(registration));
        }

        if (!OperatingSystem.IsWindows())
        {
            return false;
        }

        lock (_lock)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            AddCoverageLocked(registration.FamilyAlias, registration.ScriptCoverage);
            if (_registeredKeys.Contains(registration.DeduplicationKey))
            {
                return true;
            }

            if (registration.LazyLoad)
            {
                QueueDeferredLocked(registration);
                return true;
            }

            RemoveDeferredLocked(registration.DeduplicationKey);
            double readMs = 0.0;
            double regMs = 0.0;
            long bytes = 0L;
            var ok = MaterializeRegistrationLocked(registration, ref readMs, ref regMs, ref bytes);
            if (ok)
            {
                _lazyLoadMs += readMs + regMs;
                _lazyBytesLoaded += bytes;
                _lazyFontsLoaded++;
                ClearTypographyCachesLocked();
            }
            return ok;
        }
    }

    public bool EnsureCjkFontsLoaded()
    {
        lock (_lock)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            var loaded = EnsureFontsForTextLocked([], forceCjk: true, forceEmoji: false);
            return loaded || _isCjkLoaded;
        }
    }

    public bool EnsureEmojiFontsLoaded()
    {
        lock (_lock)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            var loaded = EnsureFontsForTextLocked([], forceCjk: false, forceEmoji: true);
            return loaded || _isEmojiLoaded;
        }
    }

    public TextMetrics MeasureText(in TextMeasureRequest request)
    {
        if (!OperatingSystem.IsWindows())
        {
            return EstimatedTextMeasurer.Instance.Measure(in request);
        }

        var fontSize = request.FontSize > 0f ? request.FontSize : 14f;
        var text = request.Text ?? string.Empty;
        var family = string.IsNullOrWhiteSpace(request.FontFamily)
            ? FontOptions.PrimaryFamily
            : FontFallbackResolver.NormalizeFamilyName(request.FontFamily, FontOptions.PrimaryFamily);
        var hasMaxWidth = float.IsFinite(request.MaxWidth) && request.MaxWidth > 0f;
        var maxWidthQuarter = hasMaxWidth ? (int)MathF.Round(request.MaxWidth * 4f) : -1;

        var cacheKey = new MeasureCacheKey(
            text,
            (int)MathF.Round(fontSize * 4f),
            maxWidthQuarter,
            request.FontWeight,
            (int)MathF.Round(request.LineHeight * 1000f),
            family,
            (int)MathF.Round(request.LetterSpacing * 4f),
            request.WordBreak,
            request.OverflowWrap,
            request.FontStyle);

        lock (_lock)
        {
            if (_disposed || _dwriteFactory == 0)
            {
                return EstimatedTextMeasurer.Instance.Measure(in request);
            }

            if (text.Length > 0)
            {
                _ = EnsureFontsForTextLocked(text.AsSpan(), forceCjk: false, forceEmoji: false, family);
            }

            if (_measureCache.TryGetValue(cacheKey, out var cached))
            {
                return cached;
            }

            var measured = MeasurePlainTextCoreLocked(in request, text, fontSize, family, hasMaxWidth);
            if (_measureCache.Count >= MaxMeasureCacheEntries)
            {
                _measureCache.Clear();
            }
            _measureCache[cacheKey] = measured;
            return measured;
        }
    }

    public RichTextMetrics MeasureRichText(string? plainText, float defaultFontSize, float maxWidth, TextParagraphStyle? style)
    {
        if (!OperatingSystem.IsWindows())
        {
            return TextBaselineAligner.EstimateRichText(plainText, defaultFontSize, maxWidth, style);
        }

        var baseSize = defaultFontSize > 0f ? defaultFontSize : 14f;
        var hasSpans = style?.Spans is { Count: > 0 };
        var effectiveText = hasSpans ? TextParagraphStyle.ConcatenateSpans(style!.Spans!) : (plainText ?? string.Empty);
        var hasMaxWidth = float.IsFinite(maxWidth) && maxWidth > 0f;

        lock (_lock)
        {
            if (_disposed || _dwriteFactory == 0)
            {
                return TextBaselineAligner.EstimateRichText(plainText, baseSize, maxWidth, style);
            }

            if (effectiveText.Length > 0)
            {
                _ = EnsureFontsForTextLocked(effectiveText.AsSpan(), forceCjk: false, forceEmoji: false, style?.FontFamily);
            }

            RichMeasureCacheKey cacheKey = default;
            if (!hasSpans)
            {
                cacheKey = new RichMeasureCacheKey(
                    effectiveText,
                    (int)MathF.Round(baseSize * 4f),
                    hasMaxWidth ? (int)MathF.Round(maxWidth * 4f) : -1,
                    style?.FontWeight ?? 400,
                    style?.FontStyle ?? TextFontStyle.Normal,
                    (int)MathF.Round((style?.LineHeight ?? 0f) * 1000f),
                    style?.MaxLines ?? 0u,
                    style?.Ellipsis ?? string.Empty,
                    style?.FontFamily ?? FontOptions.PrimaryFamily,
                    style?.Alignment ?? TextAlignment.Left,
                    (int)MathF.Round((style?.LetterSpacing ?? 0f) * 4f),
                    style?.WordBreak ?? CssWordBreak.Normal,
                    style?.OverflowWrap ?? CssOverflowWrap.Normal);

                if (_richMeasureCache.TryGetValue(cacheKey, out var cached))
                {
                    return cached;
                }
            }

            var measured = MeasureRichTextCoreLocked(effectiveText, baseSize, maxWidth, hasMaxWidth, style);
            if (!hasSpans)
            {
                if (_richMeasureCache.Count >= MaxMeasureCacheEntries)
                {
                    _richMeasureCache.Clear();
                }
                _richMeasureCache[cacheKey] = measured;
            }
            return measured;
        }
    }

    public TextCaretGeometry MeasureCaret(string text, int utf16CaretIndex, float fontSize, float maxWidth, TextParagraphStyle? style)
    {
        if (!OperatingSystem.IsWindows())
        {
            return EstimatedTextCaretMeasurer.MeasureCaret(text, utf16CaretIndex, fontSize, maxWidth, style);
        }

        var safeText = text ?? string.Empty;
        var baseSize = fontSize > 0f ? fontSize : 14f;
        var hasMaxWidth = float.IsFinite(maxWidth) && maxWidth > 0f;

        lock (_lock)
        {
            if (_disposed || _dwriteFactory == 0)
            {
                return EstimatedTextCaretMeasurer.MeasureCaret(safeText, utf16CaretIndex, baseSize, maxWidth, style);
            }

            if (safeText.Length > 0)
            {
                _ = EnsureFontsForTextLocked(safeText.AsSpan(), forceCjk: false, forceEmoji: false, style?.FontFamily);
            }

            nint layout = CreateConfiguredTextLayoutLocked(
                safeText,
                baseSize,
                hasMaxWidth ? maxWidth : UnconstrainedLayoutDimension,
                hasMaxWidth,
                style,
                attachSpanEffects: false,
                defaultColorRgba: 0xFFFF_FFFFu,
                out _,
                out _);
            if (layout == 0)
            {
                return EstimatedTextCaretMeasurer.MeasureCaret(safeText, utf16CaretIndex, baseSize, maxWidth, style);
            }

            try
            {
                DWRITE_TEXT_METRICS tm = default;
                _ = TextLayoutGetMetrics(layout, &tm);

                var clamped = Math.Clamp(utf16CaretIndex, 0, safeText.Length);
                float ptX = 0f;
                float ptY = 0f;
                DWRITE_HIT_TEST_METRICS htm = default;
                if (TextLayoutHitTestTextPosition(layout, (uint)clamped, 0, &ptX, &ptY, &htm) >= 0)
                {
                    var lineH = htm.Height > 0f ? htm.Height : MathF.Max(baseSize * 1.2f, tm.Height);
                    var paraH = tm.Height > 0f ? tm.Height : lineH;
                    return new TextCaretGeometry(ptX, ptY, lineH, paraH);
                }

                return EstimatedTextCaretMeasurer.MeasureCaret(safeText, utf16CaretIndex, baseSize, maxWidth, style);
            }
            finally
            {
                ComRelease(ref layout);
            }
        }
    }

    public int MeasureSelectionRects(
        string text,
        int utf16Start,
        int utf16End,
        float fontSize,
        float maxWidth,
        TextParagraphStyle? style,
        Span<LayoutRect> destination)
    {
        if (destination.IsEmpty || string.IsNullOrEmpty(text))
        {
            return 0;
        }

        if (!OperatingSystem.IsWindows())
        {
            return EstimatedTextCaretMeasurer.MeasureSelectionRects(text, utf16Start, utf16End, fontSize, maxWidth, style, destination);
        }

        var start = Math.Clamp(Math.Min(utf16Start, utf16End), 0, text.Length);
        var end = Math.Clamp(Math.Max(utf16Start, utf16End), start, text.Length);
        if (end <= start)
        {
            return 0;
        }

        var baseSize = fontSize > 0f ? fontSize : 14f;
        var hasMaxWidth = float.IsFinite(maxWidth) && maxWidth > 0f;

        lock (_lock)
        {
            if (_disposed || _dwriteFactory == 0)
            {
                return EstimatedTextCaretMeasurer.MeasureSelectionRects(text, start, end, baseSize, maxWidth, style, destination);
            }

            _ = EnsureFontsForTextLocked(text.AsSpan(), forceCjk: false, forceEmoji: false, style?.FontFamily);
            nint layout = CreateConfiguredTextLayoutLocked(
                text,
                baseSize,
                hasMaxWidth ? maxWidth : UnconstrainedLayoutDimension,
                hasMaxWidth,
                style,
                attachSpanEffects: false,
                defaultColorRgba: 0xFFFF_FFFFu,
                out _,
                out _);
            if (layout == 0)
            {
                return EstimatedTextCaretMeasurer.MeasureSelectionRects(text, start, end, baseSize, maxWidth, style, destination);
            }

            try
            {
                uint actualCount = 0u;
                _ = TextLayoutHitTestTextRange(layout, (uint)start, (uint)(end - start), 0f, 0f, null, 0u, &actualCount);
                if (actualCount == 0u)
                {
                    return 0;
                }

                var cap = (int)Math.Min(actualCount, 128u);
                var metrics = stackalloc DWRITE_HIT_TEST_METRICS[cap];
                if (TextLayoutHitTestTextRange(layout, (uint)start, (uint)(end - start), 0f, 0f, metrics, (uint)cap, &actualCount) < 0)
                {
                    return 0;
                }

                var count = Math.Min((int)actualCount, Math.Min(cap, destination.Length));
                for (var i = 0; i < count; i++)
                {
                    ref readonly var m = ref metrics[i];
                    destination[i] = new LayoutRect(m.Left, m.Top, MathF.Max(1f, m.Width), MathF.Max(1f, m.Height));
                }
                return count;
            }
            finally
            {
                ComRelease(ref layout);
            }
        }
    }

    public int HitTestCaretIndex(string text, float x, float y, float fontSize, float maxWidth, TextParagraphStyle? style)
    {
        if (string.IsNullOrEmpty(text))
        {
            return 0;
        }

        if (!OperatingSystem.IsWindows())
        {
            return EstimatedTextCaretMeasurer.HitTestCaretIndex(text, x, y, fontSize, maxWidth, style);
        }

        var baseSize = fontSize > 0f ? fontSize : 14f;
        var hasMaxWidth = float.IsFinite(maxWidth) && maxWidth > 0f;

        lock (_lock)
        {
            if (_disposed || _dwriteFactory == 0)
            {
                return EstimatedTextCaretMeasurer.HitTestCaretIndex(text, x, y, baseSize, maxWidth, style);
            }

            _ = EnsureFontsForTextLocked(text.AsSpan(), forceCjk: false, forceEmoji: false, style?.FontFamily);
            nint layout = CreateConfiguredTextLayoutLocked(
                text,
                baseSize,
                hasMaxWidth ? maxWidth : UnconstrainedLayoutDimension,
                hasMaxWidth,
                style,
                attachSpanEffects: false,
                defaultColorRgba: 0xFFFF_FFFFu,
                out _,
                out _);
            if (layout == 0)
            {
                return EstimatedTextCaretMeasurer.HitTestCaretIndex(text, x, y, baseSize, maxWidth, style);
            }

            try
            {
                int isTrailing = 0;
                int isInside = 0;
                DWRITE_HIT_TEST_METRICS htm = default;
                if (TextLayoutHitTestPoint(layout, x, y, &isTrailing, &isInside, &htm) >= 0)
                {
                    var index = htm.TextPosition + (isTrailing != 0 ? htm.Length : 0u);
                    return Math.Clamp((int)index, 0, text.Length);
                }

                return EstimatedTextCaretMeasurer.HitTestCaretIndex(text, x, y, baseSize, maxWidth, style);
            }
            finally
            {
                ComRelease(ref layout);
            }
        }
    }

    public void LayoutAndRasterizeParagraph(
        string text,
        LayoutRect drawBoxPhys,
        float defaultFontSizeLogical,
        uint defaultColorRgba,
        float scaleFactor,
        TextParagraphStyle? style,
        IGpuGlyphAtlasSink atlas,
        List<PositionedGlyphQuad> outputGlyphs,
        List<PositionedDecorationRect> outputDecorations)
    {
        ArgumentNullException.ThrowIfNull(atlas);
        ArgumentNullException.ThrowIfNull(outputGlyphs);
        ArgumentNullException.ThrowIfNull(outputDecorations);

        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        var hasSpans = style?.Spans is { Count: > 0 };
        var fullText = hasSpans ? TextParagraphStyle.ConcatenateSpans(style!.Spans!) : (text ?? string.Empty);
        if (fullText.Length == 0)
        {
            return;
        }

        var scale = MathF.Max(0.25f, scaleFactor);
        var baseSizeLogical = defaultFontSizeLogical > 0f ? defaultFontSizeLogical : 14f;
        var hasBoxWidth = float.IsFinite(drawBoxPhys.Width) && drawBoxPhys.Width > 0f;
        var maxWidthLogical = hasBoxWidth ? (drawBoxPhys.Width / scale) + 1e-3f : UnconstrainedLayoutDimension;

        lock (_lock)
        {
            if (_disposed || _dwriteFactory == 0)
            {
                return;
            }

            _ = EnsureFontsForTextLocked(fullText.AsSpan(), forceCjk: false, forceEmoji: false, style?.FontFamily);

            var hasComplexStyle = hasSpans || style?.FontFallbackChain is { Count: > 0 };
            var shapedKey = new ShapedParagraphCacheKey(
                fullText,
                scaleMilli: (int)MathF.Round(scale * 1000f),
                fontSizeQuarterPx: (int)MathF.Round(baseSizeLogical * 4f),
                maxWidthQuarterPx: hasBoxWidth ? (int)MathF.Round(maxWidthLogical * 4f) : -1,
                fontWeight: style is { FontWeight: > 0 } ? style.FontWeight : 400,
                fontStyle: style?.FontStyle ?? TextFontStyle.Normal,
                lineHeightMilli: (int)MathF.Round((style?.LineHeight ?? 0f) * 1000f),
                maxLines: style?.MaxLines ?? 0u,
                ellipsis: style?.Ellipsis ?? string.Empty,
                family: style?.FontFamily ?? string.Empty,
                alignment: style?.Alignment ?? TextAlignment.Left,
                decorations: style?.Decorations ?? TextDecorations.None,
                letterSpacingQuarterPx: (int)MathF.Round((style?.LetterSpacing ?? 0f) * 4f),
                wordBreak: style?.WordBreak ?? CssWordBreak.Normal,
                overflowWrap: style?.OverflowWrap ?? CssOverflowWrap.Normal,
                complexStyleRef: hasComplexStyle ? style : null,
                spanDefaultColorRgba: hasSpans ? defaultColorRgba : 0u);

            if (_shapedParagraphCache.TryGetValue(shapedKey, out var cachedParagraph))
            {
                _shapedParagraphCacheHits++;
                ReplayShapedParagraphLocked(cachedParagraph, atlas, in drawBoxPhys, scale, style, defaultColorRgba, outputGlyphs, outputDecorations);
                return;
            }

            var templateColor = hasSpans ? defaultColorRgba : 0xFFFF_FFFFu;
            nint layout = CreateConfiguredTextLayoutLocked(
                fullText,
                baseSizeLogical,
                maxWidthLogical,
                hasBoxWidth,
                style,
                attachSpanEffects: true,
                templateColor,
                out var clampedHeightLogical,
                out var firstBaselineLogical);
            if (layout == 0)
            {
                return;
            }

            ShapedParagraphEntry shapedEntry;
            _recordedDecorations.Clear();
            _recordedGlyphs.Clear();
            _recordedFaces.Clear();
            var facesTransferred = false;
            try
            {
                DWRITE_TEXT_METRICS tm = default;
                _ = TextLayoutGetMetrics(layout, &tm);

                var paraHeightLogical = clampedHeightLogical > 0f ? clampedHeightLogical : tm.Height;
                var alphaBaselineLogical = firstBaselineLogical > 0f ? firstBaselineLogical : baseSizeLogical * 0.8f;
                var ideoBaselineLogical = alphaBaselineLogical + (baseSizeLogical * 0.12f);

                // Record span background chips and overline decorations in paragraph-local physical coordinates
                EmitSpanBackgroundsAndOverlinesLocked(
                    layout,
                    fullText.Length,
                    scale,
                    baseSizeLogical,
                    templateColor,
                    clampedHeightLogical > 0f ? clampedHeightLogical : float.PositiveInfinity,
                    style,
                    recordingPlainTemplate: !hasSpans,
                    _recordedDecorations);

                _drawSession.Engine = this;
                _drawSession.RecordedGlyphs = _recordedGlyphs;
                _drawSession.RecordedDecorations = _recordedDecorations;
                _drawSession.RecordedFaces = _recordedFaces;
                _drawSession.ScaleFactor = scale;
                _drawSession.MaxVisibleLocalY = clampedHeightLogical > 0f ? clampedHeightLogical + 0.5f : float.PositiveInfinity;
                _drawSession.DefaultColorRgba = templateColor;
                _drawSession.DefaultDecorationColorRgba = hasSpans && style is { DecorationColorRgba: not 0u }
                    ? style.DecorationColorRgba
                    : templateColor;
                _drawSession.RecordingPlainTemplate = !hasSpans;

                try
                {
                    var ctxPtr = (void*)GCHandle.ToIntPtr(_drawSessionHandle);
                    _ = TextLayoutDraw(layout, ctxPtr, s_textRendererInstance, 0f, 0f);
                }
                finally
                {
                    _drawSession.RecordedGlyphs = null;
                    _drawSession.RecordedDecorations = null;
                    _drawSession.RecordedFaces = null;
                }

                var decorationsArr = _recordedDecorations.Count > 0 ? _recordedDecorations.ToArray() : [];
                var glyphsArr = _recordedGlyphs.Count > 0 ? _recordedGlyphs.ToArray() : [];
                var facesArr = _recordedFaces.Count > 0 ? _recordedFaces.ToArray() : [];
                facesTransferred = true;
                _recordedDecorations.Clear();
                _recordedGlyphs.Clear();
                _recordedFaces.Clear();

                shapedEntry = new ShapedParagraphEntry(
                    paraHeightLogical,
                    alphaBaselineLogical,
                    ideoBaselineLogical,
                    decorationsArr,
                    glyphsArr,
                    facesArr);
            }
            finally
            {
                if (!facesTransferred)
                {
                    for (var i = 0; i < _recordedFaces.Count; i++)
                    {
                        var leakedFace = _recordedFaces[i];
                        ComRelease(ref leakedFace);
                    }
                    _recordedFaces.Clear();
                }

                // Release IDWriteTextLayout BEFORE _spanEffectPool can be reused on next call
                ComRelease(ref layout);
            }

            if (_shapedParagraphCache.Count >= MaxShapedParagraphCacheEntries)
            {
                ReleaseCachedShapedParagraphsLocked();
            }
            _shapedParagraphCache[shapedKey] = shapedEntry;
            _shapedParagraphCacheMisses++;
            ReplayShapedParagraphLocked(shapedEntry, atlas, in drawBoxPhys, scale, style, defaultColorRgba, outputGlyphs, outputDecorations);
        }
    }

    private void ReplayShapedParagraphLocked(
        ShapedParagraphEntry entry,
        IGpuGlyphAtlasSink atlas,
        in LayoutRect drawBoxPhys,
        float scale,
        TextParagraphStyle? style,
        uint defaultColorRgba,
        List<PositionedGlyphQuad> outputGlyphs,
        List<PositionedDecorationRect> outputDecorations)
    {
        var targetOffsetPhys = style is not null && float.IsFinite(style.TargetBaselineOffset)
            ? style.TargetBaselineOffset * scale
            : float.NaN;

        var drawOriginPhysY = TextBaselineAligner.ComputeParagraphDrawY(
            drawBoxPhys.Y,
            drawBoxPhys.Height,
            style?.BaselineAlignment ?? TextBaselineAlignment.Top,
            targetOffsetPhys,
            entry.ParaHeightLogical * scale,
            entry.AlphaBaselineLogical * scale,
            entry.IdeoBaselineLogical * scale);

        var originPhysX = drawBoxPhys.X;
        var defaultDecoColor = style is { DecorationColorRgba: not 0u } ? style.DecorationColorRgba : defaultColorRgba;

        var decs = entry.Decorations;
        for (var i = 0; i < decs.Length; i++)
        {
            ref readonly var d = ref decs[i];
            var decColor = d.UsesDefaultDecorationColor ? defaultDecoColor : d.ColorRgba;
            if ((decColor >> 24) == 0u)
            {
                continue;
            }
            outputDecorations.Add(new PositionedDecorationRect(
                originPhysX + d.LocalPhysX,
                drawOriginPhysY + d.LocalPhysY,
                d.WidthPhys,
                d.HeightPhys,
                decColor));
        }

        var defaultAlpha = (defaultColorRgba >> 24) & 0xFFu;
        var glyphs = entry.Glyphs;
        for (var i = 0; i < glyphs.Length; i++)
        {
            ref readonly var g = ref glyphs[i];
            uint colorRgba;
            switch (g.ColorMode)
            {
                case ShapedColorDefaultForeground:
                    if (defaultAlpha == 0u) continue;
                    colorRgba = defaultColorRgba;
                    break;
                case ShapedColorPaletteScaleDefaultAlpha:
                    if (defaultAlpha == 0u) continue;
                    if (defaultAlpha == 0xFFu)
                    {
                        colorRgba = g.ColorRgba;
                    }
                    else
                    {
                        var layerAlpha = (g.ColorRgba >> 24) & 0xFFu;
                        var scaledAlpha = ((layerAlpha * defaultAlpha) + 127u) / 255u;
                        if (scaledAlpha == 0u) continue;
                        colorRgba = (g.ColorRgba & 0x00FF_FFFFu) | (scaledAlpha << 24);
                    }
                    break;
                default:
                    colorRgba = g.ColorRgba;
                    if ((colorRgba >> 24) == 0u) continue;
                    break;
            }

            var glyphOriginPhysX = originPhysX + g.LocalOriginPhysX;
            var glyphOriginPhysY = drawOriginPhysY + g.LocalOriginPhysY;
            var snappedQuarterX = (int)MathF.Floor((glyphOriginPhysX * 4f) + 0.5f);
            var intX = snappedQuarterX >> 2;
            var subBin = (uint)(snappedQuarterX & 3);
            var intY = (int)MathF.Floor(glyphOriginPhysY + 0.5f);

            var cacheKey = ComputeGlyphCacheKey(g.FaceIdentity, g.GlyphIndex, g.SizeQuarterPx, subBin);

            if (atlas.TryGetGlyph(cacheKey, out var cachedRegion)
                && _glyphBearings.TryGetValue(cacheKey, out var cachedBearing))
            {
                if (!cachedBearing.IsEmpty && cachedRegion.PixelWidth > 0 && cachedRegion.PixelHeight > 0)
                {
                    outputGlyphs.Add(new PositionedGlyphQuad(
                        intX + cachedBearing.LeftPx,
                        intY + cachedBearing.TopPx,
                        cachedRegion.PixelWidth,
                        cachedRegion.PixelHeight,
                        cachedRegion.U0,
                        cachedRegion.V0,
                        cachedRegion.U1,
                        cachedRegion.V1,
                        colorRgba,
                        cachedRegion.IsColorRgba));
                }
                continue;
            }

            if (_glyphBearings.TryGetValue(cacheKey, out var knownEmpty) && knownEmpty.IsEmpty)
            {
                continue;
            }

            if (TryRasterizeSingleGlyphLocked(
                g.FontFace,
                g.GlyphIndex,
                g.FontSizePhys,
                subBin * 0.25f,
                cacheKey,
                atlas,
                out var region,
                out var bearingLeft,
                out var bearingTop,
                out var isEmpty))
            {
                if (!isEmpty && region.PixelWidth > 0 && region.PixelHeight > 0)
                {
                    outputGlyphs.Add(new PositionedGlyphQuad(
                        intX + bearingLeft,
                        intY + bearingTop,
                        region.PixelWidth,
                        region.PixelHeight,
                        region.U0,
                        region.V0,
                        region.U1,
                        region.V1,
                        colorRgba,
                        IsColorGlyph: false));
                }
            }
        }
    }

    public void TrimCaches()
    {
        lock (_lock)
        {
            ClearTypographyCachesLocked();
            _glyphBearings.Clear();
            _glyphBearings.TrimExcess();

            if (_rgbScratch.Length > 4096)
            {
                _rgbScratch = new byte[4096];
            }
            if (_alphaScratch.Length > 2048)
            {
                _alphaScratch = new byte[2048];
            }
            if (_spanEffectPoolCapacity > 32 && _spanEffectPool != null)
            {
                NativeMemory.Free(_spanEffectPool);
                _spanEffectPool = null;
                _spanEffectPoolCapacity = 0;
            }
        }
    }

    public void Dispose()
    {
        lock (_lock)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            ClearTypographyCachesLocked();
            _glyphBearings.Clear();

            for (var i = 0; i < _customFontFiles.Count; i++)
            {
                var file = _customFontFiles[i];
                ComRelease(ref file);
            }
            _customFontFiles.Clear();

            ComRelease(ref _mergedCustomFontCollection);

            if (_inMemoryLoaderRegistered && _inMemoryFontLoader != 0 && _dwriteFactory != 0)
            {
                _ = FactoryUnregisterFontFileLoader(_dwriteFactory, _inMemoryFontLoader);
                _inMemoryLoaderRegistered = false;
            }
            ComRelease(ref _inMemoryFontLoader);
            ComRelease(ref _systemFontCollection);
            ComRelease(ref _dwriteFactory5);
            ComRelease(ref _dwriteFactory2);
            ComRelease(ref _dwriteFactory);

            if (_spanEffectPool != null)
            {
                NativeMemory.Free(_spanEffectPool);
                _spanEffectPool = null;
                _spanEffectPoolCapacity = 0;
            }

            if (_drawSessionHandle.IsAllocated)
            {
                _drawSessionHandle.Free();
            }

            _fallbackParserEngine.Dispose();
        }
    }

    private TextMetrics MeasurePlainTextCoreLocked(
        in TextMeasureRequest request,
        string text,
        float fontSize,
        string family,
        bool hasMaxWidth)
    {
        var style = new TextParagraphStyle
        {
            FontWeight = request.FontWeight,
            FontStyle = request.FontStyle == CssFontStyle.Italic ? TextFontStyle.Italic : TextFontStyle.Normal,
            LineHeight = request.LineHeight,
            FontFamily = family,
            LetterSpacing = request.LetterSpacing,
            WordBreak = request.WordBreak,
            OverflowWrap = request.OverflowWrap
        };

        // Measure empty string via sentinel single-space line metrics
        if (text.Length == 0)
        {
            nint emptyLayout = CreateConfiguredTextLayoutLocked(
                " ",
                fontSize,
                UnconstrainedLayoutDimension,
                hasMaxWidth: false,
                style,
                attachSpanEffects: false,
                defaultColorRgba: 0xFFFF_FFFFu,
                out _,
                out var emptyBaseline);
            if (emptyLayout == 0)
            {
                return EstimatedTextMeasurer.Instance.Measure(in request);
            }

            try
            {
                DWRITE_TEXT_METRICS etm = default;
                _ = TextLayoutGetMetrics(emptyLayout, &etm);
                var lh = etm.Height > 0f ? etm.Height : (request.LineHeight > 0f ? fontSize * request.LineHeight : fontSize * 1.4f);
                var bl = emptyBaseline > 0f ? emptyBaseline : fontSize * 0.8f;
                return new TextMetrics(0f, lh, bl, 1, 0f, 0f);
            }
            finally
            {
                ComRelease(ref emptyLayout);
            }
        }

        // First create unconstrained layout to measure exact MaxIntrinsicWidth & MinIntrinsicWidth
        nint unwrappedLayout = CreateConfiguredTextLayoutLocked(
            text,
            fontSize,
            UnconstrainedLayoutDimension,
            hasMaxWidth: false,
            style,
            attachSpanEffects: false,
            defaultColorRgba: 0xFFFF_FFFFu,
            out _,
            out var firstBaseline);
        if (unwrappedLayout == 0)
        {
            return EstimatedTextMeasurer.Instance.Measure(in request);
        }

        try
        {
            DWRITE_TEXT_METRICS utm = default;
            _ = TextLayoutGetMetrics(unwrappedLayout, &utm);

            var maxIntrinsic = MathF.Max(utm.Width, utm.WidthIncludingTrailingWhitespace);
            float minIntrinsic = 0f;
            if (request.WordBreak == CssWordBreak.BreakAll || request.OverflowWrap == CssOverflowWrap.Anywhere)
            {
                minIntrinsic = MathF.Min(maxIntrinsic, fontSize + MathF.Max(0f, request.LetterSpacing));
            }
            else
            {
                _ = TextLayoutDetermineMinWidth(unwrappedLayout, &minIntrinsic);
                if (minIntrinsic > maxIntrinsic)
                {
                    minIntrinsic = maxIntrinsic;
                }
            }

            var baseline = firstBaseline > 0f ? firstBaseline : fontSize * 0.8f;
            if (!hasMaxWidth || maxIntrinsic <= request.MaxWidth)
            {
                var lines = Math.Max(1, (int)utm.LineCount);
                return new TextMetrics(maxIntrinsic, utm.Height, baseline, lines, minIntrinsic, maxIntrinsic);
            }

            // Re-wrap constrained to request.MaxWidth
            _ = TextLayoutSetWordWrapping(unwrappedLayout, MapWordWrapping(hasMaxWidth: true, request.WordBreak, request.OverflowWrap));
            _ = TextLayoutSetMaxWidth(unwrappedLayout, request.MaxWidth);

            DWRITE_TEXT_METRICS wtm = default;
            _ = TextLayoutGetMetrics(unwrappedLayout, &wtm);
            var wrappedLines = Math.Max(1, (int)wtm.LineCount);
            var wrappedWidth = wrappedLines == 1
                ? MathF.Max(wtm.Width, wtm.WidthIncludingTrailingWhitespace)
                : wtm.Width;

            return new TextMetrics(wrappedWidth, wtm.Height, baseline, wrappedLines, minIntrinsic, maxIntrinsic);
        }
        finally
        {
            ComRelease(ref unwrappedLayout);
        }
    }

    private RichTextMetrics MeasureRichTextCoreLocked(
        string fullText,
        float baseSize,
        float maxWidth,
        bool hasMaxWidth,
        TextParagraphStyle? style)
    {
        if (fullText.Length == 0)
        {
            var req = new TextMeasureRequest(
                string.Empty,
                baseSize,
                float.PositiveInfinity,
                style?.FontWeight ?? 400,
                style?.LineHeight ?? 0f,
                style?.FontFamily);
            var emptyM = MeasurePlainTextCoreLocked(in req, string.Empty, baseSize, style?.FontFamily ?? FontOptions.PrimaryFamily, hasMaxWidth: false);
            return new RichTextMetrics(
                0f,
                emptyM.Height,
                emptyM.AlphabeticBaseline,
                emptyM.AlphabeticBaseline + (baseSize * 0.12f),
                1,
                0f,
                0f,
                DidExceedMaxLines: false);
        }

        // Measure unconstrained intrinsic width first
        nint unwrapped = CreateConfiguredTextLayoutLocked(
            fullText,
            baseSize,
            UnconstrainedLayoutDimension,
            hasMaxWidth: false,
            style,
            attachSpanEffects: false,
            defaultColorRgba: 0xFFFF_FFFFu,
            out _,
            out _);
        float maxIntrinsic = 0f;
        float minIntrinsic = 0f;
        if (unwrapped != 0)
        {
            try
            {
                DWRITE_TEXT_METRICS utm = default;
                _ = TextLayoutGetMetrics(unwrapped, &utm);
                maxIntrinsic = MathF.Max(utm.Width, utm.WidthIncludingTrailingWhitespace);
                _ = TextLayoutDetermineMinWidth(unwrapped, &minIntrinsic);
                if (minIntrinsic > maxIntrinsic)
                {
                    minIntrinsic = maxIntrinsic;
                }
            }
            finally
            {
                ComRelease(ref unwrapped);
            }
        }

        nint layout = CreateConfiguredTextLayoutLocked(
            fullText,
            baseSize,
            hasMaxWidth ? maxWidth : UnconstrainedLayoutDimension,
            hasMaxWidth,
            style,
            attachSpanEffects: false,
            defaultColorRgba: 0xFFFF_FFFFu,
            out var clampedHeight,
            out var firstBaseline,
            out var totalUnclampedLines);
        if (layout == 0)
        {
            return TextBaselineAligner.EstimateRichText(fullText, baseSize, maxWidth, style);
        }

        try
        {
            DWRITE_TEXT_METRICS tm = default;
            _ = TextLayoutGetMetrics(layout, &tm);

            var maxLines = style?.MaxLines ?? 0u;
            var didExceed = maxLines > 0u && totalUnclampedLines > (int)maxLines;
            var visibleLineCount = maxLines > 0u
                ? Math.Max(1, Math.Min(totalUnclampedLines, (int)maxLines))
                : Math.Max(1, (int)tm.LineCount);
            var height = clampedHeight > 0f ? clampedHeight : tm.Height;
            var width = visibleLineCount == 1
                ? MathF.Max(tm.Width, tm.WidthIncludingTrailingWhitespace)
                : tm.Width;
            if (hasMaxWidth && !string.IsNullOrEmpty(style?.Ellipsis) && width > maxWidth)
            {
                width = maxWidth;
            }

            var alphaBaseline = firstBaseline > 0f ? firstBaseline : baseSize * 0.8f;
            var ideoBaseline = MathF.Min(height, alphaBaseline + (baseSize * 0.12f));

            return new RichTextMetrics(
                width,
                height,
                alphaBaseline,
                ideoBaseline,
                visibleLineCount,
                minIntrinsic,
                maxIntrinsic,
                didExceed);
        }
        finally
        {
            ComRelease(ref layout);
        }
    }

    private nint CreateConfiguredTextLayoutLocked(
        string fullText,
        float baseFontSize,
        float maxWidth,
        bool hasMaxWidth,
        TextParagraphStyle? style,
        bool attachSpanEffects,
        uint defaultColorRgba,
        out float clampedHeight,
        out float firstLineBaseline)
        => CreateConfiguredTextLayoutLocked(
            fullText,
            baseFontSize,
            maxWidth,
            hasMaxWidth,
            style,
            attachSpanEffects,
            defaultColorRgba,
            out clampedHeight,
            out firstLineBaseline,
            out _);

    private nint CreateConfiguredTextLayoutLocked(
        string fullText,
        float baseFontSize,
        float maxWidth,
        bool hasMaxWidth,
        TextParagraphStyle? style,
        bool attachSpanEffects,
        uint defaultColorRgba,
        out float clampedHeight,
        out float firstLineBaseline,
        out int totalUnclampedLines)
    {
        clampedHeight = 0f;
        firstLineBaseline = 0f;
        totalUnclampedLines = 1;

        var baseWeight = Math.Clamp(style is { FontWeight: > 0 } ? style.FontWeight : 400, 1, 999);
        var baseStyle = (style?.FontStyle ?? TextFontStyle.Normal) == TextFontStyle.Italic
            ? DWRITE_FONT_STYLE_ITALIC
            : DWRITE_FONT_STYLE_NORMAL;
        var activeCollection = GetActiveFontCollectionLocked();
        var rootDWriteFamily = ResolveDirectWriteFamilyNameLocked(style?.FontFamily);

        var textFormat = GetOrCreateTextFormatLocked(rootDWriteFamily, baseFontSize, baseWeight, baseStyle, activeCollection);
        if (textFormat == 0)
        {
            return 0;
        }

        nint layout = 0;
        fixed (char* pText = fullText)
        {
            var hr = FactoryCreateTextLayout(
                _dwriteFactory,
                pText,
                (uint)fullText.Length,
                textFormat,
                MathF.Max(1f, maxWidth),
                UnconstrainedLayoutDimension,
                &layout);
            if (hr < 0 || layout == 0)
            {
                return 0;
            }
        }

        _ = TextLayoutSetTextAlignment(layout, MapTextAlignment(style?.Alignment ?? TextAlignment.Left));
        _ = TextLayoutSetWordWrapping(
            layout,
            MapWordWrapping(hasMaxWidth, style?.WordBreak ?? CssWordBreak.Normal, style?.OverflowWrap ?? CssOverflowWrap.Normal));

        ApplyScriptFallbackRangesLocked(layout, fullText, style, activeCollection, rootDWriteFamily);

        var lineHeightMult = style?.LineHeight ?? 0f;
        var maxSpanLineHeightPx = lineHeightMult > 0f ? baseFontSize * lineHeightMult : 0f;

        var fullRange = new DWRITE_TEXT_RANGE { StartPosition = 0u, Length = (uint)fullText.Length };
        var baseDecorations = style?.Decorations ?? TextDecorations.None;
        if ((baseDecorations & TextDecorations.Underline) != 0)
        {
            _ = TextLayoutSetUnderline(layout, 1, fullRange);
        }
        if ((baseDecorations & TextDecorations.LineThrough) != 0)
        {
            _ = TextLayoutSetStrikethrough(layout, 1, fullRange);
        }

        var letterSpacing = style?.LetterSpacing ?? 0f;
        if (MathF.Abs(letterSpacing) > 1e-4f && fullText.Length > 0)
        {
            var iidLayout1 = IidIDWriteTextLayout1;
            nint layout1 = 0;
            if (ComQueryInterface(layout, &iidLayout1, &layout1) >= 0 && layout1 != 0)
            {
                try
                {
                    _ = TextLayout1SetCharacterSpacing(layout1, 0f, letterSpacing, 0f, fullRange);
                }
                finally
                {
                    ComRelease(ref layout1);
                }
            }
        }

        // Apply multi-span typography overrides
        if (style?.Spans is { Count: > 0 } spans)
        {
            if (attachSpanEffects)
            {
                EnsureSpanEffectPoolLocked(spans.Count);
            }

            var maxSpanFontSize = baseFontSize;
            uint cursor = 0u;

            for (var i = 0; i < spans.Count; i++)
            {
                var sp = spans[i];
                var len = (uint)(sp.Text?.Length ?? 0);
                if (len == 0u)
                {
                    continue;
                }

                var range = new DWRITE_TEXT_RANGE { StartPosition = cursor, Length = len };
                var runSize = sp.FontSize > 0f ? sp.FontSize : baseFontSize;
                if (runSize > maxSpanFontSize)
                {
                    maxSpanFontSize = runSize;
                }
                if (sp.LineHeight > 0f && runSize * sp.LineHeight > maxSpanLineHeightPx)
                {
                    maxSpanLineHeightPx = runSize * sp.LineHeight;
                }

                if (sp.FontSize > 0f && MathF.Abs(sp.FontSize - baseFontSize) > 1e-3f)
                {
                    _ = TextLayoutSetFontSize(layout, sp.FontSize, range);
                }

                if (sp.FontWeight > 0 && sp.FontWeight != baseWeight)
                {
                    _ = TextLayoutSetFontWeight(layout, Math.Clamp(sp.FontWeight, 1, 999), range);
                }

                if (sp.FontStyle == TextFontStyle.Italic && baseStyle != DWRITE_FONT_STYLE_ITALIC)
                {
                    _ = TextLayoutSetFontStyle(layout, DWRITE_FONT_STYLE_ITALIC, range);
                }

                if (!string.IsNullOrWhiteSpace(sp.FontFamily))
                {
                    var runDWriteFamily = ResolveDirectWriteFamilyNameLocked(sp.FontFamily);
                    if (!string.Equals(runDWriteFamily, rootDWriteFamily, StringComparison.OrdinalIgnoreCase))
                    {
                        if (activeCollection != _systemFontCollection)
                        {
                            _ = TextLayoutSetFontCollection(layout, activeCollection, range);
                        }
                        fixed (char* pFam = runDWriteFamily)
                        {
                            _ = TextLayoutSetFontFamilyName(layout, pFam, range);
                        }
                    }
                }

                var runDec = sp.Decorations != TextDecorations.None ? sp.Decorations : baseDecorations;
                if ((runDec & TextDecorations.Underline) != 0)
                {
                    _ = TextLayoutSetUnderline(layout, 1, range);
                }
                if ((runDec & TextDecorations.LineThrough) != 0)
                {
                    _ = TextLayoutSetStrikethrough(layout, 1, range);
                }

                if (attachSpanEffects)
                {
                    var fg = sp.ColorRgba != 0u ? sp.ColorRgba : defaultColorRgba;
                    var decCol = sp.DecorationColorRgba != 0u
                        ? sp.DecorationColorRgba
                        : (style.DecorationColorRgba != 0u ? style.DecorationColorRgba : fg);
                    _spanEffectPool[i] = new SpanEffectComObject
                    {
                        Vtbl = s_spanEffectVtbl,
                        ForegroundColorRgba = fg,
                        DecorationColorRgba = decCol
                    };
                    _ = TextLayoutSetDrawingEffect(layout, (nint)(&_spanEffectPool[i]), range);
                }

                cursor += len;
            }
        }

        if (maxSpanLineHeightPx > 0f)
        {
            var uniformBaseline = ComputeUniformHalfLeadingBaseline(layout, maxSpanLineHeightPx, baseFontSize);
            _ = TextLayoutSetLineSpacing(layout, DWRITE_LINE_SPACING_METHOD_UNIFORM, maxSpanLineHeightPx, uniformBaseline);
        }

        // Query line metrics for exact first-line alphabetic baseline and optional MaxLines / Ellipsis clamping
        uint lineCount = 0u;
        _ = TextLayoutGetLineMetrics(layout, null, 0u, &lineCount);
        totalUnclampedLines = Math.Max(1, (int)lineCount);

        if (lineCount > 0u)
        {
            var rented = lineCount <= 32u ? null : ArrayPool<DWRITE_LINE_METRICS>.Shared.Rent((int)lineCount);
            var stackBuf = stackalloc DWRITE_LINE_METRICS[32];
            fixed (DWRITE_LINE_METRICS* pHeap = rented)
            {
                var pLines = rented is null ? stackBuf : pHeap;
                uint actualLines = 0u;
                if (TextLayoutGetLineMetrics(layout, pLines, lineCount, &actualLines) >= 0 && actualLines > 0u)
                {
                    firstLineBaseline = pLines[0].Baseline;
                    totalUnclampedLines = (int)actualLines;

                    var maxLines = style?.MaxLines ?? 0u;
                    if (maxLines > 0u && actualLines > maxLines)
                    {
                        var heightSum = 0f;
                        for (uint l = 0u; l < maxLines; l++)
                        {
                            heightSum += pLines[l].Height;
                        }
                        clampedHeight = heightSum;
                        _ = TextLayoutSetMaxHeight(layout, heightSum);
                    }
                }
            }

            if (rented is not null)
            {
                ArrayPool<DWRITE_LINE_METRICS>.Shared.Return(rented);
            }
        }

        if (!string.IsNullOrEmpty(style?.Ellipsis) && (hasMaxWidth || clampedHeight > 0f))
        {
            if ((style.MaxLines == 1u || (!hasMaxWidth && clampedHeight <= 0f)) && clampedHeight <= 0f && style.MaxLines == 1u)
            {
                _ = TextLayoutSetWordWrapping(layout, DWRITE_WORD_WRAPPING_NO_WRAP);
            }

            nint ellipsisSign = 0;
            if (FactoryCreateEllipsisTrimmingSign(_dwriteFactory, textFormat, &ellipsisSign) >= 0 && ellipsisSign != 0)
            {
                try
                {
                    var trimming = new DWRITE_TRIMMING
                    {
                        Granularity = DWRITE_TRIMMING_GRANULARITY_CHARACTER,
                        Delimiter = 0u,
                        DelimiterCount = 0u
                    };
                    _ = TextLayoutSetTrimming(layout, &trimming, ellipsisSign);
                }
                finally
                {
                    ComRelease(ref ellipsisSign);
                }
            }
        }

        return layout;
    }

    private static float ComputeUniformHalfLeadingBaseline(nint layout, float targetSpacing, float fallbackFontSize)
    {
        DWRITE_LINE_METRICS defaultLm = default;
        uint actual = 0u;
        if (TextLayoutGetLineMetrics(layout, &defaultLm, 1u, &actual) >= 0
            && actual > 0u
            && defaultLm.Height > 0f
            && defaultLm.Baseline > 0f)
        {
            return defaultLm.Baseline + ((targetSpacing - defaultLm.Height) * 0.5f);
        }

        var estAsc = fallbackFontSize * 0.93f;
        var estDesc = fallbackFontSize * 0.24f;
        return estAsc + ((targetSpacing - (estAsc + estDesc)) * 0.5f);
    }

    private static void EmitSpanBackgroundsAndOverlinesLocked(
        nint layout,
        int totalLength,
        float scale,
        float baseSizeLogical,
        uint defaultColorRgba,
        float maxVisibleLocalY,
        TextParagraphStyle? style,
        bool recordingPlainTemplate,
        List<ShapedDecoration> recordedDecorations)
    {
        var baseDec = style?.Decorations ?? TextDecorations.None;
        var baseDecColor = style is { DecorationColorRgba: not 0u } ? style.DecorationColorRgba : defaultColorRgba;

        if (style?.Spans is { Count: > 0 } spans)
        {
            uint cursor = 0u;
            for (var i = 0; i < spans.Count; i++)
            {
                var sp = spans[i];
                var len = (uint)(sp.Text?.Length ?? 0);
                if (len == 0u)
                {
                    continue;
                }

                var runDec = sp.Decorations != TextDecorations.None ? sp.Decorations : baseDec;
                var hasBg = (sp.BackgroundRgba >> 24) != 0u;
                var hasOverline = (runDec & TextDecorations.Overline) != 0;

                if (hasBg || hasOverline)
                {
                    var runSize = sp.FontSize > 0f ? sp.FontSize : baseSizeLogical;
                    var overlineColor = sp.DecorationColorRgba != 0u
                        ? sp.DecorationColorRgba
                        : (sp.ColorRgba != 0u ? sp.ColorRgba : baseDecColor);
                    EmitHitRangeDecorations(
                        layout,
                        cursor,
                        len,
                        scale,
                        maxVisibleLocalY,
                        hasBg ? sp.BackgroundRgba : 0u,
                        hasOverline,
                        overlineColor,
                        overlineUsesDefaultColor: false,
                        MathF.Max(1f, MathF.Round(runSize * scale * 0.075f)),
                        recordedDecorations);
                }

                cursor += len;
            }
            return;
        }

        if ((baseDec & TextDecorations.Overline) != 0 && totalLength > 0)
        {
            EmitHitRangeDecorations(
                layout,
                0u,
                (uint)totalLength,
                scale,
                maxVisibleLocalY,
                backgroundRgba: 0u,
                emitOverline: true,
                baseDecColor,
                overlineUsesDefaultColor: recordingPlainTemplate,
                MathF.Max(1f, MathF.Round(baseSizeLogical * scale * 0.075f)),
                recordedDecorations);
        }
    }

    private static void EmitHitRangeDecorations(
        nint layout,
        uint startPos,
        uint length,
        float scale,
        float maxVisibleLocalY,
        uint backgroundRgba,
        bool emitOverline,
        uint overlineColor,
        bool overlineUsesDefaultColor,
        float overlineThicknessPhys,
        List<ShapedDecoration> recordedDecorations)
    {
        uint count = 0u;
        _ = TextLayoutHitTestTextRange(layout, startPos, length, 0f, 0f, null, 0u, &count);
        if (count == 0u)
        {
            return;
        }

        var cap = (int)Math.Min(count, 64u);
        var boxes = stackalloc DWRITE_HIT_TEST_METRICS[cap];
        if (TextLayoutHitTestTextRange(layout, startPos, length, 0f, 0f, boxes, (uint)cap, &count) < 0)
        {
            return;
        }

        var n = Math.Min((int)count, cap);
        for (var i = 0; i < n; i++)
        {
            ref readonly var b = ref boxes[i];
            if (b.Top >= maxVisibleLocalY || b.Width <= 0f || b.Height <= 0f)
            {
                continue;
            }

            var px = b.Left * scale;
            var py = b.Top * scale;
            var pw = b.Width * scale;
            var ph = b.Height * scale;

            if ((backgroundRgba >> 24) != 0u)
            {
                recordedDecorations.Add(new ShapedDecoration(px, py, pw, ph, backgroundRgba, UsesDefaultDecorationColor: false));
            }
            if (emitOverline)
            {
                recordedDecorations.Add(new ShapedDecoration(px, py + 0.5f, pw, overlineThicknessPhys, overlineColor, UsesDefaultDecorationColor: overlineUsesDefaultColor));
            }
        }
    }

    private void DrawGlyphRunCallbackLocked(
        ActiveDrawSession session,
        float baselineOriginLogicalX,
        float baselineOriginLogicalY,
        int measuringMode,
        DWRITE_GLYPH_RUN* glyphRun,
        DWRITE_GLYPH_RUN_DESCRIPTION* glyphRunDesc,
        nint clientDrawingEffect)
    {
        if (glyphRun == null || glyphRun->FontFace == 0 || glyphRun->GlyphCount == 0u)
        {
            return;
        }

        if (baselineOriginLogicalY > session.MaxVisibleLocalY)
        {
            return;
        }

        var hasSpanEffect = clientDrawingEffect != 0;
        var fgColor = hasSpanEffect
            ? ((SpanEffectComObject*)clientDrawingEffect)->ForegroundColorRgba
            : session.DefaultColorRgba;

        if (!session.RecordingPlainTemplate && (fgColor >> 24) == 0u)
        {
            return;
        }

        // Check for multi-layer COLR/CPAL color emoji glyph runs via IDWriteFactory2::TranslateColorGlyphRun (slot 28)
        if (_dwriteFactory2 != 0)
        {
            nint colorEnum = 0;
            var hr = Factory2TranslateColorGlyphRun(
                _dwriteFactory2,
                baselineOriginLogicalX,
                baselineOriginLogicalY,
                glyphRun,
                glyphRunDesc,
                measuringMode,
                null,
                0u,
                &colorEnum);
            if (hr >= 0 && colorEnum != 0)
            {
                try
                {
                    var fgAlpha = ((fgColor >> 24) & 0xFFu) / 255f;
                    while (true)
                    {
                        int hasRun = 0;
                        if (ColorEnumMoveNext(colorEnum, &hasRun) < 0 || hasRun == 0)
                        {
                            break;
                        }

                        DWRITE_COLOR_GLYPH_RUN* colorRun = null;
                        if (ColorEnumGetCurrentRun(colorEnum, &colorRun) < 0 || colorRun == null)
                        {
                            break;
                        }

                        byte layerMode;
                        uint layerColor;
                        if (colorRun->PaletteIndex == DWRITE_NO_PALETTE_INDEX)
                        {
                            if (!hasSpanEffect && session.RecordingPlainTemplate)
                            {
                                layerMode = ShapedColorDefaultForeground;
                                layerColor = 0u;
                            }
                            else
                            {
                                layerMode = ShapedColorExplicitRgba;
                                layerColor = fgColor;
                            }
                        }
                        else if (!hasSpanEffect && session.RecordingPlainTemplate)
                        {
                            layerMode = ShapedColorPaletteScaleDefaultAlpha;
                            layerColor = PackDWriteColorF(in colorRun->RunColor, 1f);
                        }
                        else
                        {
                            layerMode = ShapedColorExplicitRgba;
                            layerColor = PackDWriteColorF(in colorRun->RunColor, fgAlpha);
                        }

                        RecordSingleLayerGlyphRunLocked(
                            session,
                            colorRun->BaselineOriginX,
                            colorRun->BaselineOriginY,
                            &colorRun->GlyphRun,
                            layerColor,
                            layerMode);
                    }
                    return;
                }
                finally
                {
                    ComRelease(ref colorEnum);
                }
            }
        }

        var monoMode = !hasSpanEffect && session.RecordingPlainTemplate
            ? ShapedColorDefaultForeground
            : ShapedColorExplicitRgba;
        RecordSingleLayerGlyphRunLocked(
            session,
            baselineOriginLogicalX,
            baselineOriginLogicalY,
            glyphRun,
            monoMode == ShapedColorDefaultForeground ? 0u : fgColor,
            monoMode);
    }

    private ulong GetOrComputeFontFaceIdentityLocked(nint fontFace)
    {
        if (fontFace == 0) return 0UL;
        if (_fontFaceIdentityCache.TryGetValue(fontFace, out var cached))
        {
            return cached;
        }
        var computed = ComputeStableFontFaceIdentity(fontFace);
        _fontFaceIdentityCache[fontFace] = computed;
        return computed;
    }

    private void RecordSingleLayerGlyphRunLocked(
        ActiveDrawSession session,
        float baselineOriginLogicalX,
        float baselineOriginLogicalY,
        DWRITE_GLYPH_RUN* glyphRun,
        uint colorRgba,
        byte colorMode)
    {
        var recordedGlyphs = session.RecordedGlyphs;
        var recordedFaces = session.RecordedFaces;
        if (recordedGlyphs is null || recordedFaces is null)
        {
            return;
        }

        var scale = session.ScaleFactor;
        var fontFace = glyphRun->FontFace;
        if (!recordedFaces.Contains(fontFace))
        {
            ComAddRef(fontFace);
            recordedFaces.Add(fontFace);
        }

        var faceIdentity = GetOrComputeFontFaceIdentityLocked(fontFace);
        var fontSizePhys = MathF.Max(1f, glyphRun->FontEmSize * scale);
        var sizeQuarterPx = (uint)Math.Clamp((int)MathF.Round(fontSizePhys * 4f), 4, 4095);

        var isRtl = (glyphRun->BidiLevel & 1u) != 0u;
        var curLocalPhysX = baselineOriginLogicalX * scale;
        var baseLocalPhysY = baselineOriginLogicalY * scale;

        var count = glyphRun->GlyphCount;
        var indices = glyphRun->GlyphIndices;
        var advances = glyphRun->GlyphAdvances;
        var offsets = glyphRun->GlyphOffsets;

        for (uint i = 0u; i < count; i++)
        {
            var glyphIndex = indices[i];
            var advPhys = advances != null ? advances[i] * scale : 0f;
            float offAdvPhys = 0f;
            float offAscPhys = 0f;
            if (offsets != null)
            {
                offAdvPhys = offsets[i].AdvanceOffset * scale;
                offAscPhys = offsets[i].AscenderOffset * scale;
            }

            float localOriginPhysX;
            if (isRtl)
            {
                localOriginPhysX = curLocalPhysX - advPhys - offAdvPhys;
                curLocalPhysX -= advPhys;
            }
            else
            {
                localOriginPhysX = curLocalPhysX + offAdvPhys;
                curLocalPhysX += advPhys;
            }

            var localOriginPhysY = baseLocalPhysY - offAscPhys;
            recordedGlyphs.Add(new ShapedGlyph(
                fontFace,
                faceIdentity,
                glyphIndex,
                fontSizePhys,
                sizeQuarterPx,
                localOriginPhysX,
                localOriginPhysY,
                colorRgba,
                colorMode));
        }
    }

    private ulong ComputeGlyphCacheKey(ulong faceIdentity, ushort glyphIndex, uint sizeQuarterPx, uint subBin)
    {
        // Hash canonical content-addressed DirectWrite face identity (font file loader + reference key + TTC index + simulations)
        // plus typography generation rather than the transient COM IDWriteFontFace* wrapper pointer, which DirectWrite
        // reallocates across per-frame IDWriteTextLayout lifecycles for fallback/CJK runs.
        var hash = 14695981039346656037UL;
        hash = (hash ^ faceIdentity) * 1099511628211UL;
        hash = (hash ^ glyphIndex) * 1099511628211UL;
        hash = (hash ^ sizeQuarterPx) * 1099511628211UL;
        hash = (hash ^ subBin) * 1099511628211UL;
        hash = (hash ^ _glyphCacheGeneration) * 1099511628211UL;
        return hash;
    }

    private static ulong ComputeStableFontFaceIdentity(nint fontFace)
    {
        const ulong fnvOffset = 14695981039346656037UL;
        const ulong fnvPrime = 1099511628211UL;

        if (fontFace == 0)
        {
            return 0UL;
        }

        var hash = fnvOffset;
        var faceType = (uint)FontFaceGetType(fontFace);
        var faceIndex = FontFaceGetIndex(fontFace);
        var simulations = (uint)FontFaceGetSimulations(fontFace);

        hash = (hash ^ faceType) * fnvPrime;
        hash = (hash ^ faceIndex) * fnvPrime;
        hash = (hash ^ simulations) * fnvPrime;

        uint fileCount = 0u;
        if (FontFaceGetFiles(fontFace, &fileCount, null) >= 0 && fileCount > 0u)
        {
            var stackFiles = stackalloc nint[4];
            var heapFiles = fileCount > 4u ? new nint[fileCount] : null;
            uint fetchedCount = fileCount;
            fixed (nint* pHeap = heapFiles)
            {
                var pFiles = heapFiles is null ? stackFiles : pHeap;
                if (FontFaceGetFiles(fontFace, &fetchedCount, pFiles) >= 0 && fetchedCount > 0u)
                {
                    var inspectCount = Math.Min(fetchedCount, 4u);
                    for (uint f = 0u; f < inspectCount; f++)
                    {
                        var file = pFiles[f];
                        if (file == 0)
                        {
                            continue;
                        }

                        nint loader = 0;
                        if (FontFileGetLoader(file, &loader) >= 0 && loader != 0)
                        {
                            nint loaderUnk = 0;
                            var iidUnk = IidIUnknown;
                            var canonicalLoader = ComQueryInterface(loader, &iidUnk, &loaderUnk) >= 0 && loaderUnk != 0
                                ? loaderUnk
                                : loader;
                            hash = (hash ^ unchecked((ulong)(nuint)canonicalLoader)) * fnvPrime;
                            ComRelease(ref loaderUnk);
                            ComRelease(ref loader);
                        }

                        void* refKey = null;
                        uint refKeySize = 0u;
                        if (FontFileGetReferenceKey(file, &refKey, &refKeySize) >= 0 && refKey != null && refKeySize > 0u)
                        {
                            hash = (hash ^ refKeySize) * fnvPrime;
                            var keyBytes = new ReadOnlySpan<byte>(refKey, (int)refKeySize);
                            for (var b = 0; b < keyBytes.Length; b++)
                            {
                                hash = (hash ^ keyBytes[b]) * fnvPrime;
                            }
                        }
                    }

                    for (uint f = 0u; f < fetchedCount; f++)
                    {
                        var file = pFiles[f];
                        ComRelease(ref file);
                    }

                    return hash;
                }
            }
        }

        return (hash ^ unchecked((ulong)(nuint)fontFace)) * fnvPrime;
    }

    private bool TryRasterizeSingleGlyphLocked(
        nint fontFace,
        ushort glyphIndex,
        float fontSizePhys,
        float subpixelOffsetX,
        ulong cacheKey,
        IGpuGlyphAtlasSink atlas,
        out GpuAtlasRegion region,
        out int bearingLeft,
        out int bearingTop,
        out bool isEmpty)
    {
        region = default;
        bearingLeft = 0;
        bearingTop = 0;
        isEmpty = false;

        if (_glyphBearings.Count >= MaxGlyphBearingCacheEntries)
        {
            _glyphBearings.Clear();
        }

        float zeroAdv = 0f;
        var singleRun = new DWRITE_GLYPH_RUN
        {
            FontFace = fontFace,
            FontEmSize = fontSizePhys,
            GlyphCount = 1u,
            GlyphIndices = &glyphIndex,
            GlyphAdvances = &zeroAdv,
            GlyphOffsets = null,
            IsSideways = 0,
            BidiLevel = 0u
        };

        nint analysis = 0;
        var hr = FactoryCreateGlyphRunAnalysis(
            _dwriteFactory,
            &singleRun,
            1.0f,
            null,
            DWRITE_RENDERING_MODE_NATURAL_SYMMETRIC,
            DWRITE_MEASURING_MODE_NATURAL,
            subpixelOffsetX,
            0.0f,
            &analysis);

        var textureType = DWRITE_TEXTURE_CLEARTYPE_3x1;
        if (hr < 0 || analysis == 0)
        {
            hr = FactoryCreateGlyphRunAnalysis(
                _dwriteFactory,
                &singleRun,
                1.0f,
                null,
                DWRITE_RENDERING_MODE_ALIASED,
                DWRITE_MEASURING_MODE_NATURAL,
                subpixelOffsetX,
                0.0f,
                &analysis);
            if (hr < 0 || analysis == 0)
            {
                return false;
            }
            textureType = DWRITE_TEXTURE_ALIASED_1x1;
        }

        try
        {
            WIN32_RECT bounds = default;
            hr = GlyphAnalysisGetAlphaTextureBounds(analysis, textureType, &bounds);
            if (hr < 0 && textureType == DWRITE_TEXTURE_CLEARTYPE_3x1)
            {
                textureType = DWRITE_TEXTURE_ALIASED_1x1;
                hr = GlyphAnalysisGetAlphaTextureBounds(analysis, textureType, &bounds);
            }

            if (hr < 0)
            {
                return false;
            }

            var w = bounds.Right - bounds.Left;
            var h = bounds.Bottom - bounds.Top;
            if (w <= 0 || h <= 0)
            {
                isEmpty = true;
                _glyphBearings[cacheKey] = new CachedGlyphBearing(0, 0, IsEmpty: true);
                return true;
            }

            if (w > 512 || h > 512)
            {
                return false;
            }

            var pixelCount = w * h;
            if (_alphaScratch.Length < pixelCount)
            {
                _alphaScratch = new byte[Math.Max(pixelCount, _alphaScratch.Length * 2)];
            }

            if (textureType == DWRITE_TEXTURE_CLEARTYPE_3x1)
            {
                var rgbBytes = pixelCount * 3;
                if (_rgbScratch.Length < rgbBytes)
                {
                    _rgbScratch = new byte[Math.Max(rgbBytes, _rgbScratch.Length * 2)];
                }

                fixed (byte* pRgb = _rgbScratch)
                {
                    if (GlyphAnalysisCreateAlphaTexture(analysis, DWRITE_TEXTURE_CLEARTYPE_3x1, &bounds, pRgb, (uint)rgbBytes) < 0)
                    {
                        return false;
                    }

                    var lut = TrueTypeFontParser.Gamma85Lut;
                    fixed (byte* pAlpha = _alphaScratch)
                    {
                        for (var p = 0; p < pixelCount; p++)
                        {
                            var idx3 = p * 3;
                            var avg = (pRgb[idx3] + pRgb[idx3 + 1] + pRgb[idx3 + 2] + 1) / 3;
                            pAlpha[p] = lut[avg];
                        }
                    }
                }
            }
            else
            {
                fixed (byte* pAlpha = _alphaScratch)
                {
                    if (GlyphAnalysisCreateAlphaTexture(analysis, DWRITE_TEXTURE_ALIASED_1x1, &bounds, pAlpha, (uint)pixelCount) < 0)
                    {
                        return false;
                    }
                }
            }

            if (!atlas.TryInsertAlphaGlyph(cacheKey, w, h, _alphaScratch.AsSpan(0, pixelCount), out region))
            {
                return false;
            }

            bearingLeft = bounds.Left;
            bearingTop = bounds.Top;
            _glyphBearings[cacheKey] = new CachedGlyphBearing((short)bearingLeft, (short)bearingTop, IsEmpty: false);
            return true;
        }
        finally
        {
            ComRelease(ref analysis);
        }
    }

    private static uint PackDWriteColorF(in DWRITE_COLOR_F color, float paragraphAlpha)
    {
        var a = (uint)Math.Clamp((int)MathF.Round(color.A * paragraphAlpha * 255f), 0, 255);
        var r = (uint)Math.Clamp((int)MathF.Round(color.R * 255f), 0, 255);
        var g = (uint)Math.Clamp((int)MathF.Round(color.G * 255f), 0, 255);
        var b = (uint)Math.Clamp((int)MathF.Round(color.B * 255f), 0, 255);
        return (a << 24) | (r << 16) | (g << 8) | b;
    }

    private nint GetOrCreateTextFormatLocked(string dwriteFamily, float fontSize, int weight, int style, nint collection)
    {
        var key = new TextFormatKey(
            dwriteFamily,
            (int)MathF.Round(fontSize * 1000f),
            weight,
            style,
            collection);
        if (_textFormatCache.TryGetValue(key, out var cached) && cached != 0)
        {
            return cached;
        }

        if (_textFormatCache.Count >= MaxTextFormatCacheEntries)
        {
            ReleaseCachedTextFormatsLocked();
        }

        nint created = 0;
        ReadOnlySpan<char> emptyLocale = "\0";
        fixed (char* pFam = dwriteFamily)
        fixed (char* pLocale = emptyLocale)
        {
            var hr = FactoryCreateTextFormat(
                _dwriteFactory,
                pFam,
                collection,
                weight,
                style,
                DWRITE_FONT_STRETCH_NORMAL,
                fontSize,
                pLocale,
                &created);
            if (hr < 0 || created == 0)
            {
                fixed (char* pFallback = "Segoe UI")
                {
                    _ = FactoryCreateTextFormat(
                        _dwriteFactory,
                        pFallback,
                        _systemFontCollection,
                        weight,
                        style,
                        DWRITE_FONT_STRETCH_NORMAL,
                        fontSize,
                        pLocale,
                        &created);
                }
            }
        }

        if (created != 0)
        {
            _textFormatCache[key] = created;
        }
        return created;
    }

    private nint GetActiveFontCollectionLocked()
    {
        if (_customFontFiles.Count == 0 || _dwriteFactory5 == 0)
        {
            return _systemFontCollection;
        }

        if (!_customCollectionDirty && _mergedCustomFontCollection != 0)
        {
            return _mergedCustomFontCollection;
        }

        ComRelease(ref _mergedCustomFontCollection);

        nint builder1 = 0;
        nint sysFontSet = 0;
        nint mergedFontSet = 0;
        try
        {
            if (Factory5CreateFontSetBuilder1(_dwriteFactory5, &builder1) < 0 || builder1 == 0)
            {
                return _systemFontCollection;
            }

            if (Factory3GetSystemFontSet(_dwriteFactory5, &sysFontSet) >= 0 && sysFontSet != 0)
            {
                _ = FontSetBuilderAddFontSet(builder1, sysFontSet);
            }

            for (var i = 0; i < _customFontFiles.Count; i++)
            {
                if (_customFontFiles[i] != 0)
                {
                    _ = FontSetBuilder1AddFontFile(builder1, _customFontFiles[i]);
                }
            }

            if (FontSetBuilderCreateFontSet(builder1, &mergedFontSet) < 0 || mergedFontSet == 0)
            {
                return _systemFontCollection;
            }

            nint collection1 = 0;
            if (Factory3CreateFontCollectionFromFontSet(_dwriteFactory5, mergedFontSet, &collection1) >= 0 && collection1 != 0)
            {
                _mergedCustomFontCollection = collection1;
                _customCollectionDirty = false;
                return _mergedCustomFontCollection;
            }
        }
        finally
        {
            ComRelease(ref mergedFontSet);
            ComRelease(ref sysFontSet);
            ComRelease(ref builder1);
        }

        return _systemFontCollection;
    }

    private string ResolveDirectWriteFamilyNameLocked(string? requestedFamily)
    {
        if (string.IsNullOrWhiteSpace(requestedFamily))
        {
            return MapSingleDirectWriteCandidateLocked(FontOptions.PrimaryFamily);
        }

        if (_resolvedFontStackCache.TryGetValue(requestedFamily, out var cached))
        {
            return cached;
        }

        var activeCollection = GetActiveFontCollectionLocked();
        string resolved;
        if (!requestedFamily.Contains(','))
        {
            resolved = MapSingleDirectWriteCandidateLocked(requestedFamily);
        }
        else
        {
            string? firstCandidate = null;
            string? matchedCandidate = null;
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

                var trimmed = part.Trim();
                while (trimmed.Length > 0 && (trimmed[0] is '"' or '\'')) trimmed = trimmed[1..];
                while (trimmed.Length > 0 && (trimmed[^1] is '"' or '\'')) trimmed = trimmed[..^1];
                trimmed = trimmed.Trim();
                if (trimmed.IsEmpty)
                {
                    continue;
                }

                var candidate = MapSingleDirectWriteCandidateLocked(trimmed.ToString());
                firstCandidate ??= candidate;

                if (activeCollection != 0 && FontCollectionHasFamilyLocked(activeCollection, candidate))
                {
                    matchedCandidate = candidate;
                    break;
                }
            }

            resolved = matchedCandidate ?? firstCandidate ?? "Segoe UI";
        }

        if (_resolvedFontStackCache.Count >= 256)
        {
            _resolvedFontStackCache.Clear();
        }
        _resolvedFontStackCache[requestedFamily] = resolved;
        return resolved;
    }

    private string MapSingleDirectWriteCandidateLocked(string rawToken)
    {
        var normalized = FontFallbackResolver.NormalizeFamilyName(rawToken, FontOptions.PrimaryFamily);

        if (_familyToDirectWriteName.TryGetValue(rawToken, out var directMapped))
        {
            return directMapped;
        }

        if (_familyToDirectWriteName.TryGetValue(normalized, out var mapped))
        {
            return mapped;
        }

        if (string.Equals(normalized, FontOptions.PrimaryFamily, StringComparison.OrdinalIgnoreCase)
            || string.Equals(normalized, FontRegistryOptions.DefaultSansFamily, StringComparison.OrdinalIgnoreCase))
        {
            return "Segoe UI";
        }
        if (string.Equals(normalized, FontRegistryOptions.DefaultMonoFamily, StringComparison.OrdinalIgnoreCase))
        {
            return "Consolas";
        }
        if (string.Equals(normalized, FontRegistryOptions.DefaultCjkFamily, StringComparison.OrdinalIgnoreCase))
        {
            return "Microsoft YaHei";
        }
        if (string.Equals(normalized, FontRegistryOptions.DefaultEmojiFamily, StringComparison.OrdinalIgnoreCase))
        {
            return "Segoe UI Emoji";
        }

        return normalized;
    }

    private static bool FontCollectionHasFamilyLocked(nint collection, string familyName)
    {
        if (collection == 0 || string.IsNullOrWhiteSpace(familyName))
        {
            return false;
        }

        uint index = 0u;
        int exists = 0;
        fixed (char* pFam = familyName)
        {
            return FontCollectionFindFamilyName(collection, pFam, &index, &exists) >= 0 && exists != 0;
        }
    }

    private static int MapTextAlignment(TextAlignment alignment) => alignment switch
    {
        TextAlignment.Center => DWRITE_TEXT_ALIGNMENT_CENTER,
        TextAlignment.Right or TextAlignment.End => DWRITE_TEXT_ALIGNMENT_TRAILING,
        TextAlignment.Justify => DWRITE_TEXT_ALIGNMENT_JUSTIFIED,
        _ => DWRITE_TEXT_ALIGNMENT_LEADING
    };

    private static int MapWordWrapping(bool hasMaxWidth, CssWordBreak wordBreak, CssOverflowWrap overflowWrap)
    {
        if (!hasMaxWidth)
        {
            return DWRITE_WORD_WRAPPING_NO_WRAP;
        }
        if (wordBreak == CssWordBreak.BreakAll)
        {
            return DWRITE_WORD_WRAPPING_CHARACTER;
        }
        if (wordBreak == CssWordBreak.KeepAll && overflowWrap == CssOverflowWrap.Normal)
        {
            return DWRITE_WORD_WRAPPING_WRAP;
        }
        return DWRITE_WORD_WRAPPING_EMERGENCY_BREAK;
    }

    private void ApplyScriptFallbackRangesLocked(
        nint layout,
        string fullText,
        TextParagraphStyle? style,
        nint activeCollection,
        string rootDWriteFamily)
    {
        if (fullText.Length == 0)
        {
            return;
        }

        FontFallbackResolver.BuildFallbackChain(
            style?.FontFamily,
            style?.FontFallbackChain,
            FontOptions.DefaultFallbackChain,
            _fallbackChainScratch,
            FontOptions.PrimaryFamily);
        _scriptRuns.Clear();
        FontFallbackResolver.SegmentTextByScript(
            fullText.AsSpan(),
            _fallbackChainScratch,
            _coverageLookup,
            _scriptRuns,
            FontOptions.PrimaryFamily);

        for (var i = 0; i < _scriptRuns.Count; i++)
        {
            var run = _scriptRuns[i];
            if (run.Length <= 0)
            {
                continue;
            }

            var directWriteFamily = ResolveDirectWriteFamilyNameLocked(run.FontFamily);
            if (string.Equals(directWriteFamily, rootDWriteFamily, StringComparison.OrdinalIgnoreCase)
                || !FontCollectionHasFamilyLocked(activeCollection, directWriteFamily))
            {
                continue;
            }

            var range = new DWRITE_TEXT_RANGE
            {
                StartPosition = (uint)run.Start,
                Length = (uint)run.Length
            };
            if (activeCollection != 0)
            {
                _ = TextLayoutSetFontCollection(layout, activeCollection, range);
            }
            fixed (char* pFamily = directWriteFamily)
            {
                _ = TextLayoutSetFontFamilyName(layout, pFamily, range);
            }
        }
    }

    private void InitializeFontCatalogLocked()
    {
        var list = new List<FontRegistration>(10);
        var winFontsDir = Environment.GetFolderPath(Environment.SpecialFolder.Fonts);

        if (FontOptions.IncludeSystemDefaultFonts)
        {
            if (!string.IsNullOrEmpty(winFontsDir) && Directory.Exists(winFontsDir))
            {
                var primary = FontOptions.PrimaryFamily;
                var hasSegoe = TryQueueSystemFont(list, winFontsDir, "segoeui.ttf", primary, false, FontScriptCoverage.Latin, 400, TextFontStyle.Normal);
                _ = TryQueueSystemFont(list, winFontsDir, "segoeuib.ttf", primary, false, FontScriptCoverage.Latin, 700, TextFontStyle.Normal);
                _ = TryQueueSystemFont(list, winFontsDir, "segoeuii.ttf", primary, false, FontScriptCoverage.Latin, 400, TextFontStyle.Italic);
                _ = TryQueueSystemFont(list, winFontsDir, "segoeuiz.ttf", primary, false, FontScriptCoverage.Latin, 700, TextFontStyle.Italic);
                if (!hasSegoe)
                {
                    _ = TryQueueSystemFont(list, winFontsDir, "arial.ttf", primary, false, FontScriptCoverage.Latin, 400, TextFontStyle.Normal);
                }

                _ = TryQueueSystemFont(list, winFontsDir, "consola.ttf", FontRegistryOptions.DefaultMonoFamily, false, FontScriptCoverage.Monospace | FontScriptCoverage.Latin, 400, TextFontStyle.Normal);

                if (!TryQueueSystemFont(list, winFontsDir, "msyh.ttc", FontRegistryOptions.DefaultCjkFamily, FontOptions.LazyLoadCjkFonts, FontScriptCoverage.Cjk | FontScriptCoverage.Latin, 400, TextFontStyle.Normal))
                {
                    _ = TryQueueSystemFont(list, winFontsDir, "simhei.ttf", FontRegistryOptions.DefaultCjkFamily, FontOptions.LazyLoadCjkFonts, FontScriptCoverage.Cjk | FontScriptCoverage.Latin, 400, TextFontStyle.Normal);
                }

                if (!TryQueueSystemFont(list, winFontsDir, "seguiemj.ttf", FontRegistryOptions.DefaultEmojiFamily, FontOptions.LazyLoadEmojiFonts, FontScriptCoverage.Emoji, 400, TextFontStyle.Normal))
                {
                    list.Add(new FontRegistration(FontRegistryOptions.DefaultEmojiFamily, FilePath: null, LazyLoad: FontOptions.LazyLoadEmojiFonts, ScriptCoverage: FontScriptCoverage.Emoji));
                }
            }
            else
            {
                list.Add(new FontRegistration(FontOptions.PrimaryFamily, FilePath: null, LazyLoad: false, ScriptCoverage: FontScriptCoverage.Latin));
                list.Add(new FontRegistration(FontRegistryOptions.DefaultMonoFamily, FilePath: null, LazyLoad: false, ScriptCoverage: FontScriptCoverage.Monospace | FontScriptCoverage.Latin));
                list.Add(new FontRegistration(FontRegistryOptions.DefaultCjkFamily, FilePath: null, LazyLoad: FontOptions.LazyLoadCjkFonts, ScriptCoverage: FontScriptCoverage.Cjk | FontScriptCoverage.Latin));
                list.Add(new FontRegistration(FontRegistryOptions.DefaultEmojiFamily, FilePath: null, LazyLoad: FontOptions.LazyLoadEmojiFonts, ScriptCoverage: FontScriptCoverage.Emoji));
            }
        }

        if (FontOptions.CustomFonts is { Count: > 0 } custom)
        {
            for (var i = 0; i < custom.Count; i++)
            {
                list.Add(custom[i]);
            }
        }

        for (var i = 0; i < list.Count; i++)
        {
            var reg = list[i];
            AddCoverageLocked(reg.FamilyAlias, reg.ScriptCoverage);
            if (_registeredKeys.Contains(reg.DeduplicationKey))
            {
                continue;
            }

            if (reg.LazyLoad)
            {
                QueueDeferredLocked(reg);
            }
            else
            {
                double readMs = 0.0;
                double regMs = 0.0;
                long bytes = 0L;
                if (MaterializeRegistrationLocked(reg, ref readMs, ref regMs, ref bytes))
                {
                    _startupReadMs += readMs;
                    _startupRegisterMs += regMs;
                    _startupBytesLoaded += bytes;
                    _startupFontsLoaded++;
                }
            }
        }
    }

    private static bool TryQueueSystemFont(
        List<FontRegistration> list,
        string dir,
        string fileName,
        string alias,
        bool lazyLoad,
        FontScriptCoverage coverage,
        int weight,
        TextFontStyle style)
    {
        var path = Path.Combine(dir, fileName);
        if (!File.Exists(path))
        {
            return false;
        }
        list.Add(new FontRegistration(alias, path, default, lazyLoad, coverage, weight, style));
        return true;
    }

    private bool MaterializeRegistrationLocked(
        FontRegistration reg,
        ref double readMs,
        ref double regMs,
        ref long bytesLoaded)
    {
        if (_registeredKeys.Contains(reg.DeduplicationKey))
        {
            return false;
        }

        var winFontsDir = Environment.GetFolderPath(Environment.SpecialFolder.Fonts);
        if (TryMapSystemFontAlias(reg, winFontsDir, out var sysFamily))
        {
            _familyToDirectWriteName[reg.FamilyAlias] = sysFamily;
            RecordLoadedMetadataLocked(reg);
            return true;
        }

        // In-memory custom font registration via IDWriteFactory5::CreateInMemoryFontFileLoader (zero temp files, zero retained managed byte[])
        if (!reg.FontData.IsEmpty)
        {
            var tReg0 = Stopwatch.GetTimestamp();
            var span = reg.FontData.Span;
            var realFamily = TrueTypeFontParser.TryReadFamilyName(span, out var parsed) ? parsed : reg.FamilyAlias;
            var registeredInDWrite = false;

            if (_dwriteFactory5 != 0 && EnsureInMemoryFontLoaderLocked())
            {
                nint fontFile = 0;
                fixed (byte* pData = span)
                {
                    if (InMemoryLoaderCreateFontFileReference(_inMemoryFontLoader, _dwriteFactory, pData, (uint)span.Length, 0, &fontFile) >= 0
                        && fontFile != 0)
                    {
                        _customFontFiles.Add(fontFile);
                        _customCollectionDirty = true;
                        registeredInDWrite = true;
                    }
                }
            }

            if (!registeredInDWrite)
            {
                _ = _fallbackParserEngine.RegisterFont(reg);
            }

            regMs += ElapsedMs(tReg0, Stopwatch.GetTimestamp());
            bytesLoaded += span.Length;
            _familyToDirectWriteName[reg.FamilyAlias] = realFamily;
            RecordLoadedMetadataLocked(reg);
            return true;
        }

        // Disk custom font registration via IDWriteFactory::CreateFontFileReference + IDWriteFontSetBuilder1::AddFontFile
        if (!string.IsNullOrWhiteSpace(reg.FilePath) && File.Exists(reg.FilePath))
        {
            var tRead0 = Stopwatch.GetTimestamp();
            var fullPath = Path.GetFullPath(reg.FilePath);
            var realFamily = TrueTypeFontParser.TryReadFamilyNameFromFile(fullPath, out var parsed) ? parsed : reg.FamilyAlias;
            var fileLen = TryGetFileLengthSafe(fullPath);
            readMs += ElapsedMs(tRead0, Stopwatch.GetTimestamp());

            var tReg0 = Stopwatch.GetTimestamp();
            nint fontFile = 0;
            fixed (char* pPath = fullPath)
            {
                if (FactoryCreateFontFileReference(_dwriteFactory, pPath, null, &fontFile) >= 0 && fontFile != 0)
                {
                    _customFontFiles.Add(fontFile);
                    _customCollectionDirty = true;
                }
                else
                {
                    _ = _fallbackParserEngine.RegisterFont(reg);
                }
            }

            regMs += ElapsedMs(tReg0, Stopwatch.GetTimestamp());
            bytesLoaded += fileLen;
            _familyToDirectWriteName[reg.FamilyAlias] = realFamily;
            RecordLoadedMetadataLocked(reg);
            return true;
        }

        // Metadata-only virtual registration
        RecordLoadedMetadataLocked(reg);
        return true;
    }

    private void RecordLoadedMetadataLocked(FontRegistration reg)
    {
        _registeredKeys.Add(reg.DeduplicationKey);
        _loadedFamilies.Add(reg.FamilyAlias);
        _registeredFontCount++;
        if ((reg.ScriptCoverage & FontScriptCoverage.Cjk) != 0)
        {
            _isCjkLoaded = true;
        }
        if ((reg.ScriptCoverage & FontScriptCoverage.Emoji) != 0)
        {
            _isEmojiLoaded = true;
        }
    }

    private bool EnsureInMemoryFontLoaderLocked()
    {
        if (_inMemoryLoaderRegistered && _inMemoryFontLoader != 0)
        {
            return true;
        }

        if (_dwriteFactory5 == 0)
        {
            return false;
        }

        nint loader = 0;
        if (Factory5CreateInMemoryFontFileLoader(_dwriteFactory5, &loader) < 0 || loader == 0)
        {
            return false;
        }

        if (FactoryRegisterFontFileLoader(_dwriteFactory, loader) < 0)
        {
            ComRelease(ref loader);
            return false;
        }

        _inMemoryFontLoader = loader;
        _inMemoryLoaderRegistered = true;
        return true;
    }

    private static bool TryMapSystemFontAlias(FontRegistration reg, string? windowsFontsDir, out string systemFamily)
    {
        systemFamily = string.Empty;
        if (!reg.FontData.IsEmpty || string.IsNullOrWhiteSpace(reg.FilePath) || string.IsNullOrWhiteSpace(windowsFontsDir))
        {
            return false;
        }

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
        if (fileName.StartsWith("segoeui", StringComparison.OrdinalIgnoreCase)
            && !string.Equals(fileName, "seguiemj.ttf", StringComparison.OrdinalIgnoreCase))
        {
            systemFamily = "Segoe UI";
            return true;
        }
        if (string.Equals(fileName, "arial.ttf", StringComparison.OrdinalIgnoreCase))
        {
            systemFamily = "Arial";
            return true;
        }
        if (string.Equals(fileName, "consola.ttf", StringComparison.OrdinalIgnoreCase))
        {
            systemFamily = "Consolas";
            return true;
        }
        if (string.Equals(fileName, "msyh.ttc", StringComparison.OrdinalIgnoreCase))
        {
            systemFamily = "Microsoft YaHei";
            return true;
        }
        if (string.Equals(fileName, "simhei.ttf", StringComparison.OrdinalIgnoreCase))
        {
            systemFamily = "SimHei";
            return true;
        }
        if (string.Equals(fileName, "seguiemj.ttf", StringComparison.OrdinalIgnoreCase))
        {
            systemFamily = "Segoe UI Emoji";
            return true;
        }

        return false;
    }

    private bool EnsureFontsForTextLocked(
        ReadOnlySpan<char> text,
        bool forceCjk,
        bool forceEmoji,
        string? requestedFamily = null)
    {
        if (_deferred.Count == 0)
        {
            return false;
        }

        var needsCjk = forceCjk || FontFallbackResolver.ContainsCjkOrWideGlyph(text);
        var needsEmoji = forceEmoji || FontFallbackResolver.ContainsEmojiGlyph(text);
        if (!needsCjk && !needsEmoji && string.IsNullOrWhiteSpace(requestedFamily))
        {
            return false;
        }

        var materialized = false;
        for (var i = _deferred.Count - 1; i >= 0; i--)
        {
            var reg = _deferred[i];
            var match = (needsCjk && (reg.ScriptCoverage & FontScriptCoverage.Cjk) != 0)
                || (needsEmoji && (reg.ScriptCoverage & FontScriptCoverage.Emoji) != 0)
                || (!string.IsNullOrWhiteSpace(requestedFamily) && FamilyListContainsAlias(requestedFamily, reg.FamilyAlias));
            if (!match)
            {
                continue;
            }

            _deferred.RemoveAt(i);
            double readMs = 0.0;
            double regMs = 0.0;
            long bytes = 0L;
            if (MaterializeRegistrationLocked(reg, ref readMs, ref regMs, ref bytes))
            {
                _lazyLoadMs += readMs + regMs;
                _lazyBytesLoaded += bytes;
                _lazyFontsLoaded++;
                materialized = true;
            }
        }

        if (materialized)
        {
            ClearTypographyCachesLocked();
        }
        return materialized;
    }

    private void EnsureSpanEffectPoolLocked(int requiredCount)
    {
        if (_spanEffectPool != null && _spanEffectPoolCapacity >= requiredCount)
        {
            return;
        }

        if (_spanEffectPool != null)
        {
            NativeMemory.Free(_spanEffectPool);
        }

        var cap = Math.Max(16, requiredCount * 2);
        _spanEffectPool = (SpanEffectComObject*)NativeMemory.AllocZeroed((nuint)cap, (nuint)sizeof(SpanEffectComObject));
        _spanEffectPoolCapacity = cap;
    }

    private void ReleaseCachedTextFormatsLocked()
    {
        foreach (var kvp in _textFormatCache)
        {
            var fmt = kvp.Value;
            ComRelease(ref fmt);
        }
        _textFormatCache.Clear();
    }

    private void ReleaseCachedShapedParagraphsLocked()
    {
        foreach (var kvp in _shapedParagraphCache)
        {
            kvp.Value.ReleaseNativeFaces();
        }
        _shapedParagraphCache.Clear();
        _fontFaceIdentityCache.Clear();
    }

    private void ClearTypographyCachesLocked()
    {
        ReleaseCachedShapedParagraphsLocked();
        _measureCache.Clear();
        _richMeasureCache.Clear();
        _resolvedFontStackCache.Clear();
        _glyphBearings.Clear();
        if (++_glyphCacheGeneration == 0u)
        {
            _glyphCacheGeneration = 1u;
        }
        ReleaseCachedTextFormatsLocked();
    }

    private static bool FamilyListContainsAlias(string requestedFamily, string alias)
    {
        if (!requestedFamily.Contains(','))
        {
            return string.Equals(requestedFamily.Trim().Trim('"', '\''), alias, StringComparison.OrdinalIgnoreCase);
        }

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

            var trimmed = part.Trim().Trim("\"'").Trim();
            if (trimmed.Equals(alias.AsSpan(), StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }
        return false;
    }

    private void AddCoverageLocked(string family, FontScriptCoverage coverage)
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

    private void QueueDeferredLocked(FontRegistration reg)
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

    private void RemoveDeferredLocked(string key)
    {
        for (var i = _deferred.Count - 1; i >= 0; i--)
        {
            if (string.Equals(_deferred[i].DeduplicationKey, key, StringComparison.OrdinalIgnoreCase))
            {
                _deferred.RemoveAt(i);
            }
        }
    }

    private static long TryGetFileLengthSafe(string path)
    {
        try
        {
            using var handle = File.OpenHandle(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            return RandomAccess.GetLength(handle);
        }
        catch
        {
            return 0L;
        }
    }

    private static double ElapsedMs(long start, long end)
        => (end - start) * 1000.0 / Stopwatch.Frequency;

    // ---- Custom [UnmanagedCallersOnly] COM VTable Implementations (NEVER called directly from managed code) ----

    private static nint* CreateSpanEffectVtbl()
    {
        var vtbl = (nint*)NativeMemory.AllocZeroed(3u, (nuint)sizeof(nint));
        vtbl[0] = (nint)(delegate* unmanaged[Stdcall]<nint, Guid*, nint*, int>)&SpanEffect_QueryInterface;
        vtbl[1] = (nint)(delegate* unmanaged[Stdcall]<nint, uint>)&SpanEffect_AddRef;
        vtbl[2] = (nint)(delegate* unmanaged[Stdcall]<nint, uint>)&SpanEffect_Release;
        return vtbl;
    }

    private static nint* CreateTextRendererVtbl()
    {
        // IUnknown[3] + IDWritePixelSnapping[3] + IDWriteTextRenderer[4] = 10 slots
        var vtbl = (nint*)NativeMemory.AllocZeroed(10u, (nuint)sizeof(nint));
        vtbl[0] = (nint)(delegate* unmanaged[Stdcall]<nint, Guid*, nint*, int>)&Renderer_QueryInterface;
        vtbl[1] = (nint)(delegate* unmanaged[Stdcall]<nint, uint>)&Renderer_AddRef;
        vtbl[2] = (nint)(delegate* unmanaged[Stdcall]<nint, uint>)&Renderer_Release;
        vtbl[3] = (nint)(delegate* unmanaged[Stdcall]<nint, void*, int*, int>)&Renderer_IsPixelSnappingDisabled;
        vtbl[4] = (nint)(delegate* unmanaged[Stdcall]<nint, void*, DWRITE_MATRIX*, int>)&Renderer_GetCurrentTransform;
        vtbl[5] = (nint)(delegate* unmanaged[Stdcall]<nint, void*, float*, int>)&Renderer_GetPixelsPerDip;
        vtbl[6] = (nint)(delegate* unmanaged[Stdcall]<nint, void*, float, float, int, DWRITE_GLYPH_RUN*, DWRITE_GLYPH_RUN_DESCRIPTION*, nint, int>)&Renderer_DrawGlyphRun;
        vtbl[7] = (nint)(delegate* unmanaged[Stdcall]<nint, void*, float, float, DWRITE_UNDERLINE*, nint, int>)&Renderer_DrawUnderline;
        vtbl[8] = (nint)(delegate* unmanaged[Stdcall]<nint, void*, float, float, DWRITE_STRIKETHROUGH*, nint, int>)&Renderer_DrawStrikethrough;
        vtbl[9] = (nint)(delegate* unmanaged[Stdcall]<nint, void*, float, float, nint, int, int, nint, int>)&Renderer_DrawInlineObject;
        return vtbl;
    }

    private static nint CreateTextRendererComInstance()
    {
        var obj = (TextRendererComObject*)NativeMemory.AllocZeroed(1u, (nuint)sizeof(TextRendererComObject));
        obj->Vtbl = s_textRendererVtbl;
        return (nint)obj;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static int SpanEffect_QueryInterface(nint thisPtr, Guid* riid, nint* ppvObject)
    {
        if (ppvObject == null)
        {
            return E_POINTER;
        }
        if (riid != null && *riid == IidIUnknown)
        {
            *ppvObject = thisPtr;
            return S_OK;
        }
        *ppvObject = 0;
        return E_NOINTERFACE;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static uint SpanEffect_AddRef(nint thisPtr)
    {
        _ = thisPtr;
        return 1u;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static uint SpanEffect_Release(nint thisPtr)
    {
        _ = thisPtr;
        return 1u;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static int Renderer_QueryInterface(nint thisPtr, Guid* riid, nint* ppvObject)
    {
        if (ppvObject == null)
        {
            return E_POINTER;
        }
        if (riid != null
            && (*riid == IidIUnknown || *riid == IidIDWritePixelSnapping || *riid == IidIDWriteTextRenderer))
        {
            *ppvObject = thisPtr;
            return S_OK;
        }
        *ppvObject = 0;
        return E_NOINTERFACE;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static uint Renderer_AddRef(nint thisPtr)
    {
        _ = thisPtr;
        return 1u;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static uint Renderer_Release(nint thisPtr)
    {
        _ = thisPtr;
        return 1u;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static int Renderer_IsPixelSnappingDisabled(nint thisPtr, void* clientDrawingContext, int* isDisabled)
    {
        _ = thisPtr;
        _ = clientDrawingContext;
        if (isDisabled != null)
        {
            *isDisabled = 1;
        }
        return S_OK;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static int Renderer_GetCurrentTransform(nint thisPtr, void* clientDrawingContext, DWRITE_MATRIX* transform)
    {
        _ = thisPtr;
        _ = clientDrawingContext;
        if (transform != null)
        {
            *transform = new DWRITE_MATRIX { M11 = 1f, M12 = 0f, M21 = 0f, M22 = 1f, Dx = 0f, Dy = 0f };
        }
        return S_OK;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static int Renderer_GetPixelsPerDip(nint thisPtr, void* clientDrawingContext, float* pixelsPerDip)
    {
        _ = thisPtr;
        if (pixelsPerDip != null)
        {
            var session = TryGetDrawSession(clientDrawingContext);
            *pixelsPerDip = session is not null ? session.ScaleFactor : 1f;
        }
        return S_OK;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static int Renderer_DrawGlyphRun(
        nint thisPtr,
        void* clientDrawingContext,
        float baselineOriginX,
        float baselineOriginY,
        int measuringMode,
        DWRITE_GLYPH_RUN* glyphRun,
        DWRITE_GLYPH_RUN_DESCRIPTION* glyphRunDescription,
        nint clientDrawingEffect)
    {
        _ = thisPtr;
        var session = TryGetDrawSession(clientDrawingContext);
        if (session?.Engine is { } engine && session.RecordedGlyphs is not null)
        {
            engine.DrawGlyphRunCallbackLocked(
                session,
                baselineOriginX,
                baselineOriginY,
                measuringMode,
                glyphRun,
                glyphRunDescription,
                clientDrawingEffect);
        }
        return S_OK;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static int Renderer_DrawUnderline(
        nint thisPtr,
        void* clientDrawingContext,
        float baselineOriginX,
        float baselineOriginY,
        DWRITE_UNDERLINE* underline,
        nint clientDrawingEffect)
    {
        _ = thisPtr;
        var session = TryGetDrawSession(clientDrawingContext);
        if (session?.RecordedDecorations is { } decorations
            && underline != null
            && baselineOriginY <= session.MaxVisibleLocalY
            && underline->Width > 0f)
        {
            var hasSpanEffect = clientDrawingEffect != 0;
            var color = hasSpanEffect
                ? ((SpanEffectComObject*)clientDrawingEffect)->DecorationColorRgba
                : session.DefaultDecorationColorRgba;
            var usesDefaultDeco = !hasSpanEffect && session.RecordingPlainTemplate;
            if (usesDefaultDeco || (color >> 24) != 0u)
            {
                var s = session.ScaleFactor;
                decorations.Add(new ShapedDecoration(
                    baselineOriginX * s,
                    (baselineOriginY + underline->Offset) * s,
                    underline->Width * s,
                    MathF.Max(1f, underline->Thickness * s),
                    usesDefaultDeco ? 0u : color,
                    UsesDefaultDecorationColor: usesDefaultDeco));
            }
        }
        return S_OK;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static int Renderer_DrawStrikethrough(
        nint thisPtr,
        void* clientDrawingContext,
        float baselineOriginX,
        float baselineOriginY,
        DWRITE_STRIKETHROUGH* strikethrough,
        nint clientDrawingEffect)
    {
        _ = thisPtr;
        var session = TryGetDrawSession(clientDrawingContext);
        if (session?.RecordedDecorations is { } decorations
            && strikethrough != null
            && baselineOriginY <= session.MaxVisibleLocalY
            && strikethrough->Width > 0f)
        {
            var hasSpanEffect = clientDrawingEffect != 0;
            var color = hasSpanEffect
                ? ((SpanEffectComObject*)clientDrawingEffect)->DecorationColorRgba
                : session.DefaultDecorationColorRgba;
            var usesDefaultDeco = !hasSpanEffect && session.RecordingPlainTemplate;
            if (usesDefaultDeco || (color >> 24) != 0u)
            {
                var s = session.ScaleFactor;
                decorations.Add(new ShapedDecoration(
                    baselineOriginX * s,
                    (baselineOriginY + strikethrough->Offset) * s,
                    strikethrough->Width * s,
                    MathF.Max(1f, strikethrough->Thickness * s),
                    usesDefaultDeco ? 0u : color,
                    UsesDefaultDecorationColor: usesDefaultDeco));
            }
        }
        return S_OK;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static int Renderer_DrawInlineObject(
        nint thisPtr,
        void* clientDrawingContext,
        float originX,
        float originY,
        nint inlineObject,
        int isSideways,
        int isRightToLeft,
        nint clientDrawingEffect)
    {
        if (inlineObject != 0)
        {
            // Forward ellipsis trimming sign inline objects so DirectWrite emits DrawGlyphRun for '…'
            _ = InlineObjectDraw(
                inlineObject,
                clientDrawingContext,
                thisPtr,
                originX,
                originY,
                isSideways,
                isRightToLeft,
                clientDrawingEffect);
        }
        return S_OK;
    }

    private static ActiveDrawSession? TryGetDrawSession(void* clientDrawingContext)
    {
        if (clientDrawingContext == null)
        {
            return null;
        }
        var handle = GCHandle.FromIntPtr((nint)clientDrawingContext);
        return handle.Target as ActiveDrawSession;
    }

    // ---- Manual zero-reflection DirectWrite COM VTable Wrappers (verified via MSVC /d1reportSingleClassLayoutIDWrite) ----

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static int ComQueryInterface(nint obj, Guid* riid, nint* ppvObject)
        => ((delegate* unmanaged[Stdcall]<nint, Guid*, nint*, int>)(*(nint**)obj)[0])(obj, riid, ppvObject);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void ComAddRef(nint obj)
    {
        if (obj != 0)
        {
            _ = ((delegate* unmanaged[Stdcall]<nint, uint>)(*(nint**)obj)[1])(obj);
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void ComRelease(ref nint obj)
    {
        if (obj == 0)
        {
            return;
        }

        var ptr = obj;
        obj = 0;
        _ = ((delegate* unmanaged[Stdcall]<nint, uint>)(*(nint**)ptr)[2])(ptr);
    }

    // IDWriteFontFile: GetReferenceKey (3), GetLoader (4)
    private static int FontFileGetReferenceKey(nint fontFile, void** fontFileReferenceKey, uint* fontFileReferenceKeySize)
        => ((delegate* unmanaged[Stdcall]<nint, void**, uint*, int>)(*(nint**)fontFile)[3])(
            fontFile, fontFileReferenceKey, fontFileReferenceKeySize);

    private static int FontFileGetLoader(nint fontFile, nint* fontFileLoader)
        => ((delegate* unmanaged[Stdcall]<nint, nint*, int>)(*(nint**)fontFile)[4])(
            fontFile, fontFileLoader);

    // IDWriteFontFace: GetType (3), GetFiles (4), GetIndex (5), GetSimulations (6)
    private static int FontFaceGetType(nint fontFace)
        => ((delegate* unmanaged[Stdcall]<nint, int>)(*(nint**)fontFace)[3])(fontFace);

    private static int FontFaceGetFiles(nint fontFace, uint* numberOfFiles, nint* fontFiles)
        => ((delegate* unmanaged[Stdcall]<nint, uint*, nint*, int>)(*(nint**)fontFace)[4])(
            fontFace, numberOfFiles, fontFiles);

    private static uint FontFaceGetIndex(nint fontFace)
        => ((delegate* unmanaged[Stdcall]<nint, uint>)(*(nint**)fontFace)[5])(fontFace);

    private static int FontFaceGetSimulations(nint fontFace)
        => ((delegate* unmanaged[Stdcall]<nint, int>)(*(nint**)fontFace)[6])(fontFace);

    // IDWriteFontCollection::FindFamilyName (slot 5)
    private static int FontCollectionFindFamilyName(nint collection, char* familyName, uint* index, int* exists)
        => ((delegate* unmanaged[Stdcall]<nint, char*, uint*, int*, int>)(*(nint**)collection)[5])(
            collection, familyName, index, exists);

    // IDWriteFactory: GetSystemFontCollection (3), CreateFontFileReference (7), RegisterFontFileLoader (13),
    //                 UnregisterFontFileLoader (14), CreateTextFormat (15), CreateTextLayout (18),
    //                 CreateEllipsisTrimmingSign (20), CreateGlyphRunAnalysis (23)
    private static int FactoryGetSystemFontCollection(nint factory, nint* collection, int checkForUpdates)
        => ((delegate* unmanaged[Stdcall]<nint, nint*, int, int>)(*(nint**)factory)[3])(factory, collection, checkForUpdates);

    private static int FactoryCreateFontFileReference(nint factory, char* filePath, void* lastWriteTime, nint* fontFile)
        => ((delegate* unmanaged[Stdcall]<nint, char*, void*, nint*, int>)(*(nint**)factory)[7])(factory, filePath, lastWriteTime, fontFile);

    private static int FactoryRegisterFontFileLoader(nint factory, nint loader)
        => ((delegate* unmanaged[Stdcall]<nint, nint, int>)(*(nint**)factory)[13])(factory, loader);

    private static int FactoryUnregisterFontFileLoader(nint factory, nint loader)
        => ((delegate* unmanaged[Stdcall]<nint, nint, int>)(*(nint**)factory)[14])(factory, loader);

    private static int FactoryCreateTextFormat(
        nint factory,
        char* fontFamilyName,
        nint fontCollection,
        int fontWeight,
        int fontStyle,
        int fontStretch,
        float fontSize,
        char* localeName,
        nint* textFormat)
        => ((delegate* unmanaged[Stdcall]<nint, char*, nint, int, int, int, float, char*, nint*, int>)(*(nint**)factory)[15])(
            factory, fontFamilyName, fontCollection, fontWeight, fontStyle, fontStretch, fontSize, localeName, textFormat);

    private static int FactoryCreateTextLayout(
        nint factory,
        char* str,
        uint stringLength,
        nint textFormat,
        float maxWidth,
        float maxHeight,
        nint* textLayout)
        => ((delegate* unmanaged[Stdcall]<nint, char*, uint, nint, float, float, nint*, int>)(*(nint**)factory)[18])(
            factory, str, stringLength, textFormat, maxWidth, maxHeight, textLayout);

    private static int FactoryCreateEllipsisTrimmingSign(nint factory, nint textFormat, nint* trimmingSign)
        => ((delegate* unmanaged[Stdcall]<nint, nint, nint*, int>)(*(nint**)factory)[20])(factory, textFormat, trimmingSign);

    private static int FactoryCreateGlyphRunAnalysis(
        nint factory,
        DWRITE_GLYPH_RUN* glyphRun,
        float pixelsPerDip,
        DWRITE_MATRIX* transform,
        int renderingMode,
        int measuringMode,
        float baselineOriginX,
        float baselineOriginY,
        nint* analysis)
        => ((delegate* unmanaged[Stdcall]<nint, DWRITE_GLYPH_RUN*, float, DWRITE_MATRIX*, int, int, float, float, nint*, int>)(*(nint**)factory)[23])(
            factory, glyphRun, pixelsPerDip, transform, renderingMode, measuringMode, baselineOriginX, baselineOriginY, analysis);

    // IDWriteFactory2::TranslateColorGlyphRun (slot 28)
    private static int Factory2TranslateColorGlyphRun(
        nint factory2,
        float baselineOriginX,
        float baselineOriginY,
        DWRITE_GLYPH_RUN* glyphRun,
        DWRITE_GLYPH_RUN_DESCRIPTION* glyphRunDesc,
        int measuringMode,
        DWRITE_MATRIX* worldToDeviceTransform,
        uint colorPaletteIndex,
        nint* colorLayers)
        => ((delegate* unmanaged[Stdcall]<nint, float, float, DWRITE_GLYPH_RUN*, DWRITE_GLYPH_RUN_DESCRIPTION*, int, DWRITE_MATRIX*, uint, nint*, int>)(*(nint**)factory2)[28])(
            factory2, baselineOriginX, baselineOriginY, glyphRun, glyphRunDesc, measuringMode, worldToDeviceTransform, colorPaletteIndex, colorLayers);

    // IDWriteColorGlyphRunEnumerator: MoveNext (3), GetCurrentRun (4)
    private static int ColorEnumMoveNext(nint colorEnum, int* hasRun)
        => ((delegate* unmanaged[Stdcall]<nint, int*, int>)(*(nint**)colorEnum)[3])(colorEnum, hasRun);

    private static int ColorEnumGetCurrentRun(nint colorEnum, DWRITE_COLOR_GLYPH_RUN** colorRun)
        => ((delegate* unmanaged[Stdcall]<nint, DWRITE_COLOR_GLYPH_RUN**, int>)(*(nint**)colorEnum)[4])(colorEnum, colorRun);

    // IDWriteFactory3 / IDWriteFactory5: GetSystemFontSet (35), CreateFontCollectionFromFontSet (37),
    //                                    CreateFontSetBuilder1 (43), CreateInMemoryFontFileLoader (44)
    private static int Factory3GetSystemFontSet(nint factory5, nint* fontSet)
        => ((delegate* unmanaged[Stdcall]<nint, nint*, int>)(*(nint**)factory5)[35])(factory5, fontSet);

    private static int Factory3CreateFontCollectionFromFontSet(nint factory5, nint fontSet, nint* fontCollection1)
        => ((delegate* unmanaged[Stdcall]<nint, nint, nint*, int>)(*(nint**)factory5)[37])(factory5, fontSet, fontCollection1);

    private static int Factory5CreateFontSetBuilder1(nint factory5, nint* fontSetBuilder1)
        => ((delegate* unmanaged[Stdcall]<nint, nint*, int>)(*(nint**)factory5)[43])(factory5, fontSetBuilder1);

    private static int Factory5CreateInMemoryFontFileLoader(nint factory5, nint* loader)
        => ((delegate* unmanaged[Stdcall]<nint, nint*, int>)(*(nint**)factory5)[44])(factory5, loader);

    // IDWriteInMemoryFontFileLoader::CreateInMemoryFontFileReference (slot 4)
    private static int InMemoryLoaderCreateFontFileReference(nint loader, nint factory, void* fontData, uint fontDataSize, nint ownerObject, nint* fontFile)
        => ((delegate* unmanaged[Stdcall]<nint, nint, void*, uint, nint, nint*, int>)(*(nint**)loader)[4])(
            loader, factory, fontData, fontDataSize, ownerObject, fontFile);

    // IDWriteFontSetBuilder1: AddFontSet (5), CreateFontSet (6), AddFontFile (7)
    private static int FontSetBuilderAddFontSet(nint builder1, nint fontSet)
        => ((delegate* unmanaged[Stdcall]<nint, nint, int>)(*(nint**)builder1)[5])(builder1, fontSet);

    private static int FontSetBuilderCreateFontSet(nint builder1, nint* fontSet)
        => ((delegate* unmanaged[Stdcall]<nint, nint*, int>)(*(nint**)builder1)[6])(builder1, fontSet);

    private static int FontSetBuilder1AddFontFile(nint builder1, nint fontFile)
        => ((delegate* unmanaged[Stdcall]<nint, nint, int>)(*(nint**)builder1)[7])(builder1, fontFile);

    // IDWriteTextFormat / IDWriteTextLayout:
    // SetTextAlignment (3), SetWordWrapping (5), SetTrimming (9), SetLineSpacing (10),
    // SetMaxWidth (28), SetMaxHeight (29), SetFontCollection (30), SetFontFamilyName (31),
    // SetFontWeight (32), SetFontStyle (33), SetFontSize (35), SetUnderline (36), SetStrikethrough (37),
    // SetDrawingEffect (38), Draw (58), GetLineMetrics (59), GetMetrics (60), DetermineMinWidth (63),
    // HitTestPoint (64), HitTestTextPosition (65), HitTestTextRange (66)
    private static int TextLayoutSetTextAlignment(nint layout, int alignment)
        => ((delegate* unmanaged[Stdcall]<nint, int, int>)(*(nint**)layout)[3])(layout, alignment);

    private static int TextLayoutSetWordWrapping(nint layout, int wrapping)
        => ((delegate* unmanaged[Stdcall]<nint, int, int>)(*(nint**)layout)[5])(layout, wrapping);

    private static int TextLayoutSetTrimming(nint layout, DWRITE_TRIMMING* trimming, nint trimmingSign)
        => ((delegate* unmanaged[Stdcall]<nint, DWRITE_TRIMMING*, nint, int>)(*(nint**)layout)[9])(layout, trimming, trimmingSign);

    private static int TextLayoutSetLineSpacing(nint layout, int method, float lineSpacing, float baseline)
        => ((delegate* unmanaged[Stdcall]<nint, int, float, float, int>)(*(nint**)layout)[10])(layout, method, lineSpacing, baseline);

    private static int TextLayoutSetMaxWidth(nint layout, float maxWidth)
        => ((delegate* unmanaged[Stdcall]<nint, float, int>)(*(nint**)layout)[28])(layout, maxWidth);

    private static int TextLayoutSetMaxHeight(nint layout, float maxHeight)
        => ((delegate* unmanaged[Stdcall]<nint, float, int>)(*(nint**)layout)[29])(layout, maxHeight);

    private static int TextLayoutSetFontCollection(nint layout, nint collection, DWRITE_TEXT_RANGE range)
        => ((delegate* unmanaged[Stdcall]<nint, nint, DWRITE_TEXT_RANGE, int>)(*(nint**)layout)[30])(layout, collection, range);

    private static int TextLayoutSetFontFamilyName(nint layout, char* familyName, DWRITE_TEXT_RANGE range)
        => ((delegate* unmanaged[Stdcall]<nint, char*, DWRITE_TEXT_RANGE, int>)(*(nint**)layout)[31])(layout, familyName, range);

    private static int TextLayoutSetFontWeight(nint layout, int weight, DWRITE_TEXT_RANGE range)
        => ((delegate* unmanaged[Stdcall]<nint, int, DWRITE_TEXT_RANGE, int>)(*(nint**)layout)[32])(layout, weight, range);

    private static int TextLayoutSetFontStyle(nint layout, int style, DWRITE_TEXT_RANGE range)
        => ((delegate* unmanaged[Stdcall]<nint, int, DWRITE_TEXT_RANGE, int>)(*(nint**)layout)[33])(layout, style, range);

    private static int TextLayoutSetFontSize(nint layout, float size, DWRITE_TEXT_RANGE range)
        => ((delegate* unmanaged[Stdcall]<nint, float, DWRITE_TEXT_RANGE, int>)(*(nint**)layout)[35])(layout, size, range);

    private static int TextLayoutSetUnderline(nint layout, int hasUnderline, DWRITE_TEXT_RANGE range)
        => ((delegate* unmanaged[Stdcall]<nint, int, DWRITE_TEXT_RANGE, int>)(*(nint**)layout)[36])(layout, hasUnderline, range);

    private static int TextLayoutSetStrikethrough(nint layout, int hasStrikethrough, DWRITE_TEXT_RANGE range)
        => ((delegate* unmanaged[Stdcall]<nint, int, DWRITE_TEXT_RANGE, int>)(*(nint**)layout)[37])(layout, hasStrikethrough, range);

    private static int TextLayoutSetDrawingEffect(nint layout, nint effect, DWRITE_TEXT_RANGE range)
        => ((delegate* unmanaged[Stdcall]<nint, nint, DWRITE_TEXT_RANGE, int>)(*(nint**)layout)[38])(layout, effect, range);

    private static int TextLayoutDraw(nint layout, void* clientDrawingContext, nint renderer, float originX, float originY)
        => ((delegate* unmanaged[Stdcall]<nint, void*, nint, float, float, int>)(*(nint**)layout)[58])(
            layout, clientDrawingContext, renderer, originX, originY);

    private static int TextLayoutGetLineMetrics(nint layout, DWRITE_LINE_METRICS* lineMetrics, uint maxLineCount, uint* actualLineCount)
        => ((delegate* unmanaged[Stdcall]<nint, DWRITE_LINE_METRICS*, uint, uint*, int>)(*(nint**)layout)[59])(
            layout, lineMetrics, maxLineCount, actualLineCount);

    private static int TextLayoutGetMetrics(nint layout, DWRITE_TEXT_METRICS* textMetrics)
        => ((delegate* unmanaged[Stdcall]<nint, DWRITE_TEXT_METRICS*, int>)(*(nint**)layout)[60])(layout, textMetrics);

    private static int TextLayoutDetermineMinWidth(nint layout, float* minWidth)
        => ((delegate* unmanaged[Stdcall]<nint, float*, int>)(*(nint**)layout)[63])(layout, minWidth);

    private static int TextLayoutHitTestPoint(nint layout, float pointX, float pointY, int* isTrailingHit, int* isInside, DWRITE_HIT_TEST_METRICS* hitTestMetrics)
        => ((delegate* unmanaged[Stdcall]<nint, float, float, int*, int*, DWRITE_HIT_TEST_METRICS*, int>)(*(nint**)layout)[64])(
            layout, pointX, pointY, isTrailingHit, isInside, hitTestMetrics);

    private static int TextLayoutHitTestTextPosition(nint layout, uint textPosition, int isTrailingHit, float* pointX, float* pointY, DWRITE_HIT_TEST_METRICS* hitTestMetrics)
        => ((delegate* unmanaged[Stdcall]<nint, uint, int, float*, float*, DWRITE_HIT_TEST_METRICS*, int>)(*(nint**)layout)[65])(
            layout, textPosition, isTrailingHit, pointX, pointY, hitTestMetrics);

    private static int TextLayoutHitTestTextRange(
        nint layout,
        uint textPosition,
        uint textLength,
        float originX,
        float originY,
        DWRITE_HIT_TEST_METRICS* hitTestMetrics,
        uint maxHitTestMetricsCount,
        uint* actualHitTestMetricsCount)
        => ((delegate* unmanaged[Stdcall]<nint, uint, uint, float, float, DWRITE_HIT_TEST_METRICS*, uint, uint*, int>)(*(nint**)layout)[66])(
            layout, textPosition, textLength, originX, originY, hitTestMetrics, maxHitTestMetricsCount, actualHitTestMetricsCount);

    // IDWriteTextLayout1::SetCharacterSpacing (slot 69)
    private static int TextLayout1SetCharacterSpacing(nint layout1, float leadingSpacing, float trailingSpacing, float minAdvanceWidth, DWRITE_TEXT_RANGE range)
        => ((delegate* unmanaged[Stdcall]<nint, float, float, float, DWRITE_TEXT_RANGE, int>)(*(nint**)layout1)[69])(
            layout1, leadingSpacing, trailingSpacing, minAdvanceWidth, range);

    // IDWriteInlineObject::Draw (slot 3)
    private static int InlineObjectDraw(
        nint inlineObject,
        void* clientDrawingContext,
        nint renderer,
        float originX,
        float originY,
        int isSideways,
        int isRightToLeft,
        nint clientDrawingEffect)
        => ((delegate* unmanaged[Stdcall]<nint, void*, nint, float, float, int, int, nint, int>)(*(nint**)inlineObject)[3])(
            inlineObject, clientDrawingContext, renderer, originX, originY, isSideways, isRightToLeft, clientDrawingEffect);

    // IDWriteGlyphRunAnalysis: GetAlphaTextureBounds (3), CreateAlphaTexture (4)
    private static int GlyphAnalysisGetAlphaTextureBounds(nint analysis, int textureType, WIN32_RECT* bounds)
        => ((delegate* unmanaged[Stdcall]<nint, int, WIN32_RECT*, int>)(*(nint**)analysis)[3])(analysis, textureType, bounds);

    private static int GlyphAnalysisCreateAlphaTexture(nint analysis, int textureType, WIN32_RECT* bounds, byte* alphaValues, uint bufferSize)
        => ((delegate* unmanaged[Stdcall]<nint, int, WIN32_RECT*, byte*, uint, int>)(*(nint**)analysis)[4])(
            analysis, textureType, bounds, alphaValues, bufferSize);

    // ---- Native DirectWrite ABI Structs (sizes verified via MSVC static_assert) ----

    [StructLayout(LayoutKind.Sequential)]
    private struct WIN32_RECT
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct DWRITE_TEXT_RANGE
    {
        public uint StartPosition;
        public uint Length;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct DWRITE_TRIMMING
    {
        public int Granularity;
        public uint Delimiter;
        public uint DelimiterCount;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct DWRITE_TEXT_METRICS
    {
        public float Left;
        public float Top;
        public float Width;
        public float WidthIncludingTrailingWhitespace;
        public float Height;
        public float LayoutWidth;
        public float LayoutHeight;
        public uint MaxBidiReorderingDepth;
        public uint LineCount;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct DWRITE_LINE_METRICS
    {
        public uint Length;
        public uint TrailingWhitespaceLength;
        public uint NewlineLength;
        public float Height;
        public float Baseline;
        public int IsTrimmed;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct DWRITE_HIT_TEST_METRICS
    {
        public uint TextPosition;
        public uint Length;
        public float Left;
        public float Top;
        public float Width;
        public float Height;
        public uint BidiLevel;
        public int IsText;
        public int IsTrimmed;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct DWRITE_GLYPH_OFFSET
    {
        public float AdvanceOffset;
        public float AscenderOffset;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct DWRITE_GLYPH_RUN
    {
        public nint FontFace;
        public float FontEmSize;
        public uint GlyphCount;
        public ushort* GlyphIndices;
        public float* GlyphAdvances;
        public DWRITE_GLYPH_OFFSET* GlyphOffsets;
        public int IsSideways;
        public uint BidiLevel;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct DWRITE_GLYPH_RUN_DESCRIPTION
    {
        public char* LocaleName;
        public char* String;
        public uint StringLength;
        public ushort* ClusterMap;
        public uint TextPosition;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct DWRITE_COLOR_F
    {
        public float R;
        public float G;
        public float B;
        public float A;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct DWRITE_COLOR_GLYPH_RUN
    {
        public DWRITE_GLYPH_RUN GlyphRun;
        public DWRITE_GLYPH_RUN_DESCRIPTION* GlyphRunDescription;
        public float BaselineOriginX;
        public float BaselineOriginY;
        public DWRITE_COLOR_F RunColor;
        public ushort PaletteIndex;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct DWRITE_UNDERLINE
    {
        public float Width;
        public float Thickness;
        public float Offset;
        public float RunHeight;
        public int ReadingDirection;
        public int FlowDirection;
        public char* LocaleName;
        public int MeasuringMode;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct DWRITE_STRIKETHROUGH
    {
        public float Width;
        public float Thickness;
        public float Offset;
        public int ReadingDirection;
        public int FlowDirection;
        public char* LocaleName;
        public int MeasuringMode;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct DWRITE_MATRIX
    {
        public float M11;
        public float M12;
        public float M21;
        public float M22;
        public float Dx;
        public float Dy;
    }

    [LibraryImport("dwrite.dll", EntryPoint = "DWriteCreateFactory")]
    private static partial int DWriteCreateFactory(int factoryType, Guid* iid, nint* factory);
}
