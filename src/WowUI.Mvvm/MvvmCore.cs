using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows.Input;
using WowUI.Core;
using WowUI.Reactive;

namespace WowUI.Mvvm;

/// <summary>
/// Native AOT friendly MVVM ViewModel base class retained for backward compatibility alongside
/// <see cref="CommunityToolkit.Mvvm.ComponentModel.ObservableObject"/>.
/// </summary>
public abstract class ObservableObject : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;

    protected bool SetProperty<T>(ref T field, T value, [CallerMemberName] string? propertyName = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value)) return false;
        field = value;
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
        return true;
    }

    protected void OnPropertyChanged([CallerMemberName] string? propertyName = null)
        => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
}

/// <summary>
/// Lightweight synchronous <see cref="ICommand"/> implementation retained for backward compatibility alongside
/// <see cref="CommunityToolkit.Mvvm.Input.RelayCommand"/> and <see cref="CommunityToolkit.Mvvm.Input.AsyncRelayCommand"/>.
/// </summary>
public sealed class RelayCommand(Action execute, Func<bool>? canExecute = null) : ICommand
{
    public event EventHandler? CanExecuteChanged;
    public bool CanExecute(object? parameter) => canExecute?.Invoke() ?? true;
    public void Execute(object? parameter) => execute();
    public void NotifyCanExecuteChanged() => CanExecuteChanged?.Invoke(this, EventArgs.Empty);
}

/// <summary>
/// Zero-reflection segment descriptor for observing multi-segment <see cref="INotifyPropertyChanged"/>
/// property paths (e.g. <c>vm.Profile.Address.City</c>).
/// </summary>
/// <param name="PropertyName">Property name to observe on the current segment object.</param>
/// <param name="NextSegmentGetter">
/// Delegate returning the next object along the path when this segment is an intermediate link,
/// or <see langword="null"/> for the terminal leaf segment.
/// </param>
public readonly record struct PropertyPathStep(
    string PropertyName,
    Func<object, object?>? NextSegmentGetter = null);

/// <summary>
/// Zero-reflection compiled binding helpers bridging <see cref="INotifyPropertyChanged"/>
/// (including <c>CommunityToolkit.Mvvm</c> <c>[ObservableProperty]</c> and <c>[NotifyPropertyChangedFor]</c>)
/// directly to fine-grained UI updates and <see cref="IReadOnlySignal{T}"/> instances.
/// </summary>
public static class CompiledBinding
{
    /// <summary>
    /// Observes a single <see cref="INotifyPropertyChanged"/> property without reflection, invoking
    /// <paramref name="apply"/> immediately with the current value and marshalling subsequent changes
    /// onto <paramref name="scheduler"/> via <see cref="ReactiveScheduler.PostToFrame"/>.
    /// </summary>
    public static IDisposable BindProperty<TSource, TValue>(
        TSource source,
        string propertyName,
        Func<TSource, TValue> getter,
        Action<TValue> apply,
        ReactiveScheduler? scheduler = null)
        where TSource : INotifyPropertyChanged
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentException.ThrowIfNullOrEmpty(propertyName);
        ArgumentNullException.ThrowIfNull(getter);
        ArgumentNullException.ThrowIfNull(apply);

        var targetScheduler = scheduler ?? ReactiveScheduler.Current;
        return new SinglePropertySubscription<TSource, TValue>(
            source, propertyName, getter, apply, targetScheduler, invokeImmediately: true);
    }

    /// <summary>
    /// Observes a 2-segment <see cref="INotifyPropertyChanged"/> property path (e.g. <c>vm.Profile.DisplayName</c>)
    /// with zero reflection, automatically detaching old intermediate listeners when <paramref name="firstPropertyName"/>
    /// is replaced or becomes <see langword="null"/> and falling back to <paramref name="fallbackValue"/>.
    /// </summary>
    public static IDisposable BindPropertyPath<TSource, TMid, TValue>(
        TSource source,
        string firstPropertyName,
        Func<TSource, TMid?> firstGetter,
        string secondPropertyName,
        Func<TMid, TValue> secondGetter,
        TValue fallbackValue,
        Action<TValue> apply,
        ReactiveScheduler? scheduler = null)
        where TSource : INotifyPropertyChanged
        where TMid : class
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentException.ThrowIfNullOrEmpty(firstPropertyName);
        ArgumentNullException.ThrowIfNull(firstGetter);
        ArgumentException.ThrowIfNullOrEmpty(secondPropertyName);
        ArgumentNullException.ThrowIfNull(secondGetter);
        ArgumentNullException.ThrowIfNull(apply);

        var targetScheduler = scheduler ?? ReactiveScheduler.Current;
        var steps = new PropertyPathStep[]
        {
            new(firstPropertyName, o => firstGetter((TSource)o)),
            new(secondPropertyName)
        };

        return new PropertyPathSubscription<TSource, TValue>(
            source,
            steps,
            s =>
            {
                var mid = firstGetter(s);
                return mid is not null ? secondGetter(mid) : fallbackValue;
            },
            apply,
            targetScheduler,
            invokeImmediately: true);
    }

    /// <summary>
    /// Observes a 3-segment <see cref="INotifyPropertyChanged"/> property path (e.g. <c>vm.Workspace.Profile.DisplayName</c>)
    /// with zero reflection, automatically detaching old intermediate listeners on replacement or <see langword="null"/>.
    /// </summary>
    public static IDisposable BindPropertyPath<TSource, TMid1, TMid2, TValue>(
        TSource source,
        string firstPropertyName,
        Func<TSource, TMid1?> firstGetter,
        string secondPropertyName,
        Func<TMid1, TMid2?> secondGetter,
        string thirdPropertyName,
        Func<TMid2, TValue> thirdGetter,
        TValue fallbackValue,
        Action<TValue> apply,
        ReactiveScheduler? scheduler = null)
        where TSource : INotifyPropertyChanged
        where TMid1 : class
        where TMid2 : class
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentException.ThrowIfNullOrEmpty(firstPropertyName);
        ArgumentNullException.ThrowIfNull(firstGetter);
        ArgumentException.ThrowIfNullOrEmpty(secondPropertyName);
        ArgumentNullException.ThrowIfNull(secondGetter);
        ArgumentException.ThrowIfNullOrEmpty(thirdPropertyName);
        ArgumentNullException.ThrowIfNull(thirdGetter);
        ArgumentNullException.ThrowIfNull(apply);

        var targetScheduler = scheduler ?? ReactiveScheduler.Current;
        var steps = new PropertyPathStep[]
        {
            new(firstPropertyName, o => firstGetter((TSource)o)),
            new(secondPropertyName, o => secondGetter((TMid1)o)),
            new(thirdPropertyName)
        };

        return new PropertyPathSubscription<TSource, TValue>(
            source,
            steps,
            s =>
            {
                var mid1 = firstGetter(s);
                if (mid1 is null) return fallbackValue;
                var mid2 = secondGetter(mid1);
                return mid2 is not null ? thirdGetter(mid2) : fallbackValue;
            },
            apply,
            targetScheduler,
            invokeImmediately: true);
    }

    /// <summary>
    /// Observes an arbitrary-depth <see cref="INotifyPropertyChanged"/> property path described by
    /// <paramref name="steps"/> with zero reflection, automatically re-wiring intermediate listeners on
    /// replacement or <see langword="null"/> and marshalling value updates onto <paramref name="scheduler"/>.
    /// </summary>
    public static IDisposable BindPropertyPath<TSource, TValue>(
        TSource source,
        IReadOnlyList<PropertyPathStep> steps,
        Func<TSource, TValue> leafGetter,
        Action<TValue> apply,
        ReactiveScheduler? scheduler = null)
        where TSource : INotifyPropertyChanged
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(steps);
        ArgumentNullException.ThrowIfNull(leafGetter);
        ArgumentNullException.ThrowIfNull(apply);
        if (steps.Count == 0)
        {
            throw new ArgumentException("Property path must contain at least one step.", nameof(steps));
        }

        var copy = new PropertyPathStep[steps.Count];
        for (var i = 0; i < steps.Count; i++)
        {
            ArgumentException.ThrowIfNullOrEmpty(steps[i].PropertyName, nameof(steps));
            copy[i] = steps[i];
        }

        var targetScheduler = scheduler ?? ReactiveScheduler.Current;
        return new PropertyPathSubscription<TSource, TValue>(
            source, copy, leafGetter, apply, targetScheduler, invokeImmediately: true);
    }

    /// <summary>
    /// Bridges an <see cref="INotifyPropertyChanged"/> property into a reactive <see cref="IReadOnlySignal{T}"/>
    /// marshalled via per-window <see cref="ReactiveScheduler.PostToFrame"/>, registering automatic unsubscription
    /// in <paramref name="disposables"/> so component unmount releases the listener with zero leaks.
    /// </summary>
    public static IReadOnlySignal<TValue> ToSignal<TSource, TValue>(
        this TSource source,
        string propertyName,
        Func<TSource, TValue> getter,
        ref DisposableBag disposables,
        ReactiveScheduler? scheduler = null)
        where TSource : INotifyPropertyChanged
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentException.ThrowIfNullOrEmpty(propertyName);
        ArgumentNullException.ThrowIfNull(getter);

        var targetScheduler = scheduler ?? ReactiveScheduler.Current;
        var signal = new Signal<TValue>(getter(source), targetScheduler);
        var subscription = new SinglePropertySubscription<TSource, TValue>(
            source,
            propertyName,
            getter,
            v => signal.Value = v,
            targetScheduler,
            invokeImmediately: false);

        disposables.Add(subscription);
        return signal;
    }

    /// <summary>
    /// Bridges a 2-segment <see cref="INotifyPropertyChanged"/> property path (e.g. <c>vm.Profile.DisplayName</c>)
    /// into a reactive <see cref="IReadOnlySignal{T}"/> with automatic intermediate re-subscription, null safety,
    /// <see cref="ReactiveScheduler.PostToFrame"/> marshalling, and teardown via <paramref name="disposables"/>.
    /// </summary>
    public static IReadOnlySignal<TValue> ToSignal<TSource, TMid, TValue>(
        this TSource source,
        string firstPropertyName,
        Func<TSource, TMid?> firstGetter,
        string secondPropertyName,
        Func<TMid, TValue> secondGetter,
        TValue fallbackValue,
        ref DisposableBag disposables,
        ReactiveScheduler? scheduler = null)
        where TSource : INotifyPropertyChanged
        where TMid : class
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentException.ThrowIfNullOrEmpty(firstPropertyName);
        ArgumentNullException.ThrowIfNull(firstGetter);
        ArgumentException.ThrowIfNullOrEmpty(secondPropertyName);
        ArgumentNullException.ThrowIfNull(secondGetter);

        var targetScheduler = scheduler ?? ReactiveScheduler.Current;
        TValue ReadLeaf(TSource s)
        {
            var mid = firstGetter(s);
            return mid is not null ? secondGetter(mid) : fallbackValue;
        }

        var signal = new Signal<TValue>(ReadLeaf(source), targetScheduler);
        var steps = new PropertyPathStep[]
        {
            new(firstPropertyName, o => firstGetter((TSource)o)),
            new(secondPropertyName)
        };

        var subscription = new PropertyPathSubscription<TSource, TValue>(
            source, steps, ReadLeaf, v => signal.Value = v, targetScheduler, invokeImmediately: false);

        disposables.Add(subscription);
        return signal;
    }

    /// <summary>
    /// Bridges a 3-segment <see cref="INotifyPropertyChanged"/> property path into a reactive
    /// <see cref="IReadOnlySignal{T}"/> with automatic intermediate re-subscription and teardown via <paramref name="disposables"/>.
    /// </summary>
    public static IReadOnlySignal<TValue> ToSignal<TSource, TMid1, TMid2, TValue>(
        this TSource source,
        string firstPropertyName,
        Func<TSource, TMid1?> firstGetter,
        string secondPropertyName,
        Func<TMid1, TMid2?> secondGetter,
        string thirdPropertyName,
        Func<TMid2, TValue> thirdGetter,
        TValue fallbackValue,
        ref DisposableBag disposables,
        ReactiveScheduler? scheduler = null)
        where TSource : INotifyPropertyChanged
        where TMid1 : class
        where TMid2 : class
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentException.ThrowIfNullOrEmpty(firstPropertyName);
        ArgumentNullException.ThrowIfNull(firstGetter);
        ArgumentException.ThrowIfNullOrEmpty(secondPropertyName);
        ArgumentNullException.ThrowIfNull(secondGetter);
        ArgumentException.ThrowIfNullOrEmpty(thirdPropertyName);
        ArgumentNullException.ThrowIfNull(thirdGetter);

        var targetScheduler = scheduler ?? ReactiveScheduler.Current;
        TValue ReadLeaf(TSource s)
        {
            var mid1 = firstGetter(s);
            if (mid1 is null) return fallbackValue;
            var mid2 = secondGetter(mid1);
            return mid2 is not null ? thirdGetter(mid2) : fallbackValue;
        }

        var signal = new Signal<TValue>(ReadLeaf(source), targetScheduler);
        var steps = new PropertyPathStep[]
        {
            new(firstPropertyName, o => firstGetter((TSource)o)),
            new(secondPropertyName, o => secondGetter((TMid1)o)),
            new(thirdPropertyName)
        };

        var subscription = new PropertyPathSubscription<TSource, TValue>(
            source, steps, ReadLeaf, v => signal.Value = v, targetScheduler, invokeImmediately: false);

        disposables.Add(subscription);
        return signal;
    }

    /// <summary>
    /// Bridges an arbitrary-depth <see cref="INotifyPropertyChanged"/> property path into a reactive
    /// <see cref="IReadOnlySignal{T}"/> marshalled onto <paramref name="scheduler"/> and disposed via <paramref name="disposables"/>.
    /// </summary>
    public static IReadOnlySignal<TValue> ToSignal<TSource, TValue>(
        this TSource source,
        IReadOnlyList<PropertyPathStep> steps,
        Func<TSource, TValue> leafGetter,
        ref DisposableBag disposables,
        ReactiveScheduler? scheduler = null)
        where TSource : INotifyPropertyChanged
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(steps);
        ArgumentNullException.ThrowIfNull(leafGetter);
        if (steps.Count == 0)
        {
            throw new ArgumentException("Property path must contain at least one step.", nameof(steps));
        }

        var copy = new PropertyPathStep[steps.Count];
        for (var i = 0; i < steps.Count; i++)
        {
            ArgumentException.ThrowIfNullOrEmpty(steps[i].PropertyName, nameof(steps));
            copy[i] = steps[i];
        }

        var targetScheduler = scheduler ?? ReactiveScheduler.Current;
        var signal = new Signal<TValue>(leafGetter(source), targetScheduler);
        var subscription = new PropertyPathSubscription<TSource, TValue>(
            source, copy, leafGetter, v => signal.Value = v, targetScheduler, invokeImmediately: false);

        disposables.Add(subscription);
        return signal;
    }

    private sealed class SinglePropertySubscription<TSource, TValue> : IDisposable
        where TSource : INotifyPropertyChanged
    {
        private readonly TSource _source;
        private readonly string _propertyName;
        private readonly Func<TSource, TValue> _getter;
        private readonly Action<TValue> _apply;
        private readonly ReactiveScheduler _scheduler;
        private readonly Action _syncAction;
        private int _syncQueued;
        private int _disposed;

        public SinglePropertySubscription(
            TSource source,
            string propertyName,
            Func<TSource, TValue> getter,
            Action<TValue> apply,
            ReactiveScheduler scheduler,
            bool invokeImmediately)
        {
            _source = source;
            _propertyName = propertyName;
            _getter = getter;
            _apply = apply;
            _scheduler = scheduler;
            _syncAction = SyncOnUiThread;

            if (invokeImmediately)
            {
                _apply(_getter(_source));
            }

            _source.PropertyChanged += OnPropertyChanged;
        }

        private void OnPropertyChanged(object? sender, PropertyChangedEventArgs e)
        {
            if (Volatile.Read(ref _disposed) != 0) return;
            if (!string.IsNullOrEmpty(e.PropertyName) &&
                !string.Equals(e.PropertyName, _propertyName, StringComparison.Ordinal))
            {
                return;
            }

            if (_scheduler.CheckAccess() && _scheduler.IsFlushing)
            {
                _apply(_getter(_source));
                return;
            }

            if (Interlocked.Exchange(ref _syncQueued, 1) == 0)
            {
                _scheduler.PostToFrame(_syncAction);
            }
        }

        private void SyncOnUiThread()
        {
            Interlocked.Exchange(ref _syncQueued, 0);
            if (Volatile.Read(ref _disposed) != 0) return;
            _apply(_getter(_source));
        }

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) != 0) return;
            _source.PropertyChanged -= OnPropertyChanged;
        }
    }

    private sealed class PropertyPathSubscription<TSource, TValue> : IDisposable
        where TSource : INotifyPropertyChanged
    {
        private readonly TSource _source;
        private readonly PropertyPathStep[] _steps;
        private readonly object?[] _activeTargets;
        private readonly PropertyChangedEventHandler[] _handlers;
        private readonly Func<TSource, TValue> _leafGetter;
        private readonly Action<TValue> _apply;
        private readonly ReactiveScheduler _scheduler;
        private readonly Action _syncAction;
        private readonly Lock _gate = new();
        private int _syncQueued;
        private int _disposed;

        public PropertyPathSubscription(
            TSource source,
            PropertyPathStep[] steps,
            Func<TSource, TValue> leafGetter,
            Action<TValue> apply,
            ReactiveScheduler scheduler,
            bool invokeImmediately)
        {
            _source = source;
            _steps = steps;
            _activeTargets = new object?[steps.Length];
            _handlers = new PropertyChangedEventHandler[steps.Length];
            _leafGetter = leafGetter;
            _apply = apply;
            _scheduler = scheduler;
            _syncAction = SyncOnUiThread;

            for (var i = 0; i < steps.Length; i++)
            {
                var segmentIndex = i;
                _handlers[i] = (sender, e) => OnSegmentPropertyChanged(segmentIndex, sender, e);
            }

            var initialized = false;
            try
            {
                lock (_gate)
                {
                    _activeTargets[0] = _source;
                    _source.PropertyChanged += _handlers[0];
                    RewireFromLocked(0);
                }

                if (invokeImmediately)
                {
                    _apply(_leafGetter(_source));
                }

                initialized = true;
            }
            finally
            {
                if (!initialized)
                {
                    Dispose();
                }
            }
        }

        private void OnSegmentPropertyChanged(int segmentIndex, object? sender, PropertyChangedEventArgs e)
        {
            if (Volatile.Read(ref _disposed) != 0) return;
            if (!string.IsNullOrEmpty(e.PropertyName) &&
                !string.Equals(e.PropertyName, _steps[segmentIndex].PropertyName, StringComparison.Ordinal))
            {
                return;
            }

            lock (_gate)
            {
                if (Volatile.Read(ref _disposed) != 0) return;
                // Ignore stale notifications racing from a previously detached intermediate instance.
                if (sender is not null && !ReferenceEquals(_activeTargets[segmentIndex], sender))
                {
                    return;
                }

                if (segmentIndex < _steps.Length - 1)
                {
                    RewireFromLocked(segmentIndex);
                }
            }

            ScheduleSync();
        }

        private void RewireFromLocked(int startIndex)
        {
            var prev = _activeTargets[startIndex];
            for (var i = startIndex + 1; i < _steps.Length; i++)
            {
                var nextGetter = _steps[i - 1].NextSegmentGetter;
                var next = prev is not null && nextGetter is not null ? nextGetter(prev) : null;

                if (!ReferenceEquals(_activeTargets[i], next))
                {
                    if (_activeTargets[i] is INotifyPropertyChanged oldNpc)
                    {
                        oldNpc.PropertyChanged -= _handlers[i];
                    }

                    _activeTargets[i] = next;

                    if (next is INotifyPropertyChanged newNpc)
                    {
                        newNpc.PropertyChanged += _handlers[i];
                    }
                }

                prev = next;
            }
        }

        private void ScheduleSync()
        {
            if (Volatile.Read(ref _disposed) != 0) return;

            if (_scheduler.CheckAccess() && _scheduler.IsFlushing)
            {
                _apply(_leafGetter(_source));
                return;
            }

            if (Interlocked.Exchange(ref _syncQueued, 1) == 0)
            {
                _scheduler.PostToFrame(_syncAction);
            }
        }

        private void SyncOnUiThread()
        {
            Interlocked.Exchange(ref _syncQueued, 0);
            if (Volatile.Read(ref _disposed) != 0) return;
            _apply(_leafGetter(_source));
        }

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) != 0) return;

            lock (_gate)
            {
                for (var i = _activeTargets.Length - 1; i >= 0; i--)
                {
                    if (_activeTargets[i] is INotifyPropertyChanged npc)
                    {
                        npc.PropertyChanged -= _handlers[i];
                    }
                    _activeTargets[i] = null;
                }
            }
        }
    }
}
