#if IOS
#pragma warning disable CA1711 // Standard UIKit UIApplicationDelegate naming convention
using Foundation;
using UIKit;

namespace WowUI.Mobile.Ios;

/// <summary>
/// Non-generic base <see cref="UIApplicationDelegate"/> for WowUI iOS applications using the modern
/// <c>UIScene</c> lifecycle (<see cref="WowUiIosSceneDelegate"/>). Compatible with iOS Static Registrar and Native AOT.
/// </summary>
public abstract class WowUiIosApplicationDelegate : UIApplicationDelegate
{
    /// <summary>
    /// Scene configuration name passed to <see cref="UISceneConfiguration"/> in <see cref="GetConfiguration"/>
    /// (defaults to <c>"Default Configuration"</c>, matching <c>Info.plist</c>'s <c>UIApplicationSceneManifest</c>).
    /// </summary>
    protected virtual string SceneConfigurationName => "Default Configuration";

    /// <summary>
    /// Optional <see cref="UIWindowSceneDelegate"/> subclass type to assign dynamically in <see cref="GetConfiguration"/>.
    /// Leave <see langword="null"/> (default) to resolve <c>UISceneDelegateClassName</c> from <c>Info.plist</c>.
    /// </summary>
    protected virtual Type? SceneDelegateType => null;

    /// <inheritdoc />
    public override bool FinishedLaunching(UIApplication application, NSDictionary? launchOptions) => true;

    /// <inheritdoc />
    public override UISceneConfiguration GetConfiguration(
        UIApplication application,
        UISceneSession connectingSceneSession,
        UISceneConnectionOptions options)
    {
        ArgumentNullException.ThrowIfNull(connectingSceneSession);

        var config = new UISceneConfiguration(SceneConfigurationName, connectingSceneSession.Role);
        if (SceneDelegateType is { } delegateType)
        {
            config.DelegateType = delegateType;
        }

        return config;
    }
}
#pragma warning restore CA1711
#endif
