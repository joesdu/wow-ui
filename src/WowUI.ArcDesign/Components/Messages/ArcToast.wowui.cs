using WowUI.Core;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.ArcDesign;

/// <summary>
/// Arc Design single toast notification card (<c>ArcToast.wowui</c> + <c>ArcToast.wowui.cs</c>)
/// featuring semantic accent stripe, Lucide status icon, title, optional description, action button, and close button.
/// </summary>
public partial class ArcToast
{
    private ArcIconName StatusIcon => Status switch
    {
        ArcStatus.Success => ArcIconName.CircleCheck,
        ArcStatus.Warning => ArcIconName.TriangleAlert,
        ArcStatus.Danger => ArcIconName.CircleAlert,
        ArcStatus.Info => ArcIconName.Info,
        _ => ArcIconName.Bell
    };

    /// <summary>Invokes the toast action callback (<see cref="OnAction"/>).</summary>
    public void InvokeAction() => OnAction?.Invoke();

    /// <summary>Invokes the toast dismissal callback (<see cref="OnClose"/>).</summary>
    public void Close() => OnClose?.Invoke();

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
            ApplyRootSemantics(
                arena,
                rootNode,
                role: SemanticsRole.Group,
                name: !string.IsNullOrEmpty(Title) ? Title : "Notification",
                value: !string.IsNullOrEmpty(Id) ? Id : null,
                helpText: Description);
        }, scheduler));

        BindConfigThemeIfPresent(arena, rootNode, ref disposables);
    }

    protected override void RegisterOwnStyleSheet(
        NodeArena arena,
        in ResolvedTheme theme,
        StyleSheetCache cache,
        ArcConfigProvider? config)
    {
        var global = ResolveArcToken(in theme, config, out var patchHash);
        var token = ArcMessageToken.FromGlobal(in global);
        ActiveStyleSheet = RegisterGeneratedStyleSheet(arena, in theme, in token, cache, patchHash);
    }
}
