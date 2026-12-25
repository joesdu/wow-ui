using System.Collections.Immutable;
using System.Text;
using System.Windows.Input;
using WowUI.Core;
using WowUI.Layout;
using WowUI.Platform.Abstractions;
using WowUI.Rendering.Abstractions;
using WowUI.Style;

namespace WowUI.LiveMarkdown;

/// <summary>Theme palette governing how <see cref="MarkdownRenderer"/> styles blocks, inlines, alerts, and tables.</summary>
public sealed record MarkdownTheme(
    bool IsDark,
    ColorRgba Foreground,
    ColorRgba MutedForeground,
    ColorRgba LinkColor,
    ColorRgba LinkHoverColor,
    ColorRgba InlineCodeBackground,
    ColorRgba InlineCodeForeground,
    ColorRgba InlineCodeBorder,
    ColorRgba QuoteBarColor,
    ColorRgba QuoteBackground,
    ColorRgba DividerColor,
    ColorRgba TableBorderColor,
    ColorRgba TableHeaderBackground,
    ColorRgba TableStripeBackground,
    ColorRgba SelectionBackground,
    ColorRgba CheckboxCheckedBackground,
    ColorRgba CheckboxBorderColor,
    ColorRgba AlertNoteAccent,
    ColorRgba AlertTipAccent,
    ColorRgba AlertImportantAccent,
    ColorRgba AlertWarningAccent,
    ColorRgba AlertCautionAccent,
    float BaseFontSize = 14f,
    float BaseLineHeight = 1.6f,
    string MonospaceFontFamily = "Cascadia Mono, Consolas, monospace")
{
    /// <summary>Default light theme aligned with modern GitHub / Ant Design typography.</summary>
    public static MarkdownTheme Light { get; } = new(
        IsDark: false,
        Foreground: new ColorRgba(31, 35, 40, 255),
        MutedForeground: new ColorRgba(101, 109, 118, 255),
        LinkColor: new ColorRgba(9, 105, 218, 255),
        LinkHoverColor: new ColorRgba(5, 80, 174, 255),
        InlineCodeBackground: new ColorRgba(175, 184, 193, 52),
        InlineCodeForeground: new ColorRgba(31, 35, 40, 255),
        InlineCodeBorder: new ColorRgba(208, 215, 222, 160),
        QuoteBarColor: new ColorRgba(208, 215, 222, 255),
        QuoteBackground: new ColorRgba(246, 248, 250, 180),
        DividerColor: new ColorRgba(216, 222, 228, 255),
        TableBorderColor: new ColorRgba(208, 215, 222, 255),
        TableHeaderBackground: new ColorRgba(246, 248, 250, 255),
        TableStripeBackground: new ColorRgba(246, 248, 250, 128),
        SelectionBackground: new ColorRgba(9, 105, 218, 72),
        CheckboxCheckedBackground: new ColorRgba(9, 105, 218, 255),
        CheckboxBorderColor: new ColorRgba(140, 149, 159, 255),
        AlertNoteAccent: new ColorRgba(9, 105, 218, 255),
        AlertTipAccent: new ColorRgba(26, 127, 55, 255),
        AlertImportantAccent: new ColorRgba(130, 80, 223, 255),
        AlertWarningAccent: new ColorRgba(154, 103, 0, 255),
        AlertCautionAccent: new ColorRgba(207, 34, 46, 255));

    /// <summary>Default dark theme aligned with GitHub Dark / VS Code Dark+.</summary>
    public static MarkdownTheme Dark { get; } = new(
        IsDark: true,
        Foreground: new ColorRgba(230, 237, 243, 255),
        MutedForeground: new ColorRgba(139, 148, 158, 255),
        LinkColor: new ColorRgba(88, 166, 255, 255),
        LinkHoverColor: new ColorRgba(121, 192, 255, 255),
        InlineCodeBackground: new ColorRgba(110, 118, 129, 96),
        InlineCodeForeground: new ColorRgba(230, 237, 243, 255),
        InlineCodeBorder: new ColorRgba(48, 54, 61, 220),
        QuoteBarColor: new ColorRgba(61, 68, 77, 255),
        QuoteBackground: new ColorRgba(22, 27, 34, 210),
        DividerColor: new ColorRgba(48, 54, 61, 255),
        TableBorderColor: new ColorRgba(48, 54, 61, 255),
        TableHeaderBackground: new ColorRgba(22, 27, 34, 255),
        TableStripeBackground: new ColorRgba(22, 27, 34, 140),
        SelectionBackground: new ColorRgba(56, 139, 253, 100),
        CheckboxCheckedBackground: new ColorRgba(31, 111, 235, 255),
        CheckboxBorderColor: new ColorRgba(110, 118, 129, 255),
        AlertNoteAccent: new ColorRgba(68, 147, 248, 255),
        AlertTipAccent: new ColorRgba(63, 185, 80, 255),
        AlertImportantAccent: new ColorRgba(163, 113, 247, 255),
        AlertWarningAccent: new ColorRgba(210, 153, 34, 255),
        AlertCautionAccent: new ColorRgba(248, 81, 73, 255));

    /// <summary>Derives a <see cref="MarkdownTheme"/> automatically from WowUI's <see cref="ResolvedTheme"/>.</summary>
    public static MarkdownTheme FromResolvedTheme(in ResolvedTheme theme)
    {
        var token = theme.Alias;
        var isDark = IsDarkTheme(in theme);
        var fallback = isDark ? Dark : Light;
        return fallback with
        {
            IsDark = isDark,
            Foreground = token.ColorText,
            MutedForeground = token.ColorTextSecondary,
            LinkColor = token.ColorLink,
            LinkHoverColor = token.ColorLinkHover,
            DividerColor = token.ColorSplit,
            TableBorderColor = token.ColorBorder,
            TableHeaderBackground = token.ColorFillQuaternary,
            QuoteBackground = token.ColorFillQuaternary,
            QuoteBarColor = token.ColorPrimaryBorder,
            CheckboxCheckedBackground = token.ColorPrimary,
            AlertNoteAccent = token.ColorInfo,
            AlertTipAccent = token.ColorSuccess,
            AlertWarningAccent = token.ColorWarning,
            AlertCautionAccent = token.ColorError,
            BaseFontSize = token.FontSize > 0 ? token.FontSize : 14f,
            BaseLineHeight = token.LineHeight > 0 ? token.LineHeight : 1.6f
        };
    }

    /// <summary>Returns the semantic accent color for <paramref name="kind"/>.</summary>
    public ColorRgba GetAlertAccent(MarkdownAlertKind kind) => kind switch
    {
        MarkdownAlertKind.Tip => AlertTipAccent,
        MarkdownAlertKind.Important => AlertImportantAccent,
        MarkdownAlertKind.Warning => AlertWarningAccent,
        MarkdownAlertKind.Caution => AlertCautionAccent,
        _ => AlertNoteAccent
    };

    private static bool IsDarkTheme(in ResolvedTheme theme)
    {
        if (theme.AlgorithmNames is not null)
        {
            for (var i = 0; i < theme.AlgorithmNames.Count; i++)
            {
                if (theme.AlgorithmNames[i].Contains("dark", StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }
        }
        var bg = theme.Alias.ColorBgBase;
        return (bg.R * 299 + bg.G * 587 + bg.B * 114) / 1000 < 128;
    }
}

/// <summary>
/// Mutable CSS class collection exposed on Markdown visual controls and inlines,
/// API-aligned with Avalonia's <c>Classes.Add</c>/<c>Remove</c>/<c>Set</c> pattern used in <c>LiveMarkdown.Avalonia</c> hooks.
/// </summary>
public sealed class MarkdownClassList
{
    private readonly List<string> _ordered = new(4);
    private readonly HashSet<string> _set = new(StringComparer.Ordinal);
    private Action<string, bool>? _onChanged;

    /// <summary>Number of classes currently applied.</summary>
    public int Count => _ordered.Count;

    /// <summary>Read-only snapshot of classes in insertion order.</summary>
    public IReadOnlyList<string> Items => _ordered;

    internal void BindArenaSync(Action<string, bool>? onChanged) => _onChanged = onChanged;

    /// <summary>Adds <paramref name="className"/> if not already present.</summary>
    public bool Add(string className)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(className);
        if (!_set.Add(className))
        {
            return false;
        }
        _ordered.Add(className);
        _onChanged?.Invoke(className, true);
        return true;
    }

    /// <summary>Removes <paramref name="className"/> if present.</summary>
    public bool Remove(string className)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(className);
        if (!_set.Remove(className))
        {
            return false;
        }
        _ordered.Remove(className);
        _onChanged?.Invoke(className, false);
        return true;
    }

    /// <summary>Toggles <paramref name="className"/> on or off according to <paramref name="enabled"/>.</summary>
    public void Set(string className, bool enabled)
    {
        if (enabled) Add(className);
        else Remove(className);
    }

    /// <summary>Returns <see langword="true"/> when <paramref name="className"/> is present.</summary>
    public bool Contains(string className) => !string.IsNullOrEmpty(className) && _set.Contains(className);

    /// <summary>Clears all classes.</summary>
    public void Clear()
    {
        if (_ordered.Count == 0) return;
        for (var i = _ordered.Count - 1; i >= 0; i--)
        {
            var cls = _ordered[i];
            _ordered.RemoveAt(i);
            _set.Remove(cls);
            _onChanged?.Invoke(cls, false);
        }
    }
}

/// <summary>Event arguments raised when a hyperlink is activated inside a <see cref="MarkdownRenderer"/> or <see cref="MarkdownTextBlock"/>.</summary>
public sealed class LinkClickedEventArgs : EventArgs
{
    /// <summary>Creates event arguments for a clicked hyperlink.</summary>
    public LinkClickedEventArgs(Uri? href, string rawHref, string text, string? title = null)
    {
        HRef = href;
        RawHref = rawHref;
        Text = text;
        Title = title;
    }

    /// <summary>Parsed <see cref="Uri"/> of the clicked link, or <see langword="null"/> when relative/unparseable.</summary>
    public Uri? HRef { get; }

    /// <summary>Original destination string from the Markdown source.</summary>
    public string RawHref { get; }

    /// <summary>Visible label text of the hyperlink.</summary>
    public string Text { get; }

    /// <summary>Optional link title attribute.</summary>
    public string? Title { get; }

    /// <summary>Set to <see langword="true"/> by a handler to stop further default processing.</summary>
    public bool Handled { get; set; }
}

/// <summary>Event arguments raised by <see cref="MarkdownRenderer.OpeningHyperlink"/> before navigating to a hyperlink.</summary>
public sealed class OpeningHyperlinkEventArgs : EventArgs
{
    /// <summary>Creates event arguments for an opening hyperlink notification.</summary>
    public OpeningHyperlinkEventArgs(Uri? href, string rawHref, string text, string? title = null)
    {
        HRef = href;
        RawHref = rawHref;
        Text = text;
        Title = title;
    }

    /// <summary>Parsed <see cref="Uri"/> of the hyperlink, or <see langword="null"/> if not an absolute URI.</summary>
    public Uri? HRef { get; }

    /// <summary>Original destination string from the Markdown source.</summary>
    public string RawHref { get; }

    /// <summary>Visible text of the link.</summary>
    public string Text { get; }

    /// <summary>Optional link title.</summary>
    public string? Title { get; }

    /// <summary>Set to <see langword="true"/> to cancel default navigation.</summary>
    public bool Handled { get; set; }
}

/// <summary>Event arguments raised before a <see cref="CodeBlock"/> or <see cref="MarkdownTextBlock"/> copies text to the clipboard.</summary>
public sealed class CodeBlockCopyEventArgs : EventArgs
{
    /// <summary>Creates event arguments for a clipboard copy action.</summary>
    public CodeBlockCopyEventArgs(string text, string language = "")
    {
        Text = text;
        Language = language;
    }

    /// <summary>Text about to be copied to the clipboard.</summary>
    public string Text { get; }

    /// <summary>Code block language tag (empty for general text selections).</summary>
    public string Language { get; }

    /// <summary>Set to <see langword="true"/> to suppress the default clipboard write.</summary>
    public bool Handled { get; set; }
}

/// <summary>Streaming text reveal animation mode aligned with <c>LiveMarkdown.Avalonia.StreamingRevealMode</c>.</summary>
public enum StreamingRevealMode : byte
{
    /// <summary>Render new chunks immediately without animation (default).</summary>
    None = 0,
    /// <summary>Fade in newly streamed characters sequentially while newly appearing lines rise gently.</summary>
    Character = 1,
    /// <summary>Fade in and rise each newly appearing visual line as a unit.</summary>
    Line = 2
}

/// <summary>Lightweight visual control facade backed by a WowUI <see cref="NodeArena"/> <see cref="NodeId"/>.</summary>
public class MarkdownVisualControl
{
    private bool _isVisible = true;
    private float _opacity = 1f;
    private float _translateY;
    private NodeArena? _arena;

    /// <summary>Creates a visual control facade with the requested WowUI <see cref="ElementTag"/>.</summary>
    public MarkdownVisualControl(ElementTag tag = ElementTag.Div, string? debugName = null)
    {
        Tag = tag;
        DebugName = debugName ?? tag.ToString();
        Classes.BindArenaSync(OnClassChanged);
    }

    /// <summary>Underlying WowUI element tag.</summary>
    public ElementTag Tag { get; }

    /// <summary>Human-readable debug name for <see cref="NodeArena"/> and F12 DevTools.</summary>
    public string DebugName { get; }

    /// <summary>Live <see cref="NodeId"/> in the mounted <see cref="NodeArena"/>, or <see cref="NodeId.None"/> when headless/unmounted.</summary>
    public NodeId NodeId { get; internal set; } = NodeId.None;

    /// <summary>CSS classes applied to this control (synchronized to <see cref="NodeArena"/> on mount and update).</summary>
    public MarkdownClassList Classes { get; } = new();

    /// <summary>Arbitrary application metadata tag.</summary>
    public object? UserTag { get; set; }

    /// <summary>Visibility flag. Hidden controls are excluded from document copy/selection per <c>LiveMarkdown.Avalonia</c> semantics.</summary>
    public bool IsVisible
    {
        get => _isVisible;
        set
        {
            if (_isVisible == value) return;
            _isVisible = value;
            SyncVisibility();
        }
    }

    /// <summary>Visual opacity in <c>[0, 1]</c> (driven by streaming reveal animations).</summary>
    public float Opacity
    {
        get => _opacity;
        set
        {
            var clamped = Math.Clamp(value, 0f, 1f);
            if (_opacity.Equals(clamped)) return;
            _opacity = clamped;
            if (_arena is not null && !NodeId.IsNone && _arena.IsAlive(NodeId))
            {
                _arena.GetVisualStyle(NodeId).Opacity = clamped;
                _arena.MarkDirty(NodeId, DirtyFlags.Paint | DirtyFlags.Compositor);
            }
        }
    }

    /// <summary>Vertical translation offset in DIPs (driven by streaming reveal rise animations).</summary>
    public float TranslateY
    {
        get => _translateY;
        set
        {
            if (_translateY.Equals(value)) return;
            _translateY = value;
            if (_arena is not null && !NodeId.IsNone && _arena.IsAlive(NodeId))
            {
                _arena.GetVisualStyle(NodeId).TranslateY = value;
                _arena.MarkDirty(NodeId, DirtyFlags.Paint | DirtyFlags.Compositor);
            }
        }
    }

    internal NodeArena? AttachedArena => _arena;

    internal void AttachNode(NodeArena arena, NodeId nodeId)
    {
        _arena = arena;
        NodeId = nodeId;
        for (var i = 0; i < Classes.Count; i++)
        {
            arena.ToggleClass(nodeId, CssAtomRegistry.Intern(Classes.Items[i]), true);
        }
        ref var visual = ref arena.GetVisualStyle(nodeId);
        visual.Opacity = _isVisible ? _opacity : 0f;
        visual.TranslateY = _translateY;
    }

    internal void DetachNode()
    {
        _arena = null;
        NodeId = NodeId.None;
    }

    private void OnClassChanged(string className, bool enabled)
    {
        if (_arena is not null && !NodeId.IsNone && _arena.IsAlive(NodeId))
        {
            _arena.ToggleClass(NodeId, CssAtomRegistry.Intern(className), enabled);
        }
    }

    private void SyncVisibility()
    {
        if (_arena is not null && !NodeId.IsNone && _arena.IsAlive(NodeId))
        {
            _arena.GetVisualStyle(NodeId).Opacity = _isVisible ? _opacity : 0f;
            _arena.MarkDirty(NodeId, DirtyFlags.Style | DirtyFlags.Layout | DirtyFlags.Paint);
        }
    }
}

/// <summary>Base class for rendered inline elements inside a <see cref="MarkdownTextBlock"/>.</summary>
public abstract class MarkdownInlineElement
{
    /// <summary>CSS classes applied to this inline element.</summary>
    public MarkdownClassList Classes { get; } = new();

    /// <summary>Markdown source span corresponding to this inline.</summary>
    public MarkdownSourceSpan SourceSpan { get; set; }

    /// <summary>Appends this inline's flattened layout text into <paramref name="builder"/>.</summary>
    public abstract void AppendPlainText(StringBuilder builder);
}

/// <summary>Styled inline text run.</summary>
public sealed class RunInline : MarkdownInlineElement
{
    /// <summary>Creates a text run with optional formatting flags.</summary>
    public RunInline(string text, bool isBold = false, bool isItalic = false, bool isStrikethrough = false)
    {
        Text = text;
        IsBold = isBold;
        IsItalic = isItalic;
        IsStrikethrough = isStrikethrough;
    }

    /// <summary>Text content.</summary>
    public string Text { get; set; }

    /// <summary>True when rendered bold.</summary>
    public bool IsBold { get; set; }

    /// <summary>True when rendered italic.</summary>
    public bool IsItalic { get; set; }

    /// <summary>True when rendered with line-through decoration.</summary>
    public bool IsStrikethrough { get; set; }

    /// <inheritdoc />
    public override void AppendPlainText(StringBuilder builder) => builder.Append(Text);
}

/// <summary>Container inline grouping child inlines with shared emphasis/decoration.</summary>
public sealed class SpanInline : MarkdownInlineElement
{
    private readonly List<MarkdownInlineElement> _children = new();

    /// <summary>Child inline elements.</summary>
    public IReadOnlyList<MarkdownInlineElement> Children => _children;

    /// <summary>True when applying bold weight to children.</summary>
    public bool IsBold { get; set; }

    /// <summary>True when applying italic style to children.</summary>
    public bool IsItalic { get; set; }

    /// <summary>True when applying strikethrough decoration to children.</summary>
    public bool IsStrikethrough { get; set; }

    /// <summary>Replaces children with <paramref name="items"/>.</summary>
    public void SetChildren(IEnumerable<MarkdownInlineElement> items)
    {
        _children.Clear();
        _children.AddRange(items);
    }

    /// <inheritdoc />
    public override void AppendPlainText(StringBuilder builder)
    {
        for (var i = 0; i < _children.Count; i++)
        {
            _children[i].AppendPlainText(builder);
        }
    }
}

/// <summary>Inline monospace code chip.</summary>
public sealed class InlineCode : MarkdownInlineElement
{
    /// <summary>Creates an inline code element.</summary>
    public InlineCode(string code) => Code = code;

    /// <summary>Code text.</summary>
    public string Code { get; set; }

    /// <inheritdoc />
    public override void AppendPlainText(StringBuilder builder) => builder.Append(Code);
}

/// <summary>Interactive inline hyperlink aligned with <c>LiveMarkdown.Avalonia</c>'s <c>Link</c> inline element.</summary>
public sealed class Link : MarkdownInlineElement
{
    private readonly List<MarkdownInlineElement> _children = new();

    /// <summary>Creates a hyperlink inline.</summary>
    public Link(string rawHref, Uri? href, string? title = null)
    {
        RawHref = rawHref;
        HRef = href;
        Title = title;
        Classes.Add("md-link");
    }

    /// <summary>Parsed <see cref="Uri"/> destination when valid, otherwise <see langword="null"/>.</summary>
    public Uri? HRef { get; set; }

    /// <summary>Raw destination string from Markdown.</summary>
    public string RawHref { get; set; }

    /// <summary>Optional tooltip/title text.</summary>
    public string? Title { get; set; }

    /// <summary>Child inlines rendered inside the link.</summary>
    public IReadOnlyList<MarkdownInlineElement> Children => _children;

    /// <summary>True while pointer hovers over this hyperlink.</summary>
    public bool IsPointerOver { get; set; }

    /// <summary>True while pointer is pressed on this hyperlink.</summary>
    public bool IsPressed { get; set; }

    /// <summary>Replaces the link's child inlines.</summary>
    public void SetChildren(IEnumerable<MarkdownInlineElement> items)
    {
        _children.Clear();
        _children.AddRange(items);
    }

    /// <summary>Flattened label text.</summary>
    public string LabelText
    {
        get
        {
            var sb = new StringBuilder();
            AppendPlainText(sb);
            return sb.ToString();
        }
    }

    /// <inheritdoc />
    public override void AppendPlainText(StringBuilder builder)
    {
        for (var i = 0; i < _children.Count; i++)
        {
            _children[i].AppendPlainText(builder);
        }
    }
}

/// <summary>Inline image element carrying alt text, resolved URI, and asynchronously loaded <see cref="MarkdownImageData"/>.</summary>
public sealed class InlineImage : MarkdownInlineElement
{
    /// <summary>Creates an inline image element.</summary>
    public InlineImage(string altText, string source, string? title = null)
    {
        AltText = altText;
        Source = source;
        Title = title;
        Classes.Add("md-image");
    }

    /// <summary>Alternative text displayed while loading or when image loading fails.</summary>
    public string AltText { get; set; }

    /// <summary>Original image destination string.</summary>
    public string Source { get; set; }

    /// <summary>Optional image title.</summary>
    public string? Title { get; set; }

    /// <summary>Resolved absolute URI (including <see cref="MarkdownRenderer.ImageBasePath"/> resolution).</summary>
    public Uri? ResolvedUri { get; internal set; }

    /// <summary>Decoded raster or SVG payload once asynchronously loaded.</summary>
    public MarkdownImageData? ImageData { get; internal set; }

    /// <summary>True when asynchronous loading completed successfully.</summary>
    public bool IsLoaded => ImageData is not null;

    /// <summary>True when loading failed.</summary>
    public bool HasError { get; internal set; }

    /// <inheritdoc />
    public override void AppendPlainText(StringBuilder builder)
    {
        if (!string.IsNullOrEmpty(AltText))
        {
            builder.Append(AltText);
        }
    }
}

/// <summary>Inline LaTeX math element carrying raw LaTeX and formatted Unicode display text.</summary>
public sealed class InlineMath : MarkdownInlineElement
{
    /// <summary>Creates an inline math element.</summary>
    public InlineMath(string latex, string formattedText)
    {
        Latex = latex;
        FormattedText = formattedText;
        Classes.Add("md-math-inline");
    }

    /// <summary>Raw LaTeX source.</summary>
    public string Latex { get; set; }

    /// <summary>Rendered Unicode mathematical representation.</summary>
    public string FormattedText { get; set; }

    /// <inheritdoc />
    public override void AppendPlainText(StringBuilder builder) => builder.Append(FormattedText);
}

/// <summary>Inline soft or hard line break.</summary>
public sealed class LineBreakInline : MarkdownInlineElement
{
    /// <summary>Creates a line break inline.</summary>
    public LineBreakInline(bool isHard) => IsHard = isHard;

    /// <summary>True for hard break (<c>\n</c>); false for soft wrap space.</summary>
    public bool IsHard { get; }

    /// <inheritdoc />
    public override void AppendPlainText(StringBuilder builder) => builder.Append(IsHard ? '\n' : ' ');
}

/// <summary>Maps a UTF-16 local range inside a <see cref="MarkdownTextBlock"/> to its interactive <see cref="Link"/>.</summary>
public readonly record struct MarkdownLinkRange(int Start, int Length, Link Link)
{
    /// <summary>Exclusive end offset.</summary>
    public int End => Start + Length;

    /// <summary>Returns <see langword="true"/> if <paramref name="charOffset"/> lies inside this link.</summary>
    public bool Contains(int charOffset) => charOffset >= Start && charOffset < End;
}

/// <summary>
/// Rich Markdown text block control aligned with <c>LiveMarkdown.Avalonia.MarkdownTextBlock</c>.
/// Supports multi-style <see cref="TextSpanRun"/> rendering, named <see cref="TextHighlightStyles"/>,
/// UTF-16 local text selection, hyperlink hit-testing, and streaming character/line reveal progress.
/// </summary>
public sealed class MarkdownTextBlock : MarkdownVisualControl
{
    private readonly List<MarkdownInlineElement> _inlines = new();
    private readonly List<MarkdownLinkRange> _links = new();
    private readonly List<MarkdownTextHighlightEntry> _highlights = new();
    private string _text = string.Empty;
    private int _selectionStart;
    private int _selectionEnd;
    private int _revealVisibleLength = -1;
    private float _revealTrailingOpacity = 1f;
    private TextHighlightStyles? _highlightStyles;

    /// <summary>Creates a new <see cref="MarkdownTextBlock"/>.</summary>
    public MarkdownTextBlock(string? debugName = null)
        : base(ElementTag.Text, debugName ?? "MarkdownTextBlock")
    {
        Classes.Add("md-text");
    }

    /// <summary>Attaches <paramref name="styles"/> to <paramref name="renderer"/> (API-aligned with <c>MarkdownTextBlock.SetHighlightStyles</c>).</summary>
    public static void SetHighlightStyles(MarkdownRenderer renderer, TextHighlightStyles? styles)
    {
        ArgumentNullException.ThrowIfNull(renderer);
        renderer.HighlightStyles = styles;
    }

    /// <summary>Reads the <see cref="TextHighlightStyles"/> configured on <paramref name="renderer"/>.</summary>
    public static TextHighlightStyles? GetHighlightStyles(MarkdownRenderer renderer)
    {
        ArgumentNullException.ThrowIfNull(renderer);
        return renderer.HighlightStyles;
    }

    /// <summary>Inline elements rendered inside this text block.</summary>
    public IReadOnlyList<MarkdownInlineElement> Inlines => _inlines;

    /// <summary>Flattened UTF-16 layout text of this block.</summary>
    public string Text => _text;

    /// <summary>Markdown source span owned by this text block.</summary>
    public MarkdownSourceSpan SourceSpan { get; set; }

    /// <summary>Base font size override in logical pixels (<c>0</c> inherits from <see cref="MarkdownTheme.BaseFontSize"/>).</summary>
    public float FontSize { get; set; }

    /// <summary>Base font weight override (default <c>400</c>).</summary>
    public int FontWeight { get; set; } = 400;

    /// <summary>Optional explicit foreground color override.</summary>
    public ColorRgba? Foreground { get; set; }

    /// <summary>Horizontal paragraph alignment.</summary>
    public TextAlignment TextAlignment { get; set; } = TextAlignment.Left;

    /// <summary>Named highlight style table inherited from the owning <see cref="MarkdownRenderer"/> or set directly.</summary>
    public TextHighlightStyles? HighlightStyles
    {
        get => _highlightStyles;
        set => _highlightStyles = value;
    }

    /// <summary>Optional rich paragraph style supplied by a specialized text owner such as <see cref="CodeBlock"/>.</summary>
    internal TextParagraphStyle? ParagraphStyleOverride { get; set; }

    /// <summary>Currently applied highlight ranges on this block.</summary>
    public IReadOnlyList<MarkdownTextHighlightEntry> ActiveHighlights => _highlights;

    /// <summary>Interactive hyperlinks with their UTF-16 ranges inside <see cref="Text"/>.</summary>
    public IReadOnlyList<MarkdownLinkRange> Links => _links;

    /// <summary>UTF-16 selection anchor offset.</summary>
    public int SelectionStart => _selectionStart;

    /// <summary>UTF-16 selection active end offset.</summary>
    public int SelectionEnd => _selectionEnd;

    /// <summary>True when a non-empty text selection is active.</summary>
    public bool HasSelection => _selectionStart != _selectionEnd && _text.Length > 0;

    /// <summary>Currently selected text slice within this block.</summary>
    public string SelectedText
    {
        get
        {
            if (!HasSelection) return string.Empty;
            var s = Math.Clamp(Math.Min(_selectionStart, _selectionEnd), 0, _text.Length);
            var e = Math.Clamp(Math.Max(_selectionStart, _selectionEnd), 0, _text.Length);
            return e > s ? _text[s..e] : string.Empty;
        }
    }

    /// <summary>Authoritative copyable selection text (empty when hidden via <see cref="MarkdownVisualControl.IsVisible"/>).</summary>
    public string ActualSelectedText => IsVisible ? SelectedText : string.Empty;

    /// <summary>Number of characters currently revealed during character streaming reveal (<c>-1</c> = fully revealed).</summary>
    public int RevealVisibleLength => _revealVisibleLength;

    private NodeId _clickBoundNode = NodeId.None;
    private RenderFramePipeline? _lastPipeline;

    /// <summary>Raised when a hyperlink inside this block is clicked.</summary>
    public event EventHandler<LinkClickedEventArgs>? LinkClick;

    /// <summary>Raised when a context menu is requested (right-click) on a hyperlink inside this block.</summary>
    public event EventHandler<LinkClickedEventArgs>? LinkContextRequested;

    /// <summary>Raised before copying this block's selection to the clipboard.</summary>
    public event EventHandler<CodeBlockCopyEventArgs>? CopyingToClipboard;

    /// <summary>Replaces the inline elements and recomputes <see cref="Text"/> and <see cref="Links"/>.</summary>
    public void SetInlines(IEnumerable<MarkdownInlineElement> inlines, MarkdownSourceSpan sourceSpan)
    {
        ArgumentNullException.ThrowIfNull(inlines);
        _inlines.Clear();
        _inlines.AddRange(inlines);
        SourceSpan = sourceSpan;
        RebuildFlattenedState();
    }

    /// <summary>Sets plain text directly (convenience helper for headings, labels, and code lines).</summary>
    public void SetPlainText(string text, MarkdownSourceSpan sourceSpan)
    {
        _inlines.Clear();
        if (!string.IsNullOrEmpty(text))
        {
            _inlines.Add(new RunInline(text) { SourceSpan = sourceSpan });
        }
        SourceSpan = sourceSpan;
        RebuildFlattenedState();
    }

    /// <summary>Selects the specified UTF-16 range within this block.</summary>
    public void Select(int start, int length)
    {
        var clampedStart = Math.Clamp(start, 0, _text.Length);
        var clampedEnd = Math.Clamp(clampedStart + Math.Max(0, length), 0, _text.Length);
        _selectionStart = clampedStart;
        _selectionEnd = clampedEnd;
        if (HasSelection)
        {
            FinishReveal();
        }
    }

    /// <summary>Selects all text inside this block.</summary>
    public void SelectAll()
    {
        _selectionStart = 0;
        _selectionEnd = _text.Length;
        if (HasSelection)
        {
            FinishReveal();
        }
    }

    /// <summary>Clears any active selection on this block.</summary>
    public void ClearSelection()
    {
        _selectionStart = 0;
        _selectionEnd = 0;
    }

    /// <summary>Replaces all highlights matching <paramref name="highlightName"/>.</summary>
    public void SetHighlights(string highlightName, IEnumerable<TextHighlightRange> ranges, int priority = 0)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(highlightName);
        ArgumentNullException.ThrowIfNull(ranges);

        RemoveHighlights(highlightName);
        foreach (var range in ranges)
        {
            if (range.IsEmpty || range.Start < 0 || range.Start >= _text.Length)
            {
                continue;
            }
            var clampedLen = Math.Min(range.Length, _text.Length - range.Start);
            if (clampedLen > 0)
            {
                _highlights.Add(new MarkdownTextHighlightEntry(new TextHighlightRange(range.Start, clampedLen), highlightName, priority));
            }
        }
    }

    /// <summary>Removes all highlights registered under <paramref name="highlightName"/>.</summary>
    public void RemoveHighlights(string highlightName)
    {
        for (var i = _highlights.Count - 1; i >= 0; i--)
        {
            if (string.Equals(_highlights[i].HighlightName, highlightName, StringComparison.Ordinal))
            {
                _highlights.RemoveAt(i);
            }
        }
    }

    /// <summary>Clears every highlight on this block.</summary>
    public void ClearHighlights() => _highlights.Clear();

    /// <summary>Updates character-level reveal state used by <see cref="StreamingRevealController"/>.</summary>
    internal void SetRevealState(int visibleLength, float trailingAlpha, float opacity, float translateY)
    {
        _revealVisibleLength = visibleLength;
        _revealTrailingOpacity = Math.Clamp(trailingAlpha, 0f, 1f);
        Opacity = opacity;
        TranslateY = translateY;
    }

    /// <summary>Immediately completes any active reveal animation on this block.</summary>
    public void FinishReveal()
    {
        _revealVisibleLength = -1;
        _revealTrailingOpacity = 1f;
        Opacity = 1f;
        TranslateY = 0f;
    }

    /// <summary>Returns the <see cref="Link"/> located at UTF-16 <paramref name="charOffset"/>, or <see langword="null"/>.</summary>
    public Link? HitTestLink(int charOffset)
    {
        for (var i = 0; i < _links.Count; i++)
        {
            if (_links[i].Contains(charOffset))
            {
                return _links[i].Link;
            }
        }
        return null;
    }

    /// <summary>Invokes a click on <paramref name="link"/> and raises <see cref="LinkClick"/>.</summary>
    public LinkClickedEventArgs RaiseLinkClick(Link link)
    {
        ArgumentNullException.ThrowIfNull(link);
        var args = new LinkClickedEventArgs(link.HRef, link.RawHref, link.LabelText, link.Title);
        LinkClick?.Invoke(this, args);
        return args;
    }

    /// <summary>Raises <see cref="LinkContextRequested"/> for a right-click or context action on <paramref name="link"/>.</summary>
    public LinkClickedEventArgs RaiseLinkContextRequested(Link link)
    {
        ArgumentNullException.ThrowIfNull(link);
        var args = new LinkClickedEventArgs(link.HRef, link.RawHref, link.LabelText, link.Title);
        LinkContextRequested?.Invoke(this, args);
        return args;
    }

    /// <summary>Copies <see cref="ActualSelectedText"/> to <paramref name="clipboard"/> after raising <see cref="CopyingToClipboard"/>.</summary>
    public bool CopySelection(IClipboard? clipboard)
    {
        var selected = ActualSelectedText;
        if (string.IsNullOrEmpty(selected))
        {
            return false;
        }

        var args = new CodeBlockCopyEventArgs(selected);
        CopyingToClipboard?.Invoke(this, args);
        if (args.Handled)
        {
            return true;
        }
        return clipboard is not null && clipboard.SetText(selected);
    }

    /// <summary>
    /// Compiles inline formatting, highlights, selection, and streaming reveal into an immutable WowUI
    /// <see cref="TextParagraphStyle"/> with rich <see cref="TextSpanRun"/> runs ready for <see cref="RenderFramePipeline"/>.
    /// </summary>
    public TextParagraphStyle BuildTextParagraphStyle(MarkdownTheme theme)
    {
        ArgumentNullException.ThrowIfNull(theme);
        var baseFontSize = FontSize > 0f ? FontSize : theme.BaseFontSize;
        var baseFg = (Foreground ?? theme.Foreground).Packed;
        var rawRuns = new List<StyledSegment>(_inlines.Count + 2);
        var offset = 0;

        for (var i = 0; i < _inlines.Count; i++)
        {
            EmitInlineSegments(_inlines[i], theme, baseFontSize, baseFg, FontWeight, TextFontStyle.Normal, TextDecorations.None, null, 0u, ref offset, rawRuns);
        }

        var finalSpans = ApplyOverlaysAndReveal(rawRuns, theme, baseFontSize, baseFg);
        return new TextParagraphStyle
        {
            FontWeight = FontWeight,
            LineHeight = theme.BaseLineHeight,
            Alignment = TextAlignment,
            Spans = finalSpans
        }.CreateImmutableSnapshot();
    }

    /// <summary>Synchronizes text content and rich typography to <paramref name="arena"/> and optional <paramref name="pipeline"/>.</summary>
    internal void SyncToArena(NodeArena arena, RenderFramePipeline? pipeline, MarkdownTheme theme)
    {
        if (NodeId.IsNone || !arena.IsAlive(NodeId))
        {
            return;
        }

        var visibleText = _revealVisibleLength >= 0 && _revealVisibleLength < _text.Length
            ? _text[.._revealVisibleLength]
            : _text;
        arena.SetText(NodeId, visibleText);

        var isCodeBlockText = Classes.Contains("md-codeblock-text");
        var effectiveFontSize = FontSize > 0f ? FontSize : theme.BaseFontSize;
        var effectiveColor = Foreground ?? theme.Foreground;
        var textDecl = new StyleDeclaration
        {
            WidthLength = CssLength.Percent(100f),
            FontSize = effectiveFontSize,
            FontWeight = FontWeight,
            LineHeight = isCodeBlockText ? 1.45f : theme.BaseLineHeight,
            WhiteSpace = isCodeBlockText ? CssWhiteSpace.PreWrap : CssWhiteSpace.Normal,
            Color = effectiveColor,
            TextAlign = TextAlignment switch
            {
                TextAlignment.Center => CssTextAlign.Center,
                TextAlignment.Right => CssTextAlign.Right,
                _ => CssTextAlign.Left
            },
            Opacity = IsVisible ? Opacity : 0f,
            TranslateY = TranslateY
        };
        if (isCodeBlockText)
        {
            textDecl.FontFamily = theme.MonospaceFontFamily;
        }
        StyleResolver.SetInlineStyle(arena, NodeId, textDecl);

        _lastPipeline = pipeline;
        if (_clickBoundNode != NodeId)
        {
            _clickBoundNode = NodeId;
            arena.AddEventListener(NodeId, EventKind.Click, OnArenaNodeClicked);
        }

        if (pipeline is not null)
        {
            var paragraphStyle = ParagraphStyleOverride is not null
                && _highlights.Count == 0
                && !HasSelection
                && (_revealVisibleLength < 0 || _revealVisibleLength >= _text.Length)
                ? ParagraphStyleOverride
                : BuildTextParagraphStyle(theme);
            pipeline.SetNodeTextStyle(NodeId, paragraphStyle);
        }
    }

    private void OnArenaNodeClicked(RoutedEvent e)
    {
        if (_links.Count == 0)
        {
            return;
        }

        Link? hit = null;
        if (_lastPipeline is not null && !NodeId.IsNone && (e.PointerX != 0f || e.PointerY != 0f))
        {
            var caret = _lastPipeline.HitTestTextCaret(NodeId, e.PointerX, e.PointerY);
            hit = HitTestLink(caret);
        }

        hit ??= _links[0].Link;
        var args = e.PointerButton == 2 ? RaiseLinkContextRequested(hit) : RaiseLinkClick(hit);
        if (args.Handled)
        {
            e.PreventDefault();
            e.StopPropagation();
        }
    }

    private void RebuildFlattenedState()
    {
        _links.Clear();
        var sb = new StringBuilder();
        for (var i = 0; i < _inlines.Count; i++)
        {
            CollectInline(_inlines[i], sb);
        }
        _text = sb.ToString();

        // Clamp any existing selection safely
        _selectionStart = Math.Clamp(_selectionStart, 0, _text.Length);
        _selectionEnd = Math.Clamp(_selectionEnd, 0, _text.Length);
    }

    private void CollectInline(MarkdownInlineElement element, StringBuilder sb)
    {
        switch (element)
        {
            case Link link:
                var linkStart = sb.Length;
                for (var i = 0; i < link.Children.Count; i++)
                {
                    CollectInline(link.Children[i], sb);
                }
                var linkLen = sb.Length - linkStart;
                if (linkLen > 0)
                {
                    _links.Add(new MarkdownLinkRange(linkStart, linkLen, link));
                }
                break;

            case SpanInline span:
                for (var i = 0; i < span.Children.Count; i++)
                {
                    CollectInline(span.Children[i], sb);
                }
                break;

            default:
                element.AppendPlainText(sb);
                break;
        }
    }

    private readonly record struct StyledSegment(
        int Start,
        int Length,
        string Text,
        uint ColorRgba,
        float FontSize,
        int FontWeight,
        TextFontStyle FontStyle,
        string? FontFamily,
        uint BackgroundRgba,
        TextDecorations Decorations);

    private static void EmitInlineSegments(
        MarkdownInlineElement element,
        MarkdownTheme theme,
        float fontSize,
        uint fgRgba,
        int weight,
        TextFontStyle slant,
        TextDecorations decorations,
        string? fontFamily,
        uint bgRgba,
        ref int offset,
        List<StyledSegment> output)
    {
        switch (element)
        {
            case RunInline run:
                if (string.IsNullOrEmpty(run.Text)) return;
                var w = run.IsBold ? Math.Max(weight, 700) : weight;
                var s = run.IsItalic ? TextFontStyle.Italic : slant;
                var d = run.IsStrikethrough ? (decorations | TextDecorations.LineThrough) : decorations;
                output.Add(new StyledSegment(offset, run.Text.Length, run.Text, fgRgba, fontSize, w, s, fontFamily, bgRgba, d));
                offset += run.Text.Length;
                break;

            case SpanInline span:
                var sw = span.IsBold ? Math.Max(weight, 700) : weight;
                var ss = span.IsItalic ? TextFontStyle.Italic : slant;
                var sd = span.IsStrikethrough ? (decorations | TextDecorations.LineThrough) : decorations;
                for (var i = 0; i < span.Children.Count; i++)
                {
                    EmitInlineSegments(span.Children[i], theme, fontSize, fgRgba, sw, ss, sd, fontFamily, bgRgba, ref offset, output);
                }
                break;

            case InlineCode code:
                if (string.IsNullOrEmpty(code.Code)) return;
                output.Add(new StyledSegment(
                    offset,
                    code.Code.Length,
                    code.Code,
                    theme.InlineCodeForeground.Packed,
                    MathF.Max(11f, fontSize * 0.92f),
                    weight,
                    TextFontStyle.Normal,
                    theme.MonospaceFontFamily,
                    theme.InlineCodeBackground.Packed,
                    decorations));
                offset += code.Code.Length;
                break;

            case Link link:
                var linkColor = (link.IsPointerOver || link.IsPressed ? theme.LinkHoverColor : theme.LinkColor).Packed;
                var linkDec = decorations | TextDecorations.Underline;
                for (var i = 0; i < link.Children.Count; i++)
                {
                    EmitInlineSegments(link.Children[i], theme, fontSize, linkColor, weight, slant, linkDec, fontFamily, bgRgba, ref offset, output);
                }
                break;

            case InlineImage img:
                if (string.IsNullOrEmpty(img.AltText)) return;
                output.Add(new StyledSegment(offset, img.AltText.Length, img.AltText, theme.MutedForeground.Packed, fontSize, weight, TextFontStyle.Italic, fontFamily, bgRgba, decorations));
                offset += img.AltText.Length;
                break;

            case InlineMath math:
                if (string.IsNullOrEmpty(math.FormattedText)) return;
                output.Add(new StyledSegment(offset, math.FormattedText.Length, math.FormattedText, fgRgba, fontSize, weight, TextFontStyle.Italic, fontFamily, bgRgba, decorations));
                offset += math.FormattedText.Length;
                break;

            case LineBreakInline lb:
                var text = lb.IsHard ? "\n" : " ";
                output.Add(new StyledSegment(offset, 1, text, fgRgba, fontSize, weight, slant, fontFamily, bgRgba, decorations));
                offset += 1;
                break;
        }
    }

    private ImmutableArray<TextSpanRun> ApplyOverlaysAndReveal(
        List<StyledSegment> segments,
        MarkdownTheme theme,
        float baseFontSize,
        uint baseFg)
    {
        if (segments.Count == 0)
        {
            return ImmutableArray<TextSpanRun>.Empty;
        }

        var visibleCap = _revealVisibleLength >= 0 ? Math.Min(_revealVisibleLength, _text.Length) : _text.Length;
        var hasSelection = HasSelection;
        var selStart = hasSelection ? Math.Min(_selectionStart, _selectionEnd) : 0;
        var selEnd = hasSelection ? Math.Max(_selectionStart, _selectionEnd) : 0;
        var hasHighlights = _highlights.Count > 0;

        // Collect all split boundaries if highlights, selection, or partial reveal apply
        if (!hasSelection && !hasHighlights && visibleCap >= _text.Length)
        {
            var direct = ImmutableArray.CreateBuilder<TextSpanRun>(segments.Count);
            for (var i = 0; i < segments.Count; i++)
            {
                var seg = segments[i];
                direct.Add(new TextSpanRun(
                    seg.Text,
                    seg.ColorRgba,
                    seg.FontSize,
                    seg.FontWeight,
                    seg.FontStyle,
                    seg.FontFamily,
                    seg.BackgroundRgba,
                    theme.BaseLineHeight,
                    seg.Decorations));
            }
            return direct.MoveToImmutable();
        }

        var cuts = new SortedSet<int> { 0, visibleCap };
        for (var i = 0; i < segments.Count; i++)
        {
            if (segments[i].Start <= visibleCap) cuts.Add(segments[i].Start);
            var segEnd = Math.Min(segments[i].Start + segments[i].Length, visibleCap);
            if (segEnd >= 0) cuts.Add(segEnd);
        }
        if (hasSelection)
        {
            cuts.Add(Math.Clamp(selStart, 0, visibleCap));
            cuts.Add(Math.Clamp(selEnd, 0, visibleCap));
        }
        if (hasHighlights)
        {
            for (var i = 0; i < _highlights.Count; i++)
            {
                var r = _highlights[i].Range;
                cuts.Add(Math.Clamp(r.Start, 0, visibleCap));
                cuts.Add(Math.Clamp(r.End, 0, visibleCap));
            }
        }
        if (_revealVisibleLength > 0 && _revealVisibleLength < _text.Length && _revealTrailingOpacity < 0.999f)
        {
            cuts.Add(Math.Max(0, visibleCap - 1));
        }

        var cutArray = cuts.ToArray();
        var builder = ImmutableArray.CreateBuilder<TextSpanRun>(Math.Max(segments.Count, cutArray.Length));
        var segIdx = 0;

        for (var c = 0; c + 1 < cutArray.Length; c++)
        {
            var s = cutArray[c];
            var e = cutArray[c + 1];
            if (e <= s || s >= visibleCap) continue;

            while (segIdx < segments.Count && segments[segIdx].Start + segments[segIdx].Length <= s)
            {
                segIdx++;
            }
            if (segIdx >= segments.Count) break;

            var seg = segments[segIdx];
            var localStart = s - seg.Start;
            var localLen = Math.Min(e - s, seg.Length - localStart);
            if (localLen <= 0) continue;

            var slice = seg.Text.Substring(localStart, localLen);
            var fg = seg.ColorRgba != 0u ? seg.ColorRgba : baseFg;
            var bg = seg.BackgroundRgba;
            var dec = seg.Decorations;

            // Highest-priority highlight covering [s, e)
            if (hasHighlights)
            {
                var bestPriority = int.MinValue;
                TextHighlightStyle? bestStyle = null;
                for (var h = 0; h < _highlights.Count; h++)
                {
                    var entry = _highlights[h];
                    if (entry.Range.Start <= s && entry.Range.End >= e && entry.Priority >= bestPriority)
                    {
                        bestPriority = entry.Priority;
                        if (_highlightStyles is not null && _highlightStyles.TryGet(entry.HighlightName, out var found))
                        {
                            bestStyle = found;
                        }
                        else
                        {
                            bestStyle = TextHighlightStyle.DefaultSearch;
                        }
                    }
                }
                if (bestStyle is not null)
                {
                    if (bestStyle.Background.HasValue) bg = bestStyle.Background.Value.Packed;
                    if (bestStyle.Foreground.HasValue) fg = bestStyle.Foreground.Value.Packed;
                    if (bestStyle.Underline) dec |= TextDecorations.Underline;
                }
            }

            if (hasSelection && s >= selStart && e <= selEnd)
            {
                bg = theme.SelectionBackground.Packed;
            }

            if (_revealVisibleLength > 0 && e == visibleCap && _revealTrailingOpacity < 0.999f)
            {
                fg = ScaleAlpha(fg, _revealTrailingOpacity);
            }

            builder.Add(new TextSpanRun(
                slice,
                fg,
                seg.FontSize > 0f ? seg.FontSize : baseFontSize,
                seg.FontWeight,
                seg.FontStyle,
                seg.FontFamily,
                bg,
                theme.BaseLineHeight,
                dec));
        }

        return builder.ToImmutable();
    }

    private static uint ScaleAlpha(uint argb, float factor)
    {
        var a = (byte)Math.Clamp((int)MathF.Round(((argb >> 24) & 0xFFu) * factor), 0, 255);
        return ((uint)a << 24) | (argb & 0x00FF_FFFFu);
    }
}

/// <summary>
/// Syntax-highlighted code block control aligned with <c>LiveMarkdown.Avalonia.CodeBlock</c>.
/// Supports built-in <see cref="CodeBlockThemeName"/> themes, custom themes via
/// <see cref="SyntaxHighlighting.RegisterCustomTheme"/>, copy button, <see cref="CopyingToClipboard"/>,
/// and <see cref="CopyCommand"/>.
/// </summary>
public sealed class CodeBlock : MarkdownVisualControl
{
    private readonly SyntaxHighlighter _highlighter;
    private string _code = string.Empty;
    private string _language = string.Empty;
    private CodeBlockThemeName _colorTheme = CodeBlockThemeName.DarkPlus;
    private string? _customColorTheme;
    private IReadOnlyList<SyntaxHighlightedLine> _highlightedLines = ImmutableArray<SyntaxHighlightedLine>.Empty;
    private bool _needsRehighlight = true;

    private NodeId _headerNode = NodeId.None;
    private NodeId _langLabelNode = NodeId.None;
    private NodeId _copyButtonNode = NodeId.None;
    private NodeId _copyButtonTextNode = NodeId.None;
    private NodeId _bodyNode = NodeId.None;

    /// <summary>Creates a new <see cref="CodeBlock"/> control.</summary>
    public CodeBlock(SyntaxHighlighter? highlighter = null)
        : base(ElementTag.Div, "CodeBlock")
    {
        _highlighter = highlighter ?? new SyntaxHighlighter(SyntaxDefinitionRegistry.Default);
        Classes.Add("md-codeblock");
        ContentTextBlock = new MarkdownTextBlock("CodeBlockContent");
        ContentTextBlock.Classes.Add("md-codeblock-text");
    }

    /// <summary>Underlying searchable/selectable text block representing the code content.</summary>
    public MarkdownTextBlock ContentTextBlock { get; }

    /// <summary>Source code text.</summary>
    public string Code
    {
        get => _code;
        set
        {
            var next = value ?? string.Empty;
            if (string.Equals(_code, next, StringComparison.Ordinal)) return;
            _code = next;
            _needsRehighlight = true;
            ContentTextBlock.SetPlainText(_code, ContentTextBlock.SourceSpan);
        }
    }

    /// <summary>Fence language identifier (e.g., <c>csharp</c>, <c>ts</c>, <c>json</c>).</summary>
    public string Language
    {
        get => _language;
        set
        {
            var next = value ?? string.Empty;
            if (string.Equals(_language, next, StringComparison.Ordinal)) return;
            _language = next;
            _needsRehighlight = true;
        }
    }

    /// <summary>True when the closing fence has arrived in the Markdown stream.</summary>
    public bool IsClosed { get; set; } = true;

    /// <summary>Built-in syntax color theme (default <see cref="CodeBlockThemeName.DarkPlus"/>).</summary>
    public CodeBlockThemeName ColorTheme
    {
        get => _colorTheme;
        set => _colorTheme = value;
    }

    /// <summary>Optional custom theme name registered with <see cref="SyntaxHighlighting.RegisterCustomTheme"/>.</summary>
    public string? CustomColorTheme
    {
        get => _customColorTheme;
        set => _customColorTheme = value;
    }

    /// <summary>Displays line numbers alongside code lines when enabled.</summary>
    public bool ShowLineNumbers { get; set; }

    /// <summary>True immediately after a successful copy action.</summary>
    public bool IsCopied { get; private set; }

    /// <summary>Optional command invoked when the copy action triggers.</summary>
    public ICommand? CopyCommand { get; set; }

    /// <summary>Optional clipboard implementation used for default copy behavior.</summary>
    public IClipboard? Clipboard { get; set; }

    /// <summary>Resolved syntax color palette for this code block.</summary>
    public CodeBlockColorTheme ActiveTheme => SyntaxHighlighting.ResolveTheme(_colorTheme, _customColorTheme);

    /// <summary>Tokenized per-line syntax spans (lazily computed and cached until <see cref="Code"/> or <see cref="Language"/> changes).</summary>
    public IReadOnlyList<SyntaxHighlightedLine> HighlightedLines
    {
        get
        {
            if (_needsRehighlight)
            {
                _highlightedLines = _highlighter.HighlightLines(_language, _code);
                _needsRehighlight = false;
            }
            return _highlightedLines;
        }
    }

    /// <summary>Raised before the default clipboard copy action; set <see cref="CodeBlockCopyEventArgs.Handled"/> to override.</summary>
    public event EventHandler<CodeBlockCopyEventArgs>? CopyingToClipboard;

    /// <summary>Triggers the code block copy pipeline (event -> command -> clipboard).</summary>
    public bool Copy(IClipboard? clipboardOverride = null)
    {
        var args = new CodeBlockCopyEventArgs(_code, _language);
        CopyingToClipboard?.Invoke(this, args);
        if (args.Handled)
        {
            IsCopied = true;
            return true;
        }

        if (CopyCommand is not null && CopyCommand.CanExecute(args))
        {
            CopyCommand.Execute(args);
            IsCopied = true;
            return true;
        }

        var targetClipboard = clipboardOverride ?? Clipboard;
        if (targetClipboard is not null && targetClipboard.SetText(_code))
        {
            IsCopied = true;
            return true;
        }

        return false;
    }

    /// <summary>Asynchronously copies code content to the clipboard.</summary>
    public async ValueTask<bool> CopyAsync(IClipboard? clipboardOverride = null, CancellationToken cancellationToken = default)
    {
        var args = new CodeBlockCopyEventArgs(_code, _language);
        CopyingToClipboard?.Invoke(this, args);
        if (args.Handled)
        {
            IsCopied = true;
            return true;
        }

        if (CopyCommand is not null && CopyCommand.CanExecute(args))
        {
            CopyCommand.Execute(args);
            IsCopied = true;
            return true;
        }

        var targetClipboard = clipboardOverride ?? Clipboard;
        if (targetClipboard is not null && await targetClipboard.SetTextAsync(_code, cancellationToken).ConfigureAwait(false))
        {
            IsCopied = true;
            return true;
        }

        return false;
    }

    /// <summary>Builds a multi-span <see cref="TextParagraphStyle"/> coloring every syntax token using <see cref="ActiveTheme"/>.</summary>
    public TextParagraphStyle BuildHighlightedParagraphStyle(MarkdownTheme theme)
    {
        var palette = ActiveTheme;
        var lines = HighlightedLines;
        var runs = new List<TextSpanRun>(Math.Max(8, lines.Count * 4));
        var fontSize = MathF.Max(11f, theme.BaseFontSize * 0.9f);

        for (var i = 0; i < lines.Count; i++)
        {
            if (i > 0)
            {
                runs.Add(new TextSpanRun("\n", palette.ForegroundRgba, fontSize, 400, TextFontStyle.Normal, theme.MonospaceFontFamily));
            }

            var line = lines[i];
            if (ShowLineNumbers)
            {
                var num = string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{line.LineNumber,3}  ");
                runs.Add(new TextSpanRun(num, palette.LineNumberRgba, fontSize, 400, TextFontStyle.Normal, theme.MonospaceFontFamily));
            }

            if (line.Tokens.Count == 0 && line.RawText.Length > 0)
            {
                runs.Add(new TextSpanRun(line.RawText, palette.ForegroundRgba, fontSize, 400, TextFontStyle.Normal, theme.MonospaceFontFamily));
                continue;
            }

            for (var t = 0; t < line.Tokens.Count; t++)
            {
                var tok = line.Tokens[t];
                var slant = tok.Kind == SyntaxTokenKind.Comment ? TextFontStyle.Italic : TextFontStyle.Normal;
                var weight = tok.Kind == SyntaxTokenKind.Keyword ? 600 : 400;
                runs.Add(new TextSpanRun(
                    tok.Text,
                    palette.GetTokenColor(tok.Kind),
                    fontSize,
                    weight,
                    slant,
                    theme.MonospaceFontFamily));
            }
        }

        return new TextParagraphStyle
        {
            FontFamily = theme.MonospaceFontFamily,
            LineHeight = 1.45f,
            Spans = runs.ToImmutableArray()
        }.CreateImmutableSnapshot();
    }

    internal void EnsureAndSyncArena(NodeArena arena, RenderFramePipeline? pipeline, MarkdownTheme theme)
    {
        if (NodeId.IsNone || !arena.IsAlive(NodeId))
        {
            return;
        }

        var palette = ActiveTheme;
        StyleResolver.SetInlineStyle(arena, NodeId, new StyleDeclaration
        {
            IsFlexRow = false,
            WidthLength = CssLength.Percent(100f),
            Border = EdgeInsets.All(1f),
            BorderColor = ColorRgba.FromPacked(palette.BorderRgba),
            Background = ColorRgba.FromPacked(palette.BackgroundRgba),
            BorderRadius = 8f,
            Color = ColorRgba.FromPacked(palette.ForegroundRgba)
        });
        LayoutStyleTable.Edit(arena, NodeId).SetOverflow(OverflowMode.Hidden);

        if (_headerNode.IsNone || !arena.IsAlive(_headerNode))
        {
            _headerNode = arena.CreateNode(ElementTag.Div, "CodeBlockHeader");
            arena.AppendChild(NodeId, _headerNode);
            arena.ToggleClass(_headerNode, CssAtomRegistry.Intern("md-codeblock-header"), true);

            _langLabelNode = arena.CreateNode(ElementTag.Text, "CodeBlockLang");
            arena.AppendChild(_headerNode, _langLabelNode);

            _copyButtonNode = arena.CreateNode(ElementTag.Button, "CodeBlockCopyButton");
            arena.AppendChild(_headerNode, _copyButtonNode);
            arena.ToggleClass(_copyButtonNode, CssAtomRegistry.Intern("md-codeblock-copy"), true);
            arena.BindEvent(_copyButtonNode, EventKind.Click, () =>
            {
                _ = Copy();
                if (arena.IsAlive(_copyButtonTextNode))
                {
                    arena.SetText(_copyButtonTextNode, IsCopied ? "Copied" : "Copy");
                }
            });

            _copyButtonTextNode = arena.CreateNode(ElementTag.Text, "CodeBlockCopyLabel");
            arena.AppendChild(_copyButtonNode, _copyButtonTextNode);

            _bodyNode = arena.CreateNode(ElementTag.Div, "CodeBlockBody");
            arena.AppendChild(NodeId, _bodyNode);

            var contentNode = arena.CreateNode(ElementTag.Text, "CodeBlockContent");
            arena.AppendChild(_bodyNode, contentNode);
            ContentTextBlock.AttachNode(arena, contentNode);
        }

        StyleResolver.SetInlineStyle(arena, _headerNode, new StyleDeclaration
        {
            IsFlexRow = true,
            JustifyContent = (byte)JustifyContent.SpaceBetween,
            AlignItems = (byte)AlignItems.Center,
            WidthLength = CssLength.Percent(100f),
            Padding = EdgeInsets.Symmetric(6f, 12f),
            Background = ColorRgba.FromPacked(palette.HeaderBackgroundRgba),
            BorderBottom = 1f,
            BorderBottomColor = ColorRgba.FromPacked(palette.BorderRgba)
        });

        arena.SetText(_langLabelNode, string.IsNullOrEmpty(_language) ? "text" : _language);
        StyleResolver.SetInlineStyle(arena, _langLabelNode, new StyleDeclaration
        {
            FontSize = 12f,
            Color = ColorRgba.FromPacked(palette.LineNumberRgba)
        });

        StyleResolver.SetInlineStyle(arena, _copyButtonNode, new StyleDeclaration
        {
            IsFlexRow = true,
            AlignItems = (byte)AlignItems.Center,
            JustifyContent = (byte)JustifyContent.Center,
            Padding = EdgeInsets.Symmetric(2f, 8f),
            Background = ColorRgba.FromPacked(palette.BorderRgba),
            BorderRadius = 4f,
            Cursor = CssCursor.Pointer
        });

        arena.SetText(_copyButtonTextNode, IsCopied ? "Copied" : "Copy");
        StyleResolver.SetInlineStyle(arena, _copyButtonTextNode, new StyleDeclaration
        {
            FontSize = 11f,
            Color = ColorRgba.FromPacked(palette.ForegroundRgba)
        });

        StyleResolver.SetInlineStyle(arena, _bodyNode, new StyleDeclaration
        {
            IsFlexRow = false,
            WidthLength = CssLength.Percent(100f),
            Padding = EdgeInsets.All(12f)
        });

        var codeFontSize = MathF.Max(11f, theme.BaseFontSize * 0.9f);
        ContentTextBlock.FontSize = codeFontSize;
        ContentTextBlock.Foreground = ColorRgba.FromPacked(palette.ForegroundRgba);
        arena.SetText(ContentTextBlock.NodeId, _code);
        StyleResolver.SetInlineStyle(arena, ContentTextBlock.NodeId, new StyleDeclaration
        {
            WidthLength = CssLength.Percent(100f),
            FontSize = codeFontSize,
            LineHeight = 1.45f,
            WhiteSpace = CssWhiteSpace.PreWrap,
            FontFamily = theme.MonospaceFontFamily,
            Color = ColorRgba.FromPacked(palette.ForegroundRgba)
        });

        var highlightedParagraphStyle = BuildHighlightedParagraphStyle(theme);
        ContentTextBlock.ParagraphStyleOverride = highlightedParagraphStyle;
        if (pipeline is not null)
        {
            pipeline.SetNodeTextStyle(ContentTextBlock.NodeId, highlightedParagraphStyle);
        }
    }
}

/// <summary>
/// Controls streaming character/line reveal animations on <see cref="MarkdownRenderer"/>,
/// aligned with <c>LiveMarkdown.Avalonia</c>'s <c>StreamingRevealMode</c>, <c>StreamingRevealDuration</c>,
/// <c>StreamingRevealRiseDuration</c>, and <c>StreamingRevealOffset</c>.
/// </summary>
public sealed class StreamingRevealController
{
    private readonly Dictionary<MarkdownTextBlock, RevealTrack> _tracks = new();

    private sealed class RevealTrack
    {
        public int TargetLength;
        public float RevealedCharacters;
        public double LineFadeElapsedMs;
        public double RiseElapsedMs;
        public bool IsActive;
    }

    /// <summary>Active reveal animation mode (default <see cref="StreamingRevealMode.None"/>).</summary>
    public StreamingRevealMode Mode { get; set; } = StreamingRevealMode.None;

    /// <summary>Fade-in duration (default 220 ms; zero disables fading).</summary>
    public TimeSpan FadeDuration { get; set; } = TimeSpan.FromMilliseconds(220);

    /// <summary>Rise animation duration for newly appearing blocks/lines (default 380 ms).</summary>
    public TimeSpan RiseDuration { get; set; } = TimeSpan.FromMilliseconds(380);

    /// <summary>Initial vertical rise distance in DIPs (default 4.0; zero disables rise).</summary>
    public double RiseOffset { get; set; } = 4.0;

    /// <summary>True when at least one text block still has an in-progress reveal animation.</summary>
    public bool HasActiveAnimations
    {
        get
        {
            foreach (var track in _tracks.Values)
            {
                if (track.IsActive) return true;
            }
            return false;
        }
    }

    /// <summary>Synchronizes tracked text blocks after a document update.</summary>
    public void OnDocumentUpdated(IEnumerable<MarkdownTextBlock> textBlocks, bool isStreamingAppend)
    {
        var seen = new HashSet<MarkdownTextBlock>();
        foreach (var block in textBlocks)
        {
            seen.Add(block);
            var len = block.Text.Length;

            if (Mode == StreamingRevealMode.None || !isStreamingAppend || block.HasSelection)
            {
                _tracks[block] = new RevealTrack
                {
                    TargetLength = len,
                    RevealedCharacters = len,
                    LineFadeElapsedMs = FadeDuration.TotalMilliseconds,
                    RiseElapsedMs = RiseDuration.TotalMilliseconds,
                    IsActive = false
                };
                block.FinishReveal();
                continue;
            }

            if (!_tracks.TryGetValue(block, out var track))
            {
                track = new RevealTrack
                {
                    TargetLength = len,
                    RevealedCharacters = 0f,
                    LineFadeElapsedMs = 0d,
                    RiseElapsedMs = 0d,
                    IsActive = len > 0 && (FadeDuration > TimeSpan.Zero || (RiseDuration > TimeSpan.Zero && RiseOffset > 0d))
                };
                _tracks[block] = track;
                ApplyTrackToBlock(block, track);
            }
            else if (len > track.TargetLength)
            {
                track.TargetLength = len;
                if (Mode == StreamingRevealMode.Line)
                {
                    track.LineFadeElapsedMs = 0d;
                    track.RiseElapsedMs = 0d;
                }
                track.IsActive = FadeDuration > TimeSpan.Zero || (RiseDuration > TimeSpan.Zero && RiseOffset > 0d);
                ApplyTrackToBlock(block, track);
            }
            else if (len < track.TargetLength)
            {
                track.TargetLength = len;
                track.RevealedCharacters = MathF.Min(track.RevealedCharacters, len);
                ApplyTrackToBlock(block, track);
            }
        }

        // Prune removed blocks
        if (_tracks.Count > seen.Count)
        {
            var stale = new List<MarkdownTextBlock>();
            foreach (var key in _tracks.Keys)
            {
                if (!seen.Contains(key)) stale.Add(key);
            }
            for (var i = 0; i < stale.Count; i++)
            {
                _tracks.Remove(stale[i]);
            }
        }
    }

    /// <summary>Advances all active reveal animations by <paramref name="delta"/> and returns <see langword="true"/> if any block changed.</summary>
    public bool Advance(TimeSpan delta)
    {
        if (delta <= TimeSpan.Zero || Mode == StreamingRevealMode.None)
        {
            return false;
        }

        var deltaMs = delta.TotalMilliseconds;
        var fadeMs = Math.Max(0d, FadeDuration.TotalMilliseconds);
        var riseMs = Math.Max(0d, RiseDuration.TotalMilliseconds);
        var anyChanged = false;

        foreach (var (block, track) in _tracks)
        {
            if (!track.IsActive) continue;

            if (block.HasSelection)
            {
                track.RevealedCharacters = track.TargetLength;
                track.LineFadeElapsedMs = fadeMs;
                track.RiseElapsedMs = riseMs;
                track.IsActive = false;
                block.FinishReveal();
                anyChanged = true;
                continue;
            }

            track.RiseElapsedMs = Math.Min(riseMs, track.RiseElapsedMs + deltaMs);

            if (Mode == StreamingRevealMode.Character)
            {
                if (fadeMs <= 0d)
                {
                    track.RevealedCharacters = track.TargetLength;
                }
                else
                {
                    var remaining = MathF.Max(1f, track.TargetLength - track.RevealedCharacters);
                    var charsPerMs = MathF.Max(remaining / (float)fadeMs, 1f / (float)fadeMs);
                    track.RevealedCharacters = MathF.Min(track.TargetLength, track.RevealedCharacters + (float)(charsPerMs * deltaMs));
                }

                var doneChars = track.RevealedCharacters >= track.TargetLength - 0.001f;
                var doneRise = riseMs <= 0d || RiseOffset <= 0d || track.RiseElapsedMs >= riseMs;
                if (doneChars && doneRise)
                {
                    track.RevealedCharacters = track.TargetLength;
                    track.IsActive = false;
                    block.FinishReveal();
                }
                else
                {
                    ApplyTrackToBlock(block, track);
                }
            }
            else // StreamingRevealMode.Line
            {
                track.LineFadeElapsedMs = Math.Min(fadeMs, track.LineFadeElapsedMs + deltaMs);
                var doneFade = fadeMs <= 0d || track.LineFadeElapsedMs >= fadeMs;
                var doneRise = riseMs <= 0d || RiseOffset <= 0d || track.RiseElapsedMs >= riseMs;
                if (doneFade && doneRise)
                {
                    track.IsActive = false;
                    block.FinishReveal();
                }
                else
                {
                    ApplyTrackToBlock(block, track);
                }
            }

            anyChanged = true;
        }

        return anyChanged;
    }

    /// <summary>Immediately completes all reveal animations (used when loading a complete document or selecting text).</summary>
    public void FinishAll()
    {
        foreach (var (block, track) in _tracks)
        {
            track.RevealedCharacters = track.TargetLength;
            track.LineFadeElapsedMs = FadeDuration.TotalMilliseconds;
            track.RiseElapsedMs = RiseDuration.TotalMilliseconds;
            track.IsActive = false;
            block.FinishReveal();
        }
    }

    private void ApplyTrackToBlock(MarkdownTextBlock block, RevealTrack track)
    {
        var riseMs = RiseDuration.TotalMilliseconds;
        var riseT = riseMs > 0d && RiseOffset > 0d ? Math.Clamp(track.RiseElapsedMs / riseMs, 0d, 1d) : 1d;
        // Cubic ease-out for gentle line rise
        var easedRise = 1d - Math.Pow(1d - riseT, 3d);
        var translateY = (float)(RiseOffset * (1d - easedRise));

        if (Mode == StreamingRevealMode.Character)
        {
            var wholeChars = Math.Clamp((int)MathF.Ceiling(track.RevealedCharacters), 0, track.TargetLength);
            var frac = track.RevealedCharacters - MathF.Floor(track.RevealedCharacters);
            var trailingAlpha = wholeChars == 0 ? 0f : (frac <= 0.001f ? 1f : frac);
            var opacity = FadeDuration <= TimeSpan.Zero ? 1f : MathF.Min(1f, MathF.Max(0.25f, (float)riseT));
            block.SetRevealState(wholeChars, trailingAlpha, opacity, translateY);
        }
        else
        {
            var fadeMs = FadeDuration.TotalMilliseconds;
            var opacity = fadeMs > 0d ? (float)Math.Clamp(track.LineFadeElapsedMs / fadeMs, 0d, 1d) : 1f;
            block.SetRevealState(-1, 1f, opacity, translateY);
        }
    }
}
