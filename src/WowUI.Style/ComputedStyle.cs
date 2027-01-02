using System.Buffers;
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
            ? MathF.Max(0f, WidthOffsetPx + ((WidthPercent * containingWidth) * 0.01f))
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
            ? MathF.Max(0f, HeightOffsetPx + ((HeightPercent * containingHeight) * 0.01f))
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
                ? pending.Width.PxValue + (pending.Width.EmValue * elementFontSize) + (pending.Width.RemValue * rootFontSize)
                : 0f;
        }

        if (pending.HasHeight && pending.Height.UsesPercent)
        {
            flags |= FlagHeight;
            hp = pending.Height.PercentValue;
            ho = pending.Height.Unit == CssLengthUnit.Calc
                ? pending.Height.PxValue + (pending.Height.EmValue * elementFontSize) + (pending.Height.RemValue * rootFontSize)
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
    UsesPercent = 1 << 3,
    UsesViewport = 1 << 4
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
    public bool HasPaddingTop;
    public bool HasPaddingRight;
    public bool HasPaddingBottom;
    public bool HasPaddingLeft;
    public bool HasMargin;
    public bool HasMarginTop;
    public bool HasMarginRight;
    public bool HasMarginBottom;
    public bool HasMarginLeft;
    public bool HasBorder;
    public bool HasBorderTop;
    public bool HasBorderRight;
    public bool HasBorderBottom;
    public bool HasBorderLeft;
    public bool HasBorderRadius;
    public bool HasLetterSpacing;
    public bool HasOutlineOffset;

    public CssLength Width;
    public CssLength Height;
    public CssLength Gap;
    public CssEdgeInsets Padding;
    public CssLength PaddingTop;
    public CssLength PaddingRight;
    public CssLength PaddingBottom;
    public CssLength PaddingLeft;
    public CssEdgeInsets Margin;
    public CssLength MarginTop;
    public CssLength MarginRight;
    public CssLength MarginBottom;
    public CssLength MarginLeft;
    public CssEdgeInsets Border;
    public CssLength BorderTop;
    public CssLength BorderRight;
    public CssLength BorderBottom;
    public CssLength BorderLeft;
    public CssLength BorderRadius;
    public CssLength LetterSpacing;
    public CssLength OutlineOffset;

    public RelativeLengthDeps Deps;

    public static RelativeLengthDeps TrackDeps(CssLength length)
    {
        var deps = RelativeLengthDeps.None;
        if (length.UsesEm) deps |= RelativeLengthDeps.UsesEm;
        if (length.UsesRem) deps |= RelativeLengthDeps.UsesRem;
        if (length.UsesPercent) deps |= RelativeLengthDeps.UsesPercent;
        if (length.UsesViewport) deps |= RelativeLengthDeps.UsesViewport;
        return deps;
    }

    public static RelativeLengthDeps TrackDeps(CssEdgeInsets insets)
    {
        var deps = RelativeLengthDeps.None;
        if (insets.UsesEm) deps |= RelativeLengthDeps.UsesEm;
        if (insets.UsesRem) deps |= RelativeLengthDeps.UsesRem;
        if (insets.UsesPercent) deps |= RelativeLengthDeps.UsesPercent;
        if (insets.UsesViewport) deps |= RelativeLengthDeps.UsesViewport;
        return deps;
    }

    public readonly void ResolveInto(
        ref ComputedStyle target,
        float containingBlockWidth,
        float containingBlockHeight,
        float parentFontSize,
        float rootFontSize,
        float viewportWidth = 0f,
        float viewportHeight = 0f)
    {
        if (!HasAny) return;

        var elementFontSize = target.FontSize;
        var widthCtx = new CssLengthContext(containingBlockWidth, elementFontSize, parentFontSize, rootFontSize, viewportWidth, viewportHeight);
        var heightCtx = new CssLengthContext(containingBlockHeight, elementFontSize, parentFontSize, rootFontSize, viewportWidth, viewportHeight);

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

        if (HasPaddingTop || HasPaddingRight || HasPaddingBottom || HasPaddingLeft)
        {
            var p = target.Padding;
            target.Padding = new EdgeInsets(
                Top: HasPaddingTop ? PaddingTop.Resolve(in widthCtx) : p.Top,
                Right: HasPaddingRight ? PaddingRight.Resolve(in widthCtx) : p.Right,
                Bottom: HasPaddingBottom ? PaddingBottom.Resolve(in widthCtx) : p.Bottom,
                Left: HasPaddingLeft ? PaddingLeft.Resolve(in widthCtx) : p.Left);
        }

        if (HasMargin)
        {
            target.Margin = Margin.ResolveBoxSpacing(in widthCtx);
        }

        if (HasMarginTop || HasMarginRight || HasMarginBottom || HasMarginLeft)
        {
            var m = target.Margin;
            target.Margin = new EdgeInsets(
                Top: HasMarginTop ? MarginTop.Resolve(in widthCtx) : m.Top,
                Right: HasMarginRight ? MarginRight.Resolve(in widthCtx) : m.Right,
                Bottom: HasMarginBottom ? MarginBottom.Resolve(in widthCtx) : m.Bottom,
                Left: HasMarginLeft ? MarginLeft.Resolve(in widthCtx) : m.Left);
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

        if (HasLetterSpacing)
        {
            target.LetterSpacing = LetterSpacing.Resolve(in widthCtx);
        }

        if (HasOutlineOffset)
        {
            target.Outline = target.Outline with { Offset = OutlineOffset.Resolve(in widthCtx) };
        }
    }
}

/// <summary>
/// Tracks which CSS inherited properties were explicitly specified on a node (by rules or inline overrides).
/// </summary>
[Flags]
internal enum InheritedPropertyFlags : ushort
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
    FontStyle = 1 << 8,
    TextTransform = 1 << 9,
    LetterSpacing = 1 << 10,
    WordBreak = 1 << 11,
    OverflowWrap = 1 << 12,
    Visibility = 1 << 13,
    PointerEvents = 1 << 14,
    Cursor = 1 << 15,
    All = Color | FontSize | FontWeight | LineHeight | FontFamily | Direction | TextAlign | WhiteSpace
        | FontStyle | TextTransform | LetterSpacing | WordBreak | OverflowWrap | Visibility | PointerEvents | Cursor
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
    public CssFontStyle FontStyle;
    public CssTextTransform TextTransform;
    public float LetterSpacing;
    public CssWordBreak WordBreak;
    public CssOverflowWrap OverflowWrap;
    public CssVisibility Visibility;
    public CssPointerEvents PointerEvents;
    public CssCursor Cursor;

    public static InheritedStyle Default => new()
    {
        TextColorRgba = NodeVisualStyle.Default.TextColorRgba,
        FontSize = NodeVisualStyle.Default.FontSize,
        FontWeight = ComputedStyle.DefaultFontWeight,
        LineHeight = ComputedStyle.DefaultLineHeight,
        FontFamilyAtom = 0,
        Direction = LayoutDirection.Ltr,
        TextAlign = CssTextAlign.Unset,
        WhiteSpace = CssWhiteSpace.Normal,
        FontStyle = CssFontStyle.Normal,
        TextTransform = CssTextTransform.None,
        LetterSpacing = 0f,
        WordBreak = CssWordBreak.Normal,
        OverflowWrap = CssOverflowWrap.Normal,
        Visibility = CssVisibility.Visible,
        PointerEvents = CssPointerEvents.Auto,
        Cursor = CssCursor.Auto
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
        WhiteSpace = style.WhiteSpace,
        FontStyle = style.FontStyle,
        TextTransform = style.TextTransform,
        LetterSpacing = style.LetterSpacing,
        WordBreak = style.WordBreak,
        OverflowWrap = style.OverflowWrap,
        Visibility = style.Visibility,
        PointerEvents = style.PointerEvents,
        Cursor = style.Cursor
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
    public float SkewXDeg;
    public float SkewYDeg;
    public float OriginXRatio;
    public float OriginYRatio;
    public uint ThemeHash;

    /// <summary>Multi-layer CSS <c>box-shadow</c> token resolved from stylesheet rules or inline overrides.</summary>
    public BoxShadowToken BoxShadow;

    /// <summary>Optional per-side border color overrides (<c>border-top-color</c> / <c>right</c> / <c>bottom</c> / <c>left</c>).</summary>
    public SideBorderColors SideBorderColors;

    /// <summary>Unified CSS <c>border-style</c> (<see cref="CssBorderStyle.Solid"/> by default).</summary>
    public CssBorderStyle BorderStyle;

    /// <summary>Optional per-side border style overrides (<c>border-top-style</c> / <c>right</c> / <c>bottom</c> / <c>left</c>).</summary>
    public SideBorderStyles SideBorderStyles;

    /// <summary>
    /// Internal bitmask tracking which color slots requested CSS <c>currentColor</c> during cascade:
    /// bit 0 = background, bit 1 = border-color, bits 2..5 = border-top/right/bottom/left-color.
    /// </summary>
    internal byte CurrentColorMask;

    /// <summary>Inherited CSS <c>text-align</c> value.</summary>
    public CssTextAlign TextAlign;

    /// <summary>Inherited CSS <c>white-space</c> value.</summary>
    public CssWhiteSpace WhiteSpace;

    /// <summary>Non-inherited CSS <c>text-overflow</c> value (<c>clip</c> or <c>ellipsis</c>).</summary>
    public CssTextOverflow TextOverflow;

    /// <summary>Optional CSS gradient background expression (<c>linear-gradient(...)</c> / <c>radial-gradient(...)</c>).</summary>
    public string? BackgroundGradientCss;

    /// <summary>Inherited CSS <c>font-style</c> (<c>normal</c> or <c>italic</c>).</summary>
    public CssFontStyle FontStyle;

    /// <summary>CSS <c>text-decoration-line</c> bitmask (<c>underline</c>/<c>overline</c>/<c>line-through</c>).</summary>
    public CssTextDecorationLine TextDecorationLine;

    /// <summary>Optional explicit CSS <c>text-decoration-color</c> (0 = use text color).</summary>
    public uint TextDecorationColorRgba;

    /// <summary>Inherited CSS <c>text-transform</c> mode.</summary>
    public CssTextTransform TextTransform;

    /// <summary>Inherited CSS <c>letter-spacing</c> in logical pixels (0 = normal).</summary>
    public float LetterSpacing;

    /// <summary>Inherited CSS <c>word-break</c> mode.</summary>
    public CssWordBreak WordBreak;

    /// <summary>Inherited CSS <c>overflow-wrap</c> mode.</summary>
    public CssOverflowWrap OverflowWrap;

    /// <summary>Optional CSS <c>text-shadow</c> token.</summary>
    public TextShadowToken TextShadow;

    /// <summary>Inherited CSS <c>visibility</c> (<c>visible</c> or <c>hidden</c>).</summary>
    public CssVisibility Visibility;

    /// <summary>Inherited CSS <c>pointer-events</c> (<c>auto</c> or <c>none</c>).</summary>
    public CssPointerEvents PointerEvents;

    /// <summary>Inherited CSS <c>cursor</c> hint.</summary>
    public CssCursor Cursor;

    /// <summary>Non-layout CSS <c>outline</c> stroke drawn outside <c>BorderBox</c>.</summary>
    public OutlineStyleToken Outline;

    /// <summary>Optional per-corner <c>border-radius</c> overrides.</summary>
    public CornerRadii CornerRadii;

    /// <summary>Non-inherited CSS <c>backdrop-filter: blur(&lt;px&gt;)</c> radius in logical pixels (<c>0</c> = <c>none</c>).</summary>
    public float BackdropBlurRadius;

    /// <summary>Optional exact composed 2×2 linear transform matrix when non-commutative transform functions are combined.</summary>
    public bool HasTransformMatrix;
    public float TransformM11;
    public float TransformM12;
    public float TransformM21;
    public float TransformM22;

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
        ScaleY = 1f,
        OriginXRatio = 0.5f,
        OriginYRatio = 0.5f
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
        FontStyle = inherited.FontStyle,
        TextTransform = inherited.TextTransform,
        LetterSpacing = inherited.LetterSpacing,
        WordBreak = inherited.WordBreak,
        OverflowWrap = inherited.OverflowWrap,
        Visibility = inherited.Visibility,
        PointerEvents = inherited.PointerEvents,
        Cursor = inherited.Cursor,
        Opacity = NodeVisualStyle.Default.Opacity,
        ScaleX = 1f,
        ScaleY = 1f,
        OriginXRatio = 0.5f,
        OriginYRatio = 0.5f,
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
            SkewXDeg = transform.SkewXDeg,
            SkewYDeg = transform.SkewYDeg,
            OriginXRatio = transform.OriginXRatio,
            OriginYRatio = transform.OriginYRatio,
            HasTransformMatrix = transform.HasCustomMatrix,
            TransformM11 = transform.M11,
            TransformM12 = transform.M12,
            TransformM21 = transform.M21,
            TransformM22 = transform.M22,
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
    private static readonly ConditionalWeakTable<NodeArena, ArenaStyleState> Tables = [];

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
    private Dictionary<int, PendingLengthValues>? _rulePending;
    private StylePercentDimensions[]? _percentDims;
    private StylePercentDimensionTable? _percentDimTable;
    private NodeCompositorTransform[]? _compositorTransforms;
    private TransitionSpec[]?[]? _ruleTransitions;
    private Optional<AnimationSpec>[]? _ruleAnimations;
    private TransitionSpec[]?[]? _nodeTransitions;
    private Optional<AnimationSpec>[]? _nodeAnimations;
    private bool _hasExplicitRootFontSize;
    private ResolvedStyleSheet[]? _combinedSheetsScratch;
    private readonly Dictionary<ResolvedStyleSheet, ResolvedStyleSheet[]> _combinedSheetsByScope = [];
    private int _combinedSheetsGlobalVersion = -1;
    private int _globalSheetsVersion;
    private readonly Dictionary<ushort, ResolvedStyleSheet> _scopedSheets = [];
    private readonly List<ResolvedStyleSheet> _globalSheets = [];
    private List<ResolvedStyleSheet>? _liveEditedSheets;
    private List<Func<ushort, ResolvedStyleSheet?>>? _lazyScopedResolvers;
    private bool _isResolvingLazyScope;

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
        _rulePending?.Remove(idx);
        if (_percentDims is not null && idx < _percentDims.Length) _percentDims[idx] = default;
        if (_compositorTransforms is not null && idx < _compositorTransforms.Length) _compositorTransforms[idx] = default;
        if (_ruleTransitions is not null && idx < _ruleTransitions.Length) _ruleTransitions[idx] = null;
        if (_ruleAnimations is not null && idx < _ruleAnimations.Length) _ruleAnimations[idx] = Optional<AnimationSpec>.None;
        if (_nodeTransitions is not null && idx < _nodeTransitions.Length) _nodeTransitions[idx] = null;
        if (_nodeAnimations is not null && idx < _nodeAnimations.Length) _nodeAnimations[idx] = Optional<AnimationSpec>.None;
        if (_elementIds is not null && idx < _elementIds.Length) _elementIds[idx] = 0;
        if (_elementIdStrings is not null && idx < _elementIdStrings.Length) _elementIdStrings[idx] = null;
        if (_customProps is not null && idx < _customProps.Length) _customProps[idx] = null;
        if (_inlineCustomProps is not null && idx < _inlineCustomProps.Length) _inlineCustomProps[idx] = null;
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
            _rulePending?.Remove(idx);
            if (_percentDims is not null) _percentDims[idx] = default;
            if (_compositorTransforms is not null) _compositorTransforms[idx] = NodeCompositorTransform.Identity;
            if (_ruleTransitions is not null) _ruleTransitions[idx] = null;
            if (_ruleAnimations is not null) _ruleAnimations[idx] = Optional<AnimationSpec>.None;
            if (_nodeTransitions is not null) _nodeTransitions[idx] = null;
            if (_nodeAnimations is not null) _nodeAnimations[idx] = Optional<AnimationSpec>.None;
            if (_elementIds is not null) _elementIds[idx] = 0;
            if (_elementIdStrings is not null) _elementIdStrings[idx] = null;
            if (_customProps is not null) _customProps[idx] = null;
            if (_inlineCustomProps is not null) _inlineCustomProps[idx] = null;
        }

        return idx;
    }

    public bool HasAnyCompositorTransforms { get; private set; }
    public bool HasAnyMotion { get; private set; }

    private Dictionary<string, KeyframeAnimation>? _sheetKeyframes;

    public AnimationController? AnimationController { get; set
        {
            field = value;
            if (value is not null && _sheetKeyframes is not null)
            {
                foreach (var kf in _sheetKeyframes.Values)
                {
                    value.Registry.Register(kf);
                }
            }
        } }

    public void RegisterSheetKeyframes(ResolvedStyleSheet sheet)
    {
        var kfs = sheet.Keyframes;
        if (kfs.Length == 0) return;
        _sheetKeyframes ??= new Dictionary<string, KeyframeAnimation>(kfs.Length, StringComparer.Ordinal);
        var ctrl = AnimationController;
        for (var i = 0; i < kfs.Length; i++)
        {
            var kf = kfs[i];
            _sheetKeyframes[kf.Name] = kf;
            ctrl?.Registry.Register(kf);
        }
    }

    public bool SuppressAutoTransitions { get; set; }

    public AnimatableProperty SuppressedTransitionProperties { get; set; }

    public uint RootFontSizeVersion { get; private set; }
    public uint LastResolvedRootFontSizeVersion { get; set; }

    public void SetRulePendingUnchecked(int slot, in PendingLengthValues pending)
    {
        if (!pending.HasAny)
        {
            _rulePending?.Remove(slot);
            return;
        }
        (_rulePending ??= [])[slot] = pending;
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
        => _rulePending is not null && _rulePending.TryGetValue(slot, out var pending) ? pending : default;

    public int RulePendingCount => _rulePending?.Count ?? 0;

    public bool HasComputedUnchecked(int slot) => _hasComputed[slot];

    public NodeCompositorTransform GetCompositorTransform(NodeId node)
    {
        if (!HasAnyCompositorTransforms || _compositorTransforms is null)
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
        if (!HasAnyCompositorTransforms || _compositorTransforms is null)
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
        HasAnyCompositorTransforms = true;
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
            HasAnyMotion = true;
        }

        if (!animation.HasValue)
        {
            if (_ruleAnimations is not null) _ruleAnimations[slot] = Optional<AnimationSpec>.None;
        }
        else
        {
            _ruleAnimations ??= new Optional<AnimationSpec>[_generations.Length];
            _ruleAnimations[slot] = animation;
            HasAnyMotion = true;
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
        HasAnyMotion = true;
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
        HasAnyMotion = true;
    }

    public float RootFontSize { get; private set; } = NodeVisualStyle.Default.FontSize;

    public void SetRootFontSize(float px)
    {
        if (px <= 0f || float.IsNaN(px) || float.IsInfinity(px))
        {
            throw new ArgumentOutOfRangeException(nameof(px), "Root font size must be a positive finite number.");
        }
        if (RootFontSize != px)
        {
            RootFontSize = px;
            RootFontSizeVersion++;
        }
        _hasExplicitRootFontSize = true;
    }

    public void UpdateImplicitRootFontSize(float px)
    {
        if (!_hasExplicitRootFontSize && px > 0f && !float.IsNaN(px) && !float.IsInfinity(px))
        {
            if (RootFontSize != px)
            {
                RootFontSize = px;
                RootFontSizeVersion++;
            }
        }
    }

    private bool _mediaPrefersDark;
    private bool _mediaPrefersReducedMotion;
    private float _mediaScaleFactor = 1f;
    private ushort[]? _elementIds;
    private string?[]? _elementIdStrings;
    private Action[]? _responsiveLayoutCallbacks;
    private int _responsiveLayoutCallbackCount;

    public IDisposable RegisterResponsiveLayoutCallback(Action callback)
    {
        if (_responsiveLayoutCallbacks is null)
        {
            _responsiveLayoutCallbacks = new Action[2];
        }
        else if (_responsiveLayoutCallbackCount == _responsiveLayoutCallbacks.Length)
        {
            Array.Resize(ref _responsiveLayoutCallbacks, _responsiveLayoutCallbacks.Length * 2);
        }
        _responsiveLayoutCallbacks[_responsiveLayoutCallbackCount++] = callback;
        return new ResponsiveCallbackRegistration(this, callback);
    }

    public bool HasResponsiveLayoutCallbacks => _responsiveLayoutCallbackCount > 0;

    public void InvokeResponsiveLayoutCallbacks()
    {
        var list = _responsiveLayoutCallbacks;
        var count = _responsiveLayoutCallbackCount;
        if (list is null || count == 0) return;
        for (var i = 0; i < count; i++)
        {
            list[i]?.Invoke();
        }
    }

    private void RemoveResponsiveLayoutCallback(Action callback)
    {
        var list = _responsiveLayoutCallbacks;
        if (list is null) return;
        for (var i = 0; i < _responsiveLayoutCallbackCount; i++)
        {
            if (ReferenceEquals(list[i], callback))
            {
                var last = --_responsiveLayoutCallbackCount;
                list[i] = list[last];
                list[last] = null!;
                return;
            }
        }
    }

    private sealed class ResponsiveCallbackRegistration(ArenaStyleState owner, Action callback) : IDisposable
    {
        private bool _disposed;
        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            owner.RemoveResponsiveLayoutCallback(callback);
        }
    }

    public Dictionary<string, string>? GetEffectiveCustomPropertiesMap(NodeId node)
    {
        if (!HasAnyCustomProperties || _customProps is null) return null;
        var idx = node.Index;
        return (uint)idx < (uint)_generations.Length && _generations[idx] == node.Generation
            ? _customProps[idx]
            : null;
    }

    public ushort GetElementIdAtom(NodeId node)
    {
        var idx = node.Index;
        if ((uint)idx >= (uint)_generations.Length || _generations[idx] != node.Generation)
        {
            return 0;
        }
        if (_elementIds is not null)
        {
            var cached = _elementIds[idx];
            if (cached != 0)
            {
                return cached;
            }
        }
        if (_elementIdStrings is not null)
        {
            var raw = _elementIdStrings[idx];
            if (raw is not null && CssAtomRegistry.TryGetId(raw, out var resolved) && resolved != 0)
            {
                _elementIds ??= new ushort[_generations.Length];
                _elementIds[idx] = resolved;
                return resolved;
            }
        }
        return 0;
    }

    public string? GetElementIdString(NodeId node)
    {
        var idx = node.Index;
        if ((uint)idx >= (uint)_generations.Length || _generations[idx] != node.Generation)
        {
            return null;
        }
        if (_elementIdStrings is not null && _elementIdStrings[idx] is { } raw)
        {
            return raw;
        }
        if (_elementIds is not null && _elementIds[idx] != 0)
        {
            return CssAtomRegistry.GetName(_elementIds[idx]);
        }
        return null;
    }

    public bool SetElementId(NodeArena arena, NodeId node, string? trimmedId)
    {
        var idx = EnsureSlot(arena, node);
        if (trimmedId is null)
        {
            var hadString = _elementIdStrings is not null && _elementIdStrings[idx] is not null;
            var hadAtom = _elementIds is not null && _elementIds[idx] != 0;
            if (!hadString && !hadAtom)
            {
                return false;
            }
            if (_elementIdStrings is not null) _elementIdStrings[idx] = null;
            if (_elementIds is not null) _elementIds[idx] = 0;
            return true;
        }

        _elementIdStrings ??= new string?[_generations.Length];
        if (string.Equals(_elementIdStrings[idx], trimmedId, StringComparison.Ordinal))
        {
            return false;
        }

        _elementIdStrings[idx] = trimmedId;
        if (CssAtomRegistry.TryGetId(trimmedId, out var existingAtom) && existingAtom != 0)
        {
            _elementIds ??= new ushort[_generations.Length];
            _elementIds[idx] = existingAtom;
        }
        else if (_elementIds is not null)
        {
            _elementIds[idx] = 0;
        }
        return true;
    }

    public bool SetElementIdAtom(NodeArena arena, NodeId node, ushort idAtom)
    {
        var idx = EnsureSlot(arena, node);
        if (idAtom == 0)
        {
            var hadAny = (_elementIds is not null && _elementIds[idx] != 0)
                || (_elementIdStrings is not null && _elementIdStrings[idx] is not null);
            if (!hadAny) return false;
            if (_elementIds is not null) _elementIds[idx] = 0;
            if (_elementIdStrings is not null) _elementIdStrings[idx] = null;
            return true;
        }
        _elementIds ??= new ushort[_generations.Length];
        if (_elementIds[idx] == idAtom) return false;
        _elementIds[idx] = idAtom;
        _elementIdStrings ??= new string?[_generations.Length];
        _elementIdStrings[idx] = CssAtomRegistry.GetName(idAtom);
        return true;
    }

    public bool HasAnyVisibilityHidden { get; private set; }
    public bool HasAnyCornerRadii { get; private set; }
    public bool HasAnyBackdropBlur { get; private set; }
    public bool HasAnyBoxShadows { get; private set; }
    public bool HasAnyTypographyExtras { get; private set; }

    public byte PaintFeatureMask
        => (byte)((HasAnyCompositorTransforms ? 1 : 0)
            | (HasAnyVisibilityHidden ? 2 : 0)
            | (HasAnyCornerRadii ? 4 : 0)
            | (HasAnyBackdropBlur ? 8 : 0)
            | (HasAnyBoxShadows ? 16 : 0)
            | (HasAnyTypographyExtras ? 32 : 0));

    public void MarkVisibilityHiddenPresent() => HasAnyVisibilityHidden = true;
    public void TrackPaintEffects(in ComputedStyle style)
    {
        HasAnyVisibilityHidden |= style.Visibility == CssVisibility.Hidden;
        HasAnyCornerRadii |= style.BorderRadius > 0f || style.CornerRadii.HasAnyOverride;
        HasAnyBackdropBlur |= style.BackdropBlurRadius > 0.05f;
        HasAnyBoxShadows |= style.BoxShadow.LayerCount > 0;
        HasAnyTypographyExtras |= style.TextAlign != CssTextAlign.Unset
            || style.WhiteSpace != CssWhiteSpace.Normal
            || style.TextOverflow != CssTextOverflow.Clip
            || style.FontWeight != ComputedStyle.DefaultFontWeight
            || style.LineHeight != ComputedStyle.DefaultLineHeight
            || style.FontFamilyAtom != 0
            || style.FontStyle != CssFontStyle.Normal
            || style.TextDecorationLine != CssTextDecorationLine.None
            || style.TextDecorationColorRgba != 0u
            || style.TextTransform != CssTextTransform.None
            || style.LetterSpacing != 0f
            || style.WordBreak != CssWordBreak.Normal
            || style.OverflowWrap != CssOverflowWrap.Normal
            || style.TextShadow.HasShadow;
    }
    private Dictionary<string, string>?[]? _customProps;
    private Dictionary<string, string>?[]? _inlineCustomProps;

    public bool HasAnyCustomProperties { get; private set; }
    public uint CustomPropertiesVersion { get; private set; }
    public uint LastResolvedCustomPropertiesVersion { get; set; }

    public void SetInlineCustomProperty(NodeArena arena, NodeId node, string name, string? value)
    {
        var idx = EnsureSlot(arena, node);
        if (value is null)
        {
            if (_inlineCustomProps?[idx]?.Remove(name) == true)
            {
                CustomPropertiesVersion++;
            }
            return;
        }
        HasAnyCustomProperties = true;
        _inlineCustomProps ??= new Dictionary<string, string>?[_generations.Length];
        var map = _inlineCustomProps[idx] ??= [with(StringComparer.Ordinal)];
        if (!map.TryGetValue(name, out var existing) || !string.Equals(existing, value, StringComparison.Ordinal))
        {
            map[name] = value;
            CustomPropertiesVersion++;
        }
    }

    public string? GetEffectiveCustomProperty(NodeId node, string name)
    {
        if (!HasAnyCustomProperties || _customProps is null) return null;
        var idx = node.Index;
        if ((uint)idx < (uint)_generations.Length && _generations[idx] == node.Generation && _customProps[idx] is { } map && map.TryGetValue(name, out var val))
        {
            return val;
        }
        return null;
    }

    public Dictionary<string, string>? ResolveAndStoreCustomProperties(
        NodeArena arena,
        NodeId node,
        int slot,
        Dictionary<string, string>? ruleCustomProps,
        Dictionary<string, string>? inlineDeclCustomProps)
    {
        var prevMap = _customProps is not null && (uint)slot < (uint)_customProps.Length ? _customProps[slot] : null;
        var parent = arena.GetTopology(node).Parent;
        Dictionary<string, string>? parentMap = null;
        if (!parent.IsNone && _customProps is not null && (uint)parent.Index < (uint)_generations.Length && _generations[parent.Index] == parent.Generation)
        {
            parentMap = _customProps[parent.Index];
        }
        var explicitInlineMap = _inlineCustomProps is not null && (uint)slot < (uint)_inlineCustomProps.Length ? _inlineCustomProps[slot] : null;

        if (parentMap is null && ruleCustomProps is null && inlineDeclCustomProps is null && explicitInlineMap is null)
        {
            if (_customProps is not null) _customProps[slot] = null;
            if (!CustomPropertyMapsEqual(prevMap, null))
            {
                CustomPropertiesVersion++;
            }
            return null;
        }

        HasAnyCustomProperties = true;
        _customProps ??= new Dictionary<string, string>?[_generations.Length];

        // Zero-copy fast path when node only inherits parent's custom properties without overriding any
        if (ruleCustomProps is null && inlineDeclCustomProps is null && explicitInlineMap is null)
        {
            _customProps[slot] = parentMap;
            if (!CustomPropertyMapsEqual(prevMap, parentMap))
            {
                CustomPropertiesVersion++;
            }
            return parentMap;
        }

        var merged = parentMap is not null
            ? new Dictionary<string, string>(parentMap, StringComparer.Ordinal)
            : [with(StringComparer.Ordinal)];
        if (ruleCustomProps is not null)
        {
            foreach (var kv in ruleCustomProps) merged[kv.Key] = kv.Value;
        }
        if (inlineDeclCustomProps is not null)
        {
            foreach (var kv in inlineDeclCustomProps) merged[kv.Key] = kv.Value;
        }
        if (explicitInlineMap is not null)
        {
            foreach (var kv in explicitInlineMap) merged[kv.Key] = kv.Value;
        }
        _customProps[slot] = merged;
        if (!CustomPropertyMapsEqual(prevMap, merged))
        {
            CustomPropertiesVersion++;
        }
        return merged;
    }

    private static bool CustomPropertyMapsEqual(Dictionary<string, string>? a, Dictionary<string, string>? b)
    {
        if (ReferenceEquals(a, b)) return true;
        var aCount = a?.Count ?? 0;
        var bCount = b?.Count ?? 0;
        if (aCount != bCount) return false;
        if (aCount == 0) return true;

        foreach (var kv in a!)
        {
            if (!b!.TryGetValue(kv.Key, out var bVal) || !string.Equals(kv.Value, bVal, StringComparison.Ordinal))
            {
                return false;
            }
        }

        return true;
    }

    public float ViewportWidth { get; private set; }
    public float ViewportHeight { get; private set; }
    public uint ViewportVersion { get; private set; }
    public uint LastResolvedViewportVersion { get; set; }
    public uint MediaVersion { get; private set; }
    public uint LastResolvedMediaVersion { get; set; }
    public bool HasAnyViewportUnits { get; private set; }

    public MediaEnvironment GetMediaEnvironment()
        => new(ViewportWidth, ViewportHeight, _mediaPrefersDark, _mediaPrefersReducedMotion, _mediaScaleFactor);

    public void SetViewportSize(float width, float height)
    {
        var w = MathF.Max(0f, width);
        var h = MathF.Max(0f, height);
        if (ViewportWidth != w || ViewportHeight != h)
        {
            ViewportWidth = w;
            ViewportHeight = h;
            ViewportVersion++;
        }
    }

    public void SetMediaEnvironment(bool prefersDark, bool prefersReducedMotion, float scaleFactor = 1f)
    {
        var sf = float.IsFinite(scaleFactor) && scaleFactor > 0f ? scaleFactor : 1f;
        if (_mediaPrefersDark != prefersDark || _mediaPrefersReducedMotion != prefersReducedMotion || _mediaScaleFactor != sf)
        {
            _mediaPrefersDark = prefersDark;
            _mediaPrefersReducedMotion = prefersReducedMotion;
            _mediaScaleFactor = sf;
            MediaVersion++;
        }
    }

    public bool HasAnyMediaRules()
    {
        for (var i = 0; i < _globalSheets.Count; i++)
        {
            if (_globalSheets[i].HasMediaRules) return true;
        }
        foreach (var kv in _scopedSheets)
        {
            if (kv.Value.HasMediaRules) return true;
        }
        return false;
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
                width = ViewportWidth;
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
                height = ViewportHeight;
            }
            return;
        }

        ref var selfBox = ref arena.GetBoxModel(node);
        width = ViewportWidth > 0f ? ViewportWidth : selfBox.BorderBox.Width;
        height = ViewportHeight > 0f ? ViewportHeight : selfBox.BorderBox.Height;
    }

    public RelativeLengthDeps GetRelativeDepsUnchecked(int slot) => _relativeDeps[slot];
    public void SetRelativeDepsUnchecked(int slot, RelativeLengthDeps deps)
    {
        _relativeDeps[slot] = deps;
        if ((deps & RelativeLengthDeps.UsesViewport) != 0) HasAnyViewportUnits = true;
    }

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
        if (_combinedSheetsGlobalVersion != _globalSheetsVersion)
        {
            _combinedSheetsByScope.Clear();
            _combinedSheetsScratch = null;
            _combinedSheetsGlobalVersion = _globalSheetsVersion;
        }

        if (scopedSheet is not null
            && _combinedSheetsByScope.TryGetValue(scopedSheet, out var scopedCombined)
            && scopedCombined.Length >= total)
        {
            return scopedCombined.AsSpan(0, total);
        }

        if (scopedSheet is null
            && _combinedSheetsScratch is not null
            && _combinedSheetsScratch.Length >= total)
        {
            return _combinedSheetsScratch.AsSpan(0, total);
        }

        var combined = new ResolvedStyleSheet[Math.Max(4, total)];
        for (var i = 0; i < globalCount; i++)
        {
            combined[i] = _globalSheets[i];
        }
        if (scopedSheet is not null)
        {
            combined[globalCount] = scopedSheet;
            _combinedSheetsByScope[scopedSheet] = combined;
        }
        else
        {
            _combinedSheetsScratch = combined;
        }
        return combined.AsSpan(0, total);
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

    public bool HasRegisteredScopedSheet(ushort scopeId)
        => scopeId != 0 && _scopedSheets.ContainsKey(scopeId);

    public int RegisteredScopedSheetCount => _scopedSheets.Count;

    public void RegisterLazyScopedResolver(Func<ushort, ResolvedStyleSheet?> resolver)
    {
        ArgumentNullException.ThrowIfNull(resolver);
        _lazyScopedResolvers ??= [with(2)];
        if (!_lazyScopedResolvers.Contains(resolver))
        {
            _lazyScopedResolvers.Add(resolver);
        }
    }

    public bool UnregisterLazyScopedResolver(Func<ushort, ResolvedStyleSheet?> resolver)
        => _lazyScopedResolvers is not null && _lazyScopedResolvers.Remove(resolver);

    public int RefreshLazyScopedSheets()
    {
        if (_lazyScopedResolvers is not { Count: > 0 } resolvers || _scopedSheets.Count == 0)
        {
            return 0;
        }

        var count = _scopedSheets.Count;
        ushort[]? rented = null;
        Span<ushort> scopeIds = count <= 64
            ? stackalloc ushort[count]
            : (rented = ArrayPool<ushort>.Shared.Rent(count)).AsSpan(0, count);

        var idx = 0;
        foreach (var key in _scopedSheets.Keys)
        {
            scopeIds[idx++] = key;
        }

        var updated = 0;
        var prevResolving = _isResolvingLazyScope;
        _isResolvingLazyScope = true;
        try
        {
            for (var i = 0; i < idx; i++)
            {
                var scopeId = scopeIds[i];
                for (var r = resolvers.Count - 1; r >= 0; r--)
                {
                    var resolved = resolvers[r](scopeId);
                    if (resolved is not null)
                    {
                        if (resolved.ScopeId != scopeId)
                        {
                            throw new InvalidOperationException(
                                $"Lazy scoped stylesheet resolver returned ScopeId {resolved.ScopeId} for requested ScopeId {scopeId}.");
                        }
                        _scopedSheets[scopeId] = resolved;
                        RegisterSheetKeyframes(resolved);
                        updated++;
                        break;
                    }
                }
            }
        }
        finally
        {
            _isResolvingLazyScope = prevResolving;
            if (rented is not null)
            {
                ArrayPool<ushort>.Shared.Return(rented);
            }
        }

        return updated;
    }

    public bool TryGetScopedSheet(ushort scopeId, out ResolvedStyleSheet? sheet)
    {
        if (scopeId == 0)
        {
            sheet = null;
            return false;
        }
        if (_scopedSheets.TryGetValue(scopeId, out sheet))
        {
            return true;
        }
        if (!_isResolvingLazyScope && _lazyScopedResolvers is { Count: > 0 } resolvers)
        {
            _isResolvingLazyScope = true;
            try
            {
                for (var r = resolvers.Count - 1; r >= 0; r--)
                {
                    var resolved = resolvers[r](scopeId);
                    if (resolved is not null)
                    {
                        if (resolved.ScopeId != scopeId)
                        {
                            throw new InvalidOperationException(
                                $"Lazy scoped stylesheet resolver returned ScopeId {resolved.ScopeId} for requested ScopeId {scopeId}.");
                        }
                        _scopedSheets[scopeId] = resolved;
                        RegisterSheetKeyframes(resolved);
                        sheet = resolved;
                        return true;
                    }
                }
            }
            finally
            {
                _isResolvingLazyScope = false;
            }
        }
        sheet = null;
        return false;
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
            _globalSheetsVersion++;
        }
    }

    public bool RemoveGlobalSheet(ResolvedStyleSheet sheet)
    {
        var removed = _globalSheets.Remove(sheet);
        if (removed)
        {
            _globalSheetsVersion++;
        }
        return removed;
    }

    public void ClearGlobalSheets()
    {
        if (_globalSheets.Count == 0)
        {
            return;
        }
        _globalSheets.Clear();
        _globalSheetsVersion++;
    }

    public bool TryGetEditableStyleRule(ushort scopeId, int sheetIndex, int ruleIndex, out StyleRule? rule)
    {
        rule = null;
        if (ruleIndex < 0) return false;

        ResolvedStyleSheet? sheet;
        if (scopeId != 0)
        {
            if (!TryGetScopedSheet(scopeId, out sheet) || sheet is null)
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
                (_liveEditedSheets ??= [with(2)]).Add(cloned);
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
            _globalSheetsVersion++;
            (_liveEditedSheets ??= [with(2)]).Add(cloned);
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
            if (!TryGetScopedSheet(scopeId, out var scoped) || scoped is null || (uint)ruleIndex >= (uint)scoped.SortedRules.Length)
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

    public bool HasAnySiblingCombinatorRules()
    {
        for (var i = 0; i < _globalSheets.Count; i++)
        {
            if (_globalSheets[i].HasSiblingCombinatorRules) return true;
        }
        foreach (var sheet in _scopedSheets.Values)
        {
            if (sheet.HasSiblingCombinatorRules) return true;
        }
        return false;
    }

    public bool HasAnyFocusWithinRules()
    {
        for (var i = 0; i < _globalSheets.Count; i++)
        {
            if (_globalSheets[i].HasFocusWithinRules) return true;
        }
        foreach (var sheet in _scopedSheets.Values)
        {
            if (sheet.HasFocusWithinRules) return true;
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

    public bool TryGetComputedStyle(NodeId node, out ComputedStyle style)
    {
        var idx = node.Index;
        if ((uint)idx < (uint)_generations.Length && _generations[idx] == node.Generation && _hasComputed[idx])
        {
            style = _computed[idx];
            return true;
        }
        style = default;
        return false;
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

    public bool TryGetComputedBorderStyle(NodeId node, out CssBorderStyle uniformStyle, out SideBorderStyles sideStyles)
    {
        var idx = node.Index;
        if (idx < _generations.Length && _generations[idx] == node.Generation && _hasComputed[idx])
        {
            ref var c = ref _computed[idx];
            if (c.BorderStyle != CssBorderStyle.Solid || c.SideBorderStyles.HasAnyOverride)
            {
                uniformStyle = c.BorderStyle;
                sideStyles = c.SideBorderStyles;
                return true;
            }
        }
        uniformStyle = CssBorderStyle.Solid;
        sideStyles = default;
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
        => GetInheritedFromParent(arena, node, out _);

    public InheritedStyle GetInheritedFromParent(NodeArena arena, NodeId node, out bool isRoot)
    {
        var parent = arena.GetTopology(node).Parent;
        isRoot = parent.IsNone;
        if (isRoot || !arena.IsAlive(parent))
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
            if ((ruleExplicit & InheritedPropertyFlags.FontStyle) == 0) _ruleComputed[idx].FontStyle = inherited.FontStyle;
            if ((ruleExplicit & InheritedPropertyFlags.TextTransform) == 0) _ruleComputed[idx].TextTransform = inherited.TextTransform;
            if ((ruleExplicit & InheritedPropertyFlags.LetterSpacing) == 0) _ruleComputed[idx].LetterSpacing = inherited.LetterSpacing;
            if ((ruleExplicit & InheritedPropertyFlags.WordBreak) == 0) _ruleComputed[idx].WordBreak = inherited.WordBreak;
            if ((ruleExplicit & InheritedPropertyFlags.OverflowWrap) == 0) _ruleComputed[idx].OverflowWrap = inherited.OverflowWrap;
            if ((ruleExplicit & InheritedPropertyFlags.Visibility) == 0) _ruleComputed[idx].Visibility = inherited.Visibility;
            if ((ruleExplicit & InheritedPropertyFlags.PointerEvents) == 0) _ruleComputed[idx].PointerEvents = inherited.PointerEvents;
            if ((ruleExplicit & InheritedPropertyFlags.Cursor) == 0) _ruleComputed[idx].Cursor = inherited.Cursor;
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
        PendingLengthValues pending = GetRulePendingUnchecked(idx);
        if (_inlineStyles[idx] is { } activeInline)
        {
            activeInline.ApplyTo(ref next, ref finalExplicit, ref pending, inherited.FontSize, RootFontSize);
        }

        // Update implicit root font-size BEFORE resolving rem lengths on the root element itself.
        if (arena.GetTopology(node).Parent.IsNone)
        {
            UpdateImplicitRootFontSize(next.FontSize);
        }

        if (pending.HasAny)
        {
            GetContainingBlockSize(arena, node, out var cbWidth, out var cbHeight);
            pending.ResolveInto(ref next, cbWidth, cbHeight, inherited.FontSize, RootFontSize);
        }

        var nextPct = StylePercentDimensions.FromPending(in pending, next.FontSize, RootFontSize);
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

        if ((passMask & InheritedPropertyFlags.FontStyle) != 0)
        {
            if (next.FontStyle != sourceStyle.FontStyle)
            {
                next.FontStyle = sourceStyle.FontStyle;
                dirty |= DirtyFlags.Layout | DirtyFlags.Paint;
                impact |= StyleChangeImpact.LayoutAffecting | StyleChangeImpact.PaintOnly;
            }
            if ((ruleUpdateMask & InheritedPropertyFlags.FontStyle) != 0) _ruleComputed[idx].FontStyle = sourceStyle.FontStyle;
        }

        if ((passMask & InheritedPropertyFlags.TextTransform) != 0)
        {
            if (next.TextTransform != sourceStyle.TextTransform)
            {
                next.TextTransform = sourceStyle.TextTransform;
                dirty |= DirtyFlags.Layout | DirtyFlags.Paint;
                impact |= StyleChangeImpact.LayoutAffecting | StyleChangeImpact.PaintOnly;
            }
            if ((ruleUpdateMask & InheritedPropertyFlags.TextTransform) != 0) _ruleComputed[idx].TextTransform = sourceStyle.TextTransform;
        }

        if ((passMask & InheritedPropertyFlags.LetterSpacing) != 0)
        {
            if (next.LetterSpacing != sourceStyle.LetterSpacing)
            {
                next.LetterSpacing = sourceStyle.LetterSpacing;
                dirty |= DirtyFlags.Layout | DirtyFlags.Paint;
                impact |= StyleChangeImpact.LayoutAffecting | StyleChangeImpact.PaintOnly;
            }
            if ((ruleUpdateMask & InheritedPropertyFlags.LetterSpacing) != 0) _ruleComputed[idx].LetterSpacing = sourceStyle.LetterSpacing;
        }

        if ((passMask & InheritedPropertyFlags.WordBreak) != 0)
        {
            if (next.WordBreak != sourceStyle.WordBreak)
            {
                next.WordBreak = sourceStyle.WordBreak;
                dirty |= DirtyFlags.Layout | DirtyFlags.Paint;
                impact |= StyleChangeImpact.LayoutAffecting | StyleChangeImpact.PaintOnly;
            }
            if ((ruleUpdateMask & InheritedPropertyFlags.WordBreak) != 0) _ruleComputed[idx].WordBreak = sourceStyle.WordBreak;
        }

        if ((passMask & InheritedPropertyFlags.OverflowWrap) != 0)
        {
            if (next.OverflowWrap != sourceStyle.OverflowWrap)
            {
                next.OverflowWrap = sourceStyle.OverflowWrap;
                dirty |= DirtyFlags.Layout | DirtyFlags.Paint;
                impact |= StyleChangeImpact.LayoutAffecting | StyleChangeImpact.PaintOnly;
            }
            if ((ruleUpdateMask & InheritedPropertyFlags.OverflowWrap) != 0) _ruleComputed[idx].OverflowWrap = sourceStyle.OverflowWrap;
        }

        if ((passMask & InheritedPropertyFlags.Visibility) != 0)
        {
            if (next.Visibility != sourceStyle.Visibility)
            {
                next.Visibility = sourceStyle.Visibility;
                if (sourceStyle.Visibility == CssVisibility.Hidden) HasAnyVisibilityHidden = true;
                dirty |= DirtyFlags.Paint;
                impact |= StyleChangeImpact.PaintOnly;
            }
            if ((ruleUpdateMask & InheritedPropertyFlags.Visibility) != 0) _ruleComputed[idx].Visibility = sourceStyle.Visibility;
        }

        if ((passMask & InheritedPropertyFlags.PointerEvents) != 0)
        {
            if (next.PointerEvents != sourceStyle.PointerEvents)
            {
                next.PointerEvents = sourceStyle.PointerEvents;
                var boundaries = arena.GetBoundaries(node);
                if (sourceStyle.PointerEvents == CssPointerEvents.None)
                    arena.SetBoundaries(node, boundaries | NodeBoundaryFlags.IgnoreHitTest);
                else
                    arena.SetBoundaries(node, boundaries & ~NodeBoundaryFlags.IgnoreHitTest);
            }
            if ((ruleUpdateMask & InheritedPropertyFlags.PointerEvents) != 0) _ruleComputed[idx].PointerEvents = sourceStyle.PointerEvents;
        }

        if ((passMask & InheritedPropertyFlags.Cursor) != 0)
        {
            if (next.Cursor != sourceStyle.Cursor)
            {
                next.Cursor = sourceStyle.Cursor;
            }
            if ((ruleUpdateMask & InheritedPropertyFlags.Cursor) != 0) _ruleComputed[idx].Cursor = sourceStyle.Cursor;
        }

        if (hasEmDependency)
        {
            // Re-resolve pending em-based lengths against the updated font size (and mark Style dirty if font-size itself used em).
            if ((relDeps & RelativeLengthDeps.UsesParentFontSize) != 0)
            {
                dirty |= DirtyFlags.Style | DirtyFlags.Layout | DirtyFlags.Paint;
                impact |= StyleChangeImpact.LayoutAffecting | StyleChangeImpact.PaintOnly;
            }
            var pending = GetRulePendingUnchecked(idx);
            if (_inlineStyles[idx] is { } activeInline)
            {
                var dummyExplicit = _explicitInherited[idx];
                activeInline.ApplyTo(ref next, ref dummyExplicit, ref pending, sourceStyle.FontSize, RootFontSize);
            }
            if (pending.HasAny)
            {
                GetContainingBlockSize(arena, node, out var cbW, out var cbH);
                var prevSnap = next;
                pending.ResolveInto(ref next, cbW, cbH, sourceStyle.FontSize, RootFontSize);
                var updatedPct = StylePercentDimensions.FromPending(in pending, next.FontSize, RootFontSize);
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

    public bool TryGetComputedCornerRadii(NodeId node, out CornerRadii radii)
    {
        var idx = node.Index;
        if (idx < _generations.Length && _generations[idx] == node.Generation && _hasComputed[idx])
        {
            var cr = _computed[idx].CornerRadii;
            if (cr.HasAnyOverride) { radii = cr; return true; }
        }
        radii = default;
        return false;
    }

    public bool TryGetComputedBackdropBlur(NodeId node, out float blurRadiusPx)
    {
        var idx = node.Index;
        if (idx < _generations.Length && _generations[idx] == node.Generation && _hasComputed[idx])
        {
            var blur = _computed[idx].BackdropBlurRadius;
            if (blur > 0.05f)
            {
                blurRadiusPx = blur;
                return true;
            }
        }
        blurRadiusPx = 0f;
        return false;
    }

    public bool TryGetComputedOutline(NodeId node, out OutlineStyleToken outline)
    {
        var idx = node.Index;
        if (idx < _generations.Length && _generations[idx] == node.Generation && _hasComputed[idx])
        {
            var o = _computed[idx].Outline;
            if (o.IsVisible) { outline = o; return true; }
        }
        outline = default;
        return false;
    }

    public bool IsVisibilityHidden(NodeId node)
    {
        var idx = node.Index;
        return idx < _generations.Length && _generations[idx] == node.Generation && _hasComputed[idx]
            && _computed[idx].Visibility == CssVisibility.Hidden;
    }

    public CssCursor GetComputedCursor(NodeId node)
    {
        var idx = node.Index;
        return idx < _generations.Length && _generations[idx] == node.Generation && _hasComputed[idx]
            ? _computed[idx].Cursor
            : CssCursor.Auto;
    }

    public bool TryGetComputedFontWeightAndLineHeight(
        NodeArena arena,
        NodeId node,
        out int fontWeight,
        out float lineHeight,
        out bool hasFontWeight,
        out bool hasLineHeight)
    {
        var idx = node.Index;
        if (idx < _generations.Length && _generations[idx] == node.Generation && _hasComputed[idx])
        {
            ref var c = ref _computed[idx];
            fontWeight = c.FontWeight > 0 ? c.FontWeight : ComputedStyle.DefaultFontWeight;
            hasFontWeight = fontWeight != ComputedStyle.DefaultFontWeight;
            hasLineHeight = false;

            var cur = node;
            var guard = 0;
            while (!cur.IsNone && guard++ < 256)
            {
                var cIdx = cur.Index;
                if (cIdx < _generations.Length && _generations[cIdx] == cur.Generation)
                {
                    var exp = _explicitInherited[cIdx];
                    if ((exp & InheritedPropertyFlags.FontWeight) != 0)
                    {
                        hasFontWeight = true;
                    }
                    if ((exp & InheritedPropertyFlags.LineHeight) != 0)
                    {
                        hasLineHeight = true;
                    }
                    if (hasFontWeight && hasLineHeight)
                    {
                        break;
                    }
                }
                cur = arena.GetTopology(cur).Parent;
            }

            lineHeight = hasLineHeight && c.LineHeight > 0f ? c.LineHeight : 0f;
            return hasFontWeight || hasLineHeight;
        }

        fontWeight = ComputedStyle.DefaultFontWeight;
        lineHeight = 0f;
        hasFontWeight = false;
        hasLineHeight = false;
        return false;
    }

    public bool TryGetComputedTypographyExtras(
        NodeId node,
        out CssFontStyle fontStyle,
        out CssTextDecorationLine decorationLine,
        out uint decorationColorRgba,
        out CssTextTransform textTransform,
        out float letterSpacing,
        out CssWordBreak wordBreak,
        out CssOverflowWrap overflowWrap,
        out TextShadowToken textShadow)
    {
        var idx = node.Index;
        if (idx < _generations.Length && _generations[idx] == node.Generation && _hasComputed[idx])
        {
            ref var c = ref _computed[idx];
            if (c.FontStyle != CssFontStyle.Normal
                || c.TextDecorationLine != CssTextDecorationLine.None
                || c.TextTransform != CssTextTransform.None
                || c.LetterSpacing != 0f
                || c.WordBreak != CssWordBreak.Normal
                || c.OverflowWrap != CssOverflowWrap.Normal
                || c.TextShadow.HasShadow)
            {
                fontStyle = c.FontStyle;
                decorationLine = c.TextDecorationLine;
                decorationColorRgba = c.TextDecorationColorRgba;
                textTransform = c.TextTransform;
                letterSpacing = c.LetterSpacing;
                wordBreak = c.WordBreak;
                overflowWrap = c.OverflowWrap;
                textShadow = c.TextShadow;
                return true;
            }
        }
        fontStyle = CssFontStyle.Normal;
        decorationLine = CssTextDecorationLine.None;
        decorationColorRgba = 0u;
        textTransform = CssTextTransform.None;
        letterSpacing = 0f;
        wordBreak = CssWordBreak.Normal;
        overflowWrap = CssOverflowWrap.Normal;
        textShadow = TextShadowToken.None;
        return false;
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
        if (previous.FontStyle != next.FontStyle) changed |= InheritedPropertyFlags.FontStyle;
        if (previous.TextTransform != next.TextTransform) changed |= InheritedPropertyFlags.TextTransform;
        if (previous.LetterSpacing != next.LetterSpacing) changed |= InheritedPropertyFlags.LetterSpacing;
        if (previous.WordBreak != next.WordBreak) changed |= InheritedPropertyFlags.WordBreak;
        if (previous.OverflowWrap != next.OverflowWrap) changed |= InheritedPropertyFlags.OverflowWrap;
        if (previous.Visibility != next.Visibility) changed |= InheritedPropertyFlags.Visibility;
        if (previous.PointerEvents != next.PointerEvents) changed |= InheritedPropertyFlags.PointerEvents;
        if (previous.Cursor != next.Cursor) changed |= InheritedPropertyFlags.Cursor;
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
        if (_customProps is not null) Array.Resize(ref _customProps, newCap);
        if (_inlineCustomProps is not null) Array.Resize(ref _inlineCustomProps, newCap);
        if (_elementIds is not null) Array.Resize(ref _elementIds, newCap);
        if (_elementIdStrings is not null) Array.Resize(ref _elementIdStrings, newCap);
    }
}
