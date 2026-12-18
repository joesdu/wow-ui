using WowUI.Platform.Abstractions;

namespace WowUI.Platform.Browser;

/// <summary>
/// WebAssembly browser notification center implementing <see cref="INotificationCenter"/> via the
/// standard browser Web Notifications API (<c>window.Notification</c>) and Navigator Badging API
/// (<c>navigator.setAppBadge</c>/<c>clearAppBadge</c>) bridged through <see cref="IBrowserJsHost"/>.
/// </summary>
public sealed class BrowserNotificationCenter : INotificationCenter
{
    private readonly IBrowserJsHost _jsHost;
    private readonly HashSet<string> _activeIds = new(StringComparer.Ordinal);
    private int _badgeCount;
    private bool _disposed;

    public BrowserNotificationCenter(IBrowserJsHost jsHost)
    {
        ArgumentNullException.ThrowIfNull(jsHost);
        _jsHost = jsHost;
    }

    public bool IsSupported => _jsHost.GetNotificationPermission() != NotificationPermissionStatus.Unsupported;
    public NotificationPermissionStatus PermissionStatus => _jsHost.GetNotificationPermission();
    public int BadgeCount => _badgeCount;

    public event Action<NotificationActivatedEvent>? Activated;
    public event Action<NotificationDismissedEvent>? Dismissed;

    public ValueTask<NotificationPermissionStatus> RequestPermissionAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (_disposed) return ValueTask.FromResult(NotificationPermissionStatus.Unsupported);
        return _jsHost.RequestNotificationPermissionAsync(cancellationToken);
    }

    public ValueTask<NotificationResult> ShowAsync(NotificationRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        cancellationToken.ThrowIfCancellationRequested();

        var id = request.ResolveId();
        if (_disposed)
        {
            return ValueTask.FromResult(new NotificationResult(false, id, "BrowserNotificationCenter has been disposed."));
        }

        var perm = _jsHost.GetNotificationPermission();
        if (perm == NotificationPermissionStatus.Unsupported)
        {
            return ValueTask.FromResult(new NotificationResult(false, id, "Web Notifications API is not supported in this browser."));
        }

        if (perm != NotificationPermissionStatus.Granted)
        {
            return ValueTask.FromResult(new NotificationResult(false, id, $"Browser notification permission is {perm}. Call RequestPermissionAsync() first."));
        }

        var ok = _jsHost.ShowNotification(id, request.Title, request.Body, request.IconPath, request.Silent);
        if (ok)
        {
            _activeIds.Add(id);
            if (request.BadgeCount.HasValue)
            {
                _ = SetBadgeCount(request.BadgeCount.Value);
            }
            return ValueTask.FromResult(new NotificationResult(true, id));
        }

        return ValueTask.FromResult(new NotificationResult(false, id, "Browser Notification constructor failed."));
    }

    public bool Dismiss(string notificationId)
    {
        if (_disposed || string.IsNullOrWhiteSpace(notificationId)) return false;
        if (!_activeIds.Remove(notificationId)) return false;
        _ = _jsHost.DismissNotification(notificationId);
        Dismissed?.Invoke(new NotificationDismissedEvent(notificationId, NotificationDismissReason.ApplicationHidden));
        return true;
    }

    public void ClearAll()
    {
        if (_disposed || _activeIds.Count == 0) return;
        var ids = new List<string>(_activeIds);
        _activeIds.Clear();
        _jsHost.ClearNotifications();
        for (var i = 0; i < ids.Count; i++)
        {
            Dismissed?.Invoke(new NotificationDismissedEvent(ids[i], NotificationDismissReason.ApplicationHidden));
        }
    }

    public bool SetBadgeCount(int count)
    {
        if (_disposed) return false;
        _badgeCount = Math.Max(0, count);
        return _jsHost.SetAppBadgeCount(_badgeCount);
    }

    /// <summary>Invoked by JS <c>notification.onclick</c> callback via <c>[JSExport]</c>.</summary>
    public void HandleJsActivated(string notificationId, string? actionId = null)
    {
        if (!_disposed && !string.IsNullOrWhiteSpace(notificationId))
        {
            Activated?.Invoke(new NotificationActivatedEvent(notificationId, actionId));
        }
    }

    /// <summary>Invoked by JS <c>notification.onclose</c> callback via <c>[JSExport]</c>.</summary>
    public void HandleJsDismissed(string notificationId, NotificationDismissReason reason = NotificationDismissReason.UserDismissed)
    {
        if (_disposed || string.IsNullOrWhiteSpace(notificationId)) return;
        if (!_activeIds.Remove(notificationId)) return;
        Dismissed?.Invoke(new NotificationDismissedEvent(notificationId, reason));
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _activeIds.Clear();
    }
}
