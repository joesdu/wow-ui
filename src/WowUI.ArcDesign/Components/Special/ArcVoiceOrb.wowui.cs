using System.Globalization;
using WowUI.Core;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.ArcDesign;

/// <summary>
/// Reactive audio-level pulsing voice orb (<c>ArcVoiceOrb.wowui</c> + <c>ArcVoiceOrb.wowui.cs</c>)
/// rendering concentric GPU <see cref="VectorPath"/> harmonic rings, audio-reactive organic waveform halo,
/// and state-tinted luminous core across <see cref="ArcVoiceOrbState"/> phases.
/// </summary>
public partial class ArcVoiceOrb
{
    private readonly ArcScopedState<float> _pulsePhase = new(0f);
    private NodeId _orbNode = NodeId.None;

    /// <summary>Mounted GPU voice orb vector canvas node.</summary>
    public NodeId OrbCanvasNode => _orbNode;

    /// <summary>Normalized audio amplitude clamped to <c>[0, 1]</c>.</summary>
    public float ClampedLevel => ArcSpecialVectorHelper.Clamp01(Level);

    /// <summary>Current pulse phase in radians for organic wave modulation.</summary>
    public float PulsePhase => _pulsePhase.Value;

    /// <summary>Human-readable label for the current <see cref="State"/>.</summary>
    public string StateLabel => State switch
    {
        ArcVoiceOrbState.Listening => "Listening",
        ArcVoiceOrbState.Thinking => "Thinking",
        ArcVoiceOrbState.Speaking => "Speaking",
        _ => "Idle"
    };

    private float ResolvedSize => ArcSpecialVectorHelper.SanitizeDimension(SizePx, 120f, 64f);

    private float GlyphSize => Math.Clamp(ResolvedSize * 0.22f, 16f, 30f);

    private ArcIconName ActiveIcon => State switch
    {
        ArcVoiceOrbState.Listening => ArcIconName.Mic,
        ArcVoiceOrbState.Thinking => ArcIconName.Sparkles,
        ArcVoiceOrbState.Speaking => ArcIconName.Volume2,
        _ => ArcIconName.Mic
    };

    /// <summary>Advances the orb harmonic wave phase by <paramref name="deltaRadians"/>.</summary>
    public void StepPulse(float deltaRadians)
    {
        if (!float.IsFinite(deltaRadians)) return;
        _pulsePhase.Value = (_pulsePhase.Peek() + deltaRadians) % (MathF.PI * 2f);
    }

    partial void OnBuilding(ref ComponentMountContext ctx, ref DisposableBag disposables)
    {
        AttachArena(ctx.Arena);
        _pulsePhase.Attach(ref disposables);
    }

    partial void OnBuilt(ref ComponentMountContext ctx, NodeId rootNode, ref DisposableBag disposables)
    {
        var arena = ctx.Arena;
        var orb = _orbNode;
        var scheduler = ReactiveScheduler.Current;

        disposables.Add(new ReactiveEffect(() =>
        {
            _ = State;
            _ = Level;
            _ = SizePx;
            _ = _pulsePhase.Value;
            SyncOrbVector(arena);
            SyncSemantics(arena, rootNode);
        }, scheduler));

        disposables.Add(SubscribeArenaTheme(arena, nextTheme =>
        {
            RecordTheme(in nextTheme);
            SyncOrbVector(arena);
        }));

        disposables.Add(new ActionDisposable(() =>
        {
            if (!orb.IsNone && arena.IsAlive(orb))
            {
                VectorPathTable.TryGetFor(arena)?.Clear(arena, orb);
            }
            _orbNode = NodeId.None;
        }));

        BindConfigThemeIfPresent(arena, rootNode, ref disposables);
    }

    protected override void RegisterOwnStyleSheet(
        NodeArena arena,
        in ResolvedTheme theme,
        StyleSheetCache cache,
        ArcConfigProvider? config)
    {
        var token = ArcSpecialToken.FromTheme(in theme, config, out var patchHash);
        ActiveStyleSheet = RegisterGeneratedStyleSheet(arena, in theme, in token, cache, patchHash);
        SyncOrbVector(arena);
    }

    protected override void SyncSemantics(NodeArena arena, NodeId rootNode)
    {
        var pct = MathF.Round(ClampedLevel * 100f);
        ApplyRootSemantics(
            arena,
            rootNode,
            role: SemanticsRole.Button,
            name: "Voice Orb",
            value: string.Create(CultureInfo.InvariantCulture, $"{StateLabel} ({pct:0}%)"),
            isEnabled: true,
            isFocusable: true);
    }

    private void HandleClick() => OnClick?.Invoke();

    private void HandleKeyDown(RoutedEvent evt)
    {
        var key = (VirtualKey)evt.KeyCode;
        if (key == VirtualKey.Enter || key == VirtualKey.Space)
        {
            evt.PreventDefault();
            OnClick?.Invoke();
        }
    }

    private void SyncOrbVector(NodeArena arena)
    {
        if (_orbNode.IsNone || !arena.IsAlive(_orbNode)) return;

        var size = ResolvedSize;
        var theme = CurrentTheme;
        var cfg = Config ?? ResolveAmbientThemeContext()?.Provider;
        var token = ArcSpecialToken.FromTheme(in theme, cfg, out _);

        var cx = size * 0.5f;
        var cy = size * 0.5f;
        var level = ClampedLevel;
        var phase = _pulsePhase.Peek();
        var state = State;

        var primary = state switch
        {
            ArcVoiceOrbState.Listening => token.Accent,
            ArcVoiceOrbState.Thinking => token.Warning,
            ArcVoiceOrbState.Speaking => token.Success,
            _ => token.Series2
        };
        var secondary = state switch
        {
            ArcVoiceOrbState.Listening => token.Info,
            ArcVoiceOrbState.Thinking => token.Series3,
            ArcVoiceOrbState.Speaking => token.Series1,
            _ => token.Accent
        };

        var layers = new List<VectorPathLayer>(6);

        // Outer ambient pulse halo
        var outerR = size * (0.34f + level * 0.13f);
        var outerHalo = new VectorPathBuilder(8);
        ArcSpecialVectorHelper.AppendCircle(outerHalo, cx, cy, outerR);
        layers.Add(ArcSpecialVectorHelper.CreateFillLayer(
            outerHalo.Build(),
            size,
            size,
            ArcOklch.WithAlpha(primary, state == ArcVoiceOrbState.Idle ? 0.10 : 0.18 + level * 0.14)));

        // Organic harmonic multi-lobe wave ring
        const int wavePoints = 32;
        var waveBaseR = size * (0.28f + level * 0.10f);
        var waveAmp = size * (state == ArcVoiceOrbState.Idle ? 0.012f : 0.025f + level * 0.055f);
        var wave = new VectorPathBuilder(wavePoints + 2);
        for (var i = 0; i < wavePoints; i++)
        {
            var t = (i / (float)wavePoints) * MathF.PI * 2f;
            var wobble = MathF.Sin(t * 3f + phase) * 0.6f + MathF.Cos(t * 5f - phase * 1.4f) * 0.4f;
            var r = waveBaseR + wobble * waveAmp;
            var px = cx + MathF.Cos(t) * r;
            var py = cy + MathF.Sin(t) * r;
            if (i == 0) wave.MoveTo(px, py);
            else wave.LineTo(px, py);
        }
        wave.Close();
        layers.Add(ArcSpecialVectorHelper.CreateFillLayer(
            wave.Build(),
            size,
            size,
            ArcOklch.WithAlpha(secondary, 0.28),
            strokeColor: ArcOklch.WithAlpha(primary, 0.65),
            strokeWidth: 1.5f));

        // Thinking rotating arc accent
        if (state == ArcVoiceOrbState.Thinking)
        {
            var startDeg = phase * (180f / MathF.PI);
            var spinArc = VectorPath.CreateCircleArc(cx, cy, size * 0.39f, startDeg, 120f);
            layers.Add(ArcSpecialVectorHelper.CreateStrokeLayer(spinArc, size, size, primary, 3f));
        }

        // Luminous solid core sphere
        var coreR = size * (0.22f + level * 0.045f);
        var core = new VectorPathBuilder(8);
        ArcSpecialVectorHelper.AppendCircle(core, cx, cy, coreR);
        layers.Add(ArcSpecialVectorHelper.CreateFillLayer(core.Build(), size, size, primary));

        // Specular top-left highlight dot on orb core
        var spec = new VectorPathBuilder(8);
        ArcSpecialVectorHelper.AppendCircle(spec, cx - coreR * 0.28f, cy - coreR * 0.28f, coreR * 0.26f);
        layers.Add(ArcSpecialVectorHelper.CreateFillLayer(spec.Build(), size, size, token.GlassSheen, opacity: 0.45f));

        VectorPathTable.For(arena).Set(arena, _orbNode, new NodeVectorPathSpec(layers.ToArray()));
    }
}
