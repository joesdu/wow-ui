using System.Collections.Immutable;
using System.Text;
using System.Windows.Input;
using WowUI.Core;
using WowUI.Layout;
using WowUI.LiveMarkdown;
using WowUI.Platform.Abstractions;
using WowUI.Reactive;
using WowUI.Rendering.Abstractions;
using WowUI.Style;
using Xunit;

namespace WowUI.Tests;

[CollectionDefinition("LiveMarkdownGlobal", DisableParallelization = true)]
public sealed class LiveMarkdownGlobalFixture;

[Collection("LiveMarkdownGlobal")]
public sealed class LiveMarkdownTests
{
    private sealed class TestCommand(Action<object?> execute) : ICommand
    {
        public event EventHandler? CanExecuteChanged { add { } remove { } }
        public bool CanExecute(object? parameter) => true;
        public void Execute(object? parameter) => execute(parameter);
    }

    private sealed class HeadlessCountingBackend : IRenderBackend
    {
        public string BackendName => "HeadlessMarkdownTest";
        public RenderExecutionMode ExecutionMode => RenderExecutionMode.SingleThreaded;
        public int SubmitCount { get; private set; }
        public int LastCommandCount { get; private set; }
        public List<DisplayListCommand> LastCommands { get; } = new();
        public void SubmitFrame(DisplayList displayList, float viewportWidth, float viewportHeight, float scaleFactor)
        {
            SubmitCount++;
            LastCommandCount = displayList.CommandCount;
            LastCommands.Clear();
            LastCommands.AddRange(displayList.Commands);
        }
        public GpuCacheStats GetCacheStats() => new(BackendName, 0, 0, 0, 0);
        public void Flush() { }
        public void Dispose() { }
    }

    private sealed record CustomMentionInline(string Handle) : MarkdownInline;

    private sealed class MentionInlineNode : InlineNode<CustomMentionInline>
    {
        protected override NodeUpdateResult UpdateCore(CustomMentionInline syntax, MarkdownNodeUpdateContext context)
        {
            var run = new RunInline("@" + syntax.Handle) { SourceSpan = syntax.Span };
            run.Classes.Add("mention");
            SetInline(run);
            return NodeUpdateResult.Applied;
        }
    }

    private sealed class MentionTextProjector : MarkdownTextProjector
    {
        protected override void AppendInline(MarkdownInline inline, StringBuilder builder, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (inline is CustomMentionInline mention)
            {
                builder.Append('@').Append(mention.Handle);
                return;
            }
            base.AppendInline(inline, builder, cancellationToken);
        }

        protected override bool TryGetDirectInlineText(MarkdownInline inline, CancellationToken cancellationToken, out ReadOnlyMemory<char> text)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (inline is CustomMentionInline mention)
            {
                text = ("@" + mention.Handle).AsMemory();
                return true;
            }
            return base.TryGetDirectInlineText(inline, cancellationToken, out text);
        }
    }

    [Fact]
    public void Parser_FixesBlockQuoteBlankLines_TableAlignments_Escapes_AndIntrawordUnderscores()
    {
        var md = """
            > First quote line
            >
            > Second quote line

            | Left | Center | Right | Default | Escaped |
            | :--- | :---: | ---: | --- | --- |
            | a | b | c | d | x \| y |

            Keep foo_bar_baz intact, parse _italic_, **bold**, ***both***, \*escaped\*, and ``code with ` tick``.
            """;

        var doc = MarkdownPipeline.Default.Parse(md);
        Assert.Equal(3, doc.Blocks.Count);

        // 1. Blockquote with blank '>' line does not crash and preserves 2 paragraphs
        var quote = Assert.IsType<MarkdownBlockQuote>(doc.Blocks[0]);
        Assert.Equal(2, quote.Blocks.Count);

        // 2. Table distinguishes Left / Center / Right / None and escaped pipe
        var table = Assert.IsType<MarkdownTable>(doc.Blocks[1]);
        Assert.Equal(
            [MarkdownTableAlignment.Left, MarkdownTableAlignment.Center, MarkdownTableAlignment.Right, MarkdownTableAlignment.None, MarkdownTableAlignment.None],
            table.ColumnAlignments);
        Assert.Equal(5, table.Headers.Count);
        var escapedCellText = Assert.IsType<MarkdownText>(Assert.Single(table.Rows[0][4])).Value;
        Assert.Equal("x | y", escapedCellText);

        // 3. Intraword underscores stay literal, escapes work, multi-backtick code span works
        var para = Assert.IsType<MarkdownParagraph>(doc.Blocks[2]);
        Assert.Contains(para.Inlines, i => i is MarkdownText t && t.Value.Contains("foo_bar_baz", StringComparison.Ordinal));
        Assert.Contains(para.Inlines, i => i is MarkdownEmphasis);
        Assert.Contains(para.Inlines, i => i is MarkdownStrong);
        Assert.Contains(para.Inlines, i => i is MarkdownText t && t.Value.Contains("*escaped*", StringComparison.Ordinal));
        Assert.Contains(para.Inlines, i => i is MarkdownCodeSpan c && c.Code == "code with ` tick");
    }

    [Fact]
    public void Parser_SupportsAlerts_Setext_OrderedStart_ReferenceLinks_BareAutoLinks_AndFootnotes()
    {
        var md = """
            Main Title
            ==========

            > [!WARNING] Watch Out
            > Careful with streaming tokens.

            3. Third item
            4. Fourth item

            See [WowUI][home] and https://example.com/docs. Note[^n1].

            [home]: https://wowui.dev "WowUI Home"
            [^n1]: Footnote explanation.
            """;

        var doc = MarkdownPipeline.Default.Parse(md);
        var h1 = Assert.IsType<MarkdownHeading>(doc.Blocks[0]);
        Assert.Equal(1, h1.Level);

        var alert = Assert.IsType<MarkdownAlertBlock>(doc.Blocks[1]);
        Assert.Equal(MarkdownAlertKind.Warning, alert.Kind);
        Assert.Equal("Watch Out", alert.Title);
        Assert.Single(alert.Blocks);

        var list = Assert.IsType<MarkdownList>(doc.Blocks[2]);
        Assert.True(list.Ordered);
        Assert.Equal(3, list.StartIndex);
        Assert.Equal(2, list.Items.Count);

        var para = Assert.IsType<MarkdownParagraph>(doc.Blocks[3]);
        Assert.Contains(para.Inlines, i => i is MarkdownLink l && l.Destination == "https://wowui.dev" && l.Title == "WowUI Home");
        Assert.Contains(para.Inlines, i => i is MarkdownAutoLink a && a.Destination == "https://example.com/docs");
        Assert.Contains(para.Inlines, i => i is MarkdownFootnoteReference f && f.Label == "n1" && f.Index == 1);

        var fnDef = Assert.IsType<MarkdownFootnoteDefinition>(doc.Blocks[4]);
        Assert.Equal("n1", fnDef.Label);
        Assert.Equal(1, fnDef.Index);
        Assert.True(doc.Footnotes.ContainsKey("n1"));
    }

    [Fact]
    public void ObservableStringBuilder_RaisesIncrementalEvents_AndSupportsBatching()
    {
        var sb = new ObservableStringBuilder();
        var events = new List<ObservableStringBuilderChangedEventArgs>();
        var propChanges = new List<string?>();
        sb.Changed += (in ObservableStringBuilderChangedEventArgs e) => events.Add(e);
        sb.PropertyChanged += (_, e) => propChanges.Add(e.PropertyName);

        sb.Append("# Hello");
        sb.AppendLine();
        Assert.Equal(2, events.Count);
        Assert.Equal(0, events[0].StartIndex);
        Assert.Equal(7, events[0].Length);
        Assert.Equal(ObservableStringChangeKind.Append, events[0].ChangeKind);
        Assert.Equal(7, events[1].StartIndex);
        Assert.Equal(1, events[1].Length);

        using (sb.BeginBatch())
        {
            sb.Append("Chunk 1 ");
            sb.Append("Chunk 2");
        }
        Assert.Equal(3, events.Count);
        Assert.Equal("# Hello\nChunk 1 Chunk 2", events[2].NewString);
        Assert.Equal(8, events[2].StartIndex);
        Assert.Equal(15, events[2].Length);

        sb.Clear();
        Assert.Equal(4, events.Count);
        Assert.Equal(ObservableStringChangeKind.Clear, events[3].ChangeKind);
        Assert.Equal(0, sb.Length);
        Assert.Contains(nameof(ObservableStringBuilder.Length), propChanges);
        Assert.Contains(nameof(ObservableStringBuilder.Text), propChanges);
    }

    [Fact]
    public void StreamingParserAndRenderer_ReusePrefixBlocksAndArenaNodeIdsInPlace()
    {
        var arena = new NodeArena();
        var root = arena.CreateNode(ElementTag.Root, "Root");
        using var renderer = new MarkdownRenderer();
        var builder = new ObservableStringBuilder();
        renderer.MarkdownBuilder = builder;
        _ = renderer.Mount(arena, root);

        builder.Append("# Header\n\nFirst stable paragraph.\n\nSecond ");
        Assert.Equal(3, renderer.DocumentNode.Children.Count);

        var headerNode = renderer.DocumentNode.Children[0];
        var firstParaNode = renderer.DocumentNode.Children[1];
        var secondParaNode = renderer.DocumentNode.Children[2];
        var headerArenaId = headerNode.Control.NodeId;
        var firstParaArenaId = firstParaNode.Control.NodeId;
        var secondParaArenaId = secondParaNode.Control.NodeId;
        var firstParaUpdatesBefore = firstParaNode.UpdateCount;

        // Stream additional tokens into the trailing paragraph
        builder.Append("streaming paragraph.");

        Assert.True(renderer.Parser.ReusedPrefixBlockCount >= 2);
        Assert.Same(headerNode, renderer.DocumentNode.Children[0]);
        Assert.Same(firstParaNode, renderer.DocumentNode.Children[1]);
        Assert.Same(secondParaNode, renderer.DocumentNode.Children[2]);
        Assert.Equal(headerArenaId, renderer.DocumentNode.Children[0].Control.NodeId);
        Assert.Equal(firstParaArenaId, renderer.DocumentNode.Children[1].Control.NodeId);
        Assert.Equal(secondParaArenaId, renderer.DocumentNode.Children[2].Control.NodeId);
        Assert.Equal(firstParaUpdatesBefore, firstParaNode.UpdateCount);
        Assert.Equal("Second streaming paragraph.", arena.GetText(secondParaArenaId));

        renderer.Unmount(arena);
    }

    [Fact]
    public void NodeHooks_PerRendererAndGlobal_MatchLiveMarkdownAvaloniaPattern()
    {
        using var renderer = new MarkdownRenderer();
        Link? capturedLink = null;
        CodeBlock? capturedCodeBlock = null;

        var linkHook = renderer.NodeHooks.Register<LinkInlineNode>(
            afterUpdate: context =>
            {
                if (context.Result == NodeUpdateResult.Applied && context.Node.Inline is Link link)
                {
                    capturedLink = link;
                    link.Classes.Set("local-file", link.HRef is { IsAbsoluteUri: true, IsFile: true });
                }
            },
            cleanup: context => context.Node.Inline.Classes.Remove("local-file"));

        var codeHook = MarkdownNode.GlobalHooks.Register<CodeBlockNode>(
            initialize: context =>
            {
                capturedCodeBlock = context.Node.Control;
                context.Node.Control.Classes.Add("application-code");
            },
            cleanup: context => context.Node.Control.Classes.Remove("application-code"));

        try
        {
            renderer.Markdown = "Open [readme](file:///C:/docs/readme.md)\n\n```csharp\nvar x = 1;\n```";

            Assert.NotNull(capturedLink);
            Assert.True(capturedLink!.Classes.Contains("local-file"));
            Assert.NotNull(capturedCodeBlock);
            Assert.True(capturedCodeBlock!.Classes.Contains("application-code"));
        }
        finally
        {
            linkHook.Dispose();
            codeHook.Dispose();
        }

        Assert.False(capturedLink!.Classes.Contains("local-file"));
        Assert.False(capturedCodeBlock!.Classes.Contains("application-code"));
    }

    [Fact]
    public void CustomNodeRegistration_AndUnregisterBuiltIn_WorksWithoutIndexCorruption()
    {
        try
        {
            MarkdownNode.Edit(b => b
                .Register<MentionInlineNode>()
                .Unregister<HtmlBlockNode>());

            using var renderer = new MarkdownRenderer
            {
                ConfigurePipeline = b => b.AddInlineParser((string text, int index, int end, int baseOffset, out MarkdownInline? inline, out int nextIndex) =>
                {
                    inline = null;
                    nextIndex = index;
                    if (text[index] != '@' || index + 1 >= end || !char.IsLetter(text[index + 1])) return false;
                    var p = index + 1;
                    while (p < end && (char.IsLetterOrDigit(text[p]) || text[p] == '_')) p++;
                    inline = new CustomMentionInline(text[(index + 1)..p]) { Span = new MarkdownSourceSpan(baseOffset + index, p - index) };
                    nextIndex = p;
                    return true;
                })
            };

            var sb = new ObservableStringBuilder();
            renderer.MarkdownBuilder = sb;
            sb.Append("# Hi\n\n<div>skipped html</div>\n\nPing @alice");
            Assert.Equal(2, renderer.DocumentNode.Children.Count); // Heading + Paragraph (HtmlBlock skipped cleanly)

            // Trigger a second incremental update with unregistered HtmlBlock still in the middle
            sb.Append(" and @bob");
            Assert.Equal(2, renderer.DocumentNode.Children.Count);
            var para = Assert.IsType<ParagraphBlockNode>(renderer.DocumentNode.Children[1]);
            Assert.Equal("Ping @alice and @bob", para.Control.Text);

            // Verify custom MarkdownTextProjector off-screen projection
            var projection = new MentionTextProjector().ProjectDocument(renderer.Document);
            Assert.Contains("@alice", projection.FullText, StringComparison.Ordinal);
            Assert.Contains("@bob", projection.FullText, StringComparison.Ordinal);
        }
        finally
        {
            MarkdownNode.Edit(static b => b.ResetDefaults());
        }
    }

    [Fact]
    public void TextSearch_HighlightStyles_AndRetentionAcrossStreamingUpdates()
    {
        using var renderer = new MarkdownRenderer();
        var highlightStyles = new TextHighlightStyles();
        highlightStyles.Set(
            MarkdownRenderer.DefaultTextSearchHighlightName,
            new TextHighlightStyle
            {
                Background = new ColorRgba(255, 193, 7, 96),
                Foreground = new ColorRgba(0, 0, 0, 255),
                CornerRadius = 2f,
                Padding = EdgeInsets.Symmetric(0f, 1f)
            });
        highlightStyles.Set(
            "todo",
            new TextHighlightStyle
            {
                Background = new ColorRgba(255, 80, 80, 120),
                Underline = true
            });

        MarkdownTextBlock.SetHighlightStyles(renderer, highlightStyles);
        Assert.Same(highlightStyles, MarkdownTextBlock.GetHighlightStyles(renderer));

        var builder = new ObservableStringBuilder();
        renderer.MarkdownBuilder = builder;
        builder.Append("LiveMarkdown can render fast. Re-rendering is incremental.");

        // WholeWord search before mounting!
        var matches = renderer.ApplyTextSearch("render", TextSearchOptions.WholeWord, priority: 0);
        var match = Assert.Single(matches);
        Assert.Equal("render", match.Block.Text.Substring(match.Range.Start, match.Range.Length));

        // Verify built TextSpanRuns apply highlight style background
        var style = match.Block.BuildTextParagraphStyle(MarkdownTheme.Light);
        Assert.NotNull(style.Spans);
        Assert.Contains(style.Spans!, s => s.Text == "render" && s.BackgroundRgba == new ColorRgba(255, 193, 7, 96).Packed);

        // Stream another paragraph containing whole word 'render' — active search retains automatically!
        builder.Append("\n\nAnother render target.");
        var textBlocks = renderer.EnumerateTextBlocks().ToList();
        Assert.Equal(2, textBlocks.Count);
        Assert.Single(textBlocks[1].ActiveHighlights);

        // Custom TextSearchMatcher overload
        var todoMatches = renderer.ApplyTextSearch(
            static (_, text) =>
            {
                var idx = text.IndexOf("target", StringComparison.Ordinal);
                return idx >= 0 ? [new TextHighlightRange(idx, 6)] : [];
            },
            highlightName: "todo",
            priority: 1);
        Assert.Single(todoMatches);

        renderer.ClearTextSearch("todo");
        Assert.Empty(textBlocks[1].ActiveHighlights);
    }

    [Fact]
    public void Selection_Copy_HiddenBlockExclusion_AndKeyboardShortcuts()
    {
        var arena = new NodeArena();
        var root = arena.CreateNode(ElementTag.Root, "Root");
        var clipboard = new InMemoryClipboard();
        using var renderer = new MarkdownRenderer { Clipboard = clipboard };
        renderer.Markdown = "# Title\n\nVisible body.\n\nHidden body.";
        _ = renderer.Mount(arena, root);

        var blocks = renderer.EnumerateTextBlocks().ToList();
        Assert.Equal(3, blocks.Count);

        // Hide third paragraph
        renderer.DocumentNode.Children[2].Control.IsVisible = false;

        renderer.SelectAll();
        Assert.True(renderer.CanCopy);
        Assert.Equal("Title\nVisible body.", renderer.SelectedText);

        // Simulate Ctrl+C routed key event
        var keyEvent = new RoutedEvent(EventKind.KeyDown, renderer.RootNode)
        {
            KeyCode = 0x43,
            Modifiers = KeyModifiers.Control
        };
        arena.DispatchEvent(keyEvent);
        Assert.True(clipboard.TryGetText(out var copied));
        Assert.Equal("Title\nVisible body.", copied);

        renderer.ClearSelection();
        Assert.False(renderer.CanCopy);
        Assert.Equal(string.Empty, renderer.SelectedText);
        renderer.Unmount(arena);
    }

    [Fact]
    public void StreamingReveal_CharacterAndLineModes_AdvanceDeterministicallyAndFinishOnSelect()
    {
        using var renderer = new MarkdownRenderer
        {
            StreamingRevealMode = StreamingRevealMode.Character,
            StreamingRevealDuration = TimeSpan.FromMilliseconds(200),
            StreamingRevealRiseDuration = TimeSpan.FromMilliseconds(300),
            StreamingRevealOffset = 4.0
        };

        var builder = new ObservableStringBuilder("# Initial\n\n");
        renderer.MarkdownBuilder = builder;
        // Loading complete initial document shows immediately
        Assert.False(renderer.HasActiveStreamingReveal);

        // Streaming append starts reveal animation
        builder.Append("Hello streaming world!");
        Assert.True(renderer.HasActiveStreamingReveal);
        var para = renderer.EnumerateTextBlocks().Last();
        Assert.True(para.RevealVisibleLength >= 0 && para.RevealVisibleLength < para.Text.Length);
        Assert.True(para.TranslateY > 0f);

        // Advance partway
        Assert.True(renderer.AdvanceStreamingReveal(TimeSpan.FromMilliseconds(100)));
        Assert.True(para.RevealVisibleLength > 0);

        // Selecting text finishes reveal immediately
        renderer.SelectAll();
        Assert.Equal(-1, para.RevealVisibleLength);
        Assert.Equal(0f, para.TranslateY);
        Assert.Equal(1f, para.Opacity);
    }

    [Fact]
    public void SyntaxHighlighting_HandlesEscapes_Themes_CustomThemeRegistration_AndCodeBlockCopy()
    {
        var spans = SyntaxHighlighting.Highlight("csharp", "var s = \"hello \\\"world\\\"\"; // comment");
        Assert.Contains(spans, t => t.Kind == SyntaxTokenKind.StringLiteral && t.Text == "\"hello \\\"world\\\"\"");
        Assert.Contains(spans, t => t.Kind == SyntaxTokenKind.Comment);

        var lines = SyntaxHighlighting.HighlightLines("csharp", "/* line 1\nline 2 */\npublic class Foo {}");
        Assert.Equal(3, lines.Count);
        Assert.All(lines[1].Tokens.Where(t => t.Kind != SyntaxTokenKind.Whitespace), t => Assert.Equal(SyntaxTokenKind.Comment, t.Kind));
        Assert.Contains(lines[2].Tokens, t => t.Kind == SyntaxTokenKind.Type && t.Text == "Foo");

        // Custom theme registration + built-in collision guard
        const string customName = "WowUI.TestCustomTheme";
        var customTheme = SyntaxHighlighting.GetTheme(CodeBlockThemeName.Dracula) with { Name = customName };
        SyntaxHighlighting.RegisterCustomTheme(customName, customTheme);
        try
        {
            Assert.Same(customTheme, SyntaxHighlighting.ResolveTheme(CodeBlockThemeName.DarkPlus, customName));
            Assert.Throws<ArgumentException>(() => SyntaxHighlighting.RegisterCustomTheme("DarkPlus", customTheme));

            var clipboard = new InMemoryClipboard();
            using var renderer = new MarkdownRenderer
            {
                Clipboard = clipboard,
                CodeBlockColorTheme = CodeBlockThemeName.SolarizedDark,
                CodeBlockCustomColorTheme = customName,
                Markdown = "```rust\nfn main() {}\n```"
            };

            var codeNode = Assert.IsType<CodeBlockNode>(Assert.Single(renderer.DocumentNode.Children));
            Assert.Same(customTheme, codeNode.Control.ActiveTheme);

            // Intercept CopyingToClipboard once with Handled = true
            var intercepted = false;
            renderer.CopyingToClipboard += (_, e) =>
            {
                intercepted = true;
                e.Handled = true;
            };
            Assert.True(codeNode.Control.Copy());
            Assert.True(intercepted);
            Assert.False(clipboard.TryGetText(out _)); // Default clipboard write suppressed!
        }
        finally
        {
            SyntaxHighlighting.UnregisterCustomTheme(customName);
        }
    }

    [Fact]
    public async Task AsyncImageLoader_LoadsSvgDataUri_LocalBmpFile_CustomScheme_AndCaches()
    {
        // 1. Inline SVG data URI
        const string svg = "<svg xmlns=\"http://www.w3.org/2000/svg\" viewBox=\"0 0 24 24\"><path d=\"M2 2 L22 22\" stroke=\"#000\" /></svg>";
        var svgDataUri = "data:image/svg+xml;base64," + Convert.ToBase64String(Encoding.UTF8.GetBytes(svg));

        var ramCache = new RamBasedAsyncImageLoaderCache(1024 * 1024);
        var customFetches = 0;
        var loader = new MarkdownAsyncImageLoader(cache: ramCache);
        loader.RegisterHandler(new DelegateAsyncImageLoaderHandler("wowui", (_, _) =>
        {
            Interlocked.Increment(ref customFetches);
            return ValueTask.FromResult<ReadOnlyMemory<byte>?>(Encoding.UTF8.GetBytes(svg));
        }));

        var svgResult = await loader.LoadImageAsync(svgDataUri);
        Assert.NotNull(svgResult);
        Assert.True(svgResult!.IsSvg);
        Assert.Equal(24f, svgResult.IntrinsicWidth);

        // 2. Custom scheme cached in RAM across calls
        var firstCustom = await loader.LoadImageAsync("wowui://icons/star.svg");
        var secondCustom = await loader.LoadImageAsync("wowui://icons/star.svg");
        Assert.NotNull(firstCustom);
        Assert.NotNull(secondCustom);
        Assert.Equal(1, customFetches);
        Assert.Equal(1, ramCache.Count);

        // 3. Relative file resolution via ImageBasePath using a minimal valid 1x1 24-bit BMP
        var tempDir = Path.Combine(Path.GetTempPath(), "wowui_md_img_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        try
        {
            var bmpPath = Path.Combine(tempDir, "pixel.bmp");
            await File.WriteAllBytesAsync(bmpPath, CreateMinimal1x1Bmp());

            var fileResult = await loader.LoadImageAsync("pixel.bmp", basePath: tempDir);
            Assert.NotNull(fileResult);
            Assert.False(fileResult!.IsSvg);
            Assert.NotNull(fileResult.Bitmap);
            Assert.Equal(1, fileResult.Bitmap!.Width);
            Assert.Equal(1, fileResult.Bitmap.Height);
        }
        finally
        {
            try { Directory.Delete(tempDir, recursive: true); } catch { /* ignore */ }
        }
    }

    [Fact]
    public void MathAndMermaidNodes_ParseAndMountNativeGpuGeometry()
    {
        // Verify LiveMarkdown.Avalonia registration API works cleanly & idempotently
        MarkdownNode.Register<MathInlineNode>();
        MarkdownNode.Register<MathBlockNode>();

        var arena = new NodeArena();
        var root = arena.CreateNode(ElementTag.Root, "Root");
        var backend = new HeadlessCountingBackend();
        var reactive = new ReactiveScheduler();
        var layout = new FlexLayoutEngine();
        var pipeline = new RenderFramePipeline(arena, reactive, layout, backend);

        using var renderer = new MarkdownRenderer();
        renderer.AttachRenderPipeline(pipeline);

        var clickedUrls = new List<string>();
        var commandUrls = new List<string>();
        renderer.LinkClick += (_, e) => clickedUrls.Add(e.RawHref);
        renderer.LinkCommand = new TestCommand(p =>
        {
            if (p is LinkClickedEventArgs args) commandUrls.Add(args.RawHref);
        });

        renderer.Markdown = """
            # Equation & Diagram

            Inline math $E = mc^2$ and Greek $\alpha + \beta \leq \gamma$ with [docs](https://wowui.dev).

            $$
            \frac{a + b}{\sqrt{x^2 + 1}}
            $$

            ```mermaid
            flowchart LR
              Client --> Gateway --> Service
            ```
            """;

        _ = renderer.Mount(arena, root);
        renderer.ApplyTheme(arena, ThemeEngine.Resolve(new ThemeConfig { Algorithms = [ThemeAlgorithm.Dark] }), new StyleSheetCache());
        var metrics = pipeline.TickFrame(root, 800f, 600f, 1f);

        Assert.True(backend.SubmitCount >= 1);
        Assert.Contains(backend.LastCommands, c => c.Kind == DisplayListCommandKind.DrawText);
        Assert.Contains(backend.LastCommands, c => c.Kind == DisplayListCommandKind.DrawPath);

        // Verify math formatting
        var para = Assert.IsType<ParagraphBlockNode>(renderer.DocumentNode.Children[1]);
        Assert.Contains("mc²", para.Control.Text, StringComparison.Ordinal);
        Assert.Contains("α + β ≤ γ", para.Control.Text, StringComparison.Ordinal);

        var mathBlock = Assert.IsType<MathBlockNode>(renderer.DocumentNode.Children[2]);
        Assert.Contains("√(x² + 1)", mathBlock.FormattedText, StringComparison.Ordinal);

        // Verify Mermaid diagram vector nodes
        var mermaid = Assert.IsType<MermaidBlockNode>(renderer.DocumentNode.Children[3]);
        Assert.NotNull(mermaid.Diagram);
        Assert.Equal(3, mermaid.Diagram!.NodeIds.Count);
        Assert.Equal(2, mermaid.Diagram.EdgeCount);
        Assert.NotNull(mermaid.Diagram.VectorSpec);

        // Verify link activation routes through LinkClick & LinkCommand
        var link = Assert.Single(para.Control.Links).Link;
        _ = renderer.ActivateLink(link);
        Assert.Equal(["https://wowui.dev"], clickedUrls);
        Assert.Equal(["https://wowui.dev"], commandUrls);

        // Verify RenderedTextProjection tracks live document version
        Assert.Equal(renderer.Document.SourceVersion, renderer.RenderedTextProjection.SourceVersion);
        Assert.Contains("Equation & Diagram", renderer.RenderedTextProjection.FullText, StringComparison.Ordinal);

        renderer.Unmount(arena);
        _ = metrics;
    }

    [Fact]
    public void HyperlinkRouting_SupportsOpeningHyperlink_ContextMenu_AndArenaClick()
    {
        var arena = new NodeArena();
        var root = arena.CreateNode(ElementTag.Root, "Root");
        using var renderer = new MarkdownRenderer();

        var openingUrls = new List<string>();
        var contextUrls = new List<string>();
        renderer.OpeningHyperlink += (_, e) =>
        {
            openingUrls.Add(e.RawHref);
            e.Handled = true;
        };
        renderer.LinkContextRequested += (_, e) =>
        {
            contextUrls.Add(e.RawHref);
            e.Handled = true;
        };

        renderer.Markdown = "Visit [WowUI](https://wowui.dev \"Framework\") now.";
        _ = renderer.Mount(arena, root);

        var para = Assert.IsType<ParagraphBlockNode>(Assert.Single(renderer.DocumentNode.Children));

        // Left-click via NodeArena routed event triggers OpeningHyperlink
        var leftClick = new RoutedEvent(EventKind.Click, para.Control.NodeId) { PointerButton = 0 };
        arena.DispatchEvent(leftClick);
        Assert.Equal(["https://wowui.dev"], openingUrls);

        // Right-click triggers LinkContextRequested
        var rightClick = new RoutedEvent(EventKind.Click, para.Control.NodeId) { PointerButton = 2 };
        arena.DispatchEvent(rightClick);
        Assert.Equal(["https://wowui.dev"], contextUrls);

        renderer.Unmount(arena);
    }

    [Fact]
    public async Task FileBasedImageCache_PersistsAndClearsEntries()
    {
        var cacheDir = Path.Combine(Path.GetTempPath(), "wowui_md_fcache_" + Guid.NewGuid().ToString("N"));
        try
        {
            var cache = new FileBasedAsyncImageLoaderCache(cacheDir);
            var fetches = 0;
            var loader = new MarkdownAsyncImageLoader(cache: cache);
            loader.RegisterHandler(new DelegateAsyncImageLoaderHandler("asset", (_, _) =>
            {
                Interlocked.Increment(ref fetches);
                return ValueTask.FromResult<ReadOnlyMemory<byte>?>(CreateMinimal1x1Bmp());
            }));

            var first = await loader.LoadImageAsync("asset://logo.bmp");
            Assert.NotNull(first);
            Assert.Equal(1, fetches);

            // Second loader sharing the same disk cache directory hits disk without re-fetching
            var secondLoader = new MarkdownAsyncImageLoader(cache: new FileBasedAsyncImageLoaderCache(cacheDir));
            secondLoader.RegisterHandler(new DelegateAsyncImageLoaderHandler("asset", (_, _) =>
            {
                Interlocked.Increment(ref fetches);
                return ValueTask.FromResult<ReadOnlyMemory<byte>?>(CreateMinimal1x1Bmp());
            }));

            var second = await secondLoader.LoadImageAsync("asset://logo.bmp");
            Assert.NotNull(second);
            Assert.Equal(1, fetches);

            await cache.ClearAsync();
            Assert.Empty(Directory.GetFiles(cacheDir, "*.cache"));
        }
        finally
        {
            try { Directory.Delete(cacheDir, recursive: true); } catch { /* ignore */ }
        }
    }

    [Fact]
    public void MarkdownEditor_SyncsBidirectionallyWithMarkdownRendererBuilder()
    {
        using var editor = new MarkdownEditor("# Initial");
        using var renderer = new MarkdownRenderer { MarkdownBuilder = editor.MarkdownBuilder };

        Assert.IsType<HeadingBlockNode>(Assert.Single(renderer.DocumentNode.Children));

        // Streaming via editor propagates to renderer automatically
        editor.AppendChunk("\n\nBody line");
        Assert.Equal(2, renderer.DocumentNode.Children.Count);

        // Streaming via builder propagates back to editor.Text & editor.Document
        editor.MarkdownBuilder.Append(" extended.");
        Assert.Contains("Body line extended.", editor.Text.Text, StringComparison.Ordinal);
        Assert.Contains("Body line extended.", renderer.RenderedTextProjection.FullText, StringComparison.Ordinal);
    }

    [Fact]
    public void StreamingRevealLineMode_AndPipelineToggles_BehaveAsConfigured()
    {
        using var renderer = new MarkdownRenderer
        {
            StreamingRevealMode = StreamingRevealMode.Line,
            StreamingRevealDuration = TimeSpan.FromMilliseconds(200),
            StreamingRevealRiseDuration = TimeSpan.FromMilliseconds(200),
            StreamingRevealOffset = 4.0,
            ConfigurePipeline = b => b.UseCommonMarkOnly()
        };

        var sb = new ObservableStringBuilder("Start\n\n");
        renderer.MarkdownBuilder = sb;
        sb.Append("~~not-strike~~ and $not-math$");

        // CommonMarkOnly disables strikethrough & math
        var para = Assert.IsType<ParagraphBlockNode>(renderer.DocumentNode.Children[1]);
        Assert.Contains("~~not-strike~~", para.Control.Text, StringComparison.Ordinal);
        Assert.Contains("$not-math$", para.Control.Text, StringComparison.Ordinal);

        // Line mode fades opacity from 0 -> 1 over duration
        Assert.True(renderer.HasActiveStreamingReveal);
        Assert.True(para.Control.Opacity < 1f);
        Assert.True(renderer.AdvanceStreamingReveal(TimeSpan.FromMilliseconds(250)));
        Assert.False(renderer.HasActiveStreamingReveal);
        Assert.Equal(1f, para.Control.Opacity);
        Assert.Equal(0f, para.Control.TranslateY);
    }

    [Fact]
    public void MermaidEngine_SupportsFlowchartShapes_Sequence_State_Pie_Zoom_Toggle_AndCopy()
    {
        // 1. Flowchart with shapes, dashed/thick arrows, and edge labels
        var flow = MermaidParser.Parse("""
            flowchart LR
              A[Start] -->|go| B{Valid?}
              B -.->|retry| C((Loop))
              B ==> D[(Database)]
            """);
        Assert.Equal(MermaidDiagramKind.Flowchart, flow.Kind);
        Assert.Equal(MermaidDirection.LeftRight, flow.Direction);
        Assert.Equal(4, flow.Nodes.Count);
        Assert.Equal(MermaidNodeShape.Diamond, flow.Nodes[1].Shape);
        Assert.Equal(MermaidNodeShape.Circle, flow.Nodes[2].Shape);
        Assert.Equal(MermaidNodeShape.Cylinder, flow.Nodes[3].Shape);
        Assert.Equal(3, flow.Edges.Count);
        Assert.True(flow.Edges[1].Dashed);
        Assert.True(flow.Edges[2].Thick);
        Assert.Equal("retry", flow.Edges[1].Label);

        var flowVec = MermaidVectorBuilder.Build(flow, MarkdownTheme.Dark, zoom: 1f);
        Assert.NotNull(flowVec.VectorSpec);
        Assert.True(flowVec.VectorSpec!.Layers.Length >= 4); // shapes + edges + thick edges + arrows
        Assert.Contains(flowVec.Labels, l => !l.IsEdgeLabel && l.Text == "Valid?");
        Assert.Contains(flowVec.Labels, l => l.IsEdgeLabel && l.Text == "retry");

        // 2. Sequence diagram with aliases, dashed return, and self-call
        var seq = MermaidParser.Parse("""
            sequenceDiagram
              participant C as Client
              actor S as Server
              C->>S: Request
              S->>S: Validate
              S-->>C: 200 OK
            """);
        Assert.Equal(MermaidDiagramKind.Sequence, seq.Kind);
        Assert.Equal(2, seq.Nodes.Count);
        Assert.Equal("Client", seq.Nodes[0].Label);
        Assert.Equal(3, seq.Edges.Count);
        Assert.True(seq.Edges[2].Dashed);
        var seqVec = MermaidVectorBuilder.Build(seq, MarkdownTheme.Light);
        Assert.NotNull(seqVec.VectorSpec);
        Assert.Contains(seqVec.Labels, l => l.IsEdgeLabel && l.Text == "Validate");

        // 3. State diagram
        var state = MermaidParser.Parse("""
            stateDiagram-v2
              state "Streaming Tokens" as Stream
              [*] --> Idle
              Idle --> Stream : send
              Stream --> [*]
            """);
        Assert.Equal(MermaidDiagramKind.State, state.Kind);
        Assert.Equal(3, state.Edges.Count);
        Assert.Contains(state.Nodes, n => n.Id == "Stream" && n.Label == "Streaming Tokens");

        // 4. Pie chart
        var pie = MermaidParser.Parse("""
            pie title Render Time
              "Layout" : 30
              "Paint" : 70
            """);
        Assert.Equal(MermaidDiagramKind.Pie, pie.Kind);
        Assert.Equal("Render Time", pie.Title);
        var pieVec = MermaidVectorBuilder.Build(pie, MarkdownTheme.Light);
        Assert.NotNull(pieVec.VectorSpec);
        Assert.Equal(2, pieVec.VectorSpec!.Layers.Length);
        Assert.Contains(pieVec.Labels, l => l.Text.Contains("70%", StringComparison.Ordinal));

        // 5. Mounted MermaidBlockNode interactive zoom, Diagram/Code toggle, and Copy
        var arena = new NodeArena();
        var root = arena.CreateNode(ElementTag.Root, "Root");
        var clipboard = new InMemoryClipboard();
        using var renderer = new MarkdownRenderer
        {
            Clipboard = clipboard,
            Markdown = "```mermaid\nflowchart TD\n  A[Client] --> B(Renderer)\n```"
        };
        _ = renderer.Mount(arena, root);

        var mermaidNode = Assert.IsType<MermaidBlockNode>(Assert.Single(renderer.DocumentNode.Children));
        var widthBefore = mermaidNode.Diagram!.DiagramWidth;
        mermaidNode.ZoomIn(0.5f);
        Assert.Equal(1.5f, mermaidNode.Zoom, precision: 3);
        Assert.True(mermaidNode.Diagram!.DiagramWidth > widthBefore);

        mermaidNode.ToggleViewMode();
        Assert.Equal(MermaidViewMode.Code, mermaidNode.ViewMode);
        mermaidNode.ToggleViewMode();
        Assert.Equal(MermaidViewMode.Diagram, mermaidNode.ViewMode);

        Assert.True(mermaidNode.Copy());
        Assert.True(mermaidNode.IsCopied);
        Assert.True(clipboard.TryGetText(out var copiedMermaid));
        Assert.Contains("flowchart TD", copiedMermaid, StringComparison.Ordinal);

        renderer.Unmount(arena);
    }

    [Fact]
    public void CodeBlock_LightDocumentPreservesDarkSyntaxForegroundAfterStyleResolution()
    {
        var arena = new NodeArena();
        var root = arena.CreateNode(ElementTag.Root, "Root");
        var backend = new HeadlessCountingBackend();
        var scheduler = new ReactiveScheduler();
        var pipeline = new RenderFramePipeline(arena, scheduler, new FlexLayoutEngine(), backend);
        using var renderer = new MarkdownRenderer
        {
            Markdown = "```csharp\nreturn 1;\n```"
        };
        renderer.AttachRenderPipeline(pipeline);
        _ = renderer.Mount(arena, root);
        renderer.ApplyTheme(arena, ThemeEngine.Resolve(new ThemeConfig()), new StyleSheetCache());

        var codeBlock = Assert.IsType<CodeBlockNode>(Assert.Single(renderer.DocumentNode.Children));
        var content = FindArenaNode(arena, codeBlock.Control.NodeId, "CodeBlockContent");
        Assert.False(content.IsNone);
        Assert.Equal(codeBlock.Control.ContentTextBlock.NodeId, content);
        Assert.Equal(0xFFD4D4D4u, codeBlock.Control.ActiveTheme.ForegroundRgba);

        StyleResolver.ResolveTree(arena, root);
        var rootInlineStyle = StyleResolver.GetInlineStyle(arena, codeBlock.Control.NodeId);
        Assert.NotNull(rootInlineStyle);
        Assert.Equal(0xFFD4D4D4u, rootInlineStyle!.Color.Value.Packed);
        Assert.Equal(0xFFD4D4D4u, arena.GetVisualStyle(codeBlock.Control.NodeId).TextColorRgba);
        var inlineStyle = StyleResolver.GetInlineStyle(arena, content);
        Assert.NotNull(inlineStyle);
        Assert.True(inlineStyle!.Color.HasValue);
        Assert.Equal(0xFFD4D4D4u, inlineStyle.Color.Value.Packed);
        var paragraphStyle = pipeline.GetNodeTextStyle(content);
        Assert.NotNull(paragraphStyle);
        Assert.NotNull(paragraphStyle!.Spans);
        Assert.Contains(paragraphStyle.Spans!, run => run.ColorRgba == 0xFFD4D4D4u);

        renderer.CodeBlockColorTheme = CodeBlockThemeName.LightPlus;
        var lightParagraphStyle = pipeline.GetNodeTextStyle(content);
        Assert.NotNull(lightParagraphStyle);
        Assert.NotNull(lightParagraphStyle!.Spans);
        Assert.Contains(
            lightParagraphStyle.Spans!,
            run => run.ColorRgba == SyntaxHighlighting.GetTheme(CodeBlockThemeName.LightPlus).ForegroundRgba);

        renderer.Unmount(arena);
    }

    [Fact]
    public void MermaidRendering_ParitiesSourceFallbackAndRendersClassAndErGeometry()
    {
        var classDiagram = MermaidParser.Parse("""
            classDiagram
              direction LR
              class Animal {
                +String name
                +makeSound()
              }
              class Dog
              Animal <|-- Dog : inherits
            """);
        Assert.Equal(MermaidDiagramKind.Class, classDiagram.Kind);
        Assert.Equal(MermaidDirection.LeftRight, classDiagram.Direction);
        Assert.Equal(2, classDiagram.Nodes.Count);
        Assert.Contains("+String name", classDiagram.Nodes[0].Details);
        Assert.Single(classDiagram.Edges);
        Assert.Equal("inherits", classDiagram.Edges[0].Label);

        var classVector = MermaidVectorBuilder.Build(classDiagram, MarkdownTheme.Light);
        Assert.NotNull(classVector.VectorSpec);
        Assert.True(classVector.DiagramHeight > 80f);
        Assert.Contains(classVector.Labels, label => label.Text.Contains("+makeSound()", StringComparison.Ordinal));
        Assert.Contains(classVector.Labels, label => label.IsEdgeLabel && label.Text == "inherits");

        var erDiagram = MermaidParser.Parse("""
            erDiagram
              CUSTOMER ||--o{ ORDER : places
              CUSTOMER {
                string name PK
              }
              ORDER {
                int id PK
              }
            """);
        Assert.Equal(MermaidDiagramKind.Er, erDiagram.Kind);
        Assert.Equal(2, erDiagram.Nodes.Count);
        Assert.Contains("string name PK", erDiagram.Nodes[0].Details);
        Assert.Equal("places", Assert.Single(erDiagram.Edges).Label);
        var erVector = MermaidVectorBuilder.Build(erDiagram, MarkdownTheme.Dark);
        Assert.NotNull(erVector.VectorSpec);
        Assert.True(erVector.VectorSpec!.Layers.Length >= 2);

        var arena = new NodeArena();
        var root = arena.CreateNode(ElementTag.Root, "Root");
        var backend = new HeadlessCountingBackend();
        var scheduler = new ReactiveScheduler();
        var pipeline = new RenderFramePipeline(arena, scheduler, new FlexLayoutEngine(), backend);
        using var renderer = new MarkdownRenderer
        {
            Markdown = "```mermaid\n" + classDiagramText() + "\n```"
        };
        renderer.AttachRenderPipeline(pipeline);
        _ = renderer.Mount(arena, root);
        renderer.ApplyTheme(arena, ThemeEngine.Resolve(new ThemeConfig()), new StyleSheetCache());
        _ = pipeline.TickFrame(root, 900f, 600f, 1f);

        var mermaidNode = Assert.IsType<MermaidBlockNode>(Assert.Single(renderer.DocumentNode.Children));
        var stage = FindArenaNode(arena, mermaidNode.Control.NodeId, "MermaidStage");
        var sourceWrap = FindArenaNode(arena, mermaidNode.Control.NodeId, "MermaidSourceWrap");
        Assert.Equal(LayoutDisplayMode.Flex, LayoutStyleTable.GetStyle(arena, stage).Display);
        Assert.Equal(LayoutDisplayMode.None, LayoutStyleTable.GetStyle(arena, sourceWrap).Display);
        Assert.DoesNotContain("classDiagram", renderer.RenderedTextProjection.FullText, StringComparison.Ordinal);
        Assert.Contains(backend.LastCommands, command => command.Kind == DisplayListCommandKind.DrawPath);

        mermaidNode.ToggleViewMode();
        Assert.Equal(MermaidViewMode.Code, mermaidNode.ViewMode);
        Assert.Equal(LayoutDisplayMode.None, LayoutStyleTable.GetStyle(arena, stage).Display);
        Assert.Equal(LayoutDisplayMode.Flex, LayoutStyleTable.GetStyle(arena, sourceWrap).Display);
        Assert.Contains("classDiagram", renderer.RenderedTextProjection.FullText, StringComparison.Ordinal);

        renderer.Unmount(arena);

        static string classDiagramText() => "classDiagram\n  class A\n  class B\n  A --> B";
    }

    [Fact]
    public void MermaidFlowchart_DirectivesApplySubgraphNodeAndEdgeStyles()
    {
        var diagram = MermaidParser.Parse("""
            flowchart LR
              subgraph api[API]
                A[Start] --> B[End]
              end
              classDef hot fill:#ff0000,stroke:#000000,stroke-width:3px
              class B hot
              style A fill:#00ff00,stroke:#0000ff
              linkStyle 0 stroke:#ff00ff,stroke-width:4px
            """);

        Assert.Equal(MermaidDiagramKind.Flowchart, diagram.Kind);
        var subgraph = Assert.Single(diagram.Subgraphs);
        Assert.Equal("API", subgraph.Label);
        Assert.Contains("A", subgraph.NodeIds);
        Assert.Contains("B", subgraph.NodeIds);
        Assert.Equal(0xFF00FF00u, Assert.Single(diagram.Nodes, node => node.Id == "A").Style!.FillRgba);
        Assert.Equal(0xFFFF0000u, Assert.Single(diagram.Nodes, node => node.Id == "B").Style!.FillRgba);
        Assert.Equal(0xFFFF00FFu, Assert.Single(diagram.Edges).Style!.StrokeRgba);
        Assert.Equal(4f, diagram.Edges[0].Style!.StrokeWidth);

        var vector = MermaidVectorBuilder.Build(diagram, MarkdownTheme.Light);
        Assert.Contains(vector.VectorSpec!.Layers, layer =>
            layer.StrokeRgba == 0xFFFF00FFu && MathF.Abs(layer.StrokeWidth - 4f) < 0.001f);
        Assert.Contains(vector.VectorSpec.Layers, layer => layer.FillRgba == MarkdownTheme.Light.QuoteBackground.Packed);
    }

    [Fact]
    public void MermaidStreamingFence_KeepsSourceVisibleUntilClosed()
    {
        using var renderer = new MarkdownRenderer
        {
            Markdown = "```mermaid\nflowchart TD\n  A --> B"
        };

        var mermaidNode = Assert.IsType<MermaidBlockNode>(Assert.Single(renderer.DocumentNode.Children));
        Assert.False(mermaidNode.IsClosed);
        Assert.Contains(renderer.EnumerateTextBlocks(), block => block.IsVisible && block.Text.Contains("flowchart TD", StringComparison.Ordinal));

        var arena = new NodeArena();
        var root = arena.CreateNode(ElementTag.Root, "Root");
        _ = renderer.Mount(arena, root);
        var stage = FindArenaNode(arena, mermaidNode.Control.NodeId, "MermaidStage");
        var sourceWrap = FindArenaNode(arena, mermaidNode.Control.NodeId, "MermaidSourceWrap");
        Assert.Equal(LayoutDisplayMode.None, LayoutStyleTable.GetStyle(arena, stage).Display);
        Assert.Equal(LayoutDisplayMode.Flex, LayoutStyleTable.GetStyle(arena, sourceWrap).Display);
        renderer.Unmount(arena);
    }

    [Fact]
    public void StyleResolverResolveTree_PreservesLiveMarkdownLayoutsGeometricBulletsAndNoRichTextOverlap()
    {
        var arena = new NodeArena();
        var root = arena.CreateNode(ElementTag.Root, "Root");
        var backend = new HeadlessCountingBackend();
        var scheduler = new ReactiveScheduler();
        var layout = new FlexLayoutEngine();
        var pipeline = new RenderFramePipeline(arena, scheduler, layout, backend);

        using var renderer = new MarkdownRenderer
        {
            Markdown = """
                我先确认当前 SSH 会话和部署目录结构，再读取各目录中的部署说明与脚本清单，核对系统版本、现有服务和依赖后按说明执行。说明确认了：PolarDB-X 服务端口是 `4886`，Docker 离线安装由 `deploy/deploy.sh` 启动，建表脚本带 `DROP TABLE IF EXISTS`。SQL 执行顺序为 `2_createdb.sql`、`3_*_mysql.sql`、`4_*_init.sql`、`3_*_mysql_update.sql`、`4_dldb_init_update.sql` 和 `5_translation_upsert.sql`，两个 `4_ed_com_*.sql` 同样执行。

                我现在开始写入目录并安装 `/opt/polardbx_engine` 与 `/deeplogic-polardbx-engine`，配置 `/etc/systemd/system` 与 `/etc/nginx/conf.d`。

                ```ini
                ExecStart=/bin/sh -c 'exec mysqld_safe'
                ExecStop=/bin/sh -c 'exec mysqladmin shutdown'
                ```

                > Quoted hint with `TMOUT=180`

                > [!TIP] Verified
                > All services healthy.

                - First bullet item with `HTTP 200`
                - Second bullet item

                1. First ordered item
                2. Second ordered item

                - [x] Done task

                | Service | Status |
                | --- | --- |
                | nginx | active |
                """
        };
        renderer.AttachRenderPipeline(pipeline);
        _ = renderer.Mount(arena, root);
        var darkTheme = ThemeEngine.Resolve(new ThemeConfig { Algorithms = [ThemeAlgorithm.Dark] });
        renderer.ApplyTheme(arena, in darkTheme, new StyleSheetCache());

        // Simulate global stylesheet registration + full StyleResolver.ResolveTree (must not wipe LiveMarkdown styles!)
        var globalSheet = new StyleSheetBuilder(scopeId: 0);
        globalSheet.Rule(".unrelated-host-rule").Padding(2f);
        var sheet = globalSheet.Build();
        StyleResolver.AddGlobalStyleSheet(arena, sheet);
        try
        {
            StyleResolver.ResolveTree(arena, root);
            _ = pipeline.TickFrame(root, 440f, 1600f, 1f);

            // 1. Consecutive top-level blocks must maintain positive vertical gap with zero overlap
            var doc = renderer.RootNode;
            var blockBoxes = new List<LayoutRect>();
            for (var c = arena.GetTopology(doc).FirstChild; !c.IsNone; c = arena.GetTopology(c).NextSibling)
            {
                blockBoxes.Add(arena.GetBoxModel(c).BorderBox);
            }
            Assert.True(blockBoxes.Count >= 8, $"Expected >=8 top-level blocks, got {blockBoxes.Count}.");
            Assert.True(blockBoxes[0].Height > 120f, $"Long CJK + inline-code paragraph must expand vertically via INodeTextMeasurer (height={blockBoxes[0].Height:0.##}).");
            for (var i = 1; i < blockBoxes.Count; i++)
            {
                var gap = blockBoxes[i].Y - (blockBoxes[i - 1].Y + blockBoxes[i - 1].Height);
                Assert.True(gap >= 8f, $"Markdown block {i} overlapped or collapsed against block {i - 1} (gap={gap:0.##}).");
            }

            // 2. Code block preserves border, radius, and horizontal header
            var codeBlock = FindArenaNode(arena, doc, "CodeBlock");
            Assert.False(codeBlock.IsNone);
            Assert.Equal(1f, arena.GetLayoutSpec(codeBlock).Border.Top, precision: 2);
            Assert.True(arena.GetVisualStyle(codeBlock).BorderRadius > 0f);
            var codeHeader = FindArenaNode(arena, codeBlock, "CodeBlockHeader");
            Assert.True(arena.GetLayoutSpec(codeHeader).IsFlexRow);
            var langBox = arena.GetBoxModel(FindArenaNode(arena, codeHeader, "CodeBlockLang")).BorderBox;
            var copyBox = arena.GetBoxModel(FindArenaNode(arena, codeHeader, "CodeBlockCopyButton")).BorderBox;
            Assert.True(copyBox.X > langBox.X + langBox.Width, "Copy button must sit to the right of language label.");
            Assert.True(MathF.Abs(copyBox.Y - langBox.Y) < 8f, "Language label and Copy button must align on one row.");

            // 3. Blockquote and Alert preserve horizontal bar layout
            var quote = FindArenaNode(arena, doc, "BlockQuote");
            Assert.True(arena.GetLayoutSpec(quote).IsFlexRow);
            var quoteBar = FindArenaNode(arena, quote, "QuoteBar");
            Assert.True(arena.GetBoxModel(quoteBar).BorderBox.Height > 10f);

            var alert = FindArenaNode(arena, doc, "AlertBlock");
            Assert.True(arena.GetLayoutSpec(alert).IsFlexRow);
            var alertBar = FindArenaNode(arena, alert, "AlertBar");
            Assert.True(arena.GetBoxModel(alertBar).BorderBox.Height > 10f);

            // 4. Unordered list item keeps API Marker == "•" while rendering a crisp centered circular dot
            var unorderedList = Assert.IsType<ListBlockNode>(renderer.DocumentNode.Children[5]);
            var firstBulletItem = Assert.IsType<ListItemBlockNode>(unorderedList.Children[0]);
            Assert.Equal("•", firstBulletItem.Marker);
            Assert.True(arena.GetLayoutSpec(firstBulletItem.Control.NodeId).IsFlexRow);
            var bulletNode = FindArenaNode(arena, firstBulletItem.Control.NodeId, "ListMarker");
            var contentNode = FindArenaNode(arena, firstBulletItem.Control.NodeId, "ListItemContent");
            var bulletBox = arena.GetBoxModel(bulletNode).BorderBox;
            var contentBox = arena.GetBoxModel(contentNode).BorderBox;
            Assert.Equal(string.Empty, arena.GetText(bulletNode));
            Assert.True(bulletBox.Width >= 5f, $"Bullet circle width must be >= 5px (actual={bulletBox.Width}).");
            Assert.Equal(bulletBox.Width, bulletBox.Height, precision: 2);
            Assert.True(arena.GetVisualStyle(bulletNode).BorderRadius >= 2.5f);
            Assert.True(contentBox.X >= bulletBox.X + bulletBox.Width);
            var bulletCenterY = bulletBox.Y + bulletBox.Height * 0.5f;
            var line1CenterY = contentBox.Y + (renderer.Theme.BaseFontSize * renderer.Theme.BaseLineHeight * 0.5f);
            Assert.True(MathF.Abs(bulletCenterY - line1CenterY) <= 2.5f,
                $"Bullet circle center ({bulletCenterY:0.##}) must align vertically with first line center ({line1CenterY:0.##}).");

            // 5. Ordered and task lists preserve text markers and horizontal alignment
            var orderedList = Assert.IsType<ListBlockNode>(renderer.DocumentNode.Children[6]);
            var orderedItem = Assert.IsType<ListItemBlockNode>(orderedList.Children[0]);
            Assert.Equal("1.", orderedItem.Marker);
            Assert.Equal("1.", arena.GetText(FindArenaNode(arena, orderedItem.Control.NodeId, "ListMarker")));
            Assert.True(arena.GetLayoutSpec(orderedItem.Control.NodeId).IsFlexRow);

            var taskList = Assert.IsType<ListBlockNode>(renderer.DocumentNode.Children[7]);
            var taskItem = Assert.IsType<ListItemBlockNode>(taskList.Children[0]);
            Assert.Equal("☑", taskItem.Marker);
            Assert.Equal("☑", arena.GetText(FindArenaNode(arena, taskItem.Control.NodeId, "ListMarker")));

            // 6. Table preserves border and horizontal rows
            var table = FindArenaNode(arena, doc, "Table");
            Assert.Equal(1f, arena.GetLayoutSpec(table).Border.Top, precision: 2);
            var tableRow = FindArenaNode(arena, table, "TableRow");
            Assert.True(arena.GetLayoutSpec(tableRow).IsFlexRow);
        }
        finally
        {
            StyleResolver.RemoveGlobalStyleSheet(arena, sheet);
        }

        renderer.Unmount(arena);
    }

    private static NodeId FindArenaNode(NodeArena arena, NodeId parent, string debugName)
    {
        var child = arena.GetTopology(parent).FirstChild;
        while (!child.IsNone)
        {
            if (string.Equals(arena.GetDebugName(child), debugName, StringComparison.Ordinal)) return child;
            var nested = FindArenaNode(arena, child, debugName);
            if (!nested.IsNone) return nested;
            child = arena.GetTopology(child).NextSibling;
        }
        return NodeId.None;
    }

    private static byte[] CreateMinimal1x1Bmp()
    {
        // Valid 58-byte 24-bit uncompressed 1x1 BMP (single red pixel)
        var bmp = new byte[58];
        bmp[0] = (byte)'B'; bmp[1] = (byte)'M';
        bmp[2] = 58; // file size
        bmp[10] = 54; // pixel data offset
        bmp[14] = 40; // BITMAPINFOHEADER size
        bmp[18] = 1;  // width = 1
        bmp[22] = 1;  // height = 1
        bmp[26] = 1;  // planes = 1
        bmp[28] = 24; // bpp = 24
        bmp[34] = 4;  // image size (1 row padded to 4 bytes)
        bmp[54] = 0x00; bmp[55] = 0x00; bmp[56] = 0xFF; bmp[57] = 0x00;
        return bmp;
    }
}
