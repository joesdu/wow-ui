using WowUI.Core;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.ArcDesign;

/// <summary>
/// Visual multi-agent delegation card (<c>ArcAgentHandoff.wowui</c> + <c>ArcAgentHandoff.wowui.cs</c>)
/// presenting source-to-target agent routing, transfer reason, status pill, context summary, and inspection trigger.
/// </summary>
public partial class ArcAgentHandoff
{
    /// <summary>Human-readable label for the current handoff <see cref="Status"/>.</summary>
    public string StatusLabel => ArcAiHelper.StepStatusLabel(Status);

    private string FromDisplay => string.IsNullOrWhiteSpace(FromAgent) ? "Primary Agent" : FromAgent;

    private string ToDisplay => string.IsNullOrWhiteSpace(ToAgent) ? "Specialist Agent" : ToAgent;

    private string FromInitials => ExtractInitials(FromDisplay);

    private string ToInitials => ExtractInitials(ToDisplay);

    /// <summary>Invokes <see cref="OnInspect"/> to inspect the transferred handoff payload.</summary>
    public void Inspect() => OnInspect?.Invoke();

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
            _ = FromAgent;
            _ = ToAgent;
            _ = Reason;
            _ = Status;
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
            name: $"Agent handoff from {FromDisplay} to {ToDisplay}",
            value: StatusLabel);
    }

    private void HandleInspectKeyDown(RoutedEvent evt)
    {
        var vk = (VirtualKey)evt.KeyCode;
        if (vk is VirtualKey.Enter or VirtualKey.Space)
        {
            evt.PreventDefault();
            Inspect();
        }
    }

    private static string ExtractInitials(string name)
    {
        var trimmed = name.Trim();
        if (trimmed.Length == 0) return "A";
        var first = char.ToUpperInvariant(trimmed[0]);
        var spaceIdx = trimmed.IndexOf(' ');
        if (spaceIdx > 0 && spaceIdx + 1 < trimmed.Length)
        {
            var second = char.ToUpperInvariant(trimmed[spaceIdx + 1]);
            return $"{first}{second}";
        }
        return new string(first, 1);
    }
}
