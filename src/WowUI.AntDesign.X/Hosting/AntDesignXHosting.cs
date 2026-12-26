using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using WowUI.Core;
using WowUI.Hosting;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.AntDesign.X;

/// <summary>
/// Application-wide Ant Design X (RICH AI) defaults applied by <see cref="AntDesignXHostingExtensions.UseAntDesignX"/>.
/// </summary>
public sealed class AntDesignXOptions
{
    /// <summary>Optional initial Ant Design theme applied when <c>UseAntDesign()</c> has not already configured one.</summary>
    public ThemeConfig? Theme { get; set; }

    /// <summary>Optional global <see cref="XThemeTokenPatch"/> overrides for AI chat and reasoning components.</summary>
    public XThemeTokenPatch XToken { get; set; }

    /// <summary>Localization strings for Ant Design X components (defaults to <see cref="XLocale.EnUS"/>).</summary>
    public XLocale Locale { get; set; } = XLocale.EnUS;

    /// <summary>Reading direction applied to Ant Design X components.</summary>
    public AntDirection Direction { get; set; } = AntDirection.Ltr;

    /// <summary>Optional default avatar glyph or initials for assistant <see cref="XBubble"/> items.</summary>
    public string? DefaultBubbleAvatar { get; set; }

    /// <summary>Submit keyboard shortcut used by <see cref="XSender"/> components.</summary>
    public XShortcutKey ShortcutKey { get; set; } = XShortcutKey.Enter;

    /// <summary>
    /// When <see langword="true"/>, eagerly compiles and registers all Ant Design X component stylesheets on startup
    /// and theme switches. Defaults to <see langword="false"/> so stylesheets are materialized on demand.
    /// </summary>
    public bool EagerRegisterAllStyleSheets { get; set; }
}

/// <summary>Registers Ant Design X (RICH AI) with a WowUI application builder.</summary>
public static class AntDesignXHostingExtensions
{
    /// <summary>
    /// Adds Ant Design X: idempotently ensures Ant Design base theming (<see cref="ConfigProvider"/>), registers a
    /// singleton <see cref="XConfigContext"/>, installs ambient X context scoping and all X component stylesheets,
    /// and automatically re-applies styles when the theme or <see cref="XThemeTokenPatch"/> changes.
    /// </summary>
    public static TBuilder UseAntDesignX<TBuilder>(this TBuilder builder, Action<AntDesignXOptions>? configure = null)
        where TBuilder : IWowUIBuilder
    {
        ArgumentNullException.ThrowIfNull(builder);
        var options = new AntDesignXOptions();
        configure?.Invoke(options);

        builder.UseAntDesign(ant =>
        {
            if (options.Theme is not null)
            {
                ant.Theme = options.Theme;
            }
            ant.Direction = options.Direction;
        });

        builder.Services.TryAddSingleton(options);
        builder.Services.TryAddSingleton(static sp =>
        {
            var opts = sp.GetRequiredService<AntDesignXOptions>();
            var provider = sp.GetRequiredService<ConfigProvider>();
            return new XConfigContext(
                provider,
                opts.XToken,
                opts.Locale,
                opts.Direction,
                opts.DefaultBubbleAvatar,
                opts.ShortcutKey,
                ReactiveScheduler.Current);
        });
        return builder.UseDesignSystem<TBuilder, AntDesignXDesignSystem>();
    }
}

/// <summary><see cref="IWowUIDesignSystem"/> integration for Ant Design X.</summary>
public sealed class AntDesignXDesignSystem : IWowUIDesignSystem
{
    private readonly ConfigProvider _provider;
    private readonly XConfigContext _xContext;
    private readonly AntDesignXOptions? _options;

    /// <summary>Creates a new <see cref="AntDesignXDesignSystem"/> sharing <paramref name="provider"/> and <paramref name="xContext"/>.</summary>
    public AntDesignXDesignSystem(ConfigProvider provider, XConfigContext xContext, AntDesignXOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(provider);
        ArgumentNullException.ThrowIfNull(xContext);
        _provider = provider;
        _xContext = xContext;
        _options = options;
    }

    /// <inheritdoc />
    public string Name => "Ant Design X";

    /// <summary>Shared ambient <see cref="XConfigContext"/> published for the hosted window.</summary>
    public XConfigContext Context => _xContext;

    /// <inheritdoc />
    public IDisposable? Attach(WowUIContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        var mountScope = XConfigContext.PushMountScope(context.Arena, _xContext);
        var subtreeScope = XConfigContext.RegisterSubtreeScope(context.Arena, context.Root, _xContext);
        Func<ushort, ResolvedStyleSheet?> lazyResolver = ResolveLazyScopedSheet;
        StyleResolver.RegisterLazyScopedSheetResolver(context.Arena, lazyResolver);

        var patchScheduler = (_xContext.XTokenPatchSignal as Signal<XThemeTokenPatch>)?.Scheduler ?? context.Scheduler;
        var initialized = false;
        var patchEffect = new ReactiveEffect(() =>
        {
            _ = _xContext.XTokenPatchSignal.Value;
            if (initialized)
            {
                context.InvalidateTheme();
            }
            initialized = true;
        }, patchScheduler);

        return new ActionDisposable(() =>
        {
            StyleResolver.UnregisterLazyScopedSheetResolver(context.Arena, lazyResolver);
            patchEffect.Dispose();
            subtreeScope.Dispose();
            mountScope.Dispose();
        });
    }

    /// <inheritdoc />
    public void ApplyTheme(WowUIContext context, WowComponent? rootComponent)
    {
        ArgumentNullException.ThrowIfNull(context);
        var theme = ReactiveScheduler.RunUntracked(() => _provider.Theme.Value);
        var patch = _xContext.XTokenPatch;
        if (_options?.EagerRegisterAllStyleSheets == true)
        {
            _ = XThemeRegistry.ApplyTheme(context.Arena, NodeId.None, in theme, _provider.StyleCache, in patch);
            return;
        }

        StyleResolver.RefreshLazyScopedStyleSheets(context.Arena);
        var mounted = context.Arena.MountedComponents;
        for (var i = 0; i < mounted.Count; i++)
        {
            var comp = mounted[i];
            if ((comp is XComponentBase || comp is XDeclarativeComponentBase)
                && comp is IAntdThemedComponent themed
                && !comp.RootNode.IsNone
                && context.Arena.IsAlive(comp.RootNode))
            {
                themed.ApplyTheme(context.Arena, _provider);
            }
        }
    }

    private ResolvedStyleSheet? ResolveLazyScopedSheet(ushort scopeId)
    {
        if (!TryGetFactory(scopeId, out var key, out var factory))
        {
            return null;
        }

        var theme = ReactiveScheduler.RunUntracked(() => _provider.Theme.Value);
        var patch = _xContext.XTokenPatch;
        var token = XThemeToken.FromAlias(theme.Alias, in patch);
        var handle = _provider.StyleCache.GetOrCreate(in theme, key, in token, patch.GetHash(), factory);
        return _provider.StyleCache.TryGetSheet(handle, out var sheet) ? sheet : null;
    }

    private static bool TryGetFactory(
        ushort scopeId,
        out ComponentStyleKey key,
        out TokenStyleFactory<XThemeToken> factory)
    {
        if (scopeId == XProvider.StyleKey.ScopeId) { key = XProvider.StyleKey; factory = XProvider.GenerateStyles; return true; }
        if (scopeId == XBubble.StyleKey.ScopeId) { key = XBubble.StyleKey; factory = XBubble.GenerateStyles; return true; }
        if (scopeId == XSender.StyleKey.ScopeId) { key = XSender.StyleKey; factory = XSender.GenerateStyles; return true; }
        if (scopeId == XWelcome.StyleKey.ScopeId) { key = XWelcome.StyleKey; factory = XWelcome.GenerateStyles; return true; }
        if (scopeId == XThink.StyleKey.ScopeId) { key = XThink.StyleKey; factory = XThink.GenerateStyles; return true; }
        if (scopeId == XFileCard.StyleKey.ScopeId) { key = XFileCard.StyleKey; factory = XFileCard.GenerateStyles; return true; }
        if (scopeId == XActions.StyleKey.ScopeId) { key = XActions.StyleKey; factory = XActions.GenerateStyles; return true; }
        if (scopeId == XNotification.StyleKey.ScopeId) { key = XNotification.StyleKey; factory = XNotification.GenerateStyles; return true; }
        key = default;
        factory = null!;
        return false;
    }
}
