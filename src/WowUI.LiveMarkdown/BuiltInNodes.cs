using System.Collections.Immutable;
using System.Globalization;
using WowUI.Core;
using WowUI.Layout;
using WowUI.Rendering.Abstractions;
using WowUI.Style;

namespace WowUI.LiveMarkdown;

/// <summary>Helper managing a synchronized sequence of child <see cref="InlineNode"/> instances inside block nodes.</summary>
internal sealed class InlineNodeCollectionHost
{
    private readonly List<InlineNode> _nodes = new();

    public IReadOnlyList<InlineNode> Nodes => _nodes;

    public bool Update(
        IReadOnlyList<MarkdownInline> syntaxes,
        MarkdownNodeUpdateContext context,
        List<MarkdownInlineElement> output)
    {
        output.Clear();
        var anyChanged = false;
        var nodeSlot = 0;

        for (var i = 0; i < syntaxes.Count; i++)
        {
            var syntax = syntaxes[i];
            if (!MarkdownNode.IsRegisteredFor(syntax.GetType()))
            {
                // Fallback when a built-in inline node was explicitly unregistered: preserve readable plain text
                if (syntax is MarkdownText fallbackText)
                {
                    output.Add(new RunInline(fallbackText.Value) { SourceSpan = fallbackText.Span });
                }
                else if (syntax is MarkdownMathInline rawMath)
                {
                    output.Add(new RunInline("$" + rawMath.Latex + "$") { SourceSpan = rawMath.Span });
                }
                anyChanged = true;
                continue;
            }

            InlineNode node;
            if (nodeSlot < _nodes.Count && MarkdownNode.MatchesRegisteredType(_nodes[nodeSlot], syntax))
            {
                node = _nodes[nodeSlot];
            }
            else
            {
                if (MarkdownNode.CreateForSyntax(syntax) is not InlineNode created)
                {
                    continue;
                }

                if (nodeSlot < _nodes.Count)
                {
                    _nodes[nodeSlot].Cleanup(context.Renderer);
                    _nodes[nodeSlot] = created;
                }
                else
                {
                    _nodes.Add(created);
                }
                node = created;
                anyChanged = true;
            }

            var res = node.Update(syntax, context);
            if (res != NodeUpdateResult.Unchanged)
            {
                anyChanged = true;
            }

            for (var k = 0; k < node.Inlines.Count; k++)
            {
                output.Add(node.Inlines[k]);
            }

            nodeSlot++;
        }

        while (_nodes.Count > nodeSlot)
        {
            var last = _nodes.Count - 1;
            var obsolete = _nodes[last];
            _nodes.RemoveAt(last);
            obsolete.Cleanup(context.Renderer);
            anyChanged = true;
        }

        return anyChanged;
    }

    public void Cleanup(MarkdownRenderer? renderer)
    {
        for (var i = _nodes.Count - 1; i >= 0; i--)
        {
            _nodes[i].Cleanup(renderer);
        }
        _nodes.Clear();
    }
}

/// <summary>Root container node owning all top-level Markdown blocks inside a <see cref="MarkdownRenderer"/>.</summary>
public sealed class DocumentNode : ContainerBlockNode<MarkdownDocument>
{
    /// <summary>Creates a new root <see cref="DocumentNode"/>.</summary>
    public DocumentNode()
        : base(new MarkdownVisualControl(ElementTag.Div, "MarkdownDocument"))
    {
        Control.Classes.Add("md-document");
    }

    /// <inheritdoc />
    protected override NodeUpdateResult UpdateCore(MarkdownDocument syntax, MarkdownNodeUpdateContext context)
    {
        var result = UpdateChildren(syntax.Blocks, context);
        if (context.Arena is not null)
        {
            SyncArena(context);
        }
        return result;
    }

    /// <inheritdoc />
    protected override void SyncArenaCore(MarkdownNodeUpdateContext context)
    {
        var arena = context.Arena;
        if (arena is null || Control.NodeId.IsNone || !arena.IsAlive(Control.NodeId))
        {
            return;
        }

        StyleResolver.SetInlineStyle(arena, Control.NodeId, new StyleDeclaration
        {
            IsFlexRow = false,
            Gap = 10f,
            WidthLength = CssLength.Percent(100f),
            FontSize = context.Theme.BaseFontSize,
            Color = context.Theme.Foreground
        });
        SyncChildrenToArena(context);
    }
}

/// <summary>Block node rendering a <see cref="MarkdownParagraph"/> into a <see cref="MarkdownTextBlock"/> (plus async inline images).</summary>
public sealed class ParagraphBlockNode : BlockNode<MarkdownParagraph>
{
    private readonly InlineNodeCollectionHost _inlineHost = new();
    private readonly List<MarkdownInlineElement> _inlineBuffer = new();
    private readonly MarkdownTextBlock _textBlock;
    private MarkdownParagraph? _lastSyntax;

    /// <summary>Creates a new <see cref="ParagraphBlockNode"/>.</summary>
    public ParagraphBlockNode()
        : base(new MarkdownTextBlock("Paragraph"))
    {
        _textBlock = (MarkdownTextBlock)base.Control;
        _textBlock.Classes.Add("md-paragraph");
    }

    /// <summary>Underlying <see cref="MarkdownTextBlock"/> control.</summary>
    public new MarkdownTextBlock Control => _textBlock;

    /// <inheritdoc />
    protected override NodeUpdateResult UpdateCore(MarkdownParagraph syntax, MarkdownNodeUpdateContext context)
    {
        if (ReferenceEquals(_lastSyntax, syntax) && !context.ForceVisualSync)
        {
            return NodeUpdateResult.Unchanged;
        }

        var changed = _inlineHost.Update(syntax.Inlines, context, _inlineBuffer);
        if (!changed && _lastSyntax is not null && !context.ForceVisualSync)
        {
            _lastSyntax = syntax;
            return NodeUpdateResult.Unchanged;
        }

        _lastSyntax = syntax;
        _textBlock.HighlightStyles = context.HighlightStyles;
        _textBlock.SetInlines(_inlineBuffer, syntax.Span);
        SyncArena(context);
        return NodeUpdateResult.Applied;
    }

    private readonly List<NodeId> _imageChildNodes = new();

    /// <inheritdoc />
    protected override void SyncArenaCore(MarkdownNodeUpdateContext context)
    {
        var arena = context.Arena;
        if (arena is null) return;
        _textBlock.SyncToArena(arena, context.Pipeline, context.Theme);
        SyncLoadedImages(arena, context.Pipeline);
    }

    internal void SyncLoadedImages(NodeArena arena, RenderFramePipeline? pipeline)
    {
        if (_textBlock.NodeId.IsNone || !arena.IsAlive(_textBlock.NodeId))
        {
            return;
        }

        // Remove stale image nodes before syncing current loaded inline images
        for (var i = _imageChildNodes.Count - 1; i >= 0; i--)
        {
            var id = _imageChildNodes[i];
            if (arena.IsAlive(id))
            {
                arena.DestroySubtree(id);
            }
        }
        _imageChildNodes.Clear();

        for (var i = 0; i < _textBlock.Inlines.Count; i++)
        {
            if (_textBlock.Inlines[i] is not InlineImage img || img.ImageData is not { } data)
            {
                continue;
            }

            if (data.IsSvg && data.VectorSpec is not null)
            {
                var pathNode = arena.CreateNode(ElementTag.Path, "MarkdownSvgImage");
                arena.AppendChild(_textBlock.NodeId, pathNode);
                ref var layout = ref arena.GetLayoutSpec(pathNode);
                layout.HasExplicitWidth = true;
                layout.HasExplicitHeight = true;
                layout.Width = MathF.Max(16f, data.IntrinsicWidth);
                layout.Height = MathF.Max(16f, data.IntrinsicHeight);
                VectorPathTable.For(arena).Set(arena, pathNode, data.VectorSpec);
                _imageChildNodes.Add(pathNode);
            }
            else if (data.Bitmap is not null)
            {
                var imgNode = arena.CreateNode(ElementTag.Image, "MarkdownImage");
                arena.AppendChild(_textBlock.NodeId, imgNode);
                ref var layout = ref arena.GetLayoutSpec(imgNode);
                layout.HasExplicitWidth = true;
                layout.HasExplicitHeight = true;
                layout.Width = data.IntrinsicWidth;
                layout.Height = data.IntrinsicHeight;
                pipeline?.SetNodeImage(imgNode, data.Key, data.Bitmap, ImageFit.Contain);
                _imageChildNodes.Add(imgNode);
            }
        }
    }

    /// <inheritdoc />
    protected override void CleanupCore(MarkdownRenderer? renderer)
    {
        _inlineHost.Cleanup(renderer);
        base.CleanupCore(renderer);
    }
}

/// <summary>Block node rendering ATX and Setext headings (H1–H6) with semantic scale and level classes.</summary>
public sealed class HeadingBlockNode : BlockNode<MarkdownHeading>
{
    private readonly InlineNodeCollectionHost _inlineHost = new();
    private readonly List<MarkdownInlineElement> _inlineBuffer = new();
    private readonly MarkdownTextBlock _textBlock;
    private MarkdownHeading? _lastSyntax;
    private int _lastLevel;

    /// <summary>Creates a new <see cref="HeadingBlockNode"/>.</summary>
    public HeadingBlockNode()
        : base(new MarkdownTextBlock("Heading"))
    {
        _textBlock = (MarkdownTextBlock)base.Control;
        _textBlock.Classes.Add("md-heading");
        _textBlock.FontWeight = 700;
    }

    /// <summary>Underlying heading <see cref="MarkdownTextBlock"/>.</summary>
    public new MarkdownTextBlock Control => _textBlock;

    /// <summary>Heading level (<c>1..6</c>).</summary>
    public int Level => _lastLevel;

    /// <inheritdoc />
    protected override NodeUpdateResult UpdateCore(MarkdownHeading syntax, MarkdownNodeUpdateContext context)
    {
        if (ReferenceEquals(_lastSyntax, syntax) && !context.ForceVisualSync)
        {
            return NodeUpdateResult.Unchanged;
        }

        var changed = _inlineHost.Update(syntax.Inlines, context, _inlineBuffer) || _lastLevel != syntax.Level;
        if (!changed && _lastSyntax is not null && !context.ForceVisualSync)
        {
            _lastSyntax = syntax;
            return NodeUpdateResult.Unchanged;
        }

        if (_lastLevel > 0 && _lastLevel != syntax.Level)
        {
            _textBlock.Classes.Remove(string.Create(CultureInfo.InvariantCulture, $"md-h{_lastLevel}"));
        }

        _lastLevel = Math.Clamp(syntax.Level, 1, 6);
        _lastSyntax = syntax;
        _textBlock.Classes.Add(string.Create(CultureInfo.InvariantCulture, $"md-h{_lastLevel}"));
        _textBlock.FontSize = GetHeadingFontSize(_lastLevel, context.Theme.BaseFontSize);
        _textBlock.FontWeight = _lastLevel <= 2 ? 700 : 600;
        _textBlock.HighlightStyles = context.HighlightStyles;
        _textBlock.SetInlines(_inlineBuffer, syntax.Span);
        SyncArena(context);
        return NodeUpdateResult.Applied;
    }

    /// <inheritdoc />
    protected override void SyncArenaCore(MarkdownNodeUpdateContext context)
    {
        if (context.Arena is null) return;
        _textBlock.SyncToArena(context.Arena, context.Pipeline, context.Theme);
    }

    /// <inheritdoc />
    protected override void CleanupCore(MarkdownRenderer? renderer)
    {
        _inlineHost.Cleanup(renderer);
        base.CleanupCore(renderer);
    }

    private static float GetHeadingFontSize(int level, float baseSize) => level switch
    {
        1 => baseSize * 1.85f,
        2 => baseSize * 1.50f,
        3 => baseSize * 1.25f,
        4 => baseSize * 1.10f,
        5 => baseSize * 1.00f,
        _ => baseSize * 0.92f
    };
}

/// <summary>Block node rendering fenced and indented code blocks via <see cref="CodeBlock"/>.</summary>
public sealed class CodeBlockNode : BlockNode<MarkdownCodeBlock>
{
    private readonly CodeBlock _codeBlock;
    private MarkdownCodeBlock? _lastSyntax;

    /// <summary>Creates a new <see cref="CodeBlockNode"/>.</summary>
    public CodeBlockNode()
        : base(new CodeBlock())
    {
        _codeBlock = (CodeBlock)base.Control;
    }

    /// <summary>Typed <see cref="CodeBlock"/> control (aligned with <c>context.Node.Control</c> in <c>LiveMarkdown.Avalonia</c>).</summary>
    public new CodeBlock Control => _codeBlock;

    /// <inheritdoc />
    public override IEnumerable<MarkdownTextBlock> EnumerateTextBlocks()
    {
        if (!_codeBlock.IsVisible) yield break;
        yield return _codeBlock.ContentTextBlock;
    }

    /// <inheritdoc />
    protected override NodeUpdateResult UpdateCore(MarkdownCodeBlock syntax, MarkdownNodeUpdateContext context)
    {
        var themeChanged = _codeBlock.ColorTheme != context.CodeBlockColorTheme
            || !string.Equals(_codeBlock.CustomColorTheme, context.CodeBlockCustomColorTheme, StringComparison.Ordinal)
            || _codeBlock.ShowLineNumbers != context.ShowCodeBlockLineNumbers;

        if (ReferenceEquals(_lastSyntax, syntax) && !themeChanged && !context.ForceVisualSync)
        {
            return NodeUpdateResult.Unchanged;
        }

        _lastSyntax = syntax;
        _codeBlock.ColorTheme = context.CodeBlockColorTheme;
        _codeBlock.CustomColorTheme = context.CodeBlockCustomColorTheme;
        _codeBlock.ShowLineNumbers = context.ShowCodeBlockLineNumbers;
        _codeBlock.IsClosed = syntax.IsClosed;
        _codeBlock.Clipboard = context.Renderer.Clipboard;
        _codeBlock.CopyCommand = context.Renderer.CodeBlockCopyCommand;
        _codeBlock.ContentTextBlock.SourceSpan = syntax.Span;
        _codeBlock.ContentTextBlock.HighlightStyles = context.HighlightStyles;
        _codeBlock.Language = syntax.Language;
        _codeBlock.Code = syntax.Code;

        context.Renderer.WireCodeBlockEvents(_codeBlock);
        SyncArena(context);
        return NodeUpdateResult.Applied;
    }

    /// <inheritdoc />
    protected override void SyncArenaCore(MarkdownNodeUpdateContext context)
    {
        if (context.Arena is null) return;
        _codeBlock.EnsureAndSyncArena(context.Arena, context.Pipeline, context.Theme);
    }
}

/// <summary>Block node rendering a <see cref="MarkdownBlockQuote"/> with an accent bar and nested blocks.</summary>
public sealed class QuoteBlockNode : ContainerBlockNode<MarkdownBlockQuote>
{
    private NodeId _barNode = NodeId.None;
    private NodeId _contentNode = NodeId.None;

    /// <summary>Creates a new <see cref="QuoteBlockNode"/>.</summary>
    public QuoteBlockNode()
        : base(new MarkdownVisualControl(ElementTag.Div, "BlockQuote"))
    {
        Control.Classes.Add("md-blockquote");
    }

    /// <inheritdoc />
    protected override NodeUpdateResult UpdateCore(MarkdownBlockQuote syntax, MarkdownNodeUpdateContext context)
    {
        EnsureStructure(context);
        var res = UpdateChildren(syntax.Blocks, context, _contentNode.IsNone ? null : _contentNode);
        SyncArena(context);
        return res;
    }

    /// <inheritdoc />
    protected override void SyncArenaCore(MarkdownNodeUpdateContext context)
    {
        EnsureStructure(context);
        var arena = context.Arena;
        if (arena is null || Control.NodeId.IsNone || !arena.IsAlive(Control.NodeId)) return;

        StyleResolver.SetInlineStyle(arena, Control.NodeId, new StyleDeclaration
        {
            IsFlexRow = true,
            AlignItems = (byte)AlignItems.Stretch,
            Gap = 12f,
            WidthLength = CssLength.Percent(100f),
            Padding = EdgeInsets.Symmetric(8f, 12f),
            Background = context.Theme.QuoteBackground,
            BorderRadius = 4f
        });

        if (!_barNode.IsNone && arena.IsAlive(_barNode))
        {
            StyleResolver.SetInlineStyle(arena, _barNode, new StyleDeclaration
            {
                Width = 4f,
                Background = context.Theme.QuoteBarColor,
                BorderRadius = 2f
            });
            ref var barExt = ref LayoutStyleTable.Edit(arena, _barNode);
            barExt.HasFlexShrink = true;
            barExt.FlexShrink = 0f;
        }

        if (!_contentNode.IsNone && arena.IsAlive(_contentNode))
        {
            StyleResolver.SetInlineStyle(arena, _contentNode, new StyleDeclaration
            {
                IsFlexRow = false,
                FlexGrow = 1f,
                Gap = 6f
            });
            ref var contentExt = ref LayoutStyleTable.Edit(arena, _contentNode);
            contentExt.MinWidth = LayoutLength.Px(0f);
            contentExt.FlexBasis = LayoutLength.Px(0f);
            SyncChildrenToArena(context, _contentNode);
        }
    }

    private void EnsureStructure(MarkdownNodeUpdateContext context)
    {
        var arena = context.Arena;
        if (arena is null || Control.NodeId.IsNone || !arena.IsAlive(Control.NodeId)) return;
        if (_barNode.IsNone || !arena.IsAlive(_barNode))
        {
            _barNode = arena.CreateNode(ElementTag.Span, "QuoteBar");
            arena.AppendChild(Control.NodeId, _barNode);
            _contentNode = arena.CreateNode(ElementTag.Div, "QuoteContent");
            arena.AppendChild(Control.NodeId, _contentNode);
        }
    }
}

/// <summary>Block node rendering a GitHub-style alert/callout (<c>&gt; [!NOTE]</c>, <c>[!WARNING]</c>, etc.).</summary>
public sealed class AlertBlockNode : ContainerBlockNode<MarkdownAlertBlock>
{
    private readonly MarkdownTextBlock _titleBlock;
    private MarkdownAlertKind _kind;
    private NodeId _barNode = NodeId.None;
    private NodeId _bodyNode = NodeId.None;

    /// <summary>Creates a new <see cref="AlertBlockNode"/>.</summary>
    public AlertBlockNode()
        : base(new MarkdownVisualControl(ElementTag.Div, "AlertBlock"))
    {
        Control.Classes.Add("md-alert");
        _titleBlock = new MarkdownTextBlock("AlertTitle") { FontWeight = 700 };
        _titleBlock.Classes.Add("md-alert-title");
    }

    /// <summary>Alert severity kind.</summary>
    public MarkdownAlertKind Kind => _kind;

    /// <summary>Title text block rendered at the top of the alert.</summary>
    public MarkdownTextBlock TitleBlock => _titleBlock;

    /// <inheritdoc />
    public override IEnumerable<MarkdownTextBlock> EnumerateTextBlocks()
    {
        if (!Control.IsVisible) yield break;
        yield return _titleBlock;
        foreach (var tb in base.EnumerateTextBlocks())
        {
            yield return tb;
        }
    }

    /// <inheritdoc />
    protected override NodeUpdateResult UpdateCore(MarkdownAlertBlock syntax, MarkdownNodeUpdateContext context)
    {
        var oldClass = $"md-alert-{_kind.ToString().ToLowerInvariant()}";
        Control.Classes.Remove(oldClass);
        _kind = syntax.Kind;
        Control.Classes.Add($"md-alert-{_kind.ToString().ToLowerInvariant()}");

        _titleBlock.HighlightStyles = context.HighlightStyles;
        _titleBlock.Foreground = context.Theme.GetAlertAccent(_kind);
        _titleBlock.SetPlainText(syntax.Title, syntax.Span);

        EnsureStructure(context);
        _ = UpdateChildren(syntax.Blocks, context, _bodyNode.IsNone ? null : _bodyNode);
        SyncArena(context);
        return NodeUpdateResult.Applied;
    }

    /// <inheritdoc />
    protected override void SyncArenaCore(MarkdownNodeUpdateContext context)
    {
        EnsureStructure(context);
        var arena = context.Arena;
        if (arena is null || Control.NodeId.IsNone || !arena.IsAlive(Control.NodeId)) return;

        var accent = context.Theme.GetAlertAccent(_kind);
        StyleResolver.SetInlineStyle(arena, Control.NodeId, new StyleDeclaration
        {
            IsFlexRow = true,
            AlignItems = (byte)AlignItems.Stretch,
            Gap = 12f,
            WidthLength = CssLength.Percent(100f),
            Padding = EdgeInsets.Symmetric(10f, 14f),
            Background = context.Theme.QuoteBackground,
            BorderRadius = 6f
        });

        if (!_barNode.IsNone && arena.IsAlive(_barNode))
        {
            StyleResolver.SetInlineStyle(arena, _barNode, new StyleDeclaration
            {
                Width = 4f,
                Background = accent,
                BorderRadius = 2f
            });
            ref var barExt = ref LayoutStyleTable.Edit(arena, _barNode);
            barExt.HasFlexShrink = true;
            barExt.FlexShrink = 0f;
        }

        if (!_bodyNode.IsNone && arena.IsAlive(_bodyNode))
        {
            StyleResolver.SetInlineStyle(arena, _bodyNode, new StyleDeclaration
            {
                IsFlexRow = false,
                FlexGrow = 1f,
                Gap = 6f
            });
            ref var bodyExt = ref LayoutStyleTable.Edit(arena, _bodyNode);
            bodyExt.MinWidth = LayoutLength.Px(0f);
            bodyExt.FlexBasis = LayoutLength.Px(0f);
            _titleBlock.SyncToArena(arena, context.Pipeline, context.Theme);
            SyncChildrenToArena(context, _bodyNode);
        }
    }

    private void EnsureStructure(MarkdownNodeUpdateContext context)
    {
        var arena = context.Arena;
        if (arena is null || Control.NodeId.IsNone || !arena.IsAlive(Control.NodeId)) return;
        if (_barNode.IsNone || !arena.IsAlive(_barNode))
        {
            _barNode = arena.CreateNode(ElementTag.Span, "AlertBar");
            arena.AppendChild(Control.NodeId, _barNode);
            _bodyNode = arena.CreateNode(ElementTag.Div, "AlertBody");
            arena.AppendChild(Control.NodeId, _bodyNode);
            var titleNode = arena.CreateNode(ElementTag.Text, "AlertTitle");
            arena.AppendChild(_bodyNode, titleNode);
            _titleBlock.AttachNode(arena, titleNode);
        }
    }
}

/// <summary>Block node rendering ordered and unordered lists with marker alignment and task list support.</summary>
public sealed class ListBlockNode : ContainerBlockNode<MarkdownList>
{
    private bool _ordered;
    private int _startIndex = 1;

    /// <summary>Creates a new <see cref="ListBlockNode"/>.</summary>
    public ListBlockNode()
        : base(new MarkdownVisualControl(ElementTag.Div, "ListBlock"))
    {
        Control.Classes.Add("md-list");
    }

    /// <summary>True when ordered (<c>1. 2. 3.</c>); false for bulleted lists.</summary>
    public bool Ordered => _ordered;

    /// <summary>Starting sequence number for ordered lists.</summary>
    public int StartIndex => _startIndex;

    /// <inheritdoc />
    protected override NodeUpdateResult UpdateCore(MarkdownList syntax, MarkdownNodeUpdateContext context)
    {
        _ordered = syntax.Ordered;
        _startIndex = syntax.StartIndex;
        Control.Classes.Set("md-list-ordered", _ordered);
        Control.Classes.Set("md-list-unordered", !_ordered);

        var result = UpdateChildren(syntax.Items, context);
        for (var i = 0; i < Children.Count; i++)
        {
            if (Children[i] is ListItemBlockNode itemNode)
            {
                var marker = _ordered
                    ? string.Create(CultureInfo.InvariantCulture, $"{_startIndex + i}.")
                    : "•";
                itemNode.SetMarker(marker, _ordered, context);
            }
        }

        SyncArena(context);
        return result;
    }

    /// <inheritdoc />
    protected override void SyncArenaCore(MarkdownNodeUpdateContext context)
    {
        var arena = context.Arena;
        if (arena is null || Control.NodeId.IsNone || !arena.IsAlive(Control.NodeId)) return;

        StyleResolver.SetInlineStyle(arena, Control.NodeId, new StyleDeclaration
        {
            IsFlexRow = false,
            Gap = 4f,
            WidthLength = CssLength.Percent(100f),
            Padding = new EdgeInsets(0f, 0f, 0f, 8f)
        });
        SyncChildrenToArena(context);
    }
}

/// <summary>Block node rendering a single <see cref="MarkdownListItem"/> including optional GFM task checkbox.</summary>
public sealed class ListItemBlockNode : ContainerBlockNode<MarkdownListItem>
{
    private string _marker = "•";
    private bool _isOrdered;
    private bool _isTask;
    private bool _isChecked;
    private NodeId _markerNode = NodeId.None;
    private NodeId _contentNode = NodeId.None;

    /// <summary>Creates a new <see cref="ListItemBlockNode"/>.</summary>
    public ListItemBlockNode()
        : base(new MarkdownVisualControl(ElementTag.Div, "ListItem"))
    {
        Control.Classes.Add("md-list-item");
    }

    /// <summary>Rendered marker text (bullet, ordinal number, or task indicator).</summary>
    public string Marker => _marker;

    /// <summary>True when this list item is a GFM task item.</summary>
    public bool IsTask => _isTask;

    /// <summary>True when this task item is checked.</summary>
    public bool IsChecked => _isChecked;

    internal void SetMarker(string marker, bool isOrdered, MarkdownNodeUpdateContext context)
    {
        _isOrdered = isOrdered;
        _marker = _isTask ? (_isChecked ? "☑" : "☐") : marker;
        if (context.Arena is not null && !_markerNode.IsNone && context.Arena.IsAlive(_markerNode))
        {
            SyncMarkerVisual(context.Arena, context);
        }
    }

    /// <inheritdoc />
    protected override NodeUpdateResult UpdateCore(MarkdownListItem syntax, MarkdownNodeUpdateContext context)
    {
        _isTask = syntax.IsTask;
        _isChecked = syntax.IsChecked;
        Control.Classes.Set("md-task-item", _isTask);
        Control.Classes.Set("md-task-checked", _isTask && _isChecked);
        if (_isTask)
        {
            _marker = _isChecked ? "☑" : "☐";
        }

        EnsureStructure(context);
        var res = UpdateChildren(syntax.Blocks, context, _contentNode.IsNone ? null : _contentNode);
        SyncArena(context);
        return res;
    }

    /// <inheritdoc />
    protected override void SyncArenaCore(MarkdownNodeUpdateContext context)
    {
        EnsureStructure(context);
        var arena = context.Arena;
        if (arena is null || Control.NodeId.IsNone || !arena.IsAlive(Control.NodeId)) return;

        StyleResolver.SetInlineStyle(arena, Control.NodeId, new StyleDeclaration
        {
            IsFlexRow = true,
            AlignItems = (byte)AlignItems.Start,
            Gap = 8f,
            WidthLength = CssLength.Percent(100f)
        });

        if (!_markerNode.IsNone && arena.IsAlive(_markerNode))
        {
            SyncMarkerVisual(arena, context);
        }

        if (!_contentNode.IsNone && arena.IsAlive(_contentNode))
        {
            StyleResolver.SetInlineStyle(arena, _contentNode, new StyleDeclaration
            {
                IsFlexRow = false,
                FlexGrow = 1f,
                Gap = 4f
            });
            ref var contentExt = ref LayoutStyleTable.Edit(arena, _contentNode);
            contentExt.MinWidth = LayoutLength.Px(0f);
            contentExt.FlexBasis = LayoutLength.Px(0f);
            SyncChildrenToArena(context, _contentNode);
        }
    }

    private void SyncMarkerVisual(NodeArena arena, MarkdownNodeUpdateContext context)
    {
        var baseSize = context.Theme.BaseFontSize > 0f ? context.Theme.BaseFontSize : 14f;
        var baseLineHeight = context.Theme.BaseLineHeight > 0f ? context.Theme.BaseLineHeight : 1.6f;
        var isGeometricBullet = !_isOrdered && !_isTask;

        if (isGeometricBullet)
        {
            // Render a crisp geometric circle centered vertically on line 1 instead of relying on
            // font-dependent U+2022 glyphs (which render tiny and off-center in CJK fonts).
            var lineHeightPx = baseSize * baseLineHeight;
            var dotSize = Math.Clamp(MathF.Round(baseSize * 0.40f), 5f, 7f);
            var topOffset = MathF.Max(0f, MathF.Round((lineHeightPx - dotSize) * 0.5f));
            arena.SetText(_markerNode, string.Empty);
            context.Pipeline?.SetNodeTextStyle(_markerNode, null);
            StyleResolver.SetInlineStyle(arena, _markerNode, new StyleDeclaration
            {
                Width = dotSize,
                Height = dotSize,
                BorderRadius = dotSize * 0.5f,
                Background = context.Theme.MutedForeground,
                Margin = new EdgeInsets(topOffset, 0f, 0f, 5f)
            });
            ref var dotExt = ref LayoutStyleTable.Edit(arena, _markerNode);
            dotExt.MinWidth = LayoutLength.Px(dotSize);
            dotExt.MaxWidth = LayoutLength.Px(dotSize);
            dotExt.MinHeight = LayoutLength.Px(dotSize);
            dotExt.MaxHeight = LayoutLength.Px(dotSize);
            dotExt.HasFlexShrink = true;
            dotExt.FlexShrink = 0f;
            return;
        }

        arena.SetText(_markerNode, _marker);
        StyleResolver.SetInlineStyle(arena, _markerNode, new StyleDeclaration
        {
            Width = _isOrdered ? 22f : 18f,
            FontSize = baseSize,
            LineHeight = baseLineHeight,
            Color = _isTask && _isChecked ? context.Theme.CheckboxCheckedBackground : context.Theme.MutedForeground,
            TextAlign = _isOrdered ? CssTextAlign.Right : CssTextAlign.Center
        });
        context.Pipeline?.SetNodeTextStyle(_markerNode, new TextParagraphStyle
        {
            LineHeight = baseLineHeight
        }.CreateImmutableSnapshot());
        ref var textExt = ref LayoutStyleTable.Edit(arena, _markerNode);
        textExt.MinWidth = LayoutLength.Auto;
        textExt.MaxWidth = LayoutLength.Auto;
        textExt.MinHeight = LayoutLength.Auto;
        textExt.MaxHeight = LayoutLength.Auto;
        textExt.HasFlexShrink = true;
        textExt.FlexShrink = 0f;
    }

    private void EnsureStructure(MarkdownNodeUpdateContext context)
    {
        var arena = context.Arena;
        if (arena is null || Control.NodeId.IsNone || !arena.IsAlive(Control.NodeId)) return;
        if (_markerNode.IsNone || !arena.IsAlive(_markerNode))
        {
            _markerNode = arena.CreateNode(ElementTag.Text, "ListMarker");
            arena.AppendChild(Control.NodeId, _markerNode);
            _contentNode = arena.CreateNode(ElementTag.Div, "ListItemContent");
            arena.AppendChild(Control.NodeId, _contentNode);
        }
    }
}

/// <summary>Block node rendering a horizontal thematic break (<c>---</c>).</summary>
public sealed class ThematicBreakBlockNode : BlockNode<MarkdownThematicBreak>
{
    private bool _initialized;

    /// <summary>Creates a new <see cref="ThematicBreakBlockNode"/>.</summary>
    public ThematicBreakBlockNode()
        : base(new MarkdownVisualControl(ElementTag.Div, "ThematicBreak"))
    {
        Control.Classes.Add("md-thematic-break");
    }

    /// <inheritdoc />
    protected override NodeUpdateResult UpdateCore(MarkdownThematicBreak syntax, MarkdownNodeUpdateContext context)
    {
        if (_initialized && !context.ForceVisualSync)
        {
            return NodeUpdateResult.Unchanged;
        }
        _initialized = true;
        SyncArena(context);
        return NodeUpdateResult.Applied;
    }

    /// <inheritdoc />
    protected override void SyncArenaCore(MarkdownNodeUpdateContext context)
    {
        var arena = context.Arena;
        if (arena is null || Control.NodeId.IsNone || !arena.IsAlive(Control.NodeId)) return;

        StyleResolver.SetInlineStyle(arena, Control.NodeId, new StyleDeclaration
        {
            WidthLength = CssLength.Percent(100f),
            Height = 1f,
            Margin = EdgeInsets.Symmetric(6f, 0f),
            Background = context.Theme.DividerColor
        });
    }
}

/// <summary>Block node rendering GFM pipe tables with column alignment, zebra rows, and searchable cell text blocks.</summary>
public sealed class TableNode : BlockNode<MarkdownTable>
{
    private readonly List<MarkdownTextBlock> _headerCells = new();
    private readonly List<List<MarkdownTextBlock>> _rowCells = new();
    private readonly List<InlineNodeCollectionHost> _inlineHosts = new();
    private readonly List<MarkdownInlineElement> _inlineScratch = new();
    private MarkdownTable? _lastSyntax;

    /// <summary>Creates a new <see cref="TableNode"/>.</summary>
    public TableNode()
        : base(new MarkdownVisualControl(ElementTag.Div, "Table"))
    {
        Control.Classes.Add("md-table");
    }

    /// <summary>Column alignments applied to table headers and rows.</summary>
    public IReadOnlyList<MarkdownTableAlignment> ColumnAlignments => _lastSyntax?.ColumnAlignments ?? ImmutableArray<MarkdownTableAlignment>.Empty;

    /// <summary>Header cell text blocks.</summary>
    public IReadOnlyList<MarkdownTextBlock> HeaderCells => _headerCells;

    /// <summary>Body rows of cell text blocks.</summary>
    public IReadOnlyList<IReadOnlyList<MarkdownTextBlock>> RowCells => _rowCells;

    /// <inheritdoc />
    public override IEnumerable<MarkdownTextBlock> EnumerateTextBlocks()
    {
        if (!Control.IsVisible) yield break;
        for (var i = 0; i < _headerCells.Count; i++) yield return _headerCells[i];
        for (var r = 0; r < _rowCells.Count; r++)
        {
            var row = _rowCells[r];
            for (var c = 0; c < row.Count; c++) yield return row[c];
        }
    }

    /// <inheritdoc />
    protected override NodeUpdateResult UpdateCore(MarkdownTable syntax, MarkdownNodeUpdateContext context)
    {
        if (ReferenceEquals(_lastSyntax, syntax) && !context.ForceVisualSync)
        {
            return NodeUpdateResult.Unchanged;
        }

        _lastSyntax = syntax;
        var hostCursor = 0;

        // Reconcile header cells
        ResizeTextBlockList(_headerCells, syntax.Headers.Count, "TableHeaderCell", isHeader: true);
        for (var c = 0; c < syntax.Headers.Count; c++)
        {
            var host = GetOrCreateHost(hostCursor++);
            host.Update(syntax.Headers[c], context, _inlineScratch);
            var cell = _headerCells[c];
            cell.FontWeight = 700;
            cell.TextAlignment = MapAlignment(c < syntax.ColumnAlignments.Count ? syntax.ColumnAlignments[c] : MarkdownTableAlignment.None);
            cell.HighlightStyles = context.HighlightStyles;
            cell.SetInlines(_inlineScratch, syntax.Span);
        }

        // Reconcile body rows
        while (_rowCells.Count > syntax.Rows.Count) _rowCells.RemoveAt(_rowCells.Count - 1);
        while (_rowCells.Count < syntax.Rows.Count) _rowCells.Add(new List<MarkdownTextBlock>(syntax.Headers.Count));

        for (var r = 0; r < syntax.Rows.Count; r++)
        {
            var srcRow = syntax.Rows[r];
            var dstRow = _rowCells[r];
            ResizeTextBlockList(dstRow, srcRow.Count, "TableCell", isHeader: false);
            for (var c = 0; c < srcRow.Count; c++)
            {
                var host = GetOrCreateHost(hostCursor++);
                host.Update(srcRow[c], context, _inlineScratch);
                var cell = dstRow[c];
                cell.TextAlignment = MapAlignment(c < syntax.ColumnAlignments.Count ? syntax.ColumnAlignments[c] : MarkdownTableAlignment.None);
                cell.HighlightStyles = context.HighlightStyles;
                cell.SetInlines(_inlineScratch, syntax.Span);
            }
        }

        // Cleanup excess inline hosts
        while (_inlineHosts.Count > hostCursor)
        {
            var last = _inlineHosts.Count - 1;
            _inlineHosts[last].Cleanup(context.Renderer);
            _inlineHosts.RemoveAt(last);
        }

        SyncArena(context);
        return NodeUpdateResult.Applied;
    }

    /// <inheritdoc />
    protected override void SyncArenaCore(MarkdownNodeUpdateContext context)
    {
        var arena = context.Arena;
        if (arena is null || Control.NodeId.IsNone || !arena.IsAlive(Control.NodeId)) return;

        // Rebuild table rows cleanly into Arena
        var existingChild = arena.GetTopology(Control.NodeId).FirstChild;
        while (!existingChild.IsNone)
        {
            var next = arena.GetTopology(existingChild).NextSibling;
            arena.DestroySubtree(existingChild);
            existingChild = next;
        }

        StyleResolver.SetInlineStyle(arena, Control.NodeId, new StyleDeclaration
        {
            IsFlexRow = false,
            WidthLength = CssLength.Percent(100f),
            Border = EdgeInsets.All(1f),
            BorderColor = context.Theme.TableBorderColor,
            BorderRadius = 6f
        });
        LayoutStyleTable.Edit(arena, Control.NodeId).SetOverflow(OverflowMode.Hidden);

        MountTableRow(arena, Control.NodeId, _headerCells, context.Theme.TableHeaderBackground.Packed, hasBottomBorder: _rowCells.Count > 0, context);
        for (var r = 0; r < _rowCells.Count; r++)
        {
            var bg = (r & 1) == 1 ? context.Theme.TableStripeBackground.Packed : 0u;
            MountTableRow(arena, Control.NodeId, _rowCells[r], bg, hasBottomBorder: r + 1 < _rowCells.Count, context);
        }
    }

    /// <inheritdoc />
    protected override void CleanupCore(MarkdownRenderer? renderer)
    {
        for (var i = 0; i < _inlineHosts.Count; i++) _inlineHosts[i].Cleanup(renderer);
        _inlineHosts.Clear();
        _headerCells.Clear();
        _rowCells.Clear();
        base.CleanupCore(renderer);
    }

    private InlineNodeCollectionHost GetOrCreateHost(int index)
    {
        while (_inlineHosts.Count <= index) _inlineHosts.Add(new InlineNodeCollectionHost());
        return _inlineHosts[index];
    }

    private static void ResizeTextBlockList(List<MarkdownTextBlock> list, int count, string debugName, bool isHeader)
    {
        while (list.Count > count) list.RemoveAt(list.Count - 1);
        while (list.Count < count)
        {
            var tb = new MarkdownTextBlock(debugName);
            tb.Classes.Add(isHeader ? "md-table-header-cell" : "md-table-cell");
            list.Add(tb);
        }
    }

    private static void MountTableRow(
        NodeArena arena,
        NodeId tableRoot,
        List<MarkdownTextBlock> cells,
        uint rowBgRgba,
        bool hasBottomBorder,
        MarkdownNodeUpdateContext context)
    {
        var rowNode = arena.CreateNode(ElementTag.Div, "TableRow");
        arena.AppendChild(tableRoot, rowNode);
        var rowDecl = new StyleDeclaration
        {
            IsFlexRow = true,
            WidthLength = CssLength.Percent(100f)
        };
        if (rowBgRgba != 0u)
        {
            rowDecl.Background = ColorRgba.FromPacked(rowBgRgba);
        }
        if (hasBottomBorder)
        {
            rowDecl.BorderBottom = 1f;
            rowDecl.BorderBottomColor = context.Theme.TableBorderColor;
        }
        StyleResolver.SetInlineStyle(arena, rowNode, rowDecl);

        for (var i = 0; i < cells.Count; i++)
        {
            var cellWrap = arena.CreateNode(ElementTag.Div, "TableCellBox");
            arena.AppendChild(rowNode, cellWrap);
            StyleResolver.SetInlineStyle(arena, cellWrap, new StyleDeclaration
            {
                IsFlexRow = false,
                FlexGrow = 1f,
                Padding = EdgeInsets.Symmetric(6f, 10f)
            });
            ref var cellExt = ref LayoutStyleTable.Edit(arena, cellWrap);
            cellExt.MinWidth = LayoutLength.Px(0f);
            cellExt.FlexBasis = LayoutLength.Px(0f);

            var textNode = arena.CreateNode(ElementTag.Text, cells[i].DebugName);
            arena.AppendChild(cellWrap, textNode);
            cells[i].AttachNode(arena, textNode);
            cells[i].SyncToArena(arena, context.Pipeline, context.Theme);
        }
    }

    private static TextAlignment MapAlignment(MarkdownTableAlignment alignment) => alignment switch
    {
        MarkdownTableAlignment.Center => TextAlignment.Center,
        MarkdownTableAlignment.Right => TextAlignment.Right,
        _ => TextAlignment.Left
    };
}

/// <summary>Block node rendering raw HTML blocks safely as plain text.</summary>
public sealed class HtmlBlockNode : BlockNode<MarkdownHtmlBlock>
{
    private readonly MarkdownTextBlock _textBlock;
    private string? _lastHtml;

    /// <summary>Creates a new <see cref="HtmlBlockNode"/>.</summary>
    public HtmlBlockNode()
        : base(new MarkdownTextBlock("HtmlBlock"))
    {
        _textBlock = (MarkdownTextBlock)base.Control;
        _textBlock.Classes.Add("md-html-block");
    }

    /// <inheritdoc />
    protected override NodeUpdateResult UpdateCore(MarkdownHtmlBlock syntax, MarkdownNodeUpdateContext context)
    {
        if (string.Equals(_lastHtml, syntax.Html, StringComparison.Ordinal) && !context.ForceVisualSync)
        {
            return NodeUpdateResult.Unchanged;
        }
        _lastHtml = syntax.Html;
        _textBlock.HighlightStyles = context.HighlightStyles;
        _textBlock.Foreground = context.Theme.MutedForeground;
        _textBlock.SetPlainText(syntax.Html, syntax.Span);
        SyncArena(context);
        return NodeUpdateResult.Applied;
    }

    /// <inheritdoc />
    protected override void SyncArenaCore(MarkdownNodeUpdateContext context)
    {
        if (context.Arena is null) return;
        _textBlock.SyncToArena(context.Arena, context.Pipeline, context.Theme);
    }
}

/// <summary>Block node rendering a <see cref="MarkdownFootnoteDefinition"/>.</summary>
public sealed class FootnoteBlockNode : ContainerBlockNode<MarkdownFootnoteDefinition>
{
    private NodeId _badgeNode = NodeId.None;
    private NodeId _bodyNode = NodeId.None;
    private int _index;

    /// <summary>Creates a new <see cref="FootnoteBlockNode"/>.</summary>
    public FootnoteBlockNode()
        : base(new MarkdownVisualControl(ElementTag.Div, "FootnoteBlock"))
    {
        Control.Classes.Add("md-footnote");
    }

    /// <inheritdoc />
    protected override NodeUpdateResult UpdateCore(MarkdownFootnoteDefinition syntax, MarkdownNodeUpdateContext context)
    {
        _index = syntax.Index;
        EnsureStructure(context);
        var res = UpdateChildren(syntax.Blocks, context, _bodyNode.IsNone ? null : _bodyNode);
        SyncArena(context);
        return res;
    }

    /// <inheritdoc />
    protected override void SyncArenaCore(MarkdownNodeUpdateContext context)
    {
        EnsureStructure(context);
        var arena = context.Arena;
        if (arena is null || Control.NodeId.IsNone || !arena.IsAlive(Control.NodeId)) return;

        StyleResolver.SetInlineStyle(arena, Control.NodeId, new StyleDeclaration
        {
            IsFlexRow = true,
            Gap = 6f,
            WidthLength = CssLength.Percent(100f)
        });

        if (!_badgeNode.IsNone && arena.IsAlive(_badgeNode))
        {
            arena.SetText(_badgeNode, string.Create(CultureInfo.InvariantCulture, $"[{_index}]"));
            StyleResolver.SetInlineStyle(arena, _badgeNode, new StyleDeclaration
            {
                FontSize = context.Theme.BaseFontSize * 0.85f,
                Color = context.Theme.MutedForeground
            });
            ref var badgeExt = ref LayoutStyleTable.Edit(arena, _badgeNode);
            badgeExt.HasFlexShrink = true;
            badgeExt.FlexShrink = 0f;
        }
        if (!_bodyNode.IsNone && arena.IsAlive(_bodyNode))
        {
            StyleResolver.SetInlineStyle(arena, _bodyNode, new StyleDeclaration
            {
                IsFlexRow = false,
                FlexGrow = 1f
            });
            ref var bodyExt = ref LayoutStyleTable.Edit(arena, _bodyNode);
            bodyExt.MinWidth = LayoutLength.Px(0f);
            bodyExt.FlexBasis = LayoutLength.Px(0f);
            SyncChildrenToArena(context, _bodyNode);
        }
    }

    private void EnsureStructure(MarkdownNodeUpdateContext context)
    {
        var arena = context.Arena;
        if (arena is null || Control.NodeId.IsNone || !arena.IsAlive(Control.NodeId)) return;
        if (_badgeNode.IsNone || !arena.IsAlive(_badgeNode))
        {
            _badgeNode = arena.CreateNode(ElementTag.Text, "FootnoteIndex");
            arena.AppendChild(Control.NodeId, _badgeNode);
            _bodyNode = arena.CreateNode(ElementTag.Div, "FootnoteBody");
            arena.AppendChild(Control.NodeId, _bodyNode);
        }
    }
}

// ================================
// Built-in Inline Markdown Nodes
// ================================

/// <summary>Inline node rendering plain <see cref="MarkdownText"/>.</summary>
public sealed class LiteralInlineNode : InlineNode<MarkdownText>
{
    private RunInline? _run;
    private string? _lastValue;

    /// <inheritdoc />
    protected override NodeUpdateResult UpdateCore(MarkdownText syntax, MarkdownNodeUpdateContext context)
    {
        if (string.Equals(_lastValue, syntax.Value, StringComparison.Ordinal) && _run is not null)
        {
            return NodeUpdateResult.Unchanged;
        }
        _lastValue = syntax.Value;
        if (_run is null)
        {
            _run = new RunInline(syntax.Value) { SourceSpan = syntax.Span };
            SetInline(_run);
        }
        else
        {
            _run.Text = syntax.Value;
            _run.SourceSpan = syntax.Span;
        }
        return NodeUpdateResult.Applied;
    }
}

/// <summary>Inline node rendering italic <see cref="MarkdownEmphasis"/>.</summary>
public sealed class EmphasisInlineNode : InlineNode<MarkdownEmphasis>
{
    private readonly InlineNodeCollectionHost _childHost = new();
    private readonly List<MarkdownInlineElement> _buffer = new();
    private readonly SpanInline _span = new() { IsItalic = true };

    /// <summary>Creates a new <see cref="EmphasisInlineNode"/>.</summary>
    public EmphasisInlineNode() => SetInline(_span);

    /// <inheritdoc />
    protected override NodeUpdateResult UpdateCore(MarkdownEmphasis syntax, MarkdownNodeUpdateContext context)
    {
        var changed = _childHost.Update(syntax.Children, context, _buffer);
        _span.SourceSpan = syntax.Span;
        _span.SetChildren(_buffer);
        return changed ? NodeUpdateResult.Applied : NodeUpdateResult.Unchanged;
    }

    /// <inheritdoc />
    protected override void CleanupCore(MarkdownRenderer? renderer) => _childHost.Cleanup(renderer);
}

/// <summary>Inline node rendering bold <see cref="MarkdownStrong"/>.</summary>
public sealed class StrongInlineNode : InlineNode<MarkdownStrong>
{
    private readonly InlineNodeCollectionHost _childHost = new();
    private readonly List<MarkdownInlineElement> _buffer = new();
    private readonly SpanInline _span = new() { IsBold = true };

    /// <summary>Creates a new <see cref="StrongInlineNode"/>.</summary>
    public StrongInlineNode() => SetInline(_span);

    /// <inheritdoc />
    protected override NodeUpdateResult UpdateCore(MarkdownStrong syntax, MarkdownNodeUpdateContext context)
    {
        var changed = _childHost.Update(syntax.Children, context, _buffer);
        _span.SourceSpan = syntax.Span;
        _span.SetChildren(_buffer);
        return changed ? NodeUpdateResult.Applied : NodeUpdateResult.Unchanged;
    }

    /// <inheritdoc />
    protected override void CleanupCore(MarkdownRenderer? renderer) => _childHost.Cleanup(renderer);
}

/// <summary>Inline node rendering GFM <see cref="MarkdownStrikethrough"/>.</summary>
public sealed class StrikethroughInlineNode : InlineNode<MarkdownStrikethrough>
{
    private readonly InlineNodeCollectionHost _childHost = new();
    private readonly List<MarkdownInlineElement> _buffer = new();
    private readonly SpanInline _span = new() { IsStrikethrough = true };

    /// <summary>Creates a new <see cref="StrikethroughInlineNode"/>.</summary>
    public StrikethroughInlineNode() => SetInline(_span);

    /// <inheritdoc />
    protected override NodeUpdateResult UpdateCore(MarkdownStrikethrough syntax, MarkdownNodeUpdateContext context)
    {
        var changed = _childHost.Update(syntax.Children, context, _buffer);
        _span.SourceSpan = syntax.Span;
        _span.SetChildren(_buffer);
        return changed ? NodeUpdateResult.Applied : NodeUpdateResult.Unchanged;
    }

    /// <inheritdoc />
    protected override void CleanupCore(MarkdownRenderer? renderer) => _childHost.Cleanup(renderer);
}

/// <summary>Inline node rendering <see cref="MarkdownCodeSpan"/>.</summary>
public sealed class CodeInlineNode : InlineNode<MarkdownCodeSpan>
{
    private InlineCode? _code;
    private string? _lastCode;

    /// <inheritdoc />
    protected override NodeUpdateResult UpdateCore(MarkdownCodeSpan syntax, MarkdownNodeUpdateContext context)
    {
        if (string.Equals(_lastCode, syntax.Code, StringComparison.Ordinal) && _code is not null)
        {
            return NodeUpdateResult.Unchanged;
        }
        _lastCode = syntax.Code;
        if (_code is null)
        {
            _code = new InlineCode(syntax.Code) { SourceSpan = syntax.Span };
            SetInline(_code);
        }
        else
        {
            _code.Code = syntax.Code;
            _code.SourceSpan = syntax.Span;
        }
        return NodeUpdateResult.Applied;
    }
}

/// <summary>Inline node rendering hyperlinks (<see cref="MarkdownLink"/>) as interactive <see cref="Link"/> elements.</summary>
public sealed class LinkInlineNode : InlineNode<MarkdownLink>
{
    private readonly InlineNodeCollectionHost _childHost = new();
    private readonly List<MarkdownInlineElement> _buffer = new();
    private Link? _link;
    private string? _lastDestination;
    private string? _lastTitle;

    /// <inheritdoc />
    protected override NodeUpdateResult UpdateCore(MarkdownLink syntax, MarkdownNodeUpdateContext context)
    {
        var childrenChanged = _childHost.Update(syntax.Children, context, _buffer);
        var metaChanged = !string.Equals(_lastDestination, syntax.Destination, StringComparison.Ordinal)
            || !string.Equals(_lastTitle, syntax.Title, StringComparison.Ordinal);

        if (_link is not null && !childrenChanged && !metaChanged)
        {
            return NodeUpdateResult.Unchanged;
        }

        _lastDestination = syntax.Destination;
        _lastTitle = syntax.Title;
        var parsedUri = TryParseLinkUri(syntax.Destination);

        if (_link is null)
        {
            _link = new Link(syntax.Destination, parsedUri, syntax.Title) { SourceSpan = syntax.Span };
            SetInline(_link);
        }
        else
        {
            _link.RawHref = syntax.Destination;
            _link.HRef = parsedUri;
            _link.Title = syntax.Title;
            _link.SourceSpan = syntax.Span;
        }

        _link.SetChildren(_buffer);
        return NodeUpdateResult.Applied;
    }

    /// <inheritdoc />
    protected override void CleanupCore(MarkdownRenderer? renderer) => _childHost.Cleanup(renderer);

    internal static Uri? TryParseLinkUri(string destination)
    {
        if (string.IsNullOrWhiteSpace(destination)) return null;
        return Uri.TryCreate(destination.Trim(), UriKind.RelativeOrAbsolute, out var uri) ? uri : null;
    }
}

/// <summary>Inline node rendering automatic links (<see cref="MarkdownAutoLink"/>) as interactive <see cref="Link"/> elements.</summary>
public sealed class AutolinkInlineNode : InlineNode<MarkdownAutoLink>
{
    private Link? _link;
    private string? _lastDestination;

    /// <inheritdoc />
    protected override NodeUpdateResult UpdateCore(MarkdownAutoLink syntax, MarkdownNodeUpdateContext context)
    {
        if (string.Equals(_lastDestination, syntax.Destination, StringComparison.Ordinal) && _link is not null)
        {
            return NodeUpdateResult.Unchanged;
        }

        _lastDestination = syntax.Destination;
        var rawHref = syntax.IsEmail && !syntax.Destination.StartsWith("mailto:", StringComparison.OrdinalIgnoreCase)
            ? "mailto:" + syntax.Destination
            : syntax.Destination;
        var uri = LinkInlineNode.TryParseLinkUri(rawHref);

        if (_link is null)
        {
            _link = new Link(rawHref, uri) { SourceSpan = syntax.Span };
            SetInline(_link);
        }
        else
        {
            _link.RawHref = rawHref;
            _link.HRef = uri;
            _link.SourceSpan = syntax.Span;
        }

        _link.SetChildren([new RunInline(syntax.DisplayText) { SourceSpan = syntax.Span }]);
        return NodeUpdateResult.Applied;
    }
}

/// <summary>
/// Inline node rendering Markdown images (<see cref="MarkdownImage"/>) with asynchronous loading,
/// <see cref="MarkdownRenderer.ImageBasePath"/> resolution, and single-flight caching.
/// </summary>
public sealed class ImageInlineNode : InlineNode<MarkdownImage>, IDisposable
{
    private InlineImage? _image;
    private string? _lastDestination;
    private string? _lastAlt;
    private CancellationTokenSource? _loadCts;

    /// <summary>Active image loading task if an asynchronous fetch is in progress.</summary>
    public Task<MarkdownImageData?>? PendingLoadTask { get; private set; }

    /// <inheritdoc />
    protected override NodeUpdateResult UpdateCore(MarkdownImage syntax, MarkdownNodeUpdateContext context)
    {
        var destChanged = !string.Equals(_lastDestination, syntax.Destination, StringComparison.Ordinal);
        var altChanged = !string.Equals(_lastAlt, syntax.AltText, StringComparison.Ordinal);
        if (_image is not null && !destChanged && !altChanged)
        {
            return NodeUpdateResult.Unchanged;
        }

        _lastDestination = syntax.Destination;
        _lastAlt = syntax.AltText;

        if (_image is null)
        {
            _image = new InlineImage(syntax.AltText, syntax.Destination, syntax.Title) { SourceSpan = syntax.Span };
            SetInline(_image);
        }
        else
        {
            _image.AltText = syntax.AltText;
            _image.Source = syntax.Destination;
            _image.Title = syntax.Title;
            _image.SourceSpan = syntax.Span;
        }

        if (destChanged)
        {
            _image.ResolvedUri = MarkdownAsyncImageLoader.ResolveUri(syntax.Destination, context.ImageBasePath);
            StartAsyncLoad(syntax.Destination, context);
        }

        return NodeUpdateResult.Applied;
    }

    private void StartAsyncLoad(string destination, MarkdownNodeUpdateContext context)
    {
        _loadCts?.Cancel();
        _loadCts?.Dispose();
        _loadCts = new CancellationTokenSource();
        var token = _loadCts.Token;
        var loader = context.ImageLoader;
        var basePath = context.ImageBasePath;
        var renderer = context.Renderer;
        var targetImage = _image!;

        PendingLoadTask = FinishLoadAsync(loader, destination, basePath, targetImage, renderer, token);
    }

    private static async Task<MarkdownImageData?> FinishLoadAsync(
        IAsyncImageLoader loader,
        string destination,
        string? basePath,
        InlineImage target,
        MarkdownRenderer renderer,
        CancellationToken cancellationToken)
    {
        try
        {
            var data = await loader.LoadImageAsync(destination, basePath, cancellationToken).ConfigureAwait(false);
            if (!cancellationToken.IsCancellationRequested)
            {
                ApplyLoadedData(target, data, renderer);
            }
            return data;
        }
        catch (OperationCanceledException)
        {
            return null;
        }
        catch
        {
            if (!cancellationToken.IsCancellationRequested)
            {
                target.HasError = true;
            }
            return null;
        }
    }

    private static void ApplyLoadedData(InlineImage target, MarkdownImageData? data, MarkdownRenderer renderer)
    {
        target.ImageData = data;
        target.HasError = data is null;
        if (data?.Bitmap is not null && renderer.RenderPipeline is { } pipeline)
        {
            _ = pipeline.Images.Register(data.Key, data.Bitmap);
            pipeline.RequestFrame();
        }
        renderer.NotifyImageLoaded(target, data);
    }

    /// <inheritdoc />
    protected override void CleanupCore(MarkdownRenderer? renderer) => Dispose();

    /// <summary>Cancels and disposes any pending asynchronous image load.</summary>
    public void Dispose()
    {
        _loadCts?.Cancel();
        _loadCts?.Dispose();
        _loadCts = null;
        PendingLoadTask = null;
    }
}

/// <summary>Inline node rendering soft and hard <see cref="MarkdownLineBreak"/> elements.</summary>
public sealed class LineBreakInlineNode : InlineNode<MarkdownLineBreak>
{
    private bool? _lastHard;

    /// <inheritdoc />
    protected override NodeUpdateResult UpdateCore(MarkdownLineBreak syntax, MarkdownNodeUpdateContext context)
    {
        if (_lastHard == syntax.IsHard) return NodeUpdateResult.Unchanged;
        _lastHard = syntax.IsHard;
        SetInline(new LineBreakInline(syntax.IsHard) { SourceSpan = syntax.Span });
        return NodeUpdateResult.Applied;
    }
}

/// <summary>Inline node rendering raw <see cref="MarkdownHtmlInline"/> safely as text.</summary>
public sealed class HtmlInlineNode : InlineNode<MarkdownHtmlInline>
{
    private string? _lastHtml;

    /// <inheritdoc />
    protected override NodeUpdateResult UpdateCore(MarkdownHtmlInline syntax, MarkdownNodeUpdateContext context)
    {
        if (string.Equals(_lastHtml, syntax.Html, StringComparison.Ordinal)) return NodeUpdateResult.Unchanged;
        _lastHtml = syntax.Html;
        SetInline(new RunInline(syntax.Html) { SourceSpan = syntax.Span });
        return NodeUpdateResult.Applied;
    }
}

/// <summary>Inline node rendering footnote references (<c>[^1]</c>).</summary>
public sealed class FootnoteInlineNode : InlineNode<MarkdownFootnoteReference>
{
    private int _lastIndex;

    /// <inheritdoc />
    protected override NodeUpdateResult UpdateCore(MarkdownFootnoteReference syntax, MarkdownNodeUpdateContext context)
    {
        if (_lastIndex == syntax.Index) return NodeUpdateResult.Unchanged;
        _lastIndex = syntax.Index;
        var run = new RunInline(string.Create(CultureInfo.InvariantCulture, $"[{syntax.Index}]"))
        {
            SourceSpan = syntax.Span
        };
        run.Classes.Add("md-footnote-ref");
        SetInline(run);
        return NodeUpdateResult.Applied;
    }
}
