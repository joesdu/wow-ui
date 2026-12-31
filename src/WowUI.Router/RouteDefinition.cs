using System.Collections.ObjectModel;
using WowUI.Core;

namespace WowUI.Router;

/// <summary>
/// Context passed to route component factories containing the active <see cref="Location"/>, extracted
/// <see cref="Params"/>, <see cref="Query"/>, <see cref="Router"/>, and optional DI <see cref="Services"/>.
/// </summary>
public sealed class RouteActivationContext
{
    internal RouteActivationContext(
        RouteLocation location,
        RouteParameters parameters,
        RouteDefinition route,
        WowRouter router,
        IServiceProvider? services,
        int outletDepth)
    {
        Location = location;
        Params = parameters;
        Route = route;
        Router = router;
        Services = services;
        OutletDepth = outletDepth;
    }

    /// <summary>Active normalized route location.</summary>
    public RouteLocation Location { get; }

    /// <summary>Extracted path parameters across the matched route chain.</summary>
    public RouteParameters Params { get; }

    /// <summary>Decoded query string parameters.</summary>
    public RouteQuery Query => Location.Query;

    /// <summary>The <see cref="RouteDefinition"/> being activated at this outlet depth.</summary>
    public RouteDefinition Route { get; }

    /// <summary>The owning <see cref="WowRouter"/> instance.</summary>
    public WowRouter Router { get; }

    /// <summary>Optional application <see cref="IServiceProvider"/> when hosted via <c>UseRouter()</c>.</summary>
    public IServiceProvider? Services { get; }

    /// <summary>Zero-based nesting depth of the <see cref="RouterOutlet"/> mounting this component.</summary>
    public int OutletDepth { get; }
}

/// <summary>Zero-reflection factory delegate producing a <see cref="WowComponent"/> for a matched route.</summary>
public delegate WowComponent RouteComponentFactory(RouteActivationContext context);

/// <summary>Immutable definition of one node in a <see cref="RouteTable"/> (page, nested layout, redirect, or fallback).</summary>
public sealed class RouteDefinition
{
    private static readonly IReadOnlyDictionary<string, object?> EmptyMeta =
        new ReadOnlyDictionary<string, object?>(new Dictionary<string, object?>(0, StringComparer.OrdinalIgnoreCase));

    internal RouteDefinition(
        string segmentPattern,
        string fullPattern,
        string? name,
        RouteComponentFactory? componentFactory,
        string? redirectTo,
        bool isFallback,
        bool caseSensitive,
        IReadOnlyList<RouteDefinition> children,
        IReadOnlyList<IRouteCanActivateGuard> canActivateGuards,
        IReadOnlyList<IRouteCanDeactivateGuard> canDeactivateGuards,
        IReadOnlyDictionary<string, object?>? meta)
    {
        SegmentPattern = segmentPattern;
        FullPattern = fullPattern;
        CompiledSegment = RoutePattern.Parse(segmentPattern, caseSensitive);
        CompiledFull = RoutePattern.Parse(fullPattern, caseSensitive);
        Name = name;
        ComponentFactory = componentFactory;
        RedirectTo = redirectTo;
        IsFallback = isFallback;
        CaseSensitive = caseSensitive;
        Children = children;
        CanActivateGuards = canActivateGuards;
        CanDeactivateGuards = canDeactivateGuards;
        Meta = meta is { Count: > 0 } ? meta : EmptyMeta;
    }

    /// <summary>Pattern segment relative to the parent route (e.g. <c>"settings"</c>, <c>":id:int"</c>, or <c>"/"</c>).</summary>
    public string SegmentPattern { get; }

    /// <summary>Full combined pattern from root to this route (e.g. <c>"/dashboard/settings"</c>).</summary>
    public string FullPattern { get; }

    /// <summary>Compiled pattern for this segment alone.</summary>
    public RoutePattern CompiledSegment { get; }

    /// <summary>Compiled full pattern from root to this route.</summary>
    public RoutePattern CompiledFull { get; }

    /// <summary>Optional unique route name used by <see cref="WowRouter.NavigateByNameAsync"/>.</summary>
    public string? Name { get; }

    /// <summary>Component factory for this route, or <see langword="null"/> for pure redirects.</summary>
    public RouteComponentFactory? ComponentFactory { get; }

    /// <summary>Optional target URL for redirect routes.</summary>
    public string? RedirectTo { get; }

    /// <summary>True when this route is the fallback (404 / Not Found) route.</summary>
    public bool IsFallback { get; }

    /// <summary>Whether static segments match case-sensitively.</summary>
    public bool CaseSensitive { get; }

    /// <summary>Nested child routes rendered inside this route component's <see cref="RouterOutlet"/>.</summary>
    public IReadOnlyList<RouteDefinition> Children { get; }

    /// <summary>Activation guards evaluated before entering this route.</summary>
    public IReadOnlyList<IRouteCanActivateGuard> CanActivateGuards { get; }

    /// <summary>Deactivation guards evaluated before leaving this route.</summary>
    public IReadOnlyList<IRouteCanDeactivateGuard> CanDeactivateGuards { get; }

    /// <summary>Arbitrary immutable route metadata (for example titles or auth requirements).</summary>
    public IReadOnlyDictionary<string, object?> Meta { get; }
}

/// <summary>Fluent configurator for an individual route entry (name, metadata, guards, and nested children).</summary>
public sealed class RouteEntryBuilder
{
    private readonly string _segmentPattern;
    private readonly RouteComponentFactory? _componentFactory;
    private readonly string? _redirectTo;
    private readonly List<RouteEntryBuilder> _children = [];
    private readonly List<IRouteCanActivateGuard> _canActivate = [];
    private readonly List<IRouteCanDeactivateGuard> _canDeactivate = [];
    private Dictionary<string, object?>? _meta;
    private string? _name;
    private bool _caseSensitive;

    internal RouteEntryBuilder(string segmentPattern, RouteComponentFactory? componentFactory, string? redirectTo)
    {
        _segmentPattern = segmentPattern;
        _componentFactory = componentFactory;
        _redirectTo = redirectTo;
    }

    /// <summary>Assigns a unique name to this route for named navigation via <see cref="WowRouter.NavigateByNameAsync"/>.</summary>
    public RouteEntryBuilder Name(string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        _name = name.Trim();
        return this;
    }

    /// <summary>Enables or disables case-sensitive static segment matching for this route.</summary>
    public RouteEntryBuilder CaseSensitive(bool enabled = true)
    {
        _caseSensitive = enabled;
        return this;
    }

    /// <summary>Attaches arbitrary metadata (such as page title or role tags) to this route.</summary>
    public RouteEntryBuilder Meta(string key, object? value)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        _meta ??= [with(StringComparer.OrdinalIgnoreCase)];
        _meta[key] = value;
        return this;
    }

    /// <summary>Adds an activation guard evaluated before entering this route.</summary>
    public RouteEntryBuilder CanActivate(IRouteCanActivateGuard guard)
    {
        ArgumentNullException.ThrowIfNull(guard);
        _canActivate.Add(guard);
        return this;
    }

    /// <summary>Adds a synchronous activation guard delegate.</summary>
    public RouteEntryBuilder CanActivate(Func<NavigationContext, NavigationGuardResult> guard)
    {
        ArgumentNullException.ThrowIfNull(guard);
        _canActivate.Add(new DelegateCanActivateGuard(ctx => ValueTask.FromResult(guard(ctx))));
        return this;
    }

    /// <summary>Adds an asynchronous activation guard delegate.</summary>
    public RouteEntryBuilder CanActivate(Func<NavigationContext, ValueTask<NavigationGuardResult>> guard)
    {
        ArgumentNullException.ThrowIfNull(guard);
        _canActivate.Add(new DelegateCanActivateGuard(guard));
        return this;
    }

    /// <summary>Adds a deactivation guard evaluated before leaving this route.</summary>
    public RouteEntryBuilder CanDeactivate(IRouteCanDeactivateGuard guard)
    {
        ArgumentNullException.ThrowIfNull(guard);
        _canDeactivate.Add(guard);
        return this;
    }

    /// <summary>Adds a synchronous deactivation guard delegate.</summary>
    public RouteEntryBuilder CanDeactivate(Func<NavigationContext, WowComponent?, NavigationGuardResult> guard)
    {
        ArgumentNullException.ThrowIfNull(guard);
        _canDeactivate.Add(new DelegateCanDeactivateGuard((ctx, comp) => ValueTask.FromResult(guard(ctx, comp))));
        return this;
    }

    /// <summary>Adds an asynchronous deactivation guard delegate.</summary>
    public RouteEntryBuilder CanDeactivate(Func<NavigationContext, WowComponent?, ValueTask<NavigationGuardResult>> guard)
    {
        ArgumentNullException.ThrowIfNull(guard);
        _canDeactivate.Add(new DelegateCanDeactivateGuard(guard));
        return this;
    }

    /// <summary>Registers nested child routes rendered inside this layout component's <see cref="RouterOutlet"/>.</summary>
    public RouteEntryBuilder Children(Action<RouteTableBuilder> configureChildren)
    {
        ArgumentNullException.ThrowIfNull(configureChildren);
        var childBuilder = new RouteTableBuilder(isNested: true);
        configureChildren(childBuilder);
        _children.AddRange(childBuilder.Entries);
        return this;
    }

    internal RouteDefinition Build(string parentFullPattern, Dictionary<string, RouteDefinition> namedRoutes)
    {
        var fullPattern = RouteLocation.CombinePatterns(parentFullPattern, _segmentPattern);
        var builtChildren = new RouteDefinition[_children.Count];
        for (var i = 0; i < _children.Count; i++)
        {
            builtChildren[i] = _children[i].Build(fullPattern, namedRoutes);
        }

        var metaCopy = _meta is { Count: > 0 }
            ? new ReadOnlyDictionary<string, object?>(new Dictionary<string, object?>(_meta, StringComparer.OrdinalIgnoreCase))
            : null;

        var def = new RouteDefinition(
            segmentPattern: string.IsNullOrWhiteSpace(_segmentPattern) ? "/" : _segmentPattern.Trim(),
            fullPattern: fullPattern,
            name: _name,
            componentFactory: _componentFactory,
            redirectTo: _redirectTo,
            isFallback: false,
            caseSensitive: _caseSensitive,
            children: builtChildren,
            canActivateGuards: _canActivate.ToArray(),
            canDeactivateGuards: _canDeactivate.ToArray(),
            meta: metaCopy);

        if (!string.IsNullOrEmpty(def.Name) && !namedRoutes.TryAdd(def.Name, def))
        {
            throw new InvalidOperationException($"Duplicate route name '{def.Name}' registered in RouteTable.");
        }

        return def;
    }
}

/// <summary>Fluent builder producing an immutable, zero-reflection <see cref="RouteTable"/>.</summary>
public sealed class RouteTableBuilder
{
    private readonly bool _isNested;
    private RouteComponentFactory? _fallbackFactory;

    /// <summary>Creates a new root <see cref="RouteTableBuilder"/>.</summary>
    public RouteTableBuilder()
        : this(isNested: false)
    {
    }

    internal RouteTableBuilder(bool isNested)
    {
        _isNested = isNested;
    }

    internal List<RouteEntryBuilder> Entries { get; } = [];

    /// <summary>Maps <paramref name="pattern"/> to a component factory receiving <see cref="RouteActivationContext"/>.</summary>
    public RouteTableBuilder Map(string pattern, RouteComponentFactory factory, Action<RouteEntryBuilder>? configure = null)
    {
        ArgumentNullException.ThrowIfNull(factory);
        var entry = new RouteEntryBuilder(pattern ?? string.Empty, factory, redirectTo: null);
        configure?.Invoke(entry);
        Entries.Add(entry);
        return this;
    }

    /// <summary>Maps <paramref name="pattern"/> to a parameterless component factory.</summary>
    public RouteTableBuilder Map(string pattern, Func<WowComponent> factory, Action<RouteEntryBuilder>? configure = null)
    {
        ArgumentNullException.ThrowIfNull(factory);
        return Map(pattern, _ => factory(), configure);
    }

    /// <summary>Maps <paramref name="pattern"/> to <typeparamref name="TComponent"/> without reflection via <c>new()</c>.</summary>
    public RouteTableBuilder Map<TComponent>(string pattern, Action<RouteEntryBuilder>? configure = null)
        where TComponent : WowComponent, new()
        => Map(pattern, static _ => new TComponent(), configure);

    /// <summary>Maps <paramref name="pattern"/> to an automatic redirect toward <paramref name="redirectTo"/>.</summary>
    public RouteTableBuilder MapRedirect(string pattern, string redirectTo, Action<RouteEntryBuilder>? configure = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(redirectTo);
        var entry = new RouteEntryBuilder(pattern ?? string.Empty, componentFactory: null, redirectTo: redirectTo);
        configure?.Invoke(entry);
        Entries.Add(entry);
        return this;
    }

    /// <summary>Registers the fallback (Not Found / 404) component factory used when no route matches.</summary>
    public RouteTableBuilder MapFallback(RouteComponentFactory factory)
    {
        if (_isNested)
        {
            throw new InvalidOperationException("MapFallback is only supported at the root RouteTableBuilder level.");
        }
        ArgumentNullException.ThrowIfNull(factory);
        _fallbackFactory = factory;
        return this;
    }

    /// <summary>Registers a parameterless fallback (Not Found / 404) component factory.</summary>
    public RouteTableBuilder MapFallback(Func<WowComponent> factory)
    {
        ArgumentNullException.ThrowIfNull(factory);
        return MapFallback(_ => factory());
    }

    /// <summary>Registers <typeparamref name="TComponent"/> as the fallback (Not Found / 404) component without reflection.</summary>
    public RouteTableBuilder MapFallback<TComponent>()
        where TComponent : WowComponent, new()
        => MapFallback(static _ => new TComponent());

    /// <summary>Compiles all registered routes into an immutable <see cref="RouteTable"/>.</summary>
    public RouteTable Build()
    {
        var named = new Dictionary<string, RouteDefinition>(StringComparer.OrdinalIgnoreCase);
        var roots = new RouteDefinition[Entries.Count];
        for (var i = 0; i < Entries.Count; i++)
        {
            roots[i] = Entries[i].Build("/", named);
        }

        RouteDefinition? fallback = null;
        if (_fallbackFactory is not null)
        {
            fallback = new RouteDefinition(
                segmentPattern: "/*",
                fullPattern: "/*",
                name: null,
                componentFactory: _fallbackFactory,
                redirectTo: null,
                isFallback: true,
                caseSensitive: false,
                children: [],
                canActivateGuards: [],
                canDeactivateGuards: [],
                meta: null);
        }

        return new RouteTable(roots, named, fallback);
    }
}

/// <summary>
/// Immutable compiled route table resolving normalized URLs into specificity-ranked nested <see cref="RouteMatch"/> chains
/// with zero runtime reflection.
/// </summary>
public sealed class RouteTable
{
    private readonly RouteDefinition[] _routes;
    private readonly Dictionary<string, RouteDefinition> _namedRoutes;

    internal RouteTable(RouteDefinition[] routes, Dictionary<string, RouteDefinition> namedRoutes, RouteDefinition? fallback)
    {
        _routes = routes;
        _namedRoutes = namedRoutes;
        Fallback = fallback;
    }

    /// <summary>Top-level routes registered in this table.</summary>
    public IReadOnlyList<RouteDefinition> Routes => _routes;

    /// <summary>Optional fallback route rendered when no pattern matches.</summary>
    public RouteDefinition? Fallback { get; }

    /// <summary>Attempts to look up a named route registered via <see cref="RouteEntryBuilder.Name"/>.</summary>
    public bool TryGetByName(string name, out RouteDefinition? route)
    {
        if (!string.IsNullOrWhiteSpace(name) && _namedRoutes.TryGetValue(name.Trim(), out var found))
        {
            route = found;
            return true;
        }

        route = null;
        return false;
    }

    /// <summary>Matches <paramref name="rawUrl"/> against the compiled route tree.</summary>
    public RouteMatch Match(string? rawUrl) => Match(RouteLocation.Parse(rawUrl));

    /// <summary>Matches <paramref name="location"/> against the compiled route tree.</summary>
    public RouteMatch Match(RouteLocation location)
    {
        ArgumentNullException.ThrowIfNull(location);

        var pathSegments = location.Path == "/"
            ? []
            : location.Path[1..].Split('/', StringSplitOptions.RemoveEmptyEntries);

        List<MatchedRouteSegment>? bestChain = null;
        Dictionary<string, string>? bestParams = null;
        var bestScore = int.MinValue;
        string? bestRedirect = null;

        var workingChain = new List<MatchedRouteSegment>(4);
        var workingParams = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        MatchLevel(
            _routes,
            pathSegments,
            segmentStartIndex: 0,
            accumulatedScore: 0,
            workingChain,
            workingParams,
            ref bestChain,
            ref bestParams,
            ref bestScore,
            ref bestRedirect);

        if (bestChain is not null)
        {
            var finalParams = bestParams is { Count: > 0 } ? new RouteParameters(bestParams) : RouteParameters.Empty;
            return new RouteMatch(location, bestChain, finalParams, IsNotFound: false, RedirectTo: bestRedirect);
        }

        if (Fallback is not null)
        {
            var fallbackChain = new[] { new MatchedRouteSegment(Fallback, location.Path, RouteParameters.Empty) };
            return new RouteMatch(location, fallbackChain, RouteParameters.Empty, IsNotFound: true);
        }

        return new RouteMatch(location, [], RouteParameters.Empty, IsNotFound: true);
    }

    private static void MatchLevel(
        IReadOnlyList<RouteDefinition> candidates,
        string[] pathSegments,
        int segmentStartIndex,
        int accumulatedScore,
        List<MatchedRouteSegment> workingChain,
        Dictionary<string, string> workingParams,
        ref List<MatchedRouteSegment>? bestChain,
        ref Dictionary<string, string>? bestParams,
        ref int bestScore,
        ref string? bestRedirect)
    {
        var prefixCandidates = new List<RoutePrefixMatch>(2);
        for (var i = 0; i < candidates.Count; i++)
        {
            var route = candidates[i];
            var isRootEmptySegment = route.SegmentPattern == "/" && workingChain.Count > 0;

            prefixCandidates.Clear();
            if (isRootEmptySegment)
            {
                prefixCandidates.Add(new RoutePrefixMatch(0, route.CompiledSegment.SpecificityScore, null));
            }
            else
            {
                route.CompiledSegment.CollectPrefixMatches(pathSegments, segmentStartIndex, prefixCandidates);
            }

            if (prefixCandidates.Count == 0)
            {
                continue;
            }

            for (var p = 0; p < prefixCandidates.Count; p++)
            {
                var prefix = prefixCandidates[p];
                var nextIndex = segmentStartIndex + prefix.ConsumedSegments;
                var segScore = accumulatedScore + prefix.ConsumedScore;

                // Snapshot parameter state before descending
                var previousParamSnapshot = new Dictionary<string, string>(workingParams, StringComparer.OrdinalIgnoreCase);
                if (prefix.ExtractedParams is not null)
                {
                    foreach (var kv in prefix.ExtractedParams)
                    {
                        workingParams[kv.Key] = kv.Value;
                    }
                }

                var matchedPath = BuildPathPrefix(pathSegments, nextIndex);
                var segRecord = new MatchedRouteSegment(
                    route,
                    matchedPath,
                    prefix.ExtractedParams is { Count: > 0 } ? new RouteParameters(prefix.ExtractedParams) : RouteParameters.Empty);
                workingChain.Add(segRecord);

                // First try matching nested children (depth-first, preserving layout wrapper)
                if (route.Children.Count > 0)
                {
                    MatchLevel(
                        route.Children,
                        pathSegments,
                        nextIndex,
                        segScore,
                        workingChain,
                        workingParams,
                        ref bestChain,
                        ref bestParams,
                        ref bestScore,
                        ref bestRedirect);
                }

                // Can this route itself terminate the match?
                var consumedAll = nextIndex == pathSegments.Length;
                var canTerminate = consumedAll && (route.ComponentFactory is not null || !string.IsNullOrEmpty(route.RedirectTo));
                // Prefer exact child index match over layout-only match when both consume all segments
                var terminalScore = segScore + (route.Children.Count == 0 ? 1 : 0);

                if (canTerminate && terminalScore > bestScore)
                {
                    bestScore = terminalScore;
                    bestChain = [with(workingChain)];
                    bestParams = new Dictionary<string, string>(workingParams, StringComparer.OrdinalIgnoreCase);
                    bestRedirect = route.RedirectTo;
                }

                workingChain.RemoveAt(workingChain.Count - 1);
                workingParams.Clear();
                foreach (var kv in previousParamSnapshot)
                {
                    workingParams[kv.Key] = kv.Value;
                }
            }
        }
    }

    private static string BuildPathPrefix(string[] pathSegments, int count)
    {
        if (count <= 0) return "/";
        return "/" + string.Join('/', pathSegments, 0, count);
    }
}
