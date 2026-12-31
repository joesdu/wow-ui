using System.Globalization;
using WowUI.AntDesign.Mobile;
using WowUI.Core;
using WowUI.Rendering.Abstractions;
using WowUI.Style;

namespace WowUI.Demo.Mobile.Pages;

/// <summary>
/// Dedicated on-device testing lab page (<c>/lab</c>) providing focused, item-by-item interactive controls and live telemetry
/// for Dynamic Island / Live Updates (<c>.wowui</c> dual-compile), 0-GC in-app <see cref="AdmCameraView"/> streaming,
/// 60/120Hz IMU &amp; barometer sensors, biometric prompts, and continuous GNSS/GPS tracking.
/// </summary>
public partial class MobileHardwareLabPage : IThemeableComponent
{
    private static readonly AdmSegmentedOption[] s_sectionOptions =
    [
        new("all", "All"),
        new("island", "Island"),
        new("camera", "Camera"),
        new("sensors", "Sensors"),
        new("biogps", "Bio & GPS")
    ];

    private static readonly AdmSegmentedOption[] s_islandScenarioOptions =
    [
        new("delivery", "Delivery"),
        new("nav", "Navigation"),
        new("workout", "Workout")
    ];

    private static readonly AdmSegmentedOption[] s_sensorRateOptions =
    [
        new("normal", "20Hz"),
        new("ui", "60Hz UI"),
        new("game", "120Hz Game")
    ];

    private static readonly AdmSegmentedOption[] s_gpsAccuracyOptions =
    [
        new("coarse", "Coarse"),
        new("balanced", "Balanced"),
        new("best", "Best"),
        new("nav", "Nav")
    ];

    private MobileShowcaseApp Host => App ?? throw new InvalidOperationException("MobileHardwareLabPage requires App host.");

    public IReadOnlyList<AdmSegmentedOption> SectionOptions => s_sectionOptions;
    public IReadOnlyList<AdmSegmentedOption> IslandScenarioOptions => s_islandScenarioOptions;
    public IReadOnlyList<AdmSegmentedOption> SensorRateOptions => s_sensorRateOptions;
    public IReadOnlyList<AdmSegmentedOption> GpsAccuracyOptions => s_gpsAccuracyOptions;

    /// <inheritdoc />
    public void ApplyTheme(NodeArena arena, in ResolvedTheme theme, StyleSheetCache cache)
    {
        ArgumentNullException.ThrowIfNull(arena);
        ArgumentNullException.ThrowIfNull(cache);

        var alias = theme.Alias;
        var token = AdmThemeToken.FromAlias(in alias);
        ApplyTheme(arena, in theme, in token, cache, 0u);
        var children = MountedChildren;
        for (var i = 0; i < children.Count; i++)
        {
            AdmThemeRegistry.ApplyThemeTree(children[i], arena, in theme, cache);
        }
    }

    private bool ShowIslandSection() => Host.LabSectionKey.Value is "all" or "island";
    private bool ShowCameraSection() => Host.LabSectionKey.Value is "all" or "camera";
    private bool ShowSensorsSection() => Host.LabSectionKey.Value is "all" or "sensors";
    private bool ShowBioGpsSection() => Host.LabSectionKey.Value is "all" or "biogps";

    private string IslandBudgetPercentText()
        => string.Create(CultureInfo.InvariantCulture, $"{Host.LiveIslandBudgetPercent.Value:F1}%");

    private string ZoomBadgeText()
        => string.Create(CultureInfo.InvariantCulture, $"{Host.LiveCameraZoomSlider.Value / 10f:F1}x");

    private string GpsFixBadgeText()
        => Host.GpsTrackingActive.Value
            ? string.Create(CultureInfo.InvariantCulture, $"TRACKING · #{Host.GpsFixCount.Value}")
            : string.Create(CultureInfo.InvariantCulture, $"Fixes: {Host.GpsFixCount.Value}");

    private void HandleSectionChange(string key) => Host.LabSectionKey.Value = key;
    private void HandleIslandScenarioChange(string key) => Host.SetIslandScenario(key);
    private void HandleIslandSubtreeModeChange(bool mountSubtree) => Host.SetIslandMountWowUiSubtree(mountSubtree);
    private void HandleLaunchOrStepIsland() => Host.StartOrAdvanceLiveIsland();
    private void HandleToggleExpandIsland() => Host.ToggleLiveIslandExpanded();
    private void HandleEndIsland() => Host.EndLiveIsland();

    private void HandleToggleCamera() => Host.ToggleLiveCameraViewfinder();
    private void HandleCameraZoomSlider(float val10X) => Host.UpdateLiveCameraZoomSlider(val10X);
    private void HandleSaveCameraPng() => Host.SaveLiveCameraPngSnapshot();
    private void HandleClearCameraPng() => Host.ClearLiveCameraSnapshot();
    private void HandleViewfinderHudSnap(DecodedImage img)
    {
        _ = img;
        Host.SaveLiveCameraPngSnapshot();
    }

    private void HandleSensorRateChange(string rateKey) => Host.SetSensorSampleRate(rateKey);
    private void HandleToggleSensors() => Host.ToggleMotionSensors();
    private void HandleResetShake() => Host.ResetShakeCounter();

    private void HandleBiometricWithFallback() => Host.TriggerBiometricAuthWithMode(allowDeviceCredentialFallback: true);
    private void HandleBiometricStrict() => Host.TriggerBiometricAuthWithMode(allowDeviceCredentialFallback: false);

    private void HandleGpsAccuracyChange(string accKey) => Host.SetGpsAccuracy(accKey);
    private void HandleSingleGpsFix() => Host.RequestCurrentGpsLocation();
    private void HandleToggleGpsTracking() => Host.ToggleGpsTracking();
    private void HandleCopyGps() => Host.CopyGpsCoordinatesToClipboard();
}
