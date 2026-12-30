using System.Globalization;
using WowUI.Core;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.ArcDesign;

/// <summary>Single character wave displacement sample computed by <see cref="ArcWaveText"/>.</summary>
public readonly record struct ArcWaveCharacter(int Index, string Text, bool IsSpace, float OffsetY);

/// <summary>
/// Staggered sinusoidal wave character display (<c>ArcWaveText.wowui</c> + <c>ArcWaveText.wowui.cs</c>)
/// displacing each character vertically according to <see cref="AmplitudePx"/> and <see cref="PhaseRadians"/>
/// when <see cref="Active"/> is true, with deterministic frame stepping (<see cref="AdvanceWave"/>).
/// </summary>
public partial class ArcWaveText
{
    private const float CharacterPhaseStepRad = 0.65f;

    /// <summary>Root wave container <see cref="NodeId"/>.</summary>
    public NodeId WaveNode { get; private set; } = NodeId.None;

    /// <summary>Clamped non-negative vertical wave amplitude in logical pixels.</summary>
    public float SafeAmplitudePx => float.IsFinite(AmplitudePx) && AmplitudePx >= 0f ? AmplitudePx : 0f;

    /// <summary>Per-character wave offsets computed from <see cref="Text"/>, <see cref="Active"/>, <see cref="AmplitudePx"/>, and <see cref="PhaseRadians"/>.</summary>
    public IReadOnlyList<ArcWaveCharacter> WaveCharacters
    {
        get
        {
            var raw = Text ?? string.Empty;
            if (raw.Length == 0) return [];

            var active = Active;
            var amp = SafeAmplitudePx;
            var phase = float.IsFinite(PhaseRadians) ? PhaseRadians : 0f;
            var elements = SplitGraphemes(raw);
            var chars = new ArcWaveCharacter[elements.Count];

            for (var i = 0; i < elements.Count; i++)
            {
                var ch = elements[i];
                var isSpace = ch.Length == 1 && ch[0] == ' ';
                var offsetY = active && !isSpace
                    ? -MathF.Sin(phase + ((i + 1) * CharacterPhaseStepRad)) * amp
                    : 0f;
                chars[i] = new ArcWaveCharacter(i, ch, isSpace, offsetY);
            }
            return chars;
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

    /// <summary>Advances the wave phase deterministically by <paramref name="deltaMs"/> milliseconds.</summary>
    public void AdvanceWave(double deltaMs, float angularSpeedRadPerSec = 4.5f)
    {
        if (!Active || !double.IsFinite(deltaMs) || deltaMs <= 0d || !float.IsFinite(angularSpeedRadPerSec))
        {
            return;
        }

        var next = (float.IsFinite(PhaseRadians) ? PhaseRadians : 0f) + ((float)(deltaMs * 0.001d) * angularSpeedRadPerSec);
        var twoPi = MathF.PI * 2f;
        PhaseRadians = next % twoPi;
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
            _ = Text;
            _ = Active;
            SyncSemantics(arena, rootNode);
        }, scheduler));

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
