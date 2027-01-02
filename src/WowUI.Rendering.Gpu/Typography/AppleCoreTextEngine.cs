using System.Buffers;
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using WowUI.Layout;
using WowUI.Rendering.Abstractions;
using WowUI.Style;

namespace WowUI.Rendering.Gpu;

/// <summary>
/// Zero-dependency Native AOT Apple CoreText (<c>CoreText.framework</c> + <c>CoreGraphics.framework</c> +
/// <c>CoreFoundation.framework</c>) typography, shaping, <c>PingFang SC</c> CJK &amp; <c>Apple Color Emoji</c>
/// cascade fallback, and <c>R8</c> / premultiplied <c>RGBA8</c> glyph rasterizer for macOS and iOS.
/// </summary>
internal sealed unsafe partial class AppleCoreTextEngine : IGpuTextEngine, ITextMeasurer
{
    private const string CoreFoundationLib = "/System/Library/Frameworks/CoreFoundation.framework/CoreFoundation";
    private const string CoreGraphicsLib = "/System/Library/Frameworks/CoreGraphics.framework/CoreGraphics";
    private const string CoreTextLib = "/System/Library/Frameworks/CoreText.framework/CoreText";

    // CoreText UI font & trait constants (CTFont.h / CTFontTraits.h)
    private const uint kCTFontUIFontUserFixedPitch = 1u;
    private const uint kCTFontUIFontSystem = 2u;
    private const uint kCTFontUIFontEmphasizedSystem = 3u;

    private const uint kCTFontOrientationDefault = 0u;

    private const uint kCTFontTraitItalic = 1u << 0;
    private const uint kCTFontTraitBold = 1u << 1;
    private const uint kCTFontTraitColorGlyphs = 1u << 13;

    // CoreGraphics CGBitmapInfo / CGImageAlphaInfo constants (CGImage.h)
    private const uint kCGImageAlphaNone = 0u;
    private const uint kCGImageAlphaPremultipliedLast = 1u;
    private const uint kCGImageAlphaOnly = 7u;

    private const int MaxMeasureCacheEntries = 2048;
    private const int MaxFontInstanceCacheEntries = 256;
    private const int MaxCascadeCacheEntries = 4096;
    private const int MaxGlyphBearingCacheEntries = 16384;
    private const int MaxGlyphBitmapDimension = 256;

    [StructLayout(LayoutKind.Sequential)]
    internal readonly struct CFRange(nint location, nint length)
    {
        public readonly nint Location = location;
        public readonly nint Length = length;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct CGPoint(double x, double y)
    {
        public double X = x;
        public double Y = y;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct CGSize(double width, double height)
    {
        public double Width = width;
        public double Height = height;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct CGRect(CGPoint origin, CGSize size)
    {
        public CGPoint Origin = origin;
        public CGSize Size = size;
    }

    private readonly record struct CustomDescriptorEntry(nint Descriptor, int Weight, TextFontStyle Style);

    private readonly record struct FontCacheKey(string Family, int SizeQuarterPx, int Weight, TextFontStyle Style);

    private readonly record struct CtFontInstance(
        nint FontRef,
        uint FontId,
        float Ascent,
        float Descent,
        float Leading,
        bool IsColorFont);

    private readonly record struct CascadeCacheKey(uint BaseFontId, int CodePoint);

    private readonly record struct CascadeResolvedGlyph(uint FontId, nint FontRef, ushort GlyphId, float Advance, bool IsColorFont);

    private readonly record struct PhysicalFontKey(uint LogicalFontId, int SizePhysQuarterPx);

    private readonly record struct CachedGlyphBearing(short LeftPx, short TopPx, bool IsEmpty);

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

    internal readonly record struct StyledGlyphCluster(
        int CodePoint,
        int Utf16Start,
        int Utf16Length,
        float FontSizeLogical,
        int FontWeight,
        TextFontStyle FontStyle,
        string Family,
        uint ColorRgba,
        uint BackgroundRgba,
        TextDecorations Decorations,
        uint DecorationColorRgba,
        float AdvanceLogical,
        float LineHeightLogical,
        float AscentLogical,
        uint LogicalFontId,
        nint LogicalFontRef,
        ushort GlyphId,
        bool IsColorGlyph,
        nint ShapedLine = 0);

    internal readonly record struct LaidOutLine(
        int StartCluster,
        int Count,
        float WidthLogical,
        float HeightLogical,
        float BaselineLogical);

    private readonly Lock _lock = new();
    private readonly HashSet<string> _registeredKeys = [with(StringComparer.OrdinalIgnoreCase)];
    private readonly HashSet<string> _loadedFamilies = [with(StringComparer.OrdinalIgnoreCase)];
    private readonly Dictionary<string, FontScriptCoverage> _familyCoverage = [with(StringComparer.OrdinalIgnoreCase)];
    private readonly Dictionary<string, string> _aliasToCoreTextName = [with(StringComparer.OrdinalIgnoreCase)];
    private readonly Dictionary<string, List<CustomDescriptorEntry>> _customDescriptorsByFamily = [with(StringComparer.OrdinalIgnoreCase)];
    private readonly List<nint> _ownedCustomDescriptors = [];
    private readonly List<FontRegistration> _deferred = [];

    private readonly Dictionary<FontCacheKey, CtFontInstance> _fontCache = [];
    private readonly Dictionary<CascadeCacheKey, CascadeResolvedGlyph> _cascadeCache = [];
    private readonly Dictionary<PhysicalFontKey, CtFontInstance> _physicalFontCache = [];
    private readonly List<nint> _ownedCachedFonts = [];

    private readonly Dictionary<MeasureCacheKey, TextMetrics> _measureCache = [];
    private readonly Dictionary<RichMeasureCacheKey, RichTextMetrics> _richMeasureCache = [];
    private readonly Dictionary<ulong, CachedGlyphBearing> _glyphBearings = [];
    private readonly List<StyledGlyphCluster> _clusterScratch = [with(128)];
    private readonly List<StyledGlyphCluster> _ellipsisClusterScratch = [with(16)];
    private readonly List<LaidOutLine> _lineScratch = [with(16)];
    private readonly List<string> _fallbackChainScratch = [with(8)];
    private byte[] _wrapFlagsScratch = new byte[128];

    private byte[] _alphaScratch = new byte[4096];
    private byte[] _rgbaScratch = new byte[16384];

    private nint _grayColorSpace;
    private nint _rgbColorSpace;
    private uint _nextFontId;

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

    private AppleCoreTextEngine(FontRegistryOptions options, nint grayColorSpace, nint rgbColorSpace)
    {
        FontOptions = options;
        _grayColorSpace = grayColorSpace;
        _rgbColorSpace = rgbColorSpace;
        InitializeCatalogLocked();
    }

    public FontRegistryOptions FontOptions { get; }

    bool ITextMeasurer.IsNativeBacked => IsApplePlatform() && !_disposed;

    TextMetrics ITextMeasurer.Measure(in TextMeasureRequest request) => MeasureText(in request);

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

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static bool IsApplePlatform() => OperatingSystem.IsMacOS() || OperatingSystem.IsIOS();

    public static bool TryCreate(
        FontRegistryOptions? options,
        [NotNullWhen(true)] out AppleCoreTextEngine? engine)
    {
        engine = null;
        if (!IsApplePlatform())
        {
            return false;
        }

        nint graySpace = 0;
        nint rgbSpace = 0;
        nint probeFont = 0;
        try
        {
            graySpace = CGColorSpaceCreateDeviceGray();
            rgbSpace = CGColorSpaceCreateDeviceRGB();
            probeFont = CTFontCreateUIFontForLanguage(kCTFontUIFontSystem, 14.0, 0);
            if (rgbSpace == 0 || probeFont == 0)
            {
                ReleaseCf(ref probeFont);
                ReleaseColorSpace(ref rgbSpace);
                ReleaseColorSpace(ref graySpace);
                return false;
            }

            ReleaseCf(ref probeFont);
            engine = new AppleCoreTextEngine(options ?? FontRegistryOptions.Default, graySpace, rgbSpace);
            return true;
        }
        catch
        {
            ReleaseCf(ref probeFont);
            ReleaseColorSpace(ref rgbSpace);
            ReleaseColorSpace(ref graySpace);
            return false;
        }
    }

    public IReadOnlyList<string> GetRegisteredFamilies()
    {
        lock (_lock)
        {
            return [.. _loadedFamilies];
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

        if (!IsApplePlatform())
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
                ClearTypographyCachesLocked(releaseCachedCtFonts: true);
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
        if (!IsApplePlatform())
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
            if (_disposed)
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
        if (!IsApplePlatform())
        {
            return TextBaselineAligner.EstimateRichText(plainText, defaultFontSize, maxWidth, style);
        }

        var baseSize = defaultFontSize > 0f ? defaultFontSize : 14f;
        var hasSpans = style?.Spans is { Count: > 0 };
        var effectiveText = hasSpans ? TextParagraphStyle.ConcatenateSpans(style!.Spans!) : (plainText ?? string.Empty);
        var hasMaxWidth = float.IsFinite(maxWidth) && maxWidth > 0f;

        lock (_lock)
        {
            if (_disposed)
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

            var measured = MeasureRichTextCoreLocked(plainText ?? string.Empty, baseSize, maxWidth, hasMaxWidth, style);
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
        => IsApplePlatform() && !_disposed
            ? EstimatedTextCaretMeasurer.MeasureCaret(text, utf16CaretIndex, fontSize, maxWidth, style, this)
            : EstimatedTextCaretMeasurer.MeasureCaret(text, utf16CaretIndex, fontSize, maxWidth, style);

    public int MeasureSelectionRects(
        string text,
        int utf16Start,
        int utf16End,
        float fontSize,
        float maxWidth,
        TextParagraphStyle? style,
        Span<LayoutRect> destination)
        => IsApplePlatform() && !_disposed
            ? EstimatedTextCaretMeasurer.MeasureSelectionRects(text, utf16Start, utf16End, fontSize, maxWidth, style, destination, this)
            : EstimatedTextCaretMeasurer.MeasureSelectionRects(text, utf16Start, utf16End, fontSize, maxWidth, style, destination);

    public int HitTestCaretIndex(string text, float x, float y, float fontSize, float maxWidth, TextParagraphStyle? style)
        => IsApplePlatform() && !_disposed
            ? EstimatedTextCaretMeasurer.HitTestCaretIndex(text, x, y, fontSize, maxWidth, style, this)
            : EstimatedTextCaretMeasurer.HitTestCaretIndex(text, x, y, fontSize, maxWidth, style);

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

        if (!IsApplePlatform())
        {
            return;
        }

        var hasSpans = style?.Spans is { Count: > 0 };
        if (!hasSpans && string.IsNullOrEmpty(text))
        {
            return;
        }

        var scale = MathF.Max(0.25f, scaleFactor);
        var baseSize = defaultFontSizeLogical > 0f ? defaultFontSizeLogical : 14f;

        lock (_lock)
        {
            if (_disposed)
            {
                return;
            }

            var clusters = _clusterScratch;
            clusters.Clear();
            BuildStyledClustersLocked(text ?? string.Empty, baseSize, defaultColorRgba, style, clusters);
            if (clusters.Count == 0)
            {
                return;
            }

            var maxWidthLogical = drawBoxPhys.Width > 0f && float.IsFinite(drawBoxPhys.Width)
                ? (drawBoxPhys.Width / scale) + 1e-3f
                : float.PositiveInfinity;
            var lines = _lineScratch;
            BuildWrappedClusterLines(clusters, baseSize, maxWidthLogical, style, lines);
            if (lines.Count == 0)
            {
                return;
            }

            var maxLines = style?.MaxLines ?? 0u;
            var exceededMaxLines = maxLines > 0u && lines.Count > (int)maxLines;
            var visibleLines = exceededMaxLines ? (int)maxLines : lines.Count;

            if (exceededMaxLines && !string.IsNullOrEmpty(style?.Ellipsis) && visibleLines > 0)
            {
                ApplyLastLineEllipsisLocked(clusters, lines, visibleLines - 1, baseSize, defaultColorRgba, maxWidthLogical, style!);
            }

            var totalParaHeightLogical = 0f;
            for (var i = 0; i < visibleLines; i++)
            {
                totalParaHeightLogical += lines[i].HeightLogical;
            }

            var firstBaselineLogical = lines[0].BaselineLogical;
            var firstIdeoLogical = MathF.Min(lines[0].HeightLogical, firstBaselineLogical + (baseSize * 0.12f));
            var targetOffsetPhys = style is not null && float.IsFinite(style.TargetBaselineOffset)
                ? style.TargetBaselineOffset * scale
                : float.NaN;

            var drawOriginPhysY = TextBaselineAligner.ComputeParagraphDrawY(
                drawBoxPhys.Y,
                drawBoxPhys.Height,
                style?.BaselineAlignment ?? TextBaselineAlignment.Top,
                targetOffsetPhys,
                totalParaHeightLogical * scale,
                firstBaselineLogical * scale,
                firstIdeoLogical * scale);

            var align = style?.Alignment ?? TextAlignment.Left;
            var letterSpacingPhys = (style?.LetterSpacing ?? 0f) * scale;
            var curLineTopPhys = drawOriginPhysY;

            for (var lineIdx = 0; lineIdx < visibleLines; lineIdx++)
            {
                var line = lines[lineIdx];
                var lineWidthPhys = line.WidthLogical * scale;
                var lineHeightPhys = line.HeightLogical * scale;
                var lineBaselinePhys = curLineTopPhys + (line.BaselineLogical * scale);
                var lineLeftPhys = drawBoxPhys.X + EstimatedTextCaretMeasurer.ComputeAlignedLineLeft(
                    lineWidthPhys,
                    drawBoxPhys.Width,
                    align);

                var curXPhys = lineLeftPhys;
                for (var k = 0; k < line.Count; k++)
                {
                    var cl = clusters[line.StartCluster + k];
                    if (cl.CodePoint is '\r' or '\n' || IsZeroWidthFormatCodePoint(cl.CodePoint))
                    {
                        continue;
                    }

                    var hasNextVisible = HasFollowingMeasuredCluster(clusters, line.StartCluster, line.Count, k + 1);
                    var advPhys = (cl.AdvanceLogical * scale) + (hasNextVisible ? letterSpacingPhys : 0f);
                    if ((cl.BackgroundRgba >> 24) != 0u && advPhys > 0f)
                    {
                        outputDecorations.Add(new PositionedDecorationRect(
                            curXPhys,
                            curLineTopPhys,
                            advPhys,
                            lineHeightPhys,
                            cl.BackgroundRgba));
                    }

                    if (!IsIgnorableWhitespace(cl.CodePoint) && (cl.ColorRgba >> 24) != 0u
                        && (cl.GlyphId != 0 || cl.ShapedLine != 0) && cl.LogicalFontRef != 0)
                    {
                        EmitClusterGlyphLocked(
                            in cl,
                            curXPhys,
                            lineBaselinePhys,
                            scale,
                            atlas,
                            outputGlyphs);
                    }

                    if (cl.Decorations != TextDecorations.None && advPhys > 0f)
                    {
                        var decColor = cl.DecorationColorRgba != 0u ? cl.DecorationColorRgba : cl.ColorRgba;
                        var fontSizePhys = cl.FontSizeLogical * scale;
                        var thickness = MathF.Max(1f, MathF.Round(fontSizePhys * 0.075f));

                        if ((cl.Decorations & TextDecorations.Underline) != 0)
                        {
                            outputDecorations.Add(new PositionedDecorationRect(
                                curXPhys,
                                lineBaselinePhys + MathF.Max(1f, fontSizePhys * 0.12f),
                                advPhys,
                                thickness,
                                decColor));
                        }

                        if ((cl.Decorations & TextDecorations.Overline) != 0)
                        {
                            outputDecorations.Add(new PositionedDecorationRect(
                                curXPhys,
                                curLineTopPhys + 0.5f,
                                advPhys,
                                thickness,
                                decColor));
                        }

                        if ((cl.Decorations & TextDecorations.LineThrough) != 0)
                        {
                            outputDecorations.Add(new PositionedDecorationRect(
                                curXPhys,
                                lineBaselinePhys - (fontSizePhys * 0.30f),
                                advPhys,
                                thickness,
                                decColor));
                        }
                    }

                    curXPhys += advPhys;
                }

                curLineTopPhys += lineHeightPhys;
            }
        }
    }

    public void TrimCaches()
    {
        lock (_lock)
        {
            if (_disposed)
            {
                return;
            }

            ClearTypographyCachesLocked(releaseCachedCtFonts: false);
            _glyphBearings.Clear();
            _glyphBearings.TrimExcess();
            if (_alphaScratch.Length > 16384)
            {
                _alphaScratch = new byte[4096];
            }
            if (_rgbaScratch.Length > 65536)
            {
                _rgbaScratch = new byte[16384];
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
            ClearTypographyCachesLocked(releaseCachedCtFonts: true);
            _glyphBearings.Clear();
            _customDescriptorsByFamily.Clear();

            for (var i = 0; i < _ownedCustomDescriptors.Count; i++)
            {
                var desc = _ownedCustomDescriptors[i];
                ReleaseCf(ref desc);
            }
            _ownedCustomDescriptors.Clear();

            ReleaseColorSpace(ref _rgbColorSpace);
            ReleaseColorSpace(ref _grayColorSpace);
        }
    }

    private void ApplyLastLineEllipsisLocked(
        List<StyledGlyphCluster> clusters,
        List<LaidOutLine> lines,
        int lastLineIdx,
        float defaultFontSize,
        uint defaultColorRgba,
        float maxWidthLogical,
        TextParagraphStyle style)
    {
        var ellipsisText = style.Ellipsis;
        if (string.IsNullOrEmpty(ellipsisText))
        {
            return;
        }

        var line = lines[lastLineIdx];
        var templateWeight = line.Count > 0 ? clusters[line.StartCluster + line.Count - 1].FontWeight : (style.FontWeight > 0 ? style.FontWeight : 400);
        var templateStyle = line.Count > 0 ? clusters[line.StartCluster + line.Count - 1].FontStyle : style.FontStyle;
        var templateSize = line.Count > 0 ? clusters[line.StartCluster + line.Count - 1].FontSizeLogical : defaultFontSize;
        var templateFamily = line.Count > 0 ? clusters[line.StartCluster + line.Count - 1].Family : (style.FontFamily ?? FontOptions.PrimaryFamily);
        var templateColor = line.Count > 0 ? clusters[line.StartCluster + line.Count - 1].ColorRgba : defaultColorRgba;

        var ellipsisClusters = _ellipsisClusterScratch;
        ellipsisClusters.Clear();
        AppendTextRunClustersLocked(
            ellipsisText,
            0,
            templateSize,
            templateWeight,
            templateStyle,
            templateFamily,
            style.FontFallbackChain,
            templateColor,
            0u,
            style.Decorations,
            style.DecorationColorRgba,
            style.LineHeight,
            ellipsisClusters);
        if (ellipsisClusters.Count == 0)
        {
            return;
        }

        var letterSpacing = style.LetterSpacing;
        var ellipsisWidth = 0f;
        for (var i = 0; i < ellipsisClusters.Count; i++)
        {
            ellipsisWidth += (i > 0 ? letterSpacing : 0f) + ellipsisClusters[i].AdvanceLogical;
        }

        var keptCount = line.Count;
        var curW = line.WidthLogical;
        var hasBudget = float.IsFinite(maxWidthLogical) && maxWidthLogical > 0f;
        while (keptCount > 0 && hasBudget && curW + (keptCount > 0 ? letterSpacing : 0f) + ellipsisWidth > maxWidthLogical + 0.01f)
        {
            keptCount--;
            curW -= clusters[line.StartCluster + keptCount].AdvanceLogical + (keptCount > 0 ? letterSpacing : 0f);
        }

        if (curW < 0f)
        {
            curW = 0f;
        }

        var newStart = clusters.Count;
        for (var i = 0; i < keptCount; i++)
        {
            clusters.Add(clusters[line.StartCluster + i]);
        }
        for (var i = 0; i < ellipsisClusters.Count; i++)
        {
            clusters.Add(ellipsisClusters[i]);
        }

        var finalCount = keptCount + ellipsisClusters.Count;
        var finalWidth = curW + (keptCount > 0 ? letterSpacing : 0f) + ellipsisWidth;
        lines[lastLineIdx] = line with
        {
            StartCluster = newStart,
            Count = finalCount,
            WidthLogical = finalWidth
        };
    }

    private void EmitClusterGlyphLocked(
        in StyledGlyphCluster cl,
        float originPhysX,
        float baselinePhysY,
        float scale,
        IGpuGlyphAtlasSink atlas,
        List<PositionedGlyphQuad> outputGlyphs)
    {
        var fontSizePhys = MathF.Max(1f, cl.FontSizeLogical * scale);
        var sizePhysQuarter = Math.Clamp((int)MathF.Round(fontSizePhys * 4f), 4, 4095);
        // A shaped element already owns its fonts and positions. Scale the line as a unit.
        var physFont = cl.ShapedLine == 0
            ? GetOrCreatePhysicalFontLocked(cl.LogicalFontId, cl.LogicalFontRef, cl.IsColorGlyph, sizePhysQuarter)
            : new CtFontInstance(cl.LogicalFontRef, cl.LogicalFontId, cl.AscentLogical * scale,
                (cl.LineHeightLogical - cl.AscentLogical) * scale, 0f, cl.IsColorGlyph);
        if (physFont.FontRef == 0)
        {
            return;
        }

        var isColor = physFont.IsColorFont;
        int intX;
        uint subBin;
        if (isColor)
        {
            intX = (int)MathF.Floor(originPhysX + 0.5f);
            subBin = 0u;
        }
        else
        {
            var snappedQuarterX = (int)MathF.Floor((originPhysX * 4f) + 0.5f);
            intX = snappedQuarterX >> 2;
            subBin = (uint)(snappedQuarterX & 3);
        }
        var intY = (int)MathF.Floor(baselinePhysY + 0.5f);

        var cacheKey = (((ulong)physFont.FontId & 0xFFFFFUL) << 44)
            | (((ulong)cl.GlyphId & 0xFFFFUL) << 28)
            | (((ulong)sizePhysQuarter & 0xFFFFUL) << 12)
            | ((isColor ? 1UL : 0UL) << 3)
            | subBin;

        if (atlas.TryGetGlyph(cacheKey, out var cachedRegion) && _glyphBearings.TryGetValue(cacheKey, out var cachedBearing))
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
                    cl.ColorRgba,
                    cachedRegion.IsColorRgba));
            }
            return;
        }

        if (_glyphBearings.TryGetValue(cacheKey, out var emptyEntry) && emptyEntry.IsEmpty)
        {
            return;
        }

        if (_glyphBearings.Count >= MaxGlyphBearingCacheEntries)
        {
            _glyphBearings.Clear();
        }

        if (isColor)
        {
            if (!TryRasterizeColorGlyphCoreLocked(
                    physFont,
                    in cl, scale,
                    fontSizePhys,
                    out var colW,
                    out var colH,
                    out var colLeft,
                    out var colTop))
            {
                _glyphBearings[cacheKey] = new CachedGlyphBearing(0, 0, IsEmpty: true);
                return;
            }

            if (atlas.TryInsertColorGlyph(cacheKey, colW, colH, _rgbaScratch.AsSpan(0, colW * colH * 4), out var insertedColor))
            {
                _glyphBearings[cacheKey] = new CachedGlyphBearing((short)colLeft, (short)colTop, IsEmpty: false);
                outputGlyphs.Add(new PositionedGlyphQuad(
                    intX + colLeft,
                    intY + colTop,
                    insertedColor.PixelWidth,
                    insertedColor.PixelHeight,
                    insertedColor.U0,
                    insertedColor.V0,
                    insertedColor.U1,
                    insertedColor.V1,
                    cl.ColorRgba,
                    IsColorGlyph: true));
            }
            return;
        }

        if (!TryRasterizeAlphaGlyphCoreLocked(
                physFont,
                in cl, scale,
                subBin * 0.25,
                out var bmpW,
                out var bmpH,
                out var bearingLeft,
                out var bearingTop))
        {
            _glyphBearings[cacheKey] = new CachedGlyphBearing(0, 0, IsEmpty: true);
            return;
        }

        if (atlas.TryInsertAlphaGlyph(cacheKey, bmpW, bmpH, _alphaScratch.AsSpan(0, bmpW * bmpH), out var insertedAlpha))
        {
            _glyphBearings[cacheKey] = new CachedGlyphBearing((short)bearingLeft, (short)bearingTop, IsEmpty: false);
            outputGlyphs.Add(new PositionedGlyphQuad(
                intX + bearingLeft,
                intY + bearingTop,
                insertedAlpha.PixelWidth,
                insertedAlpha.PixelHeight,
                insertedAlpha.U0,
                insertedAlpha.V0,
                insertedAlpha.U1,
                insertedAlpha.V1,
                cl.ColorRgba,
                IsColorGlyph: false));
        }
    }

    private bool TryRasterizeAlphaGlyphCoreLocked(
        in CtFontInstance physFont,
        in StyledGlyphCluster cl,
        float scale,
        double subpixelOffsetX,
        out int bmpW,
        out int bmpH,
        out int bearingLeftPx,
        out int bearingTopPx)
    {
        bmpW = 0;
        bmpH = 0;
        bearingLeftPx = 0;
        bearingTopPx = 0;

        var bbox = GetInkBounds(in cl, physFont.FontRef, scale);

        if (bbox.Size.Width <= 0.05 || bbox.Size.Height <= 0.05)
        {
            return false;
        }

        const int pad = 1;
        var x0 = (int)Math.Floor(bbox.Origin.X + subpixelOffsetX) - pad;
        var x1 = (int)Math.Ceiling(bbox.Origin.X + bbox.Size.Width + subpixelOffsetX) + pad;
        var yBottomCg = (int)Math.Floor(bbox.Origin.Y) - pad;
        var yTopCg = (int)Math.Ceiling(bbox.Origin.Y + bbox.Size.Height) + pad;

        var w = Math.Clamp(x1 - x0, 1, MaxGlyphBitmapDimension);
        var h = Math.Clamp(yTopCg - yBottomCg, 1, MaxGlyphBitmapDimension);
        var totalBytes = w * h;
        if (_alphaScratch.Length < totalBytes)
        {
            _alphaScratch = new byte[Math.Max(totalBytes, _alphaScratch.Length * 2)];
        }
        _alphaScratch.AsSpan(0, totalBytes).Clear();

        fixed (byte* bufPtr = _alphaScratch)
        {
            // CoreGraphics kCGImageAlphaOnly (7) requires a NULL (0) colorspace; fall back to DeviceGray + AlphaNone if needed.
            var ctx = CGBitmapContextCreate(bufPtr, (nuint)w, (nuint)h, 8u, (nuint)w, 0, kCGImageAlphaOnly);
            if (ctx == 0 && _grayColorSpace != 0)
            {
                ctx = CGBitmapContextCreate(bufPtr, (nuint)w, (nuint)h, 8u, (nuint)w, _grayColorSpace, kCGImageAlphaNone);
            }

            if (ctx == 0)
            {
                return false;
            }

            try
            {
                CGContextClearRect(ctx, new CGRect(new CGPoint(0.0, 0.0), new CGSize(w, h)));
                CGContextSetAllowsAntialiasing(ctx, 1);
                CGContextSetShouldAntialias(ctx, 1);
                CGContextSetShouldSmoothFonts(ctx, 0);
                CGContextSetGrayFillColor(ctx, 1.0, 1.0);

                // In bottom-up CG user space, placing baseline at drawY = -yBottomCg puts yTopCg at row 0 (top of buffer).
                var pos = new CGPoint(-x0 + subpixelOffsetX, -yBottomCg);
                DrawCluster(in cl, physFont.FontRef, scale, pos, ctx);
            }
            finally
            {
                CGContextRelease(ctx);
            }
        }

        var hasInk = false;
        var span = _alphaScratch.AsSpan(0, totalBytes);
        for (var i = 0; i < span.Length; i++)
        {
            if (span[i] != 0)
            {
                hasInk = true;
                break;
            }
        }

        if (!hasInk)
        {
            return false;
        }

        bmpW = w;
        bmpH = h;
        bearingLeftPx = x0;
        bearingTopPx = -yTopCg;
        return true;
    }

    private bool TryRasterizeColorGlyphCoreLocked(
        in CtFontInstance physFont,
        in StyledGlyphCluster cl,
        float scale,
        float fontSizePhys,
        out int bmpW,
        out int bmpH,
        out int bearingLeftPx,
        out int bearingTopPx)
    {
        bmpW = 0;
        bmpH = 0;
        bearingLeftPx = 0;
        bearingTopPx = 0;

        if (_rgbColorSpace == 0)
        {
            return false;
        }

        var bbox = GetInkBounds(in cl, physFont.FontRef, scale);
        if (bbox.Size.Width <= 0.5 || bbox.Size.Height <= 0.5)
        {
            var fallbackW = Math.Max(fontSizePhys, cl.AdvanceLogical * scale);
            var fallbackH = Math.Max(fontSizePhys, physFont.Ascent + physFont.Descent);
            bbox = new CGRect(new CGPoint(0.0, -physFont.Descent), new CGSize(fallbackW, fallbackH));
        }

        const int pad = 1;
        var x0 = (int)Math.Floor(bbox.Origin.X) - pad;
        var x1 = (int)Math.Ceiling(bbox.Origin.X + bbox.Size.Width) + pad;
        var yBottomCg = (int)Math.Floor(bbox.Origin.Y) - pad;
        var yTopCg = (int)Math.Ceiling(bbox.Origin.Y + bbox.Size.Height) + pad;

        var w = Math.Clamp(x1 - x0, 1, MaxGlyphBitmapDimension);
        var h = Math.Clamp(yTopCg - yBottomCg, 1, MaxGlyphBitmapDimension);
        var stride = w * 4;
        var totalBytes = stride * h;
        if (_rgbaScratch.Length < totalBytes)
        {
            _rgbaScratch = new byte[Math.Max(totalBytes, _rgbaScratch.Length * 2)];
        }
        _rgbaScratch.AsSpan(0, totalBytes).Clear();

        fixed (byte* bufPtr = _rgbaScratch)
        {
            var ctx = CGBitmapContextCreate(
                bufPtr,
                (nuint)w,
                (nuint)h,
                8u,
                (nuint)stride,
                _rgbColorSpace,
                kCGImageAlphaPremultipliedLast);
            if (ctx == 0)
            {
                return false;
            }

            try
            {
                CGContextClearRect(ctx, new CGRect(new CGPoint(0.0, 0.0), new CGSize(w, h)));
                CGContextSetAllowsAntialiasing(ctx, 1);
                CGContextSetShouldAntialias(ctx, 1);
                CGContextSetRGBFillColor(ctx, 1.0, 1.0, 1.0, 1.0);

                var pos = new CGPoint(-x0, -yBottomCg);
                DrawCluster(in cl, physFont.FontRef, scale, pos, ctx);
            }
            finally
            {
                CGContextRelease(ctx);
            }
        }

        var hasInk = false;
        var rgbaSpan = _rgbaScratch.AsSpan(0, totalBytes);
        for (var i = 3; i < rgbaSpan.Length; i += 4)
        {
            if (rgbaSpan[i] != 0)
            {
                hasInk = true;
                break;
            }
        }

        if (!hasInk)
        {
            return false;
        }

        bmpW = w;
        bmpH = h;
        bearingLeftPx = x0;
        bearingTopPx = -yTopCg;
        return true;
    }

    private TextMetrics MeasurePlainTextCoreLocked(
        in TextMeasureRequest request,
        string text,
        float fontSize,
        string family,
        bool hasMaxWidth)
    {
        var fontStyle = request.FontStyle == CssFontStyle.Italic ? TextFontStyle.Italic : TextFontStyle.Normal;
        var baseFont = GetOrCreateLogicalFontLocked(family, fontSize, request.FontWeight, fontStyle);
        var naturalLineH = baseFont.Ascent + baseFont.Descent + baseFont.Leading;
        var lineHeight = request.LineHeight > 0f
            ? fontSize * request.LineHeight
            : MathF.Max(fontSize * 1.15f, naturalLineH);
        var baseline = baseFont.Ascent + ((lineHeight - (baseFont.Ascent + baseFont.Descent)) * 0.5f);

        if (string.IsNullOrEmpty(text))
        {
            return new TextMetrics(0f, lineHeight, baseline, 1, 0f, 0f);
        }

        var clusters = _clusterScratch;
        clusters.Clear();
        AppendTextRunClustersLocked(
            text,
            0,
            fontSize,
            request.FontWeight,
            fontStyle,
            family,
            explicitFallbackChain: null,
            0xFFFF_FFFFu,
            0u,
            TextDecorations.None,
            0u,
            request.LineHeight,
            clusters);
        if (clusters.Count == 0)
        {
            return new TextMetrics(0f, lineHeight, baseline, 1, 0f, 0f);
        }

        var style = new TextParagraphStyle
        {
            FontWeight = request.FontWeight,
            LineHeight = request.LineHeight,
            FontFamily = family,
            LetterSpacing = request.LetterSpacing,
            WordBreak = request.WordBreak,
            OverflowWrap = request.OverflowWrap
        };

        var lines = _lineScratch;
        BuildWrappedClusterLines(clusters, fontSize, float.PositiveInfinity, style, lines);
        var maxIntrinsic = 0f;
        for (var i = 0; i < lines.Count; i++)
        {
            if (lines[i].WidthLogical > maxIntrinsic)
            {
                maxIntrinsic = lines[i].WidthLogical;
            }
        }

        var minIntrinsic = ComputeMinIntrinsicWidth(clusters, request.LetterSpacing, request.WordBreak, request.OverflowWrap);
        if (!hasMaxWidth)
        {
            var unwrappedCount = Math.Max(1, lines.Count);
            var totalH = 0f;
            for (var i = 0; i < lines.Count; i++)
            {
                totalH += lines[i].HeightLogical;
            }
            return new TextMetrics(
                maxIntrinsic,
                totalH > 0f ? totalH : unwrappedCount * lineHeight,
                lines.Count > 0 ? lines[0].BaselineLogical : baseline,
                unwrappedCount,
                minIntrinsic,
                maxIntrinsic);
        }

        BuildWrappedClusterLines(clusters, fontSize, request.MaxWidth, style, lines);
        var longestWrapped = 0f;
        var wrappedHeight = 0f;
        for (var i = 0; i < lines.Count; i++)
        {
            if (lines[i].WidthLogical > longestWrapped)
            {
                longestWrapped = lines[i].WidthLogical;
            }
            wrappedHeight += lines[i].HeightLogical;
        }

        var totalLines = Math.Max(1, lines.Count);
        return new TextMetrics(
            longestWrapped,
            wrappedHeight > 0f ? wrappedHeight : totalLines * lineHeight,
            lines.Count > 0 ? lines[0].BaselineLogical : baseline,
            totalLines,
            minIntrinsic,
            maxIntrinsic);
    }

    private RichTextMetrics MeasureRichTextCoreLocked(
        string plainText,
        float baseSize,
        float maxWidth,
        bool hasMaxWidth,
        TextParagraphStyle? style)
    {
        var baseWeight = style is { FontWeight: > 0 } ? style.FontWeight : 400;
        var baseFontStyle = style?.FontStyle ?? TextFontStyle.Normal;
        var baseFamily = string.IsNullOrWhiteSpace(style?.FontFamily)
            ? FontOptions.PrimaryFamily
            : FontFallbackResolver.NormalizeFamilyName(style.FontFamily, FontOptions.PrimaryFamily);
        var baseFont = GetOrCreateLogicalFontLocked(baseFamily, baseSize, baseWeight, baseFontStyle);
        var naturalH = baseFont.Ascent + baseFont.Descent + baseFont.Leading;
        var lineMult = style?.LineHeight ?? 0f;
        var singleH = lineMult > 0f ? baseSize * lineMult : MathF.Max(baseSize * 1.15f, naturalH);
        var singleAlpha = baseFont.Ascent + ((singleH - (baseFont.Ascent + baseFont.Descent)) * 0.5f);
        var singleIdeo = MathF.Min(singleH, singleAlpha + (baseSize * 0.12f));

        var clusters = _clusterScratch;
        clusters.Clear();
        BuildStyledClustersLocked(plainText, baseSize, 0xFFFF_FFFFu, style, clusters);
        if (clusters.Count == 0)
        {
            return new RichTextMetrics(0f, singleH, singleAlpha, singleIdeo, 1, 0f, 0f, DidExceedMaxLines: false);
        }

        var lines = _lineScratch;
        BuildWrappedClusterLines(clusters, baseSize, float.PositiveInfinity, style, lines);
        var maxIntrinsic = 0f;
        for (var i = 0; i < lines.Count; i++)
        {
            if (lines[i].WidthLogical > maxIntrinsic)
            {
                maxIntrinsic = lines[i].WidthLogical;
            }
        }

        var minIntrinsic = ComputeMinIntrinsicWidth(
            clusters,
            style?.LetterSpacing ?? 0f,
            style?.WordBreak ?? CssWordBreak.Normal,
            style?.OverflowWrap ?? CssOverflowWrap.Normal);

        if (hasMaxWidth)
        {
            BuildWrappedClusterLines(clusters, baseSize, maxWidth, style, lines);
        }
        var maxLines = style?.MaxLines ?? 0u;
        var didExceed = maxLines > 0u && lines.Count > (int)maxLines;
        var visibleCount = didExceed ? (int)maxLines : lines.Count;
        if (didExceed && !string.IsNullOrEmpty(style?.Ellipsis) && visibleCount > 0)
        {
            ApplyLastLineEllipsisLocked(clusters, lines, visibleCount - 1, baseSize, 0xFFFF_FFFFu, hasMaxWidth ? maxWidth : float.PositiveInfinity, style!);
        }

        var maxLineW = 0f;
        var totalH = 0f;
        for (var i = 0; i < visibleCount; i++)
        {
            if (lines[i].WidthLogical > maxLineW)
            {
                maxLineW = lines[i].WidthLogical;
            }
            totalH += lines[i].HeightLogical;
        }

        var alphaBase = visibleCount > 0 ? lines[0].BaselineLogical : singleAlpha;
        var ideoBase = visibleCount > 0 ? MathF.Min(lines[0].HeightLogical, alphaBase + (baseSize * 0.12f)) : singleIdeo;
        return new RichTextMetrics(
            maxLineW,
            totalH > 0f ? totalH : singleH,
            alphaBase,
            ideoBase,
            Math.Max(1, visibleCount),
            minIntrinsic,
            maxIntrinsic,
            didExceed);
    }

    private void BuildStyledClustersLocked(
        string plainText,
        float defaultFontSize,
        uint defaultColorRgba,
        TextParagraphStyle? style,
        List<StyledGlyphCluster> destination)
    {
        var baseWeight = style is { FontWeight: > 0 } ? style.FontWeight : 400;
        var baseFontStyle = style?.FontStyle ?? TextFontStyle.Normal;
        var baseLineHeight = style?.LineHeight ?? 0f;
        var baseFamily = style?.FontFamily ?? FontOptions.PrimaryFamily;
        var baseDec = style?.Decorations ?? TextDecorations.None;
        var baseDecColor = style?.DecorationColorRgba ?? 0u;

        if (style?.Spans is { Count: > 0 } spans)
        {
            var utf16Offset = 0;
            for (var s = 0; s < spans.Count; s++)
            {
                var sp = spans[s];
                if (string.IsNullOrEmpty(sp.Text))
                {
                    continue;
                }

                var runSize = sp.FontSize > 0f ? sp.FontSize : defaultFontSize;
                var runWeight = sp.FontWeight > 0 ? sp.FontWeight : baseWeight;
                var runStyle = sp.FontStyle != TextFontStyle.Normal ? sp.FontStyle : baseFontStyle;
                var runFamily = string.IsNullOrWhiteSpace(sp.FontFamily) ? baseFamily : sp.FontFamily;
                var runColor = sp.ColorRgba != 0u ? sp.ColorRgba : defaultColorRgba;
                var runLineHeight = sp.LineHeight > 0f ? sp.LineHeight : baseLineHeight;
                var runDec = sp.Decorations != TextDecorations.None ? sp.Decorations : baseDec;
                var runDecColor = sp.DecorationColorRgba != 0u ? sp.DecorationColorRgba : baseDecColor;

                AppendTextRunClustersLocked(
                    sp.Text,
                    utf16Offset,
                    runSize,
                    runWeight,
                    runStyle,
                    runFamily,
                    style.FontFallbackChain,
                    runColor,
                    sp.BackgroundRgba,
                    runDec,
                    runDecColor,
                    runLineHeight,
                    destination);
                utf16Offset += sp.Text.Length;
            }
            return;
        }

        AppendTextRunClustersLocked(
            plainText,
            0,
            defaultFontSize,
            baseWeight,
            baseFontStyle,
            baseFamily,
            style?.FontFallbackChain,
            defaultColorRgba,
            0u,
            baseDec,
            baseDecColor,
            baseLineHeight,
            destination);
    }

    private void AppendTextRunClustersLocked(
        string runText,
        int baseUtf16Offset,
        float fontSize,
        int weight,
        TextFontStyle fontStyle,
        string requestedFamily,
        IReadOnlyList<string>? explicitFallbackChain,
        uint colorRgba,
        uint backgroundRgba,
        TextDecorations decorations,
        uint decorationColorRgba,
        float lineHeightMultiplier,
        List<StyledGlyphCluster> destination)
    {
        if (string.IsNullOrEmpty(runText))
        {
            return;
        }

        _ = EnsureFontsForTextLocked(runText.AsSpan(), forceCjk: false, forceEmoji: false, requestedFamily);
        FontFallbackResolver.BuildFallbackChain(
            requestedFamily,
            explicitFallbackChain,
            FontOptions.DefaultFallbackChain,
            _fallbackChainScratch,
            FontOptions.PrimaryFamily);
        var chain = _fallbackChainScratch;

        var primaryFamily = chain.Count > 0 ? chain[0] : FontOptions.PrimaryFamily;
        var primaryFont = GetOrCreateLogicalFontLocked(primaryFamily, fontSize, weight, fontStyle);
        // Never evict lines referenced by other runs or the ellipsis of this paragraph.
        if (destination == _clusterScratch && destination.Count == 0 && _elementCount >= MaxShapedElements)
        {
            ClearShapedElementsLocked();
        }
        var baseNaturalH = primaryFont.Ascent + primaryFont.Descent + primaryFont.Leading;
        var baseLineH = lineHeightMultiplier > 0f ? fontSize * lineHeightMultiplier : MathF.Max(fontSize * 1.15f, baseNaturalH);
        var baseAscent = primaryFont.Ascent + ((baseLineH - (primaryFont.Ascent + primaryFont.Descent)) * 0.5f);

        ushort* charBuf = stackalloc ushort[2];
        ushort* glyphBuf = stackalloc ushort[2];

        var idx = 0;
        while (idx < runText.Length)
        {
            int cp;
            int step;
            var c0 = runText[idx];
            if (char.IsHighSurrogate(c0) && idx + 1 < runText.Length && char.IsLowSurrogate(runText[idx + 1]))
            {
                cp = char.ConvertToUtf32(c0, runText[idx + 1]);
                step = 2;
                charBuf[0] = c0;
                charBuf[1] = runText[idx + 1];
            }
            else
            {
                cp = c0;
                step = 1;
                charBuf[0] = c0;
                charBuf[1] = 0;
            }

            if (cp == '\r')
            {
                idx += step;
                continue;
            }

            if (cp == '\n')
            {
                destination.Add(new StyledGlyphCluster(
                    cp,
                    baseUtf16Offset + idx,
                    step,
                    fontSize,
                    weight,
                    fontStyle,
                    primaryFamily,
                    colorRgba,
                    backgroundRgba,
                    decorations,
                    decorationColorRgba,
                    AdvanceLogical: 0f,
                    baseLineH,
                    baseAscent,
                    primaryFont.FontId,
                    primaryFont.FontRef,
                    GlyphId: 0,
                    IsColorGlyph: false));
                idx += step;
                continue;
            }

            // Keep the scalar fast path. A second ASCII code unit cannot extend this element.
            if (idx + step < runText.Length && runText[idx + step] >= 0x80)
            {
                var elementLength = StringInfo.GetNextTextElementLength(runText.AsSpan(idx));
                if (elementLength > step)
                {
                    var element = runText.AsSpan(idx, elementLength);
                    var color = FontFallbackResolver.TryReadEmojiClusterLength(element, 0) > 0;
                    var font = color
                        ? GetOrCreateLogicalFontLocked(FontRegistryOptions.DefaultEmojiFamily, fontSize, weight, fontStyle)
                        : primaryFont;
                    if (TryShapeElementLocked(element, font, out var shaped))
                    {
                        destination.Add(new StyledGlyphCluster(cp, baseUtf16Offset + idx, elementLength,
                            fontSize, weight, fontStyle, primaryFamily, colorRgba, backgroundRgba,
                            decorations, decorationColorRgba, shaped.Width, baseLineH, baseAscent,
                            shaped.Id, font.FontRef, 0, color, shaped.Line));
                        idx += elementLength;
                        continue;
                    }
                }
            }

            if (IsVariationSelectorOrEnclosingMark(cp))
            {
                idx += step;
                continue;
            }

            if (cp is 0x200D or 0x200B)
            {
                destination.Add(new StyledGlyphCluster(
                    cp,
                    baseUtf16Offset + idx,
                    step,
                    fontSize,
                    weight,
                    fontStyle,
                    primaryFamily,
                    colorRgba,
                    backgroundRgba,
                    decorations,
                    decorationColorRgba,
                    AdvanceLogical: 0f,
                    baseLineH,
                    baseAscent,
                    primaryFont.FontId,
                    primaryFont.FontRef,
                    GlyphId: 0,
                    IsColorGlyph: false));
                idx += step;
                continue;
            }

            var resolvedFamily = primaryFamily;
            var resolvedFont = primaryFont;
            ushort glyphId = 0;

            // 1. Search configured fallback chain (preferring Apple Color Emoji directly when codepoint is emoji)
            var isEmojiCp = FontFallbackResolver.IsEmojiCodePoint(cp);
            if (!isEmojiCp && primaryFont.FontRef != 0)
            {
                glyphBuf[0] = 0;
                glyphBuf[1] = 0;
                if (CTFontGetGlyphsForCharacters(primaryFont.FontRef, charBuf, glyphBuf, step) != 0 && glyphBuf[0] != 0)
                {
                    glyphId = glyphBuf[0];
                }
            }

            if (glyphId == 0)
            {
                for (var f = isEmojiCp ? 0 : 1; f < chain.Count; f++)
                {
                    if (isEmojiCp
                        && (_familyCoverage.TryGetValue(chain[f], out var cov) ? (cov & FontScriptCoverage.Emoji) == 0 : !string.Equals(chain[f], FontRegistryOptions.DefaultEmojiFamily, StringComparison.OrdinalIgnoreCase)))
                    {
                        continue;
                    }

                    var candidate = GetOrCreateLogicalFontLocked(chain[f], fontSize, weight, fontStyle);
                    if (candidate.FontRef == 0)
                    {
                        continue;
                    }

                    glyphBuf[0] = 0;
                    glyphBuf[1] = 0;
                    if (CTFontGetGlyphsForCharacters(candidate.FontRef, charBuf, glyphBuf, step) != 0 && glyphBuf[0] != 0)
                    {
                        resolvedFont = candidate;
                        resolvedFamily = chain[f];
                        glyphId = glyphBuf[0];
                        break;
                    }
                }
            }

            // 2. Automatic CoreText OS cascade (PingFang SC, Hiragino, Apple Color Emoji, Arabic, Indic, etc.)
            float advance;
            uint logicalFontId = resolvedFont.FontId;
            nint logicalFontRef = resolvedFont.FontRef;
            bool isColor = resolvedFont.IsColorFont;

            if (glyphId != 0 && logicalFontRef != 0)
            {
                var g = glyphId;
                CGSize adv = default;
                var w = CTFontGetAdvancesForGlyphs(logicalFontRef, kCTFontOrientationDefault, &g, &adv, 1);
                advance = w > 0.0 ? (float)w : EstimateFallbackAdvance(cp, fontSize);
            }
            else if (primaryFont.FontRef != 0 && TryResolveCascadedGlyphLocked(primaryFont, cp, charBuf, step, out var cascaded))
            {
                logicalFontId = cascaded.FontId;
                logicalFontRef = cascaded.FontRef;
                glyphId = cascaded.GlyphId;
                advance = cascaded.Advance > 0f ? cascaded.Advance : EstimateFallbackAdvance(cp, fontSize);
                isColor = cascaded.IsColorFont;
            }
            else
            {
                advance = EstimateFallbackAdvance(cp, fontSize);
            }

            destination.Add(new StyledGlyphCluster(
                cp,
                baseUtf16Offset + idx,
                step,
                fontSize,
                weight,
                fontStyle,
                resolvedFamily,
                colorRgba,
                backgroundRgba,
                decorations,
                decorationColorRgba,
                advance,
                baseLineH,
                baseAscent,
                logicalFontId,
                logicalFontRef,
                glyphId,
                isColor));

            idx += step;
        }
    }

    private bool TryResolveCascadedGlyphLocked(
        in CtFontInstance baseFont,
        int codePoint,
        ushort* charBuf,
        int utf16Len,
        out CascadeResolvedGlyph resolved)
    {
        var key = new CascadeCacheKey(baseFont.FontId, codePoint);
        if (_cascadeCache.TryGetValue(key, out resolved))
        {
            return resolved.GlyphId != 0 && resolved.FontRef != 0;
        }

        if (_cascadeCache.Count >= MaxCascadeCacheEntries)
        {
            _cascadeCache.Clear();
        }

        var cfStr = CFStringCreateWithCharacters(0, charBuf, utf16Len);
        if (cfStr == 0)
        {
            resolved = default;
            return false;
        }

        nint cascadedFont = 0;
        try
        {
            cascadedFont = CTFontCreateForString(baseFont.FontRef, cfStr, new CFRange(0, utf16Len));
            if (cascadedFont == 0)
            {
                resolved = default;
                _cascadeCache[key] = resolved;
                return false;
            }

            ushort* glyphs = stackalloc ushort[2];
            glyphs[0] = 0;
            glyphs[1] = 0;
            _ = CTFontGetGlyphsForCharacters(cascadedFont, charBuf, glyphs, utf16Len);
            var gid = glyphs[0];
            if (gid == 0)
            {
                ReleaseCf(ref cascadedFont);
                resolved = default;
                _cascadeCache[key] = resolved;
                return false;
            }

            CGSize adv = default;
            var advWidth = (float)CTFontGetAdvancesForGlyphs(cascadedFont, kCTFontOrientationDefault, &gid, &adv, 1);
            var traits = CTFontGetSymbolicTraits(cascadedFont);
            var isColor = (traits & kCTFontTraitColorGlyphs) != 0;

            var fontId = ++_nextFontId;
            _ownedCachedFonts.Add(cascadedFont);
            var keptFont = cascadedFont;
            cascadedFont = 0;

            resolved = new CascadeResolvedGlyph(fontId, keptFont, gid, advWidth, isColor);
            _cascadeCache[key] = resolved;
            return true;
        }
        finally
        {
            ReleaseCf(ref cascadedFont);
            ReleaseCf(ref cfStr);
        }
    }

    private CtFontInstance GetOrCreateLogicalFontLocked(string family, float fontSize, int weight, TextFontStyle style)
    {
        var normalized = string.IsNullOrWhiteSpace(family)
            ? FontOptions.PrimaryFamily
            : FontFallbackResolver.NormalizeFamilyName(family, FontOptions.PrimaryFamily);
        var sizeQuarter = Math.Clamp((int)MathF.Round(fontSize * 4f), 4, 4095);
        var key = new FontCacheKey(normalized, sizeQuarter, weight, style);
        if (_fontCache.TryGetValue(key, out var existing))
        {
            return existing;
        }

        if (_fontCache.Count >= MaxFontInstanceCacheEntries)
        {
            _fontCache.Clear();
        }

        var sizePoints = sizeQuarter * 0.25;
        nint fontRef = CreateCtFontHandleLocked(normalized, sizePoints, weight, style);
        if (fontRef == 0)
        {
            return new CtFontInstance(0, 0u, fontSize * 0.8f, fontSize * 0.2f, 0f, IsColorFont: false);
        }

        _ownedCachedFonts.Add(fontRef);
        var asc = MathF.Max(1f, (float)CTFontGetAscent(fontRef));
        var desc = MathF.Max(0f, MathF.Abs((float)CTFontGetDescent(fontRef)));
        var lead = MathF.Max(0f, (float)CTFontGetLeading(fontRef));
        var traits = CTFontGetSymbolicTraits(fontRef);
        var inst = new CtFontInstance(fontRef, ++_nextFontId, asc, desc, lead, (traits & kCTFontTraitColorGlyphs) != 0);
        _fontCache[key] = inst;
        return inst;
    }

    private CtFontInstance GetOrCreatePhysicalFontLocked(uint logicalFontId, nint logicalFontRef, bool isLogicalColor, int sizePhysQuarter)
    {
        if (logicalFontRef == 0)
        {
            return default;
        }

        var key = new PhysicalFontKey(logicalFontId, sizePhysQuarter);
        if (_physicalFontCache.TryGetValue(key, out var cached))
        {
            return cached;
        }

        if (_physicalFontCache.Count >= MaxFontInstanceCacheEntries)
        {
            _physicalFontCache.Clear();
        }

        var sizePhys = sizePhysQuarter * 0.25;
        // Glyph IDs belong to the face selected during layout. A symbolic-trait lookup
        // can select another face with different IDs even when the trait mask is zero.
        var physRef = CTFontCreateCopyWithAttributes(logicalFontRef, sizePhys, 0, 0);
        if (physRef == 0)
        {
            // Fall back to the logical font if CoreText could not resize it.
            return new CtFontInstance(
                logicalFontRef,
                logicalFontId,
                (float)CTFontGetAscent(logicalFontRef),
                MathF.Abs((float)CTFontGetDescent(logicalFontRef)),
                MathF.Max(0f, (float)CTFontGetLeading(logicalFontRef)),
                isLogicalColor);
        }

        _ownedCachedFonts.Add(physRef);
        var asc = MathF.Max(1f, (float)CTFontGetAscent(physRef));
        var desc = MathF.Max(0f, MathF.Abs((float)CTFontGetDescent(physRef)));
        var lead = MathF.Max(0f, (float)CTFontGetLeading(physRef));
        var traits = CTFontGetSymbolicTraits(physRef);
        var inst = new CtFontInstance(physRef, ++_nextFontId, asc, desc, lead, isLogicalColor || (traits & kCTFontTraitColorGlyphs) != 0);
        _physicalFontCache[key] = inst;
        return inst;
    }

    private nint CreateCtFontHandleLocked(string family, double sizePoints, int weight, TextFontStyle style)
    {
        if (family.Contains(','))
        {
            var span = family.AsSpan();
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
                if (trimmed.IsEmpty)
                {
                    continue;
                }

                var token = FontFallbackResolver.NormalizeFamilyName(trimmed.ToString(), FontOptions.PrimaryFamily);
                if (_customDescriptorsByFamily.ContainsKey(token)
                    || _customDescriptorsByFamily.ContainsKey(trimmed.ToString())
                    || _aliasToCoreTextName.ContainsKey(token)
                    || string.Equals(token, FontOptions.PrimaryFamily, StringComparison.OrdinalIgnoreCase)
                    || string.Equals(token, FontRegistryOptions.DefaultSansFamily, StringComparison.OrdinalIgnoreCase)
                    || string.Equals(token, FontRegistryOptions.DefaultMonoFamily, StringComparison.OrdinalIgnoreCase))
                {
                    family = _customDescriptorsByFamily.ContainsKey(trimmed.ToString()) ? trimmed.ToString() : token;
                    break;
                }
            }

            if (family.Contains(','))
            {
                var firstComma = family.IndexOf(',', StringComparison.Ordinal);
                family = FontFallbackResolver.NormalizeFamilyName(family[..firstComma], FontOptions.PrimaryFamily);
            }
        }

        nint baseFont = 0;

        // 1. Custom registered in-memory / disk CTFontDescriptor
        if (_customDescriptorsByFamily.TryGetValue(family, out var customList) && customList.Count > 0)
        {
            var best = customList[0];
            var bestDist = Math.Abs(best.Weight - weight) + (best.Style == style ? 0 : 250);
            for (var i = 1; i < customList.Count; i++)
            {
                var candidate = customList[i];
                var dist = Math.Abs(candidate.Weight - weight) + (candidate.Style == style ? 0 : 250);
                if (dist < bestDist)
                {
                    best = candidate;
                    bestDist = dist;
                }
            }

            if (best.Descriptor != 0)
            {
                baseFont = CTFontCreateWithFontDescriptor(best.Descriptor, sizePoints, 0);
            }
        }

        // 2. Built-in aliases & named system families
        if (baseFont == 0)
        {
            if (string.Equals(family, FontOptions.PrimaryFamily, StringComparison.OrdinalIgnoreCase)
                || string.Equals(family, FontRegistryOptions.DefaultSansFamily, StringComparison.OrdinalIgnoreCase))
            {
                var uiType = weight >= 600 ? kCTFontUIFontEmphasizedSystem : kCTFontUIFontSystem;
                baseFont = CTFontCreateUIFontForLanguage(uiType, sizePoints, 0);
            }
            else if (string.Equals(family, FontRegistryOptions.DefaultMonoFamily, StringComparison.OrdinalIgnoreCase))
            {
                baseFont = CreateNamedCtFont("Menlo", sizePoints);
                if (baseFont == 0)
                {
                    baseFont = CTFontCreateUIFontForLanguage(kCTFontUIFontUserFixedPitch, sizePoints, 0);
                }
            }
            else
            {
                var targetName = _aliasToCoreTextName.TryGetValue(family, out var mappedName) ? mappedName : family;
                baseFont = CreateNamedCtFont(targetName, sizePoints);
            }
        }

        if (baseFont == 0)
        {
            baseFont = CTFontCreateUIFontForLanguage(weight >= 600 ? kCTFontUIFontEmphasizedSystem : kCTFontUIFontSystem, sizePoints, 0);
            if (baseFont == 0)
            {
                return 0;
            }
        }

        uint desiredTraits = 0u;
        uint traitMask = 0u;
        if (weight >= 600)
        {
            desiredTraits |= kCTFontTraitBold;
            traitMask |= kCTFontTraitBold;
        }
        if (style == TextFontStyle.Italic)
        {
            desiredTraits |= kCTFontTraitItalic;
            traitMask |= kCTFontTraitItalic;
        }

        if (traitMask != 0u)
        {
            var existingTraits = CTFontGetSymbolicTraits(baseFont);
            if ((existingTraits & traitMask) != desiredTraits && (existingTraits & kCTFontTraitColorGlyphs) == 0)
            {
                var styledCopy = CTFontCreateCopyWithSymbolicTraits(baseFont, sizePoints, 0, desiredTraits, traitMask);
                if (styledCopy != 0)
                {
                    ReleaseCf(ref baseFont);
                    return styledCopy;
                }
            }
        }

        return baseFont;
    }

    private static nint CreateNamedCtFont(string familyName, double sizePoints)
    {
        if (string.IsNullOrWhiteSpace(familyName))
        {
            return 0;
        }

        fixed (char* charsPtr = familyName)
        {
            var cfName = CFStringCreateWithCharacters(0, (ushort*)charsPtr, familyName.Length);
            if (cfName == 0)
            {
                return 0;
            }

            try
            {
                return CTFontCreateWithName(cfName, sizePoints, 0);
            }
            finally
            {
                ReleaseCf(ref cfName);
            }
        }
    }

    private void BuildWrappedClusterLines(
        List<StyledGlyphCluster> clusters,
        float baseFontSize,
        float maxWidthLogical,
        TextParagraphStyle? style,
        List<LaidOutLine> lines)
    {
        if (_wrapFlagsScratch.Length < clusters.Count)
        {
            Array.Resize(ref _wrapFlagsScratch, Math.Max(clusters.Count, _wrapFlagsScratch.Length * 2));
        }

        BuildWrappedClusterLinesCore(
            clusters,
            _wrapFlagsScratch.AsSpan(0, clusters.Count),
            baseFontSize,
            maxWidthLogical,
            style,
            lines);
    }

    internal static void BuildWrappedClusterLinesCore(
        List<StyledGlyphCluster> clusters,
        Span<byte> flags,
        float baseFontSize,
        float maxWidthLogical,
        TextParagraphStyle? style,
        List<LaidOutLine> lines)
    {
        const byte FlagSpace = 1 << 0;
        const byte FlagWide = 1 << 1;
        const byte FlagZeroWidth = 1 << 2;
        const byte FlagJoiner = 1 << 3;

        lines.Clear();
        for (var i = 0; i < clusters.Count; i++)
        {
            var cl = clusters[i];
            var codePoint = cl.CodePoint;
            if (codePoint is '\r' or '\n')
            {
                flags[i] = 0;
            }
            else if (codePoint == 0x200B && cl.ShapedLine == 0)
            {
                flags[i] = FlagSpace | FlagZeroWidth;
            }
            else if (codePoint == 0x200D && cl.ShapedLine == 0)
            {
                flags[i] = FlagZeroWidth | FlagJoiner;
            }
            else if (cl.ShapedLine == 0 && IsZeroWidthFormatCodePoint(codePoint))
            {
                flags[i] = FlagZeroWidth;
            }
            else
            {
                flags[i] = (byte)((codePoint <= 0xFFFF && char.IsWhiteSpace((char)codePoint) ? FlagSpace : 0)
                    | (cl.IsColorGlyph || FontFallbackResolver.IsEmojiCodePoint(codePoint) || FontFallbackResolver.IsCjkOrWideCodePoint(codePoint) ? FlagWide : 0));
            }
        }

        var hasConstraint = float.IsFinite(maxWidthLogical) && maxWidthLogical > 0f;
        var letterSpacing = style?.LetterSpacing ?? 0f;
        var breakAll = (style?.WordBreak ?? CssWordBreak.Normal) == CssWordBreak.BreakAll;

        var lineStart = 0;
        var curW = 0f;
        var maxH = baseFontSize * 1.4f;
        var maxAsc = baseFontSize * 0.8f;
        var lastBreak = default(LaidOutLine);
        var hasMeasuredCluster = false;
        byte prevFlag = 0;

        for (var i = 0; i < clusters.Count; i++)
        {
            var cl = clusters[i];
            if (cl.CodePoint == '\r')
            {
                if (i == lineStart)
                {
                    lineStart = i + 1;
                }
                continue;
            }

            if (cl.CodePoint == '\n')
            {
                lines.Add(new LaidOutLine(lineStart, i - lineStart, curW, maxH, maxAsc));
                lineStart = i + 1;
                curW = 0f;
                maxH = cl.LineHeightLogical;
                maxAsc = cl.AscentLogical;
                lastBreak = default;
                hasMeasuredCluster = false;
                prevFlag = 0;
                continue;
            }

            var flag = flags[i];
            var isSpace = (flag & FlagSpace) != 0;
            var isWide = (flag & FlagWide) != 0;
            var isZeroWidth = (flag & FlagZeroWidth) != 0;
            var isJoiner = (flag & FlagJoiner) != 0;

            var addW = (hasMeasuredCluster && !isZeroWidth ? letterSpacing : 0f) + cl.AdvanceLogical;
            if (hasConstraint && hasMeasuredCluster)
            {
                var prevWasSpace = (prevFlag & FlagSpace) != 0;
                var prevWasWide = (prevFlag & FlagWide) != 0;
                var prevWasJoiner = (prevFlag & FlagJoiner) != 0;
                // Break before a space/ZWSP run or on either side of a wide cluster,
                // unless attached by a zero-width modifier or glued by a ZWJ joiner.
                // Only the prefix [lineStart, i) has been accepted at this point.
                if (!breakAll
                    && !prevWasSpace
                    && !prevWasJoiner
                    && !isJoiner
                    && (!isZeroWidth || isSpace)
                    && (isSpace || isWide || prevWasWide))
                {
                    lastBreak = new LaidOutLine(lineStart, i - lineStart, curW, maxH, maxAsc);
                }

                if (!isSpace && !isZeroWidth && curW + addW > maxWidthLogical + 0.01f)
                {
                    var line = lastBreak.Count > 0
                        ? lastBreak
                        : new LaidOutLine(lineStart, i - lineStart, curW, maxH, maxAsc);
                    lines.Add(line);
                    lineStart += line.Count;
                    while (lineStart < i && ((flags[lineStart] & FlagSpace) != 0 || clusters[lineStart].CodePoint == '\r'))
                    {
                        lineStart++;
                    }

                    curW = 0f;
                    lastBreak = default;
                    hasMeasuredCluster = false;
                    prevFlag = 0;
                    if (lineStart < i)
                    {
                        // Re-measure the unfinished word or joined sequence at the start of the next line.
                        i = lineStart - 1;
                        continue;
                    }
                    addW = cl.AdvanceLogical;
                }
            }

            curW += addW;
            maxH = i == lineStart ? cl.LineHeightLogical : MathF.Max(maxH, cl.LineHeightLogical);
            maxAsc = i == lineStart ? cl.AscentLogical : MathF.Max(maxAsc, cl.AscentLogical);
            if (!isZeroWidth)
            {
                hasMeasuredCluster = true;
            }
            if (!isZeroWidth || isSpace || isJoiner)
            {
                prevFlag = flag;
            }
        }

        if (lineStart <= clusters.Count)
        {
            lines.Add(new LaidOutLine(lineStart, clusters.Count - lineStart, curW, maxH, maxAsc));
        }
    }

    private static float ComputeMinIntrinsicWidth(
        List<StyledGlyphCluster> clusters,
        float letterSpacing,
        CssWordBreak wordBreak,
        CssOverflowWrap overflowWrap)
    {
        if (clusters.Count == 0)
        {
            return 0f;
        }

        if (wordBreak == CssWordBreak.BreakAll || overflowWrap == CssOverflowWrap.Anywhere)
        {
            var maxSingle = 0f;
            for (var i = 0; i < clusters.Count; i++)
            {
                if (clusters[i].AdvanceLogical > maxSingle)
                {
                    maxSingle = clusters[i].AdvanceLogical;
                }
            }
            return maxSingle;
        }

        var maxWord = 0f;
        var curWord = 0f;
        var wordCount = 0;
        for (var i = 0; i < clusters.Count; i++)
        {
            var cp = clusters[i].CodePoint;
            if (cp is '\r' or '\n' || (cp == 0x200B && clusters[i].ShapedLine == 0) || (cp <= 0xFFFF && char.IsWhiteSpace((char)cp)))
            {
                if (curWord > maxWord)
                {
                    maxWord = curWord;
                }
                curWord = 0f;
                wordCount = 0;
                continue;
            }

            if (clusters[i].ShapedLine == 0 && IsZeroWidthFormatCodePoint(cp))
            {
                continue;
            }

            if (FontFallbackResolver.IsCjkOrWideCodePoint(cp) || clusters[i].IsColorGlyph)
            {
                if (curWord > maxWord)
                {
                    maxWord = curWord;
                }
                curWord = 0f;
                wordCount = 0;
                if (clusters[i].AdvanceLogical > maxWord)
                {
                    maxWord = clusters[i].AdvanceLogical;
                }
                continue;
            }

            curWord += (wordCount > 0 ? letterSpacing : 0f) + clusters[i].AdvanceLogical;
            wordCount++;
        }

        if (curWord > maxWord)
        {
            maxWord = curWord;
        }
        return maxWord;
    }

    private static float EstimateFallbackAdvance(int cp, float fontSize)
    {
        if (IsZeroWidthFormatCodePoint(cp))
        {
            return 0f;
        }
        if (FontFallbackResolver.IsEmojiCodePoint(cp) || FontFallbackResolver.IsCjkOrWideCodePoint(cp))
        {
            return fontSize;
        }
        if (cp is ' ' or 'i' or 'l' or 'I' or '.' or ',' or ':' or ';' or '!' or '|' or '\'' or '`' or 't' or 'f' or 'j' or 'r')
        {
            return fontSize * 0.35f;
        }
        if (cp is 'W' or 'M' or 'm' or 'w' or '@' or '%')
        {
            return fontSize * 0.85f;
        }
        return fontSize * 0.6f;
    }

    private static bool HasFollowingMeasuredCluster(
        List<StyledGlyphCluster> clusters,
        int lineStart,
        int lineCount,
        int nextOffset)
    {
        for (var i = nextOffset; i < lineCount; i++)
        {
            var cl = clusters[lineStart + i];
            if (cl.CodePoint is not '\r' and not '\n' && (cl.ShapedLine != 0 || !IsZeroWidthFormatCodePoint(cl.CodePoint)))
            {
                return true;
            }
        }
        return false;
    }

    private static bool IsVariationSelectorOrEnclosingMark(int cp)
        => cp is (>= 0xFE00 and <= 0xFE0F) or (>= 0xE0100 and <= 0xE01EF) or 0x20E3;

    private static bool IsZeroWidthFormatCodePoint(int cp)
        => cp is 0x200B or 0x200D || IsVariationSelectorOrEnclosingMark(cp);

    private static bool IsIgnorableWhitespace(int cp)
        => cp is ' ' or '\t' or '\r' or '\n' or 0xFE0E or 0xFE0F or 0x200D or 0x200B;

    private void InitializeCatalogLocked()
    {
        if (FontOptions.IncludeSystemDefaultFonts)
        {
            var primary = FontOptions.PrimaryFamily;
            _aliasToCoreTextName[primary] = ".AppleSystemUIFont";
            _aliasToCoreTextName[FontRegistryOptions.DefaultMonoFamily] = "Menlo";
            _aliasToCoreTextName[FontRegistryOptions.DefaultCjkFamily] = "PingFang SC";
            _aliasToCoreTextName[FontRegistryOptions.DefaultEmojiFamily] = "Apple Color Emoji";

            RegisterBuiltInSystemAliasLocked(primary, lazy: false, FontScriptCoverage.Latin);
            RegisterBuiltInSystemAliasLocked(FontRegistryOptions.DefaultMonoFamily, lazy: false, FontScriptCoverage.Monospace | FontScriptCoverage.Latin);
            RegisterBuiltInSystemAliasLocked(FontRegistryOptions.DefaultCjkFamily, lazy: FontOptions.LazyLoadCjkFonts, FontScriptCoverage.Cjk | FontScriptCoverage.Latin);
            RegisterBuiltInSystemAliasLocked(FontRegistryOptions.DefaultEmojiFamily, lazy: FontOptions.LazyLoadEmojiFonts, FontScriptCoverage.Emoji);
        }

        if (FontOptions.CustomFonts is { Count: > 0 } custom)
        {
            for (var i = 0; i < custom.Count; i++)
            {
                var reg = custom[i];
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
    }

    private void RegisterBuiltInSystemAliasLocked(string alias, bool lazy, FontScriptCoverage coverage)
    {
        var reg = new FontRegistration(alias, FilePath: null, LazyLoad: lazy, ScriptCoverage: coverage);
        AddCoverageLocked(alias, coverage);
        if (lazy)
        {
            QueueDeferredLocked(reg);
            return;
        }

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

    private bool MaterializeRegistrationLocked(
        FontRegistration reg,
        ref double readMs,
        ref double regMs,
        ref long byteCount)
    {
        if (_registeredKeys.Contains(reg.DeduplicationKey))
        {
            return false;
        }

        var t0 = Stopwatch.GetTimestamp();
        nint descriptor = 0;
        string? parsedInternalFamily = null;

        if (!reg.FontData.IsEmpty)
        {
            var span = reg.FontData.Span;
            byteCount = span.Length;
            _ = TrueTypeFontParser.TryReadFamilyName(span, out parsedInternalFamily);
            var tRead = Stopwatch.GetTimestamp();
            readMs += ElapsedMs(t0, tRead);

            descriptor = CreateDescriptorFromSpan(span);
            regMs += ElapsedMs(tRead, Stopwatch.GetTimestamp());
        }
        else if (reg.StreamFactory is not null)
        {
            using var stream = reg.StreamFactory();
            if (stream is null)
            {
                return false;
            }

            byte[] rented = ArrayPool<byte>.Shared.Rent(65536);
            var total = 0;
            try
            {
                int read;
                while ((read = stream.Read(rented, total, rented.Length - total)) > 0)
                {
                    total += read;
                    if (total == rented.Length)
                    {
                        var grown = ArrayPool<byte>.Shared.Rent(rented.Length * 2);
                        Buffer.BlockCopy(rented, 0, grown, 0, total);
                        ArrayPool<byte>.Shared.Return(rented);
                        rented = grown;
                    }
                }

                byteCount = total;
                if (total >= 12)
                {
                    var span = rented.AsSpan(0, total);
                    _ = TrueTypeFontParser.TryReadFamilyName(span, out parsedInternalFamily);
                    var tRead = Stopwatch.GetTimestamp();
                    readMs += ElapsedMs(t0, tRead);

                    descriptor = CreateDescriptorFromSpan(span);
                    regMs += ElapsedMs(tRead, Stopwatch.GetTimestamp());
                }
            }
            finally
            {
                // Release pooled byte buffer immediately so zero bytes remain on the managed GC / LOH heap.
                ArrayPool<byte>.Shared.Return(rented);
            }
        }
        else if (!string.IsNullOrWhiteSpace(reg.FilePath) && File.Exists(reg.FilePath))
        {
            using var mapped = TrueTypeFontParser.MappedFontBuffer.TryOpen(reg.FilePath);
            if (mapped is not null)
            {
                var span = mapped.AsSpan();
                byteCount = mapped.ByteLength;
                _ = TrueTypeFontParser.TryReadFamilyName(span, out parsedInternalFamily);
                var tRead = Stopwatch.GetTimestamp();
                readMs += ElapsedMs(t0, tRead);

                descriptor = CreateDescriptorFromSpan(span);
                regMs += ElapsedMs(tRead, Stopwatch.GetTimestamp());
            }
        }

        if (descriptor != 0)
        {
            _ownedCustomDescriptors.Add(descriptor);
            AttachCustomDescriptorLocked(reg.FamilyAlias, descriptor, reg.Weight, reg.Style);
            if (!string.IsNullOrWhiteSpace(parsedInternalFamily)
                && !string.Equals(parsedInternalFamily, reg.FamilyAlias, StringComparison.OrdinalIgnoreCase))
            {
                AttachCustomDescriptorLocked(parsedInternalFamily, descriptor, reg.Weight, reg.Style);
                _loadedFamilies.Add(parsedInternalFamily);
            }
        }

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

        return true;
    }

    private static nint CreateDescriptorFromSpan(ReadOnlySpan<byte> fontBytes)
    {
        if (fontBytes.Length < 12)
        {
            return 0;
        }

        fixed (byte* ptr = fontBytes)
        {
            var cfData = CFDataCreate(0, ptr, fontBytes.Length);
            if (cfData == 0)
            {
                return 0;
            }

            try
            {
                return CTFontManagerCreateFontDescriptorFromData(cfData);
            }
            finally
            {
                ReleaseCf(ref cfData);
            }
        }
    }

    private void AttachCustomDescriptorLocked(string family, nint descriptor, int weight, TextFontStyle style)
    {
        if (!_customDescriptorsByFamily.TryGetValue(family, out var list))
        {
            list = [with(2)];
            _customDescriptorsByFamily[family] = list;
        }
        list.Add(new CustomDescriptorEntry(descriptor, weight, style));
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
                || (!string.IsNullOrWhiteSpace(requestedFamily)
                    && string.Equals(requestedFamily, reg.FamilyAlias, StringComparison.OrdinalIgnoreCase));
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
            ClearTypographyCachesLocked(releaseCachedCtFonts: false);
        }

        return materialized;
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

    private void ClearTypographyCachesLocked(bool releaseCachedCtFonts)
    {
        _measureCache.Clear();
        _richMeasureCache.Clear();

        if (releaseCachedCtFonts)
        {
            ClearShapedElementsLocked();
            _fontCache.Clear();
            _cascadeCache.Clear();
            _physicalFontCache.Clear();
            for (var i = 0; i < _ownedCachedFonts.Count; i++)
            {
                var font = _ownedCachedFonts[i];
                ReleaseCf(ref font);
            }
            _ownedCachedFonts.Clear();
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void ReleaseCf(ref nint handle)
    {
        var h = handle;
        if (h != 0)
        {
            handle = 0;
            if (IsApplePlatform())
            {
                CFRelease(h);
            }
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void ReleaseColorSpace(ref nint space)
    {
        var s = space;
        if (s != 0)
        {
            space = 0;
            if (IsApplePlatform())
            {
                CGColorSpaceRelease(s);
            }
        }
    }

    private static double ElapsedMs(long start, long end)
        => (end - start) * 1000.0 / Stopwatch.Frequency;

    // ---- CoreFoundation [LibraryImport] bindings ----
    [LibraryImport(CoreFoundationLib)]
    internal static partial nint CFStringCreateWithCharacters(nint alloc, ushort* chars, nint numChars);

    [LibraryImport(CoreFoundationLib)]
    internal static partial nint CFDataCreate(nint allocator, byte* bytes, nint length);

    [LibraryImport(CoreFoundationLib)]
    internal static partial void CFRelease(nint cf);

    [LibraryImport(CoreFoundationLib)]
    internal static partial nint CFArrayGetCount(nint theArray);

    [LibraryImport(CoreFoundationLib)]
    internal static partial nint CFArrayGetValueAtIndex(nint theArray, nint idx);

    // ---- CoreGraphics [LibraryImport] bindings ----
    [LibraryImport(CoreGraphicsLib)]
    internal static partial nint CGColorSpaceCreateDeviceGray();

    [LibraryImport(CoreGraphicsLib)]
    internal static partial nint CGColorSpaceCreateDeviceRGB();

    [LibraryImport(CoreGraphicsLib)]
    internal static partial nint CGBitmapContextCreate(
        void* data,
        nuint width,
        nuint height,
        nuint bitsPerComponent,
        nuint bytesPerRow,
        nint space,
        uint bitmapInfo);

    [LibraryImport(CoreGraphicsLib)]
    internal static partial void CGContextSetGrayFillColor(nint c, double gray, double alpha);

    [LibraryImport(CoreGraphicsLib)]
    internal static partial void CGContextSetRGBFillColor(nint c, double red, double green, double blue, double alpha);

    [LibraryImport(CoreGraphicsLib)]
    internal static partial void CGContextSetShouldAntialias(nint c, byte shouldAntialias);

    [LibraryImport(CoreGraphicsLib)]
    internal static partial void CGContextSetAllowsAntialiasing(nint c, byte allowsAntialiasing);

    [LibraryImport(CoreGraphicsLib)]
    internal static partial void CGContextSetShouldSmoothFonts(nint c, byte shouldSmoothFonts);

    [LibraryImport(CoreGraphicsLib)]
    internal static partial void CGContextClearRect(nint c, CGRect rect);

    [LibraryImport(CoreGraphicsLib)]
    internal static partial void CGContextRelease(nint c);

    [LibraryImport(CoreGraphicsLib)]
    internal static partial void CGColorSpaceRelease(nint space);

    // ---- CoreText [LibraryImport] bindings ----
    [LibraryImport(CoreTextLib)]
    internal static partial nint CTFontCreateUIFontForLanguage(uint uiType, double size, nint language);

    [LibraryImport(CoreTextLib)]
    internal static partial nint CTFontCreateWithName(nint name, double size, nint matrix);

    [LibraryImport(CoreTextLib)]
    internal static partial nint CTFontCreateCopyWithAttributes(nint font, double size, nint matrix, nint attributes);

    [LibraryImport(CoreTextLib)]
    internal static partial nint CTFontCreateCopyWithSymbolicTraits(
        nint font,
        double size,
        nint matrix,
        uint symTraitValue,
        uint symTraitMask);

    [LibraryImport(CoreTextLib)]
    internal static partial nint CTFontCreateForString(nint currentFont, nint str, CFRange range);

    [LibraryImport(CoreTextLib)]
    internal static partial nint CTFontManagerCreateFontDescriptorFromData(nint data);

    [LibraryImport(CoreTextLib)]
    internal static partial nint CTFontCreateWithFontDescriptor(nint descriptor, double size, nint matrix);

    [LibraryImport(CoreTextLib)]
    internal static partial double CTFontGetAscent(nint font);

    [LibraryImport(CoreTextLib)]
    internal static partial double CTFontGetDescent(nint font);

    [LibraryImport(CoreTextLib)]
    internal static partial double CTFontGetLeading(nint font);

    [LibraryImport(CoreTextLib)]
    internal static partial uint CTFontGetSymbolicTraits(nint font);

    [LibraryImport(CoreTextLib)]
    internal static partial byte CTFontGetGlyphsForCharacters(nint font, ushort* characters, ushort* glyphs, nint count);

    [LibraryImport(CoreTextLib)]
    internal static partial double CTFontGetAdvancesForGlyphs(
        nint font,
        uint orientation,
        ushort* glyphs,
        CGSize* advances,
        nint count);

    [LibraryImport(CoreTextLib)]
    internal static partial CGRect CTFontGetBoundingRectsForGlyphs(
        nint font,
        uint orientation,
        ushort* glyphs,
        CGRect* boundingRects,
        nint count);

    [LibraryImport(CoreTextLib)]
    internal static partial void CTFontDrawGlyphs(
        nint font,
        ushort* glyphs,
        CGPoint* positions,
        nuint count,
        nint context);
}
