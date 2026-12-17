using System.Diagnostics;
using System.Text;
using WowUI.Platform.Abstractions;

namespace WowUI.Platform.Desktop.MacOs;

/// <summary>Native macOS delivery path selected by <see cref="MacOsNotificationCenter"/>.</summary>
public enum MacOsNotificationBackend : byte
{
    None = 0,
    UserNotificationsFramework = 1,
    AppleScriptFallback = 2
}

/// <summary>Testable driver contract abstracting macOS <c>UNUserNotificationCenter</c> / <c>osascript</c> / <c>NSDockTile</c>.</summary>
public interface IMacOsNotificationDriver : IDisposable
{
    MacOsNotificationBackend ActiveBackend { get; }
    NotificationPermissionStatus RequestPermission();
    bool Deliver(string id, NotificationRequest request, out string? error);
    bool RemoveDelivered(string id);
    void RemoveAllDelivered();
    bool SetDockBadge(string? label);
}

/// <summary>
/// Pure Native AOT macOS Notification Center (<see cref="INotificationCenter"/>).
/// Uses <c>UNUserNotificationCenter</c> directly via <see cref="ObjCRuntime"/> when running inside a bundled <c>.app</c>,
/// automatically falls back to <c>/usr/bin/osascript</c> (<c>display notification</c>) for unbundled CLI binaries,
/// and updates the macOS Dock icon badge via <c>NSApplication.dockTile.badgeLabel</c>.
/// </summary>
public sealed class MacOsNotificationCenter : INotificationCenter
{
    private readonly IMacOsNotificationDriver? _driver;
    private readonly HashSet<string> _deliveredIds = new(StringComparer.Ordinal);
    private NotificationPermissionStatus _permission;
    private int _badgeCount;
    private bool _disposed;

    public MacOsNotificationCenter(IMacOsNotificationDriver? driver = null)
    {
        _driver = driver ?? (OperatingSystem.IsMacOS() ? new NativeMacOsNotificationDriver() : null);
        _permission = _driver is not null ? NotificationPermissionStatus.NotDetermined : NotificationPermissionStatus.Unsupported;
    }

    public bool IsSupported => _driver is not null || OperatingSystem.IsMacOS();
    public NotificationPermissionStatus PermissionStatus => _permission;
    public MacOsNotificationBackend ActiveBackend => _driver?.ActiveBackend ?? MacOsNotificationBackend.None;
    public int BadgeCount => _badgeCount;

    public event Action<NotificationActivatedEvent>? Activated;
    public event Action<NotificationDismissedEvent>? Dismissed;

    public ValueTask<NotificationPermissionStatus> RequestPermissionAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (_disposed || _driver is null)
        {
            return ValueTask.FromResult(NotificationPermissionStatus.Unsupported);
        }

        _permission = _driver.RequestPermission();
        return ValueTask.FromResult(_permission);
    }

    public ValueTask<NotificationResult> ShowAsync(NotificationRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        cancellationToken.ThrowIfCancellationRequested();

        var id = request.ResolveId();
        if (_disposed || _driver is null)
        {
            return ValueTask.FromResult(new NotificationResult(false, id, "macOS notification driver is unavailable."));
        }

        if (_permission == NotificationPermissionStatus.Denied)
        {
            return ValueTask.FromResult(new NotificationResult(false, id, "macOS notification permission denied."));
        }

        if (_driver.Deliver(id, request, out var error))
        {
            if (_permission is NotificationPermissionStatus.Unknown or NotificationPermissionStatus.NotDetermined)
            {
                _permission = NotificationPermissionStatus.Granted;
            }
            _deliveredIds.Add(id);
            if (request.BadgeCount.HasValue)
            {
                _ = SetBadgeCount(request.BadgeCount.Value);
            }
            return ValueTask.FromResult(new NotificationResult(true, id));
        }

        return ValueTask.FromResult(new NotificationResult(false, id, error ?? "Failed to deliver macOS notification."));
    }

    public bool Dismiss(string notificationId)
    {
        if (_disposed || _driver is null || string.IsNullOrWhiteSpace(notificationId)) return false;
        if (!_deliveredIds.Remove(notificationId)) return false;
        _ = _driver.RemoveDelivered(notificationId);
        Dismissed?.Invoke(new NotificationDismissedEvent(notificationId, NotificationDismissReason.ApplicationHidden));
        return true;
    }

    public void ClearAll()
    {
        if (_disposed || _driver is null) return;
        var ids = new List<string>(_deliveredIds);
        _deliveredIds.Clear();
        _driver.RemoveAllDelivered();
        for (var i = 0; i < ids.Count; i++)
        {
            Dismissed?.Invoke(new NotificationDismissedEvent(ids[i], NotificationDismissReason.ApplicationHidden));
        }
    }

    public bool SetBadgeCount(int count)
    {
        if (_disposed || _driver is null) return false;
        _badgeCount = Math.Max(0, count);
        var label = _badgeCount > 0 ? _badgeCount.ToString(System.Globalization.CultureInfo.InvariantCulture) : string.Empty;
        return _driver.SetDockBadge(label);
    }

    /// <summary>Raises <see cref="Activated"/> when a native macOS delegate reports user notification activation.</summary>
    public void NotifyActivated(string notificationId, string? actionId = null)
    {
        if (!_disposed && !string.IsNullOrWhiteSpace(notificationId))
        {
            Activated?.Invoke(new NotificationActivatedEvent(notificationId, actionId));
        }
    }

    /// <summary>Builds an escaped AppleScript <c>display notification</c> command for unbundled macOS binaries (unit-testable on any OS).</summary>
    public static string BuildAppleScript(NotificationRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        var sb = new StringBuilder(160);
        sb.Append("display notification \"").Append(EscapeAppleScript(request.Body)).Append('"');
        if (!string.IsNullOrEmpty(request.Title))
        {
            sb.Append(" with title \"").Append(EscapeAppleScript(request.Title)).Append('"');
        }
        if (!string.IsNullOrWhiteSpace(request.Subtitle))
        {
            sb.Append(" subtitle \"").Append(EscapeAppleScript(request.Subtitle)).Append('"');
        }
        if (!request.Silent)
        {
            sb.Append(" sound name \"default\"");
        }
        return sb.ToString();
    }

    private static string EscapeAppleScript(string text)
        => text.Replace("\\", "\\\\", StringComparison.Ordinal)
               .Replace("\"", "\\\"", StringComparison.Ordinal)
               .Replace("\r", " ", StringComparison.Ordinal)
               .Replace("\n", " ", StringComparison.Ordinal);

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _deliveredIds.Clear();
        _driver?.Dispose();
    }

    private sealed class NativeMacOsNotificationDriver : IMacOsNotificationDriver
    {
        private const nuint UNAuthorizationOptionBadge = 1u << 0;
        private const nuint UNAuthorizationOptionSound = 1u << 1;
        private const nuint UNAuthorizationOptionAlert = 1u << 2;

        private readonly bool _hasBundleIdentifier;

        public NativeMacOsNotificationDriver()
        {
            if (OperatingSystem.IsMacOS())
            {
                ObjCRuntime.EnsureFrameworksLoaded();
                var pool = ObjCRuntime.PushAutoreleasePool();
                try
                {
                    var bundleCls = ObjCRuntime.GetClass("NSBundle");
                    var mainBundle = ObjCRuntime.SendIntPtr(bundleCls, ObjCRuntime.Sel("mainBundle"));
                    var bundleId = mainBundle != 0 ? ObjCRuntime.SendIntPtr(mainBundle, ObjCRuntime.Sel("bundleIdentifier")) : 0;
                    _hasBundleIdentifier = bundleId != 0 && !string.IsNullOrEmpty(ObjCRuntime.ReadNSString(bundleId));
                }
                finally
                {
                    ObjCRuntime.PopAutoreleasePool(pool);
                }
            }
        }

        public MacOsNotificationBackend ActiveBackend
            => _hasBundleIdentifier ? MacOsNotificationBackend.UserNotificationsFramework : MacOsNotificationBackend.AppleScriptFallback;

        public NotificationPermissionStatus RequestPermission()
        {
            if (!OperatingSystem.IsMacOS()) return NotificationPermissionStatus.Unsupported;
            if (!_hasBundleIdentifier) return NotificationPermissionStatus.Granted;

            var pool = ObjCRuntime.PushAutoreleasePool();
            try
            {
                var center = GetUserNotificationCenter();
                if (center != 0)
                {
                    var options = UNAuthorizationOptionAlert | UNAuthorizationOptionSound | UNAuthorizationOptionBadge;
                    ObjCRuntime.SendVoid(center, ObjCRuntime.Sel("requestAuthorizationWithOptions:completionHandler:"), options, 0);
                    return NotificationPermissionStatus.Granted;
                }
            }
            finally
            {
                ObjCRuntime.PopAutoreleasePool(pool);
            }

            return NotificationPermissionStatus.Unknown;
        }

        public bool Deliver(string id, NotificationRequest request, out string? error)
        {
            error = null;
            if (!OperatingSystem.IsMacOS())
            {
                error = "Requires macOS.";
                return false;
            }

            if (_hasBundleIdentifier && TryDeliverUserNotification(id, request))
            {
                return true;
            }

            return TryDeliverAppleScript(BuildAppleScript(request), out error);
        }

        public bool RemoveDelivered(string id)
        {
            if (!OperatingSystem.IsMacOS() || !_hasBundleIdentifier) return true;
            var pool = ObjCRuntime.PushAutoreleasePool();
            try
            {
                var center = GetUserNotificationCenter();
                if (center == 0) return false;
                var nsArrayCls = ObjCRuntime.GetClass("NSArray");
                var arr = ObjCRuntime.SendIntPtr(nsArrayCls, ObjCRuntime.Sel("arrayWithObject:"), ObjCRuntime.CreateNSString(id));
                if (arr != 0)
                {
                    ObjCRuntime.SendVoid(center, ObjCRuntime.Sel("removeDeliveredNotificationsWithIdentifiers:"), arr);
                }
                return true;
            }
            finally
            {
                ObjCRuntime.PopAutoreleasePool(pool);
            }
        }

        public void RemoveAllDelivered()
        {
            if (!OperatingSystem.IsMacOS() || !_hasBundleIdentifier) return;
            var pool = ObjCRuntime.PushAutoreleasePool();
            try
            {
                var center = GetUserNotificationCenter();
                if (center != 0)
                {
                    ObjCRuntime.SendVoid(center, ObjCRuntime.Sel("removeAllDeliveredNotifications"));
                }
            }
            finally
            {
                ObjCRuntime.PopAutoreleasePool(pool);
            }
        }

        public bool SetDockBadge(string? label)
        {
            if (!OperatingSystem.IsMacOS()) return false;
            var pool = ObjCRuntime.PushAutoreleasePool();
            try
            {
                var nsAppCls = ObjCRuntime.GetClass("NSApplication");
                var app = ObjCRuntime.SendIntPtr(nsAppCls, ObjCRuntime.Sel("sharedApplication"));
                var dockTile = app != 0 ? ObjCRuntime.SendIntPtr(app, ObjCRuntime.Sel("dockTile")) : 0;
                if (dockTile == 0) return false;
                ObjCRuntime.SendVoid(dockTile, ObjCRuntime.Sel("setBadgeLabel:"), ObjCRuntime.CreateNSString(label ?? string.Empty));
                return true;
            }
            finally
            {
                ObjCRuntime.PopAutoreleasePool(pool);
            }
        }

        private static nint GetUserNotificationCenter()
        {
            var cls = ObjCRuntime.GetClass("UNUserNotificationCenter");
            return cls != 0 ? ObjCRuntime.SendIntPtr(cls, ObjCRuntime.Sel("currentNotificationCenter")) : 0;
        }

        private static bool TryDeliverUserNotification(string id, NotificationRequest request)
        {
            var pool = ObjCRuntime.PushAutoreleasePool();
            try
            {
                var center = GetUserNotificationCenter();
                var contentCls = ObjCRuntime.GetClass("UNMutableNotificationContent");
                var reqCls = ObjCRuntime.GetClass("UNNotificationRequest");
                if (center == 0 || contentCls == 0 || reqCls == 0) return false;

                var content = ObjCRuntime.SendIntPtr(ObjCRuntime.SendIntPtr(contentCls, ObjCRuntime.Sel("alloc")), ObjCRuntime.Sel("init"));
                if (content == 0) return false;
                try
                {
                    ObjCRuntime.SendVoid(content, ObjCRuntime.Sel("setTitle:"), ObjCRuntime.CreateNSString(request.Title));
                    ObjCRuntime.SendVoid(content, ObjCRuntime.Sel("setBody:"), ObjCRuntime.CreateNSString(request.Body));
                    if (!string.IsNullOrWhiteSpace(request.Subtitle))
                    {
                        ObjCRuntime.SendVoid(content, ObjCRuntime.Sel("setSubtitle:"), ObjCRuntime.CreateNSString(request.Subtitle));
                    }
                    if (!string.IsNullOrWhiteSpace(request.Group))
                    {
                        ObjCRuntime.SendVoid(content, ObjCRuntime.Sel("setThreadIdentifier:"), ObjCRuntime.CreateNSString(request.Group));
                    }
                    if (!request.Silent)
                    {
                        var soundCls = ObjCRuntime.GetClass("UNNotificationSound");
                        var defaultSound = soundCls != 0 ? ObjCRuntime.SendIntPtr(soundCls, ObjCRuntime.Sel("defaultSound")) : 0;
                        if (defaultSound != 0)
                        {
                            ObjCRuntime.SendVoid(content, ObjCRuntime.Sel("setSound:"), defaultSound);
                        }
                    }

                    var unRequest = ObjCRuntime.SendIntPtr(
                        reqCls,
                        ObjCRuntime.Sel("requestWithIdentifier:content:trigger:"),
                        ObjCRuntime.CreateNSString(id),
                        content,
                        0);
                    if (unRequest == 0) return false;

                    ObjCRuntime.SendVoid(center, ObjCRuntime.Sel("addNotificationRequest:withCompletionHandler:"), unRequest, 0);
                    return true;
                }
                finally
                {
                    ObjCRuntime.Release(content);
                }
            }
            finally
            {
                ObjCRuntime.PopAutoreleasePool(pool);
            }
        }

        private static bool TryDeliverAppleScript(string script, out string? error)
        {
            error = null;
            try
            {
                var psi = new ProcessStartInfo
                {
                    FileName = "/usr/bin/osascript",
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    UseShellExecute = false,
                    CreateNoWindow = true
                };
                psi.ArgumentList.Add("-e");
                psi.ArgumentList.Add(script);
                using var proc = Process.Start(psi);
                if (proc is null)
                {
                    error = "Failed to launch /usr/bin/osascript.";
                    return false;
                }
                if (!proc.WaitForExit(3000))
                {
                    try { proc.Kill(); } catch { /* best effort */ }
                    error = "osascript timed out.";
                    return false;
                }
                if (proc.ExitCode != 0)
                {
                    error = proc.StandardError.ReadToEnd().Trim();
                    return false;
                }
                return true;
            }
            catch (Exception ex)
            {
                error = ex.Message;
                return false;
            }
        }

        public void Dispose() { }
    }
}
