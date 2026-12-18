using WowUI.Core;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.ArcDesign;

/// <summary>
/// Monthly/Annual pricing toggle switch with discount badge (<c>ArcBillingToggle.wowui</c> + <c>ArcBillingToggle.wowui.cs</c>),
/// featuring clickable billing cycle labels, spring-animated pill switch track, and keyboard Left/Right/Space/Enter support.
/// </summary>
public partial class ArcBillingToggle
{
    private NodeId _thumbNode = NodeId.None;
    private ArcToggleToken _activeToken;
    private bool _hasToken;
    private bool _hasInitialThumbSync;

    /// <summary>Optional <see cref="AnimationController"/> driving the switch thumb slide.</summary>
    public AnimationController? Animations { get; set; }

    /// <summary>True when either <see cref="Disabled"/> or the ambient <see cref="ArcThemeProvider"/> is disabled.</summary>
    public bool EffectiveDisabled => Disabled || AmbientDisabled;

    /// <summary>Target compositor <c>TranslateX</c> offset for the switch thumb.</summary>
    public float TargetThumbTranslateX
    {
        get
        {
            if (!IsAnnual) return 0f;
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

    /// <summary>Sets <see cref="IsAnnual"/> when enabled and raises <see cref="OnChange"/> if changed.</summary>
    public bool SetAnnual(bool isAnnual)
    {
        if (EffectiveDisabled || IsAnnual == isAnnual) return false;
        IsAnnual = isAnnual;
        SyncThumbPosition(animate: true);
        OnChange?.Invoke(isAnnual);
        return true;
    }

    /// <summary>Selects Monthly billing (<c>IsAnnual = false</c>).</summary>
    public void SelectMonthly() => _ = SetAnnual(false);

    /// <summary>Selects Annual billing (<c>IsAnnual = true</c>).</summary>
    public void SelectAnnual() => _ = SetAnnual(true);

    /// <summary>Toggles between Monthly and Annual billing.</summary>
    public bool Toggle() => SetAnnual(!IsAnnual);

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
            var annual = IsAnnual;
            _ = Size;
            SyncThumbPosition(animate: _hasInitialThumbSync);
            _hasInitialThumbSync = true;

            ApplyRootSemantics(
                arena,
                rootNode,
                role: SemanticsRole.Group,
                name: "Billing Cycle",
                value: annual ? AnnualLabel : MonthlyLabel,
                helpText: string.IsNullOrEmpty(BadgeText) ? null : BadgeText,
                isEnabled: !EffectiveDisabled);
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

    private void HandleToggleClick() => _ = Toggle();

    private void HandleKeyDown(RoutedEvent evt)
    {
        if (EffectiveDisabled) return;
        var key = (VirtualKey)evt.KeyCode;
        if (key == VirtualKey.Left)
        {
            evt.PreventDefault();
            _ = SetAnnual(false);
        }
        else if (key == VirtualKey.Right)
        {
            evt.PreventDefault();
            _ = SetAnnual(true);
        }
        else if (key is VirtualKey.Space or VirtualKey.Enter)
        {
            evt.PreventDefault();
            _ = Toggle();
        }
    }
}
