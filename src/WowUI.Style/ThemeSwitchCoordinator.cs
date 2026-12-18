using WowUI.Core;

namespace WowUI.Style;

/// <summary>
/// Resolves (or retrieves from <see cref="StyleSheetCache"/>) the active stylesheet handle for a single component type
/// under the target <see cref="ResolvedTheme"/>.
/// </summary>
public delegate StyleSheetHandle ComponentStyleSheetResolver(in ResolvedTheme theme, StyleSheetCache cache);

/// <summary>
/// Telemetry returned by <see cref="ThemeSwitchCoordinator.SwitchTheme"/> measuring stylesheet evaluations,
/// cache reuse, mounted vs. unmounted component types, and layout impact.
/// </summary>
public readonly record struct ThemeSwitchStats(
    uint ThemeHash,
    StyleChangeImpact Impact,
    int MountedComponentTypeCount,
    int UnmountedComponentTypeCount,
    int StyleSheetsEvaluated,
    int StyleSheetsReusedFromCache,
    int NodesResolved,
    bool LayoutRequired);

/// <summary>
/// Zero-reflection theme-switch coordinator that tracks mounted component types by reference count so switching themes:
/// (1) evaluates CSS-in-C# stylesheets ONLY for currently mounted component types (never per-node, never unmounted types),
/// (2) reuses cached stylesheets via <see cref="StyleSheetCache"/> across theme revisits with zero allocation, and
/// (3) resolves the entire <see cref="NodeArena"/> subtree in a single top-down pass.
/// </summary>
public sealed class ThemeSwitchCoordinator
{
    private sealed class ComponentTypeEntry(ComponentStyleKey styleKey, ComponentStyleSheetResolver resolver)
    {
        public readonly ComponentStyleKey StyleKey = styleKey;
        public ComponentStyleSheetResolver Resolver = resolver;
        public int MountedInstances;
        public ResolvedStyleSheet? ActiveGlobalSheet;
    }

    private readonly record struct ThemeNodeColorSnapshot(
        NodeId Node,
        uint BackgroundRgba,
        uint TextColorRgba,
        uint BorderColorRgba);

    private readonly List<ComponentTypeEntry> _entries = new();
    private readonly Dictionary<ushort, int> _scopeToIndex = new();
    private List<ThemeNodeColorSnapshot>? _transitionColorScratch;
    private int _mountedTypeCount;

    /// <summary>Total number of registered component types (mounted + unmounted).</summary>
    public int RegisteredComponentTypeCount => _entries.Count;

    /// <summary>Number of registered component types with at least one mounted instance.</summary>
    public int MountedComponentTypeCount => _mountedTypeCount;

    /// <summary>Registers a component type whose stylesheet depends on <see cref="AliasToken"/>.</summary>
    public void RegisterComponentType(ComponentStyleKey styleKey, TokenStyleFactory<AliasToken> factory)
    {
        ArgumentNullException.ThrowIfNull(factory);
        RegisterComponentType(styleKey, (in ResolvedTheme theme, StyleSheetCache cache) =>
        {
            var alias = theme.Alias;
            return cache.GetOrCreate(in theme, styleKey, in alias, 0u, factory);
        });
    }

    /// <summary>Registers a component type whose stylesheet depends on <see cref="MapToken"/>.</summary>
    public void RegisterComponentType(ComponentStyleKey styleKey, TokenStyleFactory<MapToken> factory)
    {
        ArgumentNullException.ThrowIfNull(factory);
        RegisterComponentType(styleKey, (in ResolvedTheme theme, StyleSheetCache cache) =>
        {
            var map = theme.Alias.Map;
            return cache.GetOrCreate(in theme, styleKey, in map, 0u, factory);
        });
    }

    /// <summary>Registers a component type whose stylesheet depends on <see cref="SeedToken"/>.</summary>
    public void RegisterComponentType(ComponentStyleKey styleKey, TokenStyleFactory<SeedToken> factory)
    {
        ArgumentNullException.ThrowIfNull(factory);
        RegisterComponentType(styleKey, (in ResolvedTheme theme, StyleSheetCache cache) =>
        {
            var seed = theme.Alias.Map.Seed;
            return cache.GetOrCreate(in theme, styleKey, in seed, 0u, factory);
        });
    }

    /// <summary>
    /// Registers a component type whose stylesheet depends on a zero-reflection <see cref="IComponentToken{TSelf}"/>.
    /// </summary>
    public void RegisterComponentType<TToken>(ComponentStyleKey styleKey, TokenStyleFactory<TToken> factory)
        where TToken : struct, IComponentToken<TToken>
    {
        ArgumentNullException.ThrowIfNull(factory);
        RegisterComponentType(styleKey, (in ResolvedTheme theme, StyleSheetCache cache) =>
        {
            var alias = theme.Alias;
            var token = TToken.FromAlias(in alias);
            return cache.GetOrCreate(in theme, styleKey, in token, 0u, factory);
        });
    }

    /// <summary>
    /// Registers a component type with a custom component token derivation and patch hash provider (e.g. ButtonTokenPatch).
    /// </summary>
    public void RegisterComponentType<TToken>(
        ComponentStyleKey styleKey,
        TokenStyleFactory<TToken> factory,
        Func<ResolvedTheme, (TToken Token, uint ComponentTokenHash)> tokenProvider)
        where TToken : struct
    {
        ArgumentNullException.ThrowIfNull(factory);
        ArgumentNullException.ThrowIfNull(tokenProvider);
        RegisterComponentType(styleKey, (in ResolvedTheme theme, StyleSheetCache cache) =>
        {
            var (token, hash) = tokenProvider(theme);
            return cache.GetOrCreate(in theme, styleKey, in token, hash, factory);
        });
    }

    /// <summary>Registers (or updates) a custom stylesheet resolver for <paramref name="styleKey"/>.</summary>
    public void RegisterComponentType(ComponentStyleKey styleKey, ComponentStyleSheetResolver resolver)
    {
        ArgumentNullException.ThrowIfNull(resolver);
        if (_scopeToIndex.TryGetValue(styleKey.ScopeId, out var existingIdx))
        {
            _entries[existingIdx].Resolver = resolver;
            return;
        }

        _scopeToIndex[styleKey.ScopeId] = _entries.Count;
        _entries.Add(new ComponentTypeEntry(styleKey, resolver));
    }

    /// <summary>Increments the mounted instance count for <paramref name="styleKey"/>.</summary>
    public void MountComponentType(ComponentStyleKey styleKey)
    {
        if (!_scopeToIndex.TryGetValue(styleKey.ScopeId, out var idx))
        {
            throw new InvalidOperationException($"Component style key '{styleKey.Name}' (scope {styleKey.ScopeId}) is not registered.");
        }

        var entry = _entries[idx];
        if (entry.MountedInstances == 0)
        {
            _mountedTypeCount++;
        }
        entry.MountedInstances++;
    }

    /// <summary>Decrements the mounted instance count for <paramref name="styleKey"/>.</summary>
    public void UnmountComponentType(ComponentStyleKey styleKey)
    {
        if (!_scopeToIndex.TryGetValue(styleKey.ScopeId, out var idx))
        {
            return;
        }

        var entry = _entries[idx];
        if (entry.MountedInstances <= 0)
        {
            return;
        }

        entry.MountedInstances--;
        if (entry.MountedInstances == 0)
        {
            _mountedTypeCount--;
        }
    }

    /// <summary>Returns the current number of mounted instances for the given scope identifier.</summary>
    public int GetMountedInstanceCount(ushort scopeId)
        => _scopeToIndex.TryGetValue(scopeId, out var idx) ? _entries[idx].MountedInstances : 0;

    /// <summary>
    /// Evaluates or retrieves cached stylesheets ONLY for currently mounted component types,
    /// registers them on <paramref name="arena"/>, and resolves the entire tree in one top-down pass.
    /// </summary>
    public ThemeSwitchStats SwitchTheme(
        NodeArena arena,
        NodeId root,
        in ResolvedTheme theme,
        StyleSheetCache cache)
    {
        ArgumentNullException.ThrowIfNull(arena);
        ArgumentNullException.ThrowIfNull(cache);

        var mountedTypes = 0;
        var unmountedTypes = 0;
        var evaluated = 0;
        var reused = 0;

        for (var i = 0; i < _entries.Count; i++)
        {
            var entry = _entries[i];
            if (entry.MountedInstances <= 0)
            {
                if (entry.ActiveGlobalSheet is not null)
                {
                    StyleResolver.RemoveGlobalStyleSheet(arena, entry.ActiveGlobalSheet);
                    entry.ActiveGlobalSheet = null;
                }
                unmountedTypes++;
                continue;
            }

            mountedTypes++;
            var missesBefore = cache.CacheMisses;
            var hitsBefore = cache.CacheHits;

            var handle = entry.Resolver(in theme, cache);
            if (cache.CacheMisses > missesBefore) evaluated++;
            else if (cache.CacheHits > hitsBefore) reused++;

            if (cache.TryGetSheet(handle, out var sheet) && sheet is not null)
            {
                if (sheet.IsScoped)
                {
                    StyleResolver.RegisterScopedStyleSheet(arena, sheet);
                }
                else
                {
                    if (entry.ActiveGlobalSheet is not null && !ReferenceEquals(entry.ActiveGlobalSheet, sheet))
                    {
                        StyleResolver.RemoveGlobalStyleSheet(arena, entry.ActiveGlobalSheet);
                    }
                    StyleResolver.AddGlobalStyleSheet(arena, sheet);
                    entry.ActiveGlobalSheet = sheet;
                }
            }
        }

        var impact = StyleResolver.ResolveTree(arena, root, out var nodesResolved);
        return new ThemeSwitchStats(
            ThemeHash: theme.ThemeHash,
            Impact: impact,
            MountedComponentTypeCount: mountedTypes,
            UnmountedComponentTypeCount: unmountedTypes,
            StyleSheetsEvaluated: evaluated,
            StyleSheetsReusedFromCache: reused,
            NodesResolved: nodesResolved,
            LayoutRequired: (impact & StyleChangeImpact.LayoutAffecting) != 0);
    }

    /// <summary>
    /// Opt-in smooth theme switch overload (decision <c>D-04</c>).
    /// When <paramref name="transition"/> is disabled, <paramref name="animations"/> is <see langword="null"/>,
    /// <c>animations.MotionEnabled</c> is <see langword="false"/>, or <c>transition.RespectSeedMotion</c> is enabled
    /// while <c>theme.Alias.Map.Seed.Motion</c> is <see langword="false"/>, executes the exact instant single-frame
    /// switch path with zero transition overhead. Otherwise captures previous <c>PaintOnly</c> colors
    /// (<c>Background</c>, <c>Color</c>, <c>BorderColor</c>) on live nodes and drives smooth zero-relayout transitions.
    /// </summary>
    public ThemeSwitchStats SwitchTheme(
        NodeArena arena,
        NodeId root,
        in ResolvedTheme theme,
        StyleSheetCache cache,
        AnimationController? animations,
        ThemeTransitionOptions transition)
    {
        ArgumentNullException.ThrowIfNull(arena);
        ArgumentNullException.ThrowIfNull(cache);

        var shouldAnimate = animations is not null
            && transition.Enabled
            && transition.DurationMs > 0f
            && animations.MotionEnabled
            && (!transition.RespectSeedMotion || theme.Alias.Map.Seed.Motion)
            && arena.IsAlive(root);

        if (!shouldAnimate)
        {
            if (animations is not null && animations.HasActiveAnimations && arena.IsAlive(root))
            {
                animations.CancelThemeColorTransitionsInSubtree(arena, root);
            }
            return SwitchTheme(arena, root, in theme, cache);
        }

        var scratch = _transitionColorScratch ??= new List<ThemeNodeColorSnapshot>(64);
        scratch.Clear();
        CaptureSubtreeColors(arena, root, scratch);

        const AnimatableProperty themeColorMask =
            AnimatableProperty.Background | AnimatableProperty.Color | AnimatableProperty.BorderColor;
        var arenaState = ArenaStyleState.GetOrCreate(arena);
        var prevSuppressed = arenaState.SuppressedTransitionProperties;
        arenaState.SuppressedTransitionProperties = prevSuppressed | themeColorMask;
        ThemeSwitchStats stats;
        try
        {
            stats = SwitchTheme(arena, root, in theme, cache);
        }
        finally
        {
            arenaState.SuppressedTransitionProperties = prevSuppressed;
        }

        for (var i = 0; i < scratch.Count; i++)
        {
            var snap = scratch[i];
            if (!arena.IsAlive(snap.Node)) continue;

            ref var nextVisual = ref arena.GetVisualStyle(snap.Node);
            var targetBg = nextVisual.BackgroundRgba;
            var targetText = nextVisual.TextColorRgba;
            var targetBorder = nextVisual.BorderColorRgba;

            if (snap.BackgroundRgba != targetBg)
            {
                animations!.StartTransitionFromPackedColor(
                    arena, snap.Node, AnimatableProperty.Background,
                    snap.BackgroundRgba, targetBg, transition.DurationMs, transition.Easing);
            }
            else if (animations!.HasActiveAnimations)
            {
                animations.CancelSingleTransition(snap.Node, AnimatableProperty.Background);
            }

            if (snap.TextColorRgba != targetText)
            {
                animations!.StartTransitionFromPackedColor(
                    arena, snap.Node, AnimatableProperty.Color,
                    snap.TextColorRgba, targetText, transition.DurationMs, transition.Easing);
            }
            else if (animations!.HasActiveAnimations)
            {
                animations.CancelSingleTransition(snap.Node, AnimatableProperty.Color);
            }

            if (snap.BorderColorRgba != targetBorder)
            {
                animations!.StartTransitionFromPackedColor(
                    arena, snap.Node, AnimatableProperty.BorderColor,
                    snap.BorderColorRgba, targetBorder, transition.DurationMs, transition.Easing);
            }
            else if (animations!.HasActiveAnimations)
            {
                animations.CancelSingleTransition(snap.Node, AnimatableProperty.BorderColor);
            }
        }

        scratch.Clear();
        return stats;
    }

    private static void CaptureSubtreeColors(NodeArena arena, NodeId node, List<ThemeNodeColorSnapshot> sink)
    {
        if (!arena.IsAlive(node)) return;

        ref var visual = ref arena.GetVisualStyle(node);
        sink.Add(new ThemeNodeColorSnapshot(node, visual.BackgroundRgba, visual.TextColorRgba, visual.BorderColorRgba));

        var child = arena.GetTopology(node).FirstChild;
        while (!child.IsNone)
        {
            if (arena.IsAlive(child))
            {
                CaptureSubtreeColors(arena, child, sink);
            }
            child = arena.GetTopology(child).NextSibling;
        }
    }
}
