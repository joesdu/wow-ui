namespace WowUI.Demo.Mobile;

/// <summary>Common mobile permission categories demonstrated by <see cref="MobileShowcaseApp"/>.</summary>
public enum MobilePermissionKind : byte
{
    Network = 0,
    Notifications = 1,
    Location = 2,
    MediaFiles = 3,
    Camera = 4
}

/// <summary>Normalized runtime authorization state across Android, iOS, and headless hosts.</summary>
public enum MobilePermissionStatus : byte
{
    NotRequested = 0,
    Granted = 1,
    Limited = 2,
    Denied = 3,
    PermanentlyDenied = 4,
    Unsupported = 5
}

/// <summary>
/// Platform-agnostic permission bridge injected into <see cref="MobileShowcaseHost"/> so the UI
/// can inspect and request real OS runtime permissions without direct platform dependencies.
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
