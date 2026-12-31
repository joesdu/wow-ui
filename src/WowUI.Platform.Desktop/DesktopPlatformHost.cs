using WowUI.Core;
using WowUI.Platform.Abstractions;
using WowUI.Platform.Desktop.Linux;
using WowUI.Platform.Desktop.MacOs;
using WowUI.Rendering.Abstractions;

namespace WowUI.Platform.Desktop;

/// <summary>
/// Cross-platform desktop platform host supporting headless testing and pure-native GPU windows across
/// Windows (Win32 + Vulkan), macOS (Cocoa + CAMetalLayer + Metal), and Linux (Wayland/X11 + Vulkan).
/// </summary>
public sealed class DesktopPlatformHost : IPlatformHost
{
    private readonly UiDispatcher _dispatcher;
    private readonly IDisposable? _disposableImeBridge;
    private IDisposable? _surfaceProvider;
    private IRenderBackend? _attachedBackend;
    private bool _disposed;

    /// <summary>
    /// Optional process-wide default <see cref="IWowUIRenderBackendFactory"/> used when callers invoke
    /// <see cref="CreateRenderBackend()"/> directly without passing an explicit factory.
    /// Automatically populated by <c>WowUI.Desktop</c> (<c>GpuRenderBackendFactory</c>) or <c>UseImpeller()</c>.
    /// </summary>
    public static IWowUIRenderBackendFactory? DefaultRenderBackendFactory { get; set; }

    public DesktopPlatformHost(float width = 1280f, float height = 720f, float scaleFactor = 1f)
    {
        Clipboard = new InMemoryClipboard();
        ImeBridge = new InMemoryImeBridge();
        AccessibilityBridge = new InMemoryAccessibilityBridge();
        SystemTray = new InMemorySystemTrayIcon();
        Notifications = new InMemoryNotificationCenter();
        FileDialogs = new InMemoryFileDialogService();
        WebViews = new InMemoryWebViewService();
        Prints = new InMemoryPrintService();
        SecureStorage = new InMemorySecureStorage();
        _dispatcher = new UiDispatcher();
        CurrentMetrics = new WindowMetrics(width, height, scaleFactor, new SafeAreaInsets(0, 0, 0, 0));
    }

    private DesktopPlatformHost(
        INativeDesktopWindow window,
        IClipboard clipboard,
        IImeBridge imeBridge,
        IAccessibilityBridge accessibilityBridge,
        ISystemTrayIcon systemTray,
        INotificationCenter notifications,
        IFileDialogService fileDialogs,
        IWebViewService? webViews = null,
        IPrintService? prints = null,
        ISecureStorage? secureStorage = null)
    {
        NativeWindow = window;
        Window = window as Win32NativeWindow;
        Clipboard = clipboard;
        ImeBridge = imeBridge;
        AccessibilityBridge = accessibilityBridge;
        SystemTray = systemTray;
        Notifications = notifications;
        FileDialogs = fileDialogs;
        WebViews = webViews ?? UnsupportedWebViewService.Instance;
        Prints = prints ?? UnsupportedPrintService.Instance;
        SecureStorage = secureStorage ?? UnsupportedSecureStorage.Instance;
        _dispatcher = new UiDispatcher(wakeUiLoop: window.PostWakeUp, uiThreadId: window.UiThreadId);
        _disposableImeBridge = imeBridge as IDisposable;

        CurrentMetrics = new WindowMetrics(window.LogicalWidth, window.LogicalHeight, window.ScaleFactor, new SafeAreaInsets(0, 0, 0, 0));
        window.Resized += (physW, physH, scale) =>
        {
            CurrentMetrics = new WindowMetrics(window.LogicalWidth, window.LogicalHeight, scale, new SafeAreaInsets(0, 0, 0, 0));
            if (_attachedBackend is { } backend)
            {
                if (Window is { IsDirectCompositionActive: true } win32)
                {
                    backend.OnSurfaceChanged(physW, physH, scale, win32.BackingPhysicalWidth, win32.BackingPhysicalHeight);
                }
                else
                {
                    backend.OnSurfaceChanged(physW, physH, scale);
                }
            }
        };
        window.Destroying += () =>
        {
            _attachedBackend?.DetachSurfaceKeepContext();
        };
    }

    /// <summary>
    /// Creates a native OS desktop window using pure <c>[LibraryImport]</c> platform bindings:
    /// Win32 (with optional DirectComposition + DXGI zero-rebuild presentation) on Windows,
    /// Cocoa/Metal on macOS, and Wayland or X11 on Linux.
    /// </summary>
    public static DesktopPlatformHost CreateNativeWindow(
        string title,
        int logicalWidth = 960,
        int logicalHeight = 640,
        bool enableDirectComposition = true,
        WindowCreateOptions? options = null)
    {
        if (OperatingSystem.IsWindows())
        {
            var win32 = new Win32NativeWindow(title, logicalWidth, logicalHeight, enableDirectComposition, options);
            var tray = new Win32SystemTrayIcon(title);
            var notifications = new Win32NotificationCenter(displayName: title, fallbackTray: tray);
            var accessibility = new Win32UiaAccessibilityBridge(win32, windowName: title);
            return new DesktopPlatformHost(
                win32,
                new Win32Clipboard(win32.Hwnd),
                new Win32ImeBridge(win32),
                accessibility,
                tray,
                notifications,
                new Win32FileDialogService(win32.Hwnd),
                new Win32WebView2Service(win32.Hwnd),
                new Win32PrintService(),
                new Win32DpapiSecureStorage(title));
        }

        if (OperatingSystem.IsMacOS())
        {
            var macWindow = new MacOsNativeWindow(title, logicalWidth, logicalHeight, options);
            return new DesktopPlatformHost(
                macWindow,
                new MacOsClipboard(),
                macWindow.ImeBridge,
                new MacOsAccessibilityBridge(),
                new MacOsSystemTrayIcon(title),
                new MacOsNotificationCenter(),
                new MacOsFileDialogService(),
                new UnsupportedWebViewService("Native WebView on macOS (WKWebView) is not enabled in this build; Windows (Edge WebView2) and Headless are supported."),
                new UnsupportedPrintService("Native CUPS printing on macOS is not enabled in this build; Windows (winspool/GDI), Headless, and PDF/XLSX/HTML/CSV/PNG export are supported."),
                new MacOsKeychainSecureStorage(title));
        }

        if (OperatingSystem.IsLinux())
        {
            var session = LinuxSessionDetector.Detect();
            if (session.Backend == LinuxDisplayServer.Wayland)
            {
                var wlWindow = new LinuxWaylandWindow(title, logicalWidth, logicalHeight, options);
                return new DesktopPlatformHost(
                    wlWindow,
                    new LinuxClipboard(LinuxDisplayServer.Wayland),
                    new LinuxImeBridge(LinuxImeProtocol.WaylandTextInputV3, wlWindow),
                    new LinuxAccessibilityBridge(),
                    new LinuxSystemTrayIcon(title),
                    new LinuxNotificationCenter(title),
                    new LinuxFileDialogService(),
                    new UnsupportedWebViewService("Native WebView on Linux Wayland (WebKitGTK) is not enabled in this build; Windows (Edge WebView2) and Headless are supported."),
                    new UnsupportedPrintService("Native CUPS printing on Linux is not enabled in this build; Windows (winspool/GDI), Headless, and PDF/XLSX/HTML/CSV/PNG export are supported."),
                    new LinuxSecretServiceSecureStorage(title));
            }

            if (session.Backend == LinuxDisplayServer.X11)
            {
                var x11Window = new LinuxX11Window(title, logicalWidth, logicalHeight, options);
                return new DesktopPlatformHost(
                    x11Window,
                    new LinuxClipboard(LinuxDisplayServer.X11),
                    new LinuxImeBridge(LinuxImeProtocol.Xim, x11Window),
                    new LinuxAccessibilityBridge(),
                    new LinuxSystemTrayIcon(title),
                    new LinuxNotificationCenter(title),
                    new LinuxFileDialogService(),
                    new UnsupportedWebViewService("Native WebView on Linux X11 (WebKitGTK) is not enabled in this build; Windows (Edge WebView2) and Headless are supported."),
                    new UnsupportedPrintService("Native CUPS printing on Linux is not enabled in this build; Windows (winspool/GDI), Headless, and PDF/XLSX/HTML/CSV/PNG export are supported."),
                    new LinuxSecretServiceSecureStorage(title));
            }

            throw new PlatformNotSupportedException(
                $"Unable to initialize Linux desktop window: {session.SelectionReason}");
        }

        throw new PlatformNotSupportedException("Native desktop windows are only supported on Windows, macOS, and Linux.");
    }

    /// <summary>Wraps an existing <see cref="INativeDesktopWindow"/> (useful for custom hosts and deterministic tests).</summary>
    public static DesktopPlatformHost FromWindow(
        INativeDesktopWindow window,
        IClipboard? clipboard = null,
        IImeBridge? imeBridge = null,
        IAccessibilityBridge? accessibilityBridge = null,
        ISystemTrayIcon? systemTray = null,
        INotificationCenter? notifications = null,
        IFileDialogService? fileDialogs = null,
        IWebViewService? webViews = null,
        IPrintService? prints = null,
        ISecureStorage? secureStorage = null)
    {
        ArgumentNullException.ThrowIfNull(window);
        var defaultWebViews = webViews
            ?? (OperatingSystem.IsWindows() && window is Win32NativeWindow win32
                ? new Win32WebView2Service(win32.Hwnd)
                : new InMemoryWebViewService());
        var defaultPrints = prints
            ?? (OperatingSystem.IsWindows() && window is Win32NativeWindow
                ? new Win32PrintService()
                : new InMemoryPrintService());
        var defaultSecureStorage = secureStorage
            ?? (OperatingSystem.IsWindows() && window is Win32NativeWindow
                ? new Win32DpapiSecureStorage()
                : new InMemorySecureStorage());
        return new DesktopPlatformHost(
            window,
            clipboard ?? new InMemoryClipboard(),
            imeBridge ?? new InMemoryImeBridge(),
            accessibilityBridge ?? new InMemoryAccessibilityBridge(),
            systemTray ?? new InMemorySystemTrayIcon(),
            notifications ?? new InMemoryNotificationCenter(),
            fileDialogs ?? new InMemoryFileDialogService(),
            defaultWebViews,
            defaultPrints,
            defaultSecureStorage);
    }

    /// <summary>Win32 window instance when running on Windows (preserved for Win32 API backwards compatibility).</summary>
    public Win32NativeWindow? Window { get; }

    /// <summary>Unified cross-platform native desktop window instance across Windows, macOS, and Linux.</summary>
    public INativeDesktopWindow? NativeWindow { get; }

    /// <summary>Active macOS <see cref="MacOsMetalDrawableSource"/> once <see cref="CreateRenderBackend"/> attaches Metal.</summary>
    public MacOsMetalDrawableSource? MetalDrawableSource => _surfaceProvider as MacOsMetalDrawableSource;

    public IClipboard Clipboard { get; }
    public IImeBridge ImeBridge { get; }
    public IAccessibilityBridge AccessibilityBridge { get; }
    public IUiDispatcher Dispatcher => _dispatcher;
    public ISystemTrayIcon SystemTray { get; }
    public INotificationCenter Notifications { get; }
    public IFileDialogService FileDialogs { get; }
    public IWebViewService WebViews { get; }
    public IPrintService Prints { get; }
    public ISecureStorage SecureStorage { get; }

    public TargetPlatformKind Platform =>
        NativeWindow is not null ? NativeWindow.Platform :
        OperatingSystem.IsMacOS() ? TargetPlatformKind.MacOS :
        OperatingSystem.IsLinux() ? TargetPlatformKind.Linux :
        TargetPlatformKind.Windows;

    public RenderExecutionMode PreferredExecutionMode => RenderExecutionMode.DualThreadPipelined;
    public WindowMetrics CurrentMetrics { get; private set; }

    public IRenderBackend CreateRenderBackend() => CreateRenderBackend(PreferredExecutionMode, fontOptions: null);

    /// <summary>
    /// Creates an <see cref="IRenderBackend"/> using <see cref="DefaultRenderBackendFactory"/> (or <see cref="HeadlessRenderBackend"/>
    /// when no factory is configured) attached to this host's native surface and kept in sync with window resizes.
    /// </summary>
    public IRenderBackend CreateRenderBackend(RenderExecutionMode executionMode, FontRegistryOptions? fontOptions)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        var factory = DefaultRenderBackendFactory;
        if (factory is null)
        {
            var fallback = new UnconfiguredHeadlessBackend(executionMode);
            if (NativeWindow is not null)
            {
                fallback.OnSurfaceChanged(NativeWindow.PhysicalWidth, NativeWindow.PhysicalHeight, NativeWindow.ScaleFactor);
                _attachedBackend = fallback;
            }
            return fallback;
        }

        return CreateRenderBackend(
            factory,
            new RenderBackendCreationOptions(
                ExecutionMode: executionMode,
                Fonts: fontOptions));
    }

    private sealed class UnconfiguredHeadlessBackend(RenderExecutionMode executionMode) : IRenderBackend
    {
        private int _submittedFrames;

        public string BackendName => "Headless";
        public RenderExecutionMode ExecutionMode { get; private set; } = executionMode;
        public int SubmittedFrames => _submittedFrames;
        public int SurfacePhysicalWidth { get; private set; }
        public int SurfacePhysicalHeight { get; private set; }
        public float SurfaceScaleFactor { get; private set; } = 1f;

        public void SetExecutionMode(RenderExecutionMode mode) => ExecutionMode = mode;

        public void OnSurfaceChanged(int physicalWidth, int physicalHeight, float scaleFactor)
        {
            SurfacePhysicalWidth = Math.Max(0, physicalWidth);
            SurfacePhysicalHeight = Math.Max(0, physicalHeight);
            SurfaceScaleFactor = scaleFactor > 0f ? scaleFactor : 1f;
        }

        public void SubmitFrame(DisplayList displayList, float viewportWidth, float viewportHeight, float scaleFactor)
            => Interlocked.Increment(ref _submittedFrames);

        public GpuCacheStats GetCacheStats() => default;
        public void Dispose() { }
    }

    /// <summary>
    /// Creates an <see cref="IRenderBackend"/> via <paramref name="factory"/> attached to this host's native OS surface
    /// and kept in sync with window resizes and teardown.
    /// </summary>
    public IRenderBackend CreateRenderBackend(IWowUIRenderBackendFactory factory, in RenderBackendCreationOptions options)
    {
        ArgumentNullException.ThrowIfNull(factory);
        ObjectDisposedException.ThrowIf(_disposed, this);

        NativeRenderSurface surface;
        var forwardInitialSizeForCustomWindow = false;
        if (Window is not null && OperatingSystem.IsWindows())
        {
            var backingW = Window.IsDirectCompositionActive ? Window.BackingPhysicalWidth : 0;
            var backingH = Window.IsDirectCompositionActive ? Window.BackingPhysicalHeight : 0;
            var win32Desc = new Win32RenderSurface(
                Window.HInstance,
                Window.Hwnd,
                Window.PresentationHwnd,
                Window.IsDirectCompositionActive);
            surface = NativeRenderSurface.CreateWin32(
                in win32Desc,
                Window.PhysicalWidth,
                Window.PhysicalHeight,
                Window.ScaleFactor,
                backingW,
                backingH);
        }
        else if (NativeWindow is MacOsNativeWindow macWindow && OperatingSystem.IsMacOS())
        {
            var drawableSource = macWindow.CreateMetalDrawableSource();
            _surfaceProvider?.Dispose();
            _surfaceProvider = drawableSource;
            surface = NativeRenderSurface.CreateMetal(
                drawableSource,
                macWindow.PhysicalWidth,
                macWindow.PhysicalHeight,
                macWindow.ScaleFactor);
        }
        else if (NativeWindow is LinuxWaylandWindow wlWindow && OperatingSystem.IsLinux())
        {
            var vkProvider = wlWindow.CreateVulkanSurfaceProvider();
            _surfaceProvider?.Dispose();
            _surfaceProvider = vkProvider;
            surface = NativeRenderSurface.CreateVulkan(
                vkProvider,
                wlWindow.PhysicalWidth,
                wlWindow.PhysicalHeight,
                wlWindow.ScaleFactor);
        }
        else if (NativeWindow is LinuxX11Window x11Window && OperatingSystem.IsLinux())
        {
            var vkProvider = x11Window.CreateVulkanSurfaceProvider();
            _surfaceProvider?.Dispose();
            _surfaceProvider = vkProvider;
            surface = NativeRenderSurface.CreateVulkan(
                vkProvider,
                x11Window.PhysicalWidth,
                x11Window.PhysicalHeight,
                x11Window.ScaleFactor);
        }
        else if (NativeWindow is not null)
        {
            surface = NativeRenderSurface.CreateHeadless(
                NativeWindow.PhysicalWidth,
                NativeWindow.PhysicalHeight,
                NativeWindow.ScaleFactor);
            forwardInitialSizeForCustomWindow = true;
        }
        else
        {
            var physW = Math.Max(1, (int)MathF.Round(CurrentMetrics.LogicalWidth * CurrentMetrics.ScaleFactor));
            var physH = Math.Max(1, (int)MathF.Round(CurrentMetrics.LogicalHeight * CurrentMetrics.ScaleFactor));
            surface = NativeRenderSurface.CreateHeadless(physW, physH, CurrentMetrics.ScaleFactor);
        }

        var backend = factory.CreateBackend(in surface, in options);
        if (NativeWindow is not null)
        {
            if (forwardInitialSizeForCustomWindow)
            {
                backend.OnSurfaceChanged(NativeWindow.PhysicalWidth, NativeWindow.PhysicalHeight, NativeWindow.ScaleFactor);
            }
            _attachedBackend = backend;
        }

        return backend;
    }

    public void RequestAnimationFrame(Action onFrame) => onFrame();

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;

        _attachedBackend = null;
        _surfaceProvider?.Dispose();
        _surfaceProvider = null;
        Notifications.Dispose();
        SystemTray.Dispose();
        (SecureStorage as IDisposable)?.Dispose();
        _disposableImeBridge?.Dispose();
        AccessibilityBridge.Dispose();
        NativeWindow?.Dispose();
    }
}
