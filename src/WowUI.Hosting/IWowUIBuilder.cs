using System.Diagnostics.CodeAnalysis;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace WowUI.Hosting;

/// <summary>
/// Platform-neutral WowUI application builder. Platform hosts (for example <c>WowUI.Desktop</c>) implement it so UI
/// libraries can contribute services and design systems through extension methods such as <c>UseAntDesign()</c>
/// without depending on a concrete platform.
/// </summary>
public interface IWowUIBuilder
{
    /// <summary>Application service collection.</summary>
    IServiceCollection Services { get; }
}

/// <summary>Registration helpers shared by every <see cref="IWowUIBuilder"/> implementation.</summary>
public static class WowUIBuilderExtensions
{
    /// <summary>
    /// Registers <typeparamref name="TDesignSystem"/> as an application <see cref="IWowUIDesignSystem"/>.
    /// Registering the same design system type twice is a no-op.
    /// </summary>
    public static TBuilder UseDesignSystem<TBuilder, [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] TDesignSystem>(
        this TBuilder builder)
        where TBuilder : IWowUIBuilder
        where TDesignSystem : class, IWowUIDesignSystem
    {
        ArgumentNullException.ThrowIfNull(builder);
        builder.Services.TryAddEnumerable(ServiceDescriptor.Singleton<IWowUIDesignSystem, TDesignSystem>());
        return builder;
    }
}
