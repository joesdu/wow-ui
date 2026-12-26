using WowUI.Core;
using WowUI.Hosting;
using WowUI.Rendering.Abstractions;

namespace WowUI.Rendering.Impeller;

/// <summary>
/// Configuration options applied when registering Flutter Impeller (<c>Avalonia.NImpeller</c>)
/// via <see cref="ImpellerHostingExtensions.UseImpeller{TBuilder}(TBuilder, Action{ImpellerRenderBackendOptions})"/>.
/// Unset nullable properties defer to the host's <see cref="RenderBackendCreationOptions"/>.
/// </summary>
public sealed class ImpellerRenderBackendOptions
{
    /// <summary>Preferred native graphics API (<see cref="ImpellerGraphicsApi.Auto"/> selects Metal on Apple platforms and Vulkan elsewhere).</summary>
    public ImpellerGraphicsApi GraphicsApi { get; set; } = ImpellerGraphicsApi.Auto;

    /// <summary>Optional execution mode override (<c>null</c> uses <see cref="RenderBackendCreationOptions.ExecutionMode"/>).</summary>
    public RenderExecutionMode? ExecutionMode { get; set; }

    /// <summary>Optional font registration override (<c>null</c> uses <see cref="RenderBackendCreationOptions.Fonts"/>).</summary>
    public FontRegistryOptions? Fonts { get; set; }

    /// <summary>Optional GPU texture LRU cache byte budget override (<c>null</c> uses <see cref="RenderBackendCreationOptions.MaxTextureCacheBytes"/> or 64 MiB default).</summary>
    public long? MaxTextureCacheBytes { get; set; }

    /// <summary>Optional override controlling automatic cache trimming on window minimize (<c>null</c> uses <see cref="RenderBackendCreationOptions.TrimCachesOnMinimize"/>).</summary>
    public bool? TrimCachesOnMinimize { get; set; }

    /// <summary>Optional override preferring uncapped swapchain presentation modes (<c>null</c> uses <see cref="RenderBackendCreationOptions.PreferUncappedPresentMode"/>).</summary>
    public bool? PreferUncappedPresentMode { get; set; }

    /// <summary>Optional override enabling native graphics API validation layers (<c>null</c> uses <see cref="RenderBackendCreationOptions.EnableValidation"/>).</summary>
    public bool? EnableValidation { get; set; }

    internal ImpellerRenderBackendOptions Clone() => new()
    {
        GraphicsApi = GraphicsApi,
        ExecutionMode = ExecutionMode,
        Fonts = Fonts,
        MaxTextureCacheBytes = MaxTextureCacheBytes,
        TrimCachesOnMinimize = TrimCachesOnMinimize,
        PreferUncappedPresentMode = PreferUncappedPresentMode,
        EnableValidation = EnableValidation
    };
}

/// <summary>
/// Pluggable <see cref="IWowUIRenderBackendFactory"/> instantiating and attaching <see cref="ImpellerRenderBackend"/>
/// across Win32 Vulkan, Linux/Android Vulkan (with automatic OpenGL ES fallback), macOS/iOS Metal, OpenGL ES, and headless surfaces.
/// </summary>
public sealed class ImpellerRenderBackendFactory : IWowUIRenderBackendFactory
{
    private readonly ImpellerRenderBackendOptions _options;
    private readonly IImpellerSurfaceTestRuntime? _testRuntime;

    /// <summary>Shared default factory instance with standard <see cref="ImpellerRenderBackendOptions"/>.</summary>
    public static ImpellerRenderBackendFactory Default { get; } = new();

    /// <summary>Creates a new Impeller render backend factory with optional configuration overrides.</summary>
    public ImpellerRenderBackendFactory(ImpellerRenderBackendOptions? options = null)
        : this(options, testRuntime: null)
    {
    }

    internal ImpellerRenderBackendFactory(
        ImpellerRenderBackendOptions? options,
        IImpellerSurfaceTestRuntime? testRuntime)
    {
        _options = options?.Clone() ?? new ImpellerRenderBackendOptions();
        _testRuntime = testRuntime;
    }

    /// <inheritdoc />
    public string EngineName => "NImpeller";

    /// <inheritdoc />
    public bool PreferNativeVulkan => true;

    /// <inheritdoc />
    public IRenderBackend CreateBackend(in NativeRenderSurface surface, in RenderBackendCreationOptions options)
    {
        var executionMode = _options.ExecutionMode ?? options.ExecutionMode;
        var fonts = _options.Fonts ?? options.Fonts;
        var maxTextureCacheBytes = _options.MaxTextureCacheBytes
            ?? (options.MaxTextureCacheBytes >= 0L ? options.MaxTextureCacheBytes : ImpellerTextureCache.DefaultMaxBytes);
        var trimCachesOnMinimize = _options.TrimCachesOnMinimize ?? options.TrimCachesOnMinimize;
        var preferUncappedPresentMode = _options.PreferUncappedPresentMode ?? options.PreferUncappedPresentMode;
        var enableValidation = _options.EnableValidation ?? options.EnableValidation;

        var backend = new ImpellerRenderBackend(
            _testRuntime,
            _options.GraphicsApi,
            executionMode,
            fonts,
            maxTextureCacheBytes)
        {
            TrimCachesOnMinimize = trimCachesOnMinimize
        };

        if (preferUncappedPresentMode)
        {
            backend.SetPreferUncappedPresentMode(true);
        }

        try
        {
            AttachSurfaceCore(backend, in surface, enableValidation);
            return backend;
        }
        catch
        {
            backend.Dispose();
            throw;
        }
    }

    /// <inheritdoc />
    public void AttachSurface(IRenderBackend backend, in NativeRenderSurface surface)
    {
        ArgumentNullException.ThrowIfNull(backend);
        if (backend is not ImpellerRenderBackend impeller)
        {
            throw new ArgumentException(
                $"Expected an {nameof(ImpellerRenderBackend)} instance, got '{backend.GetType().Name}'.",
                nameof(backend));
        }

        AttachSurfaceCore(impeller, in surface, _options.EnableValidation ?? false);
    }

    private static void AttachSurfaceCore(
        ImpellerRenderBackend impeller,
        in NativeRenderSurface surface,
        bool enableValidation)
    {
        var scale = surface.ScaleFactor > 0f ? surface.ScaleFactor : 1f;

        switch (surface.Kind)
        {
            case NativeRenderSurfaceKind.Headless:
                if (impeller.HasAttachedSurface)
                {
                    impeller.DetachSurfaceKeepContext();
                }
                break;

            case NativeRenderSurfaceKind.Win32:
            {
                var win32 = surface.Win32;
                var targetHwnd = win32.PresentationHwnd != 0 ? win32.PresentationHwnd : win32.Hwnd;
                if (targetHwnd == 0)
                {
                    throw new ArgumentException("NativeRenderSurface.Win32 must specify a non-zero PresentationHwnd or Hwnd.", nameof(surface));
                }

                var backingW = surface.BackingPhysicalWidth > 0 ? surface.BackingPhysicalWidth : 0;
                var backingH = surface.BackingPhysicalHeight > 0 ? surface.BackingPhysicalHeight : 0;
                impeller.AttachWin32VulkanWindow(
                    win32.HInstance,
                    targetHwnd,
                    surface.PhysicalWidth,
                    surface.PhysicalHeight,
                    scale,
                    enableValidation,
                    backingW,
                    backingH);
                break;
            }

            case NativeRenderSurfaceKind.Metal:
            {
                var metalSource = surface.MetalSource
                    ?? throw new ArgumentException("NativeRenderSurface.MetalSource cannot be null when Kind is Metal.", nameof(surface));

                if (impeller.IsContextAlive && impeller.ActiveSurfaceKind == ImpellerSurfaceKind.Metal)
                {
                    impeller.ReattachMetalDrawableSource(metalSource, surface.PhysicalWidth, surface.PhysicalHeight, scale);
                }
                else
                {
                    impeller.AttachMetalDrawableSource(metalSource, surface.PhysicalWidth, surface.PhysicalHeight, scale);
                }
                break;
            }

            case NativeRenderSurfaceKind.Vulkan:
            {
                // If an earlier attach fell back to OpenGL ES and preserved its GLES context across DetachSurfaceKeepContext,
                // reattach directly onto the GLES context when a fallback provider is available.
                if (impeller.IsContextAlive && impeller.ActiveSurfaceKind == ImpellerSurfaceKind.OpenGLES)
                {
                    var reattachGles = surface.OpenGlesProvider ?? surface.OpenGlesFallbackFactory?.Invoke();
                    if (reattachGles is not null)
                    {
                        impeller.ReattachOpenGlesFramebuffer(reattachGles, surface.PhysicalWidth, surface.PhysicalHeight, scale);
                        break;
                    }
                }

                var vulkanProvider = surface.VulkanProvider
                    ?? throw new ArgumentException("NativeRenderSurface.VulkanProvider cannot be null when Kind is Vulkan.", nameof(surface));

                try
                {
                    if (impeller.IsContextAlive
                        && (impeller.ActiveSurfaceKind == ImpellerSurfaceKind.Vulkan
                            || impeller.ActiveSurfaceKind == ImpellerSurfaceKind.Win32Vulkan))
                    {
                        impeller.ReattachVulkanSurface(vulkanProvider, surface.PhysicalWidth, surface.PhysicalHeight, scale);
                    }
                    else
                    {
                        impeller.AttachVulkanSurface(vulkanProvider, surface.PhysicalWidth, surface.PhysicalHeight, scale, enableValidation);
                    }
                }
                catch when (surface.OpenGlesFallbackFactory is not null)
                {
                    var fallbackGles = surface.OpenGlesFallbackFactory();
                    if (fallbackGles is null)
                    {
                        throw;
                    }

                    if (impeller.IsContextAlive && impeller.ActiveSurfaceKind == ImpellerSurfaceKind.OpenGLES)
                    {
                        impeller.ReattachOpenGlesFramebuffer(fallbackGles, surface.PhysicalWidth, surface.PhysicalHeight, scale);
                    }
                    else
                    {
                        impeller.AttachOpenGlesFramebuffer(fallbackGles, surface.PhysicalWidth, surface.PhysicalHeight, scale);
                    }
                }
                break;
            }

            case NativeRenderSurfaceKind.OpenGles:
            {
                var glesProvider = surface.OpenGlesProvider
                    ?? throw new ArgumentException("NativeRenderSurface.OpenGlesProvider cannot be null when Kind is OpenGles.", nameof(surface));

                if (impeller.IsContextAlive && impeller.ActiveSurfaceKind == ImpellerSurfaceKind.OpenGLES)
                {
                    impeller.ReattachOpenGlesFramebuffer(glesProvider, surface.PhysicalWidth, surface.PhysicalHeight, scale);
                }
                else
                {
                    impeller.AttachOpenGlesFramebuffer(glesProvider, surface.PhysicalWidth, surface.PhysicalHeight, scale);
                }
                break;
            }

            default:
                throw new ArgumentOutOfRangeException(nameof(surface), surface.Kind, $"Unsupported NativeRenderSurfaceKind '{surface.Kind}'.");
        }
    }
}

/// <summary>
/// Extension methods on <see cref="IWowUIBuilder"/> for selecting Flutter Impeller (<c>Avalonia.NImpeller</c>)
/// as the application's GPU rendering backend.
/// </summary>
public static class ImpellerHostingExtensions
{
    /// <summary>
    /// Configures the application to render windows and views using Flutter Impeller (<see cref="ImpellerRenderBackend"/>),
    /// replacing any previously registered <see cref="IWowUIRenderBackendFactory"/>.
    /// </summary>
    public static TBuilder UseImpeller<TBuilder>(
        this TBuilder builder,
        Action<ImpellerRenderBackendOptions>? configure = null)
        where TBuilder : IWowUIBuilder
    {
        ArgumentNullException.ThrowIfNull(builder);
        if (configure is null)
        {
            return builder.UseRenderBackend(ImpellerRenderBackendFactory.Default);
        }

        var options = new ImpellerRenderBackendOptions();
        configure(options);
        return builder.UseRenderBackend(new ImpellerRenderBackendFactory(options));
    }

    /// <summary>
    /// Configures the application to render windows and views using Flutter Impeller (<see cref="ImpellerRenderBackend"/>)
    /// with explicit <paramref name="options"/>.
    /// </summary>
    public static TBuilder UseImpeller<TBuilder>(
        this TBuilder builder,
        ImpellerRenderBackendOptions options)
        where TBuilder : IWowUIBuilder
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentNullException.ThrowIfNull(options);
        return builder.UseRenderBackend(new ImpellerRenderBackendFactory(options));
    }
}
