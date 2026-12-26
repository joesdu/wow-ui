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

    /// <summary>Optional application-wide <see cref="ArcLocale"/> override. When <see langword="null"/>, components fall back to ambient <see cref="IWowLocalizer"/> or <see cref="ArcLocale.EnUS"/>.</summary>
    public ArcLocale? Locale { get; set; }

    /// <summary>Optional application-wide <see cref="ArcDirection"/> override. When <see langword="null"/>, direction follows <see cref="WowUIContext.Direction"/> or <see cref="ArcDirection.Ltr"/>.</summary>
    public ArcDirection? Direction { get; set; }

    /// <summary>
    /// When <see langword="true"/>, eagerly compiles and registers all 276 Arc Design component stylesheets on startup
    /// and theme switches. Defaults to <see langword="false"/> so only foundation stylesheets and actually mounted
    /// components allocate stylesheets on demand.
    /// </summary>
    public bool EagerRegisterAllStyleSheets { get; set; }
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
    private readonly ArcDesignOptions? _options;

    public ArcDesignSystem(ArcConfigProvider provider, ArcDesignOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(provider);
        _provider = provider;
        _options = options;
    }

    public string Name => "Arc Design";

    /// <summary>Theme provider shared by the application.</summary>
    public ArcConfigProvider Provider => _provider;

    public IDisposable? Attach(WowUIContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        IDisposable? mountScope = null;
        IDisposable? subtreeScope = null;
        if (_options?.Direction is { } explicitDirection)
        {
            context.Direction = explicitDirection == ArcDirection.Rtl ? LayoutDirection.Rtl : LayoutDirection.Ltr;
        }
        var cfg = _provider.CurrentConfig;
        var resolvedLocale = _options?.Locale
            ?? (LocalizationAmbient.TryGet(context.Arena) is { } loc ? ArcLocale.FromCulture(loc.Culture) : ArcLocale.EnUS);
        var resolvedDirection = _options?.Direction
            ?? (context.Direction == LayoutDirection.Rtl ? ArcDirection.Rtl : ArcDirection.Ltr);
        var ambient = new ArcThemeContext(
            _provider,
            cfg.Density,
            cfg.CornerStyle,
            cfg.MotionLevel,
            ArcControlSize.Medium,
            disabled: false,
            resolvedDirection,
            resolvedLocale);
        mountScope = ArcThemeContext.Push(context.Arena, ambient);
        subtreeScope = ArcThemeContext.RegisterSubtreeScope(context.Arena, context.Root, ambient);

        var themeScheduler = (_provider.Theme as Signal<ResolvedTheme>)?.Scheduler ?? context.Scheduler;
        var initialized = false;
        var themeEffect = new ReactiveEffect(() =>
        {
            _ = _provider.Theme.Value;
            var latestCfg = _provider.CurrentConfig;
            ambient.Density = latestCfg.Density;
            ambient.CornerStyle = latestCfg.CornerStyle;
            ambient.MotionLevel = latestCfg.MotionLevel;
            if (initialized)
            {
                if (ReferenceEquals(themeScheduler, context.Scheduler))
                {
                    context.InvalidateTheme();
                }
                else
                {
                    context.Scheduler.PostToFrame(context.InvalidateTheme);
                }
            }
            initialized = true;
        }, themeScheduler);

        return new ActionDisposable(() =>
        {
            themeEffect.Dispose();
            subtreeScope?.Dispose();
            mountScope?.Dispose();
        });
    }

    public void ApplyTheme(WowUIContext context, WowComponent? rootComponent)
    {
        ArgumentNullException.ThrowIfNull(context);
        var theme = ReactiveScheduler.RunUntracked(() => _provider.Theme.Value);
        var alias = theme.Alias;
        var patch = _provider.GlobalTokenOverride;
        var arcToken = ArcGlobalToken.FromAlias(in alias, in patch);
        context.ActiveTheme = theme;
        context.ActiveStyleCache = _provider.StyleCache;
        context.Animations.ApplyThemeMotion(in theme);
        context.ClearColorRgba = arcToken.Background.Packed;
        context.Background = arcToken.Background;
        context.Foreground = arcToken.Foreground;

        if (_options?.EagerRegisterAllStyleSheets == true)
        {
            ArcFullThemeRegistry.RegisterAllSheets(context.Arena, in theme, _provider.StyleCache, _provider);
        }
        else
        {
            var patchHash = patch.GetHash();
            ArcStyleRegistryHelper.RegisterGlobal(context.Arena, in theme, _provider.StyleCache, ArcThemeProvider.StyleKey, in arcToken, patchHash, ArcThemeProvider.GenerateStyles);
            ArcStyleRegistryHelper.RegisterGlobal(context.Arena, in theme, _provider.StyleCache, ArcIcon.StyleKey, in arcToken, patchHash, ArcIcon.GenerateStyles);
            StyleResolver.RefreshLazyScopedStyleSheets(context.Arena);
            ArcComponentBase.NotifyArenaThemeApplied(context.Arena, in theme);
        }
        if (rootComponent is IArcThemedComponent arc)
        {
            arc.ApplyTheme(context.Arena, _provider);
        }
        ThemeAmbient.Publish(context.Arena, in theme, _provider.StyleCache);
    }
}
