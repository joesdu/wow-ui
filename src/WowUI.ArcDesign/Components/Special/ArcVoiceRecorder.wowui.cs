using System.Globalization;
using WowUI.Core;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.ArcDesign;

/// <summary>
/// Voice memo recorder control (<c>ArcVoiceRecorder.wowui</c> + <c>ArcVoiceRecorder.wowui.cs</c>)
/// featuring Start/Pause/Resume/Stop controls, live <c>MM:SS</c> elapsed timer, and a 20-bar
/// GPU <see cref="VectorPath"/> audio-level spectrum meter.
/// </summary>
public partial class ArcVoiceRecorder
{
    private const int BarCount = 20;
    private const float MeterViewW = 140f;
    private const float MeterViewH = 30f;

    private readonly float[] _history = new float[BarCount];
    private readonly ArcScopedState<int> _meterVersion = new(0);
    private NodeId _meterNode = NodeId.None;

    /// <summary>Mounted GPU audio-level meter canvas node.</summary>
    public NodeId MeterCanvasNode => _meterNode;

    /// <summary>Sanitized audio level clamped to <c>[0, 1]</c>.</summary>
    public float ClampedAudioLevel => ArcSpecialVectorHelper.Clamp01(AudioLevel);

    /// <summary>Formatted elapsed recording duration in <c>MM:SS</c> format.</summary>
    public string FormattedDuration
    {
        get
        {
            var secs = Math.Max(0, (int)Math.Floor(ArcSpecialVectorHelper.Sanitize(ElapsedSeconds)));
            var mm = secs / 60;
            var ss = secs % 60;
            return string.Create(CultureInfo.InvariantCulture, $"{mm:00}:{ss:00}");
        }
    }

    /// <summary>Starts or resumes voice recording.</summary>
    public void Start()
    {
        if (!Recording && !Paused)
        {
            ElapsedSeconds = 0.0;
            Array.Clear(_history, 0, _history.Length);
        }
        Recording = true;
        Paused = false;
        _meterVersion.Value = _meterVersion.Peek() + 1;
    }

    /// <summary>Pauses an active voice recording without firing <see cref="OnStopRecording"/>.</summary>
    public void Pause()
    {
        if (!Recording) return;
        Paused = true;
        _meterVersion.Value = _meterVersion.Peek() + 1;
    }

    /// <summary>Resumes a paused voice recording.</summary>
    public void Resume()
    {
        if (!Paused) return;
        Recording = true;
        Paused = false;
        _meterVersion.Value = _meterVersion.Peek() + 1;
    }

    /// <summary>Toggles between recording and paused states.</summary>
    public void TogglePause()
    {
        if (Paused) Resume();
        else Pause();
    }

    /// <summary>Stops recording, clears active flags, and invokes <see cref="OnStopRecording"/> with elapsed duration in seconds.</summary>
    public void Stop()
    {
        var wasActive = Recording || Paused;
        var duration = Math.Max(0.0, ArcSpecialVectorHelper.Sanitize(ElapsedSeconds));
        Recording = false;
        Paused = false;
        if (wasActive)
        {
            OnStopRecording?.Invoke(duration);
        }
        _meterVersion.Value = _meterVersion.Peek() + 1;
    }

    /// <summary>Deterministically advances <see cref="ElapsedSeconds"/> when actively recording and not paused.</summary>
    public void AdvanceTime(double deltaSeconds)
    {
        if (!Recording || Paused || !double.IsFinite(deltaSeconds) || deltaSeconds <= 0.0) return;
        ElapsedSeconds = Math.Max(0.0, ArcSpecialVectorHelper.Sanitize(ElapsedSeconds)) + deltaSeconds;
        PushLevel(ClampedAudioLevel);
    }

    /// <summary>Appends an audio amplitude sample (<c>0..1</c>) to the rolling GPU level meter history.</summary>
    public void PushLevel(float level)
    {
        var clamped = ArcSpecialVectorHelper.Clamp01(level);
        Array.Copy(_history, 1, _history, 0, BarCount - 1);
        _history[BarCount - 1] = clamped;
        _meterVersion.Value = _meterVersion.Peek() + 1;
    }

    partial void OnBuilding(ref ComponentMountContext ctx, ref DisposableBag disposables)
    {
        AttachArena(ctx.Arena);
        _meterVersion.Attach(ref disposables);
    }

    partial void OnBuilt(ref ComponentMountContext ctx, NodeId rootNode, ref DisposableBag disposables)
    {
        var arena = ctx.Arena;
        var meter = _meterNode;
        var scheduler = ReactiveScheduler.Current;

        disposables.Add(new ReactiveEffect(() =>
        {
            var lvl = ClampedAudioLevel;
            _ = Recording;
            _ = Paused;
            _ = ElapsedSeconds;
            _ = _meterVersion.Value;
            _history[BarCount - 1] = lvl;
            SyncMeterVector(arena);
            SyncSemantics(arena, rootNode);
        }, scheduler));

        disposables.Add(SubscribeArenaTheme(arena, nextTheme =>
        {
            RecordTheme(in nextTheme);
            SyncMeterVector(arena);
        }));

        disposables.Add(new ActionDisposable(() =>
        {
            if (!meter.IsNone && arena.IsAlive(meter))
            {
                VectorPathTable.TryGetFor(arena)?.Clear(arena, meter);
            }
            _meterNode = NodeId.None;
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
        SyncMeterVector(arena);
    }

    protected override void SyncSemantics(NodeArena arena, NodeId rootNode)
    {
        var state = Paused ? "Paused" : (Recording ? "Recording" : "Idle");
        ApplyRootSemantics(
            arena,
            rootNode,
            role: SemanticsRole.Group,
            name: "Voice Recorder",
            value: string.Concat(state, " ", FormattedDuration),
            isEnabled: true);
    }

    private void SyncMeterVector(NodeArena arena)
    {
        if (_meterNode.IsNone || !arena.IsAlive(_meterNode)) return;

        var theme = CurrentTheme;
        var cfg = Config ?? ResolveAmbientThemeContext()?.Provider;
        var token = ArcSpecialToken.FromTheme(in theme, cfg, out _);

        var live = Recording && !Paused;
        var paused = Paused;
        var liveLevel = ClampedAudioLevel;
        var barGap = 3f;
        var barWidth = (MeterViewW - barGap * (BarCount - 1)) / BarCount;
        var activeColor = paused ? token.Warning : (live ? token.Danger : token.Accent);

        var activeBars = new VectorPathBuilder(BarCount * 8);
        var idleBars = new VectorPathBuilder(BarCount * 8);

        for (var i = 0; i < BarCount; i++)
        {
            var x = i * (barWidth + barGap);
            var sample = _history[i];
            if (sample <= 0.001f && liveLevel > 0.001f)
            {
                // Harmonic silhouette when only instantaneous AudioLevel is provided
                var env = MathF.Sin((i + 1f) / (BarCount + 1f) * MathF.PI);
                var ripple = 0.55f + 0.45f * MathF.Abs(MathF.Sin(i * 0.9f + (float)ElapsedSeconds * 4f));
                sample = liveLevel * env * ripple;
            }

            var barH = Math.Clamp(4f + sample * (MeterViewH - 6f), 4f, MeterViewH - 2f);
            var y = (MeterViewH - barH) * 0.5f;

            if (sample > 0.06f && (live || paused || liveLevel > 0.06f))
            {
                ArcSpecialVectorHelper.AppendRoundedRect(activeBars, x, y, barWidth, barH, barWidth * 0.45f);
            }
            else
            {
                ArcSpecialVectorHelper.AppendRoundedRect(idleBars, x, y, barWidth, barH, barWidth * 0.45f);
            }
        }

        var layers = new List<VectorPathLayer>(2);
        var idlePath = idleBars.Build();
        if (idlePath.VerbCount > 0)
        {
            layers.Add(ArcSpecialVectorHelper.CreateFillLayer(idlePath, MeterViewW, MeterViewH, token.ControlTrack));
        }
        var activePath = activeBars.Build();
        if (activePath.VerbCount > 0)
        {
            layers.Add(ArcSpecialVectorHelper.CreateFillLayer(activePath, MeterViewW, MeterViewH, activeColor));
        }

        VectorPathTable.For(arena).Set(arena, _meterNode, new NodeVectorPathSpec(layers.ToArray()));
    }
}
