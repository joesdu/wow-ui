using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Microsoft.Win32;
using WowUI.Platform.Abstractions;

namespace WowUI.Platform.Desktop;

/// <summary>
/// Pure Native-AOT Windows Edge WebView2 host invoking <c>EmbeddedBrowserWebView.dll</c> / <c>WebView2Loader.dll</c>
/// through <c>[LibraryImport]</c>, raw COM vtables, and <c>[UnmanagedCallersOnly]</c> callbacks (zero third-party
/// NuGet packages, zero <c>[ComImport]</c>, zero reflection, zero IL2xxx/IL3xxx warnings).
/// </summary>
public sealed unsafe partial class Win32WebView2Service(nint parentWindowHwnd) : IWebViewService
{
    private const string EdgeWebView2ClientGuid = "{F3017226-FE2A-4295-8BDF-00C3A9A7E4C5}";
    private const uint WsChild = 0x40000000u;
    private const uint WsVisible = 0x10000000u;
    private const uint WsClipSiblings = 0x04000000u;
    private const uint WsClipChildren = 0x02000000u;
    private const int SwHide = 0;
    private const int SwShowNoActivate = 4;
    private const uint SwpNoZOrder = 0x0004u;
    private const uint SwpNoActivate = 0x0010u;

    private static readonly Guid IidIUnknown = new("00000000-0000-0000-C000-000000000046");
    private static readonly Guid IidIAgileObject = new("94EA2B94-E9CC-49E0-C0FF-EE64CA8F5B90");
    private static readonly Guid IidICoreWebView2_3 = new("A0D6DF20-3B92-416D-AA0C-437A9C727857");
    private static readonly Guid IidICoreWebView2Settings2 = new("EE9A0F68-F46C-4E32-AC23-EF8CAC224D2A");

    // Exact WebView2.idl single-method callback handler interface IIDs
    private static readonly Guid IidEnvCompletedHandler = new("4E8A3389-C9D8-4BD2-B6B5-124FEE6CC14D");
    private static readonly Guid IidControllerCompletedHandler = new("6C4819F3-C9B7-4260-8127-C9F5BDE7F68C");
    private static readonly Guid IidExecuteScriptCompletedHandler = new("49511172-CC67-4BCA-9923-137112F4C4CC");
    private static readonly Guid IidAddScriptCompletedHandler = new("B99369F3-9B11-47B5-BC6F-8E7895FCEA17");
    private static readonly Guid IidNavigationStartingHandler = new("9ADBE429-F36D-432B-9DDC-F8881FBD76E3");
    private static readonly Guid IidNavigationCompletedHandler = new("D33A35BF-1C49-4F98-93AB-006E0533FE1C");
    private static readonly Guid IidSourceChangedHandler = new("3C067F9F-5388-4772-8B48-79F7EF1AB37C");
    private static readonly Guid IidHistoryChangedHandler = new("C79A420C-EFD9-4058-9295-3E8B4BCAB645");
    private static readonly Guid IidDocumentTitleChangedHandler = new("F5F2B923-953E-4042-9F95-F3A118E1AFD4");
    private static readonly Guid IidWebMessageReceivedHandler = new("57213F19-00E6-49FA-8E07-898EA01ECBD2");
    private static readonly Guid IidWebResourceRequestedHandler = new("AB00B74C-15F1-4646-80E8-E76341D25D71");
    private static readonly Guid IidMoveFocusRequestedHandler = new("69035451-6DC7-4CB8-9BCE-B2BD70AD289F");

    private static nint s_embeddedDllHandle;
    private static string? s_detectedVersion;
    private static string? s_detectedDllPath;
    private static bool s_probed;
    private static readonly Lock ProbeLock = new();

    private readonly nint _parentHwnd = parentWindowHwnd;

    public WebViewCapabilities Capabilities => OperatingSystem.IsWindows()
        ? ProbeCapabilities(_parentHwnd != 0)
        : UnsupportedWebViewService.Instance.Capabilities;

    /// <summary>Probes the installed Microsoft Edge WebView2 Evergreen Runtime on Windows.</summary>
    public static WebViewCapabilities ProbeCapabilities(bool hasValidParentWindow = true)
    {
        if (!OperatingSystem.IsWindows())
        {
            return UnsupportedWebViewService.Instance.Capabilities;
        }

        EnsureProbed();
        if (string.IsNullOrEmpty(s_detectedDllPath))
        {
            return new WebViewCapabilities(
                IsSupported: false,
                EngineName: "WebView2",
                EngineVersion: null,
                UnavailableReason: "Microsoft Edge WebView2 Evergreen Runtime was not found on this Windows machine.");
        }

        if (!hasValidParentWindow)
        {
            return new WebViewCapabilities(
                IsSupported: false,
                EngineName: "WebView2",
                EngineVersion: s_detectedVersion,
                UnavailableReason: "WebView2 requires a live Win32 parent HWND (use InMemoryWebViewService in headless sessions).");
        }

        return new WebViewCapabilities(
            IsSupported: true,
            EngineName: "Edge WebView2",
            EngineVersion: s_detectedVersion);
    }

    public IWebViewController CreateController(WebViewCreationOptions? options = null)
    {
        if (!OperatingSystem.IsWindows() || _parentHwnd == 0)
        {
            return new UnsupportedWebViewService(Capabilities.UnavailableReason).CreateController(options);
        }

        EnsureProbed();
        if (s_embeddedDllHandle == 0)
        {
            return new UnsupportedWebViewService(Capabilities.UnavailableReason).CreateController(options);
        }

        return new Win32WebView2Controller(_parentHwnd, s_embeddedDllHandle, options ?? new WebViewCreationOptions());
    }

    [SupportedOSPlatform("windows")]
    private static void EnsureProbed()
    {
        lock (ProbeLock)
        {
            if (s_probed) return;
            s_probed = true;

            var archFolder = RuntimeInformation.ProcessArchitecture switch
            {
                Architecture.Arm64 => "arm64",
                Architecture.X86 => "x86",
                _ => "x64"
            };

            string[] subKeys =
            [
                $@"SOFTWARE\WOW6432Node\Microsoft\EdgeUpdate\Clients\{EdgeWebView2ClientGuid}",
                $@"SOFTWARE\Microsoft\EdgeUpdate\Clients\{EdgeWebView2ClientGuid}"
            ];

            foreach (var root in new[] { Registry.LocalMachine, Registry.CurrentUser })
            {
                foreach (var sk in subKeys)
                {
                    try
                    {
                        using var key = root.OpenSubKey(sk);
                        var pv = key?.GetValue("pv") as string;
                        var loc = key?.GetValue("location") as string;
                        if (string.IsNullOrWhiteSpace(pv) || pv == "0.0.0.0" || string.IsNullOrWhiteSpace(loc))
                        {
                            continue;
                        }

                        var candidate = Path.Combine(loc, pv, "EBWebView", archFolder, "EmbeddedBrowserWebView.dll");
                        if (File.Exists(candidate) && NativeLibrary.TryLoad(candidate, out var handle))
                        {
                            s_detectedVersion = pv;
                            s_detectedDllPath = candidate;
                            s_embeddedDllHandle = handle;
                            return;
                        }
                    }
                    catch (Exception)
                    {
                        // Ignore inaccessible registry hives and try next location.
                    }
                }
            }
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Win32Rect
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct EventRegistrationToken
    {
        public long Value;
    }

    /// <summary>Native AOT raw COM callback wrapper exposing <c>IUnknown</c> + single <c>Invoke</c> slot [3].</summary>
    [StructLayout(LayoutKind.Sequential)]
    private struct ComCallbackHeader
    {
        public nint* Vtbl;
        public GCHandle TargetHandle;
        public int RefCount;
        public int CallbackKind;
    }

    private enum CallbackKindId : int
    {
        EnvCompleted = 1,
        ControllerCompleted = 2,
        ExecuteScriptCompleted = 3,
        AddInitScriptCompleted = 4,
        NavigationStarting = 5,
        NavigationCompleted = 6,
        SourceChanged = 7,
        HistoryChanged = 8,
        DocumentTitleChanged = 9,
        WebMessageReceived = 10,
        WebResourceRequested = 11,
        MoveFocusRequested = 12
    }

    private static readonly nint* s_vtbl2Args = AllocateCallbackVtbl(isHResultFirst: false);
    private static readonly nint* s_vtblHResultPtr = AllocateCallbackVtbl(isHResultFirst: true);
    private static readonly nint* s_vtblHResultStr = AllocateScriptStringVtbl();

    private static nint* AllocateCallbackVtbl(bool isHResultFirst)
    {
        var vtbl = (nint*)NativeMemory.AllocZeroed(4, (nuint)sizeof(nint));
        vtbl[0] = (nint)(delegate* unmanaged[Stdcall]<ComCallbackHeader*, Guid*, void**, int>)&ComQueryInterface;
        vtbl[1] = (nint)(delegate* unmanaged[Stdcall]<ComCallbackHeader*, uint>)&ComAddRef;
        vtbl[2] = (nint)(delegate* unmanaged[Stdcall]<ComCallbackHeader*, uint>)&ComRelease;
        vtbl[3] = isHResultFirst
            ? (nint)(delegate* unmanaged[Stdcall]<ComCallbackHeader*, int, void*, int>)&ComInvokeHResultPtr
            : (nint)(delegate* unmanaged[Stdcall]<ComCallbackHeader*, void*, void*, int>)&ComInvokeTwoPtrs;
        return vtbl;
    }

    private static nint* AllocateScriptStringVtbl()
    {
        var vtbl = (nint*)NativeMemory.AllocZeroed(4, (nuint)sizeof(nint));
        vtbl[0] = (nint)(delegate* unmanaged[Stdcall]<ComCallbackHeader*, Guid*, void**, int>)&ComQueryInterface;
        vtbl[1] = (nint)(delegate* unmanaged[Stdcall]<ComCallbackHeader*, uint>)&ComAddRef;
        vtbl[2] = (nint)(delegate* unmanaged[Stdcall]<ComCallbackHeader*, uint>)&ComRelease;
        vtbl[3] = (nint)(delegate* unmanaged[Stdcall]<ComCallbackHeader*, int, char*, int>)&ComInvokeHResultString;
        return vtbl;
    }

    private static ComCallbackHeader* CreateComCallback(object target, CallbackKindId kind, nint* vtbl)
    {
        var mem = (ComCallbackHeader*)NativeMemory.AllocZeroed(1, (nuint)sizeof(ComCallbackHeader));
        mem->Vtbl = vtbl;
        mem->TargetHandle = GCHandle.Alloc(target);
        mem->RefCount = 1;
        mem->CallbackKind = (int)kind;
        return mem;
    }

    private static void ReleaseManagedComCallback(ref ComCallbackHeader* ptr)
    {
        var p = ptr;
        if (p == null) return;
        ptr = null;
        ReleaseComObject(p);
    }

    private static void ReleaseComObject(void* unk)
    {
        if (unk == null) return;
        var vtbl = *(nint**)unk;
        var release = (delegate* unmanaged[Stdcall]<void*, uint>)vtbl[2];
        _ = release(unk);
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static int ComQueryInterface(ComCallbackHeader* self, Guid* riid, void** ppv)
    {
        if (ppv == null) return unchecked((int)0x80004003); // E_POINTER
        *ppv = null;
        if (self == null || riid == null) return unchecked((int)0x80070057); // E_INVALIDARG

        var requested = *riid;
        if (requested == IidIUnknown
            || requested == IidIAgileObject
            || requested == GetExpectedCallbackIid((CallbackKindId)self->CallbackKind))
        {
            *ppv = self;
            _ = Interlocked.Increment(ref self->RefCount);
            return 0; // S_OK
        }

        return unchecked((int)0x80004002); // E_NOINTERFACE
    }

    private static Guid GetExpectedCallbackIid(CallbackKindId kind) => kind switch
    {
        CallbackKindId.EnvCompleted => IidEnvCompletedHandler,
        CallbackKindId.ControllerCompleted => IidControllerCompletedHandler,
        CallbackKindId.ExecuteScriptCompleted => IidExecuteScriptCompletedHandler,
        CallbackKindId.AddInitScriptCompleted => IidAddScriptCompletedHandler,
        CallbackKindId.NavigationStarting => IidNavigationStartingHandler,
        CallbackKindId.NavigationCompleted => IidNavigationCompletedHandler,
        CallbackKindId.SourceChanged => IidSourceChangedHandler,
        CallbackKindId.HistoryChanged => IidHistoryChangedHandler,
        CallbackKindId.DocumentTitleChanged => IidDocumentTitleChangedHandler,
        CallbackKindId.WebMessageReceived => IidWebMessageReceivedHandler,
        CallbackKindId.WebResourceRequested => IidWebResourceRequestedHandler,
        CallbackKindId.MoveFocusRequested => IidMoveFocusRequestedHandler,
        _ => IidIUnknown
    };

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static uint ComAddRef(ComCallbackHeader* self)
        => (uint)Interlocked.Increment(ref self->RefCount);

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static uint ComRelease(ComCallbackHeader* self)
    {
        var next = Interlocked.Decrement(ref self->RefCount);
        if (next <= 0)
        {
            if (self->TargetHandle.IsAllocated)
            {
                self->TargetHandle.Free();
            }
            NativeMemory.Free(self);
            return 0;
        }
        return (uint)next;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static int ComInvokeHResultPtr(ComCallbackHeader* self, int hr, void* resultPtr)
    {
        if (!OperatingSystem.IsWindows())
        {
            return 0;
        }

        if (!self->TargetHandle.IsAllocated || self->TargetHandle.Target is not Win32WebView2Controller ctrl)
        {
            return 0;
        }

        switch ((CallbackKindId)self->CallbackKind)
        {
            case CallbackKindId.EnvCompleted:
                ctrl.OnEnvironmentCreated(hr, resultPtr);
                break;
            case CallbackKindId.ControllerCompleted:
                ctrl.OnControllerCreated(hr, resultPtr);
                break;
        }
        return 0;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static int ComInvokeHResultString(ComCallbackHeader* self, int hr, char* strPtr)
    {
        if (!self->TargetHandle.IsAllocated || self->TargetHandle.Target is not TaskCompletionSource<string> tcs)
        {
            return 0;
        }

        if (hr < 0)
        {
            tcs.TrySetException(Marshal.GetExceptionForHR(hr) ?? new InvalidOperationException($"WebView2 script operation failed (0x{hr:X8})."));
        }
        else
        {
            var str = strPtr != null ? new string(strPtr) : string.Empty;
            tcs.TrySetResult(str);
        }
        return 0;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static int ComInvokeTwoPtrs(ComCallbackHeader* self, void* sender, void* args)
    {
        if (!OperatingSystem.IsWindows())
        {
            return 0;
        }

        if (!self->TargetHandle.IsAllocated || self->TargetHandle.Target is not Win32WebView2Controller ctrl)
        {
            return 0;
        }

        ctrl.OnNativeEvent((CallbackKindId)self->CallbackKind, sender, args);
        return 0;
    }

    [SupportedOSPlatform("windows")]
    private sealed class Win32WebView2Controller : IWebViewController
    {
        private readonly nint _parentHwnd;
        private readonly nint _dllHandle;
        private readonly WebViewCreationOptions _options;
        private readonly Queue<Action> _pendingActions = [];

        private nint _hostChildHwnd;
        private void* _environment;
        private void* _controller;
        private void* _coreWebView;

        private ComCallbackHeader* _envCreatedCb;
        private ComCallbackHeader* _ctrlCreatedCb;
        private ComCallbackHeader* _navStartingCb;
        private ComCallbackHeader* _navCompletedCb;
        private ComCallbackHeader* _sourceChangedCb;
        private ComCallbackHeader* _historyChangedCb;
        private ComCallbackHeader* _titleChangedCb;
        private ComCallbackHeader* _webMessageCb;
        private ComCallbackHeader* _webResourceCb;
        private ComCallbackHeader* _moveFocusCb;

        private EventRegistrationToken _tokNavStarting;
        private EventRegistrationToken _tokNavCompleted;
        private EventRegistrationToken _tokSourceChanged;
        private EventRegistrationToken _tokHistoryChanged;
        private EventRegistrationToken _tokTitleChanged;
        private EventRegistrationToken _tokWebMessage;
        private EventRegistrationToken _tokWebResource;
        private EventRegistrationToken _tokMoveFocus;

        private bool _hasWebResourceHook;

        public Win32WebView2Controller(nint parentHwnd, nint dllHandle, WebViewCreationOptions options)
        {
            _parentHwnd = parentHwnd;
            _dllHandle = dllHandle;
            _options = options;
            PhysicalBounds = (0, 0, 320, 200);
            InitializeNativeHost();
        }

        public bool IsInitialized { get; private set; }
        public bool IsDisposed { get; private set; }
        public bool IsAirspaceOccluded { get; private set; }
        public string Source { get; private set; } = string.Empty;
        public string DocumentTitle { get; private set; } = string.Empty;
        public bool CanGoBack { get; private set; }
        public bool CanGoForward { get; private set; }
        public (int X, int Y, int Width, int Height) PhysicalBounds { get; private set; }

        public event Action? Initialized;
        public event Action<WebViewNavigationStartingArgs>? NavigationStarting;
        public event Action<WebViewNavigationCompletedArgs>? NavigationCompleted;
        public event Action<string>? SourceChanged;
        public event Action<string>? DocumentTitleChanged;
        public event Action<WebViewMessageReceivedArgs>? WebMessageReceived;
        public event Action<WebViewMessageRejectedArgs>? WebMessageRejected;
        public event Action<WebViewFocusReason>? MoveFocusOutRequested;

        private void InitializeNativeHost()
        {
            fixed (char* pClass = "STATIC")
            {
                _hostChildHwnd = CreateWindowExW(
                    0,
                    pClass,
                    null,
                    WsChild | WsVisible | WsClipChildren | WsClipSiblings,
                    0,
                    0,
                    Math.Max(1, PhysicalBounds.Width),
                    Math.Max(1, PhysicalBounds.Height),
                    _parentHwnd,
                    0,
                    0,
                    0);
            }

            if (_hostChildHwnd == 0)
            {
                return;
            }

            if (!NativeLibrary.TryGetExport(_dllHandle, "CreateWebViewEnvironmentWithOptionsInternal", out var procAddr) || procAddr == 0)
            {
                return;
            }

            var userDataDir = !string.IsNullOrWhiteSpace(_options.UserDataFolder)
                ? _options.UserDataFolder!
                : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "WowUI", "WebView2", "Default");
            Directory.CreateDirectory(userDataDir);

            _envCreatedCb = CreateComCallback(this, CallbackKindId.EnvCompleted, s_vtblHResultPtr);
            var createEnv = (delegate* unmanaged[Stdcall]<byte, int, char*, void*, ComCallbackHeader*, int>)procAddr;

            int hr;
            fixed (char* pUserData = userDataDir)
            {
                hr = createEnv(1, 0, pUserData, null, _envCreatedCb);
            }

            if (hr < 0)
            {
                ReleaseManagedComCallback(ref _envCreatedCb);
            }
        }

        internal void OnEnvironmentCreated(int hr, void* envPtr)
        {
            ReleaseManagedComCallback(ref _envCreatedCb);
            if (IsDisposed || hr < 0 || envPtr == null || _hostChildHwnd == 0)
            {
                return;
            }

            _environment = envPtr;
            AddRefComObject(_environment);

            // ICoreWebView2Environment::CreateCoreWebView2Controller is slot [3]
            _ctrlCreatedCb = CreateComCallback(this, CallbackKindId.ControllerCompleted, s_vtblHResultPtr);
            var vtbl = *(nint**)_environment;
            var createCtrl = (delegate* unmanaged[Stdcall]<void*, nint, ComCallbackHeader*, int>)vtbl[3];
            var cHr = createCtrl(_environment, _hostChildHwnd, _ctrlCreatedCb);
            if (cHr < 0)
            {
                ReleaseManagedComCallback(ref _ctrlCreatedCb);
            }
        }

        internal void OnControllerCreated(int hr, void* ctrlPtr)
        {
            ReleaseManagedComCallback(ref _ctrlCreatedCb);
            if (IsDisposed || hr < 0 || ctrlPtr == null)
            {
                return;
            }

            _controller = ctrlPtr;
            AddRefComObject(_controller);

            var ctrlVtbl = *(nint**)_controller;
            // ICoreWebView2Controller::get_CoreWebView2 is slot [25]
            void* webView = null;
            var getCore = (delegate* unmanaged[Stdcall]<void*, void**, int>)ctrlVtbl[25];
            if (getCore(_controller, &webView) < 0 || webView == null)
            {
                return;
            }

            _coreWebView = webView;
            ConfigureSettings();
            RegisterEvents();
            ApplyNativeBoundsAndVisibility();

            IsInitialized = true;
            while (_pendingActions.Count > 0)
            {
                var act = _pendingActions.Dequeue();
                act();
            }
            Initialized?.Invoke();
        }

        private void ConfigureSettings()
        {
            if (_coreWebView == null) return;
            var wvVtbl = *(nint**)_coreWebView;
            // ICoreWebView2::get_Settings is slot [3]
            void* settings = null;
            var getSettings = (delegate* unmanaged[Stdcall]<void*, void**, int>)wvVtbl[3];
            if (getSettings(_coreWebView, &settings) < 0 || settings == null)
            {
                return;
            }

            try
            {
                var sVtbl = *(nint**)settings;
                var putScript = (delegate* unmanaged[Stdcall]<void*, int, int>)sVtbl[4]; // put_IsScriptEnabled
                var putWebMsg = (delegate* unmanaged[Stdcall]<void*, int, int>)sVtbl[6]; // put_IsWebMessageEnabled
                var putDevTools = (delegate* unmanaged[Stdcall]<void*, int, int>)sVtbl[12]; // put_AreDevToolsEnabled
                var putCtxMenu = (delegate* unmanaged[Stdcall]<void*, int, int>)sVtbl[14]; // put_AreDefaultContextMenusEnabled
                var putErrPage = (delegate* unmanaged[Stdcall]<void*, int, int>)sVtbl[20]; // put_IsBuiltInErrorPageEnabled

                _ = putScript(settings, 1);
                _ = putWebMsg(settings, 1);
                _ = putDevTools(settings, _options.EnableDevTools ? 1 : 0);
                _ = putCtxMenu(settings, _options.EnableDefaultContextMenu ? 1 : 0);
                _ = putErrPage(settings, _options.EnableBuiltInErrorPage ? 1 : 0);

                if (!string.IsNullOrWhiteSpace(_options.CustomUserAgent))
                {
                    var iid2 = IidICoreWebView2Settings2;
                    void* settings2 = null;
                    var qi = (delegate* unmanaged[Stdcall]<void*, Guid*, void**, int>)sVtbl[0];
                    if (qi(settings, &iid2, &settings2) >= 0 && settings2 != null)
                    {
                        try
                        {
                            var s2Vtbl = *(nint**)settings2;
                            // ICoreWebView2Settings2::put_UserAgent is slot [22] (after 21 slots 0..20 of IUnknown+Settings)
                            var putUa = (delegate* unmanaged[Stdcall]<void*, char*, int>)s2Vtbl[22];
                            fixed (char* pUa = _options.CustomUserAgent)
                            {
                                _ = putUa(settings2, pUa);
                            }
                        }
                        finally
                        {
                            ReleaseComObject(settings2);
                        }
                    }
                }
            }
            finally
            {
                ReleaseComObject(settings);
            }

            if (_options.VirtualHostMappings is { Count: > 0 } mappings)
            {
                var iidWv3 = IidICoreWebView2_3;
                void* webView3 = null;
                var qiWv3 = (delegate* unmanaged[Stdcall]<void*, Guid*, void**, int>)wvVtbl[0];
                if (qiWv3(_coreWebView, &iidWv3, &webView3) >= 0 && webView3 != null)
                {
                    try
                    {
                        var wv3Vtbl = *(nint**)webView3;
                        // ICoreWebView2_3::SetVirtualHostNameToFolderMapping is slot [71]
                        var setMapping = (delegate* unmanaged[Stdcall]<void*, char*, char*, int, int>)wv3Vtbl[71];
                        for (var i = 0; i < mappings.Count; i++)
                        {
                            var m = mappings[i];
                            if (string.IsNullOrWhiteSpace(m.HostName) || string.IsNullOrWhiteSpace(m.FolderPath)) continue;
                            fixed (char* pHost = m.HostName)
                            fixed (char* pFolder = m.FolderPath)
                            {
                                _ = setMapping(webView3, pHost, pFolder, 1 /* COREWEBVIEW2_HOST_RESOURCE_ACCESS_KIND_ALLOW */);
                            }
                        }
                    }
                    finally
                    {
                        ReleaseComObject(webView3);
                    }
                }
            }
        }

        private void RegisterEvents()
        {
            if (_coreWebView == null || _controller == null) return;
            var wvVtbl = *(nint**)_coreWebView;
            var ctrlVtbl = *(nint**)_controller;

            _navStartingCb = CreateComCallback(this, CallbackKindId.NavigationStarting, s_vtbl2Args);
            _navCompletedCb = CreateComCallback(this, CallbackKindId.NavigationCompleted, s_vtbl2Args);
            _sourceChangedCb = CreateComCallback(this, CallbackKindId.SourceChanged, s_vtbl2Args);
            _historyChangedCb = CreateComCallback(this, CallbackKindId.HistoryChanged, s_vtbl2Args);
            _titleChangedCb = CreateComCallback(this, CallbackKindId.DocumentTitleChanged, s_vtbl2Args);
            _webMessageCb = CreateComCallback(this, CallbackKindId.WebMessageReceived, s_vtbl2Args);
            _moveFocusCb = CreateComCallback(this, CallbackKindId.MoveFocusRequested, s_vtbl2Args);

            fixed (EventRegistrationToken* pNavStart = &_tokNavStarting)
            fixed (EventRegistrationToken* pNavComp = &_tokNavCompleted)
            fixed (EventRegistrationToken* pSrcChg = &_tokSourceChanged)
            fixed (EventRegistrationToken* pHistChg = &_tokHistoryChanged)
            fixed (EventRegistrationToken* pTitleChg = &_tokTitleChanged)
            fixed (EventRegistrationToken* pWebMsg = &_tokWebMessage)
            fixed (EventRegistrationToken* pMoveFocus = &_tokMoveFocus)
            {
                _ = ((delegate* unmanaged[Stdcall]<void*, ComCallbackHeader*, EventRegistrationToken*, int>)wvVtbl[7])(_coreWebView, _navStartingCb, pNavStart);
                _ = ((delegate* unmanaged[Stdcall]<void*, ComCallbackHeader*, EventRegistrationToken*, int>)wvVtbl[15])(_coreWebView, _navCompletedCb, pNavComp);
                _ = ((delegate* unmanaged[Stdcall]<void*, ComCallbackHeader*, EventRegistrationToken*, int>)wvVtbl[11])(_coreWebView, _sourceChangedCb, pSrcChg);
                _ = ((delegate* unmanaged[Stdcall]<void*, ComCallbackHeader*, EventRegistrationToken*, int>)wvVtbl[13])(_coreWebView, _historyChangedCb, pHistChg);
                _ = ((delegate* unmanaged[Stdcall]<void*, ComCallbackHeader*, EventRegistrationToken*, int>)wvVtbl[46])(_coreWebView, _titleChangedCb, pTitleChg);
                _ = ((delegate* unmanaged[Stdcall]<void*, ComCallbackHeader*, EventRegistrationToken*, int>)wvVtbl[34])(_coreWebView, _webMessageCb, pWebMsg);
                _ = ((delegate* unmanaged[Stdcall]<void*, ComCallbackHeader*, EventRegistrationToken*, int>)ctrlVtbl[13])(_controller, _moveFocusCb, pMoveFocus);
            }

            if (_options.ResourceRequestHandler is not null)
            {
                // AddWebResourceRequestedFilter (slot [57]) + add_WebResourceRequested (slot [55])
                var addFilter = (delegate* unmanaged[Stdcall]<void*, char*, int, int>)wvVtbl[57];
                fixed (char* pAll = "*")
                {
                    _ = addFilter(_coreWebView, pAll, 0 /* COREWEBVIEW2_WEB_RESOURCE_CONTEXT_ALL */);
                }

                _webResourceCb = CreateComCallback(this, CallbackKindId.WebResourceRequested, s_vtbl2Args);
                fixed (EventRegistrationToken* pWebRes = &_tokWebResource)
                {
                    _ = ((delegate* unmanaged[Stdcall]<void*, ComCallbackHeader*, EventRegistrationToken*, int>)wvVtbl[55])(_coreWebView, _webResourceCb, pWebRes);
                }
                _hasWebResourceHook = true;
            }
        }

        internal void OnNativeEvent(CallbackKindId kind, void* sender, void* args)
        {
            _ = sender;
            if (IsDisposed || _coreWebView == null) return;

            switch (kind)
            {
                case CallbackKindId.NavigationStarting when args != null:
                {
                    var aVtbl = *(nint**)args;
                    var uri = ReadCoTaskString(args, aVtbl[3]);
                    int userInit = 0, redirected = 0;
                    _ = ((delegate* unmanaged[Stdcall]<void*, int*, int>)aVtbl[4])(args, &userInit);
                    _ = ((delegate* unmanaged[Stdcall]<void*, int*, int>)aVtbl[5])(args, &redirected);

                    var canonicalUri = WebViewOriginGuard.RestoreCanonicalAppUri(uri);
                    var ev = new WebViewNavigationStartingArgs(canonicalUri, userInit != 0, redirected != 0);
                    NavigationStarting?.Invoke(ev);
                    if (ev.Cancel)
                    {
                        _ = ((delegate* unmanaged[Stdcall]<void*, int, int>)aVtbl[9])(args, 1); // put_Cancel(TRUE)
                    }
                    break;
                }

                case CallbackKindId.SourceChanged:
                {
                    var wvVtbl = *(nint**)_coreWebView;
                    Source = WebViewOriginGuard.RestoreCanonicalAppUri(ReadCoTaskString(_coreWebView, wvVtbl[4]));
                    RefreshHistoryFlags(wvVtbl);
                    SourceChanged?.Invoke(Source);
                    break;
                }

                case CallbackKindId.HistoryChanged:
                {
                    var wvVtbl = *(nint**)_coreWebView;
                    RefreshHistoryFlags(wvVtbl);
                    break;
                }

                case CallbackKindId.DocumentTitleChanged:
                {
                    var wvVtbl = *(nint**)_coreWebView;
                    DocumentTitle = ReadCoTaskString(_coreWebView, wvVtbl[48]);
                    DocumentTitleChanged?.Invoke(DocumentTitle);
                    break;
                }

                case CallbackKindId.NavigationCompleted when args != null:
                {
                    var wvVtbl = *(nint**)_coreWebView;
                    Source = WebViewOriginGuard.RestoreCanonicalAppUri(ReadCoTaskString(_coreWebView, wvVtbl[4]));
                    DocumentTitle = ReadCoTaskString(_coreWebView, wvVtbl[48]);
                    RefreshHistoryFlags(wvVtbl);

                    var aVtbl = *(nint**)args;
                    int isSuccess = 0, webErr = 0;
                    _ = ((delegate* unmanaged[Stdcall]<void*, int*, int>)aVtbl[3])(args, &isSuccess);
                    _ = ((delegate* unmanaged[Stdcall]<void*, int*, int>)aVtbl[4])(args, &webErr);
                    NavigationCompleted?.Invoke(new WebViewNavigationCompletedArgs(
                        Source,
                        isSuccess != 0,
                        webErr,
                        isSuccess != 0 ? null : $"Navigation failed (WebErrorStatus={webErr})."));
                    break;
                }

                case CallbackKindId.WebMessageReceived when args != null:
                {
                    var aVtbl = *(nint**)args;
                    var rawSource = ReadCoTaskString(args, aVtbl[3]); // get_Source
                    var canonicalSource = WebViewOriginGuard.RestoreCanonicalAppUri(rawSource);

                    if (!WebViewOriginGuard.IsOriginAuthorized(canonicalSource, _options, out var normOrigin))
                    {
                        WebMessageRejected?.Invoke(new WebViewMessageRejectedArgs(
                            canonicalSource,
                            normOrigin,
                            $"Origin '{normOrigin}' is not authorized by AllowedMessageOrigins."));
                        return;
                    }

                    var jsonMsg = ReadCoTaskString(args, aVtbl[4]); // get_WebMessageAsJson
                    char* pStr = null;
                    string? strMsg = null;
                    if (((delegate* unmanaged[Stdcall]<void*, char**, int>)aVtbl[5])(args, &pStr) >= 0 && pStr != null)
                    {
                        strMsg = new string(pStr);
                        Marshal.FreeCoTaskMem((nint)pStr);
                    }

                    WebMessageReceived?.Invoke(new WebViewMessageReceivedArgs(canonicalSource, normOrigin, strMsg, jsonMsg));
                    break;
                }

                case CallbackKindId.WebResourceRequested when args != null && _options.ResourceRequestHandler is { } handler && _environment != null:
                {
                    var aVtbl = *(nint**)args;
                    void* req = null;
                    if (((delegate* unmanaged[Stdcall]<void*, void**, int>)aVtbl[3])(args, &req) < 0 || req == null)
                    {
                        return;
                    }

                    try
                    {
                        var rVtbl = *(nint**)req;
                        var rawUri = ReadCoTaskString(req, rVtbl[3]); // get_Uri
                        var method = ReadCoTaskString(req, rVtbl[5]); // get_Method
                        var canonicalUri = WebViewOriginGuard.RestoreCanonicalAppUri(rawUri);

                        var customResp = handler(new WebViewResourceRequest(canonicalUri, method));
                        if (customResp is null) return;

                        nint stream = 0;
                        fixed (byte* pBytes = customResp.ContentBytes)
                        {
                            stream = SHCreateMemStream(pBytes, (uint)customResp.ContentBytes.Length);
                        }

                        try
                        {
                            var envVtbl = *(nint**)_environment;
                            // ICoreWebView2Environment::CreateWebResourceResponse is slot [4]
                            var createResp = (delegate* unmanaged[Stdcall]<void*, nint, int, char*, char*, void**, int>)envVtbl[4];
                            var headersText = $"Content-Type: {customResp.ContentType}\r\nAccess-Control-Allow-Origin: *";
                            void* nativeResp = null;
                            fixed (char* pReason = customResp.ReasonPhrase)
                            fixed (char* pHeaders = headersText)
                            {
                                if (createResp(_environment, stream, customResp.StatusCode, pReason, pHeaders, &nativeResp) >= 0 && nativeResp != null)
                                {
                                    try
                                    {
                                        // ICoreWebView2WebResourceRequestedEventArgs::put_Response is slot [5]
                                        _ = ((delegate* unmanaged[Stdcall]<void*, void*, int>)aVtbl[5])(args, nativeResp);
                                    }
                                    finally
                                    {
                                        ReleaseComObject(nativeResp);
                                    }
                                }
                            }
                        }
                        finally
                        {
                            if (stream != 0) ReleaseComObject((void*)stream);
                        }
                    }
                    finally
                    {
                        ReleaseComObject(req);
                    }
                    break;
                }

                case CallbackKindId.MoveFocusRequested when args != null:
                {
                    var aVtbl = *(nint**)args;
                    int reason = 0;
                    _ = ((delegate* unmanaged[Stdcall]<void*, int*, int>)aVtbl[3])(args, &reason); // get_Reason
                    _ = ((delegate* unmanaged[Stdcall]<void*, int, int>)aVtbl[5])(args, 1); // put_Handled(TRUE)
                    var mapped = reason == 2 ? WebViewFocusReason.Previous : WebViewFocusReason.Next;
                    MoveFocusOutRequested?.Invoke(mapped);
                    break;
                }
            }
        }

        public void Navigate(string uri)
        {
            if (IsDisposed || string.IsNullOrWhiteSpace(uri)) return;
            var engineUri = WebViewOriginGuard.RewriteCustomAppUriForEngine(uri, out _);
            RunWhenReady(() =>
            {
                if (_coreWebView == null) return;
                var vtbl = *(nint**)_coreWebView;
                var nav = (delegate* unmanaged[Stdcall]<void*, char*, int>)vtbl[5]; // Navigate
                fixed (char* pUri = engineUri)
                {
                    _ = nav(_coreWebView, pUri);
                }
            });
        }

        public void NavigateToString(string html)
        {
            if (IsDisposed) return;
            var content = html ?? string.Empty;
            RunWhenReady(() =>
            {
                if (_coreWebView == null) return;
                var vtbl = *(nint**)_coreWebView;
                var navStr = (delegate* unmanaged[Stdcall]<void*, char*, int>)vtbl[6]; // NavigateToString
                fixed (char* pHtml = content)
                {
                    _ = navStr(_coreWebView, pHtml);
                }
            });
        }

        public bool GoBack()
        {
            if (IsDisposed || !IsInitialized || _coreWebView == null || !CanGoBack) return false;
            var vtbl = *(nint**)_coreWebView;
            return ((delegate* unmanaged[Stdcall]<void*, int>)vtbl[40])(_coreWebView) >= 0; // GoBack
        }

        public bool GoForward()
        {
            if (IsDisposed || !IsInitialized || _coreWebView == null || !CanGoForward) return false;
            var vtbl = *(nint**)_coreWebView;
            return ((delegate* unmanaged[Stdcall]<void*, int>)vtbl[41])(_coreWebView) >= 0; // GoForward
        }

        public void Reload()
        {
            if (IsDisposed) return;
            RunWhenReady(() =>
            {
                if (_coreWebView == null) return;
                var vtbl = *(nint**)_coreWebView;
                _ = ((delegate* unmanaged[Stdcall]<void*, int>)vtbl[31])(_coreWebView); // Reload
            });
        }

        public void Stop()
        {
            if (IsDisposed || !IsInitialized || _coreWebView == null) return;
            var vtbl = *(nint**)_coreWebView;
            _ = ((delegate* unmanaged[Stdcall]<void*, int>)vtbl[43])(_coreWebView); // Stop
        }

        public Task<string> EvaluateScriptAsync(string javascript, CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (IsDisposed) return Task.FromResult("null");

            var tcs = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
            RunWhenReady(() =>
            {
                if (_coreWebView == null)
                {
                    tcs.TrySetResult("null");
                    return;
                }

                var cb = CreateComCallback(tcs, CallbackKindId.ExecuteScriptCompleted, s_vtblHResultStr);
                var vtbl = *(nint**)_coreWebView;
                // ICoreWebView2::ExecuteScript is slot [29]
                var exec = (delegate* unmanaged[Stdcall]<void*, char*, ComCallbackHeader*, int>)vtbl[29];
                int hr;
                fixed (char* pJs = javascript ?? string.Empty)
                {
                    hr = exec(_coreWebView, pJs, cb);
                }
                ReleaseComObject(cb);
                if (hr < 0)
                {
                    tcs.TrySetException(Marshal.GetExceptionForHR(hr) ?? new InvalidOperationException($"ExecuteScript failed (0x{hr:X8})."));
                }
            });

            return cancellationToken.CanBeCanceled ? tcs.Task.WaitAsync(cancellationToken) : tcs.Task;
        }

        public Task<string> AddInitScriptAsync(string javascript, CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (IsDisposed) return Task.FromResult(string.Empty);

            var tcs = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
            RunWhenReady(() =>
            {
                if (_coreWebView == null)
                {
                    tcs.TrySetResult(string.Empty);
                    return;
                }

                var cb = CreateComCallback(tcs, CallbackKindId.AddInitScriptCompleted, s_vtblHResultStr);
                var vtbl = *(nint**)_coreWebView;
                // ICoreWebView2::AddScriptToExecuteOnDocumentCreated is slot [27]
                var addInit = (delegate* unmanaged[Stdcall]<void*, char*, ComCallbackHeader*, int>)vtbl[27];
                int hr;
                fixed (char* pJs = javascript ?? string.Empty)
                {
                    hr = addInit(_coreWebView, pJs, cb);
                }
                ReleaseComObject(cb);
                if (hr < 0)
                {
                    tcs.TrySetException(Marshal.GetExceptionForHR(hr) ?? new InvalidOperationException($"AddScriptToExecuteOnDocumentCreated failed (0x{hr:X8})."));
                }
            });

            return cancellationToken.CanBeCanceled ? tcs.Task.WaitAsync(cancellationToken) : tcs.Task;
        }

        public void RemoveInitScript(string scriptId)
        {
            if (IsDisposed || string.IsNullOrEmpty(scriptId)) return;
            RunWhenReady(() =>
            {
                if (_coreWebView == null) return;
                var vtbl = *(nint**)_coreWebView;
                // ICoreWebView2::RemoveScriptToExecuteOnDocumentCreated is slot [28]
                var rem = (delegate* unmanaged[Stdcall]<void*, char*, int>)vtbl[28];
                fixed (char* pId = scriptId)
                {
                    _ = rem(_coreWebView, pId);
                }
            });
        }

        public bool PostWebMessageAsString(string message)
        {
            if (IsDisposed) return false;
            var msg = message ?? string.Empty;
            if (!IsInitialized)
            {
                RunWhenReady(() => _ = PostWebMessageAsString(msg));
                return true;
            }
            if (_coreWebView == null) return false;
            var vtbl = *(nint**)_coreWebView;
            // ICoreWebView2::PostWebMessageAsString is slot [33]
            var post = (delegate* unmanaged[Stdcall]<void*, char*, int>)vtbl[33];
            fixed (char* pMsg = msg)
            {
                return post(_coreWebView, pMsg) >= 0;
            }
        }

        public bool PostWebMessageAsJson(string jsonMessage)
        {
            if (IsDisposed || string.IsNullOrWhiteSpace(jsonMessage)) return false;
            if (!IsInitialized)
            {
                RunWhenReady(() => _ = PostWebMessageAsJson(jsonMessage));
                return true;
            }
            if (_coreWebView == null) return false;
            var vtbl = *(nint**)_coreWebView;
            // ICoreWebView2::PostWebMessageAsJson is slot [32]
            var post = (delegate* unmanaged[Stdcall]<void*, char*, int>)vtbl[32];
            fixed (char* pJson = jsonMessage)
            {
                return post(_coreWebView, pJson) >= 0;
            }
        }

        public void UpdateBounds(float logicalX, float logicalY, float logicalWidth, float logicalHeight, float dpiScale)
        {
            if (IsDisposed) return;
            var scale = float.IsFinite(dpiScale) && dpiScale > 0f ? dpiScale : 1f;
            var px = (int)MathF.Round(logicalX * scale);
            var py = (int)MathF.Round(logicalY * scale);
            var pw = Math.Max(0, (int)MathF.Round(logicalWidth * scale));
            var ph = Math.Max(0, (int)MathF.Round(logicalHeight * scale));
            var next = (px, py, pw, ph);
            if (next == PhysicalBounds && _controller != null) return;

            PhysicalBounds = next;
            ApplyNativeBoundsAndVisibility();
        }

        public void SetAirspaceOccluded(bool occluded)
        {
            if (IsDisposed || IsAirspaceOccluded == occluded) return;
            IsAirspaceOccluded = occluded;
            ApplyNativeBoundsAndVisibility();
        }

        public void FocusWebView(WebViewFocusReason reason = WebViewFocusReason.Programmatic)
        {
            if (IsDisposed || !IsInitialized || _controller == null || IsAirspaceOccluded) return;
            var ctrlVtbl = *(nint**)_controller;
            // ICoreWebView2Controller::MoveFocus is slot [12]
            _ = ((delegate* unmanaged[Stdcall]<void*, int, int>)ctrlVtbl[12])(_controller, (int)reason);
        }

        public void Dispose()
        {
            if (IsDisposed) return;
            IsDisposed = true;
            _pendingActions.Clear();

            if (_coreWebView != null)
            {
                var wvVtbl = *(nint**)_coreWebView;
                _ = ((delegate* unmanaged[Stdcall]<void*, EventRegistrationToken, int>)wvVtbl[8])(_coreWebView, _tokNavStarting);
                _ = ((delegate* unmanaged[Stdcall]<void*, EventRegistrationToken, int>)wvVtbl[16])(_coreWebView, _tokNavCompleted);
                _ = ((delegate* unmanaged[Stdcall]<void*, EventRegistrationToken, int>)wvVtbl[12])(_coreWebView, _tokSourceChanged);
                _ = ((delegate* unmanaged[Stdcall]<void*, EventRegistrationToken, int>)wvVtbl[14])(_coreWebView, _tokHistoryChanged);
                _ = ((delegate* unmanaged[Stdcall]<void*, EventRegistrationToken, int>)wvVtbl[47])(_coreWebView, _tokTitleChanged);
                _ = ((delegate* unmanaged[Stdcall]<void*, EventRegistrationToken, int>)wvVtbl[35])(_coreWebView, _tokWebMessage);
                if (_hasWebResourceHook)
                {
                    _ = ((delegate* unmanaged[Stdcall]<void*, EventRegistrationToken, int>)wvVtbl[56])(_coreWebView, _tokWebResource);
                }
            }

            if (_controller != null)
            {
                var ctrlVtbl = *(nint**)_controller;
                _ = ((delegate* unmanaged[Stdcall]<void*, EventRegistrationToken, int>)ctrlVtbl[14])(_controller, _tokMoveFocus);
                // ICoreWebView2Controller::Close is slot [24]
                _ = ((delegate* unmanaged[Stdcall]<void*, int>)ctrlVtbl[24])(_controller);
            }

            ReleaseManagedComCallback(ref _envCreatedCb);
            ReleaseManagedComCallback(ref _ctrlCreatedCb);
            ReleaseManagedComCallback(ref _navStartingCb);
            ReleaseManagedComCallback(ref _navCompletedCb);
            ReleaseManagedComCallback(ref _sourceChangedCb);
            ReleaseManagedComCallback(ref _historyChangedCb);
            ReleaseManagedComCallback(ref _titleChangedCb);
            ReleaseManagedComCallback(ref _webMessageCb);
            ReleaseManagedComCallback(ref _webResourceCb);
            ReleaseManagedComCallback(ref _moveFocusCb);

            if (_coreWebView != null)
            {
                ReleaseComObject(_coreWebView);
                _coreWebView = null;
            }
            if (_controller != null)
            {
                ReleaseComObject(_controller);
                _controller = null;
            }
            if (_environment != null)
            {
                ReleaseComObject(_environment);
                _environment = null;
            }

            if (_hostChildHwnd != 0)
            {
                _ = DestroyWindow(_hostChildHwnd);
                _hostChildHwnd = 0;
            }

            Initialized = null;
            NavigationStarting = null;
            NavigationCompleted = null;
            SourceChanged = null;
            DocumentTitleChanged = null;
            WebMessageReceived = null;
            WebMessageRejected = null;
            MoveFocusOutRequested = null;
        }

        private void ApplyNativeBoundsAndVisibility()
        {
            var (px, py, pw, ph) = PhysicalBounds;
            var shouldShow = !IsAirspaceOccluded && pw > 0 && ph > 0;

            if (_hostChildHwnd != 0)
            {
                if (shouldShow)
                {
                    _ = SetWindowPos(_hostChildHwnd, 0, px, py, pw, ph, SwpNoZOrder | SwpNoActivate);
                    _ = ShowWindow(_hostChildHwnd, SwShowNoActivate);
                }
                else
                {
                    _ = ShowWindow(_hostChildHwnd, SwHide);
                }
            }

            if (_controller != null)
            {
                var ctrlVtbl = *(nint**)_controller;
                // put_IsVisible [4], put_Bounds [6]
                _ = ((delegate* unmanaged[Stdcall]<void*, int, int>)ctrlVtbl[4])(_controller, shouldShow ? 1 : 0);
                if (shouldShow)
                {
                    var localRect = new Win32Rect { Left = 0, Top = 0, Right = pw, Bottom = ph };
                    _ = ((delegate* unmanaged[Stdcall]<void*, Win32Rect, int>)ctrlVtbl[6])(_controller, localRect);
                }
            }
        }

        private void RunWhenReady(Action action)
        {
            if (IsInitialized) action();
            else _pendingActions.Enqueue(action);
        }

        private void RefreshHistoryFlags(nint* wvVtbl)
        {
            int back = 0, fwd = 0;
            _ = ((delegate* unmanaged[Stdcall]<void*, int*, int>)wvVtbl[38])(_coreWebView, &back);
            _ = ((delegate* unmanaged[Stdcall]<void*, int*, int>)wvVtbl[39])(_coreWebView, &fwd);
            CanGoBack = back != 0;
            CanGoForward = fwd != 0;
        }

        private static string ReadCoTaskString(void* instance, nint getterFn)
        {
            char* ptr = null;
            var hr = ((delegate* unmanaged[Stdcall]<void*, char**, int>)getterFn)(instance, &ptr);
            if (hr < 0 || ptr == null) return string.Empty;
            var s = new string(ptr);
            Marshal.FreeCoTaskMem((nint)ptr);
            return s;
        }

        private static void AddRefComObject(void* unk)
        {
            var vtbl = *(nint**)unk;
            _ = ((delegate* unmanaged[Stdcall]<void*, uint>)vtbl[1])(unk);
        }
    }

    [LibraryImport("user32.dll", SetLastError = true)]
    private static partial nint CreateWindowExW(
        uint dwExStyle,
        char* lpClassName,
        char* lpWindowName,
        uint dwStyle,
        int x,
        int y,
        int nWidth,
        int nHeight,
        nint hWndParent,
        nint hMenu,
        nint hInstance,
        nint lpParam);

    [LibraryImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetWindowPos(
        nint hWnd,
        nint hWndInsertAfter,
        int x,
        int y,
        int cx,
        int cy,
        uint uFlags);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool ShowWindow(nint hWnd, int nCmdShow);

    [LibraryImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool DestroyWindow(nint hWnd);

    [LibraryImport("shlwapi.dll")]
    private static partial nint SHCreateMemStream(byte* pInit, uint cbInit);
}
