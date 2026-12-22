using System.Runtime.CompilerServices;
using WowUI.Core;
using WowUI.Hosting;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.Router;

/// <summary>
/// Declarative route outlet component (<c>&lt;RouterOutlet /&gt;</c>) that renders the matched route component for
/// its automatic nesting depth (depth 0 for root, depth 1 inside a layout route, depth 2 inside a nested sub-layout,
/// and so on). Preserves mounted parent layouts across sibling child navigations and tears down outgoing pages with
/// zero node or reactive subscription leaks.
/// </summary>
public sealed class RouterOutlet : WowComponent, IThemeableComponent
{
    private static readonly ConditionalWeakTable<NodeArena, Stack<int>> ActiveOutletDepths = new();

    private WowRouter? _resolvedRouter;
    private NodeArena? _arena;
    private NodeId _hostNode = NodeId.None;
    private int _depth;
    private RouteDefinition? _mountedRoute;
    private RouteParameters? _mountedSegmentParams;
    private long _mountedReloadVersion = -1;
    private WowComponent? _activeChild;
    private DisposableBag _fallbackDisposables;
    private bool _hasExplicitTheme;
    private ResolvedTheme _lastTheme;
    private StyleSheetCache? _lastStyleCache;
    private bool _hasMountedInitialRoute;
    private int _lastHistoryIndex;

    /// <summary>Optional explicit <see cref="WowRouter"/> overriding ambient host or parent router lookup.</summary>
    public WowRouter? Router { get; set; }

    /// <summary>Optional fallback slot rendered when no route matches at this outlet depth and no fallback route exists.</summary>
    public WowSlot? FallbackSlot { get; set; }

    /// <summary>Optional CSS class names applied to the outlet container <c>&lt;div&gt;</c>.</summary>
    public string? ClassName { get; set; }

    /// <summary>
    /// Optional compositor-only enter transition duration in milliseconds when switching routes after the initial mount.
    /// Defaults to <c>0</c> (instant switch with zero animation overhead).
    /// </summary>
    public float TransitionDurationMs { get; set; }

    /// <summary>Currently mounted child component rendered by this outlet, or <see langword="null"/>.</summary>
    public WowComponent? ActiveChild => _activeChild;

    /// <summary>Zero-based nesting depth resolved for this outlet when mounted.</summary>
    public int Depth => _depth;

    /// <inheritdoc />
    public void ApplyTheme(NodeArena arena, in ResolvedTheme theme, StyleSheetCache cache)
    {
        ArgumentNullException.ThrowIfNull(arena);
        ArgumentNullException.ThrowIfNull(cache);
        _hasExplicitTheme = true;
        _lastTheme = theme;
        _lastStyleCache = cache;

        if (_activeChild is IThemeableComponent themeable && !_activeChild.RootNode.IsNone && arena.IsAlive(_activeChild.RootNode))
        {
            themeable.ApplyTheme(arena, in theme, cache);
        }
    }

    /// <inheritdoc />
    protected override NodeId Build(ref ComponentMountContext ctx, ref DisposableBag disposables)
    {
        var arena = ctx.Arena;
        var scheduler = ReactiveScheduler.Current;
        _arena = arena;

        var host = ctx.CreateElement(ElementTag.Div, "router-outlet");
        _hostNode = host;
        if (!string.IsNullOrWhiteSpace(ClassName))
        {
            var parts = ClassName.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            for (var i = 0; i < parts.Length; i++)
            {
                arena.ToggleClass(host, CssAtomRegistry.Intern(parts[i]), true);
            }
        }

        var depthStack = ActiveOutletDepths.GetValue(arena, static _ => new Stack<int>(4));
        _depth = depthStack.Count > 0 ? depthStack.Peek() + 1 : 0;

        var router = Router ?? WowRouter.TryGetForNode(arena, host);
        _resolvedRouter = router;

        // Register teardown BEFORE the ReactiveEffect so LIFO disposal stops the effect first, then cleanly unmounts
        // the active child component and removes any outlet registration.
        disposables.Add(new ActionDisposable(() =>
        {
            TeardownCurrentChild(arena);
            if (!_hostNode.IsNone && arena.IsAlive(_hostNode))
            {
                ResolveAnimationController(arena)?.CancelAll(_hostNode);
            }
            _resolvedRouter?.RegisterActiveOutletComponent(_depth, null);
            _resolvedRouter = null;
            _arena = null;
            _hostNode = NodeId.None;
            _hasMountedInitialRoute = false;
            _lastHistoryIndex = 0;
        }));

        if (router is null)
        {
            MountFallbackSlot(arena, host);
            return host;
        }

        disposables.Add(new ReactiveEffect(() =>
        {
            var match = router.CurrentMatch.Value;
            var reloadVer = router.ReloadVersion.Value;
            if (!arena.IsAlive(host))
            {
                return;
            }

            _ = ReactiveScheduler.RunUntracked(() =>
            {
                ReconcileOutlet(arena, host, router, match, reloadVer);
                return (byte)0;
            });
        }, scheduler));

        return host;
    }

    private void ReconcileOutlet(NodeArena arena, NodeId host, WowRouter router, RouteMatch match, long reloadVer)
    {
        var isSubsequentNavigation = _hasMountedInitialRoute;
        var currentHistoryIndex = router.History.Index;
        var isBackNavigation = isSubsequentNavigation && currentHistoryIndex < _lastHistoryIndex;

        if (_depth >= match.MatchedChain.Count)
        {
            _hasMountedInitialRoute = true;
            _lastHistoryIndex = currentHistoryIndex;
            if (_mountedRoute is not null || _activeChild is not null)
            {
                TeardownCurrentChild(arena);
                router.RegisterActiveOutletComponent(_depth, null);
                MountFallbackSlot(arena, host);
                NotifyHostFrame(arena, host);
            }
            return;
        }

        var segment = match.MatchedChain[_depth];
        var route = segment.Route;
        var sameRoute = ReferenceEquals(_mountedRoute, route)
            && _mountedSegmentParams is not null
            && _mountedSegmentParams.ValuesEqual(segment.Params)
            && _mountedReloadVersion == reloadVer;

        if (sameRoute)
        {
            _hasMountedInitialRoute = true;
            _lastHistoryIndex = currentHistoryIndex;
            return;
        }

        TeardownCurrentChild(arena);
        router.RegisterActiveOutletComponent(_depth, null);

        if (route.ComponentFactory is null)
        {
            _mountedRoute = route;
            _mountedSegmentParams = segment.Params;
            _mountedReloadVersion = reloadVer;
            _hasMountedInitialRoute = true;
            _lastHistoryIndex = currentHistoryIndex;
            NotifyHostFrame(arena, host);
            return;
        }

        var activation = new RouteActivationContext(
            match.Location,
            match.Params,
            route,
            router,
            router.Services,
            _depth);

        var nextComponent = route.ComponentFactory(activation);
        var depthStack = ActiveOutletDepths.GetValue(arena, static _ => new Stack<int>(4));
        depthStack.Push(_depth);
        try
        {
            using var routerScope = WowRouter.Push(arena, router);
            _ = nextComponent.Mount(arena, host);
        }
        finally
        {
            if (depthStack.Count > 0 && depthStack.Peek() == _depth)
            {
                depthStack.Pop();
            }
        }

        _activeChild = nextComponent;
        _mountedRoute = route;
        _mountedSegmentParams = segment.Params;
        _mountedReloadVersion = reloadVer;
        _hasMountedInitialRoute = true;
        _lastHistoryIndex = currentHistoryIndex;
        router.RegisterActiveOutletComponent(_depth, nextComponent);

        ApplyActiveThemeToChild(arena, nextComponent);
        NotifyHostFrame(arena, host);

        if (isSubsequentNavigation)
        {
            StartEnterTransition(arena, host, nextComponent, isBackNavigation);
        }
    }

    private void ApplyActiveThemeToChild(NodeArena arena, WowComponent child)
    {
        if (child is not IThemeableComponent themeable)
        {
            return;
        }

        if (_hasExplicitTheme && _lastStyleCache is not null)
        {
            if (!ThemeAmbient.IsApplied(arena, themeable, in _lastTheme, _lastStyleCache))
            {
                themeable.ApplyTheme(arena, in _lastTheme, _lastStyleCache);
            }
            return;
        }

        var hostCtx = WowRouter.TryGetHostContext(arena);
        if (hostCtx is { ActiveTheme: { } activeTheme, ActiveStyleCache: { } activeCache })
        {
            if (!ThemeAmbient.IsApplied(arena, themeable, in activeTheme, activeCache))
            {
                themeable.ApplyTheme(arena, in activeTheme, activeCache);
            }
            return;
        }

        if (ThemeAmbient.TryGet(arena, out var ambientTheme, out var ambientCache) && ambientCache is not null)
        {
            if (!ThemeAmbient.IsApplied(arena, themeable, in ambientTheme, ambientCache))
            {
                themeable.ApplyTheme(arena, in ambientTheme, ambientCache);
            }
        }
    }

    private void StartEnterTransition(NodeArena arena, NodeId host, WowComponent nextComponent, bool isBackNavigation)
    {
        var durationMs = TransitionDurationMs;
        if (!float.IsFinite(durationMs) || durationMs <= 0f)
        {
            return;
        }

        var targetNode = !nextComponent.RootNode.IsNone && arena.IsAlive(nextComponent.RootNode)
            ? nextComponent.RootNode
            : host;
        if (targetNode.IsNone || !arena.IsAlive(targetNode))
        {
            return;
        }

        var animations = ResolveAnimationController(arena);
        if (animations is null)
        {
            return;
        }

        var computed = StyleResolver.GetComputedStyle(arena, targetNode);
        var targetOpacity = Math.Clamp(computed.Opacity, 0f, 1f);
        var startOpacity = MathF.Min(targetOpacity, 0.25f);
        var targetTranslateX = computed.TranslateX;
        var startTranslateX = targetTranslateX + (isBackNavigation ? -18f : 18f);

        animations.CancelTransitions(targetNode, AnimatableProperty.Opacity | AnimatableProperty.TranslateX);

        var startedOpacity = animations.StartTransition(
            arena,
            targetNode,
            AnimatableProperty.Opacity,
            from: startOpacity,
            to: targetOpacity,
            durationMs: durationMs,
            easing: CssEasing.MotionEaseOut);

        var startedTranslate = animations.StartTransition(
            arena,
            targetNode,
            AnimatableProperty.TranslateX,
            from: startTranslateX,
            to: targetTranslateX,
            durationMs: durationMs,
            easing: CssEasing.MotionEaseOut);

        if (startedOpacity || startedTranslate)
        {
            WowRouter.TryGetHostContext(arena)?.RequestFrame();
        }
    }

    private static AnimationController? ResolveAnimationController(NodeArena arena)
        => WowRouter.TryGetHostContext(arena)?.Animations ?? StyleResolver.GetAnimationController(arena);

    private static void NotifyHostFrame(NodeArena arena, NodeId host)
    {
        if (arena.IsAlive(host))
        {
            StyleResolver.ResolveTree(arena, host);
            arena.MarkDirty(host, DirtyFlags.Layout | DirtyFlags.Paint);
        }
        WowRouter.TryGetHostContext(arena)?.RequestFrame();
    }

    private void MountFallbackSlot(NodeArena arena, NodeId host)
    {
        if (FallbackSlot is null || !arena.IsAlive(host))
        {
            return;
        }

        var slotCtx = new ComponentMountContext(arena);
        FallbackSlot(ref slotCtx, host, NodeId.None, ref _fallbackDisposables);
    }

    private void TeardownCurrentChild(NodeArena arena)
    {
        _fallbackDisposables.Dispose();
        if (_activeChild is not null)
        {
            var prev = _activeChild;
            _activeChild = null;
            if (!prev.RootNode.IsNone && arena.IsAlive(prev.RootNode))
            {
                ResolveAnimationController(arena)?.CancelAll(prev.RootNode);
                prev.Unmount(arena);
            }
            prev.Dispose();
        }

        // Remove any residual fallback nodes mounted directly under host
        if (!_hostNode.IsNone && arena.IsAlive(_hostNode))
        {
            var child = arena.GetTopology(_hostNode).FirstChild;
            while (!child.IsNone)
            {
                var next = arena.GetTopology(child).NextSibling;
                arena.DestroySubtree(child);
                child = next;
            }
        }

        _mountedRoute = null;
        _mountedSegmentParams = null;
        _mountedReloadVersion = -1;
    }
}
