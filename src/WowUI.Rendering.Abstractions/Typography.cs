using System.Globalization;
using WowUI.Core;
using WowUI.Layout;
using WowUI.Style;

namespace WowUI.Rendering.Abstractions;

/// <summary>Slant style for a text paragraph or inline span run.</summary>
public enum TextFontStyle : byte
{
    Normal = 0,
    Italic = 1
}

/// <summary>Horizontal paragraph alignment.</summary>
public enum TextAlignment : byte
{
    Left = 0,
    Center = 1,
    Right = 2,
    Justify = 3,
    Start = 4,
    End = 5
}

/// <summary>Vertical placement mode of a paragraph relative to its draw rectangle.</summary>
public enum TextBaselineAlignment : byte
{
    /// <summary>Places the top of the paragraph at <c>Rect.Y</c> (default).</summary>
    Top = 0,

    /// <summary>Aligns the paragraph's alphabetic baseline to <c>Rect.Y + TargetBaselineOffset</c> (or centers within <c>Rect.Height</c> when offset is NaN).</summary>
    Alphabetic = 1,

    /// <summary>Aligns the paragraph's ideographic (CJK) baseline to <c>Rect.Y + TargetBaselineOffset</c> (or centers within <c>Rect.Height</c> when offset is NaN).</summary>
    Ideographic = 2,

    /// <summary>Vertically centers the laid-out paragraph within <c>Rect.Height</c>.</summary>
    Middle = 3
}

/// <summary>Bitmask of text decoration lines applied to a paragraph or inline span.</summary>
[Flags]
public enum TextDecorations : byte
{
    None = 0,
    Underline = 1 << 0,
    Overline = 1 << 1,
    LineThrough = 1 << 2
}

/// <summary>
/// A styled inline text run inside a multi-style paragraph.
/// Unspecified fields (<c>ColorRgba == 0</c>, <c>FontSize &lt;= 0</c>, <c>FontWeight &lt;= 0</c>, <c>FontFamily == null</c>)
/// inherit from the parent <see cref="TextParagraphStyle"/> and command defaults.
/// </summary>
public readonly record struct TextSpanRun(
    string Text,
    uint ColorRgba = 0u,
    float FontSize = 0f,
    int FontWeight = 0,
    TextFontStyle FontStyle = TextFontStyle.Normal,
    string? FontFamily = null,
    uint BackgroundRgba = 0u,
    float LineHeight = 0f,
    TextDecorations Decorations = TextDecorations.None,
    uint DecorationColorRgba = 0u);

/// <summary>
/// Rich paragraph typography options carried by <see cref="DisplayListCommand"/> for multi-style spans,
/// ellipsis truncation, line clamping, font fallback chains, and baseline alignment.
/// </summary>
public sealed class TextParagraphStyle
{
    private bool _isFrozen;
    private readonly int _fontWeight = 400;
    private readonly float _lineHeight;

    /// <summary>Shared immutable default paragraph style instance.</summary>
    public static TextParagraphStyle Default { get; } = new TextParagraphStyle().CreateImmutableSnapshot();

    internal bool HasExplicitFontWeight { get; init; }
    internal bool HasExplicitLineHeight { get; init; }

    public int FontWeight
    {
        get => _fontWeight;
        init
        {
            _fontWeight = value;
            HasExplicitFontWeight = true;
        }
    }

    public TextFontStyle FontStyle { get; init; } = TextFontStyle.Normal;

    public float LineHeight
    {
        get => _lineHeight;
        init
        {
            _lineHeight = value;
            HasExplicitLineHeight = true;
        }
    }

    public uint MaxLines { get; init; }
    public string? Ellipsis { get; init; }
    public string? FontFamily { get; init; }
    public IReadOnlyList<string>? FontFallbackChain { get; init; }
    public TextAlignment Alignment { get; init; } = TextAlignment.Left;
    public TextBaselineAlignment BaselineAlignment { get; init; } = TextBaselineAlignment.Top;
    public float TargetBaselineOffset { get; init; } = float.NaN;
    public TextDecorations Decorations { get; init; } = TextDecorations.None;
    public uint DecorationColorRgba { get; init; }
    public float LetterSpacing { get; init; }
    public TextShadowToken TextShadow { get; init; }
    public CssWordBreak WordBreak { get; init; } = CssWordBreak.Normal;
    public CssOverflowWrap OverflowWrap { get; init; } = CssOverflowWrap.Normal;
    public IReadOnlyList<TextSpanRun>? Spans { get; init; }

    /// <summary>
    /// Returns an immutable snapshot of this style whose <see cref="Spans"/> and <see cref="FontFallbackChain"/>
    /// are defensively copied into private arrays so subsequent caller mutations cannot race with a Raster thread.
    /// Already-frozen instances return <c>this</c> with zero allocation.
    /// </summary>
    public TextParagraphStyle CreateImmutableSnapshot()
    {
        if (_isFrozen) return this;

        string[]? frozenFallback = null;
        if (FontFallbackChain is { Count: > 0 } fc)
        {
            frozenFallback = new string[fc.Count];
            for (var i = 0; i < fc.Count; i++) frozenFallback[i] = fc[i];
        }

        TextSpanRun[]? frozenSpans = null;
        if (Spans is { Count: > 0 } sp)
        {
            frozenSpans = new TextSpanRun[sp.Count];
            for (var i = 0; i < sp.Count; i++) frozenSpans[i] = sp[i];
        }

        return new TextParagraphStyle
        {
            _isFrozen = true,
            FontWeight = FontWeight,
            HasExplicitFontWeight = HasExplicitFontWeight,
            FontStyle = FontStyle,
            LineHeight = LineHeight,
            HasExplicitLineHeight = HasExplicitLineHeight,
            MaxLines = MaxLines,
            Ellipsis = Ellipsis,
            FontFamily = FontFamily,
            FontFallbackChain = frozenFallback,
            Alignment = Alignment,
            BaselineAlignment = BaselineAlignment,
            TargetBaselineOffset = TargetBaselineOffset,
            Decorations = Decorations,
            DecorationColorRgba = DecorationColorRgba,
            LetterSpacing = LetterSpacing,
            TextShadow = TextShadow,
            WordBreak = WordBreak,
            OverflowWrap = OverflowWrap,
            Spans = frozenSpans
        };
    }

    /// <summary>Creates a shallow copy of this style with the specified baseline alignment and target offset.</summary>
    public TextParagraphStyle WithBaselineAlignment(TextBaselineAlignment alignment, float targetBaselineOffset = float.NaN) => new()
    {
        _isFrozen = _isFrozen,
        FontWeight = FontWeight,
        HasExplicitFontWeight = HasExplicitFontWeight,
        FontStyle = FontStyle,
        LineHeight = LineHeight,
        HasExplicitLineHeight = HasExplicitLineHeight,
        MaxLines = MaxLines,
        Ellipsis = Ellipsis,
        FontFamily = FontFamily,
        FontFallbackChain = FontFallbackChain,
        Alignment = Alignment,
        BaselineAlignment = alignment,
        TargetBaselineOffset = targetBaselineOffset,
        Decorations = Decorations,
        DecorationColorRgba = DecorationColorRgba,
        LetterSpacing = LetterSpacing,
        TextShadow = TextShadow,
        WordBreak = WordBreak,
        OverflowWrap = OverflowWrap,
        Spans = Spans
    };

    /// <summary>Creates a shallow copy of this style with the specified inline spans.</summary>
    public TextParagraphStyle WithSpans(IReadOnlyList<TextSpanRun> spans) => new()
    {
        FontWeight = FontWeight,
        HasExplicitFontWeight = HasExplicitFontWeight,
        FontStyle = FontStyle,
        LineHeight = LineHeight,
        HasExplicitLineHeight = HasExplicitLineHeight,
        MaxLines = MaxLines,
        Ellipsis = Ellipsis,
        FontFamily = FontFamily,
        FontFallbackChain = FontFallbackChain,
        Alignment = Alignment,
        BaselineAlignment = BaselineAlignment,
        TargetBaselineOffset = TargetBaselineOffset,
        Decorations = Decorations,
        DecorationColorRgba = DecorationColorRgba,
        LetterSpacing = LetterSpacing,
        TextShadow = TextShadow,
        WordBreak = WordBreak,
        OverflowWrap = OverflowWrap,
        Spans = spans
    };

    /// <summary>Concatenates all inline span text into a single plain string (for fallback/headless paths).</summary>
    public static string ConcatenateSpans(IReadOnlyList<TextSpanRun> spans)
    {
        if (spans.Count == 0) return string.Empty;
        if (spans.Count == 1) return spans[0].Text ?? string.Empty;

        var totalLength = 0;
        for (var i = 0; i < spans.Count; i++)
        {
            totalLength += spans[i].Text?.Length ?? 0;
        }

        if (totalLength == 0) return string.Empty;
        return string.Create(totalLength, spans, static (dst, list) =>
        {
            var pos = 0;
            for (var i = 0; i < list.Count; i++)
            {
                var text = list[i].Text;
                if (string.IsNullOrEmpty(text)) continue;
                text.AsSpan().CopyTo(dst[pos..]);
                pos += text.Length;
            }
        });
    }

    /// <summary>Zero-allocation structural value comparison across all typography fields, fallback chains, and inline spans.</summary>
    public bool ValueEquals(TextParagraphStyle? other)
    {
        if (ReferenceEquals(this, other)) return true;
        if (other is null) return false;

        if (FontWeight != other.FontWeight
            || FontStyle != other.FontStyle
            || LineHeight != other.LineHeight
            || MaxLines != other.MaxLines
            || Alignment != other.Alignment
            || BaselineAlignment != other.BaselineAlignment
            || !TargetBaselineOffset.Equals(other.TargetBaselineOffset)
            || Decorations != other.Decorations
            || DecorationColorRgba != other.DecorationColorRgba
            || LetterSpacing != other.LetterSpacing
            || WordBreak != other.WordBreak
            || OverflowWrap != other.OverflowWrap
            || TextShadow != other.TextShadow
            || !string.Equals(Ellipsis, other.Ellipsis, StringComparison.Ordinal)
            || !string.Equals(FontFamily, other.FontFamily, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        var fcCount = FontFallbackChain?.Count ?? 0;
        var otherFcCount = other.FontFallbackChain?.Count ?? 0;
        if (fcCount != otherFcCount) return false;
        for (var i = 0; i < fcCount; i++)
        {
            if (!string.Equals(FontFallbackChain![i], other.FontFallbackChain![i], StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }
        }

        var spanCount = Spans?.Count ?? 0;
        var otherSpanCount = other.Spans?.Count ?? 0;
        if (spanCount != otherSpanCount) return false;
        for (var i = 0; i < spanCount; i++)
        {
            if (Spans![i] != other.Spans![i])
            {
                return false;
            }
        }

        return true;
    }
}

/// <summary>Measured geometry for a styled or multi-span paragraph, including alphabetic/ideographic baselines and truncation state.</summary>
public readonly record struct RichTextMetrics(
    float Width,
    float Height,
    float AlphabeticBaseline,
    float IdeographicBaseline,
    int LineCount,
    float MinIntrinsicWidth,
    float MaxIntrinsicWidth,
    bool DidExceedMaxLines);

/// <summary>Optional backend interface providing native metrics for multi-style/truncated/baseline-aligned paragraphs.</summary>
public interface IRichTextMeasurer
{
    RichTextMetrics MeasureRichText(string? plainText, float defaultFontSize, float maxWidth, TextParagraphStyle? style);
}

/// <summary>Measured caret position and line height relative to a paragraph's top-left draw origin.</summary>
public readonly record struct TextCaretGeometry(
    float X,
    float Y,
    float Height,
    float ParagraphHeight);

/// <summary>
/// Optional backend interface computing exact caret geometry, multi-line selection rectangles,
/// and pointer-to-caret hit-testing against shaped paragraphs.
/// </summary>
public interface ITextCaretMeasurer
{
    /// <summary>Computes caret position and height relative to paragraph origin <c>(0, 0)</c> for UTF-16 offset <paramref name="utf16CaretIndex"/>.</summary>
    TextCaretGeometry MeasureCaret(string text, int utf16CaretIndex, float fontSize, float maxWidth, TextParagraphStyle? style);

    /// <summary>Computes selection rectangles relative to paragraph origin <c>(0, 0)</c> for UTF-16 range <c>[utf16Start, utf16End)</c>.</summary>
    int MeasureSelectionRects(string text, int utf16Start, int utf16End, float fontSize, float maxWidth, TextParagraphStyle? style, Span<LayoutRect> destination);

    /// <summary>Maps paragraph-local coordinates <c>(x, y)</c> to the closest grapheme-cluster UTF-16 offset.</summary>
    int HitTestCaretIndex(string text, float x, float y, float fontSize, float maxWidth, TextParagraphStyle? style);
}

/// <summary>
/// Pure C# headless caret/selection geometry calculator aligned with <see cref="EstimatedTextMeasurer"/>
/// supporting hard line breaks, greedy word wrapping, horizontal alignment, and grapheme-safe hit-testing.
/// </summary>
public static class EstimatedTextCaretMeasurer
{
    private readonly record struct WrappedLine(int Start, int End, int EndWithNewline, float Top, float Height, float Width, float Left);

    /// <summary>Computes caret geometry relative to paragraph origin <c>(0, 0)</c> using <paramref name="measurer"/>.</summary>
    public static TextCaretGeometry MeasureCaret(
        string text,
        int utf16CaretIndex,
        float fontSize,
        float maxWidth,
        TextParagraphStyle? style,
        ITextMeasurer? measurer = null)
    {
        var effectiveMeasurer = measurer ?? EstimatedTextMeasurer.Instance;
        var baseSize = fontSize > 0f ? fontSize : 14f;
        var baseWeight = style is { FontWeight: > 0 } ? style.FontWeight : 400;
        var baseLineHeight = style?.LineHeight ?? 0f;
        var family = style?.FontFamily;
        var align = style?.Alignment ?? TextAlignment.Left;
        var letterSpacing = style?.LetterSpacing ?? 0f;
        var wordBreak = style?.WordBreak ?? CssWordBreak.Normal;
        var overflowWrap = style?.OverflowWrap ?? CssOverflowWrap.Normal;
        var fontStyle = ToCssFontStyle(style?.FontStyle ?? TextFontStyle.Normal);
        var singleLineHeight = MeasureSingleLineHeight(effectiveMeasurer, baseSize, baseWeight, baseLineHeight, family, fontStyle);

        if (string.IsNullOrEmpty(text))
        {
            var emptyX = ComputeAlignedLineLeft(0f, maxWidth, align);
            return new TextCaretGeometry(emptyX, 0f, singleLineHeight, singleLineHeight);
        }

        var clamped = Math.Clamp(utf16CaretIndex, 0, text.Length);

        // Single-line fast path (zero line-list allocation when no newline and fits within maxWidth).
        if (text.IndexOf('\n') < 0)
        {
            var fullW = MeasureUnwrappedWidth(effectiveMeasurer, text, baseSize, baseWeight, baseLineHeight, family, letterSpacing, wordBreak, overflowWrap, fontStyle);
            var hasConstraint = float.IsFinite(maxWidth) && maxWidth > 0f;
            if (!hasConstraint || fullW <= maxWidth)
            {
                var left = ComputeAlignedLineLeft(fullW, maxWidth, align);
                var offsetX = clamped == 0
                    ? 0f
                    : (clamped == text.Length
                        ? fullW
                        : MeasureCaretAdvanceInLine(effectiveMeasurer, text, 0, text.Length, clamped, baseSize, baseWeight, baseLineHeight, family, letterSpacing, wordBreak, overflowWrap, fontStyle));
                return new TextCaretGeometry(left + offsetX, 0f, singleLineHeight, singleLineHeight);
            }
        }

        var lines = BuildWrappedLines(text, baseSize, maxWidth, baseWeight, baseLineHeight, family, align, singleLineHeight, effectiveMeasurer, letterSpacing, wordBreak, overflowWrap, fontStyle);
        var paraHeight = lines.Count * singleLineHeight;

        var lineIdx = FindLineForOffset(lines, clamped, text);
        var line = lines[lineIdx];
        var xOffset = clamped <= line.Start
            ? 0f
            : (clamped >= line.End
                ? line.Width
                : MeasureCaretAdvanceInLine(effectiveMeasurer, text, line.Start, line.End, clamped, baseSize, baseWeight, baseLineHeight, family, letterSpacing, wordBreak, overflowWrap, fontStyle));

        return new TextCaretGeometry(line.Left + xOffset, line.Top, line.Height, paraHeight);
    }

    /// <summary>Computes multi-line selection highlight rectangles relative to paragraph origin <c>(0, 0)</c>.</summary>
    public static int MeasureSelectionRects(
        string text,
        int utf16Start,
        int utf16End,
        float fontSize,
        float maxWidth,
        TextParagraphStyle? style,
        Span<LayoutRect> destination,
        ITextMeasurer? measurer = null)
    {
        if (destination.IsEmpty || string.IsNullOrEmpty(text)) return 0;

        var start = Math.Clamp(Math.Min(utf16Start, utf16End), 0, text.Length);
        var end = Math.Clamp(Math.Max(utf16Start, utf16End), start, text.Length);
        if (end <= start) return 0;

        var effectiveMeasurer = measurer ?? EstimatedTextMeasurer.Instance;
        var baseSize = fontSize > 0f ? fontSize : 14f;
        var baseWeight = style is { FontWeight: > 0 } ? style.FontWeight : 400;
        var baseLineHeight = style?.LineHeight ?? 0f;
        var family = style?.FontFamily;
        var align = style?.Alignment ?? TextAlignment.Left;
        var letterSpacing = style?.LetterSpacing ?? 0f;
        var wordBreak = style?.WordBreak ?? CssWordBreak.Normal;
        var overflowWrap = style?.OverflowWrap ?? CssOverflowWrap.Normal;
        var fontStyle = ToCssFontStyle(style?.FontStyle ?? TextFontStyle.Normal);
        var singleLineHeight = MeasureSingleLineHeight(effectiveMeasurer, baseSize, baseWeight, baseLineHeight, family, fontStyle);

        if (text.IndexOf('\n') < 0)
        {
            var fullW = MeasureUnwrappedWidth(effectiveMeasurer, text, baseSize, baseWeight, baseLineHeight, family, letterSpacing, wordBreak, overflowWrap, fontStyle);
            var hasConstraint = float.IsFinite(maxWidth) && maxWidth > 0f;
            if (!hasConstraint || fullW <= maxWidth)
            {
                var left = ComputeAlignedLineLeft(fullW, maxWidth, align);
                var x0 = start == 0 ? 0f : MeasureCaretAdvanceInLine(effectiveMeasurer, text, 0, text.Length, start, baseSize, baseWeight, baseLineHeight, family, letterSpacing, wordBreak, overflowWrap, fontStyle);
                var x1 = end == text.Length ? fullW : MeasureCaretAdvanceInLine(effectiveMeasurer, text, 0, text.Length, end, baseSize, baseWeight, baseLineHeight, family, letterSpacing, wordBreak, overflowWrap, fontStyle);
                destination[0] = new LayoutRect(left + x0, 0f, MathF.Max(1f, x1 - x0), singleLineHeight);
                return 1;
            }
        }

        var lines = BuildWrappedLines(text, baseSize, maxWidth, baseWeight, baseLineHeight, family, align, singleLineHeight, effectiveMeasurer, letterSpacing, wordBreak, overflowWrap, fontStyle);
        var written = 0;
        for (var i = 0; i < lines.Count && written < destination.Length; i++)
        {
            var line = lines[i];
            if (end <= line.Start) break;
            if (start >= line.EndWithNewline) continue;

            var segStart = Math.Max(start, line.Start);
            var segEnd = Math.Min(end, line.End);
            var x0 = segStart <= line.Start
                ? 0f
                : MeasureCaretAdvanceInLine(effectiveMeasurer, text, line.Start, line.End, segStart, baseSize, baseWeight, baseLineHeight, family, letterSpacing, wordBreak, overflowWrap, fontStyle);
            var x1 = segEnd >= line.End
                ? line.Width
                : MeasureCaretAdvanceInLine(effectiveMeasurer, text, line.Start, line.End, segEnd, baseSize, baseWeight, baseLineHeight, family, letterSpacing, wordBreak, overflowWrap, fontStyle);
            var width = MathF.Max(end > line.End ? baseSize * 0.35f : 1f, x1 - x0);
            destination[written++] = new LayoutRect(line.Left + x0, line.Top, width, line.Height);
        }

        return written;
    }

    /// <summary>Maps paragraph-local coordinates <c>(x, y)</c> to the closest grapheme-aligned UTF-16 offset.</summary>
    public static int HitTestCaretIndex(
        string text,
        float x,
        float y,
        float fontSize,
        float maxWidth,
        TextParagraphStyle? style,
        ITextMeasurer? measurer = null)
    {
        if (string.IsNullOrEmpty(text)) return 0;

        var effectiveMeasurer = measurer ?? EstimatedTextMeasurer.Instance;
        var baseSize = fontSize > 0f ? fontSize : 14f;
        var baseWeight = style is { FontWeight: > 0 } ? style.FontWeight : 400;
        var baseLineHeight = style?.LineHeight ?? 0f;
        var family = style?.FontFamily;
        var align = style?.Alignment ?? TextAlignment.Left;
        var letterSpacing = style?.LetterSpacing ?? 0f;
        var wordBreak = style?.WordBreak ?? CssWordBreak.Normal;
        var overflowWrap = style?.OverflowWrap ?? CssOverflowWrap.Normal;
        var fontStyle = ToCssFontStyle(style?.FontStyle ?? TextFontStyle.Normal);
        var singleLineHeight = MeasureSingleLineHeight(effectiveMeasurer, baseSize, baseWeight, baseLineHeight, family, fontStyle);

        var lines = BuildWrappedLines(text, baseSize, maxWidth, baseWeight, baseLineHeight, family, align, singleLineHeight, effectiveMeasurer, letterSpacing, wordBreak, overflowWrap, fontStyle);
        if (lines.Count == 0) return 0;

        var lineIdx = y <= 0f
            ? 0
            : Math.Clamp((int)(y / MathF.Max(1f, singleLineHeight)), 0, lines.Count - 1);
        var line = lines[lineIdx];

        return HitTestLineCaretIndex(
            effectiveMeasurer,
            text,
            line.Start,
            line.End,
            line.Width,
            x - line.Left,
            baseSize,
            baseWeight,
            baseLineHeight,
            family,
            letterSpacing,
            wordBreak,
            overflowWrap,
            fontStyle);
    }

    /// <summary>
    /// Binary-searches (<c>O(log L)</c>) the closest grapheme-aligned UTF-16 caret offset for line-local X coordinate
    /// <paramref name="localX"/> within <c>text[lineStart..lineEnd]</c>.
    /// </summary>
    public static int HitTestLineCaretIndex(
        ITextMeasurer measurer,
        string text,
        int lineStart,
        int lineEnd,
        float lineWidth,
        float localX,
        float fontSize,
        int fontWeight,
        float lineHeight,
        string? fontFamily,
        float letterSpacing = 0f,
        CssWordBreak wordBreak = CssWordBreak.Normal,
        CssOverflowWrap overflowWrap = CssOverflowWrap.Normal,
        CssFontStyle fontStyle = CssFontStyle.Normal)
    {
        if (localX <= 0f || lineEnd <= lineStart) return lineStart;
        var totalW = lineWidth > 0f
            ? lineWidth
            : MeasurePrefixWidth(measurer, text, lineStart, lineEnd - lineStart, fontSize, fontWeight, lineHeight, fontFamily, letterSpacing, wordBreak, overflowWrap, fontStyle);
        if (localX >= totalW)
        {
            var prevBeforeEnd = PreviousGraphemeBoundaryInLine(text, lineStart, lineEnd);
            var prevX = prevBeforeEnd <= lineStart
                ? 0f
                : MeasureCaretAdvanceInLine(measurer, text, lineStart, lineEnd, prevBeforeEnd, fontSize, fontWeight, lineHeight, fontFamily, letterSpacing, wordBreak, overflowWrap, fontStyle);
            return localX < (prevX + totalW) * 0.5f ? prevBeforeEnd : lineEnd;
        }

        var lo = lineStart;
        var hi = lineEnd;
        var loX = 0f;
        var hiX = totalW;
        while (lo < hi)
        {
            var probe = lo + ((hi - lo) >> 1);
            var mid = SnapToGraphemeBoundaryInLine(text, lineStart, lineEnd, probe);
            if (mid <= lo)
            {
                mid = NextGraphemeBoundaryInLine(text, lineEnd, lo);
            }
            if (mid >= hi)
            {
                return localX < (loX + hiX) * 0.5f ? lo : hi;
            }

            var midX = MeasureCaretAdvanceInLine(measurer, text, lineStart, lineEnd, mid, fontSize, fontWeight, lineHeight, fontFamily, letterSpacing, wordBreak, overflowWrap, fontStyle);
            if (localX < midX)
            {
                hi = mid;
                hiX = midX;
            }
            else
            {
                lo = mid;
                loX = midX;
            }
        }

        return lo;
    }

    /// <summary>Computes the horizontal origin offset for a line of <paramref name="lineWidth"/> inside <paramref name="maxWidth"/> under <paramref name="alignment"/>.</summary>
    public static float ComputeAlignedLineLeft(float lineWidth, float maxWidth, TextAlignment alignment)
    {
        if (!float.IsFinite(maxWidth) || maxWidth <= 0f) return 0f;
        return alignment switch
        {
            TextAlignment.Center => MathF.Max(0f, (maxWidth - lineWidth) * 0.5f),
            TextAlignment.Right or TextAlignment.End => MathF.Max(0f, maxWidth - lineWidth),
            _ => 0f
        };
    }

    internal static CssFontStyle ToCssFontStyle(TextFontStyle fontStyle)
        => fontStyle == TextFontStyle.Italic ? CssFontStyle.Italic : CssFontStyle.Normal;

    private static float MeasureSingleLineHeight(
        ITextMeasurer measurer,
        float fontSize,
        int fontWeight,
        float lineHeight,
        string? fontFamily,
        CssFontStyle fontStyle = CssFontStyle.Normal)
    {
        var req = new TextMeasureRequest(
            string.Empty,
            fontSize,
            float.PositiveInfinity,
            fontWeight,
            lineHeight,
            fontFamily,
            FontStyle: fontStyle);
        var metrics = measurer.Measure(in req);
        return metrics.Height > 0f ? metrics.Height : (lineHeight > 0f ? fontSize * lineHeight : fontSize * 1.4f);
    }

    /// <summary>Measures the exact advance width of a single unwrapped run including any trailing whitespace.</summary>
    public static float MeasureUnwrappedWidth(
        ITextMeasurer measurer,
        string text,
        float fontSize,
        int fontWeight,
        float lineHeight,
        string? fontFamily,
        float letterSpacing = 0f,
        CssWordBreak wordBreak = CssWordBreak.Normal,
        CssOverflowWrap overflowWrap = CssOverflowWrap.Normal,
        CssFontStyle fontStyle = CssFontStyle.Normal)
    {
        if (string.IsNullOrEmpty(text)) return 0f;
        if (measurer is EstimatedTextMeasurer)
        {
            return EstimatedTextMeasurer.MeasureUnwrappedSpan(text.AsSpan(), fontSize, letterSpacing);
        }

        if (char.IsWhiteSpace(text[^1]))
        {
            // Appending a visible sentinel guarantees trailing spaces are never trimmed by native paragraph measurers.
            var probeReq = new TextMeasureRequest(text + "i", fontSize, float.PositiveInfinity, fontWeight, lineHeight, fontFamily, letterSpacing, wordBreak, overflowWrap, fontStyle);
            var sentinelReq = new TextMeasureRequest("i", fontSize, float.PositiveInfinity, fontWeight, lineHeight, fontFamily, 0f, wordBreak, overflowWrap, fontStyle);
            var withProbe = measurer.Measure(in probeReq);
            var onlyProbe = measurer.Measure(in sentinelReq);
            return MathF.Max(0f, MathF.Max(withProbe.Width, withProbe.MaxIntrinsicWidth) - MathF.Max(onlyProbe.Width, onlyProbe.MaxIntrinsicWidth) - letterSpacing);
        }

        var req = new TextMeasureRequest(text, fontSize, float.PositiveInfinity, fontWeight, lineHeight, fontFamily, letterSpacing, wordBreak, overflowWrap, fontStyle);
        var m = measurer.Measure(in req);
        return MathF.Max(m.Width, m.MaxIntrinsicWidth);
    }

    /// <summary>Measures the advance width of substring <c>text[start..(start+length)]</c> without trailing-whitespace trimming.</summary>
    public static float MeasurePrefixWidth(
        ITextMeasurer measurer,
        string text,
        int start,
        int length,
        float fontSize,
        int fontWeight,
        float lineHeight,
        string? fontFamily,
        float letterSpacing = 0f,
        CssWordBreak wordBreak = CssWordBreak.Normal,
        CssOverflowWrap overflowWrap = CssOverflowWrap.Normal,
        CssFontStyle fontStyle = CssFontStyle.Normal)
    {
        if (length <= 0 || start >= text.Length) return 0f;
        var clampedLen = Math.Min(length, text.Length - start);
        if (measurer is EstimatedTextMeasurer)
        {
            return EstimatedTextMeasurer.MeasureUnwrappedSpan(text.AsSpan(start, clampedLen), fontSize, letterSpacing);
        }
        var slice = start == 0 && clampedLen == text.Length
            ? text
            : text.Substring(start, clampedLen);
        return MeasureUnwrappedWidth(measurer, slice, fontSize, fontWeight, lineHeight, fontFamily, letterSpacing, wordBreak, overflowWrap, fontStyle);
    }

    /// <summary>Measures the in-line caret advance from <paramref name="lineStart"/> to <paramref name="caretOffset"/> including inter-character <paramref name="letterSpacing"/>.</summary>
    public static float MeasureCaretAdvanceInLine(
        ITextMeasurer measurer,
        string text,
        int lineStart,
        int lineEnd,
        int caretOffset,
        float fontSize,
        int fontWeight,
        float lineHeight,
        string? fontFamily,
        float letterSpacing = 0f,
        CssWordBreak wordBreak = CssWordBreak.Normal,
        CssOverflowWrap overflowWrap = CssOverflowWrap.Normal,
        CssFontStyle fontStyle = CssFontStyle.Normal)
    {
        var len = caretOffset - lineStart;
        if (len <= 0) return 0f;
        var prefixW = MeasurePrefixWidth(measurer, text, lineStart, len, fontSize, fontWeight, lineHeight, fontFamily, letterSpacing, wordBreak, overflowWrap, fontStyle);
        // Inside a line with CSS letter-spacing, the trailing inter-character gap belongs after this prefix when more characters follow on the same line.
        if (letterSpacing != 0f && caretOffset < lineEnd)
        {
            prefixW = MathF.Max(0f, prefixW + letterSpacing);
        }
        return prefixW;
    }

    private static List<WrappedLine> BuildWrappedLines(
        string text,
        float fontSize,
        float maxWidth,
        int fontWeight,
        float lineHeight,
        string? fontFamily,
        TextAlignment align,
        float singleLineHeight,
        ITextMeasurer measurer,
        float letterSpacing = 0f,
        CssWordBreak wordBreak = CssWordBreak.Normal,
        CssOverflowWrap overflowWrap = CssOverflowWrap.Normal,
        CssFontStyle fontStyle = CssFontStyle.Normal)
    {
        var lines = new List<WrappedLine>(4);
        var hasConstraint = float.IsFinite(maxWidth) && maxWidth > 0f;
        var pos = 0;
        while (pos <= text.Length)
        {
            var nl = text.IndexOf('\n', pos);
            var hardEnd = nl >= 0 ? nl : text.Length;
            var hardEndWithNl = nl >= 0 ? nl + 1 : text.Length;
            var hardLen = hardEnd - pos;
            if (hardLen > 0 && text[hardEnd - 1] == '\r')
            {
                hardLen--;
                hardEnd--;
            }

            if (hardLen == 0)
            {
                var left = ComputeAlignedLineLeft(0f, maxWidth, align);
                lines.Add(new WrappedLine(pos, hardEnd, hardEndWithNl, lines.Count * singleLineHeight, singleLineHeight, 0f, left));
            }
            else
            {
                var unwrappedW = MeasurePrefixWidth(measurer, text, pos, hardLen, fontSize, fontWeight, lineHeight, fontFamily, letterSpacing, wordBreak, overflowWrap, fontStyle);
                if (!hasConstraint || unwrappedW <= maxWidth)
                {
                    var left = ComputeAlignedLineLeft(unwrappedW, maxWidth, align);
                    lines.Add(new WrappedLine(pos, hardEnd, hardEndWithNl, lines.Count * singleLineHeight, singleLineHeight, unwrappedW, left));
                }
                else if (wordBreak == CssWordBreak.BreakAll)
                {
                    EmitCharacterWrappedRange(lines, text, pos, hardEnd, hardEndWithNl, fontSize, maxWidth, fontWeight, lineHeight, fontFamily, align, singleLineHeight, measurer, letterSpacing, wordBreak, overflowWrap, fontStyle);
                }
                else
                {
                    var segStart = pos;
                    var cur = pos;
                    while (cur < hardEnd)
                    {
                        var tokStart = cur;
                        cur = NextWrapTokenEnd(text, cur, hardEnd, wordBreak);
                        var isWs = char.IsWhiteSpace(text[tokStart]);
                        var candidateW = MeasurePrefixWidth(measurer, text, segStart, cur - segStart, fontSize, fontWeight, lineHeight, fontFamily, letterSpacing, wordBreak, overflowWrap, fontStyle);

                        if (tokStart > segStart && candidateW > maxWidth && !isWs)
                        {
                            var lineW = MeasurePrefixWidth(measurer, text, segStart, tokStart - segStart, fontSize, fontWeight, lineHeight, fontFamily, letterSpacing, wordBreak, overflowWrap, fontStyle);
                            var left = ComputeAlignedLineLeft(lineW, maxWidth, align);
                            lines.Add(new WrappedLine(segStart, tokStart, tokStart, lines.Count * singleLineHeight, singleLineHeight, lineW, left));
                            segStart = tokStart;
                            candidateW = MeasurePrefixWidth(measurer, text, segStart, cur - segStart, fontSize, fontWeight, lineHeight, fontFamily, letterSpacing, wordBreak, overflowWrap, fontStyle);
                        }

                        // Emergency/anywhere character-level break when a single non-whitespace token exceeds maxWidth at line start
                        if (segStart == tokStart && !isWs && candidateW > maxWidth)
                        {
                            var isFinalInHardLine = cur >= hardEnd;
                            segStart = EmitOverflowingTokenLines(
                                lines,
                                text,
                                tokStart,
                                cur,
                                isFinalInHardLine ? hardEndWithNl : cur,
                                emitFinalRemainder: false,
                                fontSize,
                                maxWidth,
                                fontWeight,
                                lineHeight,
                                fontFamily,
                                align,
                                singleLineHeight,
                                measurer,
                                letterSpacing,
                                wordBreak,
                                overflowWrap,
                                fontStyle);
                        }
                    }

                    var lastW = MeasurePrefixWidth(measurer, text, segStart, hardEnd - segStart, fontSize, fontWeight, lineHeight, fontFamily, letterSpacing, wordBreak, overflowWrap, fontStyle);
                    var lastLeft = ComputeAlignedLineLeft(lastW, maxWidth, align);
                    lines.Add(new WrappedLine(segStart, hardEnd, hardEndWithNl, lines.Count * singleLineHeight, singleLineHeight, lastW, lastLeft));
                }
            }

            if (nl < 0) break;
            pos = nl + 1;
        }

        return lines;
    }

    private static void EmitCharacterWrappedRange(
        List<WrappedLine> lines,
        string text,
        int start,
        int hardEnd,
        int hardEndWithNl,
        float fontSize,
        float maxWidth,
        int fontWeight,
        float lineHeight,
        string? fontFamily,
        TextAlignment align,
        float singleLineHeight,
        ITextMeasurer measurer,
        float letterSpacing,
        CssWordBreak wordBreak,
        CssOverflowWrap overflowWrap,
        CssFontStyle fontStyle)
    {
        var remStart = EmitOverflowingTokenLines(
            lines,
            text,
            start,
            hardEnd,
            hardEndWithNl,
            emitFinalRemainder: true,
            fontSize,
            maxWidth,
            fontWeight,
            lineHeight,
            fontFamily,
            align,
            singleLineHeight,
            measurer,
            letterSpacing,
            wordBreak,
            overflowWrap,
            fontStyle);
        _ = remStart;
    }

    private static int EmitOverflowingTokenLines(
        List<WrappedLine> lines,
        string text,
        int tokenStart,
        int tokenEnd,
        int finalEndWithNl,
        bool emitFinalRemainder,
        float fontSize,
        float maxWidth,
        int fontWeight,
        float lineHeight,
        string? fontFamily,
        TextAlignment align,
        float singleLineHeight,
        ITextMeasurer measurer,
        float letterSpacing,
        CssWordBreak wordBreak,
        CssOverflowWrap overflowWrap,
        CssFontStyle fontStyle)
    {
        var segStart = tokenStart;
        while (segStart < tokenEnd)
        {
            var remW = MeasurePrefixWidth(measurer, text, segStart, tokenEnd - segStart, fontSize, fontWeight, lineHeight, fontFamily, letterSpacing, wordBreak, overflowWrap, fontStyle);
            if (remW <= maxWidth)
            {
                if (emitFinalRemainder)
                {
                    var left = ComputeAlignedLineLeft(remW, maxWidth, align);
                    lines.Add(new WrappedLine(segStart, tokenEnd, finalEndWithNl, lines.Count * singleLineHeight, singleLineHeight, remW, left));
                    return tokenEnd;
                }
                return segStart;
            }

            // Binary-search the longest non-empty grapheme prefix of [segStart .. tokenEnd] that fits <= maxWidth
            var firstNext = NextGraphemeBoundaryInLine(text, tokenEnd, segStart);
            var lo = firstNext;
            var hi = tokenEnd;
            var bestEnd = firstNext;
            while (lo <= hi)
            {
                var probe = lo + ((hi - lo) >> 1);
                var mid = SnapToGraphemeBoundaryInLine(text, segStart, tokenEnd, probe);
                if (mid < lo)
                {
                    mid = NextGraphemeBoundaryInLine(text, tokenEnd, lo - 1);
                }
                if (mid <= bestEnd || mid > hi)
                {
                    if (mid == lo && mid <= tokenEnd)
                    {
                        var lw = MeasurePrefixWidth(measurer, text, segStart, mid - segStart, fontSize, fontWeight, lineHeight, fontFamily, letterSpacing, wordBreak, overflowWrap, fontStyle);
                        if (lw <= maxWidth + 0.01f) bestEnd = mid;
                    }
                    break;
                }

                var w = MeasurePrefixWidth(measurer, text, segStart, mid - segStart, fontSize, fontWeight, lineHeight, fontFamily, letterSpacing, wordBreak, overflowWrap, fontStyle);
                if (w <= maxWidth + 0.01f)
                {
                    bestEnd = mid;
                    lo = NextGraphemeBoundaryInLine(text, tokenEnd, mid);
                    if (lo <= mid) break;
                }
                else
                {
                    hi = mid - 1;
                }
            }

            if (bestEnd >= tokenEnd)
            {
                if (emitFinalRemainder)
                {
                    var left = ComputeAlignedLineLeft(remW, maxWidth, align);
                    lines.Add(new WrappedLine(segStart, tokenEnd, finalEndWithNl, lines.Count * singleLineHeight, singleLineHeight, remW, left));
                    return tokenEnd;
                }
                return segStart;
            }

            var fitW = MeasurePrefixWidth(measurer, text, segStart, bestEnd - segStart, fontSize, fontWeight, lineHeight, fontFamily, letterSpacing, wordBreak, overflowWrap, fontStyle);
            var fitLeft = ComputeAlignedLineLeft(fitW, maxWidth, align);
            lines.Add(new WrappedLine(segStart, bestEnd, bestEnd, lines.Count * singleLineHeight, singleLineHeight, fitW, fitLeft));
            segStart = bestEnd;
        }

        return segStart;
    }

    private static int NextWrapTokenEnd(string text, int pos, int limit, CssWordBreak wordBreak)
    {
        var ch = text[pos];
        if (char.IsWhiteSpace(ch))
        {
            var cur = pos + 1;
            while (cur < limit && char.IsWhiteSpace(text[cur])) cur++;
            return cur;
        }

        var span = text.AsSpan(0, limit);
        if (IsBreakableWideOrEmojiClusterAt(span, pos, wordBreak, out var clusterLen))
        {
            return Math.Min(limit, pos + clusterLen);
        }

        var walk = pos + Math.Max(1, StringInfo.GetNextTextElementLength(span[pos..]));
        while (walk < limit && !char.IsWhiteSpace(text[walk]) && !IsBreakableWideOrEmojiClusterAt(span, walk, wordBreak, out _))
        {
            walk += Math.Max(1, StringInfo.GetNextTextElementLength(span[walk..]));
        }
        return Math.Min(limit, walk);
    }

    private static bool IsBreakableWideOrEmojiClusterAt(ReadOnlySpan<char> span, int index, CssWordBreak wordBreak, out int clusterLen)
    {
        clusterLen = Math.Max(1, StringInfo.GetNextTextElementLength(span[index..]));
        var c0 = span[index];
        if (char.IsHighSurrogate(c0) && index + 1 < span.Length && char.IsLowSurrogate(span[index + 1]))
        {
            var cp = char.ConvertToUtf32(c0, span[index + 1]);
            // Supplementary CJK Ideographs (Ext B..I + Compatibility Ideographs Supplement)
            if (cp is (>= 0x20000 and <= 0x323AF))
            {
                return wordBreak != CssWordBreak.KeepAll;
            }
            // Emoji / pictographs / regional indicators
            if (cp is (>= 0x1F000 and <= 0x1FAFF))
            {
                return true;
            }
            return false;
        }

        // BMP emoji / dingbats / keycaps (with VS16 or ZWJ continuation)
        if (clusterLen > 1 && (c0 is (>= '\u2300' and <= '\u27BF') or '\u2B50' or '\u2B55' || span[index + 1] is '\uFE0F' or '\u20E3'))
        {
            return true;
        }

        return wordBreak != CssWordBreak.KeepAll && IsWideChar(c0);
    }

    internal static int FindLocalGraphemeAnchor(ReadOnlySpan<char> span, int minBound, int target)
    {
        var idx = Math.Clamp(target, minBound, span.Length);
        while (idx > minBound)
        {
            var prev = span[idx - 1];
            if (prev == '\n')
            {
                return idx;
            }
            if (idx < span.Length)
            {
                var cur = span[idx];
                if (IsStandaloneGraphemeSafeChar(prev) && IsStandaloneGraphemeSafeChar(cur) && !(prev == '\r' && cur == '\n'))
                {
                    return idx;
                }
            }
            idx--;
        }
        return minBound;
    }

    private static bool IsStandaloneGraphemeSafeChar(char c)
        => (c is >= ' ' and <= '~') || (c is >= '\u4E00' and <= '\u9FFF');

    private static int NextGraphemeBoundaryInLine(string text, int lineEnd, int index)
    {
        if (index >= lineEnd) return lineEnd;
        var span = text.AsSpan(0, lineEnd);
        if (index + 1 < lineEnd
            && IsStandaloneGraphemeSafeChar(span[index])
            && IsStandaloneGraphemeSafeChar(span[index + 1]))
        {
            return index + 1;
        }
        var step = Math.Max(1, StringInfo.GetNextTextElementLength(span[index..]));
        return Math.Min(lineEnd, index + step);
    }

    private static int PreviousGraphemeBoundaryInLine(string text, int lineStart, int index)
    {
        if (index <= lineStart) return lineStart;
        var span = text.AsSpan(0, index);
        if (index - 1 >= lineStart
            && IsStandaloneGraphemeSafeChar(span[index - 1])
            && (index - 1 == lineStart || IsStandaloneGraphemeSafeChar(span[index - 2]) || span[index - 2] == '\n'))
        {
            return index - 1;
        }
        var anchor = FindLocalGraphemeAnchor(text.AsSpan(0, lineStart + (index - lineStart)), lineStart, index - 1);
        var fullSpan = text.AsSpan(0, index);
        var cursor = anchor;
        while (cursor < index)
        {
            var len = Math.Max(1, StringInfo.GetNextTextElementLength(fullSpan[cursor..]));
            if (cursor + len >= index)
            {
                return cursor;
            }
            cursor += len;
        }
        return lineStart;
    }

    private static int SnapToGraphemeBoundaryInLine(string text, int lineStart, int lineEnd, int index)
    {
        if (index <= lineStart) return lineStart;
        if (index >= lineEnd) return lineEnd;
        var span = text.AsSpan(0, lineEnd);
        if (IsStandaloneGraphemeSafeChar(span[index - 1]) && IsStandaloneGraphemeSafeChar(span[index]))
        {
            return index;
        }
        var anchor = FindLocalGraphemeAnchor(span, lineStart, index);
        var cursor = anchor;
        while (cursor < lineEnd)
        {
            if (cursor == index) return cursor;
            var len = Math.Max(1, StringInfo.GetNextTextElementLength(span[cursor..]));
            var next = Math.Min(lineEnd, cursor + len);
            if (index < next) return cursor;
            cursor = next;
        }
        return lineEnd;
    }

    private static int FindLineForOffset(List<WrappedLine> lines, int utf16Offset, string text)
    {
        for (var i = 0; i < lines.Count; i++)
        {
            var line = lines[i];
            if (utf16Offset < line.EndWithNewline)
            {
                return i;
            }
            if (utf16Offset == line.End && line.End == line.EndWithNewline && i == lines.Count - 1)
            {
                return i;
            }
            if (utf16Offset == line.End && line.End < line.EndWithNewline)
            {
                return i;
            }
        }

        _ = text;
        return Math.Max(0, lines.Count - 1);
    }

    private static bool IsWideChar(char c)
        => c is (>= '\u1100' and <= '\u11FF')
            or (>= '\u2E80' and <= '\u9FFF')
            or (>= '\uAC00' and <= '\uD7AF')
            or (>= '\uF900' and <= '\uFAFF')
            or (>= '\uFE30' and <= '\uFE4F')
            or (>= '\uFF00' and <= '\uFFEF');
}

/// <summary>Pure math helpers for aligning sibling text boxes and paragraphs along a shared alphabetic or ideographic baseline.</summary>
public static class TextBaselineAligner
{
    /// <summary>Computes the maximum alphabetic baseline across a row of measured text items.</summary>
    public static float ComputeSharedAlphabeticBaseline(ReadOnlySpan<TextMetrics> items)
    {
        var maxBaseline = 0f;
        for (var i = 0; i < items.Length; i++)
        {
            if (items[i].AlphabeticBaseline > maxBaseline)
            {
                maxBaseline = items[i].AlphabeticBaseline;
            }
        }
        return maxBaseline;
    }

    /// <summary>Computes the maximum alphabetic baseline across a row of rich text items with optional top box insets.</summary>
    public static float ComputeSharedAlphabeticBaseline(ReadOnlySpan<RichTextMetrics> items, ReadOnlySpan<float> topInsets = default)
    {
        var maxBaseline = 0f;
        for (var i = 0; i < items.Length; i++)
        {
            var inset = i < topInsets.Length ? topInsets[i] : 0f;
            var total = inset + items[i].AlphabeticBaseline;
            if (total > maxBaseline)
            {
                maxBaseline = total;
            }
        }
        return maxBaseline;
    }

    /// <summary>Computes the vertical offset required to align an item's baseline to a shared row baseline.</summary>
    public static float ComputeBaselineOffsetY(float sharedBaseline, float itemBaseline)
        => sharedBaseline - itemBaseline;

    /// <summary>
    /// Computes the final draw Y origin for a paragraph given its target rect, alignment mode, optional target baseline offset,
    /// and measured paragraph height / baselines.
    /// </summary>
    public static float ComputeParagraphDrawY(
        float rectY,
        float rectHeight,
        TextBaselineAlignment alignment,
        float targetBaselineOffset,
        float paragraphHeight,
        float alphabeticBaseline,
        float ideographicBaseline)
    {
        return alignment switch
        {
            TextBaselineAlignment.Alphabetic when float.IsFinite(targetBaselineOffset)
                => rectY + targetBaselineOffset - alphabeticBaseline,
            TextBaselineAlignment.Ideographic when float.IsFinite(targetBaselineOffset)
                => rectY + targetBaselineOffset - ideographicBaseline,
            TextBaselineAlignment.Alphabetic or TextBaselineAlignment.Ideographic
                => rectHeight > paragraphHeight && paragraphHeight > 0f
                    ? rectY + ((rectHeight - paragraphHeight) * 0.5f)
                    : rectY,
            TextBaselineAlignment.Middle
                => paragraphHeight > 0f && rectHeight > 0f
                    ? rectY + ((rectHeight - paragraphHeight) * 0.5f)
                    : rectY,
            _ => rectY
        };
    }

    /// <summary>Headless rich-text estimation honoring multi-style spans, line height, maxLines, and ellipsis truncation.</summary>
    public static RichTextMetrics EstimateRichText(
        string? plainText,
        float defaultFontSize,
        float maxWidth,
        TextParagraphStyle? style,
        ITextMeasurer? baseMeasurer = null)
    {
        var measurer = baseMeasurer ?? EstimatedTextMeasurer.Instance;
        var baseSize = defaultFontSize > 0f ? defaultFontSize : 14f;
        var baseWeight = style?.FontWeight > 0 ? style.FontWeight : 400;
        var baseLineHeight = style?.LineHeight ?? 0f;
        var maxLines = style?.MaxLines ?? 0u;
        var hasEllipsis = !string.IsNullOrEmpty(style?.Ellipsis);

        if (style?.Spans is { Count: > 0 } spans)
        {
            var effectiveMaxW = float.IsFinite(maxWidth) && maxWidth > 0f ? maxWidth : float.PositiveInfinity;
            var hasConstraint = float.IsFinite(effectiveMaxW);
            float totalUnwrappedWidth = 0f;
            float maxFontSize = baseSize;
            float maxLineHeightPx = 0f;
            float maxAlphabeticBaseline = 0f;
            float maxIdeographicBaseline = 0f;
            float minIntrinsic = 0f;

            var wrappedLines = 1;
            float currentLineW = 0f;
            float longestWrappedLineW = 0f;
            float currentHardLineW = 0f;

            for (var i = 0; i < spans.Count; i++)
            {
                var span = spans[i];
                if (string.IsNullOrEmpty(span.Text)) continue;

                var runSize = span.FontSize > 0f ? span.FontSize : baseSize;
                var runWeight = span.FontWeight > 0 ? span.FontWeight : baseWeight;
                var runLineHeight = span.LineHeight > 0f ? span.LineHeight : baseLineHeight;
                var runFamily = string.IsNullOrEmpty(span.FontFamily) ? style.FontFamily : span.FontFamily;
                if (runSize > maxFontSize) maxFontSize = runSize;

                // Monospace/inline-code chip runs wrap slightly wider than proportional text on real shaping engines.
                var isMonoOrChip = span.BackgroundRgba != 0u
                    || (!string.IsNullOrEmpty(runFamily) && runFamily.Contains("mono", StringComparison.OrdinalIgnoreCase));
                var widthFactor = isMonoOrChip ? 1.06f : 1.0f;

                var runFontStyle = EstimatedTextCaretMeasurer.ToCssFontStyle(
                    span.FontStyle != TextFontStyle.Normal ? span.FontStyle : style.FontStyle);
                var req = new TextMeasureRequest(
                    span.Text,
                    runSize,
                    float.PositiveInfinity,
                    runWeight,
                    runLineHeight,
                    runFamily,
                    style.LetterSpacing,
                    style.WordBreak,
                    style.OverflowWrap,
                    runFontStyle);
                var m = measurer.Measure(in req);
                var spanScaledW = m.Width * widthFactor;
                if (m.MinIntrinsicWidth * widthFactor > minIntrinsic) minIntrinsic = m.MinIntrinsicWidth * widthFactor;

                var singleLineH = m.LineCount > 0 ? m.Height / m.LineCount : runSize * (runLineHeight > 0f ? runLineHeight : 1.4f);
                if (singleLineH > maxLineHeightPx) maxLineHeightPx = singleLineH;
                if (m.AlphabeticBaseline > maxAlphabeticBaseline) maxAlphabeticBaseline = m.AlphabeticBaseline;

                var ideo = runSize * 0.95f;
                if (ideo > maxIdeographicBaseline) maxIdeographicBaseline = ideo;

                var text = span.Text;
                var pos = 0;
                while (pos < text.Length)
                {
                    if (text[pos] == '\r')
                    {
                        pos++;
                        continue;
                    }
                    if (text[pos] == '\n')
                    {
                        if (currentHardLineW > totalUnwrappedWidth) totalUnwrappedWidth = currentHardLineW;
                        currentHardLineW = 0f;
                        if (currentLineW > longestWrappedLineW) longestWrappedLineW = currentLineW;
                        currentLineW = 0f;
                        wrappedLines++;
                        pos++;
                        continue;
                    }

                    var tokenEnd = FindNextRichBreakToken(text, pos);
                    float tokenW;
                    if (pos == 0 && tokenEnd == text.Length)
                    {
                        tokenW = spanScaledW;
                    }
                    else
                    {
                        var tokReq = new TextMeasureRequest(
                            text[pos..tokenEnd],
                            runSize,
                            float.PositiveInfinity,
                            runWeight,
                            runLineHeight,
                            runFamily,
                            style.LetterSpacing,
                            style.WordBreak,
                            style.OverflowWrap,
                            runFontStyle);
                        tokenW = measurer.Measure(in tokReq).Width * widthFactor;
                    }

                    currentHardLineW += tokenW;
                    if (!hasConstraint)
                    {
                        currentLineW += tokenW;
                    }
                    else if (tokenW > effectiveMaxW && tokenEnd - pos > 1)
                    {
                        var avgCharW = tokenW / (tokenEnd - pos);
                        for (var k = pos; k < tokenEnd; k++)
                        {
                            if (currentLineW > 0f && currentLineW + avgCharW > effectiveMaxW)
                            {
                                if (currentLineW > longestWrappedLineW) longestWrappedLineW = currentLineW;
                                wrappedLines++;
                                currentLineW = avgCharW;
                            }
                            else
                            {
                                currentLineW += avgCharW;
                            }
                        }
                    }
                    else if (currentLineW > 0f && currentLineW + tokenW > effectiveMaxW)
                    {
                        if (currentLineW > longestWrappedLineW) longestWrappedLineW = currentLineW;
                        wrappedLines++;
                        currentLineW = char.IsWhiteSpace(text[pos]) ? 0f : tokenW;
                    }
                    else
                    {
                        currentLineW += tokenW;
                    }

                    pos = tokenEnd;
                }
            }

            if (currentHardLineW > totalUnwrappedWidth) totalUnwrappedWidth = currentHardLineW;
            if (currentLineW > longestWrappedLineW) longestWrappedLineW = currentLineW;
            if (maxLineHeightPx <= 0f) maxLineHeightPx = maxFontSize * (baseLineHeight > 0f ? baseLineHeight : 1.4f);
            if (maxAlphabeticBaseline <= 0f) maxAlphabeticBaseline = maxFontSize * 0.8f;
            if (maxIdeographicBaseline <= 0f) maxIdeographicBaseline = maxFontSize * 0.95f;

            var rawLines = Math.Max(1, wrappedLines);
            var exceeded = maxLines > 0 && rawLines > maxLines;
            var clampedLines = maxLines > 0 ? (int)Math.Min((uint)rawLines, maxLines) : rawLines;
            var clampedWidth = hasConstraint
                ? MathF.Min(effectiveMaxW, exceeded && hasEllipsis ? effectiveMaxW : MathF.Min(totalUnwrappedWidth, longestWrappedLineW > 0f ? longestWrappedLineW : totalUnwrappedWidth))
                : totalUnwrappedWidth;

            return new RichTextMetrics(
                Width: clampedWidth,
                Height: clampedLines * maxLineHeightPx,
                AlphabeticBaseline: maxAlphabeticBaseline,
                IdeographicBaseline: maxIdeographicBaseline,
                LineCount: clampedLines,
                MinIntrinsicWidth: minIntrinsic,
                MaxIntrinsicWidth: totalUnwrappedWidth,
                DidExceedMaxLines: exceeded);
        }

        var plainReq = new TextMeasureRequest(
            plainText ?? string.Empty,
            baseSize,
            maxWidth,
            baseWeight,
            baseLineHeight,
            style?.FontFamily,
            style?.LetterSpacing ?? 0f,
            style?.WordBreak ?? CssWordBreak.Normal,
            style?.OverflowWrap ?? CssOverflowWrap.Normal,
            EstimatedTextCaretMeasurer.ToCssFontStyle(style?.FontStyle ?? TextFontStyle.Normal));
        var plain = measurer.Measure(in plainReq);
        var plainRawLines = Math.Max(1, plain.LineCount);
        var plainExceeded = maxLines > 0 && plainRawLines > maxLines;
        var plainClampedLines = maxLines > 0 ? (int)Math.Min((uint)plainRawLines, maxLines) : plainRawLines;
        var singleH = plainRawLines > 0 ? plain.Height / plainRawLines : baseSize * 1.4f;
        var finalWidth = float.IsFinite(maxWidth) && maxWidth > 0f ? MathF.Min(maxWidth, plain.Width) : plain.Width;

        return new RichTextMetrics(
            Width: finalWidth,
            Height: plainClampedLines * singleH,
            AlphabeticBaseline: plain.AlphabeticBaseline,
            IdeographicBaseline: baseSize * 0.95f,
            LineCount: plainClampedLines,
            MinIntrinsicWidth: plain.MinIntrinsicWidth,
            MaxIntrinsicWidth: plain.MaxIntrinsicWidth,
            DidExceedMaxLines: plainExceeded);
    }

    private static int FindNextRichBreakToken(string text, int start)
    {
        var first = text[start];
        if (IsRichWideChar(first)) return start + 1;
        if (char.IsWhiteSpace(first))
        {
            var i = start + 1;
            while (i < text.Length && text[i] != '\n' && text[i] != '\r' && char.IsWhiteSpace(text[i])) i++;
            return i;
        }
        var j = start + 1;
        while (j < text.Length && text[j] != '\n' && text[j] != '\r' && !char.IsWhiteSpace(text[j]) && !IsRichWideChar(text[j])) j++;
        return j;
    }

    private static bool IsRichWideChar(char c)
        => c is (>= '\u1100' and <= '\u11FF')
            or (>= '\u2E80' and <= '\u9FFF')
            or (>= '\uAC00' and <= '\uD7AF')
            or (>= '\uF900' and <= '\uFAFF')
            or (>= '\uFE30' and <= '\uFE4F')
            or (>= '\uFF00' and <= '\uFFEF');
}
