using WowUI.Core;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.AntDesign;

/// <summary>
/// Mount-scoped reactive state holder safe across independent per-window <see cref="ReactiveScheduler"/> scopes.
/// Before mount, reads/writes use a plain field; once attached during <c>OnBuilding</c>, a window-scoped
/// <see cref="Signal{T}"/> is created and automatically detached on unmount.
/// </summary>
public sealed class ScopedState<T>
{
    private T _value;
    private Signal<T>? _signal;

    public ScopedState(T initialValue = default!) => _value = initialValue;

    /// <summary>Gets or sets the current reactive value.</summary>
    public T Value
    {
        get => _signal is not null ? _signal.Value : _value;
        set
        {
            if (_signal is not null) _signal.Value = value;
            _value = value;
        }
    }

    /// <summary>Reads the current value without establishing a reactive dependency.</summary>
    public T Peek() => _signal is not null ? _signal.Peek() : _value;

    /// <summary>Attaches this state slot to the active <see cref="ReactiveScheduler"/> for the lifetime of <paramref name="disposables"/>.</summary>
    public void Attach(ref DisposableBag disposables, ReactiveScheduler? scheduler = null)
    {
        _signal = new Signal<T>(_value, scheduler ?? ReactiveScheduler.Current);
        disposables.Add(new ActionDisposable(() => _signal = null));
    }
}

/// <summary>
/// Common contract for Ant Design components supporting zero-reflection theme application and subtree cascading.
/// </summary>
public interface IAntdThemedComponent
{
    /// <summary>Applies <paramref name="theme"/> using <paramref name="cache"/> to this component and its AntD descendants.</summary>
    void ApplyTheme(NodeArena arena, in ResolvedTheme theme, StyleSheetCache cache);

    /// <summary>Applies the active theme and component token patches from <paramref name="config"/>.</summary>
    void ApplyTheme(NodeArena arena, ConfigProvider config);
}

/// <summary>
/// Internal cascading hook avoiding redundant per-child <see cref="StyleResolver.ResolveTree"/> passes.
/// </summary>
internal interface IAntdCascadeThemedComponent : IAntdThemedComponent
{
    void RegisterThemeCascade(NodeArena arena, in ResolvedTheme theme, StyleSheetCache cache, ConfigProvider? config);
}

/// <summary>
/// Shared zero-reflection base class for Ant Design components managing arena attachment,
/// optional reactive <see cref="ConfigProvider"/> subscription, child mounting, and scoped stylesheet registration.
/// </summary>
public abstract class AntComponentBase : WowComponent, IAntdCascadeThemedComponent
{
    private NodeArena? _arena;
    private ResolvedTheme _lastTheme;
    private bool _hasTheme;
    private List<WowComponent>? _declarativeChildren;

    /// <summary>
    /// Optional <see cref="ConfigProvider"/> bound to this component. When set before <see cref="WowComponent.Mount(NodeArena, NodeId)"/>,
    /// the component applies its theme immediately on mount and reactively re-applies whenever <see cref="ConfigProvider.UpdateTheme(ThemeConfig, ButtonTokenPatch)"/> runs.
    /// </summary>
    public ConfigProvider? Config { get; set; }

    /// <summary>Most recently resolved <see cref="ResolvedStyleSheet"/> applied to this component.</summary>
    public ResolvedStyleSheet? ActiveStyleSheet { get; protected set; }

    /// <summary>Active <see cref="NodeArena"/> while mounted, or <see langword="null"/> when unmounted.</summary>
    protected NodeArena? MountedArena => _arena;

    /// <summary>True when this component is mounted and its <see cref="WowComponent.RootNode"/> is alive.</summary>
    protected bool IsMountedAlive => _arena is not null && !RootNode.IsNone && _arena.IsAlive(RootNode);

    /// <summary>Last resolved theme applied to this component (or active <see cref="AntConfigContext"/> / default theme).</summary>
    protected ResolvedTheme CurrentTheme => _hasTheme
        ? _lastTheme
        : (Config is not null
            ? Config.Theme.Value
            : (_arena is not null && AntConfigContext.TryGetCurrent(_arena) is { } ambient
                ? ambient.Provider.Theme.Value
                : DefaultThemeCache.Value));

    /// <summary>Resolves the active <see cref="StyleSheetCache"/> from <see cref="Config"/> or ambient <see cref="AntConfigContext"/>.</summary>
    protected StyleSheetCache ResolveStyleCache()
        => Config?.StyleCache
           ?? (_arena is not null ? AntConfigContext.TryGetCurrent(_arena)?.Provider.StyleCache : null)
           ?? new StyleSheetCache();

    /// <summary>Resolves the active viewport rectangle, preferring an explicit non-empty value, then mounted root bounds, then 1280x720.</summary>
    protected LayoutRect ResolveViewportRect(LayoutRect configured)
    {
        if (configured.Width > 0f && configured.Height > 0f)
        {
            return configured;
        }
        if (_arena is not null && !RootNode.IsNone && _arena.IsAlive(RootNode))
        {
            var cur = RootNode;
            while (true)
            {
                var parent = _arena.GetTopology(cur).Parent;
                if (parent.IsNone || !_arena.IsAlive(parent))
                {
                    break;
                }
                cur = parent;
            }
            var box = _arena.GetBoxModel(cur).BorderBox;
            if (box.Width > 0f && box.Height > 0f)
            {
                return new LayoutRect(0f, 0f, box.Width, box.Height);
            }
        }
        return new LayoutRect(0f, 0f, 1280f, 720f);
    }

    /// <summary>Applies <paramref name="theme"/> using default component tokens derived from <paramref name="theme"/>.</summary>
    public void ApplyTheme(NodeArena arena, in ResolvedTheme theme, StyleSheetCache cache)
    {
        ArgumentNullException.ThrowIfNull(arena);
        ArgumentNullException.ThrowIfNull(cache);
        if (RootNode.IsNone || !arena.IsAlive(RootNode))
        {
            return;
        }

        RegisterThemeCascade(arena, in theme, cache, config: null);
        StyleResolver.ResolveTree(arena, RootNode);
    }

    /// <summary>Applies the active theme and component token overrides from <paramref name="config"/>.</summary>
    public void ApplyTheme(NodeArena arena, ConfigProvider config)
    {
        ArgumentNullException.ThrowIfNull(arena);
        ArgumentNullException.ThrowIfNull(config);
        if (RootNode.IsNone || !arena.IsAlive(RootNode))
        {
            return;
        }

        var theme = config.Theme.Value;
        RegisterThemeCascade(arena, in theme, config.StyleCache, config);
        StyleResolver.ResolveTree(arena, RootNode);
    }

    void IAntdCascadeThemedComponent.RegisterThemeCascade(
        NodeArena arena,
        in ResolvedTheme theme,
        StyleSheetCache cache,
        ConfigProvider? config)
        => RegisterThemeCascade(arena, in theme, cache, config);

    /// <summary>Registers this component's stylesheet and cascades to any mounted AntD child components without resolving yet.</summary>
    protected void RegisterThemeCascade(
        NodeArena arena,
        in ResolvedTheme theme,
        StyleSheetCache cache,
        ConfigProvider? config)
    {
        _lastTheme = theme;
        _hasTheme = true;
        RegisterOwnStyleSheet(arena, in theme, cache, config);

        if (_declarativeChildren is not null)
        {
            for (var i = 0; i < _declarativeChildren.Count; i++)
            {
                CascadeChildTheme(_declarativeChildren[i], arena, in theme, cache, config);
            }
        }

        var owned = MountedChildren;
        for (var i = 0; i < owned.Count; i++)
        {
            CascadeChildTheme(owned[i], arena, in theme, cache, config);
        }
    }

    private static void CascadeChildTheme(
        WowComponent child,
        NodeArena arena,
        in ResolvedTheme theme,
        StyleSheetCache cache,
        ConfigProvider? config)
    {
        if (child.RootNode.IsNone || !arena.IsAlive(child.RootNode))
        {
            return;
        }

        if (child is IAntdCascadeThemedComponent cascadeChild)
        {
            cascadeChild.RegisterThemeCascade(arena, in theme, cache, config);
        }
        else if (child is IAntdThemedComponent themedChild)
        {
            if (config is not null)
            {
                themedChild.ApplyTheme(arena, config);
            }
            else
            {
                themedChild.ApplyTheme(arena, in theme, cache);
            }
        }
    }

    /// <summary>Registers this component's own scoped stylesheet in <paramref name="arena"/> and updates theme-dependent layout.</summary>
    protected abstract void RegisterOwnStyleSheet(
        NodeArena arena,
        in ResolvedTheme theme,
        StyleSheetCache cache,
        ConfigProvider? config);

    /// <summary>Attaches <paramref name="arena"/> during <see cref="WowComponent.Build"/>.</summary>
    protected void AttachArena(NodeArena arena) => _arena = arena;

    /// <summary>Records <paramref name="theme"/> as the active theme on this component.</summary>
    protected void RecordTheme(in ResolvedTheme theme)
    {
        _lastTheme = theme;
        _hasTheme = true;
    }

    /// <summary>Binds optional reactive <see cref="Config"/> theme updates into <paramref name="disposables"/>.</summary>
    protected void BindConfigThemeIfPresent(NodeArena arena, NodeId rootNode, ref DisposableBag disposables)
    {
        if (Config is null)
        {
            return;
        }

        var cfg = Config;
        var scheduler = ReactiveScheduler.Current;
        disposables.Add(new ReactiveEffect(() =>
        {
            var nextTheme = cfg.Theme.Value;
            if (!arena.IsAlive(rootNode))
            {
                return;
            }

            RegisterThemeCascade(arena, in nextTheme, cfg.StyleCache, cfg);
            StyleResolver.ResolveTree(arena, rootNode);
        }, scheduler));
    }

    /// <summary>Mounts a list of declarative child components into <paramref name="parentNode"/> and tracks them for theme cascading and cleanup.</summary>
    protected void MountDeclarativeChildren(
        IReadOnlyList<WowComponent>? children,
        ref ComponentMountContext ctx,
        NodeId parentNode,
        ref DisposableBag disposables)
    {
        _declarativeChildren?.Clear();
        if (children is null || children.Count == 0)
        {
            return;
        }

        _declarativeChildren ??= new List<WowComponent>(children.Count);
        for (var i = 0; i < children.Count; i++)
        {
            var child = children[i];
            if (child is null)
            {
                continue;
            }
            ctx.MountChild(child, parentNode, ref disposables);
            _declarativeChildren.Add(child);
        }
    }

    /// <summary>Clears cached arena references when unmounting.</summary>
    protected override void OnUnmounting()
    {
        _declarativeChildren?.Clear();
        _arena = null;
        base.OnUnmounting();
    }

    private static class DefaultThemeCache
    {
        public static readonly ResolvedTheme Value = ThemeEngine.Resolve();
    }
}
