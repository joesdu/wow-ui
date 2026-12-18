using System.Runtime.CompilerServices;
using System.Runtime.ExceptionServices;

namespace WowUI.Core;

/// <summary>
/// Platform-neutral UI-thread async dispatcher enabling async-first UI programming
/// (<c>InvokeAsync</c>, <c>SwitchToUiThreadAsync</c>, and <see cref="UiSynchronizationContext"/>).
/// All <see cref="NodeArena"/> mutations and Signal writes marshal safely through this contract.
/// </summary>
public interface IUiDispatcher
{
    /// <summary>Managed thread ID that owns the UI loop and reactive graph.</summary>
    int UiThreadId { get; }

    /// <summary>Returns <see langword="true"/> when called on the owning UI thread.</summary>
    bool CheckAccess();

    /// <summary>Throws <see cref="InvalidOperationException"/> when called off the UI thread.</summary>
    void VerifyAccess();

    /// <summary>Queues <paramref name="action"/> to execute on the UI thread and wakes an idle platform loop.</summary>
    void Post(Action action);

    /// <summary>Executes <paramref name="action"/> on the UI thread (inline if already on the UI thread).</summary>
    ValueTask InvokeAsync(Action action, CancellationToken cancellationToken = default);

    /// <summary>Executes <paramref name="func"/> on the UI thread and returns its result.</summary>
    ValueTask<T> InvokeAsync<T>(Func<T> func, CancellationToken cancellationToken = default);

    /// <summary>Executes an asynchronous delegate on the UI thread.</summary>
    ValueTask InvokeAsync(Func<Task> asyncAction, CancellationToken cancellationToken = default);

    /// <summary>Executes an asynchronous delegate returning <typeparamref name="T"/> on the UI thread.</summary>
    ValueTask<T> InvokeAsync<T>(Func<Task<T>> asyncFunc, CancellationToken cancellationToken = default);

    /// <summary>
    /// Returns a zero-allocation awaitable that resumes execution on the UI thread.
    /// Completes synchronously without scheduling when already on the UI thread.
    /// </summary>
    UiThreadAwaitable SwitchToUiThreadAsync() => new(this);
}

/// <summary>Zero-allocation awaitable returned by <see cref="IUiDispatcher.SwitchToUiThreadAsync"/>.</summary>
public readonly struct UiThreadAwaitable(IUiDispatcher dispatcher)
{
    private readonly IUiDispatcher _dispatcher = dispatcher ?? throw new ArgumentNullException(nameof(dispatcher));

    public UiThreadAwaiter GetAwaiter() => new(_dispatcher);
}

/// <summary>Struct awaiter for <see cref="UiThreadAwaitable"/>.</summary>
public readonly struct UiThreadAwaiter(IUiDispatcher dispatcher) : ICriticalNotifyCompletion
{
    private readonly IUiDispatcher _dispatcher = dispatcher;

    public bool IsCompleted => _dispatcher.CheckAccess();

    public void GetResult()
    {
    }

    public void OnCompleted(Action continuation)
    {
        ArgumentNullException.ThrowIfNull(continuation);
        _dispatcher.Post(continuation);
    }

    public void UnsafeOnCompleted(Action continuation)
    {
        ArgumentNullException.ThrowIfNull(continuation);
        _dispatcher.Post(continuation);
    }
}

/// <summary>
/// Default Native AOT-safe <see cref="IUiDispatcher"/> backed either by a caller-provided enqueue delegate
/// (e.g. <c>ReactiveScheduler.PostToFrame</c>) or its own lock-guarded action queue, plus an optional loop wake callback.
/// </summary>
public sealed class UiDispatcher : IUiDispatcher
{
    private readonly int _uiThreadId;
    private readonly Action<Action>? _externalPost;
    private readonly Action? _wakeUiLoop;
    private readonly Queue<Action>? _localQueue;
    private readonly Lock? _queueLock;

    public UiDispatcher(Action<Action>? externalPost = null, Action? wakeUiLoop = null, int? uiThreadId = null)
    {
        _uiThreadId = uiThreadId ?? Environment.CurrentManagedThreadId;
        _externalPost = externalPost;
        _wakeUiLoop = wakeUiLoop;
        if (_externalPost is null)
        {
            _localQueue = new Queue<Action>(8);
            _queueLock = new Lock();
        }
    }

    public int UiThreadId => _uiThreadId;

    public bool HasPendingActions
    {
        get
        {
            if (_localQueue is null || _queueLock is null) return false;
            lock (_queueLock)
            {
                return _localQueue.Count > 0;
            }
        }
    }

    public bool CheckAccess() => Environment.CurrentManagedThreadId == _uiThreadId;

    public void VerifyAccess()
    {
        if (!CheckAccess())
        {
            throw new InvalidOperationException(
                $"UI operation must run on UI thread #{_uiThreadId}, but was invoked on thread #{Environment.CurrentManagedThreadId}. Use IUiDispatcher.InvokeAsync or SwitchToUiThreadAsync().");
        }
    }

    public void Post(Action action)
    {
        ArgumentNullException.ThrowIfNull(action);
        if (_externalPost is not null)
        {
            _externalPost(action);
        }
        else
        {
            lock (_queueLock!)
            {
                _localQueue!.Enqueue(action);
            }
        }

        _wakeUiLoop?.Invoke();
    }

    /// <summary>Drains all currently queued local actions on the owning UI thread (returns count executed).</summary>
    public int DrainPending()
    {
        VerifyAccess();
        if (_localQueue is null || _queueLock is null) return 0;

        int count;
        lock (_queueLock)
        {
            count = _localQueue.Count;
        }

        var executed = 0;
        while (executed < count)
        {
            Action next;
            lock (_queueLock)
            {
                if (_localQueue.Count == 0) break;
                next = _localQueue.Dequeue();
            }
            next();
            executed++;
        }

        return executed;
    }

    public ValueTask InvokeAsync(Action action, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(action);
        if (cancellationToken.IsCancellationRequested)
        {
            return ValueTask.FromCanceled(cancellationToken);
        }

        if (CheckAccess())
        {
            action();
            return ValueTask.CompletedTask;
        }

        var tcs = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        Post(() =>
        {
            if (cancellationToken.IsCancellationRequested)
            {
                tcs.TrySetCanceled(cancellationToken);
                return;
            }
            try
            {
                action();
                tcs.TrySetResult();
            }
            catch (Exception ex)
            {
                tcs.TrySetException(ex);
            }
        });
        return new ValueTask(tcs.Task);
    }

    public ValueTask<T> InvokeAsync<T>(Func<T> func, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(func);
        if (cancellationToken.IsCancellationRequested)
        {
            return ValueTask.FromCanceled<T>(cancellationToken);
        }

        if (CheckAccess())
        {
            return ValueTask.FromResult(func());
        }

        var tcs = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        Post(() =>
        {
            if (cancellationToken.IsCancellationRequested)
            {
                tcs.TrySetCanceled(cancellationToken);
                return;
            }
            try
            {
                tcs.TrySetResult(func());
            }
            catch (Exception ex)
            {
                tcs.TrySetException(ex);
            }
        });
        return new ValueTask<T>(tcs.Task);
    }

    public ValueTask InvokeAsync(Func<Task> asyncAction, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(asyncAction);
        if (cancellationToken.IsCancellationRequested)
        {
            return ValueTask.FromCanceled(cancellationToken);
        }

        if (CheckAccess())
        {
            return new ValueTask(asyncAction());
        }

        var tcs = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        Post(() =>
        {
            if (cancellationToken.IsCancellationRequested)
            {
                tcs.TrySetCanceled(cancellationToken);
                return;
            }
            _ = ExecuteIntoTcsAsync(asyncAction, tcs);
        });
        return new ValueTask(tcs.Task);
    }

    public ValueTask<T> InvokeAsync<T>(Func<Task<T>> asyncFunc, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(asyncFunc);
        if (cancellationToken.IsCancellationRequested)
        {
            return ValueTask.FromCanceled<T>(cancellationToken);
        }

        if (CheckAccess())
        {
            return new ValueTask<T>(asyncFunc());
        }

        var tcs = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        Post(() =>
        {
            if (cancellationToken.IsCancellationRequested)
            {
                tcs.TrySetCanceled(cancellationToken);
                return;
            }
            _ = ExecuteIntoTcsAsync(asyncFunc, tcs);
        });
        return new ValueTask<T>(tcs.Task);
    }

    private static async Task ExecuteIntoTcsAsync(Func<Task> work, TaskCompletionSource tcs)
    {
        try
        {
            await work().ConfigureAwait(false);
            tcs.TrySetResult();
        }
        catch (OperationCanceledException oce)
        {
            tcs.TrySetCanceled(oce.CancellationToken);
        }
        catch (Exception ex)
        {
            tcs.TrySetException(ex);
        }
    }

    private static async Task ExecuteIntoTcsAsync<T>(Func<Task<T>> work, TaskCompletionSource<T> tcs)
    {
        try
        {
            var result = await work().ConfigureAwait(false);
            tcs.TrySetResult(result);
        }
        catch (OperationCanceledException oce)
        {
            tcs.TrySetCanceled(oce.CancellationToken);
        }
        catch (Exception ex)
        {
            tcs.TrySetException(ex);
        }
    }
}

/// <summary>
/// <see cref="SynchronizationContext"/> bound to an <see cref="IUiDispatcher"/> so every <c>await</c>
/// continuation inside UI event handlers, <c>OnMountedAsync</c>, and async commands automatically resumes
/// on the UI thread without risking cross-thread <see cref="NodeArena"/> or Signal corruption.
/// </summary>
public sealed class UiSynchronizationContext(IUiDispatcher dispatcher) : SynchronizationContext
{
    private readonly IUiDispatcher _dispatcher = dispatcher ?? throw new ArgumentNullException(nameof(dispatcher));

    public IUiDispatcher Dispatcher => _dispatcher;

    public override void Post(SendOrPostCallback d, object? state)
    {
        ArgumentNullException.ThrowIfNull(d);
        _dispatcher.Post(() => d(state));
    }

    public override void Send(SendOrPostCallback d, object? state)
    {
        ArgumentNullException.ThrowIfNull(d);
        if (_dispatcher.CheckAccess())
        {
            d(state);
            return;
        }

        Exception? captured = null;
        using var gate = new ManualResetEventSlim(false);
        _dispatcher.Post(() =>
        {
            try
            {
                d(state);
            }
            catch (Exception ex)
            {
                captured = ex;
            }
            finally
            {
                gate.Set();
            }
        });
        gate.Wait();
        if (captured is not null)
        {
            ExceptionDispatchInfo.Capture(captured).Throw();
        }
    }

    public override SynchronizationContext CreateCopy() => this;
}

/// <summary>Disposable scope restoring the previous thread <see cref="SynchronizationContext"/> on exit.</summary>
public readonly struct UiSynchronizationContextScope : IDisposable
{
    private readonly SynchronizationContext? _previous;
    private readonly UiSynchronizationContext _installed;

    internal UiSynchronizationContextScope(UiSynchronizationContext installed, SynchronizationContext? previous)
    {
        _installed = installed;
        _previous = previous;
    }

    public UiSynchronizationContext Context => _installed;

    public void Dispose()
    {
        if (ReferenceEquals(SynchronizationContext.Current, _installed))
        {
            SynchronizationContext.SetSynchronizationContext(_previous);
        }
    }
}

/// <summary>
/// Centralized async-first execution helpers for UI event handlers, component async lifecycles,
/// and fire-and-forget tasks with deterministic unobserved-exception routing (zero reflection, AOT safe).
/// </summary>
public static class UiAsyncRuntime
{
    /// <summary>
    /// Raised whenever an async UI event handler, <see cref="WowComponent.OnMountedAsync"/>, or
    /// <see cref="RunFireAndForget(Func{Task})"/> faults with a non-cancellation exception.
    /// </summary>
    public static event Action<Exception>? UnhandledException;

    /// <summary>Installs a <see cref="UiSynchronizationContext"/> for <paramref name="dispatcher"/> on the current thread.</summary>
    public static UiSynchronizationContextScope InstallSynchronizationContext(IUiDispatcher dispatcher)
    {
        ArgumentNullException.ThrowIfNull(dispatcher);
        var prev = SynchronizationContext.Current;
        var next = new UiSynchronizationContext(dispatcher);
        SynchronizationContext.SetSynchronizationContext(next);
        return new UiSynchronizationContextScope(next, prev);
    }

    /// <summary>Routes a non-cancellation exception to <see cref="UnhandledException"/> (or stderr when no handler is registered).</summary>
    public static void ReportUnhandledException(Exception exception)
    {
        ArgumentNullException.ThrowIfNull(exception);
        if (exception is OperationCanceledException)
        {
            return;
        }

        var handler = UnhandledException;
        if (handler is not null)
        {
            handler(exception);
            return;
        }

        Console.Error.WriteLine($"[WowUI Async Unhandled] {exception.GetType().Name}: {exception.Message}");
    }

    /// <summary>Executes an async <see cref="Task"/> delegate safely, forwarding any non-cancellation fault to <see cref="UnhandledException"/>.</summary>
    [OverloadResolutionPriority(1)]
    public static void RunFireAndForget(Func<Task> work)
    {
        ArgumentNullException.ThrowIfNull(work);
        try
        {
            ObserveTask(work());
        }
        catch (Exception ex)
        {
            ReportUnhandledException(ex);
        }
    }

    /// <summary>Executes an async <see cref="ValueTask"/> delegate safely with zero allocation when it completes synchronously.</summary>
    public static void RunFireAndForget(Func<ValueTask> work)
    {
        ArgumentNullException.ThrowIfNull(work);
        try
        {
            ObserveValueTask(work());
        }
        catch (Exception ex)
        {
            ReportUnhandledException(ex);
        }
    }

    /// <summary>Observes a <see cref="Task"/> so exceptions are routed to <see cref="UnhandledException"/> instead of going unobserved.</summary>
    public static void ObserveTask(Task? task)
    {
        if (task is null) return;
        if (task.IsCompletedSuccessfully || task.IsCanceled) return;
        if (task.IsFaulted)
        {
            var inner = task.Exception?.InnerExceptions.Count == 1 ? task.Exception.InnerExceptions[0] : (Exception?)task.Exception;
            if (inner is not null) ReportUnhandledException(inner);
            return;
        }

        _ = AwaitAndReportAsync(task);
    }

    /// <summary>Observes a <see cref="ValueTask"/> with zero heap allocation on synchronous completion.</summary>
    public static void ObserveValueTask(ValueTask task)
    {
        if (task.IsCompletedSuccessfully) return;
        if (task.IsCanceled) return;
        if (task.IsFaulted)
        {
            ObserveTask(task.AsTask());
            return;
        }

        _ = AwaitAndReportValueTaskAsync(task);
    }

    private static async Task AwaitAndReportAsync(Task task)
    {
        try
        {
            await task.ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            ReportUnhandledException(ex);
        }
    }

    private static async Task AwaitAndReportValueTaskAsync(ValueTask task)
    {
        try
        {
            await task.ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            ReportUnhandledException(ex);
        }
    }
}
