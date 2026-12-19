using System.Diagnostics.CodeAnalysis;

namespace WowUI.DevTools;

/// <summary>
/// Feature switch controlling whether Debug in-app F12 DevTools integration is enabled.
/// Release / Native AOT builds set <see cref="SwitchName"/> to <see langword="false"/> with <c>Trim="true"</c>
/// (unless explicitly opted in via <c>&lt;WowUIEnableDevTools&gt;true&lt;/WowUIEnableDevTools&gt;</c>)
/// so the trimmer removes DevTools machinery with zero IL warnings and zero binary overhead.
/// </summary>
public static class DevToolsFeature
{
    /// <summary>Runtime host configuration switch name.</summary>
    public const string SwitchName = "WowUI.DevTools.IsSupported";

#if DEBUG
    private const bool DefaultEnabled = true;
#else
    private const bool DefaultEnabled = false;
#endif

    /// <summary>Indicates whether host-integrated F12 DevTools are enabled in the current build/runtime configuration.</summary>
    [FeatureSwitchDefinition(SwitchName)]
    public static bool IsSupported =>
        AppContext.TryGetSwitch(SwitchName, out var enabled) ? enabled : DefaultEnabled;
}
