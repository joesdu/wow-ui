using System.Globalization;
using WowUI.Controls;
using WowUI.Core;
using WowUI.Layout;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.AntDesign;

/// <summary>Standalone semantic status mode for <see cref="AntBadge"/>.</summary>
public enum AntBadgeStatus : byte
{
    /// <summary>Standard numeric/dot badge mode (no status dot).</summary>
    None = 0,
    /// <summary>Green success indicator dot.</summary>
    Success = 1,
    /// <summary>Primary blue processing indicator dot.</summary>
    Processing = 2,
    /// <summary>Neutral muted default indicator dot.</summary>
    Default = 3,
    /// <summary>Red error indicator dot.</summary>
    Error = 4,
    /// <summary>Amber warning indicator dot.</summary>
    Warning = 5
}

/// <summary>
/// Ant Design v5 CSS-in-C# style generator for <see cref="AntBadge"/>.
/// </summary>
public static class BadgeStyles
{
    /// <summary>Registered component style scope key for <see cref="AntBadge"/>.</summary>
    public static readonly ComponentStyleKey StyleKey = ComponentStyleKey.Register("AntBadge");

    public static readonly ushort ClassBadge = CssAtomRegistry.Intern("ant-badge");
    public static readonly ushort ClassStandalone = CssAtomRegistry.Intern("ant-badge-standalone");
    public static readonly ushort ClassCount = CssAtomRegistry.Intern("ant-badge-count");
    public static readonly ushort ClassCountSM = CssAtomRegistry.Intern("ant-badge-count-sm");
    public static readonly ushort ClassDot = CssAtomRegistry.Intern("ant-badge-dot");
    public static readonly ushort ClassStatus = CssAtomRegistry.Intern("ant-badge-status");
    public static readonly ushort ClassStatusDot = CssAtomRegistry.Intern("ant-badge-status-dot");
    public static readonly ushort ClassStatusText = CssAtomRegistry.Intern("ant-badge-status-text");
    public static readonly ushort ClassStatusSuccess = CssAtomRegistry.Intern("ant-badge-status-success");
    public static readonly ushort ClassStatusProcessing = CssAtomRegistry.Intern("ant-badge-status-processing");
    public static readonly ushort ClassStatusDefault = CssAtomRegistry.Intern("ant-badge-status-default");
    public static readonly ushort ClassStatusError = CssAtomRegistry.Intern("ant-badge-status-error");
    public static readonly ushort ClassStatusWarning = CssAtomRegistry.Intern("ant-badge-status-warning");

    /// <summary>Generates a scoped Ant Design v5 stylesheet for <see cref="AntBadge"/>.</summary>
    public static ResolvedStyleSheet Generate(in BadgeToken token)
    {
        var t = token;
        var css = new StyleSheetBuilder(StyleKey.ScopeId);

        css.Rule(ClassBadge)
            .FlexRow()
            .AlignCenter()
            .Color(t.Alias.ColorText)
            .FontSize(t.Alias.FontSize)
            .LineHeight(t.Alias.LineHeight);

        css.Rule(ClassCount)
            .FlexRow()
            .JustifyCenter()
            .AlignCenter()
            .Height(t.IndicatorHeight)
            .Padding(0f, 6f)
            .BorderRadius(t.IndicatorHeight * 0.5f)
            .Background(t.IndicatorBg)
            .Color(t.TextColor)
            .FontSize(t.TextFontSize)
            .FontWeight(t.TextFontWeight)
            .Border(t.Alias.LineWidth, t.Alias.ColorBorderBg);

        css.Rule(ClassCount, ClassCountSM)
            .Height(t.IndicatorHeightSM)
            .Padding(0f, 4f)
            .BorderRadius(t.IndicatorHeightSM * 0.5f)
            .FontSize(t.TextFontSizeSM);

        css.Rule(ClassDot)
            .Width(t.DotSize)
            .Height(t.DotSize)
            .BorderRadius(t.DotSize * 0.5f)
            .Background(t.IndicatorBg)
            .Border(t.Alias.LineWidth, t.Alias.ColorBorderBg);

        css.Rule(ClassStatus)
            .FlexRow()
            .AlignCenter()
            .Gap(t.Alias.MarginXS);

        css.Rule(ClassStatusDot)
            .Width(t.StatusSize)
            .Height(t.StatusSize)
            .BorderRadius(t.StatusSize * 0.5f);

        css.Rule(ClassStatusDot, ClassStatusSuccess)
            .Background(t.Alias.ColorSuccess);

        css.Rule(ClassStatusDot, ClassStatusProcessing)
            .Background(t.Alias.ColorPrimary);

        css.Rule(ClassStatusDot, ClassStatusDefault)
            .Background(t.Alias.ColorTextPlaceholder);

        css.Rule(ClassStatusDot, ClassStatusError)
            .Background(t.Alias.ColorError);

        css.Rule(ClassStatusDot, ClassStatusWarning)
            .Background(t.Alias.ColorWarning);

        css.Rule(ClassStatusText)
            .Color(t.Alias.ColorText)
            .FontSize(t.Alias.FontSize);

        return css.Build();
    }
}

/// <summary>
/// Ant Design v5 Badge displaying numeric counts (with <see cref="OverflowCount"/> capping such as <c>"99+"</c>),
/// red notification dots, standalone semantic status dots with labels, or corner-anchored overlays over
/// <see cref="WowComponent.DefaultSlot"/> content.
/// </summary>
public sealed partial class AntBadge : IAntdThemedComponent
{
    private int _count;
    private int _overflowCount = 99;
    private bool _showZero;
    private bool _dot;
    private AntBadgeStatus _status = AntBadgeStatus.None;
    private string? _text;
    private ColorRgba? _color;
    private bool _small;

    private Signal<int>? _countSignal;
    private Signal<int>? _overflowCountSignal;
    private Signal<bool>? _showZeroSignal;
    private Signal<bool>? _dotSignal;
    private Signal<AntBadgeStatus>? _statusSignal;
    private Signal<string?>? _textSignal;
    private Signal<ColorRgba?>? _colorSignal;
    private Signal<bool>? _smallSignal;
    private NodeArena? _mountedArena;
    private IDisposable? _themeSubscription;

    /// <summary>Most recently applied scoped stylesheet.</summary>
    public ResolvedStyleSheet? ActiveStyleSheet { get; private set; }

    /// <summary>Active count/dot indicator node, or <see cref="NodeId.None"/> when hidden.</summary>
    public NodeId IndicatorNode { get; private set; } = NodeId.None;

    /// <summary>Active standalone status dot node when <see cref="Status"/> is set without child content.</summary>
    public NodeId StatusDotNode { get; private set; } = NodeId.None;

    /// <summary>Active standalone status label text node when <see cref="Status"/> is set with <see cref="Text"/>.</summary>
    public NodeId StatusTextNode { get; private set; } = NodeId.None;

    /// <summary>Numeric count displayed inside the badge pill.</summary>
    public int Count
    {
        get => _countSignal is not null ? _countSignal.Value : _count;
        set
        {
            _count = value;
            if (_countSignal is not null)
            {
                _countSignal.Value = value;
            }
        }
    }

    /// <summary>Maximum number to display before capping with <c>"+"</c> (default <c>99</c> -> <c>"99+"</c>).</summary>
    public int OverflowCount
    {
        get => _overflowCountSignal is not null ? _overflowCountSignal.Value : _overflowCount;
        set
        {
            _overflowCount = Math.Max(0, value);
            if (_overflowCountSignal is not null)
            {
                _overflowCountSignal.Value = _overflowCount;
            }
        }
    }

    /// <summary>Whether to show the badge when <see cref="Count"/> is <c>0</c> (default <see langword="false"/>).</summary>
    public bool ShowZero
    {
        get => _showZeroSignal is not null ? _showZeroSignal.Value : _showZero;
        set
        {
            _showZero = value;
            if (_showZeroSignal is not null)
            {
                _showZeroSignal.Value = value;
            }
        }
    }

    /// <summary>Whether to render a compact dot instead of a count number.</summary>
    public bool Dot
    {
        get => _dotSignal is not null ? _dotSignal.Value : _dot;
        set
        {
            _dot = value;
            if (_dotSignal is not null)
            {
                _dotSignal.Value = value;
            }
        }
    }

    /// <summary>Semantic status dot mode (used when no <see cref="WowComponent.DefaultSlot"/> child is wrapped).</summary>
    public AntBadgeStatus Status
    {
        get => _statusSignal is not null ? _statusSignal.Value : _status;
        set
        {
            _status = value;
            if (_statusSignal is not null)
            {
                _statusSignal.Value = value;
            }
        }
    }

    /// <summary>Descriptive status label rendered next to the status dot.</summary>
    public string? Text
    {
        get => _textSignal is not null ? _textSignal.Value : _text;
        set
        {
            _text = value;
            if (_textSignal is not null)
            {
                _textSignal.Value = value;
            }
        }
    }

    /// <summary>Optional custom background color override for the badge indicator or status dot.</summary>
    public ColorRgba? Color
    {
        get => _colorSignal is not null ? _colorSignal.Value : _color;
        set
        {
            _color = value;
            if (_colorSignal is not null)
            {
                _colorSignal.Value = value;
            }
        }
    }

    /// <summary>Whether to render the smaller pill variant.</summary>
    public bool Small
    {
        get => _smallSignal is not null ? _smallSignal.Value : _small;
        set
        {
            _small = value;
            if (_smallSignal is not null)
            {
                _smallSignal.Value = value;
            }
        }
    }

    /// <summary>Formats <paramref name="count"/> against <paramref name="overflowCount"/> using Ant Design capping rules.</summary>
    public static string FormatCount(int count, int overflowCount = 99)
        => count > overflowCount
            ? string.Create(CultureInfo.InvariantCulture, $"{overflowCount}+")
            : count.ToString(CultureInfo.InvariantCulture);

    /// <summary>Returns the currently formatted badge text for this instance.</summary>
    public string FormatDisplayCount() => FormatCount(Count, OverflowCount);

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

    /// <summary>Resolves and applies the <see cref="BadgeToken"/> stylesheet to this badge's subtree.</summary>
    public void ApplyTheme(
        NodeArena arena,
        in ResolvedTheme theme,
        StyleSheetCache cache,
        in BadgeTokenPatch patch)
    {
        ArgumentNullException.ThrowIfNull(arena);
        ArgumentNullException.ThrowIfNull(cache);

        var token = BadgeToken.FromAlias(theme.Alias, in patch);
        var handle = cache.GetOrCreate(in theme, StyleKey, in token, patch.GetHash(), BadgeStyles.Generate);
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

        _countSignal = new Signal<int>(_count, scheduler);
        _overflowCountSignal = new Signal<int>(_overflowCount, scheduler);
        _showZeroSignal = new Signal<bool>(_showZero, scheduler);
        _dotSignal = new Signal<bool>(_dot, scheduler);
        _statusSignal = new Signal<AntBadgeStatus>(_status, scheduler);
        _textSignal = new Signal<string?>(_text, scheduler);
        _colorSignal = new Signal<ColorRgba?>(_color, scheduler);
        _smallSignal = new Signal<bool>(_small, scheduler);

        var hasChild = HasSlot();
        if (!hasChild)
        {
            arena.ToggleClass(root, BadgeStyles.ClassStandalone, true);
        }

        if (hasChild)
        {
            ref var rootExt = ref LayoutStyleTable.Edit(arena, root);
            rootExt.Position = PositionType.Relative;

            var childAnchor = new AnchorSlot(arena, root);
            childAnchor.Mount((ref ComponentMountContext sctx, NodeId sparent, NodeId sbefore, ref DisposableBag sdisp) =>
            {
                MountSlot(ref sctx, sparent, ref sdisp, sbefore);
            });
            disposables.Add(childAnchor);
        }

        // Branch 0 = status dot + label (standalone only), 1 = dot indicator, 2 = numeric count pill, -1 = hidden.
        _ = ReactiveSlotBindings.BindConditional(
            arena,
            root,
            ref disposables,
            branchSelector: () =>
            {
                if (!hasChild && _statusSignal.Value != AntBadgeStatus.None)
                {
                    return 0;
                }

                if (_dotSignal.Value)
                {
                    return 1;
                }

                var count = _countSignal.Value;
                if (count > 0 || (count == 0 && _showZeroSignal.Value))
                {
                    return 2;
                }

                return ConditionalSlot.NoBranch;
            },
            branchFactory: branch => branch switch
            {
                0 => (ref ComponentMountContext bctx, NodeId parent, NodeId insertBefore, ref DisposableBag bdisp) =>
                {
                    var wrap = bctx.CreateElement(ElementTag.Span, "AntBadgeStatus");
                    StyleResolver.SetNodeScope(arena, wrap, scopeId);
                    arena.ToggleClass(wrap, BadgeStyles.ClassStatus, true);
                    bctx.AttachChild(parent, wrap, insertBefore);

                    var dotNode = bctx.CreateElement(ElementTag.Span, "AntBadgeStatusDot");
                    StyleResolver.SetNodeScope(arena, dotNode, scopeId);
                    arena.ToggleClass(dotNode, BadgeStyles.ClassStatusDot, true);
                    bctx.AttachChild(wrap, dotNode);
                    StatusDotNode = dotNode;

                    bdisp.Add(new ReactiveEffect(() =>
                    {
                        if (!arena.IsAlive(dotNode))
                        {
                            return;
                        }
                        var s = _statusSignal.Value;
                        arena.ToggleClass(dotNode, BadgeStyles.ClassStatusSuccess, s == AntBadgeStatus.Success);
                        arena.ToggleClass(dotNode, BadgeStyles.ClassStatusProcessing, s == AntBadgeStatus.Processing);
                        arena.ToggleClass(dotNode, BadgeStyles.ClassStatusDefault, s == AntBadgeStatus.Default);
                        arena.ToggleClass(dotNode, BadgeStyles.ClassStatusError, s == AntBadgeStatus.Error);
                        arena.ToggleClass(dotNode, BadgeStyles.ClassStatusWarning, s == AntBadgeStatus.Warning);
                    }, scheduler));

                    bdisp.Add(new ReactiveEffect(() =>
                    {
                        if (!arena.IsAlive(dotNode))
                        {
                            return;
                        }
                        var custom = _colorSignal.Value;
                        if (custom.HasValue)
                        {
                            StyleResolver.SetInlineStyle(arena, dotNode, new StyleDeclaration { Background = custom.Value });
                        }
                        else
                        {
                            StyleResolver.ClearInlineStyle(arena, dotNode);
                        }
                    }, scheduler));

                    var textNode = bctx.CreateElement(ElementTag.Text, "AntBadgeStatusText");
                    StyleResolver.SetNodeScope(arena, textNode, scopeId);
                    arena.ToggleClass(textNode, BadgeStyles.ClassStatusText, true);
                    bctx.AttachChild(wrap, textNode);
                    StatusTextNode = textNode;

                    bdisp.Add(new ReactiveEffect(() =>
                    {
                        if (arena.IsAlive(textNode))
                        {
                            arena.SetText(textNode, _textSignal.Value ?? string.Empty);
                        }
                    }, scheduler));

                    bdisp.Add(new ActionDisposable(() =>
                    {
                        StatusDotNode = NodeId.None;
                        StatusTextNode = NodeId.None;
                    }));
                },
                1 => (ref ComponentMountContext bctx, NodeId parent, NodeId insertBefore, ref DisposableBag bdisp) =>
                {
                    var dotNode = bctx.CreateElement(ElementTag.Span, "AntBadgeDot");
                    StyleResolver.SetNodeScope(arena, dotNode, scopeId);
                    arena.ToggleClass(dotNode, BadgeStyles.ClassDot, true);
                    bctx.AttachChild(parent, dotNode, insertBefore);
                    IndicatorNode = dotNode;

                    if (hasChild)
                    {
                        ref var dotExt = ref LayoutStyleTable.Edit(arena, dotNode);
                        dotExt.Position = PositionType.Absolute;
                        dotExt.InsetTop = LayoutLength.Px(-3f);
                        dotExt.InsetRight = LayoutLength.Px(-3f);
                        dotExt.SetZIndex(10);
                    }

                    bdisp.Add(new ReactiveEffect(() =>
                    {
                        if (!arena.IsAlive(dotNode))
                        {
                            return;
                        }
                        var custom = _colorSignal.Value;
                        if (custom.HasValue)
                        {
                            StyleResolver.SetInlineStyle(arena, dotNode, new StyleDeclaration { Background = custom.Value });
                        }
                        else
                        {
                            StyleResolver.ClearInlineStyle(arena, dotNode);
                        }
                    }, scheduler));

                    bdisp.Add(new ActionDisposable(() => IndicatorNode = NodeId.None));
                },
                2 => (ref ComponentMountContext bctx, NodeId parent, NodeId insertBefore, ref DisposableBag bdisp) =>
                {
                    var pill = bctx.CreateElement(ElementTag.Text, "AntBadgeCount");
                    StyleResolver.SetNodeScope(arena, pill, scopeId);
                    arena.ToggleClass(pill, BadgeStyles.ClassCount, true);
                    bctx.AttachChild(parent, pill, insertBefore);
                    IndicatorNode = pill;

                    if (hasChild)
                    {
                        ref var pillExt = ref LayoutStyleTable.Edit(arena, pill);
                        pillExt.Position = PositionType.Absolute;
                        pillExt.InsetTop = LayoutLength.Px(-8f);
                        pillExt.InsetRight = LayoutLength.Px(-8f);
                        pillExt.SetZIndex(10);
                    }

                    bdisp.Add(new ReactiveEffect(() =>
                    {
                        if (arena.IsAlive(pill))
                        {
                            arena.SetText(pill, FormatCount(_countSignal.Value, _overflowCountSignal.Value));
                        }
                    }, scheduler));

                    bdisp.Add(new ReactiveEffect(() =>
                    {
                        if (arena.IsAlive(pill))
                        {
                            arena.ToggleClass(pill, BadgeStyles.ClassCountSM, _smallSignal.Value);
                        }
                    }, scheduler));

                    bdisp.Add(new ReactiveEffect(() =>
                    {
                        if (!arena.IsAlive(pill))
                        {
                            return;
                        }
                        var custom = _colorSignal.Value;
                        if (custom.HasValue)
                        {
                            StyleResolver.SetInlineStyle(arena, pill, new StyleDeclaration { Background = custom.Value });
                        }
                        else
                        {
                            StyleResolver.ClearInlineStyle(arena, pill);
                        }
                    }, scheduler));

                    bdisp.Add(new ActionDisposable(() => IndicatorNode = NodeId.None));
                },
                _ => null
            },
            scheduler: scheduler);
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
        IndicatorNode = NodeId.None;
        StatusDotNode = NodeId.None;
        StatusTextNode = NodeId.None;
        _countSignal = null;
        _overflowCountSignal = null;
        _showZeroSignal = null;
        _dotSignal = null;
        _statusSignal = null;
        _textSignal = null;
        _colorSignal = null;
        _smallSignal = null;
        base.OnUnmounting();
    }
}
