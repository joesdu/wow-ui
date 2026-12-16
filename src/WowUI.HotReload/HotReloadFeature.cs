using System.Diagnostics.CodeAnalysis;

namespace WowUI.HotReload;

/// <summary>
/// Feature switch controlling whether Debug Hot Reload infrastructure is enabled.
/// Release / Native AOT builds set <see cref="SwitchName"/> to false with Trim="true"
/// so the trimmer removes Hot Reload machinery with zero IL warnings.
/// </summary>
public static class HotReloadFeature
{
    /// <summary>Runtime host configuration switch name.</summary>
    public const string SwitchName = "WowUI.HotReload.IsSupported";

#if DEBUG
    private const bool DefaultEnabled = true;
#else
    private const bool DefaultEnabled = false;
#endif

    /// <summary>Indicates whether Hot Reload is active in the current build/runtime configuration.</summary>
    [FeatureSwitchDefinition(SwitchName)]
    public static bool IsSupported =>
        AppContext.TryGetSwitch(SwitchName, out var enabled) ? enabled : DefaultEnabled;
}
