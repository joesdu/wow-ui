namespace WowUI.Platform.Abstractions;

/// <summary>Authorization state for delivering OS notification center alerts.</summary>
public enum NotificationPermissionStatus : byte
{
    Unknown = 0,
    NotDetermined = 1,
    Granted = 2,
    Denied = 3,
    Unsupported = 4
}

/// <summary>Priority / urgency hint mapped to OS notification priority or interruption level.</summary>
public enum NotificationUrgency : byte
{
    Low = 0,
    Normal = 1,
    Critical = 2
}

/// <summary>Reason an OS notification was closed or removed.</summary>
public enum NotificationDismissReason : byte
{
    UserDismissed = 0,
    TimedOut = 1,
    ApplicationHidden = 2,
    Unknown = 3
}

/// <summary>Interactive action button displayed inside an OS notification card.</summary>
public readonly record struct NotificationAction(string Id, string Label);

/// <summary>Cross-platform payload describing a native OS notification center entry.</summary>
public sealed class NotificationRequest
{
    /// <summary>Optional caller-supplied identifier (auto-generated when empty; reusing an ID updates/replaces the existing alert).</summary>
    public string Id { get; init; } = string.Empty;

    /// <summary>Primary notification title.</summary>
    public string Title { get; init; } = string.Empty;

    /// <summary>Main body text displayed beneath the title.</summary>
    public string Body { get; init; } = string.Empty;

    /// <summary>Optional secondary subtitle / attribution line (macOS/iOS subtitle, Windows attribution).</summary>
    public string? Subtitle { get; init; }

    /// <summary>Optional logical group / tag for organizing alerts in the OS notification center.</summary>
    public string? Group { get; init; }

    /// <summary>Optional channel/category ID (used for Android <c>NotificationChannel</c> and iOS categories).</summary>
    public string? ChannelId { get; init; }

    /// <summary>Optional local file path or URL for the notification icon/logo.</summary>
    public string? IconPath { get; init; }

    /// <summary>Urgency / priority hint (default <see cref="NotificationUrgency.Normal"/>).</summary>
    public NotificationUrgency Urgency { get; init; } = NotificationUrgency.Normal;

    /// <summary>Suppresses notification sound when true.</summary>
    public bool Silent { get; init; }

    /// <summary>Optional auto-expiration duration in milliseconds.</summary>
    public int? ExpirationMs { get; init; }

    /// <summary>Optional app icon badge count update attached to this notification.</summary>
    public int? BadgeCount { get; init; }

    /// <summary>Optional interactive action buttons rendered on the OS notification.</summary>
    public IReadOnlyList<NotificationAction>? Actions { get; init; }

    /// <summary>Returns <see cref="Id"/> if non-empty, otherwise generates a compact deterministic-safe unique ID.</summary>
    public string ResolveId()
        => !string.IsNullOrWhiteSpace(Id) ? Id : $"wowui-{Guid.NewGuid():N}";
}

/// <summary>Outcome of attempting to deliver an OS notification.</summary>
public readonly record struct NotificationResult(
    bool Succeeded,
    string NotificationId,
    string? ErrorMessage = null);

/// <summary>Event raised when the user clicks a notification body or one of its action buttons.</summary>
public readonly record struct NotificationActivatedEvent(
    string NotificationId,
    string? ActionId = null);

/// <summary>Event raised when an OS notification is dismissed, times out, or is hidden programmatically.</summary>
public readonly record struct NotificationDismissedEvent(
    string NotificationId,
    NotificationDismissReason Reason);

/// <summary>
/// Platform-neutral OS notification center contract (Native AOT safe) implemented across:
/// Windows (WinRT Toast + <c>Shell_NotifyIconW</c> fallback), macOS (<c>UNUserNotificationCenter</c> + <c>osascript</c> fallback),
/// Linux (<c>org.freedesktop.Notifications</c> D-Bus), Android (<c>NotificationManagerCompat</c> + channels),
/// iOS (<c>UNUserNotificationCenter</c>), and WebAssembly (Browser Web Notifications API).
/// </summary>
public interface INotificationCenter : IDisposable
{
    /// <summary>True when the current platform can deliver notifications.</summary>
    bool IsSupported { get; }

    /// <summary>Current notification permission status.</summary>
    NotificationPermissionStatus PermissionStatus { get; }

    /// <summary>Raised when the user clicks a delivered notification or clicks one of its action buttons.</summary>
    event Action<NotificationActivatedEvent>? Activated;

    /// <summary>Raised when a delivered notification is dismissed or expires.</summary>
    event Action<NotificationDismissedEvent>? Dismissed;

    /// <summary>Requests notification permission from the user/OS if not yet granted.</summary>
    ValueTask<NotificationPermissionStatus> RequestPermissionAsync(CancellationToken cancellationToken = default);

    /// <summary>Delivers a notification to the OS notification center.</summary>
    ValueTask<NotificationResult> ShowAsync(NotificationRequest request, CancellationToken cancellationToken = default);

    /// <summary>Removes a specific delivered notification by ID from the OS notification center.</summary>
    bool Dismiss(string notificationId);

    /// <summary>Clears all delivered notifications belonging to this application.</summary>
    void ClearAll();

    /// <summary>Updates the OS app badge count (dock/launcher/PWA badge; 0 clears the badge).</summary>
    bool SetBadgeCount(int count);

    /// <summary>Asynchronously dismisses a specific notification without blocking the UI thread.</summary>
    ValueTask<bool> DismissAsync(string notificationId, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return ValueTask.FromResult(Dismiss(notificationId));
    }

    /// <summary>Asynchronously clears all delivered notifications without blocking the UI thread.</summary>
    ValueTask ClearAllAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        ClearAll();
        return ValueTask.CompletedTask;
    }

    /// <summary>Asynchronously updates the OS app badge count.</summary>
    ValueTask<bool> SetBadgeCountAsync(int count, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return ValueTask.FromResult(SetBadgeCount(count));
    }
}

/// <summary>Safe no-op <see cref="INotificationCenter"/> for environments where OS notifications are unavailable.</summary>
public sealed class UnsupportedNotificationCenter : INotificationCenter
{
    public static UnsupportedNotificationCenter Instance { get; } = new();

    private UnsupportedNotificationCenter()
    {
    }

    public bool IsSupported => false;
    public NotificationPermissionStatus PermissionStatus => NotificationPermissionStatus.Unsupported;

#pragma warning disable CS0067 // Interface events intentionally unused on unsupported stub
    public event Action<NotificationActivatedEvent>? Activated;
    public event Action<NotificationDismissedEvent>? Dismissed;
#pragma warning restore CS0067

    public ValueTask<NotificationPermissionStatus> RequestPermissionAsync(CancellationToken cancellationToken = default)
        => ValueTask.FromResult(NotificationPermissionStatus.Unsupported);

    public ValueTask<NotificationResult> ShowAsync(NotificationRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        return ValueTask.FromResult(new NotificationResult(false, request.ResolveId(), "Notifications are not supported on this host."));
    }

    public bool Dismiss(string notificationId) => false;
    public void ClearAll() { }
    public bool SetBadgeCount(int count) => false;
    public void Dispose() { }
}

/// <summary>Deterministic in-memory <see cref="INotificationCenter"/> for headless execution and automated tests.</summary>
public sealed class InMemoryNotificationCenter : INotificationCenter
{
    private readonly Dictionary<string, NotificationRequest> _active = new(StringComparer.Ordinal);
    private readonly List<NotificationRequest> _history = [];
    private NotificationPermissionStatus _permission;
    private bool _disposed;

    public InMemoryNotificationCenter(NotificationPermissionStatus initialPermission = NotificationPermissionStatus.Granted)
    {
        _permission = initialPermission;
    }

    public bool IsSupported => true;
    public NotificationPermissionStatus PermissionStatus => _permission;
    public int BadgeCount { get; private set; }
    public IReadOnlyDictionary<string, NotificationRequest> ActiveNotifications => _active;
    public IReadOnlyList<NotificationRequest> DeliveredHistory => _history;

    /// <summary>Permission result returned by <see cref="RequestPermissionAsync"/> when starting from <see cref="NotificationPermissionStatus.NotDetermined"/>.</summary>
    public NotificationPermissionStatus NextPermissionRequestOutcome { get; set; } = NotificationPermissionStatus.Granted;

    public event Action<NotificationActivatedEvent>? Activated;
    public event Action<NotificationDismissedEvent>? Dismissed;

    public ValueTask<NotificationPermissionStatus> RequestPermissionAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (_disposed) return ValueTask.FromResult(NotificationPermissionStatus.Unsupported);
        if (_permission is NotificationPermissionStatus.Unknown or NotificationPermissionStatus.NotDetermined)
        {
            _permission = NextPermissionRequestOutcome;
        }
        return ValueTask.FromResult(_permission);
    }

    public ValueTask<NotificationResult> ShowAsync(NotificationRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        cancellationToken.ThrowIfCancellationRequested();

        var id = request.ResolveId();
        if (_disposed)
        {
            return ValueTask.FromResult(new NotificationResult(false, id, "Notification center has been disposed."));
        }

        if (_permission == NotificationPermissionStatus.Denied)
        {
            return ValueTask.FromResult(new NotificationResult(false, id, "Notification permission denied."));
        }

        _active[id] = request;
        _history.Add(request);
        if (request.BadgeCount.HasValue)
        {
            BadgeCount = Math.Max(0, request.BadgeCount.Value);
        }

        return ValueTask.FromResult(new NotificationResult(true, id));
    }

    public bool Dismiss(string notificationId)
    {
        if (_disposed || string.IsNullOrWhiteSpace(notificationId)) return false;
        if (!_active.Remove(notificationId)) return false;
        Dismissed?.Invoke(new NotificationDismissedEvent(notificationId, NotificationDismissReason.ApplicationHidden));
        return true;
    }

    public void ClearAll()
    {
        if (_disposed || _active.Count == 0) return;
        var ids = new List<string>(_active.Keys);
        _active.Clear();
        for (var i = 0; i < ids.Count; i++)
        {
            Dismissed?.Invoke(new NotificationDismissedEvent(ids[i], NotificationDismissReason.ApplicationHidden));
        }
    }

    public bool SetBadgeCount(int count)
    {
        if (_disposed) return false;
        BadgeCount = Math.Max(0, count);
        return true;
    }

    public void SetPermissionStatus(NotificationPermissionStatus status) => _permission = status;

    public bool SimulateActivate(string notificationId, string? actionId = null)
    {
        if (_disposed || !_active.ContainsKey(notificationId)) return false;
        Activated?.Invoke(new NotificationActivatedEvent(notificationId, actionId));
        return true;
    }

    public bool SimulateDismiss(string notificationId, NotificationDismissReason reason = NotificationDismissReason.UserDismissed)
    {
        if (_disposed || !_active.Remove(notificationId)) return false;
        Dismissed?.Invoke(new NotificationDismissedEvent(notificationId, reason));
        return true;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _active.Clear();
    }
}
