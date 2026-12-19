using WowUI.Core;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.ArcDesign;

/// <summary>
/// Native GPU vector icon component (<c>ArcIcon.wowui</c> + <c>ArcIcon.wowui.cs</c>) rendering any of
/// the built-in Lucide icons from <see cref="ArcIconCatalog"/> or an arbitrary SVG path via <see cref="VectorPathTable"/>.
/// Automatically inherits CSS <c>color</c> when <see cref="Color"/> is <see langword="null"/>.
/// </summary>
public partial class ArcIcon
{
    private static readonly KeyframeAnimation SpinKeyframes = new(
        "arc-icon-spin",
        [
            new KeyframeStop(0f) { RotationDeg = 0f },
            new KeyframeStop(1f) { RotationDeg = 360f }
        ]);

    /// <summary>Optional <see cref="AnimationController"/> driving <see cref="Spin"/> rotation.</summary>
    public AnimationController? Animations { get; set; }

    /// <summary>When true, renders a custom <see cref="SvgPath"/> as a filled shape instead of a stroked Lucide glyph.</summary>
    public bool Filled { get; set; }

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
            if (!arena.IsAlive(rootNode)) return;
            SyncVectorPath(arena, rootNode);
        }, scheduler));

        disposables.Add(new ReactiveEffect(() =>
        {
            if (!arena.IsAlive(rootNode)) return;
            SyncSpinAnimation(arena, rootNode);
        }, scheduler));

        disposables.Add(new ReactiveEffect(() =>
        {
            if (!arena.IsAlive(rootNode)) return;
            SyncSemantics(arena, rootNode);
        }, scheduler));

        disposables.Add(new ActionDisposable(() =>
        {
            if (arena.IsAlive(rootNode))
            {
                VectorPathTable.TryGetFor(arena)?.Clear(arena, rootNode);
            }
            Animations?.CancelAnimation(rootNode, SpinKeyframes.Name);
        }));

        BindConfigThemeIfPresent(arena, rootNode, ref disposables);
    }

    protected override void RegisterOwnStyleSheet(
        NodeArena arena,
        in ResolvedTheme theme,
        StyleSheetCache cache,
        ArcConfigProvider? config)
    {
        var token = ResolveArcToken(in theme, config, out var patchHash);
        ActiveStyleSheet = RegisterGeneratedStyleSheet(arena, in theme, in token, cache, patchHash);
        if (!RootNode.IsNone && arena.IsAlive(RootNode))
        {
            SyncVectorPath(arena, RootNode);
            SyncSpinAnimation(arena, RootNode);
        }
    }

    /// <inheritdoc />
    protected override void SyncSemantics(NodeArena arena, NodeId rootNode)
    {
        if (rootNode.IsNone || !arena.IsAlive(rootNode)) return;

        var isInteractive = OnClick is not null;
        var hasExplicitLabelOrRole = !string.IsNullOrWhiteSpace(AriaLabel) || AriaRole.HasValue;
        if (!isInteractive && !hasExplicitLabelOrRole)
        {
            ApplyRootSemantics(arena, rootNode, role: SemanticsRole.None, isHidden: true);
            return;
        }

        var fallbackName = Name != ArcIconName.None ? Name.ToString() : "Icon";
        ApplyRootSemantics(
            arena,
            rootNode,
            role: isInteractive ? SemanticsRole.Button : SemanticsRole.Group,
            name: fallbackName,
            isEnabled: true,
            isFocusable: isInteractive,
            isHidden: false);
    }

    private void HandleClick() => OnClick?.Invoke();

    private void SyncVectorPath(NodeArena arena, NodeId node)
    {
        var customSvg = SvgPath;
        var path = !string.IsNullOrWhiteSpace(customSvg)
            ? ArcIconCatalog.GetOrParseCustomSvg(customSvg)
            : ArcIconCatalog.GetPath(Name);

        if (path.VerbCount == 0)
        {
            VectorPathTable.TryGetFor(arena)?.Clear(arena, node);
            return;
        }

        var vb = ViewBoxSize > 0f ? ViewBoxSize : 24f;
        var stroke = StrokeWidth > 0f ? StrokeWidth : 1.75f;
        var explicitColor = Color;
        // When mounted standalone directly under Root in Dark mode without an enclosing styled component,
        // avoid rendering default #1F1F1F on a dark background; nested icons inherit parent CSS color (e.g. ArcButton primary foreground).
        if (!explicitColor.HasValue
            && CurrentTheme.Alias.Map.IsDark
            && arena.GetVisualStyle(node).TextColorRgba == NodeVisualStyle.Default.TextColorRgba)
        {
            var parent = arena.GetTopology(node).Parent;
            if (parent.IsNone || !arena.IsAlive(parent) || arena.GetTag(parent) == ElementTag.Root)
            {
                explicitColor = CurrentArcToken.Foreground;
            }
        }
        var layer = Filled
            ? new VectorPathLayer(
                path,
                ViewBoxWidth: vb,
                ViewBoxHeight: vb,
                FillRgba: explicitColor?.Packed ?? 0u,
                UseCurrentColorForFill: !explicitColor.HasValue,
                FillRule: VectorFillRule.NonZero)
            : new VectorPathLayer(
                path,
                ViewBoxWidth: vb,
                ViewBoxHeight: vb,
                FillRgba: 0u,
                UseCurrentColorForFill: false,
                StrokeRgba: explicitColor?.Packed ?? 0u,
                UseCurrentColorForStroke: !explicitColor.HasValue,
                StrokeWidth: stroke,
                FillRule: VectorFillRule.NonZero,
                StrokeCap: VectorStrokeCap.Round,
                StrokeJoin: VectorStrokeJoin.Round);

        VectorPathTable.For(arena).SetLayer(arena, node, in layer);
    }

    private void SyncSpinAnimation(NodeArena arena, NodeId node)
    {
        var controller = Animations ?? StyleResolver.GetAnimationController(arena);
        if (controller is null || !arena.IsAlive(node)) return;

        var motionEnabled = CurrentTheme.Alias.Map.Seed.Motion;
        if (Spin && motionEnabled)
        {
            var spec = new AnimationSpec(
                SpinKeyframes.Name,
                durationMs: 1000f,
                delayMs: 0f,
                easing: CssEasing.Linear,
                iterationCount: float.PositiveInfinity);
            controller.StartAnimation(arena, node, SpinKeyframes, spec);
        }
        else
        {
            controller.CancelAnimation(node, SpinKeyframes.Name);
        }
    }
}
