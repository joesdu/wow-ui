using WowUI.Controls;
using WowUI.Core;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.AntDesign.Web3;

/// <summary>
/// Shared zero-reflection base class for pure C# declarative Ant Design Web3 components built with
/// <see cref="DeclarativeComponent"/>, <see cref="UiChildrenBuilder"/>, and <see cref="Ui.Dynamic(Func{UiNode?})"/>.
/// Provides mount-scoped reactive state slots, automatic <see cref="Web3Context"/> discovery,
/// <see cref="Web3ThemeToken"/> stylesheets, and recursive child theme cascading.
/// </summary>
public abstract class Web3DeclarativeComponentBase : DeclarativeComponent, IAntdThemedComponent
{
    private readonly List<IScopedStateSlot> _stateSlots = [with(8)];
    private readonly Web3State<Web3Context?> _explicitContext;
    private readonly Web3State<string?> _ariaLabel;
    private readonly Web3State<string?> _ariaHelpText;
    private readonly Web3State<SemanticsRole?> _ariaRole;
    private readonly Web3State<bool> _ariaHidden;
    private Web3Context? _capturedContext;
    private ResolvedTheme _lastTheme;
    private StyleSheetCache? _lastCache;
    private ConfigProvider? _lastConfig;
    private bool _hasTheme;
    private ReactiveEffect? _configThemeEffect;
    private ReactiveEffect? _semanticsEffect;

    /// <summary>Initializes shared mount-scoped state tracking for declarative Ant Design Web3 components.</summary>
    protected Web3DeclarativeComponentBase()
    {
        _explicitContext = CreateState<Web3Context?>(null);
        _ariaLabel = CreateState<string?>(null);
        _ariaHelpText = CreateState<string?>(null);
        _ariaRole = CreateState<SemanticsRole?>(null);
        _ariaHidden = CreateState(false);
    }

    /// <summary>Optional explicit <see cref="ConfigProvider"/> bound to this component.</summary>
    public ConfigProvider? Config { get; set; }

    /// <summary>Optional explicit <see cref="Web3Context"/> overriding ambient <see cref="Web3ConfigProvider"/> resolution.</summary>
    public Web3Context? ExplicitWeb3Context
    {
        get => _explicitContext.Value;
        set => _explicitContext.Value = value;
    }

    /// <summary>Optional accessible name exposed to assistive technologies via <see cref="SemanticsTree"/>.</summary>
    public string? AriaLabel
    {
        get => _ariaLabel.Value;
        set => _ariaLabel.Value = value;
    }

    /// <summary>Optional accessible description/help text exposed via <see cref="SemanticsTree"/>.</summary>
    public string? AriaHelpText
    {
        get => _ariaHelpText.Value;
        set => _ariaHelpText.Value = value;
    }

    /// <summary>Optional explicit <see cref="SemanticsRole"/> overriding the component's default accessible role.</summary>
    public SemanticsRole? AriaRole
    {
        get => _ariaRole.Value;
        set => _ariaRole.Value = value;
    }

    /// <summary>When true, prunes this component's subtree from the <see cref="SemanticsTree"/> snapshot.</summary>
    public bool AriaHidden
    {
        get => _ariaHidden.Value;
        set => _ariaHidden.Value = value;
    }

    /// <summary>Active <see cref="NodeArena"/> while mounted, or <see langword="null"/> when unmounted.</summary>
    protected NodeArena? MountedArena { get; private set; }

    /// <summary>True when this component is mounted and its <see cref="WowComponent.RootNode"/> is alive.</summary>
    protected bool IsMountedAlive => MountedArena is not null && !RootNode.IsNone && MountedArena.IsAlive(RootNode);

    /// <summary>Last resolved theme applied to this component (or ambient <see cref="AntConfigContext"/> / default theme).</summary>
    protected ResolvedTheme CurrentTheme => _hasTheme
        ? _lastTheme
        : (Config is not null
            ? PeekTheme(Config)
            : (MountedArena is not null && AntConfigContext.TryGetForNode(MountedArena, RootNode) is { } ambient
                ? PeekTheme(ambient.Provider)
                : DefaultThemeCache.Value));

    /// <summary>Resolves the active <see cref="Web3Context"/> from <see cref="ExplicitWeb3Context"/> or enclosing <see cref="Web3ConfigProvider"/>.</summary>
    protected Web3Context? ResolveWeb3Context()
    {
        if (ExplicitWeb3Context is not null)
        {
            return ExplicitWeb3Context;
        }
        if (MountedArena is not null && !RootNode.IsNone && MountedArena.IsAlive(RootNode))
        {
            return Web3Context.TryGetForNode(MountedArena, RootNode) ?? _capturedContext;
        }
        return _capturedContext;
    }

    /// <summary>Resolves the active <see cref="Web3Locale"/> for this component's subtree.</summary>
    protected Web3Locale ResolveLocale()
        => ResolveWeb3Context()?.Locale ?? Web3Locale.EnUS;

    /// <summary>Allocates a mount-scoped reactive state slot safe across independent <see cref="ReactiveScheduler"/> instances.</summary>
    protected Web3State<T> CreateState<T>(T initialValue = default!)
    {
        var slot = new Web3State<T>(initialValue);
        _stateSlots.Add(slot);
        return slot;
    }

    /// <summary>Zero-node probe embedded inside the root element to capture <see cref="NodeArena"/> and mount-time <see cref="Web3Context"/>.</summary>
    protected UiNode CreateArenaProbe()
        => Ui.Component(() => new Web3ArenaProbe(OnArenaCaptured));

    /// <summary>Generates the scoped <see cref="ResolvedStyleSheet"/> for this component from <paramref name="token"/>.</summary>
    public ResolvedStyleSheet GenerateWeb3Styles(in Web3ThemeToken token)
    {
        var scopeId = IsStyleScoped ? StyleKey.ScopeId : (ushort)0;
        var css = new StyleSheetBuilder(scopeId);
        BuildWeb3Styles(css, in token);
        return css.Build();
    }

    /// <summary>Applies <paramref name="theme"/> using <see cref="Web3ThemeToken"/> and cascades to child themed components.</summary>
    public new void ApplyTheme(NodeArena arena, in ResolvedTheme theme, StyleSheetCache cache)
    {
        ArgumentNullException.ThrowIfNull(arena);
        ArgumentNullException.ThrowIfNull(cache);
        if (RootNode.IsNone || !arena.IsAlive(RootNode))
        {
            return;
        }

        _lastTheme = theme;
        _lastCache = cache;
        _lastConfig = null;
        _hasTheme = true;
        var token = Web3ThemeToken.FromAlias(theme.Alias);
        base.ApplyTheme(arena, in theme, in token, cache, GenerateWeb3Styles, componentTokenHash: 0u);
        CascadeThemeToChildren(arena, in theme, cache, config: null);
    }

    /// <summary>Applies the active theme from <paramref name="config"/> and cascades to child themed components.</summary>
    public void ApplyTheme(NodeArena arena, ConfigProvider config)
    {
        ArgumentNullException.ThrowIfNull(arena);
        ArgumentNullException.ThrowIfNull(config);
        if (RootNode.IsNone || !arena.IsAlive(RootNode))
        {
            return;
        }

        var theme = PeekTheme(config);
        _lastTheme = theme;
        _lastCache = config.StyleCache;
        _lastConfig = config;
        _hasTheme = true;
        var token = Web3ThemeToken.FromAlias(theme.Alias);
        base.ApplyTheme(arena, in theme, in token, config.StyleCache, GenerateWeb3Styles, componentTokenHash: 0u);
        CascadeThemeToChildren(arena, in theme, config.StyleCache, config);
    }

    /// <summary>Applies the most recently resolved theme (if any) to a dynamically mounted child component.</summary>
    protected void ApplyLatestThemeToChild(WowComponent? child)
    {
        if (child is null || !_hasTheme || MountedArena is not { } arena || _lastCache is not { } cache)
        {
            return;
        }
        ApplyChildTheme(child, arena, in _lastTheme, cache, _lastConfig);
    }

    void IAntdThemedComponent.ApplyTheme(NodeArena arena, in ResolvedTheme theme, StyleSheetCache cache)
        => ApplyTheme(arena, in theme, cache);

    void IAntdThemedComponent.ApplyTheme(NodeArena arena, ConfigProvider config)
        => ApplyTheme(arena, config);

    /// <summary>Populates CSS-in-C# rules evaluated against <see cref="Web3ThemeToken"/>.</summary>
    protected abstract void BuildWeb3Styles(StyleSheetBuilder css, in Web3ThemeToken token);

    /// <summary>Builds the declarative <see cref="UiNode"/> tree after mount-scoped state slots are attached.</summary>
    protected abstract UiNode RenderWeb3();

    /// <summary>Optional hook for subclasses to cascade theme updates to embedded child components (e.g. <see cref="AntQRCode"/>).</summary>
    protected virtual void OnCascadeChildThemes(NodeArena arena, in ResolvedTheme theme, StyleSheetCache cache, ConfigProvider? config)
    {
    }

    /// <summary>Optional hook invoked inside <see cref="OnMounted"/> after arena and ambient context are attached.</summary>
    protected virtual void OnWeb3Mounted(NodeArena arena)
    {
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
        if (node.IsNone || !arena.IsAlive(node))
        {
            return;
        }

        var explicitRole = AriaRole;
        var explicitLabel = AriaLabel;
        var explicitHelp = AriaHelpText;
        var explicitHidden = AriaHidden;

        SemanticsTree.SetSemantics(
            arena,
            node,
            role: explicitRole ?? role,
            name: explicitLabel ?? name,
            value: value,
            helpText: explicitHelp ?? helpText,
            isEnabled: isEnabled,
            isFocusable: isFocusable,
            isFocused: isFocused,
            isChecked: isChecked,
            isHidden: explicitHidden ? true : isHidden);
    }

    /// <summary>
    /// Synchronizes this component's accessibility metadata into <see cref="SemanticsTree"/>.
    /// Executed reactively via a mount-scoped <see cref="ReactiveEffect"/> while mounted.
    /// </summary>
    protected virtual void SyncSemantics(NodeArena arena, NodeId rootNode)
    {
        if (rootNode.IsNone || !arena.IsAlive(rootNode))
        {
            return;
        }

        var explicitRole = AriaRole;
        var explicitLabel = AriaLabel;
        var explicitHelp = AriaHelpText;
        var explicitHidden = AriaHidden;
        if (!explicitRole.HasValue && explicitLabel is null && explicitHelp is null && !explicitHidden)
        {
            return;
        }

        if (SemanticsTree.TryGetOverride(arena, rootNode, out var existing))
        {
            var merged = existing with
            {
                Role = explicitRole ?? existing.Role,
                Name = explicitLabel ?? existing.Name,
                HelpText = explicitHelp ?? existing.HelpText,
                IsHidden = explicitHidden ? true : existing.IsHidden
            };
            SemanticsTree.SetSemantics(arena, rootNode, in merged);
        }
        else
        {
            ApplyRootSemantics(arena, rootNode);
        }
    }

    /// <inheritdoc />
    protected sealed override void BuildStyles(StyleSheetBuilder css, in AliasToken token)
    {
        var web3Token = Web3ThemeToken.FromAlias(in token);
        BuildWeb3Styles(css, in web3Token);
    }

    /// <inheritdoc />
    protected sealed override UiNode Render()
    {
        var scheduler = ReactiveScheduler.Current;
        for (var i = 0; i < _stateSlots.Count; i++)
        {
            _stateSlots[i].Attach(scheduler);
        }
        return RenderWeb3();
    }

    /// <inheritdoc />
    protected override void OnMounted()
    {
        base.OnMounted();
        if (MountedArena is { } arena && !RootNode.IsNone && arena.IsAlive(RootNode))
        {
            var scoped = Web3Context.TryGetForNode(arena, RootNode);
            if (scoped is not null)
            {
                _capturedContext = scoped;
            }

            BindConfigTheme(arena, RootNode);
            OnWeb3Mounted(arena);
            BindSemantics(arena, RootNode);
        }
    }

    /// <inheritdoc />
    protected override void OnUnmounting()
    {
        _semanticsEffect?.Dispose();
        _semanticsEffect = null;
        _configThemeEffect?.Dispose();
        _configThemeEffect = null;

        for (var i = 0; i < _stateSlots.Count; i++)
        {
            _stateSlots[i].Detach();
        }

        _capturedContext = null;
        _lastCache = null;
        _lastConfig = null;
        _hasTheme = false;
        MountedArena = null;
        base.OnUnmounting();
    }

    /// <inheritdoc />
    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _semanticsEffect?.Dispose();
            _semanticsEffect = null;
            _configThemeEffect?.Dispose();
            _configThemeEffect = null;
        }
        base.Dispose(disposing);
    }

    /// <summary>Applies <paramref name="theme"/> or <paramref name="config"/> to an optional child component.</summary>
    protected static void ApplyChildTheme(
        WowComponent? child,
        NodeArena arena,
        in ResolvedTheme theme,
        StyleSheetCache cache,
        ConfigProvider? config)
    {
        if (child is null || child.RootNode.IsNone || !arena.IsAlive(child.RootNode))
        {
            return;
        }

        if (child is IAntdThemedComponent themed)
        {
            if (config is not null)
            {
                themed.ApplyTheme(arena, config);
            }
            else
            {
                themed.ApplyTheme(arena, in theme, cache);
            }
        }
    }

    private void OnArenaCaptured(NodeArena arena)
    {
        MountedArena = arena;
        _capturedContext ??= Web3Context.TryGetCurrent(arena);
    }

    private void CascadeThemeToChildren(NodeArena arena, in ResolvedTheme theme, StyleSheetCache cache, ConfigProvider? config)
    {
        var children = MountedChildren;
        for (var i = 0; i < children.Count; i++)
        {
            ApplyChildTheme(children[i], arena, in theme, cache, config);
        }
        OnCascadeChildThemes(arena, in theme, cache, config);
    }

    private void BindSemantics(NodeArena arena, NodeId rootNode)
    {
        _semanticsEffect?.Dispose();
        _semanticsEffect = new ReactiveEffect(() =>
        {
            if (!arena.IsAlive(rootNode))
            {
                return;
            }

            SyncSemantics(arena, rootNode);
        }, ReactiveScheduler.Current);
    }

    private void BindConfigTheme(NodeArena arena, NodeId rootNode)
    {
        var cfg = Config ?? AntConfigContext.TryGetForNode(arena, rootNode)?.Provider;
        if (cfg is null)
        {
            if (!_hasTheme)
            {
                if (ThemeAmbient.TryGet(arena, out var ambientTheme, out var ambientCache) && ambientCache is not null)
                {
                    ApplyTheme(arena, in ambientTheme, ambientCache);
                }
                else
                {
                    var fallback = DefaultThemeCache.Value;
                    ApplyTheme(arena, in fallback, new StyleSheetCache());
                }
            }
            return;
        }

        var themeScheduler = ResolveThemeScheduler(cfg);
        var targetScheduler = ReactiveScheduler.Current;
        _configThemeEffect?.Dispose();
        if (!themeScheduler.CheckAccess())
        {
            var snapshot = PeekTheme(cfg);
            _lastTheme = snapshot;
            _lastCache = cfg.StyleCache;
            _lastConfig = cfg;
            _hasTheme = true;
            var token = Web3ThemeToken.FromAlias(snapshot.Alias);
            base.ApplyTheme(arena, in snapshot, in token, cfg.StyleCache, GenerateWeb3Styles, componentTokenHash: 0u);
            CascadeThemeToChildren(arena, in snapshot, cfg.StyleCache, cfg);
            return;
        }
        if (!ReferenceEquals(themeScheduler, targetScheduler) && !_hasTheme)
        {
            var snapshot = PeekTheme(cfg);
            _lastTheme = snapshot;
            _lastCache = cfg.StyleCache;
            _lastConfig = cfg;
            _hasTheme = true;
            var token = Web3ThemeToken.FromAlias(snapshot.Alias);
            base.ApplyTheme(arena, in snapshot, in token, cfg.StyleCache, GenerateWeb3Styles, componentTokenHash: 0u);
            CascadeThemeToChildren(arena, in snapshot, cfg.StyleCache, cfg);
        }
        _configThemeEffect = new ReactiveEffect(() =>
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
                    _lastTheme = nextTheme;
                    _lastCache = cfg.StyleCache;
                    _lastConfig = cfg;
                    _hasTheme = true;
                    var token = Web3ThemeToken.FromAlias(nextTheme.Alias);
                    base.ApplyTheme(arena, in nextTheme, in token, cfg.StyleCache, GenerateWeb3Styles, componentTokenHash: 0u);
                    CascadeThemeToChildren(arena, in nextTheme, cfg.StyleCache, cfg);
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
                        _lastTheme = nextTheme;
                        _lastCache = cfg.StyleCache;
                        _lastConfig = cfg;
                        _hasTheme = true;
                        var token = Web3ThemeToken.FromAlias(nextTheme.Alias);
                        base.ApplyTheme(arena, in nextTheme, in token, cfg.StyleCache, GenerateWeb3Styles, componentTokenHash: 0u);
                        CascadeThemeToChildren(arena, in nextTheme, cfg.StyleCache, cfg);
                        return 0;
                    });
                });
            }
        }, themeScheduler);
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

    private interface IScopedStateSlot
    {
        void Attach(ReactiveScheduler scheduler);
        void Detach();
    }

    /// <summary>Mount-scoped reactive state cell backed by a plain field while detached and a <see cref="Signal{T}"/> while mounted.</summary>
    protected sealed class Web3State<T> : IScopedStateSlot
    {
        private T _value;
        private Signal<T>? _signal;

        internal Web3State(T initialValue) => _value = initialValue;

        /// <summary>Gets or sets the current reactive value.</summary>
        public T Value
        {
            get => _signal is not null ? _signal.Value : _value;
            set
            {
                _value = value;
                if (_signal is not null)
                {
                    _signal.Value = value;
                }
            }
        }

        /// <summary>Reads the current value without registering a reactive tracking dependency.</summary>
        public T Peek() => _signal is not null ? _signal.Peek() : _value;

        void IScopedStateSlot.Attach(ReactiveScheduler scheduler)
            => _signal = new Signal<T>(_value, scheduler);

        void IScopedStateSlot.Detach()
            => _signal = null;
    }

    private sealed class Web3ArenaProbe(Action<NodeArena> onBuilt) : WowComponent
    {
        protected override NodeId Build(ref ComponentMountContext ctx, ref DisposableBag disposables)
        {
            onBuilt(ctx.Arena);
            return NodeId.None;
        }
    }

    private static class DefaultThemeCache
    {
        public static readonly ResolvedTheme Value = ThemeEngine.Resolve();
    }
}
