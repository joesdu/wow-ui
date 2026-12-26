using System.Diagnostics.CodeAnalysis;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Diagnostics.Metrics;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using WowUI.Core;
using WowUI.Hosting;
using WowUI.Platform.Abstractions;
using WowUI.Platform.Browser;
using WowUI.Reactive;
using WowUI.Rendering.Abstractions;
using WowUI.Rendering.Gpu;

namespace WowUI.Browser;

/// <summary>
/// Trimmer-aware feature switches mirrored inside <c>WowUI.Browser</c> so applications opting into an alternate
/// browser rendering engine (such as <c>WowUI.Rendering.Web</c> via <c>builder.UseSkiaWasm()</c>) can trim away
/// the default <c>WowUI.Rendering.Gpu</c> backend when publishing trimmed WebAssembly bundles.
/// </summary>
internal static class WowUIBrowserFeatureSwitches
{
    [FeatureSwitchDefinition("WowUI.Rendering.DefaultGpu.IsSupported")]
    internal static bool IsDefaultGpuSupported
        => AppContext.TryGetSwitch("WowUI.Rendering.DefaultGpu.IsSupported", out var enabled) ? enabled : true;
}

/// <summary>
/// Unified WebAssembly browser application built on <see cref="IWowUIBuilder"/> and <see cref="IHost"/>.
/// Defaults to <c>WowUI.Rendering.Gpu</c> (WebGL 2.0 analytical SDF + native OS Canvas2D typography, zero <c>SkiaSharp</c>)
/// and supports the exact same <c>.UseAntDesign()</c>, <c>.UseArcDesign()</c>, <c>.UseRouter(...)</c>, <c>.UseSkiaWasm()</c>,
/// and DI extensions as <c>WowUI.Desktop</c>.
/// </summary>
public sealed class WowUIBrowserApplication : IDisposable
{
    private readonly IHost _host;
    private readonly WowUIBrowserServices _browserServices;
    private bool _disposed;

    internal WowUIBrowserApplication(IHost host, WowUIBrowserOptions options)
    {
        _host = host;
        Options = options;
        _browserServices = (WowUIBrowserServices)host.Services.GetRequiredService<IWowUIBrowserServices>();
    }

    /// <summary>Creates a lightweight, browser-sandbox-safe builder implementing <see cref="IWowUIBuilder"/>.</summary>
    public static WowUIBrowserApplicationBuilder CreateBuilder(string[]? args = null)
        => new(args ?? []);

    /// <summary>Application service provider.</summary>
    public IServiceProvider Services => _host.Services;

    public IConfiguration Configuration => _host.Services.GetRequiredService<IConfiguration>();
    public IHostEnvironment Environment => _host.Services.GetRequiredService<IHostEnvironment>();

    /// <summary>Effective browser host options.</summary>
    public WowUIBrowserOptions Options { get; }

    /// <summary>Creates a browser UI session and mounts <typeparamref name="TRoot"/> via dependency injection.</summary>
    public WowUIBrowserSession CreateSession<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] TRoot>()
        where TRoot : WowComponent
        => CreateSessionCore(static (session, services) =>
        {
            using var scope = session.EnterSchedulerScope();
            var registered = services.GetService<TRoot>();
            session.Mount(registered ?? ActivatorUtilities.CreateInstance<TRoot>(services), ownsComponent: registered is null);
        });

    /// <summary>Creates a rootless browser UI session; mount components under <see cref="WowUIContext.Root"/> or via <see cref="WowUIBrowserSession.Mount"/>.</summary>
    public WowUIBrowserSession CreateSession() => CreateSessionCore(mount: null);

    /// <summary>Starts hosted services, mounts <typeparamref name="TRoot"/>, runs <paramref name="body"/>, and stops cleanly.</summary>
    public int Run<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] TRoot>(Func<WowUIBrowserSession, int> body)
        where TRoot : WowComponent
    {
        ArgumentNullException.ThrowIfNull(body);
        return RunCore(body, CreateSession<TRoot>);
    }

    /// <summary>Starts hosted services, creates a rootless session, runs <paramref name="body"/>, and stops cleanly.</summary>
    public int Run(Func<WowUIBrowserSession, int> body)
    {
        ArgumentNullException.ThrowIfNull(body);
        return RunCore(body, CreateSession);
    }

    /// <summary>Starts hosted services asynchronously (recommended in live browser WASM), mounts <typeparamref name="TRoot"/>, and runs <paramref name="body"/>.</summary>
    public async Task<int> RunAsync<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] TRoot>(
        Func<WowUIBrowserSession, Task<int>> body,
        CancellationToken cancellationToken = default)
        where TRoot : WowComponent
    {
        ArgumentNullException.ThrowIfNull(body);
        await _host.StartAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            using var session = CreateSession<TRoot>();
            return await body(session).ConfigureAwait(false);
        }
        finally
        {
            await _host.StopAsync(CancellationToken.None).ConfigureAwait(false);
        }
    }

    private int RunCore(Func<WowUIBrowserSession, int> body, Func<WowUIBrowserSession> createSession)
    {
        _host.StartAsync().GetAwaiter().GetResult();
        try
        {
            using var session = createSession();
            return body(session);
        }
        finally
        {
            _host.StopAsync().GetAwaiter().GetResult();
        }
    }

    private WowUIBrowserSession CreateSessionCore(Action<WowUIBrowserSession, IServiceProvider>? mount)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        var width = Options.Width;
        var height = Options.Height;
        var dpr = Options.DevicePixelRatio;
#if BROWSER
        if (OperatingSystem.IsBrowser() && Options.UseLiveBrowserViewport && Options.JsHost is null)
        {
            (width, height, dpr) = WasmBrowserJsHost.ReadInitialViewport();
        }
#endif

        var platform = new BrowserPlatformHost(width, height, dpr, Options.JsHost, Options.Fonts);
        var scheduler = new ReactiveScheduler();
        WowUIBrowserSession? session = null;
        try
        {
            using var scope = scheduler.EnterScope();
            session = new WowUIBrowserSession(
                platform,
                scheduler,
                _host.Services,
                Options,
                _host.Services.GetServices<IWowUIDesignSystem>());
            _browserServices.Attach(session);
            mount?.Invoke(session, _host.Services);

            var ownedSession = session;
            session.Disposed = () => _browserServices.Detach(ownedSession);
            return session;
        }
        catch
        {
            if (session is not null)
            {
                _browserServices.Detach(session);
                session.Dispose();
            }
            else
            {
                platform.Dispose();
            }
            throw;
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _host.Dispose();
    }
}

/// <summary>
/// Builder for <see cref="WowUIBrowserApplication"/> implementing <see cref="IWowUIBuilder"/> and <see cref="IHostApplicationBuilder"/>.
/// </summary>
public sealed class WowUIBrowserApplicationBuilder : IWowUIBuilder, IHostApplicationBuilder
{
    private readonly HostApplicationBuilder _inner;
    private bool _built;

    internal WowUIBrowserApplicationBuilder(string[] args)
    {
        _inner = Host.CreateEmptyApplicationBuilder(new HostApplicationBuilderSettings { Args = args });
        if (args.Length > 0)
        {
            _inner.Configuration.AddCommandLine(args);
        }

        Services.AddSingleton(Browser);
        if (WowUIBrowserFeatureSwitches.IsDefaultGpuSupported)
        {
            Services.TryAddSingleton<IWowUIRenderBackendFactory>(GpuRenderBackendFactory.Instance);
            BrowserPlatformHost.DefaultRenderBackendFactory ??= GpuRenderBackendFactory.Instance;
        }
        Services.AddSingleton<WowUIBrowserServices>();
        Services.AddSingleton<IWowUIBrowserServices>(static sp => sp.GetRequiredService<WowUIBrowserServices>());
        Services.AddTransient(static sp => sp.GetRequiredService<IWowUIBrowserServices>().Context);
        Services.AddTransient(static sp => sp.GetRequiredService<IWowUIBrowserServices>().Platform);
        Services.AddTransient(static sp => sp.GetRequiredService<IWowUIBrowserServices>().Clipboard);
        Services.AddTransient(static sp => sp.GetRequiredService<IWowUIBrowserServices>().FileDialogs);
        Services.AddTransient(static sp => sp.GetRequiredService<IWowUIBrowserServices>().Dispatcher);
    }

    /// <summary>Browser canvas, viewport, font, and JS bridge options.</summary>
    public WowUIBrowserOptions Browser { get; } = new();

    public IServiceCollection Services => _inner.Services;
    public IConfigurationManager Configuration => _inner.Configuration;
    public IHostEnvironment Environment => _inner.Environment;
    public ILoggingBuilder Logging => _inner.Logging;
    public IMetricsBuilder Metrics => _inner.Metrics;
    public IDictionary<object, object> Properties => ((IHostApplicationBuilder)_inner).Properties;

    /// <summary>Configures <see cref="Browser"/> fluently.</summary>
    public WowUIBrowserApplicationBuilder ConfigureBrowser(Action<WowUIBrowserOptions> configure)
    {
        ArgumentNullException.ThrowIfNull(configure);
        configure(Browser);
        return this;
    }

    public void ConfigureContainer<TContainerBuilder>(
        IServiceProviderFactory<TContainerBuilder> factory,
        Action<TContainerBuilder>? configure = null)
        where TContainerBuilder : notnull
        => _inner.ConfigureContainer(factory, configure);

    /// <summary>Builds the browser application.</summary>
    public WowUIBrowserApplication Build()
    {
        if (_built) throw new InvalidOperationException("Build() can only be called once.");
        _built = true;
        return new WowUIBrowserApplication(_inner.Build(), Browser);
    }
}
