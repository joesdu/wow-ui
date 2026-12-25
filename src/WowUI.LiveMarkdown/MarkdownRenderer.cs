using System.Collections.Immutable;
using System.ComponentModel;
using System.Text;
using System.Windows.Input;
using WowUI.Core;
using WowUI.Platform.Abstractions;
using WowUI.Rendering.Abstractions;
using WowUI.Style;

namespace WowUI.LiveMarkdown;

/// <summary>
/// High-performance, real-time incremental Markdown renderer control for WowUI,
/// architecturally and API-aligned with <c>LiveMarkdown.Avalonia.MarkdownRenderer</c>.
/// <para>
/// Supports streaming AI/LLM chunks via <see cref="MarkdownBuilder"/> (<see cref="ObservableStringBuilder"/>),
/// extensible <see cref="MarkdownNode"/> registration and lifecycle <see cref="NodeHooks"/>,
/// streaming reveal animations, literal/regex/custom text search &amp; highlighting, cross-block selection and copy,
/// asynchronous image loading with <see cref="ImageBasePath"/>, syntax-highlighted <see cref="CodeBlock"/> controls,
/// native GPU Mermaid diagrams, and LaTeX math.
/// </para>
/// </summary>
public sealed class MarkdownRenderer : WowComponent, INotifyPropertyChanged, IThemeableComponent
{
    /// <summary>Default highlight style name applied by <see cref="ApplyTextSearch(string, TextSearchOptions, string?, int)"/>.</summary>
    public const string DefaultTextSearchHighlightName = "TextSearch";

    private static readonly PropertyChangedEventArgs DocumentChangedArgs = new(nameof(Document));
    private static readonly PropertyChangedEventArgs RenderedTextProjectionChangedArgs = new(nameof(RenderedTextProjection));
    private static readonly PropertyChangedEventArgs SelectedTextChangedArgs = new(nameof(SelectedText));
    private static readonly PropertyChangedEventArgs CanCopyChangedArgs = new(nameof(CanCopy));

    private readonly MarkdownStreamingParser _parser = new();
    private readonly DocumentNode _documentNode = new();
    private readonly StreamingRevealController _revealController = new();
    private readonly HashSet<CodeBlock> _wiredCodeBlocks = new(ReferenceEqualityComparer.Instance);
    private readonly HashSet<MermaidBlockNode> _wiredMermaidBlocks = new(ReferenceEqualityComparer.Instance);
    private readonly HashSet<MarkdownTextBlock> _wiredTextBlocks = new(ReferenceEqualityComparer.Instance);

    private ObservableStringBuilder? _markdownBuilder;
    private string? _markdown;
    private string? _imageBasePath;
    private IAsyncImageLoader? _imageLoader;
    private Action<MarkdownPipelineBuilder>? _configurePipeline;
    private CodeBlockThemeName _codeBlockColorTheme = CodeBlockThemeName.DarkPlus;
    private string? _codeBlockCustomColorTheme;
    private bool _showCodeBlockLineNumbers;
    private TextHighlightStyles? _highlightStyles;
    private MarkdownTheme _theme = MarkdownTheme.Light;
    private RenderedTextProjection _renderedTextProjection = RenderedTextProjection.Empty;

    private TextSearchMatcher? _activeSearchMatcher;
    private string _activeSearchHighlightName = DefaultTextSearchHighlightName;
    private int _activeSearchPriority;

    private NodeArena? _mountedArena;
    private RenderFramePipeline? _renderPipeline;

    /// <summary>Creates a new <see cref="MarkdownRenderer"/>.</summary>
    public MarkdownRenderer()
    {
        _documentNode.Control.Classes.Add("wow-markdown-renderer");
    }

    /// <inheritdoc />
    public event PropertyChangedEventHandler? PropertyChanged;

    /// <summary>Raised when any hyperlink inside the rendered Markdown is clicked.</summary>
    public event EventHandler<LinkClickedEventArgs>? LinkClick;

    /// <summary>Raised when a context menu is requested on any hyperlink inside the rendered Markdown.</summary>
    public event EventHandler<LinkClickedEventArgs>? LinkContextRequested;

    /// <summary>Raised before default hyperlink navigation occurs.</summary>
    public event EventHandler<OpeningHyperlinkEventArgs>? OpeningHyperlink;

    /// <summary>Raised before a code block or document selection copies text to the clipboard.</summary>
    public event EventHandler<CodeBlockCopyEventArgs>? CopyingToClipboard;

    /// <summary>Raised when an asynchronous image finishes loading (successfully or with error).</summary>
    public event Action<InlineImage, MarkdownImageData?>? ImageLoaded;

    /// <summary>Per-renderer node lifecycle hook registry (runs alongside <see cref="MarkdownNode.GlobalHooks"/>).</summary>
    public MarkdownNodeHooks NodeHooks { get; } = new();

    /// <summary>Root <see cref="DocumentNode"/> managing the incremental visual tree.</summary>
    public DocumentNode DocumentNode => _documentNode;

    /// <summary>Latest parsed immutable <see cref="MarkdownDocument"/>.</summary>
    public MarkdownDocument Document => _parser.Document;

    /// <summary>Underlying incremental streaming parser.</summary>
    public MarkdownStreamingParser Parser => _parser;

    /// <summary>Syntax highlighter shared with code block nodes.</summary>
    public SyntaxHighlighter SyntaxHighlighter { get; set; } = new(SyntaxDefinitionRegistry.Default);

    /// <summary>Authoritative rendered text projection refreshed whenever content updates.</summary>
    public RenderedTextProjection RenderedTextProjection => _renderedTextProjection;

    /// <summary>Optional <see cref="IClipboard"/> used by <see cref="Copy"/> and <see cref="CodeBlock.Copy"/>.</summary>
    public IClipboard? Clipboard { get; set; }

    /// <summary>Optional command executed when a hyperlink is clicked (parameter is <see cref="LinkClickedEventArgs"/>).</summary>
    public ICommand? LinkCommand { get; set; }

    /// <summary>Optional command executed when a code block copy button is clicked (parameter is <see cref="CodeBlockCopyEventArgs"/>).</summary>
    public ICommand? CodeBlockCopyCommand { get; set; }

    /// <summary>Optional UI dispatcher for marshalling async callbacks.</summary>
    public IUiDispatcher? UiDispatcher { get; set; }

    /// <summary>Active visual theme palette (automatically synchronized by <see cref="ApplyTheme"/>).</summary>
    public MarkdownTheme Theme
    {
        get => _theme;
        set
        {
            ArgumentNullException.ThrowIfNull(value);
            if (_theme == value) return;
            _theme = value;
            RefreshVisualTree(new MarkdownSourceSpan(0, _parser.Document.Source.Length), isStreamingAppend: false, forceVisualSync: true);
        }
    }

    /// <summary>
    /// Observable string builder driving real-time streaming Markdown updates,
    /// API-aligned with <c>LiveMarkdown.Avalonia.MarkdownRenderer.MarkdownBuilder</c>.
    /// </summary>
    public ObservableStringBuilder? MarkdownBuilder
    {
        get => _markdownBuilder;
        set
        {
            if (ReferenceEquals(_markdownBuilder, value)) return;

            if (_markdownBuilder is not null)
            {
                _markdownBuilder.Changed -= OnBuilderChanged;
            }

            _markdownBuilder = value;

            if (_markdownBuilder is not null)
            {
                _markdownBuilder.Changed += OnBuilderChanged;
                var current = _markdownBuilder.ToString();
                _parser.Reset(current);
                // Loading an existing full document shows immediately (no streaming reveal)
                RefreshVisualTree(new MarkdownSourceSpan(0, current.Length), isStreamingAppend: false, forceVisualSync: false);
            }
            else
            {
                _parser.Reset(string.Empty);
                RefreshVisualTree(MarkdownSourceSpan.Empty, isStreamingAppend: false, forceVisualSync: false);
            }
        }
    }

    /// <summary>Direct Markdown string property for static or one-shot document rendering.</summary>
    public string? Markdown
    {
        get => _markdownBuilder is not null ? _markdownBuilder.ToString() : _markdown;
        set
        {
            if (_markdownBuilder is not null)
            {
                _markdownBuilder.SetText(value);
                return;
            }

            if (string.Equals(_markdown, value, StringComparison.Ordinal)) return;
            _markdown = value;
            _parser.Reset(value);
            RefreshVisualTree(new MarkdownSourceSpan(0, value?.Length ?? 0), isStreamingAppend: false, forceVisualSync: false);
        }
    }

    /// <summary>Base directory or base URL used to resolve relative image destinations (<c>![alt](img.png)</c>).</summary>
    public string? ImageBasePath
    {
        get => _imageBasePath;
        set => _imageBasePath = value;
    }

    /// <summary>Custom asynchronous image loader (defaults to <see cref="MarkdownAsyncImageLoader.Default"/>).</summary>
    public IAsyncImageLoader? ImageLoader
    {
        get => _imageLoader;
        set => _imageLoader = value;
    }

    /// <summary>
    /// Pipeline configuration callback aligned with <c>MarkdownRenderer.ConfigurePipeline</c>.
    /// Assigning this rebuilds the active <see cref="MarkdownPipeline"/> and re-parses current content.
    /// </summary>
    public Action<MarkdownPipelineBuilder>? ConfigurePipeline
    {
        get => _configurePipeline;
        set
        {
            _configurePipeline = value;
            var builder = new MarkdownPipelineBuilder();
            value?.Invoke(builder);
            _parser.Pipeline = builder.Build();
            RefreshVisualTree(new MarkdownSourceSpan(0, _parser.Document.Source.Length), isStreamingAppend: false, forceVisualSync: true);
        }
    }

    /// <summary>Syntax highlighting theme preset applied to all <see cref="CodeBlock"/> children (default <see cref="CodeBlockThemeName.DarkPlus"/>).</summary>
    public CodeBlockThemeName CodeBlockColorTheme
    {
        get => _codeBlockColorTheme;
        set
        {
            if (_codeBlockColorTheme == value) return;
            _codeBlockColorTheme = value;
            RefreshVisualTree(MarkdownSourceSpan.Empty, isStreamingAppend: false, forceVisualSync: true);
        }
    }

    /// <summary>Custom theme name registered via <see cref="SyntaxHighlighting.RegisterCustomTheme"/>.</summary>
    public string? CodeBlockCustomColorTheme
    {
        get => _codeBlockCustomColorTheme;
        set
        {
            if (string.Equals(_codeBlockCustomColorTheme, value, StringComparison.Ordinal)) return;
            _codeBlockCustomColorTheme = value;
            RefreshVisualTree(MarkdownSourceSpan.Empty, isStreamingAppend: false, forceVisualSync: true);
        }
    }

    /// <summary>Controls whether code blocks display line numbers.</summary>
    public bool ShowCodeBlockLineNumbers
    {
        get => _showCodeBlockLineNumbers;
        set
        {
            if (_showCodeBlockLineNumbers == value) return;
            _showCodeBlockLineNumbers = value;
            RefreshVisualTree(MarkdownSourceSpan.Empty, isStreamingAppend: false, forceVisualSync: true);
        }
    }

    /// <summary>Named highlight styles inherited by all <see cref="MarkdownTextBlock"/> descendants.</summary>
    public TextHighlightStyles? HighlightStyles
    {
        get => _highlightStyles;
        set
        {
            if (ReferenceEquals(_highlightStyles, value)) return;
            if (_highlightStyles is not null) _highlightStyles.Changed -= OnHighlightStylesChanged;
            _highlightStyles = value;
            if (_highlightStyles is not null) _highlightStyles.Changed += OnHighlightStylesChanged;
            PropagateHighlightStyles();
        }
    }

    /// <summary>Streaming reveal animation mode (default <see cref="StreamingRevealMode.None"/>).</summary>
    public StreamingRevealMode StreamingRevealMode
    {
        get => _revealController.Mode;
        set => _revealController.Mode = value;
    }

    /// <summary>Character/line fade-in duration for streaming reveal (default 220 ms; zero disables fading).</summary>
    public TimeSpan StreamingRevealDuration
    {
        get => _revealController.FadeDuration;
        set => _revealController.FadeDuration = value < TimeSpan.Zero ? TimeSpan.Zero : value;
    }

    /// <summary>Vertical rise animation duration for newly appearing lines (default 380 ms).</summary>
    public TimeSpan StreamingRevealRiseDuration
    {
        get => _revealController.RiseDuration;
        set => _revealController.RiseDuration = value < TimeSpan.Zero ? TimeSpan.Zero : value;
    }

    /// <summary>Initial vertical rise distance in DIPs for newly appearing lines (default 4.0; zero disables rise).</summary>
    public double StreamingRevealOffset
    {
        get => _revealController.RiseOffset;
        set => _revealController.RiseOffset = Math.Max(0d, value);
    }

    /// <summary>True while any streaming reveal animation is actively progressing.</summary>
    public bool HasActiveStreamingReveal => _revealController.HasActiveAnimations;

    /// <summary>Aggregated selected text across all visible declared <see cref="MarkdownTextBlock"/> controls in document order.</summary>
    public string SelectedText
    {
        get
        {
            StringBuilder? sb = null;
            foreach (var block in EnumerateTextBlocks())
            {
                var part = block.ActualSelectedText;
                if (string.IsNullOrEmpty(part)) continue;
                sb ??= new StringBuilder();
                if (sb.Length > 0) sb.Append('\n');
                sb.Append(part);
            }
            return sb is not null ? sb.ToString() : string.Empty;
        }
    }

    /// <summary>True when the current document copy projection is non-empty.</summary>
    public bool CanCopy => SelectedText.Length > 0;

    internal NodeArena? MountedArena => _mountedArena;
    internal RenderFramePipeline? RenderPipeline => _renderPipeline;

    /// <summary>Attaches a <see cref="RenderFramePipeline"/> so rich <see cref="TextSpanRun"/> styles and GPU images sync automatically.</summary>
    public void AttachRenderPipeline(RenderFramePipeline? pipeline)
    {
        _renderPipeline = pipeline;
        if (_mountedArena is not null)
        {
            SyncMountedArena(forceVisualSync: true);
        }
    }

    /// <summary>
    /// Returns all persistent document-content <see cref="MarkdownTextBlock"/> controls in document order.
    /// Works both before and after mounting to a <see cref="NodeArena"/>.
    /// </summary>
    public IEnumerable<MarkdownTextBlock> EnumerateTextBlocks() => _documentNode.EnumerateTextBlocks();

    /// <summary>
    /// Searches all declared text blocks using literal, whole-word, or regex matching, applies highlights,
    /// and retains the active search across subsequent streaming document updates.
    /// </summary>
    public IReadOnlyList<TextSearchMatch> ApplyTextSearch(
        string query,
        TextSearchOptions options = TextSearchOptions.None,
        string? highlightName = null,
        int priority = 0)
    {
        if (string.IsNullOrEmpty(query))
        {
            ClearTextSearch(highlightName);
            return ImmutableArray<TextSearchMatch>.Empty;
        }

        var matcher = MarkdownTextProjector.CreateLiteralMatcher(query, options);
        return ApplyTextSearch(matcher, highlightName, priority);
    }

    /// <summary>
    /// Searches all declared text blocks using a custom <see cref="TextSearchMatcher"/> delegate, applies highlights,
    /// and retains the active matcher across subsequent streaming updates.
    /// </summary>
    public IReadOnlyList<TextSearchMatch> ApplyTextSearch(
        TextSearchMatcher matcher,
        string? highlightName = null,
        int priority = 0)
    {
        ArgumentNullException.ThrowIfNull(matcher);
        var name = string.IsNullOrWhiteSpace(highlightName) ? DefaultTextSearchHighlightName : highlightName;

        // Clear previous search highlight if name changed
        if (!string.Equals(_activeSearchHighlightName, name, StringComparison.Ordinal) && _activeSearchMatcher is not null)
        {
            ClearSearchHighlightsOnly(_activeSearchHighlightName);
        }

        _activeSearchMatcher = matcher;
        _activeSearchHighlightName = name;
        _activeSearchPriority = priority;
        return ExecuteActiveSearch();
    }

    /// <summary>Removes the active text search matcher and clears its highlights from all text blocks.</summary>
    public void ClearTextSearch(string? highlightName = null)
    {
        var name = string.IsNullOrWhiteSpace(highlightName) ? _activeSearchHighlightName : highlightName;
        if (string.Equals(name, _activeSearchHighlightName, StringComparison.Ordinal))
        {
            _activeSearchMatcher = null;
        }
        ClearSearchHighlightsOnly(name);
    }

    /// <summary>Selects all visible text across every declared <see cref="MarkdownTextBlock"/> in document order.</summary>
    public void SelectAll()
    {
        _revealController.FinishAll();
        foreach (var block in EnumerateTextBlocks())
        {
            if (block.IsVisible)
            {
                block.SelectAll();
            }
        }
        SyncMountedTextBlocks();
        RaiseSelectionChanged();
    }

    /// <summary>Selects a specific UTF-16 range inside <paramref name="block"/> and finishes its reveal animation.</summary>
    public void SelectRange(MarkdownTextBlock block, int start, int length)
    {
        ArgumentNullException.ThrowIfNull(block);
        ClearSelection();
        block.Select(start, length);
        SyncMountedTextBlocks();
        RaiseSelectionChanged();
    }

    /// <summary>Clears selections across all declared text blocks (including hidden blocks).</summary>
    public void ClearSelection()
    {
        foreach (var block in EnumerateAllTextBlocksIncludingHidden(_documentNode))
        {
            block.ClearSelection();
        }
        SyncMountedTextBlocks();
        RaiseSelectionChanged();
    }

    /// <summary>Copies <see cref="SelectedText"/> to <see cref="Clipboard"/> after raising <see cref="CopyingToClipboard"/>.</summary>
    public bool Copy(IClipboard? clipboardOverride = null)
    {
        var text = SelectedText;
        if (string.IsNullOrEmpty(text))
        {
            return false;
        }

        var args = new CodeBlockCopyEventArgs(text);
        CopyingToClipboard?.Invoke(this, args);
        if (args.Handled)
        {
            return true;
        }

        var target = clipboardOverride ?? Clipboard;
        return target is not null && target.SetText(text);
    }

    /// <summary>Asynchronously copies <see cref="SelectedText"/> to <see cref="Clipboard"/>.</summary>
    public async ValueTask<bool> CopyAsync(IClipboard? clipboardOverride = null, CancellationToken cancellationToken = default)
    {
        var text = SelectedText;
        if (string.IsNullOrEmpty(text))
        {
            return false;
        }

        var args = new CodeBlockCopyEventArgs(text);
        CopyingToClipboard?.Invoke(this, args);
        if (args.Handled)
        {
            return true;
        }

        var target = clipboardOverride ?? Clipboard;
        return target is not null && await target.SetTextAsync(text, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Advances streaming reveal animations by <paramref name="delta"/> (deterministic for both frame loops and unit tests).
    /// Returns <see langword="true"/> if any visual state changed.
    /// </summary>
    public bool AdvanceStreamingReveal(TimeSpan delta)
    {
        var changed = _revealController.Advance(delta);
        if (changed)
        {
            SyncMountedTextBlocks();
            _renderPipeline?.RequestFrame();
        }
        return changed;
    }

    /// <summary>Invokes link activation on <paramref name="link"/> (raising <see cref="LinkClick"/>, <see cref="LinkCommand"/>, and <see cref="OpeningHyperlink"/>).</summary>
    public LinkClickedEventArgs ActivateLink(Link link)
    {
        ArgumentNullException.ThrowIfNull(link);
        var clickArgs = new LinkClickedEventArgs(link.HRef, link.RawHref, link.LabelText, link.Title);
        LinkClick?.Invoke(this, clickArgs);

        if (!clickArgs.Handled && LinkCommand is not null && LinkCommand.CanExecute(clickArgs))
        {
            LinkCommand.Execute(clickArgs);
            clickArgs.Handled = true;
        }

        if (!clickArgs.Handled && OpeningHyperlink is not null)
        {
            var openArgs = new OpeningHyperlinkEventArgs(link.HRef, link.RawHref, link.LabelText, link.Title);
            OpeningHyperlink.Invoke(this, openArgs);
            clickArgs.Handled = openArgs.Handled;
        }

        return clickArgs;
    }

    /// <inheritdoc />
    public void ApplyTheme(NodeArena arena, in ResolvedTheme theme, StyleSheetCache cache)
    {
        ArgumentNullException.ThrowIfNull(arena);
        ArgumentNullException.ThrowIfNull(cache);
        _theme = MarkdownTheme.FromResolvedTheme(in theme);
        if (_mountedArena is not null)
        {
            SyncMountedArena(forceVisualSync: true);
        }
    }

    /// <inheritdoc />
    protected override NodeId Build(ref ComponentMountContext ctx, ref DisposableBag disposables)
    {
        var arena = ctx.Arena;
        _mountedArena = arena;

        var root = ctx.CreateElement(ElementTag.Div, "MarkdownRenderer");
        _documentNode.Control.AttachNode(arena, root);

        // Bind keyboard copy (Ctrl+C / Cmd+C) and select-all (Ctrl+A / Cmd+A) on the mounted root
        arena.AddEventListener(root, EventKind.KeyDown, OnRootKeyDown);
        disposables.Add(new ActionDisposable(() =>
        {
            if (arena.IsAlive(root))
            {
                arena.RemoveEventListener(root, EventKind.KeyDown, OnRootKeyDown);
            }
        }));

        SyncMountedArena(forceVisualSync: true);
        return root;
    }

    /// <inheritdoc />
    protected override void OnUnmounting()
    {
        _mountedArena = null;
        base.OnUnmounting();
    }

    /// <inheritdoc />
    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            if (_markdownBuilder is not null)
            {
                _markdownBuilder.Changed -= OnBuilderChanged;
                _markdownBuilder = null;
            }
            if (_highlightStyles is not null)
            {
                _highlightStyles.Changed -= OnHighlightStylesChanged;
            }
            _documentNode.Cleanup(this);
            _wiredCodeBlocks.Clear();
            _wiredMermaidBlocks.Clear();
            _wiredTextBlocks.Clear();
            _mountedArena = null;
        }
        base.Dispose(disposing);
    }

    internal void WireCodeBlockEvents(CodeBlock codeBlock)
    {
        if (_wiredCodeBlocks.Add(codeBlock))
        {
            codeBlock.CopyingToClipboard += OnChildCopyingToClipboard;
        }
    }

    internal void WireMermaidBlockEvents(MermaidBlockNode mermaidBlock)
    {
        if (_wiredMermaidBlocks.Add(mermaidBlock))
        {
            mermaidBlock.CopyingToClipboard += OnChildCopyingToClipboard;
        }
    }

    internal void NotifyMarkdownVisualContentChanged()
    {
        RebuildRenderedTextProjection();
        RaiseSelectionChanged();
        _renderPipeline?.RequestFrame();
    }

    internal void NotifyImageLoaded(InlineImage image, MarkdownImageData? data)
    {
        void DispatchOnUi()
        {
            if (_mountedArena is not null)
            {
                SyncMountedImagesRecursive(_documentNode, _mountedArena, _renderPipeline);
                _renderPipeline?.RequestFrame();
            }
            ImageLoaded?.Invoke(image, data);
        }

        if (UiDispatcher is not null && !UiDispatcher.CheckAccess())
        {
            UiDispatcher.Post(DispatchOnUi);
            return;
        }
        DispatchOnUi();
    }

    private static void SyncMountedImagesRecursive(BlockNode node, NodeArena arena, RenderFramePipeline? pipeline)
    {
        if (node is ParagraphBlockNode para)
        {
            para.SyncLoadedImages(arena, pipeline);
            return;
        }
        if (node is DocumentNode doc)
        {
            for (var i = 0; i < doc.Children.Count; i++) SyncMountedImagesRecursive(doc.Children[i], arena, pipeline);
        }
        else if (node is QuoteBlockNode q)
        {
            for (var i = 0; i < q.Children.Count; i++) SyncMountedImagesRecursive(q.Children[i], arena, pipeline);
        }
        else if (node is AlertBlockNode a)
        {
            for (var i = 0; i < a.Children.Count; i++) SyncMountedImagesRecursive(a.Children[i], arena, pipeline);
        }
        else if (node is ListBlockNode l)
        {
            for (var i = 0; i < l.Children.Count; i++) SyncMountedImagesRecursive(l.Children[i], arena, pipeline);
        }
        else if (node is ListItemBlockNode li)
        {
            for (var i = 0; i < li.Children.Count; i++) SyncMountedImagesRecursive(li.Children[i], arena, pipeline);
        }
        else if (node is FootnoteBlockNode fn)
        {
            for (var i = 0; i < fn.Children.Count; i++) SyncMountedImagesRecursive(fn.Children[i], arena, pipeline);
        }
    }

    private void OnBuilderChanged(in ObservableStringBuilderChangedEventArgs e)
    {
        var isStreamingAppend = e.ChangeKind == ObservableStringChangeKind.Append && e.StartIndex > 0;
        _parser.ApplyChange(in e);
        RefreshVisualTree(new MarkdownSourceSpan(e.StartIndex, e.Length), isStreamingAppend, forceVisualSync: false);
    }

    private void RefreshVisualTree(MarkdownSourceSpan changedSpan, bool isStreamingAppend, bool forceVisualSync)
    {
        var ctx = new MarkdownNodeUpdateContext(this, _parser.Document, _theme, changedSpan)
        {
            ForceVisualSync = forceVisualSync
        };

        _ = _documentNode.Update(_parser.Document, ctx);
        WireTextBlockEvents();
        PropagateHighlightStyles();

        if (_activeSearchMatcher is not null)
        {
            _ = ExecuteActiveSearch();
        }

        _revealController.OnDocumentUpdated(EnumerateTextBlocks(), isStreamingAppend);
        SyncMountedTextBlocks();
        RebuildRenderedTextProjection();

        PropertyChanged?.Invoke(this, DocumentChangedArgs);
        RaiseSelectionChanged();
        _renderPipeline?.RequestFrame();
    }

    private void SyncMountedArena(bool forceVisualSync)
    {
        if (_mountedArena is null) return;
        var ctx = new MarkdownNodeUpdateContext(this, _parser.Document, _theme, MarkdownSourceSpan.Empty)
        {
            ForceVisualSync = forceVisualSync
        };
        _documentNode.SyncArena(ctx);
        SyncMountedTextBlocks();
    }

    private void WireTextBlockEvents()
    {
        foreach (var tb in EnumerateTextBlocks())
        {
            if (_wiredTextBlocks.Add(tb))
            {
                tb.LinkClick += OnChildLinkClick;
                tb.LinkContextRequested += OnChildLinkContextRequested;
                tb.CopyingToClipboard += OnChildCopyingToClipboard;
            }
        }
    }

    private void PropagateHighlightStyles()
    {
        foreach (var tb in EnumerateTextBlocks())
        {
            tb.HighlightStyles = _highlightStyles;
        }
        SyncMountedTextBlocks();
    }

    private void OnHighlightStylesChanged()
    {
        SyncMountedTextBlocks();
        _renderPipeline?.RequestFrame();
    }

    private ImmutableArray<TextSearchMatch> ExecuteActiveSearch()
    {
        if (_activeSearchMatcher is null)
        {
            return ImmutableArray<TextSearchMatch>.Empty;
        }

        var matches = new List<TextSearchMatch>();
        foreach (var block in EnumerateTextBlocks())
        {
            var found = _activeSearchMatcher(block, block.Text);
            var localRanges = new List<TextHighlightRange>();
            if (found is not null)
            {
                foreach (var range in found)
                {
                    if (!range.IsEmpty && range.Start >= 0 && range.End <= block.Text.Length)
                    {
                        localRanges.Add(range);
                        matches.Add(new TextSearchMatch(block, range, _activeSearchHighlightName));
                    }
                }
            }
            block.SetHighlights(_activeSearchHighlightName, localRanges, _activeSearchPriority);
        }

        SyncMountedTextBlocks();
        _renderPipeline?.RequestFrame();
        return matches.ToImmutableArray();
    }

    private void ClearSearchHighlightsOnly(string highlightName)
    {
        foreach (var block in EnumerateTextBlocks())
        {
            block.RemoveHighlights(highlightName);
        }
        SyncMountedTextBlocks();
        _renderPipeline?.RequestFrame();
    }

    private void SyncMountedTextBlocks()
    {
        if (_mountedArena is null) return;
        foreach (var tb in EnumerateTextBlocks())
        {
            tb.SyncToArena(_mountedArena, _renderPipeline, _theme);
        }
    }

    private void RebuildRenderedTextProjection()
    {
        var buffers = new List<MarkdownTextBuffer>();
        var full = new StringBuilder();
        var index = 0;
        foreach (var tb in EnumerateTextBlocks())
        {
            if (!tb.IsVisible) continue;
            if (buffers.Count > 0) full.Append('\n');
            full.Append(tb.Text);
            buffers.Add(new MarkdownTextBuffer(tb.Text, tb.SourceSpan, index++));
        }

        _renderedTextProjection = new RenderedTextProjection(
            _parser.Document.SourceVersion,
            buffers.ToImmutableArray(),
            full.ToString());
        PropertyChanged?.Invoke(this, RenderedTextProjectionChangedArgs);
    }

    private void OnChildLinkClick(object? sender, LinkClickedEventArgs e)
    {
        LinkClick?.Invoke(this, e);
        if (!e.Handled && LinkCommand is not null && LinkCommand.CanExecute(e))
        {
            LinkCommand.Execute(e);
            e.Handled = true;
        }
        if (!e.Handled && OpeningHyperlink is not null)
        {
            var openArgs = new OpeningHyperlinkEventArgs(e.HRef, e.RawHref, e.Text, e.Title);
            OpeningHyperlink.Invoke(this, openArgs);
            e.Handled = openArgs.Handled;
        }
    }

    private void OnChildLinkContextRequested(object? sender, LinkClickedEventArgs e)
        => LinkContextRequested?.Invoke(sender ?? this, e);

    private void OnChildCopyingToClipboard(object? sender, CodeBlockCopyEventArgs e)
        => CopyingToClipboard?.Invoke(sender ?? this, e);

    private void OnRootKeyDown(RoutedEvent e)
    {
        var hasAccel = (e.Modifiers & (KeyModifiers.Control | KeyModifiers.Meta)) != 0;
        if (!hasAccel) return;

        // Virtual key 'C' (0x43) -> Copy; 'A' (0x41) -> SelectAll
        if (e.KeyCode == 0x43 && CanCopy)
        {
            _ = Copy();
            e.PreventDefault();
            e.StopPropagation();
        }
        else if (e.KeyCode == 0x41)
        {
            SelectAll();
            e.PreventDefault();
            e.StopPropagation();
        }
    }

    private void RaiseSelectionChanged()
    {
        PropertyChanged?.Invoke(this, SelectedTextChangedArgs);
        PropertyChanged?.Invoke(this, CanCopyChangedArgs);
    }

    private static IEnumerable<MarkdownTextBlock> EnumerateAllTextBlocksIncludingHidden(MarkdownNode node)
    {
        if (node is DocumentNode doc)
        {
            foreach (var child in doc.Children)
            {
                foreach (var tb in EnumerateAllTextBlocksIncludingHidden(child)) yield return tb;
            }
            yield break;
        }
        if (node is QuoteBlockNode q)
        {
            foreach (var child in q.Children)
            {
                foreach (var tb in EnumerateAllTextBlocksIncludingHidden(child)) yield return tb;
            }
            yield break;
        }
        if (node is AlertBlockNode a)
        {
            yield return a.TitleBlock;
            foreach (var child in a.Children)
            {
                foreach (var tb in EnumerateAllTextBlocksIncludingHidden(child)) yield return tb;
            }
            yield break;
        }
        if (node is ListBlockNode l)
        {
            foreach (var child in l.Children)
            {
                foreach (var tb in EnumerateAllTextBlocksIncludingHidden(child)) yield return tb;
            }
            yield break;
        }
        if (node is ListItemBlockNode li)
        {
            foreach (var child in li.Children)
            {
                foreach (var tb in EnumerateAllTextBlocksIncludingHidden(child)) yield return tb;
            }
            yield break;
        }
        if (node is FootnoteBlockNode fn)
        {
            foreach (var child in fn.Children)
            {
                foreach (var tb in EnumerateAllTextBlocksIncludingHidden(child)) yield return tb;
            }
            yield break;
        }
        if (node is BlockNode bn && bn.Control is MarkdownTextBlock directTb)
        {
            yield return directTb;
            yield break;
        }
        if (node is CodeBlockNode cb)
        {
            yield return cb.Control.ContentTextBlock;
            yield break;
        }
        if (node is TableNode table)
        {
            foreach (var c in table.HeaderCells) yield return c;
            foreach (var row in table.RowCells)
            {
                foreach (var c in row) yield return c;
            }
            yield break;
        }
        foreach (var tb in node.EnumerateTextBlocks())
        {
            yield return tb;
        }
    }
}
