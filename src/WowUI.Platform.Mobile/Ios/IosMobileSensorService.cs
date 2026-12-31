#if IOS
#pragma warning disable CA1422 // Compatibility across iOS 15..27 SDKs
using CoreMotion;
using Foundation;
using WowUI.Platform.Abstractions;

namespace WowUI.Platform.Mobile.Ios;

/// <summary>
/// Live iOS <see cref="IMobileSensorService"/> backed by <see cref="CMMotionManager"/> and <see cref="CMAltimeter"/>
/// sampling on a dedicated serial background <see cref="NSOperationQueue"/> with VSync-coalesced main-thread delivery
/// and automatic background lifecycle suspension.
/// </summary>
public sealed class IosMobileSensorService : IMobileSensorService
{
    private readonly CMMotionManager _motion = new();
    private readonly CMAltimeter? _altimeter;
    private readonly NSOperationQueue _sensorQueue = new()
    {
        Name = "dev.wowui.sensors",
        MaxConcurrentOperationCount = 1
    };
    private readonly Lock _sampleLock = new();

    private MobileSensorMask _runningMask;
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

    /// <summary>Creates a live iOS motion and barometer sensor service.</summary>
    public IosMobileSensorService()
    {
        var supported = MobileSensorMask.None;
        if (_motion.GyroAvailable) supported |= MobileSensorMask.Gyroscope;
        if (_motion.AccelerometerAvailable) supported |= MobileSensorMask.Accelerometer;
        if (_motion.MagnetometerAvailable) supported |= MobileSensorMask.Magnetometer;
        if (_motion.DeviceMotionAvailable) supported |= MobileSensorMask.Attitude;
        if (CMAltimeter.IsRelativeAltitudeAvailable)
        {
            _altimeter = new CMAltimeter();
            supported |= MobileSensorMask.Barometer;
        }

        SupportedSensors = supported;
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
            if (rateChanged && _runningMask != MobileSensorMask.None)
            {
                StopAllHardwareUpdates();
            }
            SyncHardwareUpdates();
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

        SyncHardwareUpdates();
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
            lock (_sampleLock)
            {
                _dirtyChannels = MobileSensorMask.None;
                _hasPendingShake = false;
            }
            StopAllHardwareUpdates();
        }
        else
        {
            SyncHardwareUpdates();
        }
    }

    private void SyncHardwareUpdates()
    {
        var desired = IsSuspended ? MobileSensorMask.None : ActiveSensors;
        var intervalSec = MapIntervalSeconds(SampleRate);
        var queue = _sensorQueue;

        // Gyroscope (rad/s)
        if ((desired & MobileSensorMask.Gyroscope) != 0)
        {
            _motion.GyroUpdateInterval = intervalSec;
            if ((_runningMask & MobileSensorMask.Gyroscope) == 0)
            {
                _motion.StartGyroUpdates(queue, OnGyroData);
                _runningMask |= MobileSensorMask.Gyroscope;
            }
        }
        else if ((_runningMask & MobileSensorMask.Gyroscope) != 0)
        {
            _motion.StopGyroUpdates();
            _runningMask &= ~MobileSensorMask.Gyroscope;
        }

        // Accelerometer (CoreMotion reports in G-units -> convert to SI m/s^2)
        if ((desired & MobileSensorMask.Accelerometer) != 0)
        {
            _motion.AccelerometerUpdateInterval = intervalSec;
            if ((_runningMask & MobileSensorMask.Accelerometer) == 0)
            {
                _motion.StartAccelerometerUpdates(queue, OnAccelerometerData);
                _runningMask |= MobileSensorMask.Accelerometer;
            }
        }
        else if ((_runningMask & MobileSensorMask.Accelerometer) != 0)
        {
            _motion.StopAccelerometerUpdates();
            _runningMask &= ~MobileSensorMask.Accelerometer;
        }

        // Magnetometer (uT)
        if ((desired & MobileSensorMask.Magnetometer) != 0)
        {
            _motion.MagnetometerUpdateInterval = intervalSec;
            if ((_runningMask & MobileSensorMask.Magnetometer) == 0)
            {
                _motion.StartMagnetometerUpdates(queue, OnMagnetometerData);
                _runningMask |= MobileSensorMask.Magnetometer;
            }
        }
        else if ((_runningMask & MobileSensorMask.Magnetometer) != 0)
        {
            _motion.StopMagnetometerUpdates();
            _runningMask &= ~MobileSensorMask.Magnetometer;
        }

        // Fused DeviceMotion Attitude + Magnetic Heading
        if ((desired & MobileSensorMask.Attitude) != 0)
        {
            _motion.DeviceMotionUpdateInterval = intervalSec;
            if ((_runningMask & MobileSensorMask.Attitude) == 0)
            {
                var refFrame = (CMMotionManager.AvailableAttitudeReferenceFrames & CMAttitudeReferenceFrame.XMagneticNorthZVertical) != 0
                    ? CMAttitudeReferenceFrame.XMagneticNorthZVertical
                    : CMAttitudeReferenceFrame.XArbitraryZVertical;
                _motion.StartDeviceMotionUpdates(refFrame, queue, OnDeviceMotionData);
                _runningMask |= MobileSensorMask.Attitude;
            }
        }
        else if ((_runningMask & MobileSensorMask.Attitude) != 0)
        {
            _motion.StopDeviceMotionUpdates();
            _runningMask &= ~MobileSensorMask.Attitude;
        }

        // Barometer / Relative Altimeter (CoreMotion reports pressure in kPa -> x10 for hPa)
        if ((desired & MobileSensorMask.Barometer) != 0 && _altimeter is not null)
        {
            if ((_runningMask & MobileSensorMask.Barometer) == 0)
            {
                _altimeter.StartRelativeAltitudeUpdates(queue, OnAltitudeData);
                _runningMask |= MobileSensorMask.Barometer;
            }
        }
        else if ((_runningMask & MobileSensorMask.Barometer) != 0 && _altimeter is not null)
        {
            _altimeter.StopRelativeAltitudeUpdates();
            _runningMask &= ~MobileSensorMask.Barometer;
        }
    }

    private void StopAllHardwareUpdates()
    {
        if ((_runningMask & MobileSensorMask.Gyroscope) != 0) _motion.StopGyroUpdates();
        if ((_runningMask & MobileSensorMask.Accelerometer) != 0) _motion.StopAccelerometerUpdates();
        if ((_runningMask & MobileSensorMask.Magnetometer) != 0) _motion.StopMagnetometerUpdates();
        if ((_runningMask & MobileSensorMask.Attitude) != 0) _motion.StopDeviceMotionUpdates();
        if ((_runningMask & MobileSensorMask.Barometer) != 0) _altimeter?.StopRelativeAltitudeUpdates();
        _runningMask = MobileSensorMask.None;
        _sensorQueue.CancelAllOperations();
    }

    private void OnGyroData(CMGyroData? data, NSError? error)
    {
        if (_disposed || IsSuspended || error is not null || data is null || (ActiveSensors & MobileSensorMask.Gyroscope) == 0)
        {
            return;
        }

        var r = data.RotationRate;
        var sample = new MobileVector3Sample((float)r.x, (float)r.y, (float)r.z, NowMillis());
        lock (_sampleLock)
        {
            _latestGyro = sample;
            _dirtyChannels |= MobileSensorMask.Gyroscope;
        }
        ScheduleUiDispatch(urgentShake: false);
    }

    private void OnAccelerometerData(CMAccelerometerData? data, NSError? error)
    {
        if (_disposed || IsSuspended || error is not null || data is null || (ActiveSensors & MobileSensorMask.Accelerometer) == 0)
        {
            return;
        }

        const float g = MobileShakeDetector.StandardGravityMetersPerSecSq;
        var a = data.Acceleration;
        var sample = new MobileVector3Sample((float)a.X * g, (float)a.Y * g, (float)a.Z * g, NowMillis());
        var urgent = false;
        lock (_sampleLock)
        {
            _latestAccel = sample;
            _dirtyChannels |= MobileSensorMask.Accelerometer;
            if (_shakeDetector.TryDetect(in sample, out var shake))
            {
                _pendingShake = shake;
                _hasPendingShake = true;
                urgent = true;
            }
        }
        ScheduleUiDispatch(urgentShake: urgent);
    }

    private void OnMagnetometerData(CMMagnetometerData? data, NSError? error)
    {
        if (_disposed || IsSuspended || error is not null || data is null || (ActiveSensors & MobileSensorMask.Magnetometer) == 0)
        {
            return;
        }

        var m = data.MagneticField;
        var sample = new MobileVector3Sample((float)m.X, (float)m.Y, (float)m.Z, NowMillis());
        lock (_sampleLock)
        {
            _latestMag = sample;
            _dirtyChannels |= MobileSensorMask.Magnetometer;
        }
        ScheduleUiDispatch(urgentShake: false);
    }

    private void OnDeviceMotionData(CMDeviceMotion? motion, NSError? error)
    {
        if (_disposed || IsSuspended || error is not null || motion?.Attitude is not { } att || (ActiveSensors & MobileSensorMask.Attitude) == 0)
        {
            return;
        }

        var q = att.Quaternion;
        float? heading = motion.Heading >= 0.0 ? (float)motion.Heading : null;
        var sample = MobileAttitudeSample.FromQuaternion((float)q.x, (float)q.y, (float)q.z, (float)q.w, heading, NowMillis());
        lock (_sampleLock)
        {
            _latestAttitude = sample;
            _dirtyChannels |= MobileSensorMask.Attitude;
        }
        ScheduleUiDispatch(urgentShake: false);
    }

    private void OnAltitudeData(CMAltitudeData? data, NSError? error)
    {
        if (_disposed || IsSuspended || error is not null || data is null || (ActiveSensors & MobileSensorMask.Barometer) == 0)
        {
            return;
        }

        var hpa = data.Pressure.FloatValue * 10f;
        var relAlt = data.RelativeAltitude.FloatValue;
        lock (_sampleLock)
        {
            _baselinePressureHpa ??= hpa;
            _latestBarometer = new MobileBarometerSample(hpa, relAlt, NowMillis());
            _dirtyChannels |= MobileSensorMask.Barometer;
        }
        ScheduleUiDispatch(urgentShake: false);
    }

    private void ScheduleUiDispatch(bool urgentShake)
    {
        if (_disposed || IsSuspended)
        {
            return;
        }

        if (!urgentShake)
        {
            var minIntervalMs = MapMinUiIntervalMs(SampleRate);
            var lastMs = Volatile.Read(ref _lastUiDispatchTickMs);
            if (lastMs > 0 && Environment.TickCount64 - lastMs < minIntervalMs)
            {
                return;
            }
        }

        if (Interlocked.CompareExchange(ref _uiDispatchScheduled, 1, 0) != 0)
        {
            return;
        }

        NSRunLoop.Main.BeginInvokeOnMainThread(DispatchCoalescedSamplesOnMainThread);
    }

    private void DispatchCoalescedSamplesOnMainThread()
    {
        Interlocked.Exchange(ref _uiDispatchScheduled, 0);
        Volatile.Write(ref _lastUiDispatchTickMs, Environment.TickCount64);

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
    }

    private static double MapIntervalSeconds(MobileSensorSampleRate rate) => rate switch
    {
        MobileSensorSampleRate.Normal => 1.0 / 20.0,
        MobileSensorSampleRate.Game => 1.0 / 120.0,
        _ => 1.0 / 60.0
    };

    private static long MapMinUiIntervalMs(MobileSensorSampleRate rate) => rate switch
    {
        MobileSensorSampleRate.Game => 16L,
        MobileSensorSampleRate.Normal => 66L,
        _ => 33L
    };

    private static long NowMillis() => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();

    /// <inheritdoc />
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        ActiveSensors = MobileSensorMask.None;
        StopAllHardwareUpdates();
        _sensorQueue.Dispose();
        _altimeter?.Dispose();
        _motion.Dispose();
    }
}
#pragma warning restore CA1422
#endif
