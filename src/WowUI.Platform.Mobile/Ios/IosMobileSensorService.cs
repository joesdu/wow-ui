#if IOS
#pragma warning disable CA1422 // Compatibility across iOS 15..27 SDKs
using CoreMotion;
using Foundation;
using WowUI.Platform.Abstractions;

namespace WowUI.Platform.Mobile.Ios;

/// <summary>
/// Live iOS <see cref="IMobileSensorService"/> backed by <see cref="CMMotionManager"/> and <see cref="CMAltimeter"/>
/// delivering readings on <see cref="NSOperationQueue.MainQueue"/> with automatic background lifecycle suspension.
/// </summary>
public sealed class IosMobileSensorService : IMobileSensorService
{
    private readonly CMMotionManager _motion = new();
    private readonly CMAltimeter? _altimeter;
    private MobileSensorMask _runningMask;
    private MobileShakeDetector _shakeDetector;
    private float? _baselinePressureHpa;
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
        if ((ActiveSensors & MobileSensorMask.Accelerometer) == 0)
        {
            _shakeDetector.Reset();
        }
        if ((ActiveSensors & MobileSensorMask.Barometer) == 0)
        {
            _baselinePressureHpa = null;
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
        var queue = NSOperationQueue.MainQueue;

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
    }

    private void OnGyroData(CMGyroData? data, NSError? error)
    {
        if (_disposed || IsSuspended || error is not null || data is null || (ActiveSensors & MobileSensorMask.Gyroscope) == 0)
        {
            return;
        }

        var r = data.RotationRate;
        var sample = new MobileVector3Sample((float)r.x, (float)r.y, (float)r.z, NowMillis());
        LatestGyroscope = sample;
        GyroscopeChanged?.Invoke(sample);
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
        LatestAccelerometer = sample;
        AccelerometerChanged?.Invoke(sample);
        if (_shakeDetector.TryDetect(in sample, out var shake))
        {
            ShakeDetected?.Invoke(shake);
        }
    }

    private void OnMagnetometerData(CMMagnetometerData? data, NSError? error)
    {
        if (_disposed || IsSuspended || error is not null || data is null || (ActiveSensors & MobileSensorMask.Magnetometer) == 0)
        {
            return;
        }

        var m = data.MagneticField;
        var sample = new MobileVector3Sample((float)m.X, (float)m.Y, (float)m.Z, NowMillis());
        LatestMagnetometer = sample;
        MagnetometerChanged?.Invoke(sample);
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
        LatestAttitude = sample;
        AttitudeChanged?.Invoke(sample);
    }

    private void OnAltitudeData(CMAltitudeData? data, NSError? error)
    {
        if (_disposed || IsSuspended || error is not null || data is null || (ActiveSensors & MobileSensorMask.Barometer) == 0)
        {
            return;
        }

        var hpa = data.Pressure.FloatValue * 10f;
        var relAlt = data.RelativeAltitude.FloatValue;
        _baselinePressureHpa ??= hpa;
        var sample = new MobileBarometerSample(hpa, relAlt, NowMillis());
        LatestBarometer = sample;
        BarometerChanged?.Invoke(sample);
    }

    private static double MapIntervalSeconds(MobileSensorSampleRate rate) => rate switch
    {
        MobileSensorSampleRate.Normal => 1.0 / 20.0,
        MobileSensorSampleRate.Game => 1.0 / 120.0,
        _ => 1.0 / 60.0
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
        _altimeter?.Dispose();
        _motion.Dispose();
    }
}
#pragma warning restore CA1422
#endif
