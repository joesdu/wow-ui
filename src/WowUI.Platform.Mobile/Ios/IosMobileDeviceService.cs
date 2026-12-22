#if IOS
using System.Globalization;
using AVFoundation;
using Foundation;
using UIKit;
using WowUI.Platform.Abstractions;

namespace WowUI.Platform.Mobile.Ios;

/// <summary>
/// Configuration options for <see cref="IosMobileDeviceService"/> allowing applications to map
/// <see cref="MobileLauncherIconPreset"/> entries to <c>CFBundleAlternateIcons</c> declared in <c>Info.plist</c>.
/// </summary>
public sealed record IosMobileDeviceServiceOptions
{
    /// <summary>
    /// Optional mapping from <see cref="MobileLauncherIconPreset"/> values to alternate icon names declared under
    /// <c>CFBundleIcons -&gt; CFBundleAlternateIcons</c> in <c>Info.plist</c> (<see langword="null"/> or empty selects the primary app icon).
    /// </summary>
    public IReadOnlyDictionary<MobileLauncherIconPreset, string?>? AlternateIconNames { get; init; }

    /// <summary>
    /// Default launcher icon preset mapped to the primary application icon when no alternate icon is active
    /// (defaults to <see cref="MobileLauncherIconPreset.Blue"/>).
    /// </summary>
    public MobileLauncherIconPreset DefaultLauncherIcon { get; init; } = MobileLauncherIconPreset.Blue;

    /// <summary>Notification ID prefix used when posting notifications via <see cref="INotificationCenter"/> (default <c>"wowui_mobile_"</c>).</summary>
    public string NotificationIdPrefix { get; init; } = "wowui_mobile_";
}

/// <summary>
/// Framework-level iOS <see cref="IMobileDeviceFeatureService"/> bridging <see cref="INotificationCenter"/>,
/// <see cref="AVCaptureDeviceDiscoverySession"/> hardware camera lens probing,
/// <c>UIApplication.SetAlternateIconName</c> alternate app icon switching,
/// and crash-safe background heartbeat and audio state fallbacks.
/// </summary>
public sealed class IosMobileDeviceService : IMobileDeviceFeatureService
{
    private static readonly AVCaptureDeviceType[] s_cameraDeviceTypes =
    [
        AVCaptureDeviceType.BuiltInWideAngleCamera,
        AVCaptureDeviceType.BuiltInUltraWideCamera,
        AVCaptureDeviceType.BuiltInTelephotoCamera,
        AVCaptureDeviceType.BuiltInTrueDepthCamera
    ];

    private readonly INotificationCenter _notifications;
    private readonly IMobilePermissionService? _permissions;
    private readonly IosMobileDeviceServiceOptions _options;
    private readonly Dictionary<MobileLauncherIconPreset, string?>? _alternateIconNames;
    private readonly string _notificationIdPrefix;
    private readonly Lock _stateLock = new();
    private System.Threading.Timer? _heartbeatTimer;
    private bool _serviceRunning;
    private int _heartbeatTicks;
    private bool _audioPlaying;
    private float _audioVolume = 0.7f;
    private MobileLauncherIconPreset _activeIcon;
    private int _notificationSeq;
    private bool _disposed;

    /// <summary>Creates a live iOS mobile device feature service.</summary>
    /// <param name="notifications">Notification center used to deliver and clear iOS notifications.</param>
    /// <param name="permissions">Optional iOS runtime permission service used for notification authorization checks.</param>
    /// <param name="options">Optional configuration for <c>Info.plist</c> alternate app icon names and prefixes.</param>
    public IosMobileDeviceService(
        INotificationCenter notifications,
        IMobilePermissionService? permissions = null,
        IosMobileDeviceServiceOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(notifications);

        _notifications = notifications;
        _permissions = permissions;
        _options = options ?? new IosMobileDeviceServiceOptions();
        _activeIcon = _options.DefaultLauncherIcon;
        _notificationIdPrefix = string.IsNullOrWhiteSpace(_options.NotificationIdPrefix)
            ? "wowui_mobile_"
            : _options.NotificationIdPrefix;

        if (_options.AlternateIconNames is { Count: > 0 } icons)
        {
            _alternateIconNames = new Dictionary<MobileLauncherIconPreset, string?>(icons.Count);
            foreach (var kvp in icons)
            {
                _alternateIconNames[kvp.Key] = string.IsNullOrWhiteSpace(kvp.Value) ? null : kvp.Value;
            }
        }
    }

    /// <inheritdoc />
    public bool IsNativeRuntime => true;

    /// <inheritdoc />
    public bool IsAudioPlaying
    {
        get
        {
            lock (_stateLock)
            {
                return _audioPlaying;
            }
        }
    }

    /// <inheritdoc />
    public event Action<MobileBackgroundServiceSnapshot>? BackgroundServiceChanged;

    /// <inheritdoc />
    public event Action<bool, string>? AudioStateChanged;

    /// <inheritdoc />
    public event Action<MobileCameraCaptureResult>? CameraCaptureCompleted;

    /// <inheritdoc />
    public string SendNotification(string title, string body, bool urgent, int? badgeCount = null)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        if (_permissions is not null
            && _permissions.CheckStatus(MobilePermissionKind.Notifications) == MobilePermissionStatus.NotRequested)
        {
            _permissions.RequestPermission(MobilePermissionKind.Notifications, (kind, status) =>
            {
                _ = kind;
                if (!_disposed && status is MobilePermissionStatus.Granted or MobilePermissionStatus.Limited)
                {
                    _ = PostNotificationCore(title, body, urgent, badgeCount);
                }
            });
            return "Requesting iOS notification authorization...";
        }

        return PostNotificationCore(title, body, urgent, badgeCount);
    }

    /// <inheritdoc />
    public void ClearNotifications()
    {
        if (!_disposed)
        {
            _notifications.ClearAll();
        }
    }

    /// <inheritdoc />
    public MobileBackgroundServiceSnapshot GetBackgroundServiceSnapshot()
    {
        lock (_stateLock)
        {
            return CreateBackgroundSnapshotLocked();
        }
    }

    /// <inheritdoc />
    public string StartBackgroundService()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        MobileBackgroundServiceSnapshot snap;
        lock (_stateLock)
        {
            _serviceRunning = true;
            _heartbeatTicks++;
            _heartbeatTimer?.Dispose();
            _heartbeatTimer = new System.Threading.Timer(
                OnHeartbeatTick,
                null,
                TimeSpan.FromSeconds(1),
                TimeSpan.FromSeconds(1));
            snap = CreateBackgroundSnapshotLocked();
        }

        DispatchToMain(() => BackgroundServiceChanged?.Invoke(snap));
        return snap.StatusText;
    }

    /// <inheritdoc />
    public string StopBackgroundService()
    {
        MobileBackgroundServiceSnapshot snap;
        lock (_stateLock)
        {
            _serviceRunning = false;
            _heartbeatTimer?.Dispose();
            _heartbeatTimer = null;
            snap = CreateBackgroundSnapshotLocked();
        }

        if (!_disposed)
        {
            DispatchToMain(() => BackgroundServiceChanged?.Invoke(snap));
        }

        return "Stopped";
    }

    /// <inheritdoc />
    public string StartAudio(MobileAudioPreset preset, float volume01)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        var playing = preset != MobileAudioPreset.Chime;
        float effectiveVolume;
        lock (_stateLock)
        {
            _audioVolume = Math.Clamp(volume01, 0f, 1f);
            _audioPlaying = playing;
            effectiveVolume = _audioVolume;
        }

        var status = preset == MobileAudioPreset.Chime
            ? string.Create(CultureInfo.InvariantCulture, $"Played Chime ({effectiveVolume * 100f:F0}%)")
            : string.Create(CultureInfo.InvariantCulture, $"Playing {preset} (iOS Fallback, {effectiveVolume * 100f:F0}%)");
        DispatchToMain(() => AudioStateChanged?.Invoke(playing, status));
        return status;
    }

    /// <inheritdoc />
    public string StopAudio()
    {
        lock (_stateLock)
        {
            _audioPlaying = false;
        }

        if (!_disposed)
        {
            DispatchToMain(() => AudioStateChanged?.Invoke(false, "Stopped"));
        }

        return "Stopped";
    }

    /// <inheritdoc />
    public void SetAudioVolume(float volume01)
    {
        lock (_stateLock)
        {
            _audioVolume = Math.Clamp(volume01, 0f, 1f);
        }
    }

    /// <inheritdoc />
    public string GetCameraHardwareSummary()
    {
        try
        {
            using var discovery = AVCaptureDeviceDiscoverySession.Create(
                s_cameraDeviceTypes,
                AVMediaTypes.Video,
                AVCaptureDevicePosition.Unspecified);
            var devices = discovery?.Devices;
            if (devices is null || devices.Length == 0)
            {
                return "No camera hardware detected";
            }

            var back = 0;
            var front = 0;
            var hasFlash = false;
            for (var i = 0; i < devices.Length; i++)
            {
                var device = devices[i];
                if (device.Position == AVCaptureDevicePosition.Back)
                {
                    back++;
                }
                else if (device.Position == AVCaptureDevicePosition.Front)
                {
                    front++;
                }

                if (device.HasFlash)
                {
                    hasFlash = true;
                }
            }

            return string.Create(
                CultureInfo.InvariantCulture,
                $"{devices.Length} Camera(s): {back} Back, {front} Front{(hasFlash ? " • Flash" : string.Empty)}");
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            return $"Camera probe error: {ex.Message}";
        }
    }

    /// <inheritdoc />
    public string LaunchCameraCapture()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        var hasCameraSource = false;
        if (NSThread.IsMain)
        {
            try
            {
                hasCameraSource = UIImagePickerController.IsSourceTypeAvailable(UIImagePickerControllerSourceType.Camera);
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                Console.WriteLine($"[WowUI.iOS] Camera source probe failed: {ex.Message}");
            }
        }

        var message = hasCameraSource
            ? "iOS camera capture requires a UIViewController camera presenter"
            : "Camera capture unavailable on this iOS device/simulator";
        DispatchToMain(() => CameraCaptureCompleted?.Invoke(new MobileCameraCaptureResult(false, null, 0, 0, message)));
        return message;
    }

    /// <inheritdoc />
    public MobileLauncherIconPreset GetActiveLauncherIcon()
    {
        if (_disposed || !NSThread.IsMain || _alternateIconNames is null || _alternateIconNames.Count == 0)
        {
            return _activeIcon;
        }

        try
        {
            if (!UIApplication.SharedApplication.SupportsAlternateIcons)
            {
                return _activeIcon;
            }

            var currentName = UIApplication.SharedApplication.AlternateIconName;
            if (string.IsNullOrEmpty(currentName))
            {
                _activeIcon = ResolvePrimaryPreset();
                return _activeIcon;
            }

            foreach (var kvp in _alternateIconNames)
            {
                if (string.Equals(kvp.Value, currentName, StringComparison.Ordinal))
                {
                    _activeIcon = kvp.Key;
                    return _activeIcon;
                }
            }
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            Console.WriteLine($"[WowUI.iOS] GetActiveLauncherIcon failed: {ex.Message}");
        }

        return _activeIcon;
    }

    /// <inheritdoc />
    public string SwitchLauncherIcon(MobileLauncherIconPreset preset)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        if (_alternateIconNames is null || _alternateIconNames.Count == 0)
        {
            return string.Create(
                CultureInfo.InvariantCulture,
                $"Alternate app icons not configured in Info.plist (requested {preset})");
        }

        string? targetIconName;
        if (_alternateIconNames.TryGetValue(preset, out var configured))
        {
            targetIconName = configured;
        }
        else if (preset == _options.DefaultLauncherIcon)
        {
            targetIconName = null;
        }
        else
        {
            return string.Create(CultureInfo.InvariantCulture, $"No iOS alternate icon configured for {preset}");
        }

        if (targetIconName is not null && !IsAlternateIconDeclaredInBundle(targetIconName))
        {
            return string.Create(
                CultureInfo.InvariantCulture,
                $"Alternate icon '{targetIconName}' is not declared in Info.plist");
        }

        if (NSThread.IsMain)
        {
            return ApplyAlternateIconOnMainThread(preset, targetIconName);
        }

        DispatchToMain(() => _ = ApplyAlternateIconOnMainThread(preset, targetIconName));
        return string.Create(CultureInfo.InvariantCulture, $"Switching iOS app icon to {preset}...");
    }

    private string ApplyAlternateIconOnMainThread(MobileLauncherIconPreset preset, string? targetIconName)
    {
        if (_disposed)
        {
            return "Device service disposed";
        }

        try
        {
            if (!UIApplication.SharedApplication.SupportsAlternateIcons)
            {
                return "Alternate app icons are not supported on this iOS device";
            }

            UIApplication.SharedApplication.SetAlternateIconName(targetIconName, error =>
            {
                if (_disposed)
                {
                    return;
                }

                if (error is null)
                {
                    _activeIcon = preset;
                }
                else
                {
                    Console.WriteLine(
                        $"[WowUI.iOS] SetAlternateIconName('{targetIconName ?? "<primary>"}') failed: {error.LocalizedDescription}");
                }
            });

            _activeIcon = preset;
            return string.Create(CultureInfo.InvariantCulture, $"App icon switched to {preset}");
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            Console.WriteLine($"[WowUI.iOS] SwitchLauncherIcon failed: {ex.Message}");
            return $"Icon switch error: {ex.Message}";
        }
    }

    private MobileLauncherIconPreset ResolvePrimaryPreset()
    {
        if (_alternateIconNames is not null)
        {
            foreach (var kvp in _alternateIconNames)
            {
                if (string.IsNullOrEmpty(kvp.Value))
                {
                    return kvp.Key;
                }
            }
        }

        return _options.DefaultLauncherIcon;
    }

    private static bool IsAlternateIconDeclaredInBundle(string iconName)
    {
        try
        {
            if (NSBundle.MainBundle.ObjectForInfoDictionary("CFBundleIcons") is not NSDictionary bundleIcons)
            {
                return false;
            }

            using var altKey = new NSString("CFBundleAlternateIcons");
            if (bundleIcons.ObjectForKey(altKey) is not NSDictionary alternateIcons)
            {
                return false;
            }

            using var iconKey = new NSString(iconName);
            return alternateIcons.ObjectForKey(iconKey) is not null;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            Console.WriteLine($"[WowUI.iOS] Info.plist alternate icon check failed: {ex.Message}");
            return false;
        }
    }

    private string PostNotificationCore(string title, string body, bool urgent, int? badgeCount)
    {
        var seq = Interlocked.Increment(ref _notificationSeq);
        var request = new NotificationRequest
        {
            Title = title,
            Body = body,
            Id = string.Create(CultureInfo.InvariantCulture, $"{_notificationIdPrefix}{seq}"),
            Urgency = urgent ? NotificationUrgency.Critical : NotificationUrgency.Normal,
            BadgeCount = badgeCount ?? seq
        };

        var vt = _notifications.ShowAsync(request);
        if (vt.IsCompletedSuccessfully)
        {
            var result = vt.Result;
            return result.Succeeded
                ? string.Create(CultureInfo.InvariantCulture, $"Posted #{seq} ({(urgent ? "Urgent" : "Normal")})")
                : $"Failed: {result.ErrorMessage ?? "Unknown"}";
        }

        _ = vt.AsTask();
        return string.Create(CultureInfo.InvariantCulture, $"Posted #{seq} ({(urgent ? "Urgent" : "Normal")})");
    }

    private void OnHeartbeatTick(object? state)
    {
        _ = state;
        MobileBackgroundServiceSnapshot snap;
        lock (_stateLock)
        {
            if (_disposed || !_serviceRunning)
            {
                return;
            }

            _heartbeatTicks++;
            snap = CreateBackgroundSnapshotLocked();
        }

        DispatchToMain(() => BackgroundServiceChanged?.Invoke(snap));
    }

    private MobileBackgroundServiceSnapshot CreateBackgroundSnapshotLocked()
        => new(
            _serviceRunning,
            _heartbeatTicks,
            _serviceRunning
                ? string.Create(CultureInfo.InvariantCulture, $"Running (iOS Simulated) • Tick #{_heartbeatTicks}")
                : _heartbeatTicks > 0
                    ? string.Create(CultureInfo.InvariantCulture, $"Stopped (Last Tick #{_heartbeatTicks})")
                    : "Stopped");

    private void DispatchToMain(Action action)
    {
        if (_disposed)
        {
            return;
        }

        if (NSThread.IsMain)
        {
            action();
        }
        else
        {
            NSRunLoop.Main.BeginInvokeOnMainThread(() =>
            {
                if (!_disposed)
                {
                    action();
                }
            });
        }
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        lock (_stateLock)
        {
            _disposed = true;
            _serviceRunning = false;
            _audioPlaying = false;
            _heartbeatTimer?.Dispose();
            _heartbeatTimer = null;
        }
    }
}
#endif
