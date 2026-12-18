using WowUI.Core;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.ArcDesign;

/// <summary>
/// Live AI agent status pill (<c>ArcAgentStatus.wowui</c> + <c>ArcAgentStatus.wowui.cs</c>)
/// showing agent name, semantic phase badge, active tool chip, current activity summary, and elapsed timer.
/// </summary>
public partial class ArcAgentStatus
{
    /// <summary>Human-readable label for the active <see cref="Phase"/>.</summary>
    public string PhaseLabel => ArcAiHelper.PhaseLabel(Phase);

    /// <summary>Formatted elapsed duration text.</summary>
    public string ElapsedLabel => ArcAiHelper.FormatDurationMs(ElapsedMs);

    private bool IsSpinning => Phase == ArcAgentPhase.Running;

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
            _ = AgentName;
            _ = Phase;
            _ = ActivityText;
            _ = ElapsedMs;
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
        var token = ArcAiToken.FromTheme(in theme, config, out var patchHash);
        ActiveStyleSheet = RegisterGeneratedStyleSheet(arena, in theme, in token, cache, patchHash);
    }

    protected override void SyncSemantics(NodeArena arena, NodeId rootNode)
    {
        var summary = !string.IsNullOrEmpty(ActivityText)
            ? $"{PhaseLabel}: {ActivityText}"
            : PhaseLabel;
        ApplyRootSemantics(
            arena,
            rootNode,
            role: SemanticsRole.Group,
            name: !string.IsNullOrEmpty(AgentName) ? AgentName : "Agent status",
            value: summary);
    }

    private void HandleClick() => OnClick?.Invoke();
}
