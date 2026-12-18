using System.Collections.Concurrent;
using R3;
using WowUI.Core;

namespace WowUI.Reactive.R3;

/// <summary>
/// R3 <see cref="FrameProvider"/> tied directly to a WowUI window's Vsync / <c>requestAnimationFrame</c> loop
/// and scoped to its owning <see cref="ReactiveScheduler"/>.
/// </summary>
/// <remarks>
/// <para>
/// <c>WowUI.Reactive.R3</c> is WowUI's <b>primary recommended reactive stream adapter</b> (confirmed decision D-02):
/// built for zero-allocation, Native AOT, and single-threaded WebAssembly execution with zero <c>ThreadPool</c> dependency.
/// </para>
/// <para>
/// Instantiate one <see cref="WowUiR3FrameProvider"/> per window or host <see cref="ReactiveScheduler"/> instead of
/// mutating a global default frame provider so multi-window applications stay isolated.
/// For existing <c>System.Reactive</c> (Rx.NET) codebases, use the official compatibility package <c>WowUI.Reactive.Rx</c>.
/// </para>
/// </remarks>
public sealed class WowUiR3FrameProvider : FrameProvider
{
    private readonly ReactiveScheduler _scheduler;
    private readonly Lock _gate = new();
    private readonly List<IFrameRunnerWorkItem> _items = new();
    private readonly List<IFrameRunnerWorkItem> _pendingAdditions = new();
    private long _frameCount;
    private bool _isAdvancing;

    /// <summary>
    /// Creates a frame provider bound to <paramref name="scheduler"/> (or the current ambient
    /// <see cref="ReactiveScheduler.Current"/> when omitted).
    /// </summary>
    public WowUiR3FrameProvider(ReactiveScheduler? scheduler = null)
    {
        _scheduler = scheduler ?? ReactiveScheduler.Current;
    }

    /// <summary>The reactive scheduler that owns this frame provider.</summary>
    public ReactiveScheduler Scheduler => _scheduler;

    /// <summary>Number of currently registered active or pending frame work items (diagnostics / leak tracking).</summary>
    public int ActiveWorkItemCount
    {
        get
        {
            lock (_gate)
            {
                return _items.Count + _pendingAdditions.Count;
            }
        }
    }

    /// <inheritdoc />
    public override long GetFrameCount() => Interlocked.Read(ref _frameCount);

    /// <inheritdoc />
    public override void Register(IFrameRunnerWorkItem callback)
    {
        ArgumentNullException.ThrowIfNull(callback);
        lock (_gate)
        {
            // Always stage into _pendingAdditions so concurrent cross-thread registrations and
            // re-entrant registrations from inside AdvanceFrame run cleanly on the next frame tick.
            _pendingAdditions.Add(callback);
        }
    }

    /// <summary>
    /// Advances the frame counter by one and executes all registered frame work items in FIFO order
    /// on the owning <see cref="ReactiveScheduler"/> thread inside its ambient scope.
    /// </summary>
    public void AdvanceFrame()
    {
        _scheduler.VerifyAccess();
        if (_isAdvancing)
        {
            throw new InvalidOperationException("Recursive AdvanceFrame() calls are not supported.");
        }

        var frame = Interlocked.Increment(ref _frameCount);
        lock (_gate)
        {
            if (_pendingAdditions.Count > 0)
            {
                _items.AddRange(_pendingAdditions);
                _pendingAdditions.Clear();
            }
        }

        var count = _items.Count;
        if (count == 0)
        {
            return;
        }

        _isAdvancing = true;
        var write = 0;
        var index = 0;
        try
        {
            using (_scheduler.EnterScope())
            {
                for (; index < count; index++)
                {
                    var item = _items[index];
                    if (item.MoveNext(frame))
                    {
                        _items[write++] = item;
                    }
                }
            }
        }
        finally
        {
            // Preserve unvisited items if an earlier item threw so remaining subscriptions are not dropped.
            for (var remaining = index + 1; remaining < count; remaining++)
            {
                _items[write++] = _items[remaining];
            }

            lock (_gate)
            {
                if (write < _items.Count)
                {
                    _items.RemoveRange(write, _items.Count - write);
                }
            }

            _isAdvancing = false;
        }
    }

    /// <summary>Advances the frame counter by <paramref name="count"/> frames sequentially.</summary>
    public void AdvanceFrames(int count)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(count);
        for (var i = 0; i < count; i++)
        {
            AdvanceFrame();
        }
    }
}

/// <summary>
/// Core extensions bridging R3 <see cref="Observable{T}"/> streams into WowUI reactive signals.
/// </summary>
/// <remarks>
/// Part of <c>WowUI.Reactive.R3</c>, WowUI's primary recommended zero-allocation / Native AOT reactive stream adapter (D-02).
/// See <see cref="WowUiR3Extensions"/> for additional component-scoped helpers including
/// <see cref="WowUiR3Extensions.BindToSignal{T}"/>, <see cref="WowUiR3Extensions.DebounceFrame{T}"/>,
/// and <see cref="WowUiR3Extensions.SubscribeWith{T}(Observable{T}, Action{T}, ref DisposableBag, ReactiveScheduler?)"/>.
/// </remarks>
public static class R3SignalExtensions
{
    /// <summary>
    /// Subscribes to <paramref name="source"/>, marshals emitted values onto <paramref name="scheduler"/>
    /// (or the ambient <see cref="ReactiveScheduler.Current"/>), and registers automatic unsubscription
    /// in <paramref name="disposables"/> so component unmount releases the subscription and drops queued writes.
    /// </summary>
    /// <typeparam name="T">The element type emitted by <paramref name="source"/>.</typeparam>
    /// <param name="source">The upstream R3 observable stream.</param>
    /// <param name="initialValue">The initial value stored in the returned signal before the first emission.</param>
    /// <param name="disposables">The component or scope <see cref="DisposableBag"/> that owns unsubscription.</param>
    /// <param name="scheduler">Optional owning <see cref="ReactiveScheduler"/>; defaults to <see cref="ReactiveScheduler.Current"/>.</param>
    /// <returns>A read-only reactive signal updated on the owning UI scheduler thread.</returns>
    public static IReadOnlySignal<T> ToSignal<T>(
        this Observable<T> source,
        T initialValue,
        ref WowUI.Core.DisposableBag disposables,
        ReactiveScheduler? scheduler = null)
    {
        ArgumentNullException.ThrowIfNull(source);

        var targetScheduler = scheduler ?? ReactiveScheduler.Current;
        var signal = new Signal<T>(initialValue, targetScheduler);
        BindCore(source, signal, targetScheduler, ref disposables);
        return signal;
    }

    internal static void BindCore<T>(
        Observable<T> source,
        Signal<T> signal,
        ReactiveScheduler targetScheduler,
        ref WowUI.Core.DisposableBag disposables)
    {
        var bridge = new SignalBridge<T>(signal, targetScheduler);

        IDisposable subscription;
        try
        {
            subscription = source.Subscribe(bridge.OnNext);
        }
        catch
        {
            bridge.Dispose();
            throw;
        }

        bridge.AttachSubscription(subscription);
        disposables.Add(bridge);
    }

    private sealed class SignalBridge<T> : IDisposable
    {
        private readonly Signal<T> _signal;
        private readonly ReactiveScheduler _scheduler;
        private readonly ConcurrentQueue<T> _pendingValues = new();
        private readonly Action _drainAction;
        private IDisposable? _subscription;
        private int _drainScheduled;
        private int _disposed;

        public SignalBridge(Signal<T> signal, ReactiveScheduler scheduler)
        {
            _signal = signal;
            _scheduler = scheduler;
            _drainAction = Drain;
        }

        public void AttachSubscription(IDisposable subscription)
        {
            _subscription = subscription;
            if (Volatile.Read(ref _disposed) != 0)
            {
                Interlocked.Exchange(ref _subscription, null)?.Dispose();
            }
        }

        public void OnNext(T value)
        {
            if (Volatile.Read(ref _disposed) != 0) return;

            if (_scheduler.CheckAccess()
                && _scheduler.IsFlushing
                && _pendingValues.IsEmpty
                && Volatile.Read(ref _drainScheduled) == 0)
            {
                _signal.Value = value;
                return;
            }

            _pendingValues.Enqueue(value);
            if (Interlocked.Exchange(ref _drainScheduled, 1) == 0)
            {
                _scheduler.PostToFrame(_drainAction);
            }
        }

        private void Drain()
        {
            while (true)
            {
                if (Volatile.Read(ref _disposed) != 0)
                {
                    while (_pendingValues.TryDequeue(out _)) { }
                    Interlocked.Exchange(ref _drainScheduled, 0);
                    return;
                }

                while (_pendingValues.TryDequeue(out var value))
                {
                    if (Volatile.Read(ref _disposed) != 0)
                    {
                        while (_pendingValues.TryDequeue(out _)) { }
                        Interlocked.Exchange(ref _drainScheduled, 0);
                        return;
                    }
                    _signal.Value = value;
                }

                Interlocked.Exchange(ref _drainScheduled, 0);
                if (_pendingValues.IsEmpty || Interlocked.Exchange(ref _drainScheduled, 1) != 0)
                {
                    return;
                }
            }
        }

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) != 0) return;
            Interlocked.Exchange(ref _subscription, null)?.Dispose();
            while (_pendingValues.TryDequeue(out _)) { }
        }
    }
}

/// <summary>
/// Ergonomic, Native AOT-safe extension helpers for WowUI's primary R3 reactive stream adapter (D-02):
/// binding streams into existing signals, frame-synchronized operators bound to <see cref="WowUiR3FrameProvider"/>,
/// and component-scoped subscriptions tied to <see cref="WowUI.Core.DisposableBag"/>.
/// </summary>
public static class WowUiR3Extensions
{
    /// <summary>
    /// Binds <paramref name="source"/> into an existing <paramref name="target"/> <see cref="Signal{T}"/>,
    /// marshalling updates onto <see cref="Signal{T}.Scheduler"/> and registering automatic unsubscription
    /// in <paramref name="disposables"/> so unmount releases the subscription and drops in-flight writes.
    /// </summary>
    /// <typeparam name="T">The signal value type.</typeparam>
    /// <param name="source">The upstream R3 observable stream.</param>
    /// <param name="target">The existing writable signal to update when <paramref name="source"/> emits.</param>
    /// <param name="disposables">The component or scope <see cref="DisposableBag"/> that owns unsubscription.</param>
    /// <returns>The bound <paramref name="target"/> signal.</returns>
    public static Signal<T> BindToSignal<T>(
        this Observable<T> source,
        Signal<T> target,
        ref WowUI.Core.DisposableBag disposables)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(target);

        R3SignalExtensions.BindCore(source, target, target.Scheduler, ref disposables);
        return target;
    }

    /// <summary>
    /// Debounces <paramref name="source"/> by <paramref name="frameCount"/> frames using the window-scoped
    /// <paramref name="frameProvider"/>, requiring zero OS timers or <c>ThreadPool</c> threads (safe on single-threaded WASM).
    /// </summary>
    /// <typeparam name="T">The element type emitted by <paramref name="source"/>.</typeparam>
    /// <param name="source">The upstream R3 observable stream.</param>
    /// <param name="frameCount">Number of quiet frames required before forwarding the latest value.</param>
    /// <param name="frameProvider">The owning window's <see cref="WowUiR3FrameProvider"/>.</param>
    /// <returns>A debounced <see cref="Observable{T}"/> synchronized to <paramref name="frameProvider"/>.</returns>
    public static Observable<T> DebounceFrame<T>(
        this Observable<T> source,
        int frameCount,
        WowUiR3FrameProvider frameProvider)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(frameProvider);
        ArgumentOutOfRangeException.ThrowIfNegative(frameCount);

        return ObservableExtensions.DebounceFrame(source, frameCount, frameProvider);
    }

    /// <summary>
    /// Emits the leading value from <paramref name="source"/> and suppresses subsequent emissions for
    /// <paramref name="frameCount"/> frames on <paramref name="frameProvider"/>.
    /// </summary>
    /// <typeparam name="T">The element type emitted by <paramref name="source"/>.</typeparam>
    /// <param name="source">The upstream R3 observable stream.</param>
    /// <param name="frameCount">Number of frames to suppress after an emitted value.</param>
    /// <param name="frameProvider">The owning window's <see cref="WowUiR3FrameProvider"/>.</param>
    /// <returns>A leading-edge frame-throttled <see cref="Observable{T}"/>.</returns>
    public static Observable<T> ThrottleFirstFrame<T>(
        this Observable<T> source,
        int frameCount,
        WowUiR3FrameProvider frameProvider)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(frameProvider);
        ArgumentOutOfRangeException.ThrowIfNegative(frameCount);

        return ObservableExtensions.ThrottleFirstFrame(source, frameCount, frameProvider);
    }

    /// <summary>
    /// Samples the latest value from <paramref name="source"/> at the end of each <paramref name="frameCount"/>-frame
    /// window on <paramref name="frameProvider"/>.
    /// </summary>
    /// <typeparam name="T">The element type emitted by <paramref name="source"/>.</typeparam>
    /// <param name="source">The upstream R3 observable stream.</param>
    /// <param name="frameCount">Number of frames per sampling window.</param>
    /// <param name="frameProvider">The owning window's <see cref="WowUiR3FrameProvider"/>.</param>
    /// <returns>A trailing-edge frame-throttled <see cref="Observable{T}"/>.</returns>
    public static Observable<T> ThrottleLastFrame<T>(
        this Observable<T> source,
        int frameCount,
        WowUiR3FrameProvider frameProvider)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(frameProvider);
        ArgumentOutOfRangeException.ThrowIfNegative(frameCount);

        return ObservableExtensions.ThrottleLastFrame(source, frameCount, frameProvider);
    }

    /// <summary>
    /// Subscribes to <paramref name="source"/> within a component's lifetime, marshalling <paramref name="onNext"/>
    /// onto <paramref name="scheduler"/> (or <see cref="ReactiveScheduler.Current"/>) inside its ambient scope,
    /// and registering automatic unsubscription in <paramref name="disposables"/> so unmount drops queued callbacks.
    /// </summary>
    /// <typeparam name="T">The element type emitted by <paramref name="source"/>.</typeparam>
    /// <param name="source">The upstream R3 observable stream.</param>
    /// <param name="onNext">Callback executed on the owning UI scheduler thread for each emitted value.</param>
    /// <param name="disposables">The component or scope <see cref="DisposableBag"/> that owns unsubscription.</param>
    /// <param name="scheduler">Optional owning <see cref="ReactiveScheduler"/>; defaults to <see cref="ReactiveScheduler.Current"/>.</param>
    public static void SubscribeWith<T>(
        this Observable<T> source,
        Action<T> onNext,
        ref WowUI.Core.DisposableBag disposables,
        ReactiveScheduler? scheduler = null)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(onNext);

        var targetScheduler = scheduler ?? ReactiveScheduler.Current;
        var bridge = new CallbackBridge<T>(onNext, targetScheduler);

        IDisposable subscription;
        try
        {
            subscription = source.Subscribe(bridge.OnNext);
        }
        catch
        {
            bridge.Dispose();
            throw;
        }

        bridge.AttachSubscription(subscription);
        disposables.Add(bridge);
    }

    /// <summary>
    /// Closure-free overload of <see cref="SubscribeWith{T}(Observable{T}, Action{T}, ref DisposableBag, ReactiveScheduler?)"/>
    /// that passes <paramref name="state"/> explicitly to <paramref name="onNext"/>, avoiding delegate capture allocations.
    /// </summary>
    /// <typeparam name="T">The element type emitted by <paramref name="source"/>.</typeparam>
    /// <typeparam name="TState">The caller-provided state passed to <paramref name="onNext"/>.</typeparam>
    /// <param name="source">The upstream R3 observable stream.</param>
    /// <param name="state">State forwarded to <paramref name="onNext"/> on each emission.</param>
    /// <param name="onNext">Static or non-capturing callback executed on the owning UI scheduler thread.</param>
    /// <param name="disposables">The component or scope <see cref="DisposableBag"/> that owns unsubscription.</param>
    /// <param name="scheduler">Optional owning <see cref="ReactiveScheduler"/>; defaults to <see cref="ReactiveScheduler.Current"/>.</param>
    public static void SubscribeWith<T, TState>(
        this Observable<T> source,
        TState state,
        Action<T, TState> onNext,
        ref WowUI.Core.DisposableBag disposables,
        ReactiveScheduler? scheduler = null)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(onNext);

        var targetScheduler = scheduler ?? ReactiveScheduler.Current;
        var bridge = new StatefulCallbackBridge<T, TState>(state, onNext, targetScheduler);

        IDisposable subscription;
        try
        {
            subscription = source.Subscribe(bridge.OnNext);
        }
        catch
        {
            bridge.Dispose();
            throw;
        }

        bridge.AttachSubscription(subscription);
        disposables.Add(bridge);
    }

    private sealed class CallbackBridge<T> : IDisposable
    {
        private readonly Action<T> _onNext;
        private readonly ReactiveScheduler _scheduler;
        private readonly ConcurrentQueue<T> _pendingValues = new();
        private readonly Action _drainAction;
        private IDisposable? _subscription;
        private int _drainScheduled;
        private int _disposed;

        public CallbackBridge(Action<T> onNext, ReactiveScheduler scheduler)
        {
            _onNext = onNext;
            _scheduler = scheduler;
            _drainAction = Drain;
        }

        public void AttachSubscription(IDisposable subscription)
        {
            _subscription = subscription;
            if (Volatile.Read(ref _disposed) != 0)
            {
                Interlocked.Exchange(ref _subscription, null)?.Dispose();
            }
        }

        public void OnNext(T value)
        {
            if (Volatile.Read(ref _disposed) != 0) return;

            if (_scheduler.CheckAccess()
                && _scheduler.IsFlushing
                && _pendingValues.IsEmpty
                && Volatile.Read(ref _drainScheduled) == 0)
            {
                using (_scheduler.EnterScope())
                {
                    _onNext(value);
                }
                return;
            }

            _pendingValues.Enqueue(value);
            if (Interlocked.Exchange(ref _drainScheduled, 1) == 0)
            {
                _scheduler.PostToFrame(_drainAction);
            }
        }

        private void Drain()
        {
            while (true)
            {
                if (Volatile.Read(ref _disposed) != 0)
                {
                    while (_pendingValues.TryDequeue(out _)) { }
                    Interlocked.Exchange(ref _drainScheduled, 0);
                    return;
                }

                while (_pendingValues.TryDequeue(out var value))
                {
                    if (Volatile.Read(ref _disposed) != 0)
                    {
                        while (_pendingValues.TryDequeue(out _)) { }
                        Interlocked.Exchange(ref _drainScheduled, 0);
                        return;
                    }
                    using (_scheduler.EnterScope())
                    {
                        _onNext(value);
                    }
                }

                Interlocked.Exchange(ref _drainScheduled, 0);
                if (_pendingValues.IsEmpty || Interlocked.Exchange(ref _drainScheduled, 1) != 0)
                {
                    return;
                }
            }
        }

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) != 0) return;
            Interlocked.Exchange(ref _subscription, null)?.Dispose();
            while (_pendingValues.TryDequeue(out _)) { }
        }
    }

    private sealed class StatefulCallbackBridge<T, TState> : IDisposable
    {
        private readonly TState _state;
        private readonly Action<T, TState> _onNext;
        private readonly ReactiveScheduler _scheduler;
        private readonly ConcurrentQueue<T> _pendingValues = new();
        private readonly Action _drainAction;
        private IDisposable? _subscription;
        private int _drainScheduled;
        private int _disposed;

        public StatefulCallbackBridge(TState state, Action<T, TState> onNext, ReactiveScheduler scheduler)
        {
            _state = state;
            _onNext = onNext;
            _scheduler = scheduler;
            _drainAction = Drain;
        }

        public void AttachSubscription(IDisposable subscription)
        {
            _subscription = subscription;
            if (Volatile.Read(ref _disposed) != 0)
            {
                Interlocked.Exchange(ref _subscription, null)?.Dispose();
            }
        }

        public void OnNext(T value)
        {
            if (Volatile.Read(ref _disposed) != 0) return;

            if (_scheduler.CheckAccess()
                && _scheduler.IsFlushing
                && _pendingValues.IsEmpty
                && Volatile.Read(ref _drainScheduled) == 0)
            {
                using (_scheduler.EnterScope())
                {
                    _onNext(value, _state);
                }
                return;
            }

            _pendingValues.Enqueue(value);
            if (Interlocked.Exchange(ref _drainScheduled, 1) == 0)
            {
                _scheduler.PostToFrame(_drainAction);
            }
        }

        private void Drain()
        {
            while (true)
            {
                if (Volatile.Read(ref _disposed) != 0)
                {
                    while (_pendingValues.TryDequeue(out _)) { }
                    Interlocked.Exchange(ref _drainScheduled, 0);
                    return;
                }

                while (_pendingValues.TryDequeue(out var value))
                {
                    if (Volatile.Read(ref _disposed) != 0)
                    {
                        while (_pendingValues.TryDequeue(out _)) { }
                        Interlocked.Exchange(ref _drainScheduled, 0);
                        return;
                    }
                    using (_scheduler.EnterScope())
                    {
                        _onNext(value, _state);
                    }
                }

                Interlocked.Exchange(ref _drainScheduled, 0);
                if (_pendingValues.IsEmpty || Interlocked.Exchange(ref _drainScheduled, 1) != 0)
                {
                    return;
                }
            }
        }

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) != 0) return;
            Interlocked.Exchange(ref _subscription, null)?.Dispose();
            while (_pendingValues.TryDequeue(out _)) { }
        }
    }
}
