#if ANDROID
#pragma warning disable CA1422 // Compatibility across Android API 24..37 SDKs
using System.Globalization;
using Android.App;
using Android.Content;
using Android.Content.PM;
using Android.Graphics;
using Android.Hardware.Camera2;
using Android.Media;
using Android.OS;
using Android.Provider;
using Android.Util;
using WowUI.Platform.Abstractions;
using AndroidFileStream = System.IO.FileStream;
using AndroidIoPath = System.IO.Path;

namespace WowUI.Platform.Mobile.Android;

/// <summary>
/// Optional application-provided controller bridging an app-declared Android <see cref="Service"/>
/// (<c>[Service]</c> manifest entry) into <see cref="AndroidMobileDeviceService"/>.
/// </summary>
public interface IAndroidForegroundServiceController
{
    /// <summary>Raised whenever the foreground/background service running state or telemetry ticks change.</summary>
    event Action<MobileBackgroundServiceSnapshot>? StateChanged;

    /// <summary>Returns the current background/foreground service telemetry snapshot.</summary>
    MobileBackgroundServiceSnapshot GetSnapshot();

    /// <summary>Starts the application's Android service using <paramref name="context"/>.</summary>
    /// <param name="context">Host Android <see cref="Context"/> used to launch the service intent.</param>
    string Start(Context context);

    /// <summary>Stops the application's Android service using <paramref name="context"/>.</summary>
    /// <param name="context">Host Android <see cref="Context"/> used to stop the service intent.</param>
    string Stop(Context context);
}

/// <summary>
/// Configuration options for <see cref="AndroidMobileDeviceService"/> allowing applications to plug in
/// their own Android <c>[Service]</c> class, <c>&lt;activity-alias&gt;</c> launcher icon names, and camera capture settings.
/// </summary>
public sealed record AndroidMobileDeviceServiceOptions
{
    /// <summary>
    /// Optional controller managing an app-declared Android foreground/background service.
    /// When set, takes precedence over <see cref="ForegroundServiceType"/> and delegate callbacks.
    /// </summary>
    public IAndroidForegroundServiceController? ForegroundServiceController { get; init; }

    /// <summary>
    /// Optional app-declared Android <see cref="Service"/> type started via <see cref="Context.StartForegroundService(Intent)"/>
    /// (API 26+) / <see cref="Context.StartService(Intent)"/> and stopped via <see cref="Context.StopService(Intent)"/>.
    /// </summary>
    public Type? ForegroundServiceType { get; init; }

    /// <summary>Optional callback returning the current snapshot of <see cref="ForegroundServiceType"/>.</summary>
    public Func<MobileBackgroundServiceSnapshot>? ReadServiceSnapshot { get; init; }

    /// <summary>Optional callback subscribing a state-change handler to <see cref="ForegroundServiceType"/>.</summary>
    public Action<Action<MobileBackgroundServiceSnapshot>>? SubscribeService { get; init; }

    /// <summary>Optional callback unsubscribing a state-change handler from <see cref="ForegroundServiceType"/>.</summary>
    public Action<Action<MobileBackgroundServiceSnapshot>>? UnsubscribeService { get; init; }

    /// <summary>
    /// Optional mapping from <see cref="MobileLauncherIconPreset"/> values to fully qualified Android
    /// <c>&lt;activity-alias&gt;</c> class names declared in <c>AndroidManifest.xml</c>.
    /// </summary>
    public IReadOnlyDictionary<MobileLauncherIconPreset, string>? LauncherIconAliases { get; init; }

    /// <summary>
    /// Default launcher icon preset assumed when all configured aliases are in <see cref="ComponentEnabledState.Default"/>
    /// (defaults to <see cref="MobileLauncherIconPreset.Blue"/>).
    /// </summary>
    public MobileLauncherIconPreset DefaultLauncherIcon { get; init; } = MobileLauncherIconPreset.Blue;

    /// <summary>Filename prefix for PNG camera captures saved into the Android cache directory (default <c>"wowui_capture_"</c>).</summary>
    public string PhotoFilePrefix { get; init; } = "wowui_capture_";

    /// <summary>Request code used with <see cref="Activity.StartActivityForResult(Intent, int)"/> for camera capture (default <c>9201</c>).</summary>
    public int CameraCaptureRequestCode { get; init; } = AndroidMobileDeviceService.DefaultCameraCaptureRequestCode;

    /// <summary>Notification ID prefix used when posting notifications via <see cref="INotificationCenter"/> (default <c>"wowui_mobile_"</c>).</summary>
    public string NotificationIdPrefix { get; init; } = "wowui_mobile_";
}

/// <summary>
/// Framework-level Android <see cref="IMobileDeviceFeatureService"/> bridging notifications, optional app-provided
/// foreground services, a 44.1 kHz 16-bit PCM <see cref="AudioTrack"/> synthesizer, Camera2 lens probing and
/// <see cref="MediaStore.ActionImageCapture"/> PNG capture, and dynamic <c>&lt;activity-alias&gt;</c> launcher icon switching.
/// </summary>
public sealed class AndroidMobileDeviceService : IMobileDeviceFeatureService
{
    /// <summary>Default Android <c>StartActivityForResult</c> request code for camera photo capture.</summary>
    public const int DefaultCameraCaptureRequestCode = 9201;

    private const string LogTag = "WowUI.Device";

    private readonly Activity _activity;
    private readonly INotificationCenter _notifications;
    private readonly IMobilePermissionService? _permissions;
    private readonly AndroidMobileDeviceServiceOptions _options;
    private readonly IAndroidForegroundServiceController? _serviceController;
    private readonly Dictionary<MobileLauncherIconPreset, string>? _launcherAliases;
    private readonly AndroidSynthAudioPlayer _audio = new();
    private readonly Action<MobileBackgroundServiceSnapshot> _foregroundServiceHandler;
    private readonly int _cameraCaptureRequestCode;
    private readonly string _photoFilePrefix;
    private readonly string _notificationIdPrefix;
    private bool _fallbackServiceRunning;
    private int _notificationSeq;
    private int _captureSeq;
    private bool _disposed;

    /// <summary>Creates a live Android mobile device feature service bound to <paramref name="activity"/>.</summary>
    /// <param name="activity">Host Android <see cref="Activity"/> used for intents, Camera2, PackageManager, and cache directory access.</param>
    /// <param name="notifications">Notification center used to deliver and clear OS notifications.</param>
    /// <param name="permissions">Optional runtime permission service used for API 33+ notifications and camera permission checks.</param>
    /// <param name="options">Optional configuration for foreground services, launcher icon aliases, and camera capture settings.</param>
    public AndroidMobileDeviceService(
        Activity activity,
        INotificationCenter notifications,
        IMobilePermissionService? permissions = null,
        AndroidMobileDeviceServiceOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(activity);
        ArgumentNullException.ThrowIfNull(notifications);

        _activity = activity;
        _notifications = notifications;
        _permissions = permissions;
        _options = options ?? new AndroidMobileDeviceServiceOptions();
        _serviceController = _options.ForegroundServiceController;
        _cameraCaptureRequestCode = _options.CameraCaptureRequestCode;
        _photoFilePrefix = string.IsNullOrWhiteSpace(_options.PhotoFilePrefix)
            ? "wowui_capture_"
            : _options.PhotoFilePrefix;
        _notificationIdPrefix = string.IsNullOrWhiteSpace(_options.NotificationIdPrefix)
            ? "wowui_mobile_"
            : _options.NotificationIdPrefix;

        if (_options.LauncherIconAliases is { Count: > 0 } aliases)
        {
            _launcherAliases = new Dictionary<MobileLauncherIconPreset, string>(aliases.Count);
            foreach (var kvp in aliases)
            {
                if (!string.IsNullOrWhiteSpace(kvp.Value))
                {
                    _launcherAliases[kvp.Key] = kvp.Value;
                }
            }
        }

        _foregroundServiceHandler = OnForegroundServiceChanged;
        if (_serviceController is not null)
        {
            _serviceController.StateChanged += _foregroundServiceHandler;
        }
        else
        {
            _options.SubscribeService?.Invoke(_foregroundServiceHandler);
        }

        _audio.PlaybackStateChanged += OnAudioStateChanged;
    }

    /// <summary>Request code used when starting <see cref="MediaStore.ActionImageCapture"/> via <see cref="Activity.StartActivityForResult(Intent, int)"/>.</summary>
    public int CameraCaptureRequestCode => _cameraCaptureRequestCode;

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
            && _permissions.CheckStatus(MobilePermissionKind.Notifications) != MobilePermissionStatus.Granted
            && OperatingSystem.IsAndroidVersionAtLeast(33))
        {
            _permissions.RequestPermission(MobilePermissionKind.Notifications, (kind, status) =>
            {
                _ = kind;
                if (!_disposed && status == MobilePermissionStatus.Granted)
                {
                    _ = PostNotificationCore(title, body, urgent, badgeCount);
                }
            });
            return "Requesting POST_NOTIFICATIONS permission...";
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
        if (_serviceController is not null)
        {
            return _serviceController.GetSnapshot();
        }

        if (_options.ReadServiceSnapshot is not null)
        {
            return _options.ReadServiceSnapshot();
        }

        if (_options.ForegroundServiceType is not null)
        {
            return new MobileBackgroundServiceSnapshot(
                _fallbackServiceRunning,
                0,
                _fallbackServiceRunning ? "Active Foreground Service" : "Stopped");
        }

        return new MobileBackgroundServiceSnapshot(false, 0, "Stopped");
    }

    /// <inheritdoc />
    public string StartBackgroundService()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        if (_serviceController is not null)
        {
            return _serviceController.Start(_activity);
        }

        if (_options.ForegroundServiceType is null)
        {
            return "No Android foreground service configured";
        }

        try
        {
            using var intent = new Intent(_activity, _options.ForegroundServiceType);
            if (OperatingSystem.IsAndroidVersionAtLeast(26))
            {
                _activity.StartForegroundService(intent);
            }
            else
            {
                _activity.StartService(intent);
            }

            _fallbackServiceRunning = true;
            if (_options.SubscribeService is null)
            {
                BackgroundServiceChanged?.Invoke(GetBackgroundServiceSnapshot());
            }

            return "Starting Foreground Service...";
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            Log.Warn(LogTag, $"StartBackgroundService failed: {ex.Message}");
            return $"Service error: {ex.Message}";
        }
    }

    /// <inheritdoc />
    public string StopBackgroundService()
    {
        if (_disposed)
        {
            return "Stopped";
        }

        if (_serviceController is not null)
        {
            return _serviceController.Stop(_activity);
        }

        if (_options.ForegroundServiceType is null)
        {
            return "Stopped";
        }

        try
        {
            using var intent = new Intent(_activity, _options.ForegroundServiceType);
            _ = _activity.StopService(intent);
            _fallbackServiceRunning = false;
            if (_options.SubscribeService is null)
            {
                BackgroundServiceChanged?.Invoke(GetBackgroundServiceSnapshot());
            }

            return "Stopped";
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            Log.Warn(LogTag, $"StopBackgroundService failed: {ex.Message}");
            return $"Stop error: {ex.Message}";
        }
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
            if (_activity.GetSystemService(Context.CameraService) is not CameraManager camMgr)
            {
                return "CameraManager unavailable";
            }

            var ids = camMgr.GetCameraIdList();
            if (ids is null || ids.Length == 0)
            {
                return "No camera hardware detected";
            }

            var back = 0;
            var front = 0;
            var hasFlash = false;
            foreach (var id in ids)
            {
                var chars = camMgr.GetCameraCharacteristics(id);
                var facingObj = chars.Get(CameraCharacteristics.LensFacing);
                if (facingObj is Java.Lang.Integer facingInt)
                {
                    var facing = (LensFacing)facingInt.IntValue();
                    if (facing == LensFacing.Back)
                    {
                        back++;
                    }
                    else if (facing == LensFacing.Front)
                    {
                        front++;
                    }
                }

                if (chars.Get(CameraCharacteristics.FlashInfoAvailable) is Java.Lang.Boolean flashBool && flashBool.BooleanValue())
                {
                    hasFlash = true;
                }
            }

            return string.Create(
                CultureInfo.InvariantCulture,
                $"{ids.Length} Camera(s): {back} Back, {front} Front{(hasFlash ? " • Flash" : string.Empty)}");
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

        // Android requires runtime CAMERA permission whenever android.permission.CAMERA is declared in AndroidManifest.xml.
        if (_permissions is not null
            && _permissions.CheckStatus(MobilePermissionKind.Camera) != MobilePermissionStatus.Granted)
        {
            _permissions.RequestPermission(MobilePermissionKind.Camera, (kind, status) =>
            {
                _ = kind;
                if (_disposed)
                {
                    return;
                }

                if (status == MobilePermissionStatus.Granted)
                {
                    _ = StartCameraIntentCore();
                }
                else
                {
                    CameraCaptureCompleted?.Invoke(new MobileCameraCaptureResult(
                        false,
                        null,
                        0,
                        0,
                        string.Create(CultureInfo.InvariantCulture, $"Camera permission: {status}")));
                }
            });
            return "Requesting CAMERA permission...";
        }

        return StartCameraIntentCore();
    }

    /// <summary>
    /// Processes the Android <see cref="Activity.OnActivityResult(int, Result, Intent)"/> callback for camera photo capture,
    /// persisting returned image thumbnails as PNG files in the application cache directory and raising <see cref="CameraCaptureCompleted"/>.
    /// </summary>
    /// <param name="requestCode">Activity request code originally passed to <see cref="Activity.StartActivityForResult(Intent, int)"/>.</param>
    /// <param name="resultCode">Result status returned by the launched camera activity.</param>
    /// <param name="data">Optional result intent containing the captured bitmap in <c>Extras["data"]</c>.</param>
    /// <returns><see langword="true"/> when <paramref name="requestCode"/> matched <see cref="CameraCaptureRequestCode"/> and was handled.</returns>
    public bool HandleActivityResult(int requestCode, Result resultCode, Intent? data)
    {
        if (requestCode != _cameraCaptureRequestCode)
        {
            return false;
        }

        if (_disposed)
        {
            return true;
        }

        if (resultCode != Result.Ok || data?.Extras is null)
        {
            CameraCaptureCompleted?.Invoke(new MobileCameraCaptureResult(false, null, 0, 0, "Camera capture cancelled"));
            return true;
        }

        try
        {
            var bitmap = OperatingSystem.IsAndroidVersionAtLeast(33)
                ? data.Extras.GetParcelable("data", Java.Lang.Class.FromType(typeof(Bitmap))) as Bitmap
                : data.Extras.Get("data") as Bitmap;

            if (bitmap is null || bitmap.Width <= 0 || bitmap.Height <= 0)
            {
                CameraCaptureCompleted?.Invoke(new MobileCameraCaptureResult(false, null, 0, 0, "Camera returned empty image"));
                return true;
            }

            var cacheDir = _activity.CacheDir?.AbsolutePath ?? AndroidIoPath.GetTempPath();
            var seq = ++_captureSeq;
            var filePath = AndroidIoPath.Combine(cacheDir, string.Create(CultureInfo.InvariantCulture, $"{_photoFilePrefix}{seq}.png"));
            using (var fs = new AndroidFileStream(filePath, FileMode.Create, FileAccess.Write, FileShare.Read))
            {
                _ = bitmap.Compress(Bitmap.CompressFormat.Png!, 100, fs);
            }

            var w = bitmap.Width;
            var h = bitmap.Height;
            var msg = string.Create(CultureInfo.InvariantCulture, $"Captured #{seq} ({w}x{h} PNG)");
            Log.Info(LogTag, $"Camera capture saved to {filePath} ({w}x{h})");
            CameraCaptureCompleted?.Invoke(new MobileCameraCaptureResult(true, filePath, w, h, msg));
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            Log.Warn(LogTag, $"Camera capture decode failed: {ex.Message}");
            CameraCaptureCompleted?.Invoke(new MobileCameraCaptureResult(false, null, 0, 0, $"Capture error: {ex.Message}"));
        }

        return true;
    }

    /// <inheritdoc />
    public MobileLauncherIconPreset GetActiveLauncherIcon()
    {
        var defaultPreset = _options.DefaultLauncherIcon;
        if (_launcherAliases is null || _launcherAliases.Count == 0)
        {
            return defaultPreset;
        }

        var pm = _activity.PackageManager;
        var pkg = _activity.PackageName;
        if (pm is null || string.IsNullOrEmpty(pkg))
        {
            return defaultPreset;
        }

        foreach (var kvp in _launcherAliases)
        {
            if (kvp.Key == defaultPreset)
            {
                continue;
            }

            if (IsAliasEnabled(pm, pkg, kvp.Value, defaultEnabled: false))
            {
                return kvp.Key;
            }
        }

        return defaultPreset;
    }

    /// <inheritdoc />
    public string SwitchLauncherIcon(MobileLauncherIconPreset preset)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        if (_launcherAliases is null || _launcherAliases.Count == 0)
        {
            return string.Create(
                CultureInfo.InvariantCulture,
                $"Launcher icon switching unavailable (no <activity-alias> configured for {preset})");
        }

        var pm = _activity.PackageManager;
        var pkg = _activity.PackageName;
        if (pm is null || string.IsNullOrEmpty(pkg))
        {
            return "PackageManager unavailable";
        }

        if (!_launcherAliases.TryGetValue(preset, out var targetAlias) || string.IsNullOrWhiteSpace(targetAlias))
        {
            return string.Create(CultureInfo.InvariantCulture, $"No launcher icon alias configured for {preset}");
        }

        try
        {
            // Always enable the new alias FIRST before disabling old aliases so the launcher never loses the app entry.
            using var enableComp = new ComponentName(pkg, targetAlias);
            pm.SetComponentEnabledSetting(enableComp, ComponentEnabledState.Enabled, ComponentEnableOption.DontKillApp);

            foreach (var kvp in _launcherAliases)
            {
                var alias = kvp.Value;
                if (string.Equals(alias, targetAlias, StringComparison.Ordinal))
                {
                    continue;
                }

                using var disableComp = new ComponentName(pkg, alias);
                pm.SetComponentEnabledSetting(disableComp, ComponentEnabledState.Disabled, ComponentEnableOption.DontKillApp);
            }

            Log.Info(LogTag, $"Switched launcher icon alias to {targetAlias}");
            return string.Create(CultureInfo.InvariantCulture, $"Launcher icon switched to {preset} (Home screen updates in ~1-2s)");
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            Log.Warn(LogTag, $"SwitchLauncherIcon failed: {ex.Message}");
            return $"Icon switch error: {ex.Message}";
        }
    }

    private string PostNotificationCore(string title, string body, bool urgent, int? badgeCount)
    {
        var seq = ++_notificationSeq;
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

    private string StartCameraIntentCore()
    {
        try
        {
            using var intent = new Intent(MediaStore.ActionImageCapture);
            _activity.StartActivityForResult(intent, _cameraCaptureRequestCode);
            return "Launching system camera...";
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            Log.Warn(LogTag, $"LaunchCameraCapture failed: {ex.Message}");
            return $"Camera launch failed: {ex.Message}";
        }
    }

    private static bool IsAliasEnabled(PackageManager pm, string pkg, string aliasClass, bool defaultEnabled)
    {
        using var comp = new ComponentName(pkg, aliasClass);
        var state = pm.GetComponentEnabledSetting(comp);
        return state == ComponentEnabledState.Enabled
            || (state == ComponentEnabledState.Default && defaultEnabled);
    }

    private void OnForegroundServiceChanged(MobileBackgroundServiceSnapshot snapshot)
    {
        if (!_disposed)
        {
            BackgroundServiceChanged?.Invoke(snapshot);
        }
    }

    private void OnAudioStateChanged(bool playing, string status)
    {
        if (!_disposed)
        {
            AudioStateChanged?.Invoke(playing, status);
        }
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        if (_serviceController is not null)
        {
            _serviceController.StateChanged -= _foregroundServiceHandler;
        }
        else
        {
            _options.UnsubscribeService?.Invoke(_foregroundServiceHandler);
        }

        _audio.PlaybackStateChanged -= OnAudioStateChanged;
        _audio.Dispose();
    }
}

/// <summary>
/// Pure-C# real-time 44.1 kHz 16-bit PCM audio synthesizer streaming via native Android <see cref="AudioTrack"/>
/// (zero external media files, zero extra permissions, smooth ADSR envelopes, and live volume control).
/// </summary>
internal sealed class AndroidSynthAudioPlayer : IDisposable
{
    private const int SampleRate = 44_100;
    private const int ChunkSamples = 2_205; // 50ms per chunk

    private static readonly float[] MelodyNotesHz = [523.25f, 659.25f, 783.99f, 1046.50f, 783.99f, 659.25f, 587.33f, 783.99f];
    private static readonly float[] PadChordHz = [261.63f, 329.63f, 392.00f, 493.88f]; // Cmaj7

    private readonly Lock _lock = new();
    private CancellationTokenSource? _cts;
    private Thread? _thread;
    private AudioTrack? _activeTrack;
    private Handler? _mainHandler;
    private float _volume = 0.7f;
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
        AudioTrack? track;
        lock (_lock)
        {
            _volume = clamped;
            track = _activeTrack;
        }

        try
        {
            track?.SetVolume(clamped);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            Log.Warn("WowUI.Audio", $"SetVolume ignored during track transition: {ex.Message}");
        }
    }

    public string Start(MobileAudioPreset preset, float volume01)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        StopCore(notify: false);

        var vol = Math.Clamp(volume01, 0f, 1f);
        var cts = new CancellationTokenSource();
        lock (_lock)
        {
            _volume = vol;
            _cts = cts;
            _isPlaying = true;
        }

        var status = preset switch
        {
            MobileAudioPreset.Chime => "Playing UI Chime (44.1kHz PCM)",
            MobileAudioPreset.AmbientPad => "Playing Cmaj7 Ambient Pad",
            _ => "Playing Synth Melody (AudioTrack)"
        };

        var thread = new Thread(() => RunAudioLoop(preset, cts.Token))
        {
            IsBackground = true,
            Name = "WowUI.AndroidAudio"
        };
        lock (_lock)
        {
            _thread = thread;
        }

        PostState(true, status);
        thread.Start();
        return status;
    }

    public string Stop()
    {
        StopCore(notify: true);
        return "Stopped";
    }

    private void StopCore(bool notify)
    {
        CancellationTokenSource? cts;
        Thread? thread;
        lock (_lock)
        {
            cts = _cts;
            _cts = null;
            thread = _thread;
            _thread = null;
            _isPlaying = false;
        }

        if (cts is not null)
        {
            try
            {
                cts.Cancel();
            }
            catch (ObjectDisposedException)
            {
                // Ignore cancellation race during concurrent disposal.
            }

            if (thread is not null && thread.IsAlive && thread != Thread.CurrentThread)
            {
                _ = thread.Join(millisecondsTimeout: 600);
            }

            cts.Dispose();
        }

        if (notify)
        {
            PostState(false, "Stopped");
        }
    }

    private void RunAudioLoop(MobileAudioPreset preset, CancellationToken ct)
    {
        AudioTrack? track = null;
        try
        {
            var minBytes = AudioTrack.GetMinBufferSize(SampleRate, ChannelOut.Mono, Encoding.Pcm16bit);
            var bufBytes = Math.Max(minBytes, ChunkSamples * sizeof(short) * 2);

            using var attrs = new AudioAttributes.Builder()!
                .SetUsage(AudioUsageKind.Media)!
                .SetContentType(AudioContentType.Music)!
                .Build()!;
            using var format = new AudioFormat.Builder()!
                .SetEncoding(Encoding.Pcm16bit)!
                .SetSampleRate(SampleRate)!
                .SetChannelMask(ChannelOut.Mono)!
                .Build()!;

            track = new AudioTrack.Builder()
                .SetAudioAttributes(attrs)
                .SetAudioFormat(format)
                .SetBufferSizeInBytes(bufBytes)
                .SetTransferMode(AudioTrackMode.Stream)
                .Build();

            lock (_lock)
            {
                _activeTrack = track;
                track.SetVolume(_volume);
            }

            track.Play();
            var pcm = new short[ChunkSamples];

            if (preset == MobileAudioPreset.Chime)
            {
                WriteChime(track, pcm, ct);
                PostState(false, "Chime Complete");
                return;
            }

            long sampleCursor = 0;
            const int noteSamples = SampleRate / 4; // 250ms per note
            while (!ct.IsCancellationRequested)
            {
                if (preset == MobileAudioPreset.Melody)
                {
                    for (var i = 0; i < pcm.Length; i++)
                    {
                        var globalIdx = sampleCursor + i;
                        var noteIdx = (int)((globalIdx / noteSamples) % MelodyNotesHz.Length);
                        var posInNote = (int)(globalIdx % noteSamples);
                        var tNote = (float)posInNote / noteSamples;
                        // Smooth attack + exponential decay envelope for warm bell-like synth tone
                        var env = tNote < 0.04f ? (tNote / 0.04f) : MathF.Exp(-(tNote - 0.04f) * 3.8f);
                        var freq = MelodyNotesHz[noteIdx];
                        var t = (float)globalIdx / SampleRate;
                        var wave = (0.72f * MathF.Sin(2f * MathF.PI * freq * t))
                                 + (0.22f * MathF.Sin(2f * MathF.PI * freq * 2f * t))
                                 + (0.06f * MathF.Sin(2f * MathF.PI * freq * 3f * t));
                        pcm[i] = (short)Math.Clamp((int)(wave * env * 18_000f), short.MinValue, short.MaxValue);
                    }
                }
                else
                {
                    // Warm breathing Cmaj7 ambient chord pad
                    for (var i = 0; i < pcm.Length; i++)
                    {
                        var globalIdx = sampleCursor + i;
                        var t = (float)globalIdx / SampleRate;
                        var lfo = 0.65f + (0.35f * MathF.Sin(2f * MathF.PI * 0.45f * t));
                        var sum = 0f;
                        for (var n = 0; n < PadChordHz.Length; n++)
                        {
                            sum += MathF.Sin(2f * MathF.PI * PadChordHz[n] * t);
                        }

                        pcm[i] = (short)Math.Clamp((int)((sum / PadChordHz.Length) * lfo * 14_000f), short.MinValue, short.MaxValue);
                    }
                }

                sampleCursor += pcm.Length;
                _ = track.Write(pcm, 0, pcm.Length);
            }
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            Log.Warn("WowUI.Audio", $"AudioTrack loop ended: {ex.Message}");
            PostState(false, $"Audio error: {ex.Message}");
        }
        finally
        {
            lock (_lock)
            {
                if (ReferenceEquals(_activeTrack, track))
                {
                    _activeTrack = null;
                }

                _isPlaying = false;
            }

            if (track is not null)
            {
                try
                {
                    track.Stop();
                }
                catch (Exception ex) when (ex is not OutOfMemoryException)
                {
                    Log.Warn("WowUI.Audio", $"AudioTrack stop ignored: {ex.Message}");
                }

                try
                {
                    track.Release();
                }
                catch (Exception ex) when (ex is not OutOfMemoryException)
                {
                    Log.Warn("WowUI.Audio", $"AudioTrack release ignored: {ex.Message}");
                }

                track.Dispose();
            }
        }
    }

    private static void WriteChime(AudioTrack track, short[] pcm, CancellationToken ct)
    {
        ReadOnlySpan<float> chimeNotes = [659.25f, 987.77f, 1318.51f]; // E5 -> B5 -> E6
        const int noteLen = SampleRate / 5; // 200ms each
        var totalSamples = chimeNotes.Length * noteLen;
        for (var offset = 0; offset < totalSamples && !ct.IsCancellationRequested; offset += pcm.Length)
        {
            var count = Math.Min(pcm.Length, totalSamples - offset);
            for (var i = 0; i < count; i++)
            {
                var idx = offset + i;
                var nIdx = Math.Min(chimeNotes.Length - 1, idx / noteLen);
                var localT = (float)(idx % noteLen) / noteLen;
                var env = localT < 0.03f ? (localT / 0.03f) : MathF.Exp(-(localT - 0.03f) * 4.5f);
                var t = (float)idx / SampleRate;
                var wave = (0.8f * MathF.Sin(2f * MathF.PI * chimeNotes[nIdx] * t))
                         + (0.2f * MathF.Sin(2f * MathF.PI * chimeNotes[nIdx] * 2f * t));
                pcm[i] = (short)Math.Clamp((int)(wave * env * 20_000f), short.MinValue, short.MaxValue);
            }

            _ = track.Write(pcm, 0, count);
        }
    }

    private void PostState(bool playing, string status)
    {
        var handlers = PlaybackStateChanged;
        if (handlers is null)
        {
            return;
        }

        if (Looper.MainLooper is { } mainLooper)
        {
            var handler = Volatile.Read(ref _mainHandler);
            if (handler is null)
            {
                var created = new Handler(mainLooper);
                handler = Interlocked.CompareExchange(ref _mainHandler, created, null) ?? created;
            }

            _ = handler.Post(() => handlers.Invoke(playing, status));
        }
        else
        {
            handlers.Invoke(playing, status);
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
        _mainHandler = null;
    }
}
#pragma warning restore CA1422
#endif
