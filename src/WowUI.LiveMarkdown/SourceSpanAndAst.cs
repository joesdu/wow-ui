using System.Collections.Immutable;

namespace WowUI.LiveMarkdown;

/// <summary>UTF-16 character range within a Markdown source document.</summary>
public readonly record struct MarkdownSourceSpan(int Start, int Length) : IComparable<MarkdownSourceSpan>
{
    /// <summary>An empty span positioned at offset 0.</summary>
    public static MarkdownSourceSpan Empty => new(0, 0);

    /// <summary>Exclusive UTF-16 end offset (<see cref="Start"/> + <see cref="Length"/>).</summary>
    public int End => Start + Length;

    /// <summary>True when <see cref="Length"/> is zero.</summary>
    public bool IsEmpty => Length <= 0;

    /// <summary>Returns <see langword="true"/> when this span overlaps or touches <paramref name="other"/>.</summary>
    public bool Intersects(MarkdownSourceSpan other)
    {
        if (IsEmpty && other.IsEmpty)
        {
            return Start == other.Start;
        }

        return Start <= other.End && other.Start <= End;
    }

    /// <summary>Returns <see langword="true"/> when <paramref name="offset"/> falls inside <c>[Start, End)</c>.</summary>
    public bool Contains(int offset) => offset >= Start && offset < End;

    /// <summary>Returns a span covering both <paramref name="first"/> and <paramref name="second"/>.</summary>
    public static MarkdownSourceSpan Union(MarkdownSourceSpan first, MarkdownSourceSpan second)
    {
        if (first.IsEmpty)
        {
            return second;
        }
        if (second.IsEmpty)
        {
            return first;
        }

        var start = Math.Min(first.Start, second.Start);
        var end = Math.Max(first.End, second.End);
        return new MarkdownSourceSpan(start, Math.Max(0, end - start));
    }

    /// <inheritdoc />
    public int CompareTo(MarkdownSourceSpan other)
    {
        var cmp = Start.CompareTo(other.Start);
        return cmp != 0 ? cmp : Length.CompareTo(other.Length);
    }

    /// <summary>Compares two source spans by start offset, then length.</summary>
    public static bool operator <(MarkdownSourceSpan left, MarkdownSourceSpan right) => left.CompareTo(right) < 0;

    /// <summary>Compares two source spans by start offset, then length.</summary>
    public static bool operator <=(MarkdownSourceSpan left, MarkdownSourceSpan right) => left.CompareTo(right) <= 0;

    /// <summary>Compares two source spans by start offset, then length.</summary>
    public static bool operator >(MarkdownSourceSpan left, MarkdownSourceSpan right) => left.CompareTo(right) > 0;

    /// <summary>Compares two source spans by start offset, then length.</summary>
    public static bool operator >=(MarkdownSourceSpan left, MarkdownSourceSpan right) => left.CompareTo(right) >= 0;
}

/// <summary>Horizontal column alignment for a GitHub Flavored Markdown table column.</summary>
public enum MarkdownTableAlignment : byte
{
    /// <summary>No explicit alignment (<c>---</c>).</summary>
    None = 0,
    /// <summary>Left aligned (<c>:---</c>).</summary>
    Left = 1,
    /// <summary>Center aligned (<c>:---:</c>).</summary>
    Center = 2,
    /// <summary>Right aligned (<c>---:</c>).</summary>
    Right = 3
}

/// <summary>GitHub-style callout/alert severity recognized inside blockquotes (<c>&gt; [!NOTE]</c>, etc.).</summary>
public enum MarkdownAlertKind : byte
{
    /// <summary>Informational note (<c>[!NOTE]</c>).</summary>
    Note = 0,
    /// <summary>Helpful tip (<c>[!TIP]</c>).</summary>
    Tip = 1,
    /// <summary>Essential requirement (<c>[!IMPORTANT]</c>).</summary>
    Important = 2,
    /// <summary>Potential problem (<c>[!WARNING]</c>).</summary>
    Warning = 3,
    /// <summary>High-risk caution (<c>[!CAUTION]</c>).</summary>
    Caution = 4
}

/// <summary>Reference link definition parsed from <c>[label]: destination "title"</c>.</summary>
public sealed record MarkdownLinkDefinition(
    string Label,
    string Destination,
    string? Title = null,
    MarkdownSourceSpan Span = default);

/// <summary>Base type for all immutable Markdown AST syntax nodes (blocks, inlines, and document).</summary>
public abstract record MarkdownSyntaxNode
{
    /// <summary>UTF-16 character range of this node within <see cref="MarkdownDocument.Source"/>.</summary>
    public MarkdownSourceSpan Span { get; init; }
}

/// <summary>Base type for immutable Markdown inline nodes.</summary>
public abstract record MarkdownInline : MarkdownSyntaxNode;

/// <summary>Plain text run inside an inline sequence.</summary>
public sealed record MarkdownText(string Value) : MarkdownInline;

/// <summary>Italic emphasis span (<c>*text*</c> or <c>_text_</c>).</summary>
public sealed record MarkdownEmphasis(IReadOnlyList<MarkdownInline> Children) : MarkdownInline;

/// <summary>Strong/bold emphasis span (<c>**text**</c> or <c>__text__</c>).</summary>
public sealed record MarkdownStrong(IReadOnlyList<MarkdownInline> Children) : MarkdownInline;

/// <summary>GFM strikethrough span (<c>~~text~~</c>).</summary>
public sealed record MarkdownStrikethrough(IReadOnlyList<MarkdownInline> Children) : MarkdownInline;

/// <summary>Inline monospace code span (<c>`code`</c> or multi-backtick code span).</summary>
public sealed record MarkdownCodeSpan(string Code) : MarkdownInline;

/// <summary>Inline hyperlink (<c>[text](destination "title")</c> or reference link).</summary>
public sealed record MarkdownLink(string Text, string Destination, string? Title = null) : MarkdownInline
{
    /// <summary>Parsed inline children of the link label (defaults to a single <see cref="MarkdownText"/> when unspecified).</summary>
    public IReadOnlyList<MarkdownInline> Children { get; init; } = string.IsNullOrEmpty(Text)
        ? []
        : ImmutableArray.Create<MarkdownInline>(new MarkdownText(Text));
}

/// <summary>Inline image (<c>![alt](destination "title")</c> or reference image).</summary>
public sealed record MarkdownImage(string AltText, string Destination, string? Title = null) : MarkdownInline;

/// <summary>Automatic URI or email hyperlink (<c>&lt;https://...&gt;</c> or GFM bare URL).</summary>
public sealed record MarkdownAutoLink(string Destination) : MarkdownInline
{
    /// <summary>Visible label rendered for this autolink (defaults to <see cref="Destination"/>).</summary>
    public string DisplayText { get; init; } = Destination;

    /// <summary>True when this autolink represents an email address (<c>mailto:</c>).</summary>
    public bool IsEmail { get; init; }
}

/// <summary>Soft or hard line break inside a paragraph or heading.</summary>
public sealed record MarkdownLineBreak(bool IsHard) : MarkdownInline;

/// <summary>Raw inline HTML tag or fragment (e.g. <c>&lt;br&gt;</c>, <c>&lt;kbd&gt;Ctrl&lt;/kbd&gt;</c>).</summary>
public sealed record MarkdownHtmlInline(string Html) : MarkdownInline;

/// <summary>Inline LaTeX math expression (<c>$E=mc^2$</c>).</summary>
public sealed record MarkdownMathInline(string Latex) : MarkdownInline;

/// <summary>Inline footnote reference (<c>[^note]</c>).</summary>
public sealed record MarkdownFootnoteReference(string Label, int Index) : MarkdownInline;

/// <summary>Base type for immutable Markdown block nodes.</summary>
public abstract record MarkdownBlock : MarkdownSyntaxNode;

/// <summary>ATX (<c>#..######</c>) or Setext heading block.</summary>
public sealed record MarkdownHeading(int Level, IReadOnlyList<MarkdownInline> Inlines) : MarkdownBlock;

/// <summary>Paragraph block containing inline elements.</summary>
public sealed record MarkdownParagraph(IReadOnlyList<MarkdownInline> Inlines) : MarkdownBlock;

/// <summary>Horizontal thematic break (<c>---</c>, <c>***</c>, <c>___</c>).</summary>
public sealed record MarkdownThematicBreak : MarkdownBlock;

/// <summary>Fenced or indented code block.</summary>
public sealed record MarkdownCodeBlock(string Language, string Code) : MarkdownBlock
{
    /// <summary>Full fence info string following the opening backticks/tildes (may include metadata beyond language).</summary>
    public string InfoString { get; init; } = Language;

    /// <summary>True when parsed from a fenced code block; false for 4-space indented code blocks.</summary>
    public bool IsFenced { get; init; } = true;

    /// <summary>True when the closing fence was present (false while still streaming an unclosed fence).</summary>
    public bool IsClosed { get; init; } = true;
}

/// <summary>Fenced Mermaid diagram block (<c>```mermaid ... ```</c>).</summary>
public sealed record MarkdownMermaidBlock(string Code) : MarkdownBlock
{
    /// <summary>True when the closing fence was present (false while still streaming an unclosed fence).</summary>
    public bool IsClosed { get; init; } = true;
}

/// <summary>Blockquote container (<c>&gt; ...</c>) supporting arbitrarily nested blocks.</summary>
public sealed record MarkdownBlockQuote(IReadOnlyList<MarkdownBlock> Blocks) : MarkdownBlock;

/// <summary>GitHub-style callout/alert container (<c>&gt; [!NOTE]</c>, <c>&gt; [!WARNING]</c>, etc.).</summary>
public sealed record MarkdownAlertBlock(
    MarkdownAlertKind Kind,
    string Title,
    IReadOnlyList<MarkdownBlock> Blocks) : MarkdownBlock;

/// <summary>Ordered or unordered list block.</summary>
public sealed record MarkdownList(bool Ordered, IReadOnlyList<MarkdownListItem> Items) : MarkdownBlock
{
    /// <summary>Starting sequence number for ordered lists (default <c>1</c>).</summary>
    public int StartIndex { get; init; } = 1;

    /// <summary>True when items are separated by blank lines (loose list spacing).</summary>
    public bool IsLoose { get; init; }
}

/// <summary>Single item inside a <see cref="MarkdownList"/>, optionally carrying a GFM task checkbox.</summary>
public sealed record MarkdownListItem(bool IsTask, bool IsChecked, IReadOnlyList<MarkdownBlock> Blocks) : MarkdownSyntaxNode;

/// <summary>GFM pipe table block with typed per-column alignments.</summary>
public sealed record MarkdownTable(
    IReadOnlyList<IReadOnlyList<MarkdownInline>> Headers,
    IReadOnlyList<IReadOnlyList<IReadOnlyList<MarkdownInline>>> Rows,
    bool[] Alignment) : MarkdownBlock
{
    /// <summary>Exact per-column horizontal alignments (<see cref="MarkdownTableAlignment"/>).</summary>
    public IReadOnlyList<MarkdownTableAlignment> ColumnAlignments { get; init; } = DeriveColumnAlignments(Alignment);

    private static ImmutableArray<MarkdownTableAlignment> DeriveColumnAlignments(bool[]? legacyAlignment)
    {
        if (legacyAlignment is null || legacyAlignment.Length == 0)
        {
            return [];
        }

        var builder = ImmutableArray.CreateBuilder<MarkdownTableAlignment>(legacyAlignment.Length);
        for (var i = 0; i < legacyAlignment.Length; i++)
        {
            builder.Add(legacyAlignment[i] ? MarkdownTableAlignment.Left : MarkdownTableAlignment.Right);
        }
        return builder.MoveToImmutable();
    }
}

/// <summary>Display-level LaTeX math block (<c>$$...$$</c> or fenced <c>```math</c>/<c>```latex</c>).</summary>
public sealed record MarkdownMathBlock(string Latex) : MarkdownBlock
{
    /// <summary>True when the closing delimiter was present.</summary>
    public bool IsClosed { get; init; } = true;
}

/// <summary>Raw HTML block.</summary>
public sealed record MarkdownHtmlBlock(string Html) : MarkdownBlock;

/// <summary>Footnote definition block (<c>[^label]: content</c>).</summary>
public sealed record MarkdownFootnoteDefinition(
    string Label,
    int Index,
    IReadOnlyList<MarkdownBlock> Blocks) : MarkdownBlock;

/// <summary>An immutable parsed Markdown document snapshot with on-demand source text materialization during streaming.</summary>
public sealed record MarkdownDocument : MarkdownSyntaxNode
{
    private string? _materializedSource;
    private readonly IReadOnlyList<string>? _sourceChunks;
    private readonly int _sourceChunkCount;
    private readonly int _lazySourceLength;

    /// <summary>Initializes an immutable <see cref="MarkdownDocument"/> with an already-materialized <paramref name="Source"/> string.</summary>
    public MarkdownDocument(IReadOnlyList<MarkdownBlock> Blocks, string Source)
    {
        this.Blocks = Blocks ?? [];
        _materializedSource = Source ?? string.Empty;
        _lazySourceLength = _materializedSource.Length;
    }

    internal MarkdownDocument(
        IReadOnlyList<MarkdownBlock> blocks,
        IReadOnlyList<string> sourceChunks,
        int sourceChunkCount,
        int sourceLength)
    {
        Blocks = blocks ?? [];
        _sourceChunks = sourceChunks;
        _sourceChunkCount = sourceChunkCount;
        _lazySourceLength = sourceLength;
        if (sourceLength <= 0)
        {
            _materializedSource = string.Empty;
        }
        else if (sourceChunkCount == 1 && sourceChunks.Count > 0 && sourceChunks[0].Length == sourceLength)
        {
            _materializedSource = sourceChunks[0];
        }
    }

    /// <summary>Top-level immutable Markdown syntax blocks.</summary>
    public IReadOnlyList<MarkdownBlock> Blocks { get; init; }

    /// <summary>UTF-16 character length of <see cref="Source"/> without forcing string materialization.</summary>
    public int SourceLength => _materializedSource?.Length ?? _lazySourceLength;

    /// <summary>Full Markdown source text corresponding to this snapshot (lazily materialized once if streamed).</summary>
    public string Source
    {
        get => _materializedSource ??= MaterializeChunkPrefix(_sourceChunks, _sourceChunkCount, _lazySourceLength);
        init => _materializedSource = value ?? string.Empty;
    }

    /// <summary>Deconstructs this document into its <paramref name="Blocks"/> and <paramref name="Source"/>.</summary>
    public void Deconstruct(out IReadOnlyList<MarkdownBlock> Blocks, out string Source)
    {
        Blocks = this.Blocks;
        Source = this.Source;
    }

    /// <summary>Monotonically increasing source snapshot version used by renderers and text projections.</summary>
    public long SourceVersion { get; init; }

    /// <summary>Case-insensitive table of reference link definitions discovered in the document.</summary>
    public IReadOnlyDictionary<string, MarkdownLinkDefinition> LinkDefinitions { get; init; } =
        ImmutableDictionary<string, MarkdownLinkDefinition>.Empty.WithComparers(StringComparer.OrdinalIgnoreCase);

    /// <summary>Case-insensitive table of footnote definitions discovered in the document.</summary>
    public IReadOnlyDictionary<string, MarkdownFootnoteDefinition> Footnotes { get; init; } =
        ImmutableDictionary<string, MarkdownFootnoteDefinition>.Empty.WithComparers(StringComparer.OrdinalIgnoreCase);

    /// <summary>Shared empty document instance.</summary>
    public static MarkdownDocument Empty { get; } = new([], string.Empty)
    {
        Span = MarkdownSourceSpan.Empty,
        SourceVersion = 0
    };

    /// <inheritdoc />
    public bool Equals(MarkdownDocument? other)
    {
        if (ReferenceEquals(this, other)) return true;
        if (other is null) return false;
        return Span == other.Span
            && SourceVersion == other.SourceVersion
            && SourceLength == other.SourceLength
            && Blocks.Count == other.Blocks.Count
            && string.Equals(Source, other.Source, StringComparison.Ordinal)
            && Blocks.SequenceEqual(other.Blocks);
    }

    /// <inheritdoc />
    public override int GetHashCode()
        => HashCode.Combine(Span, SourceVersion, SourceLength, Blocks.Count);

    internal static string MaterializeChunkPrefix(IReadOnlyList<string>? chunks, int chunkCount, int totalLength)
    {
        if (totalLength <= 0 || chunks is null || chunkCount <= 0)
        {
            return string.Empty;
        }
        if (chunkCount == 1 && chunks[0].Length == totalLength)
        {
            return chunks[0];
        }

        return string.Create(totalLength, (chunks, chunkCount), static (dst, state) =>
        {
            var pos = 0;
            var count = Math.Min(state.chunkCount, state.chunks.Count);
            for (var i = 0; i < count && pos < dst.Length; i++)
            {
                var part = state.chunks[i];
                if (string.IsNullOrEmpty(part)) continue;
                var copyLen = Math.Min(part.Length, dst.Length - pos);
                part.AsSpan(0, copyLen).CopyTo(dst.Slice(pos, copyLen));
                pos += copyLen;
            }
        });
    }
}

/// <summary>Custom block parser extension hook invoked by <see cref="MarkdownPipeline"/>.</summary>
/// <param name="lines">Normalized lines in the current block region.</param>
/// <param name="lineOffsets">UTF-16 start offset of each line in the original source.</param>
/// <param name="index">Current line index; advance past consumed lines when returning <see langword="true"/>.</param>
/// <param name="end">Exclusive end line index.</param>
/// <param name="block">Parsed custom <see cref="MarkdownBlock"/> when matched.</param>
/// <returns><see langword="true"/> when the custom parser consumed one or more lines.</returns>
public delegate bool MarkdownCustomBlockParser(
    IReadOnlyList<string> lines,
    IReadOnlyList<int> lineOffsets,
    ref int index,
    int end,
    out MarkdownBlock? block);

/// <summary>Custom inline parser extension hook invoked by <see cref="MarkdownPipeline"/>.</summary>
/// <param name="text">Source text being scanned.</param>
/// <param name="index">Current character index inside <paramref name="text"/>.</param>
/// <param name="end">Exclusive end index.</param>
/// <param name="baseOffset">UTF-16 document base offset corresponding to index 0 of <paramref name="text"/>.</param>
/// <param name="inline">Parsed custom <see cref="MarkdownInline"/> when matched.</param>
/// <param name="nextIndex">Exclusive character index to continue scanning after the match.</param>
/// <returns><see langword="true"/> when the custom parser matched at <paramref name="index"/>.</returns>
public delegate bool MarkdownCustomInlineParser(
    string text,
    int index,
    int end,
    int baseOffset,
    out MarkdownInline? inline,
    out int nextIndex);

/// <summary>Immutable parser feature configuration produced by <see cref="MarkdownPipelineBuilder"/>.</summary>
public sealed class MarkdownPipeline
{
    /// <summary>Default pipeline enabling CommonMark + GFM (tables, task lists, strikethrough, autolinks, alerts) + Mermaid + Mathematics + Footnotes.</summary>
    public static MarkdownPipeline Default { get; } = new MarkdownPipelineBuilder().Build();

    internal MarkdownPipeline(
        bool enableTables,
        bool enableTaskLists,
        bool enableStrikethrough,
        bool enableAutoLinks,
        bool enableMermaid,
        bool enableMathematics,
        bool enableAlerts,
        bool enableFootnotes,
        bool enableHtml,
        bool enableIndentedCodeBlocks,
        bool enableSetextHeadings,
        bool enableBracketMathematics,
        ImmutableArray<MarkdownCustomBlockParser> customBlockParsers,
        ImmutableArray<MarkdownCustomInlineParser> customInlineParsers)
    {
        EnableTables = enableTables;
        EnableTaskLists = enableTaskLists;
        EnableStrikethrough = enableStrikethrough;
        EnableAutoLinks = enableAutoLinks;
        EnableMermaid = enableMermaid;
        EnableMathematics = enableMathematics;
        EnableAlerts = enableAlerts;
        EnableFootnotes = enableFootnotes;
        EnableHtml = enableHtml;
        EnableIndentedCodeBlocks = enableIndentedCodeBlocks;
        EnableSetextHeadings = enableSetextHeadings;
        EnableBracketMathematics = enableMathematics && enableBracketMathematics;
        CustomBlockParsers = customBlockParsers;
        CustomInlineParsers = customInlineParsers;
    }

    /// <summary>Enables GFM pipe tables.</summary>
    public bool EnableTables { get; }

    /// <summary>Enables GFM task list checkboxes (<c>- [x]</c> / <c>- [ ]</c>).</summary>
    public bool EnableTaskLists { get; }

    /// <summary>Enables GFM strikethrough (<c>~~text~~</c>).</summary>
    public bool EnableStrikethrough { get; }

    /// <summary>Enables angle-bracket and GFM bare URL/email autolinks.</summary>
    public bool EnableAutoLinks { get; }

    /// <summary>Parses <c>```mermaid</c> blocks into <see cref="MarkdownMermaidBlock"/>.</summary>
    public bool EnableMermaid { get; }

    /// <summary>Enables LaTeX inline (<c>$...$</c>) and display (<c>$$...$$</c>) math syntax.</summary>
    public bool EnableMathematics { get; }

    /// <summary>Enables GitHub-style blockquote alerts (<c>&gt; [!NOTE]</c>, etc.).</summary>
    public bool EnableAlerts { get; }

    /// <summary>Enables Markdown footnote references (<c>[^1]</c>) and definitions (<c>[^1]: ...</c>).</summary>
    public bool EnableFootnotes { get; }

    /// <summary>Enables raw HTML block and inline recognition.</summary>
    public bool EnableHtml { get; }

    /// <summary>Enables 4-space indented code blocks.</summary>
    public bool EnableIndentedCodeBlocks { get; }

    /// <summary>Enables Setext underline headings (<c>===</c> / <c>---</c>).</summary>
    public bool EnableSetextHeadings { get; }

    /// <summary>Enables LaTeX <c>\(...\)</c> inline and <c>\[...\]</c> display math delimiters when <see cref="EnableMathematics"/> is active.</summary>
    public bool EnableBracketMathematics { get; }

    /// <summary>Registered custom block parsers executed before built-in block rules.</summary>
    public ImmutableArray<MarkdownCustomBlockParser> CustomBlockParsers { get; }

    /// <summary>Registered custom inline parsers executed before built-in inline rules.</summary>
    public ImmutableArray<MarkdownCustomInlineParser> CustomInlineParsers { get; }

    /// <summary>Parses <paramref name="markdown"/> synchronously into an immutable <see cref="MarkdownDocument"/>.</summary>
    public MarkdownDocument Parse(string? markdown, long sourceVersion = 1)
    {
        var parser = new MarkdownStreamingParser(this);
        if (!string.IsNullOrEmpty(markdown))
        {
            parser.AppendChunk(markdown);
        }
        parser.Complete();
        return parser.Document with { SourceVersion = sourceVersion };
    }
}

/// <summary>Fluent builder aligned with <c>MarkdownRenderer.ConfigurePipeline</c> for configuring Markdown syntax extensions.</summary>
public sealed class MarkdownPipelineBuilder
{
    private bool _enableTables = true;
    private bool _enableTaskLists = true;
    private bool _enableStrikethrough = true;
    private bool _enableAutoLinks = true;
    private bool _enableMermaid = true;
    private bool _enableMathematics = true;
    private bool _enableAlerts = true;
    private bool _enableFootnotes = true;
    private bool _enableHtml = true;
    private bool _enableIndentedCodeBlocks = true;
    private bool _enableSetextHeadings = true;
    private bool _enableBracketMathematics = true;
    private List<MarkdownCustomBlockParser>? _customBlockParsers;
    private List<MarkdownCustomInlineParser>? _customInlineParsers;

    /// <summary>Enables all built-in CommonMark + GFM + Math + Mermaid + Alert + Footnote extensions.</summary>
    public MarkdownPipelineBuilder UseAdvancedExtensions()
    {
        _enableTables = true;
        _enableTaskLists = true;
        _enableStrikethrough = true;
        _enableAutoLinks = true;
        _enableMermaid = true;
        _enableMathematics = true;
        _enableAlerts = true;
        _enableFootnotes = true;
        _enableHtml = true;
        _enableIndentedCodeBlocks = true;
        _enableSetextHeadings = true;
        _enableBracketMathematics = true;
        return this;
    }

    /// <summary>Configures strictly CommonMark core features without GFM/Math/Mermaid extensions.</summary>
    public MarkdownPipelineBuilder UseCommonMarkOnly()
    {
        _enableTables = false;
        _enableTaskLists = false;
        _enableStrikethrough = false;
        _enableAutoLinks = false;
        _enableMermaid = false;
        _enableMathematics = false;
        _enableAlerts = false;
        _enableFootnotes = false;
        _enableHtml = true;
        _enableIndentedCodeBlocks = true;
        _enableSetextHeadings = true;
        _enableBracketMathematics = false;
        return this;
    }

    /// <summary>Enables or disables GFM pipe tables.</summary>
    public MarkdownPipelineBuilder UsePipeTables(bool enabled = true) { _enableTables = enabled; return this; }

    /// <summary>Enables or disables GFM task lists.</summary>
    public MarkdownPipelineBuilder UseTaskLists(bool enabled = true) { _enableTaskLists = enabled; return this; }

    /// <summary>Enables or disables GFM strikethrough.</summary>
    public MarkdownPipelineBuilder UseEmphasisExtras(bool enabled = true) { _enableStrikethrough = enabled; return this; }

    /// <summary>Enables or disables automatic link detection.</summary>
    public MarkdownPipelineBuilder UseAutoLinks(bool enabled = true) { _enableAutoLinks = enabled; return this; }

    /// <summary>Enables or disables Mermaid fenced diagram recognition.</summary>
    public MarkdownPipelineBuilder UseMermaid(bool enabled = true) { _enableMermaid = enabled; return this; }

    /// <summary>Enables or disables LaTeX inline and block mathematics (<c>$...$</c>, <c>$$...$$</c>, <c>\(...\)</c>, <c>\[...\]</c>).</summary>
    public MarkdownPipelineBuilder UseMathematics(bool enabled = true) { _enableMathematics = enabled; return this; }

    /// <summary>Enables or disables LaTeX <c>\(...\)</c> and <c>\[...\]</c> math delimiters alongside <c>$...$</c>.</summary>
    public MarkdownPipelineBuilder UseBracketMathematics(bool enabled = true) { _enableBracketMathematics = enabled; return this; }

    /// <summary>Enables or disables GitHub-style blockquote alerts (<c>&gt; [!NOTE]</c>, etc.).</summary>
    public MarkdownPipelineBuilder UseAlerts(bool enabled = true) { _enableAlerts = enabled; return this; }

    /// <summary>Enables or disables footnotes (<c>[^id]</c> and <c>[^id]: ...</c>).</summary>
    public MarkdownPipelineBuilder UseFootnotes(bool enabled = true) { _enableFootnotes = enabled; return this; }

    /// <summary>Enables or disables raw HTML recognition.</summary>
    public MarkdownPipelineBuilder UseHtml(bool enabled = true) { _enableHtml = enabled; return this; }

    /// <summary>Enables or disables 4-space indented code blocks.</summary>
    public MarkdownPipelineBuilder UseIndentedCodeBlocks(bool enabled = true) { _enableIndentedCodeBlocks = enabled; return this; }

    /// <summary>Enables or disables Setext underline headings.</summary>
    public MarkdownPipelineBuilder UseSetextHeadings(bool enabled = true) { _enableSetextHeadings = enabled; return this; }

    /// <summary>Registers a custom block-level syntax parser.</summary>
    public MarkdownPipelineBuilder AddBlockParser(MarkdownCustomBlockParser parser)
    {
        ArgumentNullException.ThrowIfNull(parser);
        _customBlockParsers ??= [with(2)];
        _customBlockParsers.Add(parser);
        return this;
    }

    /// <summary>Registers a custom inline syntax parser.</summary>
    public MarkdownPipelineBuilder AddInlineParser(MarkdownCustomInlineParser parser)
    {
        ArgumentNullException.ThrowIfNull(parser);
        _customInlineParsers ??= [with(2)];
        _customInlineParsers.Add(parser);
        return this;
    }

    /// <summary>Builds an immutable <see cref="MarkdownPipeline"/> instance.</summary>
    public MarkdownPipeline Build() => new(
        _enableTables,
        _enableTaskLists,
        _enableStrikethrough,
        _enableAutoLinks,
        _enableMermaid,
        _enableMathematics,
        _enableAlerts,
        _enableFootnotes,
        _enableHtml,
        _enableIndentedCodeBlocks,
        _enableSetextHeadings,
        _enableBracketMathematics,
        _customBlockParsers is { Count: > 0 } bp ? bp.ToImmutableArray() : [],
        _customInlineParsers is { Count: > 0 } ip ? ip.ToImmutableArray() : []);
}
