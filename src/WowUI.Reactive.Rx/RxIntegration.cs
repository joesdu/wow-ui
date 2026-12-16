using System.Reactive.Concurrency;
using System.Reactive.Disposables;
using WowUI.Core;

namespace WowUI.Reactive.Rx;

/// <summary>
/// AOT-safe Rx.NET IScheduler marshalling work onto WowUI's per-frame ReactiveScheduler.
/// </summary>
public sealed class WowUiRxFrameScheduler : LocalScheduler
{
    private readonly ReactiveScheduler _scheduler;

    public WowUiRxFrameScheduler(ReactiveScheduler? scheduler = null)
    {
        _scheduler = scheduler ?? ReactiveScheduler.Current;
    }

    public override IDisposable Schedule<TState>(TState state, TimeSpan dueTime, Func<IScheduler, TState, IDisposable> action)
    {
        var d = new SingleAssignmentDisposable();
        if (dueTime <= TimeSpan.Zero)
        {
            _scheduler.PostToFrame(() =>
            {
                if (!d.IsDisposed) d.Disposable = action(this, state);
            });
            return d;
        }

        var timer = new Timer(_ =>
        {
            _scheduler.PostToFrame(() =>
            {
                if (!d.IsDisposed) d.Disposable = action(this, state);
            });
        }, null, dueTime, Timeout.InfiniteTimeSpan);

        return new CompositeDisposable(d, timer);
    }
}

public static class RxSignalExtensions
{
    public static IReadOnlySignal<T> ToSignal<T>(
        this IObservable<T> source,
        T initialValue,
        ref DisposableBag disposables,
        ReactiveScheduler? scheduler = null)
    {
        var targetScheduler = scheduler ?? ReactiveScheduler.Current;
        var signal = new Signal<T>(initialValue, targetScheduler);
        var sub = source.Subscribe(new SignalObserver<T>(signal, targetScheduler));
        disposables.Add(sub);
        return signal;
    }

    private sealed class SignalObserver<T>(Signal<T> signal, ReactiveScheduler scheduler) : IObserver<T>
    {
        public void OnCompleted() { }
        public void OnError(Exception error) { }
        public void OnNext(T value) => scheduler.PostToFrame(() => signal.Value = value);
    }
}
