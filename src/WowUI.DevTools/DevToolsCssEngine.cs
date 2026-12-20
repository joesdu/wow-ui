using System.Globalization;
using System.Text;
using WowUI.Core;
using WowUI.Layout;
using WowUI.Style;

namespace WowUI.DevTools;

/// <summary>
/// Comprehensive CSS property parser, mutator, formatter, and extended-layout bridge used by
/// <see cref="DevToolsAgent"/> for Chrome-F12-style live <c>element.style</c> and matched stylesheet rule editing.
/// Zero reflection, Native AOT safe.
/// </summary>
internal static class DevToolsCssEngine
{
    /// <summary>Canonical list of all CSS properties editable through DevTools F12.</summary>
    public static readonly string[] SupportedProperties =
    [
        "display", "position", "top", "right", "bottom", "left", "z-index",
        "width", "height", "min-width", "max-width", "min-height", "max-height",
        "margin", "margin-top", "margin-right", "margin-bottom", "margin-left",
        "padding", "padding-top", "padding-right", "padding-bottom", "padding-left",
        "flex-direction", "flex-wrap", "justify-content", "align-items", "align-self", "align-content",
        "flex-grow", "flex-shrink", "flex-basis", "order", "gap", "row-gap", "column-gap",
        "grid-template-columns", "grid-template-rows", "grid-column", "grid-row",
        "overflow", "overflow-x", "overflow-y",
        "background", "background-color", "color",
        "border", "border-width", "border-color", "border-radius",
        "border-top-width", "border-right-width", "border-bottom-width", "border-left-width",
        "box-shadow", "opacity",
        "font-size", "font-weight", "line-height", "font-family", "direction",
        "translate-x", "translate-y", "scale", "scale-x", "scale-y", "rotate"
    ];

    /// <summary>Normalizes camelCase or kebab-case CSS property names to canonical lowercase kebab-case.</summary>
    public static string NormalizePropertyName(string rawProp)
    {
        var trimmed = (rawProp ?? string.Empty).Trim();
        if (trimmed.Length == 0) return string.Empty;

        // Fast exact alias mapping first
        return trimmed.ToLowerInvariant() switch
        {
            "background-color" or "backgroundcolor" => "background",
            "bordercolor" => "border-color",
            "borderwidth" => "border-width",
            "bordertopwidth" => "border-top-width",
            "borderrightwidth" => "border-right-width",
            "borderbottomwidth" => "border-bottom-width",
            "borderleftwidth" => "border-left-width",
            "borderradius" => "border-radius",
            "fontsize" => "font-size",
            "fontweight" => "font-weight",
            "lineheight" => "line-height",
            "fontfamily" => "font-family",
            "boxshadow" => "box-shadow",
            "flexdirection" => "flex-direction",
            "flexwrap" => "flex-wrap",
            "flexgrow" => "flex-grow",
            "flexshrink" => "flex-shrink",
            "flexbasis" => "flex-basis",
            "justifycontent" => "justify-content",
            "alignitems" => "align-items",
            "alignself" => "align-self",
            "aligncontent" => "align-content",
            "minwidth" => "min-width",
            "maxwidth" => "max-width",
            "minheight" => "min-height",
            "maxheight" => "max-height",
            "rowgap" => "row-gap",
            "columngap" => "column-gap",
            "paddingtop" => "padding-top",
            "paddingright" => "padding-right",
            "paddingbottom" => "padding-bottom",
            "paddingleft" => "padding-left",
            "margintop" => "margin-top",
            "marginright" => "margin-right",
            "marginbottom" => "margin-bottom",
            "marginleft" => "margin-left",
            "zindex" => "z-index",
            "overflowx" => "overflow-x",
            "overflowy" => "overflow-y",
            "gridtemplatecolumns" => "grid-template-columns",
            "gridtemplaterows" => "grid-template-rows",
            "gridcolumn" => "grid-column",
            "gridrow" => "grid-row",
            "translatex" => "translate-x",
            "translatey" => "translate-y",
            "scalex" => "scale-x",
            "scaley" => "scale-y",
            "rotation" => "rotate",
            _ => trimmed.ToLowerInvariant()
        };
    }

    /// <summary>Returns true if <paramref name="canonicalProp"/> is backed by <see cref="LayoutStyleTable"/> rather than <see cref="StyleDeclaration"/>.</summary>
    public static bool IsExtendedLayoutProperty(string canonicalProp) => canonicalProp switch
    {
        "display" or "position" or "top" or "right" or "bottom" or "left" or "z-index"
            or "min-width" or "max-width" or "min-height" or "max-height"
            or "flex-wrap" or "flex-shrink" or "flex-basis" or "align-self" or "align-content" or "order"
            or "row-gap" or "column-gap"
            or "overflow" or "overflow-x" or "overflow-y"
            or "grid-template-columns" or "grid-template-rows" or "grid-column" or "grid-row" => true,
        _ => false
    };

    /// <summary>Parses a CSS declaration block like <c>padding: 12px; background: #1677FF; border-radius: 8px</c>.</summary>
    public static List<(string Property, string Value)> ParseCssDeclarationBlock(string cssText)
    {
        var result = new List<(string, string)>();
        if (string.IsNullOrWhiteSpace(cssText)) return result;

        // Split on ';' while respecting parentheses (e.g. rgb(1, 2, 3), calc(...)) and quotes.
        var span = cssText.AsSpan();
        var start = 0;
        var parenDepth = 0;
        char quote = '\0';

        for (var i = 0; i <= span.Length; i++)
        {
            var atEnd = i == span.Length;
            var ch = atEnd ? ';' : span[i];
            if (!atEnd)
            {
                if (quote != '\0')
                {
                    if (ch == quote) quote = '\0';
                    continue;
                }
                if (ch is '"' or '\'')
                {
                    quote = ch;
                    continue;
                }
                if (ch == '(') { parenDepth++; continue; }
                if (ch == ')' && parenDepth > 0) { parenDepth--; continue; }
            }

            if ((ch == ';' || ch == '\n') && parenDepth == 0)
            {
                var segment = span.Slice(start, i - start).Trim();
                start = i + 1;
                if (segment.IsEmpty) continue;
                // Strip leading/trailing comments if any
                if (segment.StartsWith("/*", StringComparison.Ordinal)) continue;
                var colon = segment.IndexOf(':');
                if (colon <= 0 || colon >= segment.Length - 1) continue;
                var prop = segment[..colon].Trim().ToString();
                var val = segment[(colon + 1)..].Trim().ToString();
                if (val.EndsWith("!important", StringComparison.OrdinalIgnoreCase))
                {
                    val = val[..^"!important".Length].Trim();
                }
                if (prop.Length > 0 && val.Length > 0)
                {
                    result.Add((prop, val));
                }
            }
        }

        return result;
    }

    /// <summary>
    /// Applies a CSS property to a <see cref="StyleDeclaration"/> (used for both <c>element.style</c> and matched stylesheet rules).
    /// Returns <see langword="false"/> with an error message when the property is unsupported on <see cref="StyleDeclaration"/> or the value is invalid.
    /// </summary>
    public static bool TryApplyToStyleDeclaration(
        StyleDeclaration decl,
        string canonicalProp,
        string rawValue,
        NodeArena? arena,
        NodeId node,
        out string? error)
    {
        error = null;
        var val = rawValue.Trim();

        switch (canonicalProp)
        {
            case "background":
                if (!ColorRgba.TryParse(val, out var bg)) { error = Invalid(canonicalProp, val); return false; }
                decl.Background = bg;
                return true;

            case "color":
                if (!ColorRgba.TryParse(val, out var fg)) { error = Invalid(canonicalProp, val); return false; }
                decl.Color = fg;
                return true;

            case "border-color":
                if (!ColorRgba.TryParse(val, out var bc)) { error = Invalid(canonicalProp, val); return false; }
                decl.BorderColor = bc;
                return true;

            case "border":
                if (val.Equals("none", StringComparison.OrdinalIgnoreCase) || val == "0")
                {
                    decl.Border = EdgeInsets.All(0f);
                    decl.BorderLength = Optional<CssEdgeInsets>.None;
                    return true;
                }
                if (TryParseBorderShorthand(val, out var bwPx, out var bColor))
                {
                    decl.Border = EdgeInsets.All(bwPx);
                    decl.BorderLength = Optional<CssEdgeInsets>.None;
                    if (bColor.HasValue) decl.BorderColor = bColor.Value;
                    return true;
                }
                error = Invalid(canonicalProp, val);
                return false;

            case "border-width":
                if (TryParseNumber(val, allowPxSuffix: true, out var bw) && bw >= 0f)
                {
                    decl.Border = EdgeInsets.All(bw);
                    decl.BorderLength = Optional<CssEdgeInsets>.None;
                    return true;
                }
                if (CssEdgeInsets.TryParse(val, out var bwInsets) && IsNonNegativeEdgeInsets(in bwInsets))
                {
                    decl.BorderLength = bwInsets;
                    decl.Border = Optional<EdgeInsets>.None;
                    return true;
                }
                error = Invalid(canonicalProp, val);
                return false;

            case "border-top-width":
            case "border-right-width":
            case "border-bottom-width":
            case "border-left-width":
                if (!TryParseNumber(val, allowPxSuffix: true, out var bEdge) || bEdge < 0f)
                {
                    error = Invalid(canonicalProp, val);
                    return false;
                }
                var curB = decl.Border.HasValue
                    ? decl.Border.Value
                    : (arena is not null && !node.IsNone && arena.IsAlive(node) ? arena.GetBoxModel(node).Border : default);
                decl.Border = canonicalProp switch
                {
                    "border-top-width" => curB with { Top = bEdge },
                    "border-right-width" => curB with { Right = bEdge },
                    "border-bottom-width" => curB with { Bottom = bEdge },
                    _ => curB with { Left = bEdge }
                };
                decl.BorderLength = Optional<CssEdgeInsets>.None;
                return true;

            case "border-radius":
                if (TryParseNumber(val, allowPxSuffix: true, out var rPx))
                {
                    if (rPx < 0f) { error = Invalid(canonicalProp, val); return false; }
                    decl.BorderRadius = rPx;
                    decl.BorderRadiusLength = Optional<CssLength>.None;
                    return true;
                }
                if (CssLength.TryParse(val, out var rLen) && !rLen.IsAuto && IsNonNegativeLength(rLen))
                {
                    decl.BorderRadiusLength = rLen;
                    decl.BorderRadius = Optional<float>.None;
                    return true;
                }
                error = Invalid(canonicalProp, val);
                return false;

            case "font-size":
                if (TryParseNumber(val, allowPxSuffix: true, out var fsPx))
                {
                    if (fsPx <= 0f) { error = Invalid(canonicalProp, val); return false; }
                    decl.FontSize = fsPx;
                    decl.FontSizeLength = Optional<CssLength>.None;
                    return true;
                }
                if (CssLength.TryParse(val, out var fsLen) && !fsLen.IsAuto && IsPositiveLength(fsLen))
                {
                    decl.FontSizeLength = fsLen;
                    decl.FontSize = Optional<float>.None;
                    return true;
                }
                error = Invalid(canonicalProp, val);
                return false;

            case "font-weight":
                if (val.Equals("bold", StringComparison.OrdinalIgnoreCase)) { decl.FontWeight = 700; return true; }
                if (val.Equals("normal", StringComparison.OrdinalIgnoreCase)) { decl.FontWeight = 400; return true; }
                if (val.Equals("semibold", StringComparison.OrdinalIgnoreCase)) { decl.FontWeight = 600; return true; }
                if (val.Equals("medium", StringComparison.OrdinalIgnoreCase)) { decl.FontWeight = 500; return true; }
                if (val.Equals("light", StringComparison.OrdinalIgnoreCase)) { decl.FontWeight = 300; return true; }
                if (TryParseNumber(val, allowPxSuffix: false, out var fw) && fw >= 100f && fw <= 900f)
                {
                    decl.FontWeight = (int)MathF.Round(fw);
                    return true;
                }
                error = Invalid(canonicalProp, val);
                return false;

            case "line-height":
                if (val.Equals("normal", StringComparison.OrdinalIgnoreCase)) { decl.LineHeight = ComputedStyle.DefaultLineHeight; return true; }
                if (TryParseNumber(val, allowPxSuffix: true, out var lh) && lh > 0f && lh <= 200f)
                {
                    decl.LineHeight = lh;
                    return true;
                }
                error = Invalid(canonicalProp, val);
                return false;

            case "font-family":
                if (val.Equals("inherit", StringComparison.OrdinalIgnoreCase) || val.Equals("initial", StringComparison.OrdinalIgnoreCase) || val.Equals("default", StringComparison.OrdinalIgnoreCase))
                {
                    decl.FontFamilyAtom = Optional<ushort>.None;
                    return true;
                }
                decl.FontFamily = val.Trim('"', '\'');
                return true;

            case "direction":
                if (val.Equals("ltr", StringComparison.OrdinalIgnoreCase)) { decl.Direction = LayoutDirection.Ltr; return true; }
                if (val.Equals("rtl", StringComparison.OrdinalIgnoreCase)) { decl.Direction = LayoutDirection.Rtl; return true; }
                error = Invalid(canonicalProp, val);
                return false;

            case "width":
                if (TryParseNumber(val, allowPxSuffix: true, out var wPx))
                {
                    if (wPx < 0f) { error = Invalid(canonicalProp, val); return false; }
                    decl.Width = wPx;
                    decl.WidthLength = Optional<CssLength>.None;
                    return true;
                }
                if (CssLength.TryParse(val, out var wLen) && (wLen.IsAuto || IsNonNegativeLength(wLen)))
                {
                    decl.WidthLength = wLen;
                    decl.Width = Optional<float>.None;
                    return true;
                }
                error = Invalid(canonicalProp, val);
                return false;

            case "height":
                if (TryParseNumber(val, allowPxSuffix: true, out var hPx))
                {
                    if (hPx < 0f) { error = Invalid(canonicalProp, val); return false; }
                    decl.Height = hPx;
                    decl.HeightLength = Optional<CssLength>.None;
                    return true;
                }
                if (CssLength.TryParse(val, out var hLen) && (hLen.IsAuto || IsNonNegativeLength(hLen)))
                {
                    decl.HeightLength = hLen;
                    decl.Height = Optional<float>.None;
                    return true;
                }
                error = Invalid(canonicalProp, val);
                return false;

            case "padding":
                if (TryParseNumber(val, allowPxSuffix: true, out var padPx))
                {
                    if (padPx < 0f) { error = Invalid(canonicalProp, val); return false; }
                    decl.Padding = EdgeInsets.All(padPx);
                    decl.PaddingLength = Optional<CssEdgeInsets>.None;
                    return true;
                }
                if (CssEdgeInsets.TryParse(val, out var padInsets) && IsNonNegativeEdgeInsets(in padInsets))
                {
                    decl.PaddingLength = padInsets;
                    decl.Padding = Optional<EdgeInsets>.None;
                    return true;
                }
                error = Invalid(canonicalProp, val);
                return false;

            case "padding-top":
            case "padding-right":
            case "padding-bottom":
            case "padding-left":
                if (!TryParseNumber(val, allowPxSuffix: true, out var padEdge) || padEdge < 0f)
                {
                    error = Invalid(canonicalProp, val);
                    return false;
                }
                var curPad = decl.Padding.HasValue
                    ? decl.Padding.Value
                    : (arena is not null && !node.IsNone && arena.IsAlive(node) ? arena.GetBoxModel(node).Padding : default);
                decl.Padding = canonicalProp switch
                {
                    "padding-top" => curPad with { Top = padEdge },
                    "padding-right" => curPad with { Right = padEdge },
                    "padding-bottom" => curPad with { Bottom = padEdge },
                    _ => curPad with { Left = padEdge }
                };
                decl.PaddingLength = Optional<CssEdgeInsets>.None;
                return true;

            case "margin":
                if (TryParseNumber(val, allowPxSuffix: true, out var marPx))
                {
                    decl.Margin = EdgeInsets.All(marPx);
                    decl.MarginLength = Optional<CssEdgeInsets>.None;
                    return true;
                }
                if (CssEdgeInsets.TryParse(val, out var marInsets))
                {
                    decl.MarginLength = marInsets;
                    decl.Margin = Optional<EdgeInsets>.None;
                    return true;
                }
                error = Invalid(canonicalProp, val);
                return false;

            case "margin-top":
            case "margin-right":
            case "margin-bottom":
            case "margin-left":
                if (!TryParseNumber(val, allowPxSuffix: true, out var marEdge))
                {
                    error = Invalid(canonicalProp, val);
                    return false;
                }
                var curMar = decl.Margin.HasValue
                    ? decl.Margin.Value
                    : (arena is not null && !node.IsNone && arena.IsAlive(node) ? arena.GetBoxModel(node).Margin : default);
                decl.Margin = canonicalProp switch
                {
                    "margin-top" => curMar with { Top = marEdge },
                    "margin-right" => curMar with { Right = marEdge },
                    "margin-bottom" => curMar with { Bottom = marEdge },
                    _ => curMar with { Left = marEdge }
                };
                decl.MarginLength = Optional<CssEdgeInsets>.None;
                return true;

            case "gap":
                if (TryParseNumber(val, allowPxSuffix: true, out var gapPx))
                {
                    if (gapPx < 0f) { error = Invalid(canonicalProp, val); return false; }
                    decl.Gap = gapPx;
                    decl.GapLength = Optional<CssLength>.None;
                    return true;
                }
                if (CssLength.TryParse(val, out var gapLen) && !gapLen.IsAuto && IsNonNegativeLength(gapLen))
                {
                    decl.GapLength = gapLen;
                    decl.Gap = Optional<float>.None;
                    return true;
                }
                error = Invalid(canonicalProp, val);
                return false;

            case "flex-grow":
                if (!TryParseNumber(val, allowPxSuffix: false, out var fgVal) || fgVal < 0f)
                {
                    error = Invalid(canonicalProp, val);
                    return false;
                }
                decl.FlexGrow = fgVal;
                return true;

            case "flex-direction":
                if (val.Equals("row", StringComparison.OrdinalIgnoreCase)) { decl.IsFlexRow = true; return true; }
                if (val.Equals("column", StringComparison.OrdinalIgnoreCase)) { decl.IsFlexRow = false; return true; }
                error = Invalid(canonicalProp, val);
                return false;

            case "justify-content":
                if (!TryParseJustifyContent(val, out var jc)) { error = Invalid(canonicalProp, val); return false; }
                decl.JustifyContent = (byte)jc;
                return true;

            case "align-items":
                if (!TryParseAlignItems(val, out var ai)) { error = Invalid(canonicalProp, val); return false; }
                decl.AlignItems = (byte)ai;
                return true;

            case "opacity":
                if (!TryParseNumber(val, allowPxSuffix: false, out var op)) { error = Invalid(canonicalProp, val); return false; }
                decl.Opacity = Math.Clamp(op, 0f, 1f);
                return true;

            case "translate-x":
                if (!TryParseNumber(val, allowPxSuffix: true, out var tx)) { error = Invalid(canonicalProp, val); return false; }
                decl.TranslateX = tx;
                return true;

            case "translate-y":
                if (!TryParseNumber(val, allowPxSuffix: true, out var ty)) { error = Invalid(canonicalProp, val); return false; }
                decl.TranslateY = ty;
                return true;

            case "scale":
                if (!TryParseNumber(val, allowPxSuffix: false, out var sc) || sc <= 0f || sc > 5f)
                {
                    error = Invalid(canonicalProp, val);
                    return false;
                }
                decl.ScaleX = sc;
                decl.ScaleY = sc;
                return true;

            case "scale-x":
                if (!TryParseNumber(val, allowPxSuffix: false, out var scX) || scX <= 0f || scX > 5f)
                {
                    error = Invalid(canonicalProp, val);
                    return false;
                }
                decl.ScaleX = scX;
                return true;

            case "scale-y":
                if (!TryParseNumber(val, allowPxSuffix: false, out var scY) || scY <= 0f || scY > 5f)
                {
                    error = Invalid(canonicalProp, val);
                    return false;
                }
                decl.ScaleY = scY;
                return true;

            case "rotate":
                var degSpan = val.AsSpan().Trim();
                if (degSpan.EndsWith("deg", StringComparison.OrdinalIgnoreCase)) degSpan = degSpan[..^3].Trim();
                if (!float.TryParse(degSpan, NumberStyles.Float, CultureInfo.InvariantCulture, out var deg) || !float.IsFinite(deg))
                {
                    error = Invalid(canonicalProp, val);
                    return false;
                }
                decl.RotationDeg = deg;
                return true;

            case "box-shadow":
                if (!TryParseBoxShadow(val, out var shadow)) { error = Invalid(canonicalProp, val); return false; }
                decl.BoxShadow = shadow;
                return true;

            default:
                error = $"Unsupported style property '{canonicalProp}'.";
                return false;
        }
    }

    /// <summary>Removes a canonical CSS property from <paramref name="decl"/>. Returns true if recognized.</summary>
    public static bool TryRemoveFromStyleDeclaration(StyleDeclaration decl, string canonicalProp)
    {
        switch (canonicalProp)
        {
            case "background": decl.Background = Optional<ColorRgba>.None; return true;
            case "color": decl.Color = Optional<ColorRgba>.None; return true;
            case "border-color": decl.BorderColor = Optional<ColorRgba>.None; return true;
            case "border":
                decl.Border = Optional<EdgeInsets>.None;
                decl.BorderLength = Optional<CssEdgeInsets>.None;
                decl.BorderColor = Optional<ColorRgba>.None;
                return true;
            case "border-width":
            case "border-top-width":
            case "border-right-width":
            case "border-bottom-width":
            case "border-left-width":
                decl.Border = Optional<EdgeInsets>.None;
                decl.BorderLength = Optional<CssEdgeInsets>.None;
                return true;
            case "border-radius":
                decl.BorderRadius = Optional<float>.None;
                decl.BorderRadiusLength = Optional<CssLength>.None;
                return true;
            case "font-size":
                decl.FontSize = Optional<float>.None;
                decl.FontSizeLength = Optional<CssLength>.None;
                return true;
            case "font-weight": decl.FontWeight = Optional<int>.None; return true;
            case "line-height": decl.LineHeight = Optional<float>.None; return true;
            case "font-family": decl.FontFamilyAtom = Optional<ushort>.None; return true;
            case "direction": decl.Direction = Optional<LayoutDirection>.None; return true;
            case "width":
                decl.Width = Optional<float>.None;
                decl.WidthLength = Optional<CssLength>.None;
                return true;
            case "height":
                decl.Height = Optional<float>.None;
                decl.HeightLength = Optional<CssLength>.None;
                return true;
            case "gap":
                decl.Gap = Optional<float>.None;
                decl.GapLength = Optional<CssLength>.None;
                return true;
            case "flex-grow": decl.FlexGrow = Optional<float>.None; return true;
            case "flex-direction": decl.IsFlexRow = Optional<bool>.None; return true;
            case "justify-content": decl.JustifyContent = Optional<byte>.None; return true;
            case "align-items": decl.AlignItems = Optional<byte>.None; return true;
            case "padding":
            case "padding-top":
            case "padding-right":
            case "padding-bottom":
            case "padding-left":
                decl.Padding = Optional<EdgeInsets>.None;
                decl.PaddingLength = Optional<CssEdgeInsets>.None;
                return true;
            case "margin":
            case "margin-top":
            case "margin-right":
            case "margin-bottom":
            case "margin-left":
                decl.Margin = Optional<EdgeInsets>.None;
                decl.MarginLength = Optional<CssEdgeInsets>.None;
                return true;
            case "opacity": decl.Opacity = Optional<float>.None; return true;
            case "translate-x": decl.TranslateX = Optional<float>.None; return true;
            case "translate-y": decl.TranslateY = Optional<float>.None; return true;
            case "scale-x": decl.ScaleX = Optional<float>.None; return true;
            case "scale-y": decl.ScaleY = Optional<float>.None; return true;
            case "scale":
                decl.ScaleX = Optional<float>.None;
                decl.ScaleY = Optional<float>.None;
                return true;
            case "rotate": decl.RotationDeg = Optional<float>.None; return true;
            case "box-shadow": decl.BoxShadow = Optional<BoxShadowToken>.None; return true;
            default: return false;
        }
    }

    /// <summary>Applies a CSS extended-layout property directly to <paramref name="ext"/>.</summary>
    public static bool TryApplyToExtendedLayout(ref ExtendedLayoutStyle ext, string canonicalProp, string rawValue, out string? error)
    {
        error = null;
        var val = rawValue.Trim();
        var lower = val.ToLowerInvariant();

        switch (canonicalProp)
        {
            case "display":
                switch (lower)
                {
                    case "flex" or "block" or "inline-flex": ext.Display = LayoutDisplayMode.Flex; return true;
                    case "grid" or "inline-grid": ext.Display = LayoutDisplayMode.Grid; return true;
                    case "none": ext.Display = LayoutDisplayMode.None; return true;
                    default: error = Invalid(canonicalProp, val); return false;
                }

            case "position":
                switch (lower)
                {
                    case "static": ext.Position = PositionType.Static; return true;
                    case "relative": ext.Position = PositionType.Relative; return true;
                    case "absolute": ext.Position = PositionType.Absolute; return true;
                    case "fixed": ext.Position = PositionType.Fixed; return true;
                    default: error = Invalid(canonicalProp, val); return false;
                }

            case "top":
                if (!TryParseLayoutLength(val, allowNegative: true, out var topLen)) { error = Invalid(canonicalProp, val); return false; }
                ext.InsetTop = topLen;
                return true;

            case "right":
                if (!TryParseLayoutLength(val, allowNegative: true, out var rightLen)) { error = Invalid(canonicalProp, val); return false; }
                ext.InsetRight = rightLen;
                return true;

            case "bottom":
                if (!TryParseLayoutLength(val, allowNegative: true, out var bottomLen)) { error = Invalid(canonicalProp, val); return false; }
                ext.InsetBottom = bottomLen;
                return true;

            case "left":
                if (!TryParseLayoutLength(val, allowNegative: true, out var leftLen)) { error = Invalid(canonicalProp, val); return false; }
                ext.InsetLeft = leftLen;
                return true;

            case "z-index":
                if (lower == "auto") { ext.HasZIndex = false; ext.ZIndex = 0; return true; }
                if (int.TryParse(val, NumberStyles.Integer, CultureInfo.InvariantCulture, out var zi))
                {
                    ext.SetZIndex(zi);
                    return true;
                }
                error = Invalid(canonicalProp, val);
                return false;

            case "min-width":
                if (!TryParseLayoutLength(val, allowNegative: false, out var minW)) { error = Invalid(canonicalProp, val); return false; }
                ext.MinWidth = minW;
                return true;

            case "max-width":
                if (lower == "none") { ext.MaxWidth = LayoutLength.Auto; return true; }
                if (!TryParseLayoutLength(val, allowNegative: false, out var maxW)) { error = Invalid(canonicalProp, val); return false; }
                ext.MaxWidth = maxW;
                return true;

            case "min-height":
                if (!TryParseLayoutLength(val, allowNegative: false, out var minH)) { error = Invalid(canonicalProp, val); return false; }
                ext.MinHeight = minH;
                return true;

            case "max-height":
                if (lower == "none") { ext.MaxHeight = LayoutLength.Auto; return true; }
                if (!TryParseLayoutLength(val, allowNegative: false, out var maxH)) { error = Invalid(canonicalProp, val); return false; }
                ext.MaxHeight = maxH;
                return true;

            case "flex-direction":
                switch (lower)
                {
                    case "row": ext.HasFlexDirection = true; ext.FlexDirection = FlexDirection.Row; return true;
                    case "column": ext.HasFlexDirection = true; ext.FlexDirection = FlexDirection.Column; return true;
                    case "row-reverse": ext.HasFlexDirection = true; ext.FlexDirection = FlexDirection.RowReverse; return true;
                    case "column-reverse": ext.HasFlexDirection = true; ext.FlexDirection = FlexDirection.ColumnReverse; return true;
                    default: error = Invalid(canonicalProp, val); return false;
                }

            case "flex-wrap":
                switch (lower)
                {
                    case "nowrap": ext.FlexWrap = FlexWrap.NoWrap; return true;
                    case "wrap": ext.FlexWrap = FlexWrap.Wrap; return true;
                    case "wrap-reverse": ext.FlexWrap = FlexWrap.WrapReverse; return true;
                    default: error = Invalid(canonicalProp, val); return false;
                }

            case "flex-shrink":
                if (!TryParseNumber(val, allowPxSuffix: false, out var fs) || fs < 0f) { error = Invalid(canonicalProp, val); return false; }
                ext.HasFlexShrink = true;
                ext.FlexShrink = fs;
                return true;

            case "flex-basis":
                if (!TryParseLayoutLength(val, allowNegative: false, out var fb)) { error = Invalid(canonicalProp, val); return false; }
                ext.FlexBasis = fb;
                return true;

            case "align-self":
                switch (lower)
                {
                    case "auto": ext.AlignSelf = AlignSelf.Auto; return true;
                    case "stretch": ext.AlignSelf = AlignSelf.Stretch; return true;
                    case "start" or "flex-start": ext.AlignSelf = AlignSelf.Start; return true;
                    case "center": ext.AlignSelf = AlignSelf.Center; return true;
                    case "end" or "flex-end": ext.AlignSelf = AlignSelf.End; return true;
                    default: error = Invalid(canonicalProp, val); return false;
                }

            case "align-content":
                switch (lower)
                {
                    case "stretch": ext.AlignContent = AlignContent.Stretch; return true;
                    case "start" or "flex-start": ext.AlignContent = AlignContent.Start; return true;
                    case "center": ext.AlignContent = AlignContent.Center; return true;
                    case "end" or "flex-end": ext.AlignContent = AlignContent.End; return true;
                    case "space-between": ext.AlignContent = AlignContent.SpaceBetween; return true;
                    case "space-around": ext.AlignContent = AlignContent.SpaceAround; return true;
                    case "space-evenly": ext.AlignContent = AlignContent.SpaceEvenly; return true;
                    default: error = Invalid(canonicalProp, val); return false;
                }

            case "order":
                if (!int.TryParse(val, NumberStyles.Integer, CultureInfo.InvariantCulture, out var ord))
                {
                    error = Invalid(canonicalProp, val);
                    return false;
                }
                ext.Order = ord;
                return true;

            case "row-gap":
                if (!TryParseNumber(val, allowPxSuffix: true, out var rg) || rg < 0f) { error = Invalid(canonicalProp, val); return false; }
                ext.HasRowGap = true;
                ext.RowGap = rg;
                return true;

            case "column-gap":
                if (!TryParseNumber(val, allowPxSuffix: true, out var cg) || cg < 0f) { error = Invalid(canonicalProp, val); return false; }
                ext.HasColumnGap = true;
                ext.ColumnGap = cg;
                return true;

            case "overflow":
                if (!TryParseOverflow(lower, out var ov)) { error = Invalid(canonicalProp, val); return false; }
                ext.SetOverflow(ov);
                return true;

            case "overflow-x":
                if (!TryParseOverflow(lower, out var ovx)) { error = Invalid(canonicalProp, val); return false; }
                ext.OverflowX = ovx;
                return true;

            case "overflow-y":
                if (!TryParseOverflow(lower, out var ovy)) { error = Invalid(canonicalProp, val); return false; }
                ext.OverflowY = ovy;
                return true;

            case "grid-template-columns":
                ext.SetGridTemplateColumns(val);
                return true;

            case "grid-template-rows":
                ext.SetGridTemplateRows(val);
                return true;

            case "grid-column":
                ext.SetGridColumn(val);
                return true;

            case "grid-row":
                ext.SetGridRow(val);
                return true;

            default:
                error = $"Unsupported layout property '{canonicalProp}'.";
                return false;
        }
    }

    /// <summary>Restores a single extended-layout property on <paramref name="ext"/> from a saved <paramref name="baseline"/>.</summary>
    public static void RestoreExtendedProperty(ref ExtendedLayoutStyle ext, in ExtendedLayoutStyle baseline, string canonicalProp)
    {
        switch (canonicalProp)
        {
            case "display": ext.Display = baseline.Display; break;
            case "position": ext.Position = baseline.Position; break;
            case "top": ext.InsetTop = baseline.InsetTop; break;
            case "right": ext.InsetRight = baseline.InsetRight; break;
            case "bottom": ext.InsetBottom = baseline.InsetBottom; break;
            case "left": ext.InsetLeft = baseline.InsetLeft; break;
            case "z-index": ext.HasZIndex = baseline.HasZIndex; ext.ZIndex = baseline.ZIndex; break;
            case "min-width": ext.MinWidth = baseline.MinWidth; break;
            case "max-width": ext.MaxWidth = baseline.MaxWidth; break;
            case "min-height": ext.MinHeight = baseline.MinHeight; break;
            case "max-height": ext.MaxHeight = baseline.MaxHeight; break;
            case "flex-direction": ext.HasFlexDirection = baseline.HasFlexDirection; ext.FlexDirection = baseline.FlexDirection; break;
            case "flex-wrap": ext.FlexWrap = baseline.FlexWrap; break;
            case "flex-shrink": ext.HasFlexShrink = baseline.HasFlexShrink; ext.FlexShrink = baseline.FlexShrink; break;
            case "flex-basis": ext.FlexBasis = baseline.FlexBasis; break;
            case "align-self": ext.AlignSelf = baseline.AlignSelf; break;
            case "align-content": ext.AlignContent = baseline.AlignContent; break;
            case "order": ext.Order = baseline.Order; break;
            case "row-gap": ext.HasRowGap = baseline.HasRowGap; ext.RowGap = baseline.RowGap; break;
            case "column-gap": ext.HasColumnGap = baseline.HasColumnGap; ext.ColumnGap = baseline.ColumnGap; break;
            case "overflow": ext.OverflowX = baseline.OverflowX; ext.OverflowY = baseline.OverflowY; break;
            case "overflow-x": ext.OverflowX = baseline.OverflowX; break;
            case "overflow-y": ext.OverflowY = baseline.OverflowY; break;
            case "grid-template-columns": ext.GridTemplateColumns = baseline.GridTemplateColumns; break;
            case "grid-template-rows": ext.GridTemplateRows = baseline.GridTemplateRows; break;
            case "grid-column": ext.GridPlacement.ColumnStart = baseline.GridPlacement.ColumnStart; ext.GridPlacement.ColumnEnd = baseline.GridPlacement.ColumnEnd; break;
            case "grid-row": ext.GridPlacement.RowStart = baseline.GridPlacement.RowStart; ext.GridPlacement.RowEnd = baseline.GridPlacement.RowEnd; break;
        }
    }

    /// <summary>Extracts the current string value of a canonical CSS property from a <see cref="StyleDeclaration"/>, or null if unset.</summary>
    public static string? ReadFromStyleDeclaration(StyleDeclaration decl, string canonicalProp) => canonicalProp switch
    {
        "background" => decl.Background.HasValue ? decl.Background.Value.ToHex() : null,
        "color" => decl.Color.HasValue ? decl.Color.Value.ToHex() : null,
        "border-color" => decl.BorderColor.HasValue ? decl.BorderColor.Value.ToHex() : null,
        "border-width" => decl.Border.HasValue ? FormatEdgeInsets(decl.Border.Value) : (decl.BorderLength.HasValue ? FormatCssEdgeInsets(decl.BorderLength.Value) : null),
        "border-radius" => decl.BorderRadius.HasValue ? FormatPx(decl.BorderRadius.Value) : (decl.BorderRadiusLength.HasValue ? FormatCssLength(decl.BorderRadiusLength.Value) : null),
        "font-size" => decl.FontSize.HasValue ? FormatPx(decl.FontSize.Value) : (decl.FontSizeLength.HasValue ? FormatCssLength(decl.FontSizeLength.Value) : null),
        "font-weight" => decl.FontWeight.HasValue ? decl.FontWeight.Value.ToString(CultureInfo.InvariantCulture) : null,
        "line-height" => decl.LineHeight.HasValue ? FormattableString.Invariant($"{decl.LineHeight.Value:0.##}") : null,
        "font-family" => decl.FontFamily,
        "direction" => decl.Direction.HasValue ? (decl.Direction.Value == LayoutDirection.Rtl ? "rtl" : "ltr") : null,
        "width" => decl.Width.HasValue ? FormatPx(decl.Width.Value) : (decl.WidthLength.HasValue ? FormatCssLength(decl.WidthLength.Value) : null),
        "height" => decl.Height.HasValue ? FormatPx(decl.Height.Value) : (decl.HeightLength.HasValue ? FormatCssLength(decl.HeightLength.Value) : null),
        "gap" => decl.Gap.HasValue ? FormatPx(decl.Gap.Value) : (decl.GapLength.HasValue ? FormatCssLength(decl.GapLength.Value) : null),
        "flex-grow" => decl.FlexGrow.HasValue ? FormattableString.Invariant($"{decl.FlexGrow.Value:0.##}") : null,
        "flex-direction" => decl.IsFlexRow.HasValue ? (decl.IsFlexRow.Value ? "row" : "column") : null,
        "justify-content" => decl.JustifyContent.HasValue ? FormatJustifyContent(decl.JustifyContent.Value) : null,
        "align-items" => decl.AlignItems.HasValue ? FormatAlignItems(decl.AlignItems.Value) : null,
        "padding" => decl.Padding.HasValue ? FormatEdgeInsets(decl.Padding.Value) : (decl.PaddingLength.HasValue ? FormatCssEdgeInsets(decl.PaddingLength.Value) : null),
        "margin" => decl.Margin.HasValue ? FormatEdgeInsets(decl.Margin.Value) : (decl.MarginLength.HasValue ? FormatCssEdgeInsets(decl.MarginLength.Value) : null),
        "opacity" => decl.Opacity.HasValue ? FormattableString.Invariant($"{decl.Opacity.Value:0.##}") : null,
        "translate-x" => decl.TranslateX.HasValue ? FormatPx(decl.TranslateX.Value) : null,
        "translate-y" => decl.TranslateY.HasValue ? FormatPx(decl.TranslateY.Value) : null,
        "scale-x" => decl.ScaleX.HasValue ? FormattableString.Invariant($"{decl.ScaleX.Value:0.##}") : null,
        "scale-y" => decl.ScaleY.HasValue ? FormattableString.Invariant($"{decl.ScaleY.Value:0.##}") : null,
        "rotate" => decl.RotationDeg.HasValue ? FormattableString.Invariant($"{decl.RotationDeg.Value:0.##}deg") : null,
        "box-shadow" => decl.BoxShadow.HasValue ? decl.BoxShadow.Value.ToCss() : null,
        _ => null
    };

    public static bool TryParseNumber(string raw, bool allowPxSuffix, out float value)
    {
        var span = raw.AsSpan().Trim();
        if (allowPxSuffix && span.EndsWith("px", StringComparison.OrdinalIgnoreCase))
        {
            span = span[..^2].Trim();
        }
        return float.TryParse(span, NumberStyles.Float, CultureInfo.InvariantCulture, out value)
            && float.IsFinite(value);
    }

    public static bool TryParseLayoutLength(string raw, bool allowNegative, out LayoutLength length)
    {
        length = LayoutLength.Auto;
        var span = raw.AsSpan().Trim();
        if (span.IsEmpty) return false;
        if (span.Equals("auto", StringComparison.OrdinalIgnoreCase))
        {
            length = LayoutLength.Auto;
            return true;
        }
        if (span.EndsWith("%", StringComparison.Ordinal))
        {
            if (float.TryParse(span[..^1].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var pct)
                && float.IsFinite(pct) && (allowNegative || pct >= 0f))
            {
                length = LayoutLength.Percent(pct);
                return true;
            }
            return false;
        }
        if (span.EndsWith("px", StringComparison.OrdinalIgnoreCase))
        {
            span = span[..^2].Trim();
        }
        if (float.TryParse(span, NumberStyles.Float, CultureInfo.InvariantCulture, out var px)
            && float.IsFinite(px) && (allowNegative || px >= 0f))
        {
            length = LayoutLength.Px(px);
            return true;
        }
        return false;
    }

    public static bool TryParseOverflow(string lower, out OverflowMode mode)
    {
        switch (lower)
        {
            case "visible": mode = OverflowMode.Visible; return true;
            case "hidden" or "clip": mode = OverflowMode.Hidden; return true;
            case "scroll" or "auto": mode = OverflowMode.Scroll; return true;
            default: mode = OverflowMode.Visible; return false;
        }
    }

    public static bool TryParseJustifyContent(string raw, out JustifyContent jc)
    {
        jc = JustifyContent.Start;
        switch (raw.Trim().ToLowerInvariant())
        {
            case "start" or "flex-start": jc = JustifyContent.Start; return true;
            case "center": jc = JustifyContent.Center; return true;
            case "end" or "flex-end": jc = JustifyContent.End; return true;
            case "space-between": jc = JustifyContent.SpaceBetween; return true;
            case "space-around": jc = JustifyContent.SpaceAround; return true;
            case "space-evenly": jc = JustifyContent.SpaceEvenly; return true;
            default: return false;
        }
    }

    public static bool TryParseAlignItems(string raw, out AlignItems ai)
    {
        ai = AlignItems.Stretch;
        switch (raw.Trim().ToLowerInvariant())
        {
            case "stretch": ai = AlignItems.Stretch; return true;
            case "start" or "flex-start": ai = AlignItems.Start; return true;
            case "center": ai = AlignItems.Center; return true;
            case "end" or "flex-end": ai = AlignItems.End; return true;
            default: return false;
        }
    }

    private static bool TryParseBorderShorthand(string raw, out float widthPx, out ColorRgba? color)
    {
        widthPx = 0f;
        color = null;
        var tokens = SplitWhitespaceRespectingParens(raw);
        if (tokens.Count == 0) return false;
        var foundAny = false;
        for (var i = 0; i < tokens.Count; i++)
        {
            var tok = tokens[i];
            if (tok.Equals("solid", StringComparison.OrdinalIgnoreCase)
                || tok.Equals("dashed", StringComparison.OrdinalIgnoreCase)
                || tok.Equals("dotted", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }
            if (TryParseNumber(tok, allowPxSuffix: true, out var w) && w >= 0f)
            {
                widthPx = w;
                foundAny = true;
            }
            else if (ColorRgba.TryParse(tok, out var c))
            {
                color = c;
                foundAny = true;
            }
            else
            {
                return false;
            }
        }
        return foundAny;
    }

    private static bool TryParseBoxShadow(string raw, out BoxShadowToken token)
    {
        token = BoxShadowToken.None;
        if (raw.Equals("none", StringComparison.OrdinalIgnoreCase))
        {
            token = BoxShadowToken.None;
            return true;
        }

        // Split layers by top-level commas (outside parentheses).
        var layerStrs = SplitTopLevelCommas(raw);
        if (layerStrs.Count == 0 || layerStrs.Count > 3) return false;

        var layers = new BoxShadowLayer[layerStrs.Count];
        for (var i = 0; i < layerStrs.Count; i++)
        {
            var tokens = SplitWhitespaceRespectingParens(layerStrs[i]);
            if (tokens.Count < 2) return false;
            var inset = false;
            var nums = new float[4];
            var numCount = 0;
            var color = new ColorRgba(0, 0, 0, 64);

            for (var t = 0; t < tokens.Count; t++)
            {
                var tok = tokens[t];
                if (tok.Equals("inset", StringComparison.OrdinalIgnoreCase))
                {
                    inset = true;
                }
                else if (TryParseNumber(tok, allowPxSuffix: true, out var n))
                {
                    if (numCount >= 4) return false;
                    nums[numCount++] = n;
                }
                else if (ColorRgba.TryParse(tok, out var c))
                {
                    color = c;
                }
                else
                {
                    return false;
                }
            }

            if (numCount < 2) return false;
            layers[i] = new BoxShadowLayer(
                OffsetX: nums[0],
                OffsetY: nums[1],
                BlurRadius: numCount >= 3 ? MathF.Max(0f, nums[2]) : 0f,
                SpreadRadius: numCount >= 4 ? nums[3] : 0f,
                Color: color,
                Inset: inset);
        }

        token = layers.Length switch
        {
            1 => new BoxShadowToken(layers[0]),
            2 => new BoxShadowToken(layers[0], layers[1]),
            _ => new BoxShadowToken(layers[0], layers[1], layers[2])
        };
        return true;
    }

    private static List<string> SplitTopLevelCommas(string input)
    {
        var list = new List<string>(3);
        var start = 0;
        var depth = 0;
        for (var i = 0; i <= input.Length; i++)
        {
            var atEnd = i == input.Length;
            if (!atEnd)
            {
                if (input[i] == '(') depth++;
                else if (input[i] == ')' && depth > 0) depth--;
            }
            if ((atEnd || input[i] == ',') && depth == 0)
            {
                var seg = input.AsSpan(start, i - start).Trim();
                if (!seg.IsEmpty) list.Add(seg.ToString());
                start = i + 1;
            }
        }
        return list;
    }

    private static List<string> SplitWhitespaceRespectingParens(string input)
    {
        var list = new List<string>(6);
        var i = 0;
        while (i < input.Length)
        {
            while (i < input.Length && char.IsWhiteSpace(input[i])) i++;
            if (i >= input.Length) break;
            var start = i;
            var depth = 0;
            while (i < input.Length && (depth > 0 || !char.IsWhiteSpace(input[i])))
            {
                if (input[i] == '(') depth++;
                else if (input[i] == ')' && depth > 0) depth--;
                i++;
            }
            list.Add(input.Substring(start, i - start));
        }
        return list;
    }

    public static bool IsNonNegativeLength(CssLength len) => len.Unit switch
    {
        CssLengthUnit.Px => len.PxValue >= 0f,
        CssLengthUnit.Percent => len.PercentValue >= 0f,
        CssLengthUnit.Em => len.EmValue >= 0f,
        CssLengthUnit.Rem => len.RemValue >= 0f,
        CssLengthUnit.Calc => len.PxValue >= 0f || len.PercentValue > 0f || len.EmValue > 0f || len.RemValue > 0f,
        _ => false
    };

    public static bool IsPositiveLength(CssLength len) => len.Unit switch
    {
        CssLengthUnit.Px => len.PxValue > 0f,
        CssLengthUnit.Percent => len.PercentValue > 0f,
        CssLengthUnit.Em => len.EmValue > 0f,
        CssLengthUnit.Rem => len.RemValue > 0f,
        CssLengthUnit.Calc => len.PxValue > 0f || len.PercentValue > 0f || len.EmValue > 0f || len.RemValue > 0f,
        _ => false
    };

    public static bool IsNonNegativeEdgeInsets(in CssEdgeInsets insets)
        => !insets.Top.IsAuto && IsNonNegativeLength(insets.Top)
        && !insets.Right.IsAuto && IsNonNegativeLength(insets.Right)
        && !insets.Bottom.IsAuto && IsNonNegativeLength(insets.Bottom)
        && !insets.Left.IsAuto && IsNonNegativeLength(insets.Left);

    public static string FormatPx(float px) => FormattableString.Invariant($"{px:0.##}px");

    public static string FormatCssLength(CssLength length) => length.Unit switch
    {
        CssLengthUnit.Auto => "auto",
        CssLengthUnit.Px => FormattableString.Invariant($"{length.PxValue:0.##}px"),
        CssLengthUnit.Percent => FormattableString.Invariant($"{length.PercentValue:0.##}%"),
        CssLengthUnit.Em => FormattableString.Invariant($"{length.EmValue:0.##}em"),
        CssLengthUnit.Rem => FormattableString.Invariant($"{length.RemValue:0.##}rem"),
        _ => length.ToString()
    };

    public static string FormatEdgeInsets(EdgeInsets insets)
    {
        if (insets.Top == insets.Right && insets.Top == insets.Bottom && insets.Top == insets.Left)
            return FormattableString.Invariant($"{insets.Top:0.##}px");
        if (insets.Top == insets.Bottom && insets.Left == insets.Right)
            return FormattableString.Invariant($"{insets.Top:0.##}px {insets.Right:0.##}px");
        return FormattableString.Invariant($"{insets.Top:0.##}px {insets.Right:0.##}px {insets.Bottom:0.##}px {insets.Left:0.##}px");
    }

    public static string FormatCssEdgeInsets(CssEdgeInsets insets)
    {
        var top = FormatCssLength(insets.Top);
        var right = FormatCssLength(insets.Right);
        var bottom = FormatCssLength(insets.Bottom);
        var left = FormatCssLength(insets.Left);
        if (top == right && top == bottom && top == left) return top;
        if (top == bottom && left == right) return $"{top} {right}";
        return $"{top} {right} {bottom} {left}";
    }

    public static string FormatJustifyContent(byte value) => value switch
    {
        1 => "center",
        2 => "flex-end",
        3 => "space-between",
        4 => "space-around",
        5 => "space-evenly",
        _ => "flex-start"
    };

    public static string FormatAlignItems(byte value) => value switch
    {
        1 => "flex-start",
        2 => "center",
        3 => "flex-end",
        _ => "stretch"
    };

    public static string FormatDisplay(LayoutDisplayMode mode) => mode switch
    {
        LayoutDisplayMode.Grid => "grid",
        LayoutDisplayMode.None => "none",
        _ => "flex"
    };

    public static string FormatPosition(PositionType pos) => pos switch
    {
        PositionType.Relative => "relative",
        PositionType.Absolute => "absolute",
        PositionType.Fixed => "fixed",
        _ => "static"
    };

    public static string FormatFlexWrap(FlexWrap wrap) => wrap switch
    {
        FlexWrap.Wrap => "wrap",
        FlexWrap.WrapReverse => "wrap-reverse",
        _ => "nowrap"
    };

    public static string FormatOverflow(OverflowMode mode) => mode switch
    {
        OverflowMode.Hidden => "hidden",
        OverflowMode.Scroll => "scroll",
        _ => "visible"
    };

    public static string FormatFlexDirection(in NodeLayoutSpec spec, in ExtendedLayoutStyle ext)
    {
        if (ext.HasFlexDirection)
        {
            return ext.FlexDirection switch
            {
                FlexDirection.Row => "row",
                FlexDirection.RowReverse => "row-reverse",
                FlexDirection.ColumnReverse => "column-reverse",
                _ => "column"
            };
        }
        return spec.IsFlexRow ? "row" : "column";
    }

    public static string FormatRgba(uint packed)
    {
        var a = (byte)(packed >> 24);
        var r = (byte)(packed >> 16);
        var g = (byte)(packed >> 8);
        var b = (byte)packed;
        return new ColorRgba(r, g, b, a).ToHex();
    }

    private static string Invalid(string prop, string val)
        => $"Invalid value '{val}' for inline style property '{prop}'.";
}
