using System.Globalization;
using WowUI.Controls;
using WowUI.Core;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.ArcDesign;

/// <summary>
/// Video playback frame &amp; transport control bar (<c>ArcVideoPlayer.wowui</c> + <c>ArcVideoPlayer.wowui.cs</c>)
/// featuring a slotted viewport stage, interactive progress scrub bar, closed captions overlay,
/// playback rate selector, mute control, fullscreen toggle, and keyboard shortcuts.
/// </summary>
public partial class ArcVideoPlayer
{
    private static readonly double[] PlaybackRates = [0.5d, 1.0d, 1.25d, 1.5d, 2.0d];

    private NodeId _scrubTrackNode = NodeId.None;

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

    /// <summary>Formatted total video duration (<c>mm:ss</c> or <c>h:mm:ss</c>).</summary>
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

    internal float ResolvedWidth => ArcEditorsProShared.SanitizeDimension(WidthPx, 480f, 120f);
    internal float ResolvedHeight => ArcEditorsProShared.SanitizeDimension(HeightPx, 270f, 80f);

    internal CssLength ProgressWidthLength => CssLength.Percent((float)(ProgressRatio * 100d));

    internal string TimeSummaryText => $"{FormattedPosition} / {FormattedDuration}";

    internal string PlaybackRateText
        => string.Create(CultureInfo.InvariantCulture, $"{SafeRate:0.##}x");

    /// <summary>Toggles <see cref="Playing"/> state and invokes <see cref="OnPlayStateChange"/>.</summary>
    public void TogglePlay()
    {
        var next = !Playing;
        if (next && SafeDuration > 0d && SafePosition >= SafeDuration)
        {
            PositionSeconds = 0d;
        }
        Playing = next;
        OnPlayStateChange?.Invoke(next);
    }

    /// <summary>Seeks playback to <paramref name="seconds"/> (clamped to <c>[0, DurationSeconds]</c>) and invokes <see cref="OnSeek"/>.</summary>
    public void Seek(double seconds)
    {
        var raw = double.IsFinite(seconds) ? seconds : 0d;
        var dur = SafeDuration;
        var clamped = dur > 0d ? Math.Clamp(raw, 0d, dur) : Math.Max(0d, raw);
        PositionSeconds = clamped;
        OnSeek?.Invoke(clamped);
    }

    /// <summary>Toggles closed-caption display (<see cref="CaptionsEnabled"/>).</summary>
    public void ToggleCaptions() => CaptionsEnabled = !CaptionsEnabled;

    /// <summary>Toggles fullscreen presentation state (<see cref="IsFullScreen"/>) and invokes <see cref="OnFullScreenChange"/>.</summary>
    public void ToggleFullScreen()
    {
        var next = !IsFullScreen;
        IsFullScreen = next;
        OnFullScreenChange?.Invoke(next);
    }

    /// <summary>Toggles audio <see cref="Muted"/> state.</summary>
    public void ToggleMute() => Muted = !Muted;

    /// <summary>Cycles <see cref="PlaybackRate"/> through <c>0.5x</c> to <c>2x</c>.</summary>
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
        var scheduler = ReactiveScheduler.Current;

        disposables.Add(new ReactiveEffect(() =>
        {
            _ = Title;
            _ = Playing;
            _ = PositionSeconds;
            _ = DurationSeconds;
            _ = CaptionsEnabled;
            _ = IsFullScreen;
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
        var stateLabel = Playing ? "Playing" : "Paused";
        ApplyRootSemantics(
            arena,
            rootNode,
            role: SemanticsRole.Group,
            name: string.IsNullOrWhiteSpace(Title) ? "Video Player" : Title,
            value: $"{stateLabel}, {TimeSummaryText}",
            isFocusable: true);
    }

    private void HandleScrubPointerDown(RoutedEvent evt)
    {
        if (MountedArena is not { } arena || _scrubTrackNode.IsNone || !arena.IsAlive(_scrubTrackNode))
        {
            return;
        }

        var dur = SafeDuration;
        if (dur <= 0d) return;

        var box = OverlayPositioner.ComputeNodeViewportRect(arena, _scrubTrackNode);
        var w = box.Width > 1f ? box.Width : MathF.Max(1f, ResolvedWidth - 24f);
        var ratio = Math.Clamp((evt.PointerX - box.X) / w, 0f, 1f);
        Seek(ratio * dur);
    }

    private void HandleKeyDown(RoutedEvent evt)
    {
        var key = (VirtualKey)evt.KeyCode;
        if (key is VirtualKey.Space or VirtualKey.K)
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
        else if (key == VirtualKey.C)
        {
            evt.PreventDefault();
            ToggleCaptions();
        }
        else if (key == VirtualKey.F)
        {
            evt.PreventDefault();
            ToggleFullScreen();
        }
        else if (key == VirtualKey.M)
        {
            evt.PreventDefault();
            ToggleMute();
        }
    }
}
