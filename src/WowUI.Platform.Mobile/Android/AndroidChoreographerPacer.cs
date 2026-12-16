using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using WowUI.Platform.Abstractions;

namespace WowUI.Platform.Mobile.Android;

/// <summary>
/// VSync frame pacer backed by Android <c>AChoreographer</c> with automatic background pausing.
/// When the app is <see cref="MobileAppLifecycleState.Paused"/>, <see cref="MobileAppLifecycleState.Stopped"/>,
/// <see cref="MobileAppLifecycleState.Destroyed"/>, or the surface is not <see cref="SurfaceState.Active"/>,
/// all VSync ticks are suppressed so zero CPU/GPU frames are wasted in the background.
/// </summary>
public sealed unsafe class AndroidChoreographerPacer : IDisposable
{
    private static readonly ConcurrentDictionary<nint, WeakReference<AndroidChoreographerPacer>> s_livePacers = new();
    private static long s_nextToken;

    private readonly TimeProvider _timeProvider;
    private readonly Queue<Action<long>> _pendingCallbacks = new();
    private nint _callbackToken;
    private MobileAppLifecycleState _lifecycleState = MobileAppLifecycleState.Created;
    private SurfaceState _surfaceState = SurfaceState.None;
    private bool _manualPause;
    private bool _frameScheduled;
    private bool _disposed;

    public AndroidChoreographerPacer(float refreshRateHz = 60f, TimeProvider? timeProvider = null)
    {
        RefreshRateHz = MathF.Max(1f, refreshRateHz);
        _timeProvider = timeProvider ?? TimeProvider.System;
    }

    /// <summary>Target display refresh rate in Hertz (typically 60, 90, or 120).</summary>
    public float RefreshRateHz { get; private set; }

    /// <summary>Target frame interval in milliseconds derived from <see cref="RefreshRateHz"/>.</summary>
    public double FrameIntervalMs => 1000.0 / RefreshRateHz;

    /// <summary>True when pacing is paused due to background lifecycle, lost surface, manual pause, or disposal.</summary>
    public bool IsPaused => _disposed || _manualPause || !IsLifecycleForeground(_lifecycleState) || _surfaceState != SurfaceState.Active;

    /// <summary>True while a VSync callback has been queued and is awaiting the next tick.</summary>
    public bool IsFrameScheduled => _frameScheduled && !IsPaused;

    /// <summary>Number of frame callbacks queued via <see cref="RequestNextFrame"/>.</summary>
    public int ScheduledCallbackCount { get; private set; }

    /// <summary>Number of VSync frames actually delivered to callbacks.</summary>
    public int DeliveredFrameCount { get; private set; }

    /// <summary>Number of VSync ticks ignored while paused (verifies zero wasted background work).</summary>
    public int SuppressedTickCount { get; private set; }

    /// <summary>Most recently delivered VSync timestamp in nanoseconds.</summary>
    public long LastFrameTimestampNanos { get; private set; }

    /// <summary>Number of pending callbacks currently waiting for the next active VSync tick.</summary>
    public int PendingCallbackCount => _pendingCallbacks.Count;

    /// <summary>Updates the target display refresh rate.</summary>
    public void SetRefreshRate(float refreshRateHz)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        RefreshRateHz = MathF.Max(1f, refreshRateHz);
    }

    /// <summary>Updates the lifecycle state and pauses/resumes frame pacing automatically.</summary>
    public void UpdateLifecycleState(MobileAppLifecycleState state)
    {
        if (_disposed)
        {
            return;
        }

        _lifecycleState = state;
        if (IsPaused)
        {
            _frameScheduled = false;
        }
        else if (_pendingCallbacks.Count > 0 && !_frameScheduled)
        {
            _frameScheduled = true;
            PostNativeChoreographerCallbackIfAndroid();
        }
    }

    /// <summary>Updates the native surface state and pauses/resumes frame pacing automatically.</summary>
    public void UpdateSurfaceState(SurfaceState state)
    {
        if (_disposed)
        {
            return;
        }

        _surfaceState = state;
        if (IsPaused)
        {
            _frameScheduled = false;
        }
        else if (_pendingCallbacks.Count > 0 && !_frameScheduled)
        {
            _frameScheduled = true;
            PostNativeChoreographerCallbackIfAndroid();
        }
    }

    /// <summary>Explicitly pauses VSync delivery regardless of lifecycle/surface state.</summary>
    public void Pause()
    {
        _manualPause = true;
        _frameScheduled = false;
    }

    /// <summary>Clears an explicit manual pause; delivery resumes if lifecycle and surface are active.</summary>
    public void Resume()
    {
        if (_disposed)
        {
            return;
        }

        _manualPause = false;
        if (!IsPaused && _pendingCallbacks.Count > 0 && !_frameScheduled)
        {
            _frameScheduled = true;
            PostNativeChoreographerCallbackIfAndroid();
        }
    }

    /// <summary>Schedules <paramref name="onVsync"/> to execute on the next active Choreographer VSync tick.</summary>
    public void RequestNextFrame(Action<long> onVsync)
    {
        ArgumentNullException.ThrowIfNull(onVsync);
        ObjectDisposedException.ThrowIf(_disposed, this);

        _pendingCallbacks.Enqueue(onVsync);
        ScheduledCallbackCount++;
        if (!IsPaused && !_frameScheduled)
        {
            _frameScheduled = true;
            PostNativeChoreographerCallbackIfAndroid();
        }
    }

    /// <summary>Schedules a parameterless callback to execute on the next active Choreographer VSync tick.</summary>
    public void RequestNextFrame(Action onFrame)
    {
        ArgumentNullException.ThrowIfNull(onFrame);
        RequestNextFrame(_ => onFrame());
    }

    /// <summary>
    /// Processes a Choreographer VSync tick at <paramref name="frameTimeNanos"/> (or the current <see cref="TimeProvider"/> timestamp).
    /// Returns the number of callbacks executed (always 0 while <see cref="IsPaused"/> is true).
    /// </summary>
    public int OnVsyncTick(long? frameTimeNanos = null)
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

        var timestampNanos = frameTimeNanos ?? GetTimestampNanos();
        _frameScheduled = false;

        var batchCount = _pendingCallbacks.Count;
        if (batchCount == 0)
        {
            return 0;
        }

        LastFrameTimestampNanos = timestampNanos;
        var executed = 0;
        for (var i = 0; i < batchCount; i++)
        {
            if (IsPaused)
            {
                break;
            }

            var callback = _pendingCallbacks.Dequeue();
            callback(timestampNanos);
            executed++;
        }

        if (executed > 0)
        {
            DeliveredFrameCount++;
        }

        if (!IsPaused && _pendingCallbacks.Count > 0)
        {
            _frameScheduled = true;
            PostNativeChoreographerCallbackIfAndroid();
        }

        return executed;
    }

    private void PostNativeChoreographerCallbackIfAndroid()
    {
        if (!OperatingSystem.IsAndroid() || _disposed)
        {
            return;
        }

        var choreographer = AndroidNativeInterop.AChoreographerGetInstance();
        if (choreographer == 0)
        {
            return;
        }

        if (_callbackToken == 0)
        {
            _callbackToken = unchecked((nint)Interlocked.Increment(ref s_nextToken));
            s_livePacers[_callbackToken] = new WeakReference<AndroidChoreographerPacer>(this);
        }

        AndroidNativeInterop.AChoreographerPostFrameCallback64(
            choreographer,
            &OnNativeChoreographerFrame,
            _callbackToken);
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void OnNativeChoreographerFrame(long frameTimeNanos, nint data)
    {
        if (data == 0)
        {
            return;
        }

        try
        {
            if (s_livePacers.TryGetValue(data, out var weakRef)
                && weakRef.TryGetTarget(out var pacer)
                && !pacer._disposed)
            {
                _ = pacer.OnVsyncTick(frameTimeNanos);
            }
        }
        catch
        {
            // Never allow managed exceptions to cross the native AChoreographer C callback boundary.
        }
    }

    private long GetTimestampNanos()
    {
        var ticks = _timeProvider.GetTimestamp();
        return (long)((double)ticks * 1_000_000_000.0 / _timeProvider.TimestampFrequency);
    }

    private static bool IsLifecycleForeground(MobileAppLifecycleState state)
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
        _frameScheduled = false;
        _pendingCallbacks.Clear();
        if (_callbackToken != 0)
        {
            _ = s_livePacers.TryRemove(_callbackToken, out _);
            _callbackToken = 0;
        }
    }
}
