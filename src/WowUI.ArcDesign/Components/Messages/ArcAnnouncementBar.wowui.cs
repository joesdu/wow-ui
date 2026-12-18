using WowUI.Core;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.ArcDesign;

/// <summary>
/// Arc Design top-of-page announcement strip (<c>ArcAnnouncementBar.wowui</c> + <c>ArcAnnouncementBar.wowui.cs</c>)
/// featuring semantic status tone, inline CTA action button, and optional dismissal.
/// </summary>
public partial class ArcAnnouncementBar
{
    private readonly ArcScopedState<bool> _uncontrolledDismissed = new(false);

    /// <summary>Effective dismissed state (controlled <see cref="Dismissed"/> or internal state).</summary>
    public bool IsDismissed => Dismissed ?? _uncontrolledDismissed.Value;

    private ArcIconName StatusIcon => Status switch
    {
        ArcStatus.Success => ArcIconName.CircleCheck,
        ArcStatus.Warning => ArcIconName.TriangleAlert,
        ArcStatus.Danger => ArcIconName.CircleAlert,
        ArcStatus.Info => ArcIconName.Info,
        _ => ArcIconName.Bell
    };

    /// <summary>Invokes the announcement bar CTA callback (<see cref="OnAction"/>).</summary>
    public void TriggerAction() => OnAction?.Invoke();

    /// <summary>Dismisses the announcement strip and invokes <see cref="OnDismiss"/>.</summary>
    public void Dismiss()
    {
        if (IsDismissed) return;
        if (!Dismissed.HasValue)
        {
            _uncontrolledDismissed.Value = true;
        }
        OnDismiss?.Invoke();
    }

    partial void OnBuilding(ref ComponentMountContext ctx, ref DisposableBag disposables)
    {
        AttachArena(ctx.Arena);
        _uncontrolledDismissed.Attach(ref disposables);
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
                name: !string.IsNullOrEmpty(Text) ? Text : "Announcement",
                isHidden: IsDismissed);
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
