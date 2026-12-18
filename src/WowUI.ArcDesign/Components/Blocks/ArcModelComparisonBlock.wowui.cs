using System.Globalization;
using WowUI.Core;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.ArcDesign;

/// <summary>
/// Side-by-side AI model response comparison grid (<c>ArcModelComparisonBlock.wowui</c> + <c>ArcModelComparisonBlock.wowui.cs</c>)
/// featuring an evaluation prompt banner, paired response surfaces with winner highlighting,
/// character/word statistics, and head-to-head voting controls (<see cref="ArcModelWinner"/>).
/// </summary>
public partial class ArcModelComparisonBlock
{
    private string ResolvedPrompt => string.IsNullOrWhiteSpace(Prompt) ? "No prompt provided." : Prompt;
    private string ResolvedLeftResponse => string.IsNullOrWhiteSpace(LeftResponse) ? "Waiting for response..." : LeftResponse;
    private string ResolvedRightResponse => string.IsNullOrWhiteSpace(RightResponse) ? "Waiting for response..." : RightResponse;
    private string LeftVoteLabel => $"Prefer {LeftModel}";
    private string RightVoteLabel => $"Prefer {RightModel}";
    private string LeftStats => FormatResponseStats(LeftResponse);
    private string RightStats => FormatResponseStats(RightResponse);

    private string VerdictLabel => Winner switch
    {
        ArcModelWinner.Left => $"{LeftModel} wins",
        ArcModelWinner.Right => $"{RightModel} wins",
        ArcModelWinner.Tie => "Tie",
        _ => "Unvoted"
    };

    private ArcStatus VerdictStatus => Winner switch
    {
        ArcModelWinner.Left or ArcModelWinner.Right => ArcStatus.Success,
        ArcModelWinner.Tie => ArcStatus.Info,
        _ => ArcStatus.Default
    };

    /// <summary>Records <paramref name="verdict"/> as the current <see cref="Winner"/> and invokes <see cref="OnVote"/>.</summary>
    public void Vote(ArcModelWinner verdict)
    {
        Winner = verdict;
        OnVote?.Invoke(verdict);
    }

    private static string FormatResponseStats(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return "0 words · 0 chars";
        var chars = text.Length;
        var words = 0;
        var inWord = false;
        for (var i = 0; i < text.Length; i++)
        {
            var ws = char.IsWhiteSpace(text[i]);
            if (!ws && !inWord)
            {
                words++;
                inWord = true;
            }
            else if (ws)
            {
                inWord = false;
            }
        }
        return string.Create(CultureInfo.InvariantCulture, $"{words} words · {chars} chars");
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
            _ = LeftModel;
            _ = RightModel;
            _ = Winner;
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
            name: $"Model Comparison: {LeftModel} vs {RightModel}",
            value: VerdictLabel);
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
