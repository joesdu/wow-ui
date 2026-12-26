using System.Collections.Immutable;
using System.ComponentModel;
using System.Diagnostics;
using System.Text;
using System.Windows.Input;
using WowUI.Core;
using WowUI.Platform.Abstractions;
using WowUI.Reactive;
using WowUI.Rendering.Abstractions;
using WowUI.Style;

namespace WowUI.LiveMarkdown;

/// <summary>
/// High-performance, real-time incremental Markdown renderer control for WowUI,
/// architecturally and API-aligned with <c>LiveMarkdown.Avalonia.MarkdownRenderer</c>.
/// <para>
/// Works zero-boilerplate inside <c>.wowui</c> templates and all WowUI hosts (<c>WowUI.Desktop</c>,
/// <c>WowUI.Mobile</c>, <c>WowUI.Browser</c>) by automatically discovering the ambient
/// <see cref="RenderFramePipeline"/>, <see cref="IClipboard"/>, and <see cref="ThemeAmbient"/> theme.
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
    private readonly List<MarkdownTextBlock> _visibleTextBlocks = new();
    private readonly List<MarkdownTextBlock> _allTextBlocks = new();

    private ObservableStringBuilder? _markdownBuilder;
    private string? _markdown;
    private string? _imageBasePath;
    private IAsyncImageLoader? _imageLoader;
    private Action<MarkdownPipelineBuilder>? _configurePipeline;
    private CodeBlockThemeName _codeBlockColorTheme = CodeBlockThemeName.DarkPlus;
    private string? _codeBlockCustomColorTheme;
    private bool _autoCodeBlockTheme;
    private bool _showCodeBlockLineNumbers;
    private TextHighlightStyles? _highlightStyles;
    private MarkdownTheme _theme = MarkdownTheme.Light;
    private bool _hasExplicitTheme;
    private string? _customClass;
    private EdgeInsets? _padding;
    private float _blockGap = 10f;

    private RenderedTextProjection _renderedTextProjection = RenderedTextProjection.Empty;
    private bool _projectionDirty;
    private bool _textBlockCacheDirty = true;

    private TextSearchMatcher? _activeSearchMatcher;
    private string _activeSearchHighlightName = DefaultTextSearchHighlightName;
    private int _activeSearchPriority;

    private NodeArena? _mountedArena;
    private RenderFramePipeline? _renderPipeline;
    private ReactiveScheduler? _mountedScheduler;
    private int _mountedUiThreadId;
    private NodeId _hookedTreeRoot = NodeId.None;
    private readonly Lock _imageSyncGate = new();
    private bool _isSyncingArena;
    private bool _pendingDeferredImageSync;

    // Self-driving streaming reveal state
    private bool _revealFrameQueued;
    private long _lastRevealTimestamp;
    private TimeProvider? _timeProvider;

    // Interactive pointer selection & hyperlink hover state
    private bool _enableTextSelection = true;
    private bool _isTaskListInteractive;
    private bool _autoUpdateMarkdownOnTaskToggle = true;
    private bool _autoOpenHyperlinks;
    private bool _isInteractionActive;
    private bool _isDraggingSelection;
    private bool _didDragSelect;
    private bool _suppressNextClickAfterDrag;
    private int _selectionAnchorBlockIndex = -1;
    private int _selectionAnchorCharOffset;
    private float _dragStartX;
    private float _dragStartY;
    private MarkdownTextBlock? _hoveredLinkBlock;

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

    /// <summary>Raised when an interactive GFM task list item (<c>- [ ]</c> / <c>- [x]</c>) is clicked.</summary>
    public event EventHandler<TaskListItemToggledEventArgs>? TaskItemToggled;

    // .wowui template-friendly delegate properties (assigned via <MarkdownRenderer OnLinkClick={...} />)

    /// <summary>Callback invoked when a hyperlink is clicked (<c>.wowui</c> template friendly).</summary>
    public Action<LinkClickedEventArgs>? OnLinkClick { get; set; }

    /// <summary>Callback invoked when a hyperlink right-click context action is requested (<c>.wowui</c> template friendly).</summary>
    public Action<LinkClickedEventArgs>? OnLinkContextRequested { get; set; }

    /// <summary>Callback invoked before opening a hyperlink (<c>.wowui</c> template friendly).</summary>
    public Action<OpeningHyperlinkEventArgs>? OnOpeningHyperlink { get; set; }

    /// <summary>Callback invoked before copying code or selected text to the clipboard (<c>.wowui</c> template friendly).</summary>
    public Action<CodeBlockCopyEventArgs>? OnCopyingToClipboard { get; set; }

    /// <summary>Callback invoked when an inline Markdown image completes loading (<c>.wowui</c> template friendly).</summary>
    public Action<InlineImage, MarkdownImageData?>? OnImageLoaded { get; set; }

    /// <summary>Callback invoked when an interactive task list checkbox is toggled (<c>.wowui</c> template friendly).</summary>
    public Action<TaskListItemToggledEventArgs>? OnTaskItemToggled { get; set; }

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

    /// <summary>Authoritative rendered text projection (lazily materialized on access when dirty).</summary>
    public RenderedTextProjection RenderedTextProjection
    {
        get
        {
            if (_projectionDirty)
            {
                MaterializeRenderedTextProjection();
            }
            return _renderedTextProjection;
        }
    }

    /// <summary>Optional <see cref="IClipboard"/> used by <see cref="Copy"/> and <see cref="CodeBlock.Copy"/> (automatically falls back to <see cref="InputServicesAmbient"/>).</summary>
    public IClipboard? Clipboard { get; set; }

    /// <summary>Optional command executed when a hyperlink is clicked (parameter is <see cref="LinkClickedEventArgs"/>).</summary>
    public ICommand? LinkCommand { get; set; }

    /// <summary>Optional command executed when a code block copy button is clicked (parameter is <see cref="CodeBlockCopyEventArgs"/>).</summary>
    public ICommand? CodeBlockCopyCommand { get; set; }

    /// <summary>Optional UI dispatcher for marshalling async callbacks.</summary>
    public IUiDispatcher? UiDispatcher { get; set; }

    /// <summary>Optional controllable time source for self-driving streaming reveal animations (defaults to pipeline clock or <see cref="TimeProvider.System"/>).</summary>
    public TimeProvider? TimeProvider
    {
        get => _timeProvider;
        set => _timeProvider = value;
    }

    /// <summary>Optional space-separated CSS class names applied to the renderer root (<c>.wowui</c> template friendly).</summary>
    public string? Class
    {
        get => _customClass;
        set
        {
            if (string.Equals(_customClass, value, StringComparison.Ordinal)) return;
            if (!string.IsNullOrWhiteSpace(_customClass))
            {
                foreach (var token in _customClass.Split(' ', StringSplitOptions.RemoveEmptyEntries))
                {
                    _documentNode.Control.Classes.Remove(token);
                }
            }
            _customClass = value;
            if (!string.IsNullOrWhiteSpace(value))
            {
                foreach (var token in value.Split(' ', StringSplitOptions.RemoveEmptyEntries))
                {
                    _documentNode.Control.Classes.Add(token);
                }
            }
        }
    }

    /// <summary>Optional inner padding applied to the document container.</summary>
    public EdgeInsets? Padding
    {
        get => _padding;
        set
        {
            if (_padding == value) return;
            _padding = value;
            SyncMountedArena(forceVisualSync: true);
        }
    }

    /// <summary>Vertical spacing in DIPs between top-level Markdown blocks (default <c>10f</c>).</summary>
    public float BlockGap
    {
        get => _blockGap;
        set
        {
            var clamped = float.IsFinite(value) && value >= 0f ? value : 10f;
            if (_blockGap.Equals(clamped)) return;
            _blockGap = clamped;
            SyncMountedArena(forceVisualSync: true);
        }
    }

    /// <summary>Enables interactive pointer drag selection, double-click word selection, and <c>Ctrl+C</c>/<c>Ctrl+A</c> shortcuts (default <see langword="true"/>).</summary>
    public bool EnableTextSelection
    {
        get => _enableTextSelection;
        set => _enableTextSelection = value;
    }

    /// <summary>Enables clicking GFM task list checkboxes (<c>- [ ]</c> / <c>- [x]</c>) to toggle their state.</summary>
    public bool IsTaskListInteractive
    {
        get => _isTaskListInteractive;
        set
        {
            if (_isTaskListInteractive == value) return;
            _isTaskListInteractive = value;
            SyncMountedArena(forceVisualSync: true);
        }
    }

    /// <summary>When <see langword="true"/> (default), interactive task checkbox clicks automatically update <see cref="MarkdownBuilder"/> or <see cref="Markdown"/> unless <see cref="TaskListItemToggledEventArgs.Handled"/> is set.</summary>
    public bool AutoUpdateMarkdownOnTaskToggle
    {
        get => _autoUpdateMarkdownOnTaskToggle;
        set => _autoUpdateMarkdownOnTaskToggle = value;
    }

    /// <summary>
    /// When <see langword="true"/>, unhandled hyperlink activations with safe external schemes (<c>http</c>, <c>https</c>, <c>mailto</c>)
    /// are opened automatically via <see cref="HyperlinkLauncher"/> or the OS default browser. Default <see langword="false"/>.
    /// </summary>
    public bool AutoOpenHyperlinks
    {
        get => _autoOpenHyperlinks;
        set => _autoOpenHyperlinks = value;
    }

    /// <summary>Optional custom URI launcher delegate invoked when <see cref="AutoOpenHyperlinks"/> triggers.</summary>
    public Action<Uri>? HyperlinkLauncher { get; set; }

    /// <summary>
    /// When <see langword="true"/> (and <see cref="CodeBlockCustomColorTheme"/> is unset), automatically pairs code block
    /// colors with the active light/dark <see cref="Theme"/> (<see cref="CodeBlockThemeName.GitHubLight"/> / <see cref="CodeBlockThemeName.GitHubDark"/>).
    /// Default <see langword="false"/> (uses explicit <see cref="CodeBlockColorTheme"/>).
    /// </summary>
    public bool AutoCodeBlockTheme
    {
        get => _autoCodeBlockTheme;
        set
        {
            if (_autoCodeBlockTheme == value) return;
            _autoCodeBlockTheme = value;
            RefreshVisualTree(MarkdownSourceSpan.Empty, isStreamingAppend: false, forceVisualSync: true);
        }
    }

    internal bool IsTaskCheckboxInteractive
        => _isTaskListInteractive || TaskItemToggled is not null || OnTaskItemToggled is not null;

    internal CodeBlockThemeName EffectiveCodeBlockColorTheme
        => _autoCodeBlockTheme && string.IsNullOrEmpty(_codeBlockCustomColorTheme)
            ? (_theme.IsDark ? CodeBlockThemeName.GitHubDark : CodeBlockThemeName.GitHubLight)
            : _codeBlockColorTheme;

    /// <summary>Active visual theme palette (automatically synchronized by <see cref="ApplyTheme"/> and <see cref="ThemeAmbient"/>).</summary>
    public MarkdownTheme Theme
    {
        get => _theme;
        set
        {
            ArgumentNullException.ThrowIfNull(value);
            _hasExplicitTheme = true;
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
                _markdown = null;
                _markdownBuilder.Changed += OnBuilderChanged;
                var current = _markdownBuilder.ToString();
                _parser.Reset(current);
                RefreshVisualTree(new MarkdownSourceSpan(0, current.Length), isStreamingAppend: false, forceVisualSync: false);
            }
            else
            {
                _parser.Reset(string.Empty);
                RefreshVisualTree(MarkdownSourceSpan.Empty, isStreamingAppend: false, forceVisualSync: false);
            }
        }
    }

    /// <summary>
    /// Direct Markdown string property supporting both static document rendering and reactive <c>Signal&lt;string&gt;</c>
    /// streaming (automatically taking the O(1) incremental prefix-reuse fast path when appending onto existing content).
    /// </summary>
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

            var next = value ?? string.Empty;
            var prev = _markdown ?? string.Empty;
            if (string.Equals(prev, next, StringComparison.Ordinal))
            {
                _markdown = value;
                return;
            }

            // Reactive string-append fast path (e.g. <MarkdownRenderer Markdown={StreamSignal.Value} />)
            if (prev.Length > 0 && next.Length > prev.Length && next.AsSpan().StartsWith(prev, StringComparison.Ordinal))
            {
                var appendStart = prev.Length;
                var appendLen = next.Length - appendStart;
                _markdown = next;
                _parser.AppendChunkCore(next.AsSpan(appendStart, appendLen), knownFullSource: next);
                RefreshVisualTree(new MarkdownSourceSpan(appendStart, appendLen), isStreamingAppend: true, forceVisualSync: false);
                return;
            }

            _markdown = value;
            _parser.Reset(value);
            RefreshVisualTree(new MarkdownSourceSpan(0, next.Length), isStreamingAppend: false, forceVisualSync: false);
        }
    }

    /// <summary>Base directory or base URL used to resolve relative image destinations (<c>![alt](img.png)</c>).</summary>
    public string? ImageBasePath
    {
        get => _imageBasePath;
        set
        {
            if (string.Equals(_imageBasePath, value, StringComparison.Ordinal)) return;
            _imageBasePath = value;
            if (_parser.Document.Source.Length > 0)
            {
                RefreshVisualTree(new MarkdownSourceSpan(0, _parser.Document.Source.Length), isStreamingAppend: false, forceVisualSync: true);
            }
        }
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
            PropagateHighlightStyles(syncArena: true);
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
            EnsureTextBlockCaches();
            StringBuilder? sb = null;
            for (var i = 0; i < _visibleTextBlocks.Count; i++)
            {
                var part = _visibleTextBlocks[i].ActualSelectedText;
                if (string.IsNullOrEmpty(part)) continue;
                sb ??= new StringBuilder();
                if (sb.Length > 0) sb.Append('\n');
                sb.Append(part);
            }
            return sb is not null ? sb.ToString() : string.Empty;
        }
    }

    /// <summary>True when at least one visible text block currently holds a non-empty selection.</summary>
    public bool CanCopy
    {
        get
        {
            EnsureTextBlockCaches();
            for (var i = 0; i < _visibleTextBlocks.Count; i++)
            {
                var tb = _visibleTextBlocks[i];
                if (tb.IsVisible && tb.HasSelection)
                {
                    return true;
                }
            }
            return false;
        }
    }

    internal NodeArena? MountedArena => _mountedArena;
    internal RenderFramePipeline? RenderPipeline => _renderPipeline;
    internal RenderFramePipeline? EffectivePipeline => _renderPipeline ?? NodeImageBinding.TryGetPipeline(_mountedArena);
    internal IClipboard? EffectiveClipboard => Clipboard ?? InputServicesAmbient.TryGetClipboard(_mountedArena);

    /// <summary>Attaches an explicit <see cref="RenderFramePipeline"/> override (optional when mounted in standard WowUI hosts).</summary>
    public void AttachRenderPipeline(RenderFramePipeline? pipeline)
    {
        if (ReferenceEquals(_renderPipeline, pipeline)) return;
        _renderPipeline = pipeline;
        if (_mountedArena is not null)
        {
            SyncMountedArena(forceVisualSync: true);
        }
    }

    /// <summary>Appends a streaming Markdown chunk directly without requiring an external <see cref="ObservableStringBuilder"/>.</summary>
    public void AppendMarkdown(string? chunk)
    {
        if (string.IsNullOrEmpty(chunk)) return;
        if (_markdownBuilder is not null)
        {
            _markdownBuilder.Append(chunk);
            return;
        }

        var isStreamingAppend = _parser.Document.Source.Length > 0;
        var start = _parser.Document.Source.Length;
        _parser.AppendChunk(chunk);
        _markdown = _parser.Document.Source;
        RefreshVisualTree(new MarkdownSourceSpan(start, chunk.Length), isStreamingAppend, forceVisualSync: false);
    }

    /// <summary>Appends a streaming Markdown character span directly.</summary>
    public void AppendMarkdown(ReadOnlySpan<char> chunk)
    {
        if (chunk.IsEmpty) return;
        if (_markdownBuilder is not null)
        {
            _markdownBuilder.Append(chunk);
            return;
        }

        var isStreamingAppend = _parser.Document.Source.Length > 0;
        var start = _parser.Document.Source.Length;
        _parser.AppendChunk(chunk);
        _markdown = _parser.Document.Source;
        RefreshVisualTree(new MarkdownSourceSpan(start, chunk.Length), isStreamingAppend, forceVisualSync: false);
    }

    /// <summary>Clears all Markdown content from this renderer.</summary>
    public void ClearMarkdown()
    {
        if (_markdownBuilder is not null)
        {
            _markdownBuilder.Clear();
        }
        else
        {
            Markdown = string.Empty;
        }
    }

    /// <summary>Asynchronously streams token chunks from <paramref name="chunks"/> into this renderer.</summary>
    public async ValueTask StreamAsync(IAsyncEnumerable<string> chunks, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(chunks);
        await foreach (var chunk in chunks.WithCancellation(cancellationToken).ConfigureAwait(false))
        {
            AppendMarkdown(chunk);
        }
        _parser.Complete();
    }

    /// <summary>Asynchronously streams UTF-8 Markdown bytes from <paramref name="utf8Stream"/> into this renderer.</summary>
    public async ValueTask StreamAsync(Stream utf8Stream, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(utf8Stream);
        using var reader = new StreamReader(utf8Stream, Encoding.UTF8, detectEncodingFromByteOrderMarks: true, bufferSize: 8192, leaveOpen: true);
        var buffer = new char[4096];
        while (true)
        {
            var count = await reader.ReadAsync(buffer.AsMemory(), cancellationToken).ConfigureAwait(false);
            if (count == 0) break;
            AppendMarkdown(buffer.AsSpan(0, count));
        }
        _parser.Complete();
    }

    /// <summary>
    /// Returns all persistent document-content <see cref="MarkdownTextBlock"/> controls in document order.
    /// Works both before and after mounting to a <see cref="NodeArena"/>.
    /// </summary>
    public IEnumerable<MarkdownTextBlock> EnumerateTextBlocks()
    {
        EnsureTextBlockCaches();
        return _visibleTextBlocks;
    }

    /// <summary>
    /// Searches all declared text blocks using literal, whole-word, or regex matching, applies highlights,
    /// and retains the active search across subsequent streaming document updates.
    /// Invalid live-typed regex patterns safely clear highlights and return empty matches without throwing.
    /// </summary>
    public IReadOnlyList<TextSearchMatch> ApplyTextSearch(
        string query,
        TextSearchOptions options = TextSearchOptions.None,
        string? highlightName = null,
        int priority = 0)
    {
        _ = TryApplyTextSearch(query, out var matches, options, highlightName, priority);
        return matches;
    }

    /// <summary>
    /// Attempts to apply literal, whole-word, or regex search across all declared text blocks, returning
    /// <see langword="false"/> when <see cref="TextSearchOptions.Regex"/> is enabled and <paramref name="query"/>
    /// is an incomplete/invalid regular expression.
    /// </summary>
    public bool TryApplyTextSearch(
        string query,
        out IReadOnlyList<TextSearchMatch> matches,
        TextSearchOptions options = TextSearchOptions.None,
        string? highlightName = null,
        int priority = 0)
    {
        if (string.IsNullOrEmpty(query))
        {
            ClearTextSearch(highlightName);
            matches = ImmutableArray<TextSearchMatch>.Empty;
            return true;
        }

        var matcher = MarkdownTextProjector.CreateLiteralMatcher(query, options, out var isValid);
        if (!isValid)
        {
            ClearTextSearch(highlightName);
            matches = ImmutableArray<TextSearchMatch>.Empty;
            return false;
        }

        matches = ApplyTextSearch(matcher, highlightName, priority);
        return true;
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

        if (!string.Equals(_activeSearchHighlightName, name, StringComparison.Ordinal) && _activeSearchMatcher is not null)
        {
            ClearSearchHighlightsOnly(_activeSearchHighlightName);
        }

        _activeSearchMatcher = matcher;
        _activeSearchHighlightName = name;
        _activeSearchPriority = priority;
        return ExecuteActiveSearch(syncArena: true);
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
        EnsureTextBlockCaches();
        for (var i = 0; i < _visibleTextBlocks.Count; i++)
        {
            var block = _visibleTextBlocks[i];
            if (block.IsVisible)
            {
                block.SelectAll();
            }
        }
        SyncMountedTextBlocks();
        RaiseSelectionChanged();
        EffectivePipeline?.RequestFrame();
    }

    /// <summary>Selects a specific UTF-16 range inside <paramref name="block"/> and finishes its reveal animation.</summary>
    public void SelectRange(MarkdownTextBlock block, int start, int length)
    {
        ArgumentNullException.ThrowIfNull(block);
        EnsureTextBlockCaches();
        for (var i = 0; i < _allTextBlocks.Count; i++)
        {
            if (!ReferenceEquals(_allTextBlocks[i], block))
            {
                _allTextBlocks[i].ClearSelection();
            }
        }
        block.Select(start, length);
        SyncMountedTextBlocks();
        RaiseSelectionChanged();
        EffectivePipeline?.RequestFrame();
    }

    /// <summary>Selects a continuous text span across one or more visible blocks from <c>(startBlockIndex, startOffset)</c> to <c>(endBlockIndex, endOffset)</c>.</summary>
    public void SelectCrossBlockRange(int anchorBlockIndex, int anchorCharOffset, int focusBlockIndex, int focusCharOffset)
    {
        EnsureTextBlockCaches();
        if (_visibleTextBlocks.Count == 0)
        {
            return;
        }

        _revealController.FinishAll();
        var aBlock = Math.Clamp(anchorBlockIndex, 0, _visibleTextBlocks.Count - 1);
        var fBlock = Math.Clamp(focusBlockIndex, 0, _visibleTextBlocks.Count - 1);
        var minBlock = Math.Min(aBlock, fBlock);
        var maxBlock = Math.Max(aBlock, fBlock);

        for (var i = 0; i < _allTextBlocks.Count; i++)
        {
            if (!_allTextBlocks[i].IsVisible)
            {
                _allTextBlocks[i].ClearSelection();
            }
        }

        for (var i = 0; i < _visibleTextBlocks.Count; i++)
        {
            var tb = _visibleTextBlocks[i];
            if (i < minBlock || i > maxBlock)
            {
                tb.ClearSelection();
            }
            else if (aBlock == fBlock)
            {
                tb.SelectEndpoints(anchorCharOffset, focusCharOffset);
            }
            else if (i == aBlock)
            {
                if (aBlock < fBlock) tb.SelectEndpoints(anchorCharOffset, tb.Text.Length);
                else tb.SelectEndpoints(0, anchorCharOffset);
            }
            else if (i == fBlock)
            {
                if (aBlock < fBlock) tb.SelectEndpoints(0, focusCharOffset);
                else tb.SelectEndpoints(focusCharOffset, tb.Text.Length);
            }
            else
            {
                tb.SelectAll();
            }
        }

        SyncMountedTextBlocks();
        RaiseSelectionChanged();
        EffectivePipeline?.RequestFrame();
    }

    /// <summary>Clears selections across all declared text blocks (including hidden blocks).</summary>
    public void ClearSelection()
    {
        EnsureTextBlockCaches();
        var hadAny = false;
        for (var i = 0; i < _allTextBlocks.Count; i++)
        {
            if (_allTextBlocks[i].HasSelection)
            {
                _allTextBlocks[i].ClearSelection();
                hadAny = true;
            }
        }
        _selectionAnchorBlockIndex = -1;
        if (hadAny)
        {
            SyncMountedTextBlocks();
            RaiseSelectionChanged();
            EffectivePipeline?.RequestFrame();
        }
    }

    /// <summary>Copies <see cref="SelectedText"/> to <see cref="Clipboard"/> (or ambient clipboard) after raising <see cref="CopyingToClipboard"/>.</summary>
    public bool Copy(IClipboard? clipboardOverride = null)
    {
        var text = SelectedText;
        if (string.IsNullOrEmpty(text))
        {
            return false;
        }

        var args = new CodeBlockCopyEventArgs(text);
        RaiseCopyingToClipboard(this, args);
        if (args.Handled)
        {
            return true;
        }

        var target = clipboardOverride ?? EffectiveClipboard;
        return target is not null && target.SetText(text);
    }

    /// <summary>Asynchronously copies <see cref="SelectedText"/> to <see cref="Clipboard"/> (or ambient clipboard).</summary>
    public async ValueTask<bool> CopyAsync(IClipboard? clipboardOverride = null, CancellationToken cancellationToken = default)
    {
        var text = SelectedText;
        if (string.IsNullOrEmpty(text))
        {
            return false;
        }

        var args = new CodeBlockCopyEventArgs(text);
        RaiseCopyingToClipboard(this, args);
        if (args.Handled)
        {
            return true;
        }

        var target = clipboardOverride ?? EffectiveClipboard;
        return target is not null && await target.SetTextAsync(text, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Advances streaming reveal animations by <paramref name="delta"/> (deterministic for both frame loops and unit tests).
    /// Returns <see langword="true"/> if any visual state changed.
    /// </summary>
    public bool AdvanceStreamingReveal(TimeSpan delta)
    {
        _lastRevealTimestamp = ResolveActiveClock().GetTimestamp();
        var changed = _revealController.Advance(delta);
        if (changed)
        {
            SyncMountedTextBlocks();
            EffectivePipeline?.RequestFrame();
        }
        return changed;
    }

    /// <summary>Invokes link activation on <paramref name="link"/> (raising <see cref="LinkClick"/>, <see cref="LinkCommand"/>, <see cref="OpeningHyperlink"/>, and optional safe browser launch).</summary>
    public LinkClickedEventArgs ActivateLink(Link link)
    {
        ArgumentNullException.ThrowIfNull(link);
        var clickArgs = new LinkClickedEventArgs(link.HRef, link.RawHref, link.LabelText, link.Title);
        RouteLinkActivation(clickArgs);
        return clickArgs;
    }

    /// <inheritdoc />
    public void ApplyTheme(NodeArena arena, in ResolvedTheme theme, StyleSheetCache cache)
    {
        ArgumentNullException.ThrowIfNull(arena);
        ArgumentNullException.ThrowIfNull(cache);
        var resolved = MarkdownTheme.FromResolvedTheme(in theme);
        if (_theme == resolved)
        {
            return;
        }
        _theme = resolved;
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
        _mountedScheduler = ReactiveScheduler.Current;
        _mountedUiThreadId = Environment.CurrentManagedThreadId;

        if (!_hasExplicitTheme && ThemeAmbient.TryGet(arena, out var ambientTheme, out _))
        {
            _theme = MarkdownTheme.FromResolvedTheme(in ambientTheme);
        }

        var root = ctx.CreateElement(ElementTag.Div, "MarkdownRenderer");
        _documentNode.Control.AttachNode(arena, root);

        arena.AddEventListener(root, EventKind.KeyDown, OnRootKeyDown);
        arena.AddEventListener(root, EventKind.PointerDown, OnRootPointerDown);
        arena.AddEventListener(root, EventKind.PointerMove, OnRootPointerMove);
        arena.AddEventListener(root, EventKind.PointerUp, OnRootPointerUp);
        arena.AddEventListener(root, EventKind.PointerLeave, OnRootPointerLeave);
        arena.AddEventListener(root, EventKind.DoubleClick, OnRootDoubleClick);

        disposables.Add(new ActionDisposable(() =>
        {
            DetachWindowRootHooks(arena);
            if (arena.IsAlive(root))
            {
                arena.RemoveEventListener(root, EventKind.KeyDown, OnRootKeyDown);
                arena.RemoveEventListener(root, EventKind.PointerDown, OnRootPointerDown);
                arena.RemoveEventListener(root, EventKind.PointerMove, OnRootPointerMove);
                arena.RemoveEventListener(root, EventKind.PointerUp, OnRootPointerUp);
                arena.RemoveEventListener(root, EventKind.PointerLeave, OnRootPointerLeave);
                arena.RemoveEventListener(root, EventKind.DoubleClick, OnRootDoubleClick);
            }
        }));

        SyncMountedArena(forceVisualSync: true);
        ScheduleStreamingRevealIfNeeded();
        return root;
    }

    /// <inheritdoc />
    protected override void OnUnmounting()
    {
        if (_mountedArena is not null)
        {
            DetachWindowRootHooks(_mountedArena);
        }
        ClearHoveredLink();
        _isDraggingSelection = false;
        _isInteractionActive = false;
        _mountedArena = null;
        _mountedScheduler = null;
        _mountedUiThreadId = 0;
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
            UnwireAllRemainingControls();
            _visibleTextBlocks.Clear();
            _allTextBlocks.Clear();
            _revealController.Clear();
            _mountedArena = null;
            _mountedScheduler = null;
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

    internal void UnwireCodeBlockEvents(CodeBlock codeBlock)
    {
        if (_wiredCodeBlocks.Remove(codeBlock))
        {
            codeBlock.CopyingToClipboard -= OnChildCopyingToClipboard;
        }
    }

    internal void WireMermaidBlockEvents(MermaidBlockNode mermaidBlock)
    {
        if (_wiredMermaidBlocks.Add(mermaidBlock))
        {
            mermaidBlock.CopyingToClipboard += OnChildCopyingToClipboard;
        }
    }

    internal void UnwireMermaidBlockEvents(MermaidBlockNode mermaidBlock)
    {
        if (_wiredMermaidBlocks.Remove(mermaidBlock))
        {
            mermaidBlock.CopyingToClipboard -= OnChildCopyingToClipboard;
        }
    }

    internal void UnwireTextBlockEvents(MarkdownTextBlock tb)
    {
        if (_wiredTextBlocks.Remove(tb))
        {
            tb.LinkClick -= OnChildLinkClick;
            tb.LinkContextRequested -= OnChildLinkContextRequested;
            tb.CopyingToClipboard -= OnChildCopyingToClipboard;
            tb.VisibilityChangedCallback = null;
            tb.SuppressClickPredicate = null;
        }
        if (ReferenceEquals(_hoveredLinkBlock, tb))
        {
            _hoveredLinkBlock = null;
        }
        _textBlockCacheDirty = true;
    }

    internal void HandleTaskItemToggle(ListItemBlockNode itemNode)
    {
        var args = new TaskListItemToggledEventArgs(itemNode, itemNode.SourceSpan, itemNode.IsChecked, !itemNode.IsChecked);
        TaskItemToggled?.Invoke(this, args);
        OnTaskItemToggled?.Invoke(args);

        if (!args.Handled && _autoUpdateMarkdownOnTaskToggle)
        {
            if (_markdownBuilder is not null)
            {
                _ = args.TryApplyTo(_markdownBuilder);
            }
            else if (!string.IsNullOrEmpty(_markdown))
            {
                Markdown = args.ApplyTo(_markdown);
            }
        }
    }

    internal void NotifyMarkdownVisualContentChanged()
    {
        _textBlockCacheDirty = true;
        InvalidateRenderedTextProjection();
        RaiseSelectionChanged();
        EffectivePipeline?.RequestFrame();
    }

    internal void NotifyImageLoaded(InlineImage image, MarkdownImageData? data)
    {
        void SyncArenaImagesOnUi()
        {
            var shouldSyncNow = false;
            lock (_imageSyncGate)
            {
                if (_isSyncingArena)
                {
                    _pendingDeferredImageSync = true;
                }
                else
                {
                    shouldSyncNow = true;
                }
            }

            if (shouldSyncNow && _mountedArena is not null)
            {
                var activePipeline = EffectivePipeline;
                SyncMountedImagesRecursive(_documentNode, _mountedArena, activePipeline, _theme);
                activePipeline?.RequestFrame();
            }
        }

        if (UiDispatcher is not null && !UiDispatcher.CheckAccess())
        {
            UiDispatcher.Post(() =>
            {
                SyncArenaImagesOnUi();
                ImageLoaded?.Invoke(image, data);
                OnImageLoaded?.Invoke(image, data);
            });
            return;
        }

        var pipeline = EffectivePipeline;
        if (pipeline is not null && !pipeline.CheckUiAccess())
        {
            pipeline.PostToUiThread(SyncArenaImagesOnUi);
            ImageLoaded?.Invoke(image, data);
            OnImageLoaded?.Invoke(image, data);
            return;
        }

        if (_mountedScheduler is not null && !_mountedScheduler.CheckAccess())
        {
            _mountedScheduler.PostToFrame(SyncArenaImagesOnUi);
            pipeline?.RequestFrame();
            ImageLoaded?.Invoke(image, data);
            OnImageLoaded?.Invoke(image, data);
            return;
        }

        if (_mountedUiThreadId != 0 && Environment.CurrentManagedThreadId != _mountedUiThreadId)
        {
            lock (_imageSyncGate)
            {
                _pendingDeferredImageSync = true;
            }
            ImageLoaded?.Invoke(image, data);
            OnImageLoaded?.Invoke(image, data);
            return;
        }

        SyncArenaImagesOnUi();
        ImageLoaded?.Invoke(image, data);
        OnImageLoaded?.Invoke(image, data);
    }

    private static void SyncMountedImagesRecursive(BlockNode node, NodeArena arena, RenderFramePipeline? pipeline, MarkdownTheme theme)
    {
        if (node is ParagraphBlockNode para)
        {
            para.SyncLoadedImages(arena, pipeline, theme);
            return;
        }
        if (node is DocumentNode doc)
        {
            for (var i = 0; i < doc.Children.Count; i++) SyncMountedImagesRecursive(doc.Children[i], arena, pipeline, theme);
        }
        else if (node is QuoteBlockNode q)
        {
            for (var i = 0; i < q.Children.Count; i++) SyncMountedImagesRecursive(q.Children[i], arena, pipeline, theme);
        }
        else if (node is AlertBlockNode a)
        {
            for (var i = 0; i < a.Children.Count; i++) SyncMountedImagesRecursive(a.Children[i], arena, pipeline, theme);
        }
        else if (node is ListBlockNode l)
        {
            for (var i = 0; i < l.Children.Count; i++) SyncMountedImagesRecursive(l.Children[i], arena, pipeline, theme);
        }
        else if (node is ListItemBlockNode li)
        {
            for (var i = 0; i < li.Children.Count; i++) SyncMountedImagesRecursive(li.Children[i], arena, pipeline, theme);
        }
        else if (node is FootnoteBlockNode fn)
        {
            for (var i = 0; i < fn.Children.Count; i++) SyncMountedImagesRecursive(fn.Children[i], arena, pipeline, theme);
        }
    }

    private void OnBuilderChanged(in ObservableStringBuilderChangedEventArgs e)
    {
        var isStreamingAppend = e.ChangeKind == ObservableStringChangeKind.Append && e.StartIndex > 0;
        _parser.ApplyChange(in e);
        var clampedStart = Math.Clamp(e.StartIndex, 0, _parser.Document.Source.Length);
        var clampedLen = Math.Clamp(e.Length, 0, Math.Max(0, _parser.Document.Source.Length - clampedStart));
        RefreshVisualTree(new MarkdownSourceSpan(clampedStart, clampedLen), isStreamingAppend, forceVisualSync: false);
    }

    private void RefreshVisualTree(MarkdownSourceSpan changedSpan, bool isStreamingAppend, bool forceVisualSync)
    {
        var ctx = new MarkdownNodeUpdateContext(this, _parser.Document, _theme, changedSpan)
        {
            ForceVisualSync = forceVisualSync
        };

        _ = _documentNode.Update(_parser.Document, ctx);
        _textBlockCacheDirty = true;
        EnsureTextBlockCaches();

        WireTextBlockEvents();
        if (_highlightStyles is not null)
        {
            PropagateHighlightStyles(syncArena: false);
        }

        if (_activeSearchMatcher is not null)
        {
            _ = ExecuteActiveSearch(syncArena: false);
        }

        _revealController.OnDocumentUpdated(_visibleTextBlocks, isStreamingAppend);
        SyncMountedTextBlocks();
        InvalidateRenderedTextProjection();
        ScheduleStreamingRevealIfNeeded();

        PropertyChanged?.Invoke(this, DocumentChangedArgs);
        RaiseSelectionChanged();
        EffectivePipeline?.RequestFrame();
    }

    private void SyncMountedArena(bool forceVisualSync)
    {
        if (_mountedArena is null) return;
        lock (_imageSyncGate)
        {
            _isSyncingArena = true;
        }

        try
        {
            var ctx = new MarkdownNodeUpdateContext(this, _parser.Document, _theme, MarkdownSourceSpan.Empty)
            {
                ForceVisualSync = forceVisualSync
            };
            _documentNode.SyncArena(ctx);
            _textBlockCacheDirty = true;
            SyncMountedTextBlocks();
        }
        finally
        {
            bool flushImages;
            lock (_imageSyncGate)
            {
                _isSyncingArena = false;
                flushImages = _pendingDeferredImageSync;
                _pendingDeferredImageSync = false;
            }
            if (flushImages && _mountedArena is not null)
            {
                var pipeline = EffectivePipeline;
                SyncMountedImagesRecursive(_documentNode, _mountedArena, pipeline, _theme);
                pipeline?.RequestFrame();
            }
        }
    }

    private void EnsureTextBlockCaches()
    {
        if (!_textBlockCacheDirty)
        {
            return;
        }
        _textBlockCacheDirty = false;
        _visibleTextBlocks.Clear();
        _allTextBlocks.Clear();
        _documentNode.CollectTextBlocks(_visibleTextBlocks, includeHidden: false);
        _documentNode.CollectTextBlocks(_allTextBlocks, includeHidden: true);
    }

    private void WireTextBlockEvents()
    {
        for (var i = 0; i < _allTextBlocks.Count; i++)
        {
            var tb = _allTextBlocks[i];
            if (_wiredTextBlocks.Add(tb))
            {
                tb.LinkClick += OnChildLinkClick;
                tb.LinkContextRequested += OnChildLinkContextRequested;
                tb.CopyingToClipboard += OnChildCopyingToClipboard;
                tb.VisibilityChangedCallback = NotifyMarkdownVisualContentChanged;
                tb.SuppressClickPredicate = () => _suppressNextClickAfterDrag;
            }
        }
    }

    private void UnwireAllRemainingControls()
    {
        foreach (var tb in _wiredTextBlocks)
        {
            tb.LinkClick -= OnChildLinkClick;
            tb.LinkContextRequested -= OnChildLinkContextRequested;
            tb.CopyingToClipboard -= OnChildCopyingToClipboard;
            tb.VisibilityChangedCallback = null;
            tb.SuppressClickPredicate = null;
        }
        _wiredTextBlocks.Clear();

        foreach (var cb in _wiredCodeBlocks)
        {
            cb.CopyingToClipboard -= OnChildCopyingToClipboard;
        }
        _wiredCodeBlocks.Clear();

        foreach (var mb in _wiredMermaidBlocks)
        {
            mb.CopyingToClipboard -= OnChildCopyingToClipboard;
        }
        _wiredMermaidBlocks.Clear();
    }

    private void PropagateHighlightStyles(bool syncArena)
    {
        EnsureTextBlockCaches();
        for (var i = 0; i < _allTextBlocks.Count; i++)
        {
            _allTextBlocks[i].HighlightStyles = _highlightStyles;
        }
        if (syncArena)
        {
            SyncMountedTextBlocks();
            EffectivePipeline?.RequestFrame();
        }
    }

    private void OnHighlightStylesChanged()
    {
        SyncMountedTextBlocks();
        EffectivePipeline?.RequestFrame();
    }

    private ImmutableArray<TextSearchMatch> ExecuteActiveSearch(bool syncArena)
    {
        if (_activeSearchMatcher is null)
        {
            return ImmutableArray<TextSearchMatch>.Empty;
        }

        EnsureTextBlockCaches();
        var matches = new List<TextSearchMatch>();
        var localRanges = new List<TextHighlightRange>(4);
        for (var i = 0; i < _visibleTextBlocks.Count; i++)
        {
            var block = _visibleTextBlocks[i];
            localRanges.Clear();
            var found = _activeSearchMatcher(block, block.Text);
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

        if (syncArena)
        {
            SyncMountedTextBlocks();
            EffectivePipeline?.RequestFrame();
        }
        return matches.ToImmutableArray();
    }

    private void ClearSearchHighlightsOnly(string highlightName)
    {
        EnsureTextBlockCaches();
        for (var i = 0; i < _allTextBlocks.Count; i++)
        {
            _allTextBlocks[i].RemoveHighlights(highlightName);
        }
        SyncMountedTextBlocks();
        EffectivePipeline?.RequestFrame();
    }

    private void SyncMountedTextBlocks()
    {
        if (_mountedArena is null) return;
        EnsureTextBlockCaches();
        var pipeline = EffectivePipeline;
        for (var i = 0; i < _allTextBlocks.Count; i++)
        {
            var tb = _allTextBlocks[i];
            if (tb.IsHostingImageOnlyStack)
            {
                continue;
            }
            if (!tb.EffectiveTextNodeId.IsNone && _mountedArena.IsAlive(tb.EffectiveTextNodeId))
            {
                var hasProseChild = tb.EffectiveTextNodeId != tb.NodeId;
                tb.SyncToArena(
                    _mountedArena,
                    pipeline,
                    _theme,
                    hasProseChild ? tb.EffectiveTextNodeId : NodeId.None,
                    omitLoadedImageAlt: hasProseChild);
            }
        }
    }

    private void InvalidateRenderedTextProjection()
    {
        _projectionDirty = true;
        if (PropertyChanged is not null)
        {
            MaterializeRenderedTextProjection();
            PropertyChanged.Invoke(this, RenderedTextProjectionChangedArgs);
        }
    }

    private void MaterializeRenderedTextProjection()
    {
        _projectionDirty = false;
        EnsureTextBlockCaches();
        if (_visibleTextBlocks.Count == 0)
        {
            _renderedTextProjection = new RenderedTextProjection(
                _parser.Document.SourceVersion,
                ImmutableArray<MarkdownTextBuffer>.Empty,
                string.Empty);
            return;
        }

        var buffers = ImmutableArray.CreateBuilder<MarkdownTextBuffer>(_visibleTextBlocks.Count);
        var full = new StringBuilder();
        var index = 0;
        for (var i = 0; i < _visibleTextBlocks.Count; i++)
        {
            var tb = _visibleTextBlocks[i];
            if (!tb.IsVisible) continue;
            if (buffers.Count > 0) full.Append('\n');
            full.Append(tb.Text);
            buffers.Add(new MarkdownTextBuffer(tb.Text, tb.SourceSpan, index++));
        }

        _renderedTextProjection = new RenderedTextProjection(
            _parser.Document.SourceVersion,
            buffers.ToImmutable(),
            full.ToString());
    }

    // Self-driving streaming reveal loop (zero overhead when idle)
    private TimeProvider ResolveActiveClock()
        => _timeProvider ?? EffectivePipeline?.AnimationClock ?? TimeProvider.System;

    private void ScheduleStreamingRevealIfNeeded()
    {
        if (!_revealController.HasActiveAnimations || _revealFrameQueued || _mountedArena is null)
        {
            return;
        }

        var scheduler = _mountedScheduler ?? ReactiveScheduler.Current;
        if (scheduler is null)
        {
            return;
        }

        _revealFrameQueued = true;
        _lastRevealTimestamp = ResolveActiveClock().GetTimestamp();
        scheduler.PostToFrame(OnAutoRevealFrameTick);
        EffectivePipeline?.RequestFrame();
    }

    private void OnAutoRevealFrameTick()
    {
        _revealFrameQueued = false;
        if (_mountedArena is null || !_revealController.HasActiveAnimations)
        {
            return;
        }

        var clock = ResolveActiveClock();
        var now = clock.GetTimestamp();
        var elapsed = clock.GetElapsedTime(_lastRevealTimestamp, now);
        _lastRevealTimestamp = now;

        if (elapsed > TimeSpan.Zero)
        {
            // Cap single-frame step so background tab stalls don't overshoot wildly
            var step = elapsed > TimeSpan.FromMilliseconds(100) ? TimeSpan.FromMilliseconds(100) : elapsed;
            _ = AdvanceStreamingReveal(step);
        }

        if (_revealController.HasActiveAnimations && _mountedArena is not null)
        {
            var scheduler = _mountedScheduler ?? ReactiveScheduler.Current;
            if (scheduler is not null)
            {
                _revealFrameQueued = true;
                scheduler.PostToFrame(OnAutoRevealFrameTick);
                EffectivePipeline?.RequestFrame();
            }
        }
    }

    // Hyperlink routing & safe external navigation
    private void OnChildLinkClick(object? sender, LinkClickedEventArgs e) => RouteLinkActivation(e);

    private void RouteLinkActivation(LinkClickedEventArgs e)
    {
        LinkClick?.Invoke(this, e);
        OnLinkClick?.Invoke(e);

        if (!e.Handled && LinkCommand is not null && LinkCommand.CanExecute(e))
        {
            LinkCommand.Execute(e);
            e.Handled = true;
        }

        if (!e.Handled && (OpeningHyperlink is not null || OnOpeningHyperlink is not null || _autoOpenHyperlinks))
        {
            var openArgs = new OpeningHyperlinkEventArgs(e.HRef, e.RawHref, e.Text, e.Title);
            OpeningHyperlink?.Invoke(this, openArgs);
            OnOpeningHyperlink?.Invoke(openArgs);
            e.Handled = openArgs.Handled;

            if (!openArgs.Handled && _autoOpenHyperlinks && TryResolveSafeExternalUri(e.HRef, e.RawHref, out var safeUri))
            {
                if (HyperlinkLauncher is not null)
                {
                    HyperlinkLauncher(safeUri);
                    e.Handled = true;
                }
                else if (TryLaunchSystemBrowser(safeUri))
                {
                    e.Handled = true;
                }
            }
        }
    }

    /// <summary>
    /// Validates that <paramref name="href"/> / <paramref name="rawHref"/> resolves to an absolute URI using
    /// an allowlisted external navigation scheme (<c>http</c>, <c>https</c>, or <c>mailto</c>), rejecting
    /// local file or script execution schemes (<c>file://</c>, <c>javascript:</c>, etc.).
    /// </summary>
    public static bool TryResolveSafeExternalUri(Uri? href, string? rawHref, out Uri safeUri)
    {
        safeUri = null!;
        var candidate = href;
        if (candidate is null || !candidate.IsAbsoluteUri)
        {
            if (string.IsNullOrWhiteSpace(rawHref) || !Uri.TryCreate(rawHref.Trim(), UriKind.Absolute, out candidate))
            {
                return false;
            }
        }

        // Strict allowlist blocking file://, javascript:, cmd:, ms-msdt:, etc.
        if (candidate.Scheme.Equals(Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase)
            || candidate.Scheme.Equals(Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase)
            || candidate.Scheme.Equals(Uri.UriSchemeMailto, StringComparison.OrdinalIgnoreCase))
        {
            safeUri = candidate;
            return true;
        }

        return false;
    }

    private static bool TryLaunchSystemBrowser(Uri safeUri)
    {
        try
        {
            if (OperatingSystem.IsWindows())
            {
                _ = Process.Start(new ProcessStartInfo(safeUri.AbsoluteUri) { UseShellExecute = true });
                return true;
            }
            if (OperatingSystem.IsMacOS())
            {
                var psi = new ProcessStartInfo("open") { UseShellExecute = false };
                psi.ArgumentList.Add(safeUri.AbsoluteUri);
                _ = Process.Start(psi);
                return true;
            }
            if (OperatingSystem.IsLinux())
            {
                var psi = new ProcessStartInfo("xdg-open") { UseShellExecute = false };
                psi.ArgumentList.Add(safeUri.AbsoluteUri);
                _ = Process.Start(psi);
                return true;
            }
        }
        catch
        {
            // Ignore missing desktop browser in headless/container environments.
        }
        return false;
    }

    private void OnChildLinkContextRequested(object? sender, LinkClickedEventArgs e)
    {
        LinkContextRequested?.Invoke(sender ?? this, e);
        OnLinkContextRequested?.Invoke(e);
    }

    private void OnChildCopyingToClipboard(object? sender, CodeBlockCopyEventArgs e)
        => RaiseCopyingToClipboard(sender ?? this, e);

    private void RaiseCopyingToClipboard(object sender, CodeBlockCopyEventArgs e)
    {
        CopyingToClipboard?.Invoke(sender, e);
        OnCopyingToClipboard?.Invoke(e);
    }

    // Interactive pointer selection, link hover & scoped keyboard shortcuts
    private void OnWindowRootPointerDownCapture(RoutedEvent e)
    {
        var arena = _mountedArena;
        if (arena is null || RootNode.IsNone || !arena.IsAlive(RootNode))
        {
            return;
        }

        var insideSelf = IsDescendantOrSelf(arena, e.Target, RootNode);
        _isInteractionActive = insideSelf;
        if (!insideSelf && e.PointerButton == 0 && CanCopy)
        {
            ClearSelection();
        }
    }

    private void OnWindowRootKeyDownBubble(RoutedEvent e)
    {
        if (!_isInteractionActive || e.IsDefaultPrevented || _mountedArena is null)
        {
            return;
        }

        // Never hijack Ctrl+A / Ctrl+C when the key event originated inside a text input control
        if (!e.Target.IsNone && _mountedArena.IsAlive(e.Target) && _mountedArena.GetTag(e.Target) == ElementTag.Input)
        {
            return;
        }

        HandleShortcutKeyDown(e);
    }

    private void OnRootKeyDown(RoutedEvent e) => HandleShortcutKeyDown(e);

    private void HandleShortcutKeyDown(RoutedEvent e)
    {
        if (!_enableTextSelection) return;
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

    private void EnsureWindowRootHooks(NodeArena arena)
    {
        var selfRoot = _documentNode.Control.NodeId;
        if (selfRoot.IsNone || !arena.IsAlive(selfRoot))
        {
            return;
        }

        var treeRoot = FindTreeRoot(arena, selfRoot);
        if (treeRoot.IsNone || treeRoot == selfRoot || treeRoot == _hookedTreeRoot)
        {
            return;
        }

        DetachWindowRootHooks(arena);
        _hookedTreeRoot = treeRoot;
        arena.AddEventListener(treeRoot, EventKind.PointerDown, OnWindowRootPointerDownCapture, useCapture: true);
        arena.AddEventListener(treeRoot, EventKind.KeyDown, OnWindowRootKeyDownBubble);
    }

    private void DetachWindowRootHooks(NodeArena arena)
    {
        if (!_hookedTreeRoot.IsNone && arena.IsAlive(_hookedTreeRoot))
        {
            arena.RemoveEventListener(_hookedTreeRoot, EventKind.PointerDown, OnWindowRootPointerDownCapture, useCapture: true);
            arena.RemoveEventListener(_hookedTreeRoot, EventKind.KeyDown, OnWindowRootKeyDownBubble);
        }
        _hookedTreeRoot = NodeId.None;
    }

    private void OnRootPointerDown(RoutedEvent e)
    {
        if (_mountedArena is not null)
        {
            EnsureWindowRootHooks(_mountedArena);
        }
        _isInteractionActive = true;
        _suppressNextClickAfterDrag = false;
        if (!_enableTextSelection || e.PointerButton != 0 || _mountedArena is null)
        {
            return;
        }

        if (IsInsideInteractiveButton(_mountedArena, e.Target, RootNode))
        {
            return;
        }

        if (!TryLocateTextPosition(e.PointerX, e.PointerY, out var blockIdx, out var charOffset))
        {
            if ((e.Modifiers & KeyModifiers.Shift) == 0)
            {
                ClearSelection();
            }
            return;
        }

        if ((e.Modifiers & KeyModifiers.Shift) != 0 && _selectionAnchorBlockIndex >= 0)
        {
            SelectCrossBlockRange(_selectionAnchorBlockIndex, _selectionAnchorCharOffset, blockIdx, charOffset);
            _isDraggingSelection = true;
            _didDragSelect = true;
            return;
        }

        if (CanCopy)
        {
            ClearSelection();
        }

        _selectionAnchorBlockIndex = blockIdx;
        _selectionAnchorCharOffset = charOffset;
        _dragStartX = e.PointerX;
        _dragStartY = e.PointerY;
        _isDraggingSelection = true;
        _didDragSelect = false;
    }

    private void OnRootPointerMove(RoutedEvent e)
    {
        var arena = _mountedArena;
        if (arena is null) return;

        if (_isDraggingSelection && _enableTextSelection && _selectionAnchorBlockIndex >= 0)
        {
            var dx = e.PointerX - _dragStartX;
            var dy = e.PointerY - _dragStartY;
            if (!_didDragSelect && (dx * dx + dy * dy) < 9f)
            {
                return;
            }

            if (TryLocateTextPosition(e.PointerX, e.PointerY, out var focusBlock, out var focusOffset))
            {
                _didDragSelect = true;
                SelectCrossBlockRange(_selectionAnchorBlockIndex, _selectionAnchorCharOffset, focusBlock, focusOffset);
            }
            return;
        }

        UpdateLinkHoverAtPoint(arena, e.PointerX, e.PointerY);
    }

    private void OnRootPointerUp(RoutedEvent e)
    {
        if (e.PointerButton != 0)
        {
            return;
        }

        if (_isDraggingSelection)
        {
            _isDraggingSelection = false;
            _suppressNextClickAfterDrag = _didDragSelect && CanCopy;
            _didDragSelect = false;
        }
    }

    private void OnRootPointerLeave(RoutedEvent e)
    {
        _ = e;
        ClearHoveredLink();
    }

    private void OnRootDoubleClick(RoutedEvent e)
    {
        if (!_enableTextSelection || e.PointerButton != 0 || _mountedArena is null)
        {
            return;
        }
        if (IsInsideInteractiveButton(_mountedArena, e.Target, RootNode))
        {
            return;
        }

        if (TryLocateTextPosition(e.PointerX, e.PointerY, out var blockIdx, out var charOffset))
        {
            EnsureTextBlockCaches();
            if ((uint)blockIdx < (uint)_visibleTextBlocks.Count)
            {
                var target = _visibleTextBlocks[blockIdx];
                for (var i = 0; i < _allTextBlocks.Count; i++)
                {
                    if (!ReferenceEquals(_allTextBlocks[i], target))
                    {
                        _allTextBlocks[i].ClearSelection();
                    }
                }
                target.SelectWordAt(charOffset);
                _selectionAnchorBlockIndex = blockIdx;
                _selectionAnchorCharOffset = target.SelectionStart;
                SyncMountedTextBlocks();
                RaiseSelectionChanged();
                EffectivePipeline?.RequestFrame();
            }
        }
    }

    private void UpdateLinkHoverAtPoint(NodeArena arena, float viewportX, float viewportY)
    {
        EnsureTextBlockCaches();
        var pipeline = EffectivePipeline;
        MarkdownTextBlock? nextBlock = null;
        Link? nextLink = null;

        for (var i = 0; i < _visibleTextBlocks.Count; i++)
        {
            var tb = _visibleTextBlocks[i];
            if (tb.Links.Count == 0) continue;
            var hit = tb.HitTestLinkAtViewportPoint(arena, pipeline, viewportX, viewportY);
            if (hit is not null)
            {
                nextBlock = tb;
                nextLink = hit;
                break;
            }
        }

        var changed = false;
        if (_hoveredLinkBlock is not null && !ReferenceEquals(_hoveredLinkBlock, nextBlock))
        {
            changed |= _hoveredLinkBlock.UpdateHoveredLink(null, arena, pipeline, _theme);
        }
        if (nextBlock is not null)
        {
            changed |= nextBlock.UpdateHoveredLink(nextLink, arena, pipeline, _theme);
        }
        _hoveredLinkBlock = nextLink is not null ? nextBlock : null;

        if (changed)
        {
            pipeline?.RequestFrame();
        }
    }

    private void ClearHoveredLink()
    {
        if (_hoveredLinkBlock is not null)
        {
            var pipeline = EffectivePipeline;
            if (_hoveredLinkBlock.UpdateHoveredLink(null, _mountedArena, pipeline, _theme))
            {
                pipeline?.RequestFrame();
            }
            _hoveredLinkBlock = null;
        }
    }

    private bool TryLocateTextPosition(float viewportX, float viewportY, out int blockIndex, out int charOffset)
    {
        blockIndex = -1;
        charOffset = 0;
        var arena = _mountedArena;
        var pipeline = EffectivePipeline;
        if (arena is null || pipeline is null)
        {
            return false;
        }

        EnsureTextBlockCaches();
        if (_visibleTextBlocks.Count == 0)
        {
            return false;
        }

        var bestIdx = -1;
        var bestDistY = float.PositiveInfinity;
        var bestDistX = float.PositiveInfinity;

        for (var i = 0; i < _visibleTextBlocks.Count; i++)
        {
            var tb = _visibleTextBlocks[i];
            var node = tb.EffectiveTextNodeId;
            if (node.IsNone || !arena.IsAlive(node)) continue;
            var box = MarkdownTextBlock.GetViewportAdjustedBorderBox(arena, node);
            if (box.Width <= 0f && box.Height <= 0f) continue;

            var dy = viewportY < box.Y
                ? box.Y - viewportY
                : (viewportY > box.Y + box.Height ? viewportY - (box.Y + box.Height) : 0f);
            var dx = viewportX < box.X
                ? box.X - viewportX
                : (viewportX > box.X + box.Width ? viewportX - (box.X + box.Width) : 0f);

            if (dy < bestDistY || (MathF.Abs(dy - bestDistY) < 0.5f && dx < bestDistX))
            {
                bestDistY = dy;
                bestDistX = dx;
                bestIdx = i;
                if (dy == 0f && dx == 0f)
                {
                    break;
                }
            }
        }

        if (bestIdx < 0)
        {
            return false;
        }

        var chosen = _visibleTextBlocks[bestIdx];
        var chosenNode = chosen.EffectiveTextNodeId;
        var chosenBox = MarkdownTextBlock.GetViewportAdjustedBorderBox(arena, chosenNode);
        blockIndex = bestIdx;

        if (viewportY < chosenBox.Y - 4f)
        {
            charOffset = 0;
        }
        else if (viewportY > chosenBox.Y + chosenBox.Height + 4f)
        {
            charOffset = chosen.Text.Length;
        }
        else
        {
            charOffset = Math.Clamp(pipeline.HitTestTextCaret(chosenNode, viewportX, viewportY), 0, chosen.Text.Length);
        }

        return true;
    }

    private static NodeId FindTreeRoot(NodeArena arena, NodeId start)
    {
        var cur = start;
        while (!cur.IsNone && arena.IsAlive(cur))
        {
            var parent = arena.GetTopology(cur).Parent;
            if (parent.IsNone || !arena.IsAlive(parent))
            {
                return cur;
            }
            cur = parent;
        }
        return start;
    }

    private static bool IsDescendantOrSelf(NodeArena arena, NodeId candidate, NodeId ancestor)
    {
        var cur = candidate;
        while (!cur.IsNone && arena.IsAlive(cur))
        {
            if (cur == ancestor) return true;
            cur = arena.GetTopology(cur).Parent;
        }
        return false;
    }

    private static bool IsInsideInteractiveButton(NodeArena arena, NodeId target, NodeId stopAt)
    {
        var cur = target;
        while (!cur.IsNone && cur != stopAt && arena.IsAlive(cur))
        {
            if (arena.GetTag(cur) == ElementTag.Button) return true;
            cur = arena.GetTopology(cur).Parent;
        }
        return false;
    }

    private void RaiseSelectionChanged()
    {
        PropertyChanged?.Invoke(this, SelectedTextChangedArgs);
        PropertyChanged?.Invoke(this, CanCopyChangedArgs);
    }
}
