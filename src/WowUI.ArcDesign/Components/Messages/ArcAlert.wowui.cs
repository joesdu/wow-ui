using WowUI.Core;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.ArcDesign;

/// <summary>
/// Arc Design inline status alert banner (<c>ArcAlert.wowui</c> + <c>ArcAlert.wowui.cs</c>)
/// supporting semantic status tones, Lucide icons, <c>slot="action"</c>, and controlled/uncontrolled dismissal.
/// </summary>
public partial class ArcAlert
{
    private readonly ArcScopedState<bool> _uncontrolledDismissed = new(false);

    /// <summary>Effective dismissed state (controlled <see cref="Dismissed"/> or internal state).</summary>
    public bool IsDismissed => Dismissed ?? _uncontrolledDismissed.Value;

    /// <summary>Optional custom trailing action slot synchronized with <c>slot="action"</c>.</summary>
    public WowSlot? ActionSlot
    {
        get => GetSlot("action");
        set => SetSlot("action", value);
    }

    private ArcIconName StatusIcon => Status switch
    {
        ArcStatus.Success => ArcIconName.CircleCheck,
        ArcStatus.Warning => ArcIconName.TriangleAlert,
        ArcStatus.Danger => ArcIconName.CircleAlert,
        ArcStatus.Info => ArcIconName.Info,
        _ => ArcIconName.Sparkles
    };

    /// <summary>Dismisses the alert and invokes <see cref="OnClose"/>.</summary>
    public void Dismiss()
    {
        if (IsDismissed) return;
        if (!Dismissed.HasValue)
        {
            _uncontrolledDismissed.Value = true;
        }
        OnClose?.Invoke();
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
                name: !string.IsNullOrEmpty(Title) ? Title : "Alert",
                helpText: Description,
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
