using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using WowUI.Core;
using WowUI.DevTools;
using WowUI.Rendering.Abstractions;
using WowUI.Style;

namespace WowUI.Mobile;

/// <summary>
/// Configuration for <see cref="WowUIMobileDeveloperToolsExtensions.UseDeveloperTools"/>.
/// Completely trimmed away in Release / Android ILLink / iOS Native AOT builds when
/// <see cref="DevToolsFeature.IsSupported"/> is <see langword="false"/>.
/// </summary>
public sealed class WowUIMobileDeveloperToolsOptions
{
    /// <summary>Enables mobile DevTools attachment when <see cref="DevToolsFeature.IsSupported"/> is true. Default <see langword="true"/>.</summary>
    public bool EnableDevTools { get; set; } = true;

    /// <summary>
    /// Loopback HTTP/WebSocket port for <see cref="DevToolsRemoteServer"/> (<c>9229</c> by default — inspect from desktop Chrome via
    /// <c>adb forward tcp:9229 tcp:9229</c>; set <c>0</c> for an ephemeral OS-assigned port in tests, or <c>-1</c> to disable the server).
    /// </summary>
    public int RemoteServerPort { get; set; } = 9229;

    /// <summary>When <see langword="true"/>, renders box-model layout outlines via <see cref="RenderFramePipeline.OverlayPaintHook"/>. Default <see langword="false"/>.</summary>
    public bool ShowLayoutBoundsOverlay { get; set; }
}

/// <summary>
/// Trim-friendly mobile DevTools controller exposing remote Chrome F12 inspection state without
/// retaining <c>WowUI.DevTools</c> types in Release builds.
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

/// <summary>
/// Extension methods enabling Debug remote Chrome F12 DevTools on <see cref="WowUIMobileApplicationBuilder"/>.
/// Statically trimmed to zero bytes in Release builds via <see cref="DevToolsFeature.IsSupported"/>.
/// </summary>
public static class WowUIMobileDeveloperToolsExtensions
{
    /// <summary>
    /// Enables Debug remote Chrome F12 DevTools (<see cref="DevToolsRemoteServer"/> on loopback, reachable from a host browser
    /// via <c>adb forward tcp:9229 tcp:9229</c>). In Release builds where <see cref="DevToolsFeature.IsSupported"/> is
    /// <see langword="false"/>, this call is a zero-overhead no-op and all <c>WowUI.DevTools</c> code is trimmed away.
    /// </summary>
    public static WowUIMobileApplicationBuilder UseDeveloperTools(
        this WowUIMobileApplicationBuilder builder,
        Action<WowUIMobileDeveloperToolsOptions>? configure = null)
    {
        ArgumentNullException.ThrowIfNull(builder);
        if (!DevToolsFeature.IsSupported)
        {
            return builder;
        }

        var options = new WowUIMobileDeveloperToolsOptions();
        configure?.Invoke(options);
        builder.Services.TryAddSingleton(options);
        builder.Services.TryAddSingleton<IWowUIMobileDeveloperToolsRuntime, WowUIMobileDeveloperToolsRuntime>();
        return builder;
    }

    /// <summary>
    /// Returns the live <see cref="DevToolsAgent"/> attached to <paramref name="session"/> in Debug builds,
    /// or <see langword="null"/> when DevTools are disabled or trimmed.
    /// </summary>
    public static DevToolsAgent? TryGetDevToolsAgent(this WowUIMobileSession session)
    {
        ArgumentNullException.ThrowIfNull(session);
        if (!DevToolsFeature.IsSupported)
        {
            return null;
        }

        return (session.DeveloperTools as MobileDevToolsSessionHandle)?.Agent;
    }
}

internal sealed class WowUIMobileDeveloperToolsRuntime(WowUIMobileDeveloperToolsOptions options) : IWowUIMobileDeveloperToolsRuntime
{
    public IWowUIMobileDeveloperTools Attach(WowUIMobileSession session)
    {
        if (!DevToolsFeature.IsSupported || !options.EnableDevTools)
        {
            return NullMobileDeveloperTools.Instance;
        }

        return new MobileDevToolsSessionHandle(session, options);
    }
}

internal sealed class MobileDevToolsSessionHandle : IWowUIMobileDeveloperTools
{
    private readonly WowUIMobileSession _session;
    private readonly DevToolsAgent _agent;
    private readonly DevToolsRemoteServer? _remoteServer;
    private bool _disposed;

    public MobileDevToolsSessionHandle(WowUIMobileSession session, WowUIMobileDeveloperToolsOptions options)
    {
        _session = session;
        var styleCache = session.Context.ActiveStyleCache ?? new StyleSheetCache();
        _agent = new DevToolsAgent(
            session.Arena,
            session.Pipeline,
            session.Backend,
            session.Scheduler,
            styleCache,
            () => session.Context.ActiveTheme ?? ThemeEngine.Resolve())
        {
            OnWakeRequested = session.RequestRender
        };

        _agent.AttachOverlay(session.Context.Root);
        if (options.ShowLayoutBoundsOverlay)
        {
            _agent.Overlay.ShowLayoutBounds = true;
        }

        if (options.RemoteServerPort is >= 0 and <= 65535)
        {
            try
            {
                var server = new DevToolsRemoteServer(
                    _agent,
                    () => _session.Context.Root,
                    options.RemoteServerPort);
                server.Start();
                _remoteServer = server;
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                Console.WriteLine($"[WowUI.Mobile.DevTools] Remote server failed to bind port {options.RemoteServerPort}: {ex.Message}");
            }
        }
    }

    public DevToolsAgent Agent => _agent;
    public bool IsDevToolsEnabled => !_disposed;
    public string? RemoteEndpointUrl => _remoteServer?.EndpointUrl;

    public void RefreshSnapshot()
    {
        if (!_disposed)
        {
            _session.RequestRender();
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _remoteServer?.Dispose();
        _agent.DetachOverlay();
    }
}
