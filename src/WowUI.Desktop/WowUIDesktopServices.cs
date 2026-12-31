using WowUI.Core;
using WowUI.Hosting;
using WowUI.Platform.Abstractions;

namespace WowUI.Desktop;

/// <summary>
/// Platform services of the running desktop window, resolvable from dependency injection
/// (for example as a constructor parameter of the root component or a view model).
/// </summary>
/// <remarks>
/// <see cref="IClipboard"/>, <see cref="IFileDialogService"/>, <see cref="IUiDispatcher"/>,
/// <see cref="IWowUIWindowManager"/> and <see cref="WowUIContext"/> are also registered directly.
/// The remaining members are reachable only through this facade so the DI container never disposes
/// window-owned objects. Members throw <see cref="InvalidOperationException"/> before the window is created.
/// </remarks>
public interface IWowUIDesktopServices
{
    /// <summary>True while a window session is running.</summary>
    bool IsRunning { get; }

    WowUIDesktopSession Session { get; }
    WowUIContext Context { get; }
    IWindowChromeController Window { get; }
    IClipboard Clipboard { get; }
    IImeBridge ImeBridge { get; }
    IAccessibilityBridge Accessibility { get; }
    ISystemTrayIcon SystemTray { get; }
    INotificationCenter Notifications { get; }
    IFileDialogService FileDialogs { get; }
    ISecureStorage SecureStorage { get; }
    IUiDispatcher Dispatcher { get; }
    IWowUIWindowManager Windows { get; }
    IWowUIDeveloperTools? DeveloperTools { get; }

    /// <summary>
    /// Gets or sets the active window's target frame rate cap (<c>0</c> = VSync, <c>&gt; 0</c> = manual FPS lock,
    /// <c>-1</c> = uncapped). Updates the render loop and swapchain present mode immediately when running.
    /// </summary>
    int TargetFps { get; set; }
}

internal sealed class WowUIDesktopServices(WowUIDesktopWindowManager windows, WowUIDesktopOptions options) : IWowUIDesktopServices
{
    private WowUIDesktopSession? _session;

    public bool IsRunning => _session is not null;

    public WowUIDesktopSession Session => _session
        ?? throw new InvalidOperationException("The WowUI desktop window is not running yet. Resolve window services from the root component or after Run() started.");

    public WowUIContext Context => Session.Context;
    public IWindowChromeController Window => Session.Window;
    public IClipboard Clipboard => Session.Platform.Clipboard;
    public IImeBridge ImeBridge => Session.Platform.ImeBridge;
    public IAccessibilityBridge Accessibility => Session.Platform.AccessibilityBridge;
    public ISystemTrayIcon SystemTray => Session.Platform.SystemTray;
    public INotificationCenter Notifications => Session.Platform.Notifications;
    public IFileDialogService FileDialogs => Session.FileDialogs;
    public ISecureStorage SecureStorage => Session.SecureStorage;
    public IUiDispatcher Dispatcher => Session.Dispatcher;
    public IWowUIWindowManager Windows { get; } = windows;
    public IWowUIDeveloperTools? DeveloperTools => Session.DeveloperTools;

    public int TargetFps
    {
        get => _session is not null ? _session.TargetFps : options.TargetFps;
        set
        {
            if (_session is not null)
            {
                _session.TargetFps = value;
            }
            else
            {
                options.TargetFps = WowUIDesktopOptions.NormalizeTargetFps(value);
            }
        }
    }

    internal void Attach(WowUIDesktopSession session) => _session = session;

    internal void Detach(WowUIDesktopSession session)
    {
        if (ReferenceEquals(_session, session)) _session = null;
    }
}
