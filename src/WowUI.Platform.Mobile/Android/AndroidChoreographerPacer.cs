using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using WowUI.Platform.Abstractions;

namespace WowUI.Platform.Mobile.Android;

/// <summary>Native Android <c>AChoreographer</c> callback API tier resolved at runtime.</summary>
public enum AndroidChoreographerCallbackApi : byte
{
    None = 0,
    /// <summary>Android API 24–28 <c>AChoreographer_postFrameCallback</c> (<c>long</c>/<c>nint</c> frame time).</summary>
    Api24Legacy = 1,
    /// <summary>Android API 29+ <c>AChoreographer_postFrameCallback64</c> (<c>int64_t</c> frame time).</summary>
    Api29Frame64 = 2
}

/// <summary>
/// VSync frame pacer backed by Android <c>AChoreographer</c> with automatic background pausing
/// and runtime API 29 (<c>AChoreographer_postFrameCallback64</c>) to API 24 (<c>AChoreographer_postFrameCallback</c>) fallback.
/// When the app is <see cref="MobileAppLifecycleState.Paused"/>, <see cref="MobileAppLifecycleState.Stopped"/>,
/// <see cref="MobileAppLifecycleState.Destroyed"/>, or the surface is not <see cref="SurfaceState.Active"/>,
/// all VSync ticks are suppressed so zero CPU/GPU frames are wasted in the background.
/// </summary>
public sealed unsafe class AndroidChoreographerPacer : IDisposable
{
    private static readonly ConcurrentDictionary<nint, WeakReference<AndroidChoreographerPacer>> s_livePacers = new();
    private static readonly Lazy<(AndroidChoreographerCallbackApi Api, nint PostFnPtr)> s_resolvedNativeApi = new(ResolveNativeChoreographerApi);
    private static long s_nextToken;

    private readonly TimeProvider _timeProvider;
    private readonly Queue<Action<long>> _pendingCallbacks = new();
    private nint _callbackToken;
    private MobileAppLifecycleState _lifecycleState = MobileAppLifecycleState.Created;
    private SurfaceState _surfaceState = SurfaceState.None;
    private bool _manualPause;
    private bool _frameScheduled;
    private bool _nativeScheduled;
    private bool _isDispatching;
    private bool _disposed;

    public AndroidChoreographerPacer(float refreshRateHz = 60f, TimeProvider? timeProvider = null)
    {
        RefreshRateHz = MathF.Max(1f, refreshRateHz);
        _timeProvider = timeProvider ?? TimeProvider.System;
    }

    /// <summary>Selects the highest available <c>AChoreographer</c> callback export (API 29 64-bit preferred over API 24 legacy).</summary>
    public static AndroidChoreographerCallbackApi SelectCallbackApi(bool hasPostFrameCallback64, bool hasLegacyPostFrameCallback)
    {
        if (hasPostFrameCallback64)
        {
            return AndroidChoreographerCallbackApi.Api29Frame64;
        }

        return hasLegacyPostFrameCallback
            ? AndroidChoreographerCallbackApi.Api24Legacy
            : AndroidChoreographerCallbackApi.None;
    }

    /// <summary>Active native <c>AChoreographer</c> callback tier resolved on this runtime (<see cref="AndroidChoreographerCallbackApi.None"/> off-Android).</summary>
    public static AndroidChoreographerCallbackApi ResolvedNativeCallbackApi => s_resolvedNativeApi.Value.Api;

    /// <summary>Target display refresh rate in Hertz (typically 60, 90, or 120).</summary>
    public float RefreshRateHz { get; private set; }

    /// <summary>Target frame interval in milliseconds derived from <see cref="RefreshRateHz"/>.</summary>
    public double FrameIntervalMs => 1000.0 / RefreshRateHz;

    /// <summary>True when pacing is paused due to background lifecycle, lost surface, manual pause, or disposal.</summary>
    public bool IsPaused => _disposed || _manualPause || !IsLifecycleForeground(_lifecycleState) || _surfaceState != SurfaceState.Active;

    /// <summary>True while a VSync callback has been queued and is awaiting the next tick.</summary>
    public bool IsFrameScheduled => _frameScheduled && !IsPaused;

    /// <summary>Number of frame callbacks queued via <see cref="RequestNextFrame(Action{long})"/>.</summary>
    public int ScheduledCallbackCount { get; private set; }

    /// <summary>Number of distinct native VSync callback postings scheduled (guaranteed at most 1 per frame).</summary>
    public int NativeCallbackPostCount { get; private set; }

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
        else if (_pendingCallbacks.Count > 0)
        {
            EnsureNativeFrameScheduled();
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
        else if (_pendingCallbacks.Count > 0)
        {
            EnsureNativeFrameScheduled();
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
        if (!IsPaused && _pendingCallbacks.Count > 0)
        {
            EnsureNativeFrameScheduled();
        }
    }

    /// <summary>Schedules <paramref name="onVsync"/> to execute on the next active Choreographer VSync tick.</summary>
    public void RequestNextFrame(Action<long> onVsync)
    {
        ArgumentNullException.ThrowIfNull(onVsync);
        ObjectDisposedException.ThrowIf(_disposed, this);

        _pendingCallbacks.Enqueue(onVsync);
        ScheduledCallbackCount++;
        if (!IsPaused && !_isDispatching)
        {
            EnsureNativeFrameScheduled();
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

        // The scheduled native callback has now fired; clear pending flags before checking pause or dispatching.
        _nativeScheduled = false;
        _frameScheduled = false;

        if (IsPaused)
        {
            SuppressedTickCount++;
            return 0;
        }

        var timestampNanos = frameTimeNanos ?? GetTimestampNanos();
        var batchCount = _pendingCallbacks.Count;
        if (batchCount == 0)
        {
            return 0;
        }

        LastFrameTimestampNanos = timestampNanos;
        var executed = 0;
        _isDispatching = true;
        try
        {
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
        }
        finally
        {
            _isDispatching = false;
        }

        if (executed > 0)
        {
            DeliveredFrameCount++;
        }

        // Schedule at most ONE native VSync callback if callbacks re-requested another frame during dispatch.
        if (!IsPaused && _pendingCallbacks.Count > 0)
        {
            EnsureNativeFrameScheduled();
        }

        return executed;
    }

    private void EnsureNativeFrameScheduled()
    {
        if (IsPaused || _nativeScheduled)
        {
            return;
        }

        _frameScheduled = true;
        _nativeScheduled = true;
        NativeCallbackPostCount++;
        if (OperatingSystem.IsAndroid() && !PostNativeChoreographerCallbackIfAndroid())
        {
            // Reset _nativeScheduled when AChoreographer_getInstance() returns 0 (e.g. non-Looper thread)
            // so future RequestNextFrame/Resume calls on the Looper thread are never permanently deadlocked.
            _nativeScheduled = false;
        }
    }

    private bool PostNativeChoreographerCallbackIfAndroid()
    {
        if (!OperatingSystem.IsAndroid() || _disposed)
        {
            return false;
        }

        var (api, postFnPtr) = s_resolvedNativeApi.Value;
        if (api == AndroidChoreographerCallbackApi.None)
        {
            return false;
        }

        var choreographer = AndroidNativeInterop.AChoreographerGetInstance();
        if (choreographer == 0)
        {
            return false;
        }

        if (_callbackToken == 0)
        {
            _callbackToken = unchecked((nint)Interlocked.Increment(ref s_nextToken));
            s_livePacers[_callbackToken] = new WeakReference<AndroidChoreographerPacer>(this);
        }

        if (api == AndroidChoreographerCallbackApi.Api29Frame64 && postFnPtr != 0)
        {
            var post64 = (delegate* unmanaged[Cdecl]<nint, delegate* unmanaged[Cdecl]<long, nint, void>, nint, void>)postFnPtr;
            post64(choreographer, &OnNativeChoreographerFrame64, _callbackToken);
            return true;
        }

        if (api == AndroidChoreographerCallbackApi.Api24Legacy)
        {
            AndroidNativeInterop.AChoreographerPostFrameCallbackLegacy(
                choreographer,
                &OnNativeChoreographerFrameLegacy,
                _callbackToken);
            return true;
        }

        return false;
    }

    private static (AndroidChoreographerCallbackApi Api, nint PostFnPtr) ResolveNativeChoreographerApi()
    {
        if (!OperatingSystem.IsAndroid())
        {
            return (AndroidChoreographerCallbackApi.None, 0);
        }

        if (!NativeLibrary.TryLoad("libandroid.so", out var lib))
        {
            return (AndroidChoreographerCallbackApi.None, 0);
        }

        var has64 = NativeLibrary.TryGetExport(lib, "AChoreographer_postFrameCallback64", out var fn64) && fn64 != 0;
        var hasLegacy = NativeLibrary.TryGetExport(lib, "AChoreographer_postFrameCallback", out var fnLegacy) && fnLegacy != 0;
        var selected = SelectCallbackApi(has64, hasLegacy);
        // Keep libandroid.so loaded for process lifetime when holding the resolved function pointer.
        return selected switch
        {
            AndroidChoreographerCallbackApi.Api29Frame64 => (selected, fn64),
            AndroidChoreographerCallbackApi.Api24Legacy => (selected, fnLegacy),
            _ => (AndroidChoreographerCallbackApi.None, 0)
        };
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void OnNativeChoreographerFrame64(long frameTimeNanos, nint data)
        => DispatchNativeFrame(frameTimeNanos, data);

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void OnNativeChoreographerFrameLegacy(nint frameTimeNanos, nint data)
        => DispatchNativeFrame(unchecked((long)frameTimeNanos), data);

    private static void DispatchNativeFrame(long frameTimeNanos, nint data)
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
        _nativeScheduled = false;
        _pendingCallbacks.Clear();
        if (_callbackToken != 0)
        {
            _ = s_livePacers.TryRemove(_callbackToken, out _);
            _callbackToken = 0;
        }
    }
}
