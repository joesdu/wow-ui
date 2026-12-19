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

/// <summary>Configuration for watching a .wowui file (and its imported external stylesheets and SVG assets) for fast-path hot swaps.</summary>
public sealed class WowUiStyleWatcherOptions
{
    /// <summary>Full path to the .wowui source file to watch.</summary>
    public required string FilePath { get; init; }

    /// <summary>Component style scope ID matching the component's <see cref="ComponentStyleKey.ScopeId"/>.</summary>
    public required ushort ScopeId { get; init; }

    /// <summary>Callback invoked on the UI thread to obtain the active <see cref="ResolvedTheme"/>.</summary>
    public required Func<ResolvedTheme> ThemeProvider { get; init; }

    /// <summary>
    /// Optional project root directory path used to enforce containment boundaries (<c>WOW022</c>)
    /// when resolving external <c>@import</c> stylesheet and component paths.
    /// </summary>
    public string? ProjectRoot { get; init; }

    /// <summary>Debounce duration coalescing duplicate OS file-change notifications. Default 10 ms.</summary>
    public TimeSpan DebounceDelay { get; init; } = TimeSpan.FromMilliseconds(10);

    /// <summary>
    /// Optional window during which a trailing MetadataUpdateHandler full remount is skipped after a style-only swap
    /// (cleared immediately if a structural edit occurs). Default 2.5 seconds; set to <see cref="TimeSpan.Zero"/> to disable.
    /// </summary>
    public TimeSpan DuplicateRemountSuppressionWindow { get; init; } = TimeSpan.FromMilliseconds(2500);

    /// <summary>Injectable time source for deterministic testing (defaults to <see cref="TimeProvider.System"/>).</summary>
    public TimeProvider? TimeProvider { get; init; }

    /// <summary>Enables the OS <see cref="FileSystemWatcher"/> instances. Tests may set false to drive updates deterministically.</summary>
    public bool EnableFileSystemWatcher { get; init; } = true;

    /// <summary>Optional initial source text baseline (defaults to reading <see cref="FilePath"/> when it exists).</summary>
    public string? InitialSource { get; init; }

    /// <summary>Optional callback invoked on the UI thread after each successful style-only swap.</summary>
    public Action<ResolvedStyleSheet, HotReloadStyleSwapEvent>? OnStyleSwapped { get; init; }

    /// <summary>Optional callback invoked when parse/evaluation diagnostics are encountered.</summary>
    public Action<IReadOnlyList<HotReloadStyleDiagnostic>>? OnDiagnostics { get; init; }

    /// <summary>Optional callback invoked when a structural (&lt;script&gt;/&lt;template&gt;/directive/import-target/imported .svg) change is detected.</summary>
    public Action<string>? OnStructuralChangeDetected { get; init; }

    /// <summary>
    /// Enables sub-100ms in-place live patching for safe template edits (static text and static <c>class</c> attributes)
    /// directly on file save without requiring a full Roslyn MetadataUpdateHandler delta. Default true.
    /// </summary>
    public bool EnableLiveTemplatePatch { get; init; } = true;

    /// <summary>Optional callback invoked on the UI thread after each successful live template fast-path patch.</summary>
    public Action<HotReloadTemplatePatchEvent>? OnTemplatePatched { get; init; }
}

/// <summary>
/// Trimming-friendly handle for a Debug style-only hot reload subscription so Release / Native AOT callers
/// never directly reference <see cref="WowUiStyleWatcher{TComponent}"/> or parser types.
/// </summary>
public interface IHotReloadStyleSubscription : IDisposable
{
    /// <summary>Re-evaluates the latest hot-edited stylesheets against <paramref name="theme"/>.</summary>
    bool ReapplyForTheme(in ResolvedTheme theme);

    /// <summary>
    /// Deterministically processes an updated <c>.wowui</c> source string immediately without waiting for disk watchers.
    /// </summary>
    WowUiChangeClassification ProcessSourceChange(string nextSource) => WowUiChangeClassification.Unchanged;
}

/// <summary>
/// Retry-safe, disk-backed <see cref="IWowUiExternalFileResolver"/> used by Debug Hot Reload to resolve
/// external <c>.wowui</c>, <c>.css</c>, <c>.less</c>, and <c>.svg</c> <c>@import</c> targets with strict project-root
/// containment (<c>WOW022</c>) and cross-platform exact-case verification (<c>WOW023</c>).
/// </summary>
internal sealed class DiskExternalFileResolver : IWowUiExternalFileResolver
{
    public DiskExternalFileResolver(string? projectRoot = null)
    {
        ProjectRoot = string.IsNullOrWhiteSpace(projectRoot)
            ? null
            : Path.GetFullPath(projectRoot);
    }

    public string? ProjectRoot { get; }

    public WowPathResolutionResult ResolvePath(string importingFilePath, string relativeImportPath)
    {
        if (string.IsNullOrWhiteSpace(relativeImportPath))
        {
            return new WowPathResolutionResult(
                WowPathResolutionStatus.InvalidPath,
                string.Empty,
                errorMessage: "Import path cannot be empty.");
        }

        var trimmed = relativeImportPath.Trim();
        if (WowUiPathResolver.IsRemoteOrSchemeUri(trimmed))
        {
            return new WowPathResolutionResult(
                WowPathResolutionStatus.RemoteOrAbsoluteUri,
                string.Empty,
                errorMessage: $"Remote or URI-scheme import '{trimmed}' is not supported. Use a project-relative file path.");
        }

        if (!WowUiPathResolver.TryCombineRelativePath(importingFilePath, trimmed, out var combinedNormalized, out var escapedRoot, ProjectRoot))
        {
            if (escapedRoot)
            {
                return new WowPathResolutionResult(
                    WowPathResolutionStatus.EscapesProjectRoot,
                    string.Empty,
                    errorMessage: $"Imported path '{trimmed}' escapes the project root or uses an absolute path.");
            }

            return new WowPathResolutionResult(
                WowPathResolutionStatus.InvalidPath,
                string.Empty,
                errorMessage: $"Invalid import path '{trimmed}'.");
        }

        if (!TryExtractCaseCheckSegments(importingFilePath, trimmed, out var baseDiskDir, out var segmentsToCheck))
        {
            return new WowPathResolutionResult(
                WowPathResolutionStatus.InvalidPath,
                combinedNormalized,
                errorMessage: $"Invalid import path '{trimmed}'.");
        }

        var currentPath = baseDiskDir;
        var hasCaseMismatch = false;

        for (var i = 0; i < segmentsToCheck.Count; i++)
        {
            if (!Directory.Exists(currentPath))
            {
                return new WowPathResolutionResult(
                    WowPathResolutionStatus.NotFound,
                    combinedNormalized,
                    errorMessage: $"Imported file '{trimmed}' was not found on disk.");
            }

            string[] entries;
            try
            {
                entries = Directory.GetFileSystemEntries(currentPath);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
            {
                return new WowPathResolutionResult(
                    WowPathResolutionStatus.NotFound,
                    combinedNormalized,
                    errorMessage: $"Imported file '{trimmed}' could not be accessed on disk.");
            }

            var expectedSegment = segmentsToCheck[i];
            string? exactMatch = null;
            string? caseInsensitiveMatch = null;

            for (var e = 0; e < entries.Length; e++)
            {
                var entryName = Path.GetFileName(entries[e]);
                if (string.Equals(entryName, expectedSegment, StringComparison.Ordinal))
                {
                    exactMatch = entries[e];
                    break;
                }

                if (caseInsensitiveMatch is null && string.Equals(entryName, expectedSegment, StringComparison.OrdinalIgnoreCase))
                {
                    caseInsensitiveMatch = entries[e];
                }
            }

            if (exactMatch is not null)
            {
                currentPath = exactMatch;
            }
            else if (caseInsensitiveMatch is not null)
            {
                hasCaseMismatch = true;
                currentPath = caseInsensitiveMatch;
            }
            else
            {
                return new WowPathResolutionResult(
                    WowPathResolutionStatus.NotFound,
                    combinedNormalized,
                    errorMessage: $"Imported file '{trimmed}' was not found on disk.");
            }
        }

        if (!File.Exists(currentPath))
        {
            return new WowPathResolutionResult(
                WowPathResolutionStatus.NotFound,
                combinedNormalized,
                errorMessage: $"Imported file '{trimmed}' was not found on disk.");
        }

        var fullActualPath = Path.GetFullPath(currentPath);
        if (hasCaseMismatch)
        {
            return new WowPathResolutionResult(
                WowPathResolutionStatus.CaseMismatch,
                WowUiPathResolver.NormalizePath(fullActualPath),
                actualPath: fullActualPath,
                errorMessage: $"Imported file path '{trimmed}' has a casing mismatch. Exact path is '{fullActualPath}'.");
        }

        return new WowPathResolutionResult(
            WowPathResolutionStatus.Ok,
            combinedNormalized,
            actualPath: fullActualPath);
    }

    public bool TryGetFileText(string normalizedPath, out string text)
    {
        text = string.Empty;
        if (string.IsNullOrWhiteSpace(normalizedPath))
        {
            return false;
        }

        string diskPath;
        try
        {
            diskPath = Path.GetFullPath(normalizedPath);
        }
        catch (Exception ex) when (ex is ArgumentException or PathTooLongException or NotSupportedException)
        {
            return false;
        }

        var content = TryReadFileWithRetry(diskPath);
        if (content is null)
        {
            return false;
        }

        text = content;
        return true;
    }

    internal static string? TryReadFileWithRetry(string path)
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
            catch (IOException)
            {
                return null;
            }
            catch (UnauthorizedAccessException)
            {
                return null;
            }
        }

        return null;
    }

    private static bool TryExtractCaseCheckSegments(
        string importingFilePath,
        string relativeImportPath,
        out string baseDiskDir,
        out List<string> segmentsToCheck)
    {
        baseDiskDir = string.Empty;
        segmentsToCheck = new List<string>(4);

        var normImporter = WowUiPathResolver.NormalizePath(importingFilePath ?? string.Empty);
        ExtractSlashPrefix(normImporter, out var prefix, out var bodyStart);

        var stack = new List<string>(8);
        var lastSlash = normImporter.LastIndexOf('/');
        var dirEnd = lastSlash >= bodyStart ? lastSlash : bodyStart;
        if (dirEnd > bodyStart)
        {
            var pos = bodyStart;
            while (pos < dirEnd)
            {
                while (pos < dirEnd && normImporter[pos] == '/') pos++;
                if (pos >= dirEnd) break;
                var segStart = pos;
                while (pos < dirEnd && normImporter[pos] != '/') pos++;
                stack.Add(normImporter.Substring(segStart, pos - segStart));
            }
        }

        var minDepth = stack.Count;
        var relSlash = relativeImportPath.Replace('\\', '/');
        var rPos = 0;
        var rLen = relSlash.Length;
        while (rPos < rLen)
        {
            while (rPos < rLen && relSlash[rPos] == '/') rPos++;
            if (rPos >= rLen) break;

            var segStart = rPos;
            while (rPos < rLen && relSlash[rPos] != '/') rPos++;
            var seg = relSlash.Substring(segStart, rPos - segStart);

            if (string.Equals(seg, ".", StringComparison.Ordinal))
            {
                continue;
            }

            if (string.Equals(seg, "..", StringComparison.Ordinal))
            {
                if (stack.Count == 0)
                {
                    return false;
                }
                stack.RemoveAt(stack.Count - 1);
                if (stack.Count < minDepth)
                {
                    minDepth = stack.Count;
                }
                continue;
            }

            stack.Add(seg);
        }

        if (stack.Count == 0)
        {
            return false;
        }

        var sb = new StringBuilder(prefix.Length + minDepth * 12);
        var sep = Path.DirectorySeparatorChar;
        if (prefix.Length > 0)
        {
            sb.Append(prefix.Replace('/', sep));
        }

        for (var i = 0; i < minDepth; i++)
        {
            if (i > 0) sb.Append(sep);
            sb.Append(stack[i]);
        }

        baseDiskDir = sb.Length > 0 ? sb.ToString() : Directory.GetCurrentDirectory();

        for (var i = minDepth; i < stack.Count; i++)
        {
            segmentsToCheck.Add(stack[i]);
        }

        return segmentsToCheck.Count > 0;
    }

    private static void ExtractSlashPrefix(string slashPath, out string prefix, out int bodyStart)
    {
        if (slashPath.StartsWith("//", StringComparison.Ordinal))
        {
            prefix = "//";
            bodyStart = 2;
            return;
        }

        if (slashPath.Length >= 2 && IsAsciiLetter(slashPath[0]) && slashPath[1] == ':')
        {
            if (slashPath.Length >= 3 && slashPath[2] == '/')
            {
                prefix = slashPath.Substring(0, 3);
                bodyStart = 3;
                return;
            }

            prefix = slashPath.Substring(0, 2);
            bodyStart = 2;
            return;
        }

        if (slashPath.Length > 0 && slashPath[0] == '/')
        {
            prefix = "/";
            bodyStart = 1;
            return;
        }

        prefix = string.Empty;
        bodyStart = 0;
    }

    private static bool IsAsciiLetter(char c)
        => (c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z');
}

/// <summary>
/// Debug-only sub-100ms .wowui style watcher supporting both legacy three-section components and C+D
/// <c>@component</c> files with multi-directory external <c>.css</c>/<c>.less</c>/<c>.svg</c> dependency tracking.
/// Re-parses via WowUI.Compiler.Core, evaluates against the active AliasToken without reflection,
/// and hot-swaps stylesheets on the next UI frame without rebuilding nodes or losing component state.
/// </summary>
public sealed class WowUiStyleWatcher<TComponent> : IHotReloadStyleSubscription where TComponent : WowComponent
{
    private enum WatchedFileKind : byte
    {
        None = 0,
        PrimaryWowUi = 1,
        ExternalStyle = 2,
        ExternalSvg = 3
    }

    private static readonly StringComparer PathComparer =
        OperatingSystem.IsWindows() || OperatingSystem.IsMacOS()
            ? StringComparer.OrdinalIgnoreCase
            : StringComparer.Ordinal;

    private readonly HotReloadMountHandle<TComponent> _handle;
    private readonly WowUiStyleWatcherOptions _options;
    private readonly TimeProvider _timeProvider;
    private readonly string _fullPath;
    private readonly DiskExternalFileResolver _fileResolver;
    private readonly Lock _gate = new();

    private readonly Dictionary<string, FileSystemWatcher> _watchers = new(PathComparer);
    private readonly HashSet<string> _watchedStyleDependencies = new(PathComparer);
    private readonly HashSet<string> _watchedSvgDependencies = new(PathComparer);
    private ITimer? _debounceTimer;
    private string _baselineSource;
    private WowUiDocument _baselineDocument;
    private string? _latestValidSource;
    private WowUiDocument? _latestValidDocument;
    private long _pendingChangeTimestamp;
    private long _changeSequence;
    private bool _changeQueued;
    private string? _pendingTriggerFilePath;
    private bool _pendingPrimaryChanged;
    private bool _pendingForceReparse;
    private HashSet<string>? _pendingSvgPaths;
    private bool _disposed;

    /// <summary>Initializes and starts watching a .wowui file (and its imported external stylesheets) bound to <paramref name="handle"/>.</summary>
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
        _fileResolver = new DiskExternalFileResolver(options.ProjectRoot);
        _baselineSource = options.InitialSource ?? DiskExternalFileResolver.TryReadFileWithRetry(_fullPath) ?? string.Empty;

        // Pre-parse the baseline document once at startup (resolving external imports and warming WowUiParser JIT off the edit hot path).
        _baselineDocument = WowUiParser.Parse(_fullPath, _baselineSource, _fileResolver);
        var baselineValid = _baselineSource.Length > 0 && !HotReloadStyleEvaluator.HasFatalDiagnostics(_baselineDocument);
        _latestValidSource = baselineValid ? _baselineSource : null;
        _latestValidDocument = baselineValid ? _baselineDocument : null;

        _debounceTimer = _timeProvider.CreateTimer(
            static state => ((WowUiStyleWatcher<TComponent>)state!).OnDebounceElapsed(),
            this,
            Timeout.InfiniteTimeSpan,
            Timeout.InfiniteTimeSpan);

        UpdateWatchedDependencies(_baselineDocument);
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
    /// Full normalized paths of all external <c>.css</c> and <c>.less</c> stylesheet dependencies currently tracked
    /// by this component watcher (including unresolved relative targets so creating a missing file triggers recovery).
    /// </summary>
    public IReadOnlyCollection<string> WatchedStyleDependencies
    {
        get
        {
            lock (_gate)
            {
                return _watchedStyleDependencies.Count == 0
                    ? Array.Empty<string>()
                    : _watchedStyleDependencies.ToArray();
            }
        }
    }

    /// <summary>
    /// Full normalized paths of all external <c>.svg</c> vector asset dependencies currently tracked
    /// by this component watcher (including unresolved relative targets so creating a missing file triggers recovery).
    /// </summary>
    public IReadOnlyCollection<string> WatchedSvgDependencies
    {
        get
        {
            lock (_gate)
            {
                return _watchedSvgDependencies.Count == 0
                    ? Array.Empty<string>()
                    : _watchedSvgDependencies.ToArray();
            }
        }
    }

    /// <summary>
    /// Unique directories currently monitored for this component (the primary <c>.wowui</c> directory plus
    /// every imported external stylesheet and <c>.svg</c> asset's parent directory).
    /// </summary>
    public IReadOnlyCollection<string> WatchedDirectories
    {
        get
        {
            lock (_gate)
            {
                if (_options.EnableFileSystemWatcher)
                {
                    return _watchers.Count == 0 ? Array.Empty<string>() : _watchers.Keys.ToArray();
                }

                var desired = CollectDesiredDirectoriesNoLock();
                return desired.Count == 0 ? Array.Empty<string>() : desired.ToArray();
            }
        }
    }

    /// <summary>Returns true when <paramref name="filePath"/> is a tracked external style dependency of this component.</summary>
    public bool IsWatchingExternalStyle(string filePath)
    {
        if (string.IsNullOrWhiteSpace(filePath)) return false;
        var full = TryGetFullPath(filePath);
        if (full is null) return false;
        lock (_gate)
        {
            return !_disposed && _watchedStyleDependencies.Contains(full);
        }
    }

    /// <summary>Returns true when <paramref name="filePath"/> is a tracked external <c>.svg</c> asset dependency of this component.</summary>
    public bool IsWatchingExternalSvg(string filePath)
    {
        if (string.IsNullOrWhiteSpace(filePath)) return false;
        var full = TryGetFullPath(filePath);
        if (full is null) return false;
        lock (_gate)
        {
            return !_disposed && _watchedSvgDependencies.Contains(full);
        }
    }

    /// <summary>
    /// Manually schedules a debounced file reload notification for the primary <c>.wowui</c> file
    /// (useful for deterministic tests with a fake <see cref="TimeProvider"/>).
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

            _pendingPrimaryChanged = true;
            _pendingTriggerFilePath = null;
            _debounceTimer?.Change(_options.DebounceDelay, Timeout.InfiniteTimeSpan);
        }
    }

    /// <summary>
    /// Manually schedules a debounced reload notification for an external <c>.css</c>/<c>.less</c> file
    /// (useful for deterministic tests with a fake <see cref="TimeProvider"/>).
    /// Returns <see langword="false"/> without scheduling work if <paramref name="filePath"/> is not imported by this component.
    /// </summary>
    public bool NotifyExternalFileChanged(string filePath)
    {
        if (string.IsNullOrWhiteSpace(filePath)) return false;
        var fullExternalPath = TryGetFullPath(filePath);
        if (fullExternalPath is null) return false;

        lock (_gate)
        {
            if (_disposed || !_watchedStyleDependencies.Contains(fullExternalPath))
            {
                return false;
            }

            if (!_changeQueued)
            {
                _pendingChangeTimestamp = Stopwatch.GetTimestamp();
                _changeQueued = true;
            }

            if (!_pendingPrimaryChanged)
            {
                _pendingTriggerFilePath = fullExternalPath;
            }

            _pendingForceReparse = true;
            _debounceTimer?.Change(_options.DebounceDelay, Timeout.InfiniteTimeSpan);
            return true;
        }
    }

    /// <summary>
    /// Deterministically processes a change to an imported external <c>.svg</c> asset file on disk immediately.
    /// Re-validates the XML via <see cref="SvgAssetParser.Parse"/>, surfacing <c>WOW031</c> diagnostics via
    /// <see cref="WowUiStyleWatcherOptions.OnDiagnostics"/> when malformed (keeping existing UI alive), or clearing
    /// remount suppression and invoking <see cref="WowUiStyleWatcherOptions.OnStructuralChangeDetected"/> when valid.
    /// Returns <see langword="false"/> without taking action if <paramref name="filePath"/> is not imported by this component.
    /// </summary>
    public bool NotifyExternalSvgChanged(string filePath)
    {
        if (string.IsNullOrWhiteSpace(filePath)) return false;
        var fullSvgPath = TryGetFullPath(filePath);
        if (fullSvgPath is null) return false;

        lock (_gate)
        {
            if (_disposed || !_watchedSvgDependencies.Contains(fullSvgPath))
            {
                return false;
            }
        }

        ProcessExternalSvgChangeCore(fullSvgPath, dispatchDiagnosticsToUiThread: false);
        return true;
    }

    /// <summary>
    /// Deterministically processes a change to an imported external <c>.css</c>/<c>.less</c> file on disk immediately
    /// without waiting for a debounce timer. Returns <see cref="WowUiChangeClassification.Unchanged"/> immediately
    /// if <paramref name="filePath"/> is not imported by this component.
    /// </summary>
    public WowUiChangeClassification SimulateExternalStyleChange(string filePath, long? changeStartTimestamp = null)
    {
        ArgumentException.ThrowIfNullOrEmpty(filePath);
        var fullExternalPath = TryGetFullPath(filePath);
        if (fullExternalPath is null)
        {
            return WowUiChangeClassification.Unchanged;
        }

        string fallbackSource;
        lock (_gate)
        {
            if (_disposed || !_watchedStyleDependencies.Contains(fullExternalPath))
            {
                return WowUiChangeClassification.Unchanged;
            }

            fallbackSource = _baselineSource;
        }

        var currentSource = DiskExternalFileResolver.TryReadFileWithRetry(_fullPath) ?? fallbackSource;
        return ProcessSourceChangeCore(currentSource, forceReparse: true, triggerFilePath: fullExternalPath, changeStartTimestamp);
    }

    /// <inheritdoc />
    WowUiChangeClassification IHotReloadStyleSubscription.ProcessSourceChange(string nextSource)
        => ProcessSourceChange(nextSource, changeStartTimestamp: null);

    /// <summary>
    /// Processes an updated .wowui source string immediately (classifies change and schedules UI-thread style swap if style-only).
    /// Returns the detected <see cref="WowUiChangeClassification"/>.
    /// </summary>
    public WowUiChangeClassification ProcessSourceChange(string nextSource, long? changeStartTimestamp = null)
    {
        ArgumentNullException.ThrowIfNull(nextSource);
        return ProcessSourceChangeCore(nextSource, forceReparse: false, triggerFilePath: null, changeStartTimestamp);
    }

    /// <summary>
    /// Re-evaluates the latest hot-edited stylesheets against a newly selected <see cref="ResolvedTheme"/>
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

    private WowUiChangeClassification ProcessSourceChangeCore(
        string nextSource,
        bool forceReparse,
        string? triggerFilePath,
        long? changeStartTimestamp)
    {
        string previous;
        WowUiDocument previousDoc;
        long seq;
        bool hasExternalStyleImports;
        lock (_gate)
        {
            if (_disposed) return WowUiChangeClassification.Unchanged;
            previous = _baselineSource;
            previousDoc = _baselineDocument;
            seq = ++_changeSequence;
            hasExternalStyleImports = _watchedStyleDependencies.Count > 0 || HasExternalStyleImports(previousDoc);
        }

        var tStart = changeStartTimestamp ?? Stopwatch.GetTimestamp();
        if (!forceReparse && !hasExternalStyleImports && string.Equals(previous, nextSource, StringComparison.Ordinal))
        {
            return WowUiChangeClassification.Unchanged;
        }

        // Single parse per edit: resolves external .css/.less imports via DiskExternalFileResolver
        // and is reused by both classification and UI-thread stylesheet evaluation.
        var tParse0 = Stopwatch.GetTimestamp();
        var nextDoc = WowUiParser.Parse(_fullPath, nextSource, _fileResolver);
        var parseMs = ElapsedMs(tParse0, Stopwatch.GetTimestamp());
        var classification = HotReloadStyleEvaluator.ClassifyChange(previousDoc, nextDoc);

        if (classification == WowUiChangeClassification.Unchanged)
        {
            return classification;
        }

        if (classification == WowUiChangeClassification.ParseError)
        {
            // Keep existing watched dependencies intact AND merge any newly written relative style/SVG targets
            // (e.g. a not-yet-created file causing WOW021/WOW023) so creating or renaming it triggers recovery.
            MergeCandidateDependencies(nextDoc);

            // Keep previous baseline & valid styles intact; surface parse diagnostics (including external file path, line, column).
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

            UpdateWatchedDependencies(nextDoc);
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

        // StyleOnly fast path! (inline <style> OR imported external .css/.less changed)
        lock (_gate)
        {
            if (_disposed || seq != _changeSequence) return WowUiChangeClassification.Unchanged;
            _baselineSource = nextSource;
            _baselineDocument = nextDoc;
        }

        UpdateWatchedDependencies(nextDoc);

        if (_options.DuplicateRemountSuppressionWindow > TimeSpan.Zero)
        {
            _handle.MarkStyleOnlySwapHandled(_timeProvider.GetUtcNow() + _options.DuplicateRemountSuppressionWindow);
        }

        var swapFilePath = triggerFilePath ?? _fullPath;
        _handle.Scheduler.PostToFrame(() => ApplyEvaluatedStyleOnUiThread(seq, nextSource, nextDoc, swapFilePath, parseMs, tStart));
        _handle.WakeUiLoop();
        return classification;
    }

    private void UpdateWatchedDependencies(WowUiDocument doc)
    {
        var nextStyleDeps = CollectDependenciesFromDocument(doc, WowImportKind.StyleFile);
        var nextSvgDeps = CollectDependenciesFromDocument(doc, WowImportKind.SvgFile);

        lock (_gate)
        {
            if (_disposed) return;
            _watchedStyleDependencies.Clear();
            foreach (var dep in nextStyleDeps)
            {
                _watchedStyleDependencies.Add(dep);
            }

            _watchedSvgDependencies.Clear();
            foreach (var dep in nextSvgDeps)
            {
                _watchedSvgDependencies.Add(dep);
            }
        }

        SyncDirectoryWatchers();
    }

    private void MergeCandidateDependencies(WowUiDocument doc)
    {
        var candidateStyleDeps = CollectDependenciesFromDocument(doc, WowImportKind.StyleFile);
        var candidateSvgDeps = CollectDependenciesFromDocument(doc, WowImportKind.SvgFile);
        if (candidateStyleDeps.Count == 0 && candidateSvgDeps.Count == 0) return;

        var addedAny = false;
        lock (_gate)
        {
            if (_disposed) return;
            foreach (var dep in candidateStyleDeps)
            {
                if (_watchedStyleDependencies.Add(dep))
                {
                    addedAny = true;
                }
            }

            foreach (var dep in candidateSvgDeps)
            {
                if (_watchedSvgDependencies.Add(dep))
                {
                    addedAny = true;
                }
            }
        }

        if (addedAny)
        {
            SyncDirectoryWatchers();
        }
    }

    private HashSet<string> CollectDependenciesFromDocument(WowUiDocument doc, WowImportKind kind)
    {
        var deps = new HashSet<string>(PathComparer);
        for (var i = 0; i < doc.Imports.Count; i++)
        {
            var imp = doc.Imports[i];
            if (imp.Kind != kind) continue;

            if (!WowUiPathResolver.TryCombineRelativePath(_fullPath, imp.Target, out var combinedNormalized, out _, _fileResolver.ProjectRoot))
            {
                continue;
            }

            // Prefer exact on-disk casing when present; keep the expected relative target when missing so creation triggers recovery.
            var resolved = _fileResolver.ResolvePath(_fullPath, imp.Target);
            var candidatePath = resolved.Status == WowPathResolutionStatus.Ok && !string.IsNullOrEmpty(resolved.ActualPath)
                ? resolved.ActualPath!
                : combinedNormalized;

            var fullDep = TryGetFullPath(candidatePath);
            if (fullDep is not null)
            {
                deps.Add(fullDep);
            }
        }
        return deps;
    }

    private HashSet<string> CollectDesiredDirectoriesNoLock()
    {
        var dirs = new HashSet<string>(PathComparer);
        var primaryDir = Path.GetDirectoryName(_fullPath);
        if (!string.IsNullOrEmpty(primaryDir))
        {
            dirs.Add(primaryDir);
        }

        foreach (var dep in _watchedStyleDependencies)
        {
            var depDir = Path.GetDirectoryName(dep);
            if (!string.IsNullOrEmpty(depDir))
            {
                dirs.Add(depDir);
            }
        }

        foreach (var dep in _watchedSvgDependencies)
        {
            var depDir = Path.GetDirectoryName(dep);
            if (!string.IsNullOrEmpty(depDir))
            {
                dirs.Add(depDir);
            }
        }

        return dirs;
    }

    private void SyncDirectoryWatchers()
    {
        if (!_options.EnableFileSystemWatcher)
        {
            return;
        }

        List<FileSystemWatcher>? toDispose = null;
        List<string>? dirsToAdd = null;

        lock (_gate)
        {
            if (_disposed) return;
            var desiredDirs = CollectDesiredDirectoriesNoLock();

            List<string>? keysToRemove = null;
            foreach (var kv in _watchers)
            {
                if (!desiredDirs.Contains(kv.Key))
                {
                    keysToRemove ??= new List<string>();
                    keysToRemove.Add(kv.Key);
                    toDispose ??= new List<FileSystemWatcher>();
                    toDispose.Add(kv.Value);
                }
            }

            if (keysToRemove is not null)
            {
                for (var i = 0; i < keysToRemove.Count; i++)
                {
                    _watchers.Remove(keysToRemove[i]);
                }
            }

            foreach (var dir in desiredDirs)
            {
                if (!_watchers.ContainsKey(dir))
                {
                    dirsToAdd ??= new List<string>();
                    dirsToAdd.Add(dir);
                }
            }
        }

        if (toDispose is not null)
        {
            for (var i = 0; i < toDispose.Count; i++)
            {
                DisposeWatcher(toDispose[i]);
            }
        }

        if (dirsToAdd is null) return;

        for (var i = 0; i < dirsToAdd.Count; i++)
        {
            var dir = dirsToAdd[i];
            if (!Directory.Exists(dir)) continue;

            FileSystemWatcher? fsw = null;
            try
            {
                // Watch directory with '*' filter so atomic editor saves (temp file + rename to target) are reliably captured.
                fsw = new FileSystemWatcher(dir)
                {
                    IncludeSubdirectories = false,
                    NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.FileName | NotifyFilters.Size | NotifyFilters.CreationTime,
                    EnableRaisingEvents = false
                };

                fsw.Changed += OnFsEvent;
                fsw.Created += OnFsEvent;
                fsw.Deleted += OnFsEvent;
                fsw.Renamed += OnFsRenamed;
                fsw.Error += OnFsError;

                var registered = false;
                lock (_gate)
                {
                    if (!_disposed && !_watchers.ContainsKey(dir) && CollectDesiredDirectoriesNoLock().Contains(dir))
                    {
                        _watchers[dir] = fsw;
                        registered = true;
                    }
                }

                if (!registered)
                {
                    DisposeWatcher(fsw);
                    continue;
                }

                fsw.EnableRaisingEvents = true;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
            {
                if (fsw is not null)
                {
                    lock (_gate)
                    {
                        if (_watchers.TryGetValue(dir, out var current) && ReferenceEquals(current, fsw))
                        {
                            _watchers.Remove(dir);
                        }
                    }
                    DisposeWatcher(fsw);
                }
            }
        }
    }

    private void OnFsError(object sender, ErrorEventArgs e)
    {
        // Recover from OS FileSystemWatcher buffer overflow by queuing a full re-read of .wowui + external dependencies.
        lock (_gate)
        {
            if (_disposed) return;
            if (!_changeQueued)
            {
                _pendingChangeTimestamp = Stopwatch.GetTimestamp();
                _changeQueued = true;
            }

            _pendingForceReparse = true;
            _debounceTimer?.Change(_options.DebounceDelay, Timeout.InfiniteTimeSpan);
        }
    }

    private void OnFsEvent(object sender, FileSystemEventArgs e)
    {
        if (!TryMatchWatchedPath(e.FullPath, out var matchedFullPath, out var kind))
        {
            return;
        }

        DispatchFsMatch(matchedFullPath, kind);
    }

    private void OnFsRenamed(object sender, RenamedEventArgs e)
    {
        if (TryMatchWatchedPath(e.FullPath, out var matchedNewPath, out var newKind))
        {
            DispatchFsMatch(matchedNewPath, newKind);
            return;
        }

        if (TryMatchWatchedPath(e.OldFullPath, out var matchedOldPath, out var oldKind))
        {
            DispatchFsMatch(matchedOldPath, oldKind);
        }
    }

    private void DispatchFsMatch(string matchedFullPath, WatchedFileKind kind)
    {
        switch (kind)
        {
            case WatchedFileKind.PrimaryWowUi:
                NotifyFileChanged();
                break;
            case WatchedFileKind.ExternalStyle:
                NotifyExternalFileChanged(matchedFullPath);
                break;
            case WatchedFileKind.ExternalSvg:
                ScheduleExternalSvgChanged(matchedFullPath);
                break;
        }
    }

    private void ScheduleExternalSvgChanged(string fullSvgPath)
    {
        lock (_gate)
        {
            if (_disposed || !_watchedSvgDependencies.Contains(fullSvgPath))
            {
                return;
            }

            if (!_changeQueued)
            {
                _pendingChangeTimestamp = Stopwatch.GetTimestamp();
                _changeQueued = true;
            }

            _pendingSvgPaths ??= new HashSet<string>(PathComparer);
            _pendingSvgPaths.Add(fullSvgPath);
            _debounceTimer?.Change(_options.DebounceDelay, Timeout.InfiniteTimeSpan);
        }
    }

    private bool TryMatchWatchedPath(string? candidatePath, out string matchedFullPath, out WatchedFileKind kind)
    {
        matchedFullPath = string.Empty;
        kind = WatchedFileKind.None;
        if (string.IsNullOrEmpty(candidatePath)) return false;

        var fullCandidate = TryGetFullPath(candidatePath);
        if (fullCandidate is null) return false;

        if (PathComparer.Equals(fullCandidate, _fullPath))
        {
            matchedFullPath = _fullPath;
            kind = WatchedFileKind.PrimaryWowUi;
            return true;
        }

        lock (_gate)
        {
            if (_disposed) return false;

            if (_watchedStyleDependencies.Contains(fullCandidate))
            {
                matchedFullPath = fullCandidate;
                kind = WatchedFileKind.ExternalStyle;
                return true;
            }

            if (_watchedSvgDependencies.Contains(fullCandidate))
            {
                matchedFullPath = fullCandidate;
                kind = WatchedFileKind.ExternalSvg;
                return true;
            }
        }

        return false;
    }

    private void OnDebounceElapsed()
    {
        long startTimestamp;
        string? triggerFilePath;
        bool primaryChanged;
        bool forceReparse;
        string fallbackSource;
        string[]? pendingSvgPaths = null;

        lock (_gate)
        {
            if (_disposed || !_changeQueued) return;
            _changeQueued = false;
            startTimestamp = _pendingChangeTimestamp;
            triggerFilePath = _pendingTriggerFilePath;
            primaryChanged = _pendingPrimaryChanged;
            forceReparse = _pendingForceReparse;
            fallbackSource = _baselineSource;
            _pendingTriggerFilePath = null;
            _pendingPrimaryChanged = false;
            _pendingForceReparse = false;
            if (_pendingSvgPaths is { Count: > 0 })
            {
                pendingSvgPaths = _pendingSvgPaths.ToArray();
                _pendingSvgPaths.Clear();
            }
        }

        if (primaryChanged || forceReparse || triggerFilePath is not null)
        {
            var content = DiskExternalFileResolver.TryReadFileWithRetry(_fullPath);
            if (content is null && !primaryChanged && !string.IsNullOrEmpty(fallbackSource))
            {
                content = fallbackSource;
            }

            if (content is not null)
            {
                ProcessSourceChangeCore(
                    content,
                    forceReparse: forceReparse,
                    triggerFilePath: primaryChanged ? null : triggerFilePath,
                    changeStartTimestamp: startTimestamp);
            }
        }

        if (pendingSvgPaths is not null)
        {
            for (var i = 0; i < pendingSvgPaths.Length; i++)
            {
                ProcessExternalSvgChangeCore(pendingSvgPaths[i], dispatchDiagnosticsToUiThread: true);
            }
        }
    }

    private void ProcessExternalSvgChangeCore(string fullSvgPath, bool dispatchDiagnosticsToUiThread)
    {
        lock (_gate)
        {
            if (_disposed || !_watchedSvgDependencies.Contains(fullSvgPath))
            {
                return;
            }
        }

        var svgText = DiskExternalFileResolver.TryReadFileWithRetry(fullSvgPath);
        if (svgText is null)
        {
            HotReloadStyleDiagnostic[] unreadableDiagnostics =
            [
                new HotReloadStyleDiagnostic(
                    SvgAssetParser.DiagnosticCode,
                    $"Imported SVG asset '{Path.GetFileName(fullSvgPath)}' could not be read from disk.",
                    Line: 1,
                    FilePath: fullSvgPath,
                    Column: 1)
            ];
            EmitDiagnostics(unreadableDiagnostics, dispatchDiagnosticsToUiThread);
            return;
        }

        var svgDoc = SvgAssetParser.Parse(fullSvgPath, svgText);
        if (svgDoc.Diagnostics.Count > 0)
        {
            var hotDiagnostics = new List<HotReloadStyleDiagnostic>(svgDoc.Diagnostics.Count);
            for (var i = 0; i < svgDoc.Diagnostics.Count; i++)
            {
                var diag = svgDoc.Diagnostics[i];
                hotDiagnostics.Add(new HotReloadStyleDiagnostic(
                    diag.Code,
                    diag.Message,
                    diag.Line,
                    fullSvgPath,
                    diag.Column));
            }

            EmitDiagnostics(hotDiagnostics, dispatchDiagnosticsToUiThread);
        }

        if (svgDoc.HasErrors)
        {
            return;
        }

        lock (_gate)
        {
            if (_disposed) return;
        }

        _handle.ClearStyleOnlyRemountSuppression();
        _options.OnStructuralChangeDetected?.Invoke(fullSvgPath);
    }

    private void EmitDiagnostics(IReadOnlyList<HotReloadStyleDiagnostic> diagnostics, bool dispatchToUiThread)
    {
        if (diagnostics.Count == 0 || _options.OnDiagnostics is null)
        {
            return;
        }

        if (!dispatchToUiThread)
        {
            _options.OnDiagnostics.Invoke(diagnostics);
            return;
        }

        _handle.Scheduler.PostToFrame(() =>
        {
            lock (_gate)
            {
                if (_disposed) return;
            }

            _options.OnDiagnostics?.Invoke(diagnostics);
        });
        _handle.WakeUiLoop();
    }

    private void ApplyEvaluatedStyleOnUiThread(
        long seq,
        string source,
        WowUiDocument parsedDoc,
        string swapFilePath,
        double parseMs,
        long changeStartTimestamp)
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
            FilePath: swapFilePath,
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
            ApplyEvaluatedStyleOnUiThread(seq, source, parsedDoc, _fullPath, parseMs, changeStartTimestamp);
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

    private void DisposeWatcher(FileSystemWatcher watcher)
    {
        try
        {
            watcher.EnableRaisingEvents = false;
        }
        catch (ObjectDisposedException)
        {
        }
        catch (FileNotFoundException)
        {
        }

        watcher.Changed -= OnFsEvent;
        watcher.Created -= OnFsEvent;
        watcher.Deleted -= OnFsEvent;
        watcher.Renamed -= OnFsRenamed;
        watcher.Error -= OnFsError;
        watcher.Dispose();
    }

    private static bool HasExternalStyleImports(WowUiDocument doc)
    {
        for (var i = 0; i < doc.Imports.Count; i++)
        {
            if (doc.Imports[i].Kind == WowImportKind.StyleFile)
            {
                return true;
            }
        }
        return false;
    }

    private static string? TryGetFullPath(string path)
    {
        try
        {
            return Path.GetFullPath(path);
        }
        catch (Exception ex) when (ex is ArgumentException or PathTooLongException or NotSupportedException)
        {
            return null;
        }
    }

    private static double ElapsedMs(long start, long end)
        => (end - start) * 1000.0 / Stopwatch.Frequency;

    /// <summary>Stops watching the component and all imported stylesheet and SVG asset directories and disposes all watchers and timers.</summary>
    public void Dispose()
    {
        FileSystemWatcher[] watchers;
        ITimer? timer;
        lock (_gate)
        {
            if (_disposed) return;
            _disposed = true;
            _changeQueued = false;
            _pendingTriggerFilePath = null;
            _pendingPrimaryChanged = false;
            _pendingForceReparse = false;
            _pendingSvgPaths?.Clear();
            watchers = _watchers.Count == 0 ? Array.Empty<FileSystemWatcher>() : _watchers.Values.ToArray();
            _watchers.Clear();
            _watchedStyleDependencies.Clear();
            _watchedSvgDependencies.Clear();
            timer = _debounceTimer;
            _debounceTimer = null;
        }

        for (var i = 0; i < watchers.Length; i++)
        {
            DisposeWatcher(watchers[i]);
        }

        timer?.Dispose();
    }
}
