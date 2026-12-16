using R3;
using WowUI.Core;

namespace WowUI.Reactive.R3;

/// <summary>
/// R3 <see cref="FrameProvider"/> tied directly to a WowUI window's Vsync / requestAnimationFrame loop
/// and scoped to its owning <see cref="ReactiveScheduler"/>.
/// Works identically on Desktop, Mobile, and single-threaded WebAssembly with zero ThreadPool dependency.
/// </summary>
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

/// <summary>Extensions bridging R3 <see cref="Observable{T}"/> streams into WowUI reactive signals.</summary>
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
        return signal;
    }

    private sealed class SignalBridge<T>(Signal<T> signal, ReactiveScheduler scheduler) : IDisposable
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
