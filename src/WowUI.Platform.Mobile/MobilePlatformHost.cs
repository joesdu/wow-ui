using WowUI.Core;
using WowUI.Platform.Abstractions;
using WowUI.Platform.Mobile.Android;
using WowUI.Platform.Mobile.Ios;
using WowUI.Rendering.Abstractions;

namespace WowUI.Platform.Mobile;

/// <summary>
/// Lightweight zero-dependency headless fallback <see cref="IRenderBackend"/> used when standalone
/// <c>WowUI.Platform.Mobile</c> hosts run without any registered <see cref="IWowUIRenderBackendFactory"/>.
/// </summary>
internal sealed class MobileHeadlessFallbackBackend(RenderExecutionMode executionMode) : IRenderBackend
{
    private int _submittedFrames;
    private int _surfacePhysicalWidth;
    private int _surfacePhysicalHeight;
    private float _surfaceScaleFactor = 1f;
    private int _disposed;

    public string BackendName => "MobileHeadless";

    public RenderExecutionMode ExecutionMode { get; private set; } = executionMode;

    public int SubmittedFrames => Volatile.Read(ref _submittedFrames);

    public int CompletedFrames => SubmittedFrames;

    public int GpuPresentedFrames => SubmittedFrames;

    public bool IsNativeGpuActive => false;

    public int SurfacePhysicalWidth => Volatile.Read(ref _surfacePhysicalWidth);

    public int SurfacePhysicalHeight => Volatile.Read(ref _surfacePhysicalHeight);

    public float SurfaceScaleFactor => Volatile.Read(ref _surfaceScaleFactor);

    public bool TrimCachesOnMinimize { get; set; } = true;

    public void SetExecutionMode(RenderExecutionMode mode) => ExecutionMode = mode;

    public void OnSurfaceChanged(int physicalWidth, int physicalHeight, float scaleFactor)
    {
        if (Volatile.Read(ref _disposed) != 0)
        {
            return;
        }

        Volatile.Write(ref _surfacePhysicalWidth, Math.Max(0, physicalWidth));
        Volatile.Write(ref _surfacePhysicalHeight, Math.Max(0, physicalHeight));
        Volatile.Write(ref _surfaceScaleFactor, scaleFactor > 0f ? scaleFactor : 1f);
    }

    public void DetachSurfaceKeepContext()
    {
        if (Volatile.Read(ref _disposed) != 0)
        {
            return;
        }

        Volatile.Write(ref _surfacePhysicalWidth, 0);
        Volatile.Write(ref _surfacePhysicalHeight, 0);
    }

    public void SubmitFrame(DisplayList displayList, float viewportWidth, float viewportHeight, float scaleFactor)
    {
        if (Volatile.Read(ref _disposed) != 0)
        {
            return;
        }

        Interlocked.Increment(ref _submittedFrames);
    }

    public GpuCacheStats GetCacheStats() => new(BackendName, 0, 0, 0, 0);

    public void Dispose() => Interlocked.Exchange(ref _disposed, 1);
}

/// <summary>
/// Unified mobile platform host composing <see cref="AndroidSurfaceHost"/> (SurfaceView/ANativeWindow + Vulkan/GLES + Choreographer)
/// and <see cref="IosSurfaceHost"/> (UIView/CAMetalLayer + Metal + CADisplayLink + ProMotion).
/// </summary>
public sealed class MobilePlatformHost : IPlatformHost, ISurfaceLifecycleHost
{
    private readonly ISurfaceLifecycleHost _lifecycleHost;
    private readonly UiDispatcher _dispatcher = new();
    private bool _disposed;

    /// <summary>
    /// Optional process-wide default <see cref="IWowUIRenderBackendFactory"/> used when callers invoke
    /// <see cref="CreateRenderBackend()"/> without passing an explicit factory.
    /// Automatically populated by <c>WowUI.Mobile</c> (<c>GpuRenderBackendFactory</c>) or <c>UseImpeller()</c>.
    /// </summary>
    public static IWowUIRenderBackendFactory? DefaultRenderBackendFactory { get; set; }

    public MobilePlatformHost(
        TargetPlatformKind platform = TargetPlatformKind.Android,
        SafeAreaInsets? safeArea = null)
        : this(platform, safeArea, permissionService: null)
    {
    }

    public MobilePlatformHost(
        TargetPlatformKind platform,
        SafeAreaInsets? safeArea,
        IMobilePermissionService? permissionService)
    {
        if (platform is not (TargetPlatformKind.Android or TargetPlatformKind.IOS))
        {
            throw new ArgumentOutOfRangeException(nameof(platform), platform, "MobilePlatformHost supports only Android or IOS.");
        }

        Platform = platform;
        if (platform == TargetPlatformKind.IOS)
        {
            IosHost = new IosSurfaceHost(new IosSurfaceHostOptions
            {
                InitialSafeArea = safeArea ?? IosSafeAreaObserver.DynamicIslandPortrait,
                PermissionService = permissionService
            });
            _lifecycleHost = IosHost;
            ImeBridge = IosHost.ImeBridge;
            VirtualKeyboard = IosHost.ImeBridge;
            Clipboard = IosHost.Clipboard;
            AccessibilityBridge = IosHost.AccessibilityBridge;
            Notifications = IosHost.Notifications;
            Permissions = IosHost.Permissions;
            DeviceFeatures = IosHost.DeviceFeatures;
            Haptics = IosHost.Haptics;
            FileDialogs = IosHost.FileDialogs;
            Share = IosHost.Share;
            Sensors = IosHost.Sensors;
            Biometrics = IosHost.Biometrics;
            Location = IosHost.Location;
            CameraPreview = IosHost.CameraPreview;
            LiveActivities = IosHost.LiveActivities;

            IosHost.SurfaceDestroyed += () => SurfaceDestroyed?.Invoke();
            IosHost.SurfaceCreated += () => SurfaceRecreated?.Invoke();
            IosHost.SurfaceRecreated += () => SurfaceRecreated?.Invoke();
            IosHost.DisplayPostureChanged += posture => DisplayPostureChanged?.Invoke(posture);
        }
        else
        {
            AndroidHost = new AndroidSurfaceHost(new AndroidSurfaceHostOptions
            {
                InitialSafeArea = safeArea ?? new SafeAreaInsets(Top: 28f, Right: 0f, Bottom: 24f, Left: 0f),
                PermissionService = permissionService
            });
            _lifecycleHost = AndroidHost;
            ImeBridge = AndroidHost.ImeBridge;
            VirtualKeyboard = AndroidHost.ImeBridge;
            Clipboard = AndroidHost.Clipboard;
            AccessibilityBridge = AndroidHost.AccessibilityBridge;
            Notifications = AndroidHost.Notifications;
            Permissions = AndroidHost.Permissions;
            DeviceFeatures = AndroidHost.DeviceFeatures;
            Haptics = AndroidHost.Haptics;
            FileDialogs = AndroidHost.FileDialogs;
            Share = AndroidHost.Share;
            Sensors = AndroidHost.Sensors;
            Biometrics = AndroidHost.Biometrics;
            Location = AndroidHost.Location;
            CameraPreview = AndroidHost.CameraPreview;
            LiveActivities = AndroidHost.LiveActivities;

            AndroidHost.SurfaceDestroyed += () => SurfaceDestroyed?.Invoke();
            AndroidHost.SurfaceCreated += () => SurfaceRecreated?.Invoke();
            AndroidHost.SurfaceRecreated += () => SurfaceRecreated?.Invoke();
            AndroidHost.DisplayPostureChanged += posture => DisplayPostureChanged?.Invoke(posture);
        }

        _lifecycleHost.SurfaceStateChanged += state => SurfaceStateChanged?.Invoke(state);
        _lifecycleHost.AppLifecycleChanged += state => AppLifecycleChanged?.Invoke(state);
        _lifecycleHost.SafeAreaChanged += insets => SafeAreaChanged?.Invoke(insets);
    }

    public MobilePlatformHost(AndroidSurfaceHost androidHost)
    {
        ArgumentNullException.ThrowIfNull(androidHost);
        Platform = TargetPlatformKind.Android;
        AndroidHost = androidHost;
        _lifecycleHost = androidHost;
        ImeBridge = androidHost.ImeBridge;
        VirtualKeyboard = androidHost.ImeBridge;
        Clipboard = androidHost.Clipboard;
        AccessibilityBridge = androidHost.AccessibilityBridge;
        Notifications = androidHost.Notifications;
        Permissions = androidHost.Permissions;
        DeviceFeatures = androidHost.DeviceFeatures;
        Haptics = androidHost.Haptics;
        FileDialogs = androidHost.FileDialogs;
        Share = androidHost.Share;
        Sensors = androidHost.Sensors;
        Biometrics = androidHost.Biometrics;
        Location = androidHost.Location;
        CameraPreview = androidHost.CameraPreview;
        LiveActivities = androidHost.LiveActivities;

        androidHost.SurfaceDestroyed += () => SurfaceDestroyed?.Invoke();
        androidHost.SurfaceCreated += () => SurfaceRecreated?.Invoke();
        androidHost.SurfaceRecreated += () => SurfaceRecreated?.Invoke();
        androidHost.SurfaceStateChanged += state => SurfaceStateChanged?.Invoke(state);
        androidHost.AppLifecycleChanged += state => AppLifecycleChanged?.Invoke(state);
        androidHost.SafeAreaChanged += insets => SafeAreaChanged?.Invoke(insets);
        androidHost.DisplayPostureChanged += posture => DisplayPostureChanged?.Invoke(posture);
    }

    public MobilePlatformHost(IosSurfaceHost iosHost)
    {
        ArgumentNullException.ThrowIfNull(iosHost);
        Platform = TargetPlatformKind.IOS;
        IosHost = iosHost;
        _lifecycleHost = iosHost;
        ImeBridge = iosHost.ImeBridge;
        VirtualKeyboard = iosHost.ImeBridge;
        Clipboard = iosHost.Clipboard;
        AccessibilityBridge = iosHost.AccessibilityBridge;
        Notifications = iosHost.Notifications;
        Permissions = iosHost.Permissions;
        DeviceFeatures = iosHost.DeviceFeatures;
        Haptics = iosHost.Haptics;
        FileDialogs = iosHost.FileDialogs;
        Share = iosHost.Share;
        Sensors = iosHost.Sensors;
        Biometrics = iosHost.Biometrics;
        Location = iosHost.Location;
        CameraPreview = iosHost.CameraPreview;
        LiveActivities = iosHost.LiveActivities;

        iosHost.SurfaceDestroyed += () => SurfaceDestroyed?.Invoke();
        iosHost.SurfaceCreated += () => SurfaceRecreated?.Invoke();
        iosHost.SurfaceRecreated += () => SurfaceRecreated?.Invoke();
        iosHost.SurfaceStateChanged += state => SurfaceStateChanged?.Invoke(state);
        iosHost.AppLifecycleChanged += state => AppLifecycleChanged?.Invoke(state);
        iosHost.SafeAreaChanged += insets => SafeAreaChanged?.Invoke(insets);
        iosHost.DisplayPostureChanged += posture => DisplayPostureChanged?.Invoke(posture);
    }

    /// <inheritdoc />
    public TargetPlatformKind Platform { get; }

    /// <inheritdoc />
    public RenderExecutionMode PreferredExecutionMode => RenderExecutionMode.DualThreadPipelined;

    /// <summary>Underlying Android host when <see cref="Platform"/> is <see cref="TargetPlatformKind.Android"/>.</summary>
    public AndroidSurfaceHost? AndroidHost { get; }

    /// <summary>Underlying iOS host when <see cref="Platform"/> is <see cref="TargetPlatformKind.IOS"/>.</summary>
    public IosSurfaceHost? IosHost { get; }

    /// <summary>Active mobile IME bridge (<see cref="AndroidImeBridge"/> or <see cref="IosImeBridge"/>).</summary>
    public IImeBridge ImeBridge { get; }

    /// <summary>Active virtual keyboard controller.</summary>
    public IVirtualKeyboardController VirtualKeyboard { get; }

    /// <summary>Active mobile clipboard bridge (<see cref="AndroidClipboard"/> or <see cref="IosClipboard"/>).</summary>
    public IClipboard Clipboard { get; }

    /// <summary>Active mobile accessibility bridge (<see cref="AndroidAccessibilityBridge"/> or <see cref="IosAccessibilityBridge"/>).</summary>
    public IAccessibilityBridge AccessibilityBridge { get; }

    /// <summary>Active UI-thread async dispatcher for marshalling background continuations safely onto the mobile UI thread.</summary>
    public IUiDispatcher Dispatcher => _dispatcher;

    /// <summary>Mobile OS does not provide a desktop system tray (<see cref="UnsupportedSystemTrayIcon.Instance"/>).</summary>
    public ISystemTrayIcon SystemTray => UnsupportedSystemTrayIcon.Instance;

    /// <summary>Active mobile notification center (<see cref="AndroidNotificationCenter"/> or <see cref="IosNotificationCenter"/>).</summary>
    public INotificationCenter Notifications { get; }

    /// <summary>Active mobile runtime permission service (native Android/iOS implementation or <see cref="HeadlessMobilePermissionService"/>).</summary>
    public IMobilePermissionService Permissions { get; }

    /// <summary>Active mobile device feature service (native Android/iOS implementation or <see cref="HeadlessMobileDeviceFeatureService"/>).</summary>
    public IMobileDeviceFeatureService DeviceFeatures { get; }

    /// <summary>Active mobile tactile haptic feedback service (native Android/iOS implementation or <see cref="HeadlessMobileHapticsService"/>).</summary>
    public IMobileHapticsService Haptics { get; }

    /// <inheritdoc />
    public IFileDialogService FileDialogs { get; }

    /// <summary>Active mobile system share sheet service (native Android/iOS implementation or <see cref="HeadlessMobileShareService"/>).</summary>
    public IMobileShareService Share { get; }

    /// <summary>Active mobile motion and environmental sensor service (native Android/iOS implementation or <see cref="HeadlessMobileSensorService"/>).</summary>
    public IMobileSensorService Sensors { get; }

    /// <summary>Active mobile biometric authentication service (native Android/iOS implementation or <see cref="HeadlessMobileBiometricService"/>).</summary>
    public IMobileBiometricService Biometrics { get; }

    /// <summary>Active mobile GPS/geolocation service (native Android/iOS implementation or <see cref="HeadlessMobileLocationService"/>).</summary>
    public IMobileLocationService Location { get; }

    /// <summary>Active mobile live in-app camera viewfinder service (native Android/iOS implementation or <see cref="HeadlessMobileCameraPreviewService"/>).</summary>
    public IMobileCameraPreviewService CameraPreview { get; }

    /// <summary>Active mobile Dynamic Island / Live Activity service (iOS ActivityKit, Android Live Updates, or <see cref="HeadlessMobileLiveActivityService"/>).</summary>
    public IMobileLiveActivityService LiveActivities { get; }

    /// <inheritdoc />
    public SurfaceState SurfaceState => _lifecycleHost.SurfaceState;

    /// <inheritdoc />
    public MobileAppLifecycleState AppLifecycleState => _lifecycleHost.AppLifecycleState;

    /// <inheritdoc />
    public MobileOrientation Orientation => _lifecycleHost.Orientation;

    /// <summary>Latest foldable display posture, crease bounds, and OS accessibility font scale reported by the underlying host.</summary>
    public MobileDisplayPosture DisplayPosture
        => AndroidHost?.DisplayPosture ?? IosHost?.DisplayPosture ?? MobileDisplayPosture.Default;

    /// <summary>Latest OS accessibility font scale reported by the underlying host (defaults to <c>1.0</c>).</summary>
    public float FontScale => DisplayPosture.FontScale;

    /// <inheritdoc />
    public WindowMetrics CurrentMetrics => _lifecycleHost.CurrentMetrics;

    /// <summary>Raised when the underlying mobile surface is destroyed (Android <c>surfaceDestroyed</c> or iOS Metal surface teardown).</summary>
    public event Action? SurfaceDestroyed;

    /// <summary>Raised when the underlying mobile surface is created or recreated.</summary>
    public event Action? SurfaceRecreated;

    /// <inheritdoc />
    public event Action<SurfaceState>? SurfaceStateChanged;

    /// <inheritdoc />
    public event Action<MobileAppLifecycleState>? AppLifecycleChanged;

    /// <inheritdoc />
    public event Action<SafeAreaInsets>? SafeAreaChanged;

    /// <summary>Raised whenever foldable display posture, hinge crease bounds, or OS accessibility <see cref="FontScale"/> changes.</summary>
    public event Action<MobileDisplayPosture>? DisplayPostureChanged;

    /// <summary>Links a <see cref="TouchInputRouter"/> to the underlying host for automatic cancellation on surface loss.</summary>
    public void AttachTouchRouter(TouchInputRouter? router)
    {
        AndroidHost?.AttachTouchRouter(router);
        IosHost?.AttachTouchRouter(router);
    }

    /// <inheritdoc />
    public IRenderBackend CreateRenderBackend() => CreateRenderBackend(factory: null);

    /// <summary>Creates and attaches an <see cref="IRenderBackend"/> using <paramref name="factory"/> (or <see cref="DefaultRenderBackendFactory"/> / headless fallback).</summary>
    public IRenderBackend CreateRenderBackend(IWowUIRenderBackendFactory? factory)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (IosHost is not null)
        {
            return IosHost.CreateRenderBackend(factory);
        }

        if (AndroidHost is not null)
        {
            return AndroidHost.CreateRenderBackend(factory);
        }

        var effectiveFactory = factory ?? DefaultRenderBackendFactory;
        if (effectiveFactory is null)
        {
            return new MobileHeadlessFallbackBackend(PreferredExecutionMode);
        }

        var metrics = CurrentMetrics;
        var physW = Math.Max(1, (int)MathF.Round(metrics.LogicalWidth * metrics.ScaleFactor));
        var physH = Math.Max(1, (int)MathF.Round(metrics.LogicalHeight * metrics.ScaleFactor));
        var headless = NativeRenderSurface.CreateHeadless(physW, physH, metrics.ScaleFactor);
        var creationOptions = new RenderBackendCreationOptions(ExecutionMode: PreferredExecutionMode);
        return effectiveFactory.CreateBackend(in headless, in creationOptions);
    }

    /// <inheritdoc />
    public void OnSurfaceCreated(nint nativeSurfaceHandle, int physicalWidth, int physicalHeight, float scaleFactor)
        => _lifecycleHost.OnSurfaceCreated(nativeSurfaceHandle, physicalWidth, physicalHeight, scaleFactor);

    /// <inheritdoc />
    public void OnSurfaceChanged(int physicalWidth, int physicalHeight, float scaleFactor)
        => _lifecycleHost.OnSurfaceChanged(physicalWidth, physicalHeight, scaleFactor);

    /// <inheritdoc />
    public void OnSurfaceDestroyed()
        => _lifecycleHost.OnSurfaceDestroyed();

    /// <inheritdoc />
    public void OnAppLifecycleChanged(MobileAppLifecycleState state)
        => _lifecycleHost.OnAppLifecycleChanged(state);

    /// <inheritdoc />
    public void OnSafeAreaChanged(SafeAreaInsets safeArea)
        => _lifecycleHost.OnSafeAreaChanged(safeArea);

    /// <summary>Updates foldable display posture, crease bounds, and OS accessibility font scale on the underlying mobile host.</summary>
    public void SetDisplayPosture(MobileDisplayPosture posture)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        AndroidHost?.SetDisplayPosture(posture);
        IosHost?.SetDisplayPosture(posture);
    }

    /// <summary>Notifies the host of an updated <see cref="MobileDisplayPosture"/> snapshot.</summary>
    public void OnDisplayPostureChanged(MobileDisplayPosture posture)
        => SetDisplayPosture(posture);

    /// <summary>Updates OS accessibility font scale on the underlying mobile host while preserving current foldable posture.</summary>
    public void SetFontScale(float fontScale)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        AndroidHost?.SetFontScale(fontScale);
        IosHost?.SetFontScale(fontScale);
    }

    /// <summary>Backward-compatible convenience helper triggering Android surface loss.</summary>
    public void NotifyAndroidSurfaceLost()
    {
        if (AndroidHost is not null && AndroidHost.SurfaceState != SurfaceState.Lost)
        {
            AndroidHost.OnSurfaceDestroyed();
            return;
        }

        SurfaceDestroyed?.Invoke();
    }

    /// <summary>Backward-compatible convenience helper triggering Android surface creation/recreation.</summary>
    public void NotifyAndroidSurfaceCreated(nint nativeWindowHandle = 0x1001)
    {
        if (AndroidHost is not null)
        {
            var m = AndroidHost.CurrentMetrics;
            var physW = Math.Max(1, (int)MathF.Round(m.LogicalWidth * m.ScaleFactor));
            var physH = Math.Max(1, (int)MathF.Round(m.LogicalHeight * m.ScaleFactor));
            AndroidHost.OnSurfaceCreated(nativeWindowHandle, physW, physH, m.ScaleFactor);
            return;
        }

        SurfaceRecreated?.Invoke();
    }

    /// <inheritdoc />
    public void RequestAnimationFrame(Action onFrame)
    {
        ArgumentNullException.ThrowIfNull(onFrame);
        ObjectDisposedException.ThrowIf(_disposed, this);

        if (AndroidHost is not null && !AndroidHost.Choreographer.IsPaused)
        {
            AndroidHost.Choreographer.RequestNextFrame(onFrame);
            _ = AndroidHost.Choreographer.OnVsyncTick();
            return;
        }

        if (IosHost is not null && !IosHost.DisplayLink.IsPaused)
        {
            IosHost.DisplayLink.RequestNextFrame(onFrame);
            _ = IosHost.DisplayLink.OnDisplayLinkTick();
            return;
        }

        onFrame();
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        AndroidHost?.Dispose();
        IosHost?.Dispose();
    }
}
