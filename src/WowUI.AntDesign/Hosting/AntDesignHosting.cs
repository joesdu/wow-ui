using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using WowUI.Core;
using WowUI.Hosting;
using WowUI.Platform.Abstractions;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.AntDesign;

/// <summary>Application-wide Ant Design defaults applied by <see cref="AntDesignHostingExtensions.UseAntDesign"/>.</summary>
public sealed class AntDesignOptions
{
    /// <summary>Initial theme (algorithms + seed token overrides). Change it at runtime through <see cref="ConfigProvider.UpdateTheme(ThemeConfig, ButtonTokenPatch)"/>.</summary>
    public ThemeConfig Theme { get; set; } = new() { Algorithms = [ThemeAlgorithm.Default] };

    public AntLocale Locale { get; set; } = AntLocale.EnUS;
    public AntControlSize ComponentSize { get; set; } = AntControlSize.Middle;
    public AntDirection Direction { get; set; } = AntDirection.Ltr;
}

/// <summary>Registers Ant Design as the design system of a WowUI application.</summary>
public static class AntDesignHostingExtensions
{
    /// <summary>
    /// Adds Ant Design: a singleton <see cref="ConfigProvider"/> (inject it to switch themes at runtime), the ambient
    /// <see cref="AntConfigContext"/> for every component in the window, all component stylesheets and automatic theme
    /// re-application when the provider's theme changes.
    /// </summary>
    public static TBuilder UseAntDesign<TBuilder>(this TBuilder builder, Action<AntDesignOptions>? configure = null)
        where TBuilder : IWowUIBuilder
    {
        ArgumentNullException.ThrowIfNull(builder);
        var options = new AntDesignOptions();
        configure?.Invoke(options);
        builder.Services.TryAddSingleton(options);
        // Created lazily on the UI thread (when the window resolves its design systems) so its theme signal binds to the UI scheduler.
        builder.Services.TryAddSingleton(static sp => new ConfigProvider(sp.GetRequiredService<AntDesignOptions>().Theme));
        return builder.UseDesignSystem<TBuilder, AntDesignSystem>();
    }
}

/// <summary><see cref="IWowUIDesignSystem"/> integration for Ant Design.</summary>
public sealed class AntDesignSystem : IWowUIDesignSystem
{
    private readonly ConfigProvider _provider;
    private readonly AntDesignOptions _options;

    public AntDesignSystem(ConfigProvider provider, AntDesignOptions options)
    {
        ArgumentNullException.ThrowIfNull(provider);
        ArgumentNullException.ThrowIfNull(options);
        _provider = provider;
        _options = options;
    }

    public string Name => "Ant Design";

    /// <summary>Theme provider shared by every Ant Design component in the application.</summary>
    public ConfigProvider Provider => _provider;

    public IDisposable? Attach(WowUIContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        var ambient = new AntConfigContext(_provider, _options.ComponentSize, componentDisabled: false, _options.Direction, _options.Locale);
        // Push serves components resolving config while mounting; the subtree scope serves lookups after attachment.
        var mountScope = AntConfigContext.Push(context.Arena, ambient);
        var subtreeScope = AntConfigContext.RegisterSubtreeScope(context.Arena, context.Root, ambient);

        var themeScheduler = (_provider.Theme as Signal<ResolvedTheme>)?.Scheduler ?? context.Scheduler;
        var initialized = false;
        var themeEffect = new ReactiveEffect(() =>
        {
            _ = _provider.Theme.Value;
            if (initialized) context.InvalidateTheme();
            initialized = true;
        }, themeScheduler);

        return new ActionDisposable(() =>
        {
            themeEffect.Dispose();
            subtreeScope.Dispose();
            mountScope.Dispose();
        });
    }

    public void ApplyTheme(WowUIContext context, WowComponent? rootComponent)
    {
        ArgumentNullException.ThrowIfNull(context);
        var theme = ReactiveScheduler.RunUntracked(() => _provider.Theme.Value);
        context.ActiveTheme = theme;
        context.ActiveStyleCache = _provider.StyleCache;
        context.Animations.ApplyThemeMotion(in theme);
        context.ClearColorRgba = theme.Alias.ColorBgLayout.Packed;
        context.Background = theme.Alias.ColorBgLayout;
        context.Foreground = theme.Alias.ColorText;

        AntdFullThemeRegistry.RegisterAllSheets(context.Arena, in theme, _provider.StyleCache, _provider);
        switch (rootComponent)
        {
            case IAntdThemedComponent antd:
                antd.ApplyTheme(context.Arena, _provider);
                break;
            case IThemeableComponent themeable:
                themeable.ApplyTheme(context.Arena, in theme, _provider.StyleCache);
                break;
        }
    }

    public CursorKind? ResolveCursor(NodeArena arena, NodeId node)
    {
        ArgumentNullException.ThrowIfNull(arena);
        var cur = node;
        while (!cur.IsNone && arena.IsAlive(cur))
        {
            var name = arena.GetDebugName(cur);
            if (string.Equals(name, "ant-splitter-bar", StringComparison.Ordinal)) return CursorKind.ResizeEW;
            if (name is not null && name.Contains("ant-otp", StringComparison.Ordinal) && arena.IsFocusable(cur)) return CursorKind.Text;
            cur = arena.GetTopology(cur).Parent;
        }
        return null;
    }
}
