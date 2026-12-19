using WowUI.Core;
using WowUI.Platform.Abstractions;
using WowUI.Rendering.Abstractions;
using WowUI.Rendering.Web;

namespace WowUI.Platform.Browser;

/// <summary>
/// WebAssembly browser platform host (Confirmed D-01: Skwasm / SkiaSharp backend) with single-threaded
/// <c>requestAnimationFrame</c> scheduling, HiDPI <c>devicePixelRatio</c> resize handling, hidden &lt;input&gt;
/// CJK IME bridge, async web font loader, clipboard bridge, pointer/wheel/key event bridge, and minimal
/// ARIA accessibility mirror projection.
/// </summary>
public sealed class BrowserPlatformHost : IPlatformHost
{
    private readonly IBrowserJsHost _jsHost;
    private readonly FontRegistryOptions? _fontOptions;
    private readonly UiDispatcher _dispatcher;
    private SkiaWasmRenderBackend? _skiaBackend;
    private bool _disposed;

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

    /// <summary>Web font loader registering fetched TTF/OTF bytes into SkiaSharp and invalidating text caches.</summary>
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

    /// <summary>Most recently created primary <see cref="SkiaWasmRenderBackend"/> instance, if any.</summary>
    public SkiaWasmRenderBackend? SkiaBackend => _skiaBackend;

    /// <summary>Raised whenever the browser viewport dimensions or <c>devicePixelRatio</c> change.</summary>
    public event Action<WindowMetrics>? ViewportResized;

    /// <summary>
    /// Creates the primary D-01 <see cref="SkiaWasmRenderBackend"/>, attaches it to <see cref="FontLoader"/>,
    /// wires frame presentation back to <see cref="JsHost"/>, and synchronizes initial physical canvas dimensions.
    /// </summary>
    public IRenderBackend CreateRenderBackend()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        var backend = new SkiaWasmRenderBackend(_fontOptions);
        var physW = Math.Max(1, (int)MathF.Ceiling(CurrentMetrics.LogicalWidth * CurrentMetrics.ScaleFactor));
        var physH = Math.Max(1, (int)MathF.Ceiling(CurrentMetrics.LogicalHeight * CurrentMetrics.ScaleFactor));

        if (_jsHost.SupportsWebGl2 && _jsHost.HasNativeSkiaGlContext)
        {
            _ = backend.TryAttachWebGl2Surface(physW, physH, CurrentMetrics.ScaleFactor);
        }

        backend.OnSurfaceChanged(physW, physH, CurrentMetrics.ScaleFactor);
        backend.FramePresented += OnSkiaFramePresented;

        _skiaBackend = backend;
        FontLoader.AttachBackend(backend);
        return backend;
    }

    /// <summary>Creates the legacy WOW2 binary DisplayList encoder backend (<see cref="WebGpuRenderBackend"/>) for tooling or diagnostics.</summary>
    public static WebGpuRenderBackend CreateLegacyWebGpuBackend() => new();

    /// <summary>
    /// Updates <see cref="CurrentMetrics"/>, reconfigures the browser &lt;canvas&gt; backing store,
    /// and notifies the active <see cref="SkiaWasmRenderBackend"/> of the new physical pixel size and DPR.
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
        if (_skiaBackend is { IsDisposed: false } backend)
        {
            backend.OnSurfaceChanged(physW, physH, safeDpr);
        }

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

        if (_skiaBackend is not null)
        {
            _skiaBackend.FramePresented -= OnSkiaFramePresented;
            _skiaBackend = null;
        }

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

    private void OnSkiaFramePresented(int physicalWidth, int physicalHeight, float scaleFactor)
    {
        if (_disposed || _skiaBackend is null || _skiaBackend.IsDisposed) return;

        if (_skiaBackend.IsWebGl2Active)
        {
            _jsHost.PresentWebGl2Frame(physicalWidth, physicalHeight);
        }
        else
        {
            var pixels = _skiaBackend.PixelBufferRgba;
            if (!pixels.IsEmpty)
            {
                _jsHost.PresentRgbaPixels(pixels, physicalWidth, physicalHeight);
            }
        }
    }

#if BROWSER
    private static IBrowserJsHost CreateDefaultJsHost()
        => OperatingSystem.IsBrowser() ? new WasmBrowserJsHost() : new InMemoryBrowserJsHost();
#else
    private static InMemoryBrowserJsHost CreateDefaultJsHost() => new();
#endif
}
