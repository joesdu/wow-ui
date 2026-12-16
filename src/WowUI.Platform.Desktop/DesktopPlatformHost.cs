using WowUI.Core;
using WowUI.Platform.Abstractions;
using WowUI.Rendering.Abstractions;
using WowUI.Rendering.Impeller;

namespace WowUI.Platform.Desktop;

/// <summary>
/// Desktop platform host supporting both headless testing and real Win32 + Avalonia.NImpeller Vulkan GPU windows.
/// </summary>
public sealed class DesktopPlatformHost : IPlatformHost
{
    private readonly Win32NativeWindow? _window;
    private readonly IClipboard _clipboard;
    private ImpellerRenderBackend? _attachedBackend;

    public DesktopPlatformHost(float width = 1280f, float height = 720f, float scaleFactor = 1f)
    {
        _clipboard = new InMemoryClipboard();
        CurrentMetrics = new WindowMetrics(width, height, scaleFactor, new SafeAreaInsets(0, 0, 0, 0));
    }

    private DesktopPlatformHost(Win32NativeWindow window)
    {
        _window = window;
        _clipboard = OperatingSystem.IsWindows() ? new Win32Clipboard(window.Hwnd) : new InMemoryClipboard();
        CurrentMetrics = new WindowMetrics(window.LogicalWidth, window.LogicalHeight, window.ScaleFactor, new SafeAreaInsets(0, 0, 0, 0));
        window.Resized += (physW, physH, scale) =>
        {
            CurrentMetrics = new WindowMetrics(window.LogicalWidth, window.LogicalHeight, scale, new SafeAreaInsets(0, 0, 0, 0));
            if (_attachedBackend is { IsDisposed: false } backend)
            {
                backend.OnSurfaceChanged(physW, physH, scale);
            }
        };
    }

    public static DesktopPlatformHost CreateNativeWindow(string title, int logicalWidth = 960, int logicalHeight = 640)
    {
        var window = new Win32NativeWindow(title, logicalWidth, logicalHeight);
        return new DesktopPlatformHost(window);
    }

    public Win32NativeWindow? Window => _window;
    public IClipboard Clipboard => _clipboard;

    public TargetPlatformKind Platform =>
        OperatingSystem.IsMacOS() ? TargetPlatformKind.MacOS :
        OperatingSystem.IsLinux() ? TargetPlatformKind.Linux :
        TargetPlatformKind.Windows;

    public RenderExecutionMode PreferredExecutionMode => RenderExecutionMode.DualThreadPipelined;
    public WindowMetrics CurrentMetrics { get; private set; }

    public IRenderBackend CreateRenderBackend()
    {
        var backend = new ImpellerRenderBackend(ImpellerGraphicsApi.Auto, PreferredExecutionMode);
        if (_window is not null && OperatingSystem.IsWindows())
        {
            backend.AttachWin32VulkanWindow(_window.HInstance, _window.Hwnd, _window.PhysicalWidth, _window.PhysicalHeight, _window.ScaleFactor);
            _attachedBackend = backend;
        }
        return backend;
    }

    public void RequestAnimationFrame(Action onFrame) => onFrame();

    public void Dispose()
    {
        _attachedBackend = null;
        _window?.Dispose();
    }
}
