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
    private NodeId _styledRootNode = NodeId.None;
    private MarkdownTheme? _styledTheme;
    private float _styledGap = -1f;
    private EdgeInsets _styledPadding;

    /// <summary>Creates a new root <see cref="DocumentNode"/>.</summary>
    public DocumentNode()
        : base(new MarkdownVisualControl(ElementTag.Div, "MarkdownDocument"))
    {
        Control.Classes.Add("md-document");
    }

    /// <inheritdoc />
    protected override NodeUpdateResult UpdateCore(MarkdownDocument syntax, MarkdownNodeUpdateContext context)
    {
        if (context.Arena is not null)
        {
            EnsureRootStyled(context.Arena, context);
        }
        return UpdateChildren(syntax.Blocks, context);
    }

    /// <inheritdoc />
    protected override void SyncArenaCore(MarkdownNodeUpdateContext context)
    {
        var arena = context.Arena;
        if (arena is null || Control.NodeId.IsNone || !arena.IsAlive(Control.NodeId))
        {
            return;
        }

        EnsureRootStyled(arena, context);
        SyncChildrenToArena(context);
    }

    private void EnsureRootStyled(NodeArena arena, MarkdownNodeUpdateContext context)
    {
        if (Control.NodeId.IsNone || !arena.IsAlive(Control.NodeId))
        {
            return;
        }

        var gap = context.Renderer.BlockGap;
        var padding = context.Renderer.Padding ?? EdgeInsets.Zero;
        if (!context.ForceVisualSync
            && _styledRootNode == Control.NodeId
            && ReferenceEquals(_styledTheme, context.Theme)
            && _styledGap.Equals(gap)
            && _styledPadding == padding)
        {
            return;
        }

        _styledRootNode = Control.NodeId;
        _styledTheme = context.Theme;
        _styledGap = gap;
        _styledPadding = padding;

        var decl = new StyleDeclaration
        {
            IsFlexRow = false,
            Gap = gap,
            WidthLength = CssLength.Percent(100f),
            FontSize = context.Theme.BaseFontSize,
            Color = context.Theme.Foreground
        };
        if (context.Renderer.Padding.HasValue)
        {
            decl.Padding = padding;
        }
        StyleResolver.SetInlineStyle(arena, Control.NodeId, decl);
        Control.ApplyArenaVisibility(arena);
    }
}

/// <summary>Block node rendering a <see cref="MarkdownParagraph"/> into a <see cref="MarkdownTextBlock"/> (plus non-overlapping async images).</summary>
public sealed class ParagraphBlockNode : BlockNode<MarkdownParagraph>
{
    private readonly InlineNodeCollectionHost _inlineHost = new();
    private readonly List<MarkdownInlineElement> _inlineBuffer = new();
    private readonly List<NodeId> _imageChildNodes = new();
    private readonly MarkdownTextBlock _textBlock;
    private MarkdownParagraph? _lastSyntax;
    private NodeId _proseChildNode = NodeId.None;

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
        if (context.ForceVisualSync)
        {
            _textBlock.ForceMarkDirty();
        }
        SyncArena(context);
        return NodeUpdateResult.Applied;
    }

    /// <inheritdoc />
    protected override void SyncArenaCore(MarkdownNodeUpdateContext context)
    {
        var arena = context.Arena;
        if (arena is null || _textBlock.NodeId.IsNone || !arena.IsAlive(_textBlock.NodeId))
        {
            return;
        }

        SyncTextAndLoadedImages(arena, context.Pipeline, context.Theme);
    }

    internal void SyncLoadedImages(NodeArena arena, RenderFramePipeline? pipeline, MarkdownTheme? themeOverride = null)
    {
        if (_textBlock.NodeId.IsNone || !arena.IsAlive(_textBlock.NodeId))
        {
            return;
        }
        _textBlock.ForceMarkDirty();
        SyncTextAndLoadedImages(arena, pipeline, themeOverride ?? MarkdownTheme.Light);
    }

    private void SyncTextAndLoadedImages(NodeArena arena, RenderFramePipeline? pipeline, MarkdownTheme theme)
    {
        var hasLoadedImage = false;
        for (var i = 0; i < _textBlock.Inlines.Count; i++)
        {
            if (ContainsLoadedImage(_textBlock.Inlines[i]))
            {
                hasLoadedImage = true;
                break;
            }
        }

        // Remove previous image nodes cleanly
        for (var i = _imageChildNodes.Count - 1; i >= 0; i--)
        {
            var id = _imageChildNodes[i];
            if (arena.IsAlive(id))
            {
                pipeline?.ClearNodeImage(id);
                VectorPathTable.TryGetFor(arena)?.Clear(arena, id);
                arena.DestroySubtree(id);
            }
        }
        _imageChildNodes.Clear();

        // Fast path (99.9% of paragraphs): pure leaf ElementTag.Text with zero child nodes
        if (!hasLoadedImage)
        {
            if (!_proseChildNode.IsNone)
            {
                if (arena.IsAlive(_proseChildNode))
                {
                    pipeline?.SetNodeTextStyle(_proseChildNode, null);
                    arena.DestroySubtree(_proseChildNode);
                }
                _proseChildNode = NodeId.None;
            }
            if (_textBlock.IsHostingImageOnlyStack)
            {
                _textBlock.IsHostingImageOnlyStack = false;
                _textBlock.InvalidateAppliedInlineStyle();
            }

            _textBlock.SyncToArena(arena, pipeline, theme);
            return;
        }

        // Loaded image(s) present: turn _textBlock.NodeId into a clean vertical Flex stack
        // so prose text and loaded raster/SVG images never paint on top of each other at (0, 0).
        _textBlock.InvalidateAppliedInlineStyle();
        arena.SetText(_textBlock.NodeId, string.Empty);
        pipeline?.SetNodeTextStyle(_textBlock.NodeId, null);
        StyleResolver.SetInlineStyle(arena, _textBlock.NodeId, new StyleDeclaration
        {
            IsFlexRow = false,
            Gap = 8f,
            WidthLength = CssLength.Percent(100f)
        });
        _textBlock.ApplyArenaVisibility(arena);

        var proseText = _textBlock.BuildTextExcludingLoadedImages();
        if (!string.IsNullOrWhiteSpace(proseText))
        {
            _textBlock.IsHostingImageOnlyStack = false;
            if (_proseChildNode.IsNone || !arena.IsAlive(_proseChildNode))
            {
                _proseChildNode = arena.CreateNode(ElementTag.Text, "ParagraphText");
                arena.AppendChild(_textBlock.NodeId, _proseChildNode);
            }
            _textBlock.SyncToArena(arena, pipeline, theme, targetNodeOverride: _proseChildNode, omitLoadedImageAlt: true);
        }
        else
        {
            _textBlock.IsHostingImageOnlyStack = true;
            if (!_proseChildNode.IsNone)
            {
                if (arena.IsAlive(_proseChildNode))
                {
                    pipeline?.SetNodeTextStyle(_proseChildNode, null);
                    arena.DestroySubtree(_proseChildNode);
                }
                _proseChildNode = NodeId.None;
            }
        }

        MountImagesRecursive(_textBlock.Inlines, arena, pipeline);
    }

    private void MountImagesRecursive(IReadOnlyList<MarkdownInlineElement> elements, NodeArena arena, RenderFramePipeline? pipeline)
    {
        for (var i = 0; i < elements.Count; i++)
        {
            switch (elements[i])
            {
                case InlineImage { ImageData: { } data } img:
                    MountSingleLoadedImage(arena, pipeline, img, data);
                    break;
                case SpanInline span:
                    MountImagesRecursive(span.Children, arena, pipeline);
                    break;
                case Link link:
                    MountImagesRecursive(link.Children, arena, pipeline);
                    break;
            }
        }
    }

    private void MountSingleLoadedImage(NodeArena arena, RenderFramePipeline? pipeline, InlineImage img, MarkdownImageData data)
    {
        var w = MathF.Max(16f, data.IntrinsicWidth);
        var h = MathF.Max(16f, data.IntrinsicHeight);

        if (data.IsSvg && data.VectorSpec is not null)
        {
            var pathNode = arena.CreateNode(ElementTag.Path, "MarkdownSvgImage");
            arena.AppendChild(_textBlock.NodeId, pathNode);
            StyleResolver.SetInlineStyle(arena, pathNode, new StyleDeclaration
            {
                Width = w,
                Height = h
            });
            LayoutStyleTable.Edit(arena, pathNode).MaxWidth = LayoutLength.Percent(100f);
            VectorPathTable.For(arena).Set(arena, pathNode, data.VectorSpec);
            if (!string.IsNullOrEmpty(img.AltText))
            {
                SemanticsTree.SetSemantics(arena, pathNode, role: SemanticsRole.Group, name: img.AltText);
            }
            _imageChildNodes.Add(pathNode);
        }
        else if (data.Bitmap is not null)
        {
            var imgNode = arena.CreateNode(ElementTag.Image, "MarkdownImage");
            arena.AppendChild(_textBlock.NodeId, imgNode);
            StyleResolver.SetInlineStyle(arena, imgNode, new StyleDeclaration
            {
                Width = data.IntrinsicWidth,
                Height = data.IntrinsicHeight
            });
            LayoutStyleTable.Edit(arena, imgNode).MaxWidth = LayoutLength.Percent(100f);
            pipeline?.SetNodeImage(imgNode, data.Key, data.Bitmap, ImageFit.Contain);
            if (!string.IsNullOrEmpty(img.AltText))
            {
                SemanticsTree.SetSemantics(arena, imgNode, role: SemanticsRole.Group, name: img.AltText);
            }
            _imageChildNodes.Add(imgNode);
        }
    }

    private static bool ContainsLoadedImage(MarkdownInlineElement element) => element switch
    {
        InlineImage img => img.IsLoaded,
        SpanInline span => ContainsLoadedImageInList(span.Children),
        Link link => ContainsLoadedImageInList(link.Children),
        _ => false
    };

    private static bool ContainsLoadedImageInList(IReadOnlyList<MarkdownInlineElement> list)
    {
        for (var i = 0; i < list.Count; i++)
        {
            if (ContainsLoadedImage(list[i])) return true;
        }
        return false;
    }

    /// <inheritdoc />
    protected override void CleanupCore(MarkdownRenderer? renderer)
    {
        _proseChildNode = NodeId.None;
        _imageChildNodes.Clear();
        _inlineHost.Cleanup(renderer);
        base.CleanupCore(renderer);
    }
}

/// <summary>Block node rendering ATX and Setext headings (H1–H6) with semantic scale and level classes.</summary>
public sealed class HeadingBlockNode : BlockNode<MarkdownHeading>
{
    private static readonly string[] HeadingClasses = ["", "md-h1", "md-h2", "md-h3", "md-h4", "md-h5", "md-h6"];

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

        var clampedLevel = Math.Clamp(syntax.Level, 1, 6);
        var changed = _inlineHost.Update(syntax.Inlines, context, _inlineBuffer) || _lastLevel != clampedLevel;
        if (!changed && _lastSyntax is not null && !context.ForceVisualSync)
        {
            _lastSyntax = syntax;
            return NodeUpdateResult.Unchanged;
        }

        if (_lastLevel > 0 && _lastLevel != clampedLevel)
        {
            _textBlock.Classes.Remove(HeadingClasses[_lastLevel]);
        }

        _lastLevel = clampedLevel;
        _lastSyntax = syntax;
        _textBlock.Classes.Add(HeadingClasses[_lastLevel]);
        _textBlock.FontSize = GetHeadingFontSize(_lastLevel, context.Theme.BaseFontSize);
        _textBlock.FontWeight = _lastLevel <= 2 ? 700 : 600;
        _textBlock.HighlightStyles = context.HighlightStyles;
        _textBlock.SetInlines(_inlineBuffer, syntax.Span);
        if (context.ForceVisualSync)
        {
            _textBlock.ForceMarkDirty();
        }
        SyncArena(context);
        return NodeUpdateResult.Applied;
    }

    /// <inheritdoc />
    protected override void SyncArenaCore(MarkdownNodeUpdateContext context)
    {
        if (context.Arena is null) return;
        if (_lastLevel > 0)
        {
            _textBlock.FontSize = GetHeadingFontSize(_lastLevel, context.Theme.BaseFontSize);
        }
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
    internal override void CollectTextBlocks(List<MarkdownTextBlock> destination, bool includeHidden = false)
    {
        if ((includeHidden || _codeBlock.IsVisible) && (includeHidden || _codeBlock.ContentTextBlock.IsVisible))
        {
            destination.Add(_codeBlock.ContentTextBlock);
        }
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
        _codeBlock.ColorTheme = context.CodeBlockColorTheme;
        _codeBlock.CustomColorTheme = context.CodeBlockCustomColorTheme;
        _codeBlock.ShowLineNumbers = context.ShowCodeBlockLineNumbers;
        _codeBlock.Clipboard = context.Renderer.Clipboard;
        _codeBlock.CopyCommand = context.Renderer.CodeBlockCopyCommand;
        _codeBlock.EnsureAndSyncArena(context.Arena, context.Pipeline, context.Theme, forceSync: context.ForceVisualSync);
    }

    /// <inheritdoc />
    protected override void CleanupCore(MarkdownRenderer? renderer)
    {
        renderer?.UnwireCodeBlockEvents(_codeBlock);
        renderer?.UnwireTextBlockEvents(_codeBlock.ContentTextBlock);
        base.CleanupCore(renderer);
    }
}

/// <summary>Block node rendering a <see cref="MarkdownBlockQuote"/> with an accent bar and nested blocks.</summary>
public sealed class QuoteBlockNode : ContainerBlockNode<MarkdownBlockQuote>
{
    private NodeId _barNode = NodeId.None;
    private NodeId _contentNode = NodeId.None;
    private MarkdownTheme? _styledTheme;

    /// <summary>Creates a new <see cref="QuoteBlockNode"/>.</summary>
    public QuoteBlockNode()
        : base(new MarkdownVisualControl(ElementTag.Div, "BlockQuote"))
    {
        Control.Classes.Add("md-blockquote");
    }

    /// <inheritdoc />
    protected override NodeUpdateResult UpdateCore(MarkdownBlockQuote syntax, MarkdownNodeUpdateContext context)
    {
        var created = EnsureStructure(context);
        if (context.Arena is not null && (created || context.ForceVisualSync || !ReferenceEquals(_styledTheme, context.Theme)))
        {
            StyleChrome(context.Arena, context.Theme);
        }
        return UpdateChildren(syntax.Blocks, context, _contentNode.IsNone ? null : _contentNode);
    }

    /// <inheritdoc />
    protected override void SyncArenaCore(MarkdownNodeUpdateContext context)
    {
        _ = EnsureStructure(context);
        var arena = context.Arena;
        if (arena is null || Control.NodeId.IsNone || !arena.IsAlive(Control.NodeId)) return;

        StyleChrome(arena, context.Theme);
        if (!_contentNode.IsNone && arena.IsAlive(_contentNode))
        {
            SyncChildrenToArena(context, _contentNode);
        }
    }

    private void StyleChrome(NodeArena arena, MarkdownTheme theme)
    {
        _styledTheme = theme;
        StyleResolver.SetInlineStyle(arena, Control.NodeId, new StyleDeclaration
        {
            IsFlexRow = true,
            AlignItems = (byte)AlignItems.Stretch,
            Gap = 12f,
            WidthLength = CssLength.Percent(100f),
            Padding = EdgeInsets.Symmetric(8f, 12f),
            Background = theme.QuoteBackground,
            BorderRadius = 4f
        });
        Control.ApplyArenaVisibility(arena);

        if (!_barNode.IsNone && arena.IsAlive(_barNode))
        {
            StyleResolver.SetInlineStyle(arena, _barNode, new StyleDeclaration
            {
                Width = 4f,
                Background = theme.QuoteBarColor,
                BorderRadius = 2f
            });
            ref var barExt = ref LayoutStyleTable.Edit(arena, _barNode);
            barExt.HasFlexShrink = true;
            barExt.FlexShrink = 0f;
            SemanticsTree.SetSemantics(arena, _barNode, isHidden: true);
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
        }
    }

    private bool EnsureStructure(MarkdownNodeUpdateContext context)
    {
        var arena = context.Arena;
        if (arena is null || Control.NodeId.IsNone || !arena.IsAlive(Control.NodeId)) return false;
        if (_barNode.IsNone || !arena.IsAlive(_barNode))
        {
            _barNode = arena.CreateNode(ElementTag.Span, "QuoteBar");
            arena.AppendChild(Control.NodeId, _barNode);
            _contentNode = arena.CreateNode(ElementTag.Div, "QuoteContent");
            arena.AppendChild(Control.NodeId, _contentNode);
            return true;
        }
        return false;
    }

    /// <inheritdoc />
    protected override void CleanupCore(MarkdownRenderer? renderer)
    {
        _barNode = NodeId.None;
        _contentNode = NodeId.None;
        _styledTheme = null;
        base.CleanupCore(renderer);
    }
}

/// <summary>Block node rendering a GitHub-style alert/callout (<c>&gt; [!NOTE]</c>, <c>[!WARNING]</c>, etc.).</summary>
public sealed class AlertBlockNode : ContainerBlockNode<MarkdownAlertBlock>
{
    private readonly MarkdownTextBlock _titleBlock;
    private MarkdownAlertKind _kind;
    private bool _hasKind;
    private NodeId _barNode = NodeId.None;
    private NodeId _bodyNode = NodeId.None;
    private MarkdownTheme? _styledTheme;
    private MarkdownAlertKind _styledKind;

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
        if (_titleBlock.IsVisible) yield return _titleBlock;
        foreach (var tb in base.EnumerateTextBlocks())
        {
            yield return tb;
        }
    }

    /// <inheritdoc />
    internal override void CollectTextBlocks(List<MarkdownTextBlock> destination, bool includeHidden = false)
    {
        if (!includeHidden && !Control.IsVisible) return;
        if (includeHidden || _titleBlock.IsVisible)
        {
            destination.Add(_titleBlock);
        }
        base.CollectTextBlocks(destination, includeHidden);
    }

    /// <inheritdoc />
    protected override NodeUpdateResult UpdateCore(MarkdownAlertBlock syntax, MarkdownNodeUpdateContext context)
    {
        if (!_hasKind || _kind != syntax.Kind)
        {
            if (_hasKind) Control.Classes.Remove(GetAlertKindClass(_kind));
            _kind = syntax.Kind;
            _hasKind = true;
            Control.Classes.Add(GetAlertKindClass(_kind));
        }

        _titleBlock.HighlightStyles = context.HighlightStyles;
        _titleBlock.Foreground = context.Theme.GetAlertAccent(_kind);
        _titleBlock.SetPlainText(syntax.Title, syntax.Span);

        var created = EnsureStructure(context);
        if (context.Arena is not null)
        {
            if (created || context.ForceVisualSync || !ReferenceEquals(_styledTheme, context.Theme) || _styledKind != _kind)
            {
                StyleChrome(context.Arena, context.Theme);
            }
            _titleBlock.SyncToArena(context.Arena, context.Pipeline, context.Theme);
        }

        _ = UpdateChildren(syntax.Blocks, context, _bodyNode.IsNone ? null : _bodyNode);
        return NodeUpdateResult.Applied;
    }

    /// <inheritdoc />
    protected override void SyncArenaCore(MarkdownNodeUpdateContext context)
    {
        _ = EnsureStructure(context);
        var arena = context.Arena;
        if (arena is null || Control.NodeId.IsNone || !arena.IsAlive(Control.NodeId)) return;

        StyleChrome(arena, context.Theme);
        if (!_bodyNode.IsNone && arena.IsAlive(_bodyNode))
        {
            _titleBlock.Foreground = context.Theme.GetAlertAccent(_kind);
            _titleBlock.SyncToArena(arena, context.Pipeline, context.Theme);
            SyncChildrenToArena(context, _bodyNode);
        }
    }

    private void StyleChrome(NodeArena arena, MarkdownTheme theme)
    {
        _styledTheme = theme;
        _styledKind = _kind;
        var accent = theme.GetAlertAccent(_kind);

        StyleResolver.SetInlineStyle(arena, Control.NodeId, new StyleDeclaration
        {
            IsFlexRow = true,
            AlignItems = (byte)AlignItems.Stretch,
            Gap = 12f,
            WidthLength = CssLength.Percent(100f),
            Padding = EdgeInsets.Symmetric(10f, 14f),
            Background = theme.QuoteBackground,
            BorderRadius = 6f
        });
        Control.ApplyArenaVisibility(arena);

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
            SemanticsTree.SetSemantics(arena, _barNode, isHidden: true);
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
        }
    }

    private bool EnsureStructure(MarkdownNodeUpdateContext context)
    {
        var arena = context.Arena;
        if (arena is null || Control.NodeId.IsNone || !arena.IsAlive(Control.NodeId)) return false;
        if (_barNode.IsNone || !arena.IsAlive(_barNode))
        {
            _barNode = arena.CreateNode(ElementTag.Span, "AlertBar");
            arena.AppendChild(Control.NodeId, _barNode);
            _bodyNode = arena.CreateNode(ElementTag.Div, "AlertBody");
            arena.AppendChild(Control.NodeId, _bodyNode);
            var titleNode = arena.CreateNode(ElementTag.Text, "AlertTitle");
            arena.AppendChild(_bodyNode, titleNode);
            _titleBlock.AttachNode(arena, titleNode);
            return true;
        }
        return false;
    }

    private static string GetAlertKindClass(MarkdownAlertKind kind) => kind switch
    {
        MarkdownAlertKind.Tip => "md-alert-tip",
        MarkdownAlertKind.Important => "md-alert-important",
        MarkdownAlertKind.Warning => "md-alert-warning",
        MarkdownAlertKind.Caution => "md-alert-caution",
        _ => "md-alert-note"
    };

    /// <inheritdoc />
    protected override void CleanupCore(MarkdownRenderer? renderer)
    {
        renderer?.UnwireTextBlockEvents(_titleBlock);
        _barNode = NodeId.None;
        _bodyNode = NodeId.None;
        _styledTheme = null;
        base.CleanupCore(renderer);
    }
}

/// <summary>Block node rendering ordered and unordered lists with marker alignment and task list support.</summary>
public sealed class ListBlockNode : ContainerBlockNode<MarkdownList>
{
    private bool _ordered;
    private int _startIndex = 1;
    private bool _styledListRoot;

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
        var metaChanged = _ordered != syntax.Ordered || _startIndex != syntax.StartIndex;
        _ordered = syntax.Ordered;
        _startIndex = syntax.StartIndex;
        Control.Classes.Set("md-list-ordered", _ordered);
        Control.Classes.Set("md-list-unordered", !_ordered);

        if (context.Arena is not null && (!_styledListRoot || context.ForceVisualSync))
        {
            StyleListRoot(context.Arena);
        }

        var result = UpdateChildren(syntax.Items, context);
        for (var i = 0; i < Children.Count; i++)
        {
            if (Children[i] is ListItemBlockNode itemNode)
            {
                var marker = _ordered
                    ? FormatOrdinalMarker(_startIndex + i)
                    : "•";
                itemNode.SetMarker(marker, _ordered, context);
            }
        }

        return metaChanged ? NodeUpdateResult.Applied : result;
    }

    /// <inheritdoc />
    protected override void SyncArenaCore(MarkdownNodeUpdateContext context)
    {
        var arena = context.Arena;
        if (arena is null || Control.NodeId.IsNone || !arena.IsAlive(Control.NodeId)) return;

        StyleListRoot(arena);
        SyncChildrenToArena(context);
    }

    private void StyleListRoot(NodeArena arena)
    {
        if (Control.NodeId.IsNone || !arena.IsAlive(Control.NodeId)) return;
        _styledListRoot = true;
        StyleResolver.SetInlineStyle(arena, Control.NodeId, new StyleDeclaration
        {
            IsFlexRow = false,
            Gap = 4f,
            WidthLength = CssLength.Percent(100f),
            Padding = new EdgeInsets(0f, 0f, 0f, 8f)
        });
        Control.ApplyArenaVisibility(arena);
        SemanticsTree.SetSemantics(arena, Control.NodeId, role: SemanticsRole.List);
    }

    private static readonly string[] CommonOrdinals =
        ["0.", "1.", "2.", "3.", "4.", "5.", "6.", "7.", "8.", "9.", "10.", "11.", "12.", "13.", "14.", "15.", "16.", "17.", "18.", "19.", "20."];

    private static string FormatOrdinalMarker(int number)
        => (uint)number < (uint)CommonOrdinals.Length
            ? CommonOrdinals[number]
            : string.Create(CultureInfo.InvariantCulture, $"{number}.");

    /// <inheritdoc />
    protected override void CleanupCore(MarkdownRenderer? renderer)
    {
        _styledListRoot = false;
        base.CleanupCore(renderer);
    }
}

/// <summary>Block node rendering a single <see cref="MarkdownListItem"/> including optional interactive GFM task checkbox.</summary>
public sealed class ListItemBlockNode : ContainerBlockNode<MarkdownListItem>
{
    private string _marker = "•";
    private bool _isOrdered;
    private bool _isTask;
    private bool _isChecked;
    private NodeId _markerNode = NodeId.None;
    private NodeId _contentNode = NodeId.None;
    private MarkdownRenderer? _boundRenderer;

    private string? _appliedMarker;
    private bool _appliedOrdered;
    private bool _appliedTask;
    private bool _appliedChecked;
    private bool _appliedInteractive;
    private MarkdownTheme? _appliedTheme;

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
            SyncMarkerVisualIfNeeded(context.Arena, context, force: context.ForceVisualSync);
        }
    }

    /// <inheritdoc />
    protected override NodeUpdateResult UpdateCore(MarkdownListItem syntax, MarkdownNodeUpdateContext context)
    {
        _boundRenderer = context.Renderer;
        var stateChanged = _isTask != syntax.IsTask || _isChecked != syntax.IsChecked;
        _isTask = syntax.IsTask;
        _isChecked = syntax.IsChecked;
        Control.Classes.Set("md-task-item", _isTask);
        Control.Classes.Set("md-task-checked", _isTask && _isChecked);
        if (_isTask)
        {
            _marker = _isChecked ? "☑" : "☐";
        }

        var created = EnsureStructure(context);
        if (context.Arena is not null)
        {
            if (created || context.ForceVisualSync)
            {
                StyleItemChrome(context.Arena);
            }
            SyncMarkerVisualIfNeeded(context.Arena, context, force: created || context.ForceVisualSync || stateChanged);
            SyncSemantics(context.Arena);
        }

        var res = UpdateChildren(syntax.Blocks, context, _contentNode.IsNone ? null : _contentNode);
        return stateChanged ? NodeUpdateResult.Applied : res;
    }

    /// <inheritdoc />
    protected override void SyncArenaCore(MarkdownNodeUpdateContext context)
    {
        _boundRenderer = context.Renderer;
        _ = EnsureStructure(context);
        var arena = context.Arena;
        if (arena is null || Control.NodeId.IsNone || !arena.IsAlive(Control.NodeId)) return;

        StyleItemChrome(arena);
        if (!_markerNode.IsNone && arena.IsAlive(_markerNode))
        {
            SyncMarkerVisualIfNeeded(arena, context, force: true);
        }
        SyncSemantics(arena);

        if (!_contentNode.IsNone && arena.IsAlive(_contentNode))
        {
            SyncChildrenToArena(context, _contentNode);
        }
    }

    private void StyleItemChrome(NodeArena arena)
    {
        StyleResolver.SetInlineStyle(arena, Control.NodeId, new StyleDeclaration
        {
            IsFlexRow = true,
            AlignItems = (byte)AlignItems.Start,
            Gap = 8f,
            WidthLength = CssLength.Percent(100f)
        });
        Control.ApplyArenaVisibility(arena);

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
        }
    }

    private void SyncSemantics(NodeArena arena)
    {
        if (Control.NodeId.IsNone || !arena.IsAlive(Control.NodeId)) return;
        if (_isTask)
        {
            SemanticsTree.SetSemantics(arena, Control.NodeId, role: SemanticsRole.CheckBox, isChecked: _isChecked);
        }
        else
        {
            SemanticsTree.SetSemantics(arena, Control.NodeId, role: SemanticsRole.ListItem);
        }
    }

    private void SyncMarkerVisualIfNeeded(NodeArena arena, MarkdownNodeUpdateContext context, bool force)
    {
        var interactive = _isTask && context.Renderer.IsTaskCheckboxInteractive;
        if (!force
            && ReferenceEquals(_appliedTheme, context.Theme)
            && _appliedOrdered == _isOrdered
            && _appliedTask == _isTask
            && _appliedChecked == _isChecked
            && _appliedInteractive == interactive
            && string.Equals(_appliedMarker, _marker, StringComparison.Ordinal))
        {
            return;
        }

        _appliedTheme = context.Theme;
        _appliedOrdered = _isOrdered;
        _appliedTask = _isTask;
        _appliedChecked = _isChecked;
        _appliedInteractive = interactive;
        _appliedMarker = _marker;

        var baseSize = context.Theme.BaseFontSize > 0f ? context.Theme.BaseFontSize : 14f;
        var baseLineHeight = context.Theme.BaseLineHeight > 0f ? context.Theme.BaseLineHeight : 1.6f;
        var isGeometricBullet = !_isOrdered && !_isTask;

        SemanticsTree.SetSemantics(arena, _markerNode, isHidden: true);

        if (isGeometricBullet)
        {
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
        var decl = new StyleDeclaration
        {
            Width = _isOrdered ? 22f : 18f,
            FontSize = baseSize,
            LineHeight = baseLineHeight,
            Color = _isTask && _isChecked ? context.Theme.CheckboxCheckedBackground : context.Theme.MutedForeground,
            TextAlign = _isOrdered ? CssTextAlign.Right : CssTextAlign.Center
        };
        if (interactive)
        {
            decl.Cursor = CssCursor.Pointer;
        }
        StyleResolver.SetInlineStyle(arena, _markerNode, decl);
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

    private bool EnsureStructure(MarkdownNodeUpdateContext context)
    {
        var arena = context.Arena;
        if (arena is null || Control.NodeId.IsNone || !arena.IsAlive(Control.NodeId)) return false;
        if (_markerNode.IsNone || !arena.IsAlive(_markerNode))
        {
            _markerNode = arena.CreateNode(ElementTag.Text, "ListMarker");
            arena.AppendChild(Control.NodeId, _markerNode);
            arena.AddEventListener(_markerNode, EventKind.Click, OnMarkerClicked);
            _contentNode = arena.CreateNode(ElementTag.Div, "ListItemContent");
            arena.AppendChild(Control.NodeId, _contentNode);
            return true;
        }
        return false;
    }

    private void OnMarkerClicked(RoutedEvent e)
    {
        if (!_isTask || e.PointerButton != 0 || _boundRenderer is null || !_boundRenderer.IsTaskCheckboxInteractive)
        {
            return;
        }
        e.PreventDefault();
        e.StopPropagation();
        _boundRenderer.HandleTaskItemToggle(this);
    }

    /// <inheritdoc />
    protected override void CleanupCore(MarkdownRenderer? renderer)
    {
        _boundRenderer = null;
        _markerNode = NodeId.None;
        _contentNode = NodeId.None;
        _appliedTheme = null;
        _appliedMarker = null;
        base.CleanupCore(renderer);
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
        Control.ApplyArenaVisibility(arena);
    }
}

/// <summary>Block node rendering GFM pipe tables with column alignment, zebra rows, incremental row/cell Arena reuse, and searchable cell text blocks.</summary>
public sealed class TableNode : BlockNode<MarkdownTable>
{
    private sealed class MountedTableRow
    {
        public NodeId RowNode = NodeId.None;
        public readonly List<NodeId> CellBoxes = new(4);
        public uint AppliedBgRgba = uint.MaxValue;
        public bool AppliedBottomBorder;
        public ColorRgba AppliedBorderColor;
    }

    private readonly List<MarkdownTextBlock> _headerCells = new();
    private readonly List<List<MarkdownTextBlock>> _rowCells = new();
    private readonly List<InlineNodeCollectionHost> _inlineHosts = new();
    private readonly List<MarkdownInlineElement> _inlineScratch = new();
    private readonly MountedTableRow _mountedHeader = new();
    private readonly List<MountedTableRow> _mountedBodyRows = new();
    private MarkdownTable? _lastSyntax;
    private MarkdownTheme? _styledTableTheme;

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
        for (var i = 0; i < _headerCells.Count; i++)
        {
            if (_headerCells[i].IsVisible) yield return _headerCells[i];
        }
        for (var r = 0; r < _rowCells.Count; r++)
        {
            var row = _rowCells[r];
            for (var c = 0; c < row.Count; c++)
            {
                if (row[c].IsVisible) yield return row[c];
            }
        }
    }

    /// <inheritdoc />
    internal override void CollectTextBlocks(List<MarkdownTextBlock> destination, bool includeHidden = false)
    {
        if (!includeHidden && !Control.IsVisible) return;
        for (var i = 0; i < _headerCells.Count; i++)
        {
            if (includeHidden || _headerCells[i].IsVisible) destination.Add(_headerCells[i]);
        }
        for (var r = 0; r < _rowCells.Count; r++)
        {
            var row = _rowCells[r];
            for (var c = 0; c < row.Count; c++)
            {
                if (includeHidden || row[c].IsVisible) destination.Add(row[c]);
            }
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
        ResizeTextBlockList(_headerCells, syntax.Headers.Count, "TableHeaderCell", isHeader: true, context.Renderer);
        for (var c = 0; c < syntax.Headers.Count; c++)
        {
            var host = GetOrCreateHost(hostCursor++);
            var changed = host.Update(syntax.Headers[c], context, _inlineScratch);
            var cell = _headerCells[c];
            var align = MapAlignment(c < syntax.ColumnAlignments.Count ? syntax.ColumnAlignments[c] : MarkdownTableAlignment.None);
            var cellSpan = ComputeCellSpan(syntax.Headers[c], syntax.Span);
            cell.FontWeight = 700;
            cell.TextAlignment = align;
            cell.HighlightStyles = context.HighlightStyles;
            if (changed || context.ForceVisualSync || cell.Inlines.Count != _inlineScratch.Count || cell.SourceSpan != cellSpan)
            {
                cell.SetInlines(_inlineScratch, cellSpan);
            }
        }

        // Reconcile body rows
        while (_rowCells.Count > syntax.Rows.Count)
        {
            var lastRowIdx = _rowCells.Count - 1;
            var removedRow = _rowCells[lastRowIdx];
            for (var c = 0; c < removedRow.Count; c++)
            {
                context.Renderer.UnwireTextBlockEvents(removedRow[c]);
            }
            _rowCells.RemoveAt(lastRowIdx);
        }
        while (_rowCells.Count < syntax.Rows.Count)
        {
            _rowCells.Add(new List<MarkdownTextBlock>(syntax.Headers.Count));
        }

        for (var r = 0; r < syntax.Rows.Count; r++)
        {
            var srcRow = syntax.Rows[r];
            var dstRow = _rowCells[r];
            ResizeTextBlockList(dstRow, srcRow.Count, "TableCell", isHeader: false, context.Renderer);
            for (var c = 0; c < srcRow.Count; c++)
            {
                var host = GetOrCreateHost(hostCursor++);
                var changed = host.Update(srcRow[c], context, _inlineScratch);
                var cell = dstRow[c];
                var align = MapAlignment(c < syntax.ColumnAlignments.Count ? syntax.ColumnAlignments[c] : MarkdownTableAlignment.None);
                var cellSpan = ComputeCellSpan(srcRow[c], syntax.Span);
                cell.TextAlignment = align;
                cell.HighlightStyles = context.HighlightStyles;
                if (changed || context.ForceVisualSync || cell.Inlines.Count != _inlineScratch.Count || cell.SourceSpan != cellSpan)
                {
                    cell.SetInlines(_inlineScratch, cellSpan);
                }
            }
        }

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

        if (context.ForceVisualSync || !ReferenceEquals(_styledTableTheme, context.Theme))
        {
            _styledTableTheme = context.Theme;
            StyleResolver.SetInlineStyle(arena, Control.NodeId, new StyleDeclaration
            {
                IsFlexRow = false,
                WidthLength = CssLength.Percent(100f),
                Border = EdgeInsets.All(1f),
                BorderColor = context.Theme.TableBorderColor,
                BorderRadius = 6f
            });
            LayoutStyleTable.Edit(arena, Control.NodeId).SetOverflow(OverflowMode.Hidden);
        }
        Control.ApplyArenaVisibility(arena);

        // Reconcile header row in place
        ReconcileTableRow(
            arena,
            Control.NodeId,
            _mountedHeader,
            _headerCells,
            context.Theme.TableHeaderBackground.Packed,
            hasBottomBorder: _rowCells.Count > 0,
            context);

        // Trim obsolete body rows
        while (_mountedBodyRows.Count > _rowCells.Count)
        {
            var lastIdx = _mountedBodyRows.Count - 1;
            var obsolete = _mountedBodyRows[lastIdx];
            _mountedBodyRows.RemoveAt(lastIdx);
            if (!obsolete.RowNode.IsNone && arena.IsAlive(obsolete.RowNode))
            {
                arena.DestroySubtree(obsolete.RowNode);
            }
        }

        // Reconcile body rows in place
        for (var r = 0; r < _rowCells.Count; r++)
        {
            MountedTableRow mountedRow;
            if (r < _mountedBodyRows.Count)
            {
                mountedRow = _mountedBodyRows[r];
            }
            else
            {
                mountedRow = new MountedTableRow();
                _mountedBodyRows.Add(mountedRow);
            }

            var bg = (r & 1) == 1 ? context.Theme.TableStripeBackground.Packed : 0u;
            ReconcileTableRow(arena, Control.NodeId, mountedRow, _rowCells[r], bg, hasBottomBorder: r + 1 < _rowCells.Count, context);
        }
    }

    /// <inheritdoc />
    protected override void CleanupCore(MarkdownRenderer? renderer)
    {
        for (var i = 0; i < _headerCells.Count; i++) renderer?.UnwireTextBlockEvents(_headerCells[i]);
        for (var r = 0; r < _rowCells.Count; r++)
        {
            var row = _rowCells[r];
            for (var c = 0; c < row.Count; c++) renderer?.UnwireTextBlockEvents(row[c]);
        }
        for (var i = 0; i < _inlineHosts.Count; i++) _inlineHosts[i].Cleanup(renderer);
        _inlineHosts.Clear();
        _headerCells.Clear();
        _rowCells.Clear();
        _mountedHeader.RowNode = NodeId.None;
        _mountedHeader.CellBoxes.Clear();
        _mountedBodyRows.Clear();
        _styledTableTheme = null;
        base.CleanupCore(renderer);
    }

    private InlineNodeCollectionHost GetOrCreateHost(int index)
    {
        while (_inlineHosts.Count <= index) _inlineHosts.Add(new InlineNodeCollectionHost());
        return _inlineHosts[index];
    }

    private static MarkdownSourceSpan ComputeCellSpan(IReadOnlyList<MarkdownInline> inlines, MarkdownSourceSpan fallback)
    {
        if (inlines.Count == 0) return fallback;
        var first = inlines[0].Span;
        var last = inlines[^1].Span;
        if (first.IsEmpty && last.IsEmpty) return fallback;
        return MarkdownSourceSpan.Union(first, last);
    }

    private static void ResizeTextBlockList(
        List<MarkdownTextBlock> list,
        int count,
        string debugName,
        bool isHeader,
        MarkdownRenderer renderer)
    {
        while (list.Count > count)
        {
            var last = list.Count - 1;
            renderer.UnwireTextBlockEvents(list[last]);
            list.RemoveAt(last);
        }
        while (list.Count < count)
        {
            var tb = new MarkdownTextBlock(debugName);
            tb.Classes.Add(isHeader ? "md-table-header-cell" : "md-table-cell");
            list.Add(tb);
        }
    }

    private static void ReconcileTableRow(
        NodeArena arena,
        NodeId tableRoot,
        MountedTableRow mounted,
        List<MarkdownTextBlock> cells,
        uint rowBgRgba,
        bool hasBottomBorder,
        MarkdownNodeUpdateContext context)
    {
        var createdRow = false;
        if (mounted.RowNode.IsNone || !arena.IsAlive(mounted.RowNode))
        {
            createdRow = true;
            mounted.RowNode = arena.CreateNode(ElementTag.Div, "TableRow");
            arena.AppendChild(tableRoot, mounted.RowNode);
            mounted.CellBoxes.Clear();
        }

        if (createdRow
            || context.ForceVisualSync
            || mounted.AppliedBgRgba != rowBgRgba
            || mounted.AppliedBottomBorder != hasBottomBorder
            || mounted.AppliedBorderColor != context.Theme.TableBorderColor)
        {
            mounted.AppliedBgRgba = rowBgRgba;
            mounted.AppliedBottomBorder = hasBottomBorder;
            mounted.AppliedBorderColor = context.Theme.TableBorderColor;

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
            StyleResolver.SetInlineStyle(arena, mounted.RowNode, rowDecl);
        }

        // Remove excess cell boxes
        while (mounted.CellBoxes.Count > cells.Count)
        {
            var lastIdx = mounted.CellBoxes.Count - 1;
            var boxNode = mounted.CellBoxes[lastIdx];
            mounted.CellBoxes.RemoveAt(lastIdx);
            if (!boxNode.IsNone && arena.IsAlive(boxNode))
            {
                arena.DestroySubtree(boxNode);
            }
        }

        // Mount or update cells
        for (var i = 0; i < cells.Count; i++)
        {
            var cell = cells[i];
            if (i >= mounted.CellBoxes.Count || mounted.CellBoxes[i].IsNone || !arena.IsAlive(mounted.CellBoxes[i]))
            {
                var cellWrap = arena.CreateNode(ElementTag.Div, "TableCellBox");
                arena.AppendChild(mounted.RowNode, cellWrap);
                StyleResolver.SetInlineStyle(arena, cellWrap, new StyleDeclaration
                {
                    IsFlexRow = false,
                    FlexGrow = 1f,
                    Padding = EdgeInsets.Symmetric(6f, 10f)
                });
                ref var cellExt = ref LayoutStyleTable.Edit(arena, cellWrap);
                cellExt.MinWidth = LayoutLength.Px(0f);
                cellExt.FlexBasis = LayoutLength.Px(0f);

                var textNode = arena.CreateNode(ElementTag.Text, cell.DebugName);
                arena.AppendChild(cellWrap, textNode);
                cell.AttachNode(arena, textNode);
                cell.ForceMarkDirty();

                if (i < mounted.CellBoxes.Count) mounted.CellBoxes[i] = cellWrap;
                else mounted.CellBoxes.Add(cellWrap);
            }
            else if (context.ForceVisualSync)
            {
                cell.ForceMarkDirty();
            }

            cell.SyncToArena(arena, context.Pipeline, context.Theme);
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
        _textBlock.Foreground = context.Theme.MutedForeground;
        _textBlock.SyncToArena(context.Arena, context.Pipeline, context.Theme);
    }
}

/// <summary>Block node rendering a <see cref="MarkdownFootnoteDefinition"/>.</summary>
public sealed class FootnoteBlockNode : ContainerBlockNode<MarkdownFootnoteDefinition>
{
    private NodeId _badgeNode = NodeId.None;
    private NodeId _bodyNode = NodeId.None;
    private int _index;
    private int _styledIndex = -1;
    private MarkdownTheme? _styledTheme;

    /// <summary>Creates a new <see cref="FootnoteBlockNode"/>.</summary>
    public FootnoteBlockNode()
        : base(new MarkdownVisualControl(ElementTag.Div, "FootnoteBlock"))
    {
        Control.Classes.Add("md-footnote");
    }

    /// <inheritdoc />
    protected override NodeUpdateResult UpdateCore(MarkdownFootnoteDefinition syntax, MarkdownNodeUpdateContext context)
    {
        var indexChanged = _index != syntax.Index;
        _index = syntax.Index;
        var created = EnsureStructure(context);
        if (context.Arena is not null
            && (created || context.ForceVisualSync || indexChanged || !ReferenceEquals(_styledTheme, context.Theme) || _styledIndex != _index))
        {
            StyleChrome(context.Arena, context.Theme);
        }
        var res = UpdateChildren(syntax.Blocks, context, _bodyNode.IsNone ? null : _bodyNode);
        return indexChanged ? NodeUpdateResult.Applied : res;
    }

    /// <inheritdoc />
    protected override void SyncArenaCore(MarkdownNodeUpdateContext context)
    {
        _ = EnsureStructure(context);
        var arena = context.Arena;
        if (arena is null || Control.NodeId.IsNone || !arena.IsAlive(Control.NodeId)) return;

        StyleChrome(arena, context.Theme);
        if (!_bodyNode.IsNone && arena.IsAlive(_bodyNode))
        {
            SyncChildrenToArena(context, _bodyNode);
        }
    }

    private void StyleChrome(NodeArena arena, MarkdownTheme theme)
    {
        _styledTheme = theme;
        _styledIndex = _index;

        StyleResolver.SetInlineStyle(arena, Control.NodeId, new StyleDeclaration
        {
            IsFlexRow = true,
            Gap = 6f,
            WidthLength = CssLength.Percent(100f)
        });
        Control.ApplyArenaVisibility(arena);

        if (!_badgeNode.IsNone && arena.IsAlive(_badgeNode))
        {
            arena.SetText(_badgeNode, string.Create(CultureInfo.InvariantCulture, $"[{_index}]"));
            StyleResolver.SetInlineStyle(arena, _badgeNode, new StyleDeclaration
            {
                FontSize = theme.BaseFontSize * 0.85f,
                Color = theme.MutedForeground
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
        }
    }

    private bool EnsureStructure(MarkdownNodeUpdateContext context)
    {
        var arena = context.Arena;
        if (arena is null || Control.NodeId.IsNone || !arena.IsAlive(Control.NodeId)) return false;
        if (_badgeNode.IsNone || !arena.IsAlive(_badgeNode))
        {
            _badgeNode = arena.CreateNode(ElementTag.Text, "FootnoteIndex");
            arena.AppendChild(Control.NodeId, _badgeNode);
            _bodyNode = arena.CreateNode(ElementTag.Div, "FootnoteBody");
            arena.AppendChild(Control.NodeId, _bodyNode);
            return true;
        }
        return false;
    }

    /// <inheritdoc />
    protected override void CleanupCore(MarkdownRenderer? renderer)
    {
        _badgeNode = NodeId.None;
        _bodyNode = NodeId.None;
        _styledTheme = null;
        base.CleanupCore(renderer);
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
            _run.SourceSpan = syntax.Span;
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
        if (changed || _span.Children.Count != _buffer.Count)
        {
            _span.SetChildren(_buffer);
            return NodeUpdateResult.Applied;
        }
        return NodeUpdateResult.Unchanged;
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
        if (changed || _span.Children.Count != _buffer.Count)
        {
            _span.SetChildren(_buffer);
            return NodeUpdateResult.Applied;
        }
        return NodeUpdateResult.Unchanged;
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
        if (changed || _span.Children.Count != _buffer.Count)
        {
            _span.SetChildren(_buffer);
            return NodeUpdateResult.Applied;
        }
        return NodeUpdateResult.Unchanged;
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
            _code.SourceSpan = syntax.Span;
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
            _link.SourceSpan = syntax.Span;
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
    private string? _lastDisplay;

    /// <inheritdoc />
    protected override NodeUpdateResult UpdateCore(MarkdownAutoLink syntax, MarkdownNodeUpdateContext context)
    {
        if (string.Equals(_lastDestination, syntax.Destination, StringComparison.Ordinal)
            && string.Equals(_lastDisplay, syntax.DisplayText, StringComparison.Ordinal)
            && _link is not null)
        {
            _link.SourceSpan = syntax.Span;
            return NodeUpdateResult.Unchanged;
        }

        _lastDestination = syntax.Destination;
        _lastDisplay = syntax.DisplayText;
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
    private string? _lastBasePath;
    private string? _lastAlt;
    private CancellationTokenSource? _loadCts;

    /// <summary>Active image loading task if an asynchronous fetch is in progress.</summary>
    public Task<MarkdownImageData?>? PendingLoadTask { get; private set; }

    /// <inheritdoc />
    protected override NodeUpdateResult UpdateCore(MarkdownImage syntax, MarkdownNodeUpdateContext context)
    {
        var destChanged = !string.Equals(_lastDestination, syntax.Destination, StringComparison.Ordinal)
            || !string.Equals(_lastBasePath, context.ImageBasePath, StringComparison.Ordinal);
        var altChanged = !string.Equals(_lastAlt, syntax.AltText, StringComparison.Ordinal);
        if (_image is not null && !destChanged && !altChanged)
        {
            _image.SourceSpan = syntax.Span;
            return NodeUpdateResult.Unchanged;
        }

        _lastDestination = syntax.Destination;
        _lastBasePath = context.ImageBasePath;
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
            _image.ImageData = null;
            _image.HasError = false;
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
        MarkdownImageData? data;
        try
        {
            data = await loader.LoadImageAsync(destination, basePath, cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            return null;
        }
        catch
        {
            data = null;
        }

        if (cancellationToken.IsCancellationRequested)
        {
            return null;
        }

        ApplyLoadedData(target, data, renderer);
        return data;
    }

    private static void ApplyLoadedData(InlineImage target, MarkdownImageData? data, MarkdownRenderer renderer)
    {
        target.ImageData = data;
        target.HasError = data is null;
        if (data?.Bitmap is not null && renderer.EffectivePipeline is { } pipeline)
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
    private LineBreakInline? _inline;
    private bool? _lastHard;

    /// <inheritdoc />
    protected override NodeUpdateResult UpdateCore(MarkdownLineBreak syntax, MarkdownNodeUpdateContext context)
    {
        if (_lastHard == syntax.IsHard && _inline is not null)
        {
            _inline.SourceSpan = syntax.Span;
            return NodeUpdateResult.Unchanged;
        }
        _lastHard = syntax.IsHard;
        _inline = new LineBreakInline(syntax.IsHard) { SourceSpan = syntax.Span };
        SetInline(_inline);
        return NodeUpdateResult.Applied;
    }
}

/// <summary>Inline node rendering raw <see cref="MarkdownHtmlInline"/> safely as text.</summary>
public sealed class HtmlInlineNode : InlineNode<MarkdownHtmlInline>
{
    private RunInline? _run;
    private string? _lastHtml;

    /// <inheritdoc />
    protected override NodeUpdateResult UpdateCore(MarkdownHtmlInline syntax, MarkdownNodeUpdateContext context)
    {
        if (string.Equals(_lastHtml, syntax.Html, StringComparison.Ordinal) && _run is not null)
        {
            _run.SourceSpan = syntax.Span;
            return NodeUpdateResult.Unchanged;
        }
        _lastHtml = syntax.Html;
        if (_run is null)
        {
            _run = new RunInline(syntax.Html) { SourceSpan = syntax.Span };
            SetInline(_run);
        }
        else
        {
            _run.Text = syntax.Html;
            _run.SourceSpan = syntax.Span;
        }
        return NodeUpdateResult.Applied;
    }
}

/// <summary>Inline node rendering footnote references (<c>[^1]</c>).</summary>
public sealed class FootnoteInlineNode : InlineNode<MarkdownFootnoteReference>
{
    private RunInline? _run;
    private int _lastIndex;

    /// <inheritdoc />
    protected override NodeUpdateResult UpdateCore(MarkdownFootnoteReference syntax, MarkdownNodeUpdateContext context)
    {
        if (_lastIndex == syntax.Index && _run is not null)
        {
            _run.SourceSpan = syntax.Span;
            return NodeUpdateResult.Unchanged;
        }
        _lastIndex = syntax.Index;
        _run = new RunInline(string.Create(CultureInfo.InvariantCulture, $"[{syntax.Index}]"))
        {
            SourceSpan = syntax.Span
        };
        _run.Classes.Add("md-footnote-ref");
        SetInline(_run);
        return NodeUpdateResult.Applied;
    }
}
