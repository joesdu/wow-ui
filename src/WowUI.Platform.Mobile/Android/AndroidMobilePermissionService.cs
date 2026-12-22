#if ANDROID
#pragma warning disable CA1422 // Compatibility across Android API 24..37 SDKs
using Android.App;
using Android.Content;
using Android.Content.PM;
using Android.OS;
using Android.Provider;
using Android.Util;
using WowUI.Platform.Abstractions;
using AndroidUri = Android.Net.Uri;

namespace WowUI.Platform.Mobile.Android;

/// <summary>
/// Live Android <see cref="IMobilePermissionService"/> implementation backed by <c>CheckSelfPermission</c>,
/// <see cref="Activity.RequestPermissions(string[], int)"/>, and <see cref="Activity.ShouldShowRequestPermissionRationale(string)"/>
/// across Android API 24–37 (including API 33+ <c>POST_NOTIFICATIONS</c> / <c>READ_MEDIA_IMAGES</c> and
/// API 34+ <c>READ_MEDIA_VISUAL_USER_SELECTED</c>).
/// </summary>
/// <param name="activity">Host Android <see cref="Activity"/> used to query and request runtime permissions.</param>
/// <param name="baseRequestCode">Base request code offset added to <see cref="MobilePermissionKind"/> values when invoking <see cref="Activity.RequestPermissions(string[], int)"/>.</param>
public sealed class AndroidMobilePermissionService(Activity activity, int baseRequestCode = 9100) : IMobilePermissionService
{
    private const string LogTag = "WowUI";

    private readonly Activity _activity = activity ?? throw new ArgumentNullException(nameof(activity));
    private readonly int _baseRequestCode = baseRequestCode;
    private readonly Dictionary<int, (MobilePermissionKind Kind, Action<MobilePermissionKind, MobilePermissionStatus> Callback)> _pending = new();
    private readonly HashSet<MobilePermissionKind> _requestedBefore = [];

    /// <inheritdoc />
    public bool IsNativeRuntime => true;

    /// <inheritdoc />
    public string RuntimeLabel => $"Android {Build.VERSION.Release ?? "?"} (API {(int)Build.VERSION.SdkInt})";

    /// <inheritdoc />
    public MobilePermissionStatus CheckStatus(MobilePermissionKind permission)
    {
        switch (permission)
        {
            case MobilePermissionKind.Network:
                return _activity.CheckSelfPermission("android.permission.INTERNET") == Permission.Granted
                    ? MobilePermissionStatus.Granted
                    : MobilePermissionStatus.Denied;

            case MobilePermissionKind.Notifications:
                if (OperatingSystem.IsAndroidVersionAtLeast(33))
                {
                    return ResolveDangerousStatus(permission, "android.permission.POST_NOTIFICATIONS");
                }

                var manager = _activity.GetSystemService(Context.NotificationService) as NotificationManager;
                return manager?.AreNotificationsEnabled() == true
                    ? MobilePermissionStatus.Granted
                    : MobilePermissionStatus.Denied;

            case MobilePermissionKind.Location:
                if (_activity.CheckSelfPermission("android.permission.ACCESS_FINE_LOCATION") == Permission.Granted)
                {
                    return MobilePermissionStatus.Granted;
                }

                if (_activity.CheckSelfPermission("android.permission.ACCESS_COARSE_LOCATION") == Permission.Granted)
                {
                    return MobilePermissionStatus.Limited;
                }

                return ResolveDeniedOrBlocked(
                    permission,
                    "android.permission.ACCESS_FINE_LOCATION",
                    "android.permission.ACCESS_COARSE_LOCATION");

            case MobilePermissionKind.MediaFiles:
                if (OperatingSystem.IsAndroidVersionAtLeast(33))
                {
                    if (_activity.CheckSelfPermission("android.permission.READ_MEDIA_IMAGES") == Permission.Granted)
                    {
                        return MobilePermissionStatus.Granted;
                    }

                    if (OperatingSystem.IsAndroidVersionAtLeast(34)
                        && _activity.CheckSelfPermission("android.permission.READ_MEDIA_VISUAL_USER_SELECTED") == Permission.Granted)
                    {
                        return MobilePermissionStatus.Limited;
                    }

                    return ResolveDeniedOrBlocked(permission, "android.permission.READ_MEDIA_IMAGES");
                }

                return ResolveDangerousStatus(permission, "android.permission.READ_EXTERNAL_STORAGE");

            case MobilePermissionKind.Camera:
                return ResolveDangerousStatus(permission, "android.permission.CAMERA");

            default:
                return MobilePermissionStatus.Unsupported;
        }
    }

    /// <inheritdoc />
    public void RequestPermission(MobilePermissionKind permission, Action<MobilePermissionKind, MobilePermissionStatus> onCompleted)
    {
        ArgumentNullException.ThrowIfNull(onCompleted);
        var current = CheckStatus(permission);
        if (current == MobilePermissionStatus.Granted)
        {
            onCompleted(permission, current);
            return;
        }

        if (current == MobilePermissionStatus.PermanentlyDenied)
        {
            _ = OpenAppSettings();
            onCompleted(permission, current);
            return;
        }

        var androidPerms = GetAndroidPermissions(permission);
        if (androidPerms.Length == 0)
        {
            onCompleted(permission, CheckStatus(permission));
            return;
        }

        var reqCode = _baseRequestCode + (int)permission;
        _requestedBefore.Add(permission);
        _pending[reqCode] = (permission, onCompleted);
        _activity.RequestPermissions(androidPerms, reqCode);
    }

    /// <summary>
    /// Completes a pending permission request triggered via <see cref="RequestPermission"/> when Android invokes
    /// <see cref="Activity.OnRequestPermissionsResult(int, string[], Permission[])"/>.
    /// </summary>
    /// <param name="requestCode">Request code supplied to <see cref="Activity.RequestPermissions(string[], int)"/>.</param>
    /// <param name="permissions">Android permission names returned by the platform callback.</param>
    /// <param name="grantResults">Corresponding permission grant outcomes returned by the platform callback.</param>
    public void HandleRequestResult(int requestCode, string[] permissions, Permission[] grantResults)
    {
        _ = grantResults;
        if (!_pending.Remove(requestCode, out var entry))
        {
            return;
        }

        var resolved = CheckStatus(entry.Kind);
        var permList = permissions is { Length: > 0 } ? string.Join(',', permissions) : string.Empty;
        Log.Info(LogTag, $"Permission | Kind={entry.Kind} | Result={resolved} | Perms=[{permList}]");
        entry.Callback(entry.Kind, resolved);
    }

    /// <inheritdoc />
    public bool OpenAppSettings()
    {
        try
        {
            using var intent = new Intent(Settings.ActionApplicationDetailsSettings);
            using var packageUri = AndroidUri.FromParts("package", _activity.PackageName, null);
            intent.SetData(packageUri);
            intent.AddFlags(ActivityFlags.NewTask);
            _activity.StartActivity(intent);
            return true;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            Log.Warn(LogTag, $"OpenAppSettings failed: {ex.Message}");
            return false;
        }
    }

    private MobilePermissionStatus ResolveDangerousStatus(MobilePermissionKind kind, string androidPerm)
    {
        if (_activity.CheckSelfPermission(androidPerm) == Permission.Granted)
        {
            return MobilePermissionStatus.Granted;
        }

        return ResolveDeniedOrBlocked(kind, androidPerm);
    }

    private MobilePermissionStatus ResolveDeniedOrBlocked(MobilePermissionKind kind, params string[] androidPerms)
    {
        if (!_requestedBefore.Contains(kind))
        {
            return MobilePermissionStatus.NotRequested;
        }

        for (var i = 0; i < androidPerms.Length; i++)
        {
            if (_activity.ShouldShowRequestPermissionRationale(androidPerms[i]))
            {
                return MobilePermissionStatus.Denied;
            }
        }

        return MobilePermissionStatus.PermanentlyDenied;
    }

    private static string[] GetAndroidPermissions(MobilePermissionKind permission) => permission switch
    {
        MobilePermissionKind.Network => ["android.permission.INTERNET"],
        MobilePermissionKind.Notifications => OperatingSystem.IsAndroidVersionAtLeast(33)
            ? ["android.permission.POST_NOTIFICATIONS"]
            : [],
        MobilePermissionKind.Location => ["android.permission.ACCESS_COARSE_LOCATION", "android.permission.ACCESS_FINE_LOCATION"],
        MobilePermissionKind.MediaFiles => OperatingSystem.IsAndroidVersionAtLeast(34)
            ? ["android.permission.READ_MEDIA_IMAGES", "android.permission.READ_MEDIA_VISUAL_USER_SELECTED"]
            : OperatingSystem.IsAndroidVersionAtLeast(33)
                ? ["android.permission.READ_MEDIA_IMAGES"]
                : ["android.permission.READ_EXTERNAL_STORAGE"],
        MobilePermissionKind.Camera => ["android.permission.CAMERA"],
        _ => []
    };
}
#pragma warning restore CA1422
#endif
