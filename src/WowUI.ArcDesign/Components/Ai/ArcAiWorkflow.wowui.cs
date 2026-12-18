using System.Globalization;
using WowUI.Core;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.ArcDesign;

/// <summary>
/// Compact multi-stage AI pipeline step strip (<c>ArcAiWorkflow.wowui</c> + <c>ArcAiWorkflow.wowui.cs</c>)
/// displaying connected stage nodes, live running badges, per-stage durations, and clickable stage selection.
/// </summary>
public partial class ArcAiWorkflow
{
    internal readonly record struct WorkflowStageRow(
        string RowKey,
        int Index,
        ArcAiWorkflowStage Stage,
        bool IsActive,
        bool IsLast,
        ArcIconName StatusIcon,
        string? DurationLabel);

    private string StagePositionLabel
    {
        get
        {
            var count = Stages?.Count ?? 0;
            if (count == 0) return "0 stages";
            var clamped = Math.Clamp(ActiveStageIndex, 0, count - 1) + 1;
            return string.Create(CultureInfo.InvariantCulture, $"Stage {clamped} of {count}");
        }
    }

    internal WorkflowStageRow[] StageRows
    {
        get
        {
            var src = Stages;
            if (src is null || src.Count == 0) return Array.Empty<WorkflowStageRow>();
            var active = ActiveStageIndex;
            var rows = new WorkflowStageRow[src.Count];
            for (var i = 0; i < src.Count; i++)
            {
                var st = src[i];
                var icon = st.Status == ArcAgentStepStatus.Pending && st.Icon != ArcIconName.None
                    ? st.Icon
                    : ArcAiHelper.StepStatusIcon(st.Status);
                var dur = st.DurationMs.HasValue && st.DurationMs.Value > 0
                    ? ArcAiHelper.FormatDurationMs(st.DurationMs.Value)
                    : null;
                rows[i] = new WorkflowStageRow($"{i}:{st.Id}", i, st, i == active, i == src.Count - 1, icon, dur);
            }
            return rows;
        }
    }

    /// <summary>Selects the workflow stage at <paramref name="index"/> and raises <see cref="OnSelectStage"/>.</summary>
    public bool SelectStage(int index)
    {
        var src = Stages;
        if (src is null || index < 0 || index >= src.Count) return false;
        ActiveStageIndex = index;
        OnSelectStage?.Invoke(src[index], index);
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
            _ = Title;
            _ = Stages;
            _ = ActiveStageIndex;
            _ = Running;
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
        ApplyRootSemantics(
            arena,
            rootNode,
            role: SemanticsRole.List,
            name: !string.IsNullOrEmpty(Title) ? Title : "AI Workflow",
            value: $"{StagePositionLabel}, {(Running ? "Running" : "Idle")}");
    }

    private void HandleStageKeyDown(RoutedEvent evt, int index)
    {
        var vk = (VirtualKey)evt.KeyCode;
        if (vk is VirtualKey.Enter or VirtualKey.Space)
        {
            evt.PreventDefault();
            _ = SelectStage(index);
        }
    }
}
