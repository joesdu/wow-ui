using WowUI.AntDesign;
using WowUI.Controls;
using WowUI.Core;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.AntDesign.X;

/// <summary>
/// Shared zero-reflection base class for <c>.wowui</c>-authored Ant Design X components that integrates
/// with ambient <see cref="XConfigContext"/>, <see cref="XThemeToken"/>, and <see cref="XProvider"/> theme switching.
/// </summary>
public abstract class XComponentBase : AntComponentBase
{
    private ReactiveEffect? _xContextThemeEffect;
    private bool _pendingXThemeBind;

    /// <summary>Most recently resolved <see cref="XThemeToken"/> for this component.</summary>
    protected XThemeToken CurrentXToken
    {
        get
        {
            if (MountedArena is { } arena)
            {
                var xCtx = XConfigContext.TryGetForNode(arena, RootNode);
                if (xCtx is not null)
                {
                    return xCtx.ResolveXToken();
                }
            }
            return XThemeToken.FromAlias(CurrentTheme.Alias);
        }
    }

    /// <summary>Ambient <see cref="XLocale"/> resolved from the nearest enclosing <see cref="XProvider"/>.</summary>
    protected XLocale AmbientLocale => XConfigContext.GetLocale(MountedArena, RootNode);

    /// <summary>Resolves the nearest enclosing <see cref="XConfigContext"/> for this component's subtree.</summary>
    protected XConfigContext? ResolveAmbientXContext()
        => MountedArena is { } arena ? XConfigContext.TryGetForNode(arena, RootNode) : null;

    /// <summary>Resolves the active <see cref="XThemeToken"/> and patch hash for stylesheet registration.</summary>
    protected XThemeToken ResolveXToken(in ResolvedTheme theme, out uint patchHash)
    {
        var xCtx = ResolveAmbientXContext();
        var patch = xCtx?.XTokenPatch ?? default;
        patchHash = patch.GetHash();
        return XThemeToken.FromAlias(theme.Alias, in patch);
    }

    /// <summary>Binds reactive theme &amp; <see cref="XThemeTokenPatch"/> updates from explicit <see cref="AntComponentBase.Config"/> or enclosing <see cref="XProvider"/>.</summary>
    protected void BindXThemeIfPresent(NodeArena arena, NodeId rootNode, ref DisposableBag disposables)
    {
        if (Config is null)
        {
            var xCtx = XConfigContext.TryGetForNode(arena, rootNode);
            if (xCtx is not null)
            {
                Config = xCtx.Provider;
            }
        }

        BindConfigThemeIfPresent(arena, rootNode, ref disposables);

        if (!RootNode.IsNone)
        {
            var effect = CreateXPatchEffect(arena, RootNode);
            if (effect is not null)
            {
                disposables.Add(effect);
            }
            return;
        }

        _pendingXThemeBind = true;
        disposables.Add(new ActionDisposable(() =>
        {
            _pendingXThemeBind = false;
            _xContextThemeEffect?.Dispose();
            _xContextThemeEffect = null;
        }));
    }

    /// <inheritdoc />
    protected override void OnMounted()
    {
        if (MountedArena is { } arena && !RootNode.IsNone && arena.IsAlive(RootNode))
        {
            if (Config is null && XConfigContext.TryGetForNode(arena, RootNode) is { } xCtx)
            {
                Config = xCtx.Provider;
            }
        }

        base.OnMounted();

        if (_pendingXThemeBind && MountedArena is { } mountedArena && !RootNode.IsNone && mountedArena.IsAlive(RootNode))
        {
            _pendingXThemeBind = false;
            _xContextThemeEffect?.Dispose();
            _xContextThemeEffect = CreateXPatchEffect(mountedArena, RootNode);
        }
    }

    private ReactiveEffect? CreateXPatchEffect(NodeArena arena, NodeId rootNode)
    {
        var xCtx = XConfigContext.TryGetForNode(arena, rootNode);
        if (xCtx is null)
        {
            return null;
        }

        return new ReactiveEffect(() =>
        {
            _ = xCtx.XTokenPatchSignal.Value;
            if (!arena.IsAlive(rootNode))
            {
                return;
            }
            _ = ReactiveScheduler.RunUntracked(() =>
            {
                var theme = XConfigContext.PeekTheme(xCtx.Provider);
                RegisterThemeCascade(arena, in theme, xCtx.Provider.StyleCache, xCtx.Provider);
                StyleResolver.ResolveTree(arena, rootNode);
                return 0;
            });
        }, ReactiveScheduler.Current);
    }
}

/// <summary>
/// Shared zero-reflection base class for pure C# <see cref="DeclarativeComponent"/> Ant Design X components
/// with automatic <see cref="XProvider"/> theme discovery, <see cref="XThemeToken"/> scoped stylesheets,
/// and <see cref="IAntdThemedComponent"/> cascading support.
/// </summary>
public abstract class XDeclarativeComponentBase : DeclarativeComponent, IAntdThemedComponent
{
    private NodeArena? _arena;
    private ResolvedTheme _lastTheme;
    private bool _hasTheme;
    private ReactiveEffect? _themeEffect;

    /// <summary>Optional explicit <see cref="ConfigProvider"/> overriding ambient <see cref="XProvider"/> theme lookup.</summary>
    public ConfigProvider? Config { get; set; }

    /// <summary>Active <see cref="NodeArena"/> while mounted, or <see langword="null"/> when unmounted.</summary>
    protected NodeArena? MountedArena => _arena;

    /// <summary>True while this component is mounted and its root node is alive.</summary>
    protected bool IsMountedAlive => _arena is not null && !RootNode.IsNone && _arena.IsAlive(RootNode);

    /// <summary>Resolves the nearest enclosing <see cref="XConfigContext"/> for this component's subtree.</summary>
    protected XConfigContext? ResolveAmbientXContext()
        => _arena is not null ? XConfigContext.TryGetForNode(_arena, RootNode) : null;

    /// <summary>Ambient <see cref="XLocale"/> from the nearest enclosing <see cref="XProvider"/> (or <see cref="XLocale.EnUS"/>).</summary>
    protected XLocale AmbientLocale => XConfigContext.GetLocale(_arena, RootNode);

    /// <summary>Current resolved <see cref="XThemeToken"/> for this component.</summary>
    protected XThemeToken CurrentXToken
    {
        get
        {
            if (_arena is not null && XConfigContext.TryGetForNode(_arena, RootNode) is { } xCtx)
            {
                return xCtx.ResolveXToken();
            }
            if (_hasTheme)
            {
                return XThemeToken.FromAlias(_lastTheme.Alias);
            }
            if (Config is not null)
            {
                return XThemeToken.FromAlias(XConfigContext.PeekTheme(Config).Alias);
            }
            return XThemeToken.FromAlias(DefaultThemeCache.Value.Alias);
        }
    }

    /// <summary>Populates CSS-in-C# rules evaluated against an Ant Design X <see cref="XThemeToken"/>.</summary>
    protected virtual void BuildXStyles(StyleSheetBuilder css, in XThemeToken token)
    {
    }

    /// <summary>Generates a scoped <see cref="ResolvedStyleSheet"/> for <paramref name="token"/>.</summary>
    public ResolvedStyleSheet GenerateXStyles(in XThemeToken token)
    {
        var scopeId = IsStyleScoped ? StyleKey.ScopeId : (ushort)0;
        var css = new StyleSheetBuilder(scopeId);
        BuildXStyles(css, in token);
        return css.Build();
    }

    /// <inheritdoc />
    public new void ApplyTheme(NodeArena arena, in ResolvedTheme theme, StyleSheetCache cache)
    {
        ArgumentNullException.ThrowIfNull(arena);
        ArgumentNullException.ThrowIfNull(cache);
        _arena = arena;
        _lastTheme = theme;
        _hasTheme = true;
        if (RootNode.IsNone || !arena.IsAlive(RootNode))
        {
            return;
        }

        var xCtx = XConfigContext.TryGetForNode(arena, RootNode);
        var patch = xCtx?.XTokenPatch ?? default;
        var token = XThemeToken.FromAlias(theme.Alias, in patch);
        ApplyTheme(arena, in theme, in token, cache, GenerateXStyles, patch.GetHash());
        OnThemeApplied(arena, in theme, in token);
    }

    /// <inheritdoc />
    public void ApplyTheme(NodeArena arena, ConfigProvider config)
    {
        ArgumentNullException.ThrowIfNull(arena);
        ArgumentNullException.ThrowIfNull(config);
        var theme = XConfigContext.PeekTheme(config);
        ApplyTheme(arena, in theme, config.StyleCache);
    }

    /// <summary>Optional hook invoked after an <see cref="XThemeToken"/> stylesheet is applied (e.g. to refresh vector colors).</summary>
    protected virtual void OnThemeApplied(NodeArena arena, in ResolvedTheme theme, in XThemeToken token)
    {
    }

    /// <summary>Captures the active arena during declarative tree mounting via a root element ref hook.</summary>
    protected void AttachMountedArena(NodeArena arena) => _arena = arena;

    /// <inheritdoc />
    protected override void OnMounted()
    {
        base.OnMounted();
        if (_arena is null || RootNode.IsNone || !_arena.IsAlive(RootNode))
        {
            return;
        }

        var arena = _arena;
        var root = RootNode;
        var xCtx = XConfigContext.TryGetForNode(arena, root);
        var cfg = Config ?? xCtx?.Provider ?? AntConfigContext.TryGetForNode(arena, root)?.Provider;

        if (cfg is not null)
        {
            var scheduler = cfg.Theme switch
            {
                Signal<ResolvedTheme> sig => sig.Scheduler,
                Computed<ResolvedTheme> comp => comp.Scheduler,
                _ => ReactiveScheduler.Current
            };
            _themeEffect?.Dispose();
            _themeEffect = new ReactiveEffect(() =>
            {
                var nextTheme = cfg.Theme.Value;
                var patch = xCtx is not null ? xCtx.XTokenPatchSignal.Value : default;
                if (!arena.IsAlive(root))
                {
                    return;
                }
                _ = ReactiveScheduler.RunUntracked(() =>
                {
                    _lastTheme = nextTheme;
                    _hasTheme = true;
                    var xToken = XThemeToken.FromAlias(nextTheme.Alias, in patch);
                    ApplyTheme(arena, in nextTheme, in xToken, cfg.StyleCache, GenerateXStyles, patch.GetHash());
                    OnThemeApplied(arena, in nextTheme, in xToken);
                    return 0;
                });
            }, scheduler);
        }
        else
        {
            var defaultTheme = DefaultThemeCache.Value;
            ApplyTheme(arena, in defaultTheme, SharedDefaultCache.Value);
        }
    }

    /// <inheritdoc />
    protected override void OnUnmounting()
    {
        _themeEffect?.Dispose();
        _themeEffect = null;
        _arena = null;
        base.OnUnmounting();
    }

    /// <inheritdoc />
    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _themeEffect?.Dispose();
            _themeEffect = null;
            _arena = null;
        }
        base.Dispose(disposing);
    }

    /// <summary>Helper prepending a zero-node arena capture probe before <paramref name="rootElement"/> so <see cref="MountedArena"/> is initialized before any child layout/dynamic hooks run.</summary>
    protected UiNode BindRoot(UiElement rootElement)
    {
        ArgumentNullException.ThrowIfNull(rootElement);
        return Ui.Fragment(Ui.Component(() => new ArenaCaptureProbe(this)), rootElement);
    }

    private sealed class ArenaCaptureProbe(XDeclarativeComponentBase owner) : WowComponent
    {
        protected override NodeId Build(ref ComponentMountContext ctx, ref DisposableBag disposables)
        {
            owner.AttachMountedArena(ctx.Arena);
            return NodeId.None;
        }
    }

    private static class DefaultThemeCache
    {
        public static readonly ResolvedTheme Value = ThemeEngine.Resolve();
    }

    private static class SharedDefaultCache
    {
        public static readonly StyleSheetCache Value = new();
    }
}
