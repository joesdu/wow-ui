using WowUI.Core;
using WowUI.Layout;
using WowUI.Style;

namespace WowUI.AntDesign;

/// <summary>Orientation of an <see cref="AntDivider"/> rule.</summary>
public enum AntDividerType : byte
{
    /// <summary>Full-width horizontal divider.</summary>
    Horizontal = 0,
    /// <summary>Inline vertical divider.</summary>
    Vertical = 1
}

/// <summary>Horizontal text alignment inside an <see cref="AntDivider"/> with text.</summary>
public enum AntDividerOrientation : byte
{
    /// <summary>Centered text with equal lines on both sides.</summary>
    Center = 0,
    /// <summary>Left-aligned text with a 5% leading line.</summary>
    Left = 1,
    /// <summary>Right-aligned text with a 5% trailing line.</summary>
    Right = 2
}

/// <summary>CSS-in-C# stylesheet factory for <see cref="AntDivider"/>.</summary>
public static class AntDividerStyles
{
    public static readonly ComponentStyleKey StyleKey = ComponentStyleKey.Register("AntDivider");
    public static readonly ushort ClassDivider = CssAtomRegistry.Intern("ant-divider");
    public static readonly ushort ClassHorizontal = CssAtomRegistry.Intern("ant-divider-horizontal");
    public static readonly ushort ClassVertical = CssAtomRegistry.Intern("ant-divider-vertical");
    public static readonly ushort ClassDashed = CssAtomRegistry.Intern("ant-divider-dashed");
    public static readonly ushort ClassWithText = CssAtomRegistry.Intern("ant-divider-with-text");
    public static readonly ushort ClassWithTextLeft = CssAtomRegistry.Intern("ant-divider-with-text-left");
    public static readonly ushort ClassWithTextCenter = CssAtomRegistry.Intern("ant-divider-with-text-center");
    public static readonly ushort ClassWithTextRight = CssAtomRegistry.Intern("ant-divider-with-text-right");
    public static readonly ushort ClassPlain = CssAtomRegistry.Intern("ant-divider-plain");
    public static readonly ushort ClassLine = CssAtomRegistry.Intern("ant-divider-line");
    public static readonly ushort ClassLineGrow = CssAtomRegistry.Intern("ant-divider-line-grow");
    public static readonly ushort ClassInnerText = CssAtomRegistry.Intern("ant-divider-inner-text");
    public static readonly ushort ClassInnerTextPlain = CssAtomRegistry.Intern("ant-divider-inner-text-plain");

    public static ResolvedStyleSheet Generate(in DividerToken token)
    {
        var t = token;
        var a = t.Alias;
        var transparent = new ColorRgba(0, 0, 0, 0);
        var css = new StyleSheetBuilder(StyleKey.ScopeId);

        css.Rule(ClassDivider)
            .Color(t.TextColor)
            .FontSize(a.FontSize)
            .LineHeight(a.LineHeight);

        css.Rule(ClassDivider, ClassHorizontal)
            .Height(t.LineWidth)
            .Background(t.ColorSplit)
            .Margin(t.HorizontalMarginBlock, 0f);

        css.Rule(ClassDivider, ClassVertical)
            .Width(t.LineWidth)
            .Height(MathF.Round(a.FontSize * 0.9f, MidpointRounding.AwayFromZero))
            .Background(t.ColorSplit)
            .Margin(0f, t.VerticalMarginInline);

        // Horizontal with text becomes a transparent FlexRow container with two lines + inner text
        css.Rule(ClassDivider, ClassWithText)
            .FlexRow()
            .AlignCenter()
            .Height(CssLength.Auto)
            .Background(transparent)
            .Margin(t.HorizontalWithTextMarginBlock, 0f);

        css.Rule(ClassLine)
            .Height(t.LineWidth)
            .Background(t.ColorSplit);

        css.Rule(ClassLine, ClassLineGrow)
            .FlexGrow(1f);

        css.Rule(ClassInnerText)
            .Color(t.TextColor)
            .FontSize(t.FontSize)
            .FontWeight(t.FontWeight)
            .Padding(0f, MathF.Round(t.FontSize * t.TextPaddingInlineEm, MidpointRounding.AwayFromZero));

        css.Rule(ClassInnerText, ClassInnerTextPlain)
            .Color(a.ColorText)
            .FontSize(a.FontSize)
            .FontWeight(400)
            .Padding(0f, MathF.Round(a.FontSize * t.TextPaddingInlineEm, MidpointRounding.AwayFromZero));

        return css.Build();
    }
}

/// <summary>
/// Ant Design v5 Divider component supporting horizontal and vertical rules, dashed styling,
/// and optional horizontal inner text with <c>Left</c>/<c>Center</c>/<c>Right</c> orientation.
/// </summary>
public sealed class AntDivider : AntComponentBase
{
    private AntDividerType _type = AntDividerType.Horizontal;
    private bool _dashed;
    private string? _text;
    private AntDividerOrientation _orientation = AntDividerOrientation.Center;
    private bool _plain;
    private float? _orientationMargin;
    private DividerToken _activeToken;
    private bool _hasToken;

    private NodeId _beforeLineNode = NodeId.None;
    private NodeId _textNode = NodeId.None;
    private NodeId _afterLineNode = NodeId.None;

    /// <summary>Horizontal or vertical divider orientation.</summary>
    public AntDividerType Type
    {
        get => _type;
        set { if (_type == value) return; _type = value; SyncAll(); }
    }

    /// <summary>Marks the divider line as dashed.</summary>
    public bool Dashed
    {
        get => _dashed;
        set { if (_dashed == value) return; _dashed = value; SyncAll(); }
    }

    /// <summary>Optional embedded heading/label text (rendered on horizontal dividers).</summary>
    public string? Text
    {
        get => _text;
        set
        {
            if (string.Equals(_text, value, StringComparison.Ordinal)) return;
            _text = value;
            SyncAll();
        }
    }

    /// <summary>Text placement (<c>Center</c>, <c>Left</c>, or <c>Right</c>) when <see cref="Text"/> is set.</summary>
    public AntDividerOrientation Orientation
    {
        get => _orientation;
        set { if (_orientation == value) return; _orientation = value; SyncAll(); }
    }

    /// <summary>Uses regular body typography instead of heading style for embedded <see cref="Text"/>.</summary>
    public bool Plain
    {
        get => _plain;
        set { if (_plain == value) return; _plain = value; SyncAll(); }
    }

    /// <summary>Optional fixed pixel margin for <c>Left</c>/<c>Right</c> text orientation (defaults to 5%).</summary>
    public float? OrientationMargin
    {
        get => _orientationMargin;
        set { if (_orientationMargin == value) return; _orientationMargin = value; SyncAll(); }
    }

    /// <summary>Leading line node when rendering a horizontal divider with <see cref="Text"/>.</summary>
    public NodeId BeforeLineNode => _beforeLineNode;

    /// <summary>Inner label node when rendering a horizontal divider with <see cref="Text"/>.</summary>
    public NodeId TextNode => _textNode;

    /// <summary>Trailing line node when rendering a horizontal divider with <see cref="Text"/>.</summary>
    public NodeId AfterLineNode => _afterLineNode;

    private bool HasHorizontalText => _type == AntDividerType.Horizontal && !string.IsNullOrEmpty(_text);

    /// <summary>Applies an explicit <see cref="DividerToken"/> (e.g. from <see cref="DividerTokenPatch"/>).</summary>
    public void ApplyTheme(
        NodeArena arena,
        in ResolvedTheme theme,
        in DividerToken token,
        StyleSheetCache cache,
        uint componentTokenHash = 0u)
    {
        ArgumentNullException.ThrowIfNull(arena);
        ArgumentNullException.ThrowIfNull(cache);
        if (RootNode.IsNone || !arena.IsAlive(RootNode)) return;

        RecordTheme(in theme);
        _activeToken = token;
        _hasToken = true;

        var handle = cache.GetOrCreate(in theme, AntDividerStyles.StyleKey, in token, componentTokenHash, AntDividerStyles.Generate);
        if (cache.TryGetSheet(handle, out var sheet) && sheet is not null)
        {
            ActiveStyleSheet = sheet;
            StyleResolver.RegisterScopedStyleSheet(arena, sheet);
        }

        SyncStructureAndLayout(arena, RootNode, in token);
        StyleResolver.ResolveTree(arena, RootNode);
    }

    protected override NodeId Build(ref ComponentMountContext ctx, ref DisposableBag disposables)
    {
        var arena = ctx.Arena;
        AttachArena(arena);

        var node = ctx.CreateElement(ElementTag.Div, "ant-divider");
        StyleResolver.SetNodeScope(arena, node, AntDividerStyles.StyleKey.ScopeId);
        arena.ToggleClass(node, AntDividerStyles.ClassDivider, true);

        var token = GetEffectiveToken();
        SyncStructureAndLayout(arena, node, in token);

        BindConfigThemeIfPresent(arena, node, ref disposables);
        return node;
    }

    protected override void RegisterOwnStyleSheet(
        NodeArena arena,
        in ResolvedTheme theme,
        StyleSheetCache cache,
        ConfigProvider? config)
    {
        var patch = config?.ComponentOverrides.Divider ?? default;
        var token = DividerToken.FromAlias(theme.Alias, in patch);
        _activeToken = token;
        _hasToken = true;

        var handle = cache.GetOrCreate(in theme, AntDividerStyles.StyleKey, in token, patch.GetHash(), AntDividerStyles.Generate);
        if (cache.TryGetSheet(handle, out var sheet) && sheet is not null)
        {
            ActiveStyleSheet = sheet;
            StyleResolver.RegisterScopedStyleSheet(arena, sheet);
        }

        if (!RootNode.IsNone && arena.IsAlive(RootNode))
        {
            SyncStructureAndLayout(arena, RootNode, in token);
        }
    }

    protected override void OnUnmounting()
    {
        _beforeLineNode = NodeId.None;
        _textNode = NodeId.None;
        _afterLineNode = NodeId.None;
        base.OnUnmounting();
    }

    private DividerToken GetEffectiveToken()
        => _hasToken ? _activeToken : DividerToken.FromAlias(CurrentTheme.Alias);

    private void SyncAll()
    {
        if (!IsMountedAlive || MountedArena is null) return;
        var token = GetEffectiveToken();
        SyncStructureAndLayout(MountedArena, RootNode, in token);
        StyleResolver.ResolveTree(MountedArena, RootNode);
    }

    private void SyncStructureAndLayout(NodeArena arena, NodeId root, in DividerToken token)
    {
        var withText = HasHorizontalText;
        var borderStyle = _dashed ? "dashed" : "solid";

        arena.ToggleClass(root, AntDividerStyles.ClassHorizontal, _type == AntDividerType.Horizontal);
        arena.ToggleClass(root, AntDividerStyles.ClassVertical, _type == AntDividerType.Vertical);
        arena.ToggleClass(root, AntDividerStyles.ClassDashed, _dashed);
        arena.ToggleClass(root, AntDividerStyles.ClassWithText, withText);
        arena.ToggleClass(root, AntDividerStyles.ClassWithTextLeft, withText && _orientation == AntDividerOrientation.Left);
        arena.ToggleClass(root, AntDividerStyles.ClassWithTextCenter, withText && _orientation == AntDividerOrientation.Center);
        arena.ToggleClass(root, AntDividerStyles.ClassWithTextRight, withText && _orientation == AntDividerOrientation.Right);
        arena.ToggleClass(root, AntDividerStyles.ClassPlain, withText && _plain);

        StyleResolver.SetDataAttribute(arena, root, "data-border-style", borderStyle);
        StyleResolver.SetDataAttribute(arena, root, "data-dashed", _dashed ? "true" : null);

        var table = LayoutStyleTable.For(arena);
        ref var rootExt = ref table.GetMut(arena, root);
        if (_type == AntDividerType.Horizontal)
        {
            rootExt.Width = LayoutLength.Percent(100f);
            rootExt.AlignSelf = AlignSelf.Auto;
            if (withText)
            {
                rootExt.HasFlexDirection = true;
                rootExt.FlexDirection = FlexDirection.Row;
                rootExt.HasAlignItems = true;
                rootExt.AlignItems = AlignItems.Center;
            }
            else
            {
                rootExt.HasFlexDirection = false;
                rootExt.HasAlignItems = false;
            }
        }
        else
        {
            rootExt.Width = LayoutLength.Auto;
            rootExt.AlignSelf = AlignSelf.Center;
            rootExt.HasFlexDirection = false;
            rootExt.HasAlignItems = false;
        }

        if (!withText)
        {
            DestroyTextChildren(arena);
            return;
        }

        EnsureTextChildren(arena, root);
        arena.SetText(_textNode, _text);
        arena.ToggleClass(_textNode, AntDividerStyles.ClassInnerTextPlain, _plain);

        arena.ToggleClass(_beforeLineNode, AntDividerStyles.ClassDashed, _dashed);
        arena.ToggleClass(_afterLineNode, AntDividerStyles.ClassDashed, _dashed);
        StyleResolver.SetDataAttribute(arena, _beforeLineNode, "data-border-style", borderStyle);
        StyleResolver.SetDataAttribute(arena, _afterLineNode, "data-border-style", borderStyle);

        var fixedLength = _orientationMargin.HasValue
            ? LayoutLength.Px(MathF.Max(0f, _orientationMargin.Value))
            : LayoutLength.Percent(token.OrientationMarginPercent * 100f);

        ref var beforeExt = ref table.GetMut(arena, _beforeLineNode);
        ref var afterExt = ref table.GetMut(arena, _afterLineNode);

        switch (_orientation)
        {
            case AntDividerOrientation.Left:
                arena.ToggleClass(_beforeLineNode, AntDividerStyles.ClassLineGrow, false);
                arena.ToggleClass(_afterLineNode, AntDividerStyles.ClassLineGrow, true);
                beforeExt.Width = fixedLength;
                beforeExt.HasFlexShrink = true;
                beforeExt.FlexShrink = 0f;
                afterExt.Width = LayoutLength.Auto;
                afterExt.HasFlexShrink = false;
                break;

            case AntDividerOrientation.Right:
                arena.ToggleClass(_beforeLineNode, AntDividerStyles.ClassLineGrow, true);
                arena.ToggleClass(_afterLineNode, AntDividerStyles.ClassLineGrow, false);
                beforeExt.Width = LayoutLength.Auto;
                beforeExt.HasFlexShrink = false;
                afterExt.Width = fixedLength;
                afterExt.HasFlexShrink = true;
                afterExt.FlexShrink = 0f;
                break;

            default:
                arena.ToggleClass(_beforeLineNode, AntDividerStyles.ClassLineGrow, true);
                arena.ToggleClass(_afterLineNode, AntDividerStyles.ClassLineGrow, true);
                beforeExt.Width = LayoutLength.Auto;
                beforeExt.HasFlexShrink = false;
                afterExt.Width = LayoutLength.Auto;
                afterExt.HasFlexShrink = false;
                break;
        }
    }

    private void EnsureTextChildren(NodeArena arena, NodeId root)
    {
        if (!_beforeLineNode.IsNone && arena.IsAlive(_beforeLineNode)
            && !_textNode.IsNone && arena.IsAlive(_textNode)
            && !_afterLineNode.IsNone && arena.IsAlive(_afterLineNode))
        {
            return;
        }

        DestroyTextChildren(arena);

        _beforeLineNode = arena.CreateNode(ElementTag.Div, "ant-divider-line-before");
        StyleResolver.SetNodeScope(arena, _beforeLineNode, AntDividerStyles.StyleKey.ScopeId);
        arena.ToggleClass(_beforeLineNode, AntDividerStyles.ClassLine, true);
        arena.AppendChild(root, _beforeLineNode);

        _textNode = arena.CreateNode(ElementTag.Text, "ant-divider-inner-text");
        StyleResolver.SetNodeScope(arena, _textNode, AntDividerStyles.StyleKey.ScopeId);
        arena.ToggleClass(_textNode, AntDividerStyles.ClassInnerText, true);
        arena.AppendChild(root, _textNode);

        _afterLineNode = arena.CreateNode(ElementTag.Div, "ant-divider-line-after");
        StyleResolver.SetNodeScope(arena, _afterLineNode, AntDividerStyles.StyleKey.ScopeId);
        arena.ToggleClass(_afterLineNode, AntDividerStyles.ClassLine, true);
        arena.AppendChild(root, _afterLineNode);
    }

    private void DestroyTextChildren(NodeArena arena)
    {
        if (!_beforeLineNode.IsNone && arena.IsAlive(_beforeLineNode)) arena.DestroySubtree(_beforeLineNode);
        if (!_textNode.IsNone && arena.IsAlive(_textNode)) arena.DestroySubtree(_textNode);
        if (!_afterLineNode.IsNone && arena.IsAlive(_afterLineNode)) arena.DestroySubtree(_afterLineNode);
        _beforeLineNode = NodeId.None;
        _textNode = NodeId.None;
        _afterLineNode = NodeId.None;
    }
}
