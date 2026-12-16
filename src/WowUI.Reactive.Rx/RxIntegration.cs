using System.Reactive.Concurrency;
using System.Reactive.Disposables;
using WowUI.Core;

namespace WowUI.Reactive.Rx;

/// <summary>
/// AOT-friendly Rx.NET <see cref="IScheduler"/> marshalling work onto a per-window WowUI
/// <see cref="ReactiveScheduler"/> with a pluggable <see cref="System.TimeProvider"/> for
/// deterministic testing and platform-appropriate timing.
/// </summary>
/// <remarks>
/// <para>
/// <c>WowUI.Reactive.Rx</c> is WowUI's <b>official compatibility package</b> for existing
/// <c>System.Reactive</c> (Rx.NET) and ReactiveUI codebases (confirmed decision D-02).
/// It remains fully supported with zero compiler warnings and clean per-window scheduler scoping.
/// </para>
/// <para>
/// For greenfield WowUI applications targeting Native AOT or single-threaded WebAssembly,
/// prefer <c>WowUI.Reactive.R3</c> as the primary zero-allocation reactive stream adapter.
/// </para>
/// </remarks>
public sealed class WowUiRxFrameScheduler : LocalScheduler, ISchedulerPeriodic
{
    private readonly ReactiveScheduler _scheduler;
    private readonly TimeProvider _timeProvider;

    /// <summary>
    /// Creates an Rx.NET frame scheduler bound to <paramref name="scheduler"/> (or the ambient
    /// <see cref="ReactiveScheduler.Current"/>) and timed by <paramref name="timeProvider"/>
    /// (or <see cref="System.TimeProvider.System"/>).
    /// </summary>
    public WowUiRxFrameScheduler(ReactiveScheduler? scheduler = null, TimeProvider? timeProvider = null)
    {
        _scheduler = scheduler ?? ReactiveScheduler.Current;
        _timeProvider = timeProvider ?? TimeProvider.System;
    }

    /// <summary>The WowUI reactive scheduler onto which scheduled work is marshalled.</summary>
    public ReactiveScheduler ReactiveScheduler => _scheduler;

    /// <summary>The time source backing <see cref="Now"/> and delayed timers.</summary>
    public TimeProvider TimeProvider => _timeProvider;

    /// <inheritdoc />
    public override DateTimeOffset Now => _timeProvider.GetUtcNow();

    /// <inheritdoc />
    public override IStopwatch StartStopwatch() => new TimeProviderStopwatch(_timeProvider);

    /// <inheritdoc />
    public IDisposable SchedulePeriodic<TState>(TState state, TimeSpan period, Func<TState, TState> action)
    {
        ArgumentNullException.ThrowIfNull(action);
        ArgumentOutOfRangeException.ThrowIfLessThan(period, TimeSpan.Zero);

        var workItem = new PeriodicWorkItem<TState>(this, state, action);
        workItem.Start(period);
        return workItem;
    }

    /// <inheritdoc />
    public override IDisposable Schedule<TState>(TState state, TimeSpan dueTime, Func<IScheduler, TState, IDisposable> action)
    {
        ArgumentNullException.ThrowIfNull(action);

        if (dueTime <= TimeSpan.Zero)
        {
            var d = new SingleAssignmentDisposable();
            _scheduler.PostToFrame(() =>
            {
                if (d.IsDisposed) return;
                using (_scheduler.EnterScope())
                {
                    d.Disposable = action(this, state);
                }
            });
            return d;
        }

        var workItem = new TimerWorkItem<TState>(this, state, action);
        workItem.Start(dueTime);
        return workItem;
    }

    private sealed class TimerWorkItem<TState> : IDisposable
    {
        private readonly WowUiRxFrameScheduler _owner;
        private readonly TState _state;
        private readonly Func<IScheduler, TState, IDisposable> _action;
        private readonly SingleAssignmentDisposable _inner = new();
        private ITimer? _timer;
        private int _disposed;

        public TimerWorkItem(WowUiRxFrameScheduler owner, TState state, Func<IScheduler, TState, IDisposable> action)
        {
            _owner = owner;
            _state = state;
            _action = action;
        }

        public void Start(TimeSpan dueTime)
        {
            // Create paused first so _timer is always assigned before the callback can fire.
            var timer = _owner._timeProvider.CreateTimer(
                static s => ((TimerWorkItem<TState>)s!).OnTimer(),
                this,
                Timeout.InfiniteTimeSpan,
                Timeout.InfiniteTimeSpan);

            if (Interlocked.CompareExchange(ref _timer, timer, null) is not null || Volatile.Read(ref _disposed) != 0)
            {
                Interlocked.Exchange(ref _timer, null)?.Dispose();
                timer.Dispose();
                return;
            }

            try
            {
                timer.Change(dueTime, Timeout.InfiniteTimeSpan);
            }
            catch (ObjectDisposedException)
            {
                // Disposed concurrently on another thread.
            }
        }

        private void OnTimer()
        {
            DisposeTimer();
            if (Volatile.Read(ref _disposed) != 0) return;
            _owner._scheduler.PostToFrame(ExecuteOnOwnerThread);
        }

        private void ExecuteOnOwnerThread()
        {
            if (Volatile.Read(ref _disposed) != 0) return;
            using (_owner._scheduler.EnterScope())
            {
                _inner.Disposable = _action(_owner, _state);
            }
        }

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) != 0) return;
            DisposeTimer();
            _inner.Dispose();
        }

        private void DisposeTimer()
        {
            Interlocked.Exchange(ref _timer, null)?.Dispose();
        }
    }

    private sealed class PeriodicWorkItem<TState>(
        WowUiRxFrameScheduler owner,
        TState initialState,
        Func<TState, TState> action) : IDisposable
    {
        private TState _state = initialState;
        private ITimer? _timer;
        private int _disposed;

        public void Start(TimeSpan period)
        {
            var effectivePeriod = period == TimeSpan.Zero ? TimeSpan.FromTicks(1) : period;
            var timer = owner._timeProvider.CreateTimer(
                static s => ((PeriodicWorkItem<TState>)s!).OnTimer(),
                this,
                Timeout.InfiniteTimeSpan,
                Timeout.InfiniteTimeSpan);

            if (Interlocked.CompareExchange(ref _timer, timer, null) is not null || Volatile.Read(ref _disposed) != 0)
            {
                Interlocked.Exchange(ref _timer, null)?.Dispose();
                timer.Dispose();
                return;
            }

            try
            {
                timer.Change(effectivePeriod, effectivePeriod);
            }
            catch (ObjectDisposedException)
            {
                // Disposed concurrently on another thread.
            }
        }

        private void OnTimer()
        {
            if (Volatile.Read(ref _disposed) != 0) return;
            owner._scheduler.PostToFrame(ExecuteTick);
        }

        private void ExecuteTick()
        {
            if (Volatile.Read(ref _disposed) != 0) return;
            using (owner._scheduler.EnterScope())
            {
                _state = action(_state);
            }
        }

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) != 0) return;
            Interlocked.Exchange(ref _timer, null)?.Dispose();
        }
    }

    private sealed class TimeProviderStopwatch(TimeProvider timeProvider) : IStopwatch
    {
        private readonly long _startTimestamp = timeProvider.GetTimestamp();

        public TimeSpan Elapsed => timeProvider.GetElapsedTime(_startTimestamp);
    }
}

/// <summary>
/// Compatibility extensions bridging Rx.NET (<c>System.Reactive</c>) <see cref="IObservable{T}"/>
/// streams into WowUI reactive signals.
/// </summary>
/// <remarks>
/// Part of <c>WowUI.Reactive.Rx</c>, WowUI's official compatibility package for existing Rx.NET / ReactiveUI
/// codebases (confirmed decision D-02). Remains fully supported with zero compiler warnings; new Native AOT
/// and WebAssembly applications should prefer <c>WowUI.Reactive.R3</c>.
/// </remarks>
public static class RxSignalExtensions
{
    /// <summary>
    /// Subscribes to <paramref name="source"/>, marshals emitted values onto <paramref name="scheduler"/>
    /// (or the ambient <see cref="ReactiveScheduler.Current"/>), and registers automatic unsubscription
    /// in <paramref name="disposables"/> so component unmount releases the subscription and drops queued writes.
    /// </summary>
    /// <typeparam name="T">The element type emitted by <paramref name="source"/>.</typeparam>
    /// <param name="source">The upstream Rx.NET observable stream.</param>
    /// <param name="initialValue">The initial value stored in the returned signal before the first emission.</param>
    /// <param name="disposables">The component or scope <see cref="DisposableBag"/> that owns unsubscription.</param>
    /// <param name="scheduler">Optional owning <see cref="ReactiveScheduler"/>; defaults to <see cref="ReactiveScheduler.Current"/>.</param>
    /// <returns>A read-only reactive signal updated on the owning UI scheduler thread.</returns>
    public static IReadOnlySignal<T> ToSignal<T>(
        this IObservable<T> source,
        T initialValue,
        ref DisposableBag disposables,
        ReactiveScheduler? scheduler = null)
    {
        ArgumentNullException.ThrowIfNull(source);

        var targetScheduler = scheduler ?? ReactiveScheduler.Current;
        var signal = new Signal<T>(initialValue, targetScheduler);
        var observer = new SignalObserver<T>(signal, targetScheduler);

        IDisposable subscription;
        try
        {
            subscription = source.Subscribe(observer);
        }
        catch
        {
            observer.Dispose();
            throw;
        }

        observer.AttachSubscription(subscription);
        disposables.Add(observer);
        return signal;
    }

    private sealed class SignalObserver<T>(Signal<T> signal, ReactiveScheduler scheduler) : IObserver<T>, IDisposable
    {
        private IDisposable? _subscription;
        private int _disposed;

        public void AttachSubscription(IDisposable subscription)
        {
            _subscription = subscription;
            if (Volatile.Read(ref _disposed) != 0)
            {
                Interlocked.Exchange(ref _subscription, null)?.Dispose();
            }
        }

        public void OnCompleted() { }

        public void OnError(Exception error) { }

        public void OnNext(T value)
        {
            if (Volatile.Read(ref _disposed) != 0) return;

            if (scheduler.CheckAccess() && scheduler.IsFlushing)
            {
                signal.Value = value;
                return;
            }

            scheduler.PostToFrame(() =>
            {
                if (Volatile.Read(ref _disposed) == 0)
                {
                    signal.Value = value;
                }
            });
        }

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) != 0) return;
            Interlocked.Exchange(ref _subscription, null)?.Dispose();
        }
    }
}
