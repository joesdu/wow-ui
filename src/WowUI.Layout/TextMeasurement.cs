using WowUI.Core;
using WowUI.Style;

namespace WowUI.Layout;

/// <summary>Input parameters for measuring a text run or wrapped paragraph during layout.</summary>
public readonly record struct TextMeasureRequest(
    string Text,
    float FontSize,
    float MaxWidth = float.PositiveInfinity,
    int FontWeight = 400,
    float LineHeight = 0f,
    string? FontFamily = null,
    float LetterSpacing = 0f,
    CssWordBreak WordBreak = CssWordBreak.Normal,
    CssOverflowWrap OverflowWrap = CssOverflowWrap.Normal,
    CssFontStyle FontStyle = CssFontStyle.Normal);

/// <summary>Measured typography geometry returned by an <see cref="ITextMeasurer"/> implementation.</summary>
public readonly record struct TextMetrics(
    float Width,
    float Height,
    float AlphabeticBaseline,
    int LineCount,
    float MinIntrinsicWidth,
    float MaxIntrinsicWidth);

/// <summary>
/// Platform-agnostic text measurement abstraction consumed by <see cref="FlexLayoutEngine"/>.
/// Implemented by rendering backends (e.g. NImpeller Paragraph metrics) with a pure C# headless fallback.
/// </summary>
public interface ITextMeasurer
{
    /// <summary>True when backed by real font shaping / paragraph metrics rather than heuristic estimation.</summary>
    bool IsNativeBacked { get; }

    /// <summary>Measures text dimensions under the requested font settings and optional max-width wrap constraint.</summary>
    TextMetrics Measure(in TextMeasureRequest request);
}

/// <summary>
/// Optional node-aware text measurement hook installed on <see cref="FlexLayoutEngine"/> (typically by
/// <c>RenderFramePipeline</c>) so nodes carrying rich per-node paragraph styles (multi-span runs, mixed
/// fonts/weights, custom line-height, or max-lines truncation) are measured with the exact same typography
/// engine used during rendering.
/// </summary>
public interface INodeTextMeasurer
{
    /// <summary>
    /// Attempts to measure <paramref name="node"/> using its attached rich paragraph style.
    /// Returns <see langword="false"/> when the node has no layout-affecting rich text style so the
    /// caller can stay on the plain <see cref="ITextMeasurer"/> fast path.
    /// </summary>
    bool TryMeasureNodeText(
        NodeArena arena,
        NodeId node,
        string text,
        float fontSize,
        float maxWidth,
        string? fontFamily,
        float letterSpacing,
        CssWordBreak wordBreak,
        CssOverflowWrap overflowWrap,
        out TextMetrics metrics);
}

/// <summary>
/// Pure C# zero-dependency text measurer used in headless mode and unit tests without a GPU backend.
/// Supports explicit newlines, CJK wide-character approximation, and greedy word wrapping under width constraints.
/// </summary>
public sealed class EstimatedTextMeasurer : ITextMeasurer
{
    /// <summary>Shared stateless singleton instance.</summary>
    public static EstimatedTextMeasurer Instance { get; } = new();

    public bool IsNativeBacked => false;

    public TextMetrics Measure(in TextMeasureRequest request)
    {
        var fontSize = request.FontSize > 0f ? request.FontSize : 14f;
        var lineHeight = request.LineHeight > 0f ? fontSize * request.LineHeight : fontSize * 1.4f;
        var baseline = fontSize * 0.8f;

        var text = request.Text;
        if (string.IsNullOrEmpty(text))
        {
            return new TextMetrics(0f, lineHeight, baseline, 1, 0f, 0f);
        }

        var hasMaxWidth = float.IsFinite(request.MaxWidth) && request.MaxWidth > 0f;
        var maxWidth = hasMaxWidth ? request.MaxWidth : float.PositiveInfinity;
        var letterSpacing = request.LetterSpacing;
        var wordBreak = request.WordBreak;
        var overflowWrap = request.OverflowWrap;

        float maxIntrinsic = 0f;
        float minIntrinsic = 0f;
        float longestWrappedLine = 0f;
        var totalLines = 0;

        var span = text.AsSpan();
        var index = 0;
        while (index <= span.Length)
        {
            var nextBreak = span[index..].IndexOf('\n');
            ReadOnlySpan<char> hardLine;
            if (nextBreak < 0)
            {
                hardLine = span[index..];
                index = span.Length + 1;
            }
            else
            {
                hardLine = span.Slice(index, nextBreak);
                index += nextBreak + 1;
            }

            if (hardLine.Length > 0 && hardLine[^1] == '\r')
            {
                hardLine = hardLine[..^1];
            }

            var unwrappedWidth = MeasureSpanWidthWithSpacing(hardLine, fontSize, letterSpacing);
            if (unwrappedWidth > maxIntrinsic) maxIntrinsic = unwrappedWidth;

            var lineMinToken = wordBreak == CssWordBreak.BreakAll || overflowWrap == CssOverflowWrap.Anywhere
                ? MathF.Min(unwrappedWidth, fontSize + MathF.Max(0f, letterSpacing))
                : MeasureWidestToken(hardLine, fontSize);
            if (lineMinToken > minIntrinsic) minIntrinsic = lineMinToken;

            if (!hasMaxWidth || unwrappedWidth <= maxWidth || hardLine.Length == 0)
            {
                totalLines++;
                if (unwrappedWidth > longestWrappedLine) longestWrappedLine = unwrappedWidth;
            }
            else if (wordBreak == CssWordBreak.BreakAll)
            {
                WrapHardLineBreakAll(hardLine, fontSize, letterSpacing, maxWidth, ref totalLines, ref longestWrappedLine);
            }
            else
            {
                WrapHardLine(hardLine, fontSize, maxWidth, ref totalLines, ref longestWrappedLine, letterSpacing, wordBreak, overflowWrap);
            }
        }

        if (totalLines <= 0) totalLines = 1;
        return new TextMetrics(
            Width: longestWrappedLine,
            Height: totalLines * lineHeight,
            AlphabeticBaseline: baseline,
            LineCount: totalLines,
            MinIntrinsicWidth: minIntrinsic,
            MaxIntrinsicWidth: maxIntrinsic);
    }

    /// <summary>
    /// Zero-allocation span width estimation (including trailing whitespace and CSS <c>letter-spacing</c>)
    /// used by headless layout and caret/selection hit-testing without allocating substrings.
    /// </summary>
    public static float MeasureUnwrappedSpan(ReadOnlySpan<char> span, float fontSize, float letterSpacing = 0f)
    {
        if (span.IsEmpty)
        {
            return 0f;
        }
        var effectiveSize = fontSize > 0f ? fontSize : 14f;
        return MeasureSpanWidthWithSpacing(span, effectiveSize, letterSpacing);
    }

    private static float MeasureSpanWidthWithSpacing(ReadOnlySpan<char> span, float fontSize, float letterSpacing)
    {
        var w = MeasureSpanWidth(span, fontSize);
        if (letterSpacing != 0f && span.Length > 1)
        {
            var clusters = 0;
            var i = 0;
            while (i < span.Length)
            {
                var emojiLen = TryReadEmojiClusterLength(span, i);
                i += emojiLen > 0 ? emojiLen : GetNextCodePointLength(span, i);
                clusters++;
            }
            if (clusters > 1) w = MathF.Max(0f, w + ((clusters - 1) * letterSpacing));
        }
        return w;
    }

    private static void WrapHardLineBreakAll(
        ReadOnlySpan<char> line,
        float fontSize,
        float letterSpacing,
        float maxWidth,
        ref int totalLines,
        ref float longestLine)
    {
        var curW = 0f;
        var i = 0;
        while (i < line.Length)
        {
            var emojiLen = TryReadEmojiClusterLength(line, i);
            var step = emojiLen > 0 ? emojiLen : GetNextCodePointLength(line, i);
            var chW = emojiLen > 0 ? fontSize : MeasureSpanWidth(line.Slice(i, step), fontSize);
            var addW = curW > 0f ? (chW + letterSpacing) : chW;
            if (curW > 0f && curW + addW > maxWidth + 0.01f)
            {
                totalLines++;
                if (curW > longestLine) longestLine = curW;
                curW = chW;
            }
            else
            {
                curW = MathF.Max(0f, curW + addW);
            }
            i += step;
        }
        if (curW > 0f)
        {
            totalLines++;
            if (curW > longestLine) longestLine = curW;
        }
    }

    private static void WrapHardLine(
        ReadOnlySpan<char> line,
        float fontSize,
        float maxWidth,
        ref int totalLines,
        ref float longestLine,
        float letterSpacing = 0f,
        CssWordBreak wordBreak = CssWordBreak.Normal,
        CssOverflowWrap overflowWrap = CssOverflowWrap.Normal)
    {
        float currentLineWidth = 0f;
        var i = 0;
        while (i < line.Length)
        {
            var tokenStart = i;
            var emojiLen = TryReadEmojiClusterLength(line, i);
            var isSingleEmojiCluster = false;
            if (emojiLen > 0)
            {
                i += emojiLen;
                isSingleEmojiCluster = true;
            }
            else
            {
                var ch = line[i];
                if (char.IsWhiteSpace(ch))
                {
                    while (i < line.Length && char.IsWhiteSpace(line[i])) i++;
                }
                else if (wordBreak != CssWordBreak.KeepAll && IsBreakableWideAt(line, i, out var wideStep))
                {
                    i += wideStep;
                }
                else
                {
                    while (i < line.Length
                        && !char.IsWhiteSpace(line[i])
                        && (wordBreak == CssWordBreak.KeepAll || !IsBreakableWideAt(line, i, out _))
                        && TryReadEmojiClusterLength(line, i) == 0)
                    {
                        i += GetNextCodePointLength(line, i);
                    }
                }
            }

            var token = line[tokenStart..i];
            var tokenWidth = isSingleEmojiCluster ? fontSize : MeasureSpanWidthWithSpacing(token, fontSize, letterSpacing);
            var isWhitespaceToken = !isSingleEmojiCluster && char.IsWhiteSpace(token[0]);
            var interTokenSpacing = currentLineWidth > 0f ? letterSpacing : 0f;
            _ = overflowWrap;

            if (currentLineWidth == 0f)
            {
                if (tokenWidth <= maxWidth || isWhitespaceToken || isSingleEmojiCluster)
                {
                    currentLineWidth = tokenWidth;
                }
                else
                {
                    BreakLongToken(token, fontSize, letterSpacing, maxWidth, ref currentLineWidth, ref totalLines, ref longestLine);
                }
            }
            else if (currentLineWidth + interTokenSpacing + tokenWidth <= maxWidth)
            {
                currentLineWidth = MathF.Max(0f, currentLineWidth + interTokenSpacing + tokenWidth);
            }
            else
            {
                totalLines++;
                if (currentLineWidth > longestLine) longestLine = currentLineWidth;
                currentLineWidth = 0f;

                if (!isWhitespaceToken)
                {
                    if (tokenWidth <= maxWidth || isSingleEmojiCluster)
                    {
                        currentLineWidth = tokenWidth;
                    }
                    else
                    {
                        BreakLongToken(token, fontSize, letterSpacing, maxWidth, ref currentLineWidth, ref totalLines, ref longestLine);
                    }
                }
            }
        }

        totalLines++;
        if (currentLineWidth > longestLine) longestLine = currentLineWidth;
    }

    private static void BreakLongToken(
        ReadOnlySpan<char> token,
        float fontSize,
        float letterSpacing,
        float maxWidth,
        ref float currentLineWidth,
        ref int totalLines,
        ref float longestLine)
    {
        var c = 0;
        while (c < token.Length)
        {
            var emojiLen = TryReadEmojiClusterLength(token, c);
            int step;
            float cw;
            if (emojiLen > 0)
            {
                step = emojiLen;
                cw = fontSize;
            }
            else
            {
                step = GetNextCodePointLength(token, c);
                cw = step == 2
                    ? EstimateSupplementaryWidth(token, c, fontSize)
                    : EstimateCharWidth(token[c], fontSize);
            }

            var addW = currentLineWidth > 0f ? (cw + letterSpacing) : cw;
            if (currentLineWidth > 0f && currentLineWidth + addW > maxWidth + 0.01f)
            {
                totalLines++;
                if (currentLineWidth > longestLine) longestLine = currentLineWidth;
                currentLineWidth = cw;
            }
            else
            {
                currentLineWidth = MathF.Max(0f, currentLineWidth + addW);
            }

            c += step;
        }
    }

    private static float MeasureSpanWidth(ReadOnlySpan<char> span, float fontSize)
    {
        float width = 0f;
        var i = 0;
        while (i < span.Length)
        {
            var emojiLen = TryReadEmojiClusterLength(span, i);
            if (emojiLen > 0)
            {
                width += fontSize;
                i += emojiLen;
                continue;
            }

            var step = GetNextCodePointLength(span, i);
            width += step == 2
                ? EstimateSupplementaryWidth(span, i, fontSize)
                : EstimateCharWidth(span[i], fontSize);
            i += step;
        }
        return width;
    }

    private static float MeasureWidestToken(ReadOnlySpan<char> span, float fontSize)
    {
        float maxToken = 0f;
        float current = 0f;
        var i = 0;
        while (i < span.Length)
        {
            var emojiLen = TryReadEmojiClusterLength(span, i);
            if (emojiLen > 0)
            {
                if (current > maxToken) maxToken = current;
                current = 0f;
                if (fontSize > maxToken) maxToken = fontSize;
                i += emojiLen;
                continue;
            }

            var ch = span[i];
            if (char.IsWhiteSpace(ch))
            {
                if (current > maxToken) maxToken = current;
                current = 0f;
                i++;
            }
            else if (IsBreakableWideAt(span, i, out var wideStep))
            {
                if (current > maxToken) maxToken = current;
                current = 0f;
                var wide = fontSize;
                if (wide > maxToken) maxToken = wide;
                i += wideStep;
            }
            else
            {
                var step = GetNextCodePointLength(span, i);
                current += step == 2
                    ? EstimateSupplementaryWidth(span, i, fontSize)
                    : EstimateCharWidth(ch, fontSize);
                i += step;
            }
        }
        if (current > maxToken) maxToken = current;
        return maxToken;
    }

    private static float EstimateCharWidth(char ch, float fontSize)
    {
        if (ch is '\uFE0E' or '\uFE0F' or '\u200D') return 0f;
        if (IsWideCharacter(ch)) return fontSize;
        if (ch is ' ' or 'i' or 'l' or 'I' or '.' or ',' or ':' or ';' or '!' or '|' or '\'' or '`' or 't' or 'f' or 'j' or 'r')
            return fontSize * 0.35f;
        if (ch is 'W' or 'M' or 'm' or 'w' or '@' or '%')
            return fontSize * 0.85f;
        return fontSize * 0.6f;
    }

    private static float EstimateSupplementaryWidth(ReadOnlySpan<char> span, int index, float fontSize)
    {
        var cp = char.ConvertToUtf32(span[index], span[index + 1]);
        // Supplementary CJK Ideographs Ext B..I (U+20000..U+3FFFF) are 1.0em wide; other supplementary glyphs ~0.6em.
        return cp is >= 0x20000 and <= 0x3FFFF ? fontSize : fontSize * 0.6f;
    }

    private static bool IsWideCharacter(char ch)
        => ch is >= '\u2E80' and <= '\uFFEF' && !char.IsSurrogate(ch);

    private static bool IsBreakableWideAt(ReadOnlySpan<char> span, int index, out int charLen)
    {
        var ch = span[index];
        if (IsWideCharacter(ch))
        {
            charLen = 1;
            return true;
        }
        if (char.IsHighSurrogate(ch) && index + 1 < span.Length && char.IsLowSurrogate(span[index + 1]))
        {
            var cp = char.ConvertToUtf32(ch, span[index + 1]);
            if (cp is >= 0x20000 and <= 0x3FFFF)
            {
                charLen = 2;
                return true;
            }
        }
        charLen = 1;
        return false;
    }

    private static int GetNextCodePointLength(ReadOnlySpan<char> span, int index)
        => char.IsHighSurrogate(span[index]) && index + 1 < span.Length && char.IsLowSurrogate(span[index + 1]) ? 2 : 1;

    private static bool TryDecodeCodePoint(ReadOnlySpan<char> span, int index, out int codepoint, out int charLen)
    {
        if ((uint)index >= (uint)span.Length)
        {
            codepoint = 0;
            charLen = 0;
            return false;
        }

        var c0 = span[index];
        if (char.IsHighSurrogate(c0))
        {
            if (index + 1 < span.Length && char.IsLowSurrogate(span[index + 1]))
            {
                codepoint = char.ConvertToUtf32(c0, span[index + 1]);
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

    private static bool IsEmojiCodePoint(int codepoint)
    {
        if ((uint)(codepoint - 0x1F000) <= (0x1FAFF - 0x1F000)) return true;
        if ((uint)(codepoint - 0x2600) <= (0x27BF - 0x2600)) return true;
        if ((uint)(codepoint - 0x231A) <= (0x23FA - 0x231A))
        {
            return codepoint is <= 0x231B
                or 0x2328
                or 0x23CF
                or >= 0x23E9 and <= 0x23F3 or >= 0x23F8;
        }
        return codepoint is 0x2B50 or 0x2B55 or 0x2B1B or 0x2B1C or 0x25FD or 0x25FE;
    }

    private static bool IsKeycapBase(int cp) => cp is >= '0' and <= '9' or '#' or '*';

    private static bool IsRegionalIndicator(int cp) => (uint)(cp - 0x1F1E6) <= (0x1F1FF - 0x1F1E6);

    private static bool IsSkinToneModifier(int cp) => (uint)(cp - 0x1F3FB) <= (0x1F3FF - 0x1F3FB);

    private static bool IsVs16PromotedEmojiBase(int cp)
        => cp is 0x00A9 or 0x00AE or 0x203C or 0x2049 or 0x2122 or 0x2139 or 0x24C2
            or 0x25AA or 0x25AB or 0x25B6 or 0x25C0 or 0x25FB or 0x25FC
            or 0x2934 or 0x2935 or 0x3030 or 0x303D or 0x3297 or 0x3299
            or >= 0x2194 and <= 0x2199 or 0x21A9 or 0x21AA
            or >= 0x2B05 and <= 0x2B07;

    private static void ConsumeEmojiExtenders(ReadOnlySpan<char> span, ref int pos)
    {
        while (pos < span.Length)
        {
            if (span[pos] == '\uFE0F')
            {
                pos++;
                continue;
            }

            if (TryDecodeCodePoint(span, pos, out var modCp, out var modLen))
            {
                if (IsSkinToneModifier(modCp))
                {
                    pos += modLen;
                    continue;
                }

                if ((uint)(modCp - 0xE0020) <= (0xE007F - 0xE0020))
                {
                    pos += modLen;
                    if (modCp == 0xE007F) break;
                    continue;
                }
            }

            break;
        }
    }

    private static int TryReadEmojiClusterLength(ReadOnlySpan<char> span, int index)
    {
        if (!TryDecodeCodePoint(span, index, out var firstCp, out var firstLen))
        {
            return 0;
        }

        if (IsKeycapBase(firstCp))
        {
            var keycapPos = index + firstLen;
            if (keycapPos < span.Length && span[keycapPos] == '\uFE0F') keycapPos++;
            if (keycapPos < span.Length && span[keycapPos] == '\u20E3') return (keycapPos + 1) - index;
            return 0;
        }

        if (IsRegionalIndicator(firstCp))
        {
            var nextPos = index + firstLen;
            if (TryDecodeCodePoint(span, nextPos, out var secondCp, out var secondLen) && IsRegionalIndicator(secondCp))
            {
                return (nextPos + secondLen) - index;
            }
            return firstLen;
        }

        var pos = index + firstLen;
        if (IsEmojiCodePoint(firstCp))
        {
            if (pos < span.Length && span[pos] == '\uFE0E') return 0;
        }
        else if (IsVs16PromotedEmojiBase(firstCp))
        {
            if (pos >= span.Length || span[pos] != '\uFE0F') return 0;
        }
        else
        {
            return 0;
        }

        ConsumeEmojiExtenders(span, ref pos);

        while (pos < span.Length && span[pos] == '\u200D')
        {
            var afterZwj = pos + 1;
            if (!TryDecodeCodePoint(span, afterZwj, out var joinedCp, out var joinedLen)) break;

            var afterJoined = afterZwj + joinedLen;
            var isValidJoined = IsEmojiCodePoint(joinedCp)
                ? (afterJoined >= span.Length || span[afterJoined] != '\uFE0E')
                : (IsVs16PromotedEmojiBase(joinedCp) && afterJoined < span.Length && span[afterJoined] == '\uFE0F');
            if (!isValidJoined) break;

            pos = afterJoined;
            ConsumeEmojiExtenders(span, ref pos);
        }

        return pos - index;
    }
}
