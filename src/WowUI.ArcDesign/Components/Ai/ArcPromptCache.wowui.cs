using System.Globalization;
using WowUI.Core;
using WowUI.Layout;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.ArcDesign;

/// <summary>
/// Prompt-cache hit-rate and cost-savings telemetry card (<c>ArcPromptCache.wowui</c> + <c>ArcPromptCache.wowui.cs</c>)
/// presenting cached vs uncached token ratios, live hit-rate meter, TTL pill, and USD savings readout.
/// </summary>
public partial class ArcPromptCache
{
    private NodeId _hitFillNode = NodeId.None;

    /// <summary>Total tokens evaluated (<see cref="CachedTokens"/> + <see cref="UncachedTokens"/>).</summary>
    public int TotalTokens => Math.Max(0, CachedTokens) + Math.Max(0, UncachedTokens);

    /// <summary>Cache hit rate percentage in <c>[0, 100]</c>.</summary>
    public double HitRatePercent => TotalTokens > 0
        ? Math.Clamp(Math.Max(0, CachedTokens) * 100.0 / TotalTokens, 0.0, 100.0)
        : 0.0;

    private string HitRateLabel =>
        string.Create(CultureInfo.InvariantCulture, $"{HitRatePercent:0.#}%");

    private string SavingsLabel => $"Saved {ArcAiHelper.FormatUsd(SavedCostUsd)}";

    private string CachedLabel => $"{ArcAiHelper.FormatTokenCount(CachedTokens)} tok";

    private string UncachedLabel => $"{ArcAiHelper.FormatTokenCount(UncachedTokens)} tok";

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
            _ = CachedTokens;
            _ = UncachedTokens;
            _ = SavedCostUsd;
            _ = TtlLabel;
            SyncFillBar(arena);
            SyncSemantics(arena, rootNode);
        }, scheduler));

        disposables.Add(new ActionDisposable(() => _hitFillNode = NodeId.None));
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
        SyncFillBar(arena);
    }

    protected override void SyncSemantics(NodeArena arena, NodeId rootNode)
    {
        ApplyRootSemantics(
            arena,
            rootNode,
            role: SemanticsRole.Group,
            name: !string.IsNullOrEmpty(Title) ? Title : "Prompt cache",
            value: $"{HitRateLabel} hit rate, {SavingsLabel}");
    }

    private void SyncFillBar(NodeArena arena)
    {
        if (_hitFillNode.IsNone || !arena.IsAlive(_hitFillNode)) return;
        LayoutStyleTable.Edit(arena, _hitFillNode).Width = LayoutLength.Percent((float)HitRatePercent);
        arena.MarkDirty(_hitFillNode, DirtyFlags.Layout | DirtyFlags.Paint);
    }
}
