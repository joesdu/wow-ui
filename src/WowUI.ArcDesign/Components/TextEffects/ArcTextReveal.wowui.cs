using System.Globalization;
using WowUI.Core;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.ArcDesign;

/// <summary>Staggered character or word unit projected by <see cref="ArcTextReveal"/>.</summary>
public readonly record struct ArcRevealUnit(int Index, string Text, bool IsSpace, float Opacity, float OffsetY);

/// <summary>
/// Staggered character-by-character or word-by-word reveal display (<c>ArcTextReveal.wowui</c> +
/// <c>ArcTextReveal.wowui.cs</c>) driven by <see cref="Revealed"/>, <see cref="Progress"/> (<c>0..1</c>),
/// <see cref="ByWord"/> segmentation, and <see cref="Replay"/>.
/// </summary>
public partial class ArcTextReveal
{
    private static readonly KeyframeAnimation ReplayKeyframes = new(
        "arc-text-reveal-replay",
        [
            new KeyframeStop(0f) { Opacity = 0.05f, TranslateY = 6f },
            new KeyframeStop(1f) { Opacity = 1f, TranslateY = 0f }
        ]);

    private readonly ArcScopedState<int> _replayCount = new(0);
    private NodeId _containerNode = NodeId.None;

    /// <summary>Optional <see cref="AnimationController"/> driving replay entrance transitions.</summary>
    public AnimationController? Animations { get; set; }

    /// <summary>Number of times <see cref="Replay"/> has been invoked.</summary>
    public int ReplayCount => _replayCount.Value;

    /// <summary>Effective reveal progress clamped to <c>[0, 1]</c>, or <c>0</c> when <see cref="Revealed"/> is false.</summary>
    public float EffectiveProgress => Revealed && float.IsFinite(Progress) ? Math.Clamp(Progress, 0f, 1f) : 0f;

    /// <summary>Tokenized units with staggered per-unit opacity and vertical displacement.</summary>
    public IReadOnlyList<ArcRevealUnit> Units
    {
        get
        {
            _ = _replayCount.Value;
            var raw = Text ?? string.Empty;
            if (raw.Length == 0) return [];

            var tokens = ByWord ? SplitWords(raw) : SplitChars(raw);
            var n = tokens.Count;
            if (n == 0) return [];

            var progress = EffectiveProgress;
            var result = new ArcRevealUnit[n];
            for (var i = 0; i < n; i++)
            {
                var unitT = ComputeStaggeredUnitProgress(progress, i, n);
                var opacity = unitT;
                var offsetY = (1f - unitT) * 8f;
                var tok = tokens[i];
                var isSpace = tok.Length == 1 && tok[0] == ' ';
                result[i] = new ArcRevealUnit(i, tok, isSpace, opacity, offsetY);
            }
            return result;
        }
    }

    /// <summary>Total number of tokenized units (characters or words).</summary>
    public int TotalUnitCount => Units.Count;

    /// <summary>Number of units currently revealed past 50% opacity.</summary>
    public int RevealedUnitCount
    {
        get
        {
            var units = Units;
            var count = 0;
            for (var i = 0; i < units.Count; i++)
            {
                if (units[i].Opacity >= 0.5f) count++;
            }
            return count;
        }
    }

    private string ReplayCountAttr => ReplayCount.ToString(CultureInfo.InvariantCulture);

    /// <summary>Replays the staggered reveal sequence, ensuring <see cref="Revealed"/> is active and invoking <see cref="OnReplay"/>.</summary>
    public void Replay()
    {
        Revealed = true;
        if (Progress <= 0f)
        {
            Progress = 1f;
        }
        _replayCount.Value = _replayCount.Peek() + 1;
        TriggerReplayAnimation();
        OnReplay?.Invoke();
    }

    private static List<string> SplitChars(string text)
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

    private static List<string> SplitWords(string text)
    {
        var parts = text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        var list = new List<string>(parts.Length);
        for (var i = 0; i < parts.Length; i++)
        {
            list.Add(parts[i]);
        }
        return list;
    }

    private static float ComputeStaggeredUnitProgress(float globalProgress, int index, int count)
    {
        if (globalProgress <= 0f) return 0f;
        if (globalProgress >= 1f) return 1f;
        if (count <= 1) return globalProgress;

        var span = MathF.Max(1f / count, 0.25f);
        var maxStart = MathF.Max(0.0001f, 1f - span);
        var start = ((float)index / (count - 1)) * maxStart;
        return Math.Clamp((globalProgress - start) / span, 0f, 1f);
    }

    private void TriggerReplayAnimation()
    {
        if (MountedArena is not { } arena || _containerNode.IsNone || !arena.IsAlive(_containerNode)) return;
        var controller = Animations ?? StyleResolver.GetAnimationController(arena);
        if (controller is null || !CurrentTheme.Alias.Map.Seed.Motion) return;

        var perStep = ByWord ? ArcMotionPresets.StaggerWordMs : ArcMotionPresets.StaggerCharMs;
        var duration = Math.Clamp(CurrentArcToken.DurationStandardMs + (perStep * 4), 140, 1200);
        var spec = new AnimationSpec(
            ReplayKeyframes.Name,
            durationMs: duration,
            delayMs: 0f,
            easing: ArcEasings.Enter,
            iterationCount: 1f,
            fillMode: AnimationFillMode.Forwards);
        controller.StartAnimation(arena, _containerNode, ReplayKeyframes, spec);
    }

    partial void OnBuilding(ref ComponentMountContext ctx, ref DisposableBag disposables)
    {
        AttachArena(ctx.Arena);
        _replayCount.Attach(ref disposables);
    }

    partial void OnBuilt(ref ComponentMountContext ctx, NodeId rootNode, ref DisposableBag disposables)
    {
        var arena = ctx.Arena;
        var scheduler = ReactiveScheduler.Current;

        disposables.Add(new ReactiveEffect(() =>
        {
            _ = Text;
            _ = Revealed;
            _ = Progress;
            SyncSemantics(arena, rootNode);
        }, scheduler));

        disposables.Add(new ActionDisposable(() =>
        {
            if (!_containerNode.IsNone)
            {
                (Animations ?? StyleResolver.GetAnimationController(arena))?.CancelAnimation(_containerNode, ReplayKeyframes.Name);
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
    }

    protected override void SyncSemantics(NodeArena arena, NodeId rootNode)
    {
        if (rootNode.IsNone || !arena.IsAlive(rootNode)) return;
        ApplyRootSemantics(
            arena,
            rootNode,
            role: SemanticsRole.Text,
            name: Text ?? string.Empty,
            value: string.Create(CultureInfo.InvariantCulture, $"{MathF.Round(EffectiveProgress * 100f):0}%"));
    }
}
