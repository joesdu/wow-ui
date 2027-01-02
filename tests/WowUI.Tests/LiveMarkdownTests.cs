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
        public List<DisplayListCommand> LastCommands { get; } = [];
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
            var bulletCenterY = bulletBox.Y + (bulletBox.Height * 0.5f);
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

    private sealed class ManualTimeProvider : TimeProvider
    {
        private long _ticks;
        public override long TimestampFrequency => TimeSpan.TicksPerSecond;
        public override long GetTimestamp() => _ticks;
        public void Advance(TimeSpan delta) => _ticks += delta.Ticks;
    }

    [Fact]
    public void ZeroBoilerplateAmbientIntegration_DiscoversPipelineClipboardAndThemeWithoutManualWiring()
    {
        var arena = new NodeArena();
        var root = arena.CreateNode(ElementTag.Root, "Root");
        var backend = new HeadlessCountingBackend();
        var scheduler = new ReactiveScheduler();
        var pipeline = new RenderFramePipeline(arena, scheduler, new FlexLayoutEngine(), backend);
        var ambientClipboard = new InMemoryClipboard();
        using var inputScope = InputServicesAmbient.Register(arena, clipboard: ambientClipboard, textMeasurer: EstimatedTextMeasurer.Instance);
        var darkTheme = ThemeEngine.Resolve(new ThemeConfig { Algorithms = [ThemeAlgorithm.Dark] });
        ThemeAmbient.Publish(arena, in darkTheme, new StyleSheetCache());

        // No AttachRenderPipeline, no ApplyTheme, no Clipboard property set!
        using var renderer = new MarkdownRenderer
        {
            Class = "chat-bubble custom-md",
            AutoCodeBlockTheme = true,
            Markdown = "# Ambient\n\nParagraph with **bold** and `chip`.\n\n```csharp\nvar k = 7;\n```\n\n```mermaid\nflowchart LR\n  A --> B\n```"
        };
        _ = renderer.Mount(arena, root);
        _ = pipeline.TickFrame(root, 640f, 480f, 1f);

        Assert.True(renderer.Theme.IsDark);
        Assert.True(renderer.DocumentNode.Control.Classes.Contains("chat-bubble"));
        Assert.True(renderer.DocumentNode.Control.Classes.Contains("custom-md"));

        // Mermaid diagram initialized before Mount must rebuild its vector fill for dark ThemeAmbient!
        var darkMermaid = Assert.IsType<MermaidBlockNode>(renderer.DocumentNode.Children[3]);
        Assert.Contains(darkMermaid.Diagram!.VectorSpec!.Layers, l => l.FillRgba == new ColorRgba(33, 41, 54, 255).Packed);

        // Ambient pipeline attached rich spans automatically
        var para = Assert.IsType<ParagraphBlockNode>(renderer.DocumentNode.Children[1]);
        var paraStyle = pipeline.GetNodeTextStyle(para.Control.NodeId);
        Assert.NotNull(paraStyle);
        Assert.NotNull(paraStyle!.Spans);
        Assert.Contains(paraStyle.Spans!, s => s.Text == "bold" && s.FontWeight >= 700);
        Assert.Contains(paraStyle.Spans!, s => s.Text == "chip" && s.BackgroundRgba != 0u);

        // AutoCodeBlockTheme matched dark theme (GitHubDark) and Copy button uses ambient clipboard
        var codeNode = Assert.IsType<CodeBlockNode>(renderer.DocumentNode.Children[2]);
        Assert.Equal("GitHubDark", codeNode.Control.ActiveTheme.Name);
        var copyBtn = FindArenaNode(arena, codeNode.Control.NodeId, "CodeBlockCopyButton");
        var copyLabel = FindArenaNode(arena, copyBtn, "CodeBlockCopyLabel");
        arena.DispatchEvent(new RoutedEvent(EventKind.Click, copyBtn));
        Assert.True(codeNode.Control.IsCopied);
        Assert.Equal("Copied", arena.GetText(copyLabel));
        Assert.True(ambientClipboard.TryGetText(out var copiedCode));
        Assert.Equal("var k = 7;", copiedCode);

        // Streaming new code resets stale IsCopied state back to "Copy"
        renderer.AppendMarkdown("\n// more");
        renderer.Markdown = "# Ambient\n\nParagraph with **bold** and `chip`.\n\n```csharp\nvar k = 8;\n```";
        codeNode = Assert.IsType<CodeBlockNode>(renderer.DocumentNode.Children[2]);
        Assert.False(codeNode.Control.IsCopied);
        Assert.Equal("Copy", arena.GetText(FindArenaNode(arena, codeNode.Control.NodeId, "CodeBlockCopyLabel")));

        // SelectAll + Copy uses ambient clipboard automatically
        renderer.SelectAll();
        Assert.True(renderer.Copy());
        Assert.True(ambientClipboard.TryGetText(out var allText));
        Assert.Contains("Paragraph with bold and chip.", allText, StringComparison.Ordinal);

        renderer.Unmount(arena);
        _ = inputScope;
    }

    [Fact]
    public async Task ReactiveMarkdownStringProperty_AndStreamAsync_ReusePrefixBlocksAndAutoAdvanceReveal()
    {
        var arena = new NodeArena();
        var root = arena.CreateNode(ElementTag.Root, "Root");
        var backend = new HeadlessCountingBackend();
        var scheduler = new ReactiveScheduler();
        var clock = new ManualTimeProvider();
        var pipeline = new RenderFramePipeline(arena, scheduler, new FlexLayoutEngine(), backend)
        {
            AnimationClock = clock
        };

        using var renderer = new MarkdownRenderer
        {
            StreamingRevealMode = StreamingRevealMode.Character,
            StreamingRevealDuration = TimeSpan.FromMilliseconds(160),
            StreamingRevealRiseDuration = TimeSpan.FromMilliseconds(160),
            Markdown = "# Header\n\nStable paragraph.\n\n"
        };
        using (scheduler.EnterScope())
        {
            _ = renderer.Mount(arena, root);
        }
        _ = pipeline.TickFrame(root, 640f, 480f, 1f);

        var headerNode = renderer.DocumentNode.Children[0];
        var stableParaNode = renderer.DocumentNode.Children[1];
        var stableUpdatesBefore = stableParaNode.UpdateCount;

        // Simulate reactive Signal<string> / .wowui binding: renderer.Markdown = prev + token
        renderer.Markdown += "Streaming via ";
        renderer.Markdown += "string property!";

        Assert.True(renderer.Parser.ReusedPrefixBlockCount >= 2);
        Assert.Same(headerNode, renderer.DocumentNode.Children[0]);
        Assert.Same(stableParaNode, renderer.DocumentNode.Children[1]);
        Assert.Equal(stableUpdatesBefore, stableParaNode.UpdateCount);
        Assert.True(renderer.HasActiveStreamingReveal);

        // Self-driving reveal advances automatically via pipeline.TickFrame + controllable clock
        for (var frame = 0; frame < 6 && renderer.HasActiveStreamingReveal; frame++)
        {
            clock.Advance(TimeSpan.FromMilliseconds(50));
            _ = pipeline.TickFrame(root, 640f, 480f, 1f);
        }
        Assert.False(renderer.HasActiveStreamingReveal);
        Assert.Equal("Streaming via string property!", arena.GetText(renderer.DocumentNode.Children[2].Control.NodeId));

        // StreamAsync + ClearMarkdown convenience APIs
        renderer.ClearMarkdown();
        Assert.Empty(renderer.Document.Blocks);

        static async IAsyncEnumerable<string> Tokens()
        {
            yield return "## Async ";
            await Task.Yield();
            yield return "Title\n\nDone.";
        }
        await renderer.StreamAsync(Tokens());
        Assert.Equal(2, renderer.Document.Blocks.Count);

        renderer.Unmount(arena);
    }

    [Fact]
    public void EmojiSurrogatePairStreamingReveal_NeverSplitsHighAndLowSurrogates()
    {
        using var renderer = new MarkdownRenderer
        {
            StreamingRevealMode = StreamingRevealMode.Character,
            StreamingRevealDuration = TimeSpan.FromMilliseconds(200),
            StreamingRevealRiseDuration = TimeSpan.FromMilliseconds(200)
        };
        var arena = new NodeArena();
        var root = arena.CreateNode(ElementTag.Root, "Root");
        _ = renderer.Mount(arena, root);

        renderer.Markdown = "# Intro\n\n";
        renderer.AppendMarkdown("Hi 😀🚀🎉🧪✨中文!");

        var para = Assert.IsType<ParagraphBlockNode>(renderer.DocumentNode.Children[1]).Control;
        for (var step = 0; step < 25; step++)
        {
            AssertValidUtf16(arena.GetText(para.NodeId));
            var style = para.BuildTextParagraphStyle(MarkdownTheme.Light);
            if (style.Spans is { } spans)
            {
                foreach (var run in spans)
                {
                    AssertValidUtf16(run.Text);
                }
            }
            if (!renderer.AdvanceStreamingReveal(TimeSpan.FromMilliseconds(12)))
            {
                break;
            }
        }

        Assert.Equal("Hi 😀🚀🎉🧪✨中文!", arena.GetText(para.NodeId));
        renderer.Unmount(arena);

        static void AssertValidUtf16(string? text)
        {
            if (string.IsNullOrEmpty(text)) return;
            for (var i = 0; i < text.Length; i++)
            {
                if (char.IsHighSurrogate(text[i]))
                {
                    Assert.True(i + 1 < text.Length && char.IsLowSurrogate(text[i + 1]),
                        $"Found unpaired high surrogate at index {i} in '{text}'.");
                    i++;
                }
                else
                {
                    Assert.False(char.IsLowSurrogate(text[i]),
                        $"Found孤立 low surrogate at index {i} in '{text}'.");
                }
            }
        }
    }

    [Fact]
    public async Task ParagraphWithProseAndLoadedImage_StacksCleanlyWithoutOverlappingAtOrigin()
    {
        const string svg = "<svg xmlns=\"http://www.w3.org/2000/svg\" viewBox=\"0 0 120 60\"><path d=\"M4 4 L116 56\" stroke=\"#1677ff\" /></svg>";
        var svgUri = "data:image/svg+xml;base64," + Convert.ToBase64String(Encoding.UTF8.GetBytes(svg));

        var arena = new NodeArena();
        var root = arena.CreateNode(ElementTag.Root, "Root");
        var pipeline = new RenderFramePipeline(arena, new ReactiveScheduler(), new FlexLayoutEngine(), new HeadlessCountingBackend());

        InlineImage? loadedCallbackImg = null;
        using var renderer = new MarkdownRenderer
        {
            OnImageLoaded = (img, _) => loadedCallbackImg = img,
            Markdown = $"Architecture chart below: ![DiagramAlt]({svgUri})"
        };
        _ = renderer.Mount(arena, root);

        var paraNode = Assert.IsType<ParagraphBlockNode>(Assert.Single(renderer.DocumentNode.Children));
        for (var i = 0; i < 40 && (loadedCallbackImg is null || !loadedCallbackImg.IsLoaded); i++)
        {
            await Task.Delay(5);
        }
        Assert.NotNull(loadedCallbackImg);
        Assert.True(loadedCallbackImg!.IsLoaded);

        _ = pipeline.TickFrame(root, 420f, 400f, 1f);

        var proseNode = FindArenaNode(arena, paraNode.Control.NodeId, "ParagraphText");
        var svgNode = FindArenaNode(arena, paraNode.Control.NodeId, "MarkdownSvgImage");
        Assert.False(proseNode.IsNone);
        Assert.False(svgNode.IsNone);

        // Prose text must not duplicate the loaded image's alt text, and image must stack strictly below prose!
        Assert.Equal("Architecture chart below: ", arena.GetText(proseNode));
        var proseBox = arena.GetBoxModel(proseNode).BorderBox;
        var svgBox = arena.GetBoxModel(svgNode).BorderBox;
        Assert.True(proseBox.Height > 10f);
        Assert.True(svgBox.Height >= 55f);
        Assert.True(svgBox.Y >= proseBox.Y + proseBox.Height,
            $"Loaded image (Y={svgBox.Y:0.##}) overlapped prose text (bottom={proseBox.Y + proseBox.Height:0.##}).");

        // Malformed mid-stream paths must never throw in ResolveUri
        Assert.Null(MarkdownAsyncImageLoader.ResolveUri("assets/<pending|stream>.png", Path.GetTempPath()));

        renderer.Unmount(arena);
    }

    [Fact]
    public async Task InlineDataSvg_RepeatedRenders_MultiFormatRfc2397_LargePayloads_AndStandaloneStack_NeverFallback()
    {
        const string badgeSvg = "<svg xmlns=\"http://www.w3.org/2000/svg\" viewBox=\"0 0 210 30\"><rect x=\"1\" y=\"1\" width=\"208\" height=\"28\" rx=\"6\" fill=\"#1677FF\" /><path d=\"M14 15 L21 22 L34 9\" stroke=\"#FFFFFF\" stroke-width=\"2.8\" fill=\"none\" /></svg>";
        var base64Svg = Convert.ToBase64String(Encoding.UTF8.GetBytes(badgeSvg));
        var svgDataUri = "data:image/svg+xml;base64," + base64Svg;

        // 1. Reproduce 10 consecutive Light/Dark renders in the same process (Markdown set before AND after Mount)
        for (var pass = 0; pass < 10; pass++)
        {
            var isDark = (pass & 1) == 1;
            var arena = new NodeArena();
            var root = arena.CreateNode(ElementTag.Root, "Root");
            var scheduler = new ReactiveScheduler();
            var pipeline = new RenderFramePipeline(arena, scheduler, new FlexLayoutEngine(), new HeadlessCountingBackend());
            var resolved = ThemeEngine.Resolve(isDark
                ? new ThemeConfig { Algorithms = [ThemeAlgorithm.Dark] }
                : new ThemeConfig());
            ThemeAmbient.Publish(arena, in resolved, new StyleSheetCache());

            using var renderer = new MarkdownRenderer();
            if ((pass & 2) == 0)
            {
                renderer.Markdown = $"图文混排零重叠验证：![VerifiedBadge]({svgDataUri})";
            }

            if ((pass & 4) == 0)
            {
                using (scheduler.EnterScope())
                {
                    _ = renderer.Mount(arena, root);
                }
            }
            else
            {
                _ = renderer.Mount(arena, root);
            }

            if ((pass & 2) != 0)
            {
                renderer.Markdown = $"图文混排零重叠验证：![VerifiedBadge]({svgDataUri})";
            }

            _ = pipeline.TickFrame(root, 500f, 300f, 1f);

            var para = Assert.IsType<ParagraphBlockNode>(Assert.Single(renderer.DocumentNode.Children));
            var proseNode = FindArenaNode(arena, para.Control.NodeId, "ParagraphText");
            var svgNode = FindArenaNode(arena, para.Control.NodeId, "MarkdownSvgImage");
            Assert.False(proseNode.IsNone, $"Pass {pass} missing ParagraphText.");
            Assert.False(svgNode.IsNone, $"Pass {pass} fell back instead of mounting MarkdownSvgImage.");
            Assert.DoesNotContain("[Image:", arena.GetText(proseNode), StringComparison.Ordinal);
            Assert.Equal(0, MarkdownAsyncImageLoader.Default.InFlightCount);

            renderer.Unmount(arena);
        }

        // 2. Standalone image-only paragraph -> plain text -> multi-SVG paragraph transitions cleanly
        {
            var arena = new NodeArena();
            var root = arena.CreateNode(ElementTag.Root, "Root");
            var pipeline = new RenderFramePipeline(arena, new ReactiveScheduler(), new FlexLayoutEngine(), new HeadlessCountingBackend());
            using var renderer = new MarkdownRenderer
            {
                Markdown = $"![StandaloneOnly]({svgDataUri})"
            };
            _ = renderer.Mount(arena, root);
            _ = pipeline.TickFrame(root, 500f, 300f, 1f);

            var para = Assert.IsType<ParagraphBlockNode>(Assert.Single(renderer.DocumentNode.Children));
            // SyncMountedTextBlocks must NOT overwrite image-only container with "StandaloneOnly" alt text
            Assert.Equal(string.Empty, arena.GetText(para.Control.NodeId));
            Assert.False(FindArenaNode(arena, para.Control.NodeId, "MarkdownSvgImage").IsNone);

            // Switch back to plain text: full text inline style & text content must restore cleanly
            renderer.Markdown = "Restored plain paragraph";
            _ = pipeline.TickFrame(root, 500f, 300f, 1f);
            Assert.Equal("Restored plain paragraph", arena.GetText(para.Control.NodeId));
            Assert.True(arena.GetVisualStyle(para.Control.NodeId).FontSize >= 12f);

            // Switch to paragraph containing TWO inline data: SVGs
            renderer.Markdown = $"Icons: ![First]({svgDataUri}) and ![Second]({svgDataUri})";
            _ = pipeline.TickFrame(root, 500f, 300f, 1f);
            var svgCount = 0;
            for (var c = arena.GetTopology(para.Control.NodeId).FirstChild; !c.IsNone; c = arena.GetTopology(c).NextSibling)
            {
                if (arena.GetDebugName(c) == "MarkdownSvgImage") svgCount++;
            }
            Assert.Equal(2, svgCount);
            renderer.Unmount(arena);
        }

        // 3. RFC 2397 edge variants: multiline base64, percent-escaped base64, raw UTF-8 with 100% & spaces,
        //    angle-bracketed <data:...svg> with title, >450-byte XML/DOCTYPE prologue, and >70 KB data: SVG (> Uri 65519 limit)
        var loader = new MarkdownAsyncImageLoader();

        var multilineBase64Uri = "data:image/svg+xml;base64,\r\n" + base64Svg[..24] + "\r\n  " + base64Svg[24..] + "\n";
        var multilineRes = await loader.LoadImageAsync(multilineBase64Uri);
        Assert.NotNull(multilineRes);
        Assert.True(multilineRes!.IsSvg);

        var percentBase64Uri = "data:image/svg+xml;base64," + base64Svg.Replace("+", "%2B", StringComparison.Ordinal).Replace("/", "%2F", StringComparison.Ordinal).Replace("=", "%3D", StringComparison.Ordinal);
        var percentBase64Res = await loader.LoadImageAsync(percentBase64Uri);
        Assert.NotNull(percentBase64Res);
        Assert.True(percentBase64Res!.IsSvg);

        const string rawUtf8SvgUri = "data:image/svg+xml;utf8,<svg xmlns='http://www.w3.org/2000/svg' viewBox='0 0 80 24'><rect width='100%' height='100%' fill='#1677FF'/></svg>";
        var rawUtf8Doc = MarkdownPipeline.Default.Parse($"![raw]({rawUtf8SvgUri}) and ![br](<{rawUtf8SvgUri}> \"Badge\")");
        var rawImages = Assert.IsType<MarkdownParagraph>(Assert.Single(rawUtf8Doc.Blocks)).Inlines.OfType<MarkdownImage>().ToList();
        Assert.Equal(2, rawImages.Count);
        Assert.Equal(rawUtf8SvgUri, rawImages[0].Destination);
        Assert.Equal(rawUtf8SvgUri, rawImages[1].Destination);
        Assert.Equal("Badge", rawImages[1].Title);
        var rawUtf8Res = await loader.LoadImageAsync(rawImages[0].Destination);
        Assert.NotNull(rawUtf8Res);
        Assert.True(rawUtf8Res!.IsSvg);

        var longPrologueSvg = "<?xml version=\"1.0\" encoding=\"UTF-8\"?>\n"
            + "<!-- " + new string('G', 420) + " -->\n"
            + "<!DOCTYPE svg PUBLIC \"-//W3C//DTD SVG 1.1//EN\" \"http://www.w3.org/Graphics/SVG/1.1/DTD/svg11.dtd\">\n"
            + badgeSvg;
        var longPrologueUri = "data:image/svg+xml;base64," + Convert.ToBase64String(Encoding.UTF8.GetBytes(longPrologueSvg));
        var longPrologueRes = await loader.LoadImageAsync(longPrologueUri);
        Assert.NotNull(longPrologueRes);
        Assert.True(longPrologueRes!.IsSvg);

        // Malicious XXE / internal DTD subset SVGs must still be strictly rejected!
        var xxeSvg = "<!DOCTYPE svg [ <!ENTITY xxe SYSTEM \"file:///etc/passwd\"> ]>" + badgeSvg;
        var xxeUri = "data:image/svg+xml;base64," + Convert.ToBase64String(Encoding.UTF8.GetBytes(xxeSvg));
        Assert.Null(await loader.LoadImageAsync(xxeUri));

        var hugeSvg = "<svg xmlns=\"http://www.w3.org/2000/svg\" viewBox=\"0 0 100 30\"><!-- "
            + new string('P', 56_000)
            + " --><rect x=\"1\" y=\"1\" width=\"98\" height=\"28\" fill=\"#1677FF\"/></svg>";
        var hugeDataUri = "data:image/svg+xml;base64," + Convert.ToBase64String(Encoding.UTF8.GetBytes(hugeSvg));
        Assert.True(hugeDataUri.Length > 70_000);
        var hugeFirst = await loader.LoadImageAsync(hugeDataUri);
        var hugeSecond = await loader.LoadImageAsync(hugeDataUri);
        Assert.NotNull(hugeFirst);
        Assert.Same(hugeFirst, hugeSecond); // Second load hits decoded SVG LRU cache synchronously!
        Assert.Equal(0, loader.InFlightCount);
    }

    [Fact]
    public async Task AsyncImageLoader_SyncFailureDoesNotPoisonSecondAttempt_AndOffThreadDecodeMarshalsToUiSafely()
    {
        const string svg = "<svg xmlns=\"http://www.w3.org/2000/svg\" viewBox=\"0 0 32 32\"><circle cx=\"16\" cy=\"16\" r=\"12\" fill=\"#52c41a\"/></svg>";
        var svgBytes = Encoding.UTF8.GetBytes(svg);

        // 1. Synchronous null/failure on attempt #1 must NOT stay trapped in _inFlight or poison attempt #2
        var attempts = 0;
        var loader = new MarkdownAsyncImageLoader(cache: null) { CacheMode = AsyncImageCacheMode.None };
        loader.RegisterHandler(new DelegateAsyncImageLoaderHandler("flaky", (_, _) =>
        {
            var n = Interlocked.Increment(ref attempts);
            return n == 1
                ? ValueTask.FromResult<ReadOnlyMemory<byte>?>(null)
                : ValueTask.FromResult<ReadOnlyMemory<byte>?>(svgBytes);
        }));

        var firstAttempt = await loader.LoadImageAsync("flaky://icon.svg");
        Assert.Null(firstAttempt);
        Assert.Equal(0, loader.InFlightCount);

        var secondAttempt = await loader.LoadImageAsync("flaky://icon.svg");
        Assert.NotNull(secondAttempt);
        Assert.True(secondAttempt!.IsSvg);
        Assert.Equal(2, attempts);
        Assert.Equal(0, loader.InFlightCount);

        // 2. Off-thread async image completion racing with Mount & TickFrame without UiDispatcher or EnterScope
        var bmpBytes = CreateMinimal1x1Bmp();
        var asyncLoader = new MarkdownAsyncImageLoader(cache: null) { CacheMode = AsyncImageCacheMode.None };
        asyncLoader.RegisterHandler(new DelegateAsyncImageLoaderHandler("bg", async (_, ct) =>
        {
            await Task.Run(static () => Thread.SpinWait(200), ct);
            return bmpBytes;
        }));

        for (var round = 0; round < 12; round++)
        {
            var currentRound = round;
            await Task.Run(() =>
            {
                var arena = new NodeArena();
                var root = arena.CreateNode(ElementTag.Root, "Root");
                var scheduler = new ReactiveScheduler();
                using var scope = scheduler.EnterScope();
                var pipeline = new RenderFramePipeline(arena, scheduler, new FlexLayoutEngine(), new HeadlessCountingBackend());
                using var loadedGate = new ManualResetEventSlim(false);
                MarkdownImageData? loadedData = null;

                using var renderer = new MarkdownRenderer
                {
                    ImageLoader = asyncLoader,
                    OnImageLoaded = (_, data) =>
                    {
                        Volatile.Write(ref loadedData, data);
                        loadedGate.Set();
                    },
                    Markdown = $"Async raster: ![Pixel](bg://img-{currentRound}.bmp)"
                };
                _ = renderer.Mount(arena, root);
                _ = pipeline.TickFrame(root, 400f, 300f, 1f);

                Assert.True(loadedGate.Wait(TimeSpan.FromSeconds(5)), $"Round {currentRound} timed out waiting for async image.");
                Assert.NotNull(Volatile.Read(ref loadedData));
                _ = pipeline.TickFrame(root, 400f, 300f, 1f);

                var para = Assert.IsType<ParagraphBlockNode>(Assert.Single(renderer.DocumentNode.Children));
                var imgNode = FindArenaNode(arena, para.Control.NodeId, "MarkdownImage");
                Assert.False(imgNode.IsNone, $"Round {currentRound} failed to mount MarkdownImage on UI thread.");
                Assert.Equal(0, asyncLoader.InFlightCount);
                renderer.Unmount(arena);
            }, CancellationToken.None);
        }
    }

    [Fact]
    public void SyntaxHighlighter_FixesCrlfLineOffsetDrift_CSharpVerbatimStrings_FenceMetadata_And27Languages()
    {
        const string crlfCode = "using System;\r\nvar dir = @\"G:\\wow-ui\\\"; return 42;\r\nvar quoted = @\"a \"\"b\"\" c\"; int ok = 1;";
        var lines = SyntaxHighlighting.HighlightLines("csharp{1,2-3}", crlfCode);
        Assert.Equal(3, lines.Count);

        // Line 2: trailing backslash inside @"G:\wow-ui\" must NOT swallow '; return 42;'
        Assert.Contains(lines[1].Tokens, t => t.Kind == SyntaxTokenKind.StringLiteral && t.Text == "@\"G:\\wow-ui\\\"");
        Assert.Contains(lines[1].Tokens, t => t.Kind == SyntaxTokenKind.Keyword && t.Text == "return");
        Assert.Contains(lines[1].Tokens, t => t.Kind == SyntaxTokenKind.Number && t.Text == "42");

        // Line 3: CRLF must not shift token offsets; doubled "" inside verbatim string works
        Assert.Contains(lines[2].Tokens, t => t.Kind == SyntaxTokenKind.StringLiteral && t.Text == "@\"a \"\"b\"\" c\"");
        Assert.Contains(lines[2].Tokens, t => t.Kind == SyntaxTokenKind.Keyword && t.Text == "int");
        Assert.Contains(lines[2].Tokens, t => t.Kind == SyntaxTokenKind.Identifier && t.Text == "ok");

        // INI section headers, property keys, and semicolon comments
        var iniTokens = SyntaxHighlighting.Highlight("ini", "[database]\r\nport = 5432 ; default");
        Assert.Contains(iniTokens, t => t.Kind == SyntaxTokenKind.Type && t.Text == "[database]");
        Assert.Contains(iniTokens, t => t.Kind == SyntaxTokenKind.Property && t.Text == "port");
        Assert.Contains(iniTokens, t => t.Kind == SyntaxTokenKind.Comment && t.Text.StartsWith("; default", StringComparison.Ordinal));

        // Verify newly added languages & fence metadata resolution
        foreach (var lang in new[] { "kotlin", "swift", "dart", "toml", "dockerfile", "lua", "ruby", "php", "graphql", "ts:src/app.ts" })
        {
            Assert.True(SyntaxDefinitionRegistry.Default.TryGet(lang, out var def), $"Expected built-in definition for '{lang}'.");
            Assert.NotEqual("generic", def.Name);
        }

        // Fence parser strips {1-3} from Language while keeping full InfoString
        var doc = MarkdownPipeline.Default.Parse("```csharp{1,3-5}\nreturn 0;\n```");
        var cb = Assert.IsType<MarkdownCodeBlock>(Assert.Single(doc.Blocks));
        Assert.Equal("csharp", cb.Language);
        Assert.Equal("csharp{1,3-5}", cb.InfoString);
    }

    [Fact]
    public void ParserEdgeCases_HtmlEntities_CjkAutolinks_BareEmails_TripleEmphasis_TableDoubleTicks_AndBracketLatex()
    {
        // 1. HTML entities decoded in prose, untouched inside code spans
        var entityDoc = MarkdownPipeline.Default.Parse("AT&amp;T &lt;div&gt; &copy; &#65; &#x1F600; &#0; and `&amp;raw`");
        var entityPara = Assert.IsType<MarkdownParagraph>(Assert.Single(entityDoc.Blocks));
        var projectedEntity = MarkdownTextProjector.Project(entityDoc).FullText;
        Assert.Contains("AT&T <div> © A 😀 \uFFFD", projectedEntity, StringComparison.Ordinal);
        Assert.Contains(entityPara.Inlines, i => i is MarkdownCodeSpan { Code: "&amp;raw" });

        // 2. Chinese CJK bare URLs stop before fullwidth punctuation; bare email works; semver is NOT an email
        var cjkDoc = MarkdownPipeline.Default.Parse("请访问 https://wowui.dev/docs，或（www.wowui.dev）联系 team@wowui.dev，版本 pkg@1.2.3。");
        var cjkPara = Assert.IsType<MarkdownParagraph>(Assert.Single(cjkDoc.Blocks));
        var autoLinks = cjkPara.Inlines.OfType<MarkdownAutoLink>().ToList();
        Assert.Equal(3, autoLinks.Count);
        Assert.Equal("https://wowui.dev/docs", autoLinks[0].Destination);
        Assert.Equal("https://www.wowui.dev", autoLinks[1].Destination);
        Assert.Equal("mailto:team@wowui.dev", autoLinks[2].Destination);
        Assert.True(autoLinks[2].IsEmail);

        // 3. Nested triple-delimiter emphasis: **bold *and italic*** and *italic **and bold***
        var emDoc = MarkdownPipeline.Default.Parse("**bold *and italic*** plus *italic **and bold***");
        var emPara = Assert.IsType<MarkdownParagraph>(Assert.Single(emDoc.Blocks));
        var outerStrong = Assert.IsType<MarkdownStrong>(emPara.Inlines[0]);
        Assert.Equal(2, outerStrong.Children.Count);
        Assert.IsType<MarkdownEmphasis>(outerStrong.Children[1]);
        var outerEm = Assert.IsType<MarkdownEmphasis>(emPara.Inlines[2]);
        Assert.Equal(2, outerEm.Children.Count);
        Assert.IsType<MarkdownStrong>(outerEm.Children[1]);

        // 4. Pipe inside double-backtick code span in table cell + escaped parentheses in link URL
        var tblDoc = MarkdownPipeline.Default.Parse("""
            | Expr | Link |
            | --- | --- |
            | ``a | b`` | [C](https://example.com/C_\(lang\) "Say \"Hi\"") |
            """);
        var tbl = Assert.IsType<MarkdownTable>(Assert.Single(tblDoc.Blocks));
        Assert.Equal(2, tbl.Rows[0].Count);
        Assert.Contains(tbl.Rows[0][0], i => i is MarkdownCodeSpan { Code: "a | b" });
        Assert.Contains(tbl.Rows[0][1], i => i is MarkdownLink { Destination: "https://example.com/C_(lang)", Title: "Say \"Hi\"" });

        // 5. OpenAI/Claude LaTeX \(...\) and \[...\], \text{...} space preservation, and inline \[0\] literal safety
        var mathDoc = MarkdownPipeline.Default.Parse("""
            Inline \(E = mc^2\) and $\text{if } x > 0$ while keeping \[0\] literal.

            \[
            \frac{a + b}{2}
            \]
            """);
        Assert.Equal(2, mathDoc.Blocks.Count);
        var mathPara = Assert.IsType<MarkdownParagraph>(mathDoc.Blocks[0]);
        var inlineMaths = mathPara.Inlines.OfType<MarkdownMathInline>().ToList();
        Assert.Equal(2, inlineMaths.Count);
        Assert.Equal("E = mc^2", inlineMaths[0].Latex);
        Assert.Equal("if x > 0", LatexMathFormatter.ToUnicodeText(inlineMaths[1].Latex));
        Assert.Contains("[0]", MarkdownTextProjector.Project(mathDoc).Buffers[0].Text, StringComparison.Ordinal);
        Assert.IsType<MarkdownMathBlock>(mathDoc.Blocks[1]);

        // 6. Complete() followed by further AppendChunk does not split an unterminated line
        var streamParser = new MarkdownStreamingParser();
        streamParser.AppendChunk("Hello");
        streamParser.Complete();
        streamParser.AppendChunk(" world");
        Assert.Equal("Hello world", MarkdownTextProjector.Project(streamParser.Document).FullText);

        // 7. ObservableStringBuilder batch Clear + Append + Remove keeps valid change span & kind
        var sb = new ObservableStringBuilder();
        ObservableStringBuilderChangedEventArgs lastChange = default;
        sb.Changed += (in ObservableStringBuilderChangedEventArgs e) => lastChange = e;
        using (sb.BeginBatch())
        {
            sb.Append("stale");
            sb.Clear();
            sb.Append("Hello world");
            sb.Remove(5, 6);
        }
        Assert.Equal("Hello", sb.Text);
        Assert.Equal(ObservableStringChangeKind.Replace, lastChange.ChangeKind);
        Assert.True(lastChange.StartIndex >= 0 && lastChange.StartIndex + lastChange.Length <= lastChange.NewString.Length);

        // 8. Deep nesting guard prevents StackOverflowException on pathological input
        var deepQuotes = string.Concat(Enumerable.Repeat("> ", 100)) + "deep";
        var deepMath = string.Concat(Enumerable.Repeat(@"\frac{", 100)) + "1" + string.Concat(Enumerable.Repeat("}{2}", 100));
        Assert.NotEmpty(MarkdownPipeline.Default.Parse(deepQuotes).Blocks);
        Assert.NotEmpty(LatexMathFormatter.ToUnicodeText(deepMath));
    }

    [Fact]
    public void InteractivePointerSelection_LinkHitTestAccuracy_Hover_RightClick_TaskToggle_AndSafeUrlGuard()
    {
        var arena = new NodeArena();
        var windowRoot = arena.CreateNode(ElementTag.Root, "WindowRoot");
        var pageContainer = arena.CreateNode(ElementTag.Div, "Page");
        arena.AppendChild(windowRoot, pageContainer);
        var siblingInput = arena.CreateNode(ElementTag.Input, "ChatInput");
        arena.AppendChild(pageContainer, siblingInput);

        var clipboard = new InMemoryClipboard();
        using var inputScope = InputServicesAmbient.Register(arena, clipboard: clipboard);
        var pipeline = new RenderFramePipeline(arena, new ReactiveScheduler(), new FlexLayoutEngine(), new HeadlessCountingBackend());

        var clickedLinks = new List<string>();
        var contextLinks = new List<string>();
        var launchedUris = new List<Uri>();
        TaskListItemToggledEventArgs? toggledTask = null;

        using var renderer = new MarkdownRenderer
        {
            IsTaskListInteractive = true,
            AutoOpenHyperlinks = true,
            HyperlinkLauncher = uri => launchedUris.Add(uri),
            OnLinkClick = e => clickedLinks.Add(e.RawHref),
            OnLinkContextRequested = e => { contextLinks.Add(e.RawHref); e.Handled = true; },
            OnTaskItemToggled = e => toggledTask = e,
            Markdown = """
                # Heading One

                Go [WowUI](https://wowui.dev) and [Unsafe](javascript:alert(1)) plus long trailing plain words on this line.

                - [ ] Ship 0.2 release
                """
        };
        var mdNode = renderer.Mount(arena, pageContainer);
        _ = mdNode;
        _ = pipeline.TickFrame(windowRoot, 680f, 500f, 1f);

        var para = Assert.IsType<ParagraphBlockNode>(renderer.DocumentNode.Children[1]).Control;
        var paraBox = arena.GetBoxModel(para.NodeId).BorderBox;

        // 1. Find pixel coordinates over 'WowUI' vs plain trailing words
        var linkX = paraBox.X + 28f;
        var linkY = paraBox.Y + 8f;
        Assert.NotNull(para.HitTestLinkAtViewportPoint(arena, pipeline, linkX, linkY));

        var plainX = paraBox.X + MathF.Min(paraBox.Width - 12f, 460f);
        Assert.Null(para.HitTestLinkAtViewportPoint(arena, pipeline, plainX, linkY));

        // Clicking plain text in a paragraph with links MUST NOT trigger the link!
        arena.DispatchEvent(new RoutedEvent(EventKind.Click, para.NodeId) { PointerX = plainX, PointerY = linkY, PointerButton = 0 });
        Assert.Empty(clickedLinks);

        // Hovering over the link sets IsPointerOver and Pointer cursor; moving to plain text clears it
        arena.DispatchEvent(new RoutedEvent(EventKind.PointerMove, para.NodeId) { PointerX = linkX, PointerY = linkY });
        Assert.True(para.Links[0].Link.IsPointerOver);
        arena.DispatchEvent(new RoutedEvent(EventKind.PointerMove, para.NodeId) { PointerX = plainX, PointerY = linkY });
        Assert.False(para.Links[0].Link.IsPointerOver);

        // Left-click on 'WowUI' activates link AND launches safe https:// URI
        arena.DispatchEvent(new RoutedEvent(EventKind.Click, para.NodeId) { PointerX = linkX, PointerY = linkY, PointerButton = 0 });
        Assert.Equal(["https://wowui.dev"], clickedLinks);
        Assert.Single(launchedUris);
        Assert.Equal("https://wowui.dev/", launchedUris[0].AbsoluteUri);

        //Unsafe javascript: / file:// URIs are blocked by AutoOpenHyperlinks
        _ = renderer.ActivateLink(para.Links[1].Link);
        Assert.Single(launchedUris);
        Assert.False(MarkdownRenderer.TryResolveSafeExternalUri(null, "file:///C:/Windows/System32/calc.exe", out _));

        // Real desktop right-click (EventKind.PointerUp with PointerButton == 2) triggers LinkContextRequested
        arena.DispatchEvent(new RoutedEvent(EventKind.PointerUp, para.NodeId) { PointerX = linkX, PointerY = linkY, PointerButton = 2 });
        Assert.Equal(["https://wowui.dev"], contextLinks);

        // 2. Cross-block mouse drag selection from Heading into Paragraph + scoped window Ctrl+C
        var heading = Assert.IsType<HeadingBlockNode>(renderer.DocumentNode.Children[0]).Control;
        var headBox = arena.GetBoxModel(heading.NodeId).BorderBox;
        arena.DispatchEvent(new RoutedEvent(EventKind.PointerDown, heading.NodeId) { PointerX = headBox.X + 2f, PointerY = headBox.Y + 6f, PointerButton = 0 });
        arena.DispatchEvent(new RoutedEvent(EventKind.PointerMove, heading.NodeId) { PointerX = paraBox.X + 60f, PointerY = paraBox.Y + 8f });
        arena.DispatchEvent(new RoutedEvent(EventKind.PointerUp, heading.NodeId) { PointerX = paraBox.X + 60f, PointerY = paraBox.Y + 8f, PointerButton = 0 });

        Assert.True(renderer.CanCopy);
        Assert.Contains("Heading One", renderer.SelectedText, StringComparison.Ordinal);

        // KeyDown dispatched to pageContainer (as WowUIDesktopInputRouter FallbackKeyTargetNode does!) copies selection,
        // whereas KeyDown originating inside sibling <input> is NOT hijacked!
        var inputCtrlA = new RoutedEvent(EventKind.KeyDown, siblingInput) { KeyCode = 0x41, Modifiers = KeyModifiers.Control };
        arena.DispatchEvent(inputCtrlA);
        Assert.False(inputCtrlA.IsDefaultPrevented);

        var pageCtrlC = new RoutedEvent(EventKind.KeyDown, pageContainer) { KeyCode = 0x43, Modifiers = KeyModifiers.Control };
        arena.DispatchEvent(pageCtrlC);
        Assert.True(pageCtrlC.IsDefaultPrevented);
        Assert.True(clipboard.TryGetText(out var draggedCopy));
        Assert.Contains("Heading One", draggedCopy, StringComparison.Ordinal);

        // 3. Interactive task list checkbox click toggles "- [ ]" -> "- [x]" in Markdown source and SemanticsTree
        var list = Assert.IsType<ListBlockNode>(renderer.DocumentNode.Children[2]);
        var item = Assert.IsType<ListItemBlockNode>(list.Children[0]);
        Assert.False(item.IsChecked);
        var markerNode = FindArenaNode(arena, item.Control.NodeId, "ListMarker");
        arena.DispatchEvent(new RoutedEvent(EventKind.Click, markerNode) { PointerButton = 0 });

        Assert.NotNull(toggledTask);
        Assert.True(toggledTask!.NewIsChecked);
        Assert.Contains("- [x] Ship 0.2 release", renderer.Markdown, StringComparison.Ordinal);
        var updatedItem = Assert.IsType<ListItemBlockNode>(Assert.IsType<ListBlockNode>(renderer.DocumentNode.Children[2]).Children[0]);
        Assert.True(updatedItem.IsChecked);
        Assert.Equal(true, SemanticsTree.ResolveNode(arena, updatedItem.Control.NodeId).IsChecked);

        // 4. Invalid live-typed regex returns false without throwing
        Assert.False(renderer.TryApplyTextSearch("[unclosed(", out var badMatches, TextSearchOptions.Regex));
        Assert.Empty(badMatches);

        renderer.Unmount(arena);
        _ = inputScope;
    }

    [Fact]
    public void MermaidEnhancements_NestedSubgraphs_AmpersandChains_MultilineClassBounds_HiddenCollapse_AndZeroLeakCycle()
    {
        // 1. Nested subgraphs + '&' parallel chains + [[subroutine]] / {{hexagon}} shapes
        var flow = MermaidParser.Parse("""
            flowchart TD
              subgraph outer[Cluster]
                subgraph inner[Core]
                  A[[Ingress]] & B{{Router}} --> C[Service A] & D[Service B]
                end
                E[Audit]
              end
            """);
        Assert.Equal(2, flow.Subgraphs.Count);
        Assert.Equal(5, flow.Subgraphs[0].NodeIds.Count); // outer includes inner nodes + E!
        Assert.Equal(4, flow.Subgraphs[1].NodeIds.Count); // inner has A, B, C, D
        Assert.Equal(4, flow.Edges.Count); // 2 x 2 fan-out

        // 2. Mounted classDiagram multi-line label stays centered inside stage and hidden block collapses to 0 height
        var arena = new NodeArena();
        var root = arena.CreateNode(ElementTag.Root, "Root");
        var pipeline = new RenderFramePipeline(arena, new ReactiveScheduler(), new FlexLayoutEngine(), new HeadlessCountingBackend());
        using var renderer = new MarkdownRenderer
        {
            Markdown = """
                # Visible Title

                Hidden paragraph that should collapse in layout.

                ```mermaid
                classDiagram
                  class OrderService {
                    +Guid Id
                    +Decimal Total
                    +SubmitAsync()
                  }
                ```
                """
        };
        _ = renderer.Mount(arena, root);
        _ = pipeline.TickFrame(root, 640f, 500f, 1f);

        var hiddenPara = renderer.DocumentNode.Children[1];
        Assert.True(arena.GetBoxModel(hiddenPara.Control.NodeId).BorderBox.Height > 10f);
        hiddenPara.Control.IsVisible = false;
        _ = pipeline.TickFrame(root, 640f, 500f, 1f);
        Assert.Equal(LayoutDisplayMode.None, LayoutStyleTable.GetStyle(arena, hiddenPara.Control.NodeId).Display);
        Assert.Equal(0f, arena.GetBoxModel(hiddenPara.Control.NodeId).BorderBox.Height);

        var mermaid = Assert.IsType<MermaidBlockNode>(renderer.DocumentNode.Children[2]);
        var stage = FindArenaNode(arena, mermaid.Control.NodeId, "MermaidStage");
        var label = FindArenaNode(arena, stage, "MermaidLabel");
        var stageBox = arena.GetBoxModel(stage).BorderBox;
        var labelBox = arena.GetBoxModel(label).BorderBox;
        Assert.True(labelBox.Y >= stageBox.Y && labelBox.Y + labelBox.Height <= stageBox.Y + stageBox.Height,
            $"Multi-line class label [{labelBox.Y:0.##}..{labelBox.Y + labelBox.Height:0.##}] overflowed stage [{stageBox.Y:0.##}..{stageBox.Y + stageBox.Height:0.##}].");

        // 3. 30-cycle document replacement + SemanticsSnapshot smoke test with zero retained blocks after clear
        for (var cycle = 0; cycle < 30; cycle++)
        {
            renderer.Markdown = $"## Cycle {cycle}\n\n| K | V |\n|---|---|\n| a | {cycle} |\n\n```ts\nconst n = {cycle};\n```";
            _ = pipeline.TickFrame(root, 640f, 500f, 1f);
        }
        var sem = SemanticsTree.BuildSnapshot(arena, root);
        Assert.True(sem.Nodes.Count > 0);

        renderer.ClearMarkdown();
        _ = pipeline.TickFrame(root, 640f, 500f, 1f);
        Assert.Empty(renderer.DocumentNode.Children);
        Assert.Empty(renderer.EnumerateTextBlocks());

        renderer.Unmount(arena);
    }

    [Fact]
    public void Issue80_StreamingLazySourceAndIncrementalCodeHighlight_FootnoteAndPostRuleLinkReuse_AndCodeBlockSelectionSearchPreserveSyntaxAndLineNumbers()
    {
        // 1. Lazy source materialization & incremental unclosed code block highlighting during token streaming:
        //    Historical intermediate snapshots must remain immutable even when Source is read AFTER more chunks arrive,
        //    and streaming 1,500 4-char tokens into ObservableStringBuilder + MarkdownRenderer must stay linear (not ~900 MB O(N^2)).
        var streamParser = new MarkdownStreamingParser();
        streamParser.AppendChunk("# Title\n\n");
        var snap1 = streamParser.Document;
        streamParser.AppendChunk("Paragraph two.\n");
        var snap2 = streamParser.Document;
        Assert.Equal("# Title\n\n", snap1.Source);
        Assert.Equal("# Title\n\nParagraph two.\n", snap2.Source);

        var builder = new ObservableStringBuilder();
        using var streamRenderer = new MarkdownRenderer
        {
            MarkdownBuilder = builder,
            ShowCodeBlockLineNumbers = true
        };

        var allocBefore = GC.GetAllocatedBytesForCurrentThread();
        builder.Append("```csharp\n");
        for (var lineIdx = 0; lineIdx < 200; lineIdx++)
        {
            builder.Append("public int ");
            builder.Append($"Val{lineIdx}");
            builder.Append(" => ");
            builder.Append($"{lineIdx};\n");
        }
        var allocDuringUnclosedCodeStream = GC.GetAllocatedBytesForCurrentThread() - allocBefore;
        // 800 streaming token appends (~6.6 KB source): linear lazy chunks + incremental line highlighting stays well under 16 MB
        Assert.True(
            allocDuringUnclosedCodeStream < 16L * 1024 * 1024,
            $"Expected linear allocation during 800-token streaming unclosed code block, got {allocDuringUnclosedCodeStream / 1024.0:F1} KB.");

        var streamedCodeNode = Assert.IsType<CodeBlockNode>(Assert.Single(streamRenderer.DocumentNode.Children));
        Assert.Equal(200, streamedCodeNode.Control.HighlightedLines.Count);

        // 2a. Prefix block reuse must preserve inline footnote reference indices ([^b]=1, [^a]=2) without swap or collision
        var fnParser = new MarkdownStreamingParser();
        fnParser.AppendChunk("See [^b] and [^a].\n\n");
        fnParser.AppendChunk("[^a]: First\n\n");
        fnParser.AppendChunk("[^b]: Sec");
        fnParser.AppendChunk("ond\n");
        Assert.Equal(1, fnParser.ReusedPrefixBlockCount);
        Assert.Equal(2, fnParser.Document.Footnotes.Count);
        Assert.Equal(1, fnParser.Document.Footnotes["b"].Index);
        Assert.Equal(2, fnParser.Document.Footnotes["a"].Index);

        var fnParserWithConfirmed = new MarkdownStreamingParser();
        fnParserWithConfirmed.AppendChunk("See [^b] and [^a].\n\n");
        fnParserWithConfirmed.AppendChunk("[^a]: First\n\n---\n\n");
        fnParserWithConfirmed.AppendChunk("[^b]: Sec");
        fnParserWithConfirmed.AppendChunk("ond\n");
        Assert.True(fnParserWithConfirmed.ReusedPrefixBlockCount >= 2);
        Assert.Equal(1, fnParserWithConfirmed.Document.Footnotes["b"].Index);
        Assert.Equal(2, fnParserWithConfirmed.Document.Footnotes["a"].Index);

        var fullFnParser = new MarkdownStreamingParser();
        fullFnParser.Reset(fnParser.Document.Source);
        Assert.Equal(fullFnParser.Document.Footnotes["b"].Index, fnParser.Document.Footnotes["b"].Index);
        Assert.Equal(fullFnParser.Document.Footnotes["a"].Index, fnParser.Document.Footnotes["a"].Index);

        // 2b. Link reference definitions immediately following --- thematic breaks, GFM pipe tables, or $$ display math blocks
        var refParser = new MarkdownStreamingParser();
        refParser.AppendChunk("Visit [WowUI][home], [Docs][docs], and [Spec][spec].\n\n");
        refParser.AppendChunk("---\n");
        refParser.AppendChunk("[home]: https://wowui.dev\n\n");
        refParser.AppendChunk("| K | V |\n|---|---|\n| 1 | 2 |\n");
        refParser.AppendChunk("[docs]: https://wowui.dev/docs\n\n");
        refParser.AppendChunk("$$\nx^2 + y^2 = z^2\n$$\n");
        refParser.AppendChunk("[spec]: https://wowui.dev/spec\n");

        Assert.True(refParser.Document.LinkDefinitions.ContainsKey("home"));
        Assert.True(refParser.Document.LinkDefinitions.ContainsKey("docs"));
        Assert.True(refParser.Document.LinkDefinitions.ContainsKey("spec"));
        var firstPara = Assert.IsType<MarkdownParagraph>(refParser.Document.Blocks[0]);
        var parsedLinks = firstPara.Inlines.OfType<MarkdownLink>().ToList();
        Assert.Equal(3, parsedLinks.Count);
        Assert.Equal("https://wowui.dev", parsedLinks[0].Destination);
        Assert.Equal("https://wowui.dev/docs", parsedLinks[1].Destination);
        Assert.Equal("https://wowui.dev/spec", parsedLinks[2].Destination);

        // 3. CodeBlock with ShowCodeBlockLineNumbers = true must preserve syntax colors AND line numbers during selection, search, and reveal
        var arena = new NodeArena();
        var root = arena.CreateNode(ElementTag.Root, "Root");
        var backend = new HeadlessCountingBackend();
        var scheduler = new ReactiveScheduler();
        var pipeline = new RenderFramePipeline(arena, scheduler, new FlexLayoutEngine(), backend);
        using var renderer = new MarkdownRenderer
        {
            Markdown = "```csharp\nint count = 42;\nreturn count;\n```",
            ShowCodeBlockLineNumbers = true,
            CodeBlockColorTheme = CodeBlockThemeName.DarkPlus
        };
        renderer.AttachRenderPipeline(pipeline);
        _ = renderer.Mount(arena, root);
        var resolvedTheme = ThemeEngine.Resolve(new ThemeConfig());
        renderer.ApplyTheme(arena, resolvedTheme, new StyleSheetCache());
        _ = pipeline.TickFrame(root, 600f, 300f);

        var cbNode = Assert.IsType<CodeBlockNode>(Assert.Single(renderer.DocumentNode.Children));
        var contentTb = cbNode.Control.ContentTextBlock;
        var contentNode = FindArenaNode(arena, cbNode.Control.NodeId, "CodeBlockContent");
        var palette = SyntaxHighlighting.GetTheme(CodeBlockThemeName.DarkPlus);

        // ApplyTextSearch("return") highlights "return" while preserving "  1  " / "  2  " line numbers and keyword coloring
        var searchMatches = renderer.ApplyTextSearch("return");
        Assert.Single(searchMatches);
        _ = pipeline.TickFrame(root, 600f, 300f);

        var searchStyle = pipeline.GetNodeTextStyle(contentNode);
        Assert.NotNull(searchStyle?.Spans);
        Assert.Contains(searchStyle!.Spans!, r => r.Text == "  1  " && r.ColorRgba == palette.LineNumberRgba && r.BackgroundRgba == 0u);
        Assert.Contains(searchStyle.Spans!, r => r.Text == "  2  " && r.ColorRgba == palette.LineNumberRgba && r.BackgroundRgba == 0u);
        Assert.Contains(searchStyle.Spans!, r => r.Text == "int" && r.ColorRgba == palette.KeywordRgba);
        Assert.Contains(searchStyle.Spans!, r => r.Text == "return" && r.ColorRgba == palette.KeywordRgba && r.BackgroundRgba != 0u);

        // Selection over "return" (logical offset 16, length 6) preserves line numbers, syntax colors, and clean copyable SelectedText
        renderer.ClearTextSearch();
        contentTb.Select(16, 6);
        Assert.Equal("return", contentTb.SelectedText);
        Assert.Equal("return", renderer.SelectedText);
        renderer.ApplyTheme(arena, resolvedTheme, new StyleSheetCache());
        var selStyle = pipeline.GetNodeTextStyle(contentNode);
        Assert.NotNull(selStyle?.Spans);
        Assert.Contains(selStyle!.Spans!, r => r.Text == "  1  " && r.ColorRgba == palette.LineNumberRgba && r.BackgroundRgba == 0u);
        Assert.Contains(selStyle.Spans!, r => r.Text == "  2  " && r.ColorRgba == palette.LineNumberRgba && r.BackgroundRgba == 0u);
        Assert.Contains(selStyle.Spans!, r => r.Text == "int" && r.ColorRgba == palette.KeywordRgba);
        Assert.Contains(selStyle.Spans!, r => r.Text == "return" && r.ColorRgba == palette.KeywordRgba && r.BackgroundRgba != 0u);

        // Visual-to-logical hit-test mapping strips "  1  " (5 chars) and "  2  " (5 chars) accurately
        Assert.Equal(0, contentTb.MapVisualCaretOffsetToLogical(2));   // inside line 1 gutter -> logical 0
        Assert.Equal(4, contentTb.MapVisualCaretOffsetToLogical(9));   // "  1  int |count" -> logical 4
        Assert.Equal(16, contentTb.MapVisualCaretOffsetToLogical(23)); // inside line 2 gutter -> logical 16
        Assert.Equal(22, contentTb.MapVisualCaretOffsetToLogical(32)); // after "  2  return" -> logical 22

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
