using System.Globalization;
using WowUI.Core;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.ArcDesign;

/// <summary>Per-character shimmer highlight sample computed by <see cref="ArcTextShimmer"/>.</summary>
public readonly record struct ArcShimmerCell(int Index, string Text, bool IsSpace, float Opacity, bool IsHighlight);

/// <summary>
/// Highlighted shimmer status text (<c>ArcTextShimmer.wowui</c> + <c>ArcTextShimmer.wowui.cs</c>)
/// designed for AI thinking, streaming, and async loading states, with controllable shimmer phase
/// stepping (<see cref="AdvanceShimmer"/>) and GPU compositor pulse integration.
/// </summary>
public partial class ArcTextShimmer
{
    private static readonly KeyframeAnimation ShimmerPulseKeyframes = new(
        "arc-text-shimmer-pulse",
        [
            new KeyframeStop(0f) { Opacity = 0.72f },
            new KeyframeStop(0.5f) { Opacity = 1f },
            new KeyframeStop(1f) { Opacity = 0.72f }
        ]);

    private readonly ArcScopedState<float> _phase = new(0.35f);
    private NodeId _shimmerNode = NodeId.None;

    /// <summary>Optional <see cref="AnimationController"/> driving continuous shimmer pulsing.</summary>
    public AnimationController? Animations { get; set; }

    /// <summary>Normalized traveling highlight crest position in <c>[0, 1)</c>.</summary>
    public float ShimmerPhase
    {
        get => _phase.Value;
        set
        {
            if (!float.IsFinite(value)) return;
            var wrapped = value % 1f;
            if (wrapped < 0f) wrapped += 1f;
            _phase.Value = wrapped;
        }
    }

    /// <summary>Character cells with traveling shimmer highlight intensities.</summary>
    public IReadOnlyList<ArcShimmerCell> ShimmerCells
    {
        get
        {
            var raw = Text ?? string.Empty;
            if (raw.Length == 0) return [];

            var active = Active;
            var phase = _phase.Value;
            var elements = SplitGraphemes(raw);
            var n = elements.Count;
            var cells = new ArcShimmerCell[n];

            for (var i = 0; i < n; i++)
            {
                var ch = elements[i];
                var isSpace = ch.Length == 1 && ch[0] == ' ';
                if (!active)
                {
                    cells[i] = new ArcShimmerCell(i, ch, isSpace, Opacity: 1f, IsHighlight: false);
                    continue;
                }

                var pos = n > 1 ? (float)i / (n - 1) : 0.5f;
                var dist = MathF.Abs(pos - phase);
                var band = MathF.Max(0f, 1f - (dist / 0.24f));
                var opacity = 0.46f + (0.54f * band);
                cells[i] = new ArcShimmerCell(i, ch, isSpace, opacity, IsHighlight: band >= 0.55f);
            }
            return cells;
        }
    }

    private static List<string> SplitGraphemes(string text)
    {
        var list = new List<string>(text.Length);
        var idx = 0;
        while (idx < text.Length)
        {
            var len = Math.Max(1, StringInfo.GetNextTextElementLength(text.AsSpan(idx)));
            len = Math.Min(len, text.Length - idx);
            list.Add(text.Substring(idx, len));
            idx += len;
        }
        return list;
    }

    /// <summary>Advances the shimmer highlight wave deterministically by <paramref name="deltaMs"/> milliseconds.</summary>
    public void AdvanceShimmer(double deltaMs)
    {
        if (!Active || !double.IsFinite(deltaMs) || deltaMs <= 0d) return;
        var dur = Math.Max(200, DurationMs);
        ShimmerPhase = _phase.Peek() + (float)(deltaMs / dur);
    }

    private void SyncShimmerAnimation(NodeArena arena)
    {
        var controller = Animations ?? StyleResolver.GetAnimationController(arena);
        if (controller is null || _shimmerNode.IsNone || !arena.IsAlive(_shimmerNode)) return;

        var motionEnabled = CurrentTheme.Alias.Map.Seed.Motion;
        if (Active && motionEnabled)
        {
            var dur = Math.Max(200, DurationMs);
            var spec = new AnimationSpec(
                ShimmerPulseKeyframes.Name,
                durationMs: dur,
                delayMs: 0f,
                easing: CssEasing.EaseInOut,
                iterationCount: float.PositiveInfinity);
            controller.StartAnimation(arena, _shimmerNode, ShimmerPulseKeyframes, spec);
        }
        else
        {
            controller.CancelAnimation(_shimmerNode, ShimmerPulseKeyframes.Name);
        }
    }

    partial void OnBuilding(ref ComponentMountContext ctx, ref DisposableBag disposables)
    {
        AttachArena(ctx.Arena);
        _phase.Attach(ref disposables);
    }

    partial void OnBuilt(ref ComponentMountContext ctx, NodeId rootNode, ref DisposableBag disposables)
    {
        var arena = ctx.Arena;
        var scheduler = ReactiveScheduler.Current;

        disposables.Add(new ReactiveEffect(() =>
        {
            _ = Active;
            _ = DurationMs;
            _ = Text;
            SyncShimmerAnimation(arena);
            SyncSemantics(arena, rootNode);
        }, scheduler));

        disposables.Add(new ActionDisposable(() =>
        {
            if (!_shimmerNode.IsNone)
            {
                (Animations ?? StyleResolver.GetAnimationController(arena))?.CancelAnimation(_shimmerNode, ShimmerPulseKeyframes.Name);
            }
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
        SyncShimmerAnimation(arena);
    }

    protected override void SyncSemantics(NodeArena arena, NodeId rootNode)
    {
        if (rootNode.IsNone || !arena.IsAlive(rootNode)) return;
        ApplyRootSemantics(
            arena,
            rootNode,
            role: SemanticsRole.Text,
            name: Text ?? string.Empty,
            value: Active ? "Loading" : null);
    }
}
