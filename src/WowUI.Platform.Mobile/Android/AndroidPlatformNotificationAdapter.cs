#if ANDROID
#pragma warning disable CA1422 // Compatibility across Android API 24..37 SDKs
using Android.App;
using Android.Content;
using Android.Content.PM;
using WowUI.Platform.Abstractions;

namespace WowUI.Platform.Mobile.Android;

/// <summary>
/// Live Android <see cref="IAndroidNotificationAdapter"/> backed by <see cref="NotificationManager"/>,
/// Android 8.0+ (<c>API 26+</c>) <see cref="NotificationChannel"/>, and Android 13+ (<c>API 33+</c>)
/// <c>POST_NOTIFICATIONS</c> runtime authorization.
/// </summary>
/// <param name="activity">Host Android <see cref="Activity"/> used for system service lookup, permission requests, and notification launch intents.</param>
/// <param name="launchActivityType">Optional target <see cref="Activity"/> type launched when the user taps a notification (defaults to <paramref name="activity"/>'s runtime type).</param>
/// <param name="smallIconResId">Optional Android drawable resource ID used for the notification small icon (defaults to <see cref="global::Android.Resource.Drawable.IcDialogInfo"/>).</param>
public sealed class AndroidPlatformNotificationAdapter(
    Activity activity,
    Type? launchActivityType = null,
    int? smallIconResId = null) : IAndroidNotificationAdapter
{
    private const int NotificationPermissionRequestCode = 9001;

    private readonly Activity _activity = activity ?? throw new ArgumentNullException(nameof(activity));
    private readonly Type _launchActivityType = launchActivityType ?? activity.GetType();
    private readonly int _smallIconResId = smallIconResId ?? global::Android.Resource.Drawable.IcDialogInfo;
    private readonly NotificationManager? _manager = activity.GetSystemService(Context.NotificationService) as NotificationManager;

    /// <summary>Checks the current Android notification posting authorization state.</summary>
    public NotificationPermissionStatus CheckPermission()
    {
        if (_manager is null)
        {
            return NotificationPermissionStatus.Unsupported;
        }

        if (OperatingSystem.IsAndroidVersionAtLeast(33))
        {
            return _activity.CheckSelfPermission("android.permission.POST_NOTIFICATIONS") == Permission.Granted
                ? NotificationPermissionStatus.Granted
                : NotificationPermissionStatus.NotDetermined;
        }

        return _manager.AreNotificationsEnabled()
            ? NotificationPermissionStatus.Granted
            : NotificationPermissionStatus.Denied;
    }

    /// <summary>Requests Android 13+ (<c>API 33+</c>) <c>POST_NOTIFICATIONS</c> permission when not yet granted and returns the current status.</summary>
    public ValueTask<NotificationPermissionStatus> RequestPermissionAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (OperatingSystem.IsAndroidVersionAtLeast(33)
            && _activity.CheckSelfPermission("android.permission.POST_NOTIFICATIONS") != Permission.Granted)
        {
            _activity.RequestPermissions(["android.permission.POST_NOTIFICATIONS"], NotificationPermissionRequestCode);
        }

        return ValueTask.FromResult(CheckPermission());
    }

    /// <summary>Creates or updates the corresponding Android 8.0+ (<c>API 26+</c>) <see cref="NotificationChannel"/>.</summary>
    public void EnsureChannel(AndroidNotificationChannel channel)
    {
        if (_manager is null || !OperatingSystem.IsAndroidVersionAtLeast(26))
        {
            return;
        }

        var importance = channel.Importance switch
        {
            NotificationUrgency.Low => NotificationImportance.Low,
            NotificationUrgency.Critical => NotificationImportance.High,
            _ => NotificationImportance.Default
        };

        using var nativeChannel = new NotificationChannel(channel.Id, channel.Name, importance);
        if (!string.IsNullOrEmpty(channel.Description))
        {
            nativeChannel.Description = channel.Description;
        }

        nativeChannel.EnableVibration(channel.EnableVibration);
        nativeChannel.SetShowBadge(channel.ShowBadge);
        _manager.CreateNotificationChannel(nativeChannel);
    }

    /// <summary>Posts a native Android notification targeting the configured launch <see cref="Activity"/>.</summary>
    public bool Notify(string tag, int id, AndroidNotificationChannel channel, NotificationRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (_manager is null)
        {
            return false;
        }

        EnsureChannel(channel);
        using var launchIntent = new Intent(_activity, _launchActivityType);
        launchIntent.AddFlags(ActivityFlags.SingleTop | ActivityFlags.ClearTop);
        var piFlags = OperatingSystem.IsAndroidVersionAtLeast(23)
            ? PendingIntentFlags.Immutable | PendingIntentFlags.UpdateCurrent
            : PendingIntentFlags.UpdateCurrent;
        using var pendingIntent = PendingIntent.GetActivity(_activity, id, launchIntent, piFlags);

        using var builder = OperatingSystem.IsAndroidVersionAtLeast(26)
            ? new Notification.Builder(_activity, channel.Id)
            : new Notification.Builder(_activity);
        builder.SetContentTitle(request.Title)
               .SetContentText(request.Body)
               .SetSmallIcon(_smallIconResId)
               .SetAutoCancel(true);
        if (pendingIntent is not null)
        {
            builder.SetContentIntent(pendingIntent);
        }

        if (!string.IsNullOrWhiteSpace(request.Subtitle))
        {
            builder.SetSubText(request.Subtitle);
        }

        if (request.BadgeCount.HasValue)
        {
            builder.SetNumber(Math.Max(0, request.BadgeCount.Value));
        }

        using var notification = builder.Build();
        _manager.Notify(tag, id, notification);
        return true;
    }

    /// <summary>Cancels a specific delivered Android notification by <paramref name="tag"/> and <paramref name="id"/>.</summary>
    public bool Cancel(string tag, int id)
    {
        if (_manager is null)
        {
            return false;
        }

        _manager.Cancel(tag, id);
        return true;
    }

    /// <summary>Cancels all delivered Android notifications belonging to this application.</summary>
    public void CancelAll() => _manager?.CancelAll();

    /// <summary>Validates a non-negative launcher badge count hint.</summary>
    public bool SetBadgeCount(int count) => count >= 0;
}
#pragma warning restore CA1422
#endif
