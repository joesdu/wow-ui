using System.Globalization;
using WowUI.Controls;
using WowUI.Core;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.ArcDesign;

/// <summary>
/// Audio playback deck (<c>ArcAudioPlayer.wowui</c> + <c>ArcAudioPlayer.wowui.cs</c>)
/// featuring a native GPU <see cref="VectorPath"/> interactive waveform bar scrubber,
/// controllable <see cref="System.TimeProvider"/> playback clock, playback rate selector, and mute/volume controls.
/// </summary>
public partial class ArcAudioPlayer
{
    private const float WaveformWidthPx = 300f;
    private const float WaveformHeightPx = 44f;

    private static readonly float[] DefaultPeaks =
    [
        0.25f, 0.42f, 0.68f, 0.54f, 0.86f, 0.94f, 0.62f, 0.48f, 0.72f, 0.80f,
        0.58f, 0.36f, 0.65f, 0.90f, 0.98f, 0.76f, 0.52f, 0.44f, 0.70f, 0.84f,
        0.64f, 0.46f, 0.78f, 0.92f, 0.74f, 0.50f, 0.38f, 0.60f, 0.82f, 0.66f,
        0.48f, 0.72f, 0.88f, 0.56f, 0.40f, 0.62f, 0.50f, 0.34f, 0.46f, 0.28f
    ];

    private static readonly double[] PlaybackRates = [0.75d, 1.0d, 1.25d, 1.5d, 2.0d];

    private TimeProvider _timeProvider = TimeProvider.System;
    private ReactiveScheduler? _mountedScheduler;
    private ITimer? _playbackTimer;
    private NodeId _waveformNode = NodeId.None;
    private bool _mounted;
    private bool _scrubbing;
    private int _capturedPointerId = -1;

    /// <summary>Controllable clock driving playback timer ticks (defaults to <see cref="TimeProvider.System"/>).</summary>
    public TimeProvider TimeProvider
    {
        get => _timeProvider;
        set => _timeProvider = value ?? TimeProvider.System;
    }

    /// <summary>Mounted GPU vector waveform canvas node.</summary>
    public NodeId WaveformNode => _waveformNode;

    /// <summary>Normalized playback progress ratio in <c>[0, 1]</c>.</summary>
    public double ProgressRatio
    {
        get
        {
            var dur = SafeDuration;
            if (dur <= 0d) return 0d;
            return Math.Clamp(SafePosition / dur, 0d, 1d);
        }
    }

    /// <summary>Formatted current position (<c>mm:ss</c> or <c>h:mm:ss</c>).</summary>
    public string FormattedPosition => ArcEditorsProShared.FormatTimeSeconds(SafePosition);

    /// <summary>Formatted track duration (<c>mm:ss</c> or <c>h:mm:ss</c>).</summary>
    public string FormattedDuration => ArcEditorsProShared.FormatTimeSeconds(SafeDuration);

    private double SafeDuration => double.IsFinite(DurationSeconds) && DurationSeconds > 0d ? DurationSeconds : 0d;

    private double SafePosition
    {
        get
        {
            var raw = double.IsFinite(PositionSeconds) && PositionSeconds > 0d ? PositionSeconds : 0d;
            var dur = SafeDuration;
            return dur > 0d ? Math.Min(raw, dur) : raw;
        }
    }

    private double SafeRate => double.IsFinite(PlaybackRate) && PlaybackRate > 0d ? Math.Clamp(PlaybackRate, 0.25d, 4.0d) : 1.0d;

    internal string PlaybackRateText
        => string.Create(CultureInfo.InvariantCulture, $"{SafeRate:0.##}x");

    internal string VolumePercentText
    {
        get
        {
            if (Muted) return "Muted";
            var vol = double.IsFinite(Volume) ? Math.Clamp(Volume, 0d, 1d) : 0.8d;
            return string.Create(CultureInfo.InvariantCulture, $"{Math.Round(vol * 100d):0}%");
        }
    }

    /// <summary>Toggles <see cref="Playing"/> state and invokes <see cref="OnPlayStateChange"/>.</summary>
    public void TogglePlay()
    {
        var next = !Playing;
        if (next && SafeDuration > 0d && SafePosition >= SafeDuration)
        {
            PositionSeconds = 0d;
        }
        Playing = next;
        UpdateTimerState();
        OnPlayStateChange?.Invoke(next);
    }

    /// <summary>Seeks to <paramref name="seconds"/> (clamped to <c>[0, DurationSeconds]</c>) and invokes <see cref="OnSeek"/>.</summary>
    public void Seek(double seconds)
    {
        var raw = double.IsFinite(seconds) ? seconds : 0d;
        var dur = SafeDuration;
        var clamped = dur > 0d ? Math.Clamp(raw, 0d, dur) : Math.Max(0d, raw);
        PositionSeconds = clamped;
        if (MountedArena is { } arena)
        {
            SyncWaveformVector(arena);
        }
        OnSeek?.Invoke(clamped);
    }

    /// <summary>
    /// Deterministically advances playback position by <paramref name="deltaSeconds"/> multiplied by <see cref="PlaybackRate"/>
    /// while <see cref="Playing"/> is true; stops automatically when reaching <see cref="DurationSeconds"/>.
    /// </summary>
    public void Advance(double deltaSeconds)
    {
        if (!Playing || !double.IsFinite(deltaSeconds) || deltaSeconds <= 0d)
        {
            return;
        }

        var next = SafePosition + deltaSeconds * SafeRate;
        var dur = SafeDuration;
        if (dur > 0d && next >= dur)
        {
            PositionSeconds = dur;
            Playing = false;
            StopTimer();
            if (MountedArena is { } arena)
            {
                SyncWaveformVector(arena);
            }
            OnPlayStateChange?.Invoke(false);
            return;
        }

        PositionSeconds = next;
        if (MountedArena is { } arena2)
        {
            SyncWaveformVector(arena2);
        }
    }

    /// <summary>Toggles audio <see cref="Muted"/> state.</summary>
    public void ToggleMute() => Muted = !Muted;

    /// <summary>Cycles <see cref="PlaybackRate"/> through standard playback speeds (<c>0.75x</c> to <c>2x</c>).</summary>
    public void CyclePlaybackRate()
    {
        var cur = SafeRate;
        var nextIdx = 0;
        for (var i = 0; i < PlaybackRates.Length; i++)
        {
            if (PlaybackRates[i] > cur + 0.01d)
            {
                nextIdx = i;
                break;
            }
        }
        PlaybackRate = PlaybackRates[nextIdx];
    }

    partial void OnBuilding(ref ComponentMountContext ctx, ref DisposableBag disposables)
    {
        AttachArena(ctx.Arena);
    }

    partial void OnBuilt(ref ComponentMountContext ctx, NodeId rootNode, ref DisposableBag disposables)
    {
        var arena = ctx.Arena;
        var pathNode = _waveformNode;
        var scheduler = ReactiveScheduler.Current;
        _mountedScheduler = scheduler;
        _mounted = true;

        disposables.Add(new ReactiveEffect(() =>
        {
            _ = Title;
            _ = Artist;
            _ = DurationSeconds;
            _ = PositionSeconds;
            _ = Playing;
            _ = WaveformPeaks;
            UpdateTimerState();
            SyncWaveformVector(arena);
            SyncSemantics(arena, rootNode);
        }, scheduler));

        disposables.Add(SubscribeArenaTheme(arena, nextTheme =>
        {
            RecordTheme(in nextTheme);
            SyncWaveformVector(arena);
        }));

        disposables.Add(new ActionDisposable(() =>
        {
            _mounted = false;
            StopTimer();
            _mountedScheduler = null;
            if (!pathNode.IsNone && arena.IsAlive(pathNode))
            {
                VectorPathTable.TryGetFor(arena)?.Clear(arena, pathNode);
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
        SyncWaveformVector(arena);
    }

    protected override void SyncSemantics(NodeArena arena, NodeId rootNode)
    {
        var stateLabel = Playing ? "Playing" : "Paused";
        ApplyRootSemantics(
            arena,
            rootNode,
            role: SemanticsRole.Group,
            name: string.IsNullOrWhiteSpace(Title) ? "Audio Player" : Title,
            value: $"{stateLabel}, {FormattedPosition} / {FormattedDuration}",
            isFocusable: true);
    }

    private void UpdateTimerState()
    {
        if (_mounted && Playing)
        {
            if (_playbackTimer is null)
            {
                var interval = TimeSpan.FromMilliseconds(100);
                _playbackTimer = _timeProvider.CreateTimer(
                    static state =>
                    {
                        var self = (ArcAudioPlayer)state!;
                        if (!self.Playing) return;
                        if (self._mountedScheduler is { } sched)
                        {
                            sched.PostToFrame(() =>
                            {
                                if (self.Playing) self.Advance(0.1d);
                            });
                        }
                        else
                        {
                            self.Advance(0.1d);
                        }
                    },
                    this,
                    interval,
                    interval);
            }
        }
        else
        {
            StopTimer();
        }
    }

    private void StopTimer()
    {
        _playbackTimer?.Dispose();
        _playbackTimer = null;
    }

    private void HandleWaveformPointerDown(RoutedEvent evt)
    {
        if (evt.PointerButton != 0) return;
        if (MountedArena is { } arena && !_waveformNode.IsNone && arena.IsAlive(_waveformNode))
        {
            _scrubbing = true;
            _capturedPointerId = evt.PointerId;
            arena.SetPointerCapture(_waveformNode, evt.PointerId);
        }
        SeekFromWaveformPointer(evt);
    }

    private void HandleWaveformPointerMove(RoutedEvent evt)
    {
        if (_scrubbing) SeekFromWaveformPointer(evt);
    }

    private void HandleWaveformPointerUp(RoutedEvent _) => EndWaveformScrub();
    private void HandleWaveformPointerCancel(RoutedEvent _) => EndWaveformScrub();

    private void EndWaveformScrub()
    {
        if (_capturedPointerId >= 0 && MountedArena is { } arena && !_waveformNode.IsNone && arena.IsAlive(_waveformNode))
        {
            arena.ReleasePointerCapture(_waveformNode, _capturedPointerId);
        }
        _capturedPointerId = -1;
        _scrubbing = false;
    }

    private void SeekFromWaveformPointer(RoutedEvent evt)
    {
        if (MountedArena is not { } arena || _waveformNode.IsNone || !arena.IsAlive(_waveformNode))
        {
            return;
        }

        var dur = SafeDuration;
        if (dur <= 0d) return;

        var box = OverlayPositioner.ComputeNodeViewportRect(arena, _waveformNode);
        var w = box.Width > 1f ? box.Width : WaveformWidthPx;
        var ratio = Math.Clamp((evt.PointerX - box.X) / w, 0f, 1f);
        Seek(ratio * dur);
    }

    private void HandleKeyDown(RoutedEvent evt)
    {
        var key = (VirtualKey)evt.KeyCode;
        if (key == VirtualKey.Space)
        {
            evt.PreventDefault();
            TogglePlay();
        }
        else if (key == VirtualKey.Left)
        {
            evt.PreventDefault();
            Seek(SafePosition - 5d);
        }
        else if (key == VirtualKey.Right)
        {
            evt.PreventDefault();
            Seek(SafePosition + 5d);
        }
        else if (key == VirtualKey.M)
        {
            evt.PreventDefault();
            ToggleMute();
        }
    }

    private void SyncWaveformVector(NodeArena arena)
    {
        if (_waveformNode.IsNone || !arena.IsAlive(_waveformNode))
        {
            return;
        }

        var theme = CurrentTheme;
        var cfg = Config ?? ResolveAmbientThemeContext()?.Provider;
        var token = ResolveArcToken(in theme, cfg, out _);
        var peaks = WaveformPeaks is { Count: > 0 } custom ? custom : DefaultPeaks;
        var count = peaks.Count;
        var w = WaveformWidthPx;
        var h = WaveformHeightPx;
        var progress = (float)ProgressRatio;

        var slot = w / Math.Max(1, count);
        var barW = MathF.Max(2f, slot * 0.62f);
        var barOffset = (slot - barW) * 0.5f;
        var barRadius = MathF.Min(token.RadiusXS, barW * 0.45f);
        var maxBarH = h - 4f;

        var playedBuilder = new VectorPathBuilder(count * 8);
        var unplayedBuilder = new VectorPathBuilder(count * 8);
        var hasPlayed = false;
        var hasUnplayed = false;

        for (var i = 0; i < count; i++)
        {
            var amp = float.IsFinite(peaks[i]) ? Math.Clamp(peaks[i], 0.08f, 1f) : 0.25f;
            var barH = MathF.Max(4f, amp * maxBarH);
            var bx = i * slot + barOffset;
            var by = (h - barH) * 0.5f;
            var barCenterRatio = (i + 0.5f) / count;

            if (progress > 0f && barCenterRatio <= progress)
            {
                ArcEditorsProShared.AppendRoundedRect(playedBuilder, bx, by, barW, barH, barRadius);
                hasPlayed = true;
            }
            else
            {
                ArcEditorsProShared.AppendRoundedRect(unplayedBuilder, bx, by, barW, barH, barRadius);
                hasUnplayed = true;
            }
        }

        var layers = new List<VectorPathLayer>(3);
        if (hasUnplayed)
        {
            layers.Add(ArcEditorsProShared.CreateFillLayer(unplayedBuilder.Build(), w, h, token.ControlTrack));
        }
        if (hasPlayed)
        {
            layers.Add(ArcEditorsProShared.CreateFillLayer(playedBuilder.Build(), w, h, token.Accent));
        }

        if (SafeDuration > 0d)
        {
            var headX = Math.Clamp(progress * w, 1f, w - 2f);
            var headBuilder = new VectorPathBuilder(6);
            ArcEditorsProShared.AppendRoundedRect(headBuilder, headX - 1f, 1f, 2f, h - 2f, 1f);
            layers.Add(ArcEditorsProShared.CreateFillLayer(headBuilder.Build(), w, h, token.AccentStrong));
        }

        VectorPathTable.For(arena).Set(arena, _waveformNode, new NodeVectorPathSpec(layers.ToArray()));
    }
}
