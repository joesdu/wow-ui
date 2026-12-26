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
    private const int MaxGlyphMetricsCacheEntries = 8192;
    private const uint CanvasGlyphKeyTag = 0b101u;

    private readonly Lock _lock = new();
    private readonly INativeWebGl2GpuBridge _bridge;
    private readonly ManagedFallbackTextEngine _fallback;
    private readonly HashSet<string> _customByteFamilies = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, ushort> _familyAtoms = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<AdvanceCacheKey, float> _advanceCache = new();
    private readonly Dictionary<MeasureCacheKey, TextMetrics> _measureCache = new();
    private readonly Dictionary<RichMeasureCacheKey, RichTextMetrics> _richMeasureCache = new();
    private readonly Dictionary<ulong, CachedCanvasGlyph> _glyphMetricsCache = new();

    private ushort _nextFamilyAtom;
    private bool _disposed;

    private readonly record struct AdvanceCacheKey(
        string Text,
        string Family,
        int FontSizeDeciPx,
        int FontWeight,
        bool Italic);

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

    public BrowserCanvasTextEngine(
        INativeWebGl2GpuBridge bridge,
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
    /// <see cref="NativeRenderSurfaceKind.WebGl2"/> bridge.
    /// </summary>
    public static bool TryCreate(
        in NativeRenderSurface surface,
        FontRegistryOptions? options,
        [NotNullWhen(true)] out BrowserCanvasTextEngine? engine)
    {
        if (surface.Kind == NativeRenderSurfaceKind.WebGl2 && surface.WebGl2Bridge is { } bridge)
        {
            engine = new BrowserCanvasTextEngine(bridge, options, isHeadless: false);
            return true;
        }

        engine = null;
        return false;
    }

    /// <summary>Attempts to create a <see cref="BrowserCanvasTextEngine"/> directly from <paramref name="bridge"/>.</summary>
    public static bool TryCreate(
        INativeWebGl2GpuBridge? bridge,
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

    bool ITextMeasurer.IsNativeBacked => !_disposed && (_bridge.SupportsCanvasTypography || ((ITextMeasurer)_fallback).IsNativeBacked);

    TextMetrics ITextMeasurer.Measure(in TextMeasureRequest request) => MeasureText(in request);

    /// <inheritdoc />
    public int RegisteredFontCount => _fallback.RegisteredFontCount;

    /// <inheritdoc />
    public int DeferredFontCount => _fallback.DeferredFontCount;

    /// <inheritdoc />
    public bool IsCjkLoaded => _bridge.SupportsCanvasTypography || _fallback.IsCjkLoaded;

    /// <inheritdoc />
    public bool IsEmojiLoaded => _bridge.SupportsCanvasTypography || _fallback.IsEmojiLoaded;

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
    public bool EnsureCjkFontsLoaded() => _fallback.EnsureCjkFontsLoaded() || _bridge.SupportsCanvasTypography;

    /// <inheritdoc />
    public bool EnsureEmojiFontsLoaded() => _fallback.EnsureEmojiFontsLoaded() || _bridge.SupportsCanvasTypography;

    /// <inheritdoc />
    public TextMetrics MeasureText(in TextMeasureRequest request)
    {
        if (!_bridge.SupportsCanvasTypography)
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
                request.OverflowWrap);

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
        if (!_bridge.SupportsCanvasTypography)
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
        if (!_bridge.SupportsCanvasTypography)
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
        if (!_bridge.SupportsCanvasTypography)
        {
            return _fallback.MeasureSelectionRects(text, utf16Start, utf16End, fontSize, maxWidth, style, destination);
        }
        return EstimatedTextCaretMeasurer.MeasureSelectionRects(text, utf16Start, utf16End, fontSize, maxWidth, style, destination, this);
    }

    /// <inheritdoc />
    public int HitTestCaretIndex(string text, float x, float y, float fontSize, float maxWidth, TextParagraphStyle? style)
    {
        if (!_bridge.SupportsCanvasTypography)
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

        if (!_bridge.SupportsCanvasTypography)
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

            var clusters = new List<CanvasStyledCluster>(Math.Max(16, text?.Length ?? 16));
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
                    if (cl.FirstCodePoint is '\r' or '\n')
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

    /// <inheritdoc />
    public void TrimCaches()
    {
        lock (_lock)
        {
            ClearCanvasCachesLocked();
            _advanceCache.TrimExcess();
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

        if (!string.IsNullOrWhiteSpace(rawFamily) && _customByteFamilies.Contains(rawFamily))
        {
            return true;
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
                    MathF.Round(originPhysX + cachedMetrics.BearingXPhys),
                    MathF.Round(baselinePhysY + cachedMetrics.BearingYPhys),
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
                            MathF.Round(originPhysX + gm.BearingXPhys),
                            MathF.Round(baselinePhysY + gm.BearingYPhys),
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

    private TextMetrics MeasureWithCanvasLocked(
        in TextMeasureRequest request,
        string text,
        float fontSize,
        string family)
    {
        var naturalLineH = fontSize * 1.35f;
        var asc = fontSize * 0.80f;
        var lineHeight = request.LineHeight > 0f
            ? fontSize * request.LineHeight
            : naturalLineH;
        var baseline = request.LineHeight > 0f
            ? asc + (lineHeight - naturalLineH) * 0.5f
            : asc;

        if (string.IsNullOrEmpty(text))
        {
            return new TextMetrics(0f, lineHeight, baseline, 1, 0f, 0f);
        }

        var clusters = new List<CanvasStyledCluster>(text.Length);
        AppendTextRunClustersLocked(
            text,
            baseUtf16Offset: 0,
            fontSize,
            request.FontWeight,
            TextFontStyle.Normal,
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

        var unwrappedLines = BuildWrappedClusterLines(clusters, fontSize, float.PositiveInfinity, style);
        var maxIntrinsic = 0f;
        for (var i = 0; i < unwrappedLines.Count; i++)
        {
            if (unwrappedLines[i].WidthLogical > maxIntrinsic)
            {
                maxIntrinsic = unwrappedLines[i].WidthLogical;
            }
        }

        var minIntrinsic = ComputeMinIntrinsicWidth(clusters, request.LetterSpacing, request.WordBreak, request.OverflowWrap);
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

        var naturalH = fontSize * 1.35f;
        var asc = fontSize * 0.80f;
        var lineH = lineHeightMultiplier > 0f ? fontSize * lineHeightMultiplier : naturalH;
        var ascent = lineHeightMultiplier > 0f ? asc + (lineH - naturalH) * 0.5f : asc;
        var isItalic = fontStyle == TextFontStyle.Italic;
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

        var ellipsisClusters = new List<CanvasStyledCluster>(ellipsisText.Length);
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

    private static List<CanvasLaidOutLine> BuildWrappedClusterLines(
        List<CanvasStyledCluster> clusters,
        float baseFontSize,
        float maxWidthLogical,
        TextParagraphStyle? style)
    {
        var lines = new List<CanvasLaidOutLine>(4);
        var hasConstraint = float.IsFinite(maxWidthLogical) && maxWidthLogical > 0f;
        var letterSpacing = style?.LetterSpacing ?? 0f;
        var breakAll = (style?.WordBreak ?? CssWordBreak.Normal) == CssWordBreak.BreakAll;

        var lineStart = 0;
        var curW = 0f;
        var maxH = baseFontSize * 1.35f;
        var maxAsc = baseFontSize * 0.80f;
        var lastBreakCluster = -1;
        var widthAtLastBreak = 0f;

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

            var isSpace = cl.FirstCodePoint <= 0xFFFF && char.IsWhiteSpace((char)cl.FirstCodePoint);
            var isWide = cl.IsEmoji || (cl.FirstCodePoint <= 0xFFFF && FontFallbackResolver.IsCjkOrWideChar((char)cl.FirstCodePoint));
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
                    var brk = clusters[lastBreakCluster];
                    var brkIsSpace = brk.FirstCodePoint <= 0xFFFF && char.IsWhiteSpace((char)brk.FirstCodePoint);
                    var count = lastBreakCluster - lineStart + (brkIsSpace ? 0 : 1);
                    if (count <= 0)
                    {
                        count = i - lineStart;
                        lines.Add(new CanvasLaidOutLine(lineStart, count, curW, maxH, maxAsc));
                        lineStart = i;
                    }
                    else
                    {
                        var lineW = brkIsSpace ? widthAtLastBreak : widthAtLastBreak + brk.AdvanceLogical;
                        lines.Add(new CanvasLaidOutLine(lineStart, count, lineW, maxH, maxAsc));
                        lineStart += count;
                        while (lineStart < i
                            && clusters[lineStart].FirstCodePoint <= 0xFFFF
                            && char.IsWhiteSpace((char)clusters[lineStart].FirstCodePoint))
                        {
                            lineStart++;
                        }
                    }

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
                    lines.Add(new CanvasLaidOutLine(lineStart, i - lineStart, curW, maxH, maxAsc));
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
            lines.Add(new CanvasLaidOutLine(lineStart, clusters.Count - lineStart, curW, maxH, maxAsc));
        }

        return lines;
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

            if (cl.IsEmoji || (cp <= 0xFFFF && FontFallbackResolver.IsCjkOrWideChar((char)cp)))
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
            if (FontFallbackResolver.IsEmojiCodePoint(cp) || (cp >= 0x2E80 && cp <= 0xFFEF) || (cp >= 0x20000 && cp <= 0x3FFFF))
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
