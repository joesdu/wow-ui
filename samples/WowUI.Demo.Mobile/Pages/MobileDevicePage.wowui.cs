using System.Globalization;
using WowUI.AntDesign.Mobile;
using WowUI.Core;
using WowUI.Platform.Abstractions;
using WowUI.Rendering.Abstractions;
using WowUI.Style;

namespace WowUI.Demo.Mobile.Pages;

/// <summary>Device Features page: Notifications, Foreground Background Service, PCM Audio, Camera Preview, and Dynamic Launcher Icon.</summary>
public partial class MobileDevicePage : IThemeableComponent
{
    private static readonly AdmSegmentedOption[] s_audioPresetOptions =
    [
        new("melody", "Melody"),
        new("pad", "Ambient"),
        new("chime", "Chime")
    ];

    private MobileShowcaseApp Host => App ?? throw new InvalidOperationException("MobileDevicePage requires App host.");

    public IReadOnlyList<AdmSegmentedOption> AudioPresetOptions => s_audioPresetOptions;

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

    private string NotificationCountText()
        => string.Create(CultureInfo.InvariantCulture, $"Sent: {Host.SentNotifications.Value}");

    private string AudioVolumeBadgeText()
        => string.Create(CultureInfo.InvariantCulture, $"{Host.AudioVolumePercent.Value:F0}%");

    private void HandleSendNormalNotification() => Host.SendNormalNotification();
    private void HandleSendUrgentNotification() => Host.SendUrgentNotification();
    private void HandleClearNotifications() => Host.ClearNotifications();
    private void HandleStartBgService() => Host.StartBackgroundService();
    private void HandleStopBgService() => Host.StopBackgroundService();
    private void HandleAudioPresetChange(string key) => Host.AudioPresetKey.Value = key;
    private void HandleAudioVolumeChange(float percent) => Host.UpdateAudioVolume(percent);
    private void HandlePlayAudio() => Host.PlayAudio();
    private void HandleStopAudio() => Host.StopAudio();
    private void HandleLaunchCamera() => Host.LaunchCamera();
    private void HandleClearPhoto() => Host.ClearCapturedPhoto();
    private void HandleCopyClipboard() => Host.CopyTelemetryToClipboard();
    private void HandlePasteClipboard() => Host.PasteFromClipboard();
    private void HandleHapticLight() => Host.TriggerHaptic(MobileHapticFeedbackKind.LightImpact);
    private void HandleHapticMedium() => Host.TriggerHaptic(MobileHapticFeedbackKind.MediumImpact);
    private void HandleHapticSuccess() => Host.TriggerHaptic(MobileHapticFeedbackKind.Success);
    private void HandlePickFile() => Host.PickDocumentFile();
    private void HandleShareSummary() => Host.ShareShowcaseSummary();
    private void HandleSelectIconBlue() => Host.SwitchLauncherIcon(MobileLauncherIconPreset.Blue);
    private void HandleSelectIconDark() => Host.SwitchLauncherIcon(MobileLauncherIconPreset.Dark);
    private void HandleSelectIconEmerald() => Host.SwitchLauncherIcon(MobileLauncherIconPreset.Emerald);
    private void HandleStartOrAdvanceIsland() => Host.StartOrAdvanceLiveIsland();
    private void HandleEndIsland() => Host.EndLiveIsland();
    private void HandleToggleLiveViewfinder() => Host.ToggleLiveCameraViewfinder();
    private void HandleToggleSensors() => Host.ToggleMotionSensors();
    private void HandleVerifyBiometric() => Host.TriggerBiometricAuth();
    private void HandleRequestGps() => Host.RequestCurrentGpsLocation();
    private void HandleOpenHardwareLab() => Host.OpenHardwareLab("all");
    private void HandleLiveCameraSnapshot(DecodedImage img)
        => Host.LiveCameraHudText.Value = string.Create(CultureInfo.InvariantCulture, $"Captured {img.Width}x{img.Height} GPU frame");
}
