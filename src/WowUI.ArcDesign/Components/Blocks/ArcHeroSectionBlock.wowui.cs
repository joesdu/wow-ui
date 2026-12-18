using WowUI.Core;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.ArcDesign;

/// <summary>
/// Marketing hero section banner (<c>ArcHeroSectionBlock.wowui</c> + <c>ArcHeroSectionBlock.wowui.cs</c>)
/// featuring an eyebrow badge, display headline, body subtitle, primary/secondary CTA buttons,
/// and a 3-column proof metric strip.
/// </summary>
public partial class ArcHeroSectionBlock
{
    internal sealed record IndexedHeroMetric(int Index, ArcHeroMetric Metric);

    private static readonly ArcHeroMetric[] DefaultMetrics =
    [
        new("99.99%", "Production Uptime"),
        new("120 FPS", "GPU Impeller Frame Pacing"),
        new("Zero AOT", "Reflection-Free Footprint")
    ];

    internal IndexedHeroMetric[] IndexedMetrics
    {
        get
        {
            var src = Metrics is { Count: > 0 } ? Metrics : DefaultMetrics;
            var result = new IndexedHeroMetric[src.Count];
            for (var i = 0; i < src.Count; i++)
            {
                result[i] = new IndexedHeroMetric(i, src[i]);
            }
            return result;
        }
    }

    /// <summary>Invokes <see cref="OnPrimaryClick"/>.</summary>
    public void TriggerPrimary() => OnPrimaryClick?.Invoke();

    /// <summary>Invokes <see cref="OnSecondaryClick"/>.</summary>
    public void TriggerSecondary() => OnSecondaryClick?.Invoke();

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
            _ = Headline;
            _ = Eyebrow;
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
            name: string.IsNullOrWhiteSpace(Headline) ? "Hero Section" : Headline,
            helpText: Subtitle);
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
