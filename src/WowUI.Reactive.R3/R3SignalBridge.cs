using R3;
using WowUI.Core;

namespace WowUI.Reactive.R3;

/// <summary>
/// Reactive state snapshot of an R3 <see cref="Observable{T}"/> exposing value, emission count,
/// completion flag, and captured <c>OnErrorResume</c> / failure exceptions as fine-grained WowUI signals.
/// </summary>
public sealed class R3StreamState<T> : IDisposable
{
    private readonly Signal<T> _value;
    private readonly Signal<bool> _hasValue;
    private readonly Signal<bool> _isCompleted;
    private readonly Signal<bool> _isFaulted;
    private readonly Signal<Exception?> _lastError;
    private readonly Signal<long> _emissionCount;
    private readonly ReactiveScheduler _scheduler;
    private IDisposable? _subscription;
    private int _disposed;

    internal R3StreamState(Observable<T> source, T initialValue, ReactiveScheduler scheduler)
    {
        _scheduler = scheduler;
        _value = new Signal<T>(initialValue, scheduler);
        _hasValue = new Signal<bool>(false, scheduler);
        _isCompleted = new Signal<bool>(false, scheduler);
        _isFaulted = new Signal<bool>(false, scheduler);
        _lastError = new Signal<Exception?>(null, scheduler);
        _emissionCount = new Signal<long>(0L, scheduler);

        var bag = new WowUI.Core.DisposableBag();
        source.SubscribeWith(
            onNext: v =>
            {
                if (Volatile.Read(ref _disposed) != 0) return;
                _scheduler.Batch(() =>
                {
                    _value.Value = v;
                    _hasValue.Value = true;
                    _emissionCount.Value = _emissionCount.Peek() + 1L;
                });
            },
            onErrorResume: ex =>
            {
                if (Volatile.Read(ref _disposed) != 0) return;
                _lastError.Value = ex;
            },
            onCompleted: result =>
            {
                if (Volatile.Read(ref _disposed) != 0) return;
                _scheduler.Batch(() =>
                {
                    _isCompleted.Value = true;
                    if (result.IsFailure)
                    {
                        _isFaulted.Value = true;
                        _lastError.Value = result.Exception;
                    }
                });
            },
            ref bag,
            scheduler);

        _subscription = new ActionDisposable(bag.Dispose);
    }

    /// <summary>Latest emitted value (or the supplied initial value prior to first emission).</summary>
    public IReadOnlySignal<T> Value => _value;

    /// <summary>True once at least one item has been emitted by the upstream observable.</summary>
    public IReadOnlySignal<bool> HasValue => _hasValue;

    /// <summary>True once the upstream observable has completed (successfully or with failure).</summary>
    public IReadOnlySignal<bool> IsCompleted => _isCompleted;

    /// <summary>True when the upstream observable terminated with a failure <see cref="Result"/>.</summary>
    public IReadOnlySignal<bool> IsFaulted => _isFaulted;

    /// <summary>Most recent exception reported via <c>OnErrorResume</c> or terminal failure <see cref="Result"/>.</summary>
    public IReadOnlySignal<Exception?> LastError => _lastError;

    /// <summary>Total number of <c>OnNext</c> values observed so far.</summary>
    public IReadOnlySignal<long> EmissionCount => _emissionCount;

    /// <summary>Clears <see cref="LastError"/> on the owning UI scheduler.</summary>
    public void ClearError()
    {
        if (Volatile.Read(ref _disposed) != 0) return;
        if (_scheduler.CheckAccess())
        {
            _lastError.Value = null;
        }
        else
        {
            _scheduler.PostToFrame(() =>
            {
                if (Volatile.Read(ref _disposed) == 0) _lastError.Value = null;
            });
        }
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0) return;
        Interlocked.Exchange(ref _subscription, null)?.Dispose();
    }
}

/// <summary>
/// Bidirectional bridges between WowUI fine-grained signals (<see cref="Signal{T}"/>, <see cref="Computed{T}"/>,
/// <see cref="IReadOnlySignal{T}"/>) and R3 primitives (<see cref="Observable{T}"/>, <see cref="ReactiveProperty{T}"/>,
/// <see cref="ReadOnlyReactiveProperty{T}"/>, and <see cref="R3StreamState{T}"/>).
/// </summary>
public static class R3SignalBridgeExtensions
{
    /// <summary>
    /// Exposes a WowUI <see cref="Signal{T}"/> as a cold R3 <see cref="Observable{T}"/> driven by a
    /// fine-grained <see cref="ReactiveEffect"/> on <see cref="Signal{T}.Scheduler"/>.
    /// </summary>
    public static Observable<T> ToObservable<T>(this Signal<T> signal, bool emitInitialValue = true)
    {
        ArgumentNullException.ThrowIfNull(signal);
        return new SignalObservable<T>(signal, signal.Scheduler, emitInitialValue);
    }

    /// <summary>
    /// Exposes a WowUI <see cref="Computed{T}"/> as a cold R3 <see cref="Observable{T}"/> driven by a
    /// fine-grained <see cref="ReactiveEffect"/> on <see cref="Computed{T}.Scheduler"/>.
    /// </summary>
    public static Observable<T> ToObservable<T>(this Computed<T> computed, bool emitInitialValue = true)
    {
        ArgumentNullException.ThrowIfNull(computed);
        return new SignalObservable<T>(computed, computed.Scheduler, emitInitialValue);
    }

    /// <summary>
    /// Exposes any WowUI <see cref="IReadOnlySignal{T}"/> as a cold R3 <see cref="Observable{T}"/> bound to
    /// its owning <see cref="ReactiveScheduler"/> (automatically inferred for <see cref="Signal{T}"/> and
    /// <see cref="Computed{T}"/>, or <see cref="ReactiveScheduler.Current"/> otherwise).
    /// </summary>
    public static Observable<T> ToObservable<T>(
        this IReadOnlySignal<T> signal,
        bool emitInitialValue = true,
        ReactiveScheduler? scheduler = null)
    {
        ArgumentNullException.ThrowIfNull(signal);
        var targetScheduler = scheduler ?? ResolveScheduler(signal);
        return new SignalObservable<T>(signal, targetScheduler, emitInitialValue);
    }

    /// <summary>
    /// Projects a WowUI <see cref="IReadOnlySignal{T}"/> into an R3 <see cref="ReadOnlyReactiveProperty{T}"/>
    /// whose lifetime is managed by <paramref name="disposables"/>.
    /// </summary>
    public static ReadOnlyReactiveProperty<T> ToReadOnlyReactiveProperty<T>(
        this IReadOnlySignal<T> signal,
        ref WowUI.Core.DisposableBag disposables,
        ReactiveScheduler? scheduler = null)
    {
        ArgumentNullException.ThrowIfNull(signal);
        var targetScheduler = scheduler ?? ResolveScheduler(signal);
        var initial = ReactiveScheduler.RunUntracked(() => signal.Value);
        var prop = new ReactiveProperty<T>(initial);
        var effect = new ReactiveEffect(() =>
        {
            if (!prop.IsDisposed)
            {
                prop.Value = signal.Value;
            }
        }, targetScheduler);
        disposables.Add(effect);
        disposables.Add(prop);
        return prop;
    }

    /// <summary>
    /// Projects a WowUI <see cref="IReadOnlySignal{T}"/> into an R3 <see cref="ReadOnlyReactiveProperty{T}"/>
    /// automatically disposed when <paramref name="owner"/> unmounts or disposes.
    /// </summary>
    public static ReadOnlyReactiveProperty<T> ToReadOnlyReactiveProperty<T>(
        this IReadOnlySignal<T> signal,
        WowComponent owner,
        ReactiveScheduler? scheduler = null)
    {
        ArgumentNullException.ThrowIfNull(owner);
        var bag = new WowUI.Core.DisposableBag();
        var rp = signal.ToReadOnlyReactiveProperty(ref bag, scheduler);
        owner.AddDisposable(new ActionDisposable(bag.Dispose));
        return rp;
    }

    /// <summary>
    /// Bridges an R3 <see cref="ReadOnlyReactiveProperty{T}"/> (including <see cref="ReactiveProperty{T}"/> and
    /// <see cref="BindableReactiveProperty{T}"/>) into a read-only WowUI signal automatically seeded with
    /// <see cref="ReadOnlyReactiveProperty{T}.CurrentValue"/>.
    /// </summary>
    public static IReadOnlySignal<T> ToSignal<T>(
        this ReadOnlyReactiveProperty<T> property,
        ref WowUI.Core.DisposableBag disposables,
        ReactiveScheduler? scheduler = null)
    {
        ArgumentNullException.ThrowIfNull(property);
        var current = property.CurrentValue;
        return property.Skip(1).ToSignal(current, ref disposables, scheduler);
    }

    /// <summary>
    /// Bridges an R3 <see cref="ReadOnlyReactiveProperty{T}"/> into a read-only WowUI signal seeded with
    /// <see cref="ReadOnlyReactiveProperty{T}.CurrentValue"/> and bound to <paramref name="owner"/>'s lifetime.
    /// </summary>
    public static IReadOnlySignal<T> ToSignal<T>(
        this ReadOnlyReactiveProperty<T> property,
        WowComponent owner,
        ReactiveScheduler? scheduler = null)
    {
        ArgumentNullException.ThrowIfNull(property);
        ArgumentNullException.ThrowIfNull(owner);
        var current = property.CurrentValue;
        return property.Skip(1).ToSignal(current, owner, scheduler);
    }

    /// <summary>
    /// Component ergonomic helper bridging an R3 <see cref="ReadOnlyReactiveProperty{T}"/> into a read-only signal
    /// automatically unsubscribed on unmount.
    /// </summary>
    public static IReadOnlySignal<T> UseReactiveProperty<T>(
        this WowComponent component,
        ReadOnlyReactiveProperty<T> property,
        ReactiveScheduler? scheduler = null)
        => property.ToSignal(component, scheduler);

    /// <summary>
    /// Establishes a loop-safe, thread-marshalled two-way binding between an R3 <see cref="ReactiveProperty{T}"/>
    /// and an existing WowUI <see cref="Signal{T}"/>, disposed automatically with <paramref name="disposables"/>.
    /// </summary>
    public static Signal<T> BindTwoWay<T>(
        this ReactiveProperty<T> property,
        Signal<T> signal,
        ref WowUI.Core.DisposableBag disposables)
    {
        ArgumentNullException.ThrowIfNull(property);
        ArgumentNullException.ThrowIfNull(signal);

        var binding = new TwoWayReactivePropertyBinding<T>(property, signal);
        disposables.Add(binding);
        return signal;
    }

    /// <summary>
    /// Establishes a loop-safe, thread-marshalled two-way binding between an R3 <see cref="ReactiveProperty{T}"/>
    /// and an existing WowUI <see cref="Signal{T}"/>, disposed automatically with <paramref name="owner"/>.
    /// </summary>
    public static Signal<T> BindTwoWay<T>(
        this ReactiveProperty<T> property,
        Signal<T> signal,
        WowComponent owner)
    {
        ArgumentNullException.ThrowIfNull(property);
        ArgumentNullException.ThrowIfNull(signal);
        ArgumentNullException.ThrowIfNull(owner);

        var binding = new TwoWayReactivePropertyBinding<T>(property, signal);
        owner.AddDisposable(binding);
        return signal;
    }

    /// <summary>
    /// Creates a new writable WowUI <see cref="Signal{T}"/> seeded with <see cref="ReadOnlyReactiveProperty{T}.CurrentValue"/>
    /// and two-way synchronized with <paramref name="property"/> until <paramref name="disposables"/> is disposed.
    /// </summary>
    public static Signal<T> ToTwoWaySignal<T>(
        this ReactiveProperty<T> property,
        ref WowUI.Core.DisposableBag disposables,
        ReactiveScheduler? scheduler = null)
    {
        ArgumentNullException.ThrowIfNull(property);
        var targetScheduler = scheduler ?? ReactiveScheduler.Current;
        var signal = new Signal<T>(property.CurrentValue, targetScheduler);
        return property.BindTwoWay(signal, ref disposables);
    }

    /// <summary>
    /// Creates a new writable WowUI <see cref="Signal{T}"/> seeded with <see cref="ReadOnlyReactiveProperty{T}.CurrentValue"/>
    /// and two-way synchronized with <paramref name="property"/> until <paramref name="owner"/> unmounts.
    /// </summary>
    public static Signal<T> ToTwoWaySignal<T>(
        this ReactiveProperty<T> property,
        WowComponent owner,
        ReactiveScheduler? scheduler = null)
    {
        ArgumentNullException.ThrowIfNull(property);
        ArgumentNullException.ThrowIfNull(owner);
        var targetScheduler = scheduler ?? ReactiveScheduler.Current;
        var signal = new Signal<T>(property.CurrentValue, targetScheduler);
        return property.BindTwoWay(signal, owner);
    }

    /// <summary>
    /// Component ergonomic helper creating a two-way <see cref="Signal{T}"/> synchronized with <paramref name="property"/>
    /// and automatically disposed on unmount.
    /// </summary>
    public static Signal<T> UseTwoWayReactiveProperty<T>(
        this WowComponent component,
        ReactiveProperty<T> property,
        ReactiveScheduler? scheduler = null)
        => property.ToTwoWaySignal(component, scheduler);

    /// <summary>
    /// Subscribes to <paramref name="source"/> and tracks its full value, emission count, error, and completion state
    /// as fine-grained WowUI signals disposed with <paramref name="disposables"/>.
    /// </summary>
    public static R3StreamState<T> ToStreamState<T>(
        this Observable<T> source,
        T initialValue,
        ref WowUI.Core.DisposableBag disposables,
        ReactiveScheduler? scheduler = null)
    {
        ArgumentNullException.ThrowIfNull(source);
        var targetScheduler = scheduler ?? ReactiveScheduler.Current;
        var state = new R3StreamState<T>(source, initialValue, targetScheduler);
        disposables.Add(state);
        return state;
    }

    /// <summary>
    /// Subscribes to <paramref name="source"/> and tracks its full value, emission count, error, and completion state
    /// as fine-grained WowUI signals bound to <paramref name="owner"/>'s component lifetime.
    /// </summary>
    public static R3StreamState<T> ToStreamState<T>(
        this Observable<T> source,
        T initialValue,
        WowComponent owner,
        ReactiveScheduler? scheduler = null)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(owner);
        var targetScheduler = scheduler ?? ReactiveScheduler.Current;
        var state = new R3StreamState<T>(source, initialValue, targetScheduler);
        owner.AddDisposable(state);
        return state;
    }

    /// <summary>Component ergonomic helper creating an <see cref="R3StreamState{T}"/> automatically disposed on unmount.</summary>
    public static R3StreamState<T> UseStreamState<T>(
        this WowComponent component,
        Observable<T> source,
        T initialValue,
        ReactiveScheduler? scheduler = null)
        => source.ToStreamState(initialValue, component, scheduler);

    internal static ReactiveScheduler ResolveScheduler<T>(IReadOnlySignal<T> signal) => signal switch
    {
        Signal<T> s => s.Scheduler,
        Computed<T> c => c.Scheduler,
        _ => ReactiveScheduler.Current
    };

    private sealed class SignalObservable<T>(
        IReadOnlySignal<T> signal,
        ReactiveScheduler scheduler,
        bool emitInitialValue) : Observable<T>
    {
        protected override IDisposable SubscribeCore(Observer<T> observer)
        {
            var sub = new SignalSubscription(signal, scheduler, emitInitialValue, observer);
            sub.Start();
            return sub;
        }

        private sealed class SignalSubscription(
            IReadOnlySignal<T> signal,
            ReactiveScheduler scheduler,
            bool emitInitialValue,
            Observer<T> observer) : IDisposable
        {
            private ReactiveEffect? _effect;
            private bool _initialized;
            private int _disposed;

            public void Start()
            {
                if (scheduler.CheckAccess())
                {
                    AttachEffect();
                }
                else
                {
                    scheduler.PostToFrame(AttachEffect);
                }
            }

            private void AttachEffect()
            {
                if (Volatile.Read(ref _disposed) != 0) return;
                _effect = new ReactiveEffect(() =>
                {
                    var value = signal.Value;
                    if (Volatile.Read(ref _disposed) != 0) return;
                    if (!_initialized)
                    {
                        _initialized = true;
                        if (!emitInitialValue) return;
                    }
                    observer.OnNext(value);
                }, scheduler);
            }

            public void Dispose()
            {
                if (Interlocked.Exchange(ref _disposed, 1) != 0) return;
                var effect = Interlocked.Exchange(ref _effect, null);
                if (effect is null) return;
                if (scheduler.CheckAccess())
                {
                    effect.Dispose();
                }
                else
                {
                    scheduler.PostToFrame(effect.Dispose);
                }
            }
        }
    }

    private sealed class TwoWayReactivePropertyBinding<T> : IDisposable
    {
        private readonly ReactiveProperty<T> _property;
        private readonly Signal<T> _signal;
        private readonly ReactiveScheduler _scheduler;
        private readonly ActionDisposable _fromProperty;
        private readonly ReactiveEffect _fromSignal;
        private long _lastMirroredSignalVersion = -1;
        private bool _syncingFromSignal;
        private int _disposed;

        public TwoWayReactivePropertyBinding(ReactiveProperty<T> property, Signal<T> signal)
        {
            _property = property;
            _signal = signal;
            _scheduler = signal.Scheduler;

            // Sync initial value from R3 ReactiveProperty into Signal on owner thread.
            if (_scheduler.CheckAccess())
            {
                _signal.Value = property.CurrentValue;
                _lastMirroredSignalVersion = _signal.Version;
            }

            // R3 ReactiveProperty -> WowUI Signal (Skip(1) avoids queuing a redundant initial CurrentValue
            // replay that could race with an immediate UI write before the first FlushFrame).
            var bag = new WowUI.Core.DisposableBag();
            property.Skip(1).SubscribeWith(value =>
            {
                if (Volatile.Read(ref _disposed) != 0 || _syncingFromSignal) return;
                if (EqualityComparer<T>.Default.Equals(_signal.Peek(), value))
                {
                    _lastMirroredSignalVersion = _signal.Version;
                    return;
                }
                _signal.Value = value;
                _lastMirroredSignalVersion = _signal.Version;
            }, ref bag, _scheduler);
            _fromProperty = new ActionDisposable(bag.Dispose);

            // WowUI Signal -> R3 ReactiveProperty (UI thread reactive effect with version-based echo guard).
            _fromSignal = new ReactiveEffect(() =>
            {
                var value = _signal.Value;
                if (Volatile.Read(ref _disposed) != 0 || _property.IsDisposed) return;
                if (_signal.Version == _lastMirroredSignalVersion) return;
                if (EqualityComparer<T>.Default.Equals(_property.CurrentValue, value)) return;
                _syncingFromSignal = true;
                try
                {
                    _property.Value = value;
                }
                finally
                {
                    _syncingFromSignal = false;
                }
            }, _scheduler);
        }

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) != 0) return;
            _fromProperty.Dispose();
            if (_scheduler.CheckAccess())
            {
                _fromSignal.Dispose();
            }
            else
            {
                _scheduler.PostToFrame(_fromSignal.Dispose);
            }
        }
    }
}
