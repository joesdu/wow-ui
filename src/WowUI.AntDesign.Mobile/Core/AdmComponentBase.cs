using WowUI.Controls;
using WowUI.Core;
using WowUI.Layout;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.AntDesign.Mobile;

/// <summary>
/// Common contract implemented by both pure C# (<see cref="AdmComponentBase"/>) and Roslyn-compiled
/// <c>.wowui</c> (<see cref="AdmWowComponentBase"/>) Ant Design Mobile v5 components.
/// </summary>
public interface IAdmComponent
{
    /// <summary>Optional explicit <see cref="AdmConfigContext"/> overriding ambient provider inheritance.</summary>
    AdmConfigContext? Config { get; set; }

    /// <summary>Optional accessible name override published to <see cref="SemanticsTree"/>.</summary>
    string? AriaLabel { get; set; }

    /// <summary>Optional accessible description/help text override published to <see cref="SemanticsTree"/>.</summary>
    string? AriaHelpText { get; set; }

    /// <summary>Optional accessible role override published to <see cref="SemanticsTree"/>.</summary>
    SemanticsRole? AriaRole { get; set; }

    /// <summary>When true, hides this component and its subtree from <see cref="SemanticsTree"/> snapshots.</summary>
    bool AriaHidden { get; set; }

    /// <summary>Optional custom space-separated CSS class names appended to the root element.</summary>
    string? ClassName { get; set; }

    /// <summary>Optional per-instance <see cref="AdmThemeTokenPatch"/> overrides.</summary>
    AdmThemeTokenPatch TokenPatch { get; set; }

    /// <summary>Scoped style key identifying this component's compiled stylesheet.</summary>
    ComponentStyleKey EffectiveStyleKey { get; }

    /// <summary>Compiles or retrieves the cached mobile stylesheet for <paramref name="theme"/> and resolves this subtree.</summary>
    void ApplyTheme(NodeArena arena, in ResolvedTheme theme, StyleSheetCache cache);
}

/// <summary>
/// Base class for pure C# declarative Ant Design Mobile v5 components built on <see cref="DeclarativeComponent"/>
/// and <see cref="UiChildrenBuilder"/>. Provides <see cref="AdmConfigContext"/> resolution, <see cref="AdmThemeToken"/>
/// stylesheet compilation/caching, <see cref="SemanticsTree"/> accessibility helpers, and zero-leak unmount cleanup
/// without adding any extra wrapper or probe nodes to <see cref="NodeArena"/>.
/// </summary>
public abstract class AdmComponentBase : DeclarativeComponent, IAdmComponent
{
    private AdmConfigContext? _resolvedConfig;
    private NodeArena? _mountedArena;
    private SemanticsRole? _defaultAriaRole;
    private Func<string?>? _defaultAriaNameGetter;
    private Func<string?>? _ariaValueGetter;
    private Func<bool?>? _ariaCheckedGetter;
    private Func<bool?>? _ariaEnabledGetter;
    private Func<string?>? _ariaHelpTextGetter;
    private Func<bool?>? _ariaHiddenGetter;
    private DisposableBag _rootDisposables;

    /// <inheritdoc />
    public AdmConfigContext? Config { get; set; }

    /// <inheritdoc />
    public string? AriaLabel { get; set; }

    /// <inheritdoc />
    public string? AriaHelpText { get; set; }

    /// <inheritdoc />
    public SemanticsRole? AriaRole { get; set; }

    /// <inheritdoc />
    public bool AriaHidden { get; set; }

    /// <inheritdoc />
    public string? ClassName { get; set; }

    /// <inheritdoc />
    public AdmThemeTokenPatch TokenPatch { get; set; }

    /// <inheritdoc />
    public ComponentStyleKey EffectiveStyleKey => StyleKey;

    /// <summary>Active <see cref="AdmConfigContext"/> resolved from <see cref="Config"/>, ambient provider, or defaults.</summary>
    protected AdmConfigContext ResolvedConfig => _resolvedConfig ?? AdmConfigContext.Resolve(Config, _mountedArena);

    /// <summary>Currently active <see cref="AdmThemeToken"/> derived from <see cref="ResolvedConfig"/> and <see cref="TokenPatch"/>.</summary>
    protected AdmThemeToken CurrentToken
    {
        get
        {
            var cfg = ResolvedConfig;
            var alias = cfg.Theme.Alias;
            var patch = TokenPatch.HasAnyOverride ? TokenPatch : cfg.TokenPatch;
            return AdmThemeToken.FromAlias(in alias, in patch);
        }
    }

    /// <summary>Most recently mounted <see cref="NodeArena"/>, or <see langword="null"/> when unmounted.</summary>
    protected NodeArena? MountedArena => _mountedArena;

    /// <summary>Populates Ant Design Mobile v5 CSS-in-C# rules evaluated against <paramref name="token"/>.</summary>
    protected virtual void BuildAdmStyles(StyleSheetBuilder css, in AdmThemeToken token)
    {
    }

    /// <inheritdoc />
    protected override void BuildStyles(StyleSheetBuilder css, in AliasToken token)
    {
        var mobileToken = AdmThemeToken.FromAlias(in token);
        BuildAdmStyles(css, in mobileToken);
    }

    /// <summary>Builds a compiled <see cref="ResolvedStyleSheet"/> for an <see cref="AdmThemeToken"/>.</summary>
    public ResolvedStyleSheet GenerateAdmStyles(in AdmThemeToken token)
    {
        var scopeId = IsStyleScoped ? StyleKey.ScopeId : (ushort)0;
        var css = new StyleSheetBuilder(scopeId);
        BuildAdmStyles(css, in token);
        return css.Build();
    }

    /// <summary>
    /// Applies this component's <see cref="AdmThemeToken"/> stylesheet via <paramref name="cache"/> and resolves
    /// styles across <see cref="WowComponent.RootNode"/>.
    /// </summary>
    public new void ApplyTheme(NodeArena arena, in ResolvedTheme theme, StyleSheetCache cache)
    {
        ArgumentNullException.ThrowIfNull(arena);
        ArgumentNullException.ThrowIfNull(cache);

        var cfg = ResolvedConfig;
        var patch = TokenPatch.HasAnyOverride ? TokenPatch : cfg.TokenPatch;
        var alias = theme.Alias;
        var token = AdmThemeToken.FromAlias(in alias, in patch);
        var patchHash = patch.HasAnyOverride ? patch.GetHash() : 0u;
        ApplyTheme(arena, in theme, in token, cache, GenerateAdmStyles, patchHash);
    }

    /// <summary>
    /// Configures the root <see cref="UiElement"/> returned by <see cref="DeclarativeComponent.Render"/> to capture
    /// the mounting <see cref="NodeArena"/> with zero extra arena nodes, apply <see cref="ClassName"/>, register the
    /// component's scoped stylesheet, and publish reactive <see cref="SemanticsTree"/> accessibility metadata.
    /// </summary>
    protected UiElement ConfigureRoot(
        UiElement root,
        SemanticsRole? defaultRole = null,
        Func<string?>? defaultNameGetter = null,
        Func<string?>? valueGetter = null,
        Func<bool?>? checkedGetter = null,
        Func<bool?>? enabledGetter = null,
        Func<string?>? helpTextGetter = null,
        Func<bool?>? hiddenGetter = null)
    {
        ArgumentNullException.ThrowIfNull(root);
        _resolvedConfig = AdmConfigContext.Resolve(Config);
        _defaultAriaRole = defaultRole;
        _defaultAriaNameGetter = defaultNameGetter;
        _ariaValueGetter = valueGetter;
        _ariaCheckedGetter = checkedGetter;
        _ariaEnabledGetter = enabledGetter;
        _ariaHelpTextGetter = helpTextGetter;
        _ariaHiddenGetter = hiddenGetter;

        if (!string.IsNullOrWhiteSpace(ClassName))
        {
            root.Class(ClassName);
        }

        // Zero-node arena capture probe: captures ctx.Arena during mount and returns NodeId.None so zero
        // extra nodes are added to NodeArena, preserving exact child counts on every element tag.
        root.Child(Ui.Component(() => new ArenaCaptureProbe(this)));
        return root;
    }

    /// <summary>Applies <see cref="SemanticsTree"/> overrides to <paramref name="node"/> honoring <see cref="AriaLabel"/>, <see cref="AriaHelpText"/>, <see cref="AriaRole"/>, and <see cref="AriaHidden"/>.</summary>
    protected void ApplyAccessibility(
        NodeArena arena,
        NodeId node,
        SemanticsRole? defaultRole = null,
        string? defaultName = null,
        string? value = null,
        bool? isChecked = null,
        bool? isEnabled = null,
        string? helpText = null,
        bool? isHidden = null)
    {
        if (!arena.IsAlive(node))
        {
            return;
        }

        var role = AriaRole ?? defaultRole;
        var name = AriaLabel ?? defaultName;
        var effectiveHelpText = AriaHelpText ?? helpText;
        bool? hidden = AriaHidden ? true : isHidden;

        if (role.HasValue || name is not null || value is not null || isChecked.HasValue || isEnabled.HasValue || hidden.HasValue || effectiveHelpText is not null)
        {
            SemanticsTree.SetSemantics(
                arena,
                node,
                role: role,
                name: name,
                value: value,
                helpText: effectiveHelpText,
                isEnabled: isEnabled,
                isChecked: isChecked,
                isHidden: hidden);
        }
    }

    /// <summary>Hook invoked once <see cref="NodeArena"/> and <see cref="WowComponent.RootNode"/> are live during mount.</summary>
    protected virtual void OnRootMounted(NodeArena arena, NodeId rootNode, ref DisposableBag disposables)
    {
    }

    /// <inheritdoc />
    protected override void OnMounted()
    {
        base.OnMounted();
        var arena = _mountedArena;
        var rootNode = RootNode;
        if (arena is null || rootNode.IsNone || !arena.IsAlive(rootNode))
        {
            return;
        }

        var cfg = AdmConfigContext.Resolve(Config, arena, rootNode);
        _resolvedConfig = cfg;
        var scheduler = ReactiveScheduler.Current;

        _rootDisposables.Add(new ReactiveEffect(() =>
        {
            if (!arena.IsAlive(rootNode))
            {
                return;
            }

            ApplyAccessibility(
                arena,
                rootNode,
                _defaultAriaRole,
                _defaultAriaNameGetter?.Invoke(),
                _ariaValueGetter?.Invoke(),
                _ariaCheckedGetter?.Invoke(),
                _ariaEnabledGetter?.Invoke(),
                _ariaHelpTextGetter?.Invoke(),
                _ariaHiddenGetter?.Invoke());
        }, scheduler));

        if (ReferenceEquals(cfg.ThemeSignal.Scheduler, scheduler))
        {
            _rootDisposables.Add(new ReactiveEffect(() =>
            {
                var theme = cfg.ThemeSignal.Value;
                _ = cfg.TokenPatchSignal.Value;
                if (!arena.IsAlive(rootNode))
                {
                    return;
                }

                ApplyTheme(arena, in theme, cfg.StyleCache);
            }, scheduler));
        }
        else if (arena.IsAlive(rootNode))
        {
            var theme = cfg.ThemeSignal.Peek();
            ApplyTheme(arena, in theme, cfg.StyleCache);
        }

        OnRootMounted(arena, rootNode, ref _rootDisposables);
    }

    /// <inheritdoc />
    protected override void OnUnmounting()
    {
        try
        {
            base.OnUnmounting();
        }
        finally
        {
            CleanupRootState();
        }
    }

    /// <inheritdoc />
    protected override void Dispose(bool disposing)
    {
        try
        {
            base.Dispose(disposing);
        }
        finally
        {
            if (disposing)
            {
                CleanupRootState();
            }
        }
    }

    private void CleanupRootState()
    {
        try
        {
            _rootDisposables.Dispose();
        }
        finally
        {
            _mountedArena = null;
            _resolvedConfig = null;
            _defaultAriaNameGetter = null;
            _ariaValueGetter = null;
            _ariaCheckedGetter = null;
            _ariaEnabledGetter = null;
            _ariaHelpTextGetter = null;
            _ariaHiddenGetter = null;
        }
    }

    private sealed class ArenaCaptureProbe(AdmComponentBase owner) : WowComponent
    {
        protected override NodeId Build(ref ComponentMountContext ctx, ref DisposableBag disposables)
        {
            owner._mountedArena = ctx.Arena;
            owner._resolvedConfig = AdmConfigContext.Resolve(owner.Config, ctx.Arena);
            return NodeId.None;
        }
    }
}

/// <summary>
/// Base class for Roslyn-compiled <c>.wowui</c> Ant Design Mobile v5 components (<c>@inherits AdmWowComponentBase</c>).
/// Shares the exact same <see cref="AdmConfigContext"/>, <see cref="AdmThemeToken"/>, <see cref="SemanticsTree"/>,
/// and zero-leak lifecycle contract as <see cref="AdmComponentBase"/>.
/// </summary>
public abstract class AdmWowComponentBase : WowComponent, IAdmComponent
{
    private AdmConfigContext? _resolvedConfig;
    private NodeArena? _mountedArena;
    private NodeId _liveRoot = NodeId.None;

    /// <inheritdoc />
    public AdmConfigContext? Config { get; set; }

    /// <inheritdoc />
    public string? AriaLabel { get; set; }

    /// <inheritdoc />
    public string? AriaHelpText { get; set; }

    /// <inheritdoc />
    public SemanticsRole? AriaRole { get; set; }

    /// <inheritdoc />
    public bool AriaHidden { get; set; }

    /// <inheritdoc />
    public string? ClassName { get; set; }

    /// <inheritdoc />
    public AdmThemeTokenPatch TokenPatch { get; set; }

    /// <summary>Most recently compiled and applied scoped stylesheet for this component instance.</summary>
    public ResolvedStyleSheet? ActiveStyleSheet { get; protected set; }

    /// <inheritdoc />
    public abstract ComponentStyleKey EffectiveStyleKey { get; }

    /// <summary>Active <see cref="AdmConfigContext"/> resolved from <see cref="Config"/>, ambient provider, or defaults.</summary>
    protected AdmConfigContext ResolvedConfig => _resolvedConfig ?? AdmConfigContext.Resolve(Config, _mountedArena);

    /// <summary>Currently active <see cref="AdmThemeToken"/> derived from <see cref="ResolvedConfig"/> and <see cref="TokenPatch"/>.</summary>
    protected AdmThemeToken CurrentToken
    {
        get
        {
            var cfg = ResolvedConfig;
            var alias = cfg.Theme.Alias;
            var patch = TokenPatch.HasAnyOverride ? TokenPatch : cfg.TokenPatch;
            return AdmThemeToken.FromAlias(in alias, in patch);
        }
    }

    /// <summary>Most recently mounted <see cref="NodeArena"/>, or <see langword="null"/> when unmounted.</summary>
    protected NodeArena? MountedArena => _mountedArena;

    /// <summary>Live root node handle available both during <c>OnBuilt</c> and after <see cref="WowComponent.Mount(NodeArena, NodeId)"/> completes.</summary>
    protected NodeId ActiveRootNode => !RootNode.IsNone ? RootNode : _liveRoot;

    /// <inheritdoc />
    public abstract void ApplyTheme(NodeArena arena, in ResolvedTheme theme, StyleSheetCache cache);

    /// <summary>
    /// Captures the mounting <see cref="NodeArena"/> and resolves <see cref="ResolvedConfig"/> during
    /// <c>OnBuilding</c> before template <c>@if</c>/<c>@for</c> branches and reactive bindings evaluate.
    /// </summary>
    protected void CaptureBuildContext(NodeArena arena)
    {
        ArgumentNullException.ThrowIfNull(arena);
        _mountedArena = arena;
        _resolvedConfig = AdmConfigContext.Resolve(Config, arena);
    }

    /// <summary>
    /// Captures mount context, appends optional <see cref="ClassName"/> classes, installs root <see cref="SemanticsTree"/>
    /// metadata, and subscribes to ambient theme updates with automatic disposal on unmount.
    /// </summary>
    protected void InitializeAdmRoot(
        NodeArena arena,
        NodeId rootNode,
        ref DisposableBag disposables,
        SemanticsRole? defaultRole = null,
        Func<string?>? defaultNameGetter = null,
        Func<string?>? valueGetter = null,
        Func<bool?>? checkedGetter = null,
        Func<bool?>? enabledGetter = null,
        Func<string?>? helpTextGetter = null,
        Func<bool?>? hiddenGetter = null)
    {
        ArgumentNullException.ThrowIfNull(arena);
        _mountedArena = arena;
        _liveRoot = rootNode;
        var cfg = AdmConfigContext.Resolve(Config, arena, rootNode);
        _resolvedConfig = cfg;

        if (!string.IsNullOrWhiteSpace(ClassName) && arena.IsAlive(rootNode))
        {
            var parts = ClassName.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            for (var i = 0; i < parts.Length; i++)
            {
                arena.ToggleClass(rootNode, CssAtomRegistry.Intern(parts[i]), true);
            }
        }

        var scheduler = ReactiveScheduler.Current;
        disposables.Add(new ReactiveEffect(() =>
        {
            if (!arena.IsAlive(rootNode))
            {
                return;
            }

            ApplyAccessibility(
                arena,
                rootNode,
                defaultRole,
                defaultNameGetter?.Invoke(),
                valueGetter?.Invoke(),
                checkedGetter?.Invoke(),
                enabledGetter?.Invoke(),
                helpTextGetter?.Invoke(),
                hiddenGetter?.Invoke());
        }, scheduler));

        if (ReferenceEquals(cfg.ThemeSignal.Scheduler, scheduler))
        {
            disposables.Add(new ReactiveEffect(() =>
            {
                var theme = cfg.ThemeSignal.Value;
                _ = cfg.TokenPatchSignal.Value;
                if (!arena.IsAlive(rootNode))
                {
                    return;
                }

                ApplyTheme(arena, in theme, cfg.StyleCache);
            }, scheduler));
        }
        else if (arena.IsAlive(rootNode))
        {
            var theme = cfg.ThemeSignal.Peek();
            ApplyTheme(arena, in theme, cfg.StyleCache);
        }

        disposables.Add(new ActionDisposable(() =>
        {
            _mountedArena = null;
            _resolvedConfig = null;
            _liveRoot = NodeId.None;
        }));
    }

    /// <summary>Applies <see cref="SemanticsTree"/> overrides to <paramref name="node"/> honoring <see cref="AriaLabel"/>, <see cref="AriaHelpText"/>, <see cref="AriaRole"/>, and <see cref="AriaHidden"/>.</summary>
    protected void ApplyAccessibility(
        NodeArena arena,
        NodeId node,
        SemanticsRole? defaultRole = null,
        string? defaultName = null,
        string? value = null,
        bool? isChecked = null,
        bool? isEnabled = null,
        string? helpText = null,
        bool? isHidden = null)
    {
        if (!arena.IsAlive(node))
        {
            return;
        }

        var role = AriaRole ?? defaultRole;
        var name = AriaLabel ?? defaultName;
        var effectiveHelpText = AriaHelpText ?? helpText;
        bool? hidden = AriaHidden ? true : isHidden;

        if (role.HasValue || name is not null || value is not null || isChecked.HasValue || isEnabled.HasValue || hidden.HasValue || effectiveHelpText is not null)
        {
            SemanticsTree.SetSemantics(
                arena,
                node,
                role: role,
                name: name,
                value: value,
                helpText: effectiveHelpText,
                isEnabled: isEnabled,
                isChecked: isChecked,
                isHidden: hidden);
        }
    }

    /// <summary>Resolves the effective <see cref="AdmThemeToken"/> and patch hash for <paramref name="theme"/>.</summary>
    protected AdmThemeToken ResolveThemeToken(in ResolvedTheme theme, out uint patchHash)
    {
        var cfg = ResolvedConfig;
        var patch = TokenPatch.HasAnyOverride ? TokenPatch : cfg.TokenPatch;
        var alias = theme.Alias;
        patchHash = patch.HasAnyOverride ? patch.GetHash() : 0u;
        return AdmThemeToken.FromAlias(in alias, in patch);
    }

    /// <inheritdoc />
    protected override void OnMounted()
    {
        base.OnMounted();
        var arena = _mountedArena;
        var root = RootNode;
        if (arena is null || root.IsNone || !arena.IsAlive(root))
        {
            return;
        }

        // Always re-apply once RootNode is live so source-generated RegisterGeneratedStyleSheet
        // executes ApplyExtendedLayoutTree(arena, RootNode, in token) (which skips while RootNode.IsNone in OnBuilt).
        var ancestorCfg = AdmConfigContext.Resolve(Config, arena, root);
        _resolvedConfig = ancestorCfg;
        var theme = ancestorCfg.Theme;
        ApplyTheme(arena, in theme, ancestorCfg.StyleCache);
    }

    /// <inheritdoc />
    protected override void OnUnmounting()
    {
        base.OnUnmounting();
        _mountedArena = null;
        _resolvedConfig = null;
    }

    /// <inheritdoc />
    protected override void Dispose(bool disposing)
    {
        try
        {
            base.Dispose(disposing);
        }
        finally
        {
            if (disposing)
            {
                _mountedArena = null;
                _resolvedConfig = null;
            }
        }
    }
}
