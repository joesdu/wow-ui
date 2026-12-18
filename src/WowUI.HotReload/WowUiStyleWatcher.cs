using System.Diagnostics;
using System.Text;
using WowUI.Compiler.Core;
using WowUI.Core;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.HotReload;

/// <summary>Telemetry raised when the sub-100ms style-only fast path swaps a stylesheet.</summary>
public readonly record struct HotReloadStyleSwapEvent(
    string FilePath,
    int SwapGeneration,
    double ParseAndEvalMs,
    double TotalEndToEndMs,
    StyleChangeImpact Impact,
    int UpdatedNodes);

/// <summary>Configuration for watching a .wowui file for style-only fast-path hot swaps.</summary>
public sealed class WowUiStyleWatcherOptions
{
    /// <summary>Full path to the .wowui source file to watch.</summary>
    public required string FilePath { get; init; }

    /// <summary>Component style scope ID matching the component's <see cref="ComponentStyleKey.ScopeId"/>.</summary>
    public required ushort ScopeId { get; init; }

    /// <summary>Callback invoked on the UI thread to obtain the active <see cref="ResolvedTheme"/>.</summary>
    public required Func<ResolvedTheme> ThemeProvider { get; init; }

    /// <summary>Debounce duration coalescing duplicate OS file-change notifications. Default 10 ms.</summary>
    public TimeSpan DebounceDelay { get; init; } = TimeSpan.FromMilliseconds(10);

    /// <summary>
    /// Optional window during which a trailing MetadataUpdateHandler full remount is skipped after a style-only swap
    /// (cleared immediately if a structural edit occurs). Default 2.5 seconds; set to <see cref="TimeSpan.Zero"/> to disable.
    /// </summary>
    public TimeSpan DuplicateRemountSuppressionWindow { get; init; } = TimeSpan.FromMilliseconds(2500);

    /// <summary>Injectable time source for deterministic testing (defaults to <see cref="TimeProvider.System"/>).</summary>
    public TimeProvider? TimeProvider { get; init; }

    /// <summary>Enables the OS <see cref="FileSystemWatcher"/>. Tests may set false to drive updates deterministically.</summary>
    public bool EnableFileSystemWatcher { get; init; } = true;

    /// <summary>Optional initial source text baseline (defaults to reading <see cref="FilePath"/> when it exists).</summary>
    public string? InitialSource { get; init; }

    /// <summary>Optional callback invoked on the UI thread after each successful style-only swap.</summary>
    public Action<ResolvedStyleSheet, HotReloadStyleSwapEvent>? OnStyleSwapped { get; init; }

    /// <summary>Optional callback invoked when parse/evaluation diagnostics are encountered.</summary>
    public Action<IReadOnlyList<HotReloadStyleDiagnostic>>? OnDiagnostics { get; init; }

    /// <summary>Optional callback invoked when a structural (&lt;script&gt;/&lt;template&gt;/directive) change is detected.</summary>
    public Action<string>? OnStructuralChangeDetected { get; init; }

    /// <summary>
    /// Enables sub-100ms in-place live patching for safe &lt;template&gt; edits (static text and static <c>class</c> attributes)
    /// directly on file save without requiring a full Roslyn MetadataUpdateHandler delta. Default true.
    /// </summary>
    public bool EnableLiveTemplatePatch { get; init; } = true;

    /// <summary>Optional callback invoked on the UI thread after each successful live &lt;template&gt; fast-path patch.</summary>
    public Action<HotReloadTemplatePatchEvent>? OnTemplatePatched { get; init; }
}

/// <summary>
/// Trimming-friendly handle for a Debug style-only hot reload subscription so Release / Native AOT callers
/// never directly reference <see cref="WowUiStyleWatcher{TComponent}"/> or parser types.
/// </summary>
public interface IHotReloadStyleSubscription : IDisposable
{
    /// <summary>Re-evaluates the latest hot-edited &lt;style&gt; block against <paramref name="theme"/>.</summary>
    bool ReapplyForTheme(in ResolvedTheme theme);
}

/// <summary>
/// Debug-only sub-100ms .wowui style watcher that detects &lt;style&gt;-only edits, re-parses via WowUI.Compiler.Core,
/// evaluates against the active AliasToken without reflection, and hot-swaps the stylesheet on the next UI frame
/// without rebuilding nodes or losing component state.
/// </summary>
public sealed class WowUiStyleWatcher<TComponent> : IHotReloadStyleSubscription where TComponent : WowComponent
{
    private readonly HotReloadMountHandle<TComponent> _handle;
    private readonly WowUiStyleWatcherOptions _options;
    private readonly TimeProvider _timeProvider;
    private readonly string _fullPath;
    private readonly string _fileName;
    private readonly Lock _gate = new();

    private FileSystemWatcher? _watcher;
    private ITimer? _debounceTimer;
    private string _baselineSource;
    private WowUiDocument _baselineDocument;
    private string? _latestValidSource;
    private WowUiDocument? _latestValidDocument;
    private long _pendingChangeTimestamp;
    private long _changeSequence;
    private bool _changeQueued;
    private bool _disposed;

    /// <summary>Initializes and starts watching a .wowui file bound to <paramref name="handle"/>.</summary>
    public WowUiStyleWatcher(HotReloadMountHandle<TComponent> handle, WowUiStyleWatcherOptions options)
    {
        ArgumentNullException.ThrowIfNull(handle);
        ArgumentNullException.ThrowIfNull(options);
        ArgumentException.ThrowIfNullOrEmpty(options.FilePath);
        ArgumentNullException.ThrowIfNull(options.ThemeProvider);

        _handle = handle;
        _options = options;
        _timeProvider = options.TimeProvider ?? TimeProvider.System;
        _fullPath = Path.GetFullPath(options.FilePath);
        _fileName = Path.GetFileName(_fullPath);
        _baselineSource = options.InitialSource ?? TryReadFileWithRetry(_fullPath) ?? string.Empty;
        // Pre-parse the baseline document once at startup (also warms WowUiParser JIT off the edit hot path).
        _baselineDocument = WowUiParser.Parse(_fullPath, _baselineSource);
        _latestValidSource = _baselineSource.Length > 0 ? _baselineSource : null;
        _latestValidDocument = _baselineSource.Length > 0 ? _baselineDocument : null;

        _debounceTimer = _timeProvider.CreateTimer(
            static state => ((WowUiStyleWatcher<TComponent>)state!).OnDebounceElapsed(),
            this,
            Timeout.InfiniteTimeSpan,
            Timeout.InfiniteTimeSpan);

        if (options.EnableFileSystemWatcher)
        {
            StartFileSystemWatcher();
        }
    }

    /// <summary>Total number of style-only fast-path swaps completed by this watcher.</summary>
    public int SwapCount { get; private set; }

    /// <summary>Total number of in-place template static text/class patches completed by this watcher.</summary>
    public int TemplatePatchCount { get; private set; }

    /// <summary>Telemetry for the most recent style swap, if any.</summary>
    public HotReloadStyleSwapEvent? LastSwap { get; private set; }

    /// <summary>Telemetry for the most recent template fast-path patch, if any.</summary>
    public HotReloadTemplatePatchEvent? LastTemplatePatch { get; private set; }

    /// <summary>Most recent valid .wowui source text observed by this watcher.</summary>
    public string? LatestValidSource
    {
        get
        {
            lock (_gate)
            {
                return _latestValidSource;
            }
        }
    }

    /// <summary>
    /// Manually schedules a debounced file reload notification (useful for deterministic tests with a fake <see cref="TimeProvider"/>).
    /// </summary>
    public void NotifyFileChanged()
    {
        lock (_gate)
        {
            if (_disposed) return;
            if (!_changeQueued)
            {
                _pendingChangeTimestamp = Stopwatch.GetTimestamp();
                _changeQueued = true;
            }

            _debounceTimer?.Change(_options.DebounceDelay, Timeout.InfiniteTimeSpan);
        }
    }

    /// <summary>
    /// Processes an updated .wowui source string immediately (classifies change and schedules UI-thread style swap if style-only).
    /// Returns the detected <see cref="WowUiChangeClassification"/>.
    /// </summary>
    public WowUiChangeClassification ProcessSourceChange(string nextSource, long? changeStartTimestamp = null)
    {
        ArgumentNullException.ThrowIfNull(nextSource);

        string previous;
        WowUiDocument previousDoc;
        long seq;
        lock (_gate)
        {
            if (_disposed) return WowUiChangeClassification.Unchanged;
            previous = _baselineSource;
            previousDoc = _baselineDocument;
            seq = ++_changeSequence;
        }

        var tStart = changeStartTimestamp ?? Stopwatch.GetTimestamp();
        if (string.Equals(previous, nextSource, StringComparison.Ordinal))
        {
            return WowUiChangeClassification.Unchanged;
        }

        // Single parse per edit: reused by both classification and UI-thread stylesheet evaluation.
        var tParse0 = Stopwatch.GetTimestamp();
        var nextDoc = WowUiParser.Parse(_fullPath, nextSource);
        var parseMs = ElapsedMs(tParse0, Stopwatch.GetTimestamp());
        var classification = HotReloadStyleEvaluator.ClassifyChange(previousDoc, nextDoc);

        if (classification == WowUiChangeClassification.Unchanged)
        {
            return classification;
        }

        if (classification == WowUiChangeClassification.ParseError)
        {
            // Keep previous baseline & valid styles intact; surface parse diagnostics without crashing.
            _handle.Scheduler.PostToFrame(() =>
            {
                lock (_gate)
                {
                    if (_disposed || seq != _changeSequence) return;
                }
                var theme = _options.ThemeProvider();
                var eval = HotReloadStyleEvaluator.EvaluateDocument(nextDoc, _options.ScopeId, in theme);
                if (eval.Diagnostics.Count > 0)
                {
                    _options.OnDiagnostics?.Invoke(eval.Diagnostics);
                }
            });
            _handle.WakeUiLoop();
            return classification;
        }

        if (classification == WowUiChangeClassification.Structural)
        {
            lock (_gate)
            {
                if (_disposed || seq != _changeSequence) return WowUiChangeClassification.Unchanged;
                _baselineSource = nextSource;
                _baselineDocument = nextDoc;
            }

            _handle.ClearStyleOnlyRemountSuppression();
            _options.OnStructuralChangeDetected?.Invoke(_fullPath);

            if (_options.EnableLiveTemplatePatch)
            {
                var patchPlan = HotReloadTemplatePatcher.TryBuildPatch(previousDoc, nextDoc);
                if (patchPlan is not null)
                {
                    _handle.Scheduler.PostToFrame(() => ApplyTemplatePatchOnUiThread(seq, nextSource, nextDoc, patchPlan, parseMs, tStart));
                    _handle.WakeUiLoop();
                }
            }

            return classification;
        }

        // StyleOnly fast path!
        lock (_gate)
        {
            if (_disposed || seq != _changeSequence) return WowUiChangeClassification.Unchanged;
            _baselineSource = nextSource;
            _baselineDocument = nextDoc;
        }

        if (_options.DuplicateRemountSuppressionWindow > TimeSpan.Zero)
        {
            _handle.MarkStyleOnlySwapHandled(_timeProvider.GetUtcNow() + _options.DuplicateRemountSuppressionWindow);
        }

        _handle.Scheduler.PostToFrame(() => ApplyEvaluatedStyleOnUiThread(seq, nextSource, nextDoc, parseMs, tStart));
        _handle.WakeUiLoop();
        return classification;
    }

    /// <summary>
    /// Re-evaluates the latest hot-edited &lt;style&gt; block against a newly selected <see cref="ResolvedTheme"/>
    /// (must be called on the UI thread, e.g. after switching AntD Light/Dark/Compact themes).
    /// Returns true when a hot-edited stylesheet was re-applied.
    /// </summary>
    public bool ReapplyForTheme(in ResolvedTheme theme)
    {
        if (_disposed || _handle.HotSwappedStyleSheet is null)
        {
            return false;
        }

        WowUiDocument? doc;
        lock (_gate)
        {
            doc = _latestValidDocument;
        }

        if (doc is null)
        {
            return false;
        }

        var eval = HotReloadStyleEvaluator.EvaluateDocument(doc, _options.ScopeId, in theme);
        if (!eval.Succeeded || eval.StyleSheet is null)
        {
            return false;
        }

        _handle.ApplyHotSwappedStyleSheet(eval.StyleSheet, eval.ElapsedMs);
        return true;
    }

    private void StartFileSystemWatcher()
    {
        var dir = Path.GetDirectoryName(_fullPath);
        if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir))
        {
            return;
        }

        // Watch directory with '*' filter so atomic editor saves (temp file + rename to *.wowui) are reliably captured.
        var fsw = new FileSystemWatcher(dir)
        {
            IncludeSubdirectories = false,
            NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.FileName | NotifyFilters.Size | NotifyFilters.CreationTime,
            EnableRaisingEvents = true
        };

        fsw.Changed += OnFsEvent;
        fsw.Created += OnFsEvent;
        fsw.Renamed += OnFsRenamed;
        fsw.Error += OnFsError;
        _watcher = fsw;
    }

    private void OnFsError(object sender, ErrorEventArgs e)
    {
        // Recover from OS FileSystemWatcher buffer overflow by queuing a re-read of the target file.
        NotifyFileChanged();
    }

    private void OnFsEvent(object sender, FileSystemEventArgs e)
    {
        if (IsTargetPath(e.FullPath))
        {
            NotifyFileChanged();
        }
    }

    private void OnFsRenamed(object sender, RenamedEventArgs e)
    {
        if (IsTargetPath(e.FullPath))
        {
            NotifyFileChanged();
        }
    }

    private bool IsTargetPath(string? candidatePath)
    {
        if (string.IsNullOrEmpty(candidatePath)) return false;
        var candidateName = Path.GetFileName(candidatePath);
        return string.Equals(candidateName, _fileName, StringComparison.OrdinalIgnoreCase);
    }

    private void OnDebounceElapsed()
    {
        long startTimestamp;
        lock (_gate)
        {
            if (_disposed || !_changeQueued) return;
            _changeQueued = false;
            startTimestamp = _pendingChangeTimestamp;
        }

        var content = TryReadFileWithRetry(_fullPath);
        if (content is null) return;

        ProcessSourceChange(content, startTimestamp);
    }

    private void ApplyEvaluatedStyleOnUiThread(long seq, string source, WowUiDocument parsedDoc, double parseMs, long changeStartTimestamp)
    {
        lock (_gate)
        {
            if (_disposed || seq != _changeSequence) return;
        }

        var theme = _options.ThemeProvider();
        var eval = HotReloadStyleEvaluator.EvaluateDocument(parsedDoc, _options.ScopeId, in theme);

        if (eval.Diagnostics.Count > 0)
        {
            _options.OnDiagnostics?.Invoke(eval.Diagnostics);
        }

        if (!eval.Succeeded || eval.StyleSheet is null)
        {
            return;
        }

        lock (_gate)
        {
            if (_disposed || seq != _changeSequence) return;
            _latestValidSource = source;
            _latestValidDocument = parsedDoc;
        }

        var applyStats = _handle.ApplyHotSwappedStyleSheet(
            eval.StyleSheet,
            totalEndToEndMs: ElapsedMs(changeStartTimestamp, Stopwatch.GetTimestamp()));

        SwapCount++;
        var totalEndToEndMs = ElapsedMs(changeStartTimestamp, Stopwatch.GetTimestamp());
        var swapEvent = new HotReloadStyleSwapEvent(
            FilePath: _fullPath,
            SwapGeneration: SwapCount,
            ParseAndEvalMs: parseMs + eval.ElapsedMs,
            TotalEndToEndMs: totalEndToEndMs,
            Impact: applyStats.Impact,
            UpdatedNodes: applyStats.UpdatedNodes);

        LastSwap = swapEvent;
        _options.OnStyleSwapped?.Invoke(eval.StyleSheet, swapEvent);
    }

    private void ApplyTemplatePatchOnUiThread(
        long seq,
        string source,
        WowUiDocument parsedDoc,
        HotReloadTemplatePatchPlan patchPlan,
        double parseMs,
        long changeStartTimestamp)
    {
        lock (_gate)
        {
            if (_disposed || seq != _changeSequence) return;
        }

        var applyStats = _handle.ApplyHotTemplatePatch(
            patchPlan,
            totalEndToEndMs: ElapsedMs(changeStartTimestamp, Stopwatch.GetTimestamp()));

        var alsoSwappedStyles = false;
        if (patchPlan.StyleChanged)
        {
            ApplyEvaluatedStyleOnUiThread(seq, source, parsedDoc, parseMs, changeStartTimestamp);
            alsoSwappedStyles = true;
        }
        else if (applyStats.TotalUpdatedNodes > 0)
        {
            lock (_gate)
            {
                if (_disposed || seq != _changeSequence) return;
                _latestValidSource = source;
                _latestValidDocument = parsedDoc;
            }
        }

        if (applyStats.TotalUpdatedNodes > 0)
        {
            TemplatePatchCount++;
            var totalEndToEndMs = ElapsedMs(changeStartTimestamp, Stopwatch.GetTimestamp());
            var patchEvent = new HotReloadTemplatePatchEvent(
                FilePath: _fullPath,
                PatchGeneration: TemplatePatchCount,
                TotalEndToEndMs: totalEndToEndMs,
                TextUpdatedNodes: applyStats.TextUpdatedNodes,
                ClassUpdatedNodes: applyStats.ClassUpdatedNodes,
                TotalUpdatedNodes: applyStats.TotalUpdatedNodes,
                AlsoSwappedStyles: alsoSwappedStyles);
            LastTemplatePatch = patchEvent;
            _options.OnTemplatePatched?.Invoke(patchEvent);
        }
    }

    private static string? TryReadFileWithRetry(string path)
    {
        if (!File.Exists(path)) return null;

        for (var attempt = 0; attempt < 6; attempt++)
        {
            try
            {
                using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                using var reader = new StreamReader(stream, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
                return reader.ReadToEnd();
            }
            catch (IOException) when (attempt < 5)
            {
                Thread.Sleep(5);
            }
            catch (UnauthorizedAccessException) when (attempt < 5)
            {
                Thread.Sleep(5);
            }
        }

        return null;
    }

    private static double ElapsedMs(long start, long end)
        => (end - start) * 1000.0 / Stopwatch.Frequency;

    /// <summary>Stops watching the file and disposes the underlying watcher and debounce timer.</summary>
    public void Dispose()
    {
        FileSystemWatcher? watcher;
        ITimer? timer;
        lock (_gate)
        {
            if (_disposed) return;
            _disposed = true;
            _changeQueued = false;
            watcher = _watcher;
            _watcher = null;
            timer = _debounceTimer;
            _debounceTimer = null;
        }

        if (watcher is not null)
        {
            watcher.EnableRaisingEvents = false;
            watcher.Changed -= OnFsEvent;
            watcher.Created -= OnFsEvent;
            watcher.Renamed -= OnFsRenamed;
            watcher.Error -= OnFsError;
            watcher.Dispose();
        }

        timer?.Dispose();
    }
}
