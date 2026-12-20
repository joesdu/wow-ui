using System.Globalization;
using WowUI.Core;
using WowUI.Layout;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.ArcDesign;

/// <summary>
/// Horizontal linear progress bar (<c>ArcProgress.wowui</c> + <c>ArcProgress.wowui.cs</c>)
/// supporting determinate ratio fill, indeterminate animated sweep, semantic status colors,
/// optional label/percentage readout, and Small/Medium/Large Compact-aware track heights.
/// </summary>
public partial class ArcProgress
{
    private static readonly KeyframeAnimation IndeterminateKeyframes = new(
        "arc-progress-indeterminate",
        [
            new KeyframeStop(0f) { Opacity = 0.55f, TranslateX = -48f },
            new KeyframeStop(0.5f) { Opacity = 1f, TranslateX = 64f },
            new KeyframeStop(1f) { Opacity = 0.55f, TranslateX = 160f }
        ]);

    private NodeId _fillNode = NodeId.None;

    /// <summary>Optional <see cref="AnimationController"/> driving indeterminate bar animation.</summary>
    public AnimationController? Animations { get; set; }

    /// <summary>Normalized completion ratio in <c>[0, 1]</c>.</summary>
    public float NormalizedRatio => Max > 0f && float.IsFinite(Value) && float.IsFinite(Max)
        ? Math.Clamp(Value / Max, 0f, 1f)
        : 0f;

    /// <summary>Completion percentage in <c>[0, 100]</c>.</summary>
    public float Percent => NormalizedRatio * 100f;

    /// <summary>Effective semantic status (keeps explicit status or <see cref="ArcStatus.Default"/>).</summary>
    public ArcStatus EffectiveStatus => Status;

    /// <summary>Formatted percentage text (or <c>"..."</c> while <see cref="Indeterminate"/>).</summary>
    public string FormattedPercent => Indeterminate
        ? "..."
        : string.Create(CultureInfo.InvariantCulture, $"{MathF.Round(Percent):0}%");

    private bool ShowHeaderRow => ShowLabel || !string.IsNullOrEmpty(Label);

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
            _ = Value;
            _ = Max;
            _ = Indeterminate;
            _ = Status;
            _ = Size;
            _ = Label;
            SyncFillBar(arena);
            SyncIndeterminateAnimation(arena);
            SyncSemantics(arena, rootNode);
        }, scheduler));

        disposables.Add(new ActionDisposable(() =>
        {
            if (!_fillNode.IsNone)
            {
                (Animations ?? StyleResolver.GetAnimationController(arena))?.CancelAnimation(_fillNode, IndeterminateKeyframes.Name);
            }
            _fillNode = NodeId.None;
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
        SyncFillBar(arena);
        SyncIndeterminateAnimation(arena);
    }

    protected override void SyncSemantics(NodeArena arena, NodeId rootNode)
    {
        ApplyRootSemantics(
            arena,
            rootNode,
            role: SemanticsRole.Group,
            name: !string.IsNullOrEmpty(Label) ? Label : "Progress",
            value: Indeterminate ? "Indeterminate" : FormattedPercent);
    }

    private void SyncFillBar(NodeArena arena)
    {
        if (_fillNode.IsNone || !arena.IsAlive(_fillNode)) return;
        var widthPct = Indeterminate ? 36f : Percent;
        LayoutStyleTable.Edit(arena, _fillNode).Width = LayoutLength.Percent(widthPct);
        arena.MarkDirty(_fillNode, DirtyFlags.Layout | DirtyFlags.Paint);
    }

    private void SyncIndeterminateAnimation(NodeArena arena)
    {
        if (_fillNode.IsNone || !arena.IsAlive(_fillNode)) return;
        var controller = Animations ?? StyleResolver.GetAnimationController(arena);
        if (controller is null) return;

        if (Indeterminate && CurrentTheme.Alias.Map.Seed.Motion)
        {
            var spec = new AnimationSpec(
                IndeterminateKeyframes.Name,
                durationMs: 1300f,
                delayMs: 0f,
                easing: ArcEasings.InOut,
                iterationCount: float.PositiveInfinity);
            controller.StartAnimation(arena, _fillNode, IndeterminateKeyframes, spec);
        }
        else
        {
            controller.CancelAnimation(_fillNode, IndeterminateKeyframes.Name);
        }
    }
}
