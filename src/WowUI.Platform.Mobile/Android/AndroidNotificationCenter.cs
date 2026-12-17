using WowUI.Platform.Abstractions;

namespace WowUI.Platform.Mobile.Android;

/// <summary>Android 8.0+ (<c>API 26+</c>) <c>NotificationChannel</c> descriptor.</summary>
public readonly record struct AndroidNotificationChannel(
    string Id,
    string Name,
    NotificationUrgency Importance = NotificationUrgency.Normal,
    string? Description = null,
    bool EnableVibration = true,
    bool ShowBadge = true);

/// <summary>
/// Platform adapter bridging <see cref="AndroidNotificationCenter"/> to Android
/// <c>NotificationManager</c> / <c>NotificationCompat.Builder</c> / <c>NotificationChannel</c>
/// and Android 13+ (<c>API 33</c>) <c>POST_NOTIFICATIONS</c> runtime permission.
/// </summary>
public interface IAndroidNotificationAdapter
{
    NotificationPermissionStatus CheckPermission();
    ValueTask<NotificationPermissionStatus> RequestPermissionAsync(CancellationToken cancellationToken = default);
    void EnsureChannel(AndroidNotificationChannel channel);
    bool Notify(string tag, int id, AndroidNotificationChannel channel, NotificationRequest request);
    bool Cancel(string tag, int id);
    void CancelAll();
    bool SetBadgeCount(int count);
}

/// <summary>
/// Android notification center implementing <see cref="INotificationCenter"/> with automatic
/// <c>NotificationChannel</c> registration, deterministic tag/int-ID mapping, and safe in-memory
/// fallback on headless / non-Android hosts.
/// </summary>
public sealed class AndroidNotificationCenter : INotificationCenter
{
    public const string DefaultChannelId = "wowui_default";
    public const string CriticalChannelId = "wowui_critical";

    private readonly IAndroidNotificationAdapter? _adapter;
    private readonly InMemoryNotificationCenter _fallback = new();
    private readonly Dictionary<string, AndroidNotificationChannel> _channels = new(StringComparer.Ordinal);
    private readonly Dictionary<string, int> _idToIntId = new(StringComparer.Ordinal);
    private NotificationPermissionStatus _permission;
    private int _nextIntId = 1000;
    private int _badgeCount;
    private bool _disposed;

    public AndroidNotificationCenter(IAndroidNotificationAdapter? adapter = null)
    {
        _adapter = adapter;
        _permission = adapter is not null
            ? adapter.CheckPermission()
            : NotificationPermissionStatus.Granted;

        RegisterChannel(new AndroidNotificationChannel(DefaultChannelId, "General Notifications", NotificationUrgency.Normal));
        RegisterChannel(new AndroidNotificationChannel(CriticalChannelId, "Urgent Alerts", NotificationUrgency.Critical));

        _fallback.Activated += e => Activated?.Invoke(e);
        _fallback.Dismissed += e => Dismissed?.Invoke(e);
    }

    public bool UsesNativeAdapter => _adapter is not null;
    public bool IsSupported => true;
    public NotificationPermissionStatus PermissionStatus => _adapter is not null ? _permission : _fallback.PermissionStatus;
    public int BadgeCount => _adapter is not null ? _badgeCount : _fallback.BadgeCount;
    public IReadOnlyDictionary<string, AndroidNotificationChannel> Channels => _channels;

    public event Action<NotificationActivatedEvent>? Activated;
    public event Action<NotificationDismissedEvent>? Dismissed;

    /// <summary>Registers or updates an Android <c>NotificationChannel</c> (idempotent on Android 8.0+).</summary>
    public void RegisterChannel(AndroidNotificationChannel channel)
    {
        if (string.IsNullOrWhiteSpace(channel.Id))
        {
            throw new ArgumentException("Channel ID cannot be empty.", nameof(channel));
        }

        _channels[channel.Id] = channel;
        _adapter?.EnsureChannel(channel);
    }

    public async ValueTask<NotificationPermissionStatus> RequestPermissionAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (_disposed) return NotificationPermissionStatus.Unsupported;

        if (_adapter is not null)
        {
            _permission = await _adapter.RequestPermissionAsync(cancellationToken).ConfigureAwait(false);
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
            return ValueTask.FromResult(new NotificationResult(false, id, "AndroidNotificationCenter has been disposed."));
        }

        if (_adapter is null)
        {
            return _fallback.ShowAsync(request, cancellationToken);
        }

        if (_permission == NotificationPermissionStatus.Denied)
        {
            return ValueTask.FromResult(new NotificationResult(false, id, "POST_NOTIFICATIONS permission denied."));
        }

        var channel = ResolveChannel(request);
        _adapter.EnsureChannel(channel);
        if (!_idToIntId.TryGetValue(id, out var intId))
        {
            intId = _nextIntId++;
            _idToIntId[id] = intId;
        }

        var ok = _adapter.Notify(id, intId, channel, request);
        if (ok && request.BadgeCount.HasValue)
        {
            _ = SetBadgeCount(request.BadgeCount.Value);
        }

        return ValueTask.FromResult(ok
            ? new NotificationResult(true, id)
            : new NotificationResult(false, id, "Android NotificationManager failed to post notification."));
    }

    public bool Dismiss(string notificationId)
    {
        if (_disposed || string.IsNullOrWhiteSpace(notificationId)) return false;
        if (_adapter is null) return _fallback.Dismiss(notificationId);
        if (!_idToIntId.Remove(notificationId, out var intId)) return false;

        _ = _adapter.Cancel(notificationId, intId);
        Dismissed?.Invoke(new NotificationDismissedEvent(notificationId, NotificationDismissReason.ApplicationHidden));
        return true;
    }

    public void ClearAll()
    {
        if (_disposed) return;
        if (_adapter is null)
        {
            _fallback.ClearAll();
            return;
        }

        var ids = new List<string>(_idToIntId.Keys);
        _idToIntId.Clear();
        _adapter.CancelAll();
        for (var i = 0; i < ids.Count; i++)
        {
            Dismissed?.Invoke(new NotificationDismissedEvent(ids[i], NotificationDismissReason.ApplicationHidden));
        }
    }

    public bool SetBadgeCount(int count)
    {
        if (_disposed) return false;
        var clamped = Math.Max(0, count);
        if (_adapter is null) return _fallback.SetBadgeCount(clamped);
        _badgeCount = clamped;
        return _adapter.SetBadgeCount(clamped);
    }

    /// <summary>Called by the Android <c>Activity</c>/<c>BroadcastReceiver</c> when a notification or action <c>PendingIntent</c> fires.</summary>
    public void NotifyIntentActivated(string notificationId, string? actionId = null)
    {
        if (!_disposed && !string.IsNullOrWhiteSpace(notificationId))
        {
            Activated?.Invoke(new NotificationActivatedEvent(notificationId, actionId));
        }
    }

    /// <summary>Called by the Android delete <c>PendingIntent</c> when the user swipes away a notification.</summary>
    public void NotifyIntentDismissed(string notificationId, NotificationDismissReason reason = NotificationDismissReason.UserDismissed)
    {
        if (_disposed || string.IsNullOrWhiteSpace(notificationId)) return;
        _idToIntId.Remove(notificationId);
        Dismissed?.Invoke(new NotificationDismissedEvent(notificationId, reason));
    }

    private AndroidNotificationChannel ResolveChannel(NotificationRequest request)
    {
        var channelId = !string.IsNullOrWhiteSpace(request.ChannelId)
            ? request.ChannelId
            : (request.Urgency == NotificationUrgency.Critical ? CriticalChannelId : DefaultChannelId);
        if (_channels.TryGetValue(channelId, out var existing))
        {
            return existing;
        }

        var created = new AndroidNotificationChannel(channelId, channelId, request.Urgency);
        _channels[channelId] = created;
        return created;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _idToIntId.Clear();
        _fallback.Dispose();
    }
}
