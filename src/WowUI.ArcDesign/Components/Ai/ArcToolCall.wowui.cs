using WowUI.Core;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.ArcDesign;

/// <summary>
/// Collapsible AI tool invocation inspector (<c>ArcToolCall.wowui</c> + <c>ArcToolCall.wowui.cs</c>)
/// presenting tool name, execution status badge, elapsed latency, JSON arguments block, and output preview.
/// </summary>
public partial class ArcToolCall
{
    /// <summary>Human-readable label for the tool's <see cref="Status"/>.</summary>
    public string StatusLabel => ArcAiHelper.StepStatusLabel(Status);

    /// <summary>Formatted tool invocation latency.</summary>
    public string DurationLabel => ArcAiHelper.FormatDurationMs(DurationMs);

    private string DisplayToolName => string.IsNullOrWhiteSpace(ToolName) ? "tool_call" : ToolName;

    private string DisplayArguments => string.IsNullOrWhiteSpace(ArgumentsJson) ? "{}" : ArgumentsJson;

    /// <summary>Toggles <see cref="Expanded"/> state and raises <see cref="OnExpandedChange"/>.</summary>
    public void Toggle()
    {
        var next = !Expanded;
        Expanded = next;
        OnExpandedChange?.Invoke(next);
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
            _ = ToolName;
            _ = Status;
            _ = Expanded;
            _ = DurationMs;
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
            role: SemanticsRole.Group,
            name: $"Tool call {DisplayToolName}",
            value: StatusLabel);
    }

    private void HandleHeaderKeyDown(RoutedEvent evt)
    {
        var vk = (VirtualKey)evt.KeyCode;
        if (vk is VirtualKey.Enter or VirtualKey.Space)
        {
            evt.PreventDefault();
            Toggle();
        }
    }
}
