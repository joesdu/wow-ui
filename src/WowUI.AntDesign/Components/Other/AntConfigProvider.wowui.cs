using System.Runtime.CompilerServices;
using WowUI.Core;
using WowUI.Hosting;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.AntDesign;

/// <summary>
/// Ambient Ant Design configuration context attached to a <see cref="NodeArena"/> by <see cref="AntConfigProvider"/>,
/// giving descendant components zero-reflection access to active <see cref="ConfigProvider"/>, <see cref="Locale"/>,
/// <see cref="ComponentSize"/>, <see cref="ComponentDisabled"/>, and <see cref="Direction"/>.
/// </summary>
public sealed class AntConfigContext(
    ConfigProvider provider,
    AntControlSize componentSize,
    bool componentDisabled,
    AntDirection direction,
    AntLocale locale)
{
    private static readonly ConditionalWeakTable<NodeArena, Stack<AntConfigContext>> ArenaStacks = [];
    private static readonly ConditionalWeakTable<NodeArena, Dictionary<NodeId, AntConfigContext>> SubtreeScopes = [];

    public ConfigProvider Provider { get; } = provider;
    public AntControlSize ComponentSize { get; internal set; } = componentSize;
    public bool ComponentDisabled { get; internal set; } = componentDisabled;
    public AntDirection Direction { get; internal set; } = direction;
    public AntLocale Locale { get; internal set; } = locale;

    /// <summary>Returns the innermost active <see cref="AntConfigContext"/> during mount or mounted at arena scope, if any.</summary>
    public static AntConfigContext? TryGetCurrent(NodeArena arena)
    {
        ArgumentNullException.ThrowIfNull(arena);
        return ArenaStacks.TryGetValue(arena, out var stack) && stack.Count > 0 ? stack.Peek() : null;
    }

    /// <summary>
    /// Resolves the nearest enclosing <see cref="AntConfigContext"/> for <paramref name="node"/> by walking its
    /// ancestor chain in <paramref name="arena"/>, preventing sibling <see cref="AntConfigProvider"/> subtrees from clobbering each other.
    /// Falls back to the active mount stack when <paramref name="node"/> is detached or unmounted.
    /// </summary>
    public static AntConfigContext? TryGetForNode(NodeArena arena, NodeId node)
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

    /// <summary>
    /// Returns <see langword="true"/> when <paramref name="provider"/> owns a subtree scope on <paramref name="node"/> or one of its ancestors.
    /// Unlike <see cref="TryGetForNode"/> this never falls back to the arena stack, whose top can be a mounted sibling.
    /// </summary>
    internal static bool IsEnclosedBy(NodeArena arena, NodeId node, ConfigProvider provider)
    {
        if (!SubtreeScopes.TryGetValue(arena, out var map) || map.Count == 0)
        {
            return false;
        }

        var cur = node;
        while (!cur.IsNone && arena.IsAlive(cur))
        {
            if (map.TryGetValue(cur, out var scoped) && ReferenceEquals(scoped.Provider, provider))
            {
                return true;
            }
            cur = arena.GetTopology(cur).Parent;
        }
        return false;
    }

    /// <summary>Returns the active <see cref="AntLocale"/> for <paramref name="arena"/> (falls back to ambient <see cref="IWowLocalizer"/> when no <see cref="AntConfigProvider"/> is active, or <see cref="AntLocale.EnUS"/>).</summary>
    public static AntLocale GetLocale(NodeArena? arena, NodeId node = default)
    {
        if (arena is null)
        {
            return AntLocale.EnUS;
        }

        var config = node.IsNone ? TryGetCurrent(arena) : TryGetForNode(arena, node);
        if (config is not null)
        {
            return config.Locale;
        }

        var localizer = node.IsNone ? LocalizationAmbient.TryGet(arena) : LocalizationAmbient.TryGetForNode(arena, node);
        return localizer is not null ? AntLocale.FromCulture(localizer.Culture) : AntLocale.EnUS;
    }

    internal static IDisposable RegisterSubtreeScope(NodeArena arena, NodeId rootNode, AntConfigContext context)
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

    internal static IDisposable Push(NodeArena arena, AntConfigContext context)
    {
        var stack = ArenaStacks.GetValue(arena, static _ => new Stack<AntConfigContext>());
        stack.Push(context);
        return new ActionDisposable(() =>
        {
            if (stack.Count > 0 && ReferenceEquals(stack.Peek(), context))
            {
                stack.Pop();
            }
            else if (stack.Count > 0)
            {
                // Safe out-of-order unmount removal
                var temp = new List<AntConfigContext>(stack.Count);
                while (stack.Count > 0)
                {
                    var item = stack.Pop();
                    if (!ReferenceEquals(item, context)) temp.Add(item);
                }
                for (var i = temp.Count - 1; i >= 0; i--) stack.Push(temp[i]);
            }
        });
    }
}

/// <summary>
/// Declarative Ant Design v5 <c>&lt;ConfigProvider&gt;</c> wrapper component (<c>AntConfigProvider.wowui</c> + <c>AntConfigProvider.wowui.cs</c>)
/// providing nested theme scoping, component token overrides, <see cref="AntLocale"/>, <see cref="ComponentSize"/>,
/// <see cref="ComponentDisabled"/>, and <see cref="Direction"/> propagation to descendant components.
/// </summary>
public partial class AntConfigProvider
{
    private IDisposable? _mountPushScope;
    private ConfigProvider? _parentProvider;

    /// <summary>Optional external <see cref="ConfigProvider"/> instance; when omitted, one is created automatically (inheriting any outer <see cref="AntConfigProvider"/>).</summary>
    public ConfigProvider? Provider { get; set; }

    /// <summary>Optional component-level token override patches applied to the managed <see cref="ConfigProvider"/>.</summary>
    public AntdComponentTokenPatches ComponentPatches { get; set; }

    /// <summary>The active <see cref="ConfigProvider"/> instance for this subtree after mounting.</summary>
    public ConfigProvider ActiveProvider { get => Provider ?? (field ??= new ConfigProvider(Theme)); private set; }

    /// <summary>The active <see cref="AntConfigContext"/> published for descendants while mounted.</summary>
    public AntConfigContext? ActiveContext { get; private set; }

    private string SizeName => ComponentSize switch
    {
        AntControlSize.Small => "small",
        AntControlSize.Large => "large",
        _ => "middle"
    };

    /// <summary>Updates the theme configuration dynamically and cascades it to all mounted AntD descendants.</summary>
    public void UpdateTheme(ThemeConfig? nextTheme, in AntdComponentTokenPatches patches = default)
    {
        Theme = nextTheme;
        ComponentPatches = patches;
        var effectivePatches = ResolveEffectivePatches();
        ActiveProvider.UpdateTheme(nextTheme, in effectivePatches);
        if (IsMountedAlive && MountedArena is { } arena)
        {
            ApplyTheme(arena, ActiveProvider);
        }
    }

    partial void OnBuilding(ref ComponentMountContext ctx, ref DisposableBag disposables)
    {
        var arena = ctx.Arena;
        AttachArena(arena);

        // Must be captured before pushing our own context below: once pushed, TryGetCurrent resolves to this very provider.
        var parentCtx = AntConfigContext.TryGetCurrent(arena);
        _parentProvider = parentCtx?.Provider;
        var provider = Provider;
        if (provider is null)
        {
            provider = new ConfigProvider(Theme, parentCtx?.Provider, parentCtx?.Provider.StyleCache);
            if (ComponentPatches.HasAnyOverride)
            {
                provider.UpdateComponentOverrides(ComponentPatches);
            }
            ActiveProvider = provider;
        }
        Config = provider;

        var effectiveLocale = Locale
            ?? parentCtx?.Locale
            ?? (LocalizationAmbient.TryGet(arena) is { } loc ? AntLocale.FromCulture(loc.Culture) : AntLocale.EnUS);
        ActiveContext = new AntConfigContext(provider, ComponentSize, ComponentDisabled, Direction, effectiveLocale);
        // Push during build so descendant slots/children read this provider, then pop in OnBuilt after registering subtree scope
        // so sibling AntConfigProvider instances never clobber each other!
        _mountPushScope = AntConfigContext.Push(arena, ActiveContext);
    }

    partial void OnBuilt(ref ComponentMountContext ctx, NodeId rootNode, ref DisposableBag disposables)
    {
        var arena = ctx.Arena;
        if (ActiveContext is not null)
        {
            disposables.Add(AntConfigContext.RegisterSubtreeScope(arena, rootNode, ActiveContext));
        }

        // Release mount-time stack frame now that subtree scope is anchored at rootNode;
        // if this is the outermost provider (stack becomes empty), keep an arena-level fallback registration on dispose.
        _mountPushScope?.Dispose();
        _mountPushScope = null;
        if (ActiveContext is not null && AntConfigContext.TryGetCurrent(arena) is null)
        {
            disposables.Add(AntConfigContext.Push(arena, ActiveContext));
        }

        var scheduler = ReactiveScheduler.Current;
        var parentProvider = _parentProvider;
        var parentScheduler = parentProvider?.Theme switch
        {
            Signal<ResolvedTheme> pSig => pSig.Scheduler,
            Computed<ResolvedTheme> pComp => pComp.Scheduler,
            _ => null
        };
        var sameParentScheduler = ReferenceEquals(parentScheduler, scheduler);
        if (parentProvider is not null && Provider is null && parentScheduler is not null && !sameParentScheduler && parentScheduler.CheckAccess())
        {
            var parentSyncInitialized = false;
            disposables.Add(new ReactiveEffect(() =>
            {
                _ = parentProvider.Theme.Value;
                if (!parentSyncInitialized)
                {
                    parentSyncInitialized = true;
                    return;
                }
                scheduler.PostToFrame(() =>
                {
                    using var scope = scheduler.EnterScope();
                    if (!arena.IsAlive(rootNode) || Provider is not null || ActiveContext is null || !IsNestedInParentProvider())
                    {
                        return;
                    }
                    var patches = ResolveEffectivePatches();
                    ActiveContext.Provider.UpdateTheme(Theme, in patches);
                });
            }, parentScheduler));
        }

        var lastLocalTheme = Theme;
        var themeSyncInitialized = false;
        disposables.Add(new ReactiveEffect(() =>
        {
            var localTheme = Theme;
            if (parentProvider is not null && Provider is null && sameParentScheduler)
            {
                _ = parentProvider.Theme.Value;
            }
            var localThemeChanged = !ReferenceEquals(localTheme, lastLocalTheme);
            lastLocalTheme = localTheme;
            if (themeSyncInitialized && Provider is null && ActiveContext is not null
                && (localThemeChanged || IsNestedInParentProvider()))
            {
                var patches = ResolveEffectivePatches();
                ActiveContext.Provider.UpdateTheme(localTheme, in patches);
            }
            themeSyncInitialized = true;
        }, scheduler));

        disposables.Add(new ReactiveEffect(() =>
        {
            if (ActiveContext is null) return;
            ActiveContext.ComponentSize = ComponentSize;
            ActiveContext.ComponentDisabled = ComponentDisabled;
            ActiveContext.Direction = Direction;
            if (Locale is not null)
            {
                ActiveContext.Locale = Locale;
            }
        }, scheduler));

        BindConfigThemeIfPresent(arena, rootNode, ref disposables);
    }

    /// <summary>Own <see cref="ComponentPatches"/> when set; otherwise the enclosing provider's current overrides, so theme refreshes keep what was inherited at mount.</summary>
    private AntdComponentTokenPatches ResolveEffectivePatches()
        => !ComponentPatches.HasAnyOverride && Provider is null && IsNestedInParentProvider()
            ? _parentProvider!.ComponentOverrides
            : ComponentPatches;

    /// <summary>
    /// The provider captured at mount can also be a sibling (the outermost provider stays registered as the arena-level fallback),
    /// so confirm it really encloses this subtree before following its theme or overrides.
    /// </summary>
    private bool IsNestedInParentProvider()
        => _parentProvider is not null
            && MountedArena is { } arena
            && !RootNode.IsNone
            && arena.IsAlive(RootNode)
            && AntConfigContext.IsEnclosedBy(arena, arena.GetTopology(RootNode).Parent, _parentProvider);

    protected override void RegisterOwnStyleSheet(
        NodeArena arena,
        in ResolvedTheme theme,
        StyleSheetCache cache,
        ConfigProvider? config)
    {
        var alias = theme.Alias;
        ActiveStyleSheet = RegisterGeneratedStyleSheet(arena, in theme, in alias, cache, 0u);
    }
}
