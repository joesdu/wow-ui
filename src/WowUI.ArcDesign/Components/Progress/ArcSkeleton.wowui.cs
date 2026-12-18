using WowUI.Core;
using WowUI.Layout;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.ArcDesign;

/// <summary>Placeholder geometry preset for <see cref="ArcSkeleton"/>.</summary>
public enum ArcSkeletonVariant : byte
{
    Text = 0,
    Rect = 1,
    Circle = 2,
    Card = 3
}

/// <summary>
/// Loading placeholder shimmer skeleton (<c>ArcSkeleton.wowui</c> + <c>ArcSkeleton.wowui.cs</c>)
/// supporting Text lines, Rect blocks, Circle avatars, and Card layouts with motion-respecting pulse animation.
/// </summary>
public partial class ArcSkeleton
{
    internal readonly record struct SkeletonRow(int Index, float WidthPercent);

    private static readonly KeyframeAnimation ShimmerKeyframes = new(
        "arc-skeleton-shimmer",
        [
            new KeyframeStop(0f) { Opacity = 1f },
            new KeyframeStop(0.5f) { Opacity = 0.42f },
            new KeyframeStop(1f) { Opacity = 1f }
        ]);

    private NodeId _linesContainerNode = NodeId.None;

    /// <summary>Optional <see cref="AnimationController"/> driving the shimmer pulse animation.</summary>
    public AnimationController? Animations { get; set; }

    private CssLength EffectiveRectWidth => WidthPx.HasValue && WidthPx.Value > 0f
        ? CssLength.Px(WidthPx.Value)
        : CssLength.Percent(100f);

    private float EffectiveRectHeight => HeightPx.HasValue && HeightPx.Value > 0f ? HeightPx.Value : 80f;

    private float EffectiveCircleSize => WidthPx.HasValue && WidthPx.Value > 0f
        ? WidthPx.Value
        : (HeightPx.HasValue && HeightPx.Value > 0f ? HeightPx.Value : 40f);

    private CssLength EffectiveCardWidth => WidthPx.HasValue && WidthPx.Value > 0f
        ? CssLength.Px(WidthPx.Value)
        : CssLength.Percent(100f);

    private CssLength EffectiveTextWidth => WidthPx.HasValue && WidthPx.Value > 0f
        ? CssLength.Px(WidthPx.Value)
        : CssLength.Percent(100f);

    private float EffectiveLineHeight => HeightPx.HasValue && HeightPx.Value > 0f ? HeightPx.Value : 12f;

    internal IReadOnlyList<SkeletonRow> LineRows
    {
        get
        {
            var count = Math.Clamp(Lines, 1, 24);
            var rows = new SkeletonRow[count];
            for (var i = 0; i < count; i++)
            {
                var pct = count > 1 && i == count - 1 ? 65f : 100f;
                rows[i] = new SkeletonRow(i, pct);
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
            _ = Variant;
            _ = Lines;
            _ = Animated;
            if (arena.IsAlive(rootNode))
            {
                SyncLineWidths(arena);
                SyncShimmerAnimation(arena, rootNode);
                SyncSemantics(arena, rootNode);
            }
        }, scheduler));

        disposables.Add(new ActionDisposable(() =>
        {
            (Animations ?? StyleResolver.GetAnimationController(arena))?.CancelAnimation(rootNode, ShimmerKeyframes.Name);
            _linesContainerNode = NodeId.None;
        }));

        BindConfigThemeIfPresent(arena, rootNode, ref disposables);
    }

    protected override void RegisterOwnStyleSheet(
        NodeArena arena,
        in ResolvedTheme theme,
        StyleSheetCache cache,
        ArcConfigProvider? config)
    {
        var global = ResolveArcToken(in theme, config, out var patchHash);
        var token = ArcProgressToken.FromGlobal(in global);
        ActiveStyleSheet = RegisterGeneratedStyleSheet(arena, in theme, in token, cache, patchHash);
        if (!RootNode.IsNone && arena.IsAlive(RootNode))
        {
            SyncLineWidths(arena);
            SyncShimmerAnimation(arena, RootNode);
        }
    }

    protected override void SyncSemantics(NodeArena arena, NodeId rootNode)
    {
        ApplyRootSemantics(
            arena,
            rootNode,
            role: SemanticsRole.Group,
            name: AmbientLocale.LoadingText);
    }

    private void SyncLineWidths(NodeArena arena)
    {
        if (_linesContainerNode.IsNone || !arena.IsAlive(_linesContainerNode)) return;
        var lines = new List<NodeId>(Math.Max(1, Lines));
        var child = arena.GetTopology(_linesContainerNode).FirstChild;
        while (!child.IsNone)
        {
            if (arena.IsAlive(child) && arena.GetTag(child) == ElementTag.Div)
            {
                lines.Add(child);
            }
            child = arena.GetTopology(child).NextSibling;
        }

        for (var i = 0; i < lines.Count; i++)
        {
            var pct = lines.Count > 1 && i == lines.Count - 1 ? 65f : 100f;
            LayoutStyleTable.Edit(arena, lines[i]).Width = LayoutLength.Percent(pct);
        }
    }

    private void SyncShimmerAnimation(NodeArena arena, NodeId node)
    {
        var controller = Animations ?? StyleResolver.GetAnimationController(arena);
        if (controller is null || !arena.IsAlive(node)) return;

        if (Animated && CurrentTheme.Alias.Map.Seed.Motion)
        {
            var spec = new AnimationSpec(
                ShimmerKeyframes.Name,
                durationMs: 1400f,
                delayMs: 0f,
                easing: CssEasing.EaseInOut,
                iterationCount: float.PositiveInfinity);
            controller.StartAnimation(arena, node, ShimmerKeyframes, spec);
        }
        else
        {
            controller.CancelAnimation(node, ShimmerKeyframes.Name);
        }
    }
}
