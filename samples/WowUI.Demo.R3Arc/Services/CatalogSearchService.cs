using WowUI.ArcDesign;

namespace WowUI.Demo.R3Arc.Services;

/// <summary>Catalog entry returned by <see cref="CatalogSearchService"/> for the R3 search-as-you-type demo.</summary>
public sealed record CatalogEntry(
    string Id,
    string Name,
    string Category,
    string Summary,
    ArcStatus Status);

/// <summary>Result payload returned by an async search operation.</summary>
public sealed record CatalogSearchResult(
    string Query,
    IReadOnlyList<CatalogEntry> Matches,
    int LatencyMs,
    long RequestId);

/// <summary>
/// Deterministic async catalog search service timed by <see cref="TimeProvider"/> so both live desktop usage
/// and headless unit tests can observe <c>AwaitOperation.Switch</c> cancellation without flaky sleeps.
/// </summary>
public sealed class CatalogSearchService(TimeProvider timeProvider)
{
    private static readonly CatalogEntry[] s_catalog =
    [
        new("r3-use", "UseR3()", "Hosting", "Wires per-window WowUiR3FrameProvider into Desktop/Mobile/Browser frame loops with 0% idle sleep.", ArcStatus.Info),
        new("r3-frame", "WowUiR3FrameProvider", "Frame Loop", "VSync/rAF-synchronized R3 FrameProvider with zero ThreadPool dependency and multi-window isolation.", ArcStatus.Info),
        new("r3-debounce-frame", "DebounceFrame()", "Operator", "Waits for N quiet UI frames before emitting; ideal for frame-exact input settling and WASM.", ArcStatus.Success),
        new("r3-throttle-first", "ThrottleFirstFrame()", "Operator", "Leading-edge frame gate preventing button double-clicks and burst event storms.", ArcStatus.Success),
        new("r3-chunk-frame", "ChunkFrame()", "Operator", "Batches high-frequency telemetry or pointer bursts into per-N-frame arrays.", ArcStatus.Info),
        new("r3-observe-frame", "ObserveOnFrame()", "Threading", "Marshals background thread emissions into ReactiveScheduler scope without SynchronizationContext.", ArcStatus.Warning),
        new("r3-to-signal", "ToSignal() / UseObservable()", "Bridge", "Converts any R3 Observable<T> into an O(1) fine-grained WowUI signal auto-disposed on unmount.", ArcStatus.Success),
        new("r3-to-observable", "Signal.ToObservable()", "Bridge", "Projects WowUI Signal<T> or Computed<T> back into a cold R3 pipeline for Debounce/Switch/CombineLatest.", ArcStatus.Success),
        new("r3-two-way", "ReactiveProperty.ToTwoWaySignal()", "MVVM/R3", "Version-guarded bidirectional sync between R3 ReactiveProperty<T> and WowUI Signal<T>.", ArcStatus.Info),
        new("r3-stream-state", "R3StreamState<T>", "Diagnostics", "Tracks Value, HasValue, EmissionCount, LastError, IsFaulted, and IsCompleted as signals.", ArcStatus.Warning),
        new("r3-async-cmd", "WowR3AsyncCommand", "Commands", "AOT-safe ICommand supporting Drop, Switch, Sequential, and Parallel AwaitOperation policies.", ArcStatus.Success),
        new("r3-add-to", "AddTo(WowComponent)", "Lifecycle", "Registers any R3 subscription into a component's LIFO unmount bag with zero leaks.", ArcStatus.Default),
        new("arc-stream", "ArcRealtimeStream", "ArcDesign Chart", "GPU-accelerated FIFO rolling time-series polyline chart with hover tooltips.", ArcStatus.Info),
        new("arc-gauge", "ArcGauge", "ArcDesign Chart", "240-degree cubic Bezier GPU radial gauge with semantic status coloring.", ArcStatus.Success),
        new("arc-sparkline", "ArcSparkline", "ArcDesign Chart", "Inline trend sparkline rendered via VectorPathTable with translucent area fill.", ArcStatus.Info),
        new("arc-metric", "ArcMetricCard", "ArcDesign Card", "KPI headline card supporting trend deltas, icons, captions, and sparklines.", ArcStatus.Default),
        new("arc-tabs", "ArcTabs", "ArcDesign Nav", "Line, Pill, and Card tab navigation with full keyboard arrow support.", ArcStatus.Default),
        new("arc-timeline", "ArcTimeline", "ArcDesign Activity", "Chronological status-tinted milestone stream for live audit & command logs.", ArcStatus.Warning),
        new("arc-input", "ArcInput", "ArcDesign Input", "Native GPU text input with prefix icons, clear button, and IME support.", ArcStatus.Default),
        new("arc-slider", "ArcSlider", "ArcDesign Slider", "Precision pointer & keyboard slider driving ReactiveProperty streams.", ArcStatus.Info),
        new("arc-button", "ArcButton", "ArcDesign Button", "7 variants, crisp AntD-calibrated corners, ICommand & Loading spinner binding.", ArcStatus.Success),
        new("arc-switch", "ArcSwitch", "ArcDesign Toggle", "Animated boolean toggle controlling live R3 subscriptions and feature flags.", ArcStatus.Default),
        new("arc-codeblock", "ArcCodeBlock", "ArcDesign Code", "Structured code display with line numbers and one-click clipboard copy.", ArcStatus.Default),
        new("wow-aot", "Native AOT Zero-Reflection", "Runtime", "Full PublishAot compatibility with 0 IL2xxx/IL3xxx warnings across WowUI + R3 + ArcDesign.", ArcStatus.Success)
    ];

    private long _nextRequestId;
    private int _totalRequests;
    private int _completedRequests;
    private int _canceledRequests;

    /// <summary>Full immutable catalog entries.</summary>
    public static IReadOnlyList<CatalogEntry> AllEntries => s_catalog;

    /// <summary>Simulated network latency in milliseconds (set to 0 for instant headless checks).</summary>
    public int SimulatedLatencyMs { get; set; } = 120;

    /// <summary>Total search invocations started.</summary>
    public int TotalRequests => Volatile.Read(ref _totalRequests);

    /// <summary>Total searches that finished without being canceled.</summary>
    public int CompletedRequests => Volatile.Read(ref _completedRequests);

    /// <summary>Total stale in-flight searches canceled by <see cref="R3.AwaitOperation.Switch"/>.</summary>
    public int CanceledRequests => Volatile.Read(ref _canceledRequests);

    /// <summary>Filters <see cref="AllEntries"/> asynchronously, honoring <paramref name="cancellationToken"/>.</summary>
    public async ValueTask<CatalogSearchResult> SearchAsync(string query, CancellationToken cancellationToken)
    {
        var reqId = Interlocked.Increment(ref _nextRequestId);
        Interlocked.Increment(ref _totalRequests);

        var latency = Math.Max(0, SimulatedLatencyMs);
        try
        {
            if (latency > 0)
            {
                await Task.Delay(TimeSpan.FromMilliseconds(latency), timeProvider, cancellationToken).ConfigureAwait(false);
            }
            cancellationToken.ThrowIfCancellationRequested();
        }
        catch (OperationCanceledException)
        {
            Interlocked.Increment(ref _canceledRequests);
            throw;
        }

        var trimmed = (query ?? string.Empty).Trim();
        IReadOnlyList<CatalogEntry> matches;
        if (trimmed.Length == 0)
        {
            matches = s_catalog;
        }
        else
        {
            var list = new List<CatalogEntry>(8);
            for (var i = 0; i < s_catalog.Length; i++)
            {
                var item = s_catalog[i];
                if (item.Name.Contains(trimmed, StringComparison.OrdinalIgnoreCase)
                    || item.Category.Contains(trimmed, StringComparison.OrdinalIgnoreCase)
                    || item.Summary.Contains(trimmed, StringComparison.OrdinalIgnoreCase))
                {
                    list.Add(item);
                }
            }
            matches = list;
        }

        Interlocked.Increment(ref _completedRequests);
        return new CatalogSearchResult(trimmed, matches, latency, reqId);
    }
}
