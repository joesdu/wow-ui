#if ANDROID
#pragma warning disable CA1422 // Compatibility across Android API 24..37 SDKs
using Android.Content;
using Android.Hardware;
using Android.OS;
using Android.Runtime;
using WowUI.Platform.Abstractions;

namespace WowUI.Platform.Mobile.Android;

/// <summary>
/// Live Android <see cref="IMobileSensorService"/> backed by <see cref="SensorManager"/> on a dedicated
/// background <see cref="HandlerThread"/> with VSync-paced UI-thread event coalescing.
/// Registers zero native listeners until <see cref="Start"/> is called, never floods <see cref="Looper.MainLooper"/>
/// with raw hardware JNI sensor bursts, and unregisters automatically when backgrounded.
/// </summary>
public sealed class AndroidMobileSensorService : IMobileSensorService
{
    private readonly SensorManager? _sensorManager;
    private readonly Handler? _mainHandler;
    private readonly global::Java.Lang.Runnable _uiDispatchRunnable;
    private readonly Lock _sampleLock = new();
    private readonly Sensor? _gyroSensor;
    private readonly Sensor? _accelSensor;
    private readonly Sensor? _magSensor;
    private readonly Sensor? _rotationSensor;
    private readonly Sensor? _pressureSensor;
    private readonly float[] _quaternionScratch = new float[4];

    private HandlerThread? _sensorThread;
    private Handler? _sensorHandler;
    private SensorDispatchListener? _listener;
    private MobileSensorMask _registeredMask;
    private MobileSensorMask _dirtyChannels;
    private MobileShakeDetector _shakeDetector;
    private MobileShakeEvent _pendingShake;
    private bool _hasPendingShake;
    private MobileVector3Sample _latestGyro;
    private MobileVector3Sample _latestAccel;
    private MobileVector3Sample _latestMag;
    private MobileAttitudeSample _latestAttitude = MobileAttitudeSample.Identity;
    private MobileBarometerSample _latestBarometer;
    private float? _baselinePressureHpa;
    private long _lastUiDispatchTickMs;
    private int _uiDispatchScheduled;
    private bool _disposed;

    /// <summary>Creates a live Android sensor service bound to <paramref name="context"/>.</summary>
    public AndroidMobileSensorService(Context context)
    {
        ArgumentNullException.ThrowIfNull(context);

        _sensorManager = context.GetSystemService(Context.SensorService) as SensorManager;
        _mainHandler = Looper.MainLooper is { } looper ? new Handler(looper) : null;
        _uiDispatchRunnable = new global::Java.Lang.Runnable(DispatchCoalescedSamplesOnUiThread);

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
    public MobileVector3Sample LatestGyroscope
    {
        get { lock (_sampleLock) return _latestGyro; }
    }

    /// <inheritdoc />
    public MobileVector3Sample LatestAccelerometer
    {
        get { lock (_sampleLock) return _latestAccel; }
    }

    /// <inheritdoc />
    public MobileVector3Sample LatestMagnetometer
    {
        get { lock (_sampleLock) return _latestMag; }
    }

    /// <inheritdoc />
    public MobileAttitudeSample LatestAttitude
    {
        get { lock (_sampleLock) return _latestAttitude; }
    }

    /// <inheritdoc />
    public MobileBarometerSample LatestBarometer
    {
        get { lock (_sampleLock) return _latestBarometer; }
    }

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
        lock (_sampleLock)
        {
            _dirtyChannels &= ActiveSensors;
            if ((ActiveSensors & MobileSensorMask.Accelerometer) == 0)
            {
                _shakeDetector.Reset();
                _hasPendingShake = false;
            }
            if ((ActiveSensors & MobileSensorMask.Barometer) == 0)
            {
                _baselinePressureHpa = null;
            }
        }

        if (ActiveSensors == MobileSensorMask.None)
        {
            CancelPendingUiDispatch();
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
            CancelPendingUiDispatch();
            UnregisterAllHardwareListeners();
        }
        else
        {
            SyncHardwareRegistrations();
        }
    }

    private Handler? EnsureSensorHandler()
    {
        if (_sensorHandler is not null)
        {
            return _sensorHandler;
        }

        var thread = new HandlerThread("WowUI-Sensors", (int)global::Android.OS.ThreadPriority.Default);
        thread.Start();
        if (thread.Looper is { } looper)
        {
            _sensorThread = thread;
            _sensorHandler = new Handler(looper);
            return _sensorHandler;
        }

        thread.QuitSafely();
        thread.Dispose();
        return _mainHandler;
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
        var targetHandler = EnsureSensorHandler();

        TryRegisterChannel(desired, MobileSensorMask.Gyroscope, _gyroSensor, delay, targetHandler);
        TryRegisterChannel(desired, MobileSensorMask.Accelerometer, _accelSensor, delay, targetHandler);
        TryRegisterChannel(desired, MobileSensorMask.Magnetometer, _magSensor, delay, targetHandler);
        TryRegisterChannel(desired, MobileSensorMask.Attitude, _rotationSensor, delay, targetHandler);
        TryRegisterChannel(desired, MobileSensorMask.Barometer, _pressureSensor, delay, targetHandler);
    }

    private void TryRegisterChannel(
        MobileSensorMask desired,
        MobileSensorMask channel,
        Sensor? sensor,
        SensorDelay delay,
        Handler? targetHandler)
    {
        if ((desired & channel) == 0 || sensor is null || _sensorManager is null || _listener is null)
        {
            return;
        }

        var ok = targetHandler is not null
            ? _sensorManager.RegisterListener(_listener, sensor, delay, targetHandler)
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

    private void CancelPendingUiDispatch()
    {
        _mainHandler?.RemoveCallbacks(_uiDispatchRunnable);
        Interlocked.Exchange(ref _uiDispatchScheduled, 0);
        lock (_sampleLock)
        {
            _dirtyChannels = MobileSensorMask.None;
            _hasPendingShake = false;
        }
    }

    private void OnNativeSensorEvent(SensorEvent e)
    {
        if (_disposed || IsSuspended || e.Sensor is not { } sensor || e.Values is not { } values || values.Count == 0)
        {
            return;
        }

        var active = ActiveSensors;
        if (active == MobileSensorMask.None)
        {
            return;
        }

        // Convert nanosecond monotonic sensor timestamp to milliseconds.
        var timestampMs = e.Timestamp > 0L ? e.Timestamp / 1_000_000L : DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        var type = sensor.Type;
        var urgentShake = false;

        lock (_sampleLock)
        {
            if (type == SensorType.Gyroscope && values.Count >= 3 && (active & MobileSensorMask.Gyroscope) != 0)
            {
                _latestGyro = new MobileVector3Sample(values[0], values[1], values[2], timestampMs);
                _dirtyChannels |= MobileSensorMask.Gyroscope;
            }
            else if (type == SensorType.Accelerometer && values.Count >= 3 && (active & MobileSensorMask.Accelerometer) != 0)
            {
                var sample = new MobileVector3Sample(values[0], values[1], values[2], timestampMs);
                _latestAccel = sample;
                _dirtyChannels |= MobileSensorMask.Accelerometer;
                if (_shakeDetector.TryDetect(in sample, out var shake))
                {
                    _pendingShake = shake;
                    _hasPendingShake = true;
                    urgentShake = true;
                }
            }
            else if (type == SensorType.MagneticField && values.Count >= 3 && (active & MobileSensorMask.Magnetometer) != 0)
            {
                _latestMag = new MobileVector3Sample(values[0], values[1], values[2], timestampMs);
                _dirtyChannels |= MobileSensorMask.Magnetometer;
            }
            else if ((type == SensorType.RotationVector || type == SensorType.GameRotationVector)
                     && values.Count >= 3
                     && (active & MobileSensorMask.Attitude) != 0)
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
                _latestAttitude = MobileAttitudeSample.FromQuaternion(
                    _quaternionScratch[1],
                    _quaternionScratch[2],
                    _quaternionScratch[3],
                    _quaternionScratch[0],
                    explicitCompassHeadingDegrees: null,
                    timestampMs);
                _dirtyChannels |= MobileSensorMask.Attitude;
            }
            else if (type == SensorType.Pressure && (active & MobileSensorMask.Barometer) != 0)
            {
                var hpa = values[0];
                var baseline = _baselinePressureHpa ??= hpa;
                var relAlt = MobileBarometerSample.ComputeRelativeAltitudeMeters(hpa, baseline);
                _latestBarometer = new MobileBarometerSample(hpa, relAlt, timestampMs);
                _dirtyChannels |= MobileSensorMask.Barometer;
            }
            else
            {
                return;
            }
        }

        ScheduleUiDispatch(urgentShake);
    }

    private void ScheduleUiDispatch(bool immediate)
    {
        if (_disposed || IsSuspended || _mainHandler is null)
        {
            return;
        }

        if (Interlocked.CompareExchange(ref _uiDispatchScheduled, 1, 0) != 0)
        {
            return;
        }

        var minIntervalMs = MapMinUiIntervalMs(SampleRate);
        var nowMs = global::System.Environment.TickCount64;
        var lastMs = Volatile.Read(ref _lastUiDispatchTickMs);
        var elapsed = nowMs - lastMs;
        var delayMs = immediate || lastMs == 0 || elapsed >= minIntervalMs
            ? 0L
            : Math.Clamp(minIntervalMs - elapsed, 1L, minIntervalMs);

        var posted = delayMs <= 0L
            ? _mainHandler.Post(_uiDispatchRunnable)
            : _mainHandler.PostDelayed(_uiDispatchRunnable, delayMs);
        if (!posted)
        {
            Interlocked.Exchange(ref _uiDispatchScheduled, 0);
        }
    }

    private void DispatchCoalescedSamplesOnUiThread()
    {
        Interlocked.Exchange(ref _uiDispatchScheduled, 0);
        Volatile.Write(ref _lastUiDispatchTickMs, global::System.Environment.TickCount64);

        if (_disposed || IsSuspended)
        {
            return;
        }

        var active = ActiveSensors;
        if (active == MobileSensorMask.None)
        {
            return;
        }

        MobileSensorMask dirty;
        MobileVector3Sample gyro;
        MobileVector3Sample accel;
        MobileVector3Sample mag;
        MobileAttitudeSample attitude;
        MobileBarometerSample baro;
        bool hasShake;
        MobileShakeEvent shake;

        lock (_sampleLock)
        {
            dirty = _dirtyChannels & active;
            _dirtyChannels = MobileSensorMask.None;
            gyro = _latestGyro;
            accel = _latestAccel;
            mag = _latestMag;
            attitude = _latestAttitude;
            baro = _latestBarometer;
            hasShake = _hasPendingShake && (active & MobileSensorMask.Accelerometer) != 0;
            shake = _pendingShake;
            _hasPendingShake = false;
        }

        if (dirty == MobileSensorMask.None && !hasShake)
        {
            return;
        }

        if ((dirty & MobileSensorMask.Gyroscope) != 0) GyroscopeChanged?.Invoke(gyro);
        if ((dirty & MobileSensorMask.Accelerometer) != 0) AccelerometerChanged?.Invoke(accel);
        if ((dirty & MobileSensorMask.Magnetometer) != 0) MagnetometerChanged?.Invoke(mag);
        if ((dirty & MobileSensorMask.Attitude) != 0) AttitudeChanged?.Invoke(attitude);
        if ((dirty & MobileSensorMask.Barometer) != 0) BarometerChanged?.Invoke(baro);
        if (hasShake) ShakeDetected?.Invoke(shake);

        bool morePending;
        lock (_sampleLock)
        {
            morePending = (_dirtyChannels & ActiveSensors) != MobileSensorMask.None || _hasPendingShake;
        }

        if (morePending && !_disposed && !IsSuspended && ActiveSensors != MobileSensorMask.None)
        {
            ScheduleUiDispatch(immediate: false);
        }
    }

    private static SensorDelay MapSensorDelay(MobileSensorSampleRate sampleRate) => sampleRate switch
    {
        MobileSensorSampleRate.Normal => SensorDelay.Normal,
        MobileSensorSampleRate.Game => SensorDelay.Game,
        _ => SensorDelay.Ui
    };

    private static long MapMinUiIntervalMs(MobileSensorSampleRate sampleRate) => sampleRate switch
    {
        MobileSensorSampleRate.Game => 16L,
        MobileSensorSampleRate.Normal => 66L,
        _ => 33L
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
        CancelPendingUiDispatch();
        UnregisterAllHardwareListeners();
        _listener?.Dispose();
        _listener = null;

        if (_sensorThread is { } thread)
        {
            try
            {
                _ = thread.QuitSafely();
            }
            catch
            {
            }
            _sensorHandler?.Dispose();
            _sensorHandler = null;
            thread.Dispose();
            _sensorThread = null;
        }

        _uiDispatchRunnable.Dispose();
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
