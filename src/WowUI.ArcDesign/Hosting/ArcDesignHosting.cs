using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using WowUI.Core;
using WowUI.Hosting;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.ArcDesign;

/// <summary>Application-wide Arc Design defaults applied by <see cref="ArcDesignHostingExtensions.UseArcDesign"/>.</summary>
public sealed class ArcDesignOptions
{
    /// <summary>Initial theme. Change it at runtime through <see cref="ArcConfigProvider.UpdateTheme(ArcThemeConfig, ArcGlobalTokenPatch)"/>.</summary>
    public ArcThemeConfig Theme { get; set; } = ArcThemeConfig.LightDefault;
}

/// <summary>Registers Arc Design as the design system of a WowUI application.</summary>
public static class ArcDesignHostingExtensions
{
    /// <summary>
    /// Adds Arc Design: a singleton <see cref="ArcConfigProvider"/> (inject it to switch appearance, accent, density or corners
    /// at runtime), all component stylesheets and automatic theme re-application when the provider's theme changes.
    /// </summary>
    public static TBuilder UseArcDesign<TBuilder>(this TBuilder builder, Action<ArcDesignOptions>? configure = null)
        where TBuilder : IWowUIBuilder
    {
        ArgumentNullException.ThrowIfNull(builder);
        var options = new ArcDesignOptions();
        configure?.Invoke(options);
        builder.Services.TryAddSingleton(options);
        // Created lazily on the UI thread (when the window resolves its design systems) so its theme signal binds to the UI scheduler.
        builder.Services.TryAddSingleton(static sp => new ArcConfigProvider(sp.GetRequiredService<ArcDesignOptions>().Theme));
        return builder.UseDesignSystem<TBuilder, ArcDesignSystem>();
    }
}

/// <summary><see cref="IWowUIDesignSystem"/> integration for Arc Design.</summary>
public sealed class ArcDesignSystem : IWowUIDesignSystem
{
    private readonly ArcConfigProvider _provider;

    public ArcDesignSystem(ArcConfigProvider provider)
    {
        ArgumentNullException.ThrowIfNull(provider);
        _provider = provider;
    }

    public string Name => "Arc Design";

    /// <summary>Theme provider shared by the application.</summary>
    public ArcConfigProvider Provider => _provider;

    public IDisposable? Attach(WowUIContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        var themeScheduler = (_provider.Theme as Signal<ResolvedTheme>)?.Scheduler ?? context.Scheduler;
        var initialized = false;
        return new ReactiveEffect(() =>
        {
            _ = _provider.Theme.Value;
            if (initialized) context.InvalidateTheme();
            initialized = true;
        }, themeScheduler);
    }

    public void ApplyTheme(WowUIContext context, WowComponent? rootComponent)
    {
        ArgumentNullException.ThrowIfNull(context);
        var theme = ReactiveScheduler.RunUntracked(() => _provider.Theme.Value);
        var alias = theme.Alias;
        var arcToken = ArcGlobalToken.FromAlias(in alias);
        context.ActiveTheme = theme;
        context.ActiveStyleCache = _provider.StyleCache;
        context.Animations.ApplyThemeMotion(in theme);
        context.ClearColorRgba = arcToken.Background.Packed;
        context.Background = arcToken.Background;
        context.Foreground = arcToken.Foreground;

        ArcFullThemeRegistry.RegisterAllSheets(context.Arena, in theme, _provider.StyleCache, _provider);
        switch (rootComponent)
        {
            case IArcThemedComponent arc:
                arc.ApplyTheme(context.Arena, _provider);
                break;
            case IThemeableComponent themeable:
                themeable.ApplyTheme(context.Arena, in theme, _provider.StyleCache);
                break;
        }
    }
}
