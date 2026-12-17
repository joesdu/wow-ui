using WowUI.Core;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.AntDesign;

/// <summary>Avatar shape inside <see cref="AntSkeleton"/>.</summary>
public enum AntSkeletonAvatarShape : byte
{
    Circle = 0,
    Square = 1
}

/// <summary>Standalone skeleton placeholder variant.</summary>
public enum AntSkeletonVariant : byte
{
    Default = 0,
    Button = 1,
    Input = 2,
    Avatar = 3,
    Image = 4
}

/// <summary>
/// Ant Design v5 Skeleton (<c>AntSkeleton.wowui</c> + <c>AntSkeleton.wowui.cs</c>)
/// supporting Avatar/Title/Paragraph placeholders, standalone Button/Input/Avatar/Image variants,
/// and <see cref="Active"/> pulse shimmer driven by <see cref="AnimationController"/>.
/// </summary>
public partial class AntSkeleton
{
    internal readonly record struct SkeletonLine(int Index, CssLength WidthLength);

    private static readonly KeyframeAnimation PulseKeyframes = new(
        "ant-skeleton-pulse",
        [
            new KeyframeStop(0f) { Opacity = 1f },
            new KeyframeStop(0.5f) { Opacity = 0.45f },
            new KeyframeStop(1f) { Opacity = 1f }
        ]);

    private NodeId _skeletonRoot = NodeId.None;

    /// <summary>Optional <see cref="AnimationController"/> driving the <see cref="Active"/> shimmer pulse.</summary>
    public AnimationController? Animations { get; set; }

    /// <summary>Root node of the skeleton container.</summary>
    public NodeId SkeletonRoot => _skeletonRoot;

    internal IReadOnlyList<SkeletonLine> ParagraphRowIndices
    {
        get
        {
            var count = Math.Max(0, ParagraphRows);
            var arr = new SkeletonLine[count];
            for (var i = 0; i < count; i++)
            {
                var pct = (count > 1 && i == count - 1) ? 61f : 100f;
                arr[i] = new SkeletonLine(i, CssLength.Percent(pct));
            }
            return arr;
        }
    }

    partial void OnBuilding(ref ComponentMountContext ctx, ref DisposableBag disposables) => AttachArena(ctx.Arena);

    partial void OnBuilt(ref ComponentMountContext ctx, NodeId rootNode, ref DisposableBag disposables)
    {
        var arena = ctx.Arena;
        var scheduler = ReactiveScheduler.Current;
        disposables.Add(new ReactiveEffect(() =>
        {
            if (arena.IsAlive(rootNode)) SyncPulseAnimation(arena, rootNode);
        }, scheduler));

        disposables.Add(new ActionDisposable(() =>
        {
            Animations?.CancelAnimation(rootNode, PulseKeyframes.Name);
        }));

        BindConfigThemeIfPresent(arena, rootNode, ref disposables);
    }

    protected override void RegisterOwnStyleSheet(NodeArena arena, in ResolvedTheme theme, StyleSheetCache cache, ConfigProvider? config)
    {
        var token = SkeletonToken.FromAlias(theme.Alias);
        ActiveStyleSheet = RegisterGeneratedStyleSheet(arena, in theme, in token, cache, 0u);
        if (!RootNode.IsNone && arena.IsAlive(RootNode)) SyncPulseAnimation(arena, RootNode);
    }

    private void SyncPulseAnimation(NodeArena arena, NodeId node)
    {
        var controller = Animations;
        if (controller is null) return;
        if (Loading && Active && CurrentTheme.Alias.Map.Seed.Motion)
        {
            var spec = new AnimationSpec(
                PulseKeyframes.Name,
                durationMs: 1400f,
                delayMs: 0f,
                easing: CssEasing.EaseInOut,
                iterationCount: float.PositiveInfinity);
            controller.StartAnimation(arena, node, PulseKeyframes, spec);
        }
        else
        {
            controller.CancelAnimation(node, PulseKeyframes.Name);
        }
    }
}
