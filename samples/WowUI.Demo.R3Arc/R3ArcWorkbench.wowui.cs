using System.Globalization;
using R3;
using WowUI.ArcDesign;
using WowUI.Core;
using WowUI.Demo.R3Arc.Services;
using WowUI.Demo.R3Arc.ViewModels;
using WowUI.Layout;
using WowUI.Reactive;
using WowUI.Reactive.R3;
using WowUI.Style;
using DisposableBag = WowUI.Core.DisposableBag;

namespace WowUI.Demo.R3Arc;

/// <summary>
/// Interactive 4-tab ArcDesign workbench demonstrating WowUI's complete R3 reactive solution:
/// <c>UseR3()</c>, <see cref="WowUiR3FrameProvider"/>, <c>Signal.ToObservable()</c>,
/// <c>ReactiveProperty.ToTwoWaySignal()</c>, <see cref="WowR3AsyncCommand"/>, <see cref="R3StreamState{T}"/>,
/// <c>ObserveOnFrame()</c>, and zero-leak <c>AddTo(this)</c> component lifecycles.
/// </summary>
public partial class R3ArcWorkbench
{
    private readonly R3LabViewModel _vm;
    private readonly CatalogSearchService _searchService;
    private readonly WowUiR3FrameProvider _frameProvider;
    private readonly TimeProvider _timeProvider;

    private readonly Subject<double> _smoothedLoadSubject = new();
    private readonly List<double> _telemetryHistory = new(64);
    private readonly List<double> _chunkPeakHistory = new(32);
    private readonly List<ArcTimelineItem> _commandTimeline = new(16);
    private readonly List<ArcTimelineItem> _lifecycleTimeline = new(16);

    private Signal<string>? _searchQuery;
    private Signal<bool>? _streamRunningSignal;
    private Signal<double>? _cadenceSignal;
    private Signal<double>? _amplitudeSignal;
    private Signal<string>? _searchModeSignal;
    private Signal<string>? _projectNameSignal;
    private Signal<double>? _seatCountSignal;
    private Signal<bool>? _annualBillingSignal;
    private Signal<bool>? _includeSlaSignal;
    private Signal<bool>? _simulateFailureSignal;
    private Signal<string>? _commandPolicySignal;
    private Signal<bool>? _childMountedSignal;

    private IReadOnlySignal<PricingSnapshot>? _pricingSignal;
    private IReadOnlySignal<bool>? _canDeploySignal;

    private Signal<long>? _frameCounterSignal;
    private Signal<int>? _workItemsSignal;
    private Signal<int>? _telemetrySamplesSignal;
    private Signal<int>? _chunkBatchCountSignal;
    private Signal<int>? _burstEventsSignal;
    private Signal<double>? _currentLoadSignal;
    private Signal<double>? _peakChunkSignal;
    private Signal<int>? _sparkRevisionSignal;
    private Signal<double>? _lastDeltaMsSignal;

    private Signal<int>? _rawKeystrokesSignal;
    private Signal<bool>? _isSearchingSignal;
    private Signal<CatalogSearchResult>? _searchResultSignal;
    private Signal<int>? _searchRevisionSignal;

    private Signal<int>? _timelineRevisionSignal;
    private Signal<int>? _lifecycleRevisionSignal;
    private Signal<int>? _activeChildSubsSignal;
    private Signal<int>? _mergedFeedCountSignal;
    private Signal<string>? _themeObservableNoteSignal;
    private Signal<int>? _themeRevisionSignal;
    private Signal<string>? _targetFpsLabelSignal;
    private Signal<bool>? _isCustomFpsSignal;
    private Signal<string>? _executionModeLabelSignal;
    private Signal<bool>? _isSingleThreadedSignal;
    private Signal<string?>? _runtimeStatusBannerSignal;
    private Signal<double>? _searchLatencyMsSignal;
    private Signal<double>? _deployDelayMsSignal;

    private WowR3AsyncCommand? _deployDropCommand;
    private WowR3AsyncCommand? _deploySwitchCommand;
    private WowR3AsyncCommand? _deploySequentialCommand;

    private ActionDisposable? _activeTelemetrySub;
    private ActionDisposable? _activeSearchSub;
    private NodeId _mainScrollNode = NodeId.None;
    private int _sampleTickIndex;
    private int _busSeq;
    private int _commandEventSeq;
    private int _lifecycleEventSeq;

    /// <summary>Creates the workbench with DI-injected R3, ArcDesign, and demo services.</summary>
    public R3ArcWorkbench(
        ArcConfigProvider config,
        R3LabViewModel viewModel,
        CatalogSearchService searchService,
        WowUiR3FrameProvider frameProvider,
        TimeProvider timeProvider)
    {
        Config = config;
        _vm = viewModel;
        _searchService = searchService;
        _frameProvider = frameProvider;
        _timeProvider = timeProvider;
    }

    /// <summary>Underlying pure-R3 ViewModel.</summary>
    public R3LabViewModel ViewModel => _vm;

    /// <summary>Bound per-window R3 frame provider.</summary>
    public WowUiR3FrameProvider FrameProvider => _frameProvider;

    /// <summary>Optional notification invoked after theme changes (for host diagnostics).</summary>
    public Action? ThemeChanged { get; set; }

    /// <summary>Whether live desktop runtime buttons (FPS, thread mode, multi-window, screenshot, F12) are displayed.</summary>
    public bool ShowRuntimeControls { get; set; }

    /// <summary>Whether in-app F12 DevTools are available in this build.</summary>
    public bool IsDevToolsAvailable { get; set; }

    /// <summary>Host callback cycling <c>TargetFps</c> (VSync -> 60 -> 120 -> 144 -> 240 -> Uncapped).</summary>
    public Action? OnCycleTargetFps { get; set; }

    /// <summary>Host callback toggling Impeller execution mode (DualThread &lt;-&gt; SingleThread).</summary>
    public Action? OnToggleExecutionMode { get; set; }

    /// <summary>Host callback opening a secondary GPU window with its own isolated <see cref="WowUiR3FrameProvider"/>.</summary>
    public Action? OnOpenSecondaryWindow { get; set; }

    /// <summary>Host callback capturing a live GPU screenshot on demand.</summary>
    public Action? OnCaptureScreenshot { get; set; }

    /// <summary>Host callback toggling the native in-app F12 DevTools panel.</summary>
    public Action? OnToggleDevTools { get; set; }

    /// <summary>Formatted active FPS target label shown on the runtime toolbar button.</summary>
    public string TargetFpsLabel
    {
        get => _targetFpsLabelSignal?.Value ?? "VSync";
        set { if (_targetFpsLabelSignal is not null) _targetFpsLabelSignal.Value = value; }
    }

    /// <summary>True when a non-VSync manual FPS lock or uncapped mode is active.</summary>
    public bool IsCustomFps
    {
        get => _isCustomFpsSignal?.Value ?? false;
        set { if (_isCustomFpsSignal is not null) _isCustomFpsSignal.Value = value; }
    }

    /// <summary>Active render execution mode label (<c>DualThread</c> or <c>SingleThread</c>).</summary>
    public string ExecutionModeLabel
    {
        get => _executionModeLabelSignal?.Value ?? "DualThread";
        set { if (_executionModeLabelSignal is not null) _executionModeLabelSignal.Value = value; }
    }

    /// <summary>True while Impeller runs in single-threaded mode.</summary>
    public bool IsSingleThreaded
    {
        get => _isSingleThreadedSignal?.Value ?? false;
        set { if (_isSingleThreadedSignal is not null) _isSingleThreadedSignal.Value = value; }
    }

    /// <summary>Transient runtime status banner shown after actions like screenshot capture or opening a secondary window.</summary>
    public string? RuntimeStatusBanner
    {
        get => _runtimeStatusBannerSignal?.Value;
        set { if (_runtimeStatusBannerSignal is not null) _runtimeStatusBannerSignal.Value = value; }
    }

    /// <summary>Simulated deploy duration in ms (adjustable live on the Form tab; set to 0 in headless tests).</summary>
    public int DeployDelayMs
    {
        get => _deployDelayMsSignal is not null ? (int)Math.Round(_deployDelayMsSignal.Peek()) : _initialDeployDelayMs;
        set
        {
            _initialDeployDelayMs = Math.Clamp(value, 0, 1500);
            if (_deployDelayMsSignal is not null) _deployDelayMsSignal.Value = _initialDeployDelayMs;
        }
    }

    private int _initialDeployDelayMs = 320;

    /// <summary>Active child subscription count reported by <see cref="R3LiveChildWidget"/>.</summary>
    public int ActiveChildSubs => _activeChildSubsSignal?.Value ?? 0;

    /// <summary>Total telemetry samples emitted by the R3 <c>IntervalFrame</c> pipeline.</summary>
    public int TelemetrySampleCount => _telemetrySamplesSignal?.Value ?? 0;

    /// <summary>Total background-thread burst events processed through <c>ObserveOnFrame</c> + <c>ChunkFrame</c>.</summary>
    public int BurstEventsProcessed => _burstEventsSignal?.Value ?? 0;

    /// <summary>Total successful async command executions across all policies.</summary>
    public int TotalCommandExecutions =>
        (_deployDropCommand?.ExecutionCount.Value ?? 0)
        + (_deploySwitchCommand?.ExecutionCount.Value ?? 0)
        + (_deploySequentialCommand?.ExecutionCount.Value ?? 0);

    /// <summary>Live R3 stream fed into <see cref="R3LiveStreamChart"/>.</summary>
    public Observable<double> SmoothedLoadStream => _smoothedLoadSubject;

    /// <summary>Shared bus exposed to dynamically mounted <see cref="R3LiveChildWidget"/>.</summary>
    public Observable<string> ViewModelSharedBus => _vm.SharedBus;

    /// <summary>Snapshot of recent samples so switching tabs preserves chart history.</summary>
    public IReadOnlyList<double> TelemetryHistorySnapshot => _telemetryHistory.Count == 0
        ? Array.Empty<double>()
        : _telemetryHistory.ToArray();

    /// <summary>Top-level tab definitions for <see cref="ArcTabs"/>.</summary>
    public IReadOnlyList<ArcTabItem> TabItems { get; } =
    [
        new("telemetry", "Live Telemetry", ArcIconName.Activity, "Frame"),
        new("search", "Search & Switch", ArcIconName.Search, "Async"),
        new("form", "Two-Way & Commands", ArcIconName.SlidersHorizontal, "R3 VM"),
        new("lifecycle", "Lifecycle & Merge", ArcIconName.Layers, "0-Leak")
    ];

    public IReadOnlyList<ArcSegmentedOption> SearchModeOptions { get; } =
    [
        new("debounce-ms", "Debounce 220ms"),
        new("debounce-frame", "DebounceFrame 10f"),
        new("throttle-first", "ThrottleFirst 260ms")
    ];

    public IReadOnlyList<ArcSegmentedOption> CommandPolicyOptions { get; } =
    [
        new("drop", "Drop"),
        new("switch", "Switch"),
        new("sequential", "Sequential")
    ];

    // Theme helpers
    private ArcThemeConfig EffectiveArcConfig
    {
        get
        {
            _ = _themeRevisionSignal?.Value;
            return Config?.CurrentConfig ?? ArcThemeConfig.LightDefault;
        }
    }

    private bool IsDark => EffectiveArcConfig.Appearance == ArcAppearance.Dark;
    private bool IsLight => !IsDark;
    private bool IsCompact => EffectiveArcConfig.Density == ArcDensity.Compact;
    private ArcAccentPreset ActiveAccent => EffectiveArcConfig.Accent;
    private ArcCornerStyle ActiveCornerStyle => EffectiveArcConfig.CornerStyle;
    private string TargetFpsButtonText => $"FPS: {TargetFpsLabel}";
    private string ThemeObservableNotice => _themeObservableNoteSignal?.Value ?? "ArcConfigProvider.Theme.ToObservable() active";
    private double SearchLatencyMsValue => _searchLatencyMsSignal?.Value ?? _searchService.SimulatedLatencyMs;
    private string SearchLatencyLabelText => string.Create(CultureInfo.InvariantCulture, $"Simulated Search Latency (TimeProvider): {(int)Math.Round(SearchLatencyMsValue)} ms");
    private double DeployDelayMsValue => _deployDelayMsSignal?.Value ?? _initialDeployDelayMs;
    private string DeployDurationLabelText => string.Create(CultureInfo.InvariantCulture, $"Simulated Deploy Duration: {(int)Math.Round(DeployDelayMsValue)} ms");

    // Header & KPI computed properties
    private bool HasActiveWork => (_workItemsSignal?.Value ?? _frameProvider.ActiveWorkItemCount) > 0;
    private ArcStatus FrameWorkBadgeStatus => HasActiveWork ? ArcStatus.Success : ArcStatus.Default;
    private string FrameBadgeText => HasActiveWork
        ? string.Create(CultureInfo.InvariantCulture, $"Frame #{_frameCounterSignal?.Value ?? 0} · {_workItemsSignal?.Value ?? 0} active")
        : string.Create(CultureInfo.InvariantCulture, $"Frame #{_frameCounterSignal?.Value ?? 0} · Idle (0% CPU)");

    private string KpiFrameValue => string.Create(CultureInfo.InvariantCulture, $"#{_frameCounterSignal?.Value ?? _frameProvider.GetFrameCount()}");
    private string KpiWorkItemsDelta => string.Create(CultureInfo.InvariantCulture, $"{_workItemsSignal?.Value ?? 0} items");
    private string KpiSamplesValue => (_telemetrySamplesSignal?.Value ?? 0).ToString(CultureInfo.InvariantCulture);
    private string KpiChunkDelta => string.Create(CultureInfo.InvariantCulture, $"{_chunkBatchCountSignal?.Value ?? 0} chunks");

    private string KpiSearchSavedValue
    {
        get
        {
            var raw = _rawKeystrokesSignal?.Value ?? 0;
            _ = _searchRevisionSignal?.Value;
            var dispatched = _searchService.TotalRequests;
            var saved = Math.Max(0, raw - dispatched);
            return string.Create(CultureInfo.InvariantCulture, $"{saved} saved");
        }
    }

    private string KpiSearchRatioDelta
    {
        get
        {
            _ = _searchRevisionSignal?.Value;
            return string.Create(CultureInfo.InvariantCulture, $"{_searchService.CompletedRequests} done");
        }
    }

    private string KpiCommandRunsValue => TotalCommandExecutions.ToString(CultureInfo.InvariantCulture);
    private string KpiCommandPolicyDelta => (CommandPolicyValue ?? "drop").ToUpperInvariant();

    // Tab 1 properties
    private bool StreamRunningValue => _streamRunningSignal?.Value ?? true;
    private double CadenceValue => _cadenceSignal?.Value ?? 4.0;
    private double AmplitudeValue => _amplitudeSignal?.Value ?? 18.0;
    private string CadenceLabelText => string.Create(CultureInfo.InvariantCulture, $"IntervalFrame Cadence: every {(int)Math.Round(CadenceValue)} frames");
    private string AmplitudeLabelText => string.Create(CultureInfo.InvariantCulture, $"Wave Noise Amplitude: ±{AmplitudeValue:0}%");
    private double CurrentLoadValue => _currentLoadSignal?.Value ?? 42.0;
    private float PeakLoadPercent => (float)Math.Clamp(_peakChunkSignal?.Value ?? CurrentLoadValue, 0.0, 100.0);
    private ArcStatus LoadGaugeStatus => CurrentLoadValue switch
    {
        >= 82.0 => ArcStatus.Danger,
        >= 64.0 => ArcStatus.Warning,
        _ => ArcStatus.Info
    };
    private string BurstSummaryBadge => string.Create(CultureInfo.InvariantCulture, $"BG Burst Events: {_burstEventsSignal?.Value ?? 0}");
    private string ChunkSummaryBadge => string.Create(CultureInfo.InvariantCulture, $"ChunkFrame(4) Batches: {_chunkBatchCountSignal?.Value ?? 0}");
    private string LastDeltaBadge => string.Create(CultureInfo.InvariantCulture, $"Last dt: {_lastDeltaMsSignal?.Value ?? 0.0:F1} ms");
    private string ChunkPeakLatestText => string.Create(CultureInfo.InvariantCulture, $"Latest peak: {PeakLoadPercent:F1}%");

    private IReadOnlyList<double> ChunkPeakHistory
    {
        get
        {
            _ = _sparkRevisionSignal?.Value;
            return _chunkPeakHistory.Count >= 2 ? _chunkPeakHistory.ToArray() : [38.0, 44.0, 41.0, 49.0];
        }
    }

    // Tab 2 properties
    private string SearchInputValue => _searchQuery?.Value ?? string.Empty;
    private string SearchModeValue => _searchModeSignal?.Value ?? "debounce-ms";
    private bool IsSearchingValue => _isSearchingSignal?.Value ?? false;
    private float SearchProgressValue => IsSearchingValue ? 50f : 100f;
    private string SearchStatusLabel
    {
        get
        {
            if (IsSearchingValue) return "Running async SelectAwait(..., AwaitOperation.Switch)...";
            var res = _searchResultSignal?.Value;
            if (res is null) return "Ready";
            return string.IsNullOrEmpty(res.Query)
                ? string.Create(CultureInfo.InvariantCulture, $"Showing all {res.Matches.Count} items (Req #{res.RequestId}, {res.LatencyMs}ms)")
                : string.Create(CultureInfo.InvariantCulture, $"Matched {res.Matches.Count} items for \"{res.Query}\" (Req #{res.RequestId}, {res.LatencyMs}ms)");
        }
    }
    private IReadOnlyList<CatalogEntry> SearchMatches => _searchResultSignal?.Value?.Matches ?? CatalogSearchService.AllEntries;
    private string RawKeystrokesText => (_rawKeystrokesSignal?.Value ?? 0).ToString(CultureInfo.InvariantCulture);
    private string DispatchedQueriesText { get { _ = _searchRevisionSignal?.Value; return _searchService.TotalRequests.ToString(CultureInfo.InvariantCulture); } }
    private string CompletedQueriesText { get { _ = _searchRevisionSignal?.Value; return _searchService.CompletedRequests.ToString(CultureInfo.InvariantCulture); } }
    private string CanceledQueriesText { get { _ = _searchRevisionSignal?.Value; return _searchService.CanceledRequests.ToString(CultureInfo.InvariantCulture); } }
    private string MatchCountText => string.Create(CultureInfo.InvariantCulture, $"{SearchMatches.Count} / {CatalogSearchService.AllEntries.Count}");

    // Tab 3 properties
    private string ProjectNameValue => _projectNameSignal?.Value ?? _vm.ProjectName.CurrentValue;
    private double SeatCountValue => _seatCountSignal?.Value ?? _vm.SeatCount.CurrentValue;
    private bool AnnualBillingValue => _annualBillingSignal?.Value ?? _vm.AnnualBilling.CurrentValue;
    private bool IncludeSlaValue => _includeSlaSignal?.Value ?? _vm.IncludeSla.CurrentValue;
    private bool SimulateFailureValue => _simulateFailureSignal?.Value ?? _vm.SimulateCommandFailure.CurrentValue;
    private string CommandPolicyValue => _commandPolicySignal?.Value ?? "drop";
    private PricingSnapshot ActivePricing => _pricingSignal?.Value ?? _vm.Pricing.CurrentValue;
    private bool CanDeployValue => _canDeploySignal?.Value ?? _vm.CanDeploy.CurrentValue;
    private string SeatCountLabelText => string.Create(CultureInfo.InvariantCulture, $"Cluster Seats (Two-Way ReactiveProperty<double>): {ActivePricing.Seats} seats");
    private string PricingSummaryTitle => string.Create(CultureInfo.InvariantCulture, $"${ActivePricing.MonthlyTotal:N2} / mo  (${ActivePricing.MonthlyPerSeat:N2}/seat · {ActivePricing.DiscountPercent}% off)");
    private string PricingValidationHint => ActivePricing.ValidationHint;
    private string MonthlyTotalText => string.Create(CultureInfo.InvariantCulture, $"${ActivePricing.MonthlyTotal:N2}");
    private string AnnualTotalText => string.Create(CultureInfo.InvariantCulture, $"${ActivePricing.AnnualTotal:N2}");

    private WowR3AsyncCommand? ActiveDeployCommand => CommandPolicyValue switch
    {
        "switch" => _deploySwitchCommand,
        "sequential" => _deploySequentialCommand,
        _ => _deployDropCommand
    };

    private bool IsDeployRunning => ActiveDeployCommand?.IsRunning.Value ?? false;
    private string? DeployErrorText => ActiveDeployCommand?.LastError.Value?.Message;
    private string DeployButtonText => IsDeployRunning
        ? $"Deploying ({CommandPolicyValue})..."
        : $"Deploy ({CommandPolicyValue})";
    private string CommandStatsText
    {
        get
        {
            var cmd = ActiveDeployCommand;
            return cmd is null
                ? "0 / 0"
                : string.Create(CultureInfo.InvariantCulture, $"{cmd.ExecutionCount.Value} ok / {cmd.CanceledCount.Value} canceled");
        }
    }

    private IReadOnlyList<ArcTimelineItem> CommandTimelineItems
    {
        get
        {
            _ = _timelineRevisionSignal?.Value;
            return _commandTimeline.Count == 0
                ? [new("cmd-seed", "WowR3AsyncCommand Ready", "Click Deploy to test Drop / Switch / Sequential policies", "init", ArcStatus.Info, ArcIconName.Command)]
                : _commandTimeline.ToArray();
        }
    }

    // Tab 4 properties
    private bool ChildMountedValue => _childMountedSignal?.Value ?? true;
    private string ChildSubCountBadge => string.Create(CultureInfo.InvariantCulture, $"Child Subscriptions: {ActiveChildSubs}");
    private string FrameWorkItemsBadge => string.Create(CultureInfo.InvariantCulture, $"FrameProvider ActiveWorkItems: {_workItemsSignal?.Value ?? _frameProvider.ActiveWorkItemCount}");
    private string MergedFeedCountBadge => string.Create(CultureInfo.InvariantCulture, $"Merged Events: {_mergedFeedCountSignal?.Value ?? 0}");

    private IReadOnlyList<ArcTimelineItem> LifecycleTimelineItems
    {
        get
        {
            _ = _lifecycleRevisionSignal?.Value;
            return _lifecycleTimeline.Count == 0
                ? [new("lc-seed", "Merged R3 Stream Listening", "Combines SharedBus, Theme changes & Child mount state", "init", ArcStatus.Info, ArcIconName.Layers)]
                : _lifecycleTimeline.ToArray();
        }
    }

    // Code snippets shown in ArcCodeBlock
    private static string TelemetrySnippet =>
        "builder.UseR3(); // Per-window WowUiR3FrameProvider\n" +
        "builder.UseArcDesign();\n\n" +
        "frameProvider.IntervalFrame(cadence)\n" +
        "  .Scan(42.0, (prev, _) => Smooth(prev))\n" +
        "  .SubscribeWith(chart, static (v, c) => c.PushSample(v), this);\n\n" +
        "bgSubject.ObserveOnFrame()\n" +
        "  .ChunkFrame(4, frameProvider)\n" +
        "  .SubscribeWith(OnBatch, this);";

    private static string SearchSnippet =>
        "SearchQuery.ToObservable()\n" +
        "  .Debounce(TimeSpan.FromMilliseconds(220), timeProvider)\n" +
        "  .DistinctUntilChanged()\n" +
        "  .SelectAwait(search.SearchAsync, AwaitOperation.Switch)\n" +
        "  .BindToSignal(SearchResult, this);";

    private static string FormSnippet =>
        "// Pure R3 ViewModel -> WowUI Signal two-way sync\n" +
        "var seats = this.UseTwoWayReactiveProperty(vm.SeatCount);\n" +
        "var canDeploy = this.UseReactiveProperty(vm.CanDeploy);\n\n" +
        "var deployCmd = new WowR3AsyncCommand(\n" +
        "  DeployAsync, canDeploy, AwaitOperation.Switch).AddTo(this);\n" +
        "// <ArcButton Command={deployCmd} Loading={deployCmd.IsRunning.Value} />";

    private static string LifecycleSnippet =>
        "// Inside R3LiveChildWidget:\n" +
        "_busState = this.UseStreamState(SharedBus, \"Waiting...\");\n" +
        "_ticks = this.UseObservable(\n" +
        "  this.UseFrameProvider().IntervalFrame(12)\n" +
        "    .Scan(0, (n, _) => n + 1), 0);\n" +
        "// Automatically disposed in LIFO order on Unmount!";

    // Tab & Theme actions
    public void SelectTab(string tabKey)
    {
        if (string.IsNullOrWhiteSpace(tabKey)) return;
        ActiveTabKey = tabKey;
        if (MountedArena is { } arena && !_mainScrollNode.IsNone && arena.IsAlive(_mainScrollNode))
        {
            _ = LayoutStyleTable.SetScrollOffset(arena, _mainScrollNode, 0f, 0f);
        }
    }

    public void SelectLight() { Config?.SetAppearance(ArcAppearance.Light); NotifyThemeChanged(); }
    public void SelectDark() { Config?.SetAppearance(ArcAppearance.Dark); NotifyThemeChanged(); }
    public void SelectDefaultDensity() { Config?.SetDensity(ArcDensity.Default); NotifyThemeChanged(); }
    public void SelectCompactDensity() { Config?.SetDensity(ArcDensity.Compact); NotifyThemeChanged(); }
    public void SelectAccent(ArcAccentPreset accent) { Config?.SetAccent(accent); NotifyThemeChanged(); }
    public void SelectCornerStyle(ArcCornerStyle cornerStyle) { Config?.SetCornerStyle(cornerStyle); NotifyThemeChanged(); }

    public void ResetThemeOptions()
    {
        Config?.UpdateTheme(new ArcThemeConfig
        {
            Appearance = ArcAppearance.Light,
            Density = ArcDensity.Default,
            Accent = ArcAccentPreset.Blue,
            CornerStyle = ArcCornerStyle.AntD
        });
        NotifyThemeChanged();
    }

    public void HandleCycleTargetFps() => OnCycleTargetFps?.Invoke();
    public void HandleToggleExecutionMode() => OnToggleExecutionMode?.Invoke();
    public void HandleOpenSecondaryWindow() => OnOpenSecondaryWindow?.Invoke();
    public void HandleCaptureScreenshot() => OnCaptureScreenshot?.Invoke();
    public void HandleToggleDevTools() => OnToggleDevTools?.Invoke();
    public void ClearRuntimeStatusBanner() => RuntimeStatusBanner = null;

    public void SetSearchLatencyMs(double ms)
    {
        var clamped = Math.Clamp((int)Math.Round(ms), 0, 600);
        _searchService.SimulatedLatencyMs = clamped;
        if (_searchLatencyMsSignal is not null) _searchLatencyMsSignal.Value = clamped;
    }

    public void SetDeployDelayMs(double ms) => DeployDelayMs = (int)Math.Round(ms);

    public static string FormatCornerStyle(ArcCornerStyle style)
    {
        if (style == ArcCornerStyle.Compact) return "Compact";
        if (style == ArcCornerStyle.Square) return "Square";
        if (style == ArcCornerStyle.ArcOriginal) return "Original";
        return "AntD";
    }

    private void NotifyThemeChanged()
    {
        if (_themeRevisionSignal is not null) _themeRevisionSignal.Value = _themeRevisionSignal.Peek() + 1;
        ThemeChanged?.Invoke();
    }

    // Tab 1 actions
    public void SetStreamRunning(bool running)
    {
        if (_streamRunningSignal is not null) _streamRunningSignal.Value = running;
        else _vm.StreamRunning.Value = running;
    }

    public void SetCadence(double frames)
    {
        var clamped = Math.Clamp(Math.Round(frames), 1.0, 20.0);
        if (_cadenceSignal is not null) _cadenceSignal.Value = clamped;
        else _vm.SampleCadenceFrames.Value = clamped;
    }

    public void SetAmplitude(double amp)
    {
        var clamped = Math.Clamp(amp, 4.0, 36.0);
        if (_amplitudeSignal is not null) _amplitudeSignal.Value = clamped;
        else _vm.NoiseAmplitude.Value = clamped;
    }

    public void TriggerBackgroundBurst()
    {
        var scheduler = _frameProvider.Scheduler;
        var amp = AmplitudeValue;
        var burstSubject = new Subject<double>();

        // Bounded 240-event background burst -> ObserveOnFrame -> ChunkFrame(4) -> auto-completes so ActiveWorkItemCount returns to 0!
        burstSubject
            .Take(240)
            .ObserveOnFrame(scheduler)
            .ChunkFrame(4, _frameProvider)
            .SubscribeWith(
                onNext: batch =>
                {
                    if (batch.Length == 0) return;
                    var peak = 0.0;
                    for (var i = 0; i < batch.Length; i++)
                    {
                        if (batch[i] > peak) peak = batch[i];
                    }
                    if (_burstEventsSignal is not null) _burstEventsSignal.Value = _burstEventsSignal.Peek() + batch.Length;
                    if (_chunkBatchCountSignal is not null) _chunkBatchCountSignal.Value = _chunkBatchCountSignal.Peek() + 1;
                    RecordChunkPeak(peak);
                    PushTelemetrySample(peak);
                    RefreshFrameTelemetry();
                },
                onErrorResume: null,
                onCompleted: _ =>
                {
                    burstSubject.Dispose();
                    RefreshFrameTelemetry();
                },
                owner: this,
                scheduler: scheduler);

        _ = Task.Run(() =>
        {
            for (var i = 0; i < 240; i++)
            {
                var sample = 48.0 + Math.Sin(i * 0.25) * amp + (i % 7) * 1.4;
                burstSubject.OnNext(Math.Clamp(sample, 5.0, 98.0));
            }
            burstSubject.OnCompleted();
        });
    }

    public void ResetTelemetry()
    {
        _telemetryHistory.Clear();
        _chunkPeakHistory.Clear();
        _sampleTickIndex = 0;
        if (_telemetrySamplesSignal is not null) _telemetrySamplesSignal.Value = 0;
        if (_chunkBatchCountSignal is not null) _chunkBatchCountSignal.Value = 0;
        if (_burstEventsSignal is not null) _burstEventsSignal.Value = 0;
        if (_currentLoadSignal is not null) _currentLoadSignal.Value = 42.0;
        if (_peakChunkSignal is not null) _peakChunkSignal.Value = 42.0;
        if (_sparkRevisionSignal is not null) _sparkRevisionSignal.Value = _sparkRevisionSignal.Peek() + 1;
    }

    // Tab 2 actions
    public void HandleSearchInput(string text)
    {
        var next = text ?? string.Empty;
        if (_rawKeystrokesSignal is not null) _rawKeystrokesSignal.Value = _rawKeystrokesSignal.Peek() + 1;
        if (_searchQuery is not null) _searchQuery.Value = next;
    }

    public void SetSearchMode(string mode)
    {
        if (_searchModeSignal is not null) _searchModeSignal.Value = mode;
        else _vm.SearchOperatorMode.Value = mode;
    }

    public void ApplySearchPreset(string query) => HandleSearchInput(query);

    public void SimulateRapidTypingBurst()
    {
        // Fires 4 rapid inputs in sequence to showcase Debounce + AwaitOperation.Switch collapsing stale work.
        HandleSearchInput("F");
        HandleSearchInput("Fr");
        HandleSearchInput("Fra");
        HandleSearchInput("Frame");
    }

    // Tab 3 actions
    public void SetProjectName(string value) { if (_projectNameSignal is not null) _projectNameSignal.Value = value ?? string.Empty; }
    public void SetSeatCount(double value) { if (_seatCountSignal is not null) _seatCountSignal.Value = value; }
    public void SetAnnualBilling(bool value) { if (_annualBillingSignal is not null) _annualBillingSignal.Value = value; }
    public void SetIncludeSla(bool value) { if (_includeSlaSignal is not null) _includeSlaSignal.Value = value; }
    public void SetSimulateFailure(bool value) { if (_simulateFailureSignal is not null) _simulateFailureSignal.Value = value; }
    public void SetCommandPolicy(string policy) { if (_commandPolicySignal is not null) _commandPolicySignal.Value = policy; }
    public void CancelActiveDeploy() => ActiveDeployCommand?.CancelActive();

    public void MutateSeatsFromBackground()
    {
        // Mutates the pure R3 ReactiveProperty from a background thread; TwoWayReactivePropertyBinding marshals safely onto UI thread.
        var prop = _vm.SeatCount;
        var next = prop.CurrentValue >= 80.0 ? 16.0 : prop.CurrentValue + 12.0;
        _ = Task.Run(() => prop.Value = next);
    }

    // Tab 4 actions
    public void SetChildMounted(bool mounted) { if (_childMountedSignal is not null) _childMountedSignal.Value = mounted; }

    public void SendBusBroadcast()
    {
        var seq = Interlocked.Increment(ref _busSeq);
        _vm.PublishBusEvent($"Broadcast #{seq} @ Frame #{_frameProvider.GetFrameCount()}");
    }

    public void SendBusRecoverableError()
    {
        var seq = Interlocked.Increment(ref _busSeq);
        _vm.PublishRecoverableBusError($"Simulated transient transport glitch #{seq} (stream kept alive via OnErrorResume)");
    }

    private void HandleChildActiveCountChanged(int count)
    {
        if (_activeChildSubsSignal is not null)
        {
            _activeChildSubsSignal.Value = count;
        }
        RefreshFrameTelemetry();
        if (count == 0)
        {
            _frameProvider.Scheduler.PostToFrame(() => _frameProvider.Scheduler.PostToFrame(RefreshFrameTelemetry));
        }
        AppendLifecycleEvent(
            count > 0 ? "Child Widget Mounted" : "Child Widget Unmounted (0 leaks)",
            count > 0 ? "R3LiveChildWidget attached UseStreamState + IntervalFrame(12)" : "All child R3 subscriptions disposed in LIFO order",
            count > 0 ? ArcStatus.Info : ArcStatus.Success);
    }

    /// <summary>Refreshes frame count & active work-item badges on demand (called by frame callbacks or host tests).</summary>
    public void RefreshFrameTelemetry()
    {
        if (_frameCounterSignal is not null) _frameCounterSignal.Value = _frameProvider.GetFrameCount();
        if (_workItemsSignal is not null) _workItemsSignal.Value = _frameProvider.ActiveWorkItemCount;
        if (_lastDeltaMsSignal is not null) _lastDeltaMsSignal.Value = _frameProvider.LastDeltaMs;
    }

    partial void OnBuilding(ref ComponentMountContext ctx, ref DisposableBag disposables)
    {
        AttachArena(ctx.Arena);
        var scheduler = ReactiveScheduler.Current;

        // 1. Two-way bind every R3 ReactiveProperty<T> in R3LabViewModel to WowUI Signals (auto-disposed on unmount).
        _streamRunningSignal = this.UseTwoWayReactiveProperty(_vm.StreamRunning, scheduler);
        _cadenceSignal = this.UseTwoWayReactiveProperty(_vm.SampleCadenceFrames, scheduler);
        _amplitudeSignal = this.UseTwoWayReactiveProperty(_vm.NoiseAmplitude, scheduler);
        _searchModeSignal = this.UseTwoWayReactiveProperty(_vm.SearchOperatorMode, scheduler);
        _projectNameSignal = this.UseTwoWayReactiveProperty(_vm.ProjectName, scheduler);
        _seatCountSignal = this.UseTwoWayReactiveProperty(_vm.SeatCount, scheduler);
        _annualBillingSignal = this.UseTwoWayReactiveProperty(_vm.AnnualBilling, scheduler);
        _includeSlaSignal = this.UseTwoWayReactiveProperty(_vm.IncludeSla, scheduler);
        _simulateFailureSignal = this.UseTwoWayReactiveProperty(_vm.SimulateCommandFailure, scheduler);
        _commandPolicySignal = this.UseTwoWayReactiveProperty(_vm.CommandPolicy, scheduler);
        _childMountedSignal = this.UseTwoWayReactiveProperty(_vm.ChildSubscriberMounted, scheduler);

        // 2. Read-only CombineLatest projections from pure R3 ViewModel.
        _pricingSignal = this.UseReactiveProperty(_vm.Pricing, scheduler);
        _canDeploySignal = this.UseReactiveProperty(_vm.CanDeploy, scheduler);

        // 3. UI signals driven by R3 streams.
        _searchQuery = new Signal<string>(string.Empty, scheduler);
        _frameCounterSignal = new Signal<long>(_frameProvider.GetFrameCount(), scheduler);
        _workItemsSignal = new Signal<int>(_frameProvider.ActiveWorkItemCount, scheduler);
        _telemetrySamplesSignal = new Signal<int>(0, scheduler);
        _chunkBatchCountSignal = new Signal<int>(0, scheduler);
        _burstEventsSignal = new Signal<int>(0, scheduler);
        _currentLoadSignal = new Signal<double>(42.0, scheduler);
        _peakChunkSignal = new Signal<double>(42.0, scheduler);
        _sparkRevisionSignal = new Signal<int>(0, scheduler);
        _lastDeltaMsSignal = new Signal<double>(0.0, scheduler);
        _rawKeystrokesSignal = new Signal<int>(0, scheduler);
        _isSearchingSignal = new Signal<bool>(false, scheduler);
        _searchResultSignal = new Signal<CatalogSearchResult>(
            new CatalogSearchResult(string.Empty, CatalogSearchService.AllEntries, 0, 0), scheduler);
        _searchRevisionSignal = new Signal<int>(0, scheduler);
        _timelineRevisionSignal = new Signal<int>(0, scheduler);
        _lifecycleRevisionSignal = new Signal<int>(0, scheduler);
        _activeChildSubsSignal = new Signal<int>(0, scheduler);
        _mergedFeedCountSignal = new Signal<int>(0, scheduler);
        _themeObservableNoteSignal = new Signal<string>("ArcConfigProvider.Theme.ToObservable() ready", scheduler);
        _themeRevisionSignal = new Signal<int>(0, scheduler);
        _targetFpsLabelSignal = new Signal<string>("VSync", scheduler);
        _isCustomFpsSignal = new Signal<bool>(false, scheduler);
        _executionModeLabelSignal = new Signal<string>("DualThread", scheduler);
        _isSingleThreadedSignal = new Signal<bool>(false, scheduler);
        _runtimeStatusBannerSignal = new Signal<string?>(null, scheduler);
        _searchLatencyMsSignal = new Signal<double>(_searchService.SimulatedLatencyMs, scheduler);
        _deployDelayMsSignal = new Signal<double>(_initialDeployDelayMs, scheduler);

        // 4. Seed initial chart points so the first frame already looks rich.
        if (_telemetryHistory.Count == 0)
        {
            for (var i = 0; i < 16; i++)
            {
                var seedVal = 40.0 + Math.Sin(i * 0.45) * 14.0;
                _telemetryHistory.Add(seedVal);
            }
            _chunkPeakHistory.AddRange([44.0, 51.0, 48.0, 56.0, 52.0, 47.0]);
        }

        // 5. Wire ArcConfigProvider.Theme -> R3 Observable<ResolvedTheme> via Signal.ToObservable().
        if (Config is { } cfg)
        {
            cfg.Theme.ToObservable(emitInitialValue: true, scheduler)
                .Select(_ =>
                {
                    var current = cfg.CurrentConfig;
                    return $"Theme stream -> {current.Appearance} / {current.Density} / {current.Accent}";
                })
                .BindToSignal(_themeObservableNoteSignal, this);
        }

        // 6. Wire reactive telemetry stream rebuilder (pausing disposes IntervalFrame so ActiveWorkItemCount -> 0!).
        disposables.Add(new ReactiveEffect(() =>
        {
            var running = _streamRunningSignal.Value;
            var cadence = Math.Clamp((int)Math.Round(_cadenceSignal.Value), 1, 20);
            RebuildTelemetryPipeline(running, cadence, scheduler);
        }, scheduler));

        // 8. Wire reactive search pipeline rebuilder (Signal.ToObservable -> Debounce/DebounceFrame/ThrottleFirst -> SelectAwait Switch).
        disposables.Add(new ReactiveEffect(() =>
        {
            var mode = _searchModeSignal.Value;
            RebuildSearchPipeline(mode, scheduler);
        }, scheduler));

        // 9. Build three WowR3AsyncCommand instances (Drop / Switch / Sequential) sharing VM CanDeploy signal.
        _deployDropCommand = new WowR3AsyncCommand(
            ct => ExecuteDeployAsync("Drop", ct),
            _canDeploySignal,
            AwaitOperation.Drop,
            scheduler).AddTo(this);
        _deploySwitchCommand = new WowR3AsyncCommand(
            ct => ExecuteDeployAsync("Switch", ct),
            _canDeploySignal,
            AwaitOperation.Switch,
            scheduler).AddTo(this);
        _deploySequentialCommand = new WowR3AsyncCommand(
            ct => ExecuteDeployAsync("Sequential", ct),
            _canDeploySignal,
            AwaitOperation.Sequential,
            scheduler).AddTo(this);

        // 10. Wire Observable.Merge combining SharedBus + Theme switches + Child mount toggles into Lifecycle timeline.
        var busFeed = _vm.SharedBus.Select(static msg => (Title: "SharedBus Broadcast", Desc: msg, Tone: ArcStatus.Info));
        var childFeed = _vm.ChildSubscriberMounted
            .Skip(1)
            .Select(static m => (
                Title: m ? "Toggle -> Mount Child" : "Toggle -> Unmount Child",
                Desc: m ? "Mounting R3LiveChildWidget into retained tree" : "Disposing R3LiveChildWidget subscriptions",
                Tone: m ? ArcStatus.Info : ArcStatus.Success));

        Observable.Merge(busFeed, childFeed)
            .SubscribeWith(
                onNext: ev =>
                {
                    _mergedFeedCountSignal.Value = _mergedFeedCountSignal.Peek() + 1;
                    AppendLifecycleEvent(ev.Title, ev.Desc, ev.Tone);
                },
                onErrorResume: ex =>
                {
                    _mergedFeedCountSignal.Value = _mergedFeedCountSignal.Peek() + 1;
                    AppendLifecycleEvent("Bus OnErrorResume", ex.Message, ArcStatus.Warning);
                },
                onCompleted: null,
                owner: this,
                scheduler: scheduler);

        new ActionDisposable(() =>
        {
            _activeTelemetrySub?.Dispose();
            _activeTelemetrySub = null;
            _activeSearchSub?.Dispose();
            _activeSearchSub = null;
            _mainScrollNode = NodeId.None;
        }).AddTo(this);
    }

    partial void OnBuilt(ref ComponentMountContext ctx, NodeId rootNode, ref DisposableBag disposables)
    {
        BindConfigThemeIfPresent(ctx.Arena, rootNode, ref disposables);
    }

    protected override void RegisterOwnStyleSheet(
        NodeArena arena,
        in ResolvedTheme theme,
        StyleSheetCache cache,
        ArcConfigProvider? config)
    {
        var token = ResolveArcToken(in theme, config, out var patchHash);
        ActiveStyleSheet = RegisterGeneratedStyleSheet(arena, in theme, in token, cache, patchHash);
    }

    private void RebuildTelemetryPipeline(bool running, int cadenceFrames, ReactiveScheduler scheduler)
    {
        _activeTelemetrySub?.Dispose();
        _activeTelemetrySub = null;

        if (!running)
        {
            RefreshFrameTelemetry();
            // R3 removes disposed IFrameRunnerWorkItems on the next AdvanceFrame(); refresh badges once more after that frame.
            scheduler.PostToFrame(() => scheduler.PostToFrame(RefreshFrameTelemetry));
            return;
        }

        var localBag = new DisposableBag();
        var stream = _frameProvider
            .IntervalFrame(cadenceFrames)
            .Scan(_currentLoadSignal?.Peek() ?? 42.0, (prev, _) =>
            {
                var step = Interlocked.Increment(ref _sampleTickIndex);
                var amp = _amplitudeSignal?.Peek() ?? 18.0;
                var target = 50.0 + Math.Sin(step * 0.34) * amp + Math.Cos(step * 0.13) * (amp * 0.45);
                var smoothed = prev * 0.45 + target * 0.55;
                return Math.Clamp(smoothed, 6.0, 96.0);
            })
            .Share();

        // Push every sample to chart + KPI signals.
        stream.SubscribeWith(value =>
        {
            PushTelemetrySample(value);
            RefreshFrameTelemetry();
        }, ref localBag, scheduler);

        // Simultaneously chunk every 4 frames into peak sparkline series.
        stream.ChunkFrame(4, _frameProvider)
            .SubscribeWith(batch =>
            {
                if (batch.Length == 0) return;
                var max = 0.0;
                for (var i = 0; i < batch.Length; i++)
                {
                    if (batch[i] > max) max = batch[i];
                }
                _chunkBatchCountSignal!.Value = _chunkBatchCountSignal.Peek() + 1;
                RecordChunkPeak(max);
            }, ref localBag, scheduler);

        _activeTelemetrySub = new ActionDisposable(localBag.Dispose);
        RefreshFrameTelemetry();
    }

    private void RebuildSearchPipeline(string mode, ReactiveScheduler scheduler)
    {
        _activeSearchSub?.Dispose();
        _activeSearchSub = null;
        if (_searchQuery is null) return;

        var raw = _searchQuery.ToObservable(emitInitialValue: false, scheduler);
        Observable<string> gated = mode switch
        {
            "debounce-frame" => raw.DebounceFrame(10, _frameProvider),
            "throttle-first" => raw.ThrottleFirst(TimeSpan.FromMilliseconds(260), _timeProvider),
            _ => raw.Debounce(TimeSpan.FromMilliseconds(220), _timeProvider)
        };

        var localBag = new DisposableBag();
        gated
            .Select(static q => (q ?? string.Empty).Trim())
            .DistinctUntilChanged()
            .SelectAwait(async (q, ct) =>
            {
                scheduler.PostToFrame(() =>
                {
                    if (_isSearchingSignal is not null) _isSearchingSignal.Value = true;
                });
                return await _searchService.SearchAsync(q, ct).ConfigureAwait(false);
            }, AwaitOperation.Switch)
            .SubscribeWith(result =>
            {
                scheduler.Batch(() =>
                {
                    if (_searchResultSignal is not null) _searchResultSignal.Value = result;
                    if (_isSearchingSignal is not null) _isSearchingSignal.Value = false;
                    if (_searchRevisionSignal is not null) _searchRevisionSignal.Value = _searchRevisionSignal.Peek() + 1;
                });
                RefreshFrameTelemetry();
            }, ref localBag, scheduler);

        _activeSearchSub = new ActionDisposable(localBag.Dispose);
        RefreshFrameTelemetry();
    }

    private async ValueTask ExecuteDeployAsync(string policyName, CancellationToken ct)
    {
        var snap = ActivePricing;
        var runId = Interlocked.Increment(ref _commandEventSeq);
        var shouldFail = _vm.SimulateCommandFailure.CurrentValue;

        var scheduler = _frameProvider.Scheduler;
        scheduler.PostToFrame(() =>
            AppendCommandEvent($"#{runId} Started ({policyName})", $"Deploying '{snap.ProjectName}' ({snap.Seats} seats, ${snap.MonthlyTotal:N2}/mo)", ArcStatus.Info));

        try
        {
            if (DeployDelayMs > 0)
            {
                await Task.Delay(TimeSpan.FromMilliseconds(DeployDelayMs), _timeProvider, ct).ConfigureAwait(false);
            }
            ct.ThrowIfCancellationRequested();

            if (shouldFail)
            {
                throw new InvalidOperationException($"Simulated rollout failure for '{snap.ProjectName}' (run #{runId}).");
            }

            scheduler.PostToFrame(() =>
                AppendCommandEvent($"#{runId} Succeeded ({policyName})", $"Cluster '{snap.ProjectName}' live on NImpeller Vulkan.", ArcStatus.Success));
        }
        catch (OperationCanceledException)
        {
            scheduler.PostToFrame(() =>
                AppendCommandEvent($"#{runId} Canceled ({policyName})", "Superseded by newer Switch trigger or manual CancelActive().", ArcStatus.Warning));
            throw;
        }
        catch (Exception ex)
        {
            scheduler.PostToFrame(() =>
                AppendCommandEvent($"#{runId} Faulted ({policyName})", ex.Message, ArcStatus.Danger));
            throw;
        }
    }

    private void PushTelemetrySample(double value)
    {
        _telemetryHistory.Add(value);
        if (_telemetryHistory.Count > 48)
        {
            _telemetryHistory.RemoveRange(0, _telemetryHistory.Count - 48);
        }
        if (_currentLoadSignal is not null) _currentLoadSignal.Value = value;
        if (_telemetrySamplesSignal is not null) _telemetrySamplesSignal.Value = _telemetrySamplesSignal.Peek() + 1;
        _smoothedLoadSubject.OnNext(value);
    }

    private void RecordChunkPeak(double peak)
    {
        _chunkPeakHistory.Add(peak);
        if (_chunkPeakHistory.Count > 24)
        {
            _chunkPeakHistory.RemoveRange(0, _chunkPeakHistory.Count - 24);
        }
        if (_peakChunkSignal is not null) _peakChunkSignal.Value = peak;
        if (_sparkRevisionSignal is not null) _sparkRevisionSignal.Value = _sparkRevisionSignal.Peek() + 1;
    }

    private void AppendCommandEvent(string title, string description, ArcStatus status)
    {
        var id = Interlocked.Increment(ref _commandEventSeq);
        _commandTimeline.Insert(0, new ArcTimelineItem(
            $"cmd-{id}",
            title,
            description,
            string.Create(CultureInfo.InvariantCulture, $"F#{_frameProvider.GetFrameCount()}"),
            status,
            status switch
            {
                ArcStatus.Success => ArcIconName.CircleCheck,
                ArcStatus.Warning => ArcIconName.TriangleAlert,
                ArcStatus.Danger => ArcIconName.CircleAlert,
                _ => ArcIconName.Command
            }));
        if (_commandTimeline.Count > 8)
        {
            _commandTimeline.RemoveRange(8, _commandTimeline.Count - 8);
        }
        if (_timelineRevisionSignal is not null) _timelineRevisionSignal.Value = _timelineRevisionSignal.Peek() + 1;
    }

    private void AppendLifecycleEvent(string title, string description, ArcStatus status)
    {
        var id = Interlocked.Increment(ref _lifecycleEventSeq);
        _lifecycleTimeline.Insert(0, new ArcTimelineItem(
            $"lc-{id}",
            title,
            description,
            string.Create(CultureInfo.InvariantCulture, $"F#{_frameProvider.GetFrameCount()}"),
            status,
            status == ArcStatus.Warning ? ArcIconName.TriangleAlert : ArcIconName.Activity));
        if (_lifecycleTimeline.Count > 8)
        {
            _lifecycleTimeline.RemoveRange(8, _lifecycleTimeline.Count - 8);
        }
        if (_lifecycleRevisionSignal is not null) _lifecycleRevisionSignal.Value = _lifecycleRevisionSignal.Peek() + 1;
    }
}
