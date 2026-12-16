namespace WowUI.Reactive;

public interface IReactiveObserver
{
    void MarkDirty();
    void Recompute();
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

    internal IReactiveObserver? ActiveTracker { get; set; }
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
public sealed class Signal<T> : IReadOnlySignal<T>
{
    private T _value;
    private readonly List<IReactiveObserver> _subscribers = new();
    private readonly ReactiveScheduler _scheduler;

    public Signal(T initialValue, ReactiveScheduler? scheduler = null)
    {
        _value = initialValue;
        _scheduler = scheduler ?? ReactiveScheduler.Current;
    }

    public T Value
    {
        get
        {
            if (_scheduler.ActiveTracker is { } tracker && !_subscribers.Contains(tracker))
            {
                _subscribers.Add(tracker);
            }
            return _value;
        }
        set
        {
            if (EqualityComparer<T>.Default.Equals(_value, value)) return;
            _value = value;
            for (var i = 0; i < _subscribers.Count; i++)
            {
                _subscribers[i].MarkDirty();
            }
        }
    }

    public T Peek() => _value;

    public void Unsubscribe(IReactiveObserver observer) => _subscribers.Remove(observer);
}

/// <summary>
/// Lazy pull-evaluated derived signal avoiding glitch recalculations on diamond graphs.
/// </summary>
public sealed class Computed<T> : IReadOnlySignal<T>, IReactiveObserver
{
    private readonly Func<T> _compute;
    private readonly ReactiveScheduler _scheduler;
    private readonly List<IReactiveObserver> _subscribers = new();
    private T _cached = default!;
    private bool _dirty = true;

    public Computed(Func<T> compute, ReactiveScheduler? scheduler = null)
    {
        _compute = compute;
        _scheduler = scheduler ?? ReactiveScheduler.Current;
    }

    public T Value
    {
        get
        {
            if (_dirty)
            {
                Recompute();
            }
            if (_scheduler.ActiveTracker is { } tracker && !_subscribers.Contains(tracker))
            {
                _subscribers.Add(tracker);
            }
            return _cached;
        }
    }

    public void MarkDirty()
    {
        if (_dirty) return;
        _dirty = true;
        for (var i = 0; i < _subscribers.Count; i++)
        {
            _subscribers[i].MarkDirty();
        }
    }

    public void Recompute()
    {
        var prev = _scheduler.ActiveTracker;
        _scheduler.ActiveTracker = this;
        try
        {
            _cached = _compute();
            _dirty = false;
        }
        finally
        {
            _scheduler.ActiveTracker = prev;
        }
    }
}

/// <summary>
/// Fine-grained reactive side effect bound to a single DOM/Node slot.
/// </summary>
public sealed class ReactiveEffect : IReactiveObserver, IDisposable
{
    private readonly Action _effect;
    private readonly ReactiveScheduler _scheduler;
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
        var prev = _scheduler.ActiveTracker;
        _scheduler.ActiveTracker = this;
        try
        {
            _effect();
        }
        finally
        {
            _scheduler.ActiveTracker = prev;
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _scheduler.ActiveEffectsCount = Math.Max(0, _scheduler.ActiveEffectsCount - 1);
    }
}
