using WowUI.Layout;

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

    public int FontWeight { get; init; } = 500;
    public TextFontStyle FontStyle { get; init; } = TextFontStyle.Normal;
    public float LineHeight { get; init; }
    public uint MaxLines { get; init; }
    public string? Ellipsis { get; init; }
    public string? FontFamily { get; init; }
    public IReadOnlyList<string>? FontFallbackChain { get; init; }
    public TextAlignment Alignment { get; init; } = TextAlignment.Left;
    public TextBaselineAlignment BaselineAlignment { get; init; } = TextBaselineAlignment.Top;
    public float TargetBaselineOffset { get; init; } = float.NaN;
    public TextDecorations Decorations { get; init; } = TextDecorations.None;
    public uint DecorationColorRgba { get; init; }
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
            FontStyle = FontStyle,
            LineHeight = LineHeight,
            MaxLines = MaxLines,
            Ellipsis = Ellipsis,
            FontFamily = FontFamily,
            FontFallbackChain = frozenFallback,
            Alignment = Alignment,
            BaselineAlignment = BaselineAlignment,
            TargetBaselineOffset = TargetBaselineOffset,
            Decorations = Decorations,
            DecorationColorRgba = DecorationColorRgba,
            Spans = frozenSpans
        };
    }

    /// <summary>Creates a shallow copy of this style with the specified baseline alignment and target offset.</summary>
    public TextParagraphStyle WithBaselineAlignment(TextBaselineAlignment alignment, float targetBaselineOffset = float.NaN) => new()
    {
        FontWeight = FontWeight,
        FontStyle = FontStyle,
        LineHeight = LineHeight,
        MaxLines = MaxLines,
        Ellipsis = Ellipsis,
        FontFamily = FontFamily,
        FontFallbackChain = FontFallbackChain,
        Alignment = Alignment,
        BaselineAlignment = alignment,
        TargetBaselineOffset = targetBaselineOffset,
        Decorations = Decorations,
        DecorationColorRgba = DecorationColorRgba,
        Spans = Spans
    };

    /// <summary>Creates a shallow copy of this style with the specified inline spans.</summary>
    public TextParagraphStyle WithSpans(IReadOnlyList<TextSpanRun> spans) => new()
    {
        FontWeight = FontWeight,
        FontStyle = FontStyle,
        LineHeight = LineHeight,
        MaxLines = MaxLines,
        Ellipsis = Ellipsis,
        FontFamily = FontFamily,
        FontFallbackChain = FontFallbackChain,
        Alignment = Alignment,
        BaselineAlignment = BaselineAlignment,
        TargetBaselineOffset = TargetBaselineOffset,
        Decorations = Decorations,
        DecorationColorRgba = DecorationColorRgba,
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
                    ? rectY + (rectHeight - paragraphHeight) * 0.5f
                    : rectY,
            TextBaselineAlignment.Middle
                => paragraphHeight > 0f && rectHeight > 0f
                    ? rectY + (rectHeight - paragraphHeight) * 0.5f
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
        var baseWeight = style?.FontWeight > 0 ? style.FontWeight : 500;
        var baseLineHeight = style?.LineHeight ?? 0f;
        var maxLines = style?.MaxLines ?? 0u;
        var hasEllipsis = !string.IsNullOrEmpty(style?.Ellipsis);

        if (style?.Spans is { Count: > 0 } spans)
        {
            var effectiveMaxW = float.IsFinite(maxWidth) && maxWidth > 0f ? maxWidth : float.PositiveInfinity;
            float totalUnwrappedWidth = 0f;
            float maxFontSize = baseSize;
            float maxLineHeightPx = 0f;
            float maxAlphabeticBaseline = 0f;
            float maxIdeographicBaseline = 0f;
            float minIntrinsic = 0f;

            for (var i = 0; i < spans.Count; i++)
            {
                var span = spans[i];
                if (string.IsNullOrEmpty(span.Text)) continue;

                var runSize = span.FontSize > 0f ? span.FontSize : baseSize;
                var runWeight = span.FontWeight > 0 ? span.FontWeight : baseWeight;
                var runLineHeight = span.LineHeight > 0f ? span.LineHeight : baseLineHeight;
                if (runSize > maxFontSize) maxFontSize = runSize;

                var req = new TextMeasureRequest(span.Text, runSize, float.PositiveInfinity, runWeight, runLineHeight, span.FontFamily ?? style.FontFamily);
                var m = measurer.Measure(in req);
                totalUnwrappedWidth += m.Width;
                if (m.MinIntrinsicWidth > minIntrinsic) minIntrinsic = m.MinIntrinsicWidth;

                var singleLineH = m.LineCount > 0 ? m.Height / m.LineCount : runSize * 1.4f;
                if (singleLineH > maxLineHeightPx) maxLineHeightPx = singleLineH;
                if (m.AlphabeticBaseline > maxAlphabeticBaseline) maxAlphabeticBaseline = m.AlphabeticBaseline;

                var ideo = runSize * 0.95f;
                if (ideo > maxIdeographicBaseline) maxIdeographicBaseline = ideo;
            }

            if (maxLineHeightPx <= 0f) maxLineHeightPx = maxFontSize * 1.4f;
            if (maxAlphabeticBaseline <= 0f) maxAlphabeticBaseline = maxFontSize * 0.8f;
            if (maxIdeographicBaseline <= 0f) maxIdeographicBaseline = maxFontSize * 0.95f;

            var combined = TextParagraphStyle.ConcatenateSpans(spans);
            var fullReq = new TextMeasureRequest(combined, maxFontSize, effectiveMaxW, baseWeight, baseLineHeight, style.FontFamily);
            var wrapped = measurer.Measure(in fullReq);
            var rawLines = Math.Max(1, wrapped.LineCount);
            var exceeded = maxLines > 0 && rawLines > maxLines;
            var clampedLines = maxLines > 0 ? (int)Math.Min((uint)rawLines, maxLines) : rawLines;
            var clampedWidth = float.IsFinite(effectiveMaxW)
                ? MathF.Min(effectiveMaxW, exceeded && hasEllipsis ? effectiveMaxW : MathF.Min(totalUnwrappedWidth, wrapped.Width > 0f ? wrapped.Width : totalUnwrappedWidth))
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

        var plainReq = new TextMeasureRequest(plainText ?? string.Empty, baseSize, maxWidth, baseWeight, baseLineHeight, style?.FontFamily);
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
}
