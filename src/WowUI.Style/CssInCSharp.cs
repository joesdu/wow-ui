using System.Collections.Concurrent;
using WowUI.Core;

namespace WowUI.Style;

/// <summary>
/// Classifies CSS property mutations so color-only theme switches skip layout completely.
/// </summary>
[Flags]
public enum StyleChangeImpact : byte
{
    None = 0,
    CompositorOnly = 1 << 0,
    PaintOnly = 1 << 1,
    LayoutAffecting = 1 << 2
}

/// <summary>Global integer interning table for CSS class/scope names (zero string comparisons on hot paths).</summary>
public static class CssAtomRegistry
{
    private static readonly ConcurrentDictionary<string, ushort> _toAtom = new(StringComparer.Ordinal);
    private static readonly ConcurrentDictionary<ushort, string> _toName = new();
    private static int _nextId;

    public static ushort Intern(string name)
    {
        return _toAtom.GetOrAdd(name, static key =>
        {
            var id = (ushort)Interlocked.Increment(ref _nextId);
            _toName[id] = key;
            return id;
        });
    }

    public static string? GetName(ushort atom) => _toName.TryGetValue(atom, out var name) ? name : null;
}

public readonly record struct ComponentStyleKey(ushort ScopeId, string Name)
{
    public static ComponentStyleKey Register(string name) => new(CssAtomRegistry.Intern($"scope:{name}"), name);
}

public readonly record struct StyleSheetHandle(uint Value)
{
    public static readonly StyleSheetHandle None = new(0);
}

public sealed class StyleDeclaration
{
    public Optional<bool> IsFlexRow { get; set; }
    public Optional<float> Width { get; set; }
    public Optional<float> Height { get; set; }
    public Optional<float> Gap { get; set; }
    public Optional<float> FlexGrow { get; set; }
    public Optional<EdgeInsets> Padding { get; set; }
    public Optional<EdgeInsets> Margin { get; set; }
    public Optional<EdgeInsets> Border { get; set; }
    public Optional<ColorRgba> Background { get; set; }
    public Optional<ColorRgba> BorderColor { get; set; }
    public Optional<ColorRgba> Color { get; set; }
    public Optional<float> BorderRadius { get; set; }
    public Optional<float> FontSize { get; set; }
    public Optional<int> FontWeight { get; set; }
    public Optional<float> LineHeight { get; set; }
    public Optional<float> Opacity { get; set; }
    public Optional<float> TranslateX { get; set; }
    public Optional<float> TranslateY { get; set; }
    public Optional<byte> JustifyContent { get; set; }
    public Optional<byte> AlignItems { get; set; }

    internal void CopyFrom(StyleDeclaration source)
    {
        IsFlexRow = source.IsFlexRow;
        Width = source.Width;
        Height = source.Height;
        Gap = source.Gap;
        FlexGrow = source.FlexGrow;
        Padding = source.Padding;
        Margin = source.Margin;
        Border = source.Border;
        Background = source.Background;
        BorderColor = source.BorderColor;
        Color = source.Color;
        BorderRadius = source.BorderRadius;
        FontSize = source.FontSize;
        FontWeight = source.FontWeight;
        LineHeight = source.LineHeight;
        Opacity = source.Opacity;
        TranslateX = source.TranslateX;
        TranslateY = source.TranslateY;
        JustifyContent = source.JustifyContent;
        AlignItems = source.AlignItems;
    }

    internal void ApplyTo(ref ComputedStyle target, ref InheritedPropertyFlags explicitInherited)
    {
        if (IsFlexRow.HasValue) target.IsFlexRow = IsFlexRow.Value;
        if (Width.HasValue) { target.HasExplicitWidth = true; target.Width = Width.Value; }
        if (Height.HasValue) { target.HasExplicitHeight = true; target.Height = Height.Value; }
        if (Gap.HasValue) target.Gap = Gap.Value;
        if (FlexGrow.HasValue) target.FlexGrow = FlexGrow.Value;
        if (Padding.HasValue) target.Padding = Padding.Value;
        if (Margin.HasValue) target.Margin = Margin.Value;
        if (Border.HasValue) target.Border = Border.Value;
        if (JustifyContent.HasValue) target.JustifyContent = JustifyContent.Value;
        if (AlignItems.HasValue) target.AlignItems = AlignItems.Value;

        if (Background.HasValue) target.BackgroundRgba = Background.Value.Packed;
        if (BorderColor.HasValue) target.BorderColorRgba = BorderColor.Value.Packed;
        if (Color.HasValue)
        {
            target.TextColorRgba = Color.Value.Packed;
            explicitInherited |= InheritedPropertyFlags.Color;
        }
        if (BorderRadius.HasValue) target.BorderRadius = BorderRadius.Value;
        if (FontSize.HasValue)
        {
            target.FontSize = FontSize.Value;
            explicitInherited |= InheritedPropertyFlags.FontSize;
        }
        if (FontWeight.HasValue)
        {
            target.FontWeight = FontWeight.Value;
            explicitInherited |= InheritedPropertyFlags.FontWeight;
        }
        if (LineHeight.HasValue)
        {
            target.LineHeight = LineHeight.Value;
            explicitInherited |= InheritedPropertyFlags.LineHeight;
        }

        if (Opacity.HasValue) target.Opacity = Opacity.Value;
        if (TranslateX.HasValue) target.TranslateX = TranslateX.Value;
        if (TranslateY.HasValue) target.TranslateY = TranslateY.Value;
    }
}

public sealed class StyleRule
{
    public StyleRule(
        ushort primaryClassAtom,
        ushort extraClassAtom,
        ElementStateFlags requiredState,
        StyleDeclaration declarations,
        int sourceOrder = 0)
        : this(StyleSelector.ForClass(primaryClassAtom, extraClassAtom, requiredState), declarations, sourceOrder)
    {
    }

    public StyleRule(StyleSelector selector, StyleDeclaration declarations, int sourceOrder = 0)
    {
        Selector = selector ?? throw new ArgumentNullException(nameof(selector));
        Declarations = declarations ?? throw new ArgumentNullException(nameof(declarations));
        SourceOrder = sourceOrder;
    }

    /// <summary>Compiled CSS selector (supports compound classes, descendant/child combinators, multi pseudo-classes, and [data-*]).</summary>
    public StyleSelector Selector { get; }

    /// <summary>Style declarations applied when <see cref="Selector"/> matches.</summary>
    public StyleDeclaration Declarations { get; }

    /// <summary>Declaration order index within the stylesheet used to break specificity ties.</summary>
    public int SourceOrder { get; }

    /// <summary>Primary class atom of the subject compound selector (0 if none).</summary>
    public ushort PrimaryClassAtom => Selector.Subject.PrimaryClassAtom;

    /// <summary>Second class atom of the subject compound selector (0 if none).</summary>
    public ushort ExtraClassAtom => Selector.Subject.ExtraClassAtom;

    /// <summary>Pseudo-class bitmask required on the subject element.</summary>
    public ElementStateFlags RequiredState => Selector.Subject.RequiredState;

    /// <summary>CSS selector specificity for cascade ordering.</summary>
    public SelectorSpecificity Specificity => Selector.Specificity;
}

public sealed class ResolvedStyleSheet
{
    private readonly StyleRule[] _sortedRules;

    public ResolvedStyleSheet(ushort scopeId, uint themeHash, IReadOnlyList<StyleRule> rules)
    {
        ScopeId = scopeId;
        ThemeHash = themeHash;
        Rules = rules;
        _sortedRules = SortByCascadeOrder(rules);

        var hasCombinators = false;
        for (var i = 0; i < _sortedRules.Length; i++)
        {
            if (_sortedRules[i].Selector.HasAncestors)
            {
                hasCombinators = true;
                break;
            }
        }
        HasCombinatorRules = hasCombinators;
    }

    public ushort ScopeId { get; }
    public uint ThemeHash { get; }
    public IReadOnlyList<StyleRule> Rules { get; }

    /// <summary>True when this stylesheet is isolated to a single component scope (<see cref="ScopeId"/> != 0).</summary>
    public bool IsScoped => ScopeId != 0;

    /// <summary>True when any rule in this stylesheet uses descendant or child combinators.</summary>
    public bool HasCombinatorRules { get; }

    internal ReadOnlySpan<StyleRule> SortedRules => _sortedRules;

    private static StyleRule[] SortByCascadeOrder(IReadOnlyList<StyleRule> rules)
    {
        var count = rules.Count;
        if (count == 0) return Array.Empty<StyleRule>();

        var indexed = new (StyleRule Rule, int OriginalIndex)[count];
        for (var i = 0; i < count; i++)
        {
            indexed[i] = (rules[i], i);
        }

        Array.Sort(indexed, static (a, b) =>
        {
            var cmp = a.Rule.Specificity.CompareTo(b.Rule.Specificity);
            if (cmp != 0) return cmp;
            cmp = a.Rule.SourceOrder.CompareTo(b.Rule.SourceOrder);
            if (cmp != 0) return cmp;
            return a.OriginalIndex.CompareTo(b.OriginalIndex);
        });

        var sorted = new StyleRule[count];
        for (var i = 0; i < count; i++)
        {
            sorted[i] = indexed[i].Rule;
        }
        return sorted;
    }
}

/// <summary>
/// Fluent zero-string CSS-in-C# builder used both by Roslyn-compiled .wowui &lt;style&gt; blocks and pure C# AntD components.
/// </summary>
public sealed class StyleSheetBuilder(ushort scopeId, uint themeHash = 0)
{
    private readonly List<StyleRule> _rules = new();

    /// <summary>Adds a rule matching a simple or two-class compound selector with optional pseudo-class state.</summary>
    public RuleBuilder Rule(ushort primaryClassAtom, ushort extraClassAtom = 0, ElementStateFlags state = ElementStateFlags.None)
        => Rule(StyleSelector.ForClass(primaryClassAtom, extraClassAtom, state));

    /// <summary>Adds a rule matching a precompiled <see cref="StyleSelector"/>.</summary>
    public RuleBuilder Rule(StyleSelector selector)
    {
        var decl = new StyleDeclaration();
        var rule = new StyleRule(selector, decl, _rules.Count);
        _rules.Add(rule);
        return new RuleBuilder(this, selector, decl);
    }

    /// <summary>Parses a CSS selector string (e.g. <c>.card &gt; .title[data-active]:hover</c>) and adds a matching rule.</summary>
    public RuleBuilder Rule(string selectorText) => Rule(StyleSelector.Parse(selectorText));

    public ResolvedStyleSheet Build() => new(scopeId, themeHash, _rules.ToArray());

    public readonly struct RuleBuilder(
        StyleSheetBuilder owner,
        StyleSelector selector,
        StyleDeclaration decl)
    {
        public RuleBuilder FlexRow() { decl.IsFlexRow = true; return this; }
        public RuleBuilder FlexColumn() { decl.IsFlexRow = false; return this; }
        public RuleBuilder Width(float px) { decl.Width = px; return this; }
        public RuleBuilder Height(float px) { decl.Height = px; return this; }
        public RuleBuilder Gap(float px) { decl.Gap = px; return this; }
        public RuleBuilder FlexGrow(float grow) { decl.FlexGrow = grow; return this; }
        public RuleBuilder Padding(float all) { decl.Padding = EdgeInsets.All(all); return this; }
        public RuleBuilder Padding(float vertical, float horizontal) { decl.Padding = EdgeInsets.Symmetric(vertical, horizontal); return this; }
        public RuleBuilder Margin(float all) { decl.Margin = EdgeInsets.All(all); return this; }
        public RuleBuilder Border(float width, ColorRgba color) { decl.Border = EdgeInsets.All(width); decl.BorderColor = color; return this; }
        public RuleBuilder BorderWidth(float width) { decl.Border = EdgeInsets.All(width); return this; }
        public RuleBuilder Background(ColorRgba color) { decl.Background = color; return this; }
        public RuleBuilder BorderColor(ColorRgba color) { decl.BorderColor = color; return this; }
        public RuleBuilder Color(ColorRgba color) { decl.Color = color; return this; }
        public RuleBuilder BorderRadius(float px) { decl.BorderRadius = px; return this; }
        public RuleBuilder FontSize(float px) { decl.FontSize = px; return this; }
        public RuleBuilder FontWeight(int weight) { decl.FontWeight = weight; return this; }
        public RuleBuilder LineHeight(float lineHeight) { decl.LineHeight = lineHeight; return this; }
        public RuleBuilder Opacity(float alpha) { decl.Opacity = alpha; return this; }
        public RuleBuilder Translate(float x, float y) { decl.TranslateX = x; decl.TranslateY = y; return this; }
        public RuleBuilder JustifyCenter() { decl.JustifyContent = 1; return this; }
        public RuleBuilder AlignCenter() { decl.AlignItems = 2; return this; }

        public RuleBuilder When(ElementStateFlags nestedState, Action<RuleBuilder> configure)
        {
            var nested = owner.Rule(selector.WithAddedState(nestedState));
            configure(nested);
            return this;
        }
    }
}

public delegate ResolvedStyleSheet TokenStyleFactory<TToken>(in TToken token);

/// <summary>
/// AntD-style hash cache: 10,000 instances of a component under the same theme evaluate CSS-in-C# rules only ONCE.
/// </summary>
public sealed class StyleSheetCache
{
    private readonly record struct CacheKey(uint ThemeHash, ushort ScopeId, uint ComponentTokenHash);

    private readonly Dictionary<CacheKey, StyleSheetHandle> _keyToHandle = new();
    private readonly Dictionary<StyleSheetHandle, ResolvedStyleSheet> _sheets = new();
    private uint _nextHandle = 1;

    public int CachedSheetCount => _sheets.Count;
    public long CacheHits { get; private set; }
    public long CacheMisses { get; private set; }

    public StyleSheetHandle GetOrCreate<TToken>(
        in ResolvedTheme theme,
        ComponentStyleKey styleKey,
        in TToken token,
        uint componentTokenHash,
        TokenStyleFactory<TToken> factory)
    {
        var key = new CacheKey(theme.ThemeHash, styleKey.ScopeId, componentTokenHash);
        if (_keyToHandle.TryGetValue(key, out var existing))
        {
            CacheHits++;
            return existing;
        }

        CacheMisses++;
        var sheet = factory(in token);
        var handle = new StyleSheetHandle(_nextHandle++);
        _keyToHandle[key] = handle;
        _sheets[handle] = sheet;
        return handle;
    }

    public bool TryGetSheet(StyleSheetHandle handle, out ResolvedStyleSheet? sheet)
        => _sheets.TryGetValue(handle, out sheet);

    /// <summary>Clears all cached stylesheets (e.g. during Debug Hot Reload).</summary>
    public void Clear()
    {
        _keyToHandle.Clear();
        _sheets.Clear();
    }

    /// <summary>Invalidates all cached stylesheets for the specified component scope and returns the number removed.</summary>
    public int InvalidateScope(ushort scopeId)
    {
        List<CacheKey>? toRemove = null;
        foreach (var kv in _keyToHandle)
        {
            if (kv.Key.ScopeId == scopeId)
            {
                toRemove ??= new List<CacheKey>();
                toRemove.Add(kv.Key);
            }
        }

        if (toRemove is null) return 0;

        foreach (var key in toRemove)
        {
            if (_keyToHandle.Remove(key, out var handle))
            {
                _sheets.Remove(handle);
            }
        }

        return toRemove.Count;
    }
}

/// <summary>
/// Applies Layer-1 Token StyleSheets and Layer-2 high-frequency Inline overrides to NodeArena with impact classification.
/// Every resolution recomputes from CSS defaults, overlays matched rules by specificity and source order,
/// and applies inline overrides last so cleared state properties never linger.
/// </summary>
public static class StyleResolver
{
    /// <summary>Assigns a component scope identifier to a node (0 = unscoped/global).</summary>
    public static void SetNodeScope(NodeArena arena, NodeId node, ushort scopeId)
    {
        var arenaState = ArenaStyleState.GetOrCreate(arena);
        if (arenaState.SetNodeScope(arena, node, scopeId))
        {
            arena.MarkDirty(node, DirtyFlags.Style | DirtyFlags.Paint);
        }
    }

    /// <summary>Returns the component scope identifier assigned to a node (0 if unscoped).</summary>
    public static ushort GetNodeScope(NodeArena arena, NodeId node)
    {
        _ = arena.GetDirty(node);
        if (!ArenaStyleState.TryGet(arena, out var arenaState) || arenaState is null)
        {
            return 0;
        }
        return arenaState.GetNodeScope(node);
    }

    /// <summary>
    /// Stamps <paramref name="scopeId"/> onto <paramref name="root"/> and any unscoped descendants (scope == 0),
    /// stopping at child subtrees that already belong to a different component scope.
    /// </summary>
    public static void SetSubtreeScope(NodeArena arena, NodeId root, ushort scopeId)
    {
        if (!arena.IsAlive(root)) return;
        var arenaState = ArenaStyleState.GetOrCreate(arena);
        SetSubtreeScopeCore(arena, arenaState, root, scopeId, isRoot: true);
    }

    private static void SetSubtreeScopeCore(
        NodeArena arena,
        ArenaStyleState arenaState,
        NodeId node,
        ushort scopeId,
        bool isRoot)
    {
        if (!arena.IsAlive(node)) return;
        var existing = arenaState.GetNodeScope(node);
        if (!isRoot && existing != 0 && existing != scopeId)
        {
            return;
        }

        if (arenaState.SetNodeScope(arena, node, scopeId))
        {
            arena.MarkDirty(node, DirtyFlags.Style | DirtyFlags.Paint);
        }

        var child = arena.GetTopology(node).FirstChild;
        while (!child.IsNone)
        {
            SetSubtreeScopeCore(arena, arenaState, child, scopeId, isRoot: false);
            child = arena.GetTopology(child).NextSibling;
        }
    }

    /// <summary>Registers (or replaces) the active component-scoped stylesheet for <c>sheet.ScopeId</c> in this arena.</summary>
    public static void RegisterScopedStyleSheet(NodeArena arena, ResolvedStyleSheet sheet)
    {
        ArgumentNullException.ThrowIfNull(sheet);
        var arenaState = ArenaStyleState.GetOrCreate(arena);
        arenaState.RegisterScopedSheet(sheet);
    }

    /// <summary>Unregisters the scoped stylesheet for the specified component scope from this arena.</summary>
    public static bool UnregisterScopedStyleSheet(NodeArena arena, ushort scopeId)
    {
        if (!ArenaStyleState.TryGet(arena, out var arenaState) || arenaState is null)
        {
            return false;
        }
        return arenaState.UnregisterScopedSheet(scopeId);
    }

    /// <summary>Registers an unscoped global stylesheet (<c>ScopeId == 0</c>) that cascades before component-scoped sheets.</summary>
    public static void AddGlobalStyleSheet(NodeArena arena, ResolvedStyleSheet sheet)
    {
        ArgumentNullException.ThrowIfNull(sheet);
        var arenaState = ArenaStyleState.GetOrCreate(arena);
        arenaState.AddGlobalSheet(sheet);
    }

    /// <summary>Removes a previously registered global stylesheet from this arena.</summary>
    public static bool RemoveGlobalStyleSheet(NodeArena arena, ResolvedStyleSheet sheet)
    {
        if (!ArenaStyleState.TryGet(arena, out var arenaState) || arenaState is null)
        {
            return false;
        }
        return arenaState.RemoveGlobalSheet(sheet);
    }

    /// <summary>Clears all registered global stylesheets from this arena.</summary>
    public static void ClearGlobalStyleSheets(NodeArena arena)
    {
        if (ArenaStyleState.TryGet(arena, out var arenaState) && arenaState is not null)
        {
            arenaState.ClearGlobalSheets();
        }
    }

    /// <summary>
    /// Resolves a single node against all applicable sheets registered in this arena (global sheets followed by the
    /// node's own component-scoped sheet), respecting scope isolation, specificity cascade, inheritance, and inline overrides.
    /// </summary>
    public static StyleChangeImpact ResolveNode(NodeArena arena, NodeId node)
    {
        var arenaState = ArenaStyleState.GetOrCreate(arena);
        return ResolveRegisteredNodeCore(
            arena, arenaState, node,
            propagateToChildren: true,
            hasAncestorBloom: false,
            ancestorClassMask: 0UL,
            ancestorAttrMask: 0UL,
            ancestorStateMask: ElementStateFlags.None,
            out _, out _, out _);
    }

    /// <summary>
    /// Resolves a multi-component subtree in a single top-down pass using registered global sheets and each node's own
    /// component-scoped stylesheet, preserving strict scope isolation while propagating CSS inheritance across boundaries.
    /// </summary>
    public static StyleChangeImpact ResolveTree(NodeArena arena, NodeId root)
    {
        if (!arena.IsAlive(root)) return StyleChangeImpact.None;
        var arenaState = ArenaStyleState.GetOrCreate(arena);

        ulong initialClassMask = 0UL;
        ulong initialAttrMask = 0UL;
        var initialStateMask = ElementStateFlags.None;
        if (arenaState.HasAnyCombinatorRules())
        {
            SeedAncestorBloom(arena, arenaState, root, out initialClassMask, out initialAttrMask, out initialStateMask);
        }

        return ResolveRegisteredTreeCore(arena, arenaState, root, initialClassMask, initialAttrMask, initialStateMask);
    }

    /// <summary>
    /// Recomputes a node's full style from defaults and parent-inherited properties, overlays matched stylesheet rules
    /// (ordered by specificity and source order), applies inline overrides last, and propagates changed inherited
    /// properties down to descendants that do not explicitly override them.
    /// If <paramref name="sheet"/> is component-scoped (<see cref="ResolvedStyleSheet.IsScoped"/>) and does not match
    /// the node's scope, the node is left untouched.
    /// </summary>
    public static StyleChangeImpact ApplyStyleSheet(NodeArena arena, NodeId node, ResolvedStyleSheet sheet)
    {
        var arenaState = ArenaStyleState.GetOrCreate(arena);
        return ApplySingleSheetCore(
            arena, arenaState, node, sheet,
            propagateToChildren: true,
            syncInheritedWhenSkipped: false,
            hasAncestorBloom: false,
            ancestorClassMask: 0UL,
            ancestorAttrMask: 0UL,
            ancestorStateMask: ElementStateFlags.None,
            out _, out _, out _);
    }

    /// <summary>
    /// Cascades multiple stylesheets onto a single node in CSS order (<c>Specificity</c>, then sheet order, then rule
    /// source order). Scoped sheets only match nodes in their own scope; unscoped sheets (<c>ScopeId == 0</c>) match all nodes.
    /// </summary>
    public static StyleChangeImpact ApplyStyleSheets(NodeArena arena, NodeId node, ReadOnlySpan<ResolvedStyleSheet> sheets)
    {
        if (sheets.Length == 0) return StyleChangeImpact.None;
        var arenaState = ArenaStyleState.GetOrCreate(arena);
        return ApplyMultiSheetCore(
            arena, arenaState, node, sheets,
            propagateToChildren: true,
            syncInheritedWhenSkipped: false,
            hasAncestorBloom: false,
            ancestorClassMask: 0UL,
            ancestorAttrMask: 0UL,
            ancestorStateMask: ElementStateFlags.None,
            out _, out _, out _);
    }

    /// <summary>
    /// Resolves a stylesheet across a subtree in top-down pre-order so inherited properties (<c>color</c>,
    /// <c>font-size</c>, <c>font-weight</c>, <c>line-height</c>) flow naturally from parents to descendants in one pass
    /// while isolating foreign-scoped child components from parent-scoped rules.
    /// </summary>
    public static StyleChangeImpact ApplyStyleTree(NodeArena arena, NodeId root, ResolvedStyleSheet sheet)
    {
        if (!arena.IsAlive(root)) return StyleChangeImpact.None;
        var arenaState = ArenaStyleState.GetOrCreate(arena);

        ulong initialAncestorClassMask = 0UL;
        ulong initialAncestorAttrMask = 0UL;
        var initialAncestorStateMask = ElementStateFlags.None;

        if (sheet.HasCombinatorRules)
        {
            SeedAncestorBloom(arena, arenaState, root, out initialAncestorClassMask, out initialAncestorAttrMask, out initialAncestorStateMask);
        }

        return ApplyStyleTreeCore(
            arena, arenaState, root, sheet,
            initialAncestorClassMask, initialAncestorAttrMask, initialAncestorStateMask);
    }

    /// <summary>
    /// Resolves multiple stylesheets across a subtree in top-down pre-order with full scope isolation,
    /// multi-sheet specificity cascade, and CSS inheritance propagation.
    /// </summary>
    public static StyleChangeImpact ApplyStyleTree(NodeArena arena, NodeId root, ReadOnlySpan<ResolvedStyleSheet> sheets)
    {
        if (sheets.Length == 0 || !arena.IsAlive(root)) return StyleChangeImpact.None;
        if (sheets.Length == 1) return ApplyStyleTree(arena, root, sheets[0]);

        var arenaState = ArenaStyleState.GetOrCreate(arena);

        var anyCombinators = false;
        for (var i = 0; i < sheets.Length; i++)
        {
            if (sheets[i].HasCombinatorRules) { anyCombinators = true; break; }
        }

        ulong initialClassMask = 0UL;
        ulong initialAttrMask = 0UL;
        var initialStateMask = ElementStateFlags.None;
        if (anyCombinators)
        {
            SeedAncestorBloom(arena, arenaState, root, out initialClassMask, out initialAttrMask, out initialStateMask);
        }

        return ApplyMultiSheetTreeCore(arena, arenaState, root, sheets, initialClassMask, initialAttrMask, initialStateMask);
    }

    private static void SeedAncestorBloom(
        NodeArena arena,
        ArenaStyleState arenaState,
        NodeId root,
        out ulong classMask,
        out ulong attrMask,
        out ElementStateFlags stateMask)
    {
        classMask = 0UL;
        attrMask = 0UL;
        stateMask = ElementStateFlags.None;

        var ancestor = arena.GetTopology(root).Parent;
        while (!ancestor.IsNone && arena.IsAlive(ancestor))
        {
            classMask |= StyleSelector.ComputeClassBitmask(arena.GetClassAtoms(ancestor));
            attrMask |= arenaState.GetAttributeBitmask(ancestor);
            stateMask |= arena.GetState(ancestor);
            ancestor = arena.GetTopology(ancestor).Parent;
        }
    }

    private static StyleChangeImpact ResolveRegisteredTreeCore(
        NodeArena arena,
        ArenaStyleState arenaState,
        NodeId node,
        ulong ancestorClassMask,
        ulong ancestorAttrMask,
        ElementStateFlags ancestorStateMask)
    {
        if (!arena.IsAlive(node)) return StyleChangeImpact.None;

        var impact = ResolveRegisteredNodeCore(
            arena, arenaState, node,
            propagateToChildren: false,
            hasAncestorBloom: true,
            ancestorClassMask, ancestorAttrMask, ancestorStateMask,
            out var nodeClassMask, out var nodeAttrMask, out var nodeState);

        var nextClassMask = ancestorClassMask | nodeClassMask;
        var nextAttrMask = ancestorAttrMask | nodeAttrMask;
        var nextStateMask = ancestorStateMask | nodeState;

        var child = arena.GetTopology(node).FirstChild;
        while (!child.IsNone)
        {
            impact |= ResolveRegisteredTreeCore(arena, arenaState, child, nextClassMask, nextAttrMask, nextStateMask);
            child = arena.GetTopology(child).NextSibling;
        }

        return impact;
    }

    private static StyleChangeImpact ResolveRegisteredNodeCore(
        NodeArena arena,
        ArenaStyleState arenaState,
        NodeId node,
        bool propagateToChildren,
        bool hasAncestorBloom,
        ulong ancestorClassMask,
        ulong ancestorAttrMask,
        ElementStateFlags ancestorStateMask,
        out ulong nodeClassMask,
        out ulong nodeAttrMask,
        out ElementStateFlags nodeState)
    {
        var slot = arenaState.EnsureSlot(arena, node);
        var nodeScope = arenaState.GetNodeScopeUnchecked(slot);
        var globalSheets = arenaState.GlobalSheets;
        var hasScoped = arenaState.TryGetScopedSheet(nodeScope, out var scopedSheet) && scopedSheet is not null;

        if (globalSheets.Count == 0 && !hasScoped)
        {
            nodeClassMask = StyleSelector.ComputeClassBitmask(arena.GetClassAtoms(node));
            nodeAttrMask = arenaState.GetAttributeBitmaskUnchecked(slot);
            nodeState = arena.GetState(node);
            SyncForeignNodeInherited(arena, arenaState, node);
            return StyleChangeImpact.None;
        }

        if (globalSheets.Count == 0 && hasScoped)
        {
            return ApplySingleSheetCore(
                arena, arenaState, node, scopedSheet!,
                propagateToChildren, syncInheritedWhenSkipped: true,
                hasAncestorBloom, ancestorClassMask, ancestorAttrMask, ancestorStateMask,
                out nodeClassMask, out nodeAttrMask, out nodeState);
        }

        if (globalSheets.Count == 1 && !hasScoped)
        {
            return ApplySingleSheetCore(
                arena, arenaState, node, globalSheets[0],
                propagateToChildren, syncInheritedWhenSkipped: true,
                hasAncestorBloom, ancestorClassMask, ancestorAttrMask, ancestorStateMask,
                out nodeClassMask, out nodeAttrMask, out nodeState);
        }

        var count = globalSheets.Count + (hasScoped ? 1 : 0);
        var combined = new ResolvedStyleSheet[count];
        for (var i = 0; i < globalSheets.Count; i++)
        {
            combined[i] = globalSheets[i];
        }
        if (hasScoped)
        {
            combined[globalSheets.Count] = scopedSheet!;
        }

        return ApplyMultiSheetCore(
            arena, arenaState, node, combined,
            propagateToChildren, syncInheritedWhenSkipped: true,
            hasAncestorBloom, ancestorClassMask, ancestorAttrMask, ancestorStateMask,
            out nodeClassMask, out nodeAttrMask, out nodeState);
    }

    private static StyleChangeImpact ApplyStyleTreeCore(
        NodeArena arena,
        ArenaStyleState arenaState,
        NodeId node,
        ResolvedStyleSheet sheet,
        ulong ancestorClassMask,
        ulong ancestorAttrMask,
        ElementStateFlags ancestorStateMask)
    {
        if (!arena.IsAlive(node)) return StyleChangeImpact.None;

        var impact = ApplySingleSheetCore(
            arena, arenaState, node, sheet,
            propagateToChildren: false,
            syncInheritedWhenSkipped: true,
            hasAncestorBloom: true,
            ancestorClassMask, ancestorAttrMask, ancestorStateMask,
            out var nodeClassMask, out var nodeAttrMask, out var nodeState);

        var nextAncestorClassMask = ancestorClassMask | nodeClassMask;
        var nextAncestorAttrMask = ancestorAttrMask | nodeAttrMask;
        var nextAncestorStateMask = ancestorStateMask | nodeState;

        var child = arena.GetTopology(node).FirstChild;
        while (!child.IsNone)
        {
            impact |= ApplyStyleTreeCore(
                arena, arenaState, child, sheet,
                nextAncestorClassMask, nextAncestorAttrMask, nextAncestorStateMask);
            child = arena.GetTopology(child).NextSibling;
        }

        return impact;
    }

    private static StyleChangeImpact ApplyMultiSheetTreeCore(
        NodeArena arena,
        ArenaStyleState arenaState,
        NodeId node,
        ReadOnlySpan<ResolvedStyleSheet> sheets,
        ulong ancestorClassMask,
        ulong ancestorAttrMask,
        ElementStateFlags ancestorStateMask)
    {
        if (!arena.IsAlive(node)) return StyleChangeImpact.None;

        var impact = ApplyMultiSheetCore(
            arena, arenaState, node, sheets,
            propagateToChildren: false,
            syncInheritedWhenSkipped: true,
            hasAncestorBloom: true,
            ancestorClassMask, ancestorAttrMask, ancestorStateMask,
            out var nodeClassMask, out var nodeAttrMask, out var nodeState);

        var nextClassMask = ancestorClassMask | nodeClassMask;
        var nextAttrMask = ancestorAttrMask | nodeAttrMask;
        var nextStateMask = ancestorStateMask | nodeState;

        var child = arena.GetTopology(node).FirstChild;
        while (!child.IsNone)
        {
            impact |= ApplyMultiSheetTreeCore(
                arena, arenaState, child, sheets,
                nextClassMask, nextAttrMask, nextStateMask);
            child = arena.GetTopology(child).NextSibling;
        }

        return impact;
    }

    private static StyleChangeImpact ApplySingleSheetCore(
        NodeArena arena,
        ArenaStyleState arenaState,
        NodeId node,
        ResolvedStyleSheet sheet,
        bool propagateToChildren,
        bool syncInheritedWhenSkipped,
        bool hasAncestorBloom,
        ulong ancestorClassMask,
        ulong ancestorAttrMask,
        ElementStateFlags ancestorStateMask,
        out ulong nodeClassMask,
        out ulong nodeAttrMask,
        out ElementStateFlags nodeState)
    {
        var slot = arenaState.EnsureSlot(arena, node);
        var classes = arena.GetClassAtoms(node);
        nodeClassMask = StyleSelector.ComputeClassBitmask(classes);
        nodeAttrMask = arenaState.GetAttributeBitmaskUnchecked(slot);
        nodeState = arena.GetState(node);

        var nodeScope = arenaState.GetNodeScopeUnchecked(slot);
        if (sheet.ScopeId != 0 && nodeScope != sheet.ScopeId)
        {
            if (syncInheritedWhenSkipped)
            {
                SyncForeignNodeInherited(arena, arenaState, node);
            }
            return StyleChangeImpact.None;
        }

        var previous = arenaState.GetPreviousComputedOrArena(arena, node, slot);
        var inherited = arenaState.GetInheritedFromParent(arena, node);

        var ruleComputed = ComputedStyle.FromInherited(in inherited, sheet.ThemeHash);
        var ruleExplicit = InheritedPropertyFlags.None;

        var sortedRules = sheet.SortedRules;
        for (var i = 0; i < sortedRules.Length; i++)
        {
            var rule = sortedRules[i];
            if (!rule.Selector.Matches(
                    arena, arenaState, node, classes, nodeClassMask, nodeAttrMask, nodeState,
                    requiredScopeId: sheet.ScopeId,
                    hasAncestorBloom, ancestorClassMask, ancestorAttrMask, ancestorStateMask))
            {
                continue;
            }

            rule.Declarations.ApplyTo(ref ruleComputed, ref ruleExplicit);
        }

        return FinalizeAndCommit(arena, arenaState, node, slot, in previous, in ruleComputed, ruleExplicit, propagateToChildren);
    }

    private static StyleChangeImpact ApplyMultiSheetCore(
        NodeArena arena,
        ArenaStyleState arenaState,
        NodeId node,
        ReadOnlySpan<ResolvedStyleSheet> sheets,
        bool propagateToChildren,
        bool syncInheritedWhenSkipped,
        bool hasAncestorBloom,
        ulong ancestorClassMask,
        ulong ancestorAttrMask,
        ElementStateFlags ancestorStateMask,
        out ulong nodeClassMask,
        out ulong nodeAttrMask,
        out ElementStateFlags nodeState)
    {
        var slot = arenaState.EnsureSlot(arena, node);
        var classes = arena.GetClassAtoms(node);
        nodeClassMask = StyleSelector.ComputeClassBitmask(classes);
        nodeAttrMask = arenaState.GetAttributeBitmaskUnchecked(slot);
        nodeState = arena.GetState(node);

        var nodeScope = arenaState.GetNodeScopeUnchecked(slot);

        // Identify applicable sheets for this node's scope without heap allocation
        var applicableCount = 0;
        var singleApplicableIndex = -1;
        uint themeHash = 0;
        for (var s = 0; s < sheets.Length; s++)
        {
            var sh = sheets[s];
            if (sh.ScopeId == 0 || sh.ScopeId == nodeScope)
            {
                applicableCount++;
                singleApplicableIndex = s;
                if (sh.ThemeHash != 0) themeHash = sh.ThemeHash;
            }
        }

        if (applicableCount == 0)
        {
            if (syncInheritedWhenSkipped)
            {
                SyncForeignNodeInherited(arena, arenaState, node);
            }
            return StyleChangeImpact.None;
        }

        if (applicableCount == 1)
        {
            return ApplySingleSheetCore(
                arena, arenaState, node, sheets[singleApplicableIndex],
                propagateToChildren, syncInheritedWhenSkipped,
                hasAncestorBloom, ancestorClassMask, ancestorAttrMask, ancestorStateMask,
                out nodeClassMask, out nodeAttrMask, out nodeState);
        }

        var previous = arenaState.GetPreviousComputedOrArena(arena, node, slot);
        var inherited = arenaState.GetInheritedFromParent(arena, node);
        var ruleComputed = ComputedStyle.FromInherited(in inherited, themeHash);
        var ruleExplicit = InheritedPropertyFlags.None;

        // Zero-allocation K-way merge over pre-sorted sheet rule spans ordered by (Specificity, SheetOrder, SourceOrder)
        Span<int> cursors = sheets.Length <= 16 ? stackalloc int[sheets.Length] : new int[sheets.Length];
        for (var s = 0; s < sheets.Length; s++)
        {
            var sh = sheets[s];
            if (sh.ScopeId != 0 && sh.ScopeId != nodeScope)
            {
                cursors[s] = -1;
                continue;
            }
            cursors[s] = FindNextMatchingRule(
                arena, arenaState, node, classes, nodeClassMask, nodeAttrMask, nodeState,
                hasAncestorBloom, ancestorClassMask, ancestorAttrMask, ancestorStateMask,
                sh, startIndex: 0);
        }

        while (true)
        {
            var bestSheet = -1;
            StyleRule? bestRule = null;

            for (var s = 0; s < sheets.Length; s++)
            {
                var idx = cursors[s];
                if (idx < 0) continue;
                var candidate = sheets[s].SortedRules[idx];
                if (bestRule is null || CompareForCascade(candidate, s, bestRule, bestSheet) < 0)
                {
                    bestRule = candidate;
                    bestSheet = s;
                }
            }

            if (bestRule is null) break;

            bestRule.Declarations.ApplyTo(ref ruleComputed, ref ruleExplicit);
            cursors[bestSheet] = FindNextMatchingRule(
                arena, arenaState, node, classes, nodeClassMask, nodeAttrMask, nodeState,
                hasAncestorBloom, ancestorClassMask, ancestorAttrMask, ancestorStateMask,
                sheets[bestSheet], startIndex: cursors[bestSheet] + 1);
        }

        return FinalizeAndCommit(arena, arenaState, node, slot, in previous, in ruleComputed, ruleExplicit, propagateToChildren);
    }

    private static int FindNextMatchingRule(
        NodeArena arena,
        ArenaStyleState arenaState,
        NodeId node,
        IReadOnlyCollection<ushort> classes,
        ulong nodeClassMask,
        ulong nodeAttrMask,
        ElementStateFlags nodeState,
        bool hasAncestorBloom,
        ulong ancestorClassMask,
        ulong ancestorAttrMask,
        ElementStateFlags ancestorStateMask,
        ResolvedStyleSheet sheet,
        int startIndex)
    {
        var rules = sheet.SortedRules;
        for (var i = startIndex; i < rules.Length; i++)
        {
            if (rules[i].Selector.Matches(
                    arena, arenaState, node, classes, nodeClassMask, nodeAttrMask, nodeState,
                    requiredScopeId: sheet.ScopeId,
                    hasAncestorBloom, ancestorClassMask, ancestorAttrMask, ancestorStateMask))
            {
                return i;
            }
        }
        return -1;
    }

    private static int CompareForCascade(StyleRule a, int sheetA, StyleRule b, int sheetB)
    {
        var cmp = a.Specificity.CompareTo(b.Specificity);
        if (cmp != 0) return cmp;
        cmp = sheetA.CompareTo(sheetB);
        if (cmp != 0) return cmp;
        return a.SourceOrder.CompareTo(b.SourceOrder);
    }

    private static void SyncForeignNodeInherited(NodeArena arena, ArenaStyleState arenaState, NodeId node)
    {
        var parent = arena.GetTopology(node).Parent;
        if (parent.IsNone || !arena.IsAlive(parent)) return;
        var parentInherited = arenaState.GetInheritedFromParent(arena, node);
        var syntheticParent = ComputedStyle.FromInherited(in parentInherited, 0u);
        arenaState.SyncInheritedFromParent(arena, node, in syntheticParent, InheritedPropertyFlags.All);
    }

    private static StyleChangeImpact FinalizeAndCommit(
        NodeArena arena,
        ArenaStyleState arenaState,
        NodeId node,
        int slot,
        in ComputedStyle previous,
        in ComputedStyle ruleComputed,
        InheritedPropertyFlags ruleExplicit,
        bool propagateToChildren)
    {
        var finalComputed = ruleComputed;
        var finalExplicit = ruleExplicit;
        var inlineDecl = arenaState.GetInlineRaw(slot);
        inlineDecl?.ApplyTo(ref finalComputed, ref finalExplicit);

        arenaState.SetRuleAndComputed(slot, in ruleComputed, ruleExplicit, in finalComputed, finalExplicit);

        var impact = CommitComputedStyle(arena, node, in previous, in finalComputed, updateThemeHash: true);
        arena.ClearDirty(node, DirtyFlags.Style);

        if (propagateToChildren)
        {
            var changedInherited = ArenaStyleState.DiffInherited(in previous, in finalComputed);
            if (changedInherited != InheritedPropertyFlags.None)
            {
                arenaState.PropagateInheritedToChildren(arena, node, in finalComputed, changedInherited);
            }
        }

        return impact;
    }

    /// <summary>
    /// Sets or updates a <c>data-*</c> attribute on a node (pass <see langword="null"/> to remove it)
    /// and marks the node style-dirty when the value changes.
    /// </summary>
    public static void SetDataAttribute(NodeArena arena, NodeId node, string name, string? value)
    {
        var nameAtom = StyleSelector.InternAttributeName(name);
        var arenaState = ArenaStyleState.GetOrCreate(arena);
        if (arenaState.SetDataAttribute(arena, node, nameAtom, value))
        {
            arena.MarkDirty(node, DirtyFlags.Style | DirtyFlags.Paint);
        }
    }

    /// <summary>Removes a <c>data-*</c> attribute from a node and marks the node style-dirty if it was present.</summary>
    public static void RemoveDataAttribute(NodeArena arena, NodeId node, string name)
    {
        var nameAtom = StyleSelector.InternAttributeName(name);
        var arenaState = ArenaStyleState.GetOrCreate(arena);
        if (arenaState.RemoveDataAttribute(arena, node, nameAtom))
        {
            arena.MarkDirty(node, DirtyFlags.Style | DirtyFlags.Paint);
        }
    }

    /// <summary>Gets the value of a <c>data-*</c> attribute on a node, or <see langword="null"/> if absent.</summary>
    public static string? GetDataAttribute(NodeArena arena, NodeId node, string name)
    {
        _ = arena.GetDirty(node);
        if (!ArenaStyleState.TryGet(arena, out var arenaState) || arenaState is null)
        {
            return null;
        }
        var nameAtom = StyleSelector.InternAttributeName(name);
        return arenaState.TryGetDataAttribute(node, nameAtom, out var value) ? value : null;
    }

    /// <summary>Returns whether the specified <c>data-*</c> attribute is present on the node.</summary>
    public static bool HasDataAttribute(NodeArena arena, NodeId node, string name)
        => GetDataAttribute(arena, node, name) is not null;

    /// <summary>Returns the node's current computed style snapshot.</summary>
    public static ComputedStyle GetComputedStyle(NodeArena arena, NodeId node)
    {
        var arenaState = ArenaStyleState.GetOrCreate(arena);
        return arenaState.GetComputed(arena, node);
    }

    /// <summary>Returns a copy of the node's Layer-2 inline overrides, or <see langword="null"/> if none are set.</summary>
    public static StyleDeclaration? GetInlineStyle(NodeArena arena, NodeId node)
    {
        if (!ArenaStyleState.TryGet(arena, out var arenaState) || arenaState is null)
        {
            _ = arena.GetDirty(node);
            return null;
        }
        return arenaState.CloneInline(arena, node);
    }

    /// <summary>
    /// Sets or replaces the node's Layer-2 inline overrides (pass <see langword="null"/> to clear) and commits the resulting style immediately.
    /// Inline overrides always take precedence over stylesheet rules and persist across subsequent <see cref="ApplyStyleSheet"/> calls.
    /// </summary>
    public static StyleChangeImpact SetInlineStyle(NodeArena arena, NodeId node, StyleDeclaration? inlineStyle)
    {
        var arenaState = ArenaStyleState.GetOrCreate(arena);
        var next = arenaState.SetInlineAndRecompute(arena, node, inlineStyle, out var previous, out var changedInherited);
        var impact = CommitComputedStyle(arena, node, in previous, in next, updateThemeHash: false);

        if (changedInherited != InheritedPropertyFlags.None)
        {
            arenaState.PropagateInheritedToChildren(arena, node, in next, changedInherited);
        }

        return impact;
    }

    /// <summary>Clears all Layer-2 inline overrides on the node and restores the underlying stylesheet or default values.</summary>
    public static StyleChangeImpact ClearInlineStyle(NodeArena arena, NodeId node)
        => SetInlineStyle(arena, node, inlineStyle: null);

    /// <summary>Layer-2 fast path: applies high-frequency dynamic transforms/opacity without touching StyleSheet cache.</summary>
    public static void SetInlineTransform(NodeArena arena, NodeId node, float translateX, float translateY, float opacity = 1f)
    {
        var arenaState = ArenaStyleState.GetOrCreate(arena);
        arenaState.RecordInlineTransform(arena, node, translateX, translateY, opacity);
        ref var visual = ref arena.GetVisualStyle(node);
        visual.TranslateX = translateX;
        visual.TranslateY = translateY;
        visual.Opacity = opacity;
        arena.MarkDirty(node, DirtyFlags.Compositor);
    }

    private static StyleChangeImpact CommitComputedStyle(
        NodeArena arena,
        NodeId node,
        in ComputedStyle previous,
        in ComputedStyle next,
        bool updateThemeHash)
    {
        ref var layout = ref arena.GetLayoutSpec(node);
        ref var visual = ref arena.GetVisualStyle(node);
        ref var box = ref arena.GetBoxModel(node);

        var impact = StyleChangeImpact.None;

        if (layout.IsFlexRow != next.IsFlexRow)
        {
            layout.IsFlexRow = next.IsFlexRow;
            impact |= StyleChangeImpact.LayoutAffecting;
        }
        if (layout.HasExplicitWidth != next.HasExplicitWidth || (next.HasExplicitWidth && layout.Width != next.Width))
        {
            layout.HasExplicitWidth = next.HasExplicitWidth;
            layout.Width = next.HasExplicitWidth ? next.Width : 0f;
            impact |= StyleChangeImpact.LayoutAffecting;
        }
        if (layout.HasExplicitHeight != next.HasExplicitHeight || (next.HasExplicitHeight && layout.Height != next.Height))
        {
            layout.HasExplicitHeight = next.HasExplicitHeight;
            layout.Height = next.HasExplicitHeight ? next.Height : 0f;
            impact |= StyleChangeImpact.LayoutAffecting;
        }
        if (layout.Gap != next.Gap)
        {
            layout.Gap = next.Gap;
            impact |= StyleChangeImpact.LayoutAffecting;
        }
        if (layout.FlexGrow != next.FlexGrow)
        {
            layout.FlexGrow = next.FlexGrow;
            impact |= StyleChangeImpact.LayoutAffecting;
        }
        if (layout.Padding != next.Padding || box.Padding != next.Padding)
        {
            layout.Padding = next.Padding;
            box.Padding = next.Padding;
            impact |= StyleChangeImpact.LayoutAffecting;
        }
        if (layout.Margin != next.Margin || box.Margin != next.Margin)
        {
            layout.Margin = next.Margin;
            box.Margin = next.Margin;
            impact |= StyleChangeImpact.LayoutAffecting;
        }
        if (layout.Border != next.Border || box.Border != next.Border)
        {
            layout.Border = next.Border;
            box.Border = next.Border;
            impact |= StyleChangeImpact.LayoutAffecting;
        }
        if (layout.JustifyContent != next.JustifyContent)
        {
            layout.JustifyContent = next.JustifyContent;
            impact |= StyleChangeImpact.LayoutAffecting;
        }
        if (layout.AlignItems != next.AlignItems)
        {
            layout.AlignItems = next.AlignItems;
            impact |= StyleChangeImpact.LayoutAffecting;
        }

        if (visual.BackgroundRgba != next.BackgroundRgba)
        {
            visual.BackgroundRgba = next.BackgroundRgba;
            impact |= StyleChangeImpact.PaintOnly;
        }
        if (visual.BorderColorRgba != next.BorderColorRgba)
        {
            visual.BorderColorRgba = next.BorderColorRgba;
            impact |= StyleChangeImpact.PaintOnly;
        }
        if (visual.TextColorRgba != next.TextColorRgba)
        {
            visual.TextColorRgba = next.TextColorRgba;
            impact |= StyleChangeImpact.PaintOnly;
        }
        if (visual.BorderRadius != next.BorderRadius)
        {
            visual.BorderRadius = next.BorderRadius;
            impact |= StyleChangeImpact.PaintOnly;
        }
        if (visual.FontSize != next.FontSize)
        {
            visual.FontSize = next.FontSize;
            impact |= StyleChangeImpact.LayoutAffecting | StyleChangeImpact.PaintOnly;
        }
        if (previous.FontWeight != next.FontWeight)
        {
            impact |= StyleChangeImpact.LayoutAffecting | StyleChangeImpact.PaintOnly;
        }
        if (previous.LineHeight != next.LineHeight)
        {
            impact |= StyleChangeImpact.LayoutAffecting | StyleChangeImpact.PaintOnly;
        }

        if (visual.Opacity != next.Opacity)
        {
            visual.Opacity = next.Opacity;
            impact |= StyleChangeImpact.CompositorOnly;
        }
        if (visual.TranslateX != next.TranslateX)
        {
            visual.TranslateX = next.TranslateX;
            impact |= StyleChangeImpact.CompositorOnly;
        }
        if (visual.TranslateY != next.TranslateY)
        {
            visual.TranslateY = next.TranslateY;
            impact |= StyleChangeImpact.CompositorOnly;
        }

        if (updateThemeHash)
        {
            visual.ThemeHash = next.ThemeHash;
        }

        var dirty = DirtyFlags.None;
        if ((impact & StyleChangeImpact.LayoutAffecting) != 0) dirty |= DirtyFlags.Layout | DirtyFlags.Paint;
        if ((impact & StyleChangeImpact.PaintOnly) != 0) dirty |= DirtyFlags.Paint;
        if ((impact & StyleChangeImpact.CompositorOnly) != 0) dirty |= DirtyFlags.Compositor;

        if (dirty != DirtyFlags.None)
        {
            arena.MarkDirty(node, dirty);
        }

        return impact;
    }
}
