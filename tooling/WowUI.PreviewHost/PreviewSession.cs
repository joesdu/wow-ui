using System.Diagnostics;
using WowUI.Compiler.Core;
using WowUI.Controls;
using WowUI.Core;
using WowUI.HotReload;
using WowUI.Layout;
using WowUI.Reactive;
using WowUI.Rendering.Abstractions;
using WowUI.Rendering.Web;
using WowUI.Style;

namespace WowUI.PreviewHost;

/// <summary>
/// Manages a single preview session on the owning single-threaded preview dispatcher (honoring
/// <see cref="ReactiveScheduler"/> thread affinity). Implements the Scheme C hybrid architecture:
/// live runtime rendering via shadow-copied collectible <see cref="System.Runtime.Loader.AssemblyLoadContext"/>,
/// sub-50ms <c>HotReload</c> style/static-template patching, and automatic Static AST fallback.
/// </summary>
internal sealed class PreviewSession : IDisposable
{
    private readonly string _sessionId;
    private readonly SkiaFontManager _sharedFontManager;
    private readonly OverlayExternalFileResolver _resolver;
    private readonly Action<PreviewFrameNotification> _onFrame;
    private readonly Action<PreviewStatusNotification> _onStatus;
    private readonly Action<PreviewRevealSourceNotification> _onRevealSource;
    private readonly Action<Action> _postToSessionThread;

    private readonly PreviewSourceMapper _sourceMapper = new();
    private readonly Dictionary<string, (string FilePath, WowUiDocument Document)> _childDocCache = new(StringComparer.OrdinalIgnoreCase);
    private readonly Stack<NodeId> _nodeCountStack = new(64);

    private string _filePath = string.Empty;
    private string _currentSource = string.Empty;
    private string? _workspaceRoot;
    private PreviewOptions _options = new();
    private ResolvedTheme _theme;
    private PreviewAssemblyLoader.ProjectInfo? _projectInfo;

    // Active runtime state (owned exclusively by the session dispatcher thread)
    private ReactiveScheduler? _scheduler;
    private NodeArena? _arena;
    private FlexLayoutEngine? _layout;
    private SkiaWasmRenderBackend? _backend;
    private RenderFramePipeline? _pipeline;
    private FocusManager? _focus;
    private PortalOverlayManager? _overlays;
    private PreviewInputRouter? _input;
    private StyleSheetCache? _styleCache;

    private NodeId _hostRoot = NodeId.None;
    private NodeId _mountedRoot = NodeId.None;
    private PreviewAssemblyLoader.LoadedPreviewBundle? _loadedBundle;
    private WowComponent? _liveComponent;
    private readonly List<WowComponent> _mountedHybridComponents = new();
    private readonly List<PreviewExtendedLayoutEvaluator.CompiledSheet> _activeExtendedLayoutSheets = new();
    private List<PreviewAssemblyLoader.DiscoveredScenario> _scenarios = new();
    private string _activeScenarioId = "default";
    private WowUiDocument? _lastDocument;
    private ResolvedStyleSheet? _lastGlobalHotSheet;

    private string _activeMode = "static-ast";
    private string _statusMessage = "Ready";
    private IReadOnlyList<PreviewDiagnostic> _diagnostics = Array.Empty<PreviewDiagnostic>();
    private PreviewSourceLocation? _inspectHighlight;
    private uint _lastInspectNodeId;
    private string _lastEmittedCursor = "default";
    private PreviewScenarioInfo[]? _cachedScenarioInfos;
    private long _frameSequence;
    private CancellationTokenSource? _buildCts;
    private bool _disposed;

    public PreviewSession(
        string sessionId,
        SkiaFontManager sharedFontManager,
        OverlayExternalFileResolver resolver,
        Action<PreviewFrameNotification> onFrame,
        Action<PreviewStatusNotification> onStatus,
        Action<PreviewRevealSourceNotification> onRevealSource,
        Action<Action> postToSessionThread)
    {
        _sessionId = sessionId;
        _sharedFontManager = sharedFontManager;
        _resolver = resolver;
        _onFrame = onFrame;
        _onStatus = onStatus;
        _onRevealSource = onRevealSource;
        _postToSessionThread = postToSessionThread;
        _theme = PreviewThemeHelper.ResolveTheme(_options.Theme, _options.PrimaryColor);
    }

    public string SessionId => _sessionId;
    public string FilePath => _filePath;
    public PreviewFrameNotification? LastFrame { get; private set; }

    public PreviewFrameNotification Open(
        string filePath,
        string? source,
        string? workspaceRoot,
        PreviewOptions? options,
        bool allowBackgroundBuild = true)
    {
        _filePath = Path.GetFullPath(filePath);
        _workspaceRoot = workspaceRoot;
        _options = SanitizeOptions(options ?? _options);
        _theme = PreviewThemeHelper.ResolveTheme(_options.Theme, _options.PrimaryColor);

        _currentSource = source ?? (File.Exists(_filePath) ? File.ReadAllText(_filePath) : string.Empty);
        _projectInfo = PreviewAssemblyLoader.TryFindOwningProject(_filePath);
        _resolver.ProjectRoot = _projectInfo?.ProjectDirectory ?? _workspaceRoot ?? Path.GetDirectoryName(_filePath);
        _resolver.SetBuffer(_filePath, _currentSource);

        var parsedDoc = WowUiParser.Parse(_filePath, _currentSource, _resolver);
        _lastDocument = parsedDoc;

        if (string.Equals(_options.Mode, "static", StringComparison.OrdinalIgnoreCase))
        {
            MountStaticAst(parsedDoc, extraDiagnostics: null, statusMessage: "Static AST mode");
            return RenderAndEmitFrame(emitNotification: false);
        }

        // Scheme C: Try immediate Live mount if a compiled assembly already exists on disk;
        // otherwise render instant Static AST first and kick off background incremental build.
        if (_projectInfo is not null && File.Exists(_projectInfo.OutputAssemblyPath))
        {
            var dllWriteUtc = File.GetLastWriteTimeUtc(_projectInfo.OutputAssemblyPath);
            var fileWriteUtc = File.Exists(_filePath) ? File.GetLastWriteTimeUtc(_filePath) : DateTime.MinValue;
            var mountedLive = TryMountLiveFromAssembly(_projectInfo.OutputAssemblyPath, parsedDoc, out var liveError);
            if (mountedLive)
            {
                // Apply unsaved style overlay immediately if buffer differs from disk
                if (source is not null && File.Exists(_filePath))
                {
                    TryApplyUnsavedDiffOnOpen(parsedDoc);
                }

                var frame = RenderAndEmitFrame(emitNotification: false);
                if (allowBackgroundBuild && fileWriteUtc > dllWriteUtc.AddSeconds(1))
                {
                    StartBackgroundBuild(parsedDoc);
                }
                return frame;
            }

            // Live mount failed (e.g., component requires [WowPreview] or type not yet in old DLL) -> fallback + build
            var diag = string.IsNullOrEmpty(liveError)
                ? Array.Empty<PreviewDiagnostic>()
                : [new PreviewDiagnostic("PRV001", liveError, "info", _filePath, 1, 1)];
            MountStaticAst(parsedDoc, diag, statusMessage: "Static AST fallback (building live assembly...)");
            var fallbackFrame = RenderAndEmitFrame(emitNotification: false);
            if (allowBackgroundBuild)
            {
                StartBackgroundBuild(parsedDoc);
            }
            return fallbackFrame;
        }

        MountStaticAst(
            parsedDoc,
            extraDiagnostics: null,
            statusMessage: _projectInfo is not null
                ? "Instant Static AST preview (building project...)"
                : "Static AST preview (no owning .csproj found)");
        var initialFrame = RenderAndEmitFrame(emitNotification: false);
        if (allowBackgroundBuild && _projectInfo is not null)
        {
            StartBackgroundBuild(parsedDoc);
        }
        return initialFrame;
    }

    public PreviewFrameNotification UpdateDocument(string filePath, string source, bool triggerRebuild)
    {
        var fullPath = Path.GetFullPath(filePath);
        _resolver.SetBuffer(fullPath, source);

        var isMainFile = string.Equals(
            OverlayExternalFileResolver.NormalizeKey(fullPath),
            OverlayExternalFileResolver.NormalizeKey(_filePath),
            StringComparison.OrdinalIgnoreCase);

        if (isMainFile)
        {
            if (!triggerRebuild && LastFrame is not null && string.Equals(_currentSource, source, StringComparison.Ordinal))
            {
                return LastFrame;
            }
            _currentSource = source;
        }

        var nextDoc = WowUiParser.Parse(_filePath, _currentSource, _resolver);

        if (string.Equals(_options.Mode, "static", StringComparison.OrdinalIgnoreCase))
        {
            _lastDocument = nextDoc;
            MountStaticAst(nextDoc, extraDiagnostics: null, statusMessage: "Static AST mode");
            return RenderAndEmitFrame(emitNotification: false);
        }

        // Fast-path hot patching when currently in live/hot-patched mode
        if (_liveComponent is not null &&
            _arena is not null &&
            !_mountedRoot.IsNone &&
            _arena.IsAlive(_mountedRoot) &&
            _lastDocument is not null)
        {
            var classification = HotReloadStyleEvaluator.ClassifyChange(_lastDocument, nextDoc);

            if (classification == WowUiChangeClassification.ParseError)
            {
                _diagnostics = ExtractParseDiagnostics(nextDoc);
                _statusMessage = "Syntax error — keeping last valid live frame";
                return RenderAndEmitFrame(emitNotification: false);
            }

            if (classification == WowUiChangeClassification.StyleOnly)
            {
                if (TryHotPatchStyles(nextDoc))
                {
                    _lastDocument = nextDoc;
                    return RenderAndEmitFrame(emitNotification: false);
                }
            }
            else if (classification == WowUiChangeClassification.Structural &&
                     TryHotPatchStaticTemplate(_lastDocument, nextDoc))
            {
                _lastDocument = nextDoc;
                if (triggerRebuild && _projectInfo is not null)
                {
                    StartBackgroundBuild(nextDoc);
                }
                return RenderAndEmitFrame(emitNotification: false);
            }
            else if (classification == WowUiChangeClassification.Unchanged)
            {
                if (triggerRebuild && _projectInfo is not null)
                {
                    StartBackgroundBuild(nextDoc);
                }
                return LastFrame ?? RenderAndEmitFrame(emitNotification: false);
            }
        }

        _lastDocument = nextDoc;

        // Structural change: show immediate Static AST preview so layout updates while typing,
        // and rebuild when saved / requested.
        MountStaticAst(
            nextDoc,
            extraDiagnostics: null,
            statusMessage: triggerRebuild
                ? "Rebuilding live component..."
                : "Static AST preview (save or Rebuild for live runtime)");
        var frame = RenderAndEmitFrame(emitNotification: false);

        if (triggerRebuild && _projectInfo is not null)
        {
            StartBackgroundBuild(nextDoc);
        }

        return frame;
    }

    public PreviewFrameNotification SetOptions(PreviewOptions newOptions)
    {
        var prev = _options;
        var sanitized = SanitizeOptions(newOptions);
        var modeChanged = !string.Equals(prev.Mode, sanitized.Mode, StringComparison.OrdinalIgnoreCase);
        var scenarioChanged = !string.Equals(prev.ScenarioId, sanitized.ScenarioId, StringComparison.Ordinal);
        var themeChanged = !string.Equals(prev.Theme, sanitized.Theme, StringComparison.OrdinalIgnoreCase)
            || !string.Equals(prev.PrimaryColor, sanitized.PrimaryColor, StringComparison.OrdinalIgnoreCase);
        var viewportChanged = prev.Width != sanitized.Width
            || prev.Height != sanitized.Height
            || MathF.Abs(prev.Scale - sanitized.Scale) > 0.001f;
        var inspectChanged = prev.InspectEnabled != sanitized.InspectEnabled;

        if (!modeChanged && !scenarioChanged && !themeChanged && !viewportChanged && !inspectChanged && LastFrame is not null)
        {
            return LastFrame;
        }

        _options = sanitized;
        if (!sanitized.InspectEnabled)
        {
            _inspectHighlight = null;
            _lastInspectNodeId = 0;
        }

        _theme = PreviewThemeHelper.ResolveTheme(_options.Theme, _options.PrimaryColor);

        if (modeChanged && !string.IsNullOrEmpty(_filePath))
        {
            return Open(_filePath, _currentSource, _workspaceRoot, _options, allowBackgroundBuild: true);
        }

        if (scenarioChanged && _loadedBundle is not null && _lastDocument is not null && _scenarios.Count > 0)
        {
            var chosen = _scenarios.FirstOrDefault(s => string.Equals(s.Info.Id, _options.ScenarioId, StringComparison.Ordinal));
            if (chosen is not null)
            {
                if (!string.IsNullOrWhiteSpace(chosen.Info.Theme))
                {
                    _options = _options with { Theme = PreviewThemeHelper.NormalizeThemeName(chosen.Info.Theme) };
                }
                if (!string.IsNullOrWhiteSpace(chosen.Info.PrimaryColor))
                {
                    _options = _options with { PrimaryColor = chosen.Info.PrimaryColor };
                }
                if (chosen.Info.Width > 0 && chosen.Info.Height > 0)
                {
                    _options = _options with { Width = chosen.Info.Width, Height = chosen.Info.Height };
                }
                _theme = PreviewThemeHelper.ResolveTheme(_options.Theme, _options.PrimaryColor);
                if (TryMountScenarioInstance(_loadedBundle, chosen, _lastDocument, out var err))
                {
                    return RenderAndEmitFrame(emitNotification: false);
                }
                MountStaticAst(
                    _lastDocument,
                    string.IsNullOrEmpty(err) ? null : [new PreviewDiagnostic("PRV002", err, "warning", _filePath, 1, 1)],
                    "Static AST fallback");
                return RenderAndEmitFrame(emitNotification: false);
            }
        }

        if (themeChanged)
        {
            ReapplyTheme();
        }

        return RenderAndEmitFrame(emitNotification: false);
    }

    public PreviewFrameNotification? HandlePointerEvent(PreviewPointerEventParams p)
    {
        if (_arena is null || _layout is null || _input is null || _scheduler is null)
        {
            return null;
        }

        using var scope = _scheduler.EnterScope();

        if (_options.InspectEnabled)
        {
            if (string.Equals(p.Kind, "leave", StringComparison.OrdinalIgnoreCase))
            {
                if (_inspectHighlight is null && _lastInspectNodeId == 0)
                {
                    return null;
                }
                _inspectHighlight = null;
                _lastInspectNodeId = 0;
                return RenderAndEmitFrame(emitNotification: true);
            }

            if (string.Equals(p.Kind, "move", StringComparison.OrdinalIgnoreCase))
            {
                var hit = _layout.HitTest(_arena, _hostRoot, p.X, p.Y);
                var nextNodeId = !hit.IsNone && hit != _hostRoot ? hit.RawValue : 0u;
                if (nextNodeId == _lastInspectNodeId)
                {
                    return null;
                }
                _lastInspectNodeId = nextNodeId;
                _inspectHighlight = nextNodeId != 0
                    ? _sourceMapper.ResolveNodeSource(_arena, hit, _filePath)
                    : null;
                return RenderAndEmitFrame(emitNotification: true);
            }

            if (string.Equals(p.Kind, "down", StringComparison.OrdinalIgnoreCase))
            {
                var hit = _layout.HitTest(_arena, _hostRoot, p.X, p.Y);
                var nextNodeId = !hit.IsNone && hit != _hostRoot ? hit.RawValue : 0u;
                var changed = nextNodeId != _lastInspectNodeId;
                _lastInspectNodeId = nextNodeId;
                if (nextNodeId != 0)
                {
                    _inspectHighlight = _sourceMapper.ResolveNodeSource(_arena, hit, _filePath);
                    if (_inspectHighlight is not null)
                    {
                        _onRevealSource(new PreviewRevealSourceNotification(_sessionId, _inspectHighlight));
                    }
                }
                return changed ? RenderAndEmitFrame(emitNotification: true) : null;
            }

            return null;
        }

        bool dirty;
        switch (p.Kind.ToLowerInvariant())
        {
            case "move":
                dirty = _input.OnPointerMove(p.X, p.Y);
                break;
            case "down":
                dirty = _input.OnPointerDown(p.X, p.Y);
                break;
            case "up":
                dirty = _input.OnPointerUp(p.X, p.Y);
                break;
            case "wheel":
                dirty = _input.OnWheel(p.X, p.Y, p.DeltaX, p.DeltaY);
                break;
            case "leave":
                dirty = _input.OnPointerLeave();
                break;
            default:
                return null;
        }

        // Skip expensive rasterization + PNG encoding when pointer move/leave caused no visual, cursor, or animation change.
        if (!dirty &&
            string.Equals(_input.Cursor, _lastEmittedCursor, StringComparison.Ordinal) &&
            (_pipeline is null || !_pipeline.HasActiveAnimations))
        {
            return null;
        }

        return RenderAndEmitFrame(emitNotification: true);
    }

    public PreviewFrameNotification? HandleKeyEvent(PreviewKeyEventParams p)
    {
        if (_input is null || _scheduler is null)
        {
            return null;
        }

        using var scope = _scheduler.EnterScope();
        var handled = string.Equals(p.Kind, "text", StringComparison.OrdinalIgnoreCase)
            ? _input.OnTextInput(p.Text)
            : _input.OnKeyDown(p.Key, p.Ctrl, p.Shift, p.Alt, p.Meta);

        return handled ? RenderAndEmitFrame(emitNotification: true) : null;
    }

    public PreviewInspectResult InspectAt(float x, float y, bool reveal)
    {
        if (_arena is null || _layout is null || _hostRoot.IsNone || !_arena.IsAlive(_hostRoot))
        {
            return new PreviewInspectResult(Hit: false);
        }

        var hit = _layout.HitTest(_arena, _hostRoot, x, y);
        if (hit.IsNone || hit == _hostRoot || !_arena.IsAlive(hit))
        {
            _inspectHighlight = null;
            return new PreviewInspectResult(Hit: false);
        }

        var loc = _sourceMapper.ResolveNodeSource(_arena, hit, _filePath);
        _inspectHighlight = loc;
        if (reveal && loc is not null)
        {
            _onRevealSource(new PreviewRevealSourceNotification(_sessionId, loc));
        }

        RenderAndEmitFrame();
        return new PreviewInspectResult(Hit: true, Box: loc?.Box, Source: loc);
    }

    public PreviewFrameNotification HighlightSourceLine(string filePath, int line)
    {
        if (_arena is null || _hostRoot.IsNone || !_arena.IsAlive(_hostRoot))
        {
            return RenderAndEmitFrame();
        }

        _inspectHighlight = _sourceMapper.FindNodeForSourceLine(_arena, _hostRoot, filePath, line);
        return RenderAndEmitFrame();
    }

    public async Task<PreviewFrameNotification> RebuildAndRenderAsync(CancellationToken ct)
    {
        if (_projectInfo is null)
        {
            var doc = _lastDocument ?? WowUiParser.Parse(_filePath, _currentSource, _resolver);
            MountStaticAst(doc, extraDiagnostics: null, statusMessage: "Static AST preview (no .csproj)");
            return RenderAndEmitFrame(emitNotification: false);
        }

        _onStatus(new PreviewStatusNotification(_sessionId, _filePath, "building", $"Building {_projectInfo.AssemblyName}..."));
        var build = await PreviewAssemblyLoader.BuildProjectAsync(_projectInfo, ct).ConfigureAwait(false);

        var tcs = new TaskCompletionSource<PreviewFrameNotification>(TaskCreationOptions.RunContinuationsAsynchronously);
        _postToSessionThread(() =>
        {
            try
            {
                tcs.TrySetResult(ApplyBuildResult(build, emitNotification: false));
            }
            catch (Exception ex)
            {
                tcs.TrySetException(ex);
            }
        });
        return await tcs.Task.ConfigureAwait(false);
    }

    private void StartBackgroundBuild(WowUiDocument doc)
    {
        if (_projectInfo is null || _disposed) return;

        CancelPendingBuild();
        var cts = new CancellationTokenSource();
        _buildCts = cts;
        var project = _projectInfo;

        _onStatus(new PreviewStatusNotification(_sessionId, _filePath, "building", $"Building {project.AssemblyName}..."));

        _ = Task.Run(async () =>
        {
            try
            {
                var result = await PreviewAssemblyLoader.BuildProjectAsync(project, cts.Token).ConfigureAwait(false);
                if (cts.IsCancellationRequested || _disposed) return;

                _postToSessionThread(() =>
                {
                    if (cts.IsCancellationRequested || _disposed) return;
                    ApplyBuildResult(result, emitNotification: true);
                });
            }
            catch (OperationCanceledException)
            {
                // Superseded by newer edit/rebuild.
            }
            catch (Exception ex)
            {
                if (_disposed) return;
                _postToSessionThread(() =>
                {
                    if (_disposed) return;
                    _diagnostics = [new PreviewDiagnostic("BUILD", ex.Message, "error", _filePath, 1, 1)];
                    _onStatus(new PreviewStatusNotification(_sessionId, _filePath, "fallback", $"Build error: {ex.Message}"));
                    RenderAndEmitFrame(emitNotification: true);
                });
            }
        });
    }

    private PreviewFrameNotification ApplyBuildResult(PreviewAssemblyLoader.BuildResult build, bool emitNotification)
    {
        var doc = _lastDocument ?? WowUiParser.Parse(_filePath, _currentSource, _resolver);
        if (build.Succeeded && !string.IsNullOrEmpty(build.OutputAssemblyPath))
        {
            if (TryMountLiveFromAssembly(build.OutputAssemblyPath!, doc, out var err))
            {
                _diagnostics = build.Diagnostics;
                _statusMessage = $"Live ({build.Summary})";
                _onStatus(new PreviewStatusNotification(_sessionId, _filePath, "ready", _statusMessage));
                return RenderAndEmitFrame(emitNotification);
            }

            var combined = new List<PreviewDiagnostic>(build.Diagnostics);
            if (!string.IsNullOrEmpty(err))
            {
                combined.Add(new PreviewDiagnostic("PRV001", err, "warning", _filePath, 1, 1));
            }
            MountStaticAst(doc, combined, "Static AST fallback (live instantiation unavailable)");
            _onStatus(new PreviewStatusNotification(_sessionId, _filePath, "fallback", _statusMessage));
            return RenderAndEmitFrame(emitNotification);
        }

        MountStaticAst(doc, build.Diagnostics, $"Static AST fallback — {build.Summary}");
        _onStatus(new PreviewStatusNotification(_sessionId, _filePath, "fallback", _statusMessage));
        return RenderAndEmitFrame(emitNotification);
    }

    private bool TryMountLiveFromAssembly(string assemblyPath, WowUiDocument doc, out string? error)
    {
        error = null;
        PreviewAssemblyLoader.LoadedPreviewBundle? nextBundle = null;
        try
        {
            nextBundle = PreviewAssemblyLoader.LoadBundle(assemblyPath);
            var componentType = PreviewAssemblyLoader.ResolveComponentType(nextBundle, doc, _filePath);
            if (componentType is null)
            {
                error = $"Type '{doc.Namespace}.{doc.ComponentName}' not found in '{Path.GetFileName(assemblyPath)}'.";
                nextBundle.Dispose();
                return false;
            }

            var scenarios = PreviewAssemblyLoader.DiscoverScenarios(nextBundle, componentType);
            if (scenarios.Count == 0)
            {
                error = $"Component '{componentType.Name}' requires constructor parameters. Add a static [WowPreview] factory method.";
                nextBundle.Dispose();
                return false;
            }

            var chosen = scenarios.FirstOrDefault(s => string.Equals(s.Info.Id, _options.ScenarioId, StringComparison.Ordinal))
                ?? scenarios[0];

            _scenarios = scenarios;
            _cachedScenarioInfos = new PreviewScenarioInfo[scenarios.Count];
            for (var i = 0; i < scenarios.Count; i++)
            {
                _cachedScenarioInfos[i] = scenarios[i].Info;
            }
            if (!TryMountScenarioInstance(nextBundle, chosen, doc, out error))
            {
                nextBundle.Dispose();
                return false;
            }

            return true;
        }
        catch (Exception ex)
        {
            error = $"{ex.GetType().Name}: {ex.Message}";
            nextBundle?.Dispose();
            return false;
        }
    }

    private bool TryMountScenarioInstance(
        PreviewAssemblyLoader.LoadedPreviewBundle bundle,
        PreviewAssemblyLoader.DiscoveredScenario scenario,
        WowUiDocument doc,
        out string? error)
    {
        error = null;
        ResetRuntimePipeline(disposeBundle: !ReferenceEquals(_loadedBundle, bundle));
        _loadedBundle = bundle;
        _activeScenarioId = scenario.Info.Id;

        using var scope = _scheduler!.EnterScope();
        var instance = PreviewAssemblyLoader.InstantiateScenario(scenario, out error);
        if (instance is null)
        {
            return false;
        }

        try
        {
            _liveComponent = instance;
            _mountedRoot = instance.Mount(_arena!, _hostRoot);
            if (_mountedRoot.IsNone || !_arena!.IsAlive(_mountedRoot))
            {
                error = $"Component '{instance.GetType().Name}' returned an empty root node.";
                return false;
            }

            PreviewAssemblyLoader.ApplyThemesToMountedTree(
                bundle,
                _arena,
                _hostRoot,
                instance,
                in _theme,
                _styleCache!);

            _sourceMapper.Clear();
            _sourceMapper.IndexLiveComponentTree(instance, _filePath, doc, ResolveChildComponentSource);

            _activeMode = "live";
            _statusMessage = $"Live — {instance.GetType().Name}";
            _lastGlobalHotSheet = null;
            _diagnostics = ExtractParseDiagnostics(doc);
            return true;
        }
        catch (Exception ex)
        {
            error = $"{ex.GetType().Name}: {ex.Message}";
            try { instance.Dispose(); } catch { }
            _liveComponent = null;
            return false;
        }
    }

    private void MountStaticAst(
        WowUiDocument doc,
        IReadOnlyList<PreviewDiagnostic>? extraDiagnostics,
        string statusMessage)
    {
        ResetRuntimePipeline(disposeBundle: false);
        EnsurePreviewBundleLoadedForHybrid();

        using var scope = _scheduler!.EnterScope();
        _sourceMapper.Clear();
        var staticResult = StaticAstPreviewRenderer.Render(
            _arena!,
            _hostRoot,
            _filePath,
            _currentSource,
            in _theme,
            _resolver,
            _sourceMapper,
            _loadedBundle,
            _styleCache);

        _mountedRoot = staticResult.RootNode;
        _activeExtendedLayoutSheets.Clear();
        for (var i = 0; i < staticResult.ExtendedLayoutSheets.Count; i++)
        {
            _activeExtendedLayoutSheets.Add(staticResult.ExtendedLayoutSheets[i]);
        }
        _mountedHybridComponents.Clear();
        for (var i = 0; i < staticResult.MountedHybridComponents.Count; i++)
        {
            _mountedHybridComponents.Add(staticResult.MountedHybridComponents[i]);
        }

        _activeMode = "static-ast";
        _statusMessage = statusMessage;

        var combined = new List<PreviewDiagnostic>(staticResult.Diagnostics.Count + (extraDiagnostics?.Count ?? 0));
        if (extraDiagnostics is not null) combined.AddRange(extraDiagnostics);
        combined.AddRange(staticResult.Diagnostics);
        _diagnostics = combined;
    }

    private void EnsurePreviewBundleLoadedForHybrid()
    {
        if (_loadedBundle is not null || _projectInfo is null) return;
        if (!File.Exists(_projectInfo.OutputAssemblyPath)) return;

        try
        {
            _loadedBundle = PreviewAssemblyLoader.LoadBundle(_projectInfo.OutputAssemblyPath);
        }
        catch
        {
            // Pure zero-build static fallback remains fully functional without a compiled DLL.
        }
    }

    private void TryApplyUnsavedDiffOnOpen(WowUiDocument liveBufferDoc)
    {
        try
        {
            var diskSource = File.ReadAllText(_filePath);
            if (string.Equals(diskSource, _currentSource, StringComparison.Ordinal)) return;

            var diskDoc = WowUiParser.Parse(_filePath, diskSource, _resolver);
            var cls = HotReloadStyleEvaluator.ClassifyChange(diskDoc, liveBufferDoc);
            if (cls == WowUiChangeClassification.StyleOnly)
            {
                TryHotPatchStyles(liveBufferDoc);
            }
            else if (cls == WowUiChangeClassification.Structural)
            {
                TryHotPatchStaticTemplate(diskDoc, liveBufferDoc);
            }
        }
        catch
        {
            // Ignore best-effort diff on open.
        }
    }

    private bool TryHotPatchStyles(WowUiDocument nextDoc)
    {
        if (_arena is null || _mountedRoot.IsNone || !_arena.IsAlive(_mountedRoot) || _scheduler is null)
        {
            return false;
        }

        using var scope = _scheduler.EnterScope();
        var scopeId = StyleResolver.GetNodeScope(_arena, _mountedRoot);
        var tokenResolver = new PreviewTokenResolver(nextDoc, in _theme, _loadedBundle, _resolver);
        var eval = HotReloadStyleEvaluator.EvaluateDocument(nextDoc, scopeId, in _theme, tokenResolver);
        if (!eval.Succeeded || eval.StyleSheet is null)
        {
            _diagnostics = eval.Diagnostics
                .Select(d => new PreviewDiagnostic(d.Code, d.Message, "error", d.FilePath ?? _filePath, Math.Max(1, d.Line), Math.Max(1, d.Column)))
                .ToArray();
            _statusMessage = "Style error — keeping last valid styles";
            return true;
        }

        HotReloadStyleApplier.ApplySubtree(_arena, _mountedRoot, eval.StyleSheet, _lastGlobalHotSheet);
        if (!eval.StyleSheet.IsScoped)
        {
            _lastGlobalHotSheet = eval.StyleSheet;
        }

        // Also update extended layout rules (Grid, FlexWrap, Min/Max, Position, Overflow, AutoMargin) in place
        var extSheet = PreviewExtendedLayoutEvaluator.Compile(nextDoc, scopeId, in _theme, tokenResolver);
        _activeExtendedLayoutSheets.RemoveAll(s => s.ScopeId == (nextDoc.StyleScoped ? scopeId : (ushort)0));
        if (extSheet is not null)
        {
            _activeExtendedLayoutSheets.Add(extSheet);
            PreviewExtendedLayoutEvaluator.ApplyTree(_arena, _mountedRoot, _activeExtendedLayoutSheets);
        }

        _activeMode = "hot-patched";
        _statusMessage = $"Hot-patched styles ({eval.ElapsedMs:0.0} ms, state preserved)";
        _diagnostics = Array.Empty<PreviewDiagnostic>();
        _pipeline?.RequestFrame();
        return true;
    }

    private bool TryHotPatchStaticTemplate(WowUiDocument prevDoc, WowUiDocument nextDoc)
    {
        if (_arena is null || _mountedRoot.IsNone || !_arena.IsAlive(_mountedRoot) || _scheduler is null)
        {
            return false;
        }

        if (prevDoc.TemplateRoot is null || nextDoc.TemplateRoot is null) return false;
        if (!string.Equals(prevDoc.ScriptCode, nextDoc.ScriptCode, StringComparison.Ordinal)) return false;
        if (prevDoc.Params.Count != nextDoc.Params.Count || prevDoc.Imports.Count != nextDoc.Imports.Count) return false;

        var patches = new List<(int[] Path, string? NewText, string[]? OldClasses, string[]? NewClasses)>();
        var stack = new List<int>(8);
        if (!DiffStaticElements(prevDoc.TemplateRoot, nextDoc.TemplateRoot, stack, patches))
        {
            return false;
        }

        if (patches.Count == 0)
        {
            return false;
        }

        var sw = Stopwatch.StartNew();
        using var scope = _scheduler.EnterScope();
        for (var i = 0; i < patches.Count; i++)
        {
            var patch = patches[i];
            var target = ResolveNodeByPath(_arena, _mountedRoot, patch.Path);
            if (target.IsNone || !_arena.IsAlive(target)) continue;

            if (patch.NewText is not null)
            {
                _arena.SetText(target, patch.NewText);
            }

            if (patch.OldClasses is not null || patch.NewClasses is not null)
            {
                if (patch.OldClasses is not null)
                {
                    for (var r = 0; r < patch.OldClasses.Length; r++)
                    {
                        _arena.ToggleClass(target, CssAtomRegistry.Intern(patch.OldClasses[r]), false);
                    }
                }
                if (patch.NewClasses is not null)
                {
                    for (var a = 0; a < patch.NewClasses.Length; a++)
                    {
                        _arena.ToggleClass(target, CssAtomRegistry.Intern(patch.NewClasses[a]), true);
                    }
                }
                StyleResolver.ResolveNode(_arena, target);
                _arena.MarkDirty(target, DirtyFlags.Layout | DirtyFlags.Paint);
            }
        }

        var styleChanged = !string.Equals(prevDoc.StyleRaw, nextDoc.StyleRaw, StringComparison.Ordinal);
        if (styleChanged)
        {
            TryHotPatchStyles(nextDoc);
        }

        sw.Stop();
        _activeMode = "hot-patched";
        _statusMessage = $"Hot-patched template ({patches.Count} node(s), {sw.Elapsed.TotalMilliseconds:0.0} ms, state preserved)";
        _diagnostics = ExtractParseDiagnostics(nextDoc);
        if (_liveComponent is not null)
        {
            _sourceMapper.IndexLiveComponentTree(_liveComponent, _filePath, nextDoc, ResolveChildComponentSource);
        }
        _pipeline?.RequestFrame();
        return true;
    }

    private static bool DiffStaticElements(
        WowTemplateElement prev,
        WowTemplateElement next,
        List<int> path,
        List<(int[] Path, string? NewText, string[]? OldClasses, string[]? NewClasses)> patches)
    {
        if (!string.Equals(prev.Tag, next.Tag, StringComparison.Ordinal) ||
            prev.IsCustomComponent ||
            next.IsCustomComponent ||
            prev.Children.Count != next.Children.Count ||
            prev.ChildNodes.Count != next.ChildNodes.Count)
        {
            return false;
        }

        // Reject if any control flow or dynamic attribute changed
        for (var i = 0; i < prev.ChildNodes.Count; i++)
        {
            if (prev.ChildNodes[i].Kind != next.ChildNodes[i].Kind) return false;
            if (prev.ChildNodes[i].Kind is WowTemplateNodeKind.If or WowTemplateNodeKind.For or WowTemplateNodeKind.Switch or WowTemplateNodeKind.Slot or WowTemplateNodeKind.Interpolation)
            {
                if (prev.ChildNodes[i] is WowTemplateInterpolationNode pi &&
                    next.ChildNodes[i] is WowTemplateInterpolationNode ni &&
                    !string.Equals(pi.Expression, ni.Expression, StringComparison.Ordinal))
                {
                    return false;
                }
                if (prev.ChildNodes[i].Kind != WowTemplateNodeKind.Interpolation)
                {
                    return false;
                }
            }
        }

        if (prev.AttributeNodes.Count != next.AttributeNodes.Count) return false;
        string[]? oldClasses = null;
        string[]? newClasses = null;
        for (var i = 0; i < prev.AttributeNodes.Count; i++)
        {
            var pa = prev.AttributeNodes[i];
            var na = next.AttributeNodes[i];
            if (!string.Equals(pa.Name, na.Name, StringComparison.Ordinal) || pa.Kind != na.Kind) return false;
            if (!string.Equals(pa.Value, na.Value, StringComparison.Ordinal))
            {
                if (string.Equals(pa.Name, "class", StringComparison.Ordinal) && pa.Kind == WowAttributeKind.Static)
                {
                    oldClasses = pa.Value.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
                    newClasses = na.Value.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
                }
                else
                {
                    return false;
                }
            }
        }

        string? newText = null;
        if (prev.Children.Count == 0 && !string.Equals(prev.TextContent, next.TextContent, StringComparison.Ordinal))
        {
            // Only patch pure literal text (no {expr} interpolations)
            if ((prev.TextContent?.Contains('{') ?? false) || (next.TextContent?.Contains('{') ?? false))
            {
                return false;
            }
            newText = next.TextContent ?? string.Empty;
        }

        if (newText is not null || oldClasses is not null || newClasses is not null)
        {
            patches.Add(([.. path], newText, oldClasses, newClasses));
        }

        for (var i = 0; i < prev.Children.Count; i++)
        {
            path.Add(i);
            if (!DiffStaticElements(prev.Children[i], next.Children[i], path, patches))
            {
                return false;
            }
            path.RemoveAt(path.Count - 1);
        }

        return true;
    }

    private static NodeId ResolveNodeByPath(NodeArena arena, NodeId root, int[] path)
    {
        var cur = root;
        for (var i = 0; i < path.Length; i++)
        {
            var idx = path[i];
            var child = arena.GetTopology(cur).FirstChild;
            for (var step = 0; step < idx && !child.IsNone; step++)
            {
                child = arena.GetTopology(child).NextSibling;
            }
            if (child.IsNone) return NodeId.None;
            cur = child;
        }
        return cur;
    }

    private void ReapplyTheme()
    {
        if (_scheduler is null || _arena is null || _hostRoot.IsNone) return;

        using var scope = _scheduler.EnterScope();
        if (_liveComponent is not null && _loadedBundle is not null)
        {
            PreviewAssemblyLoader.ApplyThemesToMountedTree(
                _loadedBundle,
                _arena,
                _hostRoot,
                _liveComponent,
                in _theme,
                _styleCache!);

            if (string.Equals(_activeMode, "hot-patched", StringComparison.Ordinal) && _lastDocument is not null)
            {
                TryHotPatchStyles(_lastDocument);
            }
        }
        else if (_lastDocument is not null)
        {
            MountStaticAst(_lastDocument, _diagnostics, _statusMessage);
        }
    }

    private PreviewFrameNotification RenderAndEmitFrame(bool emitNotification = true)
    {
        EnsurePipelineInitialized();

        var sw = Stopwatch.StartNew();
        using var scope = _scheduler!.EnterScope();

        var logicalW = Math.Clamp(_options.Width, 160, 3840);
        var logicalH = Math.Clamp(_options.Height, 120, 2160);
        var scale = Math.Clamp(_options.Scale, 0.5f, 3f);
        var physW = Math.Max(1, (int)MathF.Round(logicalW * scale));
        var physH = Math.Max(1, (int)MathF.Round(logicalH * scale));

        if (_backend!.SurfacePhysicalWidth != physW ||
            _backend.SurfacePhysicalHeight != physH ||
            MathF.Abs(_backend.SurfaceScaleFactor - scale) > 0.001f)
        {
            _backend.OnSurfaceChanged(physW, physH, scale);
        }

        ConfigureHostRootFraming(logicalW, logicalH);

        ref var rootVis = ref _arena!.GetVisualStyle(_hostRoot);
        rootVis.BackgroundRgba = _theme.Alias.ColorBgLayout.Packed;

        _pipeline!.ClearColorRgba = _theme.Alias.ColorBgLayout.Packed;
        _pipeline.OverlayPaintHook = _inspectHighlight?.Box is { } box ? dl => PaintInspectOverlay(dl, box) : null;
        _pipeline.RequestFrame();
        _pipeline.TickFrame(_hostRoot, logicalW, logicalH, scale);

        var pngBytes = _backend.EncodeSnapshotPngBytes() ?? Array.Empty<byte>();
        var base64 = Convert.ToBase64String(pngBytes);
        sw.Stop();

        var nodeCount = CountAliveNodes(_arena, _hostRoot, _nodeCountStack);
        var seq = ++_frameSequence;
        var scenarioInfos = _cachedScenarioInfos ??
            [new PreviewScenarioInfo("default", $"Default ({_lastDocument?.ComponentName ?? "Component"})", "default")];

        var cursor = _options.InspectEnabled ? "crosshair" : (_input?.Cursor ?? "default");
        _lastEmittedCursor = cursor;

        var notification = new PreviewFrameNotification(
            SessionId: _sessionId,
            FilePath: _filePath,
            FrameSequence: seq,
            Mode: _activeMode,
            StatusMessage: _statusMessage,
            PngBase64: base64,
            LogicalWidth: logicalW,
            LogicalHeight: logicalH,
            PhysicalWidth: physW,
            PhysicalHeight: physH,
            Scale: scale,
            RenderMs: Math.Round(sw.Elapsed.TotalMilliseconds, 2),
            NodeCount: nodeCount,
            ComponentName: _lastDocument?.ComponentName ?? Path.GetFileNameWithoutExtension(_filePath),
            Cursor: cursor,
            Theme: PreviewThemeHelper.NormalizeThemeName(_options.Theme),
            PrimaryColor: _options.PrimaryColor,
            Scenarios: scenarioInfos,
            ActiveScenarioId: _activeScenarioId,
            Diagnostics: _diagnostics,
            InspectHighlight: _inspectHighlight);

        LastFrame = notification;
        if (emitNotification)
        {
            _onFrame(notification);
        }
        return notification;
    }

    private static void PaintInspectOverlay(DisplayList dl, PreviewBoxModel box)
    {
        var rect = new LayoutRect(box.X, box.Y, Math.Max(1f, box.Width), Math.Max(1f, box.Height));
        dl.DrawRect(rect, new ColorRgba(22, 119, 255, 42).Packed);
        dl.DrawBorderRRect(rect, radius: 2f, strokeWidth: 1.5f, new ColorRgba(22, 119, 255, 235).Packed);
    }

    private void EnsurePipelineInitialized()
    {
        if (_arena is not null && _pipeline is not null && _backend is not null && _scheduler is not null)
        {
            return;
        }

        _scheduler = new ReactiveScheduler();
        _arena = new NodeArena(512);
        _styleCache = new StyleSheetCache();
        _backend = new SkiaWasmRenderBackend(sharedFontManager: _sharedFontManager);
        _layout = new FlexLayoutEngine { TextMeasurer = _backend.TextMeasurer };
        _pipeline = new RenderFramePipeline(_arena, _scheduler, _layout, _backend)
        {
            CaretBlinkEnabled = false
        };

        _hostRoot = _arena.CreateNode(ElementTag.Root, "PreviewHostRoot");
        _focus = new FocusManager(_arena);
        _overlays = PortalOverlayManager.Create(_arena, _hostRoot, _focus);
        _input = new PreviewInputRouter(_arena, _hostRoot, _layout, _pipeline, _focus, _overlays);
        _pipeline.StyleRecalcHook = () =>
        {
            if (_arena is not null && !_hostRoot.IsNone && _arena.IsAlive(_hostRoot))
            {
                StyleResolver.ResolveDirtyTree(_arena, _hostRoot);
                if (_activeExtendedLayoutSheets.Count > 0)
                {
                    PreviewExtendedLayoutEvaluator.ApplyTree(_arena, _hostRoot, _activeExtendedLayoutSheets);
                }
            }
        };
    }

    private void ConfigureHostRootFraming(int logicalW, int logicalH)
    {
        ref var rootSpec = ref _arena!.GetLayoutSpec(_hostRoot);
        rootSpec.IsFlexRow = false;
        rootSpec.HasExplicitWidth = true;
        rootSpec.HasExplicitHeight = true;
        rootSpec.Width = logicalW;
        rootSpec.Height = logicalH;

        // Detect standalone leaf/control components (e.g., <button>, <input>, <span>, <text>, <path>)
        // so they render centered at their natural intrinsic width instead of stretching 100% across the viewport.
        var isStandaloneControl = false;
        var isFullWidthControl = false;
        if (!_mountedRoot.IsNone && _arena.IsAlive(_mountedRoot))
        {
            var tag = _arena.GetTag(_mountedRoot);
            ref readonly var childSpec = ref _arena.GetLayoutSpec(_mountedRoot);
            var ext = LayoutStyleTable.GetStyle(_arena, _mountedRoot);
            if (tag is ElementTag.Button or ElementTag.Input or ElementTag.Span or ElementTag.Text or ElementTag.Path or ElementTag.Image)
            {
                var wantsFullWidth = childSpec.FlexGrow > 0f
                    || (ext.Width.IsPercent && ext.Width.Value >= 80f)
                    || (childSpec.HasExplicitWidth && childSpec.Width >= logicalW * 0.85f);
                if (wantsFullWidth)
                {
                    isFullWidthControl = true;
                }
                else
                {
                    isStandaloneControl = true;
                }
            }
            else if (tag == ElementTag.Div &&
                     childSpec.FlexGrow <= 0f &&
                     !childSpec.HasExplicitWidth &&
                     childSpec.HasExplicitHeight &&
                     childSpec.Height > 0f &&
                     childSpec.Height <= 56f)
            {
                // Single-line composite input/select/tag controls (e.g., AntSelect, AntInput, AntTag)
                isFullWidthControl = true;
            }
        }

        if (isStandaloneControl)
        {
            rootSpec.AlignItems = 2;      // Center horizontally so intrinsic control width is preserved
            rootSpec.JustifyContent = 1;  // Center vertically on the component stage
            rootSpec.Padding = EdgeInsets.All(24f);
        }
        else if (isFullWidthControl)
        {
            rootSpec.AlignItems = 0;      // Stretch block-width controls inside stage padding
            rootSpec.JustifyContent = 1;
            rootSpec.Padding = EdgeInsets.All(24f);
        }
        else
        {
            rootSpec.AlignItems = 0;
            rootSpec.JustifyContent = 0;
            rootSpec.Padding = EdgeInsets.Zero;
        }
    }

    private void ResetRuntimePipeline(bool disposeBundle)
    {
        if (_arena is not null && _scheduler is not null)
        {
            using var scope = _scheduler.EnterScope();
            if (_liveComponent is not null)
            {
                try
                {
                    _liveComponent.Unmount(_arena);
                    _liveComponent.Dispose();
                }
                catch
                {
                    // Ignore component teardown errors during preview reload.
                }
                _liveComponent = null;
            }

            for (var i = _mountedHybridComponents.Count - 1; i >= 0; i--)
            {
                try
                {
                    _mountedHybridComponents[i].Unmount(_arena);
                    _mountedHybridComponents[i].Dispose();
                }
                catch
                {
                    // Ignore hybrid child teardown errors during preview reload.
                }
            }
            _mountedHybridComponents.Clear();
        }
        else
        {
            _liveComponent = null;
            _mountedHybridComponents.Clear();
        }

        _activeExtendedLayoutSheets.Clear();
        _mountedRoot = NodeId.None;
        _lastGlobalHotSheet = null;
        _inspectHighlight = null;
        _lastInspectNodeId = 0;
        _lastEmittedCursor = "default";

        _backend?.Dispose();
        _backend = null;
        _pipeline = null;
        _input = null;
        _overlays = null;
        _focus = null;
        _layout = null;
        _arena = null;
        _scheduler = null;
        _styleCache = null;
        _hostRoot = NodeId.None;

        if (disposeBundle && _loadedBundle is not null)
        {
            _loadedBundle.Dispose();
            _loadedBundle = null;
        }

        EnsurePipelineInitialized();
    }

    private (string? FilePath, WowUiDocument? Document) ResolveChildComponentSource(Type componentType)
    {
        var typeKey = componentType.FullName ?? componentType.Name;
        if (_childDocCache.TryGetValue(typeKey, out var cached))
        {
            return cached;
        }

        var searchRoot = _projectInfo?.ProjectDirectory ?? _workspaceRoot ?? Path.GetDirectoryName(_filePath);
        if (string.IsNullOrEmpty(searchRoot) || !Directory.Exists(searchRoot))
        {
            return (null, null);
        }

        try
        {
            var candidateName = componentType.Name + ".wowui";
            var found = Directory.GetFiles(searchRoot, candidateName, SearchOption.AllDirectories).FirstOrDefault();
            if (!string.IsNullOrEmpty(found) && _resolver.TryGetFileText(OverlayExternalFileResolver.NormalizeKey(found), out var src))
            {
                var parsed = WowUiParser.Parse(found, src, _resolver);
                _childDocCache[typeKey] = (found, parsed);
                return (found, parsed);
            }
        }
        catch
        {
            // Ignore search failures.
        }

        return (null, null);
    }

    private PreviewDiagnostic[] ExtractParseDiagnostics(WowUiDocument doc)
    {
        if (doc.Diagnostics.Count == 0) return Array.Empty<PreviewDiagnostic>();
        var list = new PreviewDiagnostic[doc.Diagnostics.Count];
        for (var i = 0; i < doc.Diagnostics.Count; i++)
        {
            var d = doc.Diagnostics[i];
            list[i] = new PreviewDiagnostic(
                d.Code,
                d.Message,
                d.Severity switch
                {
                    WowDiagnosticSeverity.Error => "error",
                    WowDiagnosticSeverity.Warning => "warning",
                    _ => "info"
                },
                string.IsNullOrEmpty(d.FilePath) ? _filePath : d.FilePath,
                Math.Max(1, d.Line),
                Math.Max(1, d.Column));
        }
        return list;
    }

    private static int CountAliveNodes(NodeArena arena, NodeId root, Stack<NodeId> stack)
    {
        if (root.IsNone || !arena.IsAlive(root)) return 0;
        var count = 0;
        stack.Clear();
        stack.Push(root);
        while (stack.Count > 0)
        {
            var n = stack.Pop();
            if (!arena.IsAlive(n)) continue;
            count++;
            var c = arena.GetTopology(n).FirstChild;
            while (!c.IsNone)
            {
                stack.Push(c);
                c = arena.GetTopology(c).NextSibling;
            }
        }
        return count;
    }

    private static PreviewOptions SanitizeOptions(PreviewOptions opts)
    {
        return new PreviewOptions(
            Theme: PreviewThemeHelper.NormalizeThemeName(opts.Theme),
            PrimaryColor: string.IsNullOrWhiteSpace(opts.PrimaryColor) ? null : opts.PrimaryColor.Trim(),
            Width: opts.Width > 0 ? Math.Clamp(opts.Width, 160, 3840) : 960,
            Height: opts.Height > 0 ? Math.Clamp(opts.Height, 120, 2160) : 640,
            Scale: opts.Scale > 0f ? Math.Clamp(opts.Scale, 0.5f, 3f) : 1f,
            ScenarioId: string.IsNullOrWhiteSpace(opts.ScenarioId) ? null : opts.ScenarioId.Trim(),
            InspectEnabled: opts.InspectEnabled,
            Mode: string.IsNullOrWhiteSpace(opts.Mode) ? "auto" : opts.Mode.Trim().ToLowerInvariant());
    }

    private void CancelPendingBuild()
    {
        var prev = Interlocked.Exchange(ref _buildCts, null);
        if (prev is not null)
        {
            try { prev.Cancel(); } catch { }
            prev.Dispose();
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        CancelPendingBuild();

        if (_arena is not null && _scheduler is not null)
        {
            using var scope = _scheduler.EnterScope();
            if (_liveComponent is not null)
            {
                try
                {
                    _liveComponent.Unmount(_arena);
                    _liveComponent.Dispose();
                }
                catch { }
                _liveComponent = null;
            }
            for (var i = _mountedHybridComponents.Count - 1; i >= 0; i--)
            {
                try
                {
                    _mountedHybridComponents[i].Unmount(_arena);
                    _mountedHybridComponents[i].Dispose();
                }
                catch { }
            }
            _mountedHybridComponents.Clear();
        }
        _activeExtendedLayoutSheets.Clear();

        _backend?.Dispose();
        _backend = null;
        _loadedBundle?.Dispose();
        _loadedBundle = null;
    }
}
