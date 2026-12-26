using System.Collections.Immutable;
using System.Text;
using System.Text.RegularExpressions;
using WowUI.Core;
using WowUI.Style;

namespace WowUI.LiveMarkdown;

/// <summary>UTF-16 local character range within a <see cref="MarkdownTextBlock"/>.</summary>
public readonly record struct TextHighlightRange(int Start, int Length) : IComparable<TextHighlightRange>
{
    /// <summary>Exclusive UTF-16 end index.</summary>
    public int End => Start + Length;

    /// <summary>True when <see cref="Length"/> is less than or equal to zero.</summary>
    public bool IsEmpty => Length <= 0;

    /// <summary>Returns <see langword="true"/> when this range overlaps <paramref name="other"/>.</summary>
    public bool Overlaps(TextHighlightRange other)
        => !IsEmpty && !other.IsEmpty && Start < other.End && other.Start < End;

    /// <inheritdoc />
    public int CompareTo(TextHighlightRange other)
    {
        var cmp = Start.CompareTo(other.Start);
        return cmp != 0 ? cmp : Length.CompareTo(other.Length);
    }

    /// <summary>Compares two ranges by start offset, then length.</summary>
    public static bool operator <(TextHighlightRange left, TextHighlightRange right) => left.CompareTo(right) < 0;

    /// <summary>Compares two ranges by start offset, then length.</summary>
    public static bool operator <=(TextHighlightRange left, TextHighlightRange right) => left.CompareTo(right) <= 0;

    /// <summary>Compares two ranges by start offset, then length.</summary>
    public static bool operator >(TextHighlightRange left, TextHighlightRange right) => left.CompareTo(right) > 0;

    /// <summary>Compares two ranges by start offset, then length.</summary>
    public static bool operator >=(TextHighlightRange left, TextHighlightRange right) => left.CompareTo(right) >= 0;
}

/// <summary>Visual styling applied to highlighted text ranges (e.g., search matches or annotations).</summary>
public sealed record TextHighlightStyle
{
    /// <summary>Highlight background fill color.</summary>
    public ColorRgba? Background { get; init; }

    /// <summary>Highlight foreground text color.</summary>
    public ColorRgba? Foreground { get; init; }

    /// <summary>Optional highlight badge corner radius in DIPs.</summary>
    public float CornerRadius { get; init; }

    /// <summary>Optional padding around highlighted text in DIPs.</summary>
    public EdgeInsets Padding { get; init; }

    /// <summary>Optional border color around highlighted text.</summary>
    public ColorRgba? BorderColor { get; init; }

    /// <summary>Optional border thickness in DIPs.</summary>
    public float BorderThickness { get; init; }

    /// <summary>Whether to render an underline under highlighted text.</summary>
    public bool Underline { get; init; }

    /// <summary>Default amber search highlight style used when no custom style is registered.</summary>
    public static TextHighlightStyle DefaultSearch { get; } = new()
    {
        Background = new ColorRgba(255, 193, 7, 110),
        Foreground = new ColorRgba(31, 35, 40, 255),
        CornerRadius = 2f,
        Padding = EdgeInsets.Symmetric(0f, 1f)
    };
}

/// <summary>
/// Named collection of <see cref="TextHighlightStyle"/> entries inherited by <see cref="MarkdownTextBlock"/>
/// instances inside a <see cref="MarkdownRenderer"/>, API-aligned with <c>LiveMarkdown.Avalonia.TextHighlightStyles</c>.
/// </summary>
public sealed class TextHighlightStyles
{
    private readonly Dictionary<string, TextHighlightStyle> _styles = new(StringComparer.Ordinal);
    private long _version;

    /// <summary>Monotonically increasing mutation version.</summary>
    public long Version => _version;

    /// <summary>Number of registered named highlight styles.</summary>
    public int Count => _styles.Count;

    /// <summary>Raised whenever a style is added, replaced, removed, or cleared.</summary>
    public event Action? Changed;

    /// <summary>Sets or replaces the <see cref="TextHighlightStyle"/> registered under <paramref name="name"/>.</summary>
    public TextHighlightStyles Set(string name, TextHighlightStyle style)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentNullException.ThrowIfNull(style);
        _styles[name] = style;
        _version++;
        Changed?.Invoke();
        return this;
    }

    /// <summary>Removes the highlight style registered under <paramref name="name"/>.</summary>
    public bool Remove(string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        if (!_styles.Remove(name))
        {
            return false;
        }
        _version++;
        Changed?.Invoke();
        return true;
    }

    /// <summary>Attempts to retrieve the highlight style registered under <paramref name="name"/>.</summary>
    public bool TryGet(string name, out TextHighlightStyle style)
    {
        if (string.IsNullOrEmpty(name))
        {
            style = null!;
            return false;
        }
        return _styles.TryGetValue(name, out style!);
    }

    /// <summary>Returns <see langword="true"/> when a style is registered under <paramref name="name"/>.</summary>
    public bool Contains(string name) => !string.IsNullOrEmpty(name) && _styles.ContainsKey(name);

    /// <summary>Clears all registered highlight styles.</summary>
    public void Clear()
    {
        if (_styles.Count == 0)
        {
            return;
        }
        _styles.Clear();
        _version++;
        Changed?.Invoke();
    }
}

/// <summary>Options controlling literal or regex text search in <see cref="MarkdownRenderer.ApplyTextSearch(string, TextSearchOptions, string?, int)"/>.</summary>
[Flags]
public enum TextSearchOptions
{
    /// <summary>Case-insensitive substring search.</summary>
    None = 0,
    /// <summary>Matches exact character casing.</summary>
    CaseSensitive = 1 << 0,
    /// <summary>Matches only whole words delimited by non-word boundaries.</summary>
    WholeWord = 1 << 1,
    /// <summary>Interprets the search query as a .NET regular expression.</summary>
    Regex = 1 << 2
}

/// <summary>Delegate computing UTF-16 highlight ranges within a concrete <see cref="MarkdownTextBlock"/>.</summary>
public delegate IEnumerable<TextHighlightRange> TextSearchMatcher(MarkdownTextBlock block, string text);

/// <summary>Single text search match located inside a concrete <see cref="MarkdownTextBlock"/>.</summary>
public readonly record struct TextSearchMatch(
    MarkdownTextBlock Block,
    TextHighlightRange Range,
    string HighlightName);

/// <summary>Active highlight range entry stored on a <see cref="MarkdownTextBlock"/>.</summary>
public readonly record struct MarkdownTextHighlightEntry(
    TextHighlightRange Range,
    string HighlightName,
    int Priority);

/// <summary>Projected plain-text buffer corresponding to a single Markdown block or text region.</summary>
public sealed record MarkdownTextBuffer(
    string Text,
    MarkdownSourceSpan SourceSpan,
    int BlockIndex);

/// <summary>
/// Authoritative snapshot of searchable/copyable text buffers paired with the source version that produced them,
/// API-aligned with <c>LiveMarkdown.Avalonia</c>'s <c>RenderedTextProjection</c>.
/// </summary>
public sealed record RenderedTextProjection(
    long SourceVersion,
    IReadOnlyList<MarkdownTextBuffer> Buffers,
    string FullText)
{
    /// <summary>Shared empty projection instance.</summary>
    public static RenderedTextProjection Empty { get; } = new(0, ImmutableArray<MarkdownTextBuffer>.Empty, string.Empty);
}

/// <summary>
/// Off-screen Markdown-to-text projector aligned with <c>LiveMarkdown.Avalonia.MarkdownTextProjector</c>,
/// enabling search and text extraction without creating visual controls.
/// Subclasses can override <see cref="AppendInline"/> and <see cref="TryGetDirectInlineText"/> for custom inline nodes.
/// </summary>
public class MarkdownTextProjector
{
    /// <summary>Shared default projector instance.</summary>
    public static MarkdownTextProjector Default { get; } = new();

    /// <summary>Projects <paramref name="document"/> into searchable <see cref="MarkdownTextBuffer"/> segments.</summary>
    public static RenderedTextProjection Project(MarkdownDocument document, CancellationToken cancellationToken = default)
        => Default.ProjectDocument(document, cancellationToken);

    /// <summary>Projects <paramref name="document"/> using this projector instance.</summary>
    public RenderedTextProjection ProjectDocument(MarkdownDocument document, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(document);
        cancellationToken.ThrowIfCancellationRequested();

        var buffers = new List<MarkdownTextBuffer>(document.Blocks.Count);
        for (var i = 0; i < document.Blocks.Count; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            ProjectBlock(document.Blocks[i], buffers, cancellationToken);
        }

        if (buffers.Count == 0)
        {
            return new RenderedTextProjection(document.SourceVersion, ImmutableArray<MarkdownTextBuffer>.Empty, string.Empty);
        }

        var full = new StringBuilder();
        for (var i = 0; i < buffers.Count; i++)
        {
            if (i > 0) full.Append('\n');
            full.Append(buffers[i].Text);
        }

        return new RenderedTextProjection(document.SourceVersion, buffers.ToImmutableArray(), full.ToString());
    }

    /// <summary>Projects a single block into zero or more <see cref="MarkdownTextBuffer"/> entries.</summary>
    protected virtual void ProjectBlock(
        MarkdownBlock block,
        List<MarkdownTextBuffer> buffers,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(block);
        ArgumentNullException.ThrowIfNull(buffers);
        cancellationToken.ThrowIfCancellationRequested();

        switch (block)
        {
            case MarkdownHeading heading:
                AddInlineBuffer(heading.Inlines, heading.Span, buffers, cancellationToken);
                break;

            case MarkdownParagraph paragraph:
                AddInlineBuffer(paragraph.Inlines, paragraph.Span, buffers, cancellationToken);
                break;

            case MarkdownCodeBlock code:
                buffers.Add(new MarkdownTextBuffer(code.Code, code.Span, buffers.Count));
                break;

            case MarkdownMermaidBlock mermaid:
                buffers.Add(new MarkdownTextBuffer(mermaid.Code, mermaid.Span, buffers.Count));
                break;

            case MarkdownMathBlock math:
                buffers.Add(new MarkdownTextBuffer(LatexMathFormatter.ToUnicodeText(math.Latex), math.Span, buffers.Count));
                break;

            case MarkdownBlockQuote quote:
                for (var i = 0; i < quote.Blocks.Count; i++)
                {
                    ProjectBlock(quote.Blocks[i], buffers, cancellationToken);
                }
                break;

            case MarkdownAlertBlock alert:
                if (!string.IsNullOrEmpty(alert.Title))
                {
                    buffers.Add(new MarkdownTextBuffer(alert.Title, alert.Span, buffers.Count));
                }
                for (var i = 0; i < alert.Blocks.Count; i++)
                {
                    ProjectBlock(alert.Blocks[i], buffers, cancellationToken);
                }
                break;

            case MarkdownList list:
                for (var i = 0; i < list.Items.Count; i++)
                {
                    var item = list.Items[i];
                    for (var b = 0; b < item.Blocks.Count; b++)
                    {
                        ProjectBlock(item.Blocks[b], buffers, cancellationToken);
                    }
                }
                break;

            case MarkdownTable table:
                for (var h = 0; h < table.Headers.Count; h++)
                {
                    AddInlineBuffer(table.Headers[h], table.Span, buffers, cancellationToken);
                }
                for (var r = 0; r < table.Rows.Count; r++)
                {
                    var row = table.Rows[r];
                    for (var c = 0; c < row.Count; c++)
                    {
                        AddInlineBuffer(row[c], table.Span, buffers, cancellationToken);
                    }
                }
                break;

            case MarkdownFootnoteDefinition fn:
                for (var i = 0; i < fn.Blocks.Count; i++)
                {
                    ProjectBlock(fn.Blocks[i], buffers, cancellationToken);
                }
                break;

            case MarkdownHtmlBlock html:
                buffers.Add(new MarkdownTextBuffer(html.Html, html.Span, buffers.Count));
                break;
        }
    }

    /// <summary>Appends projected searchable text for <paramref name="inline"/> into <paramref name="builder"/>.</summary>
    protected virtual void AppendInline(
        MarkdownInline inline,
        StringBuilder builder,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(inline);
        ArgumentNullException.ThrowIfNull(builder);
        cancellationToken.ThrowIfCancellationRequested();

        if (TryGetDirectInlineText(inline, cancellationToken, out var direct))
        {
            builder.Append(direct.Span);
            return;
        }

        switch (inline)
        {
            case MarkdownEmphasis em:
                AppendInlines(em.Children, builder, cancellationToken);
                break;
            case MarkdownStrong strong:
                AppendInlines(strong.Children, builder, cancellationToken);
                break;
            case MarkdownStrikethrough strike:
                AppendInlines(strike.Children, builder, cancellationToken);
                break;
            case MarkdownLink link:
                if (link.Children.Count > 0)
                {
                    AppendInlines(link.Children, builder, cancellationToken);
                }
                else
                {
                    builder.Append(link.Text);
                }
                break;
            case MarkdownMathInline math:
                builder.Append(LatexMathFormatter.ToUnicodeText(math.Latex));
                break;
            case MarkdownFootnoteReference fn:
                builder.Append('[').Append(fn.Index).Append(']');
                break;
            case MarkdownLineBreak lb:
                builder.Append(lb.IsHard ? '\n' : ' ');
                break;
        }
    }

    /// <summary>
    /// Fast-path hook returning an existing slice for leaf inline nodes without allocating intermediate strings.
    /// </summary>
    protected virtual bool TryGetDirectInlineText(
        MarkdownInline inline,
        CancellationToken cancellationToken,
        out ReadOnlyMemory<char> text)
    {
        cancellationToken.ThrowIfCancellationRequested();
        switch (inline)
        {
            case MarkdownText t:
                text = t.Value.AsMemory();
                return true;
            case MarkdownCodeSpan c:
                text = c.Code.AsMemory();
                return true;
            case MarkdownAutoLink a:
                text = a.DisplayText.AsMemory();
                return true;
            case MarkdownImage img:
                text = img.AltText.AsMemory();
                return true;
            case MarkdownHtmlInline html:
                text = html.Html.AsMemory();
                return true;
            default:
                text = ReadOnlyMemory<char>.Empty;
                return false;
        }
    }

    internal string FlattenInlines(IReadOnlyList<MarkdownInline> inlines, CancellationToken cancellationToken)
    {
        if (inlines.Count == 0)
        {
            return string.Empty;
        }
        if (inlines.Count == 1 && TryGetDirectInlineText(inlines[0], cancellationToken, out var direct))
        {
            return direct.ToString();
        }

        var sb = new StringBuilder();
        AppendInlines(inlines, sb, cancellationToken);
        return sb.ToString();
    }

    private void AddInlineBuffer(
        IReadOnlyList<MarkdownInline> inlines,
        MarkdownSourceSpan span,
        List<MarkdownTextBuffer> buffers,
        CancellationToken cancellationToken)
    {
        var text = FlattenInlines(inlines, cancellationToken);
        buffers.Add(new MarkdownTextBuffer(text, span, buffers.Count));
    }

    private void AppendInlines(
        IReadOnlyList<MarkdownInline> inlines,
        StringBuilder builder,
        CancellationToken cancellationToken)
    {
        for (var i = 0; i < inlines.Count; i++)
        {
            AppendInline(inlines[i], builder, cancellationToken);
        }
    }

    internal static TextSearchMatcher CreateLiteralMatcher(string query, TextSearchOptions options, out bool isValidPattern)
    {
        isValidPattern = true;
        if (string.IsNullOrEmpty(query))
        {
            return static (_, _) => Array.Empty<TextHighlightRange>();
        }

        if ((options & TextSearchOptions.Regex) != 0)
        {
            var regexOptions = RegexOptions.CultureInvariant;
            if ((options & TextSearchOptions.CaseSensitive) == 0)
            {
                regexOptions |= RegexOptions.IgnoreCase;
            }
            var pattern = (options & TextSearchOptions.WholeWord) != 0 ? $@"\b(?:{query})\b" : query;
            try
            {
                var regex = new Regex(pattern, regexOptions, TimeSpan.FromMilliseconds(250));
                return (_, text) => MatchRegex(regex, text);
            }
            catch (RegexParseException)
            {
                isValidPattern = false;
                return static (_, _) => Array.Empty<TextHighlightRange>();
            }
        }

        var comparison = (options & TextSearchOptions.CaseSensitive) != 0
            ? StringComparison.Ordinal
            : StringComparison.OrdinalIgnoreCase;
        var wholeWord = (options & TextSearchOptions.WholeWord) != 0;

        return (_, text) => MatchLiteral(text, query, comparison, wholeWord);
    }

    private static List<TextHighlightRange> MatchRegex(Regex regex, string text)
    {
        var ranges = new List<TextHighlightRange>();
        if (string.IsNullOrEmpty(text)) return ranges;

        try
        {
            foreach (Match m in regex.Matches(text))
            {
                if (m.Success && m.Length > 0)
                {
                    ranges.Add(new TextHighlightRange(m.Index, m.Length));
                }
            }
        }
        catch (RegexMatchTimeoutException)
        {
            // Degrade gracefully without crashing the UI loop on catastrophic backtracking patterns.
        }
        return ranges;
    }

    private static List<TextHighlightRange> MatchLiteral(string text, string query, StringComparison comparison, bool wholeWord)
    {
        var ranges = new List<TextHighlightRange>();
        if (string.IsNullOrEmpty(text) || string.IsNullOrEmpty(query))
        {
            return ranges;
        }

        var pos = 0;
        while (pos <= text.Length - query.Length)
        {
            var idx = text.IndexOf(query, pos, comparison);
            if (idx < 0) break;

            var end = idx + query.Length;
            var isWordMatch = !wholeWord || (IsWordBoundaryBefore(text, idx) && IsWordBoundaryAfter(text, end));
            if (isWordMatch)
            {
                ranges.Add(new TextHighlightRange(idx, query.Length));
                pos = end;
            }
            else
            {
                pos = idx + 1;
            }
        }
        return ranges;
    }

    private static bool IsWordChar(char c) => char.IsLetterOrDigit(c) || c == '_';
    private static bool IsWordBoundaryBefore(string text, int start) => start <= 0 || !IsWordChar(text[start - 1]);
    private static bool IsWordBoundaryAfter(string text, int end) => end >= text.Length || !IsWordChar(text[end]);
}
