using System.Diagnostics;
using WowUI.Layout;
using WowUI.Rendering.Abstractions;

namespace WowUI.Rendering.Gpu;

/// <summary>Measured <c>WowUI.Gpu</c> startup phase timings (all durations are milliseconds).</summary>
public readonly record struct GpuStartupTimings(
    double DeviceCreateMs,
    double TextEngineCreateMs,
    double SurfaceSetupMs,
    double FontFileReadMs,
    double FontRegisterMs,
    long FontBytesLoaded,
    int FontsLoaded)
{
    /// <summary>Total font loading time reported by the typography engine.</summary>
    public double TotalFontLoadMs => FontFileReadMs + FontRegisterMs;

    /// <summary>Total measured backend initialization time, including device creation, typography, and initial surface setup.</summary>
    public double TotalAttachMs => DeviceCreateMs + TextEngineCreateMs + SurfaceSetupMs;
}

/// <summary>
/// Cross-platform <c>1x</c> analytical SDF hardware GPU rendering backend (<c>WowUI.Gpu</c>).
/// Combines Direct3D 11 + DirectWrite on Windows, Metal + CoreText on macOS/iOS, and Vulkan 1x / GLES + TrueType
/// on Linux/Android with zero MSAA offscreen surfaces, dynamic R8/RGBA8 shelf atlases, exact 256-level analytical
/// SVG path coverage, and full <see cref="RenderExecutionMode.DualThreadPipelined"/> support.
/// </summary>
public sealed class GpuRenderBackend : IRenderBackend, IRichTextMeasurer, ITextCaretMeasurer
{
    private readonly Lock _lifecycleLock = new();
    private readonly Lock _surfaceStateLock = new();
    private readonly Lock _typographyLock = new();
    private readonly Lock _captureLock = new();
    private readonly Lock _statsLock = new();

    private readonly GpuShelfAtlas _atlas;
    private readonly GpuTextureCache _textureCache;
    private readonly GpuBatchCompiler _batchCompiler;
    private readonly GpuTextMeasurerAdapter _textMeasurer;
    private readonly DisplayList _captureFallbackSnapshot = new();
    private readonly Dictionary<string, int> _headlessParagraphCache = [with(StringComparer.Ordinal)];
    private readonly Dictionary<uint, uint> _headlessLayerVersions = [];

    private readonly FontRegistryOptions? _fontOptions;
    private IGpuDeviceBackend _device;
    private IGpuTextEngine _textEngine;
    private bool _textEngineIsHeadless;
    private IGpuDeviceBackend? _lastAtlasSyncedDevice;
    private uint _lastSyncedDeviceGeneration;
    private GpuRasterThread? _rasterThread;
    private int _modeSwitchCount;
    private int _maxObservedQueueDepthHistory;
    private long _backpressureWaitCountHistory;
    private int _hasLiveContext;
    private int _hasAttachedSurface;
    private nint _registeredWin32CaptureHwnd;
    private bool _preferUncappedPresentMode;
    private bool _isSurfaceMinimized;
    private int _surfacePhysicalWidth;
    private int _surfacePhysicalHeight;
    private int _isLiveResizing;
    private int _surfaceDetachCount;
    private int _surfaceReattachCount;

    private int _captureNextFramePending;
    private bool _hasCapturedFrameResult;
    private FrameCaptureResult _capturedFrameResult;
    private bool _hasCaptureFallbackSnapshot;
    private float _lastPresentedScaleFactor = 1f;
    private int _lastPresentedPhysWidth;
    private int _lastPresentedPhysHeight;

    private int _submittedFrames;
    private int _completedFrames;
    private int _gpuPresentedFrames;
    private int _lastCommandCount;
    private int _lastSubmitThreadId;
    private int _lastRasterThreadId;
    private long _lastRasterMsBits;
    private long _headlessDisplayListHits;
    private long _headlessDisplayListMisses;
    private RawGpuCacheStats _rawPublishedStats;
    private GpuCacheStats? _publishedStats;
    private string? _cachedBackendName;
    private string? _cachedBackendApiName;
    private bool _cachedBackendIsLive;
    private RenderExecutionMode _cachedBackendExecMode;
    private GpuStartupTimings _startupTimings;
    private int _disposedFlag;

    /// <summary>Creates an unattached (headless) <see cref="GpuRenderBackend"/> ready for unit tests or subsequent <see cref="AttachSurface"/>.</summary>
    public GpuRenderBackend(
        RenderExecutionMode executionMode = RenderExecutionMode.DualThreadPipelined,
        FontRegistryOptions? fontOptions = null,
        long maxTextureCacheBytes = GpuTextureCache.DefaultMaxBytes,
        bool trimCachesOnMinimize = true,
        bool preferUncappedPresentMode = false)
        : this(
            NativeRenderSurface.CreateHeadless(),
            new RenderBackendCreationOptions(
                ExecutionMode: executionMode,
                Fonts: fontOptions,
                MaxTextureCacheBytes: maxTextureCacheBytes,
                TrimCachesOnMinimize: trimCachesOnMinimize,
                PreferUncappedPresentMode: preferUncappedPresentMode))
    {
    }

    /// <summary>Creates a <see cref="GpuRenderBackend"/> attached to <paramref name="surface"/>.</summary>
    public GpuRenderBackend(in NativeRenderSurface surface, in RenderBackendCreationOptions options)
    {
        ExecutionMode = options.ExecutionMode;
        _fontOptions = options.Fonts;
        _preferUncappedPresentMode = options.PreferUncappedPresentMode;
        TrimCachesOnMinimize = options.TrimCachesOnMinimize;

        var resolvedBudget = options.MaxTextureCacheBytes < 0L
            ? GpuTextureCache.DefaultMaxBytes
            : options.MaxTextureCacheBytes;

        _atlas = new GpuShelfAtlas();
        _textureCache = new GpuTextureCache(resolvedBudget);
        _batchCompiler = new GpuBatchCompiler(_atlas, _textureCache, _typographyLock);
        _textMeasurer = new GpuTextMeasurerAdapter(this);

        var hasLiveSystemTypography = surface.SystemTypographyBridge is { SupportsSystemTypography: true };
        var isHeadless = surface.Kind == NativeRenderSurfaceKind.Headless && !hasLiveSystemTypography;
        var deviceStart = Stopwatch.GetTimestamp();
        _device = GpuPlatformFactory.CreateDevice(in surface, _preferUncappedPresentMode);
        var deviceCreated = Stopwatch.GetTimestamp();
        var textEngineStart = deviceCreated;
        _textEngine = GpuPlatformFactory.CreateTextEngine(_fontOptions, isHeadless, in surface);
        var textEngineCreated = Stopwatch.GetTimestamp();
        _textEngineIsHeadless = isHeadless;

        var surfaceSetupStart = textEngineCreated;
        ApplyInitialSurfaceMetadata(in surface);
        var surfaceSetupCompleted = Stopwatch.GetTimestamp();
        if (surface.Kind != NativeRenderSurfaceKind.Headless && _device.IsLiveHardware)
        {
            var fontMetrics = _textEngine.GetFontMetrics();
            _startupTimings = new GpuStartupTimings(
                DeviceCreateMs: ElapsedMs(deviceStart, deviceCreated),
                TextEngineCreateMs: ElapsedMs(textEngineStart, textEngineCreated),
                SurfaceSetupMs: ElapsedMs(surfaceSetupStart, surfaceSetupCompleted),
                FontFileReadMs: fontMetrics.StartupReadMs,
                FontRegisterMs: fontMetrics.StartupRegisterMs,
                FontBytesLoaded: fontMetrics.StartupBytesLoaded,
                FontsLoaded: fontMetrics.StartupFontsLoaded);
        }

        if (ExecutionMode == RenderExecutionMode.DualThreadPipelined)
        {
            _rasterThread = new GpuRasterThread(ExecuteFrameCore);
        }

        PublishCacheStats();
    }

    /// <summary>Internal constructor for deterministic unit tests supplying explicit device and text engine mocks.</summary>
    internal GpuRenderBackend(
        IGpuDeviceBackend device,
        IGpuTextEngine textEngine,
        in NativeRenderSurface surface,
        RenderExecutionMode executionMode = RenderExecutionMode.SingleThreaded,
        long maxTextureCacheBytes = GpuTextureCache.DefaultMaxBytes,
        bool trimCachesOnMinimize = true)
    {
        ArgumentNullException.ThrowIfNull(device);
        ArgumentNullException.ThrowIfNull(textEngine);

        ExecutionMode = executionMode;
        _fontOptions = textEngine.FontOptions;
        TrimCachesOnMinimize = trimCachesOnMinimize;

        _atlas = new GpuShelfAtlas();
        _textureCache = new GpuTextureCache(maxTextureCacheBytes);
        _batchCompiler = new GpuBatchCompiler(_atlas, _textureCache, _typographyLock);
        _textMeasurer = new GpuTextMeasurerAdapter(this);

        _device = device;
        _textEngine = textEngine;
        _textEngineIsHeadless = !device.IsLiveHardware;

        ApplyInitialSurfaceMetadata(in surface);

        if (ExecutionMode == RenderExecutionMode.DualThreadPipelined)
        {
            _rasterThread = new GpuRasterThread(ExecuteFrameCore);
        }

        PublishCacheStats();
    }

    /// <inheritdoc />
    public string BackendName
    {
        get
        {
            var api = _device.ApiName;
            var live = IsNativeGpuActive;
            var mode = ExecutionMode;
            if (_cachedBackendName is { } cached
                && ReferenceEquals(_cachedBackendApiName, api)
                && _cachedBackendIsLive == live
                && _cachedBackendExecMode == mode)
            {
                return cached;
            }

            var built = live
                ? $"WowUI.Gpu ({api} Live GPU, {(mode == RenderExecutionMode.DualThreadPipelined ? "DualThread" : "SingleThread")})"
                : $"WowUI.Gpu ({api} Headless, {(mode == RenderExecutionMode.DualThreadPipelined ? "DualThread" : "SingleThread")})";
            _cachedBackendApiName = api;
            _cachedBackendIsLive = live;
            _cachedBackendExecMode = mode;
            _cachedBackendName = built;
            return built;
        }
    }

    /// <inheritdoc />
    public RenderExecutionMode ExecutionMode { get; private set; }

    /// <summary>Measured startup phases from the most recent backend construction (zero for the explicit mock constructor).</summary>
    public GpuStartupTimings StartupTimings => _startupTimings;

    /// <inheritdoc />
    public ITextMeasurer TextMeasurer => _textMeasurer;

    /// <inheritdoc />
    public IRichTextMeasurer RichTextMeasurer => this;

    /// <inheritdoc />
    public ITextCaretMeasurer CaretMeasurer => this;

    /// <summary>Active font registration and fallback configuration.</summary>
    public FontRegistryOptions FontOptions
    {
        get { lock (_typographyLock) { return _textEngine.FontOptions; } }
    }

    public string ActiveApiName => _device.ApiName;
    public string ActivePlatformLabel => _device.PlatformLabel;
    public NativeRenderSurfaceKind ActiveSurfaceKind { get; private set; }
    public bool IsContextAlive => Volatile.Read(ref _hasLiveContext) != 0;
    public bool HasAttachedSurface => Volatile.Read(ref _hasAttachedSurface) != 0;

    /// <inheritdoc />
    public bool IsNativeGpuActive => IsContextAlive && HasAttachedSurface && _device.IsLiveHardware;

    public bool IsDisposed => Volatile.Read(ref _disposedFlag) != 0;
    public bool IsDualThreadActive => Volatile.Read(ref _rasterThread) is { IsAlive: true };
    public int RasterThreadId => Volatile.Read(ref _rasterThread)?.ThreadId ?? 0;
    public int LastSubmitThreadId => Volatile.Read(ref _lastSubmitThreadId);
    public int LastRasterThreadId => Volatile.Read(ref _lastRasterThreadId);
    public double LastRasterMs => BitConverter.Int64BitsToDouble(Volatile.Read(ref _lastRasterMsBits));
    public int ModeSwitchCount => Volatile.Read(ref _modeSwitchCount);
    public int MaxObservedQueueDepth => Math.Max(_maxObservedQueueDepthHistory, Volatile.Read(ref _rasterThread)?.MaxObservedQueueDepth ?? 0);
    public long BackpressureWaitCount => _backpressureWaitCountHistory + (Volatile.Read(ref _rasterThread)?.BackpressureWaitCount ?? 0);

    public bool IsSurfaceMinimized => Volatile.Read(ref _isSurfaceMinimized);
    public int SurfacePhysicalWidth => Volatile.Read(ref _surfacePhysicalWidth);
    public int SurfacePhysicalHeight => Volatile.Read(ref _surfacePhysicalHeight);
    public int BackingPhysicalWidth { get => Volatile.Read(ref field); private set; }
    public int BackingPhysicalHeight { get => Volatile.Read(ref field); private set; }
    public float SurfaceScaleFactor { get => Volatile.Read(ref field); private set; } = 1f;
    public int SurfaceDetachCount => Volatile.Read(ref _surfaceDetachCount);
    public int SurfaceReattachCount => Volatile.Read(ref _surfaceReattachCount);

    public bool IsLiveResizing
    {
        get => Volatile.Read(ref _isLiveResizing) != 0;
        set => Volatile.Write(ref _isLiveResizing, value ? 1 : 0);
    }

    /// <inheritdoc />
    public int SubmittedFrames => Volatile.Read(ref _submittedFrames);

    /// <inheritdoc />
    public int CompletedFrames => Volatile.Read(ref _completedFrames);

    /// <inheritdoc />
    public int GpuPresentedFrames => Volatile.Read(ref _gpuPresentedFrames);

    public int LastCommandCount => Volatile.Read(ref _lastCommandCount);

    /// <inheritdoc />
    public bool TrimCachesOnMinimize { get; set; } = true;

    /// <inheritdoc />
    public long MaxTextureCacheBytes => GetCacheStats().TextureCacheMaxBytes;

    /// <inheritdoc />
    public bool SupportsSurfaceCapture => !IsDisposed && IsNativeGpuActive && _device.SupportsFrameCapture;

    public int RegisteredFontCount
    {
        get { lock (_typographyLock) { return _textEngine.RegisteredFontCount; } }
    }

    public int DeferredFontCount
    {
        get { lock (_typographyLock) { return _textEngine.DeferredFontCount; } }
    }

    public bool IsCjkFontLoaded
    {
        get { lock (_typographyLock) { return _textEngine.IsCjkLoaded; } }
    }

    public bool IsEmojiFontLoaded
    {
        get { lock (_typographyLock) { return _textEngine.IsEmojiLoaded; } }
    }

    public IReadOnlyList<string> RegisteredFontFamilies
    {
        get { lock (_typographyLock) { return _textEngine.GetRegisteredFamilies(); } }
    }

    /// <summary>Optional diagnostic event raised on the frame-executing thread right before batch compilation.</summary>
    public event Action<DisplayList>? RasterFrameExecuting;

    /// <inheritdoc />
    public bool RegisterFontBytes(
        string familyAlias,
        ReadOnlySpan<byte> fontBytes,
        int weight = 400,
        TextFontStyle style = TextFontStyle.Normal,
        FontScriptCoverage coverage = FontScriptCoverage.All)
    {
        if (IsDisposed || string.IsNullOrWhiteSpace(familyAlias) || fontBytes.IsEmpty)
        {
            return false;
        }

        if (TrueTypeFontParser.GetCollectionFaceCount(fontBytes) <= 0)
        {
            return false;
        }

        return RegisterFont(new FontRegistration(
            FamilyAlias: familyAlias,
            FilePath: null,
            FontData: fontBytes.ToArray(),
            LazyLoad: false,
            ScriptCoverage: coverage,
            Weight: weight,
            Style: style));
    }

    /// <inheritdoc />
    public void InvalidateTextCaches()
    {
        if (IsDisposed) return;
        lock (_typographyLock)
        {
            _textEngine.TrimCaches();
        }
        InvalidateTextAndGlyphCachesSafe();
    }

    /// <summary>Registers a custom font face and invalidates cached layer glyph snapshots when loaded eagerly.</summary>
    public bool RegisterFont(FontRegistration registration)
    {
        ObjectDisposedException.ThrowIf(IsDisposed, this);
        bool ok;
        lock (_typographyLock)
        {
            ok = _textEngine.RegisterFont(registration);
        }
        if (ok && !registration.LazyLoad)
        {
            InvalidateTextAndGlyphCachesSafe();
        }
        return ok;
    }

    /// <summary>Triggers immediate on-demand registration of deferred CJK fonts.</summary>
    public bool EnsureCjkFontsLoaded()
    {
        ObjectDisposedException.ThrowIf(IsDisposed, this);
        bool changed;
        bool loaded;
        lock (_typographyLock)
        {
            var before = _textEngine.IsCjkLoaded;
            loaded = _textEngine.EnsureCjkFontsLoaded();
            changed = !before && loaded;
        }
        if (changed)
        {
            InvalidateTextAndGlyphCachesSafe();
        }
        return loaded;
    }

    /// <summary>Triggers immediate on-demand registration of deferred color emoji fonts.</summary>
    public bool EnsureEmojiFontsLoaded()
    {
        ObjectDisposedException.ThrowIf(IsDisposed, this);
        bool changed;
        bool loaded;
        lock (_typographyLock)
        {
            var before = _textEngine.IsEmojiLoaded;
            loaded = _textEngine.EnsureEmojiFontsLoaded();
            changed = !before && loaded;
        }
        if (changed)
        {
            InvalidateTextAndGlyphCachesSafe();
        }
        return loaded;
    }

    /// <summary>Returns a snapshot of startup and lazy on-demand font registration metrics.</summary>
    public FontRegistryMetrics GetFontRegistryMetrics()
    {
        lock (_typographyLock)
        {
            return _textEngine.GetFontMetrics();
        }
    }

    /// <summary>Attaches or reattaches a native OS window/drawable surface onto this backend.</summary>
    public void AttachSurface(in NativeRenderSurface surface)
    {
        ThrowIfOnRasterThread(nameof(AttachSurface));
        ObjectDisposedException.ThrowIf(IsDisposed, this);

        var captured = surface;
        lock (_lifecycleLock)
        {
            ObjectDisposedException.ThrowIf(IsDisposed, this);
            if (_rasterThread is { } raster)
            {
                raster.InvokeBarrier(() => AttachSurfaceCore(in captured));
            }
            else
            {
                AttachSurfaceCore(in captured);
            }
        }
    }

    private void AttachSurfaceCore(in NativeRenderSurface surface)
    {
        UnregisterWin32CaptureCore();

        var isNewHeadless = surface.Kind == NativeRenderSurfaceKind.Headless
            && surface.SystemTypographyBridge is not { SupportsSystemTypography: true };
        if (_device.HasLiveDeviceContext && surface.Kind != NativeRenderSurfaceKind.Headless && ActiveSurfaceKind == surface.Kind)
        {
            // Fast surface reattachment preserving live GPU device, textures, fonts, and cached atlases.
            var genBefore = _device.DeviceGeneration;
            _device.AttachOrReattachSurface(in surface);
            if (_device.IsLiveHardware)
            {
                if (_device.DeviceGeneration != genBefore)
                {
                    _batchCompiler.ReleaseTransientTextures(device: null);
                    _batchCompiler.InvalidateLayerInstanceSnapshots();
                    _textureCache.Clear(device: null);
                    _atlas.MarkAllDirtyForDeviceSync();
                    _lastAtlasSyncedDevice = null;
                    _lastSyncedDeviceGeneration = _device.DeviceGeneration;
                }

                ApplySurfaceDimensionsCore(in surface);
                ActiveSurfaceKind = surface.Kind;
                Volatile.Write(ref _hasLiveContext, 1);
                Volatile.Write(ref _hasAttachedSurface, 1);
                RegisterWin32CaptureIfApplicableCore(in surface);
                Interlocked.Increment(ref _surfaceReattachCount);
                PublishCacheStats();
                return;
            }
        }

        // Transitioning from Headless -> Live GPU (or switching surface family): rebuild device cleanly.
        _batchCompiler.ReleaseTransientTextures(_device);
        _textureCache.Clear(_device);
        _device.Dispose();
        _lastAtlasSyncedDevice = null;

        var previousKind = ActiveSurfaceKind;
        var deviceStart = Stopwatch.GetTimestamp();
        _device = GpuPlatformFactory.CreateDevice(in surface, _preferUncappedPresentMode);
        var deviceCreated = Stopwatch.GetTimestamp();

        var switchedWebGl2Family = (previousKind == NativeRenderSurfaceKind.WebGl2) != (surface.Kind == NativeRenderSurfaceKind.WebGl2);
        var textEngineStart = deviceCreated;
        var textEngineCreated = textEngineStart;
        if (_textEngineIsHeadless != isNewHeadless || switchedWebGl2Family)
        {
            lock (_typographyLock)
            {
                _textEngine.Dispose();
                _textEngine = GpuPlatformFactory.CreateTextEngine(_fontOptions, isNewHeadless, in surface);
                _textEngineIsHeadless = isNewHeadless;
                textEngineCreated = Stopwatch.GetTimestamp();
            }
            _atlas.Clear(releaseBuffers: false);
            _batchCompiler.InvalidateLayerInstanceSnapshots();
        }
        else
        {
            _atlas.MarkAllDirtyForDeviceSync();
        }

        var surfaceSetupStart = textEngineCreated;
        ApplyInitialSurfaceMetadata(in surface);
        var surfaceSetupCompleted = Stopwatch.GetTimestamp();
        if (surface.Kind != NativeRenderSurfaceKind.Headless && _device.IsLiveHardware)
        {
            Interlocked.Increment(ref _surfaceReattachCount);
            var fontMetrics = _textEngine.GetFontMetrics();
            _startupTimings = new GpuStartupTimings(
                DeviceCreateMs: ElapsedMs(deviceStart, deviceCreated),
                TextEngineCreateMs: ElapsedMs(textEngineStart, textEngineCreated),
                SurfaceSetupMs: ElapsedMs(surfaceSetupStart, surfaceSetupCompleted),
                FontFileReadMs: fontMetrics.StartupReadMs,
                FontRegisterMs: fontMetrics.StartupRegisterMs,
                FontBytesLoaded: fontMetrics.StartupBytesLoaded,
                FontsLoaded: fontMetrics.StartupFontsLoaded);
        }
        PublishCacheStats();
    }

    /// <inheritdoc />
    public void DetachSurfaceKeepContext()
    {
        ThrowIfOnRasterThread(nameof(DetachSurfaceKeepContext));
        if (IsDisposed) return;

        lock (_lifecycleLock)
        {
            if (IsDisposed) return;
            if (_rasterThread is { } raster)
            {
                raster.InvokeBarrier(DetachSurfaceKeepContextCore);
            }
            else
            {
                DetachSurfaceKeepContextCore();
            }
        }
    }

    private void DetachSurfaceKeepContextCore()
    {
        if (IsDisposed || !HasAttachedSurface) return;

        UnregisterWin32CaptureCore();
        _hasCaptureFallbackSnapshot = false;
        _captureFallbackSnapshot.Clear();
        _device.DetachSurface();
        Volatile.Write(ref _hasAttachedSurface, 0);
        Interlocked.Increment(ref _surfaceDetachCount);
        PublishCacheStats();
    }

    /// <inheritdoc />
    public void OnSurfaceChanged(int physicalWidth, int physicalHeight, float scaleFactor = 1f)
        => OnSurfaceChanged(physicalWidth, physicalHeight, scaleFactor, backingPhysicalWidth: 0, backingPhysicalHeight: 0);

    /// <inheritdoc />
    public void OnSurfaceChanged(
        int physicalWidth,
        int physicalHeight,
        float scaleFactor,
        int backingPhysicalWidth,
        int backingPhysicalHeight)
    {
        ThrowIfOnRasterThread(nameof(OnSurfaceChanged));
        if (IsDisposed) return;

        lock (_lifecycleLock)
        {
            if (IsDisposed) return;
            if (_rasterThread is { } raster)
            {
                raster.InvokeBarrier(() => OnSurfaceChangedCore(physicalWidth, physicalHeight, scaleFactor, backingPhysicalWidth, backingPhysicalHeight));
            }
            else
            {
                OnSurfaceChangedCore(physicalWidth, physicalHeight, scaleFactor, backingPhysicalWidth, backingPhysicalHeight);
            }
        }
    }

    private void OnSurfaceChangedCore(
        int physicalWidth,
        int physicalHeight,
        float scaleFactor,
        int backingPhysicalWidth,
        int backingPhysicalHeight)
    {
        var clampedScale = MathF.Max(0.5f, scaleFactor);
        if (physicalWidth <= 0 || physicalHeight <= 0)
        {
            lock (_surfaceStateLock)
            {
                SurfaceScaleFactor = clampedScale;
                _isSurfaceMinimized = true;
                _surfacePhysicalWidth = 0;
                _surfacePhysicalHeight = 0;
                BackingPhysicalWidth = 0;
                BackingPhysicalHeight = 0;
            }

            _device.OnSurfaceChanged(0, 0, clampedScale, 0, 0);

            if (TrimCachesOnMinimize)
            {
                TrimMemoryCore(clearDisplayListCaches: true, clearTextures: false);
                Volatile.Read(ref _rasterThread)?.TrimSnapshotPool();
            }
            return;
        }

        var hasExplicitBacking = backingPhysicalWidth > 0 && backingPhysicalHeight > 0;
        lock (_surfaceStateLock)
        {
            SurfaceScaleFactor = clampedScale;
            _isSurfaceMinimized = false;
            _surfacePhysicalWidth = physicalWidth;
            _surfacePhysicalHeight = physicalHeight;
            BackingPhysicalWidth = hasExplicitBacking ? backingPhysicalWidth : 0;
            BackingPhysicalHeight = hasExplicitBacking ? backingPhysicalHeight : 0;
        }

        _device.OnSurfaceChanged(physicalWidth, physicalHeight, clampedScale, backingPhysicalWidth, backingPhysicalHeight);
    }

    /// <inheritdoc />
    public void SetPreferUncappedPresentMode(bool preferUncapped)
    {
        ThrowIfOnRasterThread(nameof(SetPreferUncappedPresentMode));
        if (IsDisposed) return;

        lock (_lifecycleLock)
        {
            if (IsDisposed) return;
            _preferUncappedPresentMode = preferUncapped;
            if (_rasterThread is { } raster)
            {
                raster.InvokeBarrier(() => _device.SetPreferUncappedPresent(preferUncapped));
            }
            else
            {
                _device.SetPreferUncappedPresent(preferUncapped);
            }
        }
    }

    /// <inheritdoc />
    public void SetMaxTextureCacheBytes(long maxBytes)
    {
        ThrowIfOnRasterThread(nameof(SetMaxTextureCacheBytes));
        ObjectDisposedException.ThrowIf(IsDisposed, this);

        lock (_lifecycleLock)
        {
            ObjectDisposedException.ThrowIf(IsDisposed, this);
            if (_rasterThread is { } raster)
            {
                raster.InvokeBarrier(() =>
                {
                    _textureCache.SetMaxBytes(_device, maxBytes);
                    PublishCacheStats();
                });
            }
            else
            {
                _textureCache.SetMaxBytes(_device, maxBytes);
                PublishCacheStats();
            }
        }
    }

    /// <summary>Explicitly removes and releases a cached GPU texture by <paramref name="key"/>.</summary>
    public void EvictTexture(ImageKey key)
    {
        ThrowIfOnRasterThread(nameof(EvictTexture));
        if (IsDisposed || key.IsNone) return;

        lock (_lifecycleLock)
        {
            if (IsDisposed) return;
            if (_rasterThread is { } raster)
            {
                raster.InvokeBarrier(() =>
                {
                    _textureCache.Remove(_device, key);
                    PublishCacheStats();
                });
            }
            else
            {
                _textureCache.Remove(_device, key);
                PublishCacheStats();
            }
        }
    }

    /// <summary>Dynamically switches between <see cref="RenderExecutionMode.SingleThreaded"/> and <see cref="RenderExecutionMode.DualThreadPipelined"/>.</summary>
    public void SetExecutionMode(RenderExecutionMode mode)
    {
        ThrowIfOnRasterThread(nameof(SetExecutionMode));
        ObjectDisposedException.ThrowIf(IsDisposed, this);

        lock (_lifecycleLock)
        {
            ObjectDisposedException.ThrowIf(IsDisposed, this);
            if (ExecutionMode == mode) return;

            if (mode == RenderExecutionMode.SingleThreaded)
            {
                if (_rasterThread is { } existing)
                {
                    existing.Flush();
                    _maxObservedQueueDepthHistory = Math.Max(_maxObservedQueueDepthHistory, existing.MaxObservedQueueDepth);
                    _backpressureWaitCountHistory += existing.BackpressureWaitCount;
                    existing.Dispose();
                    Volatile.Write(ref _rasterThread, null);
                }
                ExecutionMode = RenderExecutionMode.SingleThreaded;
            }
            else
            {
                var next = new GpuRasterThread(ExecuteFrameCore);
                Volatile.Write(ref _rasterThread, next);
                ExecutionMode = RenderExecutionMode.DualThreadPipelined;
            }

            Interlocked.Increment(ref _modeSwitchCount);
            PublishCacheStats();
        }
    }

    /// <inheritdoc />
    public void Flush()
    {
        if (IsDisposed) return;
        Volatile.Read(ref _rasterThread)?.Flush();
    }

    /// <inheritdoc />
    public void TrimMemory(bool clearDisplayListCaches = false, bool clearTextures = false)
    {
        ThrowIfOnRasterThread(nameof(TrimMemory));
        if (IsDisposed) return;

        lock (_lifecycleLock)
        {
            if (IsDisposed) return;
            if (_rasterThread is { } raster)
            {
                raster.InvokeBarrier(() => TrimMemoryCore(clearDisplayListCaches, clearTextures));
                if (clearDisplayListCaches)
                {
                    raster.TrimSnapshotPool();
                }
            }
            else
            {
                TrimMemoryCore(clearDisplayListCaches, clearTextures);
            }
        }
    }

    private void TrimMemoryCore(bool clearDisplayListCaches, bool clearTextures)
    {
        lock (_typographyLock)
        {
            _textEngine.TrimCaches();
        }

        if (clearDisplayListCaches)
        {
            _batchCompiler.ClearCaches(trimScratchArrays: true);
            _atlas.Clear(releaseBuffers: true);
            _lastAtlasSyncedDevice = null;
            _hasCaptureFallbackSnapshot = false;
            _captureFallbackSnapshot.Clear();
            _captureFallbackSnapshot.TrimExcess();
            _headlessParagraphCache.Clear();
            _headlessLayerVersions.Clear();
        }
        else
        {
            _batchCompiler.InvalidateLayerInstanceSnapshots();
        }

        if (clearTextures)
        {
            _textureCache.Clear(_device);
        }

        _device.TrimMemory();
        PublishCacheStats();
    }

    /// <inheritdoc />
    public void RequestNextFrameCapture()
    {
        if (IsDisposed) return;

        lock (_captureLock)
        {
            _hasCapturedFrameResult = false;
            _capturedFrameResult = default;
        }

        Volatile.Write(ref _captureNextFramePending, 1);
    }

    /// <inheritdoc />
    public bool TryConsumeCapturedFrame(out FrameCaptureResult result)
    {
        lock (_captureLock)
        {
            if (_hasCapturedFrameResult)
            {
                var captured = _capturedFrameResult;
                _hasCapturedFrameResult = false;
                _capturedFrameResult = default;
                result = captured;
                return captured.Succeeded;
            }
        }

        result = FrameCaptureResult.Failure("No GPU surface capture has completed yet.");
        return false;
    }

    /// <inheritdoc />
    public bool TryCapturePresentedFrame(out FrameCaptureResult result)
    {
        ThrowIfOnRasterThread(nameof(TryCapturePresentedFrame));
        if (IsDisposed)
        {
            result = FrameCaptureResult.Failure("Render backend has been disposed.");
            return false;
        }

        lock (_lifecycleLock)
        {
            if (IsDisposed)
            {
                result = FrameCaptureResult.Failure("Render backend has been disposed.");
                return false;
            }

            if (_rasterThread is { } raster)
            {
                FrameCaptureResult captured = default;
                raster.InvokeBarrier(() => captured = CapturePresentedFrameCore());
                result = captured;
                return captured.Succeeded;
            }

            result = CapturePresentedFrameCore();
            return result.Succeeded;
        }
    }

    private FrameCaptureResult CapturePresentedFrameCore()
    {
        if (!IsNativeGpuActive || !_device.SupportsFrameCapture)
        {
            return FrameCaptureResult.Failure("Direct GPU surface capture requires a live native GPU surface.");
        }

        if (Volatile.Read(ref _isSurfaceMinimized))
        {
            return FrameCaptureResult.Failure("Cannot capture render surface while the window is minimized.");
        }

        int curSurfW;
        int curSurfH;
        lock (_surfaceStateLock)
        {
            curSurfW = _surfacePhysicalWidth;
            curSurfH = _surfacePhysicalHeight;
        }

        if (_lastPresentedPhysWidth <= 0 || _lastPresentedPhysHeight <= 0)
        {
            return FrameCaptureResult.Failure("No frame has been presented to this GPU surface yet.");
        }

        if ((curSurfW > 0 && curSurfW != _lastPresentedPhysWidth)
            || (curSurfH > 0 && curSurfH != _lastPresentedPhysHeight))
        {
            return FrameCaptureResult.Failure("Window surface dimensions changed since the last presented frame; render a new frame before capturing.");
        }

        if (_batchCompiler.HasCompiledFrame
            && _batchCompiler.ViewportPhysicalWidth == _lastPresentedPhysWidth
            && _batchCompiler.ViewportPhysicalHeight == _lastPresentedPhysHeight)
        {
            SyncAtlasesToDeviceCore();
            _ = _device.RenderAndPresent(
                _batchCompiler.RootInstances,
                _batchCompiler.AllBatches,
                _batchCompiler.RootBatchStart,
                _batchCompiler.RootBatchCount,
                _batchCompiler.OffscreenInstances,
                _batchCompiler.OffscreenPasses,
                _batchCompiler.ClearColorRgba,
                _batchCompiler.ViewportPhysicalWidth,
                _batchCompiler.ViewportPhysicalHeight,
                captureFrame: true,
                out var captured);
            return captured;
        }

        if (_hasCaptureFallbackSnapshot)
        {
            var clampedScale = MathF.Max(0.5f, _lastPresentedScaleFactor);
            _batchCompiler.Compile(
                _captureFallbackSnapshot,
                _device,
                _textEngine,
                _lastPresentedPhysWidth,
                _lastPresentedPhysHeight,
                clampedScale,
                clampedScale,
                isOnRasterThread: true);

            try
            {
                SyncAtlasesToDeviceCore();
                _ = _device.RenderAndPresent(
                    _batchCompiler.RootInstances,
                    _batchCompiler.AllBatches,
                    _batchCompiler.RootBatchStart,
                    _batchCompiler.RootBatchCount,
                    _batchCompiler.OffscreenInstances,
                    _batchCompiler.OffscreenPasses,
                    _batchCompiler.ClearColorRgba,
                    _lastPresentedPhysWidth,
                    _lastPresentedPhysHeight,
                    captureFrame: true,
                    out var captured);
                return captured;
            }
            finally
            {
                _batchCompiler.ReleaseTransientTextures(_device);
            }
        }

        return FrameCaptureResult.Failure("No compiled frame state is available to capture.");
    }

    /// <inheritdoc />
    public void SubmitFrame(DisplayList displayList, float viewportWidth, float viewportHeight, float scaleFactor)
    {
        ArgumentNullException.ThrowIfNull(displayList);
        ThrowIfOnRasterThread(nameof(SubmitFrame));

        lock (_lifecycleLock)
        {
            ObjectDisposedException.ThrowIf(IsDisposed, this);

            if (IsSurfaceMinimized || viewportWidth <= 0f || viewportHeight <= 0f)
            {
                return;
            }

            if (IsContextAlive && !HasAttachedSurface)
            {
                return;
            }

            Volatile.Write(ref _lastSubmitThreadId, Environment.CurrentManagedThreadId);
            Interlocked.Increment(ref _submittedFrames);
            Volatile.Write(ref _lastCommandCount, displayList.CommandCount);

            var raster = _rasterThread;
            if (raster is not null)
            {
                raster.EnqueueFrame(displayList, viewportWidth, viewportHeight, scaleFactor, waitForCompletion: false, replacePending: false);
                return;
            }

            ExecuteFrameCore(displayList, viewportWidth, viewportHeight, scaleFactor);
        }
    }

    private void ExecuteFrameCore(DisplayList displayList, float viewportWidth, float viewportHeight, float scaleFactor)
    {
        if (IsDisposed || Volatile.Read(ref _isSurfaceMinimized) || viewportWidth <= 0f || viewportHeight <= 0f)
        {
            return;
        }

        if (IsContextAlive && !HasAttachedSurface)
        {
            return;
        }

        var t0 = Stopwatch.GetTimestamp();
        Volatile.Write(ref _lastRasterThreadId, Environment.CurrentManagedThreadId);

        RasterFrameExecuting?.Invoke(displayList);

        var clampedScale = MathF.Max(0.5f, scaleFactor);
        int surfW;
        int surfH;
        bool minimized;
        lock (_surfaceStateLock)
        {
            minimized = _isSurfaceMinimized;
            surfW = _surfacePhysicalWidth;
            surfH = _surfacePhysicalHeight;
        }
        if (minimized)
        {
            return;
        }

        var targetPhysWidth = surfW > 0
            ? surfW
            : Math.Max(1, (int)MathF.Ceiling(viewportWidth * clampedScale));
        var targetPhysHeight = surfH > 0
            ? surfH
            : Math.Max(1, (int)MathF.Ceiling(viewportHeight * clampedScale));

        if (!IsNativeGpuActive)
        {
            RetireHeadlessLayers(displayList);
            TrackHeadlessStats(displayList, displayList);
            PublishCacheStats();
            Volatile.Write(ref _lastRasterMsBits, BitConverter.DoubleToInt64Bits(ElapsedMs(t0, Stopwatch.GetTimestamp())));
            Interlocked.Increment(ref _completedFrames);
            return;
        }

        var isOnRaster = _rasterThread is { } rt && Environment.CurrentManagedThreadId == rt.ThreadId;
        _device.PrepareFrameContext();
        var frameDeviceGen = _device.DeviceGeneration;
        if (frameDeviceGen != _lastSyncedDeviceGeneration)
        {
            InvalidateCachesAfterDeviceResetCore(frameDeviceGen);
        }

        _batchCompiler.Compile(
            displayList,
            _device,
            _textEngine,
            targetPhysWidth,
            targetPhysHeight,
            clampedScale,
            clampedScale,
            isOnRasterThread: isOnRaster);

        var captureArmed = _device.SupportsFrameCapture
            && Interlocked.Exchange(ref _captureNextFramePending, 0) != 0;

        try
        {
            SyncAtlasesToDeviceCore();

            var presented = _device.RenderAndPresent(
                _batchCompiler.RootInstances,
                _batchCompiler.AllBatches,
                _batchCompiler.RootBatchStart,
                _batchCompiler.RootBatchCount,
                _batchCompiler.OffscreenInstances,
                _batchCompiler.OffscreenPasses,
                _batchCompiler.ClearColorRgba,
                targetPhysWidth,
                targetPhysHeight,
                captureFrame: captureArmed,
                out var capturedFrame);

            // Self-heal immediately if Present detected TDR / device reset on this frame and the driver can already recreate the device
            if (!presented && _device.DeviceGeneration != frameDeviceGen)
            {
                _batchCompiler.ReleaseTransientTextures(device: null);
                _device.PrepareFrameContext();
                var recoveredGen = _device.DeviceGeneration;
                InvalidateCachesAfterDeviceResetCore(recoveredGen);
                _batchCompiler.Compile(
                    displayList,
                    _device,
                    _textEngine,
                    targetPhysWidth,
                    targetPhysHeight,
                    clampedScale,
                    clampedScale,
                    isOnRasterThread: isOnRaster);
                SyncAtlasesToDeviceCore();
                presented = _device.RenderAndPresent(
                    _batchCompiler.RootInstances,
                    _batchCompiler.AllBatches,
                    _batchCompiler.RootBatchStart,
                    _batchCompiler.RootBatchCount,
                    _batchCompiler.OffscreenInstances,
                    _batchCompiler.OffscreenPasses,
                    _batchCompiler.ClearColorRgba,
                    targetPhysWidth,
                    targetPhysHeight,
                    captureFrame: captureArmed,
                    out capturedFrame);
            }

            if (presented)
            {
                _lastPresentedScaleFactor = clampedScale;
                _lastPresentedPhysWidth = targetPhysWidth;
                _lastPresentedPhysHeight = targetPhysHeight;

                if (_batchCompiler.HasTransientTextures && _device.SupportsFrameCapture)
                {
                    _captureFallbackSnapshot.CopyFrom(displayList);
                    _hasCaptureFallbackSnapshot = true;
                }
                else
                {
                    _hasCaptureFallbackSnapshot = false;
                }

                if (captureArmed)
                {
                    lock (_captureLock)
                    {
                        _capturedFrameResult = capturedFrame;
                        _hasCapturedFrameResult = true;
                    }
                }

                Interlocked.Increment(ref _gpuPresentedFrames);
            }
            else if (captureArmed)
            {
                lock (_captureLock)
                {
                    _capturedFrameResult = capturedFrame.Succeeded
                        ? capturedFrame
                        : FrameCaptureResult.Failure(capturedFrame.FailureReason ?? "GPU frame presentation failed during capture.");
                    _hasCapturedFrameResult = true;
                }
            }
        }
        finally
        {
            _batchCompiler.ReleaseTransientTextures(_device);
        }

        PublishCacheStats();
        Volatile.Write(ref _lastRasterMsBits, BitConverter.DoubleToInt64Bits(ElapsedMs(t0, Stopwatch.GetTimestamp())));
        Interlocked.Increment(ref _completedFrames);
    }

    private void SyncAtlasesToDeviceCore()
    {
        if (!ReferenceEquals(_lastAtlasSyncedDevice, _device))
        {
            _atlas.MarkAllDirtyForDeviceSync();
            _lastAtlasSyncedDevice = _device;
        }

        if (_atlas.HasR8Data && _atlas.HasR8Dirty)
        {
            _device.SyncR8Atlas(
                _atlas.R8Width,
                _atlas.R8Height,
                _atlas.R8Pixels,
                _atlas.R8DirtyX,
                _atlas.R8DirtyY,
                _atlas.R8DirtyW,
                _atlas.R8DirtyH,
                _atlas.R8Version);
            _atlas.ClearR8Dirty();
        }

        if (_atlas.HasRgbaData && _atlas.HasRgbaDirty)
        {
            _device.SyncRgbaAtlas(
                _atlas.RgbaWidth,
                _atlas.RgbaHeight,
                _atlas.RgbaPixels,
                _atlas.RgbaDirtyX,
                _atlas.RgbaDirtyY,
                _atlas.RgbaDirtyW,
                _atlas.RgbaDirtyH,
                _atlas.RgbaVersion);
            _atlas.ClearRgbaDirty();
        }
    }

    /// <inheritdoc />
    public GpuCacheStats GetCacheStats()
    {
        if (!IsDisposed)
        {
            Volatile.Read(ref _rasterThread)?.WaitForIdleQuiet();
        }

        lock (_statsLock)
        {
            return _publishedStats ??= _rawPublishedStats.ToStats();
        }
    }

    private void PublishCacheStats()
    {
        var live = IsNativeGpuActive;
        var cachedParagraphs = live
            ? _atlas.CachedGlyphCount
            : _headlessParagraphCache.Count;
        var cachedLayers = live
            ? _batchCompiler.CachedLayerCount
            : _headlessLayerVersions.Count;
        var cachedDisplayLists = cachedLayers > 0 ? cachedLayers : (SubmittedFrames > 0 ? 1 : 0);
        var cachedTextures = _textureCache.Count;
        var textureBytes = _textureCache.CurrentBytes;
        var atlasBytes = _atlas.AllocatedBytes;
        var hits = live ? _batchCompiler.DisplayListCacheHits : Volatile.Read(ref _headlessDisplayListHits);
        var misses = live ? _batchCompiler.DisplayListCacheMisses : Volatile.Read(ref _headlessDisplayListMisses);

        var nextRaw = new RawGpuCacheStats(
            BackendName: BackendName,
            CachedDisplayLists: cachedDisplayLists,
            CachedParagraphs: cachedParagraphs,
            CachedTextures: cachedTextures,
            EstimatedGpuMemoryBytes: textureBytes + atlasBytes + (LastCommandCount * 128L),
            DisplayListCacheHits: hits,
            DisplayListCacheMisses: misses,
            TextureCacheBytes: textureBytes,
            TextureCacheMaxBytes: _textureCache.MaxBytes,
            TextureCacheHits: _textureCache.Hits,
            TextureCacheMisses: _textureCache.Misses,
            TextureCacheEvictions: _textureCache.Evictions);

        lock (_statsLock)
        {
            if (_rawPublishedStats != nextRaw)
            {
                _rawPublishedStats = nextRaw;
                _publishedStats = null;
            }
        }
    }

    private readonly record struct RawGpuCacheStats(
        string BackendName,
        int CachedDisplayLists,
        int CachedParagraphs,
        int CachedTextures,
        long EstimatedGpuMemoryBytes,
        long DisplayListCacheHits,
        long DisplayListCacheMisses,
        long TextureCacheBytes,
        long TextureCacheMaxBytes,
        long TextureCacheHits,
        long TextureCacheMisses,
        long TextureCacheEvictions)
    {
        public GpuCacheStats ToStats() => new(
            BackendName,
            CachedDisplayLists,
            CachedParagraphs,
            CachedTextures,
            EstimatedGpuMemoryBytes,
            DisplayListCacheHits,
            DisplayListCacheMisses,
            TextureCacheBytes,
            TextureCacheMaxBytes,
            TextureCacheHits,
            TextureCacheMisses,
            TextureCacheEvictions);
    }

    /// <inheritdoc />
    public RichTextMetrics MeasureRichText(string? plainText, float defaultFontSize, float maxWidth, TextParagraphStyle? style)
    {
        if (IsDisposed)
        {
            return TextBaselineAligner.EstimateRichText(plainText, defaultFontSize, maxWidth, style, EstimatedTextMeasurer.Instance);
        }

        lock (_typographyLock)
        {
            if (IsDisposed)
            {
                return TextBaselineAligner.EstimateRichText(plainText, defaultFontSize, maxWidth, style, EstimatedTextMeasurer.Instance);
            }
            return _textEngine.MeasureRichText(plainText, defaultFontSize, maxWidth, style);
        }
    }

    /// <inheritdoc />
    public TextCaretGeometry MeasureCaret(string text, int utf16CaretIndex, float fontSize, float maxWidth, TextParagraphStyle? style)
    {
        if (IsDisposed)
        {
            return EstimatedTextCaretMeasurer.MeasureCaret(text, utf16CaretIndex, fontSize, maxWidth, style, EstimatedTextMeasurer.Instance);
        }

        lock (_typographyLock)
        {
            if (IsDisposed)
            {
                return EstimatedTextCaretMeasurer.MeasureCaret(text, utf16CaretIndex, fontSize, maxWidth, style, EstimatedTextMeasurer.Instance);
            }
            return _textEngine.MeasureCaret(text, utf16CaretIndex, fontSize, maxWidth, style);
        }
    }

    /// <inheritdoc />
    public int MeasureSelectionRects(
        string text,
        int utf16Start,
        int utf16End,
        float fontSize,
        float maxWidth,
        TextParagraphStyle? style,
        Span<LayoutRect> destination)
    {
        if (destination.IsEmpty || string.IsNullOrEmpty(text)) return 0;

        if (IsDisposed)
        {
            return EstimatedTextCaretMeasurer.MeasureSelectionRects(text, utf16Start, utf16End, fontSize, maxWidth, style, destination, EstimatedTextMeasurer.Instance);
        }

        lock (_typographyLock)
        {
            if (IsDisposed)
            {
                return EstimatedTextCaretMeasurer.MeasureSelectionRects(text, utf16Start, utf16End, fontSize, maxWidth, style, destination, EstimatedTextMeasurer.Instance);
            }
            return _textEngine.MeasureSelectionRects(text, utf16Start, utf16End, fontSize, maxWidth, style, destination);
        }
    }

    /// <inheritdoc />
    public int HitTestCaretIndex(string text, float x, float y, float fontSize, float maxWidth, TextParagraphStyle? style)
    {
        if (string.IsNullOrEmpty(text)) return 0;

        if (IsDisposed)
        {
            return EstimatedTextCaretMeasurer.HitTestCaretIndex(text, x, y, fontSize, maxWidth, style, EstimatedTextMeasurer.Instance);
        }

        lock (_typographyLock)
        {
            if (IsDisposed)
            {
                return EstimatedTextCaretMeasurer.HitTestCaretIndex(text, x, y, fontSize, maxWidth, style, EstimatedTextMeasurer.Instance);
            }
            return _textEngine.HitTestCaretIndex(text, x, y, fontSize, maxWidth, style);
        }
    }

    internal TextMetrics MeasureTextInternal(in TextMeasureRequest request)
    {
        if (IsDisposed)
        {
            return EstimatedTextMeasurer.Instance.Measure(in request);
        }

        lock (_typographyLock)
        {
            if (IsDisposed)
            {
                return EstimatedTextMeasurer.Instance.Measure(in request);
            }
            return _textEngine.MeasureText(in request);
        }
    }

    private void RetireHeadlessLayers(DisplayList frameDisplayList)
    {
        var retired = frameDisplayList.RetiredLayerIds;
        for (var i = 0; i < retired.Count; i++)
        {
            _headlessLayerVersions.Remove(retired[i]);
        }
    }

    private void TrackHeadlessStats(DisplayList rootFrameList, DisplayList currentList)
    {
        var isOnRaster = _rasterThread is { } rt && Environment.CurrentManagedThreadId == rt.ThreadId;
        var commands = currentList.Commands;
        for (var i = 0; i < commands.Count; i++)
        {
            var cmd = commands[i];
            if (cmd.Kind == DisplayListCommandKind.DrawText)
            {
                EnsureHeadlessLazyFonts(cmd.Text, cmd.TextStyle);
                if (cmd.Text is not null)
                {
                    _headlessParagraphCache.TryAdd($"{cmd.Text}|{cmd.FontSize:F1}", cmd.Text.Length);
                }
            }
            else if (cmd.Kind == DisplayListCommandKind.DrawImage)
            {
                var img = cmd.Image;
                var ver = cmd.ImageVersion == 0u ? 1u : cmd.ImageVersion;
                if (img is null
                    && !isOnRaster
                    && rootFrameList.ImageRegistry is not null
                    && rootFrameList.ImageRegistry.TryGet(cmd.ImageKey, out var regImg, out var regVer))
                {
                    img = regImg;
                    if (cmd.ImageVersion == 0u) ver = regVer;
                }

                if (img is not null)
                {
                    _ = _textureCache.GetOrUpload(device: null, cmd.ImageKey, ver, img, out _);
                }
            }
            else if (cmd.Kind == DisplayListCommandKind.DrawLayer)
            {
                if (_headlessLayerVersions.TryGetValue(cmd.LayerId, out var cachedVersion) && cachedVersion == cmd.LayerVersion)
                {
                    _headlessDisplayListHits++;
                }
                else
                {
                    _headlessDisplayListMisses++;
                    _headlessLayerVersions[cmd.LayerId] = cmd.LayerVersion;
                    if (rootFrameList.TryGetLayer(cmd.LayerId, out var layerIr) && layerIr is not null)
                    {
                        TrackHeadlessStats(rootFrameList, layerIr);
                    }
                }
            }
        }
    }

    private void EnsureHeadlessLazyFonts(string? text, TextParagraphStyle? style)
    {
        lock (_typographyLock)
        {
            if (_textEngine.DeferredFontCount == 0) return;

            if (!string.IsNullOrEmpty(text))
            {
                if (FontFallbackResolver.ContainsCjkOrWideGlyph(text.AsSpan()))
                {
                    _ = _textEngine.EnsureCjkFontsLoaded();
                }
                if (FontFallbackResolver.ContainsEmojiGlyph(text.AsSpan()))
                {
                    _ = _textEngine.EnsureEmojiFontsLoaded();
                }
            }

            if (style?.Spans is { Count: > 0 } spans)
            {
                for (var i = 0; i < spans.Count; i++)
                {
                    var s = spans[i].Text;
                    if (string.IsNullOrEmpty(s)) continue;
                    if (FontFallbackResolver.ContainsCjkOrWideGlyph(s.AsSpan()))
                    {
                        _ = _textEngine.EnsureCjkFontsLoaded();
                    }
                    if (FontFallbackResolver.ContainsEmojiGlyph(s.AsSpan()))
                    {
                        _ = _textEngine.EnsureEmojiFontsLoaded();
                    }
                }
            }
        }
    }

    internal void SimulateDeviceLostOnNextPresentForTesting()
    {
        if (_device is Win32D3d11GpuDevice d3d)
        {
            d3d.SimulateDeviceLostOnNextPresent();
        }
    }

    private void InvalidateCachesAfterDeviceResetCore(uint newGeneration)
    {
        _batchCompiler.ReleaseTransientTextures(device: null);
        _batchCompiler.InvalidateLayerInstanceSnapshots();
        _textureCache.Clear(device: null);
        _atlas.MarkAllDirtyForDeviceSync();
        _lastAtlasSyncedDevice = null;
        _lastSyncedDeviceGeneration = newGeneration;
    }

    private void ApplyInitialSurfaceMetadata(in NativeRenderSurface surface)
    {
        ActiveSurfaceKind = surface.Kind;
        ApplySurfaceDimensionsCore(in surface);
        _lastSyncedDeviceGeneration = _device.DeviceGeneration;
        var isLive = surface.Kind != NativeRenderSurfaceKind.Headless && _device.IsLiveHardware;
        Volatile.Write(ref _hasLiveContext, isLive ? 1 : 0);
        Volatile.Write(ref _hasAttachedSurface, isLive ? 1 : 0);
        RegisterWin32CaptureIfApplicableCore(in surface);
    }

    private void ApplySurfaceDimensionsCore(in NativeRenderSurface surface)
    {
        var w = Math.Max(0, surface.PhysicalWidth);
        var h = Math.Max(0, surface.PhysicalHeight);
        var scale = surface.ScaleFactor > 0f ? MathF.Max(0.5f, surface.ScaleFactor) : 1f;
        var hasBacking = surface.BackingPhysicalWidth > 0 && surface.BackingPhysicalHeight > 0;
        var minimized = surface.Kind != NativeRenderSurfaceKind.Headless && (w <= 0 || h <= 0);

        lock (_surfaceStateLock)
        {
            _surfacePhysicalWidth = w;
            _surfacePhysicalHeight = h;
            BackingPhysicalWidth = hasBacking ? surface.BackingPhysicalWidth : 0;
            BackingPhysicalHeight = hasBacking ? surface.BackingPhysicalHeight : 0;
            SurfaceScaleFactor = scale;
            _isSurfaceMinimized = minimized;
        }
    }

    private void RegisterWin32CaptureIfApplicableCore(in NativeRenderSurface surface)
    {
        if (surface.Kind != NativeRenderSurfaceKind.Win32 || !_device.IsLiveHardware)
        {
            return;
        }

        var captureHwnd = surface.Win32.PresentationHwnd != 0
            ? surface.Win32.PresentationHwnd
            : surface.Win32.Hwnd;
        if (captureHwnd != 0)
        {
            Win32SurfaceCaptureRegistry.Register(captureHwnd, this);
            Volatile.Write(ref _registeredWin32CaptureHwnd, captureHwnd);
        }
    }

    private void UnregisterWin32CaptureCore()
    {
        var hwnd = Interlocked.Exchange(ref _registeredWin32CaptureHwnd, 0);
        if (hwnd != 0)
        {
            Win32SurfaceCaptureRegistry.Unregister(hwnd, this);
        }
    }

    private void InvalidateTextAndGlyphCachesSafe()
    {
        void InvalidateOnRasterThread()
        {
            // Font registration/materialization can change the glyph outlines behind an existing cache key.
            // Clear atlas pixels and layer instances together so no cached UV or bearing can survive the font change.
            _atlas.Clear(releaseBuffers: false);
            _lastAtlasSyncedDevice = null;
            _batchCompiler.InvalidateLayerInstanceSnapshots();
        }

        var raster = Volatile.Read(ref _rasterThread);
        if (raster is not null && Environment.CurrentManagedThreadId != raster.ThreadId)
        {
            raster.InvokeBarrier(InvalidateOnRasterThread);
        }
        else
        {
            InvalidateOnRasterThread();
        }
    }

    private void ThrowIfOnRasterThread(string operationName)
    {
        var raster = Volatile.Read(ref _rasterThread);
        if (raster is not null && Environment.CurrentManagedThreadId == raster.ThreadId)
        {
            throw new InvalidOperationException($"Cannot invoke {operationName} re-entrantly from the dedicated Raster thread.");
        }
    }

    private static double ElapsedMs(long start, long end)
        => (end - start) * 1000.0 / Stopwatch.Frequency;

    private void ReleaseGpuResourcesCore()
    {
        UnregisterWin32CaptureCore();
        Volatile.Write(ref _captureNextFramePending, 0);
        lock (_captureLock)
        {
            _hasCapturedFrameResult = false;
            _capturedFrameResult = default;
        }

        _hasCaptureFallbackSnapshot = false;
        _captureFallbackSnapshot.Clear();
        _batchCompiler.ReleaseTransientTextures(_device);
        _batchCompiler.ClearCaches(trimScratchArrays: true);
        _textureCache.Clear(_device);
        _atlas.Clear(releaseBuffers: true);
        _lastAtlasSyncedDevice = null;

        lock (_typographyLock)
        {
            _textEngine.Dispose();
        }

        _device.Dispose();
        Volatile.Write(ref _hasAttachedSurface, 0);
        Volatile.Write(ref _hasLiveContext, 0);
    }

    /// <inheritdoc />
    public void Dispose()
    {
        ThrowIfOnRasterThread(nameof(Dispose));

        lock (_lifecycleLock)
        {
            if (Interlocked.Exchange(ref _disposedFlag, 1) != 0) return;

            var raster = _rasterThread;
            if (raster is not null)
            {
                try
                {
                    raster.InvokeBarrier(ReleaseGpuResourcesCore);
                    _maxObservedQueueDepthHistory = Math.Max(_maxObservedQueueDepthHistory, raster.MaxObservedQueueDepth);
                    _backpressureWaitCountHistory += raster.BackpressureWaitCount;
                }
                finally
                {
                    raster.Dispose();
                    Volatile.Write(ref _rasterThread, null);
                }
            }
            else
            {
                ReleaseGpuResourcesCore();
            }

            _headlessParagraphCache.Clear();
            _headlessLayerVersions.Clear();
            PublishCacheStats();
        }
    }

    private sealed class GpuTextMeasurerAdapter(GpuRenderBackend backend) : ITextMeasurer
    {
        public bool IsNativeBacked => !backend.IsDisposed && !backend._textEngineIsHeadless;

        public TextMetrics Measure(in TextMeasureRequest request)
            => backend.MeasureTextInternal(in request);
    }
}
