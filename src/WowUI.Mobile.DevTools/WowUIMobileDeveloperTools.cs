using System.ComponentModel;
using Microsoft.Extensions.DependencyInjection.Extensions;
using WowUI.DevTools;
using WowUI.Style;

namespace WowUI.Mobile;

/// <summary>
/// Auto-invoked bootstrap hook (via generated <c>[ModuleInitializer]</c> from <c>WowUI.Mobile.DevTools.targets</c>)
/// wiring the concrete Mobile remote Chrome F12 DevTools runtime into <see cref="WowUI.Mobile"/> without
/// forcing <c>WowUI.Mobile</c> to depend on <c>WowUI.DevTools</c> at runtime.
/// </summary>
[EditorBrowsable(EditorBrowsableState.Never)]
public static class WowUIMobileDeveloperToolsBootstrap
{
    /// <summary>Registers the mobile developer tools runtime with <see cref="WowUIMobileDeveloperToolsHost"/>.</summary>
    public static void EnsureRegistered()
    {
        if (!DevToolsFeature.IsSupported)
        {
            return;
        }

        WowUIMobileDeveloperToolsHost.RegisterDefault(static (builder, configure) =>
        {
            var options = new WowUIMobileDeveloperToolsOptions();
            configure?.Invoke(options);
            builder.Services.TryAddSingleton(options);
            builder.Services.TryAddSingleton<IWowUIMobileDeveloperToolsRuntime, WowUIMobileDeveloperToolsRuntime>();
            return builder;
        });
    }
}

/// <summary>
/// Debug inspection helpers for <see cref="WowUIMobileSession"/> when <c>WowUI.Mobile.DevTools</c> is referenced.
/// </summary>
public static class WowUIMobileDeveloperToolsInspectionExtensions
{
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
