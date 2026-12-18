using WowUI.Core;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.ArcDesign;

/// <summary>
/// Stateful animated icon morph button (<c>ArcIconMorph.wowui</c> + <c>ArcIconMorph.wowui.cs</c>)
/// transitioning between <see cref="FromIcon"/> and <see cref="ToIcon"/> based on <see cref="Active"/>
/// with spring-eased GPU compositor morph motion when motion is enabled.
/// </summary>
public partial class ArcIconMorph
{
    private NodeId _stageNode = NodeId.None;

    /// <summary>Optional <see cref="AnimationController"/> driving the morph transition.</summary>
    public AnimationController? Animations { get; set; }

    /// <summary>True when either <see cref="Disabled"/> or the ambient <see cref="ArcThemeProvider"/> is disabled.</summary>
    public bool EffectiveDisabled => Disabled || AmbientDisabled;

    private float ResolvedIconSize => Size switch
    {
        ArcControlSize.Small => 14f,
        ArcControlSize.Large => 20f,
        _ => 16f
    };

    /// <summary>Toggles <see cref="Active"/> when enabled, plays the morph motion, and raises <see cref="OnToggle"/>.</summary>
    public bool Toggle()
    {
        if (EffectiveDisabled) return false;
        var next = !Active;
        Active = next;
        TriggerMorphMotion(next);
        OnToggle?.Invoke(next);
        return true;
    }

    partial void OnBuilding(ref ComponentMountContext ctx, ref DisposableBag disposables)
    {
        AttachArena(ctx.Arena);
    }

    partial void OnBuilt(ref ComponentMountContext ctx, NodeId rootNode, ref DisposableBag disposables)
    {
        var arena = ctx.Arena;
        var scheduler = ReactiveScheduler.Current;

        disposables.Add(new ReactiveEffect(() =>
        {
            if (!arena.IsAlive(rootNode)) return;
            ApplyRootSemantics(
                arena,
                rootNode,
                role: SemanticsRole.Button,
                name: Active ? ToIcon.ToString() : FromIcon.ToString(),
                isEnabled: !EffectiveDisabled,
                isFocusable: !EffectiveDisabled,
                isChecked: Active);
        }, scheduler));

        disposables.Add(new ActionDisposable(() =>
        {
            if (!_stageNode.IsNone && arena.IsAlive(_stageNode))
            {
                var anim = Animations ?? StyleResolver.GetAnimationController(arena);
                anim?.CancelTransitions(_stageNode);
            }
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
        var token = ArcButtonToken.FromAlias(theme.Alias, in patch);
        ActiveStyleSheet = RegisterGeneratedStyleSheet(arena, in theme, in token, cache, patch.GetHash());
    }

    private void TriggerMorphMotion(bool enteringActive)
    {
        if (MountedArena is not { } arena || _stageNode.IsNone || !arena.IsAlive(_stageNode)) return;
        var theme = CurrentTheme;
        if (!theme.Alias.Map.Seed.Motion) return;

        var anim = Animations ?? StyleResolver.GetAnimationController(arena);
        if (anim is null || !anim.MotionEnabled) return;

        var durationMs = CurrentArcToken.DurationFastMs;
        if (durationMs <= 0) return;

        _ = anim.StartTransition(
            arena,
            _stageNode,
            AnimatableProperty.RotationDeg,
            from: enteringActive ? -45f : 45f,
            to: 0f,
            durationMs: durationMs,
            easing: ArcEasings.SpringMorph);
    }

    private void HandleClick() => _ = Toggle();

    private void HandleKeyDown(RoutedEvent evt)
    {
        if (EffectiveDisabled) return;
        var key = (VirtualKey)evt.KeyCode;
        if (key is VirtualKey.Enter or VirtualKey.Space)
        {
            evt.PreventDefault();
            _ = Toggle();
        }
    }
}
