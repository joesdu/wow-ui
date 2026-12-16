using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;

namespace WowUI.Reactive;

/// <summary>An observer node that participates in reactive dirty propagation and recomputation.</summary>
public interface IReactiveObserver
{
    void MarkDirty();
    void Recompute();
}

/// <summary>A node that can be read inside a tracking scope and notifies its subscribers when it changes.</summary>
internal interface IReactiveSource
{
    void AddSubscriber(IReactiveObserver observer);
    void RemoveSubscriber(IReactiveObserver observer);
}

/// <summary>Receives every source read while it is the active tracker on the current thread.</summary>
internal interface IDependencyCollector
{
    ReactiveScheduler Scheduler { get; }
    void RecordDependency(IReactiveSource source);
}

/// <summary>
/// Observer-side half of the bidirectional dependency graph.
/// Each run records the sources it reads; <see cref="End"/> diffs that set against the previous run so
/// dropped sources are unsubscribed, new sources are subscribed and unchanged links are left untouched.
/// </summary>
internal sealed class DependencySet
{
    private List<IReactiveSource> _current = new(4);
    private List<IReactiveSource> _next = new(4);
    private bool _tracking;

    public int Count => _current.Count;

    public void Begin()
    {
        _next.Clear();
        _tracking = true;
    }

    public void Record(IReactiveSource source)
    {
        if (!_tracking || Contains(_next, source)) return;
        _next.Add(source);
    }

    public void End(IReactiveObserver owner)
    {
        _tracking = false;

        for (var i = 0; i < _current.Count; i++)
        {
            var source = _current[i];
            if (!Contains(_next, source)) source.RemoveSubscriber(owner);
        }

        for (var i = 0; i < _next.Count; i++)
        {
            var source = _next[i];
            if (!Contains(_current, source)) source.AddSubscriber(owner);
        }

        (_current, _next) = (_next, _current);
        _next.Clear();
    }

    public void Clear(IReactiveObserver owner)
    {
        _tracking = false;
        for (var i = 0; i < _current.Count; i++)
        {
            _current[i].RemoveSubscriber(owner);
        }
        _current.Clear();
        _next.Clear();
    }

    // Dependency sets are typically a handful of entries, where a linear scan beats hashing.
    private static bool Contains(List<IReactiveSource> list, IReactiveSource source)
    {
        for (var i = 0; i < list.Count; i++)
        {
            if (ReferenceEquals(list[i], source)) return true;
        }
        return false;
    }
}

/// <summary>Source-side half of the dependency graph: the observers currently subscribed to a node.</summary>
internal sealed class SubscriberList
{
    private readonly List<IReactiveObserver> _observers = new(2);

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
    [ThreadStatic]
    private static ReactiveScheduler? t_current;

    [ThreadStatic]
    private static IDependencyCollector? t_activeTracker;

    /// <summary>
    /// Gets the ambient scheduler for the current thread. Lazily creates a thread-owned default
    /// scheduler if none is currently scoped via <see cref="EnterScope"/>.
    /// </summary>
    public static ReactiveScheduler Current => t_current ??= new ReactiveScheduler();

    internal static IDependencyCollector? ActiveTracker
    {
        get => t_activeTracker;
        set => t_activeTracker = value;
    }

    private readonly int _ownerThreadId = Environment.CurrentManagedThreadId;
    private readonly Queue<IReactiveObserver> _dirtyQueue = new();
    private readonly HashSet<IReactiveObserver> _scheduled = new();
    private readonly List<IReactiveObserver> _batchedQueue = new();
    private readonly HashSet<IReactiveObserver> _batchedSet = new();
    private readonly Queue<Action> _uiFrameActions = new();
    private readonly Lock _actionLock = new();

    private int _batchDepth;
    private bool _flushRequestedDuringBatch;
    private bool _isFlushing;
    private long _totalNotifications;
    private int _activeEffectsCount;

    /// <summary>Managed thread ID that owns this scheduler and may mutate its reactive graph directly.</summary>
    public int OwnerThreadId => _ownerThreadId;

    /// <summary>Total observer notifications enqueued on this scheduler.</summary>
    public long TotalNotifications => Volatile.Read(ref _totalNotifications);

    /// <summary>Number of live (undisposed) <see cref="ReactiveEffect"/> instances attached to this scheduler.</summary>
    public int ActiveEffectsCount => Volatile.Read(ref _activeEffectsCount);

    /// <summary>Returns true while executing inside one or more nested <see cref="Batch(Action)"/> scopes.</summary>
    public bool IsBatching => _batchDepth > 0;

    /// <summary>Returns true if the current managed thread owns this scheduler.</summary>
    public bool CheckAccess() => Environment.CurrentManagedThreadId == _ownerThreadId;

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

        if (_isFlushing)
        {
            return 0;
        }

        _isFlushing = true;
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

            while (_dirtyQueue.Count > 0)
            {
                var observer = _dirtyQueue.Dequeue();
                _scheduled.Remove(observer);
                observer.Recompute();
                processed++;
            }
        }
        finally
        {
            _isFlushing = false;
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
        var tracker = t_activeTracker;
        if (tracker is not null && !ReferenceEquals(tracker.Scheduler, this))
        {
            ThrowCrossSchedulerRead();
        }
    }

    internal void TrackRead(IReactiveSource source)
    {
        var tracker = t_activeTracker;
        if (tracker is null) return;
        if (!ReferenceEquals(tracker.Scheduler, this))
        {
            ThrowCrossSchedulerRead();
        }
        tracker.RecordDependency(source);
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

        var shouldFlush = _flushRequestedDuringBatch && !faulted && !_isFlushing;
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
            $"This ReactiveScheduler belongs to managed thread {_ownerThreadId}, " +
            $"but was accessed from thread {Environment.CurrentManagedThreadId}. " +
            "Marshal updates from background threads using ReactiveScheduler.PostToFrame().");

    [DoesNotReturn]
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void ThrowCrossSchedulerRead()
        => throw new InvalidOperationException(
            "Cannot track reactive dependency across different ReactiveScheduler instances. " +
            "Create dependent signals, computeds, and effects on the same ReactiveScheduler (or via EnterScope()), " +
            "or use Peek() for an explicit untracked read.");
}

/// <summary>Read-only view of a reactive signal value.</summary>
public interface IReadOnlySignal<out T>
{
    T Value { get; }
}

/// <summary>
/// Zero-reflection fine-grained reactive signal (SolidJS / Preact Signals model).
/// </summary>
public sealed class Signal<T> : IReadOnlySignal<T>, IReactiveSource
{
    private readonly SubscriberList _subscribers = new();
    private readonly ReactiveScheduler _scheduler;
    private T _value;

    public Signal(T initialValue, ReactiveScheduler? scheduler = null)
    {
        _value = initialValue;
        _scheduler = scheduler ?? ReactiveScheduler.Current;
    }

    /// <summary>The scheduler that owns this signal.</summary>
    public ReactiveScheduler Scheduler => _scheduler;

    public T Value
    {
        get
        {
            _scheduler.TrackRead(this);
            return _value;
        }
        set
        {
            _scheduler.VerifyAccess("Signal.Value");
            if (EqualityComparer<T>.Default.Equals(_value, value)) return;
            _value = value;
            _subscribers.NotifyDirty();
        }
    }

    /// <summary>Reads the current value without registering a dependency.</summary>
    public T Peek() => _value;

    /// <summary>Number of observers currently depending on this signal (diagnostics / leak tracking).</summary>
    public int SubscriberCount => _subscribers.Count;

    void IReactiveSource.AddSubscriber(IReactiveObserver observer) => _subscribers.Add(observer);

    void IReactiveSource.RemoveSubscriber(IReactiveObserver observer) => _subscribers.Remove(observer);
}

/// <summary>
/// Lazily evaluated derived signal. Recomputes only when read after an upstream change, so diamond
/// dependencies are evaluated once per change and observers never see a mix of old and new inputs.
/// </summary>
/// <remarks>
/// A computed keeps its upstream subscriptions until it is disposed, even when it has no subscribers.
/// Owners (components) must dispose it; unobserved computeds releasing upstream links is planned for M1-03.
/// </remarks>
public sealed class Computed<T> : IReadOnlySignal<T>, IReactiveObserver, IReactiveSource, IDependencyCollector, IDisposable
{
    private readonly Func<T> _compute;
    private readonly ReactiveScheduler _scheduler;
    private readonly SubscriberList _subscribers = new();
    private readonly DependencySet _dependencies = new();
    private T _cached = default!;
    private bool _dirty = true;
    private bool _disposed;

    public Computed(Func<T> compute, ReactiveScheduler? scheduler = null)
    {
        ArgumentNullException.ThrowIfNull(compute);
        _compute = compute;
        _scheduler = scheduler ?? ReactiveScheduler.Current;
    }

    /// <summary>The scheduler that owns this computed signal.</summary>
    public ReactiveScheduler Scheduler => _scheduler;

    public T Value
    {
        get
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            _scheduler.VerifyTrackerScheduler();
            if (_dirty)
            {
                Recompute();
            }
            _scheduler.TrackRead(this);
            return _cached;
        }
    }

    /// <summary>Reads the current computed value (recomputing if dirty) without registering a dependency.</summary>
    public T Peek()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_dirty)
        {
            Recompute();
        }
        return _cached;
    }

    /// <summary>Number of observers currently depending on this computed value.</summary>
    public int SubscriberCount => _subscribers.Count;

    /// <summary>Number of sources read during the last evaluation.</summary>
    public int DependencyCount => _dependencies.Count;

    public void MarkDirty()
    {
        if (_dirty || _disposed) return;
        _scheduler.VerifyAccess("Computed.MarkDirty");
        _dirty = true;
        _subscribers.NotifyDirty();
    }

    public void Recompute()
    {
        if (_disposed) return;
        _scheduler.VerifyAccess("Computed.Recompute");
        var previous = ReactiveScheduler.ActiveTracker;
        ReactiveScheduler.ActiveTracker = this;
        _dependencies.Begin();
        try
        {
            _cached = _compute();
            _dirty = false;
        }
        finally
        {
            ReactiveScheduler.ActiveTracker = previous;
            _dependencies.End(this);
        }
    }

    ReactiveScheduler IDependencyCollector.Scheduler => _scheduler;

    void IDependencyCollector.RecordDependency(IReactiveSource source) => _dependencies.Record(source);

    void IReactiveSource.AddSubscriber(IReactiveObserver observer) => _subscribers.Add(observer);

    void IReactiveSource.RemoveSubscriber(IReactiveObserver observer) => _subscribers.Remove(observer);

    public void Dispose()
    {
        if (_disposed) return;
        _scheduler.VerifyAccess("Computed.Dispose");
        _disposed = true;
        _dependencies.Clear(this);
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
    private readonly ReactiveScheduler _scheduler;
    private readonly DependencySet _dependencies = new();
    private bool _disposed;

    public ReactiveEffect(Action effect, ReactiveScheduler? scheduler = null, bool runImmediately = true)
    {
        ArgumentNullException.ThrowIfNull(effect);
        _effect = effect;
        _scheduler = scheduler ?? ReactiveScheduler.Current;
        _scheduler.VerifyAccess(nameof(ReactiveEffect));
        _scheduler.IncrementActiveEffects();
        if (runImmediately)
        {
            try
            {
                Recompute();
            }
            catch
            {
                Dispose();
                throw;
            }
        }
    }

    /// <summary>The scheduler that owns this effect.</summary>
    public ReactiveScheduler Scheduler => _scheduler;

    /// <summary>Number of sources read during the last run.</summary>
    public int DependencyCount => _dependencies.Count;

    public void MarkDirty()
    {
        if (!_disposed)
        {
            _scheduler.EnqueueObserver(this);
        }
    }

    public void Recompute()
    {
        if (_disposed) return;
        _scheduler.VerifyAccess("ReactiveEffect.Recompute");
        var previous = ReactiveScheduler.ActiveTracker;
        ReactiveScheduler.ActiveTracker = this;
        _dependencies.Begin();
        try
        {
            _effect();
        }
        finally
        {
            ReactiveScheduler.ActiveTracker = previous;
            // The effect may dispose itself while running; never re-subscribe in that case.
            if (_disposed)
            {
                _dependencies.Clear(this);
            }
            else
            {
                _dependencies.End(this);
            }
        }
    }

    ReactiveScheduler IDependencyCollector.Scheduler => _scheduler;

    void IDependencyCollector.RecordDependency(IReactiveSource source) => _dependencies.Record(source);

    public void Dispose()
    {
        if (_disposed) return;
        _scheduler.VerifyAccess("ReactiveEffect.Dispose");
        _disposed = true;
        _dependencies.Clear(this);
        _scheduler.DecrementActiveEffects();
    }
}
