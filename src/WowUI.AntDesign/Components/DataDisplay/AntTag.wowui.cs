using WowUI.Controls;
using WowUI.Core;
using WowUI.Layout;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.AntDesign;

/// <summary>Semantic color presets for <see cref="AntTag"/>.</summary>
public enum AntTagColor : byte
{
    /// <summary>Neutral default tag using container fill and border tokens.</summary>
    Default = 0,
    /// <summary>Brand primary semantic palette.</summary>
    Primary = 1,
    /// <summary>Success (green) semantic palette.</summary>
    Success = 2,
    /// <summary>Warning (amber) semantic palette.</summary>
    Warning = 3,
    /// <summary>Error (red) semantic palette.</summary>
    Error = 4,
    /// <summary>Processing/info semantic palette.</summary>
    Processing = 5
}

/// <summary>
/// Ant Design v5 CSS-in-C# style generator for <see cref="AntTag"/> and <see cref="AntCheckableTag"/>.
/// </summary>
public static class TagStyles
{
    /// <summary>Registered component style scope key for <see cref="AntTag"/> and <see cref="AntCheckableTag"/>.</summary>
    public static readonly ComponentStyleKey StyleKey = ComponentStyleKey.Register("AntTag");

    public static readonly ushort ClassTag = CssAtomRegistry.Intern("ant-tag");
    public static readonly ushort ClassBorderless = CssAtomRegistry.Intern("ant-tag-borderless");
    public static readonly ushort ClassHidden = CssAtomRegistry.Intern("ant-tag-hidden");
    public static readonly ushort ClassPrimary = CssAtomRegistry.Intern("ant-tag-primary");
    public static readonly ushort ClassSuccess = CssAtomRegistry.Intern("ant-tag-success");
    public static readonly ushort ClassWarning = CssAtomRegistry.Intern("ant-tag-warning");
    public static readonly ushort ClassError = CssAtomRegistry.Intern("ant-tag-error");
    public static readonly ushort ClassProcessing = CssAtomRegistry.Intern("ant-tag-processing");
    public static readonly ushort ClassLabel = CssAtomRegistry.Intern("ant-tag-label");
    public static readonly ushort ClassCloseIcon = CssAtomRegistry.Intern("ant-tag-close-icon");
    public static readonly ushort ClassCheckable = CssAtomRegistry.Intern("ant-tag-checkable");
    public static readonly ushort ClassCheckableChecked = CssAtomRegistry.Intern("ant-tag-checkable-checked");

    /// <summary>Generates a scoped Ant Design v5 stylesheet for <see cref="AntTag"/> and <see cref="AntCheckableTag"/>.</summary>
    public static ResolvedStyleSheet Generate(in TagToken token)
    {
        var t = token;
        var css = new StyleSheetBuilder(StyleKey.ScopeId);

        css.Rule(ClassTag)
            .FlexRow()
            .JustifyCenter()
            .AlignCenter()
            .Padding(0f, t.PaddingInline)
            .BorderRadius(t.BorderRadius)
            .FontSize(t.FontSize)
            .LineHeight(t.LineHeight)
            .Background(t.DefaultBg)
            .Color(t.DefaultColor)
            .Border(t.Alias.LineWidth, t.Alias.ColorBorder);

        css.Rule(ClassTag, ClassPrimary)
            .Background(t.Alias.ColorPrimaryBg)
            .BorderColor(t.Alias.ColorPrimaryBorder)
            .Color(t.Alias.ColorPrimary);

        css.Rule(ClassTag, ClassProcessing)
            .Background(t.Alias.ColorInfoBg)
            .BorderColor(t.Alias.ColorInfoBorder)
            .Color(t.Alias.ColorInfo);

        css.Rule(ClassTag, ClassSuccess)
            .Background(t.Alias.ColorSuccessBg)
            .BorderColor(t.Alias.ColorSuccessBorder)
            .Color(t.Alias.ColorSuccess);

        css.Rule(ClassTag, ClassWarning)
            .Background(t.Alias.ColorWarningBg)
            .BorderColor(t.Alias.ColorWarningBorder)
            .Color(t.Alias.ColorWarning);

        css.Rule(ClassTag, ClassError)
            .Background(t.Alias.ColorErrorBg)
            .BorderColor(t.Alias.ColorErrorBorder)
            .Color(t.Alias.ColorError);

        css.Rule(ClassTag, ClassBorderless)
            .BorderWidth(0f)
            .BorderColor(ColorRgba.FromPacked(0));

        css.Rule(ClassTag, ClassHidden)
            .Width(0f)
            .Height(0f)
            .Padding(0f)
            .Margin(0f)
            .BorderWidth(0f)
            .Opacity(0f);

        css.Rule(ClassLabel)
            .FontSize(t.FontSize)
            .LineHeight(t.LineHeight);

        css.Rule(ClassCloseIcon)
            .FlexRow()
            .JustifyCenter()
            .AlignCenter()
            .Margin(new CssEdgeInsets(CssLength.Zero, CssLength.Zero, CssLength.Zero, CssLength.Px(t.CloseIconMarginInlineStart)))
            .Color(t.Alias.ColorIcon)
            .FontSize(t.FontSize)
            .When(ElementStateFlags.Hover, r => r.Color(t.Alias.ColorIconHover));

        css.Rule(ClassTag, ClassCheckable)
            .Background(ColorRgba.FromPacked(0))
            .BorderColor(ColorRgba.FromPacked(0))
            .Color(t.Alias.ColorText)
            .When(ElementStateFlags.Hover, r => r.Color(t.Alias.ColorPrimary));

        css.Rule(ClassCheckable, ClassCheckableChecked)
            .Background(t.Alias.ColorPrimary)
            .BorderColor(t.Alias.ColorPrimary)
            .Color(t.Alias.ColorTextLightSolid)
            .When(ElementStateFlags.Hover, r => r
                .Background(t.Alias.ColorPrimaryHover)
                .BorderColor(t.Alias.ColorPrimaryHover)
                .Color(t.Alias.ColorTextLightSolid))
            .When(ElementStateFlags.Active, r => r
                .Background(t.Alias.ColorPrimaryActive)
                .BorderColor(t.Alias.ColorPrimaryActive)
                .Color(t.Alias.ColorTextLightSolid));

        return css.Build();
    }
}

/// <summary>
/// Ant Design v5 Tag for categorizing or markup, supporting semantic color presets, custom solid colors,
/// bordered/borderless styles, and closable dismissal with <see cref="RoutedEvent.PreventDefault"/> support.
/// </summary>
public sealed partial class AntTag : IAntdThemedComponent
{
    private string? _text;
    private AntTagColor _color = AntTagColor.Default;
    private ColorRgba? _customColor;
    private bool _bordered = true;
    private bool _closable;
    private bool _isClosed;

    private Signal<string?>? _textSignal;
    private Signal<AntTagColor>? _colorSignal;
    private Signal<ColorRgba?>? _customColorSignal;
    private Signal<bool>? _borderedSignal;
    private Signal<bool>? _closableSignal;
    private Signal<bool>? _closedSignal;
    private NodeArena? _mountedArena;
    private IDisposable? _themeSubscription;

    /// <summary>Most recently applied scoped stylesheet.</summary>
    public ResolvedStyleSheet? ActiveStyleSheet { get; private set; }

    /// <summary>Text label node when no <see cref="WowComponent.DefaultSlot"/> is provided.</summary>
    public NodeId LabelNode { get; private set; } = NodeId.None;

    /// <summary>Close button node when <see cref="Closable"/> is <see langword="true"/> and tag is open.</summary>
    public NodeId CloseButtonNode { get; private set; } = NodeId.None;

    /// <summary>Tag label text (used when <see cref="WowComponent.DefaultSlot"/> is not set).</summary>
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

    /// <summary>Semantic color preset (ignored visually while <see cref="CustomColor"/> is set).</summary>
    public AntTagColor Color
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

    /// <summary>Optional custom solid tag color overriding semantic presets with automatic contrast text.</summary>
    public ColorRgba? CustomColor
    {
        get => _customColorSignal is not null ? _customColorSignal.Value : _customColor;
        set
        {
            _customColor = value;
            if (_customColorSignal is not null)
            {
                _customColorSignal.Value = value;
            }
        }
    }

    /// <summary>Whether the tag draws a 1px border (default <see langword="true"/>).</summary>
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

    /// <summary>Whether the tag renders a close button.</summary>
    public bool Closable
    {
        get => _closableSignal is not null ? _closableSignal.Value : _closable;
        set
        {
            _closable = value;
            if (_closableSignal is not null)
            {
                _closableSignal.Value = value;
            }
        }
    }

    /// <summary>True once the tag has been closed via user click or <see cref="Close"/>.</summary>
    public bool IsClosed
    {
        get => _closedSignal is not null ? _closedSignal.Value : _isClosed;
        private set
        {
            _isClosed = value;
            if (_closedSignal is not null)
            {
                _closedSignal.Value = value;
            }
        }
    }

    /// <summary>Callback invoked when the close button is clicked. Call <see cref="RoutedEvent.PreventDefault"/> to keep the tag open.</summary>
    public Action<RoutedEvent>? OnClose { get; set; }

    /// <summary>Programmatically closes the tag.</summary>
    public void Close() => IsClosed = true;

    /// <summary>Reopens a previously closed tag.</summary>
    public void Reopen() => IsClosed = false;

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

    /// <summary>Resolves and applies the <see cref="TagToken"/> stylesheet to this tag's subtree.</summary>
    public void ApplyTheme(
        NodeArena arena,
        in ResolvedTheme theme,
        StyleSheetCache cache,
        in TagTokenPatch patch)
    {
        ArgumentNullException.ThrowIfNull(arena);
        ArgumentNullException.ThrowIfNull(cache);

        var token = TagToken.FromAlias(theme.Alias, in patch);
        var handle = cache.GetOrCreate(in theme, StyleKey, in token, patch.GetHash(), TagStyles.Generate);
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
        var scheduler = ReactiveScheduler.Current;
        var scopeId = StyleKey.ScopeId;

        _textSignal = new Signal<string?>(_text, scheduler);
        _colorSignal = new Signal<AntTagColor>(_color, scheduler);
        _mountedArena = arena;
        _customColorSignal = new Signal<ColorRgba?>(_customColor, scheduler);
        _borderedSignal = new Signal<bool>(_bordered, scheduler);
        _closableSignal = new Signal<bool>(_closable, scheduler);
        _closedSignal = new Signal<bool>(_isClosed, scheduler);

        ref var rootExt = ref LayoutStyleTable.Edit(arena, root);
        rootExt.SetOverflow(OverflowMode.Hidden);

        disposables.Add(new ReactiveEffect(() =>
        {
            if (!arena.IsAlive(root))
            {
                return;
            }

            var preset = _colorSignal.Value;
            arena.ToggleClass(root, TagStyles.ClassPrimary, preset == AntTagColor.Primary);
            arena.ToggleClass(root, TagStyles.ClassSuccess, preset == AntTagColor.Success);
            arena.ToggleClass(root, TagStyles.ClassWarning, preset == AntTagColor.Warning);
            arena.ToggleClass(root, TagStyles.ClassError, preset == AntTagColor.Error);
            arena.ToggleClass(root, TagStyles.ClassProcessing, preset == AntTagColor.Processing);
        }, scheduler));

        disposables.Add(new ReactiveEffect(() =>
        {
            if (!arena.IsAlive(root))
            {
                return;
            }
            arena.ToggleClass(root, TagStyles.ClassBorderless, !_borderedSignal.Value);
        }, scheduler));

        disposables.Add(new ReactiveEffect(() =>
        {
            if (!arena.IsAlive(root))
            {
                return;
            }
            arena.ToggleClass(root, TagStyles.ClassHidden, _closedSignal.Value);
        }, scheduler));

        disposables.Add(new ReactiveEffect(() =>
        {
            if (!arena.IsAlive(root))
            {
                return;
            }

            var custom = _customColorSignal.Value;
            if (!_closedSignal.Value && custom.HasValue)
            {
                var bg = custom.Value;
                var luminance = ((0.299f * bg.R) + (0.587f * bg.G) + (0.114f * bg.B)) / 255f;
                var fg = luminance > 0.65f ? new ColorRgba(0, 0, 0, 224) : new ColorRgba(255, 255, 255, 255);
                var inline = new StyleDeclaration
                {
                    Background = bg,
                    BorderColor = bg,
                    Color = fg
                };
                StyleResolver.SetInlineStyle(arena, root, inline);
            }
            else
            {
                StyleResolver.ClearInlineStyle(arena, root);
            }
        }, scheduler));

        // Mount tag interior inside a ConditionalSlot so closing unmounts content & close button cleanly.
        _ = ReactiveSlotBindings.BindConditional(
            arena,
            root,
            ref disposables,
            branchSelector: () => _closedSignal.Value ? ConditionalSlot.NoBranch : 0,
            branchFactory: _branch => (ref ComponentMountContext ictx, NodeId parent, NodeId insertBefore, ref DisposableBag idisp) =>
            {
                if (HasSlot())
                {
                    var slotAnchor = new AnchorSlot(arena, parent, SlotAnchor.BeforeNode(insertBefore));
                    slotAnchor.Mount((ref ComponentMountContext sctx, NodeId sparent, NodeId sbefore, ref DisposableBag sdisp) =>
                    {
                        MountSlot(ref sctx, sparent, ref sdisp, sbefore);
                    });
                    idisp.Add(slotAnchor);
                }
                else
                {
                    var label = ictx.CreateElement(ElementTag.Text, "AntTagLabel");
                    StyleResolver.SetNodeScope(arena, label, scopeId);
                    arena.ToggleClass(label, TagStyles.ClassLabel, true);
                    ictx.AttachChild(parent, label, insertBefore);
                    LabelNode = label;

                    idisp.Add(new ReactiveEffect(() =>
                    {
                        if (arena.IsAlive(label))
                        {
                            arena.SetText(label, _textSignal.Value ?? string.Empty);
                        }
                    }, scheduler));
                }

                _ = ReactiveSlotBindings.BindConditional(
                    arena,
                    parent,
                    ref idisp,
                    branchSelector: () => _closableSignal.Value ? 0 : ConditionalSlot.NoBranch,
                    branchFactory: _closeBranch => (ref ComponentMountContext cctx, NodeId cparent, NodeId cbefore, ref DisposableBag cdisp) =>
                    {
                        var closeBtn = cctx.CreateElement(ElementTag.Button, "AntTagClose");
                        StyleResolver.SetNodeScope(arena, closeBtn, scopeId);
                        arena.ToggleClass(closeBtn, TagStyles.ClassCloseIcon, true);
                        arena.SetText(closeBtn, "×");
                        arena.SetTabIndex(closeBtn, 0);
                        cctx.AttachChild(cparent, closeBtn, cbefore);
                        CloseButtonNode = closeBtn;

                        arena.AddEventListener(closeBtn, EventKind.Click, e =>
                        {
                            e.StopPropagation();
                            OnClose?.Invoke(e);
                            if (!e.IsDefaultPrevented)
                            {
                                IsClosed = true;
                            }
                        });

                        cdisp.Add(new ActionDisposable(() => CloseButtonNode = NodeId.None));
                    },
                    trailingAnchor: SlotAnchor.BeforeNode(insertBefore),
                    scheduler: scheduler);

                idisp.Add(new ActionDisposable(() =>
                {
                    LabelNode = NodeId.None;
                    CloseButtonNode = NodeId.None;
                }));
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
        LabelNode = NodeId.None;
        CloseButtonNode = NodeId.None;
        _textSignal = null;
        _colorSignal = null;
        _customColorSignal = null;
        _borderedSignal = null;
        _closableSignal = null;
        _closedSignal = null;
        base.OnUnmounting();
    }
}

/// <summary>
/// Ant Design v5 CheckableTag acting like a toggleable filter chip with <see cref="Checked"/> state.
/// </summary>
public sealed partial class AntCheckableTag : IAntdThemedComponent
{
    private string? _text;
    private bool _checked;

    private Signal<string?>? _textSignal;
    private Signal<bool>? _checkedSignal;
    private NodeArena? _mountedArena;
    private IDisposable? _themeSubscription;

    /// <summary>Most recently applied scoped stylesheet.</summary>
    public ResolvedStyleSheet? ActiveStyleSheet { get; private set; }

    /// <summary>Tag label text (used when <see cref="WowComponent.DefaultSlot"/> is not set).</summary>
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

    /// <summary>Whether the tag is currently selected/checked.</summary>
    public bool Checked
    {
        get => _checkedSignal is not null ? _checkedSignal.Value : _checked;
        set
        {
            _checked = value;
            if (_checkedSignal is not null)
            {
                _checkedSignal.Value = value;
            }
        }
    }

    /// <summary>Callback invoked with the new checked value whenever toggled by pointer or keyboard.</summary>
    public Action<bool>? OnChange { get; set; }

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

    /// <summary>Resolves and applies the <see cref="TagToken"/> stylesheet to this checkable tag.</summary>
    public void ApplyTheme(
        NodeArena arena,
        in ResolvedTheme theme,
        StyleSheetCache cache,
        in TagTokenPatch patch)
    {
        ArgumentNullException.ThrowIfNull(arena);
        ArgumentNullException.ThrowIfNull(cache);

        var token = TagToken.FromAlias(theme.Alias, in patch);
        var handle = cache.GetOrCreate(in theme, StyleKey, in token, patch.GetHash(), TagStyles.Generate);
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
        var scheduler = ReactiveScheduler.Current;
        var scopeId = StyleKey.ScopeId;

        _textSignal = new Signal<string?>(_text, scheduler);
        _checkedSignal = new Signal<bool>(_checked, scheduler);
        _mountedArena = arena;

        disposables.Add(new ReactiveEffect(() =>
        {
            if (!arena.IsAlive(root))
            {
                return;
            }

            var isChecked = _checkedSignal.Value;
            arena.ToggleClass(root, TagStyles.ClassCheckableChecked, isChecked);
            arena.SetStateFlag(root, ElementStateFlags.Checked, isChecked);
            SemanticsTree.SetSemantics(
                arena,
                root,
                role: SemanticsRole.CheckBox,
                name: _textSignal.Value ?? string.Empty,
                isFocusable: true,
                isChecked: isChecked);
        }, scheduler));

        if (HasSlot())
        {
            var anchor = new AnchorSlot(arena, root);
            anchor.Mount((ref ComponentMountContext sctx, NodeId sparent, NodeId sbefore, ref DisposableBag sdisp) =>
            {
                MountSlot(ref sctx, sparent, ref sdisp, sbefore);
            });
            disposables.Add(anchor);
        }
        else
        {
            disposables.Add(new ReactiveEffect(() =>
            {
                if (arena.IsAlive(root))
                {
                    arena.SetText(root, _textSignal.Value ?? string.Empty);
                }
            }, scheduler));
        }

        void Toggle()
        {
            var next = !(_checkedSignal?.Peek() ?? _checked);
            Checked = next;
            OnChange?.Invoke(next);
        }

        arena.AddEventListener(root, EventKind.Click, _ => Toggle());
        arena.AddEventListener(root, EventKind.KeyDown, e =>
        {
            if (e.KeyCode is ((ushort)VirtualKey.Enter) or ((ushort)VirtualKey.Space))
            {
                e.PreventDefault();
                Toggle();
            }
        });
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
        _textSignal = null;
        _checkedSignal = null;
        base.OnUnmounting();
    }
}
