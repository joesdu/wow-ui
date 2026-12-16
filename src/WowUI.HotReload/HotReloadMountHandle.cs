using System.Diagnostics;
using WowUI.Core;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.HotReload;

internal interface IHotReloadTarget
{
    string Key { get; }
    void OnClearCache(Type[]? updatedTypes);
    void ScheduleRemount(Type[]? updatedTypes);
}

/// <summary>
/// Manages the lifecycle, state preservation, and zero-reflection remounting of a single mounted component root.
/// </summary>
/// <typeparam name="TComponent">Mounted component type.</typeparam>
public sealed class HotReloadMountHandle<TComponent> : IHotReloadTarget, IDisposable where TComponent : WowComponent
{
    private readonly HotReloadMountOptions<TComponent> _options;
    private readonly HotReloadSession? _session;
    private readonly Lock _pendingLock = new();
    private List<Type>? _pendingUpdatedTypes;
    private bool _remountScheduled;
    private int _cacheInvalidationCount;
    private bool _disposed;

    private TComponent _current;
    private StyleSheetCache _styleCache;

    internal HotReloadMountHandle(HotReloadMountOptions<TComponent> options, HotReloadSession? session)
    {
        _options = options;
        _session = session;
        _styleCache = options.InitialStyleCache ?? new StyleSheetCache();
        StateBag = new HotReloadStateBag();

        using (options.Scheduler.EnterScope())
        {
            _current = options.Factory();
            _current.Mount(options.Arena, options.ParentNode);
            options.ConfigureAndApplyTheme?.Invoke(_current, options.Arena, _styleCache);
        }
    }

    internal static HotReloadMountHandle<TComponent> CreateStatic(HotReloadMountOptions<TComponent> options)
        => new(options, session: null);

    /// <summary>Stable mount key.</summary>
    public string Key => _options.Key;

    /// <summary>Currently mounted live component instance (replaced on each successful remount).</summary>
    public TComponent Component => _current;

    /// <summary>Active stylesheet cache (refreshed on Hot Reload cache invalidation).</summary>
    public StyleSheetCache StyleCache => _styleCache;

    /// <summary>Typed state bag preserved across remounts.</summary>
    public HotReloadStateBag StateBag { get; }

    /// <summary>Number of successful reloads completed on this mount.</summary>
    public int ReloadGeneration { get; private set; }

    /// <summary>Number of stylesheet cache invalidations received from Hot Reload.</summary>
    public int CacheInvalidationCount => Volatile.Read(ref _cacheInvalidationCount);

    /// <summary>Telemetry for the most recent reload attempt, if any.</summary>
    public HotReloadResult? LastResult { get; private set; }

    /// <summary>True when registered with an active Hot Reload session; false in trimmed Release/static mode.</summary>
    public bool IsHotReloadActive => _session is not null;

    /// <summary>Raised on the UI thread after each reload attempt completes or fails.</summary>
    public event Action<HotReloadResult>? Reloaded;

    /// <summary>
    /// Schedules a remount on the target's <see cref="ReactiveScheduler"/> (safe to call from any thread).
    /// </summary>
    public void RequestRemount(Type[]? updatedTypes = null)
    {
        if (_disposed || _session is null) return;
        ScheduleRemount(updatedTypes);
    }

    /// <summary>
    /// Executes a remount immediately on the current (UI) thread.
    /// </summary>
    public HotReloadResult RemountNow(Type[]? updatedTypes = null)
    {
        if (_disposed)
        {
            return new HotReloadResult(Key, HotReloadKind.FullRemount, ReloadGeneration, 0d, false, "Mount handle is disposed.", updatedTypes);
        }

        return ExecuteRemountOnUiThread(updatedTypes);
    }

    void IHotReloadTarget.OnClearCache(Type[]? updatedTypes)
    {
        Interlocked.Increment(ref _cacheInvalidationCount);
    }

    void IHotReloadTarget.ScheduleRemount(Type[]? updatedTypes) => ScheduleRemount(updatedTypes);

    private void ScheduleRemount(Type[]? updatedTypes)
    {
        bool shouldPost;
        lock (_pendingLock)
        {
            if (_disposed) return;

            if (updatedTypes is { Length: > 0 })
            {
                _pendingUpdatedTypes ??= new List<Type>(updatedTypes.Length);
                for (var i = 0; i < updatedTypes.Length; i++)
                {
                    if (!_pendingUpdatedTypes.Contains(updatedTypes[i]))
                    {
                        _pendingUpdatedTypes.Add(updatedTypes[i]);
                    }
                }
            }

            shouldPost = !_remountScheduled;
            _remountScheduled = true;
        }

        if (shouldPost)
        {
            _options.Scheduler.PostToFrame(DrainScheduledRemount);
            _options.WakeUiLoop?.Invoke();
        }
    }

    private void DrainScheduledRemount()
    {
        Type[]? updatedTypes;
        lock (_pendingLock)
        {
            if (_disposed || !_remountScheduled) return;
            _remountScheduled = false;
            updatedTypes = _pendingUpdatedTypes is { Count: > 0 } list ? list.ToArray() : null;
            _pendingUpdatedTypes?.Clear();
        }

        ExecuteRemountOnUiThread(updatedTypes);
    }

    private HotReloadResult ExecuteRemountOnUiThread(Type[]? updatedTypes)
    {
        var t0 = Stopwatch.GetTimestamp();
        var arena = _options.Arena;

        if (!arena.IsAlive(_options.ParentNode))
        {
            return PublishFailure(t0, "Parent node is no longer alive in NodeArena.", updatedTypes);
        }

        using var schedulerScope = _options.Scheduler.EnterScope();

        // Phase A (non-destructive): capture state, build replacement detached so errors keep existing UI alive.
        TComponent? next = null;
        try
        {
            if (_current is IHotReloadState statefulCurrent)
            {
                statefulCurrent.CaptureHotReloadState(StateBag);
            }
            _options.CaptureState?.Invoke(_current, StateBag);

            next = _options.Factory();
            if (next is IHotReloadState statefulNext)
            {
                statefulNext.RestoreHotReloadState(StateBag);
            }
            _options.RestoreState?.Invoke(next, StateBag);

            next.Mount(arena, NodeId.None);
        }
        catch (Exception ex)
        {
            if (next is not null)
            {
                next.Unmount(arena);
                next.Dispose();
            }

            _options.OnError?.Invoke(ex);
            return PublishFailure(t0, ex.Message, updatedTypes);
        }

        // Phase B (atomic swap): record exact sibling slot, dispose & destroy previous subtree, attach replacement.
        var previous = _current;
        var nextSibling = arena.IsAlive(previous.RootNode)
            ? arena.GetTopology(previous.RootNode).NextSibling
            : NodeId.None;

        _options.BeforeUnmount?.Invoke();
        previous.Unmount(arena);
        previous.Dispose();

        if (!next.RootNode.IsNone)
        {
            arena.InsertBefore(_options.ParentNode, next.RootNode, nextSibling);
        }

        // Always swap to a fresh StyleSheetCache on full remount so updated GenerateStyles methods execute cleanly.
        _styleCache = new StyleSheetCache();
        _current = next;

        try
        {
            _options.ConfigureAndApplyTheme?.Invoke(next, arena, _styleCache);
            arena.MarkDirty(_options.ParentNode, DirtyFlags.Layout | DirtyFlags.Paint);
        }
        catch (Exception ex)
        {
            _options.OnError?.Invoke(ex);
            return PublishFailure(t0, ex.Message, updatedTypes);
        }

        ReloadGeneration++;
        var elapsedMs = ElapsedMs(t0, Stopwatch.GetTimestamp());
        var result = new HotReloadResult(
            MountKey: Key,
            Kind: HotReloadKind.FullRemount,
            Generation: ReloadGeneration,
            ElapsedMs: elapsedMs,
            Succeeded: true,
            ErrorMessage: null,
            UpdatedTypes: updatedTypes);

        LastResult = result;
        Reloaded?.Invoke(result);
        _session?.PublishReloadResult(result);
        return result;
    }

    private HotReloadResult PublishFailure(long startTimestamp, string errorMessage, Type[]? updatedTypes)
    {
        var result = new HotReloadResult(
            MountKey: Key,
            Kind: HotReloadKind.FullRemount,
            Generation: ReloadGeneration,
            ElapsedMs: ElapsedMs(startTimestamp, Stopwatch.GetTimestamp()),
            Succeeded: false,
            ErrorMessage: errorMessage,
            UpdatedTypes: updatedTypes);

        LastResult = result;
        Reloaded?.Invoke(result);
        _session?.PublishReloadResult(result);
        return result;
    }

    private static double ElapsedMs(long start, long end)
        => (end - start) * 1000.0 / Stopwatch.Frequency;

    /// <summary>Unregisters this handle from the Hot Reload session and unmounts/disposes the active component.</summary>
    public void Dispose()
    {
        lock (_pendingLock)
        {
            if (_disposed) return;
            _disposed = true;
            _remountScheduled = false;
            _pendingUpdatedTypes?.Clear();
        }

        _session?.Unregister(this);
        _current.Unmount(_options.Arena);
        _current.Dispose();
    }
}
