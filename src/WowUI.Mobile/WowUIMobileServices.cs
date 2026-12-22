using WowUI.Core;
using WowUI.Hosting;
using WowUI.Platform.Abstractions;
using WowUI.Platform.Mobile;

namespace WowUI.Mobile;

/// <summary>
/// Platform services of the active mobile UI session, resolvable from dependency injection.
/// </summary>
public interface IWowUIMobileServices
{
    /// <summary>True while a mobile UI session is active.</summary>
    bool IsRunning { get; }

    WowUIMobileSession Session { get; }
    WowUIContext Context { get; }
    MobilePlatformHost Platform { get; }
    TouchInputRouter TouchRouter { get; }
    IClipboard Clipboard { get; }
    IAccessibilityBridge Accessibility { get; }
    INotificationCenter Notifications { get; }
    IMobilePermissionService Permissions { get; }
    IUiDispatcher Dispatcher { get; }
}

internal sealed class WowUIMobileServices : IWowUIMobileServices
{
    private WowUIMobileSession? _session;

    public bool IsRunning => _session is not null;

    public WowUIMobileSession Session => _session
        ?? throw new InvalidOperationException("The WowUI mobile session is not running yet. Resolve mobile services after CreateSession() or Run() starts.");

    public WowUIContext Context => Session.Context;
    public MobilePlatformHost Platform => Session.Platform;
    public TouchInputRouter TouchRouter => Session.TouchRouter;
    public IClipboard Clipboard => Session.Platform.Clipboard;
    public IAccessibilityBridge Accessibility => Session.Platform.AccessibilityBridge;
    public INotificationCenter Notifications => Session.Platform.Notifications;
    public IMobilePermissionService Permissions => Session.Platform.Permissions;
    public IUiDispatcher Dispatcher => Session.Dispatcher;

    internal void Attach(WowUIMobileSession session) => _session = session;

    internal void Detach(WowUIMobileSession session)
    {
        if (ReferenceEquals(_session, session)) _session = null;
    }
}
