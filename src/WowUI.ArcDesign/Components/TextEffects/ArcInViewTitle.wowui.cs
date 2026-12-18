using System.Globalization;
using WowUI.Core;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.ArcDesign;

/// <summary>
/// Viewport-triggered display heading (<c>ArcInViewTitle.wowui</c> + <c>ArcInViewTitle.wowui.cs</c>)
/// supporting heading levels 1–4, optional <see cref="Subtitle"/>, one-shot or repeatable viewport reveal,
/// and compositor entrance animation via <see cref="AnimationController"/>.
/// </summary>
public partial class ArcInViewTitle
{
    private static readonly KeyframeAnimation RevealKeyframes = new(
        "arc-inview-title-reveal",
        [
            new KeyframeStop(0f) { Opacity = 0f, TranslateY = 12f },
            new KeyframeStop(1f) { Opacity = 1f, TranslateY = 0f }
        ]);

    private readonly ArcScopedState<bool?> _explicitRevealed = new(null);
    private readonly ArcScopedState<bool> _hasEverEnteredView = new(false);
    private NodeId _headingNode = NodeId.None;
    private bool _lastRevealed;
    private bool _hasTrackedReveal;

    /// <summary>Optional <see cref="AnimationController"/> driving reveal motion.</summary>
    public AnimationController? Animations { get; set; }

    /// <summary>Clamped heading level in <c>1..4</c>.</summary>
    public int ClampedLevel => Math.Clamp(Level, 1, 4);

    /// <summary>
    /// True once the heading has entered the viewport (or been explicitly revealed).
    /// Setting this property overrides automatic viewport tracking until <see cref="Reset"/> is called.
    /// </summary>
    public bool Revealed
    {
        get
        {
            var explicitVal = _explicitRevealed.Value;
            if (explicitVal.HasValue) return explicitVal.Value;
            var sticky = _hasEverEnteredView.Value;
            return RevealOnce ? (sticky || InView) : InView;
        }
        set
        {
            if (!value)
            {
                _hasEverEnteredView.Value = false;
            }
            _explicitRevealed.Value = value;
        }
    }

    private string ClampedLevelAttr => ClampedLevel.ToString(CultureInfo.InvariantCulture);
    private float HeadingOffsetY => Revealed ? 0f : 12f;
    private float HeadingOpacity => Revealed ? 1f : 0f;
    private float SubtitleOffsetY => Revealed ? 0f : 8f;
    private float SubtitleOpacity => Revealed ? 1f : 0f;

    /// <summary>Marks the title as having entered the viewport.</summary>
    public void EnterView()
    {
        _explicitRevealed.Value = null;
        _hasEverEnteredView.Value = true;
        InView = true;
    }

    /// <summary>Resets reveal tracking back to unrevealed and clears explicit overrides.</summary>
    public void Reset()
    {
        _explicitRevealed.Value = null;
        _hasEverEnteredView.Value = false;
        InView = false;
    }

    private void TriggerRevealAnimation(NodeArena arena)
    {
        var controller = Animations ?? StyleResolver.GetAnimationController(arena);
        if (controller is null || _headingNode.IsNone || !arena.IsAlive(_headingNode)) return;
        if (!CurrentTheme.Alias.Map.Seed.Motion) return;

        var duration = Math.Max(80, CurrentArcToken.DurationStandardMs);
        var spec = new AnimationSpec(
            RevealKeyframes.Name,
            durationMs: duration,
            delayMs: 0f,
            easing: ArcEasings.Enter,
            iterationCount: 1f,
            fillMode: AnimationFillMode.Forwards);
        controller.StartAnimation(arena, _headingNode, RevealKeyframes, spec);
    }

    partial void OnBuilding(ref ComponentMountContext ctx, ref DisposableBag disposables)
    {
        AttachArena(ctx.Arena);
        _explicitRevealed.Attach(ref disposables);
        _hasEverEnteredView.Attach(ref disposables);
        if (InView)
        {
            _hasEverEnteredView.Value = true;
        }
    }

    partial void OnBuilt(ref ComponentMountContext ctx, NodeId rootNode, ref DisposableBag disposables)
    {
        var arena = ctx.Arena;
        var scheduler = ReactiveScheduler.Current;

        disposables.Add(new ReactiveEffect(() =>
        {
            if (InView && !_hasEverEnteredView.Peek())
            {
                _hasEverEnteredView.Value = true;
            }

            var isRevealed = Revealed;
            _ = Text;
            _ = Level;
            if (!_hasTrackedReveal)
            {
                _hasTrackedReveal = true;
                _lastRevealed = isRevealed;
            }
            else if (_lastRevealed != isRevealed)
            {
                _lastRevealed = isRevealed;
                if (isRevealed)
                {
                    TriggerRevealAnimation(arena);
                }
                OnRevealChange?.Invoke(isRevealed);
            }

            SyncSemantics(arena, rootNode);
        }, scheduler));

        disposables.Add(new ActionDisposable(() =>
        {
            if (!_headingNode.IsNone)
            {
                (Animations ?? StyleResolver.GetAnimationController(arena))?.CancelAnimation(_headingNode, RevealKeyframes.Name);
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
            helpText: Subtitle,
            value: Revealed ? "Revealed" : "Pending");
    }
}
