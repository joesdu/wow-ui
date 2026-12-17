using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Security;
using System.Text;
using WowUI.Platform.Abstractions;

namespace WowUI.Platform.Desktop;

/// <summary>Native Windows delivery path chosen by <see cref="Win32NotificationCenter"/>.</summary>
public enum Win32NotificationDeliveryBackend : byte
{
    None = 0,
    WinRtToast = 1,
    ShellNotifyBalloon = 2
}

/// <summary>
/// Pure Native AOT Windows Notification Center (<c>INotificationCenter</c>) backed directly by WinRT
/// <c>Windows.UI.Notifications.ToastNotificationManager</c> via <c>combase.dll</c> manual COM vtables
/// (zero CsWinRT / reflection bloat) with automatic HKCU <c>AppUserModelId</c> registration and graceful
/// fallback to <see cref="Win32SystemTrayIcon"/> <c>Shell_NotifyIconW(NIF_INFO)</c> balloons.
/// </summary>
public sealed unsafe partial class Win32NotificationCenter : INotificationCenter
{
    private const uint RO_INIT_MULTITHREADED = 1;
    private const uint HKEY_CURRENT_USER = 0x80000001u;
    private const uint KEY_WRITE = 0x00020006u;
    private const uint REG_SZ = 1u;
    private const string DefaultGroup = "WowUI";

    // Official Windows 11 SDK 10.0.26100.0 WinRT IIDs (windows.ui.notifications.h / windows.data.xml.dom.h)
    private static readonly Guid IidIUnknown = new("00000000-0000-0000-C000-000000000046");
    private static readonly Guid IidIAgileObject = new("94ea2b94-e9cc-49e0-c0ff-ee64ca8f5b90");
    private static readonly Guid IidIToastNotificationManagerStatics = new("50ac103f-d235-4598-bbef-98fe4d1a3ad4");
    private static readonly Guid IidIToastNotificationManagerStatics2 = new("7ab93c52-0e48-4750-ba9d-1a4113981847");
    private static readonly Guid IidIToastNotificationFactory = new("04124b20-82c6-4229-b109-fd9ed4662b53");
    private static readonly Guid IidIToastNotification2 = new("9dfb9fd1-143a-490e-90bf-b9fba7132de7");
    private static readonly Guid IidIToastActivatedEventArgs = new("e3bf92f3-c197-436f-8265-0625824f8dac");
    private static readonly Guid IidIXmlDocumentIO = new("6cd0e74e-ee65-4489-9ebf-ca43e87ba637");
    private static readonly Guid IidToastActivatedHandler = new("ab54de2d-97d9-5528-b6ad-105afe156530");
    private static readonly Guid IidToastDismissedHandler = new("61c2402f-0ed0-5a18-ab69-59f4aa99a368");

    private static readonly ConcurrentDictionary<nint, CallbackBinding> s_activeCallbacks = new();
    private static readonly nint s_activatedVtable = AllocateCallbackVtable(&ActivatedInvoke);
    private static readonly nint s_dismissedVtable = AllocateCallbackVtable(&DismissedInvoke);

    private readonly string _appId;
    private readonly string _displayName;
    private readonly Win32SystemTrayIcon? _fallbackTray;
    private readonly ConcurrentDictionary<string, (string Tag, string Group)> _deliveredTags = new(StringComparer.Ordinal);
    private readonly List<nint> _allocatedCallbackObjects = [];
    private readonly Lock _comLock = new();

    private nint _toastManagerStatics;
    private nint _toastManagerStatics2;
    private nint _toastNotifier;
    private nint _toastFactory;
    private nint _toastHistory;
    private string? _lastBalloonId;
    private int _badgeCount;
    private bool _winRtInitialized;
    private bool _aumidRegistered;
    private bool _disposed;

    public Win32NotificationCenter(
        string appId = "WowUI.Desktop.App",
        string displayName = "WowUI",
        Win32SystemTrayIcon? fallbackTray = null)
    {
        _appId = string.IsNullOrWhiteSpace(appId) ? "WowUI.Desktop.App" : appId;
        _displayName = string.IsNullOrWhiteSpace(displayName) ? "WowUI" : displayName;
        _fallbackTray = fallbackTray;

        if (_fallbackTray is not null)
        {
            _fallbackTray.BalloonClicked += OnBalloonClicked;
            _fallbackTray.BalloonDismissed += OnBalloonDismissed;
        }
    }

    public string AppUserModelId => _appId;
    public int BadgeCount => _badgeCount;
    public Win32NotificationDeliveryBackend LastDeliveryBackend { get; private set; }
    public bool IsSupported => OperatingSystem.IsWindows();
    public NotificationPermissionStatus PermissionStatus => QueryPermissionStatus();

    public event Action<NotificationActivatedEvent>? Activated;
    public event Action<NotificationDismissedEvent>? Dismissed;

    public ValueTask<NotificationPermissionStatus> RequestPermissionAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return ValueTask.FromResult(PermissionStatus);
    }

    public ValueTask<NotificationResult> ShowAsync(NotificationRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        cancellationToken.ThrowIfCancellationRequested();

        var id = request.ResolveId();
        if (_disposed)
        {
            return ValueTask.FromResult(new NotificationResult(false, id, "Win32NotificationCenter has been disposed."));
        }

        if (!OperatingSystem.IsWindows())
        {
            return ValueTask.FromResult(new NotificationResult(false, id, "Win32NotificationCenter requires Windows."));
        }

        var tag = ComputeToastTag(id);
        var group = ComputeToastTag(string.IsNullOrWhiteSpace(request.Group) ? DefaultGroup : request.Group);
        var xml = BuildToastXml(request, id);

        if (TryShowWinRtToast(id, tag, group, xml, out var winRtError))
        {
            _deliveredTags[id] = (tag, group);
            LastDeliveryBackend = Win32NotificationDeliveryBackend.WinRtToast;
            if (request.BadgeCount.HasValue)
            {
                _ = SetBadgeCount(request.BadgeCount.Value);
            }
            return ValueTask.FromResult(new NotificationResult(true, id));
        }

        if (_fallbackTray is not null && _fallbackTray.ShowBalloon(request.Title, request.Body, request.Urgency, request.Silent))
        {
            _lastBalloonId = id;
            _deliveredTags[id] = (tag, group);
            LastDeliveryBackend = Win32NotificationDeliveryBackend.ShellNotifyBalloon;
            if (request.BadgeCount.HasValue)
            {
                _ = SetBadgeCount(request.BadgeCount.Value);
            }
            return ValueTask.FromResult(new NotificationResult(true, id));
        }

        return ValueTask.FromResult(new NotificationResult(false, id, winRtError ?? "Failed to deliver Windows notification."));
    }

    public bool Dismiss(string notificationId)
    {
        if (_disposed || string.IsNullOrWhiteSpace(notificationId)) return false;
        if (!_deliveredTags.TryRemove(notificationId, out var entry)) return false;

        if (OperatingSystem.IsWindows())
        {
            lock (_comLock)
            {
                if (EnsureWinRtInitialized() && _toastHistory != 0)
                {
                    var hTag = CreateHString(entry.Tag);
                    var hGroup = CreateHString(entry.Group);
                    var hAppId = CreateHString(_appId);
                    try
                    {
                        _ = ToastHistoryRemoveGroupedTagWithId(_toastHistory, hTag, hGroup, hAppId);
                    }
                    finally
                    {
                        DeleteHString(hTag);
                        DeleteHString(hGroup);
                        DeleteHString(hAppId);
                    }
                }
            }
        }

        Dismissed?.Invoke(new NotificationDismissedEvent(notificationId, NotificationDismissReason.ApplicationHidden));
        return true;
    }

    public void ClearAll()
    {
        if (_disposed) return;

        var ids = new List<string>(_deliveredTags.Keys);
        _deliveredTags.Clear();

        if (OperatingSystem.IsWindows())
        {
            lock (_comLock)
            {
                if (EnsureWinRtInitialized() && _toastHistory != 0)
                {
                    var hAppId = CreateHString(_appId);
                    try
                    {
                        _ = ToastHistoryClearWithId(_toastHistory, hAppId);
                    }
                    finally
                    {
                        DeleteHString(hAppId);
                    }
                }
            }
        }

        for (var i = 0; i < ids.Count; i++)
        {
            Dismissed?.Invoke(new NotificationDismissedEvent(ids[i], NotificationDismissReason.ApplicationHidden));
        }
    }

    public bool SetBadgeCount(int count)
    {
        if (_disposed) return false;
        _badgeCount = Math.Max(0, count);
        return true;
    }

    /// <summary>
    /// Builds a standards-compliant Windows 10/11 <c>ToastGeneric</c> XML document from <paramref name="request"/>
    /// (pure C#, 100% unit-testable on any OS).
    /// </summary>
    public static string BuildToastXml(NotificationRequest request, string resolvedId)
    {
        ArgumentNullException.ThrowIfNull(request);
        var sb = new StringBuilder(384);
        var scenario = request.Urgency == NotificationUrgency.Critical ? " scenario=\"urgent\"" : string.Empty;
        sb.Append("<toast launch=\"wowui:id=").Append(EscapeXml(resolvedId)).Append('"').Append(scenario).Append('>');
        sb.Append("<visual><binding template=\"ToastGeneric\">");
        if (!string.IsNullOrEmpty(request.Title))
        {
            sb.Append("<text>").Append(EscapeXml(request.Title)).Append("</text>");
        }
        if (!string.IsNullOrEmpty(request.Body))
        {
            sb.Append("<text>").Append(EscapeXml(request.Body)).Append("</text>");
        }
        if (!string.IsNullOrWhiteSpace(request.Subtitle))
        {
            sb.Append("<text placement=\"attribution\">").Append(EscapeXml(request.Subtitle)).Append("</text>");
        }
        if (!string.IsNullOrWhiteSpace(request.IconPath))
        {
            sb.Append("<image placement=\"appLogoOverride\" src=\"").Append(EscapeXml(request.IconPath)).Append("\"/>");
        }
        sb.Append("</binding></visual>");

        if (request.Actions is { Count: > 0 } actions)
        {
            sb.Append("<actions>");
            var count = Math.Min(actions.Count, 5); // Windows ToastGeneric supports up to 5 buttons
            for (var i = 0; i < count; i++)
            {
                var action = actions[i];
                sb.Append("<action content=\"")
                    .Append(EscapeXml(action.Label))
                    .Append("\" arguments=\"wowui:action=")
                    .Append(EscapeXml(action.Id))
                    .Append("\" activationType=\"foreground\"/>");
            }
            sb.Append("</actions>");
        }

        if (request.Silent)
        {
            sb.Append("<audio silent=\"true\"/>");
        }

        sb.Append("</toast>");
        return sb.ToString();
    }

    /// <summary>Computes a Windows Toast Tag/Group string clamped to WinRT's 64-character limit.</summary>
    public static string ComputeToastTag(string raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return "default";
        var trimmed = raw.Trim();
        return trimmed.Length <= 64 ? trimmed : trimmed[..64];
    }

    /// <summary>Extracts an interactive action ID from a Windows Toast activation argument string.</summary>
    public static string? ParseActionFromArguments(string? arguments)
    {
        if (string.IsNullOrEmpty(arguments)) return null;
        const string prefix = "wowui:action=";
        return arguments.StartsWith(prefix, StringComparison.Ordinal) ? arguments[prefix.Length..] : null;
    }

    private static string EscapeXml(string value)
        => SecurityElement.Escape(value) ?? string.Empty;

    private NotificationPermissionStatus QueryPermissionStatus()
    {
        if (!OperatingSystem.IsWindows()) return NotificationPermissionStatus.Unsupported;
        lock (_comLock)
        {
            if (EnsureWinRtInitialized() && _toastNotifier != 0)
            {
                var setting = 0;
                if (ToastNotifierGetSetting(_toastNotifier, &setting) >= 0)
                {
                    return setting == 0
                        ? NotificationPermissionStatus.Granted
                        : NotificationPermissionStatus.Denied;
                }
            }
        }
        return _fallbackTray is not null ? NotificationPermissionStatus.Granted : NotificationPermissionStatus.Unknown;
    }

    private bool TryShowWinRtToast(string id, string tag, string group, string toastXml, out string? error)
    {
        error = null;
        lock (_comLock)
        {
            if (!EnsureWinRtInitialized() || _toastManagerStatics == 0 || _toastNotifier == 0 || _toastFactory == 0)
            {
                error = "WinRT ToastNotificationManager unavailable.";
                return false;
            }

            nint xmlDoc = 0;
            nint xmlDocIo = 0;
            nint toast = 0;
            nint toast2 = 0;
            try
            {
                // Obtain an IXmlDocument instance via GetTemplateContent(ToastText01 = 4) and load our full ToastGeneric XML.
                var hr = ToastManagerGetTemplateContent(_toastManagerStatics, 4, &xmlDoc);
                if (hr < 0 || xmlDoc == 0)
                {
                    error = $"GetTemplateContent failed (0x{hr:X8}).";
                    return false;
                }

                var iidXmlIo = IidIXmlDocumentIO;
                hr = ComQueryInterface(xmlDoc, &iidXmlIo, &xmlDocIo);
                if (hr < 0 || xmlDocIo == 0)
                {
                    error = $"QueryInterface(IXmlDocumentIO) failed (0x{hr:X8}).";
                    return false;
                }

                var hXml = CreateHString(toastXml);
                try
                {
                    hr = XmlDocumentLoadXml(xmlDocIo, hXml);
                }
                finally
                {
                    DeleteHString(hXml);
                }
                if (hr < 0)
                {
                    error = $"XmlDocument.LoadXml failed (0x{hr:X8}).";
                    return false;
                }

                hr = ToastFactoryCreate(_toastFactory, xmlDoc, &toast);
                if (hr < 0 || toast == 0)
                {
                    error = $"CreateToastNotification failed (0x{hr:X8}).";
                    return false;
                }

                var iidToast2 = IidIToastNotification2;
                if (ComQueryInterface(toast, &iidToast2, &toast2) >= 0 && toast2 != 0)
                {
                    var hTag = CreateHString(tag);
                    var hGroup = CreateHString(group);
                    try
                    {
                        _ = Toast2PutTag(toast2, hTag);
                        _ = Toast2PutGroup(toast2, hGroup);
                    }
                    finally
                    {
                        DeleteHString(hTag);
                        DeleteHString(hGroup);
                    }
                }

                AttachToastEventHandlers(toast, id);

                hr = ToastNotifierShow(_toastNotifier, toast);
                if (hr < 0)
                {
                    error = $"IToastNotifier.Show failed (0x{hr:X8}).";
                    return false;
                }

                return true;
            }
            catch (Exception ex)
            {
                error = ex.Message;
                return false;
            }
            finally
            {
                ComRelease(ref toast2);
                ComRelease(ref toast);
                ComRelease(ref xmlDocIo);
                ComRelease(ref xmlDoc);
            }
        }
    }

    private void AttachToastEventHandlers(nint toast, string notificationId)
    {
        var actObj = CreateCallbackObject(s_activatedVtable, IidToastActivatedHandler, notificationId);
        if (actObj != 0)
        {
            long token = 0;
            if (ToastAddActivated(toast, actObj, &token) >= 0)
            {
                _allocatedCallbackObjects.Add(actObj);
            }
            else
            {
                ReleaseCallbackObject(actObj);
            }
        }

        var disObj = CreateCallbackObject(s_dismissedVtable, IidToastDismissedHandler, notificationId);
        if (disObj != 0)
        {
            long token = 0;
            if (ToastAddDismissed(toast, disObj, &token) >= 0)
            {
                _allocatedCallbackObjects.Add(disObj);
            }
            else
            {
                ReleaseCallbackObject(disObj);
            }
        }
    }

    private bool EnsureWinRtInitialized()
    {
        if (_winRtInitialized) return _toastNotifier != 0;
        _winRtInitialized = true;

        try
        {
            EnsureAppUserModelIdRegistered();

            // S_OK (0), S_FALSE (1), or RPC_E_CHANGED_MODE (0x80010106) all mean COM/WinRT is ready on this thread.
            _ = RoInitialize(RO_INIT_MULTITHREADED);

            var hMgrClass = CreateHString("Windows.UI.Notifications.ToastNotificationManager");
            try
            {
                var iidMgr = IidIToastNotificationManagerStatics;
                nint mgr = 0;
                if (RoGetActivationFactory(hMgrClass, &iidMgr, &mgr) < 0 || mgr == 0)
                {
                    return false;
                }
                _toastManagerStatics = mgr;

                var iidMgr2 = IidIToastNotificationManagerStatics2;
                nint mgr2 = 0;
                if (ComQueryInterface(mgr, &iidMgr2, &mgr2) >= 0 && mgr2 != 0)
                {
                    _toastManagerStatics2 = mgr2;
                    nint hist = 0;
                    if (ToastManager2GetHistory(mgr2, &hist) >= 0)
                    {
                        _toastHistory = hist;
                    }
                }
            }
            finally
            {
                DeleteHString(hMgrClass);
            }

            var hAppId = CreateHString(_appId);
            try
            {
                nint notifier = 0;
                if (ToastManagerCreateNotifierWithId(_toastManagerStatics, hAppId, &notifier) < 0 || notifier == 0)
                {
                    return false;
                }
                _toastNotifier = notifier;
            }
            finally
            {
                DeleteHString(hAppId);
            }

            var hToastClass = CreateHString("Windows.UI.Notifications.ToastNotification");
            try
            {
                var iidFactory = IidIToastNotificationFactory;
                nint factory = 0;
                if (RoGetActivationFactory(hToastClass, &iidFactory, &factory) < 0 || factory == 0)
                {
                    return false;
                }
                _toastFactory = factory;
            }
            finally
            {
                DeleteHString(hToastClass);
            }

            return true;
        }
        catch
        {
            return false;
        }
    }

    private void EnsureAppUserModelIdRegistered()
    {
        if (_aumidRegistered || !OperatingSystem.IsWindows()) return;
        _aumidRegistered = true;

        fixed (char* pAppId = _appId)
        {
            _ = SetCurrentProcessExplicitAppUserModelID(pAppId);
        }

        // Register HKCU\Software\Classes\AppUserModelId\{_appId} so Windows 10/11 Action Center accepts toasts from unpackaged EXEs.
        var subKey = $"Software\\Classes\\AppUserModelId\\{_appId}";
        nint hKey = 0;
        fixed (char* pSubKey = subKey)
        {
            if (RegCreateKeyExW(HKEY_CURRENT_USER, pSubKey, 0, null, 0, KEY_WRITE, 0, &hKey, null) != 0 || hKey == 0)
            {
                return;
            }
        }

        try
        {
            fixed (char* pName = "DisplayName")
            fixed (char* pVal = _displayName)
            {
                var byteLen = (uint)((_displayName.Length + 1) * sizeof(char));
                _ = RegSetValueExW(hKey, pName, 0, REG_SZ, pVal, byteLen);
            }
        }
        finally
        {
            _ = RegCloseKey(hKey);
        }
    }

    private void OnBalloonClicked()
    {
        var id = _lastBalloonId;
        if (!string.IsNullOrEmpty(id))
        {
            Activated?.Invoke(new NotificationActivatedEvent(id));
        }
    }

    private void OnBalloonDismissed(NotificationDismissReason reason)
    {
        var id = _lastBalloonId;
        if (!string.IsNullOrEmpty(id))
        {
            _deliveredTags.TryRemove(id, out _);
            Dismissed?.Invoke(new NotificationDismissedEvent(id, reason));
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;

        if (_fallbackTray is not null)
        {
            _fallbackTray.BalloonClicked -= OnBalloonClicked;
            _fallbackTray.BalloonDismissed -= OnBalloonDismissed;
        }

        lock (_comLock)
        {
            ComRelease(ref _toastHistory);
            ComRelease(ref _toastFactory);
            ComRelease(ref _toastNotifier);
            ComRelease(ref _toastManagerStatics2);
            ComRelease(ref _toastManagerStatics);

            for (var i = 0; i < _allocatedCallbackObjects.Count; i++)
            {
                ReleaseCallbackObject(_allocatedCallbackObjects[i]);
            }
            _allocatedCallbackObjects.Clear();
        }
        _deliveredTags.Clear();
    }

    // ---- Manual AOT-safe WinRT TypedEventHandler COM callback object ----

    private sealed class CallbackBinding(Win32NotificationCenter owner, string notificationId, Guid handlerIid)
    {
        public Win32NotificationCenter Owner { get; } = owner;
        public string NotificationId { get; } = notificationId;
        public Guid HandlerIid { get; } = handlerIid;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ComCallbackObject
    {
        public nint Vtbl;
        public int RefCount;
    }

    private static nint AllocateCallbackVtable(delegate* unmanaged[Stdcall]<nint, nint, nint, int> invokeFn)
    {
        var vtbl = (nint*)NativeMemory.AllocZeroed(4, (nuint)sizeof(nint));
        vtbl[0] = (nint)(delegate* unmanaged[Stdcall]<nint, Guid*, nint*, int>)&CallbackQueryInterface;
        vtbl[1] = (nint)(delegate* unmanaged[Stdcall]<nint, uint>)&CallbackAddRef;
        vtbl[2] = (nint)(delegate* unmanaged[Stdcall]<nint, uint>)&CallbackRelease;
        vtbl[3] = (nint)invokeFn;
        return (nint)vtbl;
    }

    private nint CreateCallbackObject(nint vtbl, Guid handlerIid, string notificationId)
    {
        var obj = (ComCallbackObject*)NativeMemory.AllocZeroed(1, (nuint)sizeof(ComCallbackObject));
        obj->Vtbl = vtbl;
        obj->RefCount = 1;
        var ptr = (nint)obj;
        s_activeCallbacks[ptr] = new CallbackBinding(this, notificationId, handlerIid);
        return ptr;
    }

    private static void ReleaseCallbackObject(nint ptr)
    {
        if (ptr == 0) return;
        _ = CallbackReleaseCore(ptr);
    }

    private static uint CallbackAddRefCore(nint self)
    {
        var obj = (ComCallbackObject*)self;
        return (uint)Interlocked.Increment(ref obj->RefCount);
    }

    private static uint CallbackReleaseCore(nint self)
    {
        var obj = (ComCallbackObject*)self;
        var remaining = Interlocked.Decrement(ref obj->RefCount);
        if (remaining <= 0)
        {
            _ = s_activeCallbacks.TryRemove(self, out _);
            NativeMemory.Free(obj);
            return 0;
        }
        return (uint)remaining;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static int CallbackQueryInterface(nint self, Guid* riid, nint* ppv)
    {
        if (ppv == null) return unchecked((int)0x80004003);
        *ppv = 0;
        if (riid == null || !s_activeCallbacks.TryGetValue(self, out var binding))
        {
            return unchecked((int)0x80004002); // E_NOINTERFACE
        }

        var requested = *riid;
        if (requested == IidIUnknown || requested == IidIAgileObject || requested == binding.HandlerIid)
        {
            *ppv = self;
            _ = CallbackAddRefCore(self);
            return 0;
        }

        return unchecked((int)0x80004002);
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static uint CallbackAddRef(nint self) => CallbackAddRefCore(self);

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static uint CallbackRelease(nint self) => CallbackReleaseCore(self);

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static int ActivatedInvoke(nint self, nint sender, nint args)
    {
        if (!s_activeCallbacks.TryGetValue(self, out var binding) || binding.Owner._disposed)
        {
            return 0;
        }

        try
        {
            string? actionId = null;
            if (args != 0)
            {
                nint actArgs = 0;
                var iid = IidIToastActivatedEventArgs;
                if (ComQueryInterface(args, &iid, &actArgs) >= 0 && actArgs != 0)
                {
                    try
                    {
                        nint hArgs = 0;
                        if (ToastActivatedGetArguments(actArgs, &hArgs) >= 0 && hArgs != 0)
                        {
                            try
                            {
                                actionId = ParseActionFromArguments(ReadHString(hArgs));
                            }
                            finally
                            {
                                DeleteHString(hArgs);
                            }
                        }
                    }
                    finally
                    {
                        ComRelease(ref actArgs);
                    }
                }
            }

            binding.Owner.Activated?.Invoke(new NotificationActivatedEvent(binding.NotificationId, actionId));
        }
        catch
        {
            // Never propagate managed exceptions across WinRT COM boundaries.
        }
        return 0;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static int DismissedInvoke(nint self, nint sender, nint args)
    {
        if (!s_activeCallbacks.TryGetValue(self, out var binding) || binding.Owner._disposed)
        {
            return 0;
        }

        try
        {
            var reason = NotificationDismissReason.Unknown;
            if (args != 0)
            {
                var rawReason = 0;
                if (ToastDismissedGetReason(args, &rawReason) >= 0)
                {
                    reason = rawReason switch
                    {
                        0 => NotificationDismissReason.UserDismissed,
                        1 => NotificationDismissReason.ApplicationHidden,
                        2 => NotificationDismissReason.TimedOut,
                        _ => NotificationDismissReason.Unknown
                    };
                }
            }

            binding.Owner._deliveredTags.TryRemove(binding.NotificationId, out _);
            binding.Owner.Dismissed?.Invoke(new NotificationDismissedEvent(binding.NotificationId, reason));
        }
        catch
        {
            // Never propagate managed exceptions across WinRT COM boundaries.
        }
        return 0;
    }

    // ---- Manual COM/WinRT VTable Calls (verified against Windows SDK 10.0.26100.0) ----

    private static int ComQueryInterface(nint obj, Guid* riid, nint* ppv)
    {
        var vtbl = *(nint**)obj;
        return ((delegate* unmanaged[Stdcall]<nint, Guid*, nint*, int>)vtbl[0])(obj, riid, ppv);
    }

    private static void ComRelease(ref nint obj)
    {
        if (obj == 0) return;
        var ptr = obj;
        obj = 0;
        var vtbl = *(nint**)ptr;
        _ = ((delegate* unmanaged[Stdcall]<nint, uint>)vtbl[2])(ptr);
    }

    private static int ToastManagerCreateNotifierWithId(nint mgr, nint appId, nint* notifier)
    {
        var vtbl = *(nint**)mgr;
        return ((delegate* unmanaged[Stdcall]<nint, nint, nint*, int>)vtbl[7])(mgr, appId, notifier);
    }

    private static int ToastManagerGetTemplateContent(nint mgr, int templateType, nint* xmlDoc)
    {
        var vtbl = *(nint**)mgr;
        return ((delegate* unmanaged[Stdcall]<nint, int, nint*, int>)vtbl[8])(mgr, templateType, xmlDoc);
    }

    private static int ToastManager2GetHistory(nint mgr2, nint* history)
    {
        var vtbl = *(nint**)mgr2;
        return ((delegate* unmanaged[Stdcall]<nint, nint*, int>)vtbl[6])(mgr2, history);
    }

    private static int XmlDocumentLoadXml(nint xmlDocIo, nint xmlHString)
    {
        var vtbl = *(nint**)xmlDocIo;
        return ((delegate* unmanaged[Stdcall]<nint, nint, int>)vtbl[6])(xmlDocIo, xmlHString);
    }

    private static int ToastFactoryCreate(nint factory, nint xmlDoc, nint* toast)
    {
        var vtbl = *(nint**)factory;
        return ((delegate* unmanaged[Stdcall]<nint, nint, nint*, int>)vtbl[6])(factory, xmlDoc, toast);
    }

    private static int ToastAddDismissed(nint toast, nint handler, long* token)
    {
        var vtbl = *(nint**)toast;
        return ((delegate* unmanaged[Stdcall]<nint, nint, long*, int>)vtbl[9])(toast, handler, token);
    }

    private static int ToastAddActivated(nint toast, nint handler, long* token)
    {
        var vtbl = *(nint**)toast;
        return ((delegate* unmanaged[Stdcall]<nint, nint, long*, int>)vtbl[11])(toast, handler, token);
    }

    private static int Toast2PutTag(nint toast2, nint tag)
    {
        var vtbl = *(nint**)toast2;
        return ((delegate* unmanaged[Stdcall]<nint, nint, int>)vtbl[6])(toast2, tag);
    }

    private static int Toast2PutGroup(nint toast2, nint group)
    {
        var vtbl = *(nint**)toast2;
        return ((delegate* unmanaged[Stdcall]<nint, nint, int>)vtbl[8])(toast2, group);
    }

    private static int ToastNotifierShow(nint notifier, nint toast)
    {
        var vtbl = *(nint**)notifier;
        return ((delegate* unmanaged[Stdcall]<nint, nint, int>)vtbl[6])(notifier, toast);
    }

    private static int ToastNotifierGetSetting(nint notifier, int* setting)
    {
        var vtbl = *(nint**)notifier;
        return ((delegate* unmanaged[Stdcall]<nint, int*, int>)vtbl[8])(notifier, setting);
    }

    private static int ToastHistoryRemoveGroupedTagWithId(nint history, nint tag, nint group, nint appId)
    {
        var vtbl = *(nint**)history;
        return ((delegate* unmanaged[Stdcall]<nint, nint, nint, nint, int>)vtbl[8])(history, tag, group, appId);
    }

    private static int ToastHistoryClearWithId(nint history, nint appId)
    {
        var vtbl = *(nint**)history;
        return ((delegate* unmanaged[Stdcall]<nint, nint, int>)vtbl[12])(history, appId);
    }

    private static int ToastActivatedGetArguments(nint args, nint* hstr)
    {
        var vtbl = *(nint**)args;
        return ((delegate* unmanaged[Stdcall]<nint, nint*, int>)vtbl[6])(args, hstr);
    }

    private static int ToastDismissedGetReason(nint args, int* reason)
    {
        var vtbl = *(nint**)args;
        return ((delegate* unmanaged[Stdcall]<nint, int*, int>)vtbl[6])(args, reason);
    }

    private static nint CreateHString(string text)
    {
        nint hs = 0;
        fixed (char* p = text)
        {
            _ = WindowsCreateString(p, (uint)text.Length, &hs);
        }
        return hs;
    }

    private static void DeleteHString(nint hstring)
    {
        if (hstring != 0)
        {
            _ = WindowsDeleteString(hstring);
        }
    }

    private static string? ReadHString(nint hstring)
    {
        if (hstring == 0) return null;
        uint len = 0;
        var ptr = WindowsGetStringRawBuffer(hstring, &len);
        return ptr == null ? null : new string(ptr, 0, (int)len);
    }

    [LibraryImport("combase.dll")]
    private static partial int RoInitialize(uint initType);

    [LibraryImport("combase.dll")]
    private static partial int RoGetActivationFactory(nint activatableClassId, Guid* iid, nint* factory);

    [LibraryImport("combase.dll")]
    private static partial int WindowsCreateString(char* sourceString, uint length, nint* hstring);

    [LibraryImport("combase.dll")]
    private static partial int WindowsDeleteString(nint hstring);

    [LibraryImport("combase.dll")]
    private static partial char* WindowsGetStringRawBuffer(nint hstring, uint* length);

    [LibraryImport("shell32.dll")]
    private static partial int SetCurrentProcessExplicitAppUserModelID(char* appId);

    [LibraryImport("advapi32.dll")]
    private static partial int RegCreateKeyExW(
        uint hKey, char* lpSubKey, uint reserved, char* lpClass, uint dwOptions,
        uint samDesired, nint lpSecurityAttributes, nint* phkResult, uint* lpdwDisposition);

    [LibraryImport("advapi32.dll")]
    private static partial int RegSetValueExW(
        nint hKey, char* lpValueName, uint reserved, uint dwType, void* lpData, uint cbData);

    [LibraryImport("advapi32.dll")]
    private static partial int RegCloseKey(nint hKey);
}
