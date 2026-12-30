using System.Globalization;
using System.Text;
using WowUI.Core;
using WowUI.Style;

namespace WowUI.ArcDesign;

/// <summary>Block-level Markdown element kind emitted by <see cref="ArcMarkdown"/>.</summary>
public enum ArcMarkdownBlockKind : byte
{
    Paragraph = 0,
    Heading = 1,
    CodeBlock = 2,
    Blockquote = 3,
    BulletList = 4,
    OrderedList = 5,
    Divider = 6
}

/// <summary>Inline span kind inside paragraphs and list items in <see cref="ArcMarkdown"/>.</summary>
public enum ArcMarkdownInlineKind : byte
{
    Plain = 0,
    Code = 1,
    Bold = 2,
    Italic = 3,
    Link = 4
}

/// <summary>Inline parsed Markdown run.</summary>
public sealed record ArcMarkdownInlineRun(
    string RunKey,
    ArcMarkdownInlineKind Kind,
    string Text,
    string? Url = null);

/// <summary>Single code line or list item line inside an <see cref="ArcMarkdownBlock"/>.</summary>
public sealed record ArcMarkdownLine(
    string LineKey,
    string Text,
    string Marker,
    IReadOnlyList<ArcMarkdownInlineRun> Runs);

/// <summary>Block-level parsed Markdown AST node rendered by <see cref="ArcMarkdown"/>.</summary>
public sealed record ArcMarkdownBlock(
    string BlockKey,
    ArcMarkdownBlockKind Kind,
    int Level,
    string Text,
    string Language,
    IReadOnlyList<ArcMarkdownInlineRun> Runs,
    IReadOnlyList<ArcMarkdownLine> Lines);

/// <summary>
/// Zero-reflection streaming Markdown renderer (<c>ArcMarkdown.wowui</c> + <c>ArcMarkdown.wowui.cs</c>)
/// parsing headings, paragraphs, inline code/bold/links, bullet &amp; numbered lists, blockquotes, dividers,
/// and fenced code blocks (including incomplete streaming fences) into WowUI nodes.
/// </summary>
public partial class ArcMarkdown
{
    private string? _cachedContent;

    /// <summary>Deterministically parsed Markdown blocks for the current <see cref="Content"/>.</summary>
    public IReadOnlyList<ArcMarkdownBlock> Blocks
    {
        get
        {
            var raw = Content ?? string.Empty;
            if (!string.Equals(_cachedContent, raw, StringComparison.Ordinal))
            {
                _cachedContent = raw;
                field = Parse(raw);
            }
            return field;
        }
    } = [];

    /// <summary>Parses Markdown text into immutable <see cref="ArcMarkdownBlock"/> nodes with zero reflection.</summary>
    public static IReadOnlyList<ArcMarkdownBlock> Parse(string? content)
    {
        if (string.IsNullOrEmpty(content))
        {
            return [];
        }

        var normalized = content.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n');
        var rawLines = normalized.Split('\n');
        var blocks = new List<ArcMarkdownBlock>(8);
        var inv = CultureInfo.InvariantCulture;
        var i = 0;

        while (i < rawLines.Length)
        {
            var line = rawLines[i];
            var trimmed = line.Trim();

            if (trimmed.Length == 0)
            {
                i++;
                continue;
            }

            var blockIdx = blocks.Count;
            var blockKey = string.Create(inv, $"b{blockIdx}");

            // 1. Fenced code block (```lang ... ```) — handles unclosed streaming fences gracefully
            if (trimmed.StartsWith("```", StringComparison.Ordinal))
            {
                var lang = trimmed.Length > 3 ? trimmed[3..].Trim() : string.Empty;
                i++;
                var codeLines = new List<ArcMarkdownLine>(8);
                while (i < rawLines.Length)
                {
                    if (rawLines[i].TrimStart().StartsWith("```", StringComparison.Ordinal))
                    {
                        i++;
                        break;
                    }
                    var codeIdx = codeLines.Count;
                    codeLines.Add(new ArcMarkdownLine(
                        string.Create(inv, $"{blockKey}_c{codeIdx}"),
                        rawLines[i],
                        string.Empty,
                        []));
                    i++;
                }
                blocks.Add(new ArcMarkdownBlock(
                    blockKey,
                    ArcMarkdownBlockKind.CodeBlock,
                    0,
                    string.Empty,
                    lang,
                    [],
                    codeLines));
                continue;
            }

            // 2. Horizontal divider (--- / *** / ___)
            if (IsHorizontalRule(trimmed))
            {
                blocks.Add(new ArcMarkdownBlock(
                    blockKey,
                    ArcMarkdownBlockKind.Divider,
                    0,
                    string.Empty,
                    string.Empty,
                    [],
                    []));
                i++;
                continue;
            }

            // 3. ATX Heading (#..######)
            if (TryParseHeading(trimmed, out var level, out var headingText))
            {
                blocks.Add(new ArcMarkdownBlock(
                    blockKey,
                    ArcMarkdownBlockKind.Heading,
                    level,
                    headingText,
                    string.Empty,
                    [],
                    []));
                i++;
                continue;
            }

            // 4. Blockquote (> ...)
            if (trimmed.StartsWith('>'))
            {
                var quoteSb = new StringBuilder();
                while (i < rawLines.Length)
                {
                    var qt = rawLines[i].Trim();
                    if (!qt.StartsWith('>')) break;
                    var part = qt.Length > 1 && qt[1] == ' ' ? qt[2..] : qt[1..];
                    if (quoteSb.Length > 0) quoteSb.Append(' ');
                    quoteSb.Append(part.Trim());
                    i++;
                }
                blocks.Add(new ArcMarkdownBlock(
                    blockKey,
                    ArcMarkdownBlockKind.Blockquote,
                    0,
                    quoteSb.ToString(),
                    string.Empty,
                    [],
                    []));
                continue;
            }

            // 5. Unordered bullet list (- / * / +)
            if (TryParseBulletItem(trimmed, out _))
            {
                var items = new List<ArcMarkdownLine>(4);
                while (i < rawLines.Length && TryParseBulletItem(rawLines[i].Trim(), out var itemText))
                {
                    var lineKey = string.Create(inv, $"{blockKey}_li{items.Count}");
                    items.Add(new ArcMarkdownLine(lineKey, itemText, "•", ParseInlineRuns(lineKey, itemText)));
                    i++;
                }
                blocks.Add(new ArcMarkdownBlock(
                    blockKey,
                    ArcMarkdownBlockKind.BulletList,
                    0,
                    string.Empty,
                    string.Empty,
                    [],
                    items));
                continue;
            }

            // 6. Ordered numbered list (1. ...)
            if (TryParseOrderedItem(trimmed, out _, out _))
            {
                var items = new List<ArcMarkdownLine>(4);
                while (i < rawLines.Length && TryParseOrderedItem(rawLines[i].Trim(), out var numMarker, out var itemText))
                {
                    var lineKey = string.Create(inv, $"{blockKey}_ol{items.Count}");
                    items.Add(new ArcMarkdownLine(lineKey, itemText, numMarker, ParseInlineRuns(lineKey, itemText)));
                    i++;
                }
                blocks.Add(new ArcMarkdownBlock(
                    blockKey,
                    ArcMarkdownBlockKind.OrderedList,
                    0,
                    string.Empty,
                    string.Empty,
                    [],
                    items));
                continue;
            }

            // 7. Paragraph (coalesce consecutive plain lines)
            var paraSb = new StringBuilder();
            while (i < rawLines.Length)
            {
                var t = rawLines[i].Trim();
                if (t.Length == 0
                    || t.StartsWith("```", StringComparison.Ordinal)
                    || t.StartsWith('>')
                    || IsHorizontalRule(t)
                    || TryParseHeading(t, out _, out _)
                    || TryParseBulletItem(t, out _)
                    || TryParseOrderedItem(t, out _, out _))
                {
                    break;
                }
                if (paraSb.Length > 0) paraSb.Append(' ');
                paraSb.Append(t);
                i++;
            }

            var paraText = paraSb.ToString();
            blocks.Add(new ArcMarkdownBlock(
                blockKey,
                ArcMarkdownBlockKind.Paragraph,
                0,
                paraText,
                string.Empty,
                ParseInlineRuns(blockKey, paraText),
                []));
        }

        return blocks;
    }

    partial void OnBuilding(ref ComponentMountContext ctx, ref DisposableBag disposables)
    {
        AttachArena(ctx.Arena);
    }

    partial void OnBuilt(ref ComponentMountContext ctx, NodeId rootNode, ref DisposableBag disposables)
    {
        ApplyRootSemantics(ctx.Arena, rootNode, role: SemanticsRole.Group, name: "Markdown Content");
        BindConfigThemeIfPresent(ctx.Arena, rootNode, ref disposables);
    }

    protected override void RegisterOwnStyleSheet(
        NodeArena arena,
        in ResolvedTheme theme,
        StyleSheetCache cache,
        ArcConfigProvider? config)
    {
        var token = ResolveArcToken(in theme, config, out var patchHash);
        ActiveStyleSheet = RegisterGeneratedStyleSheet(arena, in theme, in token, cache, patchHash);
    }

    private static bool IsHorizontalRule(string trimmed)
    {
        if (trimmed.Length < 3) return false;
        var ch = trimmed[0];
        if (ch is not ('-' or '*' or '_')) return false;
        var count = 0;
        for (var i = 0; i < trimmed.Length; i++)
        {
            if (trimmed[i] == ch) count++;
            else if (!char.IsWhiteSpace(trimmed[i])) return false;
        }
        return count >= 3;
    }

    private static bool TryParseHeading(string trimmed, out int level, out string text)
    {
        level = 0;
        text = string.Empty;
        var hashes = 0;
        while (hashes < trimmed.Length && hashes < 6 && trimmed[hashes] == '#')
        {
            hashes++;
        }
        if (hashes == 0 || hashes >= trimmed.Length || trimmed[hashes] != ' ')
        {
            return false;
        }
        level = hashes;
        text = trimmed[(hashes + 1)..].Trim();
        return true;
    }

    private static bool TryParseBulletItem(string trimmed, out string text)
    {
        if (trimmed.Length >= 2 && (trimmed[0] is '-' or '*' or '+') && trimmed[1] == ' ')
        {
            text = trimmed[2..].Trim();
            return true;
        }
        text = string.Empty;
        return false;
    }

    private static bool TryParseOrderedItem(string trimmed, out string marker, out string text)
    {
        marker = string.Empty;
        text = string.Empty;
        var digits = 0;
        while (digits < trimmed.Length && char.IsAsciiDigit(trimmed[digits]))
        {
            digits++;
        }
        if (digits == 0 || digits + 2 > trimmed.Length || trimmed[digits] != '.' || trimmed[digits + 1] != ' ')
        {
            return false;
        }
        marker = trimmed[..(digits + 1)];
        text = trimmed[(digits + 2)..].Trim();
        return true;
    }

    private static List<ArcMarkdownInlineRun> ParseInlineRuns(string keyPrefix, string text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return [];
        }

        var runs = new List<ArcMarkdownInlineRun>(4);
        var inv = CultureInfo.InvariantCulture;
        var plain = new StringBuilder();
        var i = 0;

        void FlushPlain()
        {
            if (plain.Length == 0) return;
            runs.Add(new ArcMarkdownInlineRun(
                string.Create(inv, $"{keyPrefix}_r{runs.Count}"),
                ArcMarkdownInlineKind.Plain,
                plain.ToString()));
            plain.Clear();
        }

        while (i < text.Length)
        {
            var c = text[i];

            // Inline code: `code`
            if (c == '`')
            {
                var close = text.IndexOf('`', i + 1);
                if (close > i + 1)
                {
                    FlushPlain();
                    runs.Add(new ArcMarkdownInlineRun(
                        string.Create(inv, $"{keyPrefix}_r{runs.Count}"),
                        ArcMarkdownInlineKind.Code,
                        text[(i + 1)..close]));
                    i = close + 1;
                    continue;
                }
            }

            // Bold: **text**
            if (c == '*' && i + 1 < text.Length && text[i + 1] == '*')
            {
                var close = text.IndexOf("**", i + 2, StringComparison.Ordinal);
                if (close > i + 2)
                {
                    FlushPlain();
                    runs.Add(new ArcMarkdownInlineRun(
                        string.Create(inv, $"{keyPrefix}_r{runs.Count}"),
                        ArcMarkdownInlineKind.Bold,
                        text[(i + 2)..close]));
                    i = close + 2;
                    continue;
                }
            }

            // Italic: *text*
            if (c == '*' && i + 1 < text.Length && text[i + 1] != '*' && !char.IsWhiteSpace(text[i + 1]))
            {
                var searchFrom = i + 2;
                var close = -1;
                while (searchFrom < text.Length)
                {
                    var candidate = text.IndexOf('*', searchFrom);
                    if (candidate < 0) break;
                    if (candidate + 1 < text.Length && text[candidate + 1] == '*')
                    {
                        searchFrom = candidate + 2;
                        continue;
                    }
                    if (!char.IsWhiteSpace(text[candidate - 1]))
                    {
                        close = candidate;
                        break;
                    }
                    searchFrom = candidate + 1;
                }
                if (close > i + 1)
                {
                    FlushPlain();
                    runs.Add(new ArcMarkdownInlineRun(
                        string.Create(inv, $"{keyPrefix}_r{runs.Count}"),
                        ArcMarkdownInlineKind.Italic,
                        text[(i + 1)..close]));
                    i = close + 1;
                    continue;
                }
            }

            // Link: [label](url)
            if (c == '[')
            {
                var closeBracket = text.IndexOf(']', i + 1);
                if (closeBracket > i + 1 && closeBracket + 1 < text.Length && text[closeBracket + 1] == '(')
                {
                    var closeParen = text.IndexOf(')', closeBracket + 2);
                    if (closeParen > closeBracket + 2)
                    {
                        FlushPlain();
                        var label = text[(i + 1)..closeBracket];
                        var url = text[(closeBracket + 2)..closeParen];
                        runs.Add(new ArcMarkdownInlineRun(
                            string.Create(inv, $"{keyPrefix}_r{runs.Count}"),
                            ArcMarkdownInlineKind.Link,
                            label,
                            url));
                        i = closeParen + 1;
                        continue;
                    }
                }
            }

            plain.Append(c);
            i++;
        }

        FlushPlain();
        return runs;
    }
}
