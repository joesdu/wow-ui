namespace WowUI.Layout;

/// <summary>Input parameters for measuring a text run or wrapped paragraph during layout.</summary>
public readonly record struct TextMeasureRequest(
    string Text,
    float FontSize,
    float MaxWidth = float.PositiveInfinity,
    int FontWeight = 500,
    float LineHeight = 0f,
    string? FontFamily = null);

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

            var unwrappedWidth = MeasureSpanWidth(hardLine, fontSize);
            if (unwrappedWidth > maxIntrinsic) maxIntrinsic = unwrappedWidth;

            var lineMinToken = MeasureWidestToken(hardLine, fontSize);
            if (lineMinToken > minIntrinsic) minIntrinsic = lineMinToken;

            if (!hasMaxWidth || unwrappedWidth <= maxWidth || hardLine.Length == 0)
            {
                totalLines++;
                if (unwrappedWidth > longestWrappedLine) longestWrappedLine = unwrappedWidth;
            }
            else
            {
                WrapHardLine(hardLine, fontSize, maxWidth, ref totalLines, ref longestWrappedLine);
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

    private static void WrapHardLine(
        ReadOnlySpan<char> line,
        float fontSize,
        float maxWidth,
        ref int totalLines,
        ref float longestLine)
    {
        float currentLineWidth = 0f;
        var i = 0;
        while (i < line.Length)
        {
            var tokenStart = i;
            var ch = line[i];
            if (char.IsWhiteSpace(ch))
            {
                while (i < line.Length && char.IsWhiteSpace(line[i])) i++;
            }
            else if (IsWideCharacter(ch))
            {
                i++;
            }
            else
            {
                while (i < line.Length && !char.IsWhiteSpace(line[i]) && !IsWideCharacter(line[i])) i++;
            }

            var token = line[tokenStart..i];
            var tokenWidth = MeasureSpanWidth(token, fontSize);
            var isWhitespaceToken = char.IsWhiteSpace(token[0]);

            if (currentLineWidth == 0f)
            {
                if (tokenWidth <= maxWidth || isWhitespaceToken)
                {
                    currentLineWidth = tokenWidth;
                }
                else
                {
                    // Single token wider than maxWidth: break across lines by character.
                    for (var c = 0; c < token.Length; c++)
                    {
                        var cw = EstimateCharWidth(token[c], fontSize);
                        if (currentLineWidth > 0f && currentLineWidth + cw > maxWidth)
                        {
                            totalLines++;
                            if (currentLineWidth > longestLine) longestLine = currentLineWidth;
                            currentLineWidth = cw;
                        }
                        else
                        {
                            currentLineWidth += cw;
                        }
                    }
                }
            }
            else if (currentLineWidth + tokenWidth <= maxWidth)
            {
                currentLineWidth += tokenWidth;
            }
            else
            {
                totalLines++;
                if (currentLineWidth > longestLine) longestLine = currentLineWidth;
                currentLineWidth = 0f;

                if (!isWhitespaceToken)
                {
                    if (tokenWidth <= maxWidth)
                    {
                        currentLineWidth = tokenWidth;
                    }
                    else
                    {
                        for (var c = 0; c < token.Length; c++)
                        {
                            var cw = EstimateCharWidth(token[c], fontSize);
                            if (currentLineWidth > 0f && currentLineWidth + cw > maxWidth)
                            {
                                totalLines++;
                                if (currentLineWidth > longestLine) longestLine = currentLineWidth;
                                currentLineWidth = cw;
                            }
                            else
                            {
                                currentLineWidth += cw;
                            }
                        }
                    }
                }
            }
        }

        totalLines++;
        if (currentLineWidth > longestLine) longestLine = currentLineWidth;
    }

    private static float MeasureSpanWidth(ReadOnlySpan<char> span, float fontSize)
    {
        float width = 0f;
        for (var i = 0; i < span.Length; i++)
        {
            width += EstimateCharWidth(span[i], fontSize);
        }
        return width;
    }

    private static float MeasureWidestToken(ReadOnlySpan<char> span, float fontSize)
    {
        float maxToken = 0f;
        float current = 0f;
        for (var i = 0; i < span.Length; i++)
        {
            var ch = span[i];
            if (char.IsWhiteSpace(ch))
            {
                if (current > maxToken) maxToken = current;
                current = 0f;
            }
            else if (IsWideCharacter(ch))
            {
                if (current > maxToken) maxToken = current;
                current = 0f;
                var wide = fontSize;
                if (wide > maxToken) maxToken = wide;
            }
            else
            {
                current += EstimateCharWidth(ch, fontSize);
            }
        }
        if (current > maxToken) maxToken = current;
        return maxToken;
    }

    private static float EstimateCharWidth(char ch, float fontSize)
    {
        if (IsWideCharacter(ch)) return fontSize;
        if (ch is ' ' or 'i' or 'l' or 'I' or '.' or ',' or ':' or ';' or '!' or '|' or '\'' or '`' or 't' or 'f' or 'j' or 'r')
            return fontSize * 0.35f;
        if (ch is 'W' or 'M' or 'm' or 'w' or '@' or '%')
            return fontSize * 0.85f;
        return fontSize * 0.6f;
    }

    private static bool IsWideCharacter(char ch)
        => ch >= '\u2E80' && ch <= '\uFFEF';
}
