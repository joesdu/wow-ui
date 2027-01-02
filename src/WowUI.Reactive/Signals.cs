using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;
using WowUI.Core;

namespace WowUI.Reactive;

/// <summary>An observer node that participates in reactive dirty propagation and recomputation.</summary>
public interface IReactiveObserver
{
    void MarkDirty();
    void Recompute();
}

/// <summary>
/// Internal extension for derived observers (<see cref="Computed{T}"/>) that can enter a cheap
/// "maybe dirty" (<see cref="MarkCheck"/>) state when notified by another derived node instead of
/// unconditionally recomputing.
/// </summary>
internal interface IReactiveCheckObserver : IReactiveObserver
{
    void MarkCheck();
}

internal interface IReactiveNotifiedResettable
{
    void ResetSubscribersNotified();
}

/// <summary>A node that can be read inside a tracking scope, exposes a monotonic version, and notifies subscribers.</summary>
internal interface IReactiveSource
{
    long Version { get; }
    bool TryRefreshForChangeCheck(long seenVersion);
    void AddSubscriber(IReactiveObserver observer);
    void RemoveSubscriber(IReactiveObserver observer);
}

/// <summary>Receives every source read while it is the active tracker on the current thread.</summary>
internal interface IDependencyCollector
{
    ReactiveScheduler Scheduler { get; }
    void RecordDependency(IReactiveSource source, long seenVersion);
}

internal readonly struct DependencyEntry(IReactiveSource source, long seenVersion)
{
    public const long InvalidVersion = -1;

    public readonly IReactiveSource Source = source;
    public readonly long SeenVersion = seenVersion;
}

/// <summary>
/// Observer-side half of the bidirectional dependency graph with per-dependency version snapshots.
/// Each run records the sources (and versions) it reads; <see cref="End"/> diffs that set against the
/// previous run so dropped sources are unsubscribed, new sources are subscribed (when active), and
/// unchanged links are left untouched.
/// </summary>
internal sealed class DependencySet
{
    private List<DependencyEntry> _current = [with(4)];
    private List<DependencyEntry> _next = [with(4)];
    private bool _tracking;

    public int Count => _current.Count;

    public void Begin()
    {
        _next.Clear();
        _tracking = true;
    }

    public void Record(IReactiveSource source, long seenVersion)
    {
        if (!_tracking) return;
        var existingIndex = IndexOf(_next, source);
        if (existingIndex >= 0)
        {
            // Keep InvalidVersion sticky if a previous read in this run faulted; otherwise record latest read version.
            if (_next[existingIndex].SeenVersion != DependencyEntry.InvalidVersion)
            {
                _next[existingIndex] = new DependencyEntry(source, seenVersion);
            }
            return;
        }
        _next.Add(new DependencyEntry(source, seenVersion));
    }

    public void End(IReactiveObserver owner, bool subscribeToSources, out bool newlyAddedSourceAlreadyChanged)
    {
        _tracking = false;
        newlyAddedSourceAlreadyChanged = false;

        if (subscribeToSources)
        {
            for (var i = 0; i < _current.Count; i++)
            {
                var source = _current[i].Source;
                if (IndexOf(_next, source) < 0)
                {
                    source.RemoveSubscriber(owner);
                }
            }

            for (var i = 0; i < _next.Count; i++)
            {
                var entry = _next[i];
                if (IndexOf(_current, entry.Source) < 0)
                {
                    entry.Source.AddSubscriber(owner);
                    if (entry.SeenVersion != DependencyEntry.InvalidVersion &&
                        entry.Source.Version != entry.SeenVersion)
                    {
                        newlyAddedSourceAlreadyChanged = true;
                    }
                }
            }
        }

        (_current, _next) = (_next, _current);
        _next.Clear();
    }

    public void SubscribeAll(IReactiveObserver owner)
    {
        for (var i = 0; i < _current.Count; i++)
        {
            _current[i].Source.AddSubscriber(owner);
        }
    }

    public void UnsubscribeAll(IReactiveObserver owner)
    {
        for (var i = 0; i < _current.Count; i++)
        {
            _current[i].Source.RemoveSubscriber(owner);
        }
    }

    public void Clear(IReactiveObserver owner, bool subscribed)
    {
        _tracking = false;
        if (subscribed)
        {
            for (var i = 0; i < _current.Count; i++)
            {
                _current[i].Source.RemoveSubscriber(owner);
            }
        }
        _current.Clear();
        _next.Clear();
    }

    public bool HaveAnyChanged()
    {
        for (var i = 0; i < _current.Count; i++)
        {
            var entry = _current[i];
            if (entry.SeenVersion == DependencyEntry.InvalidVersion ||
                entry.Source.TryRefreshForChangeCheck(entry.SeenVersion))
            {
                return true;
            }
        }
        return false;
    }

    // Dependency sets are typically a handful of entries, where a linear scan beats hashing
    // and preserves evaluation order so conditional short-circuiting skips stale branches.
    private static int IndexOf(List<DependencyEntry> list, IReactiveSource source)
    {
        for (var i = 0; i < list.Count; i++)
        {
            if (ReferenceEquals(list[i].Source, source)) return i;
        }
        return -1;
    }
}

/// <summary>Source-side half of the dependency graph: the observers currently subscribed to a node.</summary>
internal sealed class SubscriberList
{
    private readonly List<IReactiveObserver> _observers = [with(2)];

    public int Count => _observers.Count;

    public void Add(IReactiveObserver observer) => _observers.Add(observer);

    public void Remove(IReactiveObserver observer) => _observers.Remove(observer);

    public void Clear() => _observers.Clear();

    public void NotifyDirty()
    {
        // MarkDirty only flags or enqueues; subscription changes happen later in Recompute,
        // so the list is not structurally modified while it is being iterated here.
        for (var i = 0; i < _observers.Count; i++)
        {
            _observers[i].MarkDirty();
        }
    }

    public void NotifyMaybeDirty()
    {
        for (var i = 0; i < _observers.Count; i++)
        {
            var observer = _observers[i];
            if (observer is IReactiveCheckObserver checkObserver)
            {
                checkObserver.MarkCheck();
            }
            else
            {
                observer.MarkDirty();
            }
        }
    }
}

/// <summary>
/// Lexical scope that temporarily binds <see cref="ReactiveScheduler.Current"/> on the current thread
/// to a specific app or window scheduler instance, restoring the previous ambient scheduler on disposal.
/// </summary>
public ref struct ReactiveSchedulerScope : IDisposable
{
    private readonly ReactiveScheduler? _previous;
    private bool _active;

    internal ReactiveSchedulerScope(ReactiveScheduler next)
    {
        _previous = ReactiveScheduler.SwapAmbientCurrent(next);
        _active = true;
    }

    /// <summary>Restores the previous ambient scheduler on this thread.</summary>
    public void Dispose()
    {
        if (!_active) return;
        _active = false;
        ReactiveScheduler.RestoreAmbientCurrent(_previous);
    }
}

/// <summary>
/// Frame-batched glitch-free reactive scheduler shared by Signals, MVVM, R3, and Rx.NET.
/// Each application or window should own its own instance; <see cref="Current"/> provides a
/// thread-local ambient default (overridable via <see cref="EnterScope"/>) for compatibility with
/// parameterless signal/effect creation such as compiler-generated bindings.
/// </summary>
public sealed class ReactiveScheduler
{
    /// <summary>Default maximum number of cascading flush passes allowed within a single <see cref="FlushFrame"/>.</summary>
    public const int DefaultMaxFlushIterations = 100;

    [ThreadStatic]
    private static ReactiveScheduler? t_current;

    /// <summary>
    /// Gets the ambient scheduler for the current thread. Lazily creates a thread-owned default
    /// scheduler if none is currently scoped via <see cref="EnterScope"/>.
    /// </summary>
    public static ReactiveScheduler Current => t_current ??= new ReactiveScheduler();

    [field: ThreadStatic]
    internal static IDependencyCollector? ActiveTracker { get; set; }

    private readonly Queue<IReactiveObserver> _dirtyQueue = new();
    private readonly HashSet<IReactiveObserver> _scheduled = [];
    private readonly List<IReactiveObserver> _batchedQueue = [];
    private readonly HashSet<IReactiveObserver> _batchedSet = [];
    private readonly List<Action> _afterFlushQueue = [];
    private readonly HashSet<Action> _afterFlushSet = [];
    private readonly Queue<Action> _uiFrameActions = new();
    private readonly List<IReactiveNotifiedResettable> _notifiedComputeds = [];
    private readonly Lock _actionLock = new();

    private int _batchDepth;
    private bool _flushRequestedDuringBatch;
    private long _totalNotifications;
    private int _activeEffectsCount;

    internal int EvaluationDepth { get; set; }
    internal Exception? ActiveCycleException { get; set; }
    internal long GlobalVersion { get; private set; }

    /// <summary>Managed thread ID that owns this scheduler and may mutate its reactive graph directly.</summary>
    public int OwnerThreadId { get; } = Environment.CurrentManagedThreadId;

    /// <summary>Total observer notifications enqueued on this scheduler.</summary>
    public long TotalNotifications => Volatile.Read(ref _totalNotifications);

    /// <summary>Raised whenever <see cref="PostToFrame"/> enqueues external/async work so an idle OS event loop wakes promptly.</summary>
    public event Action? FrameWorkEnqueued;

    /// <summary>True when one or more cross-thread or async continuations are waiting to run in <see cref="FlushFrame"/>.</summary>
    public bool HasPendingFrameActions
    {
        get
        {
            lock (_actionLock)
            {
                return _uiFrameActions.Count > 0;
            }
        }
    }

    /// <summary>True when this scheduler has queued dirty observers or posted frame actions waiting to flush.</summary>
    public bool HasPendingWork => _dirtyQueue.Count > 0 || HasPendingFrameActions;

    /// <summary>Creates an <see cref="IUiDispatcher"/> marshalling async continuations onto this scheduler's <see cref="PostToFrame"/>.</summary>
    public IUiDispatcher CreateDispatcher(Action? wakeUiLoop = null)
        => new UiDispatcher(PostToFrame, wakeUiLoop, OwnerThreadId);

    /// <summary>
    /// Executes <paramref name="func"/> without registering any signal reads on the current thread's active tracker.
    /// Zero-allocation helper for untracked reads inside reactive scopes.
    /// </summary>
    public static T RunUntracked<T>(Func<T> func)
    {
        ArgumentNullException.ThrowIfNull(func);
        var previous = ActiveTracker;
        ActiveTracker = null;
        try
        {
            return func();
        }
        finally
        {
            ActiveTracker = previous;
        }
    }

    internal void RegisterNotifiedComputed(IReactiveNotifiedResettable computed)
    {
        _notifiedComputeds.Add(computed);
    }

    private void ResetNotifiedComputeds()
    {
        for (var i = 0; i < _notifiedComputeds.Count; i++)
        {
            _notifiedComputeds[i].ResetSubscribersNotified();
        }
        _notifiedComputeds.Clear();
    }

    /// <summary>Number of live (undisposed) <see cref="ReactiveEffect"/> instances attached to this scheduler.</summary>
    public int ActiveEffectsCount => Volatile.Read(ref _activeEffectsCount);

    /// <summary>Returns true while executing inside one or more nested <see cref="Batch(Action)"/> scopes.</summary>
    public bool IsBatching => _batchDepth > 0;

    /// <summary>Returns true while <see cref="FlushFrame"/> is actively draining frame actions and dirty observers.</summary>
    public bool IsFlushing { get; private set; }

    /// <summary>
    /// Maximum number of re-entrant flush waves permitted within a single <see cref="FlushFrame"/> call
    /// before throwing <see cref="InvalidOperationException"/> to break infinite effect self-dirtying loops.
    /// </summary>
    public int MaxFlushIterations { get; set
        {
            VerifyAccess(nameof(MaxFlushIterations));
            ArgumentOutOfRangeException.ThrowIfLessThan(value, 1);
            field = value;
        } } = DefaultMaxFlushIterations;

    /// <summary>Returns true if the current managed thread owns this scheduler.</summary>
    public bool CheckAccess() => Environment.CurrentManagedThreadId == OwnerThreadId;

    /// <summary>Throws <see cref="InvalidOperationException"/> if called from any thread other than <see cref="OwnerThreadId"/>.</summary>
    public void VerifyAccess()
    {
        if (!CheckAccess())
        {
            ThrowWrongThread(nameof(VerifyAccess));
        }
    }

    /// <summary>
    /// Binds <see cref="Current"/> on the owner thread to this scheduler instance until the returned scope is disposed.
    /// Use this around component construction and mounting so generated <see cref="ReactiveEffect"/> and parameterless
    /// <see cref="Signal{T}"/> instances attach to the owning app or window scheduler.
    /// </summary>
    public ReactiveSchedulerScope EnterScope()
    {
        VerifyAccess(nameof(EnterScope));
        return new ReactiveSchedulerScope(this);
    }

    /// <summary>
    /// Groups multiple signal mutations into an atomic batch. Nested batches are supported; dirty observers
    /// are coalesced and only committed once the outermost batch completes, preventing intermediate flushes.
    /// </summary>
    public void Batch(Action action)
    {
        ArgumentNullException.ThrowIfNull(action);
        VerifyAccess(nameof(Batch));

        _batchDepth++;
        var faulted = false;
        try
        {
            action();
        }
        catch
        {
            faulted = true;
            throw;
        }
        finally
        {
            ExitBatch(faulted);
        }
    }

    /// <summary>
    /// Groups multiple signal mutations into an atomic batch and returns the result of <paramref name="action"/>.
    /// </summary>
    public T Batch<T>(Func<T> action)
    {
        ArgumentNullException.ThrowIfNull(action);
        VerifyAccess(nameof(Batch));

        _batchDepth++;
        var faulted = false;
        try
        {
            return action();
        }
        catch
        {
            faulted = true;
            throw;
        }
        finally
        {
            ExitBatch(faulted);
        }
    }

    /// <summary>Enqueues an observer to recompute on the next frame flush (or defers until the active batch exits).</summary>
    public void EnqueueObserver(IReactiveObserver observer)
    {
        ArgumentNullException.ThrowIfNull(observer);
        VerifyAccess(nameof(EnqueueObserver));

        if (_batchDepth > 0)
        {
            if (_batchedSet.Add(observer))
            {
                _batchedQueue.Add(observer);
            }
            return;
        }

        EnqueueDirtyObserver(observer);
    }

    /// <summary>Thread-safe marshalling of external callbacks (Rx/R3/async I/O) onto the owner thread's UI frame tick.</summary>
    public void PostToFrame(Action action)
    {
        ArgumentNullException.ThrowIfNull(action);
        lock (_actionLock)
        {
            _uiFrameActions.Enqueue(action);
        }
        FrameWorkEnqueued?.Invoke();
    }

    /// <summary>
    /// Schedules <paramref name="action"/> to execute once at the end of the active <see cref="FlushFrame"/> pass
    /// after all dirty reactive effects have recomputed, or executes it immediately when not currently flushing.
    /// Duplicate registrations of the same delegate instance within a flush pass are coalesced in O(1).
    /// </summary>
    public void ScheduleAfterFlush(Action action)
    {
        ArgumentNullException.ThrowIfNull(action);
        VerifyAccess(nameof(ScheduleAfterFlush));
        if (!IsFlushing)
        {
            action();
            return;
        }

        if (_afterFlushSet.Add(action))
        {
            _afterFlushQueue.Add(action);
        }
    }

    /// <summary>Drains queued frame actions and flushes all dirty signals/effects once per frame on the owner thread.</summary>
    public int FlushFrame()
    {
        VerifyAccess(nameof(FlushFrame));

        if (_batchDepth > 0)
        {
            _flushRequestedDuringBatch = true;
            return 0;
        }

        if (IsFlushing)
        {
            return 0;
        }

        IsFlushing = true;
        var prevAmbient = SwapAmbientCurrent(this);
        var processed = 0;
        try
        {
            // Snapshot the pending count so continuous background producers cannot starve a frame indefinitely,
            // while leaving remaining actions intact in the queue if an action throws.
            int actionCount;
            lock (_actionLock)
            {
                actionCount = _uiFrameActions.Count;
            }

            for (var i = 0; i < actionCount; i++)
            {
                Action action;
                lock (_actionLock)
                {
                    if (_uiFrameActions.Count == 0) break;
                    action = _uiFrameActions.Dequeue();
                }
                action();
                processed++;
            }

            // Drain in waves so any number of distinct effects can run in a single pass,
            // while cascading re-dirtying loops (effect -> signal -> effect) trip the iteration cap.
            var pass = 0;
            while (_dirtyQueue.Count > 0)
            {
                if (++pass > MaxFlushIterations)
                {
                    _dirtyQueue.Clear();
                    _scheduled.Clear();
                    ResetNotifiedComputeds();
                    ThrowFlushIterationLimitExceeded(MaxFlushIterations);
                }

                var waveCount = _dirtyQueue.Count;
                for (var i = 0; i < waveCount; i++)
                {
                    var observer = _dirtyQueue.Dequeue();
                    _scheduled.Remove(observer);
                    if (observer is ReactiveEffect effect)
                    {
                        if (effect.FlushRecompute())
                        {
                            processed++;
                        }
                    }
                    else
                    {
                        observer.Recompute();
                        processed++;
                    }
                }
            }

            while (_afterFlushQueue.Count > 0)
            {
                var afterCount = _afterFlushQueue.Count;
                for (var i = 0; i < afterCount; i++)
                {
                    var postAction = _afterFlushQueue[i];
                    _afterFlushSet.Remove(postAction);
                    postAction();
                }
                _afterFlushQueue.RemoveRange(0, afterCount);
            }
        }
        finally
        {
            _afterFlushQueue.Clear();
            _afterFlushSet.Clear();
            _notifiedComputeds.Clear();
            RestoreAmbientCurrent(prevAmbient);
            IsFlushing = false;
        }

        return processed;
    }

    internal static ReactiveScheduler? SwapAmbientCurrent(ReactiveScheduler next)
    {
        var previous = t_current;
        t_current = next;
        return previous;
    }

    internal static void RestoreAmbientCurrent(ReactiveScheduler? previous) => t_current = previous;

    internal void BumpGlobalVersion() => GlobalVersion++;

    internal void IncrementActiveEffects()
        => Volatile.Write(ref _activeEffectsCount, _activeEffectsCount + 1);

    internal void DecrementActiveEffects()
        => Volatile.Write(ref _activeEffectsCount, Math.Max(0, _activeEffectsCount - 1));

    internal void VerifyAccess(string operation)
    {
        if (!CheckAccess())
        {
            ThrowWrongThread(operation);
        }
    }

    internal void VerifyTrackerScheduler()
    {
        var tracker = ActiveTracker;
        if (tracker is not null && !ReferenceEquals(tracker.Scheduler, this))
        {
            ThrowCrossSchedulerRead();
        }
    }

    internal void TrackRead(IReactiveSource source, long seenVersion)
    {
        var tracker = ActiveTracker;
        if (tracker is null) return;
        if (!ReferenceEquals(tracker.Scheduler, this))
        {
            ThrowCrossSchedulerRead();
        }
        tracker.RecordDependency(source, seenVersion);
    }

    private void EnqueueDirtyObserver(IReactiveObserver observer)
    {
        Volatile.Write(ref _totalNotifications, _totalNotifications + 1);
        if (_scheduled.Add(observer))
        {
            _dirtyQueue.Enqueue(observer);
        }
    }

    private void ExitBatch(bool faulted)
    {
        _batchDepth--;
        if (_batchDepth > 0) return;

        for (var i = 0; i < _batchedQueue.Count; i++)
        {
            EnqueueDirtyObserver(_batchedQueue[i]);
        }
        _batchedQueue.Clear();
        _batchedSet.Clear();

        var shouldFlush = _flushRequestedDuringBatch && !faulted && !IsFlushing;
        _flushRequestedDuringBatch = false;
        if (shouldFlush)
        {
            FlushFrame();
        }
    }

    [DoesNotReturn]
    [MethodImpl(MethodImplOptions.NoInlining)]
    private void ThrowWrongThread(string operation)
        => throw new InvalidOperationException(
            $"Cross-thread reactive access denied during '{operation}'. " +
            $"This ReactiveScheduler belongs to managed thread {OwnerThreadId}, " +
            $"but was accessed from thread {Environment.CurrentManagedThreadId}. " +
            "Marshal updates from background threads using ReactiveScheduler.PostToFrame().");

    [DoesNotReturn]
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void ThrowCrossSchedulerRead()
        => throw new InvalidOperationException(
            "Cannot track reactive dependency across different ReactiveScheduler instances. " +
            "Create dependent signals, computeds, and effects on the same ReactiveScheduler (or via EnterScope()), " +
            "or use Peek() for an explicit untracked read.");

    [DoesNotReturn]
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void ThrowFlushIterationLimitExceeded(int limit)
        => throw new InvalidOperationException(
            $"Reactive flush exceeded the maximum re-entrancy iteration limit ({limit}) within a single FlushFrame. " +
            "An effect is repeatedly writing to its own reactive dependencies without converging.");
}

/// <summary>Read-only view of a reactive signal value.</summary>
public interface IReadOnlySignal<out T>
{
    T Value { get; }
}

/// <summary>
/// Zero-reflection fine-grained reactive signal (SolidJS / Preact Signals model).
/// </summary>
public sealed class Signal<T>(T initialValue, ReactiveScheduler? scheduler = null) : IReadOnlySignal<T>, IReactiveSource
{
    private readonly SubscriberList _subscribers = new();
    private T _value = initialValue;

    /// <summary>The scheduler that owns this signal.</summary>
    public ReactiveScheduler Scheduler { get; } = scheduler ?? ReactiveScheduler.Current;

    /// <summary>Monotonically increasing version bumped whenever the signal's value changes.</summary>
    public long Version { get; private set; }

    public T Value
    {
        get
        {
            Scheduler.TrackRead(this, Version);
            return _value;
        }
        set
        {
            Scheduler.VerifyAccess("Signal.Value");
            if (EqualityComparer<T>.Default.Equals(_value, value)) return;
            _value = value;
            Version++;
            Scheduler.BumpGlobalVersion();
            _subscribers.NotifyDirty();
        }
    }

    /// <summary>Reads the current value without registering a dependency.</summary>
    public T Peek() => _value;

    /// <summary>Number of observers currently depending on this signal (diagnostics / leak tracking).</summary>
    public int SubscriberCount => _subscribers.Count;

    long IReactiveSource.Version => Version;

    bool IReactiveSource.TryRefreshForChangeCheck(long seenVersion) => Version != seenVersion;

    void IReactiveSource.AddSubscriber(IReactiveObserver observer) => _subscribers.Add(observer);

    void IReactiveSource.RemoveSubscriber(IReactiveObserver observer) => _subscribers.Remove(observer);
}

internal enum ComputedState : byte
{
    Uninitialized = 0,
    Dirty = 1,
    Check = 2,
    Clean = 3
}

/// <summary>
/// Lazily evaluated push-pull derived signal with version-validated caching and cycle detection.
/// Recomputes only when read after an upstream version changes; when unobserved (zero subscribers),
/// it goes dormant and releases all upstream subscriptions while validating its cache via versions.
/// </summary>
public sealed class Computed<T> : IReadOnlySignal<T>, IReactiveCheckObserver, IReactiveSource, IDependencyCollector, IReactiveNotifiedResettable, IDisposable
{
    private readonly Func<T> _compute;
    private readonly SubscriberList _subscribers = new();
    private readonly DependencySet _dependencies = new();
    private T _cached = default!;
    private ComputedState _state = ComputedState.Uninitialized;
    private long _lastCheckedGlobalVersion = -1;
    private long _faultedGlobalVersion = -1;
    private bool _hasValue;
    private bool _faulted;
    private bool _isEvaluating;
    private bool _subscribersNotified;
    private bool _disposed;

    public Computed(Func<T> compute, ReactiveScheduler? scheduler = null)
    {
        ArgumentNullException.ThrowIfNull(compute);
        _compute = compute;
        Scheduler = scheduler ?? ReactiveScheduler.Current;
    }

    /// <summary>The scheduler that owns this computed signal.</summary>
    public ReactiveScheduler Scheduler { get; }

    /// <summary>Monotonically increasing version bumped only when the computed output actually changes.</summary>
    public long Version { get; private set; }

    private bool IsActive => _subscribers.Count > 0;

    public T Value
    {
        get
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            Scheduler.VerifyTrackerScheduler();
            if (_isEvaluating)
            {
                ThrowCircularDependency();
            }

            var wasTopLevel = Scheduler.EvaluationDepth == 0;
            try
            {
                EnsureUpToDate();
            }
            catch (Exception ex)
            {
                if (!ReferenceEquals(ex, Scheduler.ActiveCycleException))
                {
                    Scheduler.TrackRead(this, DependencyEntry.InvalidVersion);
                }
                throw;
            }
            finally
            {
                if (wasTopLevel)
                {
                    Scheduler.ActiveCycleException = null;
                }
            }

            Scheduler.TrackRead(this, Version);
            return _cached;
        }
    }

    /// <summary>Reads the current computed value (recomputing if stale) without registering a dependency.</summary>
    public T Peek()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_isEvaluating)
        {
            ThrowCircularDependency();
        }
        var wasTopLevel = Scheduler.EvaluationDepth == 0;
        try
        {
            EnsureUpToDate();
        }
        finally
        {
            if (wasTopLevel)
            {
                Scheduler.ActiveCycleException = null;
            }
        }
        return _cached;
    }

    /// <summary>Number of observers currently depending on this computed value.</summary>
    public int SubscriberCount => _subscribers.Count;

    /// <summary>Number of sources read during the last evaluation.</summary>
    public int DependencyCount => _dependencies.Count;

    public void MarkDirty()
    {
        if (_disposed) return;
        Scheduler.VerifyAccess("Computed.MarkDirty");
        _state = ComputedState.Dirty;
        if (!_subscribersNotified)
        {
            _subscribersNotified = true;
            Scheduler.RegisterNotifiedComputed(this);
            _subscribers.NotifyMaybeDirty();
        }
    }

    void IReactiveCheckObserver.MarkCheck()
    {
        if (_disposed) return;
        if (_state == ComputedState.Clean)
        {
            _state = ComputedState.Check;
        }
        if (!_subscribersNotified)
        {
            _subscribersNotified = true;
            Scheduler.RegisterNotifiedComputed(this);
            _subscribers.NotifyMaybeDirty();
        }
    }

    void IReactiveNotifiedResettable.ResetSubscribersNotified()
    {
        _subscribersNotified = false;
    }

    public void Recompute()
    {
        if (_disposed) return;
        if (_isEvaluating)
        {
            ThrowCircularDependency();
        }
        Scheduler.VerifyAccess("Computed.Recompute");
        var wasTopLevel = Scheduler.EvaluationDepth == 0;
        _isEvaluating = true;
        Scheduler.EvaluationDepth++;
        try
        {
            RecomputeCore();
        }
        finally
        {
            _isEvaluating = false;
            Scheduler.EvaluationDepth--;
            if (wasTopLevel)
            {
                Scheduler.ActiveCycleException = null;
            }
        }
    }

    private void EnsureUpToDate()
    {
        if (_disposed) return;
        if (_isEvaluating)
        {
            ThrowCircularDependency();
        }

        // Fast path 1: actively subscribed and Clean -> guaranteed up to date without walking dependencies.
        if (_state == ComputedState.Clean && IsActive)
        {
            return;
        }

        // Fast path 2: dormant and Clean, and no signal on this scheduler changed since our last check.
        if (_state == ComputedState.Clean && _lastCheckedGlobalVersion == Scheduler.GlobalVersion)
        {
            return;
        }

        Scheduler.VerifyAccess("Computed.Recompute");
        _isEvaluating = true;
        Scheduler.EvaluationDepth++;
        try
        {
            // Reset notification gate before validating upstream so recovery mutations can re-notify
            // downstream observers even if a dependency check throws (e.g. a dynamic cycle).
            _subscribersNotified = false;
            var needsRecompute = _state is ComputedState.Uninitialized or ComputedState.Dirty
                || _dependencies.HaveAnyChanged();

            if (!needsRecompute)
            {
                _state = ComputedState.Clean;
                _lastCheckedGlobalVersion = Scheduler.GlobalVersion;
                return;
            }

            RecomputeCore();
        }
        finally
        {
            _isEvaluating = false;
            Scheduler.EvaluationDepth--;
        }
    }

    private void RecomputeCore()
    {
        _subscribersNotified = false;
        var previous = ReactiveScheduler.ActiveTracker;
        ReactiveScheduler.ActiveTracker = this;
        _dependencies.Begin();
        try
        {
            var next = _compute();
            if (!_hasValue || _faulted || !EqualityComparer<T>.Default.Equals(_cached, next))
            {
                _cached = next;
                _hasValue = true;
                _faulted = false;
                Version++;
            }
            _state = ComputedState.Clean;
            _faultedGlobalVersion = -1;
            _lastCheckedGlobalVersion = Scheduler.GlobalVersion;
        }
        catch
        {
            _faulted = true;
            _faultedGlobalVersion = Scheduler.GlobalVersion;
            _state = ComputedState.Dirty;
            throw;
        }
        finally
        {
            ReactiveScheduler.ActiveTracker = previous;
            if (_disposed)
            {
                _dependencies.Clear(this, subscribed: IsActive);
            }
            else
            {
                _dependencies.End(this, subscribeToSources: IsActive, out _);
            }
        }
    }

    private void Activate()
    {
        _dependencies.SubscribeAll(this);
        if (_state == ComputedState.Clean && _lastCheckedGlobalVersion != Scheduler.GlobalVersion)
        {
            // A signal on this scheduler changed while we were dormant after our last read;
            // mark Check so the next pull verifies dependency versions.
            _state = ComputedState.Check;
        }
    }

    private void Deactivate()
    {
        if (_state == ComputedState.Clean)
        {
            // While active and clean, every upstream mutation would have pushed to us,
            // so the cache is valid as of the current global version.
            _lastCheckedGlobalVersion = Scheduler.GlobalVersion;
        }
        _subscribersNotified = false;
        _dependencies.UnsubscribeAll(this);
    }

    [DoesNotReturn]
    [MethodImpl(MethodImplOptions.NoInlining)]
    private void ThrowCircularDependency()
    {
        var ex = new InvalidOperationException(
            "Circular dependency detected while evaluating Computed<T>. " +
            "A computed signal cannot directly or indirectly read its own value.");
        Scheduler.ActiveCycleException = ex;
        throw ex;
    }

    ReactiveScheduler IDependencyCollector.Scheduler => Scheduler;

    void IDependencyCollector.RecordDependency(IReactiveSource source, long seenVersion)
        => _dependencies.Record(source, seenVersion);

    long IReactiveSource.Version => Version;

    bool IReactiveSource.TryRefreshForChangeCheck(long seenVersion)
    {
        if (_disposed) return true;
        var wasTopLevel = Scheduler.EvaluationDepth == 0;
        try
        {
            EnsureUpToDate();
        }
        catch (Exception ex) when (!ReferenceEquals(ex, Scheduler.ActiveCycleException))
        {
            // Defer non-cycle exceptions to the observer's own Value read so user try/catch blocks
            // handle them and unused conditional branches never surface stale exceptions.
            return true;
        }
        finally
        {
            if (wasTopLevel)
            {
                Scheduler.ActiveCycleException = null;
            }
        }
        return Version != seenVersion;
    }

    void IReactiveSource.AddSubscriber(IReactiveObserver observer)
    {
        if (_disposed) return;
        var wasDormant = _subscribers.Count == 0;
        _subscribers.Add(observer);
        if (wasDormant)
        {
            Activate();
        }
        if (_state != ComputedState.Clean && _faultedGlobalVersion != Scheduler.GlobalVersion)
        {
            if (!_subscribersNotified)
            {
                _subscribersNotified = true;
                Scheduler.RegisterNotifiedComputed(this);
            }
            if (observer is IReactiveCheckObserver checkObserver)
            {
                checkObserver.MarkCheck();
            }
            else
            {
                observer.MarkDirty();
            }
        }
    }

    void IReactiveSource.RemoveSubscriber(IReactiveObserver observer)
    {
        if (_disposed) return;
        var wasActive = _subscribers.Count > 0;
        _subscribers.Remove(observer);
        if (wasActive && _subscribers.Count == 0)
        {
            Deactivate();
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        Scheduler.VerifyAccess("Computed.Dispose");
        var wasActive = IsActive;
        _disposed = true;
        _dependencies.Clear(this, subscribed: wasActive);
        _subscribers.Clear();
    }
}

/// <summary>
/// Fine-grained reactive side effect bound to a single DOM/Node slot.
/// Runs immediately (by default) and again on the next frame flush after any dependency changes.
/// </summary>
public sealed class ReactiveEffect : IReactiveObserver, IDependencyCollector, IDisposable
{
    private readonly Action _effect;
    private readonly DependencySet _dependencies = new();
    private bool _hasRun;
    private bool _isRecomputing;
    private bool _disposed;

    public ReactiveEffect(Action effect, ReactiveScheduler? scheduler = null, bool runImmediately = true)
    {
        ArgumentNullException.ThrowIfNull(effect);
        _effect = effect;
        Scheduler = scheduler ?? ReactiveScheduler.Current;
        Scheduler.VerifyAccess(nameof(ReactiveEffect));
        Scheduler.IncrementActiveEffects();
        if (runImmediately)
        {
            try
            {
                RecomputeCore();
            }
            catch
            {
                Dispose();
                throw;
            }
        }
    }

    /// <summary>The scheduler that owns this effect.</summary>
    public ReactiveScheduler Scheduler { get; }

    /// <summary>Number of sources read during the last run.</summary>
    public int DependencyCount => _dependencies.Count;

    public void MarkDirty()
    {
        if (!_disposed)
        {
            Scheduler.EnqueueObserver(this);
        }
    }

    public void Recompute()
    {
        if (_disposed) return;
        Scheduler.VerifyAccess("ReactiveEffect.Recompute");
        RecomputeCore();
    }

    internal bool FlushRecompute()
    {
        if (_disposed) return false;
        Scheduler.VerifyAccess("ReactiveEffect.Recompute");
        if (_hasRun && !_dependencies.HaveAnyChanged())
        {
            return false;
        }
        RecomputeCore();
        return true;
    }

    private void RecomputeCore()
    {
        if (_isRecomputing)
        {
            return;
        }

        _isRecomputing = true;
        var previous = ReactiveScheduler.ActiveTracker;
        ReactiveScheduler.ActiveTracker = this;
        _dependencies.Begin();
        try
        {
            _hasRun = true;
            _effect();
        }
        finally
        {
            ReactiveScheduler.ActiveTracker = previous;
            _isRecomputing = false;
            // The effect may dispose itself while running; never re-subscribe in that case.
            if (_disposed)
            {
                _dependencies.Clear(this, subscribed: true);
            }
            else
            {
                _dependencies.End(this, subscribeToSources: true, out var newlyAddedChanged);
                if (newlyAddedChanged)
                {
                    MarkDirty();
                }
            }
        }
    }

    ReactiveScheduler IDependencyCollector.Scheduler => Scheduler;

    void IDependencyCollector.RecordDependency(IReactiveSource source, long seenVersion)
        => _dependencies.Record(source, seenVersion);

    public void Dispose()
    {
        if (_disposed) return;
        Scheduler.VerifyAccess("ReactiveEffect.Dispose");
        _disposed = true;
        _dependencies.Clear(this, subscribed: true);
        Scheduler.DecrementActiveEffects();
    }
}
