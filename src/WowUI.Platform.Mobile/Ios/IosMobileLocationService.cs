#if IOS
#pragma warning disable CA1422 // Compatibility across iOS 15..27 SDKs
using System.Globalization;
using CoreLocation;
using Foundation;
using WowUI.Platform.Abstractions;

namespace WowUI.Platform.Mobile.Ios;

/// <summary>
/// Live iOS <see cref="IMobileLocationService"/> backed by <see cref="CLLocationManager"/>
/// with <see cref="IMobilePermissionService"/> integration and automatic background suspension.
/// </summary>
public sealed class IosMobileLocationService : IMobileLocationService
{
    private readonly IMobilePermissionService? _permissions;
    private readonly List<PendingSingleRequest> _pendingRequests = [];
    private CLLocationManager? _manager;
    private LocationManagerDelegate? _delegate;
    private MobileLocationAccuracy _trackingAccuracy = MobileLocationAccuracy.Balanced;
    private float _trackingMinDistance = 5f;
    private bool _updatesRunning;
    private bool _disposed;

    /// <summary>Creates a live iOS geolocation service optionally wired to <paramref name="permissions"/>.</summary>
    public IosMobileLocationService(IMobilePermissionService? permissions = null)
    {
        _permissions = permissions;
    }

    /// <inheritdoc />
    public bool IsNativeRuntime => true;

    /// <inheritdoc />
    public bool IsTracking { get; private set; }

    /// <inheritdoc />
    public bool IsSuspended { get; private set; }

    /// <inheritdoc />
    public MobileGeoCoordinate? LastKnownLocation { get; private set; }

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
                    if (_disposed)
                    {
                        tcs.TrySetResult(new MobileLocationResult(false, default, granted, "Location service disposed."));
                        return;
                    }

                    if (granted is MobilePermissionStatus.Granted or MobilePermissionStatus.Limited)
                    {
                        DispatchToMain(() => RequestSingleFixOnMain(accuracy, granted, tcs, cancellationToken));
                    }
                    else
                    {
                        var msg = $"Location permission {granted}";
                        DispatchToMain(() => LocationError?.Invoke(msg));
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

        var directTcs = new TaskCompletionSource<MobileLocationResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        DispatchToMain(() => RequestSingleFixOnMain(accuracy, MobilePermissionStatus.Granted, directTcs, cancellationToken));
        return new ValueTask<MobileLocationResult>(directTcs.Task);
    }

    /// <inheritdoc />
    public bool StartTracking(MobileLocationAccuracy accuracy = MobileLocationAccuracy.Balanced, float minDistanceMeters = 5f)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        _trackingAccuracy = accuracy;
        _trackingMinDistance = MathF.Max(0f, minDistanceMeters);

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
                        DispatchToMain(SyncTrackingOnMain);
                    }
                    else if (!_disposed)
                    {
                        DispatchToMain(() => LocationError?.Invoke($"Location permission {granted}"));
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
        DispatchToMain(SyncTrackingOnMain);
        return true;
    }

    /// <inheritdoc />
    public void StopTracking()
    {
        IsTracking = false;
        DispatchToMain(SyncTrackingOnMain);
    }

    /// <inheritdoc />
    public void SetLifecycleSuspended(bool suspended)
    {
        if (_disposed || IsSuspended == suspended)
        {
            return;
        }

        IsSuspended = suspended;
        DispatchToMain(SyncTrackingOnMain);
    }

    private CLLocationManager EnsureManagerOnMain()
    {
        if (_manager is not null)
        {
            return _manager;
        }

        var mgr = new CLLocationManager();
        _delegate = new LocationManagerDelegate(this);
        mgr.WeakDelegate = _delegate;
        _manager = mgr;
        return mgr;
    }

    private void RequestSingleFixOnMain(
        MobileLocationAccuracy accuracy,
        MobilePermissionStatus permStatus,
        TaskCompletionSource<MobileLocationResult> tcs,
        CancellationToken cancellationToken)
    {
        if (_disposed)
        {
            tcs.TrySetResult(new MobileLocationResult(false, default, permStatus, "Location service disposed."));
            return;
        }

        try
        {
            var mgr = EnsureManagerOnMain();
            mgr.DesiredAccuracy = MapDesiredAccuracyMeters(accuracy);

            var pending = new PendingSingleRequest(permStatus, tcs);
            if (cancellationToken.CanBeCanceled)
            {
                pending.Ctr = cancellationToken.Register(() =>
                {
                    DispatchToMain(() =>
                    {
                        if (_pendingRequests.Remove(pending))
                        {
                            pending.Ctr.Dispose();
                            tcs.TrySetResult(new MobileLocationResult(false, default, permStatus, "Location request canceled."));
                        }
                    });
                });
            }

            _pendingRequests.Add(pending);
            mgr.RequestLocation();
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            var err = $"iOS location error: {ex.Message}";
            LocationError?.Invoke(err);
            tcs.TrySetResult(new MobileLocationResult(false, default, permStatus, err));
        }
    }

    private void SyncTrackingOnMain()
    {
        if (_disposed || !IsTracking || IsSuspended)
        {
            if (_updatesRunning && _manager is not null)
            {
                _manager.StopUpdatingLocation();
                _updatesRunning = false;
            }
            return;
        }

        var mgr = EnsureManagerOnMain();
        mgr.DesiredAccuracy = MapDesiredAccuracyMeters(_trackingAccuracy);
        mgr.DistanceFilter = _trackingMinDistance > 0f ? _trackingMinDistance : -1.0;
        if (!_updatesRunning)
        {
            mgr.StartUpdatingLocation();
            _updatesRunning = true;
        }
    }

    private void HandleLocationsUpdated(CLLocation[] locations)
    {
        if (_disposed || locations.Length == 0)
        {
            return;
        }

        var latest = ConvertLocation(locations[^1]);
        LastKnownLocation = latest;

        if (_pendingRequests.Count > 0)
        {
            var snapshot = _pendingRequests.ToArray();
            _pendingRequests.Clear();
            var summary = FormatSummary(in latest);
            for (var i = 0; i < snapshot.Length; i++)
            {
                var req = snapshot[i];
                req.Ctr.Dispose();
                req.Tcs.TrySetResult(new MobileLocationResult(true, latest, req.PermStatus, summary));
            }
        }

        if (IsTracking && !IsSuspended)
        {
            LocationChanged?.Invoke(latest);
        }
    }

    private void HandleLocationFailed(NSError error)
    {
        if (_disposed)
        {
            return;
        }

        var msg = error.LocalizedDescription ?? "iOS CoreLocation error.";
        if (_pendingRequests.Count > 0)
        {
            var snapshot = _pendingRequests.ToArray();
            _pendingRequests.Clear();
            for (var i = 0; i < snapshot.Length; i++)
            {
                var req = snapshot[i];
                req.Ctr.Dispose();
                req.Tcs.TrySetResult(new MobileLocationResult(false, default, req.PermStatus, msg));
            }
        }

        LocationError?.Invoke(msg);
    }

    private static MobileGeoCoordinate ConvertLocation(CLLocation loc)
    {
        var coord = loc.Coordinate;
        var alt = loc.VerticalAccuracy >= 0.0 ? (double?)loc.Altitude : null;
        var acc = loc.HorizontalAccuracy >= 0.0 ? (float)loc.HorizontalAccuracy : 0f;
        var speed = loc.Speed >= 0.0 ? (float?)loc.Speed : null;
        var course = loc.Course >= 0.0 ? (float?)loc.Course : null;
        var tsMs = loc.Timestamp is { } nsDate
            ? (long)Math.Round((nsDate.SecondsSince1970 * 1000.0))
            : DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        var isSimulated = OperatingSystem.IsIOSVersionAtLeast(15)
            && loc.SourceInformation is { IsSimulatedBySoftware: true };

        return new MobileGeoCoordinate(
            coord.Latitude,
            coord.Longitude,
            alt,
            acc,
            speed,
            course,
            tsMs,
            isSimulated);
    }

    // Standard CoreLocation accuracy constants (kCLLocationAccuracyBestForNavigation=-2, Best=-1, NearestTenMeters=10, HundredMeters=100)
    private static double MapDesiredAccuracyMeters(MobileLocationAccuracy accuracy) => accuracy switch
    {
        MobileLocationAccuracy.Navigation => -2.0,
        MobileLocationAccuracy.Best => -1.0,
        MobileLocationAccuracy.Balanced => 10.0,
        _ => 100.0
    };

    private static string FormatSummary(in MobileGeoCoordinate c)
        => string.Create(CultureInfo.InvariantCulture, $"{c.Latitude:F5}, {c.Longitude:F5} (±{c.HorizontalAccuracyMeters:F1}m)");

    private static void DispatchToMain(Action action)
    {
        if (NSThread.IsMain)
        {
            action();
        }
        else
        {
            NSRunLoop.Main.BeginInvokeOnMainThread(action);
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
        IsTracking = false;
        DispatchToMain(() =>
        {
            for (var i = 0; i < _pendingRequests.Count; i++)
            {
                _pendingRequests[i].Ctr.Dispose();
                _pendingRequests[i].Tcs.TrySetCanceled();
            }
            _pendingRequests.Clear();

            if (_manager is not null)
            {
                if (_updatesRunning)
                {
                    _manager.StopUpdatingLocation();
                    _updatesRunning = false;
                }
                _manager.WeakDelegate = null;
                _manager.Dispose();
                _manager = null;
            }
            _delegate?.Dispose();
            _delegate = null;
        });
    }

    private sealed class PendingSingleRequest(
        MobilePermissionStatus permStatus,
        TaskCompletionSource<MobileLocationResult> tcs)
    {
        public MobilePermissionStatus PermStatus { get; } = permStatus;
        public TaskCompletionSource<MobileLocationResult> Tcs { get; } = tcs;
        public CancellationTokenRegistration Ctr;
    }

    private sealed class LocationManagerDelegate(IosMobileLocationService owner) : CLLocationManagerDelegate
    {
        public override void LocationsUpdated(CLLocationManager manager, CLLocation[] locations)
            => owner.HandleLocationsUpdated(locations);

        public override void Failed(CLLocationManager manager, NSError error)
            => owner.HandleLocationFailed(error);
    }
}
#pragma warning restore CA1422
#endif
