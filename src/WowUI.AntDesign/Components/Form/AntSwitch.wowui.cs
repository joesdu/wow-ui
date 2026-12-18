using WowUI.Core;
using WowUI.Layout;
using WowUI.Style;

namespace WowUI.AntDesign;

/// <summary>Size preset of an <see cref="AntSwitch"/>.</summary>
public enum AntSwitchSize : byte
{
    /// <summary>Standard switch track (44×22, 18px handle).</summary>
    Default = 0,
    /// <summary>Small switch track (28×16, 12px handle).</summary>
    Small = 1
}

/// <summary>CSS-in-C# stylesheet factory for <see cref="AntSwitch"/>.</summary>
public static class AntSwitchStyles
{
    public static readonly ComponentStyleKey StyleKey = ComponentStyleKey.Register("AntSwitch");
    public static readonly ushort ClassSwitch = CssAtomRegistry.Intern("ant-switch");
    public static readonly ushort ClassSmall = CssAtomRegistry.Intern("ant-switch-small");
    public static readonly ushort ClassChecked = CssAtomRegistry.Intern("ant-switch-checked");
    public static readonly ushort ClassDisabled = CssAtomRegistry.Intern("ant-switch-disabled");
    public static readonly ushort ClassLoading = CssAtomRegistry.Intern("ant-switch-loading");
    public static readonly ushort ClassHandle = CssAtomRegistry.Intern("ant-switch-handle");
    public static readonly ushort ClassHandleSmall = CssAtomRegistry.Intern("ant-switch-handle-small");
    public static readonly ushort ClassInner = CssAtomRegistry.Intern("ant-switch-inner");

    public static ResolvedStyleSheet Generate(in SwitchToken token)
    {
        var t = token;
        var a = t.Alias;
        var css = new StyleSheetBuilder(StyleKey.ScopeId);

        css.Rule(ClassSwitch)
            .FlexRow()
            .AlignCenter()
            .JustifyCenter()
            .Width(t.TrackMinWidth)
            .Height(t.TrackHeight)
            .BorderRadius(t.TrackHeight * 0.5f)
            .Background(t.UncheckedBg)
            .Color(a.ColorTextLightSolid)
            .FontSize(a.FontSizeSM)
            .When(ElementStateFlags.Hover, r => r.Background(t.UncheckedHoverBg))
            .When(ElementStateFlags.FocusVisible, r => r
                .BoxShadow(new BoxShadowLayer(0f, 0f, 0f, a.LineWidthFocus, a.ControlOutline)))
            .When(ElementStateFlags.Disabled, r => r.Opacity(a.OpacityLoading));

        css.Rule(ClassSwitch, ClassChecked)
            .Background(t.CheckedBg)
            .When(ElementStateFlags.Hover, r => r.Background(t.CheckedHoverBg));

        css.Rule(ClassSwitch, ClassSmall)
            .Width(t.TrackMinWidthSM)
            .Height(t.TrackHeightSM)
            .BorderRadius(t.TrackHeightSM * 0.5f);

        css.Rule(ClassSwitch, ClassDisabled)
            .Opacity(a.OpacityLoading);

        css.Rule(ClassSwitch, ClassLoading)
            .Opacity(a.OpacityLoading);

        css.Rule(ClassHandle)
            .Width(t.HandleSize)
            .Height(t.HandleSize)
            .BorderRadius(t.HandleSize * 0.5f)
            .Background(t.HandleBg)
            .BoxShadow(new BoxShadowLayer(0f, 2f, 4f, 0f, t.HandleShadowColor));

        css.Rule(ClassHandle, ClassHandleSmall)
            .Width(t.HandleSizeSM)
            .Height(t.HandleSizeSM)
            .BorderRadius(t.HandleSizeSM * 0.5f);

        css.Rule(ClassInner)
            .Color(a.ColorTextLightSolid)
            .FontSize(a.FontSizeSM)
            .Padding(0f, t.InnerMinMargin);

        return css.Build();
    }
}

/// <summary>
/// Ant Design v5 Switch toggle featuring smooth <c>CompositorOnly</c> thumb slide via <see cref="AnimationController"/>
/// (automatically snapping in 0 frames when <c>SeedToken.Motion == false</c>), <see cref="Checked"/>,
/// <see cref="Disabled"/>, <see cref="Loading"/>, <see cref="Size"/>, and <see cref="CheckedText"/>/<see cref="UncheckedText"/>.
/// </summary>
public sealed partial class AntSwitch
{
    private bool _checked;
    private bool _disabled;
    private bool _loading;
    private AntSwitchSize _size = AntSwitchSize.Default;
    private string? _checkedText;
    private string? _uncheckedText;
    private SwitchToken _activeToken;
    private bool _hasToken;

    private NodeId _thumbNode = NodeId.None;
    private NodeId _innerTextNode = NodeId.None;

    /// <summary>Click wave ripple effect triggered on toggle.</summary>
    public AntWaveEffect Wave { get; } = new();

    /// <summary>Optional explicit <see cref="AnimationController"/> driving the thumb slide and wave.</summary>
    public AnimationController? Animations { get; set; }

    /// <summary>Current toggle state.</summary>
    public bool Checked
    {
        get => _checked;
        set
        {
            if (_checked == value) return;
            _checked = value;
            SyncState(animateThumb: false);
        }
    }

    /// <summary>Disables interaction when <see langword="true"/>.</summary>
    public bool Disabled
    {
        get => _disabled;
        set { if (_disabled == value) return; _disabled = value; SyncState(animateThumb: false); }
    }

    /// <summary>Marks the switch as loading (dims opacity, blocks toggles, suppresses wave).</summary>
    public bool Loading
    {
        get => _loading;
        set { if (_loading == value) return; _loading = value; SyncState(animateThumb: false); }
    }

    /// <summary>Track/handle size preset (<c>Default</c> or <c>Small</c>).</summary>
    public AntSwitchSize Size
    {
        get => _size;
        set { if (_size == value) return; _size = value; SyncState(animateThumb: false); }
    }

    /// <summary>Optional text label displayed inside the track when <see cref="Checked"/> is <see langword="true"/>.</summary>
    public string? CheckedText
    {
        get => _checkedText;
        set { _checkedText = value; SyncInnerText(); }
    }

    /// <summary>Optional text label displayed inside the track when <see cref="Checked"/> is <see langword="false"/>.</summary>
    public string? UncheckedText
    {
        get => _uncheckedText;
        set { _uncheckedText = value; SyncInnerText(); }
    }

    /// <summary>Sliding circular thumb handle node (animated via <see cref="AnimatableProperty.TranslateX"/>).</summary>
    public NodeId ThumbNode => _thumbNode;

    /// <summary>Inner checked/unchecked text label node.</summary>
    public NodeId InnerTextNode => _innerTextNode;

    /// <summary>Target compositor <c>TranslateX</c> offset of <see cref="ThumbNode"/> for the current state and size.</summary>
    public float TargetThumbTranslateX
    {
        get
        {
            if (!_checked) return 0f;
            var token = GetEffectiveToken();
            var trackW = _size == AntSwitchSize.Small ? token.TrackMinWidthSM : token.TrackMinWidth;
            var handleW = _size == AntSwitchSize.Small ? token.HandleSizeSM : token.HandleSize;
            return MathF.Max(0f, trackW - handleW - token.TrackPadding * 2f);
        }
    }

    /// <summary>Callback invoked when the user toggles <see cref="Checked"/>.</summary>
    public Action<bool>? CheckedChanged { get; set; }

    /// <summary>Toggles <see cref="Checked"/> when enabled and not loading, animating the thumb smoothly if motion is enabled.</summary>
    public bool Toggle()
    {
        if (_disabled || _loading) return false;
        _checked = !_checked;
        SyncState(animateThumb: true);

        if (IsMountedAlive && MountedArena is not null)
        {
            var theme = CurrentTheme;
            _ = Wave.Trigger(MountedArena, RootNode, in theme, theme.Alias.ColorPrimary, Animations, _disabled, _loading);
        }

        CheckedChanged?.Invoke(_checked);
        return true;
    }

    /// <summary>Applies an explicit <see cref="SwitchToken"/> (e.g. from <see cref="SwitchTokenPatch"/>).</summary>
    public void ApplyTheme(
        NodeArena arena,
        in ResolvedTheme theme,
        in SwitchToken token,
        StyleSheetCache cache,
        uint componentTokenHash = 0u)
    {
        ArgumentNullException.ThrowIfNull(arena);
        ArgumentNullException.ThrowIfNull(cache);
        if (RootNode.IsNone || !arena.IsAlive(RootNode)) return;

        RecordTheme(in theme);
        _activeToken = token;
        _hasToken = true;

        var handle = cache.GetOrCreate(in theme, AntSwitchStyles.StyleKey, in token, componentTokenHash, AntSwitchStyles.Generate);
        if (cache.TryGetSheet(handle, out var sheet) && sheet is not null)
        {
            ActiveStyleSheet = sheet;
            StyleResolver.RegisterScopedStyleSheet(arena, sheet);
        }

        ApplyThumbPosition(arena, animate: false, in token);
        StyleResolver.ResolveTree(arena, RootNode);
    }

    partial void OnBuilding(ref ComponentMountContext ctx, ref DisposableBag disposables) => AttachArena(ctx.Arena);

    partial void OnBuilt(ref ComponentMountContext ctx, NodeId rootNode, ref DisposableBag disposables)
    {
        var trackNode = rootNode;
        var arena = ctx.Arena;
        var extTable = LayoutStyleTable.For(arena);
        ref var trackExt = ref extTable.GetMut(arena, trackNode);
        trackExt.Position = PositionType.Relative;

        _innerTextNode = ctx.CreateText(trackNode, GetCurrentInnerText(), "ant-switch-inner");
        StyleResolver.SetNodeScope(arena, _innerTextNode, AntSwitchStyles.StyleKey.ScopeId);
        arena.ToggleClass(_innerTextNode, AntSwitchStyles.ClassInner, true);

        _thumbNode = ctx.CreateElement(ElementTag.Div, "ant-switch-handle");
        StyleResolver.SetNodeScope(arena, _thumbNode, AntSwitchStyles.StyleKey.ScopeId);
        arena.ToggleClass(_thumbNode, AntSwitchStyles.ClassHandle, true);
        arena.AppendChild(trackNode, _thumbNode);

        var token = GetEffectiveToken();
        ApplyVisualClasses(arena, trackNode);
        ApplyThumbPosition(arena, animate: false, in token);

        void HandleClick(RoutedEvent evt)
        {
            if (_disabled || _loading) return;
            evt.StopPropagation();
            _ = Toggle();
        }

        void HandleKeyDown(RoutedEvent evt)
        {
            if (_disabled || _loading) return;
            var key = (VirtualKey)evt.KeyCode;
            if (key is VirtualKey.Space or VirtualKey.Enter)
            {
                evt.PreventDefault();
                _ = Toggle();
            }
        }

        arena.AddEventListener(trackNode, EventKind.Click, HandleClick);
        arena.AddEventListener(trackNode, EventKind.KeyDown, HandleKeyDown);
        disposables.Add(new ActionDisposable(() =>
        {
            if (arena.IsAlive(trackNode))
            {
                arena.RemoveEventListener(trackNode, EventKind.Click, HandleClick);
                arena.RemoveEventListener(trackNode, EventKind.KeyDown, HandleKeyDown);
            }
        }));

        BindConfigThemeIfPresent(arena, trackNode, ref disposables);
    }

    protected override void RegisterOwnStyleSheet(
        NodeArena arena,
        in ResolvedTheme theme,
        StyleSheetCache cache,
        ConfigProvider? config)
    {
        var patch = config?.ComponentOverrides.Switch ?? default;
        var token = SwitchToken.FromAlias(theme.Alias, in patch);
        _activeToken = token;
        _hasToken = true;

        var handle = cache.GetOrCreate(in theme, AntSwitchStyles.StyleKey, in token, patch.GetHash(), AntSwitchStyles.Generate);
        if (cache.TryGetSheet(handle, out var sheet) && sheet is not null)
        {
            ActiveStyleSheet = sheet;
            StyleResolver.RegisterScopedStyleSheet(arena, sheet);
        }

        if (!RootNode.IsNone && arena.IsAlive(RootNode))
        {
            ApplyThumbPosition(arena, animate: false, in token);
        }
    }

    protected override void OnUnmounting()
    {
        if (MountedArena is not null)
        {
            Wave.Cancel(MountedArena, Animations);
            if (!_thumbNode.IsNone)
            {
                var anim = Animations ?? StyleResolver.GetAnimationController(MountedArena);
                anim?.CancelTransitions(_thumbNode);
            }
        }
        Wave.Detach();
        _thumbNode = NodeId.None;
        _innerTextNode = NodeId.None;
        base.OnUnmounting();
    }

    private SwitchToken GetEffectiveToken()
        => _hasToken ? _activeToken : SwitchToken.FromAlias(CurrentTheme.Alias);

    private string GetCurrentInnerText()
        => _checked ? (_checkedText ?? string.Empty) : (_uncheckedText ?? string.Empty);

    private void SyncInnerText()
    {
        if (MountedArena is { } arena && !_innerTextNode.IsNone && arena.IsAlive(_innerTextNode))
        {
            arena.SetText(_innerTextNode, GetCurrentInnerText());
        }
    }

    private void SyncState(bool animateThumb)
    {
        if (!IsMountedAlive || MountedArena is null) return;
        var token = GetEffectiveToken();
        var liveThumbX = !_thumbNode.IsNone && MountedArena.IsAlive(_thumbNode)
            ? MountedArena.GetVisualStyle(_thumbNode).TranslateX
            : 0f;
        ApplyVisualClasses(MountedArena, RootNode);
        SyncInnerText();
        StyleResolver.ResolveTree(MountedArena, RootNode);
        ApplyThumbPosition(MountedArena, animateThumb, in token, liveThumbX);
    }

    private void ApplyVisualClasses(NodeArena arena, NodeId trackNode)
    {
        arena.SetStateFlag(trackNode, ElementStateFlags.Checked, _checked);
        arena.SetStateFlag(trackNode, ElementStateFlags.Disabled, _disabled);
        arena.SetStateFlag(trackNode, ElementStateFlags.Loading, _loading);
        arena.ToggleClass(trackNode, AntSwitchStyles.ClassChecked, _checked);
        arena.ToggleClass(trackNode, AntSwitchStyles.ClassSmall, _size == AntSwitchSize.Small);
        arena.ToggleClass(trackNode, AntSwitchStyles.ClassDisabled, _disabled);
        arena.ToggleClass(trackNode, AntSwitchStyles.ClassLoading, _loading);

        if (!_thumbNode.IsNone && arena.IsAlive(_thumbNode))
        {
            arena.ToggleClass(_thumbNode, AntSwitchStyles.ClassHandleSmall, _size == AntSwitchSize.Small);
        }

        var innerText = GetCurrentInnerText();
        ApplyRootSemantics(
            arena,
            trackNode,
            role: SemanticsRole.CheckBox,
            name: string.IsNullOrEmpty(innerText) ? "Switch" : innerText,
            helpText: "Switch",
            isEnabled: !_disabled && !_loading,
            isFocusable: !_disabled && !_loading,
            isChecked: _checked);
    }

    private void ApplyThumbPosition(NodeArena arena, bool animate, in SwitchToken token, float? fromXOverride = null)
    {
        if (_thumbNode.IsNone || !arena.IsAlive(_thumbNode)) return;

        var extTable = LayoutStyleTable.For(arena);
        ref var thumbExt = ref extTable.GetMut(arena, _thumbNode);
        thumbExt.Position = PositionType.Absolute;
        thumbExt.InsetTop = LayoutLength.Px(token.TrackPadding);
        thumbExt.InsetLeft = LayoutLength.Px(token.TrackPadding);

        var targetX = TargetThumbTranslateX;
        var theme = CurrentTheme;
        var anim = Animations ?? StyleResolver.GetAnimationController(arena);
        var shouldAnimate = animate
            && theme.Alias.Map.Seed.Motion
            && anim is not null
            && anim.MotionEnabled
            && token.MotionDurationMs > 0;

        if (shouldAnimate)
        {
            var currentX = fromXOverride ?? arena.GetVisualStyle(_thumbNode).TranslateX;
            // Record final inline target so StyleResolver never resets TranslateX after transition ends,
            // then drive smooth CompositorOnly interpolation from currentX -> targetX.
            StyleResolver.SetInlineTransform(arena, _thumbNode, targetX, 0f, 1f);
            _ = anim!.StartTransition(
                arena,
                _thumbNode,
                AnimatableProperty.TranslateX,
                from: currentX,
                to: targetX,
                durationMs: token.MotionDurationMs,
                easing: CssEasing.MotionEaseInOut);
        }
        else
        {
            anim?.CancelTransitions(_thumbNode, AnimatableProperty.TranslateX);
            StyleResolver.SetInlineTransform(arena, _thumbNode, targetX, 0f, 1f);
        }
    }
}
