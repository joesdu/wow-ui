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
public sealed class AntConfigContext
{
    private static readonly ConditionalWeakTable<NodeArena, Stack<AntConfigContext>> ArenaStacks = new();
    private static readonly ConditionalWeakTable<NodeArena, Dictionary<NodeId, AntConfigContext>> SubtreeScopes = new();

    public ConfigProvider Provider { get; }
    public AntControlSize ComponentSize { get; internal set; }
    public bool ComponentDisabled { get; internal set; }
    public AntDirection Direction { get; internal set; }
    public AntLocale Locale { get; internal set; }

    public AntConfigContext(
        ConfigProvider provider,
        AntControlSize componentSize,
        bool componentDisabled,
        AntDirection direction,
        AntLocale locale)
    {
        Provider = provider;
        ComponentSize = componentSize;
        ComponentDisabled = componentDisabled;
        Direction = direction;
        Locale = locale;
    }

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
        var map = SubtreeScopes.GetValue(arena, static _ => new Dictionary<NodeId, AntConfigContext>());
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
    private ConfigProvider? _ownedProvider;
    private AntConfigContext? _context;
    private IDisposable? _mountPushScope;

    /// <summary>Optional external <see cref="ConfigProvider"/> instance; when omitted, one is created automatically (inheriting any outer <see cref="AntConfigProvider"/>).</summary>
    public ConfigProvider? Provider { get; set; }

    /// <summary>Optional component-level token override patches applied to the managed <see cref="ConfigProvider"/>.</summary>
    public AntdComponentTokenPatches ComponentPatches { get; set; }

    /// <summary>The active <see cref="ConfigProvider"/> instance for this subtree after mounting.</summary>
    public ConfigProvider ActiveProvider => Provider ?? (_ownedProvider ??= new ConfigProvider(Theme));

    /// <summary>The active <see cref="AntConfigContext"/> published for descendants while mounted.</summary>
    public AntConfigContext? ActiveContext => _context;

    private string SizeName => ComponentSize switch
    {
        AntControlSize.Small => "small",
        AntControlSize.Large => "large",
        _ => "middle"
    };

    /// <summary>Updates the theme configuration dynamically and cascades it to all mounted AntD descendants.</summary>
    public void UpdateTheme(ThemeConfig nextTheme, in AntdComponentTokenPatches patches = default)
    {
        Theme = nextTheme;
        ComponentPatches = patches;
        ActiveProvider.UpdateTheme(nextTheme, in patches);
        if (IsMountedAlive && MountedArena is { } arena)
        {
            ApplyTheme(arena, ActiveProvider);
        }
    }

    partial void OnBuilding(ref ComponentMountContext ctx, ref DisposableBag disposables)
    {
        var arena = ctx.Arena;
        AttachArena(arena);

        var parentCtx = AntConfigContext.TryGetCurrent(arena);
        var provider = Provider;
        if (provider is null)
        {
            provider = new ConfigProvider(Theme, parentCtx?.Provider, parentCtx?.Provider.StyleCache);
            if (ComponentPatches.HasAnyOverride)
            {
                provider.UpdateComponentOverrides(ComponentPatches);
            }
            _ownedProvider = provider;
        }
        Config = provider;

        var effectiveLocale = Locale
            ?? parentCtx?.Locale
            ?? (LocalizationAmbient.TryGet(arena) is { } loc ? AntLocale.FromCulture(loc.Culture) : AntLocale.EnUS);
        _context = new AntConfigContext(provider, ComponentSize, ComponentDisabled, Direction, effectiveLocale);
        // Push during build so descendant slots/children read this provider, then pop in OnBuilt after registering subtree scope
        // so sibling AntConfigProvider instances never clobber each other!
        _mountPushScope = AntConfigContext.Push(arena, _context);
    }

    partial void OnBuilt(ref ComponentMountContext ctx, NodeId rootNode, ref DisposableBag disposables)
    {
        var arena = ctx.Arena;
        if (_context is not null)
        {
            disposables.Add(AntConfigContext.RegisterSubtreeScope(arena, rootNode, _context));
        }

        // Release mount-time stack frame now that subtree scope is anchored at rootNode;
        // if this is the outermost provider (stack becomes empty), keep an arena-level fallback registration on dispose.
        _mountPushScope?.Dispose();
        _mountPushScope = null;
        if (_context is not null && AntConfigContext.TryGetCurrent(arena) is null)
        {
            disposables.Add(AntConfigContext.Push(arena, _context));
        }

        var scheduler = ReactiveScheduler.Current;
        disposables.Add(new ReactiveEffect(() =>
        {
            if (_context is null) return;
            _context.ComponentSize = ComponentSize;
            _context.ComponentDisabled = ComponentDisabled;
            _context.Direction = Direction;
            if (Locale is not null)
            {
                _context.Locale = Locale;
            }
        }, scheduler));

        BindConfigThemeIfPresent(arena, rootNode, ref disposables);
    }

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
