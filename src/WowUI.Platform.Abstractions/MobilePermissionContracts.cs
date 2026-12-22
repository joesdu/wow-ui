namespace WowUI.Platform.Abstractions;

/// <summary>Common mobile runtime permission categories normalized across Android, iOS, and headless hosts.</summary>
public enum MobilePermissionKind : byte
{
    /// <summary>Network connectivity access.</summary>
    Network = 0,
    /// <summary>Local and push notification posting authorization.</summary>
    Notifications = 1,
    /// <summary>Device location (coarse or fine) authorization.</summary>
    Location = 2,
    /// <summary>Photo library / media file read access.</summary>
    MediaFiles = 3,
    /// <summary>Device camera capture access.</summary>
    Camera = 4
}

/// <summary>Normalized runtime authorization state across Android, iOS, and headless hosts.</summary>
public enum MobilePermissionStatus : byte
{
    /// <summary>The permission has not yet been requested from the user.</summary>
    NotRequested = 0,
    /// <summary>The permission has been granted by the user or OS.</summary>
    Granted = 1,
    /// <summary>The permission has been granted with limited scope (for example iOS selected photos).</summary>
    Limited = 2,
    /// <summary>The permission was denied and may be requested again.</summary>
    Denied = 3,
    /// <summary>The permission was denied permanently; the user must enable it in OS settings.</summary>
    PermanentlyDenied = 4,
    /// <summary>The permission category is not supported by the current host or platform.</summary>
    Unsupported = 5
}

/// <summary>
/// Platform-agnostic mobile permission service so applications and UI components can inspect
/// and request OS runtime permissions without direct platform SDK dependencies.
/// </summary>
public interface IMobilePermissionService
{
    /// <summary>True when backed by a live OS runtime (Android / iOS) rather than a headless simulator.</summary>
    bool IsNativeRuntime { get; }

    /// <summary>Short description of the active OS runtime / API level.</summary>
    string RuntimeLabel { get; }

    /// <summary>Synchronously checks the current status of <paramref name="permission"/>.</summary>
    MobilePermissionStatus CheckStatus(MobilePermissionKind permission);

    /// <summary>Requests <paramref name="permission"/> from the OS and invokes <paramref name="onCompleted"/> on completion.</summary>
    void RequestPermission(MobilePermissionKind permission, Action<MobilePermissionKind, MobilePermissionStatus> onCompleted);

    /// <summary>Opens the OS application settings screen (used when a permission is permanently denied).</summary>
    bool OpenAppSettings();
}

/// <summary>Deterministic headless implementation used by desktop verification and unit tests.</summary>
public sealed class HeadlessMobilePermissionService : IMobilePermissionService
{
    private readonly Dictionary<MobilePermissionKind, MobilePermissionStatus> _states = new()
    {
        [MobilePermissionKind.Network] = MobilePermissionStatus.Granted,
        [MobilePermissionKind.Notifications] = MobilePermissionStatus.NotRequested,
        [MobilePermissionKind.Location] = MobilePermissionStatus.NotRequested,
        [MobilePermissionKind.MediaFiles] = MobilePermissionStatus.NotRequested,
        [MobilePermissionKind.Camera] = MobilePermissionStatus.NotRequested
    };

    /// <inheritdoc />
    public bool IsNativeRuntime => false;

    /// <inheritdoc />
    public string RuntimeLabel => "Headless Simulation";

    /// <inheritdoc />
    public MobilePermissionStatus CheckStatus(MobilePermissionKind permission)
        => _states.TryGetValue(permission, out var status) ? status : MobilePermissionStatus.Unsupported;

    /// <inheritdoc />
    public void RequestPermission(MobilePermissionKind permission, Action<MobilePermissionKind, MobilePermissionStatus> onCompleted)
    {
        ArgumentNullException.ThrowIfNull(onCompleted);
        _states[permission] = MobilePermissionStatus.Granted;
        onCompleted(permission, MobilePermissionStatus.Granted);
    }

    /// <inheritdoc />
    public bool OpenAppSettings() => false;
}
