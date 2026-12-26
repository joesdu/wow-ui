using System.Runtime.ExceptionServices;
using WowUI.Rendering.Abstractions;

namespace WowUI.Rendering.Gpu;

/// <summary>
/// Dedicated Raster worker thread owning all GPU device / swapchain execution in
/// <see cref="WowUI.Core.RenderExecutionMode.DualThreadPipelined"/> mode.
/// Uses a bounded single-slot frame queue (max 1 pending snapshot + 1 in-flight frame) with recycled
/// <see cref="DisplayList"/> snapshots and isolated per-call synchronous barriers.
/// </summary>
internal sealed class GpuRasterThread : IDisposable
{
    private readonly record struct RasterFramePacket(
        DisplayList Snapshot,
        float ViewportWidth,
        float ViewportHeight,
        float ScaleFactor,
        long Sequence);

    private sealed class BarrierRequest(Action action)
    {
        public Action Action { get; } = action;
        public bool Completed;
        public Exception? Fault;
    }

    private readonly object _sync = new();
    private readonly Action<DisplayList, float, float, float> _executeFrame;
    private readonly Stack<DisplayList> _snapshotPool = new(2);
    private readonly Queue<BarrierRequest> _barrierQueue = new(2);
    private readonly Thread _thread;
    private readonly ManualResetEventSlim _started = new(false);

    private bool _hasPendingFrame;
    private RasterFramePacket _pendingFrame;
    private bool _isRasterBusy;
    private Exception? _lastRasterException;
    private bool _stopRequested;
    private bool _disposed;

    private int _rasterThreadId;
    private long _enqueuedSequence;
    private long _completedSequence;
    private int _maxObservedQueueDepth;
    private long _backpressureWaitCount;

    public GpuRasterThread(Action<DisplayList, float, float, float> executeFrame)
    {
        _executeFrame = executeFrame;
        _thread = new Thread(RasterLoop)
        {
            Name = "WowUI.GpuRasterThread",
            IsBackground = true
        };
        _thread.Start();
        _started.Wait();
    }

    public int ThreadId => Volatile.Read(ref _rasterThreadId);
    public bool IsAlive => !_disposed && _thread.IsAlive;

    public int MaxObservedQueueDepth
    {
        get { lock (_sync) { return _maxObservedQueueDepth; } }
    }

    public long BackpressureWaitCount => Interlocked.Read(ref _backpressureWaitCount);

    public void EnqueueFrame(
        DisplayList source,
        float viewportWidth,
        float viewportHeight,
        float scaleFactor,
        bool waitForCompletion,
        bool replacePending = false)
    {
        DisplayList snapshot;
        lock (_sync)
        {
            ThrowIfRasterFaultedLocked();
            if (_stopRequested) return;

            if (!replacePending)
            {
                while (_hasPendingFrame && !_stopRequested)
                {
                    Interlocked.Increment(ref _backpressureWaitCount);
                    Monitor.Wait(_sync);
                }
                if (_stopRequested) return;
                ThrowIfRasterFaultedLocked();
            }

            snapshot = _snapshotPool.Count > 0 ? _snapshotPool.Pop() : new DisplayList();
        }

        snapshot.CopyFrom(source);

        lock (_sync)
        {
            if (_stopRequested)
            {
                snapshot.Clear();
                if (_snapshotPool.Count < 3) _snapshotPool.Push(snapshot);
                return;
            }

            if (replacePending && _hasPendingFrame)
            {
                var stale = _pendingFrame.Snapshot;
                var staleRetired = stale.RetiredLayerIds;
                for (var r = 0; r < staleRetired.Count; r++)
                {
                    snapshot.RetireLayer(staleRetired[r]);
                }
                stale.Clear();
                if (_snapshotPool.Count < 4) _snapshotPool.Push(stale);
                _hasPendingFrame = false;
            }
            else
            {
                while (_hasPendingFrame && !_stopRequested)
                {
                    Interlocked.Increment(ref _backpressureWaitCount);
                    Monitor.Wait(_sync);
                }
                if (_stopRequested)
                {
                    snapshot.Clear();
                    if (_snapshotPool.Count < 3) _snapshotPool.Push(snapshot);
                    return;
                }
            }

            var seq = ++_enqueuedSequence;
            _pendingFrame = new RasterFramePacket(snapshot, viewportWidth, viewportHeight, scaleFactor, seq);
            _hasPendingFrame = true;
            if (_maxObservedQueueDepth < 1) _maxObservedQueueDepth = 1;

            Monitor.PulseAll(_sync);

            if (waitForCompletion)
            {
                while (_completedSequence < seq && !_stopRequested)
                {
                    Monitor.Wait(_sync);
                }
                ThrowIfRasterFaultedLocked();
            }
        }
    }

    public void Flush()
    {
        if (Environment.CurrentManagedThreadId == ThreadId)
        {
            return;
        }

        lock (_sync)
        {
            while ((_hasPendingFrame || _isRasterBusy || _barrierQueue.Count > 0) && !_stopRequested)
            {
                Monitor.Wait(_sync);
            }
            ThrowIfRasterFaultedLocked();
        }
    }

    public void WaitForIdleQuiet()
    {
        if (Environment.CurrentManagedThreadId == ThreadId)
        {
            return;
        }

        lock (_sync)
        {
            while ((_hasPendingFrame || _isRasterBusy || _barrierQueue.Count > 0) && !_stopRequested)
            {
                Monitor.Wait(_sync);
            }
        }
    }

    public void InvokeBarrier(Action action)
    {
        ArgumentNullException.ThrowIfNull(action);

        if (Environment.CurrentManagedThreadId == ThreadId)
        {
            action();
            return;
        }

        var request = new BarrierRequest(action);
        lock (_sync)
        {
            if (_stopRequested) return;
            _barrierQueue.Enqueue(request);
            Monitor.PulseAll(_sync);

            while (!request.Completed && !_stopRequested)
            {
                Monitor.Wait(_sync);
            }
        }

        if (request.Fault is not null)
        {
            ExceptionDispatchInfo.Capture(request.Fault).Throw();
        }
    }

    private void RasterLoop()
    {
        Volatile.Write(ref _rasterThreadId, Environment.CurrentManagedThreadId);
        _started.Set();

        while (true)
        {
            RasterFramePacket frame = default;
            var hasFrame = false;
            BarrierRequest? barrier = null;

            lock (_sync)
            {
                while (!_stopRequested && !_hasPendingFrame && _barrierQueue.Count == 0)
                {
                    Monitor.Wait(_sync);
                }

                if (_hasPendingFrame && !_stopRequested)
                {
                    frame = _pendingFrame;
                    _pendingFrame = default;
                    _hasPendingFrame = false;
                    hasFrame = true;
                    _isRasterBusy = true;
                    Monitor.PulseAll(_sync);
                }
                else if (_barrierQueue.Count > 0)
                {
                    barrier = _barrierQueue.Dequeue();
                    _isRasterBusy = true;
                }
                else if (_stopRequested)
                {
                    break;
                }
            }

            if (hasFrame)
            {
                Exception? fault = null;
                try
                {
                    _executeFrame(frame.Snapshot, frame.ViewportWidth, frame.ViewportHeight, frame.ScaleFactor);
                }
                catch (Exception ex)
                {
                    fault = ex;
                }
                finally
                {
                    frame.Snapshot.Clear();
                    lock (_sync)
                    {
                        if (_snapshotPool.Count < 3)
                        {
                            _snapshotPool.Push(frame.Snapshot);
                        }
                        _completedSequence = frame.Sequence;
                        if (fault is not null && _lastRasterException is null)
                        {
                            _lastRasterException = fault;
                        }
                        _isRasterBusy = false;
                        Monitor.PulseAll(_sync);
                    }
                }
                continue;
            }

            if (barrier is not null)
            {
                Exception? controlFault = null;
                try
                {
                    barrier.Action();
                }
                catch (Exception ex)
                {
                    controlFault = ex;
                }
                finally
                {
                    lock (_sync)
                    {
                        barrier.Fault = controlFault;
                        barrier.Completed = true;
                        _isRasterBusy = false;
                        Monitor.PulseAll(_sync);
                    }
                }
            }
        }
    }

    private void ThrowIfRasterFaultedLocked()
    {
        if (_lastRasterException is null) return;
        var ex = _lastRasterException;
        _lastRasterException = null;
        ExceptionDispatchInfo.Capture(ex).Throw();
    }

    public void TrimSnapshotPool()
    {
        lock (_sync)
        {
            while (_snapshotPool.Count > 0)
            {
                var dl = _snapshotPool.Pop();
                dl.Clear();
                dl.TrimExcess();
            }
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;

        lock (_sync)
        {
            _stopRequested = true;
            if (_hasPendingFrame)
            {
                _pendingFrame.Snapshot.Clear();
                _pendingFrame = default;
                _hasPendingFrame = false;
            }
            while (_barrierQueue.Count > 0)
            {
                var pending = _barrierQueue.Dequeue();
                pending.Completed = true;
            }
            Monitor.PulseAll(_sync);
        }

        if (_thread.IsAlive && Environment.CurrentManagedThreadId != ThreadId)
        {
            _thread.Join();
        }

        _started.Dispose();
    }
}
