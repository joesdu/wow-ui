#if IOS
using AVFoundation;
using CoreLocation;
using Foundation;
using Photos;
using UIKit;
using UserNotifications;
using WowUI.Platform.Abstractions;

namespace WowUI.Platform.Mobile.Ios;

/// <summary>
/// Live iOS implementation of <see cref="IMobilePermissionService"/> backed by native Apple frameworks:
/// <see cref="UNUserNotificationCenter"/>, <see cref="AVCaptureDevice"/>, <see cref="PHPhotoLibrary"/> (including iOS 14+ <see cref="PHAuthorizationStatus.Limited"/>),
/// <see cref="CLLocationManager"/>, and <see cref="UIApplication.OpenSettingsUrlString"/>.
/// </summary>
public sealed class IosMobilePermissionService : IMobilePermissionService, IDisposable
{
    private readonly List<Action<MobilePermissionKind, MobilePermissionStatus>> _pendingLocationCallbacks = [];
    private CLLocationManager? _locationManager;
    private LocationAuthDelegate? _locationDelegate;
    private int _cachedNotificationStatus = (int)MobilePermissionStatus.NotRequested;
    private bool _disposed;

    /// <summary>Creates a live iOS permission service and primes the cached notification authorization status.</summary>
    public IosMobilePermissionService()
    {
        RefreshNotificationStatus();
    }

    /// <inheritdoc />
    public bool IsNativeRuntime => true;

    /// <inheritdoc />
    public string RuntimeLabel => $"iOS {UIDevice.CurrentDevice.SystemVersion}";

    /// <summary>Asynchronously refreshes the cached <see cref="MobilePermissionKind.Notifications"/> status without blocking the main thread.</summary>
    public void RefreshNotificationStatus()
    {
        if (_disposed)
        {
            return;
        }

        UNUserNotificationCenter.Current.GetNotificationSettings(settings =>
        {
            if (!_disposed && settings is not null)
            {
                Volatile.Write(ref _cachedNotificationStatus, (int)MapNotificationStatus(settings.AuthorizationStatus));
            }
        });
    }

    /// <inheritdoc />
    public MobilePermissionStatus CheckStatus(MobilePermissionKind permission)
    {
        if (_disposed)
        {
            return MobilePermissionStatus.Unsupported;
        }

        switch (permission)
        {
            case MobilePermissionKind.Network:
                return MobilePermissionStatus.Granted;

            case MobilePermissionKind.Notifications:
                RefreshNotificationStatus();
                return (MobilePermissionStatus)Volatile.Read(ref _cachedNotificationStatus);

            case MobilePermissionKind.Camera:
                return MapAvStatus(AVCaptureDevice.GetAuthorizationStatus(AVAuthorizationMediaType.Video));

            case MobilePermissionKind.MediaFiles:
                return MapPhotoStatus(PHPhotoLibrary.GetAuthorizationStatus(PHAccessLevel.ReadWrite));

            case MobilePermissionKind.Location:
                return CheckLocationStatus();

            default:
                return MobilePermissionStatus.Unsupported;
        }
    }

    /// <inheritdoc />
    public void RequestPermission(MobilePermissionKind permission, Action<MobilePermissionKind, MobilePermissionStatus> onCompleted)
    {
        ArgumentNullException.ThrowIfNull(onCompleted);
        if (_disposed)
        {
            DispatchToMain(() => onCompleted(permission, MobilePermissionStatus.Unsupported));
            return;
        }

        switch (permission)
        {
            case MobilePermissionKind.Network:
                DispatchToMain(() => onCompleted(permission, MobilePermissionStatus.Granted));
                return;

            case MobilePermissionKind.Notifications:
                RequestNotificationPermission(onCompleted);
                return;

            case MobilePermissionKind.Camera:
                RequestCameraPermission(onCompleted);
                return;

            case MobilePermissionKind.MediaFiles:
                RequestMediaPermission(onCompleted);
                return;

            case MobilePermissionKind.Location:
                RequestLocationPermission(onCompleted);
                return;

            default:
                DispatchToMain(() => onCompleted(permission, MobilePermissionStatus.Unsupported));
                return;
        }
    }

    /// <inheritdoc />
    public bool OpenAppSettings()
    {
        if (_disposed)
        {
            return false;
        }

        try
        {
            if (NSThread.IsMain)
            {
                return OpenAppSettingsOnMainThread();
            }

            NSRunLoop.Main.BeginInvokeOnMainThread(() => _ = OpenAppSettingsOnMainThread());
            return true;
        }
        catch
        {
            return false;
        }
    }

    private void RequestNotificationPermission(Action<MobilePermissionKind, MobilePermissionStatus> onCompleted)
    {
        UNUserNotificationCenter.Current.GetNotificationSettings(settings =>
        {
            if (_disposed)
            {
                return;
            }

            var current = settings is not null
                ? MapNotificationStatus(settings.AuthorizationStatus)
                : MobilePermissionStatus.NotRequested;
            Volatile.Write(ref _cachedNotificationStatus, (int)current);

            if (current == MobilePermissionStatus.Granted)
            {
                DispatchToMain(() => onCompleted(MobilePermissionKind.Notifications, current));
                return;
            }

            if (current == MobilePermissionStatus.PermanentlyDenied)
            {
                _ = OpenAppSettings();
                DispatchToMain(() => onCompleted(MobilePermissionKind.Notifications, current));
                return;
            }

            var options = UNAuthorizationOptions.Alert | UNAuthorizationOptions.Badge | UNAuthorizationOptions.Sound;
            UNUserNotificationCenter.Current.RequestAuthorization(options, (granted, _) =>
            {
                var next = granted ? MobilePermissionStatus.Granted : MobilePermissionStatus.PermanentlyDenied;
                Volatile.Write(ref _cachedNotificationStatus, (int)next);
                DispatchToMain(() => onCompleted(MobilePermissionKind.Notifications, next));
            });
        });
    }

    private void RequestCameraPermission(Action<MobilePermissionKind, MobilePermissionStatus> onCompleted)
    {
        var current = MapAvStatus(AVCaptureDevice.GetAuthorizationStatus(AVAuthorizationMediaType.Video));
        if (current == MobilePermissionStatus.Granted)
        {
            DispatchToMain(() => onCompleted(MobilePermissionKind.Camera, current));
            return;
        }

        if (current == MobilePermissionStatus.PermanentlyDenied)
        {
            _ = OpenAppSettings();
            DispatchToMain(() => onCompleted(MobilePermissionKind.Camera, current));
            return;
        }

        AVCaptureDevice.RequestAccessForMediaType(AVAuthorizationMediaType.Video, granted =>
        {
            var status = granted ? MobilePermissionStatus.Granted : MobilePermissionStatus.PermanentlyDenied;
            DispatchToMain(() => onCompleted(MobilePermissionKind.Camera, status));
        });
    }

    private void RequestMediaPermission(Action<MobilePermissionKind, MobilePermissionStatus> onCompleted)
    {
        var current = MapPhotoStatus(PHPhotoLibrary.GetAuthorizationStatus(PHAccessLevel.ReadWrite));
        if (current == MobilePermissionStatus.Granted)
        {
            DispatchToMain(() => onCompleted(MobilePermissionKind.MediaFiles, current));
            return;
        }

        if (current == MobilePermissionStatus.PermanentlyDenied)
        {
            _ = OpenAppSettings();
            DispatchToMain(() => onCompleted(MobilePermissionKind.MediaFiles, current));
            return;
        }

        PHPhotoLibrary.RequestAuthorization(PHAccessLevel.ReadWrite, status =>
        {
            var mapped = MapPhotoStatus(status);
            DispatchToMain(() => onCompleted(MobilePermissionKind.MediaFiles, mapped));
        });
    }

    private void RequestLocationPermission(Action<MobilePermissionKind, MobilePermissionStatus> onCompleted)
    {
        DispatchToMain(() =>
        {
            if (_disposed)
            {
                return;
            }

            var manager = EnsureLocationManagerOnMainThread();
            var current = MapLocationStatus(manager.AuthorizationStatus);
            if (current == MobilePermissionStatus.Granted)
            {
                onCompleted(MobilePermissionKind.Location, current);
                return;
            }

            if (current == MobilePermissionStatus.PermanentlyDenied)
            {
                _ = OpenAppSettingsOnMainThread();
                onCompleted(MobilePermissionKind.Location, current);
                return;
            }

            _pendingLocationCallbacks.Add(onCompleted);
            manager.RequestWhenInUseAuthorization();
        });
    }

    private MobilePermissionStatus CheckLocationStatus()
    {
        if (_locationManager is { } existing)
        {
            return MapLocationStatus(existing.AuthorizationStatus);
        }

        if (NSThread.IsMain)
        {
            return MapLocationStatus(EnsureLocationManagerOnMainThread().AuthorizationStatus);
        }

        using var transient = new CLLocationManager();
        return MapLocationStatus(transient.AuthorizationStatus);
    }

    private CLLocationManager EnsureLocationManagerOnMainThread()
    {
        if (_locationManager is not null)
        {
            return _locationManager;
        }

        _locationDelegate = new LocationAuthDelegate(this);
        _locationManager = new CLLocationManager
        {
            Delegate = _locationDelegate
        };
        return _locationManager;
    }

    private void HandleLocationAuthorizationChanged(CLAuthorizationStatus status)
    {
        if (_disposed || status == CLAuthorizationStatus.NotDetermined || _pendingLocationCallbacks.Count == 0)
        {
            return;
        }

        var mapped = MapLocationStatus(status);
        var callbacks = _pendingLocationCallbacks.ToArray();
        _pendingLocationCallbacks.Clear();

        for (var i = 0; i < callbacks.Length; i++)
        {
            callbacks[i](MobilePermissionKind.Location, mapped);
        }
    }

    private static bool OpenAppSettingsOnMainThread()
    {
        using var url = new NSUrl(UIApplication.OpenSettingsUrlString);
        if (!UIApplication.SharedApplication.CanOpenUrl(url))
        {
            return false;
        }

        using var options = new NSDictionary();
        UIApplication.SharedApplication.OpenUrl(url, options, static _ => { });
        return true;
    }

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

    private static MobilePermissionStatus MapNotificationStatus(UNAuthorizationStatus status) => status switch
    {
        UNAuthorizationStatus.Authorized or UNAuthorizationStatus.Ephemeral => MobilePermissionStatus.Granted,
        UNAuthorizationStatus.Provisional => MobilePermissionStatus.Limited,
        UNAuthorizationStatus.NotDetermined => MobilePermissionStatus.NotRequested,
        UNAuthorizationStatus.Denied => MobilePermissionStatus.PermanentlyDenied,
        _ => MobilePermissionStatus.Unsupported
    };

    private static MobilePermissionStatus MapAvStatus(AVAuthorizationStatus status) => status switch
    {
        AVAuthorizationStatus.Authorized => MobilePermissionStatus.Granted,
        AVAuthorizationStatus.NotDetermined => MobilePermissionStatus.NotRequested,
        AVAuthorizationStatus.Denied or AVAuthorizationStatus.Restricted => MobilePermissionStatus.PermanentlyDenied,
        _ => MobilePermissionStatus.Unsupported
    };

    private static MobilePermissionStatus MapPhotoStatus(PHAuthorizationStatus status) => status switch
    {
        PHAuthorizationStatus.Authorized => MobilePermissionStatus.Granted,
        PHAuthorizationStatus.Limited => MobilePermissionStatus.Limited,
        PHAuthorizationStatus.NotDetermined => MobilePermissionStatus.NotRequested,
        PHAuthorizationStatus.Denied or PHAuthorizationStatus.Restricted => MobilePermissionStatus.PermanentlyDenied,
        _ => MobilePermissionStatus.Unsupported
    };

    private static MobilePermissionStatus MapLocationStatus(CLAuthorizationStatus status) => status switch
    {
        CLAuthorizationStatus.AuthorizedAlways or CLAuthorizationStatus.AuthorizedWhenInUse => MobilePermissionStatus.Granted,
        CLAuthorizationStatus.NotDetermined => MobilePermissionStatus.NotRequested,
        CLAuthorizationStatus.Denied or CLAuthorizationStatus.Restricted => MobilePermissionStatus.PermanentlyDenied,
        _ => MobilePermissionStatus.Unsupported
    };

    /// <inheritdoc />
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _pendingLocationCallbacks.Clear();
        if (_locationManager is not null)
        {
            _locationManager.Delegate = null;
            _locationManager.Dispose();
            _locationManager = null;
        }
        _locationDelegate?.Dispose();
        _locationDelegate = null;
    }

    private sealed class LocationAuthDelegate(IosMobilePermissionService owner) : CLLocationManagerDelegate
    {
        public override void DidChangeAuthorization(CLLocationManager manager)
            => owner.HandleLocationAuthorizationChanged(manager.AuthorizationStatus);
    }
}
#endif
