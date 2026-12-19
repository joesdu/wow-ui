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
    public static WowUIDesktopApplicationBuilder CreateBuilder(string[]? args = null) => new(args ?? []);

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
    {
        _host.StartAsync().GetAwaiter().GetResult();
        try
        {
            using var session = CreateSession<TRoot>();
            // IHostApplicationLifetime.StopApplication() (or Ctrl+C) closes the window on the UI thread.
            using var stopping = _host.Services.GetRequiredService<IHostApplicationLifetime>().ApplicationStopping
                .Register(() => session.Dispatcher.Post(session.Window.RequestClose));
            return session.Run();
        }
        finally
        {
            _host.StopAsync().GetAwaiter().GetResult();
        }
    }

    /// <summary>
    /// Opens the main window (or a <see cref="HeadlessDesktopWindow"/> when <see cref="WowUIDesktopOptions.Headless"/>)
    /// and mounts <typeparamref name="TRoot"/> without running the loop. Intended for custom loops and tests; dispose the
    /// session to close the window. Hosted services are not started.
    /// </summary>
    public WowUIDesktopSession CreateSession<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] TRoot>()
        where TRoot : WowComponent
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        var logger = _host.Services.GetService<ILoggerFactory>()?.CreateLogger("WowUI.Desktop");
        var platform = CreatePlatform(out var window);
        IRenderBackend? backend = null;
        WowUIDesktopSession? session = null;
        try
        {
            backend = Options.Headless ? new HeadlessRenderBackend() : platform.CreateRenderBackend();
            session = new WowUIDesktopSession(
                window,
                backend,
                platform,
                _host.Services,
                Options,
                _host.Services.GetServices<IWowUIDesignSystem>(),
                logger);
            _desktopServices.Attach(session);

            var registered = _host.Services.GetService<TRoot>();
            var root = registered ?? ActivatorUtilities.CreateInstance<TRoot>(_host.Services);
            session.Mount(root, ownsComponent: registered is null);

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

    internal WowUIDesktopApplicationBuilder(string[] args)
    {
        // "--headless" is a value-less flag; strip it so the command-line provider never pairs it with the next argument.
        var headless = Array.Exists(args, a => string.Equals(a, "--headless", StringComparison.OrdinalIgnoreCase));
        var hostArgs = headless
            ? Array.FindAll(args, a => !string.Equals(a, "--headless", StringComparison.OrdinalIgnoreCase))
            : args;

        _inner = Host.CreateApplicationBuilder(new HostApplicationBuilderSettings { Args = hostArgs });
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
