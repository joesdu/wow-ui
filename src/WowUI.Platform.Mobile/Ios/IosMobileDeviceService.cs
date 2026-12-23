#if IOS
#pragma warning disable CA1422 // Compatibility across iOS 15..27 SDKs
using System.Globalization;
using AVFoundation;
using Foundation;
using UIKit;
using WowUI.Platform.Abstractions;
using IosIoPath = System.IO.Path;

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

    /// <summary>Filename prefix for PNG camera captures saved into the iOS temporary directory (default <c>"wowui_capture_"</c>).</summary>
    public string PhotoFilePrefix { get; init; } = "wowui_capture_";

    /// <summary>Notification ID prefix used when posting notifications via <see cref="INotificationCenter"/> (default <c>"wowui_mobile_"</c>).</summary>
    public string NotificationIdPrefix { get; init; } = "wowui_mobile_";
}

/// <summary>
/// Framework-level iOS <see cref="IMobileDeviceFeatureService"/> bridging <see cref="INotificationCenter"/>,
/// a 44.1 kHz float32 PCM <see cref="AVAudioEngine"/>/<see cref="AVAudioPlayerNode"/> synthesizer,
/// <see cref="AVCaptureDeviceDiscoverySession"/> hardware camera lens probing,
/// native <see cref="UIImagePickerController"/> PNG camera capture,
/// <c>UIApplication.SetAlternateIconName</c> alternate app icon switching,
/// and background heartbeat telemetry.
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
    private readonly IosSynthAudioPlayer _audio = new();
    private readonly string _photoFilePrefix;
    private readonly string _notificationIdPrefix;
    private readonly Lock _stateLock = new();
    private Func<UIViewController?>? _presenterProvider;
    private CameraPickerDelegate? _activePickerDelegate;
    private System.Threading.Timer? _heartbeatTimer;
    private bool _serviceRunning;
    private int _heartbeatTicks;
    private MobileLauncherIconPreset _activeIcon;
    private int _notificationSeq;
    private int _captureSeq;
    private bool _disposed;

    /// <summary>Creates a live iOS mobile device feature service.</summary>
    /// <param name="notifications">Notification center used to deliver and clear iOS notifications.</param>
    /// <param name="permissions">Optional iOS runtime permission service used for notification and camera authorization checks.</param>
    /// <param name="options">Optional configuration for <c>Info.plist</c> alternate app icon names, capture prefix, and notification prefix.</param>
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
        _photoFilePrefix = string.IsNullOrWhiteSpace(_options.PhotoFilePrefix)
            ? "wowui_capture_"
            : _options.PhotoFilePrefix;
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

        _audio.PlaybackStateChanged += OnAudioStateChanged;
    }

    /// <summary>
    /// Binds or detaches the <see cref="UIViewController"/> presenter callback used by native modal flows
    /// such as <see cref="UIImagePickerController"/> camera capture.
    /// </summary>
    public void AttachPresenter(Func<UIViewController?>? presenterProvider)
    {
        lock (_stateLock)
        {
            _presenterProvider = presenterProvider;
        }
    }

    /// <inheritdoc />
    public bool IsNativeRuntime => true;

    /// <inheritdoc />
    public bool IsAudioPlaying => _audio.IsPlaying;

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
        return _audio.Start(preset, volume01);
    }

    /// <inheritdoc />
    public string StopAudio() => _audio.Stop();

    /// <inheritdoc />
    public void SetAudioVolume(float volume01) => _audio.SetVolume(volume01);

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

        if (_permissions is not null)
        {
            var status = _permissions.CheckStatus(MobilePermissionKind.Camera);
            if (status == MobilePermissionStatus.NotRequested)
            {
                _permissions.RequestPermission(MobilePermissionKind.Camera, (kind, granted) =>
                {
                    _ = kind;
                    if (_disposed)
                    {
                        return;
                    }

                    if (granted is MobilePermissionStatus.Granted or MobilePermissionStatus.Limited)
                    {
                        DispatchToMain(() => _ = PresentCameraPickerOnMainThread());
                    }
                    else
                    {
                        DispatchToMain(() => CameraCaptureCompleted?.Invoke(
                            new MobileCameraCaptureResult(false, null, 0, 0, $"Camera permission {granted}")));
                    }
                });
                return "Requesting iOS camera permission...";
            }

            if (status is MobilePermissionStatus.Denied or MobilePermissionStatus.PermanentlyDenied)
            {
                var deniedMsg = $"Camera permission {status}";
                DispatchToMain(() => CameraCaptureCompleted?.Invoke(
                    new MobileCameraCaptureResult(false, null, 0, 0, deniedMsg)));
                return deniedMsg;
            }
        }

        if (NSThread.IsMain)
        {
            return PresentCameraPickerOnMainThread();
        }

        DispatchToMain(() => _ = PresentCameraPickerOnMainThread());
        return "Launching iOS camera...";
    }

    private string PresentCameraPickerOnMainThread()
    {
        if (_disposed)
        {
            return "Device service disposed";
        }

        try
        {
            if (!UIImagePickerController.IsSourceTypeAvailable(UIImagePickerControllerSourceType.Camera))
            {
                const string unavailable = "Camera hardware unavailable on this iOS device/simulator";
                CameraCaptureCompleted?.Invoke(new MobileCameraCaptureResult(false, null, 0, 0, unavailable));
                return unavailable;
            }

            var presenter = ResolvePresenterOnMainThread();
            if (presenter is null)
            {
                const string noPresenter = "iOS camera capture requires an active UIViewController presenter";
                CameraCaptureCompleted?.Invoke(new MobileCameraCaptureResult(false, null, 0, 0, noPresenter));
                return noPresenter;
            }

            var picker = new UIImagePickerController
            {
                SourceType = UIImagePickerControllerSourceType.Camera,
                AllowsEditing = false
            };
            var pickerDelegate = new CameraPickerDelegate(this);
            _activePickerDelegate = pickerDelegate;
            picker.WeakDelegate = pickerDelegate;

            presenter.PresentViewController(picker, animated: true, completionHandler: null);
            return "Launched iOS camera";
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            _activePickerDelegate = null;
            var err = $"Camera launch error: {ex.Message}";
            CameraCaptureCompleted?.Invoke(new MobileCameraCaptureResult(false, null, 0, 0, err));
            return err;
        }
    }

    private void CompleteCameraCapture(UIImagePickerController picker, NSDictionary? mediaInfo, bool canceled)
    {
        picker.WeakDelegate = null;
        _activePickerDelegate = null;
        picker.DismissViewController(animated: true, completionHandler: null);

        if (_disposed)
        {
            return;
        }

        if (canceled || mediaInfo is null)
        {
            CameraCaptureCompleted?.Invoke(new MobileCameraCaptureResult(false, null, 0, 0, "Camera capture canceled"));
            return;
        }

        try
        {
            if (mediaInfo.ObjectForKey(UIImagePickerController.OriginalImage) is not UIImage image)
            {
                CameraCaptureCompleted?.Invoke(new MobileCameraCaptureResult(false, null, 0, 0, "No image returned by iOS camera"));
                return;
            }

            using var pngData = image.AsPNG();
            if (pngData is null)
            {
                CameraCaptureCompleted?.Invoke(new MobileCameraCaptureResult(false, null, 0, 0, "Failed to encode captured photo as PNG"));
                return;
            }

            var seq = Interlocked.Increment(ref _captureSeq);
            var filePath = IosIoPath.Combine(IosIoPath.GetTempPath(), string.Create(CultureInfo.InvariantCulture, $"{_photoFilePrefix}{seq}.png"));
            if (!pngData.Save(filePath, auxiliaryFile: true, out var saveError))
            {
                var errMsg = saveError?.LocalizedDescription ?? "Unknown file write error";
                CameraCaptureCompleted?.Invoke(new MobileCameraCaptureResult(false, null, 0, 0, $"Photo save failed: {errMsg}"));
                return;
            }

            var width = (int)(image.CGImage?.Width ?? (nint)MathF.Round((float)image.Size.Width));
            var height = (int)(image.CGImage?.Height ?? (nint)MathF.Round((float)image.Size.Height));
            var msg = string.Create(CultureInfo.InvariantCulture, $"Captured {width}x{height} PNG");
            CameraCaptureCompleted?.Invoke(new MobileCameraCaptureResult(true, filePath, width, height, msg));
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            CameraCaptureCompleted?.Invoke(new MobileCameraCaptureResult(false, null, 0, 0, $"Photo processing failed: {ex.Message}"));
        }
    }

    private UIViewController? ResolvePresenterOnMainThread()
    {
        Func<UIViewController?>? provider;
        lock (_stateLock)
        {
            provider = _presenterProvider;
        }

        var controller = provider?.Invoke();
        if (controller is null)
        {
            foreach (var scene in UIApplication.SharedApplication.ConnectedScenes)
            {
                if (scene is UIWindowScene windowScene)
                {
                    foreach (var window in windowScene.Windows)
                    {
                        if (window.IsKeyWindow && window.RootViewController is { } root)
                        {
                            controller = root;
                            break;
                        }
                    }

                    if (controller is not null)
                    {
                        break;
                    }
                }
            }
        }

        while (controller?.PresentedViewController is { } presented)
        {
            controller = presented;
        }

        return controller;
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

    private void OnAudioStateChanged(bool playing, string status)
        => DispatchToMain(() => AudioStateChanged?.Invoke(playing, status));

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
                ? string.Create(CultureInfo.InvariantCulture, $"Running (iOS Heartbeat) • Tick #{_heartbeatTicks}")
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
            _presenterProvider = null;
            _activePickerDelegate = null;
            _heartbeatTimer?.Dispose();
            _heartbeatTimer = null;
        }

        _audio.PlaybackStateChanged -= OnAudioStateChanged;
        _audio.Dispose();
    }

    private sealed class CameraPickerDelegate(IosMobileDeviceService owner) : UIImagePickerControllerDelegate
    {
        public override void FinishedPickingMedia(UIImagePickerController picker, NSDictionary info)
            => owner.CompleteCameraCapture(picker, info, canceled: false);

        public override void Canceled(UIImagePickerController picker)
            => owner.CompleteCameraCapture(picker, mediaInfo: null, canceled: true);
    }
}

/// <summary>
/// Real-time 44.1 kHz mono float32 PCM synthesizer backed by native iOS <see cref="AVAudioEngine"/>
/// and <see cref="AVAudioPlayerNode"/>, using <see cref="MobileSynthAudioGenerator"/> for identical
/// melody, ambient Cmaj7 pad, and chime synthesis as Android's <c>AudioTrack</c>.
/// </summary>
internal sealed unsafe class IosSynthAudioPlayer : IDisposable
{
    private readonly Lock _lock = new();
    private AVAudioEngine? _engine;
    private AVAudioPlayerNode? _player;
    private AVAudioPcmBuffer? _buffer;
    private float _volume = 0.7f;
    private int _generation;
    private bool _isPlaying;
    private bool _disposed;

    public bool IsPlaying
    {
        get
        {
            lock (_lock)
            {
                return _isPlaying;
            }
        }
    }

    public event Action<bool, string>? PlaybackStateChanged;

    public void SetVolume(float volume01)
    {
        var clamped = Math.Clamp(volume01, 0f, 1f);
        AVAudioPlayerNode? player;
        lock (_lock)
        {
            _volume = clamped;
            player = _player;
        }

        if (player is not null)
        {
            player.Volume = clamped;
        }
    }

    public string Start(MobileAudioPreset preset, float volume01)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        StopCore(notify: false);

        var vol = Math.Clamp(volume01, 0f, 1f);
        int gen;
        lock (_lock)
        {
            _volume = vol;
            gen = ++_generation;
        }

        try
        {
            var session = AVAudioSession.SharedInstance();
            _ = session.SetCategory(AVAudioSessionCategory.Playback);
            _ = session.SetActive(true, out _);

            using var format = new AVAudioFormat(
                AVAudioCommonFormat.PCMFloat32,
                MobileSynthAudioGenerator.SampleRate,
                1u,
                false);
            var sampleCount = MobileSynthAudioGenerator.GetCanonicalSampleCount(preset);
            var buffer = new AVAudioPcmBuffer(format, (uint)sampleCount)
            {
                FrameLength = (uint)sampleCount
            };

            if (buffer.FloatChannelData != IntPtr.Zero)
            {
                var channels = (float**)buffer.FloatChannelData;
                if (channels != null && channels[0] != null)
                {
                    MobileSynthAudioGenerator.FillFloatSamples(preset, new Span<float>(channels[0], sampleCount), 0);
                }
            }

            var engine = new AVAudioEngine();
            var player = new AVAudioPlayerNode { Volume = vol };
            engine.AttachNode(player);
            engine.Connect(player, engine.MainMixerNode, format);

            if (!engine.StartAndReturnError(out var startError))
            {
                player.Dispose();
                engine.Dispose();
                buffer.Dispose();
                var err = $"AVAudioEngine start failed: {startError?.LocalizedDescription ?? "Unknown"}";
                PlaybackStateChanged?.Invoke(false, err);
                return err;
            }

            lock (_lock)
            {
                if (_disposed || _generation != gen)
                {
                    engine.Stop();
                    player.Dispose();
                    engine.Dispose();
                    buffer.Dispose();
                    return "Stopped";
                }

                _engine = engine;
                _player = player;
                _buffer = buffer;
                _isPlaying = true;
            }

            if (preset == MobileAudioPreset.Chime)
            {
                player.ScheduleBuffer(buffer, () => OnChimeFinished(gen));
            }
            else
            {
                player.ScheduleBuffer(buffer, null, AVAudioPlayerNodeBufferOptions.Loops, null);
            }

            player.Play();

            var status = preset switch
            {
                MobileAudioPreset.Chime => "Playing UI Chime (AVAudioEngine)",
                MobileAudioPreset.AmbientPad => "Playing Cmaj7 Ambient Pad (AVAudioEngine)",
                _ => "Playing Synth Melody (AVAudioEngine)"
            };
            PlaybackStateChanged?.Invoke(true, status);
            return status;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            StopCore(notify: false);
            var err = $"Audio error: {ex.Message}";
            PlaybackStateChanged?.Invoke(false, err);
            return err;
        }
    }

    public string Stop()
    {
        StopCore(notify: true);
        return "Stopped";
    }

    private void OnChimeFinished(int generation)
    {
        lock (_lock)
        {
            if (_disposed || _generation != generation || !_isPlaying)
            {
                return;
            }
        }

        StopCore(notify: false);
        PlaybackStateChanged?.Invoke(false, "Chime Complete");
    }

    private void StopCore(bool notify)
    {
        AVAudioEngine? engine;
        AVAudioPlayerNode? player;
        AVAudioPcmBuffer? buffer;
        lock (_lock)
        {
            _generation++;
            _isPlaying = false;
            engine = _engine;
            player = _player;
            buffer = _buffer;
            _engine = null;
            _player = null;
            _buffer = null;
        }

        if (player is not null)
        {
            try
            {
                player.Stop();
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                Console.WriteLine($"[WowUI.iOS] AVAudioPlayerNode stop ignored: {ex.Message}");
            }

            player.Dispose();
        }

        if (engine is not null)
        {
            try
            {
                engine.Stop();
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                Console.WriteLine($"[WowUI.iOS] AVAudioEngine stop ignored: {ex.Message}");
            }

            engine.Dispose();
        }

        buffer?.Dispose();

        if (notify)
        {
            PlaybackStateChanged?.Invoke(false, "Stopped");
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        StopCore(notify: false);
    }
}
#pragma warning restore CA1422
#endif
