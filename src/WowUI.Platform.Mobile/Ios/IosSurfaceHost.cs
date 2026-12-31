using WowUI.Core;
using WowUI.Platform.Abstractions;
using WowUI.Rendering.Abstractions;

namespace WowUI.Platform.Mobile.Ios;

/// <summary>Configuration options for <see cref="IosSurfaceHost"/>.</summary>
public sealed class IosSurfaceHostOptions
{
    /// <summary>Initial logical display width in UIKit points (default 393pt — iPhone 15 Pro).</summary>
    public float InitialLogicalWidth { get; init; } = 393f;

    /// <summary>Initial logical display height in UIKit points (default 852pt — iPhone 15 Pro).</summary>
    public float InitialLogicalHeight { get; init; } = 852f;

    /// <summary>Initial Retina <c>contentScaleFactor</c> (2.0 for 2x displays, 3.0 for 3x Super Retina).</summary>
    public float InitialScaleFactor { get; init; } = 3f;

    /// <summary>Initial safe-area insets (defaults to Dynamic Island portrait).</summary>
    public SafeAreaInsets InitialSafeArea { get; init; } = IosSafeAreaObserver.DynamicIslandPortrait;

    /// <summary>Initial display posture and Dynamic Type font scale factor (defaults to flat <c>1.0x</c>).</summary>
    public MobileDisplayPosture InitialDisplayPosture { get; init; } = MobileDisplayPosture.Default;

    /// <summary>Enables 120Hz ProMotion frame rate range on <see cref="IosDisplayLinkPacer"/>.</summary>
    public bool EnableProMotion { get; init; } = true;

    /// <summary>Preferred rendering execution mode (defaults to dual-thread pipelined).</summary>
    public RenderExecutionMode PreferredExecutionMode { get; init; } = RenderExecutionMode.DualThreadPipelined;

    /// <summary>Optional pluggable render backend factory used by <see cref="IosSurfaceHost.CreateRenderBackend()"/>.</summary>
    public IWowUIRenderBackendFactory? RenderBackendFactory { get; init; }

    /// <summary>Optional <c>CAMetalLayer</c> driver override for deterministic headless unit tests.</summary>
    public IIosMetalLayerDriver? MetalLayerDriver { get; init; }

    /// <summary>Optional controllable time source for <c>CADisplayLink</c> and touch gesture tests.</summary>
    public TimeProvider? TimeProvider { get; init; }

    /// <summary>Optional render backend surface bridge override for deterministic verification.</summary>
    public IIosSurfaceBackendBridge? BackendBridge { get; init; }

    /// <summary>
    /// Controls whether <see cref="ImpellerIosSurfaceBridge"/> invokes the active <see cref="IWowUIRenderBackendFactory"/>'s
    /// live multi-platform Metal attach/detach/reattach APIs directly. Defaults to <see cref="OperatingSystem.IsIOS"/>;
    /// tests can set this to <see langword="true"/> to exercise the full backend attachment path off-device.
    /// </summary>
    public bool? AttachNativeImpeller { get; init; }

    /// <summary>Optional iOS notification adapter overriding native <c>UNUserNotificationCenter</c>.</summary>
    public IIosNotificationAdapter? NotificationAdapter { get; init; }

    /// <summary>Optional iOS clipboard adapter overriding <see cref="IosClipboard"/>'s default ObjC <c>UIPasteboard</c> bridge.</summary>
    public IIosClipboardAdapter? ClipboardAdapter { get; init; }

    /// <summary>Optional UIKit responder adapter connecting <see cref="IosImeBridge"/> to <c>UIResponder</c> first-responder soft keyboard control.</summary>
    public IIosTextInputResponderAdapter? TextInputResponderAdapter { get; init; }

    /// <summary>Optional runtime permission service overriding <see cref="HeadlessMobilePermissionService"/>.</summary>
    public IMobilePermissionService? PermissionService { get; init; }

    /// <summary>Optional mobile device feature service overriding <see cref="HeadlessMobileDeviceFeatureService"/>.</summary>
    public IMobileDeviceFeatureService? DeviceService { get; init; }

    /// <summary>Optional mobile haptic feedback service overriding <see cref="HeadlessMobileHapticsService"/>.</summary>
    public IMobileHapticsService? HapticsService { get; init; }

    /// <summary>Optional mobile file/folder dialog service overriding <see cref="UnsupportedFileDialogService.Instance"/>.</summary>
    public IFileDialogService? FileDialogService { get; init; }

    /// <summary>Optional mobile OS share sheet service overriding <see cref="HeadlessMobileShareService"/>.</summary>
    public IMobileShareService? ShareService { get; init; }

    /// <summary>Optional mobile motion/environmental sensor service overriding <see cref="HeadlessMobileSensorService"/>.</summary>
    public IMobileSensorService? SensorService { get; init; }

    /// <summary>Optional mobile biometric authentication service overriding <see cref="HeadlessMobileBiometricService"/>.</summary>
    public IMobileBiometricService? BiometricService { get; init; }

    /// <summary>Optional mobile GPS/location service overriding <see cref="HeadlessMobileLocationService"/>.</summary>
    public IMobileLocationService? LocationService { get; init; }

    /// <summary>Optional mobile live camera viewfinder service overriding <see cref="HeadlessMobileCameraPreviewService"/>.</summary>
    public IMobileCameraPreviewService? CameraPreviewService { get; init; }

    /// <summary>Optional mobile Dynamic Island / ActivityKit service overriding <see cref="IosMobileLiveActivityService"/>.</summary>
    public IMobileLiveActivityService? LiveActivityService { get; init; }
}

/// <summary>
/// Adapter bridging <see cref="IosSurfaceHost"/> Metal layer lifecycle onto an <see cref="IRenderBackend"/>'s
/// multi-platform Metal attachment APIs.
/// </summary>
public interface IIosSurfaceBackendBridge : IDisposable
{
    bool IsMetalAttached { get; }
    int MetalAttachCount { get; }
    int SurfaceDetachCount { get; }

    void AttachMetal(
        IRenderBackend backend,
        IosMetalDrawableSource drawableSource,
        int physicalWidth,
        int physicalHeight,
        float scaleFactor);

    void DetachSurfaceKeepContext(IRenderBackend backend);
    void OnSurfaceChanged(IRenderBackend backend, int physicalWidth, int physicalHeight, float scaleFactor);
}

/// <summary>
/// Default <see cref="IIosSurfaceBackendBridge"/> dispatching Metal drawable attachment onto the active
/// <see cref="IWowUIRenderBackendFactory.AttachSurface"/> and <see cref="IRenderBackend.DetachSurfaceKeepContext"/> APIs.
/// On non-iOS headless hosts (when <see cref="AttachNativeImpeller"/> is false), safely preserves headless
/// frame submission without invoking absent Metal runtime entry points.
/// </summary>
public sealed class ImpellerIosSurfaceBridge(bool? attachNativeImpeller = null, IWowUIRenderBackendFactory? factory = null) : IIosSurfaceBackendBridge
{
    private IWowUIRenderBackendFactory? _factory = factory;
    private bool _hasAttachedContextOnce;

    /// <summary>When true, invokes the active factory's native Metal attach/detach/reattach methods directly.</summary>
    public bool AttachNativeImpeller { get; } = attachNativeImpeller ?? OperatingSystem.IsIOS();

    public bool IsMetalAttached { get; private set; }
    public int MetalAttachCount { get; private set; }
    public int MetalReattachCount { get; private set; }
    public int SurfaceDetachCount { get; private set; }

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

    public void AttachMetal(
        IRenderBackend backend,
        IosMetalDrawableSource drawableSource,
        int physicalWidth,
        int physicalHeight,
        float scaleFactor)
    {
        ArgumentNullException.ThrowIfNull(backend);
        ArgumentNullException.ThrowIfNull(drawableSource);

        var isReattach = _hasAttachedContextOnce && !IsMetalAttached;
        if (AttachNativeImpeller && ResolveCompatibleFactory(backend) is { } factory)
        {
            var surface = NativeRenderSurface.CreateMetal(drawableSource, physicalWidth, physicalHeight, scaleFactor);
            factory.AttachSurface(backend, in surface);
            if (isReattach)
            {
                MetalReattachCount++;
            }
        }
        else
        {
            backend.OnSurfaceChanged(physicalWidth, physicalHeight, scaleFactor);
        }

        _hasAttachedContextOnce = true;
        IsMetalAttached = true;
        MetalAttachCount++;
    }

    public void DetachSurfaceKeepContext(IRenderBackend backend)
    {
        ArgumentNullException.ThrowIfNull(backend);
        if (!IsMetalAttached)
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

        IsMetalAttached = false;
        SurfaceDetachCount++;
    }

    public void OnSurfaceChanged(IRenderBackend backend, int physicalWidth, int physicalHeight, float scaleFactor)
    {
        ArgumentNullException.ThrowIfNull(backend);
        backend.OnSurfaceChanged(physicalWidth, physicalHeight, scaleFactor);
    }

    public void Dispose()
    {
        IsMetalAttached = false;
        _hasAttachedContextOnce = false;
    }
}

/// <summary>
/// iOS <c>UIView</c> / <c>CAMetalLayer</c> platform host implementing:
/// <list type="bullet">
///   <item>Pure-native Objective-C runtime (<c>/usr/lib/libobjc.A.dylib</c>) <c>CAMetalLayer</c> binding with Retina 2x/3x <c>contentScaleFactor</c> scaling.</item>
///   <item><see cref="IosDisplayLinkPacer"/> (<c>CADisplayLink</c> 60/120Hz ProMotion + background pause preventing Metal GPU kills).</item>
///   <item><see cref="IosSafeAreaObserver"/> (Dynamic Island / notch / home indicator + <c>UIKeyboardWillShow</c>/<c>Hide</c> into <see cref="WindowMetrics.SafeArea"/>).</item>
///   <item><see cref="IosImeBridge"/> (<c>UITextInput</c>), <see cref="IosClipboard"/> (<c>UIPasteboard</c>), and <see cref="IosAccessibilityBridge"/> (<c>UIAccessibility</c>).</item>
/// </list>
/// </summary>
public sealed class IosSurfaceHost : ISurfaceLifecycleHost, IDisposable
{
    private readonly IosSurfaceHostOptions _options;
    private readonly IIosMetalLayerDriver _metalDriver;
    private readonly ImpellerIosSurfaceBridge? _defaultBackendBridge;
    private readonly bool _ownsBackendBridge;
    private readonly bool _ownsDeviceFeatures;
    private readonly bool _ownsSensors;
    private readonly bool _ownsLocation;
    private readonly bool _ownsCameraPreview;
    private readonly bool _ownsLiveActivities;
    private IWowUIRenderBackendFactory? _activeFactory;
    private TouchInputRouter? _touchRouter;
    private bool _hasCreatedSurfaceBefore;
    private bool _disposed;

    public IosSurfaceHost(IosSurfaceHostOptions? options = null)
    {
        _options = options ?? new IosSurfaceHostOptions();
        _metalDriver = _options.MetalLayerDriver ?? LiveIosMetalLayerDriver.Shared;
        _activeFactory = _options.RenderBackendFactory;

        if (_options.BackendBridge is not null)
        {
            _ownsBackendBridge = false;
            BackendBridge = _options.BackendBridge;
        }
        else
        {
            _ownsBackendBridge = true;
            _defaultBackendBridge = new ImpellerIosSurfaceBridge(_options.AttachNativeImpeller, _activeFactory);
            BackendBridge = _defaultBackendBridge;
        }

        SafeAreaObserver = new IosSafeAreaObserver(_options.InitialSafeArea, _options.InitialDisplayPosture);
        DisplayLink = new IosDisplayLinkPacer(_options.EnableProMotion, _options.TimeProvider);
        ImeBridge = new IosImeBridge(SafeAreaObserver, _options.TextInputResponderAdapter);
        Clipboard = new IosClipboard(_options.ClipboardAdapter);
        AccessibilityBridge = new IosAccessibilityBridge();
        Notifications = new IosNotificationCenter(_options.NotificationAdapter);
        Permissions = _options.PermissionService ?? new HeadlessMobilePermissionService();
        _ownsDeviceFeatures = _options.DeviceService is null;
        DeviceFeatures = _options.DeviceService ?? new HeadlessMobileDeviceFeatureService(Notifications);
        Haptics = _options.HapticsService ?? new HeadlessMobileHapticsService();
        FileDialogs = _options.FileDialogService ?? UnsupportedFileDialogService.Instance;
        Share = _options.ShareService ?? new HeadlessMobileShareService();
        _ownsSensors = _options.SensorService is null;
        Sensors = _options.SensorService ?? new HeadlessMobileSensorService(timeProvider: _options.TimeProvider);
        Biometrics = _options.BiometricService ?? new HeadlessMobileBiometricService();
        _ownsLocation = _options.LocationService is null;
        Location = _options.LocationService ?? new HeadlessMobileLocationService(Permissions, _options.TimeProvider);
        _ownsCameraPreview = _options.CameraPreviewService is null;
        CameraPreview = _options.CameraPreviewService ?? new HeadlessMobileCameraPreviewService(Permissions, _options.TimeProvider);
        _ownsLiveActivities = _options.LiveActivityService is null;
        LiveActivities = _options.LiveActivityService ?? new IosMobileLiveActivityService(fallbackNotifications: Notifications);

        var scale = MathF.Max(1f, _options.InitialScaleFactor);
        PhysicalWidth = Math.Max(1, (int)MathF.Round(_options.InitialLogicalWidth * scale));
        PhysicalHeight = Math.Max(1, (int)MathF.Round(_options.InitialLogicalHeight * scale));
        CurrentMetrics = new WindowMetrics(
            _options.InitialLogicalWidth,
            _options.InitialLogicalHeight,
            scale,
            SafeAreaObserver.CurrentSafeArea);

        SafeAreaObserver.SafeAreaChanged += OnObserverSafeAreaChanged;
        SafeAreaObserver.DisplayPostureChanged += OnObserverDisplayPostureChanged;
    }

    /// <summary>QuartzCore <c>CADisplayLink</c> 60/120Hz ProMotion frame pacer.</summary>
    public IosDisplayLinkPacer DisplayLink { get; }

    /// <summary>Hardware safe-area and virtual keyboard inset observer.</summary>
    public IosSafeAreaObserver SafeAreaObserver { get; }

    /// <summary>UIKit <c>UITextInput</c> IME and virtual keyboard controller.</summary>
    public IosImeBridge ImeBridge { get; }

    /// <summary>UIKit <c>UIPasteboard</c> clipboard bridge.</summary>
    public IosClipboard Clipboard { get; }

    /// <summary>UIKit <c>UIAccessibility</c> / VoiceOver bridge over <c>SemanticsTree</c>.</summary>
    public IosAccessibilityBridge AccessibilityBridge { get; }

    /// <summary>iOS <c>UNUserNotificationCenter</c> notification center.</summary>
    public IosNotificationCenter Notifications { get; }

    /// <summary>Mobile runtime permission service (native iOS frameworks or headless simulator).</summary>
    public IMobilePermissionService Permissions { get; }

    /// <summary>Mobile device feature service (native iOS device capabilities or headless fallback).</summary>
    public IMobileDeviceFeatureService DeviceFeatures { get; }

    /// <summary>iOS tactile haptic feedback service (native Taptic Engine generators or headless fallback).</summary>
    public IMobileHapticsService Haptics { get; }

    /// <summary>iOS native document/folder picker service (<c>UIDocumentPickerViewController</c>).</summary>
    public IFileDialogService FileDialogs { get; }

    /// <summary>iOS native share sheet service (<c>UIActivityViewController</c>).</summary>
    public IMobileShareService Share { get; }

    /// <summary>iOS CoreMotion and relative altimeter sensor service (<c>CMMotionManager</c>/<c>CMAltimeter</c> or headless fallback).</summary>
    public IMobileSensorService Sensors { get; }

    /// <summary>iOS Face ID / Touch ID biometric authentication service (<c>LAContext</c> or headless fallback).</summary>
    public IMobileBiometricService Biometrics { get; }

    /// <summary>iOS CoreLocation GPS/GNSS service (<c>CLLocationManager</c> or headless fallback).</summary>
    public IMobileLocationService Location { get; }

    /// <summary>iOS live in-app AVCaptureSession viewfinder service (<c>IosMobileCameraPreviewService</c> or headless fallback).</summary>
    public IMobileCameraPreviewService CameraPreview { get; }

    /// <summary>iOS 16.2+ Dynamic Island / ActivityKit bridge service (<see cref="IosMobileLiveActivityService"/>).</summary>
    public IMobileLiveActivityService LiveActivities { get; }

    /// <summary>Bound <c>UIView</c> native pointer (optional diagnostic handle).</summary>
    public nint ViewHandle { get; private set; }

    /// <summary>Bound <c>CAMetalLayer</c> native pointer (0 when no layer is attached).</summary>
    public nint MetalLayerHandle { get; private set; }

    /// <summary>Active Metal drawable source wrapping <see cref="MetalLayerHandle"/>, or null when detached.</summary>
    public IosMetalDrawableSource? DrawableSource { get; private set; }

    /// <summary>Current physical drawable width in pixels.</summary>
    public int PhysicalWidth { get; private set; }

    /// <summary>Current physical drawable height in pixels.</summary>
    public int PhysicalHeight { get; private set; }

    /// <summary>Attached <see cref="IRenderBackend"/>, if any.</summary>
    public IRenderBackend? RenderBackend { get; private set; }

    /// <summary>Exposes the active surface backend bridge for lifecycle diagnostics and tests.</summary>
    public IIosSurfaceBackendBridge BackendBridge { get; }

    /// <summary>Total number of <see cref="OnSurfaceCreated"/> transitions observed.</summary>
    public int SurfaceCreationCount { get; private set; }

    /// <summary>Total number of <see cref="OnSurfaceDestroyed"/> transitions observed.</summary>
    public int SurfaceDestructionCount { get; private set; }

    /// <summary>Total number of surface recreations following a prior <see cref="OnSurfaceCreated"/>.</summary>
    public int SurfaceRecreationCount { get; private set; }

    /// <summary>Number of redraw requests triggered by layer creation, Retina resize, or foreground resume.</summary>
    public int RedrawRequestCount { get; private set; }

    /// <inheritdoc />
    public SurfaceState SurfaceState { get; private set; }

    /// <inheritdoc />
    public MobileAppLifecycleState AppLifecycleState { get; private set; }

    /// <inheritdoc />
    public MobileOrientation Orientation { get; private set; }

    /// <summary>Latest display posture and Dynamic Type accessibility font scale reported on this iOS host.</summary>
    public MobileDisplayPosture DisplayPosture => SafeAreaObserver.CurrentDisplayPosture;

    /// <summary>Latest Dynamic Type accessibility font scale reported on this iOS host (defaults to <c>1.0</c>).</summary>
    public float FontScale => SafeAreaObserver.FontScale;

    /// <inheritdoc />
    public WindowMetrics CurrentMetrics { get; private set; }

    /// <inheritdoc />
    public event Action<SurfaceState>? SurfaceStateChanged;

    /// <inheritdoc />
    public event Action<MobileAppLifecycleState>? AppLifecycleChanged;

    /// <inheritdoc />
    public event Action<SafeAreaInsets>? SafeAreaChanged;

    /// <summary>Raised whenever display posture or Dynamic Type <see cref="FontScale"/> changes.</summary>
    public event Action<MobileDisplayPosture>? DisplayPostureChanged;

    /// <summary>Raised when the initial <c>CAMetalLayer</c> surface becomes active.</summary>
    public event Action? SurfaceCreated;

    /// <summary>Raised when a previously created or destroyed surface is reattached with a new <c>CAMetalLayer</c>.</summary>
    public event Action? SurfaceRecreated;

    /// <summary>Raised when the active <c>CAMetalLayer</c> surface is detached or destroyed.</summary>
    public event Action? SurfaceDestroyed;

    /// <summary>Raised whenever <see cref="CurrentMetrics"/> changes.</summary>
    public event Action<WindowMetrics>? MetricsChanged;

    /// <summary>Raised whenever a new Metal frame should be rendered.</summary>
    public event Action? RedrawRequested;

    /// <summary>Links a <see cref="TouchInputRouter"/> so active gestures cancel on backgrounding or surface loss.</summary>
    public void AttachTouchRouter(TouchInputRouter? router) => _touchRouter = router;

    /// <summary>Creates and attaches an <see cref="IRenderBackend"/> configured for Metal or headless fallback.</summary>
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
            var headlessSurface = NativeRenderSurface.CreateHeadless(PhysicalWidth, PhysicalHeight, CurrentMetrics.ScaleFactor);
            var creationOptions = new RenderBackendCreationOptions(ExecutionMode: _options.PreferredExecutionMode);
            backend = effectiveFactory.CreateBackend(in headlessSurface, in creationOptions);
        }

        AttachRenderBackend(backend, effectiveFactory);
        return backend;
    }

    /// <summary>Attaches an externally constructed <see cref="IRenderBackend"/> to this iOS Metal host.</summary>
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

        RenderBackend = backend;
        if (SurfaceState == SurfaceState.Active && DrawableSource is not null)
        {
            BackendBridge.AttachMetal(backend, DrawableSource, PhysicalWidth, PhysicalHeight, CurrentMetrics.ScaleFactor);
        }
    }

    /// <summary>
    /// Attaches a UIKit <c>UIView</c> and its backing <c>CAMetalLayer</c> using logical points and Retina <paramref name="contentScaleFactor"/>.
    /// Defers cleanly without mutating <c>CAMetalLayer</c> when <paramref name="logicalWidth"/> or <paramref name="logicalHeight"/> is non-positive.
    /// </summary>
    public void AttachMetalView(
        nint uiViewHandle,
        nint caMetalLayerHandle,
        float logicalWidth,
        float logicalHeight,
        float contentScaleFactor)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (!float.IsFinite(logicalWidth) || !float.IsFinite(logicalHeight) || logicalWidth <= 0f || logicalHeight <= 0f)
        {
            return;
        }

        var scale = float.IsFinite(contentScaleFactor) ? MathF.Max(1f, contentScaleFactor) : 1f;
        var physW = (int)MathF.Round(logicalWidth * scale);
        var physH = (int)MathF.Round(logicalHeight * scale);
        if (physW <= 0 || physH <= 0)
        {
            return;
        }

        ViewHandle = uiViewHandle;
        OnSurfaceCreated(caMetalLayerHandle, physW, physH, scale);
    }

    /// <inheritdoc />
    public void OnSurfaceCreated(nint nativeSurfaceHandle, int physicalWidth, int physicalHeight, float scaleFactor)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (nativeSurfaceHandle == 0)
        {
            throw new ArgumentException("CAMetalLayer handle must be non-zero.", nameof(nativeSurfaceHandle));
        }

        if (physicalWidth <= 0 || physicalHeight <= 0)
        {
            return;
        }

        if (DrawableSource is not null)
        {
            DrawableSource.SetBackgroundSuspended(true);
            if (RenderBackend is { } existingBackend)
            {
                BackendBridge.DetachSurfaceKeepContext(existingBackend);
            }
            DrawableSource.Dispose();
            DrawableSource = null;
        }

        var isRecreation = _hasCreatedSurfaceBefore;
        var clampedScale = float.IsFinite(scaleFactor) ? MathF.Max(1f, scaleFactor) : 1f;
        MetalLayerHandle = nativeSurfaceHandle;

        try
        {
            UpdateMetricsCore(physicalWidth, physicalHeight, clampedScale);

            DrawableSource = new IosMetalDrawableSource(
                nativeSurfaceHandle,
                PhysicalWidth,
                PhysicalHeight,
                clampedScale,
                _metalDriver);

            var isBackground = AppLifecycleState is MobileAppLifecycleState.Paused or MobileAppLifecycleState.Stopped or MobileAppLifecycleState.Destroyed;
            DrawableSource.SetBackgroundSuspended(isBackground);

            if (RenderBackend is { } backend)
            {
                BackendBridge.AttachMetal(backend, DrawableSource, PhysicalWidth, PhysicalHeight, clampedScale);
            }
        }
        catch
        {
            // Roll back partially attached Metal drawable source and backend attachment on failure.
            if (RenderBackend is { } failedBackend)
            {
                BackendBridge.DetachSurfaceKeepContext(failedBackend);
            }

            DrawableSource?.SetBackgroundSuspended(true);
            DrawableSource?.Dispose();
            DrawableSource = null;
            MetalLayerHandle = 0;
            DisplayLink.UpdateSurfaceState(SurfaceState.Lost);
            TransitionSurfaceState(SurfaceState.Lost);
            throw;
        }

        _hasCreatedSurfaceBefore = true;
        SurfaceCreationCount++;
        if (isRecreation)
        {
            SurfaceRecreationCount++;
        }

        TransitionSurfaceState(SurfaceState.Active);
        DisplayLink.UpdateSurfaceState(SurfaceState.Active);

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
        if (physicalWidth <= 0 || physicalHeight <= 0)
        {
            return;
        }

        var clampedScale = float.IsFinite(scaleFactor) ? MathF.Max(1f, scaleFactor) : 1f;
        var dimensionsOrScaleChanged =
            physicalWidth != PhysicalWidth
            || physicalHeight != PhysicalHeight
            || MathF.Abs(clampedScale - CurrentMetrics.ScaleFactor) > 0.0001f
            || (DrawableSource is not null && (DrawableSource.PhysicalWidth != physicalWidth || DrawableSource.PhysicalHeight != physicalHeight));

        if (dimensionsOrScaleChanged && RenderBackend is { } flushBackend)
        {
            // Drain in-flight DualThread Raster frames before mutating CAMetalLayer.drawableSize on the UI thread.
            flushBackend.Flush();
        }

        UpdateMetricsCore(physicalWidth, physicalHeight, clampedScale);

        // Mutate CAMetalLayer contentsScale/drawableSize strictly on the UI thread after draining Raster.
        if (dimensionsOrScaleChanged)
        {
            DrawableSource?.ApplyLayerGeometryOnMainThread(PhysicalWidth, PhysicalHeight, clampedScale);
        }

        if (RenderBackend is { } backend)
        {
            BackendBridge.OnSurfaceChanged(backend, PhysicalWidth, PhysicalHeight, clampedScale);
        }

        if (SurfaceState == SurfaceState.Active && PhysicalWidth > 0 && PhysicalHeight > 0)
        {
            RequestRedraw();
        }
    }

    /// <summary>
    /// Handles a UIKit Retina <c>contentScaleFactor</c> change (e.g. 2x -> 3x or external AirPlay/display move),
    /// preserving logical point dimensions while recomputing physical <c>CAMetalLayer.drawableSize</c>.
    /// </summary>
    public void OnRetinaScaleChanged(float newContentScaleFactor)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (CurrentMetrics.LogicalWidth <= 0f || CurrentMetrics.LogicalHeight <= 0f)
        {
            return;
        }

        var clampedScale = float.IsFinite(newContentScaleFactor) ? MathF.Max(1f, newContentScaleFactor) : 1f;
        var physW = Math.Max(1, (int)MathF.Round(CurrentMetrics.LogicalWidth * clampedScale));
        var physH = Math.Max(1, (int)MathF.Round(CurrentMetrics.LogicalHeight * clampedScale));
        OnSurfaceChanged(physW, physH, clampedScale);
    }

    /// <inheritdoc />
    public void OnSurfaceDestroyed()
    {
        if (_disposed || (SurfaceState == SurfaceState.Lost && MetalLayerHandle == 0))
        {
            return;
        }

        _touchRouter?.CancelAllActiveTouches();
        DisplayLink.UpdateSurfaceState(SurfaceState.Lost);
        DrawableSource?.SetBackgroundSuspended(true);

        if (RenderBackend is { } backend)
        {
            BackendBridge.DetachSurfaceKeepContext(backend);
        }

        DrawableSource?.Dispose();
        DrawableSource = null;
        MetalLayerHandle = 0;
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
        var isBackground = state is MobileAppLifecycleState.Paused or MobileAppLifecycleState.Stopped or MobileAppLifecycleState.Destroyed;
        DisplayLink.UpdateLifecycleState(state);
        Sensors.SetLifecycleSuspended(isBackground);
        Location.SetLifecycleSuspended(isBackground);
        CameraPreview.SetLifecycleSuspended(isBackground);
        DrawableSource?.SetBackgroundSuspended(isBackground);
        if (isBackground && RenderBackend is { } backend)
        {
            // Drain any in-flight Raster frame AFTER blocking new drawable acquisition,
            // guaranteeing zero Metal commands execute after the app enters background.
            backend.Flush();
        }
        AppLifecycleChanged?.Invoke(state);

        if (isBackground)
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
        SafeAreaObserver.UpdateHardwareSafeArea(safeArea);
    }

    /// <summary>Updates device orientation and optionally switches hardware safe-area insets.</summary>
    public void SetOrientation(MobileOrientation orientation, SafeAreaInsets? updatedSafeArea = null)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        Orientation = orientation;
        if (updatedSafeArea.HasValue)
        {
            SafeAreaObserver.UpdateHardwareSafeArea(updatedSafeArea.Value);
        }
    }

    /// <summary>Updates display posture and Dynamic Type accessibility font scale metadata.</summary>
    public void SetDisplayPosture(MobileDisplayPosture posture)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        SafeAreaObserver.UpdateDisplayPosture(posture);
    }

    /// <summary>Updates iOS Dynamic Type accessibility font scale while preserving current posture metadata.</summary>
    public void SetFontScale(float fontScale)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        SafeAreaObserver.UpdateFontScale(fontScale);
    }

    /// <summary>Triggers a redraw request for the next active <c>CADisplayLink</c> tick.</summary>
    public void RequestRedraw()
    {
        if (_disposed)
        {
            return;
        }

        RedrawRequestCount++;
        RedrawRequested?.Invoke();
    }

    private void OnObserverSafeAreaChanged(SafeAreaInsets merged)
    {
        if (_disposed)
        {
            return;
        }

        CurrentMetrics = CurrentMetrics with { SafeArea = merged };
        SafeAreaChanged?.Invoke(merged);
        MetricsChanged?.Invoke(CurrentMetrics);
    }

    private void OnObserverDisplayPostureChanged(MobileDisplayPosture posture)
    {
        if (!_disposed)
        {
            DisplayPostureChanged?.Invoke(posture);
        }
    }

    private void UpdateMetricsCore(int physicalWidth, int physicalHeight, float scaleFactor)
    {
        PhysicalWidth = Math.Max(0, physicalWidth);
        PhysicalHeight = Math.Max(0, physicalHeight);

        var logicalWidth = PhysicalWidth > 0 ? PhysicalWidth / scaleFactor : 0f;
        var logicalHeight = PhysicalHeight > 0 ? PhysicalHeight / scaleFactor : 0f;
        CurrentMetrics = new WindowMetrics(logicalWidth, logicalHeight, scaleFactor, SafeAreaObserver.CurrentSafeArea);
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
        SafeAreaObserver.SafeAreaChanged -= OnObserverSafeAreaChanged;
        SafeAreaObserver.DisplayPostureChanged -= OnObserverDisplayPostureChanged;

        DrawableSource?.Dispose();
        DrawableSource = null;

        if (_ownsBackendBridge)
        {
            BackendBridge.Dispose();
        }

        DisplayLink.Dispose();
        ImeBridge.Dispose();
        AccessibilityBridge.Dispose();
        if (_ownsDeviceFeatures)
        {
            DeviceFeatures.Dispose();
        }
        if (_ownsSensors)
        {
            Sensors.Dispose();
        }
        if (_ownsLocation)
        {
            Location.Dispose();
        }
        if (_ownsCameraPreview)
        {
            CameraPreview.Dispose();
        }
        if (_ownsLiveActivities)
        {
            LiveActivities.Dispose();
        }

        Notifications.Dispose();
        RenderBackend = null;
        _touchRouter = null;
        ViewHandle = 0;
        MetalLayerHandle = 0;
    }
}
