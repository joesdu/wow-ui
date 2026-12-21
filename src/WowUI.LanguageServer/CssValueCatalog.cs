using WowUI.Compiler.Core;

namespace WowUI.LanguageServer;

internal sealed class CssPropertyMetadata
{
    public string Name { get; }
    public string Description { get; }
    public string ValueSyntax { get; }
    public IReadOnlyList<string> KeywordValues { get; }
    public bool AcceptsColor { get; }
    public bool AcceptsLength { get; }
    public bool AcceptsShadow { get; }

    public CssPropertyMetadata(
        string name,
        string description,
        string valueSyntax,
        IReadOnlyList<string> keywordValues,
        bool acceptsColor = false,
        bool acceptsLength = false,
        bool acceptsShadow = false)
    {
        Name = name;
        Description = description;
        ValueSyntax = valueSyntax;
        KeywordValues = keywordValues;
        AcceptsColor = acceptsColor;
        AcceptsLength = acceptsLength;
        AcceptsShadow = acceptsShadow;
    }
}

/// <summary>
/// Zero-reflection CSS property metadata and enum-value catalog aligned 1:1 with
/// <see cref="CssPropertyCatalog.AllSupportedPropertyNames"/>.
/// </summary>
internal static class CssValueCatalog
{
    private static readonly string[] Empty = [];
    private static readonly string[] AutoKeyword = ["auto"];
    private static readonly string[] AutoNoneKeywords = ["auto", "none"];
    private static readonly string[] DisplayKeywords = ["flex", "grid"];
    private static readonly string[] FlexDirectionKeywords = ["row", "column", "row-reverse", "column-reverse"];
    private static readonly string[] FlexWrapKeywords = ["nowrap", "wrap", "wrap-reverse"];
    private static readonly string[] JustifyContentKeywords = ["flex-start", "start", "center", "flex-end", "end", "space-between", "space-around", "space-evenly"];
    private static readonly string[] AlignItemsKeywords = ["stretch", "flex-start", "start", "center", "flex-end", "end"];
    private static readonly string[] AlignSelfKeywords = ["auto", "stretch", "flex-start", "start", "center", "flex-end", "end"];
    private static readonly string[] AlignContentKeywords = ["stretch", "flex-start", "start", "center", "flex-end", "end", "space-between", "space-around", "space-evenly"];
    private static readonly string[] OverflowKeywords = ["visible", "hidden", "scroll", "auto"];
    private static readonly string[] PositionKeywords = ["static", "relative", "absolute", "fixed"];
    private static readonly string[] GridAutoFlowKeywords = ["row", "column"];
    private static readonly string[] GridTemplateKeywords = ["none", "auto", "repeat(2, 1fr)", "repeat(3, 1fr)", "minmax(0, 1fr)"];
    private static readonly string[] GridTrackKeywords = ["auto", "1fr", "minmax(0, 1fr)"];
    private static readonly string[] GridLineKeywords = ["auto", "1", "span 2", "1 / -1"];
    private static readonly string[] BorderKeywords = ["none", "1px solid {token.ColorBorder}"];
    private static readonly string[] BoxShadowKeywords = ["none", "{token.BoxShadow}", "{token.BoxShadowSecondary}", "{token.BoxShadowTertiary}"];
    private static readonly string[] FontFamilyKeywords = ["sans-serif", "system-ui", "monospace", "inherit"];
    private static readonly string[] FontWeightKeywords = ["400", "500", "600", "700", "normal", "bold"];
    private static readonly string[] DirectionKeywords = ["ltr", "rtl"];

    private static readonly Dictionary<string, CssPropertyMetadata> Lookup = BuildCatalog();

    public static bool TryGet(string? propertyName, out CssPropertyMetadata? metadata)
    {
        if (string.IsNullOrWhiteSpace(propertyName))
        {
            metadata = null;
            return false;
        }
        return Lookup.TryGetValue(propertyName.Trim(), out metadata);
    }

    public static CssPropertyMetadata GetOrFallback(string propertyName)
    {
        if (Lookup.TryGetValue(propertyName, out var meta))
        {
            return meta;
        }
        return new CssPropertyMetadata(propertyName, "WowUI CSS/Layout property.", "<value>", Empty);
    }

    private static Dictionary<string, CssPropertyMetadata> BuildCatalog()
    {
        var dict = new Dictionary<string, CssPropertyMetadata>(CssPropertyCatalog.AllSupportedPropertyNames.Count, StringComparer.OrdinalIgnoreCase);

        void Add(
            string name,
            string desc,
            string syntax,
            string[] keywords,
            bool color = false,
            bool length = false,
            bool shadow = false)
            => dict[name] = new CssPropertyMetadata(name, desc, syntax, keywords, color, length, shadow);

        // Visual & Box model
        Add("width", "Element border-box width.", "<length> | <percentage> | auto | calc() | {token.*}", AutoKeyword, length: true);
        Add("height", "Element border-box height.", "<length> | <percentage> | auto | calc() | {token.*}", AutoKeyword, length: true);
        Add("min-width", "Minimum border-box width constraint.", "<px> | <%> | auto | {token.*}", AutoKeyword, length: true);
        Add("max-width", "Maximum border-box width constraint.", "<px> | <%> | none | auto | {token.*}", AutoNoneKeywords, length: true);
        Add("min-height", "Minimum border-box height constraint.", "<px> | <%> | auto | {token.*}", AutoKeyword, length: true);
        Add("max-height", "Maximum border-box height constraint.", "<px> | <%> | none | auto | {token.*}", AutoNoneKeywords, length: true);
        Add("padding", "Inner box padding (1 to 4 edge values).", "<length>{1,4} | {token.Padding*}", Empty, length: true);
        Add("margin", "Outer box margin (1 to 4 edge values, supports 'auto').", "(<length> | auto){1,4} | {token.Margin*}", AutoKeyword, length: true);
        Add("border", "Border shorthand combining width, style, and color.", "<width> solid <color> | none", BorderKeywords, color: true, length: true);
        Add("border-width", "Border stroke thickness in logical pixels.", "<length> | {token.LineWidth}", Empty, length: true);
        Add("border-color", "Border stroke color.", "<color> | {token.ColorBorder*}", Empty, color: true);
        Add("border-radius", "Corner rounding radius in logical pixels.", "<length> | {token.BorderRadius*}", Empty, length: true);
        Add("background", "Solid color or linear/radial gradient background.", "<color> | linear-gradient(...) | radial-gradient(...) | {token.ColorBg*}", Empty, color: true);
        Add("background-color", "Solid background fill color.", "<color> | {token.ColorBg*}", Empty, color: true);
        Add("color", "Inherited foreground text color.", "<color> | {token.ColorText*}", Empty, color: true);
        Add("font-family", "Specifies the font family or icon font alias (inherited; e.g. \"FluentIcons\", sans-serif, monospace).", "<family-name># | sans-serif | system-ui | monospace | inherit | {token.FontFamily*}", FontFamilyKeywords);
        Add("font-size", "Inherited text font size in logical pixels.", "<length> | {token.FontSize*}", Empty, length: true);
        Add("font-weight", "Inherited text font weight (100-900).", "100..900 | normal | bold | {token.FontWeightStrong}", FontWeightKeywords);
        Add("line-height", "Inherited paragraph line-height multiplier or length.", "<number> | <length> | {token.LineHeight*}", Empty, length: true);
        Add("direction", "Inherited inline layout and reading direction (left-to-right or right-to-left).", "ltr | rtl", DirectionKeywords);
        Add("opacity", "Node group composited opacity (0.0 to 1.0).", "<number 0..1> | {token.Opacity*}", Empty);
        Add("box-shadow", "1 to 3 drop/inset elevation shadow layers.", "none | <x> <y> [blur [spread]] [color] [inset] | {token.BoxShadow*}", BoxShadowKeywords, color: true, shadow: true);

        // Flexbox & Grid layout
        Add("display", "Layout container mode (W3C Flexbox L1 or CSS Grid L1 subset).", "flex | grid", DisplayKeywords);
        Add("flex-direction", "Main axis direction of a Flex container.", "row | column | row-reverse | column-reverse", FlexDirectionKeywords);
        Add("flex-wrap", "Controls whether Flex items wrap onto multiple lines.", "nowrap | wrap | wrap-reverse", FlexWrapKeywords);
        Add("flex-grow", "Flex grow factor distributing remaining main-axis space.", "<number>", Empty);
        Add("flex-shrink", "Flex shrink factor when items overflow the main axis.", "<number>", Empty);
        Add("flex-basis", "Initial main size of a Flex item before growing/shrinking.", "<px> | <%> | auto", AutoKeyword, length: true);
        Add("gap", "Row and column gap between Flex or Grid items (1 or 2 values).", "<length> [<length>] | {token.Margin*}", Empty, length: true);
        Add("row-gap", "Vertical gap between Flex lines or Grid rows.", "<length> | {token.Margin*}", Empty, length: true);
        Add("column-gap", "Horizontal gap between Flex items or Grid columns.", "<length> | {token.Margin*}", Empty, length: true);
        Add("justify-content", "Alignment along the main / inline axis.", "flex-start | start | center | flex-end | end | space-between | space-around | space-evenly", JustifyContentKeywords);
        Add("align-items", "Default cross-axis / block-axis alignment for children.", "stretch | flex-start | start | center | flex-end | end", AlignItemsKeywords);
        Add("align-self", "Overrides align-items for an individual Flex/Grid child.", "auto | stretch | flex-start | start | center | flex-end | end", AlignSelfKeywords);
        Add("align-content", "Distribution of wrapped Flex lines or Grid tracks.", "stretch | flex-start | start | center | flex-end | end | space-between | space-around | space-evenly", AlignContentKeywords);
        Add("justify-items", "Default inline-axis alignment of Grid items inside their cells.", "stretch | flex-start | start | center | flex-end | end", AlignItemsKeywords);
        Add("justify-self", "Overrides justify-items for an individual Grid item.", "auto | stretch | flex-start | start | center | flex-end | end", AlignSelfKeywords);
        Add("order", "Visual layout order inside a Flex container (default 0).", "<integer>", Empty);

        // Positioning & Overflow
        Add("position", "CSS Positioned Layout L3 positioning scheme.", "static | relative | absolute | fixed", PositionKeywords);
        Add("top", "Top inset offset for positioned elements.", "<px> | <%> | auto", AutoKeyword, length: true);
        Add("right", "Right inset offset for positioned elements.", "<px> | <%> | auto", AutoKeyword, length: true);
        Add("bottom", "Bottom inset offset for positioned elements.", "<px> | <%> | auto", AutoKeyword, length: true);
        Add("left", "Left inset offset for positioned elements.", "<px> | <%> | auto", AutoKeyword, length: true);
        Add("inset", "Shorthand for top/right/bottom/left offsets (1 to 4 values).", "(<px> | <%> | auto){1,4}", AutoKeyword, length: true);
        Add("z-index", "Stacking context paint and hit-test order.", "<integer> | auto | {token.ZIndex*}", AutoKeyword);
        Add("overflow", "Shorthand for overflow-x and overflow-y clipping/scrolling.", "visible | hidden | scroll | auto", OverflowKeywords);
        Add("overflow-x", "Horizontal overflow clipping or scrolling mode.", "visible | hidden | scroll | auto", OverflowKeywords);
        Add("overflow-y", "Vertical overflow clipping or scrolling mode.", "visible | hidden | scroll | auto", OverflowKeywords);

        // CSS Grid
        Add("grid-template-columns", "Explicit CSS Grid column track sizing list.", "none | (<px> | <%> | <fr> | auto | minmax() | repeat())+", GridTemplateKeywords, length: true);
        Add("grid-template-rows", "Explicit CSS Grid row track sizing list.", "none | (<px> | <%> | <fr> | auto | minmax() | repeat())+", GridTemplateKeywords, length: true);
        Add("grid-auto-rows", "Implicit CSS Grid row track sizing.", "<px> | <%> | <fr> | auto | minmax()", GridTrackKeywords, length: true);
        Add("grid-auto-columns", "Implicit CSS Grid column track sizing.", "<px> | <%> | <fr> | auto | minmax()", GridTrackKeywords, length: true);
        Add("grid-auto-flow", "Auto-placement direction for CSS Grid items.", "row | column", GridAutoFlowKeywords);
        Add("grid-column", "Grid column start / end placement shorthand.", "<line> | span <n> | <start> / <end>", GridLineKeywords);
        Add("grid-row", "Grid row start / end placement shorthand.", "<line> | span <n> | <start> / <end>", GridLineKeywords);
        Add("grid-column-start", "Starting CSS Grid column line or span.", "auto | <line> | span <n>", GridLineKeywords);
        Add("grid-column-end", "Ending CSS Grid column line or span.", "auto | <line> | span <n>", GridLineKeywords);
        Add("grid-row-start", "Starting CSS Grid row line or span.", "auto | <line> | span <n>", GridLineKeywords);
        Add("grid-row-end", "Ending CSS Grid row line or span.", "auto | <line> | span <n>", GridLineKeywords);

        // Per-side borders, gradients & text overflow/alignment
        Add("border-top", "Shorthand for top border width, style, and color.", "<width> <style> <color> | none", ["none", "solid", "1px solid"], color: true, length: true);
        Add("border-right", "Shorthand for right border width, style, and color.", "<width> <style> <color> | none", ["none", "solid", "1px solid"], color: true, length: true);
        Add("border-bottom", "Shorthand for bottom border width, style, and color.", "<width> <style> <color> | none", ["none", "solid", "1px solid"], color: true, length: true);
        Add("border-left", "Shorthand for left border width, style, and color.", "<width> <style> <color> | none", ["none", "solid", "1px solid"], color: true, length: true);
        Add("border-top-width", "Width of the top border edge.", "<length>", Empty, length: true);
        Add("border-right-width", "Width of the right border edge.", "<length>", Empty, length: true);
        Add("border-bottom-width", "Width of the bottom border edge.", "<length>", Empty, length: true);
        Add("border-left-width", "Width of the left border edge.", "<length>", Empty, length: true);
        Add("border-top-color", "Color of the top border edge.", "<color> | {token.*}", Empty, color: true);
        Add("border-right-color", "Color of the right border edge.", "<color> | {token.*}", Empty, color: true);
        Add("border-bottom-color", "Color of the bottom border edge.", "<color> | {token.*}", Empty, color: true);
        Add("border-left-color", "Color of the left border edge.", "<color> | {token.*}", Empty, color: true);
        Add("background-image", "Linear or radial gradient background.", "none | linear-gradient(...) | radial-gradient(...)", ["none", "linear-gradient(135deg, #1677ff, #722ed1)", "radial-gradient(circle, #1677ff, #003eb3)"], color: true);
        Add("text-align", "Horizontal alignment of inline text content.", "left | center | right | start | end | justify", ["left", "center", "right", "start", "end", "justify"]);
        Add("white-space", "Line wrapping behavior for text content.", "normal | nowrap | pre | pre-wrap | pre-line", ["normal", "nowrap", "pre", "pre-wrap", "pre-line"]);
        Add("text-overflow", "Truncation indicator when single-line text overflows its box.", "clip | ellipsis", ["clip", "ellipsis"]);

        // Ensure every property in CssPropertyCatalog has an entry even if new ones are added later.
        foreach (var prop in CssPropertyCatalog.AllSupportedPropertyNames)
        {
            if (!dict.ContainsKey(prop))
            {
                dict[prop] = new CssPropertyMetadata(prop, "WowUI CSS/Layout property.", "<value>", Empty);
            }
        }

        return dict;
    }
}
