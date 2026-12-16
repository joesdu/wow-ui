using WowUI.Core;

namespace WowUI.HotReload;

/// <summary>
/// Thread-safe coordinator tracking mounted component roots and broadcasting .NET Hot Reload updates.
/// Applications typically use <see cref="Default"/> via <see cref="HotReloadHost"/>, while tests can create isolated instances.
/// </summary>
public sealed class HotReloadSession
{
    /// <summary>Process-wide default Hot Reload session wired to the Debug MetadataUpdateHandler.</summary>
    public static HotReloadSession Default { get; } = new();

    private readonly Lock _gate = new();
    private readonly List<IHotReloadTarget> _targets = new();
    private int _clearCacheCount;
    private int _updateCount;

    /// <summary>Number of mounted component roots currently registered in this session.</summary>
    public int RegisteredMountCount
    {
        get
        {
            lock (_gate)
            {
                return _targets.Count;
            }
        }
    }

    /// <summary>Total number of <see cref="NotifyClearCache"/> notifications received.</summary>
    public int TotalClearCacheCount => Volatile.Read(ref _clearCacheCount);

    /// <summary>Total number of <see cref="NotifyUpdateApplication"/> notifications received.</summary>
    public int TotalUpdateCount => Volatile.Read(ref _updateCount);

    /// <summary>Raised on the UI thread whenever any registered mount completes or fails a reload.</summary>
    public event Action<HotReloadResult>? AnyReloaded;

    /// <summary>Mounts a component and registers it for live Hot Reload remounts within this session.</summary>
    public HotReloadMountHandle<TComponent> Mount<TComponent>(HotReloadMountOptions<TComponent> options)
        where TComponent : WowComponent
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentException.ThrowIfNullOrEmpty(options.Key);
        ArgumentNullException.ThrowIfNull(options.Arena);
        ArgumentNullException.ThrowIfNull(options.Scheduler);
        ArgumentNullException.ThrowIfNull(options.Factory);

        var handle = new HotReloadMountHandle<TComponent>(options, this);
        lock (_gate)
        {
            _targets.Add(handle);
        }

        return handle;
    }

    /// <summary>
    /// Broadcasts cache invalidation to all registered mounts (called by MetadataUpdateHandler.ClearCache).
    /// Safe to invoke from any thread.
    /// </summary>
    public void NotifyClearCache(Type[]? updatedTypes)
    {
        Interlocked.Increment(ref _clearCacheCount);
        IHotReloadTarget[] snapshot;
        lock (_gate)
        {
            snapshot = _targets.ToArray();
        }

        for (var i = 0; i < snapshot.Length; i++)
        {
            snapshot[i].OnClearCache(updatedTypes);
        }
    }

    /// <summary>
    /// Schedules UI-thread remounts on all registered mounts (called by MetadataUpdateHandler.UpdateApplication).
    /// Safe to invoke from any thread.
    /// </summary>
    public void NotifyUpdateApplication(Type[]? updatedTypes)
    {
        Interlocked.Increment(ref _updateCount);
        IHotReloadTarget[] snapshot;
        lock (_gate)
        {
            snapshot = _targets.ToArray();
        }

        for (var i = 0; i < snapshot.Length; i++)
        {
            snapshot[i].ScheduleRemount(updatedTypes);
        }
    }

    internal void Unregister(IHotReloadTarget target)
    {
        lock (_gate)
        {
            _targets.Remove(target);
        }
    }

    internal void PublishReloadResult(in HotReloadResult result)
    {
        AnyReloaded?.Invoke(result);
    }
}

/// <summary>
/// Primary application entry point for Hot Reload. Automatically short-circuits to static mounting
/// when <see cref="HotReloadFeature.IsSupported"/> is false so Release / Native AOT builds trim Hot Reload away.
/// </summary>
public static class HotReloadHost
{
    /// <summary>
    /// Mounts a component root. In Debug builds with Hot Reload enabled, registers it for live remounting;
    /// in Release / Native AOT builds where the feature switch is false, mounts statically with zero Hot Reload overhead.
    /// </summary>
    public static HotReloadMountHandle<TComponent> Mount<TComponent>(HotReloadMountOptions<TComponent> options)
        where TComponent : WowComponent
    {
        ArgumentNullException.ThrowIfNull(options);
        if (!HotReloadFeature.IsSupported)
        {
            return HotReloadMountHandle<TComponent>.CreateStatic(options);
        }

        var session = options.Session ?? HotReloadSession.Default;
        return session.Mount(options);
    }

    /// <summary>
    /// Attaches a sub-100ms &lt;style&gt;-only file watcher to <paramref name="handle"/> in Debug builds.
    /// Returns null in Release / Native AOT builds where <see cref="HotReloadFeature.IsSupported"/> is trimmed to false,
    /// allowing the trimmer to remove FileSystemWatcher, WowUiParser, and style evaluator completely.
    /// </summary>
    public static IHotReloadStyleSubscription? AttachStyleWatcher<TComponent>(
        HotReloadMountHandle<TComponent> handle,
        WowUiStyleWatcherOptions options)
        where TComponent : WowComponent
    {
        ArgumentNullException.ThrowIfNull(handle);
        ArgumentNullException.ThrowIfNull(options);
        if (!HotReloadFeature.IsSupported || !handle.IsHotReloadActive)
        {
            return null;
        }

        return new WowUiStyleWatcher<TComponent>(handle, options);
    }
}
