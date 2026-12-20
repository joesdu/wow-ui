using WowUI.Core;
using WowUI.Platform.Abstractions;
using WowUI.Platform.Desktop.Linux;
using WowUI.Platform.Desktop.MacOs;
using WowUI.Rendering.Abstractions;
using WowUI.Rendering.Impeller;

namespace WowUI.Platform.Desktop;

/// <summary>
/// Cross-platform desktop platform host supporting headless testing and pure-native GPU windows across
/// Windows (Win32 + Vulkan), macOS (Cocoa + CAMetalLayer + Metal), and Linux (Wayland/X11 + Vulkan).
/// </summary>
public sealed class DesktopPlatformHost : IPlatformHost
{
    private readonly INativeDesktopWindow? _nativeWindow;
    private readonly Win32NativeWindow? _win32Window;
    private readonly IClipboard _clipboard;
    private readonly IImeBridge _imeBridge;
    private readonly IAccessibilityBridge _accessibilityBridge;
    private readonly ISystemTrayIcon _systemTray;
    private readonly INotificationCenter _notifications;
    private readonly IFileDialogService _fileDialogs;
    private readonly UiDispatcher _dispatcher;
    private readonly IDisposable? _disposableImeBridge;
    private IDisposable? _surfaceProvider;
    private ImpellerRenderBackend? _attachedBackend;
    private bool _disposed;

    public DesktopPlatformHost(float width = 1280f, float height = 720f, float scaleFactor = 1f)
    {
        _clipboard = new InMemoryClipboard();
        _imeBridge = new InMemoryImeBridge();
        _accessibilityBridge = new InMemoryAccessibilityBridge();
        _systemTray = new InMemorySystemTrayIcon();
        _notifications = new InMemoryNotificationCenter();
        _fileDialogs = new InMemoryFileDialogService();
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
        IFileDialogService fileDialogs)
    {
        _nativeWindow = window;
        _win32Window = window as Win32NativeWindow;
        _clipboard = clipboard;
        _imeBridge = imeBridge;
        _accessibilityBridge = accessibilityBridge;
        _systemTray = systemTray;
        _notifications = notifications;
        _fileDialogs = fileDialogs;
        _dispatcher = new UiDispatcher(wakeUiLoop: window.PostWakeUp, uiThreadId: window.UiThreadId);
        _disposableImeBridge = imeBridge as IDisposable;

        CurrentMetrics = new WindowMetrics(window.LogicalWidth, window.LogicalHeight, window.ScaleFactor, new SafeAreaInsets(0, 0, 0, 0));
        window.Resized += (physW, physH, scale) =>
        {
            CurrentMetrics = new WindowMetrics(window.LogicalWidth, window.LogicalHeight, scale, new SafeAreaInsets(0, 0, 0, 0));
            if (_attachedBackend is { IsDisposed: false } backend)
            {
                if (_win32Window is { IsDirectCompositionActive: true } win32)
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
            if (_attachedBackend is { IsDisposed: false } backend)
            {
                backend.DetachSurfaceKeepContext();
            }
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
                new Win32FileDialogService(win32.Hwnd));
        }

        if (OperatingSystem.IsMacOS())
        {
            var macWindow = new MacOsNativeWindow(title, logicalWidth, logicalHeight, options);
            return new DesktopPlatformHost(
                macWindow,
                new MacOsClipboard(),
                new MacOsImeBridge(macWindow),
                new MacOsAccessibilityBridge(),
                new MacOsSystemTrayIcon(title),
                new MacOsNotificationCenter(),
                new MacOsFileDialogService());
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
                    new LinuxFileDialogService());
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
                    new LinuxFileDialogService());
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
        IFileDialogService? fileDialogs = null)
    {
        ArgumentNullException.ThrowIfNull(window);
        return new DesktopPlatformHost(
            window,
            clipboard ?? new InMemoryClipboard(),
            imeBridge ?? new InMemoryImeBridge(),
            accessibilityBridge ?? new InMemoryAccessibilityBridge(),
            systemTray ?? new InMemorySystemTrayIcon(),
            notifications ?? new InMemoryNotificationCenter(),
            fileDialogs ?? new InMemoryFileDialogService());
    }

    /// <summary>Win32 window instance when running on Windows (preserved for Win32 API backwards compatibility).</summary>
    public Win32NativeWindow? Window => _win32Window;

    /// <summary>Unified cross-platform native desktop window instance across Windows, macOS, and Linux.</summary>
    public INativeDesktopWindow? NativeWindow => _nativeWindow;

    /// <summary>Active macOS <see cref="MacOsMetalDrawableSource"/> once <see cref="CreateRenderBackend"/> attaches Metal.</summary>
    public MacOsMetalDrawableSource? MetalDrawableSource => _surfaceProvider as MacOsMetalDrawableSource;

    public IClipboard Clipboard => _clipboard;
    public IImeBridge ImeBridge => _imeBridge;
    public IAccessibilityBridge AccessibilityBridge => _accessibilityBridge;
    public IUiDispatcher Dispatcher => _dispatcher;
    public ISystemTrayIcon SystemTray => _systemTray;
    public INotificationCenter Notifications => _notifications;
    public IFileDialogService FileDialogs => _fileDialogs;

    public TargetPlatformKind Platform =>
        _nativeWindow is not null ? _nativeWindow.Platform :
        OperatingSystem.IsMacOS() ? TargetPlatformKind.MacOS :
        OperatingSystem.IsLinux() ? TargetPlatformKind.Linux :
        TargetPlatformKind.Windows;

    public RenderExecutionMode PreferredExecutionMode => RenderExecutionMode.DualThreadPipelined;
    public WindowMetrics CurrentMetrics { get; private set; }

    public IRenderBackend CreateRenderBackend() => CreateRenderBackend(PreferredExecutionMode, fontOptions: null);

    /// <summary>
    /// Creates an <see cref="ImpellerRenderBackend"/> with an explicit <paramref name="executionMode"/> and optional
    /// <paramref name="fontOptions"/>, attached to this host's native surface and kept in sync with window resizes.
    /// </summary>
    public IRenderBackend CreateRenderBackend(RenderExecutionMode executionMode, FontRegistryOptions? fontOptions)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        var backend = new ImpellerRenderBackend(ImpellerGraphicsApi.Auto, executionMode, fontOptions);
        if (_win32Window is not null && OperatingSystem.IsWindows())
        {
            var backingW = _win32Window.IsDirectCompositionActive ? _win32Window.BackingPhysicalWidth : 0;
            var backingH = _win32Window.IsDirectCompositionActive ? _win32Window.BackingPhysicalHeight : 0;
            backend.AttachWin32VulkanWindow(
                _win32Window.HInstance,
                _win32Window.PresentationHwnd,
                _win32Window.PhysicalWidth,
                _win32Window.PhysicalHeight,
                _win32Window.ScaleFactor,
                backingPhysicalWidth: backingW,
                backingPhysicalHeight: backingH);
            _attachedBackend = backend;
        }
        else if (_nativeWindow is MacOsNativeWindow macWindow && OperatingSystem.IsMacOS())
        {
            var drawableSource = macWindow.CreateMetalDrawableSource();
            _surfaceProvider?.Dispose();
            _surfaceProvider = drawableSource;
            backend.AttachMetalDrawableSource(
                drawableSource,
                macWindow.PhysicalWidth,
                macWindow.PhysicalHeight,
                macWindow.ScaleFactor);
            _attachedBackend = backend;
        }
        else if (_nativeWindow is LinuxWaylandWindow wlWindow && OperatingSystem.IsLinux())
        {
            var vkProvider = wlWindow.CreateVulkanSurfaceProvider();
            _surfaceProvider?.Dispose();
            _surfaceProvider = vkProvider;
            backend.AttachVulkanSurface(
                vkProvider,
                wlWindow.PhysicalWidth,
                wlWindow.PhysicalHeight,
                wlWindow.ScaleFactor);
            _attachedBackend = backend;
        }
        else if (_nativeWindow is LinuxX11Window x11Window && OperatingSystem.IsLinux())
        {
            var vkProvider = x11Window.CreateVulkanSurfaceProvider();
            _surfaceProvider?.Dispose();
            _surfaceProvider = vkProvider;
            backend.AttachVulkanSurface(
                vkProvider,
                x11Window.PhysicalWidth,
                x11Window.PhysicalHeight,
                x11Window.ScaleFactor);
            _attachedBackend = backend;
        }
        else if (_nativeWindow is not null)
        {
            // Keep resize forwarding wired for custom/test INativeDesktopWindow hosts.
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
        _notifications.Dispose();
        _systemTray.Dispose();
        _disposableImeBridge?.Dispose();
        _accessibilityBridge.Dispose();
        _nativeWindow?.Dispose();
    }
}
