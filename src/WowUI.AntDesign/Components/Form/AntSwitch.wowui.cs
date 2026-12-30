using WowUI.Core;
using WowUI.Layout;
using WowUI.Platform.Abstractions;
using WowUI.Rendering.Abstractions;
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
    private SwitchToken _activeToken;
    private bool _hasToken;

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
        get;
        set { if (field == value) return; field = value; SyncState(animateThumb: false); }
    }

    /// <summary>Marks the switch as loading (dims opacity, blocks toggles, suppresses wave).</summary>
    public bool Loading
    {
        get;
        set { if (field == value) return; field = value; SyncState(animateThumb: false); }
    }

    /// <summary>Track/handle size preset (<c>Default</c> or <c>Small</c>).</summary>
    public AntSwitchSize Size
    {
        get;
        set { if (field == value) return; field = value; SyncState(animateThumb: false); }
    } = AntSwitchSize.Default;

    /// <summary>Optional text label displayed inside the track when <see cref="Checked"/> is <see langword="true"/>.</summary>
    public string? CheckedText
    {
        get;
        set { field = value; HandleInnerTextChanged(); }
    }

    /// <summary>Optional text label displayed inside the track when <see cref="Checked"/> is <see langword="false"/>.</summary>
    public string? UncheckedText
    {
        get;
        set { field = value; HandleInnerTextChanged(); }
    }

    /// <summary>Sliding circular thumb handle node (animated via <see cref="AnimatableProperty.TranslateX"/>).</summary>
    public NodeId ThumbNode { get; private set; } = NodeId.None;

    /// <summary>Inner checked/unchecked text label node.</summary>
    public NodeId InnerTextNode { get; private set; } = NodeId.None;

    /// <summary>Target compositor <c>TranslateX</c> offset of <see cref="ThumbNode"/> for the current state and size.</summary>
    public float TargetThumbTranslateX
    {
        get
        {
            if (!_checked) return 0f;
            var token = GetEffectiveToken();
            var trackW = ResolveTrackWidth(in token);
            var handleW = Size == AntSwitchSize.Small ? token.HandleSizeSM : token.HandleSize;
            return MathF.Max(0f, trackW - handleW - (token.TrackPadding * 2f));
        }
    }

    /// <summary>Callback invoked when the user toggles <see cref="Checked"/>.</summary>
    public Action<bool>? CheckedChanged { get; set; }

    /// <summary>Toggles <see cref="Checked"/> when enabled and not loading, animating the thumb smoothly if motion is enabled.</summary>
    public bool Toggle()
    {
        if (Disabled || Loading) return false;
        _checked = !_checked;
        SyncState(animateThumb: true);

        if (IsMountedAlive && MountedArena is not null)
        {
            var theme = CurrentTheme;
            _ = Wave.Trigger(MountedArena, RootNode, in theme, theme.Alias.ColorPrimary, Animations, Disabled, Loading);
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

        SyncInnerTextLayout(arena, in token);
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

        InnerTextNode = ctx.CreateText(trackNode, GetCurrentInnerText(), "ant-switch-inner");
        StyleResolver.SetNodeScope(arena, InnerTextNode, AntSwitchStyles.StyleKey.ScopeId);
        arena.ToggleClass(InnerTextNode, AntSwitchStyles.ClassInner, true);

        ThumbNode = ctx.CreateElement(ElementTag.Div, "ant-switch-handle");
        StyleResolver.SetNodeScope(arena, ThumbNode, AntSwitchStyles.StyleKey.ScopeId);
        arena.ToggleClass(ThumbNode, AntSwitchStyles.ClassHandle, true);
        arena.AppendChild(trackNode, ThumbNode);

        var token = GetEffectiveToken();
        ApplyVisualClasses(arena, trackNode);
        SyncInnerTextLayout(arena, in token);
        ApplyThumbPosition(arena, animate: false, in token);

        void HandleClick(RoutedEvent evt)
        {
            if (Disabled || Loading) return;
            evt.StopPropagation();
            _ = Toggle();
        }

        void HandleKeyDown(RoutedEvent evt)
        {
            if (Disabled || Loading) return;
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
            SyncInnerTextLayout(arena, in token);
            ApplyThumbPosition(arena, animate: false, in token);
        }
    }

    protected override void OnUnmounting()
    {
        if (MountedArena is not null)
        {
            Wave.Cancel(MountedArena, Animations);
            if (!ThumbNode.IsNone)
            {
                var anim = Animations ?? StyleResolver.GetAnimationController(MountedArena);
                anim?.CancelTransitions(ThumbNode);
            }
        }
        Wave.Detach();
        ThumbNode = NodeId.None;
        InnerTextNode = NodeId.None;
        base.OnUnmounting();
    }

    private SwitchToken GetEffectiveToken()
        => _hasToken ? _activeToken : SwitchToken.FromAlias(CurrentTheme.Alias);

    private string GetCurrentInnerText()
        => _checked ? (CheckedText ?? string.Empty) : (UncheckedText ?? string.Empty);

    private void HandleInnerTextChanged()
    {
        SyncInnerText();
        if (IsMountedAlive && MountedArena is { } arena)
        {
            // The track may have changed width, which moves the checked thumb position.
            var token = GetEffectiveToken();
            ApplyThumbPosition(arena, animate: false, in token);
        }
    }

    private void SyncInnerText()
    {
        if (MountedArena is { } arena && !InnerTextNode.IsNone && arena.IsAlive(InnerTextNode))
        {
            arena.SetText(InnerTextNode, GetCurrentInnerText());
            var token = GetEffectiveToken();
            SyncInnerTextLayout(arena, in token);
        }
    }

    private void SyncInnerTextLayout(NodeArena arena, in SwitchToken token)
    {
        if (RootNode.IsNone || !arena.IsAlive(RootNode) || InnerTextNode.IsNone || !arena.IsAlive(InnerTextNode))
        {
            return;
        }
        var text = GetCurrentInnerText();
        // Auto would fall back to the fixed stylesheet width (and could stretch in a column), so labelled tracks get an explicit width.
        var trackWidth = LayoutLength.Px(ResolveTrackWidth(in token));
        ref var trackExt = ref LayoutStyleTable.Edit(arena, RootNode);
        trackExt.MinWidth = trackWidth;
        trackExt.Width = HasInnerText ? trackWidth : LayoutLength.Auto;
        if (text.Length > 0)
        {
            var nearThumb = ResolveNearThumbMargin(in token);
            var farEdge = token.InnerMinMargin;
            StyleResolver.SetInlineStyle(arena, InnerTextNode, new StyleDeclaration
            {
                Padding = _checked
                    ? new EdgeInsets(0f, nearThumb, 0f, farEdge)
                    : new EdgeInsets(0f, farEdge, 0f, nearThumb),
                WhiteSpace = CssWhiteSpace.NoWrap
            });
        }
        else
        {
            StyleResolver.ClearInlineStyle(arena, InnerTextNode);
        }
    }

    private bool HasInnerText => !string.IsNullOrEmpty(CheckedText) || !string.IsNullOrEmpty(UncheckedText);

    private float ResolveNearThumbMargin(in SwitchToken token)
        => Size == AntSwitchSize.Small ? MathF.Max(18f, token.InnerMaxMargin - 6f) : token.InnerMaxMargin;

    /// <summary>
    /// Track width that fits the wider of both labels, so toggling never resizes the switch. Measured up front instead of read back
    /// from layout because the thumb target must be known before the first frame and while a slide starts.
    /// </summary>
    private float ResolveTrackWidth(in SwitchToken token)
    {
        var minWidth = Size == AntSwitchSize.Small ? token.TrackMinWidthSM : token.TrackMinWidth;
        if (!HasInnerText)
        {
            return minWidth;
        }

        var fontSize = token.Alias.FontSizeSM;
        var labelWidth = MathF.Max(MeasureLabel(CheckedText, fontSize), MeasureLabel(UncheckedText, fontSize));
        return MathF.Max(minWidth, MathF.Ceiling(labelWidth + ResolveNearThumbMargin(in token) + token.InnerMinMargin));
    }

    private float MeasureLabel(string? label, float fontSize)
    {
        if (string.IsNullOrEmpty(label))
        {
            return 0f;
        }

        ITextMeasurer measurer = EstimatedTextMeasurer.Instance;
        if (MountedArena is { } arena)
        {
            measurer = NodeImageBinding.TryGetPipeline(arena)?.TextMeasurer
                ?? InputServicesAmbient.TryGetTextMeasurer(arena)
                ?? EstimatedTextMeasurer.Instance;
        }
        var request = new TextMeasureRequest(label, fontSize);
        return measurer.Measure(in request).Width;
    }

    private void SyncState(bool animateThumb)
    {
        if (!IsMountedAlive || MountedArena is null) return;
        var token = GetEffectiveToken();
        var liveThumbX = !ThumbNode.IsNone && MountedArena.IsAlive(ThumbNode)
            ? MountedArena.GetVisualStyle(ThumbNode).TranslateX
            : 0f;
        ApplyVisualClasses(MountedArena, RootNode);
        SyncInnerText();
        StyleResolver.ResolveTree(MountedArena, RootNode);
        ApplyThumbPosition(MountedArena, animateThumb, in token, liveThumbX);
    }

    private void ApplyVisualClasses(NodeArena arena, NodeId trackNode)
    {
        arena.SetStateFlag(trackNode, ElementStateFlags.Checked, _checked);
        arena.SetStateFlag(trackNode, ElementStateFlags.Disabled, Disabled);
        arena.SetStateFlag(trackNode, ElementStateFlags.Loading, Loading);
        arena.ToggleClass(trackNode, AntSwitchStyles.ClassChecked, _checked);
        arena.ToggleClass(trackNode, AntSwitchStyles.ClassSmall, Size == AntSwitchSize.Small);
        arena.ToggleClass(trackNode, AntSwitchStyles.ClassDisabled, Disabled);
        arena.ToggleClass(trackNode, AntSwitchStyles.ClassLoading, Loading);

        if (!ThumbNode.IsNone && arena.IsAlive(ThumbNode))
        {
            arena.ToggleClass(ThumbNode, AntSwitchStyles.ClassHandleSmall, Size == AntSwitchSize.Small);
        }

        var innerText = GetCurrentInnerText();
        ApplyRootSemantics(
            arena,
            trackNode,
            role: SemanticsRole.CheckBox,
            name: string.IsNullOrEmpty(innerText) ? "Switch" : innerText,
            helpText: "Switch",
            isEnabled: !Disabled && !Loading,
            isFocusable: !Disabled && !Loading,
            isChecked: _checked);
    }

    private void ApplyThumbPosition(NodeArena arena, bool animate, in SwitchToken token, float? fromXOverride = null)
    {
        if (ThumbNode.IsNone || !arena.IsAlive(ThumbNode)) return;

        var extTable = LayoutStyleTable.For(arena);
        ref var thumbExt = ref extTable.GetMut(arena, ThumbNode);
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
            var currentX = fromXOverride ?? arena.GetVisualStyle(ThumbNode).TranslateX;
            // Record final inline target so StyleResolver never resets TranslateX after transition ends,
            // then drive smooth CompositorOnly interpolation from currentX -> targetX.
            StyleResolver.SetInlineTransform(arena, ThumbNode, targetX, 0f, 1f);
            _ = anim!.StartTransition(
                arena,
                ThumbNode,
                AnimatableProperty.TranslateX,
                from: currentX,
                to: targetX,
                durationMs: token.MotionDurationMs,
                easing: CssEasing.MotionEaseInOut);
        }
        else
        {
            anim?.CancelTransitions(ThumbNode, AnimatableProperty.TranslateX);
            StyleResolver.SetInlineTransform(arena, ThumbNode, targetX, 0f, 1f);
        }
    }
}
