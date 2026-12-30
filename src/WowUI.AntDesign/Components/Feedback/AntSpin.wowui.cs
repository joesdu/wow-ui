using WowUI.Controls;
using WowUI.Core;
using WowUI.Layout;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.AntDesign;

/// <summary>Indicator size variant for <see cref="AntSpin"/>.</summary>
public enum AntSpinSize : byte
{
    /// <summary>Small 14px spinner indicator.</summary>
    Small = 0,
    /// <summary>Default 20px spinner indicator.</summary>
    Default = 1,
    /// <summary>Large 32px spinner indicator.</summary>
    Large = 2
}

/// <summary>
/// Ant Design v5 CSS-in-C# style generator and <c>@keyframes</c> registration for <see cref="AntSpin"/>.
/// </summary>
public static class SpinStyles
{
    /// <summary>Registered <c>@keyframes</c> name driving the continuous 360-degree rotation of <see cref="AntSpin"/>.</summary>
    public const string RotateKeyframeName = "ant-spin-rotate";

    /// <summary>Registered component style scope key for <see cref="AntSpin"/>.</summary>
    public static readonly ComponentStyleKey StyleKey = ComponentStyleKey.Register("AntSpin");

    /// <summary>Immutable 0-to-360 degree rotation keyframe animation.</summary>
    public static readonly KeyframeAnimation RotateKeyframes = new(
        RotateKeyframeName,
        [
            new KeyframeStop(0f) { RotationDeg = 0f },
            new KeyframeStop(1f) { RotationDeg = 360f }
        ]);

    public static readonly ushort ClassSpinRoot = CssAtomRegistry.Intern("ant-spin-nested-loading");
    public static readonly ushort ClassSpin = CssAtomRegistry.Intern("ant-spin");
    public static readonly ushort ClassSpinOverlay = CssAtomRegistry.Intern("ant-spin-overlay");
    public static readonly ushort ClassSpinContainer = CssAtomRegistry.Intern("ant-spin-container");
    public static readonly ushort ClassSpinBlur = CssAtomRegistry.Intern("ant-spin-blur");
    public static readonly ushort ClassSpinDot = CssAtomRegistry.Intern("ant-spin-dot");
    public static readonly ushort ClassSpinDotSM = CssAtomRegistry.Intern("ant-spin-dot-sm");
    public static readonly ushort ClassSpinDotLG = CssAtomRegistry.Intern("ant-spin-dot-lg");
    public static readonly ushort ClassSpinDotRow = CssAtomRegistry.Intern("ant-spin-dot-row");
    public static readonly ushort ClassSpinDotItem = CssAtomRegistry.Intern("ant-spin-dot-item");
    public static readonly ushort ClassSpinDotItem1 = CssAtomRegistry.Intern("ant-spin-dot-item-1");
    public static readonly ushort ClassSpinDotItem2 = CssAtomRegistry.Intern("ant-spin-dot-item-2");
    public static readonly ushort ClassSpinDotItem3 = CssAtomRegistry.Intern("ant-spin-dot-item-3");
    public static readonly ushort ClassSpinDotItem4 = CssAtomRegistry.Intern("ant-spin-dot-item-4");
    public static readonly ushort ClassSpinTip = CssAtomRegistry.Intern("ant-spin-text");

    private static readonly StyleSelector SelSmallItem = StyleSelector.Parse(".ant-spin-dot-sm .ant-spin-dot-item");
    private static readonly StyleSelector SelLargeItem = StyleSelector.Parse(".ant-spin-dot-lg .ant-spin-dot-item");

    /// <summary>Generates a scoped Ant Design v5 stylesheet for <see cref="AntSpin"/>.</summary>
    public static ResolvedStyleSheet Generate(in SpinToken token)
    {
        var t = token;
        var css = new StyleSheetBuilder(StyleKey.ScopeId);

        css.Rule(ClassSpinRoot)
            .FlexColumn();

        css.Rule(ClassSpin)
            .FlexColumn()
            .JustifyCenter()
            .AlignCenter()
            .Gap(t.Alias.MarginXS)
            .Color(t.IndicatorColor)
            .FontSize(t.Alias.FontSize);

        css.Rule(ClassSpinOverlay)
            .FlexColumn()
            .JustifyCenter()
            .AlignCenter()
            .Gap(t.Alias.MarginXS)
            .Background(t.MaskBg);

        css.Rule(ClassSpinContainer)
            .FlexColumn()
            .Opacity(1f);

        css.Rule(ClassSpinContainer, ClassSpinBlur)
            .Opacity(0.5f);

        var dotGap = 4f;
        var itemDefault = MathF.Max(4f, (t.DotSize - dotGap) * 0.5f);
        var itemSM = MathF.Max(3f, (t.DotSizeSM - 2f) * 0.5f);
        var itemLG = MathF.Max(6f, (t.DotSizeLG - 6f) * 0.5f);

        css.Rule(ClassSpinDot)
            .FlexColumn()
            .JustifyCenter()
            .AlignCenter()
            .Width(t.DotSize)
            .Height(t.DotSize)
            .Gap(dotGap);

        css.Rule(ClassSpinDot, ClassSpinDotSM)
            .Width(t.DotSizeSM)
            .Height(t.DotSizeSM)
            .Gap(2f);

        css.Rule(ClassSpinDot, ClassSpinDotLG)
            .Width(t.DotSizeLG)
            .Height(t.DotSizeLG)
            .Gap(6f);

        css.Rule(ClassSpinDotRow)
            .FlexRow()
            .JustifyCenter()
            .AlignCenter()
            .Gap(dotGap);

        css.Rule(ClassSpinDotItem)
            .Width(itemDefault)
            .Height(itemDefault)
            .BorderRadius(itemDefault * 0.5f)
            .Background(t.IndicatorColor);

        css.Rule(SelSmallItem)
            .Width(itemSM)
            .Height(itemSM)
            .BorderRadius(itemSM * 0.5f);

        css.Rule(SelLargeItem)
            .Width(itemLG)
            .Height(itemLG)
            .BorderRadius(itemLG * 0.5f);

        css.Rule(ClassSpinDotItem, ClassSpinDotItem1).Opacity(1f);
        css.Rule(ClassSpinDotItem, ClassSpinDotItem2).Opacity(0.75f);
        css.Rule(ClassSpinDotItem, ClassSpinDotItem3).Opacity(0.55f);
        css.Rule(ClassSpinDotItem, ClassSpinDotItem4).Opacity(0.35f);

        css.Rule(ClassSpinTip)
            .Color(t.TipColor)
            .FontSize(t.Alias.FontSize);

        return css.Build();
    }
}

/// <summary>
/// Ant Design v5 Spin loading indicator driven by a <c>@keyframes</c> rotation animation on
/// <see cref="AnimationController"/> (respecting <c>SeedToken.Motion = false</c>), with size variants,
/// optional <see cref="Tip"/> text, and optional <see cref="WowComponent.DefaultSlot"/> content dimming overlay.
/// </summary>
public sealed partial class AntSpin : IAntdThemedComponent
{
    private bool _spinning = true;
    private AntSpinSize _size = AntSpinSize.Default;
    private string? _tip;
    private bool _themeMotionEnabled = true;
    private float _spinDurationMs = 1200f;

    private Signal<bool>? _spinningSignal;
    private Signal<AntSpinSize>? _sizeSignal;
    private Signal<string?>? _tipSignal;
    private Signal<int>? _motionRevisionSignal;

    private NodeArena? _mountedArena;

    /// <summary>Displays as a fullscreen overlay spinner when <see langword="true"/>.</summary>
    public bool Fullscreen { get; set; }

    /// <summary>Optional determinate progress percentage (<c>0..100</c>) aligned with Ant Design v5 Spin.</summary>
    public float? Percent { get; set; }

    /// <summary>Most recently applied scoped stylesheet.</summary>
    public ResolvedStyleSheet? ActiveStyleSheet { get; private set; }

    /// <summary>Optional <see cref="AnimationController"/> driving the <c>@keyframes</c> rotation.</summary>
    public AnimationController? AnimationController { get; set; }

    /// <summary>Rotating 4-dot indicator node while <see cref="Spinning"/> is <see langword="true"/>, or <see cref="NodeId.None"/>.</summary>
    public NodeId IndicatorNode { get; private set; } = NodeId.None;

    /// <summary>Loading tip text node when <see cref="Tip"/> is set and <see cref="Spinning"/> is <see langword="true"/>.</summary>
    public NodeId TipNode { get; private set; } = NodeId.None;

    /// <summary>Wrapped content container node when <see cref="WowComponent.DefaultSlot"/> is supplied.</summary>
    public NodeId ContentContainerNode { get; private set; } = NodeId.None;

    /// <summary>Dimmed overlay node positioned over wrapped content while <see cref="Spinning"/> is <see langword="true"/>.</summary>
    public NodeId OverlayNode { get; private set; } = NodeId.None;

    /// <summary>Whether the spinner is actively loading (default <see langword="true"/>).</summary>
    public bool Spinning
    {
        get => _spinningSignal is not null ? _spinningSignal.Value : _spinning;
        set
        {
            _spinning = value;
            if (_spinningSignal is not null)
            {
                _spinningSignal.Value = value;
            }
        }
    }

    /// <summary>Spinner size variant (<see cref="AntSpinSize.Small"/>, <see cref="AntSpinSize.Default"/>, or <see cref="AntSpinSize.Large"/>).</summary>
    public AntSpinSize Size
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

    /// <summary>Optional descriptive loading text rendered below the spinning indicator.</summary>
    public string? Tip
    {
        get => _tipSignal is not null ? _tipSignal.Value : _tip;
        set
        {
            _tip = value;
            if (_tipSignal is not null)
            {
                _tipSignal.Value = value;
            }
        }
    }

    /// <summary>True when the rotating <c>@keyframes</c> animation is currently active on <see cref="IndicatorNode"/>.</summary>
    public bool IsAnimating
    {
        get
        {
            var controller = ResolveAnimationController();
            return controller is not null
                && !IndicatorNode.IsNone
                && controller.HasActiveKeyframeAnimation(IndicatorNode, SpinStyles.RotateKeyframeName);
        }
    }

    private AnimationController? ResolveAnimationController()
        => AnimationController ?? (_mountedArena is not null ? StyleResolver.GetAnimationController(_mountedArena) : null);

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

    /// <summary>Resolves and applies the <see cref="SpinToken"/> stylesheet and synchronizes <c>SeedToken.Motion</c>.</summary>
    public void ApplyTheme(
        NodeArena arena,
        in ResolvedTheme theme,
        StyleSheetCache cache,
        in SpinTokenPatch patch)
    {
        ArgumentNullException.ThrowIfNull(arena);
        ArgumentNullException.ThrowIfNull(cache);

        var token = SpinToken.FromAlias(theme.Alias, in patch);
        _themeMotionEnabled = theme.Alias.Map.Seed.Motion;
        _spinDurationMs = token.SpinDurationMs;

        var handle = cache.GetOrCreate(in theme, StyleKey, in token, patch.GetHash(), SpinStyles.Generate);
        if (cache.TryGetSheet(handle, out var sheet) && sheet is not null)
        {
            ActiveStyleSheet = sheet;
            StyleResolver.RegisterScopedStyleSheet(arena, sheet);
            if (!RootNode.IsNone && arena.IsAlive(RootNode))
            {
                StyleResolver.ResolveTree(arena, RootNode);
            }
        }

        SyncRotationAnimation();
        if (_motionRevisionSignal is not null)
        {
            _motionRevisionSignal.Value = _motionRevisionSignal.Peek() + 1;
        }
    }

    partial void OnBuilt(ref ComponentMountContext ctx, NodeId rootNode, ref DisposableBag disposables)
    {
        var root = rootNode;
        var arena = ctx.Arena;
        var scheduler = ReactiveScheduler.Current;
        var scopeId = StyleKey.ScopeId;
        var hasContent = HasSlot();

        _mountedArena = arena;
        _spinningSignal = new Signal<bool>(_spinning, scheduler);
        _sizeSignal = new Signal<AntSpinSize>(_size, scheduler);
        _tipSignal = new Signal<string?>(_tip, scheduler);
        _motionRevisionSignal = new Signal<int>(0, scheduler);

        arena.ToggleClass(root, hasContent ? SpinStyles.ClassSpinRoot : SpinStyles.ClassSpin, true);

        if (hasContent)
        {
            ref var rootExt = ref LayoutStyleTable.Edit(arena, root);
            rootExt.Position = PositionType.Relative;

            var container = ctx.CreateElement(ElementTag.Div, "AntSpinContainer");
            StyleResolver.SetNodeScope(arena, container, scopeId);
            arena.ToggleClass(container, SpinStyles.ClassSpinContainer, true);
            ctx.AttachChild(root, container);
            ContentContainerNode = container;

            var contentAnchor = new AnchorSlot(arena, container);
            contentAnchor.Mount((ref ComponentMountContext sctx, NodeId sparent, NodeId sbefore, ref DisposableBag sdisp) =>
            {
                MountSlot(ref sctx, sparent, ref sdisp, sbefore);
            });
            disposables.Add(contentAnchor);

            disposables.Add(new ReactiveEffect(() =>
            {
                if (arena.IsAlive(container))
                {
                    arena.ToggleClass(container, SpinStyles.ClassSpinBlur, _spinningSignal.Value);
                }
            }, scheduler));
        }

        _ = ReactiveSlotBindings.BindConditional(
            arena,
            root,
            ref disposables,
            branchSelector: () => _spinningSignal.Value ? 0 : ConditionalSlot.NoBranch,
            branchFactory: _branch => (ref ComponentMountContext sctx, NodeId parent, NodeId insertBefore, ref DisposableBag sdisp) =>
            {
                NodeId indicatorHost;
                if (hasContent)
                {
                    var overlay = sctx.CreateElement(ElementTag.Div, "AntSpinOverlay");
                    StyleResolver.SetNodeScope(arena, overlay, scopeId);
                    arena.ToggleClass(overlay, SpinStyles.ClassSpinOverlay, true);
                    sctx.AttachChild(parent, overlay, insertBefore);
                    OverlayNode = overlay;

                    ref var ovExt = ref LayoutStyleTable.Edit(arena, overlay);
                    ovExt.Position = PositionType.Absolute;
                    ovExt.SetInset(LayoutLength.Px(0f));
                    ovExt.SetZIndex(4);

                    indicatorHost = overlay;
                }
                else
                {
                    indicatorHost = parent;
                    OverlayNode = NodeId.None;
                }

                var dot = sctx.CreateElement(ElementTag.Div, "AntSpinIndicator");
                StyleResolver.SetNodeScope(arena, dot, scopeId);
                arena.ToggleClass(dot, SpinStyles.ClassSpinDot, true);
                sctx.AttachChild(indicatorHost, dot, hasContent ? NodeId.None : insertBefore);
                IndicatorNode = dot;

                // Iconic 2x2 AntD 4-dot rotating grid
                var row1 = sctx.CreateElement(ElementTag.Div, "AntSpinRow1");
                StyleResolver.SetNodeScope(arena, row1, scopeId);
                arena.ToggleClass(row1, SpinStyles.ClassSpinDotRow, true);
                sctx.AttachChild(dot, row1);

                CreateDotItem(arena, scopeId, SpinStyles.ClassSpinDotItem1, ref sctx, row1);
                CreateDotItem(arena, scopeId, SpinStyles.ClassSpinDotItem2, ref sctx, row1);

                var row2 = sctx.CreateElement(ElementTag.Div, "AntSpinRow2");
                StyleResolver.SetNodeScope(arena, row2, scopeId);
                arena.ToggleClass(row2, SpinStyles.ClassSpinDotRow, true);
                sctx.AttachChild(dot, row2);

                CreateDotItem(arena, scopeId, SpinStyles.ClassSpinDotItem3, ref sctx, row2);
                CreateDotItem(arena, scopeId, SpinStyles.ClassSpinDotItem4, ref sctx, row2);

                sdisp.Add(new ReactiveEffect(() =>
                {
                    if (!arena.IsAlive(dot))
                    {
                        return;
                    }
                    var size = _sizeSignal.Value;
                    arena.ToggleClass(dot, SpinStyles.ClassSpinDotSM, size == AntSpinSize.Small);
                    arena.ToggleClass(dot, SpinStyles.ClassSpinDotLG, size == AntSpinSize.Large);
                }, scheduler));

                // Optional Tip text below indicator
                _ = ReactiveSlotBindings.BindConditional(
                    arena,
                    indicatorHost,
                    ref sdisp,
                    branchSelector: () => !string.IsNullOrEmpty(_tipSignal.Value) ? 0 : ConditionalSlot.NoBranch,
                    branchFactory: _tipBranch => (ref ComponentMountContext tctx, NodeId tparent, NodeId tbefore, ref DisposableBag tdisp) =>
                    {
                        var tipNode = tctx.CreateElement(ElementTag.Text, "AntSpinTip");
                        StyleResolver.SetNodeScope(arena, tipNode, scopeId);
                        arena.ToggleClass(tipNode, SpinStyles.ClassSpinTip, true);
                        tctx.AttachChild(tparent, tipNode, tbefore);
                        TipNode = tipNode;

                        tdisp.Add(new ReactiveEffect(() =>
                        {
                            if (arena.IsAlive(tipNode))
                            {
                                arena.SetText(tipNode, _tipSignal.Value ?? string.Empty);
                            }
                        }, scheduler));

                        tdisp.Add(new ActionDisposable(() => TipNode = NodeId.None));
                    },
                    trailingAnchor: hasContent ? SlotAnchor.End : SlotAnchor.BeforeNode(insertBefore),
                    scheduler: scheduler);

                sdisp.Add(new ReactiveEffect(() =>
                {
                    _ = _motionRevisionSignal.Value;
                    SyncRotationAnimation();
                }, scheduler));

                StyleResolver.ResolveTree(arena, hasContent ? indicatorHost : dot);

                sdisp.Add(new ActionDisposable(() =>
                {
                    CancelRotationAnimation();
                    IndicatorNode = NodeId.None;
                    OverlayNode = NodeId.None;
                    TipNode = NodeId.None;
                }));
            },
            scheduler: scheduler);
    }

    private ReactiveEffect? _ambientThemeEffect;

    /// <inheritdoc />
    protected override void OnMounted()
    {
        base.OnMounted();
        if (_mountedArena is { } arena && !RootNode.IsNone && arena.IsAlive(RootNode))
        {
            _ambientThemeEffect?.Dispose();
            if (AntConfigContext.TryGetForNode(arena, RootNode)?.Provider is { } cfg)
            {
                var targetScheduler = ReactiveScheduler.Current;
                var themeScheduler = (cfg.Theme as Signal<ResolvedTheme>)?.Scheduler ?? targetScheduler;
                if (!themeScheduler.CheckAccess())
                {
                    var snapshot = AntComponentBase.PeekConfigTheme(cfg);
                    ApplyTheme(arena, in snapshot, cfg.StyleCache, default);
                }
                else
                {
                    if (!ReferenceEquals(themeScheduler, targetScheduler) && ActiveStyleSheet is null)
                    {
                        var snapshot = AntComponentBase.PeekConfigTheme(cfg);
                        ApplyTheme(arena, in snapshot, cfg.StyleCache, default);
                    }
                    _ambientThemeEffect = new ReactiveEffect(() =>
                    {
                        var nextTheme = cfg.Theme.Value;
                        if (ReferenceEquals(themeScheduler, targetScheduler))
                        {
                            if (arena.IsAlive(RootNode))
                            {
                                _ = ReactiveScheduler.RunUntracked(() => { ApplyTheme(arena, in nextTheme, cfg.StyleCache, default); return 0; });
                            }
                        }
                        else
                        {
                            targetScheduler.PostToFrame(() =>
                            {
                                using var scope = targetScheduler.EnterScope();
                                if (arena.IsAlive(RootNode))
                                {
                                    _ = ReactiveScheduler.RunUntracked(() => { ApplyTheme(arena, in nextTheme, cfg.StyleCache, default); return 0; });
                                }
                            });
                        }
                    }, themeScheduler);
                }
            }
            else if (ActiveStyleSheet is null)
            {
                if (ThemeAmbient.TryGet(arena, out var ambTheme, out var ambCache) && ambCache is not null)
                {
                    ApplyTheme(arena, in ambTheme, ambCache, default);
                }
                else
                {
                    var fallbackTheme = ThemeEngine.Resolve();
                    ApplyTheme(arena, in fallbackTheme, new StyleSheetCache(), default);
                }
            }
            SyncRotationAnimation();
        }
    }

    /// <inheritdoc />
    protected override void OnUnmounting()
    {
        _ambientThemeEffect?.Dispose();
        _ambientThemeEffect = null;
        CancelRotationAnimation();
        IndicatorNode = NodeId.None;
        TipNode = NodeId.None;
        ContentContainerNode = NodeId.None;
        OverlayNode = NodeId.None;
        _mountedArena = null;
        _spinningSignal = null;
        _sizeSignal = null;
        _tipSignal = null;
        _motionRevisionSignal = null;
        base.OnUnmounting();
    }

    private void SyncRotationAnimation()
    {
        var controller = ResolveAnimationController();
        var arena = _mountedArena;
        var indicator = IndicatorNode;

        if (controller is null || arena is null || indicator.IsNone || !arena.IsAlive(indicator))
        {
            return;
        }

        if (!_themeMotionEnabled || !controller.MotionEnabled || !(_spinningSignal?.Peek() ?? _spinning))
        {
            controller.CancelAnimation(indicator, SpinStyles.RotateKeyframeName);
            StyleResolver.SetCompositorTransform(arena, indicator, NodeCompositorTransform.Identity);
            return;
        }

        if (!controller.Registry.TryGet(SpinStyles.RotateKeyframeName, out _))
        {
            controller.Registry.Register(SpinStyles.RotateKeyframes);
        }

        if (!controller.HasActiveKeyframeAnimation(indicator, SpinStyles.RotateKeyframeName))
        {
            var spec = new AnimationSpec(
                name: SpinStyles.RotateKeyframeName,
                durationMs: _spinDurationMs,
                delayMs: 0f,
                easing: CssEasing.Linear,
                iterationCount: float.PositiveInfinity,
                direction: AnimationDirection.Normal,
                fillMode: AnimationFillMode.None);
            _ = controller.StartAnimation(arena, indicator, SpinStyles.RotateKeyframes, spec);
        }
    }

    private void CancelRotationAnimation()
    {
        var controller = ResolveAnimationController();
        var indicator = IndicatorNode;
        if (controller is not null && !indicator.IsNone)
        {
            _ = controller.CancelAnimation(indicator, SpinStyles.RotateKeyframeName);
        }
    }

    private static void CreateDotItem(
        NodeArena arena,
        ushort scopeId,
        ushort itemClass,
        ref ComponentMountContext ctx,
        NodeId row)
    {
        var item = ctx.CreateElement(ElementTag.Span, "AntSpinDotItem");
        StyleResolver.SetNodeScope(arena, item, scopeId);
        arena.ToggleClass(item, SpinStyles.ClassSpinDotItem, true);
        arena.ToggleClass(item, itemClass, true);
        ctx.AttachChild(row, item);
    }
}
