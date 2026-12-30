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

        var targetScheduler = ReactiveScheduler.Current;
        var patchScheduler = xCtx.XTokenPatchSignal switch
        {
            Signal<XThemeTokenPatch> sig => sig.Scheduler,
            Computed<XThemeTokenPatch> comp => comp.Scheduler,
            _ => targetScheduler
        };
        if (!patchScheduler.CheckAccess())
        {
            return null;
        }

        return new ReactiveEffect(() =>
        {
            _ = xCtx.XTokenPatchSignal.Value;
            if (ReferenceEquals(patchScheduler, targetScheduler))
            {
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
                        var theme = XConfigContext.PeekTheme(xCtx.Provider);
                        RegisterThemeCascade(arena, in theme, xCtx.Provider.StyleCache, xCtx.Provider);
                        StyleResolver.ResolveTree(arena, rootNode);
                        return 0;
                    });
                });
            }
        }, patchScheduler);
    }
}

/// <summary>
/// Shared zero-reflection base class for pure C# <see cref="DeclarativeComponent"/> Ant Design X components
/// with automatic <see cref="XProvider"/> theme discovery, <see cref="XThemeToken"/> scoped stylesheets,
/// and <see cref="IAntdThemedComponent"/> cascading support.
/// </summary>
public abstract class XDeclarativeComponentBase : DeclarativeComponent, IAntdThemedComponent
{
    private ResolvedTheme _lastTheme;
    private bool _hasTheme;
    private ReactiveEffect? _themeEffect;
    private ReactiveEffect? _semanticsEffect;
    private string? _ariaLabel;
    private string? _ariaHelpText;
    private SemanticsRole? _ariaRole;
    private bool _ariaHidden;
    private Signal<string?>? _ariaLabelSignal;
    private Signal<string?>? _ariaHelpTextSignal;
    private Signal<SemanticsRole?>? _ariaRoleSignal;
    private Signal<bool>? _ariaHiddenSignal;

    /// <summary>Optional explicit <see cref="ConfigProvider"/> overriding ambient <see cref="XProvider"/> theme lookup.</summary>
    public ConfigProvider? Config { get; set; }

    /// <summary>Optional accessible name exposed to assistive technologies via <see cref="SemanticsTree"/>.</summary>
    public string? AriaLabel
    {
        get => _ariaLabelSignal is not null ? _ariaLabelSignal.Value : _ariaLabel;
        set
        {
            _ariaLabel = value;
            if (_ariaLabelSignal is not null)
            {
                _ariaLabelSignal.Value = value;
            }
        }
    }

    /// <summary>Optional accessible description/help text exposed via <see cref="SemanticsTree"/>.</summary>
    public string? AriaHelpText
    {
        get => _ariaHelpTextSignal is not null ? _ariaHelpTextSignal.Value : _ariaHelpText;
        set
        {
            _ariaHelpText = value;
            if (_ariaHelpTextSignal is not null)
            {
                _ariaHelpTextSignal.Value = value;
            }
        }
    }

    /// <summary>Optional explicit <see cref="SemanticsRole"/> overriding the component's default accessible role.</summary>
    public SemanticsRole? AriaRole
    {
        get => _ariaRoleSignal is not null ? _ariaRoleSignal.Value : _ariaRole;
        set
        {
            _ariaRole = value;
            if (_ariaRoleSignal is not null)
            {
                _ariaRoleSignal.Value = value;
            }
        }
    }

    /// <summary>When true, prunes this component's subtree from the <see cref="SemanticsTree"/> snapshot.</summary>
    public bool AriaHidden
    {
        get => _ariaHiddenSignal is not null ? _ariaHiddenSignal.Value : _ariaHidden;
        set
        {
            _ariaHidden = value;
            if (_ariaHiddenSignal is not null)
            {
                _ariaHiddenSignal.Value = value;
            }
        }
    }

    /// <summary>Active <see cref="NodeArena"/> while mounted, or <see langword="null"/> when unmounted.</summary>
    protected NodeArena? MountedArena { get; private set; }

    /// <summary>True while this component is mounted and its root node is alive.</summary>
    protected bool IsMountedAlive => MountedArena is not null && !RootNode.IsNone && MountedArena.IsAlive(RootNode);

    /// <summary>Resolves the nearest enclosing <see cref="XConfigContext"/> for this component's subtree.</summary>
    protected XConfigContext? ResolveAmbientXContext()
        => MountedArena is not null ? XConfigContext.TryGetForNode(MountedArena, RootNode) : null;

    /// <summary>Ambient <see cref="XLocale"/> from the nearest enclosing <see cref="XProvider"/> (or <see cref="XLocale.EnUS"/>).</summary>
    protected XLocale AmbientLocale => XConfigContext.GetLocale(MountedArena, RootNode);

    /// <summary>Current resolved <see cref="XThemeToken"/> for this component.</summary>
    protected XThemeToken CurrentXToken
    {
        get
        {
            if (MountedArena is not null && XConfigContext.TryGetForNode(MountedArena, RootNode) is { } xCtx)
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
        MountedArena = arena;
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
    protected void AttachMountedArena(NodeArena arena) => MountedArena = arena;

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
    protected override void OnMounted()
    {
        base.OnMounted();
        if (MountedArena is null || RootNode.IsNone || !MountedArena.IsAlive(RootNode))
        {
            return;
        }

        var arena = MountedArena;
        var root = RootNode;
        var xCtx = XConfigContext.TryGetForNode(arena, root);
        var cfg = Config ?? xCtx?.Provider ?? AntConfigContext.TryGetForNode(arena, root)?.Provider;

        var targetScheduler = ReactiveScheduler.Current;
        if (cfg is not null)
        {
            var themeScheduler = cfg.Theme switch
            {
                Signal<ResolvedTheme> sig => sig.Scheduler,
                Computed<ResolvedTheme> comp => comp.Scheduler,
                _ => targetScheduler
            };
            var patchScheduler = xCtx?.XTokenPatchSignal switch
            {
                Signal<XThemeTokenPatch> pSig => pSig.Scheduler,
                Computed<XThemeTokenPatch> pComp => pComp.Scheduler,
                _ => null
            };
            _themeEffect?.Dispose();
            if (!themeScheduler.CheckAccess())
            {
                var snapshot = cfg.Theme switch
                {
                    Signal<ResolvedTheme> s => s.Peek(),
                    Computed<ResolvedTheme> c => c.Peek(),
                    _ => DefaultThemeCache.Value
                };
                var patchSnapshot = xCtx?.XTokenPatch ?? default;
                _lastTheme = snapshot;
                _hasTheme = true;
                var xToken = XThemeToken.FromAlias(snapshot.Alias, in patchSnapshot);
                ApplyTheme(arena, in snapshot, in xToken, cfg.StyleCache, GenerateXStyles, patchSnapshot.GetHash());
                OnThemeApplied(arena, in snapshot, in xToken);
            }
            else
            {
                if (!ReferenceEquals(themeScheduler, targetScheduler) && !_hasTheme)
                {
                    var snapshot = cfg.Theme switch
                    {
                        Signal<ResolvedTheme> s => s.Peek(),
                        Computed<ResolvedTheme> c => c.Peek(),
                        _ => DefaultThemeCache.Value
                    };
                    var patchSnapshot = xCtx?.XTokenPatch ?? default;
                    _lastTheme = snapshot;
                    _hasTheme = true;
                    var xToken = XThemeToken.FromAlias(snapshot.Alias, in patchSnapshot);
                    ApplyTheme(arena, in snapshot, in xToken, cfg.StyleCache, GenerateXStyles, patchSnapshot.GetHash());
                    OnThemeApplied(arena, in snapshot, in xToken);
                }
                _themeEffect = new ReactiveEffect(() =>
                {
                    var nextTheme = cfg.Theme.Value;
                    var patch = xCtx is not null && ReferenceEquals(patchScheduler, themeScheduler)
                        ? xCtx.XTokenPatchSignal.Value
                        : (xCtx?.XTokenPatch ?? default);
                    if (ReferenceEquals(themeScheduler, targetScheduler))
                    {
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
                    }
                    else
                    {
                        targetScheduler.PostToFrame(() =>
                        {
                            using var scope = targetScheduler.EnterScope();
                            if (!arena.IsAlive(root))
                            {
                                return;
                            }
                            var currentPatch = xCtx?.XTokenPatch ?? default;
                            _ = ReactiveScheduler.RunUntracked(() =>
                            {
                                _lastTheme = nextTheme;
                                _hasTheme = true;
                                var xToken = XThemeToken.FromAlias(nextTheme.Alias, in currentPatch);
                                ApplyTheme(arena, in nextTheme, in xToken, cfg.StyleCache, GenerateXStyles, currentPatch.GetHash());
                                OnThemeApplied(arena, in nextTheme, in xToken);
                                return 0;
                            });
                        });
                    }
                }, themeScheduler);
            }
        }
        else if (ThemeAmbient.TryGet(arena, out var ambientTheme, out var ambientCache) && ambientCache is not null)
        {
            ApplyTheme(arena, in ambientTheme, ambientCache);
        }
        else
        {
            var defaultTheme = DefaultThemeCache.Value;
            ApplyTheme(arena, in defaultTheme, SharedDefaultCache.Value);
        }

        var semScheduler = ReactiveScheduler.Current;
        _ariaLabelSignal = new Signal<string?>(_ariaLabel, semScheduler);
        _ariaHelpTextSignal = new Signal<string?>(_ariaHelpText, semScheduler);
        _ariaRoleSignal = new Signal<SemanticsRole?>(_ariaRole, semScheduler);
        _ariaHiddenSignal = new Signal<bool>(_ariaHidden, semScheduler);

        _semanticsEffect?.Dispose();
        _semanticsEffect = new ReactiveEffect(() =>
        {
            if (!arena.IsAlive(root))
            {
                return;
            }

            SyncSemantics(arena, root);
        }, semScheduler);
    }

    /// <inheritdoc />
    protected override void OnUnmounting()
    {
        _semanticsEffect?.Dispose();
        _semanticsEffect = null;
        _ariaLabelSignal = null;
        _ariaHelpTextSignal = null;
        _ariaRoleSignal = null;
        _ariaHiddenSignal = null;
        _themeEffect?.Dispose();
        _themeEffect = null;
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
            _ariaLabelSignal = null;
            _ariaHelpTextSignal = null;
            _ariaRoleSignal = null;
            _ariaHiddenSignal = null;
            _themeEffect?.Dispose();
            _themeEffect = null;
            MountedArena = null;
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
