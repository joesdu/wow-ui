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
/// Call <see cref="R3HostingExtensions.UseR3{TBuilder}"/> on <c>WowUIDesktopApplicationBuilder</c>,
/// <c>WowUIMobileApplicationBuilder</c>, or <c>WowUIBrowserApplicationBuilder</c> to attach one isolated
/// <see cref="WowUiR3FrameProvider"/> per window automatically. When no work items are registered, the host
/// stays completely idle (0% CPU); registering any frame operator wakes the loop automatically.
/// </para>
/// </remarks>
public sealed class WowUiR3FrameProvider : FrameProvider
{
    private readonly ReactiveScheduler _scheduler;
    private readonly Lock _gate = new();
    private readonly List<IFrameRunnerWorkItem> _items = new();
    private readonly List<IFrameRunnerWorkItem> _pendingAdditions = new();
    private long _frameCount;
    private double _lastDeltaMs;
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

    /// <summary>Raised whenever a new frame work item is registered so an idle host loop wakes promptly.</summary>
    public event Action? WorkItemRegistered;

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

    /// <summary>True when at least one active or pending R3 frame work item is registered.</summary>
    public bool HasActiveWorkItems
    {
        get
        {
            lock (_gate)
            {
                return _items.Count > 0 || _pendingAdditions.Count > 0;
            }
        }
    }

    /// <summary>Elapsed milliseconds reported on the most recent <see cref="AdvanceFrame(double)"/> tick.</summary>
    public double LastDeltaMs => Volatile.Read(ref _lastDeltaMs);

    /// <summary>Elapsed <see cref="TimeSpan"/> reported on the most recent <see cref="AdvanceFrame(double)"/> tick.</summary>
    public TimeSpan LastDeltaTime => TimeSpan.FromMilliseconds(Volatile.Read(ref _lastDeltaMs));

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

        WorkItemRegistered?.Invoke();
    }

    /// <summary>Creates an R3 stream emitting once on every host frame rendered by this provider.</summary>
    public Observable<Unit> EveryUpdate() => Observable.EveryUpdate(this);

    /// <summary>Creates an R3 stream emitting every <paramref name="frameCount"/> frames on this provider.</summary>
    public Observable<Unit> IntervalFrame(int frameCount)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(frameCount, 1);
        return Observable.IntervalFrame(frameCount, this);
    }

    /// <summary>Creates a one-shot R3 stream emitting after <paramref name="dueTimeFrameCount"/> frames on this provider.</summary>
    public Observable<Unit> TimerFrame(int dueTimeFrameCount)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(dueTimeFrameCount);
        return Observable.TimerFrame(dueTimeFrameCount, this);
    }

    /// <summary>Creates a periodic R3 stream emitting after <paramref name="dueTimeFrameCount"/> frames and repeating every <paramref name="periodFrameCount"/> frames.</summary>
    public Observable<Unit> TimerFrame(int dueTimeFrameCount, int periodFrameCount)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(dueTimeFrameCount);
        ArgumentOutOfRangeException.ThrowIfLessThan(periodFrameCount, 1);
        return Observable.TimerFrame(dueTimeFrameCount, periodFrameCount, this);
    }

    /// <summary>
    /// Advances the frame counter by one and executes all registered frame work items in FIFO order
    /// on the owning <see cref="ReactiveScheduler"/> thread inside its ambient scope.
    /// </summary>
    public void AdvanceFrame() => AdvanceFrame(0.0);

    /// <summary>
    /// Advances the frame counter by one while recording <paramref name="deltaMs"/>, executing all registered
    /// frame work items in FIFO order on the owning <see cref="ReactiveScheduler"/> thread inside its ambient scope.
    /// </summary>
    public void AdvanceFrame(double deltaMs)
    {
        _scheduler.VerifyAccess();
        if (_isAdvancing)
        {
            throw new InvalidOperationException("Recursive AdvanceFrame() calls are not supported.");
        }

        Volatile.Write(ref _lastDeltaMs, double.IsFinite(deltaMs) && deltaMs >= 0.0 ? deltaMs : 0.0);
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
    public void AdvanceFrames(int count, double deltaMsPerFrame = 0.0)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(count);
        for (var i = 0; i < count; i++)
        {
            AdvanceFrame(deltaMsPerFrame);
        }
    }
}

/// <summary>
/// Core extensions bridging R3 <see cref="Observable{T}"/> streams into WowUI reactive signals.
/// </summary>
/// <remarks>
/// Part of <c>WowUI.Reactive.R3</c>, WowUI's primary recommended zero-allocation / Native AOT reactive stream adapter (D-02).
/// See <see cref="WowUiR3Extensions"/> for additional component-scoped helpers including
/// <see cref="WowUiR3Extensions.BindToSignal{T}(Observable{T}, Signal{T}, ref WowUI.Core.DisposableBag)"/>,
/// <see cref="WowUiR3Extensions.DebounceFrame{T}"/>, <see cref="WowUiR3Extensions.ObserveOnFrame{T}"/>,
/// and <see cref="WowUiR3Extensions.SubscribeWith{T}(Observable{T}, Action{T}, ref WowUI.Core.DisposableBag, ReactiveScheduler?)"/>.
/// </remarks>
public static class R3SignalExtensions
{
    /// <summary>
    /// Subscribes to <paramref name="source"/>, marshals emitted values onto <paramref name="scheduler"/>
    /// (or the ambient <see cref="ReactiveScheduler.Current"/>), and registers automatic unsubscription
    /// in <paramref name="disposables"/> so component unmount releases the subscription and drops queued writes.
    /// </summary>
    public static IReadOnlySignal<T> ToSignal<T>(
        this Observable<T> source,
        T initialValue,
        ref WowUI.Core.DisposableBag disposables,
        ReactiveScheduler? scheduler = null)
    {
        ArgumentNullException.ThrowIfNull(source);

        var targetScheduler = scheduler ?? ReactiveScheduler.Current;
        var signal = new Signal<T>(initialValue, targetScheduler);
        var bridge = CreateAndAttachBridge(source, signal, targetScheduler);
        disposables.Add(bridge);
        return signal;
    }

    /// <summary>
    /// Subscribes to <paramref name="source"/>, marshals emitted values onto <paramref name="scheduler"/>
    /// (or the ambient <see cref="ReactiveScheduler.Current"/>), and binds automatic unsubscription
    /// directly to <paramref name="owner"/>'s component lifetime.
    /// </summary>
    public static IReadOnlySignal<T> ToSignal<T>(
        this Observable<T> source,
        T initialValue,
        WowComponent owner,
        ReactiveScheduler? scheduler = null)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(owner);

        var targetScheduler = scheduler ?? ReactiveScheduler.Current;
        var signal = new Signal<T>(initialValue, targetScheduler);
        var bridge = CreateAndAttachBridge(source, signal, targetScheduler);
        owner.AddDisposable(bridge);
        return signal;
    }

    internal static void BindCore<T>(
        Observable<T> source,
        Signal<T> signal,
        ReactiveScheduler targetScheduler,
        ref WowUI.Core.DisposableBag disposables)
    {
        var bridge = CreateAndAttachBridge(source, signal, targetScheduler);
        disposables.Add(bridge);
    }

    internal static IDisposable CreateAndAttachBridge<T>(
        Observable<T> source,
        Signal<T> signal,
        ReactiveScheduler targetScheduler)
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
        return bridge;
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
/// UI-frame marshalling (<see cref="ObserveOnFrame{T}"/>), fluent <see cref="AddTo{T}(T, WowComponent)"/> lifetime
/// management, and <see cref="WowComponent"/> <c>UseObservable</c> helpers.
/// </summary>
public static class WowUiR3Extensions
{
    /// <summary>Registers <paramref name="disposable"/> in <paramref name="disposables"/> and returns it fluently.</summary>
    public static T AddTo<T>(this T disposable, ref WowUI.Core.DisposableBag disposables)
        where T : IDisposable
    {
        ArgumentNullException.ThrowIfNull(disposable);
        disposables.Add(disposable);
        return disposable;
    }

    /// <summary>Registers <paramref name="disposable"/> with <paramref name="owner"/>'s unmount/dispose lifetime and returns it fluently.</summary>
    public static T AddTo<T>(this T disposable, WowComponent owner)
        where T : IDisposable
    {
        ArgumentNullException.ThrowIfNull(disposable);
        ArgumentNullException.ThrowIfNull(owner);
        owner.AddDisposable(disposable);
        return disposable;
    }

    /// <summary>
    /// Subscribes to <paramref name="source"/> and returns a component-scoped <see cref="IReadOnlySignal{T}"/>
    /// automatically unsubscribed when <paramref name="component"/> unmounts or disposes.
    /// </summary>
    public static IReadOnlySignal<T> UseObservable<T>(
        this WowComponent component,
        Observable<T> source,
        T initialValue,
        ReactiveScheduler? scheduler = null)
        => source.ToSignal(initialValue, component, scheduler);

    /// <summary>
    /// Resolves the <see cref="WowUiR3FrameProvider"/> attached to the current window via <see cref="R3HostingExtensions.UseR3{TBuilder}"/>
    /// (falling back to the ambient <see cref="ReactiveScheduler.Current"/> mapping).
    /// </summary>
    public static WowUiR3FrameProvider UseFrameProvider(
        this WowComponent component,
        ReactiveScheduler? scheduler = null)
    {
        ArgumentNullException.ThrowIfNull(component);
        return R3Ambient.GetFrameProvider(scheduler);
    }

    /// <summary>
    /// Binds <paramref name="source"/> into an existing <paramref name="target"/> <see cref="Signal{T}"/>,
    /// marshalling updates onto <see cref="Signal{T}.Scheduler"/> and registering automatic unsubscription
    /// in <paramref name="disposables"/> so unmount releases the subscription and drops in-flight writes.
    /// </summary>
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
    /// Binds <paramref name="source"/> into an existing <paramref name="target"/> <see cref="Signal{T}"/>
    /// and binds automatic unsubscription to <paramref name="owner"/>'s component lifetime.
    /// </summary>
    public static Signal<T> BindToSignal<T>(
        this Observable<T> source,
        Signal<T> target,
        WowComponent owner)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(owner);

        var bridge = R3SignalExtensions.CreateAndAttachBridge(source, target, target.Scheduler);
        owner.AddDisposable(bridge);
        return target;
    }

    /// <summary>
    /// Marshals downstream <c>OnNext</c>, <c>OnErrorResume</c>, and <c>OnCompleted</c> notifications from
    /// <paramref name="source"/> onto the owning UI <see cref="ReactiveScheduler"/> thread inside its ambient scope.
    /// Works identically on Desktop Native AOT, Mobile, Headless tests, and single-threaded WebAssembly without
    /// relying on <see cref="SynchronizationContext.Current"/>.
    /// </summary>
    public static Observable<T> ObserveOnFrame<T>(
        this Observable<T> source,
        ReactiveScheduler? scheduler = null)
    {
        ArgumentNullException.ThrowIfNull(source);
        var targetScheduler = scheduler ?? ReactiveScheduler.Current;
        return new ObserveOnFrameObservable<T>(source, targetScheduler);
    }

    /// <summary>
    /// Debounces <paramref name="source"/> by <paramref name="frameCount"/> frames using the window-scoped
    /// <paramref name="frameProvider"/>, requiring zero OS timers or <c>ThreadPool</c> threads (safe on single-threaded WASM).
    /// </summary>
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
    /// Delays every emission from <paramref name="source"/> by <paramref name="frameCount"/> frames on
    /// <paramref name="frameProvider"/> without allocating OS timers.
    /// </summary>
    public static Observable<T> DelayFrame<T>(
        this Observable<T> source,
        int frameCount,
        WowUiR3FrameProvider frameProvider)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(frameProvider);
        ArgumentOutOfRangeException.ThrowIfNegative(frameCount);

        return ObservableExtensions.DelayFrame(source, frameCount, frameProvider);
    }

    /// <summary>
    /// Batches emissions from <paramref name="source"/> into arrays emitted every <paramref name="frameCount"/> frames
    /// on <paramref name="frameProvider"/> (ideal for coalescing high-frequency telemetry or pointer bursts).
    /// </summary>
    public static Observable<T[]> ChunkFrame<T>(
        this Observable<T> source,
        int frameCount,
        WowUiR3FrameProvider frameProvider)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(frameProvider);
        ArgumentOutOfRangeException.ThrowIfLessThan(frameCount, 1);

        return ObservableExtensions.ChunkFrame(source, frameCount, frameProvider);
    }

    /// <summary>
    /// Subscribes to <paramref name="source"/> within a component's lifetime, marshalling <paramref name="onNext"/>
    /// onto <paramref name="scheduler"/> (or <see cref="ReactiveScheduler.Current"/>) inside its ambient scope,
    /// and registering automatic unsubscription in <paramref name="disposables"/> so unmount drops queued callbacks.
    /// </summary>
    public static void SubscribeWith<T>(
        this Observable<T> source,
        Action<T> onNext,
        ref WowUI.Core.DisposableBag disposables,
        ReactiveScheduler? scheduler = null)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(onNext);

        var targetScheduler = scheduler ?? ReactiveScheduler.Current;
        var bridge = CreateCallbackBridge(source, onNext, onErrorResume: null, onCompleted: null, targetScheduler);
        disposables.Add(bridge);
    }

    /// <summary>
    /// Subscribes to <paramref name="source"/> with optional <paramref name="onErrorResume"/> and
    /// <paramref name="onCompleted"/> handlers, marshalling all notifications onto <paramref name="scheduler"/>
    /// inside its ambient scope and binding disposal to <paramref name="disposables"/>.
    /// </summary>
    public static void SubscribeWith<T>(
        this Observable<T> source,
        Action<T> onNext,
        Action<Exception>? onErrorResume,
        Action<Result>? onCompleted,
        ref WowUI.Core.DisposableBag disposables,
        ReactiveScheduler? scheduler = null)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(onNext);

        var targetScheduler = scheduler ?? ReactiveScheduler.Current;
        var bridge = CreateCallbackBridge(source, onNext, onErrorResume, onCompleted, targetScheduler);
        disposables.Add(bridge);
    }

    /// <summary>
    /// Subscribes to <paramref name="source"/>, marshalling <paramref name="onNext"/> onto <paramref name="scheduler"/>
    /// inside its ambient scope and binding automatic unsubscription to <paramref name="owner"/>'s lifetime.
    /// </summary>
    public static void SubscribeWith<T>(
        this Observable<T> source,
        Action<T> onNext,
        WowComponent owner,
        ReactiveScheduler? scheduler = null)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(onNext);
        ArgumentNullException.ThrowIfNull(owner);

        var targetScheduler = scheduler ?? ReactiveScheduler.Current;
        var bridge = CreateCallbackBridge(source, onNext, onErrorResume: null, onCompleted: null, targetScheduler);
        owner.AddDisposable(bridge);
    }

    /// <summary>
    /// Subscribes to <paramref name="source"/> with optional <paramref name="onErrorResume"/> and
    /// <paramref name="onCompleted"/> handlers bound directly to <paramref name="owner"/>'s component lifetime.
    /// </summary>
    public static void SubscribeWith<T>(
        this Observable<T> source,
        Action<T> onNext,
        Action<Exception>? onErrorResume,
        Action<Result>? onCompleted,
        WowComponent owner,
        ReactiveScheduler? scheduler = null)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(onNext);
        ArgumentNullException.ThrowIfNull(owner);

        var targetScheduler = scheduler ?? ReactiveScheduler.Current;
        var bridge = CreateCallbackBridge(source, onNext, onErrorResume, onCompleted, targetScheduler);
        owner.AddDisposable(bridge);
    }

    /// <summary>
    /// Closure-free overload of <see cref="SubscribeWith{T}(Observable{T}, Action{T}, ref WowUI.Core.DisposableBag, ReactiveScheduler?)"/>
    /// that passes <paramref name="state"/> explicitly to <paramref name="onNext"/>, avoiding delegate capture allocations.
    /// </summary>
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
        var bridge = CreateStatefulCallbackBridge(source, state, onNext, targetScheduler);
        disposables.Add(bridge);
    }

    /// <summary>
    /// Closure-free component-scoped overload of <see cref="SubscribeWith{T, TState}(Observable{T}, TState, Action{T, TState}, ref WowUI.Core.DisposableBag, ReactiveScheduler?)"/>.
    /// </summary>
    public static void SubscribeWith<T, TState>(
        this Observable<T> source,
        TState state,
        Action<T, TState> onNext,
        WowComponent owner,
        ReactiveScheduler? scheduler = null)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(onNext);
        ArgumentNullException.ThrowIfNull(owner);

        var targetScheduler = scheduler ?? ReactiveScheduler.Current;
        var bridge = CreateStatefulCallbackBridge(source, state, onNext, targetScheduler);
        owner.AddDisposable(bridge);
    }

    private static CallbackBridge<T> CreateCallbackBridge<T>(
        Observable<T> source,
        Action<T> onNext,
        Action<Exception>? onErrorResume,
        Action<Result>? onCompleted,
        ReactiveScheduler targetScheduler)
    {
        var bridge = new CallbackBridge<T>(onNext, onErrorResume, onCompleted, targetScheduler);
        IDisposable subscription;
        try
        {
            subscription = source.Subscribe(bridge);
        }
        catch
        {
            bridge.Dispose();
            throw;
        }

        bridge.AttachSubscription(subscription);
        return bridge;
    }

    private static StatefulCallbackBridge<T, TState> CreateStatefulCallbackBridge<T, TState>(
        Observable<T> source,
        TState state,
        Action<T, TState> onNext,
        ReactiveScheduler targetScheduler)
    {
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
        return bridge;
    }

    private enum NotificationKind : byte
    {
        Next = 0,
        ErrorResume = 1,
        Completed = 2
    }

    private readonly struct QueuedNotification<T>
    {
        public readonly NotificationKind Kind;
        public readonly T Value;
        public readonly Exception? Error;
        public readonly Result CompletedResult;

        private QueuedNotification(NotificationKind kind, T value, Exception? error, Result completedResult)
        {
            Kind = kind;
            Value = value;
            Error = error;
            CompletedResult = completedResult;
        }

        public static QueuedNotification<T> Next(T value) => new(NotificationKind.Next, value, null, default);
        public static QueuedNotification<T> ErrorResume(Exception error) => new(NotificationKind.ErrorResume, default!, error, default);
        public static QueuedNotification<T> Completed(Result result) => new(NotificationKind.Completed, default!, null, result);
    }

    private sealed class ObserveOnFrameObservable<T>(Observable<T> source, ReactiveScheduler scheduler) : Observable<T>
    {
        protected override IDisposable SubscribeCore(Observer<T> observer)
        {
            var bridge = new ObserveOnFrameObserver<T>(observer, scheduler);
            IDisposable subscription;
            try
            {
                subscription = source.Subscribe(bridge);
            }
            catch
            {
                bridge.Dispose();
                throw;
            }

            bridge.AttachSubscription(subscription);
            return bridge;
        }
    }

    private sealed class ObserveOnFrameObserver<T> : Observer<T>, IDisposable
    {
        private readonly Observer<T> _downstream;
        private readonly ReactiveScheduler _scheduler;
        private readonly ConcurrentQueue<QueuedNotification<T>> _queue = new();
        private readonly Action _drainAction;
        private IDisposable? _subscription;
        private int _drainScheduled;
        private int _disposed;

        public ObserveOnFrameObserver(Observer<T> downstream, ReactiveScheduler scheduler)
        {
            _downstream = downstream;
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

        protected override void OnNextCore(T value)
        {
            if (Volatile.Read(ref _disposed) != 0) return;

            if (_scheduler.CheckAccess()
                && _scheduler.IsFlushing
                && _queue.IsEmpty
                && Volatile.Read(ref _drainScheduled) == 0)
            {
                using (_scheduler.EnterScope())
                {
                    _downstream.OnNext(value);
                }
                return;
            }

            Enqueue(QueuedNotification<T>.Next(value));
        }

        protected override void OnErrorResumeCore(Exception error)
        {
            if (Volatile.Read(ref _disposed) != 0) return;
            Enqueue(QueuedNotification<T>.ErrorResume(error));
        }

        protected override void OnCompletedCore(Result result)
        {
            if (Volatile.Read(ref _disposed) != 0) return;
            Enqueue(QueuedNotification<T>.Completed(result));
        }

        private void Enqueue(in QueuedNotification<T> notification)
        {
            _queue.Enqueue(notification);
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
                    while (_queue.TryDequeue(out _)) { }
                    Interlocked.Exchange(ref _drainScheduled, 0);
                    return;
                }

                while (_queue.TryDequeue(out var item))
                {
                    if (Volatile.Read(ref _disposed) != 0)
                    {
                        while (_queue.TryDequeue(out _)) { }
                        Interlocked.Exchange(ref _drainScheduled, 0);
                        return;
                    }

                    using (_scheduler.EnterScope())
                    {
                        switch (item.Kind)
                        {
                            case NotificationKind.Next:
                                _downstream.OnNext(item.Value);
                                break;
                            case NotificationKind.ErrorResume:
                                _downstream.OnErrorResume(item.Error!);
                                break;
                            case NotificationKind.Completed:
                                _downstream.OnCompleted(item.CompletedResult);
                                break;
                        }
                    }
                }

                Interlocked.Exchange(ref _drainScheduled, 0);
                if (_queue.IsEmpty || Interlocked.Exchange(ref _drainScheduled, 1) != 0)
                {
                    return;
                }
            }
        }

        public new void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) != 0) return;
            Interlocked.Exchange(ref _subscription, null)?.Dispose();
            while (_queue.TryDequeue(out _)) { }
            base.Dispose();
        }
    }

    private sealed class CallbackBridge<T> : Observer<T>, IDisposable
    {
        private readonly Action<T> _onNext;
        private readonly Action<Exception>? _onErrorResume;
        private readonly Action<Result>? _onCompleted;
        private readonly ReactiveScheduler _scheduler;
        private readonly ConcurrentQueue<QueuedNotification<T>> _pending = new();
        private readonly Action _drainAction;
        private IDisposable? _subscription;
        private int _drainScheduled;
        private int _disposed;

        public CallbackBridge(
            Action<T> onNext,
            Action<Exception>? onErrorResume,
            Action<Result>? onCompleted,
            ReactiveScheduler scheduler)
        {
            _onNext = onNext;
            _onErrorResume = onErrorResume;
            _onCompleted = onCompleted;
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

        protected override void OnNextCore(T value)
        {
            if (Volatile.Read(ref _disposed) != 0) return;

            if (_scheduler.CheckAccess()
                && _scheduler.IsFlushing
                && _pending.IsEmpty
                && Volatile.Read(ref _drainScheduled) == 0)
            {
                using (_scheduler.EnterScope())
                {
                    _onNext(value);
                }
                return;
            }

            Enqueue(QueuedNotification<T>.Next(value));
        }

        protected override void OnErrorResumeCore(Exception error)
        {
            if (Volatile.Read(ref _disposed) != 0) return;
            if (_onErrorResume is null)
            {
                ObservableSystem.GetUnhandledExceptionHandler().Invoke(error);
                return;
            }
            Enqueue(QueuedNotification<T>.ErrorResume(error));
        }

        protected override void OnCompletedCore(Result result)
        {
            if (Volatile.Read(ref _disposed) != 0) return;
            if (_onCompleted is null)
            {
                if (result.IsFailure && result.Exception is not null)
                {
                    ObservableSystem.GetUnhandledExceptionHandler().Invoke(result.Exception);
                }
                return;
            }
            Enqueue(QueuedNotification<T>.Completed(result));
        }

        private void Enqueue(in QueuedNotification<T> item)
        {
            _pending.Enqueue(item);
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
                    while (_pending.TryDequeue(out _)) { }
                    Interlocked.Exchange(ref _drainScheduled, 0);
                    return;
                }

                while (_pending.TryDequeue(out var item))
                {
                    if (Volatile.Read(ref _disposed) != 0)
                    {
                        while (_pending.TryDequeue(out _)) { }
                        Interlocked.Exchange(ref _drainScheduled, 0);
                        return;
                    }
                    using (_scheduler.EnterScope())
                    {
                        switch (item.Kind)
                        {
                            case NotificationKind.Next:
                                _onNext(item.Value);
                                break;
                            case NotificationKind.ErrorResume:
                                _onErrorResume?.Invoke(item.Error!);
                                break;
                            case NotificationKind.Completed:
                                _onCompleted?.Invoke(item.CompletedResult);
                                break;
                        }
                    }
                }

                Interlocked.Exchange(ref _drainScheduled, 0);
                if (_pending.IsEmpty || Interlocked.Exchange(ref _drainScheduled, 1) != 0)
                {
                    return;
                }
            }
        }

        public new void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) != 0) return;
            Interlocked.Exchange(ref _subscription, null)?.Dispose();
            while (_pending.TryDequeue(out _)) { }
            base.Dispose();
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
