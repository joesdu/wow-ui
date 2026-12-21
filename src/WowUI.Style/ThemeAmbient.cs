using System.Runtime.CompilerServices;
using WowUI.Core;

namespace WowUI.Style;

/// <summary>
/// Arena-scoped ambient theme registry that automatically applies the active <see cref="ResolvedTheme"/> and
/// <see cref="StyleSheetCache"/> to every mounted <see cref="IThemeableComponent"/> (including statically nested
/// children, slot-projected children, and dynamically mounted <c>@if</c>/<c>@switch</c>/<c>@for</c> components)
/// and cascades updates on theme switches with zero reflection and zero subscription leaks.
/// </summary>
public static class ThemeAmbient
{
    private static readonly ConditionalWeakTable<NodeArena, ArenaThemeState> ArenaStates = new();

    /// <summary>
    /// Publishes <paramref name="theme"/> and <paramref name="cache"/> as the ambient theme for <paramref name="arena"/>
    /// and applies it to every mounted <see cref="IThemeableComponent"/> whose last applied theme version is stale.
    /// </summary>
    public static void Publish(NodeArena arena, in ResolvedTheme theme, StyleSheetCache cache)
    {
        ArgumentNullException.ThrowIfNull(arena);
        ArgumentNullException.ThrowIfNull(cache);

        var state = ArenaStates.GetValue(arena, static a => new ArenaThemeState(a));
        state.Publish(in theme, cache);
    }

    /// <summary>
    /// Returns <see langword="true"/> if an ambient theme has been published for <paramref name="arena"/>.
    /// </summary>
    public static bool TryGet(NodeArena arena, out ResolvedTheme theme, out StyleSheetCache? cache)
    {
        ArgumentNullException.ThrowIfNull(arena);
        if (ArenaStates.TryGetValue(arena, out var state) && state.HasTheme && state.Cache is not null)
        {
            theme = state.Theme;
            cache = state.Cache;
            return true;
        }

        theme = default;
        cache = null;
        return false;
    }

    /// <summary>
    /// Returns <see langword="true"/> when <paramref name="component"/> has already received the exact
    /// <paramref name="theme"/> and <paramref name="cache"/> published on <paramref name="arena"/>.
    /// </summary>
    public static bool IsApplied(NodeArena arena, IThemeableComponent component, in ResolvedTheme theme, StyleSheetCache cache)
    {
        ArgumentNullException.ThrowIfNull(arena);
        ArgumentNullException.ThrowIfNull(component);
        ArgumentNullException.ThrowIfNull(cache);

        return ArenaStates.TryGetValue(arena, out var state)
            && state.IsApplied(component, in theme, cache);
    }

    /// <summary>
    /// Recursively cascades <paramref name="theme"/> and <paramref name="cache"/> from <paramref name="parent"/> to all
    /// live descendant <see cref="IThemeableComponent"/> instances (both statically owned <see cref="WowComponent.MountedChildren"/>
    /// and dynamically mounted subtree descendants in <paramref name="arena"/>).
    /// Skipped cleanly in O(1) when invoked inside an active <see cref="Publish"/> or mount-hook pass to prevent duplicate application.
    /// </summary>
    public static void CascadeChildren(WowComponent parent, NodeArena arena, in ResolvedTheme theme, StyleSheetCache cache)
    {
        ArgumentNullException.ThrowIfNull(parent);
        ArgumentNullException.ThrowIfNull(arena);
        ArgumentNullException.ThrowIfNull(cache);

        if (ArenaStates.TryGetValue(arena, out var state))
        {
            if (parent is IThemeableComponent selfThemeable)
            {
                state.MarkAppliedIfMatching(selfThemeable, in theme, cache);
            }

            if (state.IsApplyingAmbient)
            {
                return;
            }
        }

        var visited = t_cascadeVisited;
        var isRootCascade = visited is null;
        if (isRootCascade)
        {
            visited = new List<WowComponent>(8);
            t_cascadeVisited = visited;
        }

        try
        {
            AddUnique(visited!, parent);
            CascadeOwnedChildren(parent, arena, in theme, cache, visited!, state);

            // Also cascade dynamically mounted descendants (@if / @switch / @for / slots) attached under parent.RootNode.
            var parentRoot = parent.RootNode;
            if (!parentRoot.IsNone && arena.IsAlive(parentRoot))
            {
                var mounted = arena.MountedComponents;
                if (mounted.Count > 1)
                {
                    List<WowComponent>? pending = null;
                    for (var i = 0; i < mounted.Count; i++)
                    {
                        var candidate = mounted[i];
                        if (candidate is IThemeableComponent
                            && !ContainsRef(visited!, candidate)
                            && !candidate.RootNode.IsNone
                            && arena.IsAlive(candidate.RootNode)
                            && IsDescendantOrSameRoot(arena, candidate.RootNode, parentRoot))
                        {
                            pending ??= new List<WowComponent>(4);
                            pending.Add(candidate);
                        }
                    }

                    if (pending is not null)
                    {
                        for (var i = 0; i < pending.Count; i++)
                        {
                            var childComp = pending[i];
                            if (childComp is IThemeableComponent childThemeable
                                && AddUnique(visited!, childComp)
                                && !childComp.RootNode.IsNone
                                && arena.IsAlive(childComp.RootNode))
                            {
                                state?.MarkAppliedIfMatching(childThemeable, in theme, cache);
                                childThemeable.ApplyTheme(arena, in theme, cache);
                            }
                        }
                    }
                }
            }
        }
        finally
        {
            if (isRootCascade)
            {
                t_cascadeVisited = null;
            }
        }
    }

    [ThreadStatic]
    private static List<WowComponent>? t_cascadeVisited;

    private static bool ContainsRef(List<WowComponent> list, WowComponent item)
    {
        for (var i = 0; i < list.Count; i++)
        {
            if (ReferenceEquals(list[i], item)) return true;
        }
        return false;
    }

    private static bool AddUnique(List<WowComponent> list, WowComponent item)
    {
        if (ContainsRef(list, item)) return false;
        list.Add(item);
        return true;
    }

    private static void CascadeOwnedChildren(
        WowComponent parent,
        NodeArena arena,
        in ResolvedTheme theme,
        StyleSheetCache cache,
        List<WowComponent> visited,
        ArenaThemeState? state)
    {
        var owned = parent.MountedChildren;
        for (var i = 0; i < owned.Count; i++)
        {
            var child = owned[i];
            if (!AddUnique(visited, child) || child.RootNode.IsNone || !arena.IsAlive(child.RootNode))
            {
                continue;
            }

            if (child is IThemeableComponent themeable)
            {
                state?.MarkAppliedIfMatching(themeable, in theme, cache);
                themeable.ApplyTheme(arena, in theme, cache);
            }
            else
            {
                CascadeOwnedChildren(child, arena, in theme, cache, visited, state);
            }
        }
    }

    private static bool IsDescendantOrSameRoot(NodeArena arena, NodeId candidate, NodeId ancestorRoot)
    {
        var cur = candidate;
        while (!cur.IsNone && arena.IsAlive(cur))
        {
            if (cur == ancestorRoot)
            {
                return true;
            }
            cur = arena.GetTopology(cur).Parent;
        }
        return false;
    }

    private sealed class ArenaThemeState
    {
        private readonly NodeArena _arena;
        private readonly List<WowComponent> _publishScratch = new(16);
        private object?[] _trackedKeys = new object?[16];
        private long[] _trackedVersions = new long[16];
        private int _trackedCount;

        private ResolvedTheme _theme;
        public bool HasTheme { get; private set; }
        public ResolvedTheme Theme => _theme;
        public StyleSheetCache? Cache { get; private set; }
        public long Version { get; private set; }
        public bool IsApplyingAmbient { get; private set; }

        public ArenaThemeState(NodeArena arena)
        {
            _arena = arena;
            _arena.ComponentMounted += OnComponentMounted;
            _arena.ComponentUnmounting += OnComponentUnmounting;
        }

        private bool TryGetAppliedVersion(object key, out long version)
        {
            for (var i = _trackedCount - 1; i >= 0; i--)
            {
                if (ReferenceEquals(_trackedKeys[i], key))
                {
                    version = _trackedVersions[i];
                    return true;
                }
            }
            version = 0;
            return false;
        }

        private void SetAppliedVersion(object key, long version)
        {
            for (var i = _trackedCount - 1; i >= 0; i--)
            {
                if (ReferenceEquals(_trackedKeys[i], key))
                {
                    _trackedVersions[i] = version;
                    return;
                }
            }

            if (_trackedCount == _trackedKeys.Length)
            {
                var nextCap = _trackedKeys.Length * 2;
                Array.Resize(ref _trackedKeys, nextCap);
                Array.Resize(ref _trackedVersions, nextCap);
            }
            _trackedKeys[_trackedCount] = key;
            _trackedVersions[_trackedCount] = version;
            _trackedCount++;
        }

        private void RemoveTracked(object key)
        {
            for (var i = _trackedCount - 1; i >= 0; i--)
            {
                if (ReferenceEquals(_trackedKeys[i], key))
                {
                    var last = --_trackedCount;
                    if (i != last)
                    {
                        _trackedKeys[i] = _trackedKeys[last];
                        _trackedVersions[i] = _trackedVersions[last];
                    }
                    _trackedKeys[last] = null;
                    _trackedVersions[last] = 0;
                    return;
                }
            }
        }

        public void Publish(in ResolvedTheme theme, StyleSheetCache cache)
        {
            if (!HasTheme || _theme.ThemeHash != theme.ThemeHash || !ReferenceEquals(Cache, cache))
            {
                _theme = theme;
                Cache = cache;
                HasTheme = true;
                Version++;
            }

            var mounted = _arena.MountedComponents;
            if (mounted.Count == 0)
            {
                return;
            }

            _publishScratch.Clear();
            for (var i = 0; i < mounted.Count; i++)
            {
                var comp = mounted[i];
                if (comp is IThemeableComponent
                    && !comp.RootNode.IsNone
                    && _arena.IsAlive(comp.RootNode)
                    && (!TryGetAppliedVersion(comp, out var applied) || applied != Version))
                {
                    _publishScratch.Add(comp);
                }
            }

            if (_publishScratch.Count == 0)
            {
                return;
            }

            var prevApplying = IsApplyingAmbient;
            IsApplyingAmbient = true;
            try
            {
                for (var i = 0; i < _publishScratch.Count; i++)
                {
                    var comp = _publishScratch[i];
                    if (comp.RootNode.IsNone || !_arena.IsAlive(comp.RootNode) || comp is not IThemeableComponent themeable)
                    {
                        continue;
                    }
                    if (TryGetAppliedVersion(comp, out var applied) && applied == Version)
                    {
                        continue;
                    }

                    SetAppliedVersion(comp, Version);
                    themeable.ApplyTheme(_arena, in _theme, Cache!);
                }
            }
            finally
            {
                _publishScratch.Clear();
                IsApplyingAmbient = prevApplying;
            }
        }

        public bool IsApplied(IThemeableComponent component, in ResolvedTheme theme, StyleSheetCache cache)
            => HasTheme
                && _theme.ThemeHash == theme.ThemeHash
                && ReferenceEquals(Cache, cache)
                && TryGetAppliedVersion(component, out var applied)
                && applied == Version;

        public void MarkAppliedIfMatching(IThemeableComponent component, in ResolvedTheme theme, StyleSheetCache cache)
        {
            if (HasTheme && _theme.ThemeHash == theme.ThemeHash && ReferenceEquals(Cache, cache))
            {
                SetAppliedVersion(component, Version);
            }
        }

        private void OnComponentMounted(NodeArena arena, WowComponent component)
        {
            if (!HasTheme || Cache is null || IsApplyingAmbient)
            {
                return;
            }

            if (component is not IThemeableComponent themeable
                || component.RootNode.IsNone
                || !arena.IsAlive(component.RootNode))
            {
                return;
            }

            if (TryGetAppliedVersion(component, out var applied) && applied == Version)
            {
                return;
            }

            SetAppliedVersion(component, Version);
            var prevApplying = IsApplyingAmbient;
            IsApplyingAmbient = true;
            try
            {
                themeable.ApplyTheme(arena, in _theme, Cache);
            }
            finally
            {
                IsApplyingAmbient = prevApplying;
            }
        }

        private void OnComponentUnmounting(NodeArena arena, WowComponent component)
        {
            if (component is IThemeableComponent)
            {
                RemoveTracked(component);
            }
        }
    }
}
