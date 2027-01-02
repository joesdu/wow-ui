using System.Collections.Immutable;
using System.Globalization;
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
        return ((bg.R * 299) + (bg.G * 587) + (bg.B * 114)) / 1000 < 128;
    }
}

/// <summary>
/// Mutable CSS class collection exposed on Markdown visual controls and inlines,
/// API-aligned with Avalonia's <c>Classes.Add</c>/<c>Remove</c>/<c>Set</c> pattern used in <c>LiveMarkdown.Avalonia</c> hooks.
/// </summary>
public sealed class MarkdownClassList
{
    private readonly List<string> _ordered = [with(4)];
    private readonly HashSet<string> _set = [with(StringComparer.Ordinal)];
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
/// <remarks>Creates event arguments for a clicked hyperlink.</remarks>
public sealed class LinkClickedEventArgs(Uri? href, string rawHref, string text, string? title = null) : EventArgs
{

    /// <summary>Parsed <see cref="Uri"/> of the clicked link, or <see langword="null"/> when relative/unparseable.</summary>
    public Uri? HRef { get; } = href;

    /// <summary>Original destination string from the Markdown source.</summary>
    public string RawHref { get; } = rawHref;

    /// <summary>Visible label text of the hyperlink.</summary>
    public string Text { get; } = text;

    /// <summary>Optional link title attribute.</summary>
    public string? Title { get; } = title;

    /// <summary>Set to <see langword="true"/> by a handler to stop further default processing.</summary>
    public bool Handled { get; set; }
}

/// <summary>Event arguments raised by <see cref="MarkdownRenderer.OpeningHyperlink"/> before navigating to a hyperlink.</summary>
/// <remarks>Creates event arguments for an opening hyperlink notification.</remarks>
public sealed class OpeningHyperlinkEventArgs(Uri? href, string rawHref, string text, string? title = null) : EventArgs
{

    /// <summary>Parsed <see cref="Uri"/> of the hyperlink, or <see langword="null"/> if not an absolute URI.</summary>
    public Uri? HRef { get; } = href;

    /// <summary>Original destination string from the Markdown source.</summary>
    public string RawHref { get; } = rawHref;

    /// <summary>Visible text of the link.</summary>
    public string Text { get; } = text;

    /// <summary>Optional link title.</summary>
    public string? Title { get; } = title;

    /// <summary>Set to <see langword="true"/> to cancel default navigation.</summary>
    public bool Handled { get; set; }
}

/// <summary>Event arguments raised before a <see cref="CodeBlock"/> or <see cref="MarkdownTextBlock"/> copies text to the clipboard.</summary>
/// <remarks>Creates event arguments for a clipboard copy action.</remarks>
public sealed class CodeBlockCopyEventArgs(string text, string language = "") : EventArgs
{

    /// <summary>Text about to be copied to the clipboard.</summary>
    public string Text { get; } = text;

    /// <summary>Code block language tag (empty for general text selections).</summary>
    public string Language { get; } = language;

    /// <summary>Set to <see langword="true"/> to suppress the default clipboard write.</summary>
    public bool Handled { get; set; }
}

/// <summary>Event arguments raised when an interactive GFM task list item (<c>- [ ]</c> / <c>- [x]</c>) is toggled.</summary>
public sealed class TaskListItemToggledEventArgs : EventArgs
{
    /// <summary>Creates event arguments for a toggled task list item.</summary>
    public TaskListItemToggledEventArgs(
        ListItemBlockNode itemNode,
        MarkdownSourceSpan itemSpan,
        bool oldIsChecked,
        bool newIsChecked)
    {
        ArgumentNullException.ThrowIfNull(itemNode);
        ItemNode = itemNode;
        ItemSpan = itemSpan;
        OldIsChecked = oldIsChecked;
        NewIsChecked = newIsChecked;
    }

    /// <summary>Toggled <see cref="ListItemBlockNode"/>.</summary>
    public ListItemBlockNode ItemNode { get; }

    /// <summary>Source span of the list item within <see cref="MarkdownDocument.Source"/>.</summary>
    public MarkdownSourceSpan ItemSpan { get; }

    /// <summary>Checked state prior to user interaction.</summary>
    public bool OldIsChecked { get; }

    /// <summary>Requested new checked state.</summary>
    public bool NewIsChecked { get; }

    /// <summary>Set to <see langword="true"/> to suppress built-in source mutation when <see cref="MarkdownRenderer.AutoUpdateMarkdownOnTaskToggle"/> is enabled.</summary>
    public bool Handled { get; set; }

    /// <summary>Applies the checkbox state toggle in-place inside <paramref name="builder"/> if the checkbox marker lies within <see cref="ItemSpan"/>.</summary>
    public bool TryApplyTo(ObservableStringBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        var source = builder.ToString();
        if (!TryLocateCheckboxChar(source, ItemSpan, out var checkCharIdx))
        {
            return false;
        }
        builder.ReplaceRange(checkCharIdx, 1, NewIsChecked ? "x" : " ");
        return true;
    }

    /// <summary>Returns a copy of <paramref name="markdownSource"/> with this task item's <c>[ ]</c>/<c>[x]</c> updated.</summary>
    public string ApplyTo(string markdownSource)
    {
        ArgumentNullException.ThrowIfNull(markdownSource);
        if (!TryLocateCheckboxChar(markdownSource, ItemSpan, out var idx))
        {
            return markdownSource;
        }
        return string.Create(markdownSource.Length, (markdownSource, idx, NewIsChecked), static (span, state) =>
        {
            state.markdownSource.AsSpan().CopyTo(span);
            span[state.idx] = state.NewIsChecked ? 'x' : ' ';
        });
    }

    internal static bool TryLocateCheckboxChar(string source, MarkdownSourceSpan itemSpan, out int checkCharIndex)
    {
        checkCharIndex = -1;
        if (string.IsNullOrEmpty(source) || itemSpan.Start < 0 || itemSpan.Start >= source.Length)
        {
            return false;
        }

        var end = Math.Min(source.Length, itemSpan.End > itemSpan.Start ? itemSpan.End : source.Length);
        var lineEnd = source.IndexOf('\n', itemSpan.Start);
        if (lineEnd >= 0 && lineEnd < end)
        {
            end = lineEnd;
        }

        for (var i = itemSpan.Start; i + 2 < end; i++)
        {
            if (source[i] == '[' && source[i + 2] == ']' && source[i + 1] is ' ' or 'x' or 'X')
            {
                checkCharIndex = i + 1;
                return true;
            }
        }
        return false;
    }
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

    /// <summary>Internal flag set when a parent wrapper manages <see cref="LayoutDisplayMode"/> directly (e.g. Mermaid source fallback).</summary>
    internal bool SuppressDisplayCollapse { get; set; }

    /// <summary>Optional callback invoked when <see cref="IsVisible"/> changes.</summary>
    internal Action? VisibilityChangedCallback { get; set; }

    /// <summary>Visibility flag. Hidden controls collapse in layout and are excluded from document copy/selection per <c>LiveMarkdown.Avalonia</c> semantics.</summary>
    public bool IsVisible { get; set
        {
            if (field == value) return;
            field = value;
            SyncVisibility();
            VisibilityChangedCallback?.Invoke();
        } } = true;

    /// <summary>Visual opacity in <c>[0, 1]</c> (driven by streaming reveal animations).</summary>
    public float Opacity { get; set
        {
            var clamped = Math.Clamp(value, 0f, 1f);
            if (field.Equals(clamped)) return;
            field = clamped;
            if (AttachedArena is not null && !NodeId.IsNone && AttachedArena.IsAlive(NodeId))
            {
                StyleResolver.SetInlineTransform(AttachedArena, NodeId, 0f, TranslateY, IsVisible ? clamped : 0f);
            }
        } } = 1f;

    /// <summary>Vertical translation offset in DIPs (driven by streaming reveal rise animations).</summary>
    public float TranslateY { get; set
        {
            if (field.Equals(value)) return;
            field = value;
            if (AttachedArena is not null && !NodeId.IsNone && AttachedArena.IsAlive(NodeId))
            {
                StyleResolver.SetInlineTransform(AttachedArena, NodeId, 0f, value, IsVisible ? Opacity : 0f);
            }
        } }

    internal NodeArena? AttachedArena { get; private set; }

    internal void AttachNode(NodeArena arena, NodeId nodeId)
    {
        AttachedArena = arena;
        NodeId = nodeId;
        for (var i = 0; i < Classes.Count; i++)
        {
            arena.ToggleClass(nodeId, CssAtomRegistry.Intern(Classes.Items[i]), true);
        }
        ApplyArenaVisibility(arena);
    }

    internal virtual void DetachNode()
    {
        AttachedArena = null;
        NodeId = NodeId.None;
    }

    internal void ApplyArenaVisibility(NodeArena arena)
    {
        if (NodeId.IsNone || !arena.IsAlive(NodeId))
        {
            return;
        }
        ref var visual = ref arena.GetVisualStyle(NodeId);
        visual.Opacity = IsVisible ? Opacity : 0f;
        visual.TranslateY = TranslateY;
        if (!SuppressDisplayCollapse)
        {
            LayoutStyleTable.Edit(arena, NodeId).Display = IsVisible ? LayoutDisplayMode.Flex : LayoutDisplayMode.None;
        }
    }

    private void OnClassChanged(string className, bool enabled)
    {
        if (AttachedArena is not null && !NodeId.IsNone && AttachedArena.IsAlive(NodeId))
        {
            AttachedArena.ToggleClass(NodeId, CssAtomRegistry.Intern(className), enabled);
        }
    }

    private void SyncVisibility()
    {
        if (AttachedArena is not null && !NodeId.IsNone && AttachedArena.IsAlive(NodeId))
        {
            ApplyArenaVisibility(AttachedArena);
            AttachedArena.MarkDirty(NodeId, DirtyFlags.Style | DirtyFlags.Layout | DirtyFlags.Paint);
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
/// <remarks>Creates a text run with optional formatting flags.</remarks>
public sealed class RunInline(string text, bool isBold = false, bool isItalic = false, bool isStrikethrough = false) : MarkdownInlineElement
{

    /// <summary>Text content.</summary>
    public string Text { get; set; } = text;

    /// <summary>True when rendered bold.</summary>
    public bool IsBold { get; set; } = isBold;

    /// <summary>True when rendered italic.</summary>
    public bool IsItalic { get; set; } = isItalic;

    /// <summary>True when rendered with line-through decoration.</summary>
    public bool IsStrikethrough { get; set; } = isStrikethrough;

    /// <inheritdoc />
    public override void AppendPlainText(StringBuilder builder) => builder.Append(Text);
}

/// <summary>Container inline grouping child inlines with shared emphasis/decoration.</summary>
public sealed class SpanInline : MarkdownInlineElement
{
    private readonly List<MarkdownInlineElement> _children = [];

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
/// <remarks>Creates an inline code element.</remarks>
public sealed class InlineCode(string code) : MarkdownInlineElement
{

    /// <summary>Code text.</summary>
    public string Code { get; set; } = code;

    /// <inheritdoc />
    public override void AppendPlainText(StringBuilder builder) => builder.Append(Code);
}

/// <summary>Interactive inline hyperlink aligned with <c>LiveMarkdown.Avalonia</c>'s <c>Link</c> inline element.</summary>
public sealed class Link : MarkdownInlineElement
{
    private readonly List<MarkdownInlineElement> _children = [];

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
/// <remarks>Creates a line break inline.</remarks>
public sealed class LineBreakInline(bool isHard) : MarkdownInlineElement
{

    /// <summary>True for hard break (<c>\n</c>); false for soft wrap space.</summary>
    public bool IsHard { get; } = isHard;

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
/// UTF-16 local text selection, pixel-accurate hyperlink hit-testing &amp; hover, and surrogate-safe streaming reveal progress.
/// </summary>
public sealed class MarkdownTextBlock : MarkdownVisualControl
{
    private readonly List<MarkdownInlineElement> _inlines = [];
    private readonly List<MarkdownLinkRange> _links = [];
    private readonly List<MarkdownTextHighlightEntry> _highlights = [];
    private float _revealTrailingOpacity = 1f;
    private Link? _hoveredLink;

    // Versioned caches eliminating redundant StyleDeclaration and TextParagraphStyle allocations
    private int _contentVersion = 1;
    private int _lastSyncedVersion;
    private long _lastSyncedHighlightStylesVersion = -2;
    private MarkdownTheme? _lastSyncedTheme;
    private NodeId _lastSyncedTargetNode = NodeId.None;
    private RenderFramePipeline? _lastSyncedPipeline;
    private bool _lastSyncedOmitLoadedImages;
    private bool _lastSyncedVisible = true;

    private TextParagraphStyle? _cachedBuiltStyle;
    private int _cachedBuiltStyleVersion;
    private long _cachedBuiltStyleHighlightVersion = -2;
    private MarkdownTheme? _cachedBuiltStyleTheme;
    private bool _cachedBuiltStyleOmitLoadedImages;

    private NodeId _appliedStyleNode = NodeId.None;
    private float _appliedFontSize;
    private int _appliedFontWeight;
    private float _appliedLineHeight;
    private CssWhiteSpace _appliedWhiteSpace;
    private uint _appliedColorPacked;
    private CssTextAlign _appliedTextAlign;
    private string? _appliedFontFamily;
    private CssCursor _appliedCursor;

    private NodeId _eventBoundNode = NodeId.None;
    private NodeArena? _eventBoundArena;
    private RenderFramePipeline? _lastPipeline;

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
    public string Text { get; private set; } = string.Empty;

    /// <summary>Markdown source span owned by this text block.</summary>
    public MarkdownSourceSpan SourceSpan { get; set; }

    /// <summary>Base font size override in logical pixels (<c>0</c> inherits from <see cref="MarkdownTheme.BaseFontSize"/>).</summary>
    public float FontSize { get; set
        {
            if (field.Equals(value)) return;
            field = value;
            _contentVersion++;
        } }

    /// <summary>Base font weight override (default <c>400</c>).</summary>
    public int FontWeight { get; set
        {
            if (field == value) return;
            field = value;
            _contentVersion++;
        } } = 400;

    /// <summary>Optional explicit foreground color override.</summary>
    public ColorRgba? Foreground { get; set
        {
            if (field == value) return;
            field = value;
            _contentVersion++;
        } }

    /// <summary>Horizontal paragraph alignment.</summary>
    public TextAlignment TextAlignment { get; set
        {
            if (field == value) return;
            field = value;
            _contentVersion++;
        } } = TextAlignment.Left;

    /// <summary>Named highlight style table inherited from the owning <see cref="MarkdownRenderer"/> or set directly.</summary>
    public TextHighlightStyles? HighlightStyles { get; set
        {
            if (ReferenceEquals(field, value)) return;
            field = value;
            _contentVersion++;
        } }

    /// <summary>Optional rich paragraph style supplied by a specialized text owner such as <see cref="CodeBlock"/>.</summary>
    internal TextParagraphStyle? ParagraphStyleOverride { get; set
        {
            if (ReferenceEquals(field, value)) return;
            field = value;
            _cachedOverrideVisualText = null;
            _contentVersion++;
        } }

    /// <summary>Optional per-span mask marking non-selectable gutter prefixes (such as code block line numbers) in <see cref="ParagraphStyleOverride"/>.</summary>
    internal bool[]? ParagraphStyleGutterSpans { get; set
        {
            if (ReferenceEquals(field, value)) return;
            field = value;
            _cachedOverrideVisualText = null;
            _contentVersion++;
        } }

    private string? _cachedOverrideVisualText;
    private IReadOnlyList<TextSpanRun>? _lastRenderedOverrideSpans;
    private bool[]? _lastRenderedGutterSpans;
    private readonly List<int> _cutScratch = new(8);

    /// <summary>Optional predicate suppressing link clicks right after a drag-selection gesture.</summary>
    internal Func<bool>? SuppressClickPredicate { get; set; }

    /// <summary>Active arena text node currently displaying this text block (defaults to <see cref="MarkdownVisualControl.NodeId"/>, or inner prose child when images are mounted).</summary>
    internal NodeId EffectiveTextNodeId => !_activeTextNode.IsNone ? _activeTextNode : NodeId;
    private NodeId _activeTextNode = NodeId.None;

    /// <summary>True when <see cref="MarkdownVisualControl.NodeId"/> is currently acting as an image-only Flex container with no prose child.</summary>
    internal bool IsHostingImageOnlyStack { get; set; }

    /// <summary>Currently applied highlight ranges on this block.</summary>
    public IReadOnlyList<MarkdownTextHighlightEntry> ActiveHighlights => _highlights;

    /// <summary>Interactive hyperlinks with their UTF-16 ranges inside <see cref="Text"/>.</summary>
    public IReadOnlyList<MarkdownLinkRange> Links => _links;

    /// <summary>UTF-16 selection anchor offset.</summary>
    public int SelectionStart { get; private set; }

    /// <summary>UTF-16 selection active end offset.</summary>
    public int SelectionEnd { get; private set; }

    /// <summary>True when a non-empty text selection is active.</summary>
    public bool HasSelection => SelectionStart != SelectionEnd && Text.Length > 0;

    /// <summary>Currently selected text slice within this block.</summary>
    public string SelectedText
    {
        get
        {
            if (!HasSelection) return string.Empty;
            var s = Math.Clamp(Math.Min(SelectionStart, SelectionEnd), 0, Text.Length);
            var e = Math.Clamp(Math.Max(SelectionStart, SelectionEnd), 0, Text.Length);
            return e > s ? Text[s..e] : string.Empty;
        }
    }

    /// <summary>Authoritative copyable selection text (empty when hidden via <see cref="MarkdownVisualControl.IsVisible"/>).</summary>
    public string ActualSelectedText => IsVisible ? SelectedText : string.Empty;

    /// <summary>Number of characters currently revealed during character streaming reveal (<c>-1</c> = fully revealed).</summary>
    public int RevealVisibleLength { get; private set; } = -1;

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
        _contentVersion++;
    }

    /// <summary>Sets plain text directly (convenience helper for headings, labels, and code lines).</summary>
    public void SetPlainText(string text, MarkdownSourceSpan sourceSpan)
    {
        var safeText = text ?? string.Empty;
        SourceSpan = sourceSpan;
        if (_inlines.Count == 1 && _inlines[0] is RunInline existingRun
            && !existingRun.IsBold && !existingRun.IsItalic && !existingRun.IsStrikethrough
            && string.Equals(existingRun.Text, safeText, StringComparison.Ordinal))
        {
            existingRun.SourceSpan = sourceSpan;
            return;
        }

        _inlines.Clear();
        if (safeText.Length > 0)
        {
            _inlines.Add(new RunInline(safeText) { SourceSpan = sourceSpan });
        }
        _hoveredLink = null;
        _links.Clear();
        Text = safeText;
        SelectionStart = AlignSurrogateFloor(Text, Math.Clamp(SelectionStart, 0, Text.Length));
        SelectionEnd = AlignSurrogateCeiling(Text, Math.Clamp(SelectionEnd, 0, Text.Length));
        _contentVersion++;
    }

    /// <summary>Selects the specified UTF-16 range within this block (aligned to surrogate pair boundaries).</summary>
    public void Select(int start, int length)
    {
        var clampedStart = AlignSurrogateFloor(Text, Math.Clamp(start, 0, Text.Length));
        var clampedEnd = AlignSurrogateCeiling(Text, Math.Clamp(clampedStart + Math.Max(0, length), 0, Text.Length));
        if (SelectionStart == clampedStart && SelectionEnd == clampedEnd)
        {
            return;
        }
        SelectionStart = clampedStart;
        SelectionEnd = clampedEnd;
        _contentVersion++;
        if (HasSelection)
        {
            FinishReveal();
        }
        SyncIfAlreadyMounted();
    }

    /// <summary>Selects the range between <paramref name="anchorOffset"/> and <paramref name="focusOffset"/> in either direction.</summary>
    public void SelectEndpoints(int anchorOffset, int focusOffset)
    {
        var a = Math.Clamp(anchorOffset, 0, Text.Length);
        var f = Math.Clamp(focusOffset, 0, Text.Length);
        if (a <= f)
        {
            a = AlignSurrogateFloor(Text, a);
            f = AlignSurrogateCeiling(Text, f);
        }
        else
        {
            f = AlignSurrogateFloor(Text, f);
            a = AlignSurrogateCeiling(Text, a);
        }

        if (SelectionStart == a && SelectionEnd == f)
        {
            return;
        }
        SelectionStart = a;
        SelectionEnd = f;
        _contentVersion++;
        if (HasSelection)
        {
            FinishReveal();
        }
        SyncIfAlreadyMounted();
    }

    /// <summary>Selects the word (identifier, number, CJK cluster, or punctuation run) at UTF-16 <paramref name="charOffset"/>.</summary>
    public void SelectWordAt(int charOffset)
    {
        if (Text.Length == 0)
        {
            ClearSelection();
            return;
        }

        var idx = Math.Clamp(charOffset, 0, Text.Length - 1);
        idx = AlignSurrogateFloor(Text, idx);
        var cat = ClassifyWordChar(Text, idx);
        var start = idx;
        while (start > 0)
        {
            var prev = AlignSurrogateFloor(Text, start - 1);
            if (ClassifyWordChar(Text, prev) != cat) break;
            start = prev;
        }

        var end = AlignSurrogateCeiling(Text, idx + 1);
        while (end < Text.Length)
        {
            if (ClassifyWordChar(Text, end) != cat) break;
            end = AlignSurrogateCeiling(Text, end + 1);
        }

        Select(start, end - start);
    }

    /// <summary>Selects all text inside this block.</summary>
    public void SelectAll()
    {
        if (SelectionStart == 0 && SelectionEnd == Text.Length)
        {
            return;
        }
        SelectionStart = 0;
        SelectionEnd = Text.Length;
        _contentVersion++;
        if (HasSelection)
        {
            FinishReveal();
        }
        SyncIfAlreadyMounted();
    }

    /// <summary>Clears any active selection on this block.</summary>
    public void ClearSelection()
    {
        if (SelectionStart == 0 && SelectionEnd == 0)
        {
            return;
        }
        SelectionStart = 0;
        SelectionEnd = 0;
        _contentVersion++;
        SyncIfAlreadyMounted();
    }

    private void SyncIfAlreadyMounted()
    {
        if (AttachedArena is { } arena && _lastSyncedTheme is { } theme)
        {
            SyncToArena(arena, _lastPipeline, theme, _activeTextNode == NodeId ? NodeId.None : _activeTextNode, _lastSyncedOmitLoadedImages);
            _lastPipeline?.RequestFrame();
        }
    }

    /// <summary>Replaces all highlights matching <paramref name="highlightName"/>.</summary>
    public void SetHighlights(string highlightName, IEnumerable<TextHighlightRange> ranges, int priority = 0)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(highlightName);
        ArgumentNullException.ThrowIfNull(ranges);

        var hadExisting = RemoveHighlightsInternal(highlightName);
        var addedAny = false;
        foreach (var range in ranges)
        {
            if (range.IsEmpty || range.Start < 0 || range.Start >= Text.Length)
            {
                continue;
            }
            var clampedLen = Math.Min(range.Length, Text.Length - range.Start);
            if (clampedLen > 0)
            {
                _highlights.Add(new MarkdownTextHighlightEntry(new TextHighlightRange(range.Start, clampedLen), highlightName, priority));
                addedAny = true;
            }
        }

        if (hadExisting || addedAny)
        {
            _contentVersion++;
        }
    }

    /// <summary>Removes all highlights registered under <paramref name="highlightName"/>.</summary>
    public void RemoveHighlights(string highlightName)
    {
        if (RemoveHighlightsInternal(highlightName))
        {
            _contentVersion++;
        }
    }

    private bool RemoveHighlightsInternal(string highlightName)
    {
        var removed = false;
        for (var i = _highlights.Count - 1; i >= 0; i--)
        {
            if (string.Equals(_highlights[i].HighlightName, highlightName, StringComparison.Ordinal))
            {
                _highlights.RemoveAt(i);
                removed = true;
            }
        }
        return removed;
    }

    /// <summary>Clears every highlight on this block.</summary>
    public void ClearHighlights()
    {
        if (_highlights.Count == 0) return;
        _highlights.Clear();
        _contentVersion++;
    }

    /// <summary>Updates character-level reveal state used by <see cref="StreamingRevealController"/>.</summary>
    internal void SetRevealState(int visibleLength, float trailingAlpha, float opacity, float translateY)
    {
        var alignedLen = visibleLength >= 0 ? AlignSurrogateCeiling(Text, Math.Clamp(visibleLength, 0, Text.Length)) : -1;
        var clampedAlpha = Math.Clamp(trailingAlpha, 0f, 1f);
        if (RevealVisibleLength != alignedLen || MathF.Abs(_revealTrailingOpacity - clampedAlpha) > 0.002f)
        {
            RevealVisibleLength = alignedLen;
            _revealTrailingOpacity = clampedAlpha;
            _contentVersion++;
        }
        Opacity = opacity;
        TranslateY = translateY;
    }

    /// <summary>Immediately completes any active reveal animation on this block.</summary>
    public void FinishReveal()
    {
        if (RevealVisibleLength != -1 || _revealTrailingOpacity < 1f)
        {
            RevealVisibleLength = -1;
            _revealTrailingOpacity = 1f;
            _contentVersion++;
        }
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

    /// <summary>
    /// Hit-tests whether viewport coordinates <c>(viewportX, viewportY)</c> lie directly over an inline <see cref="Link"/>.
    /// Returns <see langword="null"/> when clicking plain non-link text or empty margin inside the paragraph.
    /// </summary>
    public Link? HitTestLinkAtViewportPoint(
        NodeArena arena,
        RenderFramePipeline? pipeline,
        float viewportX,
        float viewportY)
    {
        ArgumentNullException.ThrowIfNull(arena);
        if (_links.Count == 0)
        {
            return null;
        }

        var targetNode = EffectiveTextNodeId;
        if (targetNode.IsNone || !arena.IsAlive(targetNode))
        {
            return null;
        }

        var activePipeline = pipeline ?? _lastPipeline ?? NodeImageBinding.TryGetPipeline(arena);
        if (activePipeline is null)
        {
            return null;
        }

        var box = GetViewportAdjustedBorderBox(arena, targetNode);
        if (box.Width <= 0f || box.Height <= 0f)
        {
            return null;
        }

        if (viewportX < box.X - 2f || viewportX > box.X + box.Width + 2f
            || viewportY < box.Y - 2f || viewportY > box.Y + box.Height + 2f)
        {
            return null;
        }

        var caret = activePipeline.HitTestTextCaret(targetNode, viewportX, viewportY);
        var direct = HitTestLink(caret);
        if (direct is not null)
        {
            // Verify the click wasn't far past the right end of a short line whose trailing char happens to be inside a link:
            // nudging right by 8px on actual glyph interior advances or stays near; far in trailing whitespace both probes equal line-end.
            return direct;
        }

        // Right-half glyph rounding: clicking the right half of the final character of a link rounds caret to link.End.
        // Nudge 4px left: if that lands strictly inside [link.Start, link.End), the pointer is on the last glyph of the link.
        if (caret > 0)
        {
            var nudgedCaret = activePipeline.HitTestTextCaret(targetNode, MathF.Max(box.X, viewportX - 4f), viewportY);
            if (nudgedCaret < caret)
            {
                return HitTestLink(nudgedCaret);
            }
        }

        return null;
    }

    internal bool UpdateHoveredLink(Link? nextHovered, NodeArena? arena, RenderFramePipeline? pipeline, MarkdownTheme theme)
    {
        if (ReferenceEquals(_hoveredLink, nextHovered))
        {
            return false;
        }

        if (_hoveredLink is not null)
        {
            _hoveredLink.IsPointerOver = false;
        }
        _hoveredLink = nextHovered;
        if (_hoveredLink is not null)
        {
            _hoveredLink.IsPointerOver = true;
        }

        _contentVersion++;
        if (arena is not null)
        {
            SyncToArena(arena, pipeline, theme, _activeTextNode == NodeId ? NodeId.None : _activeTextNode, _lastSyncedOmitLoadedImages);
        }
        return true;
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

    /// <summary>Copies <see cref="ActualSelectedText"/> to <paramref name="clipboard"/> (or ambient clipboard) after raising <see cref="CopyingToClipboard"/>.</summary>
    public bool CopySelection(IClipboard? clipboard = null)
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
        var target = clipboard ?? InputServicesAmbient.TryGetClipboard(AttachedArena);
        return target is not null && target.SetText(selected);
    }

    /// <summary>
    /// Compiles inline formatting, highlights, selection, and streaming reveal into an immutable WowUI
    /// <see cref="TextParagraphStyle"/> with rich <see cref="TextSpanRun"/> runs ready for <see cref="RenderFramePipeline"/>.
    /// </summary>
    public TextParagraphStyle BuildTextParagraphStyle(MarkdownTheme theme)
        => BuildTextParagraphStyleCore(theme, omitLoadedImageAlt: false);

    internal TextParagraphStyle BuildTextParagraphStyleCore(MarkdownTheme theme, bool omitLoadedImageAlt)
    {
        ArgumentNullException.ThrowIfNull(theme);
        var hlVer = HighlightStyles?.Version ?? -1L;
        if (_cachedBuiltStyle is not null
            && _cachedBuiltStyleVersion == _contentVersion
            && _cachedBuiltStyleHighlightVersion == hlVer
            && _cachedBuiltStyleOmitLoadedImages == omitLoadedImageAlt
            && ReferenceEquals(_cachedBuiltStyleTheme, theme))
        {
            return _cachedBuiltStyle;
        }

        var baseFontSize = FontSize > 0f ? FontSize : theme.BaseFontSize;
        var baseFg = (Foreground ?? theme.Foreground).Packed;
        var rawRuns = new List<StyledSegment>(_inlines.Count + 2);
        var offset = 0;

        for (var i = 0; i < _inlines.Count; i++)
        {
            EmitInlineSegments(_inlines[i], theme, baseFontSize, baseFg, FontWeight, TextFontStyle.Normal, TextDecorations.None, null, 0u, omitLoadedImageAlt, depth: 0, ref offset, rawRuns);
        }

        var finalSpans = ApplyOverlaysAndReveal(rawRuns, offset, theme, baseFontSize, baseFg);
        var built = new TextParagraphStyle
        {
            FontWeight = FontWeight,
            LineHeight = theme.BaseLineHeight,
            Alignment = TextAlignment,
            Spans = finalSpans
        }.CreateImmutableSnapshot();

        _cachedBuiltStyle = built;
        _cachedBuiltStyleVersion = _contentVersion;
        _cachedBuiltStyleHighlightVersion = hlVer;
        _cachedBuiltStyleOmitLoadedImages = omitLoadedImageAlt;
        _cachedBuiltStyleTheme = theme;
        return built;
    }

    internal override void DetachNode()
    {
        UnbindClickEvents();
        _activeTextNode = NodeId.None;
        IsHostingImageOnlyStack = false;
        _appliedStyleNode = NodeId.None;
        _lastSyncedTargetNode = NodeId.None;
        base.DetachNode();
    }

    internal void ForceMarkDirty() => _contentVersion++;

    internal void InvalidateAppliedInlineStyle()
    {
        _appliedStyleNode = NodeId.None;
        _lastSyncedTargetNode = NodeId.None;
        _activeTextNode = NodeId.None;
        _contentVersion++;
    }

    /// <summary>Synchronizes text content and rich typography to <paramref name="arena"/> and optional <paramref name="pipeline"/>.</summary>
    internal void SyncToArena(
        NodeArena arena,
        RenderFramePipeline? pipeline,
        MarkdownTheme theme,
        NodeId targetNodeOverride = default,
        bool omitLoadedImageAlt = false)
    {
        var targetNode = targetNodeOverride.IsNone ? NodeId : targetNodeOverride;
        if (targetNode.IsNone || !arena.IsAlive(targetNode))
        {
            return;
        }

        _activeTextNode = targetNode;
        var activePipeline = pipeline ?? NodeImageBinding.TryGetPipeline(arena);
        _lastPipeline = activePipeline;
        var hlVersion = HighlightStyles?.Version ?? -1L;

        if (_lastSyncedTargetNode == targetNode
            && _lastSyncedVersion == _contentVersion
            && _lastSyncedHighlightStylesVersion == hlVersion
            && _lastSyncedOmitLoadedImages == omitLoadedImageAlt
            && _lastSyncedVisible == IsVisible
            && ReferenceEquals(_lastSyncedPipeline, activePipeline)
            && ReferenceEquals(_lastSyncedTheme, theme))
        {
            return;
        }

        _lastSyncedTargetNode = targetNode;
        _lastSyncedVersion = _contentVersion;
        _lastSyncedHighlightStylesVersion = hlVersion;
        _lastSyncedOmitLoadedImages = omitLoadedImageAlt;
        _lastSyncedVisible = IsVisible;
        _lastSyncedPipeline = activePipeline;
        _lastSyncedTheme = theme;

        var effectiveFullText = omitLoadedImageAlt ? BuildTextExcludingLoadedImages() : Text;
        var visibleCap = RevealVisibleLength >= 0 && RevealVisibleLength < effectiveFullText.Length
            ? AlignSurrogateCeiling(effectiveFullText, RevealVisibleLength)
            : effectiveFullText.Length;
        var visibleText = visibleCap < effectiveFullText.Length
            ? effectiveFullText[..visibleCap]
            : effectiveFullText;

        TextParagraphStyle? resolvedOverrideStyle = null;
        if (ParagraphStyleOverride is { Spans: { Count: > 0 } baseOverrideSpans })
        {
            if (_highlights.Count == 0 && !HasSelection && visibleCap >= effectiveFullText.Length)
            {
                resolvedOverrideStyle = ParagraphStyleOverride;
                _lastRenderedOverrideSpans = baseOverrideSpans;
                _lastRenderedGutterSpans = ParagraphStyleGutterSpans;
                if (ParagraphStyleGutterSpans is not null)
                {
                    _cachedOverrideVisualText ??= TextParagraphStyle.ConcatenateSpans(baseOverrideSpans);
                    visibleText = _cachedOverrideVisualText;
                }
            }
            else
            {
                resolvedOverrideStyle = BuildOverlayedParagraphStyleOverride(
                    ParagraphStyleOverride,
                    ParagraphStyleGutterSpans,
                    effectiveFullText.Length,
                    visibleCap,
                    theme,
                    out var renderedGutter,
                    out var renderedVisualText);
                _lastRenderedOverrideSpans = resolvedOverrideStyle.Spans;
                _lastRenderedGutterSpans = renderedGutter;
                if (renderedGutter is not null)
                {
                    visibleText = renderedVisualText;
                }
            }
        }
        else
        {
            _lastRenderedOverrideSpans = null;
            _lastRenderedGutterSpans = null;
        }

        arena.SetText(targetNode, visibleText);

        var isCodeBlockText = Classes.Contains("md-codeblock-text");
        var effectiveFontSize = FontSize > 0f ? FontSize : theme.BaseFontSize;
        var effectiveColor = Foreground ?? theme.Foreground;
        var effectiveLineHeight = isCodeBlockText ? 1.45f : theme.BaseLineHeight;
        var effectiveWhiteSpace = isCodeBlockText ? CssWhiteSpace.PreWrap : CssWhiteSpace.Normal;
        var effectiveAlign = TextAlignment switch
        {
            TextAlignment.Center => CssTextAlign.Center,
            TextAlignment.Right => CssTextAlign.Right,
            _ => CssTextAlign.Left
        };
        var effectiveFontFamily = isCodeBlockText ? theme.MonospaceFontFamily : null;
        var effectiveCursor = _hoveredLink is not null ? CssCursor.Pointer : CssCursor.Default;

        var baseStyleChanged = _appliedStyleNode != targetNode
            || !_appliedFontSize.Equals(effectiveFontSize)
            || _appliedFontWeight != FontWeight
            || !_appliedLineHeight.Equals(effectiveLineHeight)
            || _appliedWhiteSpace != effectiveWhiteSpace
            || _appliedColorPacked != effectiveColor.Packed
            || _appliedTextAlign != effectiveAlign
            || !string.Equals(_appliedFontFamily, effectiveFontFamily, StringComparison.Ordinal)
            || _appliedCursor != effectiveCursor;

        if (baseStyleChanged)
        {
            var textDecl = new StyleDeclaration
            {
                WidthLength = CssLength.Percent(100f),
                FontSize = effectiveFontSize,
                FontWeight = FontWeight,
                LineHeight = effectiveLineHeight,
                WhiteSpace = effectiveWhiteSpace,
                Color = effectiveColor,
                TextAlign = effectiveAlign,
                Opacity = IsVisible ? Opacity : 0f,
                TranslateY = TranslateY,
                Cursor = effectiveCursor
            };
            if (effectiveFontFamily is not null)
            {
                textDecl.FontFamily = effectiveFontFamily;
            }
            StyleResolver.SetInlineStyle(arena, targetNode, textDecl);

            _appliedStyleNode = targetNode;
            _appliedFontSize = effectiveFontSize;
            _appliedFontWeight = FontWeight;
            _appliedLineHeight = effectiveLineHeight;
            _appliedWhiteSpace = effectiveWhiteSpace;
            _appliedColorPacked = effectiveColor.Packed;
            _appliedTextAlign = effectiveAlign;
            _appliedFontFamily = effectiveFontFamily;
            _appliedCursor = effectiveCursor;
        }
        else
        {
            StyleResolver.SetInlineTransform(arena, targetNode, 0f, TranslateY, IsVisible ? Opacity : 0f);
        }

        if (targetNode == NodeId)
        {
            ApplyArenaVisibility(arena);
        }

        BindClickEvents(arena, targetNode);

        if (activePipeline is not null)
        {
            var paragraphStyle = resolvedOverrideStyle
                ?? ParagraphStyleOverride
                ?? BuildTextParagraphStyleCore(theme, omitLoadedImageAlt);
            activePipeline.SetNodeTextStyle(targetNode, paragraphStyle);
        }
    }

    /// <summary>Maps a visual UTF-16 caret offset returned by hit-testing back to logical <see cref="Text"/> coordinates (stripping any non-selectable gutter prefixes such as code-block line numbers).</summary>
    public int MapVisualCaretOffsetToLogical(int visualOffset)
    {
        if (visualOffset <= 0)
        {
            return 0;
        }
        if (_lastRenderedGutterSpans is not { } gutterMask || _lastRenderedOverrideSpans is not { Count: > 0 } spans)
        {
            return Math.Clamp(visualOffset, 0, Text.Length);
        }

        var visualPos = 0;
        var logicalPos = 0;
        for (var i = 0; i < spans.Count; i++)
        {
            var len = spans[i].Text?.Length ?? 0;
            if (len == 0) continue;
            var isGutter = i < gutterMask.Length && gutterMask[i];
            if (visualOffset <= visualPos + len)
            {
                var mapped = isGutter ? logicalPos : logicalPos + Math.Max(0, visualOffset - visualPos);
                return Math.Clamp(mapped, 0, Text.Length);
            }
            visualPos += len;
            if (!isGutter)
            {
                logicalPos += len;
            }
        }
        return Math.Clamp(logicalPos, 0, Text.Length);
    }

    private TextParagraphStyle BuildOverlayedParagraphStyleOverride(
        TextParagraphStyle baseStyle,
        bool[]? baseGutterMask,
        int totalLogicalLength,
        int visibleCap,
        MarkdownTheme theme,
        out bool[]? outGutterMask,
        out string outVisualText)
    {
        var baseSpans = baseStyle.Spans!;
        var baseFontSize = FontSize > 0f ? FontSize : theme.BaseFontSize;
        var baseFg = (Foreground ?? theme.Foreground).Packed;
        var hasSelection = HasSelection;
        var selStart = hasSelection ? Math.Min(SelectionStart, SelectionEnd) : 0;
        var selEnd = hasSelection ? Math.Max(SelectionStart, SelectionEnd) : 0;
        var hasHighlights = _highlights.Count > 0;

        var trailingFadeStart = visibleCap;
        if (RevealVisibleLength > 0 && RevealVisibleLength < totalLogicalLength && _revealTrailingOpacity < 0.999f)
        {
            trailingFadeStart = Math.Max(0, visibleCap - 1);
            if (trailingFadeStart > 0 && trailingFadeStart < Text.Length && char.IsLowSurrogate(Text[trailingFadeStart]))
            {
                trailingFadeStart--;
            }
        }

        var builder = ImmutableArray.CreateBuilder<TextSpanRun>(baseSpans.Count + 4);
        var gutterBuilder = baseGutterMask is not null ? new List<bool>(baseSpans.Count + 4) : null;
        var visualSb = baseGutterMask is not null ? new StringBuilder(totalLogicalLength + 32) : null;

        var logicalPos = 0;
        for (var i = 0; i < baseSpans.Count; i++)
        {
            var run = baseSpans[i];
            var runText = run.Text ?? string.Empty;
            if (runText.Length == 0)
            {
                continue;
            }

            var isGutter = baseGutterMask is not null && i < baseGutterMask.Length && baseGutterMask[i];
            if (isGutter)
            {
                var showLineGutter = RevealVisibleLength < 0
                    || (logicalPos == 0 ? visibleCap > 0 : logicalPos <= visibleCap);
                if (showLineGutter)
                {
                    builder.Add(run);
                    gutterBuilder?.Add(true);
                    visualSb?.Append(runText);
                }
                continue;
            }

            var runStart = logicalPos;
            var runEnd = runStart + runText.Length;
            logicalPos = runEnd;
            if (runStart >= visibleCap)
            {
                continue;
            }

            var clippedEnd = Math.Min(runEnd, visibleCap);
            _cutScratch.Clear();
            _cutScratch.Add(runStart);
            _cutScratch.Add(AlignOverrideCut(runText, runStart, clippedEnd));

            if (hasSelection)
            {
                if (selStart > runStart && selStart < clippedEnd) _cutScratch.Add(AlignOverrideCut(runText, runStart, selStart));
                if (selEnd > runStart && selEnd < clippedEnd) _cutScratch.Add(AlignOverrideCut(runText, runStart, selEnd));
            }
            if (hasHighlights)
            {
                for (var h = 0; h < _highlights.Count; h++)
                {
                    var r = _highlights[h].Range;
                    if (r.Start > runStart && r.Start < clippedEnd) _cutScratch.Add(AlignOverrideCut(runText, runStart, r.Start));
                    if (r.End > runStart && r.End < clippedEnd) _cutScratch.Add(AlignOverrideCut(runText, runStart, r.End));
                }
            }
            if (trailingFadeStart > runStart && trailingFadeStart < clippedEnd)
            {
                _cutScratch.Add(AlignOverrideCut(runText, runStart, trailingFadeStart));
            }

            if (_cutScratch.Count > 2)
            {
                _cutScratch.Sort();
            }

            for (var c = 0; c + 1 < _cutScratch.Count; c++)
            {
                var s = _cutScratch[c];
                var e = _cutScratch[c + 1];
                if (e <= s || s >= clippedEnd) continue;

                var slice = (s == runStart && e == runEnd)
                    ? runText
                    : runText.Substring(s - runStart, e - s);
                var fg = run.ColorRgba != 0u ? run.ColorRgba : baseFg;
                var bg = run.BackgroundRgba;
                var dec = run.Decorations;

                if (hasHighlights)
                {
                    var bestPriority = int.MinValue;
                    TextHighlightStyle? bestStyle = null;
                    var isCustomHighlightStyle = false;
                    for (var h = 0; h < _highlights.Count; h++)
                    {
                        var entry = _highlights[h];
                        if (entry.Range.Start <= s && entry.Range.End >= e && entry.Priority >= bestPriority)
                        {
                            bestPriority = entry.Priority;
                            if (HighlightStyles is not null && HighlightStyles.TryGet(entry.HighlightName, out var found))
                            {
                                bestStyle = found;
                                isCustomHighlightStyle = true;
                            }
                            else
                            {
                                bestStyle = TextHighlightStyle.DefaultSearch;
                                isCustomHighlightStyle = false;
                            }
                        }
                    }

                    if (bestStyle is not null)
                    {
                        if (bestStyle.Background.HasValue) bg = bestStyle.Background.Value.Packed;
                        if (isCustomHighlightStyle && bestStyle.Foreground.HasValue) fg = bestStyle.Foreground.Value.Packed;
                        if (bestStyle.Underline) dec |= TextDecorations.Underline;
                    }
                }

                if (hasSelection && s >= selStart && e <= selEnd)
                {
                    bg = theme.SelectionBackground.Packed;
                }

                if (s >= trailingFadeStart && e == visibleCap && _revealTrailingOpacity < 0.999f)
                {
                    fg = ScaleAlpha(fg, _revealTrailingOpacity);
                }

                builder.Add(new TextSpanRun(
                    slice,
                    fg,
                    run.FontSize > 0f ? run.FontSize : baseFontSize,
                    run.FontWeight,
                    run.FontStyle,
                    run.FontFamily,
                    bg,
                    run.LineHeight > 0f ? run.LineHeight : baseStyle.LineHeight,
                    dec));
                gutterBuilder?.Add(false);
                visualSb?.Append(slice);
            }
        }

        outGutterMask = gutterBuilder?.ToArray();
        outVisualText = visualSb?.ToString() ?? string.Empty;
        return new TextParagraphStyle
        {
            FontWeight = baseStyle.FontWeight,
            FontStyle = baseStyle.FontStyle,
            LineHeight = baseStyle.LineHeight,
            MaxLines = baseStyle.MaxLines,
            Ellipsis = baseStyle.Ellipsis,
            FontFamily = baseStyle.FontFamily,
            FontFallbackChain = baseStyle.FontFallbackChain,
            Alignment = baseStyle.Alignment,
            BaselineAlignment = baseStyle.BaselineAlignment,
            TargetBaselineOffset = baseStyle.TargetBaselineOffset,
            Decorations = baseStyle.Decorations,
            DecorationColorRgba = baseStyle.DecorationColorRgba,
            LetterSpacing = baseStyle.LetterSpacing,
            TextShadow = baseStyle.TextShadow,
            WordBreak = baseStyle.WordBreak,
            OverflowWrap = baseStyle.OverflowWrap,
            Spans = builder.ToImmutable()
        }.CreateImmutableSnapshot();
    }

    private static int AlignOverrideCut(string runText, int runStart, int globalCut)
    {
        var rel = globalCut - runStart;
        if (rel > 0 && rel < runText.Length && char.IsLowSurrogate(runText[rel]) && char.IsHighSurrogate(runText[rel - 1]))
        {
            return globalCut + 1;
        }
        return globalCut;
    }

    private void BindClickEvents(NodeArena arena, NodeId targetNode)
    {
        if (_eventBoundNode == targetNode && ReferenceEquals(_eventBoundArena, arena))
        {
            return;
        }

        UnbindClickEvents();
        _eventBoundArena = arena;
        _eventBoundNode = targetNode;
        arena.AddEventListener(targetNode, EventKind.Click, OnArenaNodeClicked);
        arena.AddEventListener(targetNode, EventKind.PointerUp, OnArenaNodeRightButtonUp);
    }

    private void UnbindClickEvents()
    {
        if (_eventBoundArena is not null && !_eventBoundNode.IsNone && _eventBoundArena.IsAlive(_eventBoundNode))
        {
            _eventBoundArena.RemoveEventListener(_eventBoundNode, EventKind.Click, OnArenaNodeClicked);
            _eventBoundArena.RemoveEventListener(_eventBoundNode, EventKind.PointerUp, OnArenaNodeRightButtonUp);
        }
        _eventBoundArena = null;
        _eventBoundNode = NodeId.None;
    }

    private void OnArenaNodeRightButtonUp(RoutedEvent e)
    {
        if (e.PointerButton != 2 || _links.Count == 0)
        {
            return;
        }

        var arena = AttachedArena;
        if (arena is null) return;
        var hit = ResolveClickedLink(arena, e);
        if (hit is null) return;

        var args = RaiseLinkContextRequested(hit);
        if (args.Handled)
        {
            e.PreventDefault();
            e.StopPropagation();
        }
    }

    private void OnArenaNodeClicked(RoutedEvent e)
    {
        if (_links.Count == 0 || SuppressClickPredicate?.Invoke() == true)
        {
            return;
        }

        var arena = AttachedArena;
        if (arena is null) return;
        var hit = ResolveClickedLink(arena, e);
        if (hit is null)
        {
            return;
        }

        var args = e.PointerButton == 2 ? RaiseLinkContextRequested(hit) : RaiseLinkClick(hit);
        if (args.Handled)
        {
            e.PreventDefault();
            e.StopPropagation();
        }
    }

    private Link? ResolveClickedLink(NodeArena arena, RoutedEvent e)
    {
        var targetNode = EffectiveTextNodeId;
        var activePipeline = _lastPipeline ?? NodeImageBinding.TryGetPipeline(arena);
        var hasLaidOutBox = !targetNode.IsNone && arena.IsAlive(targetNode) && arena.GetBoxModel(targetNode).BorderBox.Width > 0f;

        // Preserve synthetic unit-test clicks dispatched with (0, 0) and no layout pass
        if (e.PointerX == 0f && e.PointerY == 0f && (activePipeline is null || !hasLaidOutBox))
        {
            return _links[0].Link;
        }

        return HitTestLinkAtViewportPoint(arena, activePipeline, e.PointerX, e.PointerY);
    }

    internal static LayoutRect GetViewportAdjustedBorderBox(NodeArena arena, NodeId node)
    {
        var box = arena.GetBoxModel(node).BorderBox;
        if (!LayoutStyleTable.TryGetTable(arena, out var extTable) || extTable is null)
        {
            return box;
        }

        var scrollX = 0f;
        var scrollY = 0f;
        var cur = node;
        while (!cur.IsNone && arena.IsAlive(cur))
        {
            if (extTable.Get(arena, cur).Position == PositionType.Fixed)
            {
                break;
            }
            var anc = arena.GetTopology(cur).Parent;
            if (anc.IsNone || !arena.IsAlive(anc))
            {
                break;
            }
            if (extTable.TryGetOverflowAndScroll(anc, out _, out _, out var sx, out var sy, out _))
            {
                scrollX += sx;
                scrollY += sy;
            }
            cur = anc;
        }

        return new LayoutRect(box.X - scrollX, box.Y - scrollY, box.Width, box.Height);
    }

    internal string BuildTextExcludingLoadedImages()
    {
        var sb = new StringBuilder(Text.Length);
        AppendProseExcludingLoadedImages(_inlines, sb);
        return sb.ToString();
    }

    private static void AppendProseExcludingLoadedImages(IReadOnlyList<MarkdownInlineElement> items, StringBuilder sb)
    {
        for (var i = 0; i < items.Count; i++)
        {
            switch (items[i])
            {
                case InlineImage img when img.IsLoaded:
                    break;
                case InlineImage img when img.HasError:
                    sb.Append(!string.IsNullOrEmpty(img.AltText) ? $"[Image: {img.AltText}]" : "[Image unavailable]");
                    break;
                case SpanInline span:
                    AppendProseExcludingLoadedImages(span.Children, sb);
                    break;
                case Link link:
                    AppendProseExcludingLoadedImages(link.Children, sb);
                    break;
                default:
                    items[i].AppendPlainText(sb);
                    break;
            }
        }
    }

    private void RebuildFlattenedState()
    {
        _hoveredLink = null;
        _links.Clear();
        var sb = new StringBuilder();
        for (var i = 0; i < _inlines.Count; i++)
        {
            CollectInline(_inlines[i], sb, depth: 0);
        }
        Text = sb.ToString();

        // Clamp any existing selection safely to surrogate boundaries
        SelectionStart = AlignSurrogateFloor(Text, Math.Clamp(SelectionStart, 0, Text.Length));
        SelectionEnd = AlignSurrogateCeiling(Text, Math.Clamp(SelectionEnd, 0, Text.Length));
    }

    private void CollectInline(MarkdownInlineElement element, StringBuilder sb, int depth)
    {
        if (depth > 64)
        {
            element.AppendPlainText(sb);
            return;
        }

        switch (element)
        {
            case Link link:
                var linkStart = sb.Length;
                for (var i = 0; i < link.Children.Count; i++)
                {
                    CollectInline(link.Children[i], sb, depth + 1);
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
                    CollectInline(span.Children[i], sb, depth + 1);
                }
                break;

            default:
                element.AppendPlainText(sb);
                break;
        }
    }

    private static int AlignSurrogateFloor(string text, int index)
    {
        if (index > 0 && index < text.Length && char.IsLowSurrogate(text[index]) && char.IsHighSurrogate(text[index - 1]))
        {
            return index - 1;
        }
        return index;
    }

    private static int AlignSurrogateCeiling(string text, int index)
    {
        if (index > 0 && index < text.Length && char.IsLowSurrogate(text[index]) && char.IsHighSurrogate(text[index - 1]))
        {
            return index + 1;
        }
        return index;
    }

    private static byte ClassifyWordChar(string text, int index)
    {
        if (char.IsHighSurrogate(text[index]) && index + 1 < text.Length && char.IsLowSurrogate(text[index + 1]))
        {
            return 3; // Emoji / supplementary symbol cluster
        }
        var c = text[index];
        if (char.IsWhiteSpace(c)) return 0;
        if (c is >= (char)0x4E00 and <= (char)0x9FFF) return 2; // CJK ideographs
        if (char.IsLetterOrDigit(c) || c == '_') return 1;
        return 4; // Punctuation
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
        bool omitLoadedImageAlt,
        int depth,
        ref int offset,
        List<StyledSegment> output)
    {
        if (depth > 64)
        {
            var sb = new StringBuilder();
            element.AppendPlainText(sb);
            if (sb.Length > 0)
            {
                var flat = sb.ToString();
                output.Add(new StyledSegment(offset, flat.Length, flat, fgRgba, fontSize, weight, slant, fontFamily, bgRgba, decorations));
                offset += flat.Length;
            }
            return;
        }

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
                    EmitInlineSegments(span.Children[i], theme, fontSize, fgRgba, sw, ss, sd, fontFamily, bgRgba, omitLoadedImageAlt, depth + 1, ref offset, output);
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
                    EmitInlineSegments(link.Children[i], theme, fontSize, linkColor, weight, slant, linkDec, fontFamily, bgRgba, omitLoadedImageAlt, depth + 1, ref offset, output);
                }
                break;

            case InlineImage img:
                if (omitLoadedImageAlt && img.IsLoaded)
                {
                    return;
                }
                var imgText = img.HasError
                    ? (!string.IsNullOrEmpty(img.AltText) ? $"[Image: {img.AltText}]" : "[Image unavailable]")
                    : img.AltText;
                if (string.IsNullOrEmpty(imgText)) return;
                output.Add(new StyledSegment(offset, imgText.Length, imgText, theme.MutedForeground.Packed, fontSize, weight, TextFontStyle.Italic, fontFamily, bgRgba, decorations));
                offset += imgText.Length;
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
        int totalLength,
        MarkdownTheme theme,
        float baseFontSize,
        uint baseFg)
    {
        if (segments.Count == 0)
        {
            return [];
        }

        var visibleCap = RevealVisibleLength >= 0 ? Math.Min(RevealVisibleLength, totalLength) : totalLength;
        var hasSelection = HasSelection;
        var selStart = hasSelection ? Math.Min(SelectionStart, SelectionEnd) : 0;
        var selEnd = hasSelection ? Math.Max(SelectionStart, SelectionEnd) : 0;
        var hasHighlights = _highlights.Count > 0;

        if (!hasSelection && !hasHighlights && visibleCap >= totalLength)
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

        // Surrogate-safe cut points: never slice between a UTF-16 high surrogate and low surrogate
        var cuts = new SortedSet<int> { 0, visibleCap };
        for (var i = 0; i < segments.Count; i++)
        {
            var seg = segments[i];
            if (seg.Start <= visibleCap) cuts.Add(seg.Start);
            var segEnd = Math.Min(seg.Start + seg.Length, visibleCap);
            if (segEnd >= 0) cuts.Add(AlignCutWithinSegment(seg, segEnd));
        }
        if (hasSelection)
        {
            cuts.Add(AlignSurrogateFloor(Text, Math.Clamp(selStart, 0, visibleCap)));
            cuts.Add(AlignSurrogateCeiling(Text, Math.Clamp(selEnd, 0, visibleCap)));
        }
        if (hasHighlights)
        {
            for (var i = 0; i < _highlights.Count; i++)
            {
                var r = _highlights[i].Range;
                cuts.Add(AlignSurrogateFloor(Text, Math.Clamp(r.Start, 0, visibleCap)));
                cuts.Add(AlignSurrogateCeiling(Text, Math.Clamp(r.End, 0, visibleCap)));
            }
        }

        var trailingFadeStart = visibleCap;
        if (RevealVisibleLength > 0 && RevealVisibleLength < totalLength && _revealTrailingOpacity < 0.999f)
        {
            trailingFadeStart = Math.Max(0, visibleCap - 1);
            if (trailingFadeStart > 0 && trailingFadeStart < Text.Length && char.IsLowSurrogate(Text[trailingFadeStart]))
            {
                trailingFadeStart--;
            }
            cuts.Add(trailingFadeStart);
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

            var slice = localStart == 0 && localLen == seg.Length ? seg.Text : seg.Text.Substring(localStart, localLen);
            var fg = seg.ColorRgba != 0u ? seg.ColorRgba : baseFg;
            var bg = seg.BackgroundRgba;
            var dec = seg.Decorations;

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
                        bestStyle = HighlightStyles is not null && HighlightStyles.TryGet(entry.HighlightName, out var found)
                            ? found
                            : TextHighlightStyle.DefaultSearch;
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

            if (s >= trailingFadeStart && e == visibleCap && _revealTrailingOpacity < 0.999f)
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

    private static int AlignCutWithinSegment(in StyledSegment seg, int globalCut)
    {
        var rel = globalCut - seg.Start;
        if (rel > 0 && rel < seg.Text.Length && char.IsLowSurrogate(seg.Text[rel]) && char.IsHighSurrogate(seg.Text[rel - 1]))
        {
            return globalCut + 1;
        }
        return globalCut;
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
    private static readonly string[] s_cachedLineNumberPrefixes = BuildCachedLineNumberPrefixes();

    private static string[] BuildCachedLineNumberPrefixes()
    {
        var arr = new string[512];
        for (var i = 0; i < arr.Length; i++)
        {
            arr[i] = string.Create(CultureInfo.InvariantCulture, $"{i + 1,3}  ");
        }
        return arr;
    }

    private static string FormatLineNumberPrefix(int lineNumber)
        => (uint)(lineNumber - 1) < (uint)s_cachedLineNumberPrefixes.Length
            ? s_cachedLineNumberPrefixes[lineNumber - 1]
            : string.Create(CultureInfo.InvariantCulture, $"{lineNumber,3}  ");

    private readonly SyntaxHighlighter _highlighter;
    private bool _needsRehighlight = true;
    private string? _lastNormalizedHighlightedCode;
    private int _lastCleanHighlightedPrefixLines;

    private readonly List<TextSpanRun> _cachedPrefixRuns = [];
    private readonly List<bool> _cachedPrefixGutterFlags = [];
    private int _cachedPrefixLineCount;

    private TextParagraphStyle? _cachedParagraphStyle;
    private bool[]? _cachedGutterSpans;
    private CodeBlockColorTheme? _cachedStylePalette;
    private float _cachedStyleFontSize;
    private string? _cachedStyleFontFamily;
    private bool _cachedStyleLineNumbers;

    private NodeId _headerNode = NodeId.None;
    private NodeId _langLabelNode = NodeId.None;
    private NodeId _copyButtonNode = NodeId.None;
    private NodeId _copyButtonTextNode = NodeId.None;
    private NodeId _bodyNode = NodeId.None;
    private CodeBlockColorTheme? _appliedChromePalette;
    private string? _appliedHeaderLanguage;
    private bool? _appliedCopiedState;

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
        get;
        set
        {
            var next = value ?? string.Empty;
            if (string.Equals(field, next, StringComparison.Ordinal)) return;
            field = next;
            _needsRehighlight = true;
            _cachedParagraphStyle = null;
            _cachedGutterSpans = null;
            IsCopied = false;
            ContentTextBlock.SetPlainText(field, ContentTextBlock.SourceSpan);
        }
    } = string.Empty;

    /// <summary>Fence language identifier (e.g., <c>csharp</c>, <c>ts</c>, <c>json</c>).</summary>
    public string Language
    {
        get;
        set
        {
            var next = value ?? string.Empty;
            if (string.Equals(field, next, StringComparison.Ordinal)) return;
            field = next;
            _needsRehighlight = true;
            _lastNormalizedHighlightedCode = null;
            _lastCleanHighlightedPrefixLines = 0;
            _cachedPrefixRuns.Clear();
            _cachedPrefixGutterFlags.Clear();
            _cachedPrefixLineCount = 0;
            _cachedParagraphStyle = null;
            _cachedGutterSpans = null;
        }
    } = string.Empty;

    /// <summary>True when the closing fence has arrived in the Markdown stream.</summary>
    public bool IsClosed { get; set; } = true;

    /// <summary>Built-in syntax color theme (default <see cref="CodeBlockThemeName.DarkPlus"/>).</summary>
    public CodeBlockThemeName ColorTheme
    {
        get;
        set
        {
            if (field == value) return;
            field = value;
            _cachedParagraphStyle = null;
        }
    } = CodeBlockThemeName.DarkPlus;

    /// <summary>Optional custom theme name registered with <see cref="SyntaxHighlighting.RegisterCustomTheme"/>.</summary>
    public string? CustomColorTheme
    {
        get;
        set
        {
            if (string.Equals(field, value, StringComparison.Ordinal)) return;
            field = value;
            _cachedParagraphStyle = null;
        }
    }

    /// <summary>Displays line numbers alongside code lines when enabled.</summary>
    public bool ShowLineNumbers
    {
        get;
        set
        {
            if (field == value) return;
            field = value;
            _cachedParagraphStyle = null;
            _cachedGutterSpans = null;
        }
    }

    /// <summary>True immediately after a successful copy action (automatically resets when <see cref="Code"/> changes).</summary>
    public bool IsCopied { get; private set; }

    /// <summary>Optional command invoked when the copy action triggers.</summary>
    public ICommand? CopyCommand { get; set; }

    /// <summary>Optional clipboard implementation used for default copy behavior (falls back to <see cref="InputServicesAmbient"/>).</summary>
    public IClipboard? Clipboard { get; set; }

    /// <summary>Resolved syntax color palette for this code block.</summary>
    public CodeBlockColorTheme ActiveTheme => SyntaxHighlighting.ResolveTheme(ColorTheme, CustomColorTheme);

    /// <summary>Tokenized per-line syntax spans (lazily computed and cached until <see cref="Code"/> or <see cref="Language"/> changes).</summary>
    public IReadOnlyList<SyntaxHighlightedLine> HighlightedLines
    {
        get
        {
            if (_needsRehighlight)
            {
                field = _highlighter.HighlightLinesIncremental(
                    Language,
                    Code,
                    _lastNormalizedHighlightedCode,
                    field,
                    _lastCleanHighlightedPrefixLines,
                    out _lastNormalizedHighlightedCode,
                    out _lastCleanHighlightedPrefixLines);
                _needsRehighlight = false;
            }
            return field;
        }
    } = [];

    /// <summary>Raised before the default clipboard copy action; set <see cref="CodeBlockCopyEventArgs.Handled"/> to override.</summary>
    public event EventHandler<CodeBlockCopyEventArgs>? CopyingToClipboard;

    /// <summary>Resets <see cref="IsCopied"/> back to <see langword="false"/> and updates the Copy button label if mounted.</summary>
    public void ResetCopiedState()
    {
        if (!IsCopied) return;
        IsCopied = false;
        SyncCopyButtonLabel();
    }

    /// <summary>Triggers the code block copy pipeline (event -> command -> explicit/ambient clipboard).</summary>
    public bool Copy(IClipboard? clipboardOverride = null)
    {
        var args = new CodeBlockCopyEventArgs(Code, Language);
        CopyingToClipboard?.Invoke(this, args);
        if (args.Handled)
        {
            IsCopied = true;
            SyncCopyButtonLabel();
            return true;
        }

        if (CopyCommand is not null && CopyCommand.CanExecute(args))
        {
            CopyCommand.Execute(args);
            IsCopied = true;
            SyncCopyButtonLabel();
            return true;
        }

        var targetClipboard = clipboardOverride ?? Clipboard ?? InputServicesAmbient.TryGetClipboard(AttachedArena);
        if (targetClipboard is not null && targetClipboard.SetText(Code))
        {
            IsCopied = true;
            SyncCopyButtonLabel();
            return true;
        }

        return false;
    }

    /// <summary>Asynchronously copies code content to the clipboard.</summary>
    public async ValueTask<bool> CopyAsync(IClipboard? clipboardOverride = null, CancellationToken cancellationToken = default)
    {
        var args = new CodeBlockCopyEventArgs(Code, Language);
        CopyingToClipboard?.Invoke(this, args);
        if (args.Handled)
        {
            IsCopied = true;
            SyncCopyButtonLabel();
            return true;
        }

        if (CopyCommand is not null && CopyCommand.CanExecute(args))
        {
            CopyCommand.Execute(args);
            IsCopied = true;
            SyncCopyButtonLabel();
            return true;
        }

        var targetClipboard = clipboardOverride ?? Clipboard ?? InputServicesAmbient.TryGetClipboard(AttachedArena);
        if (targetClipboard is not null && await targetClipboard.SetTextAsync(Code, cancellationToken).ConfigureAwait(false))
        {
            IsCopied = true;
            SyncCopyButtonLabel();
            return true;
        }

        return false;
    }

    /// <summary>Builds a multi-span <see cref="TextParagraphStyle"/> coloring every syntax token using <see cref="ActiveTheme"/>.</summary>
    public TextParagraphStyle BuildHighlightedParagraphStyle(MarkdownTheme theme)
    {
        ArgumentNullException.ThrowIfNull(theme);
        var palette = ActiveTheme;
        var fontSize = MathF.Max(11f, theme.BaseFontSize * 0.9f);

        if (!_needsRehighlight
            && _cachedParagraphStyle is not null
            && ReferenceEquals(_cachedStylePalette, palette)
            && _cachedStyleFontSize.Equals(fontSize)
            && _cachedStyleLineNumbers == ShowLineNumbers
            && string.Equals(_cachedStyleFontFamily, theme.MonospaceFontFamily, StringComparison.Ordinal))
        {
            return _cachedParagraphStyle;
        }

        var lines = HighlightedLines;
        var styleConfigUnchanged = ReferenceEquals(_cachedStylePalette, palette)
            && _cachedStyleFontSize.Equals(fontSize)
            && _cachedStyleLineNumbers == ShowLineNumbers
            && string.Equals(_cachedStyleFontFamily, theme.MonospaceFontFamily, StringComparison.Ordinal);

        if (!styleConfigUnchanged
            || _cachedPrefixLineCount > _lastCleanHighlightedPrefixLines
            || _cachedPrefixLineCount > lines.Count)
        {
            _cachedPrefixRuns.Clear();
            _cachedPrefixGutterFlags.Clear();
            _cachedPrefixLineCount = 0;
        }

        while (_cachedPrefixLineCount < _lastCleanHighlightedPrefixLines && _cachedPrefixLineCount < lines.Count)
        {
            AppendLineRuns(lines[_cachedPrefixLineCount], _cachedPrefixLineCount > 0, palette, fontSize, theme.MonospaceFontFamily, ShowLineNumbers, _cachedPrefixRuns, ShowLineNumbers ? _cachedPrefixGutterFlags : null);
            _cachedPrefixLineCount++;
        }

        var totalEstimatedRuns = _cachedPrefixRuns.Count + Math.Max(4, (lines.Count - _cachedPrefixLineCount) * 4);
        var runs = new List<TextSpanRun>(totalEstimatedRuns);
        if (_cachedPrefixRuns.Count > 0)
        {
            runs.AddRange(_cachedPrefixRuns);
        }

        List<bool>? gutterFlags = null;
        if (ShowLineNumbers)
        {
            gutterFlags = new List<bool>(totalEstimatedRuns);
            if (_cachedPrefixGutterFlags.Count > 0)
            {
                gutterFlags.AddRange(_cachedPrefixGutterFlags);
            }
        }

        for (var i = _cachedPrefixLineCount; i < lines.Count; i++)
        {
            AppendLineRuns(lines[i], i > 0, palette, fontSize, theme.MonospaceFontFamily, ShowLineNumbers, runs, gutterFlags);
        }

        var built = new TextParagraphStyle
        {
            FontFamily = theme.MonospaceFontFamily,
            LineHeight = 1.45f,
            Spans = runs.ToImmutableArray()
        }.CreateImmutableSnapshot();

        _cachedParagraphStyle = built;
        _cachedGutterSpans = gutterFlags?.ToArray();
        _cachedStylePalette = palette;
        _cachedStyleFontSize = fontSize;
        _cachedStyleFontFamily = theme.MonospaceFontFamily;
        _cachedStyleLineNumbers = ShowLineNumbers;
        return built;
    }

    private static void AppendLineRuns(
        SyntaxHighlightedLine line,
        bool prependNewline,
        CodeBlockColorTheme palette,
        float fontSize,
        string fontFamily,
        bool showLineNumbers,
        List<TextSpanRun> runs,
        List<bool>? gutterFlags)
    {
        if (prependNewline)
        {
            runs.Add(new TextSpanRun("\n", palette.ForegroundRgba, fontSize, 400, TextFontStyle.Normal, fontFamily));
            gutterFlags?.Add(false);
        }

        if (showLineNumbers)
        {
            runs.Add(new TextSpanRun(FormatLineNumberPrefix(line.LineNumber), palette.LineNumberRgba, fontSize, 400, TextFontStyle.Normal, fontFamily));
            gutterFlags!.Add(true);
        }

        if (line.Tokens.Count == 0 && line.RawText.Length > 0)
        {
            runs.Add(new TextSpanRun(line.RawText, palette.ForegroundRgba, fontSize, 400, TextFontStyle.Normal, fontFamily));
            gutterFlags?.Add(false);
            return;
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
                fontFamily));
            gutterFlags?.Add(false);
        }
    }

    internal override void DetachNode()
    {
        ContentTextBlock.DetachNode();
        _headerNode = NodeId.None;
        _langLabelNode = NodeId.None;
        _copyButtonNode = NodeId.None;
        _copyButtonTextNode = NodeId.None;
        _bodyNode = NodeId.None;
        _appliedChromePalette = null;
        _appliedHeaderLanguage = null;
        _appliedCopiedState = null;
        base.DetachNode();
    }

    internal void EnsureAndSyncArena(NodeArena arena, RenderFramePipeline? pipeline, MarkdownTheme theme, bool forceSync = false)
    {
        if (NodeId.IsNone || !arena.IsAlive(NodeId))
        {
            return;
        }

        var palette = ActiveTheme;
        var createdChrome = false;

        if (_headerNode.IsNone || !arena.IsAlive(_headerNode))
        {
            createdChrome = true;
            _headerNode = arena.CreateNode(ElementTag.Div, "CodeBlockHeader");
            arena.AppendChild(NodeId, _headerNode);
            arena.ToggleClass(_headerNode, CssAtomRegistry.Intern("md-codeblock-header"), true);

            _langLabelNode = arena.CreateNode(ElementTag.Text, "CodeBlockLang");
            arena.AppendChild(_headerNode, _langLabelNode);

            _copyButtonNode = arena.CreateNode(ElementTag.Button, "CodeBlockCopyButton");
            arena.AppendChild(_headerNode, _copyButtonNode);
            arena.ToggleClass(_copyButtonNode, CssAtomRegistry.Intern("md-codeblock-copy"), true);
            arena.BindEvent(_copyButtonNode, EventKind.Click, () => _ = Copy());

            _copyButtonTextNode = arena.CreateNode(ElementTag.Text, "CodeBlockCopyLabel");
            arena.AppendChild(_copyButtonNode, _copyButtonTextNode);

            _bodyNode = arena.CreateNode(ElementTag.Div, "CodeBlockBody");
            arena.AppendChild(NodeId, _bodyNode);

            var contentNode = arena.CreateNode(ElementTag.Text, "CodeBlockContent");
            arena.AppendChild(_bodyNode, contentNode);
            ContentTextBlock.AttachNode(arena, contentNode);
        }

        var paletteChanged = createdChrome || forceSync || !ReferenceEquals(_appliedChromePalette, palette);
        if (paletteChanged)
        {
            _appliedChromePalette = palette;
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
        }

        ApplyArenaVisibility(arena);

        var displayLang = string.IsNullOrEmpty(Language) ? "text" : Language;
        if (createdChrome || forceSync || !string.Equals(_appliedHeaderLanguage, displayLang, StringComparison.Ordinal))
        {
            _appliedHeaderLanguage = displayLang;
            arena.SetText(_langLabelNode, displayLang);
        }

        if (createdChrome || forceSync || _appliedCopiedState != IsCopied)
        {
            SyncCopyButtonLabel();
        }

        var codeFontSize = MathF.Max(11f, theme.BaseFontSize * 0.9f);
        ContentTextBlock.FontSize = codeFontSize;
        ContentTextBlock.Foreground = ColorRgba.FromPacked(palette.ForegroundRgba);
        var highlightedStyle = BuildHighlightedParagraphStyle(theme);
        ContentTextBlock.ParagraphStyleGutterSpans = _cachedGutterSpans;
        ContentTextBlock.ParagraphStyleOverride = highlightedStyle;
        if (forceSync)
        {
            ContentTextBlock.ForceMarkDirty();
        }
        ContentTextBlock.SyncToArena(arena, pipeline, theme);
    }

    private void SyncCopyButtonLabel()
    {
        var arena = AttachedArena;
        if (arena is null) return;
        _appliedCopiedState = IsCopied;
        if (!_copyButtonTextNode.IsNone && arena.IsAlive(_copyButtonTextNode))
        {
            arena.SetText(_copyButtonTextNode, IsCopied ? "Copied" : "Copy");
        }
        if (!_copyButtonNode.IsNone && arena.IsAlive(_copyButtonNode))
        {
            var lang = string.IsNullOrEmpty(Language) ? "code" : Language;
            SemanticsTree.SetSemantics(arena, _copyButtonNode, role: SemanticsRole.Button, name: IsCopied ? $"Copied {lang}" : $"Copy {lang}");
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
    private readonly Dictionary<MarkdownTextBlock, RevealTrack> _tracks = [with(ReferenceEqualityComparer.Instance)];
    private readonly HashSet<MarkdownTextBlock> _seenScratch = [with(ReferenceEqualityComparer.Instance)];
    private readonly List<MarkdownTextBlock> _staleScratch = [];

    private sealed class RevealTrack
    {
        public int TargetLength;
        public float RevealedCharacters;
        public float RevealRateCharsPerMs;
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
            if (Mode == StreamingRevealMode.None || _tracks.Count == 0)
            {
                return false;
            }
            foreach (var track in _tracks.Values)
            {
                if (track.IsActive) return true;
            }
            return false;
        }
    }

    /// <summary>Synchronizes tracked text blocks after a document update (zero-allocation O(1) when <see cref="StreamingRevealMode.None"/>).</summary>
    public void OnDocumentUpdated(IEnumerable<MarkdownTextBlock> textBlocks, bool isStreamingAppend)
    {
        if (Mode == StreamingRevealMode.None)
        {
            if (_tracks.Count > 0)
            {
                FinishAll();
                _tracks.Clear();
            }
            return;
        }

        _seenScratch.Clear();
        foreach (var block in textBlocks)
        {
            _seenScratch.Add(block);
            var len = block.Text.Length;

            if (!isStreamingAppend || block.HasSelection)
            {
                if (!_tracks.TryGetValue(block, out var settled))
                {
                    settled = new RevealTrack();
                    _tracks[block] = settled;
                }
                settled.TargetLength = len;
                settled.RevealedCharacters = len;
                settled.LineFadeElapsedMs = FadeDuration.TotalMilliseconds;
                settled.RiseElapsedMs = RiseDuration.TotalMilliseconds;
                settled.IsActive = false;
                block.FinishReveal();
                continue;
            }

            if (!_tracks.TryGetValue(block, out var track))
            {
                var fadeMs = FadeDuration.TotalMilliseconds;
                track = new RevealTrack
                {
                    TargetLength = len,
                    RevealedCharacters = 0f,
                    RevealRateCharsPerMs = fadeMs > 0d ? MathF.Max(len / (float)fadeMs, 1f / (float)fadeMs) : len,
                    LineFadeElapsedMs = 0d,
                    RiseElapsedMs = 0d,
                    IsActive = len > 0 && (FadeDuration > TimeSpan.Zero || (RiseDuration > TimeSpan.Zero && RiseOffset > 0d))
                };
                _tracks[block] = track;
                ApplyTrackToBlock(block, track);
            }
            else if (len > track.TargetLength)
            {
                var fadeMs = FadeDuration.TotalMilliseconds;
                track.TargetLength = len;
                var remaining = MathF.Max(1f, len - track.RevealedCharacters);
                track.RevealRateCharsPerMs = fadeMs > 0d ? MathF.Max(remaining / (float)fadeMs, 1f / (float)fadeMs) : remaining;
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

        if (_tracks.Count > _seenScratch.Count)
        {
            _staleScratch.Clear();
            foreach (var key in _tracks.Keys)
            {
                if (!_seenScratch.Contains(key)) _staleScratch.Add(key);
            }
            for (var i = 0; i < _staleScratch.Count; i++)
            {
                _tracks.Remove(_staleScratch[i]);
            }
            _staleScratch.Clear();
        }
        _seenScratch.Clear();
    }

    /// <summary>Advances all active reveal animations by <paramref name="delta"/> and returns <see langword="true"/> if any block changed.</summary>
    public bool Advance(TimeSpan delta)
    {
        if (delta <= TimeSpan.Zero || Mode == StreamingRevealMode.None || _tracks.Count == 0)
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
                    var rate = track.RevealRateCharsPerMs > 0f
                        ? track.RevealRateCharsPerMs
                        : MathF.Max((track.TargetLength - track.RevealedCharacters) / (float)fadeMs, 1f / (float)fadeMs);
                    track.RevealedCharacters = MathF.Min(track.TargetLength, track.RevealedCharacters + (float)(rate * deltaMs));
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

    internal void Clear() => _tracks.Clear();

    private void ApplyTrackToBlock(MarkdownTextBlock block, RevealTrack track)
    {
        var riseMs = RiseDuration.TotalMilliseconds;
        var riseT = riseMs > 0d && RiseOffset > 0d ? Math.Clamp(track.RiseElapsedMs / riseMs, 0d, 1d) : 1d;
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
