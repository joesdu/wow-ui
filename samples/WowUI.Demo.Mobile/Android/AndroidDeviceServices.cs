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
using Android.Runtime;
using Android.Util;
using WowUI.Platform.Abstractions;
using WowUI.Platform.Mobile.Android;
using AndroidFileStream = System.IO.FileStream;
using AndroidIoPath = System.IO.Path;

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
/// Pure-C# real-time 44.1 kHz 16-bit PCM audio synthesizer streaming via native Android <see cref="AudioTrack"/>
/// (zero external media files, zero extra permissions, smooth ADSR envelopes and live volume control).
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
    private float _volume = 0.7f;
    private bool _isPlaying;
    private bool _disposed;

    public bool IsPlaying
    {
        get { lock (_lock) return _isPlaying; }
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
        catch
        {
            // Ignore volume update if track is releasing.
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
            try { cts.Cancel(); } catch { }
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
        catch (Exception ex)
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
                try { track.Stop(); } catch { }
                try { track.Release(); } catch { }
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
                var wave = 0.8f * MathF.Sin(2f * MathF.PI * chimeNotes[nIdx] * t)
                         + 0.2f * MathF.Sin(2f * MathF.PI * chimeNotes[nIdx] * 2f * t);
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
            new Handler(mainLooper).Post(() => handlers.Invoke(playing, status));
        }
        else
        {
            handlers.Invoke(playing, status);
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        StopCore(notify: false);
    }
}

/// <summary>
/// Live Android device feature service bridging notifications, foreground service, AudioTrack synthesizer,
/// Camera2 hardware probe + system camera capture (saved to PNG for live WowUI <c>&lt;img /&gt;</c> preview),
/// and dynamic <c>&lt;activity-alias&gt;</c> launcher icon switching.
/// </summary>
internal sealed class AndroidDeviceFeatureService : IMobileDeviceFeatureService
{
    public const int CameraCaptureRequestCode = 9201;
    private const string LogTag = "WowUI.Device";

    private const string AliasBlue = "dev.wowui.demo.mobile.LauncherBlue";
    private const string AliasDark = "dev.wowui.demo.mobile.LauncherDark";
    private const string AliasEmerald = "dev.wowui.demo.mobile.LauncherGreen";

    private readonly Activity _activity;
    private readonly INotificationCenter _notifications;
    private readonly IMobilePermissionService _permissions;
    private readonly AndroidSynthAudioPlayer _audio = new();
    private int _notificationSeq;
    private int _captureSeq;
    private bool _disposed;

    public AndroidDeviceFeatureService(
        Activity activity,
        INotificationCenter notifications,
        IMobilePermissionService permissions)
    {
        _activity = activity;
        _notifications = notifications;
        _permissions = permissions;

        TelemetryForegroundService.StateChanged += OnForegroundServiceChanged;
        _audio.PlaybackStateChanged += OnAudioStateChanged;
    }

    public bool IsNativeRuntime => true;
    public bool IsAudioPlaying => _audio.IsPlaying;

    public event Action<MobileBackgroundServiceSnapshot>? BackgroundServiceChanged;
    public event Action<bool, string>? AudioStateChanged;
    public event Action<MobileCameraCaptureResult>? CameraCaptureCompleted;

    public string SendNotification(string title, string body, bool urgent, int? badgeCount = null)
    {
        if (_permissions.CheckStatus(MobilePermissionKind.Notifications) != MobilePermissionStatus.Granted
            && OperatingSystem.IsAndroidVersionAtLeast(33))
        {
            _permissions.RequestPermission(MobilePermissionKind.Notifications, (kind, status) =>
            {
                _ = kind;
                if (status == MobilePermissionStatus.Granted)
                {
                    PostNotificationCore(title, body, urgent, badgeCount);
                }
            });
            return "Requesting POST_NOTIFICATIONS permission...";
        }

        return PostNotificationCore(title, body, urgent, badgeCount);
    }

    public void ClearNotifications() => _notifications.ClearAll();

    public MobileBackgroundServiceSnapshot GetBackgroundServiceSnapshot()
        => TelemetryForegroundService.GetSnapshot();

    public string StartBackgroundService()
    {
        try
        {
            using var intent = new Intent(_activity, typeof(TelemetryForegroundService));
            if (OperatingSystem.IsAndroidVersionAtLeast(26))
            {
                _activity.StartForegroundService(intent);
            }
            else
            {
                _activity.StartService(intent);
            }
            return "Starting Foreground Service...";
        }
        catch (Exception ex)
        {
            Log.Warn(LogTag, $"StartBackgroundService failed: {ex.Message}");
            return $"Service error: {ex.Message}";
        }
    }

    public string StopBackgroundService()
    {
        try
        {
            using var intent = new Intent(_activity, typeof(TelemetryForegroundService));
            _ = _activity.StopService(intent);
            return "Stopped";
        }
        catch (Exception ex)
        {
            Log.Warn(LogTag, $"StopBackgroundService failed: {ex.Message}");
            return $"Stop error: {ex.Message}";
        }
    }

    public string StartAudio(MobileAudioPreset preset, float volume01)
        => _audio.Start(preset, volume01);

    public string StopAudio() => _audio.Stop();

    public void SetAudioVolume(float volume01) => _audio.SetVolume(volume01);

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
                    if (facing == LensFacing.Back) back++;
                    else if (facing == LensFacing.Front) front++;
                }

                if (chars.Get(CameraCharacteristics.FlashInfoAvailable) is Java.Lang.Boolean flashBool && flashBool.BooleanValue())
                {
                    hasFlash = true;
                }
            }

            return string.Create(
                CultureInfo.InvariantCulture,
                $"{ids.Length} Camera(s): {back} Back, {front} Front{(hasFlash ? " • Flash" : "")}");
        }
        catch (Exception ex)
        {
            return $"Camera probe error: {ex.Message}";
        }
    }

    public string LaunchCameraCapture()
    {
        // Android requires runtime CAMERA permission whenever android.permission.CAMERA is declared in AndroidManifest.xml.
        if (_permissions.CheckStatus(MobilePermissionKind.Camera) != MobilePermissionStatus.Granted)
        {
            _permissions.RequestPermission(MobilePermissionKind.Camera, (kind, status) =>
            {
                _ = kind;
                if (status == MobilePermissionStatus.Granted)
                {
                    StartCameraIntentCore();
                }
                else
                {
                    CameraCaptureCompleted?.Invoke(new MobileCameraCaptureResult(false, null, 0, 0, $"Camera permission: {status}"));
                }
            });
            return "Requesting CAMERA permission...";
        }

        return StartCameraIntentCore();
    }

    public void HandleActivityResult(int requestCode, Result resultCode, Intent? data)
    {
        if (requestCode != CameraCaptureRequestCode)
        {
            return;
        }

        if (resultCode != Result.Ok || data?.Extras is null)
        {
            CameraCaptureCompleted?.Invoke(new MobileCameraCaptureResult(false, null, 0, 0, "Camera capture cancelled"));
            return;
        }

        try
        {
            Bitmap? bitmap = OperatingSystem.IsAndroidVersionAtLeast(33)
                ? data.Extras.GetParcelable("data", Java.Lang.Class.FromType(typeof(Bitmap))) as Bitmap
                : data.Extras.Get("data") as Bitmap;

            if (bitmap is null || bitmap.Width <= 0 || bitmap.Height <= 0)
            {
                CameraCaptureCompleted?.Invoke(new MobileCameraCaptureResult(false, null, 0, 0, "Camera returned empty image"));
                return;
            }

            var cacheDir = _activity.CacheDir?.AbsolutePath ?? System.IO.Path.GetTempPath();
            var seq = ++_captureSeq;
            var filePath = AndroidIoPath.Combine(cacheDir, $"wowui_camera_{seq}.png");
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
        catch (Exception ex)
        {
            Log.Warn(LogTag, $"Camera capture decode failed: {ex.Message}");
            CameraCaptureCompleted?.Invoke(new MobileCameraCaptureResult(false, null, 0, 0, $"Capture error: {ex.Message}"));
        }
    }

    public MobileLauncherIconPreset GetActiveLauncherIcon()
    {
        var pm = _activity.PackageManager;
        var pkg = _activity.PackageName;
        if (pm is null || string.IsNullOrEmpty(pkg))
        {
            return MobileLauncherIconPreset.Blue;
        }

        if (IsAliasEnabled(pm, pkg, AliasDark, defaultEnabled: false)) return MobileLauncherIconPreset.Dark;
        if (IsAliasEnabled(pm, pkg, AliasEmerald, defaultEnabled: false)) return MobileLauncherIconPreset.Emerald;
        return MobileLauncherIconPreset.Blue;
    }

    public string SwitchLauncherIcon(MobileLauncherIconPreset preset)
    {
        var pm = _activity.PackageManager;
        var pkg = _activity.PackageName;
        if (pm is null || string.IsNullOrEmpty(pkg))
        {
            return "PackageManager unavailable";
        }

        try
        {
            var targetAlias = preset switch
            {
                MobileLauncherIconPreset.Dark => AliasDark,
                MobileLauncherIconPreset.Emerald => AliasEmerald,
                _ => AliasBlue
            };

            // Always enable the new alias FIRST before disabling old aliases so the launcher never loses the app entry.
            using var enableComp = new ComponentName(pkg, targetAlias);
            pm.SetComponentEnabledSetting(enableComp, ComponentEnabledState.Enabled, ComponentEnableOption.DontKillApp);

            ReadOnlySpan<string> allAliases = [AliasBlue, AliasDark, AliasEmerald];
            foreach (var alias in allAliases)
            {
                if (string.Equals(alias, targetAlias, StringComparison.Ordinal))
                {
                    continue;
                }

                using var disableComp = new ComponentName(pkg, alias);
                pm.SetComponentEnabledSetting(disableComp, ComponentEnabledState.Disabled, ComponentEnableOption.DontKillApp);
            }

            Log.Info(LogTag, $"Switched launcher icon alias to {targetAlias}");
            return $"Launcher icon switched to {preset} (Home screen updates in ~1-2s)";
        }
        catch (Exception ex)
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
            Id = string.Create(CultureInfo.InvariantCulture, $"wowui_demo_{seq}"),
            Urgency = urgent ? NotificationUrgency.Critical : NotificationUrgency.Normal,
            BadgeCount = badgeCount ?? seq
        };

        var vt = _notifications.ShowAsync(request);
        var result = vt.IsCompletedSuccessfully ? vt.Result : vt.AsTask().GetAwaiter().GetResult();
        return result.Succeeded
            ? string.Create(CultureInfo.InvariantCulture, $"Posted #{seq} ({(urgent ? "Urgent" : "Normal")})")
            : $"Failed: {result.ErrorMessage ?? "Unknown"}";
    }

    private string StartCameraIntentCore()
    {
        try
        {
            using var intent = new Intent(MediaStore.ActionImageCapture);
            _activity.StartActivityForResult(intent, CameraCaptureRequestCode);
            return "Launching system camera...";
        }
        catch (Exception ex)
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
        => BackgroundServiceChanged?.Invoke(snapshot);

    private void OnAudioStateChanged(bool playing, string status)
        => AudioStateChanged?.Invoke(playing, status);

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        TelemetryForegroundService.StateChanged -= OnForegroundServiceChanged;
        _audio.PlaybackStateChanged -= OnAudioStateChanged;
        _audio.Dispose();
    }
}
#pragma warning restore CA1422
#endif
