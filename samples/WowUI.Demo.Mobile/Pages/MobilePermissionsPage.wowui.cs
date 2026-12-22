using WowUI.AntDesign.Mobile;
using WowUI.Core;
using WowUI.Platform.Abstractions;
using WowUI.Style;

namespace WowUI.Demo.Mobile.Pages;

/// <summary>Android runtime permissions page showcasing manifest normal permissions, dangerous OS prompts, and App Settings redirect.</summary>
public partial class MobilePermissionsPage : IThemeableComponent
{
    private MobileShowcaseApp Host => App ?? throw new InvalidOperationException("MobilePermissionsPage requires App host.");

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

    private void HandleRefreshPermissions() => Host.RefreshPermissions();
    private void HandleOpenAppSettings() => Host.OpenAppSettings();
    private void RequestNotifications() => Host.RequestPermission(MobilePermissionKind.Notifications);
    private void RequestLocation() => Host.RequestPermission(MobilePermissionKind.Location);
    private void RequestMediaFiles() => Host.RequestPermission(MobilePermissionKind.MediaFiles);
    private void RequestCamera() => Host.RequestPermission(MobilePermissionKind.Camera);

    private static string StatusLabel(MobilePermissionStatus status) => status switch
    {
        MobilePermissionStatus.Granted => "Granted",
        MobilePermissionStatus.Limited => "Limited",
        MobilePermissionStatus.Denied => "Denied",
        MobilePermissionStatus.PermanentlyDenied => "Blocked",
        MobilePermissionStatus.Unsupported => "N/A",
        _ => "Ask"
    };

    private static AdmTagColor StatusColor(MobilePermissionStatus status) => status switch
    {
        MobilePermissionStatus.Granted => AdmTagColor.Success,
        MobilePermissionStatus.Limited => AdmTagColor.Primary,
        MobilePermissionStatus.Denied => AdmTagColor.Warning,
        MobilePermissionStatus.PermanentlyDenied => AdmTagColor.Danger,
        _ => AdmTagColor.Default
    };

    private static string ActionButtonLabel(MobilePermissionStatus status) => status switch
    {
        MobilePermissionStatus.Granted => "OK",
        MobilePermissionStatus.PermanentlyDenied => "Settings",
        _ => "Request"
    };
}
