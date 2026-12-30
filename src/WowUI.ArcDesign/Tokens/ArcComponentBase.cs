using System.Runtime.CompilerServices;
using WowUI.Core;
using WowUI.Hosting;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.ArcDesign;

/// <summary>
/// Mount-scoped reactive state holder safe across independent per-window <see cref="ReactiveScheduler"/> scopes.
/// </summary>
public sealed class ArcScopedState<T>(T initialValue = default!)
{
    private T _value = initialValue;
    private Signal<T>? _signal;

    public T Value
    {
        get => _signal is not null ? _signal.Value : _value;
        set
        {
            if (_signal is not null) _signal.Value = value;
            _value = value;
        }
    }

    public T Peek() => _signal is not null ? _signal.Peek() : _value;

    public void Attach(ref DisposableBag disposables, ReactiveScheduler? scheduler = null)
    {
        _signal = new Signal<T>(_value, scheduler ?? ReactiveScheduler.Current);
        disposables.Add(new ActionDisposable(() => _signal = null));
    }
}

/// <summary>
/// Reactive zero-reflection theme &amp; token configuration provider for <see cref="WowUI.ArcDesign"/>,
/// owning the active <see cref="ResolvedTheme"/> signal, shared <see cref="StyleSheetCache"/>,
/// <see cref="ArcThemeConfig"/>, and optional <see cref="ArcGlobalTokenPatch"/> overrides.
/// </summary>
public sealed class ArcConfigProvider
{
    private readonly Signal<ResolvedTheme> _theme;
    private ArcGlobalTokenPatch _globalOverride;

    public ArcConfigProvider(ArcThemeConfig? initialConfig = null, ReactiveScheduler? scheduler = null)
    {
        CurrentConfig = initialConfig ?? ArcThemeConfig.LightDefault;
        _theme = new Signal<ResolvedTheme>(CurrentConfig.Resolve(), scheduler ?? ReactiveScheduler.Current);
        StyleCache = new StyleSheetCache();
    }

    public ArcConfigProvider(ThemeConfig initialThemeConfig, ReactiveScheduler? scheduler = null)
    {
        ArgumentNullException.ThrowIfNull(initialThemeConfig);
        CurrentConfig = ArcThemeConfig.LightDefault;
        _theme = new Signal<ResolvedTheme>(ThemeEngine.Resolve(initialThemeConfig), scheduler ?? ReactiveScheduler.Current);
        StyleCache = new StyleSheetCache();
    }

    /// <summary>Reactive resolved theme signal observed by mounted <see cref="ArcComponentBase"/> subtrees.</summary>
    public IReadOnlySignal<ResolvedTheme> Theme => _theme;

    /// <summary>Shared stylesheet cache reused across all Arc components bound to this provider.</summary>
    public StyleSheetCache StyleCache { get; }

    /// <summary>Last <see cref="ArcThemeConfig"/> applied via this provider.</summary>
    public ArcThemeConfig CurrentConfig { get; private set; }

    /// <summary>Optional <see cref="ArcGlobalTokenPatch"/> overrides applied on top of derived tokens.</summary>
    public ArcGlobalTokenPatch GlobalTokenOverride => _globalOverride;

    /// <summary>Updates the active theme from <paramref name="config"/> and optional <paramref name="globalOverride"/>.</summary>
    public void UpdateTheme(ArcThemeConfig config, ArcGlobalTokenPatch globalOverride = default)
    {
        ArgumentNullException.ThrowIfNull(config);
        CurrentConfig = config;
        _globalOverride = globalOverride;
        _theme.Value = config.Resolve();
    }

    /// <summary>Updates the active theme from a raw WowUI <see cref="ThemeConfig"/>.</summary>
    public void UpdateTheme(ThemeConfig config, ArcGlobalTokenPatch globalOverride = default)
    {
        ArgumentNullException.ThrowIfNull(config);
        _globalOverride = globalOverride;
        _theme.Value = ThemeEngine.Resolve(config);
    }

    /// <summary>Switches Light/Dark appearance while preserving current accent, density, corners, and motion.</summary>
    public void SetAppearance(ArcAppearance appearance) => UpdateTheme(CurrentConfig with { Appearance = appearance }, _globalOverride);

    /// <summary>Switches the active Arc accent preset.</summary>
    public void SetAccent(ArcAccentPreset accent) => UpdateTheme(CurrentConfig with { Accent = accent, CustomAccentSeed = null }, _globalOverride);

    /// <summary>Switches layout density (<see cref="ArcDensity.Default"/> vs <see cref="ArcDensity.Compact"/>).</summary>
    public void SetDensity(ArcDensity density) => UpdateTheme(CurrentConfig with { Density = density }, _globalOverride);

    /// <summary>Switches corner style (<see cref="ArcCornerStyle.AntD"/>, <see cref="ArcCornerStyle.Compact"/>, <see cref="ArcCornerStyle.Square"/>, etc.).</summary>
    public void SetCornerStyle(ArcCornerStyle cornerStyle) => UpdateTheme(CurrentConfig with { CornerStyle = cornerStyle }, _globalOverride);

    /// <summary>Switches global motion intensity level.</summary>
    public void SetMotionLevel(ArcMotionLevel level) => UpdateTheme(CurrentConfig with { MotionLevel = level }, _globalOverride);
}

/// <summary>
/// Common contract for Arc Design components supporting zero-reflection theme application and subtree cascading.
/// </summary>
public interface IArcThemedComponent : IThemeableComponent
{
    new void ApplyTheme(NodeArena arena, in ResolvedTheme theme, StyleSheetCache cache);
    void ApplyTheme(NodeArena arena, ArcConfigProvider config);
}

internal interface IArcCascadeThemedComponent : IArcThemedComponent
{
    void RegisterThemeCascade(NodeArena arena, in ResolvedTheme theme, StyleSheetCache cache, ArcConfigProvider? config);
}

/// <summary>
/// Ambient Arc Design theme and interaction context attached to a <see cref="NodeArena"/> subtree by <see cref="ArcThemeProvider"/>.
/// </summary>
public sealed class ArcThemeContext(
    ArcConfigProvider provider,
    ArcDensity density,
    ArcCornerStyle cornerStyle,
    ArcMotionLevel motionLevel,
    ArcControlSize controlSize,
    bool disabled,
    ArcDirection direction,
    ArcLocale locale)
{
    private static readonly ConditionalWeakTable<NodeArena, Stack<ArcThemeContext>> ArenaStacks = [];
    private static readonly ConditionalWeakTable<NodeArena, Dictionary<NodeId, ArcThemeContext>> SubtreeScopes = [];

    public ArcConfigProvider Provider { get; } = provider;
    public ArcDensity Density { get; internal set; } = density;
    public ArcCornerStyle CornerStyle { get; internal set; } = cornerStyle;
    public ArcMotionLevel MotionLevel { get; internal set; } = motionLevel;
    public ArcControlSize ControlSize { get; internal set; } = controlSize;
    public bool Disabled { get; internal set; } = disabled;
    public ArcDirection Direction { get; internal set; } = direction;
    public ArcLocale Locale { get; internal set; } = locale;

    public static ArcThemeContext? TryGetCurrent(NodeArena arena)
    {
        ArgumentNullException.ThrowIfNull(arena);
        return ArenaStacks.TryGetValue(arena, out var stack) && stack.Count > 0 ? stack.Peek() : null;
    }

    public static ArcThemeContext? TryGetForNode(NodeArena arena, NodeId node)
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

    /// <summary>Returns the active <see cref="ArcLocale"/> for <paramref name="arena"/> and optional <paramref name="node"/>, falling back to ambient <see cref="IWowLocalizer"/> or <see cref="ArcLocale.EnUS"/>.</summary>
    public static ArcLocale GetLocale(NodeArena? arena, NodeId node = default)
    {
        if (arena is null)
        {
            return ArcLocale.EnUS;
        }

        var ctx = node.IsNone ? TryGetCurrent(arena) : TryGetForNode(arena, node);
        if (ctx is not null)
        {
            return ctx.Locale;
        }

        var localizer = node.IsNone ? LocalizationAmbient.TryGet(arena) : LocalizationAmbient.TryGetForNode(arena, node);
        return localizer is not null ? ArcLocale.FromCulture(localizer.Culture) : ArcLocale.EnUS;
    }

    internal static IDisposable RegisterSubtreeScope(NodeArena arena, NodeId rootNode, ArcThemeContext context)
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

    internal static IDisposable Push(NodeArena arena, ArcThemeContext context)
    {
        var stack = ArenaStacks.GetValue(arena, static _ => new Stack<ArcThemeContext>());
        stack.Push(context);
        return new ActionDisposable(() =>
        {
            if (stack.Count > 0 && ReferenceEquals(stack.Peek(), context))
            {
                stack.Pop();
            }
            else if (stack.Count > 0)
            {
                var temp = new List<ArcThemeContext>(stack.Count);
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

/// <summary>
/// Shared zero-reflection base class for all <see cref="WowUI.ArcDesign"/> C+D <c>.wowui</c> components.
/// Manages arena attachment, deferred <see cref="ArcConfigProvider"/> / <see cref="ArcThemeProvider"/> reactive binding,
/// scoped stylesheet registration, vector theme refresh hooks, declarative children, and <see cref="SemanticsTree"/> accessibility.
/// </summary>
public abstract class ArcComponentBase : WowComponent, IArcCascadeThemedComponent
{
    private static readonly ConditionalWeakTable<NodeArena, List<Action<ResolvedTheme, ArcConfigProvider?>>> ArenaThemeListeners = [];
    private bool _hasTheme;
    private bool _pendingConfigThemeBind;
    private ReactiveEffect? _configThemeEffect;
    private IDisposable? _arenaThemeSub;
    private List<WowComponent>? _declarativeChildren;

    /// <summary>Optional explicit <see cref="ArcConfigProvider"/> overriding ambient <see cref="ArcThemeProvider"/>.</summary>
    public ArcConfigProvider? Config { get; set; }

    /// <summary>Most recently resolved <see cref="ResolvedStyleSheet"/> applied to this component.</summary>
    public ResolvedStyleSheet? ActiveStyleSheet { get; protected set; }

    /// <summary>Optional accessible name exposed via <see cref="SemanticsTree"/>.</summary>
    public string? AriaLabel { get; set; }

    /// <summary>Optional accessible description exposed via <see cref="SemanticsTree"/>.</summary>
    public string? AriaHelpText { get; set; }

    /// <summary>Optional explicit <see cref="SemanticsRole"/> override.</summary>
    public SemanticsRole? AriaRole { get; set; }

    /// <summary>When true, prunes this component's subtree from <see cref="SemanticsTree"/>.</summary>
    public bool AriaHidden { get; set; }

    /// <summary>Active <see cref="NodeArena"/> while mounted, or <see langword="null"/>.</summary>
    protected NodeArena? MountedArena { get; private set; }

    /// <summary>True while mounted and <see cref="WowComponent.RootNode"/> is alive.</summary>
    protected bool IsMountedAlive => MountedArena is not null && !RootNode.IsNone && MountedArena.IsAlive(RootNode);

    /// <summary>Last resolved theme applied to this component, falling back to ambient context or default Arc Light theme.</summary>
    protected ResolvedTheme CurrentTheme { get => _hasTheme
        ? field
        : (Config is not null
            ? PeekTheme(Config)
            : (MountedArena is not null && ArcThemeContext.TryGetForNode(MountedArena, RootNode) is { } ambient
                ? PeekTheme(ambient.Provider)
                : DefaultArcThemeCache.Value)); private set;
    }

    /// <summary>Resolved <see cref="ArcGlobalToken"/> matching <see cref="CurrentTheme"/> and any active <see cref="ArcGlobalTokenPatch"/>.</summary>
    protected ArcGlobalToken CurrentArcToken
    {
        get
        {
            var theme = CurrentTheme;
            var alias = theme.Alias;
            var patch = ResolveActiveConfigProvider()?.GlobalTokenOverride ?? default;
            return ArcGlobalToken.FromAlias(in alias, in patch);
        }
    }

    /// <summary>Returns the explicit <see cref="Config"/> or ambient <see cref="ArcThemeContext.Provider"/> for this component.</summary>
    protected ArcConfigProvider? ResolveActiveConfigProvider()
        => Config ?? (MountedArena is not null ? ArcThemeContext.TryGetForNode(MountedArena, RootNode)?.Provider : null);

    /// <summary>Resolves <see cref="ArcGlobalToken"/> and patch hash from <paramref name="theme"/> and optional <paramref name="config"/>.</summary>
    protected static ArcGlobalToken ResolveArcToken(in ResolvedTheme theme, ArcConfigProvider? config, out uint patchHash)
    {
        var alias = theme.Alias;
        var patch = config?.GlobalTokenOverride ?? default;
        patchHash = patch.GetHash();
        return ArcGlobalToken.FromAlias(in alias, in patch);
    }

    internal static IDisposable SubscribeArenaTheme(NodeArena arena, Action<ResolvedTheme> onThemeApplied)
        => SubscribeArenaTheme(arena, (theme, _) => onThemeApplied(theme));

    internal static IDisposable SubscribeArenaTheme(NodeArena arena, Action<ResolvedTheme, ArcConfigProvider?> onThemeApplied)
    {
        var list = ArenaThemeListeners.GetValue(arena, static _ => [with(8)]);
        list.Add(onThemeApplied);
        return new ActionDisposable(() => list.Remove(onThemeApplied));
    }

    internal static void NotifyArenaThemeApplied(NodeArena arena, in ResolvedTheme theme, ArcConfigProvider? sourceProvider = null)
    {
        if (!ArenaThemeListeners.TryGetValue(arena, out var list) || list.Count == 0)
        {
            return;
        }
        var snapshot = list.ToArray();
        for (var i = 0; i < snapshot.Length; i++)
        {
            snapshot[i](theme, sourceProvider);
        }
    }

    internal static ResolvedTheme PeekTheme(ArcConfigProvider cfg)
        => cfg.Theme switch
        {
            Signal<ResolvedTheme> sig => sig.Peek(),
            Computed<ResolvedTheme> comp => comp.Peek(),
            _ => ReactiveScheduler.RunUntracked(() => cfg.Theme.Value)
        };

    private static ReactiveScheduler ResolveThemeScheduler(ArcConfigProvider cfg)
        => cfg.Theme switch
        {
            Signal<ResolvedTheme> sig => sig.Scheduler,
            Computed<ResolvedTheme> comp => comp.Scheduler,
            _ => ReactiveScheduler.Current
        };

    protected StyleSheetCache ResolveStyleCache()
        => Config?.StyleCache
           ?? (MountedArena is not null ? ArcThemeContext.TryGetForNode(MountedArena, RootNode)?.Provider.StyleCache : null)
           ?? new StyleSheetCache();

    protected LayoutRect ResolveViewportRect(LayoutRect configured)
    {
        if (configured.Width > 0f && configured.Height > 0f)
        {
            return configured;
        }
        if (MountedArena is not null && !RootNode.IsNone && MountedArena.IsAlive(RootNode))
        {
            var cur = RootNode;
            while (true)
            {
                var parent = MountedArena.GetTopology(cur).Parent;
                if (parent.IsNone || !MountedArena.IsAlive(parent))
                {
                    break;
                }
                cur = parent;
            }
            var box = MountedArena.GetBoxModel(cur).BorderBox;
            if (box.Width > 0f && box.Height > 0f)
            {
                return new LayoutRect(0f, 0f, box.Width, box.Height);
            }
            ref var rootSpec = ref MountedArena.GetLayoutSpec(cur);
            if (rootSpec.HasExplicitWidth && rootSpec.Width > 0f && rootSpec.HasExplicitHeight && rootSpec.Height > 0f)
            {
                return new LayoutRect(0f, 0f, rootSpec.Width, rootSpec.Height);
            }
        }
        return new LayoutRect(0f, 0f, 1280f, 720f);
    }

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

    public void ApplyTheme(NodeArena arena, ArcConfigProvider config)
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

    void IArcCascadeThemedComponent.RegisterThemeCascade(
        NodeArena arena,
        in ResolvedTheme theme,
        StyleSheetCache cache,
        ArcConfigProvider? config)
        => RegisterThemeCascade(arena, in theme, cache, config);

    protected void RegisterThemeCascade(
        NodeArena arena,
        in ResolvedTheme theme,
        StyleSheetCache cache,
        ArcConfigProvider? config)
    {
        CurrentTheme = theme;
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
        ArcConfigProvider? config)
    {
        if (child.RootNode.IsNone || !arena.IsAlive(child.RootNode) || child is ArcThemeProvider)
        {
            return;
        }

        if (child is IArcCascadeThemedComponent cascadeChild)
        {
            cascadeChild.RegisterThemeCascade(arena, in theme, cache, config);
        }
        else if (child is IArcThemedComponent themedChild)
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

    protected abstract void RegisterOwnStyleSheet(
        NodeArena arena,
        in ResolvedTheme theme,
        StyleSheetCache cache,
        ArcConfigProvider? config);

    protected void AttachArena(NodeArena arena) => MountedArena = arena;

    protected void RecordTheme(in ResolvedTheme theme)
    {
        CurrentTheme = theme;
        _hasTheme = true;
    }

    protected ArcThemeContext? ResolveAmbientThemeContext()
        => MountedArena is not null ? ArcThemeContext.TryGetForNode(MountedArena, RootNode) : null;

    protected ArcControlSize AmbientControlSize => ResolveAmbientThemeContext()?.ControlSize ?? ArcControlSize.Medium;
    protected ArcDensity AmbientDensity => ResolveAmbientThemeContext()?.Density ?? (CurrentTheme.Alias.Map.IsCompact ? ArcDensity.Compact : ArcDensity.Default);
    protected bool AmbientDisabled => ResolveAmbientThemeContext()?.Disabled ?? false;
    protected ArcDirection AmbientDirection
        => ResolveAmbientThemeContext()?.Direction
           ?? (MountedArena is not null && LocalizationAmbient.TryGetForNode(MountedArena, RootNode) is { } loc && loc.Direction == LayoutDirection.Rtl
               ? ArcDirection.Rtl
               : ArcDirection.Ltr);
    protected ArcLocale AmbientLocale => ArcThemeContext.GetLocale(MountedArena, RootNode);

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
        var cfg = Config ?? ArcThemeContext.TryGetForNode(arena, rootNode)?.Provider;
        if (cfg is null)
        {
            return null;
        }

        var themeScheduler = ResolveThemeScheduler(cfg);
        var targetScheduler = ReactiveScheduler.Current;
        if (!themeScheduler.CheckAccess())
        {
            var snapshot = cfg.Theme switch
            {
                Signal<ResolvedTheme> s => s.Peek(),
                Computed<ResolvedTheme> c => c.Peek(),
                _ => CurrentTheme
            };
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

            // Ensure every mounted ArcComponentBase registers its scoped stylesheet & ApplyExtendedLayoutTree
            // (position/inset/grid/overflow) even when nested inside .wowui slots without an enclosing ArcThemeProvider.
            if (!_hasTheme)
            {
                var initialTheme = CurrentTheme;
                var activeCfg = Config ?? ArcThemeContext.TryGetForNode(arena, RootNode)?.Provider;
                CurrentTheme = initialTheme;
                _hasTheme = true;
                RegisterOwnStyleSheet(arena, in initialTheme, ResolveStyleCache(), activeCfg);
            }

            _arenaThemeSub?.Dispose();
            _arenaThemeSub = SubscribeArenaTheme(arena, (nextTheme, sourceProvider) =>
            {
                if (MountedArena is null || RootNode.IsNone || !MountedArena.IsAlive(RootNode))
                {
                    return;
                }
                var activeCfg = Config ?? ArcThemeContext.TryGetForNode(MountedArena, RootNode)?.Provider;
                if (sourceProvider is not null && activeCfg is not null && !ReferenceEquals(sourceProvider, activeCfg))
                {
                    return;
                }
                CurrentTheme = nextTheme;
                _hasTheme = true;
                RegisterOwnStyleSheet(MountedArena, in nextTheme, ResolveStyleCache(), activeCfg);
            });

            SyncSemantics(arena, RootNode);
        }
    }

    protected void BindOutsideClickDismiss(
        NodeArena arena,
        NodeId componentRootNode,
        ref DisposableBag disposables,
        Func<bool> isOpenGetter,
        Action onDismiss)
    {
        NodeId attachedRoot = NodeId.None;
        void OnRootPointerDown(RoutedEvent evt)
        {
            if (!isOpenGetter() || !arena.IsAlive(componentRootNode)) return;
            var cur = evt.Target;
            while (!cur.IsNone && arena.IsAlive(cur))
            {
                if (cur == componentRootNode) return;
                cur = arena.GetTopology(cur).Parent;
            }
            onDismiss();
        }

        void Detach()
        {
            if (!attachedRoot.IsNone && arena.IsAlive(attachedRoot))
            {
                arena.RemoveEventListener(attachedRoot, EventKind.PointerDown, OnRootPointerDown, useCapture: true);
            }
            attachedRoot = NodeId.None;
        }

        var scheduler = ReactiveScheduler.Current;
        disposables.Add(new ReactiveEffect(() =>
        {
            var open = isOpenGetter();
            if (!open || !arena.IsAlive(componentRootNode))
            {
                Detach();
                return;
            }
            var top = componentRootNode;
            while (true)
            {
                var p = arena.GetTopology(top).Parent;
                if (p.IsNone || !arena.IsAlive(p)) break;
                top = p;
            }
            if (top == componentRootNode)
            {
                scheduler.PostToFrame(() =>
                {
                    if (!isOpenGetter() || !arena.IsAlive(componentRootNode)) return;
                    var deferredTop = componentRootNode;
                    while (true)
                    {
                        var p = arena.GetTopology(deferredTop).Parent;
                        if (p.IsNone || !arena.IsAlive(p)) break;
                        deferredTop = p;
                    }
                    if (deferredTop != attachedRoot)
                    {
                        Detach();
                        attachedRoot = deferredTop;
                        arena.AddEventListener(attachedRoot, EventKind.PointerDown, OnRootPointerDown, useCapture: true);
                    }
                });
                return;
            }
            if (top != attachedRoot)
            {
                Detach();
                attachedRoot = top;
                arena.AddEventListener(attachedRoot, EventKind.PointerDown, OnRootPointerDown, useCapture: true);
            }
        }, scheduler));

        disposables.Add(new ActionDisposable(Detach));
    }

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

    protected override void OnUnmounting()
    {
        _arenaThemeSub?.Dispose();
        _arenaThemeSub = null;
        _declarativeChildren?.Clear();
        MountedArena = null;
        base.OnUnmounting();
    }

    private static class DefaultArcThemeCache
    {
        public static readonly ResolvedTheme Value = ArcThemeConfig.LightDefault.Resolve();
    }
}

/// <summary>Shared zero-reflection stylesheet registration helpers used by Arc Design group registries.</summary>
internal static class ArcStyleRegistryHelper
{
    public static void RegisterGlobal(
        NodeArena arena,
        in ResolvedTheme theme,
        StyleSheetCache cache,
        ComponentStyleKey key,
        in ArcGlobalToken token,
        uint patchHash,
        TokenStyleFactory<ArcGlobalToken> factory)
    {
        var handle = cache.GetOrCreate(theme, key, in token, patchHash, factory);
        if (cache.TryGetSheet(handle, out var sheet) && sheet is not null)
        {
            StyleResolver.RegisterScopedStyleSheet(arena, sheet);
        }
    }

    public static void RegisterToken<TToken>(
        NodeArena arena,
        in ResolvedTheme theme,
        StyleSheetCache cache,
        ComponentStyleKey key,
        TokenStyleFactory<TToken> factory)
        where TToken : struct, IComponentToken<TToken>
    {
        var alias = theme.Alias;
        var token = TToken.FromAlias(in alias);
        var handle = cache.GetOrCreate(theme, key, in token, 0u, factory);
        if (cache.TryGetSheet(handle, out var sheet) && sheet is not null)
        {
            StyleResolver.RegisterScopedStyleSheet(arena, sheet);
        }
    }
}
