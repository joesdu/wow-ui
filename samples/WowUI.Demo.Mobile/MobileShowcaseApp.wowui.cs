using System.Globalization;
using WowUI.AntDesign.Charts;
using WowUI.AntDesign.Mobile;
using WowUI.Core;
using WowUI.Layout;
using WowUI.Platform.Abstractions;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.Demo.Mobile;

/// <summary>
/// Root shell for the 5-tab mobile showcase application authored with <c>WowUI.AntDesign.Mobile</c>
/// and <c>WowUI.AntDesign.Charts</c> (zero dependency on desktop <c>WowUI.AntDesign</c>).
/// Holds shared reactive state and platform services while delegating tab UI rendering to page
/// components under <see cref="Pages"/>.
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
    private NodeArena? _mountedArena;
    private NodeId _scrollContainerNode = NodeId.None;
    private readonly List<string> _tabHistory = [];
    private int _chartEpoch = 1;
    private int _sentNotificationCount;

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

    /// <summary>Reactive active tab key bound to the bottom <see cref="AdmTabBar"/>.</summary>
    public Signal<string> ActiveTab { get; } = new("home");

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
    public Signal<MobileLauncherIconPreset> ActiveLauncherIcon { get; } = new(MobileLauncherIconPreset.Blue);
    public Signal<string> LauncherIconStatusText { get; } = new("Tap an icon to switch Home Screen alias");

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

    /// <summary>Optional callback invoked whenever back-navigation availability changes (drives Android Predictive Back registration).</summary>
    public Action<bool>? OnBackStateChanged { get; set; }

    /// <summary>True when a toast overlay, non-home tab, or tab history entry can be popped by system Back navigation.</summary>
    public bool CanHandleBack => ToastVisible.Value || _tabHistory.Count > 0 || !string.Equals(ActiveTab.Value, "home", StringComparison.Ordinal);

    /// <summary>Platform permission service used by the Permissions page.</summary>
    public IMobilePermissionService PermissionService { get; set; } = new HeadlessMobilePermissionService();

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
    /// Handles Android/iOS system back navigation: closes Toast first, then pops tab history back toward Home.
    /// Returns <see langword="false"/> at the root Home page with no overlays so the OS performs default back/exit.
    /// </summary>
    public bool HandleBackNavigation()
    {
        if (ToastVisible.Value)
        {
            ToastVisible.Value = false;
            NotifyBackStateChanged();
            return true;
        }

        if (_tabHistory.Count > 0)
        {
            var previous = _tabHistory[^1];
            _tabHistory.RemoveAt(_tabHistory.Count - 1);
            ActivateTabCore(previous, pushHistory: false);
            return true;
        }

        if (!string.Equals(ActiveTab.Value, "home", StringComparison.Ordinal))
        {
            ActivateTabCore("home", pushHistory: false);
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
    /// <see cref="AdmThemeToken"/> theme across all mounted child components and active page.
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

    private string NavBarTitle() => ActiveTab.Value switch
    {
        "charts" => "GPU Charts",
        "components" => "Mobile Controls",
        "device" => "Device Features",
        "permissions" => "Android Permissions",
        _ => "WowUI Mobile"
    };

    private void HandleTabChange(string key) => ActivateTabCore(key, pushHistory: true);

    private void ActivateTabCore(string key, bool pushHistory)
    {
        var current = ActiveTab.Value;
        if (pushHistory && !string.Equals(current, key, StringComparison.Ordinal))
        {
            if (_tabHistory.Count >= 16)
            {
                _tabHistory.RemoveAt(0);
            }
            _tabHistory.Add(current);
        }

        ToastVisible.Value = false;
        ActiveTab.Value = key;
        if (_mountedArena is { } arena && !_scrollContainerNode.IsNone && arena.IsAlive(_scrollContainerNode))
        {
            _ = LayoutStyleTable.SetScrollOffset(arena, _scrollContainerNode, 0f, 0f);
        }
        if (string.Equals(key, "permissions", StringComparison.Ordinal))
        {
            RefreshPermissions();
        }
        else if (string.Equals(key, "device", StringComparison.Ordinal))
        {
            RefreshDeviceState();
        }

        NotifyBackStateChanged();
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
                DetachDeviceService();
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
