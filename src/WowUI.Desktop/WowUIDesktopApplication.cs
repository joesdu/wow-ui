using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.Metrics;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using WowUI.Core;
using WowUI.Hosting;
using WowUI.Platform.Abstractions;
using WowUI.Platform.Desktop;
using WowUI.Rendering.Abstractions;

namespace WowUI.Desktop;

/// <summary>
/// WowUI desktop application built on the .NET generic host.
/// </summary>
/// <example>
/// <code>
/// var builder = WowUIDesktopApplication.CreateBuilder(args);
/// builder.Window.Title = "My App";
/// builder.Services.AddSingleton&lt;MainViewModel&gt;();
/// builder.UseAntDesign();
/// return builder.Build().Run&lt;MainWindow&gt;();
/// </code>
/// </example>
public sealed class WowUIDesktopApplication : IDisposable
{
    private readonly IHost _host;
    private readonly WowUIDesktopServices _desktopServices;
    private bool _disposed;

    internal WowUIDesktopApplication(IHost host, WowUIDesktopOptions options)
    {
        _host = host;
        Options = options;
        _desktopServices = (WowUIDesktopServices)host.Services.GetRequiredService<IWowUIDesktopServices>();
    }

    /// <summary>Creates a builder preconfigured with configuration (appsettings.json, environment, command line), logging and WowUI services.</summary>
    public static WowUIDesktopApplicationBuilder CreateBuilder(string[]? args = null)
        => new(args ?? [], static settings => Host.CreateApplicationBuilder(settings));

    /// <summary>
    /// Creates a minimal builder for size-sensitive Native AOT apps: dependency injection, command-line configuration
    /// and host lifetime only. No appsettings.json, environment variables or logging providers are added (add them with
    /// <see cref="WowUIDesktopApplicationBuilder.Configuration"/> / <see cref="WowUIDesktopApplicationBuilder.Logging"/> when needed).
    /// </summary>
    public static WowUIDesktopApplicationBuilder CreateSlimBuilder(string[]? args = null)
        => new(args ?? [], static settings =>
        {
            var builder = Host.CreateEmptyApplicationBuilder(settings);
            builder.Configuration.AddCommandLine(settings.Args ?? []);
            return builder;
        });

    /// <summary>Application service provider.</summary>
    public IServiceProvider Services => _host.Services;

    public IConfiguration Configuration => _host.Services.GetRequiredService<IConfiguration>();
    public IHostEnvironment Environment => _host.Services.GetRequiredService<IHostEnvironment>();

    /// <summary>Effective window options (code values overridden by the <c>WowUI</c> configuration section).</summary>
    public WowUIDesktopOptions Options { get; }

    /// <summary>
    /// Starts hosted services, opens the main window, mounts <typeparamref name="TRoot"/> (resolved from DI when
    /// registered, otherwise constructed with constructor injection) and runs the UI loop on the calling thread until the
    /// window closes. Returns the process exit code.
    /// </summary>
    public int Run<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] TRoot>()
        where TRoot : WowComponent
        => Run(static session => session.Run(), CreateSession<TRoot>);

    /// <summary>
    /// Starts hosted services, opens the main window without a root component and runs <paramref name="body"/> on the
    /// calling thread. Use it when the application mounts its own tree under <see cref="WowUIContext.Root"/> or drives a
    /// custom loop; call <see cref="WowUIDesktopSession.Run"/> inside <paramref name="body"/> for the standard loop.
    /// Returns the value returned by <paramref name="body"/> as the process exit code.
    /// </summary>
    public int Run(Func<WowUIDesktopSession, int> body)
    {
        ArgumentNullException.ThrowIfNull(body);
        return Run(body, CreateSession);
    }

    /// <summary>
    /// Opens the main window (or a <see cref="HeadlessDesktopWindow"/> when <see cref="WowUIDesktopOptions.Headless"/>)
    /// and mounts <typeparamref name="TRoot"/> without running the loop. Intended for custom loops and tests; dispose the
    /// session to close the window. Hosted services are not started.
    /// </summary>
    public WowUIDesktopSession CreateSession<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] TRoot>()
        where TRoot : WowComponent
        => CreateSessionCore(static (session, services) =>
        {
            var registered = services.GetService<TRoot>();
            session.Mount(registered ?? ActivatorUtilities.CreateInstance<TRoot>(services), ownsComponent: registered is null);
        });

    /// <summary>
    /// Opens the main window (or a <see cref="HeadlessDesktopWindow"/>) without a root component. Mount components under
    /// <see cref="WowUIContext.Root"/> or call <see cref="WowUIDesktopSession.Mount"/>. Hosted services are not started.
    /// </summary>
    public WowUIDesktopSession CreateSession() => CreateSessionCore(mount: null);

    private int Run(Func<WowUIDesktopSession, int> body, Func<WowUIDesktopSession> createSession)
    {
        _host.StartAsync().GetAwaiter().GetResult();
        try
        {
            using var session = createSession();
            // IHostApplicationLifetime.StopApplication() (or Ctrl+C) closes the window on the UI thread.
            using var stopping = _host.Services.GetRequiredService<IHostApplicationLifetime>().ApplicationStopping
                .Register(() => session.Dispatcher.Post(session.Window.RequestClose));
            return body(session);
        }
        finally
        {
            _host.StopAsync().GetAwaiter().GetResult();
        }
    }

    private WowUIDesktopSession CreateSessionCore(Action<WowUIDesktopSession, IServiceProvider>? mount)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        var logger = _host.Services.GetService<ILoggerFactory>()?.CreateLogger("WowUI.Desktop");
        var windowCreateStart = Stopwatch.GetTimestamp();
        var platform = CreatePlatform(out var window);
        var windowCreated = Stopwatch.GetTimestamp();
        IRenderBackend? backend = null;
        WowUIDesktopSession? session = null;
        try
        {
            Options.ConfigureNativeWindow?.Invoke(window);
            backend = Options.Headless
                ? new HeadlessRenderBackend()
                : platform.CreateRenderBackend(Options.ExecutionMode, Options.Fonts);
            var backendCreated = Stopwatch.GetTimestamp();
            session = new WowUIDesktopSession(
                window,
                backend,
                platform,
                _host.Services,
                Options,
                _host.Services.GetServices<IWowUIDesignSystem>(),
                logger);
            session.StartupTimestamps = new WowUIDesktopStartupTimestamps(windowCreateStart, windowCreated, backendCreated);
            _desktopServices.Attach(session);
            mount?.Invoke(session, _host.Services);

            var ownedBackend = backend;
            var ownedSession = session;
            session.Disposed = () =>
            {
                _desktopServices.Detach(ownedSession);
                ownedBackend.Dispose();
                platform.Dispose();
            };
            return session;
        }
        catch
        {
            if (session is not null)
            {
                _desktopServices.Detach(session);
                session.Dispose();
            }
            backend?.Dispose();
            platform.Dispose();
            throw;
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _host.Dispose();
    }

    private DesktopPlatformHost CreatePlatform(out INativeDesktopWindow window)
    {
        if (Options.Headless)
        {
            window = new HeadlessDesktopWindow(Options.Width, Options.Height);
            window.SetTitle(Options.Title);
            return DesktopPlatformHost.FromWindow(window);
        }

        var platform = DesktopPlatformHost.CreateNativeWindow(
            Options.Title,
            Options.Width,
            Options.Height,
            Options.EnableDirectComposition,
            Options.ToWindowCreateOptions());
        window = platform.NativeWindow!;
        return platform;
    }
}

/// <summary>
/// Builder for <see cref="WowUIDesktopApplication"/>; a full <see cref="IHostApplicationBuilder"/> so standard
/// <c>Microsoft.Extensions.*</c> extension methods work unchanged.
/// </summary>
public sealed class WowUIDesktopApplicationBuilder : IWowUIBuilder, IHostApplicationBuilder
{
    private readonly HostApplicationBuilder _inner;
    private bool _built;

    // The host factory is passed in (rather than selected by a flag) so Native AOT trimming keeps only the host defaults
    // of the entry point the application actually calls.
    internal WowUIDesktopApplicationBuilder(string[] args, Func<HostApplicationBuilderSettings, HostApplicationBuilder> createHost)
    {
        // "--headless" is a value-less flag; strip it so the command-line provider never pairs it with the next argument.
        var headless = Array.Exists(args, a => string.Equals(a, "--headless", StringComparison.OrdinalIgnoreCase));
        var hostArgs = headless
            ? Array.FindAll(args, a => !string.Equals(a, "--headless", StringComparison.OrdinalIgnoreCase))
            : args;

        _inner = createHost(new HostApplicationBuilderSettings { Args = hostArgs });
        _inner.Configuration.AddCommandLine(hostArgs, WowUIDesktopOptions.CommandLineSwitchMappings);
        Window.Headless = headless;

        Services.AddSingleton(Window);
        Services.AddSingleton<WowUIDesktopServices>();
        Services.AddSingleton<IWowUIDesktopServices>(static sp => sp.GetRequiredService<WowUIDesktopServices>());
        Services.AddTransient(static sp => sp.GetRequiredService<IWowUIDesktopServices>().Context);
        Services.AddTransient(static sp => sp.GetRequiredService<IWowUIDesktopServices>().Clipboard);
        Services.AddTransient(static sp => sp.GetRequiredService<IWowUIDesktopServices>().Dispatcher);
    }

    /// <summary>Main window and render loop options.</summary>
    public WowUIDesktopOptions Window { get; } = new();

    public IServiceCollection Services => _inner.Services;
    public IConfigurationManager Configuration => _inner.Configuration;
    public IHostEnvironment Environment => _inner.Environment;
    public ILoggingBuilder Logging => _inner.Logging;
    public IMetricsBuilder Metrics => _inner.Metrics;
    public IDictionary<object, object> Properties => ((IHostApplicationBuilder)_inner).Properties;

    /// <summary>Configures <see cref="Window"/> fluently.</summary>
    public WowUIDesktopApplicationBuilder ConfigureWindow(Action<WowUIDesktopOptions> configure)
    {
        ArgumentNullException.ThrowIfNull(configure);
        configure(Window);
        return this;
    }

    public void ConfigureContainer<TContainerBuilder>(
        IServiceProviderFactory<TContainerBuilder> factory,
        Action<TContainerBuilder>? configure = null)
        where TContainerBuilder : notnull
        => _inner.ConfigureContainer(factory, configure);

    /// <summary>Builds the application. Configuration values in the <c>WowUI</c> section override <see cref="Window"/>.</summary>
    public WowUIDesktopApplication Build()
    {
        if (_built) throw new InvalidOperationException("Build() can only be called once.");
        _built = true;

        Window.ApplyConfiguration(_inner.Configuration.GetSection(WowUIDesktopOptions.SectionName));
        if (Window.Headless && Window.AutoExitAfterFrames <= 0)
        {
            Window.AutoExitAfterFrames = 3;
        }
        return new WowUIDesktopApplication(_inner.Build(), Window);
    }
}
