using WowUI.Core;
using WowUI.Platform.Abstractions;
using WowUI.Rendering.Abstractions;

namespace WowUI.Platform.Browser;

/// <summary>
/// Backend-agnostic contract implemented by browser UI sessions exposing their active <see cref="IRenderBackend"/>.
/// </summary>
public interface IBrowserRenderSession
{
    /// <summary>Active render backend attached to this browser session.</summary>
    IRenderBackend Backend { get; }
}

/// <summary>
/// WebAssembly browser platform host with pluggable <see cref="IWowUIRenderBackendFactory"/> support
/// (defaulting to <c>WowUI.Rendering.Gpu</c> WebGL 2.0 analytical SDF + Canvas2D native OS typography, or opt-in
/// <c>WowUI.Rendering.Web</c> via <c>builder.UseSkiaWasm()</c>), single-threaded <c>requestAnimationFrame</c>
/// scheduling, HiDPI <c>devicePixelRatio</c> resize handling, hidden &lt;input&gt; CJK IME bridge, async web font
/// loader, clipboard bridge, pointer/wheel/key event bridge, and minimal ARIA accessibility mirror projection.
/// </summary>
public sealed class BrowserPlatformHost : IPlatformHost
{
    private readonly IBrowserJsHost _jsHost;
    private readonly FontRegistryOptions? _fontOptions;
    private readonly UiDispatcher _dispatcher;
    private IRenderBackend? _activeBackend;
    private bool _disposed;

    /// <summary>
    /// Default rendering engine factory used by <see cref="CreateRenderBackend"/> when no explicit factory is passed.
    /// Automatically initialized by <c>WowUI.Browser</c> (<c>GpuRenderBackendFactory.Instance</c>) or overridden by
    /// <c>builder.UseSkiaWasm()</c>.
    /// </summary>
    public static IWowUIRenderBackendFactory? DefaultRenderBackendFactory { get; set; }

    /// <summary>Creates a browser platform host with optional injectable <see cref="IBrowserJsHost"/> and font options.</summary>
    public BrowserPlatformHost(
        float width = 1280f,
        float height = 720f,
        float devicePixelRatio = 1f,
        IBrowserJsHost? jsHost = null,
        FontRegistryOptions? fontOptions = null)
    {
        _jsHost = jsHost ?? CreateDefaultJsHost();
        _fontOptions = fontOptions;

        var safeWidth = MathF.Max(1f, width);
        var safeHeight = MathF.Max(1f, height);
        var safeDpr = MathF.Max(0.5f, devicePixelRatio);
        CurrentMetrics = new WindowMetrics(safeWidth, safeHeight, safeDpr, new SafeAreaInsets(0, 0, 0, 0));

        ImeBridge = new BrowserImeBridge(_jsHost);
        Clipboard = new BrowserClipboard(_jsHost);
        FontLoader = new BrowserFontLoader(_jsHost);
        AriaBridge = new BrowserAriaBridge(_jsHost);
        Events = new BrowserEventBridge(_jsHost);
        Notifications = new BrowserNotificationCenter(_jsHost);
        FileDialogs = new BrowserFileDialogService(_jsHost);
        _dispatcher = new UiDispatcher(wakeUiLoop: ScheduleBrowserDispatcherDrain);

        _jsHost.ConfigureCanvas(safeWidth, safeHeight, safeDpr);
#if BROWSER
        if (OperatingSystem.IsBrowser())
        {
            BrowserWasmJsNative.ActiveHost = this;
        }
#endif
    }

    /// <inheritdoc />
    public TargetPlatformKind Platform => TargetPlatformKind.WebAssembly;

    /// <inheritdoc />
    public RenderExecutionMode PreferredExecutionMode => RenderExecutionMode.SingleThreaded;

    /// <inheritdoc />
    public WindowMetrics CurrentMetrics { get; private set; }

    /// <summary>Underlying JS interop bridge (real WASM <c>[JSImport]</c> in browser or mockable host in tests).</summary>
    public IBrowserJsHost JsHost => _jsHost;

    /// <summary>Hidden DOM &lt;input&gt; CJK IME composition bridge.</summary>
    public BrowserImeBridge ImeBridge { get; }

    /// <summary>Browser clipboard bridge implementing <see cref="IClipboard"/>.</summary>
    public BrowserClipboard Clipboard { get; }

    /// <summary>Web font loader registering fetched TTF/OTF bytes into the active backend and invalidating text caches.</summary>
    public BrowserFontLoader FontLoader { get; }

    /// <summary>Minimal ARIA accessibility DOM mirror bridge implementing <see cref="IAccessibilityBridge"/>.</summary>
    public BrowserAriaBridge AriaBridge { get; }

    /// <summary>DOM pointer/wheel/keyboard event normalizer and scene router.</summary>
    public BrowserEventBridge Events { get; }

    /// <summary>Browser UI-thread async dispatcher integrated with <c>requestAnimationFrame</c>.</summary>
    public IUiDispatcher Dispatcher => _dispatcher;

    /// <summary>Browsers do not expose a native desktop system tray (<see cref="UnsupportedSystemTrayIcon.Instance"/>).</summary>
    public ISystemTrayIcon SystemTray => UnsupportedSystemTrayIcon.Instance;

    /// <summary>Browser Web Notifications API &amp; App Badging notification center.</summary>
    public BrowserNotificationCenter Notifications { get; }

    INotificationCenter IPlatformHost.Notifications => Notifications;

    /// <summary>Browser HTML file picker and save-download service.</summary>
    public BrowserFileDialogService FileDialogs { get; }

    IFileDialogService IPlatformHost.FileDialogs => FileDialogs;

    /// <summary>Most recently created primary <see cref="IRenderBackend"/> instance, if any.</summary>
    public IRenderBackend? ActiveBackend => _activeBackend;

    /// <summary>Raised whenever the browser viewport dimensions or <c>devicePixelRatio</c> change.</summary>
    public event Action<WindowMetrics>? ViewportResized;

    /// <inheritdoc />
    public IRenderBackend CreateRenderBackend() => CreateRenderBackend(factory: null);

    /// <summary>
    /// Creates the browser <see cref="IRenderBackend"/> against a <see cref="NativeRenderSurfaceKind.WebGl2"/> surface
    /// using <paramref name="factory"/> (or <see cref="DefaultRenderBackendFactory"/>, falling back to a minimal headless
    /// backend when no factory is registered) and attaches it to <see cref="FontLoader"/>.
    /// </summary>
    public IRenderBackend CreateRenderBackend(IWowUIRenderBackendFactory? factory)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        var physW = Math.Max(1, (int)MathF.Ceiling(CurrentMetrics.LogicalWidth * CurrentMetrics.ScaleFactor));
        var physH = Math.Max(1, (int)MathF.Ceiling(CurrentMetrics.LogicalHeight * CurrentMetrics.ScaleFactor));
        var surface = NativeRenderSurface.CreateWebGl2(_jsHost, physW, physH, CurrentMetrics.ScaleFactor);
        var options = new RenderBackendCreationOptions(
            ExecutionMode: RenderExecutionMode.SingleThreaded,
            Fonts: _fontOptions);

        var effectiveFactory = factory ?? DefaultRenderBackendFactory;
        var backend = effectiveFactory is not null
            ? effectiveFactory.CreateBackend(in surface, in options)
            : new MinimalHeadlessBrowserRenderBackend(_jsHost, physW, physH, CurrentMetrics.ScaleFactor);

        backend.OnSurfaceChanged(physW, physH, CurrentMetrics.ScaleFactor);
        _activeBackend = backend;
        FontLoader.AttachBackend(backend);
        return backend;
    }

    /// <summary>
    /// Updates <see cref="CurrentMetrics"/>, reconfigures the browser &lt;canvas&gt; backing store,
    /// and notifies <see cref="ActiveBackend"/> of the new physical pixel size and DPR.
    /// </summary>
    public void OnViewportResized(float logicalWidth, float logicalHeight, float devicePixelRatio)
    {
        if (_disposed) return;

        var safeW = MathF.Max(0f, logicalWidth);
        var safeH = MathF.Max(0f, logicalHeight);
        var safeDpr = MathF.Max(0.5f, devicePixelRatio);

        CurrentMetrics = new WindowMetrics(safeW, safeH, safeDpr, CurrentMetrics.SafeArea);
        _jsHost.ConfigureCanvas(safeW, safeH, safeDpr);

        var physW = safeW > 0f ? Math.Max(1, (int)MathF.Ceiling(safeW * safeDpr)) : 0;
        var physH = safeH > 0f ? Math.Max(1, (int)MathF.Ceiling(safeH * safeDpr)) : 0;
        _activeBackend?.OnSurfaceChanged(physW, physH, safeDpr);

        ViewportResized?.Invoke(CurrentMetrics);
    }

    /// <inheritdoc />
    public void RequestAnimationFrame(Action onFrame)
    {
        ArgumentNullException.ThrowIfNull(onFrame);
        if (_disposed) return;
        _ = _jsHost.RequestAnimationFrame(_ => onFrame());
    }

    /// <summary>Schedules a timestamped single-threaded <c>requestAnimationFrame</c> callback and returns its request handle.</summary>
    public int RequestAnimationFrame(Action<double> onFrame)
    {
        ArgumentNullException.ThrowIfNull(onFrame);
        if (_disposed) return 0;
        return _jsHost.RequestAnimationFrame(onFrame);
    }

    /// <summary>Cancels a pending <c>requestAnimationFrame</c> callback by request ID.</summary>
    public void CancelAnimationFrame(int requestId)
    {
        if (_disposed || requestId <= 0) return;
        _jsHost.CancelAnimationFrame(requestId);
    }

#if BROWSER
    internal void DispatchAnimationFrameFromJs(double timestampMs)
    {
        if (OperatingSystem.IsBrowser() && _jsHost is WasmBrowserJsHost wasmHost)
        {
            wasmHost.DispatchAnimationFrame(timestampMs);
        }
    }
#endif

    /// <inheritdoc />
    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _activeBackend = null;

        AriaBridge.Dispose();
        Notifications.Dispose();
        Events.DetachScene();
#if BROWSER
        if (OperatingSystem.IsBrowser() && ReferenceEquals(BrowserWasmJsNative.ActiveHost, this))
        {
            BrowserWasmJsNative.ActiveHost = null;
        }
#endif
    }

    private void ScheduleBrowserDispatcherDrain()
    {
        if (_disposed) return;
        _ = _jsHost.RequestAnimationFrame(_ =>
        {
            if (!_disposed)
            {
                _dispatcher.DrainPending();
            }
        });
    }

#if BROWSER
    private static IBrowserJsHost CreateDefaultJsHost()
        => OperatingSystem.IsBrowser() ? new WasmBrowserJsHost() : new InMemoryBrowserJsHost();
#else
    private static InMemoryBrowserJsHost CreateDefaultJsHost() => new();
#endif

    private sealed class MinimalHeadlessBrowserRenderBackend : IRenderBackend
    {
        private readonly IBrowserJsHost _jsHost;
        private int _physicalWidth;
        private int _physicalHeight;
        private float _scaleFactor;
        private int _submittedFrames;
        private byte[] _lastRgba = [];
        private bool _captureArmed;
        private bool _hasCaptured;
        private FrameCaptureResult _lastCapture;
        private bool _disposed;

        public MinimalHeadlessBrowserRenderBackend(IBrowserJsHost jsHost, int physicalWidth, int physicalHeight, float scaleFactor)
        {
            _jsHost = jsHost;
            _physicalWidth = Math.Max(0, physicalWidth);
            _physicalHeight = Math.Max(0, physicalHeight);
            _scaleFactor = scaleFactor > 0f ? scaleFactor : 1f;
        }

        public string BackendName => "Browser.Headless";

        public RenderExecutionMode ExecutionMode => RenderExecutionMode.SingleThreaded;

        public int SubmittedFrames => _submittedFrames;

        public int SurfacePhysicalWidth => _physicalWidth;

        public int SurfacePhysicalHeight => _physicalHeight;

        public float SurfaceScaleFactor => _scaleFactor;

        public bool SupportsSurfaceCapture => !_disposed && _physicalWidth > 0 && _physicalHeight > 0;

        public void OnSurfaceChanged(int physicalWidth, int physicalHeight, float scaleFactor)
        {
            if (_disposed) return;
            _physicalWidth = Math.Max(0, physicalWidth);
            _physicalHeight = Math.Max(0, physicalHeight);
            _scaleFactor = scaleFactor > 0f ? scaleFactor : 1f;
        }

        public void SubmitFrame(DisplayList displayList, float viewportWidth, float viewportHeight, float scaleFactor)
        {
            ArgumentNullException.ThrowIfNull(displayList);
            if (_disposed || viewportWidth <= 0f || viewportHeight <= 0f) return;

            var scale = MathF.Max(0.5f, scaleFactor);
            _scaleFactor = scale;
            var w = _physicalWidth > 0 ? _physicalWidth : Math.Max(1, (int)MathF.Ceiling(viewportWidth * scale));
            var h = _physicalHeight > 0 ? _physicalHeight : Math.Max(1, (int)MathF.Ceiling(viewportHeight * scale));
            var byteLen = checked(w * h * 4);
            if (_lastRgba.Length != byteLen)
            {
                _lastRgba = new byte[byteLen];
            }

            var clear = displayList.ClearColorRgba;
            var r = (byte)((clear >> 16) & 0xFFu);
            var g = (byte)((clear >> 8) & 0xFFu);
            var b = (byte)(clear & 0xFFu);
            var a = (byte)((clear >> 24) & 0xFFu);
            for (var i = 0; i + 3 < byteLen; i += 4)
            {
                _lastRgba[i] = r;
                _lastRgba[i + 1] = g;
                _lastRgba[i + 2] = b;
                _lastRgba[i + 3] = a;
            }

            _submittedFrames++;
            _jsHost.PresentRgbaPixels(_lastRgba, w, h);

            if (_captureArmed)
            {
                _captureArmed = false;
                _lastCapture = BuildCaptureResult(w, h);
                _hasCaptured = true;
            }
        }

        public void RequestNextFrameCapture()
        {
            if (_disposed) return;
            _hasCaptured = false;
            _captureArmed = true;
        }

        public bool TryConsumeCapturedFrame(out FrameCaptureResult result)
        {
            if (_hasCaptured)
            {
                result = _lastCapture;
                _hasCaptured = false;
                _lastCapture = default;
                return result.Succeeded;
            }

            result = FrameCaptureResult.Failure("No frame capture has completed.");
            return false;
        }

        public bool TryCapturePresentedFrame(out FrameCaptureResult result)
        {
            if (_disposed || _submittedFrames <= 0 || _physicalWidth <= 0 || _physicalHeight <= 0 || _lastRgba.Length < _physicalWidth * _physicalHeight * 4)
            {
                result = FrameCaptureResult.Failure("No headless browser frame has been presented yet.");
                return false;
            }

            result = BuildCaptureResult(_physicalWidth, _physicalHeight);
            return result.Succeeded;
        }

        public GpuCacheStats GetCacheStats() => new(BackendName, _submittedFrames > 0 ? 1 : 0, 0, 0, _lastRgba.LongLength);

        public void Dispose()
        {
            _disposed = true;
            _lastRgba = [];
        }

        private FrameCaptureResult BuildCaptureResult(int w, int h)
        {
            var total = checked(w * h * 4);
            var bgra = new byte[total];
            for (var i = 0; i + 3 < total; i += 4)
            {
                bgra[i] = _lastRgba[i + 2];
                bgra[i + 1] = _lastRgba[i + 1];
                bgra[i + 2] = _lastRgba[i];
                bgra[i + 3] = _lastRgba[i + 3];
            }
            return FrameCaptureResult.Success(new CapturedFrame(w, h, CapturedPixelFormat.Bgra8888, bgra));
        }
    }
}
