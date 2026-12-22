using System.Globalization;

namespace WowUI.Platform.Abstractions;

/// <summary>Built-in procedural PCM audio synthesis presets playable offline with zero bundled audio files.</summary>
public enum MobileAudioPreset : byte
{
    /// <summary>Repeating synthesized bell-like melodic sequence.</summary>
    Melody = 0,

    /// <summary>Warm sustained ambient Cmaj7 chord pad with gentle LFO modulation.</summary>
    AmbientPad = 1,

    /// <summary>Short one-shot UI chime sequence.</summary>
    Chime = 2
}

/// <summary>Selectable dynamic mobile launcher icon presets (Android <c>&lt;activity-alias&gt;</c> or iOS alternate app icons).</summary>
public enum MobileLauncherIconPreset : byte
{
    /// <summary>Default blue launcher icon preset.</summary>
    Blue = 0,

    /// <summary>Dark theme launcher icon preset.</summary>
    Dark = 1,

    /// <summary>Emerald accent launcher icon preset.</summary>
    Emerald = 2
}

/// <summary>Snapshot of the mobile background / foreground service state.</summary>
/// <param name="IsRunning">True when the background or foreground service is currently active.</param>
/// <param name="HeartbeatTicks">Monotonic count of telemetry heartbeat ticks emitted since start.</param>
/// <param name="StatusText">Human-readable service state summary for UI display.</param>
public readonly record struct MobileBackgroundServiceSnapshot(
    bool IsRunning,
    int HeartbeatTicks,
    string StatusText);

/// <summary>Snapshot of a camera photo capture returned to the UI for live <c>&lt;img /&gt;</c> preview.</summary>
/// <param name="Success">True when an image was captured and persisted successfully.</param>
/// <param name="ImagePath">Local filesystem path to the captured image, or <see langword="null"/> when unavailable or simulated.</param>
/// <param name="Width">Captured image width in pixels.</param>
/// <param name="Height">Captured image height in pixels.</param>
/// <param name="Message">Human-readable capture outcome or error message.</param>
public readonly record struct MobileCameraCaptureResult(
    bool Success,
    string? ImagePath,
    int Width,
    int Height,
    string Message);

/// <summary>
/// Platform-agnostic bridge exposing native mobile capabilities (notifications, foreground/background service,
/// audio synthesis playback, camera lens probe &amp; capture, and dynamic launcher icon switching) to
/// applications with deterministic headless fallbacks for desktop tests and non-mobile hosts.
/// </summary>
public interface IMobileDeviceFeatureService : IDisposable
{
    /// <summary>True when backed by live mobile OS APIs (Android / iOS) rather than headless simulation.</summary>
    bool IsNativeRuntime { get; }

    /// <summary>Raised on the UI thread whenever background service heartbeat ticks or state change.</summary>
    event Action<MobileBackgroundServiceSnapshot>? BackgroundServiceChanged;

    /// <summary>Raised on the UI thread whenever audio playback starts, pauses, or completes.</summary>
    event Action<bool, string>? AudioStateChanged;

    /// <summary>Raised on the UI thread when an asynchronous camera capture completes or is cancelled.</summary>
    event Action<MobileCameraCaptureResult>? CameraCaptureCompleted;

    // ---- Notifications ----

    /// <summary>Posts a local OS notification and returns a human-readable status message.</summary>
    /// <param name="title">Notification title.</param>
    /// <param name="body">Notification body message.</param>
    /// <param name="urgent">When <see langword="true"/>, marks the alert as critical / high urgency.</param>
    /// <param name="badgeCount">Optional badge count to associate with the notification.</param>
    string SendNotification(string title, string body, bool urgent, int? badgeCount = null);

    /// <summary>Clears all delivered notifications owned by the application.</summary>
    void ClearNotifications();

    // ---- Background / Foreground Service ----

    /// <summary>Returns the current background or foreground service telemetry snapshot.</summary>
    MobileBackgroundServiceSnapshot GetBackgroundServiceSnapshot();

    /// <summary>Starts the background or foreground service and returns a human-readable status message.</summary>
    string StartBackgroundService();

    /// <summary>Stops the background or foreground service and returns a human-readable status message.</summary>
    string StopBackgroundService();

    // ---- Audio Playback ----

    /// <summary>True while procedural audio synthesis playback is currently active.</summary>
    bool IsAudioPlaying { get; }

    /// <summary>Starts procedural audio playback for <paramref name="preset"/> at normalized <paramref name="volume01"/> (<c>0..1</c>).</summary>
    /// <param name="preset">Synthesizer preset to play.</param>
    /// <param name="volume01">Normalized gain clamped to <c>[0, 1]</c>.</param>
    string StartAudio(MobileAudioPreset preset, float volume01);

    /// <summary>Stops any active audio playback and returns a human-readable status message.</summary>
    string StopAudio();

    /// <summary>Updates the active audio playback volume clamped to <c>[0, 1]</c>.</summary>
    /// <param name="volume01">Normalized gain clamped to <c>[0, 1]</c>.</param>
    void SetAudioVolume(float volume01);

    // ---- Camera ----

    /// <summary>Probes available camera hardware lenses and returns a human-readable summary.</summary>
    string GetCameraHardwareSummary();

    /// <summary>Initiates a camera photo capture and returns an immediate launch status message.</summary>
    string LaunchCameraCapture();

    // ---- Dynamic Launcher / Desktop Icon ----

    /// <summary>Returns the currently active launcher icon preset.</summary>
    MobileLauncherIconPreset GetActiveLauncherIcon();

    /// <summary>Switches the application launcher icon to <paramref name="preset"/> and returns a human-readable status message.</summary>
    /// <param name="preset">Target launcher icon preset.</param>
    string SwitchLauncherIcon(MobileLauncherIconPreset preset);
}

/// <summary>Deterministic headless implementation used on desktop <c>net11.0</c>, fallback hosts, and unit tests.</summary>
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

    /// <summary>Creates a deterministic headless device feature service optionally wired to <paramref name="notifications"/>.</summary>
    /// <param name="notifications">Optional notification center receiving simulated alert deliveries.</param>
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
        return string.Create(CultureInfo.InvariantCulture, $"Icon switched to {preset} (Simulated)");
    }

    /// <inheritdoc />
    public void Dispose()
    {
        _serviceRunning = false;
        _audioPlaying = false;
    }
}
