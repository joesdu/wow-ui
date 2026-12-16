using WowUI.Platform.Abstractions;

namespace WowUI.Platform.Mobile.Ios;

/// <summary>
/// QuartzCore <c>CADisplayLink</c> frame pacer supporting standard 60Hz displays and 120Hz ProMotion
/// (<see cref="IosCaFrameRateRange"/>), with automatic background pause so zero frames or Metal drawables
/// are requested while the iOS app is inactive or backgrounded.
/// </summary>
public sealed class IosDisplayLinkPacer : IDisposable
{
    private readonly TimeProvider _timeProvider;
    private readonly Queue<Action<double>> _pendingCallbacks = new();
    private MobileAppLifecycleState _lifecycleState = MobileAppLifecycleState.Created;
    private SurfaceState _surfaceState = SurfaceState.None;
    private bool _manualPause;
    private bool _disposed;

    public IosDisplayLinkPacer(bool enableProMotion = true, TimeProvider? timeProvider = null)
    {
        _timeProvider = timeProvider ?? TimeProvider.System;
        FrameRateRange = enableProMotion ? IosCaFrameRateRange.ProMotion120Hz : IosCaFrameRateRange.Standard60Hz;
    }

    /// <summary>Active QuartzCore <c>preferredFrameRateRange</c> (60Hz or 120Hz ProMotion).</summary>
    public IosCaFrameRateRange FrameRateRange { get; private set; }

    /// <summary>Preferred refresh rate in Hz.</summary>
    public float PreferredFrameRateHz => FrameRateRange.Preferred;

    /// <summary>True when ProMotion (&gt; 60Hz) is requested.</summary>
    public bool IsProMotionEnabled => FrameRateRange.Maximum > 60f && FrameRateRange.Preferred > 60f;

    /// <summary>Target frame interval in milliseconds for <see cref="PreferredFrameRateHz"/>.</summary>
    public double TargetFrameIntervalMs => 1000.0 / MathF.Max(1f, FrameRateRange.Preferred);

    /// <summary>True while display link delivery is paused due to backgrounding, lost surface, manual pause, or disposal.</summary>
    public bool IsPaused => _disposed || _manualPause || !IsLifecycleActive(_lifecycleState) || _surfaceState != SurfaceState.Active;

    /// <summary>Total frame requests queued.</summary>
    public int ScheduledCallbackCount { get; private set; }

    /// <summary>Total frames actually delivered to callbacks.</summary>
    public int DeliveredFrameCount { get; private set; }

    /// <summary>Total display link ticks suppressed while paused.</summary>
    public int SuppressedTickCount { get; private set; }

    /// <summary>Last delivered <c>CADisplayLink.timestamp</c> in seconds.</summary>
    public double LastTimestampSeconds { get; private set; }

    /// <summary>Last delivered <c>CADisplayLink.targetTimestamp</c> in seconds.</summary>
    public double LastTargetTimestampSeconds { get; private set; }

    /// <summary>Number of callbacks currently awaiting the next active tick.</summary>
    public int PendingCallbackCount => _pendingCallbacks.Count;

    /// <summary>Configures <c>preferredFrameRateRange</c> (e.g. 60Hz battery saver vs 120Hz ProMotion).</summary>
    public void SetPreferredFrameRateRange(float minimumHz, float maximumHz, float preferredHz)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        var min = MathF.Max(1f, minimumHz);
        var max = MathF.Max(min, maximumHz);
        var pref = Math.Clamp(preferredHz, min, max);
        FrameRateRange = new IosCaFrameRateRange(min, max, pref);
    }

    /// <summary>Updates app lifecycle state, automatically pausing in background to avoid iOS Metal termination.</summary>
    public void UpdateLifecycleState(MobileAppLifecycleState state)
    {
        if (!_disposed)
        {
            _lifecycleState = state;
        }
    }

    /// <summary>Updates native <c>CAMetalLayer</c> surface state.</summary>
    public void UpdateSurfaceState(SurfaceState state)
    {
        if (!_disposed)
        {
            _surfaceState = state;
        }
    }

    /// <summary>Explicitly pauses display link delivery.</summary>
    public void Pause() => _manualPause = true;

    /// <summary>Clears manual pause (resumes delivery when app is foregrounded and surface is active).</summary>
    public void Resume()
    {
        if (!_disposed)
        {
            _manualPause = false;
        }
    }

    /// <summary>Schedules <paramref name="onDisplayLink"/> to run on the next active <c>CADisplayLink</c> tick.</summary>
    public void RequestNextFrame(Action<double> onDisplayLink)
    {
        ArgumentNullException.ThrowIfNull(onDisplayLink);
        ObjectDisposedException.ThrowIf(_disposed, this);

        _pendingCallbacks.Enqueue(onDisplayLink);
        ScheduledCallbackCount++;
    }

    /// <summary>Schedules a parameterless callback to run on the next active <c>CADisplayLink</c> tick.</summary>
    public void RequestNextFrame(Action onFrame)
    {
        ArgumentNullException.ThrowIfNull(onFrame);
        RequestNextFrame(_ => onFrame());
    }

    /// <summary>
    /// Processes a <c>CADisplayLink</c> tick. Returns the number of callbacks executed (always 0 while paused).
    /// </summary>
    public int OnDisplayLinkTick(double? timestampSeconds = null, double? targetTimestampSeconds = null)
    {
        if (_disposed)
        {
            return 0;
        }

        if (IsPaused)
        {
            SuppressedTickCount++;
            return 0;
        }

        var ts = timestampSeconds ?? ((double)_timeProvider.GetTimestamp() / _timeProvider.TimestampFrequency);
        var targetTs = targetTimestampSeconds ?? (ts + (1.0 / MathF.Max(1f, FrameRateRange.Preferred)));

        var batchCount = _pendingCallbacks.Count;
        if (batchCount == 0)
        {
            return 0;
        }

        LastTimestampSeconds = ts;
        LastTargetTimestampSeconds = targetTs;

        var executed = 0;
        for (var i = 0; i < batchCount; i++)
        {
            if (IsPaused)
            {
                break;
            }

            var callback = _pendingCallbacks.Dequeue();
            callback(ts);
            executed++;
        }

        if (executed > 0)
        {
            DeliveredFrameCount++;
        }

        return executed;
    }

    private static bool IsLifecycleActive(MobileAppLifecycleState state)
        => state is MobileAppLifecycleState.Created
            or MobileAppLifecycleState.Started
            or MobileAppLifecycleState.Resumed;

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _pendingCallbacks.Clear();
    }
}
