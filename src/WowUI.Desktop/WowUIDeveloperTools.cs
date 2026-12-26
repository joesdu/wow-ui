using System.Diagnostics.CodeAnalysis;
using WowUI.Core;
using WowUI.Platform.Abstractions;
using WowUI.Style;

namespace WowUI.Desktop;

/// <summary>
/// Trimmer-aware feature switches mirrored inside <c>WowUI.Desktop</c> so the runtime host carries zero
/// dependency on <c>WowUI.DevTools</c> or <c>WowUI.HotReload</c> while keeping Release / Native AOT dead-code elimination.
/// </summary>
internal static class WowUIDesktopFeatureSwitches
{
    [FeatureSwitchDefinition("WowUI.DevTools.IsSupported")]
    internal static bool IsDevToolsSupported
        => AppContext.TryGetSwitch("WowUI.DevTools.IsSupported", out var enabled) ? enabled : true;

    [FeatureSwitchDefinition("WowUI.HotReload.IsSupported")]
    internal static bool IsHotReloadSupported
        => AppContext.TryGetSwitch("WowUI.HotReload.IsSupported", out var enabled) ? enabled : true;

    [FeatureSwitchDefinition("WowUI.Rendering.DefaultGpu.IsSupported")]
    internal static bool IsDefaultGpuSupported
        => AppContext.TryGetSwitch("WowUI.Rendering.DefaultGpu.IsSupported", out var enabled) ? enabled : true;
}

/// <summary>
/// A <c>.wowui</c> source file and component <see cref="ComponentStyleKey.ScopeId"/> pair watched by
/// Debug Hot Reload's sub-100ms style and template fast path.
/// </summary>
public readonly record struct WowUiWatchEntry(string FilePath, ushort ScopeId);

/// <summary>
/// Trim-friendly per-window controller exposing Debug in-app F12 DevTools and Hot Reload state without
/// requiring callers or Release builds to reference DevTools or HotReload assemblies.
/// </summary>
public interface IWowUIDeveloperTools
{
    /// <summary>True when in-app F12 DevTools are enabled for this window session.</summary>
    bool IsDevToolsEnabled { get; }

    /// <summary>True while the native in-app F12 DevTools panel is mounted and visible.</summary>
    bool IsDevToolsOpen { get; }

    /// <summary>True while the Chrome-style interactive element picker (<c>Ctrl+Shift+C</c>) is active.</summary>
    bool IsElementPickerActive { get; }

    /// <summary>True when Debug Hot Reload is active for this window's mounted root component.</summary>
    bool IsHotReloadEnabled { get; }

    /// <summary>Number of successful full Hot Reload remounts completed on this window's root component.</summary>
    int HotReloadGeneration { get; }

    /// <summary>Number of successful sub-100ms style fast-path swaps completed on this window's root component.</summary>
    int StyleSwapGeneration { get; }

    /// <summary>Number of successful sub-100ms template fast-path patches completed on this window's root component.</summary>
    int TemplatePatchGeneration { get; }

    /// <summary>Remote DevTools HTTP URL when active, otherwise <see langword="null"/>.</summary>
    string? RemoteEndpointUrl { get; }

    /// <summary>Opens the native in-app F12 DevTools panel.</summary>
    void OpenDevTools();

    /// <summary>Closes and unmounts the native in-app F12 DevTools panel (zero idle steady-state overhead).</summary>
    void CloseDevTools();

    /// <summary>Toggles the native in-app F12 DevTools panel open or closed.</summary>
    void ToggleDevTools();

    /// <summary>Activates or deactivates the interactive element picker.</summary>
    void SetElementPickerActive(bool active);

    /// <summary>Refreshes the open F12 DevTools panel snapshot immediately.</summary>
    void RefreshDevTools();
}

/// <summary>
/// Internal zero-DevTools-dependency hook populated by <c>WowUI.Desktop.DevTools</c> at module initialization
/// in development builds so <see cref="WowUIDesktopDeveloperToolsDefaults.UseDeveloperTools"/> works with zero
/// <c>#if DEBUG</c> guards and zero dev-only DLLs in Release builds.
/// </summary>
internal static class WowUIDeveloperToolsHost
{
    private static Func<WowUIDesktopApplicationBuilder, bool, bool, int, WowUIDesktopApplicationBuilder>? s_defaultRegistrar;

    internal static void RegisterDefault(
        Func<WowUIDesktopApplicationBuilder, bool, bool, int, WowUIDesktopApplicationBuilder> registrar)
        => Volatile.Write(ref s_defaultRegistrar, registrar);

    internal static WowUIDesktopApplicationBuilder InvokeDefault(
        WowUIDesktopApplicationBuilder builder,
        bool enableDevTools,
        bool enableHotReload,
        int remoteServerPort)
        => Volatile.Read(ref s_defaultRegistrar)?.Invoke(builder, enableDevTools, enableHotReload, remoteServerPort) ?? builder;
}

/// <summary>
/// Zero-DevTools-dependency entry points on <see cref="WowUIDesktopApplicationBuilder"/> and
/// <see cref="WowUIDesktopSession"/>. In development builds (when <c>WowUI.Desktop.DevTools</c> is referenced,
/// automatically wired by <c>WowUI.Sdk</c>), <see cref="UseDeveloperTools"/> activates F12 DevTools and Hot Reload;
/// in Release builds (JIT, ReadyToRun, TrimmedJit, or Native AOT), it compiles cleanly as a zero-overhead no-op
/// with zero DevTools/HotReload assemblies deployed.
/// </summary>
public static class WowUIDesktopDeveloperToolsDefaults
{
    /// <summary>
    /// Enables Debug in-app F12 DevTools and dual-path Hot Reload when <c>WowUI.Desktop.DevTools</c> is present
    /// and development switches are enabled. Becomes a zero-overhead no-op in Release builds.
    /// </summary>
    public static WowUIDesktopApplicationBuilder UseDeveloperTools(
        this WowUIDesktopApplicationBuilder builder,
        bool enableDevTools = true,
        bool enableHotReload = true,
        int remoteServerPort = 0)
    {
        ArgumentNullException.ThrowIfNull(builder);
        if (!WowUIDesktopFeatureSwitches.IsDevToolsSupported && !WowUIDesktopFeatureSwitches.IsHotReloadSupported)
        {
            return builder;
        }

        return WowUIDeveloperToolsHost.InvokeDefault(builder, enableDevTools, enableHotReload, remoteServerPort);
    }

    /// <summary>Trim-safe bridge forwarding custom input router key-down events to Debug F12 DevTools.</summary>
    public static bool TryHandleDevToolsKeyDown(this WowUIDesktopSession session, VirtualKey key, KeyModifiers modifiers)
        => WowUIDesktopFeatureSwitches.IsDevToolsSupported && session.DeveloperToolsAttachment is { } dev && dev.HandleKeyDown(key, modifiers);

    /// <summary>Trim-safe bridge forwarding custom input router pointer-move events to Debug F12 DevTools.</summary>
    public static bool TryHandleDevToolsPointerMoved(this WowUIDesktopSession session, NodeId hit)
        => WowUIDesktopFeatureSwitches.IsDevToolsSupported && session.DeveloperToolsAttachment is { } dev && dev.HandlePointerMoved(hit);

    /// <summary>Trim-safe bridge forwarding custom input router pointer-down events to Debug F12 DevTools (returns true if consumed by picker).</summary>
    public static bool TryHandleDevToolsPointerDown(this WowUIDesktopSession session, NodeId hit)
        => WowUIDesktopFeatureSwitches.IsDevToolsSupported && session.DeveloperToolsAttachment is { } dev && dev.HandlePointerDown(hit);

    /// <summary>Trim-safe bridge forwarding custom input router pointer-up events to Debug F12 DevTools.</summary>
    public static bool TryHandleDevToolsPointerUp(this WowUIDesktopSession session)
        => WowUIDesktopFeatureSwitches.IsDevToolsSupported && session.DeveloperToolsAttachment is { } dev && dev.HandlePointerUp();

    /// <summary>Trim-safe bridge forwarding custom input router mouse-wheel events to Debug F12 DevTools.</summary>
    public static bool TryHandleDevToolsMouseWheel(this WowUIDesktopSession session, MouseWheelEvent wheel, NodeId hit)
        => WowUIDesktopFeatureSwitches.IsDevToolsSupported && session.DeveloperToolsAttachment is { } dev && dev.HandleMouseWheel(wheel, hit);

    /// <summary>Trim-safe bridge returning a DevTools-specific cursor (e.g. resize splitter) when hovering inside the F12 panel.</summary>
    public static CursorKind? TryResolveDevToolsCursor(this WowUIDesktopSession session, NodeId hit)
        => WowUIDesktopFeatureSwitches.IsDevToolsSupported && session.DeveloperToolsAttachment is { } dev ? dev.ResolveCursor(hit) : null;
}

/// <summary>
/// Internal zero-DevTools-dependency runtime factory resolved by <see cref="WowUIDesktopSession"/> only when
/// <see cref="WowUIDesktopFeatureSwitches.IsDevToolsSupported"/> or <see cref="WowUIDesktopFeatureSwitches.IsHotReloadSupported"/> is true.
/// </summary>
internal interface IWowUIDeveloperToolsRuntime
{
    IWowUIDeveloperToolsAttachment Attach(WowUIDesktopSession session, bool isPrimaryWindow);
}

/// <summary>
/// Internal per-window bridge between <see cref="WowUIDesktopSession"/> / <see cref="WowUIDesktopInputRouter"/>
/// and the Debug-only DevTools + HotReload implementation (contains no DevTools/HotReload types in its signature
/// so Release builds carry zero dependency on development assemblies).
/// </summary>
internal interface IWowUIDeveloperToolsAttachment : IWowUIDeveloperTools, IDisposable
{
    bool OwnsRootComponent { get; }

    bool TryMountHotReloadRoot<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] TRoot>(
        IServiceProvider services,
        bool isSingletonService)
        where TRoot : WowComponent;

    void OnRootMounted();
    void OnFirstFrameStarting();
    void OnThemeApplied(in ResolvedTheme theme);

    bool HandleKeyDown(VirtualKey key, KeyModifiers modifiers);
    bool HandlePointerMoved(NodeId hit);
    bool HandlePointerDown(NodeId hit);
    bool HandlePointerUp();
    bool HandleMouseWheel(MouseWheelEvent wheel, NodeId hit);
    CursorKind? ResolveCursor(NodeId hit);
}
