using System.Globalization;
using WowUI.Core;
using WowUI.Layout;
using WowUI.Rendering.Abstractions;
using WowUI.Style;

namespace WowUI.AntDesign;

/// <summary>Semantic text tone for Ant Design Typography components.</summary>
public enum AntTypographyType : byte
{
    /// <summary>Default primary text color.</summary>
    Default = 0,
    /// <summary>Secondary / muted description text color.</summary>
    Secondary = 1,
    /// <summary>Success green semantic text color.</summary>
    Success = 2,
    /// <summary>Warning amber semantic text color.</summary>
    Warning = 3,
    /// <summary>Danger / error red semantic text color.</summary>
    Danger = 4
}

/// <summary>
/// Shared CSS-in-C# stylesheet factory for Ant Design Typography (<see cref="AntTitle"/>, <see cref="AntText"/>, <see cref="AntParagraph"/>).
/// </summary>
public static class AntTypographyStyles
{
    public static readonly ComponentStyleKey StyleKey = ComponentStyleKey.Register("AntTypography");
    public static readonly ushort ClassTypography = CssAtomRegistry.Intern("ant-typography");
    public static readonly ushort ClassTitle = CssAtomRegistry.Intern("ant-typography-title");
    public static readonly ushort ClassH1 = CssAtomRegistry.Intern("ant-typography-h1");
    public static readonly ushort ClassH2 = CssAtomRegistry.Intern("ant-typography-h2");
    public static readonly ushort ClassH3 = CssAtomRegistry.Intern("ant-typography-h3");
    public static readonly ushort ClassH4 = CssAtomRegistry.Intern("ant-typography-h4");
    public static readonly ushort ClassH5 = CssAtomRegistry.Intern("ant-typography-h5");
    public static readonly ushort ClassText = CssAtomRegistry.Intern("ant-typography-text");
    public static readonly ushort ClassParagraph = CssAtomRegistry.Intern("ant-typography-paragraph");
    public static readonly ushort ClassSecondary = CssAtomRegistry.Intern("ant-typography-secondary");
    public static readonly ushort ClassSuccess = CssAtomRegistry.Intern("ant-typography-success");
    public static readonly ushort ClassWarning = CssAtomRegistry.Intern("ant-typography-warning");
    public static readonly ushort ClassDanger = CssAtomRegistry.Intern("ant-typography-danger");
    public static readonly ushort ClassStrong = CssAtomRegistry.Intern("ant-typography-strong");
    public static readonly ushort ClassItalic = CssAtomRegistry.Intern("ant-typography-italic");
    public static readonly ushort ClassUnderline = CssAtomRegistry.Intern("ant-typography-underline");
    public static readonly ushort ClassDelete = CssAtomRegistry.Intern("ant-typography-delete");
    public static readonly ushort ClassCode = CssAtomRegistry.Intern("ant-typography-code");
    public static readonly ushort ClassDisabled = CssAtomRegistry.Intern("ant-typography-disabled");
    public static readonly ushort ClassEllipsis = CssAtomRegistry.Intern("ant-typography-ellipsis");

    public static ResolvedStyleSheet Generate(in TypographyToken token)
    {
        var t = token;
        var a = t.Alias;
        var css = new StyleSheetBuilder(StyleKey.ScopeId);

        css.Rule(ClassTypography)
            .Color(t.TextColor)
            .FontSize(a.FontSize)
            .FontWeight(400)
            .LineHeight(a.LineHeight);

        // AntD v5 Heading Levels 1..5
        css.Rule(ClassTypography, ClassTitle)
            .Color(t.TitleColor)
            .FontWeight(t.TitleFontWeight);

        css.Rule(ClassTypography, ClassH1)
            .FontSize(a.FontSizeHeading1)
            .LineHeight(a.LineHeightHeading1)
            .FontWeight(t.TitleFontWeight)
            .Margin(new CssEdgeInsets(
                CssLength.Px(0f),
                CssLength.Px(0f),
                CssLength.Px(a.FontSizeHeading1 * t.TitleMarginBottomEm),
                CssLength.Px(0f)));

        css.Rule(ClassTypography, ClassH2)
            .FontSize(a.FontSizeHeading2)
            .LineHeight(a.LineHeightHeading2)
            .FontWeight(t.TitleFontWeight)
            .Margin(new CssEdgeInsets(
                CssLength.Px(0f),
                CssLength.Px(0f),
                CssLength.Px(a.FontSizeHeading2 * t.TitleMarginBottomEm),
                CssLength.Px(0f)));

        css.Rule(ClassTypography, ClassH3)
            .FontSize(a.FontSizeHeading3)
            .LineHeight(a.LineHeightHeading3)
            .FontWeight(t.TitleFontWeight)
            .Margin(new CssEdgeInsets(
                CssLength.Px(0f),
                CssLength.Px(0f),
                CssLength.Px(a.FontSizeHeading3 * t.TitleMarginBottomEm),
                CssLength.Px(0f)));

        css.Rule(ClassTypography, ClassH4)
            .FontSize(a.FontSizeHeading4)
            .LineHeight(a.LineHeightHeading4)
            .FontWeight(t.TitleFontWeight)
            .Margin(new CssEdgeInsets(
                CssLength.Px(0f),
                CssLength.Px(0f),
                CssLength.Px(a.FontSizeHeading4 * t.TitleMarginBottomEm),
                CssLength.Px(0f)));

        css.Rule(ClassTypography, ClassH5)
            .FontSize(a.FontSizeHeading5)
            .LineHeight(a.LineHeightHeading5)
            .FontWeight(t.TitleFontWeight)
            .Margin(new CssEdgeInsets(
                CssLength.Px(0f),
                CssLength.Px(0f),
                CssLength.Px(a.FontSizeHeading5 * t.TitleMarginBottomEm),
                CssLength.Px(0f)));

        // Paragraph spacing
        css.Rule(ClassTypography, ClassParagraph)
            .Margin(new CssEdgeInsets(
                CssLength.Px(0f),
                CssLength.Px(0f),
                CssLength.Px(t.ParagraphMarginBottom),
                CssLength.Px(0f)));

        // Inline modifiers
        css.Rule(ClassTypography, ClassStrong)
            .FontWeight(a.FontWeightStrong);

        css.Rule(ClassTypography, ClassCode)
            .Background(t.CodeBg)
            .Border(a.LineWidth, t.CodeBorderColor)
            .BorderRadius(t.CodeBorderRadius)
            .Padding(2f, 6f)
            .FontSize(MathF.Round(a.FontSize * 0.85f, MidpointRounding.AwayFromZero));

        // Semantic tones
        css.Rule(ClassTypography, ClassSecondary)
            .Color(t.SecondaryColor);

        css.Rule(ClassTypography, ClassSuccess)
            .Color(t.SuccessColor);

        css.Rule(ClassTypography, ClassWarning)
            .Color(t.WarningColor);

        css.Rule(ClassTypography, ClassDanger)
            .Color(t.DangerColor);

        // Disabled wins over semantic tones (placed after and with state flag)
        css.Rule(ClassTypography, ClassDisabled)
            .Color(t.DisabledColor);

        css.Rule(ClassTypography, state: ElementStateFlags.Disabled)
            .Color(t.DisabledColor);

        return css.Build();
    }
}

/// <summary>Convenience factory helpers mirroring Ant Design <c>Typography.Title</c> / <c>Text</c> / <c>Paragraph</c>.</summary>
public static class AntTypography
{
    /// <summary>Creates an <see cref="AntTitle"/> with the specified heading level (1..5).</summary>
    public static AntTitle Title(string text, int level = 1, AntTypographyType type = AntTypographyType.Default) => new()
    {
        Text = text,
        Level = level,
        Type = type
    };

    /// <summary>Creates an <see cref="AntText"/> with optional tone and inline formatting flags.</summary>
    public static AntText Text(
        string text,
        AntTypographyType type = AntTypographyType.Default,
        bool strong = false,
        bool italic = false,
        bool underline = false,
        bool delete = false,
        bool code = false,
        bool disabled = false) => new()
    {
        Text = text,
        Type = type,
        Strong = strong,
        Italic = italic,
        Underline = underline,
        Delete = delete,
        Code = code,
        Disabled = disabled
    };

    /// <summary>Creates an <see cref="AntParagraph"/> with optional ellipsis truncation and line clamping.</summary>
    public static AntParagraph Paragraph(string text, bool ellipsis = false, uint maxLines = 0u) => new()
    {
        Text = text,
        Ellipsis = ellipsis,
        MaxLines = maxLines
    };
}

/// <summary>
/// Ant Design v5 <c>Typography.Title</c> heading component supporting levels 1..5 aligned with
/// <c>FontSizeHeading1..5</c> and <c>LineHeightHeading1..5</c>.
/// </summary>
public sealed class AntTitle : AntComponentBase
{
    private int _level = 1;
    private string _text = string.Empty;
    private AntTypographyType _type;
    private bool _italic;
    private bool _underline;
    private bool _delete;
    private bool _disabled;
    private bool _ellipsis;
    private uint _maxLines;
    private TypographyToken _activeToken;
    private bool _hasToken;

    /// <summary>Heading level from 1 (largest, 38px) through 5 (16px).</summary>
    public int Level
    {
        get => _level;
        set
        {
            if (value is < 1 or > 5)
            {
                throw new ArgumentOutOfRangeException(nameof(value), value, "AntTitle.Level must be between 1 and 5.");
            }
            if (_level == value) return;
            _level = value;
            SyncProps();
        }
    }

    /// <summary>Heading text content.</summary>
    public string Text
    {
        get => _text;
        set
        {
            var next = value ?? string.Empty;
            if (string.Equals(_text, next, StringComparison.Ordinal)) return;
            _text = next;
            if (IsMountedAlive && MountedArena is not null)
            {
                MountedArena.SetText(RootNode, _text);
            }
        }
    }

    /// <summary>Semantic tone override.</summary>
    public AntTypographyType Type
    {
        get => _type;
        set { if (_type == value) return; _type = value; SyncProps(); }
    }

    /// <summary>Applies italic slant via rich paragraph typography.</summary>
    public bool Italic { get => _italic; set { if (_italic == value) return; _italic = value; SyncProps(); } }

    /// <summary>Applies underline decoration via rich paragraph typography.</summary>
    public bool Underline { get => _underline; set { if (_underline == value) return; _underline = value; SyncProps(); } }

    /// <summary>Applies strikethrough decoration via rich paragraph typography.</summary>
    public bool Delete { get => _delete; set { if (_delete == value) return; _delete = value; SyncProps(); } }

    /// <summary>Applies disabled muted text color.</summary>
    public bool Disabled { get => _disabled; set { if (_disabled == value) return; _disabled = value; SyncProps(); } }

    /// <summary>Enables ellipsis truncation when text overflows <see cref="EffectiveMaxLines"/>.</summary>
    public bool Ellipsis { get => _ellipsis; set { if (_ellipsis == value) return; _ellipsis = value; SyncProps(); } }

    /// <summary>Maximum rendered line count (defaults to 1 when <see cref="Ellipsis"/> is true and <c>MaxLines == 0</c>).</summary>
    public uint MaxLines { get => _maxLines; set { if (_maxLines == value) return; _maxLines = value; SyncProps(); } }

    /// <summary>Optional <see cref="RenderFramePipeline"/> receiving rich <see cref="TextParagraphStyle"/> metadata.</summary>
    public RenderFramePipeline? Pipeline { get; set; }

    /// <summary>Effective line cap taking <see cref="Ellipsis"/> into account.</summary>
    public uint EffectiveMaxLines => _maxLines > 0u ? _maxLines : (_ellipsis ? 1u : 0u);

    /// <summary>Builds the rich <see cref="TextParagraphStyle"/> representing this heading's typography and decorations.</summary>
    public TextParagraphStyle BuildParagraphStyle(in TypographyToken token)
    {
        var a = token.Alias;
        var lineHeight = _level switch
        {
            1 => a.LineHeightHeading1,
            2 => a.LineHeightHeading2,
            3 => a.LineHeightHeading3,
            4 => a.LineHeightHeading4,
            _ => a.LineHeightHeading5
        };

        var decorations = TextDecorations.None;
        if (_underline) decorations |= TextDecorations.Underline;
        if (_delete) decorations |= TextDecorations.LineThrough;

        return new TextParagraphStyle
        {
            FontWeight = token.TitleFontWeight,
            FontStyle = _italic ? TextFontStyle.Italic : TextFontStyle.Normal,
            LineHeight = lineHeight,
            Decorations = decorations,
            MaxLines = EffectiveMaxLines,
            Ellipsis = _ellipsis ? "..." : null
        };
    }

    /// <summary>Applies this title's <see cref="TextParagraphStyle"/> to <paramref name="pipeline"/>.</summary>
    public void ApplyParagraphStyle(RenderFramePipeline pipeline)
    {
        ArgumentNullException.ThrowIfNull(pipeline);
        if (RootNode.IsNone) return;
        var token = GetEffectiveToken();
        pipeline.SetNodeTextStyle(RootNode, BuildParagraphStyle(in token));
    }

    /// <summary>Applies an explicit <see cref="TypographyToken"/> (e.g. from <see cref="TypographyTokenPatch"/>).</summary>
    public void ApplyTheme(
        NodeArena arena,
        in ResolvedTheme theme,
        in TypographyToken token,
        StyleSheetCache cache,
        uint componentTokenHash = 0u)
    {
        ArgumentNullException.ThrowIfNull(arena);
        ArgumentNullException.ThrowIfNull(cache);
        if (RootNode.IsNone || !arena.IsAlive(RootNode)) return;

        RecordTheme(in theme);
        _activeToken = token;
        _hasToken = true;
        var handle = cache.GetOrCreate(in theme, AntTypographyStyles.StyleKey, in token, componentTokenHash, AntTypographyStyles.Generate);
        if (cache.TryGetSheet(handle, out var sheet) && sheet is not null)
        {
            ActiveStyleSheet = sheet;
            StyleResolver.RegisterScopedStyleSheet(arena, sheet);
            StyleResolver.ResolveTree(arena, RootNode);
        }
        Pipeline?.SetNodeTextStyle(RootNode, BuildParagraphStyle(in token));
    }

    protected override NodeId Build(ref ComponentMountContext ctx, ref DisposableBag disposables)
    {
        var arena = ctx.Arena;
        AttachArena(arena);

        var node = ctx.CreateElement(ElementTag.Text, "ant-typography-title");
        StyleResolver.SetNodeScope(arena, node, AntTypographyStyles.StyleKey.ScopeId);
        arena.ToggleClass(node, AntTypographyStyles.ClassTypography, true);
        arena.ToggleClass(node, AntTypographyStyles.ClassTitle, true);
        arena.SetText(node, _text);

        ApplyProps(arena, node);
        BindConfigThemeIfPresent(arena, node, ref disposables);
        return node;
    }

    protected override void RegisterOwnStyleSheet(
        NodeArena arena,
        in ResolvedTheme theme,
        StyleSheetCache cache,
        ConfigProvider? config)
    {
        var patch = config?.ComponentOverrides.Typography ?? default;
        var token = TypographyToken.FromAlias(theme.Alias, in patch);
        _activeToken = token;
        _hasToken = true;
        var handle = cache.GetOrCreate(in theme, AntTypographyStyles.StyleKey, in token, patch.GetHash(), AntTypographyStyles.Generate);
        if (cache.TryGetSheet(handle, out var sheet) && sheet is not null)
        {
            ActiveStyleSheet = sheet;
            StyleResolver.RegisterScopedStyleSheet(arena, sheet);
        }
        Pipeline?.SetNodeTextStyle(RootNode, BuildParagraphStyle(in token));
    }

    private TypographyToken GetEffectiveToken()
        => _hasToken
            ? _activeToken
            : (Config is not null ? Config.ResolveTypographyToken() : TypographyToken.FromAlias(CurrentTheme.Alias));

    private void SyncProps()
    {
        if (!IsMountedAlive || MountedArena is null) return;
        ApplyProps(MountedArena, RootNode);
        StyleResolver.ResolveNode(MountedArena, RootNode);
        if (Pipeline is not null)
        {
            ApplyParagraphStyle(Pipeline);
        }
    }

    private void ApplyProps(NodeArena arena, NodeId node)
    {
        arena.ToggleClass(node, AntTypographyStyles.ClassH1, _level == 1);
        arena.ToggleClass(node, AntTypographyStyles.ClassH2, _level == 2);
        arena.ToggleClass(node, AntTypographyStyles.ClassH3, _level == 3);
        arena.ToggleClass(node, AntTypographyStyles.ClassH4, _level == 4);
        arena.ToggleClass(node, AntTypographyStyles.ClassH5, _level == 5);

        arena.ToggleClass(node, AntTypographyStyles.ClassSecondary, _type == AntTypographyType.Secondary);
        arena.ToggleClass(node, AntTypographyStyles.ClassSuccess, _type == AntTypographyType.Success);
        arena.ToggleClass(node, AntTypographyStyles.ClassWarning, _type == AntTypographyType.Warning);
        arena.ToggleClass(node, AntTypographyStyles.ClassDanger, _type == AntTypographyType.Danger);

        arena.ToggleClass(node, AntTypographyStyles.ClassItalic, _italic);
        arena.ToggleClass(node, AntTypographyStyles.ClassUnderline, _underline);
        arena.ToggleClass(node, AntTypographyStyles.ClassDelete, _delete);
        arena.ToggleClass(node, AntTypographyStyles.ClassDisabled, _disabled);
        arena.ToggleClass(node, AntTypographyStyles.ClassEllipsis, _ellipsis);
        arena.SetStateFlag(node, ElementStateFlags.Disabled, _disabled);

        StyleResolver.SetDataAttribute(arena, node, "data-level", _level.ToString(CultureInfo.InvariantCulture));
        StyleResolver.SetDataAttribute(arena, node, "data-italic", _italic ? "true" : null);
        StyleResolver.SetDataAttribute(arena, node, "data-underline", _underline ? "true" : null);
        StyleResolver.SetDataAttribute(arena, node, "data-delete", _delete ? "true" : null);
        StyleResolver.SetDataAttribute(arena, node, "data-ellipsis", _ellipsis ? "true" : null);

        var table = LayoutStyleTable.For(arena);
        ref var ext = ref table.GetMut(arena, node);
        ext.SetOverflow(_ellipsis || EffectiveMaxLines > 0u ? OverflowMode.Hidden : OverflowMode.Visible);
    }
}

/// <summary>
/// Ant Design v5 <c>Typography.Text</c> inline text component supporting semantic tones
/// (<c>Secondary</c>/<c>Success</c>/<c>Warning</c>/<c>Danger</c>), <c>Strong</c>, <c>Italic</c>,
/// <c>Underline</c>, <c>Delete</c>, <c>Code</c>, and <c>Disabled</c>.
/// </summary>
public sealed class AntText : AntComponentBase
{
    private string _text = string.Empty;
    private AntTypographyType _type;
    private bool _strong;
    private bool _italic;
    private bool _underline;
    private bool _delete;
    private bool _code;
    private bool _disabled;
    private TypographyToken _activeToken;
    private bool _hasToken;

    /// <summary>Text content.</summary>
    public string Text
    {
        get => _text;
        set
        {
            var next = value ?? string.Empty;
            if (string.Equals(_text, next, StringComparison.Ordinal)) return;
            _text = next;
            if (IsMountedAlive && MountedArena is not null)
            {
                MountedArena.SetText(RootNode, _text);
            }
        }
    }

    /// <summary>Semantic tone (<c>Default</c>/<c>Secondary</c>/<c>Success</c>/<c>Warning</c>/<c>Danger</c>).</summary>
    public AntTypographyType Type { get => _type; set { if (_type == value) return; _type = value; SyncProps(); } }

    /// <summary>Bold emphasis (<c>FontWeightStrong = 600</c>).</summary>
    public bool Strong { get => _strong; set { if (_strong == value) return; _strong = value; SyncProps(); } }

    /// <summary>Italic slant.</summary>
    public bool Italic { get => _italic; set { if (_italic == value) return; _italic = value; SyncProps(); } }

    /// <summary>Underline decoration.</summary>
    public bool Underline { get => _underline; set { if (_underline == value) return; _underline = value; SyncProps(); } }

    /// <summary>Strikethrough (<c>LineThrough</c>) decoration.</summary>
    public bool Delete { get => _delete; set { if (_delete == value) return; _delete = value; SyncProps(); } }

    /// <summary>Inline code badge styling (background fill, border, radius, padding, 85% font size).</summary>
    public bool Code { get => _code; set { if (_code == value) return; _code = value; SyncProps(); } }

    /// <summary>Disabled text appearance.</summary>
    public bool Disabled { get => _disabled; set { if (_disabled == value) return; _disabled = value; SyncProps(); } }

    /// <summary>Optional <see cref="RenderFramePipeline"/> receiving rich <see cref="TextParagraphStyle"/> metadata.</summary>
    public RenderFramePipeline? Pipeline { get; set; }

    /// <summary>Builds the rich <see cref="TextParagraphStyle"/> representing this text's weight, slant, and decorations.</summary>
    public TextParagraphStyle BuildParagraphStyle(in TypographyToken token)
    {
        var decorations = TextDecorations.None;
        if (_underline) decorations |= TextDecorations.Underline;
        if (_delete) decorations |= TextDecorations.LineThrough;

        return new TextParagraphStyle
        {
            FontWeight = _strong ? token.Alias.FontWeightStrong : 400,
            FontStyle = _italic ? TextFontStyle.Italic : TextFontStyle.Normal,
            LineHeight = token.Alias.LineHeight,
            Decorations = decorations
        };
    }

    /// <summary>Applies this text's rich <see cref="TextParagraphStyle"/> to <paramref name="pipeline"/>.</summary>
    public void ApplyParagraphStyle(RenderFramePipeline pipeline)
    {
        ArgumentNullException.ThrowIfNull(pipeline);
        if (RootNode.IsNone) return;
        var token = GetEffectiveToken();
        pipeline.SetNodeTextStyle(RootNode, BuildParagraphStyle(in token));
    }

    /// <summary>Applies an explicit <see cref="TypographyToken"/> (e.g. from <see cref="TypographyTokenPatch"/>).</summary>
    public void ApplyTheme(
        NodeArena arena,
        in ResolvedTheme theme,
        in TypographyToken token,
        StyleSheetCache cache,
        uint componentTokenHash = 0u)
    {
        ArgumentNullException.ThrowIfNull(arena);
        ArgumentNullException.ThrowIfNull(cache);
        if (RootNode.IsNone || !arena.IsAlive(RootNode)) return;

        RecordTheme(in theme);
        _activeToken = token;
        _hasToken = true;
        var handle = cache.GetOrCreate(in theme, AntTypographyStyles.StyleKey, in token, componentTokenHash, AntTypographyStyles.Generate);
        if (cache.TryGetSheet(handle, out var sheet) && sheet is not null)
        {
            ActiveStyleSheet = sheet;
            StyleResolver.RegisterScopedStyleSheet(arena, sheet);
            StyleResolver.ResolveTree(arena, RootNode);
        }
        Pipeline?.SetNodeTextStyle(RootNode, BuildParagraphStyle(in token));
    }

    protected override NodeId Build(ref ComponentMountContext ctx, ref DisposableBag disposables)
    {
        var arena = ctx.Arena;
        AttachArena(arena);

        var node = ctx.CreateElement(ElementTag.Text, "ant-typography-text");
        StyleResolver.SetNodeScope(arena, node, AntTypographyStyles.StyleKey.ScopeId);
        arena.ToggleClass(node, AntTypographyStyles.ClassTypography, true);
        arena.ToggleClass(node, AntTypographyStyles.ClassText, true);
        arena.SetText(node, _text);

        ApplyProps(arena, node);
        BindConfigThemeIfPresent(arena, node, ref disposables);
        return node;
    }

    protected override void RegisterOwnStyleSheet(
        NodeArena arena,
        in ResolvedTheme theme,
        StyleSheetCache cache,
        ConfigProvider? config)
    {
        var patch = config?.ComponentOverrides.Typography ?? default;
        var token = TypographyToken.FromAlias(theme.Alias, in patch);
        _activeToken = token;
        _hasToken = true;
        var handle = cache.GetOrCreate(in theme, AntTypographyStyles.StyleKey, in token, patch.GetHash(), AntTypographyStyles.Generate);
        if (cache.TryGetSheet(handle, out var sheet) && sheet is not null)
        {
            ActiveStyleSheet = sheet;
            StyleResolver.RegisterScopedStyleSheet(arena, sheet);
        }
        Pipeline?.SetNodeTextStyle(RootNode, BuildParagraphStyle(in token));
    }

    private TypographyToken GetEffectiveToken()
        => _hasToken
            ? _activeToken
            : (Config is not null ? Config.ResolveTypographyToken() : TypographyToken.FromAlias(CurrentTheme.Alias));

    private void SyncProps()
    {
        if (!IsMountedAlive || MountedArena is null) return;
        ApplyProps(MountedArena, RootNode);
        StyleResolver.ResolveNode(MountedArena, RootNode);
        if (Pipeline is not null)
        {
            ApplyParagraphStyle(Pipeline);
        }
    }

    private void ApplyProps(NodeArena arena, NodeId node)
    {
        arena.ToggleClass(node, AntTypographyStyles.ClassSecondary, _type == AntTypographyType.Secondary);
        arena.ToggleClass(node, AntTypographyStyles.ClassSuccess, _type == AntTypographyType.Success);
        arena.ToggleClass(node, AntTypographyStyles.ClassWarning, _type == AntTypographyType.Warning);
        arena.ToggleClass(node, AntTypographyStyles.ClassDanger, _type == AntTypographyType.Danger);
        arena.ToggleClass(node, AntTypographyStyles.ClassStrong, _strong);
        arena.ToggleClass(node, AntTypographyStyles.ClassItalic, _italic);
        arena.ToggleClass(node, AntTypographyStyles.ClassUnderline, _underline);
        arena.ToggleClass(node, AntTypographyStyles.ClassDelete, _delete);
        arena.ToggleClass(node, AntTypographyStyles.ClassCode, _code);
        arena.ToggleClass(node, AntTypographyStyles.ClassDisabled, _disabled);
        arena.SetStateFlag(node, ElementStateFlags.Disabled, _disabled);

        StyleResolver.SetDataAttribute(arena, node, "data-italic", _italic ? "true" : null);
        StyleResolver.SetDataAttribute(arena, node, "data-underline", _underline ? "true" : null);
        StyleResolver.SetDataAttribute(arena, node, "data-delete", _delete ? "true" : null);
        StyleResolver.SetDataAttribute(arena, node, "data-code", _code ? "true" : null);
    }
}

/// <summary>
/// Ant Design v5 <c>Typography.Paragraph</c> block text component supporting paragraph bottom margin,
/// semantic tones, text decorations, <see cref="Ellipsis"/>, and <see cref="MaxLines"/> line clamping.
/// </summary>
public sealed class AntParagraph : AntComponentBase
{
    private string _text = string.Empty;
    private AntTypographyType _type;
    private bool _strong;
    private bool _italic;
    private bool _underline;
    private bool _delete;
    private bool _code;
    private bool _disabled;
    private bool _ellipsis;
    private uint _maxLines;
    private TypographyToken _activeToken;
    private bool _hasToken;
    private string _ellipsisSymbol = "...";

    /// <summary>Paragraph text content.</summary>
    public string Text
    {
        get => _text;
        set
        {
            var next = value ?? string.Empty;
            if (string.Equals(_text, next, StringComparison.Ordinal)) return;
            _text = next;
            if (IsMountedAlive && MountedArena is not null)
            {
                MountedArena.SetText(RootNode, _text);
            }
        }
    }

    /// <summary>Semantic text tone.</summary>
    public AntTypographyType Type { get => _type; set { if (_type == value) return; _type = value; SyncProps(); } }

    /// <summary>Bold emphasis.</summary>
    public bool Strong { get => _strong; set { if (_strong == value) return; _strong = value; SyncProps(); } }

    /// <summary>Italic slant.</summary>
    public bool Italic { get => _italic; set { if (_italic == value) return; _italic = value; SyncProps(); } }

    /// <summary>Underline decoration.</summary>
    public bool Underline { get => _underline; set { if (_underline == value) return; _underline = value; SyncProps(); } }

    /// <summary>Strikethrough decoration.</summary>
    public bool Delete { get => _delete; set { if (_delete == value) return; _delete = value; SyncProps(); } }

    /// <summary>Inline code surface styling.</summary>
    public bool Code { get => _code; set { if (_code == value) return; _code = value; SyncProps(); } }

    /// <summary>Disabled text appearance.</summary>
    public bool Disabled { get => _disabled; set { if (_disabled == value) return; _disabled = value; SyncProps(); } }

    /// <summary>Truncates overflowing lines with <see cref="EllipsisSymbol"/>.</summary>
    public bool Ellipsis { get => _ellipsis; set { if (_ellipsis == value) return; _ellipsis = value; SyncProps(); } }

    /// <summary>Maximum number of lines to display (<c>0</c> = unlimited unless <see cref="Ellipsis"/> is true, which defaults to 1).</summary>
    public uint MaxLines { get => _maxLines; set { if (_maxLines == value) return; _maxLines = value; SyncProps(); } }

    /// <summary>Ellipsis glyph string appended when truncated (default <c>"..."</c>).</summary>
    public string EllipsisSymbol
    {
        get => _ellipsisSymbol;
        set { _ellipsisSymbol = string.IsNullOrEmpty(value) ? "..." : value; SyncProps(); }
    }

    /// <summary>Effective maximum lines applied to <see cref="TextParagraphStyle"/>.</summary>
    public uint EffectiveMaxLines => _maxLines > 0u ? _maxLines : (_ellipsis ? 1u : 0u);

    /// <summary>Optional <see cref="RenderFramePipeline"/> receiving rich <see cref="TextParagraphStyle"/> metadata.</summary>
    public RenderFramePipeline? Pipeline { get; set; }

    /// <summary>Builds the rich <see cref="TextParagraphStyle"/> including ellipsis and line clamp settings.</summary>
    public TextParagraphStyle BuildParagraphStyle(in TypographyToken token)
    {
        var decorations = TextDecorations.None;
        if (_underline) decorations |= TextDecorations.Underline;
        if (_delete) decorations |= TextDecorations.LineThrough;

        return new TextParagraphStyle
        {
            FontWeight = _strong ? token.Alias.FontWeightStrong : 400,
            FontStyle = _italic ? TextFontStyle.Italic : TextFontStyle.Normal,
            LineHeight = token.Alias.LineHeight,
            Decorations = decorations,
            MaxLines = EffectiveMaxLines,
            Ellipsis = _ellipsis ? _ellipsisSymbol : null
        };
    }

    /// <summary>Applies this paragraph's rich <see cref="TextParagraphStyle"/> to <paramref name="pipeline"/>.</summary>
    public void ApplyParagraphStyle(RenderFramePipeline pipeline)
    {
        ArgumentNullException.ThrowIfNull(pipeline);
        if (RootNode.IsNone) return;
        var token = GetEffectiveToken();
        pipeline.SetNodeTextStyle(RootNode, BuildParagraphStyle(in token));
    }

    /// <summary>Applies an explicit <see cref="TypographyToken"/> (e.g. from <see cref="TypographyTokenPatch"/>).</summary>
    public void ApplyTheme(
        NodeArena arena,
        in ResolvedTheme theme,
        in TypographyToken token,
        StyleSheetCache cache,
        uint componentTokenHash = 0u)
    {
        ArgumentNullException.ThrowIfNull(arena);
        ArgumentNullException.ThrowIfNull(cache);
        if (RootNode.IsNone || !arena.IsAlive(RootNode)) return;

        RecordTheme(in theme);
        _activeToken = token;
        _hasToken = true;
        var handle = cache.GetOrCreate(in theme, AntTypographyStyles.StyleKey, in token, componentTokenHash, AntTypographyStyles.Generate);
        if (cache.TryGetSheet(handle, out var sheet) && sheet is not null)
        {
            ActiveStyleSheet = sheet;
            StyleResolver.RegisterScopedStyleSheet(arena, sheet);
            StyleResolver.ResolveTree(arena, RootNode);
        }
        Pipeline?.SetNodeTextStyle(RootNode, BuildParagraphStyle(in token));
    }

    protected override NodeId Build(ref ComponentMountContext ctx, ref DisposableBag disposables)
    {
        var arena = ctx.Arena;
        AttachArena(arena);

        var node = ctx.CreateElement(ElementTag.Text, "ant-typography-paragraph");
        StyleResolver.SetNodeScope(arena, node, AntTypographyStyles.StyleKey.ScopeId);
        arena.ToggleClass(node, AntTypographyStyles.ClassTypography, true);
        arena.ToggleClass(node, AntTypographyStyles.ClassParagraph, true);
        arena.SetText(node, _text);

        ApplyProps(arena, node);
        BindConfigThemeIfPresent(arena, node, ref disposables);
        return node;
    }

    protected override void RegisterOwnStyleSheet(
        NodeArena arena,
        in ResolvedTheme theme,
        StyleSheetCache cache,
        ConfigProvider? config)
    {
        var patch = config?.ComponentOverrides.Typography ?? default;
        var token = TypographyToken.FromAlias(theme.Alias, in patch);
        _activeToken = token;
        _hasToken = true;
        var handle = cache.GetOrCreate(in theme, AntTypographyStyles.StyleKey, in token, patch.GetHash(), AntTypographyStyles.Generate);
        if (cache.TryGetSheet(handle, out var sheet) && sheet is not null)
        {
            ActiveStyleSheet = sheet;
            StyleResolver.RegisterScopedStyleSheet(arena, sheet);
        }
        Pipeline?.SetNodeTextStyle(RootNode, BuildParagraphStyle(in token));
    }

    private TypographyToken GetEffectiveToken()
        => _hasToken
            ? _activeToken
            : (Config is not null ? Config.ResolveTypographyToken() : TypographyToken.FromAlias(CurrentTheme.Alias));

    private void SyncProps()
    {
        if (!IsMountedAlive || MountedArena is null) return;
        ApplyProps(MountedArena, RootNode);
        StyleResolver.ResolveNode(MountedArena, RootNode);
        if (Pipeline is not null)
        {
            ApplyParagraphStyle(Pipeline);
        }
    }

    private void ApplyProps(NodeArena arena, NodeId node)
    {
        arena.ToggleClass(node, AntTypographyStyles.ClassSecondary, _type == AntTypographyType.Secondary);
        arena.ToggleClass(node, AntTypographyStyles.ClassSuccess, _type == AntTypographyType.Success);
        arena.ToggleClass(node, AntTypographyStyles.ClassWarning, _type == AntTypographyType.Warning);
        arena.ToggleClass(node, AntTypographyStyles.ClassDanger, _type == AntTypographyType.Danger);
        arena.ToggleClass(node, AntTypographyStyles.ClassStrong, _strong);
        arena.ToggleClass(node, AntTypographyStyles.ClassItalic, _italic);
        arena.ToggleClass(node, AntTypographyStyles.ClassUnderline, _underline);
        arena.ToggleClass(node, AntTypographyStyles.ClassDelete, _delete);
        arena.ToggleClass(node, AntTypographyStyles.ClassCode, _code);
        arena.ToggleClass(node, AntTypographyStyles.ClassDisabled, _disabled);
        arena.ToggleClass(node, AntTypographyStyles.ClassEllipsis, _ellipsis);
        arena.SetStateFlag(node, ElementStateFlags.Disabled, _disabled);

        var maxLines = EffectiveMaxLines;
        StyleResolver.SetDataAttribute(arena, node, "data-ellipsis", _ellipsis ? "true" : null);
        StyleResolver.SetDataAttribute(arena, node, "data-max-lines", maxLines > 0u ? maxLines.ToString(CultureInfo.InvariantCulture) : null);

        var table = LayoutStyleTable.For(arena);
        ref var ext = ref table.GetMut(arena, node);
        ext.SetOverflow(_ellipsis || maxLines > 0u ? OverflowMode.Hidden : OverflowMode.Visible);
    }
}
