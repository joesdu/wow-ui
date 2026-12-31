using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using WowUI.Core;
using WowUI.Platform.Abstractions;
using WowUI.Rendering.Abstractions;

namespace WowUI.Platform.Mobile.Ios;

/// <summary>
/// Pluggable C-ABI driver interface over compiler-generated Swift <c>@_cdecl("wowui_live_activity_*")</c> entry points
/// and iOS <c>NSFileManager</c> App Group shared container resolution.
/// </summary>
public interface IIosLiveActivityNativeDriver
{
    /// <summary>True when the embedded Swift <c>ActivityKit</c> bridge exports are linked and <c>areActivitiesEnabled</c> returns non-zero.</summary>
    bool IsNativeBridgeAvailable { get; }

    /// <summary>Resolves the filesystem path of an iOS App Group container (or <see langword="null"/> if unavailable/unprovisioned).</summary>
    string? ResolveAppGroupContainerPath(string? appGroupId);

    /// <summary>Invokes <c>wowui_live_activity_upsert_utf8</c> on the Swift ActivityKit bridge.</summary>
    int UpsertNativeActivity(string activityType, string activityId, ReadOnlySpan<byte> utf8Json, string? deepLinkUri, string? appGroupId);

    /// <summary>Invokes <c>wowui_live_activity_end_utf8</c> on the Swift ActivityKit bridge (<c>""</c> ends all).</summary>
    int EndNativeActivity(string activityId, bool dismissImmediately);
}

/// <summary>
/// Live iOS Objective-C + C-ABI driver resolving <c>@_cdecl</c> Swift <c>ActivityKit</c> symbols via <see cref="NativeLibrary"/>
/// and App Group container directories via <see cref="IosObjcRuntime"/> (<c>libobjc.A.dylib</c>) with zero reflection.
/// </summary>
public sealed unsafe class LiveIosLiveActivityNativeDriver : IIosLiveActivityNativeDriver
{
    /// <summary>Shared process-wide singleton driver.</summary>
    public static LiveIosLiveActivityNativeDriver Shared { get; } = new();

    private readonly delegate* unmanaged[Cdecl]<int> _isSupportedFn;
    private readonly delegate* unmanaged[Cdecl]<byte*, byte*, byte*, byte*, byte*, int> _upsertFn;
    private readonly delegate* unmanaged[Cdecl]<byte*, int, int> _endFn;

    private LiveIosLiveActivityNativeDriver()
    {
        if (!OperatingSystem.IsIOS())
        {
            return;
        }

        if (TryResolveExport("wowui_live_activity_is_supported", out var supPtr))
        {
            _isSupportedFn = (delegate* unmanaged[Cdecl]<int>)supPtr;
        }
        if (TryResolveExport("wowui_live_activity_upsert_utf8", out var upPtr))
        {
            _upsertFn = (delegate* unmanaged[Cdecl]<byte*, byte*, byte*, byte*, byte*, int>)upPtr;
        }
        if (TryResolveExport("wowui_live_activity_end_utf8", out var endPtr))
        {
            _endFn = (delegate* unmanaged[Cdecl]<byte*, int, int>)endPtr;
        }
    }

    /// <inheritdoc />
    public bool IsNativeBridgeAvailable
        => OperatingSystem.IsIOS() && _upsertFn != null && (_isSupportedFn == null || _isSupportedFn() > 0);

    /// <inheritdoc />
    public string? ResolveAppGroupContainerPath(string? appGroupId)
    {
        if (!OperatingSystem.IsIOS() || string.IsNullOrWhiteSpace(appGroupId))
        {
            return null;
        }

        // Objective-C: [[NSFileManager defaultManager] containerURLForSecurityApplicationGroupIdentifier:nsStr].path.UTF8String
        var nsFileManagerCls = IosObjcRuntime.GetClass("NSFileManager");
        var nsStringCls = IosObjcRuntime.GetClass("NSString");
        if (nsFileManagerCls == 0 || nsStringCls == 0)
        {
            return null;
        }

        var selDefaultManager = IosObjcRuntime.RegisterSelector("defaultManager");
        var selStringWithUtf8 = IosObjcRuntime.RegisterSelector("stringWithUTF8String:");
        var selContainerUrl = IosObjcRuntime.RegisterSelector("containerURLForSecurityApplicationGroupIdentifier:");
        var selPath = IosObjcRuntime.RegisterSelector("path");
        var selUtf8String = IosObjcRuntime.RegisterSelector("UTF8String");

        using var pool = EnterAutoreleasePool();
        var fileMgr = IosObjcRuntime.MsgSendNint(nsFileManagerCls, selDefaultManager);
        var nsGroupId = IosObjcRuntime.MsgSendNintUtf8(nsStringCls, selStringWithUtf8, appGroupId);
        if (fileMgr == 0 || nsGroupId == 0)
        {
            return null;
        }

        var nsUrl = IosObjcRuntime.MsgSendNint(fileMgr, selContainerUrl, nsGroupId);
        if (nsUrl == 0)
        {
            return null;
        }

        var nsPath = IosObjcRuntime.MsgSendNint(nsUrl, selPath);
        if (nsPath == 0)
        {
            return null;
        }

        var utf8Ptr = IosObjcRuntime.MsgSendUtf8Pointer(nsPath, selUtf8String);
        return utf8Ptr != 0 ? Marshal.PtrToStringUTF8(utf8Ptr) : null;
    }

    /// <inheritdoc />
    public int UpsertNativeActivity(
        string activityType,
        string activityId,
        ReadOnlySpan<byte> utf8Json,
        string? deepLinkUri,
        string? appGroupId)
    {
        if (!OperatingSystem.IsIOS() || _upsertFn == null)
        {
            return 0;
        }

        var typeBytes = NullTerminateUtf8(activityType);
        var idBytes = NullTerminateUtf8(activityId);
        var jsonNullTerm = new byte[utf8Json.Length + 1];
        utf8Json.CopyTo(jsonNullTerm);
        var linkBytes = !string.IsNullOrWhiteSpace(deepLinkUri) ? NullTerminateUtf8(deepLinkUri!) : null;
        var groupBytes = !string.IsNullOrWhiteSpace(appGroupId) ? NullTerminateUtf8(appGroupId!) : null;

        fixed (byte* pType = typeBytes)
        fixed (byte* pId = idBytes)
        fixed (byte* pJson = jsonNullTerm)
        fixed (byte* pLink = linkBytes)
        fixed (byte* pGroup = groupBytes)
        {
            return _upsertFn(pType, pId, pJson, pLink, pGroup);
        }
    }

    /// <inheritdoc />
    public int EndNativeActivity(string activityId, bool dismissImmediately)
    {
        if (!OperatingSystem.IsIOS() || _endFn == null)
        {
            return 0;
        }

        var idBytes = NullTerminateUtf8(activityId);
        fixed (byte* pId = idBytes)
        {
            return _endFn(pId, dismissImmediately ? 1 : 0);
        }
    }

    private static byte[] NullTerminateUtf8(string value)
    {
        var len = Encoding.UTF8.GetByteCount(value);
        var buf = new byte[len + 1];
        _ = Encoding.UTF8.GetBytes(value, buf);
        return buf;
    }

    private static bool TryResolveExport(string symbolName, out nint address)
    {
        address = 0;
        if (NativeLibrary.TryGetExport(NativeLibrary.GetMainProgramHandle(), symbolName, out address) && address != 0)
        {
            return true;
        }

        if (NativeLibrary.TryLoad("@rpath/WowUILiveActivityBridge.framework/WowUILiveActivityBridge", out var fwHandle)
            && NativeLibrary.TryGetExport(fwHandle, symbolName, out address)
            && address != 0)
        {
            return true;
        }

        return false;
    }

    private static AutoreleaseScope EnterAutoreleasePool()
        => new(OperatingSystem.IsIOS() ? IosObjcRuntime.AutoreleasePoolPush() : 0);

    private readonly struct AutoreleaseScope(nint pool) : IDisposable
    {
        public void Dispose()
        {
            if (pool != 0)
            {
                IosObjcRuntime.AutoreleasePoolPop(pool);
            }
        }
    }
}

/// <summary>
/// iOS <see cref="IMobileLiveActivityService"/> driving Apple <c>ActivityKit</c> Dynamic Island sessions via
/// compiler-generated Swift <c>@_cdecl</c> C-ABI exports, persisting offscreen PNG snapshots to the shared iOS App Group
/// directory, and maintaining synchronized in-app <c>AdmDynamicIsland</c> state.
/// </summary>
public sealed class IosMobileLiveActivityService : IMobileLiveActivityService
{
    private readonly IIosLiveActivityNativeDriver _driver;
    private readonly INotificationCenter? _fallbackNotifications;
    private readonly string? _defaultAppGroupId;
    private readonly List<MobileLiveActivityRecord> _activities = [];
    private bool _disposed;

    /// <summary>Creates an iOS Live Activity service bound to <paramref name="driver"/> (defaults to <see cref="LiveIosLiveActivityNativeDriver.Shared"/>).</summary>
    public IosMobileLiveActivityService(
        IIosLiveActivityNativeDriver? driver = null,
        INotificationCenter? fallbackNotifications = null,
        string? defaultAppGroupId = null)
    {
        _driver = driver ?? LiveIosLiveActivityNativeDriver.Shared;
        _fallbackNotifications = fallbackNotifications;
        _defaultAppGroupId = defaultAppGroupId;
    }

    /// <inheritdoc />
    public bool IsNativeRuntime => OperatingSystem.IsIOS() || _driver.IsNativeBridgeAvailable;

    /// <inheritdoc />
    public bool IsOsLiveSurfaceAvailable => _driver.IsNativeBridgeAvailable;

    /// <inheritdoc />
    public IReadOnlyList<MobileLiveActivityRecord> ActiveActivities => _activities;

    /// <inheritdoc />
    public MobileLiveActivityRecord? PrimaryActivity => _activities.Count > 0 ? _activities[0] : null;

    /// <inheritdoc />
    public event Action<MobileLiveActivityRecord?>? ActivityChanged;

    /// <inheritdoc />
    public ValueTask<MobileLiveActivityResult> StartOrUpdateAsync(
        MobileLiveActivitySpec spec,
        CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentNullException.ThrowIfNull(spec);
        if (cancellationToken.IsCancellationRequested)
        {
            return ValueTask.FromResult(new MobileLiveActivityResult(false, spec.ActivityId, 0, false, "Canceled."));
        }

        var group = spec.AppGroupId ?? _defaultAppGroupId;
        var containerDir = ResolveContainerDirectory(group);
        if (!LiveActivityPayloadSerializer.TryBuildFromSpec(spec, containerDir, out var record, out var utf8, out var budgetErr)
            || record is null)
        {
            return ValueTask.FromResult(new MobileLiveActivityResult(
                false,
                spec.ActivityId,
                utf8.Length,
                false,
                budgetErr ?? "Failed building iOS Live Activity payload."));
        }

        return DispatchBuiltRecordAsync(record, utf8, group);
    }

    /// <inheritdoc />
    public ValueTask<MobileLiveActivityResult> StartOrUpdateComponentAsync<TComponent>(
        string activityId,
        TComponent component,
        IReadOnlyDictionary<string, DecodedImage>? offscreenSnapshots = null,
        string? deepLinkUri = null,
        Func<WowComponent>? inAppPreviewFactory = null,
        CancellationToken cancellationToken = default)
        where TComponent : WowComponent, IWowLiveActivityComponent
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentException.ThrowIfNullOrWhiteSpace(activityId);
        ArgumentNullException.ThrowIfNull(component);
        if (cancellationToken.IsCancellationRequested)
        {
            return ValueTask.FromResult(new MobileLiveActivityResult(false, activityId, 0, false, "Canceled."));
        }

        var group = component.LiveActivityAppGroup ?? _defaultAppGroupId;
        var containerDir = ResolveContainerDirectory(group);
        if (!LiveActivityPayloadSerializer.TryBuildFromComponent(
                activityId,
                component,
                offscreenSnapshots,
                deepLinkUri,
                containerDir,
                inAppPreviewFactory,
                out var record,
                out var utf8,
                out var budgetErr)
            || record is null)
        {
            return ValueTask.FromResult(new MobileLiveActivityResult(
                false,
                activityId,
                utf8.Length,
                false,
                budgetErr ?? "Failed building iOS component Live Activity payload."));
        }

        return DispatchBuiltRecordAsync(record, utf8, group);
    }

    /// <inheritdoc />
    public ValueTask<bool> EndAsync(string activityId, bool dismissImmediately = true, CancellationToken cancellationToken = default)
    {
        _ = cancellationToken;
        if (_disposed || string.IsNullOrWhiteSpace(activityId))
        {
            return ValueTask.FromResult(false);
        }

        if (_driver.IsNativeBridgeAvailable)
        {
            _ = _driver.EndNativeActivity(activityId, dismissImmediately);
        }
        _ = _fallbackNotifications?.Dismiss("wowui_live_" + activityId);

        var removed = false;
        for (var i = 0; i < _activities.Count; i++)
        {
            if (string.Equals(_activities[i].ActivityId, activityId, StringComparison.Ordinal))
            {
                _activities.RemoveAt(i);
                removed = true;
                break;
            }
        }

        if (removed)
        {
            ActivityChanged?.Invoke(PrimaryActivity);
        }
        return ValueTask.FromResult(removed);
    }

    /// <inheritdoc />
    public ValueTask EndAllAsync(bool dismissImmediately = true, CancellationToken cancellationToken = default)
    {
        _ = cancellationToken;
        if (_driver.IsNativeBridgeAvailable)
        {
            _ = _driver.EndNativeActivity(string.Empty, dismissImmediately);
        }

        if (_activities.Count > 0)
        {
            for (var i = 0; i < _activities.Count; i++)
            {
                _ = _fallbackNotifications?.Dismiss("wowui_live_" + _activities[i].ActivityId);
            }
            _activities.Clear();
            ActivityChanged?.Invoke(null);
        }

        return ValueTask.CompletedTask;
    }

    private ValueTask<MobileLiveActivityResult> DispatchBuiltRecordAsync(
        MobileLiveActivityRecord record,
        byte[] utf8Json,
        string? appGroupId)
    {
        var dispatchedOs = false;
        if (_driver.IsNativeBridgeAvailable)
        {
            var rc = _driver.UpsertNativeActivity(record.ActivityType, record.ActivityId, utf8Json, record.DeepLinkUri, appGroupId);
            dispatchedOs = rc > 0;
        }
        else if (_fallbackNotifications is { IsSupported: true } notif)
        {
            var body = !string.IsNullOrWhiteSpace(record.Subtitle)
                ? $"{record.Subtitle} ({record.CompactTrailing})"
                : record.CompactTrailing;
            var vt = notif.ShowAsync(new NotificationRequest
            {
                Id = "wowui_live_" + record.ActivityId,
                Title = record.Title,
                Body = body,
                Urgency = NotificationUrgency.Critical
            });
            if (!vt.IsCompletedSuccessfully)
            {
                _ = vt.AsTask();
            }
        }

        UpsertRecord(record);
        var msg = dispatchedOs
            ? string.Create(CultureInfo.InvariantCulture, $"Dynamic Island active ({record.PayloadByteCount} B)")
            : string.Create(CultureInfo.InvariantCulture, $"In-App Dynamic Island active ({record.PayloadByteCount} B)");
        return ValueTask.FromResult(new MobileLiveActivityResult(
            true,
            record.ActivityId,
            record.PayloadByteCount,
            dispatchedOs,
            msg));
    }

    private string ResolveContainerDirectory(string? appGroupId)
    {
        var groupDir = _driver.ResolveAppGroupContainerPath(appGroupId);
        return !string.IsNullOrWhiteSpace(groupDir)
            ? groupDir!
            : Path.Combine(Path.GetTempPath(), "wowui-ios-live-activities");
    }

    private void UpsertRecord(MobileLiveActivityRecord record)
    {
        for (var i = 0; i < _activities.Count; i++)
        {
            if (string.Equals(_activities[i].ActivityId, record.ActivityId, StringComparison.Ordinal))
            {
                _activities.RemoveAt(i);
                break;
            }
        }

        _activities.Insert(0, record);
        ActivityChanged?.Invoke(PrimaryActivity);
    }

    /// <inheritdoc />
    public void Dispose()
    {
        _disposed = true;
        _activities.Clear();
    }
}
