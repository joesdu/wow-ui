#if ANDROID
#pragma warning disable CA1422 // Compatibility across Android API 24..37 SDKs
using System.Globalization;
using Android.Content;
using Android.Locations;
using Android.OS;
using Android.Runtime;
using Java.Util.Concurrent;
using Java.Util.Functions;
using WowUI.Platform.Abstractions;

namespace WowUI.Platform.Mobile.Android;

/// <summary>
/// Live Android <see cref="IMobileLocationService"/> backed by <see cref="LocationManager"/>
/// (GNSS/GPS, Fused API 31+, and Network providers) with automatic runtime permission integration
/// and background lifecycle suspension.
/// </summary>
public sealed class AndroidMobileLocationService : IMobileLocationService
{
    private readonly LocationManager? _locationManager;
    private readonly IMobilePermissionService? _permissions;
    private TrackingLocationListener? _trackingListener;
    private MobileLocationAccuracy _trackingAccuracy = MobileLocationAccuracy.Balanced;
    private float _trackingMinDistanceMeters = 5f;
    private bool _listenerRegistered;
    private bool _disposed;

    /// <summary>Creates a live Android location service bound to <paramref name="context"/> and optional <paramref name="permissions"/>.</summary>
    public AndroidMobileLocationService(Context context, IMobilePermissionService? permissions = null)
    {
        ArgumentNullException.ThrowIfNull(context);
        _locationManager = context.GetSystemService(Context.LocationService) as LocationManager;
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

        if (_locationManager is null)
        {
            return ValueTask.FromResult(new MobileLocationResult(
                false,
                default,
                MobilePermissionStatus.Unsupported,
                "Android LocationManager unavailable."));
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
                        AcquireSingleLocationCore(accuracy, granted, tcs, cancellationToken);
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

        var directTcs = new TaskCompletionSource<MobileLocationResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        AcquireSingleLocationCore(accuracy, MobilePermissionStatus.Granted, directTcs, cancellationToken);
        return new ValueTask<MobileLocationResult>(directTcs.Task);
    }

    /// <inheritdoc />
    public bool StartTracking(MobileLocationAccuracy accuracy = MobileLocationAccuracy.Balanced, float minDistanceMeters = 5f)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_locationManager is null)
        {
            LocationError?.Invoke("Android LocationManager unavailable.");
            return false;
        }

        _trackingAccuracy = accuracy;
        _trackingMinDistanceMeters = MathF.Max(0f, minDistanceMeters);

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
                        SyncTrackingListener();
                    }
                    else if (!_disposed)
                    {
                        LocationError?.Invoke($"Location permission {granted}");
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
        SyncTrackingListener();
        return true;
    }

    /// <inheritdoc />
    public void StopTracking()
    {
        IsTracking = false;
        UnregisterTrackingListener();
    }

    /// <inheritdoc />
    public void SetLifecycleSuspended(bool suspended)
    {
        if (_disposed || IsSuspended == suspended)
        {
            return;
        }

        IsSuspended = suspended;
        SyncTrackingListener();
    }

    private void AcquireSingleLocationCore(
        MobileLocationAccuracy accuracy,
        MobilePermissionStatus permStatus,
        TaskCompletionSource<MobileLocationResult> tcs,
        CancellationToken cancellationToken)
    {
        if (_locationManager is null)
        {
            tcs.TrySetResult(new MobileLocationResult(false, default, permStatus, "LocationManager unavailable."));
            return;
        }

        try
        {
            var provider = SelectBestEnabledProvider(_locationManager, accuracy);
            if (provider is null)
            {
                if (TryReadBestLastKnown(_locationManager, out var cached))
                {
                    PublishFix(in cached);
                    tcs.TrySetResult(new MobileLocationResult(true, cached, permStatus, FormatSummary(in cached)));
                    return;
                }

                const string disabledMsg = "All location providers (GPS/Network) are disabled.";
                LocationError?.Invoke(disabledMsg);
                tcs.TrySetResult(new MobileLocationResult(false, default, permStatus, disabledMsg));
                return;
            }

            if (OperatingSystem.IsAndroidVersionAtLeast(30))
            {
                var signal = new CancellationSignal();
                CancellationTokenRegistration ctr = default;
                if (cancellationToken.CanBeCanceled)
                {
                    ctr = cancellationToken.Register(() =>
                    {
                        try
                        {
                            signal.Cancel();
                        }
                        catch (Exception ex) when (ex is not OutOfMemoryException)
                        {
                        }
                    });
                }

                var consumer = new SingleLocationConsumer(this, permStatus, tcs, ctr);
                _locationManager.GetCurrentLocation(provider, signal, new MainLooperExecutor(), consumer);
                return;
            }

            if (TryReadBestLastKnown(_locationManager, out var fallbackFix))
            {
                PublishFix(in fallbackFix);
                tcs.TrySetResult(new MobileLocationResult(true, fallbackFix, permStatus, FormatSummary(in fallbackFix)));
                return;
            }

            var oneShot = new OneShotLegacyListener(this, _locationManager, permStatus, tcs);
            _locationManager.RequestSingleUpdate(provider, oneShot, Looper.MainLooper);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            var err = $"Location error: {ex.Message}";
            LocationError?.Invoke(err);
            tcs.TrySetResult(new MobileLocationResult(false, default, permStatus, err));
        }
    }

    private void SyncTrackingListener()
    {
        if (_locationManager is null)
        {
            return;
        }

        if (!IsTracking || IsSuspended)
        {
            UnregisterTrackingListener();
            return;
        }

        if (_listenerRegistered)
        {
            return;
        }

        var provider = SelectBestEnabledProvider(_locationManager, _trackingAccuracy);
        if (provider is null)
        {
            LocationError?.Invoke("No enabled Android location provider.");
            return;
        }

        try
        {
            _trackingListener ??= new TrackingLocationListener(this);
            var minTimeMs = _trackingAccuracy switch
            {
                MobileLocationAccuracy.Navigation => 500L,
                MobileLocationAccuracy.Best => 1000L,
                MobileLocationAccuracy.Balanced => 2500L,
                _ => 5000L
            };

            _locationManager.RequestLocationUpdates(
                provider,
                minTimeMs,
                _trackingMinDistanceMeters,
                _trackingListener,
                Looper.MainLooper);
            _listenerRegistered = true;

            if (TryReadBestLastKnown(_locationManager, out var seed))
            {
                PublishFix(in seed);
            }
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            LocationError?.Invoke($"Tracking error: {ex.Message}");
        }
    }

    private void UnregisterTrackingListener()
    {
        if (!_listenerRegistered || _locationManager is null || _trackingListener is null)
        {
            _listenerRegistered = false;
            return;
        }

        try
        {
            _locationManager.RemoveUpdates(_trackingListener);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
        }

        _listenerRegistered = false;
    }

    private void PublishFix(in MobileGeoCoordinate fix)
    {
        LastKnownLocation = fix;
        LocationChanged?.Invoke(fix);
    }

    private static string? SelectBestEnabledProvider(LocationManager lm, MobileLocationAccuracy accuracy)
    {
        if (OperatingSystem.IsAndroidVersionAtLeast(31)
            && accuracy is MobileLocationAccuracy.Balanced or MobileLocationAccuracy.Best
            && IsProviderSafeEnabled(lm, LocationManager.FusedProvider))
        {
            return LocationManager.FusedProvider;
        }

        if (accuracy is MobileLocationAccuracy.Best or MobileLocationAccuracy.Navigation
            && IsProviderSafeEnabled(lm, LocationManager.GpsProvider))
        {
            return LocationManager.GpsProvider;
        }

        if (IsProviderSafeEnabled(lm, LocationManager.NetworkProvider))
        {
            return LocationManager.NetworkProvider;
        }

        if (IsProviderSafeEnabled(lm, LocationManager.GpsProvider))
        {
            return LocationManager.GpsProvider;
        }

        return IsProviderSafeEnabled(lm, LocationManager.PassiveProvider) ? LocationManager.PassiveProvider : null;
    }

    private static bool IsProviderSafeEnabled(LocationManager lm, string? provider)
    {
        if (string.IsNullOrEmpty(provider))
        {
            return false;
        }

        try
        {
            return lm.IsProviderEnabled(provider);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            return false;
        }
    }

    private static bool TryReadBestLastKnown(LocationManager lm, out MobileGeoCoordinate fix)
    {
        Location? best = null;
        string[] candidates = OperatingSystem.IsAndroidVersionAtLeast(31)
            ? [LocationManager.FusedProvider, LocationManager.GpsProvider, LocationManager.NetworkProvider]
            : [LocationManager.GpsProvider, LocationManager.NetworkProvider];

        foreach (var provider in candidates)
        {
            try
            {
                var loc = lm.GetLastKnownLocation(provider);
                if (loc is not null && (best is null || loc.Time > best.Time))
                {
                    best = loc;
                }
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
            }
        }

        if (best is not null)
        {
            fix = ConvertLocation(best);
            return true;
        }

        fix = default;
        return false;
    }

    private static MobileGeoCoordinate ConvertLocation(Location loc)
    {
        var isMock = OperatingSystem.IsAndroidVersionAtLeast(31)
            ? loc.Mock
            : loc.IsFromMockProvider;

        return new MobileGeoCoordinate(
            Latitude: loc.Latitude,
            Longitude: loc.Longitude,
            AltitudeMeters: loc.HasAltitude ? loc.Altitude : null,
            HorizontalAccuracyMeters: loc.HasAccuracy ? loc.Accuracy : 0f,
            SpeedMetersPerSecond: loc.HasSpeed ? loc.Speed : null,
            BearingDegrees: loc.HasBearing ? loc.Bearing : null,
            TimestampMillis: loc.Time > 0L ? loc.Time : DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
            IsMock: isMock);
    }

    private static string FormatSummary(in MobileGeoCoordinate c)
        => string.Create(CultureInfo.InvariantCulture, $"{c.Latitude:F5}, {c.Longitude:F5} (±{c.HorizontalAccuracyMeters:F1}m)");

    /// <inheritdoc />
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        StopTracking();
        _trackingListener?.Dispose();
        _trackingListener = null;
    }

    [System.Runtime.Versioning.SupportedOSPlatform("android30.0")]
    private sealed class SingleLocationConsumer(
        AndroidMobileLocationService owner,
        MobilePermissionStatus permStatus,
        TaskCompletionSource<MobileLocationResult> tcs,
        CancellationTokenRegistration ctr)
        : global::Java.Lang.Object, IConsumer
    {
        public void Accept(global::Java.Lang.Object? t)
        {
            ctr.Dispose();
            if (t is Location loc)
            {
                var fix = ConvertLocation(loc);
                owner.PublishFix(in fix);
                tcs.TrySetResult(new MobileLocationResult(true, fix, permStatus, FormatSummary(in fix)));
                return;
            }

            if (owner._locationManager is { } lm && TryReadBestLastKnown(lm, out var cached))
            {
                owner.PublishFix(in cached);
                tcs.TrySetResult(new MobileLocationResult(true, cached, permStatus, FormatSummary(in cached)));
                return;
            }

            tcs.TrySetResult(new MobileLocationResult(false, default, permStatus, "Unable to acquire current GNSS/Network fix."));
        }
    }

    private sealed class OneShotLegacyListener(
        AndroidMobileLocationService owner,
        LocationManager lm,
        MobilePermissionStatus permStatus,
        TaskCompletionSource<MobileLocationResult> tcs)
        : global::Java.Lang.Object, ILocationListener
    {
        public void OnLocationChanged(Location location)
        {
            try
            {
                lm.RemoveUpdates(this);
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
            }

            var fix = ConvertLocation(location);
            owner.PublishFix(in fix);
            tcs.TrySetResult(new MobileLocationResult(true, fix, permStatus, FormatSummary(in fix)));
        }

        public void OnProviderDisabled(string provider)
        {
        }

        public void OnProviderEnabled(string provider)
        {
        }

        public void OnStatusChanged(string? provider, [GeneratedEnum] Availability status, Bundle? extras)
        {
        }
    }

    private sealed class TrackingLocationListener(AndroidMobileLocationService owner)
        : global::Java.Lang.Object, ILocationListener
    {
        public void OnLocationChanged(Location location)
        {
            if (!owner._disposed && owner.IsTracking && !owner.IsSuspended)
            {
                var fix = ConvertLocation(location);
                owner.PublishFix(in fix);
            }
        }

        public void OnProviderDisabled(string provider)
        {
            owner.LocationError?.Invoke($"Provider disabled: {provider}");
        }

        public void OnProviderEnabled(string provider)
        {
        }

        public void OnStatusChanged(string? provider, [GeneratedEnum] Availability status, Bundle? extras)
        {
        }
    }

    private sealed class MainLooperExecutor : global::Java.Lang.Object, IExecutor
    {
        private readonly Handler _handler = new(Looper.MainLooper!);

        public void Execute(global::Java.Lang.IRunnable? command)
        {
            if (command is not null)
            {
                _ = _handler.Post(command);
            }
        }
    }
}
#pragma warning restore CA1422
#endif
