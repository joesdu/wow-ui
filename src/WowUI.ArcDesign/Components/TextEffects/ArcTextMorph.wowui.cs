using System.Globalization;
using WowUI.Core;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.ArcDesign;

/// <summary>
/// Smooth phrase-cycling morph text (<c>ArcTextMorph.wowui</c> + <c>ArcTextMorph.wowui.cs</c>)
/// transitioning across <see cref="Texts"/> manually via <see cref="Next"/> or automatically via a
/// controllable <see cref="System.TimeProvider"/> schedule when <see cref="AutoCycle"/> is enabled.
/// </summary>
public partial class ArcTextMorph
{
    private static readonly KeyframeAnimation MorphKeyframes = new(
        "arc-text-morph-swap",
        [
            new KeyframeStop(0f) { Opacity = 0.15f, TranslateY = 6f },
            new KeyframeStop(1f) { Opacity = 1f, TranslateY = 0f }
        ]);

    private NodeId _phraseNode = NodeId.None;
    private ReactiveScheduler? _mountedScheduler;
    private ITimer? _cycleTimer;
    private double _elapsedMs;
    private string _previousText = string.Empty;
    private int _morphGeneration;

    /// <summary>Controllable clock driving <see cref="AutoCycle"/> phrase transitions.</summary>
    public TimeProvider TimeProvider { get; set; } = TimeProvider.System;

    /// <summary>Optional <see cref="AnimationController"/> driving phrase transition motion.</summary>
    public AnimationController? Animations { get; set; }

    /// <summary>Number of configured phrases.</summary>
    public int TextCount => Texts?.Count ?? 0;

    /// <summary>Normalized zero-based active phrase index.</summary>
    public int NormalizedActiveIndex => NormalizeIndex(ActiveIndex, TextCount);

    /// <summary>Currently active phrase text, or empty string when <see cref="Texts"/> is empty.</summary>
    public string CurrentText
    {
        get
        {
            var src = Texts;
            if (src is null || src.Count == 0) return string.Empty;
            return src[NormalizeIndex(ActiveIndex, src.Count)] ?? string.Empty;
        }
    }

    /// <summary>Phrase displayed immediately before the most recent transition.</summary>
    public string PreviousText => _previousText;

    /// <summary>Number of phrase transitions performed.</summary>
    public int MorphGeneration => _morphGeneration;

    private string NormalizedIndexAttr => NormalizedActiveIndex.ToString(CultureInfo.InvariantCulture);

    /// <summary>Advances to the next phrase cyclically and invokes <see cref="OnIndexChange"/>.</summary>
    public void Next()
    {
        var count = TextCount;
        if (count == 0) return;
        GoTo(NormalizeIndex(ActiveIndex, count) + 1);
    }

    /// <summary>Moves to the previous phrase cyclically and invokes <see cref="OnIndexChange"/>.</summary>
    public void Previous()
    {
        var count = TextCount;
        if (count == 0) return;
        GoTo(NormalizeIndex(ActiveIndex, count) - 1);
    }

    /// <summary>Transitions directly to phrase <paramref name="index"/> (wrapped modulo <see cref="TextCount"/>).</summary>
    public void GoTo(int index)
    {
        var count = TextCount;
        if (count == 0) return;

        var prevIdx = NormalizeIndex(ActiveIndex, count);
        var nextIdx = NormalizeIndex(index, count);
        if (nextIdx == prevIdx) return;

        _previousText = Texts![prevIdx] ?? string.Empty;
        _morphGeneration++;
        _elapsedMs = 0d;
        ActiveIndex = nextIdx;
        TriggerMorphAnimation();
        OnIndexChange?.Invoke(nextIdx);
    }

    /// <summary>Deterministically advances the auto-cycle timer by <paramref name="deltaMs"/> milliseconds.</summary>
    public void AdvanceAutoCycle(double deltaMs)
    {
        if (!AutoCycle || TextCount <= 1 || !double.IsFinite(deltaMs) || deltaMs <= 0d) return;
        var interval = Math.Max(100, IntervalMs);
        _elapsedMs += deltaMs;
        while (_elapsedMs >= interval)
        {
            _elapsedMs -= interval;
            Next();
        }
    }

    private static int NormalizeIndex(int index, int count)
    {
        if (count <= 0) return 0;
        var mod = index % count;
        return mod < 0 ? mod + count : mod;
    }

    private void TriggerMorphAnimation()
    {
        if (MountedArena is not { } arena || _phraseNode.IsNone || !arena.IsAlive(_phraseNode)) return;
        var controller = Animations ?? StyleResolver.GetAnimationController(arena);
        if (controller is null || !CurrentTheme.Alias.Map.Seed.Motion) return;

        var duration = Math.Max(100, CurrentArcToken.DurationStandardMs);
        var spec = new AnimationSpec(
            MorphKeyframes.Name,
            durationMs: duration,
            delayMs: 0f,
            easing: ArcEasings.SpringMorph,
            iterationCount: 1f,
            fillMode: AnimationFillMode.Forwards);
        controller.StartAnimation(arena, _phraseNode, MorphKeyframes, spec);
    }

    private void SyncCycleTimer()
    {
        _cycleTimer?.Dispose();
        _cycleTimer = null;

        if (!AutoCycle || TextCount <= 1) return;

        var intervalMs = Math.Max(100, IntervalMs);
        var period = TimeSpan.FromMilliseconds(intervalMs);
        _cycleTimer = TimeProvider.CreateTimer(
            static state =>
            {
                var self = (ArcTextMorph)state!;
                if (!self.AutoCycle) return;
                var step = Math.Max(100, self.IntervalMs);
                if (self._mountedScheduler is { } sched && !sched.CheckAccess())
                {
                    sched.PostToFrame(() => self.AdvanceAutoCycle(step));
                }
                else
                {
                    self.AdvanceAutoCycle(step);
                }
            },
            this,
            period,
            period);
    }

    partial void OnBuilding(ref ComponentMountContext ctx, ref DisposableBag disposables)
    {
        AttachArena(ctx.Arena);
    }

    partial void OnBuilt(ref ComponentMountContext ctx, NodeId rootNode, ref DisposableBag disposables)
    {
        var arena = ctx.Arena;
        var scheduler = ReactiveScheduler.Current;
        _mountedScheduler = scheduler;

        disposables.Add(new ReactiveEffect(() =>
        {
            _ = AutoCycle;
            _ = IntervalMs;
            _ = Texts;
            SyncCycleTimer();
        }, scheduler));

        disposables.Add(new ReactiveEffect(() =>
        {
            _ = Texts;
            _ = ActiveIndex;
            SyncSemantics(arena, rootNode);
        }, scheduler));

        disposables.Add(new ActionDisposable(() =>
        {
            _cycleTimer?.Dispose();
            _cycleTimer = null;
            _mountedScheduler = null;
            if (!_phraseNode.IsNone)
            {
                (Animations ?? StyleResolver.GetAnimationController(arena))?.CancelAnimation(_phraseNode, MorphKeyframes.Name);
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
        ApplyRootSemantics(arena, rootNode, role: SemanticsRole.Text, name: CurrentText);
    }
}
