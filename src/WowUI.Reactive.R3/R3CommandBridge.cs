using System.Windows.Input;
using R3;
using WowUI.Core;

namespace WowUI.Reactive.R3;

/// <summary>
/// Zero-reflection, Native AOT-safe R3-powered async <see cref="ICommand"/> supporting R3
/// <see cref="AwaitOperation"/> concurrency policies (<see cref="AwaitOperation.Drop"/>,
/// <see cref="AwaitOperation.Switch"/>, <see cref="AwaitOperation.Sequential"/>, <see cref="AwaitOperation.Parallel"/>)
/// and exposing fine-grained <see cref="IsRunning"/>, <see cref="CanExecuteSignal"/>, <see cref="ExecutionCount"/>,
/// <see cref="CanceledCount"/>, and <see cref="LastError"/> signals.
/// </summary>
public sealed class WowR3AsyncCommand<TParam> : ICommand, IDisposable
{
    private readonly Subject<TParam> _triggers = new();
    private readonly ReactiveScheduler _scheduler;
    private readonly AwaitOperation _awaitOperation;
    private readonly bool _reportErrorsToRuntime;
    private readonly Signal<bool> _isRunning;
    private readonly Signal<int> _executionCount;
    private readonly Signal<int> _canceledCount;
    private readonly Signal<Exception?> _lastError;
    private readonly Computed<bool> _canExecute;
    private readonly ReactiveEffect _canExecuteNotifier;
    private readonly IDisposable _subscription;
    private readonly Lock _ctsGate = new();
    private CancellationTokenSource? _activeCts;
    private int _activeCount;
    private bool _lastNotifiedCanExecute;
    private int _disposed;

    /// <summary>
    /// Creates an R3 async command driven by <paramref name="executeAsync"/> and optional reactive
    /// <paramref name="canExecute"/> signal.
    /// </summary>
    public WowR3AsyncCommand(
        Func<TParam, CancellationToken, ValueTask> executeAsync,
        IReadOnlySignal<bool>? canExecute = null,
        AwaitOperation awaitOperation = AwaitOperation.Drop,
        ReactiveScheduler? scheduler = null,
        bool reportErrorsToRuntime = false)
    {
        ArgumentNullException.ThrowIfNull(executeAsync);

        _scheduler = scheduler ?? (canExecute is not null ? R3SignalBridgeExtensions.ResolveScheduler(canExecute) : ReactiveScheduler.Current);
        _awaitOperation = awaitOperation;
        _reportErrorsToRuntime = reportErrorsToRuntime;

        _isRunning = new Signal<bool>(false, _scheduler);
        _executionCount = new Signal<int>(0, _scheduler);
        _canceledCount = new Signal<int>(0, _scheduler);
        _lastError = new Signal<Exception?>(null, _scheduler);

        _canExecute = new Computed<bool>(() =>
        {
            if (Volatile.Read(ref _disposed) != 0) return false;
            if (canExecute is not null && !canExecute.Value) return false;
            return _awaitOperation != AwaitOperation.Drop || !_isRunning.Value;
        }, _scheduler);

        _lastNotifiedCanExecute = ReactiveScheduler.RunUntracked(() => _canExecute.Value);
        var initialized = false;
        _canExecuteNotifier = new ReactiveEffect(() =>
        {
            var next = _canExecute.Value;
            if (!initialized)
            {
                initialized = true;
                _lastNotifiedCanExecute = next;
                return;
            }
            if (next != _lastNotifiedCanExecute)
            {
                _lastNotifiedCanExecute = next;
                CanExecuteChanged?.Invoke(this, EventArgs.Empty);
            }
        }, _scheduler);

        _subscription = _triggers.SubscribeAwait(async (param, ct) =>
        {
            CancellationTokenSource? linked = null;
            try
            {
                linked = CancellationTokenSource.CreateLinkedTokenSource(ct);
                lock (_ctsGate)
                {
                    _activeCts = linked;
                }

                var nowActive = Interlocked.Increment(ref _activeCount);
                MarshalToScheduler(() =>
                {
                    if (Volatile.Read(ref _disposed) != 0) return;
                    _scheduler.Batch(() =>
                    {
                        _lastError.Value = null;
                        if (nowActive > 0) _isRunning.Value = true;
                    });
                });

                await executeAsync(param, linked.Token).ConfigureAwait(false);

                MarshalToScheduler(() =>
                {
                    if (Volatile.Read(ref _disposed) != 0) return;
                    _executionCount.Value = _executionCount.Peek() + 1;
                });
            }
            catch (OperationCanceledException)
            {
                MarshalToScheduler(() =>
                {
                    if (Volatile.Read(ref _disposed) != 0) return;
                    _canceledCount.Value = _canceledCount.Peek() + 1;
                });
            }
            catch (Exception ex)
            {
                MarshalToScheduler(() =>
                {
                    if (Volatile.Read(ref _disposed) != 0) return;
                    _lastError.Value = ex;
                });
                if (_reportErrorsToRuntime)
                {
                    UiAsyncRuntime.ReportUnhandledException(ex);
                }
            }
            finally
            {
                lock (_ctsGate)
                {
                    if (ReferenceEquals(_activeCts, linked))
                    {
                        _activeCts = null;
                    }
                }
                linked?.Dispose();

                var remaining = Interlocked.Decrement(ref _activeCount);
                if (remaining <= 0)
                {
                    MarshalToScheduler(() =>
                    {
                        if (Volatile.Read(ref _disposed) != 0) return;
                        if (Volatile.Read(ref _activeCount) <= 0)
                        {
                            _isRunning.Value = false;
                        }
                    });
                }
            }
        }, _awaitOperation);
    }

    /// <summary>Concurrency policy governing overlapping executions.</summary>
    public AwaitOperation AwaitOperation => _awaitOperation;

    /// <summary>True while one or more executions are currently in flight.</summary>
    public IReadOnlySignal<bool> IsRunning => _isRunning;

    /// <summary>Reactive signal reflecting current <see cref="CanExecute(object?)"/> status.</summary>
    public IReadOnlySignal<bool> CanExecuteSignal => _canExecute;

    /// <summary>Number of executions that completed successfully.</summary>
    public IReadOnlySignal<int> ExecutionCount => _executionCount;

    /// <summary>Number of executions canceled (for example via <see cref="AwaitOperation.Switch"/> or <see cref="CancelActive"/>).</summary>
    public IReadOnlySignal<int> CanceledCount => _canceledCount;

    /// <summary>Most recent non-cancellation exception thrown by an execution, or <see langword="null"/>.</summary>
    public IReadOnlySignal<Exception?> LastError => _lastError;

    /// <inheritdoc />
    public event EventHandler? CanExecuteChanged;

    /// <summary>Returns whether the command can currently be triggered.</summary>
    public bool CanExecute() => Volatile.Read(ref _disposed) == 0 && ReactiveScheduler.RunUntracked(() => _canExecute.Value);

    /// <inheritdoc />
    public bool CanExecute(object? parameter) => CanExecute();

    /// <summary>Triggers the command with strongly typed <paramref name="parameter"/> when <see cref="CanExecute()"/> is true.</summary>
    public bool Execute(TParam parameter)
    {
        if (!CanExecute()) return false;
        _triggers.OnNext(parameter);
        return true;
    }

    /// <inheritdoc />
    public void Execute(object? parameter)
    {
        if (parameter is TParam typed)
        {
            _ = Execute(typed);
        }
        else if (parameter is null && default(TParam) is null)
        {
            _ = Execute(default!);
        }
    }

    /// <summary>Requests cancellation of the most recent active execution, if any.</summary>
    public void CancelActive()
    {
        CancellationTokenSource? active;
        lock (_ctsGate)
        {
            active = _activeCts;
        }
        if (active is null) return;
        try { active.Cancel(); } catch (ObjectDisposedException) { }
    }

    /// <summary>Clears <see cref="LastError"/>.</summary>
    public void ClearError()
    {
        if (Volatile.Read(ref _disposed) != 0) return;
        MarshalToScheduler(() =>
        {
            if (Volatile.Read(ref _disposed) == 0) _lastError.Value = null;
        });
    }

    private void MarshalToScheduler(Action action)
    {
        if (_scheduler.CheckAccess())
        {
            action();
        }
        else
        {
            _scheduler.PostToFrame(action);
        }
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0) return;
        CancelActive();
        _subscription.Dispose();
        _triggers.Dispose();
        if (_scheduler.CheckAccess())
        {
            _canExecuteNotifier.Dispose();
            _canExecute.Dispose();
        }
        else
        {
            _scheduler.PostToFrame(() =>
            {
                _canExecuteNotifier.Dispose();
                _canExecute.Dispose();
            });
        }
    }
}

/// <summary>Parameterless convenience wrapper over <see cref="WowR3AsyncCommand{TParam}"/> using <see cref="Unit"/>.</summary>
public sealed class WowR3AsyncCommand : ICommand, IDisposable
{
    private readonly WowR3AsyncCommand<Unit> _inner;

    /// <summary>Creates a parameterless R3 async command driven by <paramref name="executeAsync"/>.</summary>
    public WowR3AsyncCommand(
        Func<CancellationToken, ValueTask> executeAsync,
        IReadOnlySignal<bool>? canExecute = null,
        AwaitOperation awaitOperation = AwaitOperation.Drop,
        ReactiveScheduler? scheduler = null,
        bool reportErrorsToRuntime = false)
    {
        ArgumentNullException.ThrowIfNull(executeAsync);
        _inner = new WowR3AsyncCommand<Unit>(
            (_, ct) => executeAsync(ct),
            canExecute,
            awaitOperation,
            scheduler,
            reportErrorsToRuntime);
    }

    /// <summary>Concurrency policy governing overlapping executions.</summary>
    public AwaitOperation AwaitOperation => _inner.AwaitOperation;

    /// <summary>True while one or more executions are currently in flight.</summary>
    public IReadOnlySignal<bool> IsRunning => _inner.IsRunning;

    /// <summary>Reactive signal reflecting current <see cref="CanExecute()"/> status.</summary>
    public IReadOnlySignal<bool> CanExecuteSignal => _inner.CanExecuteSignal;

    /// <summary>Number of executions that completed successfully.</summary>
    public IReadOnlySignal<int> ExecutionCount => _inner.ExecutionCount;

    /// <summary>Number of executions canceled.</summary>
    public IReadOnlySignal<int> CanceledCount => _inner.CanceledCount;

    /// <summary>Most recent non-cancellation exception thrown by an execution, or <see langword="null"/>.</summary>
    public IReadOnlySignal<Exception?> LastError => _inner.LastError;

    /// <inheritdoc />
    public event EventHandler? CanExecuteChanged
    {
        add => _inner.CanExecuteChanged += value;
        remove => _inner.CanExecuteChanged -= value;
    }

    /// <summary>Returns whether the command can currently be triggered.</summary>
    public bool CanExecute() => _inner.CanExecute();

    /// <inheritdoc />
    public bool CanExecute(object? parameter) => _inner.CanExecute();

    /// <summary>Triggers the command when <see cref="CanExecute()"/> is true.</summary>
    public bool Execute() => _inner.Execute(Unit.Default);

    /// <inheritdoc />
    public void Execute(object? parameter) => _inner.Execute(Unit.Default);

    /// <summary>Requests cancellation of the active execution, if any.</summary>
    public void CancelActive() => _inner.CancelActive();

    /// <summary>Clears <see cref="LastError"/>.</summary>
    public void ClearError() => _inner.ClearError();

    /// <inheritdoc />
    public void Dispose() => _inner.Dispose();
}

/// <summary>Extensions bridging R3 <see cref="ReactiveCommand"/> / <see cref="ReactiveCommand{T}"/> and WowUI signals.</summary>
public static class R3CommandBridgeExtensions
{
    /// <summary>
    /// Creates an R3 <see cref="ReactiveCommand"/> (which natively implements <see cref="ICommand"/>) whose
    /// <c>CanExecute</c> state is reactively synchronized with <paramref name="canExecuteSignal"/> until
    /// <paramref name="disposables"/> is disposed.
    /// </summary>
    public static ReactiveCommand ToReactiveCommand(
        this IReadOnlySignal<bool> canExecuteSignal,
        ref WowUI.Core.DisposableBag disposables,
        ReactiveScheduler? scheduler = null)
    {
        ArgumentNullException.ThrowIfNull(canExecuteSignal);
        var targetScheduler = scheduler ?? R3SignalBridgeExtensions.ResolveScheduler(canExecuteSignal);
        var initial = ReactiveScheduler.RunUntracked(() => canExecuteSignal.Value);
        var command = new ReactiveCommand(canExecuteSignal.ToObservable(emitInitialValue: false, targetScheduler), initial);
        disposables.Add(command);
        return command;
    }

    /// <summary>
    /// Creates an R3 <see cref="ReactiveCommand"/> whose <c>CanExecute</c> state is driven by
    /// <paramref name="canExecuteSignal"/> and disposed automatically with <paramref name="owner"/>.
    /// </summary>
    public static ReactiveCommand ToReactiveCommand(
        this IReadOnlySignal<bool> canExecuteSignal,
        WowComponent owner,
        ReactiveScheduler? scheduler = null)
    {
        ArgumentNullException.ThrowIfNull(owner);
        var bag = new WowUI.Core.DisposableBag();
        var cmd = canExecuteSignal.ToReactiveCommand(ref bag, scheduler);
        owner.AddDisposable(new ActionDisposable(bag.Dispose));
        return cmd;
    }

    /// <summary>
    /// Creates a typed R3 <see cref="ReactiveCommand{T}"/> whose <c>CanExecute</c> state is driven by
    /// <paramref name="canExecuteSignal"/> until <paramref name="disposables"/> is disposed.
    /// </summary>
    public static ReactiveCommand<T> ToReactiveCommand<T>(
        this IReadOnlySignal<bool> canExecuteSignal,
        ref WowUI.Core.DisposableBag disposables,
        ReactiveScheduler? scheduler = null)
    {
        ArgumentNullException.ThrowIfNull(canExecuteSignal);
        var targetScheduler = scheduler ?? R3SignalBridgeExtensions.ResolveScheduler(canExecuteSignal);
        var initial = ReactiveScheduler.RunUntracked(() => canExecuteSignal.Value);
        var command = new ReactiveCommand<T>(canExecuteSignal.ToObservable(emitInitialValue: false, targetScheduler), initial);
        disposables.Add(command);
        return command;
    }

    /// <summary>
    /// Observes <see cref="ReactiveCommand{T}.CanExecute()"/> (and <see cref="ReactiveCommand"/>) changes as a
    /// WowUI <see cref="IReadOnlySignal{T}"/> marshalled onto <paramref name="scheduler"/> and disposed with
    /// <paramref name="disposables"/>.
    /// </summary>
    public static IReadOnlySignal<bool> CanExecuteAsSignal<T>(
        this ReactiveCommand<T> command,
        ref WowUI.Core.DisposableBag disposables,
        ReactiveScheduler? scheduler = null)
    {
        ArgumentNullException.ThrowIfNull(command);
        var targetScheduler = scheduler ?? ReactiveScheduler.Current;
        var signal = new Signal<bool>(command.CanExecute(), targetScheduler);
        var disposed = 0;

        void Handler(object? sender, EventArgs args)
        {
            if (Volatile.Read(ref disposed) != 0) return;
            var next = command.CanExecute();
            if (targetScheduler.CheckAccess())
            {
                signal.Value = next;
            }
            else
            {
                targetScheduler.PostToFrame(() =>
                {
                    if (Volatile.Read(ref disposed) == 0) signal.Value = next;
                });
            }
        }

        command.CanExecuteChanged += Handler;
        disposables.Add(new ActionDisposable(() =>
        {
            Interlocked.Exchange(ref disposed, 1);
            command.CanExecuteChanged -= Handler;
        }));
        return signal;
    }

    /// <summary>
    /// Observes <see cref="ReactiveCommand{T}.CanExecute()"/> changes as a WowUI <see cref="IReadOnlySignal{T}"/>
    /// bound to <paramref name="owner"/>'s component lifetime.
    /// </summary>
    public static IReadOnlySignal<bool> CanExecuteAsSignal<T>(
        this ReactiveCommand<T> command,
        WowComponent owner,
        ReactiveScheduler? scheduler = null)
    {
        ArgumentNullException.ThrowIfNull(owner);
        var bag = new WowUI.Core.DisposableBag();
        var sig = command.CanExecuteAsSignal(ref bag, scheduler);
        owner.AddDisposable(new ActionDisposable(bag.Dispose));
        return sig;
    }
}
