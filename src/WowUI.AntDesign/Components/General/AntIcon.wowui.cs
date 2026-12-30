using WowUI.Core;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.AntDesign;

/// <summary>
/// Ant Design native GPU vector Icon component (<c>AntIcon.wowui</c> + <c>AntIcon.wowui.cs</c>)
/// rendering 68 built-in AntD icons or arbitrary SVG paths via <see cref="VectorPathTable"/>.
/// Automatically inherits CSS <c>color</c> when <see cref="Color"/> is <see langword="null"/>,
/// supports arbitrary <see cref="Rotate"/> angles and continuous <see cref="Spin"/> keyframes.
/// </summary>
public partial class AntIcon
{
    private static readonly KeyframeAnimation SpinKeyframes = new(
        "ant-icon-spin",
        [
            new KeyframeStop(0f) { RotationDeg = 0f },
            new KeyframeStop(1f) { RotationDeg = 360f }
        ]);

    /// <summary>Optional <see cref="AnimationController"/> driving <see cref="Spin"/> rotation.</summary>
    public AnimationController? Animations { get; set; }

    /// <summary>Optional fill override for custom <see cref="SvgPath"/> icons (<see langword="true"/> = filled, <see langword="false"/> = stroked).</summary>
    public bool CustomFilled { get; set; } = true;

    /// <summary>Optional stroke width (in viewBox units) when <see cref="CustomFilled"/> is <see langword="false"/>.</summary>
    public float CustomStrokeWidth { get; set; } = 2f;

    partial void OnBuilding(ref ComponentMountContext ctx, ref DisposableBag disposables)
    {
        AttachArena(ctx.Arena);
    }

    partial void OnBuilt(ref ComponentMountContext ctx, NodeId rootNode, ref DisposableBag disposables)
    {
        var arena = ctx.Arena;
        var scheduler = ReactiveScheduler.Current;

        // Reactively sync vector path geometry whenever Name / SvgPath / Color / ViewBoxSize change.
        disposables.Add(new ReactiveEffect(() =>
        {
            if (!arena.IsAlive(rootNode)) return;
            SyncVectorPath(arena, rootNode);
        }, scheduler));

        // Reactively start/stop spin keyframe animation respecting SeedToken.Motion.
        disposables.Add(new ReactiveEffect(() =>
        {
            if (!arena.IsAlive(rootNode)) return;
            SyncSpinAnimation(arena, rootNode);
        }, scheduler));

        disposables.Add(new ActionDisposable(() =>
        {
            if (arena.IsAlive(rootNode))
            {
                VectorPathTable.TryGetFor(arena)?.Clear(arena, rootNode);
            }
            (Animations ?? StyleResolver.GetAnimationController(arena))?.CancelAnimation(rootNode, SpinKeyframes.Name);
        }));

        BindConfigThemeIfPresent(arena, rootNode, ref disposables);
    }

    protected override void RegisterOwnStyleSheet(
        NodeArena arena,
        in ResolvedTheme theme,
        StyleSheetCache cache,
        ConfigProvider? config)
    {
        var alias = theme.Alias;
        ActiveStyleSheet = RegisterGeneratedStyleSheet(arena, in theme, in alias, cache, 0u);
        if (!RootNode.IsNone && arena.IsAlive(RootNode))
        {
            SyncSpinAnimation(arena, RootNode);
        }
    }

    private void HandleClick() => OnClick?.Invoke();

    private void SyncVectorPath(NodeArena arena, NodeId node)
    {
        VectorPath path;
        bool isFilled;
        float strokeWidth;
        float vbSize;
        var fillRule = VectorFillRule.NonZero;

        var customSvg = SvgPath;
        if (!string.IsNullOrWhiteSpace(customSvg))
        {
            path = AntdIconCatalog.GetOrParseCustomSvg(customSvg);
            isFilled = CustomFilled;
            strokeWidth = CustomStrokeWidth;
            vbSize = ViewBoxSize > 0f ? ViewBoxSize : 24f;
        }
        else
        {
            var glyph = AntdIconCatalog.GetGlyph(Name);
            path = glyph.Path;
            isFilled = glyph.IsFilled;
            strokeWidth = glyph.StrokeWidth;
            vbSize = glyph.ViewBoxSize;
            fillRule = glyph.FillRule;
        }

        if (path.VerbCount == 0)
        {
            VectorPathTable.TryGetFor(arena)?.Clear(arena, node);
            return;
        }

        var explicitColor = Color;
        var layer = isFilled
            ? new VectorPathLayer(
                path,
                ViewBoxWidth: vbSize,
                ViewBoxHeight: vbSize,
                FillRgba: explicitColor?.Packed ?? 0u,
                UseCurrentColorForFill: !explicitColor.HasValue,
                FillRule: fillRule)
            : new VectorPathLayer(
                path,
                ViewBoxWidth: vbSize,
                ViewBoxHeight: vbSize,
                FillRgba: 0u,
                UseCurrentColorForFill: false,
                StrokeRgba: explicitColor?.Packed ?? 0u,
                UseCurrentColorForStroke: !explicitColor.HasValue,
                StrokeWidth: strokeWidth > 0f ? strokeWidth : 2f,
                FillRule: fillRule,
                StrokeCap: VectorStrokeCap.Round,
                StrokeJoin: VectorStrokeJoin.Round);

        VectorPathTable.For(arena).SetLayer(arena, node, in layer);
    }

    private void SyncSpinAnimation(NodeArena arena, NodeId node)
    {
        var controller = Animations ?? StyleResolver.GetAnimationController(arena);
        if (controller is null) return;

        var motionAllowed = CurrentTheme.Alias.Map.Seed.Motion;
        if (Spin && motionAllowed)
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
