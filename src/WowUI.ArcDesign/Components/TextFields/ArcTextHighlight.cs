using System.Collections.Immutable;
using WowUI.Rendering.Abstractions;
using WowUI.Style;

namespace WowUI.ArcDesign;

/// <summary>
/// Describes an inline visual highlight range applied to editable text inside <see cref="ArcTextarea"/>
/// (such as custom <c>#file</c>, <c>@mention</c>, or command tokens overlaid on top of built-in syntax highlighting).
/// All spans preserve the editor's font size and font family so caret and selection hit-testing stay exact.
/// </summary>
public readonly record struct ArcTextHighlightSpan(
    int Start,
    int Length,
    ColorRgba? Foreground = null,
    ColorRgba? Background = null,
    int FontWeight = 0,
    TextFontStyle FontStyle = TextFontStyle.Normal,
    TextDecorations Decorations = TextDecorations.None);

/// <summary>
/// Callback delegate allowing applications to overlay custom inline highlight spans on top of
/// <see cref="ArcTextarea.SyntaxLanguage"/> highlighting without writing a Markdown parser.
/// </summary>
public delegate IReadOnlyList<ArcTextHighlightSpan>? ArcTextHighlightDecorator(
    string text,
    in ArcGlobalToken token);

/// <summary>
/// Pure C#, zero-reflection multi-line syntax styler that turns plain editor text into lossless,
/// caret-aligned <see cref="TextParagraphStyle"/> runs for <see cref="ArcTextarea"/>.
/// Supports stateful multi-line Markdown (fenced code blocks, ATX headings, blockquotes, lists,
/// bold/italic/strikethrough, inline code chips, and links), all <see cref="ArcSyntaxLanguage"/>
/// languages, and composable <see cref="ArcTextHighlightDecorator"/> overlays.
/// </summary>
public static class ArcTextSyntaxStyler
{
    private readonly record struct StyledRange(
        int Start,
        int Length,
        uint ForegroundRgba,
        uint BackgroundRgba,
        int FontWeight,
        TextFontStyle FontStyle,
        TextDecorations Decorations);

    /// <summary>
    /// Builds a lossless <see cref="TextParagraphStyle"/> covering 100% of UTF-16 characters in <paramref name="text"/>
    /// using <paramref name="language"/> syntax highlighting and optional <paramref name="decorator"/> overlays.
    /// </summary>
    public static TextParagraphStyle BuildParagraphStyle(
        string text,
        ArcSyntaxLanguage language,
        in ArcGlobalToken token,
        float fontSize,
        float lineHeight,
        string? fontFamily,
        ArcTextHighlightDecorator? decorator = null)
    {
        var effectiveFontSize = fontSize > 0f ? fontSize : token.TypeBase;
        var effectiveFamily = fontFamily ?? string.Empty;
        var effectiveLineHeight = lineHeight > 0f ? lineHeight : 0f;

        if (string.IsNullOrEmpty(text))
        {
            return new TextParagraphStyle
            {
                FontFamily = effectiveFamily,
                LineHeight = effectiveLineHeight
            }.CreateImmutableSnapshot();
        }

        var baseFg = token.Foreground.Packed;
        var baseRanges = new List<StyledRange>(16);

        if (language == ArcSyntaxLanguage.Markdown)
        {
            TokenizeMarkdownDocument(text, in token, baseRanges);
        }
        else if (language != ArcSyntaxLanguage.PlainText)
        {
            TokenizeCodeDocument(text, language, in token, baseRanges);
        }
        else
        {
            baseRanges.Add(new StyledRange(0, text.Length, baseFg, 0u, 400, TextFontStyle.Normal, TextDecorations.None));
        }

        var customSpans = decorator?.Invoke(text, in token);
        ImmutableArray<TextSpanRun> finalSpans = customSpans is { Count: > 0 }
            ? MergeWithCustomOverlays(text, baseRanges, customSpans, baseFg, effectiveFontSize, effectiveLineHeight, effectiveFamily)
            : MaterializeRanges(text, baseRanges, effectiveFontSize, effectiveLineHeight, effectiveFamily);

        return new TextParagraphStyle
        {
            FontFamily = effectiveFamily,
            LineHeight = effectiveLineHeight,
            Spans = finalSpans
        }.CreateImmutableSnapshot();
    }

    private static void TokenizeCodeDocument(
        string text,
        ArcSyntaxLanguage language,
        in ArcGlobalToken token,
        List<StyledRange> output)
    {
        var pos = 0;
        var defaultFg = token.Foreground.Packed;
        while (pos < text.Length)
        {
            var nl = text.IndexOf('\n', pos);
            var lineEnd = nl >= 0 ? nl : text.Length;
            var contentEnd = lineEnd > pos && text[lineEnd - 1] == '\r' ? lineEnd - 1 : lineEnd;

            if (contentEnd > pos)
            {
                var line = text.Substring(pos, contentEnd - pos);
                var tokens = ArcSyntaxHighlighter.TokenizeLine(line, language);
                for (var i = 0; i < tokens.Count; i++)
                {
                    var tok = tokens[i];
                    ResolveCodeTokenStyle(tok.Kind, in token, out var fg, out var weight, out var slant);
                    AppendRange(output, pos + tok.Start, tok.Length, fg, 0u, weight, slant, TextDecorations.None);
                }
            }

            if (lineEnd > contentEnd)
            {
                AppendRange(output, contentEnd, lineEnd - contentEnd, defaultFg, 0u, 400, TextFontStyle.Normal, TextDecorations.None);
            }
            if (nl >= 0)
            {
                AppendRange(output, nl, 1, defaultFg, 0u, 400, TextFontStyle.Normal, TextDecorations.None);
                pos = nl + 1;
            }
            else
            {
                break;
            }
        }
    }

    private static void ResolveCodeTokenStyle(
        ArcSyntaxTokenKind kind,
        in ArcGlobalToken token,
        out uint fgRgba,
        out int fontWeight,
        out TextFontStyle fontStyle)
    {
        fontWeight = 400;
        fontStyle = TextFontStyle.Normal;
        switch (kind)
        {
            case ArcSyntaxTokenKind.Keyword:
                fgRgba = token.Accent.Packed;
                fontWeight = 600;
                break;
            case ArcSyntaxTokenKind.Type:
                fgRgba = token.Info.Packed;
                break;
            case ArcSyntaxTokenKind.StringLiteral:
                fgRgba = token.Success.Packed;
                break;
            case ArcSyntaxTokenKind.Number:
                fgRgba = token.Warning.Packed;
                break;
            case ArcSyntaxTokenKind.Comment:
                fgRgba = token.TextMuted.Packed;
                fontStyle = TextFontStyle.Italic;
                break;
            case ArcSyntaxTokenKind.Property:
            case ArcSyntaxTokenKind.Tag:
                fgRgba = token.Accent.Packed;
                break;
            case ArcSyntaxTokenKind.Operator:
            case ArcSyntaxTokenKind.Punctuation:
                fgRgba = token.TextSecondary.Packed;
                break;
            default:
                fgRgba = token.Foreground.Packed;
                break;
        }
    }

    private static void TokenizeMarkdownDocument(string text, in ArcGlobalToken token, List<StyledRange> output)
    {
        var defaultFg = token.Foreground.Packed;
        var accentFg = token.Accent.Packed;
        var mutedFg = token.TextMuted.Packed;
        var secondaryFg = token.TextSecondary.Packed;
        var codeFg = token.Info.Packed;
        var codeBg = ResolveCodeChipBackground(in token).Packed;

        var inFence = false;
        var fenceChar = '\0';
        var fenceLen = 0;

        var pos = 0;
        while (pos < text.Length)
        {
            var nl = text.IndexOf('\n', pos);
            var lineEnd = nl >= 0 ? nl : text.Length;
            var contentEnd = lineEnd > pos && text[lineEnd - 1] == '\r' ? lineEnd - 1 : lineEnd;
            var contentLen = contentEnd - pos;

            if (contentLen > 0)
            {
                var lineSpan = text.AsSpan(pos, contentLen);
                if (TryMatchFence(lineSpan, inFence, fenceChar, fenceLen, out var matchedChar, out var matchedLen))
                {
                    if (!inFence)
                    {
                        inFence = true;
                        fenceChar = matchedChar;
                        fenceLen = matchedLen;
                    }
                    else
                    {
                        inFence = false;
                        fenceChar = '\0';
                        fenceLen = 0;
                    }
                    AppendRange(output, pos, contentLen, codeFg, codeBg, 600, TextFontStyle.Normal, TextDecorations.None);
                }
                else if (inFence)
                {
                    AppendRange(output, pos, contentLen, codeFg, codeBg, 400, TextFontStyle.Normal, TextDecorations.None);
                }
                else
                {
                    TokenizeMarkdownLine(text, pos, contentEnd, defaultFg, accentFg, mutedFg, secondaryFg, codeFg, codeBg, output);
                }
            }

            if (lineEnd > contentEnd)
            {
                AppendRange(output, contentEnd, lineEnd - contentEnd, defaultFg, 0u, 400, TextFontStyle.Normal, TextDecorations.None);
            }
            if (nl >= 0)
            {
                AppendRange(output, nl, 1, defaultFg, 0u, 400, TextFontStyle.Normal, TextDecorations.None);
                pos = nl + 1;
            }
            else
            {
                break;
            }
        }
    }

    private static void TokenizeMarkdownLine(
        string text,
        int lineStart,
        int lineEnd,
        uint defaultFg,
        uint accentFg,
        uint mutedFg,
        uint secondaryFg,
        uint codeFg,
        uint codeBg,
        List<StyledRange> output)
    {
        var i = lineStart;
        var ws = lineStart;
        while (ws < lineEnd && (text[ws] == ' ' || text[ws] == '\t')) ws++;

        // ATX Heading: 1..6 '#' followed by space/tab or end of line (does not hijack #/path file references).
        if (ws < lineEnd && text[ws] == '#')
        {
            var h = ws;
            while (h < lineEnd && text[h] == '#' && h - ws < 6) h++;
            if (h == lineEnd || text[h] == ' ' || text[h] == '\t')
            {
                AppendRange(output, lineStart, lineEnd - lineStart, accentFg, 0u, 700, TextFontStyle.Normal, TextDecorations.None);
                return;
            }
        }

        // Thematic break: --- / *** / ___
        if (IsThematicBreak(text.AsSpan(ws, lineEnd - ws)))
        {
            AppendRange(output, lineStart, lineEnd - lineStart, mutedFg, 0u, 400, TextFontStyle.Normal, TextDecorations.None);
            return;
        }

        // Blockquote: > ...
        if (ws < lineEnd && text[ws] == '>')
        {
            AppendRange(output, lineStart, lineEnd - lineStart, mutedFg, 0u, 400, TextFontStyle.Italic, TextDecorations.None);
            return;
        }

        // List marker prefix: "- ", "* ", "+ ", or "1. "
        if (ws < lineEnd)
        {
            if (text[ws] is '-' or '*' or '+' && ws + 1 < lineEnd && (text[ws + 1] == ' ' || text[ws + 1] == '\t'))
            {
                if (ws > lineStart)
                {
                    AppendRange(output, lineStart, ws - lineStart, defaultFg, 0u, 400, TextFontStyle.Normal, TextDecorations.None);
                }
                AppendRange(output, ws, 1, accentFg, 0u, 600, TextFontStyle.Normal, TextDecorations.None);
                i = ws + 1;
            }
            else if (char.IsAsciiDigit(text[ws]))
            {
                var d = ws;
                while (d < lineEnd && char.IsAsciiDigit(text[d])) d++;
                if (d < lineEnd && text[d] is '.' or ')' && d + 1 < lineEnd && (text[d + 1] == ' ' || text[d + 1] == '\t'))
                {
                    if (ws > lineStart)
                    {
                        AppendRange(output, lineStart, ws - lineStart, defaultFg, 0u, 400, TextFontStyle.Normal, TextDecorations.None);
                    }
                    AppendRange(output, ws, d - ws + 1, accentFg, 0u, 600, TextFontStyle.Normal, TextDecorations.None);
                    i = d + 1;
                }
            }
        }

        var plainStart = i;
        while (i < lineEnd)
        {
            var c = text[i];

            // Inline code span: `...` or ``...``
            if (c == '`')
            {
                var tickEnd = i;
                while (tickEnd < lineEnd && text[tickEnd] == '`') tickEnd++;
                var tickCount = tickEnd - i;
                var close = FindClosingTicks(text, tickEnd, lineEnd, tickCount);
                if (close >= 0)
                {
                    FlushPlain(output, plainStart, i, defaultFg);
                    var spanEnd = close + tickCount;
                    AppendRange(output, i, spanEnd - i, codeFg, codeBg, 400, TextFontStyle.Normal, TextDecorations.None);
                    i = spanEnd;
                    plainStart = i;
                    continue;
                }
            }

            // Image/link: ![alt](url) or [label](url)
            if ((c == '[' || (c == '!' && i + 1 < lineEnd && text[i + 1] == '['))
                && TryMatchMarkdownLink(text, i, lineEnd, out var linkEnd))
            {
                FlushPlain(output, plainStart, i, defaultFg);
                AppendRange(output, i, linkEnd - i, accentFg, 0u, 400, TextFontStyle.Normal, TextDecorations.Underline);
                i = linkEnd;
                plainStart = i;
                continue;
            }

            // Bold: **...** or __...__
            if ((c == '*' || c == '_') && i + 1 < lineEnd && text[i + 1] == c)
            {
                var validOpen = c == '*' || i == lineStart || !char.IsLetterOrDigit(text[i - 1]);
                if (validOpen && TryFindClosingPair(text, i + 2, lineEnd, c, out var closePair))
                {
                    FlushPlain(output, plainStart, i, defaultFg);
                    AppendRange(output, i, closePair - i, defaultFg, 0u, 700, TextFontStyle.Normal, TextDecorations.None);
                    i = closePair;
                    plainStart = i;
                    continue;
                }
            }

            // Strikethrough: ~~...~~
            if (c == '~' && i + 1 < lineEnd && text[i + 1] == '~'
                && TryFindClosingPair(text, i + 2, lineEnd, '~', out var closeStrike))
            {
                FlushPlain(output, plainStart, i, defaultFg);
                AppendRange(output, i, closeStrike - i, mutedFg, 0u, 400, TextFontStyle.Normal, TextDecorations.LineThrough);
                i = closeStrike;
                plainStart = i;
                continue;
            }

            // Italic: *...* or _..._ (preserving intraword snake_case underscores)
            if ((c == '*' || c == '_') && i + 1 < lineEnd && text[i + 1] != c && !char.IsWhiteSpace(text[i + 1]))
            {
                var validOpen = c == '*' || i == lineStart || !char.IsLetterOrDigit(text[i - 1]);
                if (validOpen && TryFindClosingSingle(text, i + 1, lineEnd, c, out var closeSingle))
                {
                    FlushPlain(output, plainStart, i, defaultFg);
                    AppendRange(output, i, closeSingle - i, secondaryFg, 0u, 400, TextFontStyle.Italic, TextDecorations.None);
                    i = closeSingle;
                    plainStart = i;
                    continue;
                }
            }

            i++;
        }

        FlushPlain(output, plainStart, lineEnd, defaultFg);
    }

    private static ImmutableArray<TextSpanRun> MaterializeRanges(
        string text,
        List<StyledRange> ranges,
        float fontSize,
        float lineHeight,
        string fontFamily)
    {
        var builder = ImmutableArray.CreateBuilder<TextSpanRun>(ranges.Count);
        for (var i = 0; i < ranges.Count; i++)
        {
            var r = ranges[i];
            if (r.Length <= 0) continue;
            builder.Add(new TextSpanRun(
                text.Substring(r.Start, r.Length),
                r.ForegroundRgba,
                fontSize,
                r.FontWeight,
                r.FontStyle,
                fontFamily,
                r.BackgroundRgba,
                lineHeight,
                r.Decorations));
        }
        return builder.DrainToImmutable();
    }

    private static ImmutableArray<TextSpanRun> MergeWithCustomOverlays(
        string text,
        List<StyledRange> baseRanges,
        IReadOnlyList<ArcTextHighlightSpan> customSpans,
        uint defaultFg,
        float fontSize,
        float lineHeight,
        string fontFamily)
    {
        var cuts = new SortedSet<int> { 0, text.Length };
        for (var i = 0; i < baseRanges.Count; i++)
        {
            cuts.Add(Math.Clamp(baseRanges[i].Start, 0, text.Length));
            cuts.Add(Math.Clamp(baseRanges[i].Start + baseRanges[i].Length, 0, text.Length));
        }

        var validCustom = new List<ArcTextHighlightSpan>(customSpans.Count);
        for (var i = 0; i < customSpans.Count; i++)
        {
            var cs = customSpans[i];
            var start = Math.Clamp(cs.Start, 0, text.Length);
            var end = Math.Clamp(cs.Start + cs.Length, start, text.Length);
            if (end <= start) continue;
            validCustom.Add(cs with { Start = start, Length = end - start });
            cuts.Add(start);
            cuts.Add(end);
        }

        if (validCustom.Count == 0)
        {
            return MaterializeRanges(text, baseRanges, fontSize, lineHeight, fontFamily);
        }

        var cutArray = new int[cuts.Count];
        cuts.CopyTo(cutArray);

        var builder = ImmutableArray.CreateBuilder<TextSpanRun>(cutArray.Length);
        var baseIdx = 0;
        for (var c = 0; c + 1 < cutArray.Length; c++)
        {
            var s = cutArray[c];
            var e = cutArray[c + 1];
            if (e <= s) continue;

            while (baseIdx < baseRanges.Count && baseRanges[baseIdx].Start + baseRanges[baseIdx].Length <= s)
            {
                baseIdx++;
            }

            var fg = defaultFg;
            var bg = 0u;
            var weight = 400;
            var slant = TextFontStyle.Normal;
            var dec = TextDecorations.None;

            if (baseIdx < baseRanges.Count && baseRanges[baseIdx].Start <= s && baseRanges[baseIdx].Start + baseRanges[baseIdx].Length >= e)
            {
                var br = baseRanges[baseIdx];
                fg = br.ForegroundRgba;
                bg = br.BackgroundRgba;
                weight = br.FontWeight;
                slant = br.FontStyle;
                dec = br.Decorations;
            }

            // Later custom spans override earlier ones cleanly.
            for (var k = 0; k < validCustom.Count; k++)
            {
                var cs = validCustom[k];
                if (cs.Start <= s && cs.Start + cs.Length >= e)
                {
                    if (cs.Foreground.HasValue) fg = cs.Foreground.Value.Packed;
                    if (cs.Background.HasValue) bg = cs.Background.Value.Packed;
                    if (cs.FontWeight > 0) weight = cs.FontWeight;
                    if (cs.FontStyle != TextFontStyle.Normal) slant = cs.FontStyle;
                    if (cs.Decorations != TextDecorations.None) dec |= cs.Decorations;
                }
            }

            builder.Add(new TextSpanRun(
                text.Substring(s, e - s),
                fg,
                fontSize,
                weight,
                slant,
                fontFamily,
                bg,
                lineHeight,
                dec));
        }

        return builder.DrainToImmutable();
    }

    private static ColorRgba ResolveCodeChipBackground(in ArcGlobalToken token)
        => token.IsDark ? token.SurfaceRaised : token.SurfaceMuted;

    private static void FlushPlain(List<StyledRange> output, int start, int end, uint defaultFg)
    {
        if (end > start)
        {
            AppendRange(output, start, end - start, defaultFg, 0u, 400, TextFontStyle.Normal, TextDecorations.None);
        }
    }

    private static void AppendRange(
        List<StyledRange> output,
        int start,
        int length,
        uint fg,
        uint bg,
        int weight,
        TextFontStyle slant,
        TextDecorations dec)
    {
        if (length <= 0) return;
        if (output.Count > 0)
        {
            var prev = output[^1];
            if (prev.Start + prev.Length == start
                && prev.ForegroundRgba == fg
                && prev.BackgroundRgba == bg
                && prev.FontWeight == weight
                && prev.FontStyle == slant
                && prev.Decorations == dec)
            {
                output[^1] = prev with { Length = prev.Length + length };
                return;
            }
        }
        output.Add(new StyledRange(start, length, fg, bg, weight, slant, dec));
    }

    private static bool TryMatchFence(
        ReadOnlySpan<char> line,
        bool inFence,
        char openChar,
        int openLen,
        out char fenceChar,
        out int fenceLen)
    {
        fenceChar = '\0';
        fenceLen = 0;
        var i = 0;
        while (i < line.Length && i < 3 && line[i] == ' ') i++;
        if (i >= line.Length || line[i] is not ('`' or '~')) return false;
        var ch = line[i];
        var j = i;
        while (j < line.Length && line[j] == ch) j++;
        var count = j - i;
        if (count < 3) return false;

        if (inFence)
        {
            if (ch != openChar || count < openLen) return false;
            for (var k = j; k < line.Length; k++)
            {
                if (!char.IsWhiteSpace(line[k])) return false;
            }
            fenceChar = ch;
            fenceLen = count;
            return true;
        }

        if (ch == '`')
        {
            for (var k = j; k < line.Length; k++)
            {
                if (line[k] == '`') return false;
            }
        }
        fenceChar = ch;
        fenceLen = count;
        return true;
    }

    private static bool IsThematicBreak(ReadOnlySpan<char> trimmed)
    {
        if (trimmed.Length < 3) return false;
        var marker = trimmed[0];
        if (marker is not ('-' or '*' or '_')) return false;
        var count = 0;
        for (var i = 0; i < trimmed.Length; i++)
        {
            if (trimmed[i] == marker) count++;
            else if (!char.IsWhiteSpace(trimmed[i])) return false;
        }
        return count >= 3;
    }

    private static int FindClosingTicks(string text, int start, int lineEnd, int tickCount)
    {
        var i = start;
        while (i < lineEnd)
        {
            if (text[i] != '`')
            {
                i++;
                continue;
            }
            var j = i;
            while (j < lineEnd && text[j] == '`') j++;
            if (j - i == tickCount) return i;
            i = j;
        }
        return -1;
    }

    private static bool TryMatchMarkdownLink(string text, int start, int lineEnd, out int end)
    {
        end = start;
        var openBracket = text[start] == '!' ? start + 1 : start;
        var closeBracket = text.IndexOf(']', openBracket + 1, lineEnd - openBracket - 1);
        if (closeBracket <= openBracket + 1 || closeBracket + 1 >= lineEnd || text[closeBracket + 1] != '(')
        {
            return false;
        }
        var closeParen = text.IndexOf(')', closeBracket + 2, lineEnd - closeBracket - 2);
        if (closeParen <= closeBracket + 1)
        {
            return false;
        }
        end = closeParen + 1;
        return true;
    }

    private static bool TryFindClosingPair(string text, int searchStart, int lineEnd, char marker, out int endExclusive)
    {
        endExclusive = searchStart;
        if (searchStart >= lineEnd || char.IsWhiteSpace(text[searchStart])) return false;
        for (var i = searchStart; i + 1 < lineEnd; i++)
        {
            if (text[i] == marker && text[i + 1] == marker && !char.IsWhiteSpace(text[i - 1]))
            {
                if (marker == '_' && i + 2 < lineEnd && char.IsLetterOrDigit(text[i + 2]))
                {
                    continue;
                }
                endExclusive = i + 2;
                return true;
            }
        }
        return false;
    }

    private static bool TryFindClosingSingle(string text, int searchStart, int lineEnd, char marker, out int endExclusive)
    {
        endExclusive = searchStart;
        for (var i = searchStart; i < lineEnd; i++)
        {
            if (text[i] != marker) continue;
            if (i + 1 < lineEnd && text[i + 1] == marker)
            {
                i++;
                continue;
            }
            if (char.IsWhiteSpace(text[i - 1])) continue;
            if (marker == '_' && i + 1 < lineEnd && char.IsLetterOrDigit(text[i + 1])) continue;
            endExclusive = i + 1;
            return true;
        }
        return false;
    }
}
