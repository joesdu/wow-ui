using System.Numerics;
using System.Text;
using WowUI.Core;

namespace WowUI.Style;

/// <summary>
/// Attribute match operator for <c>[data-*]</c> CSS attribute selectors.
/// </summary>
public enum AttributeMatchKind : byte
{
    /// <summary><c>[data-x]</c> — attribute is present with any value.</summary>
    Exists = 0,
    /// <summary><c>[data-x="v"]</c> — exact ordinal value match.</summary>
    Equals = 1,
    /// <summary><c>[data-x^="v"]</c> — value starts with non-empty prefix.</summary>
    Prefix = 2,
    /// <summary><c>[data-x$="v"]</c> — value ends with non-empty suffix.</summary>
    Suffix = 3,
    /// <summary><c>[data-x*="v"]</c> — value contains non-empty substring.</summary>
    Substring = 4,
    /// <summary><c>[data-x~="v"]</c> — whitespace-separated token list contains non-empty word.</summary>
    IncludesWord = 5,
    /// <summary><c>[data-x|="v"]</c> — value equals <c>v</c> or starts with <c>v-</c>.</summary>
    DashMatch = 6
}

/// <summary>
/// Compiled attribute selector matching a node's <c>data-*</c> attributes.
/// </summary>
public readonly record struct AttributeSelector(
    ushort NameAtom,
    AttributeMatchKind MatchKind = AttributeMatchKind.Exists,
    string? Value = null)
{
    /// <summary>Creates an attribute selector by normalizing and interning the attribute name.</summary>
    public static AttributeSelector Create(string name, AttributeMatchKind matchKind = AttributeMatchKind.Exists, string? value = null)
        => new(StyleSelector.InternAttributeName(name), matchKind, value);

    internal bool MatchesValue(string actualValue)
    {
        switch (MatchKind)
        {
            case AttributeMatchKind.Exists:
                return true;
            case AttributeMatchKind.Equals:
                return string.Equals(actualValue, Value ?? string.Empty, StringComparison.Ordinal);
            case AttributeMatchKind.Prefix:
                return Value is { Length: > 0 } prefix && actualValue.StartsWith(prefix, StringComparison.Ordinal);
            case AttributeMatchKind.Suffix:
                return Value is { Length: > 0 } suffix && actualValue.EndsWith(suffix, StringComparison.Ordinal);
            case AttributeMatchKind.Substring:
                return Value is { Length: > 0 } sub && actualValue.Contains(sub, StringComparison.Ordinal);
            case AttributeMatchKind.IncludesWord:
                return MatchesWhitespaceWord(actualValue, Value);
            case AttributeMatchKind.DashMatch:
                return Value is { Length: > 0 } dash &&
                       (string.Equals(actualValue, dash, StringComparison.Ordinal) ||
                        (actualValue.Length > dash.Length &&
                         actualValue.StartsWith(dash, StringComparison.Ordinal) &&
                         actualValue[dash.Length] == '-'));
            default:
                return false;
        }
    }

    private static bool MatchesWhitespaceWord(string actual, string? expected)
    {
        if (string.IsNullOrEmpty(expected)) return false;
        var span = actual.AsSpan();
        var target = expected.AsSpan();
        var i = 0;
        while (i < span.Length)
        {
            while (i < span.Length && char.IsWhiteSpace(span[i])) i++;
            var start = i;
            while (i < span.Length && !char.IsWhiteSpace(span[i])) i++;
            if (i > start && span.Slice(start, i - start).SequenceEqual(target))
            {
                return true;
            }
        }
        return false;
    }
}

/// <summary>
/// Combinator linking a compound selector segment to the segment immediately to its left.
/// </summary>
public enum SelectorCombinator : byte
{
    /// <summary>Leftmost compound segment (no combinator to the left).</summary>
    None = 0,
    /// <summary>Descendant combinator (<c>.a .b</c>): matches any ancestor.</summary>
    Descendant = 1,
    /// <summary>Child combinator (<c>.a &gt; .b</c>): matches the direct parent only.</summary>
    Child = 2,
    /// <summary>Adjacent sibling combinator (<c>.a + .b</c>): matches the immediately preceding sibling.</summary>
    AdjacentSibling = 3,
    /// <summary>General sibling combinator (<c>.a ~ .b</c>): matches any preceding sibling.</summary>
    GeneralSibling = 4
}

/// <summary>Structural and tree-aware pseudo-classes on a compound selector.</summary>
[Flags]
public enum StructuralPseudoMask : ushort
{
    None = 0,
    FirstChild = 1 << 0,
    LastChild = 1 << 1,
    OnlyChild = 1 << 2,
    Empty = 1 << 3,
    Enabled = 1 << 4,
    FocusWithin = 1 << 5
}

/// <summary>Compiled <c>:nth-child(An+B)</c> or <c>:nth-last-child(An+B)</c> predicate.</summary>
public readonly record struct NthChildPredicate(int Step, int Offset, bool FromEnd)
{
    internal bool Matches(int oneBasedIndex)
    {
        if (Step == 0) return oneBasedIndex == Offset;
        var diff = oneBasedIndex - Offset;
        return (diff % Step) == 0 && (diff / Step) >= 0;
    }
}

/// <summary>Kind of selector-list functional pseudo-class (<c>:not()</c>, <c>:is()</c>, <c>:where()</c>).</summary>
public enum FunctionalPseudoKind : byte
{
    Not = 0,
    Is = 1,
    Where = 2
}

/// <summary>Compiled functional selector-list predicate (<c>:not(...)</c>, <c>:is(...)</c>, <c>:where(...)</c>).</summary>
public readonly record struct FunctionalPseudoPredicate(FunctionalPseudoKind Kind, StyleSelector[] Selectors);

/// <summary>
/// Single compiled compound selector segment (optional tag, classes, pseudo-classes, <c>[data-*]</c> attributes)
/// with precomputed 64-bit Bloom bitmasks for fast-path rejection.
/// </summary>
public sealed class CompoundSelector
{
    private readonly ushort[] _idAtoms;
    private readonly ushort[] _classAtoms;
    private readonly AttributeSelector[] _attributes;
    private readonly NthChildPredicate[] _nthPredicates;
    private readonly FunctionalPseudoPredicate[] _functionalPredicates;

    public CompoundSelector(
        ElementTag? tag,
        ushort[]? classAtoms,
        ElementStateFlags requiredState,
        AttributeSelector[]? attributes,
        SelectorCombinator combinatorFromLeft = SelectorCombinator.None,
        ushort[]? idAtoms = null,
        StructuralPseudoMask structuralPseudos = StructuralPseudoMask.None,
        NthChildPredicate[]? nthPredicates = null,
        FunctionalPseudoPredicate[]? functionalPredicates = null)
    {
        Tag = tag;
        _idAtoms = idAtoms is { Length: > 0 } ? idAtoms : Array.Empty<ushort>();
        _classAtoms = classAtoms is { Length: > 0 } ? classAtoms : Array.Empty<ushort>();
        RequiredState = requiredState;
        _attributes = attributes is { Length: > 0 } ? attributes : Array.Empty<AttributeSelector>();
        CombinatorFromLeft = combinatorFromLeft;
        StructuralPseudos = structuralPseudos;
        _nthPredicates = nthPredicates is { Length: > 0 } ? nthPredicates : Array.Empty<NthChildPredicate>();
        _functionalPredicates = functionalPredicates is { Length: > 0 } ? functionalPredicates : Array.Empty<FunctionalPseudoPredicate>();

        ulong classMask = 0UL;
        for (var i = 0; i < _classAtoms.Length; i++)
        {
            if (_classAtoms[i] != 0)
            {
                classMask |= 1UL << (_classAtoms[i] & 63);
            }
        }
        RequiredClassMask = classMask;

        ulong attrMask = 0UL;
        for (var i = 0; i < _attributes.Length; i++)
        {
            if (_attributes[i].NameAtom != 0)
            {
                attrMask |= 1UL << (_attributes[i].NameAtom & 63);
            }
        }
        RequiredAttributeMask = attrMask;

        var nonZeroIds = 0;
        for (var i = 0; i < _idAtoms.Length; i++)
        {
            if (_idAtoms[i] != 0) nonZeroIds++;
        }

        var nonZeroClasses = 0;
        for (var i = 0; i < _classAtoms.Length; i++)
        {
            if (_classAtoms[i] != 0) nonZeroClasses++;
        }

        var idCount = nonZeroIds;
        var classLikeCount = nonZeroClasses
            + _attributes.Length
            + BitOperations.PopCount((uint)requiredState)
            + BitOperations.PopCount((uint)structuralPseudos)
            + _nthPredicates.Length;
        var typeCount = tag.HasValue ? 1 : 0;

        for (var i = 0; i < _functionalPredicates.Length; i++)
        {
            var fp = _functionalPredicates[i];
            if (fp.Kind == FunctionalPseudoKind.Where || fp.Selectors is not { Length: > 0 })
            {
                continue;
            }
            var maxSpec = fp.Selectors[0].Specificity;
            for (var s = 1; s < fp.Selectors.Length; s++)
            {
                if (fp.Selectors[s].Specificity.CompareTo(maxSpec) > 0)
                {
                    maxSpec = fp.Selectors[s].Specificity;
                }
            }
            idCount += maxSpec.IdCount;
            classLikeCount += maxSpec.ClassLikeCount;
            typeCount += maxSpec.TypeCount;
        }

        Specificity = SelectorSpecificity.FromCounts(
            idCount: idCount,
            classLikeCount: classLikeCount,
            typeCount: typeCount);
    }

    /// <summary>Optional element tag constraint (null matches any tag).</summary>
    public ElementTag? Tag { get; }

    /// <summary>Interned CSS <c>#id</c> atoms required by this compound selector.</summary>
    public IReadOnlyList<ushort> IdAtoms => _idAtoms;

    /// <summary>Interned CSS class atoms required by this compound selector.</summary>
    public IReadOnlyList<ushort> ClassAtoms => _classAtoms;

    /// <summary>Bitmask of pseudo-class states required on this element.</summary>
    public ElementStateFlags RequiredState { get; }

    /// <summary>Bitmask of structural/tree-aware pseudo-classes required on this element.</summary>
    public StructuralPseudoMask StructuralPseudos { get; }

    /// <summary>Compiled <c>:nth-child</c>/<c>:nth-last-child</c> predicates required on this element.</summary>
    public IReadOnlyList<NthChildPredicate> NthPredicates => _nthPredicates;

    /// <summary>Compiled <c>:not()</c>/<c>:is()</c>/<c>:where()</c> predicates required on this element.</summary>
    public IReadOnlyList<FunctionalPseudoPredicate> FunctionalPredicates => _functionalPredicates;

    /// <summary>Compiled <c>[data-*]</c> attribute predicates required on this element.</summary>
    public IReadOnlyList<AttributeSelector> Attributes => _attributes;

    /// <summary>Combinator joining this segment to the left segment.</summary>
    public SelectorCombinator CombinatorFromLeft { get; }

    /// <summary>Precomputed 64-bit class Bloom mask for O(1) fast-path rejection.</summary>
    public ulong RequiredClassMask { get; }

    /// <summary>Precomputed 64-bit attribute Bloom mask for O(1) fast-path rejection.</summary>
    public ulong RequiredAttributeMask { get; }

    /// <summary>CSS specificity contributed by this compound segment.</summary>
    public SelectorSpecificity Specificity { get; }

    internal ushort PrimaryClassAtom => _classAtoms.Length > 0 ? _classAtoms[0] : (ushort)0;
    internal ushort ExtraClassAtom => _classAtoms.Length > 1 ? _classAtoms[1] : (ushort)0;
    internal bool HasDynamicOrStructuralPseudos => StructuralPseudos != StructuralPseudoMask.None || _nthPredicates.Length > 0 || _functionalPredicates.Length > 0;

    /// <summary>Returns a copy of this compound selector with additional pseudo-class state flags OR'd in.</summary>
    public CompoundSelector WithAddedState(ElementStateFlags addedState)
        => new(Tag, _classAtoms, RequiredState | addedState, _attributes, CombinatorFromLeft, _idAtoms, StructuralPseudos, _nthPredicates, _functionalPredicates);

    internal bool MatchesNode(
        NodeArena arena,
        ArenaStyleState? arenaState,
        NodeId node,
        ulong nodeClassMask,
        ulong nodeAttrMask,
        ElementStateFlags nodeState,
        bool classesExact = false,
        ulong packedClasses = 0UL,
        ushort requiredScopeId = 0)
    {
        // Fast-path bitmask rejection (3 bitwise ops eliminate the vast majority of non-matching rules)
        if ((nodeState & RequiredState) != RequiredState) return false;
        if ((nodeClassMask & RequiredClassMask) != RequiredClassMask) return false;
        if ((nodeAttrMask & RequiredAttributeMask) != RequiredAttributeMask) return false;
        if (Tag.HasValue && arena.GetTag(node) != Tag.Value) return false;

        if (_idAtoms.Length > 0)
        {
            if (arenaState is null) return false;
            var nodeIdAtom = arenaState.GetElementIdAtom(node);
            if (nodeIdAtom == 0) return false;
            for (var i = 0; i < _idAtoms.Length; i++)
            {
                if (_idAtoms[i] != 0 && _idAtoms[i] != nodeIdAtom)
                {
                    return false;
                }
            }
        }

        // Exact class verification (guards against mod-64 Bloom collisions; uses 4-slot packed ulong when <=4 classes)
        if (classesExact)
        {
            for (var i = 0; i < _classAtoms.Length; i++)
            {
                var atom = _classAtoms[i];
                if (atom != 0 && !ArenaStyleState.PackedContainsAtom(packedClasses, atom))
                {
                    return false;
                }
            }
        }
        else
        {
            for (var i = 0; i < _classAtoms.Length; i++)
            {
                var atom = _classAtoms[i];
                if (atom != 0 && !arena.HasClassAtom(node, atom))
                {
                    return false;
                }
            }
        }

        // Exact attribute verification
        if (_attributes.Length > 0)
        {
            if (arenaState is null) return false;
            for (var i = 0; i < _attributes.Length; i++)
            {
                var attr = _attributes[i];
                if (!arenaState.TryGetDataAttribute(node, attr.NameAtom, out var actual) ||
                    actual is null ||
                    !attr.MatchesValue(actual))
                {
                    return false;
                }
            }
        }

        if (StructuralPseudos != StructuralPseudoMask.None)
        {
            var topo = arena.GetTopology(node);
            if ((StructuralPseudos & StructuralPseudoMask.FirstChild) != 0 && !topo.PrevSibling.IsNone) return false;
            if ((StructuralPseudos & StructuralPseudoMask.LastChild) != 0 && !topo.NextSibling.IsNone) return false;
            if ((StructuralPseudos & StructuralPseudoMask.OnlyChild) != 0 && (!topo.PrevSibling.IsNone || !topo.NextSibling.IsNone)) return false;
            if ((StructuralPseudos & StructuralPseudoMask.Empty) != 0 && (!topo.FirstChild.IsNone || !string.IsNullOrEmpty(arena.GetText(node)))) return false;
            if ((StructuralPseudos & StructuralPseudoMask.Enabled) != 0 && (nodeState & ElementStateFlags.Disabled) != 0) return false;
            if ((StructuralPseudos & StructuralPseudoMask.FocusWithin) != 0)
            {
                if ((nodeState & (ElementStateFlags.Focus | ElementStateFlags.FocusVisible)) == 0 && !HasFocusedDescendant(arena, node))
                {
                    return false;
                }
            }
        }

        if (_nthPredicates.Length > 0)
        {
            var fromStart = 0;
            var fromEnd = 0;
            for (var i = 0; i < _nthPredicates.Length; i++)
            {
                var pred = _nthPredicates[i];
                if (pred.FromEnd)
                {
                    if (fromEnd == 0)
                    {
                        var idx = 1;
                        var next = arena.GetTopology(node).NextSibling;
                        while (!next.IsNone && arena.IsAlive(next))
                        {
                            idx++;
                            next = arena.GetTopology(next).NextSibling;
                        }
                        fromEnd = idx;
                    }
                    if (!pred.Matches(fromEnd)) return false;
                }
                else
                {
                    if (fromStart == 0)
                    {
                        var idx = 1;
                        var prev = arena.GetTopology(node).PrevSibling;
                        while (!prev.IsNone && arena.IsAlive(prev))
                        {
                            idx++;
                            prev = arena.GetTopology(prev).PrevSibling;
                        }
                        fromStart = idx;
                    }
                    if (!pred.Matches(fromStart)) return false;
                }
            }
        }

        if (_functionalPredicates.Length > 0)
        {
            for (var i = 0; i < _functionalPredicates.Length; i++)
            {
                var fp = _functionalPredicates[i];
                var anyMatched = false;
                for (var s = 0; s < fp.Selectors.Length; s++)
                {
                    if (fp.Selectors[s].Matches(
                            arena, arenaState, node, nodeClassMask, nodeAttrMask, nodeState,
                            requiredScopeId: requiredScopeId,
                            hasAncestorBloom: false, ancestorClassMask: 0UL, ancestorAttrMask: 0UL, ancestorStateMask: ElementStateFlags.None,
                            classesExact: classesExact, packedClasses: packedClasses))
                    {
                        anyMatched = true;
                        break;
                    }
                }
                if (fp.Kind == FunctionalPseudoKind.Not)
                {
                    if (anyMatched) return false;
                }
                else
                {
                    if (!anyMatched) return false;
                }
            }
        }

        return true;
    }

    private static bool HasFocusedDescendant(NodeArena arena, NodeId root)
    {
        var cur = arena.GetTopology(root).FirstChild;
        while (!cur.IsNone)
        {
            if (arena.IsAlive(cur))
            {
                if ((arena.GetState(cur) & (ElementStateFlags.Focus | ElementStateFlags.FocusVisible)) != 0)
                {
                    return true;
                }
                var firstChild = arena.GetTopology(cur).FirstChild;
                if (!firstChild.IsNone)
                {
                    cur = firstChild;
                    continue;
                }
            }

            while (!cur.IsNone && cur != root)
            {
                var next = arena.GetTopology(cur).NextSibling;
                if (!next.IsNone)
                {
                    cur = next;
                    break;
                }
                cur = arena.GetTopology(cur).Parent;
                if (cur == root) return false;
            }
        }
        return false;
    }
}

/// <summary>
/// Compiled CSS complex selector supporting simple/compound classes, descendant (' '), child ('&gt;'),
/// multi pseudo-classes (<c>:hover</c>, <c>:active</c>, <c>:focus</c>, <c>:focus-visible</c>, <c>:disabled</c>, <c>:checked</c>),
/// <c>[data-*]</c> attributes, specificity computation, and bitmask fast-path matching.
/// </summary>
public sealed class StyleSelector
{
    private readonly CompoundSelector[] _segments;

    /// <summary>Universal selector matching every node with specificity (0, 0, 0).</summary>
    public static readonly StyleSelector Universal = new(
        new CompoundSelector(null, Array.Empty<ushort>(), ElementStateFlags.None, Array.Empty<AttributeSelector>(), SelectorCombinator.None));

    public StyleSelector(params CompoundSelector[] segments)
    {
        if (segments is null || segments.Length == 0)
        {
            throw new ArgumentException("A StyleSelector must contain at least one compound segment.", nameof(segments));
        }

        _segments = segments;

        var idCount = 0;
        var classLikeCount = 0;
        var typeCount = 0;
        ulong ancestorClassMask = 0UL;
        ulong ancestorAttrMask = 0UL;
        var ancestorStateMask = ElementStateFlags.None;
        var hasSibling = false;
        var hasStructuralOrDynamic = false;

        for (var i = 0; i < segments.Length; i++)
        {
            var seg = segments[i];
            idCount += seg.Specificity.IdCount;
            classLikeCount += seg.Specificity.ClassLikeCount;
            typeCount += seg.Specificity.TypeCount;

            if (seg.CombinatorFromLeft == SelectorCombinator.AdjacentSibling ||
                seg.CombinatorFromLeft == SelectorCombinator.GeneralSibling)
            {
                hasSibling = true;
            }
            if (seg.HasDynamicOrStructuralPseudos)
            {
                hasStructuralOrDynamic = true;
            }

            // Segment i is a guaranteed ancestor of the subject iff the combinator immediately to its right
            // moves vertically upward (Child or Descendant), never horizontally to a sibling (+ / ~).
            if (i < segments.Length - 1 &&
                (segments[i + 1].CombinatorFromLeft == SelectorCombinator.Child ||
                 segments[i + 1].CombinatorFromLeft == SelectorCombinator.Descendant))
            {
                ancestorClassMask |= seg.RequiredClassMask;
                ancestorAttrMask |= seg.RequiredAttributeMask;
                ancestorStateMask |= seg.RequiredState;
            }
        }

        Specificity = SelectorSpecificity.FromCounts(idCount, classLikeCount, typeCount);
        RequiredAncestorClassMask = ancestorClassMask;
        RequiredAncestorAttributeMask = ancestorAttrMask;
        RequiredAncestorStateMask = ancestorStateMask;
        HasSiblingCombinator = hasSibling;
        HasStructuralOrDynamicPseudos = hasStructuralOrDynamic;
    }

    /// <summary>Ordered compound segments from leftmost ancestor to rightmost subject.</summary>
    public IReadOnlyList<CompoundSelector> Segments => _segments;

    /// <summary>Rightmost compound segment matched directly against the target node.</summary>
    public CompoundSelector Subject => _segments[_segments.Length - 1];

    /// <summary>Whether this selector requires ancestor/parent/sibling traversal.</summary>
    public bool HasAncestors => _segments.Length > 1;

    /// <summary>Whether this selector uses adjacent (<c>+</c>) or general (<c>~</c>) sibling combinators.</summary>
    public bool HasSiblingCombinator { get; }

    /// <summary>Whether any segment uses structural/functional pseudo-classes (<c>:first-child</c>, <c>:nth-child</c>, <c>:focus-within</c>, <c>:not()</c>, etc.).</summary>
    public bool HasStructuralOrDynamicPseudos { get; }

    /// <summary>Precomputed total CSS specificity across all compound segments.</summary>
    public SelectorSpecificity Specificity { get; }

    /// <summary>Precomputed 64-bit union of class Bloom masks across all ancestor segments.</summary>
    public ulong RequiredAncestorClassMask { get; }

    /// <summary>Precomputed 64-bit union of attribute Bloom masks across all ancestor segments.</summary>
    public ulong RequiredAncestorAttributeMask { get; }

    /// <summary>Precomputed union of pseudo-class flags across all ancestor segments.</summary>
    public ElementStateFlags RequiredAncestorStateMask { get; }

    /// <summary>Creates a simple or two-class compound selector with optional pseudo-class state flags.</summary>
    public static StyleSelector ForClass(
        ushort primaryClassAtom,
        ushort extraClassAtom = 0,
        ElementStateFlags state = ElementStateFlags.None)
    {
        ushort[] classes;
        if (primaryClassAtom != 0 && extraClassAtom != 0)
        {
            classes = [primaryClassAtom, extraClassAtom];
        }
        else if (primaryClassAtom != 0)
        {
            classes = [primaryClassAtom];
        }
        else if (extraClassAtom != 0)
        {
            classes = [extraClassAtom];
        }
        else
        {
            classes = Array.Empty<ushort>();
        }

        return new StyleSelector(
            new CompoundSelector(null, classes, state, Array.Empty<AttributeSelector>(), SelectorCombinator.None));
    }

    /// <summary>Returns a copy of this selector with additional pseudo-class state flags applied to its subject segment.</summary>
    public StyleSelector WithAddedState(ElementStateFlags addedState)
    {
        var next = new CompoundSelector[_segments.Length];
        for (var i = 0; i < _segments.Length - 1; i++)
        {
            next[i] = _segments[i];
        }
        next[_segments.Length - 1] = Subject.WithAddedState(addedState);
        return new StyleSelector(next);
    }

    /// <summary>
    /// Tests whether this selector matches <paramref name="node"/> inside <paramref name="arena"/>.
    /// When <paramref name="requiredScopeId"/> is non-zero, both the target node and all matched ancestors must belong to that scope.
    /// </summary>
    public bool Matches(NodeArena arena, NodeId node, ushort requiredScopeId = 0)
    {
        if (!arena.IsAlive(node)) return false;
        ArenaStyleState.TryGet(arena, out var arenaState);
        if (requiredScopeId != 0 && (arenaState?.GetNodeScope(node) ?? 0) != requiredScopeId)
        {
            return false;
        }
        var nodeClassMask = arena.GetPackedClassInfo(node, out var packedClasses, out var classesExact, out _);
        var nodeAttrMask = arenaState?.GetAttributeBitmask(node) ?? 0UL;
        var nodeState = arena.GetState(node);
        return Matches(
            arena, arenaState, node, nodeClassMask, nodeAttrMask, nodeState,
            requiredScopeId: requiredScopeId,
            hasAncestorBloom: false, ancestorClassMask: 0UL, ancestorAttrMask: 0UL, ancestorStateMask: ElementStateFlags.None,
            classesExact: classesExact, packedClasses: packedClasses);
    }

    internal bool Matches(
        NodeArena arena,
        ArenaStyleState? arenaState,
        NodeId node,
        ulong nodeClassMask,
        ulong nodeAttrMask,
        ElementStateFlags nodeState,
        ushort requiredScopeId,
        bool hasAncestorBloom,
        ulong ancestorClassMask,
        ulong ancestorAttrMask,
        ElementStateFlags ancestorStateMask,
        bool classesExact = false,
        ulong packedClasses = 0UL)
    {
        var subject = _segments[_segments.Length - 1];
        if (!subject.MatchesNode(arena, arenaState, node, nodeClassMask, nodeAttrMask, nodeState, classesExact, packedClasses, requiredScopeId))
        {
            return false;
        }

        if (_segments.Length == 1)
        {
            return true;
        }

        // Fast-path ancestor Bloom rejection during top-down tree traversal
        if (hasAncestorBloom)
        {
            if ((ancestorClassMask & RequiredAncestorClassMask) != RequiredAncestorClassMask) return false;
            if ((ancestorAttrMask & RequiredAncestorAttributeMask) != RequiredAncestorAttributeMask) return false;
            if ((ancestorStateMask & RequiredAncestorStateMask) != RequiredAncestorStateMask) return false;
        }

        return MatchLeft(arena, arenaState, _segments.Length - 1, node, requiredScopeId);
    }

    private bool MatchLeft(
        NodeArena arena,
        ArenaStyleState? arenaState,
        int rightSegIndex,
        NodeId rightNode,
        ushort requiredScopeId)
    {
        var combinator = _segments[rightSegIndex].CombinatorFromLeft;
        var leftSegIndex = rightSegIndex - 1;
        var leftSeg = _segments[leftSegIndex];

        if (combinator == SelectorCombinator.AdjacentSibling)
        {
            var prevSib = arena.GetTopology(rightNode).PrevSibling;
            if (prevSib.IsNone || !arena.IsAlive(prevSib)) return false;
            if (!MatchAncestorNode(arena, arenaState, leftSeg, prevSib, requiredScopeId)) return false;
            return leftSegIndex == 0 || MatchLeft(arena, arenaState, leftSegIndex, prevSib, requiredScopeId);
        }

        if (combinator == SelectorCombinator.GeneralSibling)
        {
            var prevSib = arena.GetTopology(rightNode).PrevSibling;
            while (!prevSib.IsNone && arena.IsAlive(prevSib))
            {
                if (MatchAncestorNode(arena, arenaState, leftSeg, prevSib, requiredScopeId))
                {
                    if (leftSegIndex == 0 || MatchLeft(arena, arenaState, leftSegIndex, prevSib, requiredScopeId))
                    {
                        return true;
                    }
                }
                prevSib = arena.GetTopology(prevSib).PrevSibling;
            }
            return false;
        }

        var parent = arena.GetTopology(rightNode).Parent;
        if (combinator == SelectorCombinator.Child)
        {
            if (parent.IsNone || !arena.IsAlive(parent)) return false;
            if (!MatchAncestorNode(arena, arenaState, leftSeg, parent, requiredScopeId)) return false;
            return leftSegIndex == 0 || MatchLeft(arena, arenaState, leftSegIndex, parent, requiredScopeId);
        }

        // Descendant combinator: walk ancestors upward with full backtracking for mixed combinator chains (e.g. '.a > .b .c')
        var ancestor = parent;
        while (!ancestor.IsNone && arena.IsAlive(ancestor))
        {
            if (MatchAncestorNode(arena, arenaState, leftSeg, ancestor, requiredScopeId))
            {
                if (leftSegIndex == 0 || MatchLeft(arena, arenaState, leftSegIndex, ancestor, requiredScopeId))
                {
                    return true;
                }
            }
            ancestor = arena.GetTopology(ancestor).Parent;
        }

        return false;
    }

    private static bool MatchAncestorNode(
        NodeArena arena,
        ArenaStyleState? arenaState,
        CompoundSelector segment,
        NodeId candidate,
        ushort requiredScopeId)
    {
        if (requiredScopeId != 0 && (arenaState?.GetNodeScope(candidate) ?? 0) != requiredScopeId)
        {
            return false;
        }

        var state = arena.GetState(candidate);
        if ((state & segment.RequiredState) != segment.RequiredState) return false;

        var attrMask = arenaState?.GetAttributeBitmask(candidate) ?? 0UL;
        if ((attrMask & segment.RequiredAttributeMask) != segment.RequiredAttributeMask) return false;

        var classMask = arena.GetPackedClassInfo(candidate, out var packedClasses, out var classesExact, out _);
        return segment.MatchesNode(arena, arenaState, candidate, classMask, attrMask, state, classesExact, packedClasses, requiredScopeId);
    }

    /// <summary>Parses a single CSS complex selector into a compiled <see cref="StyleSelector"/>.</summary>
    public static StyleSelector Parse(string selector)
    {
        if (!TryParse(selector, out var parsed, out var error))
        {
            throw new FormatException(error ?? $"Invalid CSS selector '{selector}'.");
        }
        return parsed!;
    }

    /// <summary>Parses a comma-separated CSS selector list into compiled <see cref="StyleSelector"/> instances.</summary>
    public static StyleSelector[] ParseList(string selectorList)
    {
        if (!TryParseList(selectorList, out var list, out var error))
        {
            throw new FormatException(error ?? $"Invalid CSS selector list '{selectorList}'.");
        }
        return list!;
    }

    /// <summary>Attempts to parse a comma-separated CSS selector list without throwing.</summary>
    public static bool TryParseList(string selectorList, out StyleSelector[]? selectors, out string? error)
    {
        selectors = null;
        error = null;

        if (string.IsNullOrWhiteSpace(selectorList))
        {
            error = "CSS selector cannot be empty.";
            return false;
        }

        var parts = SplitTopLevelComma(selectorList);
        var result = new StyleSelector[parts.Count];
        for (var i = 0; i < parts.Count; i++)
        {
            var trimmed = parts[i].Trim();
            if (!TryParse(trimmed, out var sel, out error))
            {
                return false;
            }
            result[i] = sel!;
        }

        selectors = result;
        return true;
    }

    /// <summary>Attempts to parse a single CSS complex selector into a compiled <see cref="StyleSelector"/>.</summary>
    public static bool TryParse(string text, out StyleSelector? selector, out string? error)
    {
        selector = null;
        error = null;

        if (string.IsNullOrWhiteSpace(text))
        {
            error = "CSS selector cannot be empty.";
            return false;
        }

        var segments = new List<CompoundSelector>();
        var pos = 0;
        var len = text.Length;
        SkipWhitespace(text, ref pos);
        var nextCombinator = SelectorCombinator.None;

        while (pos < len)
        {
            if (segments.Count > 0)
            {
                var sawWhitespace = SkipWhitespace(text, ref pos);
                if (pos >= len) break;

                if (text[pos] == '>' || text[pos] == '+' || text[pos] == '~')
                {
                    var combChar = text[pos++];
                    SkipWhitespace(text, ref pos);
                    if (pos >= len)
                    {
                        error = $"Selector '{text}' cannot end with '{combChar}'.";
                        return false;
                    }
                    nextCombinator = combChar == '>'
                        ? SelectorCombinator.Child
                        : combChar == '+'
                            ? SelectorCombinator.AdjacentSibling
                            : SelectorCombinator.GeneralSibling;
                }
                else if (sawWhitespace)
                {
                    nextCombinator = SelectorCombinator.Descendant;
                }
                else
                {
                    error = $"Unexpected character '{text[pos]}' in selector '{text}' at offset {pos}.";
                    return false;
                }
            }
            else if (text[pos] == '>' || text[pos] == '+' || text[pos] == '~')
            {
                error = $"Selector '{text}' cannot start with '{text[pos]}'.";
                return false;
            }

            if (!TryParseCompound(text, ref pos, nextCombinator, out var compound, out error))
            {
                return false;
            }

            segments.Add(compound!);
        }

        if (segments.Count == 0)
        {
            error = $"Selector '{text}' contains no compound segments.";
            return false;
        }

        selector = new StyleSelector(segments.ToArray());
        return true;
    }

    /// <summary>Normalizes a <c>data-*</c> attribute name (lowercase, prefixed with <c>data-</c>) and interns its atom.</summary>
    public static ushort InternAttributeName(string name)
    {
        if (TryGetAttributeAtom(name, out var existing))
        {
            return existing;
        }
        var normalized = NormalizeAttributeName(name);
        return CssAtomRegistry.Intern(normalized);
    }

    internal static bool TryGetAttributeAtom(string name, out ushort atom)
    {
        if (IsAlreadyNormalizedDataAttribute(name))
        {
            return CssAtomRegistry.TryGetId(name, out atom);
        }

        var trimmed = name.AsSpan().Trim();
        if (trimmed.IsEmpty)
        {
            throw new ArgumentException("Attribute name cannot be empty.", nameof(name));
        }

        var hasPrefix = trimmed.StartsWith("data-", StringComparison.OrdinalIgnoreCase);
        var targetLen = hasPrefix ? trimmed.Length : trimmed.Length + 5;
        if (targetLen <= 128)
        {
            Span<char> buf = stackalloc char[targetLen];
            var dst = 0;
            if (!hasPrefix)
            {
                "data-".AsSpan().CopyTo(buf);
                dst = 5;
            }
            for (var i = 0; i < trimmed.Length; i++)
            {
                var ch = trimmed[i];
                buf[dst + i] = ch is >= 'A' and <= 'Z' ? (char)(ch + 32) : char.ToLowerInvariant(ch);
            }
            return CssAtomRegistry.TryGetId((ReadOnlySpan<char>)buf, out atom);
        }

        var normalized = NormalizeAttributeName(name);
        return CssAtomRegistry.TryGetId(normalized, out atom);
    }

    private static bool IsAlreadyNormalizedDataAttribute(string name)
    {
        if (name.Length < 6 || !name.StartsWith("data-", StringComparison.Ordinal))
        {
            return false;
        }
        if (char.IsWhiteSpace(name[0]) || char.IsWhiteSpace(name[^1]))
        {
            return false;
        }
        for (var i = 5; i < name.Length; i++)
        {
            var ch = name[i];
            if (ch is >= 'A' and <= 'Z' || ch > 0x7F)
            {
                return false;
            }
        }
        return true;
    }

    internal static string NormalizeAttributeName(string name)
    {
        if (IsAlreadyNormalizedDataAttribute(name))
        {
            return name;
        }
        var trimmed = name.Trim().ToLowerInvariant();
        if (trimmed.Length == 0)
        {
            throw new ArgumentException("Attribute name cannot be empty.", nameof(name));
        }
        return trimmed.StartsWith("data-", StringComparison.Ordinal) ? trimmed : "data-" + trimmed;
    }

    internal static ulong ComputeClassBitmask(IReadOnlyCollection<ushort> classes)
    {
        ulong mask = 0UL;
        if (classes is HashSet<ushort> set)
        {
            foreach (var atom in set)
            {
                mask |= 1UL << (atom & 63);
            }
            return mask;
        }
        if (classes is ushort[] arr)
        {
            for (var i = 0; i < arr.Length; i++)
            {
                mask |= 1UL << (arr[i] & 63);
            }
            return mask;
        }
        if (classes.Count == 0) return 0UL;
        foreach (var atom in classes)
        {
            mask |= 1UL << (atom & 63);
        }
        return mask;
    }

    internal static bool HasClassAtom(IReadOnlyCollection<ushort> classes, ushort atom)
    {
        if (classes is HashSet<ushort> set)
        {
            return set.Contains(atom);
        }
        if (classes is ushort[] arr)
        {
            return Array.IndexOf(arr, atom) >= 0;
        }
        if (classes.Count == 0)
        {
            return false;
        }
        foreach (var existing in classes)
        {
            if (existing == atom) return true;
        }
        return false;
    }

    private static bool TryParseCompound(
        string text,
        ref int pos,
        SelectorCombinator combinator,
        out CompoundSelector? compound,
        out string? error)
    {
        compound = null;
        error = null;

        ElementTag? tag = null;
        var isUniversal = false;
        List<ushort>? ids = null;
        List<ushort>? classes = null;
        var state = ElementStateFlags.None;
        var structural = StructuralPseudoMask.None;
        List<NthChildPredicate>? nthPreds = null;
        List<FunctionalPseudoPredicate>? funcPreds = null;
        List<AttributeSelector>? attrs = null;

        var len = text.Length;
        var startPos = pos;

        if (pos < len && text[pos] == '*')
        {
            isUniversal = true;
            pos++;
        }
        else if (pos < len && IsIdentStart(text[pos]))
        {
            var tagName = ReadIdent(text, ref pos).ToLowerInvariant();
            if (!TryMapElementTag(tagName, out var parsedTag))
            {
                error = $"Unknown element tag '{tagName}' in selector '{text}'.";
                return false;
            }
            tag = parsedTag;
        }

        while (pos < len)
        {
            var c = text[pos];
            if (c == '#')
            {
                pos++;
                var id = ReadIdent(text, ref pos);
                if (id.Length == 0)
                {
                    error = $"Expected identifier after '#' in selector '{text}'.";
                    return false;
                }
                ids ??= new List<ushort>(1);
                ids.Add(CssAtomRegistry.Intern(id));
            }
            else if (c == '.')
            {
                pos++;
                var cls = ReadIdent(text, ref pos);
                if (cls.Length == 0)
                {
                    error = $"Expected class name after '.' in selector '{text}'.";
                    return false;
                }
                classes ??= new List<ushort>(2);
                classes.Add(CssAtomRegistry.Intern(cls));
            }
            else if (c == ':')
            {
                pos++;
                if (pos < len && text[pos] == ':')
                {
                    error = $"Pseudo-elements ('::') are not supported in selector '{text}'.";
                    return false;
                }
                var pseudo = ReadIdent(text, ref pos).ToLowerInvariant();
                if (pos < len && text[pos] == '(')
                {
                    var argStart = pos + 1;
                    if (!TryConsumeBalancedParens(text, ref pos))
                    {
                        error = $"Unclosed '(' in ':{pseudo}' in selector '{text}'.";
                        return false;
                    }
                    var inner = text.Substring(argStart, pos - 1 - argStart).Trim();
                    if (pseudo is "nth-child" or "nth-last-child")
                    {
                        if (!TryParseNthExpression(inner, out var step, out var offset))
                        {
                            error = $"Invalid An+B expression '{inner}' in ':{pseudo}(...)' in selector '{text}'.";
                            return false;
                        }
                        nthPreds ??= new List<NthChildPredicate>(1);
                        nthPreds.Add(new NthChildPredicate(step, offset, FromEnd: pseudo == "nth-last-child"));
                    }
                    else if (pseudo is "not" or "is" or "where")
                    {
                        if (!TryParseList(inner, out var innerSels, out var innerErr) || innerSels is null || innerSels.Length == 0)
                        {
                            error = $"Invalid selector list inside ':{pseudo}({inner})': {innerErr}";
                            return false;
                        }
                        var kind = pseudo switch
                        {
                            "not" => FunctionalPseudoKind.Not,
                            "is" => FunctionalPseudoKind.Is,
                            _ => FunctionalPseudoKind.Where
                        };
                        funcPreds ??= new List<FunctionalPseudoPredicate>(1);
                        funcPreds.Add(new FunctionalPseudoPredicate(kind, innerSels));
                    }
                    else
                    {
                        error = $"Unsupported functional pseudo-class ':{pseudo}(...)' in selector '{text}'.";
                        return false;
                    }
                }
                else if (TryMapPseudoClass(pseudo, out var flag))
                {
                    state |= flag;
                }
                else if (TryMapStructuralPseudoClass(pseudo, out var structFlag))
                {
                    structural |= structFlag;
                }
                else
                {
                    error = $"Unsupported pseudo-class ':{pseudo}' in selector '{text}'.";
                    return false;
                }
            }
            else if (c == '[')
            {
                if (!TryParseAttribute(text, ref pos, out var attr, out error))
                {
                    return false;
                }
                attrs ??= new List<AttributeSelector>(1);
                attrs.Add(attr);
            }
            else if (char.IsWhiteSpace(c) || c == '>' || c == '+' || c == '~')
            {
                break;
            }
            else
            {
                error = $"Unexpected token '{c}' in selector '{text}' at offset {pos}.";
                return false;
            }
        }

        if (pos == startPos && !isUniversal)
        {
            error = $"Expected compound selector in '{text}' at offset {pos}.";
            return false;
        }

        compound = new CompoundSelector(
            tag,
            classes?.ToArray() ?? Array.Empty<ushort>(),
            state,
            attrs?.ToArray() ?? Array.Empty<AttributeSelector>(),
            combinator,
            ids?.ToArray(),
            structural,
            nthPreds?.ToArray(),
            funcPreds?.ToArray());
        return true;
    }

    private static bool TryParseAttribute(string text, ref int pos, out AttributeSelector attr, out string? error)
    {
        attr = default;
        error = null;

        pos++; // consume '['
        SkipWhitespace(text, ref pos);
        var rawName = ReadIdent(text, ref pos).ToLowerInvariant();
        if (rawName.Length == 0)
        {
            error = $"Expected attribute name inside '[...]' in selector '{text}'.";
            return false;
        }
        if (!rawName.StartsWith("data-", StringComparison.Ordinal))
        {
            error = $"Only [data-*] attribute selectors are supported; got '[{rawName}]' in '{text}'.";
            return false;
        }

        var nameAtom = CssAtomRegistry.Intern(rawName);
        SkipWhitespace(text, ref pos);
        if (pos >= text.Length)
        {
            error = $"Unclosed attribute selector '[' in '{text}'.";
            return false;
        }

        if (text[pos] == ']')
        {
            pos++;
            attr = new AttributeSelector(nameAtom, AttributeMatchKind.Exists, null);
            return true;
        }

        AttributeMatchKind matchKind;
        var c = text[pos];
        if (c == '=')
        {
            matchKind = AttributeMatchKind.Equals;
            pos++;
        }
        else if (pos + 1 < text.Length && text[pos + 1] == '=')
        {
            matchKind = c switch
            {
                '^' => AttributeMatchKind.Prefix,
                '$' => AttributeMatchKind.Suffix,
                '*' => AttributeMatchKind.Substring,
                '~' => AttributeMatchKind.IncludesWord,
                '|' => AttributeMatchKind.DashMatch,
                _ => (AttributeMatchKind)255
            };
            if ((byte)matchKind == 255)
            {
                error = $"Unsupported attribute operator '{c}=' in selector '{text}'.";
                return false;
            }
            pos += 2;
        }
        else
        {
            error = $"Expected attribute operator or ']' in selector '{text}' at offset {pos}.";
            return false;
        }

        SkipWhitespace(text, ref pos);
        if (pos >= text.Length)
        {
            error = $"Expected attribute value in selector '{text}'.";
            return false;
        }

        string value;
        if (text[pos] == '"' || text[pos] == '\'')
        {
            var quote = text[pos++];
            var sb = new StringBuilder();
            var closed = false;
            while (pos < text.Length)
            {
                if (text[pos] == '\\' && pos + 1 < text.Length)
                {
                    sb.Append(text[pos + 1]);
                    pos += 2;
                    continue;
                }
                if (text[pos] == quote)
                {
                    pos++;
                    closed = true;
                    break;
                }
                sb.Append(text[pos++]);
            }
            if (!closed)
            {
                error = $"Unterminated quoted attribute value in selector '{text}'.";
                return false;
            }
            value = sb.ToString();
        }
        else
        {
            var valStart = pos;
            while (pos < text.Length && text[pos] != ']' && !char.IsWhiteSpace(text[pos])) pos++;
            value = text.Substring(valStart, pos - valStart);
            if (value.Length == 0)
            {
                error = $"Expected attribute value in selector '{text}'.";
                return false;
            }
        }

        SkipWhitespace(text, ref pos);
        if (pos >= text.Length || text[pos] != ']')
        {
            error = $"Expected closing ']' in selector '{text}'.";
            return false;
        }

        pos++; // consume ']'
        attr = new AttributeSelector(nameAtom, matchKind, value);
        return true;
    }

    internal static bool TryMapPseudoClass(string pseudo, out ElementStateFlags flag)
    {
        switch (pseudo)
        {
            case "hover":
                flag = ElementStateFlags.Hover;
                return true;
            case "active":
                flag = ElementStateFlags.Active;
                return true;
            case "focus":
                flag = ElementStateFlags.Focus;
                return true;
            case "focus-visible":
                flag = ElementStateFlags.FocusVisible;
                return true;
            case "disabled":
                flag = ElementStateFlags.Disabled;
                return true;
            case "checked":
                flag = ElementStateFlags.Checked;
                return true;
            case "selected":
                flag = ElementStateFlags.Selected;
                return true;
            case "loading":
                flag = ElementStateFlags.Loading;
                return true;
            case "dragging":
                flag = ElementStateFlags.Dragging;
                return true;
            case "drag-over":
                flag = ElementStateFlags.DragOver;
                return true;
            default:
                flag = ElementStateFlags.None;
                return false;
        }
    }

    internal static bool TryMapElementTag(string tagName, out ElementTag tag)
    {
        switch (tagName)
        {
            case "root":
                tag = ElementTag.Root;
                return true;
            case "div":
                tag = ElementTag.Div;
                return true;
            case "span":
                tag = ElementTag.Span;
                return true;
            case "text":
                tag = ElementTag.Text;
                return true;
            case "button":
                tag = ElementTag.Button;
                return true;
            case "input":
                tag = ElementTag.Input;
                return true;
            case "img":
                tag = ElementTag.Image;
                return true;
            case "path":
                tag = ElementTag.Path;
                return true;
            case "scroll-view":
                tag = ElementTag.ScrollView;
                return true;
            case "virtual-list":
                tag = ElementTag.VirtualList;
                return true;
            case "portal":
                tag = ElementTag.Portal;
                return true;
            case "overlay":
                tag = ElementTag.Overlay;
                return true;
            default:
                tag = default;
                return false;
        }
    }

    internal static bool TryMapStructuralPseudoClass(string pseudo, out StructuralPseudoMask flag)
    {
        switch (pseudo)
        {
            case "first-child": flag = StructuralPseudoMask.FirstChild; return true;
            case "last-child": flag = StructuralPseudoMask.LastChild; return true;
            case "only-child": flag = StructuralPseudoMask.OnlyChild; return true;
            case "empty": flag = StructuralPseudoMask.Empty; return true;
            case "enabled": flag = StructuralPseudoMask.Enabled; return true;
            case "focus-within": flag = StructuralPseudoMask.FocusWithin; return true;
            default: flag = StructuralPseudoMask.None; return false;
        }
    }

    private static bool TryConsumeBalancedParens(string text, ref int pos)
    {
        if (pos >= text.Length || text[pos] != '(') return false;
        var depth = 0;
        var quote = '\0';
        while (pos < text.Length)
        {
            var c = text[pos++];
            if (quote != '\0')
            {
                if (c == '\\' && pos < text.Length) { pos++; continue; }
                if (c == quote) quote = '\0';
                continue;
            }
            if (c == '"' || c == '\'') quote = c;
            else if (c == '(') depth++;
            else if (c == ')')
            {
                depth--;
                if (depth == 0) return true;
            }
        }
        return false;
    }

    private static bool TryParseNthExpression(string raw, out int step, out int offset)
    {
        step = 0;
        offset = 0;
        var s = raw.Trim().ToLowerInvariant();
        if (s.Length == 0) return false;
        if (s == "odd") { step = 2; offset = 1; return true; }
        if (s == "even") { step = 2; offset = 0; return true; }

        var compact = new StringBuilder(s.Length);
        for (var i = 0; i < s.Length; i++)
        {
            if (!char.IsWhiteSpace(s[i])) compact.Append(s[i]);
        }
        var expr = compact.ToString();
        if (expr.Length == 0) return false;

        var nIdx = expr.IndexOf('n');
        if (nIdx < 0)
        {
            if (int.TryParse(expr, System.Globalization.NumberStyles.AllowLeadingSign, System.Globalization.CultureInfo.InvariantCulture, out var bOnly))
            {
                step = 0;
                offset = bOnly;
                return true;
            }
            return false;
        }

        var aPart = expr.Substring(0, nIdx);
        if (aPart.Length == 0 || aPart == "+") step = 1;
        else if (aPart == "-") step = -1;
        else if (!int.TryParse(aPart, System.Globalization.NumberStyles.AllowLeadingSign, System.Globalization.CultureInfo.InvariantCulture, out step))
        {
            return false;
        }

        var bPart = expr.Substring(nIdx + 1);
        if (bPart.Length == 0)
        {
            offset = 0;
            return true;
        }

        return (bPart[0] == '+' || bPart[0] == '-')
            && int.TryParse(bPart, System.Globalization.NumberStyles.AllowLeadingSign, System.Globalization.CultureInfo.InvariantCulture, out offset);
    }

    private static List<string> SplitTopLevelComma(string text)
    {
        var result = new List<string>(2);
        var bracketDepth = 0;
        var parenDepth = 0;
        var quote = '\0';
        var start = 0;

        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];
            if (quote != '\0')
            {
                if (c == '\\' && i + 1 < text.Length) { i++; continue; }
                if (c == quote) quote = '\0';
                continue;
            }
            if (c == '"' || c == '\'') quote = c;
            else if (c == '[') bracketDepth++;
            else if (c == ']' && bracketDepth > 0) bracketDepth--;
            else if (c == '(') parenDepth++;
            else if (c == ')' && parenDepth > 0) parenDepth--;
            else if (c == ',' && bracketDepth == 0 && parenDepth == 0)
            {
                result.Add(text.Substring(start, i - start));
                start = i + 1;
            }
        }

        result.Add(text.Substring(start));
        return result;
    }

    private static bool SkipWhitespace(string text, ref int pos)
    {
        var start = pos;
        while (pos < text.Length && char.IsWhiteSpace(text[pos])) pos++;
        return pos > start;
    }

    private static bool IsIdentStart(char c)
        => (c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z') || c == '_' || c == '-';

    private static bool IsIdentChar(char c)
        => IsIdentStart(c) || (c >= '0' && c <= '9');

    private static string ReadIdent(string text, ref int pos)
    {
        var start = pos;
        while (pos < text.Length && IsIdentChar(text[pos])) pos++;
        return text.Substring(start, pos - start);
    }
}
