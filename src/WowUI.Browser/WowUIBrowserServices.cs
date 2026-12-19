using WowUI.Core;
using WowUI.Hosting;
using WowUI.Platform.Abstractions;
using WowUI.Platform.Browser;

namespace WowUI.Browser;

/// <summary>
/// Platform services of the active browser UI session, resolvable from dependency injection.
/// </summary>
public interface IWowUIBrowserServices
{
    /// <summary>True while a browser UI session is active.</summary>
    bool IsRunning { get; }

    WowUIBrowserSession Session { get; }
    WowUIContext Context { get; }
    BrowserPlatformHost Platform { get; }
    IClipboard Clipboard { get; }
    IFileDialogService FileDialogs { get; }
    BrowserImeBridge ImeBridge { get; }
    BrowserAriaBridge AriaBridge { get; }
    BrowserFontLoader FontLoader { get; }
    INotificationCenter Notifications { get; }
    IUiDispatcher Dispatcher { get; }
}

internal sealed class WowUIBrowserServices : IWowUIBrowserServices
{
    private WowUIBrowserSession? _session;

    public bool IsRunning => _session is not null;

    public WowUIBrowserSession Session => _session
        ?? throw new InvalidOperationException("The WowUI browser session is not running yet. Resolve browser services after CreateSession() or Run() starts.");

    public WowUIContext Context => Session.Context;
    public BrowserPlatformHost Platform => Session.Platform;
    public IClipboard Clipboard => Session.Platform.Clipboard;
    public IFileDialogService FileDialogs => Session.Platform.FileDialogs;
    public BrowserImeBridge ImeBridge => Session.Platform.ImeBridge;
    public BrowserAriaBridge AriaBridge => Session.Platform.AriaBridge;
    public BrowserFontLoader FontLoader => Session.Platform.FontLoader;
    public INotificationCenter Notifications => Session.Platform.Notifications;
    public IUiDispatcher Dispatcher => Session.Dispatcher;

    internal void Attach(WowUIBrowserSession session) => _session = session;

    internal void Detach(WowUIBrowserSession session)
    {
        if (ReferenceEquals(_session, session)) _session = null;
    }
}
