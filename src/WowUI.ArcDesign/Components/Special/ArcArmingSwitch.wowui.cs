using WowUI.Core;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.ArcDesign;

/// <summary>
/// Safety-guarded two-stage arm-then-fire control (<c>ArcArmingSwitch.wowui</c> + <c>ArcArmingSwitch.wowui.cs</c>)
/// requiring explicit <see cref="Arm"/> activation before <see cref="Fire"/> can execute <see cref="OnFire"/>.
/// </summary>
public partial class ArcArmingSwitch
{
    /// <summary>Engages the safety latch so <see cref="Fire"/> can be invoked.</summary>
    public void Arm()
    {
        if (Fired) return;
        Armed = true;
    }

    /// <summary>Disengages the safety latch and clears <see cref="Fired"/> state.</summary>
    public void Disarm()
    {
        Armed = false;
        Fired = false;
    }

    /// <summary>Fires the guarded action when <see cref="Armed"/> is true and not yet <see cref="Fired"/>.</summary>
    public void Fire()
    {
        if (!Armed || Fired) return;
        Fired = true;
        OnFire?.Invoke();
    }

    /// <summary>Toggles between armed and disarmed states.</summary>
    public void ToggleArm()
    {
        if (Armed) Disarm();
        else Arm();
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
            _ = Armed;
            _ = Fired;
            _ = ArmLabel;
            _ = FireLabel;
            _ = Danger;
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
        var state = Fired ? "Fired" : (Armed ? "Armed" : "Safe");
        ApplyRootSemantics(
            arena,
            rootNode,
            role: SemanticsRole.Group,
            name: FireLabel,
            value: state,
            isEnabled: true);
    }
}
