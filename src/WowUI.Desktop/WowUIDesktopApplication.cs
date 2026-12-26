using System.Diagnostics;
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
using WowUI.Platform.Desktop;
using WowUI.Reactive;
using WowUI.Rendering.Abstractions;
using WowUI.Rendering.Gpu;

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
    private readonly WowUIDesktopWindowManager _windowManager;
    private readonly HashSet<Type>? _singletonComponentTypes;
    private bool _disposed;

    internal WowUIDesktopApplication(IHost host, WowUIDesktopOptions options, HashSet<Type>? singletonComponentTypes = null)
    {
        _host = host;
        Options = options;
        _singletonComponentTypes = singletonComponentTypes;
        _desktopServices = (WowUIDesktopServices)host.Services.GetRequiredService<IWowUIDesktopServices>();
        _windowManager = host.Services.GetRequiredService<WowUIDesktopWindowManager>();
        _windowManager.AttachApplication(this);
    }

    internal bool IsSingletonComponentType(Type componentType)
        => _singletonComponentTypes is not null && _singletonComponentTypes.Contains(componentType);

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

    /// <summary>Multi-window manager for opening independent and modal secondary windows.</summary>
    public IWowUIWindowManager Windows => _windowManager;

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
        => CreateSessionCore((session, services) =>
        {
            if (WowUIDesktopFeatureSwitches.IsHotReloadSupported && session.TryMountHotReloadRoot<TRoot>(services, IsSingletonComponentType(typeof(TRoot))))
            {
                return;
            }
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
        var deferShow = !Options.Headless && (Options.DeferShow || mount is not null);
        var platform = CreatePlatform(Options, ownerHwnd: 0, isModal: false, out var window, deferShow: deferShow);
        var windowCreated = Stopwatch.GetTimestamp();
        IRenderBackend? backend = null;
        WowUIDesktopSession? session = null;
        try
        {
            Options.ConfigureNativeWindow?.Invoke(window);
            backend = Options.Headless
                ? new HeadlessRenderBackend()
                : platform.CreateRenderBackend(
                    _host.Services.GetRequiredService<IWowUIRenderBackendFactory>(),
                    new RenderBackendCreationOptions(
                        ExecutionMode: Options.ExecutionMode,
                        Fonts: Options.Fonts,
                        MaxTextureCacheBytes: Options.MaxTextureCacheBytes,
                        TrimCachesOnMinimize: Options.TrimMemoryOnMinimize,
                        PreferUncappedPresentMode: Options.TargetFps != WowUIDesktopOptions.VSyncFps));
            var backendCreated = Stopwatch.GetTimestamp();
            session = new WowUIDesktopSession(
                window,
                backend,
                platform,
                _host.Services,
                Options,
                _host.Services.GetServices<IWowUIDesignSystem>(),
                logger,
                dedicatedScheduler: null,
                installSyncContext: true,
                owner: null,
                isModal: false,
                windowManager: _windowManager);
            session.StartupTimestamps = new WowUIDesktopStartupTimestamps(windowCreateStart, windowCreated, backendCreated);
            _desktopServices.Attach(session);
            _windowManager.RegisterMainWindow(session);
            mount?.Invoke(session, _host.Services);
            if (deferShow && mount is not null)
            {
                // Mirror CreateSecondarySessionCore: warm layout/shaders/text before reveal so Borderless + DComp
                // never flashes a transparent blank frame on cold start.
                _ = session.RenderFrame(0.0);
                session.Backend.Flush();
                window.Show();
                _windowManager.ActivateNewlyOpenedWindow(session, activateOnShow: true);
                session.Pipeline.RequestFrame();
                _ = session.RenderFrame(0.0);
                session.Backend.Flush();
                session.Pipeline.RequestFrame();
            }
            else if (deferShow)
            {
                session.MarkDeferredRevealPending();
            }
            else
            {
                _windowManager.ActivateNewlyOpenedWindow(session, activateOnShow: true);
            }

            var ownedBackend = backend;
            var ownedSession = session;
            session.Disposed = () =>
            {
                _windowManager.UnregisterWindow(ownedSession);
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
                _windowManager.UnregisterWindow(session);
                _desktopServices.Detach(session);
                session.Dispose();
            }
            backend?.Dispose();
            platform.Dispose();
            throw;
        }
    }

    internal WowUIDesktopSession CreateSecondarySessionCore(
        Action<WowUIDesktopSession, IServiceProvider>? mount,
        WowUIWindowOpenOptions? openOptions)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        var owner = openOptions?.Owner;
        if (owner is { IsClosed: true })
        {
            throw new InvalidOperationException("Cannot open a child window owned by a closed window.");
        }

        var isModal = openOptions?.IsModal == true && owner is not null;
        var secOptions = Options.Clone();
        secOptions.AutoExitAfterFrames = 0;
        secOptions.ScreenshotPath = null;
        if (openOptions is not null)
        {
            if (openOptions.Title is not null) secOptions.Title = openOptions.Title;
            if (openOptions.Width is { } w) secOptions.Width = w;
            if (openOptions.Height is { } h) secOptions.Height = h;
            if (openOptions.MinWidth is { } minW) secOptions.MinWidth = minW;
            if (openOptions.MinHeight is { } minH) secOptions.MinHeight = minH;
            if (openOptions.CenterOnScreen is { } center) secOptions.CenterOnScreen = center;
            if (openOptions.ChromeMode is { } chrome) secOptions.ChromeMode = chrome;
            if (openOptions.Opacity is { } opacity) secOptions.Opacity = opacity;
            if (openOptions.Headless is { } headless) secOptions.Headless = headless;
            if (openOptions.FileDialogs is not null) secOptions.FileDialogs = openOptions.FileDialogs;
            openOptions.ConfigureOptions?.Invoke(secOptions);
        }

        var logger = _host.Services.GetService<ILoggerFactory>()?.CreateLogger("WowUI.Desktop");
        var windowCreateStart = Stopwatch.GetTimestamp();
        var ownerHwnd = owner?.Window.NativeWindowHandle ?? 0;
        var deferShow = !secOptions.Headless && mount is not null;
        var activateOnShow = openOptions?.ActivateOnShow ?? true;
        if (activateOnShow || isModal)
        {
            // Release any active pointer capture/drag on the previously active or owner window before creating/showing
            // the new window so stale mouse capture never blocks the newly opened window from gaining focus.
            if (_windowManager.ActiveWindow is { IsClosed: false } prevActive)
            {
                prevActive.Input.CancelActiveInteraction();
            }
            if (owner is { IsClosed: false } && !ReferenceEquals(owner, _windowManager.ActiveWindow))
            {
                owner.Input.CancelActiveInteraction();
            }
        }
        var platform = CreatePlatform(secOptions, ownerHwnd, isModal, out var window, deferShow, activateOnShow);
        var windowCreated = Stopwatch.GetTimestamp();
        IRenderBackend? backend = null;
        WowUIDesktopSession? session = null;
        var dedicatedScheduler = new ReactiveScheduler();
        Action wakeMain = () => _windowManager.MainWindow?.Window.PostWakeUp();
        dedicatedScheduler.FrameWorkEnqueued += wakeMain;
        try
        {
            secOptions.ConfigureNativeWindow?.Invoke(window);
            backend = secOptions.Headless
                ? new HeadlessRenderBackend()
                : platform.CreateRenderBackend(
                    _host.Services.GetRequiredService<IWowUIRenderBackendFactory>(),
                    new RenderBackendCreationOptions(
                        ExecutionMode: secOptions.ExecutionMode,
                        Fonts: secOptions.Fonts,
                        MaxTextureCacheBytes: secOptions.MaxTextureCacheBytes,
                        TrimCachesOnMinimize: secOptions.TrimMemoryOnMinimize,
                        PreferUncappedPresentMode: secOptions.TargetFps != WowUIDesktopOptions.VSyncFps));
            var backendCreated = Stopwatch.GetTimestamp();
            session = new WowUIDesktopSession(
                window,
                backend,
                platform,
                _host.Services,
                secOptions,
                _host.Services.GetServices<IWowUIDesignSystem>(),
                logger,
                dedicatedScheduler: dedicatedScheduler,
                installSyncContext: false,
                owner: owner,
                isModal: isModal,
                windowManager: _windowManager);
            session.StartupTimestamps = new WowUIDesktopStartupTimestamps(windowCreateStart, windowCreated, backendCreated);

            _windowManager.RegisterSecondaryWindow(session);
            if (mount is not null)
            {
                using var _ = session.EnterSchedulerScope();
                mount(session, _host.Services);
            }

            if (deferShow)
            {
                // Warm layout, shaders, and text shaping before reveal, reveal the window, synchronously present
                // once to bind the newly visible swapchain to DWM, and queue one post-pump frame so DWM flips
                // the final pixels even for 100%-static dialogs.
                _ = session.RenderFrame(0.0);
                session.Backend.Flush();
                window.Show();
                _windowManager.ActivateNewlyOpenedWindow(session, activateOnShow);
                session.Pipeline.RequestFrame();
                _ = session.RenderFrame(0.0);
                session.Backend.Flush();
                session.Pipeline.RequestFrame();
                wakeMain();
            }
            else
            {
                _windowManager.ActivateNewlyOpenedWindow(session, activateOnShow);
            }

            var ownedBackend = backend;
            var ownedSession = session;
            session.Disposed = () =>
            {
                dedicatedScheduler.FrameWorkEnqueued -= wakeMain;
                _windowManager.UnregisterWindow(ownedSession);
                ownedBackend.Dispose();
                platform.Dispose();
            };
            return session;
        }
        catch
        {
            dedicatedScheduler.FrameWorkEnqueued -= wakeMain;
            if (session is not null)
            {
                _windowManager.UnregisterWindow(session);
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
        _windowManager.DisposeAllSecondaryWindows();
        _host.Dispose();
    }

    private static DesktopPlatformHost CreatePlatform(
        WowUIDesktopOptions options,
        nint ownerHwnd,
        bool isModal,
        out INativeDesktopWindow window,
        bool deferShow = false,
        bool activateOnShow = true)
    {
        var createOptions = options.ToWindowCreateOptions(ownerHwnd, isModal, deferShow, activateOnShow);
        if (options.Headless)
        {
            window = new HeadlessDesktopWindow(options.Width, options.Height, options: createOptions);
            window.SetTitle(options.Title);
            return DesktopPlatformHost.FromWindow(window, fileDialogs: options.FileDialogs);
        }

        var platform = DesktopPlatformHost.CreateNativeWindow(
            options.Title,
            options.Width,
            options.Height,
            options.EnableDirectComposition,
            createOptions);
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
        if (WowUIDesktopFeatureSwitches.IsDefaultGpuSupported)
        {
            Services.TryAddSingleton<IWowUIRenderBackendFactory>(GpuRenderBackendFactory.Instance);
            DesktopPlatformHost.DefaultRenderBackendFactory ??= GpuRenderBackendFactory.Instance;
        }
        Services.AddSingleton<WowUIDesktopWindowManager>();
        Services.AddSingleton<IWowUIWindowManager>(static sp => sp.GetRequiredService<WowUIDesktopWindowManager>());
        Services.AddSingleton<WowUIDesktopServices>();
        Services.AddSingleton<IWowUIDesktopServices>(static sp => sp.GetRequiredService<WowUIDesktopServices>());
        Services.AddTransient(static sp => sp.GetRequiredService<IWowUIDesktopServices>().Context);
        Services.AddTransient(static sp => sp.GetRequiredService<IWowUIDesktopServices>().Clipboard);
        Services.AddTransient(static sp => sp.GetRequiredService<IWowUIDesktopServices>().FileDialogs);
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

        HashSet<Type>? singletonTypes = null;
        if (WowUIDesktopFeatureSwitches.IsHotReloadSupported)
        {
            for (var i = 0; i < _inner.Services.Count; i++)
            {
                var desc = _inner.Services[i];
                if (desc.Lifetime == ServiceLifetime.Singleton && typeof(WowComponent).IsAssignableFrom(desc.ServiceType))
                {
                    singletonTypes ??= [];
                    singletonTypes.Add(desc.ServiceType);
                }
            }
        }
        return new WowUIDesktopApplication(_inner.Build(), Window, singletonTypes);
    }
}
