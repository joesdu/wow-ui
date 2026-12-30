using System.Globalization;
using WowUI.Core;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.ArcDesign;

/// <summary>Single character reel column computed by <see cref="ArcSlotText"/>.</summary>
public readonly record struct ArcSlotColumn(int Index, string CurrentChar, string PreviousChar, bool Changed);

/// <summary>
/// Odometer / slot-machine rolling text and numeric counter display (<c>ArcSlotText.wowui</c> + <c>ArcSlotText.wowui.cs</c>)
/// tracking per-character transitions between <see cref="PreviousText"/> and <see cref="Text"/>,
/// supporting tabular <see cref="Monospace"/> layout and compositor roll animations.
/// </summary>
public partial class ArcSlotText
{
    private static readonly KeyframeAnimation RollKeyframes = new(
        "arc-slot-text-roll",
        [
            new KeyframeStop(0f) { TranslateY = 8f, Opacity = 0.55f },
            new KeyframeStop(1f) { TranslateY = 0f, Opacity = 1f }
        ]);

    private readonly ArcScopedState<int> _rollGeneration = new(0);
    private NodeId _containerNode = NodeId.None;
    private string? _lastObservedText;
    private string _effectivePrevious = string.Empty;

    /// <summary>Optional <see cref="AnimationController"/> driving vertical reel roll animations.</summary>
    public AnimationController? Animations { get; set; }

    /// <summary>Monotonic counter incremented each time <see cref="Text"/> changes while mounted.</summary>
    public int RollGeneration => _rollGeneration.Value;

    /// <summary>Effective previous text snapshot used for per-column diffing.</summary>
    public string EffectivePreviousText => PreviousText ?? _effectivePrevious;

    private string RollGenerationAttr => RollGeneration.ToString(CultureInfo.InvariantCulture);

    /// <summary>Per-character reel columns comparing <see cref="Text"/> against <see cref="EffectivePreviousText"/>.</summary>
    public IReadOnlyList<ArcSlotColumn> Columns
    {
        get
        {
            _ = _rollGeneration.Value;
            var current = Text ?? string.Empty;
            if (current.Length == 0)
            {
                return [];
            }

            var prev = PreviousText ?? _effectivePrevious;
            var curElements = SplitGraphemes(current);
            var prevElements = prev.Length > 0 ? SplitGraphemes(prev) : [];
            var cols = new ArcSlotColumn[curElements.Count];
            for (var i = 0; i < curElements.Count; i++)
            {
                var curCh = curElements[i];
                var prevCh = i < prevElements.Count ? prevElements[i] : string.Empty;
                var changed = prevElements.Count > 0 && !string.Equals(curCh, prevCh, StringComparison.Ordinal);
                cols[i] = new ArcSlotColumn(i, curCh, prevCh, changed);
            }
            return cols;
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

    private void TriggerRollAnimation(NodeArena arena)
    {
        var controller = Animations ?? StyleResolver.GetAnimationController(arena);
        if (controller is null || _containerNode.IsNone || !arena.IsAlive(_containerNode)) return;
        if (!CurrentTheme.Alias.Map.Seed.Motion) return;

        var dur = Math.Clamp(DurationMs, 60, 2000);
        var spec = new AnimationSpec(
            RollKeyframes.Name,
            durationMs: dur,
            delayMs: 0f,
            easing: ArcEasings.SpringSnappy,
            iterationCount: 1f,
            fillMode: AnimationFillMode.Forwards);
        controller.StartAnimation(arena, _containerNode, RollKeyframes, spec);
    }

    partial void OnBuilding(ref ComponentMountContext ctx, ref DisposableBag disposables)
    {
        AttachArena(ctx.Arena);
        _rollGeneration.Attach(ref disposables);
        _lastObservedText = Text ?? string.Empty;
        _effectivePrevious = PreviousText ?? string.Empty;
    }

    partial void OnBuilt(ref ComponentMountContext ctx, NodeId rootNode, ref DisposableBag disposables)
    {
        var arena = ctx.Arena;
        var scheduler = ReactiveScheduler.Current;

        disposables.Add(new ReactiveEffect(() =>
        {
            var next = Text ?? string.Empty;
            if (_lastObservedText is not null && !string.Equals(_lastObservedText, next, StringComparison.Ordinal))
            {
                _effectivePrevious = _lastObservedText;
                _lastObservedText = next;
                _rollGeneration.Value = _rollGeneration.Peek() + 1;
                TriggerRollAnimation(arena);
            }
            else
            {
                _lastObservedText = next;
            }
            SyncSemantics(arena, rootNode);
        }, scheduler));

        disposables.Add(new ActionDisposable(() =>
        {
            if (!_containerNode.IsNone)
            {
                (Animations ?? StyleResolver.GetAnimationController(arena))?.CancelAnimation(_containerNode, RollKeyframes.Name);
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
        ApplyRootSemantics(arena, rootNode, role: SemanticsRole.Text, name: Text ?? string.Empty);
    }
}
