using System.Diagnostics;

namespace WowUI.Desktop;

/// <summary>
/// Zero-allocation fixed-interval frame pacer for desktop render loops.
/// Supports VSync (<see cref="WowUIDesktopOptions.VSyncFps"/>), manual positive FPS caps, and
/// uncapped rendering (<see cref="WowUIDesktopOptions.UncappedFps"/>), tracking phase cleanly without
/// cumulative drift or post-idle catch-up bursts.
/// </summary>
public struct DesktopFramePacer
{
    private readonly long _frequency;
    private int _targetFps;
    private long _intervalTicks;
    private long _nextFrameDueTimestamp;

    /// <summary>Creates a new pacer configured with <paramref name="targetFps"/> and optional custom tick frequency.</summary>
    public DesktopFramePacer(int targetFps = WowUIDesktopOptions.VSyncFps, long? timestampFrequency = null)
    {
        _frequency = timestampFrequency is > 0 ? timestampFrequency.Value : Stopwatch.Frequency;
        _targetFps = WowUIDesktopOptions.NormalizeTargetFps(targetFps);
        _intervalTicks = ComputeIntervalTicks(_targetFps, _frequency);
        _nextFrameDueTimestamp = 0;
    }

    /// <summary>Normalized target FPS (<c>0</c> = VSync, <c>&gt; 0</c> = manual FPS cap, <c>-1</c> = uncapped).</summary>
    public readonly int TargetFps => _targetFps;

    /// <summary>True when a positive manual FPS cap is active.</summary>
    public readonly bool HasManualLimit => _targetFps > 0;

    /// <summary>True when uncapped rendering is explicitly selected.</summary>
    public readonly bool IsUncapped => _targetFps < 0;

    /// <summary>True when following display VSync.</summary>
    public readonly bool IsVSync => _targetFps == 0;

    /// <summary>Timer frequency in ticks per second used by this pacer.</summary>
    public readonly long TimestampFrequency => _frequency;

    /// <summary>Target interval between consecutive frames in ticks, or <c>0</c> when not manually limited.</summary>
    public readonly long IntervalTicks => _intervalTicks;

    /// <summary>Target interval between consecutive frames in milliseconds, or <c>0</c> when not manually limited.</summary>
    public readonly double TargetFrameIntervalMs => _targetFps > 0 ? 1000.0 / _targetFps : 0.0;

    /// <summary>Next scheduled frame timestamp in ticks, or <c>0</c> if the next frame may render immediately.</summary>
    public readonly long NextFrameDueTimestamp => _nextFrameDueTimestamp;

    /// <summary>Updates <see cref="TargetFps"/> and resets any pending frame deadline so changes take effect immediately.</summary>
    public void SetTargetFps(int targetFps)
    {
        var normalized = WowUIDesktopOptions.NormalizeTargetFps(targetFps);
        _targetFps = normalized;
        _intervalTicks = ComputeIntervalTicks(normalized, _frequency);
        _nextFrameDueTimestamp = 0;
    }

    /// <summary>Clears the scheduled deadline so the next frame renders immediately.</summary>
    public void Reset() => _nextFrameDueTimestamp = 0;

    /// <summary>Returns <see langword="true"/> if a frame is allowed to render at <paramref name="nowTimestamp"/>.</summary>
    public readonly bool IsFrameDue(long nowTimestamp)
        => _targetFps <= 0 || _nextFrameDueTimestamp == 0 || nowTimestamp >= _nextFrameDueTimestamp;

    /// <summary>Returns remaining ticks until the next frame is due, or <c>0</c> if already due or unlimited.</summary>
    public readonly long GetRemainingTicks(long nowTimestamp)
    {
        if (_targetFps <= 0 || _nextFrameDueTimestamp == 0) return 0;
        var remaining = _nextFrameDueTimestamp - nowTimestamp;
        return remaining > 0 ? remaining : 0;
    }

    /// <summary>Returns remaining milliseconds until the next frame is due, or <c>0</c> if already due or unlimited.</summary>
    public readonly double GetRemainingMs(long nowTimestamp)
    {
        var remaining = GetRemainingTicks(nowTimestamp);
        return remaining > 0 ? remaining * 1000.0 / _frequency : 0.0;
    }

    /// <summary>
    /// Records that a frame started rendering at <paramref name="frameStartTimestamp"/> and advances
    /// <see cref="NextFrameDueTimestamp"/> without drift or post-idle catch-up bursts.
    /// </summary>
    public void RecordFrameRendered(long frameStartTimestamp)
    {
        if (_targetFps <= 0)
        {
            _nextFrameDueTimestamp = 0;
            return;
        }

        if (_nextFrameDueTimestamp == 0)
        {
            _nextFrameDueTimestamp = frameStartTimestamp + _intervalTicks;
            return;
        }

        var next = _nextFrameDueTimestamp + _intervalTicks;
        if (next <= frameStartTimestamp || frameStartTimestamp - _nextFrameDueTimestamp >= _intervalTicks)
        {
            next = frameStartTimestamp + _intervalTicks;
        }
        _nextFrameDueTimestamp = next;
    }

    private static long ComputeIntervalTicks(int targetFps, long frequency)
        => targetFps > 0 ? Math.Max(1L, (long)Math.Round(frequency / (double)targetFps)) : 0L;
}
