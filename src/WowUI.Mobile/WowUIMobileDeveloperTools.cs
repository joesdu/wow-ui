using System.Diagnostics.CodeAnalysis;

namespace WowUI.Mobile;

/// <summary>
/// Trimmer-aware feature switch mirrored inside <c>WowUI.Mobile</c> so the runtime host carries zero
/// dependency on <c>WowUI.DevTools</c> while keeping Release / ILLink / Native AOT dead-code elimination.
/// </summary>
internal static partial class WowUIMobileFeatureSwitches
{
    [FeatureSwitchDefinition("WowUI.DevTools.IsSupported")]
    internal static bool IsDevToolsSupported
        => AppContext.TryGetSwitch("WowUI.DevTools.IsSupported", out var enabled) ? enabled : true;
}

/// <summary>
/// Configuration for <see cref="WowUIMobileDeveloperToolsExtensions.UseDeveloperTools"/>.
/// Completely omitted from Release builds when <c>WowUI.Mobile.DevTools</c> is referenced only in development
/// (as done automatically by <c>WowUI.Sdk</c>), and statically trimmed to zero bytes under ILLink / Native AOT.
/// </summary>
public sealed class WowUIMobileDeveloperToolsOptions
{
    /// <summary>Enables mobile DevTools attachment when development switches are active. Default <see langword="true"/>.</summary>
    public bool EnableDevTools { get; set; } = true;

    /// <summary>
    /// Loopback HTTP/WebSocket port for remote Chrome F12 DevTools (<c>9229</c> by default — inspect from desktop Chrome via
    /// <c>adb forward tcp:9229 tcp:9229</c>; set <c>0</c> for an ephemeral OS-assigned port in tests, or <c>-1</c> to disable the server).
    /// </summary>
    public int RemoteServerPort { get; set; } = 9229;

    /// <summary>When <see langword="true"/>, renders box-model layout outlines via the frame pipeline overlay hook. Default <see langword="false"/>.</summary>
    public bool ShowLayoutBoundsOverlay { get; set; }
}

/// <summary>
/// Trim-friendly mobile DevTools controller exposing remote Chrome F12 inspection state without
/// requiring Release builds to reference <c>WowUI.DevTools</c>.
/// </summary>
public interface IWowUIMobileDeveloperTools : IDisposable
{
    /// <summary>True when mobile DevTools are active in this session.</summary>
    bool IsDevToolsEnabled { get; }

    /// <summary>Loopback HTTP URL of the running remote F12 DevTools server (for example <c>http://127.0.0.1:9229/</c>), or <see langword="null"/>.</summary>
    string? RemoteEndpointUrl { get; }

    /// <summary>Forces an immediate DevTools tree/perf snapshot broadcast.</summary>
    void RefreshSnapshot();
}

internal interface IWowUIMobileDeveloperToolsRuntime
{
    IWowUIMobileDeveloperTools Attach(WowUIMobileSession session);
}

internal sealed class NullMobileDeveloperTools : IWowUIMobileDeveloperTools
{
    public static NullMobileDeveloperTools Instance { get; } = new();
    private NullMobileDeveloperTools() { }

    public bool IsDevToolsEnabled => false;
    public string? RemoteEndpointUrl => null;
    public void RefreshSnapshot() { }
    public void Dispose() { }
}

internal static class WowUIMobileDeveloperToolsHost
{
    private static Func<WowUIMobileApplicationBuilder, Action<WowUIMobileDeveloperToolsOptions>?, WowUIMobileApplicationBuilder>? s_defaultRegistrar;

    internal static void RegisterDefault(
        Func<WowUIMobileApplicationBuilder, Action<WowUIMobileDeveloperToolsOptions>?, WowUIMobileApplicationBuilder> registrar)
        => Volatile.Write(ref s_defaultRegistrar, registrar);

    internal static WowUIMobileApplicationBuilder InvokeDefault(
        WowUIMobileApplicationBuilder builder,
        Action<WowUIMobileDeveloperToolsOptions>? configure)
        => Volatile.Read(ref s_defaultRegistrar)?.Invoke(builder, configure) ?? builder;
}

/// <summary>
/// Extension methods enabling Debug remote Chrome F12 DevTools on <see cref="WowUIMobileApplicationBuilder"/>.
/// Physically absent from Release outputs when packaged via <c>WowUI.Sdk</c> and statically trimmed to zero bytes under ILLink / AOT.
/// </summary>
public static class WowUIMobileDeveloperToolsExtensions
{
    /// <summary>
    /// Enables Debug remote Chrome F12 DevTools (on loopback, reachable from a host browser via
    /// <c>adb forward tcp:9229 tcp:9229</c>) when <c>WowUI.Mobile.DevTools</c> is present and development switches are enabled.
    /// In Release builds, this call is a zero-overhead no-op with zero DevTools assemblies deployed.
    /// </summary>
    public static WowUIMobileApplicationBuilder UseDeveloperTools(
        this WowUIMobileApplicationBuilder builder,
        Action<WowUIMobileDeveloperToolsOptions>? configure = null)
    {
        ArgumentNullException.ThrowIfNull(builder);
        if (!WowUIMobileFeatureSwitches.IsDevToolsSupported)
        {
            return builder;
        }

        return WowUIMobileDeveloperToolsHost.InvokeDefault(builder, configure);
    }
}
