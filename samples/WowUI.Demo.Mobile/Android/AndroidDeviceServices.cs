#if ANDROID
#pragma warning disable CA1422 // Compatibility across Android API 24..37 SDKs
using System.Globalization;
using Android.App;
using Android.Content;
using Android.Content.PM;
using Android.OS;
using Android.Runtime;
using Android.Util;
using WowUI.Platform.Abstractions;
using WowUI.Platform.Mobile.Android;

namespace WowUI.Demo.Mobile.Android;

/// <summary>
/// Real Android Foreground Service (<c>foregroundServiceType="dataSync"</c>) running a 1-second background
/// telemetry heartbeat with a live ongoing status-bar notification that survives app backgrounding.
/// </summary>
[Service(
    Name = "dev.wowui.demo.mobile.TelemetryForegroundService",
    Exported = false,
    ForegroundServiceType = ForegroundService.TypeDataSync)]
public sealed class TelemetryForegroundService : Service
{
    public const string ChannelId = "wowui_fgs_telemetry";
    public const int NotificationId = 4101;
    private const string LogTag = "WowUI.FGS";

    private static readonly Lock s_stateLock = new();
    private static bool s_isRunning;
    private static int s_ticks;
    private static DateTimeOffset s_startedAtUtc;

    private System.Threading.Timer? _timer;

    /// <summary>Raised whenever service running state or tick count changes.</summary>
    public static event Action<MobileBackgroundServiceSnapshot>? StateChanged;

    public static MobileBackgroundServiceSnapshot GetSnapshot()
    {
        lock (s_stateLock)
        {
            if (!s_isRunning)
            {
                return new MobileBackgroundServiceSnapshot(false, s_ticks, s_ticks > 0 ? $"Stopped (Last Tick #{s_ticks})" : "Stopped");
            }

            var elapsedSec = Math.Max(0, (int)(DateTimeOffset.UtcNow - s_startedAtUtc).TotalSeconds);
            return new MobileBackgroundServiceSnapshot(
                true,
                s_ticks,
                string.Create(CultureInfo.InvariantCulture, $"Active Foreground Service • Tick #{s_ticks} ({elapsedSec}s)"));
        }
    }

    public override IBinder? OnBind(Intent? intent) => null;

    [return: GeneratedEnum]
    public override StartCommandResult OnStartCommand(Intent? intent, [GeneratedEnum] StartCommandFlags flags, int startId)
    {
        EnsureChannel();
        lock (s_stateLock)
        {
            s_isRunning = true;
            s_ticks = 1;
            s_startedAtUtc = DateTimeOffset.UtcNow;
        }

        var notification = BuildNotification(1, 0);
        if (OperatingSystem.IsAndroidVersionAtLeast(29))
        {
            StartForeground(NotificationId, notification, ForegroundService.TypeDataSync);
        }
        else
        {
            StartForeground(NotificationId, notification);
        }

        _timer?.Dispose();
        _timer = new System.Threading.Timer(OnTick, null, TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(1));
        NotifySnapshotChanged();
        Log.Info(LogTag, "Foreground service started (dataSync)");
        return StartCommandResult.Sticky;
    }

    public override void OnDestroy()
    {
        _timer?.Dispose();
        _timer = null;

        lock (s_stateLock)
        {
            s_isRunning = false;
        }

        try
        {
            if (OperatingSystem.IsAndroidVersionAtLeast(24))
            {
                StopForeground(StopForegroundFlags.Remove);
            }
            else
            {
                StopForeground(true);
            }
        }
        catch
        {
            // Ignore teardown races if service stopped early.
        }

        NotifySnapshotChanged();
        Log.Info(LogTag, "Foreground service stopped");
        base.OnDestroy();
    }

    private void OnTick(object? state)
    {
        int tick;
        int elapsedSec;
        lock (s_stateLock)
        {
            if (!s_isRunning)
            {
                return;
            }

            tick = ++s_ticks;
            elapsedSec = Math.Max(0, (int)(DateTimeOffset.UtcNow - s_startedAtUtc).TotalSeconds);
        }

        try
        {
            if (GetSystemService(NotificationService) is NotificationManager nm)
            {
                nm.Notify(NotificationId, BuildNotification(tick, elapsedSec));
            }
        }
        catch (Exception ex)
        {
            Log.Warn(LogTag, $"Failed updating foreground notification: {ex.Message}");
        }

        NotifySnapshotChanged();
    }

    private void EnsureChannel()
    {
        if (!OperatingSystem.IsAndroidVersionAtLeast(26))
        {
            return;
        }

        if (GetSystemService(NotificationService) is NotificationManager nm)
        {
            using var ch = new NotificationChannel(ChannelId, "Background Telemetry Service", NotificationImportance.Low)
            {
                Description = "Ongoing status notification while WowUI foreground background service is active."
            };
            ch.SetShowBadge(false);
            nm.CreateNotificationChannel(ch);
        }
    }

    private Notification BuildNotification(int tick, int elapsedSec)
    {
        using var launchIntent = new Intent(this, typeof(MainActivity));
        launchIntent.AddFlags(ActivityFlags.SingleTop | ActivityFlags.ClearTop);
        var piFlags = OperatingSystem.IsAndroidVersionAtLeast(23)
            ? PendingIntentFlags.Immutable | PendingIntentFlags.UpdateCurrent
            : PendingIntentFlags.UpdateCurrent;
        using var pendingIntent = PendingIntent.GetActivity(this, 4102, launchIntent, piFlags);

        using var builder = OperatingSystem.IsAndroidVersionAtLeast(26)
            ? new Notification.Builder(this, ChannelId)
            : new Notification.Builder(this);

        builder.SetContentTitle("WowUI Background Service")
               .SetContentText(string.Create(CultureInfo.InvariantCulture, $"Heartbeat Tick #{tick} • Uptime {elapsedSec}s"))
               .SetSmallIcon(global::Android.Resource.Drawable.IcMediaPlay)
               .SetOngoing(true)
               .SetOnlyAlertOnce(true);

        if (pendingIntent is not null)
        {
            builder.SetContentIntent(pendingIntent);
        }

        return builder.Build();
    }

    private static void NotifySnapshotChanged()
    {
        var snap = GetSnapshot();
        var handlers = StateChanged;
        if (handlers is null)
        {
            return;
        }

        if (Looper.MainLooper is { } mainLooper)
        {
            new Handler(mainLooper).Post(() => handlers.Invoke(snap));
        }
        else
        {
            handlers.Invoke(snap);
        }
    }
}

/// <summary>
/// Thin adapter plugging app-declared <see cref="TelemetryForegroundService"/> into the framework
/// <see cref="AndroidMobileDeviceService"/> via <see cref="IAndroidForegroundServiceController"/>.
/// </summary>
internal sealed class TelemetryForegroundServiceController : IAndroidForegroundServiceController
{
    private const string LogTag = "WowUI.FGS";

    public event Action<MobileBackgroundServiceSnapshot>? StateChanged
    {
        add => TelemetryForegroundService.StateChanged += value;
        remove => TelemetryForegroundService.StateChanged -= value;
    }

    public MobileBackgroundServiceSnapshot GetSnapshot()
        => TelemetryForegroundService.GetSnapshot();

    public string Start(Context context)
    {
        try
        {
            using var intent = new Intent(context, typeof(TelemetryForegroundService));
            if (OperatingSystem.IsAndroidVersionAtLeast(26))
            {
                context.StartForegroundService(intent);
            }
            else
            {
                context.StartService(intent);
            }

            return "Starting Foreground Service...";
        }
        catch (Exception ex)
        {
            Log.Warn(LogTag, $"StartBackgroundService failed: {ex.Message}");
            return $"Service error: {ex.Message}";
        }
    }

    public string Stop(Context context)
    {
        try
        {
            using var intent = new Intent(context, typeof(TelemetryForegroundService));
            _ = context.StopService(intent);
            return "Stopped";
        }
        catch (Exception ex)
        {
            Log.Warn(LogTag, $"StopBackgroundService failed: {ex.Message}");
            return $"Stop error: {ex.Message}";
        }
    }
}
#pragma warning restore CA1422
#endif
