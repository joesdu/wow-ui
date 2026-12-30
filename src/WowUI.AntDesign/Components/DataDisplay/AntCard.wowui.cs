using WowUI.Controls;
using WowUI.Core;
using WowUI.Layout;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.AntDesign;

/// <summary>Size variant for <see cref="AntCard"/>.</summary>
public enum AntCardSize : byte
{
    /// <summary>Standard Ant Design card padding and header height.</summary>
    Default = 0,
    /// <summary>Compact card padding and smaller header typography.</summary>
    Small = 1
}

/// <summary>
/// Ant Design v5 CSS-in-C# style generator for <see cref="AntCard"/>.
/// </summary>
public static class CardStyles
{
    /// <summary>Registered component style scope key for <see cref="AntCard"/>.</summary>
    public static readonly ComponentStyleKey StyleKey = ComponentStyleKey.Register("AntCard");

    public static readonly ushort ClassCard = CssAtomRegistry.Intern("ant-card");
    public static readonly ushort ClassBordered = CssAtomRegistry.Intern("ant-card-bordered");
    public static readonly ushort ClassHoverable = CssAtomRegistry.Intern("ant-card-hoverable");
    public static readonly ushort ClassSmall = CssAtomRegistry.Intern("ant-card-small");
    public static readonly ushort ClassHead = CssAtomRegistry.Intern("ant-card-head");
    public static readonly ushort ClassHeadTitle = CssAtomRegistry.Intern("ant-card-head-title");
    public static readonly ushort ClassExtra = CssAtomRegistry.Intern("ant-card-extra");
    public static readonly ushort ClassHeadDivider = CssAtomRegistry.Intern("ant-card-head-divider");
    public static readonly ushort ClassBody = CssAtomRegistry.Intern("ant-card-body");

    private static readonly StyleSelector SelSmallHead = StyleSelector.Parse(".ant-card-small .ant-card-head");
    private static readonly StyleSelector SelSmallHeadTitle = StyleSelector.Parse(".ant-card-small .ant-card-head-title");
    private static readonly StyleSelector SelSmallBody = StyleSelector.Parse(".ant-card-small .ant-card-body");

    /// <summary>Generates a scoped Ant Design v5 stylesheet for <see cref="AntCard"/>.</summary>
    public static ResolvedStyleSheet Generate(in CardToken token)
    {
        var t = token;
        var css = new StyleSheetBuilder(StyleKey.ScopeId);

        css.Rule(ClassCard)
            .FlexColumn()
            .Background(t.Alias.ColorBgContainer)
            .Color(t.Alias.ColorText)
            .BorderRadius(t.BorderRadiusLG)
            .FontSize(t.Alias.FontSize)
            .LineHeight(t.Alias.LineHeight);

        css.Rule(ClassCard, ClassBordered)
            .Border(t.Alias.LineWidth, t.Alias.ColorBorderSecondary);

        css.Rule(ClassCard, ClassHoverable)
            .Transition(AnimatableProperty.BorderColor, t.Alias.MotionDurationMidMs, CssEasing.MotionEaseInOut)
            .When(ElementStateFlags.Hover, r => r
                .BoxShadow(t.HoverShadow)
                .BorderColor(ColorRgba.FromPacked(0)));

        css.Rule(ClassHead)
            .FlexRow()
            .AlignCenter()
            .Background(t.HeaderBg)
            .Height(t.HeaderHeight)
            .Padding(0f, t.HeaderPadding);

        css.Rule(SelSmallHead)
            .Height(t.HeaderHeightSM)
            .Padding(0f, t.HeaderPaddingSM);

        css.Rule(ClassHeadTitle)
            .FlexGrow(1f)
            .Color(t.Alias.ColorTextHeading)
            .FontSize(t.HeaderFontSize)
            .FontWeight(t.Alias.FontWeightStrong);

        css.Rule(SelSmallHeadTitle)
            .FontSize(t.HeaderFontSizeSM);

        css.Rule(ClassExtra)
            .FlexRow()
            .AlignCenter()
            .Color(t.ExtraColor)
            .FontSize(t.Alias.FontSize);

        css.Rule(ClassHeadDivider)
            .Height(t.Alias.LineWidth)
            .Background(t.Alias.ColorBorderSecondary);

        css.Rule(ClassBody)
            .FlexColumn()
            .Padding(t.BodyPadding);

        css.Rule(SelSmallBody)
            .Padding(t.BodyPaddingSM);

        return css.Build();
    }
}

/// <summary>
/// Ant Design v5 Card container supporting an optional header (<see cref="Title"/> + <see cref="Extra"/> slot),
/// <see cref="WowComponent.DefaultSlot"/> body, bordered/borderless styles, hover elevation shadow, and size variants.
/// </summary>
public sealed partial class AntCard : IAntdThemedComponent
{
    private string? _title;
    private bool _bordered = true;
    private bool _hoverable;
    private AntCardSize _size = AntCardSize.Default;

    private Signal<string?>? _titleSignal;
    private Signal<bool>? _borderedSignal;
    private Signal<bool>? _hoverableSignal;
    private Signal<AntCardSize>? _sizeSignal;
    private Signal<int>? _extraVersionSignal;
    private NodeArena? _mountedArena;
    private IDisposable? _themeSubscription;

    /// <summary>Most recently applied scoped stylesheet.</summary>
    public ResolvedStyleSheet? ActiveStyleSheet { get; private set; }

    /// <summary>Header node when a title or extra slot is active, or <see cref="NodeId.None"/>.</summary>
    public NodeId HeaderNode { get; private set; } = NodeId.None;

    /// <summary>Title text node inside the header, or <see cref="NodeId.None"/>.</summary>
    public NodeId TitleNode { get; private set; } = NodeId.None;

    /// <summary>Extra slot container node inside the header, or <see cref="NodeId.None"/>.</summary>
    public NodeId ExtraNode { get; private set; } = NodeId.None;

    /// <summary>Card body container node hosting <see cref="WowComponent.DefaultSlot"/>.</summary>
    public NodeId BodyNode { get; private set; } = NodeId.None;

    /// <summary>Optional header title text.</summary>
    public string? Title
    {
        get => _titleSignal is not null ? _titleSignal.Value : _title;
        set
        {
            _title = value;
            if (_titleSignal is not null)
            {
                _titleSignal.Value = value;
            }
        }
    }

    /// <summary>Optional header right-side slot (synchronized with named slot <c>"extra"</c>).</summary>
    public WowSlot? Extra
    {
        get => GetSlot("extra");
        set
        {
            SetSlot("extra", value);
            if (_extraVersionSignal is not null)
            {
                _extraVersionSignal.Value = _extraVersionSignal.Peek() + 1;
            }
        }
    }

    /// <summary>Whether the card renders a surrounding border (default <see langword="true"/>).</summary>
    public bool Bordered
    {
        get => _borderedSignal is not null ? _borderedSignal.Value : _bordered;
        set
        {
            _bordered = value;
            if (_borderedSignal is not null)
            {
                _borderedSignal.Value = value;
            }
        }
    }

    /// <summary>Whether hovering the card elevates it via <see cref="CardToken.HoverShadow"/>.</summary>
    public bool Hoverable
    {
        get => _hoverableSignal is not null ? _hoverableSignal.Value : _hoverable;
        set
        {
            _hoverable = value;
            if (_hoverableSignal is not null)
            {
                _hoverableSignal.Value = value;
            }
        }
    }

    /// <summary>Card density variant (<see cref="AntCardSize.Default"/> or <see cref="AntCardSize.Small"/>).</summary>
    public AntCardSize Size
    {
        get => _sizeSignal is not null ? _sizeSignal.Value : _size;
        set
        {
            _size = value;
            if (_sizeSignal is not null)
            {
                _sizeSignal.Value = value;
            }
        }
    }

    /// <inheritdoc />
    public void ApplyTheme(NodeArena arena, in ResolvedTheme theme, StyleSheetCache cache)
        => ApplyTheme(arena, in theme, cache, default);

    /// <inheritdoc />
    public void ApplyTheme(NodeArena arena, ConfigProvider config)
    {
        ArgumentNullException.ThrowIfNull(config);
        var theme = AntComponentBase.PeekConfigTheme(config);
        ApplyTheme(arena, in theme, config.StyleCache, default);
    }

    /// <summary>Resolves and applies the <see cref="CardToken"/> stylesheet to this card's subtree.</summary>
    public void ApplyTheme(
        NodeArena arena,
        in ResolvedTheme theme,
        StyleSheetCache cache,
        in CardTokenPatch patch)
    {
        ArgumentNullException.ThrowIfNull(arena);
        ArgumentNullException.ThrowIfNull(cache);

        var token = CardToken.FromAlias(theme.Alias, in patch);
        var handle = cache.GetOrCreate(in theme, StyleKey, in token, patch.GetHash(), CardStyles.Generate);
        if (cache.TryGetSheet(handle, out var sheet) && sheet is not null)
        {
            ActiveStyleSheet = sheet;
            StyleResolver.RegisterScopedStyleSheet(arena, sheet);
            if (!RootNode.IsNone && arena.IsAlive(RootNode))
            {
                StyleResolver.ResolveTree(arena, RootNode);
            }
        }
    }

    partial void OnBuilt(ref ComponentMountContext ctx, NodeId rootNode, ref DisposableBag disposables)
    {
        var root = rootNode;
        var arena = ctx.Arena;
        _mountedArena = arena;
        var scheduler = ReactiveScheduler.Current;
        var scopeId = StyleKey.ScopeId;

        _titleSignal = new Signal<string?>(_title, scheduler);
        _borderedSignal = new Signal<bool>(_bordered, scheduler);
        _hoverableSignal = new Signal<bool>(_hoverable, scheduler);
        _sizeSignal = new Signal<AntCardSize>(_size, scheduler);
        _extraVersionSignal = new Signal<int>(0, scheduler);

        disposables.Add(new ReactiveEffect(() =>
        {
            if (arena.IsAlive(root))
            {
                arena.ToggleClass(root, CardStyles.ClassBordered, _borderedSignal.Value);
            }
        }, scheduler));

        disposables.Add(new ReactiveEffect(() =>
        {
            if (arena.IsAlive(root))
            {
                arena.ToggleClass(root, CardStyles.ClassHoverable, _hoverableSignal.Value);
            }
        }, scheduler));

        disposables.Add(new ReactiveEffect(() =>
        {
            if (arena.IsAlive(root))
            {
                arena.ToggleClass(root, CardStyles.ClassSmall, _sizeSignal.Value == AntCardSize.Small);
            }
        }, scheduler));

        var body = ctx.CreateElement(ElementTag.Div, "AntCardBody");
        StyleResolver.SetNodeScope(arena, body, scopeId);
        arena.ToggleClass(body, CardStyles.ClassBody, true);
        ctx.AttachChild(root, body);
        BodyNode = body;

        // Conditional header + hairline divider anchored right before BodyNode.
        var headerSlot = ReactiveSlotBindings.BindConditional(
            arena,
            root,
            ref disposables,
            branchSelector: () =>
            {
                _ = _extraVersionSignal.Value;
                var hasTitle = !string.IsNullOrEmpty(_titleSignal.Value);
                var hasExtra = HasSlot("extra");
                if (!hasTitle && !hasExtra)
                {
                    return ConditionalSlot.NoBranch;
                }
                // Re-mount header when extra slot changes or title presence toggles.
                return hasExtra ? 2 + (_extraVersionSignal.Peek() & 0x3FFF) : 1;
            },
            branchFactory: _ => (ref ComponentMountContext hctx, NodeId parent, NodeId insertBefore, ref DisposableBag hdisp) =>
            {
                var head = hctx.CreateElement(ElementTag.Div, "AntCardHead");
                StyleResolver.SetNodeScope(arena, head, scopeId);
                arena.ToggleClass(head, CardStyles.ClassHead, true);
                hctx.AttachChild(parent, head, insertBefore);
                HeaderNode = head;

                ref var headExt = ref LayoutStyleTable.Edit(arena, head);
                headExt.HasJustifyContent = true;
                headExt.JustifyContent = JustifyContent.SpaceBetween;
                headExt.HasAlignItems = true;
                headExt.AlignItems = AlignItems.Center;

                var titleNode = hctx.CreateElement(ElementTag.Text, "AntCardTitle");
                StyleResolver.SetNodeScope(arena, titleNode, scopeId);
                arena.ToggleClass(titleNode, CardStyles.ClassHeadTitle, true);
                hctx.AttachChild(head, titleNode);
                TitleNode = titleNode;

                hdisp.Add(new ReactiveEffect(() =>
                {
                    if (arena.IsAlive(titleNode))
                    {
                        arena.SetText(titleNode, _titleSignal.Value ?? string.Empty);
                    }
                }, scheduler));

                if (HasSlot("extra"))
                {
                    var extraWrap = hctx.CreateElement(ElementTag.Div, "AntCardExtra");
                    StyleResolver.SetNodeScope(arena, extraWrap, scopeId);
                    arena.ToggleClass(extraWrap, CardStyles.ClassExtra, true);
                    hctx.AttachChild(head, extraWrap);
                    ExtraNode = extraWrap;

                    var extraAnchor = new AnchorSlot(arena, extraWrap);
                    extraAnchor.Mount((ref ComponentMountContext sctx, NodeId sparent, NodeId sbefore, ref DisposableBag sdisp) =>
                    {
                        MountSlot("extra", ref sctx, sparent, ref sdisp, sbefore);
                    });
                    hdisp.Add(extraAnchor);
                }
                else
                {
                    ExtraNode = NodeId.None;
                }

                var divider = hctx.CreateElement(ElementTag.Div, "AntCardHeadDivider");
                StyleResolver.SetNodeScope(arena, divider, scopeId);
                arena.ToggleClass(divider, CardStyles.ClassHeadDivider, true);
                hctx.AttachChild(parent, divider, insertBefore);

                hdisp.Add(new ActionDisposable(() =>
                {
                    HeaderNode = NodeId.None;
                    TitleNode = NodeId.None;
                    ExtraNode = NodeId.None;
                }));
            },
            trailingAnchor: SlotAnchor.BeforeNode(body),
            scheduler: scheduler);
        _ = headerSlot;

        if (HasSlot())
        {
            var bodyAnchor = new AnchorSlot(arena, body);
            bodyAnchor.Mount((ref ComponentMountContext sctx, NodeId sparent, NodeId sbefore, ref DisposableBag sdisp) =>
            {
                MountSlot(ref sctx, sparent, ref sdisp, sbefore);
            });
            disposables.Add(bodyAnchor);
        }
    }

    /// <inheritdoc />
    protected override void OnMounted()
    {
        base.OnMounted();
        if (_mountedArena is { } arena && !RootNode.IsNone && arena.IsAlive(RootNode))
        {
            _themeSubscription?.Dispose();
            _themeSubscription = AntComponentBase.BindStandaloneTheme(arena, RootNode, this, ActiveStyleSheet is not null);
        }
    }

    /// <inheritdoc />
    protected override void OnUnmounting()
    {
        _themeSubscription?.Dispose();
        _themeSubscription = null;
        _mountedArena = null;
        HeaderNode = NodeId.None;
        TitleNode = NodeId.None;
        ExtraNode = NodeId.None;
        BodyNode = NodeId.None;
        _titleSignal = null;
        _borderedSignal = null;
        _hoverableSignal = null;
        _sizeSignal = null;
        _extraVersionSignal = null;
        base.OnUnmounting();
    }
}
