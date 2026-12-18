using WowUI.Core;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.ArcDesign;

/// <summary>
/// Multi-stage state morphing action button (<c>ArcActionMorph.wowui</c> + <c>ArcActionMorph.wowui.cs</c>)
/// transitioning smoothly across <see cref="ArcActionMorphState.Idle"/>, <see cref="ArcActionMorphState.Running"/>,
/// <see cref="ArcActionMorphState.Done"/>, and <see cref="ArcActionMorphState.Error"/> stages with state-matched icons and tones.
/// </summary>
public partial class ArcActionMorph
{
    /// <summary>Visible label corresponding to the current <see cref="State"/>.</summary>
    public string ActiveLabel => State switch
    {
        ArcActionMorphState.Running => RunningLabel,
        ArcActionMorphState.Done => DoneLabel,
        ArcActionMorphState.Error => ErrorLabel,
        _ => IdleLabel
    };

    private ArcIconName ActiveIcon => State switch
    {
        ArcActionMorphState.Running => ArcIconName.LoaderCircle,
        ArcActionMorphState.Done => ArcIconName.Check,
        ArcActionMorphState.Error => ArcIconName.CircleAlert,
        _ => ArcIconName.Zap
    };

    /// <summary>Triggers the action when not already running and invokes <see cref="OnTrigger"/>.</summary>
    public void Trigger()
    {
        if (State == ArcActionMorphState.Running) return;
        OnTrigger?.Invoke();
    }

    /// <summary>Transitions directly to <paramref name="nextState"/>.</summary>
    public void SetState(ArcActionMorphState nextState) => State = nextState;

    /// <summary>Resets the button back to <see cref="ArcActionMorphState.Idle"/>.</summary>
    public void Reset() => State = ArcActionMorphState.Idle;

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
            _ = State;
            _ = IdleLabel;
            _ = RunningLabel;
            _ = DoneLabel;
            _ = ErrorLabel;
            SyncSemantics(arena, rootNode);
        }, scheduler));

        BindConfigThemeIfPresent(arena, rootNode, ref disposables);
    }

    protected override void RegisterOwnStyleSheet(
        NodeArena arena,
        in ResolvedTheme theme,
        StyleSheetCache cache,
        ArcConfigProvider? config)
    {
        var token = ArcSpecialToken.FromTheme(in theme, config, out var patchHash);
        ActiveStyleSheet = RegisterGeneratedStyleSheet(arena, in theme, in token, cache, patchHash);
    }

    protected override void SyncSemantics(NodeArena arena, NodeId rootNode)
    {
        var enabled = State != ArcActionMorphState.Running;
        ApplyRootSemantics(
            arena,
            rootNode,
            role: SemanticsRole.Button,
            name: ActiveLabel,
            value: State.ToString(),
            isEnabled: enabled,
            isFocusable: enabled);
    }

    private void HandleKeyDown(RoutedEvent evt)
    {
        var key = (VirtualKey)evt.KeyCode;
        if (key == VirtualKey.Enter || key == VirtualKey.Space)
        {
            evt.PreventDefault();
            Trigger();
        }
    }
}
