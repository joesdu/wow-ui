using WowUI.Core;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.ArcDesign;

/// <summary>
/// Arc Design pill switch (<c>ArcSwitch.wowui</c> + <c>ArcSwitch.wowui.cs</c>) featuring
/// <c>RadiusPill</c> track &amp; circular thumb, smooth <c>CompositorOnly</c> <c>TranslateX</c> spring slide
/// (snapping immediately when motion is disabled), <see cref="Loading"/> spinner, and keyboard Space/Enter toggling.
/// </summary>
public partial class ArcSwitch
{
    private NodeId _thumbNode = NodeId.None;
    private ArcToggleToken _activeToken;
    private bool _hasToken;
    private bool _hasInitialThumbSync;

    /// <summary>Optional <see cref="AnimationController"/> driving the thumb slide transition.</summary>
    public AnimationController? Animations { get; set; }

    /// <summary>Sliding circular thumb node.</summary>
    public NodeId ThumbNode => _thumbNode;

    /// <summary>True when either <see cref="Disabled"/> or the ambient <see cref="ArcThemeProvider"/> is disabled.</summary>
    public bool EffectiveDisabled => Disabled || AmbientDisabled;

    /// <summary>Target compositor <c>TranslateX</c> offset of <see cref="ThumbNode"/> for current state and size.</summary>
    public float TargetThumbTranslateX
    {
        get
        {
            if (!Checked) return 0f;
            var token = GetEffectiveToken();
            var (trackW, thumbW) = Size switch
            {
                ArcControlSize.Small => (token.SwitchWidthSM, token.SwitchThumbSM),
                ArcControlSize.Large => (token.SwitchWidthLG, token.SwitchThumbLG),
                _ => (token.SwitchWidthMD, token.SwitchThumbMD)
            };
            return MathF.Max(0f, trackW - thumbW - token.SwitchPadding * 2f);
        }
    }

    private float ResolvedSpinnerSize => Size switch
    {
        ArcControlSize.Small => 9f,
        ArcControlSize.Large => 14f,
        _ => 11f
    };

    /// <summary>Toggles <see cref="Checked"/> when enabled and not loading, animating the thumb and invoking <see cref="OnChange"/>.</summary>
    public bool Toggle()
    {
        if (EffectiveDisabled || Loading) return false;
        var next = !Checked;
        Checked = next;
        SyncThumbPosition(animate: true);
        OnChange?.Invoke(next);
        return true;
    }

    partial void OnBuilding(ref ComponentMountContext ctx, ref DisposableBag disposables)
    {
        AttachArena(ctx.Arena);
        _hasInitialThumbSync = false;
    }

    partial void OnBuilt(ref ComponentMountContext ctx, NodeId rootNode, ref DisposableBag disposables)
    {
        var arena = ctx.Arena;
        var scheduler = ReactiveScheduler.Current;

        disposables.Add(new ReactiveEffect(() =>
        {
            if (!arena.IsAlive(rootNode)) return;
            var isChecked = Checked;
            _ = Size;
            SyncThumbPosition(animate: _hasInitialThumbSync);
            _hasInitialThumbSync = true;

            // WowUI SemanticsRole represents switches via CheckBox with helpText "Switch" (matching AntSwitch).
            var help = string.IsNullOrEmpty(Description) ? "Switch" : $"Switch: {Description}";
            ApplyRootSemantics(
                arena,
                rootNode,
                role: SemanticsRole.CheckBox,
                name: string.IsNullOrEmpty(Label) ? "Switch" : Label,
                helpText: help,
                isEnabled: !EffectiveDisabled && !Loading,
                isFocusable: !EffectiveDisabled && !Loading,
                isChecked: isChecked);
        }, scheduler));

        disposables.Add(new ActionDisposable(() =>
        {
            if (!_thumbNode.IsNone && arena.IsAlive(_thumbNode))
            {
                var anim = Animations ?? StyleResolver.GetAnimationController(arena);
                anim?.CancelTransitions(_thumbNode);
            }
            _hasInitialThumbSync = false;
        }));

        BindConfigThemeIfPresent(arena, rootNode, ref disposables);
    }

    protected override void RegisterOwnStyleSheet(
        NodeArena arena,
        in ResolvedTheme theme,
        StyleSheetCache cache,
        ArcConfigProvider? config)
    {
        var patch = config?.GlobalTokenOverride ?? default;
        var token = ArcToggleToken.FromAlias(theme.Alias, in patch);
        _activeToken = token;
        _hasToken = true;
        ActiveStyleSheet = RegisterGeneratedStyleSheet(arena, in theme, in token, cache, patch.GetHash());
        if (!RootNode.IsNone && arena.IsAlive(RootNode))
        {
            SyncThumbPosition(animate: false);
        }
    }

    private ArcToggleToken GetEffectiveToken()
        => _hasToken ? _activeToken : ArcToggleToken.FromAlias(CurrentTheme.Alias);

    private void SyncThumbPosition(bool animate)
    {
        if (MountedArena is not { } arena || _thumbNode.IsNone || !arena.IsAlive(_thumbNode)) return;
        var token = GetEffectiveToken();
        var targetX = TargetThumbTranslateX;
        var currentX = arena.GetVisualStyle(_thumbNode).TranslateX;
        var anim = Animations ?? StyleResolver.GetAnimationController(arena);
        var shouldAnimate = animate
            && CurrentTheme.Alias.Map.Seed.Motion
            && anim is not null
            && anim.MotionEnabled
            && token.MotionDurationMs > 0
            && MathF.Abs(currentX - targetX) > 0.01f;

        if (shouldAnimate)
        {
            StyleResolver.SetInlineTransform(arena, _thumbNode, targetX, 0f, 1f);
            _ = anim!.StartTransition(
                arena,
                _thumbNode,
                AnimatableProperty.TranslateX,
                from: currentX,
                to: targetX,
                durationMs: token.MotionDurationMs,
                easing: ArcEasings.SpringSnappy);
        }
        else
        {
            anim?.CancelTransitions(_thumbNode, AnimatableProperty.TranslateX);
            StyleResolver.SetInlineTransform(arena, _thumbNode, targetX, 0f, 1f);
        }
    }

    private void HandleClick(RoutedEvent evt)
    {
        if (EffectiveDisabled || Loading) return;
        evt.StopPropagation();
        _ = Toggle();
    }

    private void HandleKeyDown(RoutedEvent evt)
    {
        if (EffectiveDisabled || Loading) return;
        var key = (VirtualKey)evt.KeyCode;
        if (key is VirtualKey.Space or VirtualKey.Enter)
        {
            evt.PreventDefault();
            _ = Toggle();
        }
    }
}
