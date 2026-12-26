using System.Buffers;
using System.Diagnostics;
using WowUI.Layout;
using WowUI.Rendering.Abstractions;
using WowUI.Style;

namespace WowUI.Rendering.Gpu;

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
/// Pure C# zero-dependency typography engine backed by <see cref="TrueTypeFontParser"/> and
/// <see cref="EstimatedTextMeasurer"/> / <see cref="EstimatedTextCaretMeasurer"/>.
/// Powers Linux, Android, macOS/iOS, and deterministic headless testing without external native libraries.
/// </summary>
internal sealed class ManagedFallbackTextEngine : IGpuTextEngine, ITextMeasurer
{
    private const int MaxMeasureCacheEntries = 2048;
    private const int MaxGlyphBearingCacheEntries = 8192;

    private static readonly string[] s_macOsSansPrimary =
    [
        "/System/Library/Fonts/SFNS.ttf",
        "/System/Library/Fonts/SFNSDisplay.ttf",
        "/System/Library/Fonts/HelveticaNeue.ttc",
        "/System/Library/Fonts/Helvetica.ttc",
        "/Library/Fonts/Arial.ttf",
        "/System/Library/Fonts/Supplemental/Arial.ttf"
    ];

    private static readonly string[] s_macOsMono =
    [
        "/System/Library/Fonts/SFNSMono.ttf",
        "/System/Library/Fonts/Menlo.ttc",
        "/System/Library/Fonts/Monaco.ttf",
        "/Library/Fonts/Courier New.ttf"
    ];

    private static readonly string[] s_macOsCjk =
    [
        "/System/Library/Fonts/PingFang.ttc",
        "/System/Library/Fonts/STHeiti Medium.ttc",
        "/System/Library/Fonts/Hiragino Sans GB.ttc",
        "/System/Library/Fonts/Supplemental/Songti.ttc"
    ];

    private static readonly string[] s_macOsEmoji =
    [
        "/System/Library/Fonts/Apple Color Emoji.ttc"
    ];

    private static readonly string[] s_iosSansPrimary =
    [
        "/System/Library/Fonts/CoreUI/SFUI.ttf",
        "/System/Library/Fonts/Core/SFUI.ttf",
        "/System/Library/Fonts/Core/SFNS.ttf",
        "/System/Library/Fonts/Core/HelveticaNeue.ttc",
        "/System/Library/Fonts/SFNS.ttf",
        "/System/Library/Fonts/HelveticaNeue.ttc"
    ];

    private static readonly string[] s_iosMono =
    [
        "/System/Library/Fonts/Core/Menlo.ttc",
        "/System/Library/Fonts/Core/Courier.ttc",
        "/System/Library/Fonts/SFNSMono.ttf",
        "/System/Library/Fonts/Menlo.ttc"
    ];

    private static readonly string[] s_iosCjk =
    [
        "/System/Library/Fonts/LanguageSupport/PingFang.ttc",
        "/System/Library/Fonts/Core/PingFang.ttc",
        "/System/Library/Fonts/PingFang.ttc"
    ];

    private static readonly string[] s_iosEmoji =
    [
        "/System/Library/Fonts/Core/AppleColorEmoji@2x.ttc",
        "/System/Library/Fonts/Core/AppleColorEmoji.ttc",
        "/System/Library/Fonts/Apple Color Emoji.ttc"
    ];

    private static readonly string[] s_linuxSansPrimary =
    [
        "/usr/share/fonts/truetype/noto/NotoSans-Regular.ttf",
        "/usr/share/fonts/noto/NotoSans-Regular.ttf",
        "/usr/share/fonts/truetype/dejavu/DejaVuSans.ttf",
        "/usr/share/fonts/TTF/DejaVuSans.ttf",
        "/usr/share/fonts/dejavu/DejaVuSans.ttf",
        "/usr/share/fonts/truetype/liberation/LiberationSans-Regular.ttf"
    ];

    private static readonly string[] s_linuxMono =
    [
        "/usr/share/fonts/truetype/dejavu/DejaVuSansMono.ttf",
        "/usr/share/fonts/TTF/DejaVuSansMono.ttf",
        "/usr/share/fonts/truetype/noto/NotoSansMono-Regular.ttf",
        "/usr/share/fonts/truetype/liberation/LiberationMono-Regular.ttf"
    ];

    private static readonly string[] s_linuxCjk =
    [
        "/usr/share/fonts/opentype/noto/NotoSansCJK-Regular.ttc",
        "/usr/share/fonts/noto-cjk/NotoSansCJK-Regular.ttc",
        "/usr/share/fonts/truetype/noto/NotoSansCJK-Regular.ttc",
        "/usr/share/fonts/TTF/NotoSansCJK-Regular.ttc",
        "/usr/share/fonts/google-noto-cjk/NotoSansCJK-Regular.ttc",
        "/usr/share/fonts/truetype/wqy/wqy-zenhei.ttc",
        "/usr/share/fonts/truetype/droid/DroidSansFallbackFull.ttf"
    ];

    private static readonly string[] s_linuxEmoji =
    [
        "/usr/share/fonts/truetype/noto/NotoColorEmoji.ttf",
        "/usr/share/fonts/noto/NotoColorEmoji.ttf",
        "/usr/share/fonts/google-noto-emoji-fonts/NotoColorEmoji.ttf",
        "/usr/share/fonts/noto-emoji/NotoColorEmoji.ttf",
        "/usr/share/fonts/TTF/NotoColorEmoji.ttf"
    ];

    private static readonly string[] s_androidSansPrimary =
    [
        "/system/fonts/Roboto-Regular.ttf",
        "/system/fonts/RobotoStatic-Regular.ttf",
        "/system/fonts/DroidSans.ttf",
        "/system/fonts/NotoSans-Regular.ttf"
    ];

    private static readonly string[] s_androidMono =
    [
        "/system/fonts/DroidSansMono.ttf",
        "/system/fonts/RobotoMono-Regular.ttf",
        "/system/fonts/CutiveMono.ttf"
    ];

    private static readonly string[] s_androidCjk =
    [
        "/system/fonts/NotoSansCJK-Regular.ttc",
        "/system/fonts/NotoSansSC-Regular.otf",
        "/system/fonts/DroidSansFallback.ttf"
    ];

    private static readonly string[] s_androidEmoji =
    [
        "/system/fonts/NotoColorEmoji.ttf"
    ];

    private readonly Lock _lock = new();
    private readonly FontRegistryOptions _options;
    private readonly bool _isHeadless;
    private readonly HashSet<string> _registeredKeys = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _loadedFamilies = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, FontScriptCoverage> _familyCoverage = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, List<LoadedFaceEntry>> _facesByFamily = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<TrueTypeFontFace> _ownedFaces = new();
    private readonly List<FontRegistration> _deferred = new();
    private readonly Dictionary<MeasureCacheKey, TextMetrics> _measureCache = new();
    private readonly Dictionary<RichMeasureCacheKey, RichTextMetrics> _richMeasureCache = new();
    private readonly Dictionary<ulong, CachedGlyphBearing> _glyphBearings = new();

    private uint _nextFaceId;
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

    private readonly record struct LoadedFaceEntry(TrueTypeFontFace Face, int Weight, TextFontStyle Style);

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
        CssOverflowWrap OverflowWrap);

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
        int LetterSpacingQuarterPx,
        CssWordBreak WordBreak,
        CssOverflowWrap OverflowWrap);

    private readonly record struct StyledCharCluster(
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
        TrueTypeFontFace? Face,
        ushort GlyphIndex);

    private readonly record struct LaidOutLine(int StartCluster, int Count, float WidthLogical, float HeightLogical, float BaselineLogical);

    public ManagedFallbackTextEngine(FontRegistryOptions? options, bool isHeadless)
    {
        _options = options ?? FontRegistryOptions.Default;
        _isHeadless = isHeadless;
        InitializeCatalog();
    }

    public FontRegistryOptions FontOptions => _options;

    bool ITextMeasurer.IsNativeBacked
    {
        get
        {
            lock (_lock)
            {
                return _ownedFaces.Count > 0;
            }
        }
    }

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
            var t0 = Stopwatch.GetTimestamp();
            var ok = MaterializeRegistrationLocked(registration, isStartup: false, out var bytes);
            if (ok)
            {
                _lazyLoadMs += ElapsedMs(t0, Stopwatch.GetTimestamp());
                _lazyBytesLoaded += bytes;
                _lazyFontsLoaded++;
                ClearCachesLocked();
            }
            return ok;
        }
    }

    public bool EnsureCjkFontsLoaded()
    {
        lock (_lock)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            var loaded = EnsureFontsForTextLocked(ReadOnlySpan<char>.Empty, forceCjk: true, forceEmoji: false);
            return loaded || _isCjkLoaded;
        }
    }

    public bool EnsureEmojiFontsLoaded()
    {
        lock (_lock)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            var loaded = EnsureFontsForTextLocked(ReadOnlySpan<char>.Empty, forceCjk: false, forceEmoji: true);
            return loaded || _isEmojiLoaded;
        }
    }

    public TextMetrics MeasureText(in TextMeasureRequest request)
    {
        var fontSize = request.FontSize > 0f ? request.FontSize : 14f;
        var text = request.Text ?? string.Empty;
        var family = string.IsNullOrWhiteSpace(request.FontFamily)
            ? _options.PrimaryFamily
            : FontFallbackResolver.NormalizeFamilyName(request.FontFamily, _options.PrimaryFamily);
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
            request.OverflowWrap);

        lock (_lock)
        {
            if (text.Length > 0)
            {
                _ = EnsureFontsForTextLocked(text.AsSpan(), forceCjk: false, forceEmoji: false, family);
            }

            if (_measureCache.TryGetValue(cacheKey, out var cached))
            {
                return cached;
            }

            var primaryFace = ResolveFaceLocked(family, request.FontWeight, TextFontStyle.Normal);
            TextMetrics result;
            if (primaryFace is null)
            {
                result = EstimatedTextMeasurer.Instance.Measure(in request);
            }
            else
            {
                result = MeasureWithTrueTypeLocked(in request, text, fontSize, family, primaryFace);
            }

            if (_measureCache.Count >= MaxMeasureCacheEntries)
            {
                _measureCache.Clear();
            }
            _measureCache[cacheKey] = result;
            return result;
        }
    }

    public RichTextMetrics MeasureRichText(string? plainText, float defaultFontSize, float maxWidth, TextParagraphStyle? style)
    {
        var hasSpans = style?.Spans is { Count: > 0 };
        var effectiveText = plainText ?? string.Empty;
        var baseSize = defaultFontSize > 0f ? defaultFontSize : 14f;

        lock (_lock)
        {
            if (hasSpans)
            {
                var spans = style!.Spans!;
                for (var i = 0; i < spans.Count; i++)
                {
                    if (!string.IsNullOrEmpty(spans[i].Text))
                    {
                        _ = EnsureFontsForTextLocked(spans[i].Text.AsSpan(), forceCjk: false, forceEmoji: false, spans[i].FontFamily);
                    }
                }
                return TextBaselineAligner.EstimateRichText(plainText, baseSize, maxWidth, style, this);
            }

            if (effectiveText.Length > 0)
            {
                _ = EnsureFontsForTextLocked(effectiveText.AsSpan(), forceCjk: false, forceEmoji: false, style?.FontFamily);
            }

            var hasMaxWidth = float.IsFinite(maxWidth) && maxWidth > 0f;
            var cacheKey = new RichMeasureCacheKey(
                effectiveText,
                (int)MathF.Round(baseSize * 4f),
                hasMaxWidth ? (int)MathF.Round(maxWidth * 4f) : -1,
                style?.FontWeight ?? 400,
                style?.FontStyle ?? TextFontStyle.Normal,
                (int)MathF.Round((style?.LineHeight ?? 0f) * 1000f),
                style?.MaxLines ?? 0u,
                style?.Ellipsis ?? string.Empty,
                style?.FontFamily ?? _options.PrimaryFamily,
                (int)MathF.Round((style?.LetterSpacing ?? 0f) * 4f),
                style?.WordBreak ?? CssWordBreak.Normal,
                style?.OverflowWrap ?? CssOverflowWrap.Normal);

            if (_richMeasureCache.TryGetValue(cacheKey, out var cached))
            {
                return cached;
            }

            var measured = TextBaselineAligner.EstimateRichText(effectiveText, baseSize, maxWidth, style, this);
            if (_richMeasureCache.Count >= MaxMeasureCacheEntries)
            {
                _richMeasureCache.Clear();
            }
            _richMeasureCache[cacheKey] = measured;
            return measured;
        }
    }

    public TextCaretGeometry MeasureCaret(string text, int utf16CaretIndex, float fontSize, float maxWidth, TextParagraphStyle? style)
        => EstimatedTextCaretMeasurer.MeasureCaret(text, utf16CaretIndex, fontSize, maxWidth, style, this);

    public int MeasureSelectionRects(
        string text,
        int utf16Start,
        int utf16End,
        float fontSize,
        float maxWidth,
        TextParagraphStyle? style,
        Span<LayoutRect> destination)
        => EstimatedTextCaretMeasurer.MeasureSelectionRects(text, utf16Start, utf16End, fontSize, maxWidth, style, destination, this);

    public int HitTestCaretIndex(string text, float x, float y, float fontSize, float maxWidth, TextParagraphStyle? style)
        => EstimatedTextCaretMeasurer.HitTestCaretIndex(text, x, y, fontSize, maxWidth, style, this);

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

        var scale = MathF.Max(0.25f, scaleFactor);
        var baseSize = defaultFontSizeLogical > 0f ? defaultFontSizeLogical : 14f;
        var hasSpans = style?.Spans is { Count: > 0 };
        if (!hasSpans && string.IsNullOrEmpty(text))
        {
            return;
        }

        lock (_lock)
        {
            if (_disposed)
            {
                return;
            }

            var clusters = new List<StyledCharCluster>(Math.Max(16, text?.Length ?? 16));
            BuildStyledClustersLocked(text ?? string.Empty, baseSize, defaultColorRgba, style, clusters);
            if (clusters.Count == 0)
            {
                return;
            }

            var maxWidthLogical = drawBoxPhys.Width > 0f && float.IsFinite(drawBoxPhys.Width)
                ? drawBoxPhys.Width / scale
                : float.PositiveInfinity;
            var lines = BuildWrappedClusterLines(clusters, baseSize, maxWidthLogical, style);
            if (lines.Count == 0)
            {
                return;
            }

            var maxLines = style?.MaxLines ?? 0u;
            var visibleLines = maxLines > 0u && lines.Count > (int)maxLines ? (int)maxLines : lines.Count;
            var totalParaHeightLogical = 0f;
            for (var i = 0; i < visibleLines; i++)
            {
                totalParaHeightLogical += lines[i].HeightLogical;
            }

            var firstBaselineLogical = lines[0].BaselineLogical;
            var firstIdeoLogical = MathF.Min(lines[0].HeightLogical, firstBaselineLogical + baseSize * 0.12f);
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
                var lineBaselinePhys = curLineTopPhys + line.BaselineLogical * scale;
                var lineLeftPhys = drawBoxPhys.X + EstimatedTextCaretMeasurer.ComputeAlignedLineLeft(
                    lineWidthPhys,
                    drawBoxPhys.Width,
                    align);

                var curXPhys = lineLeftPhys;
                for (var k = 0; k < line.Count; k++)
                {
                    var cl = clusters[line.StartCluster + k];
                    if (cl.CodePoint is '\r' or '\n')
                    {
                        continue;
                    }

                    var advPhys = cl.AdvanceLogical * scale + (k + 1 < line.Count ? letterSpacingPhys : 0f);
                    if ((cl.BackgroundRgba >> 24) != 0u && advPhys > 0f)
                    {
                        outputDecorations.Add(new PositionedDecorationRect(
                            curXPhys,
                            curLineTopPhys,
                            advPhys,
                            lineHeightPhys,
                            cl.BackgroundRgba));
                    }

                    if (!IsIgnorableWhitespace(cl.CodePoint) && (cl.ColorRgba >> 24) != 0u)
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
                                lineBaselinePhys - fontSizePhys * 0.30f,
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
            ClearCachesLocked();
            _glyphBearings.Clear();
            _glyphBearings.TrimExcess();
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
            ClearCachesLocked();
            _glyphBearings.Clear();
            _facesByFamily.Clear();
            for (var i = 0; i < _ownedFaces.Count; i++)
            {
                _ownedFaces[i].Dispose();
            }
            _ownedFaces.Clear();
        }
    }

    private void EmitClusterGlyphLocked(
        in StyledCharCluster cl,
        float originPhysX,
        float baselinePhysY,
        float scale,
        IGpuGlyphAtlasSink atlas,
        List<PositionedGlyphQuad> outputGlyphs)
    {
        var fontSizePhys = MathF.Max(1f, cl.FontSizeLogical * scale);
        var sizeQuarterPx = (uint)Math.Clamp((int)MathF.Round(fontSizePhys * 4f), 4, 4095);
        var isColorGlyph = cl.Face is not null && cl.GlyphIndex != 0 && cl.Face.HasColorGlyph(cl.GlyphIndex);
        var intX = (int)MathF.Floor(originPhysX);
        var fracX = originPhysX - intX;
        var subBin = isColorGlyph ? 0u : (uint)(((int)(fracX * 4f)) & 3);
        var intY = (int)MathF.Round(baselinePhysY);

        var faceId = cl.Face?.FaceId ?? 0u;
        var glyphOrCp = cl.Face is not null && cl.GlyphIndex != 0 ? cl.GlyphIndex : (uint)cl.CodePoint;
        var cacheKey = ((ulong)faceId << 44)
            | (((ulong)glyphOrCp & 0x1FFFFFu) << 23)
            | ((ulong)sizeQuarterPx << 4)
            | ((isColorGlyph ? 1UL : 0UL) << 3)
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

        if (_glyphBearings.TryGetValue(cacheKey, out var emptyCheck) && emptyCheck.IsEmpty)
        {
            return;
        }

        if (_glyphBearings.Count >= MaxGlyphBearingCacheEntries)
        {
            _glyphBearings.Clear();
        }

        if (isColorGlyph
            && cl.Face!.TryRasterizeColorGlyph(
                cl.GlyphIndex,
                fontSizePhys,
                cl.ColorRgba,
                out var premulRgbaPixels,
                out var colW,
                out var colH,
                out var colBearingX,
                out var colBearingY,
                out _))
        {
            if (colW <= 0 || colH <= 0 || premulRgbaPixels.Length == 0)
            {
                _glyphBearings[cacheKey] = new CachedGlyphBearing(0, 0, IsEmpty: true);
                return;
            }

            var colLeft = (int)MathF.Round(colBearingX);
            var colTop = (int)MathF.Round(colBearingY);
            if (atlas.TryInsertColorGlyph(cacheKey, colW, colH, premulRgbaPixels, out var insertedColor))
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

        if (cl.Face is not null
            && cl.GlyphIndex != 0
            && cl.Face.TryRasterizeGlyph(
                cl.GlyphIndex,
                fontSizePhys,
                subBin * 0.25f,
                out var alphaPixels,
                out var bmpW,
                out var bmpH,
                out var bearingLeft,
                out var bearingTop))
        {
            if (bmpW <= 0 || bmpH <= 0 || alphaPixels.Length == 0)
            {
                _glyphBearings[cacheKey] = new CachedGlyphBearing(0, 0, IsEmpty: true);
                return;
            }

            if (atlas.TryInsertAlphaGlyph(cacheKey, bmpW, bmpH, alphaPixels, out var inserted))
            {
                _glyphBearings[cacheKey] = new CachedGlyphBearing((short)bearingLeft, (short)bearingTop, IsEmpty: false);
                outputGlyphs.Add(new PositionedGlyphQuad(
                    intX + bearingLeft,
                    intY + bearingTop,
                    inserted.PixelWidth,
                    inserted.PixelHeight,
                    inserted.U0,
                    inserted.V0,
                    inserted.U1,
                    inserted.V1,
                    cl.ColorRgba,
                    IsColorGlyph: false));
            }
            return;
        }

        // Fallback procedural glyph block when running headless or in minimal containers without .ttf files
        var synthW = Math.Clamp((int)MathF.Round(MathF.Max(2f, cl.AdvanceLogical * scale - 1f)), 2, 64);
        var synthH = Math.Clamp((int)MathF.Round(fontSizePhys * 0.72f), 2, 64);
        var synthBearingLeft = 1;
        var synthBearingTop = -synthH;
        var synthPixels = new byte[synthW * synthH];
        Array.Fill(synthPixels, (byte)210);

        if (atlas.TryInsertAlphaGlyph(cacheKey, synthW, synthH, synthPixels, out var synthRegion))
        {
            _glyphBearings[cacheKey] = new CachedGlyphBearing((short)synthBearingLeft, (short)synthBearingTop, IsEmpty: false);
            outputGlyphs.Add(new PositionedGlyphQuad(
                intX + synthBearingLeft,
                intY + synthBearingTop,
                synthRegion.PixelWidth,
                synthRegion.PixelHeight,
                synthRegion.U0,
                synthRegion.V0,
                synthRegion.U1,
                synthRegion.V1,
                cl.ColorRgba,
                IsColorGlyph: false));
        }
    }

    private void BuildStyledClustersLocked(
        string plainText,
        float defaultFontSize,
        uint defaultColorRgba,
        TextParagraphStyle? style,
        List<StyledCharCluster> destination)
    {
        var baseWeight = style is { FontWeight: > 0 } ? style.FontWeight : 400;
        var baseFontStyle = style?.FontStyle ?? TextFontStyle.Normal;
        var baseLineHeight = style?.LineHeight ?? 0f;
        var baseFamily = style?.FontFamily ?? _options.PrimaryFamily;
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
        List<StyledCharCluster> destination)
    {
        if (string.IsNullOrEmpty(runText))
        {
            return;
        }

        _ = EnsureFontsForTextLocked(runText.AsSpan(), forceCjk: false, forceEmoji: false, requestedFamily);
        var chain = FontFallbackResolver.BuildFallbackChain(
            requestedFamily,
            explicitFallbackChain,
            _options.DefaultFallbackChain,
            _options.PrimaryFamily);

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
            }
            else
            {
                cp = c0;
                step = 1;
            }

            TrueTypeFontFace? matchedFace = null;
            ushort glyphIndex = 0;
            var resolvedFamily = chain[0];

            for (var f = 0; f < chain.Count; f++)
            {
                var candidate = ResolveFaceLocked(chain[f], weight, fontStyle);
                if (candidate is null)
                {
                    continue;
                }

                var gid = candidate.MapCodePointToGlyphIndex(cp);
                if (gid != 0)
                {
                    matchedFace = candidate;
                    glyphIndex = gid;
                    resolvedFamily = chain[f];
                    break;
                }

                matchedFace ??= candidate;
            }

            float advance;
            float lineH;
            float ascent;
            if (cp is '\r' or '\n')
            {
                advance = 0f;
            }
            else if (matchedFace is not null && glyphIndex != 0)
            {
                advance = matchedFace.GetGlyphAdvancePx(glyphIndex, fontSize);
            }
            else
            {
                advance = EstimateFallbackCodePointAdvance(cp, fontSize);
            }

            if (matchedFace is not null)
            {
                var (asc, desc, gap) = matchedFace.GetVerticalMetricsPx(fontSize);
                var naturalH = asc + desc + gap;
                lineH = lineHeightMultiplier > 0f ? fontSize * lineHeightMultiplier : MathF.Max(fontSize * 1.15f, naturalH);
                ascent = lineHeightMultiplier > 0f ? asc + (lineH - naturalH) * 0.5f : asc;
            }
            else
            {
                lineH = lineHeightMultiplier > 0f ? fontSize * lineHeightMultiplier : fontSize * 1.4f;
                ascent = fontSize * 0.8f;
            }

            destination.Add(new StyledCharCluster(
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
                lineH,
                ascent,
                matchedFace,
                glyphIndex));

            idx += step;
        }
    }

    private static List<LaidOutLine> BuildWrappedClusterLines(
        List<StyledCharCluster> clusters,
        float baseFontSize,
        float maxWidthLogical,
        TextParagraphStyle? style)
    {
        var lines = new List<LaidOutLine>(4);
        var hasConstraint = float.IsFinite(maxWidthLogical) && maxWidthLogical > 0f;
        var letterSpacing = style?.LetterSpacing ?? 0f;
        var breakAll = (style?.WordBreak ?? CssWordBreak.Normal) == CssWordBreak.BreakAll;

        var lineStart = 0;
        var curW = 0f;
        var maxH = baseFontSize * 1.4f;
        var maxAsc = baseFontSize * 0.8f;
        var lastBreakCluster = -1;
        var widthAtLastBreak = 0f;

        for (var i = 0; i < clusters.Count; i++)
        {
            var cl = clusters[i];
            if (cl.CodePoint == '\r')
            {
                continue;
            }

            if (cl.CodePoint == '\n')
            {
                lines.Add(new LaidOutLine(lineStart, i - lineStart, curW, maxH, maxAsc));
                lineStart = i + 1;
                curW = 0f;
                maxH = cl.LineHeightLogical;
                maxAsc = cl.AscentLogical;
                lastBreakCluster = -1;
                continue;
            }

            if (i == lineStart)
            {
                maxH = cl.LineHeightLogical;
                maxAsc = cl.AscentLogical;
            }
            else
            {
                if (cl.LineHeightLogical > maxH) maxH = cl.LineHeightLogical;
                if (cl.AscentLogical > maxAsc) maxAsc = cl.AscentLogical;
            }

            var isSpace = cl.CodePoint <= 0xFFFF && char.IsWhiteSpace((char)cl.CodePoint);
            var isWide = cl.CodePoint <= 0xFFFF && FontFallbackResolver.IsCjkOrWideChar((char)cl.CodePoint);
            if (isSpace || isWide)
            {
                lastBreakCluster = i;
                widthAtLastBreak = curW;
            }

            var addW = (i > lineStart ? letterSpacing : 0f) + cl.AdvanceLogical;
            if (hasConstraint && i > lineStart && curW + addW > maxWidthLogical + 0.01f && !isSpace)
            {
                if (!breakAll && lastBreakCluster >= lineStart)
                {
                    var count = lastBreakCluster - lineStart + (char.IsWhiteSpace((char)clusters[lastBreakCluster].CodePoint) ? 0 : 1);
                    if (count <= 0)
                    {
                        count = i - lineStart;
                        lines.Add(new LaidOutLine(lineStart, count, curW, maxH, maxAsc));
                        lineStart = i;
                    }
                    else
                    {
                        var lineW = char.IsWhiteSpace((char)clusters[lastBreakCluster].CodePoint)
                            ? widthAtLastBreak
                            : widthAtLastBreak + clusters[lastBreakCluster].AdvanceLogical;
                        lines.Add(new LaidOutLine(lineStart, count, lineW, maxH, maxAsc));
                        lineStart = lineStart + count;
                        while (lineStart < i && clusters[lineStart].CodePoint <= 0xFFFF && char.IsWhiteSpace((char)clusters[lineStart].CodePoint))
                        {
                            lineStart++;
                        }
                    }

                    // Recompute current accumulated width from lineStart..i
                    curW = 0f;
                    maxH = clusters[lineStart].LineHeightLogical;
                    maxAsc = clusters[lineStart].AscentLogical;
                    for (var r = lineStart; r <= i; r++)
                    {
                        curW += (r > lineStart ? letterSpacing : 0f) + clusters[r].AdvanceLogical;
                        if (clusters[r].LineHeightLogical > maxH) maxH = clusters[r].LineHeightLogical;
                        if (clusters[r].AscentLogical > maxAsc) maxAsc = clusters[r].AscentLogical;
                    }
                    lastBreakCluster = -1;
                }
                else
                {
                    lines.Add(new LaidOutLine(lineStart, i - lineStart, curW, maxH, maxAsc));
                    lineStart = i;
                    curW = cl.AdvanceLogical;
                    maxH = cl.LineHeightLogical;
                    maxAsc = cl.AscentLogical;
                    lastBreakCluster = -1;
                }
            }
            else
            {
                curW += addW;
            }
        }

        if (lineStart <= clusters.Count)
        {
            lines.Add(new LaidOutLine(lineStart, clusters.Count - lineStart, curW, maxH, maxAsc));
        }

        return lines;
    }

    private TextMetrics MeasureWithTrueTypeLocked(
        in TextMeasureRequest request,
        string text,
        float fontSize,
        string family,
        TrueTypeFontFace primaryFace)
    {
        var (asc, desc, gap) = primaryFace.GetVerticalMetricsPx(fontSize);
        var naturalLineH = asc + desc + gap;
        var lineHeight = request.LineHeight > 0f
            ? fontSize * request.LineHeight
            : MathF.Max(fontSize * 1.15f, naturalLineH);
        var baseline = request.LineHeight > 0f
            ? asc + (lineHeight - naturalLineH) * 0.5f
            : asc;

        if (string.IsNullOrEmpty(text))
        {
            return new TextMetrics(0f, lineHeight, baseline, 1, 0f, 0f);
        }

        var clusters = new List<StyledCharCluster>(text.Length);
        AppendTextRunClustersLocked(
            text,
            0,
            fontSize,
            request.FontWeight,
            TextFontStyle.Normal,
            family,
            explicitFallbackChain: null,
            0xFFFF_FFFFu,
            0u,
            TextDecorations.None,
            0u,
            request.LineHeight,
            clusters);

        var style = new TextParagraphStyle
        {
            FontWeight = request.FontWeight,
            LineHeight = request.LineHeight,
            FontFamily = family,
            LetterSpacing = request.LetterSpacing,
            WordBreak = request.WordBreak,
            OverflowWrap = request.OverflowWrap
        };

        var unwrappedLines = BuildWrappedClusterLines(clusters, fontSize, float.PositiveInfinity, style);
        var maxIntrinsic = 0f;
        for (var i = 0; i < unwrappedLines.Count; i++)
        {
            if (unwrappedLines[i].WidthLogical > maxIntrinsic)
            {
                maxIntrinsic = unwrappedLines[i].WidthLogical;
            }
        }

        var minIntrinsic = ComputeMinIntrinsicWidth(clusters, fontSize, request.LetterSpacing, request.WordBreak, request.OverflowWrap);
        var hasMaxWidth = float.IsFinite(request.MaxWidth) && request.MaxWidth > 0f;
        if (!hasMaxWidth)
        {
            var lineCount = Math.Max(1, unwrappedLines.Count);
            return new TextMetrics(maxIntrinsic, lineCount * lineHeight, baseline, lineCount, minIntrinsic, maxIntrinsic);
        }

        var wrappedLines = BuildWrappedClusterLines(clusters, fontSize, request.MaxWidth, style);
        var longestWrapped = 0f;
        for (var i = 0; i < wrappedLines.Count; i++)
        {
            if (wrappedLines[i].WidthLogical > longestWrapped)
            {
                longestWrapped = wrappedLines[i].WidthLogical;
            }
        }

        var totalLines = Math.Max(1, wrappedLines.Count);
        return new TextMetrics(longestWrapped, totalLines * lineHeight, baseline, totalLines, minIntrinsic, maxIntrinsic);
    }

    private static float ComputeMinIntrinsicWidth(
        List<StyledCharCluster> clusters,
        float fontSize,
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
            if (cp is '\r' or '\n' || (cp <= 0xFFFF && char.IsWhiteSpace((char)cp)))
            {
                if (curWord > maxWord) maxWord = curWord;
                curWord = 0f;
                wordCount = 0;
                continue;
            }

            if (cp <= 0xFFFF && FontFallbackResolver.IsCjkOrWideChar((char)cp))
            {
                if (curWord > maxWord) maxWord = curWord;
                curWord = 0f;
                wordCount = 0;
                if (clusters[i].AdvanceLogical > maxWord) maxWord = clusters[i].AdvanceLogical;
                continue;
            }

            curWord += (wordCount > 0 ? letterSpacing : 0f) + clusters[i].AdvanceLogical;
            wordCount++;
        }

        if (curWord > maxWord)
        {
            maxWord = curWord;
        }
        _ = fontSize;
        return maxWord;
    }

    private static float EstimateFallbackCodePointAdvance(int cp, float fontSize)
    {
        if (cp is 0xFE0E or 0xFE0F or 0x200D)
        {
            return 0f;
        }
        if (FontFallbackResolver.IsEmojiCodePoint(cp) || (cp >= 0x2E80 && cp <= 0xFFEF) || (cp >= 0x20000 && cp <= 0x3FFFF))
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

    private static bool IsIgnorableWhitespace(int cp)
        => cp is ' ' or '\t' or '\r' or '\n' or 0xFE0E or 0xFE0F or 0x200D or 0x200B;

    private TrueTypeFontFace? ResolveFaceLocked(string family, int weight, TextFontStyle style)
    {
        if (!family.Contains(','))
        {
            return ResolveSingleFaceLocked(family, weight, style);
        }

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

            var resolved = ResolveSingleFaceLocked(trimmed.ToString(), weight, style);
            if (resolved is not null)
            {
                return resolved;
            }
        }

        return null;
    }

    private TrueTypeFontFace? ResolveSingleFaceLocked(string family, int weight, TextFontStyle style)
    {
        var normalized = FontFallbackResolver.NormalizeFamilyName(family, _options.PrimaryFamily);
        if (!_facesByFamily.TryGetValue(normalized, out var list) && !_facesByFamily.TryGetValue(family, out list))
        {
            return null;
        }

        if (list.Count == 0)
        {
            return null;
        }

        LoadedFaceEntry best = list[0];
        var bestDist = Math.Abs(best.Weight - weight) + (best.Style == style ? 0 : 250);
        for (var i = 1; i < list.Count; i++)
        {
            var entry = list[i];
            var dist = Math.Abs(entry.Weight - weight) + (entry.Style == style ? 0 : 250);
            if (dist < bestDist)
            {
                best = entry;
                bestDist = dist;
            }
        }

        return best.Face;
    }

    private void InitializeCatalog()
    {
        lock (_lock)
        {
            var registrations = DiscoverConfiguredRegistrations();
            for (var i = 0; i < registrations.Count; i++)
            {
                var reg = registrations[i];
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
                    _ = MaterializeRegistrationLocked(reg, isStartup: true, out _);
                }
            }
        }
    }

    private List<FontRegistration> DiscoverConfiguredRegistrations()
    {
        var list = new List<FontRegistration>(10);

        if (_options.IncludeSystemDefaultFonts)
        {
            if (_isHeadless)
            {
                AddMetadataDefaults(list);
            }
            else if (OperatingSystem.IsWindows())
            {
                var fontsDir = Environment.GetFolderPath(Environment.SpecialFolder.Fonts);
                if (!string.IsNullOrEmpty(fontsDir) && Directory.Exists(fontsDir))
                {
                    var primary = _options.PrimaryFamily;
                    var hasSegoe = TryAddWinFont(list, fontsDir, "segoeui.ttf", primary, false, FontScriptCoverage.Latin, 400, TextFontStyle.Normal);
                    _ = TryAddWinFont(list, fontsDir, "segoeuib.ttf", primary, false, FontScriptCoverage.Latin, 700, TextFontStyle.Normal);
                    _ = TryAddWinFont(list, fontsDir, "segoeuii.ttf", primary, false, FontScriptCoverage.Latin, 400, TextFontStyle.Italic);
                    if (!hasSegoe)
                    {
                        _ = TryAddWinFont(list, fontsDir, "arial.ttf", primary, false, FontScriptCoverage.Latin, 400, TextFontStyle.Normal);
                    }
                    _ = TryAddWinFont(list, fontsDir, "consola.ttf", FontRegistryOptions.DefaultMonoFamily, false, FontScriptCoverage.Monospace | FontScriptCoverage.Latin, 400, TextFontStyle.Normal);
                    if (!TryAddWinFont(list, fontsDir, "msyh.ttc", FontRegistryOptions.DefaultCjkFamily, _options.LazyLoadCjkFonts, FontScriptCoverage.Cjk | FontScriptCoverage.Latin, 400, TextFontStyle.Normal))
                    {
                        _ = TryAddWinFont(list, fontsDir, "simhei.ttf", FontRegistryOptions.DefaultCjkFamily, _options.LazyLoadCjkFonts, FontScriptCoverage.Cjk | FontScriptCoverage.Latin, 400, TextFontStyle.Normal);
                    }
                    if (!TryAddWinFont(list, fontsDir, "seguiemj.ttf", FontRegistryOptions.DefaultEmojiFamily, _options.LazyLoadEmojiFonts, FontScriptCoverage.Emoji, 400, TextFontStyle.Normal))
                    {
                        list.Add(new FontRegistration(FontRegistryOptions.DefaultEmojiFamily, FilePath: null, LazyLoad: _options.LazyLoadEmojiFonts, ScriptCoverage: FontScriptCoverage.Emoji));
                    }
                }
                else
                {
                    AddMetadataDefaults(list);
                }
            }
            else if (OperatingSystem.IsIOS())
            {
                DiscoverUnixDefaults(list, s_iosSansPrimary, s_iosMono, s_iosCjk, s_iosEmoji);
            }
            else if (OperatingSystem.IsMacOS())
            {
                DiscoverUnixDefaults(list, s_macOsSansPrimary, s_macOsMono, s_macOsCjk, s_macOsEmoji);
            }
            else if (OperatingSystem.IsAndroid())
            {
                DiscoverUnixDefaults(list, s_androidSansPrimary, s_androidMono, s_androidCjk, s_androidEmoji);
            }
            else if (OperatingSystem.IsLinux())
            {
                DiscoverUnixDefaults(list, s_linuxSansPrimary, s_linuxMono, s_linuxCjk, s_linuxEmoji);
            }
            else
            {
                AddMetadataDefaults(list);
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

    private void DiscoverUnixDefaults(
        List<FontRegistration> list,
        string[] sansCandidates,
        string[] monoCandidates,
        string[] cjkCandidates,
        string[] emojiCandidates)
    {
        var primary = _options.PrimaryFamily;
        if (!TryAddFirstExisting(list, sansCandidates, primary, false, FontScriptCoverage.Latin))
        {
            list.Add(new FontRegistration(primary, FilePath: null, LazyLoad: false, ScriptCoverage: FontScriptCoverage.Latin));
        }
        if (!TryAddFirstExisting(list, monoCandidates, FontRegistryOptions.DefaultMonoFamily, false, FontScriptCoverage.Monospace | FontScriptCoverage.Latin))
        {
            list.Add(new FontRegistration(FontRegistryOptions.DefaultMonoFamily, FilePath: null, LazyLoad: false, ScriptCoverage: FontScriptCoverage.Monospace | FontScriptCoverage.Latin));
        }
        if (!TryAddFirstExisting(list, cjkCandidates, FontRegistryOptions.DefaultCjkFamily, _options.LazyLoadCjkFonts, FontScriptCoverage.Cjk | FontScriptCoverage.Latin))
        {
            list.Add(new FontRegistration(FontRegistryOptions.DefaultCjkFamily, FilePath: null, LazyLoad: _options.LazyLoadCjkFonts, ScriptCoverage: FontScriptCoverage.Cjk | FontScriptCoverage.Latin));
        }
        if (!TryAddFirstExisting(list, emojiCandidates, FontRegistryOptions.DefaultEmojiFamily, _options.LazyLoadEmojiFonts, FontScriptCoverage.Emoji))
        {
            list.Add(new FontRegistration(FontRegistryOptions.DefaultEmojiFamily, FilePath: null, LazyLoad: _options.LazyLoadEmojiFonts, ScriptCoverage: FontScriptCoverage.Emoji));
        }
    }

    private void AddMetadataDefaults(List<FontRegistration> list)
    {
        list.Add(new FontRegistration(_options.PrimaryFamily, FilePath: null, LazyLoad: false, ScriptCoverage: FontScriptCoverage.Latin));
        list.Add(new FontRegistration(FontRegistryOptions.DefaultMonoFamily, FilePath: null, LazyLoad: false, ScriptCoverage: FontScriptCoverage.Monospace | FontScriptCoverage.Latin));
        list.Add(new FontRegistration(FontRegistryOptions.DefaultCjkFamily, FilePath: null, LazyLoad: _options.LazyLoadCjkFonts, ScriptCoverage: FontScriptCoverage.Cjk | FontScriptCoverage.Latin));
        list.Add(new FontRegistration(FontRegistryOptions.DefaultEmojiFamily, FilePath: null, LazyLoad: _options.LazyLoadEmojiFonts, ScriptCoverage: FontScriptCoverage.Emoji));
    }

    private static bool TryAddWinFont(
        List<FontRegistration> list,
        string dir,
        string file,
        string alias,
        bool lazy,
        FontScriptCoverage cov,
        int weight,
        TextFontStyle style)
    {
        var path = Path.Combine(dir, file);
        if (!File.Exists(path))
        {
            return false;
        }
        list.Add(new FontRegistration(alias, path, default, lazy, cov, weight, style));
        return true;
    }

    private static bool TryAddFirstExisting(
        List<FontRegistration> list,
        string[] candidates,
        string alias,
        bool lazy,
        FontScriptCoverage cov)
    {
        for (var i = 0; i < candidates.Length; i++)
        {
            if (File.Exists(candidates[i]))
            {
                list.Add(new FontRegistration(alias, candidates[i], default, lazy, cov, 400, TextFontStyle.Normal));
                return true;
            }
        }
        return false;
    }

    private bool MaterializeRegistrationLocked(FontRegistration reg, bool isStartup, out long byteCount)
    {
        byteCount = 0L;
        if (_registeredKeys.Contains(reg.DeduplicationKey))
        {
            return false;
        }

        var tRead0 = Stopwatch.GetTimestamp();
        TrueTypeFontFace? parsedFace = null;

        if (!reg.FontData.IsEmpty)
        {
            byteCount = reg.FontData.Length;
            _ = TrueTypeFontParser.TryOpenMemory(reg.FontData, ++_nextFaceId, out parsedFace);
        }
        else if (reg.StreamFactory is not null)
        {
            using var stream = reg.StreamFactory();
            if (stream is null)
            {
                return false;
            }

            var rented = ArrayPool<byte>.Shared.Rent(65536);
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
                    var exactCopy = new byte[total];
                    Buffer.BlockCopy(rented, 0, exactCopy, 0, total);
                    _ = TrueTypeFontParser.TryOpenMemory(exactCopy, ++_nextFaceId, out parsedFace);
                }
            }
            finally
            {
                ArrayPool<byte>.Shared.Return(rented);
            }
        }
        else if (!string.IsNullOrWhiteSpace(reg.FilePath) && File.Exists(reg.FilePath))
        {
            _ = TrueTypeFontParser.TryOpenFile(reg.FilePath, ++_nextFaceId, out parsedFace, out byteCount);
        }

        var tReadEnd = Stopwatch.GetTimestamp();
        if (parsedFace is not null)
        {
            _ownedFaces.Add(parsedFace);
            AttachFaceUnderAliasLocked(reg.FamilyAlias, parsedFace, reg.Weight, reg.Style);
            if (!string.Equals(parsedFace.FamilyName, reg.FamilyAlias, StringComparison.OrdinalIgnoreCase))
            {
                AttachFaceUnderAliasLocked(parsedFace.FamilyName, parsedFace, reg.Weight, reg.Style);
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

        var tRegEnd = Stopwatch.GetTimestamp();
        if (isStartup)
        {
            _startupReadMs += ElapsedMs(tRead0, tReadEnd);
            _startupRegisterMs += ElapsedMs(tReadEnd, tRegEnd);
            _startupBytesLoaded += byteCount;
            _startupFontsLoaded++;
        }
        return true;
    }

    private void AttachFaceUnderAliasLocked(string alias, TrueTypeFontFace face, int weight, TextFontStyle style)
    {
        if (!_facesByFamily.TryGetValue(alias, out var list))
        {
            list = new List<LoadedFaceEntry>(2);
            _facesByFamily[alias] = list;
        }
        list.Add(new LoadedFaceEntry(face, weight, style));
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
            var t0 = Stopwatch.GetTimestamp();
            if (MaterializeRegistrationLocked(reg, isStartup: false, out var bytes))
            {
                _lazyLoadMs += ElapsedMs(t0, Stopwatch.GetTimestamp());
                _lazyBytesLoaded += bytes;
                _lazyFontsLoaded++;
                materialized = true;
            }
        }

        if (materialized)
        {
            ClearCachesLocked();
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

    private void ClearCachesLocked()
    {
        _measureCache.Clear();
        _richMeasureCache.Clear();
    }

    private static double ElapsedMs(long start, long end)
        => (end - start) * 1000.0 / Stopwatch.Frequency;
}
