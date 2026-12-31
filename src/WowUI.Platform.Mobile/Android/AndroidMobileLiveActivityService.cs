#if ANDROID
#pragma warning disable CA1422 // Compatibility across Android API 24..37 SDKs
using System.Globalization;
using Android.App;
using Android.Content;
using Android.Graphics;
using Android.OS;
using WowUI.Core;
using WowUI.Platform.Abstractions;
using WowUI.Rendering.Abstractions;
using AndroidNetUri = Android.Net.Uri;

namespace WowUI.Platform.Mobile.Android;

/// <summary>
/// Live Android <see cref="IMobileLiveActivityService"/> projecting <c>@liveActivity</c> <c>.wowui</c> components
/// and <see cref="MobileLiveActivitySpec"/> updates onto Android 16+ (API 36+) Promoted Ongoing status-bar chips
/// (Live Updates), ongoing progress/chronometer cards on API 24–35, and synchronized in-app <c>AdmDynamicIsland</c> capsules.
/// </summary>
public sealed class AndroidMobileLiveActivityService : IMobileLiveActivityService
{
    /// <summary>Notification channel ID dedicated to promoted ongoing Live Activities / Live Updates.</summary>
    public const string LiveChannelId = "wowui_live_activities";

    private const string ExtraRequestPromotedOngoing = "android.requestPromotedOngoing";
    private const string ExtraShortCriticalText = "android.shortCriticalText";

    private readonly Context _context;
    private readonly NotificationManager? _notificationManager;
    private readonly IMobilePermissionService? _permissions;
    private readonly List<MobileLiveActivityRecord> _activities = [];
    private readonly Dictionary<string, int> _notificationIds = new(StringComparer.Ordinal);
    private int _nextNotificationId = 6800;
    private bool _channelCreated;
    private bool _disposed;

    /// <summary>Creates a live Android Live Activity / Live Updates service bound to <paramref name="context"/>.</summary>
    public AndroidMobileLiveActivityService(Context context, IMobilePermissionService? permissions = null)
    {
        ArgumentNullException.ThrowIfNull(context);
        _context = context;
        _notificationManager = context.GetSystemService(Context.NotificationService) as NotificationManager;
        _permissions = permissions;
    }

    /// <inheritdoc />
    public bool IsNativeRuntime => true;

    /// <inheritdoc />
    public bool IsOsLiveSurfaceAvailable => _notificationManager is not null;

    /// <inheritdoc />
    public IReadOnlyList<MobileLiveActivityRecord> ActiveActivities => _activities;

    /// <inheritdoc />
    public MobileLiveActivityRecord? PrimaryActivity => _activities.Count > 0 ? _activities[0] : null;

    /// <inheritdoc />
    public event Action<MobileLiveActivityRecord?>? ActivityChanged;

    /// <inheritdoc />
    public ValueTask<MobileLiveActivityResult> StartOrUpdateAsync(
        MobileLiveActivitySpec spec,
        CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentNullException.ThrowIfNull(spec);
        if (cancellationToken.IsCancellationRequested)
        {
            return ValueTask.FromResult(new MobileLiveActivityResult(false, spec.ActivityId, 0, false, "Canceled."));
        }

        var containerDir = ResolveContainerDirectory();
        if (!LiveActivityPayloadSerializer.TryBuildFromSpec(spec, containerDir, out var record, out var utf8, out var budgetErr)
            || record is null)
        {
            return ValueTask.FromResult(new MobileLiveActivityResult(
                false,
                spec.ActivityId,
                utf8.Length,
                false,
                budgetErr ?? "Failed building Android Live Activity payload."));
        }

        return PublishBuiltRecordAsync(record);
    }

    /// <inheritdoc />
    public ValueTask<MobileLiveActivityResult> StartOrUpdateComponentAsync<TComponent>(
        string activityId,
        TComponent component,
        IReadOnlyDictionary<string, DecodedImage>? offscreenSnapshots = null,
        string? deepLinkUri = null,
        Func<WowComponent>? inAppPreviewFactory = null,
        CancellationToken cancellationToken = default)
        where TComponent : WowComponent, IWowLiveActivityComponent
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentException.ThrowIfNullOrWhiteSpace(activityId);
        ArgumentNullException.ThrowIfNull(component);
        if (cancellationToken.IsCancellationRequested)
        {
            return ValueTask.FromResult(new MobileLiveActivityResult(false, activityId, 0, false, "Canceled."));
        }

        var containerDir = ResolveContainerDirectory();
        if (!LiveActivityPayloadSerializer.TryBuildFromComponent(
                activityId,
                component,
                offscreenSnapshots,
                deepLinkUri,
                containerDir,
                inAppPreviewFactory,
                out var record,
                out var utf8,
                out var budgetErr)
            || record is null)
        {
            return ValueTask.FromResult(new MobileLiveActivityResult(
                false,
                activityId,
                utf8.Length,
                false,
                budgetErr ?? "Failed building Android component Live Activity payload."));
        }

        return PublishBuiltRecordAsync(record);
    }

    /// <inheritdoc />
    public ValueTask<bool> EndAsync(string activityId, bool dismissImmediately = true, CancellationToken cancellationToken = default)
    {
        _ = dismissImmediately;
        _ = cancellationToken;
        if (_disposed || string.IsNullOrWhiteSpace(activityId))
        {
            return ValueTask.FromResult(false);
        }

        if (_notificationIds.Remove(activityId, out var notifId))
        {
            try
            {
                _notificationManager?.Cancel(notifId);
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
            }
        }

        var removed = false;
        for (var i = 0; i < _activities.Count; i++)
        {
            if (string.Equals(_activities[i].ActivityId, activityId, StringComparison.Ordinal))
            {
                _activities.RemoveAt(i);
                removed = true;
                break;
            }
        }

        if (removed)
        {
            ActivityChanged?.Invoke(PrimaryActivity);
        }
        return ValueTask.FromResult(removed);
    }

    /// <inheritdoc />
    public ValueTask EndAllAsync(bool dismissImmediately = true, CancellationToken cancellationToken = default)
    {
        _ = dismissImmediately;
        _ = cancellationToken;

        foreach (var notifId in _notificationIds.Values)
        {
            try
            {
                _notificationManager?.Cancel(notifId);
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
            }
        }
        _notificationIds.Clear();

        if (_activities.Count > 0)
        {
            _activities.Clear();
            ActivityChanged?.Invoke(null);
        }

        return ValueTask.CompletedTask;
    }

    private ValueTask<MobileLiveActivityResult> PublishBuiltRecordAsync(MobileLiveActivityRecord record)
    {
        UpsertRecord(record);

        if (OperatingSystem.IsAndroidVersionAtLeast(33)
            && _permissions is not null
            && _permissions.CheckStatus(MobilePermissionKind.Notifications) == MobilePermissionStatus.NotRequested)
        {
            _permissions.RequestPermission(MobilePermissionKind.Notifications, (kind, granted) =>
            {
                _ = kind;
                if (!_disposed && granted == MobilePermissionStatus.Granted)
                {
                    _ = TryPostPromotedOngoingNotification(record);
                }
            });

            return ValueTask.FromResult(new MobileLiveActivityResult(
                true,
                record.ActivityId,
                record.PayloadByteCount,
                false,
                string.Create(CultureInfo.InvariantCulture, $"In-App Capsule active ({record.PayloadByteCount} B · requesting notification permission)")));
        }

        var postedToOs = TryPostPromotedOngoingNotification(record);
        var label = OperatingSystem.IsAndroidVersionAtLeast(36) && postedToOs
            ? string.Create(CultureInfo.InvariantCulture, $"Android Live Update + Capsule ({record.PayloadByteCount} B)")
            : string.Create(CultureInfo.InvariantCulture, $"Live Capsule active ({record.PayloadByteCount} B)");

        return ValueTask.FromResult(new MobileLiveActivityResult(
            true,
            record.ActivityId,
            record.PayloadByteCount,
            postedToOs,
            label));
    }

    private bool TryPostPromotedOngoingNotification(MobileLiveActivityRecord record)
    {
        if (_notificationManager is null)
        {
            return false;
        }

        if (OperatingSystem.IsAndroidVersionAtLeast(33)
            && _permissions is not null
            && _permissions.CheckStatus(MobilePermissionKind.Notifications) is not MobilePermissionStatus.Granted)
        {
            return false;
        }

        try
        {
            EnsureChannel();
            if (!_notificationIds.TryGetValue(record.ActivityId, out var notifId))
            {
                notifId = ++_nextNotificationId;
                _notificationIds[record.ActivityId] = notifId;
            }

            using var builder = OperatingSystem.IsAndroidVersionAtLeast(26)
                ? new Notification.Builder(_context, LiveChannelId)
                : new Notification.Builder(_context);

            var contentText = !string.IsNullOrWhiteSpace(record.Subtitle)
                ? (!string.IsNullOrWhiteSpace(record.CompactTrailing) ? $"{record.Subtitle} · {record.CompactTrailing}" : record.Subtitle!)
                : record.CompactTrailing;

            _ = builder.SetContentTitle(record.Title)
                       .SetContentText(contentText)
                       .SetSubText(record.CompactLeading)
                       .SetSmallIcon(global::Android.Resource.Drawable.IcDialogInfo)
                       .SetOngoing(true)
                       .SetOnlyAlertOnce(true)
                       .SetCategory(Notification.CategoryStatus);

            if (record.Progress01 is { } progress)
            {
                var pct = Math.Clamp((int)MathF.Round(progress * 100f), 0, 100);
                _ = builder.SetProgress(100, pct, indeterminate: false);
            }

            if (record.CountdownSeconds is > 0 and var sec)
            {
                var targetMillis = Java.Lang.JavaSystem.CurrentTimeMillis() + (sec * 1000L);
                _ = builder.SetWhen(targetMillis)
                           .SetShowWhen(true)
                           .SetUsesChronometer(true);
                if (OperatingSystem.IsAndroidVersionAtLeast(24))
                {
                    _ = builder.SetChronometerCountDown(true);
                }
            }

            // Android 16+ (API 36+) Live Updates: request promoted status-bar chip with short critical pill text.
            using var extras = new Bundle();
            extras.PutBoolean(ExtraRequestPromotedOngoing, true);
            if (!string.IsNullOrWhiteSpace(record.CompactTrailing))
            {
                var chipText = record.CompactTrailing.Length <= 7
                    ? record.CompactTrailing
                    : record.CompactTrailing[..7];
                extras.PutString(ExtraShortCriticalText, chipText);
            }
            _ = builder.AddExtras(extras);

            // Attach first offscreen raster PNG snapshot (e.g. mini sparkline) as large icon when present.
            foreach (var snapPath in record.PersistedSnapshotPaths.Values)
            {
                if (global::System.IO.File.Exists(snapPath))
                {
                    using var bmp = BitmapFactory.DecodeFile(snapPath);
                    if (bmp is not null)
                    {
                        _ = builder.SetLargeIcon(bmp);
                    }
                    break;
                }
            }

            if (!string.IsNullOrWhiteSpace(record.DeepLinkUri))
            {
                using var viewIntent = new Intent(Intent.ActionView, AndroidNetUri.Parse(record.DeepLinkUri));
                _ = viewIntent.SetPackage(_context.PackageName);
                _ = viewIntent.AddFlags(ActivityFlags.SingleTop | ActivityFlags.ClearTop);
                var piFlags = PendingIntentFlags.Immutable | PendingIntentFlags.UpdateCurrent;
                using var pending = PendingIntent.GetActivity(_context, notifId, viewIntent, piFlags);
                if (pending is not null)
                {
                    _ = builder.SetContentIntent(pending);
                }
            }

            _notificationManager.Notify(notifId, builder.Build());
            return true;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            return false;
        }
    }

    private void EnsureChannel()
    {
        if (_channelCreated || !OperatingSystem.IsAndroidVersionAtLeast(26) || _notificationManager is null)
        {
            return;
        }

        using var channel = new NotificationChannel(LiveChannelId, "Live Activities & Updates", NotificationImportance.Default)
        {
            Description = "Real-time promoted status-bar chips and ongoing progress activities."
        };
        channel.SetShowBadge(false);
        _notificationManager.CreateNotificationChannel(channel);
        _channelCreated = true;
    }

    private string ResolveContainerDirectory()
        => _context.CacheDir?.AbsolutePath ?? global::System.IO.Path.GetTempPath();

    private void UpsertRecord(MobileLiveActivityRecord record)
    {
        for (var i = 0; i < _activities.Count; i++)
        {
            if (string.Equals(_activities[i].ActivityId, record.ActivityId, StringComparison.Ordinal))
            {
                _activities.RemoveAt(i);
                break;
            }
        }

        _activities.Insert(0, record);
        ActivityChanged?.Invoke(PrimaryActivity);
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _ = EndAllAsync().AsTask();
    }
}
#pragma warning restore CA1422
#endif
