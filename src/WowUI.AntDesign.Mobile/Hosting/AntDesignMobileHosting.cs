using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using WowUI.Core;
using WowUI.Hosting;
using WowUI.Platform.Abstractions;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.AntDesign.Mobile;

/// <summary>
/// Application-wide Ant Design Mobile v5 defaults applied by <see cref="AntDesignMobileHostingExtensions.UseAntDesignMobile"/>.
/// </summary>
public sealed class AntDesignMobileOptions
{
    /// <summary>Initial mobile theme configuration (defaults to <see cref="AdmThemeRegistry.CreateLightConfig"/>).</summary>
    public ThemeConfig Theme { get; set; } = AdmThemeRegistry.CreateLightConfig();

    /// <summary>Optional mobile token overrides applied on top of <see cref="Theme"/>.</summary>
    public AdmThemeTokenPatch TokenPatch { get; set; }

    /// <summary>Initial localized copy preset (defaults to <see cref="AdmLocale.ZhCN"/>).</summary>
    public AdmLocale Locale { get; set; } = AdmLocale.ZhCN;

    /// <summary>Top safe-area inset in logical pixels.</summary>
    public float SafeAreaTop { get; set; }

    /// <summary>Bottom safe-area inset in logical pixels.</summary>
    public float SafeAreaBottom { get; set; }

    /// <summary>Left safe-area inset in logical pixels.</summary>
    public float SafeAreaLeft { get; set; }

    /// <summary>Right safe-area inset in logical pixels.</summary>
    public float SafeAreaRight { get; set; }
}

/// <summary>Registers Ant Design Mobile v5 with a WowUI application builder without depending on desktop Ant Design.</summary>
public static class AntDesignMobileHostingExtensions
{
    /// <summary>
    /// Adds Ant Design Mobile v5: registers a singleton <see cref="AdmConfigContext"/> (inject it to switch mobile
    /// themes, locale, or safe-area insets at runtime), binds the host's <see cref="WowUI.Controls.PortalOverlayManager"/>,
    /// registers all 15 compiled mobile stylesheets, and automatically re-applies styles on theme or token patch changes.
    /// </summary>
    public static TBuilder UseAntDesignMobile<TBuilder>(this TBuilder builder, Action<AntDesignMobileOptions>? configure = null)
        where TBuilder : IWowUIBuilder
    {
        ArgumentNullException.ThrowIfNull(builder);
        var options = new AntDesignMobileOptions();
        configure?.Invoke(options);
        builder.Services.TryAddSingleton(options);
        // Created lazily on the UI thread so reactive signals bind to the host UI scheduler.
        builder.Services.TryAddSingleton(static sp =>
        {
            var opts = sp.GetRequiredService<AntDesignMobileOptions>();
            var resolved = ThemeEngine.Resolve(opts.Theme);
            return new AdmConfigContext(
                theme: resolved,
                tokenPatch: opts.TokenPatch,
                locale: opts.Locale,
                safeAreaTop: opts.SafeAreaTop,
                safeAreaBottom: opts.SafeAreaBottom,
                safeAreaLeft: opts.SafeAreaLeft,
                safeAreaRight: opts.SafeAreaRight);
        });
        return builder.UseDesignSystem<TBuilder, AntDesignMobileDesignSystem>();
    }
}

/// <summary><see cref="IWowUIDesignSystem"/> integration for Ant Design Mobile v5.</summary>
public sealed class AntDesignMobileDesignSystem : IWowUIDesignSystem
{
    private readonly AdmConfigContext _config;

    /// <summary>Creates a new <see cref="AntDesignMobileDesignSystem"/> backed by <paramref name="config"/>.</summary>
    public AntDesignMobileDesignSystem(AdmConfigContext config)
    {
        ArgumentNullException.ThrowIfNull(config);
        _config = config;
    }

    /// <inheritdoc />
    public string Name => "Ant Design Mobile";

    /// <summary>Shared reactive <see cref="AdmConfigContext"/> for the application.</summary>
    public AdmConfigContext Context => _config;

    /// <inheritdoc />
    public IDisposable? Attach(WowUIContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        var assignedOverlayManager = false;
        if (_config.PortalManagerSignal.Peek() is null)
        {
            _config.PortalManager = context.Overlays;
            assignedOverlayManager = true;
        }

        AdmConfigContext.SetForArena(context.Arena, _config);
        AdmConfigContext.RegisterProviderNode(context.Arena, context.Root, _config);
        var mountScope = _config.EnterScope();

        void SyncSafeArea(SafeAreaInsets sa)
        {
            _config.SafeAreaTop = MathF.Max(0f, sa.Top);
            _config.SafeAreaRight = MathF.Max(0f, sa.Right);
            // Hardware bottom inset only; keep KeyboardHeight separate to avoid double-padding bottom SafeArea spacers.
            _config.SafeAreaBottom = MathF.Max(0f, sa.Bottom);
            _config.SafeAreaLeft = MathF.Max(0f, sa.Left);
            _config.KeyboardHeight = MathF.Max(0f, sa.KeyboardHeight);
        }

        if (context.HasSafeArea)
        {
            SyncSafeArea(context.SafeArea);
        }

        context.SafeAreaChanged += SyncSafeArea;

        var themeScheduler = _config.ThemeSignal.Scheduler;
        var initialized = false;
        var themeEffect = new ReactiveEffect(() =>
        {
            _ = _config.ThemeSignal.Value;
            _ = _config.TokenPatchSignal.Value;
            if (initialized)
            {
                context.InvalidateTheme();
            }
            initialized = true;
        }, themeScheduler);

        return new ActionDisposable(() =>
        {
            context.SafeAreaChanged -= SyncSafeArea;
            themeEffect.Dispose();
            mountScope.Dispose();
            AdmConfigContext.UnregisterProviderNode(context.Arena, context.Root);
            if (assignedOverlayManager && ReferenceEquals(_config.PortalManagerSignal.Peek(), context.Overlays))
            {
                _config.PortalManager = null;
            }
        });
    }

    /// <inheritdoc />
    public void ApplyTheme(WowUIContext context, WowComponent? rootComponent)
    {
        ArgumentNullException.ThrowIfNull(context);
        var theme = _config.ThemeSignal.Peek();
        var patch = _config.TokenPatchSignal.Peek();
        var alias = theme.Alias;
        var admToken = AdmThemeToken.FromAlias(in alias, in patch);

        context.ActiveTheme = theme;
        context.ActiveStyleCache = _config.StyleCache;
        context.Animations.ApplyThemeMotion(in theme);
        context.ClearColorRgba = admToken.ColorBox.Packed;
        context.Background = admToken.ColorBackground;
        context.Foreground = admToken.ColorText;

        AdmThemeRegistry.RegisterAllWowUiSheets(context.Arena, in theme, _config.StyleCache, in patch);

        if (rootComponent is not null)
        {
            AdmThemeRegistry.ApplyThemeTree(rootComponent, context.Arena, in theme, _config.StyleCache);
        }
        ThemeAmbient.Publish(context.Arena, in theme, _config.StyleCache);
    }
}
