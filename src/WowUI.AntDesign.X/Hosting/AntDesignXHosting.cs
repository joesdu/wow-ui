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

    /// <summary>Creates a new <see cref="AntDesignXDesignSystem"/> sharing <paramref name="provider"/> and <paramref name="xContext"/>.</summary>
    public AntDesignXDesignSystem(ConfigProvider provider, XConfigContext xContext)
    {
        ArgumentNullException.ThrowIfNull(provider);
        ArgumentNullException.ThrowIfNull(xContext);
        _provider = provider;
        _xContext = xContext;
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
        _ = XThemeRegistry.ApplyTheme(context.Arena, NodeId.None, in theme, _provider.StyleCache, in patch);
    }
}
