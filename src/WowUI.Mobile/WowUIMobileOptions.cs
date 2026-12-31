using WowUI.Platform.Abstractions;
using WowUI.Platform.Mobile;

namespace WowUI.Mobile;

/// <summary>
/// Configuration options for <see cref="WowUIMobileApplication"/> and its <see cref="WowUIMobileSession"/>.
/// </summary>
public sealed class WowUIMobileOptions
{
    /// <summary>Target mobile platform used when creating a default <see cref="MobilePlatformHost"/>.</summary>
    public TargetPlatformKind Platform { get; set; } = OperatingSystem.IsIOS()
        ? TargetPlatformKind.IOS
        : TargetPlatformKind.Android;

    /// <summary>Optional initial hardware safe-area insets applied before the OS reports layout insets.</summary>
    public SafeAreaInsets? InitialSafeArea { get; set; }

    /// <summary>Optional injectable <see cref="TimeProvider"/> for deterministic gesture timing in tests.</summary>
    public TimeProvider? TimeProvider { get; set; }

    /// <summary>Optional pre-constructed <see cref="MobilePlatformHost"/> (for example wrapping an Android <c>AndroidSurfaceHost</c> or iOS <c>IosSurfaceHost</c>).</summary>
    public MobilePlatformHost? ExistingPlatformHost { get; set; }

    /// <summary>Optional mobile runtime permission service used when <see cref="ExistingPlatformHost"/> is not supplied.</summary>
    public IMobilePermissionService? PermissionService { get; set; }

    /// <summary>Optional mobile device feature service used when <see cref="ExistingPlatformHost"/> is not supplied.</summary>
    public IMobileDeviceFeatureService? DeviceService { get; set; }

    /// <summary>Optional mobile tactile haptic feedback service used when <see cref="ExistingPlatformHost"/> is not supplied.</summary>
    public IMobileHapticsService? HapticsService { get; set; }

    /// <summary>Optional mobile file/folder picker service used when <see cref="ExistingPlatformHost"/> is not supplied.</summary>
    public IFileDialogService? FileDialogService { get; set; }

    /// <summary>Optional mobile share sheet service used when <see cref="ExistingPlatformHost"/> is not supplied.</summary>
    public IMobileShareService? ShareService { get; set; }

    /// <summary>Optional mobile motion/environmental sensor service used when <see cref="ExistingPlatformHost"/> is not supplied.</summary>
    public IMobileSensorService? SensorService { get; set; }

    /// <summary>Optional mobile biometric authentication service used when <see cref="ExistingPlatformHost"/> is not supplied.</summary>
    public IMobileBiometricService? BiometricService { get; set; }

    /// <summary>Optional mobile GPS/location service used when <see cref="ExistingPlatformHost"/> is not supplied.</summary>
    public IMobileLocationService? LocationService { get; set; }

    /// <summary>Optional mobile live camera viewfinder service used when <see cref="ExistingPlatformHost"/> is not supplied.</summary>
    public IMobileCameraPreviewService? CameraPreviewService { get; set; }

    /// <summary>Optional mobile Dynamic Island / Live Activity service used when <see cref="ExistingPlatformHost"/> is not supplied.</summary>
    public IMobileLiveActivityService? LiveActivityService { get; set; }

    /// <summary>When <see langword="true"/> (default), disposing the session also disposes <see cref="ExistingPlatformHost"/>.</summary>
    public bool OwnsPlatformHost { get; set; } = true;

    /// <summary>Applies active safe-area and virtual-keyboard bottom insets as padding on the session root node. Default <see langword="true"/>.</summary>
    public bool ApplySafeAreaPaddingToRoot { get; set; } = true;

    /// <summary>Stretches the mounted root component to fill the mobile content area. Default <see langword="true"/>.</summary>
    public bool StretchRootToViewport { get; set; } = true;

    /// <summary>Attaches <see cref="MobilePlatformHost.AccessibilityBridge"/> to the session root node automatically. Default <see langword="true"/>.</summary>
    public bool AttachAccessibility { get; set; } = true;

    /// <summary>Enables opt-in auto-fading overlay scrollbars on vertically scrollable containers. Default <see langword="true"/>.</summary>
    public bool EnableAutoFadingScrollbars { get; set; } = true;

    /// <summary>Enables exponential-decay touch fling momentum scrolling after pan release. Default <see langword="true"/>.</summary>
    public bool EnableFlingMomentum { get; set; } = true;

    /// <summary>Enables rubber-band edge overscroll damping and VSync spring-back on scrollable containers. Default <see langword="true"/>.</summary>
    public bool EnableOverscrollBounce { get; set; } = true;

    /// <summary>
    /// Top status-bar, bottom gesture/navigation-bar, and landscape left/right safe-area coloring, immersive penetration,
    /// automatic contrast scrim, and OS icon contrast policy.
    /// Defaults to <see cref="MobileSystemBarsStyle.Auto"/> (zero-config edge color sampling + automatic WCAG luminance icon contrast).
    /// </summary>
    public MobileSystemBarsStyle SystemBars { get; set; } = MobileSystemBarsStyle.Auto;

    /// <summary>
    /// Synchronizes OS accessibility text scaling (Android <c>Configuration.FontScale</c> and iOS <c>UIFontMetrics</c> Dynamic Type)
    /// into root <c>font-size</c> (<c>16px * clampedScale</c>) and <c>rem</c> <see cref="WowUI.Layout.LayoutLength"/> resolution.
    /// Default <see langword="true"/>.
    /// </summary>
    public bool EnableSystemFontScale { get; set; } = true;

    /// <summary>
    /// Upper clamp bound applied to OS accessibility <c>FontScale</c> when <see cref="EnableSystemFontScale"/> is enabled,
    /// preventing extreme accessibility multipliers from breaking compact mobile chrome layouts. Default <c>1.35</c>.
    /// </summary>
    public float MaxFontScale { get; set; } = 1.35f;

    /// <summary>
    /// Optional host-side smooth keyboard height interpolator for platforms that report discrete keyboard height jumps
    /// rather than per-frame native <c>WindowInsetsAnimation</c> callbacks. Default <see langword="false"/>.
    /// </summary>
    public bool EnableKeyboardHeightSmoothing { get; set; }

    /// <summary>
    /// Interpolation duration in milliseconds used when <see cref="EnableKeyboardHeightSmoothing"/> is enabled. Default <c>220ms</c>.
    /// </summary>
    public float KeyboardSmoothingDurationMs { get; set; } = 220f;
}
