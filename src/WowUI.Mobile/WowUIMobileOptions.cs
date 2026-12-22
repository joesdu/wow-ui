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
}
