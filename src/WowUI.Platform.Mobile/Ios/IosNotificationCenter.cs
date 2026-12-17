using System.Runtime.InteropServices;
using WowUI.Platform.Abstractions;

namespace WowUI.Platform.Mobile.Ios;

/// <summary>Optional test/native adapter over iOS <c>UNUserNotificationCenter</c> and <c>UIApplication.applicationIconBadgeNumber</c>.</summary>
public interface IIosNotificationAdapter
{
    ValueTask<NotificationPermissionStatus> RequestAuthorizationAsync(CancellationToken cancellationToken = default);
    bool AddNotificationRequest(string identifier, NotificationRequest request);
    bool RemoveDelivered(string identifier);
    void RemoveAllDelivered();
    bool SetApplicationBadgeNumber(int count);
}

/// <summary>
/// iOS <c>UNUserNotificationCenter</c> implementation of <see cref="INotificationCenter"/> using pure-native
/// Objective-C runtime messaging via <see cref="IosObjcRuntime"/> when running on iOS, and a deterministic
/// in-memory fallback on non-iOS hosts.
/// </summary>
public sealed class IosNotificationCenter : INotificationCenter
{
    private const string UserNotificationsFramework = "/System/Library/Frameworks/UserNotifications.framework/UserNotifications";
    private const nuint UNAuthorizationOptionBadge = 1u << 0;
    private const nuint UNAuthorizationOptionSound = 1u << 1;
    private const nuint UNAuthorizationOptionAlert = 1u << 2;

    private static int s_frameworkLoaded;

    private readonly IIosNotificationAdapter? _adapter;
    private readonly InMemoryNotificationCenter _fallback = new();
    private readonly HashSet<string> _deliveredIds = new(StringComparer.Ordinal);
    private NotificationPermissionStatus _permission;
    private int _badgeCount;
    private bool _disposed;

    public IosNotificationCenter(IIosNotificationAdapter? adapter = null)
    {
        _adapter = adapter;
        _permission = adapter is not null || OperatingSystem.IsIOS()
            ? NotificationPermissionStatus.NotDetermined
            : NotificationPermissionStatus.Granted;

        _fallback.Activated += e => Activated?.Invoke(e);
        _fallback.Dismissed += e => Dismissed?.Invoke(e);
    }

    public bool UsesNativeUserNotifications => _adapter is null && OperatingSystem.IsIOS();
    public bool IsSupported => true;
    public NotificationPermissionStatus PermissionStatus => _adapter is not null || OperatingSystem.IsIOS() ? _permission : _fallback.PermissionStatus;
    public int BadgeCount => _adapter is not null || OperatingSystem.IsIOS() ? _badgeCount : _fallback.BadgeCount;

    public event Action<NotificationActivatedEvent>? Activated;
    public event Action<NotificationDismissedEvent>? Dismissed;

    public async ValueTask<NotificationPermissionStatus> RequestPermissionAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (_disposed) return NotificationPermissionStatus.Unsupported;

        if (_adapter is not null)
        {
            _permission = await _adapter.RequestAuthorizationAsync(cancellationToken).ConfigureAwait(false);
            return _permission;
        }

        if (OperatingSystem.IsIOS())
        {
            _permission = RequestNativeAuthorization();
            return _permission;
        }

        return await _fallback.RequestPermissionAsync(cancellationToken).ConfigureAwait(false);
    }

    public ValueTask<NotificationResult> ShowAsync(NotificationRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        cancellationToken.ThrowIfCancellationRequested();

        var id = request.ResolveId();
        if (_disposed)
        {
            return ValueTask.FromResult(new NotificationResult(false, id, "IosNotificationCenter has been disposed."));
        }

        if (_adapter is not null)
        {
            if (_permission == NotificationPermissionStatus.Denied)
            {
                return ValueTask.FromResult(new NotificationResult(false, id, "iOS notification permission denied."));
            }

            var ok = _adapter.AddNotificationRequest(id, request);
            if (ok)
            {
                _deliveredIds.Add(id);
                if (request.BadgeCount.HasValue) _ = SetBadgeCount(request.BadgeCount.Value);
            }
            return ValueTask.FromResult(ok
                ? new NotificationResult(true, id)
                : new NotificationResult(false, id, "iOS notification adapter rejected request."));
        }

        if (OperatingSystem.IsIOS())
        {
            var ok = DeliverNativeNotification(id, request);
            if (ok)
            {
                _deliveredIds.Add(id);
                if (request.BadgeCount.HasValue) _ = SetBadgeCount(request.BadgeCount.Value);
            }
            return ValueTask.FromResult(ok
                ? new NotificationResult(true, id)
                : new NotificationResult(false, id, "UNUserNotificationCenter delivery failed."));
        }

        return _fallback.ShowAsync(request, cancellationToken);
    }

    public bool Dismiss(string notificationId)
    {
        if (_disposed || string.IsNullOrWhiteSpace(notificationId)) return false;

        if (_adapter is not null)
        {
            if (!_deliveredIds.Remove(notificationId)) return false;
            _ = _adapter.RemoveDelivered(notificationId);
            Dismissed?.Invoke(new NotificationDismissedEvent(notificationId, NotificationDismissReason.ApplicationHidden));
            return true;
        }

        if (OperatingSystem.IsIOS())
        {
            if (!_deliveredIds.Remove(notificationId)) return false;
            RemoveNativeDelivered(notificationId);
            Dismissed?.Invoke(new NotificationDismissedEvent(notificationId, NotificationDismissReason.ApplicationHidden));
            return true;
        }

        return _fallback.Dismiss(notificationId);
    }

    public void ClearAll()
    {
        if (_disposed) return;

        if (_adapter is not null || OperatingSystem.IsIOS())
        {
            var ids = new List<string>(_deliveredIds);
            _deliveredIds.Clear();
            if (_adapter is not null) _adapter.RemoveAllDelivered();
            else RemoveAllNativeDelivered();
            for (var i = 0; i < ids.Count; i++)
            {
                Dismissed?.Invoke(new NotificationDismissedEvent(ids[i], NotificationDismissReason.ApplicationHidden));
            }
            return;
        }

        _fallback.ClearAll();
    }

    public bool SetBadgeCount(int count)
    {
        if (_disposed) return false;
        var clamped = Math.Max(0, count);

        if (_adapter is not null)
        {
            _badgeCount = clamped;
            return _adapter.SetApplicationBadgeNumber(clamped);
        }

        if (OperatingSystem.IsIOS())
        {
            _badgeCount = clamped;
            return SetNativeBadgeNumber(clamped);
        }

        return _fallback.SetBadgeCount(clamped);
    }

    /// <summary>Called by iOS <c>UNUserNotificationCenterDelegate.didReceiveNotificationResponse</c>.</summary>
    public void NotifyResponseReceived(string notificationId, string? actionIdentifier = null)
    {
        if (_disposed || string.IsNullOrWhiteSpace(notificationId)) return;
        var action = string.Equals(actionIdentifier, "com.apple.UNNotificationDefaultActionIdentifier", StringComparison.Ordinal)
            ? null
            : actionIdentifier;
        Activated?.Invoke(new NotificationActivatedEvent(notificationId, action));
    }

    private static void EnsureFrameworkLoaded()
    {
        if (Interlocked.Exchange(ref s_frameworkLoaded, 1) == 0 && OperatingSystem.IsIOS())
        {
            _ = NativeLibrary.TryLoad(UserNotificationsFramework, out _);
        }
    }

    private static nint CreateNSString(string text)
    {
        var cls = IosObjcRuntime.GetClass("NSString");
        return cls != 0 ? IosObjcRuntime.MsgSendNintUtf8(cls, IosObjcRuntime.RegisterSelector("stringWithUTF8String:"), text) : 0;
    }

    private static NotificationPermissionStatus RequestNativeAuthorization()
    {
        EnsureFrameworkLoaded();
        var pool = IosObjcRuntime.AutoreleasePoolPush();
        try
        {
            var centerCls = IosObjcRuntime.GetClass("UNUserNotificationCenter");
            var center = centerCls != 0 ? IosObjcRuntime.MsgSendNint(centerCls, IosObjcRuntime.RegisterSelector("currentNotificationCenter")) : 0;
            if (center == 0) return NotificationPermissionStatus.Unsupported;
            IosObjcRuntime.MsgSendVoidNuintNint(
                center,
                IosObjcRuntime.RegisterSelector("requestAuthorizationWithOptions:completionHandler:"),
                UNAuthorizationOptionAlert | UNAuthorizationOptionSound | UNAuthorizationOptionBadge,
                0);
            return NotificationPermissionStatus.Granted;
        }
        finally
        {
            IosObjcRuntime.AutoreleasePoolPop(pool);
        }
    }

    private static bool DeliverNativeNotification(string identifier, NotificationRequest request)
    {
        EnsureFrameworkLoaded();
        var pool = IosObjcRuntime.AutoreleasePoolPush();
        try
        {
            var centerCls = IosObjcRuntime.GetClass("UNUserNotificationCenter");
            var contentCls = IosObjcRuntime.GetClass("UNMutableNotificationContent");
            var reqCls = IosObjcRuntime.GetClass("UNNotificationRequest");
            if (centerCls == 0 || contentCls == 0 || reqCls == 0) return false;

            var center = IosObjcRuntime.MsgSendNint(centerCls, IosObjcRuntime.RegisterSelector("currentNotificationCenter"));
            var content = IosObjcRuntime.MsgSendNint(
                IosObjcRuntime.MsgSendNint(contentCls, IosObjcRuntime.RegisterSelector("alloc")),
                IosObjcRuntime.RegisterSelector("init"));
            if (center == 0 || content == 0) return false;

            try
            {
                IosObjcRuntime.MsgSendVoidNint(content, IosObjcRuntime.RegisterSelector("setTitle:"), CreateNSString(request.Title));
                IosObjcRuntime.MsgSendVoidNint(content, IosObjcRuntime.RegisterSelector("setBody:"), CreateNSString(request.Body));
                if (!string.IsNullOrWhiteSpace(request.Subtitle))
                {
                    IosObjcRuntime.MsgSendVoidNint(content, IosObjcRuntime.RegisterSelector("setSubtitle:"), CreateNSString(request.Subtitle));
                }
                if (!string.IsNullOrWhiteSpace(request.Group))
                {
                    IosObjcRuntime.MsgSendVoidNint(content, IosObjcRuntime.RegisterSelector("setThreadIdentifier:"), CreateNSString(request.Group));
                }
                if (!request.Silent)
                {
                    var soundCls = IosObjcRuntime.GetClass("UNNotificationSound");
                    var defaultSound = soundCls != 0 ? IosObjcRuntime.MsgSendNint(soundCls, IosObjcRuntime.RegisterSelector("defaultSound")) : 0;
                    if (defaultSound != 0)
                    {
                        IosObjcRuntime.MsgSendVoidNint(content, IosObjcRuntime.RegisterSelector("setSound:"), defaultSound);
                    }
                }

                var unReq = IosObjcRuntime.MsgSendNint(
                    reqCls,
                    IosObjcRuntime.RegisterSelector("requestWithIdentifier:content:trigger:"),
                    CreateNSString(identifier),
                    content,
                    0);
                if (unReq == 0) return false;

                IosObjcRuntime.MsgSendVoidNintNint(center, IosObjcRuntime.RegisterSelector("addNotificationRequest:withCompletionHandler:"), unReq, 0);
                return true;
            }
            finally
            {
                IosObjcRuntime.Release(content);
            }
        }
        finally
        {
            IosObjcRuntime.AutoreleasePoolPop(pool);
        }
    }

    private static void RemoveNativeDelivered(string identifier)
    {
        EnsureFrameworkLoaded();
        var pool = IosObjcRuntime.AutoreleasePoolPush();
        try
        {
            var centerCls = IosObjcRuntime.GetClass("UNUserNotificationCenter");
            var arrCls = IosObjcRuntime.GetClass("NSArray");
            if (centerCls == 0 || arrCls == 0) return;
            var center = IosObjcRuntime.MsgSendNint(centerCls, IosObjcRuntime.RegisterSelector("currentNotificationCenter"));
            var arr = IosObjcRuntime.MsgSendNint(arrCls, IosObjcRuntime.RegisterSelector("arrayWithObject:"), CreateNSString(identifier));
            if (center != 0 && arr != 0)
            {
                IosObjcRuntime.MsgSendVoidNint(center, IosObjcRuntime.RegisterSelector("removeDeliveredNotificationsWithIdentifiers:"), arr);
            }
        }
        finally
        {
            IosObjcRuntime.AutoreleasePoolPop(pool);
        }
    }

    private static void RemoveAllNativeDelivered()
    {
        EnsureFrameworkLoaded();
        var pool = IosObjcRuntime.AutoreleasePoolPush();
        try
        {
            var centerCls = IosObjcRuntime.GetClass("UNUserNotificationCenter");
            if (centerCls == 0) return;
            var center = IosObjcRuntime.MsgSendNint(centerCls, IosObjcRuntime.RegisterSelector("currentNotificationCenter"));
            if (center != 0)
            {
                IosObjcRuntime.MsgSendVoid(center, IosObjcRuntime.RegisterSelector("removeAllDeliveredNotifications"));
            }
        }
        finally
        {
            IosObjcRuntime.AutoreleasePoolPop(pool);
        }
    }

    private static bool SetNativeBadgeNumber(int count)
    {
        var pool = IosObjcRuntime.AutoreleasePoolPush();
        try
        {
            var appCls = IosObjcRuntime.GetClass("UIApplication");
            var app = appCls != 0 ? IosObjcRuntime.MsgSendNint(appCls, IosObjcRuntime.RegisterSelector("sharedApplication")) : 0;
            if (app == 0) return false;
            IosObjcRuntime.MsgSendVoidNint(app, IosObjcRuntime.RegisterSelector("setApplicationIconBadgeNumber:"), count);
            return true;
        }
        finally
        {
            IosObjcRuntime.AutoreleasePoolPop(pool);
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _deliveredIds.Clear();
        _fallback.Dispose();
    }
}
