using System.Globalization;
using WowUI.Platform.Abstractions;

namespace WowUI.Demo.Mobile;

/// <summary>Built-in procedural PCM audio synthesis presets playable offline with zero bundled audio files.</summary>
public enum MobileAudioPreset : byte
{
    Melody = 0,
    AmbientPad = 1,
    Chime = 2
}

/// <summary>Selectable dynamic Android launcher icon aliases configured via <c>&lt;activity-alias&gt;</c>.</summary>
public enum MobileLauncherIconPreset : byte
{
    Blue = 0,
    Dark = 1,
    Emerald = 2
}

/// <summary>Snapshot of the mobile background / foreground service state.</summary>
public readonly record struct MobileBackgroundServiceSnapshot(
    bool IsRunning,
    int HeartbeatTicks,
    string StatusText);

/// <summary>Snapshot of a camera photo capture returned to the UI for live <c>&lt;img /&gt;</c> preview.</summary>
public readonly record struct MobileCameraCaptureResult(
    bool Success,
    string? ImagePath,
    int Width,
    int Height,
    string Message);

/// <summary>
/// Platform-agnostic bridge exposing native mobile capabilities (notifications, foreground/background service,
/// audio synthesis playback, camera lens probe &amp; capture, and dynamic launcher icon switching) to
/// <see cref="MobileShowcaseApp"/> with deterministic headless fallbacks for desktop tests and non-Android hosts.
/// </summary>
public interface IMobileDeviceFeatureService : IDisposable
{
    /// <summary>True when backed by live Android OS APIs rather than headless simulation.</summary>
    bool IsNativeRuntime { get; }

    /// <summary>Raised on the UI thread whenever background service heartbeat ticks or state change.</summary>
    event Action<MobileBackgroundServiceSnapshot>? BackgroundServiceChanged;

    /// <summary>Raised on the UI thread whenever audio playback starts, pauses, or completes.</summary>
    event Action<bool, string>? AudioStateChanged;

    /// <summary>Raised on the UI thread when an asynchronous camera capture completes or is cancelled.</summary>
    event Action<MobileCameraCaptureResult>? CameraCaptureCompleted;

    // ---- Notifications ----
    string SendNotification(string title, string body, bool urgent, int? badgeCount = null);
    void ClearNotifications();

    // ---- Background / Foreground Service ----
    MobileBackgroundServiceSnapshot GetBackgroundServiceSnapshot();
    string StartBackgroundService();
    string StopBackgroundService();

    // ---- Audio Playback ----
    bool IsAudioPlaying { get; }
    string StartAudio(MobileAudioPreset preset, float volume01);
    string StopAudio();
    void SetAudioVolume(float volume01);

    // ---- Camera ----
    string GetCameraHardwareSummary();
    string LaunchCameraCapture();

    // ---- Dynamic Launcher / Desktop Icon ----
    MobileLauncherIconPreset GetActiveLauncherIcon();
    string SwitchLauncherIcon(MobileLauncherIconPreset preset);
}

/// <summary>Deterministic headless implementation used on desktop <c>net11.0</c>, iOS fallback, and unit tests.</summary>
public sealed class HeadlessMobileDeviceFeatureService : IMobileDeviceFeatureService
{
    private readonly INotificationCenter? _notifications;
    private bool _serviceRunning;
    private int _heartbeatTicks;
    private bool _audioPlaying;
    private float _audioVolume = 0.7f;
    private MobileLauncherIconPreset _activeIcon = MobileLauncherIconPreset.Blue;
    private int _notificationSeq;
    private int _captureSeq;

    public HeadlessMobileDeviceFeatureService(INotificationCenter? notifications = null)
    {
        _notifications = notifications;
    }

    /// <inheritdoc />
    public bool IsNativeRuntime => false;

    /// <inheritdoc />
    public bool IsAudioPlaying => _audioPlaying;

    /// <inheritdoc />
    public event Action<MobileBackgroundServiceSnapshot>? BackgroundServiceChanged;

    /// <inheritdoc />
    public event Action<bool, string>? AudioStateChanged;

    /// <inheritdoc />
    public event Action<MobileCameraCaptureResult>? CameraCaptureCompleted;

    /// <inheritdoc />
    public string SendNotification(string title, string body, bool urgent, int? badgeCount = null)
    {
        _notificationSeq++;
        if (_notifications is not null)
        {
            var req = new NotificationRequest
            {
                Title = title,
                Body = body,
                Urgency = urgent ? NotificationUrgency.Critical : NotificationUrgency.Normal,
                BadgeCount = badgeCount ?? _notificationSeq
            };
            var vt = _notifications.ShowAsync(req);
            if (!vt.IsCompletedSuccessfully)
            {
                _ = vt.AsTask();
            }
        }

        return string.Create(
            CultureInfo.InvariantCulture,
            $"Posted #{_notificationSeq} ({(urgent ? "Urgent" : "Normal")})");
    }

    /// <inheritdoc />
    public void ClearNotifications() => _notifications?.ClearAll();

    /// <inheritdoc />
    public MobileBackgroundServiceSnapshot GetBackgroundServiceSnapshot()
        => new(
            _serviceRunning,
            _heartbeatTicks,
            _serviceRunning
                ? string.Create(CultureInfo.InvariantCulture, $"Running (Simulated) • Tick #{_heartbeatTicks}")
                : "Stopped");

    /// <inheritdoc />
    public string StartBackgroundService()
    {
        _serviceRunning = true;
        _heartbeatTicks++;
        var snap = GetBackgroundServiceSnapshot();
        BackgroundServiceChanged?.Invoke(snap);
        return snap.StatusText;
    }

    /// <inheritdoc />
    public string StopBackgroundService()
    {
        _serviceRunning = false;
        var snap = GetBackgroundServiceSnapshot();
        BackgroundServiceChanged?.Invoke(snap);
        return "Stopped";
    }

    /// <inheritdoc />
    public string StartAudio(MobileAudioPreset preset, float volume01)
    {
        _audioVolume = Math.Clamp(volume01, 0f, 1f);
        _audioPlaying = preset != MobileAudioPreset.Chime;
        var status = preset == MobileAudioPreset.Chime
            ? string.Create(CultureInfo.InvariantCulture, $"Played Chime ({_audioVolume * 100f:F0}%)")
            : string.Create(CultureInfo.InvariantCulture, $"Playing {preset} ({_audioVolume * 100f:F0}%)");
        AudioStateChanged?.Invoke(_audioPlaying, status);
        return status;
    }

    /// <inheritdoc />
    public string StopAudio()
    {
        _audioPlaying = false;
        AudioStateChanged?.Invoke(false, "Stopped");
        return "Stopped";
    }

    /// <inheritdoc />
    public void SetAudioVolume(float volume01)
        => _audioVolume = Math.Clamp(volume01, 0f, 1f);

    /// <inheritdoc />
    public string GetCameraHardwareSummary() => "Simulated Camera (Back + Front)";

    /// <inheritdoc />
    public string LaunchCameraCapture()
    {
        _captureSeq++;
        var result = new MobileCameraCaptureResult(
            Success: true,
            ImagePath: null,
            Width: 640,
            Height: 480,
            Message: string.Create(CultureInfo.InvariantCulture, $"Simulated capture #{_captureSeq} (640x480)"));
        CameraCaptureCompleted?.Invoke(result);
        return result.Message;
    }

    /// <inheritdoc />
    public MobileLauncherIconPreset GetActiveLauncherIcon() => _activeIcon;

    /// <inheritdoc />
    public string SwitchLauncherIcon(MobileLauncherIconPreset preset)
    {
        _activeIcon = preset;
        return $"Icon switched to {preset} (Simulated)";
    }

    /// <inheritdoc />
    public void Dispose()
    {
        _serviceRunning = false;
        _audioPlaying = false;
    }
}
