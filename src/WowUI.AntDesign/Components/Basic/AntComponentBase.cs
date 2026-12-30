using WowUI.Core;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.AntDesign;

/// <summary>
/// Mount-scoped reactive state holder safe across independent per-window <see cref="ReactiveScheduler"/> scopes.
/// Before mount, reads/writes use a plain field; once attached during <c>OnBuilding</c>, a window-scoped
/// <see cref="Signal{T}"/> is created and automatically detached on unmount.
/// </summary>
public sealed class ScopedState<T>(T initialValue = default!)
{
    private T _value = initialValue;
    private Signal<T>? _signal;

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
public interface IAntdThemedComponent : IThemeableComponent
{
    /// <summary>Applies <paramref name="theme"/> using <paramref name="cache"/> to this component and its AntD descendants.</summary>
    new void ApplyTheme(NodeArena arena, in ResolvedTheme theme, StyleSheetCache cache);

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
    private bool _hasTheme;
    private bool _pendingConfigThemeBind;
    private ReactiveEffect? _configThemeEffect;
    private Signal<int>? _themeRevisionSignal;
    private int _themeRevisionCounter;
    private List<WowComponent>? _declarativeChildren;

    /// <summary>
    /// Optional <see cref="ConfigProvider"/> bound to this component. When set before <see cref="WowComponent.Mount(NodeArena, NodeId)"/>,
    /// the component applies its theme immediately on mount and reactively re-applies whenever <see cref="ConfigProvider.UpdateTheme(ThemeConfig, ButtonTokenPatch)"/> runs.
    /// </summary>
    public ConfigProvider? Config { get; set; }

    /// <summary>Most recently resolved <see cref="ResolvedStyleSheet"/> applied to this component.</summary>
    public ResolvedStyleSheet? ActiveStyleSheet { get; protected set; }

    /// <summary>Optional accessible name exposed to assistive technologies via <see cref="SemanticsTree"/>.</summary>
    public string? AriaLabel { get; set; }

    /// <summary>Optional accessible description/help text exposed via <see cref="SemanticsTree"/>.</summary>
    public string? AriaHelpText { get; set; }

    /// <summary>Optional explicit <see cref="SemanticsRole"/> overriding the component's default accessible role.</summary>
    public SemanticsRole? AriaRole { get; set; }

    /// <summary>When true, prunes this component's subtree from the <see cref="SemanticsTree"/> snapshot.</summary>
    public bool AriaHidden { get; set; }

    /// <summary>Active <see cref="NodeArena"/> while mounted, or <see langword="null"/> when unmounted.</summary>
    protected NodeArena? MountedArena { get; private set; }

    /// <summary>True when this component is mounted and its <see cref="WowComponent.RootNode"/> is alive.</summary>
    protected bool IsMountedAlive => MountedArena is not null && !RootNode.IsNone && MountedArena.IsAlive(RootNode);

    /// <summary>Last resolved theme applied to this component (or active <see cref="AntConfigContext"/> / default theme).</summary>
    protected ResolvedTheme CurrentTheme { get => _hasTheme
        ? field
        : (Config is not null
            ? PeekTheme(Config)
            : (MountedArena is not null && AntConfigContext.TryGetForNode(MountedArena, RootNode) is { } ambient
                ? PeekTheme(ambient.Provider)
                : DefaultThemeCache.Value)); private set;
    }

    /// <summary>Monotonically increasing reactive counter bumped whenever <see cref="CurrentTheme"/> updates.</summary>
    protected int ThemeRevision => _themeRevisionSignal is not null ? _themeRevisionSignal.Value : _themeRevisionCounter;

    private void BumpThemeRevision()
    {
        _themeRevisionCounter++;
        if (_themeRevisionSignal is not null)
        {
            var sig = _themeRevisionSignal;
            var next = _themeRevisionCounter;
            if (sig.Scheduler.CheckAccess())
            {
                sig.Value = next;
            }
            else
            {
                sig.Scheduler.PostToFrame(() => sig.Value = next);
            }
        }
    }

    internal static ResolvedTheme PeekConfigTheme(ConfigProvider cfg) => PeekTheme(cfg);

    internal static IDisposable? BindStandaloneTheme(
        NodeArena arena,
        NodeId rootNode,
        IAntdThemedComponent component,
        bool hasActiveStyleSheet)
    {
        if (rootNode.IsNone || !arena.IsAlive(rootNode))
        {
            return null;
        }

        var cfg = AntConfigContext.TryGetForNode(arena, rootNode)?.Provider;
        if (cfg is not null)
        {
            var themeScheduler = ResolveThemeScheduler(cfg);
            var targetScheduler = ReactiveScheduler.Current;
            if (!themeScheduler.CheckAccess())
            {
                component.ApplyTheme(arena, cfg);
                return null;
            }
            if (!ReferenceEquals(themeScheduler, targetScheduler) && !hasActiveStyleSheet)
            {
                component.ApplyTheme(arena, cfg);
            }
            return new ReactiveEffect(() =>
            {
                _ = cfg.Theme.Value;
                if (ReferenceEquals(themeScheduler, targetScheduler))
                {
                    if (!arena.IsAlive(rootNode))
                    {
                        return;
                    }
                    _ = ReactiveScheduler.RunUntracked(() =>
                    {
                        component.ApplyTheme(arena, cfg);
                        return 0;
                    });
                }
                else
                {
                    targetScheduler.PostToFrame(() =>
                    {
                        using var scope = targetScheduler.EnterScope();
                        if (!arena.IsAlive(rootNode))
                        {
                            return;
                        }
                        _ = ReactiveScheduler.RunUntracked(() =>
                        {
                            component.ApplyTheme(arena, cfg);
                            return 0;
                        });
                    });
                }
            }, themeScheduler);
        }

        if (!hasActiveStyleSheet)
        {
            if (ThemeAmbient.TryGet(arena, out var ambientTheme, out var ambientCache) && ambientCache is not null)
            {
                component.ApplyTheme(arena, in ambientTheme, ambientCache);
            }
            else
            {
                var fallback = DefaultThemeCache.Value;
                component.ApplyTheme(arena, in fallback, new StyleSheetCache());
            }
        }

        return null;
    }

    private static ResolvedTheme PeekTheme(ConfigProvider cfg)
        => cfg.Theme switch
        {
            Signal<ResolvedTheme> sig => sig.Peek(),
            Computed<ResolvedTheme> comp => comp.Peek(),
            _ => ReactiveScheduler.RunUntracked(() => cfg.Theme.Value)
        };

    private static ReactiveScheduler ResolveThemeScheduler(ConfigProvider cfg)
        => cfg.Theme switch
        {
            Signal<ResolvedTheme> sig => sig.Scheduler,
            Computed<ResolvedTheme> comp => comp.Scheduler,
            _ => ReactiveScheduler.Current
        };

    /// <summary>Resolves the active <see cref="StyleSheetCache"/> from <see cref="Config"/> or ambient <see cref="AntConfigContext"/>.</summary>
    protected StyleSheetCache ResolveStyleCache()
        => Config?.StyleCache
           ?? (MountedArena is not null ? AntConfigContext.TryGetForNode(MountedArena, RootNode)?.Provider.StyleCache : null)
           ?? new StyleSheetCache();

    /// <summary>Resolves the active viewport rectangle, preferring an explicit non-empty value, then mounted root bounds, then 1280x720.</summary>
    protected LayoutRect ResolveViewportRect(LayoutRect configured)
        => ResolveArenaViewportRect(MountedArena, RootNode, configured, 1280f, 720f);

    internal static LayoutRect ResolveArenaViewportRect(
        NodeArena? arena,
        NodeId node,
        LayoutRect configured,
        float fallbackWidth = 1280f,
        float fallbackHeight = 720f)
    {
        if (configured.Width > 0f && configured.Height > 0f)
        {
            return configured;
        }
        if (arena is not null && !node.IsNone && arena.IsAlive(node))
        {
            var cur = node;
            while (true)
            {
                var parent = arena.GetTopology(cur).Parent;
                if (parent.IsNone || !arena.IsAlive(parent))
                {
                    break;
                }
                cur = parent;
            }
            var box = arena.GetBoxModel(cur).BorderBox;
            if (box.Width > 0f && box.Height > 0f)
            {
                return new LayoutRect(0f, 0f, box.Width, box.Height);
            }
            ref var rootSpec = ref arena.GetLayoutSpec(cur);
            if (rootSpec.HasExplicitWidth && rootSpec.Width > 0f && rootSpec.HasExplicitHeight && rootSpec.Height > 0f)
            {
                return new LayoutRect(0f, 0f, rootSpec.Width, rootSpec.Height);
            }
        }
        return new LayoutRect(0f, 0f, fallbackWidth, fallbackHeight);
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

        var theme = PeekTheme(config);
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
        CurrentTheme = theme;
        _hasTheme = true;
        BumpThemeRevision();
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
        else if (child is IThemeableComponent themeableChild)
        {
            themeableChild.ApplyTheme(arena, in theme, cache);
        }
        else
        {
            var nested = child.MountedChildren;
            for (var i = 0; i < nested.Count; i++)
            {
                CascadeChildTheme(nested[i], arena, in theme, cache, config);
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
    protected void AttachArena(NodeArena arena)
    {
        MountedArena = arena;
        _themeRevisionSignal = new Signal<int>(_themeRevisionCounter, ReactiveScheduler.Current);
    }

    /// <summary>Records <paramref name="theme"/> as the active theme on this component.</summary>
    protected void RecordTheme(in ResolvedTheme theme)
    {
        CurrentTheme = theme;
        _hasTheme = true;
        BumpThemeRevision();
    }

    /// <summary>Resolves the nearest enclosing <see cref="AntConfigContext"/> for this component's subtree.</summary>
    protected AntConfigContext? ResolveAmbientConfigContext()
        => MountedArena is not null ? AntConfigContext.TryGetForNode(MountedArena, RootNode) : null;

    /// <summary>Ambient <see cref="AntControlSize"/> inherited from the nearest enclosing <see cref="AntConfigProvider"/>.</summary>
    protected AntControlSize AmbientComponentSize => ResolveAmbientConfigContext()?.ComponentSize ?? AntControlSize.Middle;

    /// <summary>Ambient disabled flag inherited from the nearest enclosing <see cref="AntConfigProvider"/>.</summary>
    protected bool AmbientComponentDisabled => ResolveAmbientConfigContext()?.ComponentDisabled ?? false;

    /// <summary>Ambient layout direction inherited from the nearest enclosing <see cref="AntConfigProvider"/>.</summary>
    protected AntDirection AmbientDirection => ResolveAmbientConfigContext()?.Direction ?? AntDirection.Ltr;

    /// <summary>Binds optional reactive <see cref="Config"/> (or enclosing <see cref="AntConfigProvider"/>) theme updates into <paramref name="disposables"/>.</summary>
    protected void BindConfigThemeIfPresent(NodeArena arena, NodeId rootNode, ref DisposableBag disposables)
    {
        if (!RootNode.IsNone)
        {
            var effect = CreateConfigThemeEffect(arena, RootNode);
            if (effect is not null)
            {
                disposables.Add(effect);
            }
            return;
        }

        // Defer effect creation until OnMounted() so WowComponent.RootNode is assigned and attached to its parent in NodeArena
        // (required for generated ApplyExtendedLayoutTree(arena, RootNode, ...) and AntConfigContext.TryGetForNode ancestor lookup).
        _pendingConfigThemeBind = true;
        disposables.Add(new ActionDisposable(() =>
        {
            _pendingConfigThemeBind = false;
            _configThemeEffect?.Dispose();
            _configThemeEffect = null;
        }));
    }

    private ReactiveEffect? CreateConfigThemeEffect(NodeArena arena, NodeId rootNode)
    {
        var cfg = Config ?? AntConfigContext.TryGetForNode(arena, rootNode)?.Provider;
        if (cfg is null)
        {
            return null;
        }

        // Bind on cfg.Theme's owning scheduler and cascade untracked so child component Signal reads never trigger cross-scheduler tracking errors.
        var themeScheduler = ResolveThemeScheduler(cfg);
        var targetScheduler = ReactiveScheduler.Current;
        if (!themeScheduler.CheckAccess())
        {
            var snapshot = PeekTheme(cfg);
            RegisterThemeCascade(arena, in snapshot, cfg.StyleCache, cfg);
            StyleResolver.ResolveTree(arena, rootNode);
            return null;
        }
        return new ReactiveEffect(() =>
        {
            var nextTheme = cfg.Theme.Value;
            if (ReferenceEquals(themeScheduler, targetScheduler))
            {
                if (!arena.IsAlive(rootNode))
                {
                    return;
                }

                _ = ReactiveScheduler.RunUntracked(() =>
                {
                    RegisterThemeCascade(arena, in nextTheme, cfg.StyleCache, cfg);
                    StyleResolver.ResolveTree(arena, rootNode);
                    return 0;
                });
            }
            else
            {
                targetScheduler.PostToFrame(() =>
                {
                    using var scope = targetScheduler.EnterScope();
                    if (!arena.IsAlive(rootNode))
                    {
                        return;
                    }

                    _ = ReactiveScheduler.RunUntracked(() =>
                    {
                        RegisterThemeCascade(arena, in nextTheme, cfg.StyleCache, cfg);
                        StyleResolver.ResolveTree(arena, rootNode);
                        return 0;
                    });
                });
            }
        }, themeScheduler);
    }

    /// <summary>
    /// Applies accessible semantics to <paramref name="node"/> while honoring explicit <see cref="AriaRole"/>,
    /// <see cref="AriaLabel"/>, <see cref="AriaHelpText"/>, and <see cref="AriaHidden"/> overrides set by callers.
    /// </summary>
    protected void ApplyRootSemantics(
        NodeArena arena,
        NodeId node,
        SemanticsRole? role = null,
        string? name = null,
        string? value = null,
        string? helpText = null,
        bool? isEnabled = null,
        bool? isFocusable = null,
        bool? isFocused = null,
        bool? isChecked = null,
        bool? isHidden = null)
    {
        if (node.IsNone || !arena.IsAlive(node)) return;
        SemanticsTree.SetSemantics(
            arena,
            node,
            role: AriaRole ?? role,
            name: AriaLabel ?? name,
            value: value,
            helpText: AriaHelpText ?? helpText,
            isEnabled: isEnabled,
            isFocusable: isFocusable,
            isFocused: isFocused,
            isChecked: isChecked,
            isHidden: AriaHidden ? true : isHidden);
    }

    /// <summary>
    /// Synchronizes this component's accessibility metadata into <see cref="SemanticsTree"/>.
    /// The base implementation applies any explicit <see cref="AriaRole"/> / <see cref="AriaLabel"/> /
    /// <see cref="AriaHelpText"/> / <see cref="AriaHidden"/> overrides onto <paramref name="rootNode"/>.
    /// </summary>
    protected virtual void SyncSemantics(NodeArena arena, NodeId rootNode)
    {
        if (rootNode.IsNone || !arena.IsAlive(rootNode)) return;
        if (!AriaRole.HasValue && AriaLabel is null && AriaHelpText is null && !AriaHidden) return;

        if (SemanticsTree.TryGetOverride(arena, rootNode, out var existing))
        {
            var merged = existing with
            {
                Role = AriaRole ?? existing.Role,
                Name = AriaLabel ?? existing.Name,
                HelpText = AriaHelpText ?? existing.HelpText,
                IsHidden = AriaHidden ? true : existing.IsHidden
            };
            SemanticsTree.SetSemantics(arena, rootNode, in merged);
        }
        else
        {
            ApplyRootSemantics(arena, rootNode);
        }
    }

    /// <summary>Completes deferred ambient/explicit <see cref="ConfigProvider"/> theme binding once <see cref="WowComponent.RootNode"/> is attached.</summary>
    protected override void OnMounted()
    {
        base.OnMounted();
        if (MountedArena is { } arena && !RootNode.IsNone && arena.IsAlive(RootNode))
        {
            if (_pendingConfigThemeBind)
            {
                _pendingConfigThemeBind = false;
                _configThemeEffect?.Dispose();
                _configThemeEffect = CreateConfigThemeEffect(arena, RootNode);
            }

            if (!_hasTheme)
            {
                var activeCfg = Config ?? AntConfigContext.TryGetForNode(arena, RootNode)?.Provider;
                ResolvedTheme initialTheme;
                StyleSheetCache cache;
                if (activeCfg is not null)
                {
                    initialTheme = PeekTheme(activeCfg);
                    cache = activeCfg.StyleCache;
                }
                else if (ThemeAmbient.TryGet(arena, out var ambientTheme, out var ambientCache) && ambientCache is not null)
                {
                    initialTheme = ambientTheme;
                    cache = ambientCache;
                }
                else
                {
                    initialTheme = DefaultThemeCache.Value;
                    cache = ResolveStyleCache();
                }

                CurrentTheme = initialTheme;
                _hasTheme = true;
                BumpThemeRevision();
                RegisterOwnStyleSheet(arena, in initialTheme, cache, activeCfg);
            }

            SyncSemantics(arena, RootNode);
        }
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

        _declarativeChildren ??= [with(children.Count)];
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
        _themeRevisionSignal = null;
        _declarativeChildren?.Clear();
        MountedArena = null;
        base.OnUnmounting();
    }

    private static class DefaultThemeCache
    {
        public static readonly ResolvedTheme Value = ThemeEngine.Resolve();
    }
}
