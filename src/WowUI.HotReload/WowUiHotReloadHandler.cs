#if DEBUG
using System.Reflection.Metadata;
using WowUI.HotReload;

[assembly: MetadataUpdateHandler(typeof(WowUiHotReloadHandler))]

namespace WowUI.HotReload;

/// <summary>
/// Debug-only .NET Hot Reload metadata update handler invoked by dotnet watch / Visual Studio
/// when C# or Roslyn-generated .wowui code deltas are applied to a running process.
/// </summary>
public static class WowUiHotReloadHandler
{
    /// <summary>Invalidates cached stylesheets prior to applying updated types.</summary>
    public static void ClearCache(Type[]? updatedTypes)
    {
        if (!HotReloadFeature.IsSupported) return;
        HotReloadSession.Default.NotifyClearCache(updatedTypes);
    }

    /// <summary>Schedules live UI-thread component tree remounts while preserving window, theme, and state.</summary>
    public static void UpdateApplication(Type[]? updatedTypes)
    {
        if (!HotReloadFeature.IsSupported) return;
        HotReloadSession.Default.NotifyUpdateApplication(updatedTypes);
    }
}
#endif
