using System.Diagnostics.CodeAnalysis;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using WowUI.Rendering.Abstractions;

namespace WowUI.Hosting;

/// <summary>
/// Extension methods on <see cref="IWowUIBuilder"/> for selecting or supplying a custom GPU rendering engine
/// (for example <c>builder.UseGpuRenderer()</c>, <c>builder.UseImpeller()</c>, or a custom <see cref="IWowUIRenderBackendFactory"/>).
/// </summary>
public static class RenderBackendHostingExtensions
{
    /// <summary>
    /// Configures the application to create window render backends using <paramref name="factory"/>,
    /// replacing any default or previously registered rendering engine.
    /// </summary>
    public static TBuilder UseRenderBackend<TBuilder>(this TBuilder builder, IWowUIRenderBackendFactory factory)
        where TBuilder : IWowUIBuilder
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentNullException.ThrowIfNull(factory);
        builder.Services.Replace(ServiceDescriptor.Singleton(factory));
        return builder;
    }

    /// <summary>
    /// Configures the application to resolve <typeparamref name="TFactory"/> from DI as its active
    /// <see cref="IWowUIRenderBackendFactory"/>, replacing any default or previously registered rendering engine.
    /// </summary>
    public static TBuilder UseRenderBackend<TBuilder, [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] TFactory>(
        this TBuilder builder)
        where TBuilder : IWowUIBuilder
        where TFactory : class, IWowUIRenderBackendFactory
    {
        ArgumentNullException.ThrowIfNull(builder);
        builder.Services.Replace(ServiceDescriptor.Singleton<IWowUIRenderBackendFactory, TFactory>());
        return builder;
    }

    /// <summary>
    /// Configures the application to use a custom delegate-based rendering engine factory.
    /// </summary>
    public static TBuilder UseRenderBackend<TBuilder>(
        this TBuilder builder,
        Func<NativeRenderSurface, RenderBackendCreationOptions, IRenderBackend> createBackend,
        string engineName = "Custom",
        Action<IRenderBackend, NativeRenderSurface>? attachSurface = null)
        where TBuilder : IWowUIBuilder
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentNullException.ThrowIfNull(createBackend);
        if (string.IsNullOrWhiteSpace(engineName))
        {
            throw new ArgumentException("Engine name cannot be empty.", nameof(engineName));
        }

        return builder.UseRenderBackend(new DelegateRenderBackendFactory(engineName, createBackend, attachSurface));
    }

    private sealed class DelegateRenderBackendFactory(
        string engineName,
        Func<NativeRenderSurface, RenderBackendCreationOptions, IRenderBackend> createBackend,
        Action<IRenderBackend, NativeRenderSurface>? attachSurface) : IWowUIRenderBackendFactory
    {
        public string EngineName { get; } = engineName;

        public IRenderBackend CreateBackend(in NativeRenderSurface surface, in RenderBackendCreationOptions options)
            => createBackend(surface, options);

        public void AttachSurface(IRenderBackend backend, in NativeRenderSurface surface)
            => attachSurface?.Invoke(backend, surface);
    }
}
