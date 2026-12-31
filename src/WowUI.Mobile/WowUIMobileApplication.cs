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
    /// <summary>Default persistent L2 image disk cache byte budget on mobile platforms (128 MiB).</summary>
    public const long DefaultImageDiskCacheMaxBytes = ImageDiskCache.DefaultMaxBytes;

    /// <summary>Default application cache subdirectory name for persistent mobile image caching.</summary>
    public const string DefaultImageDiskCacheFolderName = "wowui-image-cache";

    private readonly IHost _host;
    private readonly WowUIMobileServices _mobileServices;
    private ImageDiskCache? _imageDiskCache;
    private bool _disposed;

    internal WowUIMobileApplication(IHost host, WowUIMobileOptions options, ImageDiskCache? imageDiskCache = null)
    {
        _host = host;
        Options = options;
        _imageDiskCache = imageDiskCache ?? EnsureDefaultImageDiskCache();
        _mobileServices = (WowUIMobileServices)host.Services.GetRequiredService<IWowUIMobileServices>();
    }

    /// <summary>Returns the canonical default mobile L2 image disk cache directory (<c>Path.Combine(Path.GetTempPath(), "wowui-image-cache")</c>).</summary>
    public static string GetDefaultImageDiskCacheDirectory()
        => Path.Combine(Path.GetTempPath(), DefaultImageDiskCacheFolderName);

    /// <summary>
    /// Explicitly configures and publishes <see cref="AsyncImageLoader.DefaultDiskCache"/> for mobile sessions
    /// (defaults to <see cref="GetDefaultImageDiskCacheDirectory"/> with a 128 MiB LRU budget).
    /// </summary>
    public static ImageDiskCache ConfigureImageDiskCache(
        string? directoryPath = null,
        long maxBytes = DefaultImageDiskCacheMaxBytes)
    {
        var effectivePath = string.IsNullOrWhiteSpace(directoryPath)
            ? GetDefaultImageDiskCacheDirectory()
            : directoryPath;
        return AsyncImageLoader.ConfigureDefaultDiskCache(effectivePath, maxBytes);
    }

    /// <summary>
    /// Ensures <see cref="AsyncImageLoader.DefaultDiskCache"/> is enabled automatically on real mobile runtimes
    /// (<see cref="OperatingSystem.IsAndroid"/> or <see cref="OperatingSystem.IsIOS"/>) when not yet configured,
    /// while leaving desktop headless test hosts untouched unless <paramref name="forceEnable"/> is <see langword="true"/>.
    /// </summary>
    public static ImageDiskCache? EnsureDefaultImageDiskCache(bool forceEnable = false)
    {
        var existing = AsyncImageLoader.DefaultDiskCache;
        if (existing is not null)
        {
            return existing;
        }

        if (forceEnable || OperatingSystem.IsAndroid() || OperatingSystem.IsIOS())
        {
            return ConfigureImageDiskCache();
        }

        return null;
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

    /// <summary>
    /// Active application-scoped L2 <see cref="ImageDiskCache"/> attached to sessions created by this application,
    /// or <see cref="AsyncImageLoader.DefaultDiskCache"/> when configured globally.
    /// </summary>
    public ImageDiskCache? ImageDiskCache => _imageDiskCache ?? AsyncImageLoader.DefaultDiskCache;

    /// <summary>
    /// Explicitly enables or replaces an application-scoped L2 <see cref="ImageDiskCache"/> for sessions created by
    /// this <see cref="WowUIMobileApplication"/> without mutating global <see cref="AsyncImageLoader.DefaultDiskCache"/>.
    /// </summary>
    public ImageDiskCache EnableImageDiskCache(
        string? directoryPath = null,
        long maxBytes = DefaultImageDiskCacheMaxBytes)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        var effectivePath = string.IsNullOrWhiteSpace(directoryPath)
            ? GetDefaultImageDiskCacheDirectory()
            : directoryPath;
        var cache = new ImageDiskCache(effectivePath, maxBytes);
        _imageDiskCache = cache;
        return cache;
    }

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
        var effectiveDiskCache = _imageDiskCache ?? EnsureDefaultImageDiskCache();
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
            if (effectiveDiskCache is not null)
            {
                session.Pipeline.ImageLoader.DiskCache = effectiveDiskCache;
            }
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
            && Options.ShareService is null
            && Options.SensorService is null
            && Options.BiometricService is null
            && Options.LocationService is null
            && Options.CameraPreviewService is null
            && Options.LiveActivityService is null
            && Options.TimeProvider is null)
        {
            return new MobilePlatformHost(Options.Platform, Options.InitialSafeArea, Options.PermissionService);
        }

        if (Options.Platform == TargetPlatformKind.IOS)
        {
            var iosHost = new IosSurfaceHost(new IosSurfaceHostOptions
            {
                InitialSafeArea = Options.InitialSafeArea ?? IosSafeAreaObserver.DynamicIslandPortrait,
                TimeProvider = Options.TimeProvider,
                PermissionService = Options.PermissionService,
                DeviceService = Options.DeviceService,
                HapticsService = Options.HapticsService,
                FileDialogService = Options.FileDialogService,
                ShareService = Options.ShareService,
                SensorService = Options.SensorService,
                BiometricService = Options.BiometricService,
                LocationService = Options.LocationService,
                CameraPreviewService = Options.CameraPreviewService,
                LiveActivityService = Options.LiveActivityService
            });
            return new MobilePlatformHost(iosHost);
        }

        if (Options.Platform == TargetPlatformKind.Android)
        {
            var androidHost = new AndroidSurfaceHost(new AndroidSurfaceHostOptions
            {
                InitialSafeArea = Options.InitialSafeArea ?? new SafeAreaInsets(Top: 28f, Right: 0f, Bottom: 24f, Left: 0f),
                TimeProvider = Options.TimeProvider,
                PermissionService = Options.PermissionService,
                DeviceService = Options.DeviceService,
                HapticsService = Options.HapticsService,
                FileDialogService = Options.FileDialogService,
                ShareService = Options.ShareService,
                SensorService = Options.SensorService,
                BiometricService = Options.BiometricService,
                LocationService = Options.LocationService,
                CameraPreviewService = Options.CameraPreviewService,
                LiveActivityService = Options.LiveActivityService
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
    private ImageDiskCache? _imageDiskCache;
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
        Services.AddTransient(static sp => sp.GetRequiredService<IWowUIMobileServices>().Sensors);
        Services.AddTransient(static sp => sp.GetRequiredService<IWowUIMobileServices>().Biometrics);
        Services.AddTransient(static sp => sp.GetRequiredService<IWowUIMobileServices>().Location);
        Services.AddTransient(static sp => sp.GetRequiredService<IWowUIMobileServices>().CameraPreview);
        Services.AddTransient(static sp => sp.GetRequiredService<IWowUIMobileServices>().LiveActivities);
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

    /// <summary>
    /// Explicitly enables an application-scoped persistent L2 <see cref="ImageDiskCache"/> for sessions created by
    /// this mobile application without mutating global <see cref="AsyncImageLoader.DefaultDiskCache"/>.
    /// </summary>
    public WowUIMobileApplicationBuilder UseImageDiskCache(
        string? directoryPath = null,
        long maxBytes = WowUIMobileApplication.DefaultImageDiskCacheMaxBytes)
    {
        var effectivePath = string.IsNullOrWhiteSpace(directoryPath)
            ? WowUIMobileApplication.GetDefaultImageDiskCacheDirectory()
            : directoryPath;
        return UseImageDiskCache(new ImageDiskCache(effectivePath, maxBytes));
    }

    /// <summary>Attaches a pre-configured <see cref="ImageDiskCache"/> instance to this mobile application.</summary>
    public WowUIMobileApplicationBuilder UseImageDiskCache(ImageDiskCache diskCache)
    {
        ArgumentNullException.ThrowIfNull(diskCache);
        _imageDiskCache = diskCache;
        Services.Replace(ServiceDescriptor.Singleton(diskCache));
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
        return new WowUIMobileApplication(_inner.Build(), Mobile, _imageDiskCache);
    }
}
