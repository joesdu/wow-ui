using System.Runtime.CompilerServices;
using WowUI.Core;

namespace WowUI.Style;

/// <summary>
/// CSS selector specificity tuple (IDs, class-like selectors, type selectors) used for cascade ordering.
/// </summary>
public readonly record struct SelectorSpecificity(ushort IdCount, ushort ClassLikeCount, ushort TypeCount)
    : IComparable<SelectorSpecificity>
{
    /// <summary>Zero specificity (universal selector).</summary>
    public static readonly SelectorSpecificity Zero = new(0, 0, 0);

    /// <summary>Creates a specificity value from non-negative component counts.</summary>
    public static SelectorSpecificity FromCounts(int idCount, int classLikeCount, int typeCount) => new(
        (ushort)Math.Clamp(idCount, 0, ushort.MaxValue),
        (ushort)Math.Clamp(classLikeCount, 0, ushort.MaxValue),
        (ushort)Math.Clamp(typeCount, 0, ushort.MaxValue));

    /// <summary>Compares this specificity to another in standard CSS (A, B, C) lexicographic order.</summary>
    public int CompareTo(SelectorSpecificity other)
    {
        var cmp = IdCount.CompareTo(other.IdCount);
        if (cmp != 0) return cmp;
        cmp = ClassLikeCount.CompareTo(other.ClassLikeCount);
        if (cmp != 0) return cmp;
        return TypeCount.CompareTo(other.TypeCount);
    }

    public static bool operator <(SelectorSpecificity left, SelectorSpecificity right) => left.CompareTo(right) < 0;
    public static bool operator <=(SelectorSpecificity left, SelectorSpecificity right) => left.CompareTo(right) <= 0;
    public static bool operator >(SelectorSpecificity left, SelectorSpecificity right) => left.CompareTo(right) > 0;
    public static bool operator >=(SelectorSpecificity left, SelectorSpecificity right) => left.CompareTo(right) >= 0;
}

/// <summary>
/// Zero-allocation deferred percentage / <c>calc(...%)</c> sizing metadata captured by <see cref="StyleResolver"/>
/// so layout engines resolve percentage <c>width</c>/<c>height</c> directly against the true containing block
/// computed during Flexbox/Grid layout rather than pre-layout zero dimensions.
/// </summary>
public readonly struct StylePercentDimensions : IEquatable<StylePercentDimensions>
{
    private const byte FlagWidth = 1;
    private const byte FlagHeight = 2;

    /// <summary>Percentage component of CSS <c>width</c> (e.g. <c>100</c> for <c>100%</c>).</summary>
    public float WidthPercent { get; }

    /// <summary>Pre-resolved non-percentage pixel offset of CSS <c>width</c> (non-zero for <c>calc()</c>).</summary>
    public float WidthOffsetPx { get; }

    /// <summary>Percentage component of CSS <c>height</c> (e.g. <c>100</c> for <c>100%</c>).</summary>
    public float HeightPercent { get; }

    /// <summary>Pre-resolved non-percentage pixel offset of CSS <c>height</c> (non-zero for <c>calc()</c>).</summary>
    public float HeightOffsetPx { get; }

    private readonly byte _flags;

    /// <summary>True when CSS <c>width</c> depends on containing-block percentage.</summary>
    public bool HasWidthPercent => (_flags & FlagWidth) != 0;

    /// <summary>True when CSS <c>height</c> depends on containing-block percentage.</summary>
    public bool HasHeightPercent => (_flags & FlagHeight) != 0;

    /// <summary>True when either width or height carries a deferred percentage term.</summary>
    public bool HasAny => _flags != 0;

    private StylePercentDimensions(float widthPercent, float widthOffsetPx, float heightPercent, float heightOffsetPx, byte flags)
    {
        WidthPercent = widthPercent;
        WidthOffsetPx = widthOffsetPx;
        HeightPercent = heightPercent;
        HeightOffsetPx = heightOffsetPx;
        _flags = flags;
    }

    /// <summary>
    /// Resolves a deferred CSS percentage width against <paramref name="containingWidth"/>.
    /// Returns <see langword="false"/> if no percentage width is active; returns <see langword="true"/> with
    /// <see cref="float.NaN"/> when <paramref name="containingWidth"/> is indefinite (CSS Sizing auto fallback).
    /// </summary>
    public bool TryResolveWidth(float containingWidth, out float resolvedPx)
    {
        if ((_flags & FlagWidth) == 0)
        {
            resolvedPx = 0f;
            return false;
        }
        resolvedPx = float.IsFinite(containingWidth) && containingWidth >= 0f
            ? MathF.Max(0f, WidthOffsetPx + (WidthPercent * containingWidth) * 0.01f)
            : float.NaN;
        return true;
    }

    /// <summary>
    /// Resolves a deferred CSS percentage height against <paramref name="containingHeight"/>.
    /// Returns <see langword="false"/> if no percentage height is active; returns <see langword="true"/> with
    /// <see cref="float.NaN"/> when <paramref name="containingHeight"/> is indefinite (CSS Sizing auto fallback).
    /// </summary>
    public bool TryResolveHeight(float containingHeight, out float resolvedPx)
    {
        if ((_flags & FlagHeight) == 0)
        {
            resolvedPx = 0f;
            return false;
        }
        resolvedPx = float.IsFinite(containingHeight) && containingHeight >= 0f
            ? MathF.Max(0f, HeightOffsetPx + (HeightPercent * containingHeight) * 0.01f)
            : float.NaN;
        return true;
    }

    internal static StylePercentDimensions FromPending(in PendingLengthValues pending, float elementFontSize, float rootFontSize)
    {
        if (!pending.HasAny)
        {
            return default;
        }

        byte flags = 0;
        float wp = 0f, wo = 0f, hp = 0f, ho = 0f;

        if (pending.HasWidth && pending.Width.UsesPercent)
        {
            flags |= FlagWidth;
            wp = pending.Width.PercentValue;
            wo = pending.Width.Unit == CssLengthUnit.Calc
                ? pending.Width.PxValue + pending.Width.EmValue * elementFontSize + pending.Width.RemValue * rootFontSize
                : 0f;
        }

        if (pending.HasHeight && pending.Height.UsesPercent)
        {
            flags |= FlagHeight;
            hp = pending.Height.PercentValue;
            ho = pending.Height.Unit == CssLengthUnit.Calc
                ? pending.Height.PxValue + pending.Height.EmValue * elementFontSize + pending.Height.RemValue * rootFontSize
                : 0f;
        }

        return flags == 0 ? default : new StylePercentDimensions(wp, wo, hp, ho, flags);
    }

    /// <inheritdoc />
    public bool Equals(StylePercentDimensions other)
        => _flags == other._flags
           && WidthPercent.Equals(other.WidthPercent)
           && WidthOffsetPx.Equals(other.WidthOffsetPx)
           && HeightPercent.Equals(other.HeightPercent)
           && HeightOffsetPx.Equals(other.HeightOffsetPx);

    /// <inheritdoc />
    public override bool Equals(object? obj) => obj is StylePercentDimensions other && Equals(other);

    /// <inheritdoc />
    public override int GetHashCode() => HashCode.Combine(_flags, WidthPercent, WidthOffsetPx, HeightPercent, HeightOffsetPx);

    /// <summary>Value equality operator.</summary>
    public static bool operator ==(StylePercentDimensions left, StylePercentDimensions right) => left.Equals(right);

    /// <summary>Value inequality operator.</summary>
    public static bool operator !=(StylePercentDimensions left, StylePercentDimensions right) => !left.Equals(right);
}

/// <summary>
/// Fast per-arena lookup table exposing deferred CSS percentage <c>width</c>/<c>height</c> metadata
/// to layout engines with zero heap allocations per pass.
/// </summary>
public sealed class StylePercentDimensionTable
{
    private readonly ArenaStyleState _state;

    internal StylePercentDimensionTable(ArenaStyleState state) => _state = state;

    /// <summary>Returns the deferred percentage dimensions for <paramref name="node"/>, or default if none.</summary>
    public StylePercentDimensions GetUnchecked(NodeId node) => _state.GetPercentDimensions(node);
}

/// <summary>
/// Tracks which relative length units a node depends on so font-size/root changes trigger precise re-resolution.
/// </summary>
[Flags]
internal enum RelativeLengthDeps : byte
{
    None = 0,
    UsesParentFontSize = 1 << 0,
    UsesEm = 1 << 1,
    UsesRem = 1 << 2,
    UsesPercent = 1 << 3
}

/// <summary>
/// Stack-only pending <see cref="CssLength"/> values accumulated during a single cascade pass and resolved once
/// the node's final <c>font-size</c> is known (zero heap allocation).
/// </summary>
internal struct PendingLengthValues
{
    public bool HasAny;
    public bool HasWidth;
    public bool HasHeight;
    public bool HasGap;
    public bool HasPadding;
    public bool HasMargin;
    public bool HasBorder;
    public bool HasBorderTop;
    public bool HasBorderRight;
    public bool HasBorderBottom;
    public bool HasBorderLeft;
    public bool HasBorderRadius;

    public CssLength Width;
    public CssLength Height;
    public CssLength Gap;
    public CssEdgeInsets Padding;
    public CssEdgeInsets Margin;
    public CssEdgeInsets Border;
    public CssLength BorderTop;
    public CssLength BorderRight;
    public CssLength BorderBottom;
    public CssLength BorderLeft;
    public CssLength BorderRadius;

    public RelativeLengthDeps Deps;

    public static RelativeLengthDeps TrackDeps(CssLength length)
    {
        var deps = RelativeLengthDeps.None;
        if (length.UsesEm) deps |= RelativeLengthDeps.UsesEm;
        if (length.UsesRem) deps |= RelativeLengthDeps.UsesRem;
        if (length.UsesPercent) deps |= RelativeLengthDeps.UsesPercent;
        return deps;
    }

    public static RelativeLengthDeps TrackDeps(CssEdgeInsets insets)
    {
        var deps = RelativeLengthDeps.None;
        if (insets.UsesEm) deps |= RelativeLengthDeps.UsesEm;
        if (insets.UsesRem) deps |= RelativeLengthDeps.UsesRem;
        if (insets.UsesPercent) deps |= RelativeLengthDeps.UsesPercent;
        return deps;
    }

    public readonly void ResolveInto(
        ref ComputedStyle target,
        float containingBlockWidth,
        float containingBlockHeight,
        float parentFontSize,
        float rootFontSize)
    {
        if (!HasAny) return;

        var elementFontSize = target.FontSize;
        var widthCtx = new CssLengthContext(containingBlockWidth, elementFontSize, parentFontSize, rootFontSize);
        var heightCtx = new CssLengthContext(containingBlockHeight, elementFontSize, parentFontSize, rootFontSize);

        if (HasWidth)
        {
            if (Width.TryResolve(in widthCtx, out var px))
            {
                target.HasExplicitWidth = true;
                target.Width = px;
            }
            else
            {
                target.HasExplicitWidth = false;
                target.Width = 0f;
            }
        }

        if (HasHeight)
        {
            if (Height.TryResolve(in heightCtx, out var px))
            {
                target.HasExplicitHeight = true;
                target.Height = px;
            }
            else
            {
                target.HasExplicitHeight = false;
                target.Height = 0f;
            }
        }

        if (HasGap)
        {
            target.Gap = Gap.Resolve(in widthCtx);
        }

        if (HasPadding)
        {
            target.Padding = Padding.ResolveBoxSpacing(in widthCtx);
        }

        if (HasMargin)
        {
            target.Margin = Margin.ResolveBoxSpacing(in widthCtx);
        }

        if (HasBorder)
        {
            target.Border = Border.ResolveBoxSpacing(in widthCtx);
        }

        if (HasBorderTop || HasBorderRight || HasBorderBottom || HasBorderLeft)
        {
            var b = target.Border;
            target.Border = new EdgeInsets(
                Top: HasBorderTop ? BorderTop.Resolve(in widthCtx) : b.Top,
                Right: HasBorderRight ? BorderRight.Resolve(in widthCtx) : b.Right,
                Bottom: HasBorderBottom ? BorderBottom.Resolve(in widthCtx) : b.Bottom,
                Left: HasBorderLeft ? BorderLeft.Resolve(in widthCtx) : b.Left);
        }

        if (HasBorderRadius)
        {
            target.BorderRadius = BorderRadius.Resolve(in widthCtx);
        }
    }
}

/// <summary>
/// Tracks which CSS inherited properties were explicitly specified on a node (by rules or inline overrides).
/// </summary>
[Flags]
internal enum InheritedPropertyFlags : byte
{
    None = 0,
    Color = 1 << 0,
    FontSize = 1 << 1,
    FontWeight = 1 << 2,
    LineHeight = 1 << 3,
    FontFamily = 1 << 4,
    Direction = 1 << 5,
    TextAlign = 1 << 6,
    WhiteSpace = 1 << 7,
    All = Color | FontSize | FontWeight | LineHeight | FontFamily | Direction | TextAlign | WhiteSpace
}

/// <summary>
/// Inheritable CSS typography/color/direction values propagated from parent to descendant nodes.
/// </summary>
internal struct InheritedStyle
{
    public uint TextColorRgba;
    public float FontSize;
    public int FontWeight;
    public float LineHeight;
    public ushort FontFamilyAtom;
    public LayoutDirection Direction;
    public CssTextAlign TextAlign;
    public CssWhiteSpace WhiteSpace;

    public static InheritedStyle Default => new()
    {
        TextColorRgba = NodeVisualStyle.Default.TextColorRgba,
        FontSize = NodeVisualStyle.Default.FontSize,
        FontWeight = ComputedStyle.DefaultFontWeight,
        LineHeight = ComputedStyle.DefaultLineHeight,
        FontFamilyAtom = 0,
        Direction = LayoutDirection.Ltr,
        TextAlign = CssTextAlign.Unset,
        WhiteSpace = CssWhiteSpace.Normal
    };

    public static InheritedStyle FromComputed(in ComputedStyle style) => new()
    {
        TextColorRgba = style.TextColorRgba,
        FontSize = style.FontSize,
        FontWeight = style.FontWeight,
        LineHeight = style.LineHeight,
        FontFamilyAtom = style.FontFamilyAtom,
        Direction = style.Direction,
        TextAlign = style.TextAlign,
        WhiteSpace = style.WhiteSpace
    };
}

/// <summary>
/// Full computed style snapshot resolved from defaults, inherited parent values, cascaded stylesheet rules,
/// and Layer-2 inline overrides.
/// </summary>
public struct ComputedStyle
{
    /// <summary>Default CSS font-weight (normal = 400).</summary>
    public const int DefaultFontWeight = 400;

    /// <summary>Default CSS line-height multiplier (1.5).</summary>
    public const float DefaultLineHeight = 1.5f;

    public bool IsFlexRow;
    public bool HasExplicitWidth;
    public bool HasExplicitHeight;
    public float Width;
    public float Height;
    public float Gap;
    public float FlexGrow;
    public EdgeInsets Padding;
    public EdgeInsets Margin;
    public EdgeInsets Border;
    public byte JustifyContent;
    public byte AlignItems;

    /// <summary>Inherited CSS <c>direction</c> (<see cref="LayoutDirection.Ltr"/> or <see cref="LayoutDirection.Rtl"/>).</summary>
    public LayoutDirection Direction;

    public uint BackgroundRgba;
    public uint BorderColorRgba;
    public uint TextColorRgba;
    public float BorderRadius;
    public float FontSize;

    /// <summary>Inherited CSS font weight (100..900, default 400).</summary>
    public int FontWeight;

    /// <summary>Inherited CSS line-height value (default 1.5).</summary>
    public float LineHeight;

    /// <summary>Inherited CSS <c>font-family</c> atom interned via <see cref="FontFamilyAtomRegistry"/> (<c>0</c> = default/unset).</summary>
    public ushort FontFamilyAtom;

    /// <summary>Resolved inherited CSS <c>font-family</c> string, or <see langword="null"/> when unset.</summary>
    public readonly string? FontFamily => FontFamilyAtomRegistry.Resolve(FontFamilyAtom);

    public float Opacity;
    public float TranslateX;
    public float TranslateY;
    public float ScaleX;
    public float ScaleY;
    public float RotationDeg;
    public uint ThemeHash;

    /// <summary>Multi-layer CSS <c>box-shadow</c> token resolved from stylesheet rules or inline overrides.</summary>
    public BoxShadowToken BoxShadow;

    /// <summary>Optional per-side border color overrides (<c>border-top-color</c> / <c>right</c> / <c>bottom</c> / <c>left</c>).</summary>
    public SideBorderColors SideBorderColors;

    /// <summary>Inherited CSS <c>text-align</c> value.</summary>
    public CssTextAlign TextAlign;

    /// <summary>Inherited CSS <c>white-space</c> value.</summary>
    public CssWhiteSpace WhiteSpace;

    /// <summary>Non-inherited CSS <c>text-overflow</c> value (<c>clip</c> or <c>ellipsis</c>).</summary>
    public CssTextOverflow TextOverflow;

    /// <summary>Optional CSS gradient background expression (<c>linear-gradient(...)</c> / <c>radial-gradient(...)</c>).</summary>
    public string? BackgroundGradientCss;

    /// <summary>Initial CSS default values before any inheritance, stylesheet rule, or inline override is applied.</summary>
    public static ComputedStyle Default => new()
    {
        TextColorRgba = NodeVisualStyle.Default.TextColorRgba,
        FontSize = NodeVisualStyle.Default.FontSize,
        FontWeight = DefaultFontWeight,
        LineHeight = DefaultLineHeight,
        Direction = LayoutDirection.Ltr,
        Opacity = NodeVisualStyle.Default.Opacity,
        ScaleX = 1f,
        ScaleY = 1f
    };

    internal static ComputedStyle FromInherited(in InheritedStyle inherited, uint themeHash) => new()
    {
        TextColorRgba = inherited.TextColorRgba,
        FontSize = inherited.FontSize,
        FontWeight = inherited.FontWeight,
        LineHeight = inherited.LineHeight,
        FontFamilyAtom = inherited.FontFamilyAtom,
        Direction = inherited.Direction,
        TextAlign = inherited.TextAlign,
        WhiteSpace = inherited.WhiteSpace,
        Opacity = NodeVisualStyle.Default.Opacity,
        ScaleX = 1f,
        ScaleY = 1f,
        ThemeHash = themeHash
    };

    internal static ComputedStyle FromArena(NodeArena arena, NodeId node)
    {
        ref var layout = ref arena.GetLayoutSpec(node);
        ref var visual = ref arena.GetVisualStyle(node);
        var transform = StyleResolver.GetCompositorTransform(arena, node);
        return new ComputedStyle
        {
            IsFlexRow = layout.IsFlexRow,
            HasExplicitWidth = layout.HasExplicitWidth,
            HasExplicitHeight = layout.HasExplicitHeight,
            Width = layout.Width,
            Height = layout.Height,
            Gap = layout.Gap,
            FlexGrow = layout.FlexGrow,
            Padding = layout.Padding,
            Margin = layout.Margin,
            Border = layout.Border,
            JustifyContent = layout.JustifyContent,
            AlignItems = layout.AlignItems,
            Direction = layout.Direction,
            BackgroundRgba = visual.BackgroundRgba,
            BorderColorRgba = visual.BorderColorRgba,
            TextColorRgba = visual.TextColorRgba,
            BorderRadius = visual.BorderRadius,
            FontSize = visual.FontSize,
            FontWeight = DefaultFontWeight,
            LineHeight = DefaultLineHeight,
            FontFamilyAtom = visual.FontFamilyAtom,
            Opacity = visual.Opacity,
            TranslateX = visual.TranslateX,
            TranslateY = visual.TranslateY,
            ScaleX = transform.ScaleX,
            ScaleY = transform.ScaleY,
            RotationDeg = transform.RotationDeg,
            ThemeHash = visual.ThemeHash
        };
    }
}

/// <summary>
/// Snapshot of a node's selector-matching inputs captured during its previous style resolution,
/// used for precise combinator invalidation on incremental recalculation without heap allocation.
/// </summary>
internal readonly struct NodeMatchSnapshot(
    bool hasSnapshot,
    ElementStateFlags state,
    ulong classMask,
    ulong packedClasses,
    bool classesExact,
    int classCount,
    ulong classFingerprint,
    ulong attrMask,
    ushort scope)
{
    public bool HasSnapshot { get; } = hasSnapshot;
    public ElementStateFlags State { get; } = state;
    public ulong ClassMask { get; } = classMask;
    public ulong PackedClasses { get; } = packedClasses;
    public bool ClassesExact { get; } = classesExact;
    public int ClassCount { get; } = classCount;
    public ulong ClassFingerprint { get; } = classFingerprint;
    public ulong AttrMask { get; } = attrMask;
    public ushort Scope { get; } = scope;
}

/// <summary>
/// Per-arena SoA side table storing generation-validated computed styles, inheritance tracking,
/// incremental match snapshots, and Layer-2 inline overrides without adding style-layer dependencies into WowUI.Core.
/// </summary>
internal sealed class ArenaStyleState
{
    private static readonly ConditionalWeakTable<NodeArena, ArenaStyleState> Tables = new();

    private byte[] _generations;
    private ComputedStyle[] _computed;
    private bool[] _hasComputed;
    private ComputedStyle[] _ruleComputed;
    private bool[] _hasRuleComputed;
    private InheritedPropertyFlags[] _ruleExplicitInherited;
    private struct SmallDataAttrSlot
    {
        public ushort Key0;
        public string? Value0;
        public Dictionary<ushort, string>? Overflow;

        public readonly bool TryGet(ushort key, out string? value)
        {
            if (Overflow is not null) return Overflow.TryGetValue(key, out value);
            if (Value0 is not null && Key0 == key)
            {
                value = Value0;
                return true;
            }
            value = null;
            return false;
        }

        public bool Set(ushort key, string value)
        {
            if (Overflow is not null)
            {
                if (Overflow.TryGetValue(key, out var existing) && string.Equals(existing, value, StringComparison.Ordinal))
                {
                    return false;
                }
                Overflow[key] = value;
                return true;
            }
            if (Value0 is null)
            {
                Key0 = key;
                Value0 = value;
                return true;
            }
            if (Key0 == key)
            {
                if (string.Equals(Value0, value, StringComparison.Ordinal)) return false;
                Value0 = value;
                return true;
            }
            var map = new Dictionary<ushort, string>(2)
            {
                [Key0] = Value0,
                [key] = value
            };
            Overflow = map;
            Value0 = null;
            Key0 = 0;
            return true;
        }

        public bool Remove(ushort key, out ulong remainingMask)
        {
            if (Overflow is not null)
            {
                if (!Overflow.Remove(key))
                {
                    remainingMask = 0UL;
                    return false;
                }
                ulong mask = 0UL;
                foreach (var k in Overflow.Keys) mask |= 1UL << (k & 63);
                remainingMask = mask;
                return true;
            }
            if (Value0 is not null && Key0 == key)
            {
                Value0 = null;
                Key0 = 0;
                remainingMask = 0UL;
                return true;
            }
            remainingMask = 0UL;
            return false;
        }

        public readonly void Collect(List<KeyValuePair<string, string>> results)
        {
            if (Overflow is not null)
            {
                if (Overflow.Count == 0) return;
                foreach (var kv in Overflow)
                {
                    var name = CssAtomRegistry.GetName(kv.Key);
                    if (!string.IsNullOrEmpty(name))
                    {
                        results.Add(new KeyValuePair<string, string>(name, kv.Value));
                    }
                }
                results.Sort(static (a, b) => StringComparer.Ordinal.Compare(a.Key, b.Key));
                return;
            }
            if (Value0 is not null)
            {
                var name = CssAtomRegistry.GetName(Key0);
                if (!string.IsNullOrEmpty(name))
                {
                    results.Add(new KeyValuePair<string, string>(name, Value0));
                }
            }
        }
    }

    private InheritedPropertyFlags[] _explicitInherited;
    private StyleDeclaration?[] _inlineStyles;
    private SmallDataAttrSlot[] _dataAttrs;
    private ulong[] _attrMasks;
    private ushort[] _scopeIds;
    private bool[] _hasMatchSnapshot;
    private ElementStateFlags[] _lastStates;
    private ulong[] _lastClassMasks;
    private ulong[] _lastPackedClasses;
    private bool[] _lastClassesExact;
    private int[] _lastClassCounts;
    private ulong[] _lastClassFingerprints;
    private ulong[] _lastAttrMasks;
    private ushort[] _lastScopes;
    private ulong[] _dirtyAttrMasks;
    private bool[] _hasDirtyAttr;
    private RelativeLengthDeps[] _relativeDeps;
    private PendingLengthValues[]? _rulePending;
    private StylePercentDimensions[]? _percentDims;
    private StylePercentDimensionTable? _percentDimTable;
    private NodeCompositorTransform[]? _compositorTransforms;
    private bool _hasAnyCompositorTransforms;
    private TransitionSpec[]?[]? _ruleTransitions;
    private Optional<AnimationSpec>[]? _ruleAnimations;
    private TransitionSpec[]?[]? _nodeTransitions;
    private Optional<AnimationSpec>[]? _nodeAnimations;
    private bool _hasAnyMotion;
    private AnimationController? _animationController;
    private bool _suppressAutoTransitions;
    private AnimatableProperty _suppressedTransitionProperties;
    private float _rootFontSize = NodeVisualStyle.Default.FontSize;
    private bool _hasExplicitRootFontSize;
    private uint _rootFontSizeVersion;
    private uint _lastResolvedRootFontSizeVersion;
    private float _viewportWidth;
    private float _viewportHeight;
    private ResolvedStyleSheet[]? _combinedSheetsScratch;
    private readonly Dictionary<ushort, ResolvedStyleSheet> _scopedSheets = new();
    private readonly List<ResolvedStyleSheet> _globalSheets = new();
    private List<ResolvedStyleSheet>? _liveEditedSheets;

    private ArenaStyleState(int initialCapacity)
    {
        var cap = Math.Max(16, initialCapacity);
        _generations = new byte[cap];
        _computed = new ComputedStyle[cap];
        _hasComputed = new bool[cap];
        _ruleComputed = new ComputedStyle[cap];
        _hasRuleComputed = new bool[cap];
        _ruleExplicitInherited = new InheritedPropertyFlags[cap];
        _explicitInherited = new InheritedPropertyFlags[cap];
        _inlineStyles = new StyleDeclaration?[cap];
        _dataAttrs = new SmallDataAttrSlot[cap];
        _attrMasks = new ulong[cap];
        _scopeIds = new ushort[cap];
        _hasMatchSnapshot = new bool[cap];
        _lastStates = new ElementStateFlags[cap];
        _lastClassMasks = new ulong[cap];
        _lastPackedClasses = new ulong[cap];
        _lastClassesExact = new bool[cap];
        _lastClassCounts = new int[cap];
        _lastClassFingerprints = new ulong[cap];
        _lastAttrMasks = new ulong[cap];
        _lastScopes = new ushort[cap];
        _dirtyAttrMasks = new ulong[cap];
        _hasDirtyAttr = new bool[cap];
        _relativeDeps = new RelativeLengthDeps[cap];
    }

    public static ArenaStyleState GetOrCreate(NodeArena arena)
        => Tables.GetValue(arena, static a =>
        {
            var state = new ArenaStyleState(a.Capacity);
            a.NodeDestroyed += state.OnNodeDestroyed;
            return state;
        });

    private void OnNodeDestroyed(NodeId node)
    {
        var idx = node.Index;
        if (idx >= _generations.Length || _generations[idx] != node.Generation)
        {
            return;
        }

        _generations[idx] = 0;
        _computed[idx] = default;
        _hasComputed[idx] = false;
        _ruleComputed[idx] = default;
        _hasRuleComputed[idx] = false;
        _ruleExplicitInherited[idx] = InheritedPropertyFlags.None;
        _explicitInherited[idx] = InheritedPropertyFlags.None;
        _inlineStyles[idx] = null;
        _dataAttrs[idx] = default;
        _attrMasks[idx] = 0UL;
        _scopeIds[idx] = 0;
        _hasMatchSnapshot[idx] = false;
        _dirtyAttrMasks[idx] = 0UL;
        _hasDirtyAttr[idx] = false;
        _relativeDeps[idx] = RelativeLengthDeps.None;
        if (_rulePending is not null && idx < _rulePending.Length) _rulePending[idx] = default;
        if (_percentDims is not null && idx < _percentDims.Length) _percentDims[idx] = default;
        if (_compositorTransforms is not null && idx < _compositorTransforms.Length) _compositorTransforms[idx] = default;
        if (_ruleTransitions is not null && idx < _ruleTransitions.Length) _ruleTransitions[idx] = null;
        if (_ruleAnimations is not null && idx < _ruleAnimations.Length) _ruleAnimations[idx] = Optional<AnimationSpec>.None;
        if (_nodeTransitions is not null && idx < _nodeTransitions.Length) _nodeTransitions[idx] = null;
        if (_nodeAnimations is not null && idx < _nodeAnimations.Length) _nodeAnimations[idx] = Optional<AnimationSpec>.None;
    }

    public static bool TryGet(NodeArena arena, out ArenaStyleState? state)
        => Tables.TryGetValue(arena, out state);

    public int EnsureSlot(NodeArena arena, NodeId node)
    {
        // Validates that node is alive in this arena (throws if destroyed/invalid).
        _ = arena.GetDirty(node);

        var idx = node.Index;
        if (idx >= _generations.Length)
        {
            Grow(Math.Max(arena.Capacity, idx + 1));
        }

        if (_generations[idx] != node.Generation)
        {
            _generations[idx] = node.Generation;
            _computed[idx] = ComputedStyle.Default;
            _hasComputed[idx] = false;
            _ruleComputed[idx] = ComputedStyle.Default;
            _hasRuleComputed[idx] = false;
            _ruleExplicitInherited[idx] = InheritedPropertyFlags.None;
            _explicitInherited[idx] = InheritedPropertyFlags.None;
            _inlineStyles[idx] = null;
            _dataAttrs[idx] = default;
            _attrMasks[idx] = 0UL;
            _scopeIds[idx] = 0;
            _hasMatchSnapshot[idx] = false;
            _lastStates[idx] = ElementStateFlags.None;
            _lastClassMasks[idx] = 0UL;
            _lastPackedClasses[idx] = 0UL;
            _lastClassesExact[idx] = false;
            _lastClassCounts[idx] = 0;
            _lastClassFingerprints[idx] = 0UL;
            _lastAttrMasks[idx] = 0UL;
            _lastScopes[idx] = 0;
            _dirtyAttrMasks[idx] = 0UL;
            _hasDirtyAttr[idx] = false;
            _relativeDeps[idx] = RelativeLengthDeps.None;
            if (_rulePending is not null) _rulePending[idx] = default;
            if (_percentDims is not null) _percentDims[idx] = default;
            if (_compositorTransforms is not null) _compositorTransforms[idx] = NodeCompositorTransform.Identity;
            if (_ruleTransitions is not null) _ruleTransitions[idx] = null;
            if (_ruleAnimations is not null) _ruleAnimations[idx] = Optional<AnimationSpec>.None;
            if (_nodeTransitions is not null) _nodeTransitions[idx] = null;
            if (_nodeAnimations is not null) _nodeAnimations[idx] = Optional<AnimationSpec>.None;
        }

        return idx;
    }

    public bool HasAnyCompositorTransforms => _hasAnyCompositorTransforms;
    public bool HasAnyMotion => _hasAnyMotion;

    public AnimationController? AnimationController
    {
        get => _animationController;
        set => _animationController = value;
    }

    public bool SuppressAutoTransitions
    {
        get => _suppressAutoTransitions;
        set => _suppressAutoTransitions = value;
    }

    public AnimatableProperty SuppressedTransitionProperties
    {
        get => _suppressedTransitionProperties;
        set => _suppressedTransitionProperties = value;
    }

    public uint RootFontSizeVersion => _rootFontSizeVersion;
    public uint LastResolvedRootFontSizeVersion
    {
        get => _lastResolvedRootFontSizeVersion;
        set => _lastResolvedRootFontSizeVersion = value;
    }

    public void SetRulePendingUnchecked(int slot, in PendingLengthValues pending)
    {
        if (!pending.HasAny)
        {
            if (_rulePending is not null) _rulePending[slot] = default;
            return;
        }
        _rulePending ??= new PendingLengthValues[_generations.Length];
        _rulePending[slot] = pending;
    }

    public StylePercentDimensions GetPercentDimensions(NodeId node)
    {
        if (_percentDims is null) return default;
        var idx = node.Index;
        if (idx >= _generations.Length || _generations[idx] != node.Generation) return default;
        return _percentDims[idx];
    }

    public bool SetPercentDimensionsUnchecked(int slot, in StylePercentDimensions dims)
    {
        if (!dims.HasAny)
        {
            if (_percentDims is null) return false;
            var prev = _percentDims[slot];
            if (!prev.HasAny) return false;
            _percentDims[slot] = default;
            return true;
        }

        _percentDims ??= new StylePercentDimensions[_generations.Length];
        var existing = _percentDims[slot];
        if (existing == dims) return false;
        _percentDims[slot] = dims;
        return true;
    }

    public StylePercentDimensionTable? TryGetPercentDimensionTable()
        => _percentDims is null ? null : (_percentDimTable ??= new StylePercentDimensionTable(this));

    public PendingLengthValues GetRulePendingUnchecked(int slot)
        => _rulePending is not null ? _rulePending[slot] : default;

    public bool HasComputedUnchecked(int slot) => _hasComputed[slot];

    public NodeCompositorTransform GetCompositorTransform(NodeId node)
    {
        if (!_hasAnyCompositorTransforms || _compositorTransforms is null)
        {
            return NodeCompositorTransform.Identity;
        }
        var idx = node.Index;
        if (idx >= _generations.Length || _generations[idx] != node.Generation)
        {
            return NodeCompositorTransform.Identity;
        }
        return _compositorTransforms[idx];
    }

    public bool TryGetCompositorTransform(NodeId node, out NodeCompositorTransform transform)
    {
        if (!_hasAnyCompositorTransforms || _compositorTransforms is null)
        {
            transform = NodeCompositorTransform.Identity;
            return false;
        }
        var idx = node.Index;
        if (idx < _generations.Length && _generations[idx] == node.Generation)
        {
            var current = _compositorTransforms[idx];
            if (!current.IsIdentity)
            {
                transform = current;
                return true;
            }
        }
        transform = NodeCompositorTransform.Identity;
        return false;
    }

    public void SetCompositorTransform(NodeArena arena, NodeId node, in NodeCompositorTransform transform)
    {
        var idx = EnsureSlot(arena, node);
        if (transform.IsIdentity)
        {
            if (_compositorTransforms is not null)
            {
                _compositorTransforms[idx] = NodeCompositorTransform.Identity;
            }
            return;
        }

        if (_compositorTransforms is null)
        {
            _compositorTransforms = new NodeCompositorTransform[_generations.Length];
            Array.Fill(_compositorTransforms, NodeCompositorTransform.Identity);
        }

        _compositorTransforms[idx] = transform;
        _hasAnyCompositorTransforms = true;
    }

    public TransitionSpec[]? GetRuleTransitionsUnchecked(int slot)
        => _ruleTransitions is not null ? _ruleTransitions[slot] : null;

    public Optional<AnimationSpec> GetRuleAnimationUnchecked(int slot)
        => _ruleAnimations is not null ? _ruleAnimations[slot] : Optional<AnimationSpec>.None;

    public void SetRuleMotionUnchecked(int slot, TransitionSpec[]? transitions, in Optional<AnimationSpec> animation)
    {
        if (transitions is null)
        {
            if (_ruleTransitions is not null) _ruleTransitions[slot] = null;
        }
        else
        {
            _ruleTransitions ??= new TransitionSpec[]?[_generations.Length];
            _ruleTransitions[slot] = transitions;
            _hasAnyMotion = true;
        }

        if (!animation.HasValue)
        {
            if (_ruleAnimations is not null) _ruleAnimations[slot] = Optional<AnimationSpec>.None;
        }
        else
        {
            _ruleAnimations ??= new Optional<AnimationSpec>[_generations.Length];
            _ruleAnimations[slot] = animation;
            _hasAnyMotion = true;
        }
    }

    public TransitionSpec[]? GetNodeTransitions(NodeId node)
    {
        if (_nodeTransitions is null) return null;
        var idx = node.Index;
        if (idx >= _generations.Length || _generations[idx] != node.Generation) return null;
        return _nodeTransitions[idx];
    }

    public TransitionSpec[]? GetNodeTransitionsUnchecked(int slot)
        => _nodeTransitions is not null ? _nodeTransitions[slot] : null;

    public void SetNodeTransitionsUnchecked(int slot, TransitionSpec[]? transitions)
    {
        if (transitions is null)
        {
            if (_nodeTransitions is not null) _nodeTransitions[slot] = null;
            return;
        }
        _nodeTransitions ??= new TransitionSpec[]?[_generations.Length];
        _nodeTransitions[slot] = transitions;
        _hasAnyMotion = true;
    }

    public Optional<AnimationSpec> GetNodeAnimation(NodeId node)
    {
        if (_nodeAnimations is null) return Optional<AnimationSpec>.None;
        var idx = node.Index;
        if (idx >= _generations.Length || _generations[idx] != node.Generation) return Optional<AnimationSpec>.None;
        return _nodeAnimations[idx];
    }

    public Optional<AnimationSpec> GetNodeAnimationUnchecked(int slot)
        => _nodeAnimations is not null ? _nodeAnimations[slot] : Optional<AnimationSpec>.None;

    public void SetNodeAnimationUnchecked(int slot, in Optional<AnimationSpec> animation)
    {
        if (!animation.HasValue)
        {
            if (_nodeAnimations is not null) _nodeAnimations[slot] = Optional<AnimationSpec>.None;
            return;
        }
        _nodeAnimations ??= new Optional<AnimationSpec>[_generations.Length];
        _nodeAnimations[slot] = animation;
        _hasAnyMotion = true;
    }

    public float RootFontSize => _rootFontSize;

    public void SetRootFontSize(float px)
    {
        if (px <= 0f || float.IsNaN(px) || float.IsInfinity(px))
        {
            throw new ArgumentOutOfRangeException(nameof(px), "Root font size must be a positive finite number.");
        }
        if (_rootFontSize != px)
        {
            _rootFontSize = px;
            _rootFontSizeVersion++;
        }
        _hasExplicitRootFontSize = true;
    }

    public void UpdateImplicitRootFontSize(float px)
    {
        if (!_hasExplicitRootFontSize && px > 0f && !float.IsNaN(px) && !float.IsInfinity(px))
        {
            if (_rootFontSize != px)
            {
                _rootFontSize = px;
                _rootFontSizeVersion++;
            }
        }
    }

    public void SetViewportSize(float width, float height)
    {
        _viewportWidth = MathF.Max(0f, width);
        _viewportHeight = MathF.Max(0f, height);
    }

    public void GetContainingBlockSize(NodeArena arena, NodeId node, out float width, out float height)
    {
        var parent = arena.GetTopology(node).Parent;
        if (!parent.IsNone && arena.IsAlive(parent))
        {
            var parentIdx = parent.Index;
            var hasParentComputed = parentIdx < _generations.Length
                && _generations[parentIdx] == parent.Generation
                && _hasComputed[parentIdx];
            ref var parentBox = ref arena.GetBoxModel(parent);

            if (hasParentComputed && _computed[parentIdx].HasExplicitWidth)
            {
                var p = _computed[parentIdx];
                width = MathF.Max(0f, p.Width - p.Border.Horizontal - p.Padding.Horizontal);
            }
            else if (parentBox.BorderBox.Width > 0f)
            {
                width = parentBox.ContentBox.Width;
            }
            else
            {
                width = _viewportWidth;
            }

            if (hasParentComputed && _computed[parentIdx].HasExplicitHeight)
            {
                var p = _computed[parentIdx];
                height = MathF.Max(0f, p.Height - p.Border.Vertical - p.Padding.Vertical);
            }
            else if (parentBox.BorderBox.Height > 0f)
            {
                height = parentBox.ContentBox.Height;
            }
            else
            {
                height = _viewportHeight;
            }
            return;
        }

        ref var selfBox = ref arena.GetBoxModel(node);
        width = _viewportWidth > 0f ? _viewportWidth : selfBox.BorderBox.Width;
        height = _viewportHeight > 0f ? _viewportHeight : selfBox.BorderBox.Height;
    }

    public RelativeLengthDeps GetRelativeDepsUnchecked(int slot) => _relativeDeps[slot];
    public void SetRelativeDepsUnchecked(int slot, RelativeLengthDeps deps) => _relativeDeps[slot] = deps;

    public NodeMatchSnapshot GetMatchSnapshot(int slot) => new(
        _hasMatchSnapshot[slot],
        _lastStates[slot],
        _lastClassMasks[slot],
        _lastPackedClasses[slot],
        _lastClassesExact[slot],
        _lastClassCounts[slot],
        _lastClassFingerprints[slot],
        _lastAttrMasks[slot],
        _lastScopes[slot]);

    public void GetDirtyAttrState(int slot, out bool hasDirtyAttr, out ulong dirtyAttrMask)
    {
        hasDirtyAttr = _hasDirtyAttr[slot];
        dirtyAttrMask = _dirtyAttrMasks[slot];
    }

    public void RecordMatchSnapshot(
        int slot,
        ElementStateFlags state,
        NodeArena arena,
        NodeId node,
        ulong classMask,
        ulong packedClasses,
        bool classesExact,
        int classCount,
        ulong attrMask,
        ushort scope)
    {
        _hasMatchSnapshot[slot] = true;
        _lastStates[slot] = state;
        _lastClassMasks[slot] = classMask;
        _lastClassesExact[slot] = classesExact;
        _lastPackedClasses[slot] = packedClasses;
        _lastClassCounts[slot] = classCount;
        _lastClassFingerprints[slot] = classesExact ? 0UL : arena.ComputeClassFingerprint(node);
        _lastAttrMasks[slot] = attrMask;
        _lastScopes[slot] = scope;
        _dirtyAttrMasks[slot] = 0UL;
        _hasDirtyAttr[slot] = false;
    }

    public void RecordMatchSnapshot(
        int slot,
        ElementStateFlags state,
        IReadOnlyCollection<ushort> classes,
        ulong classMask,
        ulong packedClasses,
        bool classesExact,
        ulong attrMask,
        ushort scope)
    {
        _hasMatchSnapshot[slot] = true;
        _lastStates[slot] = state;
        _lastClassMasks[slot] = classMask;
        _lastClassesExact[slot] = classesExact;
        _lastPackedClasses[slot] = packedClasses;
        _lastClassCounts[slot] = classes.Count;
        _lastClassFingerprints[slot] = classesExact ? 0UL : ComputeClassFingerprint(classes);
        _lastAttrMasks[slot] = attrMask;
        _lastScopes[slot] = scope;
        _dirtyAttrMasks[slot] = 0UL;
        _hasDirtyAttr[slot] = false;
    }

    public static ulong ComputeClassMaskAndPack(
        IReadOnlyCollection<ushort> classes,
        out ulong packedClasses,
        out bool classesExact)
    {
        var count = classes.Count;
        if (count == 0)
        {
            packedClasses = 0UL;
            classesExact = true;
            return 0UL;
        }

        ulong mask = 0UL;
        if (count <= 4)
        {
            ulong packed = 0UL;
            var shift = 0;
            if (classes is HashSet<ushort> set)
            {
                foreach (var atom in set)
                {
                    mask |= 1UL << (atom & 63);
                    packed |= (ulong)atom << shift;
                    shift += 16;
                }
            }
            else if (classes is ushort[] arr)
            {
                for (var i = 0; i < arr.Length; i++)
                {
                    var atom = arr[i];
                    mask |= 1UL << (atom & 63);
                    packed |= (ulong)atom << shift;
                    shift += 16;
                }
            }
            else
            {
                foreach (var atom in classes)
                {
                    mask |= 1UL << (atom & 63);
                    packed |= (ulong)atom << shift;
                    shift += 16;
                }
            }
            packedClasses = packed;
            classesExact = true;
            return mask;
        }

        packedClasses = 0UL;
        classesExact = false;
        return StyleSelector.ComputeClassBitmask(classes);
    }

    public ReadOnlySpan<ResolvedStyleSheet> GetCombinedSheetsSpan(ResolvedStyleSheet? scopedSheet)
    {
        var globalCount = _globalSheets.Count;
        var total = globalCount + (scopedSheet is not null ? 1 : 0);
        if (_combinedSheetsScratch is null || _combinedSheetsScratch.Length < total)
        {
            _combinedSheetsScratch = new ResolvedStyleSheet[Math.Max(4, total)];
        }
        for (var i = 0; i < globalCount; i++)
        {
            _combinedSheetsScratch[i] = _globalSheets[i];
        }
        if (scopedSheet is not null)
        {
            _combinedSheetsScratch[globalCount] = scopedSheet;
        }
        return _combinedSheetsScratch.AsSpan(0, total);
    }

    public static bool TryPackClassAtoms(IReadOnlyCollection<ushort> classes, out ulong packed)
    {
        var count = classes.Count;
        if (count == 0)
        {
            packed = 0UL;
            return true;
        }
        if (count > 4)
        {
            packed = 0UL;
            return false;
        }

        ulong result = 0UL;
        var shift = 0;
        if (classes is HashSet<ushort> set)
        {
            foreach (var atom in set)
            {
                result |= (ulong)atom << shift;
                shift += 16;
            }
        }
        else if (classes is ushort[] arr)
        {
            for (var i = 0; i < arr.Length; i++)
            {
                result |= (ulong)arr[i] << shift;
                shift += 16;
            }
        }
        else
        {
            foreach (var atom in classes)
            {
                result |= (ulong)atom << shift;
                shift += 16;
            }
        }

        packed = result;
        return true;
    }

    public static bool PackedContainsAtom(ulong packed, ushort atom)
    {
        if (atom == 0) return false;
        return (ushort)(packed & 0xFFFFUL) == atom
            || (ushort)((packed >> 16) & 0xFFFFUL) == atom
            || (ushort)((packed >> 32) & 0xFFFFUL) == atom
            || (ushort)((packed >> 48) & 0xFFFFUL) == atom;
    }

    public static ulong ComputeClassFingerprint(IReadOnlyCollection<ushort> classes)
    {
        ulong sum = 0UL;
        ulong xor = 0UL;
        ulong count = 0UL;

        if (classes is HashSet<ushort> set)
        {
            foreach (var atom in set)
            {
                var h = MixAtom(atom);
                sum += h;
                xor ^= h;
                count++;
            }
        }
        else if (classes is ushort[] arr)
        {
            for (var i = 0; i < arr.Length; i++)
            {
                var h = MixAtom(arr[i]);
                sum += h;
                xor ^= h;
                count++;
            }
        }
        else
        {
            foreach (var atom in classes)
            {
                var h = MixAtom(atom);
                sum += h;
                xor ^= h;
                count++;
            }
        }

        return sum ^ (xor * 0xBF58476D1CE4E5B9UL) ^ (count << 48);
    }

    private static ulong MixAtom(ushort atom)
    {
        var h = (ulong)atom * 0x9E3779B97F4A7C15UL;
        h ^= h >> 30;
        return h;
    }

    public ushort GetNodeScope(NodeId node)
    {
        var idx = node.Index;
        if (idx >= _generations.Length || _generations[idx] != node.Generation)
        {
            return 0;
        }
        return _scopeIds[idx];
    }

    public ushort GetNodeScopeUnchecked(int slot) => _scopeIds[slot];

    public bool SetNodeScope(NodeArena arena, NodeId node, ushort scopeId)
    {
        var idx = EnsureSlot(arena, node);
        if (_scopeIds[idx] == scopeId)
        {
            return false;
        }
        _scopeIds[idx] = scopeId;
        return true;
    }

    public IReadOnlyList<ResolvedStyleSheet> GlobalSheets => _globalSheets;

    public void RegisterScopedSheet(ResolvedStyleSheet sheet)
    {
        if (sheet.ScopeId == 0)
        {
            throw new ArgumentException("Scoped stylesheet must have a non-zero ScopeId. Use AddGlobalStyleSheet for unscoped sheets.", nameof(sheet));
        }
        _scopedSheets[sheet.ScopeId] = sheet;
    }

    public bool UnregisterScopedSheet(ushort scopeId) => _scopedSheets.Remove(scopeId);

    public bool TryGetScopedSheet(ushort scopeId, out ResolvedStyleSheet? sheet)
    {
        if (scopeId == 0)
        {
            sheet = null;
            return false;
        }
        return _scopedSheets.TryGetValue(scopeId, out sheet);
    }

    public void AddGlobalSheet(ResolvedStyleSheet sheet)
    {
        if (sheet.ScopeId != 0)
        {
            throw new ArgumentException("Global stylesheet must have ScopeId == 0. Use RegisterScopedStyleSheet for component-scoped sheets.", nameof(sheet));
        }
        if (!_globalSheets.Contains(sheet))
        {
            _globalSheets.Add(sheet);
        }
    }

    public bool RemoveGlobalSheet(ResolvedStyleSheet sheet) => _globalSheets.Remove(sheet);

    public void ClearGlobalSheets() => _globalSheets.Clear();

    public bool TryGetEditableStyleRule(ushort scopeId, int sheetIndex, int ruleIndex, out StyleRule? rule)
    {
        rule = null;
        if (ruleIndex < 0) return false;

        ResolvedStyleSheet? sheet;
        if (scopeId != 0)
        {
            if (!_scopedSheets.TryGetValue(scopeId, out sheet) || sheet is null)
            {
                return false;
            }
            if ((uint)ruleIndex >= (uint)sheet.SortedRules.Length)
            {
                return false;
            }
            if (!IsLiveEditedSheet(sheet))
            {
                var cloned = sheet.CloneForLiveEditing();
                _scopedSheets[scopeId] = cloned;
                (_liveEditedSheets ??= new List<ResolvedStyleSheet>(2)).Add(cloned);
                sheet = cloned;
            }
            rule = sheet.SortedRules[ruleIndex];
            return true;
        }

        if ((uint)sheetIndex >= (uint)_globalSheets.Count)
        {
            return false;
        }
        sheet = _globalSheets[sheetIndex];
        if ((uint)ruleIndex >= (uint)sheet.SortedRules.Length)
        {
            return false;
        }
        if (!IsLiveEditedSheet(sheet))
        {
            var cloned = sheet.CloneForLiveEditing();
            _globalSheets[sheetIndex] = cloned;
            (_liveEditedSheets ??= new List<ResolvedStyleSheet>(2)).Add(cloned);
            sheet = cloned;
        }
        rule = sheet.SortedRules[ruleIndex];
        return true;
    }

    private bool IsLiveEditedSheet(ResolvedStyleSheet sheet)
    {
        if (_liveEditedSheets is null) return false;
        for (var i = 0; i < _liveEditedSheets.Count; i++)
        {
            if (ReferenceEquals(_liveEditedSheets[i], sheet)) return true;
        }
        return false;
    }

    public bool TryReadStyleRule(ushort scopeId, int sheetIndex, int ruleIndex, out StyleRule? rule)
    {
        rule = null;
        if (ruleIndex < 0) return false;

        if (scopeId != 0)
        {
            if (!_scopedSheets.TryGetValue(scopeId, out var scoped) || scoped is null || (uint)ruleIndex >= (uint)scoped.SortedRules.Length)
            {
                return false;
            }
            rule = scoped.SortedRules[ruleIndex];
            return true;
        }

        if ((uint)sheetIndex >= (uint)_globalSheets.Count)
        {
            return false;
        }
        var global = _globalSheets[sheetIndex];
        if ((uint)ruleIndex >= (uint)global.SortedRules.Length)
        {
            return false;
        }
        rule = global.SortedRules[ruleIndex];
        return true;
    }

    public bool HasAnyCombinatorRules()
    {
        for (var i = 0; i < _globalSheets.Count; i++)
        {
            if (_globalSheets[i].HasCombinatorRules) return true;
        }
        foreach (var sheet in _scopedSheets.Values)
        {
            if (sheet.HasCombinatorRules) return true;
        }
        return false;
    }

    public StyleChangeImpact SyncInheritedFromParent(NodeArena arena, NodeId node, in ComputedStyle parentStyle, InheritedPropertyFlags changedMask)
    {
        if (changedMask == InheritedPropertyFlags.None) return StyleChangeImpact.None;
        _ = ApplyInheritedValuesToNode(arena, node, in parentStyle, changedMask, out var impact);
        return impact;
    }

    public ulong GetAttributeBitmask(NodeId node)
    {
        var idx = node.Index;
        if (idx >= _generations.Length || _generations[idx] != node.Generation)
        {
            return 0UL;
        }
        return _attrMasks[idx];
    }

    public ulong GetAttributeBitmaskUnchecked(int slot) => _attrMasks[slot];

    public bool TryGetDataAttribute(NodeId node, ushort nameAtom, out string? value)
    {
        var idx = node.Index;
        if (idx >= _generations.Length || _generations[idx] != node.Generation)
        {
            value = null;
            return false;
        }
        return _dataAttrs[idx].TryGet(nameAtom, out value);
    }

    public void CollectDataAttributes(NodeId node, List<KeyValuePair<string, string>> results)
    {
        var idx = node.Index;
        if (idx >= _generations.Length || _generations[idx] != node.Generation)
        {
            return;
        }
        _dataAttrs[idx].Collect(results);
    }

    public bool SetDataAttribute(NodeArena arena, NodeId node, ushort nameAtom, string? value)
    {
        var idx = EnsureSlot(arena, node);
        if (value is null)
        {
            return RemoveDataAttributeAtSlot(idx, nameAtom);
        }

        if (!_dataAttrs[idx].Set(nameAtom, value))
        {
            return false;
        }

        var bit = 1UL << (nameAtom & 63);
        _attrMasks[idx] |= bit;
        _dirtyAttrMasks[idx] |= bit;
        _hasDirtyAttr[idx] = true;
        return true;
    }

    public bool RemoveDataAttribute(NodeArena arena, NodeId node, ushort nameAtom)
    {
        var idx = EnsureSlot(arena, node);
        return RemoveDataAttributeAtSlot(idx, nameAtom);
    }

    private bool RemoveDataAttributeAtSlot(int idx, ushort nameAtom)
    {
        if (!_dataAttrs[idx].Remove(nameAtom, out var mask))
        {
            return false;
        }

        _attrMasks[idx] = mask;
        _dirtyAttrMasks[idx] |= 1UL << (nameAtom & 63);
        _hasDirtyAttr[idx] = true;
        return true;
    }

    public ComputedStyle GetComputed(NodeArena arena, NodeId node)
    {
        var idx = EnsureSlot(arena, node);
        return _hasComputed[idx] ? _computed[idx] : ComputedStyle.FromArena(arena, node);
    }

    public bool TryGetComputedBoxShadow(NodeId node, out BoxShadowToken shadow)
    {
        var idx = node.Index;
        if (idx < _generations.Length && _generations[idx] == node.Generation && _hasComputed[idx])
        {
            var token = _computed[idx].BoxShadow;
            if (token.LayerCount > 0)
            {
                shadow = token;
                return true;
            }
        }
        shadow = BoxShadowToken.None;
        return false;
    }

    public bool TryGetSideBorderColors(NodeId node, out SideBorderColors colors)
    {
        var idx = node.Index;
        if (idx < _generations.Length && _generations[idx] == node.Generation && _hasComputed[idx])
        {
            var sc = _computed[idx].SideBorderColors;
            if (sc.HasAnyOverride)
            {
                colors = sc;
                return true;
            }
        }
        colors = default;
        return false;
    }

    public bool TryGetComputedTextStyle(
        NodeId node,
        out CssTextAlign textAlign,
        out CssWhiteSpace whiteSpace,
        out CssTextOverflow textOverflow)
    {
        var idx = node.Index;
        if (idx < _generations.Length && _generations[idx] == node.Generation && _hasComputed[idx])
        {
            ref var c = ref _computed[idx];
            if (c.TextAlign != CssTextAlign.Unset
                || c.WhiteSpace != CssWhiteSpace.Normal
                || c.TextOverflow != CssTextOverflow.Clip)
            {
                textAlign = c.TextAlign;
                whiteSpace = c.WhiteSpace;
                textOverflow = c.TextOverflow;
                return true;
            }
        }
        textAlign = CssTextAlign.Unset;
        whiteSpace = CssWhiteSpace.Normal;
        textOverflow = CssTextOverflow.Clip;
        return false;
    }

    public bool TryGetComputedBackgroundGradient(NodeId node, out string? cssGradient)
    {
        var idx = node.Index;
        if (idx < _generations.Length && _generations[idx] == node.Generation && _hasComputed[idx])
        {
            var grad = _computed[idx].BackgroundGradientCss;
            if (!string.IsNullOrEmpty(grad))
            {
                cssGradient = grad;
                return true;
            }
        }
        cssGradient = null;
        return false;
    }

    public ComputedStyle GetPreviousComputedOrArena(NodeArena arena, NodeId node, int slot)
        => _hasComputed[slot] ? _computed[slot] : ComputedStyle.FromArena(arena, node);

    public InheritedStyle GetInheritedFromParent(NodeArena arena, NodeId node)
    {
        var parent = arena.GetTopology(node).Parent;
        if (parent.IsNone || !arena.IsAlive(parent))
        {
            return InheritedStyle.Default;
        }

        var parentIdx = parent.Index;
        if (parentIdx < _generations.Length && _generations[parentIdx] == parent.Generation && _hasComputed[parentIdx])
        {
            return InheritedStyle.FromComputed(in _computed[parentIdx]);
        }

        ref var parentVisual = ref arena.GetVisualStyle(parent);
        ref var parentLayout = ref arena.GetLayoutSpec(parent);
        return new InheritedStyle
        {
            TextColorRgba = parentVisual.TextColorRgba,
            FontSize = parentVisual.FontSize > 0f ? parentVisual.FontSize : NodeVisualStyle.Default.FontSize,
            FontWeight = ComputedStyle.DefaultFontWeight,
            LineHeight = ComputedStyle.DefaultLineHeight,
            FontFamilyAtom = parentVisual.FontFamilyAtom,
            Direction = parentLayout.Direction
        };
    }

    public void SetRuleAndComputed(
        int slot,
        in ComputedStyle ruleComputed,
        InheritedPropertyFlags ruleExplicit,
        in ComputedStyle finalComputed,
        InheritedPropertyFlags finalExplicit)
    {
        _ruleComputed[slot] = ruleComputed;
        _hasRuleComputed[slot] = true;
        _ruleExplicitInherited[slot] = ruleExplicit;
        _computed[slot] = finalComputed;
        _hasComputed[slot] = true;
        _explicitInherited[slot] = finalExplicit;
    }

    public StyleDeclaration? GetInlineRaw(int slot) => _inlineStyles[slot];

    public StyleDeclaration? CloneInline(NodeArena arena, NodeId node)
    {
        var idx = EnsureSlot(arena, node);
        var existing = _inlineStyles[idx];
        if (existing is null) return null;

        var copy = new StyleDeclaration();
        copy.CopyFrom(existing);
        return copy;
    }

    public ComputedStyle SetInlineAndRecompute(
        NodeArena arena,
        NodeId node,
        StyleDeclaration? inlineStyle,
        out ComputedStyle previous,
        out InheritedPropertyFlags changedInherited,
        out bool percentDimsChanged)
    {
        var idx = EnsureSlot(arena, node);
        previous = GetPreviousComputedOrArena(arena, node, idx);

        if (!_hasRuleComputed[idx])
        {
            var baseStyle = ComputedStyle.FromArena(arena, node);
            _ruleComputed[idx] = baseStyle;
            _hasRuleComputed[idx] = true;
            _ruleExplicitInherited[idx] = InheritedPropertyFlags.None;
        }

        // Always refresh non-explicitly-ruled inherited properties from the parent's current computed style
        // so clearing an inline override reveals any parent changes that occurred while the override was active.
        var ruleExplicit = _ruleExplicitInherited[idx];
        var inherited = GetInheritedFromParent(arena, node);
        if (ruleExplicit != InheritedPropertyFlags.All)
        {
            if ((ruleExplicit & InheritedPropertyFlags.Color) == 0) _ruleComputed[idx].TextColorRgba = inherited.TextColorRgba;
            if ((ruleExplicit & InheritedPropertyFlags.FontSize) == 0) _ruleComputed[idx].FontSize = inherited.FontSize;
            if ((ruleExplicit & InheritedPropertyFlags.FontWeight) == 0) _ruleComputed[idx].FontWeight = inherited.FontWeight;
            if ((ruleExplicit & InheritedPropertyFlags.LineHeight) == 0) _ruleComputed[idx].LineHeight = inherited.LineHeight;
            if ((ruleExplicit & InheritedPropertyFlags.FontFamily) == 0) _ruleComputed[idx].FontFamilyAtom = inherited.FontFamilyAtom;
            if ((ruleExplicit & InheritedPropertyFlags.Direction) == 0) _ruleComputed[idx].Direction = inherited.Direction;
            if ((ruleExplicit & InheritedPropertyFlags.TextAlign) == 0) _ruleComputed[idx].TextAlign = inherited.TextAlign;
            if ((ruleExplicit & InheritedPropertyFlags.WhiteSpace) == 0) _ruleComputed[idx].WhiteSpace = inherited.WhiteSpace;
        }

        if (inlineStyle is null)
        {
            _inlineStyles[idx] = null;
        }
        else
        {
            var slotDecl = _inlineStyles[idx] ??= new StyleDeclaration();
            slotDecl.CopyFrom(inlineStyle);
        }

        var next = _ruleComputed[idx];
        var finalExplicit = _ruleExplicitInherited[idx];
        PendingLengthValues pending = _rulePending is not null ? _rulePending[idx] : default;
        if (_inlineStyles[idx] is { } activeInline)
        {
            activeInline.ApplyTo(ref next, ref finalExplicit, ref pending, inherited.FontSize, _rootFontSize);
        }

        // Update implicit root font-size BEFORE resolving rem lengths on the root element itself.
        if (arena.GetTopology(node).Parent.IsNone)
        {
            UpdateImplicitRootFontSize(next.FontSize);
        }

        if (pending.HasAny)
        {
            GetContainingBlockSize(arena, node, out var cbWidth, out var cbHeight);
            pending.ResolveInto(ref next, cbWidth, cbHeight, inherited.FontSize, _rootFontSize);
        }

        var nextPct = StylePercentDimensions.FromPending(in pending, next.FontSize, _rootFontSize);
        percentDimsChanged = SetPercentDimensionsUnchecked(idx, in nextPct);
        _relativeDeps[idx] = (_relativeDeps[idx] & RelativeLengthDeps.UsesParentFontSize) | pending.Deps;
        _computed[idx] = next;
        _hasComputed[idx] = true;
        _explicitInherited[idx] = finalExplicit;
        changedInherited = DiffInherited(in previous, in next);
        return next;
    }

    public void RecordInlineTransform(NodeArena arena, NodeId node, float translateX, float translateY, float opacity)
    {
        var idx = EnsureSlot(arena, node);
        if (!_hasRuleComputed[idx])
        {
            _ruleComputed[idx] = ComputedStyle.FromArena(arena, node);
            _hasRuleComputed[idx] = true;
            _ruleExplicitInherited[idx] = InheritedPropertyFlags.None;
        }

        var slotDecl = _inlineStyles[idx] ??= new StyleDeclaration();
        slotDecl.TranslateX = translateX;
        slotDecl.TranslateY = translateY;
        slotDecl.Opacity = opacity;

        var next = _hasComputed[idx] ? _computed[idx] : ComputedStyle.FromArena(arena, node);
        next.TranslateX = translateX;
        next.TranslateY = translateY;
        next.Opacity = opacity;
        _computed[idx] = next;
        _hasComputed[idx] = true;
    }

    public void PropagateInheritedToChildren(
        NodeArena arena,
        NodeId parent,
        in ComputedStyle parentStyle,
        InheritedPropertyFlags changedMask)
    {
        if (changedMask == InheritedPropertyFlags.None) return;

        var child = arena.GetTopology(parent).FirstChild;
        while (!child.IsNone)
        {
            if (arena.IsAlive(child))
            {
                PropagateInheritedToSubtree(arena, child, in parentStyle, changedMask);
            }
            child = arena.GetTopology(child).NextSibling;
        }
    }

    public InheritedPropertyFlags ApplyInheritedValuesToNode(
        NodeArena arena,
        NodeId node,
        in ComputedStyle sourceStyle,
        InheritedPropertyFlags incomingMask)
        => ApplyInheritedValuesToNode(arena, node, in sourceStyle, incomingMask, out _);

    public InheritedPropertyFlags ApplyInheritedValuesToNode(
        NodeArena arena,
        NodeId node,
        in ComputedStyle sourceStyle,
        InheritedPropertyFlags incomingMask,
        out StyleChangeImpact impact)
    {
        impact = StyleChangeImpact.None;
        var idx = EnsureSlot(arena, node);
        var relDeps = _relativeDeps[idx];
        var fontSizeIncoming = (incomingMask & InheritedPropertyFlags.FontSize) != 0;
        var hasEmDependency = fontSizeIncoming && (relDeps & (RelativeLengthDeps.UsesParentFontSize | RelativeLengthDeps.UsesEm)) != 0;
        var passMask = incomingMask & ~_explicitInherited[idx];
        if (passMask == InheritedPropertyFlags.None && !hasEmDependency)
        {
            return InheritedPropertyFlags.None;
        }

        var next = _hasComputed[idx] ? _computed[idx] : ComputedStyle.FromArena(arena, node);
        var ruleUpdateMask = _hasRuleComputed[idx] ? (passMask & ~_ruleExplicitInherited[idx]) : InheritedPropertyFlags.None;
        var dirty = DirtyFlags.None;
        ref var visual = ref arena.GetVisualStyle(node);

        if ((passMask & InheritedPropertyFlags.Color) != 0)
        {
            if (next.TextColorRgba != sourceStyle.TextColorRgba || visual.TextColorRgba != sourceStyle.TextColorRgba)
            {
                next.TextColorRgba = sourceStyle.TextColorRgba;
                visual.TextColorRgba = sourceStyle.TextColorRgba;
                dirty |= DirtyFlags.Paint;
                impact |= StyleChangeImpact.PaintOnly;
            }
            if ((ruleUpdateMask & InheritedPropertyFlags.Color) != 0)
            {
                _ruleComputed[idx].TextColorRgba = sourceStyle.TextColorRgba;
            }
        }

        if ((passMask & InheritedPropertyFlags.FontSize) != 0)
        {
            if (next.FontSize != sourceStyle.FontSize || visual.FontSize != sourceStyle.FontSize)
            {
                next.FontSize = sourceStyle.FontSize;
                visual.FontSize = sourceStyle.FontSize;
                dirty |= DirtyFlags.Layout | DirtyFlags.Paint;
                impact |= StyleChangeImpact.LayoutAffecting | StyleChangeImpact.PaintOnly;
            }
            if ((ruleUpdateMask & InheritedPropertyFlags.FontSize) != 0)
            {
                _ruleComputed[idx].FontSize = sourceStyle.FontSize;
            }
        }

        if ((passMask & InheritedPropertyFlags.FontWeight) != 0)
        {
            if (next.FontWeight != sourceStyle.FontWeight)
            {
                next.FontWeight = sourceStyle.FontWeight;
                dirty |= DirtyFlags.Layout | DirtyFlags.Paint;
                impact |= StyleChangeImpact.LayoutAffecting | StyleChangeImpact.PaintOnly;
            }
            if ((ruleUpdateMask & InheritedPropertyFlags.FontWeight) != 0)
            {
                _ruleComputed[idx].FontWeight = sourceStyle.FontWeight;
            }
        }

        if ((passMask & InheritedPropertyFlags.LineHeight) != 0)
        {
            if (next.LineHeight != sourceStyle.LineHeight)
            {
                next.LineHeight = sourceStyle.LineHeight;
                dirty |= DirtyFlags.Layout | DirtyFlags.Paint;
                impact |= StyleChangeImpact.LayoutAffecting | StyleChangeImpact.PaintOnly;
            }
            if ((ruleUpdateMask & InheritedPropertyFlags.LineHeight) != 0)
            {
                _ruleComputed[idx].LineHeight = sourceStyle.LineHeight;
            }
        }

        if ((passMask & InheritedPropertyFlags.FontFamily) != 0)
        {
            if (next.FontFamilyAtom != sourceStyle.FontFamilyAtom || visual.FontFamilyAtom != sourceStyle.FontFamilyAtom)
            {
                next.FontFamilyAtom = sourceStyle.FontFamilyAtom;
                visual.FontFamilyAtom = sourceStyle.FontFamilyAtom;
                dirty |= DirtyFlags.Layout | DirtyFlags.Paint;
                impact |= StyleChangeImpact.LayoutAffecting | StyleChangeImpact.PaintOnly;
            }
            if ((ruleUpdateMask & InheritedPropertyFlags.FontFamily) != 0)
            {
                _ruleComputed[idx].FontFamilyAtom = sourceStyle.FontFamilyAtom;
            }
        }

        if ((passMask & InheritedPropertyFlags.Direction) != 0)
        {
            ref var layout = ref arena.GetLayoutSpec(node);
            if (next.Direction != sourceStyle.Direction || layout.Direction != sourceStyle.Direction)
            {
                next.Direction = sourceStyle.Direction;
                layout.Direction = sourceStyle.Direction;
                dirty |= DirtyFlags.Layout | DirtyFlags.Paint;
                impact |= StyleChangeImpact.LayoutAffecting | StyleChangeImpact.PaintOnly;
            }
            if ((ruleUpdateMask & InheritedPropertyFlags.Direction) != 0)
            {
                _ruleComputed[idx].Direction = sourceStyle.Direction;
            }
        }

        if ((passMask & InheritedPropertyFlags.TextAlign) != 0)
        {
            if (next.TextAlign != sourceStyle.TextAlign)
            {
                next.TextAlign = sourceStyle.TextAlign;
                dirty |= DirtyFlags.Paint;
                impact |= StyleChangeImpact.PaintOnly;
            }
            if ((ruleUpdateMask & InheritedPropertyFlags.TextAlign) != 0)
            {
                _ruleComputed[idx].TextAlign = sourceStyle.TextAlign;
            }
        }

        if ((passMask & InheritedPropertyFlags.WhiteSpace) != 0)
        {
            if (next.WhiteSpace != sourceStyle.WhiteSpace)
            {
                next.WhiteSpace = sourceStyle.WhiteSpace;
                dirty |= DirtyFlags.Layout | DirtyFlags.Paint;
                impact |= StyleChangeImpact.LayoutAffecting | StyleChangeImpact.PaintOnly;
            }
            if ((ruleUpdateMask & InheritedPropertyFlags.WhiteSpace) != 0)
            {
                _ruleComputed[idx].WhiteSpace = sourceStyle.WhiteSpace;
            }
        }

        if (hasEmDependency)
        {
            // Re-resolve pending em-based lengths against the updated font size (and mark Style dirty if font-size itself used em).
            if ((relDeps & RelativeLengthDeps.UsesParentFontSize) != 0)
            {
                dirty |= DirtyFlags.Style | DirtyFlags.Layout | DirtyFlags.Paint;
                impact |= StyleChangeImpact.LayoutAffecting | StyleChangeImpact.PaintOnly;
            }
            var pending = _rulePending is not null ? _rulePending[idx] : default;
            if (_inlineStyles[idx] is { } activeInline)
            {
                var dummyExplicit = _explicitInherited[idx];
                activeInline.ApplyTo(ref next, ref dummyExplicit, ref pending, sourceStyle.FontSize, _rootFontSize);
            }
            if (pending.HasAny)
            {
                GetContainingBlockSize(arena, node, out var cbW, out var cbH);
                var prevSnap = next;
                pending.ResolveInto(ref next, cbW, cbH, sourceStyle.FontSize, _rootFontSize);
                var updatedPct = StylePercentDimensions.FromPending(in pending, next.FontSize, _rootFontSize);
                if (SetPercentDimensionsUnchecked(idx, in updatedPct))
                {
                    dirty |= DirtyFlags.Layout | DirtyFlags.Paint;
                    impact |= StyleChangeImpact.LayoutAffecting | StyleChangeImpact.PaintOnly;
                }
                ref var layout = ref arena.GetLayoutSpec(node);
                ref var box = ref arena.GetBoxModel(node);
                if (prevSnap.HasExplicitWidth != next.HasExplicitWidth || prevSnap.Width != next.Width)
                {
                    layout.HasExplicitWidth = next.HasExplicitWidth;
                    layout.Width = next.Width;
                    dirty |= DirtyFlags.Layout | DirtyFlags.Paint;
                    impact |= StyleChangeImpact.LayoutAffecting | StyleChangeImpact.PaintOnly;
                }
                if (prevSnap.HasExplicitHeight != next.HasExplicitHeight || prevSnap.Height != next.Height)
                {
                    layout.HasExplicitHeight = next.HasExplicitHeight;
                    layout.Height = next.Height;
                    dirty |= DirtyFlags.Layout | DirtyFlags.Paint;
                    impact |= StyleChangeImpact.LayoutAffecting | StyleChangeImpact.PaintOnly;
                }
                if (prevSnap.Gap != next.Gap)
                {
                    layout.Gap = next.Gap;
                    dirty |= DirtyFlags.Layout | DirtyFlags.Paint;
                    impact |= StyleChangeImpact.LayoutAffecting | StyleChangeImpact.PaintOnly;
                }
                if (prevSnap.Padding != next.Padding)
                {
                    layout.Padding = next.Padding;
                    box.Padding = next.Padding;
                    dirty |= DirtyFlags.Layout | DirtyFlags.Paint;
                    impact |= StyleChangeImpact.LayoutAffecting | StyleChangeImpact.PaintOnly;
                }
                if (prevSnap.Margin != next.Margin)
                {
                    layout.Margin = next.Margin;
                    box.Margin = next.Margin;
                    dirty |= DirtyFlags.Layout | DirtyFlags.Paint;
                    impact |= StyleChangeImpact.LayoutAffecting | StyleChangeImpact.PaintOnly;
                }
                if (prevSnap.Border != next.Border)
                {
                    layout.Border = next.Border;
                    box.Border = next.Border;
                    dirty |= DirtyFlags.Layout | DirtyFlags.Paint;
                    impact |= StyleChangeImpact.LayoutAffecting | StyleChangeImpact.PaintOnly;
                }
                if (prevSnap.BorderRadius != next.BorderRadius)
                {
                    visual.BorderRadius = next.BorderRadius;
                    dirty |= DirtyFlags.Paint;
                    impact |= StyleChangeImpact.PaintOnly;
                }
            }
        }

        _computed[idx] = next;
        _hasComputed[idx] = true;

        if (dirty != DirtyFlags.None)
        {
            arena.MarkDirty(node, dirty);
        }

        return passMask;
    }

    private void PropagateInheritedToSubtree(
        NodeArena arena,
        NodeId node,
        in ComputedStyle sourceStyle,
        InheritedPropertyFlags incomingMask)
    {
        var passMask = ApplyInheritedValuesToNode(arena, node, in sourceStyle, incomingMask);
        if (passMask == InheritedPropertyFlags.None)
        {
            return;
        }

        var child = arena.GetTopology(node).FirstChild;
        while (!child.IsNone)
        {
            if (arena.IsAlive(child))
            {
                PropagateInheritedToSubtree(arena, child, in sourceStyle, passMask);
            }
            child = arena.GetTopology(child).NextSibling;
        }
    }

    public static InheritedPropertyFlags DiffInherited(in ComputedStyle previous, in ComputedStyle next)
    {
        var changed = InheritedPropertyFlags.None;
        if (previous.TextColorRgba != next.TextColorRgba) changed |= InheritedPropertyFlags.Color;
        if (previous.FontSize != next.FontSize) changed |= InheritedPropertyFlags.FontSize;
        if (previous.FontWeight != next.FontWeight) changed |= InheritedPropertyFlags.FontWeight;
        if (previous.LineHeight != next.LineHeight) changed |= InheritedPropertyFlags.LineHeight;
        if (previous.FontFamilyAtom != next.FontFamilyAtom) changed |= InheritedPropertyFlags.FontFamily;
        if (previous.Direction != next.Direction) changed |= InheritedPropertyFlags.Direction;
        if (previous.TextAlign != next.TextAlign) changed |= InheritedPropertyFlags.TextAlign;
        if (previous.WhiteSpace != next.WhiteSpace) changed |= InheritedPropertyFlags.WhiteSpace;
        return changed;
    }

    private void Grow(int requiredCapacity)
    {
        var newCap = _generations.Length;
        while (newCap < requiredCapacity)
        {
            newCap *= 2;
        }

        Array.Resize(ref _generations, newCap);
        Array.Resize(ref _computed, newCap);
        Array.Resize(ref _hasComputed, newCap);
        Array.Resize(ref _ruleComputed, newCap);
        Array.Resize(ref _hasRuleComputed, newCap);
        Array.Resize(ref _ruleExplicitInherited, newCap);
        Array.Resize(ref _explicitInherited, newCap);
        Array.Resize(ref _inlineStyles, newCap);
        Array.Resize(ref _dataAttrs, newCap);
        Array.Resize(ref _attrMasks, newCap);
        Array.Resize(ref _scopeIds, newCap);
        Array.Resize(ref _hasMatchSnapshot, newCap);
        Array.Resize(ref _lastStates, newCap);
        Array.Resize(ref _lastClassMasks, newCap);
        Array.Resize(ref _lastPackedClasses, newCap);
        Array.Resize(ref _lastClassesExact, newCap);
        Array.Resize(ref _lastClassCounts, newCap);
        Array.Resize(ref _lastClassFingerprints, newCap);
        Array.Resize(ref _lastAttrMasks, newCap);
        Array.Resize(ref _lastScopes, newCap);
        Array.Resize(ref _dirtyAttrMasks, newCap);
        Array.Resize(ref _hasDirtyAttr, newCap);
        Array.Resize(ref _relativeDeps, newCap);
        if (_rulePending is not null) Array.Resize(ref _rulePending, newCap);
        if (_percentDims is not null) Array.Resize(ref _percentDims, newCap);
        if (_compositorTransforms is not null)
        {
            var oldLen = _compositorTransforms.Length;
            Array.Resize(ref _compositorTransforms, newCap);
            Array.Fill(_compositorTransforms, NodeCompositorTransform.Identity, oldLen, newCap - oldLen);
        }
        if (_ruleTransitions is not null) Array.Resize(ref _ruleTransitions, newCap);
        if (_ruleAnimations is not null) Array.Resize(ref _ruleAnimations, newCap);
        if (_nodeTransitions is not null) Array.Resize(ref _nodeTransitions, newCap);
        if (_nodeAnimations is not null) Array.Resize(ref _nodeAnimations, newCap);
    }
}
