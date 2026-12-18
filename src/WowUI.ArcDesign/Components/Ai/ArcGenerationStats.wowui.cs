using System.Globalization;
using WowUI.Core;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.ArcDesign;

/// <summary>
/// Compact LLM generation telemetry strip (<c>ArcGenerationStats.wowui</c> + <c>ArcGenerationStats.wowui.cs</c>)
/// displaying throughput (tokens/sec), time-to-first-token (TTFT ms), prompt/completion token counts, model badge, and estimated cost.
/// </summary>
public partial class ArcGenerationStats
{
    /// <summary>Total tokens across prompt and completion.</summary>
    public int TotalTokens => Math.Max(0, PromptTokens) + Math.Max(0, CompletionTokens);

    private string SpeedLabel
    {
        get
        {
            var tps = double.IsFinite(TokensPerSecond) && TokensPerSecond > 0.0 ? TokensPerSecond : 0.0;
            return string.Create(CultureInfo.InvariantCulture, $"{tps:0.#} tok/s");
        }
    }

    private string TtftLabel => ArcAiHelper.FormatDurationMs(TtftMs);

    private string TokenBreakdownLabel =>
        $"{ArcAiHelper.FormatTokenCount(PromptTokens)} in / {ArcAiHelper.FormatTokenCount(CompletionTokens)} out";

    private string CostLabel => ArcAiHelper.FormatUsd(EstimatedCostUsd);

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
            _ = TokensPerSecond;
            _ = TtftMs;
            _ = PromptTokens;
            _ = CompletionTokens;
            _ = EstimatedCostUsd;
            _ = ModelLabel;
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
            name: !string.IsNullOrEmpty(ModelLabel) ? $"Generation stats for {ModelLabel}" : "Generation stats",
            value: $"{SpeedLabel}, TTFT {TtftLabel}, {TokenBreakdownLabel}, {CostLabel}");
    }
}
