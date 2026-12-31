using System.Globalization;
using WowUI.AntDesign.Charts;
using WowUI.AntDesign.Mobile;
using WowUI.Core;
using WowUI.Demo.Mobile.Components;
using WowUI.Layout;
using WowUI.Platform.Abstractions;
using WowUI.Reactive;
using WowUI.Rendering.Abstractions;
using WowUI.Router;
using WowUI.Style;

namespace WowUI.Demo.Mobile;

/// <summary>
/// Root shell for the 5-tab mobile showcase application authored with <c>WowUI.AntDesign.Mobile</c>,
/// <c>WowUI.AntDesign.Charts</c>, and <c>WowUI.Router</c> (zero dependency on desktop <c>WowUI.AntDesign</c>).
/// Holds shared reactive state and platform services while delegating page UI rendering to routed components
/// under <see cref="Pages"/>.
/// </summary>
public partial class MobileShowcaseApp : IThemeableComponent
{
    private readonly AdmTabBarItem[] _tabItems =
    [
        new("home", "Home", AdmIconName.AppOutline),
        new("charts", "Charts", AdmIconName.FilterOutline),
        new("components", "Controls", AdmIconName.UnorderedListOutline, badge: "69"),
        new("device", "Device", AdmIconName.SetOutline),
        new("permissions", "Permissions", AdmIconName.UserOutline, badgeDot: true)
    ];

    private IMobileDeviceFeatureService? _deviceService;
    private IMobileSensorService? _sensorService;
    private IMobileLocationService? _locationService;
    private WowRouter? _router;
    private IDisposable? _routerBeforeSub;
    private IDisposable? _routerAfterSub;
    private RouterOutlet? _routerOutlet;
    private NodeArena? _mountedArena;
    private readonly ReactiveScheduler _uiScheduler = ReactiveScheduler.Current;
    private NodeId _scrollContainerNode = NodeId.None;
    private int _chartEpoch = 1;
    private int _sentNotificationCount;
    private int _islandStep;
    private int _shakeCount;
    private int _cameraProbeCounter;
    private MobileGeoCoordinate? _firstGpsOrigin;

    /// <summary>Initializes the showcase state with the first GPU chart dataset batch.</summary>
    public MobileShowcaseApp()
    {
        ApplyChartDataset(epoch: 1);
    }

    /// <summary>Reactive counter incremented when the primary mobile CTA button is tapped.</summary>
    public Signal<int> ClickCount { get; } = new(0);

    /// <summary>Reactive theme status line updated by <see cref="MobileShowcaseHost"/>.</summary>
    public Signal<string> LiveThemeText { get; } = new("Theme: AntD Mobile Light");

    /// <summary>Reactive platform/backend telemetry line updated each rendered frame.</summary>
    public Signal<string> TelemetryLine { get; } = new("Mobile Ready");

    /// <summary>Reactive adaptive safe-area breakdown updated live from OS WindowInsets.</summary>
    public Signal<string> SafeAreaDetailLine { get; } = new("SafeArea: adaptive");

    /// <summary>Reactive indicator tracking whether the OS bottom navigation bar is currently visible.</summary>
    public Signal<bool> IsNavBarVisible { get; } = new(false);

    /// <summary>Reactive indicator tracking whether the OS soft keyboard (IME) is currently visible.</summary>
    public Signal<bool> IsKeyboardVisible { get; } = new(false);

    /// <summary>Human-readable label describing the detected OS bottom navigation bar state.</summary>
    public Signal<string> NavBarStatusText { get; } = new("Hidden (0dp)");

    /// <summary>Reactive indicator tracking whether Ant Design Mobile Dark theme is currently active.</summary>
    public Signal<bool> IsDarkTheme { get; } = new(false);

    /// <summary>Reactive active tab key synchronized with <see cref="WowRouter"/> and bound to <see cref="AdmTabBar"/>.</summary>
    public Signal<string> ActiveTab { get; } = new("home");

    /// <summary>True when a second-level detail route (<c>/detail/:topic</c>) is currently active.</summary>
    public Signal<bool> IsDetailRoute { get; } = new(false);

    /// <summary>True when the full-bleed immersive system-bars showcase route (<c>/immersive</c>) is currently active.</summary>
    public Signal<bool> IsImmersiveRoute { get; } = new(false);

    /// <summary>True when the dedicated native hardware &amp; Dynamic Island test lab route (<c>/lab</c>) is currently active.</summary>
    public Signal<bool> IsLabRoute { get; } = new(false);

    /// <summary>Active route parameter for <c>/detail/:topic</c>.</summary>
    public Signal<string> DetailTopic { get; } = new("impeller");

    /// <summary>Normalized active router path (for example <c>"/home"</c> or <c>"/detail/impeller"</c>).</summary>
    public Signal<string> CurrentRoutePath { get; } = new("/home");

    /// <summary>Enter transition duration applied to <see cref="RouterOutlet"/> (200ms for detail push/pop, 0ms for tab switches).</summary>
    public Signal<float> RouteTransitionMs { get; } = new(0f);

    // ---- Charts page state ----
    public Signal<float> ChartCanvasWidth { get; } = new(360f);
    public Signal<string> ChartViewMode { get; } = new("all");
    public Signal<int> ChartEpoch { get; } = new(1);
    public Signal<IReadOnlyList<ChartDatum>> AreaChartData { get; } = new([]);
    public Signal<IReadOnlyList<ChartDatum>> ColumnChartData { get; } = new([]);
    public Signal<IReadOnlyList<ChartDatum>> PieChartData { get; } = new([]);
    public Signal<double> GaugeLoadValue { get; } = new(0.76);

    // ---- Controls page state ----
    public Signal<string> ComponentFilter { get; } = new("all");
    public Signal<float> SliderValue { get; } = new(65f);
    public Signal<double> StepperValue { get; } = new(3);
    public Signal<float> RatingValue { get; } = new(4.5f);
    public Signal<bool> CheckVulkan { get; } = new(true);
    public Signal<bool> CheckEdgeToEdge { get; } = new(true);
    public Signal<bool> CheckTouchScroll { get; } = new(true);
    public Signal<bool> ToastVisible { get; } = new(false);
    public Signal<string> ToastMessage { get; } = new("Ant Design Mobile • Vulkan GPU");
    public Signal<string> ImeInputText { get; } = new(string.Empty);
    public Signal<string> ImeStatusText { get; } = new("Tap input above to open Android soft keyboard");

    // ---- Device page state ----
    public Signal<string> NotificationStatusText { get; } = new("Ready to post Android NotificationChannel alerts");
    public Signal<int> SentNotifications { get; } = new(0);
    public Signal<bool> BgServiceRunning { get; } = new(false);
    public Signal<string> BgServiceStatusText { get; } = new("Stopped");
    public Signal<string> AudioPresetKey { get; } = new("melody");
    public Signal<bool> AudioPlaying { get; } = new(false);
    public Signal<string> AudioStatusText { get; } = new("Idle • 44.1kHz PCM Synth");
    public Signal<float> AudioVolumePercent { get; } = new(70f);
    public Signal<string> CameraHardwareText { get; } = new("Probing camera hardware...");
    public Signal<string> CameraStatusText { get; } = new("Tap Open Camera to capture photo");
    public Signal<string> CapturedPhotoPath { get; } = new(string.Empty);
    public Signal<string> ClipboardStatusText { get; } = new("Ready • Native OS Clipboard");
    public Signal<string> HapticsStatusText { get; } = new("Ready • Native Tactile Feedback");
    public Signal<string> ShareFileStatusText { get; } = new("Ready • Native File Picker & Share");
    public Signal<MobileLauncherIconPreset> ActiveLauncherIcon { get; } = new(MobileLauncherIconPreset.Blue);
    public Signal<string> LauncherIconStatusText { get; } = new("Tap an icon to switch Home Screen alias");
    public Signal<string> LabSectionKey { get; } = new("all");
    public Signal<bool> LiveIslandActive { get; } = new(false);
    public Signal<bool> LiveIslandExpanded { get; } = new(false);
    public Signal<string> IslandScenarioKey { get; } = new("delivery");
    public Signal<bool> IslandMountWowUiSubtree { get; } = new(false);
    public Signal<float> LiveIslandBudgetPercent { get; } = new(0f);
    public Signal<string> LiveIslandStatusText { get; } = new("Idle • .wowui -> SwiftUI ActivityKit & Android Live Update");
    public Signal<string> LiveIslandDiagnosticsLine { get; } = new("Payload: 0 / 4096 B · SwiftUI: ready");
    public Signal<bool> LiveCameraVisible { get; } = new(false);
    public Signal<float> LiveCameraZoomSlider { get; } = new(10f);
    public Signal<string> LiveCameraHudText { get; } = new("Zero-alloc VideoFrameBuffer viewfinder ready");
    public Signal<string> LiveCameraProbeLine { get; } = new("Frame Tap: idle (open viewfinder to sample center RGB & Luma)");
    public Signal<string> LiveCameraSnappedPath { get; } = new(string.Empty);
    public Signal<bool> SensorsActive { get; } = new(false);
    public Signal<string> SensorRateKey { get; } = new("ui");
    public Signal<string> SensorHardwareMaskText { get; } = new("Hardware: probing sensors...");
    public Signal<string> SensorTelemetryText { get; } = new("Gyro 0.00, 0.00, 0.00 rad/s • Pitch 0° Roll 0° • Heading 0°");
    public Signal<string> GyroReadoutText { get; } = new("X 0.00 · Y 0.00 · Z 0.00 rad/s (|ω| 0.00)");
    public Signal<string> AccelReadoutText { get; } = new("X 0.00 · Y 0.00 · Z 9.81 m/s² (1.00g)");
    public Signal<string> MagCompassReadoutText { get; } = new("Heading 0° N · Mag (0.0, 0.0, 0.0 μT)");
    public Signal<string> AttitudeReadoutText { get; } = new("Pitch 0.0° · Roll 0.0° · Yaw 0.0°");
    public Signal<float> AttitudeRollBarPercent { get; } = new(50f);
    public Signal<float> AttitudePitchBarPercent { get; } = new(50f);
    public Signal<string> BarometerReadoutText { get; } = new("Pressure: idle (start sensors to sample hPa / Δm)");
    public Signal<int> ShakeCount { get; } = new(0);
    public Signal<string> ShakeReadoutText { get; } = new("Shakes: 0 (shake phone to test G-force threshold + haptics)");
    public Signal<string> BiometricHardwareText { get; } = new("Modality: probing...");
    public Signal<string> BiometricStatusText { get; } = new("Ready • Face ID / Touch ID / BiometricPrompt");
    public Signal<string> GpsAccuracyKey { get; } = new("best");
    public Signal<bool> GpsTrackingActive { get; } = new(false);
    public Signal<int> GpsFixCount { get; } = new(0);
    public Signal<string> GpsStatusText { get; } = new("Idle • Tap Single Fix or Start Tracking");
    public Signal<string> GpsKinematicsLine { get; } = new("Alt: -- · Speed: -- · Bearing: -- · Moved: 0.0m");

    // ---- Permissions page state ----
    public Signal<string> RuntimeLabelText { get; } = new("Headless Simulation");
    public Signal<MobilePermissionStatus> NetworkPerm { get; } = new(MobilePermissionStatus.Granted);
    public Signal<MobilePermissionStatus> NotificationPerm { get; } = new(MobilePermissionStatus.NotRequested);
    public Signal<MobilePermissionStatus> LocationPerm { get; } = new(MobilePermissionStatus.NotRequested);
    public Signal<MobilePermissionStatus> MediaPerm { get; } = new(MobilePermissionStatus.NotRequested);
    public Signal<MobilePermissionStatus> CameraPerm { get; } = new(MobilePermissionStatus.NotRequested);

    /// <summary>Bottom tab bar items rendered by the shell.</summary>
    public IReadOnlyList<AdmTabBarItem> TabItems => _tabItems;

    /// <summary>Callback invoked when the user requests a Light/Dark theme switch.</summary>
    public Action? OnToggleTheme { get; set; }

    /// <summary>Optional callback invoked when async device events mutate signals and require a GPU redraw.</summary>
    public Action? OnRequestRender { get; set; }

    /// <summary>Optional callback invoked whenever app-level back-navigation availability changes.</summary>
    public Action<bool>? OnBackStateChanged { get; set; }

    /// <summary>True when an app-level toast overlay can consume a system Back gesture (route history is handled automatically by <see cref="WowRouter"/>).</summary>
    public bool CanHandleBack => ToastVisible.Value;

    /// <summary>Platform permission service used by the Permissions page.</summary>
    public IMobilePermissionService PermissionService { get; set; } = new HeadlessMobilePermissionService();

    /// <summary>Platform clipboard wired to native Android <c>ClipboardManager</c> / iOS <c>UIPasteboard</c> or headless fallback.</summary>
    public IClipboard? Clipboard { get; set; }

    /// <summary>Platform tactile haptics service wired to native Android <c>VibrationEffect</c> / iOS Taptic Engine or headless fallback.</summary>
    public IMobileHapticsService? Haptics { get; set; }

    /// <summary>Platform file picker service wired to native Android SAF / iOS <c>UIDocumentPickerViewController</c>.</summary>
    public IFileDialogService? FileDialogs { get; set; }

    /// <summary>Platform share sheet service wired to native Android <c>Intent.ActionSend</c> / iOS <c>UIActivityViewController</c>.</summary>
    public IMobileShareService? ShareService { get; set; }

    /// <summary>Platform biometric service wired to iOS Face ID / Touch ID or Android <c>BiometricPrompt</c>.</summary>
    public IMobileBiometricService? BiometricService { get; set; }

    /// <summary>Platform in-app live camera stream service feeding <c>AdmCameraView</c>.</summary>
    public IMobileCameraPreviewService? CameraPreviewService { get; set; }

    /// <summary>Platform Dynamic Island / Live Activity service driving iOS ActivityKit and Android Live Updates.</summary>
    public IMobileLiveActivityService? LiveActivityService { get; set; }

    /// <summary>UI thread dispatcher for marshalling async completions back onto the session thread.</summary>
    public IUiDispatcher? UiDispatcher { get; set; }

    /// <summary>Binds <paramref name="router"/> so bottom tabs, detail push/pop, and header navigation stay synchronized with the router history stack.</summary>
    public void AttachRouter(WowRouter router)
    {
        ArgumentNullException.ThrowIfNull(router);
        DetachRouter();
        _router = router;
        _routerBeforeSub = router.AddBeforeEach(OnRouterBeforeNavigate);
        _routerAfterSub = router.AddAfterEach(OnRouterNavigationCompleted);
        SyncFromRouteMatch(ReactiveScheduler.RunUntracked(() => router.CurrentMatch.Value), resetScroll: false);
    }

    /// <summary>Detaches from the active <see cref="WowRouter"/> and unsubscribes navigation hooks cleanly.</summary>
    public void DetachRouter()
    {
        _routerBeforeSub?.Dispose();
        _routerBeforeSub = null;
        _routerAfterSub?.Dispose();
        _routerAfterSub = null;
        _router = null;
    }

    /// <summary>Binds a live or headless <see cref="IMobileDeviceFeatureService"/> and subscribes to async callbacks.</summary>
    public void AttachDeviceService(IMobileDeviceFeatureService service)
    {
        ArgumentNullException.ThrowIfNull(service);
        DetachDeviceService();
        _deviceService = service;
        _deviceService.BackgroundServiceChanged += OnBackgroundServiceChanged;
        _deviceService.AudioStateChanged += OnAudioStateChanged;
        _deviceService.CameraCaptureCompleted += OnCameraCaptureCompleted;
        RefreshDeviceState();
    }

    /// <summary>Unsubscribes from the active device feature service cleanly.</summary>
    public void DetachDeviceService()
    {
        if (_deviceService is null) return;
        _deviceService.BackgroundServiceChanged -= OnBackgroundServiceChanged;
        _deviceService.AudioStateChanged -= OnAudioStateChanged;
        _deviceService.CameraCaptureCompleted -= OnCameraCaptureCompleted;
        _deviceService = null;
    }

    /// <summary>Binds motion sensor and GPS geolocation services to reactive telemetry signals.</summary>
    public void AttachSensorAndLocationServices(IMobileSensorService sensors, IMobileLocationService location)
    {
        ArgumentNullException.ThrowIfNull(sensors);
        ArgumentNullException.ThrowIfNull(location);
        DetachSensorAndLocationServices();

        _sensorService = sensors;
        _locationService = location;
        _sensorService.GyroscopeChanged += OnGyroscopeChanged;
        _sensorService.AccelerometerChanged += OnAccelerometerChanged;
        _sensorService.MagnetometerChanged += OnMagnetometerChanged;
        _sensorService.AttitudeChanged += OnAttitudeChanged;
        _sensorService.BarometerChanged += OnBarometerChanged;
        _sensorService.ShakeDetected += OnShakeDetected;
        _locationService.LocationChanged += OnLocationChanged;
        _locationService.LocationError += OnLocationError;
        RefreshHardwareCapabilities();
    }

    /// <summary>Detaches motion sensor and GPS geolocation subscriptions.</summary>
    public void DetachSensorAndLocationServices()
    {
        if (_sensorService is not null)
        {
            _sensorService.GyroscopeChanged -= OnGyroscopeChanged;
            _sensorService.AccelerometerChanged -= OnAccelerometerChanged;
            _sensorService.MagnetometerChanged -= OnMagnetometerChanged;
            _sensorService.AttitudeChanged -= OnAttitudeChanged;
            _sensorService.BarometerChanged -= OnBarometerChanged;
            _sensorService.ShakeDetected -= OnShakeDetected;
            _sensorService = null;
        }

        if (_locationService is not null)
        {
            _locationService.LocationChanged -= OnLocationChanged;
            _locationService.LocationError -= OnLocationError;
            _locationService = null;
        }
    }

    /// <summary>Refreshes physical sensor channel mask and biometric hardware readiness indicators.</summary>
    public void RefreshHardwareCapabilities()
    {
        if (_sensorService is { } s)
        {
            var mask = s.SupportedSensors;
            SensorHardwareMaskText.Value = mask == MobileSensorMask.None
                ? "Supported Sensors: None detected"
                : $"Supported: {mask} ({(s.IsNativeRuntime ? "Native Hardware" : "Headless Sim")})";
            if ((mask & MobileSensorMask.Barometer) == 0)
            {
                BarometerReadoutText.Value = "Barometer: not present on this device";
            }
        }

        if (BiometricService is { } bio)
        {
            var avail = bio.CheckAvailability();
            BiometricHardwareText.Value = $"Hardware: {bio.PrimaryBiometricKind} · Status: {avail}";
        }
    }

    /// <summary>Pushes the dedicated native hardware &amp; Dynamic Island lab route (<c>/lab</c>) onto the router history stack.</summary>
    public void OpenHardwareLab(string? section = null)
    {
        if (!string.IsNullOrWhiteSpace(section))
        {
            LabSectionKey.Value = section;
        }
        RefreshHardwareCapabilities();

        if (_router is not null)
        {
            ObserveNavigation(_router.NavigateAsync("/lab"));
            return;
        }

        IsDetailRoute.Value = false;
        IsImmersiveRoute.Value = false;
        IsLabRoute.Value = true;
        CurrentRoutePath.Value = "/lab";
        NotifyBackStateChanged();
    }

    /// <summary>Changes the active scenario preset for the Dynamic Island test lab and updates immediately if active.</summary>
    public void SetIslandScenario(string scenarioKey)
    {
        IslandScenarioKey.Value = scenarioKey;
        _islandStep = 0;
        if (LiveIslandActive.Value)
        {
            StartOrAdvanceLiveIsland();
        }
    }

    /// <summary>Toggles whether the expanded in-app Dynamic Island mounts the live <see cref="DeliveryLiveIsland"/> <c>.wowui</c> subtree directly.</summary>
    public void SetIslandMountWowUiSubtree(bool mountSubtree)
    {
        IslandMountWowUiSubtree.Value = mountSubtree;
        if (LiveIslandActive.Value)
        {
            _islandStep = Math.Max(0, _islandStep - 1);
            StartOrAdvanceLiveIsland();
        }
    }

    /// <summary>Toggles expanded vs compact presentation of the top <see cref="AdmDynamicIsland"/> capsule.</summary>
    public void ToggleLiveIslandExpanded()
    {
        LiveIslandExpanded.Value = !LiveIslandExpanded.Value;
        OnRequestRender?.Invoke();
    }

    /// <summary>Starts or advances the <see cref="DeliveryLiveIsland"/> <c>@liveActivity</c> <c>.wowui</c> Dynamic Island capsule.</summary>
    public void StartOrAdvanceLiveIsland()
    {
        if (LiveActivityService is not { } svc)
        {
            return;
        }

        _islandStep = (_islandStep % 4) + 1;
        var scenario = IslandScenarioKey.Value;
        string title;
        string badge;
        string eta;
        string minimal;
        string subtitle;
        float progress;
        int sec;
        byte accentR;
        byte accentG;
        byte accentB;

        if (string.Equals(scenario, "nav", StringComparison.Ordinal))
        {
            title = "Turn-by-Turn GNSS";
            badge = "NAV";
            (eta, minimal, progress, sec, subtitle) = _islandStep switch
            {
                1 => ("1.8 km", "1.8k", 0.25f, 210, "Keep right onto Century Ave · GPS Best"),
                2 => ("850 m", "850m", 0.55f, 110, "Turn left in 300m · 120Hz compass locked"),
                3 => ("180 m", "180m", 0.85f, 35, "Approaching destination on the right"),
                _ => ("Here", "OK", 1.0f, 0, "Arrived at destination · Guidance complete")
            };
            (accentR, accentG, accentB) = (34, 197, 94);
        }
        else if (string.Equals(scenario, "workout", StringComparison.Ordinal))
        {
            title = "Outdoor Tempo Run";
            badge = "RUN";
            (eta, minimal, progress, sec, subtitle) = _islandStep switch
            {
                1 => ("4'32\"", "4'32", 0.30f, 900, "Zone 3 Aerobic · 156 BPM · Cadence 176"),
                2 => ("4'18\"", "4'18", 0.60f, 540, "Zone 4 Threshold · 168 BPM · Elevation +14m"),
                3 => ("4'05\"", "4'05", 0.90f, 120, "Final 400m Kick · 177 BPM · Cadence 184"),
                _ => ("5.0 km", "5K", 1.0f, 0, "Goal achieved · Avg Pace 4'19\"/km")
            };
            (accentR, accentG, accentB) = (249, 115, 22);
        }
        else
        {
            title = "WowUI GPU Express";
            badge = "LIVE";
            (eta, minimal, progress, sec, subtitle) = _islandStep switch
            {
                1 => ("8 min", "8m", 0.28f, 480, "Kitchen preparing · Dual-compile SwiftUI active"),
                2 => ("5 min", "5m", 0.58f, 300, "Rider picked up · Heading via expressway"),
                3 => ("2 min", "2m", 0.84f, 120, "Rider 320m away · High-refresh telemetry"),
                _ => ("Arrived", "OK", 1.0f, 0, "Delivered at front lobby · Tap Open for details")
            };
            (accentR, accentG, accentB) = (56, 189, 248);
        }

        var islandComponent = new DeliveryLiveIsland
        {
            Title = title,
            Subtitle = subtitle,
            CompactLeading = badge,
            CompactTrailing = eta,
            MinimalText = minimal,
            Progress = progress,
            CountdownSeconds = sec,
            IsExpress = true
        };

        ReadOnlySpan<float> sparkSamples = _islandStep switch
        {
            1 => [18f, 26f, 24f, 35f, 42f, 48f, 54f],
            2 => [28f, 44f, 52f, 49f, 68f, 79f, 88f],
            3 => [42f, 58f, 74f, 82f, 95f, 106f, 114f],
            _ => [64f, 82f, 96f, 108f, 115f, 119f, 120f]
        };
        var sparkline = LiveActivityMiniChartRasterizer.RenderSparkline(
            sparkSamples,
            width: 180,
            height: 46,
            accentR: accentR,
            accentG: accentG,
            accentB: accentB);
        var snapshots = new Dictionary<string, DecodedImage>(StringComparer.Ordinal)
        {
            ["sparkline"] = sparkline
        };

        Func<WowComponent>? subtreeFactory = IslandMountWowUiSubtree.Value
            ? () => new DeliveryLiveIsland
            {
                Title = title,
                Subtitle = subtitle,
                CompactLeading = badge,
                CompactTrailing = eta,
                MinimalText = minimal,
                Progress = progress,
                CountdownSeconds = sec,
                IsExpress = true
            }
            : null;

        _ = RunLiveIslandUpsertAsync(svc, islandComponent, snapshots, subtreeFactory);
    }

    private async Task RunLiveIslandUpsertAsync(
        IMobileLiveActivityService svc,
        DeliveryLiveIsland component,
        Dictionary<string, DecodedImage> snapshots,
        Func<WowComponent>? subtreeFactory)
    {
        var swiftLineCount = CountLines(DeliveryLiveIsland.TranspiledSwiftLiveActivitySource);
        var res = await svc.StartOrUpdateComponentAsync(
            "demo-delivery-1",
            component,
            offscreenSnapshots: snapshots,
            deepLinkUri: "wowui://detail/device",
            inAppPreviewFactory: subtreeFactory).ConfigureAwait(false);

        PostToUi(() =>
        {
            LiveIslandActive.Value = res.Success;
            LiveIslandStatusText.Value = res.Message;
            LiveIslandBudgetPercent.Value = Math.Clamp((res.PayloadBytes * 100f) / IMobileLiveActivityService.MaxActivityKitPayloadBytes, 0f, 100f);
            LiveIslandDiagnosticsLine.Value = string.Create(
                CultureInfo.InvariantCulture,
                $"Payload {res.PayloadBytes}/{IMobileLiveActivityService.MaxActivityKitPayloadBytes} B · OS={res.DispatchedToNativeOs} · SwiftUI={swiftLineCount} lines");
        });
    }

    /// <summary>Ends the active Dynamic Island / Live Activity session.</summary>
    public void EndLiveIsland()
    {
        if (LiveActivityService is not { } svc)
        {
            return;
        }

        _islandStep = 0;
        _ = RunEndLiveIslandAsync(svc);
    }

    private async Task RunEndLiveIslandAsync(IMobileLiveActivityService svc)
    {
        _ = await svc.EndAsync("demo-delivery-1").ConfigureAwait(false);
        PostToUi(() =>
        {
            LiveIslandActive.Value = false;
            LiveIslandExpanded.Value = false;
            LiveIslandBudgetPercent.Value = 0f;
            LiveIslandStatusText.Value = "Ended Dynamic Island session";
        });
    }

    /// <summary>Toggles visibility of the embedded <see cref="AdmCameraView"/> live GPU viewfinder.</summary>
    public void ToggleLiveCameraViewfinder()
    {
        var next = !LiveCameraVisible.Value;
        LiveCameraVisible.Value = next;
        LiveCameraHudText.Value = next
            ? "Streaming live frames into zero-alloc VideoFrameBuffer"
            : "Live viewfinder closed";
        if (!next)
        {
            LiveCameraProbeLine.Value = "Frame Tap: idle (open viewfinder to sample center RGB & Luma)";
        }
        OnRequestRender?.Invoke();
    }

    /// <summary>Updates live camera digital/optical zoom from a 10..40 slider value (<c>1.0x .. 4.0x</c>).</summary>
    public void UpdateLiveCameraZoomSlider(float sliderVal10X)
    {
        LiveCameraZoomSlider.Value = sliderVal10X;
        var ratio = Math.Clamp(sliderVal10X / 10f, 1f, 4f);
        if (CameraPreviewService is { } cam)
        {
            _ = cam.SetZoomRatio(ratio);
            LiveCameraHudText.Value = string.Create(CultureInfo.InvariantCulture, $"Zoom {cam.ZoomRatio:F1}x · {cam.ActiveFacing} lens");
        }
        OnRequestRender?.Invoke();
    }

    /// <summary>Saves the current live camera viewfinder frame to disk as a PNG and displays it in the captured preview slot.</summary>
    public void SaveLiveCameraPngSnapshot()
    {
        if (CameraPreviewService is not { } cam)
        {
            return;
        }

        var path = Path.Combine(
            Path.GetTempPath(),
            string.Create(CultureInfo.InvariantCulture, $"wowui_viewfinder_{DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()}.png"));
        var res = cam.CaptureSnapshot(path);
        LiveCameraHudText.Value = res.Message;
        if (res.Success && !string.IsNullOrEmpty(res.ImagePath))
        {
            LiveCameraSnappedPath.Value = res.ImagePath!;
            Haptics?.Trigger(MobileHapticFeedbackKind.Success);
        }
        OnRequestRender?.Invoke();
    }

    /// <summary>Clears the saved live viewfinder PNG preview.</summary>
    public void ClearLiveCameraSnapshot()
    {
        LiveCameraSnappedPath.Value = string.Empty;
        OnRequestRender?.Invoke();
    }

    /// <summary>Zero-copy <see cref="MobileCameraFrameCallback"/> inspecting center pixel RGB and average luma every 4th frame.</summary>
    public void InspectLiveCameraFrame(MobileCameraFrameView frame)
    {
        if ((++_cameraProbeCounter & 3) != 1 || frame.Width <= 0 || frame.Height <= 0)
        {
            return;
        }

        var span = frame.PremultipliedRgba8888;
        var cx = frame.Width / 2;
        var cy = frame.Height / 2;
        var centerOffset = ((cy * frame.Width) + cx) * 4;
        if (centerOffset + 3 >= span.Length)
        {
            return;
        }

        var cr = span[centerOffset];
        var cg = span[centerOffset + 1];
        var cb = span[centerOffset + 2];

        // Sample 16 sparse points across the frame for O(1) average brightness estimation
        var lumaSum = 0;
        var step = Math.Max(4, (span.Length / 4 / 16) * 4);
        var count = 0;
        for (var i = 0; i + 2 < span.Length && count < 16; i += step)
        {
            lumaSum += ((span[i] * 77) + (span[i + 1] * 150) + (span[i + 2] * 29)) >> 8;
            count++;
        }
        var lumaPct = count > 0 ? (lumaSum * 100f) / (count * 255f) : 0f;
        var seq = frame.FrameSequence;
        var fw = frame.Width;
        var fh = frame.Height;
        var facing = frame.Facing;

        PostToUi(() => LiveCameraProbeLine.Value = string.Create(
            CultureInfo.InvariantCulture,
            $"Frame #{seq} · {fw}×{fh} ({facing}) · Luma {lumaPct:F0}% · Center #{cr:X2}{cg:X2}{cb:X2}"));
    }

    /// <summary>Changes the target IMU sensor sampling rate tier (<c>normal</c> 20Hz, <c>ui</c> 60Hz, <c>game</c> 120Hz).</summary>
    public void SetSensorSampleRate(string rateKey)
    {
        SensorRateKey.Value = rateKey;
        if (SensorsActive.Value && _sensorService is { } sensors)
        {
            _ = sensors.Start(MobileSensorMask.All, ResolveSampleRate(rateKey));
            UpdateSensorReadout();
            OnRequestRender?.Invoke();
        }
    }

    /// <summary>Resets the shake gesture counter.</summary>
    public void ResetShakeCounter()
    {
        _shakeCount = 0;
        ShakeCount.Value = 0;
        ShakeReadoutText.Value = "Shakes: 0 (counter reset)";
        OnRequestRender?.Invoke();
    }

    /// <summary>Toggles 60/120Hz gyroscope, accelerometer, magnetometer, spatial attitude, and barometer sampling.</summary>
    public void ToggleMotionSensors()
    {
        if (_sensorService is not { } sensors)
        {
            return;
        }

        if (SensorsActive.Value)
        {
            sensors.Stop();
            SensorsActive.Value = false;
            _lastSensorReadoutFormatTickMs = 0L;
            _sensorReadoutDeferred = false;
            SensorTelemetryText.Value = "Sensors stopped (0 mW idle)";
        }
        else
        {
            _lastSensorReadoutFormatTickMs = 0L;
            _sensorReadoutDeferred = false;
            var active = sensors.Start(MobileSensorMask.All, ResolveSampleRate(SensorRateKey.Value));
            SensorsActive.Value = active != MobileSensorMask.None;
            UpdateSensorReadout();
        }
        OnRequestRender?.Invoke();
    }

    /// <summary>Presents the native OS biometric prompt with device PIN/passcode fallback allowed.</summary>
    public void TriggerBiometricAuth() => TriggerBiometricAuthWithMode(allowDeviceCredentialFallback: true);

    /// <summary>Presents the native OS biometric prompt with configurable PIN/passcode fallback policy.</summary>
    public void TriggerBiometricAuthWithMode(bool allowDeviceCredentialFallback)
    {
        if (BiometricService is not { } bio)
        {
            return;
        }

        RefreshHardwareCapabilities();
        BiometricStatusText.Value = allowDeviceCredentialFallback
            ? "Awaiting Biometric or Device PIN..."
            : "Awaiting Strict Biometric (no PIN fallback)...";
        _ = RunBiometricAuthAsync(bio, allowDeviceCredentialFallback);
    }

    private async Task RunBiometricAuthAsync(IMobileBiometricService bio, bool allowFallback)
    {
        var res = await bio.AuthenticateAsync(new MobileBiometricPromptOptions
        {
            Title = allowFallback ? "WowUI Security Check" : "Strict Biometric Check",
            Subtitle = allowFallback ? "Biometric or Device Credential" : "Hardware Biometrics Only",
            Description = "Verify identity via Face ID, Touch ID, or Fingerprint.",
            NegativeButtonText = "Cancel",
            AllowDeviceCredentialFallback = allowFallback
        }).ConfigureAwait(false);

        PostToUi(() =>
        {
            BiometricStatusText.Value = res.Message;
            Haptics?.Trigger(res.IsAuthenticated ? MobileHapticFeedbackKind.Success : MobileHapticFeedbackKind.Warning);
        });
    }

    /// <summary>Updates the desired GNSS/GPS accuracy profile.</summary>
    public void SetGpsAccuracy(string accuracyKey)
    {
        GpsAccuracyKey.Value = accuracyKey;
        if (GpsTrackingActive.Value && _locationService is { } loc)
        {
            loc.StopTracking();
            GpsTrackingActive.Value = loc.StartTracking(ResolveLocationAccuracy(accuracyKey), minDistanceMeters: 2f);
        }
    }

    /// <summary>Requests a single current GNSS/GPS geolocation fix.</summary>
    public void RequestCurrentGpsLocation()
    {
        if (_locationService is not { } loc)
        {
            return;
        }

        GpsStatusText.Value = $"Acquiring {GpsAccuracyKey.Value} GNSS/Network fix...";
        _ = RunGpsQueryAsync(loc, ResolveLocationAccuracy(GpsAccuracyKey.Value));
    }

    private async Task RunGpsQueryAsync(IMobileLocationService loc, MobileLocationAccuracy accuracy)
    {
        var res = await loc.GetCurrentLocationAsync(accuracy).ConfigureAwait(false);
        PostToUi(() =>
        {
            if (res.Success)
            {
                RecordLocationFixOnUi(res.Coordinate);
            }
            else
            {
                GpsStatusText.Value = res.Message;
            }
            RefreshPermissions();
        });
    }

    /// <summary>Toggles continuous foreground GNSS/GPS location tracking.</summary>
    public void ToggleGpsTracking()
    {
        if (_locationService is not { } loc)
        {
            return;
        }

        if (GpsTrackingActive.Value)
        {
            loc.StopTracking();
            GpsTrackingActive.Value = false;
            GpsStatusText.Value = "Continuous GPS tracking stopped";
        }
        else
        {
            _firstGpsOrigin = null;
            var started = loc.StartTracking(ResolveLocationAccuracy(GpsAccuracyKey.Value), minDistanceMeters: 2f);
            GpsTrackingActive.Value = started;
            if (started)
            {
                GpsStatusText.Value = "Live GPS tracking started (walk outdoors to observe Δm)";
            }
        }
        OnRequestRender?.Invoke();
    }

    /// <summary>Copies the most recent GPS coordinates to the native OS clipboard.</summary>
    public void CopyGpsCoordinatesToClipboard()
    {
        if (_locationService?.LastKnownLocation is not { } fix)
        {
            GpsStatusText.Value = "Acquire a GPS fix first before copying coordinates";
            return;
        }

        var text = string.Create(CultureInfo.InvariantCulture, $"{fix.Latitude:F6}, {fix.Longitude:F6}");
        if (Clipboard is { } cb)
        {
            var vt = cb.SetTextAsync(text);
            if (!vt.IsCompletedSuccessfully)
            {
                _ = vt.AsTask();
            }
        }
        Haptics?.Trigger(MobileHapticFeedbackKind.Selection);
        GpsStatusText.Value = $"Copied \"{text}\" to clipboard";
        OnRequestRender?.Invoke();
    }

    private void HandleIslandExpandedChange(bool expanded) => LiveIslandExpanded.Value = expanded;

    private void HandleIslandDeepLink(string uri)
    {
        if (MobileDeepLinkNormalizer.NormalizeToRoutePath(uri) is { } routePath && _router is not null)
        {
            ObserveNavigation(_router.NavigateAsync(routePath));
        }
    }

    private long _lastSensorReadoutFormatTickMs;
    private bool _sensorReadoutDeferred;

    private void OnGyroscopeChanged(MobileVector3Sample sample)
    {
        _ = sample;
        RequestThrottledSensorReadoutUpdate();
    }

    private void OnAccelerometerChanged(MobileVector3Sample sample)
    {
        _ = sample;
        RequestThrottledSensorReadoutUpdate();
    }

    private void OnMagnetometerChanged(MobileVector3Sample sample)
    {
        _ = sample;
        RequestThrottledSensorReadoutUpdate();
    }

    private void OnAttitudeChanged(MobileAttitudeSample sample)
    {
        _ = sample;
        RequestThrottledSensorReadoutUpdate();
    }

    private void RequestThrottledSensorReadoutUpdate()
    {
        var now = Environment.TickCount64;
        if (_lastSensorReadoutFormatTickMs == 0L || now - _lastSensorReadoutFormatTickMs >= 32L)
        {
            _lastSensorReadoutFormatTickMs = now;
            _sensorReadoutDeferred = false;
            UpdateSensorReadout();
            OnRequestRender?.Invoke();
            return;
        }

        if (_sensorReadoutDeferred)
        {
            return;
        }

        _sensorReadoutDeferred = true;
        _uiScheduler.PostToFrame(() =>
        {
            _sensorReadoutDeferred = false;
            if (!SensorsActive.Value)
            {
                return;
            }
            _lastSensorReadoutFormatTickMs = Environment.TickCount64;
            UpdateSensorReadout();
            OnRequestRender?.Invoke();
        });
        OnRequestRender?.Invoke();
    }

    private void OnBarometerChanged(MobileBarometerSample sample)
    {
        BarometerReadoutText.Value = string.Create(
            CultureInfo.InvariantCulture,
            $"{sample.PressureHectopascals:F2} hPa · Relative Alt {sample.RelativeAltitudeMeters:+0.00;-0.00;0.00} m");
        OnRequestRender?.Invoke();
    }

    private void OnShakeDetected(MobileShakeEvent shake)
    {
        _shakeCount++;
        ShakeCount.Value = _shakeCount;
        Haptics?.Trigger(MobileHapticFeedbackKind.Success);
        var msg = string.Create(
            CultureInfo.InvariantCulture,
            $"SHAKE #{_shakeCount} detected! Peak {shake.PeakAccelerationG:F2}g");
        ShakeReadoutText.Value = msg;
        SensorTelemetryText.Value = msg;
        OnRequestRender?.Invoke();
    }

    private void UpdateSensorReadout()
    {
        if (_sensorService is not { } s)
        {
            return;
        }

        var g = s.LatestGyroscope;
        var acc = s.LatestAccelerometer;
        var mag = s.LatestMagnetometer;
        var a = s.LatestAttitude;

        GyroReadoutText.Value = string.Create(
            CultureInfo.InvariantCulture,
            $"X {g.X:+0.00;-0.00;0.00} · Y {g.Y:+0.00;-0.00;0.00} · Z {g.Z:+0.00;-0.00;0.00} rad/s (|ω| {g.Magnitude:F2})");

        var gForce = acc.Magnitude / MobileShakeDetector.StandardGravityMetersPerSecSq;
        AccelReadoutText.Value = string.Create(
            CultureInfo.InvariantCulture,
            $"X {acc.X:+0.0;-0.0;0.0} · Y {acc.Y:+0.0;-0.0;0.0} · Z {acc.Z:+0.0;-0.0;0.0} m/s² ({gForce:F2}g)");

        var cardinal = HeadingToCardinal(a.CompassHeadingDegrees);
        MagCompassReadoutText.Value = string.Create(
            CultureInfo.InvariantCulture,
            $"Heading {a.CompassHeadingDegrees:F0}° {cardinal} · ({mag.X:F0}, {mag.Y:F0}, {mag.Z:F0} μT)");

        AttitudeReadoutText.Value = string.Create(
            CultureInfo.InvariantCulture,
            $"Pitch {a.PitchDegrees:+0.0;-0.0;0.0}° · Roll {a.RollDegrees:+0.0;-0.0;0.0}° · Yaw {a.YawDegrees:+0.0;-0.0;0.0}°");

        AttitudeRollBarPercent.Value = Math.Clamp(50f + (a.RollDegrees / 1.8f), 0f, 100f);
        AttitudePitchBarPercent.Value = Math.Clamp(50f + (a.PitchDegrees / 1.8f), 0f, 100f);

        SensorTelemetryText.Value = string.Create(
            CultureInfo.InvariantCulture,
            $"Gyro ({g.X:F2}, {g.Y:F2}, {g.Z:F2}) · Pitch {a.PitchDegrees:F0}° Roll {a.RollDegrees:F0}° · {a.CompassHeadingDegrees:F0}° {cardinal}");
    }

    private void OnLocationChanged(MobileGeoCoordinate coord)
        => PostToUi(() => RecordLocationFixOnUi(coord));

    private void RecordLocationFixOnUi(MobileGeoCoordinate coord)
    {
        var origin = _firstGpsOrigin ??= coord;
        var movedMeters = origin.DistanceToMeters(in coord);
        GpsFixCount.Value = GpsFixCount.Value + 1;

        GpsStatusText.Value = string.Create(
            CultureInfo.InvariantCulture,
            $"{coord.Latitude:F6}, {coord.Longitude:F6} (±{coord.HorizontalAccuracyMeters:F1}m)");

        var altStr = coord.AltitudeMeters.HasValue
            ? string.Create(CultureInfo.InvariantCulture, $"{coord.AltitudeMeters.Value:F1}m")
            : "--";
        var spdStr = coord.SpeedMetersPerSecond.HasValue
            ? string.Create(CultureInfo.InvariantCulture, $"{coord.SpeedMetersPerSecond.Value * 3.6f:F1}km/h")
            : "--";
        var brgStr = coord.BearingDegrees.HasValue
            ? string.Create(CultureInfo.InvariantCulture, $"{coord.BearingDegrees.Value:F0}°")
            : "--";

        GpsKinematicsLine.Value = string.Create(
            CultureInfo.InvariantCulture,
            $"Alt {altStr} · Speed {spdStr} · Bearing {brgStr} · Moved {movedMeters:F1}m");
    }

    private static MobileSensorSampleRate ResolveSampleRate(string key) => key switch
    {
        "normal" => MobileSensorSampleRate.Normal,
        "game" => MobileSensorSampleRate.Game,
        _ => MobileSensorSampleRate.Ui
    };

    private static MobileLocationAccuracy ResolveLocationAccuracy(string key) => key switch
    {
        "coarse" => MobileLocationAccuracy.Approximate,
        "balanced" => MobileLocationAccuracy.Balanced,
        "nav" => MobileLocationAccuracy.Navigation,
        _ => MobileLocationAccuracy.Best
    };

    private static string HeadingToCardinal(float degrees)
    {
        string[] dirs = ["N", "NE", "E", "SE", "S", "SW", "W", "NW"];
        var idx = (int)MathF.Round(MobileAttitudeSample.NormalizeCompassDegrees(degrees) / 45f) & 7;
        return dirs[idx];
    }

    private static int CountLines(string text)
    {
        if (string.IsNullOrEmpty(text)) return 0;
        var lines = 1;
        for (var i = 0; i < text.Length; i++)
        {
            if (text[i] == '\n') lines++;
        }
        return lines;
    }

    private void OnLocationError(string error) => PostToUi(() => GpsStatusText.Value = error);

    private void PostToUi(Action action)
    {
        if (_uiScheduler.CheckAccess())
        {
            action();
            OnRequestRender?.Invoke();
            return;
        }

        _uiScheduler.PostToFrame(() =>
        {
            action();
            OnRequestRender?.Invoke();
        });
        OnRequestRender?.Invoke();
    }

    /// <summary>Refreshes background service, camera hardware, audio, and launcher icon signals.</summary>
    public void RefreshDeviceState()
    {
        if (_deviceService is null) return;
        var bg = _deviceService.GetBackgroundServiceSnapshot();
        BgServiceRunning.Value = bg.IsRunning;
        BgServiceStatusText.Value = bg.StatusText;
        AudioPlaying.Value = _deviceService.IsAudioPlaying;
        CameraHardwareText.Value = _deviceService.GetCameraHardwareSummary();
        ActiveLauncherIcon.Value = _deviceService.GetActiveLauncherIcon();
    }

    /// <summary>Pushes the second-level detail route <c>/detail/{topic}</c> onto the router history stack.</summary>
    public void OpenDetail(string topic)
    {
        var normalized = string.IsNullOrWhiteSpace(topic) ? "impeller" : topic.Trim();
        if (_router is not null)
        {
            ObserveNavigation(_router.NavigateAsync($"/detail/{Uri.EscapeDataString(normalized)}"));
            return;
        }

        DetailTopic.Value = normalized;
        IsImmersiveRoute.Value = false;
        IsDetailRoute.Value = true;
        CurrentRoutePath.Value = $"/detail/{normalized}";
        NotifyBackStateChanged();
    }

    /// <summary>Pushes the full-bleed immersive system-bars showcase route (<c>/immersive</c>) onto the router history stack.</summary>
    public void OpenImmersiveDemo()
    {
        if (_router is not null)
        {
            ObserveNavigation(_router.NavigateAsync("/immersive"));
            return;
        }

        IsDetailRoute.Value = false;
        IsImmersiveRoute.Value = true;
        CurrentRoutePath.Value = "/immersive";
        NotifyBackStateChanged();
    }

    /// <summary>Pops one entry from the router history stack (used by the NavBar back arrow and Detail page back action).</summary>
    public bool NavigateBack()
    {
        if (_router is not null)
        {
            if (!_router.History.CanGoBack)
            {
                return false;
            }

            var task = _router.BackAsync();
            if (task.IsCompleted)
            {
                return task.GetAwaiter().GetResult().IsSuccess;
            }

            ObserveNavigation(task);
            return true;
        }

        if (IsDetailRoute.Value || IsImmersiveRoute.Value)
        {
            IsDetailRoute.Value = false;
            IsImmersiveRoute.Value = false;
            CurrentRoutePath.Value = $"/{ActiveTab.Value}";
            NotifyBackStateChanged();
            return true;
        }

        return false;
    }

    /// <summary>Copies a live telemetry summary string into the native OS clipboard.</summary>
    public void CopyTelemetryToClipboard()
    {
        var payload = string.Create(
            CultureInfo.InvariantCulture,
            $"{TelemetryLine.Value} | Clicks={ClickCount.Value} | Route={CurrentRoutePath.Value}");
        CopyTextToClipboard(payload);
    }

    /// <summary>Copies <paramref name="text"/> into the native OS clipboard and updates <see cref="ClipboardStatusText"/>.</summary>
    public void CopyTextToClipboard(string text)
    {
        if (Clipboard is null)
        {
            ClipboardStatusText.Value = "Clipboard unavailable";
            return;
        }

        var copied = Clipboard.SetText(text ?? string.Empty);
        ClipboardStatusText.Value = copied
            ? $"Copied: {text}"
            : "Clipboard copy failed";
    }

    /// <summary>Reads plain text from the native OS clipboard into <see cref="ClipboardStatusText"/>.</summary>
    public void PasteFromClipboard()
    {
        if (Clipboard is null)
        {
            ClipboardStatusText.Value = "Clipboard unavailable";
            return;
        }

        if (Clipboard.TryGetText(out var text) && !string.IsNullOrEmpty(text))
        {
            ClipboardStatusText.Value = $"Pasted: {text}";
        }
        else
        {
            ClipboardStatusText.Value = "Clipboard is empty";
        }
    }

    /// <summary>Triggers native haptic feedback of the requested <paramref name="kind"/> and updates <see cref="HapticsStatusText"/>.</summary>
    public void TriggerHaptic(MobileHapticFeedbackKind kind)
    {
        var fired = Haptics?.Trigger(kind) ?? false;
        HapticsStatusText.Value = fired
            ? $"Triggered {kind} haptic"
            : $"Haptics unavailable ({kind})";
    }

    /// <summary>Opens the native OS file picker and records the chosen document name in <see cref="ShareFileStatusText"/>.</summary>
    public void PickDocumentFile()
    {
        if (FileDialogs is null || !FileDialogs.IsSupported)
        {
            ShareFileStatusText.Value = "File picker unavailable in headless mode";
            return;
        }

        ShareFileStatusText.Value = "Opening native file picker...";
        _ = RunPickDocumentAsync();
    }

    /// <summary>Launches the native OS share sheet with a WowUI showcase summary and deep link.</summary>
    public void ShareShowcaseSummary()
    {
        if (ShareService is null || !ShareService.IsSupported)
        {
            ShareFileStatusText.Value = "Share sheet unavailable";
            return;
        }

        var req = new MobileShareRequest(
            Text: $"WowUI Mobile • {TelemetryLine.Value} • Route {CurrentRoutePath.Value}",
            Title: "WowUI Mobile Showcase",
            Url: "wowui://detail/impeller");
        _ = RunShareAsync(req);
    }

    private async Task RunPickDocumentAsync()
    {
        string status;
        try
        {
            var files = await FileDialogs!.ShowOpenFileDialogAsync(new OpenFileDialogOptions { Title = "Select Document" }).ConfigureAwait(false);
            status = files.Count > 0
                ? $"Picked: {files[0].Name} ({files[0].SizeBytes} B)"
                : "File picker canceled";
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            status = $"File picker error: {ex.Message}";
        }

        DispatchToUi(() => ShareFileStatusText.Value = status);
    }

    private async Task RunShareAsync(MobileShareRequest request)
    {
        string status;
        try
        {
            var ok = await ShareService!.ShareAsync(request).ConfigureAwait(false);
            status = ok ? "Opened native OS share sheet" : "Share canceled or unavailable";
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            status = $"Share error: {ex.Message}";
        }

        DispatchToUi(() => ShareFileStatusText.Value = status);
    }

    private void DispatchToUi(Action work)
    {
        var sched = ShareFileStatusText.Scheduler;
        if (sched.CheckAccess())
        {
            work();
            OnRequestRender?.Invoke();
        }
        else
        {
            sched.PostToFrame(() =>
            {
                work();
                OnRequestRender?.Invoke();
            });
            OnRequestRender?.Invoke();
        }
    }

    /// <summary>Increments <see cref="ClickCount"/> by one.</summary>
    public void HandleIncrement() => ClickCount.Value++;

    /// <summary>Resets <see cref="ClickCount"/> to zero.</summary>
    public void HandleResetCounter() => ClickCount.Value = 0;

    /// <summary>Requests the host to toggle between Ant Design Mobile Light and Dark themes.</summary>
    public void HandleToggleTheme() => OnToggleTheme?.Invoke();

    /// <summary>Advances the GPU chart dataset batch to showcase live reactive vector redraws.</summary>
    public void ShuffleChartData()
    {
        _chartEpoch++;
        ChartEpoch.Value = _chartEpoch;
        ApplyChartDataset(_chartEpoch);
    }

    /// <summary>Toggles the interactive controls toast overlay with the latest slider and rating summary.</summary>
    public void ToggleControlsToast()
    {
        if (ToastVisible.Value)
        {
            ToastVisible.Value = false;
            NotifyBackStateChanged();
            return;
        }

        ToastMessage.Value = string.Create(
            CultureInfo.InvariantCulture,
            $"Progress {SliderValue.Value:F0}% • Rating {RatingValue.Value:F1}★");
        ToastVisible.Value = true;
        NotifyBackStateChanged();
    }

    /// <summary>Updates the live Android IME demo text signal and status readout.</summary>
    public void UpdateImeInput(string value)
    {
        ImeInputText.Value = value ?? string.Empty;
        ImeStatusText.Value = string.IsNullOrEmpty(value)
            ? "Input cleared • tap to type again"
            : string.Create(CultureInfo.InvariantCulture, $"Typed ({value.Length} chars): {value}");
    }

    /// <summary>Handles IME Done / Enter submission on the Controls page input box.</summary>
    public void SubmitImeInput()
    {
        var text = ImeInputText.Value;
        ImeStatusText.Value = string.IsNullOrWhiteSpace(text)
            ? "Submitted empty input"
            : $"Submitted: \"{text}\"";
        ToastMessage.Value = string.IsNullOrWhiteSpace(text) ? "IME Done" : $"Submitted: {text}";
        ToastVisible.Value = true;
        NotifyBackStateChanged();
    }

    /// <summary>
    /// Handles app-level Toast dismissal before <see cref="WowRouter"/> unwinds route history through
    /// <see cref="WowUI.Hosting.WowUIContext"/>'s decoupled back navigation channel.
    /// </summary>
    public bool HandleBackNavigation()
    {
        if (ToastVisible.Value)
        {
            ToastVisible.Value = false;
            NotifyBackStateChanged();
            return true;
        }

        return false;
    }

    /// <summary>Posts a standard local notification through the bound device service.</summary>
    public void SendNormalNotification()
    {
        if (_deviceService is null) return;
        _sentNotificationCount++;
        SentNotifications.Value = _sentNotificationCount;
        NotificationStatusText.Value = _deviceService.SendNotification(
            "WowUI Mobile Notice",
            string.Create(CultureInfo.InvariantCulture, $"Notification #{_sentNotificationCount} via Android NotificationChannel."),
            urgent: false,
            badgeCount: _sentNotificationCount);
    }

    /// <summary>Posts a high-importance heads-up local notification through the bound device service.</summary>
    public void SendUrgentNotification()
    {
        if (_deviceService is null) return;
        _sentNotificationCount++;
        SentNotifications.Value = _sentNotificationCount;
        NotificationStatusText.Value = _deviceService.SendNotification(
            "WowUI Urgent Alert",
            string.Create(CultureInfo.InvariantCulture, $"High-importance heads-up alert #{_sentNotificationCount}."),
            urgent: true,
            badgeCount: _sentNotificationCount);
    }

    /// <summary>Clears active app notifications.</summary>
    public void ClearNotifications()
    {
        _deviceService?.ClearNotifications();
        NotificationStatusText.Value = "All app notifications cleared";
    }

    /// <summary>Starts the persistent telemetry foreground background service.</summary>
    public void StartBackgroundService()
    {
        if (_deviceService is null) return;
        BgServiceStatusText.Value = _deviceService.StartBackgroundService();
        var snap = _deviceService.GetBackgroundServiceSnapshot();
        BgServiceRunning.Value = snap.IsRunning;
    }

    /// <summary>Stops the persistent telemetry foreground background service.</summary>
    public void StopBackgroundService()
    {
        if (_deviceService is null) return;
        BgServiceStatusText.Value = _deviceService.StopBackgroundService();
        BgServiceRunning.Value = false;
    }

    /// <summary>Updates the synthesizer volume percentage and pushes it to the active audio stream.</summary>
    public void UpdateAudioVolume(float percent)
    {
        AudioVolumePercent.Value = percent;
        _deviceService?.SetAudioVolume(percent / 100f);
    }

    /// <summary>Starts playing the currently selected PCM synthesizer preset.</summary>
    public void PlayAudio()
    {
        if (_deviceService is null) return;
        var preset = AudioPresetKey.Value switch
        {
            "pad" => MobileAudioPreset.AmbientPad,
            "chime" => MobileAudioPreset.Chime,
            _ => MobileAudioPreset.Melody
        };
        AudioStatusText.Value = _deviceService.StartAudio(preset, AudioVolumePercent.Value / 100f);
        AudioPlaying.Value = _deviceService.IsAudioPlaying;
    }

    /// <summary>Stops active PCM audio playback.</summary>
    public void StopAudio()
    {
        if (_deviceService is null) return;
        AudioStatusText.Value = _deviceService.StopAudio();
        AudioPlaying.Value = false;
    }

    /// <summary>Launches native camera photo capture via the bound device service.</summary>
    public void LaunchCamera()
    {
        if (_deviceService is null) return;
        CameraStatusText.Value = _deviceService.LaunchCameraCapture();
    }

    /// <summary>Clears the captured camera photo preview.</summary>
    public void ClearCapturedPhoto()
    {
        CapturedPhotoPath.Value = string.Empty;
        CameraStatusText.Value = "Photo preview cleared";
    }

    /// <summary>Switches the active launcher icon alias to <paramref name="preset"/>.</summary>
    public void SwitchLauncherIcon(MobileLauncherIconPreset preset)
    {
        if (_deviceService is null) return;
        LauncherIconStatusText.Value = _deviceService.SwitchLauncherIcon(preset);
        ActiveLauncherIcon.Value = _deviceService.GetActiveLauncherIcon();
    }

    /// <summary>Refreshes all permission status signals from <see cref="PermissionService"/>.</summary>
    public void RefreshPermissions()
    {
        var svc = PermissionService;
        RuntimeLabelText.Value = svc.RuntimeLabel;
        NetworkPerm.Value = svc.CheckStatus(MobilePermissionKind.Network);
        NotificationPerm.Value = svc.CheckStatus(MobilePermissionKind.Notifications);
        LocationPerm.Value = svc.CheckStatus(MobilePermissionKind.Location);
        MediaPerm.Value = svc.CheckStatus(MobilePermissionKind.MediaFiles);
        CameraPerm.Value = svc.CheckStatus(MobilePermissionKind.Camera);
    }

    /// <summary>Opens the OS application settings screen, or shows a fallback toast in headless mode.</summary>
    public void OpenAppSettings()
    {
        if (!PermissionService.OpenAppSettings())
        {
            ToastMessage.Value = "App Settings available on Android device";
            ToastVisible.Value = true;
            NotifyBackStateChanged();
        }
    }

    /// <summary>Requests a runtime OS permission and synchronizes the matching reactive signal.</summary>
    public void RequestPermission(MobilePermissionKind kind)
    {
        PermissionService.RequestPermission(kind, (k, status) =>
        {
            switch (k)
            {
                case MobilePermissionKind.Network: NetworkPerm.Value = status; break;
                case MobilePermissionKind.Notifications: NotificationPerm.Value = status; break;
                case MobilePermissionKind.Location: LocationPerm.Value = status; break;
                case MobilePermissionKind.MediaFiles: MediaPerm.Value = status; break;
                case MobilePermissionKind.Camera: CameraPerm.Value = status; break;
            }
        });
    }

    /// <summary>
    /// Applies <paramref name="theme"/> to this showcase root stylesheet and propagates the mobile
    /// <see cref="AdmThemeToken"/> theme across all mounted child components and active routed page.
    /// </summary>
    public void ApplyTheme(NodeArena arena, in ResolvedTheme theme, StyleSheetCache cache)
    {
        ArgumentNullException.ThrowIfNull(arena);
        ArgumentNullException.ThrowIfNull(cache);
        _mountedArena = arena;

        var alias = theme.Alias;
        var token = AdmThemeToken.FromAlias(in alias);
        ApplyTheme(arena, in theme, in token, cache, 0u);
        var children = MountedChildren;
        for (var i = 0; i < children.Count; i++)
        {
            AdmThemeRegistry.ApplyThemeTree(children[i], arena, in theme, cache);
        }
    }

    private string NavBarTitle()
    {
        if (IsLabRoute.Value)
        {
            return "Hardware & Island Lab";
        }

        if (IsDetailRoute.Value)
        {
            return DetailTopic.Value.ToLowerInvariant() switch
            {
                "device" => "Device Architecture",
                "router" => "Router & Back Stack",
                "impeller" => "Impeller GPU Detail",
                var topic => $"Detail: {topic}"
            };
        }

        return ActiveTab.Value switch
        {
            "charts" => "GPU Charts",
            "components" => "Mobile Controls",
            "device" => "Device Features",
            "permissions" => "Android Permissions",
            _ => "WowUI Mobile"
        };
    }

    private void HandleTabChange(string key)
    {
        if (_router is not null)
        {
            ObserveNavigation(_router.NavigateAsync("/" + key));
            return;
        }

        ToastVisible.Value = false;
        IsDetailRoute.Value = false;
        IsImmersiveRoute.Value = false;
        IsLabRoute.Value = false;
        ActiveTab.Value = key;
        CurrentRoutePath.Value = "/" + key;
        ResetScrollOffset();
        RefreshPageSignalsForTab(key);
        NotifyBackStateChanged();
    }

    private void HandleNavBack() => _ = NavigateBack();

    private NavigationGuardResult OnRouterBeforeNavigate(NavigationContext ctx)
    {
        var bothImmersive = IsImmersivePath(ctx.From.Location.Path) && IsImmersivePath(ctx.To.Location.Path);
        var isPushTransition = !bothImmersive && (
            IsDetailPath(ctx.From.Location.Path)
            || IsDetailPath(ctx.To.Location.Path)
            || IsLabPath(ctx.From.Location.Path)
            || IsLabPath(ctx.To.Location.Path)
            || IsImmersivePath(ctx.From.Location.Path)
            || IsImmersivePath(ctx.To.Location.Path));
        var durationMs = isPushTransition ? 200f : 0f;
        RouteTransitionMs.Value = durationMs;
        if (_routerOutlet is not null)
        {
            _routerOutlet.TransitionDurationMs = durationMs;
        }

        return NavigationGuardResult.Allow();
    }

    private void OnRouterNavigationCompleted(NavigationResult result)
    {
        if (result.Status == NavigationStatus.Succeeded)
        {
            SyncFromRouteMatch(result.Match, resetScroll: true);
        }
    }

    private void SyncFromRouteMatch(RouteMatch match, bool resetScroll)
    {
        var path = match.Location.Path;
        ToastVisible.Value = false;
        CurrentRoutePath.Value = path;

        if (IsImmersivePath(path))
        {
            IsDetailRoute.Value = false;
            IsLabRoute.Value = false;
            IsImmersiveRoute.Value = true;
        }
        else if (IsLabPath(path))
        {
            IsDetailRoute.Value = false;
            IsImmersiveRoute.Value = false;
            IsLabRoute.Value = true;
            RefreshHardwareCapabilities();
        }
        else if (IsDetailPath(path))
        {
            var topic = match.Params.GetString("topic", "impeller");
            DetailTopic.Value = string.IsNullOrWhiteSpace(topic) ? "impeller" : topic;
            IsImmersiveRoute.Value = false;
            IsLabRoute.Value = false;
            IsDetailRoute.Value = true;
        }
        else
        {
            var tabKey = MapPathToTabKey(path);
            IsDetailRoute.Value = false;
            IsImmersiveRoute.Value = false;
            IsLabRoute.Value = false;
            ActiveTab.Value = tabKey;
            RefreshPageSignalsForTab(tabKey);
        }

        if (resetScroll)
        {
            ResetScrollOffset();
        }

        NotifyBackStateChanged();
        OnRequestRender?.Invoke();
    }

    private void RefreshPageSignalsForTab(string tabKey)
    {
        if (string.Equals(tabKey, "permissions", StringComparison.Ordinal))
        {
            RefreshPermissions();
        }
        else if (string.Equals(tabKey, "device", StringComparison.Ordinal))
        {
            RefreshDeviceState();
        }
    }

    private void ResetScrollOffset()
    {
        if (_mountedArena is { } arena && !_scrollContainerNode.IsNone && arena.IsAlive(_scrollContainerNode))
        {
            _ = LayoutStyleTable.SetScrollOffset(arena, _scrollContainerNode, 0f, 0f);
        }
    }

    private static bool IsDetailPath(string path)
        => path.StartsWith("/detail/", StringComparison.OrdinalIgnoreCase)
        || string.Equals(path, "/detail", StringComparison.OrdinalIgnoreCase);

    private static bool IsImmersivePath(string path)
        => path.StartsWith("/immersive/", StringComparison.OrdinalIgnoreCase)
        || string.Equals(path, "/immersive", StringComparison.OrdinalIgnoreCase);

    private static bool IsLabPath(string path)
        => path.StartsWith("/lab/", StringComparison.OrdinalIgnoreCase)
        || string.Equals(path, "/lab", StringComparison.OrdinalIgnoreCase);

    private static string MapPathToTabKey(string path) => path.ToLowerInvariant() switch
    {
        "/charts" => "charts",
        "/components" => "components",
        "/device" => "device",
        "/permissions" => "permissions",
        _ => "home"
    };

    private static void ObserveNavigation(ValueTask<NavigationResult> task)
    {
        if (task.IsCompleted)
        {
            _ = task.GetAwaiter().GetResult();
            return;
        }

        _ = task.AsTask().ContinueWith(
            static completed => _ = completed.Exception,
            CancellationToken.None,
            TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously,
            TaskScheduler.Default);
    }

    private void HandleCloseToast()
    {
        ToastVisible.Value = false;
        NotifyBackStateChanged();
    }

    private void NotifyBackStateChanged() => OnBackStateChanged?.Invoke(CanHandleBack);

    private void ApplyChartDataset(int epoch)
    {
        var phase = (epoch - 1) % 4;
        var boost = phase * 7.0;

        AreaChartData.Value =
        [
            new("Mon", 92 + boost, "Vulkan FPS"),
            new("Tue", 108 + (phase * 3), "Vulkan FPS"),
            new("Wed", 116 - (phase * 4), "Vulkan FPS"),
            new("Thu", 120 - (phase * 2), "Vulkan FPS"),
            new("Fri", 114 + (phase * 2), "Vulkan FPS"),
            new("Sat", 120, "Vulkan FPS"),
            new("Mon", 64 + (phase * 4), "GLES FPS"),
            new("Tue", 72 + (phase * 2), "GLES FPS"),
            new("Wed", 78 - (phase * 3), "GLES FPS"),
            new("Thu", 84 + phase, "GLES FPS"),
            new("Fri", 80 + (phase * 2), "GLES FPS"),
            new("Sat", 88 - phase, "GLES FPS")
        ];

        ColumnChartData.Value =
        [
            new("Layout", 18 + (phase * 3), "Light"),
            new("Paint", 26 + (phase * 2), "Light"),
            new("Raster", 34 - (phase * 2), "Light"),
            new("Swap", 14 + phase, "Light"),
            new("Layout", 16 + (phase * 2), "Dark"),
            new("Paint", 24 + (phase * 3), "Dark"),
            new("Raster", 31 + phase, "Dark"),
            new("Swap", 13 + (phase * 2), "Dark")
        ];

        PieChartData.Value =
        [
            new("Impeller GPU", 42 + (phase * 3)),
            new("CoreCLR", 28 - phase),
            new("Fonts & Text", 16 + phase),
            new("UI Arena", 14)
        ];

        GaugeLoadValue.Value = phase switch
        {
            1 => 0.88,
            2 => 0.54,
            3 => 0.92,
            _ => 0.76
        };
    }

    private void OnBackgroundServiceChanged(MobileBackgroundServiceSnapshot snapshot)
    {
        BgServiceRunning.Value = snapshot.IsRunning;
        BgServiceStatusText.Value = snapshot.StatusText;
        OnRequestRender?.Invoke();
    }

    private void OnAudioStateChanged(bool playing, string status)
    {
        AudioPlaying.Value = playing;
        AudioStatusText.Value = status;
        OnRequestRender?.Invoke();
    }

    private void OnCameraCaptureCompleted(MobileCameraCaptureResult result)
    {
        CameraStatusText.Value = result.Message;
        if (result.Success && !string.IsNullOrEmpty(result.ImagePath))
        {
            CapturedPhotoPath.Value = result.ImagePath;
        }
        OnRequestRender?.Invoke();
    }

    /// <inheritdoc />
    protected override void Dispose(bool disposing)
    {
        try
        {
            if (disposing)
            {
                DetachRouter();
                DetachDeviceService();
                DetachSensorAndLocationServices();
            }
            base.Dispose(disposing);
        }
        finally
        {
            if (disposing)
            {
                for (var i = 0; i < _tabItems.Length; i++)
                {
                    _tabItems[i].Dispose();
                }
            }
        }
    }
}
