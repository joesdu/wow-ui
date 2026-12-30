using System.Runtime.CompilerServices;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using WowUI.Core;
using WowUI.Hosting;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.AntDesign.Charts;

/// <summary>
/// Application-wide Ant Design Charts defaults applied by <see cref="AntDesignChartsHostingExtensions.UseAntDesignCharts"/>.
/// </summary>
public sealed class AntDesignChartsOptions
{
    /// <summary>
    /// Optional explicit initial theme. When <see langword="null"/> (default), charts automatically inherit the active
    /// theme of any primary design system registered earlier (for example <c>UseAntDesign()</c> or <c>UseArcDesign()</c>),
    /// or fall back to the default light theme when used standalone.
    /// </summary>
    public ThemeConfig? Theme { get; set; }

    /// <summary>Optional global <see cref="ChartThemeTokenPatch"/> applied to all hosted charts.</summary>
    public ChartThemeTokenPatch TokenPatch { get; set; }
}

/// <summary>
/// Reactive, arena-scoped configuration context shared by all Ant Design Charts visualizations mounted inside a
/// WowUI host window. Inject this singleton to switch chart themes or <see cref="ChartThemeTokenPatch"/> overrides at runtime.
/// </summary>
public sealed class ChartConfigContext
{
    private static readonly ConditionalWeakTable<NodeArena, Stack<ChartConfigContext>> MountStacks = [];
    private static readonly ConditionalWeakTable<NodeArena, Dictionary<NodeId, ChartConfigContext>> SubtreeScopes = [];

    private readonly Signal<ResolvedTheme> _theme;
    private readonly Signal<ChartThemeTokenPatch> _tokenPatch;

    /// <summary>Creates a new <see cref="ChartConfigContext"/> bound to the active <see cref="ReactiveScheduler"/>.</summary>
    public ChartConfigContext(
        ThemeConfig? initialTheme = null,
        ChartThemeTokenPatch tokenPatch = default,
        StyleSheetCache? styleCache = null,
        ReactiveScheduler? scheduler = null)
    {
        var sched = scheduler ?? ReactiveScheduler.Current;
        StyleCache = styleCache ?? new StyleSheetCache();
        HasExplicitTheme = initialTheme is not null;
        _theme = new Signal<ResolvedTheme>(ThemeEngine.Resolve(initialTheme), sched);
        _tokenPatch = new Signal<ChartThemeTokenPatch>(tokenPatch, sched);
    }

    /// <summary>Shared stylesheet cache used for <see cref="ChartContainer"/> and chart chrome styles.</summary>
    public StyleSheetCache StyleCache { get; }

    /// <summary>True when a caller explicitly configured or updated the charts theme independently of a primary design system.</summary>
    public bool HasExplicitTheme { get; private set; }

    /// <summary>Reactive resolved theme signal observed by hosted charts.</summary>
    public IReadOnlySignal<ResolvedTheme> ThemeSignal => _theme;

    /// <summary>Reactive global <see cref="ChartThemeTokenPatch"/> signal observed by hosted charts.</summary>
    public IReadOnlySignal<ChartThemeTokenPatch> TokenPatchSignal => _tokenPatch;

    /// <summary>Current resolved theme without establishing a reactive subscription.</summary>
    public ResolvedTheme CurrentTheme => _theme.Peek();

    /// <summary>Current token override patch without establishing a reactive subscription.</summary>
    public ChartThemeTokenPatch TokenPatch => _tokenPatch.Peek();

    /// <summary>Updates the chart theme and optional <see cref="ChartThemeTokenPatch"/> for all hosted charts.</summary>
    public ResolvedTheme UpdateTheme(ThemeConfig config, in ChartThemeTokenPatch tokenPatch = default)
    {
        ArgumentNullException.ThrowIfNull(config);
        HasExplicitTheme = true;
        var resolved = ThemeEngine.Resolve(config);
        _theme.Value = resolved;
        _tokenPatch.Value = tokenPatch;
        return resolved;
    }

    /// <summary>Updates only the global <see cref="ChartThemeTokenPatch"/> while preserving the current theme.</summary>
    public void UpdateTokenPatch(in ChartThemeTokenPatch tokenPatch) => _tokenPatch.Value = tokenPatch;

    internal void SyncHostTheme(in ResolvedTheme hostTheme)
    {
        if (_theme.Peek().ThemeHash != hostTheme.ThemeHash)
        {
            _theme.Value = hostTheme;
        }
    }

    /// <summary>Returns the innermost <see cref="ChartConfigContext"/> currently active on the mount stack of <paramref name="arena"/>.</summary>
    public static ChartConfigContext? TryGetCurrent(NodeArena arena)
    {
        ArgumentNullException.ThrowIfNull(arena);
        return MountStacks.TryGetValue(arena, out var stack) && stack.Count > 0 ? stack.Peek() : null;
    }

    /// <summary>Resolves the nearest enclosing <see cref="ChartConfigContext"/> for <paramref name="node"/> in <paramref name="arena"/>.</summary>
    public static ChartConfigContext? TryGetForNode(NodeArena arena, NodeId node)
    {
        ArgumentNullException.ThrowIfNull(arena);
        if (!node.IsNone && arena.IsAlive(node) && SubtreeScopes.TryGetValue(arena, out var map) && map.Count > 0)
        {
            var cur = node;
            while (!cur.IsNone && arena.IsAlive(cur))
            {
                if (map.TryGetValue(cur, out var scoped))
                {
                    return scoped;
                }
                cur = arena.GetTopology(cur).Parent;
            }
        }
        return TryGetCurrent(arena);
    }

    internal static IDisposable RegisterSubtreeScope(NodeArena arena, NodeId rootNode, ChartConfigContext context)
    {
        var map = SubtreeScopes.GetValue(arena, static _ => []);
        map[rootNode] = context;
        return new ActionDisposable(() =>
        {
            if (map.TryGetValue(rootNode, out var cur) && ReferenceEquals(cur, context))
            {
                map.Remove(rootNode);
            }
        });
    }

    internal static IDisposable Push(NodeArena arena, ChartConfigContext context)
    {
        var stack = MountStacks.GetValue(arena, static _ => new Stack<ChartConfigContext>());
        stack.Push(context);
        return new ActionDisposable(() =>
        {
            if (stack.Count > 0 && ReferenceEquals(stack.Peek(), context))
            {
                stack.Pop();
            }
            else if (stack.Count > 0)
            {
                var temp = new List<ChartConfigContext>(stack.Count);
                while (stack.Count > 0)
                {
                    var item = stack.Pop();
                    if (!ReferenceEquals(item, context))
                    {
                        temp.Add(item);
                    }
                }
                for (var i = temp.Count - 1; i >= 0; i--)
                {
                    stack.Push(temp[i]);
                }
            }
        });
    }
}

/// <summary>Registers Ant Design Charts with a WowUI application builder without requiring desktop Ant Design.</summary>
public static class AntDesignChartsHostingExtensions
{
    /// <summary>
    /// Adds Ant Design Charts: registers a singleton <see cref="ChartConfigContext"/>, installs ambient chart theme
    /// scoping for all 42 GPU vector chart classes and <see cref="ChartContainer"/>, and automatically follows theme
    /// switches from any primary design system (or standalone <see cref="ChartConfigContext.UpdateTheme"/>).
    /// </summary>
    public static TBuilder UseAntDesignCharts<TBuilder>(this TBuilder builder, Action<AntDesignChartsOptions>? configure = null)
        where TBuilder : IWowUIBuilder
    {
        ArgumentNullException.ThrowIfNull(builder);
        var options = new AntDesignChartsOptions();
        configure?.Invoke(options);
        builder.Services.TryAddSingleton(options);
        builder.Services.TryAddSingleton(static sp =>
        {
            var opts = sp.GetRequiredService<AntDesignChartsOptions>();
            return new ChartConfigContext(opts.Theme, opts.TokenPatch);
        });
        return builder.UseDesignSystem<TBuilder, AntDesignChartsDesignSystem>();
    }
}

/// <summary><see cref="IWowUIDesignSystem"/> integration for Ant Design Charts.</summary>
public sealed class AntDesignChartsDesignSystem : IWowUIDesignSystem
{
    private bool _syncingFromHost;
    private bool _ownsHostSurface;
    private bool _surfaceOwnershipResolved;

    /// <summary>Creates a new <see cref="AntDesignChartsDesignSystem"/> backed by <paramref name="config"/>.</summary>
    public AntDesignChartsDesignSystem(ChartConfigContext config)
    {
        ArgumentNullException.ThrowIfNull(config);
        Config = config;
    }

    /// <inheritdoc />
    public string Name => "Ant Design Charts";

    /// <summary>Shared reactive chart configuration context for this application.</summary>
    public ChartConfigContext Config { get; }

    /// <inheritdoc />
    public IDisposable? Attach(WowUIContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        _surfaceOwnershipResolved = false;
        _ownsHostSurface = false;

        var mountScope = ChartConfigContext.Push(context.Arena, Config);
        var subtreeScope = ChartConfigContext.RegisterSubtreeScope(context.Arena, context.Root, Config);

        var themeScheduler = (Config.ThemeSignal as Signal<ResolvedTheme>)?.Scheduler ?? context.Scheduler;
        var initialized = false;
        var themeEffect = new ReactiveEffect(() =>
        {
            _ = Config.ThemeSignal.Value;
            _ = Config.TokenPatchSignal.Value;
            if (initialized && !_syncingFromHost)
            {
                context.InvalidateTheme();
            }
            initialized = true;
        }, themeScheduler);

        return new ActionDisposable(() =>
        {
            themeEffect.Dispose();
            subtreeScope.Dispose();
            mountScope.Dispose();
            _surfaceOwnershipResolved = false;
            _ownsHostSurface = false;
        });
    }

    /// <inheritdoc />
    public void ApplyTheme(WowUIContext context, WowComponent? rootComponent)
    {
        ArgumentNullException.ThrowIfNull(context);
        if (!_surfaceOwnershipResolved)
        {
            _ownsHostSurface = !context.ActiveTheme.HasValue;
            _surfaceOwnershipResolved = true;
        }

        var hasPrimaryHostTheme = !_ownsHostSurface && context.ActiveTheme.HasValue;
        ResolvedTheme theme;

        if (hasPrimaryHostTheme && !Config.HasExplicitTheme)
        {
            theme = context.ActiveTheme!.Value;
            _syncingFromHost = true;
            try
            {
                Config.SyncHostTheme(in theme);
            }
            finally
            {
                _syncingFromHost = false;
            }
        }
        else
        {
            theme = Config.CurrentTheme;
        }

        var patch = Config.TokenPatch;
        var token = ChartThemeToken.FromAlias(theme.Alias, in patch);
        var cache = context.ActiveStyleCache ?? Config.StyleCache;

        if (_ownsHostSurface)
        {
            context.ActiveTheme = theme;
            context.ActiveStyleCache = cache;
            context.Animations.ApplyThemeMotion(in theme);
            context.ClearColorRgba = token.BackgroundColor.Packed;
            context.Background = token.BackgroundColor;
            context.Foreground = token.TooltipTextColor;
        }

        var containerHandle = cache.GetOrCreate(in theme, ChartContainer.StyleKey, in token, patch.GetHash(), ChartContainer.GenerateStyles);
        if (cache.TryGetSheet(containerHandle, out var containerSheet) && containerSheet is not null)
        {
            StyleResolver.RegisterScopedStyleSheet(context.Arena, containerSheet);
        }

        var mounted = context.Arena.MountedComponents;
        for (var i = 0; i < mounted.Count; i++)
        {
            var comp = mounted[i];
            if (ReferenceEquals(comp, rootComponent) || comp.RootNode.IsNone || !context.Arena.IsAlive(comp.RootNode))
            {
                continue;
            }
            switch (comp)
            {
                case ChartContainer nestedContainer:
                    nestedContainer.ApplyTheme(context.Arena, in theme, cache, in patch);
                    break;
                case ChartCanvasBase nestedChart:
                    nestedChart.ApplyTheme(context.Arena, in theme, cache);
                    break;
            }
        }

        switch (rootComponent)
        {
            case ChartContainer container:
                container.ApplyTheme(context.Arena, in theme, cache, in patch);
                break;
            case ChartCanvasBase chart:
                chart.ApplyTheme(context.Arena, in theme, cache);
                break;
        }

        if (_ownsHostSurface)
        {
            ThemeAmbient.Publish(context.Arena, in theme, cache);
        }
    }
}
