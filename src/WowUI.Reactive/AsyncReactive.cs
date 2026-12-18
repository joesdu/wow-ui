using WowUI.Core;

namespace WowUI.Reactive;

/// <summary>Lifecycle state of an <see cref="AsyncResource{T}"/> asynchronous data source.</summary>
public enum AsyncResourceState : byte
{
    Idle = 0,
    Loading = 1,
    Refreshing = 2,
    Ready = 3,
    Error = 4
}

/// <summary>Factory helpers for creating reactive <see cref="AsyncResource{T}"/> instances.</summary>
public static class AsyncResource
{
    /// <summary>
    /// Creates an <see cref="AsyncResource{T}"/> driven by a single upstream reactive <paramref name="source"/> signal.
    /// Whenever <paramref name="source"/> changes, any in-flight request is canceled automatically and a fresh load begins.
    /// </summary>
    public static AsyncResource<T> From<TSource, T>(
        IReadOnlySignal<TSource> source,
        Func<TSource, CancellationToken, Task<T>> fetcher,
        ReactiveScheduler? scheduler = null,
        T? initialData = default)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(fetcher);
        return From(() => source.Value, fetcher, scheduler, initialData);
    }

    /// <summary>
    /// Creates an <see cref="AsyncResource{T}"/> whose dependencies are tracked dynamically through <paramref name="sourceSelector"/>.
    /// Whenever any signal read inside <paramref name="sourceSelector"/> changes, the prior in-flight load is canceled
    /// and <paramref name="fetcher"/> is re-invoked with the updated input.
    /// </summary>
    public static AsyncResource<T> From<TSource, T>(
        Func<TSource> sourceSelector,
        Func<TSource, CancellationToken, Task<T>> fetcher,
        ReactiveScheduler? scheduler = null,
        T? initialData = default)
    {
        ArgumentNullException.ThrowIfNull(sourceSelector);
        ArgumentNullException.ThrowIfNull(fetcher);

        var targetScheduler = scheduler ?? ReactiveScheduler.Current;
        TSource currentInput = default!;
        var hasInput = false;

        var resource = new AsyncResource<T>(
            ct => fetcher(currentInput, ct),
            targetScheduler,
            initialData,
            autoStart: false);

        var watcher = new ReactiveEffect(() =>
        {
            var next = sourceSelector();
            if (!hasInput || !EqualityComparer<TSource>.Default.Equals(currentInput, next))
            {
                currentInput = next;
                hasInput = true;
                ReactiveScheduler.RunUntracked(() =>
                {
                    UiAsyncRuntime.ObserveTask(resource.RefreshAsync());
                    return 0;
                });
            }
        }, targetScheduler);

        resource.AttachWatcher(watcher);
        return resource;
    }
}

/// <summary>
/// Async-first reactive data resource (analogous to SolidJS <c>createResource</c> / React Suspense query)
/// with automatic race-free cancellation of stale in-flight requests, stale-while-revalidate <see cref="Data"/>,
/// and automatic UI-thread marshalling via <see cref="ReactiveScheduler"/>.
/// </summary>
public sealed class AsyncResource<T> : IDisposable
{
    private readonly Func<CancellationToken, Task<T>> _fetcher;
    private readonly ReactiveScheduler _scheduler;
    private readonly Signal<AsyncResourceState> _state;
    private readonly Signal<T?> _data;
    private readonly Signal<Exception?> _error;
    private readonly Signal<bool> _hasData;
    private readonly Signal<int> _version;
    private readonly Computed<bool> _isLoading;
    private readonly Lock _gate = new();

    private CancellationTokenSource? _activeCts;
    private IDisposable? _watcher;
    private long _generation;
    private bool _disposed;

    public AsyncResource(
        Func<CancellationToken, Task<T>> fetcher,
        ReactiveScheduler? scheduler = null,
        T? initialData = default,
        bool autoStart = true)
    {
        ArgumentNullException.ThrowIfNull(fetcher);
        _fetcher = fetcher;
        _scheduler = scheduler ?? ReactiveScheduler.Current;

        var hasInit = !EqualityComparer<T?>.Default.Equals(initialData, default);
        _state = new Signal<AsyncResourceState>(hasInit ? AsyncResourceState.Ready : AsyncResourceState.Idle, _scheduler);
        _data = new Signal<T?>(initialData, _scheduler);
        _error = new Signal<Exception?>(null, _scheduler);
        _hasData = new Signal<bool>(hasInit, _scheduler);
        _version = new Signal<int>(hasInit ? 1 : 0, _scheduler);
        _isLoading = new Computed<bool>(() =>
        {
            var s = _state.Value;
            return s is AsyncResourceState.Loading or AsyncResourceState.Refreshing;
        }, _scheduler);

        if (autoStart)
        {
            UiAsyncRuntime.ObserveTask(RefreshAsync());
        }
    }

    /// <summary>Current resource lifecycle state (<c>Idle</c> / <c>Loading</c> / <c>Refreshing</c> / <c>Ready</c> / <c>Error</c>).</summary>
    public IReadOnlySignal<AsyncResourceState> State => _state;

    /// <summary>Most recently resolved data value (preserved during <see cref="AsyncResourceState.Refreshing"/>).</summary>
    public IReadOnlySignal<T?> Data => _data;

    /// <summary>Most recent non-cancellation exception captured by the fetcher, or <see langword="null"/>.</summary>
    public IReadOnlySignal<Exception?> Error => _error;

    /// <summary>True while an initial load or refresh is in flight.</summary>
    public IReadOnlySignal<bool> IsLoading => _isLoading;

    /// <summary>True once at least one value has been loaded or supplied via <see cref="Mutate"/>.</summary>
    public IReadOnlySignal<bool> HasData => _hasData;

    /// <summary>Monotonic counter incremented on every successful load or optimistic mutation.</summary>
    public IReadOnlySignal<int> Version => _version;

    internal void AttachWatcher(IDisposable watcher)
    {
        _watcher = watcher;
    }

    /// <summary>
    /// Cancels any prior in-flight fetch and starts a fresh load, marshalling state/data transitions safely
    /// onto the owning <see cref="ReactiveScheduler"/> thread.
    /// </summary>
    public async Task<T?> RefreshAsync(CancellationToken cancellationToken = default)
    {
        if (_disposed) return default;

        long generation;
        CancellationTokenSource linkedCts;
        CancellationTokenSource? previousCts;
        lock (_gate)
        {
            if (_disposed) return default;
            generation = ++_generation;
            previousCts = _activeCts;
            linkedCts = cancellationToken.CanBeCanceled
                ? CancellationTokenSource.CreateLinkedTokenSource(cancellationToken)
                : new CancellationTokenSource();
            _activeCts = linkedCts;
        }

        CancelAndDispose(previousCts);

        MarshalToScheduler(() =>
        {
            if (_disposed || Volatile.Read(ref _generation) != generation) return;
            _scheduler.Batch(() =>
            {
                _error.Value = null;
                _state.Value = _hasData.Peek() ? AsyncResourceState.Refreshing : AsyncResourceState.Loading;
            });
        });

        try
        {
            var value = await _fetcher(linkedCts.Token).ConfigureAwait(false);
            if (_disposed || linkedCts.IsCancellationRequested || Volatile.Read(ref _generation) != generation)
            {
                return default;
            }

            MarshalToScheduler(() =>
            {
                if (_disposed || Volatile.Read(ref _generation) != generation) return;
                _scheduler.Batch(() =>
                {
                    _data.Value = value;
                    _hasData.Value = true;
                    _error.Value = null;
                    _state.Value = AsyncResourceState.Ready;
                    _version.Value = _version.Peek() + 1;
                });
            });
            return value;
        }
        catch (OperationCanceledException)
        {
            // Stale or explicitly canceled requests do not pollute Error state.
            MarshalToScheduler(() =>
            {
                if (_disposed || Volatile.Read(ref _generation) != generation) return;
                _state.Value = _hasData.Peek() ? AsyncResourceState.Ready : AsyncResourceState.Idle;
            });
            return default;
        }
        catch (Exception ex)
        {
            if (_disposed || Volatile.Read(ref _generation) != generation)
            {
                return default;
            }

            MarshalToScheduler(() =>
            {
                if (_disposed || Volatile.Read(ref _generation) != generation) return;
                _scheduler.Batch(() =>
                {
                    _error.Value = ex;
                    _state.Value = AsyncResourceState.Error;
                });
            });
            return default;
        }
        finally
        {
            lock (_gate)
            {
                if (ReferenceEquals(_activeCts, linkedCts))
                {
                    _activeCts = null;
                }
            }
            linkedCts.Dispose();
        }
    }

    /// <summary>Cancels any currently executing fetch without marking the resource as faulted.</summary>
    public void Cancel()
    {
        CancellationTokenSource? cts;
        lock (_gate)
        {
            _generation++;
            cts = _activeCts;
            _activeCts = null;
        }
        CancelAndDispose(cts);

        MarshalToScheduler(() =>
        {
            if (_disposed) return;
            if (_state.Peek() is AsyncResourceState.Loading or AsyncResourceState.Refreshing)
            {
                _state.Value = _hasData.Peek() ? AsyncResourceState.Ready : AsyncResourceState.Idle;
            }
        });
    }

    /// <summary>Applies an immediate optimistic value update, superseding any in-flight request.</summary>
    public void Mutate(T value)
    {
        if (_disposed) return;
        CancellationTokenSource? cts;
        lock (_gate)
        {
            _generation++;
            cts = _activeCts;
            _activeCts = null;
        }
        CancelAndDispose(cts);

        MarshalToScheduler(() =>
        {
            if (_disposed) return;
            _scheduler.Batch(() =>
            {
                _data.Value = value;
                _hasData.Value = true;
                _error.Value = null;
                _state.Value = AsyncResourceState.Ready;
                _version.Value = _version.Peek() + 1;
            });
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

    private static void CancelAndDispose(CancellationTokenSource? cts)
    {
        if (cts is null) return;
        try { cts.Cancel(); } catch (ObjectDisposedException) { /* already disposed */ }
        try { cts.Dispose(); } catch (ObjectDisposedException) { /* already disposed */ }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;

        var watcher = Interlocked.Exchange(ref _watcher, null);
        if (watcher is not null)
        {
            MarshalToScheduler(watcher.Dispose);
        }

        CancellationTokenSource? cts;
        lock (_gate)
        {
            _generation++;
            cts = _activeCts;
            _activeCts = null;
        }
        CancelAndDispose(cts);
        MarshalToScheduler(_isLoading.Dispose);
    }
}

/// <summary>
/// Reactive asynchronous side-effect that tracks signal dependencies via a selector and automatically cancels
/// any prior in-flight execution whenever dependencies change or when disposed. Supports deterministic
/// <see cref="TimeProvider"/>-driven debouncing for search-as-you-type and auto-save workflows.
/// </summary>
public sealed class AsyncEffect : IDisposable
{
    private readonly ReactiveScheduler _scheduler;
    private readonly ReactiveEffect _inner;
    private readonly Lock _gate = new();
    private CancellationTokenSource? _activeCts;
    private bool _disposed;

    private AsyncEffect(
        Action<Func<CancellationToken>> triggerSetup,
        ReactiveScheduler scheduler)
    {
        _scheduler = scheduler;
        _inner = new ReactiveEffect(() => triggerSetup(ResetAndCreateToken), scheduler);
    }

    /// <summary>
    /// Creates an <see cref="AsyncEffect"/> tracking signals read inside <paramref name="selector"/> and running
    /// <paramref name="effect"/> asynchronously with automatic cancellation on change and optional <paramref name="debounce"/>.
    /// </summary>
    public static AsyncEffect Watch<T>(
        Func<T> selector,
        Func<T, CancellationToken, Task> effect,
        ReactiveScheduler? scheduler = null,
        TimeSpan? debounce = null,
        TimeProvider? timeProvider = null)
    {
        ArgumentNullException.ThrowIfNull(selector);
        ArgumentNullException.ThrowIfNull(effect);
        var targetScheduler = scheduler ?? ReactiveScheduler.Current;
        var provider = timeProvider ?? TimeProvider.System;
        var delay = debounce.GetValueOrDefault();

        return new AsyncEffect(
            nextToken =>
            {
                var value = selector();
                var ct = nextToken();
                UiAsyncRuntime.RunFireAndForget(async () =>
                {
                    if (delay > TimeSpan.Zero)
                    {
                        await Task.Delay(delay, provider, ct).ConfigureAwait(false);
                    }
                    ct.ThrowIfCancellationRequested();
                    await effect(value, ct).ConfigureAwait(false);
                });
            },
            targetScheduler);
    }

    private CancellationToken ResetAndCreateToken()
    {
        CancellationTokenSource? prev;
        CancellationTokenSource next;
        lock (_gate)
        {
            prev = _activeCts;
            next = new CancellationTokenSource();
            _activeCts = next;
        }

        if (prev is not null)
        {
            try { prev.Cancel(); } catch (ObjectDisposedException) { /* already disposed */ }
            try { prev.Dispose(); } catch (ObjectDisposedException) { /* already disposed */ }
        }

        return next.Token;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        if (_scheduler.CheckAccess())
        {
            _inner.Dispose();
        }
        else
        {
            _scheduler.PostToFrame(_inner.Dispose);
        }

        CancellationTokenSource? cts;
        lock (_gate)
        {
            cts = _activeCts;
            _activeCts = null;
        }
        if (cts is not null)
        {
            try { cts.Cancel(); } catch (ObjectDisposedException) { /* already disposed */ }
            try { cts.Dispose(); } catch (ObjectDisposedException) { /* already disposed */ }
        }
    }
}

/// <summary>Async-first extension helpers over <see cref="IReadOnlySignal{T}"/>.</summary>
public static class ReactiveAsyncExtensions
{
    /// <summary>
    /// Asynchronously awaits until <paramref name="signal"/> holds a value satisfying <paramref name="predicate"/>.
    /// Completes synchronously if the current value already matches, and cleanly unsubscribes on match or cancellation.
    /// </summary>
    public static Task<T> WaitForAsync<T>(
        this IReadOnlySignal<T> signal,
        Func<T, bool> predicate,
        ReactiveScheduler? scheduler = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(signal);
        ArgumentNullException.ThrowIfNull(predicate);

        if (cancellationToken.IsCancellationRequested)
        {
            return Task.FromCanceled<T>(cancellationToken);
        }

        var current = ReactiveScheduler.RunUntracked(() => signal.Value);
        if (predicate(current))
        {
            return Task.FromResult(current);
        }

        var targetScheduler = scheduler ?? ReactiveScheduler.Current;
        var tcs = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        ReactiveEffect? effect = null;
        CancellationTokenRegistration reg = default;

        void Cleanup()
        {
            reg.Dispose();
            var e = Interlocked.Exchange(ref effect, null);
            if (e is not null)
            {
                if (targetScheduler.CheckAccess()) e.Dispose();
                else targetScheduler.PostToFrame(e.Dispose);
            }
        }

        void Setup()
        {
            if (tcs.Task.IsCompleted) return;
            effect = new ReactiveEffect(() =>
            {
                var v = signal.Value;
                if (predicate(v) && tcs.TrySetResult(v))
                {
                    Cleanup();
                }
            }, targetScheduler);
        }

        if (cancellationToken.CanBeCanceled)
        {
            reg = cancellationToken.Register(() =>
            {
                if (tcs.TrySetCanceled(cancellationToken))
                {
                    Cleanup();
                }
            });
        }

        if (targetScheduler.CheckAccess())
        {
            Setup();
        }
        else
        {
            targetScheduler.PostToFrame(Setup);
        }

        return tcs.Task;
    }
}
