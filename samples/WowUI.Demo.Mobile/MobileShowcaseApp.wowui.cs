using System.Globalization;
using WowUI.AntDesign.Charts;
using WowUI.AntDesign.Mobile;
using WowUI.Core;
using WowUI.Layout;
using WowUI.Platform.Abstractions;
using WowUI.Reactive;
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
    private WowRouter? _router;
    private IDisposable? _routerBeforeSub;
    private IDisposable? _routerAfterSub;
    private RouterOutlet? _routerOutlet;
    private NodeArena? _mountedArena;
    private NodeId _scrollContainerNode = NodeId.None;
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

    /// <summary>Reactive active tab key synchronized with <see cref="WowRouter"/> and bound to <see cref="AdmTabBar"/>.</summary>
    public Signal<string> ActiveTab { get; } = new("home");

    /// <summary>True when a second-level detail route (<c>/detail/:topic</c>) is currently active.</summary>
    public Signal<bool> IsDetailRoute { get; } = new(false);

    /// <summary>True when the full-bleed immersive system-bars showcase route (<c>/immersive</c>) is currently active.</summary>
    public Signal<bool> IsImmersiveRoute { get; } = new(false);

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
            IsImmersiveRoute.Value = true;
        }
        else if (IsDetailPath(path))
        {
            var topic = match.Params.GetString("topic", "impeller");
            DetailTopic.Value = string.IsNullOrWhiteSpace(topic) ? "impeller" : topic;
            IsImmersiveRoute.Value = false;
            IsDetailRoute.Value = true;
        }
        else
        {
            var tabKey = MapPathToTabKey(path);
            IsDetailRoute.Value = false;
            IsImmersiveRoute.Value = false;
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
