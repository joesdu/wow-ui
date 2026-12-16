using R3;
using WowUI.Core;

namespace WowUI.Reactive.R3;

/// <summary>
/// R3 FrameProvider tied directly to WowUI's Vsync / requestAnimationFrame loop.
/// Works identically on Desktop, Mobile, and single-threaded WebAssembly with zero ThreadPool dependency.
/// </summary>
public sealed class WowUiR3FrameProvider : FrameProvider
{
    private readonly List<IFrameRunnerWorkItem> _items = new();
    private long _frameCount;

    public override long GetFrameCount() => _frameCount;

    public override void Register(IFrameRunnerWorkItem callback)
    {
        _items.Add(callback);
    }

    public void AdvanceFrame()
    {
        _frameCount++;
        for (var i = _items.Count - 1; i >= 0; i--)
        {
            if (!_items[i].MoveNext(_frameCount))
            {
                _items.RemoveAt(i);
            }
        }
    }
}

public static class R3SignalExtensions
{
    public static IReadOnlySignal<T> ToSignal<T>(
        this Observable<T> source,
        T initialValue,
        ref WowUI.Core.DisposableBag disposables,
        ReactiveScheduler? scheduler = null)
    {
        var targetScheduler = scheduler ?? ReactiveScheduler.Current;
        var signal = new Signal<T>(initialValue, targetScheduler);
        var subscription = source.Subscribe(value => targetScheduler.PostToFrame(() => signal.Value = value));
        disposables.Add(subscription);
        return signal;
    }
}
