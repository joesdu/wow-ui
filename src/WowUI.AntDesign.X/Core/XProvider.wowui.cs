using System.Runtime.CompilerServices;
using WowUI.Core;
using WowUI.Hosting;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.AntDesign.X;

/// <summary>
/// Ambient Ant Design X configuration context isolated per <see cref="XProvider"/> subtree via
/// <see cref="ConditionalWeakTable{TKey, TValue}"/>, never leaking across sibling providers.
/// </summary>
/// <remarks>Creates a new subtree-scoped <see cref="XConfigContext"/>.</remarks>
public sealed class XConfigContext(
    ConfigProvider provider,
    XThemeTokenPatch xTokenPatch,
    XLocale locale,
    AntDirection direction,
    string? defaultBubbleAvatar,
    XShortcutKey shortcutKey,
    ReactiveScheduler? scheduler = null)
{
    private static readonly ConditionalWeakTable<NodeArena, Stack<XConfigContext>> MountStacks = [];
    private static readonly ConditionalWeakTable<NodeArena, Dictionary<NodeId, XConfigContext>> SubtreeScopes = [];

    private readonly Signal<XThemeTokenPatch> _xTokenPatch = new Signal<XThemeTokenPatch>(xTokenPatch, scheduler ?? ReactiveScheduler.Current);

    /// <summary>Underlying Ant Design <see cref="ConfigProvider"/> holding the reactive <see cref="ResolvedTheme"/>.</summary>
    public ConfigProvider Provider { get; } = provider ?? throw new ArgumentNullException(nameof(provider));

    /// <summary>Reactive signal holding the active <see cref="XThemeTokenPatch"/> overrides for this subtree.</summary>
    public IReadOnlySignal<XThemeTokenPatch> XTokenPatchSignal => _xTokenPatch;

    /// <summary>Current <see cref="XThemeTokenPatch"/> overrides for this subtree.</summary>
    public XThemeTokenPatch XTokenPatch
    {
        get => _xTokenPatch.Peek();
        internal set => _xTokenPatch.Value = value;
    }

    /// <summary>Updates <see cref="XTokenPatch"/> dynamically, notifying mounted Ant Design X components and host design systems.</summary>
    public void UpdateTokenPatch(in XThemeTokenPatch patch) => _xTokenPatch.Value = patch;

    /// <summary>Active localization strings for Ant Design X components.</summary>
    public XLocale Locale { get; internal set; } = locale ?? XLocale.EnUS;

    /// <summary>Active inline reading direction (<see cref="AntDirection.Ltr"/> or <see cref="AntDirection.Rtl"/>).</summary>
    public AntDirection Direction { get; internal set; } = direction;

    /// <summary>Optional default avatar glyph/initials used by assistant <see cref="XBubble"/> components.</summary>
    public string? DefaultBubbleAvatar { get; internal set; } = defaultBubbleAvatar;

    /// <summary>Active submit keyboard shortcut for <see cref="XSender"/> components.</summary>
    public XShortcutKey ShortcutKey { get; internal set; } = shortcutKey;

    /// <summary>Resolves the current <see cref="XThemeToken"/> from <see cref="Provider"/> and <see cref="XTokenPatch"/> without establishing reactive dependencies.</summary>
    public XThemeToken ResolveXToken()
    {
        var theme = PeekTheme(Provider);
        var patch = _xTokenPatch.Peek();
        return XThemeToken.FromAlias(theme.Alias, in patch);
    }

    /// <summary>Computes the current <see cref="XThemeToken"/> while tracking reactive changes to theme and <see cref="XTokenPatchSignal"/>.</summary>
    public XThemeToken TrackXToken(out ResolvedTheme theme, out uint patchHash)
    {
        theme = Provider.Theme.Value;
        var patch = _xTokenPatch.Value;
        patchHash = patch.GetHash();
        return XThemeToken.FromAlias(theme.Alias, in patch);
    }

    /// <summary>Returns the innermost <see cref="XConfigContext"/> currently being built in <paramref name="arena"/>, if any.</summary>
    public static XConfigContext? TryGetCurrent(NodeArena arena)
    {
        ArgumentNullException.ThrowIfNull(arena);
        return MountStacks.TryGetValue(arena, out var stack) && stack.Count > 0 ? stack.Peek() : null;
    }

    /// <summary>
    /// Resolves the nearest enclosing <see cref="XConfigContext"/> for <paramref name="node"/> by walking its
    /// ancestor chain in <paramref name="arena"/>, isolating sibling <see cref="XProvider"/> subtrees completely.
    /// Falls back to the active build stack only while a subtree is actively mounting.
    /// </summary>
    public static XConfigContext? TryGetForNode(NodeArena arena, NodeId node)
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

    /// <summary>Returns the active <see cref="XLocale"/> for <paramref name="arena"/> and optional <paramref name="node"/> (falls back to ambient <see cref="IWowLocalizer"/> or <see cref="XLocale.EnUS"/>).</summary>
    public static XLocale GetLocale(NodeArena? arena, NodeId node = default)
    {
        if (arena is null)
        {
            return XLocale.EnUS;
        }

        var ctx = node.IsNone ? TryGetCurrent(arena) : TryGetForNode(arena, node);
        if (ctx is not null)
        {
            return ctx.Locale;
        }

        var localizer = node.IsNone ? LocalizationAmbient.TryGet(arena) : LocalizationAmbient.TryGetForNode(arena, node);
        return localizer is not null ? XLocale.FromCulture(localizer.Culture) : XLocale.EnUS;
    }

    /// <summary>Returns the active <see cref="XThemeToken"/> for <paramref name="arena"/> and optional <paramref name="node"/>.</summary>
    public static XThemeToken GetXToken(NodeArena? arena, NodeId node = default)
    {
        if (arena is not null)
        {
            var ctx = node.IsNone ? TryGetCurrent(arena) : TryGetForNode(arena, node);
            if (ctx is not null)
            {
                return ctx.ResolveXToken();
            }
        }
        var defaultTheme = ThemeEngine.Resolve();
        return XThemeToken.FromAlias(defaultTheme.Alias);
    }

    internal static ResolvedTheme PeekTheme(ConfigProvider provider)
        => provider.Theme switch
        {
            Signal<ResolvedTheme> sig => sig.Peek(),
            Computed<ResolvedTheme> comp => comp.Peek(),
            _ => ReactiveScheduler.RunUntracked(() => provider.Theme.Value)
        };

    internal static IDisposable RegisterSubtreeScope(NodeArena arena, NodeId rootNode, XConfigContext context)
    {
        var map = SubtreeScopes.GetValue(arena, static _ => []);
        map[rootNode] = context;
        return new ActionDisposable(() =>
        {
            if (map.TryGetValue(rootNode, out var current) && ReferenceEquals(current, context))
            {
                map.Remove(rootNode);
            }
        });
    }

    internal static IDisposable PushMountScope(NodeArena arena, XConfigContext context)
    {
        var stack = MountStacks.GetValue(arena, static _ => new Stack<XConfigContext>());
        stack.Push(context);
        return new ActionDisposable(() =>
        {
            if (stack.Count > 0 && ReferenceEquals(stack.Peek(), context))
            {
                stack.Pop();
            }
            else if (stack.Count > 0)
            {
                var temp = new List<XConfigContext>(stack.Count);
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
/// Declarative Ant Design X <c>&lt;XProvider&gt;</c> wrapper component (<c>XProvider.wowui</c> + <c>XProvider.wowui.cs</c>)
/// providing subtree-isolated AI theme tokens (<see cref="XThemeToken"/>), Light/Dark theme switching,
/// <see cref="XLocale"/>, <see cref="Direction"/>, <see cref="DefaultBubbleAvatar"/>, and <see cref="ShortcutKey"/>.
/// </summary>
public partial class XProvider
{
    private IDisposable? _mountPushScope;

    /// <summary>Optional external <see cref="ConfigProvider"/>; created automatically when omitted (inheriting any enclosing <see cref="XProvider"/>).</summary>
    public ConfigProvider? Provider { get; set; }

    /// <summary>Active <see cref="ConfigProvider"/> serving this subtree.</summary>
    public ConfigProvider ActiveProvider { get => Provider ?? (field ??= new ConfigProvider(Theme)); private set; }

    /// <summary>Active <see cref="XConfigContext"/> published for descendants while mounted.</summary>
    public XConfigContext? ActiveContext { get; private set; }

    /// <summary>Current resolved <see cref="XThemeToken"/> for this provider.</summary>
    public XThemeToken ActiveXToken => ActiveContext is not null
        ? ActiveContext.ResolveXToken()
        : XThemeToken.FromAlias(XConfigContext.PeekTheme(ActiveProvider).Alias, XToken);

    private XLocale EffectiveLocale => Locale ?? ActiveContext?.Locale ?? XLocale.EnUS;

    /// <summary>Updates theme configuration and optional <see cref="XThemeTokenPatch"/> dynamically, cascading to all mounted X descendants.</summary>
    public void UpdateTheme(ThemeConfig nextTheme, in XThemeTokenPatch xTokenPatch = default)
    {
        ArgumentNullException.ThrowIfNull(nextTheme);
        Theme = nextTheme;
        XToken = xTokenPatch;
        if (ActiveContext is not null)
        {
            ActiveContext.XTokenPatch = xTokenPatch;
        }
        ActiveProvider.UpdateTheme(nextTheme);
        if (IsMountedAlive && MountedArena is { } arena)
        {
            ApplyTheme(arena, ActiveProvider);
        }
    }

    partial void OnBuilding(ref ComponentMountContext ctx, ref DisposableBag disposables)
    {
        var arena = ctx.Arena;
        AttachArena(arena);

        var parentCtx = XConfigContext.TryGetCurrent(arena);
        var provider = Provider;
        if (provider is null)
        {
            provider = new ConfigProvider(Theme, parentCtx?.Provider, parentCtx?.Provider.StyleCache);
            ActiveProvider = provider;
        }
        Config = provider;

        var effectiveLocale = Locale
            ?? parentCtx?.Locale
            ?? (LocalizationAmbient.TryGet(arena) is { } loc ? XLocale.FromCulture(loc.Culture) : XLocale.EnUS);
        var effectiveAvatar = DefaultBubbleAvatar ?? parentCtx?.DefaultBubbleAvatar;
        var effectivePatch = XToken.HasAnyOverride ? XToken : (parentCtx?.XTokenPatch ?? default);

        ActiveContext = new XConfigContext(
            provider,
            effectivePatch,
            effectiveLocale,
            Direction,
            effectiveAvatar,
            ShortcutKey,
            ReactiveScheduler.Current);

        // Push during build so slot children read this context, then pop in OnBuilt after registering SubtreeScopes
        // so sibling XProvider subtrees are completely isolated and never leak across each other.
        _mountPushScope = XConfigContext.PushMountScope(arena, ActiveContext);
    }

    partial void OnBuilt(ref ComponentMountContext ctx, NodeId rootNode, ref DisposableBag disposables)
    {
        var arena = ctx.Arena;
        if (ActiveContext is not null)
        {
            disposables.Add(XConfigContext.RegisterSubtreeScope(arena, rootNode, ActiveContext));
        }

        _mountPushScope?.Dispose();
        _mountPushScope = null;

        var scheduler = ReactiveScheduler.Current;
        disposables.Add(new ReactiveEffect(() =>
        {
            if (ActiveContext is null)
            {
                return;
            }
            if (Locale is not null)
            {
                ActiveContext.Locale = Locale;
            }
            ActiveContext.Direction = Direction;
            ActiveContext.DefaultBubbleAvatar = DefaultBubbleAvatar;
            ActiveContext.ShortcutKey = ShortcutKey;
            if (XToken.HasAnyOverride)
            {
                ActiveContext.XTokenPatch = XToken;
            }
        }, scheduler));

        // Re-apply own stylesheet whenever XTokenPatch changes in addition to ConfigProvider theme updates.
        if (ActiveContext is not null)
        {
            var xCtx = ActiveContext;
            var patchScheduler = xCtx.XTokenPatchSignal switch
            {
                Signal<XThemeTokenPatch> sig => sig.Scheduler,
                Computed<XThemeTokenPatch> comp => comp.Scheduler,
                _ => scheduler
            };
            if (patchScheduler.CheckAccess())
            {
                disposables.Add(new ReactiveEffect(() =>
                {
                    _ = xCtx.XTokenPatchSignal.Value;
                    if (ReferenceEquals(patchScheduler, scheduler))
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
                        scheduler.PostToFrame(() =>
                        {
                            using var scope = scheduler.EnterScope();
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
                }, patchScheduler));
            }
        }

        BindConfigThemeIfPresent(arena, rootNode, ref disposables);
    }

    protected override void RegisterOwnStyleSheet(
        NodeArena arena,
        in ResolvedTheme theme,
        StyleSheetCache cache,
        ConfigProvider? config)
    {
        var patch = ActiveContext?.XTokenPatch ?? XToken;
        var token = XThemeToken.FromAlias(theme.Alias, in patch);
        ActiveStyleSheet = RegisterGeneratedStyleSheet(arena, in theme, in token, cache, patch.GetHash());
    }

    protected override void OnUnmounting()
    {
        _mountPushScope?.Dispose();
        _mountPushScope = null;
        ActiveContext = null;
        base.OnUnmounting();
    }
}
