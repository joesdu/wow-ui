using System.Collections.Immutable;
using System.Globalization;
using System.Text;
using WowUI.Controls;

namespace WowUI.LiveMarkdown;

/// <summary>
/// Incrementally parses streaming Markdown chunks into immutable <see cref="MarkdownDocument"/> snapshots
/// with exact UTF-16 <see cref="MarkdownSourceSpan"/> tracking and prefix-block reuse.
/// </summary>
public sealed class MarkdownStreamingParser
{
    private readonly record struct SourceLine(string Text, int StartOffset, int RawLength);
    private readonly record struct CachedTopLevelBlock(MarkdownBlock Block, int StartLine, int EndLineExclusive);

    private readonly StringBuilder _source = new();
    private readonly StringBuilder _partial = new();
    private readonly List<SourceLine> _lines = new();
    private readonly List<CachedTopLevelBlock> _cachedBlocks = new();
    private readonly Dictionary<string, MarkdownLinkDefinition> _linkDefs = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, MarkdownFootnoteDefinition> _footnotes = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, int> _footnoteIndices = new(StringComparer.OrdinalIgnoreCase);

    private MarkdownPipeline _pipeline;
    private MarkdownDocument _document = MarkdownDocument.Empty;
    private int _partialStartOffset;
    private long _sourceVersion;
    private bool _hasDynamicDefinitions;

    /// <summary>Initializes a new streaming parser using <paramref name="pipeline"/> (or <see cref="MarkdownPipeline.Default"/>).</summary>
    public MarkdownStreamingParser(MarkdownPipeline? pipeline = null)
    {
        _pipeline = pipeline ?? MarkdownPipeline.Default;
    }

    /// <summary>Active parsing pipeline configuration.</summary>
    public MarkdownPipeline Pipeline
    {
        get => _pipeline;
        set
        {
            ArgumentNullException.ThrowIfNull(value);
            if (ReferenceEquals(_pipeline, value))
            {
                return;
            }
            _pipeline = value;
            _cachedBlocks.Clear();
            Publish(new MarkdownSourceSpan(0, _source.Length), allowPrefixReuse: false);
        }
    }

    /// <summary>Latest immutable parsed document snapshot.</summary>
    public MarkdownDocument Document => _document;

    /// <summary>Monotonically increasing source version corresponding to <see cref="Document"/>.</summary>
    public long SourceVersion => _sourceVersion;

    /// <summary>UTF-16 range modified by the most recent streaming or reset operation.</summary>
    public MarkdownSourceSpan LastChangeSpan { get; private set; } = MarkdownSourceSpan.Empty;

    /// <summary>Number of unchanged top-level prefix blocks reused during the most recent parse pass.</summary>
    public int ReusedPrefixBlockCount { get; private set; }

    /// <summary>Raised whenever a new immutable <see cref="MarkdownDocument"/> snapshot is published.</summary>
    public event Action<MarkdownDocument>? DocumentChanged;

    /// <summary>Appends a streaming text chunk and incrementally publishes an updated document snapshot.</summary>
    public void AppendChunk(string? chunk)
    {
        if (string.IsNullOrEmpty(chunk))
        {
            return;
        }

        var changeStart = _source.Length;
        _source.Append(chunk);
        AppendLinesIncremental(chunk, changeStart);
        Publish(new MarkdownSourceSpan(changeStart, chunk.Length), allowPrefixReuse: true);
    }

    /// <summary>Flushes any trailing partial line and publishes the finalized document snapshot.</summary>
    public void Complete()
    {
        if (_partial.Length != 0)
        {
            var raw = _partial.ToString();
            var trimmed = raw.EndsWith('\r') ? raw[..^1] : raw;
            _lines.Add(new SourceLine(trimmed, _partialStartOffset, raw.Length));
            _partial.Clear();
            _partialStartOffset = _source.Length;
        }

        Publish(new MarkdownSourceSpan(_source.Length, 0), allowPrefixReuse: true);
    }

    /// <summary>Resets the parser state and optionally parses <paramref name="source"/> from scratch.</summary>
    public void Reset(string? source = null)
    {
        _source.Clear();
        _partial.Clear();
        _lines.Clear();
        _cachedBlocks.Clear();
        _linkDefs.Clear();
        _footnotes.Clear();
        _footnoteIndices.Clear();
        _partialStartOffset = 0;
        _hasDynamicDefinitions = false;
        ReusedPrefixBlockCount = 0;

        if (!string.IsNullOrEmpty(source))
        {
            _source.Append(source);
            AppendLinesIncremental(source, 0);
            Publish(new MarkdownSourceSpan(0, source.Length), allowPrefixReuse: false);
        }
        else
        {
            Publish(MarkdownSourceSpan.Empty, allowPrefixReuse: false);
        }
    }

    /// <summary>
    /// Applies a change notification emitted by an <see cref="ObservableStringBuilder"/>,
    /// taking the O(1) prefix-reuse fast path for append-only token streaming.
    /// </summary>
    public void ApplyChange(in ObservableStringBuilderChangedEventArgs change)
    {
        if (change.ChangeKind == ObservableStringChangeKind.Append
            && change.StartIndex == _source.Length
            && change.NewString.Length == change.StartIndex + change.Length)
        {
            AppendChunk(change.NewString.Substring(change.StartIndex, change.Length));
            return;
        }

        Reset(change.NewString);
    }

    /// <summary>Asynchronously reads UTF-8 text from <paramref name="stream"/> in 8 KiB chunks.</summary>
    public async ValueTask LoadAsync(Stream stream, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(stream);
        using var reader = new StreamReader(stream, Encoding.UTF8, detectEncodingFromByteOrderMarks: true, bufferSize: 8192, leaveOpen: true);
        var chars = new char[8192];
        while (true)
        {
            var count = await reader.ReadAsync(chars.AsMemory(), cancellationToken).ConfigureAwait(false);
            if (count == 0)
            {
                break;
            }
            AppendChunk(new string(chars, 0, count));
        }
        Complete();
    }

    /// <summary>Asynchronously ingests streaming string chunks from <paramref name="chunks"/>.</summary>
    public async ValueTask LoadAsync(IAsyncEnumerable<string> chunks, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(chunks);
        await foreach (var chunk in chunks.WithCancellation(cancellationToken).ConfigureAwait(false))
        {
            AppendChunk(chunk);
        }
        Complete();
    }

    private void AppendLinesIncremental(string chunk, int chunkStartOffset)
    {
        if (_partial.Length == 0)
        {
            _partialStartOffset = chunkStartOffset;
        }

        var lineStart = _partialStartOffset;
        _partial.Append(chunk);
        var combined = _partial.ToString();
        var pos = 0;

        for (var i = 0; i < combined.Length; i++)
        {
            if (combined[i] != '\n')
            {
                continue;
            }

            var rawLen = i - pos + 1;
            var contentLen = rawLen - 1;
            if (contentLen > 0 && combined[pos + contentLen - 1] == '\r')
            {
                contentLen--;
            }

            var text = combined.Substring(pos, contentLen);
            _lines.Add(new SourceLine(text, lineStart, rawLen));
            lineStart += rawLen;
            pos = i + 1;
        }

        _partial.Clear();
        _partialStartOffset = lineStart;
        if (pos < combined.Length)
        {
            _partial.Append(combined.AsSpan(pos));
        }
    }

    private void Publish(MarkdownSourceSpan changeSpan, bool allowPrefixReuse)
    {
        var allLines = new List<SourceLine>(_lines.Count + (_partial.Length > 0 ? 1 : 0));
        allLines.AddRange(_lines);
        if (_partial.Length > 0)
        {
            var raw = _partial.ToString();
            var trimmed = raw.EndsWith('\r') ? raw[..^1] : raw;
            allLines.Add(new SourceLine(trimmed, _partialStartOffset, raw.Length));
        }

        var lineTexts = new string[allLines.Count];
        var lineOffsets = new int[allLines.Count];
        for (var i = 0; i < allLines.Count; i++)
        {
            lineTexts[i] = allLines[i].Text;
            lineOffsets[i] = allLines[i].StartOffset;
        }

        // Scan for link reference definitions & footnote definitions across the document.
        var previousDefCount = _linkDefs.Count + _footnotes.Count;
        var currentLinkDefs = new Dictionary<string, MarkdownLinkDefinition>(StringComparer.OrdinalIgnoreCase);
        var currentFootnotes = new Dictionary<string, MarkdownFootnoteDefinition>(StringComparer.OrdinalIgnoreCase);
        var currentFootnoteIndices = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        CollectReferenceDefinitions(allLines, _pipeline, currentLinkDefs);

        var definitionsChanged = currentLinkDefs.Count != _linkDefs.Count || _hasDynamicDefinitions;
        if (!definitionsChanged && currentLinkDefs.Count > 0)
        {
            foreach (var kv in currentLinkDefs)
            {
                if (!_linkDefs.TryGetValue(kv.Key, out var prev) || prev != kv.Value)
                {
                    definitionsChanged = true;
                    break;
                }
            }
        }

        var startLine = 0;
        var reusedBlocks = 0;
        var newCached = new List<CachedTopLevelBlock>(_cachedBlocks.Count + 4);
        var blocks = ImmutableArray.CreateBuilder<MarkdownBlock>(_cachedBlocks.Count + 4);

        if (allowPrefixReuse && !definitionsChanged && _cachedBlocks.Count > 0 && allLines.Count > 0)
        {
            // Keep finalized prefix blocks whose end line is strictly separated from the trailing active region.
            // A top-level block is immutable once at least one subsequent block or blank line follows it,
            // AND it is not an unclosed code/mermaid/math block.
            for (var c = 0; c < _cachedBlocks.Count; c++)
            {
                var entry = _cachedBlocks[c];
                if (entry.EndLineExclusive >= allLines.Count)
                {
                    break;
                }

                // Never reuse the very last block if there is no separating blank line or subsequent block after it,
                // because incoming lines could turn a paragraph into a Setext heading, table, or continued block.
                var hasFollowingSeparator = entry.EndLineExclusive < allLines.Count
                    && (string.IsNullOrWhiteSpace(allLines[entry.EndLineExclusive].Text)
                        || (c + 1 < _cachedBlocks.Count && _cachedBlocks[c + 1].EndLineExclusive < allLines.Count));

                if (!hasFollowingSeparator || IsUnclosedBlock(entry.Block))
                {
                    break;
                }

                if (entry.Block is MarkdownFootnoteDefinition fn)
                {
                    currentFootnotes[fn.Label] = fn;
                    currentFootnoteIndices[fn.Label] = fn.Index;
                }

                newCached.Add(entry);
                blocks.Add(entry.Block);
                startLine = entry.EndLineExclusive;
                reusedBlocks++;
            }
        }

        // If any new footnote definition appears in the newly parsed suffix, ensure full consistency.
        var ctx = new BlockParseContext(
            _pipeline,
            currentLinkDefs,
            currentFootnotes,
            currentFootnoteIndices,
            allLines,
            lineTexts,
            lineOffsets);

        var suffixEntries = ParseBlocksWithLines(ctx, startLine, allLines.Count, isTopLevel: true);
        if (reusedBlocks > 0 && currentFootnotes.Count != _footnotes.Count)
        {
            // A new footnote definition arrived; reparse cleanly from line 0 so earlier footnote refs get exact indices.
            reusedBlocks = 0;
            newCached.Clear();
            blocks.Clear();
            currentFootnotes.Clear();
            currentFootnoteIndices.Clear();
            ctx = new BlockParseContext(
                _pipeline,
                currentLinkDefs,
                currentFootnotes,
                currentFootnoteIndices,
                allLines,
                lineTexts,
                lineOffsets);
            suffixEntries = ParseBlocksWithLines(ctx, 0, allLines.Count, isTopLevel: true);
        }

        for (var i = 0; i < suffixEntries.Count; i++)
        {
            newCached.Add(suffixEntries[i]);
            blocks.Add(suffixEntries[i].Block);
        }

        _cachedBlocks.Clear();
        _cachedBlocks.AddRange(newCached);
        _linkDefs.Clear();
        foreach (var kv in currentLinkDefs) _linkDefs[kv.Key] = kv.Value;
        _footnotes.Clear();
        foreach (var kv in currentFootnotes) _footnotes[kv.Key] = kv.Value;
        _footnoteIndices.Clear();
        foreach (var kv in currentFootnoteIndices) _footnoteIndices[kv.Key] = kv.Value;
        _hasDynamicDefinitions = currentLinkDefs.Count != previousDefCount && currentLinkDefs.Count > 0;

        ReusedPrefixBlockCount = reusedBlocks;
        LastChangeSpan = changeSpan;
        _sourceVersion++;

        var fullSource = _source.ToString();
        _document = new MarkdownDocument(blocks.ToImmutable(), fullSource)
        {
            Span = new MarkdownSourceSpan(0, fullSource.Length),
            SourceVersion = _sourceVersion,
            LinkDefinitions = currentLinkDefs.Count == 0
                ? MarkdownDocument.Empty.LinkDefinitions
                : currentLinkDefs.ToImmutableDictionary(StringComparer.OrdinalIgnoreCase),
            Footnotes = currentFootnotes.Count == 0
                ? MarkdownDocument.Empty.Footnotes
                : currentFootnotes.ToImmutableDictionary(StringComparer.OrdinalIgnoreCase)
        };

        DocumentChanged?.Invoke(_document);
    }

    private static bool IsUnclosedBlock(MarkdownBlock block) => block switch
    {
        MarkdownCodeBlock cb => !cb.IsClosed,
        MarkdownMermaidBlock mb => !mb.IsClosed,
        MarkdownMathBlock math => !math.IsClosed,
        _ => false
    };

    private static void CollectReferenceDefinitions(
        List<SourceLine> lines,
        MarkdownPipeline pipeline,
        Dictionary<string, MarkdownLinkDefinition> linkDefs)
    {
        var i = 0;
        while (i < lines.Count)
        {
            var text = lines[i].Text;
            if (TryFence(text, out var fenceChar, out var fenceLen, out _, out _))
            {
                i++;
                while (i < lines.Count && !IsClosingFence(lines[i].Text, fenceChar, fenceLen))
                {
                    i++;
                }
                if (i < lines.Count) i++;
                continue;
            }

            if (TryParseLinkDefinition(text, lines[i].StartOffset, out var def))
            {
                linkDefs.TryAdd(def.Label, def);
            }
            i++;
        }
        _ = pipeline;
    }

    private sealed class BlockParseContext(
        MarkdownPipeline pipeline,
        Dictionary<string, MarkdownLinkDefinition> linkDefs,
        Dictionary<string, MarkdownFootnoteDefinition> footnotes,
        Dictionary<string, int> footnoteIndices,
        IReadOnlyList<SourceLine> lines,
        string[] lineTexts,
        int[] lineOffsets)
    {
        public MarkdownPipeline Pipeline { get; } = pipeline;
        public Dictionary<string, MarkdownLinkDefinition> LinkDefinitions { get; } = linkDefs;
        public Dictionary<string, MarkdownFootnoteDefinition> Footnotes { get; } = footnotes;
        public Dictionary<string, int> FootnoteIndices { get; } = footnoteIndices;
        public IReadOnlyList<SourceLine> Lines { get; } = lines;
        public string[] LineTexts { get; } = lineTexts;
        public int[] LineOffsets { get; } = lineOffsets;

        public int GetOrAssignFootnoteIndex(string label)
        {
            if (!FootnoteIndices.TryGetValue(label, out var index))
            {
                index = FootnoteIndices.Count + 1;
                FootnoteIndices[label] = index;
            }
            return index;
        }
    }

    private static List<CachedTopLevelBlock> ParseBlocksWithLines(
        BlockParseContext ctx,
        int start,
        int end,
        bool isTopLevel)
    {
        var result = new List<CachedTopLevelBlock>();
        var lines = ctx.Lines;
        var pipeline = ctx.Pipeline;
        var i = start;

        while (i < end)
        {
            var line = lines[i];
            if (string.IsNullOrWhiteSpace(line.Text))
            {
                i++;
                continue;
            }

            // 0. Custom pipeline block parsers
            if (pipeline.CustomBlockParsers.Length > 0)
            {
                var matchedCustom = false;
                for (var p = 0; p < pipeline.CustomBlockParsers.Length; p++)
                {
                    var probe = i;
                    if (pipeline.CustomBlockParsers[p](ctx.LineTexts, ctx.LineOffsets, ref probe, end, out var customBlock)
                        && customBlock is not null
                        && probe > i)
                    {
                        var span = ComputeLineRangeSpan(lines, i, probe);
                        var blockWithSpan = customBlock.Span.IsEmpty ? customBlock with { Span = span } : customBlock;
                        result.Add(new CachedTopLevelBlock(blockWithSpan, i, probe));
                        i = probe;
                        matchedCustom = true;
                        break;
                    }
                }
                if (matchedCustom)
                {
                    continue;
                }
            }

            // 1. Link reference definition (top-level or nested, produces metadata only)
            if (TryParseLinkDefinition(line.Text, line.StartOffset, out var linkDef))
            {
                ctx.LinkDefinitions.TryAdd(linkDef.Label, linkDef);
                i++;
                continue;
            }

            // 2. Footnote definition ([^label]: content)
            if (pipeline.EnableFootnotes && TryFootnoteDefinition(line.Text, out var fnLabel, out var fnFirstLine))
            {
                var blockStart = i;
                var bodyLines = new List<SourceLine>(4);
                var firstContentOffset = line.StartOffset + Math.Max(0, line.Text.IndexOf(':') + 1);
                if (!string.IsNullOrWhiteSpace(fnFirstLine))
                {
                    bodyLines.Add(new SourceLine(fnFirstLine, firstContentOffset, fnFirstLine.Length));
                }
                i++;

                while (i < end)
                {
                    var cur = lines[i];
                    if (string.IsNullOrWhiteSpace(cur.Text))
                    {
                        if (i + 1 < end && (cur.Text.Length == 0) && HasIndent(lines[i + 1].Text, 2))
                        {
                            bodyLines.Add(new SourceLine(string.Empty, cur.StartOffset, cur.RawLength));
                            i++;
                            continue;
                        }
                        break;
                    }
                    if (!HasIndent(cur.Text, 2))
                    {
                        break;
                    }
                    var stripped = StripIndent(cur.Text, 4, out var strippedCount);
                    bodyLines.Add(new SourceLine(stripped, cur.StartOffset + strippedCount, Math.Max(0, cur.RawLength - strippedCount)));
                    i++;
                }

                var fnIndex = ctx.GetOrAssignFootnoteIndex(fnLabel);
                var innerBlocks = ParseSubBlocks(ctx, bodyLines);
                var fnBlock = new MarkdownFootnoteDefinition(fnLabel, fnIndex, innerBlocks)
                {
                    Span = ComputeLineRangeSpan(lines, blockStart, i)
                };
                ctx.Footnotes[fnLabel] = fnBlock;
                result.Add(new CachedTopLevelBlock(fnBlock, blockStart, i));
                continue;
            }

            // 3. Fenced code / Mermaid / Math blocks
            if (TryFence(line.Text, out var fenceChar, out var fenceLen, out var language, out var infoString))
            {
                var blockStart = i;
                i++;
                var body = new StringBuilder();
                var closed = false;
                while (i < end)
                {
                    if (IsClosingFence(lines[i].Text, fenceChar, fenceLen))
                    {
                        closed = true;
                        i++;
                        break;
                    }
                    if (body.Length > 0)
                    {
                        body.Append('\n');
                    }
                    body.Append(lines[i].Text);
                    i++;
                }

                var code = body.ToString();
                var span = ComputeLineRangeSpan(lines, blockStart, i);
                MarkdownBlock block;
                if (pipeline.EnableMermaid && language.Equals("mermaid", StringComparison.OrdinalIgnoreCase))
                {
                    block = new MarkdownMermaidBlock(code) { IsClosed = closed, Span = span };
                }
                else if (pipeline.EnableMathematics && (language.Equals("math", StringComparison.OrdinalIgnoreCase)
                    || language.Equals("latex", StringComparison.OrdinalIgnoreCase)
                    || language.Equals("tex", StringComparison.OrdinalIgnoreCase)))
                {
                    block = new MarkdownMathBlock(code) { IsClosed = closed, Span = span };
                }
                else
                {
                    block = new MarkdownCodeBlock(language, code)
                    {
                        InfoString = infoString,
                        IsFenced = true,
                        IsClosed = closed,
                        Span = span
                    };
                }

                result.Add(new CachedTopLevelBlock(block, blockStart, i));
                continue;
            }

            // 4. Display Math block ($$...$$)
            if (pipeline.EnableMathematics && TryDisplayMathOpen(line.Text, out var singleLineLatex, out var mathInlineClosed))
            {
                var blockStart = i;
                if (mathInlineClosed)
                {
                    i++;
                    var mathBlock = new MarkdownMathBlock(singleLineLatex)
                    {
                        IsClosed = true,
                        Span = ComputeLineRangeSpan(lines, blockStart, i)
                    };
                    result.Add(new CachedTopLevelBlock(mathBlock, blockStart, i));
                    continue;
                }

                var mathBody = new StringBuilder();
                if (!string.IsNullOrWhiteSpace(singleLineLatex))
                {
                    mathBody.Append(singleLineLatex);
                }
                i++;
                var closed = false;
                while (i < end)
                {
                    var trimmed = lines[i].Text.Trim();
                    if (trimmed.Equals("$$", StringComparison.Ordinal))
                    {
                        closed = true;
                        i++;
                        break;
                    }
                    if (trimmed.EndsWith("$$", StringComparison.Ordinal) && trimmed.Length > 2)
                    {
                        if (mathBody.Length > 0) mathBody.Append('\n');
                        mathBody.Append(trimmed[..^2].TrimEnd());
                        closed = true;
                        i++;
                        break;
                    }
                    if (mathBody.Length > 0) mathBody.Append('\n');
                    mathBody.Append(lines[i].Text);
                    i++;
                }

                result.Add(new CachedTopLevelBlock(
                    new MarkdownMathBlock(mathBody.ToString().Trim())
                    {
                        IsClosed = closed,
                        Span = ComputeLineRangeSpan(lines, blockStart, i)
                    },
                    blockStart,
                    i));
                continue;
            }

            // 5. ATX Heading (#..######)
            if (TryHeading(line.Text, out var level, out var headingText, out var headingTextOffset))
            {
                var blockStart = i;
                i++;
                var inlines = MarkdownInlineParser.Parse(headingText, line.StartOffset + headingTextOffset, ctx);
                result.Add(new CachedTopLevelBlock(
                    new MarkdownHeading(level, inlines)
                    {
                        Span = ComputeLineRangeSpan(lines, blockStart, i)
                    },
                    blockStart,
                    i));
                continue;
            }

            // 6. Thematic break (--- / *** / ___)
            if (IsRule(line.Text))
            {
                var blockStart = i;
                i++;
                result.Add(new CachedTopLevelBlock(
                    new MarkdownThematicBreak { Span = ComputeLineRangeSpan(lines, blockStart, i) },
                    blockStart,
                    i));
                continue;
            }

            // 7. Blockquote & GitHub Alert (> ...) — bug-free handling of blank lines!
            if (TryStripBlockQuotePrefix(line.Text, out _, out _))
            {
                var blockStart = i;
                var quoteLines = new List<SourceLine>(4);
                while (i < end)
                {
                    var cur = lines[i];
                    if (TryStripBlockQuotePrefix(cur.Text, out var innerText, out var removedChars))
                    {
                        quoteLines.Add(new SourceLine(innerText, cur.StartOffset + removedChars, Math.Max(0, cur.RawLength - removedChars)));
                        i++;
                        continue;
                    }
                    break;
                }

                var span = ComputeLineRangeSpan(lines, blockStart, i);
                if (pipeline.EnableAlerts
                    && quoteLines.Count > 0
                    && TryParseAlertHeader(quoteLines[0].Text, out var alertKind, out var alertTitle))
                {
                    var alertBodyLines = quoteLines.Count > 1
                        ? quoteLines.GetRange(1, quoteLines.Count - 1)
                        : new List<SourceLine>(0);
                    var innerBlocks = ParseSubBlocks(ctx, alertBodyLines);
                    result.Add(new CachedTopLevelBlock(
                        new MarkdownAlertBlock(alertKind, alertTitle, innerBlocks) { Span = span },
                        blockStart,
                        i));
                }
                else
                {
                    var innerBlocks = ParseSubBlocks(ctx, quoteLines);
                    result.Add(new CachedTopLevelBlock(
                        new MarkdownBlockQuote(innerBlocks) { Span = span },
                        blockStart,
                        i));
                }
                continue;
            }

            // 8. Ordered / Unordered List (with nested sublists, StartIndex, loose/tight, task items)
            if (TryListMarker(line.Text, out var ordered, out var firstOrderNumber, out var listIndent, out var markerWidth, out _))
            {
                var blockStart = i;
                var items = new List<MarkdownListItem>(4);
                var isLoose = false;

                while (i < end)
                {
                    var cur = lines[i];
                    if (!TryListMarker(cur.Text, out var itemOrdered, out _, out var curIndent, out var curMarkerWidth, out var itemText))
                    {
                        break;
                    }

                    if (itemOrdered != ordered || Math.Abs(curIndent - listIndent) > 1)
                    {
                        break;
                    }

                    var itemStart = i;
                    var contentIndent = curIndent + curMarkerWidth;
                    var task = false;
                    var checkedValue = false;
                    var extraStrip = 0;

                    if (pipeline.EnableTaskLists
                        && (itemText.StartsWith("[x] ", StringComparison.OrdinalIgnoreCase)
                            || itemText.StartsWith("[ ] ", StringComparison.Ordinal)
                            || itemText.Equals("[x]", StringComparison.OrdinalIgnoreCase)
                            || itemText.Equals("[ ]", StringComparison.Ordinal)))
                    {
                        task = true;
                        checkedValue = itemText[1] is 'x' or 'X';
                        extraStrip = itemText.Length >= 4 ? 4 : 3;
                        itemText = itemText.Length >= 4 ? itemText[4..] : string.Empty;
                    }

                    var itemLines = new List<SourceLine>(4)
                    {
                        new(itemText, cur.StartOffset + contentIndent + extraStrip, Math.Max(0, cur.RawLength - contentIndent - extraStrip))
                    };
                    i++;

                    var blankLinesAfterItem = 0;
                    while (i < end)
                    {
                        var nextLine = lines[i];
                        if (string.IsNullOrWhiteSpace(nextLine.Text))
                        {
                            // Peek ahead: if next non-blank line is indented for this item, keep blank line inside item;
                            // if it starts a sibling list item, mark list as loose and stop this item.
                            var look = i + 1;
                            while (look < end && string.IsNullOrWhiteSpace(lines[look].Text))
                            {
                                look++;
                            }

                            if (look < end && HasIndent(lines[look].Text, Math.Max(2, curIndent + 2)))
                            {
                                itemLines.Add(new SourceLine(string.Empty, nextLine.StartOffset, nextLine.RawLength));
                                isLoose = true;
                                i++;
                                continue;
                            }

                            if (look < end
                                && TryListMarker(lines[look].Text, out var nextOrd, out _, out var nextInd, out _, out _)
                                && nextOrd == ordered
                                && Math.Abs(nextInd - listIndent) <= 1)
                            {
                                blankLinesAfterItem = look - i;
                                isLoose = true;
                                i = look;
                            }
                            break;
                        }

                        var leadingSpaces = CountLeadingSpaces(nextLine.Text);
                        if (leadingSpaces >= Math.Max(2, curIndent + 2))
                        {
                            var stripCols = Math.Min(leadingSpaces, Math.Max(2, contentIndent));
                            var strippedText = StripIndent(nextLine.Text, stripCols, out var strippedChars);
                            itemLines.Add(new SourceLine(strippedText, nextLine.StartOffset + strippedChars, Math.Max(0, nextLine.RawLength - strippedChars)));
                            i++;
                            continue;
                        }

                        break;
                    }

                    var itemEnd = i - blankLinesAfterItem;
                    var itemBlocks = ParseSubBlocks(ctx, itemLines);
                    items.Add(new MarkdownListItem(task, checkedValue, itemBlocks)
                    {
                        Span = ComputeLineRangeSpan(lines, itemStart, Math.Max(itemStart + 1, itemEnd))
                    });
                }

                result.Add(new CachedTopLevelBlock(
                    new MarkdownList(ordered, items.ToImmutableArray())
                    {
                        StartIndex = ordered ? firstOrderNumber : 1,
                        IsLoose = isLoose,
                        Span = ComputeLineRangeSpan(lines, blockStart, i)
                    },
                    blockStart,
                    i));
                continue;
            }

            // 9. GFM Pipe Table (exact Left / Center / Right / None alignment + escaped pipe support)
            if (pipeline.EnableTables
                && i + 1 < end
                && line.Text.Contains('|')
                && TryParseTableSeparator(lines[i + 1].Text, out var alignments))
            {
                var blockStart = i;
                var rawHeaderCells = SplitTableCells(line.Text);
                var colCount = Math.Max(rawHeaderCells.Count, alignments.Length);
                var normalizedAlignments = new MarkdownTableAlignment[colCount];
                var legacyAlignment = new bool[colCount];
                for (var c = 0; c < colCount; c++)
                {
                    var align = c < alignments.Length ? alignments[c] : MarkdownTableAlignment.None;
                    normalizedAlignments[c] = align;
                    legacyAlignment[c] = align is MarkdownTableAlignment.Left or MarkdownTableAlignment.Center;
                }

                var headers = ImmutableArray.CreateBuilder<IReadOnlyList<MarkdownInline>>(colCount);
                for (var c = 0; c < colCount; c++)
                {
                    var cell = c < rawHeaderCells.Count ? rawHeaderCells[c] : default;
                    headers.Add(MarkdownInlineParser.Parse(cell.Text ?? string.Empty, line.StartOffset + cell.RelativeOffset, ctx));
                }

                i += 2;
                var rows = ImmutableArray.CreateBuilder<IReadOnlyList<IReadOnlyList<MarkdownInline>>>();
                while (i < end && !string.IsNullOrWhiteSpace(lines[i].Text) && lines[i].Text.Contains('|'))
                {
                    if (StartsInterruptingBlock(lines[i].Text, pipeline))
                    {
                        break;
                    }

                    var rowLine = lines[i];
                    var rawCells = SplitTableCells(rowLine.Text);
                    var row = ImmutableArray.CreateBuilder<IReadOnlyList<MarkdownInline>>(colCount);
                    for (var c = 0; c < colCount; c++)
                    {
                        var cell = c < rawCells.Count ? rawCells[c] : default;
                        row.Add(MarkdownInlineParser.Parse(cell.Text ?? string.Empty, rowLine.StartOffset + cell.RelativeOffset, ctx));
                    }
                    rows.Add(row.MoveToImmutable());
                    i++;
                }

                result.Add(new CachedTopLevelBlock(
                    new MarkdownTable(headers.ToImmutable(), rows.ToImmutable(), legacyAlignment)
                    {
                        ColumnAlignments = normalizedAlignments.ToImmutableArray(),
                        Span = ComputeLineRangeSpan(lines, blockStart, i)
                    },
                    blockStart,
                    i));
                continue;
            }

            // 10. Indented code block (4+ spaces or leading tab)
            if (pipeline.EnableIndentedCodeBlocks && HasIndent(line.Text, 4))
            {
                var blockStart = i;
                var codeSb = new StringBuilder();
                var lastNonBlank = i;
                while (i < end)
                {
                    if (string.IsNullOrWhiteSpace(lines[i].Text))
                    {
                        codeSb.Append('\n');
                        i++;
                        continue;
                    }
                    if (!HasIndent(lines[i].Text, 4))
                    {
                        break;
                    }
                    if (codeSb.Length > 0 && codeSb[^1] != '\n')
                    {
                        codeSb.Append('\n');
                    }
                    codeSb.Append(StripIndent(lines[i].Text, 4, out _));
                    lastNonBlank = i;
                    i++;
                }

                var codeText = codeSb.ToString().TrimEnd('\n');
                var effectiveEnd = lastNonBlank + 1;
                result.Add(new CachedTopLevelBlock(
                    new MarkdownCodeBlock(string.Empty, codeText)
                    {
                        InfoString = string.Empty,
                        IsFenced = false,
                        IsClosed = true,
                        Span = ComputeLineRangeSpan(lines, blockStart, effectiveEnd)
                    },
                    blockStart,
                    i));
                continue;
            }

            // 11. Raw HTML Block
            if (pipeline.EnableHtml && IsHtmlBlockStart(line.Text))
            {
                var blockStart = i;
                var htmlSb = new StringBuilder(line.Text);
                i++;
                while (i < end && !string.IsNullOrWhiteSpace(lines[i].Text))
                {
                    htmlSb.Append('\n').Append(lines[i].Text);
                    i++;
                }
                result.Add(new CachedTopLevelBlock(
                    new MarkdownHtmlBlock(htmlSb.ToString())
                    {
                        Span = ComputeLineRangeSpan(lines, blockStart, i)
                    },
                    blockStart,
                    i));
                continue;
            }

            // 12. Paragraph (with Setext heading detection + soft/hard line break preservation)
            {
                var blockStart = i;
                var paraSb = new StringBuilder();
                var setextLevel = 0;

                while (i < end)
                {
                    var cur = lines[i];
                    if (string.IsNullOrWhiteSpace(cur.Text))
                    {
                        break;
                    }

                    if (i > blockStart)
                    {
                        if (pipeline.EnableSetextHeadings && TrySetextUnderline(cur.Text, out var sLevel))
                        {
                            setextLevel = sLevel;
                            i++;
                            break;
                        }

                        if (StartsInterruptingBlock(cur.Text, pipeline))
                        {
                            break;
                        }

                        if (pipeline.EnableTables && i + 1 < end && cur.Text.Contains('|') && TryParseTableSeparator(lines[i + 1].Text, out _))
                        {
                            break;
                        }
                    }

                    if (paraSb.Length > 0)
                    {
                        paraSb.Append('\n');
                    }
                    paraSb.Append(cur.Text);
                    i++;
                }

                var rawPara = paraSb.ToString();
                var inlines = MarkdownInlineParser.Parse(rawPara, lines[blockStart].StartOffset, ctx);
                var span = ComputeLineRangeSpan(lines, blockStart, i);

                MarkdownBlock block = setextLevel > 0
                    ? new MarkdownHeading(setextLevel, inlines) { Span = span }
                    : new MarkdownParagraph(inlines) { Span = span };

                result.Add(new CachedTopLevelBlock(block, blockStart, i));
            }
        }

        _ = isTopLevel;
        return result;
    }

    private static ImmutableArray<MarkdownBlock> ParseSubBlocks(BlockParseContext parentCtx, List<SourceLine> subLines)
    {
        if (subLines.Count == 0)
        {
            return ImmutableArray<MarkdownBlock>.Empty;
        }

        var texts = new string[subLines.Count];
        var offsets = new int[subLines.Count];
        for (var i = 0; i < subLines.Count; i++)
        {
            texts[i] = subLines[i].Text;
            offsets[i] = subLines[i].StartOffset;
        }

        var subCtx = new BlockParseContext(
            parentCtx.Pipeline,
            parentCtx.LinkDefinitions,
            parentCtx.Footnotes,
            parentCtx.FootnoteIndices,
            subLines,
            texts,
            offsets);

        var entries = ParseBlocksWithLines(subCtx, 0, subLines.Count, isTopLevel: false);
        var builder = ImmutableArray.CreateBuilder<MarkdownBlock>(entries.Count);
        for (var i = 0; i < entries.Count; i++)
        {
            builder.Add(entries[i].Block);
        }
        return builder.MoveToImmutable();
    }

    private static MarkdownSourceSpan ComputeLineRangeSpan(IReadOnlyList<SourceLine> lines, int startLine, int endLineExclusive)
    {
        if (startLine >= endLineExclusive || startLine < 0 || startLine >= lines.Count)
        {
            return MarkdownSourceSpan.Empty;
        }

        var first = lines[startLine];
        var last = lines[Math.Min(endLineExclusive - 1, lines.Count - 1)];
        var endOffset = last.StartOffset + last.RawLength;
        return new MarkdownSourceSpan(first.StartOffset, Math.Max(0, endOffset - first.StartOffset));
    }

    private static bool StartsInterruptingBlock(string line, MarkdownPipeline pipeline)
        => TryFence(line, out _, out _, out _, out _)
           || (pipeline.EnableMathematics && TryDisplayMathOpen(line, out _, out _))
           || TryHeading(line, out _, out _, out _)
           || IsRule(line)
           || TryStripBlockQuotePrefix(line, out _, out _)
           || TryListMarker(line, out _, out _, out _, out _, out _)
           || (pipeline.EnableFootnotes && TryFootnoteDefinition(line, out _, out _))
           || (pipeline.EnableHtml && IsHtmlBlockStart(line));

    private static bool TryHeading(string line, out int level, out string text, out int textOffset)
    {
        level = 0;
        text = string.Empty;
        textOffset = 0;

        var pos = 0;
        while (pos < line.Length && pos < 3 && line[pos] == ' ') pos++;
        var hashStart = pos;
        while (pos < line.Length && pos - hashStart < 6 && line[pos] == '#') pos++;
        var hashes = pos - hashStart;
        if (hashes == 0)
        {
            return false;
        }

        if (pos < line.Length && line[pos] != ' ' && line[pos] != '\t')
        {
            return false;
        }

        while (pos < line.Length && (line[pos] == ' ' || line[pos] == '\t')) pos++;
        textOffset = pos;

        var end = line.Length;
        while (end > pos && (line[end - 1] == ' ' || line[end - 1] == '\t')) end--;
        var trailingHashEnd = end;
        while (trailingHashEnd > pos && line[trailingHashEnd - 1] == '#') trailingHashEnd--;
        if (trailingHashEnd < end && (trailingHashEnd == pos || line[trailingHashEnd - 1] == ' ' || line[trailingHashEnd - 1] == '\t'))
        {
            end = trailingHashEnd;
            while (end > pos && (line[end - 1] == ' ' || line[end - 1] == '\t')) end--;
        }

        level = hashes;
        text = line[pos..end];
        return true;
    }

    private static bool TrySetextUnderline(string line, out int level)
    {
        level = 0;
        var pos = 0;
        while (pos < line.Length && pos < 3 && line[pos] == ' ') pos++;
        if (pos >= line.Length) return false;
        var ch = line[pos];
        if (ch != '=' && ch != '-') return false;

        var count = 0;
        while (pos < line.Length && line[pos] == ch)
        {
            count++;
            pos++;
        }
        while (pos < line.Length && (line[pos] == ' ' || line[pos] == '\t')) pos++;
        if (pos != line.Length || count == 0) return false;

        level = ch == '=' ? 1 : 2;
        return true;
    }

    private static bool TryFence(string line, out char fenceChar, out int fenceLen, out string language, out string infoString)
    {
        fenceChar = '\0';
        fenceLen = 0;
        language = string.Empty;
        infoString = string.Empty;

        var pos = 0;
        while (pos < line.Length && pos < 3 && line[pos] == ' ') pos++;
        if (pos >= line.Length) return false;

        var ch = line[pos];
        if (ch != '`' && ch != '~') return false;

        var start = pos;
        while (pos < line.Length && line[pos] == ch) pos++;
        var len = pos - start;
        if (len < 3) return false;

        var info = line[pos..].Trim();
        // CommonMark rule: backtick info strings cannot contain backticks (those are inline code spans!)
        if (ch == '`' && info.Contains('`'))
        {
            return false;
        }

        fenceChar = ch;
        fenceLen = len;
        infoString = info;
        var spaceIdx = info.IndexOfAny([' ', '\t']);
        language = spaceIdx < 0 ? info : info[..spaceIdx];
        return true;
    }

    private static bool IsClosingFence(string line, char fenceChar, int minLength)
    {
        var pos = 0;
        while (pos < line.Length && pos < 3 && line[pos] == ' ') pos++;
        var start = pos;
        while (pos < line.Length && line[pos] == fenceChar) pos++;
        if (pos - start < minLength) return false;
        while (pos < line.Length && (line[pos] == ' ' || line[pos] == '\t')) pos++;
        return pos == line.Length;
    }

    private static bool TryDisplayMathOpen(string line, out string initialLatex, out bool closedOnSameLine)
    {
        initialLatex = string.Empty;
        closedOnSameLine = false;

        var trimmed = line.Trim();
        if (!trimmed.StartsWith("$$", StringComparison.Ordinal))
        {
            return false;
        }

        var rest = trimmed[2..];
        if (rest.Length == 0)
        {
            return true;
        }

        if (rest.EndsWith("$$", StringComparison.Ordinal) && rest.Length >= 2)
        {
            initialLatex = rest[..^2].Trim();
            closedOnSameLine = true;
            return true;
        }

        initialLatex = rest.Trim();
        return true;
    }

    private static bool IsRule(string line)
    {
        var pos = 0;
        while (pos < line.Length && pos < 3 && line[pos] == ' ') pos++;
        if (pos >= line.Length) return false;
        var ch = line[pos];
        if (ch is not ('-' or '*' or '_')) return false;

        var count = 0;
        for (var i = pos; i < line.Length; i++)
        {
            if (line[i] == ch) count++;
            else if (line[i] != ' ' && line[i] != '\t') return false;
        }
        return count >= 3;
    }

    private static bool TryStripBlockQuotePrefix(string line, out string innerText, out int removedChars)
    {
        innerText = string.Empty;
        removedChars = 0;

        var pos = 0;
        while (pos < line.Length && pos < 3 && line[pos] == ' ') pos++;
        if (pos >= line.Length || line[pos] != '>')
        {
            return false;
        }

        pos++;
        if (pos < line.Length && line[pos] == ' ')
        {
            pos++;
        }

        removedChars = pos;
        innerText = pos < line.Length ? line[pos..] : string.Empty;
        return true;
    }

    private static bool TryParseAlertHeader(string line, out MarkdownAlertKind kind, out string title)
    {
        kind = MarkdownAlertKind.Note;
        title = string.Empty;

        var trimmed = line.Trim();
        if (!trimmed.StartsWith("[!", StringComparison.Ordinal))
        {
            return false;
        }

        var close = trimmed.IndexOf(']');
        if (close <= 2)
        {
            return false;
        }

        var token = trimmed[2..close].Trim();
        var customTitle = close + 1 < trimmed.Length ? trimmed[(close + 1)..].Trim() : string.Empty;

        switch (token.ToUpperInvariant())
        {
            case "NOTE":
                kind = MarkdownAlertKind.Note;
                title = customTitle.Length > 0 ? customTitle : "Note";
                return true;
            case "TIP":
                kind = MarkdownAlertKind.Tip;
                title = customTitle.Length > 0 ? customTitle : "Tip";
                return true;
            case "IMPORTANT":
                kind = MarkdownAlertKind.Important;
                title = customTitle.Length > 0 ? customTitle : "Important";
                return true;
            case "WARNING":
                kind = MarkdownAlertKind.Warning;
                title = customTitle.Length > 0 ? customTitle : "Warning";
                return true;
            case "CAUTION":
                kind = MarkdownAlertKind.Caution;
                title = customTitle.Length > 0 ? customTitle : "Caution";
                return true;
            default:
                return false;
        }
    }

    private static bool TryListMarker(
        string line,
        out bool ordered,
        out int startNumber,
        out int indent,
        out int markerWidth,
        out string content)
    {
        ordered = false;
        startNumber = 1;
        indent = 0;
        markerWidth = 0;
        content = string.Empty;

        var pos = 0;
        while (pos < line.Length && pos < 3 && line[pos] == ' ') pos++;
        indent = pos;
        if (pos >= line.Length) return false;

        if ((line[pos] is '-' or '*' or '+')
            && (pos + 1 == line.Length || line[pos + 1] == ' ' || line[pos + 1] == '\t'))
        {
            var next = pos + 1;
            if (next < line.Length && (line[next] == ' ' || line[next] == '\t')) next++;
            markerWidth = next - pos;
            content = next < line.Length ? line[next..] : string.Empty;
            return true;
        }

        var digitStart = pos;
        while (pos < line.Length && pos - digitStart < 9 && char.IsAsciiDigit(line[pos])) pos++;
        if (pos > digitStart && pos < line.Length && (line[pos] == '.' || line[pos] == ')'))
        {
            var afterDelim = pos + 1;
            if (afterDelim == line.Length || line[afterDelim] == ' ' || line[afterDelim] == '\t')
            {
                ordered = true;
                _ = int.TryParse(line.AsSpan(digitStart, pos - digitStart), NumberStyles.None, CultureInfo.InvariantCulture, out startNumber);
                if (afterDelim < line.Length) afterDelim++;
                markerWidth = afterDelim - indent;
                content = afterDelim < line.Length ? line[afterDelim..] : string.Empty;
                return true;
            }
        }

        return false;
    }

    private static bool TryFootnoteDefinition(string line, out string label, out string firstLineContent)
    {
        label = string.Empty;
        firstLineContent = string.Empty;

        var pos = 0;
        while (pos < line.Length && pos < 3 && line[pos] == ' ') pos++;
        if (pos + 4 >= line.Length || line[pos] != '[' || line[pos + 1] != '^')
        {
            return false;
        }

        var close = line.IndexOf("]:", pos + 2, StringComparison.Ordinal);
        if (close <= pos + 2)
        {
            return false;
        }

        var candidate = line[(pos + 2)..close].Trim();
        if (candidate.Length == 0 || candidate.IndexOfAny([' ', '\t', '\r', '\n']) >= 0)
        {
            return false;
        }

        label = candidate;
        firstLineContent = line[(close + 2)..].TrimStart();
        return true;
    }

    private static bool TryParseLinkDefinition(string line, int lineOffset, out MarkdownLinkDefinition definition)
    {
        definition = null!;
        var pos = 0;
        while (pos < line.Length && pos < 3 && line[pos] == ' ') pos++;
        if (pos >= line.Length || line[pos] != '[') return false;
        // Do not mistake footnote definition [^id]: for a link definition.
        if (pos + 1 < line.Length && line[pos + 1] == '^') return false;

        var close = line.IndexOf("]:", pos + 1, StringComparison.Ordinal);
        if (close <= pos + 1) return false;

        var label = line[(pos + 1)..close].Trim();
        if (label.Length == 0 || label.Contains('[')) return false;

        var rest = line[(close + 2)..].Trim();
        if (rest.Length == 0) return false;

        string destination;
        string? title = null;
        if (rest[0] == '<')
        {
            var closeAngle = rest.IndexOf('>');
            if (closeAngle <= 1) return false;
            destination = rest[1..closeAngle];
            var after = rest[(closeAngle + 1)..].Trim();
            if (after.Length >= 2)
            {
                title = UnquoteTitle(after);
            }
        }
        else
        {
            var space = rest.IndexOfAny([' ', '\t']);
            if (space < 0)
            {
                destination = rest;
            }
            else
            {
                destination = rest[..space];
                var after = rest[(space + 1)..].Trim();
                if (after.Length >= 2)
                {
                    title = UnquoteTitle(after);
                }
            }
        }

        if (destination.Length == 0) return false;
        definition = new MarkdownLinkDefinition(label, destination, title, new MarkdownSourceSpan(lineOffset, line.Length));
        return true;
    }

    private static string? UnquoteTitle(string raw)
    {
        if (raw.Length < 2) return null;
        if ((raw[0] == '"' && raw[^1] == '"')
            || (raw[0] == '\'' && raw[^1] == '\'')
            || (raw[0] == '(' && raw[^1] == ')'))
        {
            return raw[1..^1];
        }
        return null;
    }

    private readonly record struct TableCellSlice(string Text, int RelativeOffset);

    private static bool TryParseTableSeparator(string line, out MarkdownTableAlignment[] alignments)
    {
        alignments = Array.Empty<MarkdownTableAlignment>();
        if (!line.Contains('-') || !line.Contains('|'))
        {
            return false;
        }

        var cells = SplitTableCells(line);
        if (cells.Count == 0)
        {
            return false;
        }

        var result = new MarkdownTableAlignment[cells.Count];
        for (var i = 0; i < cells.Count; i++)
        {
            var s = cells[i].Text.Trim();
            if (s.Length == 0) return false;

            var leftColon = s[0] == ':';
            var rightColon = s.Length > 1 && s[^1] == ':';
            var dashStart = leftColon ? 1 : 0;
            var dashEnd = rightColon ? s.Length - 1 : s.Length;
            if (dashEnd <= dashStart) return false;

            for (var j = dashStart; j < dashEnd; j++)
            {
                if (s[j] != '-') return false;
            }

            result[i] = (leftColon, rightColon) switch
            {
                (true, true) => MarkdownTableAlignment.Center,
                (true, false) => MarkdownTableAlignment.Left,
                (false, true) => MarkdownTableAlignment.Right,
                _ => MarkdownTableAlignment.None
            };
        }

        alignments = result;
        return true;
    }

    private static List<TableCellSlice> SplitTableCells(string line)
    {
        var cells = new List<TableCellSlice>(4);
        var start = 0;
        var end = line.Length;
        while (start < end && (line[start] == ' ' || line[start] == '\t')) start++;
        while (end > start && (line[end - 1] == ' ' || line[end - 1] == '\t')) end--;
        if (start < end && line[start] == '|') start++;
        if (end > start && line[end - 1] == '|' && (end - 2 < start || line[end - 2] != '\\')) end--;

        var cellStart = start;
        var inCode = false;
        var sb = new StringBuilder();

        void EmitCell(int rawStart)
        {
            var raw = sb.ToString();
            sb.Clear();
            var lead = 0;
            while (lead < raw.Length && (raw[lead] == ' ' || raw[lead] == '\t')) lead++;
            var trail = raw.Length;
            while (trail > lead && (raw[trail - 1] == ' ' || raw[trail - 1] == '\t')) trail--;
            cells.Add(new TableCellSlice(raw[lead..trail], rawStart + lead));
        }

        for (var i = start; i < end; i++)
        {
            var c = line[i];
            if (c == '`')
            {
                inCode = !inCode;
                sb.Append(c);
                continue;
            }
            if (!inCode && c == '\\' && i + 1 < end && line[i + 1] == '|')
            {
                sb.Append('|');
                i++;
                continue;
            }
            if (!inCode && c == '|')
            {
                EmitCell(cellStart);
                cellStart = i + 1;
                continue;
            }
            sb.Append(c);
        }

        EmitCell(cellStart);
        return cells;
    }

    private static bool IsHtmlBlockStart(string line)
    {
        var trimmed = line.TrimStart();
        if (trimmed.Length < 3 || trimmed[0] != '<') return false;
        if (trimmed.StartsWith("<!--", StringComparison.Ordinal)) return true;

        var idx = 1;
        if (idx < trimmed.Length && trimmed[idx] == '/') idx++;
        var nameStart = idx;
        while (idx < trimmed.Length && char.IsAsciiLetter(trimmed[idx])) idx++;
        if (idx == nameStart) return false;

        var tag = trimmed[nameStart..idx];
        return tag.Equals("div", StringComparison.OrdinalIgnoreCase)
               || tag.Equals("section", StringComparison.OrdinalIgnoreCase)
               || tag.Equals("article", StringComparison.OrdinalIgnoreCase)
               || tag.Equals("details", StringComparison.OrdinalIgnoreCase)
               || tag.Equals("summary", StringComparison.OrdinalIgnoreCase)
               || tag.Equals("table", StringComparison.OrdinalIgnoreCase)
               || tag.Equals("pre", StringComparison.OrdinalIgnoreCase)
               || tag.Equals("blockquote", StringComparison.OrdinalIgnoreCase)
               || tag.Equals("figure", StringComparison.OrdinalIgnoreCase)
               || tag.Equals("hr", StringComparison.OrdinalIgnoreCase)
               || tag.Equals("p", StringComparison.OrdinalIgnoreCase);
    }

    private static int CountLeadingSpaces(string line)
    {
        var cols = 0;
        for (var i = 0; i < line.Length; i++)
        {
            if (line[i] == ' ') cols++;
            else if (line[i] == '\t') cols += 4;
            else break;
        }
        return cols;
    }

    private static bool HasIndent(string line, int minSpaces) => CountLeadingSpaces(line) >= minSpaces;

    private static string StripIndent(string line, int maxCols, out int removedChars)
    {
        var cols = 0;
        var pos = 0;
        while (pos < line.Length && cols < maxCols)
        {
            if (line[pos] == ' ')
            {
                cols++;
                pos++;
            }
            else if (line[pos] == '\t')
            {
                cols += 4;
                pos++;
            }
            else
            {
                break;
            }
        }
        removedChars = pos;
        return pos < line.Length ? line[pos..] : string.Empty;
    }

    private static class MarkdownInlineParser
    {
        public static ImmutableArray<MarkdownInline> Parse(string text, int baseOffset, BlockParseContext ctx)
        {
            if (string.IsNullOrEmpty(text))
            {
                return ImmutableArray<MarkdownInline>.Empty;
            }
            return ParseRange(text, 0, text.Length, baseOffset, ctx).ToImmutableArray();
        }

        private static List<MarkdownInline> ParseRange(
            string text,
            int start,
            int end,
            int baseOffset,
            BlockParseContext ctx)
        {
            var result = new List<MarkdownInline>();
            var plain = new StringBuilder();
            var plainStart = start;
            var pipeline = ctx.Pipeline;

            void FlushPlain(int currentEnd)
            {
                if (plain.Length == 0) return;
                result.Add(new MarkdownText(plain.ToString())
                {
                    Span = new MarkdownSourceSpan(baseOffset + plainStart, Math.Max(0, currentEnd - plainStart))
                });
                plain.Clear();
            }

            void AppendPlainChar(char c, int index)
            {
                if (plain.Length == 0) plainStart = index;
                plain.Append(c);
            }

            for (var i = start; i < end; i++)
            {
                // 0. Custom inline parsers
                if (pipeline.CustomInlineParsers.Length > 0)
                {
                    var matchedCustom = false;
                    for (var p = 0; p < pipeline.CustomInlineParsers.Length; p++)
                    {
                        if (pipeline.CustomInlineParsers[p](text, i, end, baseOffset, out var customInline, out var nextIdx)
                            && customInline is not null
                            && nextIdx > i)
                        {
                            FlushPlain(i);
                            var inlineWithSpan = customInline.Span.IsEmpty
                                ? customInline with { Span = new MarkdownSourceSpan(baseOffset + i, nextIdx - i) }
                                : customInline;
                            result.Add(inlineWithSpan);
                            i = nextIdx - 1;
                            matchedCustom = true;
                            break;
                        }
                    }
                    if (matchedCustom) continue;
                }

                var ch = text[i];

                // 1. Line breaks (\n with trailing two spaces or preceding backslash = hard break)
                if (ch == '\n')
                {
                    var isHard = false;
                    if (plain.Length >= 2 && plain[^1] == ' ' && plain[^2] == ' ')
                    {
                        while (plain.Length > 0 && plain[^1] == ' ') plain.Length--;
                        isHard = true;
                    }
                    else if (plain.Length >= 1 && plain[^1] == ' ')
                    {
                        plain.Length--;
                    }

                    FlushPlain(i);
                    result.Add(new MarkdownLineBreak(isHard)
                    {
                        Span = new MarkdownSourceSpan(baseOffset + i, 1)
                    });
                    continue;
                }

                // 2. Backslash escapes (\*, \_, \`, \\, \<newline> hard break)
                if (ch == '\\' && i + 1 < end)
                {
                    var next = text[i + 1];
                    if (next == '\n')
                    {
                        FlushPlain(i);
                        result.Add(new MarkdownLineBreak(true)
                        {
                            Span = new MarkdownSourceSpan(baseOffset + i, 2)
                        });
                        i++;
                        continue;
                    }
                    if (IsAsciiPunctuation(next))
                    {
                        AppendPlainChar(next, i);
                        i++;
                        continue;
                    }
                }

                // 3. Multi-backtick code span (`code` or ``code with ` tick``)
                if (ch == '`' && TryCodeSpan(text, i, end, out var codeContent, out var codeNext))
                {
                    FlushPlain(i);
                    result.Add(new MarkdownCodeSpan(codeContent)
                    {
                        Span = new MarkdownSourceSpan(baseOffset + i, codeNext - i)
                    });
                    i = codeNext - 1;
                    continue;
                }

                // 4. Inline LaTeX Math ($...$)
                if (pipeline.EnableMathematics && ch == '$' && TryInlineMath(text, i, end, out var latex, out var mathNext))
                {
                    FlushPlain(i);
                    result.Add(new MarkdownMathInline(latex)
                    {
                        Span = new MarkdownSourceSpan(baseOffset + i, mathNext - i)
                    });
                    i = mathNext - 1;
                    continue;
                }

                // 5. Image (![alt](dest "title") or ![alt][ref])
                if (ch == '!' && i + 1 < end && text[i + 1] == '[' && TryLinkOrImage(text, i + 1, end, isImage: true, baseOffset, ctx, out var imageInline, out var imageNext))
                {
                    FlushPlain(i);
                    result.Add(imageInline with { Span = new MarkdownSourceSpan(baseOffset + i, imageNext - i) });
                    i = imageNext - 1;
                    continue;
                }

                // 6. Footnote reference ([^label])
                if (pipeline.EnableFootnotes && ch == '[' && i + 2 < end && text[i + 1] == '^' && TryFootnoteReference(text, i, end, out var fnLabel, out var fnNext))
                {
                    FlushPlain(i);
                    var fnIndex = ctx.GetOrAssignFootnoteIndex(fnLabel);
                    result.Add(new MarkdownFootnoteReference(fnLabel, fnIndex)
                    {
                        Span = new MarkdownSourceSpan(baseOffset + i, fnNext - i)
                    });
                    i = fnNext - 1;
                    continue;
                }

                // 7. Link ([label](dest "title") or [label][ref])
                if (ch == '[' && TryLinkOrImage(text, i, end, isImage: false, baseOffset, ctx, out var linkInline, out var linkNext))
                {
                    FlushPlain(i);
                    result.Add(linkInline with { Span = new MarkdownSourceSpan(baseOffset + i, linkNext - i) });
                    i = linkNext - 1;
                    continue;
                }

                // 8. Angle-bracket autolink (<https://...>, <user@host>) or inline HTML (<kbd>, <br/>, etc.)
                if (ch == '<')
                {
                    var closeAngle = text.IndexOf('>', i + 1);
                    if (closeAngle > i && closeAngle < end)
                    {
                        var inner = text[(i + 1)..closeAngle];
                        if (IsAngleAutoLink(inner, out var isEmail))
                        {
                            FlushPlain(i);
                            result.Add(new MarkdownAutoLink(inner)
                            {
                                DisplayText = inner,
                                IsEmail = isEmail,
                                Span = new MarkdownSourceSpan(baseOffset + i, closeAngle - i + 1)
                            });
                            i = closeAngle;
                            continue;
                        }
                        if (pipeline.EnableHtml && IsInlineHtmlTag(inner))
                        {
                            FlushPlain(i);
                            if (inner.Equals("br", StringComparison.OrdinalIgnoreCase)
                                || inner.Equals("br/", StringComparison.OrdinalIgnoreCase)
                                || inner.Equals("br /", StringComparison.OrdinalIgnoreCase))
                            {
                                result.Add(new MarkdownLineBreak(true)
                                {
                                    Span = new MarkdownSourceSpan(baseOffset + i, closeAngle - i + 1)
                                });
                            }
                            else
                            {
                                result.Add(new MarkdownHtmlInline(text[i..(closeAngle + 1)])
                                {
                                    Span = new MarkdownSourceSpan(baseOffset + i, closeAngle - i + 1)
                                });
                            }
                            i = closeAngle;
                            continue;
                        }
                    }
                }

                // 9. GFM bare URL / email autolinks (https://..., www...., user@domain.tld)
                if (pipeline.EnableAutoLinks && CanStartBareAutoLink(text, start, i) && TryBareAutoLink(text, i, end, out var bareUrl, out var bareDisplay, out var bareIsEmail, out var bareNext))
                {
                    FlushPlain(i);
                    result.Add(new MarkdownAutoLink(bareUrl)
                    {
                        DisplayText = bareDisplay,
                        IsEmail = bareIsEmail,
                        Span = new MarkdownSourceSpan(baseOffset + i, bareNext - i)
                    });
                    i = bareNext - 1;
                    continue;
                }

                // 10. Combined strong + emphasis (***text*** or ___text___)
                if ((ch == '*' || ch == '_')
                    && CanOpenDelimiter(text, start, end, i, ch, 3)
                    && TryFindClosingDelimiter(text, i + 3, end, ch, 3, out var tripleClose))
                {
                    FlushPlain(i);
                    var innerInlines = ParseRange(text, i + 3, tripleClose, baseOffset, ctx).ToImmutableArray();
                    var span = new MarkdownSourceSpan(baseOffset + i, tripleClose + 3 - i);
                    var em = new MarkdownEmphasis(innerInlines) { Span = span };
                    result.Add(new MarkdownStrong(ImmutableArray.Create<MarkdownInline>(em)) { Span = span });
                    i = tripleClose + 2;
                    continue;
                }

                // 11. Strong (**text** or __text__)
                if ((ch == '*' || ch == '_')
                    && CanOpenDelimiter(text, start, end, i, ch, 2)
                    && TryFindClosingDelimiter(text, i + 2, end, ch, 2, out var strongClose))
                {
                    FlushPlain(i);
                    var innerInlines = ParseRange(text, i + 2, strongClose, baseOffset, ctx).ToImmutableArray();
                    result.Add(new MarkdownStrong(innerInlines)
                    {
                        Span = new MarkdownSourceSpan(baseOffset + i, strongClose + 2 - i)
                    });
                    i = strongClose + 1;
                    continue;
                }

                // 12. Strikethrough (~~text~~)
                if (pipeline.EnableStrikethrough
                    && ch == '~'
                    && i + 2 < end
                    && text[i + 1] == '~'
                    && TryFindClosingDelimiter(text, i + 2, end, '~', 2, out var strikeClose))
                {
                    FlushPlain(i);
                    var innerInlines = ParseRange(text, i + 2, strikeClose, baseOffset, ctx).ToImmutableArray();
                    result.Add(new MarkdownStrikethrough(innerInlines)
                    {
                        Span = new MarkdownSourceSpan(baseOffset + i, strikeClose + 2 - i)
                    });
                    i = strikeClose + 1;
                    continue;
                }

                // 13. Emphasis (*text* or _text_ with intraword underscore protection)
                if ((ch == '*' || ch == '_')
                    && CanOpenDelimiter(text, start, end, i, ch, 1)
                    && TryFindClosingDelimiter(text, i + 1, end, ch, 1, out var emClose))
                {
                    FlushPlain(i);
                    var innerInlines = ParseRange(text, i + 1, emClose, baseOffset, ctx).ToImmutableArray();
                    result.Add(new MarkdownEmphasis(innerInlines)
                    {
                        Span = new MarkdownSourceSpan(baseOffset + i, emClose + 1 - i)
                    });
                    i = emClose;
                    continue;
                }

                AppendPlainChar(ch, i);
            }

            FlushPlain(end);
            return result;
        }

        private static bool IsAsciiPunctuation(char c) => c is '!' or '"' or '#' or '$' or '%' or '&' or '\'' or '(' or ')'
            or '*' or '+' or ',' or '-' or '.' or '/' or ':' or ';' or '<' or '=' or '>' or '?' or '@'
            or '[' or '\\' or ']' or '^' or '_' or '`' or '{' or '|' or '}' or '~';

        private static bool TryCodeSpan(string text, int index, int end, out string code, out int next)
        {
            code = string.Empty;
            next = index;
            var tickCount = 0;
            while (index + tickCount < end && text[index + tickCount] == '`') tickCount++;

            var search = index + tickCount;
            while (search < end)
            {
                if (text[search] == '`')
                {
                    var closeStart = search;
                    while (search < end && text[search] == '`') search++;
                    if (search - closeStart == tickCount)
                    {
                        var raw = text[(index + tickCount)..closeStart].Replace('\n', ' ');
                        if (raw.Length >= 2 && raw[0] == ' ' && raw[^1] == ' ' && raw.Trim().Length > 0)
                        {
                            raw = raw[1..^1];
                        }
                        code = raw;
                        next = search;
                        return true;
                    }
                    continue;
                }
                search++;
            }

            return false;
        }

        private static bool TryInlineMath(string text, int index, int end, out string latex, out int next)
        {
            latex = string.Empty;
            next = index;
            // Avoid double-dollar inside inline and avoid currency like "$ 100"
            if (index + 1 >= end || text[index + 1] == '$' || char.IsWhiteSpace(text[index + 1]))
            {
                return false;
            }
            if (index > 0 && text[index - 1] == '\\')
            {
                return false;
            }

            for (var i = index + 1; i < end; i++)
            {
                if (text[i] == '\\' && i + 1 < end)
                {
                    i++;
                    continue;
                }
                if (text[i] == '\n')
                {
                    return false;
                }
                if (text[i] == '$')
                {
                    if (i == index + 1 || char.IsWhiteSpace(text[i - 1]))
                    {
                        return false;
                    }
                    // Currency guard: "$10 and $20" — if immediately followed by digit, treat as currency
                    if (i + 1 < end && char.IsAsciiDigit(text[i + 1]))
                    {
                        return false;
                    }
                    latex = text[(index + 1)..i];
                    next = i + 1;
                    return true;
                }
            }

            return false;
        }

        private static bool TryFootnoteReference(string text, int index, int end, out string label, out int next)
        {
            label = string.Empty;
            next = index;
            var close = text.IndexOf(']', index + 2);
            if (close <= index + 2 || close >= end) return false;
            var candidate = text[(index + 2)..close];
            if (candidate.IndexOfAny([' ', '\t', '\r', '\n', '[']) >= 0) return false;
            label = candidate;
            next = close + 1;
            return true;
        }

        private static bool TryLinkOrImage(
            string text,
            int openBracket,
            int end,
            bool isImage,
            int baseOffset,
            BlockParseContext ctx,
            out MarkdownInline inline,
            out int next)
        {
            inline = new MarkdownText(string.Empty);
            next = openBracket;

            // Match nested brackets inside link label (e.g., [![alt](img.png)](url))
            var depth = 0;
            var closeBracket = -1;
            for (var i = openBracket; i < end; i++)
            {
                if (text[i] == '\\' && i + 1 < end) { i++; continue; }
                if (text[i] == '[') depth++;
                else if (text[i] == ']')
                {
                    depth--;
                    if (depth == 0)
                    {
                        closeBracket = i;
                        break;
                    }
                }
            }

            if (closeBracket <= openBracket)
            {
                return false;
            }

            var labelRaw = text[(openBracket + 1)..closeBracket];

            // Inline destination: [label](destination "title")
            if (closeBracket + 1 < end && text[closeBracket + 1] == '(')
            {
                var parenDepth = 0;
                var closeParen = -1;
                var inQuote = '\0';
                for (var i = closeBracket + 1; i < end; i++)
                {
                    var c = text[i];
                    if (c == '\\' && i + 1 < end) { i++; continue; }
                    if (inQuote != '\0')
                    {
                        if (c == inQuote) inQuote = '\0';
                        continue;
                    }
                    if (c is '"' or '\'') { inQuote = c; continue; }
                    if (c == '(') parenDepth++;
                    else if (c == ')')
                    {
                        parenDepth--;
                        if (parenDepth == 0)
                        {
                            closeParen = i;
                            break;
                        }
                    }
                }

                if (closeParen > closeBracket + 1)
                {
                    var target = text[(closeBracket + 2)..closeParen].Trim();
                    ParseDestinationAndTitle(target, out var destination, out var title);
                    inline = CreateLinkOrImageInline(isImage, labelRaw, destination, title, openBracket + 1, baseOffset, ctx);
                    next = closeParen + 1;
                    return true;
                }
            }

            // Reference link/image: [label][ref], [label][], or shortcut [label]
            string? refKey = null;
            var afterRef = closeBracket + 1;
            if (closeBracket + 1 < end && text[closeBracket + 1] == '[')
            {
                var closeRef = text.IndexOf(']', closeBracket + 2);
                if (closeRef > closeBracket + 1 && closeRef < end)
                {
                    var explicitRef = text[(closeBracket + 2)..closeRef].Trim();
                    refKey = explicitRef.Length > 0 ? explicitRef : labelRaw.Trim();
                    afterRef = closeRef + 1;
                }
            }
            else if (ctx.LinkDefinitions.ContainsKey(labelRaw.Trim()))
            {
                refKey = labelRaw.Trim();
            }

            if (!string.IsNullOrEmpty(refKey) && ctx.LinkDefinitions.TryGetValue(refKey, out var def))
            {
                inline = CreateLinkOrImageInline(isImage, labelRaw, def.Destination, def.Title, openBracket + 1, baseOffset, ctx);
                next = afterRef;
                return true;
            }

            return false;
        }

        private static MarkdownInline CreateLinkOrImageInline(
            bool isImage,
            string labelRaw,
            string destination,
            string? title,
            int labelStartIndex,
            int baseOffset,
            BlockParseContext ctx)
        {
            if (isImage)
            {
                return new MarkdownImage(labelRaw, destination, title);
            }

            var children = ParseRange(labelRaw, 0, labelRaw.Length, baseOffset + labelStartIndex, ctx).ToImmutableArray();
            var plainText = ExtractPlainText(children);
            return new MarkdownLink(plainText, destination, title) { Children = children };
        }

        private static string ExtractPlainText(ImmutableArray<MarkdownInline> inlines)
        {
            if (inlines.Length == 0) return string.Empty;
            if (inlines.Length == 1 && inlines[0] is MarkdownText single) return single.Value;

            var sb = new StringBuilder();
            AppendPlain(inlines, sb);
            return sb.ToString();
        }

        private static void AppendPlain(IReadOnlyList<MarkdownInline> inlines, StringBuilder sb)
        {
            for (var i = 0; i < inlines.Count; i++)
            {
                switch (inlines[i])
                {
                    case MarkdownText t: sb.Append(t.Value); break;
                    case MarkdownCodeSpan c: sb.Append(c.Code); break;
                    case MarkdownEmphasis e: AppendPlain(e.Children, sb); break;
                    case MarkdownStrong s: AppendPlain(s.Children, sb); break;
                    case MarkdownStrikethrough st: AppendPlain(st.Children, sb); break;
                    case MarkdownLink l: sb.Append(l.Text); break;
                    case MarkdownImage img: sb.Append(img.AltText); break;
                    case MarkdownAutoLink a: sb.Append(a.DisplayText); break;
                    case MarkdownMathInline m: sb.Append(m.Latex); break;
                    case MarkdownLineBreak: sb.Append(' '); break;
                }
            }
        }

        private static void ParseDestinationAndTitle(string target, out string destination, out string? title)
        {
            destination = string.Empty;
            title = null;
            if (target.Length == 0) return;

            if (target[0] == '<')
            {
                var closeAngle = target.IndexOf('>');
                if (closeAngle > 0)
                {
                    destination = target[1..closeAngle];
                    var rest = target[(closeAngle + 1)..].Trim();
                    title = UnquoteTitle(rest);
                    return;
                }
            }

            var split = target.IndexOfAny([' ', '\t']);
            if (split < 0)
            {
                destination = target;
            }
            else
            {
                destination = target[..split];
                var rest = target[(split + 1)..].Trim();
                title = UnquoteTitle(rest) ?? (rest.Length > 0 ? rest.Trim('"') : null);
            }
        }

        private static bool IsAngleAutoLink(string inner, out bool isEmail)
        {
            isEmail = false;
            if (inner.Length < 3 || inner.IndexOfAny([' ', '\t', '\r', '\n', '<']) >= 0)
            {
                return false;
            }
            if (inner.StartsWith("http://", StringComparison.OrdinalIgnoreCase)
                || inner.StartsWith("https://", StringComparison.OrdinalIgnoreCase)
                || inner.StartsWith("mailto:", StringComparison.OrdinalIgnoreCase)
                || inner.StartsWith("ftp://", StringComparison.OrdinalIgnoreCase))
            {
                isEmail = inner.StartsWith("mailto:", StringComparison.OrdinalIgnoreCase);
                return true;
            }
            var at = inner.IndexOf('@');
            if (at > 0 && at < inner.Length - 2 && inner.IndexOf('.', at) > at + 1)
            {
                isEmail = true;
                return true;
            }
            return false;
        }

        private static bool IsInlineHtmlTag(string inner)
        {
            if (inner.Length == 0) return false;
            if (inner.StartsWith("!--", StringComparison.Ordinal) && inner.EndsWith("--", StringComparison.Ordinal))
            {
                return true;
            }
            var idx = inner[0] == '/' ? 1 : 0;
            return idx < inner.Length && char.IsAsciiLetter(inner[idx]);
        }

        private static bool CanStartBareAutoLink(string text, int start, int index)
            => index == start || char.IsWhiteSpace(text[index - 1]) || text[index - 1] is '(' or '[' or '*' or '_' or '~';

        private static bool TryBareAutoLink(
            string text,
            int index,
            int end,
            out string destination,
            out string displayText,
            out bool isEmail,
            out int next)
        {
            destination = string.Empty;
            displayText = string.Empty;
            isEmail = false;
            next = index;

            var span = text.AsSpan(index, end - index);
            var isHttp = span.StartsWith("https://", StringComparison.OrdinalIgnoreCase)
                || span.StartsWith("http://", StringComparison.OrdinalIgnoreCase);
            var isWww = !isHttp && span.StartsWith("www.", StringComparison.OrdinalIgnoreCase);

            if (!isHttp && !isWww)
            {
                return false;
            }

            var pos = index;
            while (pos < end && !char.IsWhiteSpace(text[pos]) && text[pos] != '<' && text[pos] != '>')
            {
                pos++;
            }

            // Trim trailing punctuation per GFM autolink spec
            while (pos > index && text[pos - 1] is '.' or ',' or '!' or '?' or ';' or ':' or '\'' or '"')
            {
                pos--;
            }

            // Balance trailing ')'
            while (pos > index && text[pos - 1] == ')')
            {
                var openCount = 0;
                var closeCount = 0;
                for (var k = index; k < pos; k++)
                {
                    if (text[k] == '(') openCount++;
                    else if (text[k] == ')') closeCount++;
                }
                if (closeCount > openCount) pos--;
                else break;
            }

            var matched = text[index..pos];
            var minLen = isHttp ? 10 : 6;
            if (matched.Length < minLen || !matched.Contains('.'))
            {
                return false;
            }

            displayText = matched;
            destination = isWww ? "https://" + matched : matched;
            next = pos;
            return true;
        }

        private static bool CanOpenDelimiter(string text, int start, int end, int index, char ch, int count)
        {
            if (index + count >= end) return false;
            for (var k = 0; k < count; k++)
            {
                if (text[index + k] != ch) return false;
            }
            // Reject if immediately followed by whitespace
            if (char.IsWhiteSpace(text[index + count])) return false;
            // CommonMark intraword underscore protection: foo_bar_baz is NOT emphasis!
            if (ch == '_' && index > start && char.IsLetterOrDigit(text[index - 1]))
            {
                return false;
            }
            return true;
        }

        private static bool TryFindClosingDelimiter(string text, int searchStart, int end, char ch, int count, out int closeIndex)
        {
            closeIndex = -1;
            for (var i = searchStart; i <= end - count; i++)
            {
                if (text[i] == '\\' && i + 1 < end)
                {
                    i++;
                    continue;
                }
                if (text[i] == '`')
                {
                    if (TryCodeSpan(text, i, end, out _, out var codeNext))
                    {
                        i = codeNext - 1;
                        continue;
                    }
                }
                if (text[i] != ch) continue;

                var match = true;
                for (var k = 1; k < count; k++)
                {
                    if (text[i + k] != ch) { match = false; break; }
                }
                if (!match) continue;

                // Must not be empty and must not be preceded by whitespace
                if (i == searchStart || char.IsWhiteSpace(text[i - 1])) continue;

                // CommonMark intraword underscore protection on closing delimiter
                if (ch == '_' && i + count < end && char.IsLetterOrDigit(text[i + count]))
                {
                    continue;
                }

                // For single marker, don't prematurely match the first char of a double marker unless closing
                if (count == 1 && i + 1 < end && text[i + 1] == ch && (i + 2 >= end || text[i + 2] != ch))
                {
                    i++;
                    continue;
                }

                closeIndex = i;
                return true;
            }
            return false;
        }
    }
}

/// <summary>
/// Editing facade that keeps a <see cref="TextEditModel"/>, an <see cref="ObservableStringBuilder"/>,
/// and a parsed <see cref="MarkdownDocument"/> snapshot continuously in sync.
/// </summary>
public sealed class MarkdownEditor : IDisposable
{
    private readonly MarkdownStreamingParser _parser;
    private readonly ObservableStringBuilder _builder;
    private bool _syncing;

    /// <summary>Underlying grapheme-safe multiline text model.</summary>
    public TextEditModel Text { get; }

    /// <summary>Alias for <see cref="Text"/> for control integrations.</summary>
    public TextEditModel EditModel => Text;

    /// <summary>Observable string builder synced with this editor for binding directly to <see cref="MarkdownRenderer.MarkdownBuilder"/>.</summary>
    public ObservableStringBuilder MarkdownBuilder => _builder;

    /// <summary>Parser used to publish live immutable document snapshots.</summary>
    public MarkdownStreamingParser Parser => _parser;

    /// <summary>Active Markdown parsing pipeline.</summary>
    public MarkdownPipeline Pipeline
    {
        get => _parser.Pipeline;
        set => _parser.Pipeline = value;
    }

    /// <summary>Syntax highlighter used for fenced code blocks, including unknown languages.</summary>
    public SyntaxHighlighter Highlighter { get; }

    /// <summary>Latest immutable parsed document.</summary>
    public MarkdownDocument Document => _parser.Document;

    /// <summary>Raised whenever the parsed <see cref="MarkdownDocument"/> changes.</summary>
    public event Action<MarkdownDocument>? DocumentChanged;

    /// <summary>Creates a new <see cref="MarkdownEditor"/> with optional initial Markdown, syntax registry, and pipeline.</summary>
    public MarkdownEditor(
        string? initialText = null,
        SyntaxDefinitionRegistry? syntaxRegistry = null,
        MarkdownPipeline? pipeline = null)
    {
        var initial = initialText ?? string.Empty;
        _parser = new MarkdownStreamingParser(pipeline);
        _builder = new ObservableStringBuilder(initial);
        Text = new TextEditModel(initial, isMultiline: true);
        Highlighter = new SyntaxHighlighter(syntaxRegistry);

        Text.TextChanged += OnTextChanged;
        _builder.Changed += OnBuilderChanged;
        _parser.DocumentChanged += OnDocumentChanged;
        _parser.Reset(Text.Text);
    }

    /// <summary>Highlights a fenced code block with its language or generic fallback rules.</summary>
    public IReadOnlyList<SyntaxTokenSpan> HighlightCode(string? language, string code)
        => Highlighter.Highlight(language, code);

    /// <summary>Appends a streaming Markdown chunk and keeps both <see cref="Text"/> and <see cref="MarkdownBuilder"/> synchronized.</summary>
    public void AppendChunk(string chunk)
    {
        if (string.IsNullOrEmpty(chunk))
        {
            return;
        }

        _syncing = true;
        try
        {
            _parser.AppendChunk(chunk);
            Text.SetText(_parser.Document.Source);
            _builder.Append(chunk);
        }
        finally
        {
            _syncing = false;
        }
    }

    /// <summary>Asynchronously loads Markdown content from a UTF-8 stream.</summary>
    public async ValueTask LoadAsync(Stream stream, CancellationToken cancellationToken = default)
    {
        await _parser.LoadAsync(stream, cancellationToken).ConfigureAwait(false);
        SyncFromParser();
    }

    /// <summary>Asynchronously loads Markdown chunks from an <see cref="IAsyncEnumerable{T}"/>.</summary>
    public async ValueTask LoadAsync(IAsyncEnumerable<string> chunks, CancellationToken cancellationToken = default)
    {
        await _parser.LoadAsync(chunks, cancellationToken).ConfigureAwait(false);
        SyncFromParser();
    }

    private void SyncFromParser()
    {
        _syncing = true;
        try
        {
            var source = _parser.Document.Source;
            Text.SetText(source);
            _builder.SetText(source);
        }
        finally
        {
            _syncing = false;
        }
    }

    private void OnTextChanged()
    {
        if (_syncing) return;
        _syncing = true;
        try
        {
            _parser.Reset(Text.Text);
            _builder.SetText(Text.Text);
        }
        finally
        {
            _syncing = false;
        }
    }

    private void OnBuilderChanged(in ObservableStringBuilderChangedEventArgs e)
    {
        if (_syncing) return;
        _syncing = true;
        try
        {
            _parser.ApplyChange(in e);
            Text.SetText(e.NewString);
        }
        finally
        {
            _syncing = false;
        }
    }

    private void OnDocumentChanged(MarkdownDocument document) => DocumentChanged?.Invoke(document);

    /// <inheritdoc />
    public void Dispose()
    {
        Text.TextChanged -= OnTextChanged;
        _builder.Changed -= OnBuilderChanged;
        _parser.DocumentChanged -= OnDocumentChanged;
    }
}
