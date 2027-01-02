using System.Buffers;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using WowUI.Layout;
using WowUI.Rendering.Abstractions;
using WowUI.Style;

namespace WowUI.Rendering.Gpu;

/// <summary>
/// Browser WebAssembly typography engine bridging <c>OffscreenCanvas</c> / <c>Canvas2D</c> native OS font shaping
/// and glyph rasterization (<c>0 KB</c> initial font download) into <see cref="GpuShelfAtlas"/> (<c>R8</c> monochrome
/// coverage + premultiplied <c>RGBA8</c> color emoji), while delegating runtime custom <c>byte[]</c> fonts (or headless
/// hosts without Canvas2D) to an inner <see cref="ManagedFallbackTextEngine"/>.
/// </summary>
internal sealed class BrowserCanvasTextEngine : IGpuTextEngine, ITextMeasurer
{
    private const int MaxAdvanceCacheEntries = 2048;
    private const int MaxMeasureCacheEntries = 2048;
    private const int MaxVerticalMetricsCacheEntries = 256;
    private const int MaxGlyphMetricsCacheEntries = 8192;
    private const uint CanvasGlyphKeyTag = 0b101u;
    private const float FallbackAscentRatio = 0.93f;
    private const float FallbackDescentRatio = 0.24f;
    private const float DefaultMinLineHeightRatio = 1.35f;

    private static readonly string[] s_asciiGlyphStrings = CreateAsciiGlyphStrings();

    private readonly Lock _lock = new();
    private readonly INativeSystemTypographyBridge _bridge;
    private readonly ManagedFallbackTextEngine _fallback;
    private readonly HashSet<string> _customByteFamilies = [with(StringComparer.OrdinalIgnoreCase)];
    private readonly Dictionary<string, ushort> _familyAtoms = [with(StringComparer.OrdinalIgnoreCase)];
    private readonly Dictionary<AdvanceCacheKey, float> _advanceCache = [];
    private readonly Dictionary<VerticalMetricsCacheKey, CachedVerticalMetrics> _verticalMetricsCache = [];
    private readonly Dictionary<MeasureCacheKey, TextMetrics> _measureCache = [];
    private readonly Dictionary<RichMeasureCacheKey, RichTextMetrics> _richMeasureCache = [];
    private readonly Dictionary<ulong, CachedCanvasGlyph> _glyphMetricsCache = [];
    private readonly List<CanvasStyledCluster> _clusterScratch = [with(128)];
    private readonly List<CanvasStyledCluster> _ellipsisClusterScratch = [with(16)];
    private readonly List<CanvasLaidOutLine> _lineScratch = [with(16)];
    private byte[] _wrapFlagsScratch = new byte[128];
    private float[] _wrapAdvanceScratch = new float[129];
    private int[] _wrapHeightQueue = new int[128];
    private int[] _wrapAscentQueue = new int[128];

    private ushort _nextFamilyAtom;
    private bool _disposed;

    private readonly record struct AdvanceCacheKey(
        string Text,
        string Family,
        int FontSizeDeciPx,
        int FontWeight,
        bool Italic);

    private readonly record struct VerticalMetricsCacheKey(
        string Family,
        int FontSizeQuarterPx,
        int FontWeight,
        bool Italic);

    private readonly record struct CachedVerticalMetrics(
        float AscentLogical,
        float DescentLogical,
        float LineGapLogical);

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
        int LetterSpacingQuarterPx,
        CssWordBreak WordBreak,
        CssOverflowWrap OverflowWrap);

    private readonly record struct CachedCanvasGlyph(
        float BearingXPhys,
        float BearingYPhys,
        float AdvanceXPhys,
        bool IsColorRgba,
        bool IsEmpty);

    private readonly record struct CanvasStyledCluster(
        string SourceText,
        int Utf16Start,
        int Utf16Length,
        int FirstCodePoint,
        bool IsEmoji,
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
        float AscentLogical);

    private readonly record struct CanvasLaidOutLine(
        int StartCluster,
        int Count,
        float WidthLogical,
        float HeightLogical,
        float BaselineLogical);

    private static string[] CreateAsciiGlyphStrings()
    {
        var result = new string[128];
        for (var i = 0; i < result.Length; i++)
        {
            result[i] = ((char)i).ToString();
        }
        return result;
    }

    public BrowserCanvasTextEngine(
        INativeWebGl2GpuBridge bridge,
        FontRegistryOptions? options = null,
        bool isHeadless = false)
        : this((INativeSystemTypographyBridge)bridge, options, isHeadless)
    {
    }

    public BrowserCanvasTextEngine(
        INativeSystemTypographyBridge bridge,
        FontRegistryOptions? options = null,
        bool isHeadless = false)
    {
        ArgumentNullException.ThrowIfNull(bridge);
        _bridge = bridge;
        _fallback = new ManagedFallbackTextEngine(options, isHeadless);

        var opts = _fallback.FontOptions;
        if (opts.CustomFonts is { Count: > 0 } custom)
        {
            for (var i = 0; i < custom.Count; i++)
            {
                RecordCustomFontIfMaterial(custom[i]);
            }
        }
    }

    /// <summary>
    /// Attempts to create a <see cref="BrowserCanvasTextEngine"/> when <paramref name="surface"/> carries a
    /// <see cref="NativeRenderSurfaceKind.WebGl2"/> or host <see cref="INativeSystemTypographyBridge"/> (such as Android native typography).
    /// </summary>
    public static bool TryCreate(
        in NativeRenderSurface surface,
        FontRegistryOptions? options,
        bool isHeadless,
        [NotNullWhen(true)] out BrowserCanvasTextEngine? engine)
    {
        if (surface.SystemTypographyBridge is { } sysBridge)
        {
            engine = new BrowserCanvasTextEngine(sysBridge, options, isHeadless: false);
            return true;
        }

        if (!isHeadless && surface.Kind == NativeRenderSurfaceKind.WebGl2 && surface.WebGl2Bridge is { } webBridge)
        {
            engine = new BrowserCanvasTextEngine(webBridge, options, isHeadless: false);
            return true;
        }

        if (!isHeadless && NativeSystemTypographyRegistry.DefaultBridge is { SupportsSystemTypography: true } defaultBridge)
        {
            engine = new BrowserCanvasTextEngine(defaultBridge, options, isHeadless: false);
            return true;
        }

        engine = null;
        return false;
    }

    /// <summary>Attempts to create a <see cref="BrowserCanvasTextEngine"/> directly from <paramref name="bridge"/>.</summary>
    public static bool TryCreate(
        INativeSystemTypographyBridge? bridge,
        FontRegistryOptions? options,
        [NotNullWhen(true)] out BrowserCanvasTextEngine? engine)
    {
        if (bridge is not null)
        {
            engine = new BrowserCanvasTextEngine(bridge, options, isHeadless: false);
            return true;
        }

        engine = null;
        return false;
    }

    /// <inheritdoc />
    public FontRegistryOptions FontOptions => _fallback.FontOptions;

    bool ITextMeasurer.IsNativeBacked => !_disposed && (_bridge.SupportsSystemTypography || ((ITextMeasurer)_fallback).IsNativeBacked);

    TextMetrics ITextMeasurer.Measure(in TextMeasureRequest request) => MeasureText(in request);

    /// <inheritdoc />
    public int RegisteredFontCount => _fallback.RegisteredFontCount;

    /// <inheritdoc />
    public int DeferredFontCount => _fallback.DeferredFontCount;

    /// <inheritdoc />
    public bool IsCjkLoaded => _bridge.SupportsSystemTypography || _fallback.IsCjkLoaded;

    /// <inheritdoc />
    public bool IsEmojiLoaded => _bridge.SupportsSystemTypography || _fallback.IsEmojiLoaded;

    /// <inheritdoc />
    public IReadOnlyList<string> GetRegisteredFamilies() => _fallback.GetRegisteredFamilies();

    /// <inheritdoc />
    public FontRegistryMetrics GetFontMetrics() => _fallback.GetFontMetrics();

    /// <inheritdoc />
    public bool RegisterFont(FontRegistration registration)
    {
        ArgumentNullException.ThrowIfNull(registration);
        var ok = _fallback.RegisterFont(registration);
        if (ok)
        {
            lock (_lock)
            {
                RecordCustomFontIfMaterial(registration);
                ClearCanvasCachesLocked();
            }
        }
        return ok;
    }

    /// <inheritdoc />
    public bool EnsureCjkFontsLoaded() => _fallback.EnsureCjkFontsLoaded() || _bridge.SupportsSystemTypography;

    /// <inheritdoc />
    public bool EnsureEmojiFontsLoaded() => _fallback.EnsureEmojiFontsLoaded() || _bridge.SupportsSystemTypography;

    /// <inheritdoc />
    public TextMetrics MeasureText(in TextMeasureRequest request)
    {
        if (!_bridge.SupportsSystemTypography)
        {
            return _fallback.MeasureText(in request);
        }

        var options = _fallback.FontOptions;
        var fontSize = request.FontSize > 0f ? request.FontSize : 14f;
        var text = request.Text ?? string.Empty;
        var rawFamily = string.IsNullOrWhiteSpace(request.FontFamily) ? options.PrimaryFamily : request.FontFamily!;
        var normalizedFamily = FontFallbackResolver.NormalizeFamilyName(rawFamily, options.PrimaryFamily);

        lock (_lock)
        {
            if (_disposed || IsCustomByteFamilyLocked(rawFamily, normalizedFamily))
            {
                return _fallback.MeasureText(in request);
            }

            var hasMaxWidth = float.IsFinite(request.MaxWidth) && request.MaxWidth > 0f;
            var cacheKey = new MeasureCacheKey(
                text,
                (int)MathF.Round(fontSize * 4f),
                hasMaxWidth ? (int)MathF.Round(request.MaxWidth * 4f) : -1,
                request.FontWeight,
                (int)MathF.Round(request.LineHeight * 1000f),
                normalizedFamily,
                (int)MathF.Round(request.LetterSpacing * 4f),
                request.WordBreak,
                request.OverflowWrap,
                request.FontStyle);

            if (_measureCache.TryGetValue(cacheKey, out var cached))
            {
                return cached;
            }

            var measured = MeasureWithCanvasLocked(in request, text, fontSize, rawFamily);
            if (_measureCache.Count >= MaxMeasureCacheEntries)
            {
                _measureCache.Clear();
            }
            _measureCache[cacheKey] = measured;
            return measured;
        }
    }

    /// <inheritdoc />
    public RichTextMetrics MeasureRichText(string? plainText, float defaultFontSize, float maxWidth, TextParagraphStyle? style)
    {
        if (!_bridge.SupportsSystemTypography)
        {
            return _fallback.MeasureRichText(plainText, defaultFontSize, maxWidth, style);
        }

        var baseSize = defaultFontSize > 0f ? defaultFontSize : 14f;
        var hasSpans = style?.Spans is { Count: > 0 };

        lock (_lock)
        {
            if (_disposed)
            {
                return _fallback.MeasureRichText(plainText, defaultFontSize, maxWidth, style);
            }

            if (UsesAnyCustomByteFamilyLocked(style))
            {
                return _fallback.MeasureRichText(plainText, defaultFontSize, maxWidth, style);
            }

            if (hasSpans)
            {
                return TextBaselineAligner.EstimateRichText(plainText, baseSize, maxWidth, style, this);
            }

            var effectiveText = plainText ?? string.Empty;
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
                style?.FontFamily ?? _fallback.FontOptions.PrimaryFamily,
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

    /// <inheritdoc />
    public TextCaretGeometry MeasureCaret(string text, int utf16CaretIndex, float fontSize, float maxWidth, TextParagraphStyle? style)
    {
        if (!_bridge.SupportsSystemTypography)
        {
            return _fallback.MeasureCaret(text, utf16CaretIndex, fontSize, maxWidth, style);
        }
        return EstimatedTextCaretMeasurer.MeasureCaret(text, utf16CaretIndex, fontSize, maxWidth, style, this);
    }

    /// <inheritdoc />
    public int MeasureSelectionRects(
        string text,
        int utf16Start,
        int utf16End,
        float fontSize,
        float maxWidth,
        TextParagraphStyle? style,
        Span<LayoutRect> destination)
    {
        if (!_bridge.SupportsSystemTypography)
        {
            return _fallback.MeasureSelectionRects(text, utf16Start, utf16End, fontSize, maxWidth, style, destination);
        }
        return EstimatedTextCaretMeasurer.MeasureSelectionRects(text, utf16Start, utf16End, fontSize, maxWidth, style, destination, this);
    }

    /// <inheritdoc />
    public int HitTestCaretIndex(string text, float x, float y, float fontSize, float maxWidth, TextParagraphStyle? style)
    {
        if (!_bridge.SupportsSystemTypography)
        {
            return _fallback.HitTestCaretIndex(text, x, y, fontSize, maxWidth, style);
        }
        return EstimatedTextCaretMeasurer.HitTestCaretIndex(text, x, y, fontSize, maxWidth, style, this);
    }

    /// <inheritdoc />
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

        if (!_bridge.SupportsSystemTypography)
        {
            _fallback.LayoutAndRasterizeParagraph(
                text,
                drawBoxPhys,
                defaultFontSizeLogical,
                defaultColorRgba,
                scaleFactor,
                style,
                atlas,
                outputGlyphs,
                outputDecorations);
            return;
        }

        var scale = MathF.Max(0.25f, scaleFactor);
        var baseSize = defaultFontSizeLogical > 0f ? defaultFontSizeLogical : 14f;
        var hasSpans = style?.Spans is { Count: > 0 };
        if (!hasSpans && string.IsNullOrEmpty(text))
        {
            return;
        }

        bool useFallback;
        lock (_lock)
        {
            if (_disposed)
            {
                return;
            }
            useFallback = UsesAnyCustomByteFamilyLocked(style);
        }

        if (useFallback)
        {
            _fallback.LayoutAndRasterizeParagraph(
                text,
                drawBoxPhys,
                defaultFontSizeLogical,
                defaultColorRgba,
                scaleFactor,
                style,
                atlas,
                outputGlyphs,
                outputDecorations);
            return;
        }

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

            if (exceededMaxLines
                && visibleLines > 0
                && style?.Ellipsis is { Length: > 0 } ellipsisText
                && float.IsFinite(maxWidthLogical)
                && maxWidthLogical > 0f)
            {
                ApplyEllipsisToLastVisibleLineLocked(
                    clusters,
                    lines,
                    visibleLines - 1,
                    ellipsisText,
                    baseSize,
                    defaultColorRgba,
                    maxWidthLogical,
                    style);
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
                    if (cl.FirstCodePoint is '\r' or '\n')
                    {
                        continue;
                    }

                    var advPhys = (cl.AdvanceLogical * scale) + (k + 1 < line.Count ? letterSpacingPhys : 0f);
                    if ((cl.BackgroundRgba >> 24) != 0u && advPhys > 0f)
                    {
                        outputDecorations.Add(new PositionedDecorationRect(
                            curXPhys,
                            curLineTopPhys,
                            advPhys,
                            lineHeightPhys,
                            cl.BackgroundRgba));
                    }

                    if (!IsIgnorableWhitespace(cl.FirstCodePoint, cl.Utf16Length) && (cl.ColorRgba >> 24) != 0u)
                    {
                        EmitCanvasClusterGlyphLocked(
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

    /// <inheritdoc />
    public void TrimCaches()
    {
        lock (_lock)
        {
            ClearCanvasCachesLocked();
            _advanceCache.TrimExcess();
            _verticalMetricsCache.TrimExcess();
            _measureCache.TrimExcess();
            _richMeasureCache.TrimExcess();
            _glyphMetricsCache.TrimExcess();
        }
        _fallback.TrimCaches();
    }

    /// <inheritdoc />
    public void Dispose()
    {
        lock (_lock)
        {
            if (_disposed)
            {
                return;
            }
            _disposed = true;
            ClearCanvasCachesLocked();
            _familyAtoms.Clear();
            _customByteFamilies.Clear();
        }
        _fallback.Dispose();
    }

    private void ClearCanvasCachesLocked()
    {
        _advanceCache.Clear();
        _verticalMetricsCache.Clear();
        _measureCache.Clear();
        _richMeasureCache.Clear();
        _glyphMetricsCache.Clear();
    }

    private void RecordCustomFontIfMaterial(FontRegistration reg)
    {
        if (reg.FontData.IsEmpty && reg.StreamFactory is null && string.IsNullOrWhiteSpace(reg.FilePath))
        {
            return;
        }

        _ = _customByteFamilies.Add(reg.FamilyAlias);
        var normalized = FontFallbackResolver.NormalizeFamilyName(reg.FamilyAlias, _fallback.FontOptions.PrimaryFamily);
        _ = _customByteFamilies.Add(normalized);
    }

    private bool IsCustomByteFamilyLocked(string? rawFamily, string? normalizedFamily = null)
    {
        if (_customByteFamilies.Count == 0)
        {
            return false;
        }

        if (!string.IsNullOrWhiteSpace(rawFamily))
        {
            if (_customByteFamilies.Contains(rawFamily))
            {
                return true;
            }

            if (rawFamily.Contains(','))
            {
                var span = rawFamily.AsSpan();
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
                    if (!trimmed.IsEmpty)
                    {
                        var token = trimmed.ToString();
                        if (_customByteFamilies.Contains(token)
                            || _customByteFamilies.Contains(FontFallbackResolver.NormalizeFamilyName(token, _fallback.FontOptions.PrimaryFamily)))
                        {
                            return true;
                        }
                    }
                }
            }
        }

        var norm = normalizedFamily ?? (string.IsNullOrWhiteSpace(rawFamily)
            ? _fallback.FontOptions.PrimaryFamily
            : FontFallbackResolver.NormalizeFamilyName(rawFamily, _fallback.FontOptions.PrimaryFamily));
        return _customByteFamilies.Contains(norm);
    }

    private bool UsesAnyCustomByteFamilyLocked(TextParagraphStyle? style)
    {
        if (_customByteFamilies.Count == 0)
        {
            return false;
        }

        if (IsCustomByteFamilyLocked(style?.FontFamily))
        {
            return true;
        }

        if (style?.Spans is { Count: > 0 } spans)
        {
            for (var i = 0; i < spans.Count; i++)
            {
                if (!string.IsNullOrWhiteSpace(spans[i].FontFamily) && IsCustomByteFamilyLocked(spans[i].FontFamily))
                {
                    return true;
                }
            }
        }

        return false;
    }

    private ushort GetOrAddFamilyAtomLocked(string family)
    {
        if (_familyAtoms.TryGetValue(family, out var existing))
        {
            return existing;
        }

        if (_nextFamilyAtom >= 4094)
        {
            _familyAtoms.Clear();
            _nextFamilyAtom = 0;
        }

        var atom = ++_nextFamilyAtom;
        _familyAtoms[family] = atom;
        return atom;
    }

    private ulong ComputeGlyphCacheKeyLocked(
        ReadOnlySpan<char> clusterSpan,
        string family,
        float physFontSize,
        int weight,
        bool isItalic)
    {
        var clusterId = clusterSpan.Length == 1
            ? (uint)clusterSpan[0]
            : (0x8000_0000u | (ComputeFnv1a32(clusterSpan) & 0x7FFF_FFFFu));

        var familyAtom = (uint)(GetOrAddFamilyAtomLocked(family) & 0xFFFu);
        var sizeDeciPx = (uint)Math.Clamp((int)MathF.Round(physFontSize * 10f), 10, 4095);
        var weightBucket = (uint)Math.Clamp((weight + 50) / 100, 1, 15);
        var italicBit = isItalic ? 1u : 0u;

        return ((ulong)clusterId << 32)
            | ((ulong)familyAtom << 20)
            | ((ulong)sizeDeciPx << 8)
            | ((ulong)weightBucket << 4)
            | ((ulong)italicBit << 3)
            | CanvasGlyphKeyTag;
    }

    private void EmitCanvasClusterGlyphLocked(
        in CanvasStyledCluster cl,
        float originPhysX,
        float baselinePhysY,
        float scale,
        IGpuGlyphAtlasSink atlas,
        List<PositionedGlyphQuad> outputGlyphs)
    {
        var physFontSize = MathF.Max(1f, cl.FontSizeLogical * scale);
        var isItalic = cl.FontStyle == TextFontStyle.Italic;
        var clusterSpan = cl.SourceText.AsSpan(cl.Utf16Start, cl.Utf16Length);
        var effectiveFamily = cl.IsEmoji ? FontRegistryOptions.DefaultEmojiFamily : cl.Family;

        var glyphKey = ComputeGlyphCacheKeyLocked(clusterSpan, effectiveFamily, physFontSize, cl.FontWeight, isItalic);

        if (atlas.TryGetGlyph(glyphKey, out var cachedRegion)
            && _glyphMetricsCache.TryGetValue(glyphKey, out var cachedMetrics))
        {
            if (!cachedMetrics.IsEmpty && cachedRegion.PixelWidth > 0 && cachedRegion.PixelHeight > 0)
            {
                outputGlyphs.Add(new PositionedGlyphQuad(
                    MathF.Floor(originPhysX + cachedMetrics.BearingXPhys + 0.5f),
                    MathF.Floor(baselinePhysY + cachedMetrics.BearingYPhys + 0.5f),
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

        if (_glyphMetricsCache.TryGetValue(glyphKey, out var knownEmpty) && knownEmpty.IsEmpty)
        {
            return;
        }

        if (_glyphMetricsCache.Count >= MaxGlyphMetricsCacheEntries)
        {
            _glyphMetricsCache.Clear();
        }

        var maxDim = Math.Clamp((int)MathF.Ceiling(physFontSize * 3f), 32, 256);
        var scratchByteLen = maxDim * maxDim * 4;
        var scratch = ArrayPool<byte>.Shared.Rent(scratchByteLen);
        try
        {
            var clusterString = cl.Utf16Start == 0 && cl.Utf16Length == cl.SourceText.Length
                ? cl.SourceText
                : cl.SourceText.Substring(cl.Utf16Start, cl.Utf16Length);

            if (_bridge.TryRasterizeSystemGlyph(
                    clusterString,
                    effectiveFamily,
                    physFontSize,
                    cl.FontWeight,
                    isItalic,
                    scratch.AsSpan(0, scratchByteLen),
                    out var gm))
            {
                if (gm.PixelWidth <= 0 || gm.PixelHeight <= 0)
                {
                    _glyphMetricsCache[glyphKey] = new CachedCanvasGlyph(
                        gm.BearingXPhys,
                        gm.BearingYPhys,
                        gm.AdvanceXPhys,
                        gm.IsColorRgba,
                        IsEmpty: true);
                    return;
                }

                var requiredBytes = gm.IsColorRgba
                    ? gm.PixelWidth * gm.PixelHeight * 4
                    : gm.PixelWidth * gm.PixelHeight;
                if (requiredBytes <= scratchByteLen)
                {
                    var pixelSlice = scratch.AsSpan(0, requiredBytes);
                    var insertedOk = gm.IsColorRgba
                        ? atlas.TryInsertColorGlyph(glyphKey, gm.PixelWidth, gm.PixelHeight, pixelSlice, out var insertedRegion)
                        : atlas.TryInsertAlphaGlyph(glyphKey, gm.PixelWidth, gm.PixelHeight, pixelSlice, out insertedRegion);

                    if (insertedOk)
                    {
                        _glyphMetricsCache[glyphKey] = new CachedCanvasGlyph(
                            gm.BearingXPhys,
                            gm.BearingYPhys,
                            gm.AdvanceXPhys,
                            gm.IsColorRgba,
                            IsEmpty: false);

                        outputGlyphs.Add(new PositionedGlyphQuad(
                            MathF.Floor(originPhysX + gm.BearingXPhys + 0.5f),
                            MathF.Floor(baselinePhysY + gm.BearingYPhys + 0.5f),
                            insertedRegion.PixelWidth,
                            insertedRegion.PixelHeight,
                            insertedRegion.U0,
                            insertedRegion.V0,
                            insertedRegion.U1,
                            insertedRegion.V1,
                            cl.ColorRgba,
                            gm.IsColorRgba));
                    }
                }
            }
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(scratch);
        }
    }

    private float MeasureSegmentAdvanceLocked(string segment, string family, float fontSize, int weight, bool isItalic)
    {
        if (string.IsNullOrEmpty(segment))
        {
            return 0f;
        }

        var key = new AdvanceCacheKey(
            segment,
            family,
            (int)MathF.Round(fontSize * 10f),
            weight,
            isItalic);

        if (_advanceCache.TryGetValue(key, out var cached))
        {
            return cached;
        }

        var measured = _bridge.MeasureSystemTextAdvance(segment, family, fontSize, weight, isItalic);
        if (measured < 0f || !float.IsFinite(measured))
        {
            measured = EstimateFallbackSegmentAdvance(segment.AsSpan(), fontSize);
        }

        if (_advanceCache.Count >= MaxAdvanceCacheEntries)
        {
            _advanceCache.Clear();
        }
        _advanceCache[key] = measured;
        return measured;
    }

    private void ResolveLineMetricsLocked(
        string family,
        float fontSize,
        int weight,
        bool isItalic,
        float lineHeightMultiplier,
        out float lineHeight,
        out float baseline)
    {
        var key = new VerticalMetricsCacheKey(
            family,
            (int)MathF.Round(fontSize * 4f),
            weight,
            isItalic);

        if (!_verticalMetricsCache.TryGetValue(key, out var vm))
        {
            if (_bridge.TryGetSystemFontVerticalMetrics(family, fontSize, weight, isItalic, out var ascPx, out var descPx, out var gapPx)
                && ascPx > 0f
                && float.IsFinite(ascPx)
                && descPx >= 0f
                && float.IsFinite(descPx))
            {
                vm = new CachedVerticalMetrics(ascPx, descPx, gapPx > 0f && float.IsFinite(gapPx) ? gapPx : 0f);
            }
            else
            {
                vm = new CachedVerticalMetrics(
                    fontSize * FallbackAscentRatio,
                    fontSize * FallbackDescentRatio,
                    0f);
            }

            if (_verticalMetricsCache.Count >= MaxVerticalMetricsCacheEntries)
            {
                _verticalMetricsCache.Clear();
            }
            _verticalMetricsCache[key] = vm;
        }

        var naturalLineH = MathF.Max(
            fontSize * DefaultMinLineHeightRatio,
            vm.AscentLogical + vm.DescentLogical + vm.LineGapLogical);
        lineHeight = lineHeightMultiplier > 0f
            ? fontSize * lineHeightMultiplier
            : naturalLineH;
        // CSS Inline Layout L3 half-leading: split excess/deficit leading evenly above ascent and below descent.
        baseline = vm.AscentLogical + ((lineHeight - (vm.AscentLogical + vm.DescentLogical)) * 0.5f);
    }

    private TextMetrics MeasureWithCanvasLocked(
        in TextMeasureRequest request,
        string text,
        float fontSize,
        string family)
    {
        var isItalic = request.FontStyle == CssFontStyle.Italic;
        var fontStyle = isItalic ? TextFontStyle.Italic : TextFontStyle.Normal;
        ResolveLineMetricsLocked(
            family,
            fontSize,
            request.FontWeight,
            isItalic,
            request.LineHeight,
            out var lineHeight,
            out var baseline);

        if (string.IsNullOrEmpty(text))
        {
            return new TextMetrics(0f, lineHeight, baseline, 1, 0f, 0f);
        }

        var clusters = _clusterScratch;
        clusters.Clear();
        AppendTextRunClustersLocked(
            text,
            baseUtf16Offset: 0,
            fontSize,
            request.FontWeight,
            fontStyle,
            family,
            colorRgba: 0xFFFF_FFFFu,
            backgroundRgba: 0u,
            TextDecorations.None,
            decorationColorRgba: 0u,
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
        var hasMaxWidth = float.IsFinite(request.MaxWidth) && request.MaxWidth > 0f;
        if (!hasMaxWidth)
        {
            var lineCount = Math.Max(1, lines.Count);
            return new TextMetrics(maxIntrinsic, lineCount * lineHeight, baseline, lineCount, minIntrinsic, maxIntrinsic);
        }

        BuildWrappedClusterLines(clusters, fontSize, request.MaxWidth, style, lines);
        var longestWrapped = 0f;
        for (var i = 0; i < lines.Count; i++)
        {
            if (lines[i].WidthLogical > longestWrapped)
            {
                longestWrapped = lines[i].WidthLogical;
            }
        }

        var totalLines = Math.Max(1, lines.Count);
        return new TextMetrics(longestWrapped, totalLines * lineHeight, baseline, totalLines, minIntrinsic, maxIntrinsic);
    }

    private void BuildStyledClustersLocked(
        string plainText,
        float defaultFontSize,
        uint defaultColorRgba,
        TextParagraphStyle? style,
        List<CanvasStyledCluster> destination)
    {
        var baseWeight = style is { FontWeight: > 0 } ? style.FontWeight : 400;
        var baseFontStyle = style?.FontStyle ?? TextFontStyle.Normal;
        var baseLineHeight = style?.LineHeight ?? 0f;
        var baseFamily = string.IsNullOrWhiteSpace(style?.FontFamily) ? _fallback.FontOptions.PrimaryFamily : style.FontFamily!;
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
                var runFamily = string.IsNullOrWhiteSpace(sp.FontFamily) ? baseFamily : sp.FontFamily!;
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
            baseUtf16Offset: 0,
            defaultFontSize,
            baseWeight,
            baseFontStyle,
            baseFamily,
            defaultColorRgba,
            backgroundRgba: 0u,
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
        uint colorRgba,
        uint backgroundRgba,
        TextDecorations decorations,
        uint decorationColorRgba,
        float lineHeightMultiplier,
        List<CanvasStyledCluster> destination)
    {
        _ = baseUtf16Offset;
        if (string.IsNullOrEmpty(runText))
        {
            return;
        }

        var isItalic = fontStyle == TextFontStyle.Italic;
        ResolveLineMetricsLocked(
            requestedFamily,
            fontSize,
            weight,
            isItalic,
            lineHeightMultiplier,
            out var lineH,
            out var ascent);
        var span = runText.AsSpan();

        var idx = 0;
        while (idx < span.Length)
        {
            var c0 = span[idx];
            if (c0 is '\r' or '\n')
            {
                destination.Add(new CanvasStyledCluster(
                    runText,
                    idx,
                    1,
                    c0,
                    IsEmoji: false,
                    fontSize,
                    weight,
                    fontStyle,
                    requestedFamily,
                    colorRgba,
                    backgroundRgba,
                    decorations,
                    decorationColorRgba,
                    AdvanceLogical: 0f,
                    lineH,
                    ascent));
                idx++;
                continue;
            }

            // Group contiguous ASCII word tokens for fewer initial JS measureText calls while keeping exact kerning,
            // or measure per grapheme cluster for CJK / Emoji / whitespace.
            ReadNextGraphemeCluster(span, idx, out var firstCp, out var clusterLen, out var isEmoji);
            var clusterStr = idx == 0 && clusterLen == runText.Length
                ? runText
                : clusterLen == 1 && runText[idx] < 0x80
                    ? s_asciiGlyphStrings[runText[idx]]
                    : runText.Substring(idx, clusterLen);
            var measureFamily = isEmoji ? FontRegistryOptions.DefaultEmojiFamily : requestedFamily;
            var advance = MeasureSegmentAdvanceLocked(clusterStr, measureFamily, fontSize, weight, isItalic);

            destination.Add(new CanvasStyledCluster(
                runText,
                idx,
                clusterLen,
                firstCp,
                isEmoji,
                fontSize,
                weight,
                fontStyle,
                requestedFamily,
                colorRgba,
                backgroundRgba,
                decorations,
                decorationColorRgba,
                advance,
                lineH,
                ascent));

            idx += clusterLen;
        }
    }

    private void ApplyEllipsisToLastVisibleLineLocked(
        List<CanvasStyledCluster> clusters,
        List<CanvasLaidOutLine> lines,
        int lineIndex,
        string ellipsisText,
        float baseFontSize,
        uint defaultColorRgba,
        float maxWidthLogical,
        TextParagraphStyle style)
    {
        var line = lines[lineIndex];
        var letterSpacing = style.LetterSpacing;
        var sample = line.Count > 0
            ? clusters[line.StartCluster + line.Count - 1]
            : new CanvasStyledCluster(
                ellipsisText,
                0,
                ellipsisText.Length,
                ellipsisText[0],
                IsEmoji: false,
                baseFontSize,
                style.FontWeight > 0 ? style.FontWeight : 400,
                style.FontStyle,
                style.FontFamily ?? _fallback.FontOptions.PrimaryFamily,
                defaultColorRgba,
                0u,
                style.Decorations,
                style.DecorationColorRgba,
                0f,
                line.HeightLogical,
                line.BaselineLogical);

        var ellipsisClusters = _ellipsisClusterScratch;
        ellipsisClusters.Clear();
        AppendTextRunClustersLocked(
            ellipsisText,
            baseUtf16Offset: 0,
            sample.FontSizeLogical,
            sample.FontWeight,
            sample.FontStyle,
            sample.Family,
            sample.ColorRgba,
            sample.BackgroundRgba,
            sample.Decorations,
            sample.DecorationColorRgba,
            style.LineHeight,
            ellipsisClusters);

        var ellipsisWidth = 0f;
        for (var e = 0; e < ellipsisClusters.Count; e++)
        {
            ellipsisWidth += (e > 0 ? letterSpacing : 0f) + ellipsisClusters[e].AdvanceLogical;
        }

        var budget = MathF.Max(0f, maxWidthLogical - ellipsisWidth);
        var keepCount = 0;
        var keptWidth = 0f;
        for (var k = 0; k < line.Count; k++)
        {
            var cl = clusters[line.StartCluster + k];
            var addW = (keepCount > 0 ? letterSpacing : 0f) + cl.AdvanceLogical;
            if (keptWidth + addW > budget + 0.01f)
            {
                break;
            }
            keptWidth += addW;
            keepCount++;
        }

        // Trim trailing whitespace before the ellipsis
        while (keepCount > 0)
        {
            var tail = clusters[line.StartCluster + keepCount - 1];
            if (tail.FirstCodePoint <= 0xFFFF && char.IsWhiteSpace((char)tail.FirstCodePoint))
            {
                keepCount--;
                keptWidth = MathF.Max(0f, keptWidth - tail.AdvanceLogical - (keepCount > 0 ? letterSpacing : 0f));
            }
            else
            {
                break;
            }
        }

        var newLineStart = clusters.Count;
        for (var k = 0; k < keepCount; k++)
        {
            clusters.Add(clusters[line.StartCluster + k]);
        }
        for (var e = 0; e < ellipsisClusters.Count; e++)
        {
            clusters.Add(ellipsisClusters[e]);
        }

        var finalCount = keepCount + ellipsisClusters.Count;
        var finalWidth = keptWidth + (keepCount > 0 && ellipsisClusters.Count > 0 ? letterSpacing : 0f) + ellipsisWidth;
        lines[lineIndex] = new CanvasLaidOutLine(
            newLineStart,
            finalCount,
            finalWidth,
            line.HeightLogical,
            line.BaselineLogical);
    }

    private void BuildWrappedClusterLines(
        List<CanvasStyledCluster> clusters,
        float baseFontSize,
        float maxWidthLogical,
        TextParagraphStyle? style,
        List<CanvasLaidOutLine> lines)
    {
        var hasConstraint = float.IsFinite(maxWidthLogical) && maxWidthLogical > 0f;
        if (!hasConstraint)
        {
            BuildWrappedClusterLinesLegacy(clusters, baseFontSize, maxWidthLogical, style, lines);
            return;
        }

        for (var i = 0; i < clusters.Count; i++)
        {
            if (clusters[i].FirstCodePoint is '\r' or '\n')
            {
                BuildWrappedClusterLinesLegacy(clusters, baseFontSize, maxWidthLogical, style, lines);
                return;
            }
        }

        var count = clusters.Count;
        if (_wrapFlagsScratch.Length < count) Array.Resize(ref _wrapFlagsScratch, Math.Max(count, _wrapFlagsScratch.Length * 2));
        if (_wrapAdvanceScratch.Length < count + 1) Array.Resize(ref _wrapAdvanceScratch, Math.Max(count + 1, _wrapAdvanceScratch.Length * 2));
        if (_wrapHeightQueue.Length < count)
        {
            Array.Resize(ref _wrapHeightQueue, Math.Max(count, _wrapHeightQueue.Length * 2));
            Array.Resize(ref _wrapAscentQueue, Math.Max(count, _wrapAscentQueue.Length * 2));
        }

        lines.Clear();
        var flags = _wrapFlagsScratch.AsSpan(0, count);
        var prefix = _wrapAdvanceScratch.AsSpan(0, count + 1);
        prefix[0] = 0f;
        for (var i = 0; i < count; i++)
        {
            var codePoint = clusters[i].FirstCodePoint;
            flags[i] = (byte)((codePoint <= 0xFFFF && char.IsWhiteSpace((char)codePoint) ? 1 : 0)
                | (clusters[i].IsEmoji || FontFallbackResolver.IsCjkOrWideCodePoint(codePoint) ? 2 : 0));
            prefix[i + 1] = prefix[i] + clusters[i].AdvanceLogical;
        }

        var letterSpacing = style?.LetterSpacing ?? 0f;
        var breakAll = (style?.WordBreak ?? CssWordBreak.Normal) == CssWordBreak.BreakAll;
        var lineStart = 0;
        var curW = 0f;
        var lastBreakPosition = -1;
        var heightHead = 0;
        var heightTail = 0;
        var ascentHead = 0;
        var ascentTail = 0;

        for (var i = 0; i < count; i++)
        {
            var flag = flags[i];
            var isSpace = (flag & 1) != 0;
            var isWide = (flag & 2) != 0;
            if (!breakAll && i > 0 && (flags[i - 1] & 1) == 0 && (isSpace || isWide))
            {
                lastBreakPosition = i;
            }

            var addW = (i > lineStart ? letterSpacing : 0f) + clusters[i].AdvanceLogical;
            if (i > lineStart && curW + addW > maxWidthLogical + 0.01f && !isSpace)
            {
                if (lastBreakPosition <= lineStart) lastBreakPosition = -1;
                var maxH = heightHead < heightTail ? clusters[_wrapHeightQueue[heightHead]].LineHeightLogical : baseFontSize * 1.4f;
                var maxAsc = ascentHead < ascentTail ? clusters[_wrapAscentQueue[ascentHead]].AscentLogical : baseFontSize * 0.8f;
                if (lastBreakPosition > lineStart)
                {
                    var breakPosition = lastBreakPosition;
                    lines.Add(new CanvasLaidOutLine(lineStart, breakPosition - lineStart, ComputeWrapWidth(prefix, lineStart, breakPosition, letterSpacing), maxH, maxAsc));
                    lineStart = breakPosition;
                    while (lineStart < i && (flags[lineStart] & 1) != 0) lineStart++;
                }
                else
                {
                    lines.Add(new CanvasLaidOutLine(lineStart, i - lineStart, curW, maxH, maxAsc));
                    lineStart = i;
                }

                while (heightHead < heightTail && _wrapHeightQueue[heightHead] < lineStart) heightHead++;
                while (ascentHead < ascentTail && _wrapAscentQueue[ascentHead] < lineStart) ascentHead++;
                if (heightHead == heightTail) heightHead = heightTail = 0;
                if (ascentHead == ascentTail) ascentHead = ascentTail = 0;
                lastBreakPosition = -1;
                curW = ComputeWrapWidth(prefix, lineStart, i, letterSpacing);
            }

            while (heightTail > heightHead && clusters[_wrapHeightQueue[heightTail - 1]].LineHeightLogical <= clusters[i].LineHeightLogical) heightTail--;
            _wrapHeightQueue[heightTail++] = i;
            while (ascentTail > ascentHead && clusters[_wrapAscentQueue[ascentTail - 1]].AscentLogical <= clusters[i].AscentLogical) ascentTail--;
            _wrapAscentQueue[ascentTail++] = i;
            curW = ComputeWrapWidth(prefix, lineStart, i + 1, letterSpacing);

            if (!breakAll && !isSpace && isWide) lastBreakPosition = i + 1;
        }

        var finalH = heightHead < heightTail ? clusters[_wrapHeightQueue[heightHead]].LineHeightLogical : baseFontSize * 1.4f;
        var finalAsc = ascentHead < ascentTail ? clusters[_wrapAscentQueue[ascentHead]].AscentLogical : baseFontSize * 0.8f;
        lines.Add(new CanvasLaidOutLine(lineStart, count - lineStart, ComputeWrapWidth(prefix, lineStart, count, letterSpacing), finalH, finalAsc));
    }

    private static float ComputeWrapWidth(ReadOnlySpan<float> prefix, int start, int end, float letterSpacing)
    {
        var itemCount = end - start;
        return prefix[end] - prefix[start] + (letterSpacing * Math.Max(0, itemCount - 1));
    }

    private void BuildWrappedClusterLinesLegacy(
        List<CanvasStyledCluster> clusters,
        float baseFontSize,
        float maxWidthLogical,
        TextParagraphStyle? style,
        List<CanvasLaidOutLine> lines)
    {
        lines.Clear();
        if (_wrapFlagsScratch.Length < clusters.Count)
        {
            Array.Resize(ref _wrapFlagsScratch, Math.Max(clusters.Count, _wrapFlagsScratch.Length * 2));
        }

        var flags = _wrapFlagsScratch.AsSpan(0, clusters.Count);
        for (var i = 0; i < clusters.Count; i++)
        {
            var codePoint = clusters[i].FirstCodePoint;
            flags[i] = (byte)((codePoint <= 0xFFFF && char.IsWhiteSpace((char)codePoint) ? 1 : 0)
                | (clusters[i].IsEmoji || FontFallbackResolver.IsCjkOrWideCodePoint(codePoint) ? 2 : 0));
        }

        var hasConstraint = float.IsFinite(maxWidthLogical) && maxWidthLogical > 0f;
        var letterSpacing = style?.LetterSpacing ?? 0f;
        var breakAll = (style?.WordBreak ?? CssWordBreak.Normal) == CssWordBreak.BreakAll;

        var lineStart = 0;
        var curW = 0f;
        var maxH = baseFontSize * DefaultMinLineHeightRatio;
        var maxAsc = baseFontSize * (FallbackAscentRatio + ((DefaultMinLineHeightRatio - (FallbackAscentRatio + FallbackDescentRatio)) * 0.5f));
        var lastBreakCount = 0;
        var widthAtLastBreak = 0f;
        var prevWasSpace = false;

        for (var i = 0; i < clusters.Count; i++)
        {
            var cl = clusters[i];
            if (cl.FirstCodePoint == '\r')
            {
                continue;
            }

            if (cl.FirstCodePoint == '\n')
            {
                lines.Add(new CanvasLaidOutLine(lineStart, i - lineStart, curW, maxH, maxAsc));
                lineStart = i + 1;
                curW = 0f;
                maxH = cl.LineHeightLogical;
                maxAsc = cl.AscentLogical;
                lastBreakCount = 0;
                widthAtLastBreak = 0f;
                prevWasSpace = false;
                continue;
            }

            var flag = flags[i];
            var isSpace = (flag & 1) != 0;
            var isWide = (flag & 2) != 0;
            if (!breakAll && isWide && i > lineStart && !prevWasSpace)
            {
                lastBreakCount = i - lineStart;
                widthAtLastBreak = curW;
            }

            var addW = (i > lineStart ? letterSpacing : 0f) + cl.AdvanceLogical;
            if (hasConstraint && i > lineStart && curW + addW > maxWidthLogical + 0.01f && !isSpace)
            {
                if (!breakAll && lastBreakCount > 0)
                {
                    lines.Add(new CanvasLaidOutLine(lineStart, lastBreakCount, widthAtLastBreak, maxH, maxAsc));
                    lineStart += lastBreakCount;
                    while (lineStart < i
                        && clusters[lineStart].FirstCodePoint <= 0xFFFF
                        && char.IsWhiteSpace((char)clusters[lineStart].FirstCodePoint))
                    {
                        lineStart++;
                    }
                }
                else
                {
                    lines.Add(new CanvasLaidOutLine(lineStart, i - lineStart, curW, maxH, maxAsc));
                    lineStart = i;
                }

                curW = 0f;
                maxH = clusters[lineStart].LineHeightLogical;
                maxAsc = clusters[lineStart].AscentLogical;
                lastBreakCount = 0;
                widthAtLastBreak = 0f;
                prevWasSpace = false;
                for (var r = lineStart; r <= i; r++)
                {
                    var rc = clusters[r];
                    var rFlag = flags[r];
                    var rSpace = (rFlag & 1) != 0;
                    var rWide = (rFlag & 2) != 0;
                    if (!breakAll && rWide && r > lineStart && !prevWasSpace)
                    {
                        lastBreakCount = r - lineStart;
                        widthAtLastBreak = curW;
                    }

                    var rAddW = (r > lineStart ? letterSpacing : 0f) + rc.AdvanceLogical;
                    if (rSpace)
                    {
                        if (!breakAll && r > lineStart && !prevWasSpace)
                        {
                            lastBreakCount = r - lineStart;
                            widthAtLastBreak = curW;
                        }
                        curW += rAddW;
                        prevWasSpace = true;
                    }
                    else
                    {
                        curW += rAddW;
                        prevWasSpace = false;
                        if (!breakAll && rWide)
                        {
                            lastBreakCount = r - lineStart + 1;
                            widthAtLastBreak = curW;
                        }
                    }

                    if (rc.LineHeightLogical > maxH) maxH = rc.LineHeightLogical;
                    if (rc.AscentLogical > maxAsc) maxAsc = rc.AscentLogical;
                }
            }
            else
            {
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

                if (isSpace)
                {
                    if (!breakAll && i > lineStart && !prevWasSpace)
                    {
                        lastBreakCount = i - lineStart;
                        widthAtLastBreak = curW;
                    }
                    curW += addW;
                    prevWasSpace = true;
                }
                else
                {
                    curW += addW;
                    prevWasSpace = false;
                    if (!breakAll && isWide)
                    {
                        lastBreakCount = i - lineStart + 1;
                        widthAtLastBreak = curW;
                    }
                }
            }
        }

        if (lineStart <= clusters.Count)
        {
            lines.Add(new CanvasLaidOutLine(lineStart, clusters.Count - lineStart, curW, maxH, maxAsc));
        }

    }

    private static float ComputeMinIntrinsicWidth(
        List<CanvasStyledCluster> clusters,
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
            var cl = clusters[i];
            var cp = cl.FirstCodePoint;
            if (cp is '\r' or '\n' || (cp <= 0xFFFF && char.IsWhiteSpace((char)cp)))
            {
                if (curWord > maxWord) maxWord = curWord;
                curWord = 0f;
                wordCount = 0;
                continue;
            }

            if (cl.IsEmoji || FontFallbackResolver.IsCjkOrWideCodePoint(cp))
            {
                if (curWord > maxWord) maxWord = curWord;
                curWord = 0f;
                wordCount = 0;
                if (cl.AdvanceLogical > maxWord) maxWord = cl.AdvanceLogical;
                continue;
            }

            curWord += (wordCount > 0 ? letterSpacing : 0f) + cl.AdvanceLogical;
            wordCount++;
        }

        if (curWord > maxWord)
        {
            maxWord = curWord;
        }
        return maxWord;
    }

    private static void ReadNextGraphemeCluster(
        ReadOnlySpan<char> text,
        int index,
        out int firstCodePoint,
        out int length,
        out bool isEmoji)
    {
        var emojiLen = FontFallbackResolver.TryReadEmojiClusterLength(text, index);
        if (emojiLen > 0)
        {
            isEmoji = true;
            length = emojiLen;
            firstCodePoint = DecodeCodePointAt(text, index, out _);
            return;
        }

        isEmoji = false;
        firstCodePoint = DecodeCodePointAt(text, index, out var step);
        var pos = index + step;

        while (pos < text.Length)
        {
            var nextCp = DecodeCodePointAt(text, pos, out var nextStep);
            if (IsClusterExtendingMark(nextCp))
            {
                pos += nextStep;
                continue;
            }

            if (nextCp == 0x200D && pos + nextStep < text.Length)
            {
                pos += nextStep;
                _ = DecodeCodePointAt(text, pos, out var joinedStep);
                pos += joinedStep;
                continue;
            }

            break;
        }

        length = pos - index;
    }

    private static int DecodeCodePointAt(ReadOnlySpan<char> text, int index, out int utf16Len)
    {
        var c0 = text[index];
        if (char.IsHighSurrogate(c0) && index + 1 < text.Length && char.IsLowSurrogate(text[index + 1]))
        {
            utf16Len = 2;
            return char.ConvertToUtf32(c0, text[index + 1]);
        }

        utf16Len = 1;
        return c0;
    }

    private static bool IsClusterExtendingMark(int codePoint)
    {
        if ((uint)(codePoint - 0x0300) <= (0x036F - 0x0300)
            || (uint)(codePoint - 0xFE00) <= (0xFE0F - 0xFE00)
            || (uint)(codePoint - 0x20D0) <= (0x20FF - 0x20D0)
            || (uint)(codePoint - 0xE0100) <= (0xE01EF - 0xE0100))
        {
            return true;
        }

        if (codePoint <= 0xFFFF)
        {
            var cat = CharUnicodeInfo.GetUnicodeCategory((char)codePoint);
            return cat is UnicodeCategory.NonSpacingMark
                or UnicodeCategory.SpacingCombiningMark
                or UnicodeCategory.EnclosingMark;
        }

        return false;
    }

    private static float EstimateFallbackSegmentAdvance(ReadOnlySpan<char> span, float fontSize)
    {
        var total = 0f;
        var idx = 0;
        while (idx < span.Length)
        {
            var cp = DecodeCodePointAt(span, idx, out var step);
            idx += step;
            if (cp is 0xFE0E or 0xFE0F or 0x200D)
            {
                continue;
            }
            if (FontFallbackResolver.IsEmojiCodePoint(cp) || FontFallbackResolver.IsCjkOrWideCodePoint(cp))
            {
                total += fontSize;
            }
            else if (cp is ' ' or 'i' or 'l' or 'I' or '.' or ',' or ':' or ';' or '!' or '|' or '\'' or '`' or 't' or 'f' or 'j' or 'r')
            {
                total += fontSize * 0.35f;
            }
            else if (cp is 'W' or 'M' or 'm' or 'w' or '@' or '%')
            {
                total += fontSize * 0.85f;
            }
            else
            {
                total += fontSize * 0.58f;
            }
        }
        return total;
    }

    private static bool IsIgnorableWhitespace(int firstCp, int utf16Len)
        => utf16Len == 1 && firstCp is ' ' or '\t' or '\r' or '\n' or 0xFE0E or 0xFE0F or 0x200D or 0x200B;

    private static uint ComputeFnv1a32(ReadOnlySpan<char> chars)
    {
        var hash = 2166136261u;
        for (var i = 0; i < chars.Length; i++)
        {
            var ch = (uint)chars[i];
            hash ^= ch & 0xFFu;
            hash *= 16777619u;
            hash ^= (ch >> 8) & 0xFFu;
            hash *= 16777619u;
        }
        return hash;
    }
}
