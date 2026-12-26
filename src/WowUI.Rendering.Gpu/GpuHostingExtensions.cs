using WowUI.Core;
using WowUI.Hosting;
using WowUI.Rendering.Abstractions;

namespace WowUI.Rendering.Gpu;

/// <summary>
/// Configuration options for <see cref="GpuRenderBackend"/> registered via <see cref="GpuHostingExtensions.UseGpuRenderer{TBuilder}"/>.
/// </summary>
public sealed class GpuRenderBackendOptions
{
    /// <summary>Renderer threading model (<see cref="RenderExecutionMode.DualThreadPipelined"/> by default).</summary>
    public RenderExecutionMode ExecutionMode { get; set; } = RenderExecutionMode.DualThreadPipelined;

    /// <summary>Maximum byte budget for the GPU texture LRU cache (default <c>32 MiB</c>; <c>0</c> disables caching).</summary>
    public long MaxTextureCacheBytes { get; set; } = GpuTextureCache.DefaultMaxBytes;

    /// <summary>When <see langword="true"/> (default), automatically trims transient GPU/layer/typography caches while minimized (<c>0x0</c>).</summary>
    public bool TrimCachesOnMinimize { get; set; } = true;

    /// <summary>Optional font registration and fallback chain configuration.</summary>
    public FontRegistryOptions? Fonts { get; set; }

    /// <summary>When <see langword="true"/>, prefers uncapped swapchain presentation over display VSync.</summary>
    public bool PreferUncappedPresentMode { get; set; }
}

/// <summary>
/// Pluggable rendering engine factory creating <see cref="GpuRenderBackend"/> instances
/// (<c>1x</c> analytical SDF GPU engine: Direct3D 11 + DirectWrite on Windows, Metal + CoreText on macOS/iOS,
/// Vulkan 1x / GLES + TrueType on Linux/Android).
/// </summary>
public sealed class GpuRenderBackendFactory : IWowUIRenderBackendFactory
{
    private readonly GpuRenderBackendOptions? _configuredOptions;

    /// <summary>Shared default stateless factory instance.</summary>
    public static GpuRenderBackendFactory Instance { get; } = new();

    /// <summary>Creates a default <see cref="GpuRenderBackendFactory"/> honoring incoming host creation options.</summary>
    public GpuRenderBackendFactory()
    {
    }

    /// <summary>Creates a <see cref="GpuRenderBackendFactory"/> applying explicit <paramref name="options"/> configured on the host builder.</summary>
    public GpuRenderBackendFactory(GpuRenderBackendOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        _configuredOptions = new GpuRenderBackendOptions
        {
            ExecutionMode = options.ExecutionMode,
            MaxTextureCacheBytes = Math.Max(0L, options.MaxTextureCacheBytes),
            TrimCachesOnMinimize = options.TrimCachesOnMinimize,
            Fonts = options.Fonts,
            PreferUncappedPresentMode = options.PreferUncappedPresentMode
        };
    }

    /// <inheritdoc />
    public string EngineName => "WowUI.Gpu";

    /// <inheritdoc />
    public IRenderBackend CreateBackend(in NativeRenderSurface surface, in RenderBackendCreationOptions options)
    {
        RenderBackendCreationOptions effective;
        if (_configuredOptions is not null)
        {
            effective = new RenderBackendCreationOptions(
                ExecutionMode: _configuredOptions.ExecutionMode,
                Fonts: _configuredOptions.Fonts ?? options.Fonts,
                MaxTextureCacheBytes: _configuredOptions.MaxTextureCacheBytes,
                TrimCachesOnMinimize: _configuredOptions.TrimCachesOnMinimize,
                PreferUncappedPresentMode: _configuredOptions.PreferUncappedPresentMode || options.PreferUncappedPresentMode,
                EnableValidation: options.EnableValidation);
        }
        else
        {
            // Keep WowUI.Gpu's compact 32 MiB default texture budget unless the caller explicitly chose a lower/custom budget.
            var resolvedMaxBytes = options.MaxTextureCacheBytes < 0L
                ? GpuTextureCache.DefaultMaxBytes
                : options.MaxTextureCacheBytes;
            effective = options with { MaxTextureCacheBytes = resolvedMaxBytes };
        }

        return new GpuRenderBackend(in surface, in effective);
    }

    /// <inheritdoc />
    public void AttachSurface(IRenderBackend backend, in NativeRenderSurface surface)
    {
        ArgumentNullException.ThrowIfNull(backend);
        if (backend is not GpuRenderBackend gpuBackend)
        {
            throw new ArgumentException($"Expected a {nameof(GpuRenderBackend)} instance, got '{backend.GetType().Name}'.", nameof(backend));
        }

        gpuBackend.AttachSurface(in surface);
    }
}

/// <summary>
/// <see cref="IWowUIBuilder"/> extension methods for selecting the lightweight <c>WowUI.Rendering.Gpu</c> engine.
/// </summary>
public static class GpuHostingExtensions
{
    /// <summary>
    /// Configures the application to render using <see cref="GpuRenderBackend"/> (<c>WowUI.Gpu</c> <c>1x</c> analytical SDF engine).
    /// </summary>
    public static TBuilder UseGpuRenderer<TBuilder>(
        this TBuilder builder,
        Action<GpuRenderBackendOptions>? configure = null)
        where TBuilder : IWowUIBuilder
    {
        ArgumentNullException.ThrowIfNull(builder);

        if (configure is null)
        {
            return builder.UseRenderBackend(GpuRenderBackendFactory.Instance);
        }

        var options = new GpuRenderBackendOptions();
        configure(options);
        return builder.UseRenderBackend(new GpuRenderBackendFactory(options));
    }
}
