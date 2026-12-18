using System.Globalization;
using WowUI.Core;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.ArcDesign;

/// <summary>
/// Collapsible AI chain-of-thought reasoning panel (<c>ArcReasoningBlock.wowui</c> + <c>ArcReasoningBlock.wowui.cs</c>)
/// displaying live streaming state, reasoning duration, token budget badge, and expandable thought transcript.
/// </summary>
public partial class ArcReasoningBlock
{
    /// <summary>Formatted duration string (e.g. <c>4.2s</c>).</summary>
    public string DurationLabel => ArcAiHelper.FormatDurationSeconds(DurationSeconds);

    /// <summary>Formatted token count string (e.g. <c>640 tok</c>).</summary>
    public string TokenLabel => $"{ArcAiHelper.FormatTokenCount(TokenCount)} tok";

    /// <summary>Toggles <see cref="Expanded"/> state and notifies <see cref="OnExpandedChange"/>.</summary>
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
            _ = Title;
            _ = Expanded;
            _ = Streaming;
            _ = DurationSeconds;
            _ = TokenCount;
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
        var state = Streaming ? "Streaming" : (Expanded ? "Expanded" : "Collapsed");
        var detail = TokenCount > 0
            ? string.Create(CultureInfo.InvariantCulture, $"{state}, {TokenCount} tokens")
            : state;
        ApplyRootSemantics(
            arena,
            rootNode,
            role: SemanticsRole.Group,
            name: !string.IsNullOrEmpty(Title) ? Title : "Reasoning",
            value: detail);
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
