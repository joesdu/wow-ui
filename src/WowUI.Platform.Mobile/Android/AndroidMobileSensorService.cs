#if ANDROID
#pragma warning disable CA1422 // Compatibility across Android API 24..37 SDKs
using Android.Content;
using Android.Hardware;
using Android.OS;
using Android.Runtime;
using WowUI.Platform.Abstractions;

namespace WowUI.Platform.Mobile.Android;

/// <summary>
/// Live Android <see cref="IMobileSensorService"/> backed by <see cref="SensorManager"/> on the main UI looper.
/// Registers zero native listeners until <see cref="Start"/> is called and unregisters them automatically when backgrounded.
/// </summary>
public sealed class AndroidMobileSensorService : IMobileSensorService
{
    private readonly SensorManager? _sensorManager;
    private readonly Handler? _mainHandler;
    private readonly Sensor? _gyroSensor;
    private readonly Sensor? _accelSensor;
    private readonly Sensor? _magSensor;
    private readonly Sensor? _rotationSensor;
    private readonly Sensor? _pressureSensor;
    private readonly float[] _quaternionScratch = new float[4];
    private SensorDispatchListener? _listener;
    private MobileSensorMask _registeredMask;
    private MobileShakeDetector _shakeDetector;
    private float? _baselinePressureHpa;
    private bool _disposed;

    /// <summary>Creates a live Android sensor service bound to <paramref name="context"/>.</summary>
    public AndroidMobileSensorService(Context context)
    {
        ArgumentNullException.ThrowIfNull(context);

        _sensorManager = context.GetSystemService(Context.SensorService) as SensorManager;
        _mainHandler = Looper.MainLooper is { } looper ? new Handler(looper) : null;

        if (_sensorManager is not null)
        {
            _gyroSensor = _sensorManager.GetDefaultSensor(SensorType.Gyroscope);
            _accelSensor = _sensorManager.GetDefaultSensor(SensorType.Accelerometer);
            _magSensor = _sensorManager.GetDefaultSensor(SensorType.MagneticField);
            _rotationSensor = _sensorManager.GetDefaultSensor(SensorType.RotationVector)
                ?? _sensorManager.GetDefaultSensor(SensorType.GameRotationVector);
            _pressureSensor = _sensorManager.GetDefaultSensor(SensorType.Pressure);

            var supported = MobileSensorMask.None;
            if (_gyroSensor is not null) supported |= MobileSensorMask.Gyroscope;
            if (_accelSensor is not null) supported |= MobileSensorMask.Accelerometer;
            if (_magSensor is not null) supported |= MobileSensorMask.Magnetometer;
            if (_rotationSensor is not null) supported |= MobileSensorMask.Attitude;
            if (_pressureSensor is not null) supported |= MobileSensorMask.Barometer;
            SupportedSensors = supported;
        }
    }

    /// <inheritdoc />
    public bool IsNativeRuntime => true;

    /// <inheritdoc />
    public MobileSensorMask SupportedSensors { get; }

    /// <inheritdoc />
    public MobileSensorMask ActiveSensors { get; private set; }

    /// <inheritdoc />
    public MobileSensorSampleRate SampleRate { get; private set; } = MobileSensorSampleRate.Ui;

    /// <inheritdoc />
    public bool IsSuspended { get; private set; }

    /// <inheritdoc />
    public MobileVector3Sample LatestGyroscope { get; private set; }

    /// <inheritdoc />
    public MobileVector3Sample LatestAccelerometer { get; private set; }

    /// <inheritdoc />
    public MobileVector3Sample LatestMagnetometer { get; private set; }

    /// <inheritdoc />
    public MobileAttitudeSample LatestAttitude { get; private set; } = MobileAttitudeSample.Identity;

    /// <inheritdoc />
    public MobileBarometerSample LatestBarometer { get; private set; }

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

        var rateChanged = SampleRate != sampleRate;
        SampleRate = sampleRate;
        ActiveSensors |= sensors & SupportedSensors;

        if (!IsSuspended)
        {
            if (rateChanged && _registeredMask != MobileSensorMask.None)
            {
                UnregisterAllHardwareListeners();
            }
            SyncHardwareRegistrations();
        }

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

        SyncHardwareRegistrations();
    }

    /// <inheritdoc />
    public void SetLifecycleSuspended(bool suspended)
    {
        if (_disposed || IsSuspended == suspended)
        {
            return;
        }

        IsSuspended = suspended;
        if (suspended)
        {
            UnregisterAllHardwareListeners();
        }
        else
        {
            SyncHardwareRegistrations();
        }
    }

    private void SyncHardwareRegistrations()
    {
        if (_sensorManager is null)
        {
            return;
        }

        var desired = IsSuspended ? MobileSensorMask.None : ActiveSensors;
        if (desired == _registeredMask)
        {
            return;
        }

        UnregisterAllHardwareListeners();
        if (desired == MobileSensorMask.None)
        {
            return;
        }

        _listener ??= new SensorDispatchListener(this);
        var delay = MapSensorDelay(SampleRate);

        TryRegisterChannel(desired, MobileSensorMask.Gyroscope, _gyroSensor, delay);
        TryRegisterChannel(desired, MobileSensorMask.Accelerometer, _accelSensor, delay);
        TryRegisterChannel(desired, MobileSensorMask.Magnetometer, _magSensor, delay);
        TryRegisterChannel(desired, MobileSensorMask.Attitude, _rotationSensor, delay);
        TryRegisterChannel(desired, MobileSensorMask.Barometer, _pressureSensor, delay);
    }

    private void TryRegisterChannel(MobileSensorMask desired, MobileSensorMask channel, Sensor? sensor, SensorDelay delay)
    {
        if ((desired & channel) == 0 || sensor is null || _sensorManager is null || _listener is null)
        {
            return;
        }

        var ok = _mainHandler is not null
            ? _sensorManager.RegisterListener(_listener, sensor, delay, _mainHandler)
            : _sensorManager.RegisterListener(_listener, sensor, delay);
        if (ok)
        {
            _registeredMask |= channel;
        }
    }

    private void UnregisterAllHardwareListeners()
    {
        if (_registeredMask == MobileSensorMask.None || _sensorManager is null || _listener is null)
        {
            _registeredMask = MobileSensorMask.None;
            return;
        }

        try
        {
            _sensorManager.UnregisterListener(_listener);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            // Ignore teardown races on vendor sensor HALs.
        }

        _registeredMask = MobileSensorMask.None;
    }

    private void OnNativeSensorEvent(SensorEvent e)
    {
        if (_disposed || IsSuspended || e.Sensor is not { } sensor || e.Values is not { } values || values.Count == 0)
        {
            return;
        }

        // Convert nanosecond monotonic sensor timestamp to milliseconds.
        var timestampMs = e.Timestamp > 0L ? e.Timestamp / 1_000_000L : DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        var type = sensor.Type;

        if (type == SensorType.Gyroscope && values.Count >= 3 && (ActiveSensors & MobileSensorMask.Gyroscope) != 0)
        {
            var sample = new MobileVector3Sample(values[0], values[1], values[2], timestampMs);
            LatestGyroscope = sample;
            GyroscopeChanged?.Invoke(sample);
        }
        else if (type == SensorType.Accelerometer && values.Count >= 3 && (ActiveSensors & MobileSensorMask.Accelerometer) != 0)
        {
            var sample = new MobileVector3Sample(values[0], values[1], values[2], timestampMs);
            LatestAccelerometer = sample;
            AccelerometerChanged?.Invoke(sample);
            if (_shakeDetector.TryDetect(in sample, out var shake))
            {
                ShakeDetected?.Invoke(shake);
            }
        }
        else if (type == SensorType.MagneticField && values.Count >= 3 && (ActiveSensors & MobileSensorMask.Magnetometer) != 0)
        {
            var sample = new MobileVector3Sample(values[0], values[1], values[2], timestampMs);
            LatestMagnetometer = sample;
            MagnetometerChanged?.Invoke(sample);
        }
        else if ((type == SensorType.RotationVector || type == SensorType.GameRotationVector)
                 && values.Count >= 3
                 && (ActiveSensors & MobileSensorMask.Attitude) != 0)
        {
            var vx = values[0];
            var vy = values[1];
            var vz = values[2];
            float qw;
            if (values.Count >= 4)
            {
                qw = values[3];
            }
            else
            {
                var sq = 1f - ((vx * vx) + (vy * vy) + (vz * vz));
                qw = sq > 0f ? MathF.Sqrt(sq) : 0f;
            }

            _quaternionScratch[0] = qw;
            _quaternionScratch[1] = vx;
            _quaternionScratch[2] = vy;
            _quaternionScratch[3] = vz;
            var attitude = MobileAttitudeSample.FromQuaternion(
                _quaternionScratch[1],
                _quaternionScratch[2],
                _quaternionScratch[3],
                _quaternionScratch[0],
                explicitCompassHeadingDegrees: null,
                timestampMs);
            LatestAttitude = attitude;
            AttitudeChanged?.Invoke(attitude);
        }
        else if (type == SensorType.Pressure && (ActiveSensors & MobileSensorMask.Barometer) != 0)
        {
            var hpa = values[0];
            var baseline = _baselinePressureHpa ??= hpa;
            var relAlt = MobileBarometerSample.ComputeRelativeAltitudeMeters(hpa, baseline);
            var sample = new MobileBarometerSample(hpa, relAlt, timestampMs);
            LatestBarometer = sample;
            BarometerChanged?.Invoke(sample);
        }
    }

    private static SensorDelay MapSensorDelay(MobileSensorSampleRate sampleRate) => sampleRate switch
    {
        MobileSensorSampleRate.Normal => SensorDelay.Normal,
        MobileSensorSampleRate.Game => SensorDelay.Game,
        _ => SensorDelay.Ui
    };

    /// <inheritdoc />
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        ActiveSensors = MobileSensorMask.None;
        UnregisterAllHardwareListeners();
        _listener?.Dispose();
        _listener = null;
        _mainHandler?.Dispose();
    }

    private sealed class SensorDispatchListener(AndroidMobileSensorService owner)
        : global::Java.Lang.Object, ISensorEventListener
    {
        public void OnAccuracyChanged(Sensor? sensor, [GeneratedEnum] SensorStatus accuracy)
        {
        }

        public void OnSensorChanged(SensorEvent? e)
        {
            if (e is not null)
            {
                owner.OnNativeSensorEvent(e);
            }
        }
    }
}
#pragma warning restore CA1422
#endif
