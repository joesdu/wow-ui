using System.Globalization;
using WowUI.Core;

namespace WowUI.Platform.Abstractions;

/// <summary>Bitmask of hardware motion and environmental sensor channels supported on mobile devices.</summary>
[Flags]
public enum MobileSensorMask : byte
{
    /// <summary>No sensor channels selected.</summary>
    None = 0,

    /// <summary>3-axis gyroscope angular velocity in radians per second (<c>rad/s</c>).</summary>
    Gyroscope = 1 << 0,

    /// <summary>3-axis accelerometer linear acceleration (including gravity) in meters per second squared (<c>m/s^2</c>).</summary>
    Accelerometer = 1 << 1,

    /// <summary>3-axis ambient geomagnetic field strength in microteslas (<c>uT</c>).</summary>
    Magnetometer = 1 << 2,

    /// <summary>Fused 3D spatial device attitude quaternion, Euler angles (pitch/roll/yaw), and compass heading.</summary>
    Attitude = 1 << 3,

    /// <summary>Atmospheric barometric pressure (<c>hPa</c>) and relative altitude (<c>m</c>).</summary>
    Barometer = 1 << 4,

    /// <summary>All built-in motion and environmental sensor channels.</summary>
    All = Gyroscope | Accelerometer | Magnetometer | Attitude | Barometer
}

/// <summary>Target hardware sampling cadence tier for mobile motion sensors.</summary>
public enum MobileSensorSampleRate : byte
{
    /// <summary>Power-efficient background/telemetry rate (~15–20 Hz).</summary>
    Normal = 0,

    /// <summary>Interactive UI and parallax animation rate (~50–60 Hz).</summary>
    Ui = 1,

    /// <summary>High-frequency motion/instrument rate (~100–120 Hz).</summary>
    Game = 2
}

/// <summary>Zero-allocation 3-axis vector sensor reading with monotonic or wall-clock millisecond timestamp.</summary>
public readonly record struct MobileVector3Sample(
    float X,
    float Y,
    float Z,
    long TimestampMillis)
{
    /// <summary>Euclidean vector norm <c>sqrt(X^2 + Y^2 + Z^2)</c>.</summary>
    public float Magnitude => MathF.Sqrt((X * X) + (Y * Y) + (Z * Z));
}

/// <summary>Zero-allocation fused 3D device attitude quaternion, Euler orientation, and magnetic compass heading.</summary>
public readonly record struct MobileAttitudeSample(
    float QuaternionX,
    float QuaternionY,
    float QuaternionZ,
    float QuaternionW,
    float PitchDegrees,
    float RollDegrees,
    float YawDegrees,
    float CompassHeadingDegrees,
    long TimestampMillis)
{
    /// <summary>Identity flat-on-table attitude facing magnetic north (<c>0 deg</c>).</summary>
    public static MobileAttitudeSample Identity => new(0f, 0f, 0f, 1f, 0f, 0f, 0f, 0f, 0L);

    /// <summary>
    /// Normalizes a unit quaternion <c>(qx, qy, qz, qw)</c> and derives Euler pitch, roll, yaw, and <c>[0, 360)</c> compass heading.
    /// </summary>
    public static MobileAttitudeSample FromQuaternion(
        float qx,
        float qy,
        float qz,
        float qw,
        float? explicitCompassHeadingDegrees,
        long timestampMillis)
    {
        var norm = MathF.Sqrt((qx * qx) + (qy * qy) + (qz * qz) + (qw * qw));
        if (norm > 1e-6f)
        {
            var inv = 1f / norm;
            qx *= inv;
            qy *= inv;
            qz *= inv;
            qw *= inv;
        }
        else
        {
            qx = 0f;
            qy = 0f;
            qz = 0f;
            qw = 1f;
        }

        const float radToDeg = 180f / MathF.PI;

        // Roll (X-axis / lateral tilt) and Pitch (Y-axis / forward-back tilt) in Z-Y-X mobile frame convention.
        var sinPitch = Math.Clamp(2f * ((qw * qx) + (qy * qz)), -1f, 1f);
        var pitchDeg = MathF.Asin(sinPitch) * radToDeg;

        var sinRoll = 2f * ((qw * qy) - (qz * qx));
        var cosRoll = 1f - (2f * ((qx * qx) + (qy * qy)));
        var rollDeg = MathF.Atan2(sinRoll, cosRoll) * radToDeg;

        var sinYaw = 2f * ((qw * qz) + (qx * qy));
        var cosYaw = 1f - (2f * ((qx * qx) + (qz * qz)));
        var yawDeg = MathF.Atan2(sinYaw, cosYaw) * radToDeg;

        var heading = explicitCompassHeadingDegrees ?? NormalizeCompassDegrees(-yawDeg);
        return new MobileAttitudeSample(
            qx,
            qy,
            qz,
            qw,
            pitchDeg,
            rollDeg,
            yawDeg,
            NormalizeCompassDegrees(heading),
            timestampMillis);
    }

    /// <summary>Wraps any angle in degrees into the canonical <c>[0, 360)</c> compass interval.</summary>
    public static float NormalizeCompassDegrees(float degrees)
    {
        if (!float.IsFinite(degrees))
        {
            return 0f;
        }

        var wrapped = degrees % 360f;
        return wrapped < 0f ? wrapped + 360f : wrapped;
    }
}

/// <summary>Zero-allocation barometric pressure and relative altitude reading.</summary>
public readonly record struct MobileBarometerSample(
    float PressureHectopascals,
    float RelativeAltitudeMeters,
    long TimestampMillis)
{
    /// <summary>Standard sea-level atmospheric pressure in hectopascals (<c>1013.25 hPa</c>).</summary>
    public const float StandardSeaLevelHpa = 1013.25f;

    /// <summary>Computes barometric altitude delta in meters relative to <paramref name="referencePressureHpa"/> using the international barometric formula.</summary>
    public static float ComputeRelativeAltitudeMeters(float pressureHpa, float referencePressureHpa = StandardSeaLevelHpa)
    {
        if (pressureHpa <= 0f || referencePressureHpa <= 0f)
        {
            return 0f;
        }

        return 44330f * (1f - MathF.Pow(pressureHpa / referencePressureHpa, 0.19029495f));
    }
}

/// <summary>Payload emitted when linear device acceleration exceeds the shake gesture threshold.</summary>
public readonly record struct MobileShakeEvent(
    float PeakAccelerationG,
    long TimestampMillis);

/// <summary>
/// Deterministic zero-allocation shake gesture detector filtering 3-axis accelerometer readings (<c>m/s^2</c>)
/// with a configurable G-force threshold and cooldown window.
/// </summary>
public struct MobileShakeDetector
{
    /// <summary>Standard Earth gravity acceleration (<c>9.80665 m/s^2</c>).</summary>
    public const float StandardGravityMetersPerSecSq = 9.80665f;

    /// <summary>Default net G-force threshold above <c>1g</c> required to trigger a shake event (<c>2.25g</c> total magnitude).</summary>
    public const float DefaultThresholdG = 2.25f;

    /// <summary>Default minimum interval between consecutive shake detections (<c>600 ms</c>).</summary>
    public const long DefaultCooldownMillis = 600L;

    private long _lastShakeMillis;
    private bool _hasTriggeredOnce;

    /// <summary>Evaluates an accelerometer sample (<c>m/s^2</c>) and returns <see langword="true"/> when a new shake gesture fires.</summary>
    public bool TryDetect(
        in MobileVector3Sample accelerometerMetersPerSecSq,
        out MobileShakeEvent shakeEvent,
        float thresholdG = DefaultThresholdG,
        long cooldownMillis = DefaultCooldownMillis)
    {
        var totalG = accelerometerMetersPerSecSq.Magnitude / StandardGravityMetersPerSecSq;
        if (!float.IsFinite(totalG) || totalG < MathF.Max(1.2f, thresholdG))
        {
            shakeEvent = default;
            return false;
        }

        var now = accelerometerMetersPerSecSq.TimestampMillis;
        if (_hasTriggeredOnce && now >= _lastShakeMillis && (now - _lastShakeMillis) < Math.Max(0L, cooldownMillis))
        {
            shakeEvent = default;
            return false;
        }

        _hasTriggeredOnce = true;
        _lastShakeMillis = now;
        shakeEvent = new MobileShakeEvent(totalG, now);
        return true;
    }

    /// <summary>Resets cooldown tracking state.</summary>
    public void Reset()
    {
        _hasTriggeredOnce = false;
        _lastShakeMillis = 0L;
    }
}

/// <summary>
/// Cross-platform mobile motion and environmental sensor service backed by Android <c>SensorManager</c>
/// and iOS <c>CoreMotion</c> (<c>CMMotionManager</c> / <c>CMAltimeter</c>).
/// Consumes zero sensor power when no channels are started and suspends automatically while backgrounded.
/// </summary>
public interface IMobileSensorService : IDisposable
{
    /// <summary>True when backed by live mobile OS hardware APIs rather than headless simulation.</summary>
    bool IsNativeRuntime { get; }

    /// <summary>Bitmask of sensor channels physically present on this device.</summary>
    MobileSensorMask SupportedSensors { get; }

    /// <summary>Bitmask of sensor channels currently requested by the application.</summary>
    MobileSensorMask ActiveSensors { get; }

    /// <summary>Current target sampling rate tier.</summary>
    MobileSensorSampleRate SampleRate { get; }

    /// <summary>True while hardware listeners are temporarily paused due to app backgrounding.</summary>
    bool IsSuspended { get; }

    /// <summary>Most recent gyroscope reading (<c>rad/s</c>).</summary>
    MobileVector3Sample LatestGyroscope { get; }

    /// <summary>Most recent accelerometer reading (<c>m/s^2</c>).</summary>
    MobileVector3Sample LatestAccelerometer { get; }

    /// <summary>Most recent magnetometer reading (<c>uT</c>).</summary>
    MobileVector3Sample LatestMagnetometer { get; }

    /// <summary>Most recent fused spatial attitude and compass heading reading.</summary>
    MobileAttitudeSample LatestAttitude { get; }

    /// <summary>Most recent barometric pressure and relative altitude reading.</summary>
    MobileBarometerSample LatestBarometer { get; }

    /// <summary>Raised on the UI thread when a new gyroscope sample arrives.</summary>
    event Action<MobileVector3Sample>? GyroscopeChanged;

    /// <summary>Raised on the UI thread when a new accelerometer sample arrives.</summary>
    event Action<MobileVector3Sample>? AccelerometerChanged;

    /// <summary>Raised on the UI thread when a new magnetometer sample arrives.</summary>
    event Action<MobileVector3Sample>? MagnetometerChanged;

    /// <summary>Raised on the UI thread when a new fused attitude / compass sample arrives.</summary>
    event Action<MobileAttitudeSample>? AttitudeChanged;

    /// <summary>Raised on the UI thread when a new barometric pressure sample arrives.</summary>
    event Action<MobileBarometerSample>? BarometerChanged;

    /// <summary>Raised on the UI thread when a physical shake gesture is detected from accelerometer data.</summary>
    event Action<MobileShakeEvent>? ShakeDetected;

    /// <summary>
    /// Starts sampling the specified <paramref name="sensors"/> at <paramref name="sampleRate"/>
    /// and returns the effective <see cref="ActiveSensors"/> bitmask intersecting <see cref="SupportedSensors"/>.
    /// </summary>
    MobileSensorMask Start(MobileSensorMask sensors, MobileSensorSampleRate sampleRate = MobileSensorSampleRate.Ui);

    /// <summary>Stops sampling the specified <paramref name="sensors"/> (defaults to <see cref="MobileSensorMask.All"/>).</summary>
    void Stop(MobileSensorMask sensors = MobileSensorMask.All);

    /// <summary>Suspends or resumes underlying OS sensor listeners across foreground/background lifecycle transitions.</summary>
    void SetLifecycleSuspended(bool suspended);
}

/// <summary>
/// Deterministic headless <see cref="IMobileSensorService"/> supporting synthetic sample injection for unit tests and desktop previews.
/// </summary>
public sealed class HeadlessMobileSensorService(
    MobileSensorMask supportedSensors = MobileSensorMask.All,
    TimeProvider? timeProvider = null) : IMobileSensorService
{
    private readonly TimeProvider _timeProvider = timeProvider ?? TimeProvider.System;
    private MobileShakeDetector _shakeDetector;
    private float? _baselinePressureHpa;
    private bool _disposed;

    /// <inheritdoc />
    public bool IsNativeRuntime => false;

    /// <inheritdoc />
    public MobileSensorMask SupportedSensors { get; } = supportedSensors;

    /// <inheritdoc />
    public MobileSensorMask ActiveSensors { get; private set; }

    /// <inheritdoc />
    public MobileSensorSampleRate SampleRate { get; private set; } = MobileSensorSampleRate.Ui;

    /// <inheritdoc />
    public bool IsSuspended { get; private set; }

    /// <inheritdoc />
    public MobileVector3Sample LatestGyroscope { get; private set; }

    /// <inheritdoc />
    public MobileVector3Sample LatestAccelerometer { get; private set; } = new(0f, 0f, MobileShakeDetector.StandardGravityMetersPerSecSq, 0L);

    /// <inheritdoc />
    public MobileVector3Sample LatestMagnetometer { get; private set; } = new(0f, 32f, -38f, 0L);

    /// <inheritdoc />
    public MobileAttitudeSample LatestAttitude { get; private set; } = MobileAttitudeSample.Identity;

    /// <inheritdoc />
    public MobileBarometerSample LatestBarometer { get; private set; } = new(MobileBarometerSample.StandardSeaLevelHpa, 0f, 0L);

    /// <inheritdoc />
    public event Action<MobileVector3Sample>? GyroscopeChanged;

    /// <inheritdoc />
    public event Action<MobileVector3Sample>? AccelerometerChanged;

    /// <inheritdoc />
    public event Action<MobileVector3Sample>? MagnetometerChanged;

    /// <inheritdoc />
    public event Action<MobileAttitudeSample>? AttitudeChanged;

    /// <inheritdoc />
    public event Action<MobileBarometerSample>? BarometerChanged;

    /// <inheritdoc />
    public event Action<MobileShakeEvent>? ShakeDetected;

    /// <inheritdoc />
    public MobileSensorMask Start(MobileSensorMask sensors, MobileSensorSampleRate sampleRate = MobileSensorSampleRate.Ui)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        SampleRate = sampleRate;
        ActiveSensors |= sensors & SupportedSensors;
        return ActiveSensors;
    }

    /// <inheritdoc />
    public void Stop(MobileSensorMask sensors = MobileSensorMask.All)
    {
        if (_disposed)
        {
            return;
        }

        ActiveSensors &= ~sensors;
        if ((ActiveSensors & MobileSensorMask.Accelerometer) == 0)
        {
            _shakeDetector.Reset();
        }
        if ((ActiveSensors & MobileSensorMask.Barometer) == 0)
        {
            _baselinePressureHpa = null;
        }
    }

    /// <inheritdoc />
    public void SetLifecycleSuspended(bool suspended)
    {
        if (_disposed)
        {
            return;
        }

        IsSuspended = suspended;
    }

    /// <summary>Pushes a synthetic gyroscope sample (<c>rad/s</c>) when <see cref="MobileSensorMask.Gyroscope"/> is active and not suspended.</summary>
    public bool PushGyroscope(float x, float y, float z, long? timestampMillis = null)
    {
        if (_disposed || IsSuspended || (ActiveSensors & MobileSensorMask.Gyroscope) == 0)
        {
            return false;
        }

        var sample = new MobileVector3Sample(x, y, z, timestampMillis ?? _timeProvider.GetUtcNow().ToUnixTimeMilliseconds());
        LatestGyroscope = sample;
        GyroscopeChanged?.Invoke(sample);
        return true;
    }

    /// <summary>Pushes a synthetic accelerometer sample (<c>m/s^2</c>) and evaluates shake detection.</summary>
    public bool PushAccelerometer(float x, float y, float z, long? timestampMillis = null)
    {
        if (_disposed || IsSuspended || (ActiveSensors & MobileSensorMask.Accelerometer) == 0)
        {
            return false;
        }

        var sample = new MobileVector3Sample(x, y, z, timestampMillis ?? _timeProvider.GetUtcNow().ToUnixTimeMilliseconds());
        LatestAccelerometer = sample;
        AccelerometerChanged?.Invoke(sample);
        if (_shakeDetector.TryDetect(in sample, out var shake))
        {
            ShakeDetected?.Invoke(shake);
        }
        return true;
    }

    /// <summary>Pushes a synthetic magnetometer sample (<c>uT</c>).</summary>
    public bool PushMagnetometer(float x, float y, float z, long? timestampMillis = null)
    {
        if (_disposed || IsSuspended || (ActiveSensors & MobileSensorMask.Magnetometer) == 0)
        {
            return false;
        }

        var sample = new MobileVector3Sample(x, y, z, timestampMillis ?? _timeProvider.GetUtcNow().ToUnixTimeMilliseconds());
        LatestMagnetometer = sample;
        MagnetometerChanged?.Invoke(sample);
        return true;
    }

    /// <summary>Pushes a synthetic spatial attitude quaternion and optional compass heading.</summary>
    public bool PushAttitudeQuaternion(float qx, float qy, float qz, float qw, float? compassHeadingDegrees = null, long? timestampMillis = null)
    {
        if (_disposed || IsSuspended || (ActiveSensors & MobileSensorMask.Attitude) == 0)
        {
            return false;
        }

        var ts = timestampMillis ?? _timeProvider.GetUtcNow().ToUnixTimeMilliseconds();
        var sample = MobileAttitudeSample.FromQuaternion(qx, qy, qz, qw, compassHeadingDegrees, ts);
        LatestAttitude = sample;
        AttitudeChanged?.Invoke(sample);
        return true;
    }

    /// <summary>Pushes a synthetic barometric pressure reading (<c>hPa</c>) and computes relative altitude.</summary>
    public bool PushBarometer(float pressureHpa, long? timestampMillis = null)
    {
        if (_disposed || IsSuspended || (ActiveSensors & MobileSensorMask.Barometer) == 0)
        {
            return false;
        }

        var baseline = _baselinePressureHpa ??= pressureHpa;
        var relAlt = MobileBarometerSample.ComputeRelativeAltitudeMeters(pressureHpa, baseline);
        var sample = new MobileBarometerSample(
            pressureHpa,
            relAlt,
            timestampMillis ?? _timeProvider.GetUtcNow().ToUnixTimeMilliseconds());
        LatestBarometer = sample;
        BarometerChanged?.Invoke(sample);
        return true;
    }

    /// <inheritdoc />
    public void Dispose()
    {
        _disposed = true;
        ActiveSensors = MobileSensorMask.None;
    }
}

/// <summary>Arena-scoped ambient sensor service registry.</summary>
public static class MobileSensorsAmbient
{
    /// <summary>Associates <paramref name="service"/> with <paramref name="arena"/> until the returned handle is disposed.</summary>
    public static IDisposable Register(NodeArena arena, IMobileSensorService service)
    {
        ArgumentNullException.ThrowIfNull(arena);
        ArgumentNullException.ThrowIfNull(service);

        var slot = ArenaPlatformAmbientTable.GetOrCreate(arena);
        slot.Sensors = service;
        return new ActionDisposable(() =>
        {
            if (ReferenceEquals(slot.Sensors, service))
            {
                slot.Sensors = null;
            }
        });
    }

    /// <summary>Returns the ambient <see cref="IMobileSensorService"/> registered for <paramref name="arena"/>, or <see langword="null"/>.</summary>
    public static IMobileSensorService? TryGet(NodeArena? arena)
        => ArenaPlatformAmbientTable.TryGet(arena)?.Sensors;
}

// ============================================================================
// Biometric Authentication Contracts (Face ID / Touch ID / Android BiometricPrompt)
// ============================================================================

/// <summary>Primary biometric modality enrolled on the mobile device.</summary>
public enum MobileBiometricKind : byte
{
    /// <summary>No biometric hardware or unknown modality.</summary>
    None = 0,

    /// <summary>Fingerprint sensor (Touch ID or Android under-display/capacitive fingerprint).</summary>
    Fingerprint = 1,

    /// <summary>3D/2D facial recognition (Face ID or Android Class 3 Face Unlock).</summary>
    Face = 2,

    /// <summary>Iris, Optic ID, or multi-modality system biometric prompt.</summary>
    IrisOrMultiple = 3,

    /// <summary>Device PIN / pattern / passcode credential fallback.</summary>
    DevicePasscode = 4
}

/// <summary>Hardware and enrollment availability of biometric authentication on the host device.</summary>
public enum MobileBiometricAvailability : byte
{
    /// <summary>Biometric hardware is present, enrolled, and ready to authenticate.</summary>
    Available = 0,

    /// <summary>Device lacks biometric sensor hardware.</summary>
    NoHardware = 1,

    /// <summary>Biometric hardware is present, but the user has not enrolled any fingerprint/face.</summary>
    NotEnrolled = 2,

    /// <summary>App lacks OS biometric permission (for example iOS Face ID TCC denied).</summary>
    PermissionDenied = 3,

    /// <summary>Biometric sensor is temporarily locked out due to too many failed attempts.</summary>
    TemporarilyLockedOut = 4,

    /// <summary>Biometric authentication is not supported by this OS version or host.</summary>
    Unsupported = 5
}

/// <summary>Outcome classification of a biometric authentication prompt.</summary>
public enum MobileBiometricStatus : byte
{
    /// <summary>User successfully authenticated via biometrics or permitted device passcode.</summary>
    Succeeded = 0,

    /// <summary>User or system dismissed/canceled the authentication prompt.</summary>
    Canceled = 1,

    /// <summary>Biometric verification failed without completing authentication.</summary>
    Failed = 2,

    /// <summary>Biometrics locked out due to excessive failed attempts.</summary>
    LockedOut = 3,

    /// <summary>Biometrics unavailable or not enrolled on the device.</summary>
    NotAvailable = 4,

    /// <summary>An unexpected platform error occurred.</summary>
    Error = 5
}

/// <summary>Configuration options for presenting a native mobile biometric authentication sheet.</summary>
public sealed record MobileBiometricPromptOptions
{
    /// <summary>Primary prompt title (Android <c>BiometricPrompt</c> title).</summary>
    public string Title { get; init; } = "Verify Identity";

    /// <summary>Optional secondary subtitle displayed beneath <see cref="Title"/> on Android.</summary>
    public string? Subtitle { get; init; }

    /// <summary>Localized explanation reason (displayed on both Android and iOS Face ID / Touch ID).</summary>
    public string Description { get; init; } = "Authenticate to continue.";

    /// <summary>Label for the negative/cancel button when <see cref="AllowDeviceCredentialFallback"/> is <see langword="false"/>.</summary>
    public string NegativeButtonText { get; init; } = "Cancel";

    /// <summary>When <see langword="true"/> (default), allows falling back to device PIN, pattern, or passcode.</summary>
    public bool AllowDeviceCredentialFallback { get; init; } = true;
}

/// <summary>Result returned when a biometric authentication request completes.</summary>
public readonly record struct MobileBiometricResult(
    MobileBiometricStatus Status,
    MobileBiometricKind Kind,
    string Message)
{
    /// <summary>True when <see cref="Status"/> is <see cref="MobileBiometricStatus.Succeeded"/>.</summary>
    public bool IsAuthenticated => Status == MobileBiometricStatus.Succeeded;
}

/// <summary>
/// Cross-platform mobile biometric authentication service backed by Android <c>BiometricPrompt</c> (API 28+)
/// and iOS <c>LocalAuthentication</c> (<c>LAContext</c> Face ID / Touch ID).
/// </summary>
public interface IMobileBiometricService
{
    /// <summary>True when backed by live mobile OS security frameworks rather than headless simulation.</summary>
    bool IsNativeRuntime { get; }

    /// <summary>Primary biometric hardware modality detected on the device.</summary>
    MobileBiometricKind PrimaryBiometricKind { get; }

    /// <summary>Checks current biometric hardware and enrollment readiness.</summary>
    MobileBiometricAvailability CheckAvailability();

    /// <summary>Presents the OS biometric prompt asynchronously and resolves on the caller/UI context.</summary>
    ValueTask<MobileBiometricResult> AuthenticateAsync(
        MobileBiometricPromptOptions? options = null,
        CancellationToken cancellationToken = default);
}

/// <summary>Deterministic headless <see cref="IMobileBiometricService"/> for unit tests and desktop simulation.</summary>
public sealed class HeadlessMobileBiometricService : IMobileBiometricService
{
    /// <inheritdoc />
    public bool IsNativeRuntime => false;

    /// <summary>Configurable simulated hardware modality (defaults to <see cref="MobileBiometricKind.Face"/>).</summary>
    public MobileBiometricKind PrimaryBiometricKind { get; set; } = MobileBiometricKind.Face;

    /// <summary>Configurable simulated availability returned by <see cref="CheckAvailability"/>.</summary>
    public MobileBiometricAvailability SimulatedAvailability { get; set; } = MobileBiometricAvailability.Available;

    /// <summary>Configurable simulated status returned by <see cref="AuthenticateAsync"/> when available.</summary>
    public MobileBiometricStatus NextResultStatus { get; set; } = MobileBiometricStatus.Succeeded;

    /// <summary>Number of <see cref="AuthenticateAsync"/> invocations recorded.</summary>
    public int PromptCount { get; private set; }

    /// <summary>Options passed to the most recent <see cref="AuthenticateAsync"/> call.</summary>
    public MobileBiometricPromptOptions? LastOptions { get; private set; }

    /// <inheritdoc />
    public MobileBiometricAvailability CheckAvailability() => SimulatedAvailability;

    /// <inheritdoc />
    public ValueTask<MobileBiometricResult> AuthenticateAsync(
        MobileBiometricPromptOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        if (cancellationToken.IsCancellationRequested)
        {
            return ValueTask.FromResult(new MobileBiometricResult(
                MobileBiometricStatus.Canceled,
                PrimaryBiometricKind,
                "Biometric authentication canceled."));
        }

        PromptCount++;
        LastOptions = options ?? new MobileBiometricPromptOptions();

        if (SimulatedAvailability != MobileBiometricAvailability.Available)
        {
            return ValueTask.FromResult(new MobileBiometricResult(
                MobileBiometricStatus.NotAvailable,
                PrimaryBiometricKind,
                string.Create(CultureInfo.InvariantCulture, $"Biometrics unavailable ({SimulatedAvailability})")));
        }

        var msg = NextResultStatus == MobileBiometricStatus.Succeeded
            ? string.Create(CultureInfo.InvariantCulture, $"Verified via {PrimaryBiometricKind} (Simulated)")
            : string.Create(CultureInfo.InvariantCulture, $"Biometric {NextResultStatus} (Simulated)");
        return ValueTask.FromResult(new MobileBiometricResult(NextResultStatus, PrimaryBiometricKind, msg));
    }
}

/// <summary>Arena-scoped ambient biometric authentication service registry.</summary>
public static class MobileBiometricsAmbient
{
    /// <summary>Associates <paramref name="service"/> with <paramref name="arena"/> until the returned handle is disposed.</summary>
    public static IDisposable Register(NodeArena arena, IMobileBiometricService service)
    {
        ArgumentNullException.ThrowIfNull(arena);
        ArgumentNullException.ThrowIfNull(service);

        var slot = ArenaPlatformAmbientTable.GetOrCreate(arena);
        slot.Biometrics = service;
        return new ActionDisposable(() =>
        {
            if (ReferenceEquals(slot.Biometrics, service))
            {
                slot.Biometrics = null;
            }
        });
    }

    /// <summary>Returns the ambient <see cref="IMobileBiometricService"/> registered for <paramref name="arena"/>, or <see langword="null"/>.</summary>
    public static IMobileBiometricService? TryGet(NodeArena? arena)
        => ArenaPlatformAmbientTable.TryGet(arena)?.Biometrics;
}

// ============================================================================
// GPS & Geolocation Contracts (Android LocationManager / iOS CLLocationManager)
// ============================================================================

/// <summary>Desired horizontal geolocation accuracy and power profile.</summary>
public enum MobileLocationAccuracy : byte
{
    /// <summary>Coarse cell/Wi-Fi accuracy (~100–500 m, lowest battery usage).</summary>
    Approximate = 0,

    /// <summary>Balanced urban positioning (~10–30 m).</summary>
    Balanced = 1,

    /// <summary>High-accuracy GNSS/GPS fix (~3–10 m).</summary>
    Best = 2,

    /// <summary>Maximum continuous GNSS + sensor fusion accuracy for turn-by-turn navigation.</summary>
    Navigation = 3
}

/// <summary>Immutable geographic fix reported by mobile GNSS/GPS or network location providers.</summary>
public readonly record struct MobileGeoCoordinate(
    double Latitude,
    double Longitude,
    double? AltitudeMeters,
    float HorizontalAccuracyMeters,
    float? SpeedMetersPerSecond,
    float? BearingDegrees,
    long TimestampMillis,
    bool IsMock = false)
{
    /// <summary>Computes great-circle Haversine surface distance in meters between this coordinate and <paramref name="other"/>.</summary>
    public double DistanceToMeters(in MobileGeoCoordinate other)
    {
        const double earthRadiusMeters = 6_371_008.8;
        const double degToRad = Math.PI / 180.0;

        var dLat = (other.Latitude - Latitude) * degToRad;
        var dLon = (other.Longitude - Longitude) * degToRad;
        var lat1 = Latitude * degToRad;
        var lat2 = other.Latitude * degToRad;

        var sinLat = Math.Sin(dLat * 0.5);
        var sinLon = Math.Sin(dLon * 0.5);
        var a = (sinLat * sinLat) + (Math.Cos(lat1) * Math.Cos(lat2) * sinLon * sinLon);
        var c = 2.0 * Math.Atan2(Math.Sqrt(a), Math.Sqrt(Math.Max(0.0, 1.0 - a)));
        return earthRadiusMeters * c;
    }
}

/// <summary>Outcome of a single-shot geolocation query including permission status.</summary>
public readonly record struct MobileLocationResult(
    bool Success,
    MobileGeoCoordinate Coordinate,
    MobilePermissionStatus PermissionStatus,
    string Message);

/// <summary>
/// Cross-platform mobile GPS and geolocation service backed by Android <c>LocationManager</c>
/// and iOS <c>CLLocationManager</c>, integrated with <see cref="IMobilePermissionService"/>.
/// </summary>
public interface IMobileLocationService : IDisposable
{
    /// <summary>True when backed by live mobile OS geolocation providers rather than headless simulation.</summary>
    bool IsNativeRuntime { get; }

    /// <summary>True while continuous location tracking is active.</summary>
    bool IsTracking { get; }

    /// <summary>True while active tracking is temporarily paused while the application is backgrounded.</summary>
    bool IsSuspended { get; }

    /// <summary>Most recently observed coordinate fix, or <see langword="null"/> if no fix has been acquired yet.</summary>
    MobileGeoCoordinate? LastKnownLocation { get; }

    /// <summary>Raised on the UI thread whenever a new coordinate fix arrives.</summary>
    event Action<MobileGeoCoordinate>? LocationChanged;

    /// <summary>Raised on the UI thread when a provider or permission error occurs during tracking.</summary>
    event Action<string>? LocationError;

    /// <summary>Requests location authorization if needed and acquires a single current coordinate fix.</summary>
    ValueTask<MobileLocationResult> GetCurrentLocationAsync(
        MobileLocationAccuracy accuracy = MobileLocationAccuracy.Balanced,
        CancellationToken cancellationToken = default);

    /// <summary>Starts continuous foreground location updates with minimum displacement filter <paramref name="minDistanceMeters"/>.</summary>
    bool StartTracking(
        MobileLocationAccuracy accuracy = MobileLocationAccuracy.Balanced,
        float minDistanceMeters = 5f);

    /// <summary>Stops continuous location updates.</summary>
    void StopTracking();

    /// <summary>Suspends or resumes active foreground location listeners across app lifecycle transitions.</summary>
    void SetLifecycleSuspended(bool suspended);
}

/// <summary>Deterministic headless <see cref="IMobileLocationService"/> for unit tests and desktop previews.</summary>
public sealed class HeadlessMobileLocationService(
    IMobilePermissionService? permissions = null,
    TimeProvider? timeProvider = null) : IMobileLocationService
{
    private readonly IMobilePermissionService? _permissions = permissions;
    private readonly TimeProvider _timeProvider = timeProvider ?? TimeProvider.System;
    private bool _disposed;

    /// <inheritdoc />
    public bool IsNativeRuntime => false;

    /// <inheritdoc />
    public bool IsTracking { get; private set; }

    /// <inheritdoc />
    public bool IsSuspended { get; private set; }

    /// <inheritdoc />
    public MobileGeoCoordinate? LastKnownLocation { get; private set; }

    /// <summary>Default simulated coordinate returned by <see cref="GetCurrentLocationAsync"/> when none was pushed.</summary>
    public MobileGeoCoordinate SimulatedCoordinate { get; set; } = new(
        Latitude: 31.2304,
        Longitude: 121.4737,
        AltitudeMeters: 12.5,
        HorizontalAccuracyMeters: 4.8f,
        SpeedMetersPerSecond: 1.4f,
        BearingDegrees: 72f,
        TimestampMillis: 0L,
        IsMock: true);

    /// <inheritdoc />
    public event Action<MobileGeoCoordinate>? LocationChanged;

    /// <inheritdoc />
    public event Action<string>? LocationError;

    /// <inheritdoc />
    public ValueTask<MobileLocationResult> GetCurrentLocationAsync(
        MobileLocationAccuracy accuracy = MobileLocationAccuracy.Balanced,
        CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        _ = accuracy;

        if (cancellationToken.IsCancellationRequested)
        {
            return ValueTask.FromResult(new MobileLocationResult(
                false,
                default,
                MobilePermissionStatus.Denied,
                "Location request canceled."));
        }

        if (_permissions is not null)
        {
            var status = _permissions.CheckStatus(MobilePermissionKind.Location);
            if (status == MobilePermissionStatus.NotRequested)
            {
                var tcs = new TaskCompletionSource<MobileLocationResult>(TaskCreationOptions.RunContinuationsAsynchronously);
                _permissions.RequestPermission(MobilePermissionKind.Location, (_, granted) =>
                {
                    if (granted is MobilePermissionStatus.Granted or MobilePermissionStatus.Limited)
                    {
                        var fix = StampCoordinate(SimulatedCoordinate);
                        LastKnownLocation = fix;
                        LocationChanged?.Invoke(fix);
                        tcs.TrySetResult(new MobileLocationResult(true, fix, granted, FormatCoordinateSummary(in fix)));
                    }
                    else
                    {
                        var msg = $"Location permission {granted}";
                        LocationError?.Invoke(msg);
                        tcs.TrySetResult(new MobileLocationResult(false, default, granted, msg));
                    }
                });
                return new ValueTask<MobileLocationResult>(tcs.Task);
            }

            if (status is not (MobilePermissionStatus.Granted or MobilePermissionStatus.Limited))
            {
                var msg = $"Location permission {status}";
                LocationError?.Invoke(msg);
                return ValueTask.FromResult(new MobileLocationResult(false, default, status, msg));
            }
        }

        var current = StampCoordinate(LastKnownLocation ?? SimulatedCoordinate);
        LastKnownLocation = current;
        LocationChanged?.Invoke(current);
        return ValueTask.FromResult(new MobileLocationResult(
            true,
            current,
            MobilePermissionStatus.Granted,
            FormatCoordinateSummary(in current)));
    }

    /// <inheritdoc />
    public bool StartTracking(MobileLocationAccuracy accuracy = MobileLocationAccuracy.Balanced, float minDistanceMeters = 5f)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        _ = accuracy;
        _ = minDistanceMeters;

        if (_permissions is not null)
        {
            var status = _permissions.CheckStatus(MobilePermissionKind.Location);
            if (status == MobilePermissionStatus.NotRequested)
            {
                _permissions.RequestPermission(MobilePermissionKind.Location, (_, granted) =>
                {
                    if (!_disposed && granted is MobilePermissionStatus.Granted or MobilePermissionStatus.Limited)
                    {
                        IsTracking = true;
                        PushLocation(SimulatedCoordinate);
                    }
                });
                return true;
            }

            if (status is not (MobilePermissionStatus.Granted or MobilePermissionStatus.Limited))
            {
                LocationError?.Invoke($"Location permission {status}");
                return false;
            }
        }

        IsTracking = true;
        if (!IsSuspended)
        {
            PushLocation(LastKnownLocation ?? SimulatedCoordinate);
        }
        return true;
    }

    /// <inheritdoc />
    public void StopTracking() => IsTracking = false;

    /// <inheritdoc />
    public void SetLifecycleSuspended(bool suspended)
    {
        if (_disposed)
        {
            return;
        }

        IsSuspended = suspended;
    }

    /// <summary>Pushes a synthetic GPS coordinate fix when tracking is active and not suspended.</summary>
    public bool PushLocation(MobileGeoCoordinate coordinate)
    {
        if (_disposed)
        {
            return false;
        }

        var stamped = StampCoordinate(coordinate);
        LastKnownLocation = stamped;
        if (!IsTracking || IsSuspended)
        {
            return false;
        }

        LocationChanged?.Invoke(stamped);
        return true;
    }

    private MobileGeoCoordinate StampCoordinate(MobileGeoCoordinate coord)
        => coord.TimestampMillis > 0L
            ? coord
            : coord with { TimestampMillis = _timeProvider.GetUtcNow().ToUnixTimeMilliseconds() };

    private static string FormatCoordinateSummary(in MobileGeoCoordinate c)
        => string.Create(CultureInfo.InvariantCulture, $"{c.Latitude:F5}, {c.Longitude:F5} (±{c.HorizontalAccuracyMeters:F1}m)");

    /// <inheritdoc />
    public void Dispose()
    {
        _disposed = true;
        IsTracking = false;
    }
}

/// <summary>Arena-scoped ambient GPS/location service registry.</summary>
public static class MobileLocationAmbient
{
    /// <summary>Associates <paramref name="service"/> with <paramref name="arena"/> until the returned handle is disposed.</summary>
    public static IDisposable Register(NodeArena arena, IMobileLocationService service)
    {
        ArgumentNullException.ThrowIfNull(arena);
        ArgumentNullException.ThrowIfNull(service);

        var slot = ArenaPlatformAmbientTable.GetOrCreate(arena);
        slot.Location = service;
        return new ActionDisposable(() =>
        {
            if (ReferenceEquals(slot.Location, service))
            {
                slot.Location = null;
            }
        });
    }

    /// <summary>Returns the ambient <see cref="IMobileLocationService"/> registered for <paramref name="arena"/>, or <see langword="null"/>.</summary>
    public static IMobileLocationService? TryGet(NodeArena? arena)
        => ArenaPlatformAmbientTable.TryGet(arena)?.Location;
}
