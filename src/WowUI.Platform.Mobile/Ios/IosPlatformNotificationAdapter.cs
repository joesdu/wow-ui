#if IOS
#pragma warning disable CA1422 // Compatibility across iOS 15..27 SDKs (UIApplication.ApplicationIconBadgeNumber fallback on iOS 15)
using Foundation;
using UIKit;
using UserNotifications;
using WowUI.Platform.Abstractions;

namespace WowUI.Platform.Mobile.Ios;

/// <summary>
/// Live iOS <see cref="UNUserNotificationCenter"/> implementation of <see cref="IIosNotificationAdapter"/>
/// and <see cref="IUNUserNotificationCenterDelegate"/> supporting runtime authorization prompts, foreground
/// banner presentation, local notification delivery/removal, tap activation callbacks, and iOS 16+ badge updates.
/// </summary>
public sealed class IosPlatformNotificationAdapter : NSObject, IIosNotificationAdapter, IUNUserNotificationCenterDelegate
{
    private Action<string, string?>? _onNotificationResponse;
    private bool _disposed;

    /// <summary>
    /// Creates a live iOS <see cref="UNUserNotificationCenter"/> adapter and optionally installs itself as
    /// <see cref="UNUserNotificationCenter.Delegate"/> so foreground banners render while the app is active.
    /// </summary>
    public IosPlatformNotificationAdapter(
        Action<string, string?>? onNotificationResponse = null,
        bool installAsCenterDelegate = true)
    {
        _onNotificationResponse = onNotificationResponse;
        if (installAsCenterDelegate)
        {
            UNUserNotificationCenter.Current.Delegate = this;
        }
    }

    /// <summary>Links an <see cref="IosNotificationCenter"/> so user taps on delivered alerts raise <see cref="IosNotificationCenter.Activated"/>.</summary>
    public void AttachNotificationCenter(IosNotificationCenter? notificationCenter)
    {
        if (_disposed)
        {
            return;
        }

        _onNotificationResponse = notificationCenter is not null
            ? notificationCenter.NotifyResponseReceived
            : null;
    }

    /// <inheritdoc />
    public async ValueTask<NotificationPermissionStatus> RequestAuthorizationAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (_disposed)
        {
            return NotificationPermissionStatus.Unsupported;
        }

        try
        {
            var options = UNAuthorizationOptions.Alert | UNAuthorizationOptions.Badge | UNAuthorizationOptions.Sound;
            var (granted, _) = await UNUserNotificationCenter.Current
                .RequestAuthorizationAsync(options)
                .ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();
            return granted ? NotificationPermissionStatus.Granted : NotificationPermissionStatus.Denied;
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch
        {
            return NotificationPermissionStatus.Unknown;
        }
    }

    /// <inheritdoc />
    public bool AddNotificationRequest(string identifier, NotificationRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (_disposed || string.IsNullOrWhiteSpace(identifier))
        {
            return false;
        }

        try
        {
            using var content = new UNMutableNotificationContent
            {
                Title = request.Title,
                Body = request.Body
            };

            if (!string.IsNullOrWhiteSpace(request.Subtitle))
            {
                content.Subtitle = request.Subtitle;
            }

            if (!string.IsNullOrWhiteSpace(request.Group))
            {
                content.ThreadIdentifier = request.Group;
            }

            if (!string.IsNullOrWhiteSpace(request.ChannelId))
            {
                content.CategoryIdentifier = request.ChannelId;
            }

            if (!request.Silent)
            {
                content.Sound = UNNotificationSound.Default;
            }

            if (request.BadgeCount.HasValue)
            {
                content.Badge = NSNumber.FromInt32(Math.Max(0, request.BadgeCount.Value));
            }

            if (OperatingSystem.IsIOSVersionAtLeast(15))
            {
                content.InterruptionLevel = request.Urgency switch
                {
                    NotificationUrgency.Low => UNNotificationInterruptionLevel.Passive2,
                    NotificationUrgency.Critical => UNNotificationInterruptionLevel.TimeSensitive2,
                    _ => UNNotificationInterruptionLevel.Active2
                };
            }

            using var nativeRequest = UNNotificationRequest.FromIdentifier(identifier, content, null);
            UNUserNotificationCenter.Current.AddNotificationRequest(nativeRequest, static _ => { });
            return true;
        }
        catch
        {
            return false;
        }
    }

    /// <inheritdoc />
    public bool RemoveDelivered(string identifier)
    {
        if (_disposed || string.IsNullOrWhiteSpace(identifier))
        {
            return false;
        }

        UNUserNotificationCenter.Current.RemoveDeliveredNotifications([identifier]);
        return true;
    }

    /// <inheritdoc />
    public void RemoveAllDelivered()
    {
        if (_disposed)
        {
            return;
        }

        UNUserNotificationCenter.Current.RemoveAllDeliveredNotifications();
    }

    /// <inheritdoc />
    public bool SetApplicationBadgeNumber(int count)
    {
        if (_disposed)
        {
            return false;
        }

        var clamped = Math.Max(0, count);
        if (OperatingSystem.IsIOSVersionAtLeast(16))
        {
            UNUserNotificationCenter.Current.SetBadgeCount((nint)clamped, static _ => { });
            return true;
        }

        InvokeOnMainThread(() =>
        {
            if (!_disposed)
            {
                UIApplication.SharedApplication.ApplicationIconBadgeNumber = clamped;
            }
        });
        return true;
    }

    /// <summary>Ensures local notifications render as banners with list entry, sound, and badge while the app is foregrounded.</summary>
    [Export("userNotificationCenter:willPresentNotification:withCompletionHandler:")]
    public void WillPresentNotification(
        UNUserNotificationCenter center,
        UNNotification notification,
        Action<UNNotificationPresentationOptions> completionHandler)
    {
        var options = UNNotificationPresentationOptions.Banner
            | UNNotificationPresentationOptions.List
            | UNNotificationPresentationOptions.Sound
            | UNNotificationPresentationOptions.Badge;
        completionHandler(options);
    }

    /// <summary>Forwards user notification tap and action responses back to the attached <see cref="IosNotificationCenter"/>.</summary>
    [Export("userNotificationCenter:didReceiveNotificationResponse:withCompletionHandler:")]
    public void DidReceiveNotificationResponse(
        UNUserNotificationCenter center,
        UNNotificationResponse response,
        Action completionHandler)
    {
        try
        {
            if (!_disposed && response?.Notification?.Request is { Identifier: { Length: > 0 } id })
            {
                _onNotificationResponse?.Invoke(id, response.ActionIdentifier);
            }
        }
        finally
        {
            completionHandler();
        }
    }

    /// <inheritdoc />
    protected override void Dispose(bool disposing)
    {
        if (!_disposed)
        {
            _disposed = true;
            if (disposing)
            {
                if (ReferenceEquals(UNUserNotificationCenter.Current.Delegate, this))
                {
                    UNUserNotificationCenter.Current.Delegate = null;
                }
                _onNotificationResponse = null;
            }
        }

        base.Dispose(disposing);
    }
}
#pragma warning restore CA1422
#endif
