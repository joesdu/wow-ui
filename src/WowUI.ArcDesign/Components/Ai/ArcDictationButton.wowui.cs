using WowUI.Core;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.ArcDesign;

/// <summary>
/// Push-to-talk or toggle speech-to-text dictation trigger (<c>ArcDictationButton.wowui</c> + <c>ArcDictationButton.wowui.cs</c>)
/// featuring a GPU <see cref="VectorPathTable"/> audio-level bar preview, live transcript readout, duration timer, and commit action.
/// </summary>
public partial class ArcDictationButton
{
    private const float WaveWidth = 28f;
    private const float WaveHeight = 18f;
    private static readonly float[] WaveLevels = [0.38f, 0.82f, 0.56f, 0.94f, 0.44f];

    private NodeId _triggerNode = NodeId.None;
    private NodeId _waveCanvasNode = NodeId.None;
    private int _capturedPointerId = -1;

    private bool ShowTranscriptArea => Listening || !string.IsNullOrEmpty(Transcript);

    private bool IsShowingPlaceholder => string.IsNullOrEmpty(Transcript);

    private string DisplayTranscript => !string.IsNullOrEmpty(Transcript) ? Transcript : Placeholder;

    private string DurationLabel => ArcAiHelper.FormatTimerClock(DurationSeconds);

    private bool CanCommit => !Disabled && !string.IsNullOrWhiteSpace(Transcript);

    /// <summary>Starts dictation listening when enabled.</summary>
    public void StartListening()
    {
        if (Disabled || Listening) return;
        Listening = true;
        OnListeningChange?.Invoke(true);
    }

    /// <summary>Stops dictation listening and optionally commits any non-empty <see cref="Transcript"/>.</summary>
    public void StopListening(bool commit = true)
    {
        if (!Listening) return;
        Listening = false;
        OnListeningChange?.Invoke(false);
        if (commit && !string.IsNullOrWhiteSpace(Transcript))
        {
            CommitTranscript();
        }
    }

    /// <summary>Toggles <see cref="Listening"/> state and commits non-empty <see cref="Transcript"/> when stopping.</summary>
    public void ToggleListening()
    {
        if (Disabled) return;
        if (Listening)
        {
            StopListening(commit: true);
        }
        else
        {
            StartListening();
        }
    }

    /// <summary>Commits the current <see cref="Transcript"/> to <see cref="OnTranscriptCommit"/>.</summary>
    public void CommitTranscript()
    {
        if (Disabled || string.IsNullOrWhiteSpace(Transcript)) return;
        OnTranscriptCommit?.Invoke(Transcript);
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
            _ = Listening;
            _ = Transcript;
            _ = DurationSeconds;
            _ = Disabled;
            SyncWaveform(arena);
            SyncSemantics(arena, rootNode);
        }, scheduler));

        disposables.Add(SubscribeArenaTheme(arena, nextTheme =>
        {
            RecordTheme(in nextTheme);
            SyncWaveform(arena);
        }));

        disposables.Add(new ActionDisposable(() =>
        {
            if (!_waveCanvasNode.IsNone && arena.IsAlive(_waveCanvasNode))
            {
                VectorPathTable.TryGetFor(arena)?.Clear(arena, _waveCanvasNode);
            }
            _waveCanvasNode = NodeId.None;
        }));

        BindConfigThemeIfPresent(arena, rootNode, ref disposables);
    }

    protected override void RegisterOwnStyleSheet(
        NodeArena arena,
        in ResolvedTheme theme,
        StyleSheetCache cache,
        ArcConfigProvider? config)
    {
        var token = ArcAiToken.FromTheme(in theme, config, out var patchHash);
        ActiveStyleSheet = RegisterGeneratedStyleSheet(arena, in theme, in token, cache, patchHash);
        SyncWaveform(arena);
    }

    protected override void SyncSemantics(NodeArena arena, NodeId rootNode)
    {
        ApplyRootSemantics(
            arena,
            rootNode,
            role: SemanticsRole.Button,
            name: Listening ? "Stop dictation" : "Start dictation",
            value: !string.IsNullOrEmpty(Transcript) ? Transcript : (Listening ? "Listening" : "Idle"),
            isEnabled: !Disabled,
            isFocusable: !Disabled,
            isChecked: Listening);
    }

    private void SyncWaveform(NodeArena arena)
    {
        if (!Listening || _waveCanvasNode.IsNone || !arena.IsAlive(_waveCanvasNode)) return;

        var theme = CurrentTheme;
        var cfg = Config ?? ResolveAmbientThemeContext()?.Provider;
        var token = ArcAiToken.FromTheme(in theme, cfg, out _);

        var barWidth = 3f;
        var gap = 3f;
        var builder = new VectorPathBuilder(40);
        for (var i = 0; i < WaveLevels.Length; i++)
        {
            var barH = MathF.Max(4f, WaveHeight * WaveLevels[i]);
            var x = (i * (barWidth + gap)) + 1f;
            var y = (WaveHeight - barH) * 0.5f;
            ArcAiHelper.AppendRoundedRect(builder, x, y, barWidth, barH, 1.5f);
        }

        var layer = ArcAiHelper.CreateFillLayer(builder.Build(), WaveWidth, WaveHeight, token.DangerColor);
        VectorPathTable.For(arena).SetLayer(arena, _waveCanvasNode, in layer);
    }

    private void HandleTriggerClick()
    {
        if (PushToTalk) return;
        ToggleListening();
    }

    private void HandleTriggerPointerDown(RoutedEvent evt)
    {
        if (!PushToTalk || Disabled) return;
        if (MountedArena is { } arena && !_triggerNode.IsNone && arena.IsAlive(_triggerNode))
        {
            _capturedPointerId = evt.PointerId;
            arena.SetPointerCapture(_triggerNode, evt.PointerId);
        }
        StartListening();
    }

    private void HandleTriggerPointerUp(RoutedEvent _)
    {
        // Commit first: releasing capture synchronously raises LostPointerCapture, whose cancel path would discard the transcript.
        if (PushToTalk && !Disabled)
        {
            StopListening(commit: true);
        }
        ReleaseTriggerCapture();
    }

    private void HandleTriggerPointerCancel(RoutedEvent _)
    {
        ReleaseTriggerCapture();
        if (!PushToTalk) return;
        StopListening(commit: false);
    }

    private void ReleaseTriggerCapture()
    {
        var pointerId = _capturedPointerId;
        _capturedPointerId = -1;
        if (pointerId >= 0 && MountedArena is { } arena && !_triggerNode.IsNone && arena.IsAlive(_triggerNode))
        {
            arena.ReleasePointerCapture(_triggerNode, pointerId);
        }
    }

    private void HandleTriggerKeyDown(RoutedEvent evt)
    {
        if (Disabled) return;
        var vk = (VirtualKey)evt.KeyCode;
        if (vk is VirtualKey.Enter or VirtualKey.Space)
        {
            evt.PreventDefault();
            ToggleListening();
        }
    }
}
