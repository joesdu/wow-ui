using System.Runtime.CompilerServices;
using WowUI.Core;

namespace WowUI.Layout;

/// <summary>CSS <c>flex-direction</c> values defining the flex container main axis and flow direction.</summary>
public enum FlexDirection : byte
{
    /// <summary>Main axis runs top-to-bottom.</summary>
    Column = 0,

    /// <summary>Main axis runs left-to-right.</summary>
    Row = 1,

    /// <summary>Main axis runs bottom-to-top.</summary>
    ColumnReverse = 2,

    /// <summary>Main axis runs right-to-left.</summary>
    RowReverse = 3
}

/// <summary>CSS <c>flex-wrap</c> values controlling whether flex items wrap onto multiple lines.</summary>
public enum FlexWrap : byte
{
    /// <summary>All flex items stay on a single line.</summary>
    NoWrap = 0,

    /// <summary>Flex items wrap onto additional lines along the cross axis.</summary>
    Wrap = 1,

    /// <summary>Flex items wrap onto additional lines in the reverse cross-axis direction.</summary>
    WrapReverse = 2
}

/// <summary>CSS <c>justify-content</c> values (binary-compatible with <see cref="NodeLayoutSpec.JustifyContent"/>).</summary>
public enum JustifyContent : byte
{
    /// <summary>Items pack toward the main-start edge.</summary>
    Start = 0,

    /// <summary>Items are centered along the main axis.</summary>
    Center = 1,

    /// <summary>Items pack toward the main-end edge.</summary>
    End = 2,

    /// <summary>Items distribute evenly with first at main-start and last at main-end.</summary>
    SpaceBetween = 3,

    /// <summary>Items distribute evenly with half-size outer spaces and full spaces between items.</summary>
    SpaceAround = 4,

    /// <summary>Items distribute evenly with equal spacing between items and container edges.</summary>
    SpaceEvenly = 5
}

/// <summary>CSS <c>align-items</c> values (binary-compatible with <see cref="NodeLayoutSpec.AlignItems"/>).</summary>
public enum AlignItems : byte
{
    /// <summary>Auto cross-size items stretch to fill the flex line cross size.</summary>
    Stretch = 0,

    /// <summary>Items align to the cross-start edge of their flex line.</summary>
    Start = 1,

    /// <summary>Items are centered along the cross axis within their flex line.</summary>
    Center = 2,

    /// <summary>Items align to the cross-end edge of their flex line.</summary>
    End = 3
}

/// <summary>CSS <c>align-self</c> values overriding the parent container's <see cref="AlignItems"/>.</summary>
public enum AlignSelf : byte
{
    /// <summary>Inherits the parent flex container's <see cref="AlignItems"/> value.</summary>
    Auto = 0,

    /// <summary>Overrides cross alignment to <see cref="AlignItems.Stretch"/>.</summary>
    Stretch = 1,

    /// <summary>Overrides cross alignment to <see cref="AlignItems.Start"/>.</summary>
    Start = 2,

    /// <summary>Overrides cross alignment to <see cref="AlignItems.Center"/>.</summary>
    Center = 3,

    /// <summary>Overrides cross alignment to <see cref="AlignItems.End"/>.</summary>
    End = 4
}

/// <summary>CSS <c>align-content</c> values controlling multi-line flex line distribution along the cross axis.</summary>
public enum AlignContent : byte
{
    /// <summary>Lines stretch equally to absorb remaining cross-axis free space.</summary>
    Stretch = 0,

    /// <summary>Lines pack toward the cross-start edge.</summary>
    Start = 1,

    /// <summary>Lines are centered along the cross axis.</summary>
    Center = 2,

    /// <summary>Lines pack toward the cross-end edge.</summary>
    End = 3,

    /// <summary>Lines distribute evenly with first at cross-start and last at cross-end.</summary>
    SpaceBetween = 4,

    /// <summary>Lines distribute evenly with half-size outer spaces and full spaces between lines.</summary>
    SpaceAround = 5,

    /// <summary>Lines distribute evenly with equal spacing between lines and container edges.</summary>
    SpaceEvenly = 6
}

/// <summary>Unit discriminant for <see cref="LayoutLength"/>.</summary>
public enum LayoutLengthKind : byte
{
    /// <summary>Automatic/intrinsic sizing (or unset override).</summary>
    Auto = 0,

    /// <summary>Definite length in logical pixels.</summary>
    Pixels = 1,

    /// <summary>Percentage of the containing block dimension (<c>50f</c> means 50%).</summary>
    Percent = 2
}

/// <summary>Zero-boxing CSS layout dimension value supporting <c>auto</c>, logical pixels, and percentages.</summary>
public readonly record struct LayoutLength(LayoutLengthKind Kind, float Value)
{
    /// <summary>Represents CSS <c>auto</c>.</summary>
    public static LayoutLength Auto => new(LayoutLengthKind.Auto, 0f);

    /// <summary>Creates a definite pixel length.</summary>
    public static LayoutLength Px(float pixels) => new(LayoutLengthKind.Pixels, pixels);

    /// <summary>Creates a percentage length where <paramref name="percent"/> = <c>50f</c> means <c>50%</c>.</summary>
    public static LayoutLength Percent(float percent) => new(LayoutLengthKind.Percent, percent);

    /// <summary>True when this length is <c>auto</c>.</summary>
    public bool IsAuto => Kind == LayoutLengthKind.Auto;

    /// <summary>True when this length is a fixed pixel value.</summary>
    public bool IsPixels => Kind == LayoutLengthKind.Pixels;

    /// <summary>True when this length is a percentage.</summary>
    public bool IsPercent => Kind == LayoutLengthKind.Percent;

    /// <summary>
    /// Attempts to resolve this length against a containing-block dimension.
    /// Returns <see langword="false"/> for <c>auto</c> or percentages against an indefinite (<see cref="float.NaN"/> / infinite) basis.
    /// </summary>
    public bool TryResolve(float containingSize, out float resolved)
    {
        switch (Kind)
        {
            case LayoutLengthKind.Pixels:
                resolved = Value;
                return true;
            case LayoutLengthKind.Percent:
                if (float.IsFinite(containingSize))
                {
                    resolved = containingSize * (Value * 0.01f);
                    return true;
                }
                resolved = 0f;
                return false;
            default:
                resolved = 0f;
                return false;
        }
    }
}

/// <summary>Bitmask indicating which physical margin edges are set to CSS <c>margin: auto</c>.</summary>
[Flags]
public enum AutoMarginEdges : byte
{
    /// <summary>No auto margins.</summary>
    None = 0,

    /// <summary><c>margin-top: auto</c>.</summary>
    Top = 1 << 0,

    /// <summary><c>margin-right: auto</c>.</summary>
    Right = 1 << 1,

    /// <summary><c>margin-bottom: auto</c>.</summary>
    Bottom = 1 << 2,

    /// <summary><c>margin-left: auto</c>.</summary>
    Left = 1 << 3,

    /// <summary><c>margin-left: auto; margin-right: auto</c>.</summary>
    Horizontal = Left | Right,

    /// <summary><c>margin-top: auto; margin-bottom: auto</c>.</summary>
    Vertical = Top | Bottom,

    /// <summary><c>margin: auto</c> on all four edges.</summary>
    All = Top | Right | Bottom | Left
}

/// <summary>CSS <c>position</c> scheme controlling flow participation and containing block selection.</summary>
public enum PositionType : byte
{
    /// <summary>Normal in-flow Flexbox layout (default).</summary>
    Static = 0,

    /// <summary>In-flow Flexbox layout followed by a visual <c>top/right/bottom/left</c> offset; establishes an absolute containing block.</summary>
    Relative = 1,

    /// <summary>Removed from flex flow and positioned against the padding box of the nearest positioned ancestor (or viewport).</summary>
    Absolute = 2,

    /// <summary>Removed from flex flow and positioned directly against the viewport.</summary>
    Fixed = 3
}

/// <summary>
/// Extended CSS Flexbox &amp; positioning properties stored per node in <see cref="LayoutStyleTable"/>.
/// All fields default to zero-initialized CSS defaults so <c>default(ExtendedLayoutStyle)</c> is valid
/// and preserves 100% backward compatibility with <see cref="NodeArena.GetLayoutSpec"/>.
/// </summary>
public struct ExtendedLayoutStyle
{
    /// <summary>Whether <see cref="FlexDirection"/> overrides <see cref="NodeLayoutSpec.IsFlexRow"/>.</summary>
    public bool HasFlexDirection;

    /// <summary>Explicit CSS <c>flex-direction</c> when <see cref="HasFlexDirection"/> is true.</summary>
    public FlexDirection FlexDirection;

    /// <summary>CSS <c>flex-wrap</c> mode (default <see cref="FlexWrap.NoWrap"/>).</summary>
    public FlexWrap FlexWrap;

    /// <summary>Whether <see cref="JustifyContent"/> overrides <see cref="NodeLayoutSpec.JustifyContent"/>.</summary>
    public bool HasJustifyContent;

    /// <summary>Explicit CSS <c>justify-content</c> when <see cref="HasJustifyContent"/> is true.</summary>
    public JustifyContent JustifyContent;

    /// <summary>Whether <see cref="AlignItems"/> overrides <see cref="NodeLayoutSpec.AlignItems"/>.</summary>
    public bool HasAlignItems;

    /// <summary>Explicit CSS <c>align-items</c> when <see cref="HasAlignItems"/> is true.</summary>
    public AlignItems AlignItems;

    /// <summary>CSS <c>align-self</c> override (default <see cref="AlignSelf.Auto"/>).</summary>
    public AlignSelf AlignSelf;

    /// <summary>CSS <c>align-content</c> for multi-line flex containers (default <see cref="AlignContent.Stretch"/>).</summary>
    public AlignContent AlignContent;

    /// <summary>CSS <c>order</c> visual ordering key (default 0).</summary>
    public int Order;

    /// <summary>Extended width (supports px and %; when <c>Auto</c>, falls back to <see cref="NodeLayoutSpec"/>).</summary>
    public LayoutLength Width;

    /// <summary>Extended height (supports px and %; when <c>Auto</c>, falls back to <see cref="NodeLayoutSpec"/>).</summary>
    public LayoutLength Height;

    /// <summary>Extended <c>min-width</c> (supports px and %; when <c>Auto</c>, falls back to <see cref="NodeLayoutSpec.MinWidth"/>).</summary>
    public LayoutLength MinWidth;

    /// <summary>CSS <c>max-width</c> (supports px and %; <c>Auto</c> means unbounded).</summary>
    public LayoutLength MaxWidth;

    /// <summary>Extended <c>min-height</c> (supports px and %; when <c>Auto</c>, falls back to <see cref="NodeLayoutSpec.MinHeight"/>).</summary>
    public LayoutLength MinHeight;

    /// <summary>CSS <c>max-height</c> (supports px and %; <c>Auto</c> means unbounded).</summary>
    public LayoutLength MaxHeight;

    /// <summary>CSS <c>flex-basis</c> (supports px, %, or <c>Auto</c>).</summary>
    public LayoutLength FlexBasis;

    /// <summary>Whether <see cref="FlexShrink"/> overrides <see cref="NodeLayoutSpec.FlexShrink"/>.</summary>
    public bool HasFlexShrink;

    /// <summary>Explicit CSS <c>flex-shrink</c> when <see cref="HasFlexShrink"/> is true.</summary>
    public float FlexShrink;

    /// <summary>Whether <see cref="RowGap"/> overrides <see cref="NodeLayoutSpec.Gap"/> for vertical gaps.</summary>
    public bool HasRowGap;

    /// <summary>Explicit CSS <c>row-gap</c> in logical pixels.</summary>
    public float RowGap;

    /// <summary>Whether <see cref="ColumnGap"/> overrides <see cref="NodeLayoutSpec.Gap"/> for horizontal gaps.</summary>
    public bool HasColumnGap;

    /// <summary>Explicit CSS <c>column-gap</c> in logical pixels.</summary>
    public float ColumnGap;

    /// <summary>Physical edges configured as <c>margin: auto</c>.</summary>
    public AutoMarginEdges AutoMargins;

    /// <summary>CSS <c>position</c> scheme (default <see cref="PositionType.Static"/>).</summary>
    public PositionType Position;

    /// <summary>CSS <c>top</c> inset offset (px, %, or <c>Auto</c>).</summary>
    public LayoutLength InsetTop;

    /// <summary>CSS <c>right</c> inset offset (px, %, or <c>Auto</c>).</summary>
    public LayoutLength InsetRight;

    /// <summary>CSS <c>bottom</c> inset offset (px, %, or <c>Auto</c>).</summary>
    public LayoutLength InsetBottom;

    /// <summary>CSS <c>left</c> inset offset (px, %, or <c>Auto</c>).</summary>
    public LayoutLength InsetLeft;

    /// <summary>
    /// True when an explicit integer <see cref="ZIndex"/> is specified (establishes a CSS stacking context
    /// on positioned elements and flex items); false corresponds to CSS <c>z-index: auto</c>.
    /// </summary>
    public bool HasZIndex;

    /// <summary>Explicit CSS <c>z-index</c> stacking level when <see cref="HasZIndex"/> is true.</summary>
    public int ZIndex;

    /// <summary>Sets all four CSS <c>inset</c> edges to <paramref name="all"/>.</summary>
    public void SetInset(LayoutLength all)
    {
        InsetTop = all;
        InsetRight = all;
        InsetBottom = all;
        InsetLeft = all;
    }

    /// <summary>Sets CSS <c>inset</c> with vertical (<c>top/bottom</c>) and horizontal (<c>left/right</c>) values.</summary>
    public void SetInset(LayoutLength vertical, LayoutLength horizontal)
    {
        InsetTop = vertical;
        InsetBottom = vertical;
        InsetLeft = horizontal;
        InsetRight = horizontal;
    }

    /// <summary>Sets all four CSS <c>inset</c> edges individually.</summary>
    public void SetInset(LayoutLength top, LayoutLength right, LayoutLength bottom, LayoutLength left)
    {
        InsetTop = top;
        InsetRight = right;
        InsetBottom = bottom;
        InsetLeft = left;
    }

    /// <summary>Sets an explicit CSS <c>z-index</c> value and marks <see cref="HasZIndex"/> true.</summary>
    public void SetZIndex(int zIndex)
    {
        HasZIndex = true;
        ZIndex = zIndex;
    }

    /// <summary>Default CSS initial values.</summary>
    public static ExtendedLayoutStyle Default => default;
}

/// <summary>
/// Per-arena SoA side table storing generation-validated <see cref="ExtendedLayoutStyle"/> entries.
/// Keeps <c>WowUI.Core</c> collision-free while giving <see cref="FlexLayoutEngine"/> O(1),
/// zero-allocation access to extended CSS Flexbox properties.
/// </summary>
public sealed class LayoutStyleTable
{
    private static readonly ConditionalWeakTable<NodeArena, LayoutStyleTable> Tables = new();

    private byte[] _generations;
    private bool[] _hasStyle;
    private ExtendedLayoutStyle[] _styles;

    private LayoutStyleTable(int initialCapacity)
    {
        var cap = Math.Max(16, initialCapacity);
        _generations = new byte[cap];
        _hasStyle = new bool[cap];
        _styles = new ExtendedLayoutStyle[cap];
    }

    /// <summary>Returns the <see cref="LayoutStyleTable"/> associated with <paramref name="arena"/>, creating one if needed.</summary>
    public static LayoutStyleTable For(NodeArena arena)
    {
        ArgumentNullException.ThrowIfNull(arena);
        return Tables.GetValue(arena, static a => new LayoutStyleTable(a.Capacity));
    }

    /// <summary>Attempts to retrieve an existing <see cref="LayoutStyleTable"/> for <paramref name="arena"/> without allocating one.</summary>
    public static bool TryGetTable(NodeArena arena, out LayoutStyleTable? table)
    {
        ArgumentNullException.ThrowIfNull(arena);
        return Tables.TryGetValue(arena, out table);
    }

    /// <summary>Convenience shorthand for <see cref="GetMut"/> that marks <paramref name="node"/> layout-dirty.</summary>
    public static ref ExtendedLayoutStyle Edit(NodeArena arena, NodeId node)
        => ref For(arena).GetMut(arena, node);

    /// <summary>Convenience shorthand for <see cref="Set"/> that replaces extended layout properties and marks <paramref name="node"/> layout-dirty.</summary>
    public static void SetStyle(NodeArena arena, NodeId node, in ExtendedLayoutStyle style)
        => For(arena).Set(arena, node, in style);

    /// <summary>Convenience shorthand returning the node's current <see cref="ExtendedLayoutStyle"/> (or defaults if unset).</summary>
    public static ExtendedLayoutStyle GetStyle(NodeArena arena, NodeId node)
    {
        ArgumentNullException.ThrowIfNull(arena);
        _ = arena.GetDirty(node);
        return Tables.TryGetValue(arena, out var table) ? table.GetUnchecked(node) : default;
    }

    /// <summary>Gets a mutable reference to <paramref name="node"/>'s extended layout style and marks it <see cref="DirtyFlags.Layout"/>.</summary>
    public ref ExtendedLayoutStyle GetMut(NodeArena arena, NodeId node)
    {
        ArgumentNullException.ThrowIfNull(arena);
        var idx = EnsureSlot(arena, node);
        _hasStyle[idx] = true;
        arena.MarkDirty(node, DirtyFlags.Layout);
        return ref _styles[idx];
    }

    /// <summary>Sets <paramref name="node"/>'s extended layout style and marks it <see cref="DirtyFlags.Layout"/>.</summary>
    public void Set(NodeArena arena, NodeId node, in ExtendedLayoutStyle style)
    {
        ArgumentNullException.ThrowIfNull(arena);
        var idx = EnsureSlot(arena, node);
        _hasStyle[idx] = true;
        _styles[idx] = style;
        arena.MarkDirty(node, DirtyFlags.Layout);
    }

    /// <summary>Returns <paramref name="node"/>'s generation-validated extended style, or defaults if unset.</summary>
    public ExtendedLayoutStyle Get(NodeArena arena, NodeId node)
    {
        ArgumentNullException.ThrowIfNull(arena);
        _ = arena.GetDirty(node);
        return GetUnchecked(node);
    }

    /// <summary>True when <paramref name="node"/> currently has a generation-valid extended layout style entry.</summary>
    public bool HasStyle(NodeArena arena, NodeId node)
    {
        ArgumentNullException.ThrowIfNull(arena);
        _ = arena.GetDirty(node);
        var idx = node.Index;
        return (uint)idx < (uint)_generations.Length
            && _generations[idx] == node.Generation
            && _hasStyle[idx];
    }

    /// <summary>Clears <paramref name="node"/>'s extended style back to defaults and marks it <see cref="DirtyFlags.Layout"/>.</summary>
    public void Clear(NodeArena arena, NodeId node)
    {
        ArgumentNullException.ThrowIfNull(arena);
        _ = arena.GetDirty(node);
        var idx = node.Index;
        if ((uint)idx < (uint)_generations.Length && _generations[idx] == node.Generation && _hasStyle[idx])
        {
            _hasStyle[idx] = false;
            _styles[idx] = default;
            arena.MarkDirty(node, DirtyFlags.Layout);
        }
    }

    internal ExtendedLayoutStyle GetUnchecked(NodeId node)
    {
        var idx = node.Index;
        if ((uint)idx < (uint)_generations.Length
            && _generations[idx] == node.Generation
            && _hasStyle[idx])
        {
            return _styles[idx];
        }
        return default;
    }

    private int EnsureSlot(NodeArena arena, NodeId node)
    {
        // Validates that node is alive in this arena (throws if destroyed/dangling).
        _ = arena.GetDirty(node);

        var idx = node.Index;
        if (idx >= _generations.Length)
        {
            Grow(Math.Max(arena.Capacity, idx + 1));
        }

        if (_generations[idx] != node.Generation)
        {
            _generations[idx] = node.Generation;
            _hasStyle[idx] = false;
            _styles[idx] = default;
        }

        return idx;
    }

    private void Grow(int requiredCapacity)
    {
        var newCap = _generations.Length;
        while (newCap < requiredCapacity)
        {
            newCap *= 2;
        }

        Array.Resize(ref _generations, newCap);
        Array.Resize(ref _hasStyle, newCap);
        Array.Resize(ref _styles, newCap);
    }
}
