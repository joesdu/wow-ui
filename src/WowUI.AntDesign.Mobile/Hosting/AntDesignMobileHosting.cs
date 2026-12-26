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

    /// <summary>
    /// When <see langword="true"/>, eagerly compiles and registers all compiled mobile component stylesheets on startup
    /// and theme switches. Defaults to <see langword="false"/> so stylesheets are materialized on demand.
    /// </summary>
    public bool EagerRegisterAllStyleSheets { get; set; }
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
    private readonly AntDesignMobileOptions? _options;

    /// <summary>Creates a new <see cref="AntDesignMobileDesignSystem"/> backed by <paramref name="config"/>.</summary>
    public AntDesignMobileDesignSystem(AdmConfigContext config, AntDesignMobileOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(config);
        _config = config;
        _options = options;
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
        Func<ushort, ResolvedStyleSheet?> lazyResolver = ResolveLazyScopedSheet;
        StyleResolver.RegisterLazyScopedSheetResolver(context.Arena, lazyResolver);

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
            StyleResolver.UnregisterLazyScopedSheetResolver(context.Arena, lazyResolver);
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

        if (_options?.EagerRegisterAllStyleSheets == true)
        {
            AdmThemeRegistry.RegisterAllWowUiSheets(context.Arena, in theme, _config.StyleCache, in patch);
        }
        else
        {
            StyleResolver.RefreshLazyScopedStyleSheets(context.Arena);
            var mounted = context.Arena.MountedComponents;
            for (var i = 0; i < mounted.Count; i++)
            {
                var comp = mounted[i];
                if (!ReferenceEquals(comp, rootComponent)
                    && comp is IAdmComponent adm
                    && !comp.RootNode.IsNone
                    && context.Arena.IsAlive(comp.RootNode))
                {
                    adm.ApplyTheme(context.Arena, in theme, _config.StyleCache);
                }
            }
        }

        if (rootComponent is not null)
        {
            AdmThemeRegistry.ApplyThemeTree(rootComponent, context.Arena, in theme, _config.StyleCache);
        }
        ThemeAmbient.Publish(context.Arena, in theme, _config.StyleCache);
    }

    private ResolvedStyleSheet? ResolveLazyScopedSheet(ushort scopeId)
    {
        if (!TryGetWowUiFactory(scopeId, out var key, out var factory))
        {
            return null;
        }

        var theme = _config.ThemeSignal.Peek();
        var patch = _config.TokenPatchSignal.Peek();
        var alias = theme.Alias;
        var token = AdmThemeToken.FromAlias(in alias, in patch);
        var handle = _config.StyleCache.GetOrCreate(in theme, key, in token, patch.GetHash(), factory);
        return _config.StyleCache.TryGetSheet(handle, out var sheet) ? sheet : null;
    }

    private static bool TryGetWowUiFactory(
        ushort scopeId,
        out ComponentStyleKey key,
        out TokenStyleFactory<AdmThemeToken> factory)
    {
        if (scopeId == AdmButton.StyleKey.ScopeId) { key = AdmButton.StyleKey; factory = AdmButton.GenerateStyles; return true; }
        if (scopeId == AdmSafeArea.StyleKey.ScopeId) { key = AdmSafeArea.StyleKey; factory = AdmSafeArea.GenerateStyles; return true; }
        if (scopeId == AdmNavBar.StyleKey.ScopeId) { key = AdmNavBar.StyleKey; factory = AdmNavBar.GenerateStyles; return true; }
        if (scopeId == AdmTabBar.StyleKey.ScopeId) { key = AdmTabBar.StyleKey; factory = AdmTabBar.GenerateStyles; return true; }
        if (scopeId == AdmCard.StyleKey.ScopeId) { key = AdmCard.StyleKey; factory = AdmCard.GenerateStyles; return true; }
        if (scopeId == AdmList.StyleKey.ScopeId) { key = AdmList.StyleKey; factory = AdmList.GenerateStyles; return true; }
        if (scopeId == AdmTag.StyleKey.ScopeId) { key = AdmTag.StyleKey; factory = AdmTag.GenerateStyles; return true; }
        if (scopeId == AdmInput.StyleKey.ScopeId) { key = AdmInput.StyleKey; factory = AdmInput.GenerateStyles; return true; }
        if (scopeId == AdmSwitch.StyleKey.ScopeId) { key = AdmSwitch.StyleKey; factory = AdmSwitch.GenerateStyles; return true; }
        if (scopeId == AdmActionSheet.StyleKey.ScopeId) { key = AdmActionSheet.StyleKey; factory = AdmActionSheet.GenerateStyles; return true; }
        if (scopeId == AdmDialog.StyleKey.ScopeId) { key = AdmDialog.StyleKey; factory = AdmDialog.GenerateStyles; return true; }
        if (scopeId == AdmToast.StyleKey.ScopeId) { key = AdmToast.StyleKey; factory = AdmToast.GenerateStyles; return true; }
        if (scopeId == AdmBadge.StyleKey.ScopeId) { key = AdmBadge.StyleKey; factory = AdmBadge.GenerateStyles; return true; }
        if (scopeId == AdmNoticeBar.StyleKey.ScopeId) { key = AdmNoticeBar.StyleKey; factory = AdmNoticeBar.GenerateStyles; return true; }
        if (scopeId == AdmConfigProvider.StyleKey.ScopeId) { key = AdmConfigProvider.StyleKey; factory = AdmConfigProvider.GenerateStyles; return true; }
        key = default;
        factory = null!;
        return false;
    }
}
