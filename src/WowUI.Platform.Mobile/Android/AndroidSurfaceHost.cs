using WowUI.Core;
using WowUI.Platform.Abstractions;
using WowUI.Rendering.Abstractions;

namespace WowUI.Platform.Mobile.Android;

/// <summary>Active GPU presentation backend selected by <see cref="AndroidSurfaceHost"/>.</summary>
public enum AndroidGraphicsBackendKind : byte
{
    None = 0,
    Vulkan = 1,
    OpenGles3 = 2
}

/// <summary>Configuration options for <see cref="AndroidSurfaceHost"/>.</summary>
public sealed class AndroidSurfaceHostOptions
{
    /// <summary>When true, skips Vulkan probing and initializes OpenGL ES 3.0 (<c>EGLSurface</c>) directly.</summary>
    public bool PreferOpenGles { get; init; }

    /// <summary>Enables Vulkan validation layers when attaching a Vulkan swapchain.</summary>
    public bool EnableVulkanValidation { get; init; }

    /// <summary>Initial logical display width before the first <c>SurfaceCreated</c> callback.</summary>
    public float InitialLogicalWidth { get; init; } = 412f;

    /// <summary>Initial logical display height before the first <c>SurfaceCreated</c> callback.</summary>
    public float InitialLogicalHeight { get; init; } = 915f;

    /// <summary>Initial Android display density scale factor (e.g. 2.75x / 3.0x xxhdpi).</summary>
    public float InitialDensity { get; init; } = 3f;

    /// <summary>Initial safe-area insets (status bar / cutout / gesture navigation bar).</summary>
    public SafeAreaInsets InitialSafeArea { get; init; } = new(Top: 28f, Right: 0f, Bottom: 24f, Left: 0f);

    /// <summary>Preferred display refresh rate in Hz for <see cref="AndroidChoreographerPacer"/>.</summary>
    public float RefreshRateHz { get; init; } = 60f;

    /// <summary>Preferred rendering execution mode (defaults to dual-thread pipelined UI + Raster).</summary>
    public RenderExecutionMode PreferredExecutionMode { get; init; } = RenderExecutionMode.DualThreadPipelined;

    /// <summary>Optional pluggable render backend factory used by <see cref="AndroidSurfaceHost.CreateRenderBackend()"/>.</summary>
    public IWowUIRenderBackendFactory? RenderBackendFactory { get; init; }

    /// <summary>Optional native driver override for deterministic headless unit tests.</summary>
    public IAndroidNativeDriver? NativeDriver { get; init; }

    /// <summary>Optional controllable time source for VSync pacing and touch gesture tests.</summary>
    public TimeProvider? TimeProvider { get; init; }

    /// <summary>Optional render backend surface bridge override for deterministic verification.</summary>
    public IAndroidSurfaceBackendBridge? BackendBridge { get; init; }

    /// <summary>
    /// Controls whether <see cref="ImpellerAndroidSurfaceBridge"/> invokes the active <see cref="IWowUIRenderBackendFactory"/>'s
    /// live multi-platform GPU attach/detach/reattach APIs directly. Defaults to <see cref="OperatingSystem.IsAndroid"/>;
    /// tests can set this to <see langword="true"/> to exercise the full backend attachment path off-device.
    /// </summary>
    public bool? AttachNativeImpeller { get; init; }

    /// <summary>Optional Android notification manager adapter for live OS alerts.</summary>
    public IAndroidNotificationAdapter? NotificationAdapter { get; init; }

    /// <summary>Optional Android <c>InputMethodManager</c> / <c>CursorAnchorInfo</c> adapter for live soft-keyboard IME.</summary>
    public IAndroidImePlatformAdapter? ImePlatformAdapter { get; init; }

    /// <summary>Optional Android <c>ClipboardManager</c> adapter for live OS clipboard access.</summary>
    public IAndroidClipboardAdapter? ClipboardAdapter { get; init; }

    /// <summary>Optional mobile runtime permission service (defaults to <see cref="HeadlessMobilePermissionService"/> when omitted).</summary>
    public IMobilePermissionService? PermissionService { get; init; }

    /// <summary>Optional mobile device feature service (defaults to <see cref="HeadlessMobileDeviceFeatureService"/> when omitted).</summary>
    public IMobileDeviceFeatureService? DeviceService { get; init; }

    /// <summary>Optional mobile haptic feedback service (defaults to <see cref="HeadlessMobileHapticsService"/> when omitted).</summary>
    public IMobileHapticsService? HapticsService { get; init; }

    /// <summary>Optional mobile file/folder dialog service (defaults to <see cref="UnsupportedFileDialogService.Instance"/> when omitted).</summary>
    public IFileDialogService? FileDialogService { get; init; }

    /// <summary>Optional mobile OS share sheet service (defaults to <see cref="HeadlessMobileShareService"/> when omitted).</summary>
    public IMobileShareService? ShareService { get; init; }
}

/// <summary>
/// Adapter bridging <see cref="AndroidSurfaceHost"/> lifecycle transitions onto an <see cref="IRenderBackend"/>'s
/// multi-platform Vulkan / OpenGL ES attach, detach-keep-context, and reattach APIs.
/// </summary>
public interface IAndroidSurfaceBackendBridge : IDisposable
{
    bool IsContextInitialized { get; }
    bool IsSurfaceAttached { get; }
    int ContextCreationCount { get; }
    int SwapchainAttachCount { get; }
    int SurfaceDetachCount { get; }
    int SwapchainReattachCount { get; }
    AndroidGraphicsBackendKind AttachedBackendKind { get; }

    void AttachVulkan(
        IRenderBackend backend,
        AndroidVulkanSurfaceProvider provider,
        int physicalWidth,
        int physicalHeight,
        float scaleFactor,
        bool enableValidation);

    void ReattachVulkan(
        IRenderBackend backend,
        AndroidVulkanSurfaceProvider provider,
        int physicalWidth,
        int physicalHeight,
        float scaleFactor);

    void AttachOpenGles(
        IRenderBackend backend,
        AndroidOpenGlesSurfaceProvider provider,
        int physicalWidth,
        int physicalHeight,
        float scaleFactor);

    void DetachSurfaceKeepContext(IRenderBackend backend);
    void OnSurfaceChanged(IRenderBackend backend, int physicalWidth, int physicalHeight, float scaleFactor);
}

/// <summary>
/// Default <see cref="IAndroidSurfaceBackendBridge"/> dispatching surface attachment onto the active
/// <see cref="IWowUIRenderBackendFactory.AttachSurface"/> and <see cref="IRenderBackend.DetachSurfaceKeepContext"/> APIs.
/// On non-Android headless hosts (when <see cref="AttachNativeImpeller"/> is false), preserves headless frame submission
/// safely without invoking absent Android native Vulkan/EGL loaders.
/// </summary>
public sealed class ImpellerAndroidSurfaceBridge : IAndroidSurfaceBackendBridge
{
    private IWowUIRenderBackendFactory? _factory;

    public ImpellerAndroidSurfaceBridge(bool? attachNativeImpeller = null, IWowUIRenderBackendFactory? factory = null)
    {
        AttachNativeImpeller = attachNativeImpeller ?? OperatingSystem.IsAndroid();
        _factory = factory;
    }

    /// <summary>When true, invokes the active factory's native multi-platform GPU attach/detach/reattach methods directly.</summary>
    public bool AttachNativeImpeller { get; }

    public bool IsContextInitialized { get; private set; }
    public bool IsSurfaceAttached { get; private set; }
    public int ContextCreationCount { get; private set; }
    public int SwapchainAttachCount { get; private set; }
    public int SurfaceDetachCount { get; private set; }
    public int SwapchainReattachCount { get; private set; }
    public AndroidGraphicsBackendKind AttachedBackendKind { get; private set; }

    internal void SetFactory(IWowUIRenderBackendFactory? factory) => _factory = factory;

    private IWowUIRenderBackendFactory? ResolveCompatibleFactory(IRenderBackend backend)
    {
        var candidate = _factory ?? MobilePlatformHost.DefaultRenderBackendFactory;
        if (candidate is null)
        {
            return null;
        }

        var backendName = backend.BackendName;
        if (string.Equals(candidate.EngineName, "WowUI.Gpu", StringComparison.Ordinal)
            && backendName.StartsWith("NImpeller", StringComparison.Ordinal))
        {
            return null;
        }

        if (string.Equals(candidate.EngineName, "NImpeller", StringComparison.Ordinal)
            && backendName.StartsWith("WowUI.Gpu", StringComparison.Ordinal))
        {
            return null;
        }

        return candidate;
    }

    public void AttachVulkan(
        IRenderBackend backend,
        AndroidVulkanSurfaceProvider provider,
        int physicalWidth,
        int physicalHeight,
        float scaleFactor,
        bool enableValidation)
    {
        ArgumentNullException.ThrowIfNull(backend);
        ArgumentNullException.ThrowIfNull(provider);
        _ = enableValidation;

        if (AttachNativeImpeller && ResolveCompatibleFactory(backend) is { } factory)
        {
            var surface = NativeRenderSurface.CreateVulkan(provider, physicalWidth, physicalHeight, scaleFactor);
            factory.AttachSurface(backend, in surface);
        }
        else
        {
            backend.OnSurfaceChanged(physicalWidth, physicalHeight, scaleFactor);
        }

        if (!IsContextInitialized)
        {
            IsContextInitialized = true;
            ContextCreationCount++;
        }

        AttachedBackendKind = AndroidGraphicsBackendKind.Vulkan;
        IsSurfaceAttached = true;
        SwapchainAttachCount++;
    }

    public void ReattachVulkan(
        IRenderBackend backend,
        AndroidVulkanSurfaceProvider provider,
        int physicalWidth,
        int physicalHeight,
        float scaleFactor)
    {
        ArgumentNullException.ThrowIfNull(backend);
        ArgumentNullException.ThrowIfNull(provider);

        if (!IsContextInitialized)
        {
            AttachVulkan(backend, provider, physicalWidth, physicalHeight, scaleFactor, enableValidation: false);
            return;
        }

        if (AttachNativeImpeller && ResolveCompatibleFactory(backend) is { } factory)
        {
            var surface = NativeRenderSurface.CreateVulkan(provider, physicalWidth, physicalHeight, scaleFactor);
            factory.AttachSurface(backend, in surface);
        }
        else
        {
            backend.OnSurfaceChanged(physicalWidth, physicalHeight, scaleFactor);
        }

        AttachedBackendKind = AndroidGraphicsBackendKind.Vulkan;
        IsSurfaceAttached = true;
        SwapchainReattachCount++;
    }

    public void AttachOpenGles(
        IRenderBackend backend,
        AndroidOpenGlesSurfaceProvider provider,
        int physicalWidth,
        int physicalHeight,
        float scaleFactor)
    {
        ArgumentNullException.ThrowIfNull(backend);
        ArgumentNullException.ThrowIfNull(provider);

        var isReattach = IsContextInitialized && !IsSurfaceAttached && AttachedBackendKind == AndroidGraphicsBackendKind.OpenGles3;
        if (AttachNativeImpeller && ResolveCompatibleFactory(backend) is { } factory)
        {
            var surface = NativeRenderSurface.CreateOpenGles(provider, physicalWidth, physicalHeight, scaleFactor);
            factory.AttachSurface(backend, in surface);
        }
        else
        {
            backend.OnSurfaceChanged(physicalWidth, physicalHeight, scaleFactor);
        }

        if (!IsContextInitialized)
        {
            IsContextInitialized = true;
            ContextCreationCount++;
        }
        else if (isReattach)
        {
            SwapchainReattachCount++;
        }

        AttachedBackendKind = AndroidGraphicsBackendKind.OpenGles3;
        IsSurfaceAttached = true;
        SwapchainAttachCount++;
    }

    public void DetachSurfaceKeepContext(IRenderBackend backend)
    {
        ArgumentNullException.ThrowIfNull(backend);
        if (!IsSurfaceAttached)
        {
            return;
        }

        if (AttachNativeImpeller)
        {
            backend.DetachSurfaceKeepContext();
        }
        else
        {
            backend.OnSurfaceChanged(0, 0, backend.SurfaceScaleFactor);
        }

        IsSurfaceAttached = false;
        SurfaceDetachCount++;
    }

    public void OnSurfaceChanged(IRenderBackend backend, int physicalWidth, int physicalHeight, float scaleFactor)
    {
        ArgumentNullException.ThrowIfNull(backend);
        backend.OnSurfaceChanged(physicalWidth, physicalHeight, scaleFactor);
    }

    public void Dispose()
    {
        IsSurfaceAttached = false;
        IsContextInitialized = false;
        AttachedBackendKind = AndroidGraphicsBackendKind.None;
    }
}

/// <summary>
/// Android <c>SurfaceView</c> / <c>ANativeWindow</c> platform host implementing:
/// <list type="bullet">
///   <item>OpenGL ES 3.0 (<c>EGLSurface</c>) direct attachment for <c>WowUI.Gpu</c> or Vulkan primary (<c>vkCreateAndroidSurfaceKHR</c>) with automatic OpenGL ES 3.0 fallback for <c>NImpeller</c>.</item>
///   <item>Full Android surface lifecycle state machine (<c>SurfaceCreated</c> -> <c>SurfaceChanged</c> -> <c>SurfaceDestroyed</c> -> <c>SurfaceRecreated</c>) preserving <c>NodeArena</c>, Signals, GPU context, and font registry across backgrounding.</item>
///   <item><see cref="AndroidChoreographerPacer"/> VSync pacing with zero wasted background frames.</item>
///   <item><see cref="AndroidImeBridge"/>, <see cref="AndroidClipboard"/>, and <see cref="AndroidAccessibilityBridge"/>.</item>
/// </list>
/// </summary>
public sealed class AndroidSurfaceHost : ISurfaceLifecycleHost, IDisposable
{
    private readonly AndroidSurfaceHostOptions _options;
    private readonly IAndroidNativeDriver _driver;
    private readonly IAndroidSurfaceBackendBridge _backendBridge;
    private readonly ImpellerAndroidSurfaceBridge? _defaultBackendBridge;
    private readonly bool _ownsBackendBridge;
    private readonly bool _ownsDeviceFeatures;
    private IWowUIRenderBackendFactory? _activeFactory;
    private IRenderBackend? _backend;
    private AndroidVulkanSurfaceProvider? _vulkanProvider;
    private AndroidOpenGlesSurfaceProvider? _glesProvider;
    private TouchInputRouter? _touchRouter;
    private SafeAreaInsets _baseSafeArea;
    private nint _nativeWindowHandle;
    private int _physicalWidth;
    private int _physicalHeight;
    private bool _hasCreatedSurfaceBefore;
    private bool _disposed;

    public AndroidSurfaceHost(AndroidSurfaceHostOptions? options = null)
    {
        _options = options ?? new AndroidSurfaceHostOptions();
        _driver = _options.NativeDriver ?? LiveAndroidNativeDriver.Shared;
        _activeFactory = _options.RenderBackendFactory;

        if (_options.BackendBridge is not null)
        {
            _ownsBackendBridge = false;
            _backendBridge = _options.BackendBridge;
        }
        else
        {
            _ownsBackendBridge = true;
            _defaultBackendBridge = new ImpellerAndroidSurfaceBridge(_options.AttachNativeImpeller, _activeFactory);
            _backendBridge = _defaultBackendBridge;
        }

        _baseSafeArea = _options.InitialSafeArea;
        var density = MathF.Max(0.5f, _options.InitialDensity);
        _physicalWidth = Math.Max(1, (int)MathF.Round(_options.InitialLogicalWidth * density));
        _physicalHeight = Math.Max(1, (int)MathF.Round(_options.InitialLogicalHeight * density));
        CurrentMetrics = new WindowMetrics(
            _options.InitialLogicalWidth,
            _options.InitialLogicalHeight,
            density,
            _baseSafeArea);

        Choreographer = new AndroidChoreographerPacer(_options.RefreshRateHz, _options.TimeProvider);
        ImeBridge = new AndroidImeBridge(_options.ImePlatformAdapter, onKeyboardHeightChanged: ApplyKeyboardHeight);
        Clipboard = new AndroidClipboard(_options.ClipboardAdapter);
        AccessibilityBridge = new AndroidAccessibilityBridge(() => CurrentMetrics.ScaleFactor);
        Notifications = new AndroidNotificationCenter(_options.NotificationAdapter);
        Permissions = _options.PermissionService ?? new HeadlessMobilePermissionService();
        _ownsDeviceFeatures = _options.DeviceService is null;
        DeviceFeatures = _options.DeviceService ?? new HeadlessMobileDeviceFeatureService(Notifications);
        Haptics = _options.HapticsService ?? new HeadlessMobileHapticsService();
        FileDialogs = _options.FileDialogService ?? UnsupportedFileDialogService.Instance;
        Share = _options.ShareService ?? new HeadlessMobileShareService();
    }

    /// <summary>Android <c>AChoreographer</c> VSync frame pacer.</summary>
    public AndroidChoreographerPacer Choreographer { get; }

    /// <summary>Android <c>InputConnection</c> IME and virtual keyboard controller.</summary>
    public AndroidImeBridge ImeBridge { get; }

    /// <summary>Android <c>ClipboardManager</c> bridge.</summary>
    public AndroidClipboard Clipboard { get; }

    /// <summary>Android TalkBack <c>AccessibilityNodeInfo</c> projection over <c>SemanticsTree</c>.</summary>
    public AndroidAccessibilityBridge AccessibilityBridge { get; }

    /// <summary>Android <c>NotificationManager</c> / <c>NotificationChannel</c> notification center.</summary>
    public AndroidNotificationCenter Notifications { get; }

    /// <summary>Android runtime permission service (native <c>AndroidMobilePermissionService</c> on Android, or headless fallback).</summary>
    public IMobilePermissionService Permissions { get; }

    /// <summary>Android mobile device feature service (native <c>AndroidMobileDeviceService</c> on Android, or headless fallback).</summary>
    public IMobileDeviceFeatureService DeviceFeatures { get; }

    /// <summary>Android tactile haptic feedback service (native <c>AndroidMobileHapticsService</c> on Android, or headless fallback).</summary>
    public IMobileHapticsService Haptics { get; }

    /// <summary>Android Storage Access Framework file/folder picker service.</summary>
    public IFileDialogService FileDialogs { get; }

    /// <summary>Android native share sheet service (<c>Intent.ActionSend</c>).</summary>
    public IMobileShareService Share { get; }

    /// <summary>Active GPU backend selected for this Android host.</summary>
    public AndroidGraphicsBackendKind ActiveBackendKind { get; private set; }

    /// <summary>Diagnostic reason when OpenGL ES 3.0 was chosen instead of Vulkan.</summary>
    public string? FallbackReason { get; private set; }

    /// <summary>Currently active <c>ANativeWindow</c> pointer, or 0 when no surface is attached.</summary>
    public nint NativeWindowHandle => _nativeWindowHandle;

    /// <summary>Current physical surface width in pixels.</summary>
    public int PhysicalWidth => _physicalWidth;

    /// <summary>Current physical surface height in pixels.</summary>
    public int PhysicalHeight => _physicalHeight;

    /// <summary>Number of currently held <c>ANativeWindow</c> native leases (must return to 0 on destroy/dispose).</summary>
    public int LiveNativeWindowLeaseCount { get; private set; }

    /// <summary>Total number of <see cref="OnSurfaceCreated"/> transitions observed.</summary>
    public int SurfaceCreationCount { get; private set; }

    /// <summary>Total number of <see cref="OnSurfaceDestroyed"/> transitions observed.</summary>
    public int SurfaceDestructionCount { get; private set; }

    /// <summary>Total number of surface recreations following a prior <see cref="OnSurfaceDestroyed"/>.</summary>
    public int SurfaceRecreationCount { get; private set; }

    /// <summary>Number of redraws triggered by surface creation, resize, recreation, or foreground resume.</summary>
    public int RedrawRequestCount { get; private set; }

    /// <summary>Render backend attached to this host, if created via <see cref="CreateRenderBackend()"/> or <see cref="AttachRenderBackend"/>.</summary>
    public IRenderBackend? RenderBackend => _backend;

    /// <summary>Exposes the active surface backend bridge for lifecycle diagnostics and tests.</summary>
    public IAndroidSurfaceBackendBridge BackendBridge => _backendBridge;

    /// <inheritdoc />
    public SurfaceState SurfaceState { get; private set; }

    /// <inheritdoc />
    public MobileAppLifecycleState AppLifecycleState { get; private set; }

    /// <inheritdoc />
    public MobileOrientation Orientation { get; private set; }

    /// <inheritdoc />
    public WindowMetrics CurrentMetrics { get; private set; }

    /// <inheritdoc />
    public event Action<SurfaceState>? SurfaceStateChanged;

    /// <inheritdoc />
    public event Action<MobileAppLifecycleState>? AppLifecycleChanged;

    /// <inheritdoc />
    public event Action<SafeAreaInsets>? SafeAreaChanged;

    /// <summary>Raised when the initial surface becomes active.</summary>
    public event Action? SurfaceCreated;

    /// <summary>Raised when a previously destroyed surface is recreated with a new <c>ANativeWindow</c>.</summary>
    public event Action? SurfaceRecreated;

    /// <summary>Raised when the native surface is destroyed (backgrounded / lock screen).</summary>
    public event Action? SurfaceDestroyed;

    /// <summary>Raised whenever <see cref="CurrentMetrics"/> changes due to resize, density, or safe area updates.</summary>
    public event Action<WindowMetrics>? MetricsChanged;

    /// <summary>Raised whenever a fresh frame should be rendered and presented.</summary>
    public event Action? RedrawRequested;

    /// <summary>Links a <see cref="TouchInputRouter"/> so active gestures are cancelled automatically on <see cref="OnSurfaceDestroyed"/>.</summary>
    public void AttachTouchRouter(TouchInputRouter? router) => _touchRouter = router;

    /// <summary>Creates and attaches an <see cref="IRenderBackend"/> using the configured factory or headless fallback.</summary>
    public IRenderBackend CreateRenderBackend() => CreateRenderBackend(factory: null);

    /// <summary>Creates and attaches an <see cref="IRenderBackend"/> using <paramref name="factory"/> (or configured/default factory or headless fallback).</summary>
    public IRenderBackend CreateRenderBackend(IWowUIRenderBackendFactory? factory)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        var effectiveFactory = factory ?? _options.RenderBackendFactory ?? MobilePlatformHost.DefaultRenderBackendFactory;
        _activeFactory = effectiveFactory;
        _defaultBackendBridge?.SetFactory(effectiveFactory);

        IRenderBackend backend;
        if (effectiveFactory is null)
        {
            backend = new MobileHeadlessFallbackBackend(_options.PreferredExecutionMode);
        }
        else
        {
            var headlessSurface = NativeRenderSurface.CreateHeadless(_physicalWidth, _physicalHeight, CurrentMetrics.ScaleFactor);
            var creationOptions = new RenderBackendCreationOptions(
                ExecutionMode: _options.PreferredExecutionMode,
                EnableValidation: _options.EnableVulkanValidation);
            backend = effectiveFactory.CreateBackend(in headlessSurface, in creationOptions);
        }

        AttachRenderBackend(backend, effectiveFactory);
        return backend;
    }

    /// <summary>Attaches an externally constructed <see cref="IRenderBackend"/> to this Android surface host.</summary>
    public void AttachRenderBackend(IRenderBackend backend, IWowUIRenderBackendFactory? factory = null)
    {
        ArgumentNullException.ThrowIfNull(backend);
        ObjectDisposedException.ThrowIf(_disposed, this);

        if (factory is not null)
        {
            _activeFactory = factory;
            _defaultBackendBridge?.SetFactory(factory);
        }
        else if (_activeFactory is null && _options.RenderBackendFactory is not null)
        {
            _activeFactory = _options.RenderBackendFactory;
            _defaultBackendBridge?.SetFactory(_activeFactory);
        }

        _backend = backend;
        if (SurfaceState == SurfaceState.Active && _nativeWindowHandle != 0)
        {
            BindSurfaceToBackend(_nativeWindowHandle, _physicalWidth, _physicalHeight, CurrentMetrics.ScaleFactor, isRecreation: false);
        }
    }

    /// <inheritdoc />
    public void OnSurfaceCreated(nint nativeSurfaceHandle, int physicalWidth, int physicalHeight, float scaleFactor)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (nativeSurfaceHandle == 0)
        {
            throw new ArgumentException("ANativeWindow handle must be non-zero.", nameof(nativeSurfaceHandle));
        }

        // If a new surface arrives without an intervening OnSurfaceDestroyed, drain the Raster thread
        // and detach the active swapchain/EGLSurface first so UI-thread EGL operations never race Raster.
        if (_nativeWindowHandle != 0)
        {
            if (_backend is { } existingBackend)
            {
                _backendBridge.DetachSurfaceKeepContext(existingBackend);
            }

            _vulkanProvider?.Dispose();
            _vulkanProvider = null;
            _glesProvider?.DetachWindowSurfaceKeepContext();
            ReleaseActiveWindowLease();
        }

        var isRecreation = _hasCreatedSurfaceBefore;
        _hasCreatedSurfaceBefore = true;

        _driver.AcquireNativeWindow(nativeSurfaceHandle);
        LiveNativeWindowLeaseCount++;
        _nativeWindowHandle = nativeSurfaceHandle;

        try
        {
            UpdateMetricsCore(physicalWidth, physicalHeight, scaleFactor);
            BindSurfaceToBackend(nativeSurfaceHandle, _physicalWidth, _physicalHeight, CurrentMetrics.ScaleFactor, isRecreation);
        }
        catch
        {
            // Roll back all partially attached surface resources and release the ANativeWindow lease on failure.
            if (_backend is { } failedBackend)
            {
                _backendBridge.DetachSurfaceKeepContext(failedBackend);
            }

            _vulkanProvider?.Dispose();
            _vulkanProvider = null;
            _glesProvider?.DetachWindowSurfaceKeepContext();
            ReleaseActiveWindowLease();
            Choreographer.UpdateSurfaceState(SurfaceState.Lost);
            TransitionSurfaceState(SurfaceState.Lost);
            throw;
        }

        SurfaceCreationCount++;
        if (isRecreation)
        {
            SurfaceRecreationCount++;
        }

        TransitionSurfaceState(SurfaceState.Active);
        Choreographer.UpdateSurfaceState(SurfaceState.Active);

        if (isRecreation)
        {
            SurfaceRecreated?.Invoke();
        }
        else
        {
            SurfaceCreated?.Invoke();
        }

        RequestRedraw();
    }

    /// <inheritdoc />
    public void OnSurfaceChanged(int physicalWidth, int physicalHeight, float scaleFactor)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        UpdateMetricsCore(physicalWidth, physicalHeight, scaleFactor);

        if (_backend is { } backend)
        {
            _backendBridge.OnSurfaceChanged(backend, _physicalWidth, _physicalHeight, CurrentMetrics.ScaleFactor);
        }

        if (SurfaceState == SurfaceState.Active && _physicalWidth > 0 && _physicalHeight > 0)
        {
            RequestRedraw();
        }
    }

    /// <inheritdoc />
    public void OnSurfaceDestroyed()
    {
        if (_disposed || (SurfaceState == SurfaceState.Lost && _nativeWindowHandle == 0))
        {
            return;
        }

        // Cancel in-flight multi-touch gestures before detaching the surface.
        _touchRouter?.CancelAllActiveTouches();

        // Pause VSync pacing immediately so zero frames are scheduled while backgrounded or locked.
        Choreographer.UpdateSurfaceState(SurfaceState.Lost);

        // Detach only the swapchain/EGLSurface; keep GPU context, textures, fonts, NodeArena, and Signals intact.
        if (_backend is { } backend)
        {
            _backendBridge.DetachSurfaceKeepContext(backend);
        }

        _vulkanProvider?.Dispose();
        _vulkanProvider = null;
        _glesProvider?.DetachWindowSurfaceKeepContext();

        ReleaseActiveWindowLease();
        SurfaceDestructionCount++;

        TransitionSurfaceState(SurfaceState.Lost);
        SurfaceDestroyed?.Invoke();
    }

    /// <inheritdoc />
    public void OnAppLifecycleChanged(MobileAppLifecycleState state)
    {
        if (_disposed)
        {
            return;
        }

        AppLifecycleState = state;
        Choreographer.UpdateLifecycleState(state);
        AppLifecycleChanged?.Invoke(state);

        if (state is MobileAppLifecycleState.Paused or MobileAppLifecycleState.Stopped or MobileAppLifecycleState.Destroyed)
        {
            _touchRouter?.CancelAllActiveTouches();
        }
        else if (state == MobileAppLifecycleState.Resumed && SurfaceState == SurfaceState.Active)
        {
            RequestRedraw();
        }
    }

    /// <inheritdoc />
    public void OnSafeAreaChanged(SafeAreaInsets safeArea)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        _baseSafeArea = safeArea;
        var effectiveKeyboard = safeArea.KeyboardHeight > 0f ? safeArea.KeyboardHeight : ImeBridge.KeyboardHeight;
        var merged = safeArea with { KeyboardHeight = effectiveKeyboard };
        CurrentMetrics = CurrentMetrics with { SafeArea = merged };
        SafeAreaChanged?.Invoke(merged);
        MetricsChanged?.Invoke(CurrentMetrics);
    }

    /// <summary>Updates display orientation metadata.</summary>
    public void SetOrientation(MobileOrientation orientation)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        Orientation = orientation;
    }

    /// <summary>Requests a frame via <see cref="Choreographer"/> and raises <see cref="RedrawRequested"/>.</summary>
    public void RequestRedraw()
    {
        if (_disposed)
        {
            return;
        }

        RedrawRequestCount++;
        RedrawRequested?.Invoke();
    }

    private void BindSurfaceToBackend(
        nint nativeWindow,
        int physicalWidth,
        int physicalHeight,
        float scaleFactor,
        bool isRecreation)
    {
        if (_options.PreferOpenGles)
        {
            FallbackReason = "PreferOpenGles option enabled.";
            AttachOpenGlesFallback(nativeWindow, physicalWidth, physicalHeight, scaleFactor);
            return;
        }

        var activeFactory = _activeFactory ?? _options.RenderBackendFactory ?? MobilePlatformHost.DefaultRenderBackendFactory;
        var hasExplicitBridge = !_ownsBackendBridge;
        var preferVulkan = hasExplicitBridge || (activeFactory?.PreferNativeVulkan ?? true);
        if (!preferVulkan)
        {
            FallbackReason = null;
            AttachOpenGlesFallback(nativeWindow, physicalWidth, physicalHeight, scaleFactor);
            return;
        }

        var wantsGles = ActiveBackendKind == AndroidGraphicsBackendKind.OpenGles3;
        if (!wantsGles && _driver.IsVulkanAvailable)
        {
            try
            {
                _vulkanProvider?.Dispose();
                _vulkanProvider = new AndroidVulkanSurfaceProvider(nativeWindow, _driver);

                if (_backend is { } backend)
                {
                    if (isRecreation && _backendBridge.IsContextInitialized)
                    {
                        _backendBridge.ReattachVulkan(backend, _vulkanProvider, physicalWidth, physicalHeight, scaleFactor);
                    }
                    else
                    {
                        _backendBridge.AttachVulkan(backend, _vulkanProvider, physicalWidth, physicalHeight, scaleFactor, _options.EnableVulkanValidation);
                    }
                }

                ActiveBackendKind = AndroidGraphicsBackendKind.Vulkan;
                FallbackReason = null;
                return;
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                _vulkanProvider?.Dispose();
                _vulkanProvider = null;
                FallbackReason = $"Vulkan attach failed ({ex.GetType().Name}: {ex.Message}); falling back to OpenGL ES 3.0.";
            }
        }
        else if (!_driver.IsVulkanAvailable)
        {
            FallbackReason = "libvulkan.so unavailable on host; falling back to OpenGL ES 3.0.";
        }

        AttachOpenGlesFallback(nativeWindow, physicalWidth, physicalHeight, scaleFactor);
    }

    private void AttachOpenGlesFallback(nint nativeWindow, int physicalWidth, int physicalHeight, float scaleFactor)
    {
        _glesProvider ??= new AndroidOpenGlesSurfaceProvider(_driver);
        if (_driver.IsOpenGlesAvailable)
        {
            if (!_glesProvider.AttachWindowSurface(nativeWindow))
            {
                throw new InvalidOperationException("Failed to create or bind Android EGLWindowSurface for OpenGL ES 3.0 fallback.");
            }
        }

        ActiveBackendKind = AndroidGraphicsBackendKind.OpenGles3;
        if (_backend is { } backend)
        {
            _backendBridge.AttachOpenGles(backend, _glesProvider, physicalWidth, physicalHeight, scaleFactor);
        }
    }

    private void ApplyKeyboardHeight(float keyboardHeight)
    {
        if (_disposed)
        {
            return;
        }

        var clamped = MathF.Max(0f, keyboardHeight);
        var updatedSafeArea = _baseSafeArea with { KeyboardHeight = clamped };
        CurrentMetrics = CurrentMetrics with { SafeArea = updatedSafeArea };
        SafeAreaChanged?.Invoke(updatedSafeArea);
        MetricsChanged?.Invoke(CurrentMetrics);
    }

    private void UpdateMetricsCore(int physicalWidth, int physicalHeight, float scaleFactor)
    {
        var clampedScale = MathF.Max(0.5f, scaleFactor);
        _physicalWidth = Math.Max(0, physicalWidth);
        _physicalHeight = Math.Max(0, physicalHeight);

        var logicalWidth = _physicalWidth > 0 ? _physicalWidth / clampedScale : 0f;
        var logicalHeight = _physicalHeight > 0 ? _physicalHeight / clampedScale : 0f;
        CurrentMetrics = new WindowMetrics(logicalWidth, logicalHeight, clampedScale, CurrentMetrics.SafeArea);
        MetricsChanged?.Invoke(CurrentMetrics);
    }

    private void TransitionSurfaceState(SurfaceState next)
    {
        if (SurfaceState == next)
        {
            return;
        }

        SurfaceState = next;
        SurfaceStateChanged?.Invoke(next);
    }

    private void ReleaseActiveWindowLease()
    {
        if (_nativeWindowHandle != 0)
        {
            var handle = _nativeWindowHandle;
            _nativeWindowHandle = 0;
            _driver.ReleaseNativeWindow(handle);
            LiveNativeWindowLeaseCount = Math.Max(0, LiveNativeWindowLeaseCount - 1);
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        if (SurfaceState == SurfaceState.Active)
        {
            OnSurfaceDestroyed();
        }

        _disposed = true;
        ReleaseActiveWindowLease();

        _vulkanProvider?.Dispose();
        _vulkanProvider = null;

        _glesProvider?.Dispose();
        _glesProvider = null;

        if (_ownsBackendBridge)
        {
            _backendBridge.Dispose();
        }

        Choreographer.Dispose();
        ImeBridge.Dispose();
        AccessibilityBridge.Dispose();
        if (_ownsDeviceFeatures)
        {
            DeviceFeatures.Dispose();
        }

        Notifications.Dispose();
        _backend = null;
        _touchRouter = null;
    }
}
