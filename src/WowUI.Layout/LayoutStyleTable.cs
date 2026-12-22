using System.Runtime.CompilerServices;
using WowUI.Core;
using WowUI.Style;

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
    End = 3,

    /// <summary>Items align along their first alphabetic text baseline.</summary>
    Baseline = 4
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
    End = 4,

    /// <summary>Overrides cross alignment to <see cref="AlignItems.Baseline"/>.</summary>
    Baseline = 5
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
    Percent = 2,

    /// <summary>Full CSS length expression (<c>em</c>, <c>rem</c>, <c>vw</c>, <c>vh</c>, <c>vmin</c>, <c>vmax</c>, <c>calc()</c>, <c>min()</c>, <c>max()</c>, <c>clamp()</c>).</summary>
    Css = 3
}

/// <summary>Zero-boxing 8-byte CSS layout dimension value supporting <c>auto</c>, pixels, percentages, and full <see cref="CssLength"/> units/math.</summary>
public readonly record struct LayoutLength(LayoutLengthKind Kind, float Value)
{
    /// <summary>Represents CSS <c>auto</c>.</summary>
    public static LayoutLength Auto => new(LayoutLengthKind.Auto, 0f);

    /// <summary>Creates a definite pixel length.</summary>
    public static LayoutLength Px(float pixels) => new(LayoutLengthKind.Pixels, pixels);

    /// <summary>Creates a percentage length where <paramref name="percent"/> = <c>50f</c> means <c>50%</c>.</summary>
    public static LayoutLength Percent(float percent) => new(LayoutLengthKind.Percent, percent);

    private delegate bool ResolveCssHandleDelegate(int cssHandle, float containingSize, out float resolved);
    private static ResolveCssHandleDelegate? s_resolveCssHandler;

    // Isolated in a nested static class so LayoutLength itself stays cctor-free and apps that never call
    // FromCss() with relative/viewport/math lengths pay zero AOT size for the pool.
    private static class CssLengthPool
    {
        private static readonly Lock s_lock = new();
        private static CssLength[]? s_items;
        private static int s_count;

        public static int Intern(CssLength css)
        {
            lock (s_lock)
            {
                var items = s_items;
                for (var i = 0; i < s_count; i++)
                {
                    if (items![i] == css) return i + 1;
                }
                if (items is null)
                {
                    items = new CssLength[8];
                    s_items = items;
                }
                else if (s_count == items.Length)
                {
                    Array.Resize(ref items, items.Length * 2);
                    s_items = items;
                }
                items[s_count] = css;
                return ++s_count;
            }
        }

        public static CssLength Get(int handle)
        {
            if (handle <= 0) return default;
            lock (s_lock)
            {
                var items = s_items;
                return items is not null && (uint)(handle - 1) < (uint)s_count
                    ? items[handle - 1]
                    : default;
            }
        }
    }

    /// <summary>Underlying <see cref="CssLength"/> when <see cref="IsCss"/> is <see langword="true"/>.</summary>
    public CssLength CssValue => Kind == LayoutLengthKind.Css ? CssLengthPool.Get((int)Value) : default;

    /// <summary>Creates a <see cref="LayoutLength"/> backed by any <see cref="CssLength"/> (fast-paths <c>auto</c>/<c>px</c>/<c>%</c>).</summary>
    public static LayoutLength FromCss(CssLength css)
    {
        if (css.IsAuto) return Auto;
        if (css.Unit == CssLengthUnit.Px) return Px(css.PxValue);
        if (css.Unit == CssLengthUnit.Percent) return Percent(css.PercentValue);
        s_resolveCssHandler ??= ResolveCssWithThreadContext;
        return new LayoutLength(LayoutLengthKind.Css, CssLengthPool.Intern(css));
    }

    /// <summary>Parses any valid CSS layout length (including <c>auto</c>, <c>px</c>, <c>%</c>, <c>em</c>, <c>rem</c>, <c>vw</c>, <c>vh</c>, <c>vmin</c>, <c>vmax</c>, <c>calc()</c>, <c>min()</c>, <c>max()</c>, <c>clamp()</c>).</summary>
    public static bool TryParse(ReadOnlySpan<char> raw, out LayoutLength length, bool allowNoneAsAuto = false)
    {
        var t = raw.Trim();
        if (t.Equals("auto", StringComparison.OrdinalIgnoreCase)
            || (allowNoneAsAuto && t.Equals("none", StringComparison.OrdinalIgnoreCase)))
        {
            length = Auto;
            return true;
        }
        if (CssLength.TryParse(t, out var css))
        {
            length = FromCss(css);
            return true;
        }
        length = Auto;
        return false;
    }

    /// <summary>True when this length is <c>auto</c>.</summary>
    public bool IsAuto => Kind == LayoutLengthKind.Auto;

    /// <summary>True when this length is a fixed pixel value.</summary>
    public bool IsPixels => Kind == LayoutLengthKind.Pixels;

    /// <summary>True when this length is a percentage.</summary>
    public bool IsPercent => Kind == LayoutLengthKind.Percent;

    /// <summary>True when this length uses a relative/viewport/math <see cref="CssLength"/> expression.</summary>
    public bool IsCss => Kind == LayoutLengthKind.Css;

    [ThreadStatic] private static float s_viewportWidth;
    [ThreadStatic] private static float s_viewportHeight;
    [ThreadStatic] private static float s_rootFontSize;
    [ThreadStatic] private static float s_elementFontSize;

    internal static (float VpW, float VpH, float RootFs, float ElemFs) PushResolutionContext(float viewportWidth, float viewportHeight, float rootFontSize, float elementFontSize = 14f)
    {
        var prev = (s_viewportWidth, s_viewportHeight, s_rootFontSize, s_elementFontSize);
        s_viewportWidth = viewportWidth;
        s_viewportHeight = viewportHeight;
        s_rootFontSize = rootFontSize > 0f ? rootFontSize : 16f;
        s_elementFontSize = elementFontSize > 0f ? elementFontSize : 14f;
        return prev;
    }

    internal static void PopResolutionContext((float VpW, float VpH, float RootFs, float ElemFs) prev)
    {
        s_viewportWidth = prev.VpW;
        s_viewportHeight = prev.VpH;
        s_rootFontSize = prev.RootFs;
        s_elementFontSize = prev.ElemFs;
    }

    internal static float SetElementFontSize(float fontSize)
    {
        var prev = s_elementFontSize;
        s_elementFontSize = fontSize > 0f ? fontSize : 14f;
        return prev;
    }

    /// <summary>
    /// Attempts to resolve this length against a containing-block dimension using the active layout pass's
    /// viewport, root font-size, and element font-size context.
    /// Returns <see langword="false"/> for <c>auto</c> or percentages against an indefinite (<see cref="float.NaN"/> / infinite) basis.
    /// </summary>
    public bool TryResolve(float containingSize, out float resolved)
    {
        if (Kind == LayoutLengthKind.Css)
        {
            var handler = s_resolveCssHandler;
            if (handler is not null)
            {
                return handler((int)Value, containingSize, out resolved);
            }
            resolved = 0f;
            return false;
        }
        return TryResolveSimple(containingSize, out resolved);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static bool ResolveCssWithThreadContext(int cssHandle, float containingSize, out float resolved)
    {
        var cssValue = CssLengthPool.Get(cssHandle);
        var fs = s_elementFontSize > 0f ? s_elementFontSize : 14f;
        var rootFs = s_rootFontSize > 0f ? s_rootFontSize : 16f;
        var vpW = s_viewportWidth > 0f ? s_viewportWidth : containingSize;
        var vpH = s_viewportHeight > 0f ? s_viewportHeight : containingSize;
        var ctx = new CssLengthContext(containingSize, fs, fs, rootFs, vpW, vpH);
        return cssValue.TryResolve(in ctx, out resolved);
    }

    /// <summary>
    /// Attempts to resolve this length using live font-size, root font-size, containing-block, and viewport context.
    /// </summary>
    public bool TryResolve(float containingSize, in CssLengthContext ctx, out float resolved)
    {
        if (Kind == LayoutLengthKind.Css)
        {
            var effectiveCtx = ctx.ContainingBlockSize == containingSize
                ? ctx
                : new CssLengthContext(containingSize, ctx.ElementFontSize, ctx.ParentFontSize, ctx.RootFontSize, ctx.ViewportWidth, ctx.ViewportHeight);
            return CssValue.TryResolve(in effectiveCtx, out resolved);
        }
        return TryResolveSimple(containingSize, out resolved);
    }

    private bool TryResolveSimple(float containingSize, out float resolved)
    {
        switch (Kind)
        {
            case LayoutLengthKind.Pixels:
                if (float.IsFinite(Value))
                {
                    resolved = Value;
                    return true;
                }
                resolved = 0f;
                return false;
            case LayoutLengthKind.Percent:
                if (float.IsFinite(containingSize) && float.IsFinite(Value))
                {
                    var val = containingSize * (Value * 0.01f);
                    if (float.IsFinite(val))
                    {
                        resolved = val;
                        return true;
                    }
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
    Fixed = 3,

    /// <summary>In-flow layout clamped visually inside its nearest scroll container using <c>top/right/bottom/left</c> offsets.</summary>
    Sticky = 4
}

/// <summary>CSS <c>overflow</c> behavior controlling clipping and scrollability along an axis.</summary>
public enum OverflowMode : byte
{
    /// <summary>Content is not clipped and may render outside the element's padding box (default).</summary>
    Visible = 0,

    /// <summary>Content is clipped to the element's padding box with no scrolling.</summary>
    Hidden = 1,

    /// <summary>Content is clipped to the element's padding box and may be scrolled via scroll offsets.</summary>
    Scroll = 2
}

/// <summary>
/// Per-node computed overflow scroll bounds and active scroll offset stored in <see cref="LayoutStyleTable"/>.
/// Coordinates are in logical pixels relative to the container's padding box (scrollport).
/// </summary>
public struct NodeScrollState
{
    /// <summary>Current horizontal scroll offset in logical pixels (clamped to <c>[0, MaxScrollX]</c>).</summary>
    public float ScrollOffsetX;

    /// <summary>Current vertical scroll offset in logical pixels (clamped to <c>[0, MaxScrollY]</c>).</summary>
    public float ScrollOffsetY;

    /// <summary>Total scrollable content width in logical pixels (at least <see cref="ViewportWidth"/>).</summary>
    public float ScrollContentWidth;

    /// <summary>Total scrollable content height in logical pixels (at least <see cref="ViewportHeight"/>).</summary>
    public float ScrollContentHeight;

    /// <summary>Visible scrollport (padding-box) width computed during layout.</summary>
    public float ViewportWidth;

    /// <summary>Visible scrollport (padding-box) height computed during layout.</summary>
    public float ViewportHeight;

    /// <summary>Maximum valid horizontal scroll offset (<c>0</c> when <c>OverflowX != Scroll</c>).</summary>
    public float MaxScrollX;

    /// <summary>Maximum valid vertical scroll offset (<c>0</c> when <c>OverflowY != Scroll</c>).</summary>
    public float MaxScrollY;

    /// <summary>True once layout has computed scrollable content extents for this node.</summary>
    public bool HasComputedBounds;
}

/// <summary>Read-only snapshot of a container's scrollport, scrollable content extent, and active scroll offset.</summary>
public readonly record struct ScrollBounds(
    float ViewportWidth,
    float ViewportHeight,
    float ScrollContentWidth,
    float ScrollContentHeight,
    float MaxScrollX,
    float MaxScrollY,
    float ScrollOffsetX,
    float ScrollOffsetY)
{
    /// <summary>True when horizontal content exceeds the scrollport and horizontal scrolling is enabled.</summary>
    public bool CanScrollX => MaxScrollX > 0f;

    /// <summary>True when vertical content exceeds the scrollport and vertical scrolling is enabled.</summary>
    public bool CanScrollY => MaxScrollY > 0f;
}

/// <summary>CSS <c>box-sizing</c> model (WowUI defaults to <see cref="BorderBox"/>).</summary>
public enum LayoutBoxSizing : byte
{
    BorderBox = 0,
    ContentBox = 1
}

/// <summary>Extended CSS Flexbox &amp; positioning properties stored per node in <see cref="LayoutStyleTable"/>.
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

    /// <summary>Horizontal CSS <c>overflow-x</c> mode (default <see cref="OverflowMode.Visible"/>).</summary>
    public OverflowMode OverflowX;

    /// <summary>Vertical CSS <c>overflow-y</c> mode (default <see cref="OverflowMode.Visible"/>).</summary>
    public OverflowMode OverflowY;

    /// <summary>CSS <c>display</c> container algorithm (<see cref="LayoutDisplayMode.Flex"/> default, or <see cref="LayoutDisplayMode.Grid"/>).</summary>
    public LayoutDisplayMode Display;

    /// <summary>Explicit CSS <c>grid-template-columns</c> track definitions.</summary>
    public GridTemplateTracks GridTemplateColumns;

    /// <summary>Explicit CSS <c>grid-template-rows</c> track definitions.</summary>
    public GridTemplateTracks GridTemplateRows;

    /// <summary>Default track size for implicitly generated grid rows (<c>grid-auto-rows</c>, default <c>auto</c>).</summary>
    public GridTrackSize GridAutoRows;

    /// <summary>Default track size for implicitly generated grid columns (<c>grid-auto-columns</c>, default <c>auto</c>).</summary>
    public GridTrackSize GridAutoColumns;

    /// <summary>CSS <c>grid-auto-flow</c> placement direction (default <see cref="GridAutoFlow.Row"/>).</summary>
    public GridAutoFlow GridAutoFlow;

    /// <summary>CSS <c>justify-items</c> inline-axis alignment for grid items (default <see cref="AlignItems.Stretch"/>).</summary>
    public AlignItems JustifyItems;

    /// <summary>CSS <c>justify-self</c> inline-axis alignment override for a grid item (default <see cref="AlignSelf.Auto"/>).</summary>
    public AlignSelf JustifySelf;

    /// <summary>CSS Grid item placement (<c>grid-row</c> / <c>grid-column</c>).</summary>
    public GridPlacement GridPlacement;

    /// <summary>Optional named CSS <c>grid-template-areas</c> matrix defined on a grid container.</summary>
    public GridTemplateAreas? GridTemplateAreas;

    /// <summary>Optional named CSS <c>grid-area</c> identifier referencing a parent container's <see cref="GridTemplateAreas"/>.</summary>
    public string? GridAreaName;

    /// <summary>CSS <c>box-sizing</c> model (default <see cref="LayoutBoxSizing.BorderBox"/>).</summary>
    public LayoutBoxSizing BoxSizing;

    /// <summary>Preferred CSS <c>aspect-ratio</c> (<c>width / height</c>); values <c>&lt;= 0</c> mean <c>auto</c>.</summary>
    public float AspectRatio;

    /// <summary>Parses and assigns CSS <c>grid-template-areas</c> (e.g. <c>"header header" "nav main"</c>).</summary>
    public void SetGridTemplateAreas(string cssAreas)
        => GridTemplateAreas = Layout.GridTemplateAreas.TryParse(cssAreas, out var parsed) ? parsed : null;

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

    /// <summary>Sets both <see cref="OverflowX"/> and <see cref="OverflowY"/> to <paramref name="mode"/>.</summary>
    public void SetOverflow(OverflowMode mode)
    {
        OverflowX = mode;
        OverflowY = mode;
    }

    /// <summary>Sets <see cref="OverflowX"/> and <see cref="OverflowY"/> independently.</summary>
    public void SetOverflow(OverflowMode overflowX, OverflowMode overflowY)
    {
        OverflowX = overflowX;
        OverflowY = overflowY;
    }

    /// <summary>True when either axis clips overflowing descendants to the padding box (<c>hidden</c> or <c>scroll</c>).</summary>
    public readonly bool ClipsOverflow => OverflowX != OverflowMode.Visible || OverflowY != OverflowMode.Visible;

    /// <summary>True when horizontal scrolling is enabled (<c>overflow-x: scroll</c>).</summary>
    public readonly bool IsScrollableX => OverflowX == OverflowMode.Scroll;

    /// <summary>True when vertical scrolling is enabled (<c>overflow-y: scroll</c>).</summary>
    public readonly bool IsScrollableY => OverflowY == OverflowMode.Scroll;

    /// <summary>True when scrolling is enabled on at least one axis.</summary>
    public readonly bool IsScrollContainer => OverflowX == OverflowMode.Scroll || OverflowY == OverflowMode.Scroll;

    /// <summary>Sets <see cref="RowGap"/> and <see cref="ColumnGap"/> to <paramref name="gap"/>.</summary>
    public void SetGap(float gap)
    {
        HasRowGap = true;
        RowGap = gap;
        HasColumnGap = true;
        ColumnGap = gap;
    }

    /// <summary>Sets <see cref="RowGap"/> and <see cref="ColumnGap"/> independently.</summary>
    public void SetGap(float rowGap, float columnGap)
    {
        HasRowGap = true;
        RowGap = rowGap;
        HasColumnGap = true;
        ColumnGap = columnGap;
    }

    /// <summary>Parses and assigns <see cref="GridTemplateColumns"/> from a CSS track list string and sets <see cref="Display"/> to <see cref="LayoutDisplayMode.Grid"/>.</summary>
    public void SetGridTemplateColumns(string cssTrackList)
    {
        Display = LayoutDisplayMode.Grid;
        GridTemplateColumns = GridTemplateTracks.Parse(cssTrackList);
    }

    /// <summary>Parses and assigns <see cref="GridTemplateRows"/> from a CSS track list string and sets <see cref="Display"/> to <see cref="LayoutDisplayMode.Grid"/>.</summary>
    public void SetGridTemplateRows(string cssTrackList)
    {
        Display = LayoutDisplayMode.Grid;
        GridTemplateRows = GridTemplateTracks.Parse(cssTrackList);
    }

    /// <summary>Parses and assigns <see cref="GridPlacement"/> row placement from CSS <c>grid-row</c> shorthand (e.g. <c>"2 / 4"</c>).</summary>
    public void SetGridRow(string cssShorthand) => GridPlacement.SetRow(cssShorthand);

    /// <summary>Parses and assigns <see cref="GridPlacement"/> column placement from CSS <c>grid-column</c> shorthand (e.g. <c>"1 / span 2"</c>).</summary>
    public void SetGridColumn(string cssShorthand) => GridPlacement.SetColumn(cssShorthand);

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
    private const float ScrollChangeEpsilon = 0.0001f;
    private static readonly ConditionalWeakTable<NodeArena, LayoutStyleTable> Tables = new();

    private byte[] _generations;
    private bool[] _hasStyle;
    private ExtendedLayoutStyle[] _styles;
    private NodeScrollState[] _scrollStates;

    private LayoutStyleTable(int initialCapacity)
    {
        var cap = Math.Max(16, initialCapacity);
        _generations = new byte[cap];
        _hasStyle = new bool[cap];
        _styles = new ExtendedLayoutStyle[cap];
        _scrollStates = new NodeScrollState[cap];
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

    /// <summary>
    /// Sets <paramref name="node"/>'s scroll offset with automatic clamping to <c>[0, MaxScrollX]</c> and <c>[0, MaxScrollY]</c>.
    /// Non-scrollable axes (<c>Overflow != Scroll</c>) always clamp to <c>0</c>.
    /// Marks <see cref="DirtyFlags.Paint"/> without triggering relayout when the offset changes.
    /// </summary>
    /// <returns><see langword="true"/> if the clamped scroll offset changed.</returns>
    public static bool SetScrollOffset(NodeArena arena, NodeId node, float offsetX, float offsetY)
    {
        ArgumentNullException.ThrowIfNull(arena);
        return For(arena).SetScrollOffsetCore(arena, node, offsetX, offsetY);
    }

    /// <summary>
    /// Adjusts <paramref name="node"/>'s scroll offset by (<paramref name="deltaX"/>, <paramref name="deltaY"/>)
    /// with automatic clamping to <c>[0, MaxScrollX]</c> and <c>[0, MaxScrollY]</c>.
    /// Marks <see cref="DirtyFlags.Paint"/> without triggering relayout when the offset changes.
    /// </summary>
    /// <returns><see langword="true"/> if the clamped scroll offset changed.</returns>
    public static bool ScrollBy(NodeArena arena, NodeId node, float deltaX, float deltaY)
    {
        ArgumentNullException.ThrowIfNull(arena);
        return For(arena).ScrollByCore(arena, node, deltaX, deltaY);
    }

    /// <summary>Returns the generation-validated <see cref="NodeScrollState"/> for <paramref name="node"/> (default if unset).</summary>
    public static NodeScrollState GetScrollState(NodeArena arena, NodeId node)
    {
        ArgumentNullException.ThrowIfNull(arena);
        _ = arena.GetDirty(node);
        return Tables.TryGetValue(arena, out var table) ? table.GetEffectiveScrollUnchecked(node) : default;
    }

    /// <summary>Returns a read-only <see cref="ScrollBounds"/> snapshot for <paramref name="node"/>.</summary>
    public static ScrollBounds GetScrollBounds(NodeArena arena, NodeId node)
    {
        var state = GetScrollState(arena, node);
        return new ScrollBounds(
            state.ViewportWidth,
            state.ViewportHeight,
            state.ScrollContentWidth,
            state.ScrollContentHeight,
            state.MaxScrollX,
            state.MaxScrollY,
            state.ScrollOffsetX,
            state.ScrollOffsetY);
    }

    /// <summary>
    /// Computes the padding-box clip rectangle and inner border radius for <paramref name="node"/> if it clips overflow
    /// (<c>overflow-x</c> or <c>overflow-y</c> is <see cref="OverflowMode.Hidden"/> or <see cref="OverflowMode.Scroll"/>).
    /// </summary>
    public static bool TryGetClipRect(NodeArena arena, NodeId node, out LayoutRect clipRect, out float innerBorderRadius)
    {
        ArgumentNullException.ThrowIfNull(arena);
        _ = arena.GetDirty(node);
        if (Tables.TryGetValue(arena, out var table))
        {
            return table.TryGetClipRectUnchecked(arena, node, out clipRect, out innerBorderRadius);
        }

        clipRect = default;
        innerBorderRadius = 0f;
        return false;
    }

    /// <summary>
    /// Returns the padding-box clip rectangle for <paramref name="node"/> when it clips overflow,
    /// or <see langword="null"/> when both axes are <see cref="OverflowMode.Visible"/>.
    /// </summary>
    public static LayoutRect? GetClipRect(NodeArena arena, NodeId node)
        => TryGetClipRect(arena, node, out var rect, out _) ? rect : null;

    /// <summary>
    /// Computes the inner padding-edge border radius (<c>max(0, borderRadius - maxBorderWidth)</c>)
    /// so overflow clips align cleanly inside rounded borders.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static float ComputeInnerClipRadius(float borderRadius, in EdgeInsets border)
    {
        if (borderRadius <= 0f) return 0f;
        var maxBorder = MathF.Max(MathF.Max(border.Left, border.Right), MathF.Max(border.Top, border.Bottom));
        return MathF.Max(0f, borderRadius - maxBorder);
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

    /// <summary>Clears <paramref name="node"/>'s extended style and scroll state back to defaults and marks it <see cref="DirtyFlags.Layout"/>.</summary>
    public void Clear(NodeArena arena, NodeId node)
    {
        ArgumentNullException.ThrowIfNull(arena);
        _ = arena.GetDirty(node);
        var idx = node.Index;
        if ((uint)idx < (uint)_generations.Length && _generations[idx] == node.Generation && (_hasStyle[idx] || _scrollStates[idx].HasComputedBounds || _scrollStates[idx].ScrollOffsetX != 0f || _scrollStates[idx].ScrollOffsetY != 0f))
        {
            _hasStyle[idx] = false;
            _styles[idx] = default;
            _scrollStates[idx] = default;
            arena.MarkDirty(node, DirtyFlags.Layout | DirtyFlags.Paint);
        }
    }

    /// <summary>
    /// Retrieves overflow modes, effective clamped scroll offsets, and positioning scheme for <paramref name="node"/>
    /// in a single zero-allocation generation-validated lookup (for rendering and compositor hot paths).
    /// </summary>
    public bool TryGetOverflowAndScroll(
        NodeId node,
        out OverflowMode overflowX,
        out OverflowMode overflowY,
        out float scrollOffsetX,
        out float scrollOffsetY,
        out PositionType position)
    {
        var idx = node.Index;
        if ((uint)idx < (uint)_generations.Length && _generations[idx] == node.Generation && _hasStyle[idx])
        {
            ref var ext = ref _styles[idx];
            overflowX = ext.OverflowX;
            overflowY = ext.OverflowY;
            position = ext.Position;
            ref var state = ref _scrollStates[idx];
            scrollOffsetX = ext.IsScrollableX ? state.ScrollOffsetX : 0f;
            scrollOffsetY = ext.IsScrollableY ? state.ScrollOffsetY : 0f;
            return true;
        }

        overflowX = OverflowMode.Visible;
        overflowY = OverflowMode.Visible;
        scrollOffsetX = 0f;
        scrollOffsetY = 0f;
        position = PositionType.Static;
        return false;
    }

    /// <summary>
    /// Zero-allocation check returning <see langword="true"/> when <paramref name="node"/> has <see cref="LayoutDisplayMode.None"/>.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public bool IsDisplayNone(NodeId node)
    {
        var idx = node.Index;
        return (uint)idx < (uint)_generations.Length
            && _generations[idx] == node.Generation
            && _hasStyle[idx]
            && _styles[idx].Display == LayoutDisplayMode.None;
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

    internal NodeScrollState GetEffectiveScrollUnchecked(NodeId node)
    {
        var idx = node.Index;
        if ((uint)idx < (uint)_generations.Length && _generations[idx] == node.Generation)
        {
            var ext = _hasStyle[idx] ? _styles[idx] : default;
            var state = _scrollStates[idx];
            if (!ext.IsScrollableX)
            {
                state.ScrollOffsetX = 0f;
                state.MaxScrollX = 0f;
            }
            if (!ext.IsScrollableY)
            {
                state.ScrollOffsetY = 0f;
                state.MaxScrollY = 0f;
            }
            return state;
        }
        return default;
    }

    internal bool TryGetClipRectUnchecked(NodeArena arena, NodeId node, out LayoutRect clipRect, out float innerBorderRadius)
    {
        var ext = GetUnchecked(node);
        if (!ext.ClipsOverflow)
        {
            clipRect = default;
            innerBorderRadius = 0f;
            return false;
        }

        ref var box = ref arena.GetBoxModel(node);
        ref var visual = ref arena.GetVisualStyle(node);
        clipRect = new LayoutRect(
            box.BorderBox.X + box.Border.Left,
            box.BorderBox.Y + box.Border.Top,
            MathF.Max(0f, box.BorderBox.Width - box.Border.Horizontal),
            MathF.Max(0f, box.BorderBox.Height - box.Border.Vertical));
        innerBorderRadius = ComputeInnerClipRadius(visual.BorderRadius, in box.Border);
        return true;
    }

    internal void UpdateScrollBoundsUnchecked(
        NodeArena arena,
        NodeId node,
        in ExtendedLayoutStyle ext,
        float viewportWidth,
        float viewportHeight,
        float contentWidth,
        float contentHeight)
    {
        var idx = EnsureSlot(arena, node);
        ref var state = ref _scrollStates[idx];
        state.ViewportWidth = MathF.Max(0f, viewportWidth);
        state.ViewportHeight = MathF.Max(0f, viewportHeight);
        state.ScrollContentWidth = MathF.Max(state.ViewportWidth, contentWidth);
        state.ScrollContentHeight = MathF.Max(state.ViewportHeight, contentHeight);
        state.MaxScrollX = ext.IsScrollableX ? MathF.Max(0f, state.ScrollContentWidth - state.ViewportWidth) : 0f;
        state.MaxScrollY = ext.IsScrollableY ? MathF.Max(0f, state.ScrollContentHeight - state.ViewportHeight) : 0f;
        state.HasComputedBounds = true;

        var clampedX = ext.IsScrollableX ? Math.Clamp(state.ScrollOffsetX, 0f, state.MaxScrollX) : 0f;
        var clampedY = ext.IsScrollableY ? Math.Clamp(state.ScrollOffsetY, 0f, state.MaxScrollY) : 0f;
        if (MathF.Abs(clampedX - state.ScrollOffsetX) > ScrollChangeEpsilon
            || MathF.Abs(clampedY - state.ScrollOffsetY) > ScrollChangeEpsilon)
        {
            state.ScrollOffsetX = clampedX;
            state.ScrollOffsetY = clampedY;
            arena.MarkDirty(node, DirtyFlags.Paint);
        }
        else
        {
            state.ScrollOffsetX = clampedX;
            state.ScrollOffsetY = clampedY;
        }
    }

    internal void ResetScrollStateIfPresent(NodeId node)
    {
        var idx = node.Index;
        if ((uint)idx < (uint)_generations.Length && _generations[idx] == node.Generation)
        {
            _scrollStates[idx] = default;
        }
    }

    private bool SetScrollOffsetCore(NodeArena arena, NodeId node, float offsetX, float offsetY)
    {
        var idx = EnsureSlot(arena, node);
        var ext = _hasStyle[idx] ? _styles[idx] : default;
        ref var state = ref _scrollStates[idx];

        float nextX;
        if (!ext.IsScrollableX || float.IsNaN(offsetX))
        {
            nextX = 0f;
        }
        else if (state.HasComputedBounds)
        {
            nextX = Math.Clamp(offsetX, 0f, state.MaxScrollX);
        }
        else
        {
            nextX = float.IsFinite(offsetX) ? MathF.Max(0f, offsetX) : 0f;
        }

        float nextY;
        if (!ext.IsScrollableY || float.IsNaN(offsetY))
        {
            nextY = 0f;
        }
        else if (state.HasComputedBounds)
        {
            nextY = Math.Clamp(offsetY, 0f, state.MaxScrollY);
        }
        else
        {
            nextY = float.IsFinite(offsetY) ? MathF.Max(0f, offsetY) : 0f;
        }

        var changed = MathF.Abs(nextX - state.ScrollOffsetX) > ScrollChangeEpsilon
            || MathF.Abs(nextY - state.ScrollOffsetY) > ScrollChangeEpsilon;

        state.ScrollOffsetX = nextX;
        state.ScrollOffsetY = nextY;

        if (changed)
        {
            arena.MarkDirty(node, DirtyFlags.Paint);
        }

        return changed;
    }

    private bool ScrollByCore(NodeArena arena, NodeId node, float deltaX, float deltaY)
    {
        var idx = EnsureSlot(arena, node);
        var dx = float.IsFinite(deltaX) ? deltaX : 0f;
        var dy = float.IsFinite(deltaY) ? deltaY : 0f;
        ref var state = ref _scrollStates[idx];
        return SetScrollOffsetCore(arena, node, state.ScrollOffsetX + dx, state.ScrollOffsetY + dy);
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
            _scrollStates[idx] = default;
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
        Array.Resize(ref _scrollStates, newCap);
    }
}
