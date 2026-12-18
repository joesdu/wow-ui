using System.Globalization;
using WowUI.Core;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.ArcDesign;

/// <summary>
/// Split agent execution workspace screen (<c>ArcAgentWorkspaceScreen.wowui</c> + <c>ArcAgentWorkspaceScreen.wowui.cs</c>)
/// combining a task queue sidebar, live step-by-step execution trace with progress bar, and task output inspector.
/// </summary>
public partial class ArcAgentWorkspaceScreen
{
    internal sealed record IndexedTask(ArcWorkspaceTask Task, bool IsSelected);

    private IReadOnlyList<ArcWorkspaceTask> SafeTasks => Tasks ?? Array.Empty<ArcWorkspaceTask>();

    /// <summary>Currently active task matching <see cref="SelectedTaskId"/> or defaulting to the first task.</summary>
    public ArcWorkspaceTask? ActiveTask
    {
        get
        {
            var list = SafeTasks;
            if (list.Count == 0) return null;
            var targetId = SelectedTaskId;
            if (!string.IsNullOrEmpty(targetId))
            {
                for (var i = 0; i < list.Count; i++)
                {
                    if (string.Equals(list[i].Id, targetId, StringComparison.Ordinal))
                    {
                        return list[i];
                    }
                }
            }
            return list[0];
        }
    }

    internal IndexedTask[] IndexedTasks
    {
        get
        {
            var list = SafeTasks;
            var activeId = ActiveTask?.Id;
            var result = new IndexedTask[list.Count];
            for (var i = 0; i < list.Count; i++)
            {
                var task = list[i];
                result[i] = new IndexedTask(task, string.Equals(task.Id, activeId, StringComparison.Ordinal));
            }
            return result;
        }
    }

    private IReadOnlyList<ArcWorkspaceTraceStep> ActiveTraceSteps
        => ActiveTask?.Trace ?? Array.Empty<ArcWorkspaceTraceStep>();

    private string ActiveTaskId => ActiveTask?.Id ?? string.Empty;
    private string ActiveTaskTitle => ActiveTask?.Title ?? string.Empty;
    private ArcStatus ActiveTaskStatus => ActiveTask?.Status ?? ArcStatus.Default;
    private string ActiveTaskAssignee => ActiveTask?.Assignee ?? string.Empty;
    private string ActiveTaskOutput
        => string.IsNullOrWhiteSpace(ActiveTask?.Output) ? "No output emitted yet." : ActiveTask!.Output!;

    private float TraceProgressPercent
    {
        get
        {
            var steps = ActiveTraceSteps;
            if (steps.Count == 0)
            {
                return ActiveTask?.Status == ArcStatus.Success ? 100f : 0f;
            }
            var done = 0;
            for (var i = 0; i < steps.Count; i++)
            {
                if (steps[i].Status == ArcStatus.Success) done++;
            }
            return (done * 100f) / steps.Count;
        }
    }

    private string TraceSummaryLabel
    {
        get
        {
            var steps = ActiveTraceSteps;
            if (steps.Count == 0) return "0 steps";
            var done = 0;
            for (var i = 0; i < steps.Count; i++)
            {
                if (steps[i].Status == ArcStatus.Success) done++;
            }
            return string.Create(CultureInfo.InvariantCulture, $"{done}/{steps.Count} steps complete");
        }
    }

    private ArcStatus WorkspaceStatusTone
    {
        get
        {
            var s = StatusText ?? string.Empty;
            if (s.Contains("run", StringComparison.OrdinalIgnoreCase) || s.Contains("active", StringComparison.OrdinalIgnoreCase))
            {
                return ArcStatus.Info;
            }
            if (s.Contains("done", StringComparison.OrdinalIgnoreCase) || s.Contains("ready", StringComparison.OrdinalIgnoreCase) || s.Contains("ok", StringComparison.OrdinalIgnoreCase))
            {
                return ArcStatus.Success;
            }
            if (s.Contains("err", StringComparison.OrdinalIgnoreCase) || s.Contains("fail", StringComparison.OrdinalIgnoreCase))
            {
                return ArcStatus.Danger;
            }
            if (s.Contains("warn", StringComparison.OrdinalIgnoreCase) || s.Contains("wait", StringComparison.OrdinalIgnoreCase))
            {
                return ArcStatus.Warning;
            }
            return ArcStatus.Default;
        }
    }

    /// <summary>Selects task <paramref name="taskId"/> and invokes <see cref="OnSelectTask"/>.</summary>
    public void SelectTask(string taskId)
    {
        if (string.IsNullOrEmpty(taskId)) return;
        SelectedTaskId = taskId;
        OnSelectTask?.Invoke(taskId);
    }

    /// <summary>Invokes <see cref="OnRunTask"/> for the currently selected task.</summary>
    public void RunSelectedTask()
    {
        var active = ActiveTask;
        if (active is null) return;
        OnRunTask?.Invoke(active.Id);
    }

    private static string FormatStatusLabel(ArcStatus status) => status switch
    {
        ArcStatus.Info => "Running",
        ArcStatus.Success => "Done",
        ArcStatus.Warning => "Pending",
        ArcStatus.Danger => "Failed",
        _ => "Queued"
    };

    private static ArcIconName ResolveStepIcon(ArcStatus status) => status switch
    {
        ArcStatus.Success => ArcIconName.CircleCheck,
        ArcStatus.Info => ArcIconName.LoaderCircle,
        ArcStatus.Warning => ArcIconName.Clock,
        ArcStatus.Danger => ArcIconName.CircleAlert,
        _ => ArcIconName.CircleDot
    };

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
            _ = WorkspaceTitle;
            _ = StatusText;
            _ = SelectedTaskId;
            SyncSemantics(arena, rootNode);
        }, scheduler));

        BindConfigThemeIfPresent(arena, rootNode, ref disposables);
    }

    protected override void SyncSemantics(NodeArena arena, NodeId rootNode)
    {
        ApplyRootSemantics(
            arena,
            rootNode,
            role: SemanticsRole.Group,
            name: string.IsNullOrWhiteSpace(WorkspaceTitle) ? "Agent Workspace" : WorkspaceTitle,
            value: ActiveTask?.Title ?? StatusText,
            helpText: AgentName);
    }

    protected override void RegisterOwnStyleSheet(
        NodeArena arena,
        in ResolvedTheme theme,
        StyleSheetCache cache,
        ArcConfigProvider? config)
    {
        var token = ArcBlockToken.FromTheme(in theme, config, out var patchHash);
        ActiveStyleSheet = RegisterGeneratedStyleSheet(arena, in theme, in token, cache, patchHash);
    }
}
