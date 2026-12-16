namespace WowUI.Reactive;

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

/// <summary>Receives every source read while it is the scheduler's active tracker.</summary>
internal interface IDependencyCollector
{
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
/// Frame-batched glitch-free reactive scheduler shared by Signals, MVVM, R3, and Rx.NET.
/// Designed to run cleanly on both dual-threaded native targets and single-threaded WebAssembly.
/// </summary>
public sealed class ReactiveScheduler
{
    public static ReactiveScheduler Current { get; } = new();

    private readonly Queue<IReactiveObserver> _dirtyQueue = new();
    private readonly HashSet<IReactiveObserver> _scheduled = new();
    private readonly Queue<Action> _uiFrameActions = new();
    private readonly Lock _actionLock = new();

    internal IDependencyCollector? ActiveTracker { get; set; }
    public long TotalNotifications { get; private set; }
    public int ActiveEffectsCount { get; internal set; }

    public void EnqueueObserver(IReactiveObserver observer)
    {
        TotalNotifications++;
        if (_scheduled.Add(observer))
        {
            _dirtyQueue.Enqueue(observer);
        }
    }

    /// <summary>Thread-safe marshalling of external callbacks (Rx/R3/async I/O) onto the UI frame tick.</summary>
    public void PostToFrame(Action action)
    {
        lock (_actionLock)
        {
            _uiFrameActions.Enqueue(action);
        }
    }

    /// <summary>Drains queued frame actions and flushes all dirty signals/effects once per frame.</summary>
    public int FlushFrame()
    {
        var processed = 0;

        while (true)
        {
            Action? action;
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

        return processed;
    }
}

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

    public T Value
    {
        get
        {
            _scheduler.ActiveTracker?.RecordDependency(this);
            return _value;
        }
        set
        {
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
        _compute = compute;
        _scheduler = scheduler ?? ReactiveScheduler.Current;
    }

    public T Value
    {
        get
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (_dirty)
            {
                Recompute();
            }
            _scheduler.ActiveTracker?.RecordDependency(this);
            return _cached;
        }
    }

    /// <summary>Number of observers currently depending on this computed value.</summary>
    public int SubscriberCount => _subscribers.Count;

    /// <summary>Number of sources read during the last evaluation.</summary>
    public int DependencyCount => _dependencies.Count;

    public void MarkDirty()
    {
        if (_dirty || _disposed) return;
        _dirty = true;
        _subscribers.NotifyDirty();
    }

    public void Recompute()
    {
        if (_disposed) return;
        var previous = _scheduler.ActiveTracker;
        _scheduler.ActiveTracker = this;
        _dependencies.Begin();
        try
        {
            _cached = _compute();
            _dirty = false;
        }
        finally
        {
            _scheduler.ActiveTracker = previous;
            _dependencies.End(this);
        }
    }

    void IDependencyCollector.RecordDependency(IReactiveSource source) => _dependencies.Record(source);

    void IReactiveSource.AddSubscriber(IReactiveObserver observer) => _subscribers.Add(observer);

    void IReactiveSource.RemoveSubscriber(IReactiveObserver observer) => _subscribers.Remove(observer);

    public void Dispose()
    {
        if (_disposed) return;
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
        _effect = effect;
        _scheduler = scheduler ?? ReactiveScheduler.Current;
        _scheduler.ActiveEffectsCount++;
        if (runImmediately)
        {
            Recompute();
        }
    }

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
        var previous = _scheduler.ActiveTracker;
        _scheduler.ActiveTracker = this;
        _dependencies.Begin();
        try
        {
            _effect();
        }
        finally
        {
            _scheduler.ActiveTracker = previous;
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

    void IDependencyCollector.RecordDependency(IReactiveSource source) => _dependencies.Record(source);

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _dependencies.Clear(this);
        _scheduler.ActiveEffectsCount = Math.Max(0, _scheduler.ActiveEffectsCount - 1);
    }
}
