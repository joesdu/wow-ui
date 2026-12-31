using System.Runtime.CompilerServices;
using WowUI.Core;
using WowUI.Hosting;
using WowUI.Reactive;

namespace WowUI.Router;

/// <summary>Final outcome status of a router navigation attempt.</summary>
public enum NavigationStatus : byte
{
    /// <summary>Navigation completed and updated <see cref="WowRouter.CurrentMatch"/>.</summary>
    Succeeded = 0,

    /// <summary>Navigation skipped because target location matched the current location and <see cref="NavigationOptions.ForceReload"/> was false.</summary>
    Unchanged = 1,

    /// <summary>Navigation was blocked by a deactivation or activation guard.</summary>
    Cancelled = 2,

    /// <summary>Navigation was superseded by a newer concurrent navigation request.</summary>
    Superseded = 3,

    /// <summary>Navigation failed (for example redirect loop, missing named route, or guard exception).</summary>
    Failed = 4
}

/// <summary>Per-navigation options controlling history mutation and forced remount behavior.</summary>
public sealed class NavigationOptions
{
    /// <summary>When <see langword="true"/>, replaces the current history entry instead of pushing a new one.</summary>
    public bool Replace { get; set; }

    /// <summary>When <see langword="true"/>, forces outlets to remount components even if the target URL matches the current location.</summary>
    public bool ForceReload { get; set; }
}

/// <summary>Result returned by <see cref="WowRouter"/> navigation operations.</summary>
public sealed record NavigationResult(
    NavigationStatus Status,
    RouteMatch Match,
    string? Reason = null,
    Exception? Error = null)
{
    /// <summary>True when navigation succeeded or was already at the requested location.</summary>
    public bool IsSuccess => Status is NavigationStatus.Succeeded or NavigationStatus.Unchanged;
}

/// <summary>
/// Zero-reflection, Native AOT-safe reactive router managing route matching, nested layout outlets, sync/async
/// deactivation &amp; activation guards, redirect resolution, history stack traversal, and platform history adapters.
/// </summary>
public sealed class WowRouter : IMobileBackNavigationHandler, IDisposable
{
    private const int MaxRedirectDepth = 8;

    private static readonly ConditionalWeakTable<NodeArena, Stack<WowRouter>> MountStacks = [];
    private static readonly ConditionalWeakTable<NodeArena, Dictionary<NodeId, WowRouter>> SubtreeScopes = [];
    private static readonly ConditionalWeakTable<NodeArena, WowUIContext> ArenaContexts = [];
    private readonly bool _ownsHistory;
    private readonly ReactiveScheduler _scheduler;

    private readonly Signal<RouteMatch> _currentMatch;
    private readonly Signal<RouteLocation> _currentLocation;
    private readonly Signal<bool> _isNavigating;
    private readonly Signal<bool> _canGoBack;
    private readonly Signal<bool> _canGoForward;
    private readonly Signal<long> _reloadVersion;

    private readonly List<IRouteCanActivateGuard> _globalBeforeGuards = [];
    private readonly List<Action<NavigationResult>> _afterHooks = [];
    private readonly Dictionary<int, WowComponent> _activeOutletComponents = [];

    private long _navigationSeq;
    private CancellationTokenSource? _activeNavCts;
    private bool _disposed;

    /// <summary>
    /// Creates a new <see cref="WowRouter"/> backed by <paramref name="routeTable"/> and optional
    /// <paramref name="history"/> adapter (defaults to <see cref="InMemoryHistoryAdapter"/>).
    /// </summary>
    public WowRouter(
        RouteTable routeTable,
        IHistoryAdapter? history = null,
        string? initialPath = null,
        IServiceProvider? services = null,
        ReactiveScheduler? scheduler = null)
    {
        ArgumentNullException.ThrowIfNull(routeTable);
        RouteTable = routeTable;
        Services = services;
        _scheduler = scheduler ?? ReactiveScheduler.Current;

        if (history is null)
        {
            History = new InMemoryHistoryAdapter(initialPath ?? "/");
            _ownsHistory = true;
        }
        else
        {
            History = history;
            _ownsHistory = false;
        }

        var startPath = initialPath ?? History.InitialLocation;
        var initialMatch = ResolveRedirectsSync(RouteTable.Match(startPath));
        if (!string.Equals(initialMatch.Location.FullPath, History.InitialLocation, StringComparison.Ordinal))
        {
            History.Replace(initialMatch.Location.FullPath);
        }

        _currentMatch = new Signal<RouteMatch>(initialMatch, _scheduler);
        _currentLocation = new Signal<RouteLocation>(initialMatch.Location, _scheduler);
        _isNavigating = new Signal<bool>(false, _scheduler);
        _canGoBack = new Signal<bool>(History.CanGoBack, _scheduler);
        _canGoForward = new Signal<bool>(History.CanGoForward, _scheduler);
        _reloadVersion = new Signal<long>(0, _scheduler);

        History.ExternalNavigationRequested += OnExternalNavigationRequested;
    }

    /// <summary>Compiled route table queried by this router.</summary>
    public RouteTable RouteTable { get; }

    /// <summary>Underlying platform or in-memory history adapter.</summary>
    public IHistoryAdapter History { get; }

    /// <summary>Optional application DI service provider.</summary>
    public IServiceProvider? Services { get; }

    /// <summary>Reactive signal holding the currently active <see cref="RouteMatch"/>.</summary>
    public IReadOnlySignal<RouteMatch> CurrentMatch => _currentMatch;

    /// <summary>Reactive signal holding the currently active normalized <see cref="RouteLocation"/>.</summary>
    public IReadOnlySignal<RouteLocation> CurrentLocation => _currentLocation;

    /// <summary>Reactive signal indicating whether an async navigation or guard evaluation is currently in flight.</summary>
    public IReadOnlySignal<bool> IsNavigating => _isNavigating;

    /// <summary>Reactive signal indicating whether <see cref="BackAsync"/> can navigate backward.</summary>
    public IReadOnlySignal<bool> CanGoBack => _canGoBack;

    /// <summary>Reactive signal indicating whether <see cref="ForwardAsync"/> can navigate forward.</summary>
    public IReadOnlySignal<bool> CanGoForward => _canGoForward;

    internal IReadOnlySignal<long> ReloadVersion => _reloadVersion;

    /// <summary>Raised whenever a navigation completes (including unchanged navigations).</summary>
    public event Action<NavigationResult>? NavigationCompleted;

    /// <summary>Raised whenever a navigation is cancelled by a guard or superseded.</summary>
    public event Action<NavigationResult>? NavigationCancelled;

    /// <summary>Raised whenever a navigation fails due to an invalid route, redirect cycle, or exception.</summary>
    public event Action<NavigationResult>? NavigationFailed;

    /// <summary>Registers a global guard executed before every route navigation. Dispose the returned handle to unregister.</summary>
    public IDisposable AddBeforeEach(Func<NavigationContext, ValueTask<NavigationGuardResult>> guard)
    {
        ArgumentNullException.ThrowIfNull(guard);
        var wrapped = new DelegateCanActivateGuard(guard);
        _globalBeforeGuards.Add(wrapped);
        return new ActionDisposable(() => _globalBeforeGuards.Remove(wrapped));
    }

    /// <summary>Registers a synchronous global guard executed before every route navigation.</summary>
    public IDisposable AddBeforeEach(Func<NavigationContext, NavigationGuardResult> guard)
    {
        ArgumentNullException.ThrowIfNull(guard);
        return AddBeforeEach(ctx => ValueTask.FromResult(guard(ctx)));
    }

    /// <summary>Registers a callback invoked after every completed navigation.</summary>
    public IDisposable AddAfterEach(Action<NavigationResult> hook)
    {
        ArgumentNullException.ThrowIfNull(hook);
        _afterHooks.Add(hook);
        return new ActionDisposable(() => _afterHooks.Remove(hook));
    }

    /// <summary>Navigates to <paramref name="url"/>, evaluating deactivation and activation guards asynchronously.</summary>
    public ValueTask<NavigationResult> NavigateAsync(
        string url,
        NavigationOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        var trigger = options?.Replace == true ? NavigationTrigger.Replace : NavigationTrigger.Push;
        return NavigateInternalAsync(url, trigger, historyDelta: 0, options?.ForceReload == true, cancellationToken);
    }

    /// <summary>Navigates to a named route registered via <see cref="RouteEntryBuilder.Name"/>.</summary>
    public ValueTask<NavigationResult> NavigateByNameAsync(
        string routeName,
        IReadOnlyDictionary<string, string>? parameters = null,
        IReadOnlyDictionary<string, string>? query = null,
        NavigationOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (!RouteTable.TryGetByName(routeName, out var def) || def is null)
        {
            var fail = new NavigationResult(
                NavigationStatus.Failed,
                _currentMatch.Peek(),
                Reason: $"Named route '{routeName}' was not found in RouteTable.");
            NavigationFailed?.Invoke(fail);
            return ValueTask.FromResult(fail);
        }

        if (!def.CompiledFull.TryFormat(parameters, out var formattedPath))
        {
            var fail = new NavigationResult(
                NavigationStatus.Failed,
                _currentMatch.Peek(),
                Reason: $"Failed to format named route '{routeName}' ('{def.FullPattern}') with supplied parameters.");
            NavigationFailed?.Invoke(fail);
            return ValueTask.FromResult(fail);
        }

        var queryStr = RouteQuery.Format(query);
        var fullUrl = queryStr.Length > 0 ? $"{formattedPath}?{queryStr}" : formattedPath;
        return NavigateAsync(fullUrl, options, cancellationToken);
    }

    /// <summary>Navigates one entry backward in history if available.</summary>
    public ValueTask<NavigationResult> BackAsync(CancellationToken cancellationToken = default)
        => GoAsync(-1, cancellationToken);

    /// <summary>Navigates one entry forward in history if available.</summary>
    public ValueTask<NavigationResult> ForwardAsync(CancellationToken cancellationToken = default)
        => GoAsync(+1, cancellationToken);

    /// <summary>Navigates by <paramref name="delta"/> steps in history after validating guards.</summary>
    public ValueTask<NavigationResult> GoAsync(int delta, CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (!History.TryPeekGo(delta, out var targetUrl))
        {
            var unchanged = new NavigationResult(NavigationStatus.Unchanged, _currentMatch.Peek(), Reason: "History boundary reached.");
            return ValueTask.FromResult(unchanged);
        }

        var trigger = delta < 0 ? NavigationTrigger.Back : NavigationTrigger.Forward;
        return NavigateInternalAsync(targetUrl, trigger, historyDelta: delta, forceReload: false, cancellationToken);
    }

    /// <inheritdoc />
    public async ValueTask<bool> HandleBackPressedAsync(CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (!History.CanGoBack)
        {
            return false;
        }

        var result = await BackAsync(cancellationToken).ConfigureAwait(false);
        return result.Status is NavigationStatus.Succeeded or NavigationStatus.Cancelled;
    }

    internal void RegisterActiveOutletComponent(int depth, WowComponent? component)
    {
        if (component is null)
        {
            _activeOutletComponents.Remove(depth);
        }
        else
        {
            _activeOutletComponents[depth] = component;
        }
    }

    /// <summary>Returns the innermost <see cref="WowRouter"/> currently active on the mount stack of <paramref name="arena"/>.</summary>
    public static WowRouter? TryGetCurrent(NodeArena arena)
    {
        ArgumentNullException.ThrowIfNull(arena);
        return MountStacks.TryGetValue(arena, out var stack) && stack.Count > 0 ? stack.Peek() : null;
    }

    /// <summary>Resolves the nearest enclosing <see cref="WowRouter"/> for <paramref name="node"/> in <paramref name="arena"/>.</summary>
    public static WowRouter? TryGetForNode(NodeArena arena, NodeId node)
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

    /// <summary>Registers <paramref name="router"/> as the ambient router for descendants of <paramref name="rootNode"/> in <paramref name="arena"/>.</summary>
    public static IDisposable RegisterSubtreeScope(NodeArena arena, NodeId rootNode, WowRouter router)
    {
        ArgumentNullException.ThrowIfNull(arena);
        ArgumentNullException.ThrowIfNull(router);
        var map = SubtreeScopes.GetValue(arena, static _ => []);
        map[rootNode] = router;
        return new ActionDisposable(() =>
        {
            if (map.TryGetValue(rootNode, out var cur) && ReferenceEquals(cur, router))
            {
                map.Remove(rootNode);
            }
        });
    }

    /// <summary>Pushes <paramref name="router"/> onto the synchronous mount stack of <paramref name="arena"/> until disposed.</summary>
    public static IDisposable Push(NodeArena arena, WowRouter router)
    {
        ArgumentNullException.ThrowIfNull(arena);
        ArgumentNullException.ThrowIfNull(router);
        var stack = MountStacks.GetValue(arena, static _ => new Stack<WowRouter>());
        stack.Push(router);
        return new ActionDisposable(() =>
        {
            if (stack.Count > 0 && ReferenceEquals(stack.Peek(), router))
            {
                stack.Pop();
            }
            else if (stack.Count > 0)
            {
                var temp = new List<WowRouter>(stack.Count);
                while (stack.Count > 0)
                {
                    var item = stack.Pop();
                    if (!ReferenceEquals(item, router))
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

    private void RestoreExternalHistoryOnCancel(NavigationTrigger originalTrigger, RouteMatch fromMatch)
    {
        if (originalTrigger == NavigationTrigger.External && !string.IsNullOrEmpty(fromMatch.Location.FullPath))
        {
            History.Replace(fromMatch.Location.FullPath);
        }
    }

    internal static IDisposable AttachHostContext(NodeArena arena, WowUIContext hostContext)
    {
        ArenaContexts.AddOrUpdate(arena, hostContext);
        return new ActionDisposable(() =>
        {
            if (ArenaContexts.TryGetValue(arena, out var cur) && ReferenceEquals(cur, hostContext))
            {
                ArenaContexts.Remove(arena);
            }
        });
    }

    internal static WowUIContext? TryGetHostContext(NodeArena arena)
        => ArenaContexts.TryGetValue(arena, out var ctx) ? ctx : null;

    private async ValueTask<NavigationResult> NavigateInternalAsync(
        string rawUrl,
        NavigationTrigger trigger,
        int historyDelta,
        bool forceReload,
        CancellationToken externalCt)
    {
        var seq = ++_navigationSeq;
        _activeNavCts?.Cancel();
        _activeNavCts?.Dispose();
        var navCts = CancellationTokenSource.CreateLinkedTokenSource(externalCt);
        _activeNavCts = navCts;
        var ct = navCts.Token;

        var fromMatch = _currentMatch.Peek();
        var currentUrl = rawUrl;
        var effectiveTrigger = trigger;
        var effectiveDelta = historyDelta;
        var redirects = 0;

        _isNavigating.Value = true;
        try
        {
            while (true)
            {
                if (ct.IsCancellationRequested || seq != _navigationSeq)
                {
                    return NotifyCancelled(new NavigationResult(NavigationStatus.Superseded, _currentMatch.Peek(), "Navigation superseded or cancelled."));
                }

                var candidate = RouteTable.Match(currentUrl);

                // Resolve declarative route-table redirects before running target activation guards.
                if (!string.IsNullOrEmpty(candidate.RedirectTo))
                {
                    if (++redirects > MaxRedirectDepth)
                    {
                        return NotifyFailed(new NavigationResult(
                            NavigationStatus.Failed,
                            fromMatch,
                            $"Redirect loop detected while navigating to '{rawUrl}' (exceeded {MaxRedirectDepth} hops)."));
                    }
                    currentUrl = candidate.RedirectTo!;
                    if (effectiveTrigger == NavigationTrigger.Push)
                    {
                        effectiveTrigger = NavigationTrigger.Push;
                    }
                    continue;
                }

                if (!forceReload && candidate.Location.Equals(fromMatch.Location) && candidate.IsNotFound == fromMatch.IsNotFound)
                {
                    _scheduler.Batch(() =>
                    {
                        _canGoBack.Value = History.CanGoBack;
                        _canGoForward.Value = History.CanGoForward;
                    });
                    var unchanged = new NavigationResult(NavigationStatus.Unchanged, fromMatch);
                    NavigationCompleted?.Invoke(unchanged);
                    return unchanged;
                }

                var navCtx = new NavigationContext(fromMatch, candidate, effectiveTrigger, Services, ct);

                // 1. Deactivation guards (deepest leaving route -> outermost leaving route)
                var commonPrefix = ComputeCommonPrefixLength(fromMatch.MatchedChain, candidate.MatchedChain, forceReload);
                for (var depth = fromMatch.MatchedChain.Count - 1; depth >= commonPrefix; depth--)
                {
                    var leavingRoute = fromMatch.MatchedChain[depth].Route;
                    _activeOutletComponents.TryGetValue(depth, out var activeComp);

                    for (var g = 0; g < leavingRoute.CanDeactivateGuards.Count; g++)
                    {
                        var guardRes = await leavingRoute.CanDeactivateGuards[g].CanDeactivateAsync(navCtx, activeComp);
                        if (seq != _navigationSeq || ct.IsCancellationRequested)
                        {
                            return NotifyCancelled(new NavigationResult(NavigationStatus.Superseded, _currentMatch.Peek(), "Navigation superseded during deactivation guard."));
                        }

                        if (guardRes.Outcome == NavigationGuardOutcome.Cancel)
                        {
                            RestoreExternalHistoryOnCancel(trigger, fromMatch);
                            return NotifyCancelled(new NavigationResult(NavigationStatus.Cancelled, fromMatch, guardRes.Reason ?? "Blocked by CanDeactivate guard."));
                        }
                        if (guardRes.Outcome == NavigationGuardOutcome.Redirect && !string.IsNullOrEmpty(guardRes.RedirectUrl))
                        {
                            if (++redirects > MaxRedirectDepth)
                            {
                                return NotifyFailed(new NavigationResult(NavigationStatus.Failed, fromMatch, "Redirect loop detected in CanDeactivate guard."));
                            }
                            currentUrl = guardRes.RedirectUrl!;
                            effectiveTrigger = guardRes.ReplaceHistory ? NavigationTrigger.Replace : NavigationTrigger.Push;
                            effectiveDelta = 0;
                            goto RestartCandidate;
                        }
                    }

                    if (activeComp is ICanDeactivateAware aware)
                    {
                        var awareRes = await aware.CanDeactivateAsync(navCtx);
                        if (seq != _navigationSeq || ct.IsCancellationRequested)
                        {
                            return NotifyCancelled(new NavigationResult(NavigationStatus.Superseded, _currentMatch.Peek(), "Navigation superseded during ICanDeactivateAware."));
                        }

                        if (awareRes.Outcome == NavigationGuardOutcome.Cancel)
                        {
                            RestoreExternalHistoryOnCancel(trigger, fromMatch);
                            return NotifyCancelled(new NavigationResult(NavigationStatus.Cancelled, fromMatch, awareRes.Reason ?? "Blocked by active component."));
                        }
                        if (awareRes.Outcome == NavigationGuardOutcome.Redirect && !string.IsNullOrEmpty(awareRes.RedirectUrl))
                        {
                            if (++redirects > MaxRedirectDepth)
                            {
                                return NotifyFailed(new NavigationResult(NavigationStatus.Failed, fromMatch, "Redirect loop detected in ICanDeactivateAware."));
                            }
                            currentUrl = awareRes.RedirectUrl!;
                            effectiveTrigger = awareRes.ReplaceHistory ? NavigationTrigger.Replace : NavigationTrigger.Push;
                            effectiveDelta = 0;
                            goto RestartCandidate;
                        }
                    }
                }

                // 2. Global before-each guards
                var globalSnapshot = _globalBeforeGuards.ToArray();
                for (var g = 0; g < globalSnapshot.Length; g++)
                {
                    var guardRes = await globalSnapshot[g].CanActivateAsync(navCtx);
                    if (seq != _navigationSeq || ct.IsCancellationRequested)
                    {
                        return NotifyCancelled(new NavigationResult(NavigationStatus.Superseded, _currentMatch.Peek(), "Navigation superseded during global guard."));
                    }

                    if (guardRes.Outcome == NavigationGuardOutcome.Cancel)
                    {
                        RestoreExternalHistoryOnCancel(trigger, fromMatch);
                        return NotifyCancelled(new NavigationResult(NavigationStatus.Cancelled, fromMatch, guardRes.Reason ?? "Blocked by global BeforeEach guard."));
                    }
                    if (guardRes.Outcome == NavigationGuardOutcome.Redirect && !string.IsNullOrEmpty(guardRes.RedirectUrl))
                    {
                        if (++redirects > MaxRedirectDepth)
                        {
                            return NotifyFailed(new NavigationResult(NavigationStatus.Failed, fromMatch, "Redirect loop detected in global BeforeEach guard."));
                        }
                        currentUrl = guardRes.RedirectUrl!;
                        effectiveTrigger = guardRes.ReplaceHistory ? NavigationTrigger.Replace : NavigationTrigger.Push;
                        effectiveDelta = 0;
                        goto RestartCandidate;
                    }
                }

                // 3. Per-route activation guards (outermost entering route -> deepest leaf route)
                for (var depth = commonPrefix; depth < candidate.MatchedChain.Count; depth++)
                {
                    var enteringRoute = candidate.MatchedChain[depth].Route;
                    for (var g = 0; g < enteringRoute.CanActivateGuards.Count; g++)
                    {
                        var guardRes = await enteringRoute.CanActivateGuards[g].CanActivateAsync(navCtx);
                        if (seq != _navigationSeq || ct.IsCancellationRequested)
                        {
                            return NotifyCancelled(new NavigationResult(NavigationStatus.Superseded, _currentMatch.Peek(), "Navigation superseded during CanActivate guard."));
                        }

                        if (guardRes.Outcome == NavigationGuardOutcome.Cancel)
                        {
                            RestoreExternalHistoryOnCancel(trigger, fromMatch);
                            return NotifyCancelled(new NavigationResult(NavigationStatus.Cancelled, fromMatch, guardRes.Reason ?? "Blocked by CanActivate guard."));
                        }
                        if (guardRes.Outcome == NavigationGuardOutcome.Redirect && !string.IsNullOrEmpty(guardRes.RedirectUrl))
                        {
                            if (++redirects > MaxRedirectDepth)
                            {
                                return NotifyFailed(new NavigationResult(NavigationStatus.Failed, fromMatch, "Redirect loop detected in CanActivate guard."));
                            }
                            currentUrl = guardRes.RedirectUrl!;
                            effectiveTrigger = guardRes.ReplaceHistory ? NavigationTrigger.Replace : NavigationTrigger.Push;
                            effectiveDelta = 0;
                            goto RestartCandidate;
                        }
                    }
                }

                // 4. Commit history mutation & reactive signals atomically
                if (effectiveDelta != 0)
                {
                    _ = History.TryGo(effectiveDelta, out _);
                    if (redirects > 0)
                    {
                        History.Replace(candidate.Location.FullPath);
                    }
                }
                else if (effectiveTrigger == NavigationTrigger.Push)
                {
                    History.Push(candidate.Location.FullPath);
                }
                else if (effectiveTrigger == NavigationTrigger.Replace || (effectiveTrigger == NavigationTrigger.External && redirects > 0))
                {
                    History.Replace(candidate.Location.FullPath);
                }

                _scheduler.Batch(() =>
                {
                    _currentMatch.Value = candidate;
                    _currentLocation.Value = candidate.Location;
                    _canGoBack.Value = History.CanGoBack;
                    _canGoForward.Value = History.CanGoForward;
                    if (forceReload)
                    {
                        _reloadVersion.Value++;
                    }
                });

                var succeeded = new NavigationResult(NavigationStatus.Succeeded, candidate);
                NavigationCompleted?.Invoke(succeeded);
                var afterSnapshot = _afterHooks.ToArray();
                for (var i = 0; i < afterSnapshot.Length; i++)
                {
                    afterSnapshot[i](succeeded);
                }
                return succeeded;

            RestartCandidate:
                continue;
            }
        }
        catch (OperationCanceledException)
        {
            return NotifyCancelled(new NavigationResult(NavigationStatus.Superseded, _currentMatch.Peek(), "Navigation cancelled."));
        }
        catch (Exception ex)
        {
            return NotifyFailed(new NavigationResult(NavigationStatus.Failed, fromMatch, ex.Message, ex));
        }
        finally
        {
            if (seq == _navigationSeq && !_disposed)
            {
                _isNavigating.Value = false;
            }
        }
    }

    private RouteMatch ResolveRedirectsSync(RouteMatch initial)
    {
        var current = initial;
        var hops = 0;
        while (!string.IsNullOrEmpty(current.RedirectTo) && ++hops <= MaxRedirectDepth)
        {
            current = RouteTable.Match(current.RedirectTo);
        }
        return current;
    }

    private static int ComputeCommonPrefixLength(
        IReadOnlyList<MatchedRouteSegment> fromChain,
        IReadOnlyList<MatchedRouteSegment> toChain,
        bool forceReload)
    {
        if (forceReload)
        {
            return 0;
        }

        var max = Math.Min(fromChain.Count, toChain.Count);
        var i = 0;
        while (i < max
               && ReferenceEquals(fromChain[i].Route, toChain[i].Route)
               && fromChain[i].Params.ValuesEqual(toChain[i].Params))
        {
            i++;
        }
        return i;
    }

    private NavigationResult NotifyCancelled(NavigationResult result)
    {
        NavigationCancelled?.Invoke(result);
        return result;
    }

    private NavigationResult NotifyFailed(NavigationResult result)
    {
        NavigationFailed?.Invoke(result);
        return result;
    }

    private void OnExternalNavigationRequested(string fullPath)
    {
        if (_disposed) return;
        var navTask = NavigateInternalAsync(fullPath, NavigationTrigger.External, historyDelta: 0, forceReload: false, CancellationToken.None);
        if (!navTask.IsCompleted)
        {
            _ = navTask.AsTask();
        }
        else
        {
            _ = navTask.GetAwaiter().GetResult();
        }
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        History.ExternalNavigationRequested -= OnExternalNavigationRequested;
        _activeNavCts?.Cancel();
        _activeNavCts?.Dispose();
        _activeNavCts = null;
        _activeOutletComponents.Clear();
        _globalBeforeGuards.Clear();
        _afterHooks.Clear();
        if (_ownsHistory)
        {
            History.Dispose();
        }
    }
}
