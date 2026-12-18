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
    private readonly TimeProvider _timeProvider;
    private readonly Lock _pendingLock = new();
    private List<Type>? _pendingUpdatedTypes;
    private bool _remountScheduled;
    private int _cacheInvalidationCount;
    private DateTimeOffset _suppressRemountUntilUtc;
    private bool _disposed;

    private TComponent _current;
    private StyleSheetCache _styleCache;

    internal HotReloadMountHandle(HotReloadMountOptions<TComponent> options, HotReloadSession? session)
    {
        _options = options;
        _session = session;
        _timeProvider = options.TimeProvider ?? TimeProvider.System;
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

    /// <summary>UI frame reactive scheduler associated with this mount.</summary>
    public ReactiveScheduler Scheduler => _options.Scheduler;

    /// <summary>Latest hot-swapped stylesheet applied via the style-only fast path, or null if using compiled styles.</summary>
    public ResolvedStyleSheet? HotSwappedStyleSheet { get; private set; }

    /// <summary>Number of successful sub-100ms style-only swaps completed on this mount.</summary>
    public int StyleSwapGeneration { get; private set; }

    /// <summary>Number of successful sub-100ms in-place template static text/class patches completed on this mount.</summary>
    public int TemplatePatchGeneration { get; private set; }

    /// <summary>Node arena hosting this mounted component.</summary>
    internal NodeArena Arena => _options.Arena;

    /// <summary>Typed state bag preserved across remounts.</summary>
    public HotReloadStateBag StateBag { get; }

    /// <summary>Number of successful full remounts completed on this mount.</summary>
    public int ReloadGeneration { get; private set; }

    /// <summary>Returns the hot-swapped stylesheet if active; otherwise <paramref name="compiledFallback"/>.</summary>
    public ResolvedStyleSheet? GetEffectiveStyleSheet(ResolvedStyleSheet? compiledFallback)
        => HotSwappedStyleSheet ?? compiledFallback;

    /// <summary>
    /// Applies a hot-swapped <see cref="ResolvedStyleSheet"/> across the live component subtree on the UI thread
    /// without destroying nodes or losing any local component state.
    /// </summary>
    public HotReloadStyleApplyStats ApplyHotSwappedStyleSheet(
        ResolvedStyleSheet sheet,
        double totalEndToEndMs = 0d)
    {
        ArgumentNullException.ThrowIfNull(sheet);
        if (_disposed) return default;

        var arena = _options.Arena;
        if (_current.RootNode.IsNone || !arena.IsAlive(_current.RootNode))
        {
            return default;
        }

        var stats = HotReloadStyleApplier.ApplySubtree(arena, _current.RootNode, sheet, HotSwappedStyleSheet);
        HotSwappedStyleSheet = sheet;
        StyleSwapGeneration++;

        if ((stats.Impact & StyleChangeImpact.LayoutAffecting) != 0 && arena.IsAlive(_options.ParentNode))
        {
            arena.MarkDirty(_options.ParentNode, DirtyFlags.Layout | DirtyFlags.Paint);
        }

        var result = new HotReloadResult(
            MountKey: Key,
            Kind: HotReloadKind.StyleFastPath,
            Generation: StyleSwapGeneration,
            ElapsedMs: totalEndToEndMs,
            Succeeded: true,
            ErrorMessage: null,
            UpdatedTypes: null);

        LastResult = result;
        Reloaded?.Invoke(result);
        _session?.PublishReloadResult(result);
        return stats;
    }

    internal HotReloadTemplateApplyStats ApplyHotTemplatePatch(
        HotReloadTemplatePatchPlan plan,
        double totalEndToEndMs = 0d)
    {
        if (_disposed) return default;

        var arena = _options.Arena;
        if (_current.RootNode.IsNone || !arena.IsAlive(_current.RootNode))
        {
            return default;
        }

        var stats = HotReloadTemplatePatcher.Apply(arena, _current.RootNode, plan);
        if (stats.TotalUpdatedNodes == 0)
        {
            return stats;
        }

        TemplatePatchGeneration++;
        if (arena.IsAlive(_options.ParentNode))
        {
            arena.MarkDirty(_options.ParentNode, DirtyFlags.Layout | DirtyFlags.Paint);
        }

        var result = new HotReloadResult(
            MountKey: Key,
            Kind: HotReloadKind.TemplateFastPath,
            Generation: TemplatePatchGeneration,
            ElapsedMs: totalEndToEndMs,
            Succeeded: true,
            ErrorMessage: null,
            UpdatedTypes: null);

        LastResult = result;
        Reloaded?.Invoke(result);
        _session?.PublishReloadResult(result);
        return stats;
    }

    internal void WakeUiLoop() => _options.WakeUiLoop?.Invoke();

    internal void MarkStyleOnlySwapHandled(DateTimeOffset suppressUntilUtc)
    {
        lock (_pendingLock)
        {
            _suppressRemountUntilUtc = suppressUntilUtc;
        }
    }

    internal void ClearStyleOnlyRemountSuppression()
    {
        lock (_pendingLock)
        {
            _suppressRemountUntilUtc = DateTimeOffset.MinValue;
        }
    }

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
    /// Explicit requests bypass style-only duplicate-remount suppression.
    /// </summary>
    public void RequestRemount(Type[]? updatedTypes = null)
    {
        if (_disposed || _session is null) return;
        ClearStyleOnlyRemountSuppression();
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

            if (_suppressRemountUntilUtc > _timeProvider.GetUtcNow())
            {
                // Trailing MetadataUpdateHandler delta for a .wowui edit already handled by sub-100ms style fast path.
                return;
            }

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

        // Phase A (non-destructive): capture state, build replacement detached with node tracking so any mid-Build throw
        // rolls back every partial node & reactive effect while keeping the existing UI 100% intact.
        TComponent? next = null;
        var trackedBuildNodes = new List<NodeId>(16);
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

            next.MountTracked(arena, NodeId.None, trackedBuildNodes);
        }
        catch (Exception ex)
        {
            if (next is not null)
            {
                next.Unmount(arena);
                next.Dispose();
            }

            // Destroy any detached nodes created before Build() threw and never assigned to next.RootNode.
            for (var i = trackedBuildNodes.Count - 1; i >= 0; i--)
            {
                var orphan = trackedBuildNodes[i];
                if (arena.IsAlive(orphan))
                {
                    arena.DestroySubtree(orphan);
                }
            }

            _options.OnError?.Invoke(ex);
            return PublishFailure(t0, ex.Message, updatedTypes);
        }

        // Phase B (atomic swap with rollback if theme application throws): detach previous without destroying it yet,
        // attach next in the exact sibling slot, apply theme, and only unmount/dispose previous once theme succeeds.
        var previous = _current;
        var prevRoot = previous.RootNode;
        var prevAlive = !prevRoot.IsNone && arena.IsAlive(prevRoot);
        var nextSibling = prevAlive
            ? arena.GetTopology(prevRoot).NextSibling
            : NodeId.None;

        if (prevAlive)
        {
            arena.DetachFromParent(prevRoot);
        }

        if (!next.RootNode.IsNone)
        {
            arena.InsertBefore(_options.ParentNode, next.RootNode, nextSibling);
        }

        var nextStyleCache = new StyleSheetCache();
        try
        {
            _options.ConfigureAndApplyTheme?.Invoke(next, arena, nextStyleCache);
        }
        catch (Exception ex)
        {
            // Roll back replacement and restore previous component subtree intact.
            next.Unmount(arena);
            next.Dispose();
            if (prevAlive && arena.IsAlive(prevRoot))
            {
                arena.InsertBefore(_options.ParentNode, prevRoot, nextSibling);
                arena.MarkDirty(_options.ParentNode, DirtyFlags.Layout | DirtyFlags.Paint);
            }
            _options.OnError?.Invoke(ex);
            return PublishFailure(t0, ex.Message, updatedTypes);
        }

        _options.BeforeUnmount?.Invoke();
        previous.Unmount(arena);
        previous.Dispose();

        // Always swap to a fresh StyleSheetCache on full remount so updated GenerateStyles methods execute cleanly.
        if (HotSwappedStyleSheet is { IsScoped: false } prevGlobal)
        {
            StyleResolver.RemoveGlobalStyleSheet(arena, prevGlobal);
        }
        _styleCache = nextStyleCache;
        HotSwappedStyleSheet = null;
        _current = next;
        arena.MarkDirty(_options.ParentNode, DirtyFlags.Layout | DirtyFlags.Paint);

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
        if (HotSwappedStyleSheet is { IsScoped: false } prevGlobal)
        {
            StyleResolver.RemoveGlobalStyleSheet(_options.Arena, prevGlobal);
        }
        HotSwappedStyleSheet = null;
        _current.Unmount(_options.Arena);
        _current.Dispose();
    }
}
