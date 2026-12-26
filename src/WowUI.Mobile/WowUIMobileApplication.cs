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
using WowUI.Platform.Mobile;
using WowUI.Platform.Mobile.Android;
using WowUI.Platform.Mobile.Ios;
using WowUI.Rendering.Abstractions;
using WowUI.Rendering.Gpu;

namespace WowUI.Mobile;

/// <summary>
/// Trimmer-aware feature switch allowing mobile apps that explicitly install <c>WowUI.Rendering.Impeller</c>
/// to trim away the default <c>WowUI.Rendering.Gpu</c> engine under Native AOT / ILLink.
/// </summary>
internal static partial class WowUIMobileFeatureSwitches
{
    [FeatureSwitchDefinition("WowUI.Rendering.DefaultGpu.IsSupported")]
    internal static bool IsDefaultGpuSupported
        => AppContext.TryGetSwitch("WowUI.Rendering.DefaultGpu.IsSupported", out var isEnabled) ? isEnabled : true;
}

/// <summary>
/// Unified mobile application built on <see cref="IWowUIBuilder"/> and <see cref="IHost"/> for Android and iOS.
/// Supports the exact same <c>.UseAntDesignMobile()</c>, <c>.UseRouter(...)</c>, and DI extensions as <c>WowUI.Desktop</c>.
/// </summary>
public sealed class WowUIMobileApplication : IDisposable
{
    private readonly IHost _host;
    private readonly WowUIMobileServices _mobileServices;
    private bool _disposed;

    internal WowUIMobileApplication(IHost host, WowUIMobileOptions options)
    {
        _host = host;
        Options = options;
        _mobileServices = (WowUIMobileServices)host.Services.GetRequiredService<IWowUIMobileServices>();
    }

    /// <summary>Creates a lightweight, sandbox-safe mobile host builder compatible with Android, iOS, and headless net11.0 tests.</summary>
    public static WowUIMobileApplicationBuilder CreateBuilder(string[]? args = null)
        => new(args ?? []);

    /// <summary>Application service provider.</summary>
    public IServiceProvider Services => _host.Services;

    public IConfiguration Configuration => _host.Services.GetRequiredService<IConfiguration>();
    public IHostEnvironment Environment => _host.Services.GetRequiredService<IHostEnvironment>();

    /// <summary>Effective mobile host options.</summary>
    public WowUIMobileOptions Options { get; }

    /// <summary>Creates a mobile UI session and mounts <typeparamref name="TRoot"/> via dependency injection.</summary>
    public WowUIMobileSession CreateSession<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] TRoot>()
        where TRoot : WowComponent
        => CreateSessionCore(static (session, services) =>
        {
            var registered = services.GetService<TRoot>();
            session.Mount(registered ?? ActivatorUtilities.CreateInstance<TRoot>(services), ownsComponent: registered is null);
        });

    /// <summary>Creates a rootless mobile UI session; mount components under <see cref="WowUIContext.Root"/> or via <see cref="WowUIMobileSession.Mount"/>.</summary>
    public WowUIMobileSession CreateSession() => CreateSessionCore(mount: null);

    /// <summary>Starts hosted services, creates a session mounting <typeparamref name="TRoot"/>, runs <paramref name="body"/>, and stops cleanly.</summary>
    public int Run<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] TRoot>(Func<WowUIMobileSession, int> body)
        where TRoot : WowComponent
    {
        ArgumentNullException.ThrowIfNull(body);
        return RunCore(body, CreateSession<TRoot>);
    }

    /// <summary>Starts hosted services, creates a rootless session, runs <paramref name="body"/>, and stops cleanly.</summary>
    public int Run(Func<WowUIMobileSession, int> body)
    {
        ArgumentNullException.ThrowIfNull(body);
        return RunCore(body, CreateSession);
    }

    private int RunCore(Func<WowUIMobileSession, int> body, Func<WowUIMobileSession> createSession)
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

    private WowUIMobileSession CreateSessionCore(Action<WowUIMobileSession, IServiceProvider>? mount)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        var platform = Options.ExistingPlatformHost ?? CreateDefaultPlatformHost();
        var ownsPlatform = Options.ExistingPlatformHost is null || Options.OwnsPlatformHost;
        WowUIMobileSession? session = null;
        try
        {
            session = new WowUIMobileSession(
                platform,
                ownsPlatform,
                _host.Services,
                Options,
                _host.Services.GetServices<IWowUIDesignSystem>());
            _mobileServices.Attach(session);
            mount?.Invoke(session, _host.Services);

            var ownedSession = session;
            session.Disposed = () => _mobileServices.Detach(ownedSession);
            return session;
        }
        catch
        {
            if (session is not null)
            {
                _mobileServices.Detach(session);
                session.Dispose();
            }
            else if (ownsPlatform)
            {
                platform.Dispose();
            }
            throw;
        }
    }

    private MobilePlatformHost CreateDefaultPlatformHost()
    {
        if (Options.DeviceService is null
            && Options.HapticsService is null
            && Options.FileDialogService is null
            && Options.ShareService is null)
        {
            return new MobilePlatformHost(Options.Platform, Options.InitialSafeArea, Options.PermissionService);
        }

        if (Options.Platform == TargetPlatformKind.IOS)
        {
            var iosHost = new IosSurfaceHost(new IosSurfaceHostOptions
            {
                InitialSafeArea = Options.InitialSafeArea ?? IosSafeAreaObserver.DynamicIslandPortrait,
                PermissionService = Options.PermissionService,
                DeviceService = Options.DeviceService,
                HapticsService = Options.HapticsService,
                FileDialogService = Options.FileDialogService,
                ShareService = Options.ShareService
            });
            return new MobilePlatformHost(iosHost);
        }

        if (Options.Platform == TargetPlatformKind.Android)
        {
            var androidHost = new AndroidSurfaceHost(new AndroidSurfaceHostOptions
            {
                InitialSafeArea = Options.InitialSafeArea ?? new SafeAreaInsets(Top: 28f, Right: 0f, Bottom: 24f, Left: 0f),
                PermissionService = Options.PermissionService,
                DeviceService = Options.DeviceService,
                HapticsService = Options.HapticsService,
                FileDialogService = Options.FileDialogService,
                ShareService = Options.ShareService
            });
            return new MobilePlatformHost(androidHost);
        }

        throw new ArgumentOutOfRangeException(
            nameof(Options.Platform),
            Options.Platform,
            "MobilePlatformHost supports only Android or IOS.");
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _host.Dispose();
    }
}

/// <summary>
/// Builder for <see cref="WowUIMobileApplication"/> implementing <see cref="IWowUIBuilder"/> and <see cref="IHostApplicationBuilder"/>.
/// </summary>
public sealed class WowUIMobileApplicationBuilder : IWowUIBuilder, IHostApplicationBuilder
{
    private readonly HostApplicationBuilder _inner;
    private bool _built;

    internal WowUIMobileApplicationBuilder(string[] args)
    {
        _inner = Host.CreateEmptyApplicationBuilder(new HostApplicationBuilderSettings { Args = args });
        if (args.Length > 0)
        {
            _inner.Configuration.AddCommandLine(args);
        }

        Services.AddSingleton(Mobile);
        if (WowUIMobileFeatureSwitches.IsDefaultGpuSupported)
        {
            Services.TryAddSingleton<IWowUIRenderBackendFactory>(GpuRenderBackendFactory.Instance);
            MobilePlatformHost.DefaultRenderBackendFactory ??= GpuRenderBackendFactory.Instance;
        }
        Services.AddSingleton<WowUIMobileServices>();
        Services.AddSingleton<IWowUIMobileServices>(static sp => sp.GetRequiredService<WowUIMobileServices>());
        Services.AddTransient(static sp => sp.GetRequiredService<IWowUIMobileServices>().Context);
        Services.AddTransient(static sp => sp.GetRequiredService<IWowUIMobileServices>().Platform);
        Services.AddTransient(static sp => sp.GetRequiredService<IWowUIMobileServices>().TouchRouter);
        Services.AddTransient(static sp => sp.GetRequiredService<IWowUIMobileServices>().Clipboard);
        Services.AddTransient(static sp => sp.GetRequiredService<IWowUIMobileServices>().Dispatcher);
        Services.AddTransient(static sp => sp.GetRequiredService<IWowUIMobileServices>().Notifications);
        Services.AddTransient(static sp => sp.GetRequiredService<IWowUIMobileServices>().Permissions);
        Services.AddTransient(static sp => sp.GetRequiredService<IWowUIMobileServices>().DeviceFeatures);
        Services.AddTransient(static sp => sp.GetRequiredService<IWowUIMobileServices>().Haptics);
        Services.AddTransient(static sp => sp.GetRequiredService<IWowUIMobileServices>().FileDialogs);
        Services.AddTransient(static sp => sp.GetRequiredService<IWowUIMobileServices>().Share);
    }

    /// <summary>Mobile platform host and viewport options.</summary>
    public WowUIMobileOptions Mobile { get; } = new();

    public IServiceCollection Services => _inner.Services;
    public IConfigurationManager Configuration => _inner.Configuration;
    public IHostEnvironment Environment => _inner.Environment;
    public ILoggingBuilder Logging => _inner.Logging;
    public IMetricsBuilder Metrics => _inner.Metrics;
    public IDictionary<object, object> Properties => ((IHostApplicationBuilder)_inner).Properties;

    /// <summary>Configures <see cref="Mobile"/> fluently.</summary>
    public WowUIMobileApplicationBuilder ConfigureMobile(Action<WowUIMobileOptions> configure)
    {
        ArgumentNullException.ThrowIfNull(configure);
        configure(Mobile);
        return this;
    }

    public void ConfigureContainer<TContainerBuilder>(
        IServiceProviderFactory<TContainerBuilder> factory,
        Action<TContainerBuilder>? configure = null)
        where TContainerBuilder : notnull
        => _inner.ConfigureContainer(factory, configure);

    /// <summary>Builds the mobile application.</summary>
    public WowUIMobileApplication Build()
    {
        if (_built) throw new InvalidOperationException("Build() can only be called once.");
        _built = true;
        return new WowUIMobileApplication(_inner.Build(), Mobile);
    }
}
