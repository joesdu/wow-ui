using WowUI.Hosting;
using WowUI.Platform.Browser;
using WowUI.Rendering.Abstractions;

namespace WowUI.Rendering.Web;

/// <summary>
/// Pluggable rendering engine factory creating <see cref="SkiaWasmRenderBackend"/> instances for browser
/// applications explicitly opting into Skwasm / SkiaSharp via <see cref="SkiaWasmHostingExtensions.UseSkiaWasm{TBuilder}"/>.
/// </summary>
public sealed class SkiaWasmRenderBackendFactory : IWowUIRenderBackendFactory
{
    private readonly long _maxTextureCacheBytes;
    private readonly FontRegistryOptions? _configuredFonts;

    /// <summary>Shared default stateless factory instance.</summary>
    public static SkiaWasmRenderBackendFactory Instance { get; } = new();

    /// <summary>Creates a default <see cref="SkiaWasmRenderBackendFactory"/> honoring incoming host creation options.</summary>
    public SkiaWasmRenderBackendFactory()
    {
        _maxTextureCacheBytes = -1L;
    }

    /// <summary>Creates a <see cref="SkiaWasmRenderBackendFactory"/> with explicit font and texture cache options.</summary>
    public SkiaWasmRenderBackendFactory(FontRegistryOptions? fonts = null, long maxTextureCacheBytes = SkiaTextureCache.DefaultMaxBytes)
    {
        _configuredFonts = fonts;
        _maxTextureCacheBytes = Math.Max(0L, maxTextureCacheBytes);
    }

    /// <inheritdoc />
    public string EngineName => "SkiaWasm";

    /// <inheritdoc />
    public IRenderBackend CreateBackend(in NativeRenderSurface surface, in RenderBackendCreationOptions options)
    {
        var effectiveMaxBytes = _maxTextureCacheBytes >= 0L
            ? _maxTextureCacheBytes
            : (options.MaxTextureCacheBytes < 0L ? SkiaTextureCache.DefaultMaxBytes : options.MaxTextureCacheBytes);

        var backend = new SkiaWasmRenderBackend(
            fontOptions: _configuredFonts ?? options.Fonts,
            maxTextureCacheBytes: effectiveMaxBytes);

        var physW = Math.Max(0, surface.PhysicalWidth);
        var physH = Math.Max(0, surface.PhysicalHeight);
        var scale = surface.ScaleFactor > 0f ? surface.ScaleFactor : 1f;

        if (surface.WebGl2Bridge is IBrowserJsHost jsHost)
        {
            if (physW > 0 && physH > 0 && jsHost.SupportsWebGl2 && jsHost.HasNativeSkiaGlContext)
            {
                _ = backend.TryAttachWebGl2Surface(physW, physH, scale);
            }

            if (physW > 0 && physH > 0)
            {
                backend.OnSurfaceChanged(physW, physH, scale);
            }

            void HandleFramePresented(int presentedW, int presentedH, float presentedScale)
            {
                _ = presentedScale;
                if (backend.IsDisposed)
                {
                    return;
                }

                if (backend.IsWebGl2Active)
                {
                    jsHost.PresentWebGl2Frame(presentedW, presentedH);
                }
                else
                {
                    var pixels = backend.PixelBufferRgba;
                    if (!pixels.IsEmpty)
                    {
                        jsHost.PresentRgbaPixels(pixels, presentedW, presentedH);
                    }
                }
            }

            backend.FramePresented += HandleFramePresented;
            backend.Disposing += () => backend.FramePresented -= HandleFramePresented;
        }
        else if (physW > 0 && physH > 0)
        {
            backend.OnSurfaceChanged(physW, physH, scale);
        }

        return backend;
    }
}

/// <summary>
/// <see cref="IWowUIBuilder"/> and browser session extensions for opting into the <c>WowUI.Rendering.Web</c>
/// Skwasm / SkiaSharp rendering engine.
/// </summary>
public static class SkiaWasmHostingExtensions
{
    /// <summary>
    /// Configures the application to render using <see cref="SkiaWasmRenderBackend"/> (Skwasm / SkiaSharp)
    /// instead of the default <c>WowUI.Rendering.Gpu</c> WebGL 2.0 analytical SDF backend.
    /// </summary>
    public static TBuilder UseSkiaWasm<TBuilder>(
        this TBuilder builder,
        FontRegistryOptions? fonts = null,
        long maxTextureCacheBytes = -1L)
        where TBuilder : IWowUIBuilder
    {
        ArgumentNullException.ThrowIfNull(builder);
        var factory = fonts is null && maxTextureCacheBytes < 0L
            ? SkiaWasmRenderBackendFactory.Instance
            : new SkiaWasmRenderBackendFactory(
                fonts,
                maxTextureCacheBytes < 0L ? SkiaTextureCache.DefaultMaxBytes : maxTextureCacheBytes);

        BrowserPlatformHost.DefaultRenderBackendFactory = factory;
        return builder.UseRenderBackend(factory);
    }

    /// <summary>
    /// Returns the active <see cref="SkiaWasmRenderBackend"/> attached to <paramref name="session"/>,
    /// throwing a descriptive <see cref="InvalidOperationException"/> if the session was not configured with <see cref="UseSkiaWasm{TBuilder}"/>.
    /// </summary>
    public static SkiaWasmRenderBackend GetSkiaBackend(this IBrowserRenderSession session)
    {
        ArgumentNullException.ThrowIfNull(session);
        if (session.Backend is SkiaWasmRenderBackend skiaBackend)
        {
            return skiaBackend;
        }

        throw new InvalidOperationException(
            $"Active browser session backend is '{session.Backend.GetType().Name}' ('{session.Backend.BackendName}'), not '{nameof(SkiaWasmRenderBackend)}'. Call builder.UseSkiaWasm() when constructing the browser application to use Skwasm / SkiaSharp.");
    }

    /// <summary>
    /// Returns the active <see cref="SkiaWasmRenderBackend"/> attached to <paramref name="host"/>,
    /// throwing a descriptive <see cref="InvalidOperationException"/> if the host is not running <see cref="SkiaWasmRenderBackend"/>.
    /// </summary>
    public static SkiaWasmRenderBackend GetSkiaBackend(this BrowserPlatformHost host)
    {
        ArgumentNullException.ThrowIfNull(host);
        if (host.ActiveBackend is SkiaWasmRenderBackend skiaBackend)
        {
            return skiaBackend;
        }

        var current = host.ActiveBackend is null
            ? "null"
            : $"{host.ActiveBackend.GetType().Name} ('{host.ActiveBackend.BackendName}')";
        throw new InvalidOperationException(
            $"Active BrowserPlatformHost backend is {current}, not '{nameof(SkiaWasmRenderBackend)}'. Pass SkiaWasmRenderBackendFactory.Instance to CreateRenderBackend(...) or call builder.UseSkiaWasm().");
    }

    /// <summary>
    /// Binds <paramref name="loader"/> directly to a standalone <see cref="SkiaFontManager"/> instance.
    /// </summary>
    public static void AttachFontManager(this BrowserFontLoader loader, SkiaFontManager fontManager)
    {
        ArgumentNullException.ThrowIfNull(loader);
        ArgumentNullException.ThrowIfNull(fontManager);
        loader.AttachFontRegistrar(fontManager.RegisterFontBytes);
    }
}
