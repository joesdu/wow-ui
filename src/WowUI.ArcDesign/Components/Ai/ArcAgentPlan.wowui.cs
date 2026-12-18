using System.Globalization;
using WowUI.Core;
using WowUI.Layout;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.ArcDesign;

/// <summary>
/// Structured multi-step AI agent execution plan (<c>ArcAgentPlan.wowui</c> + <c>ArcAgentPlan.wowui.cs</c>)
/// rendering Pending/Running/Done/Failed states, progress bar, tool pills, elapsed durations, and clickable step inspection.
/// </summary>
public partial class ArcAgentPlan
{
    internal readonly record struct PlanStepRow(ArcAgentPlanStep Step, bool IsLast, string? DurationLabel);

    private NodeId _progressFillNode = NodeId.None;

    /// <summary>Count of steps currently in <see cref="ArcAgentStepStatus.Done"/>.</summary>
    public int CompletedCount
    {
        get
        {
            var src = Steps;
            if (src is null || src.Count == 0) return 0;
            var count = 0;
            for (var i = 0; i < src.Count; i++)
            {
                if (src[i].Status == ArcAgentStepStatus.Done) count++;
            }
            return count;
        }
    }

    /// <summary>Total number of steps in the plan.</summary>
    public int TotalCount => Steps?.Count ?? 0;

    /// <summary>Completion progress percentage in <c>[0, 100]</c>.</summary>
    public float ProgressPercent
    {
        get
        {
            var total = TotalCount;
            return total > 0 ? Math.Clamp(CompletedCount * 100f / total, 0f, 100f) : 0f;
        }
    }

    private bool AllDone => TotalCount > 0 && CompletedCount >= TotalCount;

    private bool HasFailed
    {
        get
        {
            var src = Steps;
            if (src is null) return false;
            for (var i = 0; i < src.Count; i++)
            {
                if (src[i].Status == ArcAgentStepStatus.Failed) return true;
            }
            return false;
        }
    }

    private string ProgressSummary =>
        string.Create(CultureInfo.InvariantCulture, $"{CompletedCount}/{TotalCount} done");

    internal PlanStepRow[] StepRows
    {
        get
        {
            var src = Steps;
            if (src is null || src.Count == 0) return Array.Empty<PlanStepRow>();
            var rows = new PlanStepRow[src.Count];
            for (var i = 0; i < src.Count; i++)
            {
                var step = src[i];
                var dur = step.DurationMs.HasValue && step.DurationMs.Value > 0
                    ? ArcAiHelper.FormatDurationMs(step.DurationMs.Value)
                    : null;
                rows[i] = new PlanStepRow(step, i == src.Count - 1, dur);
            }
            return rows;
        }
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
            _ = Steps;
            _ = Title;
            _ = Compact;
            SyncProgressFill(arena);
            SyncSemantics(arena, rootNode);
        }, scheduler));

        disposables.Add(new ActionDisposable(() => _progressFillNode = NodeId.None));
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
        SyncProgressFill(arena);
    }

    protected override void SyncSemantics(NodeArena arena, NodeId rootNode)
    {
        ApplyRootSemantics(
            arena,
            rootNode,
            role: SemanticsRole.List,
            name: !string.IsNullOrEmpty(Title) ? Title : "Agent plan",
            value: ProgressSummary);
    }

    private void SyncProgressFill(NodeArena arena)
    {
        if (_progressFillNode.IsNone || !arena.IsAlive(_progressFillNode)) return;
        LayoutStyleTable.Edit(arena, _progressFillNode).Width = LayoutLength.Percent(ProgressPercent);
        arena.MarkDirty(_progressFillNode, DirtyFlags.Layout | DirtyFlags.Paint);
    }

    private void HandleStepClick(ArcAgentPlanStep step) => OnStepClick?.Invoke(step);

    private void HandleStepKeyDown(RoutedEvent evt, ArcAgentPlanStep step)
    {
        var vk = (VirtualKey)evt.KeyCode;
        if (vk is VirtualKey.Enter or VirtualKey.Space)
        {
            evt.PreventDefault();
            OnStepClick?.Invoke(step);
        }
    }
}
